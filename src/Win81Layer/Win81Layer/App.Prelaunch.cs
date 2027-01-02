#nullable enable

using System;
using System.IO;
using System.Threading;

namespace Win81Layer;

// The supervisor's side of the sign-in shortcut (EarlyShell): the first wait for the shell it started.
public partial class App
{
	// Only for --leansupervisortest: the way the shell was started before EarlyShell, up to the mark that ends it.
	internal static void RehearseOldStart(string program)
	{
		if (SupervisorShellCount() >= 0 && UnhealthyBootCount() < SafeModeThreshold
			&& InteractiveProcessLauncher.TryStartManagedShell(program, "/c exit 7", out _, out string _))
		{
			BootTimeline.Mark("shell started ahead");
		}
	}

	private static void SupervisorSettle(DateTime launchUtc, int launchedPid)
	{
		if (SupervisorWaitHealthy(launchUtc, launchedPid, TimeSpan.FromSeconds(45.0)))
		{
			_supManagedLaunchUtc = launchUtc;   // track for young-death detection (a heartbeat can be stamped mid-boot)
			Logger.Log("Supervisor: shell is healthy.");
			BootTimeline.Mark("shell healthy");
			BootTimeline.Close("shell healthy");
			try { ElevatedToo.Write(Environment.ProcessPath!); } catch (Exception ex) { Logger.Log("Names for programs of the administrator: " + ex.Message); }
			return;
		}
		NoteUnhealthyBoot();
		Logger.Log($"Supervisor: shell pid={launchedPid} did not become healthy in 45s (unhealthy boot #{UnhealthyBootCount()} in window) - force-killing by pid and retrying.");
		NoticesSwitch.Back();
		SupervisorKillPid(launchedPid);
		SupervisorKillShells();
		Thread.Sleep(3000);
	}

	private static int _steadyPid;

	private static long _steadySince;

	private static int _guardTries;

	private static long _guardTriedAt;

	// This supervisor was started by the small guard: what it saw goes to the log, and a launcher that stands still is dumped at
	// the first look instead of after another 12 s.
	private static void SupervisorAfterWatch()
	{
		if (SmallGuard.AfterWatch(Environment.GetCommandLineArgs()) is not SmallGuard.Seen seen)
		{
			return;
		}
		try
		{
			if (seen.Hung)
			{
				Logger.Log($"Supervisor: called by the small guard: no heartbeat from shell pid {seen.Pid} for 15 s");
				HangDump.ExpectHang(seen.Pid);
				return;
			}
			ExitForensics.Critical("shell-exited", ExitForensics.FormatShellExit(seen.Pid, seen.ExitCode, seen.Ended, seen.Started, -1.0, ExitForensics.ReadBreath(ExitForensics.RoleShell)) + "; seen by the small guard", ExitForensics.StateRunning, logLine: true);
		}
		catch (Exception ex)
		{
			Logger.Log("Supervisor: the small guard's note failed: " + ex.Message);
		}
	}

	// The launcher is stable: the small guard takes over and this process ends (SmallGuard). False: stay.
	private bool SupervisorHandOver()
	{
		int pid = Heartbeat.ReadSectionPid();
		long now = Environment.TickCount64;
		if (pid != _steadyPid)
		{
			_steadyPid = pid;
			_steadySince = now;
		}
		bool ending = SessionEndPolicy.Hold(_supSession, DateTime.UtcNow, SessionEndPolicy.ShuttingDown()) != null;
		if (!SmallGuard.Due(pid, now - _steadySince, ending, _guardTries, now - _guardTriedAt))
		{
			return false;
		}
		if (!SmallGuard.Start(AppContext.BaseDirectory, pid, "v1", CleanExitMarkerPath, out string how, out _))
		{
			_guardTries++;
			_guardTriedAt = now;
			Logger.Log("Supervisor: the small guard did not take over (" + how + "), this process stays");
			return false;
		}
		Logger.Log($"Supervisor: shell pid={pid} is stable; the small guard looks after it now ({how}), this process ends");
		ExitForensics.WriteBreath(ExitForensics.StateExited, "handed over", "to the small guard, " + how);
		Dispatcher.BeginInvoke(new Action(() => Shutdown(SmallGuard.HandedOver)));
		return true;
	}
}
