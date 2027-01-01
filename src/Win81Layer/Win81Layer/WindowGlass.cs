#nullable enable

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Win81Layer;

// Live glass behind the side of our own windows. Windows' compositor makes it on the graphics card (Windows 11 22H2 and later)
// and makes it again only when something behind the window changes, so it costs the shell nothing: the window leaves a part of
// itself see-through, with a tint strong enough for its text to be read over a white page. On battery saver or with Windows'
// transparency effects off, Windows shows a plain colour there by itself. It would do so behind every other window too; ours
// keep their glass there (Stay), unless the user wants it only in front.
internal static class WindowGlass
{
	// The tests, which never show glass otherwise.
	internal static bool Qa;

	internal static bool On => Qa || GlassBack.On && SettingsStore.FastSnapshot.WindowGlassWhen != OffId && !ToolRun.Testing && !Lite.On && Environment.OSVersion.Version.Build >= 22621;

	internal const string FrontId = "Front", OffId = "Off";

	// ----- glass behind other windows as well

	private static readonly System.Collections.Generic.Dictionary<nint, HwndSourceHook> Kept = new System.Collections.Generic.Dictionary<nint, HwndSourceHook>();

	private static bool Always => SettingsStore.FastSnapshot.WindowGlassWhen != FrontId && !Slipstream.Resting;

	// Windows draws the glass of a window that looks active. When ours is no longer the active one it is told to go on looking
	// so; nothing else about being active changes, and the window itself knows it is not.
	private static nint Stay(nint window, int what, nint w, nint l, ref bool handled)
	{
		if (what == 0x86 && w == 0 && Always)
		{
			handled = true;
			DefWindowProcW(window, 0x86, 1, -1);
			return 1;
		}
		if (what == 0x82)
		{
			Kept.Remove(window);
		}
		return 0;
	}

	// Another choice, a game began or ended: the windows that are not in front take their glass back or let it go.
	internal static void Follow()
	{
		nint front = GetForegroundWindow();
		foreach (nint h in new System.Collections.Generic.List<nint>(Kept.Keys))
		{
			if (h != front)
			{
				SendMessageW(h, 0x86, Always ? 1 : 0, -1);
			}
		}
	}

	internal static bool QaLooksActive(nint window)
	{
		WindowInfo i = new WindowInfo { Size = Marshal.SizeOf<WindowInfo>() };
		return GetWindowInfo(window, ref i) && (i.Status & 1) != 0;
	}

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
			if (on && !Kept.ContainsKey(window) && HwndSource.FromHwnd(window) is HwndSource source)
			{
				source.AddHook(Kept[window] = Stay);   // (the last one added is asked first: before WindowChrome's)
			}
			else if (!on && Kept.Remove(window, out HwndSourceHook? hook))
			{
				HwndSource.FromHwnd(window)?.RemoveHook(hook);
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

	// (the page of a window, where one reads, keeps more of its own colour than its side). A Mac's window is glass one looks through:
	// far less colour, and lighter soft letters instead (HubPalette).
	private static byte Share(bool dark, bool clear, bool page, bool airy) => airy
		? (byte)(dark ? page ? clear ? 0x4C : 0x68 : clear ? 0x38 : 0x52 : page ? clear ? 0x62 : 0x88 : clear ? 0x4E : 0x6C)
		: (byte)((dark ? clear ? 0x98 : 0xB0 : clear ? 0xA6 : 0xC4) + (page ? 0x16 : 0));

	internal static bool Airy => Whole && !DarkRest.Visuals && !SystemParameters.HighContrast;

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
	// over a white page behind it ("Light glass" 3.7:1; on a Mac's window the soft text, which is what callers ask for, 3.1:1, and
	// with that the text itself more than 4.5:1). What Windows makes of a white page is a grey of 150, of a black one 134.
	internal static Brush Tint(Color c, Brush text, bool page = false)
	{
		SolidColorBrush b = new SolidColorBrush(Laid(c, text is SolidColorBrush { Color: { A: 0xFF } ink } ? ink : null, GlassBack.Kind == GlassBack.ClearId, page, Airy, MacTokens.Now.New));
		b.Freeze();
		return b;
	}

	internal static Color Laid(Color c, Color? text, bool clear, bool page, bool airy, bool fresh)
	{
		if (text is Color ink)
		{
			bool dark = IsDark(c);
			byte laid = Share(dark, clear, page, airy);
			double of = GlassBack.Light(ink.R, ink.G, ink.B);
			for (int i = 0; i < (fresh ? 120 : 40); i++)
			{
				double share = laid / 255.0, behind = (1.0 - share) * (dark ? 150.0 : 134.0), under = GlassBack.Light(c.R * share + behind, c.G * share + behind, c.B * share + behind);
				if ((Math.Max(under, of) + 0.05) / (Math.Min(under, of) + 0.05) >= (fresh ? 4.5 : airy ? 3.1 : clear ? 3.7 : 4.5))
				{
					break;
				}
				if (fresh && i >= 8)
				{
					// (the new design of the macOS style: 4.5:1 for every letter, and more of the colour for it instead of a black one)
					laid = (byte)Math.Min(0xFF, laid + 2);
					continue;
				}
				c = dark ? Color.FromRgb((byte)(c.R * 0.94), (byte)(c.G * 0.94), (byte)(c.B * 0.94)) : Color.FromRgb((byte)(c.R + (255 - c.R + 9) / 10), (byte)(c.G + (255 - c.G + 9) / 10), (byte)(c.B + (255 - c.B + 9) / 10));
			}
			return Color.FromArgb(laid, c.R, c.G, c.B);
		}
		return Color.FromArgb(Share(IsDark(c), clear, page, airy), c.R, c.G, c.B);
	}

	// Glass over a dark wallpaper has nothing to show, so it carries a light of its own: from above, gone where the files begin
	// (the part that scrolls is drawn again with every picture and stays plain).
	internal static Brush Light(bool dark, double tall)
	{
		LinearGradientBrush g = new LinearGradientBrush { StartPoint = new Point(0.0, 0.0), EndPoint = new Point(0.0, tall), MappingMode = BrushMappingMode.Absolute };
		foreach ((double at, byte a) in dark ? new (double, byte)[] { (0.0, 0x26), (0.30, 0x12), (1.0, 0x00) } : new (double, byte)[] { (0.0, 0x70), (0.35, 0x38), (1.0, 0x00) })
		{
			g.GradientStops.Add(new GradientStop(Color.FromArgb(a, 0xFF, 0xFF, 0xFF), at));
		}
		g.Freeze();
		return g;
	}

	// For a window that never becomes the active one: Windows shows its glass only behind a window that looks active.
	internal static void LooksActive(nint window) => SendMessageW(window, 0x86, 1, -1);

	[StructLayout(LayoutKind.Sequential)]
	private struct WindowInfo
	{
		internal int Size, L, T, R, B, Cl, Ct, Cr, Cb, Style, Ex, Status;
		internal uint BorderX, BorderY;
		internal ushort Kind, Version;
	}

	[DllImport("user32.dll")]
	private static extern bool GetWindowInfo(nint window, ref WindowInfo info);

	[DllImport("user32.dll")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")]
	private static extern nint DefWindowProcW(nint window, uint what, nint w, nint l);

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
