#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Win81Layer;

// The bars, the panels beside the clock and the Action Center on light Windows: a light body, dark signs. Only in the
// Premium look; the coloured bar of Windows 8.1 and the smoked glass of Windows 7 are dark in both and keep white signs.
internal static class Daylight
{
	internal static bool On => Look.Premium && ShellTheme.IsLight && !DarkRest.Visuals && !SystemParameters.HighContrast;

	// The same inks as the widgets, the search window and Start on light Windows.
	internal static readonly Color InkColor = Color.FromRgb(0x1F, 0x1A, 0x16);

	internal static readonly SolidColorBrush Ink = Solid(InkColor);

	internal static readonly SolidColorBrush Ink2 = Solid(Color.FromRgb(0x5F, 0x57, 0x50));

	// What darkens a light surface a little, as Look.Wash lifts a dark one.
	internal static Color Shade(byte alpha) => Color.FromArgb(alpha, 0x2A, 0x1C, 0x10);

	internal static readonly SolidColorBrush Low1 = Solid(Shade(0x12));

	internal static readonly SolidColorBrush Low2 = Solid(Shade(0x1E));

	internal static readonly SolidColorBrush Low3 = Solid(Shade(0x30));

	internal static readonly SolidColorBrush Dim = Solid(Shade(0x0C));

	internal static readonly SolidColorBrush Rim = Solid(Shade(0x2A));

	// The text and line whites of the bar's layout, by their strength.
	private static readonly Dictionary<int, SolidColorBrush> Made = new Dictionary<int, SolidColorBrush>();

	internal static SolidColorBrush At(byte alpha, bool day)
	{
		int key = alpha | (day ? 0x100 : 0);
		if (!Made.TryGetValue(key, out SolidColorBrush? b))
		{
			Made[key] = b = Solid(!day ? Color.FromArgb(alpha, 0xFF, 0xFF, 0xFF) : alpha >= 0xA0 ? Color.FromArgb(alpha, InkColor.R, InkColor.G, InkColor.B) : Shade(alpha));
		}
		return b;
	}

	// A light body with a breath of the colour it would have had in the dark.
	internal static Color Body(Color seed, double lightness = 0.955)
	{
		(double _, double c, double h) = ColorThemes.ToLch(seed);
		return ColorThemes.FromLch(lightness, Math.Min(c * 0.3, 0.011), h);
	}

	// The accent, dark enough to stand on a light body.
	internal static Color Accent(Color accent, double contrast) => HubPalette.UntilContrast(accent, Body(accent, 0.90), contrast, darker: true);

	private static SolidColorBrush Solid(Color c)
	{
		SolidColorBrush b = new SolidColorBrush(c);
		b.Freeze();
		return b;
	}

	// ----- panels built in code, with their signs in white

	// White becomes the dark ink, and back again when the light is gone. Only what was set on the element itself.
	internal static void Retint(DependencyObject? root, bool day) => Tint(root, day ? Ink : Brushes.White);

	internal static void Tint(DependencyObject? d, Brush ink)
	{
		if (d == null)
		{
			return;
		}
		Swap(d, TextBlock.ForegroundProperty, ink);
		if (d is Shape)
		{
			Swap(d, Shape.FillProperty, ink);
			Swap(d, Shape.StrokeProperty, ink);
		}
		foreach (object child in LogicalTreeHelper.GetChildren(d))
		{
			if (child is DependencyObject c)
			{
				Tint(c, ink);
			}
		}
	}

	private static void Swap(DependencyObject d, DependencyProperty what, Brush ink)
	{
		if (d.ReadLocalValue(what) is SolidColorBrush b && !ReferenceEquals(b, ink) && (ReferenceEquals(b, Ink) || b.Color == Colors.White))
		{
			d.SetValue(what, ink);
		}
	}

	// ----- pictures

	private static readonly ConditionalWeakTable<ImageSource, ImageSource> Icons = new ConditionalWeakTable<ImageSource, ImageSource>();

	private static readonly ConditionalWeakTable<ImageSource, ImageSource> Signs = new ConditionalWeakTable<ImageSource, ImageSource>();

	// A program's own icon: one that is nothing but light shapes would vanish on a light bar and is drawn in the dark ink.
	// Every other icon stays as it is.
	internal static ImageSource Visible(ImageSource icon) => Icons.GetValue(icon, static i => Read(i) is Pixels p && p.OnlyLight() ? p.Inked(i) : i);

	// A white sign of the bar that is a picture (the Windows 8.1 set): its white in the dark ink, its colours as they are.
	internal static ImageSource? Sign(ImageSource? sign) => sign == null ? null : Signs.GetValue(sign, static i => Read(i) is Pixels p ? p.Inked(i) : i);

	private static Pixels? Read(ImageSource image)
	{
		try
		{
			if (image is not BitmapSource source)
			{
				int w = (int)Math.Ceiling(image.Width), h = (int)Math.Ceiling(image.Height);
				if (w is < 1 or > 512 || h is < 1 or > 512)
				{
					return null;
				}
				DrawingVisual v = new DrawingVisual();
				using (DrawingContext dc = v.RenderOpen())
				{
					dc.DrawImage(image, new Rect(0.0, 0.0, image.Width, image.Height));
				}
				RenderTargetBitmap drawn = new RenderTargetBitmap(w, h, 96.0, 96.0, PixelFormats.Pbgra32);
				drawn.Render(v);
				source = drawn;
			}
			return new Pixels(source.Format == PixelFormats.Bgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0.0));
		}
		catch
		{
			return null;
		}
	}

	private sealed class Pixels
	{
		private readonly int _w;

		private readonly int _h;

		private readonly byte[] _c;

		internal Pixels(BitmapSource b)
		{
			(_w, _h) = (b.PixelWidth, b.PixelHeight);
			_c = new byte[_w * _h * 4];
			b.CopyPixels(_c, _w * 4, 0);
		}

		internal bool OnlyLight()
		{
			int seen = 0, light = 0, other = 0;
			for (int i = 0; i < _c.Length; i += 4)
			{
				if (_c[i + 3] < 24)
				{
					continue;
				}
				seen++;
				int max = Math.Max(_c[i], Math.Max(_c[i + 1], _c[i + 2])), min = Math.Min(_c[i], Math.Min(_c[i + 1], _c[i + 2]));
				if (min >= 150 && max - min <= 36)
				{
					light++;
				}
				else if (_c[i + 3] >= 96)
				{
					other++;
				}
			}
			// (a white card with a mark on it shows its mark; a full light square with nothing on it is left alone too)
			return seen >= 8 && seen * 5 <= _w * _h * 4 && light * 100 >= seen * 90 && other * 100 < seen * 4;
		}

		// Each grey turned over: white is the ink, what was a shade darker is a shade lighter. Colours stay.
		internal ImageSource Inked(ImageSource from)
		{
			byte[] c = (byte[])_c.Clone();
			for (int i = 0; i < c.Length; i += 4)
			{
				int max = Math.Max(c[i], Math.Max(c[i + 1], c[i + 2])), min = Math.Min(c[i], Math.Min(c[i + 1], c[i + 2]));
				if (c[i + 3] == 0 || max - min > 48)
				{
					continue;
				}
				double back = 1.0 - max / 255.0;
				c[i] = To(InkColor.B, back);
				c[i + 1] = To(InkColor.G, back);
				c[i + 2] = To(InkColor.R, back);
			}
			(double x, double y) = from is BitmapSource { DpiX: > 0.0, DpiY: > 0.0 } b ? (b.DpiX, b.DpiY) : (96.0, 96.0);
			BitmapSource made = BitmapSource.Create(_w, _h, x, y, PixelFormats.Bgra32, null, c, _w * 4);
			made.Freeze();
			return made;

			static byte To(byte ink, double back) => (byte)Math.Round(ink + (255.0 - ink) * back * 0.75);
		}
	}
}
