#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// The frame to cut a part out of the picture with. Part: what is inside, in shares of what one sees (0 to 1).
internal sealed class PhotosCrop : FrameworkElement
{
	private readonly FilesLook _look;

	private readonly Func<Rect> _lies;       // where the picture is

	private readonly Func<Size> _pixels;     // how large it is, as one sees it

	internal Rect Part { get; private set; } = new Rect(0.0, 0.0, 1.0, 1.0);

	internal double Shape { get; private set; }   // width through height in pixels; 0: free

	internal Action? Changed;

	internal Action? Twice;                  // a double click: take it

	private int _grip = -1;

	private Point _from;

	private Rect _was;

	// what is drawn runs after Part when the frame takes another shape by itself
	private readonly Spring _l = new Spring(0.0, 0.28, 1.0, 0.0005), _t = new Spring(0.0, 0.28, 1.0, 0.0005), _r = new Spring(1.0, 0.28, 1.0, 0.0005), _b = new Spring(1.0, 0.28, 1.0, 0.0005);

	private readonly Spring _lines = new Spring(0.0, 0.22, 1.0, 0.01);

	internal PhotosCrop(FilesLook look, Func<Rect> lies, Func<Size> pixels)
	{
		(_look, _lies, _pixels) = (look, lies, pixels);
		Focusable = true;
		FocusVisualStyle = null;
		ClipToBounds = true;
		AutomationProperties.SetName(this, "Part of the picture to keep");
	}

	private double Per => Shape <= 0.0 ? 0.0 : Shape * _pixels().Height / _pixels().Width;   // the same in shares

	internal void Shapes(double shape)
	{
		Shape = shape;
		if (shape > 0.0)
		{
			double w = Part.Width, h = w / Per;
			if (h > Part.Height)
			{
				(h, w) = (Part.Height, Part.Height * Per);
			}
			Set(new Rect(Part.X + (Part.Width - w) / 2.0, Part.Y + (Part.Height - h) / 2.0, w, h), runs: true);
		}
		else
		{
			Changed?.Invoke();
		}
	}

	// As much as this shape can have of the whole picture.
	internal void Widest()
	{
		Part = new Rect(0.0, 0.0, 1.0, 1.0);
		if (Shape > 0.0)
		{
			Shapes(Shape);
		}
		else
		{
			Set(Part, runs: true);
		}
	}

	internal void Set(Rect part, bool runs = false)
	{
		double least = 0.01, w = Math.Clamp(part.Width, least, 1.0), h = Math.Clamp(part.Height, least, 1.0);
		Part = new Rect(Math.Clamp(part.X, 0.0, 1.0 - w), Math.Clamp(part.Y, 0.0, 1.0 - h), w, h);
		(_l.Target, _t.Target, _r.Target, _b.Target) = (Part.Left, Part.Top, Part.Right, Part.Bottom);
		if (runs && Motion.Enabled && IsVisible)
		{
			Frames.Run(Runs);
		}
		else
		{
			foreach (Spring s in new[] { _l, _t, _r, _b })
			{
				s.Jump(s.Target);
			}
		}
		InvalidateVisual();
		Changed?.Invoke();
	}

	private bool Runs(double dt)
	{
		bool more = _l.Step(dt) | _t.Step(dt) | _r.Step(dt) | _b.Step(dt) | _lines.Step(dt);
		InvalidateVisual();
		return more && IsVisible;
	}

	// The lines of the thirds are there only while something is moved.
	internal void Lines(bool on)
	{
		_lines.Target = on ? 1.0 : 0.0;
		if (Motion.Enabled && IsVisible)
		{
			Frames.Run(Runs);
		}
		else
		{
			_lines.Jump(_lines.Target);
			InvalidateVisual();
		}
	}

	internal double QaLines => _lines.Target;

	// In whole pixels of what one sees.
	internal Int32Rect Pixels
	{
		get
		{
			Size p = _pixels();
			int x = Math.Min((int)p.Width - 1, (int)Math.Round(Part.X * p.Width)), y = Math.Min((int)p.Height - 1, (int)Math.Round(Part.Y * p.Height));
			int w = Math.Clamp((int)Math.Round(Part.Width * p.Width), 1, (int)p.Width - x), h = Math.Clamp((int)Math.Round(Part.Height * p.Height), 1, (int)p.Height - y);
			return new Int32Rect(x, y, w, h);
		}
	}

	private Rect Frame
	{
		get
		{
			Rect l = _lies();
			return new Rect(l.X + Part.X * l.Width, l.Y + Part.Y * l.Height, Part.Width * l.Width, Part.Height * l.Height);
		}
	}

	internal Rect QaFrame => Frame;

	private static readonly Brush Shade = PhotosGlass.Solid(Color.FromArgb(0x9C, 0, 0, 0)), Under = PhotosGlass.Solid(Color.FromArgb(0x40, 0, 0, 0));

	private static Pen Line(Brush b, double w)
	{
		Pen p = new Pen(b, w);
		p.Freeze();
		return p;
	}

	private static readonly Pen Edge = Line(Brushes.White, 1.0), Thirds = Line(PhotosGlass.Solid(Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF)), 1.0);

	protected override void OnRender(DrawingContext dc)
	{
		Rect lies = _lies(), all = new Rect(RenderSize);
		lies.Intersect(all);
		dc.DrawRectangle(Brushes.Transparent, null, all);
		if (lies.IsEmpty)
		{
			return;
		}
		Rect l = _lies();
		double x0 = Math.Round(l.X + _l.Value * l.Width), y0 = Math.Round(l.Y + _t.Value * l.Height), x1 = Math.Max(x0 + 1.0, Math.Round(l.X + _r.Value * l.Width)), y1 = Math.Max(y0 + 1.0, Math.Round(l.Y + _b.Value * l.Height));
		Rect f = new Rect(x0, y0, x1 - x0, y1 - y0);
		// what goes, in four plain pieces
		foreach (Rect r in new[] { Between(lies.Left, lies.Top, lies.Right, f.Top), Between(lies.Left, f.Bottom, lies.Right, lies.Bottom), Between(lies.Left, f.Top, f.Left, f.Bottom), Between(f.Right, f.Top, lies.Right, f.Bottom) })
		{
			if (!r.IsEmpty)
			{
				dc.DrawRectangle(Shade, null, r);
			}
		}
		if (_lines.Value > 0.01)
		{
			dc.PushOpacity(Math.Min(1.0, _lines.Value));
			for (int i = 1; i < 3; i++)
			{
				double x = Math.Round(f.X + f.Width * i / 3.0) + 0.5, y = Math.Round(f.Y + f.Height * i / 3.0) + 0.5;
				dc.DrawLine(Thirds, new Point(x, f.Top), new Point(x, f.Bottom));
				dc.DrawLine(Thirds, new Point(f.Left, y), new Point(f.Right, y));
			}
			dc.Pop();
		}
		dc.DrawRectangle(null, Edge, new Rect(f.X - 0.5, f.Y - 0.5, f.Width + 1.0, f.Height + 1.0));
		// the handles of a telephone: thick corners around the frame, and a short bar at the middle of each side
		const double Thick = 4.0;
		double n = Math.Max(Thick, Math.Min(22.0, Math.Min(f.Width, f.Height) / 3.0)), bar = Math.Min(24.0, Math.Min(f.Width, f.Height) / 4.0);
		void Piece(double x, double y, double w, double h)
		{
			dc.DrawRectangle(Under, null, new Rect(x - 0.5, y - 0.5, w + 1.0, h + 1.0));
			dc.DrawRectangle(Brushes.White, null, new Rect(x, y, w, h));
		}
		double o = Thick - 1.0;
		foreach ((bool right, bool low) in new[] { (false, false), (true, false), (false, true), (true, true) })
		{
			double cx = right ? f.Right - 1.0 : f.Left - o, cy = low ? f.Bottom - 1.0 : f.Top - o;
			Piece(right ? f.Right + o - n : f.Left - o, cy, n, Thick);
			Piece(cx, low ? f.Bottom + o - n : f.Top - o, Thick, n);
			dc.DrawRectangle(Brushes.White, null, new Rect(right ? f.Right + o - n : f.Left - o, cy, n, Thick));
		}
		if (bar >= 10.0)
		{
			double mx = Math.Round(f.X + (f.Width - bar) / 2.0), my = Math.Round(f.Y + (f.Height - bar) / 2.0);
			Piece(mx, f.Top - o, bar, Thick);
			Piece(mx, f.Bottom - 1.0, bar, Thick);
			Piece(f.Left - o, my, Thick, bar);
			Piece(f.Right - 1.0, my, Thick, bar);
		}

		static Rect Between(double l, double t, double r, double b) => r > l && b > t ? new Rect(l, t, r - l, b - t) : Rect.Empty;
	}

	// 0 to 8 as on a telephone without the last row: 0 upper left, 4 the inside, 8 lower right; -1: outside
	private int Grip(Point p)
	{
		Rect f = Frame;
		const double R = 16.0;
		if (p.X < f.Left - R || p.X > f.Right + R || p.Y < f.Top - R || p.Y > f.Bottom + R)
		{
			return -1;
		}
		int x = p.X < f.Left + Math.Min(R, f.Width / 4.0) ? 0 : p.X > f.Right - Math.Min(R, f.Width / 4.0) ? 2 : 1, y = p.Y < f.Top + Math.Min(R, f.Height / 4.0) ? 0 : p.Y > f.Bottom - Math.Min(R, f.Height / 4.0) ? 2 : 1;
		return y * 3 + x;
	}

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonDown(e);
		Focus();
		e.Handled = true;
		_grip = Grip(e.GetPosition(this));
		if (e.ClickCount == 2 && _grip == 4)
		{
			_grip = -1;
			Twice?.Invoke();
			return;
		}
		if (_grip >= 0)
		{
			(_from, _was) = (e.GetPosition(this), Part);
			CaptureMouse();
			Lines(true);
		}
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		Point p = e.GetPosition(this);
		if (!IsMouseCaptured || _grip < 0)
		{
			Cursor = Grip(p) switch { 0 or 8 => Cursors.SizeNWSE, 2 or 6 => Cursors.SizeNESW, 1 or 7 => Cursors.SizeNS, 3 or 5 => Cursors.SizeWE, 4 => Cursors.SizeAll, _ => null };
			return;
		}
		Rect l = _lies();
		Pull(_grip, (p.X - _from.X) / l.Width, (p.Y - _from.Y) / l.Height, _was);
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonUp(e);
		e.Handled = true;
		ReleaseMouseCapture();
	}

	protected override void OnLostMouseCapture(MouseEventArgs e)
	{
		base.OnLostMouseCapture(e);
		_grip = -1;
		Lines(false);
	}

	internal void Pull(int grip, double dx, double dy, Rect was)
	{
		if (grip == 4)
		{
			Set(new Rect(was.X + dx, was.Y + dy, was.Width, was.Height));
			return;
		}
		double l = was.Left, t = was.Top, r = was.Right, b = was.Bottom;
		int x = grip % 3, y = grip / 3;
		const double Least = 0.02;
		l = x == 0 ? Math.Clamp(l + dx, 0.0, r - Least) : l;
		r = x == 2 ? Math.Clamp(r + dx, l + Least, 1.0) : r;
		t = y == 0 ? Math.Clamp(t + dy, 0.0, b - Least) : t;
		b = y == 2 ? Math.Clamp(b + dy, t + Least, 1.0) : b;
		if (Per > 0.0)
		{
			// the shape is kept: the side that was not taken follows, from the corner (or the middle) that stands still
			double w = r - l, h = b - t;
			if (x == 1)
			{
				w = h * Per;
			}
			else if (y == 1)
			{
				h = w / Per;
			}
			else if (w / h > Per)
			{
				w = h * Per;
			}
			else
			{
				h = w / Per;
			}
			double mostW = x == 1 ? 2.0 * Math.Min((l + r) / 2.0, 1.0 - (l + r) / 2.0) : x == 0 ? r : 1.0 - l, mostH = y == 1 ? 2.0 * Math.Min((t + b) / 2.0, 1.0 - (t + b) / 2.0) : y == 0 ? b : 1.0 - t;
			double k = Math.Min(1.0, Math.Min(mostW / w, mostH / h));
			(w, h) = (w * k, h * k);
			(l, r) = x == 0 ? (r - w, r) : x == 2 ? (l, l + w) : ((l + r - w) / 2.0, (l + r + w) / 2.0);
			(t, b) = y == 0 ? (b - h, b) : y == 2 ? (t, t + h) : ((t + b - h) / 2.0, (t + b + h) / 2.0);
		}
		Set(new Rect(l, t, r - l, b - t));
	}

	// With the keyboard: the arrows move the frame, with Shift they move its lower right corner.
	internal bool Keys(Key key, bool shift, bool ctrl)
	{
		double by = ctrl ? 0.05 : 0.01;
		(double x, double y) = key switch { Key.Left => (-by, 0.0), Key.Right => (by, 0.0), Key.Up => (0.0, -by), Key.Down => (0.0, by), _ => (0.0, 0.0) };
		if (x == 0.0 && y == 0.0)
		{
			return false;
		}
		Pull(shift ? 8 : 4, x, y, Part);
		return true;
	}
}

// One of a few words: what is chosen lies on a lighter piece that runs from one to the next.
internal sealed class PhotosChoice : FrameworkElement
{
	private readonly PhotosGlass _g;

	private readonly string[] _words;

	private readonly Action<int> _chosen;

	private readonly OneLine?[] _drawn;

	private readonly double[] _at;

	private int _now, _over = -1;

	private readonly Spring _x = new Spring(0.0, 0.26, 1.0, 0.2), _w = new Spring(0.0, 0.26, 1.0, 0.2);

	internal PhotosChoice(PhotosGlass g, string name, string[] words, int now, Action<int> chosen)
	{
		(_g, _words, _now, _chosen) = (g, words, now, chosen);
		_drawn = new OneLine?[words.Length];
		_at = new double[words.Length + 1];
		Height = 28.0;
		VerticalAlignment = VerticalAlignment.Center;
		AutomationProperties.SetName(this, name);
		System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(this, true);
	}

	internal int Now
	{
		get => _now;
		set
		{
			_now = value;
			Goes(atOnce: false);
		}
	}

	// Another word for one of them (4:3 lies, 3:4 stands).
	internal void Word(int i, string word)
	{
		if (_words[i] != word)
		{
			(_words[i], _drawn[i]) = (word, null);
			InvalidateMeasure();
			InvalidateVisual();
		}
	}

	protected override Size MeasureOverride(Size room)
	{
		double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, x = 0.0;
		for (int i = 0; i < _words.Length; i++)
		{
			_drawn[i] ??= new OneLine(_words[i], _g.Face, 12.5, _g.Ink, dpi);
			_at[i] = x;
			x += Math.Ceiling(_drawn[i]!.Width) + 18.0;
		}
		_at[^1] = x;
		Goes(atOnce: _w.Value == 0.0);
		return new Size(x, Height);
	}

	// Another scaling (it came to another screen): letters are fitted to the dots of one.
	protected override void OnDpiChanged(DpiScale before, DpiScale now)
	{
		base.OnDpiChanged(before, now);
		Array.Clear(_drawn);
		InvalidateMeasure();
		InvalidateVisual();
	}

	private void Goes(bool atOnce)
	{
		if (_now < 0 || _at[^1] == 0.0)
		{
			InvalidateVisual();
			return;
		}
		(_x.Target, _w.Target) = (_at[_now], _at[_now + 1] - _at[_now]);
		if (atOnce || !Motion.Enabled || !IsVisible)
		{
			_x.Jump(_x.Target);
			_w.Jump(_w.Target);
			InvalidateVisual();
		}
		else
		{
			Frames.Run(Runs);
		}
	}

	private bool Runs(double dt)
	{
		bool more = _x.Step(dt) | _w.Step(dt);
		InvalidateVisual();
		return more && IsVisible;
	}

	protected override void OnRender(DrawingContext dc)
	{
		double h = ActualHeight, r = _g.Kind switch { StyleKind.Mac => h / 2.0, StyleKind.Windows11 => 4.0, StyleKind.Windows7 => 3.0, _ => 0.0 };
		dc.DrawRoundedRectangle(_g.Hover, null, new Rect(0.0, 0.0, ActualWidth, h), r, r);
		if (_now >= 0)
		{
			dc.DrawRoundedRectangle(_g.Down, _g.Kind == StyleKind.Mac && !_g.Plain ? null : _g.Edge, new Rect(_x.Value + 2.0, 2.0, Math.Max(0.0, _w.Value - 4.0), h - 4.0), Math.Max(0.0, r - 2.0), Math.Max(0.0, r - 2.0));
		}
		if (_over >= 0 && _over != _now)
		{
			dc.DrawRoundedRectangle(_g.Hover, null, new Rect(_at[_over] + 2.0, 2.0, _at[_over + 1] - _at[_over] - 4.0, h - 4.0), Math.Max(0.0, r - 2.0), Math.Max(0.0, r - 2.0));
		}
		for (int i = 0; i < _words.Length; i++)
		{
			if (_drawn[i] is { } d)
			{
				d.Draw(dc, Math.Round(_at[i] + (_at[i + 1] - _at[i] - d.Width) / 2.0), Math.Round((h - d.Height) / 2.0) - 0.5);
			}
		}
	}

	private int At(Point p)
	{
		for (int i = 0; i < _words.Length; i++)
		{
			if (p.X >= _at[i] && p.X < _at[i + 1])
			{
				return i;
			}
		}
		return -1;
	}

	internal Action<int, FrameworkElement>? Hint;

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		if (At(e.GetPosition(this)) is int i && i != _over)
		{
			_over = i;
			Hint?.Invoke(i, this);
			InvalidateVisual();
		}
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		base.OnMouseLeave(e);
		_over = -1;
		InvalidateVisual();
	}

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonDown(e);
		e.Handled = true;
		if (At(e.GetPosition(this)) is int i and >= 0)
		{
			_chosen(i);
		}
	}
}

// The fine scale to straighten a picture with: its lines move under a mark that stands still, twelve points for a degree.
internal sealed class PhotosScale : FrameworkElement
{
	internal const double Most = 20.0;

	private const double PerDegree = 12.0;

	private readonly PhotosGlass _g;

	private double _value;

	private OneLine? _drawn;

	private string _drawnWord = "";

	private readonly Spring _at = new Spring(0.0, 0.24, 1.0, 0.02);

	internal Action<double>? Changed;

	internal Action<bool>? Held;

	internal PhotosScale(PhotosGlass g)
	{
		_g = g;
		Height = 40.0;
		Width = 300.0;
		ClipToBounds = true;
		Cursor = Cursors.SizeWE;
		AutomationProperties.SetName(this, "Straighten");
		ToolTip = "Straighten (comma and full stop)\nDouble click: back to 0";
		System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(this, true);
	}

	// Another scaling (it came to another screen): letters are fitted to the dots of one.
	protected override void OnDpiChanged(DpiScale before, DpiScale now)
	{
		base.OnDpiChanged(before, now);
		_drawn = null;
		InvalidateVisual();
	}

	internal double Value
	{
		get => _value;
		set => Goes(value, atOnce: false);
	}

	private void Goes(double to, bool atOnce)
	{
		to = Math.Round(Math.Clamp(to, -Most, Most) * 10.0) / 10.0;
		if (to != _value)
		{
			_value = to;
			Changed?.Invoke(to);
		}
		_at.Target = to;
		if (atOnce || !Motion.Enabled || !IsVisible)
		{
			_at.Jump(to);
			InvalidateVisual();
		}
		else
		{
			Frames.Run(Runs);
		}
	}

	private bool Runs(double dt)
	{
		bool more = _at.Step(dt);
		InvalidateVisual();
		return more && IsVisible;
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, mid = Math.Round(w / 2.0);
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
		string word = _value == 0.0 ? "0\u00b0" : (_value > 0.0 ? "+" : "\u2212") + Math.Abs(_value).ToString("0.0", CultureInfo.CurrentCulture) + "\u00b0";
		if (_drawn == null || word != _drawnWord)
		{
			(_drawn, _drawnWord) = (new OneLine(word, _g.Strong, 12.0, _value == 0.0 ? _g.Ink2 : _g.Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip), word);
		}
		_drawn.Draw(dc, Math.Round(mid - _drawn.Width / 2.0), 0.0);
		for (int d = (int)-Most; d <= (int)Most; d++)
		{
			double x = Math.Round(mid + (d - _at.Value) * PerDegree), far = Math.Abs(x - mid) / (w / 2.0);
			if (far >= 1.0)
			{
				continue;
			}
			double high = d % 5 == 0 ? 12.0 : 7.0;
			dc.PushOpacity(Math.Min(1.0, (1.0 - far) * 1.6));
			dc.DrawRectangle(d % 5 == 0 ? _g.Ink : _g.Ink2, null, new Rect(x, h - 5.0 - high, 1.0, high));
			dc.Pop();
		}
		if (Math.Abs(_at.Value) > 0.05)
		{
			double zero = mid - _at.Value * PerDegree;
			if (zero > 6.0 && zero < w - 6.0)
			{
				dc.DrawEllipse(_g.Ink, null, new Point(Math.Round(zero) + 0.5, h - 2.0), 1.5, 1.5);
			}
		}
		dc.DrawRoundedRectangle(_g.Accent, null, new Rect(mid - 1.0, h - 21.0, 3.0, 18.0), 1.5, 1.5);
	}

	private Point? _from;

	private double _was;

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonDown(e);
		e.Handled = true;
		if (e.ClickCount == 2)
		{
			Goes(0.0, atOnce: false);
			return;
		}
		if (CaptureMouse())
		{
			(_from, _was) = (e.GetPosition(this), _value);
			Held?.Invoke(true);
		}
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		if (_from is Point from)
		{
			double to = _was - (e.GetPosition(this).X - from.X) / PerDegree;
			Goes(Math.Abs(to) < 0.25 ? 0.0 : to, atOnce: true);   // (it holds on to straight for a moment)
		}
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonUp(e);
		e.Handled = true;
		ReleaseMouseCapture();
	}

	protected override void OnLostMouseCapture(MouseEventArgs e)
	{
		base.OnLostMouseCapture(e);
		if (_from != null)
		{
			_from = null;
			Held?.Invoke(false);
		}
	}

	protected override void OnMouseWheel(MouseWheelEventArgs e)
	{
		base.OnMouseWheel(e);
		e.Handled = true;
		Goes(_value + Math.Sign(e.Delta) * 0.1, atOnce: false);
	}
}
