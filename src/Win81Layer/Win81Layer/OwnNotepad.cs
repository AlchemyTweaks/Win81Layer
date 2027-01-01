#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;

namespace Win81Layer;

// Notes also for a program that starts notepad.exe by its name. Windows has one place for that, the one other editors use as well:
// a program named under "Image File Execution Options" is started in the place of Notepad. Here it is the launcher's own file with
// a switch: it hands the file to the running launcher and ends, or waits as long as the page is open when somebody may be waiting
// for Notepad to end (a program that wants a text from its user). No launcher, no answer, a wish of another kind (printing, a file
// that is not there): Windows' own Notepad opens, as if nothing were between.
//   - Written once, with administrator rights, on the user's own click; off by default. What was there is noted beside it.
//   - Only Notepad in Windows' system folders is meant, by its full path. The one in the Windows folder itself stays as it is: it
//     is the way to Windows' own.
//   - An editor that stands there already stays. And only for Notepad: the same with the registry editor or the Task Manager is
//     what harmful programs do to keep a user out.
internal static class OwnNotepad
{
	internal const string Switch = "--notepad", Setup = "--own-notepad";

	internal const string Title = "AlchemyLauncher.Open";

	private const string Event = "Local\\AlchemyOpen.";

	private const int Word = 0x414C4F31;

	// ----- in the place of Notepad: a process of its own, as light and as early as it can be

	[MethodImpl(MethodImplOptions.NoInlining)]
	internal static int Run()
	{
		string line = Marshal.PtrToStringUni(GetCommandLineW()) ?? "";
		int at = line.IndexOf(" " + Switch + " ", StringComparison.Ordinal);
		string words = at < 0 ? "" : Behind(line[(at + Switch.Length + 2)..]);
		if (Read(words, Environment.CurrentDirectory) is not string file || Environment.GetEnvironmentVariable("ALCHEMY_OPEN") != null)
		{
			return Native(words);
		}
		nint ear = FindWindowExW(-3, 0, null, Title);
		if (ear == 0)
		{
			return Native(words);
		}
		GetWindowThreadProcessId(ear, out int launcher);
		using EventWaitHandle closed = new EventWaitHandle(false, EventResetMode.ManualReset, Event + Environment.ProcessId);
		AllowSetForegroundWindow(launcher);
		nint answer = Say(ear, file + "\n" + Environment.ProcessId);
		if (answer == 0)
		{
			return Native(words);
		}
		if (answer == 2 && !FromExplorer())
		{
			SetProcessWorkingSetSize(-1, -1, -1);
			while (!closed.WaitOne(2000) && IsWindow(ear))
			{
			}
		}
		return 0;
	}

	internal static unsafe nint Say(nint ear, string text)
	{
		fixed (char* p = text)
		{
			Sent s = new Sent { What = Word, Size = text.Length * 2, Data = (nint)p };
			return SendMessageTimeoutW(ear, 0x4A, Environment.IsPrivilegedProcess ? 1 : 0, (nint)(&s), 2u, 3000u, out nint answer) == 0 ? 0 : answer;   // WM_COPYDATA, SMTO_ABORTIFHUNG
		}
	}

	// What stands behind the name of the program.
	internal static string Behind(string line)
	{
		line = line.TrimStart();
		int end = line.StartsWith('"') ? line.IndexOf('"', 1) + 1 : line.IndexOfAny(new[] { ' ', '\t' });
		return end <= 0 ? "" : line[end..].Trim();
	}

	// The file Notepad would open: in quotes or not, all of the line. "" for none; null: that is for Windows' own.
	internal static string? Read(string words, string here)
	{
		if (words.Length == 0)
		{
			return "";
		}
		if (words[0] == '/')
		{
			return null;
		}
		string name = words;
		if (name[0] == '"')
		{
			int end = name.IndexOf('"', 1);
			if (end < 0 || name[(end + 1)..].Trim().Length > 0)
			{
				return null;
			}
			name = name[1..end];
		}
		try
		{
			string full = Path.GetFullPath(name, here);
			return File.Exists(full) ? full : Path.GetExtension(full).Length == 0 && File.Exists(full + ".txt") ? full + ".txt" : null;
		}
		catch
		{
			return null;
		}
	}

	private static int Native(string words)
	{
		try
		{
			ProcessStartInfo i = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe"), words) { UseShellExecute = false };
			i.Environment["ALCHEMY_OPEN"] = "1";   // (should that one be led here too, it is not led round and round)
			using Process? p = Process.Start(i);
			if (p == null)
			{
				return 1;
			}
			if (FromExplorer())
			{
				return 0;
			}
			SetProcessWorkingSetSize(-1, -1, -1);
			p.WaitForExit();
			return p.ExitCode;
		}
		catch
		{
			return 1;
		}
	}

	// Explorer never waits for what it starts.
	private static unsafe bool FromExplorer()
	{
		nint* facts = stackalloc nint[6];
		if (NtQueryInformationProcess(-1, 0, facts, 6 * sizeof(nint), 0) != 0)
		{
			return false;
		}
		nint p = OpenProcess(0x1000, false, (int)facts[5]);
		if (p == 0)
		{
			return false;
		}
		char* name = stackalloc char[600];
		int n = 600;
		bool got = QueryFullProcessImageNameW(p, 0, name, ref n);
		CloseHandle(p);
		return got && new ReadOnlySpan<char>(name, n).EndsWith("\\explorer.exe", StringComparison.OrdinalIgnoreCase);
	}

	// ----- in the launcher

	private static readonly Dictionary<string, List<string>> Waiting = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

	// WM_COPYDATA, on the UI thread: 0 no, 1 done, 2 done and the one who asked may wait for the page to be closed.
	internal static nint Heard(nint elevated, nint data)
	{
		if (data == 0)
		{
			return 0;
		}
		Sent s = Marshal.PtrToStructure<Sent>(data);
		if (s.What != Word || s.Size is < 4 or > 70000 || elevated != 0 && !Environment.IsPrivilegedProcess)
		{
			return 0;   // (a program with administrator rights wants an editor that has them too)
		}
		string[] p = Marshal.PtrToStringUni(s.Data, s.Size / 2).Split('\n');
		return p.Length != 2 ? 0 : Wish(p[0], p[1], SettingsStore.FastSnapshot, what => Application.Current.Dispatcher.BeginInvoke(what));
	}

	internal static nint Wish(string file, string asker, AppSettings s, Action<Action> then)
	{
		if (!Wanted(s))
		{
			return 0;
		}
		if (file.Length == 0)
		{
			then(() => NotesWindow.Open());
			return 1;
		}
		if (!Path.IsPathFullyQualified(file))
		{
			return 0;
		}
		then(delegate
		{
			(Waiting.TryGetValue(file, out List<string>? names) ? names : Waiting[file] = new List<string>()).Add(asker);
			try
			{
				NotesWindow.Open(file);
			}
			finally
			{
				Look();   // (not there: nobody waits for it)
			}
			Logger.Log("Notes: opened in the place of Notepad");
		});
		return 2;
	}

	// UI thread. Pages of Notes were closed: whoever waits for one of them may go on.
	internal static void Look(bool all = false)
	{
		foreach (string file in Waiting.Keys.Where(f => all || !NotesWindow.Shows(f)).ToList())
		{
			Closed(file);
		}
	}

	internal static int QaWaiting => Waiting.Count;

	private static void Closed(string file)
	{
		if (!Waiting.Remove(file, out List<string>? names))
		{
			return;
		}
		foreach (string n in names)
		{
			if (uint.TryParse(n, out _) && EventWaitHandle.TryOpenExisting(Event + n, out EventWaitHandle? e))
			{
				e.Set();
				e.Dispose();
			}
		}
	}

	internal static bool Wanted(AppSettings s) => s.OwnNotepad && s.OwnNotes != OwnUse.Off;

	// ----- the place in Windows

	internal static string? QaRoot;   // tests: another place, in HKEY_CURRENT_USER

	private static RegistryKey Root => QaRoot == null ? Registry.LocalMachine : Registry.CurrentUser;

	private static string At => (QaRoot ?? @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options") + "\\notepad.exe";

	private const string Made = "AlchemyLauncher", Before = "AlchemyLauncher.Before";

	private static string Line(string exe) => "\"" + exe + "\" " + Switch;

	private static bool IsOurs(object? v) => v is string s && s.EndsWith("\" " + Switch, StringComparison.Ordinal);

	// Who stands in the place of Notepad now: null nobody, otherwise the whole line.
	internal static string? Stands()
	{
		using RegistryKey? k = Root.OpenSubKey(At);
		if (k == null)
		{
			return null;
		}
		return k.GetValue("Debugger") as string ?? k.GetSubKeyNames().Select(n =>
		{
			using RegistryKey? f = k.OpenSubKey(n);
			return f?.GetValue("Debugger") as string;
		}).FirstOrDefault(d => d != null);
	}

	// A line of ours that stands anywhere there, also below one of somebody else: it has to go again.
	private static string? Ours()
	{
		using RegistryKey? k = Root.OpenSubKey(At);
		return k == null ? null : IsOurs(k.GetValue("Debugger")) ? (string)k.GetValue("Debugger")! : k.GetSubKeyNames().Select(n =>
		{
			using RegistryKey? f = k.OpenSubKey(n);
			return f?.GetValue("Debugger") as string;
		}).FirstOrDefault(IsOurs);
	}

	internal static bool IsSet => Ours() != null;

	// The user's own click. done: on the UI thread, whether it went well.
	internal static void Set(bool on, Action<bool> done)
	{
		SettingsGuard.ThrowIfReadOnly("Notes in the place of Notepad");
		System.Windows.Threading.Dispatcher ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
		Task.Run(delegate
		{
			bool good = on == IsSet || Ask(on);
			ui.BeginInvoke((Action)delegate
			{
				if (good)
				{
					SettingsStore.Update(s => s.OwnNotepad = on);
				}
				Logger.Log($"Notes in the place of Notepad {(on ? "on" : "off")}: {(good ? "done" : "not done")}");
				done(good);
			});
		});
	}

	private static bool Ask(bool on)
	{
		try
		{
			using Process? p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"{Setup} {(on ? "on" : "off")}") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
			return p != null && p.WaitForExit(60000) && p.ExitCode == 0;
		}
		catch (Exception ex)
		{
			Logger.Log("Notes in the place of Notepad (or cancelled): " + ex.Message);
			return false;
		}
	}

	// In the process of its own, with administrator rights.
	internal static int RunSetup(string[] args)
	{
		try
		{
			if (args.Length > 1 && args[1] == "on")
			{
				return Write(Environment.ProcessPath!) ? 0 : 4;
			}
			Remove();
			return 0;
		}
		catch (Exception ex)
		{
			Logger.Log("Notes in the place of Notepad: " + ex.Message);
			return 1;
		}
	}

	// "Put everything back". False: it is still there.
	internal static bool PutBack()
	{
		if (!IsSet)
		{
			return true;
		}
		if (RunSetup(new[] { Setup, "off" }) != 0)
		{
			Ask(on: false);
		}
		return !IsSet;
	}

	// The launcher stands in another folder than when it was switched on. Quiet: only where it has the rights for it.
	internal static void Renew()
	{
		if (Ours() is not string line || !Environment.IsPrivilegedProcess)
		{
			return;
		}
		string exe = Environment.ProcessPath!;
		if (line != Line(exe) || !Open(Path.GetDirectoryName(exe)!))
		{
			if (Write(exe))
			{
				Logger.Log("Notes in the place of Notepad: from this folder now");
			}
			else
			{
				Remove();
				Logger.Log("Notes in the place of Notepad: another editor has taken it over, ours is gone");
			}
		}
	}

	// False: somebody else stands there, and stays.
	internal static bool Write(string exe)
	{
		if (Stands() is string other && !IsOurs(other))
		{
			return false;
		}
		string folderOf = Path.GetDirectoryName(exe)!;
		bool opened = !Open(folderOf);
		if (opened)
		{
			Let(folderOf, true);
		}
		string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
		bool fresh;
		using (RegistryKey? had = Root.OpenSubKey(At))
		{
			fresh = had == null;
		}
		using RegistryKey key = Root.CreateSubKey(At);
		if (fresh)
		{
			key.SetValue(Made, 1, RegistryValueKind.DWord);
		}
		if (opened)
		{
			key.SetValue(Folder, folderOf, RegistryValueKind.String);
		}
		foreach (string folder in new[] { "System32", "SysWOW64" })
		{
			string path = Path.Combine(windows, folder, "notepad.exe");
			if (!File.Exists(path))
			{
				continue;
			}
			string? name = key.GetSubKeyNames().FirstOrDefault(n =>
			{
				using RegistryKey? f = key.OpenSubKey(n);
				return string.Equals(f?.GetValue("FilterFullPath") as string, path, StringComparison.OrdinalIgnoreCase);
			});
			using RegistryKey one = key.CreateSubKey(name ?? Made + "." + folder);
			one.SetValue("FilterFullPath", path, RegistryValueKind.String);
			one.SetValue("Debugger", Line(exe), RegistryValueKind.String);
			// (Windows 11 leads Notepad to the one from the Store here, before anything else is asked)
			Change(one, "AppExecutionAliasRedirect", 0, onlyIfThere: true);
		}
		Change(key, "UseFilter", 1, onlyIfThere: false);   // (last: from now on it counts)
		return true;
	}

	// The line counts for everybody who uses this PC, and the launcher lies in the folder of one of them: the others may read and start
	// it there, or Notepad would not open for them at all. (It finds no launcher of theirs then, and opens Windows' own.)
	private const string Folder = "AlchemyLauncher.Folder";

	private static readonly SecurityIdentifier Users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);

	internal static bool Open(string folder)
	{
		if (!Directory.Exists(folder))
		{
			return true;   // (a test)
		}
		SecurityIdentifier all = new SecurityIdentifier(WellKnownSidType.WorldSid, null), signedIn = new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null);
		return new DirectoryInfo(folder).GetAccessControl(AccessControlSections.Access).GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
			.Any(r => r.AccessControlType == AccessControlType.Allow && (r.FileSystemRights & FileSystemRights.ReadAndExecute) == FileSystemRights.ReadAndExecute && (r.InheritanceFlags & InheritanceFlags.ObjectInherit) != 0 && (r.IdentityReference.Equals(Users) || r.IdentityReference.Equals(all) || r.IdentityReference.Equals(signedIn)));
	}

	internal static void Let(string folder, bool on)
	{
		if (!Directory.Exists(folder))
		{
			return;
		}
		DirectoryInfo d = new DirectoryInfo(folder);
		DirectorySecurity s = d.GetAccessControl(AccessControlSections.Access);
		FileSystemAccessRule rule = new FileSystemAccessRule(Users, FileSystemRights.ReadAndExecute, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow);
		if (on)
		{
			s.AddAccessRule(rule);
		}
		else
		{
			s.RemoveAccessRuleSpecific(rule);
		}
		d.SetAccessControl(s);
	}

	private static void Change(RegistryKey k, string name, int to, bool onlyIfThere)
	{
		object? now = k.GetValue(name);
		if (now is int v && v == to || now == null && onlyIfThere)
		{
			return;
		}
		if (k.GetValue(Before) == null && k.GetValue(Made) == null)
		{
			k.SetValue(Before, now is int was ? was.ToString() : "-", RegistryValueKind.String);
		}
		k.SetValue(name, to, RegistryValueKind.DWord);
	}

	internal static void Remove()
	{
		bool empty;
		using (RegistryKey? key = Root.OpenSubKey(At, writable: true))
		{
			if (key == null)
			{
				return;
			}
			foreach (string n in key.GetSubKeyNames())
			{
				using (RegistryKey? f = key.OpenSubKey(n, writable: true))
				{
					if (f == null || !IsOurs(f.GetValue("Debugger")))
					{
						continue;
					}
					f.DeleteValue("Debugger", throwOnMissingValue: false);
					Return(f, "AppExecutionAliasRedirect");
				}
				if (n.StartsWith(Made + ".", StringComparison.Ordinal))
				{
					key.DeleteSubKeyTree(n, throwOnMissingSubKey: false);
				}
			}
			if (key.GetValue(Folder) is string folder)
			{
				try { Let(folder, false); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { Logger.Log("The folder of the launcher stays readable for the others: " + ex.Message); }
				key.DeleteValue(Folder);
			}
			Return(key, "UseFilter");
			if (key.GetValue(Made) != null && key.SubKeyCount == 0)
			{
				key.DeleteValue(Made);
				key.DeleteValue("UseFilter", throwOnMissingValue: false);
			}
			empty = key.SubKeyCount == 0 && key.ValueCount == 0;
		}
		if (empty)
		{
			Root.DeleteSubKey(At, throwOnMissingSubKey: false);
		}
	}

	private static void Return(RegistryKey k, string name)
	{
		if (k.GetValue(Before) is not string was)
		{
			return;
		}
		if (int.TryParse(was, out int v))
		{
			k.SetValue(name, v, RegistryValueKind.DWord);
		}
		else
		{
			k.DeleteValue(name, throwOnMissingValue: false);
		}
		k.DeleteValue(Before, throwOnMissingValue: false);
	}

	// ----- Windows

	[StructLayout(LayoutKind.Sequential)]
	private struct Sent
	{
		internal nint What;

		internal int Size;

		internal nint Data;
	}

	[DllImport("kernel32.dll")] private static extern nint GetCommandLineW();

	[DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(nint process, nint least, nint most);

	[DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, int id);

	[DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern unsafe bool QueryFullProcessImageNameW(nint process, uint how, char* name, ref int size);

	[DllImport("ntdll.dll")] private static extern unsafe int NtQueryInformationProcess(nint process, int what, nint* facts, int size, nint got);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string? kind, string? title);

	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);

	[DllImport("user32.dll")] private static extern bool IsWindow(nint window);

	[DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int process);

	[DllImport("user32.dll")] private static extern nint SendMessageTimeoutW(nint window, int message, nint w, nint l, uint how, uint ms, out nint answer);
}
