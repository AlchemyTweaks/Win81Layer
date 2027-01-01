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
		Opens(activate: true);
	}

	internal static void End()
	{
		_end?.Stop();
		_end = null;
		_count = null;
		_now?.Close();
	}

	private static void Opens(bool activate)
	{
		_end?.Stop();
		_end = null;
		_count ??= new ShowCount(Minutes);
		Rectangle at = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).Bounds;
		double scale = MonitorDpi.ScaleFor(at);
		FilesLook look = new FilesLook(ShellStyle.Now, ShellStyle.Now != StyleKind.Windows81);
		Task<BitmapSource?>? behind = look.Kind is StyleKind.Mac or StyleKind.Windows11 && !look.Pal.HighContrast ? Task.Run(() => ShowShot.Take(at, scale) is { } s ? ShowShot.Calm(s.Soft) : null) : null;
		ShowBreak w = new ShowBreak(look, _count, at, scale, quiet: false);
		_now = w;
		try
		{
			w.Comes(at, behind, activate);
		}
		catch
		{
			End();   // (never a window over everything that is not whole)
			throw;
		}
	}

	private void Comes(Rectangle at, Task<BitmapSource?>? behind, bool activate)
	{
		ShowBreak w = this;
		w._face.Behind = behind?.GetAwaiter().GetResult();
		w._before = GetForegroundWindow();
		nint h = new WindowInteropHelper(w).EnsureHandle();
		SetWindowPos(h, -1, at.X, at.Y, at.Width, at.Height, 0x10);
		w.Opacity = 1.0;
		w.Show();
		SetWindowPos(h, -1, at.X, at.Y, at.Width, at.Height, 0x10);
		if (activate && (!w.Activate() || GetForegroundWindow() != h))
		{
			uint thread = GetWindowThreadProcessId(w._before, out _);
			ForegroundBroker.Run(thread, w._before, delegate { SetForegroundWindow(h); }, ForegroundBroker.TimeoutMs, () => ReferenceEquals(_now, w));
		}
		w._full = new PhotosFull(w);
		if (w._before != 0 && GetWindowRect(w._before, out Box b) && Rectangle.FromLTRB(b.Left, b.Top, b.Right, b.Bottom).Contains(at) && GetShellWindow() != w._before)
		{
			w._full.Begin(null);   // (see ShowWindow: the bars stay away as they did for what lies below)
		}
		StayOn.Ask(typeof(ShowBreak), true);
	}

	// ----- the window

	private readonly ShowFace _face;

	private readonly ShowGlass _g;

	private readonly ShowCount _counts;

	private readonly ShowBar _bar;

	private readonly ShowNote _note;

	private readonly ShowKey _hold, _sound;

	private readonly Rectangle _px;

	private readonly bool _quiet;

	private readonly DispatcherTimer _tick = new DispatcherTimer(DispatcherPriority.Normal), _still = new DispatcherTimer(DispatcherPriority.Background);

	private PhotosFull? _full;

	private nint _h, _before;

	private bool _gone, _rang, _ends;

	private ShowBreak(FilesLook look, ShowCount count, Rectangle px, double scale, bool quiet)
	{
		(_counts, _px, _quiet) = (count, px, quiet);
		_face = new ShowFace(look);
		_g = new ShowGlass(look, look.Dark || look.Kind is StyleKind.Windows81 or StyleKind.Windows7);
		(_g.Flat, _g.Whole) = (Brushes.Transparent, new Size(px.Width / scale, px.Height / scale));
		(WindowStyle, ResizeMode, ShowInTaskbar, Background) = (WindowStyle.None, ResizeMode.NoResize, false, look.Dark || look.Kind is StyleKind.Windows81 or StyleKind.Windows7 ? Brushes.Black : Brushes.White);
		(UseLayoutRounding, SnapsToDevicePixels, WindowStartupLocation, Title) = (true, true, WindowStartupLocation.Manual, "Break");
		(Left, Top, Width, Height) = (px.Left / scale, px.Top / scale, px.Width / scale, px.Height / scale);
		(Topmost, ShowActivated) = (!quiet, !quiet);
		Focusable = true;
		FocusVisualStyle = null;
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
			Key key = e.Key == Key.System ? e.SystemKey : e.Key;
			e.Handled = (Keyboard.Modifiers & (ModifierKeys.Alt | ModifierKeys.Control)) == 0 && Press(key, e.IsRepeat);
		};
		MouseWheel += (_, e) => By(Math.Sign(e.Delta));
		MouseMove += (_, e) => Moves(e.GetPosition(this));
		MouseRightButtonUp += delegate { Ends(); };
		Deactivated += delegate { Elsewhere(); };
		BarSeen(true);
		_still.Interval = TimeSpan.FromSeconds(4.0);
		_still.Start();
	}

	internal static ShowBreak ForTest(StyleKind kind, ShowCount count, ImageSource? behind, double w, double h)
	{
		ShowBreak b = new ShowBreak(new FilesLook(kind, kind != StyleKind.Windows81), count, new Rectangle(-6000, -6000, (int)w, (int)h), 1.0, quiet: true);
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

	internal static Action? QaRing;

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
		if (_quiet || _gone)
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
				nint front = GetForegroundWindow();
				if (front != 0 && front != _h && System.Windows.Forms.Screen.FromHandle(front).Bounds == _px)
				{
					_before = 0;
					Away();
				}
			};
		}
		_other.Interval = TimeSpan.FromMilliseconds(70.0);
		_other.Start();
	}

	// Out of sight; the clock goes on, and one single alarm is set for its end.
	internal void Away()
	{
		if (_gone)
		{
			return;
		}
		if (!_counts.Held && !_counts.Over && !_quiet)
		{
			DispatcherTimer end = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(_counts.Left + 0.02) };
			end.Tick += delegate
			{
				end.Stop();
				Ring(quiet: false);
				ShowWord.Say("The break is over", delegate { Opens(activate: true); });
			};
			_end = end;
			end.Start();
		}
		Close();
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
	}

	// ----- for the tests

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

	[StructLayout(LayoutKind.Sequential)]
	private struct Box { public int Left, Top, Right, Bottom; }

	[DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint how);

	[DllImport("user32.dll")] private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")] private static extern nint GetShellWindow();

	[DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);

	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);

	[DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Box at);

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

	internal static void Say(string text, Action? act)
	{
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
