using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Win81Layer;

public static class TrayIconFactory
{
	[DllImport("user32.dll")]
	private static extern bool DestroyIcon(nint hIcon);

	// Straight Bgra pixels, top row first.
	internal static Icon FromPixels(byte[] bgra, int size)
	{
		using Bitmap bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
		System.Drawing.Imaging.BitmapData d = bmp.LockBits(new Rectangle(0, 0, size, size), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
		Marshal.Copy(bgra, 0, d.Scan0, bgra.Length);
		bmp.UnlockBits(d);
		nint h = bmp.GetHicon();
		try
		{
			return (Icon)Icon.FromHandle(h).Clone();
		}
		finally
		{
			DestroyIcon(h);
		}
	}
}
