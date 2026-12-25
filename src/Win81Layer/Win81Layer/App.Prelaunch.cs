#nullable enable

using System;
using System.IO;
using System.Threading;

namespace Win81Layer;

// The sign-in shortcut: the supervisor starts the shell as its very first act, before it builds its own application object.
// Measured on real sign-ins the supervisor spent 3.5 to 5 s loading WPF before its launch call, and the shell (about 2 s of
// its own) only started after that. RunSupervisor takes over the process started here and watches it like any other.
public partial class App
{
	private static int _prelaunchPid;

	private static IntPtr _prelaunchHandle;

	private static DateTime _prelaunchUtc;

	internal static void PrelaunchShell()
	{
		try
		{
			if (Mutex.TryOpenExisting("Local\\Win81Layer.Supervisor.v2", out Mutex? other))
			{
				other.Dispose();
				return;   // another supervisor already looks after the shell
			}
			if (SupervisorShellCount() > 0 || UnhealthyBootCount() >= SafeModeThreshold)
			{
				return;   // a shell is up, or recent starts failed: the supervisor loop decides, with safe mode if needed
			}
			DateTime at = DateTime.UtcNow;
			if (InteractiveProcessLauncher.TryStartManagedShell(Environment.ProcessPath!, "--autostart --managed", out int pid, out IntPtr handle, out string error))
			{
				_prelaunchUtc = at;
				_prelaunchHandle = handle;
				_prelaunchPid = pid;
				BootTimeline.Mark("shell started ahead");
			}
			else
			{
				Logger.Log("Supervisor: early shell start failed, the normal path follows: " + error);
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Supervisor: early shell start failed, the normal path follows: " + ex.Message);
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
