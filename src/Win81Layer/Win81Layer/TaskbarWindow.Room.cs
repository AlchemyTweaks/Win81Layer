#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Win81Layer;

// When a bar gets out of the way: under a fullscreen window, and with the two bars of the macOS style also for a maximized
// one (ScreenRoom).
public partial class TaskbarWindow
{
	// One window as the bars see it, for the question whether something fills the screen.
	internal readonly record struct Seen(Rectangle Place, bool Plain, bool Passes);

	// Windows from the top down. The first one that takes a good part of the screen answers for it: hints, menus, panels and
	// a window of the next screen that reaches over by its frame are too small to say anything.
	internal static bool Filled(IEnumerable<Seen> windows, Rectangle screen)
	{
		foreach (Seen w in windows)
		{
			Rectangle on = Rectangle.Intersect(w.Place, screen);
			if (!w.Passes && 4L * on.Width * on.Height >= (long)screen.Width * screen.Height)
			{
				return !w.Plain && on == screen;
			}
		}
		return false;
	}

	// The windows on a screen that are big enough to answer, from the top down.
	private List<Seen> BigWindows(Rectangle screen)
	{
		List<Seen> list = new List<Seen>();
		StringBuilder cls = new StringBuilder(64);
		EachWindow(delegate(nint window, nint _)
		{
			if (!WindowShows(window) || IsIconic(window) || !GetWindowRect(window, out RECT r))
			{
				return true;
			}
			Rectangle place = Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom), on = Rectangle.Intersect(place, screen);
			if (4L * on.Width * on.Height < (long)screen.Width * screen.Height || Cloaked(window))
			{
				return true;
			}
			cls.Clear();
			GetClassName(window, cls, cls.Capacity);
			string kind = cls.ToString();   // (the last one: Windows' keyboard, emoji and clipboard panels stand in a window as large as the screen)
			bool passes = NeverFullscreenClass(kind) || kind == "Windows.UI.Core.CoreWindow" || IsClickThrough(GetWindowLong(window, -20));
			list.Add(new Seen(place, (TrayReader.ProcessIdOf(window) == _ownPid && !PhotosFull.Has(window)) || ((_roomGiven || _noStrip) && ScreenRoom.IsMaximized(window)), passes));
			return passes;   // the first one that counts is enough
		}, IntPtr.Zero);
		return list;
	}

	// For a window of the launcher that is laid over the whole screen (the tools for presentations): whether this bar is on that
	// screen and away for a talk, a film or a game. What is hidden counts too: it must not come back over that window.
	internal bool AwayOn(Rectangle screen) => !_stopped && _screen.Bounds == screen && (_hiddenForFullscreen || IsFullscreenForeground());

	private static bool Cloaked(nint window) => DwmAttribute(window, 14, out int cloaked, 4) == 0 && cloaked != 0;

	private bool MonitorIs(nint window) => MonitorOf(window, 2u) is var monitor && monitor != IntPtr.Zero && ScreenRect(monitor) == _screen.Bounds;

	private static Rectangle ScreenRect(nint monitor)
	{
		MonitorFacts m = new MonitorFacts { Size = Marshal.SizeOf<MonitorFacts>() };
		return MonitorInfo(monitor, ref m) ? Rectangle.FromLTRB(m.Whole.left, m.Whole.top, m.Whole.right, m.Whole.bottom) : Rectangle.Empty;
	}

	private void OnFrontChanged()
	{
		if (!_stopped)
		{
			_lastFullscreenCheckMs = Environment.TickCount64;
			UpdateFullscreenVisibility();
			RoomTick(fresh: true);
		}
	}

	// ----- the bars of the macOS style make room for a maximized window

	internal static bool MakesRoom(BarRole role, AppSettings s) => role != BarRole.Whole && ScreenRoom.On(s) && !(role == BarRole.Menu && s.MenuBarStays) && !Floats(role, s);

	// Whether any bar asks which screens a window has taken. (One that always hides goes by its own rule.)
	internal static bool AnyMakesRoom(AppSettings s) => RolesFor(s).Any(r => MakesRoom(r, s) && (r == BarRole.Menu || !s.TaskbarAutoHide));

	// Windows go under this bar, which stays where it is: only as islands, with nothing between and around them. (The one bar
	// would lie on the titles of windows at the top, and on their scroll bars at a side: there it keeps its strip.)
	internal static bool Floats(BarRole role, AppSettings s) => s.DockFloats && role != BarRole.Menu && Look.Premium && s.TaskbarPosition is not ("Left" or "Right") && !(role == BarRole.One && s.TaskbarPosition == "Top");

	// Whether it keeps a strip of the screen free for itself. One that floats or always hides takes no room from any window.
	internal static bool KeepsStrip(BarRole role, AppSettings s) => role == BarRole.Menu || !(s.TaskbarAutoHide || Floats(role, s));

	// Whether this bar does; and whether the mouse is watched closely now: while it rests on the edge of a hidden bar, or a
	// bar that has come back lies over a window.
	private bool _makesRoom, _quick;

	// Whether maximized windows have the whole screen here, also beside a dock that hides by its own rule. And whether they
	// reach the edge this bar lies on.
	private bool _roomGiven, _noStrip;

	private int QuickMs => _hidden ? 150 : 60;

	// A bar that always hides, and nobody says when the mouse touches the edge: then it has to look.
	private bool Blind => _autoHide && !HotCorners.EdgesSeen;

	private long _edgeSince, _awaySince;

	private void ReadHiding()
	{
		AppSettings s = SettingsStore.Load();
		_autoHide = s.TaskbarAutoHide && _role != BarRole.Menu;
		_roomGiven = _role != BarRole.Whole && ScreenRoom.On(s);
		_noStrip = !KeepsStrip(_role, s);
		_makesRoom = MakesRoom(_role, s) || _autoHide;
		if (_role != BarRole.Dock)
		{
			HotCorners.WatchEdges(_roomGiven || s.TaskbarAutoHide ? _role is BarRole.Whole or BarRole.One ? s.TaskbarPosition : EdgeOfDock(s) : null);
		}
	}

	private static string EdgeOfDock(AppSettings s) => s.TaskbarPosition is "Left" or "Right" ? s.TaskbarPosition : "Bottom";

	// How long the mouse has to rest on the very edge: the dock comes at once. The menu bar only lets a mouse pass that
	// brushes the top, and leaves a moment for the window's close button in the corner.
	internal static long RestFor(BarRole role, int fromRight, bool pressed) => role == BarRole.Menu ? (pressed ? long.MaxValue : fromRight < 50 ? 180L : 15L) : pressed ? 250L : 0L;

	// Wakes this bar the moment the rest is over, ahead of the work in the background.
	private DispatcherTimer? _restTimer;

	private void WakeIn(long ms)
	{
		if (_restTimer == null)
		{
			_restTimer = new DispatcherTimer(DispatcherPriority.Input);
			_restTimer.Tick += delegate
			{
				_restTimer.Stop();
				RoomTick();
			};
		}
		_restTimer.Stop();
		_restTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1L, ms));
		_restTimer.Start();
	}

	private static int _backNotes;

	// How long the user has waited for a bar, from the edge to its first picture (the first few of a run).
	private void NoteBack(double asked, int fromRight)
	{
		if (SettingsStore.ReadOnlyDiagnostics || HotCorners.EdgeStamp == 0L || _backNotes >= 40)
		{
			return;
		}
		_backNotes++;
		long since = HotCorners.EdgeStamp;
		double Now() => System.Diagnostics.Stopwatch.GetElapsedTime(since).TotalMilliseconds;
		double placed = Now();
		int frames = 0;
		EventHandler? next = null;
		next = delegate
		{
			if (++frames == 2)   // (the second one is drawn after the first has been handed over)
			{
				CompositionTarget.Rendering -= next;
				Logger.Log($"[bars] {_role} back on {_screen.DeviceName}, {fromRight} px from the right: asked {asked:F0}, placed {placed:F0}, drawn {Now():F0} ms after the mouse reached the edge");
			}
		};
		CompositionTarget.Rendering += next;
	}

	// touched: the place on the edge the mouse has just got to, known before Windows itself says so.
	private void RoomTick(bool fresh = false, System.Drawing.Point? touched = null)
	{
		if (!_makesRoom || _stopped || base.Visibility != Visibility.Visible)
		{
			Quicken(false);
			return;
		}
		bool wasHidden = _hidden, at = MouseAt(_hidden ? 2 : (int)Math.Round(HeightPx * DpiScale()), out int fromRight, touched);
		long now = (long)System.Diagnostics.Stopwatch.GetElapsedTime(0L).TotalMilliseconds, left = 0L;   // (Windows' own count of ticks moves in steps of 16)
		if (_hidden)
		{
			// first of all, before anything is looked up: somebody waits for it
			bool pressed = System.Windows.Forms.Control.MouseButtons != System.Windows.Forms.MouseButtons.None;
			long rest = RestFor(_role == BarRole.One && _position == "Top" ? BarRole.Menu : _role, fromRight, pressed);
			_edgeSince = !at ? 0L : rest == long.MaxValue ? rest : _edgeSince == 0L ? now : _edgeSince;   // (a press there means the window: not before the mouse has left)
			left = _edgeSince is > 0L and < long.MaxValue ? _edgeSince + rest - now : long.MaxValue;
			if (left <= 0L)
			{
				double asked = System.Diagnostics.Stopwatch.GetElapsedTime(HotCorners.EdgeStamp).TotalMilliseconds;
				CopyUnder();
				SetHiddenState(hide: false);
				NoteBack(asked, fromRight);
			}
		}
		bool taken = _autoHide || ScreenRoom.IsTaken(_screen.Bounds, fresh);
		if (!taken && _under != null)
		{
			ForgetUnder();
		}
		bool used = AnyTaskbarFlyoutOpen() || _pinDragging || System.Windows.Input.Mouse.Captured != null || ActionCenter.IsOpenOn(_screen.DeviceName);
		if (_hidden)
		{
			if (!taken || used)
			{
				if (taken)
				{
					CopyUnder();   // (Start or a flyout was called by a key, over a window)
				}
				SetHiddenState(hide: false);
			}
			else if (left < long.MaxValue)
			{
				WakeIn(left);
			}
		}
		else if (taken && !used && !at)
		{
			// For a window that has just been maximized the bar goes at once. One that was called goes when the mouse has left
			// it for good: not while a button is down, and later while the mouse is just under the menu bar, because the
			// window fills its place again and what the user is about to click there moves.
			bool pressed = System.Windows.Forms.Control.MouseButtons != System.Windows.Forms.MouseButtons.None;
			bool near = _role == BarRole.Menu && MouseAt((int)Math.Round((HeightPx + 44.0) * DpiScale()), out _);
			_awaySince = _awaySince == 0L || (_quick && pressed) ? (_quick ? now : 1L) : _awaySince;
			if (now - _awaySince >= (near ? 700L : 160L))
			{
				SetHiddenState(hide: true);
			}
		}
		else
		{
			_awaySince = 0L;
		}
		if (_hidden != wasHidden)
		{
			_edgeSince = _awaySince = 0L;
		}
		// (A mouse that stays on the edge with a button down is only watched for its leaving.)
		if (_role == BarRole.Menu)
		{
			ScreenRoom.Call(_screen.Bounds, taken && !_hidden && _quick ? _tbTargetH : 0);
		}
		Quicken(taken && (!_hidden || at));
	}

	// Whether the mouse is within so many pixels of this bar's edge of the screen, and how far it is from the right.
	private bool MouseAt(int within, out int fromRight, System.Drawing.Point? known = null)
	{
		if (known is not System.Drawing.Point p && !WhereMouse(out p))   // (it cannot be read while the PC is locked)
		{
			fromRight = int.MaxValue;
			return false;
		}
		return IsAt(p, _screen.Bounds, _position, within, out fromRight);
	}

	internal static bool IsAt(System.Drawing.Point p, Rectangle b, string position, int within, out int fromRight)
	{
		fromRight = b.Contains(p) ? b.Right - 1 - p.X : int.MaxValue;
		return b.Contains(p) && within > position switch { "Top" => p.Y - b.Top, "Left" => p.X - b.Left, "Right" => fromRight, _ => b.Bottom - 1 - p.Y };
	}

	private void Quicken(bool on)
	{
		TimeSpan every = TimeSpan.FromMilliseconds(on ? QuickMs : _hiddenForFullscreen || Blind ? HiddenMs : 1000L);
		if (_quick != on || (on && _fastTimer != null && _fastTimer.Interval != every))
		{
			_quick = on;
			if (_fastTimer != null)
			{
				_fastTimer.Interval = every;
			}
			UpdateFastTimerRun();
		}
	}

	// For the picture shown while the PC starts: a bar that has stepped aside counts as there.
	internal bool CanBePictured => TryGetBarRect(out _) || SteppedAside;

	private bool SteppedAside => _hidden && _makesRoom && !_stopped && _tbTargetValid && base.Visibility == Visibility.Visible;

	private void OnEdgeTouched(System.Drawing.Point there)
	{
		if (_makesRoom && _hidden && IsAt(there, _screen.Bounds, _position, 2, out _))
		{
			RoomTick(touched: there);
		}
	}

	// Where a bar waits that is moved off its screen. One that would land on the screen beside it waits under all of them.
	internal static Rectangle Aside(Rectangle moved, Rectangle own, IEnumerable<Rectangle> screens)
	{
		Rectangle[] all = screens.ToArray();
		return all.Any(s => s != own && s.IntersectsWith(moved)) ? new Rectangle(own.X, all.Max(s => s.Bottom) + 8, moved.Width, moved.Height) : moved;
	}

	// A bar that hides slides out of its window, and the window goes when the bar is out. (A bar that fills its window with
	// a body of its own has nothing to slide in, and goes at once.)
	private bool SlideBar(bool hide)
	{
		if (!Look.Premium || !Motion.AllowPress || !base.IsVisible || !(HasIslands || _role == BarRole.Menu))
		{
			RootLayout.RenderTransform = Transform.Identity;
			return false;
		}
		TranslateTransform t = RootLayout.RenderTransform as TranslateTransform ?? new TranslateTransform();
		bool side = IsVertical;
		double far = (side ? base.ActualWidth : HeightPx) * (_position is "Top" or "Left" ? -1.0 : 1.0);
		DependencyProperty along = side ? TranslateTransform.XProperty : TranslateTransform.YProperty;
		if (!ReferenceEquals(RootLayout.RenderTransform, t))
		{
			t.SetValue(along, hide ? 0.0 : far);
			RootLayout.RenderTransform = t;
		}
		DoubleAnimation a = new DoubleAnimation(hide ? far : 0.0, TimeSpan.FromMilliseconds(hide ? 110.0 : 70.0)) { EasingFunction = Motion.Decelerate };
		a.Completed += delegate
		{
			if (hide && _hidden && !_stopped)
			{
				CommitPhysicalRect(hidden: true);
				ForgetUnder();
			}
		};
		DependencyProperty across = side ? TranslateTransform.YProperty : TranslateTransform.XProperty;
		t.BeginAnimation(across, null);
		t.SetValue(across, 0.0);   // (left from an edge it had before)
		t.BeginAnimation(along, a);
		return true;
	}

	private delegate bool EachProc(nint window, nint state);

	private struct MonitorFacts
	{
		public int Size;
		public RECT Whole;
		public RECT Work;
		public uint Flags;
	}

	[DllImport("user32.dll", EntryPoint = "GetCursorPos")] private static extern bool WhereMouse(out System.Drawing.Point p);
	[DllImport("user32.dll", EntryPoint = "EnumWindows")] private static extern bool EachWindow(EachProc each, nint state);
	[DllImport("user32.dll", EntryPoint = "IsWindowVisible")] private static extern bool WindowShows(nint window);
	[DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] private static extern int DwmAttribute(nint window, int what, out int value, int size);
	[DllImport("user32.dll", EntryPoint = "MonitorFromWindow")] private static extern nint MonitorOf(nint window, uint flags);
	[DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool MonitorInfo(nint monitor, ref MonitorFacts info);
}

// Tells the bars the moment the window in front begins or stops to fill its screen (a video, F11, a game), or is maximized.
// Windows sends nothing for that but the window's change of place, so its thread is followed, and nobody else's. The same
// notice comes for every move of the mouse pointer (a thousand a second), and waking the bars' thread for each took more
// processor time than all else the shell does: so while the pointer moves the window is looked at 20 times a second instead.
internal static class FrontWatch
{
	private delegate void EventProc(nint hook, uint what, nint window, int item, int child, uint thread, uint time);

	private struct Edges
	{
		public int Left, Top, Right, Bottom;
	}

	private struct Monitor
	{
		public int Size;
		public Edges Whole, Work;
		public uint Flags;
	}

	internal static event Action? Changed;

	// The windows that were in front, the last one first.
	internal static readonly List<nint> Recent = new List<nint>();

	private static readonly EventProc Proc = OnEvent;

	private static nint _hook, _window;

	private static uint _thread;

	private static (bool Fills, bool Maximized, nint Screen) _state;

	private const int PointerItem = -9;

	private const int PaceMs = 50, StillLooks = 5;

	private static System.Windows.Threading.DispatcherTimer? _pace;

	private static (int X, int Y) _pointer;

	private static int _still;

	private static uint _process;

	internal static long QaNotices;

	// The bars' thread.
	internal static void Follow(nint window)
	{
		window = GetAncestor(window, 2u);
		if (window == _window || Changed == null)
		{
			return;
		}
		_window = window;
		Recent.Remove(window);
		Recent.Insert(0, window);
		if (Recent.Count > 64)
		{
			Recent.RemoveAt(64);
		}
		_state = StateOf(window);
		uint process = 0u, thread = window == IntPtr.Zero ? 0u : GetWindowThreadProcessId(window, out process);
		if (thread == _thread)
		{
			return;
		}
		Stop();
		_thread = thread;
		_window = window;
		_process = process;
		LastUsed.Front(window);
		Listen();
	}

	private static void Listen()
	{
		if (_hook == IntPtr.Zero && _thread != 0u && _process != (uint)Environment.ProcessId)
		{
			_hook = SetWinEventHook(0x800Bu, 0x800Bu, IntPtr.Zero, Proc, _process, _thread, 0u);
		}
	}

	private static void Deafen()
	{
		if (_hook != IntPtr.Zero)
		{
			UnhookWinEvent(_hook);
			_hook = IntPtr.Zero;
		}
	}

	private static void PointerMoves()
	{
		Deafen();
		_still = 0;
		if (_pace == null)
		{
			_pace = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Input);
			_pace.Tick += delegate
			{
				(int, int) at = WindowUtil.TryGetCursorPos(out int x, out int y) ? (x, y) : _pointer;
				_still = at == _pointer ? _still + 1 : 0;
				_pointer = at;
				if (_still >= StillLooks)
				{
					_pace!.Stop();
					Listen();
				}
				LookAgain();
			};
		}
		_pace.Interval = TimeSpan.FromMilliseconds(Slipstream.Resting ? PaceMs * 5 : PaceMs);
		_pace.Start();
	}

	internal static void Stop()
	{
		_pace?.Stop();
		Deafen();
		_window = IntPtr.Zero;
		_thread = 0u;
	}

	internal static void Look()
	{
		ScreenRoom.Stale();
		Widgets.Uncovered();   // (a window that is no longer maximized shows the cards at once)
		Changed?.Invoke();
	}

	private static void OnEvent(nint hook, uint what, nint window, int item, int child, uint thread, uint time)
	{
		QaNotices++;
		if (item == PointerItem)
		{
			if (hook == _hook)   // (what was sent before the hook went still arrives)
			{
				PointerMoves();
			}
			return;
		}
		if (window == _window && item == 0 && child == 0)
		{
			LookAgain();
		}
	}

	private static void LookAgain()
	{
		(bool, bool, nint) now = StateOf(_window);
		if (now != _state)
		{
			_state = now;
			try { Look(); }
			catch (Exception ex) { Logger.Log("Front window: " + ex.Message); }
		}
	}

	private static (bool Fills, bool Maximized, nint Screen) StateOf(nint window)
	{
		Monitor m = new Monitor { Size = Marshal.SizeOf<Monitor>() };
		nint screen = window == IntPtr.Zero ? IntPtr.Zero : MonitorFromWindow(window, 2u);
		if (screen == IntPtr.Zero || !GetWindowRect(window, out Edges r) || !GetMonitorInfo(screen, ref m))
		{
			return default;
		}
		Edges b = m.Whole;
		return (r.Left <= b.Left && r.Top <= b.Top && r.Right >= b.Right && r.Bottom >= b.Bottom, ScreenRoom.IsMaximized(window), screen);
	}

	[DllImport("user32.dll")] private static extern nint SetWinEventHook(uint min, uint max, nint mod, EventProc cb, uint pid, uint thread, uint flags);
	[DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
	[DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
	[DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Edges r);
	[DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
	[DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(nint monitor, ref Monitor info);
}
