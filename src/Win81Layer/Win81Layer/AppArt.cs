#nullable enable

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// The pictures of the launcher's own small programs, drawn here in every size: a tile as the style shapes it (a Mac's rounded
// square, Windows 11's, the flat square of 8.1, the glossy one of 7) and the program's sign on it.
internal static class AppArt
{
	private static readonly Dictionary<(string, int, StyleKind), ImageSource> Made = new Dictionary<(string, int, StyleKind), ImageSource>();

	internal static readonly string[] All = { "notes", "photos", "calc", "play", "run", "reg", "pol", "svc", "tsk", "seek", "about", "app" };

	internal static ImageSource Of(string id, int size, StyleKind? kind = null)
	{
		StyleKind k = kind ?? ShellStyle.Now;
		lock (Made)
		{
			if (Made.TryGetValue((id, size, k), out ImageSource? have))
			{
				return have;
			}
			DrawingVisual v = new DrawingVisual();
			using (DrawingContext dc = v.RenderOpen())
			{
				dc.PushTransform(new ScaleTransform(size / 64.0, size / 64.0));
				Draw(dc, id, k);
				dc.Pop();
			}
			RenderTargetBitmap b = new RenderTargetBitmap(size, size, 96.0, 96.0, PixelFormats.Pbgra32);
			b.Render(v);
			b.Freeze();
			return Made[(id, size, k)] = b;
		}
	}

	// On a board of 64 by 64.
	internal static void Draw(DrawingContext dc, string id, StyleKind kind)
	{
		(int top, int foot) = id switch
		{
			"notes" => (0xFDFCF9, 0xE9E4DA),
			"photos" => (0xFFFFFF, 0xE6E9EE),
			"calc" => (0x4A4A4E, 0x1F1F22),
			"play" => (0x3A2E4D, 0x17121F),
			"run" => (0x4C525C, 0x23262B),
			"reg" => (0x3D7FD6, 0x1B4A94),
			"pol" => (0x6E7B8C, 0x39434F),
			"tsk" => (0xD98A3D, 0x96510F),
			"seek" => (0x4E9C7C, 0x1F5A45),
			"app" => (0xF7F8FA, 0xD9DDE3),
			"about" => (0x59A7F5, 0x2467C4),
			_ => (0x8A8F98, 0x4A4E56)
		};
		double edge = kind == StyleKind.Windows81 ? 2.0 : 4.0, r = kind switch { StyleKind.Mac => 13.0, StyleKind.Windows11 => 9.0, StyleKind.Windows7 => 5.0, _ => 0.0 };
		Rect tile = new Rect(edge, edge, 64.0 - 2.0 * edge, 64.0 - 2.0 * edge);
		if (kind != StyleKind.Windows81)
		{
			dc.DrawRoundedRectangle(Solid(0x000000, 0x30), null, new Rect(tile.X, tile.Y + 1.5, tile.Width, tile.Height), r, r);
		}
		dc.DrawRoundedRectangle(kind == StyleKind.Windows81 ? Solid(Mix(top, foot, 0.5)) : Fall(top, foot), null, tile, r, r);
		dc.PushClip(new RectangleGeometry(tile, r, r));
		switch (id)
		{
		case "notes": Notes(dc); break;
		case "photos": Photos(dc); break;
		case "calc": Calc(dc, kind); break;
		case "play": Play(dc); break;
		case "run": Run(dc); break;
		case "reg": Reg(dc); break;
		case "pol": Pol(dc); break;
		case "tsk": Clock(dc); break;
		case "seek": Seek(dc); break;
		case "app": App(dc); break;
		case "about": About(dc); break;
		default: Gears(dc); break;
		}
		if (kind == StyleKind.Windows7)
		{
			StreamGeometry shine = new StreamGeometry();
			using (StreamGeometryContext c = shine.Open())
			{
				c.BeginFigure(new Point(0.0, 0.0), true, true);
				c.LineTo(new Point(64.0, 0.0), true, false);
				c.LineTo(new Point(64.0, 24.0), true, false);
				c.BezierTo(new Point(44.0, 33.0), new Point(20.0, 33.0), new Point(0.0, 24.0), true, false);
			}
			dc.DrawGeometry(Solid(0xFFFFFF, 0x38), null, shine);
		}
		dc.Pop();
		if (kind != StyleKind.Windows81)
		{
			// light along the upper edge
			LinearGradientBrush rim = new LinearGradientBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF), 90.0);
			dc.DrawRoundedRectangle(null, new Pen(rim, 1.0), new Rect(tile.X + 0.5, tile.Y + 0.5, tile.Width - 1.0, tile.Height - 1.0), Math.Max(0.0, r - 0.5), Math.Max(0.0, r - 0.5));
		}
	}

	// an i in a ring
	private static void About(DrawingContext dc)
	{
		dc.DrawEllipse(null, new Pen(Solid(0xFFFFFF), 3.6), new Point(32.0, 32.0), 16.5, 16.5);
		dc.DrawEllipse(Solid(0xFFFFFF), null, new Point(32.0, 24.4), 2.7, 2.7);
		dc.DrawRoundedRectangle(Solid(0xFFFFFF), null, new Rect(29.8, 29.6, 4.4, 11.4), 2.0, 2.0);
	}

	// a window: a program without a picture of its own
	private static void App(DrawingContext dc)
	{
		Rect at = new Rect(13.0, 16.0, 38.0, 32.0);
		dc.PushClip(new RectangleGeometry(at, 4.0, 4.0));
		dc.DrawRectangle(Solid(0xFFFFFF), null, at);
		dc.DrawRectangle(Fall(0x5C9BE8, 0x3A78CB), null, new Rect(at.X, at.Y, at.Width, 9.0));
		dc.DrawRoundedRectangle(Solid(0xC9D3E0), null, new Rect(18.0, 30.0, 11.0, 13.0), 1.5, 1.5);
		dc.DrawRoundedRectangle(Solid(0xDCE3EC), null, new Rect(32.0, 30.0, 14.0, 3.0), 1.5, 1.5);
		dc.DrawRoundedRectangle(Solid(0xDCE3EC), null, new Rect(32.0, 36.0, 10.0, 3.0), 1.5, 1.5);
		dc.Pop();
		dc.DrawRoundedRectangle(null, new Pen(Solid(0x6B7787, 0x70), 1.0), new Rect(at.X + 0.5, at.Y + 0.5, at.Width - 1.0, at.Height - 1.0), 3.5, 3.5);
	}

	// a sheet with a coloured head, and lines
	private static void Notes(DrawingContext dc)
	{
		dc.DrawRectangle(Fall(0xFFC94A, 0xF2A516), null, new Rect(0.0, 0.0, 64.0, 20.0));
		dc.DrawRectangle(Solid(0x000000, 0x20), null, new Rect(0.0, 20.0, 64.0, 1.0));
		for (int i = 0; i < 3; i++)
		{
			dc.DrawRoundedRectangle(Solid(0x8A8378, 0xB0), null, new Rect(14.0, 29.0 + i * 8.0, i == 2 ? 20.0 : 36.0, 2.6), 1.3, 1.3);
		}
		for (int i = 0; i < 7; i++)
		{
			dc.DrawEllipse(Solid(0xFFFFFF, 0xC8), null, new Point(11.0 + i * 7.0, 15.5), 1.3, 1.3);
		}
	}

	// hills in the evening
	private static void Photos(DrawingContext dc)
	{
		Rect at = new Rect(11.0, 13.0, 42.0, 38.0);
		dc.PushClip(new RectangleGeometry(at, 5.0, 5.0));
		dc.DrawRectangle(Fall(0x5AA9F2, 0xFFD9A6), null, at);
		dc.DrawEllipse(Solid(0xFFF3C4), null, new Point(42.0, 24.0), 5.2, 5.2);
		dc.DrawGeometry(Fall(0x3F8F6B, 0x2A6B50), null, Geometry.Parse("M4,54 L23,28 L38,46 L36,54 Z"));
		dc.DrawGeometry(Fall(0x2E7358, 0x174A37), null, Geometry.Parse("M24,54 L41,34 L60,54 Z"));
		dc.Pop();
		dc.DrawRoundedRectangle(null, new Pen(Solid(0x000000, 0x28), 1.0), new Rect(at.X + 0.5, at.Y + 0.5, at.Width - 1.0, at.Height - 1.0), 4.5, 4.5);
	}

	private static void Calc(DrawingContext dc, StyleKind kind)
	{
		dc.DrawRoundedRectangle(Solid(0xFFFFFF, 0x22), null, new Rect(13.0, 12.0, 38.0, 10.0), 2.5, 2.5);
		dc.DrawRoundedRectangle(Solid(0xFFFFFF, 0xE8), null, new Rect(39.0, 15.2, 9.0, 3.6), 1.4, 1.4);
		for (int row = 0; row < 3; row++)
		{
			for (int col = 0; col < 4; col++)
			{
				Brush b = col == 3 ? Fall(0xFFAE45, 0xF2871A) : Solid(0xF2F2F4, row == 0 ? (byte)0x78 : (byte)0xC8);
				Point at = new Point(17.0 + col * 10.0, 29.5 + row * 10.0);
				double r = kind == StyleKind.Mac ? 3.9 : 1.4;
				dc.DrawRoundedRectangle(b, null, new Rect(at.X - 3.9, at.Y - 3.9, 7.8, 7.8), r, r);
			}
		}
	}

	private static void Play(DrawingContext dc)
	{
		dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(0x70, 0xFF, 0x8A, 0x4C), Color.FromArgb(0x00, 0xFF, 0x8A, 0x4C)), null, new Point(32.0, 32.0), 26.0, 26.0);
		Geometry g = Geometry.Parse("M25.5,20.5 C25.5,18.6 27.5,17.5 29.1,18.5 L46.2,29.6 C48,30.8 48,33.2 46.2,34.4 L29.1,45.5 C27.5,46.5 25.5,45.4 25.5,43.5 Z");
		dc.DrawGeometry(Fall(0xFFC27A, 0xF0653A), null, g);
	}

	private static void Run(DrawingContext dc)
	{
		dc.DrawRoundedRectangle(Solid(0x000000, 0x38), null, new Rect(11.0, 14.0, 42.0, 36.0), 5.0, 5.0);
		Pen p = new Pen(Fall(0xFFCB6B, 0xF29A2E), 4.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
		dc.DrawGeometry(null, p, Geometry.Parse("M19,24.5 L27.5,32 L19,39.5"));
		dc.DrawLine(new Pen(Solid(0xFFFFFF, 0xE0), 4.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new Point(33.0, 40.0), new Point(44.0, 40.0));
	}

	// three cubes
	private static void Reg(DrawingContext dc)
	{
		Cube(dc, 32.0, 21.0, 9.6);
		Cube(dc, 22.2, 37.6, 9.6);
		Cube(dc, 41.8, 37.6, 9.6);
	}

	private static void Cube(DrawingContext dc, double x, double y, double s)
	{
		double a = s * 0.866, h = s * 0.5;
		void Face(int rgb, params Point[] p)
		{
			StreamGeometry g = new StreamGeometry();
			using (StreamGeometryContext c = g.Open())
			{
				c.BeginFigure(p[0], true, true);
				c.PolyLineTo(p[1..], true, false);
			}
			dc.DrawGeometry(Solid(rgb), new Pen(Solid(rgb), 0.5) { LineJoin = PenLineJoin.Round }, g);
		}
		Point m = new Point(x, y);
		Face(0xDDF0FF, m, new Point(x - a, y - h), new Point(x, y - s), new Point(x + a, y - h));
		Face(0x9CCBF7, m, new Point(x - a, y - h), new Point(x - a, y + h), new Point(x, y + s));
		Face(0x64A3E6, m, new Point(x + a, y - h), new Point(x + a, y + h), new Point(x, y + s));
	}

	// a list with ticks
	private static void Pol(DrawingContext dc)
	{
		dc.DrawRoundedRectangle(Solid(0xFFFFFF, 0xF0), null, new Rect(15.0, 12.0, 34.0, 41.0), 4.0, 4.0);
		dc.DrawRoundedRectangle(Solid(0x39434F), null, new Rect(25.0, 9.5, 14.0, 6.0), 2.5, 2.5);
		for (int i = 0; i < 3; i++)
		{
			double y = 24.0 + i * 9.5;
			dc.DrawGeometry(null, new Pen(Solid(i == 2 ? 0xA9B2BD : 0x2FA36B), 2.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Geometry.Parse(FormattableString.Invariant($"M20,{y} L22.4,{y + 2.4} L26.6,{y - 2.4}")));
			dc.DrawRoundedRectangle(Solid(0x66727F, 0xB0), null, new Rect(30.5, y - 1.3, i == 1 ? 9.0 : 13.0, 2.6), 1.3, 1.3);
		}
	}

	// a clock: what starts by itself
	private static void Clock(DrawingContext dc)
	{
		Point m = new Point(32.0, 32.0);
		dc.DrawEllipse(Solid(0x000000, 0x28), null, new Point(32.0, 33.5), 18.0, 18.0);
		dc.DrawEllipse(Fall(0xFFFFFF, 0xE9E4DC), null, m, 18.0, 18.0);
		for (int i = 0; i < 12; i++)
		{
			double a = i * Math.PI / 6.0;
			dc.DrawEllipse(Solid(0x8A8378), null, new Point(m.X + Math.Sin(a) * 14.4, m.Y - Math.Cos(a) * 14.4), i % 3 == 0 ? 1.5 : 0.8, i % 3 == 0 ? 1.5 : 0.8);
		}
		Pen hand = new Pen(Solid(0x3A3632), 2.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
		dc.DrawLine(hand, m, new Point(32.0, 21.5));
		dc.DrawLine(hand, m, new Point(39.5, 36.2));
		dc.DrawEllipse(Solid(0xC2410C), null, m, 2.2, 2.2);
	}

	// a sheet, and a lens over its foot
	private static void Seek(DrawingContext dc)
	{
		dc.DrawRoundedRectangle(Solid(0x000000, 0x24), null, new Rect(15.0, 13.5, 26.0, 34.0), 3.0, 3.0);
		dc.DrawRoundedRectangle(Fall(0xFFFFFF, 0xE8ECEA), null, new Rect(15.0, 12.0, 26.0, 34.0), 3.0, 3.0);
		for (int i = 0; i < 4; i++)
		{
			dc.DrawRoundedRectangle(Solid(0x8FA39A, i == 0 ? (byte)0xFF : (byte)0x90), null, new Rect(20.0, 18.0 + i * 6.0, i == 0 ? 11.0 : 16.0, 2.6), 1.3, 1.3);
		}
		Point m = new Point(38.0, 37.0);
		dc.DrawLine(new Pen(Solid(0x2A322E), 5.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new Point(45.6, 44.6), new Point(51.2, 50.2));
		dc.DrawEllipse(Solid(0xDDF1E8, 0xF0), new Pen(Solid(0x2A322E), 3.4), m, 9.6, 9.6);
		dc.DrawGeometry(null, new Pen(Solid(0xFFFFFF), 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Geometry.Parse("M32.6,36.2 A5.6,5.6 0 0 1 37.2,31.6"));
	}

	// two wheels that turn together
	private static void Gears(DrawingContext dc)
	{
		Gear(dc, new Point(26.0, 27.0), 12.5, 9, 0xF4F5F7, 0xC9CDD4, 0.0);
		Gear(dc, new Point(42.5, 42.5), 8.6, 8, 0xFFC56B, 0xE8912C, 12.0);
	}

	private static void Gear(DrawingContext dc, Point m, double r, int teeth, int top, int foot, double turned)
	{
		StreamGeometry g = new StreamGeometry();
		using (StreamGeometryContext c = g.Open())
		{
			for (int i = 0; i < teeth * 4; i++)
			{
				double a = (i / (teeth * 4.0) * 360.0 + turned) * Math.PI / 180.0, at = i % 4 is 1 or 2 ? r : r * 0.78;
				Point p = new Point(m.X + Math.Cos(a) * at, m.Y + Math.Sin(a) * at);
				if (i == 0)
				{
					c.BeginFigure(p, true, true);
				}
				else
				{
					c.LineTo(p, true, true);
				}
			}
		}
		CombinedGeometry ring = new CombinedGeometry(GeometryCombineMode.Exclude, g, new EllipseGeometry(m, r * 0.34, r * 0.34));
		dc.DrawGeometry(Fall(top, foot), null, ring);
	}

	private static int Mix(int a, int b, double k)
	{
		int C(int s) => (int)(((a >> s) & 0xFF) * (1.0 - k) + ((b >> s) & 0xFF) * k);
		return C(16) << 16 | C(8) << 8 | C(0);
	}

	private static Color Hex(int rgb, byte a = 0xFF) => Color.FromArgb(a, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

	private static Brush Solid(int rgb, byte a = 0xFF)
	{
		SolidColorBrush b = new SolidColorBrush(Hex(rgb, a));
		b.Freeze();
		return b;
	}

	private static Brush Fall(int a, int b)
	{
		LinearGradientBrush g = new LinearGradientBrush(Hex(a), Hex(b), 90.0);
		g.Freeze();
		return g;
	}
}
