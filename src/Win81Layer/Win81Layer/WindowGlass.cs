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

	// Windows itself moves a window that opens, closes, or goes down to the bar and comes back, but only one that has a title bar.
	// Ours draw their own, so they only say they have one; WindowChrome keeps it from being seen.
	internal static void Moves(nint window)
	{
		if (window == 0 || !Bloom.On)
		{
			return;
		}
		int style = GetWindowLong(window, -16);
		SetWindowLong(window, -16, (style | 0x00C00000) & ~0x00080000);   // (and no menu of its own: Windows would draw its three buttons under the glass)
		SetWindowPos(window, 0, 0, 0, 0, 0, 0x0037);
	}

	internal static bool IsDark(Color c) => GlassBack.Light(c.R, c.G, c.B) < 0.3;

	// (the page of a window, where one reads, keeps more of its own colour than its side)
	private static byte Share(bool dark, bool clear, bool page) => (byte)((dark ? clear ? 0x98 : 0xB0 : clear ? 0xA6 : 0xC4) + (page ? 0x16 : 0));

	// Whole windows of glass and not only their side: with the Mac's look.
	internal static bool Whole => On && (Qa || SettingsStore.FastSnapshot is AppSettings s && TaskbarWindow.WantsMenuBar(s));

	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, System.Runtime.CompilerServices.StrongBox<bool>> Floats = new();

	// A panel of ours that never becomes the active window (previews, the places for windows): glass from edge to edge.
	// Called each time it is about to show; answers with what its background has to be.
	internal static Brush Float(Window w, Color body, Brush text)
	{
		if (!On)
		{
			SolidColorBrush plain = new SolidColorBrush(body);
			plain.Freeze();
			return plain;
		}
		bool dark = IsDark(body);
		if (System.Windows.Shell.WindowChrome.GetWindowChrome(w) == null)
		{
			System.Windows.Shell.WindowChrome.SetWindowChrome(w, new System.Windows.Shell.WindowChrome { CaptionHeight = 0.0, ResizeBorderThickness = default, GlassFrameThickness = Frame(true), CornerRadius = default, UseAeroCaptionButtons = false });
			nint handle = new WindowInteropHelper(w).Handle;
			if (handle != 0)
			{
				Put(handle, dark);
			}
			else
			{
				w.SourceInitialized += delegate { Put(new WindowInteropHelper(w).Handle, dark); };
			}
			w.IsVisibleChanged += delegate
			{
				if (w.IsVisible)
				{
					w.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, (Action)(() => LooksActive(new WindowInteropHelper(w).Handle)));
				}
			};
		}
		else if (Floats.TryGetValue(w, out System.Runtime.CompilerServices.StrongBox<bool>? was) && was.Value != dark)
		{
			Put(new WindowInteropHelper(w).Handle, dark);   // (Windows went from dark to light or back since it was last shown)
		}
		Floats.GetOrCreateValue(w).Value = dark;
		return Tint(body, text);
	}

	// The window's own colour over the glass, made darker (or lighter, in a light window) until this text can be read at 4.5:1
	// over a white page behind it ("Light glass" 3.7:1). What Windows makes of a white page is a grey of 150, of a black one 134.
	internal static Brush Tint(Color c, Brush text, bool page = false)
	{
		bool clear = GlassBack.Kind == GlassBack.ClearId;
		if (text is SolidColorBrush { Color: { A: 0xFF } ink })
		{
			bool dark = IsDark(c);
			double share = Share(dark, clear, page) / 255.0, behind = (1.0 - share) * (dark ? 150.0 : 134.0), of = GlassBack.Light(ink.R, ink.G, ink.B);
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
		byte a = Share(IsDark(c), clear, page);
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
