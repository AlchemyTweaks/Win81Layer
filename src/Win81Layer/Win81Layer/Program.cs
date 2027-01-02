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
		if (args.Length > 0 && args[0] == NoticesSwitch.Switch)
		{
			NoticesSwitch.Back();   // the setup, or somebody by hand: Windows shows its notifications again. Nothing else is loaded.
			return;
		}
		if (args.Length > 0 && args[0] == "--supervisor")
		{
			NoticesSwitch.Back();   // the launcher is not there, or stands still: first of all this, and only then everything that takes time
		}
		if (args.Length > 0 && args[0] == OwnNotepad.Switch)
		{
			ToolRun.Mark();
			Environment.ExitCode = OwnNotepad.Run();   // Windows started it in the place of Notepad: it hands the file over and ends (first: behind it stands the line of another program)
			return;
		}
		if (args.Length > 0 && args[0] == OwnNotepad.Setup)
		{
			ToolRun.Mark();
			Environment.ExitCode = OwnNotepad.RunSetup(args);   // with administrator rights, on the user's own click, and ends
			return;
		}
		if (Array.IndexOf(args, Inspector.Switch) >= 0)
		{
			ToolRun.Mark();
			Environment.ExitCode = Inspector.Run(args);   // the helper of the Activity window: it looks, answers and ends (first: what it looks for can be any word)
			return;
		}
		if (args.Length > 0 && args[0] == FileNamesHelper.Switch)
		{
			ToolRun.Mark();
			Environment.ExitCode = FileNamesHelper.Run(args);   // writes the lists of file names for Quick Search and ends
			return;
		}
		if (args.Length > 0 && args[0] == MemorySavers.Switch)
		{
			ToolRun.Mark();
			Environment.ExitCode = MemorySavers.Run(args);   // with administrator rights, on the user's own click, and ends
			return;
		}
		if (args.Length > 0 && args[0] == DefendHelper.Switch)
		{
			ToolRun.Mark();
			Environment.ExitCode = DefendHelper.Run(args);   // what Defender leaves out: with administrator rights, on the user's own click, and ends
			return;
		}
		if (args.Length > 0 && args[0] == Rescue.Switch)
		{
			ToolRun.Mark();
			Environment.ExitCode = Rescue.Run(args);   // the page for a screen that shows nothing useful, and ends
			return;
		}
		if (args.Length > 0 && args[0] == WindowsMenu.Switch)
		{
			ToolRun.Mark();
			Environment.ExitCode = WindowsMenu.Run(args);   // Windows' own menu for files, for the windows of files, and ends
			return;
		}
		if (args.Length > 0 && args[0].TrimStart('-', '/').Equals("Embedding", StringComparison.OrdinalIgnoreCase))
		{
			ToolRun.Mark();
			Environment.ExitCode = FilesOnly.Stand();   // Windows asks for the command that opens folders and the launcher is not there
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
			PickerMark.PutBackSoon();   // (a shell that ended hard may have left a hidden file dialog behind: seen again before anything else)
			EarlyShell.Start();
			Stand(Environment.SystemDirectory);
		}
		else if (args.Length > 0 && args[0] == "--leansupervisortest")
		{
			LeanSupervisorDiagnostics.RehearseEarlyStart(args);
		}
		Run(args);
	}

	// Where a process that stays stands (its current directory). Windows renames no folder somebody stands in, and a program started without
	// a folder of its own stands where its starter does: from the launcher's folder, one console would be enough to keep an update from
	// putting the new files there. Only the supervisor and the shell call this: a helper may be handed a file name that counts from
	// the folder it was started in.
	internal static void Stand(string folder)
	{
		try
		{
			Environment.CurrentDirectory = System.IO.Directory.Exists(folder) ? folder : Environment.SystemDirectory;
		}
		catch (Exception)
		{
			// (then it stays where it is, and an update moves what is in the folder instead of the folder)
		}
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
		if (ToolRun.Asked(args))
		{
			App.Main();   // one window with administrator rights, on the user's own click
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
		"--contextmenutest", "--starttransitiontest", "--taskbar-runtime-test", "--taskbar-lifecycle-test",
		"--uxpaneltest", "--compositionqueuetest", "--launchperformancetest", "--switcher-edge-test", "--clock-calendar-test",
		"--sound-flyout-test", "--network-flyout-test", "--action-center-test", "--directional-arrow-test", "--weathertiletest",
		"--metrotiletest", "--flagtest", "--win7starttest", "--toasttest", "--looktest", "--seasonaltest",
		"--traytest", "--pchubtest", "--pcsettingstest", "--cursortest", "--pinsynctest", "--perfprobe",
		"--bootcovertest", "--exitforensicstest", "--widgettest", "--mactest", "--slipstreamtest", "--activitytest", "--speakerstest",
		"--findtest", "--filestest", "--modestest", "--appstest"
	};

	// --leansupervisortest takes the same route so it can prove it; App.OnStartup looks at it first and never supervises.
	internal static bool IsLeanMode(string[] args)
	{
		return Array.IndexOf(args, "--supervisor") >= 0 || Array.IndexOf(args, "--leansupervisortest") >= 0;
	}
}
