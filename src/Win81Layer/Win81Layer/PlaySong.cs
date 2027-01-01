#nullable enable

using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// Music: the picture of the album with a soft shadow, and what it is. The picture is a little smaller while the music stands still.
// Its shadow is a picture of a few dots that is made once; while it grows only its place changes, nothing is drawn again.
internal sealed class PlaySong : FrameworkElement
{
	private const double Still = 0.9;

	private readonly FilesLook _look;

	private readonly DrawingVisual _was = new DrawingVisual(), _now = new DrawingVisual();

	private readonly ContainerVisual _cover = new ContainerVisual();

	private readonly ScaleTransform _scale = new ScaleTransform(1.0, 1.0);

	private readonly TranslateTransform _place = new TranslateTransform();

	private readonly Spring _size, _comes = new Spring(1.0, 0.34, 1.0, 0.01), _x = new Spring(0.0, 0.34, 1.0, 0.3);

	private BitmapSource? _shadow;

	private ImageSource? _picture;

	private string _title = "", _artist = "", _album = "";

	private bool _known;

	private Thickness _free;

	private Rect _at;             // the picture when it is at its full size

	private Rect _words;

	internal PlaySong(FilesLook look)
	{
		_look = look;
		_size = new Spring(1.0, 0.46, look.Mac ? 0.58 : 1.0, 0.0006);
		IsHitTestVisible = false;
		_cover.Transform = _scale;
		_cover.Children.Add(_was);
		_cover.Children.Add(_now);
		AddVisualChild(_cover);
		RenderTransform = _place;
		RenderOptions.SetBitmapScalingMode(_cover, BitmapScalingMode.HighQuality);
	}

	protected override int VisualChildrenCount => 1;

	protected override Visual GetVisualChild(int i) => _cover;

	internal Rect QaCover => _at;

	internal Rect QaWords => _words;

	internal double QaSize => _size.Value;

	internal bool QaRests => _size.Resting && _comes.Resting && _x.Resting;

	// What other things take of it at the sides and at the foot.
	internal Thickness Free
	{
		get => _free;
		set
		{
			if (_free != value)
			{
				_free = value;
				Draw(comes: false);
				InvalidateVisual();
			}
		}
	}

	// It has just got another place: from the old one it glides there.
	internal void From(double dx)
	{
		if (Motion.Enabled && IsVisible)
		{
			_x.Value += dx;
			_x.Target = 0.0;
			_place.X = _x.Value;
			Frames.Run(Moves);
		}
	}

	internal void Takes(ImageSource? picture, string title, string artist, string album)
	{
		bool other = !_known || !ReferenceEquals(picture, _picture);
		(_known, _picture, _title, _artist, _album) = (true, picture, title, artist, album);
		AutomationProperties.SetName(this, string.Join(", ", new[] { title, artist, album }.Where(static s => s.Length > 0)));
		Draw(comes: other);
		InvalidateVisual();
	}

	internal void Plays(bool on)
	{
		double to = on || _look.Kind == StyleKind.Windows81 || !Motion.AllowPress ? 1.0 : Still;
		if (_size.Target == to)
		{
			return;
		}
		_size.Target = to;
		if (Motion.AllowPress && IsVisible)
		{
			RenderOptions.SetBitmapScalingMode(_cover, BitmapScalingMode.Linear);
			Frames.Run(Moves);
		}
		else
		{
			_size.Jump(to);
			Sized();
		}
	}

	private void Sized() => (_scale.ScaleX, _scale.ScaleY, _scale.CenterX, _scale.CenterY) = (_size.Value, _size.Value, _at.X + _at.Width / 2.0, _at.Y + _at.Height / 2.0);

	private bool Moves(double dt)
	{
		bool more = _size.Step(dt) | _comes.Step(dt) | _x.Step(dt);
		if (!IsVisible)
		{
			_size.Jump(_size.Target);
			_comes.Jump(1.0);
			_x.Jump(0.0);
			more = false;
		}
		Sized();
		_now.Opacity = Math.Clamp(_comes.Value, 0.0, 1.0);
		_place.X = more ? _x.Value : 0.0;
		if (_comes.Resting)
		{
			using (_was.RenderOpen()) { }
		}
		if (!more)
		{
			RenderOptions.SetBitmapScalingMode(_cover, BitmapScalingMode.HighQuality);
		}
		return more;
	}

	protected override void OnRenderSizeChanged(SizeChangedInfo s)
	{
		base.OnRenderSizeChanged(s);
		Draw(comes: false);
		InvalidateVisual();   // (the words were drawn before the picture had its new place)
	}

	private double Round => _look.Kind switch { StyleKind.Mac => 16.0, StyleKind.Windows11 => 8.0, StyleKind.Windows7 => 4.0, _ => 0.0 };

	private double Dpi => VisualTreeHelper.GetDpi(this).PixelsPerDip;

	private OneLine[] _lines = Array.Empty<OneLine>();

	private double[] _tops = Array.Empty<double>();

	private double _linesX;

	private bool _beside;         // the words stand beside the picture: in a low window

	// Where everything stands: the picture and the words under it, or beside it, as one thing in the middle of what is free.
	private void Lay()
	{
		double w = Math.Max(0.0, ActualWidth - _free.Left - _free.Right), h = Math.Max(0.0, ActualHeight - _free.Top - _free.Bottom), dpi = Dpi;
		_beside = h < 320.0 && w > h * 1.25;
		double side, room;
		if (_beside)
		{
			side = Math.Floor(Math.Clamp(Math.Min(h - 40.0, w * 0.42), 56.0, 280.0));
			room = Math.Max(60.0, w - side - 24.0 * 3.0);
		}
		else
		{
			side = Math.Floor(Math.Clamp(Math.Min(w - 48.0, h - 48.0 - 24.0 - 86.0), 72.0, 560.0));
			room = Math.Max(60.0, w - 48.0);
		}
		double big = side >= 440.0 ? 26.0 : side >= 200.0 ? 22.0 : 18.0, less = side >= 440.0 ? 2.0 : 0.0;
		OneLine[] title = OneLine.Wrap(_title, _look.Strong, big, _look.Ink, dpi, room, h > 380.0 || _beside && h > 160.0 ? 2 : 1);
		OneLine? artist = _artist.Length > 0 ? new OneLine(_artist, _look.Face, 15.0 + less, _look.Ink, dpi, room) : null, album = _album.Length > 0 ? new OneLine(_album, _look.Face, 13.0 + less, _look.Ink2, dpi, room) : null;
		_lines = title.Concat(new[] { artist, album }.OfType<OneLine>()).ToArray();
		_tops = new double[_lines.Length];
		double y = 0.0;
		for (int i = 0; i < _lines.Length; i++)
		{
			y += i == 0 ? 0.0 : i == title.Length ? 6.0 : i < title.Length ? 0.0 : 3.0;
			_tops[i] = y;
			y += _lines[i].Height;
		}
		double wide = _lines.Length > 0 ? _lines.Max(static l => l.Width) : 0.0;
		if (_beside)
		{
			double all = side + 24.0 + wide, x = _free.Left + Math.Max(24.0, Math.Round((w - all) / 2.0)), top = _free.Top + Math.Round((h - side) / 2.0);
			_at = new Rect(x, top, side, side);
			(_linesX, y) = (x + side + 24.0, top + Math.Round((side - y) / 2.0));
			_words = new Rect(_linesX, y, wide, _tops.Length > 0 ? _tops[^1] + _lines[^1].Height : 0.0);
		}
		else
		{
			double high = side + 24.0 + y, top = _free.Top + Math.Max(8.0, Math.Round((h - high) / 2.0));
			_at = new Rect(_free.Left + Math.Round((w - side) / 2.0), top, side, side);
			(_linesX, _words) = (_free.Left + w / 2.0, new Rect(_free.Left + (w - wide) / 2.0, top + side + 24.0, wide, y));
			y = top + side + 24.0;
		}
		for (int i = 0; i < _tops.Length; i++)
		{
			_tops[i] += y;
		}
	}

	private void Draw(bool comes)
	{
		if (ActualWidth <= 0.0 || !_known)
		{
			return;
		}
		Lay();
		comes &= Motion.Enabled && IsVisible;
		if (comes)
		{
			using DrawingContext old = _was.RenderOpen();
			if (_now.Drawing is { } d)
			{
				old.DrawDrawing(d);
			}
		}
		using (DrawingContext dc = _now.RenderOpen())
		{
			Picture(dc);
		}
		Sized();
		if (comes)
		{
			_comes.Jump(0.0);
			_comes.Target = 1.0;
			_now.Opacity = 0.0;
			Frames.Run(Moves);
		}
		else if (_comes.Resting)
		{
			_now.Opacity = 1.0;
		}
	}

	private void Picture(DrawingContext dc)
	{
		double r = Math.Min(Round, _at.Width * 0.08);
		if (_look.Kind != StyleKind.Windows81 && !_look.Pal.HighContrast)
		{
			_shadow ??= Shadow(_look.Dark ? 0.55 : 0.34);
			double k = _at.Width / Inner * Outer, far = (k - _at.Width) / 2.0;
			dc.DrawImage(_shadow, new Rect(_at.X - far, _at.Y - far + _at.Width * 0.045, k, k));
		}
		if (_picture != null)
		{
			double s = Math.Max(_at.Width / _picture.Width, _at.Height / _picture.Height), w = _picture.Width * s, h = _picture.Height * s;
			dc.PushClip(new RectangleGeometry(_at, r, r));
			dc.DrawImage(_picture, new Rect(_at.X + (_at.Width - w) / 2.0, _at.Y + (_at.Height - h) / 2.0, w, h));
			dc.Pop();
			Rect rim = _at;
			rim.Inflate(-0.5, -0.5);
			dc.DrawRoundedRectangle(null, Rim, rim, Math.Max(0.0, r - 0.5), Math.Max(0.0, r - 0.5));
		}
		else
		{
			LinearGradientBrush b = _look.Dark ? new LinearGradientBrush(Color.FromRgb(0x4A, 0x46, 0x43), Color.FromRgb(0x2C, 0x2A, 0x29), 90.0) : new LinearGradientBrush(Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xE2, 0xE0, 0xDD), 90.0);
			dc.DrawRoundedRectangle(_look.Kind == StyleKind.Windows81 ? _look.SidePicked : b, null, _at, r, r);
			OneLine note = new OneLine("\uE8D6", new Typeface(PcSettingsWindow.Glyphs, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Math.Round(_at.Width * 0.34), _look.Ink2, Dpi);
			note.Draw(dc, Math.Round(_at.X + (_at.Width - note.Width) / 2.0), Math.Round(_at.Y + (_at.Height - note.Height) / 2.0));
		}
	}

	private static readonly Pen Rim = MadeRim();

	private static Pen MadeRim()
	{
		Pen p = new Pen(PhotosGlass.Solid(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)), 1.0);
		p.Freeze();
		return p;
	}

	private const int Outer = 96, Inner = 72;

	// What a square leaves below itself when the light is soft: dark in the middle, nothing at the edges.
	private static BitmapSource Shadow(double strength)
	{
		const double soft = 4.6;
		double[] f = new double[Outer];
		for (int i = 0; i < Outer; i++)
		{
			double d = Math.Abs(i + 0.5 - Outer / 2.0);
			f[i] = 0.5 * (Erf((Inner / 2.0 + d) / soft) + Erf((Inner / 2.0 - d) / soft));
		}
		uint[] p = new uint[Outer * Outer];
		for (int y = 0; y < Outer; y++)
		{
			for (int x = 0; x < Outer; x++)
			{
				p[y * Outer + x] = (uint)Math.Round(255.0 * strength * f[x] * f[y]) << 24;
			}
		}
		BitmapSource s = BitmapSource.Create(Outer, Outer, 96.0, 96.0, PixelFormats.Pbgra32, null, p, Outer * 4);
		s.Freeze();
		return s;

		static double Erf(double x)
		{
			double t = 1.0 / (1.0 + 0.47047 * Math.Abs(x)), v = 1.0 - (0.3480242 * t - 0.0958798 * t * t + 0.7478556 * t * t * t) * Math.Exp(-x * x);
			return x < 0.0 ? -v : v;
		}
	}

	protected override void OnRender(DrawingContext dc)
	{
		if (!_known)
		{
			return;
		}
		for (int i = 0; i < _lines.Length && i < _tops.Length; i++)
		{
			_lines[i].Draw(dc, _beside ? _linesX : Math.Round(_linesX - _lines[i].Width / 2.0), _tops[i]);
		}
	}
}
