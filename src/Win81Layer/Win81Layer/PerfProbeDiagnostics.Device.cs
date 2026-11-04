#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// --perfprobe <outDir> deviceflip --software-render: the production path of RenderDevice against handle counts. The device
// comes up for Metro Start alone and goes back at hide with no help from a test, a window created meanwhile goes back too, a
// Metro Start user keeps it, and repeated cycles do not grow. Offscreen, never activated.
// --perfprobe <outDir> surfaces [--software-render]: the real windows offscreen, hosted in the given mode, in pictures through
// RenderTargetBitmap, which is the software rasterizer: an effect or a cached surface that breaks in software shows here. Text
// comes out greyscale in this path, so its look is for the eye on the real window. The pictures show this PC's window list, so
// they stay local.
internal static partial class PerfProbeDiagnostics
{
	private static uint HandleCount()
	{
		GetProcessHandleCount(GetCurrentProcess(), out uint handles);
		return handles;
	}

	private static async Task RunDeviceFlip()
	{
		if (!App.ProcessSoftwareRendering)
		{
			throw new InvalidOperationException("deviceflip needs --software-render");
		}
		List<string> results = new List<string>();
		void Check(string name, bool ok, string detail)
		{
			results.Add((ok ? "PASS " : "FAIL ") + name + ": " + detail);
		}
		List<Window> bars = new List<Window>();
		for (int i = 0; i < 2; i++)
		{
			TaskbarWindow tb = new TaskbarWindow { Left = -4000.0 - i * 2200.0, Top = -4000.0, Width = 1920.0, Height = 48.0 };
			NoActivate(tb);
			tb.Show();
			bars.Add(tb);
		}
		Surfaces s = await BuildSurfaces(forOpen: false);
		await WaitApps(s, 20000);
		await DelayUntil(10000);
		StartScreen start = s.Start;
		start.Width = 1366.0;
		start.Height = 768.0;
		start.Left = -6000.0;
		start.Top = -6000.0;
		start.ShowActivated = false;
		start.Topmost = false;
		NoActivate(start);
		// The first show builds what a deferred Metro Start needs: what it adds is not the device, so the baseline comes after it.
		uint rest = HandleCount();
		start.Show();
		await Delay(3000);
		uint firstUp = HandleCount();
		start.Hide();
		await Delay(3000);
		uint baseline = HandleCount();
		double privBaseline = Memory().PrivateMB;
		Check("no-device-before-the-first-show", rest < 1300, $"handles {rest} with two bars and every prewarm done");
		Check("device-for-the-first-show", firstUp > rest + 500, $"handles {rest} -> {firstUp}");
		Check("given-back-after-the-first-show", baseline < firstUp - 500, $"handles {firstUp} -> {baseline}, 3 s after the hide");
		List<object> cycles = new List<object>();
		bool allUp = true;
		bool allDown = true;
		double lastPriv = privBaseline;
		for (int i = 0; i < 4; i++)
		{
			start.Show();
			await Delay(1500);
			uint up = HandleCount();
			bool held = RenderDevice.Held;
			double privUp = Memory().PrivateMB;
			start.Hide();
			await Delay(3000);
			uint down = HandleCount();
			lastPriv = Memory().PrivateMB;
			cycles.Add(new { Up = up, Down = down, Held = held, PrivUp = Math.Round(privUp, 1), PrivDown = Math.Round(lastPriv, 1) });
			allUp &= held && up > baseline + 500;
			allDown &= !RenderDevice.Held && down < baseline + 120;
		}
		Report["cycles"] = cycles;
		Check("device-up-on-every-show", allUp, $"baseline {baseline}, up > {baseline + 500} in 4 of 4");
		Check("device-back-on-every-hide", allDown, $"baseline {baseline}, down < {baseline + 120} in 4 of 4");
		Check("no-growth-over-the-cycles", lastPriv < privBaseline + 12.0, $"private {privBaseline:0.0} -> {lastPriv:0.0} MB");
		// A window made while the device is up comes up on it, and must not keep it after Metro Start hides.
		start.Show();
		await Delay(1000);
		Window extra = new Window { Left = -7000.0, Top = -7000.0, Width = 64.0, Height = 64.0, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
		NoActivate(extra);
		extra.Show();
		await Delay(500);
		extra.Hide();
		start.Hide();
		await Delay(3000);
		uint afterExtra = HandleCount();
		Check("window-made-meanwhile-goes-back", afterExtra < baseline + 120, $"baseline {baseline}, after {afterExtra}, the extra window still exists (hidden)");
		extra.Close();
		// Metro Start as the user's Start: the device stays for the session.
		AppSettings? over = SettingsStore.DiagnosticsOverride;
		if (over != null)
		{
			over.Win7StartMenuEnabled = false;
			start.Show();
			await Delay(1500);
			start.Hide();
			await Delay(3000);
			uint kept = HandleCount();
			Check("metro-start-user-keeps-it", RenderDevice.Held && kept > baseline + 500, $"baseline {baseline}, 3 s after the hide {kept}");
			over.Win7StartMenuEnabled = true;
			start.Show();
			await Delay(1000);
			start.Hide();
			await Delay(3000);
			uint back = HandleCount();
			Check("back-to-windows-7-start-gives-it-back", !RenderDevice.Held && back < baseline + 120, $"baseline {baseline}, after {back}");
		}
		Report["deviceflip"] = results.ToArray();
		File.WriteAllLines(Path.Combine(_outDir, "deviceflip-checks.txt"), results);
		foreach (Window b in bars)
		{
			try { b.Close(); } catch { }
		}
		if (results.Any(r => r.StartsWith("FAIL", StringComparison.Ordinal)))
		{
			throw new InvalidOperationException("deviceflip checks failed");
		}
	}

	private static void UnitSoftwareRenderMigration()
	{
		AppSettings win7 = new AppSettings { Win7StartMenuEnabled = true };
		SettingsStore.MigrateSoftwareRenderDefault(win7);
		UnitCheck("software-render-migrates-windows-7-start", win7.ProcessSoftwareRender && win7.ProcessSoftwareRenderDefaultV1, "Windows 7 Start, flag unset -> Lighter rendering on, flag set");
		win7.ProcessSoftwareRender = false;
		SettingsStore.MigrateSoftwareRenderDefault(win7);
		UnitCheck("software-render-later-choice-holds", !win7.ProcessSoftwareRender, "the user turned it off afterwards -> stays off");
		AppSettings metro = new AppSettings { Win7StartMenuEnabled = false };
		SettingsStore.MigrateSoftwareRenderDefault(metro);
		UnitCheck("software-render-metro-start-unchanged", !metro.ProcessSoftwareRender && metro.ProcessSoftwareRenderDefaultV1, "Metro Start -> stays as it is, flag set");
		metro.Win7StartMenuEnabled = true;
		SettingsStore.MigrateSoftwareRenderDefault(metro);
		UnitCheck("software-render-migrates-once", !metro.ProcessSoftwareRender, "Windows 7 Start chosen after the migration ran -> not changed");
	}

	private static void UnitWin7IconHold()
	{
		W7Icons.Clear();
		W7Icons.HoldRequests = true;
		W7Icons.Request(@"C:\no-such-folder\one.exe", 16, 16, "one");
		W7Icons.Request(@"C:\no-such-folder\two.exe", 16, 16, "two");
		W7Icons.Request(@"C:\no-such-folder\two.exe", 16, 16, "two");
		bool held = W7Icons.HeldCount == 2;
		W7Icons.HoldRequests = false;
		UnitCheck("win7-icons-held-during-prewarm", held, $"two paths requested under the hold -> {W7Icons.HeldCount} held");
		W7Icons.Request(@"C:\no-such-folder\one.exe", 16, 16, "one");
		UnitCheck("win7-icons-search-takes-a-held-one", W7Icons.HeldCount == 1, $"one asked for outside the hold -> {W7Icons.HeldCount} left");
		W7Icons.ReleaseHeld();
		UnitCheck("win7-icons-released", W7Icons.HeldCount == 0, $"after the release -> {W7Icons.HeldCount} left");
		W7Icons.Clear();
	}

	// The hold on the real prewarm: the main view has its icons with no worker work for All Programs, and the first open lets the
	// rest go. Reports how long the fill takes from that moment, which is what a user who goes straight to All Programs sees. The
	// menu is never shown here (this is the real window, not the QA one): the release is the first thing ShowMenu does, and
	// --win7starttest checks that it does.
	private static async Task RunWin7Hold()
	{
		List<string> results = new List<string>();
		void Check(string name, bool ok, string detail)
		{
			results.Add((ok ? "PASS " : "FAIL ") + name + ": " + detail);
		}
		Surfaces s = await BuildSurfaces(forOpen: false);
		await WaitApps(s, 20000);
		await Delay(3000);
		Win7StartMenu menu = s.Win7 ?? throw new InvalidOperationException("no Windows 7 menu");
		// The profile this process can read may have no pins or recent programs: three real ones through the override.
		if (SettingsStore.DiagnosticsOverride is AppSettings over)
		{
			over.Win7StartMenuPins = s.Start.AllApps.Where(a => !string.IsNullOrEmpty(a.LaunchPath)).Take(3).Select(a => a.LaunchPath).ToList();
		}
		menu.Prewarm();
		await Delay(3000);
		int held = W7Icons.HeldCount;
		var before = menu.QaIconCounts();
		Check("main-view-has-its-icons", before.Main > 0 && before.MainIcons == before.Main && before.Letters == 0, $"{before.MainIcons} of {before.Main} rows, {before.Letters} letter tiles");
		Check("all-programs-icons-wait", held > 0 && before.AllIcons < before.All, $"{held} requests held, {before.AllIcons} of {before.All} rows have an icon");
		Stopwatch fill = Stopwatch.StartNew();
		W7Icons.ReleaseHeld();
		long firstIcon = -1;
		int atOneSecond = -1;
		var now = before;
		while (fill.ElapsedMilliseconds < 20000L)
		{
			await Delay(20);
			now = menu.QaIconCounts();
			if (firstIcon < 0 && now.AllIcons > before.AllIcons)
			{
				firstIcon = fill.ElapsedMilliseconds;
			}
			if (atOneSecond < 0 && fill.ElapsedMilliseconds >= 1000L)
			{
				atOneSecond = now.AllIcons;
			}
			if (now.AllIcons == now.All)
			{
				break;
			}
		}
		long allIcons = fill.ElapsedMilliseconds;
		menu.QaShowAllPrograms();
		var shown = menu.QaIconCounts();
		Report["firstIconMs"] = firstIcon;
		Report["allIconsMs"] = allIcons;
		Report["rowsAtOneSecond"] = atOneSecond;
		Report["rows"] = now.All;
		Check("first-open-fills-all-programs", now.AllIcons == now.All && W7Icons.HeldCount == 0, $"{now.AllIcons} of {now.All} rows; the first after {firstIcon} ms, {atOneSecond} after 1 s, all after {allIcons} ms");
		Check("all-programs-then-has-them", shown.AllIcons == shown.All, $"{shown.AllIcons} of {shown.All} rows at the first show of All Programs after that");
		Report["win7hold"] = results.ToArray();
		File.WriteAllLines(Path.Combine(_outDir, "win7hold-checks.txt"), results);
		if (results.Any(r => r.StartsWith("FAIL", StringComparison.Ordinal)))
		{
			throw new InvalidOperationException("win7hold checks failed");
		}
	}

	private static async Task RunSurfaces()
	{
		SettingsWorld.Current = new FakeSettingsWorld("this-pc");
		Surfaces s = await BuildSurfaces(forOpen: true);
		await WaitApps(s, 20000);
		await Delay(1500);
		TaskbarWindow bar = new TaskbarWindow { Left = -4000.0, Top = -4000.0, Width = 1920.0, Height = 48.0 };
		NoActivate(bar);
		bar.Show();
		await SurfacePicture(bar, "bar");
		if (s.Win7 != null)
		{
			s.Win7.ShowMenu("qa");
			await SurfacePicture(s.Win7, "win7start");
			s.Win7.Dismiss("qa", instant: true);
		}
		SearchPane search = new SearchPane(() => s.Start.Apps, delegate { }, () => s.Start.WorkspaceNames(), delegate { }) { Left = -6000.0, Top = -6000.0, Height = 920.0, Topmost = false, ShowActivated = false };
		NoActivate(search);
		search.QaRender(Path.Combine(_outDir, "search-rtb.png"), "Paris", 920.0);
		search.Show();
		await SurfacePicture(search, "search");
		search.Close();
		AppSwitcher switcher = new AppSwitcher { Topmost = false };
		NoActivate(switcher);
		switcher.QaRender(Path.Combine(_outDir, "switcher-rtb.png"), 1);
		switcher.Left = -4000.0;
		switcher.Top = -4000.0;
		switcher.Show();
		await SurfacePicture(switcher, "switcher");
		switcher.Close();
		LockWindow lockWindow = new LockWindow(primary: true) { Left = -6000.0, Top = -6000.0, Width = 1920.0, Height = 1080.0, Topmost = false, ShowActivated = false };
		NoActivate(lockWindow);
		lockWindow.UpdateClock();
		lockWindow.Show();
		await SurfacePicture(lockWindow, "lock");
		lockWindow.Close();
		SettingsPane settingsPane = new SettingsPane { Left = -6000.0, Top = -6000.0, Height = 1040.0, Topmost = false, ShowActivated = false };
		NoActivate(settingsPane);
		settingsPane.QaRender(Path.Combine(_outDir, "settingspane-rtb.png"));
		settingsPane.Show();
		await SurfacePicture(settingsPane, "settingspane");
		settingsPane.Close();
		await ActionCenterPicture();
		foreach (string page in new[] { "appearance", "home" })
		{
			PcSettingsWindow hub = new PcSettingsWindow(null!) { Left = -5000.0, Top = -5000.0, ShowActivated = false, ShowInTaskbar = false, Width = 980.0, Height = 760.0 };
			NoActivate(hub);
			hub.OpenCategory(page);
			hub.Show();
			await SurfacePicture(hub, "pcsettings-" + page);
			hub.Close();
		}
		StartScreen start = s.Start;
		start.Width = 1366.0;
		start.Height = 768.0;
		start.Left = -6000.0;
		start.Top = -6000.0;
		start.ShowActivated = false;
		start.Topmost = false;
		NoActivate(start);
		start.Show();
		await Delay(1500);
		await SurfacePicture(start, "metrostart");
		start.Hide();
		bar.Close();
	}

	// The Action Center's real window, laid out as a show lays it out.
	private static async Task ActionCenterPicture()
	{
		ActionCenter.Prewarm();
		if (typeof(ActionCenter).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) is not ActionCenter ac)
		{
			Note("no Action Center");
			return;
		}
		MethodInfo? layout = typeof(ActionCenter).GetMethod("LayoutPanel", BindingFlags.Instance | BindingFlags.NonPublic);
		typeof(ActionCenter).GetMethod("ApplyMetroTheme", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(ac, null);
		double height = layout?.Invoke(ac, new object[] { 400.0, 900.0 }) is double h ? h : 600.0;
		ac.Left = -5000.0;
		ac.Top = -5000.0;
		ac.Width = 400.0;
		ac.Height = height;
		ac.Topmost = false;
		ac.ShowActivated = false;
		NoActivate(ac);
		ac.Show();
		if (typeof(ActionCenter).GetField("_slide", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(ac) is TranslateTransform slide)
		{
			slide.BeginAnimation(TranslateTransform.XProperty, null);
			slide.BeginAnimation(TranslateTransform.YProperty, null);
			slide.X = 0.0;
			slide.Y = 0.0;
		}
		await SurfacePicture(ac, "actioncenter");
		ac.Hide();
	}

	private static async Task SurfacePicture(Window w, string name)
	{
		await NextRender();
		await Delay(800);
		try
		{
			if (w.Content is not Visual content)
			{
				Note($"{name}: no content");
				return;
			}
			RenderTargetBitmap rtb = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(w.ActualWidth)), Math.Max(1, (int)Math.Ceiling(w.ActualHeight)), 96.0, 96.0, PixelFormats.Pbgra32);
			rtb.Render(content);
			PngBitmapEncoder png = new PngBitmapEncoder();
			png.Frames.Add(BitmapFrame.Create(rtb));
			using FileStream file = File.Create(Path.Combine(_outDir, name + ".png"));
			png.Save(file);
			Note($"{name}: {rtb.PixelWidth} x {rtb.PixelHeight}");
		}
		catch (Exception ex)
		{
			Note($"{name}: picture failed: {ex.Message}");
		}
	}
}
