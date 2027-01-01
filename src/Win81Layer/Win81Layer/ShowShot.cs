#nullable enable

using System;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// A still picture of one screen, and a soft one of it: what the glass over it shows, and what "blur" puts over a part of it.
internal sealed class ShowShot
{
	internal readonly BitmapSource Picture, Soft;

	private ShowShot(BitmapSource picture, BitmapSource soft) => (Picture, Soft) = (picture, soft);

	private const int Step = 12;   // dots of the screen for one of the soft picture, at 100 %

	// Any thread. The windows on it as they are seen; a window that is cloaked (ours, until its first picture) is not in it.
	internal static unsafe ShowShot? Take(Rectangle at, double scale)
	{
		if (at.Width < 1 || at.Height < 1)
		{
			return null;
		}
		nint screen = GetDC(0), mem = 0, dib = 0, old = 0;
		if (screen == 0)
		{
			return null;
		}
		try
		{
			mem = CreateCompatibleDC(screen);
			Head head = new Head { Size = 40, Width = at.Width, Height = -at.Height, Planes = 1, BitCount = 32 };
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
			return Of(bits, at.Width, at.Height, scale);
		}
		finally
		{
			if (old != 0) SelectObject(mem, old);
			if (dib != 0) DeleteObject(dib);
			if (mem != 0) DeleteDC(mem);
			ReleaseDC(0, screen);
		}
	}

	private static unsafe ShowShot Of(nint bits, int w, int h, double scale)
	{
		BitmapSource p = BitmapSource.Create(w, h, 96.0, 96.0, PixelFormats.Bgr32, null, bits, w * 4 * h, w * 4);
		p.Freeze();
		return new ShowShot(p, Softened((byte*)bits, w, h, scale));
	}

	// Another picture in place of the screen's: the tests, which never look at the real one.
	internal static unsafe ShowShot Of(BitmapSource picture, double scale)
	{
		BitmapSource p = picture.Format == PixelFormats.Bgr32 ? picture : new FormatConvertedBitmap(picture, PixelFormats.Bgr32, null, 0.0);
		byte[] all = new byte[p.PixelWidth * 4 * p.PixelHeight];
		p.CopyPixels(all, p.PixelWidth * 4, 0);
		fixed (byte* at = all)
		{
			return Of((nint)at, p.PixelWidth, p.PixelHeight, scale);
		}
	}

	[MethodImpl(MethodImplOptions.AggressiveOptimization)]
	private static unsafe BitmapSource Softened(byte* bits, int width, int height, double scale)
	{
		int step = (int)Math.Round(Step * Math.Max(1.0, scale)), w = Math.Max(2, width / step), h = Math.Max(2, height / step);
		GlassBack.Small s = new GlassBack.Small(w, h);
		for (int y = 0; y < h; y++)
		{
			int y0 = y * height / h, y1 = Math.Max(y0 + 1, (y + 1) * height / h);
			for (int x = 0; x < w; x++)
			{
				int x0 = x * width / w, x1 = Math.Max(x0 + 1, (x + 1) * width / w), r = 0, g = 0, b = 0, n = 0;
				// (every second row and dot is plenty under a blur this wide)
				for (int yy = y0; yy < y1; yy += 2)
				{
					byte* p = bits + (long)yy * width * 4 + x0 * 4;
					for (int xx = x0; xx < x1; xx += 2, p += 8)
					{
						b += p[0];
						g += p[1];
						r += p[2];
						n++;
					}
				}
				int i = (y * w + x) * 3;
				(s.C[i], s.C[i + 1], s.C[i + 2]) = ((float)r / n, (float)g / n, (float)b / n);
			}
		}
		GlassBack.Blur(s, 2);
		byte[] bytes = new byte[w * h * 4];
		for (int i = 0, o = 0; i < s.C.Length; i += 3, o += 4)
		{
			bytes[o] = (byte)Math.Clamp(s.C[i + 2] + 0.5f, 0f, 255f);
			bytes[o + 1] = (byte)Math.Clamp(s.C[i + 1] + 0.5f, 0f, 255f);
			bytes[o + 2] = (byte)Math.Clamp(s.C[i] + 0.5f, 0f, 255f);
			bytes[o + 3] = 0xFF;
		}
		BitmapSource soft = BitmapSource.Create(w, h, 96.0, 96.0, PixelFormats.Bgr32, null, bytes, w * 4);
		soft.Freeze();
		return soft;
	}

	// Only colours and no shapes any more: what lies behind the break.
	internal static BitmapSource Calm(BitmapSource soft)
	{
		const int w = 64, h = 36;
		byte[] from = new byte[soft.PixelWidth * soft.PixelHeight * 4], to = new byte[w * h * 4];
		soft.CopyPixels(from, soft.PixelWidth * 4, 0);
		GlassBack.Small s = new GlassBack.Small(w, h);
		for (int y = 0; y < h; y++)
		{
			for (int x = 0; x < w; x++)
			{
				int i = (y * w + x) * 3, o = ((int)((y + 0.5) * soft.PixelHeight / h) * soft.PixelWidth + (int)((x + 0.5) * soft.PixelWidth / w)) * 4;
				(s.C[i], s.C[i + 1], s.C[i + 2]) = (from[o + 2], from[o + 1], from[o]);
			}
		}
		GlassBack.Blur(s, 7);
		for (int i = 0, o = 0; i < s.C.Length; i += 3, o += 4)
		{
			(to[o], to[o + 1], to[o + 2], to[o + 3]) = ((byte)(s.C[i + 2] + 0.5f), (byte)(s.C[i + 1] + 0.5f), (byte)(s.C[i] + 0.5f), 0xFF);
		}
		BitmapSource b = BitmapSource.Create(w, h, 96.0, 96.0, PixelFormats.Bgr32, null, to, w * 4);
		b.Freeze();
		return b;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Head { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, X, Y, Used, Important; }

	[DllImport("user32.dll")] private static extern nint GetDC(nint window);

	[DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);

	[DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);

	[DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref Head head, uint usage, out nint bits, nint section, uint offset);

	[DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint thing);

	[DllImport("gdi32.dll")] private static extern bool DeleteObject(nint thing);

	[DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);

	[DllImport("gdi32.dll")] private static extern bool BitBlt(nint to, int x, int y, int w, int h, nint from, int fromX, int fromY, uint how);

	[DllImport("gdi32.dll")] private static extern bool GdiFlush();
}
