#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace Win81Layer;

// What does not change while a process lives. Asked once, with the least right there is.
internal sealed class ProcFacts
{
	internal string? Path;

	internal string Command = "", User = "", Level = "", Bits = "", About = "", Company = "", Version = "", Package = "", Guard = "";

	internal bool Elevated, Critical, Windows;
}

// One process, for as long as it is shown.
internal sealed class Proc
{
	internal ProcessRow Row;

	internal ProcFacts Facts = Nothing;

	internal double Cpu, Io, Gpu, Net;

	internal long GpuMemory;

	internal int Users, Gdis;       // things of the desktop it holds

	internal bool Eco, Hung, Shown;

	internal long CameAt, WentAt;   // when it came and went, in ticks; 0 before the window was opened, or still there

	internal string Services = "";

	// the last two minutes, the newest at the end
	internal readonly float[] PastCpu = new float[60], PastMemory = new float[60], PastIo = new float[60], PastGpu = new float[60];

	internal int PastCount;

	internal void Remember()
	{
		static void Put(float[] past, double v)
		{
			Array.Copy(past, 1, past, 0, past.Length - 1);
			past[^1] = (float)v;
		}
		Put(PastCpu, Cpu);
		Put(PastMemory, Row.Private);
		Put(PastIo, Io);
		Put(PastGpu, Gpu);
		PastCount = Math.Min(PastCpu.Length, PastCount + 1);
	}

	internal static readonly ProcFacts Nothing = new ProcFacts();

	internal (uint, long) Key => (Row.Pid, Row.Started);

	internal bool Gone => WentAt != 0L;

	internal string Name => Row.Pid == 0u ? "Idle" : Row.Name;

	internal bool Launcher => Row.Pid == (uint)Environment.ProcessId;
}

// Every process with everything there is to say about it. Read() runs off the UI thread and only collects; Take() gives the
// numbers to the objects on the screen.
internal sealed class ProcessModel : IDisposable
{
	internal sealed class Sample
	{
		internal readonly List<ProcessRow> Rows = new List<ProcessRow>();
		internal readonly Dictionary<(uint, long), ProcFacts> Facts = new Dictionary<(uint, long), ProcFacts>();
		internal readonly Dictionary<uint, (bool Eco, int Users, int Gdis)> More = new Dictionary<uint, (bool, int, int)>();
		internal Dictionary<uint, (double Busy, long Memory)>? Gpu;
		internal Dictionary<uint, double>? Net;
		internal Dictionary<uint, List<string>>? Services;
		internal HashSet<uint> Hung = new HashSet<uint>(), Shown = new HashSet<uint>();
		internal long At;
		internal bool Unfinished;   // the first look: there is more to say, ask again at once
	}

	private bool _looked;

	private readonly ProcessTable _table = new ProcessTable();

	private readonly ConcurrentDictionary<(uint, long), ProcFacts> _facts = new ConcurrentDictionary<(uint, long), ProcFacts>();

	private GpuMeter? _gpu;

	internal readonly NetMeter Net = new NetMeter();

	private long _servicesAt = long.MinValue / 2, _last;

	internal readonly Dictionary<(uint, long), Proc> All = new Dictionary<(uint, long), Proc>();

	internal double Idle;

	// gpu, objects, eco: only when a column shows them (for the last two every process is opened: 16 ms each on a full PC)
	internal Sample? Read(bool gpu, bool net, bool objects, bool eco = false)
	{
		if (!_table.Refresh())
		{
			return null;
		}
		Sample s = new Sample { At = Stopwatch.GetTimestamp() };
		s.Rows.AddRange(_table.Rows);
		// the first look shows the list at once; what takes long to ask comes with the second
		bool quick = !_looked;
		_looked = true;
		HashSet<(uint, long)> live = new HashSet<(uint, long)>();
		foreach (ProcessRow r in s.Rows)
		{
			(uint, long) key = (r.Pid, r.Started);
			live.Add(key);
			if (quick && !_facts.ContainsKey(key) && Stopwatch.GetElapsedTime(s.At).TotalMilliseconds > 80.0)
			{
				s.Unfinished = true;
				continue;
			}
			if (!_facts.TryGetValue(key, out ProcFacts? f))
			{
				_facts[key] = f = ProcessFacts.Ask(r);
			}
			s.Facts[key] = f;
			if (r.Pid > 4u && (objects || eco))
			{
				(int u, int g) = objects ? ProcessFacts.Objects(r.Pid) : (0, 0);
				s.More[r.Pid] = (eco && SlipstreamEase.StateOf(r.Pid).Eco, u, g);
			}
		}
		foreach ((uint, long) k in _facts.Keys)
		{
			if (!live.Contains(k))
			{
				_facts.TryRemove(k, out _);
			}
		}
		ActivityModel.Shown(s.Shown, s.Hung);
		s.Unfinished |= quick;
		if (quick)
		{
			return s;
		}
		if (gpu)
		{
			(_gpu ??= new GpuMeter()).Read();
			s.Gpu = new Dictionary<uint, (double, long)>(_gpu.ByProcess);
		}
		if (net && Net.Start())
		{
			s.Net = Net.Take();
		}
		if (Environment.TickCount64 - _servicesAt > 10000L)
		{
			_servicesAt = Environment.TickCount64;
			s.Services = ServiceTable.Hosted();
		}
		return s;
	}

	private const long StayMs = 1500L;

	// True when processes came or went.
	internal bool Take(Sample s)
	{
		bool first = All.Count == 0, changed = first;
		long now = Environment.TickCount64;
		double span = _last == 0L ? 0.0 : Stopwatch.GetElapsedTime(_last, s.At).TotalMilliseconds * 10000.0;
		_last = s.At;
		HashSet<(uint, long)> live = new HashSet<(uint, long)>();
		foreach (ProcessRow r in s.Rows)
		{
			(uint, long) key = (r.Pid, r.Started);
			live.Add(key);
			if (!All.TryGetValue(key, out Proc? p))
			{
				All[key] = p = new Proc { Row = r, CameAt = first ? 0L : now };
				changed = true;
			}
			else if (span > 0.0)
			{
				p.Cpu = Math.Clamp((r.CpuTime - p.Row.CpuTime) / span / Environment.ProcessorCount, 0.0, 1.0);
				p.Io = Math.Max(0.0, (r.Read + r.Written - p.Row.Read - p.Row.Written) * 1e7 / span);
			}
			p.Row = r;
			p.Facts = s.Facts.GetValueOrDefault(key) ?? p.Facts;
			if (s.More.TryGetValue(r.Pid, out (bool Eco, int Users, int Gdis) m))
			{
				(p.Eco, p.Users, p.Gdis) = m;
			}
			(p.Gpu, p.GpuMemory) = s.Gpu?.GetValueOrDefault(r.Pid) ?? (0.0, 0L);
			p.Net = s.Net?.GetValueOrDefault(r.Pid) ?? 0.0;
			p.Hung = s.Hung.Contains(r.Pid);
			p.Shown = s.Shown.Contains(r.Pid);
			if (s.Services != null)
			{
				p.Services = s.Services.TryGetValue(r.Pid, out List<string>? l) ? string.Join(", ", l) : "";
			}
			if (r.Pid == 0u)
			{
				Idle = p.Cpu;
			}
			p.Remember();
		}
		List<(uint, long)>? gone = null;
		foreach ((var key, Proc p) in All)
		{
			if (!live.Contains(key))
			{
				if (p.WentAt == 0L)
				{
					p.WentAt = now;
					p.Cpu = p.Io = p.Gpu = p.Net = 0.0;
					changed = true;
				}
				else if (now - p.WentAt > StayMs)
				{
					(gone ??= new List<(uint, long)>()).Add(key);
				}
			}
		}
		foreach ((uint, long) k in gone ?? new List<(uint, long)>())
		{
			All.Remove(k);
			changed = true;
		}
		return changed;
	}

	internal static bool Came(Proc p, long now) => p.CameAt != 0L && now - p.CameAt < StayMs;

	// Who started it, if that one still runs (an id is used again: the parent is always the older one).
	internal Proc? ParentOf(Proc p, Dictionary<uint, Proc> byPid) => p.Row.Parent != 0u && p.Row.Parent != p.Row.Pid && byPid.TryGetValue(p.Row.Parent, out Proc? q) && q.Row.Started <= p.Row.Started ? q : null;

	public void Dispose()
	{
		_table.Dispose();
		_gpu?.Dispose();
		Net.Dispose();
	}
}

internal static unsafe class ProcessFacts
{
	private static readonly ConcurrentDictionary<string, (string About, string Company, string Version)> Files = new ConcurrentDictionary<string, (string, string, string)>(StringComparer.OrdinalIgnoreCase);

	private static readonly ConcurrentDictionary<string, string> Accounts = new ConcurrentDictionary<string, string>();

	private static readonly string WindowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";

	internal static ProcFacts Ask(ProcessRow r)
	{
		ProcFacts f = new ProcFacts();
		if (r.Pid <= 4u)
		{
			f.User = "SYSTEM";
			f.Critical = f.Windows = true;
			f.About = r.Pid == 0u ? "The time the processor has nothing to do" : "Windows itself, with its drivers";
			return f;
		}
		f.Path = ProcessPaths.Of(r.Pid, r.Started);
		f.Windows = ActivityModel.IsPartOfWindows(r.Name, f.Path, r.Session, WindowsDir);
		nint h = OpenProcess(0x1000u, false, r.Pid);
		if (h != 0)
		{
			try
			{
				byte* b = stackalloc byte[4096];
				if (NtQueryInformationProcess(h, 60, b, 4096, out int need) == 0)
				{
					f.Command = Text(b);
				}
				else if (need is > 4096 and < 200000)
				{
					byte[] more = new byte[need];
					fixed (byte* m = more)
					{
						f.Command = NtQueryInformationProcess(h, 60, m, need, out _) == 0 ? Text(m) : "";
					}
				}
				f.Critical = IsProcessCritical(h, out bool critical) && critical;
				if (IsWow64Process2(h, out ushort guest, out ushort host))
				{
					f.Bits = guest == 0x14C ? "x86" : guest == 0x1C4 ? "ARM" : host == 0xAA64 ? "ARM64" : "x64";
				}
				byte level = 0;
				if (NtQueryInformationProcess(h, 61, &level, 1, out _) == 0 && level != 0)
				{
					f.Guard = (level & 7) == 1 ? "Protected (light)" : "Protected";
				}
				uint n = 260;
				char* full = (char*)b;
				if (GetPackageFullName(h, ref n, full) == 0)
				{
					f.Package = new string(full);
				}
				if (OpenProcessToken(h, 8u, out nint token))
				{
					Owner(token, f, b);
					CloseHandle(token);
				}
			}
			finally
			{
				CloseHandle(h);
			}
		}
		if (f.Path != null)
		{
			(f.About, f.Company, f.Version) = About(f.Path);
		}
		return f;
	}

	private static string Text(byte* unicode) => *(char**)(unicode + 8) == null ? "" : new string(*(char**)(unicode + 8), 0, *(ushort*)unicode / 2);

	private static void Owner(nint token, ProcFacts f, byte* b)
	{
		if (GetTokenInformation(token, 1, b, 4096, out _))
		{
			string sid = new SecurityIdentifier(*(nint*)b).Value;
			f.User = Accounts.GetOrAdd(sid, NameOf);
		}
		if (GetTokenInformation(token, 25, b, 4096, out _))
		{
			byte* sid = *(byte**)b;
			uint rid = *(uint*)(sid + 8 + 4 * (sid[1] - 1));
			f.Level = rid switch { < 0x1000u => "Untrusted", < 0x2000u => "Low", < 0x2100u => "Medium", < 0x3000u => "Medium+", < 0x4000u => "High", _ => "System" };
		}
		if (GetTokenInformation(token, 29, b, 4096, out _) && *(int*)b != 0)
		{
			f.Level = "App container";
		}
		f.Elevated = GetTokenInformation(token, 20, b, 4, out _) && *(int*)b != 0;
	}

	private static string NameOf(string sid)
	{
		switch (sid)
		{
			case "S-1-5-18": return "SYSTEM";
			case "S-1-5-19": return "LOCAL SERVICE";
			case "S-1-5-20": return "NETWORK SERVICE";
		}
		try
		{
			string full = new SecurityIdentifier(sid).Translate(typeof(NTAccount)).Value;
			return full.Substring(full.LastIndexOf('\\') + 1);
		}
		catch
		{
			return sid;
		}
	}

	// A program can be replaced by a newer one while we run: what is kept belongs to the file of that moment.
	internal static string Stamp(string path)
	{
		try { return new FileInfo(path) is { Exists: true } f ? path + "|" + f.LastWriteTimeUtc.Ticks + "|" + f.Length : path + "|"; }
		catch { return path + "|"; }
	}

	internal static (string About, string Company, string Version) About(string path) => Files.GetOrAdd(Stamp(path), static (_, p) =>
	{
		try
		{
			FileVersionInfo v = FileVersionInfo.GetVersionInfo(p);
			return ((v.FileDescription ?? "").Trim(), (v.CompanyName ?? "").Trim(), (v.FileVersion ?? "").Trim());
		}
		catch
		{
			return ("", "", "");
		}
	}, path);

	internal static (int Users, int Gdis) Objects(uint pid)
	{
		nint h = OpenProcess(0x1000u, false, pid);
		if (h == 0)
		{
			return (0, 0);
		}
		(int, int) r = (GetGuiResources(h, 1u), GetGuiResources(h, 0u));
		CloseHandle(h);
		return r;
	}

	[DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, uint pid);
	[DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);
	[DllImport("kernel32.dll")] private static extern bool IsProcessCritical(nint h, out bool critical);
	[DllImport("kernel32.dll")] private static extern bool IsWow64Process2(nint h, out ushort guest, out ushort host);
	[DllImport("kernel32.dll")] private static extern int GetPackageFullName(nint h, ref uint size, char* name);
	[DllImport("user32.dll")] private static extern int GetGuiResources(nint h, uint what);
	[DllImport("advapi32.dll")] private static extern bool OpenProcessToken(nint h, uint access, out nint token);
	[DllImport("advapi32.dll")] private static extern bool GetTokenInformation(nint token, int what, byte* into, int size, out int got);
	[DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(nint h, int what, byte* into, int size, out int got);
}

// What can be done to a process. Each one is named by its id and the time it started, so a new process that got the id of
// one that ended is never touched.
internal static class ProcessActs
{
	internal enum Care { None, PartOfWindows, Never }

	private static readonly HashSet<string> Heart = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "system", "registry", "memory compression", "secure system", "smss.exe", "csrss.exe", "wininit.exe", "winlogon.exe", "services.exe", "lsass.exe", "lsaiso.exe", "dwm.exe", "idle" };

	// What stands between a click and the end of this process.
	internal static Care CareOf(Proc p) => CareOf(p.Row.Pid, p.Row.Name, p.Facts, p.Launcher);

	internal static Care CareOf(uint pid, string name, ProcFacts f, bool launcher) => pid <= 4u || f.Critical || launcher || Heart.Contains(name) ? Care.Never : (f.Windows && !name.Equals("conhost.exe", StringComparison.OrdinalIgnoreCase)) || f.Guard.Length > 0 ? Care.PartOfWindows : Care.None;

	internal static bool End(Proc p) => CareOf(p) != Care.Never && SlipstreamEase.End(p.Row.Pid, p.Row.Started);

	// A process with all it started, the youngest first.
	internal static List<Proc> Family(Proc p, IEnumerable<Proc> all)
	{
		List<Proc> found = new List<Proc> { p };
		List<Proc> live = all.Where(x => !x.Gone).ToList();
		for (int i = 0; i < found.Count; i++)
		{
			Proc one = found[i];
			found.AddRange(live.Where(c => c.Row.Parent == one.Row.Pid && c.Row.Pid != one.Row.Pid && c.Row.Started >= one.Row.Started && !found.Contains(c)));
		}
		found.Reverse();
		return found;
	}

	private static nint Open(Proc p, uint access)
	{
		nint h = p.Row.Pid <= 4u ? 0 : OpenProcess(access | 0x1000u, false, p.Row.Pid);
		if (h != 0 && (!GetProcessTimes(h, out long started, out _, out _, out _) || started != p.Row.Started))
		{
			CloseHandle(h);
			return 0;
		}
		return h;
	}

	internal static bool Suspend(Proc p, bool on)
	{
		nint h = on && CareOf(p) == Care.Never ? 0 : Open(p, 0x0800u);
		if (h == 0)
		{
			return false;
		}
		bool ok = (on ? NtSuspendProcess(h) : NtResumeProcess(h)) >= 0;
		CloseHandle(h);
		return ok;
	}

	internal static readonly (string Name, uint Class)[] Priorities = { ("Realtime", 0x100u), ("High", 0x80u), ("Above normal", 0x8000u), ("Normal", 0x20u), ("Below normal", 0x4000u), ("Low", 0x40u) };

	internal static string PriorityName(int basePriority) => basePriority switch { >= 24 => "Realtime", >= 13 => "High", >= 10 => "Above normal", >= 8 => "Normal", >= 5 => "Below normal", _ => "Low" };

	internal static uint PriorityOf(Proc p)
	{
		nint h = Open(p, 0u);
		uint c = h == 0 ? 0u : GetPriorityClass(h);
		CloseHandle(h);
		return c;
	}

	internal static bool SetPriority(Proc p, uint cls)
	{
		nint h = CareOf(p) == Care.Never && !p.Launcher ? 0 : Open(p, 0x0200u);
		uint was = h == 0 ? 0u : GetPriorityClass(h);
		bool ok = h != 0 && SetPriorityClass(h, cls) && GetPriorityClass(h) == cls;
		if (!ok && was != 0u && GetPriorityClass(h) != was)
		{
			SetPriorityClass(h, was);   // (without administrator rights Windows makes High out of Realtime and says nothing)
		}
		CloseHandle(h);
		return ok;
	}

	internal static (ulong Mine, ulong All) Processors(Proc p)
	{
		nint h = Open(p, 0u);
		nuint mine = 0, all = 0;
		if (h != 0)
		{
			GetProcessAffinityMask(h, out mine, out all);
			CloseHandle(h);
		}
		return (mine, all);
	}

	internal static bool SetProcessors(Proc p, ulong mask)
	{
		nint h = mask == 0uL || CareOf(p) == Care.Never ? 0 : Open(p, 0x0200u);
		bool ok = h != 0 && SetProcessAffinityMask(h, (nuint)mask);
		CloseHandle(h);
		return ok;
	}

	// Gives back what it does not need right now.
	internal static bool Trim(Proc p)
	{
		nint h = CareOf(p) == Care.Never && !p.Launcher ? 0 : Open(p, 0x0500u);
		bool ok = h != 0 && K32EmptyWorkingSet(h);
		CloseHandle(h);
		return ok;
	}

	// "C:\x y\a.exe" -b  ->  what comes after the program
	internal static string ArgumentsOf(string command)
	{
		string c = command.TrimStart();
		if (c.StartsWith('"'))
		{
			int end = c.IndexOf('"', 1);
			return end < 0 ? "" : c.Substring(end + 1).Trim();
		}
		int exe = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase), space = c.IndexOf(' ', exe > 0 ? exe : 0);
		return space < 0 ? "" : c.Substring(space + 1).Trim();
	}

	// The whole memory of a process in a file, for whoever wants to look at a hang. Null: it did not work, and why.
	internal static string? Dump(Proc p, bool whole, out string error)
	{
		string dir = Path.Combine(Path.GetTempPath(), "Win81Layer dumps");
		Directory.CreateDirectory(dir);
		string file = Path.Combine(dir, Path.GetFileNameWithoutExtension(p.Row.Name) + $" {DateTime.Now:yyyy-MM-dd HH.mm.ss}.dmp");
		uint kind = whole ? 0x1806u : 0x1000u;
		if (!p.Launcher)
		{
			return HangDump.Write((int)p.Row.Pid, file, kind, out _, out error) ? file : null;
		}
		string said = "";
		bool ok = Inspector.AskEach(60000, l => said = l.Length > 1 ? l[1] : "", default, "dump", p.Row.Pid.ToString(), kind.ToString(), file).GetAwaiter().GetResult() && said.Length == 0 && File.Exists(file);
		error = said;
		return ok ? file : null;
	}

	[DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, uint pid);
	[DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);
	[DllImport("kernel32.dll")] private static extern bool GetProcessTimes(nint h, out long started, out long ended, out long kernel, out long user);
	[DllImport("kernel32.dll")] private static extern uint GetPriorityClass(nint h);
	[DllImport("kernel32.dll")] private static extern bool SetPriorityClass(nint h, uint cls);
	[DllImport("kernel32.dll")] private static extern bool GetProcessAffinityMask(nint h, out nuint mine, out nuint all);
	[DllImport("kernel32.dll")] private static extern bool SetProcessAffinityMask(nint h, nuint mask);
	[DllImport("kernel32.dll")] private static extern bool K32EmptyWorkingSet(nint h);
	[DllImport("ntdll.dll")] private static extern int NtSuspendProcess(nint h);
	[DllImport("ntdll.dll")] private static extern int NtResumeProcess(nint h);
}
