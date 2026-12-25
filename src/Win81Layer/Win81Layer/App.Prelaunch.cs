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
			return;
		}
		NoteUnhealthyBoot();
		Logger.Log($"Supervisor: shell pid={launchedPid} did not become healthy in 45s (unhealthy boot #{UnhealthyBootCount()} in window) - force-killing by pid and retrying.");
		SupervisorKillPid(launchedPid);
		SupervisorKillShells();
		Thread.Sleep(3000);
	}
}
