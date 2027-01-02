#nullable enable

using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Win81Layer;

// When the user last used a shell surface (Start, the Windows 7 menu, Action Center, a taskbar click, a surface closing).
// Idle maintenance waits for the shell to be unused before it trims, so it never evicts pages the user is about to touch.
internal static class ShellActivity
{
	private static long _lastMs = Environment.TickCount64;

	internal static long LastMs => Interlocked.Read(ref _lastMs);

	internal static void Stamp()
	{
		Interlocked.Exchange(ref _lastMs, Environment.TickCount64);
		Slipstream.Touched();
	}

	private static int _startOpened;

	// True from the first time a Start (Metro or the Windows 7 menu) was shown: what the one compacting collection waits for.
	internal static bool StartOpened => Volatile.Read(ref _startOpened) != 0;

	internal static void NoteStartOpened()
	{
		Volatile.Write(ref _startOpened, 1);
	}
}

// The trim decision, kept free of clocks and Win32 so it can be tested with a fake clock (--perfprobe unit).
// One trim per idle episode: an episode starts with each shell interaction. It trims when no shell surface is open and
// either the input has been idle for 2 minutes or the shell has not been used for 5 minutes, at most once per 10
// minutes. Lock and display-off trim once (2 minutes apart at most, so lock/unlock flapping cannot thrash). Real memory
// pressure trims at most once per 2 minutes, and only after 10 s without input: a trim with the user at the mouse gave back
// no private memory and the pages in use came straight back as faults.
internal sealed class IdleTrimPolicy
{
	internal const long InputIdleMs = 120000L;

	internal const long ShellIdleMs = 300000L;

	internal const long LiteIdleMs = 60000L;

	internal const long MinSpacingMs = 600000L;

	internal const long PressureSpacingMs = 120000L;

	internal const long AsleepSpacingMs = 120000L;

	internal const long PressureInputIdleMs = 10000L;

	internal const long FirstOpenCompactIdleMs = 10000L;

	internal const long ReleaseCompactSpacingMs = 600000L;

	internal const long GrownSpacingMs = 180000L;

	internal const long GrownPauseMs = 5000L;

	internal const long GrownBytes = 12L * 1024 * 1024;

	internal enum Reason
	{
		None,
		Idle,
		Lock,
		DisplayOff,
		Playing,
		Pressure
	}

	private long _lastTrimMs = long.MinValue / 2;

	private long _episodeStamp = long.MinValue;

	private bool _episodeTrimmed;

	private bool _firstOpenCompacted;

	private bool _releaseCompactWanted;

	private long _lastReleaseCompactMs = long.MinValue / 2;

	private long _grownSinceMs = long.MinValue;

	private long _allocatedAtCompact;

	internal long LastTrimMs => _lastTrimMs;

	internal Reason Evaluate(long now, long inputIdleMs, long lastShellActivityMs, bool surfaceOpen, bool pressure, bool lite = false)
	{
		if (lastShellActivityMs != _episodeStamp)
		{
			_episodeStamp = lastShellActivityMs;
			_episodeTrimmed = false;
		}
		if (surfaceOpen)
		{
			return Reason.None;
		}
		if (pressure && inputIdleMs >= PressureInputIdleMs && now - _lastTrimMs >= PressureSpacingMs)
		{
			return Reason.Pressure;
		}
		if (_episodeTrimmed || now - _lastTrimMs < MinSpacingMs)
		{
			return Reason.None;
		}
		if (inputIdleMs >= (lite ? LiteIdleMs : InputIdleMs) || now - lastShellActivityMs >= (lite ? LiteIdleMs : ShellIdleMs))
		{
			return Reason.Idle;
		}
		return Reason.None;
	}

	// The first Start open is what leaves the GC with the most free regions (the search index, the first layout), and after
	// it the shell allocates too little for any other collection to return them. So one compacting collection, once per
	// process, when the surfaces are closed and nobody has touched the keyboard or mouse for a while. True once.
	internal bool FirstOpenCompactDue(long inputIdleMs, bool startOpened, bool surfaceOpen)
	{
		if (_firstOpenCompacted || !startOpened || surfaceOpen || inputIdleMs < FirstOpenCompactIdleMs)
		{
			return false;
		}
		_firstOpenCompacted = true;
		return true;
	}

	// The search index was given back: only now are there free regions again, and with the first collection spent nothing else
	// would return them. So one more compacting collection, on the same terms and at most one per 10 minutes.
	internal void NoteIndexReleased()
	{
		_releaseCompactWanted = true;
	}

	// True once per release (it waits for the 10 minutes, it is not lost).
	internal bool ReleaseCompactDue(long now, long inputIdleMs, bool surfaceOpen)
	{
		if (!_releaseCompactWanted || surfaceOpen || inputIdleMs < FirstOpenCompactIdleMs || now - _lastReleaseCompactMs < ReleaseCompactSpacingMs)
		{
			return false;
		}
		_releaseCompactWanted = false;
		_lastReleaseCompactMs = now;
		return true;
	}

	// With somebody at the PC all day the two minutes without input may never come, and the GC, which has no reason to collect
	// on a machine with free memory, keeps what the shell has thrown away: 36 MB held for 16 in use, twelve minutes after a
	// start. So a collection also when enough has been allocated since the last one, in a pause of the mouse and the keyboard.
	internal bool GrownCompactDue(long now, long inputIdleMs, bool surfaceOpen, long allocatedBytes)
	{
		if (_grownSinceMs == long.MinValue)
		{
			_grownSinceMs = now;   // the start itself is left alone
			return false;
		}
		if (surfaceOpen || inputIdleMs < GrownPauseMs || now - _grownSinceMs < GrownSpacingMs || allocatedBytes - _allocatedAtCompact < GrownBytes)
		{
			return false;
		}
		Compacted(now, allocatedBytes);
		return true;
	}

	// Any compacting collection: the count starts again.
	internal void Compacted(long now, long allocatedBytes)
	{
		_grownSinceMs = now;
		_allocatedAtCompact = allocatedBytes;
	}

	internal Reason EvaluateAsleep(long now, bool surfaceOpen, Reason why)
	{
		if (surfaceOpen || now - _lastTrimMs < AsleepSpacingMs)
		{
			return Reason.None;
		}
		return why;
	}

	internal void Trimmed(long now)
	{
		_lastTrimMs = now;
		_episodeTrimmed = true;
	}
}

// Owns the launcher's own working-set trims (replaces the fixed 45 s EmptyWorkingSet on the taskbar tick, which blocked
// the UI thread 16-39 ms each time and made every Start/Action Center open after idle refault its pages). Driven by the
// shell clock on the UI thread; the trim itself (and an optional compacting GC) runs on the thread pool.
internal sealed class IdleMaintenance : IDisposable
{
	private readonly IdleTrimPolicy _policy = new IdleTrimPolicy();

	private readonly Func<bool> _surfaceOpen;

	private nint _lowMemory;

	private int _trimming;

	private int _logged;

	private int _grown;

	internal static int TrimCount;

	// The one of the running shell.
	internal static IdleMaintenance? Live { get; private set; }

	internal IdleMaintenance(Func<bool> surfaceOpen)
	{
		_surfaceOpen = surfaceOpen;
		Live = this;
		try
		{
			_lowMemory = CreateMemoryResourceNotification(0);   // LowMemoryResourceNotification: signalled while memory is low
		}
		catch
		{
			_lowMemory = IntPtr.Zero;
		}
	}

	// Shell clock tick (UI thread).
	internal void Tick(long now, long inputIdleMs)
	{
		bool open;
		try
		{
			open = _surfaceOpen();
		}
		catch
		{
			open = true;
		}
		IdleTrimPolicy.Reason r = _policy.Evaluate(now, inputIdleMs, ShellActivity.LastMs, open, MemoryPressure(), Lite.On);
		if (r != IdleTrimPolicy.Reason.None)
		{
			Trim(r, now, inputIdleMs);
		}
		else if (Volatile.Read(ref _trimming) == 0 && _policy.FirstOpenCompactDue(inputIdleMs, ShellActivity.StartOpened, open))
		{
			_policy.Compacted(now, GC.GetTotalAllocatedBytes());
			CompactFree("the first Start open");
		}
		else if (Volatile.Read(ref _trimming) == 0 && !Slipstream.Playing && _policy.ReleaseCompactDue(now, inputIdleMs, open))
		{
			_policy.Compacted(now, GC.GetTotalAllocatedBytes());
			CompactFree("something was let go");
		}
		else if (Volatile.Read(ref _trimming) == 0 && !Slipstream.Playing && _policy.GrownCompactDue(now, inputIdleMs, open, GC.GetTotalAllocatedBytes()))
		{
			CompactFree("some use", log: ++_grown <= 12);
		}
	}

	// UI thread, when SystemSearchIndex.MaybeRelease has released the index.
	internal void NoteIndexReleased()
	{
		_policy.NoteIndexReleased();
	}

	// UI thread: a closed window left something that could not be given back at once.
	internal void NoteFreed() => _policy.NoteIndexReleased();

	// UI thread: a closed window was given back with a collection of its own.
	internal void NoteCompacted() => _policy.Compacted(Environment.TickCount64, GC.GetTotalAllocatedBytes());

	internal bool Busy => Volatile.Read(ref _trimming) != 0 || _surfaceOpen();

	// Session lock or display off (UI thread): one trim, rate-limited.
	internal void OnAsleep(bool locked)
	{
		long now = Environment.TickCount64;
		bool open;
		try
		{
			open = _surfaceOpen();
		}
		catch
		{
			open = true;
		}
		IdleTrimPolicy.Reason r = _policy.EvaluateAsleep(now, open, locked ? IdleTrimPolicy.Reason.Lock : IdleTrimPolicy.Reason.DisplayOff);
		if (r != IdleTrimPolicy.Reason.None)
		{
			Trim(r, now, long.MaxValue);
		}
	}

	// A game has come to the front (Slipstream): what the launcher does not need now goes back at once.
	internal void OnPlaying()
	{
		long now = Environment.TickCount64;
		if (_policy.EvaluateAsleep(now, false, IdleTrimPolicy.Reason.Playing) != IdleTrimPolicy.Reason.None)
		{
			Trim(IdleTrimPolicy.Reason.Playing, now, long.MaxValue);
		}
	}

	private void Trim(IdleTrimPolicy.Reason reason, long now, long inputIdleMs)
	{
		_policy.Trimmed(now);
		TaskbarWindow.StopStrayFrameHooks();
		// Item 11: one compacting collection per idle episode, only when nobody is at the keyboard or mouse (a blocking
		// GC also pauses the managed input hook) and the GC holds a fair amount of committed-but-free memory.
		bool compact = false;
		if (reason != IdleTrimPolicy.Reason.Pressure && inputIdleMs >= IdleTrimPolicy.InputIdleMs)
		{
			try
			{
				GCMemoryInfo gi = GC.GetGCMemoryInfo();
				compact = gi.TotalCommittedBytes - gi.HeapSizeBytes > 8L * 1024 * 1024;
			}
			catch
			{
			}
		}
		if (Interlocked.Exchange(ref _trimming, 1) != 0)
		{
			return;
		}
		Interlocked.Increment(ref TrimCount);
		if (compact)
		{
			_policy.Compacted(now, GC.GetTotalAllocatedBytes());
		}
		if (_logged < 40)
		{
			_logged++;
			Logger.Log($"[idle] trim ({reason}{(compact ? ", compacting" : "")}) inputIdle={(inputIdleMs == long.MaxValue ? "-" : (inputIdleMs / 1000) + "s")}");
		}
		if (OwnHandles.News() is string news)
		{
			Logger.Log("[idle] " + news);
		}
		ThreadPool.UnsafeQueueUserWorkItem(delegate
		{
			try
			{
				if (compact)
				{
					GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
				}
				NativeShell.TrimSelf(heaps: reason != IdleTrimPolicy.Reason.Pressure);   // short of memory is where the heaps are slow
			}
			catch
			{
			}
			finally
			{
				Volatile.Write(ref _trimming, 0);
			}
		}, null);
	}

	// Off the UI thread; the blocking collection pauses the managed input hook for about 20 ms, which is why it waits for idle
	// input. No working-set trim here: the pages stay, only the GC's free regions go back.
	private void CompactFree(string after, bool log = true)
	{
		if (Interlocked.Exchange(ref _trimming, 1) != 0)
		{
			return;
		}
		ThreadPool.UnsafeQueueUserWorkItem(delegate
		{
			try
			{
				long before = log ? AfterWindow.Private() : 0L;
				long started = Environment.TickCount64;
				GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
				long took = Environment.TickCount64 - started;
				if (log)
				{
					Logger.Log($"[idle] compacted after {after}: private {before / 1048576} -> {AfterWindow.Private() / 1048576} MB in {took} ms");
				}
			}
			catch
			{
			}
			finally
			{
				Volatile.Write(ref _trimming, 0);
			}
		}, null);
	}

	private bool MemoryPressure()
	{
		try
		{
			if (_lowMemory != IntPtr.Zero && QueryMemoryResourceNotification(_lowMemory, out bool low) && low)
			{
				return true;
			}
			MEMORYSTATUSEX m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
			return GlobalMemoryStatusEx(ref m) && m.dwMemoryLoad >= 85u;
		}
		catch
		{
			return false;
		}
	}

	public void Dispose()
	{
		if (_lowMemory != IntPtr.Zero)
		{
			CloseHandle(_lowMemory);
			_lowMemory = IntPtr.Zero;
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct MEMORYSTATUSEX
	{
		public uint dwLength;
		public uint dwMemoryLoad;
		public ulong ullTotalPhys;
		public ulong ullAvailPhys;
		public ulong ullTotalPageFile;
		public ulong ullAvailPageFile;
		public ulong ullTotalVirtual;
		public ulong ullAvailVirtual;
		public ulong ullAvailExtendedVirtual;
	}

	[DllImport("kernel32.dll")]
	private static extern nint CreateMemoryResourceNotification(int type);

	[DllImport("kernel32.dll")]
	private static extern bool QueryMemoryResourceNotification(nint handle, out bool state);

	[DllImport("kernel32.dll")]
	private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

	[DllImport("kernel32.dll")]
	private static extern bool CloseHandle(nint handle);
}
