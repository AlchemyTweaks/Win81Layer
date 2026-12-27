#nullable enable

using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Win81Layer;

// How large the launcher's pointers are: one of four sizes, or the one that suits the main screen. Windows loads every
// pointer at one base size (32 at least, more on a scaled screen by itself). A set of the user's own often fills its 32
// pixels, so the smaller sizes are made by drawing a set smaller inside them; what 32 cannot hold raises the base size.
internal static class PointerSize
{
	internal const string Auto = "", Small = "Small", Medium = "Medium", Large = "Large", ExtraLarge = "ExtraLarge";

	internal static readonly string[] Ids = { Auto, Small, Medium, Large, ExtraLarge };

	private const int Normal = 32;

	internal static string Now(AppSettings s)
	{
		string chosen = Array.Find(Ids, id => id == s.PointerSize) ?? Auto;
		if (chosen != Auto)
		{
			return chosen;
		}
		(int height, double scale) = MainScreen();
		return ForScreen(height, scale);
	}

	// By how much of the desktop fits: a 4K screen at 100 % needs a larger pointer, one at 200 % gets it from Windows.
	internal static string ForScreen(int height, double scale)
	{
		double seen = height / Math.Max(1.0, scale);
		return seen <= 1200.0 ? Medium : seen <= 1700.0 ? Large : ExtraLarge;
	}

	// The part of its picture a set is drawn at: the launcher's own are drawn at the medium size as they are.
	internal static double Share(string palette) => (Now(SettingsStore.Current), PointerSets.IsSet(palette)) switch
	{
		(Small, true) => 0.6875,
		(Medium, true) => 0.78,
		(Small, false) => 0.8,
		_ => 1.0
	};

	internal static int BaseFor(PointerTarget target, string size)
	{
		if (target.Kind == PointerKind.Windows)
		{
			return Normal;
		}
		bool own = PointerSets.IsSet(target.Palette);
		return size switch { Large => own ? Normal : 48, ExtraLarge => own ? 48 : 64, _ => Normal };
	}

	// What to do about Windows' base size: 0 = leave it. One the user has chosen in Windows is never touched.
	internal static int Change(int now, int ours, int want) => now == want || (now != Normal && now != ours) ? 0 : want;

	// Worker thread, inside the pointer change. What comes back undoes it, for a change of pointers that fails.
	internal static Action? FitBase(PointerTarget target, AppSettings s)
	{
		try
		{
			using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Cursors", writable: true);
			if (key == null)
			{
				return null;
			}
			int now = key.GetValue("CursorBaseSize") is int n && n >= Normal ? n : Normal;
			int to = Change(now, s.PointerBase, BaseFor(target, Now(s)));
			if (to == 0)
			{
				return null;
			}
			int ours = s.PointerBase;
			Set(key, now, to, to == Normal ? 0 : to);
			return delegate
			{
				using RegistryKey? again = Registry.CurrentUser.OpenSubKey(@"Control Panel\Cursors", writable: true);
				if (again != null)
				{
					Set(again, to, now, ours);
				}
			};
		}
		catch (Exception ex)
		{
			Logger.Log("Pointers: the size could not be set: " + ex.Message);
			return null;
		}
	}

	private static void Set(RegistryKey key, int now, int to, int ours)
	{
		SettingsStore.Update(delegate(AppSettings x) { x.PointerBase = ours; });
		key.SetValue("CursorBaseSize", to, RegistryValueKind.DWord);
		bool told = SystemParametersInfo(0x2029u, 0u, to, 0u);   // the message Windows' own size slider sends
		Logger.Log($"Pointers: base size {now} -> {to}{(told ? "" : ", shown after the next sign-in")}");
	}

	private static string _shown = "";

	// Another screen or resolution. (The first call only remembers.)
	internal static void ScreensChanged()
	{
		AppSettings s = SettingsStore.Current;
		string now = Now(s), before = _shown;
		_shown = now;
		if (before.Length > 0 && before != now && s.PointerSize.Length == 0 && PointerScheme.Choice(s) != PointerScheme.WindowsChoice)
		{
			Logger.Log($"Pointers: the main screen now suits {now} pointers");
			PointerScheme.ApplyAsync("screen");
		}
	}

	private static (int Height, double Scale) MainScreen()
	{
		nint monitor = MonitorFromPoint(0L, 1u);
		uint dpi = GetDpiForMonitor(monitor, 0, out uint x, out _) == 0 && x > 0u ? x : 96u;
		return (System.Windows.Forms.Screen.PrimaryScreen?.Bounds.Height ?? 1080, dpi / 96.0);
	}

	[DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] private static extern bool SystemParametersInfo(uint what, uint param, nint value, uint save);
	[DllImport("user32.dll")] private static extern nint MonitorFromPoint(long at, uint flags);
	[DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int kind, out uint x, out uint y);
}
