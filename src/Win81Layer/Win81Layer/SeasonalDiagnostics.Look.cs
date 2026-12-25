#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// --looktest <dir>: every surface of the current look on one picture of a desktop, plus the few rules the look must keep.
// Read-only and offscreen like the rest of this harness. WIN81LAYER_LOOK=classic draws the flat look instead.
internal static partial class SeasonalDiagnostics
{
	internal static void BeginLook(Application app, string[] args)
	{
		int at = Array.IndexOf(args, "--looktest");
		string outDir = args[at + 1];
		app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action)delegate
		{
			int code = 2;
			try
			{
				Directory.CreateDirectory(outDir);
				code = RunLook(outDir, args.Skip(at + 2).ToArray());
			}
			catch (Exception ex)
			{
				File.WriteAllText(Path.Combine(outDir, "look-error.txt"), ex.ToString());
			}
			finally
			{
				app.Shutdown(code);
			}
		});
	}

	// moreIcons: shell paths of further apps for the icon sheet.
	private static int RunLook(string outDir, string[] moreIcons)
	{
		AppSettings s = RestSettings(SettingsStore.Load());
		s.TaskbarSize = "Large";
		s.TaskbarAlignment = "Center";
		s.TaskbarCombine = "Always";
		s.ShowSearch = false;
		s.ShowTaskView = false;
		SettingsStore.DiagnosticsOverride = s;
		SeasonalTheme.DiagnosticsOwnsWallpaper = false;
		ShellTheme.ForceForTest(true);
		ShellTheme.SyncRest();
		TaskbarTheme.Invalidate();
		TaskbarContextMenu.InvalidateTheme();
		DarkRest.Sync();

		string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
		string[] exes = new[] { "explorer.exe", "System32\\notepad.exe", "System32\\mspaint.exe", "System32\\cmd.exe", "regedit.exe", "System32\\Taskmgr.exe", "System32\\mmc.exe", "System32\\SnippingTool.exe", "System32\\charmap.exe" }
			.Select(n => Path.Combine(win, n)).Where(File.Exists).ToArray();

		TaskbarWindow bar = new TaskbarWindow { Left = -4000.0, Top = -4000.0, Width = 1920.0, Height = TaskbarMetrics.BarHeight };
		bar.Show();
		BitmapSource strip = bar.QaLookStrip(1920.0, exes, out Rect start, out Rect tray);
		SavePng(strip, Path.Combine(outDir, "bar.png"));
		(Rect App, Rect Tray, bool Shown) islands = bar.QaIslands();

		bar.QaRenderClockCalendar(Path.Combine(outDir, "clock.png"), FlyoutSample);
		bar.QaRenderSoundFlyout(Path.Combine(outDir, "volume.png"), probes: false);
		bar.QaRenderNetworkFlyout(Path.Combine(outDir, "network.png"), QaNetState, QaLocalNet, "203.0.113.42", 376.0, 444.0);
		RenderContextMenu(Path.Combine(outDir, "menu.png"));
		ActionCenter.QaRenderMetro(Path.Combine(outDir, "actioncenter.png"), ActionCenterQaDevice.Laptop, currentTheme: true);

		System.Collections.Generic.List<AppEntry> apps = AppInventory.LoadFromStartMenuLinks();
		Win7StartMenu menu = new Win7StartMenu(() => apps, delegate { });
		BitmapSource startShot = menu.QaLook("main");
		SavePng(startShot, Path.Combine(outDir, "start.png"));
		SavePng(menu.QaLook("all"), Path.Combine(outDir, "start-all.png"));
		SavePng(menu.QaLook("search"), Path.Combine(outDir, "start-search.png"));

		new OsdWindow().QaRenderCard(Path.Combine(outDir, "osd.png"));
		PcSettingsWindow hub = new PcSettingsWindow(null!) { Left = -6000.0, Top = -6000.0, ShowActivated = false, ShowInTaskbar = false };
		foreach (string page in new[] { "home", "appearance", "taskbar", "sound" })
		{
			hub.QaRender(Path.Combine(outDir, "settings-" + page + ".png"), page, 1100.0, 760.0);
		}
		hub.Close();

		SavePng(Desktop(strip, startShot, LoadPng(Path.Combine(outDir, "clock.png")), start), Path.Combine(outDir, "desktop.png"));

		System.Collections.Generic.List<string> lines = new System.Collections.Generic.List<string>();
		void Rule(string name, bool ok, string detail) => lines.Add((ok ? "PASS " : "FAIL ") + name + "  " + detail);
		Rule("look", true, Look.Premium ? "premium" : "classic");
		// a window maximized over a 48 px bar is refitted to a 56 px one; fullscreen, fitting and ordinary windows are left alone
		int[] fit =
		{
			TaskbarWorkArea.QaFitHeight(-8, -8, 1928, 1040, 56), TaskbarWorkArea.QaFitHeight(0, 0, 1920, 1032, 56), TaskbarWorkArea.QaFitHeight(-8, -8, 1928, 1032, 48),
			TaskbarWorkArea.QaFitHeight(0, 0, 1920, 1080, 56), TaskbarWorkArea.QaFitHeight(-8, -8, 1928, 1088, 56), TaskbarWorkArea.QaFitHeight(-8, -8, 1928, 1032, 56), TaskbarWorkArea.QaFitHeight(200, 100, 1200, 900, 56)
		};
		Rule("maximized-windows-follow-the-bar", fit.SequenceEqual(new[] { 1040, 1024, 1048, 0, 0, 0, 0 }), string.Join(",", fit));
		Rule("test-bar-off-the-screens", bar.QaOffScreen(), "");
		(bool iconsOk, string icons) = LookIcons(Path.Combine(outDir, "icons.png"), moreIcons.Prepend(SettingsAppPath).Concat(exes.Take(4)));
		Rule("icons-keep-their-soft-edges", iconsOk, icons);
		if (Look.Premium)
		{
			(bool edgeOk, string edge) = LookEdge();
			Rule("rounded-edges-in-one-piece", edgeOk, edge);
			(bool barsOk, string bars) = ActionCenter.QaBars();
			Rule("bars-easy-to-hold", barsOk, bars);
			(bool grabOk, string grab) = LookGrab(bar);
			Rule("press-on-a-bar-drags-it", grabOk, grab);
			Rule("islands-shown-and-apart", islands.Shown && islands.App.Right + 4.0 <= islands.Tray.Left, $"app={islands.App} tray={islands.Tray}");
			Rule("islands-inside-the-bar", islands.App.Top >= 2.0 && islands.App.Bottom <= TaskbarMetrics.BarHeight - 2.0 && islands.Tray.Right <= 1920.0 - 4.0, $"bar={TaskbarMetrics.BarHeight}");
			Rule("apps-centred", Math.Abs((islands.App.Left + islands.App.Right) / 2.0 - 960.0) <= 2.0, $"centre={(islands.App.Left + islands.App.Right) / 2.0:0.#}");
			// every pixel of the bar takes the mouse: a click between the islands opens the bar's menu, it does not fall through
			(bool lightOk, string light) = bar.QaHighlights(Path.Combine(outDir, "bar-hover.png"));
			Rule("bar-highlights-round-and-inside", lightOk, light);
			Rule("bar-window-takes-the-mouse", bar.Background is SolidColorBrush { Color.A: > 0 }, $"background={bar.Background}");
			(bool keysOk, string keys) = menu.QaPremiumKeys();
			Rule("start-arrow-keys", keysOk, keys);
			(bool startOk, string startNote) = menu.QaPremiumBehavior();
			Rule("start-behaviour", startOk, startNote);
			Rule("text-contrast", Win7Palette.Contrast(DarkRestPalette.InkColor, DarkRestPalette.PopupColor) >= 7.0 && Win7Palette.Contrast(DarkRestPalette.InkOnAccentColor, DarkRestPalette.AccentFillColor) >= 4.5,
				$"text={Win7Palette.Contrast(DarkRestPalette.InkColor, DarkRestPalette.PopupColor):0.0} onAccent={Win7Palette.Contrast(DarkRestPalette.InkOnAccentColor, DarkRestPalette.AccentFillColor):0.00}");
		}
		File.WriteAllLines(Path.Combine(outDir, "look-checks.txt"), lines);
		return lines.Any(l => l.StartsWith("FAIL", StringComparison.Ordinal)) ? 1 : 0;
	}

	// A drawn wallpaper (no picture from this computer) with the surfaces where they open.
	private static BitmapSource Desktop(BitmapSource strip, BitmapSource start, BitmapSource clock, Rect startButton)
	{
		const int w = 1920;
		const int h = 1080;
		DrawingVisual dv = new DrawingVisual();
		using (DrawingContext dc = dv.RenderOpen())
		{
			LinearGradientBrush sky = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
			sky.GradientStops.Add(new GradientStop(Color.FromRgb(0x2A, 0x1E, 0x18), 0));
			sky.GradientStops.Add(new GradientStop(Color.FromRgb(0x5A, 0x3B, 0x2A), 0.45));
			sky.GradientStops.Add(new GradientStop(Color.FromRgb(0x14, 0x10, 0x10), 1));
			dc.DrawRectangle(sky, null, new Rect(0, 0, w, h));
			RadialGradientBrush sun = new RadialGradientBrush(Color.FromArgb(0xB0, 0xE8, 0xA8, 0x74), Color.FromArgb(0, 0xE8, 0xA8, 0x74));
			dc.DrawEllipse(sun, null, new Point(1250, 330), 620, 420);
			dc.DrawImage(strip, new Rect(0, h - strip.PixelHeight, w, strip.PixelHeight));
			double x = Look.Premium ? (w - start.PixelWidth) / 2.0 : startButton.Left;
			dc.DrawImage(start, new Rect(Math.Round(x), h - strip.PixelHeight - start.PixelHeight + (Look.Premium ? 6 : 0), start.PixelWidth, start.PixelHeight));
			dc.DrawImage(clock, new Rect(w - clock.PixelWidth - 6, h - strip.PixelHeight - clock.PixelHeight - 6, clock.PixelWidth, clock.PixelHeight));
		}
		return Render(dv, w, h);
	}
}
