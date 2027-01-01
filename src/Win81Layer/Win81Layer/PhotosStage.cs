#nullable enable

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// How another picture takes the place of the one that is shown.
internal enum PhotosComes { Swap, Grow, Slide, Fade, Shrink }

// The picture, and how it is moved, turned and made larger. It lies in a drawing of its own that is made once; every movement only
// gives it another place, which the graphics card does by itself. Over the picture in the size of the window comes a sharper
// version when one goes closer than that. All movements are springs: a new one takes the last one over where it is.
internal sealed class PhotosStage : FrameworkElement
{
	private sealed class Layer : DrawingVisual
	{
		internal BitmapScalingMode Mode
		{
			set => VisualBitmapScalingMode = value;
		}
	}

	// A picture that is on its way out, or a neighbour that looks in at the side while one drags.
	private sealed class Other
	{
		internal readonly Layer V = new Layer { Mode = BitmapScalingMode.Linear };
		internal PhotosComes How;
		internal double Off;      // pages away from the one that is shown
		internal Matrix At;
		internal bool Looks;      // a neighbour
	}

	internal const double MostPerPixel = 32.0;   // dots of the screen per pixel of the picture

	internal const int WholeMost = 26_000_000;   // up to here the sharp version is the whole picture, above it the part around the window

	private readonly ContainerVisual _below = new ContainerVisual(), _page = new ContainerVisual(), _world = new ContainerVisual(), _above = new ContainerVisual();

	private readonly Layer _base = new Layer(), _sharp = new Layer();

	private readonly VisualCollection _kids;

	private readonly MatrixTransform _place = new MatrixTransform(), _grown = new MatrixTransform();

	private readonly RectangleGeometry _round = new RectangleGeometry();

	private readonly List<Other> _others = new List<Other>();

	internal PhotosSheet? Sheet { get; private set; }

	internal PhotosSheet? Sharp { get; private set; }

	private PhotosSheet? _standIn;           // the small picture of the strip, until the real one is read

	private ImageSource? _film;

	private double _w = 1.0, _h = 1.0;       // of the picture, in its own pixels

	private int _quarters;                   // turned by the user

	private double _lean;                    // a little more than that, to straighten it

	private Spring _angle = new Spring(0.0, 0.30, 1.0, 0.05), _near = new Spring(0.0, 0.24, 1.0, 0.0006);

	private readonly Spring _gone = new Spring(0.0, 0.85, 1.0, 0.004), _away = new Spring(0.0, 0.26, 1.0, 0.01), _grow = new Spring(1.0, 0.34, 1.0, 0.002);

	private readonly Spring _slide = new Spring(0.0, 0.36, 1.0, 0.4), _midX = new Spring(0.0, 0.34, 1.0, 0.2), _midY = new Spring(0.0, 0.34, 1.0, 0.2), _bandX = new Spring(0.0, 0.30, 1.0, 0.2), _bandY = new Spring(0.0, 0.30, 1.0, 0.2);

	private double _x, _y;                   // of its middle from the middle of the stage

	private bool _fit = true;

	private Point _hold;                     // what stays where it is while the size changes: a place on the stage ...

	private Vector _held;                    // ... and what of the picture is there, without size

	private double _dpi = 1.0;

	private Vector _glide;

	internal Thickness Edge { get; private set; } = new Thickness(12.0);

	internal Brush PlateLight = Brushes.WhiteSmoke, PlateDark = Brushes.Black;

	internal bool PageDark = true;

	internal double Corner;                  // how round the corners of the whole picture are

	internal Action? Moved;                  // another size on the screen: for the number in the bar

	internal Action? Placed;                 // it lies somewhere else: for what floats over it

	internal Action<double>? Wants;          // at rest and too close for what there is: so many dots per pixel are needed

	internal PhotosStage()
	{
		_kids = new VisualCollection(this) { _below, _page, _above };
		_page.Children.Add(_world);
		_world.Children.Add(_base);
		_world.Children.Add(_sharp);
		_world.Transform = _place;
		_base.Mode = _sharp.Mode = BitmapScalingMode.Linear;
		ClipToBounds = true;
		Focusable = true;
		FocusVisualStyle = null;
		System.Windows.Automation.AutomationProperties.SetName(this, "Picture");
	}

	// A Mac's pictures come to rest with a little give; elsewhere they simply arrive.
	internal void Manner(bool gives)
	{
		Spring near = new Spring(_near.Value, gives ? 0.30 : 0.24, gives ? 0.86 : 1.0, 0.0006) { Target = _near.Target }, angle = new Spring(_angle.Value, 0.34, gives ? 0.84 : 1.0, 0.05) { Target = _angle.Target };
		(_near, _angle) = (near, angle);
	}

	protected override int VisualChildrenCount => _kids.Count;

	protected override Visual GetVisualChild(int index) => _kids[index];

	protected override void OnRender(DrawingContext dc) => dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));   // (so that the mouse finds it)

	// ----- what is shown

	internal bool Empty => Sheet == null;

	internal bool Stands => _standIn != null;

	internal string? StandsFor => _standIn?.Path;

	internal int Quarters => _quarters;

	internal Size Room => new Size(Math.Max(1.0, ActualWidth - Edge.Left - Edge.Right), Math.Max(1.0, ActualHeight - Edge.Top - Edge.Bottom));

	internal double Dpi => _dpi;

	// The middle of the room, where the picture lies.
	private Point Middle => new Point((ActualWidth + Edge.Left - Edge.Right) / 2.0, (ActualHeight + Edge.Top - Edge.Bottom) / 2.0);

	private PhotosSheet? Now_ => Sheet ?? _standIn;

	private long _changed;

	// Another version of the same picture keeps the place and the size; another picture begins anew.
	internal void Put(PhotosSheet s, int quarters, bool again, PhotosComes how = PhotosComes.Swap, int way = 1)
	{
		_dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		if (!again && Sheet == null && s.Path.Equals(StandsFor, StringComparison.OrdinalIgnoreCase))
		{
			_standIn = null;   // (its place was kept: it is on its way already, or has arrived)
		}
		else if (!again)
		{
			Leave(how, way);
		}
		_standIn = null;
		Sheet = s;
		_film = null;
		DropSharp();
		Begin(s, quarters, again);
	}

	private void Begin(PhotosSheet s, int quarters, bool again)
	{
		(_w, _h) = (Math.Max(1, s.W), Math.Max(1, s.H));
		DrawBase();
		if (!again)
		{
			(_quarters, _lean, _fit, _glide) = (quarters, 0.0, true, default);
			_angle.Jump(quarters * 90.0);
			(_x, _y) = (0.0, 0.0);
			foreach (Spring p in new[] { _midX, _midY, _bandX, _bandY })
			{
				p.Jump(0.0);
			}
			_near.Jump(Math.Log(FitNow));
		}
		else if (_fit)
		{
			_near.Jump(Math.Log(FitNow));
		}
		Place();
		Slides();
	}

	// The real one is not read yet: its small picture goes ahead.
	internal void StandIn(string path, BitmapSource small, int quarters, int way)
	{
		_dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		Leave(PhotosComes.Slide, way);
		Sheet = null;
		_film = null;
		DropSharp();
		_standIn = new PhotosSheet { Path = path, Picture = small, W = small.PixelWidth * 64, H = small.PixelHeight * 64 };
		Begin(_standIn, quarters, again: false);
	}

	// The picture that is shown makes room for another one.
	private void Leave(PhotosComes how, int way)
	{
		double w = ActualWidth;
		long now = Environment.TickCount64;
		bool hurry = now - _changed < 130L;   // (a key held down: each one simply stands there)
		_changed = now;
		if (!Motion.Enabled || !IsVisible || w <= 0.0 || how == PhotosComes.Swap || how == PhotosComes.Slide && hurry)
		{
			Still();
			return;
		}
		if (Now_ == null)
		{
			Still();
			_grow.Jump(0.0);
			_grow.Target = 1.0;
			Grows();
			Frames.Run(Step);
			return;
		}
		_grow.Jump(1.0);
		Grows();
		Other o = new Other { How = how, At = _place.Matrix };
		using (DrawingContext dc = o.V.RenderOpen())
		{
			Draw(dc, Now_, _w, _h, _film);
		}
		o.V.Transform = new MatrixTransform(o.At);
		o.V.Clip = _world.Clip?.Clone();
		switch (how)
		{
		case PhotosComes.Slide or PhotosComes.Shrink:
			End(x => x.How == PhotosComes.Fade || x.How == PhotosComes.Shrink || x.Looks && Math.Sign(x.Off) == way);
			_gone.Jump(0.0);
			_page.Opacity = 1.0;
			foreach (Other x in _others)
			{
				x.Off -= way;
			}
			if (Math.Abs(_slide.Value) > w * 1.2)
			{
				_slide.Jump(0.0);
			}
			_slide.Value += way * w;
			_slide.Target = 0.0;
			if (how == PhotosComes.Slide)
			{
				o.Off = -way;
			}
			else
			{
				_away.Jump(1.0);
				_away.Target = 0.0;
			}
			_others.Add(o);
			_below.Children.Add(o.V);
			break;
		default:
			Still();
			_gone.Jump(1.0);
			_gone.Target = 0.0;
			_page.Opacity = 0.0;
			_others.Add(o);
			_below.Children.Add(o.V);
			break;
		}
		Frames.Run(Step);
	}

	// Everything that was on its way is where it belongs.
	private void Still()
	{
		End(static _ => true);
		_slide.Jump(0.0);
		_gone.Jump(0.0);
		_away.Jump(0.0);
		_grow.Jump(1.0);
		Grows();
		_page.Opacity = 1.0;
		Slides();
	}

	private void End(Predicate<Other> which)
	{
		for (int i = _others.Count - 1; i >= 0; i--)
		{
			if (which(_others[i]))
			{
				_below.Children.Remove(_others[i].V);
				_others.RemoveAt(i);
			}
		}
	}

	internal void Clear()
	{
		Sheet = _standIn = null;
		_film = null;
		DropSharp();
		using (_base.RenderOpen()) { }
		Still();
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
		if (Now_ is not { } s || (Sharp is { Part: var p } && p.Width >= _w && p.Height >= _h && s.Alpha))
		{
			return;
		}
		Draw(dc, s, _w, _h, _film);
	}

	private void Draw(DrawingContext dc, PhotosSheet s, double w, double h, ImageSource? film = null)
	{
		Plate(dc, s, new Rect(0.0, 0.0, w, h));
		dc.DrawImage(film ?? s.Picture, new Rect(0.0, 0.0, w, h));
	}

	private bool Plated(PhotosSheet s) => s.Light >= 0.0 && (PageDark ? s.Light < 0.36 : s.Light > 0.74);

	// Dark signs on nothing could not be seen on a dark page, and the other way round.
	private void Plate(DrawingContext dc, PhotosSheet s, Rect at)
	{
		if (Plated(s))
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
			(double w, double h) = Across ? (_h, _w) : (_w, _h);
			return Fits_(w, h);
		}
	}

	private double Fits_(double w, double h)
	{
		Size r = Room;
		return Math.Min(1.0 / _dpi, Math.Min(r.Width / w, r.Height / h));
	}

	internal double Now => Math.Exp(_near.Value);

	internal double Percent => Math.Exp(_near.Target) * _dpi * 100.0;

	internal bool Fits => _fit;

	internal bool Larger => !_fit && (Math.Exp(_near.Target) * (Across ? _h : _w) > ActualWidth + 1.0 || Math.Exp(_near.Target) * (Across ? _w : _h) > ActualHeight + 1.0);

	private double Least => Math.Min(FitNow, 1.0 / _dpi);

	// Another room for the whole picture: it goes there on its own, or stands there at once.
	internal void Edges(Thickness to, bool atOnce = false)
	{
		if (to == Edge)
		{
			return;
		}
		Point was = Middle;
		Edge = to;
		Vector by = was - Middle;
		if (atOnce || !Motion.Enabled || !IsVisible || Now_ == null)
		{
			_midX.Jump(0.0);
			_midY.Jump(0.0);
			if (_fit)
			{
				_near.Jump(Math.Log(FitNow));
			}
		}
		else
		{
			_midX.Value += by.X;
			_midY.Value += by.Y;
			if (_fit)
			{
				_near.Target = Math.Log(FitNow);
			}
			Frames.Run(Step);
		}
		Place(moving: !_near.Resting || !_midX.Resting || !_midY.Resting);
		Moved?.Invoke();
		Settle();
	}

	// to: points per pixel; at: what stays under it (null: the middle)
	internal void Near(double to, Point? at = null, bool atOnce = false)
	{
		if (Sheet == null)
		{
			return;
		}
		double asked = to;
		to = Math.Clamp(to, Least, MostPerPixel / _dpi);
		bool moves = !atOnce && Motion.Enabled, end = Math.Abs(_near.Target - Math.Log(to)) < 1e-6;
		_fit = to <= FitNow * 1.0001;
		_hold = at ?? Middle;
		double z = Now;
		_held = (_hold - Middle - new Vector(_x, _y)) / z;
		_glide = default;
		_near.Target = Math.Log(to);
		if (!moves)
		{
			_near.Jump(_near.Target);
			Follow();
			(_hold, _held) = (default, default);
			Place();
			Settle();
		}
		else
		{
			if (end && Math.Abs(Math.Log(asked / to)) > 0.01)
			{
				// at the end of its size: it gives a little and comes back
				_near.Speed = Math.Clamp(_near.Speed + (asked < to ? -2.6 : 2.6), -3.4, 3.4);
				_near.Value += asked < to ? -0.001 : 0.001;
			}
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

	// How much larger a picture has to be to fill its own frame when it leans by so many degrees.
	internal static double Cover(double w, double h, double degrees)
	{
		double a = Math.Abs(degrees) * Math.PI / 180.0, c = Math.Cos(a), s = Math.Sin(a);
		return Math.Max((w * c + h * s) / w, (w * s + h * c) / h);
	}

	internal double Lean
	{
		get => _lean;
		set
		{
			_lean = value;
			Place();
		}
	}

	private void Follow()
	{
		double z = Now;
		Vector from = _hold - Middle - _held * z;
		(_x, _y) = (from.X, from.Y);
		Inside();
	}

	private (double X, double Y) Most
	{
		get
		{
			double z = Now;
			(double w, double h) = Across ? (_h * z, _w * z) : (_w * z, _h * z);
			double mx = w > ActualWidth ? (w - ActualWidth) / 2.0 + 24.0 : 0.0, my = h > ActualHeight ? (h - ActualHeight) / 2.0 + 24.0 : 0.0;
			// (the 24 points beside the edge come in as the picture grows over the window, not in one step)
			return (Math.Min(mx, Math.Max(0.0, w - ActualWidth) * 1.5), Math.Min(my, Math.Max(0.0, h - ActualHeight) * 1.5));
		}
	}

	// Not further than its edges
	private bool Inside()
	{
		(double mx, double my) = Most;
		// (larger than the window, it may use all of it: what the bar and the strip take of the room counts for the whole picture only)
		Vector off = new Point(ActualWidth / 2.0, ActualHeight / 2.0) - Middle;
		double cx = Share(mx) * off.X, cy = Share(my) * off.Y;
		double x = Math.Clamp(_x, cx - mx, cx + mx), y = Math.Clamp(_y, cy - my, cy + my);
		bool hit = x != _x || y != _y;
		(_x, _y) = (x, y);
		return hit;

		static double Share(double most) => Math.Min(1.0, most / 48.0);
	}

	private bool Step(double dt)
	{
		bool more = false, slides = false;
		if (_near.Step(dt))
		{
			more = true;
		}
		if (_hold != default || _held != default)
		{
			Follow();
		}
		more |= _angle.Step(dt) | _midX.Step(dt) | _midY.Step(dt);
		if (_glide.LengthSquared > 0.0)
		{
			(_hold, _held) = (default, default);
			_x += _glide.X * dt;
			_y += _glide.Y * dt;
			_glide *= Math.Exp(-dt / 0.22);
			double x = _x, y = _y;
			bool hit = Inside();
			if (hit && Motion.Enabled)
			{
				// at its edge: what is left of the way goes into the give
				if (x != _x && _glide.X != 0.0) { _bandX.Speed = Math.Clamp(_glide.X * 0.5, -900.0, 900.0); _bandX.Value += 0.01; _glide.X = 0.0; }
				if (y != _y && _glide.Y != 0.0) { _bandY.Speed = Math.Clamp(_glide.Y * 0.5, -900.0, 900.0); _bandY.Value += 0.01; _glide.Y = 0.0; }
			}
			if (_glide.Length < 12.0 || (hit && _glide.Length < 200.0))
			{
				_glide = default;
			}
			else
			{
				more = true;
			}
		}
		if (_drag == null)
		{
			more |= _bandX.Step(dt) | _bandY.Step(dt);
		}
		if (_swipe == null)
		{
			slides |= _slide.Step(dt);
		}
		if (_grow.Step(dt) || _page.Transform != null && _grow.Resting)
		{
			Grows();
			slides |= !_grow.Resting;
		}
		if (_gone.Step(dt) || _others.Exists(static o => o.How == PhotosComes.Fade))
		{
			// (the new one comes over the old one, which goes when it is hardly seen any more: no dip between two)
			_page.Opacity = 1.0 - _gone.Value;
			foreach (Other o in _others)
			{
				o.V.Opacity = o.How == PhotosComes.Fade ? Math.Min(1.0, _gone.Value * 2.5) : o.V.Opacity;
			}
			if (_gone.Resting)
			{
				End(static o => o.How == PhotosComes.Fade);
			}
			slides |= !_gone.Resting;
		}
		if (_away.Step(dt) || _others.Exists(static o => o.How == PhotosComes.Shrink))
		{
			foreach (Other o in _others)
			{
				if (o.How == PhotosComes.Shrink)
				{
					Matrix m = o.At;
					double k = 0.72 + 0.28 * _away.Value;
					m.ScaleAt(k, k, Middle.X, Middle.Y);
					((MatrixTransform)o.V.Transform).Matrix = m;
					o.V.Opacity = _away.Value;
				}
			}
			if (_away.Resting)
			{
				End(static o => o.How == PhotosComes.Shrink);
			}
			slides |= !_away.Resting;
		}
		Slides();
		if (!more)
		{
			(_hold, _held) = (default, default);
		}
		Place(moving: more);
		if (!more && !slides)
		{
			Settle();
		}
		return (more || slides) && IsVisible;
	}

	private void Grows()
	{
		if (_grow.Resting && _grow.Value == 1.0)
		{
			if (_page.Transform != null)
			{
				_page.Transform = null;
				_page.Opacity = 1.0;
			}
			return;
		}
		Matrix m = Matrix.Identity;
		double k = 0.94 + 0.06 * _grow.Value;
		m.ScaleAt(k, k, Middle.X, Middle.Y);
		_grown.Matrix = m;
		_page.Transform = _grown;
		_page.Opacity = Math.Clamp(_grow.Value * 2.2, 0.0, 1.0);
	}

	// The row the pictures lie in, each as wide as the window.
	private void Slides()
	{
		double w = ActualWidth, at = Math.Round(_slide.Value * _dpi) / _dpi;
		_page.Offset = new Vector(at, 0.0);
		for (int i = _others.Count - 1; i >= 0; i--)
		{
			Other o = _others[i];
			if (o.How != PhotosComes.Slide)
			{
				continue;
			}
			double x = at + Math.Round(o.Off * w * _dpi) / _dpi;
			if (!o.Looks && Math.Abs(x) >= w || _slide.Resting && _slide.Value == 0.0 && _swipe == null)
			{
				_below.Children.Remove(o.V);
				_others.RemoveAt(i);
				continue;
			}
			o.V.Offset = new Vector(x, 0.0);
		}
	}

	internal string QaRest => $"size {_near.Value} to {_near.Target} at {_near.Speed}, turn {_angle.Value} to {_angle.Target} at {_angle.Speed}, slide {_slide.Value} to {_slide.Target}, grow {_grow.Value}, glide {_glide}, drag {_drag}";

	internal bool Moving => !_near.Resting || !_angle.Resting || !_slide.Resting || !_grow.Resting || !_gone.Resting || !_away.Resting || !_midX.Resting || !_midY.Resting || !_bandX.Resting || !_bandY.Resting || _glide.LengthSquared > 0.0 || _drag != null || _swipe != null;

	internal double QaSlide => _slide.Value;

	internal ImageSource? QaFilm => _film;

	internal int QaOthers => _others.Count;

	internal double QaOpacity => _page.Opacity;

	internal double QaRound => _world.Clip is RectangleGeometry g ? g.RadiusX * Now : 0.0;

	private Matrix _flat = Matrix.Identity;   // its place without the leaning

	// Gives the drawing its place. At rest each dot of the picture is put on a dot of the screen.
	private void Place(bool moving = false)
	{
		if (Now_ is not { } sheet || ActualWidth <= 0.0)
		{
			return;
		}
		double z = Now, angle = _angle.Value, zx = z, zy = z, x = Middle.X + _x + _midX.Value + _bandX.Value, y = Middle.Y + _y + _midY.Value + _bandY.Value;
		bool straight = !moving && Math.Abs(angle / 90.0 - Math.Round(angle / 90.0)) < 1e-6;
		if (straight)
		{
			BitmapSource p = sheet.Picture;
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
		_flat = m;
		if (_lean != 0.0)
		{
			double k = Cover(_w, _h, _lean);
			m.ScaleAt(k, k, x, y);
			m.RotateAt(_lean, x, y);
			_page.Clip = new RectangleGeometry(Lies);
		}
		else if (_page.Clip != null)
		{
			_page.Clip = null;
		}
		_place.Matrix = m;
		Rounds(sheet, zx, zy);
		// (squares as soon as one looks at single pixels)
		BitmapScalingMode mode = z * _dpi > 3.0 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.Linear;
		if (mode != _mode)
		{
			_base.Mode = _sharp.Mode = _mode = mode;
		}
		Placed?.Invoke();

		static double Clean(double v, double zx, double zy) => Math.Abs(v) < Math.Min(zx, zy) * 1e-9 ? 0.0 : v;
	}

	// The corners of the whole picture are soft; they straighten as it grows over the window. A see-through picture has none of its own.
	private void Rounds(PhotosSheet s, double zx, double zy)
	{
		double over = Now / FitNow - 1.0, r = Corner <= 0.0 || _lean != 0.0 || s.Alpha && !Plated(s) ? 0.0 : Math.Min(Corner, 0.07 * Math.Min(_w * zx, _h * zy)) * Math.Clamp(1.0 - over * 2.0, 0.0, 1.0);
		if (r < 0.25)
		{
			if (_world.Clip != null)
			{
				_world.Clip = null;
			}
			return;
		}
		if (_round.RadiusX != r / zx || _round.RadiusY != r / zy || _round.Rect.Width != _w || _round.Rect.Height != _h)
		{
			(_round.Rect, _round.RadiusX, _round.RadiusY) = (new Rect(0.0, 0.0, _w, _h), r / zx, r / zy);
		}
		if (_world.Clip == null)
		{
			_world.Clip = _round;
		}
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
	internal void Settle()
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

	internal void Rest()
	{
		_still?.Stop();
		_swipes?.Stop();
		Frames.Stop(Step);
	}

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
	internal Rect Lies => Rect.Transform(new Rect(0.0, 0.0, _w, _h), _flat);

	protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
	{
		base.OnRenderSizeChanged(sizeInfo);
		Room_();
	}

	// Another scaling (it came to another screen): its size in units is mostly the same there, so nothing else says so.
	protected override void OnDpiChanged(DpiScale before, DpiScale now)
	{
		base.OnDpiChanged(before, now);
		_dpi = now.PixelsPerDip;
		if (ActualWidth > 0.0)
		{
			Room_();
		}
	}

	// It has another size, or its dots have.
	private void Room_()
	{
		_dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		if (_others.Count > 0 || !_slide.Resting)
		{
			Still();
		}
		if (_fit)
		{
			_near.Jump(Math.Log(FitNow));
			(_x, _y, _hold, _held) = (0.0, 0.0, default, default);
			_midX.Jump(0.0);
			_midY.Jump(0.0);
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

	private Point? _drag, _swipe;

	private double _swipeFrom;

	private readonly Queue<(long At, Point Where)> _path = new Queue<(long, Point)>();

	internal Func<Point, bool>? EdgeAt;      // the wheel goes to another picture there

	internal Action<int>? Go;

	internal Func<int, PhotosSheet?>? Beside;   // the neighbour so many away, if it is read already

	internal Func<int, int>? BesideTurned;

	internal Func<bool> Many = () => false;  // there are others to go to

	internal Func<bool> Free = () => true;   // false: something else has the mouse (the frame to cut out)

	private double _turned;

	protected override void OnMouseWheel(MouseWheelEventArgs e)
	{
		base.OnMouseWheel(e);
		e.Handled = true;
		if (!Free())
		{
			return;
		}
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
		if (Sheet == null || !CaptureMouse())
		{
			return;
		}
		_path.Clear();
		if (Larger)
		{
			_near.Jump(_near.Value);
			(_glide, _hold, _held) = (default, default, default);
			_drag = at;
			Cursor = Cursors.SizeAll;
		}
		else
		{
			BeginSwipe(at);
		}
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		if (_drag == null && _swipe == null)
		{
			return;
		}
		Point at = e.GetPosition(this);
		if (_drag is Point from)
		{
			Pull(at - from);
			_drag = at;
		}
		else
		{
			Swipe(at.X - _swipe!.Value.X);
		}
		_path.Enqueue((Environment.TickCount64, at));
		while (_path.Count > 1 && Environment.TickCount64 - _path.Peek().At > 90L)
		{
			_path.Dequeue();
		}
	}

	// With the hand: at its edge it gives a little and wants to go back.
	private void Pull(Vector by)
	{
		(_hold, _held) = (default, default);
		double x = _x + by.X + Free_(_bandX.Value), y = _y + by.Y + Free_(_bandY.Value);
		(_x, _y) = (x, y);
		Inside();
		(_bandX.Value, _bandY.Value) = Motion.Enabled ? (Band(x - _x), Band(y - _y)) : (0.0, 0.0);
		_bandX.Speed = _bandY.Speed = 0.0;
		_bandX.Target = _bandY.Target = 0.0;
		Place(moving: true);
		if (Sharp is { } s && !s.Part.Contains(Seen))
		{
			Settle();
		}
	}

	private const double Give = 90.0;

	private static double Band(double by) => Math.Sign(by) * (1.0 - 1.0 / (Math.Abs(by) * 0.55 / Give + 1.0)) * Give;

	private static double Free_(double band) => band == 0.0 ? 0.0 : Math.Sign(band) * (1.0 / (1.0 - Math.Min(0.98, Math.Abs(band) / Give)) - 1.0) * Give / 0.55;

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

	// ----- to the next one with the hand

	internal void BeginSwipe(Point at)
	{
		(_swipe, _swipeFrom) = (at, _slide.Value);
		_slide.Jump(_slide.Value);
	}

	private void Looks()
	{
		if (Beside == null || _others.Exists(static o => o.Looks))
		{
			return;
		}
		foreach (int way in new[] { -1, 1 })
		{
			if (Beside(way) is not { } s || _others.Exists(o => o.How == PhotosComes.Slide && Math.Abs(o.Off - way) < 0.5))
			{
				continue;
			}
			int turned = BesideTurned?.Invoke(way) ?? 0;
			(double w, double h) = (Math.Max(1, s.W), Math.Max(1, s.H));
			double z = turned % 2 != 0 ? Fits_(h, w) : Fits_(w, h), zx = z, zy = z;
			if (Math.Abs(w * z * _dpi - s.Picture.PixelWidth) < 1.0 && Math.Abs(h * z * _dpi - s.Picture.PixelHeight) < 1.0)
			{
				(zx, zy) = (s.Picture.PixelWidth / (w * _dpi), s.Picture.PixelHeight / (h * _dpi));
			}
			Matrix m = new Matrix(zx, 0.0, 0.0, zy, -w / 2.0 * zx, -h / 2.0 * zy);
			m.Rotate(turned * 90.0);
			Rect at = Rect.Transform(new Rect(0.0, 0.0, w, h), m);
			m.Translate(Math.Round((Middle.X + at.X) * _dpi) / _dpi - at.X, Math.Round((Middle.Y + at.Y) * _dpi) / _dpi - at.Y);
			Other o = new Other { How = PhotosComes.Slide, Looks = true, Off = way, At = m };
			using (DrawingContext dc = o.V.RenderOpen())
			{
				Draw(dc, s, w, h);
			}
			double r = s.Alpha && !Plated(s) ? 0.0 : Math.Min(Corner, 0.07 * Math.Min(at.Width, at.Height));
			o.V.Transform = new MatrixTransform(m);
			o.V.Clip = r < 0.25 ? null : new RectangleGeometry(new Rect(0.0, 0.0, w, h), r / zx, r / zy);
			_others.Add(o);
			_below.Children.Add(o.V);
		}
	}

	internal void Swipe(double by)
	{
		if (Math.Abs(by) < 3.0 && _slide.Value == _swipeFrom && _swipeFrom == 0.0 || ActualWidth <= 0.0)
		{
			return;
		}
		bool many = Many();
		if (many)
		{
			Looks();
		}
		double to = _swipeFrom + by;
		_slide.Value = _slide.Target = many ? Math.Clamp(to, -ActualWidth, ActualWidth) : Band(to);
		Slides();
	}

	// Let go: far or fast enough it goes on to the next one, else back. speed: points a second
	internal void EndSwipe(double speed)
	{
		if (_swipe == null)
		{
			return;
		}
		_swipe = null;
		double at = _slide.Value, will = at + speed * 0.13, far = Math.Max(60.0, ActualWidth * 0.3);
		int way = !Many() || at == 0.0 ? 0 : will < -far && at < 0.0 ? 1 : will > far && at > 0.0 ? -1 : 0;
		_slide.Speed = Math.Clamp(speed, -6000.0, 6000.0);
		_slide.Target = way == 0 || !Motion.Enabled ? 0.0 : -way * ActualWidth;   // (until the next one is there)
		if (!Motion.Enabled)
		{
			_slide.Jump(0.0);
			Slides();
		}
		else if (at != 0.0)
		{
			Frames.Run(Step);
		}
		if (way != 0)
		{
			_changed = 0L;
			Go?.Invoke(way);
		}
	}

	private bool _swiped;      // this gesture of the touchpad has done its work

	private DispatcherTimer? _swipes;

	private double _swipeSum;

	// Two fingers on a touchpad, or a wheel that tips to the side.
	internal void Sideways(int delta)
	{
		if (!Free() || Sheet == null && !_swiped)
		{
			return;
		}
		if (Larger)
		{
			Pan(new Vector(-delta * 0.8, 0.0));
			return;
		}
		// (a wheel tips in whole steps; a quick flick can bring as much in one message, and is still one gesture)
		if (delta != 0 && delta % 120 == 0 && _swipe == null && !_swiped && _swipes is not { IsEnabled: true })
		{
			Go?.Invoke(delta > 0 ? 1 : -1);
			return;
		}
		if (_swipes == null)
		{
			_swipes = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(110.0) };
			_swipes.Tick += delegate
			{
				_swipes!.Stop();
				if (!_swiped)
				{
					EndSwipe(0.0);
				}
				(_swiped, _swipeSum) = (false, 0.0);
			};
		}
		_swipes.Stop();
		_swipes.Start();
		if (_swiped)
		{
			return;   // (it still rolls out)
		}
		if (_swipe == null)
		{
			BeginSwipe(default);
		}
		_swipeSum -= delta * 1.6;
		Swipe(_swipeSum);
		if (Math.Abs(_slide.Value) > ActualWidth * 0.3 && Many())
		{
			EndSwipe(Math.Sign(_slide.Value) * 900.0);
			_swiped = true;
		}
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonUp(e);
		if (_drag == null && _swipe == null)
		{
			return;
		}
		e.Handled = true;
		(long At, Point Where) first = _path.Count > 0 ? _path.Peek() : default;
		double s = (Environment.TickCount64 - first.At) / 1000.0;
		Vector speed = _path.Count > 1 && s is > 0.0 and < 0.15 ? (e.GetPosition(this) - first.Where) / Math.Max(s, 0.016) : default;
		if (_swipe != null)
		{
			EndSwipe(speed.X);
		}
		else if (speed != default)
		{
			Glide(speed);
		}
		ReleaseMouseCapture();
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
		EndSwipe(0.0);
		_drag = null;
		_path.Clear();
		ClearValue(CursorProperty);
		if (!_bandX.Resting || !_bandY.Resting)
		{
			Frames.Run(Step);
		}
		else if (_glide == default)
		{
			Place();
		}
		Settle();
	}
}
