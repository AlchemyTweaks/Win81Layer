#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

internal enum ShowTool
{
	Pen = 1,
	Line,
	Arrow,
	Box,
	Ellipse,
	Marker,
	Text,
	Blur
}

// What one draws on.
internal enum ShowGround
{
	Screen,
	White,
	Black
}

// One thing that was drawn, in places of the picture and not of the window: it stays where it belongs at every size.
internal sealed class ShowMark
{
	internal ShowTool Tool;

	internal bool Light;              // the marker: what is under it stays readable

	internal Color Color;

	internal double Width;            // of the line; for a text the height of its letters

	internal readonly List<Point> Points = new List<Point>();   // the way of the pen; for the rest where it begins and ends

	internal string Text = "";

	internal Point A => Points[0];

	internal Point B => Points[^1];

	internal Rect Box => new Rect(A, B);

	// (a click that did not move leaves a dot of the pen and nothing else)
	internal bool Empty => Tool switch
	{
		ShowTool.Text => Text.Trim().Length == 0,
		ShowTool.Pen => Points.Count == 0,
		_ => Points.Count < 2 || (A - B).Length < 2.0
	};
}

// The colours, by their first letters. They are to be seen on everything: clear ones, as on a board.
internal static class ShowInks
{
	internal static readonly (string Name, Key Key, Color Color)[] All =
	{
		("Red", Key.R, Color.FromRgb(0xFF, 0x3B, 0x30)),
		("Orange", Key.O, Color.FromRgb(0xFF, 0x95, 0x00)),
		("Yellow", Key.Y, Color.FromRgb(0xFF, 0xCC, 0x00)),
		("Green", Key.G, Color.FromRgb(0x34, 0xC7, 0x59)),
		("Blue", Key.B, Color.FromRgb(0x0A, 0x84, 0xFF)),
		("Pink", Key.P, Color.FromRgb(0xFF, 0x2D, 0x92))
	};

	internal static int Of(string? name) => Math.Max(0, Array.FindIndex(All, c => c.Name == name));
}

internal static class ShowPaint
{
	internal static readonly Typeface Hand = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

	private const byte Through = 0x6E;

	internal static void Draw(DrawingContext dc, ShowMark m, ShowShot? shot, Size whole)
	{
		if (m.Points.Count == 0)
		{
			return;
		}
		SolidColorBrush ink = PhotosGlass.Solid(m.Light ? Color.FromArgb(Through, m.Color.R, m.Color.G, m.Color.B) : m.Color);
		switch (m.Tool)
		{
		case ShowTool.Pen:
		case ShowTool.Marker:
			if (Still(m.Points))
			{
				dc.DrawEllipse(ink, null, m.A, m.Width / 2.0, m.Width / 2.0);
			}
			else
			{
				dc.DrawGeometry(null, PenOf(ink, m.Width), Way(m.Points, 0, m.Points.Count, last: true));
			}
			break;
		case ShowTool.Line:
			dc.DrawLine(PenOf(ink, m.Width), m.A, m.B);
			break;
		case ShowTool.Arrow:
			dc.DrawGeometry(ink, null, Arrow(m.A, m.B, m.Width));
			break;
		case ShowTool.Box:
			double r = Math.Min(m.Width * 1.1, Math.Min(m.Box.Width, m.Box.Height) / 2.0);
			dc.DrawRoundedRectangle(m.Light ? ink : null, m.Light ? null : PenOf(ink, m.Width), m.Box, r, r);
			break;
		case ShowTool.Ellipse:
			dc.DrawEllipse(m.Light ? ink : null, m.Light ? null : PenOf(ink, m.Width), new Point(m.Box.X + m.Box.Width / 2.0, m.Box.Y + m.Box.Height / 2.0), m.Box.Width / 2.0, m.Box.Height / 2.0);
			break;
		case ShowTool.Text:
			dc.DrawGeometry(ink, null, Written(m.Text, m.Width, m.A));
			break;
		case ShowTool.Blur:
			if (shot != null)
			{
				double k = Math.Min(8.0, Math.Min(m.Box.Width, m.Box.Height) / 2.0);
				dc.PushClip(new RectangleGeometry(m.Box, k, k));
				dc.DrawImage(shot.Soft, new Rect(whole));
				dc.Pop();
			}
			break;
		}
	}

	private static bool Still(List<Point> way) => way.Count < 2 || way.TrueForAll(p => (p - way[0]).Length < 0.5);

	internal static Pen PenOf(Brush ink, double width)
	{
		Pen p = new Pen(ink, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
		p.Freeze();
		return p;
	}

	// The way of the hand without its corners: through the middles between the points, each point pulls the line towards itself.
	internal static Geometry Way(List<Point> p, int from, int to, bool last)
	{
		StreamGeometry g = new StreamGeometry();
		using (StreamGeometryContext c = g.Open())
		{
			c.BeginFigure(from == 0 ? p[0] : Middle(p[from - 1], p[from]), isFilled: false, isClosed: false);
			for (int i = Math.Max(1, from); i < to - 1; i++)
			{
				c.QuadraticBezierTo(p[i], Middle(p[i], p[i + 1]), isStroked: true, isSmoothJoin: true);
			}
			if (last)
			{
				c.LineTo(p[to - 1], isStroked: true, isSmoothJoin: true);
			}
		}
		g.Freeze();
		return g;
	}

	private static Point Middle(Point a, Point b) => new Point((a.X + b.X) / 2.0, (a.Y + b.Y) / 2.0);

	// Thin where it comes from, and a head that grows with the line but is never too small to be seen.
	internal static Geometry Arrow(Point a, Point b, double width)
	{
		Vector d = b - a;
		double all = d.Length, head = Math.Min(all * 0.72, Math.Max(12.0, width * 4.8)), half = head * 0.48, neck = width * 0.6, tail = Math.Max(0.6, width * 0.3);
		d.Normalize();
		Vector n = new Vector(-d.Y, d.X);
		Point foot = b - d * head, in_ = b - d * (head * 0.82);
		StreamGeometry g = new StreamGeometry { FillRule = FillRule.Nonzero };
		using (StreamGeometryContext c = g.Open())
		{
			c.BeginFigure(a + n * tail, isFilled: true, isClosed: true);
			c.LineTo(in_ + n * neck, true, true);
			c.LineTo(foot + n * half, true, true);
			c.LineTo(b, true, true);
			c.LineTo(foot - n * half, true, true);
			c.LineTo(in_ - n * neck, true, true);
			c.LineTo(a - n * tail, true, true);
			c.ArcTo(a + n * tail, new Size(tail, tail), 0.0, false, SweepDirection.Clockwise, true, true);
		}
		g.Freeze();
		return g;
	}

	// Letters as shapes: they are as sharp at eight times their size.
	internal static Geometry Written(string text, double size, Point at)
	{
		Geometry g = Laid(text, size).BuildGeometry(at);
		if (g.CanFreeze)
		{
			g.Freeze();
		}
		return g;
	}

	internal static FormattedText Laid(string text, double size) => new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Hand, size, Brushes.Black, 1.0) { LineHeight = Math.Round(size * 1.26) };

	// Where the next letter will stand.
	internal static Point CaretOf(ShowMark m)
	{
		string[] lines = m.Text.Split('\n');
		FormattedText last = Laid(lines[^1].Length == 0 ? " " : lines[^1], m.Width);
		return new Point(m.A.X + (lines[^1].Length == 0 ? 0.0 : last.WidthIncludingTrailingWhitespace), m.A.Y + (lines.Length - 1) * Math.Round(m.Width * 1.26));
	}

	// What a shape becomes while Shift holds it: a square, a circle, a line in steps of 45 degrees.
	internal static Point Straight(ShowTool tool, Point a, Point b)
	{
		Vector d = b - a;
		if (tool is ShowTool.Line or ShowTool.Arrow)
		{
			double turn = Math.Round(Math.Atan2(d.Y, d.X) / (Math.PI / 4.0)) * (Math.PI / 4.0), far = d.X * Math.Cos(turn) + d.Y * Math.Sin(turn);
			return new Point(a.X + Math.Cos(turn) * far, a.Y + Math.Sin(turn) * far);
		}
		double most = Math.Max(Math.Abs(d.X), Math.Abs(d.Y));
		return new Point(a.X + (d.X < 0.0 ? -most : most), a.Y + (d.Y < 0.0 ? -most : most));
	}
}

// What was drawn on one ground, and the way back.
internal sealed class ShowPage
{
	private static readonly ShowMark[] None = Array.Empty<ShowMark>();

	private readonly List<ShowMark[]> _past = new List<ShowMark[]> { None };

	private int _at;

	internal ShowMark[] Marks => _past[_at];

	internal bool CanUndo => _at > 0;

	internal bool CanRedo => _at < _past.Count - 1;

	private void Becomes(ShowMark[] now)
	{
		_past.RemoveRange(_at + 1, _past.Count - _at - 1);
		_past.Add(now);
		if (_past.Count > 200)
		{
			_past.RemoveAt(0);
		}
		_at = _past.Count - 1;
	}

	internal void Add(ShowMark m) => Becomes(Marks.Append(m).ToArray());

	internal bool Clear()
	{
		if (Marks.Length == 0)
		{
			return false;
		}
		Becomes(None);
		return true;
	}

	internal bool Undo()
	{
		if (!CanUndo)
		{
			return false;
		}
		_at--;
		return true;
	}

	internal bool Redo()
	{
		if (!CanRedo)
		{
			return false;
		}
		_at++;
		return true;
	}

	// Found again on a screen of another size: as large as it fits there, in the middle.
	internal void Fits(Size was, Size now)
	{
		if (was == now || was.Width <= 0.0 || was.Height <= 0.0)
		{
			return;
		}
		double k = Math.Min(now.Width / was.Width, now.Height / was.Height), x = (now.Width - was.Width * k) / 2.0, y = (now.Height - was.Height * k) / 2.0;
		foreach (ShowMark m in _past.SelectMany(all => all).Distinct())
		{
			for (int i = 0; i < m.Points.Count; i++)
			{
				m.Points[i] = new Point(x + m.Points[i].X * k, y + m.Points[i].Y * k);
			}
			m.Width *= k;
		}
	}
}

// The ground, and everything drawn on it, each thing a picture of its own: what is there already is not made again for a new one.
internal sealed class ShowStage : FrameworkElement
{
	private readonly DrawingVisual _ground = new DrawingVisual(), _spot = new DrawingVisual();

	private readonly ContainerVisual _world = new ContainerVisual(), _marks = new ContainerVisual(), _live = new ContainerVisual();

	private readonly MatrixTransform _seen = new MatrixTransform();

	private readonly Dictionary<ShowMark, DrawingVisual> _drawn = new Dictionary<ShowMark, DrawingVisual>();

	private ShowShot? _shot;

	private ShowGround _on;

	internal ShowStage()
	{
		Focusable = true;
		FocusVisualStyle = null;
		ClipToBounds = true;
		_world.Transform = _seen;
		_world.Children.Add(_ground);
		_world.Children.Add(_marks);
		_world.Children.Add(_live);
		AddVisualChild(_world);
		AddVisualChild(_spot);
		RenderOptions.SetBitmapScalingMode(_world, BitmapScalingMode.Linear);
	}

	protected override int VisualChildrenCount => 2;

	protected override Visual GetVisualChild(int i) => i == 0 ? _world : _spot;

	protected override void OnRender(DrawingContext dc) => dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));

	internal ShowShot? Shot => _shot;

	internal ShowGround On => _on;

	internal static readonly SolidColorBrush White = PhotosGlass.Solid(Color.FromRgb(0xFC, 0xFC, 0xFA)), Black = PhotosGlass.Solid(Color.FromRgb(0x12, 0x13, 0x14));

	internal void Takes(ShowShot? shot, ShowGround on, Size whole)
	{
		(_shot, _on) = (shot, on);
		using (DrawingContext dc = _ground.RenderOpen())
		{
			if (on != ShowGround.Screen)
			{
				dc.DrawRectangle(on == ShowGround.White ? White : Black, null, new Rect(whole));
			}
			else if (shot != null)
			{
				dc.DrawImage(shot.Picture, new Rect(whole));
			}
		}
	}

	internal void Look(Matrix m)
	{
		if (_seen.Matrix != m)
		{
			_seen.Matrix = m;
		}
	}

	internal Matrix Seen => _seen.Matrix;

	internal void Shows(ShowMark[] marks, Size whole)
	{
		// (the ones that stay keep their pictures)
		HashSet<ShowMark> now = new HashSet<ShowMark>(marks);
		foreach (ShowMark gone in _drawn.Keys.Where(m => !now.Contains(m)).ToArray())
		{
			_drawn.Remove(gone);
		}
		_marks.Children.Clear();
		foreach (ShowMark m in marks)
		{
			if (!_drawn.TryGetValue(m, out DrawingVisual? v))
			{
				_drawn[m] = v = new DrawingVisual();
				using DrawingContext dc = v.RenderOpen();
				ShowPaint.Draw(dc, m, _shot, whole);
			}
			_marks.Children.Add(v);
		}
	}

	// ----- what is being drawn now

	private const int Piece = 40;

	private int _from;

	// The pen's line in pieces: only the last one is made again while it grows, however long it becomes.
	internal void Draws(ShowMark? m, Size whole, bool caret = false)
	{
		if (m == null)
		{
			_live.Children.Clear();
			_from = 0;
			return;
		}
		if (m.Tool == ShowTool.Pen && !m.Light)
		{
			if (_live.Children.Count == 0)
			{
				_from = 0;
				_live.Children.Add(new DrawingVisual());
			}
			Pen pen = ShowPaint.PenOf(PhotosGlass.Solid(m.Color), m.Width);
			while (m.Points.Count - _from > Piece + 2)
			{
				using (DrawingContext dc = ((DrawingVisual)_live.Children[^1]).RenderOpen())
				{
					dc.DrawGeometry(null, pen, ShowPaint.Way(m.Points, _from, _from + Piece + 1, last: false));
				}
				_from += Piece;
				_live.Children.Add(new DrawingVisual());
			}
			using (DrawingContext dc = ((DrawingVisual)_live.Children[^1]).RenderOpen())
			{
				if (m.Points.Count == 1)
				{
					ShowPaint.Draw(dc, m, _shot, whole);
				}
				else
				{
					dc.DrawGeometry(null, pen, ShowPaint.Way(m.Points, _from, m.Points.Count, last: true));
				}
			}
			return;
		}
		if (_live.Children.Count != 1)
		{
			_live.Children.Clear();
			_live.Children.Add(new DrawingVisual());
		}
		using (DrawingContext dc = ((DrawingVisual)_live.Children[0]).RenderOpen())
		{
			if (!m.Empty)
			{
				ShowPaint.Draw(dc, m, _shot, whole);
			}
			if (caret)
			{
				Point c = ShowPaint.CaretOf(m);
				double w = Math.Max(1.5, m.Width / 16.0);
				dc.DrawRoundedRectangle(PhotosGlass.Solid(m.Color), null, new Rect(c.X + w * 0.5, c.Y + m.Width * 0.16, w, m.Width * 1.0), w / 2.0, w / 2.0);
			}
		}
	}

	internal int QaPieces => _live.Children.Count;

	// ----- light around the mouse, and the rest of the screen a little darker. One rectangle with a hole in it, larger than any
	// screen: it is drawn once and then only put somewhere else.

	private double _spotSize;

	internal void Spot(Point? at, double radius, double strength)
	{
		if (at is not Point p || strength <= 0.0)
		{
			if (_spotSize != 0.0)
			{
				_spotSize = 0.0;
				using (_spot.RenderOpen()) { }
			}
			return;
		}
		if (_spotSize != radius)
		{
			_spotSize = radius;
			double far = Math.Max(ActualWidth, ActualHeight) * 2.0 + 64.0;
			RadialGradientBrush b = new RadialGradientBrush { MappingMode = BrushMappingMode.Absolute, Center = default, GradientOrigin = default, RadiusX = radius * 1.06, RadiusY = radius * 1.06 };
			b.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0x00, 0x00, 0x00), 0.0));
			b.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0x00, 0x00, 0x00), 0.93));
			b.GradientStops.Add(new GradientStop(Color.FromArgb(0xA6, 0x08, 0x08, 0x0A), 1.0));
			b.Freeze();
			using DrawingContext dc = _spot.RenderOpen();
			dc.DrawRectangle(b, null, new Rect(-far, -far, far * 2.0, far * 2.0));
		}
		_spot.Offset = new Vector(p.X, p.Y);
		_spot.Opacity = Math.Min(1.0, strength);
	}

	// ----- the picture that is copied or saved: what is seen, without the bar

	internal BitmapSource Made(int w, int h)
	{
		RenderTargetBitmap r = new RenderTargetBitmap(w, h, 96.0 * w / ActualWidth, 96.0 * h / ActualHeight, PixelFormats.Pbgra32);
		r.Render(this);
		r.Freeze();
		return r;
	}

	internal void Forget()
	{
		_shot = null;
		_drawn.Clear();
		_marks.Children.Clear();
		_live.Children.Clear();
		using (_ground.RenderOpen()) { }
		using (_spot.RenderOpen()) { }
	}
}
