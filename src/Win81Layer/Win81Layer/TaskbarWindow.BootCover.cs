#nullable enable

using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// The bar's pixels for the boot cover's picture, at the bar's physical size, with the clock blanked so the picture never
// shows a stale time. Running-app highlights stay as they are at capture.
public partial class TaskbarWindow
{
	// UI thread. null when the bar is not on screen (an auto-hidden or fullscreen-hidden bar has no rect). One that has only
	// stepped aside for a window is drawn in its place, as it is on the desktop.
	internal BootCover.BarPixels? RenderForBootCover()
	{
		TranslateTransform? aside = SteppedAside ? RootLayout.RenderTransform as TranslateTransform : null;
		if (!TryGetBarRect(out Rectangle px))
		{
			if (!SteppedAside)
			{
				return null;
			}
			px = new Rectangle(_tbTargetX, _tbTargetY, _tbTargetW, _tbTargetH);
		}
		Stopwatch sw = Stopwatch.StartNew();
		(double x, double y) = (aside?.X ?? 0.0, aside?.Y ?? 0.0);
		if (aside != null)
		{
			Put(0.0, 0.0);
		}
		BootCover.BarPixels pixels = RenderBarPixels(px);
		if (aside != null)
		{
			Put(x, y);
		}
		void Put(double toX, double toY)
		{
			aside.BeginAnimation(TranslateTransform.XProperty, null);
			aside.BeginAnimation(TranslateTransform.YProperty, null);
			(aside.X, aside.Y) = (toX, toY);
		}
		Logger.Log($"[boot-cover] bar pixels {px.Width}x{px.Height} in {sw.ElapsedMilliseconds} ms");
		return pixels;
	}

	internal BootCover.BarPixels RenderBarPixels(Rectangle px)
	{
		DpiScale dpi = VisualTreeHelper.GetDpi(this);
		RenderTargetBitmap bitmap = new RenderTargetBitmap(px.Width, px.Height, 96.0 * dpi.DpiScaleX, 96.0 * dpi.DpiScaleY, PixelFormats.Pbgra32);
		bitmap.Render(this);
		int stride = px.Width * 4;
		byte[] pixels = new byte[stride * px.Height];
		bitmap.CopyPixels(pixels, stride, 0);
		BootCover.BlankRect(pixels, px.Width, px.Height, ClockPixelRect(px.Width, px.Height), IsVertical);
		return new BootCover.BarPixels(px, pixels);
	}

	// Empty when the clock is not shown.
	internal Rectangle ClockPixelRect(int width, int height)
	{
		if (!ClockPanel.IsVisible)
		{
			return Rectangle.Empty;
		}
		DpiScale dpi = VisualTreeHelper.GetDpi(this);
		Rect clock = ClockText.TransformToAncestor(this).TransformBounds(new Rect(ClockText.RenderSize));
		Rectangle r = Rectangle.FromLTRB((int)Math.Floor(clock.Left * dpi.DpiScaleX), (int)Math.Floor(clock.Top * dpi.DpiScaleY), (int)Math.Ceiling(clock.Right * dpi.DpiScaleX), (int)Math.Ceiling(clock.Bottom * dpi.DpiScaleY));
		// The text's antialiasing can reach a pixel past the panel; the panel's margin is 12 DIP of plain background.
		if (IsVertical)
		{
			r.Inflate(0, 3);
		}
		else
		{
			r.Inflate(3, 0);
		}
		return Rectangle.Intersect(new Rectangle(0, 0, width, height), r);
	}
}
