#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace Win81Layer;

internal enum EventKind : byte
{
	Files,
	Registry,
	Network,
	Programs
}

internal enum LiveOp : byte
{
	CreateFile, ReadFile, WriteFile, DeleteFile, RenameFile, SetLink, SetInformationFile, QueryInformationFile, QueryDirectory, FlushFile, FileControl, NotifyDirectory, QuerySecurityFile, SetSecurityFile, FileAttributes,
	RegCreateKey, RegOpenKey, RegDeleteKey, RegQueryKey, RegSetValue, RegDeleteValue, RegQueryValue, RegEnumKey, RegEnumValue, RegSetInfoKey, RegFlushKey, RegQuerySecurity, RegSetSecurity, RegQueryValues,
	TcpSend, TcpReceive, TcpConnect, TcpDisconnect, TcpRetransmit, TcpAccept, TcpReconnect, UdpSend, UdpReceive,
	ProcessStart, ProcessExit, LoadImage, ThreadStart, ThreadExit
}

// One thing a program did.
internal struct LiveEvent
{
	public long Time;      // file time
	public long Offset;    // in the file; or the exit code of a program
	public uint Pid, Tid;
	public uint Size;      // bytes
	public uint Status;    // what Windows answered
	public uint Took;      // microseconds, of file work
	public LiveOp Op;
	public EventKind Kind;
	public bool Answered;  // Status is known
	public string Path;
}

// What the programs do, as it happens: files, registry, network, programs that start and end. The newest are kept in a ring;
// the ones a screen shows are copied out of it. Decoding runs on the session's thread.
internal sealed class LiveEvents : IDisposable
{
	internal const int Most = 262144;

	private readonly object _gate = new object();

	private LiveEvent[] _ring = new LiveEvent[8192];

	private long _next;   // the number the next event gets; they are counted from 0

	private EventSession? _session;

	private readonly Dictionary<ulong, long> _open = new Dictionary<ulong, long>();          // work without an answer yet, by request

	// Names by the address of the object. Windows does not say when each of them ends, so the ones nobody asked for in a long
	// time go when there are too many, and the ones in use stay.
	private sealed class NameBook
	{
		private const int Many = 60000;

		private Dictionary<ulong, string> _new = new Dictionary<ulong, string>(), _old = new Dictionary<ulong, string>();

		internal void Set(ulong at, string name)
		{
			if (_new.Count >= Many)
			{
				(_old, _new) = (_new, new Dictionary<ulong, string>());
			}
			_new[at] = name;
		}

		internal string? Of(ulong at)
		{
			if (_new.TryGetValue(at, out string? name))
			{
				return name;
			}
			if (_old.Remove(at, out name))
			{
				Set(at, name);
			}
			return name;
		}

		internal void Remove(ulong at)
		{
			_new.Remove(at);
			_old.Remove(at);
		}

		internal void Clear() => (_new, _old) = (new Dictionary<ulong, string>(), new Dictionary<ulong, string>());
	}

	private readonly NameBook _files = new NameBook(), _byKey = new NameBook(), _keys = new NameBook();   // open files, files by their key, open registry keys

	private readonly Dictionary<string, string> _same = new Dictionary<string, string>(StringComparer.Ordinal);   // one copy of each path

	private readonly Dictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> _sameBySpan;

	private char[] _build = new char[4096];   // a path is put together here first: most of them are there already

	internal LiveEvents() => _sameBySpan = _same.GetAlternateLookup<ReadOnlySpan<char>>();

	private readonly KernelNames _words = new KernelNames();

	private readonly uint _self = (uint)Environment.ProcessId;

	internal bool Running => _session is { Ended: false };

	internal long Next { get { lock (_gate) { return _next; } } }

	// The oldest one still there.
	internal long First { get { lock (_gate) { return Math.Max(0L, _next - _ring.Length); } } }

	internal void Push() => _session?.Push();

	private long _lost;

	internal long Lost => _session is EventSession s ? _lost = s.CountLost() : _lost;

	// 0, or why not: 5 without administrator rights. everything: also the many small questions about files.
	internal int Start(bool everything)
	{
		if (Running)
		{
			return 0;
		}
		Stop();
		_lost = 0L;
		lock (_gate)
		{
			// the addresses of what was closed in the meantime belong to something else now
			_files.Clear();
			_byKey.Clear();
			_keys.Clear();
			_open.Clear();
		}
		List<(Guid, ulong)> what = new List<(Guid, ulong)>
		{
			(EventSession.Files, 0x1FD0uL | (everything ? 0x20uL : 0uL)),
			(EventSession.Registry, everything ? 0xFFFEuL : 0x7740uL),
			(EventSession.Network, 0x30uL),
			(EventSession.Processes, 0x10uL | 0x40uL | (everything ? 0x20uL : 0uL))
		};
		_session = EventSession.Start(EventSession.LiveName, what, On, 256, out int error);
		return error;
	}

	internal void Stop()
	{
		if (_session is EventSession s)
		{
			_lost = s.CountLost();
			_session = null;
			s.Dispose();
		}
	}

	internal void Clear()
	{
		lock (_gate)
		{
			// the numbers go on, so nobody takes a new event for an old one
			long keep = _next;
			_ring = new LiveEvent[8192];
			_base = keep;
			_open.Clear();
		}
	}

	private long _base;   // events before this number were cleared

	internal long From { get { lock (_gate) { return Math.Max(_base, _next - _ring.Length); } } }

	internal bool Get(long number, out LiveEvent e)
	{
		lock (_gate)
		{
			if (number < Math.Max(_base, _next - _ring.Length) || number >= _next)
			{
				e = default;
				return false;
			}
			e = _ring[number % _ring.Length];
			return true;
		}
	}

	// Copies the events from this number on, as many as fit; the number of the first one copied comes back too.
	internal int Copy(ref long from, Span<LiveEvent> into)
	{
		lock (_gate)
		{
			from = Math.Max(from, Math.Max(_base, _next - _ring.Length));
			int n = (int)Math.Min(into.Length, _next - from);
			for (int i = 0; i < n; i++)
			{
				into[i] = _ring[(from + i) % _ring.Length];
			}
			return Math.Max(0, n);
		}
	}

	public void Dispose() => Stop();

	// ---- names that were given before anybody listened: the open files and keys of all programs, by the address of the object

	internal void Know(IEnumerable<(ulong Object, bool Key, string Name)> names)
	{
		// a few at a time: the events and the screen wait for nobody
		foreach ((ulong Object, bool Key, string Name)[] some in names.Chunk(256))
		{
			lock (_gate)
			{
				foreach ((ulong at, bool key, string name) in some)
				{
					NameBook book = key ? _keys : _files;
					if (book.Of(at) == null)
					{
						book.Set(at, key ? KeyName(name) : FileName(name));
					}
				}
			}
		}
	}

	// ---- decoding

	private void Add(ref LiveEvent e, ulong request)
	{
		// (called with the gate held)
		if (_next - _base >= _ring.Length && _ring.Length < Most)
		{
			LiveEvent[] more = new LiveEvent[_ring.Length * 2];
			for (long n = Math.Max(_base, _next - _ring.Length); n < _next; n++)
			{
				more[n % more.Length] = _ring[n % _ring.Length];
			}
			_ring = more;
		}
		_ring[_next % _ring.Length] = e;
		if (request != 0uL)
		{
			if (_open.Count > 20000)
			{
				_open.Clear();   // answers that never came
			}
			_open[request] = _next;
		}
		_next++;
	}

	private string One(string path)
	{
		if (_same.TryGetValue(path, out string? had))
		{
			return had;
		}
		if (_same.Count > 60000)
		{
			_same.Clear();
		}
		_same[path] = path;
		return path;
	}

	private string One(ReadOnlySpan<char> path) => _sameBySpan.TryGetValue(path, out string? had) ? had : One(path.ToString());

	private string One(string a, string between, ReadOnlySpan<char> b)
	{
		int n = a.Length + between.Length + b.Length;
		if (n > _build.Length)
		{
			return One(string.Concat(a, between, b));
		}
		a.CopyTo(_build);
		between.CopyTo(_build.AsSpan(a.Length));
		b.CopyTo(_build.AsSpan(a.Length + between.Length));
		return One(_build.AsSpan(0, n));
	}

	private void On(ref EventSession.Record r)
	{
		lock (_gate)
		{
			if (r.Provider == EventSession.Files)
			{
				OnFile(ref r);
			}
			else if (r.Provider == EventSession.Registry)
			{
				OnKey(ref r);
			}
			else if (r.Provider == EventSession.Network)
			{
				OnNet(ref r);
			}
			else
			{
				OnProgram(ref r);
			}
		}
	}

	private void OnFile(ref EventSession.Record r)
	{
		LiveEvent e = new LiveEvent { Time = r.Time, Pid = r.Pid, Tid = r.Tid, Kind = EventKind.Files, Path = "" };
		bool old = r.Version == 0;
		ulong irp, file, key;
		switch (r.Id)
		{
			case 10:   // a file gets its name
				key = r.U64();
				_byKey.Set(key, FileName(r.Text()));
				return;
			case 11:
				_byKey.Remove(r.U64());
				return;
			case 24:   // the answer
				irp = r.U64();
				ulong extra = r.U64();
				uint status = r.U32();
				if (_open.Remove(irp, out long at) && at >= Math.Max(_base, _next - _ring.Length))
				{
					ref LiveEvent asked = ref _ring[at % _ring.Length];
					asked.Status = status;
					asked.Answered = true;
					asked.Took = (uint)Math.Clamp((r.Time - asked.Time) / 10L, 0L, uint.MaxValue);
					if (asked.Op is LiveOp.ReadFile)
					{
						asked.Size = (uint)Math.Min(extra, uint.MaxValue);
					}
				}
				return;
			case 12:
			case 30:
				irp = r.U64();
				if (old) { r.Skip(8); }
				file = r.U64();
				if (!old) { r.Skip(4); }
				r.Skip(12);
				e.Path = FileName(r.Text());
				_files.Set(file, e.Path);
				if (r.Id == 30)
				{
					return;   // the same request again, for a file that is new
				}
				e.Op = LiveOp.CreateFile;
				break;
			case 15:
			case 16:
				e.Offset = (long)r.U64();
				irp = r.U64();
				if (old) { r.Skip(8); }
				file = r.U64();
				key = r.U64();
				if (!old) { r.Skip(4); }
				e.Size = r.U32();
				e.Path = NameOf(file, key);
				e.Op = r.Id == 15 ? LiveOp.ReadFile : LiveOp.WriteFile;
				break;
			case 26:
			case 27:
			case 28:
				irp = r.U64();
				if (old) { r.Skip(8); }
				file = r.U64();
				key = r.U64();
				r.Skip(8);
				if (!old) { r.Skip(4); }
				r.Skip(4);
				string to = FileName(r.Text());
				if (r.Id == 27)
				{
					string from = NameOf(file, key);
					e.Path = from.Length > 0 && from != to ? One(from, "  →  ", to) : to;
					_files.Set(file, to);
				}
				else
				{
					e.Path = to;
				}
				e.Op = r.Id == 26 ? LiveOp.DeleteFile : r.Id == 27 ? LiveOp.RenameFile : LiveOp.SetLink;
				break;
			case 17:
			case 21:
			case 22:
			case 23:
			case 31:
			case 32:
			case 33:
			case 34:
				irp = r.U64();
				if (old) { r.Skip(8); }
				file = r.U64();
				key = r.U64();
				e.Path = NameOf(file, key);
				e.Op = r.Id switch { 17 => LiveOp.SetInformationFile, 21 => LiveOp.FlushFile, 22 => LiveOp.QueryInformationFile, 23 => LiveOp.FileControl, 31 => LiveOp.SetSecurityFile, 32 => LiveOp.QuerySecurityFile, _ => LiveOp.FileAttributes };
				break;
			case 20:
			case 25:
				irp = r.U64();
				if (old) { r.Skip(8); }
				file = r.U64();
				key = r.U64();
				if (!old) { r.Skip(4); }
				r.Skip(12);
				ReadOnlySpan<char> mask = r.Text();
				string folder = NameOf(file, key);
				e.Path = mask.Length == 0 || mask is "*" ? folder : One(folder, "\\", mask);
				e.Op = r.Id == 20 ? LiveOp.QueryDirectory : LiveOp.NotifyDirectory;
				break;
			case 14:
				r.Skip(8);
				if (old) { r.Skip(8); }
				_files.Remove(r.U64());
				return;
			default:
				return;
		}
		if (e.Pid != _self)
		{
			Add(ref e, irp);
		}
	}

	private string NameOf(ulong file, ulong key) => _files.Of(file) ?? _byKey.Of(key) ?? "";

	private void OnKey(ref EventSession.Record r)
	{
		if (r.Id is < 1 or > 15)
		{
			return;
		}
		LiveEvent e = new LiveEvent { Time = r.Time, Pid = r.Pid, Tid = r.Tid, Kind = EventKind.Registry, Answered = true, Path = "" };
		if (r.Id is 1 or 2)
		{
			ulong parent = r.U64(), key = r.U64();
			e.Status = r.U32();
			r.Skip(4);
			ReadOnlySpan<char> root = r.Text(), rest = r.Text();
			string full = root.Length > 0 ? KeyName(root) : (parent != 0uL ? _keys.Of(parent) : null) ?? "";
			e.Path = rest.Length == 0 ? full : rest[0] == '\\' ? KeyName(rest) : One(full.Length > 0 ? full : "…", "\\", rest);
			if (key != 0uL && e.Status == 0u)
			{
				_keys.Set(key, e.Path);
			}
			e.Op = r.Id == 1 ? LiveOp.RegCreateKey : LiveOp.RegOpenKey;
		}
		else
		{
			ulong key = r.U64();
			e.Status = r.U32();
			int numbers = r.Id switch { 4 or 5 or 7 or 10 or 11 => 2, 8 or 9 => 3, _ => 0 };
			for (int i = 0; i < numbers; i++)
			{
				uint v = r.U32();
				e.Size = i == numbers - 1 ? v : e.Size;
			}
			ReadOnlySpan<char> name = r.Text();
			string at = name.Length > 0 ? KeyName(name) : _keys.Of(key) ?? "";
			if (r.Id is 5 or 6 or 7)
			{
				ReadOnlySpan<char> value = r.Text();
				at = One(at.Length > 0 ? at : "…", "\\", value.Length > 0 ? value : "(Default)");
			}
			if (r.Id == 13)
			{
				_keys.Remove(key);
				return;
			}
			e.Path = at;
			e.Op = r.Id switch
			{
				3 => LiveOp.RegDeleteKey, 4 => LiveOp.RegQueryKey, 5 => LiveOp.RegSetValue, 6 => LiveOp.RegDeleteValue, 7 => LiveOp.RegQueryValue, 8 => LiveOp.RegEnumKey, 9 => LiveOp.RegEnumValue,
				10 => LiveOp.RegQueryValues, 11 => LiveOp.RegSetInfoKey, 12 => LiveOp.RegFlushKey, 14 => LiveOp.RegQuerySecurity, _ => LiveOp.RegSetSecurity
			};
		}
		if (e.Pid != _self)
		{
			Add(ref e, 0uL);
		}
	}

	private void OnNet(ref EventSession.Record r)
	{
		LiveOp op;
		switch (r.Id)
		{
			case 10: case 26: op = LiveOp.TcpSend; break;
			case 11: case 27: op = LiveOp.TcpReceive; break;
			case 12: case 28: op = LiveOp.TcpConnect; break;
			case 13: case 29: op = LiveOp.TcpDisconnect; break;
			case 14: case 30: op = LiveOp.TcpRetransmit; break;
			case 15: case 31: op = LiveOp.TcpAccept; break;
			case 16: case 32: op = LiveOp.TcpReconnect; break;
			case 42: case 58: op = LiveOp.UdpSend; break;
			case 43: case 59: op = LiveOp.UdpReceive; break;
			default: return;
		}
		bool six = r.Id is >= 26 and <= 34 or >= 58;
		LiveEvent e = new LiveEvent { Time = r.Time, Kind = EventKind.Network, Op = op, Pid = r.U32(), Tid = r.Tid, Size = r.U32(), Answered = true };
		int n = six ? 16 : 4;
		ReadOnlySpan<byte> to = r.Bytes(n), from = r.Bytes(n);
		int toPort = Swap(r.U16()), fromPort = Swap(r.U16());
		if (to.Length != n || from.Length != n)
		{
			return;
		}
		e.Path = One(Address(from, fromPort) + "  →  " + Address(to, toPort));
		if (e.Pid != _self)
		{
			Add(ref e, 0uL);
		}
	}

	private static int Swap(ushort port) => (port >> 8) | ((port & 0xFF) << 8);

	internal static string Address(ReadOnlySpan<byte> ip, int port)
	{
		IPAddress a = new IPAddress(ip);
		string s = a.IsIPv4MappedToIPv6 ? a.MapToIPv4().ToString() : a.ToString();
		return s.Contains(':') ? "[" + s + "]:" + port : s + ":" + port;
	}

	private void OnProgram(ref EventSession.Record r)
	{
		LiveEvent e = new LiveEvent { Time = r.Time, Pid = r.Pid, Tid = r.Tid, Kind = EventKind.Programs, Answered = true, Path = "" };
		uint who = 0u;
		switch (r.Id)
		{
			case 1:
				who = r.U32();
				if (r.Version >= 3)
				{
					r.Skip(8 + 8 + 4 + 8 + 4 + 4 + 4 + 4);
					r.Sid();
				}
				else
				{
					r.Skip(8 + 4 + 4 + (r.Version >= 1 ? 4 : 0));
				}
				e.Path = FileName(r.Text());
				e.Op = LiveOp.ProcessStart;
				e.Size = who;     // (the one that began; the event belongs to the one that began it)
				break;
			case 2:
				e.Pid = r.U32();
				r.Skip((r.Version >= 2 ? 8 : 0) + 16);
				e.Offset = (int)r.U32();
				e.Op = LiveOp.ProcessExit;
				break;
			case 5:
				r.Skip(8);
				e.Size = (uint)Math.Min(r.U64(), uint.MaxValue);
				e.Pid = r.U32();
				r.Skip(16);
				e.Path = FileName(r.Text());
				e.Op = LiveOp.LoadImage;
				break;
			case 3:
			case 4:
				e.Pid = r.U32();
				e.Offset = r.U32();
				e.Op = r.Id == 3 ? LiveOp.ThreadStart : LiveOp.ThreadExit;
				break;
			default:
				return;
		}
		if (e.Pid != _self)
		{
			Add(ref e, 0uL);
		}
	}

	// ---- words

	private string FileName(ReadOnlySpan<char> name) => _words.File(name, _build, out int n) ? One(_build.AsSpan(0, n)) : One(_words.File(name));

	private string KeyName(ReadOnlySpan<char> name) => _words.Key(name, _build, out int n) ? One(_build.AsSpan(0, n)) : One(_words.Key(name.ToString()));

	private static readonly string[] Names =
	{
		"CreateFile", "ReadFile", "WriteFile", "DeleteFile", "RenameFile", "SetLink", "SetInformationFile", "QueryInformationFile", "QueryDirectory", "FlushFile", "FileSystemControl", "NotifyChangeDirectory", "QuerySecurityFile", "SetSecurityFile", "ExtendedAttributes",
		"RegCreateKey", "RegOpenKey", "RegDeleteKey", "RegQueryKey", "RegSetValue", "RegDeleteValue", "RegQueryValue", "RegEnumKey", "RegEnumValue", "RegSetInfoKey", "RegFlushKey", "RegQuerySecurity", "RegSetSecurity", "RegQueryMultipleValues",
		"TCP Send", "TCP Receive", "TCP Connect", "TCP Disconnect", "TCP Retransmit", "TCP Accept", "TCP Reconnect", "UDP Send", "UDP Receive",
		"Process Start", "Process Exit", "Load Image", "Thread Start", "Thread Exit"
	};

	internal static string NameOf(LiveOp op) => Names[(int)op];

	// What Windows answered, in the words Process Monitor made known.
	internal static string Answer(in LiveEvent e)
	{
		if (!e.Answered)
		{
			return "";
		}
		if (e.Kind is EventKind.Network or EventKind.Programs)
		{
			return "SUCCESS";
		}
		return e.Status switch
		{
			0u => "SUCCESS",
			0x00000103u => "PENDING",
			0x00000104u => "REPARSE",
			0x0000010Bu => "NOTIFY CLEANUP",
			0x0000010Cu => "NOTIFY ENUM DIR",
			0x00000012Du => "OPLOCK BREAK",
			0x80000005u or 0x00000105u => "BUFFER OVERFLOW",
			0x80000006u => "NO MORE FILES",
			0x8000001Au => "NO MORE ENTRIES",
			0x80000011u => "DEVICE BUSY",
			0xC0000002u => "NOT IMPLEMENTED",
			0xC0000003u => "INVALID INFO CLASS",
			0xC0000008u => "INVALID HANDLE",
			0xC000000Du => "INVALID PARAMETER",
			0xC000000Fu => "NO SUCH FILE",
			0xC0000010u => "INVALID DEVICE REQUEST",
			0xC0000011u => "END OF FILE",
			0xC0000022u => "ACCESS DENIED",
			0xC0000023u => "BUFFER TOO SMALL",
			0xC0000033u => "NAME INVALID",
			0xC0000034u => "NAME NOT FOUND",
			0xC0000035u => "NAME COLLISION",
			0xC000003Au => "PATH NOT FOUND",
			0xC0000043u => "SHARING VIOLATION",
			0xC0000054u => "FILE LOCK CONFLICT",
			0xC0000055u => "LOCK NOT GRANTED",
			0xC0000056u => "DELETE PENDING",
			0xC0000061u => "PRIVILEGE NOT HELD",
			0xC000007Fu => "DISK FULL",
			0xC00000BAu => "IS DIRECTORY",
			0xC00000BBu => "NOT SUPPORTED",
			0xC00000D5u => "FILE RENAMED",
			0xC0000101u => "NOT EMPTY",
			0xC0000103u => "NOT A DIRECTORY",
			0xC0000120u => "CANCELLED",
			0xC0000121u => "CANNOT DELETE",
			0xC000017Cu => "KEY DELETED",
			0xC0000225u => "NOT FOUND",
			0xC0000275u => "NOT REPARSE POINT",
			0xC00000B5u => "TIMEOUT",
			0xC000014Bu => "PIPE BROKEN",
			0xC00000ACu => "PIPE NOT AVAILABLE",
			0xC0000201u or 0xC000020Cu => "DISCONNECTED",
			_ => "0x" + e.Status.ToString("X8")
		};
	}

	internal static bool Failed(in LiveEvent e) => e.Answered && e.Status >= 0xC0000000u && e.Kind is EventKind.Files or EventKind.Registry && e.Status >= 0xC0000000u;

	// The rest there is to say.
	internal static string Detail(in LiveEvent e) => e.Op switch
	{
		LiveOp.ReadFile or LiveOp.WriteFile => "Offset " + e.Offset.ToString("N0") + ", length " + e.Size.ToString("N0"),
		LiveOp.TcpSend or LiveOp.TcpReceive or LiveOp.UdpSend or LiveOp.UdpReceive or LiveOp.TcpRetransmit => "Length " + e.Size.ToString("N0"),
		LiveOp.ProcessStart => "Process " + e.Size,
		LiveOp.ProcessExit => "Exit code " + e.Offset,
		LiveOp.LoadImage => "Size " + e.Size.ToString("N0"),
		LiveOp.ThreadStart or LiveOp.ThreadExit => "Thread " + e.Offset,
		LiveOp.RegSetValue or LiveOp.RegQueryValue => e.Size > 0u ? "Length " + e.Size.ToString("N0") : "",
		_ => ""
	};

}
