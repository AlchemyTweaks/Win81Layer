#nullable enable

using System;
using System.IO;
using System.Runtime;
using System.Threading;

namespace Win81Layer;

// What a second processor core can do for the shell's start while the first one builds the bars. Program.Main calls it before
// WPF is loaded.
//
// 1. .NET's own start profile (ProfileOptimization): about 2,000 small methods, nearly all of them generics over WPF's and our
//    own types, cannot be compiled ahead of time with the program, so every start compiles them again, one by one, at the moment
//    the UI thread needs them. The runtime notes which ones a start used and compiles them on a background thread at the next
//    one. The file holds names of methods and nothing about the user; the runtime makes a new one after every update of the
//    program and does nothing on a machine with a single core.
// 2. The settings, which the application's resources ask for before the first window.
internal static class HeadStart
{
	internal const string TestSwitch = "--head-start";   // <folder> [settings|profile]: for the tests, with a folder of their own

	private const string FileName = "start.profile";

	internal static void Begin(string[] args)
	{
		try
		{
			int test = Array.IndexOf(args, TestSwitch);
			string? what = test >= 0 && test + 2 < args.Length ? args[test + 2] : null;
			string dir;
			if (test >= 0 && test + 1 < args.Length)
			{
				dir = args[test + 1];
			}
			else if (Array.IndexOf(args, "--autostart") >= 0)
			{
				dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer");
				if (File.GetLastWriteTimeUtc(Path.Combine(dir, "unhealthy-boots.txt")) > DateTime.UtcNow.AddMinutes(-15.0))
				{
					return;   // the last start failed: this one goes the plain way
				}
			}
			else
			{
				return;
			}
			if (what != "settings" && Directory.Exists(dir))
			{
				ProfileOptimization.SetProfileRoot(dir);
				ProfileOptimization.StartProfile(FileName);
			}
			if (what != "profile" && Environment.ProcessorCount > 1)
			{
				new Thread(Settings) { IsBackground = true, Name = "Settings ahead" }.Start();
			}
		}
		catch
		{
			// only speed: the start does the same work itself
		}
	}

	private static void Settings()
	{
		try
		{
			SettingsStore.Load();
		}
		catch
		{
		}
	}
}
