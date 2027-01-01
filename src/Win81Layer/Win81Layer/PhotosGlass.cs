#nullable enable

using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace Win81Layer;

// What floats over a picture or a film: glass that is thick enough to be read over anything, in the manner of the chosen style.
// (Used by the player too.)
internal sealed class PhotosGlass
{
	internal readonly StyleKind Kind;

	internal readonly bool Dark, Plain;      // plain: the colours of high contrast

	internal readonly Brush Body, Ink, Ink2, Hover, Down, Track, Accent;

	internal readonly Pen Edge;

	internal readonly double Round;          // of a pane; what lies in it is rounder by as much as it is further in

	internal readonly Typeface Face, Strong, Signs;

	internal bool Mac => Kind == StyleKind.Mac;

	// dark: whatever the rest of the window wears (over a film, in full screen)
	internal PhotosGlass(FilesLook look, bool? dark = null, bool thin = false)
	{
		(Kind, Dark) = (look.Kind, dark ?? look.Dark);
		(Face, Strong, Signs, Accent) = (look.Face, look.Strong, look.Signs, look.Accent);
		Round = Kind switch { StyleKind.Mac => 18.0, StyleKind.Windows11 => 8.0, StyleKind.Windows7 => 5.0, _ => 0.0 };
		Plain = look.Pal.HighContrast;
		if (Plain)
		{
			(Body, Ink, Ink2, Hover, Down, Track) = (SystemColors.WindowBrush, SystemColors.WindowTextBrush, SystemColors.WindowTextBrush, look.Row, look.Row, SystemColors.GrayTextBrush);
			Edge = Of(SystemColors.WindowTextBrush);
			return;
		}
		byte ink = Dark ? (byte)0xFF : (byte)0x00;
		Ink = Solid(Dark ? Color.FromRgb(0xF6, 0xF4, 0xF1) : Color.FromRgb(0x1E, 0x1C, 0x1A));
		Ink2 = Solid(Dark ? Color.FromArgb(0xA8, 0xF6, 0xF2, 0xEC) : Color.FromArgb(0xA4, 0x1E, 0x1A, 0x16));
		Hover = Solid(Color.FromArgb(Dark ? (byte)0x20 : (byte)0x12, ink, ink, ink));
		Down = Solid(Color.FromArgb(Dark ? (byte)0x34 : (byte)0x1E, ink, ink, ink));
		Track = Solid(Color.FromArgb(Dark ? (byte)0x3A : (byte)0x2A, ink, ink, ink));
		byte a = thin ? (byte)0x9C : (byte)0xC4;
		switch (Kind)
		{
		case StyleKind.Mac:
			Body = Fall(Dark ? Color.FromArgb(a, 0x3A, 0x37, 0x34) : Color.FromArgb((byte)(a + 0x1C), 0xFF, 0xFF, 0xFE), Dark ? Color.FromArgb((byte)(a + 0x08), 0x26, 0x24, 0x22) : Color.FromArgb((byte)(a + 0x14), 0xF6, 0xF4, 0xF1));
			Edge = Of(Fall(Dark ? Color.FromArgb(0x58, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x18, 0x00, 0x00, 0x00), Dark ? Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x30, 0x00, 0x00, 0x00)));
			break;
		case StyleKind.Windows11:
			Body = Solid(Dark ? Color.FromArgb(0xE6, 0x2C, 0x2C, 0x2C) : Color.FromArgb(0xEE, 0xF9, 0xF9, 0xF9));
			Edge = Of(Solid(Dark ? Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1C, 0x00, 0x00, 0x00)));
			break;
		case StyleKind.Windows81:
			Body = Solid(Dark ? Color.FromArgb(0xEC, 0x1D, 0x1D, 0x1D) : Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF));
			Edge = Of(Solid(Dark ? Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x38, 0x00, 0x00, 0x00)));
			break;
		default:
			// Aero: light falls on the upper half of the glass and stops at its middle
			Body = Dark ? Aero(Color.FromArgb(0xDC, 0x5A, 0x66, 0x74), Color.FromArgb(0xDC, 0x35, 0x3E, 0x49), Color.FromArgb(0xE2, 0x1F, 0x26, 0x2F), Color.FromArgb(0xE2, 0x2B, 0x34, 0x40)) : Aero(Color.FromArgb(0xEC, 0xFB, 0xFD, 0xFF), Color.FromArgb(0xE6, 0xE4, 0xEE, 0xF9), Color.FromArgb(0xE6, 0xCF, 0xDF, 0xF0), Color.FromArgb(0xEC, 0xE2, 0xED, 0xF9));
			Edge = Of(Solid(Dark ? Color.FromArgb(0xB0, 0x10, 0x16, 0x1E) : Color.FromArgb(0x90, 0x5B, 0x7A, 0x9E)));
			break;
		}
	}

	private static Brush Aero(Color a, Color b, Color c, Color d)
	{
		LinearGradientBrush g = new LinearGradientBrush { StartPoint = new Point(0.0, 0.0), EndPoint = new Point(0.0, 1.0) };
		foreach ((Color at, double where) in new[] { (a, 0.0), (b, 0.49), (c, 0.5), (d, 1.0) })
		{
			g.GradientStops.Add(new GradientStop(at, where));
		}
		g.Freeze();
		return g;
	}

	internal static SolidColorBrush Solid(Color c)
	{
		SolidColorBrush b = new SolidColorBrush(c);
		b.Freeze();
		return b;
	}

	private static Brush Fall(Color a, Color b)
	{
		LinearGradientBrush g = new LinearGradientBrush(a, b, 90.0);
		g.Freeze();
		return g;
	}

	private static Pen Of(Brush b, double w = 1.0)
	{
		Pen p = new Pen(b, w);
		p.Freeze();
		return p;
	}

	// A floating pane with something in it. round: another roundness than usual, for a capsule.
	internal Border Pane(UIElement? inside, Thickness padding, double round = -1.0)
	{
		Border b = new Border { Child = inside, Padding = padding, Background = Body, BorderBrush = Edge.Brush, BorderThickness = new Thickness(1.0), CornerRadius = new CornerRadius(Kind == StyleKind.Mac && round >= 0.0 ? round : Round), SnapsToDevicePixels = true };
		WindowChrome.SetIsHitTestVisibleInChrome(b, true);
		return b;
	}
}

// A button of such a pane: a sign or a word, round on a Mac. It draws itself, and gives a little when it is pressed.
internal sealed class PhotosKey : Button
{
	private readonly PhotosGlass _g;

	private string _sign, _word;

	private OneLine? _drawn;

	private bool _on;

	internal double Size = 15.0;

	internal Brush? Fill;        // a button that stands out

	internal Brush? FillInk;

	internal bool Ball;          // the glass ball of Windows 7

	internal PhotosKey(PhotosGlass g, int sign, string word, string name, Action? act, double size = 32.0)
	{
		(_g, _sign, _word) = (g, sign == 0 ? "" : char.ConvertFromUtf32(sign), word);
		OverridesDefaultStyle = true;
		Style = null;
		Focusable = false;
		MinWidth = MinHeight = 0.0;
		Height = size;
		if (word.Length == 0)
		{
			Width = size;
		}
		VerticalAlignment = VerticalAlignment.Center;
		WindowChrome.SetIsHitTestVisibleInChrome(this, true);
		Named(name);
		if (act != null)
		{
			Click += delegate { act(); };
		}
	}

	internal void Named(string name)
	{
		AutomationProperties.SetName(this, name.Split('\n')[0].Split(" (")[0]);
		ToolTip = name;
		ToolTipService.SetInitialShowDelay(this, 700);
	}

	internal bool On
	{
		get => _on;
		set
		{
			if (_on != value)
			{
				_on = value;
				InvalidateVisual();
			}
		}
	}

	internal void Shows(int sign, string word)
	{
		string s = sign == 0 ? "" : char.ConvertFromUtf32(sign);
		if (s != _sign || word != _word)
		{
			(_sign, _word, _drawn) = (s, word, null);
			InvalidateMeasure();
			InvalidateVisual();
		}
	}

	private OneLine? _gone;      // the sign that was there, while the new one takes its place

	private Spring? _turn;

	// Another sign that comes with a small movement: play and pause.
	internal void Turns(int sign)
	{
		string s = char.ConvertFromUtf32(sign);
		if (s == _sign)
		{
			return;
		}
		if (!Motion.AllowPress || !IsVisible || _g.Kind == StyleKind.Windows81)
		{
			_gone = null;
			Shows(sign, _word);
			return;
		}
		(_gone, _sign, _drawn) = (Drawn, s, null);
		_turn ??= new Spring(1.0, 0.30, 0.70, 0.005);
		_turn.Jump(0.0);
		_turn.Target = 1.0;
		InvalidateVisual();
		Frames.Run(Turning);
	}

	private bool Turning(double dt)
	{
		bool more = _turn!.Step(dt) && IsVisible;
		if (!more)
		{
			_turn.Jump(1.0);
			_gone = null;
		}
		InvalidateVisual();
		return more;
	}

	private OneLine Drawn => _drawn ??= new OneLine(_sign.Length > 0 ? _sign : _word, _sign.Length > 0 ? _g.Signs : Fill != null ? _g.Strong : _g.Face, _sign.Length > 0 ? Size : 13.0, (Fill != null ? FillInk : null) ?? _g.Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);

	protected override Size MeasureOverride(Size available) => new Size(double.IsNaN(Width) ? Math.Ceiling(Drawn.Width) + 24.0 : Width, Height);

	protected override Size ArrangeOverride(Size size) => size;

	// Another scaling (it came to another screen): letters are fitted to the dots of one.
	protected override void OnDpiChanged(DpiScale before, DpiScale now)
	{
		base.OnDpiChanged(before, now);
		_drawn = _gone = null;
		InvalidateMeasure();
		InvalidateVisual();
	}

	protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); InvalidateVisual(); }

	protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); InvalidateVisual(); }

	protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
	{
		base.OnPropertyChanged(e);
		if (e.Property == IsEnabledProperty)
		{
			InvalidateVisual();
		}
	}

	private Spring? _give;

	private ScaleTransform? _size;

	protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
	{
		base.OnIsPressedChanged(e);
		InvalidateVisual();
		if (_g.Mac && Motion.AllowPress)
		{
			_give ??= new Spring(1.0, 0.24, 0.52, 0.002);
			_give.Target = IsPressed ? 0.88 : 1.0;
			RenderTransformOrigin = new Point(0.5, 0.5);
			Frames.Run(Gives);
		}
	}

	private bool Gives(double dt)
	{
		bool more = _give!.Step(dt) && IsVisible;
		if (_give.Value == 1.0 || !more && !IsPressed)
		{
			RenderTransform = null;
			return more;
		}
		_size ??= new ScaleTransform();
		_size.ScaleX = _size.ScaleY = _give.Value;
		if (!ReferenceEquals(RenderTransform, _size))
		{
			RenderTransform = _size;
		}
		return more;
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, r = _g.Kind switch { StyleKind.Mac => h / 2.0, StyleKind.Windows11 => 4.0, StyleKind.Windows7 => Ball ? h / 2.0 : 3.0, _ => 0.0 };
		Rect all = new Rect(0.0, 0.0, w, h);
		dc.DrawRectangle(Brushes.Transparent, null, all);
		if (Ball)
		{
			Rect ball = new Rect(0.5, 0.5, w - 1.0, h - 1.0);
			dc.DrawRoundedRectangle(_g.Body, _g.Edge, ball, r, r);
		}
		if (Fill != null)
		{
			dc.DrawRoundedRectangle(Fill, null, all, r, r);
			if (_g.Kind == StyleKind.Windows7)
			{
				dc.DrawRoundedRectangle(Gloss, null, new Rect(1.0, 1.0, w - 2.0, Math.Floor(h / 2.0) - 1.0), r - 1.0, r - 1.0);
			}
		}
		if (_on || IsEnabled && (IsPressed || IsMouseOver))
		{
			dc.DrawRoundedRectangle(IsPressed || _on && !IsMouseOver ? _g.Down : _g.Hover, null, all, r, r);
		}
		if (!IsEnabled)
		{
			dc.PushOpacity(0.36);
		}
		if (_gone != null)
		{
			double t = _turn!.Value;
			Sign(dc, _gone, 1.0 - t * 1.6, 1.0 - 0.5 * t);
			Sign(dc, Drawn, t * 1.6 - 0.2, 0.5 + 0.5 * t);
		}
		else
		{
			Sign(dc, Drawn, 1.0, 1.0);
		}
		if (!IsEnabled)
		{
			dc.Pop();
		}
	}

	private static readonly Brush Gloss = PhotosGlass.Solid(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));

	private void Sign(DrawingContext dc, OneLine l, double seen, double size)
	{
		double w = ActualWidth, h = ActualHeight, x = Math.Round((w - l.Width) / 2.0), y = (_word.Length > 0 ? Math.Floor((h - l.Height) / 2.0) : Math.Round((h - l.Height) / 2.0)) - (_word.Length > 0 && _g.Kind == StyleKind.Windows11 ? 1.0 : 0.0);
		if (seen >= 1.0 && size == 1.0)
		{
			l.Draw(dc, x, y);
		}
		else if (seen > 0.0)
		{
			dc.PushOpacity(Math.Min(1.0, seen));
			dc.PushTransform(new ScaleTransform(size, size, w / 2.0, h / 2.0));
			l.Draw(dc, x, y);
			dc.Pop();
			dc.Pop();
		}
	}
}

// The ground behind a picture takes a little of its colours: six by four of them, worked out once when it is read, laid over the
// page as a picture of a few dots that is drawn large and so has no edges anywhere.
internal sealed class PhotosGround : FrameworkElement
{
	private const int Wide = 6, High = 4, W = 48, H = 32;

	private readonly DrawingVisual _was = new DrawingVisual(), _now = new DrawingVisual();

	private BitmapSource? _shown;

	private uint[]? _tones;

	private readonly Spring _comes = new Spring(1.0, 0.55, 1.0, 0.01);

	private readonly bool _dark, _flat;

	private readonly double _strength;

	// flat: one colour for all of it (Windows 8.1)
	internal PhotosGround(bool dark, bool flat, double strength)
	{
		(_dark, _flat, _strength) = (dark, flat, strength);
		IsHitTestVisible = false;
		ClipToBounds = true;
		AddVisualChild(_was);
		AddVisualChild(_now);
		RenderOptions.SetBitmapScalingMode(_was, BitmapScalingMode.Linear);
		RenderOptions.SetBitmapScalingMode(_now, BitmapScalingMode.Linear);
		_now.Opacity = _was.Opacity = 0.0;
	}

	protected override int VisualChildrenCount => 2;

	protected override Visual GetVisualChild(int i) => i == 0 ? _was : _now;

	internal bool QaTinted => _shown != null;

	internal uint[]? Tones => _tones;

	internal void Takes(uint[]? tones, bool atOnce = false)
	{
		if (ReferenceEquals(tones, _tones))
		{
			return;
		}
		_tones = tones;
		using (DrawingContext dc = _was.RenderOpen())
		{
			if (_shown != null)
			{
				dc.DrawImage(_shown, Whole);
			}
		}
		_shown = tones == null || _strength <= 0.0 ? null : Made(tones, _dark, _flat);
		DrawNow();
		if (atOnce || !Motion.Enabled || !IsVisible)
		{
			_comes.Jump(1.0);
			Mix();
		}
		else
		{
			_comes.Jump(0.0);
			_comes.Target = 1.0;
			Mix();
			Frames.Run(Comes);
		}
	}

	private Rect Whole => new Rect(-ActualWidth / W, -ActualHeight / H, ActualWidth * (1.0 + 2.0 / W), ActualHeight * (1.0 + 2.0 / H));

	private void DrawNow()
	{
		using DrawingContext dc = _now.RenderOpen();
		if (_shown != null && ActualWidth > 0.0)
		{
			dc.DrawImage(_shown, Whole);
		}
	}

	private bool Comes(double dt)
	{
		bool more = _comes.Step(dt) && IsVisible;
		Mix();
		return more;
	}

	private void Mix()
	{
		double c = _comes.Value;
		_now.Opacity = _strength * c;
		_was.Opacity = _strength * (1.0 - c) / Math.Max(0.02, 1.0 - _strength * c);   // (the two together are always as strong as one)
		if (_comes.Resting)
		{
			_was.Opacity = 0.0;
			using (_was.RenderOpen()) { }
		}
	}

	protected override void OnRenderSizeChanged(SizeChangedInfo s)
	{
		base.OnRenderSizeChanged(s);
		_comes.Jump(1.0);
		Mix();
		DrawNow();
	}

	// The colours of a picture in a grid. p: its dots, blue first.
	internal static unsafe uint[] Of(uint* p, int w, int h)
	{
		uint[] all = new uint[Wide * High];
		for (int y = 0; y < High; y++)
		{
			for (int x = 0; x < Wide; x++)
			{
				int x0 = x * w / Wide, x1 = Math.Max(x0 + 1, (x + 1) * w / Wide), y0 = y * h / High, y1 = Math.Max(y0 + 1, (y + 1) * h / High);
				int dx = Math.Max(1, (x1 - x0) / 20), dy = Math.Max(1, (y1 - y0) / 20);
				long r = 0L, g = 0L, b = 0L, n = 0L;
				for (int j = y0; j < y1 && j < h; j += dy)
				{
					uint* row = p + (long)j * w;
					for (int i = x0; i < x1 && i < w; i += dx)
					{
						uint c = row[i];
						r += c >> 16 & 255u;
						g += c >> 8 & 255u;
						b += c & 255u;
						n++;
					}
				}
				n = Math.Max(1L, n);
				all[y * Wide + x] = 0xFF000000u | (uint)(r / n) << 16 | (uint)(g / n) << 8 | (uint)(b / n);
			}
		}
		return all;
	}

	internal static uint[] Of(BitmapSource s)
	{
		// (a small copy first: a cover can be large)
		double k = Math.Min(1.0, 96.0 / Math.Max(s.PixelWidth, s.PixelHeight));
		BitmapSource small = new FormatConvertedBitmap(k < 1.0 ? new TransformedBitmap(s, new ScaleTransform(k, k)) : s, PixelFormats.Bgr32, null, 0.0);
		uint[] p = new uint[small.PixelWidth * small.PixelHeight];
		small.CopyPixels(p, small.PixelWidth * 4, 0);
		unsafe
		{
			fixed (uint* at = p)
			{
				return Of(at, small.PixelWidth, small.PixelHeight);
			}
		}
	}

	private static BitmapSource Made(uint[] tones, bool dark, bool flat)
	{
		(double R, double G, double B)[] t = new (double, double, double)[tones.Length];
		(double R, double G, double B) mean = default;
		for (int i = 0; i < t.Length; i++)
		{
			double r = tones[i] >> 16 & 255u, g = tones[i] >> 8 & 255u, b = tones[i] & 255u, grey = 0.3 * r + 0.59 * g + 0.11 * b;
			// a little more colour than it has, and as light as the page: what is written on it must stay easy to read
			(r, g, b) = (grey + (r - grey) * 1.35, grey + (g - grey) * 1.35, grey + (b - grey) * 1.35);
			double k = dark ? Math.Min(0.62, 92.0 / Math.Max(1.0, grey)) : 1.0;
			(r, g, b) = dark ? (r * k, g * k, b * k) : (255.0 - (255.0 - r) * 0.62, 255.0 - (255.0 - g) * 0.62, 255.0 - (255.0 - b) * 0.62);
			t[i] = (r, g, b);
			mean = (mean.R + r / t.Length, mean.G + g / t.Length, mean.B + b / t.Length);
		}
		if (flat)
		{
			BitmapSource one = BitmapSource.Create(1, 1, 96.0, 96.0, PixelFormats.Bgr32, null, new[] { Packed(mean.R, mean.G, mean.B) }, 4);
			one.Freeze();
			return one;
		}
		uint[] p = new uint[W * H];
		for (int y = 0; y < H; y++)
		{
			for (int x = 0; x < W; x++)
			{
				double u = (x + 0.5) / W * Wide - 0.5, v = (y + 0.5) / H * High - 0.5;
				int i = (int)Math.Floor(u), j = (int)Math.Floor(v);
				double fu = u - i, fv = v - j, r = 0.0, g = 0.0, b = 0.0;
				for (int n = -1; n <= 2; n++)
				{
					double wv = Soft(n - fv);
					for (int m = -1; m <= 2; m++)
					{
						double k = wv * Soft(m - fu);
						(double R, double G, double B) c = t[Math.Clamp(j + n, 0, High - 1) * Wide + Math.Clamp(i + m, 0, Wide - 1)];
						(r, g, b) = (r + k * c.R, g + k * c.G, b + k * c.B);
					}
				}
				p[y * W + x] = Packed(r, g, b);
			}
		}
		BitmapSource s = BitmapSource.Create(W, H, 96.0, 96.0, PixelFormats.Bgr32, null, p, W * 4);
		s.Freeze();
		return s;

		static uint Packed(double r, double g, double b) => 0xFF000000u | (uint)Math.Clamp(r, 0.0, 255.0) << 16 | (uint)Math.Clamp(g, 0.0, 255.0) << 8 | (uint)Math.Clamp(b, 0.0, 255.0);

		// (the spline that never shows where one colour ends)
		static double Soft(double d)
		{
			d = Math.Abs(d);
			return d < 1.0 ? (4.0 - 6.0 * d * d + 3.0 * d * d * d) / 6.0 : d < 2.0 ? (2.0 - d) * (2.0 - d) * (2.0 - d) / 6.0 : 0.0;
		}
	}
}
