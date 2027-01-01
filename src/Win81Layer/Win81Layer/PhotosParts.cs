#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace Win81Layer;

// A window that fills its screen: only what is given to it, on black. (Used by the player too.) The window stays what it is called
// "normal" for Windows, for where the bars keep no room a maximized one is no full screen.
internal sealed class PhotosFull
{
	private static readonly HashSet<nint> Filled = new HashSet<nint>();

	// For the launcher's own bars, which leave its own windows out when they look for one that fills the screen.
	internal static bool Has(nint window)
	{
		lock (Filled) { return Filled.Contains(window); }
	}

	internal static System.Drawing.Rectangle? QaScreen;

	private readonly Window _w;

	private nint _h;

	private Box _was;

	private bool _large, _hooked;

	private Border? _cover;

	internal bool On { get; private set; }

	internal PhotosFull(Window w) => _w = w;

	private UIElement? _stays;

	// inside: what is laid over everything else; stays (instead of it): a part of the window's own grid that keeps its place while all
	// the rest goes, for something that must not be taken out of the window.
	internal void Begin(UIElement? inside, UIElement? stays = null)
	{
		_h = new WindowInteropHelper(_w).Handle;
		if (On || _h == 0)
		{
			return;
		}
		if (!_hooked)
		{
			_hooked = true;
			HwndSource.FromHwnd(_h)?.AddHook(Hook);
		}
		System.Drawing.Rectangle s = QaScreen ?? System.Windows.Forms.Screen.FromHandle(_h).Bounds;
		_large = _w.WindowState == WindowState.Maximized;
		if (_large)
		{
			_w.WindowState = WindowState.Normal;
		}
		GetWindowRect(_h, out _was);
		On = true;
		lock (Filled) { Filled.Add(_h); }
		_stays = stays;
		Cover(inside);
		Look.RoundWindow(_h, round: false);
		_w.Topmost = true;   // (over the bars, which are topmost themselves)
		SetWindowPos(_h, -1, s.X, s.Y, s.Width, s.Height, QaScreen != null ? 0x0210u : 0x0200u);
	}

	private readonly List<(UIElement E, Visibility Was)> _hidden = new List<(UIElement, Visibility)>();

	private readonly List<(RowDefinition Row, GridLength Was)> _rows = new List<(RowDefinition, GridLength)>();

	// Again after the window's contents were made anew.
	internal void Cover(UIElement? inside, UIElement? stays = null)
	{
		if (!On || _w.Content is not Grid all)
		{
			return;
		}
		_stays = stays ?? _stays;
		_cover = new Border { Background = Brushes.Black, Child = inside };
		Grid.SetRowSpan(_cover, 8);
		Grid.SetColumnSpan(_cover, 8);
		if (inside != null)
		{
			Panel.SetZIndex(_cover, 40);   // (a question and a word lie above it)
			WindowChrome.SetIsHitTestVisibleInChrome(_cover, true);
			all.Children.Add(_cover);
			return;
		}
		_hidden.Clear();
		_rows.Clear();
		int row = Grid.GetRow(_stays!);
		for (int i = 0; i < all.RowDefinitions.Count; i++)
		{
			if (i != row)
			{
				_rows.Add((all.RowDefinitions[i], all.RowDefinitions[i].Height));
				all.RowDefinitions[i].Height = new GridLength(0.0);
			}
		}
		foreach (UIElement e in all.Children)
		{
			if (!ReferenceEquals(e, _stays) && Panel.GetZIndex(e) != 50)
			{
				_hidden.Add((e, e.Visibility));
				e.Visibility = Visibility.Collapsed;
			}
		}
		all.Children.Insert(0, _cover);
	}

	// What was inside is free again when this returns.
	internal void End()
	{
		if (!On)
		{
			return;
		}
		On = false;
		lock (Filled) { Filled.Remove(_h); }
		if (_cover != null)
		{
			_cover.Child = null;
			(_cover.Parent as Grid)?.Children.Remove(_cover);
			_cover = null;
		}
		foreach ((UIElement e, Visibility v) in _hidden)
		{
			e.Visibility = v;
		}
		foreach ((RowDefinition r, GridLength g) in _rows)
		{
			r.Height = g;
		}
		_hidden.Clear();
		_rows.Clear();
		_w.Topmost = false;
		SetWindowPos(_h, -2, _was.Left, _was.Top, _was.Right - _was.Left, _was.Bottom - _was.Top, 0x0210);
		Look.RoundWindow(_h);
		if (_large)
		{
			_w.WindowState = WindowState.Maximized;
		}
	}

	// The window is gone for good
	internal void Forget()
	{
		lock (Filled) { Filled.Remove(_h); }
	}

	private nint Hook(nint window, int what, nint w, nint l, ref bool handled)
	{
		if (what == 0x84 && On)
		{
			handled = true;   // no edges to take it by
			return 1;
		}
		return 0;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Box { public int Left, Top, Right, Bottom; }

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint window, out Box at);

	[DllImport("user32.dll")]
	private static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint how);

}

// The screen stays on while anybody asks for it: a slide show, a film, a mode. Windows keeps one answer for a whole thread,
// so the one that ends must not speak for the others. On the UI thread only.
internal static class StayOn
{
	private static readonly HashSet<object> Who = new HashSet<object>();

	internal static bool Now => Who.Count > 0;

	internal static void Ask(object who, bool on)
	{
		if (on ? Who.Add(who) : Who.Remove(who))
		{
			SetThreadExecutionState(Who.Count > 0 ? 0x80000003u : 0x80000000u);
		}
	}

	[DllImport("kernel32.dll")]
	private static extern uint SetThreadExecutionState(uint what);
}

// A round button over the picture that is there while the pointer is near it.
internal sealed class PhotosFlip : Button
{
	private readonly FilesLook _look;

	private readonly string _sign;

	private OneLine? _drawn;

	internal bool OnBlack;

	internal PhotosFlip(FilesLook look, int sign, string name, Action act)
	{
		(_look, _sign) = (look, char.ConvertFromUtf32(sign));
		OverridesDefaultStyle = true;
		Style = null;
		Focusable = false;
		(Width, Height) = (40.0, 40.0);
		Opacity = 0.0;
		IsHitTestVisible = false;
		AutomationProperties.SetName(this, name);
		ToolTip = name;
		ToolTipService.SetInitialShowDelay(this, 900);
		Click += delegate { act(); };
	}

	private bool _seen;

	internal void See(bool on)
	{
		if (_seen == on)
		{
			return;
		}
		_seen = on;
		IsHitTestVisible = on;
		if (Motion.Enabled)
		{
			BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(on ? 1.0 : 0.0, TimeSpan.FromMilliseconds(on ? 110.0 : 200.0)));
		}
		else
		{
			BeginAnimation(OpacityProperty, null);
			Opacity = on ? 1.0 : 0.0;
		}
	}

	protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); InvalidateVisual(); }

	protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); InvalidateVisual(); }

	protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e) { base.OnIsPressedChanged(e); InvalidateVisual(); }

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, r = _look.Kind switch { StyleKind.Mac => h / 2.0, StyleKind.Windows11 => 6.0, StyleKind.Windows7 => h / 2.0, _ => 0.0 };
		bool dark = OnBlack || _look.Dark;
		byte a = (byte)(IsPressed ? 0xF0 : IsMouseOver ? 0xE4 : 0xB4);
		Brush body = new SolidColorBrush(dark ? Color.FromArgb(a, 0x30, 0x30, 0x30) : Color.FromArgb(a, 0xFF, 0xFF, 0xFF));
		Pen edge = new Pen(new SolidColorBrush(dark ? Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x24, 0, 0, 0)), 1.0);
		dc.DrawRoundedRectangle(body, edge, new Rect(0.5, 0.5, w - 1.0, h - 1.0), r, r);
		_drawn ??= new OneLine(_sign, _look.Signs, 15.0, dark ? Brushes.White : _look.Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
		_drawn.Draw(dc, Math.Round((w - _drawn.Width) / 2.0), Math.Round((h - _drawn.Height) / 2.0));
	}
}

// The pictures of the folder in a row at the foot: only what is seen is drawn and made.
internal sealed class PhotosStrip : FrameworkElement
{
	internal const double High = 76.0;

	private const double Each = 60.0, Side = 52.0;

	private readonly FilesLook _look;

	private readonly Action<int> _go;

	private readonly FilePictures _pictures;

	private FileEntry[] _all = Array.Empty<FileEntry>();

	private int _now = -1, _over = -1;

	private readonly Spring _at = new Spring(0.0, 0.30, 1.0, 0.3);

	internal PhotosStrip(FilesLook look, Action<int> go)
	{
		(_look, _go) = (look, go);
		Height = High;
		ClipToBounds = true;
		_pictures = new FilePictures(Dispatcher, delegate { InvalidateVisual(); });
		AutomationProperties.SetName(this, "Pictures of this folder");
	}

	internal void Close() => _pictures.Close();

	internal int QaWaiting => _pictures.Waiting;

	internal void Takes(string folder, IReadOnlyList<(string Name, long Size, DateTime Changed)> all, int now)
	{
		Dictionary<string, FileEntry> had = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
		foreach (FileEntry e in _all)
		{
			had[e.Path] = e;
		}
		string dir = folder.Length > 3 ? folder.TrimEnd('\\') : folder;
		_all = all.Select(f =>
		{
			FileEntry made = new FileEntry { In = dir, Name = f.Name, Shown = f.Name, Size = f.Size, Changed = f.Changed };
			return had.TryGetValue(made.Path, out FileEntry? old) && old.Size == f.Size && old.Changed == f.Changed ? old : made;
		}).ToArray();
		_now = -1;
		Goes(now, atOnce: true);
	}

	internal void Goes(int now, bool atOnce = false)
	{
		if (now == _now)
		{
			return;
		}
		_now = now;
		To(now * Each + Each / 2.0, atOnce);
		InvalidateVisual();
	}

	// The middle of the strip shows this place of the row (or the row stands in the middle, when all of it fits).
	private void To(double middle, bool atOnce)
	{
		double all = _all.Length * Each, w = ActualWidth;
		_at.Target = all <= w || w <= 0.0 ? 0.0 : Math.Clamp(middle - w / 2.0, 0.0, all - w);
		if (atOnce || !Motion.Enabled || w <= 0.0)
		{
			_at.Jump(_at.Target);
		}
		else
		{
			Frames.Run(Moves);
		}
	}

	private bool Moves(double dt)
	{
		bool more = _at.Step(dt) && IsVisible;
		InvalidateVisual();
		return more;
	}

	protected override void OnRenderSizeChanged(SizeChangedInfo s)
	{
		base.OnRenderSizeChanged(s);
		To(_now * Each + Each / 2.0, atOnce: true);
	}

	private double Start => _all.Length * Each < ActualWidth ? Math.Round((ActualWidth - _all.Length * Each) / 2.0) : -Math.Round(_at.Value);

	protected override void OnRender(DrawingContext dc)
	{
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
		if (_all.Length == 0)
		{
			return;
		}
		double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, start = Start;
		int first = Math.Max(0, (int)Math.Floor(-start / Each)), last = Math.Min(_all.Length - 1, (int)Math.Floor((ActualWidth - start) / Each));
		int px = dpi > 1.3 ? 128 : 96;
		double round = _look.Kind switch { StyleKind.Mac => 7.0, StyleKind.Windows11 => 4.0, StyleKind.Windows7 => 2.0, _ => 0.0 };
		_pictures.Begin();
		for (int i = first; i <= last; i++)
		{
			FileEntry e = _all[i];
			Rect at = new Rect(start + i * Each + (Each - Side) / 2.0, Math.Round((High - Side) / 2.0), Side, Side);
			ImageSource? s = _pictures.Of(e, px);
			RectangleGeometry shape = new RectangleGeometry(at, round, round);
			if (s == null)
			{
				dc.DrawRoundedRectangle(_look.Row, null, at, round, round);
			}
			else
			{
				dc.PushClip(shape);
				double k = e.Thumb ? Math.Max(at.Width / s.Width, at.Height / s.Height) : 0.6 * at.Width / Math.Max(s.Width, s.Height);
				(double w, double h) = (s.Width * k, s.Height * k);
				dc.DrawImage(s, new Rect(at.X + (at.Width - w) / 2.0, at.Y + (at.Height - h) / 2.0, w, h));
				dc.Pop();
			}
			if (i == _now)
			{
				Rect ring = at;
				ring.Inflate(2.5, 2.5);
				dc.DrawRoundedRectangle(null, new Pen(_look.Accent, 2.0), ring, round > 0.0 ? round + 2.5 : 0.0, round > 0.0 ? round + 2.5 : 0.0);
			}
			else if (i == _over)
			{
				dc.DrawRoundedRectangle(_look.Row, null, at, round, round);
			}
		}
		if (last + 1 < _all.Length)
		{
			_pictures.Soon(_all[last + 1], px);
		}
	}

	private int At(Point p)
	{
		int i = (int)Math.Floor((p.X - Start) / Each);
		return i >= 0 && i < _all.Length ? i : -1;
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		int over = At(e.GetPosition(this));
		if (over != _over)
		{
			_over = over;
			ToolTip = over >= 0 ? _all[over].Name : null;
			InvalidateVisual();
		}
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		base.OnMouseLeave(e);
		_over = -1;
		InvalidateVisual();
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonUp(e);
		if (At(e.GetPosition(this)) is int i and >= 0)
		{
			_go(i);
		}
	}

	protected override void OnMouseWheel(MouseWheelEventArgs e)
	{
		base.OnMouseWheel(e);
		e.Handled = true;
		To(_at.Target + ActualWidth / 2.0 - e.Delta * 1.5, atOnce: false);
	}
}

// The frame to cut a part out of the picture with. Part: what is inside, in shares of what one sees (0 to 1).
internal sealed class PhotosCrop : FrameworkElement
{
	private readonly FilesLook _look;

	private readonly Func<Rect> _lies;       // where the picture is

	private readonly Func<Size> _pixels;     // how large it is, as one sees it

	internal Rect Part { get; private set; } = new Rect(0.0, 0.0, 1.0, 1.0);

	internal double Shape { get; private set; }   // width through height in pixels; 0: free

	internal Action? Changed;

	private int _grip = -1;

	private Point _from;

	private Rect _was;

	internal PhotosCrop(FilesLook look, Func<Rect> lies, Func<Size> pixels)
	{
		(_look, _lies, _pixels) = (look, lies, pixels);
		Focusable = true;
		FocusVisualStyle = null;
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
			Set(new Rect(Part.X + (Part.Width - w) / 2.0, Part.Y + (Part.Height - h) / 2.0, w, h));
		}
		else
		{
			Changed?.Invoke();
		}
	}

	internal void Set(Rect part)
	{
		double least = 0.01, w = Math.Clamp(part.Width, least, 1.0), h = Math.Clamp(part.Height, least, 1.0);
		Part = new Rect(Math.Clamp(part.X, 0.0, 1.0 - w), Math.Clamp(part.Y, 0.0, 1.0 - h), w, h);
		InvalidateVisual();
		Changed?.Invoke();
	}

	// In whole pixels of what one sees.
	internal Int32Rect Pixels
	{
		get
		{
			Size p = _pixels();
			int x = (int)Math.Round(Part.X * p.Width), y = (int)Math.Round(Part.Y * p.Height);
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

	protected override void OnRender(DrawingContext dc)
	{
		Rect f = Frame, all = new Rect(RenderSize), lies = _lies();
		lies.Intersect(all);
		dc.DrawRectangle(Brushes.Transparent, null, all);
		dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x96, 0, 0, 0)), null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(lies), new RectangleGeometry(f)));
		Pen thin = new Pen(new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)), 1.0), edge = new Pen(Brushes.White, 1.5), grip = new Pen(Brushes.White, 3.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
		for (int i = 1; i < 3; i++)
		{
			double x = Math.Round(f.X + f.Width * i / 3.0) + 0.5, y = Math.Round(f.Y + f.Height * i / 3.0) + 0.5;
			dc.DrawLine(thin, new Point(x, f.Top), new Point(x, f.Bottom));
			dc.DrawLine(thin, new Point(f.Left, y), new Point(f.Right, y));
		}
		dc.DrawRectangle(null, edge, f);
		double n = Math.Min(20.0, Math.Min(f.Width, f.Height) / 3.0);
		foreach ((double x, double y, int sx, int sy) in new[] { (f.Left, f.Top, 1, 1), (f.Right, f.Top, -1, 1), (f.Left, f.Bottom, 1, -1), (f.Right, f.Bottom, -1, -1) })
		{
			StreamGeometry g = new StreamGeometry();
			using (StreamGeometryContext c = g.Open())
			{
				c.BeginFigure(new Point(x + sx * n, y), false, false);
				c.LineTo(new Point(x, y), true, true);
				c.LineTo(new Point(x, y + sy * n), true, true);
			}
			dc.DrawGeometry(null, grip, g);
		}
		foreach ((Point a, Point b) in new[] { (new Point(f.X + f.Width / 2.0 - n / 2.0, f.Top), new Point(f.X + f.Width / 2.0 + n / 2.0, f.Top)), (new Point(f.X + f.Width / 2.0 - n / 2.0, f.Bottom), new Point(f.X + f.Width / 2.0 + n / 2.0, f.Bottom)), (new Point(f.Left, f.Y + f.Height / 2.0 - n / 2.0), new Point(f.Left, f.Y + f.Height / 2.0 + n / 2.0)), (new Point(f.Right, f.Y + f.Height / 2.0 - n / 2.0), new Point(f.Right, f.Y + f.Height / 2.0 + n / 2.0)) })
		{
			dc.DrawLine(grip, a, b);
		}
	}

	// 0 to 8 as on a telephone without the last row: 0 upper left, 4 the inside, 8 lower right; -1: outside
	private int Grip(Point p)
	{
		Rect f = Frame;
		const double R = 14.0;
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
		if (_grip >= 0)
		{
			(_from, _was) = (e.GetPosition(this), Part);
			CaptureMouse();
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
		_grip = -1;
		ReleaseMouseCapture();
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
