#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace Win81Layer;

// The title bars and edges of other programs' windows, in the manner of the chosen style. Windows draws them as it always does; it is
// only told, with what it offers for that, which corners, colours and material to use. Nothing is loaded into another program, nothing is
// drawn over its window, and no window is moved or asked anything.
// What a window had before is written on the window itself (a property), so whoever comes later can put it back: this shell, the next
// one after a crash, or the command that puts everything back. A program that draws its own title bar keeps it.
internal static class OtherFrames
{
	internal const string StyleId = "Style";

	private const string Mark = "AlchemyLauncher.Frame";

	// -1: as Windows has it. Edge is the thin line around a window, Glass the material of the title bar.
	internal sealed record Paint(bool Dark, int Corner, bool Glass, int Title, int Word, int Edge)
	{
		internal int Id => HashCode.Combine(Dark, Corner, Glass, Title, Word, Edge) & 0xFFFFFF | 1;
	}

	private static volatile Paint? _now;

	private static bool _stopped, _begun;

	private static nint _hook;

	private static HookProc? _proc;   // (kept, or it would be collected)

	private static HashSet<string> _not = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private static readonly object Gate = new object();

	internal static bool Possible => CompositionCapabilities.SupportsFrameColors;

	internal static bool On => _now != null;

	// What the title bars should look like now; null: as Windows has them.
	internal static Paint? Wanted(AppSettings s) => s.OtherFrames != StyleId || !Possible || SystemParameters.HighContrast || ShellProfileManager.StandsBack(s) ? null : Of(ShellStyle.Of(s), WindowGlass.On && CompositionCapabilities.SupportsSystemBackdrop);

	internal static Paint? Of(StyleKind kind, bool glass)
	{
		if (kind == StyleKind.Windows11)
		{
			return null;
		}
		FilesLook look = new FilesLook(kind, glass);
		Color ink = Flat(look.Ink, Colors.White), bar = kind switch
		{
			StyleKind.Windows7 => Flat(look.Strip, Colors.Gray),
			_ => Flat(look.Bar, Colors.Gray)
		};
		bool clear = glass && look.Glass;
		Color edge = Blend(bar, ink, kind == StyleKind.Mac ? 0.22 : 0.30);
		// (title and edge are not left to the glass alone: the letters stay those of the style)
		return new Paint(look.Dark, kind switch { StyleKind.Windows81 => 1, StyleKind.Windows7 => 3, _ => 0 }, clear, clear ? -1 : Ref(bar), Ref(ink), Ref(edge));
	}

	private static Color Flat(Brush b, Color or)
	{
		Color c = b switch { SolidColorBrush s => s.Color, GradientBrush { GradientStops: { Count: > 0 } g } => g[^1].Color, _ => or };
		return Color.FromRgb(c.R, c.G, c.B);
	}

	private static Color Blend(Color a, Color b, double share) => Color.FromRgb((byte)(a.R + (b.R - a.R) * share), (byte)(a.G + (b.G - a.G) * share), (byte)(a.B + (b.B - a.B) * share));

	private static int Ref(Color c) => c.R | c.G << 8 | c.B << 16;

	// The setting, the style, its colours, light or dark, the glass: whatever changed, the open windows follow. UI thread.
	internal static void Follow()
	{
		DesktopFrame.Follow();   // (it goes by the same things)
		if (_stopped || !_begun || SettingsStore.ReadOnlyDiagnostics || Application.Current is not App { IsRunningShell: true })
		{
			return;
		}
		AppSettings s = SettingsStore.FastSnapshot;
		Paint? to = Wanted(s);
		HashSet<string> not = Names(s.OtherFramesNot);
		_clear = WindowGlass.On;
		if (to == _now && not.SetEquals(_not))
		{
			return;
		}
		bool was = _now != null;
		(_now, _not) = (to, not);
		if (to != null && _hook == 0)
		{
			// a window comes to the front: the moment a program has opened one, and the only time it is looked at
			_proc = Front;
			_hook = SetWinEventHook(3u, 3u, 0, _proc, 0u, 0u, 2u);   // EVENT_SYSTEM_FOREGROUND, not for our own windows
		}
		else if (to == null && _hook != 0)
		{
			UnhookWinEvent(_hook);
			(_hook, _proc) = (0, null);
		}
		if (to != null || was)
		{
			Task.Run(delegate
			{
				lock (Gate)
				{
					Stopwatch t = Stopwatch.StartNew();
					Paint? now = _now;   // (what is wanted by now: quick changes end in the right one)
					int n = now == null ? PutBack() : All(now);
					Logger.Log($"Title bars of other programs: {(now == null ? "as Windows has them" : "in the style")}, {n} windows, {t.Elapsed.TotalMilliseconds:0.0} ms");
				}
			});
		}
	}

	private static bool _clear;

	// From the shell's clock: the glass went or came without anybody changing a setting (battery, a game).
	internal static void Tick()
	{
		if (_clear != WindowGlass.On && SettingsStore.FastSnapshot.OtherFrames == StyleId)
		{
			Follow();
		}
	}

	// The shell ends: nothing is dressed any more, and what was goes back. UI thread.
	internal static void Stop()
	{
		_stopped = true;
		_now = null;
		if (_hook != 0)
		{
			UnhookWinEvent(_hook);
			(_hook, _proc) = (0, null);
		}
		bool mine = Monitor.TryEnter(Gate, 500);
		try
		{
			PutBack();
		}
		finally
		{
			if (mine)
			{
				Monitor.Exit(Gate);
			}
		}
	}

	private static HashSet<string> Names(string? list) => new HashSet<string>((list ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);

	// At the start: what an earlier shell left behind goes back when nothing is wanted any more.
	internal static void Begin()
	{
		if (!_begun)
		{
			_begun = true;
			SystemParameters.StaticPropertyChanged += delegate(object? _, System.ComponentModel.PropertyChangedEventArgs e)
			{
				if (e.PropertyName == nameof(SystemParameters.HighContrast))
				{
					Application.Current?.Dispatcher.BeginInvoke(Follow);
				}
			};
		}
		if (Wanted(SettingsStore.FastSnapshot) == null)
		{
			Task.Run(delegate
			{
				lock (Gate)
				{
					int n = PutBack();
					if (n > 0)
					{
						Logger.Log($"Title bars of other programs: {n} windows put back after an earlier run");
					}
				}
			});
			return;
		}
		Follow();
	}

	private static void Front(nint hook, uint what, nint window, int item, int child, uint thread, uint time)
	{
		if (item == 0)
		{
			Came(window);
		}
	}

	// A window has opened or come to the front.
	internal static void Came(nint window)
	{
		if (_now is { } p && window != 0 && !Slipstream.Resting)
		{
			Dress(window, p);
		}
	}

	private static int All(Paint p)
	{
		int n = 0;
		EnumWindows(delegate(nint h, nint _)
		{
			n += Dress(h, p) ? 1 : 0;
			return _now == null || _now == p;
		}, 0);
		return n;
	}

	// Every window that carries the mark, also hidden and minimized ones. Any process, any thread.
	internal static int PutBack()
	{
		int n = 0;
		EnumWindows(delegate(nint h, nint _)
		{
			n += Undress(h) ? 1 : 0;
			return true;
		}, 0);
		return n;
	}

	// The mark: 1, the dark flag, the material and the corners the window had (each + 1, 0: could not be read), whether its title bar is
	// Windows' own, whether Windows was dark then, and for which paint it was made.
	private static nint Note(int dark, int glass, bool titled, int corner, bool night, int id) => (nint)(1L | (long)(dark + 1) << 1 | (long)(glass + 1) << 4 | (titled ? 1L << 8 : 0L) | (long)(corner + 1) << 9 | (night ? 1L << 12 : 0L) | (long)id << 16);

	internal static bool Dress(nint h, Paint p)
	{
		if (!Meant(h))
		{
			return false;
		}
		long had = GetPropW(h, Mark);
		bool titled = Titled(h);
		if (!titled && p.Corner == 0 && had == 0L)
		{
			return false;   // it draws its title bar itself, and the corners stay
		}
		if (_not.Count > 0 && _not.Contains(ProgramOf(h)))
		{
			Undress(h);
			return false;
		}
		int glass = had != 0L ? (int)(had >> 4 & 15L) - 1 : Read(h, 38);
		if (glass > 1)
		{
			titled = false;   // it has a material of its own under its title bar
			if (p.Corner == 0)
			{
				Undress(h);
				return false;
			}
		}
		if (had != 0L && had >> 16 == p.Id && (had >> 8 & 1L) == (titled ? 1L : 0L))
		{
			return true;
		}
		bool night = had != 0L ? (had >> 12 & 1L) != 0L : ShellTheme.IsDark;
		int dark = had != 0L ? (int)(had >> 1 & 7L) - 1 : Read(h, 20), corner = had != 0L ? (int)(had >> 9 & 7L) - 1 : Read(h, 33);
		// (a window of a program with more rights takes neither the mark nor anything else)
		if (!SetPropW(h, Mark, Note(dark, glass, titled, corner, night, p.Id)))
		{
			return false;
		}
		Set(h, 33, p.Corner);
		if (titled)
		{
			Set(h, 20, p.Dark ? 1 : 0);
			if (CompositionCapabilities.SupportsSystemBackdrop)
			{
				Set(h, 38, p.Glass ? 3 : Math.Max(0, glass));
			}
			Set(h, 35, p.Title);
			Set(h, 36, p.Word);
			Set(h, 34, p.Edge);
		}
		return true;
	}

	internal static bool Undress(nint h)
	{
		long had = GetPropW(h, Mark);
		if (had == 0L)
		{
			return false;
		}
		Set(h, 33, Math.Max(0, (int)(had >> 9 & 7L) - 1));
		if ((had >> 8 & 1L) != 0L)
		{
			foreach (int colour in new[] { 34, 35, 36 })
			{
				Set(h, colour, -1);
			}
			if (CompositionCapabilities.SupportsSystemBackdrop && Read(h, 38) is 3 or 0 or -1)   // (another one: the program has chosen since)
			{
				Set(h, 38, Math.Max(0, (int)(had >> 4 & 15L) - 1));
			}
			// (a program that went with Windows then goes with it now as well)
			bool dark = ((had >> 1 & 7L) - 1L) == 1L, night = (had >> 12 & 1L) != 0L;
			Set(h, 20, (dark == night ? ShellTheme.IsDark : dark) ? 1 : 0);
		}
		RemovePropW(h, Mark);
		return true;
	}

	// A window one sees, of another program, with a place among the windows; the desktop, bars, tool windows and the frames of Store
	// apps are none.
	private static bool Meant(nint h)
	{
		int style = GetWindowLongW(h, -16), more = GetWindowLongW(h, -20);
		if ((style & 0x10000000) == 0 || (style & 0x40000000) != 0 || (style & 0x00C00000) != 0x00C00000 || (more & 0x80) != 0)
		{
			return false;
		}
		GetWindowThreadProcessId(h, out uint pid);
		if (pid == (uint)Environment.ProcessId && !QaOwn || Read(h, 14) is not (-1 or 0 or 2))   // (2: on another virtual desktop)
		{
			return false;
		}
		StringBuilder name = new StringBuilder(64);
		GetClassNameW(h, name, name.Capacity);
		return name.ToString() is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "ApplicationFrameWindow" or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow");
	}

	// Whether Windows draws the title bar: what belongs to the program begins below it. (Not to be seen while it is minimized; it is
	// looked at again when it comes to the front.)
	internal static bool Titled(nint h)
	{
		Point_ at = default;
		if (IsIconic(h) || !GetWindowRect(h, out Rect_ r) || !ClientToScreen(h, ref at))
		{
			return (GetPropW(h, Mark) >> 8 & 1L) != 0L;
		}
		uint dpi = Math.Max(96u, GetDpiForWindow(h));
		return at.Y - r.Top >= GetSystemMetricsForDpi(4, dpi);
	}

	internal static string ProgramOf(nint h) => System.IO.Path.GetFileName(PathOf(h));

	internal static string PathOf(nint h)
	{
		GetWindowThreadProcessId(h, out uint pid);
		nint p = OpenProcess(0x1000u, false, pid);
		if (p == 0)
		{
			return "";
		}
		try
		{
			StringBuilder path = new StringBuilder(1024);
			int n = path.Capacity;
			return QueryFullProcessImageNameW(p, 0, path, ref n) ? path.ToString() : "";
		}
		finally
		{
			CloseHandle(p);
		}
	}

	// The programs with such a title bar that are open now: to choose the ones that are to be left alone.
	internal static List<string> Programs()
	{
		SortedSet<string> all = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
		EnumWindows(delegate(nint h, nint _)
		{
			if (Meant(h) && Titled(h) && ProgramOf(h) is { Length: > 0 } name)
			{
				all.Add(name);
			}
			return true;
		}, 0);
		return all.ToList();
	}

	private static int Read(nint h, int what) => DwmGetWindowAttribute(h, what, out int v, 4) == 0 ? v : -1;

	private static void Set(nint h, int what, int value) => DwmSetWindowAttribute(h, what, ref value, 4);

	// ----- for the tests

	internal static bool QaOwn;   // (the windows of the test itself)

	internal static bool QaMarked(nint h) => GetPropW(h, Mark) != 0;

	internal static int QaRead(nint h, int what) => Read(h, what);

	internal static void QaSet(nint h, int what, int value) => Set(h, what, value);

	internal static void QaLeave(IEnumerable<string> programs) => _not = new HashSet<string>(programs, StringComparer.OrdinalIgnoreCase);

	// ----- Windows

	[StructLayout(LayoutKind.Sequential)]
	private struct Rect_ { public int Left, Top, Right, Bottom; }

	[StructLayout(LayoutKind.Sequential)]
	private struct Point_ { public int X, Y; }

	private delegate bool EnumProc(nint h, nint l);

	private delegate void HookProc(nint hook, uint what, nint window, int item, int child, uint thread, uint time);

	[DllImport("user32.dll")]
	private static extern bool EnumWindows(EnumProc each, nint l);

	[DllImport("user32.dll")]
	private static extern nint SetWinEventHook(uint from, uint to, nint module, HookProc proc, uint process, uint thread, uint flags);

	[DllImport("user32.dll")]
	private static extern bool UnhookWinEvent(nint hook);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint GetPropW(nint h, string name);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern bool SetPropW(nint h, string name, nint value);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint RemovePropW(nint h, string name);

	[DllImport("user32.dll")]
	private static extern int GetWindowLongW(nint h, int i);

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint h, out uint pid);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetClassNameW(nint h, StringBuilder name, int most);

	[DllImport("user32.dll")]
	private static extern bool IsIconic(nint h);

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint h, out Rect_ r);

	[DllImport("user32.dll")]
	private static extern bool ClientToScreen(nint h, ref Point_ p);

	[DllImport("user32.dll")]
	private static extern uint GetDpiForWindow(nint h);

	[DllImport("user32.dll")]
	private static extern int GetSystemMetricsForDpi(int what, uint dpi);

	[DllImport("kernel32.dll")]
	private static extern nint OpenProcess(uint rights, bool inherit, uint pid);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
	private static extern bool QueryFullProcessImageNameW(nint process, int flags, StringBuilder path, ref int size);

	[DllImport("kernel32.dll")]
	private static extern bool CloseHandle(nint h);

	[DllImport("dwmapi.dll")]
	private static extern int DwmSetWindowAttribute(nint h, int what, ref int value, int size);

	[DllImport("dwmapi.dll")]
	private static extern int DwmGetWindowAttribute(nint h, int what, out int value, int size);
}
