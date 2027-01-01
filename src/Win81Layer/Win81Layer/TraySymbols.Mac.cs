#nullable enable

using System;
using System.Windows;
using System.Windows.Media;

namespace Win81Layer;

// The same signs as a Mac's menu bar has them: full shapes instead of thin lines, two switches for the Control Center, a fan for
// Wi-Fi, angle brackets for a cable, a full speaker, a lying battery. Drawn here on a grid of 20, so they are sharp at every size.
internal sealed class BatteryPicture : System.Windows.Controls.Image
{
	internal BatteryPicture(ImageSource image)
	{
		Source = image;
		SnapsToDevicePixels = true;
		SetResourceReference(WidthProperty, "TB.Win81TrayIconSize");
		SetResourceReference(OpacityProperty, "TB.SystemGlyphOpacity");
	}
}

internal static partial class TraySymbols
{
	internal const string MacId = "Mac";

	private static bool? _mac;

	internal static bool Mac => _mac ??= Style(SettingsStore.FastSnapshot.TraySymbols) == MacId;

	private delegate void Sketch(DrawingGroup full, DrawingGroup faint, Brush ink);

	private static ImageSource Mine(string name, int px, bool day, Sketch sketch)
	{
		string key = px + ":mac " + name + ":" + day;
		if (Cache.TryGetValue(key, out ImageSource? cached))
		{
			return cached;
		}
		DrawingGroup g = new DrawingGroup(), full = new DrawingGroup(), faint = new DrawingGroup { Opacity = Behind };
		g.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0.0, 0.0, px, px))));
		full.Transform = faint.Transform = new ScaleTransform(px / 20.0, px / 20.0);
		sketch(full, faint, day ? Daylight.Ink : Brushes.White);
		if (faint.Children.Count > 0)
		{
			g.Children.Add(faint);
		}
		g.Children.Add(full);
		DrawingImage image = new DrawingImage(g);
		image.Freeze();
		Cache[key] = image;
		return image;
	}

	// (the plane of the Action Center's tile, on this grid)
	private static ImageSource MacPlane(int px, bool day) => Mine("plane", px, day, delegate(DrawingGroup full, DrawingGroup faint, Brush ink)
	{
		Geometry plane = Geometry.Parse("M 21.6,12 C 21.6,11.1 20.8,10.5 19.8,10.5 L 14.8,10.5 L 9.8,3 L 7.6,3 L 10.4,10.5 L 5.8,10.5 L 3.9,7.8 L 2.3,7.8 L 3.4,12 L 2.3,16.2 L 3.9,16.2 L 5.8,13.5 L 10.4,13.5 L 7.6,21 L 9.8,21 L 14.8,13.5 L 19.8,13.5 C 20.8,13.5 21.6,12.9 21.6,12 Z").Clone();
		plane.Transform = new ScaleTransform(20.0 / 24.0, 20.0 / 24.0);
		Fill(full, ink, plane);
	});

	private static Pen Round(Brush ink, double width) => new Pen(ink, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };

	private static void Fill(DrawingGroup g, Brush ink, Geometry shape) => g.Children.Add(new GeometryDrawing(ink, null, shape));

	private static Geometry Without(Geometry a, Geometry b) => new CombinedGeometry(GeometryCombineMode.Exclude, a, b);

	private static Geometry With(Geometry a, Geometry b) => new CombinedGeometry(GeometryCombineMode.Union, a, b);

	private static Geometry Dot(double x, double y, double r) => new EllipseGeometry(new Point(x, y), r, r);

	private static Geometry Stroke(Geometry line, double width) => line.GetWidenedPathGeometry(Round(Brushes.White, width), 0.01, ToleranceType.Absolute);

	private static Geometry Lines(params Point[] p)
	{
		PathFigure f = new PathFigure { StartPoint = p[0] };
		f.Segments.Add(new PolyLineSegment(p[1..], isStroked: true));
		return new PathGeometry(new[] { f });
	}

	// A piece of a circle around (x, y), degrees to both sides of the direction "to" (0 is up, 90 is right).
	private static Geometry Arc(double x, double y, double r, double to, double half)
	{
		Point At(double a) => new Point(x + r * Math.Sin(a * Math.PI / 180.0), y - r * Math.Cos(a * Math.PI / 180.0));
		PathFigure f = new PathFigure { StartPoint = At(to - half) };
		f.Segments.Add(new ArcSegment(At(to + half), new Size(r, r), 0.0, half > 90.0, SweepDirection.Clockwise, isStroked: true));
		return new PathGeometry(new[] { f });
	}

	// Over it from the upper left to the lower right, with a gap at both sides: it is off.
	private static Geometry Crossed(Geometry shape)
	{
		Geometry line = Lines(new Point(4.0, 3.6), new Point(16.2, 16.6));
		return With(Without(shape, Stroke(line, 4.6)), Stroke(line, 1.6));
	}

	// Two switches: above one that is off, below one that is on.
	private static ImageSource MacControls(int px, bool day)
	{
		string key = px + ":mac controls:" + day;
		if (Cache.TryGetValue(key, out ImageSource? cached))
		{
			return cached;
		}
		Brush ink = day ? Daylight.Ink : Brushes.White;
		// (on whole pixels, or the gap between them would be a grey smear)
		double u = px / 20.0, h = Math.Round(7.0 * u), gap = Math.Max(1.0, Math.Round(u)), w = Math.Round(14.0 * u), x = Math.Round((px - w) / 2.0), y = Math.Floor((px - 2.0 * h - gap) / 2.0), r = h / 2.0, line = 0.17 * h;
		Rect off = new Rect(x, y, w, h), on = new Rect(x, y + h + gap, w, h), inside = Rect.Inflate(off, -line, -line);
		DrawingGroup g = new DrawingGroup();
		g.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0.0, 0.0, px, px))));
		Fill(g, ink, Without(new RectangleGeometry(off, r, r), new RectangleGeometry(inside, r - line, r - line)));
		Fill(g, ink, Dot(off.Left + r, off.Top + r, 0.26 * h));
		Fill(g, ink, Without(new RectangleGeometry(on, r, r), Dot(on.Right - r, on.Top + r, 0.28 * h)));
		DrawingImage image = new DrawingImage(g);
		image.Freeze();
		Cache[key] = image;
		return image;
	}

	private static Geometry Fan(int part) => part == 0
		? Geometry.Parse("M 10,16.1 L 7.9,13.7 A 3.1,3.1 0 0 1 12.1,13.7 Z").GetWidenedPathGeometry(Round(Brushes.White, 0.7), 0.01, ToleranceType.Absolute) is Geometry edge ? With(edge, Geometry.Parse("M 10,16.1 L 7.9,13.7 A 3.1,3.1 0 0 1 12.1,13.7 Z")) : Geometry.Empty
		: Stroke(Arc(10.0, 16.1, part == 1 ? 7.1 : 11.2, 0.0, part == 1 ? 39.0 : 41.0), 1.9);

	private static Geometry Exclaims(double top, double foot) => With(Stroke(Lines(new Point(10.0, top), new Point(10.0, foot - 3.1)), 1.8), Dot(10.0, foot, 1.1));

	private static ImageSource MacWifi(int bars, bool off, bool warn, int px, bool day) => Mine("wifi" + (off ? "-" : warn ? "!" : Math.Clamp(bars, 1, 3)), px, day, delegate(DrawingGroup full, DrawingGroup faint, Brush ink)
	{
		Geometry all = With(With(Fan(0), Fan(1)), Fan(2));
		if (off)
		{
			Fill(full, ink, Crossed(all));
			return;
		}
		if (warn)
		{
			Fill(faint, ink, Without(all, Stroke(Lines(new Point(10.0, 8.2), new Point(10.0, 17.0)), 4.8)));
			Fill(full, ink, Exclaims(8.2, 16.2));
			return;
		}
		for (int i = 0; i < 3; i++)
		{
			Fill(i < Math.Clamp(bars, 1, 3) ? full : faint, ink, Fan(i));
		}
	});

	private static ImageSource MacCable(bool off, bool warn, int px, bool day) => Mine("cable" + (off ? "-" : warn ? "!" : ""), px, day, delegate(DrawingGroup full, DrawingGroup faint, Brush ink)
	{
		Geometry sides = With(Stroke(Lines(new Point(5.7, 5.5), new Point(2.0, 10.0), new Point(5.7, 14.5)), 1.7), Stroke(Lines(new Point(14.3, 5.5), new Point(18.0, 10.0), new Point(14.3, 14.5)), 1.7));
		if (warn)
		{
			Fill(full, ink, With(sides, Exclaims(5.4, 14.2)));
			return;
		}
		Geometry all = With(sides, With(Dot(7.0, 10.0, 1.1), With(Dot(10.0, 10.0, 1.1), Dot(13.0, 10.0, 1.1))));
		Fill(full, ink, off ? Crossed(all) : all);
	});

	private static ImageSource MacSpeaker(int waves, bool muted, int px, bool day) => Mine("sound" + (muted ? -1 : waves), px, day, delegate(DrawingGroup full, DrawingGroup faint, Brush ink)
	{
		(Geometry shape, Geometry? rest) = Speaker(waves, muted);
		Fill(full, ink, shape);
		if (rest != null)
		{
			Fill(faint, ink, rest);
		}
	});

	// What is lit, and the waves behind it that are not. Grid of 20.
	internal static (Geometry Full, Geometry? Faint) Speaker(int waves, bool muted)
	{
		double x = muted ? 3.4 : 0.0;
		Geometry body = Geometry.Parse(FormattableString.Invariant($"M {x + 2.5},8.1 L {x + 4.7},8.1 L {x + 8.1},5.1 L {x + 8.1},14.9 L {x + 4.7},11.9 L {x + 2.5},11.9 Z"));
		body = With(body, Stroke(body, 1.3));
		if (muted)
		{
			body = Crossed(body);
			body.Freeze();
			return (body, null);
		}
		Geometry? rest = null;
		for (int i = 0; i < 3; i++)
		{
			Geometry wave = Stroke(Arc(6.6, 10.0, 4.9 + 2.8 * i, 90.0, 31.0 + 5.0 * i), 1.35);
			if (i < waves)
			{
				body = With(body, wave);
			}
			else
			{
				rest = rest == null ? wave : With(rest, wave);
			}
		}
		body.Freeze();
		rest?.Freeze();
		return (body, rest);
	}

	// For the panels' signs (ActionCenter.Signs): a shape's edge as a shape of its own, one made larger, one cut out of another.
	internal static Geometry Edge(Geometry shape, double width) => shape.GetWidenedPathGeometry(Round(Brushes.White, width), 0.01, ToleranceType.Absolute);

	internal static Geometry Grown(Geometry shape, double by) => With(shape, Edge(shape, by));

	internal static Geometry Cut(Geometry a, Geometry b) => Without(a, b);

	// The Wi-Fi sign on a tile: crossed out while it is off.
	internal static ImageSource Wifi(int bars, bool off, bool warn, int px, bool day) => MacWifi(bars, off, warn, px, day);

	private static ImageSource MacHeadphones(int px, bool day) => Mine("ears", px, day, delegate(DrawingGroup full, DrawingGroup faint, Brush ink)
	{
		Fill(full, ink, With(Stroke(Geometry.Parse("M 3.3,12.5 L 3.3,10.6 A 6.7,6.7 0 0 1 16.7,10.6 L 16.7,12.5"), 1.6), With(new RectangleGeometry(new Rect(2.5, 11.0, 3.6, 5.8), 1.5, 1.5), new RectangleGeometry(new Rect(13.9, 11.0, 3.6, 5.8), 1.5, 1.5))));
	});

	// percent is rounded to what one can tell apart at this size.
	internal static ImageSource? Battery(int percent, bool charging, bool saver, int px, bool day = false)
	{
		if (!Mac)
		{
			return null;
		}
		int steps = Math.Clamp((int)Math.Ceiling(percent / 5.0), 1, 20);
		bool low = percent <= 20 && !charging;
		return Mine("battery" + steps + (charging ? "+" : low ? "-" : "") + (saver ? "s" : ""), px, day, delegate(DrawingGroup full, DrawingGroup faint, Brush ink)
		{
			Rect body = new Rect(1.0, 5.5, 16.0, 9.0);
			Geometry shape = new RectangleGeometry(body, 2.8, 2.8), nub = Geometry.Parse("M 17.9,8.3 A 1.9,1.9 0 0 1 17.9,11.7 Z");
			Geometry part = steps == 20 ? shape : new CombinedGeometry(GeometryCombineMode.Intersect, shape, new RectangleGeometry(new Rect(body.X, body.Y, body.Width * steps / 20.0, body.Height)));
			Geometry rest = With(shape, nub);
			Brush level = saver ? Tone(0xFF, 0xC8, 0x2E) : low ? Tone(0xFF, 0x5A, 0x4A) : ink;
			if (charging)
			{
				Geometry bolt = Geometry.Parse("M 10.3,3.6 L 5.9,10.7 L 8.7,10.7 L 7.7,16.4 L 12.1,9.3 L 9.3,9.3 Z"), around = With(bolt, Stroke(bolt, 2.2));
				(part, rest) = (Without(part, around), Without(rest, around));
				Fill(full, ink, bolt);
			}
			Fill(faint, ink, rest);
			Fill(full, level, part);
		});
	}

	private static Brush Tone(byte r, byte g, byte b)
	{
		SolidColorBrush s = new SolidColorBrush(Color.FromRgb(r, g, b));
		s.Freeze();
		return s;
	}
}
