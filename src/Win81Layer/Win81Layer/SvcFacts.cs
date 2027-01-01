#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Win81Layer;

// What Windows does when a service ends by itself: at the first time, the second, and every later one.
internal sealed class SvcRecovery
{
	internal const int Nothing = 0, Again = 1, Reboot = 2, Program = 3, Never = -1;

	internal int Reset;                                   // after so many seconds without a failure it counts from the beginning again; -1: never

	internal (int Kind, int Wait)[] Acts = Array.Empty<(int, int)>();   // what, and after how many milliseconds

	internal string Command = "", Message = "";

	internal bool Errors;                                 // also when it ends by itself and says it was an error

	// The act for the first, second and every later time: the last one given counts for all that follow.
	internal (int Kind, int Wait) At(int i) => Acts.Length == 0 ? (Nothing, 0) : Acts[Math.Min(i, Acts.Length - 1)];

	internal bool Any => Acts.Any(a => a.Kind != Nothing);

	internal SvcRecovery With(int i, int kind, int? wait = null)
	{
		(int Kind, int Wait)[] three = { At(0), At(1), At(2) };
		three[i] = (kind, wait ?? (kind == Nothing ? 0 : three[i].Wait > 0 ? three[i].Wait : 60000));
		return new SvcRecovery { Reset = Reset, Acts = three.All(a => a.Kind == Nothing) ? Array.Empty<(int, int)>() : three, Command = Command, Message = Message, Errors = Errors };
	}

	internal SvcRecovery Copy() => new SvcRecovery { Reset = Reset, Acts = Acts.ToArray(), Command = Command, Message = Message, Errors = Errors };

	// One line for the journal, and two that are the same say the same.
	internal string Line => string.Join("|", Reset.ToString(CultureInfo.InvariantCulture), string.Join(",", Acts.Select(a => a.Kind + ":" + a.Wait)), Errors ? "1" : "0", Convert.ToBase64String(Encoding.UTF8.GetBytes(Command)), Convert.ToBase64String(Encoding.UTF8.GetBytes(Message)));

	internal static SvcRecovery? Of(string line)
	{
		string[] p = line.Split('|');
		try
		{
			return p.Length != 5 ? null : new SvcRecovery
			{
				Reset = int.Parse(p[0], CultureInfo.InvariantCulture), Acts = p[1].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(a => a.Split(':')).Select(a => (int.Parse(a[0], CultureInfo.InvariantCulture), int.Parse(a[1], CultureInfo.InvariantCulture))).ToArray(),
				Errors = p[2] == "1", Command = Encoding.UTF8.GetString(Convert.FromBase64String(p[3])), Message = Encoding.UTF8.GetString(Convert.FromBase64String(p[4]))
			};
		}
		catch (Exception ex) when (ex is FormatException or IndexOutOfRangeException or OverflowException)
		{
			return null;
		}
	}

	internal static string WordOf(int kind) => kind switch { Again => "Start it again", Reboot => "Restart the PC", Program => "Run a program", _ => "Do nothing" };

	internal static string Span(int ms) => ms <= 0 ? "at once" : ms < 60000 ? RegText.Many(Math.Max(1, ms / 1000), "second", "seconds") : ms < 3600000 ? RegText.Many(ms / 60000, "minute", "minutes") : RegText.Many(ms / 3600000, "hour", "hours");

	internal static string ResetWord(int s) => s == Never ? "never" : s == 0 ? "at once" : s < 3600 ? "after " + RegText.Many(Math.Max(1, s / 60), "minute", "minutes") : s < 86400 ? "after " + RegText.Many(s / 3600, "hour", "hours") : "after " + RegText.Many(s / 86400, "day", "days");

	internal string Words => !Any ? "Nothing is done" : string.Join(", then ", new[] { At(0), At(1), At(2) }.Select(a => WordOf(a.Kind).ToLowerInvariant()).Aggregate(new List<string>(), (l, w) => { if (l.Count == 0 || l[^1] != w) { l.Add(w); } return l; }));
}

// What is known of one service when somebody looks at it: read when it is opened, not for the whole list.
internal sealed class SvcMore
{
	internal string Account = "", Command = "", File = "", Library = "", Maker = "", About = "", Version = "";

	internal (string Name, string Title, int State)[] Needs = Array.Empty<(string, string, int)>();      // a group of drivers begins with + and has no state

	internal (string Name, string Title, int State)[] NeededBy = Array.Empty<(string, string, int)>();   // all of them, the ones to be stopped first at the beginning

	internal string[] Starters = Array.Empty<string>(), Stoppers = Array.Empty<string>();   // what starts and what stops it, in words

	internal SvcRecovery? Recovery;

	internal bool Locked;                                  // Windows lets nobody stop it, whoever asks

	internal uint Exit, OwnExit;

	internal string Kind = "";

	internal string Mine => Library.Length > 0 ? Library : File;   // the file that is really the service
}

// Windows' own book of services, asked without any help of .NET: everything ServiceTable does not read.
internal static unsafe class SvcFacts
{
	internal const int Stopped = 1, Starting = 2, Stopping = 3, Running = 4, Continuing = 5, Pausing = 6, Paused = 7;

	internal const int TakesStop = 1, TakesPause = 2;

	// ----- errors in words

	internal static string Why(int e) => e switch
	{
		0 => "",
		5 => RegKeys.Why(RegKeys.Denied),
		1051 => "others that run need it",
		1052 => "it does not take this order",
		1053 => "it did not answer in time",
		1055 => "the list of services is in use just now",
		1056 => "it runs already",
		1057 => "the account it uses is not there or its password is wrong",
		1058 => "it is off, or a device it belongs to is not there. Choose how it starts first",
		1059 => "it needs itself, by way of others",
		1060 => "there is no such service any more",
		1061 => "it cannot take orders just now",
		1062 => "it does not run",
		1066 => "it ended with an error of its own",
		1067 => "it ended unexpectedly",
		1068 => "something it needs did not start",
		1069 => "it could not sign in with its account",
		1070 => "it hung while it started",
		1072 => "it is about to be taken away",
		1075 => "something it needs is not there",
		1077 => "it has not been started since Windows began",
		1079 => "its account is not that of the others in its process",
		_ => new Win32Exception(e).Message.TrimEnd('.', ' ')
	};

	// It ended, and not because somebody stopped it or because there was nothing to do. (1077: not started yet.)
	internal static bool Failed(int state, uint exit) => state == Stopped && exit is not (0u or 1077u);

	// ----- asking

	internal static (int State, uint Pid, int Takes, uint Exit, uint OwnExit)? Status(string name)
	{
		nint scm = OpenSCManager(null, null, 1u), s = scm == 0 ? 0 : OpenService(scm, name, 4u);
		(int, uint, int, uint, uint)? r = null;
		if (s != 0)
		{
			r = Status(s);
			CloseServiceHandle(s);
		}
		if (scm != 0)
		{
			CloseServiceHandle(scm);
		}
		return r;
	}

	private static (int State, uint Pid, int Takes, uint Exit, uint OwnExit)? Status(nint s)
	{
		int* b = stackalloc int[9];
		return QueryServiceStatusEx(s, 0, (byte*)b, 36, out _) ? (b[1], (uint)b[7], b[2], (uint)b[3], (uint)b[4]) : null;
	}

	// How each one ended the last time; asked for all of them at once.
	internal static Dictionary<string, uint> Exits(bool drivers)
	{
		Dictionary<string, uint> all = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
		nint scm = OpenSCManager(null, null, 4u);
		if (scm == 0)
		{
			return all;
		}
		const int size = 262144;
		byte* b = (byte*)NativeMemory.Alloc(size);
		int resume = 0;
		for (int round = 0; round < 8; round++)
		{
			bool done = EnumServicesStatusEx(scm, 0, drivers ? 0xBu : 0x30u, 3u, b, size, out _, out int count, ref resume, null);
			for (int i = 0; i < count; i++)
			{
				byte* e = b + i * 56;
				all[new string(*(char**)e)] = *(uint*)(e + 28);
			}
			if (done || count == 0)
			{
				break;
			}
		}
		NativeMemory.Free(b);
		CloseServiceHandle(scm);
		return all;
	}

	private const string Book = @"SYSTEM\CurrentControlSet\Services\";

	// Those that Windows starts when something happens. (Their key has a part that says so: far quicker than asking for each.)
	internal static HashSet<string> WhenNeeded(IEnumerable<string> names)
	{
		HashSet<string> all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		try
		{
			using RegistryKey? book = Registry.LocalMachine.OpenSubKey(Book.TrimEnd('\\'));
			foreach (string n in names)
			{
				using RegistryKey? k = book?.OpenSubKey(n + @"\TriggerInfo");
				if (k != null && k.GetSubKeyNames().Any(t => { using RegistryKey? one = k.OpenSubKey(t); return one?.GetValue("Action") is 1; }))
				{
					all.Add(n);
				}
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
		{
			Logger.Log("Services: what starts them: " + ex.Message);
		}
		return all;
	}

	internal static SvcMore More(ServiceTable.Service sv)
	{
		SvcMore m = new SvcMore { About = sv.About, Command = sv.Path, File = sv.File };
		nint scm = OpenSCManager(null, null, 1u), s = scm == 0 ? 0 : OpenService(scm, sv.Name, 0xDu);   // its settings, its state, who needs it
		s = s == 0 && scm != 0 ? OpenService(scm, sv.Name, 1u) : s;
		const int size = 8192, large = 65536;   // (Windows refuses to answer the questions about one service into more than 8 KB)
		byte* b = (byte*)NativeMemory.Alloc(large);
		if (s != 0)
		{
			if (QueryServiceConfig(s, b, size, out _))
			{
				int type = *(int*)b;
				m.Kind = (type & 0x1) != 0 ? "Driver" : (type & 0x2) != 0 ? "Driver of a file system" : (type & 0x8) != 0 ? "Driver that recognises disks" : (type & 0x40) != 0 ? "Service of the one who is signed in" : (type & 0x20) != 0 ? "Service that can share its process" : "Service with a process of its own";
				m.Command = new string(*(char**)(b + 16));
				string[] needs = Many(*(char**)(b + 40));
				m.Account = new string(*(char**)(b + 48));
				m.Needs = Array.ConvertAll(needs, n => One(scm, n, b, size));
			}
			m.Recovery = sv.Driver ? null : Recovery(s, b, size);
			if (QueryServiceConfig2(s, 8, b, size, out _))
			{
				Triggers(b, out m.Starters, out m.Stoppers);
			}
			m.Locked = QueryServiceConfig2(s, 12, b, size, out _) && *(int*)b != 0;
			if (EnumDependentServices(s, 3u, b, large, out _, out int count))
			{
				m.NeededBy = new (string, string, int)[count];
				for (int i = 0; i < count; i++)
				{
					byte* e = b + i * 48;
					m.NeededBy[i] = (new string(*(char**)e), new string(*(char**)(e + 8)), *(int*)(e + 20));
				}
			}
			if (Status(s) is { } st)
			{
				(m.Exit, m.OwnExit) = (st.Exit, st.OwnExit);
			}
			CloseServiceHandle(s);
		}
		NativeMemory.Free(b);
		if (scm != 0)
		{
			CloseServiceHandle(scm);
		}
		if (!sv.Driver)
		{
			m.Library = LibraryOf(sv.Name);
		}
		try
		{
			if (m.Mine.Length > 0 && File.Exists(m.Mine))
			{
				FileVersionInfo v = FileVersionInfo.GetVersionInfo(m.Mine);
				(m.Maker, m.Version) = ((v.CompanyName ?? "").Trim(), (v.ProductVersion ?? "").Trim());
				m.About = m.About.Length > 0 ? m.About : (v.FileDescription ?? "").Trim();
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
		{
			Logger.Log("Services: " + sv.Name + ": " + ex.Message);
		}
		return m;
	}

	private static (string Name, string Title, int State) One(nint scm, string name, byte* b, int size)
	{
		nint s = name.StartsWith('+') ? 0 : OpenService(scm, name, 5u);
		if (s == 0)
		{
			return (name, name.StartsWith('+') ? "Drivers of the group " + name.Substring(1) : name, 0);
		}
		string title = QueryServiceConfig(s, b, size, out _) && *(char**)(b + 56) != null ? new string(*(char**)(b + 56)) : name;
		int state = Status(s)?.State ?? 0;
		CloseServiceHandle(s);
		return (name, title.Length > 0 ? title : name, state);
	}

	private static string[] Many(char* p)
	{
		List<string> all = new List<string>();
		while (p != null && *p != '\0')
		{
			string one = new string(p);
			all.Add(one);
			p += one.Length + 1;
		}
		return all.ToArray();
	}

	// Many services live in a library that svchost.exe carries: then that one is the file that matters.
	private static string LibraryOf(string name)
	{
		try
		{
			using RegistryKey? k = Registry.LocalMachine.OpenSubKey(Book + name);
			using RegistryKey? p = k?.OpenSubKey("Parameters");
			string dll = p?.GetValue("ServiceDll") as string ?? k?.GetValue("ServiceDll") as string ?? "";
			if (dll.Length == 0 && name.LastIndexOf('_') is int cut && cut > 0)
			{
				return LibraryOf(name.Substring(0, cut));   // (one made for who is signed in, after a pattern)
			}
			return Environment.ExpandEnvironmentVariables(dll);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
		{
			return "";
		}
	}

	// ----- what starts it

	private static void Triggers(byte* b, out string[] starters, out string[] stoppers)
	{
		List<string> on = new List<string>(), off = new List<string>();
		int count = *(int*)b;
		byte* t = *(byte**)(b + 8);
		for (int i = 0; i < count && t != null; i++, t += 32)
		{
			int type = *(int*)t, act = *(int*)(t + 4);
			Guid sub = *(Guid**)(t + 8) == null ? default : **(Guid**)(t + 8);
			string word = type switch
			{
				1 => "a device of its kind is there",
				2 => sub == new Guid("4f27f2de-14e2-430b-a549-7cd48cbc8245") ? "the network is there" : "the network goes away",
				3 => sub == new Guid("1ce20aba-9851-4421-9430-1ddeb766e809") ? "this PC joins a domain" : "this PC leaves a domain",
				4 => sub == new Guid("b7569e07-8421-4ee0-ad10-86915afdad09") ? "a port is opened in the firewall" : "a port is closed in the firewall",
				5 => "policies change",
				6 => "a program asks for it",
				7 => "something in Windows changes its state",
				20 => "a part of Windows reports an event",
				_ => "something happens"
			};
			List<string> to = act == 2 ? off : on;
			if (!to.Contains(word))
			{
				to.Add(word);
			}
		}
		(starters, stoppers) = (on.ToArray(), off.ToArray());
	}

	// ----- recovery

	private static SvcRecovery? Recovery(nint s, byte* b, int size)
	{
		if (!QueryServiceConfig2(s, 2, b, size, out _))
		{
			return null;
		}
		SvcRecovery r = new SvcRecovery { Reset = *(int*)b, Message = *(char**)(b + 8) == null ? "" : new string(*(char**)(b + 8)), Command = *(char**)(b + 16) == null ? "" : new string(*(char**)(b + 16)) };
		int count = *(int*)(b + 24);
		int* acts = *(int**)(b + 32);
		if (count > 0 && acts != null)
		{
			r.Acts = new (int, int)[count];
			for (int i = 0; i < count; i++)
			{
				r.Acts[i] = (acts[i * 2], acts[i * 2 + 1]);
			}
		}
		r.Errors = QueryServiceConfig2(s, 4, b, size, out _) && *(int*)b != 0;
		return r;
	}

	internal static SvcRecovery? RecoveryOf(string name)
	{
		nint scm = OpenSCManager(null, null, 1u), s = scm == 0 ? 0 : OpenService(scm, name, 1u);
		SvcRecovery? r = null;
		if (s != 0)
		{
			byte* b = stackalloc byte[8192];
			r = Recovery(s, b, 8192);
			CloseServiceHandle(s);
		}
		if (scm != 0)
		{
			CloseServiceHandle(scm);
		}
		return r;
	}

	internal static int SetRecovery(string name, SvcRecovery r)
	{
		// (the right to start it is asked for only when it shall be started again, the right to shut down when the PC shall)
		nint scm = OpenSCManager(null, null, 1u), s = scm == 0 ? 0 : OpenService(scm, name, r.Acts.Any(a => a.Kind == SvcRecovery.Again) ? 0x12u : 2u);
		int e = s == 0 ? Marshal.GetLastWin32Error() : 0;
		if (s != 0)
		{
			if (r.Acts.Any(a => a.Kind == SvcRecovery.Reboot))
			{
				MayShutDown();
			}
			int[] acts = r.Acts.SelectMany(a => new[] { a.Kind, a.Wait }).DefaultIfEmpty(0).ToArray();
			fixed (char* message = r.Message)
			fixed (char* command = r.Command)
			fixed (int* a = acts)
			{
				byte* f = stackalloc byte[40];
				new Span<byte>(f, 40).Clear();
				*(int*)f = r.Reset;
				*(char**)(f + 8) = message;
				*(char**)(f + 16) = command;
				*(int*)(f + 24) = r.Acts.Length;
				*(int**)(f + 32) = a;
				e = ChangeServiceConfig2(s, 2, f) ? 0 : Marshal.GetLastWin32Error();
				if (e == 0)
				{
					int errors = r.Errors ? 1 : 0;
					e = ChangeServiceConfig2(s, 4, &errors) ? 0 : Marshal.GetLastWin32Error();
				}
			}
			CloseServiceHandle(s);
		}
		if (scm != 0)
		{
			CloseServiceHandle(scm);
		}
		return e;
	}

	private static void MayShutDown()
	{
		if (OpenProcessToken(-1, 0x28u, out nint token))
		{
			if (LookupPrivilegeValue(null, "SeShutdownPrivilege", out long id))
			{
				byte* p = stackalloc byte[16];
				(*(int*)p, *(long*)(p + 4), *(int*)(p + 12)) = (1, id, 2);
				AdjustTokenPrivileges(token, false, p, 0, 0, 0);
			}
			CloseHandle(token);
		}
	}

	// ----- orders

	internal static int Start(string name) => Order(name, 0x10u, s => StartService(s, 0, 0));

	internal static int Control(string name, int what)   // 1 stop, 2 pause, 3 go on
	{
		return Order(name, what == 1 ? 0x20u : 0x40u, s =>
		{
			byte* status = stackalloc byte[28];
			return ControlService(s, (uint)what, status);
		});
	}

	private static int Order(string name, uint right, Func<nint, bool> give)
	{
		nint scm = OpenSCManager(null, null, 1u), s = scm == 0 ? 0 : OpenService(scm, name, right);
		int e = s == 0 ? Marshal.GetLastWin32Error() : 0;
		if (s != 0)
		{
			e = give(s) ? 0 : Marshal.GetLastWin32Error();
			CloseServiceHandle(s);
		}
		if (scm != 0)
		{
			CloseServiceHandle(scm);
		}
		return e;
	}

	// ----- what Windows wrote down about it

	internal sealed record Event(DateTime When, int Level, string Text, long Id);

	// The newest first, from the log of the system and that of the programs. Some tenths of a second: only when it is asked for.
	internal static List<Event> Events(string name, string title, int most = 12)
	{
		List<Event> all = new List<Event>();
		string Quoted(string s) => s.Contains('\'') ? "\"" + s.Replace("\"", "") + "\"" : "'" + s + "'";
		foreach ((string log, string q) in new[]
		{
			("System", "*[System[Provider[@Name='Service Control Manager']] and EventData[Data=" + Quoted(title) + " or Data=" + Quoted(name) + "]]"),
			("System", "*[System[Provider[@Name=" + Quoted(name) + "]]]"),
			("Application", "*[System[Provider[@Name=" + Quoted(name) + " or @Name=" + Quoted(title) + "]]]")
		})
		{
			try
			{
				using EventLogReader r = new EventLogReader(new EventLogQuery(log, PathType.LogName, q) { ReverseDirection = true });
				for (int i = 0; i < most; i++)
				{
					using EventRecord? e = r.ReadEvent();
					if (e == null)
					{
						break;
					}
					string? text = null;
					try { text = e.FormatDescription(); } catch (EventLogException) { }
					text = string.IsNullOrWhiteSpace(text) ? string.Join(" ", e.Properties.Select(p => p.Value?.ToString()).Where(v => !string.IsNullOrWhiteSpace(v) && v.Length < 200)) : text;
					all.Add(new Event(e.TimeCreated ?? default, e.Level ?? 4, text.Trim().Length > 0 ? text.Trim() : "Event " + e.Id, e.RecordId ?? 0L));
				}
			}
			catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException)
			{
				Logger.Log("Services: events of " + name + " in " + log + ": " + ex.Message);
			}
		}
		return all.OrderByDescending(e => e.When).Take(most).ToList();
	}

	[DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint OpenSCManager(string? machine, string? database, uint access);
	[DllImport("advapi32.dll", EntryPoint = "OpenServiceW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint OpenService(nint scm, string name, uint access);
	[DllImport("advapi32.dll")] private static extern bool CloseServiceHandle(nint h);
	[DllImport("advapi32.dll", EntryPoint = "EnumServicesStatusExW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool EnumServicesStatusEx(nint scm, int level, uint type, uint state, byte* into, int size, out int need, out int count, ref int resume, string? group);
	[DllImport("advapi32.dll", EntryPoint = "EnumDependentServicesW", SetLastError = true)] private static extern bool EnumDependentServices(nint s, uint state, byte* into, int size, out int need, out int count);
	[DllImport("advapi32.dll", SetLastError = true)] private static extern bool QueryServiceStatusEx(nint s, int level, byte* into, int size, out int need);
	[DllImport("advapi32.dll", EntryPoint = "QueryServiceConfigW", SetLastError = true)] private static extern bool QueryServiceConfig(nint s, byte* into, int size, out int need);
	[DllImport("advapi32.dll", EntryPoint = "QueryServiceConfig2W", SetLastError = true)] private static extern bool QueryServiceConfig2(nint s, int what, byte* into, int size, out int need);
	[DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", SetLastError = true)] private static extern bool ChangeServiceConfig2(nint s, int what, void* value);
	[DllImport("advapi32.dll", EntryPoint = "StartServiceW", SetLastError = true)] private static extern bool StartService(nint s, int count, nint args);
	[DllImport("advapi32.dll", SetLastError = true)] private static extern bool ControlService(nint s, uint what, byte* status);
	[DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(nint process, uint access, out nint token);
	[DllImport("advapi32.dll", EntryPoint = "LookupPrivilegeValueW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool LookupPrivilegeValue(string? system, string name, out long id);
	[DllImport("advapi32.dll", SetLastError = true)] private static extern bool AdjustTokenPrivileges(nint token, bool none, byte* to, int size, nint before, nint need);
	[DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);
}
