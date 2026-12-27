#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// --mactest <dir>: the menu bar and the dock in pictures, and the macOS style profile. Read-only, off the screens.
internal static partial class SeasonalDiagnostics
{
	internal static void BeginMac(Application app, string[] args)
	{
		string outDir = args[Array.IndexOf(args, "--mactest") + 1];
		app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action)delegate
		{
			int code = 2;
			try
			{
				Directory.CreateDirectory(outDir);
				code = RunMac(outDir);
			}
			catch (Exception ex)
			{
				File.WriteAllText(Path.Combine(outDir, "mac-error.txt"), ex.ToString());
			}
			finally
			{
				app.Shutdown(code);
			}
		});
	}

	private static int RunMac(string outDir)
	{
		List<string> lines = new List<string>();
		int bad = 0;
		void Check(string name, bool ok, string note = "")
		{
			bad += ok ? 0 : 1;
			lines.Add((ok ? "PASS " : "FAIL ") + name + (note.Length > 0 ? "  " + note : ""));
			File.WriteAllLines(Path.Combine(outDir, "mac-checks.txt"), lines);
		}

		// the profile: what it turns on, that the others turn it off, and that going back is exact
		AppSettings real = SettingsStore.Load();
		ShellProfileOwnedSettings mine = ShellProfileOwnedSettings.Capture(real);
		AppSettings mac = ShellProfileManager.BuildDefaultsForTest(ShellProfileIds.MacOS, real).ApplyTo(real);
		Check("profile-on", mac.MenuBar && mac.TaskbarMagnify && mac.DesktopWidgets && mac.AlchemyCursors == AlchemyPalettes.Mac && mac.TaskbarAlignment == "Center" && mac.TaskbarPosition == "Bottom" && mac.TaskbarEnabled && mac.Win7StartMenuEnabled && mac.StartLogo.Length > 0,
			$"logo {mac.StartLogo}");
		Check("profile-exact-return", ShellProfileManager.OwnedEqualForTest(ShellProfileOwnedSettings.Capture(mine.ApplyTo(mac)), mine) && !ShellProfileManager.OwnedEqualForTest(ShellProfileOwnedSettings.Capture(mac), mine));
		Check("profile-others-off", new[] { ShellProfileIds.Windows81, ShellProfileIds.Windows7, ShellProfileIds.Native }.All(id =>
		{
			AppSettings a = ShellProfileManager.BuildDefaultsForTest(id, mac).ApplyTo(mac);
			return !a.MenuBar && !a.TaskbarMagnify && a.StartLogo.Length == 0 && a.AlchemyCursors.Length == 0;
		}));
		Check("profile-listed", ShellProfileManager.Profiles.Count(p => p.Id == ShellProfileIds.MacOS) == 1);

		string self = File.ReadAllText(ShellProfileDiagnostics.RunSelfTest());
		using (System.Text.Json.JsonDocument d = System.Text.Json.JsonDocument.Parse(self))
		{
			// (its last part writes state files, which this read-only run does not do)
			string[] passed = d.RootElement.GetProperty("Checks").EnumerateArray().Select(c => c.GetString() ?? "").ToArray();
			bool ok = new[] { "windows81-invariants", "windows7-invariants", "macos-invariants", "native-recovery-invariants", "pointer-profile-invariants", "profile-slot-roundtrip" }.All(passed.Contains);
			Check("profile-selftest", ok, string.Join(" ", passed));
		}

		// where Start opens, and the room that is kept free
		Check("start-place", TaskbarWindow.StartPlace(mac) == ("Top", false) && TaskbarWindow.StartPlace(new AppSettings { TaskbarPosition = "Bottom", TaskbarAlignment = "Center" }) == ("Bottom", true)
			&& TaskbarWindow.StartPlace(new AppSettings { MenuBar = true, TaskbarEnabled = false, TaskbarPosition = "Left", TaskbarAlignment = "Left" }) == ("Left", false));
		System.Windows.Forms.Screen screen = System.Windows.Forms.Screen.PrimaryScreen!;
		System.Drawing.Rectangle b = screen.Bounds;
		int had = TaskbarWorkArea.TopOf(screen);
		TaskbarWorkArea.SetTop(screen, 28);
		bool room = TaskbarWorkArea.Expected(screen, "Bottom", 60) == System.Drawing.Rectangle.FromLTRB(b.Left, b.Top + 28, b.Right, b.Bottom - 60)
			&& TaskbarWorkArea.Expected(screen, "Left", 60) == System.Drawing.Rectangle.FromLTRB(b.Left + 60, b.Top + 28, b.Right, b.Bottom);
		TaskbarWorkArea.SetTop(screen, 0);
		room &= TaskbarWorkArea.Expected(screen, "Bottom", 60) == System.Drawing.Rectangle.FromLTRB(b.Left, b.Top, b.Right, b.Bottom - 60);
		TaskbarWorkArea.SetTop(screen, had);
		Check("work-area", room);
		Check("swell-curve", TaskbarWindow.SwellFor(0.0, 0.55) == 1.55 && TaskbarWindow.SwellFor(200.0, 0.55) == 1.0 && TaskbarWindow.SwellFor(48.0, 0.55) is > 1.2 and < 1.5);

		// pictures over a landscape: dark rest, plain dark and light, each at rest and with the mouse over the fourth app
		string scene = Path.Combine(outDir, "scene.png");
		SavePng(Scene(window: false), scene);
		string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
		string[] exes = new[] { "explorer.exe", "System32\\notepad.exe", "System32\\mspaint.exe", "System32\\cmd.exe", "regedit.exe", "System32\\Taskmgr.exe", "System32\\mmc.exe", "System32\\SnippingTool.exe", "System32\\charmap.exe" }
			.Select(n => Path.Combine(win, n)).Where(File.Exists).ToArray();
		string logos = Path.Combine(outDir, "mods", "logos");
		Directory.CreateDirectory(logos);
		foreach (string own in Directory.EnumerateFiles(Path.Combine(outDir, "..", ".."), "logo-*.svg"))
		{
			File.Copy(own, Path.Combine(logos, Path.GetFileName(own).Substring(5)), overwrite: true);
		}
		Mods.TestFolder = Path.Combine(outDir, "mods");
		foreach (string look in new[] { "rest", "dark", "light" })
		{
			AppSettings s = look == "rest" ? RestSettings(mac) : mac.Clone();
			if (look != "rest")
			{
				s.SeasonalActive = "";
				s.TaskbarColorMode = "Wallpaper";
				s.TaskbarTransparent = false;
			}
			s.TaskbarBody = GlassBack.GlassId;
			SettingsStore.DiagnosticsOverride = s;
			SeasonalTheme.DiagnosticsOwnsWallpaper = false;
			ShellTheme.ForceForTest(look != "light");
			ShellTheme.SyncRest();
			DarkRest.Sync();
			TaskbarTheme.DiagnosticsWallpaperPath = scene;
			TaskbarTheme.Invalidate();
			GlassBack.Reload();
			StartLogo.Apply();

			TaskbarWindow menu = new TaskbarWindow(BarRole.Menu) { Left = -4000.0, Top = -4000.0, Width = 1920.0, Height = 28.0 };
			menu.Show();
			BitmapSource top = menu.QaLookStrip(1920.0, exes, out Rect start, out Rect tray);
			menu.QaFront("Notepad");
			top = menu.QaRedraw(1920.0, out _);
			TaskbarWindow dock = new TaskbarWindow(BarRole.Dock) { Left = -4000.0, Top = -4000.0, Width = 1920.0, Height = 70.0 };
			dock.Show();
			dock.QaLookStrip(1920.0, exes, out _, out _);
			BitmapSource low = dock.QaRedraw(1920.0, out _);
			(Rect island, _, bool shown) = dock.QaIslands();
			(int beside, int under, int above) = (Alpha(low, 200, low.PixelHeight / 2), Alpha(low, 960, low.PixelHeight - 1), Alpha(low, 960, 2));
			BitmapSource big = dock.QaSwell(1920.0, 3, out double most, out double next);
			SavePng(Mac(scene, top, low), Path.Combine(outDir, "desktop-" + look + ".png"));
			SavePng(Zoom(scene, top, new Int32Rect(0, 0, 640, 28), 0), Path.Combine(outDir, "menu-left-" + look + ".png"));
			SavePng(Zoom(scene, top, new Int32Rect(1280, 0, 640, 28), 0), Path.Combine(outDir, "menu-right-" + look + ".png"));
			SavePng(Zoom(scene, low, new Int32Rect(640, 0, 640, low.PixelHeight), 1080 - low.PixelHeight), Path.Combine(outDir, "dock-" + look + ".png"));
			SavePng(Zoom(scene, big, new Int32Rect(640, 0, 640, big.PixelHeight), 1080 - big.PixelHeight), Path.Combine(outDir, "dock-mouse-" + look + ".png"));
			if (look == "rest")
			{
				Check("menu-size", top.PixelHeight == 28 && start.Left < 12.0 && start.Width is > 30.0 and < 60.0 && tray.Right > 1900.0, $"start {start.Left:0}+{start.Width:0}, tray to {tray.Right:0}");
				Check("dock-size", low.PixelHeight == (int)Math.Round(TaskbarMetrics.BarHeight) + 10 && shown && Math.Abs(island.Left + island.Right - 1920.0) < 3.0 && island.Width is > 300.0 and < 900.0 && island.Top >= 10.0, $"{island.Left:0}..{island.Right:0}, {island.Top:0}..{island.Bottom:0} of {low.PixelHeight}");
				Check("dock-mouse-through", beside == 0 && under > 0 && above == 0, $"beside {beside}, under {under}, above {above}");
				Check("dock-swell", most is > 1.5 and < 1.56 && next is > 1.2 and < 1.5, $"{most:0.00}, next {next:0.00}");
			}
			menu.Close();
			dock.Close();
			if (look == "rest")
			{
				// the usual single bar with growing icons: they must stay inside its window
				s.MenuBar = false;
				TaskbarWindow whole = new TaskbarWindow { Left = -4000.0, Top = -4000.0, Width = 1920.0, Height = TaskbarMetrics.BarHeight };
				whole.Show();
				whole.QaLookStrip(1920.0, exes, out _, out _);
				BitmapSource one = whole.QaSwell(1920.0, 3, out double grown, out _);
				SavePng(Zoom(scene, one, new Int32Rect(640, 0, 640, one.PixelHeight), 1080 - one.PixelHeight), Path.Combine(outDir, "whole-mouse.png"));
				Check("whole-swell", grown is > 1.2 and < 1.35 && Enumerable.Range(700, 520).All(x => Alpha(one, x, 0) <= 1), $"{grown:0.00}");
				whole.Close();
			}
		}
		// both bars started and stopped as the launcher does it, on a screen without the tray, with their windows off the screens
		if (System.Windows.Forms.Screen.AllScreens.FirstOrDefault(x => !x.Primary) is System.Windows.Forms.Screen other)
		{
			AppSettings s = RestSettings(mac);
			s.TaskbarSameOnAllDisplays = true;
			SettingsStore.DiagnosticsOverride = s;
			System.Drawing.Rectangle free = TaskbarWorkArea.Current(other);
			TaskbarWindow[] pair = { new TaskbarWindow(BarRole.Menu) { Left = -6000.0, Top = -4000.0 }, new TaskbarWindow(BarRole.Dock) { Left = -6000.0, Top = -4000.0 } };
			foreach (TaskbarWindow t in pair)
			{
				t.StartOn(other);
			}
			DispatcherFrame frame = new DispatcherFrame();
			DispatcherTimer end = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
			end.Tick += delegate { end.Stop(); frame.Continue = false; };
			end.Start();
			Dispatcher.PushFrame(frame);
			(string front, int own) = pair[0].QaLive();
			(string none, int apps) = pair[1].QaLive();
			Check("live-pair", front.Length > 0 && own == 0 && none.Length == 0 && apps > 0 && pair[0].BarEdge == "Top" && pair[1].BarEdge == "Bottom" && pair[0].Left < -3000.0, $"in front '{(front.Length > 0 ? front.Length + " letters" : "nothing")}', {apps} apps on the dock");
			foreach (TaskbarWindow t in pair)
			{
				t.StopBar();
			}
			// what a changed setting says to the bars must not reach the stopped ones
			StartLogo.Apply();
			TaskbarWindow.RaiseTaskbarSizeChanged();
			Check("live-pair-stopped", TaskbarWorkArea.Current(other) == free && TaskbarWorkArea.TopOf(other) == 0 && pair.All(t => !t.IsVisible));
		}
		Mods.TestFolder = null;
		TaskbarTheme.DiagnosticsWallpaperPath = null;
		SettingsStore.DiagnosticsOverride = null;
		return bad == 0 ? 0 : 1;
	}

	private static int Alpha(BitmapSource p, int x, int y)
	{
		byte[] one = new byte[4];
		p.CopyPixels(new Int32Rect(x, y, 1, 1), one, 4, 0);
		return one[3];
	}

	private static BitmapSource Mac(string scene, BitmapSource top, BitmapSource low)
	{
		DrawingVisual dv = new DrawingVisual();
		using (DrawingContext dc = dv.RenderOpen())
		{
			dc.DrawImage(LoadPng(scene), new Rect(0.0, 0.0, 1920.0, 1080.0));
			dc.DrawImage(top, new Rect(0.0, 0.0, 1920.0, top.PixelHeight));
			dc.DrawImage(low, new Rect(0.0, 1080.0 - low.PixelHeight, 1920.0, low.PixelHeight));
		}
		return Render(dv, 1920, 1080);
	}

	// A part of a bar over the scene, twice as large.
	private static BitmapSource Zoom(string scene, BitmapSource bar, Int32Rect part, int y)
	{
		DrawingVisual dv = new DrawingVisual();
		using (DrawingContext dc = dv.RenderOpen())
		{
			dc.PushTransform(new ScaleTransform(2.0, 2.0));
			dc.DrawImage(new CroppedBitmap(LoadPng(scene), new Int32Rect(part.X, y, part.Width, part.Height)), new Rect(0.0, 0.0, part.Width, part.Height));
			dc.DrawImage(new CroppedBitmap(bar, part), new Rect(0.0, 0.0, part.Width, part.Height));
			dc.Pop();
		}
		return Render(dv, part.Width * 2, part.Height * 2);
	}
}

public partial class TaskbarWindow
{
	internal void QaFront(string name) => FrontApp.Content = name;

	// The name the menu bar shows, and how many apps this bar has.
	internal (string Front, int Apps) QaLive() => (FrontApp.Content as string ?? "", _visiblePinItems.Count + _visibleTasks.Count);

	// The dock with the mouse on one of its icons; how much that one and its neighbour grew.
	internal BitmapSource QaSwell(double width, int index, out double most, out double next)
	{
		FrameworkElement root = (FrameworkElement)base.Content;
		FindSwelling();
		most = next = 0.0;
		if (_swelling.Count > index + 1)
		{
			FrameworkElement slot = _swelling[index].Slot;
			_swellAt = slot.TranslatePoint(new Point(slot.ActualWidth * 0.5, 0.0), RootLayout).X;
			_swellOn = true;
			SetValue(SwellProperty, 1.0);
			Magnify();
			most = ((ScaleTransform)_swelling[index].Icon.RenderTransform).ScaleX;
			next = ((ScaleTransform)_swelling[index + 1].Icon.RenderTransform).ScaleX;
		}
		root.UpdateLayout();
		RenderTargetBitmap rtb = new RenderTargetBitmap((int)width, (int)HeightPx, 96.0, 96.0, PixelFormats.Pbgra32);
		rtb.Render(root);
		_swellOn = false;
		SetValue(SwellProperty, 0.0);
		Magnify();
		return rtb;
	}
}
