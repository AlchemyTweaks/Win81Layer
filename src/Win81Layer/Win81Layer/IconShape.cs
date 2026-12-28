#nullable enable

using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// The one shape all programs have on a Mac, for a program the chosen icon set has no picture of: its own icon, unchanged,
// on a rounded tile of the size the set's pictures have. An icon that is a tile already fills the shape; a logo without a
// ground stands on a light one, or on a dark one when it is light itself. Plain arithmetic on pixels: any thread may ask.
internal static class IconShape
{
	// Part of the stamp of saved icons: a new way of drawing must not show old pictures.
	internal const int Version = 1;

	private readonly record struct Rgb(double R, double G, double B)
	{
		internal double Luma => (0.299 * R + 0.587 * G + 0.114 * B) / 255.0;
	}

	internal static ImageSource? Of(ImageSource? own, int px)
	{
		if (own is not BitmapSource from || px < 8 || from.PixelWidth < 8 || from.PixelHeight < 8)
		{
			return own;
		}
		try
		{
			return Draw(from, px) ?? own;
		}
		catch (Exception ex)
		{
			Logger.Log("Icon shape: " + ex.Message);
			return own;
		}
	}

	private static BitmapSource? Draw(BitmapSource from, int n)
	{
		int w = from.PixelWidth, h = from.PixelHeight;
		byte[] src = Pixels(from, PixelFormats.Bgra32);
		(int left, int top, int bw, int bh) = Bounds(src, w, h, 48);
		// an icon that is only there in a small size comes in the middle of the size asked for, with a faint frame around it
		(int l2, int t2, int w2, int h2) = Bounds(src, w, h, 160);
		if (w2 >= 12 && h2 >= 12 && Math.Max(w2, h2) * 2 < Math.Min(bw, bh))
		{
			(left, top, bw, bh) = (l2 - 1, t2 - 1, w2 + 2, h2 + 2);
		}
		if (bw < 4 || bh < 4)
		{
			return null;
		}

		// what kind of icon it is, on a grid over what is drawn
		const int Grid = 48;
		int inTile = 0, inTileFull = 0, inDisc = 0, inDiscFull = 0, seen = 0, pale = 0, ring = 0;
		double luma = 0.0, colour = 0.0, r = 0.0, g = 0.0, b = 0.0;
		for (int gy = 0; gy < Grid; gy++)
		{
			for (int gx = 0; gx < Grid; gx++)
			{
				double u = (gx + 0.5) / Grid, v = (gy + 0.5) / Grid;
				int at = ((top + (int)(v * bh)) * w + left + (int)(u * bw)) * 4;
				bool full = src[at + 3] >= 200;
				double inside = Outside(u, v, 0.03, 0.03, 0.94, 0.94, 0.30);
				if (inside < 0.0)
				{
					inTile++;
					inTileFull += full ? 1 : 0;
					if (full && inside > -0.07)
					{
						(r, g, b, ring) = (r + src[at + 2], g + src[at + 1], b + src[at], ring + 1);
					}
				}
				if ((u - 0.5) * (u - 0.5) + (v - 0.5) * (v - 0.5) < 0.46 * 0.46)
				{
					inDisc++;
					inDiscFull += full ? 1 : 0;
				}
				if (src[at + 3] >= 128)
				{
					Rgb c = new Rgb(src[at + 2], src[at + 1], src[at]);
					double most = Math.Max(c.R, Math.Max(c.G, c.B)), least = Math.Min(c.R, Math.Min(c.G, c.B));
					seen++;
					luma += c.Luma;
					colour += (most - least) / 255.0;
					pale += c.Luma > 0.84 && most - least < 40.0 ? 1 : 0;
				}
			}
		}
		if (seen == 0)
		{
			return null;
		}
		bool square = Math.Min(bw, bh) >= 0.93 * Math.Max(bw, bh);
		bool tile = square && inTileFull >= 0.96 * inTile && ring > 0;
		bool disc = square && !tile && inDiscFull >= 0.96 * inDisc;
		bool light = !tile && !disc && (pale > 0.6 * seen || (luma / seen > 0.8 && colour / seen < 0.25));
		(Rgb high, Rgb low) = tile ? (new Rgb(r / ring, g / ring, b / ring), new Rgb(r / ring, g / ring, b / ring))
			: light ? (new Rgb(0x4C, 0x4C, 0x50), new Rgb(0x2A, 0x2A, 0x2D)) : (new Rgb(0xFF, 0xFF, 0xFF), new Rgb(0xEA, 0xEA, 0xED));

		// the tile on whole pixels, the icon on it
		int edge = Math.Max(1, (int)Math.Round(n * 0.057)), side = n - 2 * edge;
		double radius = side * 0.225;
		double part = tile ? 1.0 : disc ? 0.80 : Math.Max(bw, bh) > 1.6 * Math.Min(bw, bh) ? 0.76 : 0.70;
		double scale = side * part / Math.Max(bw, bh);
		int iw = Math.Max(1, (int)Math.Round(tile ? side : bw * scale)), ih = Math.Max(1, (int)Math.Round(tile ? side : bh * scale));
		int ix = (n - iw) / 2, iy = (n - ih) / 2;
		BitmapSource cut = new CroppedBitmap(new FormatConvertedBitmap(from, PixelFormats.Pbgra32, null, 0.0), new Int32Rect(left, top, bw, bh));
		byte[] icon = Pixels(new TransformedBitmap(cut, new ScaleTransform((double)iw / bw, (double)ih / bh)), PixelFormats.Pbgra32, out int gotW, out int gotH);

		byte[] to = new byte[n * n * 4];
		double soft = Math.Max(1.0, n * 0.03), drop = n * 0.012;
		for (int y = 0; y < n; y++)
		{
			for (int x = 0; x < n; x++)
			{
				double cx = x + 0.5, cy = y + 0.5;
				double plate = Math.Clamp(0.5 - Outside(cx, cy, edge, edge, side, side, radius), 0.0, 1.0);
				double far = Math.Clamp((Outside(cx, cy - drop, edge, edge, side, side, radius) + soft) / (2.0 * soft), 0.0, 1.0);
				double shade = 0.24 * (1.0 - far * far * (3.0 - 2.0 * far));
				double t = Math.Clamp((cy - edge) / side, 0.0, 1.0);
				// (premultiplied: the shadow, the tile over it, the icon over that; a tile of its own is cut to the shape)
				double a = plate + shade * (1.0 - plate);
				double cr = (high.R + (low.R - high.R) * t) * plate, cg = (high.G + (low.G - high.G) * t) * plate, cb = (high.B + (low.B - high.B) * t) * plate;
				int px = x - ix, py = y - iy;
				if (px >= 0 && py >= 0 && px < gotW && py < gotH)
				{
					int at = (py * gotW + px) * 4;
					double ia = icon[at + 3] / 255.0 * plate;
					cr = icon[at + 2] * plate + cr * (1.0 - ia);
					cg = icon[at + 1] * plate + cg * (1.0 - ia);
					cb = icon[at] * plate + cb * (1.0 - ia);
					a = ia + a * (1.0 - ia);
				}
				int o = (y * n + x) * 4;
				to[o] = B(cb);
				to[o + 1] = B(cg);
				to[o + 2] = B(cr);
				to[o + 3] = B(a * 255.0);
			}
		}
		BitmapSource done = BitmapSource.Create(n, n, 96.0, 96.0, PixelFormats.Pbgra32, null, to, n * 4);
		done = new CachedBitmap(new FormatConvertedBitmap(done, PixelFormats.Bgra32, null, 0.0), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
		done.Freeze();
		return done;
	}

	private static (int Left, int Top, int W, int H) Bounds(byte[] src, int w, int h, int alpha)
	{
		int left = w, top = h, right = -1, bottom = -1;
		for (int y = 0; y < h; y++)
		{
			for (int x = 0; x < w; x++)
			{
				if (src[(y * w + x) * 4 + 3] >= alpha)
				{
					left = Math.Min(left, x);
					right = Math.Max(right, x);
					top = Math.Min(top, y);
					bottom = y;
				}
			}
		}
		return (left, top, right - left + 1, bottom - top + 1);
	}

	private static byte B(double v) => (byte)Math.Clamp(v + 0.5, 0.0, 255.0);

	// How far a point lies outside a rectangle with round corners; below zero inside it.
	private static double Outside(double x, double y, double left, double top, double w, double h, double r)
	{
		double dx = Math.Abs(x - left - w / 2.0) - w / 2.0 + r, dy = Math.Abs(y - top - h / 2.0) - h / 2.0 + r;
		return Math.Sqrt(Math.Max(dx, 0.0) * Math.Max(dx, 0.0) + Math.Max(dy, 0.0) * Math.Max(dy, 0.0)) + Math.Min(Math.Max(dx, dy), 0.0) - r;
	}

	private static byte[] Pixels(BitmapSource from, PixelFormat format) => Pixels(from, format, out _, out _);

	private static byte[] Pixels(BitmapSource from, PixelFormat format, out int w, out int h)
	{
		BitmapSource s = from.Format == format ? from : new FormatConvertedBitmap(from, format, null, 0.0);
		(w, h) = (s.PixelWidth, s.PixelHeight);
		byte[] p = new byte[w * h * 4];
		s.CopyPixels(p, w * 4, 0);
		return p;
	}
}
