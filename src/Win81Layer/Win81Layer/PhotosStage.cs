#nullable enable

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// The picture, and how it is moved, turned and made larger. It lies in a drawing of its own that is made once; every movement only
// gives it another place, which the graphics card does by itself. Over the picture in the size of the window comes a sharper
// version when one goes closer than that.
internal sealed class PhotosStage : FrameworkElement
{
	private sealed class Layer : DrawingVisual
	{
		internal BitmapScalingMode Mode
		{
			set => VisualBitmapScalingMode = value;
		}
	}

	internal const double MostPerPixel = 32.0;   // dots of the screen per pixel of the picture

	internal const int WholeMost = 26_000_000;   // up to here the sharp version is the whole picture, above it the part around the window

	private readonly ContainerVisual _world = new ContainerVisual(), _before = new ContainerVisual();

	private readonly Layer _base = new Layer(), _sharp = new Layer(), _old = new Layer();

	private readonly VisualCollection _kids;

	private readonly MatrixTransform _place = new MatrixTransform();

	internal PhotosSheet? Sheet { get; private set; }

	internal PhotosSheet? Sharp { get; private set; }

	private ImageSource? _film;

	private double _w = 1.0, _h = 1.0;      // of the picture, in its own pixels

	private int _quarters;                   // turned by the user

	private readonly Spring _angle = new Spring(0.0, 0.30, 1.0, 0.05), _near = new Spring(0.0, 0.24, 1.0, 0.0006), _gone = new Spring(0.0, 0.45, 1.0, 0.01);

	private double _x, _y;                   // of its middle from the middle of the stage

	private bool _fit = true;

	private Point _hold;                     // what stays where it is while the size changes: a place on the stage ...

	private Vector _held;                    // ... and what of the picture is there, without size

	private double _dpi = 1.0;

	private Vector _glide;

	internal Thickness Edge = new Thickness(12.0);

	internal Brush PlateLight = Brushes.WhiteSmoke, PlateDark = Brushes.Black;

	internal bool PageDark = true;

	internal Action? Moved;                  // another size on the screen: for the number in the bar

	internal Action<double>? Wants;          // at rest and too close for what there is: so many dots per pixel are needed

	internal PhotosStage()
	{
		_kids = new VisualCollection(this) { _before, _world };
		_world.Children.Add(_base);
		_world.Children.Add(_sharp);
		_world.Transform = _place;
		_before.Children.Add(_old);
		_base.Mode = _sharp.Mode = _old.Mode = BitmapScalingMode.Linear;
		ClipToBounds = true;
		Focusable = true;
		FocusVisualStyle = null;
		System.Windows.Automation.AutomationProperties.SetName(this, "Picture");
	}

	protected override int VisualChildrenCount => _kids.Count;

	protected override Visual GetVisualChild(int index) => _kids[index];

	protected override void OnRender(DrawingContext dc) => dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));   // (so that the mouse finds it)

	// ----- what is shown

	internal bool Empty => Sheet == null;

	internal int Quarters => _quarters;

	internal Size Room => new Size(Math.Max(1.0, ActualWidth - Edge.Left - Edge.Right), Math.Max(1.0, ActualHeight - Edge.Top - Edge.Bottom));

	internal double Dpi => _dpi;

	// The middle of the room, where the picture lies.
	private Point Middle => new Point((ActualWidth + Edge.Left - Edge.Right) / 2.0, (ActualHeight + Edge.Top - Edge.Bottom) / 2.0);

	// Another version of the same picture keeps the place and the size; another picture begins anew.
	internal void Put(PhotosSheet s, int quarters, bool again, bool fade = false)
	{
		_dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		if (fade && Sheet != null && Motion.Enabled && IsVisible)
		{
			using (DrawingContext dc = _old.RenderOpen())
			{
				dc.PushTransform(new MatrixTransform(_place.Matrix));
				Draw(dc, Sheet, _w, _h);
			}
			_gone.Jump(1.0);
			_gone.Target = 0.0;
			_before.Opacity = 1.0;
			Frames.Run(Step);
		}
		Sheet = s;
		_film = null;
		DropSharp();
		(_w, _h) = (Math.Max(1, s.W), Math.Max(1, s.H));
		DrawBase();
		if (!again)
		{
			_quarters = quarters;
			_angle.Jump(quarters * 90.0);
			_fit = true;
			_glide = default;
			(_x, _y) = (0.0, 0.0);
			_near.Jump(Math.Log(FitNow));
		}
		else if (_fit)
		{
			_near.Jump(Math.Log(FitNow));
		}
		Place();
	}

	internal void Clear()
	{
		Sheet = null;
		_film = null;
		DropSharp();
		using (_base.RenderOpen()) { }
		using (_old.RenderOpen()) { }
	}

	// The moving version of a GIF in place of its first picture.
	internal void PutFilm(ImageSource film)
	{
		_film = film;
		DrawBase();
	}

	private void DrawBase()
	{
		using DrawingContext dc = _base.RenderOpen();
		if (Sheet == null || (Sharp is { Part: var p } && p.Width >= _w && p.Height >= _h && Sheet.Alpha))
		{
			return;
		}
		Draw(dc, Sheet, _w, _h, _film);
	}

	private void Draw(DrawingContext dc, PhotosSheet s, double w, double h, ImageSource? film = null)
	{
		Plate(dc, s, new Rect(0.0, 0.0, w, h));
		dc.DrawImage(film ?? s.Picture, new Rect(0.0, 0.0, w, h));
	}

	// Dark signs on nothing could not be seen on a dark page, and the other way round.
	private void Plate(DrawingContext dc, PhotosSheet s, Rect at)
	{
		if (s.Light >= 0.0 && (PageDark ? s.Light < 0.36 : s.Light > 0.74))
		{
			dc.DrawRectangle(PageDark ? PlateLight : PlateDark, null, at);
		}
	}

	internal void PutSharp(PhotosSheet s)
	{
		if (Sheet == null || s.W != Sheet.W || s.H != Sheet.H)
		{
			return;
		}
		Sharp = s;
		using (DrawingContext dc = _sharp.RenderOpen())
		{
			Plate(dc, s, s.Part);
			dc.DrawImage(s.Picture, s.Part);
		}
		if (Sheet.Alpha)
		{
			DrawBase();
		}
		Place();
	}

	internal void DropSharp()
	{
		if (Sharp == null)
		{
			return;
		}
		bool alpha = Sharp.Alpha;
		Sharp = null;
		using (_sharp.RenderOpen()) { }
		if (alpha && Sheet != null)
		{
			DrawBase();
		}
	}

	// ----- place and size

	private bool Across => _quarters % 2 != 0;

	// Points of the window per pixel: the whole picture in the window, but never larger than it is.
	internal double FitNow
	{
		get
		{
			Size r = Room;
			(double w, double h) = Across ? (_h, _w) : (_w, _h);
			return Math.Min(1.0 / _dpi, Math.Min(r.Width / w, r.Height / h));
		}
	}

	internal double Now => Math.Exp(_near.Value);

	internal double Percent => Math.Exp(_near.Target) * _dpi * 100.0;

	internal bool Fits => _fit;

	internal bool Larger => !_fit && (Math.Exp(_near.Target) * (Across ? _h : _w) > ActualWidth + 1.0 || Math.Exp(_near.Target) * (Across ? _w : _h) > ActualHeight + 1.0);

	private double Least => Math.Min(FitNow, 1.0 / _dpi);

	// to: points per pixel; at: what stays under it (null: the middle)
	internal void Near(double to, Point? at = null, bool atOnce = false)
	{
		if (Sheet == null)
		{
			return;
		}
		to = Math.Clamp(to, Least, MostPerPixel / _dpi);
		_fit = to <= FitNow * 1.0001;
		_hold = at ?? Middle;
		double z = Now;
		_held = (_hold - Middle - new Vector(_x, _y)) / z;
		_glide = default;
		_near.Target = Math.Log(to);
		if (atOnce || !Motion.Enabled)
		{
			_near.Jump(_near.Target);
			Follow();
			(_hold, _held) = (default, default);
			Place();
			Settle();
		}
		else
		{
			Frames.Run(Step);
		}
		Moved?.Invoke();
	}

	internal void By(double factor, Point? at = null) => Near(Math.Exp(_near.Target) * factor, at);

	internal void Whole() => Near(FitNow);

	internal void OneToOne(Point? at = null) => Near(1.0 / _dpi, at);

	// Between the whole picture and its own size (or twice, when the whole picture has that already)
	internal void Toggle(Point at)
	{
		if (!_fit)
		{
			Whole();
		}
		else
		{
			Near(FitNow * _dpi > 0.99 ? 2.0 / _dpi : 1.0 / _dpi, at);
		}
	}

	internal void Turn(int quarters)
	{
		if (Sheet == null)
		{
			return;
		}
		_quarters += quarters;
		_angle.Target = _quarters * 90.0;
		_fit = true;
		_hold = Middle;
		_held = new Vector(-_x, -_y) / Now;
		_near.Target = Math.Log(FitNow);
		if (!Motion.Enabled || !IsVisible)
		{
			_angle.Jump(_angle.Target);
			_near.Jump(_near.Target);
			(_x, _y) = (0.0, 0.0);
			Place();
		}
		else
		{
			Frames.Run(Step);
		}
		Moved?.Invoke();
	}

	// The turn has been written into the file: the same picture, read again, lies straight.
	internal void Straight(PhotosSheet s)
	{
		Put(s, 0, again: false);
	}

	private void Follow()
	{
		double z = Now;
		Vector from = _hold - Middle - _held * z;
		(_x, _y) = (from.X, from.Y);
		Inside();
	}

	// Not further than its edges
	private bool Inside()
	{
		double z = Now;
		(double w, double h) = Across ? (_h * z, _w * z) : (_w * z, _h * z);
		double mx = w > ActualWidth ? (w - ActualWidth) / 2.0 + 24.0 : 0.0, my = h > ActualHeight ? (h - ActualHeight) / 2.0 + 24.0 : 0.0;
		// (the 24 points beside the edge come in as the picture grows over the window, not in one step)
		mx = Math.Min(mx, Math.Max(0.0, w - ActualWidth) * 1.5);
		my = Math.Min(my, Math.Max(0.0, h - ActualHeight) * 1.5);
		double x = Math.Clamp(_x, -mx, mx), y = Math.Clamp(_y, -my, my);
		bool hit = x != _x || y != _y;
		(_x, _y) = (x, y);
		return hit;
	}

	private bool Step(double dt)
	{
		bool more = false;
		if (_near.Step(dt))
		{
			more = true;
		}
		if (_hold != default || _held != default)
		{
			Follow();
		}
		if (_angle.Step(dt))
		{
			more = true;
		}
		if (_gone.Step(dt))
		{
			_before.Opacity = _gone.Value;
			more = true;
		}
		else if (_before.Opacity != 0.0)
		{
			_before.Opacity = 0.0;
			using (_old.RenderOpen()) { }
		}
		if (_glide.LengthSquared > 0.0)
		{
			(_hold, _held) = (default, default);
			_x += _glide.X * dt;
			_y += _glide.Y * dt;
			_glide *= Math.Exp(-dt / 0.22);
			bool hit = Inside();
			if (_glide.Length < 12.0 || (hit && _glide.Length < 200.0))
			{
				_glide = default;
			}
			else
			{
				more = true;
			}
		}
		if (!more)
		{
			(_hold, _held) = (default, default);
		}
		Place(moving: more);
		if (!more)
		{
			Settle();
		}
		return more && IsVisible;
	}

	internal string QaRest => $"size {_near.Value} to {_near.Target} at {_near.Speed}, turn {_angle.Value} to {_angle.Target} at {_angle.Speed}, glide {_glide}, drag {_drag}";

	internal bool Moving => !_near.Resting || !_angle.Resting || _glide.LengthSquared > 0.0 || _drag != null;

	// Gives the drawing its place. At rest each dot of the picture is put on a dot of the screen.
	private void Place(bool moving = false)
	{
		if (Sheet == null || ActualWidth <= 0.0)
		{
			return;
		}
		double z = Now, angle = _angle.Value, zx = z, zy = z, x = Middle.X + _x, y = Middle.Y + _y;
		bool straight = !moving && Math.Abs(angle / 90.0 - Math.Round(angle / 90.0)) < 1e-6;
		if (straight)
		{
			BitmapSource p = Sheet.Picture;
			if (Sharp == null && Math.Abs(_w * z * _dpi - p.PixelWidth) < 1.0 && Math.Abs(_h * z * _dpi - p.PixelHeight) < 1.0)
			{
				(zx, zy) = (p.PixelWidth / (_w * _dpi), p.PixelHeight / (_h * _dpi));
			}
			(double w, double h) = Across ? (_h * zy, _w * zx) : (_w * zx, _h * zy);
			x = Math.Round((x - w / 2.0) * _dpi) / _dpi + w / 2.0;
			y = Math.Round((y - h / 2.0) * _dpi) / _dpi + h / 2.0;
		}
		Matrix m = new Matrix(zx, 0.0, 0.0, zy, -_w / 2.0 * zx, -_h / 2.0 * zy);
		if (angle != 0.0)
		{
			m.Rotate(angle);
			if (straight)
			{
				(m.M11, m.M12, m.M21, m.M22) = (Clean(m.M11, zx, zy), Clean(m.M12, zx, zy), Clean(m.M21, zx, zy), Clean(m.M22, zx, zy));
			}
		}
		m.Translate(x, y);
		_place.Matrix = m;
		// (squares as soon as one looks at single pixels)
		BitmapScalingMode mode = z * _dpi > 3.0 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.Linear;
		if (mode != _mode)
		{
			_base.Mode = _sharp.Mode = _mode = mode;
		}

		static double Clean(double v, double zx, double zy) => Math.Abs(v) < Math.Min(zx, zy) * 1e-9 ? 0.0 : v;
	}

	private BitmapScalingMode _mode = BitmapScalingMode.Linear;

	internal Matrix QaPlace => _place.Matrix;

	internal BitmapScalingMode QaMode => _mode;

	internal void QaStep(double seconds)
	{
		for (double t = 0.0; t < seconds; t += 1.0 / 120.0)
		{
			Step(1.0 / 120.0);
		}
	}

	private DispatcherTimer? _still;

	// A moment after the last movement: is what there is sharp enough.
	private void Settle()
	{
		if (Wants == null || Sheet == null)
		{
			return;
		}
		if (_still == null)
		{
			_still = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(40.0) };
			_still.Tick += delegate
			{
				_still!.Stop();
				if (Sheet != null)
				{
					Wants?.Invoke(Math.Exp(_near.Target) * _dpi);
				}
			};
		}
		_still.Stop();
		_still.Start();
	}

	internal void Rest() => _still?.Stop();

	// What of the picture one sees, in its own pixels.
	internal Rect Seen
	{
		get
		{
			Matrix m = _place.Matrix;
			if (!m.HasInverse)
			{
				return new Rect(0.0, 0.0, _w, _h);
			}
			m.Invert();
			Rect r = Rect.Transform(new Rect(0.0, 0.0, ActualWidth, ActualHeight), m);
			r.Intersect(new Rect(0.0, 0.0, _w, _h));
			return r;
		}
	}

	// The picture on the stage
	internal Rect Lies => Rect.Transform(new Rect(0.0, 0.0, _w, _h), _place.Matrix);

	protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
	{
		base.OnRenderSizeChanged(sizeInfo);
		_dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		if (_fit)
		{
			_near.Jump(Math.Log(FitNow));
			(_x, _y, _hold, _held) = (0.0, 0.0, default, default);
		}
		else
		{
			Inside();
		}
		Place();
		Moved?.Invoke();
		Settle();
	}

	// ----- the mouse

	private Point? _drag;

	private readonly Queue<(long At, Point Where)> _path = new Queue<(long, Point)>();

	internal Func<Point, bool>? EdgeAt;      // the wheel goes to another picture there

	internal Action<int>? Go;

	internal Func<bool> Free = () => true;   // false: something else has the mouse (the frame to cut out)

	private double _turned;

	protected override void OnMouseWheel(MouseWheelEventArgs e)
	{
		base.OnMouseWheel(e);
		e.Handled = true;
		Point at = e.GetPosition(this);
		if (EdgeAt?.Invoke(at) == true && (Keyboard.Modifiers & ModifierKeys.Control) == 0)
		{
			_turned += e.Delta;
			if (Math.Abs(_turned) >= 120.0)
			{
				Go?.Invoke(_turned > 0.0 ? -1 : 1);
				_turned = 0.0;
			}
			return;
		}
		By(Math.Pow(1.25, e.Delta / 120.0), at);
	}

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonDown(e);
		Focus();
		if (!Free())
		{
			return;
		}
		e.Handled = true;
		Point at = e.GetPosition(this);
		if (e.ClickCount == 2)
		{
			Toggle(at);
			return;
		}
		if (Larger && CaptureMouse())
		{
			_near.Jump(_near.Value);
			(_glide, _hold, _held) = (default, default, default);
			_drag = at;
			_path.Clear();
			Cursor = Cursors.SizeAll;
		}
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		if (_drag is not Point from)
		{
			return;
		}
		Point at = e.GetPosition(this);
		Pan(at - from);
		_drag = at;
		_path.Enqueue((Environment.TickCount64, at));
		while (_path.Count > 1 && Environment.TickCount64 - _path.Peek().At > 90L)
		{
			_path.Dequeue();
		}
	}

	internal void Pan(Vector by)
	{
		(_hold, _held) = (default, default);
		(_x, _y) = (_x + by.X, _y + by.Y);
		Inside();
		Place(moving: true);
		if (Sharp is { } s && !s.Part.Contains(Seen))
		{
			Settle();
		}
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonUp(e);
		if (_drag != null)
		{
			e.Handled = true;
			(long At, Point Where) first = _path.Count > 0 ? _path.Peek() : default;
			double s = (Environment.TickCount64 - first.At) / 1000.0;
			if (_path.Count > 1 && s is > 0.0 and < 0.15)
			{
				Glide((e.GetPosition(this) - first.Where) / Math.Max(s, 0.016));
			}
			ReleaseMouseCapture();
		}
	}

	internal void Glide(Vector speed)
	{
		if (Motion.Enabled && speed.Length > 60.0)
		{
			_glide = speed.Length > 6000.0 ? speed * (6000.0 / speed.Length) : speed;
			Frames.Run(Step);
		}
	}

	protected override void OnLostMouseCapture(MouseEventArgs e)
	{
		base.OnLostMouseCapture(e);
		_drag = null;
		_path.Clear();
		ClearValue(CursorProperty);
		if (_glide == default)
		{
			Place();
		}
		Settle();
	}
}
