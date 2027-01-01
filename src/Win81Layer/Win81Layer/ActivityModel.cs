#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Win81Layer;

// What the Activity window shows: the running programs, each with all its processes, and what they take. One call to Windows
// per reading; runs off the UI thread.
internal sealed class ActivityModel : IDisposable
{
	internal sealed record App(string Key, string Name, string? Path, List<ProcessRow> Rows, List<double> Shares, double Cpu, long Memory, double Io, bool Guarded, bool Window, bool Hung, long NotUsedMs = 0L);

	internal sealed record Reading(List<App> Apps, int Processes, double Cpu, long MemoryUsed, long MemoryAll, double Io, double Down, double Up);

	internal const string WindowsKey = "windows";

	private readonly ProcessTable _table = new ProcessTable();

	private readonly Dictionary<uint, (long Started, long Cpu, long Io)> _last = new Dictionary<uint, (long, long, long)>();

	private readonly PerfMonitor _net = new PerfMonitor();

	private readonly DiskRate _disks = new DiskRate();

	private long _at;

	// Parts of Windows that run for the signed-in user.
	private static readonly HashSet<string> Parts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"explorer.exe", "sihost.exe", "taskhostw.exe", "ctfmon.exe", "dwm.exe", "csrss.exe", "winlogon.exe", "fontdrvhost.exe", "runtimebroker.exe", "shellhost.exe", "dllhost.exe", "svchost.exe", "conhost.exe",
		"backgroundtaskhost.exe", "applicationframehost.exe", "securityhealthsystray.exe", "smartscreen.exe", "comppkgsrv.exe", "audiodg.exe", "aggregatorhost.exe", "wmiprvse.exe", "unsecapp.exe", "useroobebroker.exe",
		"systemsettingsbroker.exe", "searchindexer.exe", "searchprotocolhost.exe", "searchfilterhost.exe", "spoolsv.exe", "logonui.exe", "wudfhost.exe", "openwith.exe", "locationnotificationwindows.exe", "pickerhost.exe", "consent.exe", "wininit.exe", "services.exe", "lsass.exe", "smss.exe"
	};

	internal static bool IsPartOfWindows(string name, string? path, uint session, string windows)
	{
		if (path == null)
		{
			return true;
		}
		if (!path.StartsWith(windows, StringComparison.OrdinalIgnoreCase))
		{
			return path.Contains(@"\WindowsApps\MicrosoftWindows.Client.", StringComparison.OrdinalIgnoreCase);
		}
		return session == 0u || Parts.Contains(name) || path.Contains(@"\SystemApps\", StringComparison.OrdinalIgnoreCase) || path.Contains(@"\ImmersiveControlPanel\", StringComparison.OrdinalIgnoreCase);
	}

	// quick: the programs at once, without what takes long to ask; that comes with the next look.
	internal Reading? Read(bool quick = false)
	{
		if (!_table.Refresh())
		{
			return null;
		}
		long now = Environment.TickCount64;
		double span = _at == 0L ? 0.0 : Math.Max(1.0, now - _at) * 10000.0;   // in 100 ns
		_at = now;
		string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
		(Dictionary<uint, bool> shown, HashSet<uint> hung) = Windows();
		Dictionary<string, (string? Path, List<ProcessRow> Rows, List<double> Shares, double Io)> groups = new Dictionary<string, (string?, List<ProcessRow>, List<double>, double)>(StringComparer.OrdinalIgnoreCase);
		HashSet<uint> live = new HashSet<uint>();
		double idle = 0.0, io = 0.0;   // (io: of the disks)
		int count = 0;
		foreach (ProcessRow r in _table.Rows)
		{
			live.Add(r.Pid);
			long moved = r.Read + r.Written;
			bool had = _last.TryGetValue(r.Pid, out (long Started, long Cpu, long Io) last) && last.Started == r.Started;
			double share = had && span > 0.0 ? Math.Max(0.0, (r.CpuTime - last.Cpu) / span / Environment.ProcessorCount) : 0.0;
			double rate = had && span > 0.0 ? Math.Max(0.0, (moved - last.Io) * 10000000.0 / span) : 0.0;
			_last[r.Pid] = (r.Started, r.CpuTime, moved);
			if (r.Pid == 0u)
			{
				idle = share;
				continue;
			}
			count++;
			string? path = r.Pid <= 4u ? null : ProcessPaths.Of(r.Pid, r.Started);
			string key = r.Name.StartsWith("vmmem", StringComparison.OrdinalIgnoreCase) ? "vmmem" : IsPartOfWindows(r.Name, path, r.Session, windows) ? WindowsKey : path!;
			if (!groups.TryGetValue(key, out (string? Path, List<ProcessRow> Rows, List<double> Shares, double Io) g))
			{
				g = (key is WindowsKey or "vmmem" ? null : path, new List<ProcessRow>(), new List<double>(), 0.0);
			}
			g.Rows.Add(r);
			g.Shares.Add(share);
			g.Io += rate;
			groups[key] = g;
		}
		foreach (uint gone in _last.Keys.Where(p => !live.Contains(p)).ToList())
		{
			_last.Remove(gone);
		}
		List<App> apps = groups.Select(g => new App(g.Key, NameOf(g.Key, g.Value.Path, quick && Environment.TickCount64 - now > 100L), g.Value.Path, g.Value.Rows, g.Value.Shares, g.Value.Shares.Sum(), g.Value.Rows.Sum(r => r.Private), g.Value.Io,
			g.Value.Path == null || g.Value.Rows.Any(r => r.Pid == (uint)Environment.ProcessId), g.Value.Rows.Any(r => shown.ContainsKey(r.Pid)), g.Value.Rows.Any(r => hung.Contains(r.Pid)))).ToList();
		if (!quick)
		{
			Rested(apps, now);
			try { _net.Update(); } catch { }
		}
		try { io = _disks.Read(); } catch { }
		MemoryFacts m = new MemoryFacts { Size = 64u };
		GlobalMemoryStatusEx(ref m);
		return new Reading(apps, count, span > 0.0 ? Math.Clamp(1.0 - idle, 0.0, 1.0) : 0.0, (long)(m.All - m.Free), (long)m.All, io, _net.DownBytesPerSec, _net.UpBytesPerSec);
	}

	private long _heardAt = long.MinValue / 2;

	// How long each program with something to show has not been used. Background helpers (sync, drivers) are not judged.
	private void Rested(List<App> apps, long now)
	{
		if (now - _heardAt >= 20000L)
		{
			_heardAt = now;
			foreach (string p in AudioSessions.LoudPrograms())
			{
				LastUsed.Heard(p, now);
			}
		}
		long file = DateTime.UtcNow.ToFileTimeUtc();
		for (int i = 0; i < apps.Count; i++)
		{
			App a = apps[i];
			if (a.Path != null && !a.Guarded && (a.Window || LastUsed.Known(a.Path)) && !SlipstreamEase.Kept(ProcessPaths.Stem(a.Path)))
			{
				apps[i] = a with { NotUsedMs = LastUsed.NotFor(a.Path, a.Rows.Min(r => r.Started), now, file) };
			}
		}
	}

	internal const long NoteAfterMs = 1800000L, SumAfterMs = 3600000L;

	internal static string NotUsed(long ms) => ms < NoteAfterMs ? "" : ms < 5400000L ? "not used for " + (ms / 300000L * 5L) + " min" : ms < 172800000L ? "not used for " + Math.Round(ms / 3600000.0) + " h" : "not used for " + ms / 86400000L + " days";

	private static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	// now: without reading the file, if it has not been read before
	internal static string NameOf(string key, string? path, bool now = false)
	{
		if (key == WindowsKey)
		{
			return "Windows";
		}
		if (key == "vmmem")
		{
			return "Virtual machines";
		}
		lock (Names)
		{
			if (Names.TryGetValue(key, out string? had))
			{
				return had;
			}
		}
		if (now)
		{
			return ProcessPaths.Stem(path ?? key);
		}
		string name = Slipstream.NameOf(path ?? key);
		lock (Names)
		{
			Names[key] = name;
		}
		return name;
	}

	// The processes with a window the user can go to, and those that do not answer.
	private static (Dictionary<uint, bool>, HashSet<uint>) Windows()
	{
		Dictionary<uint, bool> shown = new Dictionary<uint, bool>();
		HashSet<uint> hung = new HashSet<uint>();
		EnumWindows(delegate(nint w, nint _)
		{
			if (IsWindowVisible(w) && GetWindow(w, 4u) == 0 && GetWindowTextLength(w) > 0 && (GetWindowLong(w, -20) & 0x80) == 0)
			{
				GetWindowThreadProcessId(w, out uint pid);
				shown[pid] = true;
				if (IsHungAppWindow(w))
				{
					hung.Add(pid);
				}
			}
			return true;
		}, 0);
		return (shown, hung);
	}

	internal static void Shown(HashSet<uint> shown, HashSet<uint> hung)
	{
		(Dictionary<uint, bool> s, HashSet<uint> h) = Windows();
		shown.UnionWith(s.Keys);
		hung.UnionWith(h);
	}

	internal static nint WindowOf(IEnumerable<uint> pids)
	{
		HashSet<uint> set = pids.ToHashSet();
		nint found = 0;
		EnumWindows(delegate(nint w, nint _)
		{
			GetWindowThreadProcessId(w, out uint pid);
			if (set.Contains(pid) && IsWindowVisible(w) && GetWindow(w, 4u) == 0 && GetWindowTextLength(w) > 0 && (GetWindowLong(w, -20) & 0x80) == 0)
			{
				found = w;
				return false;
			}
			return true;
		}, 0);
		return found;
	}

	internal static string Size(double bytes)
	{
		double mb = bytes / 1048576.0;
		return mb >= 1000.0 ? (mb / 1024.0).ToString("0.0") + " GB" : mb >= 10.0 ? mb.ToString("0") + " MB" : mb.ToString("0.0") + " MB";
	}

	internal static string Percent(double share) => share <= 0.0004 ? "0 %" : share < 0.0995 ? (share * 100.0).ToString("0.0") + " %" : (share * 100.0).ToString("0") + " %";

	internal static string Rate(double perSecond) => perSecond < 51200.0 ? "" : perSecond < 1048576.0 ? (perSecond / 1024.0).ToString("0") + " KB/s" : (perSecond / 1048576.0).ToString("0.0") + " MB/s";

	public void Dispose() => _table.Dispose();

	private delegate bool EnumProc(nint w, nint l);

	private struct MemoryFacts
	{
		public uint Size, Load;
		public ulong All, Free, AllPage, FreePage, AllVirtual, FreeVirtual, Extended;
	}

	[DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryFacts m);

	[DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, nint l);

	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint w, out uint pid);

	[DllImport("user32.dll")] private static extern bool IsWindowVisible(nint w);

	[DllImport("user32.dll")] private static extern bool IsHungAppWindow(nint w);

	[DllImport("user32.dll")] private static extern nint GetWindow(nint w, uint which);

	[DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint w, int which);

	[DllImport("user32.dll", EntryPoint = "GetWindowTextLengthW")] private static extern int GetWindowTextLength(nint w);
}

// The programs Windows starts at sign-in, and the switch Windows' own Task Manager uses for each: the program's entry stays,
// Windows only skips it. So everything can be turned on again.
internal static class StartupItems
{
	internal enum Kind { UserRun, AllRun, AllRun32, UserFolder, AllFolder, Packaged }

	internal sealed record Item(string Name, string? Path, Kind Kind, string Key, bool Enabled);

	private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run", Run32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";

	private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

	private const string Packages = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";

	// Where the password of an administrator was typed to open this window, HKEY_CURRENT_USER is theirs and not that of the one in front of it.
	internal static (RegistryKey Hive, string Path) Mine(string path, AutoPerson? who) => who == null ? (Registry.CurrentUser, path) : (Registry.Users, who.Sid + "\\" + path);

	internal static (RegistryKey Hive, string Path) SwitchOf(Kind k, AutoPerson? who) => k switch
	{
		Kind.UserRun => Mine(Approved + "Run", who),
		Kind.AllRun => (Registry.LocalMachine, Approved + "Run"),
		Kind.AllRun32 => (Registry.LocalMachine, Approved + "Run32"),
		Kind.UserFolder => Mine(Approved + "StartupFolder", who),
		_ => (Registry.LocalMachine, Approved + "StartupFolder")
	};

	internal static bool IsOn(byte[]? value) => value == null || value.Length == 0 || (value[0] & 1) == 0;

	// What Windows' Task Manager writes: 2 and nothing, or 3 and the time it was turned off.
	internal static byte[] Value(bool on, DateTime utc)
	{
		byte[] b = new byte[12];
		b[0] = (byte)(on ? 2 : 3);
		if (!on)
		{
			BitConverter.GetBytes(utc.ToFileTimeUtc()).CopyTo(b, 4);
		}
		return b;
	}

	// "C:\x y\a.exe" -b, C:\x\a.exe -b, %var%\a.exe
	internal static string? ProgramOf(string? command)
	{
		string c = Environment.ExpandEnvironmentVariables(command ?? "").Trim();
		if (c.StartsWith("\"", StringComparison.Ordinal))
		{
			int end = c.IndexOf('"', 1);
			return end > 1 ? c.Substring(1, end - 1) : null;
		}
		int exe = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
		return exe > 0 ? c.Substring(0, exe + 4) : null;
	}

	internal static List<Item> Read()
	{
		List<Item> all = new List<Item>();
		AutoPerson? who = AutoPerson.Now;
		(RegistryKey me, string run) = Mine(Run, who);
		foreach ((RegistryKey hive, string path, Kind kind) in new[] { (me, run, Kind.UserRun), (Registry.LocalMachine, Run, Kind.AllRun), (Registry.LocalMachine, Run32, Kind.AllRun32) })
		{
			try
			{
				using RegistryKey? k = hive.OpenSubKey(path);
				(RegistryKey h, string p) = SwitchOf(kind, who);
				using RegistryKey? s = h.OpenSubKey(p);
				foreach (string name in k?.GetValueNames() ?? Array.Empty<string>())
				{
					if (name.Length > 0 && k!.GetValue(name) is string command && command.Length > 0)
					{
						all.Add(new Item(name, ProgramOf(who?.Expand(command) ?? command), kind, name, IsOn(s?.GetValue(name) as byte[])));
					}
				}
			}
			catch
			{
			}
		}
		foreach ((Environment.SpecialFolder folder, Kind kind) in new[] { (Environment.SpecialFolder.Startup, Kind.UserFolder), (Environment.SpecialFolder.CommonStartup, Kind.AllFolder) })
		{
			try
			{
				(RegistryKey h, string p) = SwitchOf(kind, who);
				using RegistryKey? s = h.OpenSubKey(p);
				string dir = who != null && kind == Kind.UserFolder ? who.Startup : Environment.GetFolderPath(folder);
				foreach (string f in Directory.Exists(dir) ? Directory.GetFiles(dir) : Array.Empty<string>())
				{
					string file = Path.GetFileName(f);
					if (!file.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
					{
						all.Add(new Item(Path.GetFileNameWithoutExtension(f), f, kind, file, IsOn(s?.GetValue(file) as byte[])));
					}
				}
			}
			catch
			{
			}
		}
		try
		{
			(RegistryKey hive, string packages) = Mine(Packages, who);
			using RegistryKey? k = hive.OpenSubKey(packages);
			foreach (string package in k?.GetSubKeyNames() ?? Array.Empty<string>())
			{
				using RegistryKey? p = k!.OpenSubKey(package);
				foreach (string task in p?.GetSubKeyNames() ?? Array.Empty<string>())
				{
					using RegistryKey? t = p!.OpenSubKey(task);
					if (t?.GetValue("State") is int state && t.GetValue("UserEnabledStartupOnce") != null)
					{
						all.Add(new Item(PackageName(package), null, Kind.Packaged, package + "\\" + task, state is 2 or 4));
					}
				}
			}
		}
		catch
		{
		}
		return all.OrderByDescending(i => i.Enabled).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
	}

	// "SpotifyAB.SpotifyMusic_zpdnekdrzrea0" -> "Spotify Music"
	internal static string PackageName(string family)
	{
		string s = family.Split('_')[0];
		int dot = s.IndexOf('.');
		s = dot > 0 && dot < s.Length - 1 ? s.Substring(dot + 1) : s;
		System.Text.StringBuilder b = new System.Text.StringBuilder();
		for (int i = 0; i < s.Length; i++)
		{
			if (i > 0 && char.IsUpper(s[i]) && char.IsLower(s[i - 1]))
			{
				b.Append(' ');
			}
			b.Append(s[i] == '.' ? ' ' : s[i]);
		}
		return b.ToString();
	}

	// False: Windows did not let it be changed (an entry for all users, without administrator rights).
	internal static bool Set(Item item, bool on)
	{
		if (ToolRun.Testing)
		{
			return false;
		}
		try
		{
			if (item.Kind == Kind.Packaged)
			{
				(RegistryKey mine, string packages) = Mine(Packages, AutoPerson.Now);
				using RegistryKey? t = mine.OpenSubKey(packages + "\\" + item.Key, writable: true);
				t?.SetValue("State", on ? 2 : 1, RegistryValueKind.DWord);
				return t != null;
			}
			(RegistryKey hive, string path) = SwitchOf(item.Kind, AutoPerson.Now);
			using RegistryKey k = hive.CreateSubKey(path);
			k.SetValue(item.Key, Value(on, DateTime.UtcNow), RegistryValueKind.Binary);
			Logger.Log($"Startup: {item.Name} {(on ? "on" : "off")}");
			return true;
		}
		catch (Exception ex)
		{
			Logger.Log("Startup: " + item.Name + ": " + ex.Message);
			return false;
		}
	}
}
