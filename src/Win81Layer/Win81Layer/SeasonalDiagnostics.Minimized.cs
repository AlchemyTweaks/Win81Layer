#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;

namespace Win81Layer;

// Part of --slipstreamtest: programs that rest while they are minimized. Only programs the test started itself are changed.
internal static partial class SeasonalDiagnostics
{
	private static void MinimizedChecks(List<ProcessRow> own, (uint, bool, uint)[] was, Func<(uint, bool, uint)[]> now, Action<string, bool, string> check)
	{
		check("minimized-turn", MinimizedRest.Decide(false, true, false, 0.0) == MinimizedRest.Next.Forget && MinimizedRest.Decide(true, false, false, 0.0) == MinimizedRest.Next.Forget
			&& MinimizedRest.Decide(true, true, true, 0.0) == MinimizedRest.Next.Later && MinimizedRest.Decide(true, true, false, -1.0) == MinimizedRest.Next.Measure
			&& MinimizedRest.Decide(true, true, false, 0.5) == MinimizedRest.Next.Later && MinimizedRest.Decide(true, true, false, 0.02) == MinimizedRest.Next.Rest, "seen, loud and working programs stay as they are");
		check("minimized-who", new[] { @"C:\Apps\Notion.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe", @"C:\Apps\Spotify.exe" }.All(MinimizedRest.Fits)
			&& !new[] { "", @"C:\Apps\Discord.exe", @"C:\Apps\WindowsTerminal.exe", @"C:\Apps\Code.exe", @"C:\Apps\obs64.exe", @"C:\Apps\Teams.exe", Path.Combine(Environment.SystemDirectory, "mspaint.exe") }.Any(MinimizedRest.Fits), "");
		string path = ProcessPaths.Of(own[0].Pid, own[0].Started) ?? "";
		int n = SlipstreamEase.Hold(own);
		(uint, bool, uint)[] held = now();
		bool noted = File.ReadAllText(SlipstreamEase.QaFile!).Contains("\"Rested\":[{", StringComparison.Ordinal);
		SlipstreamEase.Apply(own);   // a game that starts now does not take their state for the usual one
		SlipstreamEase.Wake(@"C:\Another\program.exe");
		bool still = now().SequenceEqual(held);
		SlipstreamEase.Wake(path);
		check("minimized-rest-and-back", n == 2 && held[0] == (0x4000u, true, 2u) && held[2] == was[2] && noted && still && now().SequenceEqual(was) && !File.Exists(SlipstreamEase.QaFile), string.Join(" ", was) + " -> " + string.Join(" ", held) + " -> " + string.Join(" ", now()));
		SlipstreamEase.Hold(own);
		bool put = SlipstreamEase.QaRecover();
		check("minimized-back-by-next-start", put && now().SequenceEqual(was), "");
		// the program itself, a browser say, has already given its helper full speed again when the window comes back
		SlipstreamEase.SetCalm(own[0].Pid, own[0].Started, true);
		(uint, bool, uint)[] calm = now();
		SlipstreamEase.Hold(own);
		SlipstreamEase.SetCalm(own[0].Pid, own[0].Started, false);
		SlipstreamEase.Wake(null);
		check("minimized-others-win", calm[0].Item2 && now().SequenceEqual(was), string.Join(" ", now()));

		HashSet<uint> me = new HashSet<uint> { (uint)Environment.ProcessId };
		bool none = MinimizedRest.OutOfSight(me);
		Window w = new Window { Left = 100, Top = -3000, Width = 300, Height = 200, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Title = "test" };
		w.Show();
		bool up = MinimizedRest.OutOfSight(me);
		w.WindowState = WindowState.Minimized;
		bool down = MinimizedRest.OutOfSight(me);
		Window small = new Window { Left = 100, Top = -3000, Width = 120, Height = 90, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.ToolWindow, WindowStartupLocation = WindowStartupLocation.Manual, Title = "player" };
		small.Show();
		bool player = MinimizedRest.OutOfSight(me);
		small.Close();
		w.WindowState = WindowState.Normal;
		bool back = MinimizedRest.OutOfSight(me);
		w.Close();
		check("minimized-out-of-sight", !none && !up && down && !player && !back, $"{none} {up} {down} {player} {back}");
	}

	private static long At(double seconds) => new DateTime(2026, 5, 4, 8, 0, 0, DateTimeKind.Utc).ToFileTimeUtc() + (long)(seconds * 1e7);

	private static List<LastStart.One> MadeUpLastStarts() => Enumerable.Range(0, 4).Select(i => LastStart.From(new LastStart.Moments(At(i * 90000.0), At(i * 90000.0 + 11.2), At(i * 90000.0 + 15.9), At(i * 90000.0 + 21.4), At(i * 90000.0 + 26.1 - i), At(i * 90000.0 + 29.2 - i), 8300 + i))!).ToList();

	// How long the PC needed to start, and what the launcher makes of the PC.
	private static void StartChecks(string outDir, Action<string, bool, string> check)
	{
		LastStart.One? one = LastStart.From(new LastStart.Moments(At(0), At(12.4), At(20.2), At(21.9), At(29.9), At(33.05), 9833));
		check("start-parts", one != null && (one.Firmware, one.Drivers, one.System, one.Waiting, one.SignIn, one.Desktop, one.Needed) == (9833, 12400, 7800, 1700, 8000, 3150, 41183), one == null ? "none" : one.Needed.ToString());
		check("start-not-counted", LastStart.From(new LastStart.Moments(At(0), At(12), At(20), At(90000), At(90008), At(90011), 9833)) != null
			&& LastStart.From(new LastStart.Moments(At(0), At(12), At(20), At(22), At(30), At(4000), 9833)) == null   // the launcher came later
			&& LastStart.From(new LastStart.Moments(At(0), At(86400), At(86401), At(86402), At(86403), At(86404), 9833)) == null   // a saved system came back
			&& LastStart.From(new LastStart.Moments(At(0), At(12), At(20), 0, At(30), At(33), 0)) == null, "a late sign-in counts, a launcher started again and Fast Startup do not");
		LastStart.QaFile = Path.Combine(outDir, "starts.json");
		File.Delete(LastStart.QaFile);
		bool first = LastStart.Add(one!), again = LastStart.Add(one!);
		for (int i = 1; i < 40; i++)
		{
			LastStart.Add(LastStart.From(new LastStart.Moments(At(i * 1000.0), At(i * 1000.0 + 12), At(i * 1000.0 + 20), At(i * 1000.0 + 22), At(i * 1000.0 + 30), At(i * 1000.0 + 33), 9000))!);
		}
		List<LastStart.One> kept = LastStart.Read();
		check("start-kept", first && !again && kept.Count == LastStart.Kept && kept[^1].Needed == 9000 + 31000 && LastStart.Before(kept).Contains("40.0 s"), kept.Count + "  " + LastStart.Before(kept));
		LastStart.QaFile = null;
		LastStart.Moments now = LastStart.Ask();
		LastStart.One? real = LastStart.From(now with { Ready = now.Desktop + 30000000L });
		check("start-of-this-pc", real != null, real == null ? now.ToString() : string.Join(", ", real.Parts.Select(p => p.Name + " " + LastStart.Seconds(p.Ms))));
		Hardware.Facts f = Hardware.Now;
		check("hardware", f.Threads == Environment.ProcessorCount && f.Cores >= 1 && f.Cores <= f.Threads && f.Strong < f.Cores && f.MemoryMb > 0 && Hardware.Readers(true, 16) == 1 && Hardware.Readers(false, 2) == 2 && Hardware.Readers(false, 12) == 4, Hardware.Say(f, false) + "  |  " + Hardware.Say(new Hardware.Facts(12, 10, 2, 16384, false), true));
		string? news = OwnHandles.News();
		Dictionary<string, int> kinds = OwnHandles.ByKind();
		string? second = OwnHandles.News();
		string unknown = string.Join(",", kinds.Keys.Where(k => k.StartsWith('?')));
		check("own-handles", news != null && second == null && kinds.GetValueOrDefault("Event") > 5 && kinds.GetValueOrDefault("Thread") > 0 && unknown.Length == 0, (news ?? "") + (second == null ? "" : " | " + second) + (unknown.Length == 0 ? "" : " | unknown " + unknown));
		check("disks", !Hardware.Spins(@"\\server\share") && !Hardware.Spins(""), string.Join(" ", DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed).Select(d => d.Name[0] + (Hardware.Spins(d.Name) ? "=hard disk" : "=ssd"))));
	}
}
