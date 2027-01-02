#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Rectangle = System.Drawing.Rectangle;

namespace Win81Layer;

// Frosted glass without a compositor effect. When a panel or a menu opens, the piece of the screen under it is copied once,
// made small, blurred, tinted with the panel's own colour and used as its body: two to four milliseconds, and then a still
// picture like any other. Nothing runs while the panel is open and nothing is kept when it closes. The bar never moves, so
// its glass is made from the wallpaper file, off the UI thread, and only again when the picture changes.
// Every pixel of the result stays dark enough (or light enough, on a light panel) for the soft text to be read over it, so
// a white window behind the menu cannot wash the menu out.
internal static partial class GlassBack
{
	internal const string SolidId = "Solid";

	internal const string GlassId = "Glass";

	internal const string ClearId = "Clear";

	private static string? _kind;

	internal static string Kind => SystemParameters.HighContrast || (SettingsStore.ReadOnlyDiagnostics && QaScreen == null && !QaLive) || Plain(SettingsStore.FastSnapshot) ? SolidId : _kind ??= KindOf(SettingsStore.FastSnapshot.PanelGlass);

	internal static bool On => Kind != SolidId;

	internal static string KindOf(string? setting) => !Look.Premium ? SolidId : setting is SolidId or ClearId ? setting : GlassId;

	internal static void Reload() => _kind = null;

	// Diagnostics: what lies on the pretended screen (they never look at the real one).
	internal static Func<Rectangle, BitmapSource?>? QaScreen;

	internal static double LastMs { get; private set; }

	// The part of it that is not the copy of the screen.
	internal static double LastWorkMs { get; private set; }

	private static long _restUntil;

	private static long _slowMs;

	// How a material treats what is behind it. Step: how much smaller the copy is; Radius: of each of the three blur passes,
	// in small pixels; Tint: the share of the panel's own colour; Read: the contrast the soft text keeps at the very least; Frost: the
	// light the pane itself holds. A Mac's glass takes less colour of its own and more light: over a black desktop a pane that only
	// tints is black too, and nobody sees that it is glass.
	private readonly record struct Material(int Step, int Radius, double Tint, double Colour, double Read, bool Shine = true, double Frost = 0.0, double Hold = 1.0);

	private static Material Of(string kind) => Of(kind, ShellStyle.Mac && !DarkRest.Visuals);

	private static Material Of(string kind, bool mac) => mac
		? kind == ClearId ? new Material(4, 3, 0.08, 1.45, 3.7, Frost: 0.09) : new Material(8, 3, 0.16, 1.8, 4.5, Frost: 0.125)
		: kind == ClearId ? new Material(4, 3, 0.22, 1.35, 3.7) : new Material(8, 3, 0.36, 1.7, 4.5);

	// The body for a panel at this place of the screen (device pixels); null keeps the plain body.
	// pieces: several cards are cut out of it (notifications). Then it has no light of its own from above, and is held back a little
	// more, so that each card can have its own and is still read well.
	internal static ImageSource? Behind(Rectangle at, Brush? body, bool pieces = false)
	{
		string kind = Kind;
		if (kind == SolidId || at.Width < 8 || at.Height < 8 || Tone(body) is not Color tint || Environment.TickCount64 < _restUntil)
		{
			return null;
		}
		long start = Stopwatch.GetTimestamp();
		try
		{
			Material m = pieces ? Of(kind) with { Shine = false, Hold = 0.80 } : Of(kind);
			Small? copy = QaScreen != null ? FromPicture(QaScreen(at), m.Step) : Grab(at, m.Step);
			if (copy == null)
			{
				return null;
			}
			long copied = Stopwatch.GetTimestamp();
			Blur(copy, m.Radius);
			Dress(copy, tint, m);
			BitmapSource made = Picture(copy);
			LastWorkMs = Stopwatch.GetElapsedTime(copied).TotalMilliseconds;
			return made;
		}
		catch (Exception ex)
		{
			Logger.Log("Glass: " + ex.Message);
			_restUntil = Environment.TickCount64 + 60000;
			return null;
		}
		finally
		{
			Timed(Stopwatch.GetElapsedTime(start).TotalMilliseconds, at);
		}
	}

	private static void Timed(double ms, Rectangle at)
	{
		LastMs = ms;
		long now = Environment.TickCount64;
		if (LastMs > 30.0 && !SettingsStore.ReadOnlyDiagnostics && now - _slowMs > 15000)
		{
			_slowMs = now;   // one slow copy is only the first after a pause
		}
		else if (LastMs > 30.0 && !SettingsStore.ReadOnlyDiagnostics)
		{
			// the graphics card is busy with something heavier: plain bodies for a while, so opening stays instant
			_restUntil = now + 20000;
			Logger.Log($"Glass: {LastMs:0} ms for {at.Width}x{at.Height}, plain panels for 20 s");
		}
	}

	// The colour a body stands for (the middle of a gradient), without its transparency.
	internal static Color? Tone(Brush? body)
	{
		switch (body)
		{
			case SolidColorBrush s when s.Color.A > 0x20:
				return Color.FromRgb(s.Color.R, s.Color.G, s.Color.B);
			case GradientBrush { GradientStops.Count: > 0 } g:
				double r = 0.0, gr = 0.0, b = 0.0;
				foreach (GradientStop stop in g.GradientStops)
				{
					r += stop.Color.R;
					gr += stop.Color.G;
					b += stop.Color.B;
				}
				int n = g.GradientStops.Count;
				return Color.FromRgb((byte)(r / n), (byte)(gr / n), (byte)(b / n));
			default:
				return null;
		}
	}

	// ----- pixels

	// A small picture, three numbers a pixel (red, green, blue, 0 to 255).
	internal sealed class Small
	{
		internal readonly int W;

		internal readonly int H;

		internal readonly float[] C;

		internal Small(int w, int h)
		{
			W = w;
			H = h;
			C = new float[w * h * 3];
		}
	}

	private static unsafe Small? Grab(Rectangle at, int step)
	{
		nint screen = GetDC(0);
		if (screen == 0)
		{
			return null;
		}
		nint mem = 0, dib = 0, old = 0;
		try
		{
			mem = CreateCompatibleDC(screen);
			BITMAPINFOHEADER head = new BITMAPINFOHEADER { Size = 40, Width = at.Width, Height = -at.Height, Planes = 1, BitCount = 32 };
			dib = CreateDIBSection(screen, ref head, 0, out nint bits, 0, 0);
			if (mem == 0 || dib == 0)
			{
				return null;
			}
			old = SelectObject(mem, dib);
			if (!BitBlt(mem, 0, 0, at.Width, at.Height, screen, at.X, at.Y, 0x00CC0020))
			{
				return null;
			}
			GdiFlush();
			return Shrink((byte*)bits, at.Width, at.Height, at.Width * 4, step);
		}
		finally
		{
			if (old != 0) SelectObject(mem, old);
			if (dib != 0) DeleteObject(dib);
			if (mem != 0) DeleteDC(mem);
			ReleaseDC(0, screen);
		}
	}

	private static unsafe Small? FromPicture(BitmapSource? picture, int step)
	{
		if (picture == null)
		{
			return null;
		}
		BitmapSource p = picture.Format == PixelFormats.Bgr32 ? picture : new FormatConvertedBitmap(picture, PixelFormats.Bgr32, null, 0.0);
		int stride = p.PixelWidth * 4;
		byte[] bytes = new byte[stride * p.PixelHeight];
		p.CopyPixels(bytes, stride, 0);
		fixed (byte* at = bytes)
		{
			return Shrink(at, p.PixelWidth, p.PixelHeight, stride, step);
		}
	}

	[MethodImpl(MethodImplOptions.AggressiveOptimization)]
	private static unsafe Small Shrink(byte* bits, int width, int height, int stride, int step)
	{
		int w = Math.Max(2, width / step), h = Math.Max(2, height / step);
		Small s = new Small(w, h);
		// every second row and pixel is plenty under a blur this wide
		for (int y = 0; y < h; y++)
		{
			int y0 = y * height / h, y1 = Math.Max(y0 + 1, (y + 1) * height / h);
			for (int x = 0; x < w; x++)
			{
				int x0 = x * width / w, x1 = Math.Max(x0 + 1, (x + 1) * width / w);
				int r = 0, g = 0, b = 0, n = 0;
				for (int yy = y0; yy < y1; yy += 2)
				{
					byte* p = bits + (long)yy * stride + x0 * 4;
					for (int xx = x0; xx < x1; xx += 2, p += 8)
					{
						b += p[0];
						g += p[1];
						r += p[2];
						n++;
					}
				}
				int i = (y * w + x) * 3;
				s.C[i] = (float)r / n;
				s.C[i + 1] = (float)g / n;
				s.C[i + 2] = (float)b / n;
			}
		}
		return s;
	}

	// Three running averages each way: as good as a Gaussian to the eye.
	internal static void Blur(Small s, int radius)
	{
		float[] line = new float[Math.Max(s.W, s.H)];
		for (int pass = 0; pass < 3; pass++)
		{
			for (int c = 0; c < 3; c++)
			{
				for (int y = 0; y < s.H; y++)
				{
					Run(s.C, y * s.W * 3 + c, 3, s.W, radius, line);
				}
				for (int x = 0; x < s.W; x++)
				{
					Run(s.C, x * 3 + c, s.W * 3, s.H, radius, line);
				}
			}
		}
	}

	[MethodImpl(MethodImplOptions.AggressiveOptimization)]
	private static void Run(float[] data, int start, int jump, int count, int radius, float[] line)
	{
		for (int i = 0; i < count; i++)
		{
			line[i] = data[start + i * jump];
		}
		float sum = 0f;
		for (int i = -radius; i <= radius; i++)
		{
			sum += line[Math.Clamp(i, 0, count - 1)];
		}
		float part = 1f / (2 * radius + 1);
		for (int i = 0; i < count; i++)
		{
			data[start + i * jump] = sum * part;
			sum += line[Math.Min(count - 1, i + radius + 1)] - line[Math.Max(0, i - radius)];
		}
	}

	// The panel's colour over the blurred picture, the picture's own colours a little stronger, and the light held within
	// what the text can be read on.
	[MethodImpl(MethodImplOptions.AggressiveOptimization)]
	private static void Dress(Small s, Color body, Material m)
	{
		bool dark = Light(body.R, body.G, body.B) < 0.3;
		double limit = dark ? Darkest(m.Read) * m.Hold : 1.0 - (1.0 - Lightest(m.Read)) * m.Hold;
		double r0 = body.R, g0 = body.G, b0 = body.B;
		// Light falls on the pane from above and is caught along its edge; below, a white window behind it is held back a little
		// more than the text needs, so the pane has a top and a foot there too and is not one flat grey.
		double[] fall = new double[s.H];
		for (int y = 0; y < s.H; y++)
		{
			fall[y] = m.Shine ? Math.Exp(-(y + 0.5) / s.H / 0.18) : 0.0;
		}
		for (int i = 0; i < s.C.Length; i += 3)
		{
			double r = s.C[i], g = s.C[i + 1], b = s.C[i + 2];
			double y = 0.2126 * r + 0.7152 * g + 0.0722 * b;
			r = Mix(y + (r - y) * m.Colour, r0, m.Tint);
			g = Mix(y + (g - y) * m.Colour, g0, m.Tint);
			b = Mix(y + (b - y) * m.Colour, b0, m.Tint);
			if (dark && m.Frost > 0.0)
			{
				r += (255.0 - r) * m.Frost;
				g += (252.0 - g) * m.Frost;
				b += (249.0 - b) * m.Frost;
			}
			double most = limit;
			if (m.Shine)
			{
				int at = i / 3, row = at / s.W, column = at - row * s.W;
				bool edge = row == 0 || row == s.H - 1 || column == 0 || column == s.W - 1;
				double lift = 0.055 * fall[row] + (edge ? 0.035 : 0.0);
				r += (255.0 - r) * lift;
				g += (255.0 - g) * lift;
				b += (255.0 - b) * lift;
				most = limit * (edge ? 1.0 : 0.78 + 0.22 * fall[row]);
			}
			double light = Light(r, g, b);
			if (dark)
			{
				// from two thirds of the limit upwards the light levels off towards it
				double knee = most * 0.6, room = most - knee;
				if (light > knee)
				{
					double k = (knee + room * (1.0 - Math.Exp(-(light - knee) / room))) / light;
					r = FromLinear(Linear(r) * k);
					g = FromLinear(Linear(g) * k);
					b = FromLinear(Linear(b) * k);
				}
			}
			else if (light < limit)
			{
				double k = (limit - light) / (1.0 - light);
				r = FromLinear(Linear(r) + (1.0 - Linear(r)) * k);
				g = FromLinear(Linear(g) + (1.0 - Linear(g)) * k);
				b = FromLinear(Linear(b) + (1.0 - Linear(b)) * k);
			}
			s.C[i] = (float)r;
			s.C[i + 1] = (float)g;
			s.C[i + 2] = (float)b;
		}

		static double Mix(double back, double own, double share) => Math.Clamp(back * (1.0 - share) + own * share, 0.0, 255.0);
	}

	// The most light a dark body may have for the soft ink to stand at this contrast on it, and the least for a light one.
	internal static double Darkest(double contrast) => (Light(DarkRestPalette.Ink2Color.R, DarkRestPalette.Ink2Color.G, DarkRestPalette.Ink2Color.B) + 0.05) / contrast - 0.05;

	internal static double Lightest(double contrast) => Math.Min(0.94, (Light(0x6F, 0x67, 0x60) + 0.05) * contrast - 0.05);

	internal static double Light(double r, double g, double b) => 0.2126 * Linear(r) + 0.7152 * Linear(g) + 0.0722 * Linear(b);

	// The light curve from tables: thousands of pixels go through it while a panel opens.
	private static double Linear(double v) => ToLight[(int)(Math.Clamp(v, 0.0, 255.0) * 16.0)];

	private static double FromLinear(double v) => FromLight[(int)(Math.Sqrt(Math.Clamp(v, 0.0, 1.0)) * 4095.0 + 0.5)];

	internal static readonly float[] ToLight = Table(255 * 16 + 1, i =>
	{
		double v = i / (255.0 * 16.0);
		return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
	});

	private static readonly float[] FromLight = Table(4096, i =>
	{
		double v = i / 4095.0 * (i / 4095.0);
		return 255.0 * (v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1.0 / 2.4) - 0.055);
	});

	private static float[] Table(int count, Func<int, double> at)
	{
		float[] t = new float[count];
		for (int i = 0; i < count; i++)
		{
			t[i] = (float)at(i);
		}
		return t;
	}

	private static BitmapSource Picture(Small s)
	{
		byte[] bytes = new byte[s.W * s.H * 4];
		for (int i = 0, o = 0; i < s.C.Length; i += 3, o += 4)
		{
			bytes[o] = (byte)Math.Clamp(s.C[i + 2] + 0.5f, 0f, 255f);
			bytes[o + 1] = (byte)Math.Clamp(s.C[i + 1] + 0.5f, 0f, 255f);
			bytes[o + 2] = (byte)Math.Clamp(s.C[i] + 0.5f, 0f, 255f);
			bytes[o + 3] = 0xFF;
		}
		BitmapSource b = BitmapSource.Create(s.W, s.H, 96.0, 96.0, PixelFormats.Bgr32, null, bytes, s.W * 4);
		b.Freeze();
		return b;
	}

	// ----- the bar

	// A bar's glass: the picture under the whole strip, or how opaque a see-through body has to be on this wallpaper.
	// (Pane: the same in the new design of the macOS style.)
	internal sealed record BarGlass(string Key, ImageSource? Image, byte Alpha, bool Bright = false, GlassPane? Pane = null);

	private static readonly Dictionary<string, BarGlass> Bars = new Dictionary<string, BarGlass>(StringComparer.OrdinalIgnoreCase);

	private static readonly HashSet<string> Making = new HashSet<string>(StringComparer.Ordinal);

	// The glass for a strip of a monitor, when it is ready; otherwise null, and `ready` runs on the pool once it is. (Diagnostics
	// get it at once and are not called again.)
	internal static BarGlass? ForBar(Rectangle monitor, Rectangle strip, Color body, string kind, Action ready)
	{
		string? path = TaskbarTheme.WallpaperPath();
		int position = WallpaperPosition();
		long stamp = 0;
		try
		{
			stamp = path != null ? File.GetLastWriteTimeUtc(path).Ticks : 0;
		}
		catch
		{
		}
		MacSet? fresh = MacTokens.IsNew(SettingsStore.Peek()) ? MacTokens.Now : null;
		string key = $"{monitor}|{strip}|{path}|{stamp}|{position}|{body}|{kind}{(fresh != null ? "|27" + FloorInk(fresh) + fresh.Rest : "")}";
		string bar = $"{monitor}|{strip.Y == monitor.Y}";   // a menu bar and a dock lie on the same monitor
		lock (Bars)
		{
			if (Bars.TryGetValue(bar, out BarGlass? have) && have.Key == key)
			{
				return have;
			}
			if (!Making.Add(key))
			{
				return null;
			}
		}
		Color desktop = System.Windows.SystemColors.DesktopColor;
		bool probe = !SettingsStore.ReadOnlyDiagnostics;
		void Make()
		{
			BarGlass made;
			try
			{
				Material m = Of(kind) with { Step = 4, Radius = kind == ClearId ? 1 : 4 };
				string? own = probe ? DesktopWallpaperApi.PathAt(monitor) : null;
				if (fresh != null && kind is not (ClearId or NoneId))
				{
					made = new BarGlass(key, null, 0xFF, Pane: PaneOfWallpaper(own ?? path, position, desktop, monitor, strip, body, fresh));
					lock (Bars)
					{
						Bars[bar] = made;
						Making.Remove(key);
					}
					return;
				}
				Small s = Wallpaper(own ?? path, position, desktop, monitor, strip, m.Step);
				byte alpha = Alpha(s, body);
				if (kind is ClearId or NoneId)
				{
					made = new BarGlass(key, null, alpha, Bright(s));
				}
				else
				{
					Blur(s, m.Radius);
					Dress(s, body, m);
					made = new BarGlass(key, Picture(s), alpha);
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Glass: bar: " + ex.Message);
				made = new BarGlass(key, null, 0xF4);
			}
			lock (Bars)
			{
				Bars[bar] = made;
				Making.Remove(key);
			}
		}
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			Make();
			return Bars[bar];
		}
		Task.Run(delegate { Make(); ready(); });
		return null;
	}

	// What a screen's desktop glass depends on: as long as this stays the same, the picture made from it is still right.
	internal static string DesktopKey(Rectangle monitor, Color body, string kind)
	{
		string? path = DesktopWallpaperApi.PathAt(monitor) ?? TaskbarTheme.WallpaperPath();
		long stamp = 0;
		try
		{
			stamp = path != null ? File.GetLastWriteTimeUtc(path).Ticks : 0;
		}
		catch
		{
		}
		return $"{monitor}|{path}|{stamp}|{WallpaperPosition()}|{body}|{kind}";
	}

	// The whole wallpaper of a screen as glass, for the cards that lie on it (Widgets). Worker thread; null: plain bodies.
	internal static BitmapSource? ForDesktop(Rectangle monitor, Color body, string kind, string? picture = null)
	{
		if (kind == SolidId)
		{
			return null;
		}
		Material m = Of(kind) with { Step = 8, Radius = kind == ClearId ? 1 : 3, Shine = false };   // (the cards are cut out of it anywhere)
		string? path = picture ?? DesktopWallpaperApi.PathAt(monitor) ?? TaskbarTheme.WallpaperPath();
		Small s = Wallpaper(path, WallpaperPosition(), System.Windows.SystemColors.DesktopColor, monitor, monitor, m.Step);
		Blur(s, m.Radius);
		Dress(s, body, m);
		return Picture(s);
	}

	// A bar without a body: its signs lie on the picture itself.
	internal const string NoneId = "None";

	// Dark signs stand out better than white ones on most of this strip.
	private static bool Bright(Small s)
	{
		List<double> light = new List<double>(s.C.Length / 3);
		for (int i = 0; i < s.C.Length; i += 3)
		{
			light.Add(Light(s.C[i], s.C[i + 1], s.C[i + 2]));
		}
		light.Sort();
		return light.Count > 0 && light[light.Count / 2] > 0.24;
	}

	// How much of its own colour a see-through bar needs for its text on the lightest parts of this wallpaper: from 30%.
	private static byte Alpha(Small s, Color body)
	{
		List<double> light = new List<double>(s.C.Length / 3);
		for (int i = 0; i < s.C.Length; i += 3)
		{
			light.Add(0.2126 * s.C[i] + 0.7152 * s.C[i + 1] + 0.0722 * s.C[i + 2]);
		}
		light.Sort();
		double own = 0.2126 * body.R + 0.7152 * body.G + 0.0722 * body.B;
		bool dark = own < 128.0;
		double back = light[(int)(light.Count * (dark ? 0.97 : 0.03))];   // (what stands most in the way of its text)
		double limit = FromLinear(dark ? Darkest(4.5) : Lightest(4.5));
		double share = dark ? (back <= limit ? 0.0 : (back - limit) / Math.Max(1.0, back - own)) : (back >= limit ? 0.0 : (limit - back) / Math.Max(1.0, own - back));
		return (byte)Math.Round(255.0 * Math.Clamp(share, 0.30, 0.96));
	}

	// Windows' own names for how the picture lies on the desktop, as DESKTOP_WALLPAPER_POSITION.
	internal static int WallpaperPosition()
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			return 4;
		}
		try
		{
			using RegistryKey? k = Registry.CurrentUser.OpenSubKey("Control Panel\\Desktop");
			return (k?.GetValue("WallpaperStyle") as string) switch
			{
				"22" => 5,
				"10" => 4,
				"6" => 3,
				"2" => 2,
				_ => (k?.GetValue("TileWallpaper") as string) == "1" ? 1 : 0
			};
		}
		catch
		{
			return 4;
		}
	}

	// The part of the wallpaper that lies under the strip, made smaller by step.
	private static Small Wallpaper(string? path, int position, Color desktop, Rectangle monitor, Rectangle strip, int step)
	{
		int w = Math.Max(2, strip.Width / step), h = Math.Max(2, strip.Height / step);
		Small s = new Small(w, h);
		BitmapSource? picture = null;
		double iw = 0.0, ih = 0.0;
		Rectangle on = position == 5 ? System.Windows.Forms.SystemInformation.VirtualScreen : monitor;
		if (path != null)
		{
			using FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			BitmapFrame head = BitmapFrame.Create(f, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
			iw = head.PixelWidth;
			ih = head.PixelHeight;
			f.Position = 0;
			BitmapImage small = new BitmapImage();
			small.BeginInit();
			small.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
			small.CacheOption = BitmapCacheOption.OnLoad;
			small.DecodePixelWidth = (int)Math.Max(16.0, Math.Min(iw, position is 0 or 1 ? iw / step : on.Width / step));
			small.StreamSource = f;
			small.EndInit();
			picture = new FormatConvertedBitmap(small, PixelFormats.Bgr32, null, 0.0);
		}
		int pw = picture?.PixelWidth ?? 0, ph = picture?.PixelHeight ?? 0;
		byte[] px = new byte[pw * ph * 4];
		picture?.CopyPixels(px, pw * 4, 0);
		// where the whole picture lies, relative to the monitor (measured: Fill cuts a third of the excess above, not half)
		double k = position switch { 4 or 5 => Math.Max(on.Width / Math.Max(1.0, iw), on.Height / Math.Max(1.0, ih)), 3 => Math.Min(on.Width / Math.Max(1.0, iw), on.Height / Math.Max(1.0, ih)), _ => 1.0 };
		double dw = position == 2 ? on.Width : iw * k, dh = position == 2 ? on.Height : ih * k;
		double ox = position == 1 ? 0.0 : (on.Width - dw) / 2.0, oy = position == 1 ? 0.0 : (on.Height - dh) / (position == 4 ? 3.0 : 2.0);
		for (int y = 0; y < h; y++)
		{
			for (int x = 0; x < w; x++)
			{
				double sx = strip.X - on.X + (x + 0.5) * strip.Width / w, sy = strip.Y - on.Y + (y + 0.5) * strip.Height / h;
				double u = (sx - ox) / Math.Max(1.0, dw), v = (sy - oy) / Math.Max(1.0, dh);
				if (position == 1)
				{
					u -= Math.Floor(u);
					v -= Math.Floor(v);
				}
				int i = (y * w + x) * 3;
				if (pw == 0 || u < 0.0 || v < 0.0 || u >= 1.0 || v >= 1.0)
				{
					(s.C[i], s.C[i + 1], s.C[i + 2]) = (desktop.R, desktop.G, desktop.B);
					continue;
				}
				int at = (Math.Min(ph - 1, (int)(v * ph)) * pw + Math.Min(pw - 1, (int)(u * pw))) * 4;
				(s.C[i], s.C[i + 1], s.C[i + 2]) = (px[at + 2], px[at + 1], px[at]);
			}
		}
		return s;
	}

	// ----- QA (--looktest): a panel over the worst backs there are keeps its text readable.
	// The real path of a live panel: the copy of the screen and the glass from it, a Start-sized piece nine times. The
	// picture is looked at in memory only.
	internal static (bool Ok, string Note) QaReal()
	{
		Rectangle at = new Rectangle(620, 440, 610, 554);
		Material m = Of(GlassId);
		List<double> copy = new List<double>(), whole = new List<double>();
		bool sharp = false, got = true;
		for (int i = 0; i < 9 && got; i++)
		{
			long start = Stopwatch.GetTimestamp();
			Small? s = Grab(at, m.Step);
			copy.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
			got = s != null;
			if (s != null)
			{
				Blur(s, m.Radius);
				Dress(s, Color.FromRgb(0x20, 0x1D, 0x1B), m);
				BitmapSource made = Picture(s);
				whole.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
				sharp |= !made.IsFrozen || made.PixelWidth != (at.Width + m.Step - 1) / m.Step && made.PixelWidth != at.Width / m.Step;
			}
		}
		copy.Sort();
		whole.Sort();
		return (got && !sharp, got ? $"copy {copy[4]:0.0} ms, whole {whole[4]:0.0} ms (median of 9, {at.Width}x{at.Height}), slowest {whole[8]:0.0} ms" : "the screen could not be copied");
	}

	internal static (bool Ok, string Note) Qa()
	{
		List<string> notes = new List<string>();
		bool ok = true;
		(string Name, Color Body, bool Dark)[] bodies = { ("dark", DarkRestPalette.PopupColor, true), ("light", Color.FromRgb(0xFB, 0xF9, 0xF7), false) };
		foreach ((string name, Color body, bool dark) in bodies)
		{
			foreach ((string kind, bool mac) in new[] { (GlassId, false), (ClearId, false), (GlassId, true), (ClearId, true) })
			{
				Material m = Of(kind, mac);
				double worst = 99.0;
				foreach (Color back in new[] { Colors.White, Colors.Black, Colors.Yellow, Colors.Blue, Color.FromRgb(0x80, 0x80, 0x80), Colors.Cyan })
				{
					Small s = new Small(12, 10);
					for (int i = 0; i < s.C.Length; i += 3)
					{
						// half of it the colour, half its opposite: the edge of a window behind the panel
						bool half = i / 3 % 12 < 6;
						(s.C[i], s.C[i + 1], s.C[i + 2]) = half ? (back.R, back.G, back.B) : ((byte)(255 - back.R), (byte)(255 - back.G), (byte)(255 - back.B));
					}
					Dress(s, body, m);
					Color ink = dark ? DarkRestPalette.Ink2Color : Color.FromRgb(0x6F, 0x67, 0x60);
					for (int i = 0; i < s.C.Length; i += 3)
					{
						worst = Math.Min(worst, Win7Palette.Contrast(ink, Color.FromRgb((byte)s.C[i], (byte)s.C[i + 1], (byte)s.C[i + 2])));
					}
				}
				bool good = worst >= Math.Min(m.Read, dark ? 99.0 : 4.4) - 0.1;
				ok &= good;
				notes.Add($"{name} {kind}{(mac ? " Mac" : "")} soft text {worst:0.0}:1");
			}
		}
		return (ok, string.Join(", ", notes));
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct BITMAPINFOHEADER
	{
		public int Size;
		public int Width;
		public int Height;
		public short Planes;
		public short BitCount;
		public int Compression;
		public int SizeImage;
		public int XPels;
		public int YPels;
		public int Used;
		public int Important;
	}

	[DllImport("user32.dll")]
	private static extern nint GetDC(nint hwnd);

	[DllImport("user32.dll")]
	private static extern int ReleaseDC(nint hwnd, nint dc);

	[DllImport("gdi32.dll")]
	private static extern nint CreateCompatibleDC(nint dc);

	[DllImport("gdi32.dll")]
	private static extern bool DeleteDC(nint dc);

	[DllImport("gdi32.dll")]
	private static extern nint SelectObject(nint dc, nint obj);

	[DllImport("gdi32.dll")]
	private static extern bool DeleteObject(nint obj);

	[DllImport("gdi32.dll")]
	private static extern nint CreateDIBSection(nint dc, ref BITMAPINFOHEADER info, uint usage, out nint bits, nint section, uint offset);

	[DllImport("gdi32.dll")]
	private static extern bool BitBlt(nint dc, int x, int y, int w, int h, nint from, int fx, int fy, uint op);

	[DllImport("gdi32.dll")]
	private static extern bool GdiFlush();
}
