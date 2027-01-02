#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// --perfprobe <dir> keep <surfaces,with,commas|hour|wake|cycles|opens|stress|counters|shell> <rounds> [each] [strict] [card] [win7] [old] [stay] [seen] [rest <s>] [beat <ms>] [seconds <s>] [after <s>] [long] --software-render
//    and to look closer: [blocks] [map] [peek] [chain] [icons] [heaps] [leak]
// What a part of the shell keeps once it is closed: opened, used a little, closed and brought to rest, again and again, with a
// count after every round. What only the first rounds add is the price of the first use; what every round adds is a leak.
// each: one surface after the other instead of all in turn. strict: the run fails when something grows with each round (leak: on
// purpose, to see that it does). hour: all surfaces, in an order by chance that is the same in every run. card: our large windows
// on the graphics card as in use, old: without what was repaired there. stay: one file window stays open. seen: our windows stand on
// the screen, kept from being shown, so they are really drawn (one outside every screen is not). blocks: which blocks of
// Windows' heaps came since the third round.
internal static partial class PerfProbeDiagnostics
{
	private sealed class KeepWorld
	{
		internal Surfaces S = null!;
		internal TaskbarWindow Bar = null!;
		internal TaskbarWindow Dock = null!;
		internal Window Anchor = null!;
		internal QuickSearchWindow? Find;
		internal ThumbnailPreview? Preview;
		internal LevelCard? Level;
		internal FilesWindow? Stays;   // one window of ours that nobody closes
		internal int Beat = 120;
		internal readonly List<WeakReference> Gone = new List<WeakReference>();
		internal readonly List<double> Opened = new List<double>();
		internal readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
		internal readonly string System32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
		internal readonly string Programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
		internal Task Rest(double beats = 1.0) => Delay((int)(Beat * beats));
	}

	private static readonly (string Name, Func<KeepWorld, int, Task> Use)[] KeepAll =
	{
		("start", KeepStart), ("files", KeepFiles), ("find", KeepFind), ("act", KeepActivity), ("actd", KeepActivityDeep), ("control", KeepControl), ("clock", KeepClock), ("menu", KeepMenus),
		("settings", KeepSettings), ("preview", KeepPreview), ("level", KeepLevel), ("notes", KeepNotes), ("calc", KeepCalc), ("nothing", (_, _) => Task.CompletedTask)
	};

	// Most a round may add for good, for the test that stays (strict): private memory and used heap in MB, handles, windows.
	private const double KeepMostPrivate = 0.35, KeepMostHeap = 0.12, KeepMostManaged = 0.08, KeepMostHandles = 2.5;

	// A thread of the pool comes with its own (measured: 34 to 45 threads, 859 to 930 handles and 62 to 85 user objects) and goes
	// after 20 s without work. How many there are goes by how busy the PC is, not by what a surface keeps: counted apart.
	private const double ThreadHandles = 6.5, ThreadUser = 2.0;

	private static async Task RunKeep()
	{
		string[] args = Environment.GetCommandLineArgs();
		int at = Array.FindIndex(args, a => a == "keep");
		string[] more = args.Skip(at + 3).ToArray();
		string what = at + 1 < args.Length ? args[at + 1] : "nothing";
		int rounds = at + 2 < args.Length && int.TryParse(args[at + 2], out int r) ? r : 10;
		double After(string word, double otherwise) => Array.IndexOf(more, word) is int i and >= 0 && i + 1 < more.Length && double.TryParse(more[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : otherwise;
		bool card = more.Contains("card"), win7 = more.Contains("win7"), blocks = more.Contains("blocks"), strict = more.Contains("strict"), map = more.Contains("map"), hour = what == "hour";
		double seconds = After("seconds", 75.0);
		(string Name, Func<KeepWorld, int, Task> Use)[] chosen = what is "wake" or "cycles" or "opens" or "stress" or "counters" or "shell" ? Array.Empty<(string, Func<KeepWorld, int, Task>)>() : hour ? KeepAll.Where(k => k.Name != "nothing").ToArray() : what.Split(',').Select(n => KeepAll.First(k => k.Name == n)).ToArray();

		AppSettings s = ShellProfileManager.BuildDefaultsForTest(win7 ? ShellProfileIds.Windows7 : ShellProfileIds.MacOS, new AppSettings()).ApplyTo(new AppSettings());
		s.ProcessSoftwareRender = App.ProcessSoftwareRendering;
		s.WindowsOnCard = card;
		SettingsStore.DiagnosticsOverride = s;
		// "old": the same use with what was repaired switched off, for a comparison in one build.
		bool asWas = more.Contains("old");
		Pdh.KeepSeconds = asWas ? 1e6 : 0.0;
		RenderDevice.QaAsBefore = asWas;
		SettingsWorld.Current = new FakeSettingsWorld("this-pc");
		AppsKept.Qa = FilesKept.Qa = true;
		WindowGlass.Qa = !win7;
		GlassBack.QaScreen = KeepScreen;
		GlassBack.Reload();
		DarkRest.Sync();
		ShellTheme.ForceForTest(true);

		List<string> lines = new List<string>();
		string file = Path.Combine(_outDir, "keep.txt");
		void Say(string line)
		{
			lines.Add(line);
			File.AppendAllText(file, line + "\r\n");
		}
		Say($"{what}, {rounds} rounds, {(App.ProcessSoftwareRendering ? "software" : "card")}{(card ? ", own large windows on the card" : "")}{(win7 ? ", Windows 7 style" : ", Mac style")}{(asWas ? ", as before the repairs" : "")}{(Segmented() ? ", segment heap" : "")}, {Environment.ProcessId}");

		if (more.Contains("icons"))
		{
			AppInventory.QaAskedShell = new System.Collections.Concurrent.ConcurrentQueue<string>();
		}
		void Asked(string when)
		{
			if (AppInventory.QaAskedShell is { IsEmpty: false } q)
			{
				Say($"   {when} the shell was asked for {q.Count} icons: " + string.Join(" | ", q.ToArray().Distinct()));
				q.Clear();
			}
		}

		// The shell as it stands after its start: Start, the control center, a menu bar and a dock.
		KeepWorld w = new KeepWorld { S = await BuildSurfaces(forOpen: true), Beat = (int)After("beat", 120.0) };
		w.Bar = KeepBar(win7 ? BarRole.Whole : BarRole.Menu, -4000.0);
		w.Dock = win7 ? w.Bar : KeepBar(BarRole.Dock, -6200.0);
		w.Anchor = new Window { Width = 60.0, Height = 40.0, Left = -8000.0, Top = -6000.0, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, Background = Brushes.Black };
		NoActivate(w.Anchor);
		w.Anchor.Show();
		SystemSearchIndex.Ensure(synchronous: true);
		await WaitApps(w.S, 15000);
		QuickSearch.Apps = (q, most) => w.S.Start.AllApps.Where(a => SearchScore.Name(a.Name, q.ToLowerInvariant()) > 0).OrderByDescending(a => SearchScore.Name(a.Name, q.ToLowerInvariant())).Take(most).ToList();
		QuickSearch.QaFind = q => new FileNames.Found(Enumerable.Range(1, 60).Select(i => new FileNames.Hit($@"{w.System32}\{q} {i}.dll", $"{q} {i}.dll", i % 9 == 0, 900 - i)).ToList(), 2439, 5.0);
		bool stay = more.Contains("stay");
		_keepSeen = more.Contains("seen");
		if (stay)
		{
			w.Stays = Off(w, new FilesWindow(w.Windows), 1100.0, 700.0);
			w.Gone.Clear();
		}
		if (stay)
		{
			RenderDevice.RestSeconds = After("rest", RenderDevice.RestSeconds);
		}
		await DelayUntil(7000);
		await KeepRest();
		Hold start = HoldNow();
		Say("at the start        " + start.Line());
		Asked("by then");
		Dictionary<string, double>? first = null;
		if (map)
		{
			using Blocks now = TakeBlocks();
			(first, string big) = MapNow(now);
			Say("   the largest: " + big);
			await KeepRest();
		}

		if (what == "counters")
		{
			for (int i = 1; i <= rounds; i++)
			{
				Pdh.KeepSeconds = i <= rounds / 2 ? 999.0 : 0.0;   // (first as it is when the page is opened again soon)
				Stopwatch sw = Stopwatch.StartNew();
				await Task.Run(delegate
				{
					using PcMeter pc = new PcMeter();
					double made = sw.Elapsed.TotalMilliseconds;
					pc.Read();
					Say(FormattableString.Invariant($"{i}: made in {made:0} ms, read after {sw.Elapsed.TotalMilliseconds:0} ms, library loaded {Pdh.QaLoaded}"));
				});
				await Delay(700);
				await KeepRest();
				Say($"   library loaded {Pdh.QaLoaded}  {HoldNow().Line()}");
			}
			return;
		}
		if (what == "shell")
		{
			// The apps the shell has to be asked for, packaged ones first: who fills the shell's own list of icons, and how large it gets.
			async Task Ask(string name, int most, Func<AppEntry, bool> which)
			{
				int n = 0;
				foreach (AppEntry a in w.S.Start.AllApps.Where(a => a.LaunchPath.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) && which(a)).Take(most).ToArray())
				{
					await Task.Run(() => AppInventory.LoadShellIcon(a.LaunchPath, 64));
					n++;
				}
				await KeepRest();
				using Blocks now = TakeBlocks();
				(Dictionary<string, double> sums, _) = MapNow(now);
				Say(FormattableString.Invariant($"{name}: {n} asked, belongs to nobody {sums.GetValueOrDefault("nobody"):0.0} MB, {HoldNow().Line()}"));
			}
			await Ask("none", 0, _ => true);
			await Ask("packaged", 12, a => a.LaunchPath.Contains('!'));
			await Ask("one program", 1, a => a.LaunchPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
			await Ask("ten programs", 10, a => a.LaunchPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
			await Ask("all", 999, _ => true);
			return;
		}
		if (what == "wake")
		{
			await KeepWake(w, rounds, After("after", 12.0), more.Contains("alone"), Say);
			return;
		}
		if (what == "cycles")
		{
			await KeepCycles(w, rounds, After("after", 12.0), more.Contains("again"), more.Contains("wheel"), more.Contains("hold"), blocks, Say);
			return;
		}
		if (what == "opens")
		{
			await KeepOpens(w, rounds, more.Contains("beside"), Say);
			return;
		}
		if (what == "stress")
		{
			await KeepStress(rounds, Say);
			return;
		}

		if (more.Contains("chain"))
		{
			// one surface after the other, a few times each: what each of them adds to what is already there
			await Delay(20000);   // (the start itself lets go of a good deal in its first half minute)
			await KeepRest();
			Hold before = HoldNow();
			Say("settled             " + before.Line());
			Blocks kept = TakeBlocks();
			foreach ((string name, Func<KeepWorld, int, Task> use) in chosen)
			{
				for (int i = 1; i <= rounds; i++)
				{
					await use(w, i);
				}
				await KeepRest();
				Hold now = HoldNow();
				Blocks have = TakeBlocks();
				Say($"{name,-10}          {now.Line()}");
				Asked("here");
				Say(FormattableString.Invariant($"   adds {now.Private - before.Private:+0.0;-0.0} MB: heaps used {now.HeapUsed - before.HeapUsed:+0.0;-0.0}, free {now.HeapFree - before.HeapFree:+0.0;-0.0}, .NET {now.Gc - before.Gc:+0.0;-0.0}, stacks {now.Stacks - before.Stacks:+0.0;-0.0}, rest {now.Rest - before.Rest:+0.0;-0.0}, handles {now.Handles - before.Handles:+0;-0}"));
				foreach (string line in MoreOf(Kinds(kept), Kinds(have), 14))
				{
					Say("   " + line);
				}
				HashSet<string> old = new HashSet<string>(LargeBlocks(kept, 400));
				foreach (string line in LargeBlocks(have, 400).Where(l => !old.Contains(l)).Take(8))
				{
					Say("   new: " + line);
				}
				kept.Dispose();
				(kept, before) = (have, now);
			}
			kept.Dispose();
			return;
		}

		Dictionary<string, int> heldAtStart = OwnHandles.ByKind();
		Random order = new Random(7);
		List<Hold> all = new List<Hold>();
		Dictionary<string, (int, long)>? early = null, atStart = null;
		if (blocks)
		{
			using Blocks now = TakeBlocks();
			atStart = Kinds(now);
		}
		if (more.Contains("each"))
		{
			await KeepEach(w, chosen, rounds, strict, more.Contains("leak"), Say);
			return;
		}
		List<double> took = new List<double>();
		for (int i = 1; i <= rounds && (Clock.ElapsedMilliseconds < seconds * 1000.0 || i <= 4); i++)
		{
			Stopwatch sw = Stopwatch.StartNew();
			foreach ((string name, Func<KeepWorld, int, Task> use) in hour ? chosen.OrderBy(_ => order.Next()).ToArray() : chosen)
			{
				try
				{
					await use(w, i);
				}
				catch (Exception ex)
				{
					Say($"  {name}: {ex.GetType().Name} {ex.Message} {ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}");
					if (strict)
					{
						throw;
					}
				}
			}
			took.Add(sw.Elapsed.TotalMilliseconds);
			for (int wait = 0; wait < 60 && stay && more.Contains("rest") && RenderDevice.Held; wait++)
			{
				await Delay(250);
			}
			if (card)
			{
				await Delay(6000);   // (the driver of the graphics card clears up some seconds after the device is gone)
			}
			await KeepRest();
			Hold h = HoldNow();
			all.Add(h);
			Say($"round {i,2} {took[^1],6:0} ms  {h.Line()}  kept windows {w.Gone.Count(g => g.IsAlive)}{(stay ? RenderDevice.Held ? ", on the card" : ", card given back" : "")}");
			if (stay && i == 2 && RenderDevice.Held)
			{
				Say("   may be on the card: " + string.Join(", ", PresentationSource.CurrentSources.OfType<HwndSource>().Where(x => x is { IsDisposed: false, CompositionTarget.RenderMode: RenderMode.Default }).Select(x => x.RootVisual?.GetType().Name).GroupBy(x => x).Select(g => $"{g.Key} x{g.Count()}")));
			}
			if (blocks && i == Math.Min(3, rounds - 1))
			{
				using Blocks now = TakeBlocks();
				early = Kinds(now);
			}
		}
		if (more.Contains("heaps"))
		{
			// What the pause after some use gives back: the collection alone, and with what is free in Windows' heaps.
			foreach ((string name, Func<KeepWorld, int, Task> use) in chosen)
			{
				await use(w, rounds + 1);
			}
			await Delay(card ? 9000 : 1000);
			double Took(Action act)
			{
				Stopwatch sw = Stopwatch.StartNew();
				act();
				return sw.Elapsed.TotalMilliseconds;
			}
			double a0 = HoldNow().Private, gcMs = await Task.Run(() => Took(() => GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true)));
			await Delay(500);
			double a1 = HoldNow().Private, heapMs = await Task.Run(() => Took(() => NativeShell.TrimSelf(pages: false)));
			double a2 = HoldNow().Private;
			double compactMs = await Task.Run(() => Took(delegate
			{
				nint[] heaps = new nint[256];
				for (int n = (int)GetProcessHeaps(256u, heaps), i = 0; i < n; i++)
				{
					HeapCompact(heaps[i], 0u);
				}
			}));
			Say(FormattableString.Invariant($"heaps compacted {HoldNow().Private:0.0} MB in {compactMs:0.0} ms"));
			Say(FormattableString.Invariant($"after use {a0:0.0} MB, collected {a1:0.0} MB in {gcMs:0} ms, heaps too {a2:0.0} MB in {heapMs:0.0} ms"));
			await KeepRest();
			Say(FormattableString.Invariant($"   and after the whole rest {HoldNow().Private:0.0} MB"));
		}
		Blocks end = TakeBlocks();
		Say($"free in the heaps: {end.Free / 1048576.0:0.0} MB in {end.FreeCount} pieces, {end.Count} blocks in use with {end.Bytes() / 1048576.0:0.0} MB");
		Dictionary<string, int> heldNow = OwnHandles.ByKind();
		Say("handles more than at the start: " + string.Join(", ", heldNow.Select(k => (k.Key, More: k.Value - heldAtStart.GetValueOrDefault(k.Key))).Where(k => Math.Abs(k.More) > 2).OrderByDescending(k => k.More).Select(k => $"{k.Key} {k.More:+0;-0}")) + "; now " + string.Join(", ", heldNow.OrderByDescending(k => k.Value).Take(6).Select(k => $"{k.Key} {k.Value}")));
		if (first != null)
		{
			(Dictionary<string, double> sums, string big) = MapNow(end);
			Say("   the largest: " + big);
			Say("   more than at the start: " + string.Join(", ", sums.Keys.Union(first.Keys).Select(k => (k, More: sums.GetValueOrDefault(k) - first.GetValueOrDefault(k))).Where(x => Math.Abs(x.More) >= 0.1).OrderByDescending(x => Math.Abs(x.More)).Select(x => FormattableString.Invariant($"{x.k} {x.More:+0.0;-0.0}"))));
			Say("   all: " + string.Join(", ", sums.Where(x => x.Value >= 0.2).OrderByDescending(x => x.Value).Select(x => FormattableString.Invariant($"{x.Key} {x.Value:0.0}"))));
		}
		if (more.Contains("peek"))
		{
			foreach (string line in Peek(1.0))
			{
				Say("   " + line);
			}
		}
		if (early != null && atStart != null)
		{
			Dictionary<string, (int, long)> now = Kinds(end);
			Say("   since the start:");
			foreach (string line in MoreOf(atStart, now, 40))
			{
				Say("   " + line);
			}
			Say("   since the third round:");
			foreach (string line in MoreOf(early, now, 20))
			{
				Say("   " + line);
			}
			Say("   the largest blocks in use:");
			foreach (string line in LargeBlocks(end, 50))
			{
				Say("   " + line);
			}
		}
		end.Dispose();

		// Left alone for a while: what goes back by itself.
		for (int more10 = 0; more10 < (int)After("after", 0.0); more10 += 10)
		{
			await Delay(10000);
			await KeepRest();
			Say($"{more10 + 10,3} s later         {HoldNow().Line()}");
		}

		// Growth: the rounds after the warm up.
		int warm = Math.Max(1, Math.Min(all.Count - 2, Math.Max(3, all.Count / 3)));
		Hold[] rest = all.Skip(warm).ToArray();
		double Of(Func<Hold, double> f) => Slope(rest.Select(f).ToArray());
		double priv = Of(h => h.Private), heap = Of(h => h.HeapUsed), live = Of(h => h.GcLive), hands = Math.Min(Of(h => h.Handles), Of(h => h.Handles - ThreadHandles * h.Threads)), user = Math.Min(Of(h => h.User), Of(h => h.User - ThreadUser * h.Threads)), gdi = Of(h => h.Gdi), threads = Of(h => h.Threads);
		Hold last = all[^1];
		Say(FormattableString.Invariant($"first use +{all[0].Private - start.Private:0.0} MB, after the warm up +{all[warm - 1].Private - start.Private:0.0} MB, at the end +{last.Private - start.Private:0.0} MB: heaps used {last.HeapUsed - start.HeapUsed:+0.0;-0.0}, free {last.HeapFree - start.HeapFree:+0.0;-0.0}, .NET {last.Gc - start.Gc:+0.0;-0.0} (live {last.GcLive - start.GcLive:+0.0;-0.0}), stacks {last.Stacks - start.Stacks:+0.0;-0.0}, rest {last.Rest - start.Rest:+0.0;-0.0}"));
		Say(FormattableString.Invariant($"each round (over the last {rest.Length}): private {priv:+0.00;-0.00} MB, heaps {heap:+0.000;-0.000} MB, .NET live {live:+0.000;-0.000} MB, handles without the threads' own {hands:+0.0;-0.0}, user {user:+0.0;-0.0}, gdi {gdi:+0.0;-0.0}, threads {threads:+0.0;-0.0}"));
		Say($"kept windows at the end: {w.Gone.Count(g => g.IsAlive)} of {w.Gone.Count}");
		Report["keep"] = new { what, rounds = all.Count, start, all, perRound = new { priv, heap, live, hands, user, gdi, threads }, useMs = took };
		if (strict)
		{
			KeepStrict(what, priv, heap, live, hands, user, gdi, w.Gone.Count(g => g.IsAlive) / (double)Math.Max(1, all.Count), Say);
		}
	}

	private static void KeepStrict(string what, double priv, double heap, double live, double hands, double user, double gdi, double windows, Action<string> say)
	{
		(string Name, double Is, double Most)[] all =
		{
			("private MB", priv, KeepMostPrivate), ("heap in use MB", heap, KeepMostHeap), (".NET in use MB", live, KeepMostManaged), ("handles", hands, KeepMostHandles),
			("user objects", user, 0.5), ("gdi objects", gdi, 0.5), ("closed windows that stay", windows, 0.34)
		};
		string[] bad = all.Where(a => a.Is > a.Most).Select(a => FormattableString.Invariant($"{a.Name} {a.Is:+0.00} a round, at most {a.Most}")).ToArray();
		say($"{(bad.Length == 0 ? "PASS" : "FAIL")} {what}{(bad.Length == 0 ? " does not grow with every round" : ": " + string.Join(", ", bad))}");
		if (bad.Length > 0)
		{
			throw new InvalidOperationException($"keep: {what} grows with every round: {string.Join(", ", bad)}");
		}
	}

	// One surface after the other in the same process: what its first use leaves for good, and what each further round adds. This
	// is the test that stays in the project (strict): a surface that keeps something of every use fails it.
	private static async Task KeepEach(KeepWorld w, (string Name, Func<KeepWorld, int, Task> Use)[] chosen, int rounds, bool strict, bool leak, Action<string> say)
	{
		List<object> rows = new List<object>();
		List<Exception> failed = new List<Exception>();
		foreach ((string name, Func<KeepWorld, int, Task> use) in chosen)
		{
			w.Gone.Clear();
			w.Opened.Clear();
			Hold before = HoldNow();
			List<Hold> all = new List<Hold>();
			List<double> took = new List<double>();
			for (int i = 1; i <= rounds; i++)
			{
				Stopwatch sw = Stopwatch.StartNew();
				await use(w, i);
				took.Add(sw.Elapsed.TotalMilliseconds);
				if (leak)
				{
					unsafe
					{
						NativeMemory.Fill(NativeMemory.Alloc(600000), 600000, 7);   // (on purpose, never given back: proof that strict notices it)
					}
				}
				await KeepRest();
				all.Add(HoldNow());
			}
			Hold[] rest = all.Skip(Math.Min(rounds / 3, 4)).ToArray();
			double Of(Func<Hold, double> f) => Slope(rest.Select(f).ToArray());
			double priv = Of(h => h.Private), heap = Of(h => h.HeapUsed), live = Of(h => h.GcLive), hands = Math.Min(Of(h => h.Handles), Of(h => h.Handles - ThreadHandles * h.Threads)), user = Math.Min(Of(h => h.User), Of(h => h.User - ThreadUser * h.Threads)), gdi = Of(h => h.Gdi), threads = Of(h => h.Threads);
			double settled = rest.Select(h => h.Private).OrderBy(v => v).ElementAt(rest.Length / 2);
			double windows = w.Gone.Count(g => g.IsAlive) / (double)rounds;
			say(FormattableString.Invariant($"{name,-9} before {before.Private,5:0.0} MB, first use {all[0].Private - before.Private:+0.0;-0.0}, settled {settled - before.Private:+0.0;-0.0}, {before.Handles} handles {all[^1].Handles - before.Handles:+0;-0}; each round (last {rest.Length}): private {priv:+0.00;-0.00} MB, heaps {heap:+0.000;-0.000}, .NET {live:+0.000;-0.000}, handles without the threads' own {hands:+0.0;-0.0}, user {user:+0.0;-0.0}, gdi {gdi:+0.0;-0.0}, threads {threads:+0.0;-0.0}; windows that stay {windows:0.0}"));
			if (w.Opened.Count > 2)
			{
				double[] later = w.Opened.Skip(1).OrderBy(v => v).ToArray();
				say(FormattableString.Invariant($"          open until the first picture: first {w.Opened[0]:0} ms, then {later[later.Length / 2]:0.0} ms in the middle, {later[0]:0.0} to {later[^1]:0.0}"));
			}
			rows.Add(new { name, before, all, settled, openMs = w.Opened.ToArray(), perRound = new { priv, heap, live, hands, user, gdi, threads, windows }, useMs = took });
			if (strict)
			{
				try
				{
					KeepStrict(name, priv, heap, live, hands, user, gdi, windows, say);
				}
				catch (InvalidOperationException ex)
				{
					failed.Add(ex);
				}
			}
		}
		Report["keep"] = rows;
		if (failed.Count > 0)
		{
			throw new InvalidOperationException(string.Join("; ", failed.Select(f => f.Message)));
		}
	}

	// The wheel turned for a second, as the real one comes: first to the window, then to the list.
	private static async Task<string> KeepWheel(FilesWindow f)
	{
		List<double> gaps = new List<double>();
		long last = Stopwatch.GetTimestamp(), began = last;
		double card = -1.0, slowest = 0.0;
		TimeSpan seen = default;
		void Picture(object? sender, EventArgs e)
		{
			TimeSpan at = ((RenderingEventArgs)e).RenderingTime;
			if (at == seen)
			{
				return;
			}
			seen = at;
			gaps.Add(Stopwatch.GetElapsedTime(last).TotalMilliseconds);
			last = Stopwatch.GetTimestamp();
			long t = last;
			System.Windows.Input.MouseWheelEventArgs Turn(RoutedEvent what) => new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, gaps.Count % 60 < 30 ? -120 : 120) { RoutedEvent = what };
			f.RaiseEvent(Turn(UIElement.PreviewMouseWheelEvent));
			f.QaList.QaBody.RaiseEvent(Turn(UIElement.MouseWheelEvent));
			slowest = Math.Max(slowest, Stopwatch.GetElapsedTime(t).TotalMilliseconds);
			if (card < 0.0 && RenderDevice.QaOnCard(f))
			{
				card = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
			}
		}
		CompositionTarget.Rendering += Picture;
		await Delay(1200);
		CompositionTarget.Rendering -= Picture;
		double[] sorted = gaps.Skip(1).OrderBy(g => g).ToArray();
		return sorted.Length == 0 ? "no pictures" : FormattableString.Invariant($"{sorted.Length} pictures, usual {sorted[sorted.Length / 2]:0.0} ms, longest {sorted[^1]:0} ms, second {sorted[Math.Max(0, sorted.Length - 2)]:0} ms, own work at most {slowest:0} ms, asked for the card after {card:0} ms");
	}

	private static TaskbarWindow KeepBar(BarRole role, double left)
	{
		TaskbarWindow b = new TaskbarWindow(role) { Left = left, Top = -4000.0, Width = 1920.0 };
		NoActivate(b);
		b.Show();
		return b;
	}

	// As the shell does after its own windows; the pages in memory are left alone here.
	private static async Task KeepRest()
	{
		await Dispatcher.CurrentDispatcher.InvokeAsync(delegate { }, DispatcherPriority.ApplicationIdle);
		await AfterWindow.GiveBack(test: true, pages: false);
	}

	[DllImport("kernel32.dll")] private static extern nuint HeapCompact(nint heap, uint flags);

	[DllImport("kernel32.dll")] private static extern nint GetProcessHeap();

	private static unsafe bool Segmented() => *(uint*)(GetProcessHeap() + 16) == 0xDDEEDDEEu;   // (the mark of the newer kind of heap)

	private static BitmapSource? _keepScreen;

	// What the glass is pretended to lie on: a small picture made larger while it is read, so that it holds nothing itself.
	private static BitmapSource KeepScreen(System.Drawing.Rectangle at)
	{
		if (_keepScreen == null)
		{
			byte[] dots = new byte[16 * 16 * 4];
			for (int i = 0; i < 256; i++)
			{
				(dots[i * 4], dots[i * 4 + 1], dots[i * 4 + 2], dots[i * 4 + 3]) = ((byte)(i % 16 * 15), (byte)(i / 16 * 15), (byte)((i % 16 + i / 16) % 2 * 90), 255);
			}
			_keepScreen = BitmapSource.Create(16, 16, 96.0, 96.0, PixelFormats.Bgr32, null, dots, 64);
			_keepScreen.Freeze();
		}
		return new TransformedBitmap(_keepScreen, new ScaleTransform(at.Width / 16.0, at.Height / 16.0));
	}

	// ----- the surfaces

	// Opens something and notes how long the UI thread needed until its first picture was done.
	private static void Timed(KeepWorld w, Action open)
	{
		long began = Stopwatch.GetTimestamp();
		void Drawn(object? sender, EventArgs e)
		{
			CompositionTarget.Rendering -= Drawn;
			Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)(() => w.Opened.Add(Stopwatch.GetElapsedTime(began).TotalMilliseconds)));
		}
		open();
		CompositionTarget.Rendering += Drawn;
	}

	private static T Off<T>(KeepWorld w, T window, double width = 0.0, double height = 0.0) where T : Window
	{
		(window.WindowStartupLocation, window.Left, window.Top, window.ShowActivated, window.ShowInTaskbar) = (WindowStartupLocation.Manual, -6000.0, -6000.0, false, false);
		if (width > 0.0)
		{
			(window.Width, window.Height) = (width, height);
		}
		NoActivate(window);
		if (_keepSeen)
		{
			Cloaked(window);
			(window.Left, window.Top) = (160.0, 60.0);
		}
		window.Show();
		w.Gone.Add(new WeakReference(window));
		return window;
	}

	// A window that Windows puts on a screen whatever we ask for: there, but not drawn on it.
	private static void Unseen(nint hwnd)
	{
		int on = 1;
		if (hwnd != 0)
		{
			DwmSetWindowAttribute(hwnd, 13, ref on, sizeof(int));
		}
	}

	private static void Unseen(Visual? v)
	{
		if (v != null && PresentationSource.FromVisual(v) is HwndSource src)
		{
			Unseen(src.Handle);
		}
	}

	private static object? Call(object on, string name, params object?[] with)
	{
		MethodInfo m = on.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).First(x => x.Name == name && x.GetParameters().Length == with.Length);
		return m.Invoke(on, with);
	}

	private static T Field<T>(object on, string name) => (T)on.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(on)!;

	private static async Task KeepStart(KeepWorld w, int round)
	{
		Win7StartMenu m = w.S.Win7!;
		if (_keepSeen)
		{
			Cloaked(m);
			(m.Left, m.Top) = (160.0, 60.0);
		}
		Timed(w, () => m.ShowMenu("keep"));
		await w.Rest(2);
		TextBox? box = PcSettingsWindow.Descendants<TextBox>(m).FirstOrDefault();
		foreach (string text in round % 2 == 0 ? new[] { "s", "se", "set", "" } : new[] { "m", "mo", "mou", "" })
		{
			if (box != null)
			{
				box.Text = text;
			}
			await w.Rest();
		}
		m.QaShowAllPrograms();
		await w.Rest(2);
		m.Dismiss("keep", instant: true);
		await w.Rest();
	}

	private static async Task KeepFiles(KeepWorld w, int round)
	{
		string[] places = { w.Windows, w.System32, w.Programs, FilePlace.Computer, Path.Combine(w.Windows, "Web", "Wallpaper", "Windows"), Path.Combine(w.Windows, "Fonts") };
		FilesWindow f = null!;
		Timed(w, () => f = Off(w, new FilesWindow(places[round % places.Length]), 1100.0, 700.0));
		await w.Rest(3);
		f.Go(places[(round + 1) % places.Length]);
		await w.Rest(3);
		f.Go(places[(round + 2) % places.Length]);
		await w.Rest(3);
		f.QaBack();
		await w.Rest();
		f.Close();
		await w.Rest();
	}

	private static async Task KeepFind(KeepWorld w, int round)
	{
		if (w.Find == null)
		{
			w.Find = new QuickSearchWindow { Left = -4000.0, Top = -4000.0, ShowActivated = false };
			NoActivate(w.Find);
			if (_keepSeen)
			{
				Cloaked(w.Find);
			}
		}
		QuickSearchWindow q = w.Find;
		int at = _keepSeen ? 160 : -4000;
		Timed(w, delegate
		{
			q.QaEnter(at, at, null);
			q.Show();
		});
		await w.Rest(2);
		foreach (string text in round % 2 == 0 ? new[] { "wo", "word", "sett" } : new[] { "ca", "calc", "no" })
		{
			q.QaType(text);
			await w.Rest(1.5);
		}
		q.Leave();
		for (int i = 0; i < 40 && q.IsVisible; i++)
		{
			await Delay(20);
		}
	}

	private static Task KeepActivity(KeepWorld w, int round) => KeepPages(w, false, "Performance", "At sign-in");

	private static Task KeepActivityDeep(KeepWorld w, int round) => KeepPages(w, true, round % 2 == 0 ? new[] { "Processes", "Services" } : new[] { "Processes", "Connections" });

	private static async Task KeepPages(KeepWorld w, bool deep, params string[] pages)
	{
		ActivityWindow a = null!;
		Timed(w, () => a = Off(w, new ActivityWindow("Programs"), 1100.0, 700.0));
		await w.Rest(4);
		a.QaDepth(deep);
		foreach (string p in pages)
		{
			a.Open(p);
			await w.Rest(4);
		}
		a.Close();
		await w.Rest();
	}

	private static async Task KeepControl(KeepWorld w, int round)
	{
		ActionCenter.Prewarm();
		ActionCenter ac = (ActionCenter)typeof(ActionCenter).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
		Border frame = Field<Border>(ac, "_frame");
		Call(ac, "ApplyMetroTheme");
		double height = Call(ac, "LayoutPanel", 400.0, 900.0) is double h ? h : 600.0;
		Call(ac, "RefreshMetroTileStates", false);
		(ac.Left, ac.Top, ac.Width, ac.Height, ac.Topmost, ac.ShowActivated) = (-5000.0, -5000.0, 400.0, height, false, false);
		NoActivate(ac);
		Bloom.Rest(frame);
		(frame as RimBorder)?.TakeGlass(new System.Drawing.Rectangle(-5000, -5000, 400, (int)height));
		ac.Show();
		Bloom.Open(frame, new Point(frame.ActualWidth - 40.0, frame.ActualHeight), 0.88);
		Call(ac, "StartMetroRefresh");
		await w.Rest(6);
		bool gone = false;
		Bloom.Close(frame, delegate
		{
			Call(ac, "HardHide");
			gone = true;
		}, 0.92);
		for (int i = 0; i < 50 && !gone; i++)
		{
			await Delay(20);
		}
	}

	private static async Task KeepClock(KeepWorld w, int round)
	{
		TaskbarWindow b = w.Bar;
		Popup p = b.ClockPopup;
		void Hide(object? _, EventArgs __) => Unseen(p.Child);
		p.Opened += Hide;
		try
		{
			Call(b, "ApplyClockCalendarTheme");
			Call(b, "UpdateClockDisplay", DateTime.Now);
			Call(b, "LayoutClockFlyout", 400.0, 900.0);
			Call(b, "BuildMonth", new DateTime(2027, 1 + round % 12, 1));
			Call(b, "PrepareClockFlyoutEnter");
			p.IsOpen = true;
			await w.Rest(2);
			Call(b, "OnNextMonth", b, new RoutedEventArgs());
			await w.Rest(2);
			Call(b, "OnPrevMonth", b, new RoutedEventArgs());
			await w.Rest(2);
			Call(b, "CloseClockFlyout", true);
			for (int i = 0; i < 40 && p.IsOpen; i++)
			{
				await Delay(20);
			}
		}
		finally
		{
			p.IsOpen = false;
			p.Opened -= Hide;
		}
	}

	private static async Task KeepMenus(KeepWorld w, int round)
	{
		string exe = Path.Combine(w.System32, "notepad.exe");
		foreach (Func<ContextMenu> make in new Func<ContextMenu>[] { () => DesktopContextMenu.Build(), () => FileContextMenu.Build(exe, isDir: false), () => TaskbarContextMenu.Build(w.Dock) })
		{
			ContextMenu menu = make();
			void Hide(object? sender, RoutedEventArgs e) => Unseen(sender is MenuItem i ? i.ItemContainerGenerator.ContainerFromIndex(0) as Visual : menu);
			menu.Opened += Hide;
			menu.AddHandler(MenuItem.SubmenuOpenedEvent, (RoutedEventHandler)Hide);
			menu.PlacementTarget = w.Anchor;
			menu.Placement = PlacementMode.Relative;
			menu.IsOpen = true;
			await w.Rest(1.5);
			if (menu.Items.OfType<MenuItem>().FirstOrDefault(i => i.HasItems && i.IsEnabled) is { } sub)
			{
				sub.IsSubmenuOpen = true;
				await w.Rest();
				sub.IsSubmenuOpen = false;
			}
			menu.IsOpen = false;
			await w.Rest();
			menu.Opened -= Hide;
			menu.RemoveHandler(MenuItem.SubmenuOpenedEvent, (RoutedEventHandler)Hide);
			menu.PlacementTarget = null;
		}
	}

	private static async Task KeepSettings(KeepWorld w, int round)
	{
		PcSettingsWindow h = new PcSettingsWindow(null!);
		h.OpenCategory("home");
		Off(w, h, 980.0, 760.0);
		await w.Rest(2);
		foreach (string page in round % 2 == 0 ? new[] { "appearance", "launcher" } : new[] { "appearance", "sound" })
		{
			h.OpenCategory(page);
			await w.Rest(2);
		}
		h.QaSearchBox.Text = "mouse";
		await w.Rest(2);
		h.Close();
		await w.Rest();
	}

	private static async Task KeepPreview(KeepWorld w, int round)
	{
		if (w.Preview == null)
		{
			w.Preview = new ThumbnailPreview { Topmost = false };
			Unseen(new WindowInteropHelper(w.Preview).EnsureHandle());
		}
		nint one = new WindowInteropHelper(w.Dock).Handle, two = new WindowInteropHelper(w.Anchor).Handle;
		w.Preview.ShowFor(new List<(nint, ImageSource?, string)> { (one, null, "One"), (two, null, "Two " + round) }, new Rect(900.0, 1030.0, 48.0, 48.0), 1.0, 1.0);
		await w.Rest(2);
		w.Preview.ShowFor(new List<(nint, ImageSource?, string)> { (two, null, "Two") }, new Rect(960.0, 1030.0, 48.0, 48.0), 1.0, 1.0);
		await w.Rest(2);
		w.Preview.Hide();
		await w.Rest();
	}

	private static async Task KeepLevel(KeepWorld w, int round)
	{
		if (w.Level == null)
		{
			w.Level = new LevelCard();
			Unseen(new WindowInteropHelper(w.Level).EnsureHandle());
		}
		for (int i = 0; i < 5; i++)
		{
			w.Level.ShowVolume(20 + i * 7, false);
			await w.Rest(0.7);
		}
		Call(w.Level, "Leave");
		for (int i = 0; i < 40 && w.Level.IsVisible; i++)
		{
			await Delay(20);
		}
	}

	private static async Task KeepNotes(KeepWorld w, int round)
	{
		NotesWindow n = Off(w, NotesWindow.ForTest(null, null, restore: false), 900.0, 640.0);
		await w.Rest(2);
		if (n.QaPage.Document != null)
		{
			n.QaPage.Document.Text = string.Concat(Enumerable.Range(0, 60).Select(i => $"Line {i} of the notes, with some words in it\r\n"));
		}
		await w.Rest(2);
		n.QaFind("words");
		await w.Rest(2);
		if (n.QaPage.Document != null)
		{
			n.QaPage.Document.Text = "";   // (with unsaved words in it the window asks first and stays)
		}
		n.Close();
		await w.Rest();
	}

	private static async Task KeepCalc(KeepWorld w, int round)
	{
		CalcWindow c = Off(w, CalcWindow.ForTest());
		await w.Rest(2);
		c.QaBox.Text = "12*3+4";
		await w.Rest();
		c.QaMode(round % 2 == 0 ? CalcMode.Science : CalcMode.Convert, false);
		await w.Rest(2);
		c.Close();
		await w.Rest();
	}
}
