using System;

namespace Win81Layer;

// The entry point (StartupObject in the csproj). The supervisor needs a dispatcher and nothing from the application's
// resources, so it starts without App.InitializeComponent and parses no BAML: it reaches its first log line sooner and
// stays smaller. Every other mode takes the generated App.Main, unchanged, and an unknown switch keeps its fall-through.
internal static class Program
{
	[STAThread]
	public static void Main(string[] args)
	{
		if (Array.IndexOf(args, Inspector.Switch) >= 0)
		{
			Environment.ExitCode = Inspector.Run(args);   // the helper of the Activity window: it looks, answers and ends (first: what it looks for can be any word)
			return;
		}
		if (args.Length > 0 && args[0] == FileNamesHelper.Switch)
		{
			Environment.ExitCode = FileNamesHelper.Run(args);   // writes the lists of file names for Quick Search and ends
			return;
		}
		if (Array.IndexOf(args, WarmStart.Switch) >= 0)
		{
			Environment.ExitCode = WarmStart.Run(System.IO.Path.Combine(AppContext.BaseDirectory, "boot"));
			return;
		}
		BootTimeline.Mark("main");
		if (Array.IndexOf(args, "--supervisor") >= 0)
		{
			EarlyShell.Start();
		}
		else if (args.Length > 0 && args[0] == "--leansupervisortest")
		{
			LeanSupervisorDiagnostics.RehearseEarlyStart(args);
		}
		Run(args);
	}

	// Apart from Main, so that Main can start the shell before anything makes the runtime load App and with it WPF.
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
	private static void Run(string[] args)
	{
		if (IsLeanMode(args))
		{
			App app = new App();
			app.Run();
			return;
		}
		if (Array.Exists(args, a => Array.IndexOf(ReadOnlyTests, a) >= 0))
		{
			// The application's resources read the settings (the look) while they load, which is before App.OnStartup sets
			// this. Without it a test process could write the settings' backup copy and would ignore the look it was asked for.
			SettingsStore.ReadOnlyDiagnostics = true;
		}
		HeadStart.Begin(args);
		App.Main();
	}

	// The offscreen tests: App.OnShellStartup starts each of them read-only.
	private static readonly string[] ReadOnlyTests =
	{
		"--explorer81test", "--contextmenutest", "--starttransitiontest", "--taskbar-runtime-test", "--taskbar-lifecycle-test",
		"--uxpaneltest", "--compositionqueuetest", "--launchperformancetest", "--switcher-edge-test", "--clock-calendar-test",
		"--sound-flyout-test", "--network-flyout-test", "--action-center-test", "--directional-arrow-test", "--weathertiletest",
		"--metrotiletest", "--flagtest", "--win7starttest", "--toasttest", "--looktest", "--seasonaltest", "--seasonaliconstest",
		"--traystatetest", "--traytest", "--pchubtest", "--pcsettingstest", "--cursortest", "--pinsynctest", "--perfprobe",
		"--bootcovertest", "--exitforensicstest", "--widgettest", "--mactest", "--slipstreamtest", "--activitytest", "--speakerstest",
		"--findtest"
	};

	// --leansupervisortest takes the same route so it can prove it; App.OnStartup looks at it first and never supervises.
	internal static bool IsLeanMode(string[] args)
	{
		return Array.IndexOf(args, "--supervisor") >= 0 || Array.IndexOf(args, "--leansupervisortest") >= 0;
	}
}
