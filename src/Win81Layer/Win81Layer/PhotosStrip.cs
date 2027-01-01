#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// A round button of glass over the picture that is there while the pointer is near it.
internal sealed class PhotosFlip : Button
{
	internal const double Wide = 44.0;

	private PhotosGlass _g;

	private readonly string _sign;

	private readonly int _way;

	private OneLine? _drawn;

	private readonly Spring _there = new Spring(0.0, 0.26, 1.0, 0.004);

	private readonly TranslateTransform _at = new TranslateTransform();

	internal PhotosFlip(PhotosGlass g, int way, string name, Action act)
	{
		(_g, _way, _sign) = (g, way, way < 0 ? "\uE76B" : "\uE76C");
		OverridesDefaultStyle = true;
		Style = null;
		Focusable = false;
		(Width, Height) = (Wide, Wide);
		Opacity = 0.0;
		IsHitTestVisible = false;
		RenderTransform = _at;
		AutomationProperties.SetName(this, name);
		ToolTip = name + (way < 0 ? " (Left)" : " (Right)");
		ToolTipService.SetInitialShowDelay(this, 900);
		Click += delegate { act(); };
	}

	// In full screen it is dark glass, whatever the window wears.
	internal void Wears(PhotosGlass g)
	{
		(_g, _drawn) = (g, null);
		InvalidateVisual();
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
		_there.Target = on ? 1.0 : 0.0;
		if (Motion.Enabled && IsVisible)
		{
			Frames.Run(Comes);
		}
		else
		{
			_there.Jump(_there.Target);
			Comes(0.0);
		}
	}

	private bool Comes(double dt)
	{
		bool more = _there.Step(dt) && IsVisible;
		Opacity = Math.Clamp(_there.Value, 0.0, 1.0);
		_at.X = Motion.AllowPress ? _way * 10.0 * (1.0 - _there.Value) : 0.0;   // (it comes a little from the side it points to)
		return more;
	}

	internal void QaSee(bool on = true)
	{
		See(on);
		_there.Jump(_there.Target);
		Comes(0.0);
	}

	internal bool QaSeen => _seen;

	// Another scaling (it came to another screen): letters are fitted to the dots of one.
	protected override void OnDpiChanged(DpiScale before, DpiScale now)
	{
		base.OnDpiChanged(before, now);
		_drawn = null;
		InvalidateMeasure();
		InvalidateVisual();
	}

	protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); InvalidateVisual(); }

	protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); InvalidateVisual(); }

	protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e) { base.OnIsPressedChanged(e); InvalidateVisual(); }

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, r = _g.Kind switch { StyleKind.Mac or StyleKind.Windows7 => h / 2.0, StyleKind.Windows11 => 8.0, _ => 0.0 };
		Rect all = new Rect(0.5, 0.5, w - 1.0, h - 1.0);
		dc.DrawRoundedRectangle(_g.Body, _g.Edge, all, r, r);
		if (IsPressed || IsMouseOver)
		{
			dc.DrawRoundedRectangle(IsPressed ? _g.Down : _g.Hover, null, all, r, r);
		}
		_drawn ??= new OneLine(_sign, _g.Signs, 16.0, _g.Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
		_drawn.Draw(dc, Math.Round((w - _drawn.Width) / 2.0) + _way * 0.5, Math.Round((h - _drawn.Height) / 2.0));
	}
}

// The pictures of the folder in a row at the foot: only what is seen is drawn and made. The one that is shown is larger than the
// others, which make room for it.
internal sealed class PhotosStrip : FrameworkElement
{
	internal const double High = 60.0;       // of the pane it lies in, without the pane's edge

	private const double Side = 44.0, Each = 50.0, More = 8.0, Apart = 6.0;   // one of them; with the gap; how much the chosen one grows; the room it takes beside that

	private readonly FilesLook _look;

	private readonly Action<int> _go;

	private readonly FilePictures _pictures;

	private FileEntry[] _all = Array.Empty<FileEntry>();

	private int _now = -1, _over = -1;

	private readonly Spring _at = new Spring(0.0, 0.34, 1.0, 0.3);

	// How far each of the few that are not of the usual size has grown: the chosen one and those that were it just now.
	private sealed class Grown
	{
		internal int I;
		internal Spring By = null!;
	}

	private readonly List<Grown> _grown = new List<Grown>();

	internal PhotosStrip(FilesLook look, Action<int> go)
	{
		(_look, _go) = (look, go);
		Height = High;
		ClipToBounds = true;
		_pictures = new FilePictures(Dispatcher, delegate { InvalidateVisual(); });
		AutomationProperties.SetName(this, "Pictures of this folder");
	}

	internal void Close()
	{
		Frames.Stop(Moves);
		_pictures.Close();
	}

	private static int Px(double dpi) => dpi > 1.3 ? 128 : 96;

	internal static Func<string, BitmapSource?>? QaSmall;   // for the tests: small pictures of files that are only in memory

	internal void QaOver(int i)
	{
		_over = i;
		InvalidateVisual();
	}

	internal int QaWaiting => _pictures.Waiting;

	internal bool QaRests => _at.Resting && _grown.TrueForAll(g => g.By.Resting);

	// As wide as all of them want to be.
	internal double Wanted => _all.Length * Each + More + 2.0 * Apart + 6.0;

	protected override Size MeasureOverride(Size room) => new Size(Math.Min(Wanted, double.IsInfinity(room.Width) ? Wanted : room.Width), High);

	// Its small picture, if it is there already.
	internal BitmapSource? Small(int i) => i >= 0 && i < _all.Length && _all[i] is { Thumb: true, Picture: BitmapSource b } ? b : null;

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
			if (QaSmall?.Invoke(made.Path) is { } small)
			{
				(made.Picture, made.PictureFor, made.Thumb) = (small, Px(VisualTreeHelper.GetDpi(this).PixelsPerDip), true);
			}
			return had.TryGetValue(made.Path, out FileEntry? old) && old.Size == f.Size && old.Changed == f.Changed ? old : made;
		}).ToArray();
		_now = -1;
		_grown.Clear();
		InvalidateMeasure();
		Goes(now, atOnce: true);
		InvalidateVisual();
	}

	internal void Goes(int now, bool atOnce = false)
	{
		if (now == _now)
		{
			return;
		}
		_now = now;
		atOnce |= !Motion.Enabled || ActualWidth <= 0.0 || !IsVisible;
		double give = _look.Mac ? 0.72 : 1.0;
		if (_grown.Find(g => g.I == now) is not { } one && now >= 0)
		{
			_grown.Add(one = new Grown { I = now, By = new Spring(0.0, 0.32, give, 0.01) });
		}
		else
		{
			one = _grown.Find(g => g.I == now)!;
		}
		foreach (Grown g in _grown)
		{
			g.By.Target = ReferenceEquals(g, one) ? 1.0 : 0.0;
			if (atOnce)
			{
				g.By.Jump(g.By.Target);
			}
		}
		_grown.RemoveAll(static g => g.By.Resting && g.By.Value == 0.0);
		while (_grown.Count > 8)
		{
			_grown.RemoveAt(0);   // (a key held down)
		}
		To(MiddleOf(now), atOnce);
		if (!atOnce)
		{
			Frames.Run(Moves);
		}
		InvalidateVisual();
	}

	// The middle of one of them in the row, when all has come to rest.
	private static double MiddleOf(int i) => 3.0 + Apart + i * Each + (Each + More) / 2.0;

	// The middle of the strip shows this place of the row.
	private void To(double middle, bool atOnce)
	{
		double all = Wanted, w = ActualWidth;
		_at.Target = all <= w + 0.5 || w <= 0.0 ? 0.0 : Math.Clamp(middle - w / 2.0, 0.0, all - w);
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
		bool more = _at.Step(dt);
		foreach (Grown g in _grown)
		{
			more |= g.By.Step(dt);
		}
		_grown.RemoveAll(static g => g.By.Resting && g.By.Value == 0.0);
		InvalidateVisual();
		return more && IsVisible;
	}

	protected override void OnRenderSizeChanged(SizeChangedInfo s)
	{
		base.OnRenderSizeChanged(s);
		To(MiddleOf(Math.Max(0, _now)), atOnce: true);
		double r = Round;
		Clip = r > 0.0 ? new RectangleGeometry(new Rect(-1.0, 0.0, ActualWidth + 2.0, ActualHeight), r, r) : null;   // (the last ones end at the round end of the pane)
		InvalidateVisual();   // (it was drawn before this was called)
	}

	internal double Round;          // of the pane it lies in

	// Where the first one begins.
	private double Start => 3.0 - Math.Round(_at.Value) + (Wanted < ActualWidth ? Math.Round((ActualWidth - Wanted) / 2.0) : 0.0);

	private double GrownBy(int i)
	{
		foreach (Grown g in _grown)
		{
			if (g.I == i)
			{
				return g.By.Value;
			}
		}
		return 0.0;
	}

	// The left of the room one of them has: those before it that are larger push it on.
	private double LeftOf(int i)
	{
		double x = Start + i * Each;
		foreach (Grown g in _grown)
		{
			if (g.I < i)
			{
				x += g.By.Value * (More + 2.0 * Apart);
			}
		}
		return x;
	}

	private Rect Lies(int i)
	{
		double g = GrownBy(i), side = Side + More * g, left = LeftOf(i), room = Each + (More + 2.0 * Apart) * g;
		return new Rect(left + (room - side) / 2.0, (High - side) / 2.0, side, side);
	}

	protected override void OnRender(DrawingContext dc)
	{
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
		if (_all.Length == 0)
		{
			return;
		}
		double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, start = Start;
		int first = Math.Max(0, (int)Math.Floor((-start - 2.0 * (More + 2.0 * Apart)) / Each)), last = Math.Min(_all.Length - 1, (int)Math.Floor((ActualWidth - start) / Each));
		int px = Px(dpi);
		double round = _look.Kind switch { StyleKind.Mac => 10.0, StyleKind.Windows11 => 4.0, StyleKind.Windows7 => 2.0, _ => 0.0 };
		bool rests = QaRests;
		_pictures.Begin();
		for (int i = first; i <= last; i++)
		{
			FileEntry e = _all[i];
			Rect at = Lies(i);
			if (rests)
			{
				at = new Rect(Math.Round(at.X), Math.Round(at.Y), Math.Round(at.Width), Math.Round(at.Height));
			}
			if (at.Right < 0.0 || at.X > ActualWidth)
			{
				continue;
			}
			double g = GrownBy(i), r = round > 0.0 ? round + (_look.Mac ? 2.0 * g : 0.0) : 0.0;
			ImageSource? s = _pictures.Of(e, px);
			if (s == null)
			{
				dc.DrawRoundedRectangle(_look.SidePicked, null, at, r, r);
			}
			else
			{
				double k = e.Thumb ? Math.Max(at.Width / s.Width, at.Height / s.Height) : 0.6 * at.Width / Math.Max(s.Width, s.Height);
				(double w, double h) = (s.Width * k, s.Height * k);
				if (!e.Thumb)
				{
					dc.DrawRoundedRectangle(_look.SidePicked, null, at, r, r);
				}
				dc.PushClip(new RectangleGeometry(at, r, r));
				dc.DrawImage(s, new Rect(at.X + (at.Width - w) / 2.0, at.Y + (at.Height - h) / 2.0, w, h));
				dc.Pop();
			}
			if (i == _over && i != _now)
			{
				// (the colours of high contrast are solid: the picture would be gone under them)
				dc.DrawRoundedRectangle(_look.Pal.HighContrast ? null : _look.SidePicked, _look.Pal.HighContrast ? new Pen(_look.Accent, 2.0) : null, at, r, r);
			}
			if (g > 0.01)
			{
				Rect ring = at;
				ring.Inflate(1.0, 1.0);
				dc.PushOpacity(Math.Min(1.0, g));
				dc.DrawRoundedRectangle(null, new Pen(_look.Accent, 2.0), ring, r > 0.0 ? r + 1.0 : 0.0, r > 0.0 ? r + 1.0 : 0.0);
				dc.Pop();
			}
			else if (_look.Kind == StyleKind.Windows7)
			{
				at.Inflate(-0.5, -0.5);
				dc.DrawRoundedRectangle(null, _look.FarEdge, at, r, r);
			}
		}
		if (last + 1 < _all.Length)
		{
			_pictures.Soon(_all[last + 1], px);
		}
	}

	private int At(Point p)
	{
		double x = Start;
		int i = Math.Clamp((int)Math.Floor((p.X - x) / Each), 0, Math.Max(0, _all.Length - 1));
		while (i > 0 && LeftOf(i) > p.X)
		{
			i--;
		}
		double left = LeftOf(i);
		return _all.Length > 0 && p.X >= left && p.X < left + Each + (More + 2.0 * Apart) * GrownBy(i) ? i : -1;
	}

	internal int QaAt(Point p) => At(p);

	internal Rect QaLies(int i) => Lies(i);

	// ----- the mouse: a click chooses, dragging moves the row

	private Point? _from;

	private double _was;

	private bool _dragged;

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		Point p = e.GetPosition(this);
		if (_from is Point from && IsMouseCaptured)
		{
			if (_dragged || Math.Abs(p.X - from.X) > 4.0)
			{
				_dragged = true;
				_at.Jump(Math.Clamp(_was - (p.X - from.X), 0.0, Math.Max(0.0, Wanted - ActualWidth)));
				InvalidateVisual();
			}
			return;
		}
		int over = At(p);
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

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonDown(e);
		e.Handled = true;
		(_from, _was, _dragged) = (e.GetPosition(this), _at.Value, false);
		CaptureMouse();
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonUp(e);
		e.Handled = true;
		bool click = _from != null && !_dragged;
		_from = null;
		ReleaseMouseCapture();
		if (click && At(e.GetPosition(this)) is int i and >= 0)
		{
			_go(i);
		}
	}

	protected override void OnLostMouseCapture(MouseEventArgs e)
	{
		base.OnLostMouseCapture(e);
		_from = null;
	}

	protected override void OnMouseWheel(MouseWheelEventArgs e)
	{
		base.OnMouseWheel(e);
		e.Handled = true;
		To(_at.Target + ActualWidth / 2.0 - e.Delta * 1.5, atOnce: false);
	}
}
