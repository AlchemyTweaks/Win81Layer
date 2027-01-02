#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Win81Layer;

// A small screen as it would look with certain settings. PC settings draws it beside a row, so that one sees what the row changes.
internal sealed record Scene
{
	// the screen all pictures share, in its own units
	internal const double W = 216.0, H = 132.0;

	internal StyleKind Style { get; init; } = StyleKind.Windows11;

	internal bool Dark { get; init; }

	internal bool Square { get; init; }

	internal bool Menu { get; init; }       // the slim bar at the top

	internal bool Joined { get; init; }     // one island for everything

	internal string Edge { get; init; } = "Bottom";

	internal int Size { get; init; } = 1;

	internal string Body { get; init; } = GlassBack.GlassId;

	internal string Paint { get; init; } = "Wallpaper";

	internal bool Center { get; init; } = true;

	internal bool BarGone { get; init; }

	internal bool MenuGone { get; init; }

	internal int Grown { get; init; } = -1;

	internal int Hop { get; init; } = -1;

	internal string Search { get; init; } = "";   // "", Sign, Field, Menu

	internal bool Views { get; init; }

	internal bool Quick { get; init; } = true;

	internal bool QuickFirst { get; init; }

	internal bool Date { get; init; }

	internal bool Meter { get; init; }

	internal bool Labels { get; init; }

	internal bool Crowded { get; init; }

	internal bool OldSigns { get; init; }

	internal bool FullSigns { get; init; }

	internal bool HasWindow { get; init; } = true;

	internal bool Max { get; init; }

	internal bool Under { get; init; }      // a maximized window goes on under the bar

	internal bool ButtonsLeft { get; init; }

	internal int ButtonSize { get; init; } = 1;

	internal bool Glass { get; init; } = true;

	internal string Behind { get; init; } = "";   // a second window at the back: Glass, Solid

	internal bool Shadow { get; init; } = true;

	internal bool PaleTitle { get; init; }

	internal bool WinButtons { get; init; }   // the window of another program: Windows' own buttons

	internal bool OnlyTitle { get; init; }    // glass in its title bar only

	internal double Tint { get; init; } = 0.55;

	internal StyleKind? Files { get; init; }

	internal bool Tabs { get; init; }

	internal bool Two { get; init; }        // two file windows

	internal bool AsText { get; init; }

	internal bool SidePictures { get; init; }

	internal bool Close { get; init; }

	internal FileView View { get; init; } = FileView.Details;

	internal bool FilesFirst { get; init; }

	internal bool Ends { get; init; }

	internal bool Hidden { get; init; }

	internal string Panel { get; init; } = "";   // start, tiles, search, pane, charms, switcher, snap, corners, list, listbefore

	internal string PanelBody { get; init; } = GlassBack.GlassId;

	internal bool SmallTiles { get; init; }

	internal bool Packed { get; init; }

	internal bool Widgets { get; init; }

	internal bool Displays { get; init; }   // two screens

	internal bool SameBars { get; init; }

	internal string Leaves { get; init; } = "";   // how a window is minimized: genie, scale, windows

	internal string Arrow { get; init; } = "";    // corner, edge, right

	internal ImageSource? Sign { get; init; }     // the sign of Start the user has chosen

	internal Rect Look { get; init; } = new Rect(0.0, 0.0, W, H);

	internal bool OneBar => !Menu && !Joined;

	internal bool Upright => Edge is "Left" or "Right";

	internal double Thick => (Size switch { 0 => 16.0, 2 => 26.0, _ => 21.0 }) - (OneBar ? 3.0 : 0.0);

	// What the user has now.
	internal static Scene Of(AppSettings s)
	{
		bool mac = TaskbarWindow.WantsMenuBar(s);
		return new Scene
		{
			Style = ShellStyle.Of(s),
			Dark = ShellTheme.IsDark || DarkRest.Visuals,
			Square = !Win81Layer.Look.Premium,
			Menu = TaskbarWindow.TwoBars(s),
			Joined = TaskbarWindow.Joined(s),
			Edge = s.TaskbarPosition is "Top" or "Left" or "Right" ? s.TaskbarPosition : "Bottom",
			Size = s.TaskbarSize == "Small" ? 0 : s.TaskbarSize == "Large" ? 2 : 1,
			Body = TaskbarWindow.BarBody(s.TaskbarBody),
			Paint = s.TaskbarColorMode ?? "Wallpaper",
			Center = mac || s.TaskbarAlignment == "Center",
			Search = !s.ShowSearch ? "" : TaskbarWindow.TwoBars(s) && s.SearchPlace != "Dock" ? "Menu" : s.SearchShape == "Field" ? "Field" : "Sign",
			Views = s.ShowTaskView,
			Quick = s.ShowActionCenter,
			QuickFirst = s.ActionCenterPosition == "Left",
			Date = s.ClockShowDate,
			Labels = !mac && s.TaskbarCombine == "Never",
			OldSigns = TraySymbols.Style(s.TraySymbols) == TraySymbols.Win81Id,
			FullSigns = TraySymbols.Style(s.TraySymbols) == TraySymbols.MacId,
			ButtonsLeft = s.MacButtons == "Left",
			ButtonSize = Math.Max(0, Array.IndexOf(new[] { "Small", "Medium", "Large" }, s.MacButtonSize)),
			Glass = Win81Layer.Look.Premium && s.WindowGlassWhen != WindowGlass.OffId,
			PanelBody = GlassBack.KindOf(s.PanelGlass),
			SmallTiles = Math.Abs(s.TileScale - 0.8) < 0.01,
			Packed = s.PackedGrid,
			Sign = StartLogo.IsOwn ? null : StartLogo.Mask(32)
		};
	}

	// A whole style, for the tiles on the Launcher page.
	internal static Scene OfStyle(string id, AppSettings s)
	{
		bool dark = ShellTheme.IsDark || DarkRest.Visuals;
		return id switch
		{
			ShellProfileIds.MacOS => new Scene { Style = StyleKind.Mac, Dark = dark, Menu = true, Grown = 2 },
			ShellProfileIds.Windows81 => new Scene { Style = StyleKind.Windows81, Dark = dark, Square = true, Center = false, Body = GlassBack.SolidId, Panel = "tiles", HasWindow = false, Glass = false },
			ShellProfileIds.Windows7 => new Scene { Style = StyleKind.Windows7, Dark = dark, Square = true, Center = false, Panel = "start" },
			ShellProfileIds.Windows11 => new Scene { Style = StyleKind.Windows11, Dark = dark, Panel = "start" },
			ShellProfileIds.Native => new Scene { Style = StyleKind.Windows11, Dark = dark, Body = "Native", Glass = false },
			_ => Of(s)
		};
	}

	// The part of the screen with the bar in it, near its middle or near the clock.
	internal Rect NearBar(double zoom = 2.0)
	{
		double w = W / zoom, h = H / zoom;
		return Edge switch
		{
			"Top" => new Rect((W - w) / 2.0, 0.0, w, h),
			"Left" => new Rect(0.0, (H - h) / 2.0, w, h),
			"Right" => new Rect(W - w, (H - h) / 2.0, w, h),
			_ => new Rect(OneBar && !Center ? 0.0 : (W - w) / 2.0, H - h, w, h)
		};
	}

	internal Rect NearClock(double zoom = 2.6)
	{
		double w = W / zoom, h = H / zoom;
		if (Menu)
		{
			return new Rect(W - w, 0.0, w, h);
		}
		double end = Joined ? SceneArt.IslandEnd(this) + 8.0 : Upright ? H : W;
		return Edge switch
		{
			"Top" => new Rect(Math.Min(W, end) - w, 0.0, w, h),
			"Left" => new Rect(0.0, Math.Min(H, end) - h, w, h),
			"Right" => new Rect(W - w, Math.Min(H, end) - h, w, h),
			_ => new Rect(Math.Min(W, end) - w, H - h, w, h)
		};
	}
}

// Draws a scene. Only shapes, no pictures in memory; a page with twenty of them costs a few milliseconds once.
internal static class SceneArt
{
	private static readonly Dictionary<uint, SolidColorBrush> Brushes = new Dictionary<uint, SolidColorBrush>();

	private static readonly int[] Apps = { 0xE29A5A, 0x6F8FD8, 0x76B487, 0xCB6C6C, 0x9B82C6, 0xD9B45C };

	private static SolidColorBrush B(int rgb, double a = 1.0) => B(Color.FromArgb((byte)Math.Round(255.0 * a), (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));

	private static SolidColorBrush B(Color c)
	{
		uint key = (uint)(c.A << 24 | c.R << 16 | c.G << 8 | c.B);
		if (!Brushes.TryGetValue(key, out SolidColorBrush? b))
		{
			b = new SolidColorBrush(c);
			b.Freeze();
			Brushes[key] = b;
		}
		return b;
	}

	private static Pen P(Brush b, double w)
	{
		Pen p = new Pen(b, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
		p.Freeze();
		return p;
	}

	private static void Box(DrawingContext dc, Brush? b, double x, double y, double w, double h, double r = 0.0, Pen? pen = null)
	{
		if (w > 0.0 && h > 0.0)
		{
			r = Math.Min(r, Math.Min(w, h) / 2.0);
			dc.DrawRoundedRectangle(b, pen, new Rect(x, y, w, h), r, r);
		}
	}

	internal static void Draw(DrawingContext dc, Scene s, Size size, Color accent)
	{
		double zoom = size.Width / s.Look.Width;
		dc.PushTransform(new MatrixTransform(zoom, 0.0, 0.0, zoom, -s.Look.X * zoom, -s.Look.Y * zoom));
		if (s.Displays)
		{
			Box(dc, s.Dark ? B(0x17181B) : B(0xDADDE1), 0.0, 0.0, Scene.W, Scene.H);
			for (int i = 0; i < 2; i++)
			{
				dc.PushTransform(new MatrixTransform(0.47, 0.0, 0.0, 0.47, 4.0 + i * 106.5, 35.0));
				dc.PushClip(new RectangleGeometry(new Rect(0.0, 0.0, Scene.W, Scene.H), 8.0, 6.0));
				Screen(dc, i == 0 ? s : s with { Panel = "", HasWindow = false }, accent, i == 1 && !s.SameBars ? 1 : 5);
				dc.Pop();
				dc.Pop();
			}
		}
		else
		{
			Screen(dc, s, accent, 5);
		}
		dc.Pop();
	}

	private static void Screen(DrawingContext dc, Scene s, Color accent, int apps)
	{
		Wall(dc, s.Dark);
		if (s.Widgets)
		{
			DrawWidgets(dc, s, accent);
		}
		Rect room = Room(s);
		if (s.Files is StyleKind files)
		{
			Rect w = new Rect(10.0, 7.0, 196.0, 118.0);
			if (s.Two)
			{
				FileWindow(dc, s with { Tabs = false }, files, new Rect(6.0, 6.0, 138.0, 92.0), accent);
				w = new Rect(62.0, 30.0, 148.0, 96.0);
			}
			FileWindow(dc, s, files, w, accent);
			return;
		}
		if (s.HasWindow)
		{
			Rect w = s.Max ? room : new Rect(48.0, 24.0, 120.0, 72.0);
			if (s.Behind.Length > 0)
			{
				Win(dc, s with { Glass = s.Behind == GlassBack.GlassId }, new Rect(w.X - 8.0, w.Y - 6.0, 82.0, 54.0), accent, false);
				w = new Rect(w.X + 34.0, w.Y + 18.0, 92.0, 62.0);
			}
			if (s.Leaves.Length > 0)
			{
				Leaving(dc, s, w, accent);
			}
			else
			{
				Win(dc, s, w, accent, s.Max);
			}
		}
		if (s.Panel == "tiles")
		{
			StartTiles(dc, s, accent);
			if (s.Style != StyleKind.Windows81)
			{
				Bars(dc, s, accent, apps);
			}
			return;
		}
		Bars(dc, s, accent, apps);
		DrawPanel(dc, s, accent);
		DrawArrow(dc, s, accent);
	}

	// Evening hills, by day and by night.
	private static void Wall(DrawingContext dc, bool dark)
	{
		dc.DrawRectangle(dark ? NightSky : DaySky, null, new Rect(0.0, 0.0, Scene.W, Scene.H));
		dc.DrawEllipse(dark ? B(0xF1D2A8, 0.9) : B(0xFFF6E6, 0.95), null, new Point(146.0, 62.0), 11.0, 11.0);
		dc.DrawGeometry(dark ? B(0x66506A) : B(0xB9A7B8), null, Hills[0]);
		dc.DrawGeometry(dark ? B(0x4A3E58) : B(0x9C90AB), null, Hills[1]);
		foreach ((double x, double y, double w) in new[] { (30.0, 118.0, 40.0), (84.0, 122.0, 58.0), (118.0, 127.0, 44.0), (52.0, 127.5, 30.0), (158.0, 119.0, 34.0) })
		{
			Box(dc, dark ? B(0xF1D2A8, 0.5) : B(0xFFFFFF, 0.6), x, y, w, 1.5, 0.75);
		}
	}

	private static readonly LinearGradientBrush DaySky = Sky(0xC8D2E4, 0xF0D6BF), NightSky = Sky(0x3B4463, 0x9A6A58);

	private static readonly Geometry[] Hills = { Still("M0,88 C34,66 62,74 96,86 C132,98 168,72 216,80 L216,132 L0,132 Z"), Still("M0,112 C40,92 84,104 120,110 C156,116 186,98 216,104 L216,132 L0,132 Z") };

	private static Geometry Still(string path)
	{
		Geometry g = Geometry.Parse(path);
		g.Freeze();
		return g;
	}

	private static LinearGradientBrush Sky(int top, int low)
	{
		LinearGradientBrush b = new LinearGradientBrush(B(top).Color, B(low).Color, 90.0);
		b.Freeze();
		return b;
	}

	// ----- bars

	private const double MenuHeight = 9.0;

	private enum Kind { Logo, Field, Loupe, Views, App, Gap, Line, Signs, Meter, Clock, Quick }

	private static double Length(Scene s, Kind k)
	{
		double t = s.Thick;
		return k switch
		{
			Kind.Logo or Kind.Loupe or Kind.Views or Kind.Quick => t - 7.0,
			Kind.App => s.Labels ? t + (s.Crowded ? 3.0 : 16.0) : t - 6.0,
			Kind.Field => s.Upright ? t - 7.0 : 34.0,
			Kind.Gap => 4.0,
			Kind.Line => 1.0,
			Kind.Signs => 17.0,
			Kind.Meter => s.Upright ? t - 7.0 : 18.0,
			_ => s.Upright ? t - 6.0 : 15.0
		};
	}

	private const double Between = 3.0;

	private static double Total(Scene s, List<Kind> all) => all.Sum(k => Length(s, k)) + Between * Math.Max(0, all.Count - 1);

	private static List<Kind> First(Scene s, int apps)
	{
		List<Kind> all = new List<Kind>();
		if (!s.Menu)
		{
			all.Add(Kind.Logo);
		}
		if (s.Search is "Sign" or "Field")
		{
			all.Add(s.Search == "Field" ? Kind.Field : Kind.Loupe);
		}
		if (s.Views)
		{
			all.Add(Kind.Views);
		}
		if (s.Joined)
		{
			all.Add(Kind.Line);
		}
		for (int i = 0; i < (s.Labels ? Math.Min(s.Crowded ? 5 : 2, apps) : apps); i++)
		{
			all.Add(Kind.App);
		}
		return all;
	}

	private static List<Kind> Last(Scene s)
	{
		List<Kind> all = new List<Kind>();
		if (s.Menu)
		{
			return all;
		}
		if (s.Joined)
		{
			all.Add(Kind.Line);
		}
		if (s.Meter)
		{
			all.Add(Kind.Meter);
		}
		all.Add(Kind.Signs);
		if (s.Quick && s.QuickFirst)
		{
			all.Add(Kind.Quick);
		}
		all.Add(Kind.Clock);
		if (s.Quick && !s.QuickFirst)
		{
			all.Add(Kind.Quick);
		}
		return all;
	}

	// Where a joined island ends, along its edge.
	internal static double IslandEnd(Scene s)
	{
		double along = s.Upright ? Scene.H : Scene.W;
		return (along + Total(s, First(s, 5)) + Total(s, Last(s)) + Between) / 2.0 + 5.0;
	}

	// The room a maximized window gets.
	private static Rect Room(Scene s)
	{
		double top = s.Menu && !s.MenuGone ? MenuHeight : 0.0;
		double bar = s.BarGone || s.Under ? 0.0 : s.Thick + (s.OneBar && s.Square ? 0.0 : 4.0);
		return s.Edge switch
		{
			"Top" => new Rect(0.0, top + bar, Scene.W, Scene.H - top - bar),
			"Left" => new Rect(bar, top, Scene.W - bar, Scene.H - top),
			"Right" => new Rect(0.0, top, Scene.W - bar, Scene.H - top),
			_ => new Rect(0.0, top, Scene.W, Scene.H - top - bar)
		};
	}

	private static void Bars(DrawingContext dc, Scene s, Color accent, int apps)
	{
		if (s.Menu && !s.MenuGone)
		{
			MenuBar(dc, s);
		}
		if (s.BarGone)
		{
			return;
		}
		double t = s.Thick, along = s.Upright ? Scene.H : Scene.W, menu = s.Menu && s.Upright ? MenuHeight : 0.0;
		List<Kind> first = First(s, apps), last = Last(s);
		while (apps > 1 && Total(s, first) + (last.Count > 0 ? Total(s, last) + Between : 0.0) + 14.0 > along - menu)
		{
			first = First(s, --apps);
		}
		bool island = !s.OneBar, whole = s.OneBar;
		double gap = s.Square && whole ? 0.0 : 3.0, from, length;
		if (island)
		{
			length = Total(s, first) + (last.Count > 0 ? Total(s, last) + Between : 0.0) + 8.0;
			from = menu + (along - menu - length) / 2.0;
		}
		else
		{
			(from, length) = (gap, along - 2.0 * gap);
		}
		// (along, across) on the bar becomes a place on the screen
		Point At(double a, double c) => s.Edge switch
		{
			"Top" => new Point(a, gap + (s.Menu ? MenuHeight : 0.0) + c),
			"Left" => new Point(gap + c, a),
			"Right" => new Point(Scene.W - gap - t + c, a),
			_ => new Point(a, Scene.H - gap - t + c)
		};
		Point p = At(from, 0.0);
		double r = s.Square && whole ? 0.0 : s.Style == StyleKind.Mac ? 7.0 : 6.0;
		(Brush? body, Pen? rim) = BodyOf(s, accent, s.Body, s.Paint);
		if (body != null)
		{
			Box(dc, body, p.X, p.Y, s.Upright ? t : length, s.Upright ? length : t, r, r > 0.0 ? rim : null);
		}
		Brush ink = Ink(s, s.Paint == "Start" ? accent : null);
		double a0 = from + (island ? 4.0 : 4.0);
		if (whole && s.Center)
		{
			a0 = Math.Min((along - Total(s, first)) / 2.0, along - gap - 8.0 - Total(s, last) - Total(s, first));
		}
		Items(dc, s, first, a0, t, At, ink, accent);
		if (last.Count > 0)
		{
			Items(dc, s, last, island ? a0 + Total(s, first) + Between : from + length - 4.0 - Total(s, last), t, At, ink, accent);
		}
	}

	private static void Items(DrawingContext dc, Scene s, List<Kind> all, double a, double t, Func<double, double, Point> at, Brush ink, Color accent)
	{
		int app = 0;
		foreach (Kind k in all)
		{
			double len = Length(s, k);
			Point p = at(a, 0.0);
			// the middle of the thing
			double mx = s.Upright ? p.X + t / 2.0 : p.X + len / 2.0, my = s.Upright ? p.Y + len / 2.0 : p.Y + t / 2.0, q = Math.Min(len, t - 7.0);
			switch (k)
			{
			case Kind.Logo:
				Logo(dc, s, mx, my, q * 0.72, ink, accent);
				break;
			case Kind.Loupe:
				Loupe(dc, mx, my, q * 0.62, ink);
				break;
			case Kind.Field:
				if (s.Upright)
				{
					Loupe(dc, mx, my, q * 0.62, ink);
					break;
				}
				Box(dc, s.Dark ? B(0xFFFFFF, 0.14) : B(0xFFFFFF, 0.7), mx - len / 2.0, my - 4.5, len, 9.0, s.Square ? 0.0 : 4.5);
				Loupe(dc, mx - len / 2.0 + 6.0, my, 5.0, ink);
				dc.PushOpacity(0.5);
				Box(dc, ink, mx - len / 2.0 + 11.0, my - 0.9, 15.0, 1.8, 0.9);
				dc.Pop();
				break;
			case Kind.Views:
				Box(dc, null, mx - q * 0.3, my - q * 0.3, q * 0.5, q * 0.5, 1.0, P(ink, 1.0));
				Box(dc, null, mx - q * 0.08, my - q * 0.12, q * 0.45, q * 0.45, 1.0, P(ink, 1.0));
				break;
			case Kind.App:
				AppSign(dc, s, app++, mx, my, len, t, at, a, ink);
				break;
			case Kind.Line:
				dc.PushOpacity(0.35);
				if (s.Upright) { Box(dc, ink, mx - t * 0.28, my - 0.4, t * 0.56, 0.8); } else { Box(dc, ink, mx - 0.4, my - t * 0.28, 0.8, t * 0.56); }
				dc.Pop();
				break;
			case Kind.Signs:
				for (int i = 0; i < 2; i++)
				{
					double d = (i - 0.5) * 8.0;
					TraySign(dc, s, i, s.Upright ? mx : mx + d, s.Upright ? my + d : my, 6.4, ink);
				}
				break;
			case Kind.Meter:
				Meter(dc, mx, my, Math.Min(len, 16.0), ink, accent);
				break;
			case Kind.Clock:
				Clock(dc, s, mx, my, ink);
				break;
			case Kind.Quick:
				Box(dc, null, mx - q * 0.32, my - q * 0.32, q * 0.64, q * 0.54, s.Square ? 0.0 : 1.4, P(ink, 1.0));
				break;
			}
			a += len + Between;
		}
	}

	private static void AppSign(DrawingContext dc, Scene s, int i, double mx, double my, double len, double t, Func<double, double, Point> at, double a, Brush ink)
	{
		double q = t - 9.0, r = s.Square ? 1.5 : s.Style == StyleKind.Mac ? 3.4 : 2.4;
		Brush own = B(Apps[i % Apps.Length]);
		if (s.Labels && !s.Upright)
		{
			Box(dc, s.Dark ? B(0xFFFFFF, 0.1) : B(0xFFFFFF, 0.5), mx - len / 2.0, my - t / 2.0 + 2.0, len, t - 4.0, s.Square ? 0.0 : 2.5);
			Box(dc, own, mx - len / 2.0 + 2.5, my - q / 2.0, q, q, r);
			dc.PushOpacity(0.7);
			Box(dc, ink, mx - len / 2.0 + q + 5.0, my - 1.0, len - q - 9.0, 2.0, 1.0);
			dc.Pop();
			return;
		}
		double rise = s.Hop == i ? 9.0 : 0.0;
		if (s.Grown >= 0)
		{
			double grow = Math.Abs(i - s.Grown) switch { 0 => 1.62, 1 => 1.3, 2 => 1.08, _ => 1.0 };
			rise += q * (grow - 1.0) / 2.0;
			double side = Math.Sign(i - s.Grown) * (Math.Abs(i - s.Grown) == 1 ? q * 0.3 : Math.Abs(i - s.Grown) >= 2 ? q * 0.5 : 0.0);
			if (s.Upright) { my += side; } else { mx += side; }
			q *= grow;
			r *= grow;
		}
		(mx, my) = s.Edge switch { "Top" => (mx, my + rise), "Left" => (mx + rise, my), "Right" => (mx - rise, my), _ => (mx, my - rise) };
		Box(dc, B(0x000000, 0.18), mx - q / 2.0, my - q / 2.0 + 0.8, q, q, r);
		Box(dc, own, mx - q / 2.0, my - q / 2.0, q, q, r);
		Box(dc, B(0xFFFFFF, 0.85), mx - q * 0.2, my - q * 0.2, q * 0.4, q * 0.4, i % 2 == 0 ? q : r * 0.4);
		if (i < 3 || s.Hop == i)
		{
			Point p = at(a + len / 2.0, s.Edge is "Top" or "Left" ? 2.0 : t - 2.0);
			if (s.Square) { Box(dc, ink, p.X - 3.0, p.Y - 0.3, 6.0, 1.3); } else { dc.DrawEllipse(ink, null, p, 0.9, 0.9); }
		}
	}

	private static (Brush? Body, Pen? Rim) BodyOf(Scene s, Color accent, string body, string paint)
	{
		Pen rim = P(s.Dark ? B(0xFFFFFF, 0.24) : B(0xFFFFFF, 0.8), 0.7);
		if (body == "None" || paint == "Transparent")
		{
			return (null, null);
		}
		if (paint == "Start")
		{
			return (B(Color.FromArgb(body == GlassBack.SolidId ? (byte)255 : (byte)190, accent.R, accent.G, accent.B)), rim);
		}
		if (s.Style == StyleKind.Windows81 && s.Square)
		{
			return (B(accent), null);
		}
		return body switch
		{
			GlassBack.ClearId => (s.Dark ? B(0x14161B, 0.22) : B(0xFFFFFF, 0.24), rim),
			GlassBack.SolidId => (s.Dark ? B(0x1A1B1F) : B(0xFFFFFF), null),
			"Native" => (s.Dark ? B(0x202126, 0.94) : B(0xEEF0F5, 0.94), null),
			_ => (s.Dark ? B(0x4D4753, 0.86) : B(0xF6F0EE, 0.84), rim)
		};
	}

	private static Brush Ink(Scene s, Color? on = null)
	{
		bool pale = on is Color c ? 0.3 * c.R + 0.59 * c.G + 0.11 * c.B < 150.0 : s.Dark || s.Style == StyleKind.Windows81 && s.Square;
		return pale ? B(0xF6F3F0) : B(0x2A2A2E);
	}

	private static void MenuBar(DrawingContext dc, Scene s)
	{
		Box(dc, s.Dark ? B(0x17181C, 0.6) : B(0xFCFAF9, 0.66), 0.0, 0.0, Scene.W, MenuHeight);
		Brush ink = Ink(s);
		double y = MenuHeight / 2.0;
		Logo(dc, s, 7.0, y, 5.4, ink, Colors.Gray);
		Box(dc, ink, 14.0, y - 1.0, 17.0, 2.0, 1.0);
		dc.PushOpacity(0.55);
		Box(dc, ink, 36.0, y - 0.9, 10.0, 1.8, 0.9);
		Box(dc, ink, 51.0, y - 0.9, 12.0, 1.8, 0.9);
		dc.Pop();
		double x = Scene.W - 5.0;
		if (s.Quick && !s.QuickFirst) { Box(dc, null, x - 6.0, y - 2.2, 5.6, 4.2, 1.2, P(ink, 0.8)); x -= 10.0; }
		double words = s.Date ? 30.0 : 15.0;
		Text(dc, s.Date ? "1 Jan  10:24" : "10:24", x - words / 2.0, y, 5.4, ink);
		x -= words + 3.0;
		if (s.Quick && s.QuickFirst) { Box(dc, null, x - 6.0, y - 2.2, 5.6, 4.2, 1.2, P(ink, 0.8)); x -= 10.0; }
		for (int i = 1; i >= 0; i--) { TraySign(dc, s, i, x - 3.0, y, 5.4, ink); x -= 8.0; }
		if (s.Search == "Menu") { Loupe(dc, x - 3.0, y, 4.6, ink); x -= 8.0; }
		if (s.Meter) { Meter(dc, x - 8.0, y, 14.0, ink, B(0x76B487).Color); }
	}

	// ----- small signs

	private static void Logo(DrawingContext dc, Scene s, double x, double y, double q, Brush ink, Color accent)
	{
		if (s.Sign != null)
		{
			ImageBrush mask = new ImageBrush(s.Sign) { Stretch = Stretch.Uniform };
			mask.Freeze();
			q *= 1.2;
			dc.PushOpacityMask(mask);
			Box(dc, ink, x - q / 2.0, y - q / 2.0, q, q);
			dc.Pop();
			return;
		}
		if (s.Style == StyleKind.Mac || s.Joined || s.Menu)
		{
			for (int i = 0; i < 9; i++)
			{
				Box(dc, ink, x - q / 2.0 + i % 3 * q * 0.37, y - q / 2.0 + i / 3 * q * 0.37, q * 0.26, q * 0.26, q * 0.08);
			}
			return;
		}
		if (s.Style == StyleKind.Windows7)
		{
			dc.DrawEllipse(B(0x3E6FB5), P(B(0xFFFFFF, 0.6), 0.7), new Point(x, y), q * 0.72, q * 0.72);
			ink = B(0xFFFFFF);
			q *= 0.66;
		}
		double one = q * 0.46;
		foreach ((double dx, double dy) in new[] { (-1.0, -1.0), (1.0, -1.0), (-1.0, 1.0), (1.0, 1.0) })
		{
			Box(dc, s.Style == StyleKind.Windows11 ? B(0x5E86D8) : ink, x + (dx < 0.0 ? -q / 2.0 : q / 2.0 - one), y + (dy < 0.0 ? -q / 2.0 : q / 2.0 - one), one, one, s.Style == StyleKind.Windows11 ? 0.6 : 0.0);
		}
	}

	private static void Loupe(DrawingContext dc, double x, double y, double q, Brush ink)
	{
		Pen p = P(ink, Math.Max(0.8, q * 0.14));
		dc.DrawEllipse(null, p, new Point(x - q * 0.1, y - q * 0.1), q * 0.33, q * 0.33);
		dc.DrawLine(p, new Point(x + q * 0.16, y + q * 0.16), new Point(x + q * 0.42, y + q * 0.42));
	}

	private static void TraySign(DrawingContext dc, Scene s, int which, double x, double y, double q, Brush ink)
	{
		if (which == 0)
		{
			// the network: arcs as lines, or the filled bars of Windows 8.1
			if (s.OldSigns)
			{
				for (int i = 0; i < 4; i++)
				{
					double h = q * (0.28 + i * 0.2);
					Box(dc, ink, x - q * 0.46 + i * q * 0.25, y + q * 0.42 - h, q * 0.18, h);
				}
				return;
			}
			Pen p = P(ink, s.FullSigns ? q * 0.19 : q * 0.12);
			for (int i = 1; i <= 2; i++)
			{
				double r = q * 0.3 * i;
				StreamGeometry arc = new StreamGeometry();
				using (StreamGeometryContext g = arc.Open())
				{
					g.BeginFigure(new Point(x - r * 0.72, y + q * 0.3 - r * 0.72), false, false);
					g.ArcTo(new Point(x + r * 0.72, y + q * 0.3 - r * 0.72), new Size(r, r), 0.0, false, SweepDirection.Clockwise, true, false);
				}
				arc.Freeze();
				dc.DrawGeometry(null, p, arc);
			}
			dc.DrawEllipse(ink, null, new Point(x, y + q * 0.3), q * 0.1, q * 0.1);
			return;
		}
		// the speaker
		StreamGeometry horn = new StreamGeometry();
		using (StreamGeometryContext g = horn.Open())
		{
			g.BeginFigure(new Point(x - q * 0.44, y - q * 0.14), s.OldSigns || s.FullSigns, true);
			g.PolyLineTo(new[] { new Point(x - q * 0.24, y - q * 0.14), new Point(x + q * 0.02, y - q * 0.36), new Point(x + q * 0.02, y + q * 0.36), new Point(x - q * 0.24, y + q * 0.14), new Point(x - q * 0.44, y + q * 0.14) }, true, false);
		}
		horn.Freeze();
		Pen line = P(ink, q * 0.1);
		dc.DrawGeometry(s.OldSigns || s.FullSigns ? ink : null, line, horn);
		StreamGeometry wave = new StreamGeometry();
		using (StreamGeometryContext g = wave.Open())
		{
			g.BeginFigure(new Point(x + q * 0.2, y - q * 0.2), false, false);
			g.ArcTo(new Point(x + q * 0.2, y + q * 0.2), new Size(q * 0.26, q * 0.26), 0.0, false, SweepDirection.Clockwise, true, false);
		}
		wave.Freeze();
		dc.DrawGeometry(null, line, wave);
	}

	private static void Meter(DrawingContext dc, double x, double y, double w, Brush ink, Color accent)
	{
		for (int i = 0; i < 2; i++)
		{
			double top = y - 2.6 + i * 3.4;
			dc.PushOpacity(0.28);
			Box(dc, ink, x - w / 2.0, top, w, 2.0, 1.0);
			dc.Pop();
			Box(dc, i == 0 ? B(0x76B487) : B(0xE29A5A), x - w / 2.0, top, w * (i == 0 ? 0.4 : 0.66), 2.0, 1.0);
		}
	}

	private static void Clock(DrawingContext dc, Scene s, double x, double y, Brush ink)
	{
		if (s.Upright)
		{
			Text(dc, "10", x, y - 2.6, 5.4, ink);
			Text(dc, "24", x, y + 2.6, 5.4, ink);
			return;
		}
		if (!s.Date)
		{
			Text(dc, "10:24", x, y, 5.6, ink);
			return;
		}
		Text(dc, "10:24", x, y - 2.7, 5.0, ink);
		Text(dc, "1/1/27", x, y + 3.0, 4.4, ink);
	}

	private static readonly Dictionary<(string, double, Brush), FormattedText> Words = new Dictionary<(string, double, Brush), FormattedText>();

	private static void Text(DrawingContext dc, string text, double x, double y, double size, Brush ink, bool left = false)
	{
		if (!Words.TryGetValue((text, size, ink), out FormattedText? t))
		{
			Words[(text, size, ink)] = t = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size, ink, 2.0);
		}
		dc.DrawText(t, new Point(left ? x : x - t.Width / 2.0, y - t.Height / 2.0));
	}

	// ----- windows

	private static double RadiusOf(StyleKind k) => k switch { StyleKind.Mac => 6.0, StyleKind.Windows11 => 4.5, StyleKind.Windows7 => 3.0, _ => 0.0 };

	private static Brush Sheet(Scene s, bool glass) => glass ? s.Dark ? B(0x2B2A31, 0.66) : B(0xF8F3F1, 0.66) : s.Dark ? B(0x1D1E22) : B(0xFFFFFF);

	private static void Shade(DrawingContext dc, Rect w, double r)
	{
		for (int i = 3; i >= 1; i--)
		{
			Box(dc, B(0x000000, 0.07), w.X - i * 1.3, w.Y - i * 0.5, w.Width + i * 2.6, w.Height + i * 2.4, r + i * 1.3);
		}
	}

	private static void Win(DrawingContext dc, Scene s, Rect w, Color accent, bool full, double opacity = 1.0)
	{
		double r = full ? 0.0 : s.Square && s.Style != StyleKind.Windows7 ? 0.0 : RadiusOf(s.Style);
		dc.PushOpacity(opacity);
		if (s.Shadow && !full)
		{
			Shade(dc, w, r);
		}
		Box(dc, Sheet(s, s.Glass), w.X, w.Y, w.Width, w.Height, r, full ? null : P(s.Dark ? B(0xFFFFFF, 0.2) : B(0x000000, 0.12), 0.6));
		double head = 9.0 + s.ButtonSize;
		dc.PushClip(new RectangleGeometry(w, r, r));
		if (s.OnlyTitle)
		{
			Box(dc, s.Dark ? B(0x1D1E22) : B(0xFFFFFF), w.X, w.Y + head + 1.0, w.Width, w.Height - head - 1.0);
		}
		if (s.PaleTitle)
		{
			Box(dc, B(0xFFFFFF), w.X, w.Y, w.Width, head + 1.0);
		}
		else if (s.Style is StyleKind.Windows81 or StyleKind.Windows7)
		{
			Box(dc, s.Style == StyleKind.Windows81 ? B(accent) : s.Dark ? B(0x3B5A82, s.Tint + 0.15) : B(0x7FA9DC, s.Tint + 0.15), w.X, w.Y, w.Width, head + 1.0);
		}
		dc.Pop();
		Buttons(dc, s, s.WinButtons ? StyleKind.Windows11 : s.Style, w, head);
		Brush line = s.Dark ? B(0xFFFFFF, 0.2) : B(0x000000, 0.16);
		double x = w.X + 8.0, y = w.Y + head + 8.0;
		Box(dc, B(accent), x, y, Math.Min(38.0, w.Width * 0.34), 4.0, r > 0.0 ? 2.0 : 0.0);
		for (int i = 0; i < 12 && y + 10.0 + i * 7.0 < w.Bottom - 6.0; i++)
		{
			Box(dc, line, x, y + 10.0 + i * 7.0, (w.Width - 16.0) * (i % 3 == 2 ? 0.55 : i % 3 == 1 ? 0.94 : 0.82), 2.6, 1.3);
		}
		dc.Pop();
	}

	private static void Buttons(DrawingContext dc, Scene s, StyleKind style, Rect w, double head)
	{
		double q = s.ButtonSize switch { 0 => 3.6, 2 => 6.2, _ => 4.8 }, y = w.Y + head / 2.0 + 0.5;
		if (style == StyleKind.Mac)
		{
			int[] lights = s.ButtonsLeft ? new[] { 0xFF5F57, 0xFEBC2E, 0x28C840 } : new[] { 0xFF5F57, 0x28C840, 0xFEBC2E };
			for (int i = 0; i < 3; i++)
			{
				double x = s.ButtonsLeft ? w.X + 5.0 + q / 2.0 + i * (q + 2.6) : w.Right - 5.0 - q / 2.0 - i * (q + 2.6);
				dc.DrawEllipse(B(lights[i]), null, new Point(x, y), q / 2.0, q / 2.0);
			}
			return;
		}
		Brush ink = s.Dark && !s.PaleTitle ? B(0xFFFFFF, 0.8) : B(0x000000, 0.7);
		Pen p = P(ink, 0.8);
		double step = 8.0 + s.ButtonSize, d = 1.5 + s.ButtonSize * 0.35;
		for (int i = 0; i < 3; i++)
		{
			double x = s.ButtonsLeft ? w.X + 6.0 + i * step : w.Right - 6.0 - i * step;
			if (i == 0 && style is StyleKind.Windows81 or StyleKind.Windows7)
			{
				Box(dc, B(0xC75050), x - 6.0, w.Y, 12.0, head * 0.78, style == StyleKind.Windows7 ? 1.5 : 0.0);
				Pen white = P(B(0xFFFFFF), 0.8);
				dc.DrawLine(white, new Point(x - d, y - d - 0.8), new Point(x + d, y + d - 0.8));
				dc.DrawLine(white, new Point(x - d, y + d - 0.8), new Point(x + d, y - d - 0.8));
				continue;
			}
			switch (i)
			{
			case 0:
				dc.DrawLine(p, new Point(x - d, y - d), new Point(x + d, y + d));
				dc.DrawLine(p, new Point(x - d, y + d), new Point(x + d, y - d));
				break;
			case 1:
				Box(dc, null, x - d, y - d, 2.0 * d, 2.0 * d, 0.0, p);
				break;
			default:
				dc.DrawLine(p, new Point(x - d, y), new Point(x + d, y));
				break;
			}
		}
	}

	// A window on its way into its icon.
	private static void Leaving(DrawingContext dc, Scene s, Rect w, Color accent)
	{
		if (s.Leaves == "windows")
		{
			Win(dc, s, new Rect(w.X + 12.0, w.Y + 14.0, w.Width - 24.0, w.Height - 12.0), accent, false, 0.55);
			return;
		}
		Point to = s.Edge switch { "Top" => new Point(108.0, 20.0), "Left" => new Point(20.0, 66.0), "Right" => new Point(196.0, 66.0), _ => new Point(108.0, Scene.H - s.Thick - 2.0) };
		if (s.Leaves == "scale")
		{
			for (int i = 0; i < 3; i++)
			{
				double k = i / 2.0 * 0.72, cx = w.X + w.Width / 2.0, cy = w.Y + w.Height / 2.0 - 8.0;
				double x = cx + (to.X - cx) * k, y = cy + (to.Y - cy) * k, g = 1.0 - k;
				dc.PushTransform(new MatrixTransform(g, 0.0, 0.0, g, x - cx * g, y - cy * g));
				Win(dc, s with { Shadow = i == 2 }, new Rect(w.X, w.Y - 8.0, w.Width, w.Height), accent, false, i == 2 ? 1.0 : 0.22 + i * 0.12);
				dc.Pop();
			}
			return;
		}
		// poured through a neck
		double down = s.Edge == "Top" ? -1.0 : 1.0;
		if (s.Upright)
		{
			double edge = s.Edge == "Left" ? w.X : w.Right;
			StreamGeometry side = new StreamGeometry();
			using (StreamGeometryContext g = side.Open())
			{
				double far = s.Edge == "Left" ? w.Right : w.X;
				g.BeginFigure(new Point(far, w.Y), true, true);
				g.BezierTo(new Point(edge, w.Y), new Point(edge, to.Y - 5.0), new Point(to.X, to.Y - 5.0), true, false);
				g.LineTo(new Point(to.X, to.Y + 5.0), true, false);
				g.BezierTo(new Point(edge, to.Y + 5.0), new Point(edge, w.Bottom), new Point(far, w.Bottom), true, false);
			}
			side.Freeze();
			dc.DrawGeometry(Sheet(s, false), P(B(0x000000, 0.15), 0.6), side);
			return;
		}
		double start = down > 0.0 ? w.Y - 8.0 : w.Bottom + 8.0, mid = start + down * 42.0;
		StreamGeometry pour = new StreamGeometry();
		using (StreamGeometryContext g = pour.Open())
		{
			g.BeginFigure(new Point(w.X, start), true, true);
			g.LineTo(new Point(w.Right, start), true, false);
			g.BezierTo(new Point(w.Right, mid), new Point(to.X + 7.0, mid), new Point(to.X + 6.0, to.Y), true, false);
			g.LineTo(new Point(to.X - 6.0, to.Y), true, false);
			g.BezierTo(new Point(to.X - 7.0, mid), new Point(w.X, mid), new Point(w.X, start), true, false);
		}
		pour.Freeze();
		dc.DrawGeometry(Sheet(s, false), P(B(0x000000, 0.15), 0.6), pour);
		dc.PushClip(pour);
		if (down > 0.0)
		{
			Buttons(dc, s, s.Style, new Rect(w.X, start, w.Width, 40.0), 9.0 + s.ButtonSize);
		}
		for (int i = 0; i < 5; i++)
		{
			Box(dc, i == 0 ? B(accent) : s.Dark ? B(0xFFFFFF, 0.2) : B(0x000000, 0.16), w.X + 10.0 + i * 7.0, start + down * (16.0 + i * 7.0), w.Width - 20.0 - i * 14.0, 2.8, 1.4);
		}
		dc.Pop();
	}

	// ----- a window of files

	private static void FileWindow(DrawingContext dc, Scene s, StyleKind style, Rect w, Color accent)
	{
		double r = RadiusOf(style);
		Shade(dc, w, r);
		bool mac = style == StyleKind.Mac, old = style is StyleKind.Windows81 or StyleKind.Windows7;
		Box(dc, Sheet(s, s.Glass && !old), w.X, w.Y, w.Width, w.Height, r, P(s.Dark ? B(0xFFFFFF, 0.2) : B(0x000000, 0.14), 0.6));
		Brush ink = s.Dark ? B(0xF2EFEC) : B(0x2A2A2E), line = s.Dark ? B(0xFFFFFF, 0.24) : B(0x000000, 0.2), faint = s.Dark ? B(0xFFFFFF, 0.1) : B(0x000000, 0.07);
		double side = w.Width * 0.25, head = mac ? 15.0 : 12.0, top = w.Y;
		Scene plain = s with { ButtonSize = 1 };
		dc.PushClip(new RectangleGeometry(w, r, r));
		if (style == StyleKind.Windows81)
		{
			Box(dc, B(accent), w.X, top, w.Width, head);
		}
		else if (style == StyleKind.Windows7)
		{
			Box(dc, s.Dark ? B(0x2C3A4C) : B(0xBFD4EC), w.X, top, w.Width, head);
		}
		else if (style == StyleKind.Windows11 && s.Tabs)
		{
			Box(dc, faint, w.X, top, w.Width, head);
		}
		if (mac)
		{
			Box(dc, s.Dark ? B(0xFFFFFF, 0.07) : B(0xFFFFFF, 0.6), w.X + 3.0, top + 3.0, side, w.Height - 6.0, 4.0, P(s.Dark ? B(0xFFFFFF, 0.16) : B(0x000000, 0.08), 0.5));
		}
		dc.Pop();
		Buttons(dc, plain with { PaleTitle = false }, style, w, head - (mac ? 4.0 : 2.0));
		double y = top + head;
		if (s.Tabs && !mac)
		{
			Box(dc, s.Dark ? B(0x3A3A40) : B(0xFFFFFF), w.X + 4.0, top + 3.0, 42.0, head - 3.0, old ? 0.0 : 2.0);
			Box(dc, line, w.X + 8.0, top + 6.5, 24.0, 2.4, 1.2);
			Box(dc, line, w.X + 52.0, top + 6.5, 20.0, 2.4, 1.2);
		}
		// the path
		double px = mac ? w.X + side + 9.0 : w.X + 20.0, py = mac ? top + 4.0 : y + 2.5, pw = mac ? w.Width - side - 50.0 : w.Width - 62.0;
		Pen arrow = P(ink, 0.9);
		double ax = mac ? px : w.X + 7.0;
		dc.DrawLine(arrow, new Point(ax + 1.2, py + 1.6), new Point(ax - 1.0, py + 3.8));
		dc.DrawLine(arrow, new Point(ax - 1.0, py + 3.8), new Point(ax + 1.2, py + 6.0));
		if (mac) { px += 7.0; pw -= 7.0; }
		Box(dc, faint, px, py, pw, 7.6, old ? 0.0 : mac ? 3.8 : 2.0);
		if (s.AsText)
		{
			Text(dc, @"C:\Users\You\Pictures", px + 4.0, py + 3.7, 5.2, ink, left: true);
		}
		else
		{
			double x0 = px + 4.0;
			foreach (double len in new[] { 13.0, 18.0, 15.0 })
			{
				Box(dc, line, x0, py + 2.7, len, 2.3, 1.1);
				x0 += len + 3.0;
				if (len != 15.0)
				{
					dc.DrawLine(P(ink, 0.6), new Point(x0, py + 2.4), new Point(x0 + 1.4, py + 3.8));
					dc.DrawLine(P(ink, 0.6), new Point(x0 + 1.4, py + 3.8), new Point(x0, py + 5.2));
				}
				x0 += 4.4;
			}
		}
		if (mac && s.Tabs)
		{
			Box(dc, s.Dark ? B(0xFFFFFF, 0.12) : B(0xFFFFFF, 0.85), w.X + side + 7.0, py + 11.0, (w.Width - side - 14.0) / 2.0, 7.0, 3.5);
			Box(dc, line, w.X + side + 22.0, py + 13.4, 22.0, 2.2, 1.1);
			Box(dc, line, w.X + side + 22.0 + (w.Width - side - 14.0) / 2.0, py + 13.4, 22.0, 2.2, 1.1);
		}
		// the places at the side
		double first = mac ? top + 9.0 : py + 13.0;
		int[] colours = { 0xE2B458, 0x6F8FD8, 0x76B487, 0xCB6C6C, 0x9B82C6, 0x8A9099 };
		for (int i = 0; i < 9 && first + i * 9.0 + 7.0 < w.Bottom - 4.0; i++)
		{
			double yy = first + i * 9.0;
			if (i == 2)
			{
				Box(dc, style == StyleKind.Mac || style == StyleKind.Windows11 ? faint : B(Color.FromArgb(70, accent.R, accent.G, accent.B)), w.X + (mac ? 5.0 : 3.0), yy - 1.4, side - (mac ? 4.0 : 3.0), 8.0, old ? 0.0 : 2.0);
			}
			double sx = w.X + (mac ? 9.0 : 7.0);
			if (s.SidePictures)
			{
				Folder(dc, sx, yy, 6.0, B(colours[i % colours.Length]));
			}
			else
			{
				Box(dc, null, sx + 0.4, yy + 0.6, 4.8, 4.2, i % 3 == 1 ? 2.4 : 0.9, P(mac ? B(accent) : ink, 0.9));
			}
			Box(dc, line, sx + 9.0, yy + 1.5, 15.0 + i * 5 % 9, 2.3, 1.1);
		}
		if (!mac)
		{
			Box(dc, faint, w.X + side + 2.0, py + 10.0, 0.7, w.Bottom - py - 10.0);
		}
		Contents(dc, s, style, new Rect(w.X + side + 8.0, py + (mac && s.Tabs ? 21.0 : 13.0), w.Width - side - 14.0, w.Bottom - 5.0 - py - (mac && s.Tabs ? 21.0 : 13.0)), ink, line, faint, accent);
	}

	private static void Folder(DrawingContext dc, double x, double y, double q, Brush b)
	{
		Box(dc, b, x, y, q * 0.45, q * 0.4, q * 0.1);
		Box(dc, b, x, y + q * 0.14, q, q * 0.72, q * 0.12);
	}

	private static void Sheet(DrawingContext dc, double x, double y, double q, Brush line, bool dark)
	{
		Box(dc, dark ? B(0xE9E6E2) : B(0xFFFFFF), x + q * 0.12, y, q * 0.76, q * 0.94, q * 0.08, P(line, 0.5));
		Box(dc, B(0x9AA0AA), x + q * 0.26, y + q * 0.3, q * 0.48, q * 0.09);
		Box(dc, B(0x9AA0AA), x + q * 0.26, y + q * 0.52, q * 0.48, q * 0.09);
	}

	private static void Contents(DrawingContext dc, Scene s, StyleKind style, Rect w, Brush ink, Brush line, Brush faint, Color accent)
	{
		Brush folder = style == StyleKind.Mac ? B(0x5FA3E6) : B(0xE9B94E);
		bool IsFolder(int i) => s.FilesFirst ? i < 3 : i % 3 == 1;
		dc.PushClip(new RectangleGeometry(w));
		switch (s.View)
		{
		case FileView.Icons:
		case FileView.Tiles:
			bool tiles = s.View == FileView.Tiles;
			double cw = tiles ? w.Width / 2.0 : w.Width / 4.0, ch = tiles ? 20.0 : 30.0;
			for (int i = 0; i < 12; i++)
			{
				int across = tiles ? 2 : 4;
				double x = w.X + i % across * cw, y = w.Y + 2.0 + i / across * ch, q = tiles ? 14.0 : 18.0, ix = tiles ? x + 2.0 : x + (cw - q) / 2.0;
				if (IsFolder(i)) { Folder(dc, ix, y + 1.0, q, folder); } else { Sheet(dc, ix, y, q, line, s.Dark); }
				if (tiles)
				{
					Box(dc, line, x + 20.0, y + 3.0, 26.0, 2.4, 1.2);
					Box(dc, faint, x + 20.0, y + 8.0, 18.0, 2.2, 1.1);
				}
				else
				{
					Box(dc, line, x + (cw - 16.0) / 2.0, y + 20.5, 16.0, 2.3, 1.1);
				}
			}
			break;
		case FileView.Columns:
			double one = w.Width / 3.0;
			for (int c = 0; c < 3; c++)
			{
				for (int i = 0; i < (c == 2 ? 4 : 7); i++)
				{
					double y = w.Y + 1.0 + i * 9.5;
					if (i == c + 1 && c < 2)
					{
						Box(dc, B(accent), w.X + c * one, y - 1.3, one - 3.0, 8.0, style is StyleKind.Mac or StyleKind.Windows11 ? 2.0 : 0.0);
					}
					Folder(dc, w.X + c * one + 2.0, y, 5.6, folder);
					Box(dc, i == c + 1 && c < 2 ? B(0xFFFFFF, 0.9) : line, w.X + c * one + 10.0, y + 1.6, one - 20.0 - i * 3 % 7, 2.3, 1.1);
				}
				if (c > 0)
				{
					Box(dc, faint, w.X + c * one - 1.6, w.Y - 2.0, 0.7, w.Height);
				}
			}
			break;
		default:
			double step = s.Close ? 8.0 : 11.5;
			string[] kinds = { ".jpg", ".txt", ".pdf", ".mp4" };
			for (int i = 0; i < 14; i++)
			{
				double y = w.Y + 1.0 + i * step;
				bool faded = s.Hidden && i == 3;
				if (i == 2 && !s.Ends)
				{
					Box(dc, style is StyleKind.Windows81 or StyleKind.Windows7 ? B(Color.FromArgb(70, accent.R, accent.G, accent.B)) : faint, w.X - 2.0, y - (step - 6.0) / 2.0, w.Width + 2.0, step, style is StyleKind.Mac or StyleKind.Windows11 ? 2.0 : 0.0);
				}
				dc.PushOpacity(faded ? 0.4 : 1.0);
				if (IsFolder(i) && !s.Ends) { Folder(dc, w.X + 2.0, y, 6.4, folder); } else { Sheet(dc, w.X + 2.0, y, 6.4, line, s.Dark); }
				double words = 30.0 - i * 5 % 11;
				Box(dc, line, w.X + 12.0, y + 1.9, words, 2.4, 1.2);
				if (s.Ends)
				{
					Text(dc, kinds[i % 4], w.X + 13.0 + words, y + 2.6, 5.6, B(accent), left: true);
				}
				Box(dc, faint, w.X + w.Width * 0.55, y + 1.9, 16.0, 2.2, 1.1);
				Box(dc, faint, w.X + w.Width * 0.82, y + 1.9, 12.0, 2.2, 1.1);
				dc.Pop();
			}
			break;
		}
		dc.Pop();
	}

	// ----- what opens over the desktop

	private static void DrawWidgets(DrawingContext dc, Scene s, Color accent)
	{
		double x = Scene.W - 62.0, y = s.Menu ? 15.0 : 8.0, r = s.Square ? 0.0 : 5.0;
		Brush card = s.Dark ? B(0x1B1D23, 0.72) : B(0xFFFFFF, 0.76), ink = s.Dark ? B(0xF2EFEC) : B(0x2A2A2E);
		Box(dc, card, x, y, 26.0, 26.0, r);
		dc.DrawEllipse(null, P(ink, 0.9), new Point(x + 13.0, y + 13.0), 8.0, 8.0);
		dc.DrawLine(P(ink, 0.9), new Point(x + 13.0, y + 13.0), new Point(x + 13.0, y + 8.0));
		dc.DrawLine(P(B(accent), 0.9), new Point(x + 13.0, y + 13.0), new Point(x + 17.0, y + 15.0));
		Box(dc, card, x + 30.0, y, 26.0, 26.0, r);
		dc.DrawEllipse(B(0xF0B24A), null, new Point(x + 43.0, y + 10.0), 4.5, 4.5);
		Text(dc, "18°", x + 43.5, y + 20.0, 6.0, ink);
		Box(dc, card, x, y + 30.0, 56.0, 26.0, r);
		for (int i = 0; i < 15; i++)
		{
			dc.DrawEllipse(i == 8 ? B(accent) : ink, null, new Point(x + 8.0 + i % 5 * 10.0, y + 37.0 + i / 5 * 6.5), i == 8 ? 2.4 : 0.9, i == 8 ? 2.4 : 0.9);
		}
	}

	private static void DrawPanel(DrawingContext dc, Scene s, Color accent)
	{
		if (s.Panel.Length == 0)
		{
			return;
		}
		(Brush? body, Pen? rim) = BodyOf(s with { Style = s.Style == StyleKind.Windows81 ? StyleKind.Windows11 : s.Style }, accent, s.PanelBody == "None" ? GlassBack.GlassId : s.PanelBody, "Wallpaper");
		Brush ink = s.Dark ? B(0xF2EFEC) : B(0x2A2A2E), line = s.Dark ? B(0xFFFFFF, 0.26) : B(0x000000, 0.22);
		double r = s.Square ? 0.0 : 6.0, bar = s.BarGone ? 0.0 : s.Thick + 6.0, top = (s.Menu ? MenuHeight : 0.0) + 3.0;
		switch (s.Panel)
		{
		case "start":
		{
			double w = s.Style == StyleKind.Windows7 ? 78.0 : 86.0, h = s.Style == StyleKind.Windows7 ? 92.0 : 84.0, x, y;
			if (s.Menu) { (x, y) = (4.0, top); }
			else if (s.Edge == "Top") { (x, y) = (s.Center ? (Scene.W - w) / 2.0 : 4.0, bar); }
			else if (s.Edge == "Left") { (x, y) = (bar, s.Center ? (Scene.H - h) / 2.0 : 4.0); }
			else if (s.Edge == "Right") { (x, y) = (Scene.W - bar - w, s.Center ? (Scene.H - h) / 2.0 : 4.0); }
			else { (x, y) = (s.Center ? (Scene.W - w) / 2.0 : s.Square ? 0.0 : 4.0, Scene.H - bar - h + (s.Square ? 6.0 : 0.0)); }
			Shade(dc, new Rect(x, y, w, h), r);
			Box(dc, body, x, y, w, h, s.Style == StyleKind.Windows7 ? 3.0 : r, rim);
			if (s.Style == StyleKind.Windows7)
			{
				Box(dc, s.Dark ? B(0x26282E) : B(0xFFFFFF), x + 3.0, y + 3.0, 44.0, h - 6.0, 1.0);
				for (int i = 0; i < 7; i++)
				{
					Box(dc, B(Apps[i % Apps.Length]), x + 6.0, y + 7.0 + i * 10.0, 6.6, 6.6, 1.2);
					Box(dc, line, x + 16.0, y + 9.2 + i * 10.0, 20.0 + i * 3 % 7, 2.3, 1.1);
					Box(dc, B(0xFFFFFF, 0.75), x + 52.0, y + 9.2 + i * 10.0, 18.0 - i * 3 % 7, 2.3, 1.1);
				}
				Box(dc, s.Dark ? B(0x3A3D45) : B(0xEEF1F5), x + 6.0, y + h - 12.0, 38.0, 6.6, 1.0);
				return;
			}
			Box(dc, s.Dark ? B(0xFFFFFF, 0.1) : B(0x000000, 0.06), x + 6.0, y + 6.0, w - 12.0, 8.0, s.Square ? 0.0 : 4.0);
			Loupe(dc, x + 11.0, y + 10.0, 4.6, ink);
			for (int i = 0; i < 20; i++)
			{
				Box(dc, B(Apps[(i * 5 + i / 5) % Apps.Length]), x + 8.0 + i % 5 * 15.0, y + 20.0 + i / 5 * 15.0, 9.6, 9.6, s.Square ? 0.0 : 2.6);
			}
			return;
		}
		case "search":
		{
			double w = 104.0, x = (Scene.W - w) / 2.0, y = 30.0;
			Shade(dc, new Rect(x, y, w, 56.0), r);
			Box(dc, body, x, y, w, 56.0, r, rim);
			Loupe(dc, x + 10.0, y + 9.0, 7.0, ink);
			Text(dc, "pho", x + 18.0, y + 8.6, 7.4, ink, left: true);
			Box(dc, line, x + 5.0, y + 17.0, w - 10.0, 0.6);
			for (int i = 0; i < 3; i++)
			{
				if (i == 0) { Box(dc, B(Color.FromArgb(110, accent.R, accent.G, accent.B)), x + 4.0, y + 20.0, w - 8.0, 11.0, s.Square ? 0.0 : 2.6); }
				Box(dc, B(Apps[i + 1]), x + 8.0, y + 22.0 + i * 11.0, 7.0, 7.0, s.Square ? 0.0 : 1.8);
				Box(dc, line, x + 20.0, y + 24.3 + i * 11.0, 38.0 - i * 7.0, 2.5, 1.2);
			}
			return;
		}
		case "pane":
		case "charms":
		case "switcher":
		{
			double w = s.Panel == "pane" ? 62.0 : s.Panel == "charms" ? 20.0 : 34.0, x = s.Panel == "switcher" ? 0.0 : Scene.W - w;
			Box(dc, s.Panel == "pane" ? body : s.Dark ? B(0x111214, 0.92) : B(0x1C1D21, 0.92), x, 0.0, w, Scene.H);
			if (s.Panel == "pane")
			{
				Box(dc, s.Dark ? B(0xFFFFFF, 0.1) : B(0xFFFFFF), x + 6.0, 14.0, w - 12.0, 9.0);
				Loupe(dc, x + w - 11.0, 18.5, 4.8, ink);
				for (int i = 0; i < 6; i++)
				{
					Box(dc, B(Apps[i]), x + 6.0, 31.0 + i * 13.0, 8.0, 8.0);
					Box(dc, line, x + 18.0, 33.8 + i * 13.0, 30.0 - i * 5 % 11, 2.4, 1.2);
				}
				return;
			}
			for (int i = 0; i < (s.Panel == "charms" ? 5 : 3); i++)
			{
				if (s.Panel == "charms")
				{
					dc.DrawEllipse(null, P(B(0xFFFFFF, 0.9), 1.1), new Point(x + 10.0, 26.0 + i * 20.0), 3.6, 3.6);
				}
				else
				{
					Box(dc, B(Apps[i + 1]), x + 5.0, 10.0 + i * 24.0, 24.0, 17.0);
				}
			}
			return;
		}
		case "snap":
		{
			Box(dc, body, 66.0, top, 84.0, 20.0, r, rim);
			for (int i = 0; i < 3; i++)
			{
				double x = 71.0 + i * 26.0, y = top + 4.0;
				Brush on = B(Color.FromArgb(200, accent.R, accent.G, accent.B));
				Box(dc, i == 1 ? on : line, x, y, i == 2 ? 13.0 : 10.0, 12.0, 1.4);
				Box(dc, line, x + (i == 2 ? 14.2 : 11.2), y, i == 2 ? 7.0 : 10.0, i == 2 ? 5.4 : 12.0, 1.4);
				if (i == 2) { Box(dc, line, x + 14.2, y + 6.6, 7.0, 5.4, 1.4); }
			}
			Box(dc, B(Color.FromArgb(70, accent.R, accent.G, accent.B)), 4.0, top + 24.0, 102.0, Scene.H - bar - top - 26.0, s.Square ? 0.0 : 5.0, P(B(accent), 0.9));
			return;
		}
		case "list":
		case "listbefore":
		{
			// a group of pins over the dock: soft rows, or the coloured ones of before
			bool now = s.Panel == "list";
			double w = 58.0, h = 50.0, x = (Scene.W - w) / 2.0, y = Scene.H - bar - h;
			Shade(dc, new Rect(x, y, w, h), r);
			Box(dc, body, x, y, w, h, r, rim);
			Box(dc, ink, x + 6.5, y + 6.5, 17.0, 2.2, 1.1);
			for (int i = 0; i < 3; i++)
			{
				double at = y + 13.0 + i * 11.5;
				if (!now || i == 1)
				{
					Box(dc, now ? B(s.Dark ? 0xFFF1E2 : 0x2A1C10, 0.2) : B(0x0A4D83), x + 4.0, at, w - 8.0, 10.5, now ? 3.0 : 0.0);
				}
				Box(dc, B(new[] { 0x4C9BE8, 0xE8A33C, 0x5BB974 }[i]), x + 7.0, at + 2.25, 6.0, 6.0, 1.6);
				Box(dc, now || s.Dark ? ink : B(0x1F1A16), x + 16.5, at + 4.3, new[] { 24.0, 30.0, 19.0 }[i], 1.9, 0.95);
			}
			return;
		}
		case "corners":
			foreach ((double x, double y) in new[] { (0.0, 0.0), (Scene.W, 0.0), (0.0, Scene.H), (Scene.W, Scene.H) })
			{
				dc.DrawEllipse(B(Color.FromArgb(90, accent.R, accent.G, accent.B)), null, new Point(x, y), 24.0, 24.0);
				dc.DrawEllipse(B(accent), null, new Point(x, y), 11.0, 11.0);
			}
			return;
		}
	}

	private static void StartTiles(DrawingContext dc, Scene s, Color accent)
	{
		bool whole = s.Square || s.Style == StyleKind.Windows81;
		Box(dc, B(Mix(accent, 0x101014, s.Dark ? 0.62 : 0.3)), 0.0, 0.0, Scene.W, Scene.H);
		Text(dc, "Start", 16.0, 13.0, 11.0, B(0xFFFFFF), left: true);
		double q = s.SmallTiles ? 18.0 : 23.0, gap = 2.4, x0 = 16.0, y0 = 27.0;
		// 0 a small place, 1 a wide tile
		string[] rows = s.Packed ? new[] { "1.01.010", "01.1.001", "1.001.10", "001.101." } : new[] { "1.0 1.01", "01. 01.0", "1.0 1.1.", "0 1.1.01" };
		int colour = 0;
		for (int y = 0; y < rows.Length; y++)
		{
			for (int x = 0; x < rows[y].Length; x++)
			{
				if (rows[y][x] is '0' or '1')
				{
					double w = rows[y][x] == '1' ? 2.0 * q + gap : q, px = x0 + x * (q + gap), py = y0 + y * (q + gap);
					Box(dc, B(Apps[colour++ * 5 % Apps.Length]), px, py, w, q, whole ? 0.0 : 3.0);
					Box(dc, B(0xFFFFFF, 0.9), px + w / 2.0 - q * 0.17, py + q * 0.3, q * 0.34, q * 0.34, colour % 2 == 0 ? q : 0.8);
				}
			}
		}
	}

	private static Color Mix(Color a, int rgb, double t)
	{
		Color b = B(rgb).Color;
		return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
	}

	// The way the pointer goes.
	private static void DrawArrow(DrawingContext dc, Scene s, Color accent)
	{
		if (s.Arrow.Length == 0)
		{
			return;
		}
		(Point from, Point to) = s.Arrow switch { "corner" => (new Point(44.0, 10.0), new Point(44.0, 66.0)), "edge" => (new Point(92.0, 66.0), new Point(42.0, 66.0)), _ => (new Point(Scene.W - 30.0, 66.0), new Point(Scene.W - 78.0, 66.0)) };
		Vector d = to - from;
		d.Normalize();
		Vector n = new Vector(-d.Y, d.X);
		foreach ((Brush b, double w) in new[] { ((Brush)B(0x000000, 0.35), 5.4), (B(0xFFFFFF), 3.0) })
		{
			Pen p = P(b, w);
			dc.DrawLine(p, from, to);
			dc.DrawLine(p, to, to - d * 10.0 + n * 8.0);
			dc.DrawLine(p, to, to - d * 10.0 - n * 8.0);
		}
	}
}

// One picture. Another scene fades in over the one before.
internal sealed class SceneView : FrameworkElement
{
	private static readonly DependencyProperty InProperty = DependencyProperty.Register("In", typeof(double), typeof(SceneView), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

	private readonly Color _accent;

	private readonly double _radius;

	private Scene _now;

	private Scene? _was;

	internal Scene Now => _now;

	internal SceneView(Scene s, double width, Color accent, double radius)
	{
		(_now, _accent, _radius) = (s, accent, radius);
		Width = width;
		Height = Math.Round(width * Scene.H / Scene.W);
		IsHitTestVisible = false;
		SnapsToDevicePixels = true;
	}

	internal void Show(Scene s)
	{
		if (s == _now)
		{
			return;
		}
		(_was, _now) = (_now, s);
		if (!IsVisible || Motion.Mode == MotionMode.Off)
		{
			_was = null;
			BeginAnimation(InProperty, null);
			InvalidateVisual();
			return;
		}
		DoubleAnimation fade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160.0)) { FillBehavior = FillBehavior.Stop };
		fade.Completed += delegate
		{
			_was = null;
			InvalidateVisual();
		};
		BeginAnimation(InProperty, fade);
	}

	protected override void OnRender(DrawingContext dc)
	{
		Size size = new Size(ActualWidth, ActualHeight);
		if (size.Width < 1.0)
		{
			return;
		}
		dc.PushClip(new RectangleGeometry(new Rect(size), _radius, _radius));
		if (_was != null)
		{
			SceneArt.Draw(dc, _was, size, _accent);
			dc.PushOpacity((double)GetValue(InProperty));
		}
		SceneArt.Draw(dc, _now, size, _accent);
		if (_was != null)
		{
			dc.Pop();
		}
		dc.Pop();
	}
}
