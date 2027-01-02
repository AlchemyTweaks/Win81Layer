#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace Win81Layer;

// Windows' performance counters, by their English names in every language.
//
// pdh.dll is taken and let go by hand: to understand a name it reads the names and the explanations of every counter there is,
// 2 MB and more, and keeps them for as long as it is loaded, closed queries or not. The pages that show the numbers end while a
// worker may still be reading, hence the lock, and the end is done by a worker too: nobody waits for it.
internal sealed unsafe class Pdh : IDisposable
{
	internal delegate void Each(ReadOnlySpan<char> instance, double value);

	private static readonly object Door = new object();

	private static nint _library;

	private static int _users;

	private static delegate* unmanaged<char*, nint, nint*, uint> _open;

	private static delegate* unmanaged<nint, char*, nint, nint*, uint> _add;

	private static delegate* unmanaged<nint, uint> _collect, _close;

	private static delegate* unmanaged<nint, uint, nint, long*, uint> _value;

	private static delegate* unmanaged<nint, uint, int*, int*, byte*, uint> _array;

	private static Timer? _letGo;

	internal static double KeepSeconds = 60.0;

	internal static bool QaLoaded => _library != 0;

	private readonly object _use = new object();

	private nint _query;

	private byte* _buf;

	private int _size;

	internal Pdh()
	{
		lock (Door)
		{
			if (_library == 0)
			{
				if (!NativeLibrary.TryLoad("pdh.dll", typeof(Pdh).Assembly, DllImportSearchPath.System32, out _library))
				{
					return;
				}
				_open = (delegate* unmanaged<char*, nint, nint*, uint>)NativeLibrary.GetExport(_library, "PdhOpenQueryW");
				_add = (delegate* unmanaged<nint, char*, nint, nint*, uint>)NativeLibrary.GetExport(_library, "PdhAddEnglishCounterW");
				_collect = (delegate* unmanaged<nint, uint>)NativeLibrary.GetExport(_library, "PdhCollectQueryData");
				_close = (delegate* unmanaged<nint, uint>)NativeLibrary.GetExport(_library, "PdhCloseQuery");
				_value = (delegate* unmanaged<nint, uint, nint, long*, uint>)NativeLibrary.GetExport(_library, "PdhGetFormattedCounterValue");
				_array = (delegate* unmanaged<nint, uint, int*, int*, byte*, uint>)NativeLibrary.GetExport(_library, "PdhGetFormattedCounterArrayW");
			}
			_users++;
		}
		nint q;
		_query = _open(null, 0, &q) == 0 ? q : 0;
		_counted = true;
	}

	private bool _counted;

	internal nint Add(string path)
	{
		nint c;
		lock (_use)
		{
			fixed (char* p = path)
			{
				return _query != 0 && _add(_query, p, 0, &c) == 0 ? c : 0;
			}
		}
	}

	internal bool Collect()
	{
		lock (_use)
		{
			return _query != 0 && _collect(_query) == 0;
		}
	}

	internal double Value(nint counter)
	{
		long* v = stackalloc long[2];
		lock (_use)
		{
			return counter != 0 && _query != 0 && _value(counter, 0x8200u, 0, v) == 0 && *(uint*)v is 0u or 1u ? *(double*)(v + 1) : 0.0;
		}
	}

	internal void All(nint counter, Each each)
	{
		lock (_use)
		{
			if (counter != 0 && _query != 0)
			{
				Each_(counter, each);
			}
		}
	}

	private void Each_(nint counter, Each each)
	{
		int size = _size, count;
		uint r = _array(counter, 0x8200u, &size, &count, _buf);
		if (r == 0x800007D2u)
		{
			NativeMemory.Free(_buf);
			_size = size + 16384;
			_buf = (byte*)NativeMemory.Alloc((nuint)_size);
			size = _size;
			r = _array(counter, 0x8200u, &size, &count, _buf);
		}
		for (int i = 0; r == 0u && i < count; i++)
		{
			byte* e = _buf + i * 24;
			if (*(uint*)(e + 8) is 0u or 1u)
			{
				each(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(*(char**)e), *(double*)(e + 16));
			}
		}
	}

	public void Dispose()
	{
		GC.SuppressFinalize(this);
		ThreadPool.UnsafeQueueUserWorkItem(static p => ((Pdh)p!).End(), this);
	}

	~Pdh() => End();   // (a page that was closed while it was still being made)

	private static void LetGo()
	{
		lock (Door)
		{
			if (_users == 0 && _library != 0)
			{
				NativeLibrary.Free(_library);
				_library = 0;
			}
		}
	}

	private void End()
	{
		lock (_use)
		{
			if (_query != 0)
			{
				_close(_query);
				_query = 0;
			}
			NativeMemory.Free(_buf);
			_buf = null;
			_size = 0;
			lock (Door)
			{
				if (_counted && --_users == 0)
				{
					// (not at once: whoever opens the page again within the minute has its numbers sooner)
					_letGo ??= new Timer(static _ => LetGo(), null, Timeout.Infinite, Timeout.Infinite);
					_letGo.Change((int)(KeepSeconds * 1000.0), Timeout.Infinite);
				}
				_counted = false;
			}
		}
	}
}

// The graphics cards: how busy each is, and with what each process keeps it busy.
internal sealed class GpuMeter : IDisposable
{
	internal sealed class Card
	{
		internal ulong Luid;
		internal string Name = "", Driver = "";
		internal long Memory, Shared;                 // what there is
		internal long Used, SharedUsed;
		internal double Busy;                         // the busiest of its engines, as Windows' Task Manager counts it
		internal readonly Dictionary<string, double> Engines = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
		internal double Celsius, Watts;               // 0: the driver does not say
	}

	private readonly Pdh _pdh = new Pdh();

	private readonly nint _engine, _memory, _shared, _processMemory;

	internal List<Card> Cards { get; private set; } = new List<Card>();   // (a new list when they change: the screen may be reading the old one)

	private long _listed;

	internal readonly Dictionary<uint, (double Busy, long Memory)> ByProcess = new Dictionary<uint, (double, long)>();

	private readonly Dictionary<(uint, ulong, int), double> _perEngine = new Dictionary<(uint, ulong, int), double>();

	private readonly Dictionary<(ulong, int), (double Sum, string Kind)> _all = new Dictionary<(ulong, int), (double, string)>();

	internal GpuMeter()
	{
		_engine = _pdh.Add(@"\GPU Engine(*)\Utilization Percentage");
		_memory = _pdh.Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
		_shared = _pdh.Add(@"\GPU Adapter Memory(*)\Shared Usage");
		_processMemory = _pdh.Add(@"\GPU Process Memory(*)\Dedicated Usage");
		List();
	}

	private void List()
	{
		_listed = Environment.TickCount64;
		List<Card> found = new List<Card>();
		try
		{
			using RegistryKey? root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\DirectX");
			foreach (string sub in root?.GetSubKeyNames() ?? Array.Empty<string>())
			{
				using RegistryKey? k = root!.OpenSubKey(sub);
				if (k?.GetValue("Description") is string name && k.GetValue("AdapterLuid") is long luid && k.GetValue("DedicatedVideoMemory") is var own && Convert.ToInt64(own ?? 0L) is long memory && memory > 0L)
				{
					long v = Convert.ToInt64(k.GetValue("DriverVersion") ?? 0L);
					found.Add(new Card { Luid = (ulong)luid, Name = name, Memory = memory, Shared = Convert.ToInt64(k.GetValue("SharedSystemMemory") ?? 0L), Driver = v == 0L ? "" : $"{(v >> 48) & 0xFFFF}.{(v >> 32) & 0xFFFF}.{(v >> 16) & 0xFFFF}.{v & 0xFFFF}" });
				}
			}
		}
		catch
		{
		}
		if (found.Count > 0)
		{
			Cards = found;
		}
	}

	private static ulong Hex(ReadOnlySpan<char> s, string after, out int end)
	{
		int at = s.IndexOf(after);
		end = -1;
		if (at < 0)
		{
			return 0uL;
		}
		at += after.Length;
		int stop = at;
		while (stop < s.Length && char.IsAsciiHexDigit(s[stop]))
		{
			stop++;
		}
		end = stop;
		return ulong.TryParse(s.Slice(at, stop - at), NumberStyles.HexNumber, null, out ulong v) ? v : 0uL;
	}

	// "pid_1234_luid_0x00000000_0x000150C0_phys_0_eng_0_engtype_3D"
	internal static (uint Pid, ulong Luid, int Engine, string Kind) Parse(ReadOnlySpan<char> s)
	{
		uint pid = 0u;
		if (s.StartsWith("pid_"))
		{
			ReadOnlySpan<char> p = s.Slice(4);
			int e = p.IndexOf('_');
			uint.TryParse(e < 0 ? p : p.Slice(0, e), out pid);
		}
		ulong high = Hex(s, "luid_0x", out int at), low = at > 0 ? Hex(s.Slice(at), "_0x", out _) : 0uL;
		int engine = -1, i = s.IndexOf("_eng_");
		string kind = "";
		if (i >= 0)
		{
			ReadOnlySpan<char> n = s.Slice(i + 5);
			int e = n.IndexOf('_');
			int.TryParse(e < 0 ? n : n.Slice(0, e), out engine);
			int k = n.IndexOf("engtype_");
			kind = k >= 0 ? n.Slice(k + 8).ToString() : "";
		}
		return (pid, high << 32 | low, engine, kind);
	}

	internal void Read()
	{
		if (!_pdh.Collect())
		{
			return;
		}
		ByProcess.Clear();
		_perEngine.Clear();
		_all.Clear();
		_pdh.All(_engine, delegate(ReadOnlySpan<char> name, double v)
		{
			(uint pid, ulong luid, int engine, string kind) = Parse(name);
			_all.TryGetValue((luid, engine), out (double Sum, string Kind) a);
			_all[(luid, engine)] = (a.Sum + v, kind);
			if (v > 0.0)
			{
				// (an engine can be there twice for one process)
				_perEngine.TryGetValue((pid, luid, engine), out double had);
				_perEngine[(pid, luid, engine)] = had + v;
			}
		});
		foreach (((uint pid, _, _), double v) in _perEngine)
		{
			ByProcess.TryGetValue(pid, out (double Busy, long Memory) p);
			ByProcess[pid] = (Math.Max(p.Busy, Math.Min(1.0, v / 100.0)), p.Memory);
		}
		_pdh.All(_processMemory, delegate(ReadOnlySpan<char> name, double v)
		{
			uint pid = Parse(name).Pid;
			ByProcess.TryGetValue(pid, out (double Busy, long Memory) p);
			ByProcess[pid] = (p.Busy, p.Memory + (long)v);
		});
		if (_all.Count > 0 && Environment.TickCount64 - _listed > 15000L && !_all.Keys.Any(k => Cards.Any(c => c.Luid == k.Item1)))
		{
			List();   // the driver was started again: the cards have new numbers
		}
		foreach (Card c in Cards)
		{
			c.Busy = 0.0;
			c.Used = c.SharedUsed = 0L;
			c.Engines.Clear();
			foreach (((ulong luid, _), (double sum, string kind)) in _all)
			{
				if (luid == c.Luid)
				{
					double share = Math.Clamp(sum / 100.0, 0.0, 1.0);
					c.Busy = Math.Max(c.Busy, share);
					string k = kind.Length == 0 ? "Other" : kind;
					c.Engines[k] = Math.Max(c.Engines.GetValueOrDefault(k), share);
				}
			}
			Temperature(c);
		}
		_pdh.All(_memory, delegate(ReadOnlySpan<char> name, double v) { ulong l = Parse(name).Luid; foreach (Card c in Cards) { c.Used += c.Luid == l ? (long)v : 0L; } });
		_pdh.All(_shared, delegate(ReadOnlySpan<char> name, double v) { ulong l = Parse(name).Luid; foreach (Card c in Cards) { c.SharedUsed += c.Luid == l ? (long)v : 0L; } });
	}

	private static unsafe void Temperature(Card c)
	{
		ulong* open = stackalloc ulong[2];
		open[0] = c.Luid;
		open[1] = 0uL;
		if (D3DKMTOpenAdapterFromLuid(open) != 0)
		{
			return;
		}
		uint adapter = (uint)open[1];
		byte* perf = stackalloc byte[64];
		new Span<byte>(perf, 64).Clear();
		byte* q = stackalloc byte[24];
		*(uint*)q = adapter;
		*(uint*)(q + 4) = 62u;            // how the card does
		*(byte**)(q + 8) = perf;
		*(uint*)(q + 16) = 64u;
		if (D3DKMTQueryAdapterInfo(q) == 0)
		{
			// ordinal, memory clock, its limits (2), bandwidths (2), fan, power (tenths of a percent), temperature (tenths of a degree)
			uint t = *(uint*)(perf + 56);
			c.Celsius = t is > 0u and < 1500u ? t / 10.0 : 0.0;
		}
		D3DKMTCloseAdapter(&adapter);
	}

	public void Dispose() => _pdh.Dispose();

	[DllImport("gdi32.dll")] private static extern unsafe int D3DKMTOpenAdapterFromLuid(ulong* open);
	[DllImport("gdi32.dll")] private static extern unsafe int D3DKMTQueryAdapterInfo(byte* query);
	[DllImport("gdi32.dll")] private static extern unsafe int D3DKMTCloseAdapter(uint* adapter);
}

// Bytes to and from the network by process. Windows says it only to a tracing session, so this one runs while the window
// that shows it is open (with administrator rights).
internal sealed class NetMeter : IDisposable
{
	private readonly Dictionary<uint, (long Down, long Up)> _sum = new Dictionary<uint, (long, long)>();

	private EventSession? _session;

	private long _at;

	private readonly object _gate = new object();

	private volatile bool _wanted;

	// Only between Wanted = true and Wanted = false a session can run.
	internal bool Wanted
	{
		set
		{
			_wanted = value;
			if (!value)
			{
				// not on the UI thread: a reading may just be starting it
				ThreadPool.UnsafeQueueUserWorkItem(delegate
				{
					lock (_gate)
					{
						if (!_wanted)
						{
							_session?.Dispose();
							_session = null;
						}
					}
				}, null);
			}
		}
	}

	internal bool Start()
	{
		lock (_gate)
		{
			if (_session is { Ended: true })
			{
				_session.Dispose();
				_session = null;
			}
			if (_session == null && _wanted)
			{
				lock (_sum)
				{
					_sum.Clear();   // (of the last time)
				}
				_session = EventSession.Start(EventSession.MeterName, new[] { (EventSession.Network, 0x30uL) }, On, 64, out _);
				_at = Environment.TickCount64;
			}
			return _session != null;
		}
	}

	private void On(ref EventSession.Record r)
	{
		bool up = r.Id is 10 or 26 or 42 or 58, down = r.Id is 11 or 27 or 43 or 59;
		if (r.Provider != EventSession.Network || !(up || down))
		{
			return;
		}
		uint pid = r.U32(), size = r.U32();
		lock (_sum)
		{
			_sum.TryGetValue(pid, out (long Down, long Up) s);
			_sum[pid] = (s.Down + (down ? size : 0u), s.Up + (up ? size : 0u));
		}
	}

	// Bytes a second since the last call.
	internal Dictionary<uint, double> Take()
	{
		Dictionary<uint, double> d = new Dictionary<uint, double>();
		long now = Environment.TickCount64;
		double secs = Math.Max(0.2, (now - _at) / 1000.0);
		_at = now;
		lock (_sum)
		{
			foreach ((uint pid, (long down, long up)) in _sum)
			{
				d[pid] = (down + up) / secs;
			}
			_sum.Clear();
		}
		return d;
	}

	public void Dispose() => Wanted = false;
}

// What the Performance page shows, read by one thread at a time.
internal sealed unsafe class PcMeter : IDisposable
{
	internal sealed class Disk
	{
		internal int Number;
		internal string Name = "", Letters = "", Kind = "";
		internal long Size;
		internal double Busy, ReadRate, WriteRate, AnswerMs, Queue;
		internal long[] Last = new long[8];
	}

	internal sealed class Wire
	{
		internal string Id = "", Name = "", Card = "", Kind = "", Address4 = "", Address6 = "";
		internal long Speed, Down, Up;
		internal double DownRate, UpRate;
	}

	internal double Cpu, Kernel, Mhz, BaseMhz;

	internal double[] Cores = Array.Empty<double>();

	internal string CpuName = "";

	internal int Sockets, Physical, Logical, L1, L2, L3;

	internal string Virtual = "";   // whether virtual machines can run

	internal int Processes, Threads, Handles;

	internal long All, Used, Installed, Committed, CommitLimit, Cached, Paged, NonPaged, Compressed, Modified, Standby, Free;

	internal string Sticks = "";

	internal List<Disk> Disks { get; private set; } = new List<Disk>();   // (new lists when something comes or goes: the screen may be reading the old ones)

	private uint _letters;

	internal List<Wire> Wires { get; private set; } = new List<Wire>();

	internal readonly GpuMeter Gpu = new GpuMeter();

	private readonly Pdh _pdh = new Pdh();

	private readonly nint _speed, _modified, _standby1, _standby2, _standby3, _free;

	private long[] _idle = Array.Empty<long>(), _kernel = Array.Empty<long>(), _user = Array.Empty<long>();

	private long _wireAt, _wiresListed;

	private NetworkInterface[] _cards = Array.Empty<NetworkInterface>();

	internal PcMeter()
	{
		_speed = _pdh.Add(@"\Processor Information(_Total)\% Processor Performance");
		_modified = _pdh.Add(@"\Memory\Modified Page List Bytes");
		_standby1 = _pdh.Add(@"\Memory\Standby Cache Normal Priority Bytes");
		_standby2 = _pdh.Add(@"\Memory\Standby Cache Reserve Bytes");
		_standby3 = _pdh.Add(@"\Memory\Standby Cache Core Bytes");
		_free = _pdh.Add(@"\Memory\Free & Zero Page List Bytes");
		About();
		FindDisks();
	}

	private void About()
	{
		Logical = Environment.ProcessorCount;
		try
		{
			using RegistryKey? k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
			CpuName = System.Text.RegularExpressions.Regex.Replace(k?.GetValue("ProcessorNameString") as string ?? "", @"\((R|TM)\)|\bCPU\b|@.*$|\d+-Core Processor", " ");
			CpuName = System.Text.RegularExpressions.Regex.Replace(CpuName, @"\s+", " ").Trim();
			BaseMhz = Convert.ToDouble(k?.GetValue("~MHz") ?? 0);
		}
		catch
		{
		}
		int size = 0;
		GetLogicalProcessorInformationEx(0xFFFF, null, ref size);
		byte* b = (byte*)NativeMemory.Alloc((nuint)Math.Max(size, 64));
		if (size > 0 && GetLogicalProcessorInformationEx(0xFFFF, b, ref size))
		{
			for (byte* p = b; p < b + size; p += *(int*)(p + 4))
			{
				switch (*(int*)p)
				{
					case 0: Physical++; break;
					case 3: Sockets++; break;
					case 2:
						int bytes = *(int*)(p + 12);
						switch (p[8]) { case 1: L1 += bytes; break; case 2: L2 += bytes; break; case 3: L3 += bytes; break; }
						break;
				}
				if (*(int*)(p + 4) <= 0)
				{
					break;
				}
			}
		}
		NativeMemory.Free(b);
		// with Hyper-V running, Windows itself is a guest and no longer sees the switch of the firmware
		bool guest = System.Runtime.Intrinsics.X86.X86Base.IsSupported && (System.Runtime.Intrinsics.X86.X86Base.CpuId(1, 0).Ecx & int.MinValue) != 0;
		Virtual = guest ? "on, Hyper-V runs" : IsProcessorFeaturePresent(21u) ? "possible" : "off in the firmware";
		if (GetPhysicallyInstalledSystemMemory(out long kb))
		{
			Installed = kb * 1024L;
		}
		Sticks = ReadSticks();
	}

	// "2 of 4 slots  ·  DDR4 3200 MHz", from what the PC's firmware says
	private static string ReadSticks()
	{
		int size = GetSystemFirmwareTable(0x52534D42u, 0u, null, 0);
		if (size <= 8)
		{
			return "";
		}
		byte[] t = new byte[size];
		fixed (byte* p = t)
		{
			if (GetSystemFirmwareTable(0x52534D42u, 0u, p, size) != size)
			{
				return "";
			}
		}
		return SticksOf(t.AsSpan(8));
	}

	internal static string SticksOf(ReadOnlySpan<byte> t)
	{
		int slots = 0, used = 0, speed = 0, kind = 0;
		for (int i = 0; i + 4 <= t.Length && t[i + 1] >= 4;)
		{
			int length = t[i + 1];
			if (t[i] == 17 && i + length <= t.Length)
			{
				slots++;
				if (length > 0x16 && (t[i + 12] | t[i + 13]) != 0)
				{
					used++;
					int now = length > 0x21 ? t[i + 0x20] | t[i + 0x21] << 8 : 0;
					speed = Math.Max(speed, now != 0 ? now : t[i + 0x15] | t[i + 0x16] << 8);
					kind = t[i + 0x12];
				}
			}
			i += length;
			while (i + 1 < t.Length && (t[i] != 0 || t[i + 1] != 0))
			{
				i++;
			}
			i += 2;
		}
		string k = kind switch { 24 => "DDR3", 26 => "DDR4", 27 => "LPDDR", 28 => "LPDDR2", 29 => "LPDDR3", 30 => "LPDDR4", 34 => "DDR5", 35 => "LPDDR5", _ => "" };
		return slots == 0 ? "" : used + " of " + slots + " slots" + (speed > 0 ? "  ·  " + (k + " " + speed + " MT/s").Trim() : "");
	}

	internal static nint OpenDevice(string path) => CreateFile(path, 0u, 3u, 0, 3u, 0u, 0);

	private void FindDisks()
	{
		Dictionary<int, string> letters = new Dictionary<int, string>();
		List<Disk> found = new List<Disk>();
		uint mask = _letters = GetLogicalDrives();
		byte* o = stackalloc byte[1024];
		for (int i = 0; i < 26; i++)
		{
			string root = (char)('A' + i) + ":";
			if ((mask >> i & 1u) == 0u || GetDriveType(root + "\\") is not (2u or 3u))
			{
				continue;
			}
			nint h = OpenDevice(@"\\.\" + root);
			if (h != -1)
			{
				if (DeviceIoControl(h, 0x2D1080u, null, 0, o, 12, out _, 0) && *(int*)o == 7)
				{
					int n = *(int*)(o + 4);
					letters[n] = letters.TryGetValue(n, out string? had) ? had + " " + root : root;
				}
				CloseHandle(h);
			}
		}
		for (int n = 0; n < 32; n++)
		{
			nint h = OpenDevice(@"\\.\PhysicalDrive" + n);
			if (h == -1)
			{
				continue;
			}
			Disk d = new Disk { Number = n, Letters = letters.GetValueOrDefault(n, "") };
			uint* q = stackalloc uint[3];
			q[0] = q[1] = q[2] = 0u;
			int bus = 0;
			if (DeviceIoControl(h, 0x2D1400u, q, 12, o, 1024, out int got, 0) && got > 32)
			{
				string At(int offset) { int f = *(int*)(o + offset); return f > 0 && f < got ? Marshal.PtrToStringAnsi((nint)(o + f))?.Trim() ?? "" : ""; }
				d.Name = (At(12) + " " + At(16)).Trim();
				bus = *(int*)(o + 28);
			}
			q[0] = 7u;
			bool turns = DeviceIoControl(h, 0x2D1400u, q, 12, o, 12, out got, 0) && got >= 9 && o[8] != 0;
			d.Kind = bus == 17 ? "SSD (NVMe)" : bus == 7 ? "USB" : turns ? "Hard disk" : "SSD";
			if (DeviceIoControl(h, 0x700A0u, null, 0, o, 256, out got, 0) && got >= 32)
			{
				d.Size = *(long*)(o + 24);
			}
			CloseHandle(h);
			if (Disks.FirstOrDefault(x => x.Number == n && x.Name == d.Name && x.Size == d.Size) is Disk same)
			{
				same.Letters = d.Letters;
				d = same;
			}
			found.Add(d);
		}
		Disks = found;
	}

	private void ReadDisks()
	{
		if (GetLogicalDrives() != _letters)
		{
			FindDisks();   // a drive was plugged in or pulled out
		}
		byte* o = stackalloc byte[88];
		foreach (Disk d in Disks)
		{
			nint h = OpenDevice(@"\\.\PhysicalDrive" + d.Number);
			if (h == -1)
			{
				_letters = 0u;   // look again next time
				continue;
			}
			if (DeviceIoControl(h, 0x70020u, null, 0, o, 88, out int got, 0) && got >= 72)
			{
				// bytes read, written, time reading, writing, idle, number of reads, writes, the time of asking
				long[] now = { *(long*)o, *(long*)(o + 8), *(long*)(o + 16), *(long*)(o + 24), *(long*)(o + 32), *(uint*)(o + 40), *(uint*)(o + 44), *(long*)(o + 56) };
				long[] was = d.Last;
				double span = now[7] - was[7];
				if (was[7] != 0L && span > 0.0)
				{
					d.Busy = Math.Clamp(1.0 - (now[4] - was[4]) / span, 0.0, 1.0);
					d.ReadRate = Math.Max(0.0, (now[0] - was[0]) * 1e7 / span);
					d.WriteRate = Math.Max(0.0, (now[1] - was[1]) * 1e7 / span);
					double count = now[5] - was[5] + now[6] - was[6];
					d.AnswerMs = count > 0.0 ? Math.Max(0.0, (now[2] - was[2] + now[3] - was[3]) / count / 10000.0) : 0.0;
				}
				d.Queue = *(uint*)(o + 48);
				d.Last = now;
			}
			CloseHandle(h);
		}
	}

	private static bool Moved(NetworkInterface n)
	{
		try { return n.GetIPStatistics() is { } s && s.BytesReceived > 0L && s.BytesSent > 0L; }
		catch { return false; }
	}

	private void ReadWires()
	{
		long now = Environment.TickCount64;
		if (_wiresListed == 0L || now - _wiresListed > 15000L)
		{
			_wiresListed = now;
			NetworkInterface[] all = NetworkInterface.GetAllNetworkInterfaces();
			_cards = all.Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) && !NetCaps.IsFilter(n.Name, all) && (!NetCaps.IsVirtualAdapter(n) || Moved(n))).ToArray();
			List<Wire> wires = Wires.Where(w => _cards.Any(c => c.Id == w.Id)).ToList();
			foreach (NetworkInterface c in _cards)
			{
				Wire? w = wires.FirstOrDefault(x => x.Id == c.Id);
				if (w == null)
				{
					wires.Add(w = new Wire { Id = c.Id });
				}
				w.Name = c.Name;
				w.Card = c.Description;
				w.Speed = c.Speed;
				w.Kind = c.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : "Ethernet";
				string of(System.Net.Sockets.AddressFamily f) => string.Join(", ", c.GetIPProperties().UnicastAddresses.Where(a => a.Address.AddressFamily == f).Select(a => a.Address.ToString()).Take(2));
				try
				{
					w.Address4 = of(System.Net.Sockets.AddressFamily.InterNetwork);
					w.Address6 = of(System.Net.Sockets.AddressFamily.InterNetworkV6);
				}
				catch
				{
				}
			}
			Wires = wires;
		}
		double secs = _wireAt == 0L ? 0.0 : Math.Max(0.05, (now - _wireAt) / 1000.0);
		_wireAt = now;
		foreach (NetworkInterface c in _cards)
		{
			Wire? w = Wires.FirstOrDefault(x => x.Id == c.Id);
			if (w == null)
			{
				continue;
			}
			try
			{
				IPInterfaceStatistics s = c.GetIPStatistics();
				if (secs > 0.0 && w.Down > 0L)
				{
					w.DownRate = Math.Max(0.0, (s.BytesReceived - w.Down) / secs);
					w.UpRate = Math.Max(0.0, (s.BytesSent - w.Up) / secs);
				}
				w.Down = s.BytesReceived;
				w.Up = s.BytesSent;
			}
			catch
			{
				_wiresListed = 0L;
			}
		}
	}

	private void ReadCpu()
	{
		// more than 64 processors come in groups, each asked by itself
		ushort groups = Math.Max((ushort)1, GetActiveProcessorGroupCount());
		int n = 0;
		for (ushort g = 0; g < groups; g++)
		{
			n += (int)GetActiveProcessorCount(g);
		}
		if (n is < 1 or > 1024)
		{
			return;
		}
		byte* b = stackalloc byte[48 * n];
		for (ushort g = 0, at = 0; g < groups; g++)
		{
			int here = (int)GetActiveProcessorCount(g);
			ushort group = g;
			if (at + here > n || NtQuerySystemInformationEx(8, &group, 2, b + 48 * at, 48 * here, out _) != 0)
			{
				return;
			}
			at += (ushort)here;
		}
		bool first = _idle.Length != n;
		if (first)
		{
			_idle = new long[n];
			_kernel = new long[n];
			_user = new long[n];
			Cores = new double[n];
		}
		double idle = 0.0, all = 0.0, kernel = 0.0;
		for (int i = 0; i < n; i++)
		{
			long id = *(long*)(b + 48 * i), k = *(long*)(b + 48 * i + 8), u = *(long*)(b + 48 * i + 16);
			double di = id - _idle[i], total = k - _kernel[i] + (u - _user[i]);   // (kernel time contains the idle time)
			if (!first && total > 0.0)
			{
				Cores[i] = Math.Clamp(1.0 - di / total, 0.0, 1.0);
				idle += di;
				all += total;
				kernel += Math.Max(0.0, k - _kernel[i] - di);
			}
			(_idle[i], _kernel[i], _user[i]) = (id, k, u);
		}
		if (all > 0.0)
		{
			Cpu = Math.Clamp(1.0 - idle / all, 0.0, 1.0);
			Kernel = Math.Clamp(kernel / all, 0.0, 1.0);
		}
	}

	internal void Read()
	{
		ReadCpu();
		bool pdh = _pdh.Collect();
		if (pdh)
		{
			double p = _pdh.Value(_speed);
			Mhz = p > 0.0 ? BaseMhz * p / 100.0 : BaseMhz;
			Modified = (long)_pdh.Value(_modified);
			Standby = (long)(_pdh.Value(_standby1) + _pdh.Value(_standby2) + _pdh.Value(_standby3));
			Free = (long)_pdh.Value(_free);
		}
		long* perf = stackalloc long[14];
		*(int*)perf = 104;
		if (GetPerformanceInfo(perf, 104))
		{
			long page = perf[10];
			Committed = perf[1] * page;
			CommitLimit = perf[2] * page;
			All = perf[4] * page;
			Used = (perf[4] - perf[5]) * page;
			Cached = perf[6] * page;
			Paged = perf[8] * page;
			NonPaged = perf[9] * page;
			int* counts = (int*)(perf + 11);
			(Handles, Processes, Threads) = (counts[0], counts[1], counts[2]);
		}
		ReadDisks();
		ReadWires();
		Gpu.Read();
	}

	public void Dispose()
	{
		_pdh.Dispose();
		Gpu.Dispose();
	}

	[DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode)] private static extern nint CreateFile(string path, uint access, uint share, nint security, uint how, uint flags, nint template);
	[DllImport("kernel32.dll")] internal static extern bool DeviceIoControl(nint h, uint code, void* into, int intoSize, void* from, int fromSize, out int got, nint overlapped);
	[DllImport("kernel32.dll")] internal static extern bool CloseHandle(nint h);
	[DllImport("kernel32.dll")] internal static extern uint GetLogicalDrives();
	[DllImport("kernel32.dll", EntryPoint = "GetDriveTypeW", CharSet = CharSet.Unicode)] private static extern uint GetDriveType(string root);
	[DllImport("kernel32.dll")] private static extern bool GetLogicalProcessorInformationEx(int relation, byte* into, ref int size);
	[DllImport("kernel32.dll")] private static extern bool IsProcessorFeaturePresent(uint feature);
	[DllImport("kernel32.dll")] private static extern bool GetPhysicallyInstalledSystemMemory(out long kb);
	[DllImport("kernel32.dll")] private static extern int GetSystemFirmwareTable(uint provider, uint table, byte* into, int size);
	[DllImport("kernel32.dll", EntryPoint = "K32GetPerformanceInfo")] private static extern bool GetPerformanceInfo(long* into, int size);
	[DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int what, byte* into, int size, out int got);
	[DllImport("ntdll.dll")] private static extern int NtQuerySystemInformationEx(int what, void* about, int aboutSize, byte* into, int size, out int got);
	[DllImport("kernel32.dll")] private static extern ushort GetActiveProcessorGroupCount();
	[DllImport("kernel32.dll")] private static extern uint GetActiveProcessorCount(ushort group);
}

// Who talks to whom.
internal static unsafe class NetTable
{
	internal sealed record Line(string Protocol, string Local, int LocalPort, string Remote, int RemotePort, string State, uint Pid, bool Six, uint LocalRaw, uint RemoteRaw)
	{
		internal string Key => Protocol + Local + ":" + LocalPort + ">" + Remote + ":" + RemotePort + "/" + Pid;
	}

	private static readonly string[] States = { "", "Closed", "Listening", "Connecting", "Being asked", "Connected", "Closing (1)", "Closing (2)", "Other side closed", "Closing", "Last word", "Just closed", "Deleted" };

	internal static List<Line> Read()
	{
		List<Line> all = new List<Line>();
		Table(all, true, 2);
		Table(all, true, 23);
		Table(all, false, 2);
		Table(all, false, 23);
		return all;
	}

	private static void Table(List<Line> into, bool tcp, int family)
	{
		int size = 65536;
		byte* b = (byte*)NativeMemory.Alloc((nuint)size);
		try
		{
			uint r;
			int tries = 0;
			while ((r = tcp ? GetExtendedTcpTable(b, ref size, false, family, 5, 0u) : GetExtendedUdpTable(b, ref size, false, family, 1, 0u)) == 122u && tries++ < 5)
			{
				NativeMemory.Free(b);
				size += 16384;
				b = (byte*)NativeMemory.Alloc((nuint)size);
			}
			if (r != 0u)
			{
				return;
			}
			bool six = family == 23;
			int count = *(int*)b, step = tcp ? (six ? 56 : 24) : six ? 28 : 12;
			for (int i = 0; i < count; i++)
			{
				byte* e = b + 4 + i * step;
				string Ip(byte* p) => six ? new System.Net.IPAddress(new ReadOnlySpan<byte>(p, 16)).ToString() : new System.Net.IPAddress(new ReadOnlySpan<byte>(p, 4)).ToString();
				int Port(byte* p) => p[0] << 8 | p[1];
				if (tcp && !six)
				{
					int state = *(int*)e;
					bool listens = state == 2;
					into.Add(new Line("TCP", Ip(e + 4), Port(e + 8), listens ? "" : Ip(e + 12), listens ? 0 : Port(e + 16), States[Math.Clamp(state, 0, 12)], *(uint*)(e + 20), false, *(uint*)(e + 4), *(uint*)(e + 12)));
				}
				else if (tcp)
				{
					int state = *(int*)(e + 48);
					bool listens = state == 2;
					into.Add(new Line("TCP 6", Ip(e), Port(e + 20), listens ? "" : Ip(e + 24), listens ? 0 : Port(e + 44), States[Math.Clamp(state, 0, 12)], *(uint*)(e + 52), true, 0u, 0u));
				}
				else
				{
					into.Add(six ? new Line("UDP 6", Ip(e), Port(e + 20), "", 0, "", *(uint*)(e + 24), true, 0u, 0u) : new Line("UDP", Ip(e), Port(e + 4), "", 0, "", *(uint*)(e + 8), false, 0u, 0u));
				}
			}
		}
		finally
		{
			NativeMemory.Free(b);
		}
	}

	// Windows closes only TCP over IPv4 this way. 0: done.
	internal static uint Close(Line l)
	{
		if (l.Protocol != "TCP" || l.RemotePort == 0)
		{
			return 50u;
		}
		uint* row = stackalloc uint[5];
		row[0] = 12u;
		row[1] = l.LocalRaw;
		row[2] = (uint)((l.LocalPort & 0xFF) << 8 | l.LocalPort >> 8);
		row[3] = l.RemoteRaw;
		row[4] = (uint)((l.RemotePort & 0xFF) << 8 | l.RemotePort >> 8);
		return SetTcpEntry(row);
	}

	[DllImport("iphlpapi.dll")] private static extern uint GetExtendedTcpTable(byte* into, ref int size, bool order, int family, int kind, uint reserved);
	[DllImport("iphlpapi.dll")] private static extern uint GetExtendedUdpTable(byte* into, ref int size, bool order, int family, int kind, uint reserved);
	[DllImport("iphlpapi.dll")] private static extern uint SetTcpEntry(uint* row);
}

// What goes to and comes from the disks themselves, all of them together. (What the programs read and write is another
// number: much of it never reaches a disk.) Some 0.1 ms.
internal sealed unsafe class DiskRate
{
	private uint _letters;

	private readonly Dictionary<int, (long Bytes, long At)> _last = new Dictionary<int, (long, long)>();

	private int[] _numbers = Array.Empty<int>();

	// Bytes a second since the last time; 0 the first time.
	internal double Read()
	{
		byte* o = stackalloc byte[88];
		if (PcMeter.GetLogicalDrives() is uint letters && letters != _letters)
		{
			_letters = letters;
			List<int> found = new List<int>();
			for (int n = 0; n < 32; n++)
			{
				nint h = PcMeter.OpenDevice(@"\\.\PhysicalDrive" + n);
				if (h != -1)
				{
					PcMeter.CloseHandle(h);
					found.Add(n);
				}
			}
			_numbers = found.ToArray();
		}
		double all = 0.0;
		foreach (int n in _numbers)
		{
			nint h = PcMeter.OpenDevice(@"\\.\PhysicalDrive" + n);
			if (h == -1)
			{
				_letters = 0u;   // look again next time
				continue;
			}
			if (PcMeter.DeviceIoControl(h, 0x70020u, null, 0, o, 88, out int got, 0) && got >= 72)
			{
				long bytes = *(long*)o + *(long*)(o + 8), at = *(long*)(o + 56);
				if (_last.TryGetValue(n, out (long Bytes, long At) was) && at > was.At && bytes >= was.Bytes)
				{
					all += (bytes - was.Bytes) * 1e7 / (at - was.At);
				}
				_last[n] = (bytes, at);
			}
			PcMeter.CloseHandle(h);
		}
		return all;
	}
}

// The services of Windows and of the programs, and the drivers.
internal static unsafe class ServiceTable
{
	// Filter: Windows puts it between itself and every keyboard, disk and the like. Template: it is a copy that Windows makes for everybody who
	// signs in, from the service of this name, and with another ending each time.
	internal sealed record Service(string Name, string Title, int State, uint Pid, string Start, string Group, string Path, string About, int Accepts, bool Driver = false, string Company = "", string File = "", bool Filter = false, string Template = "")
	{
		// The name under which its start is read, changed and written down.
		internal string Book => Template.Length > 0 ? Template : Name;

		// It is off, so Windows would not start it. (Of a copy only the next one is known to be off: this one goes by how it was made.)
		internal bool Shut => Start == StartWords[(int)Starts.Off] && Template.Length == 0;

		internal bool CanStart => State == 1 && !Shut;

		internal bool OfWindows => Driver || Company.Length > 0 ? Company.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) : File.Length == 0 || File.StartsWith(WindowsDir, StringComparison.OrdinalIgnoreCase);

		internal string StateName => State switch { 1 => "Stopped", 2 => "Starting", 3 => "Stopping", 4 => "Running", 5 => "Continuing", 6 => "Pausing", 7 => "Paused", _ => "" };
	}

	private static readonly string WindowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";

	// Name and process of the services that run.
	internal static Dictionary<uint, List<string>> Hosted()
	{
		Dictionary<uint, List<string>> d = new Dictionary<uint, List<string>>();
		foreach ((string name, string title, int state, uint pid, int accepts) in List(1u, 0x30u))
		{
			if (pid != 0u)
			{
				(d.TryGetValue(pid, out List<string>? l) ? l : d[pid] = new List<string>()).Add(title.Length > 0 ? title : name);
			}
		}
		return d;
	}

	private static List<(string Name, string Title, int State, uint Pid, int Accepts)> List(uint which, uint kinds)
	{
		List<(string, string, int, uint, int)> all = new List<(string, string, int, uint, int)>();
		nint scm = OpenSCManager(null, null, 4u);
		if (scm == 0)
		{
			return all;
		}
		int size = 262144;
		byte* b = (byte*)NativeMemory.Alloc((nuint)size);
		int resume = 0;
		for (int round = 0; round < 8; round++)
		{
			bool done = EnumServicesStatusEx(scm, 0, kinds, which, b, size, out int need, out int count, ref resume, null);
			for (int i = 0; i < count; i++)
			{
				byte* e = b + i * 56;
				all.Add((new string(*(char**)e), new string(*(char**)(e + 8)), *(int*)(e + 20), *(uint*)(e + 44), *(int*)(e + 24)));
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

	private static readonly Dictionary<string, (string Start, string Group, string Path, string About, string Template)> Known = new Dictionary<string, (string, string, string, string, string)>(StringComparer.OrdinalIgnoreCase);

	private static HashSet<string>? _filters;

	internal static void Forget() { lock (Known) { Known.Clear(); _filters = null; } }

	internal static int QaFilters;   // how often their list was read

	// The drivers that Windows hangs on all devices of a kind: keyboards, mice, what is connected by USB, disks. When one of them cannot
	// start, none of these devices does.
	internal static HashSet<string> Filters(Func<string, string, IEnumerable<string>> lines)
	{
		HashSet<string> all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string kind in new[] { "4d36e96b-e325-11ce-bfc1-08002be10318", "4d36e96f-e325-11ce-bfc1-08002be10318", "745a17a0-74d3-11d0-b6fe-00a0c90f57da", "36fc9e60-c465-11cf-8056-444553540000", "4d36e967-e325-11ce-bfc1-08002be10318", "71a27cdd-812a-11d0-bec7-08002be2092f", "4d36e97b-e325-11ce-bfc1-08002be10318" })
		{
			foreach (string value in new[] { "UpperFilters", "LowerFilters" })
			{
				all.UnionWith(lines(AutoLook.Control + @"\Class\{" + kind + "}", value));
			}
		}
		return all;
	}

	private static HashSet<string> Filters()
	{
		lock (Known)
		{
			if (_filters is { } had)
			{
				return had;
			}
		}
		QaFilters++;
		HashSet<string> all = Filters(static (key, name) => RegKeys.Value(key, name, out _) is { } v && RegText.IsText(v.Type) ? RegText.Lines(v.Data).Select(l => l.Trim()).Where(l => l.Length > 0) : Array.Empty<string>());
		lock (Known)
		{
			return _filters = all;
		}
	}

	internal static void Forget(IEnumerable<string> names) { lock (Known) { foreach (string n in names) { Known.Remove(n); } } }

	internal static List<Service> Read() => Read(false);

	internal static List<Service> Read(bool drivers)
	{
		List<Service> all = new List<Service>();
		nint scm = 0;
		HashSet<string>? filters = drivers ? Filters() : null;
		foreach ((string name, string title, int state, uint pid, int accepts) in List(3u, drivers ? 0xBu : 0x30u))
		{
			(string Start, string Group, string Path, string About, string Template) c;
			bool had;
			lock (Known)
			{
				had = Known.TryGetValue(name, out c);
			}
			if (!had)
			{
				scm = scm == 0 ? OpenSCManager(null, null, 1u) : scm;
				c = Config(scm, name);
				lock (Known)
				{
					Known[name] = c;
				}
			}
			string file = FileOf(c.Path, name, drivers), company = "", about = c.About;
			if (drivers || file.Length > 0 && !file.StartsWith(WindowsDir, StringComparison.OrdinalIgnoreCase))
			{
				(company, string says) = MakerOf(file);
				about = about.Length > 0 ? about : says;
			}
			all.Add(new Service(name, title.Length > 0 ? title : name, state, pid, c.Start, c.Group, c.Path, about, accepts, drivers, company, file, filters?.Contains(name) == true, c.Template));
		}
		if (scm != 0)
		{
			CloseServiceHandle(scm);
		}
		return all;
	}

	// "C:\x y\a.exe" -k b, \SystemRoot\System32\drivers\a.sys, System32\drivers\a.sys, \??\C:\a.sys, and nothing at all for a driver in the usual place
	internal static string FileOf(string command, string name, bool driver)
	{
		string c = Environment.ExpandEnvironmentVariables(command).Trim();
		if (c.Length == 0)
		{
			return driver ? WindowsDir + @"System32\drivers\" + name + ".sys" : "";
		}
		if (c.StartsWith('"'))
		{
			int end = c.IndexOf('"', 1);
			c = end > 1 ? c.Substring(1, end - 1) : c.Trim('"');
		}
		else
		{
			int end = c.IndexOf(driver ? ".sys" : ".exe", StringComparison.OrdinalIgnoreCase);
			c = end > 0 ? c.Substring(0, end + 4) : c;
		}
		c = c.StartsWith(@"\??\", StringComparison.Ordinal) ? c.Substring(4) : c.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase) ? WindowsDir + c.Substring(12) : c;
		return c.StartsWith(@"System32\", StringComparison.OrdinalIgnoreCase) || c.StartsWith(@"SysWOW64\", StringComparison.OrdinalIgnoreCase) ? WindowsDir + c : c;
	}

	private static readonly Dictionary<string, (string, string)> Makers = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);

	// Who made a file and what it says it is. Read once; the whole list of drivers takes about a tenth of a second.
	private static (string Company, string Says) MakerOf(string file)
	{
		lock (Makers)
		{
			if (Makers.TryGetValue(file, out (string, string) had))
			{
				return had;
			}
		}
		(string, string) r = ("", "");
		try
		{
			System.Diagnostics.FileVersionInfo v = System.Diagnostics.FileVersionInfo.GetVersionInfo(file);
			r = ((v.CompanyName ?? "").Trim(), (v.FileDescription ?? "").Trim());
		}
		catch
		{
		}
		lock (Makers)
		{
			Makers[file] = r;
		}
		return r;
	}

	// say: also what it says about itself. Of the one that others are made from only the start is asked.
	private static (string Start, string Group, string Path, string About, string Template) Config(nint scm, string name, bool say = true)
	{
		nint s = OpenService(scm, name, 1u);
		if (s == 0)
		{
			return ("", "", "", "", "");
		}
		byte* b = stackalloc byte[8192];
		string start = "", path = "", group = "", about = "", template = "";
		if (QueryServiceConfig(s, b, 8192, out _))
		{
			template = TemplateOf(name, *(int*)b);
			path = new string(*(char**)(b + 16));
			start = *(int*)(b + 4) switch { 2 => "Automatic", 3 => "By hand", 4 => "Off", _ => "With Windows" };
			int k = path.IndexOf(" -k ", StringComparison.OrdinalIgnoreCase);
			group = k > 0 ? path.Substring(k + 4).Split(' ')[0] : "";
		}
		if (start == "Automatic" && QueryServiceConfig2(s, 3, b, 8192, out _) && *(int*)b != 0)
		{
			start = "Automatic (later)";
		}
		if (say && QueryServiceConfig2(s, 1, b, 8192, out _) && *(char**)b != null)
		{
			about = new string(*(char**)b);
		}
		CloseServiceHandle(s);
		if (template.Length > 0)
		{
			// (Windows does not let the start of such a copy be changed, and the next one is made like the one it is made from)
			string from = Config(scm, template, say: false).Start;
			(start, template) = from.Length > 0 ? (from, template) : (start, "");
		}
		return (start, group, path, about, template);
	}

	// "CDPUserSvc_4f2a1" -> "CDPUserSvc", when the kind says that it is a copy for one who is signed in.
	internal static string TemplateOf(string name, int kind) => (kind & 0x80) != 0 && name.LastIndexOf('_') is int cut && cut > 0 ? name.Substring(0, cut) : "";

	// ---- how one starts

	internal enum Starts { Automatic, Later, ByHand, Off }

	internal static readonly string[] StartWords = { "Automatic", "Automatic (later)", "By hand", "Off" };

	// Without these Windows does not start, does not sign in, or is not protected: their start is left alone.
	private static readonly HashSet<string> Vital = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"RpcSs", "RpcEptMapper", "DcomLaunch", "LSM", "SamSs", "Power", "PlugPlay", "BrokerInfrastructure", "SystemEventsBroker", "ProfSvc", "UserManager", "EventLog", "Schedule", "CoreMessagingRegistrar",
		"gpsvc", "CryptSvc", "StateRepository", "AppXSvc", "KeyIso", "VaultSvc", "TrustedInstaller", "Winmgmt", "nsi", "Dhcp", "Dnscache", "NlaSvc", "netprofm", "AudioEndpointBuilder", "Audiosrv", "DeviceInstall",
		"BFE", "mpssvc", "WinDefend", "WdNisSvc", "MDCoreSvc", "Sense", "wscsvc", "SecurityHealthService", "webthreatdefsvc", "SgrmBroker", "wuauserv", "UsoSvc", "WaaSMedicSvc"
	};

	private static readonly string[] Guards = { "Symantec", "Broadcom", "ESET", "Kaspersky", "Bitdefender", "Sophos", "McAfee", "Trend Micro", "Malwarebytes", "CrowdStrike", "SentinelOne", "Avast", "AVG", "F-Secure", "WithSecure", "Norton" };

	// They start when their device is there, so Windows does not count them among its own first ones. Without them nobody can type a password.
	// (mshidumdf and WUDFRd carry the keyboards whose driver is no part of the kernel: those of Bluetooth LE)
	private static readonly HashSet<string> Hands = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"kbdclass", "kbdhid", "i8042prt", "mouclass", "mouhid", "HidUsb", "hidi2c", "hidspi", "HidBth", "mshidumdf", "WUDFRd", "USBXHCI", "Ucx01000", "USBHUB3", "usbhub", "usbehci", "usbohci", "usbuhci", "usbccgp", "hyperkbd", "mpsdrv"
	};

	// Bluetooth itself. Who has another keyboard may want it off, so these are not held, but asked about in words of their own.
	private static readonly HashSet<string> Air = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "BTHUSB", "BTHPORT", "BthEnum", "BthLEEnum" };

	internal static bool Wireless(Service s) => s.Driver && s.Start != StartWords[(int)Starts.Off] && Air.Contains(s.Name);

	// Null: it can be changed. Otherwise why it is left alone. (One that is off already is not held: it could not be put back.)
	internal static string? Fixed(Service s) =>
		s.Driver && s.Start == "With Windows" ? "It starts with Windows itself. Without it this PC may not start." :
		s.Driver && s.Start != StartWords[(int)Starts.Off] && Hands.Contains(s.Name) ? s.Name.Equals("mpsdrv", StringComparison.OrdinalIgnoreCase) ? "The firewall of Windows works through it." : "Keyboard, mouse or USB work through it. Without it nobody could sign in and put it back." :
		s.Driver && s.Start != StartWords[(int)Starts.Off] && s.Filter ? "It stands between Windows and every keyboard, mouse, USB device or disk. Without it none of them would start, and nobody could sign in and put it back. The program it came with takes it out." :
		Vital.Contains(s.Name) || Vital.Contains(s.Name.Split('_')[0]) ? "Windows needs it to start, to sign in or to stay protected." :
		Guards.Any(g => s.Company.Contains(g, StringComparison.OrdinalIgnoreCase)) ? "It belongs to the protection of this PC. Its own program changes it." : null;

	private const string Journal = "services.txt";

	internal static string? QaJournal;

	internal static IAutoDisk? QaKept;   // the lists in memory

	internal static (Func<string, string> Starts, Func<string, Starts, string?> Put)? QaWindows;   // and what Windows would say and do

	// Two lists: the one every account reads and only administrators write, where what is changed now goes, and the own one of before.
	private static IAutoDisk Kept => QaKept ?? (QaJournal != null ? new AutoDisk(Path.GetDirectoryName(QaJournal)) : new AutoDisk(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer"), shared: true));

	private static string JournalName => QaJournal != null ? Path.GetFileName(QaJournal) : Journal;

	// How each service changed here started before, by its name.
	internal static Dictionary<string, Starts> Before()
	{
		try
		{
			return BeforeExactly();
		}
		catch (Exception ex)
		{
			Logger.Log("Services: what was before: " + ex.Message);
			return new Dictionary<string, Starts>(StringComparer.OrdinalIgnoreCase);
		}
	}

	private sealed class DamagedException(string list, IOException why) : IOException(why.Message, why) { internal readonly string List = list; }

	// The same, or an error: a list that could not be read must not be written over.
	private static Dictionary<string, Starts> BeforeExactly()
	{
		Dictionary<string, Starts> d = new Dictionary<string, Starts>(StringComparer.OrdinalIgnoreCase);
		foreach (Dictionary<string, Starts> one in Lists(Kept).Values)
		{
			foreach ((string name, Starts was) in one)
			{
				d.TryAdd(name, was);
			}
		}
		return d;
	}

	// The lists by their names, the one for all accounts first: where both know of a service, that one counts.
	private static SortedDictionary<string, Dictionary<string, Starts>> Lists(IAutoDisk kept)
	{
		SortedDictionary<string, Dictionary<string, Starts>> all = new SortedDictionary<string, Dictionary<string, Starts>>(Comparer<string>.Create(static (a, b) => b.Contains('\\').CompareTo(a.Contains('\\')) is int c && c != 0 ? c : string.CompareOrdinal(a, b)));
		foreach ((string name, byte[] data) in kept.All(JournalName))
		{
			if (Path.GetFileName(name).Equals(JournalName, StringComparison.OrdinalIgnoreCase))
			{
				try { all[name] = Parsed(data); }
				catch (IOException ex) { throw new DamagedException(name, ex); }
			}
		}
		return all;
	}

	// After a power cut a file can have its length and nothing in it but zeros. That is no empty list: whatever it knew would be lost for
	// good with the next change.
	internal static Dictionary<string, Starts> Parsed(byte[] data)
	{
		Dictionary<string, Starts> d = new Dictionary<string, Starts>(StringComparer.OrdinalIgnoreCase);
		string text = System.Text.Encoding.UTF8.GetString(data);
		foreach (string line in text.Split('\n'))
		{
			string[] p = line.Trim('\r', '\uFEFF').Split('|');
			if (p.Length >= 2 && Enum.TryParse(p[1], out Starts was))
			{
				d.TryAdd(p[0], was);
			}
		}
		return text.Contains('\0') || d.Count == 0 && text.Trim('\uFEFF', '\r', '\n', ' ').Length > 0 ? throw new IOException("the list is damaged") : d;
	}

	private static void Remember(IAutoDisk kept, string list, Dictionary<string, Starts> d) =>
		kept.Write(list, System.Text.Encoding.UTF8.GetBytes(string.Concat(d.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p => p.Key + "|" + p.Value + "\r\n"))));

	// From every list that has it.
	private static void Unwritten(IAutoDisk kept, string name)
	{
		foreach ((string list, Dictionary<string, Starts> d) in Lists(kept))
		{
			if (d.Remove(name) && (kept.Spot(list) & AutoSpot.Closed) == 0)
			{
				Remember(kept, list, d);
			}
		}
	}

	// A damaged list stays as it is, under another name, and the next change begins a new one.
	private static string Aside(IAutoDisk kept, DamagedException ex)
	{
		try
		{
			string to = ex.List.Substring(0, ex.List.Length - JournalName.Length) + "damaged " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss", System.Globalization.CultureInfo.InvariantCulture) + " " + JournalName + ".old";
			kept.Write(to, kept.All(JournalName)[ex.List]);
			kept.Delete(ex.List);
			Logger.Log("Services: the list of what was changed here was damaged and is now " + to);
			return "The list of what was changed here before is damaged, so nothing was changed. It was put aside as " + Path.GetFileName(to) + ", and a new one begins with the next try";
		}
		catch (Exception wrong) when (wrong is IOException or UnauthorizedAccessException)
		{
			return "The list of what was changed here before is damaged, so nothing was changed: " + wrong.Message;
		}
	}

	// Somebody else has set it already: when it is as it was before the first change here, there is nothing to remember any more.
	private static void Settled(string name, Starts now)
	{
		lock (Known)
		{
			Known.Remove(name);
		}
		try
		{
			if (BeforeExactly().TryGetValue(name, out Starts first) && first == now)
			{
				Unwritten(Kept, name);
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Services: " + name + ": " + ex.Message);
		}
	}

	// Null: done. What it was before is written down first, so that it can always be put back.
	internal static string? SetStart(Service s, Starts to)
	{
		// (as it starts now, not as the list shows it: another program may have changed it since)
		nint scm = QaWindows != null ? 0 : OpenSCManager(null, null, 1u);
		string now = QaWindows?.Starts(s.Book) ?? (scm == 0 ? "" : Config(scm, s.Book).Start);
		if (scm != 0)
		{
			CloseServiceHandle(scm);
		}
		now = now.Length > 0 ? now : s.Start;
		if (Array.IndexOf(StartWords, now) is int at && (at < 0 || at == (int)to))
		{
			if (at >= 0)
			{
				Settled(s.Book, to);
			}
			return at < 0 ? "Windows starts it in its own way." : null;
		}
		IAutoDisk kept = Kept;
		Dictionary<string, Starts> before;
		try { before = BeforeExactly(); }
		catch (DamagedException ex) { return Aside(kept, ex); }
		catch (Exception ex) { return "What was changed here before could not be read just now, so nothing was changed: " + ex.Message; }
		bool had = before.TryGetValue(s.Book, out Starts first), back = had && first == to;
		if (!had)
		{
			try
			{
				string list = kept.Where(true, false) + JournalName;
				Dictionary<string, Starts> d = Lists(kept).GetValueOrDefault(list) ?? new Dictionary<string, Starts>(StringComparer.OrdinalIgnoreCase);
				d[s.Book] = (Starts)at;
				Remember(kept, list, d);
			}
			catch (Exception ex) { return "What it was could not be written down, so nothing was changed: " + ex.Message; }
		}
		string? wrong = QaWindows != null ? QaWindows.Value.Put(s.Book, to) : Configure(s.Book, to);
		lock (Known)
		{
			Known.Remove(s.Name);   // whoever reads it next sees what is there now
		}
		if (wrong == null ? back : !had)
		{
			try { Unwritten(kept, s.Book); }   // as it was: nothing to remember
			catch (Exception ex) { Logger.Log("Services: " + s.Book + ": " + ex.Message); }
		}
		Logger.Log($"Services: {s.Book}: starts {now} -> {StartWords[(int)to]}: {wrong ?? "done"}");
		return wrong;
	}

	private static string? Configure(string name, Starts to)
	{
		if (ToolRun.Testing && QaJournal == null)
		{
			return "tests change nothing";
		}
		nint scm = OpenSCManager(null, null, 1u), s = scm == 0 ? 0 : OpenService(scm, name, 3u);   // to ask and to change
		int error = s == 0 ? Marshal.GetLastWin32Error() : 0;
		if (s != 0)
		{
			int start = to switch { Starts.Automatic or Starts.Later => 2, Starts.ByHand => 3, _ => 4 };
			error = ChangeServiceConfig(s, uint.MaxValue, (uint)start, uint.MaxValue, 0, 0, 0, 0, 0, 0, 0) ? 0 : Marshal.GetLastWin32Error();
			if (error == 0 && start == 2)
			{
				int later = to == Starts.Later ? 1 : 0;
				ChangeServiceConfig2(s, 3, &later);   // (a driver knows no later)
			}
			CloseServiceHandle(s);
		}
		if (scm != 0)
		{
			CloseServiceHandle(scm);
		}
		return error == 0 ? null : new System.ComponentModel.Win32Exception(error).Message;
	}

	// Null: done, or on its way. Otherwise what Windows said.
	internal static string? Do(Service which, bool start)
	{
		nint scm = OpenSCManager(null, null, 1u), s = scm == 0 ? 0 : OpenService(scm, which.Name, start ? 0x10u : 0x20u);
		int error = s == 0 ? Marshal.GetLastWin32Error() : 0;
		if (s != 0)
		{
			byte* status = stackalloc byte[28];
			error = (start ? StartService(s, 0, 0) : ControlService(s, 1u, status)) ? 0 : Marshal.GetLastWin32Error();
			CloseServiceHandle(s);
		}
		if (scm != 0)
		{
			CloseServiceHandle(scm);
		}
		return error == 0 ? null : error == 1058 && which.Template.Length > 0 ? which.Title + " was not started: " + SvcCare.Unstarted(which, error) + "." : new System.ComponentModel.Win32Exception(error).Message;
	}

	[DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint OpenSCManager(string? machine, string? database, uint access);
	[DllImport("advapi32.dll", EntryPoint = "OpenServiceW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint OpenService(nint scm, string name, uint access);
	[DllImport("advapi32.dll")] private static extern bool CloseServiceHandle(nint h);
	[DllImport("advapi32.dll", EntryPoint = "EnumServicesStatusExW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool EnumServicesStatusEx(nint scm, int level, uint type, uint state, byte* into, int size, out int need, out int count, ref int resume, string? group);
	[DllImport("advapi32.dll", EntryPoint = "QueryServiceConfigW", SetLastError = true)] private static extern bool QueryServiceConfig(nint s, byte* into, int size, out int need);
	[DllImport("advapi32.dll", EntryPoint = "QueryServiceConfig2W", SetLastError = true)] private static extern bool QueryServiceConfig2(nint s, int what, byte* into, int size, out int need);
	[DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfigW", SetLastError = true)] private static extern bool ChangeServiceConfig(nint s, uint type, uint start, uint errors, nint path, nint group, nint tag, nint needs, nint account, nint word, nint title);
	[DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", SetLastError = true)] private static extern bool ChangeServiceConfig2(nint s, int what, void* value);
	[DllImport("advapi32.dll", EntryPoint = "StartServiceW", SetLastError = true)] private static extern bool StartService(nint s, int count, nint args);
	[DllImport("advapi32.dll", SetLastError = true)] private static extern bool ControlService(nint s, uint what, byte* status);
}
