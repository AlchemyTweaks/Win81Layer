#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Rectangle = System.Drawing.Rectangle;

namespace Win81Layer;

// How long the break still is. By the clock and not by counting: whoever looks away, or a PC that slept, finds the right time.
internal sealed class ShowCount
{
	internal const int Most = 180;

	private readonly Func<long> _now;     // ms

	private long _ends, _left;

	internal bool Held { get; private set; }

	internal double Whole { get; private set; }   // what the ring is full at, in seconds

	internal ShowCount(int minutes, Func<long>? now = null)
	{
		_now = now ?? (() => Environment.TickCount64);
		Set(minutes * 60.0);
	}

	// Seconds; below zero: it has been over for this long.
	internal double Left => (Held ? _left : _ends - _now()) / 1000.0;

	// (the last second is shown until it is over: 0:00 is the end and not the second before it)
	internal int Shown => (int)Math.Ceiling(Left - 0.0005);

	internal bool Over => Left <= 0.0;

	// Until the next number.
	internal int NextMs
	{
		get
		{
			double l = Left, part = l - Math.Floor(l);
			return Math.Clamp((int)Math.Ceiling((part < 0.001 ? 1.0 : part) * 1000.0), 5, 1000);
		}
	}

	internal void Set(double seconds)
	{
		seconds = Math.Clamp(seconds, 60.0, Most * 60.0);
		Whole = seconds;
		_left = (long)(seconds * 1000.0);
		_ends = _now() + _left;
		_typedAt = long.MinValue / 2;
	}

	// To the next whole minute, up or down.
	internal void By(int minutes)
	{
		double left = Math.Max(0.0, Left);
		double whole = minutes > 0 ? Math.Floor((left + 15.0) / 60.0) + minutes : Math.Ceiling((left - 15.0) / 60.0) + minutes;
		if (minutes < 0 && Math.Max(whole * 60.0, 60.0) >= left)
		{
			return;   // (a minute is the least there is: what is shorter already does not become longer by less)
		}
		(bool held, double ring, bool full) = (Held, Whole, left >= Whole - 15.0);
		Set(whole * 60.0);
		// (while one still chooses it stays full; later a minute more or less is a piece of the ring)
		Whole = full ? Whole : Math.Max(ring, Whole);
		Held = held;
	}

	private long _typedAt = long.MinValue / 2;

	private int _typed;

	// 1 and 5 shortly after each other are fifteen minutes.
	internal void Digit(int d)
	{
		long now = _now();
		int number = now - _typedAt < 1500L ? _typed * 10 + d : d;
		if (number > Most)
		{
			number = d;
		}
		_typed = number;
		if (number > 0)
		{
			Set(number * 60.0);
		}
		_typedAt = now;
	}

	internal void Hold()
	{
		if (Held)
		{
			_ends = _now() + _left;
		}
		else
		{
			_left = _ends - _now();
		}
		Held = !Held;
	}

	internal static string Words(int seconds)
	{
		int s = Math.Abs(seconds);
		return (seconds < 0 ? "+" : "") + (s >= 3600 ? (s / 3600) + ":" + (s / 60 % 60).ToString("00", CultureInfo.InvariantCulture) : (s / 60).ToString(CultureInfo.InvariantCulture)) + ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture);
	}
}

// What is seen of it: behind, the ring or the line, the numbers. Each a picture of its own, so a second changes only what it must.
internal sealed class ShowFace : FrameworkElement
{
	private readonly DrawingVisual _back = new DrawingVisual(), _ring = new DrawingVisual(), _figures = new DrawingVisual();

	private readonly FilesLook _look;

	private readonly bool _dark;

	private readonly Brush _ink, _ink2, _accent, _track;

	private readonly Typeface _large, _small;

	internal ImageSource? Behind;

	private string _shown = "", _below = "";

	private double _share = -1.0;

	internal ShowFace(FilesLook look)
	{
		(_look, _dark) = (look, look.Dark || look.Kind is StyleKind.Windows81 or StyleKind.Windows7);
		bool plain = look.Pal.HighContrast;
		_ink = plain ? SystemColors.WindowTextBrush : PhotosGlass.Solid(_dark ? Color.FromRgb(0xFA, 0xF7, 0xF3) : Color.FromRgb(0x22, 0x1E, 0x1A));
		_ink2 = plain ? SystemColors.WindowTextBrush : PhotosGlass.Solid(_dark ? Color.FromArgb(0xB4, 0xFA, 0xF6, 0xF0) : Color.FromArgb(0xB0, 0x22, 0x1C, 0x16));
		_track = plain ? SystemColors.GrayTextBrush : PhotosGlass.Solid(_dark ? Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1E, 0x00, 0x00, 0x00));
		_accent = plain ? SystemColors.HighlightBrush : look.Kind == StyleKind.Windows81 ? _ink : look.Accent;
		FontFamily of = new FontFamily(look.Kind == StyleKind.Windows11 || look.Mac ? "Segoe UI Variable Display, Segoe UI" : "Segoe UI");
		_large = new Typeface(of, FontStyles.Normal, look.Kind == StyleKind.Windows11 ? FontWeights.SemiBold : look.Mac ? FontWeights.Light : FontWeights.Light, FontStretches.Normal);
		_small = new Typeface(of, FontStyles.Normal, look.Kind == StyleKind.Windows81 ? FontWeights.Light : FontWeights.Normal, FontStretches.Normal);
		AddVisualChild(_back);
		AddVisualChild(_ring);
		AddVisualChild(_figures);
		RenderOptions.SetBitmapScalingMode(_back, BitmapScalingMode.Linear);
	}

	protected override int VisualChildrenCount => 3;

	protected override Visual GetVisualChild(int i) => i == 0 ? _back : i == 1 ? _ring : _figures;

	protected override void OnRender(DrawingContext dc) => dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));

	protected override void OnRenderSizeChanged(SizeChangedInfo s)
	{
		base.OnRenderSizeChanged(s);
		Back();
		(string a, string b, double c) = (_shown, _below, _share);
		(_shown, _share) = ("", -1.0);
		if (a.Length > 0)
		{
			Shows(a, b, c);
		}
	}

	private double W => ActualWidth;

	private double H => ActualHeight;

	// Of the ring.
	private double Radius => Math.Round(Math.Min(W * 0.36, H * 0.33));

	private Point Middle => new Point(Math.Round(W / 2.0), Math.Round(H * 0.47));

	private static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

	private void Back()
	{
		using DrawingContext dc = _back.RenderOpen();
		Rect all = new Rect(0.0, 0.0, W, H);
		if (_look.Pal.HighContrast)
		{
			dc.DrawRectangle(SystemColors.WindowBrush, null, all);
			return;
		}
		Color tone = (_look.Accent as SolidColorBrush)?.Color ?? Colors.SteelBlue;
		switch (_look.Kind)
		{
		case StyleKind.Windows81:
			// one colour, as its own full pages are
			double light = 0.299 * tone.R + 0.587 * tone.G + 0.114 * tone.B;
			dc.DrawRectangle(PhotosGlass.Solid(Mix(tone, Colors.Black, Math.Clamp((light - 70.0) / light, 0.0, 0.7))), null, all);
			return;
		case StyleKind.Windows7:
			RadialGradientBrush sky = new RadialGradientBrush { Center = new Point(0.5, 1.02), GradientOrigin = new Point(0.5, 1.02), RadiusX = 0.95, RadiusY = 1.1 };
			sky.GradientStops.Add(new GradientStop(Color.FromRgb(0x4E, 0x9C, 0xCB), 0.0));
			sky.GradientStops.Add(new GradientStop(Color.FromRgb(0x25, 0x6C, 0xA6), 0.42));
			sky.GradientStops.Add(new GradientStop(Color.FromRgb(0x10, 0x35, 0x62), 1.0));
			sky.Freeze();
			dc.DrawRectangle(sky, null, all);
			double w = Math.Round(Math.Min(W * 0.62, H * 1.02)), h = Math.Round(w * 0.47);
			Rect pane = new Rect(Math.Round((W - w) / 2.0), Math.Round(Middle.Y - h / 2.0), w, h);
			LinearGradientBrush glass = new LinearGradientBrush { StartPoint = new Point(0.0, 0.0), EndPoint = new Point(0.0, 1.0) };
			foreach ((byte a, double at) in new (byte, double)[] { (0x46, 0.0), (0x22, 0.495), (0x0C, 0.5), (0x1E, 1.0) })
			{
				glass.GradientStops.Add(new GradientStop(Color.FromArgb(a, 0xFF, 0xFF, 0xFF), at));
			}
			glass.Freeze();
			dc.DrawRoundedRectangle(PhotosGlass.Solid(Color.FromArgb(0x50, 0x0A, 0x22, 0x40)), ShowKey.Stroke(PhotosGlass.Solid(Color.FromArgb(0xA0, 0x08, 0x1C, 0x34)), 1.0), new Rect(pane.X - 0.5, pane.Y - 0.5, pane.Width + 1.0, pane.Height + 1.0), 8.5, 8.5);
			dc.DrawRoundedRectangle(glass, ShowKey.Stroke(PhotosGlass.Solid(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)), 1.0), new Rect(pane.X + 0.5, pane.Y + 0.5, pane.Width - 1.0, pane.Height - 1.0), 7.5, 7.5);
			return;
		}
		// What was on the screen, as colours only, and the tone of the style over it.
		bool mac = _look.Mac;
		Color body = _dark ? mac ? Color.FromRgb(0x1C, 0x18, 0x15) : Color.FromRgb(0x1B, 0x1C, 0x1F) : mac ? Color.FromRgb(0xF7, 0xF2, 0xEC) : Color.FromRgb(0xF3, 0xF4, 0xF7);
		dc.DrawImage(Toned(Behind as BitmapSource, body, _dark), new Rect(-W * 0.02, -H * 0.02, W * 1.04, H * 1.04));
		if (mac)
		{
			// (a disc of glass that the numbers stand in)
			double r = Radius - 15.0;
			LinearGradientBrush disc = new LinearGradientBrush(_dark ? Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF), _dark ? Color.FromArgb(0x06, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF), 90.0);
			LinearGradientBrush rim = new LinearGradientBrush(_dark ? Color.FromArgb(0x3C, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF), _dark ? Color.FromArgb(0x0C, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1C, 0x00, 0x00, 0x00), 90.0);
			disc.Freeze();
			rim.Freeze();
			dc.DrawEllipse(disc, ShowKey.Stroke(rim, 1.0), Middle, r - 0.5, r - 0.5);
		}
	}

	// The few dots of it with the tone over them, lighter in the middle than at the edges: all of it worked out here once, on a picture
	// of 64 x 36. In layers over each other on the screen each of them would have to be painted as large as the screen.
	private static BitmapSource Toned(BitmapSource? behind, Color body, bool dark)
	{
		BitmapSource? b = behind == null ? null : new FormatConvertedBitmap(behind, PixelFormats.Bgr32, null, 0.0);
		int w = b?.PixelWidth ?? 64, h = b?.PixelHeight ?? 36;
		byte[] all = new byte[w * 4 * h];
		b?.CopyPixels(all, w * 4, 0);
		double seen = b == null ? 0.0 : dark ? 0.44 : 0.50, from = dark ? 0x30 : 0x40, to = dark ? 0xB4 : 0xA0, over = (255.0 - (dark ? 0x38 : 0x50)) / 255.0;
		for (int y = 0; y < h; y++)
		{
			for (int x = 0; x < w; x++)
			{
				double u = ((x + 0.5) / w - 0.5) / 0.72, v = ((y + 0.5) / h - 0.44) / 0.92, k = seen * over * (1.0 - (from + (to - from) * Math.Min(1.0, Math.Sqrt(u * u + v * v))) / 255.0);
				int i = (y * w + x) * 4;
				all[i] = (byte)Math.Round(body.B + (all[i] - body.B) * k);
				all[i + 1] = (byte)Math.Round(body.G + (all[i + 1] - body.G) * k);
				all[i + 2] = (byte)Math.Round(body.R + (all[i + 2] - body.R) * k);
			}
		}
		BitmapSource made = BitmapSource.Create(w, h, 96.0, 96.0, PixelFormats.Bgr32, null, all, w * 4);
		made.Freeze();
		return made;
	}

	// share: of the ring that is still full
	internal void Shows(string figures, string below, double share)
	{
		if (W <= 0.0)
		{
			(_shown, _below, _share) = (figures, below, share);
			return;
		}
		if (share != _share)
		{
			_share = share;
			Ring();
		}
		if (figures != _shown || below != _below)
		{
			(_shown, _below) = (figures, below);
			Figures();
		}
	}

	private void Ring()
	{
		using DrawingContext dc = _ring.RenderOpen();
		double t = Math.Clamp(_share, 0.0, 1.0);
		switch (_look.Kind)
		{
		case StyleKind.Windows81:
			{
				double x = Side, y = Math.Round(H * 0.865), w = W - 2.0 * Side;
				dc.DrawRectangle(_track, null, new Rect(x, y, w, 4.0));
				dc.DrawRectangle(_accent, null, new Rect(x, y, Math.Round(w * t), 4.0));
				break;
			}
		case StyleKind.Windows7:
			{
				double w = Math.Round(Math.Min(W * 0.62, H * 1.02) * 0.78), x = Math.Round((W - w) / 2.0), y = Math.Round(Middle.Y + Math.Min(W * 0.62, H * 1.02) * 0.47 * 0.27);
				Rect all = new Rect(x, y, w, 15.0);
				dc.DrawRoundedRectangle(PhotosGlass.Solid(Color.FromArgb(0x60, 0x06, 0x18, 0x2C)), ShowKey.Stroke(PhotosGlass.Solid(Color.FromArgb(0x90, 0x04, 0x12, 0x22)), 1.0), new Rect(x - 0.5, y - 0.5, w + 1.0, 16.0), 3.0, 3.0);
				if (t > 0.0)
				{
					LinearGradientBrush green = new LinearGradientBrush { StartPoint = new Point(0.0, 0.0), EndPoint = new Point(0.0, 1.0) };
					foreach ((Color c, double at) in new[] { (Color.FromRgb(0xCD, 0xF5, 0xC6), 0.0), (Color.FromRgb(0x6E, 0xDD, 0x5C), 0.48), (Color.FromRgb(0x1F, 0xB8, 0x22), 0.5), (Color.FromRgb(0x4B, 0xD8, 0x48), 1.0) })
					{
						green.GradientStops.Add(new GradientStop(c, at));
					}
					green.Freeze();
					dc.DrawRoundedRectangle(_look.Pal.HighContrast ? _accent : green, null, new Rect(all.X, all.Y, Math.Max(4.0, Math.Round(w * t)), all.Height), 2.0, 2.0);
				}
				break;
			}
		default:
			{
				double wide = _look.Mac ? Math.Max(4.0, Math.Round(Radius * 0.024)) : Math.Max(8.0, Math.Round(Radius * 0.055)), r = Radius - wide / 2.0;
				dc.DrawEllipse(null, new Pen(_track, wide), Middle, r, r);
				if (t >= 0.9999)
				{
					dc.DrawEllipse(null, new Pen(_accent, wide), Middle, r, r);
				}
				else if (t > 0.0)
				{
					// (it empties as a clock runs: what is left ends at the top)
					double turn = 2.0 * Math.PI * (1.0 - t) - Math.PI / 2.0;
					StreamGeometry g = new StreamGeometry();
					using (StreamGeometryContext c = g.Open())
					{
						c.BeginFigure(new Point(Middle.X + r * Math.Cos(turn), Middle.Y + r * Math.Sin(turn)), false, false);
						c.ArcTo(new Point(Middle.X, Middle.Y - r), new Size(r, r), 0.0, t > 0.5, SweepDirection.Clockwise, true, false);
					}
					g.Freeze();
					dc.DrawGeometry(null, ShowKey.Stroke(_accent, wide), g);
				}
				break;
			}
		}
	}

	private double Side => Math.Round(Math.Clamp(W * 0.065, 24.0, 140.0));

	private FormattedText Of(string s, Typeface face, double size, Brush ink) => new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);

	private void Figures()
	{
		using DrawingContext dc = _figures.RenderOpen();
		double room = _look.Kind switch { StyleKind.Windows81 => W - 2.0 * Side, StyleKind.Windows7 => Math.Min(W * 0.62, H * 1.02) * 0.80, _ => Radius * 1.44 };
		double size = _look.Kind switch { StyleKind.Windows81 => H * 0.42, StyleKind.Windows7 => H * 0.24, _ => Radius * 0.66 };
		// Every number has the same room, so nothing moves from one second to the next.
		double One(double at) => "0123456789".Max(c => Of(c.ToString(), _large, at, _ink).WidthIncludingTrailingWhitespace);
		double cell = One(100.0) / 100.0, thin = cell * (_look.Kind == StyleKind.Windows11 ? 0.50 : 0.46), plus = _shown.StartsWith('+') ? Of("+", _large, 100.0, _ink).WidthIncludingTrailingWhitespace / 100.0 : 0.0;
		double wide = _shown.Sum(c => c == ':' ? thin : c == '+' ? plus : cell);
		size = Math.Floor(Math.Min(size, room / wide));
		Brush ink = _shown.StartsWith('+') ? _ink2 : _ink;
		FormattedText zero = Of("0", _large, size, ink);
		double high = zero.Height, x, y;
		if (_look.Kind == StyleKind.Windows81)
		{
			x = Side - size * 0.06;
			y = H * 0.84 - high * 0.90;
		}
		else
		{
			x = (W - wide * size) / 2.0;
			y = Middle.Y - high * (_look.Kind == StyleKind.Windows7 ? 0.60 : 0.545);
		}
		foreach (char c in _shown)
		{
			double w = (c == ':' ? thin : c == '+' ? plus : cell) * size;
			FormattedText f = Of(c.ToString(), _large, size, ink);
			// (the two dots stand in the middle of the numbers, and not on the line)
			dc.DrawText(f, new Point(x + (w - f.WidthIncludingTrailingWhitespace) / 2.0, y - (c == ':' ? size * 0.055 : 0.0)));
			x += w;
		}
		if (_below.Length > 0)
		{
			double s = _look.Kind switch { StyleKind.Windows81 => Math.Clamp(H * 0.036, 16.0, 42.0), StyleKind.Windows7 => Math.Clamp(H * 0.020, 13.0, 22.0), _ => Math.Clamp(Radius * 0.082, 13.0, 28.0) };
			FormattedText f = Of(_below, _small, s, _ink2);
			if (_look.Kind == StyleKind.Windows81)
			{
				dc.DrawText(f, new Point(Side, Math.Round(H * 0.895)));
			}
			else if (_look.Kind == StyleKind.Windows7)
			{
				dc.DrawText(f, new Point(Math.Round((W - f.Width) / 2.0), Math.Round(Middle.Y + Math.Min(W * 0.62, H * 1.02) * 0.47 * 0.345)));
			}
			else
			{
				dc.DrawText(f, new Point(Math.Round((W - f.Width) / 2.0), Math.Round(Middle.Y + Radius * 0.40)));
			}
		}
	}

	internal string QaShown => _shown;

	internal string QaBelow => _below;
}

// The break: a countdown that fills the screen, for people who wait for the rest of a talk. Who begins to work in another window on
// the same screen puts it away, and it goes on by the clock: its key brings it back. Only Esc ends it.
internal sealed class ShowBreak : Window
{
	private static ShowBreak? _now;

	private static ShowCount? _count;

	private static DispatcherTimer? _end;      // once, when it ends while nobody sees it

	// "4:12" while one runs, also while it is not seen.
	internal static string? LeftWords => _count is { } c ? c.Over ? "over" : ShowCount.Words(c.Shown) : null;

	internal static bool Runs => _count != null;

	internal static bool Sound => AppsKept.Get("show.sound") == "1";

	internal static int Minutes => int.TryParse(AppsKept.Get("show.minutes"), out int m) ? Math.Clamp(m, 1, ShowCount.Most) : 10;

	// Its key: away and back again.
	internal static void Toggle()
	{
		if (_now is { } there)
		{
			there.Away();
			return;
		}
		Opens(null);
	}

	internal static bool Is(nint window) => _now is { _gone: false } b && b._h == window;

	// Whether it lies on the screen of this window, which is then not to be seen.
	internal static bool Covers(nint window) => _now is { _gone: false } b && ShowScreen.Same(b._h, window);

	// Something else is wanted there. Its time goes on.
	internal static void GivesWay() => _now?.Away();

	internal static void End()
	{
		_end?.Stop();
		_end = null;
		_count = null;
		_now?.Close();
	}

	// over: one that ended while nobody saw it, for whoever wants to see for how long it has been over. Otherwise the one that was put
	// away goes on, or a new one begins.
	private static void Opens(ShowCount? over)
	{
		_end?.Stop();
		_end = null;
		bool goesOn = _count is { Over: false };
		_count = goesOn ? _count! : over ?? new ShowCount(Minutes, QaNow);
		ShowScreen on = ShowScreen.OfMouse();
		FilesLook look = new FilesLook(ShellStyle.Now, ShellStyle.Now != StyleKind.Windows81);
		Task<BitmapSource?>? behind = look.Kind is StyleKind.Mac or StyleKind.Windows11 && !look.Pal.HighContrast ? Task.Run(() => (ShowScreen.Fake ? ShowScreen.QaPicture?.Invoke() : ShowShot.Take(on.Px, on.Scale)) is { } s ? ShowShot.Calm(s.Soft) : null) : null;
		ShowBreak w = new ShowBreak(look, _count, on, ShowScreen.Fake);
		_now = w;
		try
		{
			w.Comes(behind);
		}
		catch
		{
			// (never a window over everything that is not whole. One that ran already goes on without it.)
			if (goesOn)
			{
				w.Away();
			}
			else
			{
				End();
			}
			throw;
		}
	}

	private void Comes(Task<BitmapSource?>? behind)
	{
		_face.Behind = behind?.GetAwaiter().GetResult();
		_before = ShowScreen.Front();
		bool away = ShowScreen.BarsAway(_on.Px);   // (see ShowWindow: then they stay away for what lies over it)
		nint h = new WindowInteropHelper(this).EnsureHandle();
		ShowScreen.Lay(h, _on.Px, _quiet);
		if (away)
		{
			Fills();
		}
		Opacity = 1.0;
		Show();
		ShowScreen.Lay(h, _on.Px, _quiet);
		ShowLive.End(atOnce: true);   // (enlarged, only a piece of it would be seen)
		if (_quiet)
		{
			return;
		}
		if (!Activate() || GetForegroundWindow() != h)
		{
			uint thread = GetWindowThreadProcessId(_before, out _);
			ForegroundBroker.Run(thread, _before, delegate { SetForegroundWindow(h); }, ForegroundBroker.TimeoutMs, () => ReferenceEquals(_now, this));
		}
		StayOn.Ask(typeof(ShowBreak), true);
	}

	private void Fills()
	{
		_full ??= new PhotosFull(this);
		_full.Known();
	}

	// ----- the window

	private readonly ShowFace _face;

	private readonly ShowGlass _g;

	private readonly ShowCount _counts;

	private readonly ShowBar _bar;

	private readonly ShowNote _note;

	private readonly ShowKey _hold, _sound;

	private ShowScreen _on;

	private readonly bool _quiet;

	private readonly DispatcherTimer _tick = new DispatcherTimer(DispatcherPriority.Normal), _still = new DispatcherTimer(DispatcherPriority.Background);

	private PhotosFull? _full;

	private nint _h, _before;

	private bool _gone, _rang, _ends;

	private ShowBreak(FilesLook look, ShowCount count, ShowScreen on, bool quiet)
	{
		(Rectangle px, double scale, _) = on;
		(_counts, _on, _quiet, _rang) = (count, on, quiet, count.Over);   // (one that is over has rung already)
		_face = new ShowFace(look);
		_g = new ShowGlass(look, look.Dark || look.Kind is StyleKind.Windows81 or StyleKind.Windows7);
		(_g.Flat, _g.Whole) = (Brushes.Transparent, new Size(px.Width / scale, px.Height / scale));
		(WindowStyle, ResizeMode, ShowInTaskbar, Background) = (WindowStyle.None, ResizeMode.NoResize, false, look.Dark || look.Kind is StyleKind.Windows81 or StyleKind.Windows7 ? Brushes.Black : Brushes.White);
		(UseLayoutRounding, SnapsToDevicePixels, WindowStartupLocation, Title) = (true, true, WindowStartupLocation.Manual, "Break");
		(Left, Top, Width, Height) = (px.Left / scale, px.Top / scale, px.Width / scale, px.Height / scale);
		(Topmost, ShowActivated) = (!quiet, !quiet);
		Focusable = true;
		FocusVisualStyle = null;
		InputMethod.SetIsInputMethodEnabled(this, false);   // (nothing is written here: S, Space and the numbers are keys)
		_note = new ShowNote(_g);
		_bar = new ShowBar(_g) { Margin = new Thickness(0.0, 0.0, 0.0, look.Kind == StyleKind.Windows81 ? 0.0 : 24.0 - ShowBar.Room), Cursor = Cursors.Arrow };
		ShowKey Add(int sign, string name, Action act)
		{
			ShowKey k = new ShowKey(_g, 0, sign, name, act);
			_bar.Children.Add(k);
			return k;
		}
		Add(0xE738, "A minute less\nWheel, Down", () => By(-1));
		Add(0xE710, "A minute more\nWheel, Up, or type the minutes", () => By(1));
		_hold = Add(0xE769, "Hold\nSpace", Hold);
		_sound = Add(0xE7ED, "Sound at the end: off\nS", Rings);
		Add(0xE70D, "Put away, it goes on\nIts key brings it back", Away);
		Add(0xE711, "End the break\nEsc", Ends);
		_bar.SizeChanged += delegate { _bar.InvalidateVisual(); };
		Grid all = new Grid();
		all.Children.Add(_face);
		all.Children.Add(_bar);
		all.Children.Add(_note);
		Content = all;
		Sounds();
		_tick.Tick += delegate { Tick(); };
		_still.Tick += delegate
		{
			_still.Stop();
			BarSeen(false);
		};
		SourceInitialized += delegate
		{
			_h = new WindowInteropHelper(this).Handle;
			int off = 1;
			_ = DwmSetWindowAttribute(_h, 3, ref off, 4);
			Look.RoundWindow(_h, round: false);
			if (HwndSource.FromHwnd(_h)?.CompositionTarget is { } target)
			{
				RenderDevice.Small(target);   // (one small part of it changes once in a second: no work for the graphics card)
			}
		};
		Loaded += delegate { Tick(); };
		PreviewKeyDown += delegate(object _, KeyEventArgs e)
		{
			Key key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
			e.Handled = (Keyboard.Modifiers & (ModifierKeys.Alt | ModifierKeys.Control)) == 0 && Press(key, e.IsRepeat);
		};
		MouseWheel += delegate(object _, MouseWheelEventArgs e)
		{
			int notches = _notches.Take(e.Delta);
			if (notches != 0)
			{
				By(notches);
			}
		};
		MouseMove += (_, e) => Moves(e.GetPosition(this));
		MouseRightButtonUp += delegate { Ends(); };
		Deactivated += delegate { Elsewhere(); };
		BarSeen(true);
		_still.Interval = TimeSpan.FromSeconds(4.0);
		_still.Start();
	}

	internal static ShowBreak ForTest(StyleKind kind, ShowCount count, ImageSource? behind, double w, double h)
	{
		ShowBreak b = new ShowBreak(new FilesLook(kind, kind != StyleKind.Windows81), count, new ShowScreen(new Rectangle(-6000, -6000, (int)w, (int)h), 1.0, ""), quiet: true);
		b._face.Behind = behind;
		return b;
	}

	// The next number, and then asleep until the one after it.
	private void Tick()
	{
		_tick.Stop();
		if (_gone)
		{
			return;
		}
		int s = _counts.Shown;
		bool over = _counts.Over;
		string below = _counts.Held ? "Held" : over ? "The break is over" : "Back at " + DateTime.Now.AddSeconds(_counts.Left).ToString("t", CultureInfo.CurrentCulture);
		_face.Shows(ShowCount.Words(s), below, over ? 0.0 : Math.Min(1.0, _counts.Left / _counts.Whole));
		AutomationProperties.SetName(this, "Break, " + ShowCount.Words(s) + (over ? ", over" : " left"));
		if (over && !_rang)
		{
			_rang = true;
			Ring(_quiet);
		}
		else if (!over)
		{
			_rang = false;
		}
		if (!_counts.Held && (!over || s > -5999))
		{
			_tick.Interval = TimeSpan.FromMilliseconds(_counts.NextMs + 4);
			_tick.Start();
		}
	}

	private ShowNotches _notches;

	internal static Action? QaRing;

	internal static Func<long>? QaNow;

	private static void Ring(bool quiet)
	{
		if (Sound)
		{
			if (QaRing != null)
			{
				QaRing();
			}
			else if (!quiet)
			{
				ModeCard.Ring();
			}
		}
	}

	internal void By(int minutes)
	{
		_counts.By(minutes);
		Keeps();
		Tick();
	}

	// The next break begins with as much as this one began with. (A minute more near its end is for this one only.)
	private void Keeps()
	{
		if (!_counts.Over && Math.Abs(_counts.Whole - _counts.Left) < 1.5)
		{
			AppsKept.Set("show.minutes", ((int)Math.Round(_counts.Whole / 60.0)).ToString(CultureInfo.InvariantCulture));
		}
	}

	internal void Hold()
	{
		_counts.Hold();
		_hold.Shows(_counts.Held ? 0xE768 : 0xE769);
		_hold.Named(_counts.Held ? "Go on\nSpace" : "Hold\nSpace");
		Tick();
	}

	private void Rings()
	{
		AppsKept.Set("show.sound", Sound ? null : "1");
		Sounds();
		Says(Sound ? "It rings at the end" : "No sound at the end");
	}

	private void Sounds()
	{
		_sound.Shows(Sound ? 0xEA8F : 0xE7ED);
		_sound.Named(Sound ? "Sound at the end: on\nS" : "Sound at the end: off\nS");
	}

	internal bool Press(Key key, bool again = false)
	{
		int digit = key is >= Key.D0 and <= Key.D9 ? key - Key.D0 : key is >= Key.NumPad0 and <= Key.NumPad9 ? key - Key.NumPad0 : -1;
		if (digit >= 0)
		{
			_counts.Digit(digit);
			Keeps();
			Tick();
			return true;
		}
		switch (key)
		{
		case Key.Up or Key.OemPlus or Key.Add:
			By(1);
			return true;
		case Key.Down or Key.OemMinus or Key.Subtract:
			By(-1);
			return true;
		case Key.Space when !again:
			Hold();
			return true;
		case Key.S when !again:
			Rings();
			return true;
		case Key.Escape:
			Ends();
			return true;
		}
		return false;
	}

	// ----- the bar comes with the mouse and goes when it rests

	private readonly Spring _seen = new Spring(0.0, 0.26, 1.0, 0.004), _said = new Spring(0.0, 0.2, 1.0, 0.004);

	private Point _mouse = new Point(double.NaN, double.NaN);

	private void Moves(Point p)
	{
		if (double.IsNaN(_mouse.X))
		{
			_mouse = p;
			return;   // (the first word about it comes without a movement)
		}
		if ((p - _mouse).Length < 3.0)
		{
			return;
		}
		_mouse = p;
		BarSeen(true);
		_still.Stop();
		_still.Interval = TimeSpan.FromSeconds(2.5);
		if (!_bar.IsMouseOver)
		{
			_still.Start();
		}
	}

	private void BarSeen(bool on)
	{
		_bar.IsHitTestVisible = on;
		Cursor = on ? Cursors.Arrow : Cursors.None;
		if (_seen.Target == (on ? 1.0 : 0.0))
		{
			return;
		}
		_seen.Target = on ? 1.0 : 0.0;
		Fades();
	}

	private DispatcherTimer? _quietly;

	private void Says(string what)
	{
		_note.Shows(what);
		_said.Target = 1.0;
		if (_quietly == null)
		{
			_quietly = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1700.0) };
			_quietly.Tick += delegate
			{
				_quietly!.Stop();
				_said.Target = 0.0;
				Fades();
			};
		}
		_quietly.Stop();
		_quietly.Start();
		Fades();
	}

	private void Fades()
	{
		if (!Motion.Enabled)
		{
			_seen.Jump(_seen.Target);
			_said.Jump(_said.Target);
			Faded();
			return;
		}
		Frames.Run(Fading);
	}

	private bool Fading(double dt)
	{
		bool a = _seen.Step(dt), b = _said.Step(dt);
		Faded();
		return (a | b) && !_gone;
	}

	private void Faded()
	{
		(_bar.Opacity, _note.Opacity) = (Math.Clamp(_seen.Value, 0.0, 1.0), Math.Clamp(_said.Value, 0.0, 1.0));
	}

	// ----- how it goes

	private DispatcherTimer? _other;

	private void Elsewhere()
	{
		if (_quiet && !ShowScreen.Fake || _gone)
		{
			return;
		}
		if (_other == null)
		{
			_other = new DispatcherTimer(DispatcherPriority.Background);
			_other.Tick += delegate
			{
				_other!.Interval = TimeSpan.FromMilliseconds(500.0);
				if (_gone || IsActive)
				{
					_other.Stop();
					return;
				}
				nint front = ShowScreen.Front();
				if (front != 0 && front != _h && ShowScreen.Same(front, _h))
				{
					_before = 0;
					Away();
				}
			};
		}
		_other.Interval = TimeSpan.FromMilliseconds(70.0);
		_other.Start();
	}

	internal static void ScreensChanged()
	{
		if (_now is { _gone: false } there && there.Fits())
		{
			there.Fills();   // (the bars are made again in a moment, and not over it)
		}
	}

	// As long as its screen is there it fills it, whatever size that has now. Without one it is put away, and not laid over what
	// somebody works on at the screen that is left.
	private bool Fits()
	{
		if (ShowScreen.Named(_on.Name) is not { } now)
		{
			Away();
			return false;
		}
		_on = now;
		_g.Whole = new Size(now.Px.Width / now.Scale, now.Px.Height / now.Scale);
		for (int i = 0; i < 2 && !ShowScreen.Lies(_h, now.Px); i++)   // (twice: on the way to another scaling Windows gives it a size of its own)
		{
			ShowScreen.Back(_h, now.Px);
		}
		return true;
	}

	protected override void OnDpiChanged(DpiScale was, DpiScale now)
	{
		base.OnDpiChanged(was, now);
		if (!_gone && IsVisible && _on.Name.Length > 0)
		{
			Dispatcher.BeginInvoke((Action)delegate { _ = !_gone && Fits(); });   // (after WPF has given it the size it thinks right)
		}
	}

	// Out of sight; the clock goes on, and one single alarm is set for its end. One that is over already has nothing to come back for.
	internal void Away()
	{
		if (_gone)
		{
			return;
		}
		if (_counts.Over)
		{
			_ends = true;
		}
		else if (!_counts.Held && (!_quiet || ShowScreen.Fake))
		{
			Alarm(_counts);
		}
		Close();
	}

	private static void Alarm(ShowCount count)
	{
		DispatcherTimer end = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(count.Left + 0.02) };
		end.Tick += delegate
		{
			end.Stop();
			(_end, _count) = (null, null);   // (told once, and the menu and the card say no more about it)
			Ring(quiet: false);
			ShowWord.Say("The break is over", delegate
			{
				if (_now == null)
				{
					Opens(count);
				}
			});
		};
		_end = end;
		end.Start();
	}

	internal void Ends()
	{
		_ends = true;
		Close();
	}

	protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
	{
		base.OnClosing(e);
		if (!_gone)
		{
			_gone = true;
			if (!_quiet && _before != 0 && GetForegroundWindow() == _h)
			{
				SetForegroundWindow(_before);
			}
		}
	}

	protected override void OnClosed(EventArgs e)
	{
		base.OnClosed(e);
		_tick.Stop();
		_still.Stop();
		_other?.Stop();
		_quietly?.Stop();
		_full?.Forget();
		if (!_quiet)
		{
			StayOn.Ask(typeof(ShowBreak), false);
		}
		if (_ends && ReferenceEquals(_count, _counts))
		{
			_count = null;
		}
		if (ReferenceEquals(_now, this))
		{
			_now = null;
		}
		_face.Behind = null;
		Content = null;
		ShowWindow.Uncovered();
	}

	// ----- for the tests

	internal static ShowBreak? QaThere => _now;

	internal nint QaHandle => _h;

	internal void QaElsewhere() => Elsewhere();

	internal ShowFace QaFace => _face;

	internal ShowBar QaBar => _bar;

	internal bool QaGone => _gone;

	internal bool QaTicks => _tick.IsEnabled;

	internal double QaBarSeen => _seen.Target;

	internal void QaTick() => Tick();

	internal void QaMoves(Point p) => Moves(p);

	internal void QaArrive(bool bar)
	{
		_seen.Jump(_seen.Target = bar ? 1.0 : 0.0);
		_said.Jump(_said.Target);
		Faded();
	}

	[DllImport("user32.dll")] private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);

	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);

	[DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int what, ref int value, int size);
}

// One quiet word at the top of the screen, for whoever works meanwhile. It takes nothing away: not the keyboard, and not the mouse
// but for a click on it.
internal sealed class ShowWord : Window
{
	private readonly DispatcherTimer _goes = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(8.0) };

	private ShowWord(string text, Action? act, StyleKind kind)
	{
		ShowGlass g = new ShowGlass(new FilesLook(kind, glass: true)) { Flat = PhotosGlass.Solid(ShellTheme.IsDark ? Color.FromRgb(0x26, 0x24, 0x22) : Color.FromRgb(0xF6, 0xF4, 0xF2)) };
		ShowNote note = new ShowNote(g) { Opacity = 1.0, Margin = default };
		note.Shows(text);
		(WindowStyle, ResizeMode, AllowsTransparency, Background, ShowInTaskbar, ShowActivated, Topmost) = (WindowStyle.None, ResizeMode.NoResize, true, Brushes.Transparent, false, false, true);
		(SizeToContent, UseLayoutRounding, Title, WindowStartupLocation) = (SizeToContent.WidthAndHeight, true, text, WindowStartupLocation.Manual);
		Content = new Border { Background = Brushes.Transparent, Child = note };
		_goes.Tick += delegate { Close(); };
		MouseLeftButtonUp += delegate
		{
			Close();
			act?.Invoke();
		};
		Closed += delegate { _goes.Stop(); };
	}

	internal static Action<string, Action?>? QaSay;

	internal static void Say(string text, Action? act)
	{
		if (QaSay != null)
		{
			QaSay(text, act);
			return;
		}
		Rectangle at = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
		double scale = MonitorDpi.ScaleFor(at);
		ShowWord w = new ShowWord(text, act, ShellStyle.Now) { Left = at.Left / scale, Top = at.Top / scale };
		w.SourceInitialized += delegate
		{
			nint h = new WindowInteropHelper(w).Handle;
			SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000);   // WS_EX_NOACTIVATE
		};
		w.Loaded += delegate
		{
			nint h = new WindowInteropHelper(w).Handle;
			double wide = w.ActualWidth * scale;
			SetWindowPos(h, -1, (int)(at.Left + (at.Width - wide) / 2.0), (int)(at.Top + 10.0 * scale), 0, 0, 0x11);
		};
		w.Show();
		w._goes.Start();
	}

	[DllImport("user32.dll")] private static extern int GetWindowLong(nint window, int what);

	[DllImport("user32.dll")] private static extern int SetWindowLong(nint window, int what, int value);

	[DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint how);
}
