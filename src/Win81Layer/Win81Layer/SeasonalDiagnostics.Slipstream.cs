#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// --slipstreamtest <dir>: what counts as a game, when the launcher rests, which programs step back and how they come back,
// the light mode, and the Activity window. It changes only programs it started itself.
internal static partial class SeasonalDiagnostics
{
	internal static void BeginSlipstream(Application app, string[] args)
	{
		string outDir = args[Array.IndexOf(args, "--slipstreamtest") + 1];
		app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action)delegate
		{
			int code = 2;
			try
			{
				Directory.CreateDirectory(outDir);
				code = RunSlipstream(outDir);
			}
			catch (Exception ex)
			{
				File.WriteAllText(Path.Combine(outDir, "slipstream-error.txt"), "FAIL " + ex);
			}
			finally
			{
				app.Shutdown(code);
			}
		});
	}

	private static int RunSlipstream(string outDir)
	{
		List<string> lines = new List<string>();
		int bad = 0, events = 0;
		void Check(string name, bool ok, string note = "")
		{
			bad += ok ? 0 : 1;
			int now = OwnHandles.ByKind().GetValueOrDefault("Event");
			note += now - events >= 30 ? "  [+" + (now - events) + " events]" : "";
			events = now;
			lines.Add((ok ? "PASS " : "FAIL ") + name + (note.Length > 0 ? "  " + note : ""));
			File.WriteAllLines(Path.Combine(outDir, "slipstream-checks.txt"), lines);
		}

		// what is a game
		string[] none = Array.Empty<string>();
		Slipstream.Seen S(string path, string cls = "x", bool fills = true, bool known = false, bool alone = false, bool files = false) => new Slipstream.Seen(path, cls, fills, known, alone, files);
		bool Game(Slipstream.Seen s) => Slipstream.IsGame(s, none, none);
		Check("game-yes", Game(S(@"D:\Steam\steamapps\common\Counter-Strike Global Offensive\game\bin\win64\cs2.exe")) && Game(S(@"C:\Any\Thing-Win64-Shipping.exe")) && Game(S(@"C:\Any\a.exe", "UnityWndClass"))
			&& Game(S(@"C:\Any\a.exe", known: true)) && Game(S(@"C:\Any\a.exe", alone: true)) && Game(S(@"C:\Any\a.exe", files: true)) && Game(S(@"C:\XboxGames\Forza\Content\f.exe")));
		Check("game-no", !Game(S(@"C:\Any\a.exe")) && !Game(S(@"D:\Steam\steamapps\common\X\x.exe", fills: false)) && !Game(S(@"C:\Program Files\Google\Chrome\Application\chrome.exe", known: true, alone: true)) && !Game(S(@"C:\VLC\vlc.exe", alone: true))
			&& !Game(S(@"D:\Steam\steamapps\common\wallpaper_engine\wallpaper64.exe")) && !Game(S(@"C:\Windows\System32\Bubbles.scr", alone: true)) && !Game(S("")) && !Game(S(@"C:\Steam\steam.exe", "SDL_app")));
		Check("game-by-hand", Slipstream.IsGame(S(@"C:\Any\old.exe", fills: false), new[] { @"c:\any\OLD.exe" }, none) && !Slipstream.IsGame(S(@"C:\Any\a.exe", known: true), none, new[] { @"c:\any\A.exe" }));
		string list = Slipstream.WithPath(Slipstream.WithPath(Slipstream.WithPath("", @"C:\a.exe", true), @"C:\b.exe", true), @"c:\A.EXE", true);
		Check("game-lists", Slipstream.ListOf(list).Length == 2 && Slipstream.WithPath(list, @"C:\B.exe", false) == @"c:\A.EXE" && Slipstream.ListOf(null).Length == 0);

		// when: a made-up clock
		Slipstream.Course c = new Slipstream.Course();
		c.Step(0, true, true, false);
		bool wait = !c.Playing;
		c.Step(1400, true, true, false);
		wait &= !c.Playing;
		c.Step(1600, true, true, false);
		bool rests = c.Playing && c.Resting;
		c.Touch(2000);
		bool woke = c.Playing && !c.Resting;
		c.Step(6900, true, true, false);
		woke &= !c.Resting;
		c.Step(7000, true, true, false);
		woke &= c.Resting;
		c.Step(8000, true, true, true);
		bool busy = c.Playing && !c.Resting;
		c.Step(9000, false, true, false);
		bool away = c.Playing && !c.Resting;
		c.Step(37900, false, true, false);
		away &= c.Playing;
		c.Step(38000, false, true, false);
		away &= !c.Playing;
		c.Step(40000, true, true, false);
		c.Step(41000, false, true, false);
		c.Step(41200, true, true, false);
		c.Step(42000, true, true, false);
		bool flash = !c.Playing;   // it left in between: the time starts again
		c.Step(42800, true, true, false);
		bool ended = c.Playing;
		c.Step(43000, false, false, false);
		ended &= !c.Playing && !c.Resting;
		Check("course", wait && rests && woke && busy && away && flash && ended, $"wait {wait} rests {rests} woke {woke} busy {busy} away {away} flash {flash} ended {ended}");

		// who steps back
		const uint me = 1u;
		List<ProcessRow> rows = new List<ProcessRow>();
		Dictionary<uint, string?> paths = new Dictionary<uint, string?>();
		void P(uint pid, uint parent, string path, uint session = me, long at = 100, bool frozen = false)
		{
			rows.Add(new ProcessRow { Pid = pid, Parent = parent, Session = session, Name = Path.GetFileName(path), Started = at + pid, Suspended = frozen });
			paths[pid] = path;
		}
		string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
		P(10, 5, win + @"\explorer.exe");
		P(20, 10, @"D:\Steam\steam.exe");
		P(21, 20, @"D:\Steam\bin\steamwebhelper.exe");
		P(30, 20, @"D:\Steam\steamapps\common\Rig\bin\rig.exe");
		P(31, 30, @"D:\Crash\report.exe");
		P(32, 10, @"D:\Steam\steamapps\common\Rig\tools\side.exe");
		P(40, 10, @"C:\Apps\Notion.exe");
		P(41, 40, @"C:\Apps\Notion.exe");
		P(42, 10, @"C:\Apps\Discord.exe");
		P(43, 10, @"C:\Apps\Music.exe");
		P(44, 10, @"C:\Apps\Frozen.exe", frozen: true);
		P(45, 6, @"C:\Apps\Service.exe", session: 0);
		P(46, 10, win + @"\System32\RuntimeBroker.exe");
		P(47, 10, @"C:\Apps\Quiet.exe");
		P(48, 30, @"C:\Apps\Older.exe", at: 1);   // its parent's number was used again: not a child of the game
		P(50, 10, @"C:\Apps\Win81Layer.exe");
		P(51, 50, @"C:\Apps\FromTaskbar.exe");
		paths[47] = null;
		uint[] chosen = SlipstreamEase.Choose(rows, r => paths[r.Pid], 30, paths[30]!, 50, me, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\Apps\Music.exe" }).Select(r => r.Pid).ToArray();
		Check("who-steps-back", chosen.SequenceEqual(new uint[] { 40, 41, 48, 51 }), string.Join(" ", chosen));
		Check("home", SlipstreamEase.HomeOf(@"D:\Steam\steamapps\common\Rig\bin\rig.exe") == @"D:\Steam\steamapps\common\Rig\" && SlipstreamEase.HomeOf(@"D:\Play\a.exe") == @"D:\Play\" && SlipstreamEase.HomeOf(@"D:\a.exe") == "");
		Check("kept", new[] { "EasyAntiCheat_EOS", "vgc", "obs64", "Discord", "TeamSpeak", "lghub_agent", "RTSS", "ccSvcHst", "NVDisplay.Container" }.All(SlipstreamEase.Kept) && !new[] { "notion", "chrome", "claude", "googledrivefs", "everything" }.Any(SlipstreamEase.Kept) && SlipstreamEase.Guard("ccSvcHst") && SlipstreamEase.Guard("MsMpEng") && !SlipstreamEase.Guard("discord"));

		// for real, on programs of its own
		SlipstreamEase.QaFile = Path.Combine(outDir, "slipstream.json");
		List<Process> mine = new List<Process>();
		try
		{
			for (int i = 0; i < 3; i++)
			{
				mine.Add(Process.Start(new ProcessStartInfo(Path.Combine(win, "System32", "PING.EXE"), "-n 40 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!);
			}
			mine[2].PriorityClass = ProcessPriorityClass.High;
			System.Threading.Thread.Sleep(200);
			using ProcessTable table = new ProcessTable();
			table.Refresh();
			List<ProcessRow> own = table.Rows.Where(r => mine.Any(p => (uint)p.Id == r.Pid)).ToList();
			(uint, bool, uint)[] Now() => mine.Select(p => SlipstreamEase.StateOf((uint)p.Id)).ToArray();
			(uint, bool, uint)[] was = Now();
			SlipstreamEase.Apply(own);
			(uint, bool, uint)[] eased = Now();
			bool noted = File.Exists(SlipstreamEase.QaFile);
			SlipstreamEase.Apply(own);   // a second time changes nothing and loses nothing
			bool same = eased.SequenceEqual(Now());
			Check("ease", own.Count == 3 && was[0] == (0x20u, false, 5u) && eased[0] == (0x4000u, true, 2u) && eased[1] == eased[0] && eased[2] == was[2] && noted && same, string.Join(" ", was) + " -> " + string.Join(" ", eased));
			bool gone = SlipstreamEase.QaPutBack();
			Check("put-back", gone && Now().SequenceEqual(was), string.Join(" ", Now()));
			SlipstreamEase.Apply(own);
			gone = SlipstreamEase.QaRecover();
			Check("put-back-by-next-start", gone && Now().SequenceEqual(was));
			uint me2 = (uint)Environment.ProcessId;
			(uint, bool, uint) before = SlipstreamEase.StateOf(me2);
			SlipstreamEase.Apply(table.Rows.Where(r => r.Pid == me2).ToList());   // this program has windows
			(uint, bool, uint) held = SlipstreamEase.StateOf(me2);
			gone = SlipstreamEase.QaPutBack();
			Check("windows-stay-quick", held.Item1 == before.Item1 && held.Item2 == before.Item2 && held.Item3 <= 2u && gone && SlipstreamEase.StateOf(me2) == before, before + " -> " + held);
			MinimizedChecks(own, was, Now, Check);
			StartChecks(outDir, Check);
			ProcessRow one = own.First(r => r.Pid == (uint)mine[0].Id);
			SlipstreamEase.SetCalm(one.Pid, one.Started, true);
			bool calm = SlipstreamEase.StateOf(one.Pid) is (0x4000u, true, 5u);
			SlipstreamEase.SetCalm(one.Pid, one.Started, false);
			Check("efficiency-by-hand", calm && SlipstreamEase.StateOf(one.Pid) == was[0]);
			bool wrong = SlipstreamEase.End(one.Pid, one.Started + 1);
			bool right = SlipstreamEase.End(one.Pid, one.Started) && mine[0].WaitForExit(3000);
			Check("end", !wrong && right && SlipstreamEase.StartOf(one.Pid) == 0L);
			ProcessRow shut = own.First(r => r.Pid == (uint)mine[1].Id);
			SlipstreamEase.QaClose(shut);
			bool waits = !mine[1].HasExited;
			bool closed = mine[1].WaitForExit(12000);
			System.Threading.Thread.Sleep(200);
			bool kept = File.Exists(SlipstreamEase.QaFile);
			Check("close-for-game", waits && closed && !mine[2].HasExited && kept);
			Check("nothing-opens-after-a-restart", SlipstreamEase.QaRecover());
		}
		finally
		{
			foreach (Process p in mine)
			{
				try
				{
					if (!p.HasExited)
					{
						p.Kill();
					}
				}
				catch
				{
				}
				p.Dispose();
			}
		}

		// the light mode
		const ulong GB = 1048576uL;
		Check("lite", Lite.Decide("Auto", false, false, 16 * GB, 12) == Lite.Why.No && Lite.Decide("Auto", true, false, 16 * GB, 12) == Lite.Why.Battery && Lite.Decide("Auto", false, true, 16 * GB, 12) == Lite.Why.Battery
			&& Lite.Decide("Auto", false, false, 8 * GB, 12) == Lite.Why.SmallPc && Lite.Decide("Auto", false, false, 16 * GB, 4) == Lite.Why.SmallPc && Lite.Decide("Off", true, true, 4 * GB, 2) == Lite.Why.No && Lite.Decide("On", false, false, 64 * GB, 32) == Lite.Why.Chosen && Lite.Decide("Auto", false, false, 0, 12) == Lite.Why.No);
		Check("pace", ShellClock.Decide(0, false, true) == ShellClock.Mode.Playing && ShellClock.Decide(0, true, true) == ShellClock.Mode.Asleep && ShellClock.Decide(20000, false) == ShellClock.Mode.Active && ShellClock.Decide(20000, false, false, true) == ShellClock.Mode.Idle && ShellClock.IntervalMs(ShellClock.Mode.Playing) == 3000);
		IdleTrimPolicy t1 = new IdleTrimPolicy(), t2 = new IdleTrimPolicy();
		Check("pace-memory", t1.Evaluate(10000000, 70000, 9990000, false, false) == IdleTrimPolicy.Reason.None && t2.Evaluate(10000000, 70000, 9990000, false, false, true) == IdleTrimPolicy.Reason.Idle);

		// what starts with Windows
		byte[] off = StartupItems.Value(false, DateTime.UtcNow);
		Check("startup-value", StartupItems.IsOn(null) && StartupItems.IsOn(StartupItems.Value(true, DateTime.UtcNow)) && !StartupItems.IsOn(off) && off.Length == 12 && Math.Abs((DateTime.FromFileTimeUtc(BitConverter.ToInt64(off, 4)) - DateTime.UtcNow).TotalMinutes) < 1.0 && StartupItems.IsOn(new byte[] { 6, 0 }) && !StartupItems.IsOn(new byte[] { 7, 0 }));
		Check("startup-program", StartupItems.ProgramOf("\"C:\\a b\\c.exe\" --x") == @"C:\a b\c.exe" && StartupItems.ProgramOf(@"C:\a\c.exe -x") == @"C:\a\c.exe" && StartupItems.ProgramOf("%windir%\\c.exe") == win + "\\c.exe" && StartupItems.ProgramOf("rundll32 x") == null);
		Check("startup-package", StartupItems.PackageName("SpotifyAB.SpotifyMusic_zpdnekdrzrea0") == "Spotify Music" && StartupItems.PackageName("Claude_pzs8sxrjxfjjc") == "Claude");
		List<StartupItems.Item> starts = StartupItems.Read();
		Check("startup-read", starts.All(i => i.Name.Length > 0) && !StartupItems.Set(new StartupItems.Item("x", null, StartupItems.Kind.UserRun, "x", true), false), starts.Count + " entries, " + starts.Count(i => i.Enabled) + " on");

		// the readings of this PC
		using (ActivityModel model = new ActivityModel())
		{
			model.Read();
			model.Read();
			System.Threading.Thread.Sleep(1000);
			Stopwatch sw = Stopwatch.StartNew();
			long bytes = GC.GetAllocatedBytesForCurrentThread();
			ActivityModel.Reading r = model.Read()!;
			double ms = sw.Elapsed.TotalMilliseconds;
			bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
			ActivityModel.App? self = r.Apps.FirstOrDefault(a => a.Rows.Any(p => p.Pid == (uint)Environment.ProcessId));
			using Process now = Process.GetCurrentProcess();
			double sum = r.Apps.Sum(a => a.Cpu);
			Check("reading", r.Processes > 50 && r.Apps.Any(a => a.Key == ActivityModel.WindowsKey && a.Guarded) && self is { Guarded: true } && Math.Abs(sum - r.Cpu) < 0.12 && r.MemoryUsed > 0 && r.MemoryUsed < r.MemoryAll, $"{r.Processes} processes in {r.Apps.Count} programs, busy {r.Cpu:0.00}, sum {sum:0.00}, {ms:0.0} ms, {bytes / 1024} KB");
		}
		PerfMonitor meter = new PerfMonitor();
		System.Diagnostics.Stopwatch first = System.Diagnostics.Stopwatch.StartNew();
		meter.Update();
		double listed = first.Elapsed.TotalMilliseconds, best = double.MaxValue;
		for (int i = 0; i < 10; i++)
		{
			System.Diagnostics.Stopwatch each = System.Diagnostics.Stopwatch.StartNew();
			meter.Update();
			best = Math.Min(best, each.Elapsed.TotalMilliseconds);
		}
		long got = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up && n.NetworkInterfaceType is not (System.Net.NetworkInformation.NetworkInterfaceType.Loopback or System.Net.NetworkInformation.NetworkInterfaceType.Tunnel)).Sum(n => n.GetIPStatistics().BytesReceived);
		PerfMonitor.NetworkChanged();
		meter.Update();
		Check("meter", best < listed && best < 2.0 && meter.DownBytesPerSec >= 0.0 && meter.QaReceived > 0L && meter.QaReceived <= got + 50000000L, $"first {listed:0.0} ms, then {best:0.00} ms");
		LastUsed.QaClear();
		long tick = Environment.TickCount64, file = DateTime.UtcNow.ToFileTimeUtc();
		LastUsed.Note(@"C:\a.exe", tick + 1000);
		LastUsed.Note(@"C:\b.exe", tick + 2000);
		Check("last-used", LastUsed.NotFor(@"c:\B.exe", 0, tick + 9000, file) == 0L && LastUsed.NotFor(@"C:\a.exe", 0, tick + 9000, file) == 7000L && LastUsed.NotFor(@"C:\a.exe", file - 20000000L, tick + 9000, file) == 2000L && !LastUsed.Known(@"C:\c.exe")
			&& ActivityModel.NotUsed(60000) == "" && ActivityModel.NotUsed(2400000) == "not used for 40 min" && ActivityModel.NotUsed(10900000) == "not used for 3 h" && ActivityModel.NotUsed(260000000) == "not used for 3 days");
		Check("words", ActivityModel.Size(57 * 1048576.0) == "57 MB" && ActivityModel.Size(1.5 * 1073741824.0) == "1.5 GB" && ActivityModel.Size(1048576.0 * 3.25) is "3.3 MB" or "3.2 MB" && ActivityModel.Percent(0.0) == "0 %" && ActivityModel.Percent(0.034) == "3.4 %" && ActivityModel.Percent(0.42) == "42 %" && ActivityModel.Rate(1000.0) == "" && ActivityModel.Rate(2.5 * 1048576.0) == "2.5 MB/s");
		Check("part-of-windows", ActivityModel.IsPartOfWindows("svchost.exe", win + @"\System32\svchost.exe", 0, win + "\\") && ActivityModel.IsPartOfWindows("x", null, 1, win + "\\") && !ActivityModel.IsPartOfWindows("notepad.exe", win + @"\System32\notepad.exe", 1, win + "\\") && !ActivityModel.IsPartOfWindows("a.exe", @"C:\a.exe", 0, win + "\\") && ActivityModel.IsPartOfWindows("dwm.exe", win + @"\System32\dwm.exe", 1, win + "\\"));

		// the window, with made-up programs, and opened for real off the screens
		bool dark = ShellTheme.IsDark;
		try
		{
			foreach (bool night in new[] { true, false })
			{
				ShellTheme.ForceForTest(night);
				string at = night ? "dark" : "light";
				SavePng(Picture(ActivityWindow.QaPicture(MadeUp(), null, @"C:\Apps\Browser.exe", 1040, 700, out int shown), 1040, 700), Path.Combine(outDir, "activity-" + at + ".png"));
				Check("activity-" + at, shown == 7 + 4, shown + " rows");
				SavePng(Picture(ActivityWindow.QaPicture(MadeUp(), null, null, 1040, 700, out int simple), 1040, 700), Path.Combine(outDir, "activity-simple-" + at + ".png"));
				Check("activity-simple-" + at, simple == 7 + MadeUp()[1].Apps.Select(ProgramsPage.GroupOf).Distinct().Count(), simple + " rows with the names of the groups");
				SavePng(Picture(ActivityWindow.QaPicture(MadeUp(), MadeUpStarts(), null, 760, 640, out _, MadeUpLastStarts()), 760, 640), Path.Combine(outDir, "activity-signin-" + at + ".png"));
			}
			ShellTheme.ForceForTest(true);
			using Process own = Process.GetCurrentProcess();
			long before = own.PrivateMemorySize64;
			Stopwatch sw = Stopwatch.StartNew();
			ActivityWindow w = new ActivityWindow("Programs") { WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000.0, Top = -6000.0, ShowActivated = false, ShowInTaskbar = false };
			bool drawn = false;
			w.ContentRendered += delegate { drawn = true; };
			((Window)w).Show();
			ProgramsPage programs = w.QaPage<ProgramsPage>("Programs");
			Until(() => drawn, 5000);
			double open = sw.Elapsed.TotalMilliseconds;
			Until(() => programs.QaRows > 5, 5000);
			double filled = sw.Elapsed.TotalMilliseconds;
			Until(() => false, 4500);
			own.Refresh();
			long grew = own.PrivateMemorySize64 - before;
			int rowsLive = programs.QaRows;
			string only = w.QaSearch("dwm");
			Check("activity-live", rowsLive > 5 && only == "Windows", $"window {open:0} ms, filled {filled:0} ms, {rowsLive} rows, +{grew / 1048576} MB; 'dwm' finds {only}");
			w.Close();

			AppSettings s = SettingsStore.Load();
			PcSettingsWindow hub = new PcSettingsWindow(null!) { Left = -6000.0, Top = -6000.0, ShowActivated = false, ShowInTaskbar = false };
			PcSettingsWindow.QaRunning = MadeUp()[1].Apps;
			hub.QaRender(Path.Combine(outDir, "settings-slipstream.png"), "slipstream", 1100.0, 1250.0);
			ShellTheme.ForceForTest(false);
			hub.QaRender(Path.Combine(outDir, "settings-slipstream-light.png"), "slipstream", 1100.0, 1250.0);
			hub.Close();
			Check("settings-page", HubCatalog.Rows.Count(r => r.Page == "slipstream") == 11);
		}
		finally
		{
			PcSettingsWindow.QaRunning = null;
			ShellTheme.ForceForTest(dark);
		}
		lines.Add(bad == 0 ? "ALL PASS" : bad + " FAILED");
		File.WriteAllLines(Path.Combine(outDir, "slipstream-checks.txt"), lines);
		return bad == 0 ? 0 : 1;
	}

	private static void Until(Func<bool> done, int ms)
	{
		DispatcherFrame frame = new DispatcherFrame();
		Stopwatch sw = Stopwatch.StartNew();
		DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(5) };
		t.Tick += delegate { frame.Continue = !done() && sw.ElapsedMilliseconds < ms; };
		t.Start();
		Dispatcher.PushFrame(frame);
		t.Stop();
	}

	private static BitmapSource Picture(FrameworkElement e, int w, int h)
	{
		e.Measure(new Size(w, h));
		e.Arrange(new Rect(0, 0, w, h));
		e.UpdateLayout();
		Until(() => false, 30);
		e.UpdateLayout();
		RenderTargetBitmap b = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
		b.Render(e);
		b.Freeze();
		return b;
	}

	// No program of this PC in the pictures.
	private static ActivityModel.Reading[] MadeUp()
	{
		uint pid = 1000;
		ActivityModel.App A(string name, int count, long mb, double cpu, double io = 0.0, bool guarded = false, bool hung = false, bool window = true, double hours = 0.0)
		{
			List<ProcessRow> rows = new List<ProcessRow>();
			List<double> shares = new List<double>();
			for (int i = 0; i < count; i++)
			{
				rows.Add(new ProcessRow { Pid = pid += 4, Session = 1, Name = name.ToLowerInvariant().Replace(" ", "") + ".exe", Started = 1, Private = mb * 1048576L * (count - i) * 2 / (count * (count + 1)) });
				shares.Add(cpu * (count - i) * 2 / (count * (count + 1)));
			}
			string? path = guarded ? null : @"C:\Apps\" + name + ".exe";
			return new ActivityModel.App(path ?? ActivityModel.WindowsKey, name, path, rows, shares, cpu, mb * 1048576L, io, guarded, window, hung, (long)(hours * 3600000.0));
		}
		List<ActivityModel.App> apps = new List<ActivityModel.App>
		{
			A("Browser", 4, 1514, 0.034, 2.4 * 1048576.0), A("Windows", 91, 1320, 0.021, 310000.0, guarded: true), A("Notes", 6, 791, 0.004, hours: 3.0), A("Voice chat", 5, 699, 0.012), A("File sync", 1, 230, 0.0, 640000.0, window: false), A("Editor", 1, 188, 0.0, hung: true), A("Music", 3, 96, 0.006)
		};
		ActivityModel.Reading R(double cpu, long mb, double io, double down) => new ActivityModel.Reading(apps, 214, cpu, mb * 1048576L, 16252L * 1048576L, io, down, down / 9.0);
		List<ActivityModel.Reading> all = new List<ActivityModel.Reading>();
		for (int i = 0; i < 46; i++)
		{
			all.Add(R(0.10 + 0.07 * Math.Sin(i * 0.6) + (i is > 20 and < 27 ? 0.34 : 0.0), 9400 + i * 14, i % 9 == 0 ? 9.0e6 : 1.2e6 + 4e5 * Math.Cos(i), 2.4e6 + 2e6 * Math.Sin(i * 0.4)));
		}
		return all.ToArray();
	}

	private static List<StartupItems.Item> MadeUpStarts() => new List<StartupItems.Item>
	{
		new StartupItems.Item("File sync", @"C:\Apps\File sync.exe", StartupItems.Kind.AllRun, "a", true), new StartupItems.Item("Voice chat", @"C:\Apps\Voice chat.exe", StartupItems.Kind.UserRun, "b", true),
		new StartupItems.Item("Music", null, StartupItems.Kind.Packaged, "c", false), new StartupItems.Item("Updater", @"C:\Apps\Updater.exe", StartupItems.Kind.UserRun, "d", false)
	};
}
