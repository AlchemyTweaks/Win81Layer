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
				code = args.Contains("genie") ? RunGenie(outDir, args[Array.IndexOf(args, "genie") + 1]) : args.Contains("explorer") ? RunChosen(outDir, args[Array.IndexOf(args, "explorer") + 1]) : RunMac(outDir);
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
		Check("profile-on", mac.MenuBar && mac.TaskbarMagnify && mac.DesktopWidgets && mac.AlchemyCursors == PointerSets.ForMac() && mac.TaskbarAlignment == "Center" && mac.TaskbarPosition == "Bottom" && mac.TaskbarEnabled && mac.Win7StartMenuEnabled && mac.StartLogo.Length > 0,
			$"logo {mac.StartLogo}");
		Check("profile-exact-return", ShellProfileManager.OwnedEqualForTest(ShellProfileOwnedSettings.Capture(mine.ApplyTo(mac)), mine) && !ShellProfileManager.OwnedEqualForTest(ShellProfileOwnedSettings.Capture(mac), mine));
		Check("profile-others-off", new[] { ShellProfileIds.Windows81, ShellProfileIds.Windows7, ShellProfileIds.Native }.All(id =>
		{
			AppSettings a = ShellProfileManager.BuildDefaultsForTest(id, mac).ApplyTo(mac);
			return !a.MenuBar && !a.TaskbarMagnify && a.StartLogo.Length == 0 && a.AlchemyCursors.Length == 0;
		}));
		Check("profile-no-wallpaper", !typeof(ShellProfileOwnedSettings).GetProperties().Any(p => p.Name.Contains("allpaper"))
			&& ShellProfileManager.Profiles.All(p => p.Id == ShellProfileIds.Custom || SameWallpaperSettings(ShellProfileManager.BuildDefaultsForTest(p.Id, real).ApplyTo(real), real)));
		Check("profile-listed", ShellProfileManager.Profiles.Count(p => p.Id == ShellProfileIds.MacOS) == 1 && ShellProfileManager.Profiles.All(p => ShellProfileManager.IsApplyTarget(p.Id)) && ShellProfileManager.IsApplyTarget(ShellProfileIds.Custom) && !ShellProfileManager.IsApplyTarget("other"));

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
		// a window under the menu bar: one half of the screen, a small one, one that is too tall to move, one below it already,
		// one that fills the screen, one pushed out above
		Check("clear-of-menu-bar", TaskbarWorkArea.QaBelow(-7, 0, 967, 1031) == System.Drawing.Rectangle.FromLTRB(-7, 28, 967, 1031) && TaskbarWorkArea.QaBelow(100, 5, 700, 400) == System.Drawing.Rectangle.FromLTRB(100, 28, 700, 423)
			&& TaskbarWorkArea.QaBelow(100, 0, 700, 1010) == System.Drawing.Rectangle.FromLTRB(100, 28, 700, 1024) && TaskbarWorkArea.QaBelow(100, 28, 700, 400).IsEmpty && TaskbarWorkArea.QaBelow(0, 0, 1920, 1080).IsEmpty && TaskbarWorkArea.QaBelow(100, -40, 700, 400).IsEmpty);
		// grown icons stay in their own place: a small one by the most that is allowed, a large one to the edge of it, one with a name beside it a little
		Check("swell-size", TaskbarWindow.SwellFor(20.0, 48.0, 0.55) == 1.55 && Math.Abs(TaskbarWindow.SwellFor(36.0, 48.0, 0.55) * 36.0 - 46.0) < 0.01 && TaskbarWindow.SwellFor(50.0, 48.0, 0.55) == 1.0
			&& TaskbarWindow.SwellFor(32.0, 160.0, 0.55) == 1.2 && TaskbarWindow.SwellFor(0.0, 0.0, 0.55) == 1.0);
		// what fills a screen: a video there (also with a hint or a see-through layer over it), not a maximized window, a window
		// of the next screen reaching over, one the video lies under, or a panel of the launcher
		System.Drawing.Rectangle on = new System.Drawing.Rectangle(1920, 0, 1920, 1080), film = on, maxed = System.Drawing.Rectangle.FromLTRB(1912, 20, 3848, 1032), next = System.Drawing.Rectangle.FromLTRB(-8, 20, 1928, 1032);
		TaskbarWindow.Seen W(System.Drawing.Rectangle r, bool plain = false, bool passes = false) => new TaskbarWindow.Seen(r, plain, passes);
		bool Fills(params TaskbarWindow.Seen[] all) => TaskbarWindow.Filled(all, on);
		Check("fills-screen", Fills(W(film)) && Fills(W(new System.Drawing.Rectangle(2000, 500, 300, 40), plain: true), W(next), W(on, passes: true), W(film)) && !Fills(W(maxed)) && !Fills(W(maxed), W(film)) && !Fills(W(next))
			&& !Fills(W(on, plain: true), W(film)) && !Fills() && !Fills(W(new System.Drawing.Rectangle(2000, 100, 1200, 800)), W(film)));
		// a maximized window gets the whole screen by its own frame; one that has it, a half and an ordinary one are left alone
		System.Drawing.Rectangle freeArea = System.Drawing.Rectangle.FromLTRB(1920, 28, 3840, 1024);
		System.Drawing.Rectangle Out(System.Drawing.Rectangle r) => System.Drawing.Rectangle.Inflate(r, 8, 8);
		Check("whole-screen", ScreenRoom.Fit(Out(freeArea), freeArea, on) == Out(on) && ScreenRoom.Fit(freeArea, freeArea, on) == on && ScreenRoom.Fit(Out(on), freeArea, on) == null
			&& ScreenRoom.Fit(System.Drawing.Rectangle.FromLTRB(1913, 28, 2887, 1031), freeArea, on) == null && ScreenRoom.Fit(new System.Drawing.Rectangle(2100, 100, 900, 700), freeArea, on) == null);
		// the menu bar that is called takes its strip from that window, and gives it back
		System.Drawing.Rectangle below = System.Drawing.Rectangle.FromLTRB(1920, 28, 3840, 1080);
		Check("under-the-bar", ScreenRoom.Fit(Out(on), on, below) == Out(below) && ScreenRoom.Fit(Out(below), on, on) == Out(on) && ScreenRoom.Fit(Out(below), freeArea, below) == null && ScreenRoom.Fit(Out(freeArea), freeArea, below) == Out(below));
		Check("half-screen", ScreenRoom.IsTall(System.Drawing.Rectangle.FromLTRB(1913, 28, 2887, 1031), on) && ScreenRoom.IsTall(System.Drawing.Rectangle.FromLTRB(1913, 0, 2887, 1087), on) && !ScreenRoom.IsTall(new System.Drawing.Rectangle(2100, 60, 1200, 860), on)
			&& TaskbarWorkArea.QaBelow(-7, 0, 967, 1087) == System.Drawing.Rectangle.FromLTRB(-7, 28, 967, 1031));
		// a dock at the side that steps aside never lands on the screen next to it
		System.Drawing.Rectangle first = new System.Drawing.Rectangle(0, 0, 1920, 1080);
		Check("aside", TaskbarWindow.Aside(new System.Drawing.Rectangle(1858, 0, 64, 1080), on, new[] { first, on }) == new System.Drawing.Rectangle(1920, 1088, 64, 1080)
			&& TaskbarWindow.Aside(new System.Drawing.Rectangle(-62, 0, 64, 1080), first, new[] { first, on }) == new System.Drawing.Rectangle(-62, 0, 64, 1080)
			&& TaskbarWindow.Aside(new System.Drawing.Rectangle(1920, 1078, 1920, 66), on, new[] { first, on }) == new System.Drawing.Rectangle(1920, 1078, 1920, 66));
		AppSettings two = new AppSettings { MenuBar = true, TaskbarEnabled = true };
		Check("makes-room", TaskbarWindow.MakesRoom(BarRole.Menu, two) && TaskbarWindow.MakesRoom(BarRole.Dock, two) && !TaskbarWindow.MakesRoom(BarRole.Whole, two) && !TaskbarWindow.MakesRoom(BarRole.Dock, new AppSettings { TaskbarEnabled = true })
			&& !TaskbarWindow.MakesRoom(BarRole.Menu, new AppSettings { MenuBar = true, TaskbarEnabled = true, BarsMakeRoom = false }));
		// a menu bar that stays: it never hides for a maximized window, the dock still does, and the window ends under it
		AppSettings stays = new AppSettings { MenuBar = true, TaskbarEnabled = true, MenuBarStays = true };
		Check("menu-bar-stays", !TaskbarWindow.MakesRoom(BarRole.Menu, stays) && TaskbarWindow.MakesRoom(BarRole.Dock, stays) && ScreenRoom.On(stays) && !new AppSettings().MenuBarStays
			&& ScreenRoom.Fit(Out(freeArea), freeArea, below) == Out(below) && !Fills(W(Out(below))));
		// a dock that hides by itself or floats keeps no strip of the screen; the menu bar does, and so does a dock at the side
		AppSettings hides = new AppSettings { MenuBar = true, TaskbarEnabled = true, TaskbarAutoHide = true }, floats = new AppSettings { MenuBar = true, TaskbarEnabled = true, DockFloats = true }, side = new AppSettings { MenuBar = true, TaskbarEnabled = true, DockFloats = true, TaskbarPosition = "Left" };
		Check("no-strip", !TaskbarWindow.KeepsStrip(BarRole.Dock, hides) && TaskbarWindow.KeepsStrip(BarRole.Menu, hides) && !TaskbarWindow.KeepsStrip(BarRole.Dock, floats) && TaskbarWindow.KeepsStrip(BarRole.Menu, floats) && !TaskbarWindow.MakesRoom(BarRole.Dock, floats)
			&& TaskbarWindow.KeepsStrip(BarRole.Dock, side) && TaskbarWindow.KeepsStrip(BarRole.Dock, two) && HotCorners.EdgesFor(new[] { on }, on, "Top").Length == 5);
		// a window maximized down to that free edge is still a maximized one and not a film
		System.Drawing.Rectangle toEdge = System.Drawing.Rectangle.FromLTRB(1912, 20, 3848, 1088);
		Check("no-strip-maximized", !Fills(W(toEdge, plain: true)) && Fills(W(film)));
		// the edges the mouse is noticed at: the very top and bottom of both screens, also pushed past them, and nowhere else
		int[] edges = HotCorners.EdgesFor(new[] { new System.Drawing.Rectangle(0, 0, 1920, 1080), on }, new System.Drawing.Rectangle(0, 0, 3840, 1080), "Bottom");
		bool Edge(int x, int y) => HotCorners.ZoneMask(x, y, edges) != 0;
		Check("edges", Edge(500, 0) && Edge(2500, 1) && Edge(500, -9) && Edge(3000, 1079) && Edge(-4, 1090) && !Edge(500, 2) && !Edge(2500, 1077) && !Edge(1919, 500)
			&& TaskbarWindow.RestFor(BarRole.Menu, 40, false) > TaskbarWindow.RestFor(BarRole.Menu, 900, false) && TaskbarWindow.RestFor(BarRole.Menu, 900, true) == long.MaxValue && TaskbarWindow.RestFor(BarRole.Dock, 900, false) == 0L
			&& TaskbarWindow.RestFor(BarRole.Menu, 900, false) <= 20L && TaskbarWindow.RestFor(BarRole.Menu, 60, false) <= 20L && TaskbarWindow.RestFor(BarRole.Menu, 40, false) <= 200L);
		// every point of all four edges calls exactly the bar that waits there, also from a mouse pushed past the screen
		System.Drawing.Rectangle[] both = new[] { new System.Drawing.Rectangle(0, 0, 1920, 1080), on };
		int deaf = 0, wrong = 0;
		for (int x = 0; x < 3840; x++)
		{
			foreach (int y in new[] { -40, -1, 0, 1, 1078, 1079, 1080, 1130 })
			{
				System.Drawing.Point there = HotCorners.OnScreen(new System.Drawing.Point(x, y), both);
				deaf += (HotCorners.ZoneMask(x, y, edges) & 64) != 0 ? 0 : 1;
				int calls = 0;
				foreach (System.Drawing.Rectangle its in both)
				{
					calls += TaskbarWindow.IsAt(there, its, "Top", 2, out _) ? (its.Left == x / 1920 * 1920 && y < 2 ? 1 : 9) : 0;
					calls += TaskbarWindow.IsAt(there, its, "Bottom", 2, out _) ? (its.Left == x / 1920 * 1920 && y > 2 ? 1 : 9) : 0;
				}
				wrong += calls == 1 ? 0 : 1;
			}
		}
		Check("every-point", deaf == 0 && wrong == 0, $"unheard {deaf}, wrong bar {wrong} of {3840 * 8}");
		Check("pointer-size", PointerSize.ForScreen(1080, 1.0) == PointerSize.Medium && PointerSize.ForScreen(1440, 1.0) == PointerSize.Large && PointerSize.ForScreen(2160, 1.0) == PointerSize.ExtraLarge && PointerSize.ForScreen(2160, 2.0) == PointerSize.Medium
			&& PointerSize.ForScreen(2160, 1.5) == PointerSize.Large && PointerSize.Now(new AppSettings { PointerSize = "Small" }) == PointerSize.Small && PointerSize.Ids.Skip(1).Contains(PointerSize.Now(new AppSettings { PointerSize = "odd" })));
		PointerTarget drawn = new PointerTarget(PointerKind.Alchemy, AlchemyPalettes.Mac, AlchemyPalettes.Mac), ownSet = new PointerTarget(PointerKind.Alchemy, "set-x", "set-x");
		Check("pointer-base", PointerSize.BaseFor(drawn, PointerSize.Medium) == 32 && PointerSize.BaseFor(drawn, PointerSize.Large) == 48 && PointerSize.BaseFor(ownSet, PointerSize.Large) == 32 && PointerSize.BaseFor(ownSet, PointerSize.ExtraLarge) == 48
			&& PointerSize.BaseFor(PointerTarget.Windows, PointerSize.ExtraLarge) == 32 && PointerSize.Change(32, 0, 48) == 48 && PointerSize.Change(48, 48, 32) == 32 && PointerSize.Change(64, 0, 32) == 0 && PointerSize.Change(32, 0, 32) == 0 && PointerSize.Change(48, 48, 64) == 64);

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
		PointerSetChecks(outDir, real, Check);
		IconSetChecks(outDir, real, Check);
		SoundChecks(outDir, Check);
		ProgramIconChecks(outDir, real, Check);
		StyleChecks(outDir, real, Check);
		TraySigns(outDir, mac);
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
			Motion.CalmOverride = false;   // (Dark rest moves less: here it is seen how things move in every look)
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
			BitmapSource big = dock.QaSwell(1920.0, 3, out double most, out double beside2, out string hits, out string label);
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
				Check("dock-swell", most is > 1.2 and < 1.56 && beside2 == 1.0, $"{most:0.00}, next {beside2:0.00}");
				Check("dock-click-own", hits.Length == 0, hits);
				Check("dock-name", label.Length == 0, label);
				string hop = dock.QaHop(2);
				Check("dock-hop", hop.Length == 0, hop);
				SettingsStore.DiagnosticsOverride = s;
				MacTouches(outDir, scene, Check);
			}
			menu.Close();
			dock.Close();
			if (look == "rest")
			{
				// the search button on the dock, as a sign and as a field, and then not on the menu bar
				foreach (string shape in new[] { "Sign", "Field" })
				{
					(s.ShowSearch, s.SearchPlace, s.SearchShape) = (true, "Dock", shape);
					SettingsStore.DiagnosticsOverride = s;
					TaskbarWindow with = new TaskbarWindow(BarRole.Dock) { Left = -4000.0, Top = -4000.0, Width = 1920.0, Height = 70.0 }, over = new TaskbarWindow(BarRole.Menu) { Left = -4000.0, Top = -4000.0, Width = 1920.0, Height = 28.0 };
					with.Show();
					over.Show();
					with.QaLookStrip(1920.0, exes, out _, out _);
					over.QaLookStrip(1920.0, exes, out _, out _);
					BitmapSource found = with.QaRedraw(1920.0, out _);
					(Rect around, _, _) = with.QaIslands();
					Rect sign = with.QaSearch();
					SavePng(Zoom(scene, found, new Int32Rect(560, 0, 800, found.PixelHeight), 1080 - found.PixelHeight), Path.Combine(outDir, "dock-search-" + shape.ToLowerInvariant() + ".png"));
					Check("dock-search-" + shape.ToLowerInvariant(), sign.Width == (shape == "Field" ? 132.0 : 48.0) && Math.Abs(around.Left + around.Right - 1920.0) < 1.0 && over.QaSearch().Width == 0.0, $"{sign.Left:0}..{sign.Right:0} in {around.Left:0}..{around.Right:0}");
					string even = with.QaEven(around);
					Check("dock-even-" + shape.ToLowerInvariant(), even.Length == 0, even);
					if (shape == "Sign")
					{
						BitmapSource[] states = with.QaSignStates(1920.0);
						for (int k = 0; k < states.Length; k++)
						{
							SavePng(Zoom(scene, states[k], new Int32Rect(740, 0, 320, found.PixelHeight), 1080 - found.PixelHeight), Path.Combine(outDir, "dock-state-" + k + ".png"));
						}
					}
					with.Close();
					over.Close();
				}
				(s.ShowSearch, s.SearchPlace, s.SearchShape) = (false, "Menu", "Sign");
				SettingsStore.DiagnosticsOverride = s;
				// the usual single bar with growing icons: they must stay inside its window
				s.MenuBar = false;
				TaskbarWindow whole = new TaskbarWindow { Left = -4000.0, Top = -4000.0, Width = 1920.0, Height = TaskbarMetrics.BarHeight };
				whole.Show();
				whole.QaLookStrip(1920.0, exes, out _, out _);
				BitmapSource one = whole.QaSwell(1920.0, 3, out double grown, out _, out string astray, out _);
				SavePng(Zoom(scene, one, new Int32Rect(640, 0, 640, one.PixelHeight), 1080 - one.PixelHeight), Path.Combine(outDir, "whole-mouse.png"));
				Check("whole-swell", astray.Length == 0 && grown is > 1.2 and < 1.35 && Enumerable.Range(700, 520).All(x => Alpha(one, x, 0) <= 1), $"{grown:0.00}");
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

	private static bool SameWallpaperSettings(AppSettings a, AppSettings b)
	{
		return a.SeasonalWallpaper == b.SeasonalWallpaper && a.RestWallpaper == b.RestWallpaper && a.Win81Wallpaper == b.Win81Wallpaper && a.SeasonalActive == b.SeasonalActive;
	}

	// A set of icons of the user's own: what it has is used, what it lacks stays original, and nothing of the shell is touched.
	private static void IconSetChecks(string outDir, AppSettings real, Action<string, bool, string> check)
	{
		string mods = Path.Combine(outDir, "iconmods"), folder = Path.Combine(mods, "icons", "Mac sample"), before = Mods.TestFolder;
		Directory.CreateDirectory(folder);
		Directory.CreateDirectory(Path.Combine(mods, "icons", "Empty"));
		byte[] Png(int px, Color c)
		{
			DrawingVisual v = new DrawingVisual();
			using (DrawingContext dc = v.RenderOpen())
			{
				dc.DrawEllipse(WidgetTone.B(c), null, new Point(px / 2.0, px / 2.0), px * 0.45, px * 0.45);
			}
			RenderTargetBitmap r = new RenderTargetBitmap(px, px, 96.0, 96.0, PixelFormats.Pbgra32);
			r.Render(v);
			PngBitmapEncoder e = new PngBitmapEncoder();
			e.Frames.Add(BitmapFrame.Create(r));
			using MemoryStream o = new MemoryStream();
			e.Save(o);
			return o.ToArray();
		}
		AppSettings? kept = SettingsStore.DiagnosticsOverride;
		try
		{
			Mods.TestFolder = mods;
			File.WriteAllBytes(Path.Combine(folder, "folder.png"), Png(512, Color.FromRgb(0x30, 0x90, 0xF0)));
			File.WriteAllBytes(Path.Combine(folder, "user-trash.png"), Png(300, Colors.Silver));
			File.WriteAllBytes(Path.Combine(folder, "finder.png"), Png(256, Colors.White));
			File.WriteAllText(Path.Combine(folder, "music.png"), "no picture");
			const string set = "Mac sample";
			check("icons-choices", string.Join("|", IconSets.Choices().Select(c => c.Id)) == "|81|set-Mac sample" && IconSets.ForMac() == set && ShellProfileManager.BuildDefaultsForTest(ShellProfileIds.MacOS, real).IconSet == set
				&& ShellProfileManager.BuildDefaultsForTest(ShellProfileIds.Native, real).IconSet == "", string.Join("|", IconSets.Choices().Select(c => c.Id)));
			check("icons-names", IconSets.IdOf("original") == "" && IconSets.IdOf("81") == "81" && IconSets.IdOf("mac SAMPLE") == "set-Mac sample" && IconSets.IdOf("Empty") == null && IconSets.IdOf("..") == null && IconSets.IdOf(null) == null, "");
			check("icons-choice", IconSets.Choice(new AppSettings { IconSet = set }) == "set-Mac sample" && IconSets.Choice(new AppSettings { IconSet = "gone" }) == "81" && IconSets.Choice(new AppSettings { IconSet = "..", ReplaceSystemIcons = false }) == null
				&& IconSets.Choice(new AppSettings { ReplaceSystemIcons = false, Replace81AppIcons = false }) == "" && SystemIcons81.Wanted(new AppSettings { ReplaceSystemIcons = false, IconSet = set }) && !SystemIcons81.Wanted(new AppSettings { ReplaceSystemIcons = false }), "");
			string? ico = IconSets.IcoFor(set, "folder81b.ico"), open = IconSets.IcoFor(set, "folder-open81b.ico"), bin = IconSets.IcoFor(set, "recyclebin-empty81a.ico");
			BitmapFrame[] frames = ico == null ? Array.Empty<BitmapFrame>() : BitmapDecoder.Create(new MemoryStream(File.ReadAllBytes(ico)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.ToArray();
			byte[] px = new byte[4], corner = new byte[4];
			if (frames.Length > 0)
			{
				frames[0].CopyPixels(new Int32Rect(frames[0].PixelWidth / 2, frames[0].PixelHeight / 2, 1, 1), px, 4, 0);
				frames[0].CopyPixels(new Int32Rect(0, 0, 1, 1), corner, 4, 0);
			}
			check("icons-file", string.Join(",", frames.Select(f => f.PixelWidth).OrderBy(w => w)) == "16,20,24,32,40,48,64,96,128,256" && Math.Abs(px[0] - 0xF0) < 3 && Math.Abs(px[2] - 0x30) < 3 && px[3] == 255 && corner[3] == 0,
				string.Join(",", frames.Select(f => f.PixelWidth)) + " " + string.Join(",", px));
			check("icons-uneven-size", bin != null && open != null && Path.GetFileName(open).StartsWith("folder-open-") && IconSets.IcoFor(set, "folder81b.ico") == ico, bin ?? "none");
			check("icons-lacking", IconSets.IcoFor(set, "music81.ico") == null && IconSets.IcoFor(set, "documents81.ico") == null && IconSets.IcoFor(set, "thispc81b.ico") == null, "");
			File.WriteAllBytes(Path.Combine(folder, "folder.png"), Png(512, Colors.Orange));
			check("icons-new-path", IconSets.IcoFor(set, "folder81b.ico") is string other && other != ico, "");   // (Windows shows an old picture under an old path)
			PinnedApp explorer = new PinnedApp { Name = "File Explorer", Aumid = "Microsoft.Windows.Explorer", LaunchPath = "explorer.exe" }, calc = new PinnedApp { Name = "Calculator", Aumid = "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App" };
			SettingsStore.DiagnosticsOverride = new AppSettings { IconSet = set, ReplaceSystemIcons = false, Replace81AppIcons = false };
			bool on = AppIconOverrides.On && AppIconOverrides.Resolve(explorer) is BitmapSource { PixelWidth: 96 } && AppIconOverrides.Resolve(calc) == null;
			SettingsStore.DiagnosticsOverride = new AppSettings { ReplaceSystemIcons = false, Replace81AppIcons = false };
			bool off = !AppIconOverrides.On && AppIconOverrides.Resolve(explorer) == null;
			SettingsStore.DiagnosticsOverride = new AppSettings();
			AppSettings page = RestSettings(real);
			(page.IconSet, page.ReplaceSystemIcons, page.Replace81AppIcons) = (set, false, false);
			SettingsStore.DiagnosticsOverride = page;
			ShellTheme.ForceForTest(true);
			ShellTheme.SyncRest();
			DarkRest.Sync();
			PcSettingsWindow pc = new PcSettingsWindow(null!) { Left = -6000.0, Top = -6000.0 };
			pc.QaRenderAppearance(Path.Combine(outDir, "page-appearance.png"));
			pc.Close();
			SettingsStore.DiagnosticsOverride = new AppSettings();
			check("icons-apps", on && off && AppIconOverrides.On && AppIconOverrides.Resolve(explorer) == null && (AppIconOverrides.Resolve(calc) != null || !AppIconOverrides.Bundled), $"{on} {off}");

			// the plain folder's picture for every account: a copy of its own, and nothing left of it afterwards
			string now81 = IconSets.IcoFor(set, "folder81b.ico")!, sharedOne = SystemIcons81.Shared(ico!), sharedTwo = SystemIcons81.Shared(now81);
			bool copies = sharedOne != sharedTwo && File.ReadAllBytes(sharedTwo).SequenceEqual(File.ReadAllBytes(now81)) && !sharedTwo.StartsWith(Path.Combine(mods, "made"), StringComparison.OrdinalIgnoreCase);
			SystemIcons81.ClearShared(sharedTwo);
			bool kept1 = !File.Exists(sharedOne) && File.Exists(sharedTwo);
			SystemIcons81.ClearShared();
			check("icons-shared", copies && kept1 && !Directory.Exists(Path.Combine(mods, "Win81Layer")) && File.Exists(Path.Combine(folder, "folder.png")), sharedTwo);

			// a plain folder's value is never taken away: with the original icons it names Windows' own picture
			string own3 = SystemIcons81.OwnFolder("3"), own4 = SystemIcons81.OwnFolder("4");
			check("icons-plain-own", own3.EndsWith("\\imageres.dll,-3", StringComparison.OrdinalIgnoreCase) && own4.EndsWith(",-4", StringComparison.Ordinal) && File.Exists(own3[..own3.LastIndexOf(',')]) && !SystemIcons81.IsOurs(own3), own3);

			// a half of the screen that an app moved wholly inside it goes back; one the user moved or sized stays
			System.Drawing.Rectangle screen = new(1920, 0, 1920, 1080), leftHalf = new(1913, 29, 974, 1000), rightHalf = new(2873, 29, 974, 1000);
			check("half-back-to-edge", TaskbarWorkArea.BackToEdgeForTest(leftHalf, new(1920, 29, 974, 1000), screen) == leftHalf && TaskbarWorkArea.BackToEdgeForTest(rightHalf, new(2866, 40, 974, 1000), screen) == new System.Drawing.Rectangle(2873, 40, 974, 1000)
				&& TaskbarWorkArea.BackToEdgeForTest(leftHalf, leftHalf, screen) == null && TaskbarWorkArea.BackToEdgeForTest(leftHalf, new(1960, 29, 974, 1000), screen) == null && TaskbarWorkArea.BackToEdgeForTest(leftHalf, new(1920, 29, 960, 1000), screen) == null
				&& TaskbarWorkArea.BackToEdgeForTest(new(2000, 29, 974, 1000), new(1920, 29, 974, 1000), screen) == null, "");

			// desktop icons: a first row under the menu bar, one under the dock and one past a bar at the side are seen; rows that are clear are not
			(System.Drawing.Rectangle, System.Drawing.Rectangle)[] both = { (new(0, 0, 1920, 1080), new(0, 28, 1920, 996)), (new(1920, 0, 1920, 1080), new(1980, 0, 1860, 1080)) };
			int Under(params (int X, int Y)[] at) => TaskbarWorkArea.UnderBars(at.Select(p => new System.Drawing.Rectangle(p.X, p.Y, 76, 83)), both);
			check("icons-clear-of-bars", Under((22, 30), (22, 932), (98, 112), (1982, 2), (3700, 904)) == 0 && Under((22, 2), (98, 2), (22, 85)) == 2 && Under((22, 998)) == 1 && Under((1942, 2)) == 1 && Under() == 0, "");

			// a tip of Windows' own bar goes with it, and only its own
			System.Windows.Forms.NativeWindow Plain(nint owner)
			{
				System.Windows.Forms.NativeWindow w = new();
				w.CreateHandle(new System.Windows.Forms.CreateParams { ClassName = "STATIC", X = -5000, Y = -5000, Width = 20, Height = 20, Parent = owner, Style = unchecked((int)0x90000000), ExStyle = 0x08000080 });
				return w;
			}
			System.Windows.Forms.NativeWindow bar1 = Plain(0), bar2 = Plain(0), tip1 = Plain(bar1.Handle), tip2 = Plain(bar2.Handle);
			int went = AppBar.HideTips(bar1.Handle, AppBar.KindOf(tip1.Handle));
			for (int i = 0; i < 40 && AppBar.IsShown(tip1.Handle); i++)
			{
				System.Windows.Forms.Application.DoEvents();
				System.Threading.Thread.Sleep(10);
			}
			check("native-tip-goes", went == 1 && !AppBar.IsShown(tip1.Handle) && AppBar.IsShown(tip2.Handle) && AppBar.IsShown(bar1.Handle), $"{went}");
			foreach (System.Windows.Forms.NativeWindow w in new[] { tip1, tip2, bar1, bar2 })
			{
				w.DestroyHandle();
			}

			// back to the original icons a full bin looks full at once
			const string bin81 = "{645FF040-5081-101B-9F08-00AA002F954E}|", dll = "%SystemRoot%\\System32\\imageres.dll,";
			Dictionary<string, string> bins = new() { [bin81 + "empty"] = dll + "-55", [bin81 + "full"] = dll + "-54" }, oursThere = new() { [bin81 + "full"] = "C:\\x\\Win81Layer\\icons\\recyclebin-full81a.ico" };
			check("icons-bin-back", SystemIcons81.OriginalBin(bins, true) == dll + "-55" && SystemIcons81.OriginalBin(bins, false) == dll + "-54" && SystemIcons81.OriginalBin(oursThere, false) == null && SystemIcons81.OriginalBin(null, false) == null, "");

			// folders on the desktop: the icon comes and goes, and what they had, their dates and the user's own files stay
			string desk = Path.Combine(mods, "desk"), notes = Path.Combine(mods, "desk.snap"), blue = "C:\\x\\Win81Layer\\icons\\sets\\folder-1.ico", green = "C:\\x\\Win81Layer\\icons\\sets\\folder-2.ico";
			foreach (string d in new[] { "plain", "locked", "own", "git\\.git", "gone" })
			{
				Directory.CreateDirectory(Path.Combine(desk, d));
			}
			string Ini(string d) => Path.Combine(desk, d, "desktop.ini");
			string far = Path.Combine(mods, "far \u03b1");   // elsewhere, with a shortcut to it on the desktop
			Directory.CreateDirectory(far);
			ShellLinkFile.Create(Path.Combine(desk, "far.lnk"), far);
			File.SetLastWriteTimeUtc(Path.Combine(desk, "far.lnk"), new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));
			ShellLinkFile.Create(Path.Combine(desk, "windows.lnk"), Environment.GetFolderPath(Environment.SpecialFolder.Windows));
			File.WriteAllText(Ini("own"), "[.ShellClassInfo]\r\nIconResource=mine.ico,0\r\n");
			File.SetAttributes(Path.Combine(desk, "locked"), FileAttributes.Directory | FileAttributes.ReadOnly);
			DateTime old = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
			Directory.SetLastWriteTimeUtc(Path.Combine(desk, "plain"), old);
			DateTime Date(string d) => Directory.GetLastWriteTimeUtc(Path.Combine(desk, d));
			int nothing = DesktopFolders.Show(null, desk, notes), put = System.Threading.Tasks.Task.Run(() => DesktopFolders.Show(blue, desk, notes)).GetAwaiter().GetResult();
			// the date moves only once the icons are all there; closed before that, the next start does it
			bool early = Date("plain") == old, again = DesktopFolders.Show(blue, desk, notes) == put;
			DesktopFolders.Settle(desk, notes, 0);
			int inBlue = (int)(Date("plain") - old).TotalMilliseconds, twice = DesktopFolders.Show(blue, desk, notes);
			DesktopFolders.Settle(desk, notes, 0);
			bool worn = early && again && inBlue is > 0 and < 2000 && File.GetLastWriteTimeUtc(Path.Combine(desk, "far.lnk")) == old.AddMilliseconds(inBlue) && File.ReadAllText(Path.Combine(far, "desktop.ini")).Contains(blue) && !DesktopFolders.MayCarry("C:\\") && !DesktopFolders.MayCarry(Environment.SystemDirectory) && !DesktopFolders.MayCarry("\\\\pc\\share\\x") && !DesktopFolders.MayCarry("") && File.ReadAllText(Ini("plain")).Contains("IconResource=" + blue + ",0") && File.GetAttributes(Ini("plain")).HasFlag(FileAttributes.Hidden | FileAttributes.System) && File.GetAttributes(Path.Combine(desk, "plain")).HasFlag(FileAttributes.ReadOnly) && !File.Exists(Ini("git")) && File.ReadAllText(Ini("own")).Contains("mine.ico") && Date("plain") == old.AddMilliseconds(inBlue);
			File.WriteAllText(Path.Combine(desk, "plain", "still-writable.txt"), "x");
			Directory.SetLastWriteTimeUtc(Path.Combine(desk, "plain"), old.AddMilliseconds(inBlue));
			DateTime later = old.AddDays(3.0);   // something was put into this one since
			Directory.SetLastWriteTimeUtc(Path.Combine(desk, "locked"), later);
			File.SetAttributes(Path.Combine(desk, "gone"), FileAttributes.Directory);
			File.SetAttributes(Ini("gone"), FileAttributes.Normal);
			Directory.Delete(Path.Combine(desk, "gone"), true);
			int another = DesktopFolders.Show(green, desk, notes);
			DesktopFolders.Settle(desk, notes, 0);
			int inGreen = (int)(Date("plain") - old).TotalMilliseconds;
			bool otherSet = inGreen is > 0 and < 2000 && inGreen != inBlue && Date("plain") == old.AddMilliseconds(inGreen) && Date("locked") == later.AddMilliseconds(inGreen);
			int ended = DesktopFolders.Show(null, desk, notes);
			DesktopFolders.Settle(desk, notes, 0);
			// the note of an earlier version: read-only or not, and one millisecond
			string kept81 = Path.Combine(mods, "desk81"), notes81 = Path.Combine(mods, "desk81.snap"), was81 = Path.Combine(kept81, "a");
			Directory.CreateDirectory(was81);
			SystemIcons81.WriteMergedIni(Path.Combine(was81, "desktop.ini"), blue + ",0");
			File.SetAttributes(was81, FileAttributes.Directory | FileAttributes.ReadOnly);
			Directory.SetLastWriteTimeUtc(was81, old.AddMilliseconds(1));
			File.WriteAllText(notes81, System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, bool> { [was81] = false }));
			int taken = DesktopFolders.Show(blue, kept81, notes81);
			DesktopFolders.Settle(kept81, notes81, 0);
			bool older = taken == 1 && (Directory.GetLastWriteTimeUtc(was81) - old).TotalMilliseconds is > 0.0 and < 2000.0 && DesktopFolders.Show(null, kept81, notes81) == 1;
			DesktopFolders.Settle(kept81, notes81, 0);
			older &= Directory.GetLastWriteTimeUtc(was81) == old && !File.Exists(notes81) && !File.Exists(Path.Combine(was81, "desktop.ini")) && !File.GetAttributes(was81).HasFlag(FileAttributes.ReadOnly);
			bool clean = otherSet && older && Date("locked") == later && File.GetLastWriteTimeUtc(Path.Combine(desk, "far.lnk")) == old && !File.Exists(Path.Combine(far, "desktop.ini")) && !File.Exists(Ini("plain")) && !File.Exists(Ini("locked")) && !File.Exists(notes) && !File.GetAttributes(Path.Combine(desk, "plain")).HasFlag(FileAttributes.ReadOnly) && File.GetAttributes(Path.Combine(desk, "locked")).HasFlag(FileAttributes.ReadOnly) && Directory.GetLastWriteTimeUtc(Path.Combine(desk, "plain")) == old && File.ReadAllText(Ini("own")).Contains("mine.ico");
			check("icons-desktop-folders", $"{nothing}{put}{twice}{another}{ended}" == "04033" && worn && clean, $"{nothing} {put} {twice} {another} {ended}, early={early}, again={again}, worn={worn}, other={otherSet}, older={older}, clean={clean}");
			File.SetAttributes(Path.Combine(desk, "locked"), FileAttributes.Directory);

			// a library folder gets exactly its own file back, though it is hidden
			string ini = Path.Combine(mods, "desktop.ini");
			byte[] first = System.Text.Encoding.Unicode.GetPreamble().Concat(System.Text.Encoding.Unicode.GetBytes("[.ShellClassInfo]\r\nIconResource=a.dll,-1\r\n")).ToArray();
			File.WriteAllText(ini, "[.ShellClassInfo]\r\nLocalizedResourceName=@x\r\nIconResource=C:\\ours.ico,0\r\n");
			File.SetAttributes(ini, FileAttributes.Hidden | FileAttributes.System);
			SystemIcons81.PutIniBack(ini, Convert.ToBase64String(first), "documents81.ico");
			bool exact = File.ReadAllBytes(ini).SequenceEqual(first) && File.GetAttributes(ini).HasFlag(FileAttributes.Hidden | FileAttributes.System);
			SystemIcons81.PutIniBack(ini, "\0OURS", "documents81.ico");
			string mended = File.ReadAllText(ini);
			SystemIcons81.PutIniBack(ini, "\0ABSENT", "documents81.ico");
			check("icons-folder-back", exact && mended.Contains("IconResource=%SystemRoot%\\system32\\imageres.dll,-112") && !mended.Contains("a.dll") && !File.Exists(ini), mended.Replace("\r\n", " "));
		}
		finally
		{
			Mods.TestFolder = before;
			SettingsStore.DiagnosticsOverride = kept;
		}
	}

	// A pointer set of the user's own: a folder with the names such sets use, one moving pointer in a single size, some
	// roles missing. The files go into the test's folder and are never put on.
	private static void PointerSetChecks(string outDir, AppSettings real, Action<string, bool, string> check)
	{
		AlchemyPalette drawn = AlchemyPalettes.Find(AlchemyPalettes.Mac)!;
		AppSettings? had = SettingsStore.DiagnosticsOverride;
		AppSettings sized = real.Clone();
		sized.PointerSize = PointerSize.Large;
		SettingsStore.DiagnosticsOverride = sized;
		string root = Path.Combine(outDir, "cursors"), sets = PointerSets.FolderPath, id = "set-Apple sample", folder = Path.Combine(sets, "Apple sample");
		foreach (string old in new[] { root, sets })
		{
			if (Directory.Exists(old))
			{
				Directory.Delete(old, recursive: true);
			}
		}
		Directory.CreateDirectory(folder);
		Directory.CreateDirectory(Path.Combine(sets, "Empty"));
		CurFrame Shot(CursorRole role, int size, int f)
		{
			(int x, int y) = AlchemyCursorArt.Hotspot(role, size, drawn);
			return new CurFrame(size, x, y, AlchemyCursorArt.RenderBgra(role, drawn, size, f));
		}
		byte[] Cur(CursorRole role) => CursorFileFormat.WriteCur(new[] { 22, 32, 43, 64 }.Select(s => Shot(role, s, 0)).ToList(), png: true);
		File.WriteAllBytes(Path.Combine(folder, "Pointer.cur"), Cur(CursorRole.Arrow));
		File.WriteAllBytes(Path.Combine(folder, "Link.cur"), Cur(CursorRole.Hand));
		// (the drawing is 65 wide and listed so, in the corner of an empty picture of 96, as such sets have it)
		byte[] Cornered(CurFrame f)
		{
			byte[] wide = new byte[96 * 96 * 4];
			for (int y = 0; y < f.Size; y++)
			{
				Buffer.BlockCopy(f.Bgra, y * f.Size * 4, wide, y * 96 * 4, f.Size * 4);
			}
			byte[] c = CursorFileFormat.WriteCur(new[] { new CurFrame(96, f.HotX, f.HotY, wide) }, png: true);
			c[6] = c[7] = (byte)f.Size;
			return c;
		}
		byte[] ani = CursorFileFormat.WriteAni(Enumerable.Range(0, 5).Select(f => Cornered(Shot(CursorRole.Wait, 65, f * 4))).ToList(), 1, "");
		using (MemoryStream ms = new MemoryStream())
		{
			ms.Write(ani);
			ms.Write(System.Text.Encoding.ASCII.GetBytes("rate"));
			ms.Write(BitConverter.GetBytes(20));
			for (int i = 0; i < 5; i++)
			{
				ms.Write(BitConverter.GetBytes(3));
			}
			byte[] all = ms.ToArray();
			BitConverter.GetBytes(all.Length - 8).CopyTo(all, 4);
			File.WriteAllBytes(Path.Combine(folder, "Busy.ani"), all);
		}
		AppSettings s = new AppSettings { SeasonalActive = "rest" };
		PointerScheme.SetChoice(s, id);
		check("set-choice", PointerSets.Ids().SequenceEqual(new[] { id }) && PointerSets.ForMac() == id && PointerScheme.Choices().Last() == (id, "Apple sample") && PointerScheme.Choice(s) == id && !s.UseWin81Cursors
			&& PointerScheme.Effective(s, true) == new PointerTarget(PointerKind.Alchemy, id, id) && AlchemyPalettes.OtherTone(id).Length == 0 && AlchemyPalettes.NormalizeMode("set-..\\x").Length == 0 && AlchemyPalettes.NormalizeMode("set-").Length == 0
			&& ShellProfileManager.BuildDefaultsForTest(ShellProfileIds.MacOS, real).AlchemyCursors == id, string.Join(",", PointerSets.Ids()));

		AlchemyPaletteFiles? made = AlchemyCursorSet.Ensure(id, root, AlchemyCursorSet.ValidateWithLoadImage);
		string At(string name) => Path.Combine(AlchemyCursorSet.FolderFor(id, root), name);
		bool same = made != null && made.Generated && made.Paths.Count == 17 && File.ReadAllBytes(At("arrow.cur")).SequenceEqual(File.ReadAllBytes(Path.Combine(folder, "Pointer.cur")))
			&& File.ReadAllBytes(At("help.cur")).SequenceEqual(AlchemyCursorSet.BuildFile(CursorRole.Help, drawn));
		check("set-files", same, made == null ? AlchemyCursorSet.LastError : made.Milliseconds + " ms");
		ParsedAni busy = CursorFileFormat.ReadAni(File.ReadAllBytes(At("busy.ani")));
		CurFrame small = PointerSets.Pictures(busy.Icons[0])[0], want = Shot(CursorRole.Wait, 32, 0);
		double off = small.Bgra.Zip(want.Bgra, (a, b) => Math.Abs(a - b)).Average();
		check("set-moving", busy.Icons.Count == 5 && busy.JifRate == 3 && PointerSets.Pictures(busy.Icons[4]).Select(p => p.Size).SequenceEqual(new[] { 32, 48, 64 }) && Math.Abs(small.HotX - 16) <= 1 && off < 12.0, $"{busy.Icons.Count} at {busy.JifRate}, difference {off:0.0}");

		// smaller: the files are made again, the arrow is that much lower in a picture of the same size, and its point stays on it
		int Tall(string file, int size)
		{
			CurFrame f = PointerSets.Pictures(file.EndsWith(".ani", StringComparison.Ordinal) ? CursorFileFormat.ReadAni(File.ReadAllBytes(At(file))).Icons[0] : File.ReadAllBytes(At(file))).First(p => p.Size == size);
			int[] rows = Enumerable.Range(0, size).Where(y => Enumerable.Range(0, size).Any(x => f.Bgra[(y * size + x) * 4 + 3] > 60)).ToArray();
			return rows.Length == 0 || f.HotX >= size || f.HotY > rows[^1] ? 0 : rows[^1] - rows[0] + 1;
		}
		(int arrow, int wheel) = (Tall("arrow.cur", 32), Tall("busy.ani", 32));
		sized.PointerSize = PointerSize.Medium;
		bool again = !AlchemyCursorSet.IsReady(id, root) && AlchemyCursorSet.Ensure(id, root, AlchemyCursorSet.ValidateWithLoadImage) is { Generated: true } && AlchemyCursorSet.IsReady(id, root);
		(int arrow2, int wheel2) = (Tall("arrow.cur", 32), Tall("busy.ani", 32));
		check("set-size", again && Math.Abs(arrow2 - arrow * 0.78) <= 1.6 && Math.Abs(wheel2 - wheel * 0.78) <= 1.6 && Tall("arrow.cur", 48) > arrow2, $"arrow {arrow} -> {arrow2}, wheel {wheel} -> {wheel2}, again={again}");
		// and a set the launcher draws itself
		sized.PointerSize = PointerSize.Small;
		AlchemyPaletteFiles? little = AlchemyCursorSet.Ensure(AlchemyPalettes.Mac, root, AlchemyCursorSet.ValidateWithLoadImage);
		int Lines(byte[] cur) => PointerSets.Pictures(cur).First(p => p.Size == 32) is CurFrame f ? Enumerable.Range(0, 32).Count(y => Enumerable.Range(0, 32).Any(x => f.Bgra[(y * 32 + x) * 4 + 3] > 60)) : 0;
		int low = little == null ? 0 : Lines(File.ReadAllBytes(little.Paths[CursorRole.Arrow]));
		sized.PointerSize = PointerSize.Medium;
		int usual = Lines(AlchemyCursorSet.BuildFile(CursorRole.Arrow, drawn));
		check("drawn-size", low > 0 && Math.Abs(low - usual * 0.8) <= 1.6 && !AlchemyCursorSet.IsReady(AlchemyPalettes.Mac, root), $"{usual} -> {low}");
		sized.PointerSize = PointerSize.Large;
		AlchemyCursorSet.Ensure(id, root, null);

		bool ready = AlchemyCursorSet.IsReady(id, root);
		File.WriteAllBytes(Path.Combine(folder, "Move.cur"), Cur(CursorRole.SizeAll));
		bool noticed = !AlchemyCursorSet.IsReady(id, root) && AlchemyCursorSet.Ensure(id, root, null)!.Generated && AlchemyCursorSet.IsReady(id, root);
		Directory.Delete(folder, recursive: true);
		bool kept = AlchemyCursorSet.IsReady(id, root) && !AlchemyCursorSet.Ensure(id, root, null)!.Generated;
		check("set-follows-folder", ready && noticed && kept && AlchemyCursorSet.Ensure("set-None", root, null) == null && PointerSets.ForMac() == AlchemyPalettes.Mac, $"ready={ready} noticed={noticed} kept={kept}");

		// a real set, when one lies beside the test's folder: every file loads, and the settings page shows it
		string mine = Path.Combine(outDir, "..", "..", "pointers");
		if (!Directory.Exists(mine))
		{
			return;
		}
		foreach (string f in Directory.EnumerateFiles(mine, "*", SearchOption.AllDirectories))
		{
			string to = Path.Combine(sets, Path.GetRelativePath(mine, f));
			Directory.CreateDirectory(Path.GetDirectoryName(to)!);
			File.Copy(f, to, overwrite: true);
		}
		foreach (string own in PointerSets.Ids())
		{
			AlchemyPaletteFiles? files = AlchemyCursorSet.Ensure(own, root, AlchemyCursorSet.ValidateWithLoadImage);
			check("set-real " + own, files != null && files.Paths.Count == 17, files == null ? AlchemyCursorSet.LastError : files.Milliseconds + " ms, " + files.Paths.Values.Sum(p => new FileInfo(p).Length) / 1024 + " KB");
			AppSettings page = RestSettings(real);
			PointerScheme.SetChoice(page, own);
			SettingsStore.DiagnosticsOverride = page;
			PointerScheme.StatusOverrideForTest = new PointerStatus { AppliedKind = PointerKind.Alchemy, AppliedPalette = own, Mode = own };
			ShellTheme.ForceForTest(true);
			ShellTheme.SyncRest();
			DarkRest.Sync();
			PcSettingsWindow pc = new PcSettingsWindow(null!) { Left = -6000.0, Top = -6000.0 };
			try
			{
				pc.QaRenderPointers(Path.Combine(outDir, "page-" + PointerSets.NameOf(own) + ".png"));
			}
			finally
			{
				pc.Close();
				PointerScheme.StatusOverrideForTest = null;
				SettingsStore.DiagnosticsOverride = null;
			}
		}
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

	// The launcher's own sign beside the clock, for every style on dark and on light, at its size and large.
	private static void TraySigns(string outDir, AppSettings mac)
	{
		bool was = ShellTheme.IsDark;
		DrawingVisual v = new DrawingVisual();
		StyleKind[] all = { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 };
		using (DrawingContext d = v.RenderOpen())
		{
			for (int i = 0; i < all.Length * 2; i++)
			{
				bool dark = i % 2 == 0;
				ShellStyle.ForTest = all[i / 2];
				ShellTheme.ForceForTest(dark);
				AppSettings s = mac.Clone();
				s.SeasonalActive = "";
				s.StartLogo = all[i / 2] == StyleKind.Mac ? mac.StartLogo : "";
				SettingsStore.DiagnosticsOverride = s;
				StartLogo.Apply();
				d.DrawRectangle(new SolidColorBrush(dark ? Color.FromRgb(0x24, 0x24, 0x27) : Color.FromRgb(0xF2, 0xF2, 0xF4)), null, new Rect(i * 130.0, 0.0, 130.0, 100.0));
				using System.Drawing.Icon icon = StartLogo.TrayIcon(32);
				BitmapSource b = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
				d.DrawImage(b, new Rect(i * 130.0 + 16.0, 18.0, 64.0, 64.0));
				d.DrawImage(b, new Rect(i * 130.0 + 96.0, 42.0, 16.0, 16.0));
			}
		}
		RenderTargetBitmap r = new RenderTargetBitmap(all.Length * 260, 100, 96.0, 96.0, PixelFormats.Pbgra32);
		r.Render(v);
		SavePng(r, Path.Combine(outDir, "tray-signs.png"));
		// and the Start button of a whole bar: round and in its own colours with Windows 7, one colour with the others, also after a change of style
		ShellTheme.ForceForTest(true);
		AppSettings plain = mac.Clone();
		(plain.SeasonalActive, plain.StartLogo, plain.MenuBar, plain.BarsJoined) = ("", "", false, false);
		SettingsStore.DiagnosticsOverride = plain;
		TaskbarWindow bar = new TaskbarWindow(BarRole.Whole) { Left = -4000.0, Top = -4000.0, Width = 1920.0, Height = 48.0 };
		bar.Show();
		List<string> signs = new List<string>();
		foreach (StyleKind kind in new[] { StyleKind.Windows11, StyleKind.Windows7, StyleKind.Windows81 })
		{
			ShellStyle.ForTest = kind;
			StartLogo.Apply();
			TaskbarWindow.RaiseTaskbarSizeChanged();
			TaskbarWindow.RaiseTaskbarColorChanged(invalidateWallpaper: false);
			BitmapSource strip = bar.QaLookStrip(1920.0, Array.Empty<string>(), out Rect start, out _);
			SavePng(strip, Path.Combine(outDir, "start-" + kind + ".png"));
			signs.Add($"{kind}: button {start.Width:0}x{start.Height:0} at {start.X:0}, sign {bar.QaStartSign()}");
		}
		bar.Close();
		File.WriteAllLines(Path.Combine(outDir, "start-signs.txt"), signs);
		ShellStyle.ForTest = null;
		ShellTheme.ForceForTest(was);
		SettingsStore.DiagnosticsOverride = mac;
		StartLogo.Apply();
	}
}

public partial class TaskbarWindow
{
	internal void QaFront(string name) => FrontApp.Content = name;

	internal string QaStartSign() => StartButton.Template?.FindName("StartGlyph", StartButton) is System.Windows.Shapes.Rectangle r ? $"{r.ActualWidth:0}x{r.ActualHeight:0} {r.Fill?.GetType().Name}" : "none";

	// The name the menu bar shows, and how many apps this bar has.
	internal (string Front, int Apps) QaLive() => (FrontApp.Content as string ?? "", _visiblePinItems.Count + _visibleTasks.Count);

	// What is not even on the dock: the ends of the island, the width of the places, the line the icons stand on. Empty: nothing.
	internal string QaEven(Rect island)
	{
		FrameworkElement root = (FrameworkElement)base.Content;
		FrameworkElement sign = (FrameworkElement)SearchBtn.Content;
		List<FrameworkElement> places = Enumerable.Range(0, PinnedHost.Items.Count).Select(i => PinnedHost.ItemContainerGenerator.ContainerFromIndex(i) as FrameworkElement).Concat(Enumerable.Range(0, TaskHost.Items.Count).Select(i => TaskHost.ItemContainerGenerator.ContainerFromIndex(i) as FrameworkElement)).Where(p => p != null && p.ActualWidth > 0.0).ToList()!;
		Rect Of(FrameworkElement e) => e.TransformToAncestor(root).TransformBounds(new Rect(0.0, 0.0, e.ActualWidth, e.ActualHeight));
		Rect first = Of(SearchBtn), box = Of(sign), last = Of(places[^1]);
		List<string> wrong = new List<string>();
		void Same(string what, double a, double b)
		{
			if (Math.Abs(a - b) > 0.51)
			{
				wrong.Add($"{what} {a:0.0}/{b:0.0}");
			}
		}
		bool field = QaField().Width > 0.0;
		if (field)
		{
			Same("the field's end and top", box.Left - island.Left, box.Top - island.Top);
			Same("the field's foot and top", island.Bottom - box.Bottom, box.Top - island.Top);
			Same("after the field", Of(places[0]).Left - box.Right, (Place - TaskbarMetrics.IconSize) * 0.5);
		}
		else
		{
			Same("ends", first.Left - island.Left, island.Right - last.Right);
			Same("next to it", first.Right, Of(places[0]).Left);
		}
		Same("middle of its place", box.Left + box.Right, first.Left + first.Right);
		foreach (FrameworkElement p in places)
		{
			if (FindIcon(p) is FrameworkElement icon)
			{
				Same("line", Of(icon).Top + Of(icon).Bottom, field ? Of(FindIcon(places[0])!).Top + Of(FindIcon(places[0])!).Bottom : box.Top + box.Bottom);
				Same("icon in its place", Of(icon).Left + Of(icon).Right, Of(p).Left + Of(p).Right);
			}
			Same("widths", p.ActualWidth, places[0].ActualWidth);
		}
		return string.Join(", ", wrong.Distinct());
	}

	// The dock at rest, with the mouse on the search sign, with that pressed, and the same two for the first app.
	internal BitmapSource[] QaSignStates(double width)
	{
		FrameworkElement root = (FrameworkElement)base.Content;
		BitmapSource Shot()
		{
			root.UpdateLayout();
			RenderTargetBitmap rtb = new RenderTargetBitmap((int)width, (int)HeightPx, 96.0, 96.0, PixelFormats.Pbgra32);
			rtb.Render(root);
			return rtb;
		}
		List<BitmapSource> all = new List<BitmapSource> { Shot() };
		foreach (FrameworkElement place in new[] { SearchBtn, (FrameworkElement)PinnedHost.ItemContainerGenerator.ContainerFromIndex(0) })
		{
			Swell(place, now: true);
			all.Add(Shot());
			_swollen.Icon!.Opacity = 0.55;
			all.Add(Shot());
			_swollen.Icon!.Opacity = 1.0;
		}
		Swell(null, now: true);
		return all.ToArray();
	}

	// The dock with the mouse on one of its icons; how much that one and its neighbour grew, where a click would not go to the
	// place it is made in, and what is wrong with where the app's name stands.
	internal BitmapSource QaSwell(double width, int index, out double most, out double next, out string astray, out string label)
	{
		FrameworkElement root = (FrameworkElement)base.Content;
		List<FrameworkElement> places = Enumerable.Range(0, PinnedHost.Items.Count).Select(i => PinnedHost.ItemContainerGenerator.ContainerFromIndex(i) as FrameworkElement).Where(p => p != null).ToList()!;
		most = next = 0.0;
		astray = label = "";
		if (places.Count > index + 1)
		{
			Swell(places[index], now: true);
			most = ((ScaleTransform)FindIcon(places[index])!.RenderTransform).ScaleX;
			next = FindIcon(places[index + 1])!.RenderTransform is ScaleTransform s ? s.ScaleX : 1.0;
			root.UpdateLayout();
			for (int p = index - 1; p <= index + 1; p++)
			{
				for (double x = 0.5; x < places[p].ActualWidth; x += 1.0)
				{
					Point at = places[p].TranslatePoint(new Point(x, places[p].ActualHeight * 0.6), root);
					DependencyObject? hit = VisualTreeHelper.HitTest(root, at)?.VisualHit;
					if (hit == null || !(ReferenceEquals(hit, places[p]) || places[p].IsAncestorOf(hit)))
					{
						astray += $"{p}@{x:0} ";
					}
				}
			}
			FrameworkElement button = (FrameworkElement)VisualTreeHelper.GetChild(places[index], 0);
			Size size = PlaceName(button, "Lightshot");
			double left = System.Windows.Controls.ToolTipService.GetHorizontalOffset(button);
			if (size.Width < 40.0 || Math.Abs(left * 2.0 + size.Width - button.ActualWidth) > 2.0 || System.Windows.Controls.ToolTipService.GetPlacement(button) != System.Windows.Controls.Primitives.PlacementMode.Top)
			{
				label = $"{size.Width:0}x{size.Height:0} at {left:0} of {button.ActualWidth:0}";
			}
		}
		RenderTargetBitmap rtb = new RenderTargetBitmap((int)width, (int)HeightPx, 96.0, 96.0, PixelFormats.Pbgra32);
		rtb.Render(root);
		Swell(null, now: true);
		return rtb;
	}
}
