#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// The launcher's sixteen colours in other tones. Every theme keeps the lightness steps of the warm one (each surface as far
// above the one below it, each text as readable), so only the tone changes and no theme can make text hard to read.
// Worked out once at start, a few microseconds; Mods.ThemeColor asks here, and theme.json still has the last word.
internal static class ColorThemes
{
	internal const string WarmId = "warm";

	internal const string PictureId = "picture";

	internal const string OwnId = "own";

	// Diagnostics choose the colours with this variable; the live launcher never reads it.
	internal const string TestVariable = "WIN81LAYER_COLORS";

	// hue: 0 to 360 on the OKLCH wheel (20 red, 60 brown, 85 amber, 150 green, 250 blue, 280 indigo, 320 plum).
	// tint: how much of it the surfaces carry (1 is the warm theme's). accent: how strong the accent is (1 is the warm theme's).
	// depth: under 1 the surfaces go towards black.
	internal sealed record Tone(double Hue, double Tint, double AccentHue, double Accent, double Depth = 1.0);

	internal sealed record Theme(string Id, string Name, Tone Tone);

	internal static readonly Theme[] All =
	{
		new Theme(WarmId, "Warm", new Tone(62.0, 1.0, 55.0, 1.0)),
		new Theme("graphite", "Graphite", new Tone(265.0, 0.25, 265.0, 0.22)),
		new Theme("alchemy", "Alchemy", new Tone(80.0, 0.22, 82.0, 1.45, 0.72)),
		new Theme("midnight", "Midnight", new Tone(281.0, 2.7, 283.0, 1.5)),
		new Theme("steel", "Steel", new Tone(255.0, 1.25, 256.0, 1.05)),
		new Theme("forest", "Forest", new Tone(152.0, 1.05, 150.0, 0.85)),
		new Theme("burgundy", "Burgundy", new Tone(12.0, 1.5, 17.0, 1.2)),
		new Theme("plum", "Plum", new Tone(322.0, 1.6, 325.0, 1.05))
	};

	private static readonly (string Name, Color Warm)[] Base = Mods.PremiumTable.Select(p => (p.Name, (Color)ColorConverter.ConvertFromString(p.Hex))).ToArray();

	private static readonly HashSet<string> Accents = new HashSet<string> { "accent", "accentFill", "accentLine", "accentText" };

	private static Tone? _now;

	private static bool _read;

	// Null: the warm colours as they are drawn, or the flat look, which has its own.
	internal static Tone? Now
	{
		get
		{
			if (!_read)
			{
				_read = true;
				try
				{
					AppSettings s = SettingsStore.FastSnapshot;
					string? id = SettingsStore.ReadOnlyDiagnostics ? Environment.GetEnvironmentVariable(TestVariable) : null;
					_now = Look.Premium ? Of(string.IsNullOrEmpty(id) ? s.ColorTheme : id, s.ColorOwn) : null;
				}
				catch
				{
					_now = null;
				}
			}
			return _now;
		}
	}

	internal static string IdOf(string? id) => id is PictureId or OwnId || All.Any(t => t.Id == id) ? id! : WarmId;

	internal static string NameOf(AppSettings s) => IdOf(s.ColorTheme) switch
	{
		PictureId => "From your picture",
		OwnId => "Your own",
		string id => All.First(t => t.Id == id).Name
	};

	internal static Tone? Of(string? id, string? own)
	{
		id = IdOf(id);
		return id == WarmId ? null : id is PictureId or OwnId ? Parse(own) : All.First(t => t.Id == id).Tone;
	}

	// What the settings say is not what the running launcher was started with.
	internal static bool Differs(AppSettings s) => Look.Premium && Of(s.ColorTheme, s.ColorOwn) != Now;

	// "hue,tint,accent hue,accent": whole numbers, 100 is the warm theme's strength.
	internal static Tone Parse(string? text)
	{
		double[] v = (text ?? "").Split(',').Select(p => double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d) ? d : -1.0).ToArray();
		return v.Length == 4 && v.All(d => d >= 0.0)
			? new Tone(v[0] % 360.0, Math.Min(v[1], 300.0) / 100.0, v[2] % 360.0, Math.Min(v[3], 200.0) / 100.0)
			: new Tone(281.0, 1.0, 283.0, 1.2);
	}

	internal static string Text(Tone t) => string.Join(",", new[] { t.Hue, t.Tint * 100.0, t.AccentHue, t.Accent * 100.0 }.Select(d => Math.Round(d).ToString(CultureInfo.InvariantCulture)));

	internal static Color? Named(string name) => Now is Tone t ? Make(t, name) : null;

	internal static Color Make(Tone? t, string name)
	{
		Color warm = Base.First(b => b.Name == name).Warm;
		if (t == null)
		{
			return warm;
		}
		(double l, double c, _) = ToLch(warm);
		if (Accents.Contains(name))
		{
			return FromLch(l, c * t.Accent, t.AccentHue);
		}
		bool ink = name is "text" or "text2";
		return FromLch(ink ? l : l * (t.Depth + (1.0 - t.Depth) * Math.Clamp((l - 0.14) / 0.30, 0.0, 1.0)), c * (ink ? Math.Min(t.Tint, 1.2) : t.Tint), t.Hue);
	}

	// White light with a breath of the theme in it: the rims, the washes over a surface.
	internal static Color Light(byte alpha, Color warm)
	{
		if (Now is not Tone t)
		{
			return Color.FromArgb(alpha, warm.R, warm.G, warm.B);
		}
		(double l, double c, _) = ToLch(warm);
		Color to = FromLch(l, c * Math.Min(t.Tint, 1.3), t.Hue);
		return Color.FromArgb(alpha, to.R, to.G, to.B);
	}

	// A neutral grey in the theme's tone.
	internal static Color Tinted(Color grey, Tone t)
	{
		(double l, _, _) = ToLch(grey);
		Color c = FromLch(l, 0.05 * Math.Max(0.0, Math.Min(l, 0.45) - 0.05) * t.Tint, t.Hue);
		return Color.FromArgb(grey.A, c.R, c.G, c.B);
	}

	// The tone of a picture: the hue most of its colour lies at, and the strongest other one as the accent.
	internal static Tone FromPicture(string? path)
	{
		try
		{
			if (path == null)
			{
				return new Tone(265.0, 0.25, 265.0, 0.22);
			}
			BitmapImage bmp = new BitmapImage();
			bmp.BeginInit();
			bmp.UriSource = new Uri(path);
			bmp.CacheOption = BitmapCacheOption.OnLoad;
			bmp.DecodePixelWidth = 64;
			bmp.EndInit();
			bmp.Freeze();
			FormatConvertedBitmap conv = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0.0);
			byte[] px = new byte[conv.PixelWidth * conv.PixelHeight * 4];
			conv.CopyPixels(px, conv.PixelWidth * 4, 0);
			return FromPixels(px);
		}
		catch (Exception ex)
		{
			Logger.Log("colours: the picture could not be read: " + ex.Message);
			return new Tone(265.0, 0.25, 265.0, 0.22);
		}
	}

	internal static Tone FromPixels(byte[] bgra)
	{
		double[] mass = new double[36], strong = new double[36];
		double all = 0.0;
		int n = 0;
		for (int i = 0; i + 3 < bgra.Length; i += 4)
		{
			(double l, double c, double h) = ToLch(Color.FromRgb(bgra[i + 2], bgra[i + 1], bgra[i]));
			n++;
			if (c < 0.02 || l < 0.08)
			{
				continue;
			}
			int b = (int)(h / 10.0) % 36;
			mass[b] += c;
			strong[b] += c * c * Math.Min(l * 2.0, 1.0);
			all += c;
		}
		if (n == 0 || all / n < 0.008)
		{
			return new Tone(265.0, 0.25, 265.0, 0.22);   // a grey picture: Graphite
		}
		int main = Peak(mass), vivid = Peak(strong);
		double tint = Math.Clamp(all / n / 0.035, 0.5, 2.4);
		return new Tone(main * 10.0 + 5.0, tint, vivid * 10.0 + 5.0, Math.Clamp(0.7 + all / n * 12.0, 0.8, 1.8));

		static int Peak(double[] v)
		{
			int best = 0;
			double top = -1.0;
			for (int i = 0; i < 36; i++)
			{
				double sum = v[(i + 35) % 36] * 0.5 + v[i] + v[(i + 1) % 36] * 0.5;
				if (sum > top)
				{
					top = sum;
					best = i;
				}
			}
			return best;
		}
	}

	// ----- OKLCH (Bjorn Ottosson's published matrices): equal steps of lightness look equal whatever the hue

	internal static (double L, double C, double H) ToLch(Color c)
	{
		double r = Lin(c.R), g = Lin(c.G), b = Lin(c.B);
		double l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
		double m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
		double s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
		double big = 0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s;
		double a = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s;
		double z = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s;
		double h = Math.Atan2(z, a) * 180.0 / Math.PI;
		return (big, Math.Sqrt(a * a + z * z), h < 0.0 ? h + 360.0 : h);

		static double Lin(byte v)
		{
			double x = v / 255.0;
			return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
		}
	}

	// A colour the screen cannot show gives up some of its strength, never its lightness.
	internal static Color FromLch(double l, double c, double h)
	{
		l = Math.Clamp(l, 0.0, 1.0);
		for (int i = 0; i < 24; i++)
		{
			(double r, double g, double b) = Rgb(l, c, h);
			if (r is >= -0.0005 and <= 1.0005 && g is >= -0.0005 and <= 1.0005 && b is >= -0.0005 and <= 1.0005)
			{
				return Color.FromRgb(Byte(r), Byte(g), Byte(b));
			}
			c *= 0.9;
		}
		(double gr, double gg, double gb) = Rgb(l, 0.0, h);
		return Color.FromRgb(Byte(gr), Byte(gg), Byte(gb));

		static byte Byte(double x)
		{
			x = Math.Clamp(x, 0.0, 1.0);
			return (byte)Math.Round(255.0 * (x <= 0.0031308 ? x * 12.92 : 1.055 * Math.Pow(x, 1.0 / 2.4) - 0.055));
		}

		static (double, double, double) Rgb(double big, double c, double h)
		{
			double a = c * Math.Cos(h * Math.PI / 180.0), z = c * Math.Sin(h * Math.PI / 180.0);
			double l = Cube(big + 0.3963377774 * a + 0.2158037573 * z), m = Cube(big - 0.1055613458 * a - 0.0638541728 * z), s = Cube(big - 0.0894841775 * a - 1.2914855480 * z);
			return (4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s, -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s, -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s);
		}

		static double Cube(double x) => x * x * x;
	}
}
