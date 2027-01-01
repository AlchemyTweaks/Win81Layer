#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Path = System.IO.Path;

namespace Win81Layer;

// --appstest <folder> styles [mac, windows11, ... dark, light, rest, halloween, christmas, 100, 150, more]: every surface of every style on sheets,
// one sheet for each style, light and size. Nothing on them comes from this moment: the clock, the names, the apps, the drives
// and the settings are the test's own, so two runs of one build give the same pictures and a difference is a change of the code.
// parts.txt says what stands where (compare.py reads it). 8.1 and 7 need a run of their own, for the look is read once:
// WIN81LAYER_LOOK=classic. "before" draws the macOS style with its design of before, "more" the second half of the surfaces (SheetMore). At 150 % each surface is laid out again for that size, as on such a screen.
internal static partial class SeasonalDiagnostics
{
	private sealed record Piece(string Name, BitmapSource Picture, double W, double H, ImageSource Ground);

	private static readonly List<Piece> _pieces = new List<Piece>();

	private static double _sheetScale = 1.0;

	private static byte[] _sheetScene = Array.Empty<byte>();

	private static BitmapSource? _sheetDesk;

	private const double SheetWide = 2360.0, SheetGap = 16.0, SheetEdge = 14.0;

	internal static void StyleSheets(AppsDiagnostics.Test t)
	{
		bool Asked(params string[] any) => !t.More.Intersect(any).Any();   // (none of these was named: all of them)
		string[] ids = Look.Premium ? new[] { "mac", "windows11", "native", "own" } : new[] { "windows81", "windows7" }, modes = { "dark", "light", "rest", "halloween", "christmas" };
		bool more = t.More.Contains("more");
		string scene = Path.Combine(t.Out, "scene.png");
		_sheetDesk = Scene(window: true);
		_sheetDesk.Freeze();
		SavePng(_sheetDesk, scene);
		_sheetScene = new byte[1920 * 1080 * 4];
		_sheetDesk.CopyPixels(_sheetScene, 1920 * 4, 0);
		FileDrives.Qa = new[] { new FileDrives.Drive("C:\\", "Windows", DriveType.Fixed, 500L << 30, 200L << 30, true), new FileDrives.Drive("D:\\", "Data", DriveType.Fixed, 2000L << 30, 900L << 30, false) };
		FileDrives.Read();
		Habits.QaOn = false;
		Win7StartMenu.QaWho = ("Alex", SheetFace());
		GlassBack.QaScreen = r => Crop(UnderPlace(r.Width, r.Height), r.Width, r.Height);
		StringBuilder parts = new StringBuilder();
		StartScreen? metro = null;
		if (!Look.Premium)
		{
			metro = new StartScreen(transitionDiagnostics: true) { Left = -6000.0, Top = -6000.0, ShowActivated = false, Topmost = false };
			metro.QaVaryTileColors();
		}
		try
		{
			foreach (string id in ids.Where(i => Asked(ids) || t.More.Contains(i)))
			{
				foreach (string mode in modes.Where(m => Asked(modes) || t.More.Contains(m)))
				{
					if (mode == "christmas" && id is not ("mac" or "windows81"))
					{
						continue;   // (the same way as the other season, only with other colours: once for each look)
					}
					foreach (double scale in new[] { 1.0, 1.5 })
					{
						if (!(Asked("100", "150") || t.More.Contains(scale == 1.0 ? "100" : "150")) || scale > 1.0 && (mode is not ("dark" or "light") || id is "native" or "own"))
						{
							continue;
						}
						long begun = System.Diagnostics.Stopwatch.GetTimestamp();
						_sheetScale = scale;
						_pieces.Clear();
						string name = $"{id}-{mode}-{(scale == 1.0 ? "100" : "150")}{(more ? "-more" : "")}";
						SheetDress(id, mode, scene);
						if (t.More.Contains("before"))
						{
							SettingsStore.DiagnosticsOverride!.MacDesign = MacTokens.BeforeId;
						}
						SheetSurfaces(t, id, metro, more);
						SheetPut(t, name, parts);
						t.Note($"     {name}: {_pieces.Count} surfaces, {System.Diagnostics.Stopwatch.GetElapsedTime(begun).TotalSeconds:0} s");
					}
				}
			}
		}
		finally
		{
			QaShot.Take = null;
			GlassBack.QaScreen = null;
			FileDrives.Qa = null;
			Habits.QaOn = null;
			Win7StartMenu.QaWho = null;
			ShellStyle.ForTest = FilesLook.ForTest = null;
			ActionCenter.QaMac = null;
			TaskbarTheme.DiagnosticsWallpaperPath = null;
			_pieces.Clear();
		}
		File.WriteAllText(Path.Combine(t.Out, "parts.txt"), parts.ToString());
	}

	private static AppSettings SheetSettings(string id)
	{
		AppSettings s = new AppSettings { ShellLook = Look.Premium ? Look.PremiumId : Look.ClassicId, IconSet = "", AppCards = true };
		string? profile = id switch { "mac" => ShellProfileIds.MacOS, "windows11" => ShellProfileIds.Windows11, "native" => ShellProfileIds.Native, "windows81" => ShellProfileIds.Windows81, "windows7" => ShellProfileIds.Windows7, _ => null };
		if (profile != null)
		{
			s = ShellProfileManager.BuildDefaultsForTest(profile, s).ApplyTo(s);
		}
		return s;
	}

	private static void SheetDress(string id, string mode, string scene)
	{
		AppSettings s = SheetSettings(id);
		if (mode is "rest" or "halloween" or "christmas")
		{
			SeasonPreset p = SeasonalTheme.Find(mode switch { "rest" => SeasonalTheme.Rest, "halloween" => SeasonalTheme.Halloween, _ => SeasonalTheme.Christmas })!;
			(s.StartBgMode, s.StartPattern, s.StartBgColor, s.StartAccentColor, s.SeasonalActive) = ("pattern", p.Pattern, p.Base, p.Accent, p.Id);
		}
		SettingsStore.DiagnosticsOverride = s;
		SeasonalTheme.DiagnosticsOwnsWallpaper = false;
		ShellStyle.ForTest = FilesLook.ForTest = null;
		ActionCenter.QaMac = ShellStyle.Mac;
		ShellTheme.ForceForTest(mode != "light");
		ShellTheme.SyncRest();
		DarkRest.Sync();
		TaskbarTheme.DiagnosticsWallpaperPath = scene;
		TaskbarTheme.Invalidate();
		TaskbarContextMenu.InvalidateTheme();
		GlassBack.Reload();
		TraySymbols.Reload();
	}

	private static void SheetSurfaces(AppsDiagnostics.Test t, string id, StartScreen? metro, bool more)
	{
		AppSettings s = SettingsStore.DiagnosticsOverride!;
		StyleKind kind = ShellStyle.Now;
		string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
		string[] exes = new[] { "explorer.exe", "System32\\notepad.exe", "System32\\mspaint.exe", "System32\\cmd.exe", "regedit.exe", "System32\\Taskmgr.exe", "System32\\charmap.exe" }.Select(n => Path.Combine(win, n)).Where(File.Exists).ToArray();
		string name = "";
		ImageSource? ground = null;
		Queue<string> next = new Queue<string>();   // (for what hands over more than one; one without a name is not wanted)
		QaShot.Take = (v, w, h) =>
		{
			string mine = next.Count > 0 ? next.Dequeue() : name;
			if (mine.Length > 0)
			{
				_pieces.Add(new Piece(mine, SheetTake(v, w, h), w, h, ground ?? Crop(UnderPlace((int)w, (int)h), (int)Math.Ceiling(w + 2.0 * SheetEdge), (int)Math.Ceiling(h + 2.0 * SheetEdge), (int)SheetEdge)));
			}
		};
		void As(string what, Action draw)
		{
			name = what;
			ground = null;
			next.Clear();
			try
			{
				draw();
			}
			catch (Exception ex)
			{
				t.Check(what, false, ex.ToString());
			}
		}
		void Put(string what, FrameworkElement e, double w = double.NaN, double h = double.NaN)
		{
			name = what;
			ground = null;
			if (e is RimBorder { Glass: false } pane)
			{
				pane.Glass = true;   // (in the shell it asks for its glass when it comes)
				pane.InvalidateVisual();   // (one that was laid out already would not be drawn again)
			}
			e.Measure(new Size(double.IsNaN(w) ? double.PositiveInfinity : w, double.IsNaN(h) ? double.PositiveInfinity : h));
			e.Arrange(new Rect(0.0, 0.0, double.IsNaN(w) ? e.DesiredSize.Width : w, double.IsNaN(h) ? e.DesiredSize.Height : h));
			e.UpdateLayout();
			QaShot.Take!(e, e.RenderSize.Width, e.RenderSize.Height);
		}
		// a window of ours over about what Windows' glass makes of a desktop
		void Window(string what, Window w, Action? then = null)
		{
			t.Show(w);
			then?.Invoke();
			w.UpdateLayout();
			name = what;
			ground = SheetWall();
			QaShot.Take!((Visual)w.Content, w.ActualWidth, w.ActualHeight);
			w.Close();
		}

		if (more)
		{
			SheetMore(t, new Laying(As, names => next = new Queue<string>(names), Put, Window), exes);
			QaShot.Take = null;
			return;
		}

		// ----- the bars, and what opens from them
		List<TaskbarWindow> bars = new List<TaskbarWindow>();
		if (id != "native")
		{
			void Bar(BarRole role, double high)
			{
				TaskbarWindow b = new TaskbarWindow(role) { Left = -4000.0, Top = -4000.0, Width = 1920.0, Height = high };
				b.Show();
				b.QaLookStrip(1920.0, exes, out _, out _);
				b.QaFront("Notepad");
				b.QaRedraw(1920.0, out _);
				FrameworkElement root = (FrameworkElement)b.Content;
				name = "bar-" + role.ToString().ToLowerInvariant();
				ground = Crop((0, b.BarEdge == "Top" ? 0 : 1080 - (int)root.ActualHeight), 1920, (int)root.ActualHeight);
				QaShot.Take!(root, 1920.0, root.ActualHeight);
				bars.Add(b);
			}
			if (ShellStyle.Mac)
			{
				As("bars", () => { Bar(BarRole.Menu, 28.0); Bar(BarRole.Dock, 70.0); });
				As("bar-one", () =>
				{
					s.BarsJoined = true;
					Bar(BarRole.One, 70.0);
					s.BarsJoined = false;
				});
			}
			else
			{
				As("bars", () => Bar(BarRole.Whole, 70.0));
			}
			TaskbarWindow bar = bars[^1];
			As("clock", () => bar.QaRenderClockCalendar("", FlyoutSample));
			As("volume", () => bar.QaRenderSoundFlyout("", probes: false));
			As("network", () => bar.QaRenderNetworkFlyout("", QaNetState, QaLocalNet, "203.0.113.42", 376.0, 444.0));
			As("group", () => bar.QaGroupPanel());
			if (ShellStyle.Mac)
			{
				As("behind-arrow", () => bar.QaBehindArrow(""));
			}
			As("preview", () =>
			{
				ThumbnailPreview preview = new ThumbnailPreview();
				FrameworkElement panel = preview.QaFill(new List<(nint, ImageSource?, string)> { (0, Round(Colors.White), "First window"), (0, Round(Colors.SteelBlue), "Second window") }, under: 0);
				preview.Content = null;
				Put("preview", new Border { Background = preview.Background, Child = panel, UseLayoutRounding = true });
			});
		}
		As("menu", () =>
		{
			ContextMenu menu = BuildQaContextMenu();
			TaskbarContextMenu.PrepareForInstantOpen(menu);
			QaShot.Take!(menu, menu.ActualWidth, menu.ActualHeight);
		});
		As("actioncenter", () => ActionCenter.QaRenderMetro("", ActionCenterQaDevice.Laptop, currentTheme: true, outputs: new List<AudioDevice> { new AudioDevice { Id = "a", Name = "Speakers (one)", IsDefault = true }, new AudioDevice { Id = "b", Name = "Headphones (two)" } }));

		// ----- Start
		if (kind == StyleKind.Windows81)
		{
			As("start", () => metro!.QaRenderSeason("", 1366.0, 768.0));
			As("start-all", () => metro!.QaRenderSeason("", 1366.0, 768.0, allApps: true));
		}
		else
		{
			List<AppEntry> apps = new[] { ("File Explorer", 0), ("Notepad", 1), ("Paint", 2), ("Command Prompt", 3), ("Registry Editor", 4), ("Task Manager", 5), ("Character Map", 6), ("Accounts", 1), ("Birds", 2), ("Camera", 6), ("Deliveries", 3), ("Ελληνικά", 1), ("Garden", 2), ("House plans", 4), ("Journal", 1), ("Kitchen", 2) }
				.Where(a => a.Item2 < exes.Length).Select((a, i) => new AppEntry { Name = a.Item1, LaunchPath = exes[a.Item2] + (i > 6 ? "?" + i : ""), Icon = AppInventory.LoadIcon(exes[a.Item2], 48), TileBrush = Brushes.Transparent }).ToList();
			foreach (string view in new[] { "main", "all", "search" })
			{
				As("start-" + view, () => new Win7StartMenu(() => apps, delegate { }).QaLook(view));
			}
		}

		// ----- cards in the middle of the screen
		foreach ((string what, string sign, int pct, bool muted) in new[] { ("Speakers", "s351", 62, false), ("Brightness", "sun", 35, false), ("Headphones", "blackshark", 0, true) })
		{
			As("level-" + what, () => Put("level-" + what, new LevelCard().QaCard(what, sign, pct, muted)));
		}
		SoundNow.Take("Speakers", "speakers");
		As("osd", () => new OsdWindow().QaRenderCard(""));
		As("mode-break", () => Put("mode-break", ModeCard.QaCard(new WorkModes.Word('\uEC32', "Take a break", "5 min, back at 10:30", End: true, Skip: true))));
		As("mode-over", () => Put("mode-over", ModeCard.QaCard(new WorkModes.Word('\uE7BE', "Study is over", "1 h 25 min"))));
		As("switcher", () => Put("switcher", SwitchPanel.QaCard(exes.Select((e, i) =>
		{
			SwitchPanel.App a = new SwitchPanel.App { Name = Path.GetFileNameWithoutExtension(e), Icon = AppInventory.LoadIcon(e) };
			for (int k = 0; k < (i == 1 ? 3 : 1); k++)
			{
				a.Windows.Add((i * 10 + k + 1, "Window " + k));
			}
			return a;
		}).ToList(), 1, 1692.0)));

		// ----- windows
		As("settings", () =>
		{
			PcSettingsWindow hub = new PcSettingsWindow(null!) { Left = -6000.0, Top = -6000.0, ShowActivated = false, ShowInTaskbar = false };
			ground = SheetWall();
			foreach (string page in new[] { "taskbar", "start" })
			{
				name = "settings-" + page;
				hub.QaRender("", page, 1100.0, 760.0);
			}
			hub.Close();
		});
		bool glass = kind is StyleKind.Mac or StyleKind.Windows11 or StyleKind.Windows7;
		FilesLook.ForTest = kind;
		WindowGlass.Qa = kind == StyleKind.Mac;
		try
		{
			string folder = Path.Combine(win, "Web", "Screen");   // (six pictures of Windows itself, the same on every day)
			foreach (FileView view in new[] { FileView.Details, FileView.Icons })
			{
				As("files-" + view, () =>
				{
					FilesKept.Set("view", new FileManner(view, 96, FileSort.Name, false, FileGroup.None).Text);
					FilesKept.Set("details", "0");
					FilesWindow f = new FilesWindow(folder, null, 0L, kind, glass) { Width = 1100.0, Height = 560.0 };
					Window("files-" + view, f, () =>
					{
						// (all six are wide; the sign of their kind, which stands there first, is square)
						t.Check("pictures of files", t.Until(() => f.QaList.Data.All.Length > 3 && f.QaList.Data.All.All(e => e.Picture is BitmapSource p && p.PixelWidth * 5 > p.PixelHeight * 6 && (view != FileView.Icons || Math.Max(p.PixelWidth, p.PixelHeight) >= 90)), 9000));
						f.QaList.Pick("img102.jpg", show: true);
						t.Rest(450);
						// (a list without the keys, and a window that is not the one in front, have quieter colours)
						t.Check("keys of files", t.Until(() =>
						{
							if (!f.QaList.HasKeys || !f.IsActive)
							{
								f.QaList.TakeKeys();
							}
							return f.QaList.HasKeys && f.IsActive;
						}, 2000));
					});
				});
			}
			As("question", () => Window("question", new AskWindow("Rename", "", "OK", "Cancel", "New name", "holiday.jpg", 7)));
			As("calculator", () => Window("calculator", CalcWindow.ForTest(kind, glass)));
		}
		finally
		{
			WindowGlass.Qa = false;
			FilesLook.ForTest = null;
		}

		As("widgets", () => Put("widgets", SheetWidgets()));
		QaShot.Take = null;
		foreach (TaskbarWindow b in bars)
		{
			b.Close();
		}
	}

	// Every kind of card in its smallest size, on the picture of the desktop.
	private static FrameworkElement SheetWidgets()
	{
		WidgetTone tone = WidgetTone.Now();
		BitmapSource? glass = tone.Glassy ? GlassBack.ForDesktop(new System.Drawing.Rectangle(0, 0, 1920, 1080), tone.Body, GlassBack.GlassId, TaskbarTheme.DiagnosticsWallpaperPath!) : null;
		Canvas desk = new Canvas { Width = 1920.0, Background = new ImageBrush(_sheetDesk) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0.0, 0.0, 1920.0, 640.0), Stretch = Stretch.Fill } };
		double x = 16.0, y = 16.0, row = 0.0;
		foreach (WidgetKind k in WidgetKind.All)
		{
			string size = k.Sizes.Contains('S') ? "S" : k.Sizes.Substring(0, 1);
			(double w, double h) = Widgets.SizeOf(size, k);
			if (x + w > 1904.0)
			{
				(x, y, row) = (16.0, y + row + 12.0, 0.0);
			}
			WidgetCard card = WidgetGallery.Card(k, size, tone);
			card.SetGlass(glass, new Rect(x / 8.0, y / 8.0, w / 8.0, h / 8.0));
			Canvas.SetLeft(card, x - WidgetCard.Shade);
			Canvas.SetTop(card, y - WidgetCard.Shade);
			desk.Children.Add(card);
			(x, row) = (x + w + 12.0, Math.Max(row, h));
		}
		desk.Height = y + row + 16.0;
		((ImageBrush)desk.Background).Viewbox = new Rect(0.0, 0.0, 1920.0, desk.Height);
		return desk;
	}

	// ----- taking and laying out

	// A surface as it stands; for another size it is laid out again with the pixels of that size, and then put back.
	private static BitmapSource SheetTake(Visual v, double w, double h)
	{
		void Lay(double scale)
		{
			DependencyObject top = v;
			while (VisualTreeHelper.GetParent(top) is DependencyObject up)
			{
				top = up;
			}
			VisualTreeHelper.SetRootDpi((Visual)top, new DpiScale(scale, scale));
			void Again(DependencyObject at)
			{
				(at as UIElement)?.InvalidateMeasure();
				(at as UIElement)?.InvalidateArrange();
				(at as UIElement)?.InvalidateVisual();
				for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
				{
					Again(VisualTreeHelper.GetChild(at, i));
				}
			}
			Again(top);
			if (v is FrameworkElement e)
			{
				if (top is not Window)
				{
					e.Measure(new Size(w, h));
					e.Arrange(new Rect(0.0, 0.0, w, h));
				}
				e.UpdateLayout();
			}
		}
		if (_sheetScale != 1.0)
		{
			Lay(_sheetScale);
		}
		// (while the render thread draws the windows of the test, a letter here and there comes out a shade otherwise)
		FilesDiagnostics.Drawn();
		RenderTargetBitmap r = new RenderTargetBitmap((int)Math.Ceiling(Math.Max(1.0, w) * _sheetScale), (int)Math.Ceiling(Math.Max(1.0, h) * _sheetScale), 96.0 * _sheetScale, 96.0 * _sheetScale, PixelFormats.Pbgra32);
		r.Render(v);
		r.Freeze();
		if (_sheetScale != 1.0)
		{
			Lay(1.0);
		}
		return r;
	}

	// Where on the desktop a panel of this size opens, so its glass and what lies round it are of one place.
	private static (int X, int Y) UnderPlace(int w, int h) => w > 500 ? (Math.Max(0, (1920 - w) / 2), Math.Max(0, 1014 - h)) : w is > 360 and < 392 ? (1920 - 376 - 6, Math.Max(0, 1014 - h)) : (700, 200);

	private static BitmapSource Crop((int X, int Y) at, int w, int h, int edge = 0)
	{
		byte[] part = new byte[w * h * 4];
		for (int i = 0; i < h; i++)
		{
			int y = Math.Clamp(at.Y - edge + i, 0, 1079);
			for (int k = 0; k < w; k++)
			{
				Buffer.BlockCopy(_sheetScene, (y * 1920 + Math.Clamp(at.X - edge + k, 0, 1919)) * 4, part, (i * w + k) * 4, 4);
			}
		}
		BitmapSource b = BitmapSource.Create(w, h, 96.0, 96.0, PixelFormats.Bgr32, null, part, w * 4);
		b.Freeze();
		return b;
	}

	private static ImageSource SheetWall()
	{
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext d = v.RenderOpen())
		{
			d.DrawRectangle(ShellTheme.IsDark ? new LinearGradientBrush(Color.FromRgb(0x3A, 0x2C, 0x26), Color.FromRgb(0x1D, 0x22, 0x2C), 20.0) : new LinearGradientBrush(Color.FromRgb(0xF3, 0xDD, 0xC8), Color.FromRgb(0xC9, 0xDC, 0xF0), 20.0), null, new Rect(0.0, 0.0, 400.0, 300.0));
		}
		BitmapSource b = Render(v, 400, 300);
		b.Freeze();
		return b;
	}

	private static ImageSource SheetFace()
	{
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext d = v.RenderOpen())
		{
			d.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xF2, 0x9B, 0x38), Color.FromRgb(0x6E, 0x4A, 0x6A), 45.0), null, new Rect(0.0, 0.0, 208.0, 208.0));
			d.DrawEllipse(new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)), null, new Point(104.0, 84.0), 44.0, 44.0);
		}
		BitmapSource b = Render(v, 208, 208);
		b.Freeze();
		return b;
	}

	// The pieces in rows, the tall ones first; each on what lies behind it, its name above it.
	private static void SheetPut(AppsDiagnostics.Test t, string name, StringBuilder parts)
	{
		double x = SheetGap, y = SheetGap, row = 0.0;
		List<(Piece P, double X, double Y)> at = new List<(Piece, double, double)>();
		foreach (Piece p in _pieces.OrderByDescending(p => p.W >= 1900.0 ? 9000.0 - p.H : p.H).ThenBy(p => p.Name, StringComparer.Ordinal))
		{
			double w = p.W + 2.0 * SheetEdge, h = p.H + 2.0 * SheetEdge + 18.0;
			if (x + w > SheetWide && x > SheetGap)
			{
				(x, y, row) = (SheetGap, y + row + SheetGap, 0.0);
			}
			at.Add((p, Math.Round(x / 2.0) * 2.0, Math.Round(y / 2.0) * 2.0));
			(x, row) = (x + w + SheetGap, Math.Max(row, h));
		}
		double high = Math.Ceiling((y + row + SheetGap) / 2.0) * 2.0;
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext d = v.RenderOpen())
		{
			d.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), null, new Rect(0.0, 0.0, SheetWide, high));
			foreach ((Piece p, double left, double top) in at)
			{
				Label(d, p.Name, left, top, 12.0);
			}
		}
		// Each is put together by itself and copied, so the same surface has the same pixels wherever it stands on the sheet.
		WriteableBitmap sheet = new WriteableBitmap(Render(v, (int)SheetWide, (int)high, _sheetScale));
		foreach ((Piece p, double left, double top) in at)
		{
			double w = Math.Ceiling(p.W) + 2.0 * SheetEdge, h = Math.Ceiling(p.H) + 2.0 * SheetEdge;
			DrawingVisual one = new DrawingVisual();
			using (DrawingContext d = one.RenderOpen())
			{
				d.DrawImage(p.Ground, new Rect(0.0, 0.0, w, h));
				d.DrawImage(p.Picture, new Rect(SheetEdge, SheetEdge, p.Picture.PixelWidth / _sheetScale, p.Picture.PixelHeight / _sheetScale));
			}
			BitmapSource made = Render(one, (int)w, (int)h, _sheetScale);
			byte[] pixels = new byte[made.PixelWidth * made.PixelHeight * 4];
			made.CopyPixels(pixels, made.PixelWidth * 4, 0);
			Int32Rect to = new Int32Rect((int)(left * _sheetScale), (int)((top + 18.0) * _sheetScale), made.PixelWidth, made.PixelHeight);
			sheet.WritePixels(to, pixels, made.PixelWidth * 4, 0);
			parts.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"{name}.png\t{p.Name}\t{to.X}\t{to.Y}\t{to.Width}\t{to.Height}");
		}
		t.Save(sheet, name);
	}
}

public partial class TaskbarWindow
{
	// The panel of a group of pins, with the first apps of this bar; the mouse is over the first row.
	internal void QaGroupPanel()
	{
		GroupTile group = new GroupTile { Name = "Tools" };
		group.Members.AddRange(_pinItems.OfType<PinnedTile>().Take(4));
		Border panel = BuildGroupFlyout(group, null);
		panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
		panel.Arrange(new Rect(panel.DesiredSize));
		panel.UpdateLayout();
		if (((panel.Child as StackPanel)?.Children.OfType<Button>() ?? Enumerable.Empty<Button>()).FirstOrDefault() is Button first)
		{
			PretendMouseOver(first);
		}
		RenderDetached(panel, null, "");
	}
}
