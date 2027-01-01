#nullable enable

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32.SafeHandles;

namespace Win81Layer;

// The pointer while one draws: the dot the pen would make, as large and in its colour, with a fine rim that is seen on everything.
// For the shapes a cross. Made in memory, and given back with the next one.
internal static class ShowCursor
{
	// width: in dots of the screen; 0: a cross
	internal static Cursor Of(double width, Color color, bool light, double scale)
	{
		try
		{
			double r = width > 0.0 ? Math.Clamp(width / 2.0, 1.5 * scale, 60.0) : 0.0;
			int size = (int)Math.Ceiling(width > 0.0 ? 2.0 * r + 6.0 : 23.0 * scale) | 1;
			double m = size / 2.0;
			DrawingVisual v = new DrawingVisual();
			using (DrawingContext dc = v.RenderOpen())
			{
				Brush ink = PhotosGlass.Solid(color), white = PhotosGlass.Solid(Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF)), dark = PhotosGlass.Solid(Color.FromArgb(0xA0, 0x00, 0x00, 0x00));
				if (width > 0.0)
				{
					dc.DrawEllipse(null, new Pen(dark, 1.0), new Point(m, m), r + 1.6, r + 1.6);
					dc.DrawEllipse(light ? PhotosGlass.Solid(Color.FromArgb(0x60, color.R, color.G, color.B)) : ink, new Pen(white, 1.2), new Point(m, m), r + 0.6, r + 0.6);
				}
				else
				{
					double near = 3.0 * scale, far = 10.0 * scale;
					foreach ((Brush b, double w) in new[] { (white, 3.0 * scale), (dark, 1.0 * scale) })
					{
						Pen p = new Pen(b, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
						foreach ((double x, double y) in new[] { (1.0, 0.0), (-1.0, 0.0), (0.0, 1.0), (0.0, -1.0) })
						{
							dc.DrawLine(p, new Point(m + x * near, m + y * near), new Point(m + x * far, m + y * far));
						}
					}
					dc.DrawEllipse(ink, new Pen(white, 1.0), new Point(m, m), 1.8 * scale, 1.8 * scale);
				}
			}
			RenderTargetBitmap picture = new RenderTargetBitmap(size, size, 96.0, 96.0, PixelFormats.Pbgra32);
			picture.Render(v);
			return Made(picture, size) ?? Cursors.Cross;
		}
		catch (Exception ex) when (ex is ExternalException or ArgumentException or OutOfMemoryException)
		{
			Logger.Log("For presentations: pointer: " + ex.Message);
			return Cursors.Cross;
		}
	}

	private static Cursor? Made(BitmapSource picture, int size)
	{
		byte[] dots = new byte[size * size * 4];
		picture.CopyPixels(dots, size * 4, 0);
		for (int i = 0; i < dots.Length; i += 4)
		{
			// (a pointer wants its colours as they are, and not already mixed)
			int a = dots[i + 3];
			if (a is > 0 and < 255)
			{
				for (int c = 0; c < 3; c++)
				{
					dots[i + c] = (byte)Math.Min(255, dots[i + c] * 255 / a);
				}
			}
		}
		nint colour = CreateBitmap(size, size, 1, 32, dots), mask = CreateBitmap(size, size, 1, 1, new byte[(size + 15) / 16 * 2 * size]);
		try
		{
			Facts f = new Facts { Icon = false, X = size / 2, Y = size / 2, Mask = mask, Colour = colour };
			nint made = colour != 0 && mask != 0 ? CreateIconIndirect(ref f) : 0;
			return made == 0 ? null : CursorInteropHelper.Create(new Handle(made));
		}
		finally
		{
			if (colour != 0) DeleteObject(colour);
			if (mask != 0) DeleteObject(mask);
		}
	}

	private sealed class Handle : SafeHandleZeroOrMinusOneIsInvalid
	{
		internal Handle(nint h) : base(ownsHandle: true) => SetHandle(h);

		protected override bool ReleaseHandle() => DestroyIcon(handle);
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Facts { [MarshalAs(UnmanagedType.Bool)] public bool Icon; public int X, Y; public nint Mask, Colour; }

	[DllImport("user32.dll", SetLastError = true)] private static extern nint CreateIconIndirect(ref Facts facts);

	[DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);

	[DllImport("gdi32.dll")] private static extern nint CreateBitmap(int w, int h, uint planes, uint bits, byte[] dots);

	[DllImport("gdi32.dll")] private static extern bool DeleteObject(nint thing);
}
