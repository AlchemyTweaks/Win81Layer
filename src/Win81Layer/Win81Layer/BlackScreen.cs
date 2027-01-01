#nullable enable

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace Win81Layer;

// Looks at the picture on the screens at the few moments in which it can go wrong: after the start, after the screens or the
// driver changed, after sleep. No clock runs in between. Black on every screen, twice, although the wallpaper is not black and
// nothing fills a screen: then the rescue page comes by itself.
internal static class BlackScreen
{
	private const int Wide = 48, High = 27, Dark = 10;

	private static Timer? _look;

	private static int _again;

	private static bool _evenAlone;

	private static long _openedAt = long.MinValue;

	// A page that came by itself does not come again soon: starting the driver again changes the screens too, which brings the next look.
	private const long NotAgainMs = 3600000L;

	private const uint NobodyMs = 180000u;

	internal static void Start()
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		SystemEvents.DisplaySettingsChanged += delegate { Soon(6000, evenAlone: false); };
		SystemEvents.PowerModeChanged += (_, e) =>
		{
			if (e.Mode == PowerModes.Resume)
			{
				Soon(8000, evenAlone: true);
			}
		};
		Soon(25000, evenAlone: false);
	}

	// evenAlone: also when nobody touched the PC for a while. A screen that was switched off changes the screens as well, and then there is nothing to see.
	private static void Soon(int ms, bool evenAlone)
	{
		_again = 0;
		_evenAlone = evenAlone;
		_look ??= new Timer(delegate { Look(); });
		_look.Change(ms, Timeout.Infinite);
	}

	private static void Look()
	{
		try
		{
			if (ShellClock.Current?.DisplayOff == true || !SettingsStore.FastSnapshot.RescueWatch || !Allowed(Environment.TickCount64, _openedAt, _evenAlone, Idle()) || Busy())
			{
				return;
			}
			List<Rectangle> screens = System.Windows.Forms.Screen.AllScreens.Select(s => s.Bounds).ToList();
			if (screens.Count == 0 || !screens.All(r => IsBlack(Sample(r))))
			{
				_again = 0;
				return;
			}
			if (_again++ == 0)
			{
				_look?.Change(5000, Timeout.Infinite);
				return;
			}
			if (Expected(out string why))
			{
				Logger.Log("Black screen: also black by choice (" + why + ")");
				return;
			}
			Logger.Log("Black screen on " + screens.Count + " screen(s): the rescue page opens");
			_openedAt = Environment.TickCount64;
			Rescue.Open("black");
		}
		catch (Exception ex)
		{
			Logger.Log("Black screen check: " + ex.Message);
		}
	}

	internal static bool Allowed(long now, long openedAt, bool evenAlone, uint idleMs) => (openedAt == long.MinValue || now - openedAt > NotAgainMs) && (evenAlone || idleMs < NobodyMs);

	private static uint Idle()
	{
		LASTINPUTINFO i = new LASTINPUTINFO { cbSize = 8 };
		return GetLastInputInfo(ref i) ? unchecked((uint)Environment.TickCount - i.dwTime) : 0u;
	}

	// Locked, a question of Windows for a password, or a game, a film or a show that fills the screen.
	private static bool Busy()
	{
		nint desk = OpenInputDesktop(0, false, 1);
		if (desk == 0)
		{
			return true;
		}
		try
		{
			char[] name = new char[64];
			if (!GetUserObjectInformationW(desk, 2, name, 128, out _) || !new string(name).TrimEnd('\0').Equals("Default", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		finally
		{
			CloseDesktop(desk);
		}
		return SHQueryUserNotificationState(out int state) == 0 && state is 1 or 2 or 3 or 4;
	}

	// A desktop that is black because the user made it so.
	private static bool Expected(out string why)
	{
		if (DarkRest.Visuals)
		{
			why = "dark rest";
			return true;
		}
		if (GetShellWindow() == 0)
		{
			why = "";
			return false;   // no desktop at all: whatever the wallpaper is, this is not meant to be
		}
		string? path = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", null) as string;
		if (string.IsNullOrEmpty(path) || !File.Exists(path))
		{
			why = "no wallpaper";
			return true;
		}
		using Bitmap small = new Bitmap(Wide, High);
		using (Image whole = Image.FromFile(path))
		using (Graphics g = Graphics.FromImage(small))
		{
			g.DrawImage(whole, 0, 0, Wide, High);
		}
		int brightest = 0;
		for (int y = 0; y < High; y++)
		{
			for (int x = 0; x < Wide; x++)
			{
				Color c = small.GetPixel(x, y);
				brightest = Math.Max(brightest, Math.Max(c.R, Math.Max(c.G, c.B)));
			}
		}
		why = "a black wallpaper";
		return brightest < 40;
	}

	internal static bool IsBlack(byte[] bgra)
	{
		for (int i = 0; i < bgra.Length; i += 4)
		{
			if (bgra[i] > Dark || bgra[i + 1] > Dark || bgra[i + 2] > Dark)
			{
				return false;
			}
		}
		return bgra.Length > 0;
	}

	// The screen made small, each of its points the average of many.
	internal static byte[] Sample(Rectangle screen)
	{
		using Bitmap b = new Bitmap(Wide, High, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
		using (Graphics g = Graphics.FromImage(b))
		{
			nint to = g.GetHdc(), from = GetDC(0);
			try
			{
				SetStretchBltMode(to, 4);
				if (!StretchBlt(to, 0, 0, Wide, High, from, screen.X, screen.Y, screen.Width, screen.Height, 0x00CC0020))
				{
					return Array.Empty<byte>();
				}
			}
			finally
			{
				ReleaseDC(0, from);
				g.ReleaseHdc(to);
			}
		}
		System.Drawing.Imaging.BitmapData d = b.LockBits(new Rectangle(0, 0, Wide, High), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
		try
		{
			byte[] all = new byte[Wide * High * 4];
			Marshal.Copy(d.Scan0, all, 0, all.Length);
			return all;
		}
		finally
		{
			b.UnlockBits(d);
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct LASTINPUTINFO { public uint cbSize, dwTime; }

	[DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

	[DllImport("user32.dll")] private static extern nint GetShellWindow();

	[DllImport("user32.dll")] private static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);

	[DllImport("user32.dll")] private static extern bool CloseDesktop(nint desk);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetUserObjectInformationW(nint obj, int index, char[] info, int length, out int needed);

	[DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);

	[DllImport("user32.dll")] private static extern nint GetDC(nint w);

	[DllImport("user32.dll")] private static extern int ReleaseDC(nint w, nint dc);

	[DllImport("gdi32.dll")] private static extern int SetStretchBltMode(nint dc, int mode);

	[DllImport("gdi32.dll")] private static extern bool StretchBlt(nint to, int x, int y, int w, int h, nint from, int x1, int y1, int w1, int h1, uint op);
}
