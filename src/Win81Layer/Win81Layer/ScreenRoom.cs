#nullable enable

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;

namespace Win81Layer;

// A maximized window gets the whole screen while the two bars of the macOS style step aside for it: one bar is left, its
// own. The uppermost large window of a screen decides: over a maximized one the bars go, beside halves of the screen they stay.
internal static class ScreenRoom
{
	private struct Edges
	{
		public int Left, Top, Right, Bottom;
		public readonly Rectangle Box => Rectangle.FromLTRB(Left, Top, Right, Bottom);
	}

	private struct Facts
	{
		public int Size;
		public Edges Whole, Work;
		public uint Flags;
	}

	private sealed class Stretched
	{
		public Rectangle To;
		public long At;
		public int Tries;
	}

	private static readonly Dictionary<nint, Stretched> Windows = new Dictionary<nint, Stretched>();

	private static readonly HashSet<Rectangle> Taken = new HashSet<Rectangle>();

	private static long _looked = -10000L;

	internal static bool On(AppSettings s) => s.BarsMakeRoom && TaskbarWindow.WantsMenuBar(s);

	// Whether a maximized window is on this screen, wherever it lies among the others. One look answers for all screens.
	internal static bool IsTaken(Rectangle screen, bool fresh)
	{
		long now = Environment.TickCount64;
		if (!SettingsStore.ReadOnlyDiagnostics && now - _looked >= (fresh ? 40L : 700L))
		{
			_looked = now;
			Look(now);
		}
		return Taken.Contains(screen);
	}

	// Something has changed: the next question looks again.
	internal static void Stale() => _looked = -10000L;

	private static void Look(long now)
	{
		Dictionary<Rectangle, bool> decided = new Dictionary<Rectangle, bool>();
		List<(nint Window, Rectangle At, Rectangle Bounds)> maximized = new List<(nint, Rectangle, Rectangle)>();
		EnumWindows(delegate(nint window, nint _)
		{
			if (!IsWindowVisible(window) || IsIconic(window) || !SnapLayouts.CanPlace(window) || !GetWindowRect(window, out Edges r) || !ScreenOf(window, out Rectangle bounds, out Rectangle _)
				|| (DwmGetWindowAttribute(window, 14, out int cloaked, 4) == 0 && cloaked != 0))
			{
				return true;
			}
			if (IsZoomed(window))
			{
				if (Windows.TryGetValue(window, out Stretched? s) && r.Box.Contains(bounds))
				{
					s.Tries = 0;   // a slow one has got there after all
				}
				bool gives = s == null || s.Tries < 4;
				decided.TryAdd(bounds, gives);
				if (gives && IsFramed(window))
				{
					maximized.Add((window, r.Box, bounds));
				}
			}
			else if (IsTall(r.Box, bounds))
			{
				decided.TryAdd(bounds, false);
			}
			return true;
		}, IntPtr.Zero);
		Taken.Clear();
		foreach (System.Windows.Forms.Screen screen in System.Windows.Forms.Screen.AllScreens)
		{
			bool taken = decided.TryGetValue(screen.Bounds, out bool yes) && yes;
			if (taken)
			{
				Taken.Add(screen.Bounds);
			}
			TaskbarWorkArea.Open(screen.Bounds, taken);
		}
		foreach ((nint window, Rectangle at, Rectangle bounds) in maximized)
		{
			if (Taken.Contains(bounds))
			{
				Stretch(window, at, TaskbarWorkArea.StandingOf(bounds) ?? bounds, bounds, now);
			}
		}
		foreach (nint gone in Windows.Keys.Where(w => !IsZoomed(w)).ToArray())
		{
			Windows.Remove(gone);
		}
	}

	// A window over the whole height, as a half of the screen is.
	internal static bool IsTall(Rectangle at, Rectangle bounds)
	{
		Rectangle on = Rectangle.Intersect(at, bounds);
		return on.Height >= bounds.Height * 0.88 && on.Width >= bounds.Width / 5;
	}

	// One that was maximized beside the bars takes the rest. After four times in a row it is left alone: it keeps its place on
	// its own, and the bars stay for it.
	private static void Stretch(nint window, Rectangle at, Rectangle area, Rectangle bounds, long now)
	{
		if (!Windows.TryGetValue(window, out Stretched? s))
		{
			s = Windows[window] = new Stretched { To = at };
		}
		if (Whole(at, area, bounds) is Rectangle to && now - s.At >= 250L)
		{
			s.Tries = now - s.At < 3000L ? s.Tries + 1 : 1;
			s.To = to;
			s.At = now;
			SetWindowPos(window, IntPtr.Zero, to.Left, to.Top, to.Width, to.Height, 0x4034u);   // no z-order, no activation, frame changed, not waited for
		}
	}

	// The whole screen for a window that is maximized over its free area; null when it is not that.
	internal static Rectangle? Whole(Rectangle at, Rectangle area, Rectangle bounds) => area != bounds && Frame(at, area) is int f ? Rectangle.Inflate(bounds, f, f) : null;

	// By how much a maximized window reaches past an area: the same on three of its sides at least.
	private static int? Frame(Rectangle at, Rectangle area)
	{
		int[] past = { area.Left - at.Left, area.Top - at.Top, at.Right - area.Right, at.Bottom - area.Bottom };
		foreach (int f in past)
		{
			if (f is >= 0 and <= 24 && past.Count(side => side == f) >= 3)
			{
				return f;
			}
		}
		return null;
	}

	// The bars stay again: maximized windows go back beside them.
	internal static void GiveBack()
	{
		if (Windows.Count == 0 && Taken.Count == 0)
		{
			return;
		}
		nint[] all = Windows.Keys.ToArray();
		Windows.Clear();
		Taken.Clear();
		foreach (System.Windows.Forms.Screen screen in System.Windows.Forms.Screen.AllScreens)
		{
			TaskbarWorkArea.Open(screen.Bounds, open: false);
		}
		foreach (nint window in all)
		{
			// (when the launcher goes the free area is the one beside Windows' own taskbar)
			if (IsMaximized(window) && GetWindowRect(window, out Edges r) && ScreenOf(window, out Rectangle bounds, out Rectangle free) && Frame(r.Box, bounds) is int f)
			{
				Rectangle to = Rectangle.Inflate(free, f, f);
				SetWindowPos(window, IntPtr.Zero, to.Left, to.Top, to.Width, to.Height, 0x4034u);
			}
		}
	}

	// Maximized in the ordinary way. (A browser that goes fullscreen from there keeps the mark but drops its frame.)
	internal static bool IsMaximized(nint window) => IsZoomed(window) && IsFramed(window);

	private static bool IsFramed(nint window) => (GetWindowLong(window, -16) & 0x40000) != 0 || (GetWindowLong(window, -16) & 0xC00000) == 0xC00000;

	private static bool ScreenOf(nint window, out Rectangle bounds, out Rectangle free)
	{
		Facts m = new Facts { Size = Marshal.SizeOf<Facts>() };
		bool ok = GetMonitorInfo(MonitorFromWindow(window, 2u), ref m);
		(bounds, free) = (m.Whole.Box, m.Work.Box);
		return ok;
	}

	private delegate bool Each(nint window, nint state);

	[DllImport("user32.dll")] private static extern bool EnumWindows(Each each, nint state);
	[DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
	[DllImport("user32.dll")] private static extern bool IsIconic(nint window);
	[DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
	[DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Edges r);
	[DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
	[DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
	[DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(nint monitor, ref Facts info);
	[DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
	[DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int what, out int value, int size);
}
