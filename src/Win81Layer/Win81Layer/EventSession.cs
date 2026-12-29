#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace Win81Layer;

// Windows' own event tracing, listened to as it happens: no driver, nothing written to disk. It costs nothing while no
// session runs, and needs administrator rights. The events arrive on a thread of the session's own.
internal sealed unsafe class EventSession : IDisposable
{
	internal delegate void Handler(ref Record e);

	// One event. The pointer is good only during the call.
	internal ref struct Record
	{
		public Guid Provider;
		public ushort Id;
		public byte Version;
		public uint Pid, Tid;
		public long Time;   // file time
		public byte* Data;
		public int Length;

		private int _at;

		public readonly bool Has(int bytes) => _at + bytes <= Length;

		public uint U32() { uint v = Has(4) ? Unsafe.ReadUnaligned<uint>(Data + _at) : 0u; _at += 4; return v; }

		public ushort U16() { ushort v = Has(2) ? Unsafe.ReadUnaligned<ushort>(Data + _at) : (ushort)0; _at += 2; return v; }

		public ulong U64() { ulong v = Has(8) ? Unsafe.ReadUnaligned<ulong>(Data + _at) : 0uL; _at += 8; return v; }

		public void Skip(int bytes) => _at += bytes;

		public ReadOnlySpan<byte> Bytes(int count)
		{
			if (!Has(count))
			{
				return default;
			}
			ReadOnlySpan<byte> s = new ReadOnlySpan<byte>(Data + _at, count);
			_at += count;
			return s;
		}

		// A text that ends with a zero, as it lies there; nothing is copied.
		public ReadOnlySpan<char> Text()
		{
			if (_at >= Length)
			{
				return default;
			}
			char* p = (char*)(Data + _at);
			int most = (Length - _at) / 2, n = 0;
			while (n < most && p[n] != 0)
			{
				n++;
			}
			_at += (n + 1) * 2;
			return new ReadOnlySpan<char>(p, n);
		}

		public void Sid()
		{
			if (Has(8))
			{
				_at += 8 + 4 * Data[_at + 1];
			}
		}
	}

	internal static readonly Guid Files = new Guid("edd08927-9cc4-4e65-b970-c2560fb5c289");

	internal static readonly Guid Registry = new Guid("70eb4f03-c1de-4f73-a051-33d13d5413bd");

	internal static readonly Guid Network = new Guid("7dd42a49-5329-4832-8dfd-43d979153a88");

	internal static readonly Guid Processes = new Guid("22fb2cd6-0e7b-422b-a0c7-2fad1fd0e716");

	internal const string LiveName = "Win81Layer live events", MeterName = "Win81Layer network meter";

	private readonly string _name;

	private readonly Handler _handler;

	private ulong _session, _trace;

	private GCHandle _self;

	private Thread? _thread;

	private int _stopped, _closing, _ended;

	// Windows hands nothing over any more: it was stopped, by us or by somebody else.
	internal bool Ended => Volatile.Read(ref _ended) != 0;

	internal long Lost;   // events Windows could not hand over

	private EventSession(string name, Handler handler)
	{
		_name = SettingsStore.ReadOnlyDiagnostics ? name + " " + Environment.ProcessId : name;   // (a test leaves the running launcher's alone)
		_handler = handler;
	}

	// Null: error says why (5: no administrator rights).
	internal static EventSession? Start(string name, IReadOnlyList<(Guid Provider, ulong Keywords)> what, Handler handler, int bufferKb, out int error)
	{
		EventSession s = new EventSession(name, handler);
		error = s.Open(what, bufferKb);
		if (error != 0)
		{
			s.Dispose();
			return null;
		}
		return s;
	}

	private int Open(IReadOnlyList<(Guid Provider, ulong Keywords)> what, int bufferKb)
	{
		byte* p = stackalloc byte[Size];
		Fill(p, _name, bufferKb);
		int r = StartTrace(out _session, _name, p);
		if (r == 183)   // left over from a launcher that ended without a word
		{
			StopByName(_name);
			Fill(p, _name, bufferKb);
			r = StartTrace(out _session, _name, p);
		}
		if (r != 0)
		{
			_session = 0uL;
			return r;
		}
		Mark(true);
		int ok = 0;
		foreach ((Guid provider, ulong keywords) in what)
		{
			Guid g = provider;
			int e = EnableTraceEx2(_session, &g, 1u, 5, keywords, 0uL, 0u, null);
			ok += e == 0 ? 1 : 0;
			r = e != 0 ? e : r;
		}
		if (ok == 0)
		{
			return r == 0 ? 87 : r;
		}
		_self = GCHandle.Alloc(this);
		byte* log = stackalloc byte[448];
		new Span<byte>(log, 448).Clear();
		fixed (char* name = _name)
		{
			*(char**)(log + 8) = name;
			*(uint*)(log + 28) = 0x10000100u;   // as it happens, in the event record's form
			*(nint*)(log + 424) = (nint)(delegate* unmanaged<byte*, void>)&OnRecord;
			*(nint*)(log + 440) = GCHandle.ToIntPtr(_self);
			_trace = OpenTrace(log);
		}
		if (_trace is ulong.MaxValue or 0xFFFFFFFFuL)
		{
			_trace = 0uL;
			return Marshal.GetLastWin32Error() is int e && e != 0 ? e : 87;
		}
		ulong trace = _trace;
		_thread = new Thread((ThreadStart)delegate
		{
			ulong h = trace;
			ProcessTrace(&h, 1u, null, null);
			Volatile.Write(ref _ended, 1);
		}) { IsBackground = true, Name = "Events", Priority = ThreadPriority.AboveNormal };
		_thread.Start();
		return 0;
	}

	private const int Size = 120 + 2 * 128;

	private static void Fill(byte* p, string name, int bufferKb)
	{
		new Span<byte>(p, Size).Clear();
		*(uint*)p = Size;
		*(uint*)(p + 40) = 1u;        // the precise clock
		*(uint*)(p + 44) = 0x20000u;
		*(uint*)(p + 48) = (uint)bufferKb;
		*(uint*)(p + 52) = 8u;
		*(uint*)(p + 56) = 64u;
		*(uint*)(p + 64) = 0x100u;    // as it happens, no file
		*(uint*)(p + 68) = 1u;        // handed over every second at the latest
		*(uint*)(p + 116) = 120u;
	}

	[UnmanagedCallersOnly]
	private static void OnRecord(byte* r)
	{
		try
		{
			if (GCHandle.FromIntPtr(*(nint*)(r + 104)).Target is EventSession s && Volatile.Read(ref s._stopped) == 0)
			{
				Record e = new Record
				{
					Provider = *(Guid*)(r + 24),
					Id = *(ushort*)(r + 40),
					Version = r[42],
					Tid = *(uint*)(r + 8),
					Pid = *(uint*)(r + 12),
					Time = *(long*)(r + 16),
					Length = *(ushort*)(r + 86),
					Data = *(byte**)(r + 96)
				};
				s._handler(ref e);
			}
		}
		catch
		{
			// an event nobody understands is left out
		}
	}

	// What waits in half-full buffers is handed over now (by itself it can take a second or two on a quiet PC).
	internal void Push()
	{
		byte* p = stackalloc byte[Size];
		Fill(p, _name, 64);
		if (_session != 0uL && Volatile.Read(ref _closing) == 0)
		{
			ControlTrace(_session, null, p, 3u);
		}
	}

	// What Windows had to drop so far.
	internal long CountLost()
	{
		byte* p = stackalloc byte[Size];
		Fill(p, _name, 64);
		if (_session != 0uL && ControlTrace(_session, null, p, 0u) == 0)
		{
			Lost = *(uint*)(p + 88) + *(uint*)(p + 100);
		}
		return Lost;
	}

	public void Dispose()
	{
		if (Interlocked.Exchange(ref _closing, 1) != 0)
		{
			return;
		}
		if (_session != 0uL)
		{
			byte* p = stackalloc byte[Size];
			Fill(p, _name, 64);
			ControlTrace(_session, null, p, 1u);
			Mark(false);
		}
		Thread? t = _thread;
		GCHandle self = _self;
		ulong trace = _trace;
		if (t != null)
		{
			// what happened until now is still handed over; then the thread ends by itself
			ThreadPool.UnsafeQueueUserWorkItem(delegate
			{
				t.Join(3000);
				Volatile.Write(ref _stopped, 1);
				CloseTrace(trace);
				if (t.Join(10000) && self.IsAllocated)
				{
					self.Free();
				}
			}, null);
			return;
		}
		Volatile.Write(ref _stopped, 1);
		if (trace != 0uL)
		{
			CloseTrace(trace);
		}
		if (self.IsAllocated)
		{
			self.Free();
		}
	}

	private static int StopByName(string name)
	{
		byte* p = stackalloc byte[Size];
		Fill(p, name, 64);
		return ControlTrace(0uL, name, p, 1u);
	}

	// A session outlives its program. This mark tells the next start of the launcher that one may still run.
	private static string MarkPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "live-events.on");

	private static int _running;

	private static void Mark(bool on)
	{
		int now = on ? Interlocked.Increment(ref _running) : Interlocked.Decrement(ref _running);
		if (SettingsStore.ReadOnlyDiagnostics || (on ? now != 1 : now != 0))
		{
			return;
		}
		try
		{
			if (on)
			{
				File.WriteAllText(MarkPath, "");
			}
			else
			{
				File.Delete(MarkPath);
			}
		}
		catch
		{
		}
	}

	internal static void StopLeftOver()
	{
		try
		{
			if (!SettingsStore.ReadOnlyDiagnostics && File.Exists(MarkPath) && Volatile.Read(ref _running) == 0)
			{
				Logger.Log($"Live events: a session of the last run was stopped ({StopByName(LiveName)}, {StopByName(MeterName)})");
				File.Delete(MarkPath);
			}
		}
		catch
		{
		}
	}

	[DllImport("advapi32.dll", EntryPoint = "StartTraceW", CharSet = CharSet.Unicode)] private static extern int StartTrace(out ulong session, string name, byte* properties);

	[DllImport("advapi32.dll", EntryPoint = "ControlTraceW", CharSet = CharSet.Unicode)] private static extern int ControlTrace(ulong session, string? name, byte* properties, uint what);

	[DllImport("advapi32.dll")] private static extern int EnableTraceEx2(ulong session, Guid* provider, uint what, byte level, ulong any, ulong all, uint timeout, void* parameters);

	[DllImport("advapi32.dll", EntryPoint = "OpenTraceW", SetLastError = true)] private static extern ulong OpenTrace(byte* logfile);

	[DllImport("advapi32.dll")] private static extern int ProcessTrace(ulong* handles, uint count, void* from, void* to);

	[DllImport("advapi32.dll")] private static extern int CloseTrace(ulong trace);
}
