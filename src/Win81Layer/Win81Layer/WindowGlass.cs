#nullable enable

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Win81Layer;

// Live glass behind the side of our own windows. Windows' compositor makes it on the graphics card (Windows 11 22H2 and later)
// and makes it again only when something behind the window changes, so it costs the shell nothing: the window leaves a part of
// itself see-through, with a tint strong enough for its text to be read over a white page. Behind another window, on battery
// saver or with Windows' transparency effects off, Windows shows a plain colour there by itself.
internal static class WindowGlass
{
	// The tests, which never show glass otherwise.
	internal static bool Qa;

	internal static bool On => Qa || GlassBack.On && !SettingsStore.ReadOnlyDiagnostics && !Lite.On && Environment.OSVersion.Version.Build >= 22621;

	// What the window's frame has to be made with.
	internal static Thickness Frame(bool on) => on ? new Thickness(-1.0) : new Thickness(0.0, 0.0, 0.0, Look.Premium ? 1.0 : 0.0);

	// Once the window has its handle, and again when its colours change.
	internal static void Put(nint window, bool dark, bool on = true)
	{
		if (window == 0)
		{
			return;
		}
		try
		{
			if (HwndSource.FromHwnd(window)?.CompositionTarget is HwndTarget target)
			{
				target.BackgroundColor = Colors.Transparent;
			}
			int style = GetWindowLong(window, -16);
			if (on && (style & 0x00040000) == 0)
			{
				// (no glass for a window without a sizing frame; WindowChrome keeps it from being seen or used)
				SetWindowLong(window, -16, style | 0x00040000);
				SetWindowPos(window, 0, 0, 0, 0, 0, 0x0037);
			}
			int d = dark ? 1 : 0, kind = on ? 3 : 1;   // DWMSBT_TRANSIENTWINDOW: the one that blurs what is behind the window; 1: none
			DwmSetWindowAttribute(window, 20, ref d, sizeof(int));
			DwmSetWindowAttribute(window, 38, ref kind, sizeof(int));
		}
		catch (Exception ex)
		{
			Logger.Log("Window glass: " + ex.Message);
		}
	}

	internal static bool IsDark(Color c) => GlassBack.Light(c.R, c.G, c.B) < 0.3;

	// The window's own colour over the glass, made darker (or lighter, in a light window) until this text can be read at 4.5:1
	// over a white page behind it ("Light glass" 3.7:1). What Windows makes of a white page is a grey of 150, of a black one 134.
	internal static Brush Tint(Color c, Brush text)
	{
		bool clear = GlassBack.Kind == GlassBack.ClearId;
		if (text is SolidColorBrush { Color: { A: 0xFF } ink })
		{
			bool dark = IsDark(c);
			double share = (dark ? clear ? 0x98 : 0xB0 : clear ? 0xA6 : 0xC4) / 255.0, behind = (1.0 - share) * (dark ? 150.0 : 134.0), of = GlassBack.Light(ink.R, ink.G, ink.B);
			for (int i = 0; i < 40; i++)
			{
				double under = GlassBack.Light(c.R * share + behind, c.G * share + behind, c.B * share + behind);
				if ((Math.Max(under, of) + 0.05) / (Math.Min(under, of) + 0.05) >= (clear ? 3.7 : 4.5))
				{
					break;
				}
				c = dark ? Color.FromRgb((byte)(c.R * 0.94), (byte)(c.G * 0.94), (byte)(c.B * 0.94)) : Color.FromRgb((byte)(c.R + (255 - c.R + 9) / 10), (byte)(c.G + (255 - c.G + 9) / 10), (byte)(c.B + (255 - c.B + 9) / 10));
			}
		}
		byte a = IsDark(c) ? (byte)(clear ? 0x98 : 0xB0) : (byte)(clear ? 0xA6 : 0xC4);
		SolidColorBrush b = new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B));
		b.Freeze();
		return b;
	}

	// For a window that never becomes the active one: Windows shows its glass only behind a window that looks active.
	internal static void LooksActive(nint window) => SendMessageW(window, 0x86, 1, -1);

	[DllImport("user32.dll")]
	private static extern nint SendMessageW(nint window, uint what, nint w, nint l);

	[DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
	private static extern int GetWindowLong(nint window, int which);

	[DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
	private static extern int SetWindowLong(nint window, int which, int value);

	[DllImport("user32.dll")]
	private static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);

	[DllImport("dwmapi.dll")]
	private static extern int DwmSetWindowAttribute(nint window, int what, ref int value, int size);
}
