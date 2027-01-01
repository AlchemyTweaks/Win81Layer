using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Win81Layer;

// Owns monitor work areas while the replacement taskbar is active. This is deliberately the only
// reservation mechanism: mixing SPI_SETWORKAREA with a registered AppBar leaves two independent
// owners and caused stale left/bottom strips after edge and display changes.
public static class TaskbarWorkArea
{
	private struct RECT
	{
		public int Left;
		public int Top;
		public int Right;
		public int Bottom;
	}

	private struct MONITORINFO
	{
		public int cbSize;
		public RECT rcMonitor;
		public RECT rcWork;
		public uint dwFlags;
	}

	private struct POINT
	{
		public int X;
		public int Y;
	}

	private delegate bool EnumProc(nint h, nint l);

	private const uint SPI_SETWORKAREA = 47u;
	private const uint WM_SETTINGCHANGE = 0x001Au;
	private const uint SWP_NOSIZE = 0x0001u;
	private const uint SWP_NOMOVE = 0x0002u;
	private const uint SWP_NOZORDER = 0x0004u;
	private const uint SWP_NOACTIVATE = 0x0010u;
	private const uint SWP_FRAMECHANGED = 0x0020u;
	private const uint SWP_ASYNCWINDOWPOS = 0x4000u;
	private const uint MONITOR_DEFAULTTONEAREST = 2u;
	private static readonly object Gate = new object();
	private static readonly Dictionary<string, RECT> Originals = new Dictionary<string, RECT>(StringComparer.OrdinalIgnoreCase);
	private static readonly AskedFile Journal = new AskedFile(
		Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "workarea-original.txt"),
		what => Logger.Log("Work-area persist failed: " + what));

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool SystemParametersInfo(uint action, uint param, ref RECT rc, uint winIni);

	[DllImport("user32.dll")]
	private static extern nint MonitorFromPoint(POINT pt, uint flags);

	[DllImport("user32.dll")]
	private static extern bool GetMonitorInfo(nint hMonitor, ref MONITORINFO mi);

	// Capture the native areas before Explorer's taskbars are hidden. Persisted values win because
	// they are the rollback baseline after a crash and must not be replaced by a stale custom area.
	public static void BeginSession(IEnumerable<Screen> screens)
	{
		lock (Gate)
		{
			if (Originals.Count == 0 && TryLoadPersisted(out Dictionary<string, RECT> persisted))
			{
				foreach (KeyValuePair<string, RECT> item in persisted)
				{
					Originals[item.Key] = item.Value;
				}
			}

			bool changed = false;
			foreach (Screen screen in screens)
			{
				if (!Originals.ContainsKey(screen.DeviceName) && TryGetWorkArea(screen, out RECT work))
				{
					Originals[screen.DeviceName] = work;
					changed = true;
				}
			}
			if (changed || Journal.Text() == null)
			{
				PersistAll();
			}
		}
	}

	// A menu bar's strip at the top of a screen (device pixels), next to whatever edge the taskbar or dock there takes.
	private static readonly Dictionary<string, int> Tops = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

	internal static void SetTop(Screen screen, int px)
	{
		lock (Gate)
		{
			if (px > 0)
			{
				Tops[screen.DeviceName] = px;
			}
			else
			{
				Tops.Remove(screen.DeviceName);
			}
		}
	}

	internal static int TopOf(Screen screen)
	{
		lock (Gate)
		{
			return Tops.TryGetValue(screen.DeviceName, out int px) ? px : 0;
		}
	}

	// The free area of each screen while its bars stand, and the screens a maximized window has all of for now (ScreenRoom).
	private static readonly Dictionary<string, RECT> Standing = new Dictionary<string, RECT>(StringComparer.OrdinalIgnoreCase);

	// With the strip at the top that a menu bar takes from the window while it is called.
	private static readonly Dictionary<string, int> Opened = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

	private static RECT OpenArea(Rectangle bounds, int top) => new RECT { Left = bounds.Left, Top = bounds.Top + top, Right = bounds.Right, Bottom = bounds.Bottom };

	// Windows cuts a maximized window to the free area, so that is the whole screen while the bars are out of its way. Nobody
	// is told: the desktop's icons stay where they are, and the launcher's panels go by the standing bars (Current).
	internal static void Open(Rectangle bounds, int? top)
	{
		lock (Gate)
		{
			Screen screen = Screen.AllScreens.FirstOrDefault(s => s.Bounds == bounds);
			if (screen == null || !Standing.TryGetValue(screen.DeviceName, out RECT standing) || (Opened.TryGetValue(screen.DeviceName, out int now) ? now : (int?)null) == top)
			{
				return;
			}
			if (top is int strip)
			{
				Opened[screen.DeviceName] = strip;
				standing = OpenArea(bounds, strip);
			}
			else
			{
				Opened.Remove(screen.DeviceName);
			}
			if (!SetWorkArea(ref standing, notify: false))
			{
				Logger.Log($"Work-area change failed for {screen.DeviceName}: win32={Marshal.GetLastWin32Error()}");
			}
		}
		if (top == null)
		{
			NudgeWindows();   // a window that came meanwhile may have its title where the bar is now
		}
	}

	internal static Rectangle? StandingOf(Rectangle bounds)
	{
		lock (Gate)
		{
			Screen screen = Screen.AllScreens.FirstOrDefault(s => s.Bounds == bounds);
			return screen != null && Standing.TryGetValue(screen.DeviceName, out RECT r) ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) : null;
		}
	}

	public static bool Reserve(Screen screen, string position, int thicknessPx, bool broadcast = true)
	{
		lock (Gate)
		{
			BeginSession(new[] { screen });
			foreach (string gone in Opened.Keys.Where(name => !Array.Exists(Screen.AllScreens, s => string.Equals(s.DeviceName, name, StringComparison.OrdinalIgnoreCase))).ToArray())
			{
				Opened.Remove(gone);   // unplugged
			}
			RECT desired = Desired(screen, position, thicknessPx);
			bool other = !Standing.TryGetValue(screen.DeviceName, out RECT had) || !Equal(had, desired);
			Standing[screen.DeviceName] = desired;
			if (other && Opened.Count > 0)
			{
				SettleDesktop();   // SetWorkArea leaves the icons alone while a maximized window has a whole screen
			}
			if (Opened.TryGetValue(screen.DeviceName, out int strip))
			{
				desired = OpenArea(screen.Bounds, strip);
			}
			if (TryGetWorkArea(screen, out RECT current) && Equal(current, desired))
			{
				return true;
			}
			if (!SetWorkArea(ref desired, broadcast))
			{
				Logger.Log($"Work-area reserve failed for {screen.DeviceName}: win32={Marshal.GetLastWin32Error()}");
				return false;
			}
			return true;
		}
	}

	public static bool EnsureReserved(Screen screen, string position, int thicknessPx)
	{
		return Reserve(screen, position, thicknessPx, broadcast: false);
	}

	public static bool Release(Screen screen, bool broadcast = true)
	{
		return Reserve(screen, "Bottom", 0, broadcast);
	}

	public static Rectangle Expected(Screen screen, string position, int thicknessPx)
	{
		RECT rect = Desired(screen, position, thicknessPx);
		return Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
	}

	public static bool Matches(Screen screen, string position, int thicknessPx)
	{
		RECT desired = Desired(screen, position, thicknessPx);
		return TryGetWorkArea(screen, out RECT current) && Equal(current, desired);
	}

	private static RECT Desired(Screen screen, string position, int thicknessPx)
	{
		RECT r = Desired(screen.Bounds, position, thicknessPx);
		r.Top = Math.Min(r.Bottom, Math.Max(r.Top, screen.Bounds.Top + TopOf(screen)));
		return r;
	}

	private static RECT Desired(Rectangle bounds, string position, int thicknessPx)
	{
		bool vertical = string.Equals(position, "Left", StringComparison.OrdinalIgnoreCase)
			|| string.Equals(position, "Right", StringComparison.OrdinalIgnoreCase);
		int thickness = Math.Clamp(thicknessPx, 0, Math.Max(0, vertical ? bounds.Width : bounds.Height));
		RECT result = new RECT
		{
			Left = bounds.Left,
			Top = bounds.Top,
			Right = bounds.Right,
			Bottom = bounds.Bottom
		};
		switch (position)
		{
		case "Top":
			result.Top += thickness;
			break;
		case "Left":
			result.Left += thickness;
			break;
		case "Right":
			result.Right -= thickness;
			break;
		default:
			result.Bottom -= thickness;
			break;
		}
		return result;
	}

	private static bool TryGetWorkArea(Screen screen, out RECT work)
	{
		work = default;
		Rectangle bounds = screen.Bounds;
		POINT center = new POINT
		{
			X = bounds.Left + bounds.Width / 2,
			Y = bounds.Top + bounds.Height / 2
		};
		nint monitor = MonitorFromPoint(center, MONITOR_DEFAULTTONEAREST);
		MONITORINFO info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
		if (!GetMonitorInfo(monitor, ref info))
		{
			return false;
		}
		work = info.rcWork;
		return true;
	}

	private static bool Equal(RECT a, RECT b)
	{
		return a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;
	}

	private static bool SetWorkArea(ref RECT rectangle, bool notify)
	{
		// SPIF_SENDCHANGE performs a synchronous HWND_BROADCAST. One hung application can therefore
		// freeze the replacement shell during an edge/display transition. Commit first, then notify
		// other top-level windows without waiting for their UI threads.
		if (!SystemParametersInfo(SPI_SETWORKAREA, 0u, ref rectangle, 0u))
		{
			return false;
		}
		if (Opened.Count == 0)
		{
			LayOutDesktop();
		}
		if (notify)
		{
			NotifyWorkAreaChanged();
		}
		return true;
	}

	// Explorer keeps the desktop's icons inside the free area, but looks at it again only when its own taskbar says so or its
	// desktop gets a size. It gets the size it has: icons under a bar move clear of it, and back when the bar is gone.
	private static void LayOutDesktop()
	{
		nint desktop = FindWindow("Progman", null);
		if (desktop != nint.Zero && GetClientRect(desktop, out RECT r) && r.Right > 0 && r.Bottom > 0)
		{
			PostMessage(desktop, 0x0005u, nuint.Zero, (nint)((r.Bottom << 16) | (r.Right & 0xFFFF)));
		}
	}

	private static int _settling;

	// At sign-in Explorer fills the desktop when the bars have their room already, but goes by the whole screen: the first row
	// of icons lies under the menu bar until something makes it look again, and a change of the style then moves the rows. So
	// it is told once more as soon as the icons are there, and what came of it is looked at when it may be asked.
	internal static void SettleDesktop()
	{
		if (SettingsStore.ReadOnlyDiagnostics || System.Threading.Interlocked.Exchange(ref _settling, 1) != 0)
		{
			return;
		}
		System.Threading.Tasks.Task.Run(delegate
		{
			try
			{
				for (int i = 0, last = 0, same = 0; i < 120 && same < 4; i++)
				{
					int now = DesktopView.QuickCount();
					same = now > 0 && now == last ? same + 1 : 0;
					last = now;
					System.Threading.Thread.Sleep(150);
				}
				TellDesktop();
			}
			catch (Exception ex)
			{
				Logger.Log("Desktop icons: " + ex.Message);
			}
			finally
			{
				System.Threading.Volatile.Write(ref _settling, 0);
			}
			DesktopView.IconPlaces(delegate(IReadOnlyList<Rectangle> icons)
			{
				int under = UnderBars(icons);
				if (under == 0)
				{
					Logger.Log($"Desktop icons: {icons.Count}, all clear of the bars");
					return;
				}
				TellDesktop();
				System.Threading.Thread.Sleep(300);
				DesktopView.IconPlaces(again => Logger.Log($"Desktop icons: {under} of {icons.Count} were under a bar, {UnderBars(again)} still are"));
			});
		});
	}

	// Explorer lays the icons out within the call. A screen that a maximized window has all of counts with its bars for that
	// moment, or its icons would go under them.
	private static void TellDesktop()
	{
		nint desktop = FindWindow("Progman", null);
		if (desktop == nint.Zero || !GetClientRect(desktop, out RECT size) || size.Right <= 0 || size.Bottom <= 0)
		{
			return;
		}
		bool opened = false;
		lock (Gate)
		{
			if (Standing.Count == 0)
			{
				return;   // Windows' own bar is the one in use
			}
			foreach (string name in Opened.Keys)
			{
				if (Standing.TryGetValue(name, out RECT standing))
				{
					opened |= SystemParametersInfo(SPI_SETWORKAREA, 0u, ref standing, 0u);
				}
			}
		}
		SendMessageTimeout(desktop, 0x0005u, 0, (nint)((size.Bottom << 16) | (size.Right & 0xFFFF)), 2u, 500u, out _);
		if (opened)
		{
			lock (Gate)
			{
				foreach (Screen screen in Screen.AllScreens)
				{
					if (Opened.TryGetValue(screen.DeviceName, out int strip))
					{
						RECT whole = OpenArea(screen.Bounds, strip);
						SystemParametersInfo(SPI_SETWORKAREA, 0u, ref whole, 0u);
					}
				}
			}
		}
	}

	private static int UnderBars(IReadOnlyList<Rectangle> icons)
	{
		return UnderBars(icons, Screen.AllScreens.Select(s => (s.Bounds, StandingOf(s.Bounds) ?? s.Bounds)).ToArray());
	}

	// How many of them reach out of the free area of their screen; the empty rest of a cell does not count.
	internal static int UnderBars(IEnumerable<Rectangle> icons, IReadOnlyList<(Rectangle Screen, Rectangle Free)> screens)
	{
		return icons.Count(delegate(Rectangle icon)
		{
			foreach ((Rectangle screen, Rectangle free) in screens)
			{
				if (screen.Contains(icon.Left + icon.Width / 2, icon.Top + icon.Height / 2))
				{
					return icon.Left < free.Left || icon.Top < free.Top || icon.Left + 48 > free.Right || icon.Top + 48 > free.Bottom;
				}
			}
			return false;
		});
	}

	[DllImport("user32.dll")]
	private static extern nint SendMessageTimeout(nint window, uint message, nint w, nint l, uint flags, uint ms, out nint result);

	[DllImport("user32.dll", EntryPoint = "FindWindowW", CharSet = CharSet.Unicode)]
	private static extern nint FindWindow(string kind, string? title);

	[DllImport("user32.dll")]
	private static extern bool GetClientRect(nint window, out RECT rect);

	// Browsers and the many apps built like one answer a change of the free area by moving wholly inside it. One that fills
	// half of the screen has its unseen frame past the edge, so every change would leave it a few pixels off. It goes back,
	// unless it has been moved or sized meanwhile.
	private static readonly Dictionary<nint, RECT> PastEdge = new Dictionary<nint, RECT>();

	private static int _edgeRun;

	// Where such a window has to go back to, or null. Only sideways: what is above or below is a bar's business.
	private static RECT? BackToEdge(RECT was, RECT now, RECT bounds)
	{
		int width = was.Right - was.Left, left = bounds.Left - was.Left, right = was.Right - bounds.Right;
		if (now.Right - now.Left != width || now.Left == was.Left)
		{
			return null;
		}
		bool back = (left is > 0 and <= 16 && now.Left == bounds.Left) || (right is > 0 and <= 16 && now.Right == bounds.Right);
		return back ? new RECT { Left = was.Left, Top = now.Top, Right = was.Right, Bottom = now.Bottom } : null;
	}

	internal static Rectangle? BackToEdgeForTest(Rectangle was, Rectangle now, Rectangle bounds)
	{
		RECT R(Rectangle r) => new RECT { Left = r.Left, Top = r.Top, Right = r.Right, Bottom = r.Bottom };
		return BackToEdge(R(was), R(now), R(bounds)) is { } to ? Rectangle.FromLTRB(to.Left, to.Top, to.Right, to.Bottom) : null;
	}

	private static void NoteEdges()
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		int count;
		lock (PastEdge)
		{
			EnumWindows(delegate(nint window, nint _)
			{
				if (IsWindowVisible(window) && !IsZoomed(window) && !IsIconic(window) && !PastEdge.ContainsKey(window) && GetWindowRect(window, out RECT r)
					&& TryGetMonitor(window, out RECT _, out RECT b) && (b.Left - r.Left is > 0 and <= 16 || r.Right - b.Right is > 0 and <= 16) && SnapLayouts.CanPlace(window))
				{
					PastEdge[window] = r;
				}
				return true;
			}, IntPtr.Zero);
			count = PastEdge.Count;
		}
		if (count > 0)
		{
			int run = System.Threading.Interlocked.Increment(ref _edgeRun);
			System.Threading.Tasks.Task.Run(async delegate
			{
				await System.Threading.Tasks.Task.Delay(500);
				PutBackToEdge(last: false);
				await System.Threading.Tasks.Task.Delay(1000);
				if (run == System.Threading.Volatile.Read(ref _edgeRun))   // (a newer change looks after them)
				{
					PutBackToEdge(last: true);
				}
			});
		}
	}

	// last: nothing more is expected; the launcher is leaving, or the area has been the same for a while.
	internal static void PutBackToEdge(bool last)
	{
		lock (PastEdge)
		{
			foreach ((nint window, RECT was) in PastEdge.ToArray())
			{
				if (IsWindow(window) && !IsZoomed(window) && !IsIconic(window) && GetWindowRect(window, out RECT now) && TryGetMonitor(window, out RECT _, out RECT bounds) && BackToEdge(was, now, bounds) is { } to)
				{
					SetWindowPos(window, nint.Zero, to.Left, to.Top, to.Right - to.Left, to.Bottom - to.Top, SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS);
				}
			}
			if (last)
			{
				PastEdge.Clear();
			}
		}
	}

	internal static bool AnyPastEdge
	{
		get
		{
			lock (PastEdge)
			{
				return PastEdge.Count > 0;
			}
		}
	}

	internal static void NotifyWorkAreaChanged()
	{
		NoteEdges();
		// A broadcast also wakes Explorer's hidden AppBar, which immediately reasserts its old
		// 48px reservation. Post to every other top-level window so applications refresh without
		// letting the suppressed native taskbar race the replacement shell.
		EnumWindows(delegate(nint window, nint _)
		{
			StringBuilder className = new StringBuilder(96);
			GetClassName(window, className, className.Capacity);
			string value = className.ToString();
			if (!string.Equals(value, "Shell_TrayWnd", StringComparison.Ordinal)
				&& !string.Equals(value, "Shell_SecondaryTrayWnd", StringComparison.Ordinal))
			{
				PostMessage(window, WM_SETTINGCHANGE, SPI_SETWORKAREA, nint.Zero);
			}
			return true;
		}, nint.Zero);
	}

	// The free part of a screen beside its bars, also while they are out of the way.
	internal static Rectangle Current(Screen screen)
	{
		lock (Gate)
		{
			if (Opened.ContainsKey(screen.DeviceName) && Standing.TryGetValue(screen.DeviceName, out RECT standing))
			{
				return Rectangle.FromLTRB(standing.Left, standing.Top, standing.Right, standing.Bottom);
			}
		}
		return TryGetWorkArea(screen, out RECT work)
			? Rectangle.FromLTRB(work.Left, work.Top, work.Right, work.Bottom)
			: Rectangle.Empty;
	}

	public static void NudgeWindows()
	{
		try
		{
			if (!TaskbarWindow.AnyMakesRoom(SettingsStore.Current))
			{
				ScreenRoom.GiveBack();   // (no bar asks any more which screens are taken)
			}
			EnumWindows(delegate(nint window, nint _)
			{
				if (!IsWindowVisible(window))
				{
					return true;
				}
				if (!IsZoomed(window))
				{
					KeepClear(window);
					return true;
				}
				// Queue the non-client recalculation on the owner's thread. Calling SetWindowPlacement
				// synchronously across every process made the shell depend on every app being responsive.
				// Windows does not move a maximized window when the work area changes (Explorer does that for its own
				// taskbar), so a window that was maximized over the old area is fitted to the new one here.
				if (GetWindowRect(window, out RECT now) && TryGetMonitor(window, out RECT area, out RECT bounds)
					&& Fit(now, area, bounds) is { } fit)
				{
					SetWindowPos(window, nint.Zero, fit.Left, fit.Top, fit.Right - fit.Left, fit.Bottom - fit.Top,
						SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_ASYNCWINDOWPOS);
					return true;
				}
				SetWindowPos(window, nint.Zero, 0, 0, 0, 0,
					SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_ASYNCWINDOWPOS);
				return true;
			}, IntPtr.Zero);
		}
		catch (Exception ex)
		{
			Logger.Log("Work-area nudge failed: " + ex.Message);
		}
	}

	// The rectangle a maximized window should take, or null when it already fits, covers the whole monitor (fullscreen) or
	// does not look like a maximized window: three of its sides must reach past the area by the same frame width.
	private static RECT? Fit(RECT now, RECT area, RECT bounds)
	{
		if (now.Left <= bounds.Left && now.Top <= bounds.Top && now.Right >= bounds.Right && now.Bottom >= bounds.Bottom)
		{
			return null;
		}
		int[] past = { area.Left - now.Left, area.Top - now.Top, now.Right - area.Right, now.Bottom - area.Bottom };
		foreach (int frame in past)
		{
			if (frame is >= 0 and <= 24 && past.Count(side => side == frame) == 3)
			{
				return new RECT { Left = area.Left - frame, Top = area.Top - frame, Right = area.Right + frame, Bottom = area.Bottom + frame };
			}
		}
		return null;
	}

	// Windows moved out from under a bar at the top: where they were and where they were put.
	private static readonly Dictionary<nint, (RECT Was, RECT Given)> Moved = new Dictionary<nint, (RECT, RECT)>();

	// A window that is not maximized must not have its title under a bar at the top of the screen, where the mouse cannot
	// reach it: it goes just below. When that bar is gone, a window nobody has moved since goes back. Any thread.
	internal static void KeepClear(nint window)
	{
		if (SettingsStore.ReadOnlyDiagnostics || !IsWindow(window) || IsZoomed(window) || IsIconic(window) || !SnapLayouts.CanPlace(window)
			|| !GetWindowRect(window, out RECT now) || !TryGetMonitor(window, out RECT area, out RECT bounds))
		{
			return;
		}
		if (StandingOf(Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom)) is Rectangle standing)
		{
			area = new RECT { Left = standing.Left, Top = standing.Top, Right = standing.Right, Bottom = standing.Bottom };
		}
		RECT to;
		lock (Moved)
		{
			if (Below(now, area, bounds) is { } below)
			{
				to = below;
				foreach (nint gone in Moved.Keys.Where(w => !IsWindow(w)).ToArray())
				{
					Moved.Remove(gone);
				}
				Moved[window] = (now, to);
			}
			else if (area.Top <= bounds.Top && Moved.Remove(window, out (RECT Was, RECT Given) m) && Equal(now, m.Given))
			{
				to = m.Was;
			}
			else
			{
				return;
			}
		}
		SetWindowPos(window, nint.Zero, to.Left, to.Top, to.Right - to.Left, to.Bottom - to.Top, SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS);
	}

	// The same window just below the bar at the top, or null when nothing of its title is covered or it fills the screen. One
	// that reached down to the free area's end, or as a half of the screen to the screen's, gets shorter; another keeps its height.
	private static RECT? Below(RECT now, RECT area, RECT bounds)
	{
		int hidden = area.Top - now.Top;
		bool full = now.Left <= bounds.Left && now.Top <= bounds.Top && now.Right >= bounds.Right && now.Bottom >= bounds.Bottom;
		if (full || area.Top <= bounds.Top || hidden <= 0 || now.Top < bounds.Top - 8)
		{
			return null;
		}
		return new RECT { Left = now.Left, Top = area.Top, Right = now.Right, Bottom = now.Bottom >= bounds.Bottom && now.Top <= bounds.Top ? area.Bottom + now.Bottom - bounds.Bottom : Math.Max(now.Bottom, Math.Min(now.Bottom + hidden, area.Bottom)) };
	}

	// QA: where a window goes on a 1920x1080 screen with 28 taken at the top and 56 at the bottom (empty = left alone).
	internal static Rectangle QaBelow(int left, int top, int right, int bottom)
	{
		RECT? r = Below(new RECT { Left = left, Top = top, Right = right, Bottom = bottom }, new RECT { Top = 28, Right = 1920, Bottom = 1024 }, new RECT { Right = 1920, Bottom = 1080 });
		return r is { } b ? Rectangle.FromLTRB(b.Left, b.Top, b.Right, b.Bottom) : Rectangle.Empty;
	}

	private static bool TryGetMonitor(nint window, out RECT area, out RECT bounds)
	{
		MONITORINFO info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
		bool ok = GetMonitorInfo(MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST), ref info);
		area = info.rcWork;
		bounds = info.rcMonitor;
		return ok;
	}

	// QA: the height a window gets when the bar on a 1920x1080 screen changes (0 = left alone).
	internal static int QaFitHeight(int left, int top, int right, int bottom, int bar)
	{
		RECT? fit = Fit(new RECT { Left = left, Top = top, Right = right, Bottom = bottom },
			new RECT { Right = 1920, Bottom = 1080 - bar }, new RECT { Right = 1920, Bottom = 1080 });
		return fit is { } f ? f.Bottom - f.Top : 0;
	}

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint window, out RECT rect);

	[DllImport("user32.dll")]
	private static extern nint MonitorFromWindow(nint window, uint flags);

	[DllImport("user32.dll")]
	private static extern bool EnumWindows(EnumProc callback, nint parameter);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetClassName(nint window, StringBuilder className, int capacity);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool PostMessage(nint window, uint message, nuint wParam, nint lParam);

	[DllImport("user32.dll")]
	private static extern bool IsWindowVisible(nint window);

	[DllImport("user32.dll")]
	private static extern bool IsZoomed(nint window);

	[DllImport("user32.dll")]
	private static extern bool IsIconic(nint window);

	[DllImport("user32.dll")]
	private static extern bool IsWindow(nint window);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

	public static void Restore()
	{
		lock (Gate)
		{
			try
			{
				if (Originals.Count == 0 && TryLoadPersisted(out Dictionary<string, RECT> persisted))
				{
					foreach (KeyValuePair<string, RECT> item in persisted)
					{
						Originals[item.Key] = item.Value;
					}
				}
				Dictionary<string, Screen> connected = Screen.AllScreens.ToDictionary(screen => screen.DeviceName, StringComparer.OrdinalIgnoreCase);
				bool changed = false;
				foreach (KeyValuePair<string, RECT> original in Originals)
				{
					if (!connected.ContainsKey(original.Key))
					{
						continue;
					}
					RECT rect = original.Value;
					changed |= SetWorkArea(ref rect, notify: false);
				}
				if (changed)
				{
					NotifyWorkAreaChanged();
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Work-area restore failed: " + ex.Message);
			}
			finally
			{
				Originals.Clear();
				Standing.Clear();
				Opened.Clear();
				ClearPersisted();
			}
		}
	}

	public static void RecoverFromUncleanExit()
	{
		lock (Gate)
		{
			if (!TryLoadPersisted(out Dictionary<string, RECT> persisted))
			{
				return;
			}
			try
			{
				Dictionary<string, Screen> connected = Screen.AllScreens.ToDictionary(screen => screen.DeviceName, StringComparer.OrdinalIgnoreCase);
				int restored = 0;
				foreach (KeyValuePair<string, RECT> item in persisted)
				{
					if (!connected.ContainsKey(item.Key))
					{
						continue;
					}
					RECT rect = item.Value;
					if (SetWorkArea(ref rect, notify: false))
					{
						restored++;
					}
				}
				if (restored > 0)
				{
					NotifyWorkAreaChanged();
				}
				Logger.Log($"Work-area recovered and recovery journal cleared ({restored} connected monitor(s))");
			}
			catch (Exception ex)
			{
				Logger.Log("Work-area recover failed: " + ex.Message);
			}
			finally
			{
				Originals.Clear();
				Standing.Clear();
				Opened.Clear();
				ClearPersisted(wait: false);   // the start writes a new one a moment later
			}
		}
	}

	private static void PersistAll()
	{
		IEnumerable<string> lines = Originals.Select(item => $"{item.Key}|{item.Value.Left},{item.Value.Top},{item.Value.Right},{item.Value.Bottom}");
		Journal.Set(string.Join("\n", lines), wait: false);
	}

	private static bool TryLoadPersisted(out Dictionary<string, RECT> all)
	{
		all = new Dictionary<string, RECT>(StringComparer.OrdinalIgnoreCase);
		try
		{
			string? text = Journal.Text();
			if (text == null)
			{
				return false;
			}
			foreach (string raw in text.Split('\n'))
			{
				string line = raw.Trim();
				if (line.Length == 0)
				{
					continue;
				}
				int separator = line.IndexOf('|');
				string device = separator >= 0 ? line[..separator] : Screen.PrimaryScreen?.DeviceName ?? "PRIMARY";
				string coordinates = separator >= 0 ? line[(separator + 1)..] : line;
				string[] parts = coordinates.Split(',');
				if (parts.Length == 4
					&& int.TryParse(parts[0], out int left)
					&& int.TryParse(parts[1], out int top)
					&& int.TryParse(parts[2], out int right)
					&& int.TryParse(parts[3], out int bottom)
					&& right > left && bottom > top)
				{
					all[device] = new RECT { Left = left, Top = top, Right = right, Bottom = bottom };
				}
			}
			return all.Count > 0;
		}
		catch (Exception ex)
		{
			Logger.Log("Work-area load failed: " + ex.Message);
			return false;
		}
	}

	private static void ClearPersisted(bool wait = true)
	{
		Journal.Set(null, wait);
	}

}
