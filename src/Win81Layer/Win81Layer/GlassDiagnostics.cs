#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Rectangle = System.Drawing.Rectangle;

namespace Win81Layer;

// --appstest <folder> glass [folder with pictures]: the glass of the macOS style (GlassPane) over pictures, windows and text. What its
// letters can be read against, what it costs, what stays in memory, when it is plain. Numbers first, then a few sheets to look at.
internal static class GlassDiagnostics
{
	private static AppSettings Dress(bool dark, bool before = false)
	{
		AppSettings s = new AppSettings { ShellLook = Look.PremiumId, IconSet = "", AppCards = true };
		s = ShellProfileManager.BuildDefaultsForTest(ShellProfileIds.MacOS, s).ApplyTo(s);
		s.MacDesign = before ? MacTokens.BeforeId : MacTokens.NewId;
		SettingsStore.DiagnosticsOverride = s;
		ShellStyle.ForTest = null;
		ShellTheme.ForceForTest(dark);
		ShellTheme.SyncRest();
		DarkRest.Sync();
		return s;
	}

	private static BitmapSource Draw(int w, int h, double k, Action<DrawingContext> what)
	{
		DrawingVisual v = new DrawingVisual();
		RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
		using (DrawingContext dc = v.RenderOpen())
		{
			what(dc);
		}
		RenderTargetBitmap r = new RenderTargetBitmap((int)Math.Round(w * k), (int)Math.Round(h * k), 96.0 * k, 96.0 * k, PixelFormats.Pbgra32);
		r.Render(v);
		r.Freeze();
		return r;
	}

	private static BitmapSource Busy(Color paper, Color ink) => Draw(640, 420, 1.0, dc =>
	{
		dc.DrawRectangle(new SolidColorBrush(paper), null, new Rect(0.0, 0.0, 640.0, 420.0));
		for (int i = 0; i < 24; i++)
		{
			dc.DrawText(new FormattedText("Letters behind the pane, as small and as many as in any window full of text 0123456789", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 14.0, new SolidColorBrush(ink), 1.0), new Point(12.0 - i % 3 * 9.0, 4.0 + i * 18.0));
		}
		dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1A, 0x73, 0xE8)), null, new Rect(330.0, 90.0, 120.0, 70.0));
		dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35)), null, new Rect(90.0, 250.0, 90.0, 90.0));
	});

	private static BitmapSource Plain(Color c) => Draw(640, 420, 1.0, dc => dc.DrawRectangle(new SolidColorBrush(c), null, new Rect(0.0, 0.0, 640.0, 420.0)));

	// A window edge in the middle: one half of it white and the other dark.
	private static BitmapSource Halves() => Draw(640, 420, 1.0, dc =>
	{
		dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x12, 0x12, 0x14)), null, new Rect(0.0, 0.0, 640.0, 420.0));
		dc.DrawRectangle(Brushes.White, null, new Rect(200.0, 120.0, 440.0, 300.0));
	});

	private static List<(string Name, BitmapSource Picture)> Backs(string? folder)
	{
		List<(string, BitmapSource)> l = new List<(string, BitmapSource)>
		{
			("white", Plain(Colors.White)), ("black", Plain(Colors.Black)), ("dark-window", Plain(Color.FromRgb(0x1F, 0x1F, 0x1F))), ("grey", Plain(Color.FromRgb(0x80, 0x80, 0x80))), ("yellow", Plain(Colors.Yellow)), ("blue", Plain(Colors.Blue)),
			("text-on-white", Busy(Colors.White, Color.FromRgb(0x20, 0x20, 0x20))), ("text-on-dark", Busy(Color.FromRgb(0x1E, 0x1E, 0x1E), Color.FromRgb(0xE6, 0xE6, 0xE6))), ("window-edge", Halves())
		};
		if (folder != null && Directory.Exists(folder))
		{
			foreach (string file in Directory.GetFiles(folder, "*.jpg").OrderBy(f => f, StringComparer.Ordinal))
			{
				BitmapImage b = new BitmapImage();
				b.BeginInit();
				b.CacheOption = BitmapCacheOption.OnLoad;
				b.DecodePixelWidth = 1920;
				b.UriSource = new Uri(file);
				b.EndInit();
				b.Freeze();
				l.Add((Path.GetFileNameWithoutExtension(file), b));
			}
		}
		return l;
	}

	private static BitmapSource Part(BitmapSource of, double x, double y, double w, double h, double k)
	{
		// (a picture of a desktop: its middle, drawn at the size it has on a screen)
		double ox = Math.Max(0.0, (of.PixelWidth - 640.0) * 0.5), oy = Math.Max(0.0, (of.PixelHeight - 420.0) * 0.55);
		return Draw((int)Math.Round(w), (int)Math.Round(h), k, dc => dc.DrawImage(of, new Rect(-ox - x, -oy - y, of.PixelWidth, of.PixelHeight)));
	}

	private static double Contrast(Color ink, double light) => light > Win7Light(ink) ? (light + 0.05) / (Win7Light(ink) + 0.05) : (Win7Light(ink) + 0.05) / (light + 0.05);

	private static double Win7Light(Color c) => GlassBack.Light(c.R, c.G, c.B);

	// The darkest and the lightest pixel further in than the lens, and the average.
	private static (double Low, double High, double Mean) Span(BitmapSource b, int edge)
	{
		byte[] px = new byte[b.PixelWidth * b.PixelHeight * 4];
		b.CopyPixels(px, b.PixelWidth * 4, 0);
		(double low, double high, double sum, int n) = (9.0, -1.0, 0.0, 0);
		for (int y = edge; y < b.PixelHeight - edge; y++)
		{
			for (int x = edge; x < b.PixelWidth - edge; x++)
			{
				int i = (y * b.PixelWidth + x) * 4;
				double l = GlassBack.Light(px[i + 2], px[i + 1], px[i]);
				(low, high, sum, n) = (Math.Min(low, l), Math.Max(high, l), sum + l, n + 1);
			}
		}
		return (low, high, sum / n);
	}

	// ----- a menu, a card and a bar, as they stand on a screen

	private static FrameworkElement Rows(MacSet t, double w)
	{
		StackPanel s = new StackPanel();
		TextBlock Say(string text, MacFont f, Brush ink, Thickness at)
		{
			TextBlock b = new TextBlock { Text = text, Foreground = ink, Margin = at, TextTrimming = TextTrimming.CharacterEllipsis };
			f.On(b);
			return b;
		}
		s.Children.Add(Say("Downloads", t.TextTitle, t.Ink, new Thickness(8.0, 4.0, 8.0, 0.0)));
		s.Children.Add(Say("12 files, the newest from today", t.TextNote, t.Ink2, new Thickness(8.0, 0.0, 8.0, 8.0)));
		foreach ((string name, int how) in new[] { ("Open", 0), ("Show in folder", 2), ("Rename", 0), ("-", 0), ("Move to the bin", 0), ("Share", 1) })
		{
			if (name == "-")
			{
				s.Children.Add(new Border { Height = 1.0, Margin = new Thickness(8.0, 5.0, 8.0, 5.0), Background = t.Line });
				continue;
			}
			s.Children.Add(new Border
			{
				Height = t.MenuRowHeight, CornerRadius = new CornerRadius(t.MenuCorner.Inner), Background = how == 2 ? t.AccentFill : how == 1 ? t.Wash1 : Brushes.Transparent,
				Child = new TextBlock { Text = name, FontFamily = t.TextBody.Family, FontSize = 13.0, Margin = new Thickness(8.0, 0.0, 0.0, 0.0), VerticalAlignment = VerticalAlignment.Center, Foreground = how == 2 ? t.OnAccent : t.Ink }
			});
		}
		s.Children.Add(Say("Last opened yesterday", t.TextSmall, t.Ink3, new Thickness(8.0, 6.0, 8.0, 2.0)));
		s.Width = w;
		return s;
	}

	private static FrameworkElement Icons(int n)
	{
		StackPanel s = new StackPanel { Orientation = Orientation.Horizontal };
		Color[] c = { Color.FromRgb(0x2F, 0x6F, 0xDE), Color.FromRgb(0xE8, 0x8A, 0x2B), Color.FromRgb(0x2E, 0xA0, 0x5F), Color.FromRgb(0xD9, 0x48, 0x3B), Color.FromRgb(0xF2, 0xF2, 0xF0), Color.FromRgb(0x2A, 0x2A, 0x2E), Color.FromRgb(0x8B, 0x5F, 0xBF) };
		for (int i = 0; i < n; i++)
		{
			s.Children.Add(new Border { Width = 30.0, Height = 30.0, Margin = new Thickness(6.0, 0.0, 6.0, 0.0), CornerRadius = new CornerRadius(7.0), Background = new SolidColorBrush(c[i % c.Length]), VerticalAlignment = VerticalAlignment.Center });
		}
		return s;
	}

	private sealed record Piece(string Name, double X, double Y, double W, double H, double Round, bool Bar);

	private static readonly Piece[] Pieces = { new("menu", 22.0, 20.0, 216.0, 236.0, 12.0, false), new("card", 262.0, 20.0, 176.0, 120.0, 16.0, false), new("bar", 22.0, 276.0, 416.0, 46.0, 15.0, true) };

	private static BitmapSource Scene(BitmapSource back, double k, bool before, bool clear)
	{
		MacSet t = MacTokens.Now;
		const double w = 460.0, h = 340.0;
		BitmapSource screen = Part(back, 0.0, 0.0, w, h, k);
		RimBorder.QaScale = k;
		try
		{
			Canvas all = new Canvas { Width = w, Height = h, Background = new ImageBrush(screen) { Stretch = Stretch.Fill } };
			foreach (Piece p in Pieces)
			{
				Rectangle at = new Rectangle((int)Math.Round(p.X * k), (int)Math.Round(p.Y * k), (int)Math.Round(p.W * k), (int)Math.Round(p.H * k));
				GlassBack.QaScreen = _ => new CroppedBitmap(screen, new Int32Rect(at.X, at.Y, at.Width, at.Height));
				RimBorder b = new RimBorder
				{
					Width = p.W, Height = p.H, CornerRadius = new CornerRadius(before && p.Bar ? 19.0 : p.Round), BorderThickness = new Thickness(1.0), BorderBrush = t.Rim, Background = t.PanelBody, Padding = new Thickness(p.Bar ? 8.0 : 5.0),
					Clear = clear && p.Name == "card", Child = p.Bar ? Icons(9) : p.Name == "menu" ? Rows(t, p.W - 12.0) : new StackPanel { Margin = new Thickness(9.0), Children = { Lettered("18:30", t.TextLarge, t.Ink), Lettered("Friday, 1 January", t.TextBody, t.Ink2), Lettered("Nothing planned", t.TextSmall, t.Ink3) } }
				};
				if (!p.Bar)
				{
					(BitmapSource shade, double sx, double sy) = PanelShadow.QaPicture(at, k, p.Round);
					Image i = new Image { Source = shade, Width = shade.PixelWidth / k, Height = shade.PixelHeight / k, Stretch = Stretch.Fill };
					Canvas.SetLeft(i, p.X + sx / k);
					Canvas.SetTop(i, p.Y + sy / k);
					all.Children.Add(i);
				}
				b.TakeGlass(at);
				Canvas.SetLeft(b, p.X);
				Canvas.SetTop(b, p.Y);
				all.Children.Add(b);
			}
			all.Measure(new Size(w, h));
			all.Arrange(new Rect(0.0, 0.0, w, h));
			all.UpdateLayout();
			RenderTargetBitmap r = new RenderTargetBitmap((int)Math.Round(w * k), (int)Math.Round(h * k), 96.0 * k, 96.0 * k, PixelFormats.Pbgra32);
			r.Render(all);
			r.Freeze();
			return r;
		}
		finally
		{
			(RimBorder.QaScale, GlassBack.QaScreen) = (0.0, null);
		}

		static TextBlock Lettered(string text, MacFont f, Brush ink)
		{
			TextBlock b = new TextBlock { Text = text, Foreground = ink };
			f.On(b);
			return b;
		}
	}

	private static BitmapSource Sheet(IReadOnlyList<BitmapSource> of, int across)
	{
		int w = of[0].PixelWidth, h = of[0].PixelHeight, rows = (of.Count + across - 1) / across;
		return Draw(w * across, h * rows, 1.0, dc =>
		{
			for (int i = 0; i < of.Count; i++)
			{
				dc.DrawImage(of[i], new Rect(i % across * w, i / across * h, w, h));
			}
		});
	}

	// Two sides of a corner: the curve begins 1.53 radii before it and is one line with the distances the lens takes.
	private static void Lines(AppsDiagnostics.Test t)
	{
		double worst = 0.0, off = 0.0;
		foreach ((double w, double h, double r) in new[] { (376.0, 444.0, 16.0), (900.0, 46.0, 15.0), (216.0, 236.0, 12.0), (960.0, 620.0, 24.0), (640.0, 520.0, 29.0) })
		{
			Geometry g = Outline.Of(new Rect(0.0, 0.0, w, h), r);
			Outline.Corner c = Outline.CornerOf(r, 10.0, w, h);
			PathGeometry flat = g.GetFlattenedPathGeometry(0.01, ToleranceType.Absolute);
			for (int y = 0; y < c.Size; y++)
			{
				for (int x = 0; x < c.Size; x++)
				{
					float away = c.Away[y * c.Size + x];
					if (Math.Abs(away) > 0.1f && flat.FillContains(new Point(x + 0.5, y + 0.5), 0.001, ToleranceType.Absolute) != away > 0f)
					{
						worst++;
					}
				}
			}
			off = Math.Max(off, Math.Abs(g.GetArea() - (w * h - (4.0 - Math.PI) * r * r)) / (r * r));
		}
		t.Check("one outline", worst == 0.0 && off < 0.2, $"{worst} pixels where the lens and the line do not agree; beside the arc's area {off:0.000} of a radius squared");
		t.Check("short sides", Outline.Of(new Rect(0.0, 0.0, 300.0, 40.0), 20.0) is RectangleGeometry && Outline.Of(new Rect(0.0, 0.0, 300.0, 46.0), 15.0) is StreamGeometry);
	}

	private static void Reads(AppsDiagnostics.Test t, List<(string Name, BitmapSource Picture)> backs)
	{
		foreach (bool dark in new[] { true, false })
		{
			Dress(dark);
			MacSet m = MacTokens.Now;
			foreach (bool clear in new[] { false, true })
			{
				(double ink, double ink2, double ink3) = (99.0, 99.0, 99.0);
				string at3 = "", span = "";
				foreach ((string name, BitmapSource picture) in backs)
				{
					foreach (Piece p in Pieces)
					{
						GlassBack.QaScreen = _ => Part(picture, p.X, p.Y, p.W, p.H, 1.0);
						GlassPane? pane = GlassBack.PaneBehind(new Rectangle(0, 0, (int)p.W, (int)p.H), m.PanelBody, p.Round, 1.0, clear);
						GlassBack.QaScreen = null;
						if (pane?.First?.Picture is not BitmapSource made)
						{
							t.Check("glass over " + name, false, "none was made");
							continue;
						}
						(double low, double high, double mean) = Span(made, 11);
						double bad = m.Light ? low : high;
						(ink, ink2) = (Math.Min(ink, Contrast(m.Ink.Color, bad)), Math.Min(ink2, Contrast(m.Ink2.Color, bad)));
						if (Contrast(m.Ink3.Color, bad) is double c && c < ink3)
						{
							(ink3, at3) = (c, name + ", " + p.Name);
						}
						if (p.Name == "menu" && name is "white" or "black" or "dark-window" or "text-on-white" or "moon-sea" or "white-court")
						{
							span += p.Name == "menu" ? $" {name} {Grey(low)}-{Grey(high)}" : "";
						}
					}
				}
				t.Check($"letters on {(dark ? "dark" : "light")} {(clear ? "clear" : "glass")}", Math.Min(ink, Math.Min(ink2, ink3)) >= 4.5, $"main {ink:0.0}, second {ink2:0.0}, faintest {ink3:0.00} ({at3}); greys of the pane:{span}");
			}
		}

		static int Grey(double light) => (int)Math.Round(255.0 * (light <= 0.0031308 ? 12.92 * light : 1.055 * Math.Pow(light, 1.0 / 2.4) - 0.055));
	}

	// Made by two cores the glass is the same picture, to the last pixel, each time.
	private static void Halves(AppsDiagnostics.Test t, IEnumerable<(string Name, BitmapSource Picture)> backs)
	{
		int compared = 0;
		List<string> other = new List<string>();
		foreach ((string name, BitmapSource picture) in backs)
		{
			foreach ((int w, int h, double k) in new[] { (676, 620, 1.0), (376, 444, 1.0), (301, 337, 1.25), (676, 620, 1.5), (900, 90, 1.0) })
			{
				if (picture.PixelWidth < w || picture.PixelHeight < h)
				{
					continue;
				}
				GlassBack.QaScreen = r => Part(picture, 0, 0, Math.Min(r.Width, picture.PixelWidth), Math.Min(r.Height, picture.PixelHeight), 1.0);
				byte[] One(bool alone)
				{
					GlassPane.QaAlone = alone;
					BitmapSource b = GlassBack.PaneBehind(new Rectangle(0, 0, (int)(w * k), (int)(h * k)), MacTokens.Now.PanelBody, 16.0, k)!.First!.Picture;
					byte[] px = new byte[b.PixelWidth * b.PixelHeight * 4];
					b.CopyPixels(px, b.PixelWidth * 4, 0);
					return px;
				}
				byte[] first = One(true);
				for (int i = 0; i < 6; i++)
				{
					compared++;
					if (!first.AsSpan().SequenceEqual(One(false)))
					{
						other.Add($"{name} {w} x {h} at {k}");
					}
				}
			}
		}
		GlassPane.QaAlone = false;
		GlassBack.QaScreen = null;
		t.Check("two cores make the same glass as one", compared > 20 && other.Count == 0, $"{compared} pictures compared; {string.Join(", ", other.Distinct())}");
	}

	// Openings in turns, before and new, with the real copy of the screen. The pictures are looked at by nobody and thrown away.
	private static void Costs(AppsDiagnostics.Test t)
	{
		foreach ((double k, double w, double h) in new[] { (1.0, 376.0, 444.0), (1.0, 676.0, 620.0), (1.5, 376.0, 444.0), (1.5, 676.0, 620.0) })
		{
			Rectangle at = new Rectangle(200, 120, (int)(w * k), (int)(h * k));
			List<double>[] all = { new(), new(), new() }, work = { new(), new(), new() };
			for (int i = 0; i < 53; i++)
			{
				foreach (int which in (i % 3) switch { 0 => new[] { 0, 1, 2 }, 1 => new[] { 1, 2, 0 }, _ => new[] { 2, 0, 1 } })
				{
					MacSet m = MacTokens.Now;
					GlassBack.QaLive = true;
					if (which == 2)
					{
						// (the copy of the screen alone, which both begin with)
						long start = Stopwatch.GetTimestamp();
						GlassBack.QaCopy(at);
						if (i >= 3)
						{
							all[2].Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
						}
						GlassBack.QaLive = false;
						continue;
					}
					if (which == 0)
					{
						GlassBack.Behind(at, m.PanelBody);
					}
					else
					{
						GlassBack.PaneBehind(at, m.PanelBody, 16.0, k);
					}
					GlassBack.QaLive = false;
					if (i >= 3)
					{
						all[which].Add(GlassBack.LastMs);
						work[which].Add(GlassBack.LastWorkMs);
					}
				}
			}
			foreach (List<double> l in all.Concat(work))
			{
				l.Sort();
			}
			GlassPane.QaTimes = new double[4];
			GlassBack.QaLive = true;
			for (int i = 0; i < 20; i++)
			{
				GlassBack.PaneBehind(at, MacTokens.Now.PanelBody, 16.0, k);
			}
			GlassBack.QaLive = false;
			t.Note("  body and edge, handed over: " + string.Join(", ", GlassPane.QaTimes.Take(2).Select(x => (x / 20.0).ToString("0.00"))));
			GlassPane.QaTimes = null;
			double more = all[1][25] - all[0][25];
			t.Check($"cost of {w:0} x {h:0} at {k * 100:0} %", more <= 3.0, $"before {all[0][25]:0.00} ms (own work {work[0][25]:0.00}), new {all[1][25]:0.00} ms (own work {work[1][25]:0.00}), the copy of the screen alone {all[2][25]:0.00}, 45th of 50: {all[0][44]:0.00} and {all[1][44]:0.00}; more {more:0.00} ms");
		}
	}

	// What the processor needs to draw the panel again, as it stands and a little smaller (while it moves).
	private static void Draws(AppsDiagnostics.Test t)
	{
		foreach ((double w, double h) in new[] { (376.0, 444.0), (676.0, 620.0) })
		{
			foreach (double size in new[] { 1.0, 0.97 })
			{
				double[] middle = new double[2];
				RimBorder[] panels = new RimBorder[2];
				Window[] windows = new Window[2];
				for (int which = 0; which < 2; which++)
				{
					Dress(true, before: which == 0);
					MacSet m = MacTokens.Now;
					RimBorder p = panels[which] = new RimBorder { Width = w, Height = h, CornerRadius = new CornerRadius(16.0), BorderThickness = new Thickness(1.0), BorderBrush = m.Rim, Background = m.PanelBody, RenderTransform = new ScaleTransform(size, size) };
					GlassBack.QaLive = true;
					p.TakeGlass(new Rectangle(200, 120, (int)w, (int)h));
					GlassBack.QaLive = false;
					windows[which] = t.Show(new Window { Content = p, SizeToContent = SizeToContent.WidthAndHeight });
					t.Rest(60);
				}
				List<double>[] l = { new(), new() };
				RenderTargetBitmap r = new RenderTargetBitmap((int)w, (int)h, 96.0, 96.0, PixelFormats.Pbgra32);
				for (int i = 0; i < 60; i++)
				{
					int which = i % 4 is 1 or 2 ? 1 : 0;
					r.Clear();
					long start = Stopwatch.GetTimestamp();
					r.Render(panels[which]);
					if (i >= 4)
					{
						l[which].Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
					}
				}
				bool glass = panels[0].HasGlass && panels[1].HasPane;   // (asked before they close: a closed one keeps none)
				for (int which = 0; which < 2; which++)
				{
					l[which].Sort();
					middle[which] = l[which][l[which].Count / 2];
					windows[which].Close();
				}
				t.Check($"drawing {w:0} x {h:0} at {size * 100:0} % of its size", glass && middle[1] - middle[0] < 1.0, $"{middle[0]:0.00} ms before, {middle[1]:0.00} ms new; both with their glass: {glass}");
			}
		}
		Dress(true);
	}

	// What is left in this program and in Windows' compositor after 50 openings of a large panel, before and new, each twice.
	private static void Stays(AppsDiagnostics.Test t)
	{
		long Own() => Process.GetCurrentProcess().PrivateMemorySize64;
		long Desktop() => Process.GetProcessesByName("dwm").Sum(p => p.PrivateMemorySize64);
		void Calm()
		{
			for (int i = 0; i < 3; i++)
			{
				t.Rest(120);
				GC.Collect();
				GC.WaitForPendingFinalizers();
			}
		}
		double[] grown = new double[2], open = new double[2], desk = new double[2];
		for (int round = 0; round < 4; round++)
		{
			bool before = round % 2 == 0;
			Dress(true, before);
			MacSet m = MacTokens.Now;
			RimBorder panel = new RimBorder { Width = 676.0, Height = 620.0, CornerRadius = new CornerRadius(16.0), BorderThickness = new Thickness(1.0), BorderBrush = m.Rim, Background = m.PanelBody, Margin = new Thickness(10.0) };
			Window w = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, SizeToContent = SizeToContent.WidthAndHeight, Content = panel };
			void Once()
			{
				GlassBack.QaLive = true;
				panel.TakeGlass(new Rectangle(200, 120, 676, 620));
				GlassBack.QaLive = false;
				(w.WindowStartupLocation, w.Left, w.Top, w.ShowActivated, w.ShowInTaskbar) = (WindowStartupLocation.Manual, -6000.0, -6000.0, false, false);
				w.Show();
				t.Rest(25);
			}
			for (int i = 0; i < 20; i++)
			{
				Once();
				w.Hide();
			}
			Calm();
			(long own, long dwm) = (Own(), Desktop());
			Once();
			Calm();
			long shown = Own();
			w.Hide();
			for (int i = 0; i < 49; i++)
			{
				Once();
				w.Hide();
			}
			Calm();
			int k = before ? 0 : 1;
			grown[k] = round < 2 ? (Own() - own) / 1048576.0 : Math.Min(grown[k], (Own() - own) / 1048576.0);
			desk[k] = round < 2 ? (Desktop() - dwm) / 1048576.0 : Math.Min(desk[k], (Desktop() - dwm) / 1048576.0);
			open[k] = Math.Max(open[k], (shown - own) / 1048576.0);
			if (!before)
			{
				t.Check("a closed panel keeps no glass", !panel.HasPane && panel.QaDrawnEmpty);
			}
			w.Close();
			Calm();
		}
		t.Check("memory after 50 openings", grown[1] - Math.Max(0.0, grown[0]) <= 2.0 && desk[1] <= Math.Max(1.0, desk[0] + 1.0), $"this program before {grown[0]:0.0} MB, new {grown[1]:0.0} MB; the compositor {desk[0]:0.0} and {desk[1]:0.0} MB; while open {open[0]:0.0} and {open[1]:0.0} MB (676 x 620)");
	}

	// A bar that is called: the same way in, in turns without and with the copy of what lies under it. The bar here is a window on the main
	// screen that Windows keeps from being seen; what is timed is from the call to its second picture, as the program itself notes it.
	private static void Called(AppsDiagnostics.Test t)
	{
		Dress(true);
		MacSet m = MacTokens.Now;
		Rectangle screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
		const double high = 54.0;
		RimBorder island = new RimBorder { Width = 620.0, Height = 46.0, CornerRadius = new CornerRadius(15.0), BorderThickness = new Thickness(1.0), BorderBrush = m.Rim, Background = m.PanelBody, Panel = true, Child = Icons(13) };
		TranslateTransform aside = new TranslateTransform(0.0, high);
		Grid all = new Grid { Children = { island }, RenderTransform = aside };
		Window w = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000.0, Top = -6000.0, Width = screen.Width, Height = high, Content = all };
		PaceDiagnostics.Hide(w);
		w.Show();
		nint h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
		Rectangle strip = new Rectangle(screen.X, screen.Bottom - (int)high, screen.Width, (int)high);
		GlassPane? paper = GlassBack.PaneUnder(strip, Color.FromRgb(0x24, 0x21, 0x1F), 1.0, m, () => true);
		t.Check("the glass of a strip", paper != null);
		if (paper == null)
		{
			return;
		}
		List<double>[] drawn = { new(), new() }, placed = { new(), new() };
		int late = 0, came = 0, faded = 0;
		List<double> ready = new List<double>();
		for (int i = 0; i < 104; i++)
		{
			bool copy = i % 4 is 1 or 2;
			island.SetPane(paper, part: true);
			aside.BeginAnimation(TranslateTransform.YProperty, null);
			aside.Y = high;
			PaceDiagnostics.Place(h, -6000, -6000);
			t.Rest(40);
			long first = 0L;
			int pictures = 0;
			double done = 0.0;
			(Rectangle At, double Round, bool Edge) place = island.Place;
			long start = Stopwatch.GetTimestamp();
			EventHandler? seen = null;
			seen = delegate
			{
				if (++pictures == 2)
				{
					System.Threading.Volatile.Write(ref first, Stopwatch.GetTimestamp());
					done = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
					CompositionTarget.Rendering -= seen;
				}
			};
			CompositionTarget.Rendering += seen;
			if (copy)
			{
				System.Threading.Tasks.Task.Run(delegate
				{
					GlassPane? pane = GlassBack.PaneUnder(strip, Color.FromRgb(0x24, 0x21, 0x1F), 1.0, m, () => System.Threading.Volatile.Read(ref first) == 0L);
					if (pane == null)
					{
						System.Threading.Interlocked.Increment(ref late);
						return;
					}
					GlassPane.Piece? piece = pane.PieceOf(place.At, place.Round, 1.0, place.Edge);
					w.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, (Action)delegate
					{
						island.SetPane(pane, part: true, piece, fade: true);
						ready.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
						came++;
					});
				});
			}
			PaceDiagnostics.Place(h, strip.X, strip.Y);
			double at = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
			aside.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(0.0, TimeSpan.FromMilliseconds(70.0)) { EasingFunction = Motion.Decelerate });
			t.Until(() => done > 0.0, 1000);
			t.Rest(200);
			faded += copy && !island.QaFading ? 1 : 0;
			if (i >= 4)
			{
				drawn[copy ? 1 : 0].Add(done);
				placed[copy ? 1 : 0].Add(at);
			}
		}
		foreach (List<double> l in drawn.Concat(placed).Append(ready))
		{
			l.Sort();
		}
		t.Check("a called bar is not later for its copy", drawn[1][25] <= drawn[0][25] + 1.0, $"to its second picture {drawn[0][25]:0.0} ms without and {drawn[1][25]:0.0} with it (45th of 50: {drawn[0][44]:0.0} and {drawn[1][44]:0.0}), placed {placed[0][25]:0.00} and {placed[1][25]:0.00}");
		t.Check("the copy comes in time", came >= 26 && faded == 52, $"{came} of 52 in time, {late} too late and thrown away; its glass is there after {(ready.Count > 0 ? ready[ready.Count / 2] : 0.0):0.0} ms; {faded} have left the picture before it");
		w.Close();
	}

	// Each reason for the plain body, one after the other; and that no other style knows of any of it.
	private static void Reasons(AppsDiagnostics.Test t)
	{
		AppSettings s = Dress(true);
		GlassBack.QaScreen = r => Plain(Colors.White);
		bool On() => GlassBack.PaneBehind(new Rectangle(0, 0, 200, 120), MacTokens.Now.PanelBody, 12.0, 1.0) != null && GlassBack.On;
		try
		{
			t.Check("glass by itself", On());
			StackPanel both = new StackPanel { Children = { new RimBorder { Width = 300.0, Height = 200.0 }, new RimBorder { Width = 100.0, Height = 80.0 }, new RimBorder { Width = 100.0, Height = 80.0 } } };
			Window w = t.Show(new Window { Content = both, SizeToContent = SizeToContent.WidthAndHeight });
			RimBorder[] p = both.Children.Cast<RimBorder>().ToArray();
			foreach (RimBorder b in p)
			{
				b.Background = MacTokens.Now.PanelBody;
			}
			p[0].TakeGlass(new Rectangle(100, 100, 300, 200));
			p[1].TakeGlass(new Rectangle(150, 150, 100, 80));
			p[2].TakeGlass(new Rectangle(390, 150, 100, 80));
			t.Check("no glass on glass", p[0].HasPane && !p[1].HasPane && p[2].HasPane);
			w.Hide();
			t.Check("and none is kept", p.All(b => !b.HasPane && b.QaDrawnEmpty));
			GlassBack.QaSeesThrough = false;
			w.Show();
			w.UpdateLayout();
			t.Check("opened again without glass it has its body", p.All(b => !b.HasPane && b.QaBody && b.QaDrawnEmpty), string.Join(" ", p.Select(b => $"{b.HasPane} {b.QaBody} {b.QaDrawnEmpty}")));
			w.Close();
			t.Check("plain without Windows' transparency", !On());
			GlassBack.QaSeesThrough = null;
			s.LiteMode = "On";
			Lite.Forget();
			t.Check("plain in the light mode", Lite.On && !On());
			s.LiteMode = "Off";
			Lite.Forget();
			s.PanelGlass = GlassBack.SolidId;
			SettingsStore.DiagnosticsOverride = s;
			GlassBack.Reload();
			t.Check("plain by the user's choice", !On());
			s.PanelGlass = GlassBack.GlassId;
			SettingsStore.DiagnosticsOverride = s;
			GlassBack.Reload();
			t.Check("and glass again", On());
			Dress(true, before: true);
			GlassBack.Reload();
			GlassBack.QaSeesThrough = false;
			t.Check("the design before keeps its rule", GlassBack.Behind(new Rectangle(0, 0, 200, 120), new SolidColorBrush(Color.FromRgb(0x20, 0x1D, 0x1B))) != null);
		}
		finally
		{
			(GlassBack.QaScreen, GlassBack.QaSeesThrough) = (null, null);
			Dress(true);
			GlassBack.Reload();
		}
	}

	// Windows' own live glass behind a window: what it makes of a white page is a grey of 150, of a black one 134 (measured before).
	private static void Windows(AppsDiagnostics.Test t)
	{
		foreach (bool dark in new[] { true, false })
		{
			List<string> says = new List<string>();
			double least = 99.0;
			(Color body, Color ink) = dark ? (Color.FromRgb(0x21, 0x1F, 0x1C), Color.FromRgb(0xC8, 0xC8, 0xC8)) : (Color.FromRgb(0xF4, 0xF1, 0xED), Color.FromRgb(0x4A, 0x4A, 0x4A));
			foreach ((bool page, bool clear) in new[] { (false, false), (true, false), (false, true), (true, true) })
			{
				double[] c = new double[2];
				Color[] laid = new Color[2];
				for (int fresh = 0; fresh < 2; fresh++)
				{
					Color l = laid[fresh] = WindowGlass.Laid(body, ink, clear, page, true, fresh == 1);
					double share = l.A / 255.0, behind = (1.0 - share) * (dark ? 150.0 : 134.0), a = GlassBack.Light(l.R * share + behind, l.G * share + behind, l.B * share + behind) + 0.05, b = GlassBack.Light(ink.R, ink.G, ink.B) + 0.05;
					c[fresh] = Math.Max(a, b) / Math.Min(a, b);
				}
				least = Math.Min(least, c[1]);
				says.Add($"{(clear ? "clear " : "")}{(page ? "page" : "side")} {c[0]:0.0} before, {c[1]:0.00} new, its own colour {laid[0].A * 100 / 255} and {laid[1].A * 100 / 255} %");
			}
			t.Check("second letters on a " + (dark ? "dark" : "light") + " window of live glass", least >= 4.5, string.Join("; ", says));
		}
	}

	private static void Shadows(AppsDiagnostics.Test t)
	{
		foreach (double k in new[] { 1.0, 1.5 })
		{
			Rectangle at = new Rectangle(0, 0, (int)(376.0 * k), (int)(444.0 * k));
			double[] middle = new double[2];
			for (int which = 0; which < 2; which++)
			{
				Dress(true, before: which == 0);
				List<double> l = new List<double>();
				for (int i = 0; i < 25; i++)
				{
					long start = Stopwatch.GetTimestamp();
					PanelShadow.QaPicture(at, k, 16.0);
					l.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
				}
				l.Sort();
				middle[which] = l[12];
			}
			t.Check($"the shadow of 376 x 444 at {k * 100:0} %", middle[1] - middle[0] <= 2.0, $"drawn in {middle[0]:0.00} ms before, {middle[1]:0.00} ms new (after the panel's first picture)");
		}
		Dress(true);
	}

	internal static void Run(AppsDiagnostics.Test t)
	{
		List<(string Name, BitmapSource Picture)> backs = Backs(t.More.FirstOrDefault(Directory.Exists));
		t.Note($"{backs.Count} backgrounds; tuning: {Environment.GetEnvironmentVariable("WIN81LAYER_GLASS") ?? "none"}");
		Lines(t);
		Stays(t);
		Dress(true);
		Halves(t, backs.Take(8));
		Costs(t);
		Draws(t);
		Shadows(t);
		Windows(t);
		Called(t);
		Reasons(t);
		Reads(t, backs);
		string[] shown = { "white", "black", "text-on-white", "text-on-dark", "window-edge", "petals-of-light", "moon-sea", "ember-ribbons", "blue-hour-lake" };
		List<BitmapSource> chosen = shown.Select(n => backs.FirstOrDefault(b => b.Name == n).Picture).Where(b => b != null).ToList();
		foreach (bool dark in new[] { true, false })
		{
			foreach (bool before in new[] { false, true })
			{
				Dress(dark, before);
				t.Save(Sheet(chosen.Select(b => Scene(b, 1.0, before, false)).ToList(), 3), (dark ? "dark" : "light") + (before ? "-before" : ""));
			}
			Dress(dark);
			t.Save(Sheet(new[] { "petals-of-light", "text-on-white", "moon-sea", "white" }.Select(n => backs.FirstOrDefault(b => b.Name == n).Picture).Where(b => b != null).Select(b => Scene(b!, 1.5, false, true)).ToList(), 2), (dark ? "dark" : "light") + "-150-clear-card");
		}
		SettingsStore.DiagnosticsOverride = null;
	}
}
