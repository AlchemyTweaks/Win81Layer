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

	// The bar's settings one after the other: a see-through body, none at all, the time without its date, and back.
	private static (bool Ok, string Note) LookBarOptions(TaskbarWindow bar, string outDir)
	{
		AppSettings s = SettingsStore.DiagnosticsOverride!;
		(string body, bool date) = (s.TaskbarBody, s.ClockShowDate);
		TaskbarTheme.DiagnosticsWallpaperPath = Path.Combine(outDir, "scene.png");
		SavePng(Scene(window: false), TaskbarTheme.DiagnosticsWallpaperPath);
		(string Name, string Body, bool Date)[] looks = { ("solid", "Solid", true), ("clear", "Clear", true), ("none", "None", true), ("glass", "Glass", true), ("time", "Solid", false) };
		System.Collections.Generic.Dictionary<string, string> seen = new System.Collections.Generic.Dictionary<string, string>();
		DrawingVisual sheet = new DrawingVisual();
		using (DrawingContext dc = sheet.RenderOpen())
		{
			double y = 0.0;
			CroppedBitmap under = new CroppedBitmap(LoadPng(TaskbarTheme.DiagnosticsWallpaperPath), new Int32Rect(0, 1016, 1920, 64));
			for (int i = 0; i < looks.Length; i++)
			{
				dc.DrawImage(under, new Rect(0.0, 64.0 * i, 1920.0, 64.0));
			}
			foreach ((string name, string b, bool d) in looks)
			{
				s.TaskbarBody = b;
				s.ClockShowDate = d;
				BitmapSource shot = bar.QaRedraw(1920.0, out string state);
				seen[name] = state;
				dc.DrawImage(shot, new Rect(0.0, y + 4.0, shot.PixelWidth, shot.PixelHeight));
				y += 64.0;
			}
		}
		RenderTargetBitmap rtb = new RenderTargetBitmap(1920, 64 * looks.Length, 96.0, 96.0, PixelFormats.Pbgra32);
		rtb.Render(sheet);
		SavePng(rtb, Path.Combine(outDir, "bar-options.png"));
		(s.TaskbarBody, s.ClockShowDate) = (body, date);
		bar.QaRedraw(1920.0, out string back);
		TaskbarTheme.DiagnosticsWallpaperPath = null;
		int Width(string state) => int.Parse(state.Substring(state.IndexOf("tray=", StringComparison.Ordinal) + 5));
		bool ok = seen.Values.Distinct().Count() == looks.Length && back == seen["solid"] && seen["none"].Contains("rim=no shade=yes") && seen["clear"].Contains("rim=yes shade=no")
			&& seen["time"].Contains("date=no") && Width(seen["time"]) < Width(seen["solid"]) && bar.Background is SolidColorBrush { Color.A: > 0 };
		return (ok, string.Join(" | ", seen.Select(k => k.Key + ": " + k.Value)) + (back == seen["solid"] ? "" : " | back: " + back));
	}

	// A bright, busy desktop: a landscape, and a white window full of text over it.
	private static BitmapSource Scene(bool window)
	{
		if (Environment.GetEnvironmentVariable("WIN81LAYER_SCENE") is { Length: > 0 } own && File.Exists(own))   // (a desktop of one's own)
		{
			DrawingVisual v = new DrawingVisual();
			using (DrawingContext d = v.RenderOpen())
			{
				d.DrawImage(LoadPng(own), new Rect(0.0, 0.0, 1920.0, 1080.0));
			}
			return Render(v, 1920, 1080);
		}
		DrawingVisual dv = new DrawingVisual();
		using (DrawingContext dc = dv.RenderOpen())
		{
			dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x2E, 0x5E, 0x9E), Color.FromRgb(0xF2, 0xB4, 0x7C), 90.0), null, new Rect(0.0, 0.0, 1920.0, 1080.0));
			dc.DrawEllipse(new RadialGradientBrush(Color.FromRgb(0xFF, 0xF4, 0xD8), Color.FromArgb(0, 0xFF, 0xD0, 0x90)), null, new Point(1420.0, 620.0), 420.0, 420.0);
			Color[] hills = { Color.FromRgb(0x8A, 0x4A, 0x5E), Color.FromRgb(0x4E, 0x34, 0x5A), Color.FromRgb(0x1F, 0x5A, 0x4C) };
			for (int i = 0; i < hills.Length; i++)
			{
				for (int k = 0; k < 6; k++)
				{
					dc.DrawEllipse(new SolidColorBrush(hills[i]), null, new Point(k * 420.0 + i * 170.0 - 100.0, 1180.0 + i * 40.0), 330.0, 380.0 - i * 90.0);
				}
			}
			if (window)
			{
				dc.DrawRectangle(Brushes.White, null, new Rect(560.0, 80.0, 1200.0, 860.0));
				dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1A, 0x73, 0xE8)), null, new Rect(560.0, 80.0, 1200.0, 60.0));
				dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35)), null, new Rect(1480.0, 560.0, 220.0, 160.0));
				dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x2E, 0xA0, 0x4F)), null, new Rect(640.0, 640.0, 260.0, 180.0));
				for (int line = 0; line < 38; line++)
				{
					FormattedText t = new FormattedText("The quick brown fox jumps over the lazy dog, and the window behind the menu is full of small dark letters like these.",
						System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 14.0, Brushes.Black, 1.0);
					dc.DrawText(t, new Point(600.0 + line % 3 * 20.0, 160.0 + line * 20.0));
				}
			}
		}
		return Render(dv, 1920, 1080);
	}

	// Every panel as glass over that desktop, in both kinds, and what a panel's glass costs.
	private static (bool Ok, string Note) LookGlass(TaskbarWindow bar, Win7StartMenu menu, string outDir)
	{
		AppSettings s = SettingsStore.DiagnosticsOverride!;
		(string body, string panels) = (s.TaskbarBody, s.PanelGlass);
		BitmapSource scene = Scene(window: true);
		byte[] all = new byte[1920 * 1080 * 4];
		scene.CopyPixels(all, 1920 * 4, 0);
		// where each picture is put below: Start in the middle, the flyouts at the right end, the rest over the text
		(int X, int Y) Place(int w, int h) => w > 500 ? ((1920 - w) / 2, 1014 - h) : w == 376 ? (1920 - 376 - 6, 1014 - h) : (700, 200);
		GlassBack.QaScreen = r =>
		{
			(int x, int y) = Place(r.Width, r.Height);
			int w = Math.Min(r.Width, 1920 - x), h = Math.Min(r.Height, 1080 - y);
			byte[] part = new byte[w * h * 4];
			for (int i = 0; i < h; i++)
			{
				Buffer.BlockCopy(all, ((y + i) * 1920 + x) * 4, part, i * w * 4, w * 4);
			}
			return BitmapSource.Create(w, h, 96.0, 96.0, PixelFormats.Bgr32, null, part, w * 4);
		};
		TaskbarTheme.DiagnosticsWallpaperPath = Path.Combine(outDir, "scene.png");
		System.Collections.Generic.List<string> bad = new System.Collections.Generic.List<string>();
		System.Collections.Generic.List<double> cost = new System.Collections.Generic.List<double>();
		try
		{
			foreach ((string kind, string mac) in new[] { (GlassBack.GlassId, ""), (GlassBack.ClearId, ""), (GlassBack.GlassId, "mac-"), (GlassBack.ClearId, "mac-") })
			{
				ShellStyle.ForTest = mac.Length > 0 ? StyleKind.Mac : null;
				s.TaskbarBody = s.PanelGlass = kind;
				GlassBack.Reload();
				bar.QaDropGlass();
				string tag = mac + kind.ToLowerInvariant() + "-";
				BitmapSource strip = bar.QaRedraw(1920.0, out _);
				menu.QaTakeGlass();
				BitmapSource start = menu.QaLook("main");
				for (int i = 0; i < 9; i++)
				{
					GlassBack.Behind(new System.Drawing.Rectangle(0, 0, 586, 554), DarkRestPalette.Popup);
					cost.Add(GlassBack.LastWorkMs);
				}
				bar.QaRenderClockCalendar(Path.Combine(outDir, tag + "clock.png"), FlyoutSample);
				bar.QaRenderSoundFlyout(Path.Combine(outDir, tag + "volume.png"), probes: false);
				bar.QaRenderNetworkFlyout(Path.Combine(outDir, tag + "network.png"), QaNetState, QaLocalNet, "203.0.113.42", 376.0, 444.0);
				RenderContextMenu(Path.Combine(outDir, tag + "menu.png"));
				SavePng(start, Path.Combine(outDir, tag + "start.png"));
				DrawingVisual dv = new DrawingVisual();
				using (DrawingContext dc = dv.RenderOpen())
				{
					dc.DrawImage(scene, new Rect(0.0, 0.0, 1920.0, 1080.0));
					dc.DrawImage(strip, new Rect(0.0, 1080.0 - strip.PixelHeight, 1920.0, strip.PixelHeight));
					dc.DrawImage(start, new Rect(Math.Round((1920.0 - start.PixelWidth) / 2.0), 1080.0 - strip.PixelHeight - start.PixelHeight + 6.0, start.PixelWidth, start.PixelHeight));
					BitmapSource clock = LoadPng(Path.Combine(outDir, tag + "clock.png"));
					dc.DrawImage(clock, new Rect(1920.0 - clock.PixelWidth - 6.0, 1080.0 - strip.PixelHeight - clock.PixelHeight - 10.0, clock.PixelWidth, clock.PixelHeight));
				}
				SavePng(Render(dv, 1920, 1080), Path.Combine(outDir, tag + "desktop.png"));
				bad.AddRange(bar.QaWithoutGlass().Select(n => tag + n));
			}
		}
		finally
		{
			ShellStyle.ForTest = null;
			(s.TaskbarBody, s.PanelGlass) = (body, panels);
			GlassBack.QaScreen = null;
			GlassBack.Reload();
			TaskbarTheme.DiagnosticsWallpaperPath = null;
			bar.QaRedraw(1920.0, out _);
			bar.QaDropGlass();
			menu.QaTakeGlass();
		}
		cost.Sort();
		return (bad.Count == 0 && cost[cost.Count / 2] < 6.0, (bad.Count == 0 ? "all" : "plain: " + string.Join(", ", bad)) + $"; a Start-sized panel's glass takes {cost[cost.Count / 2]:0.0} ms without the copy of the screen");
	}

	private static BitmapSource SymbolSheet()
	{
		int[] sizes = { 16, 20, 24, 32 };
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			dc.DrawRectangle(new SolidColorBrush(DarkRestPalette.PopupColor), null, new Rect(0.0, 0.0, 800.0, 280.0));
			double y = 8.0;
			foreach ((int px, bool mac) in sizes.Select(z => (z, false)).Concat(sizes.Select(z => (z, true))))
			{
				double x = 8.0;
				foreach (ImageSource image in TraySymbols.QaSheet(px, mac))
				{
					dc.DrawImage(image, new Rect(x, y, px, px));
					x += 34.0;
				}
				y += px + 10.0;
			}
		}
		RenderTargetBitmap rtb = new RenderTargetBitmap(800, 280, 96.0, 96.0, PixelFormats.Pbgra32);
		rtb.Render(v);
		return rtb;
	}

	// The surfaces that show a tone best, in the colours of WIN81LAYER_COLORS (read once, so one run for each).
	private static void LookTones(AppSettings s, string outDir)
	{
		string P(string name) => Path.Combine(outDir, name + ".png");
		string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
		TaskbarWindow bar = new TaskbarWindow { Left = -4000.0, Top = -4000.0, Width = 1920.0, Height = TaskbarMetrics.BarHeight };
		bar.Show();
		SavePng(bar.QaLookStrip(1920.0, new[] { "explorer.exe", "System32\\notepad.exe", "System32\\cmd.exe", "regedit.exe" }.Select(n => Path.Combine(win, n)).ToArray(), out _, out _), P("bar"));
		bar.QaRenderClockCalendar(P("clock"), FlyoutSample);
		bar.QaRenderSoundFlyout(P("volume"), probes: false);
		RenderContextMenu(P("menu"));
		ActionCenter.QaMac = true;
		ActionCenter.QaRenderMetro(P("actioncenter"), ActionCenterQaDevice.Laptop, currentTheme: true);
		SavePng(new Win7StartMenu(() => AppInventory.LoadFromStartMenuLinks(), delegate { }).QaLook("main"), P("start"));
		s.ColorTheme = Environment.GetEnvironmentVariable(ColorThemes.TestVariable) ?? "";
		s.ColorOwn = "20,120,85,140";
		s.LookBefore = LookPresets.Keep(s);
		PcSettingsWindow hub = new PcSettingsWindow(null!) { Left = -6000.0, Top = -6000.0, ShowActivated = false, ShowInTaskbar = false };
		hub.QaRender(P("settings"), "appearance/colors", 1100.0, 760.0);
		hub.Close();
	}

	// moreIcons: shell paths of further apps for the icon sheet.
	private static int RunLook(string outDir, string[] moreIcons)
	{
		if (moreIcons.Contains("daylight"))
		{
			return RunDaylight(outDir);
		}
		if (moreIcons.Contains("one"))
		{
			return RunOne(outDir);
		}
		if (moreIcons.Contains("straight"))
		{
			return RunStraight(outDir);
		}
		AppSettings s = RestSettings(SettingsStore.Load());
		s.TaskbarSize = "Large";
		s.TaskbarAlignment = "Center";
		s.TaskbarCombine = "Always";
		s.ShowSearch = false;
		s.ShowTaskView = false;
		// the plain bodies first; LookGlass draws the glass ones
		s.TaskbarBody = GlassBack.SolidId;
		s.PanelGlass = GlassBack.SolidId;
		SettingsStore.DiagnosticsOverride = s;
		SeasonalTheme.DiagnosticsOwnsWallpaper = false;
		ShellTheme.ForceForTest(true);
		ShellTheme.SyncRest();
		TaskbarTheme.Invalidate();
		TaskbarContextMenu.InvalidateTheme();
		DarkRest.Sync();
		if (Environment.GetEnvironmentVariable("WIN81LAYER_SNAP_FOCUS") == "menu")
		{
			(bool quickOk, string quick) = MenuAim.Qa();   // alone, off the screens
			File.WriteAllText(Path.Combine(outDir, "look-checks.txt"), (quickOk ? "PASS " : "FAIL ") + "menu-aim  " + quick);
			return quickOk ? 0 : 1;
		}
		if (Environment.GetEnvironmentVariable("WIN81LAYER_SNAP_FOCUS") == "tones")
		{
			LookTones(s, outDir);
			return 0;
		}
		if (Environment.GetEnvironmentVariable("WIN81LAYER_SNAP_FOCUS") != null)
		{
			// takes the focus for a few seconds, so on its own and only when asked for
			(bool chooserOk, string chooser) = SnapDiagnostics.Chooser();
			(bool aimOk, string aim) = MenuAim.QaReal();
			File.WriteAllText(Path.Combine(outDir, "look-checks.txt"), (chooserOk ? "PASS " : "FAIL ") + "snap-chooser  " + chooser + Environment.NewLine + (aimOk ? "PASS " : "FAIL ") + "menu-aim-real  " + aim);
			return chooserOk && aimOk ? 0 : 1;
		}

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
		(bool learnOk, string learn) = LookHabits(hub, menu, apps, outDir);
		string before = bar.QaWhere();
		(bool chooseOk, string choose) = bar.QaTrayChoice(1920.0, Path.Combine(outDir, "tray-choice.png"));
		choose += " | bar before " + before + ", after " + bar.QaWhere();
		// the same made-up apps in the arrow's right-click list and in PC settings
		s.TrayForceShown = new System.Collections.Generic.List<string> { "notepad", "charmap" };
		hub.QaRender(Path.Combine(outDir, "settings-tray.png"), "taskbar/icons", 1100.0, 760.0);
		hub.QaRender(Path.Combine(outDir, "settings-taskbar-long.png"), "taskbar", 1100.0, 1500.0);
		System.Windows.Controls.ContextMenu trayMenu = bar.QaTrayMenu();
		TaskbarContextMenu.PrepareForInstantOpen(trayMenu);
		RenderTargetBitmap trayShot = new RenderTargetBitmap(Math.Max(1, (int)trayMenu.ActualWidth), Math.Max(1, (int)trayMenu.ActualHeight), 96.0, 96.0, PixelFormats.Pbgra32);
		trayShot.Render(trayMenu);
		SavePng(trayShot, Path.Combine(outDir, "tray-menu.png"));
		s.TrayForceShown = new System.Collections.Generic.List<string>();
		bar.QaTrayIcons();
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
		Rule("test-bar-off-the-screens", bar.QaOffScreen(), bar.QaWhere());
		(bool iconsOk, string icons) = LookIcons(Path.Combine(outDir, "icons.png"), moreIcons.Prepend(SettingsAppPath).Concat(exes.Take(4)));
		Rule("icons-keep-their-soft-edges", iconsOk, icons);
		foreach (int px in Look.Premium ? new[] { 16, 20, 24, 32, 48 } : Array.Empty<int>())
		{
			(bool symbolsOk, string symbols) = TraySymbols.Qa(px);
			Rule("tray-symbols-" + px, symbolsOk, symbols);
		}
		SavePng(SymbolSheet(), Path.Combine(outDir, "symbols.png"));
		Rule("tray-icons-as-chosen", chooseOk, choose);
		(bool habitsOk, string habits) = Habits.Qa();
		Rule("habits-learned", habitsOk, habits);
		(bool adviceOk, string advice) = SnapDiagnostics.Advice();
		Rule("habits-arrange", adviceOk, advice);
		(bool meantOk, string meant) = SnapDiagnostics.Search();
		Rule("habits-search", meantOk, meant);
		Rule("habits-in-start", learnOk, learn);
		(bool placesOk, string places) = SnapDiagnostics.Places();
		Rule("snap-places", placesOk, places);
		(bool nativeSnapOk, string nativeSnap) = SnapDiagnostics.Native();
		Rule("snap-native-bar", nativeSnapOk, nativeSnap);
		(bool snapOk, string snap) = SnapDiagnostics.Windows();
		Rule("snap-windows", snapOk, snap);
		SnapDiagnostics.Pictures(outDir);
		(bool aimedOk, string aimed) = MenuAim.Qa();
		Rule("menu-aim", aimedOk, aimed);
		if (Environment.GetEnvironmentVariable("WIN81LAYER_HABITS_TRY") is { Length: > 0 } tryDir && Directory.Exists(tryDir))
		{
			SnapDiagnostics.Try(tryDir, Path.Combine(outDir, "habits-try.txt"));
		}
		Rule("tray-habits", TaskbarWindow.TrayQuiet(new AppSettings()) == Look.Premium && !TaskbarWindow.TrayQuiet(new AppSettings { TrayAppIcons = "All" }) && TaskbarWindow.TrayQuiet(new AppSettings { TrayAppIcons = "Hidden" })
			&& TraySymbols.Style("") == (!Look.Premium ? TraySymbols.Win81Id : ShellStyle.Mac ? TraySymbols.MacId : TraySymbols.LineId) && TaskbarWindow.BarBody("nonsense") == GlassBack.GlassId && GlassBack.KindOf("nonsense") == (Look.Premium ? GlassBack.GlassId : GlassBack.SolidId), "");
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
			(bool optionsOk, string options) = LookBarOptions(bar, outDir);
			Rule("bar-options", optionsOk, options);
			(bool glassOk, string glass) = GlassBack.Qa();
			Rule("glass-keeps-text-readable", glassOk, glass);
			(bool shadeOk, string shade) = PanelShadow.QaCheck();
			Rule("shadow-stays-behind-its-panel", shadeOk, shade);
			(bool realOk, string real) = GlassBack.QaReal();
			Rule("glass-from-the-real-screen", realOk, real);
			(bool seenOk, string seenNote) = LookGlass(bar, menu, outDir);
			Rule("glass-on-every-panel", seenOk, seenNote);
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

	// Start and the settings page with the habits of a made-up user.
	private static (bool Ok, string Note) LookHabits(PcSettingsWindow hub, Win7StartMenu menu, System.Collections.Generic.List<AppEntry> apps, string outDir)
	{
		HabitAdvice.Facts f = SnapDiagnostics.Sample();
		AppEntry[] real = apps.Where(a => !Win7StartMenu.IsExcludedFromRecent(a.Name)).Skip(14).Take(8).ToArray();
		Habits.Shelf shelf = SnapDiagnostics.Sample().Shelf;
		string[] keys = f.Book.Apps.Keys.ToArray();
		for (int i = 0; i < Math.Min(keys.Length, real.Length); i++)
		{
			shelf.ByKey[keys[i]] = real[i];
			shelf.KeyOf[real[i].LaunchPath] = keys[i];
		}
		Habits.Book kept = Habits.Ask(b => b);
		Habits.Use(f.Book);
		Habits.QaOn = true;
		HabitAdvice.QaFacts = f;
		try
		{
			hub.QaRender(Path.Combine(outDir, "settings-habits.png"), "habits", 1100.0, 1000.0);
			Habits.QaPrograms(shelf);
			SavePng(menu.QaLook("habits"), Path.Combine(outDir, "start-habits.png"));
			return menu.QaHabitRows();
		}
		finally
		{
			Habits.QaOn = null;
			HabitAdvice.QaFacts = null;
			Habits.Use(kept);
			Habits.QaPrograms(new Habits.Shelf());
		}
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
