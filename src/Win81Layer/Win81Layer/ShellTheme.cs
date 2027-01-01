using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Win81Layer;

// Single source of truth for the shell's light/dark state. Windows exposes it as HKCU\...\Personalize\AppsUseLightTheme
// (1 = light, 0 = dark). Before this existed the value was read independently in three places with no shared cache and
// no change signal; every reader now delegates here. On a theme flip we (a) recompute the semantic brush tokens that
// every DynamicResource-based template consumes, so open windows repaint with zero re-instantiation, and (b) rebuild
// the code-built context-menu palette. Code-behind surfaces that hold frozen brushes subscribe to Changed.
public static class ShellTheme
{
	private static readonly object Gate = new object();
	private static bool? _isDark;
	private static bool _initialized;
	// Set by ForceForTest: a render harness pinned the state, so registry-driven refreshes leave it alone.
	private static bool _forcedForTest;

	// Frozen brush cache for code-behind consumers (File Browser, Win7 Start, PC Settings), rebuilt on Invalidate.
	private static Dictionary<string, SolidColorBrush>? _brushes;

	public static event EventHandler? Changed;

	public static bool IsDark
	{
		get
		{
			lock (Gate)
			{
				if (!_isDark.HasValue) _isDark = ReadIsDarkFromRegistry();
				return _isDark.Value;
			}
		}
	}

	public static bool IsLight => !IsDark;

	// Idempotent. Arms the OS preference hook and paints the initial tokens. Call once from App.OnStartup.
	public static void Initialize()
	{
		lock (Gate)
		{
			if (_initialized) return;
			_initialized = true;
		}
		try { SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged; } catch { }
	}

	private static void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
	{
		// Don't filter by category: Windows raises this under different categories across versions when the app
		// theme flips. Re-reading the registry is cheap and the equality guard below skips all unrelated changes,
		// so we never do work unless dark/light actually toggled.
		if (_forcedForTest) return;   // a render harness pinned light/dark for this process
		bool before;
		lock (Gate) { before = _isDark ?? ReadIsDarkFromRegistry(); }
		bool now = ReadIsDarkFromRegistry();
		if (now == before) return;   // an unrelated preference change, not a light/dark flip
		Invalidate();
		Dispatcher? d = Application.Current?.Dispatcher;
		if (d != null && !d.HasShutdownStarted)
			d.BeginInvoke((Action)(() => { ApplyResourceTokens(); RaiseChanged(); }));
		else { ApplyResourceTokens(); RaiseChanged(); }
	}

	// Drop the cached state so the next read re-hits the registry; also rebuild the code-built menu palette.
	public static void Invalidate()
	{
		lock (Gate) { _isDark = null; _brushes = null; }
		try { TaskbarContextMenu.InvalidateTheme(); } catch { }
	}

	// The wired in-app flip. Belt-and-suspenders: repaint directly instead of trusting the WM_SETTINGCHANGE round-trip.
	public static void Toggle() => Set(!IsDark);

	// Windows' own light or dark, for its programs and for the shell.
	public static void Set(bool dark)
	{
		if (SettingsStore.ReadOnlyDiagnostics || dark == IsDark)
		{
			return;
		}
		try
		{
			int val = dark ? 0 : 1;
			using (RegistryKey k = Registry.CurrentUser.CreateSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize"))
			{
				k.SetValue("AppsUseLightTheme", val, RegistryValueKind.DWord);
				k.SetValue("SystemUsesLightTheme", val, RegistryValueKind.DWord);
			}
			BroadcastSettingChange("ImmersiveColorSet");
		}
		catch (Exception ex)
		{
			Logger.Log("ShellTheme.Set failed: " + ex.Message);
		}
		Invalidate();
		ApplyResourceTokens();
		RaiseChanged();
	}

	// Render harnesses only (e.g. --win7starttest): pin light/dark for THIS process without touching the registry.
	internal static void ForceForTest(bool dark)
	{
		lock (Gate) { _isDark = dark; _brushes = null; _forcedForTest = true; }
		try { TaskbarContextMenu.InvalidateTheme(); } catch { }
		ApplyResourceTokens();
		RaiseChanged();
	}

	// Re-reads light/dark right away (after the seasonal engine changed it) instead of waiting for the
	// WM_SETTINGCHANGE round-trip. Does nothing when the value did not change or a harness pinned it. UI thread.
	public static void Refresh()
	{
		if (_forcedForTest) return;
		bool before;
		lock (Gate) { before = _isDark ?? ReadIsDarkFromRegistry(); }
		if (ReadIsDarkFromRegistry() == before) return;
		Invalidate();
		ApplyResourceTokens();
		RaiseChanged();
	}

	// Set while the Dark rest overlay is applied at Application scope.
	private static bool _restApplied;

	// After Dark rest turned on or off (or High Contrast changed while it is on): writes or removes the Dark rest control
	// family at Application scope, rebuilds the code-built menu palette and the code-behind brushes, and tells the
	// subscribers. Does nothing when the state did not change. Light/dark itself is not re-read. UI thread.
	public static void SyncRest(bool force = false)
	{
		bool now = DarkRest.Visuals;
		if (now == _restApplied && !force) return;
		_restApplied = now;
		lock (Gate) { _brushes = null; }
		try { TaskbarContextMenu.InvalidateTheme(); } catch { }
		ApplyResourceTokens();
		RaiseChanged();
	}

	private static void RaiseChanged()
	{
		try { Changed?.Invoke(null, EventArgs.Empty); } catch (Exception ex) { Logger.Log("ShellTheme.Changed handler failed: " + ex.Message); }
	}

	private static bool ReadIsDarkFromRegistry()
	{
		try
		{
			using RegistryKey? k = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize");
			return (k?.GetValue("AppsUseLightTheme") as int?) == 0;
		}
		catch { return false; }   // default to light, mirroring the readers this replaces
	}

	// ---- semantic token table -------------------------------------------------------------------------------------
	// Keys mirror the light defaults declared in Themes/Metro81.Controls.xaml plus Win81Menu.xaml's menu palette.
	// LIGHT values are kept byte-identical to today so nothing changes in light mode. DARK values are a design choice
	// (Windows 8.1 shipped no dark menu/controls) chosen to match Windows 11's dark chrome and stay legible.
	private static readonly (string Key, string Light, string Dark)[] Tokens =
	{
		// generic surfaces / ink
		("Metro81.Surface",          "#FFFFFF", "#1F1F1F"),
		("Metro81.Ink",              "#000000", "#FFFFFF"),
		("Metro81.Ink2",             "#5A5A5A", "#B4B4B4"),
		("Metro81.Border",           "#A6A6A6", "#3F3F3F"),
		("Metro81.DisabledInk",      "#707070", "#909090"),
		("Metro81.DisabledSurface",  "#E5E5E5", "#2A2A2A"),
		("Metro81.FieldBorder",      "#767676", "#6A6A6A"),
		("Metro81.HoverSurface",     "#DEDEDE", "#3F3F3F"),
		("Metro81.PressedSurface",   "#CCCCCC", "#4A4A4A"),
		("Metro81.Separator",        "#C8C8C8", "#3F3F3F"),
		("Metro81.SubtleBorder",     "#CCCCCC", "#3F3F3F"),
		("Metro81.GlyphBorder",      "#333333", "#B0B0B0"),
		("Metro81.ControlFill",      "#D3D3D3", "#3A3A3A"),
		("Metro81.ControlFillHover", "#BEBEBE", "#4A4A4A"),
		("Metro81.ControlFillBorder","#808080", "#6A6A6A"),
		("Metro81.ToggleTrack",      "#B0B0B0", "#5A5A5A"),
		("Metro81.ToggleThumb",      "#000000", "#F2F2F2"),
		("Metro81.ToggleThumbOn",    "#000000", "#F2F2F2"),
		// the round switch of the Mac manner
		("Metro81.SwitchOff",        "#CFCFD4", "#5A5A5E"),
		("Metro81.SwitchKnob",       "#FFFFFF", "#FFFFFF"),
		("Metro81.SliderThumbFill",  "#000000", "#F2F2F2"),
		// the Metro slider's empty track (the same values as Metro81.Border, so nothing changes outside Dark rest)
		("Metro81.SliderTrack",      "#A6A6A6", "#3F3F3F"),
		// the progress track and the tooltip (the same values as Metro81.HoverSurface, Metro81.Surface and
		// Metro81.FieldBorder, so nothing changes outside Dark rest)
		("Metro81.ProgressTrack",    "#DEDEDE", "#3F3F3F"),
		("Metro81.TooltipSurface",   "#FFFFFF", "#1F1F1F"),
		("Metro81.TooltipBorder",    "#767676", "#6A6A6A"),
		// menu surfaces (default WPF menus; the code-built shell menus use the parallel M.* palette in GetThemePalette)
		("Metro81.MenuSurface",      "#FFFFFF", "#2B2B2B"),
		("Metro81.MenuBorder",       "#000000", "#5A5A5A"),
		("Metro81.MenuHover",        "#DEDEDE", "#3F3F3F"),
		// keyboard-highlight row inverts in BOTH themes (dark bar/white text in light; white bar/dark text in dark)
		("Metro81.HighlightSurface", "#000000", "#FFFFFF"),
		("Metro81.HighlightInk",     "#FFFFFF", "#000000"),
		("Metro81.HighlightGesture", "#C8C8C8", "#3A3A3A"),
		// the shortcut column of a menu: 6.2:1 / 6.1:1 on the menu, 4.6:1 / 4.5:1 on the hover row
		("Metro81.MenuGesture",      "#616161", "#AAAAAA"),
		// scrollbar set follows the theme (the always-dark identity surfaces use Metro81.ScrollBarDark explicitly)
		("Metro81.ScrollTrackBrush",         "#DEDEDE", "#1A1A1A"),
		("Metro81.ScrollThumbBrush",         "#000000", "#8A8A8A"),
		("Metro81.ScrollThumbHoverBrush",    "#333333", "#9A9A9A"),
		("Metro81.ScrollThumbPressedBrush",  "#666666", "#B0B0B0"),
		("Metro81.ScrollButtonBrush",        "#DEDEDE", "#1A1A1A"),
		("Metro81.ScrollButtonHoverBrush",   "#C8C8C8", "#333333"),
		("Metro81.ScrollButtonPressedBrush", "#B0B0B0", "#4A4A4A"),
		("Metro81.ScrollGlyphBrush",         "#000000", "#FFFFFF"),
	};

	// Writes the current-theme color into each token at Application scope. Because every template consumes these via
	// {DynamicResource}, all open instances repaint instantly with no per-window subscription (WPF re-resolves).
	// While Dark rest is applied (SyncRest), its black control family is written on top (DarkRestPalette.WriteAppResources);
	// otherwise whatever that overlay replaced is put back (nothing to do when it never ran). The Dark rest state is the
	// one SyncRest last saw, so this never reads the settings itself (it also runs before they are loaded).
	public static void ApplyResourceTokens()
	{
		Application? app = Application.Current;
		if (app == null) return;
		void Do()
		{
			WriteTokens(app.Resources, IsDark);
			if (_restApplied) DarkRestPalette.WriteAppResources(app.Resources);
			else DarkRestPalette.RemoveAppResources(app.Resources);
		}
		Dispatcher d = app.Dispatcher;
		if (d.CheckAccess()) Do();
		else d.Invoke(Do);
	}

	// Writes the light or dark value of every token into target. Dark rest also writes the dark set into a window's own
	// resources, so that window stays dark even if Windows is switched back to light meanwhile.
	internal static void WriteTokens(ResourceDictionary target, bool dark)
	{
		foreach (var (key, light, darkHex) in Tokens)
		{
			try
			{
				SolidColorBrush b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? darkHex : light));
				b.Freeze();
				target[key] = b;
			}
			catch { }
		}
		// the menu border: 2 in light (the authentic 8.1 Content Menu), 1 in dark (Dark rest writes its own 1)
		target["Metro81.MenuBorderThickness"] = dark ? MenuBorderDark : MenuBorderLight;
		target["Metro81.SliderKnob"] = !dark && Look.Premium && !SystemParameters.HighContrast ? Brushes.White : Brushes.Transparent;
		if (!dark && Look.Premium && !SystemParameters.HighContrast)
		{
			target["Metro81.ToggleThumbOn"] = Brushes.White;
		}
	}

	private static readonly object MenuBorderLight = new Thickness(2.0);

	private static readonly object MenuBorderDark = new Thickness(1.0);

	// Removes the tokens WriteTokens put into target, so its lookups fall back to the application values again.
	internal static void RemoveTokens(ResourceDictionary target)
	{
		foreach (var (key, _, _) in Tokens)
		{
			try { target.Remove(key); } catch { }
		}
		try { target.Remove("Metro81.MenuBorderThickness"); target.Remove("Metro81.SliderKnob"); } catch { }
	}

	// ---- code-behind brush accessors (for surfaces that build brushes in code, not via XAML resources) -------------
	private static SolidColorBrush Brush(string lightHex, string darkHex)
	{
		lock (Gate)
		{
			_brushes ??= new Dictionary<string, SolidColorBrush>(StringComparer.Ordinal);
			string hex = IsDark ? darkHex : lightHex;
			string cacheKey = hex;
			if (_brushes.TryGetValue(cacheKey, out SolidColorBrush? cached)) return cached;
			SolidColorBrush b;
			try { b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
			catch { b = new SolidColorBrush(IsDark ? Colors.Black : Colors.White); }
			b.Freeze();
			_brushes[cacheKey] = b;
			return b;
		}
	}

	// Dark rest returns its black family instead (the light/dark values come back with it off).
	public static Brush Surface => DarkRest.Visuals ? DarkRestPalette.ShellSurface : Brush("#FFFFFF", "#1F1F1F");
	public static Brush Ink => DarkRest.Visuals ? DarkRestPalette.Ink : Brush("#000000", "#FFFFFF");
	public static Brush Ink2 => DarkRest.Visuals ? DarkRestPalette.Ink2 : Brush("#5A5A5A", "#B4B4B4");
	public static Brush FieldSurface => DarkRest.Visuals ? DarkRestPalette.Field : Brush("#FFFFFF", "#2A2A2A");
	public static Brush Hover => DarkRest.Visuals ? DarkRestPalette.Hover : Brush("#DEDEDE", "#3F3F3F");
	public static Brush Separator => DarkRest.Visuals ? DarkRestPalette.Separator : Brush("#CFD8E3", "#3F3F3F");
	public static Brush Border => DarkRest.Visuals ? DarkRestPalette.ShellBorder : Brush("#A6A6A6", "#3F3F3F");

	[DllImport("user32.dll", CharSet = CharSet.Auto)]
	private static extern nint SendMessageTimeout(nint hWnd, uint msg, nint wParam, string lParam, uint flags, uint timeout, out nint result);

	// The broadcast Windows Settings sends after a light/dark change, so other apps repaint.
	internal static void BroadcastImmersiveColorSet()
	{
		BroadcastSettingChange("ImmersiveColorSet");
	}

	private static void BroadcastSettingChange(string section)
	{
		System.Threading.Tasks.Task.Run(delegate
		{
			try { SendMessageTimeout((nint)65535, 26u, nint.Zero, section, 2u, 200u, out _); } catch { }
		});
	}
}
