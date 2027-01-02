#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Rectangle = System.Drawing.Rectangle;

namespace Win81Layer;

// Part of --widgettest: what eight cards cost, and pictures of every kind in every style.
internal static class WidgetDiagnostics
{
	private static readonly (string Kind, string Size)[] Eight = { ("clock", "S"), ("calendar", "S"), ("weather", "M"), ("music", "M"), ("system", "M"), ("drives", "M"), ("notes", "M"), ("slack", "L") };

	private static (long Private, long Heap) Memory()
	{
		for (int i = 0; i < 2; i++)
		{
			GC.Collect(2, GCCollectionMode.Forced, true, true);
			GC.WaitForPendingFinalizers();
		}
		using Process p = Process.GetCurrentProcess();
		return (p.PrivateMemorySize64, GC.GetTotalMemory(false));
	}

	private static void Rest(int ms)
	{
		DispatcherFrame f = new DispatcherFrame();
		DispatcherTimer t = new DispatcherTimer(TimeSpan.FromMilliseconds(ms), DispatcherPriority.Background, delegate { f.Continue = false; }, Dispatcher.CurrentDispatcher);
		Dispatcher.PushFrame(f);
		t.Stop();
	}

	// Eight cards of the usual kinds, opened one after the other off the screen: time until the last one stands there, memory they
	// hold, what comes back when they are closed, and what the program does while they only stand there.
	internal static string Cost(WidgetTone tone, BitmapSource? glass, out double busy)
	{
		List<string> says = new List<string>();
		busy = 0.0;
		// (what the pictures before this took is given back first, so it is not counted here)
		long last = long.MaxValue;
		for (int i = 0; i < 12; i++)
		{
			long now = Memory().Private;
			if (Math.Abs(last - now) < 300000)
			{
				break;
			}
			last = now;
			Rest(400);
		}
		for (int round = 0; round < 4; round++)
		{
			(long p0, long h0) = Memory();
			Stopwatch sw = Stopwatch.StartNew();
			List<WidgetWindow> open = new List<WidgetWindow>();
			int at = 0;
			foreach ((string kind, string size) in Eight)
			{
				WidgetWindow w = new WidgetWindow(new WidgetItem { Kind = kind, Size = size, Screen = "none" }, tone);
				(double wide, double high) = Widgets.SizeOf(size);
				w.Put(new Rectangle(-9000 + 400 * at++, -9000, (int)wide, (int)high));
				w.Glass(glass);
				w.Appear(false);
				open.Add(w);
			}
			Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Loaded, (Action)delegate { });
			double ms = sw.Elapsed.TotalMilliseconds;
			Rest(700);
			(long p1, long h1) = Memory();
			string what = "";
			if (round == 3)
			{
				(busy, what) = QuietCount.During(600, 1500);
			}
			foreach (WidgetWindow w in open)
			{
				w.Leave(false);
			}
			open.Clear();
			Rest(200);
			(long p2, long h2) = Memory();
			double M(long b) => b / 1048576.0;
			says.Add($"{ms:0} ms, private {M(p1 - p0):+0.0;-0.0} MB then {M(p2 - p1):+0.0;-0.0}, heap {M(h1 - h0):+0.00;-0.00} then {M(h2 - h1):+0.00;-0.00}" + (what.Length > 0 ? " | at rest " + busy.ToString("0.0") + " a second: " + what : ""));
		}
		return string.Join(" || ", says);
	}

	// ----- pictures: every kind in every size, in the four styles, dark and light; one large sheet for each

	private const double Wide = 352.0, High = 708.0, Zoom = 1.1;

	private const int Across = 6;

	internal static void Sheets(string outDir, string scene, BitmapSource picture, Action<BitmapSource, string> save, Func<WidgetCard, double, double, string?> overflow, Action<string, bool, string> check)
	{
		List<string> wrong = new List<string>();
		Rectangle screen = new Rectangle(0, 0, 1920, 1080);
		foreach (StyleKind style in Enum.GetValues<StyleKind>())
		{
			foreach (bool dark in new[] { true, false })
			{
				Dress(style, dark);
				WidgetTone tone = WidgetTone.Now();
				BitmapSource? glass = tone.Glassy ? GlassBack.ForDesktop(screen, tone.Body, GlassBack.GlassId, scene) : null;
				int rows = (WidgetKind.All.Length + Across - 1) / Across;
				Canvas desk = new Canvas { Width = Across * Wide + 12.0, Height = rows * High };
				for (int i = 0; i < WidgetKind.All.Length; i++)
				{
					WidgetKind k = WidgetKind.All[i];
					double left = 12.0 + i % Across * Wide, top = i / Across * High;
					if (i % Across == 0)
					{
						System.Windows.Shapes.Rectangle ground = new System.Windows.Shapes.Rectangle { Width = desk.Width, Height = High, Fill = new ImageBrush(picture) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0.0, 200.0, desk.Width / Zoom, High / Zoom), Stretch = Stretch.Fill } };
						Canvas.SetTop(ground, top);
						desk.Children.Add(ground);
					}
					double y = 8.0;
					foreach (string size in new[] { "S", "M", "L" }.Where(z => k.Sizes.Contains(z, StringComparison.Ordinal)))
					{
						(double w, double h) = Widgets.SizeOf(size, k);
						WidgetCard card = WidgetGallery.Card(k, size, tone);
						card.SetGlass(glass, new Rect(left / Zoom / 8.0, (200.0 + y / Zoom) / 8.0, w / Zoom / 8.0, h / Zoom / 8.0));
						Canvas.SetLeft(card, left - WidgetCard.Shade);
						Canvas.SetTop(card, top + y - WidgetCard.Shade);
						desk.Children.Add(card);
						card.Measure(new Size(card.Width, card.Height));
						card.Arrange(new Rect(0.0, 0.0, card.Width, card.Height));
						card.UpdateLayout();
						if (overflow(card, w, h) is string over)
						{
							wrong.Add(style + (dark ? " dark " : " light ") + k.Id + " " + size + ": " + over);
						}
						y += h + 12.0;
					}
				}
				save(Shot(desk, desk.Width, desk.Height), Path.Combine(outDir, "sheet-" + style + (dark ? "-dark.png" : "-light.png")));
			}
		}
		check("cards-fit", wrong.Count == 0, wrong.Count + ": " + string.Join(" | ", wrong.Take(30)));
	}

	internal static void Dress(StyleKind? style, bool dark)
	{
		ShellStyle.ForTest = style;
		SettingsStore.DiagnosticsOverride!.SeasonalActive = dark ? "rest" : "";
		ShellTheme.ForceForTest(dark);
		DarkRest.Sync();
	}

	private static BitmapSource Shot(FrameworkElement part, double w, double h)
	{
		part.Measure(new Size(w, h));
		part.Arrange(new Rect(0.0, 0.0, w, h));
		part.UpdateLayout();
		RenderTargetBitmap b = new RenderTargetBitmap((int)Math.Ceiling(w), (int)Math.Ceiling(h), 96.0, 96.0, PixelFormats.Pbgra32);
		b.Render(part);
		b.Freeze();
		return b;
	}

	// ----- what the cards do: another style while they stand there, the pointer over them, a press, a Mac's quiet, something new

	internal static void Behaviour(string outDir, BitmapSource picture, Action<BitmapSource, string> save, Action<string, bool, string> check)
	{
		StyleKind[] styles = Enum.GetValues<StyleKind>();
		// digits of one width, so a number does not jump
		List<string> uneven = new List<string>();
		foreach (StyleKind style in styles)
		{
			WidgetTone t = WidgetTone.Of(style, true);
			foreach (FontFamily f in new[] { t.Words, t.Figures })
			{
				double[] wide = Enumerable.Range(0, 10).Select(d =>
				{
					TextBlock b = WidgetView.Even(new TextBlock { Text = new string((char)('0' + d), 10), FontFamily = f, FontSize = 40.0 });
					b.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
					return b.DesiredSize.Width;
				}).ToArray();
				if (wide.Max() - wide.Min() > 0.5)
				{
					uneven.Add(style + " " + f.Source + " " + wide.Min().ToString("0") + ".." + wide.Max().ToString("0"));
				}
			}
		}
		check("digits-even", uneven.Count == 0, string.Join(", ", uneven));
		// one window through all styles: its place, its text and its choices stay
		WidgetItem item = new WidgetItem { Kind = "notes", Size = "M", Screen = "none" };
		item.Set["text"] = "stays";
		WidgetWindow w = new WidgetWindow(item, WidgetTone.Of(StyleKind.Mac, true));
		w.Put(new Rectangle(-9000, -9000, 340, 164));
		bool calm = Motion.CalmOverride;
		Motion.CalmOverride = false;   // (Dark rest moves less: here it is seen how things move in every look)
		w.Appear(false);
		Rest(300);
		List<string> seen = new List<string>();
		foreach (StyleKind style in styles)
		{
			w.Rebuild(WidgetTone.Of(style, false));
			w.Card.UpdateLayout();
			TextBox? field = Inside(w.Card).OfType<TextBox>().SingleOrDefault();
			seen.Add(w.Card.Tone.Style + ":" + field?.Text + ":" + w.Card.Tone.Shape);
		}
		check("style-changes", seen.SequenceEqual(new[] { "Mac:stays:Pane", "Windows11:stays:Pane", "Windows81:stays:Tile", "Windows7:stays:Note" }) && w.Left < -8000.0, string.Join(" ", seen));
		check("flat-waits-for-no-glass", WidgetWindow.WaitsFor(WidgetTone.Of(StyleKind.Mac, true), false, true) && !WidgetWindow.WaitsFor(WidgetTone.Of(StyleKind.Windows81, true), false, true) && !WidgetWindow.WaitsFor(WidgetTone.Of(StyleKind.Windows7, true), false, true) && !w.Waits && w.Card.Opacity == 1.0, $"waits {w.Waits}, opacity {w.Card.Opacity:0.0}");
		check("tone-same", WidgetTone.Of(StyleKind.Mac, true).Same(WidgetTone.Of(StyleKind.Mac, true)) && !WidgetTone.Of(StyleKind.Mac, true).Same(WidgetTone.Of(StyleKind.Mac, false)) && !WidgetTone.Of(StyleKind.Mac, true).Same(WidgetTone.Of(StyleKind.Windows7, true)), "");
		// a press, and what is left of it
		bool motion = Motion.Enabled;
		w.Rebuild(WidgetTone.Of(StyleKind.Windows81, true));
		w.Card.Press(new Point(20.0, 20.0));
		Rest(260);
		double down = (w.Card.RenderTransform as MatrixTransform)?.Matrix.M11 ?? 1.0;
		w.Card.Press(null);
		Rest(700);
		check("press", (!motion || down is < 0.985 and > 0.95) && (w.Card.RenderTransform == null || w.Card.RenderTransform == Transform.Identity), $"down {down:0.000}, after: {w.Card.RenderTransform?.GetType().Name ?? "none"}, motion {motion}");
		// something new on a tile: the old content leaves, the new one comes, nothing stays behind
		WidgetStage stage = w.View.Stage!;
		int moves = WidgetStage.Moves;
		stage.Change(delegate { }, slides: true);
		int during = stage.Children.Count;
		Rest(900);
		check("tile-slides", (!motion || (WidgetStage.Moves == moves + 1 && during == 2)) && stage.Children.Count == 1 && !stage.ClipToBounds, $"{during} then {stage.Children.Count}");
		w.Leave(false);
		Rest(300);
		Motion.CalmOverride = calm;
		// a Mac's card is quiet, and comes back as it was
		WidgetTone mac = WidgetTone.Of(StyleKind.Mac, true).For(WidgetKind.Find("calendar")!, "S");
		Color full = ((SolidColorBrush)mac.Sign).Color;
		mac.Quiet(1.0);
		Color grey = ((SolidColorBrush)mac.Sign).Color;
		mac.Quiet(0.0);
		static int Spread(Color c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));
		check("mac-quiet", Spread(grey) < Spread(full) / 3 && ((SolidColorBrush)mac.Sign).Color == full, $"{full} {grey}");
		// the pointer over a card, in the four styles
		Canvas desk = new Canvas { Width = 4.0 * 380.0, Height = 4.0 * 200.0 };
		desk.Children.Add(new System.Windows.Shapes.Rectangle { Width = desk.Width, Height = desk.Height, Fill = new ImageBrush(picture) { Stretch = Stretch.UniformToFill } });
		for (int i = 0; i < 8; i++)
		{
			WidgetWindow over = new WidgetWindow(new WidgetItem { Kind = i < 4 ? "calendar" : "notes", Size = "M", Screen = "none" }, WidgetTone.Of(styles[i % 4], i < 4));
			FrameworkElement all = (FrameworkElement)over.Content;
			over.Content = null;
			over.QaOver();
			(all.Width, all.Height) = (360.0, 184.0);
			Canvas.SetLeft(all, 10.0 + i % 4 * 380.0);
			Canvas.SetTop(all, 8.0 + i / 4 * 200.0);
			desk.Children.Add(all);
			over.Close();
		}
		// a Mac's cards as they are, and quiet while the user works in a window
		for (int i = 0; i < 4; i++)
		{
			WidgetCard c = WidgetGallery.Card(WidgetKind.Find(i < 2 ? "system" : "weather")!, "M", WidgetTone.Of(StyleKind.Mac, i < 2));
			if (i % 2 == 1)
			{
				WidgetWindow.Quiet(c, 1.0);
			}
			Canvas.SetLeft(c, 10.0 + i * 380.0);
			Canvas.SetTop(c, 408.0);
			desk.Children.Add(c);
		}
		// high contrast: the system's own colours, lines instead of light and shade
		WidgetTone.QaContrast = true;
		for (int i = 0; i < 4; i++)
		{
			WidgetCard c = WidgetGallery.Card(WidgetKind.Find(new[] { "clock", "system", "drives", "calendar" }[i])!, "M", WidgetTone.Of(styles[i], false));
			Canvas.SetLeft(c, 10.0 + i * 380.0);
			Canvas.SetTop(c, 608.0);
			desk.Children.Add(c);
		}
		WidgetTone.QaContrast = false;
		save(Shot(desk, desk.Width, desk.Height), Path.Combine(outDir, "over.png"));
	}

	private static IEnumerable<DependencyObject> Inside(DependencyObject of) => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(of)).Select(i => VisualTreeHelper.GetChild(of, i)).SelectMany(c => Inside(c).Prepend(c));

	// ----- the gallery, in the four styles

	internal static void Galleries(string outDir, Action<BitmapSource, string> save, Action<string, bool, string> check)
	{
		StyleKind[] styles = Enum.GetValues<StyleKind>();
		DrawingVisual v = new DrawingVisual();
		string[] kinds = { "clock", "music", "calendar", "system", "weather", "search", "world", "notes" };
		bool found = true;
		using (DrawingContext dc = v.RenderOpen())
		{
			for (int i = 0; i < 8; i++)
			{
				Dress(styles[i % 4], i < 4);
				WidgetGallery g = new WidgetGallery(System.Windows.Forms.Screen.PrimaryScreen!);
				if (i == 5)
				{
					g.Find("the web");   // (finds the search card by what it does)
				}
				else
				{
					g.Pick(WidgetKind.Find(kinds[i])!);
				}
				FrameworkElement content = (FrameworkElement)g.Content;
				g.Content = null;
				BitmapSource shot = SnapSurface.Picture(content, g.Background, WidgetGallery.WideDip, WidgetGallery.HighDip);
				found &= i != 5 || Inside(content).OfType<RadioButton>().Where(b => b.Visibility == Visibility.Visible).Select(b => ((WidgetKind)b.Tag).Id).Contains("search");
				dc.DrawImage(shot, new Rect(i % 4 * (WidgetGallery.WideDip + 16.0), i / 4 * (WidgetGallery.HighDip + 16.0), shot.PixelWidth, shot.PixelHeight));
				g.Close();
			}
		}
		RenderTargetBitmap sheet = new RenderTargetBitmap((int)(4.0 * (WidgetGallery.WideDip + 16.0)), (int)(2.0 * (WidgetGallery.HighDip + 16.0)), 96.0, 96.0, PixelFormats.Pbgra32);
		sheet.Render(v);
		save(sheet, Path.Combine(outDir, "gallery.png"));
		check("gallery", found, "");
	}

	// Whose window is in front: a user who changes windows during the test is not a card that took the keyboard.
	internal static bool OursInFront()
	{
		GetWindowThreadProcessId(GetForegroundWindow(), out uint of);
		return of == (uint)Environment.ProcessId;
	}

	internal static string Front() => OursInFront() ? "a window of this test is in front" : "a window of another program is in front";

	[System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetForegroundWindow();

	[System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
}
