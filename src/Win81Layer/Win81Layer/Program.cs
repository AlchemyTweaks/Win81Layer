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
		App.Main();
	}

	// --leansupervisortest takes the same route so it can prove it; App.OnStartup looks at it first and never supervises.
	internal static bool IsLeanMode(string[] args)
	{
		return Array.IndexOf(args, "--supervisor") >= 0 || Array.IndexOf(args, "--leansupervisortest") >= 0;
	}
}
