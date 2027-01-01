#nullable enable

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;

namespace Win81Layer;

// Win81Watch.exe (src\Win81Watch): a native program of 1 MB that looks after a launcher which has proved stable, so the
// supervisor, a .NET process of 20 MB, does not have to stay for the rest of the day. The supervisor starts it and leaves; it
// starts the supervisor again the moment the launcher ends or its heartbeat stands still, and says what it saw (AfterWatch).
// Without the file, or when it does not answer, the supervisor stays, as it always did.
internal static class SmallGuard
{
	internal const string FileName = "Win81Watch.exe";

	// The same program under the launcher's name, as Windows lists it; a folder without it uses the first one.
	internal const string Named = "AlchemyGuard.exe";

	internal const string Switch = "--after-watch";

	// The supervisor's exit code when it left on purpose: the launcher logs that instead of an alarm.
	internal const int HandedOver = 88;

	// Past the time in which a launcher that dies counts as a failed start (90 s), and past the busy start of the desktop.
	internal const long SteadyMs = 120000L;

	internal const long TryAgainMs = 1800000L;

	internal const int Tries = 3;

	private const int AlreadyThere = 2;

	// steadyMs: how long the supervisor has seen this very launcher healthy. sinceTryMs: since a guard last did not start.
	internal static bool Due(int pid, long steadyMs, bool sessionEnding, int tries, long sinceTryMs)
	{
		return pid > 0 && steadyMs >= SteadyMs && !sessionEnding && tries < Tries && (tries == 0 || sinceTryMs >= TryAgainMs);
	}

	// name: "v1" for the running launcher, anything else in a test (Win81Watch.c). True when a guard looks after pid now.
	internal static bool Start(string folder, int pid, string name, string marker, out string how, out int guard)
	{
		guard = 0;
		string exe = Path.Combine(folder, Named);
		if (!File.Exists(exe))
		{
			exe = Path.Combine(folder, FileName);
		}
		if (!File.Exists(exe))
		{
			how = FileName + " is not there";
			return false;
		}
		try
		{
			using EventWaitHandle ready = new EventWaitHandle(false, EventResetMode.ManualReset, "Local\\Win81Layer.WatchReady." + name);
			using Process? p = Process.Start(new ProcessStartInfo(exe, $"{pid} {name} \"{marker}\"") { UseShellExecute = false, WorkingDirectory = folder });
			if (p == null)
			{
				how = "it did not start";
				return false;
			}
			for (int waited = 0; waited < 5000; waited += 50)
			{
				if (ready.WaitOne(50))
				{
					guard = p.Id;
					how = "pid " + p.Id;
					return !p.HasExited;
				}
				if (p.HasExited)
				{
					how = p.ExitCode == AlreadyThere ? "one is already there" : "it ended with " + p.ExitCode;
					return p.ExitCode == AlreadyThere;
				}
			}
			p.Kill();
			how = "no answer in 5 s";
			return false;
		}
		catch (Exception ex)
		{
			how = ex.Message;
			return false;
		}
	}

	internal sealed record Seen(int Pid, uint ExitCode, DateTime Started, DateTime Ended)
	{
		internal bool Hung => ExitCode == 259u;   // still running, without a heartbeat
	}

	// What the guard saw, from the command line it started the supervisor with.
	internal static Seen? AfterWatch(string[] args)
	{
		int at = Array.IndexOf(args, Switch);
		if (at < 0 || at + 4 >= args.Length || !int.TryParse(args[at + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int pid)
			|| !uint.TryParse(args[at + 2], NumberStyles.None, CultureInfo.InvariantCulture, out uint code)
			|| !long.TryParse(args[at + 3], NumberStyles.None, CultureInfo.InvariantCulture, out long born)
			|| !long.TryParse(args[at + 4], NumberStyles.None, CultureInfo.InvariantCulture, out long ended))
		{
			return null;
		}
		try
		{
			return new Seen(pid, code, DateTime.FromFileTimeUtc(born), DateTime.FromFileTimeUtc(ended));
		}
		catch (ArgumentOutOfRangeException)
		{
			return null;
		}
	}
}
