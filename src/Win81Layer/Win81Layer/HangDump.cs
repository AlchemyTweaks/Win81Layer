#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Win81Layer;

// The supervisor's record of a hung shell. When the shell's heartbeat stops advancing for 12 s the stacks are written to
// hang-stacks.dmp, and 6 s later, if it is still stuck and the disk has room, a dump with the heap to hang-heap.dmp. Each file
// is overwritten by the next incident, so nothing grows. The stacks dump takes about 0.1 s and the heap dump under 1 s on this
// shell; both run on a thread of their own, so the supervisor's recovery timing does not change. The time is unbiased (a resume
// from sleep is not a hang), and there is one dump per incident. A dump is armed only by the second advance of a shell's beat:
// the first is the stamp OnStartup leaves before the clock runs, so only the second says the clock has really ticked, and a
// shell still starting is left alone. The beat is the shared section's alone: the file's value can only be older, and after a
// clock step backwards it would hide the section's for a while. createdump.exe takes no pid any more: this uses dbghelp from
// System32. Under read-only diagnostics only a pid the test started itself may be dumped.
//
// The folder sits next to %LOCALAPPDATA%\Win81Layer, not inside it: a heap dump is about the shell's private size, and that
// tree is the one the antivirus's boot scan holds locked (which is why the boot assets are next to the exe). A heap dump also
// holds whatever was in memory, sign-in tokens included, so at the next start of a running shell one older than 3 days goes.
internal static class HangDump
{
	internal const long StaleMs = 12000L;

	private const int SecondDumpDelayMs = 6000;

	private const long HeapDumpMinFreeBytes = 4L * 1024L * 1024L * 1024L;

	private const int HeapDumpKeepDays = 3;

	private const string HeapFileName = "hang-heap.dmp";

	// The sample's memory. Pure: no clock and no Win32, so the test drives it with a fake clock.
	internal sealed class Monitor
	{
		private long _lastBeat;

		private int _lastPid;

		private long _lastAdvanceMs;

		private bool _armed;

		internal bool Armed => _armed;

		// The small guard saw this beat move and then stand still for longer than a hang takes: the next look at it dumps.
		internal void Expect(long beat, int pid, long nowMs)
		{
			_lastPid = pid;
			_lastBeat = beat;
			_lastAdvanceMs = nowMs - StaleMs - 1L;
			_armed = pid > 0 && beat > 0L;
		}

		// beat and pid: the shell's newest heartbeat in the section and whose it is; hold: a session end or a clean exit, nothing
		// to record. True: dump now. Any change of the value is an advance, also a smaller one (the clock was set back).
		internal bool Sample(long beat, int pid, long nowMs, bool hold)
		{
			if (pid != _lastPid)
			{
				_lastPid = pid;
				_lastBeat = beat;
				_lastAdvanceMs = nowMs;
				_armed = false;
				return false;
			}
			if (beat != _lastBeat)
			{
				_armed = _lastBeat > 0L && beat > 0L;
				_lastBeat = beat;
				_lastAdvanceMs = nowMs;
				return false;
			}
			if (!_armed || hold || nowMs - _lastAdvanceMs <= StaleMs)
			{
				return false;
			}
			_armed = false;
			return true;
		}
	}

	private static readonly Monitor Watch = new Monitor();

	private static int _busy;

	// The shell the old heap dump was last looked at for: once per shell, also a relaunch under a supervisor that stays up for days.
	private static int _prunedForPid;

	// Only --bootcovertest sets these: its folder and the one pid it may dump.
	internal static string? TestDir;

	internal static int TestAllowedPid;

	internal static string Dir => TestDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer-hangdumps");

	internal const uint StacksType = 0x00000000u /*Normal*/ | 0x00001000u /*WithThreadInfo*/ | 0x00000020u /*WithUnloadedModules*/ | 0x00000100u /*WithProcessThreadData*/ | 0x00020000u /*IgnoreInaccessibleMemory*/;

	internal const uint HeapType = 0x00000200u /*WithPrivateReadWriteMemory*/ | 0x00000001u /*WithDataSegs*/ | 0x00000004u /*WithHandleData*/ | 0x00000020u /*WithUnloadedModules*/ | 0x00000800u /*WithFullMemoryInfo*/ | 0x00001000u /*WithThreadInfo*/ | 0x00040000u /*WithTokenInformation*/ | 0x00020000u /*IgnoreInaccessibleMemory*/;

	internal static void ExpectHang(int pid)
	{
		if (pid > 0 && Heartbeat.ReadSectionPid() == pid)
		{
			Watch.Expect(Heartbeat.ReadSection(Heartbeat.Name), pid, UiStallWatch.NowMs());
		}
	}

	// Called from the supervisor's loop, on its own 4 s cadence (no timer of its own).
	internal static void Sample(bool hold)
	{
		try
		{
			int pid = Heartbeat.ReadSectionPid();
			long beat = pid > 0 ? Heartbeat.ReadSection(Heartbeat.Name) : 0L;
			if (Watch.Sample(beat, pid, UiStallWatch.NowMs(), hold))
			{
				if (pid > 0)
				{
					Begin(pid, () => Heartbeat.ReadSectionPid() == pid && Heartbeat.ReadSection(Heartbeat.Name) == beat);
				}
			}
			else if (Watch.Armed && _prunedForPid != pid)
			{
				_prunedForPid = pid;
				ThreadPool.QueueUserWorkItem(delegate { PruneOldHeapDump(DateTime.UtcNow); });
			}
		}
		catch (Exception ex)
		{
			Logger.Log("[hang-dump] sample failed: " + ex.Message);
		}
	}

	// True when a heap dump past its days was deleted. Any failure leaves it for the next start.
	internal static bool PruneOldHeapDump(DateTime nowUtc)
	{
		try
		{
			if (SettingsStore.ReadOnlyDiagnostics && TestDir == null)
			{
				return false;
			}
			FileInfo heap = new FileInfo(Path.Combine(Dir, HeapFileName));
			if (!heap.Exists || nowUtc - heap.LastWriteTimeUtc <= TimeSpan.FromDays(HeapDumpKeepDays))
			{
				return false;
			}
			heap.Delete();
			Logger.Log($"[hang-dump] old heap dump deleted: over {HeapDumpKeepDays} days");
			return true;
		}
		catch (Exception ex)
		{
			Logger.Log("[hang-dump] old heap dump not deleted: " + ex.Message);
			return false;
		}
	}

	// One at a time: a call into dbghelp that never returns leaves the flag set, so no more dumps this session.
	internal static bool Begin(int pid, Func<bool> stillStuck)
	{
		if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
		{
			return false;
		}
		Thread t = new Thread(delegate ()
		{
			try
			{
				Run(pid, stillStuck);
			}
			catch (Exception ex)
			{
				Logger.Log("[hang-dump] failed: " + ex.Message);
			}
			Interlocked.Exchange(ref _busy, 0);
		})
		{
			IsBackground = true,
			Name = "HangDump"
		};
		t.Start();
		return true;
	}

	private static void Run(int pid, Func<bool> stillStuck)
	{
		Directory.CreateDirectory(Dir);
		string stacks = Path.Combine(Dir, "hang-stacks.dmp");
		bool ok = Write(pid, stacks, StacksType, out long ms, out string error);
		Logger.Log(ok ? $"[hang-dump] shell pid {pid}: heartbeat stale over {StaleMs / 1000L} s, stacks written in {ms} ms, {FileBytes(stacks)} bytes: {stacks}" : $"[hang-dump] shell pid {pid}: stacks dump failed: {error}");
		Thread.Sleep(SecondDumpDelayMs);
		if (!stillStuck())
		{
			return;
		}
		if (TestDir == null && SettingsStore.Load().OwnNotices)
		{
			Logger.Log("[hang-dump] heap dump skipped: the words of notifications would be in it");
			return;
		}
		if (!EnoughDisk())
		{
			Logger.Log("[hang-dump] heap dump skipped: under 4 GB free");
			return;
		}
		string heap = Path.Combine(Dir, HeapFileName);
		ok = Write(pid, heap, HeapType, out ms, out error);
		Logger.Log(ok ? $"[hang-dump] shell pid {pid}: still stuck, heap written in {ms} ms, {FileBytes(heap)} bytes: {heap}" : $"[hang-dump] shell pid {pid}: heap dump failed: {error}");
	}

	private static bool EnoughDisk()
	{
		try
		{
			string? root = Path.GetPathRoot(Dir);
			return !string.IsNullOrEmpty(root) && new DriveInfo(root).AvailableFreeSpace > HeapDumpMinFreeBytes;
		}
		catch
		{
			return false;
		}
	}

	private static long FileBytes(string path)
	{
		try
		{
			return new FileInfo(path).Length;
		}
		catch
		{
			return -1L;
		}
	}

	// By pid, to the given file (written next to it first, so a failed dump never replaces a good one).
	internal static bool Write(int pid, string path, uint dumpType, out long ms, out string error)
	{
		ms = 0L;
		error = "";
		if (SettingsStore.ReadOnlyDiagnostics && (pid != TestAllowedPid || TestAllowedPid == 0))
		{
			error = "refused: read-only diagnostics may only dump the pid the test started";
			return false;
		}
		Stopwatch sw = Stopwatch.StartNew();
		nint process = OpenProcess(0x0400u /*QUERY_INFORMATION*/ | 0x0010u /*VM_READ*/ | 0x0040u /*DUP_HANDLE*/, false, (uint)pid);
		if (process == IntPtr.Zero)
		{
			error = "OpenProcess failed: " + Marshal.GetLastWin32Error();
			return false;
		}
		string temp = path + ".tmp";
		try
		{
			using (FileStream file = new FileStream(temp, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
			{
				if (!MiniDumpWriteDump(process, (uint)pid, file.SafeFileHandle.DangerousGetHandle(), dumpType, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero))
				{
					error = "MiniDumpWriteDump failed: 0x" + Marshal.GetLastWin32Error().ToString("X");
					return false;
				}
			}
			File.Move(temp, path, overwrite: true);
			ms = sw.ElapsedMilliseconds;
			return true;
		}
		catch (Exception ex)
		{
			error = ex.GetType().Name + ": " + ex.Message;
			return false;
		}
		finally
		{
			CloseHandle(process);
			try
			{
				File.Delete(temp);
			}
			catch
			{
			}
		}
	}

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern nint OpenProcess(uint access, bool inherit, uint pid);

	[DllImport("kernel32.dll")]
	private static extern bool CloseHandle(nint handle);

	[DllImport("dbghelp.dll", SetLastError = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern bool MiniDumpWriteDump(nint process, uint pid, nint file, uint type, nint exception, nint userStream, nint callback);
}
