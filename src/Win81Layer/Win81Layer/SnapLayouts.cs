#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Threading;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;

namespace Win81Layer;

// Arranging windows, in the launcher's look. Drag a window near the top edge or a side: a small bar of arrangements comes and
// the place under the pointer is shown on the screen; let go and the window is there. Drop it against a side or a corner,
// or use Win+Left/Right: the rest of the screen offers the other windows to choose from, one place
// after the other. Win+Z shows the same bar for the window in front.
// Costs nothing until a window is moved: one event hook, and a timer that lives as long as the drag. Never shown for a
// maximized window, never unasked, every call to another program's window is queued (no wait on it).
internal sealed class SnapLayouts : IDisposable
{
	internal static SnapLayouts? Instance;

	private const uint EVENT_SYSTEM_MOVESIZESTART = 10u, EVENT_SYSTEM_MOVESIZEEND = 11u;

	private readonly WinEventProc _proc;

	private readonly Dispatcher _ui;

	private readonly DispatcherTimer _poll;

	private nint _hook;

	private nint _moving;

	private bool _sizing;

	private Rectangle _before;

	// where the pointer took hold, and whether it went anywhere: a click on a title bar is a "drag" too
	private Point _from;

	private bool _far;

	private bool _held;   // held by its title bar and not by an edge, as far as is known

	private bool _edge, _sure;   // it was asked and said "an edge"; the window itself has shown that it is being moved

	private SnapBar? _bar;

	private SnapGhost? _ghost;

	private SnapPicker? _picker;

	// Windows this class placed: where, and the size they had, which they get back when dragged away.
	private readonly Dictionary<nint, (Rectangle Place, System.Drawing.Size Was)> _placed = new Dictionary<nint, (Rectangle, System.Drawing.Size)>();

	internal SnapLayouts()
	{
		_ui = Dispatcher.CurrentDispatcher;
		_proc = OnEvent;
		_poll = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(15.0) };
		_poll.Tick += delegate { Follow(); };
	}

	internal bool Running => _hook != IntPtr.Zero;

	internal void Start()
	{
		if (_hook == IntPtr.Zero)
		{
			_hook = SetWinEventHook(EVENT_SYSTEM_MOVESIZESTART, EVENT_SYSTEM_MOVESIZEEND, IntPtr.Zero, _proc, 0u, 0u, 0u);
			Logger.Log("Snap layouts: " + (_hook != IntPtr.Zero ? "on" : "no hook"));
		}
	}

	public void Dispose()
	{
		if (_hook != IntPtr.Zero)
		{
			UnhookWinEvent(_hook);
			_hook = IntPtr.Zero;
		}
		_poll.Stop();
		_picker?.Close();
		_bar?.Close();
		_ghost?.Close();
		_picker = null;
		_bar = null;
		_ghost = null;
	}

	// ----- the drag

	private void OnEvent(nint hook, uint ev, nint hwnd, int idObject, int idChild, uint thread, uint time)
	{
		try
		{
			if (ev == EVENT_SYSTEM_MOVESIZEEND)
			{
				Widgets.Uncovered();   // what was under the window may be in sight now
			}
			if (ev == EVENT_SYSTEM_MOVESIZESTART)
			{
				Begin(hwnd);
			}
			else if (_moving != IntPtr.Zero)
			{
				if (QaArea == null && ButtonDown())
				{
					EndDrag();   // Esc: the button is still held
					return;
				}
				Drop((uint)Math.Max(0, unchecked(Environment.TickCount - (int)time)));
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Snap layouts: " + ex.Message);
			EndDrag();
		}
	}

	private void Begin(nint hwnd)
	{
		EndDrag();
		_picker?.Leave(giveBack: false);
		if (!CanPlace(hwnd) || !(QaArea != null || ButtonDown()) || !FrameOf(hwnd, out _before))
		{
			return;
		}
		_moving = hwnd;
		_sizing = _held = _edge = _sure = false;
		Point at = _from = Cursor();
		_far = false;
		_began = Environment.TickCount64;
		_outlineOnly = SystemParametersInfo(0x26u, 0u, out int full, 0u) && full == 0;
		_poll.Start();
		if (IsZoomed(hwnd))
		{
			_held = _sure = true;
			return;   // a maximized window has no edge to pull; taken by its top it would answer like one once it is smaller
		}
		// An edge may be pulled and not the window: asked off this thread. The answer is about where the pointer is by now, and a window pulled up
		// quickly has it on its upper edge already; so what the window does next decides (Follow). Where it stands still until it is let
		// go (an outline is dragged) the pointer tells: Windows gives it arrows with two ends while an edge is pulled.
		Task.Run(delegate
		{
			nint where = SendMessageTimeout(hwnd, 0x84u, IntPtr.Zero, (nint)((at.Y << 16) | (at.X & 0xFFFF)), 2u, 150u, out nint hit) == IntPtr.Zero ? 0 : hit;
			bool edge = where is >= 10 and <= 17;
			if (edge || where > 0)
			{
				_ui.BeginInvoke((Action)delegate
				{
					if (_moving != hwnd || _sure)
					{
						return;
					}
					_edge = edge && !(_outlineOnly && !TwoEnded());
					_held = !_edge;
					if (_edge && _outlineOnly)
					{
						_sizing = true;
						EndDrag();
					}
				});
			}
		});
	}

	private void EndDrag()
	{
		_poll.Stop();
		_moving = IntPtr.Zero;
		_besideSince = 0;
		Nothing();
	}

	private Screen? _screen;

	private Rectangle _area;

	internal Rectangle? QaArea;   // the look test works left of all screens

	private Rectangle AreaOf(Screen s) => QaArea ?? TaskbarWorkArea.Current(s);

	internal nint[]? QaWindows;

	internal SnapPicker? QaPicker => _picker;

	internal bool QaBarUp => _bar?.IsUp == true;

	internal Rectangle QaGhost => _ghost?.IsUp == true ? _ghost.Now : Rectangle.Empty;

	internal Point QaPicture(int layout, int place) => _bar!.PixelOf(layout, place);

	internal nint QaGhostWindow => _ghost?.Handle ?? 0;

	internal nint QaBarWindow => _bar?.Handle ?? 0;

	internal Point? QaPointer;   // where the pointer is at the release

	internal void QaBegin(nint hwnd, bool outline = false)
	{
		_held = _edge = _sure = false;
		_outlineOnly = outline;
		_far = true;
		_moving = hwnd;
		FrameOf(hwnd, out _before);
	}

	internal void QaDrop(uint age = 0u) => Drop(age);

	internal void QaGiveBack(nint hwnd, System.Drawing.Size was)
	{
		FrameOf(hwnd, out Rectangle now);
		_placed[hwnd] = (now with { X = now.X + 300 }, was);
		GiveSizeBack(hwnd, now, new Point(now.Left + now.Width / 2, now.Top + 10));
	}

	private void Follow()
	{
		if (_moving == IntPtr.Zero)
		{
			_poll.Stop();
			return;
		}
		if (!ButtonDown() || !IsWindow(_moving))
		{
			return;   // the end event is on its way
		}
		if (!_sure && !_outlineOnly)
		{
			bool? moves = FrameOf(_moving, out Rectangle now) ? Moves(_before, now) : null;
			if (moves == false)
			{
				_sizing = true;
				EndDrag();
				return;
			}
			if (moves == true)
			{
				_held = _sure = true;
			}
			else if (_edge)
			{
				return;   // not a pixel yet
			}
		}
		Track(Cursor());
	}

	// The pointer is one of Windows' four arrows with two ends (the same four whatever pictures the pointers have).
	private static bool TwoEnded()
	{
		CURSORINFO c = new CURSORINFO { Size = Marshal.SizeOf<CURSORINFO>() };
		return GetCursorInfo(ref c) && c.Cursor != IntPtr.Zero && Enumerable.Range(32642, 4).Any(id => LoadCursorW(IntPtr.Zero, id) == c.Cursor);
	}

	// A window that is moved takes two opposite sides along (also when it gets its own size back on the way); pulled by an edge or a corner
	// it keeps one of each two. Null: nothing has happened yet.
	internal static bool? Moves(Rectangle was, Rectangle now)
	{
		static bool Off(int a, int b) => Math.Abs(a - b) > 2;
		bool l = Off(was.Left, now.Left), r = Off(was.Right, now.Right), t = Off(was.Top, now.Top), b = Off(was.Bottom, now.Bottom);
		return l && r || t && b ? true : l || r || t || b ? false : null;
	}

	// One step of the drag (also driven by the look test).
	internal void Track(Point at)
	{
		_far |= Math.Abs(at.X - _from.X) + Math.Abs(at.Y - _from.Y) > 40;
		if (_screen == null || (QaArea == null && !_screen.Bounds.Contains(at)) || _bar?.IsUp != true)
		{
			_side = 0;   // on another screen now
			_bar?.Leave();
			_ghost?.Leave();
			_screen = Screen.FromPoint(at);
			_area = AreaOf(_screen);
		}
		double scale = ScaleAt(at);
		if (TrackSide(at, scale))
		{
			return;
		}
		int down = at.Y - _area.Top, across = Math.Abs(at.X - (_area.Left + _area.Width / 2));
		bool up = _bar?.IsUp == true;
		double half = SnapBar.WidthFor(SnapPlaces.For(_area, scale).Count) * scale / 2.0;
		// a fast throw at the very top still maximizes, as Windows does; the bar stands a little lower
		bool near = down < (up ? 170 : 90) * scale && across < half + (up ? 140 : 60) * scale;
		if (!near)
		{
			Nothing();
			return;
		}
		if (!up)
		{
			// Windows brings its own in the first moments of a drag
			if (QaArea == null && (Environment.TickCount64 - _began < 150 || (!SnapNative.Silent && NativeChoiceIsUp(60))))
			{
				return;   // Windows shows its own today
			}
			_bar ??= new SnapBar();
			_bar.ShowOver(_area, scale);
		}
		Light(down <= 3 * scale ? (-1, -1) : _bar!.At(at), null);
	}

	private void Nothing()
	{
		_side = 0;
		_choice = null;
		_bar?.Leave();
		_ghost?.Leave();
	}

	// What letting go now would do: the picture under the pointer, or else the place the edge itself stands for.
	private void Light((int Layout, int Place) hot, (SnapPlaces.Place[] Layout, int Index)? edge)
	{
		_bar!.Strip.Hot = hot;
		_choice = hot.Layout >= 0 ? (_bar.Strip.Layouts[hot.Layout], hot.Place) : edge;
		if (_choice == null)
		{
			_ghost?.Leave();
			return;
		}
		_ghost ??= new SnapGhost();
		_ghost.ShowAt(SnapPlaces.On(_area, _choice.Value.Layout[_choice.Value.Index]), _outlineOnly ? _bar.Handle : _moving);
	}

	private (SnapPlaces.Place[] Layout, int Index)? _choice;

	private int _side;   // -1 the bar stands at the left, 1 at the right, 0 at the top or nowhere

	private long _began, _besideSince;

	private bool _outlineOnly;   // "Show window contents while dragging" is off

	// The left and right side: the bar beside the edge; at the edge itself a half, near its ends a quarter. The place is
	// given here and not left to Windows, which does not always do it.
	private bool TrackSide(Point at, double scale)
	{
		int side = at.X - _area.Left <= _area.Right - 1 - at.X ? -1 : 1;
		int off = Math.Max(0, side < 0 ? at.X - _area.Left : _area.Right - 1 - at.X);
		bool up = _side != 0 && _bar?.IsUp == true;
		bool stays = up && side == _side && off < (SnapBar.SideInset + SnapBar.SideWidthDip + 50.0) * scale
			&& (off <= 12 * scale || at.Y > _bar!.Place.Top - 60 * scale && at.Y < _bar.Place.Bottom + 60 * scale);
		if (!stays)
		{
			if (off > 40 * scale || !_far)
			{
				_besideSince = 0;
				if (up)
				{
					Nothing();
				}
				return false;
			}
			// where another screen goes on, the pointer may only be passing through
			long now = Environment.TickCount64;
			if (_besideSince == 0)
			{
				_besideSince = now;
			}
			if (now - _besideSince < (Screens(side) ? 220 : 0))
			{
				return false;
			}
			_bar ??= new SnapBar();
			_bar.Leave();
			_bar.ShowBeside(_area, scale, side, at.Y);
			_side = side;
		}
		(int Layout, int Place) hot = off <= 12 * scale ? (-1, -1) : _bar!.At(at);
		Light(hot, EdgeAt(at, _area, scale));
		return true;
	}

	private static (SnapPlaces.Place[] Layout, int Index)? EdgeAt(Point at, Rectangle area, double scale)
	{
		int left = at.X - area.Left, right = area.Right - 1 - at.X;
		if (Math.Min(left, right) > 12 * scale)
		{
			return null;
		}
		int end = Math.Max((int)(70 * scale), area.Height / 9), x = left <= right ? 0 : 6;
		int y = at.Y - area.Top < end ? 0 : area.Bottom - at.Y < end ? 6 : -1;
		return y < 0 ? (new[] { SnapPlaces.LeftHalf, SnapPlaces.RightHalf }, x == 0 ? 0 : 1)
			: (new[] { new SnapPlaces.Place(x, y, 6, 6), new SnapPlaces.Place(x, 6 - y, 6, 6), new SnapPlaces.Place(6 - x, 0, 6, 12) }, 0);
	}

	// Thrown against the side and let go before a step of the drag saw the pointer there: looked at once more at the release.
	// Not when the news of it comes late (the pointer has moved on since), nor when the window was resized up to the edge.
	private (SnapPlaces.Place[] Layout, int Index)? Thrown(nint hwnd, uint age, out Rectangle area)
	{
		area = _area;
		if (age > 60u || _sizing || (QaArea != null && QaPointer == null) || !FrameOf(hwnd, out Rectangle now) || !(_held || now.Size == _before.Size))
		{
			return null;
		}
		Point at = QaPointer ?? Cursor();
		if (!_far && Math.Abs(at.X - _from.X) + Math.Abs(at.Y - _from.Y) <= 40)
		{
			return null;
		}
		area = AreaOf(Screen.FromPoint(at));
		return EdgeAt(at, area, ScaleAt(at));
	}

	private bool Screens(int side)
	{
		Point beyond = new Point(side < 0 ? _screen!.Bounds.Left - 2 : _screen!.Bounds.Right + 1, _area.Top + _area.Height / 2);
		return QaArea == null && Screen.AllScreens.Any(s => s.Bounds.Contains(beyond));
	}

	private void Drop(uint age)
	{
		nint hwnd = _moving;
		(SnapPlaces.Place[] Layout, int Index)? choice = _bar?.IsUp == true ? _choice : null;
		Rectangle area = _area;
		bool thrown = choice == null && (choice = Thrown(hwnd, age, out area)) != null;
		Rectangle before = _before;
		bool sizing = _sizing, far = _far;
		EndDrag();
		if (sizing)
		{
			return;
		}
		if (choice != null)
		{
			// a window dragged out of its maximized state has its own size again by now
			Put(hwnd, SnapPlaces.On(area, choice.Value.Layout[choice.Value.Index]), FrameOf(hwnd, out Rectangle own) ? own.Size : before.Size);
			Logger.Log($"Snap layouts: let go on place {choice.Value.Index + 1} of {choice.Value.Layout.Length}{(thrown ? ", thrown there" : "")}");
			Offer(hwnd, area, choice.Value.Layout, choice.Value.Index);
			return;
		}
		Point at = Cursor();
		// Windows finishes its own placing first
		Later(180, delegate
		{
			if (!FrameOf(hwnd, out Rectangle now) || IsZoomed(hwnd) || IsIconic(hwnd))
			{
				return;
			}
			Screen screen = Screen.FromRectangle(now);
			Rectangle ours = AreaOf(screen);
			bool atSide = at.X <= screen.Bounds.Left + 24 || at.X >= screen.Bounds.Right - 25;
			(SnapPlaces.Place[] Layout, int Index)? begun = SnapPlaces.Begun(now, ours, atSide);
			if (begun == null && screen.WorkingArea != ours)
			{
				begun = SnapPlaces.Begun(now, screen.WorkingArea, atSide);
			}
			if (begun != null && (far || !Near(now, before)))
			{
				bool native = NativeChoiceIsUp();
				Logger.Log($"Snap layouts: placed by Windows at {now.Left},{now.Top} {now.Width}x{now.Height}, its own choice {(native ? "is up" : "is not up")}");
				if (!native)
				{
					Offer(hwnd, ours, begun.Value.Layout, begun.Value.Index);
				}
				return;
			}
			if (begun == null && atSide)
			{
				Logger.Log($"Snap layouts: let go at the edge, stands at {now.Left},{now.Top} {now.Width}x{now.Height} in {ours.Width}x{ours.Height}");
			}
			GiveSizeBack(hwnd, now, at);
			TaskbarWorkArea.KeepClear(hwnd);
		});
	}

	private static bool Near(Rectangle a, Rectangle b) => Math.Abs(a.Left - b.Left) + Math.Abs(a.Top - b.Top) + Math.Abs(a.Right - b.Right) + Math.Abs(a.Bottom - b.Bottom) < 24;

	// Dragged out of a place given here: the size from before, under the pointer.
	private void GiveSizeBack(nint hwnd, Rectangle now, Point at)
	{
		if (!_placed.Remove(hwnd, out (Rectangle Place, System.Drawing.Size Was) p) || Math.Abs(now.Width - p.Place.Width) > 24 || Math.Abs(now.Height - p.Place.Height) > 24 || Near(now, p.Place))
		{
			return;
		}
		double part = Math.Clamp((at.X - now.Left) / (double)Math.Max(1, now.Width), 0.0, 1.0);
		Move(hwnd, new Rectangle(at.X - (int)(part * p.Was.Width), now.Top, p.Was.Width, p.Was.Height));
	}

	// ----- the keyboard

	internal void SnapSide(bool left)
	{
		nint hwnd = GetForegroundWindow();
		if (!CanPlace(hwnd) || !FrameOf(hwnd, out Rectangle now))
		{
			return;
		}
		Rectangle area = TaskbarWorkArea.Current(Screen.FromRectangle(now));
		SnapPlaces.Place[] halves = { SnapPlaces.LeftHalf, SnapPlaces.RightHalf };
		Put(hwnd, SnapPlaces.On(area, halves[left ? 0 : 1]), now.Size);
		Offer(hwnd, area, halves, left ? 0 : 1);
	}

	// Win+Z
	internal void Ask()
	{
		nint hwnd = GetForegroundWindow();
		if (_bar?.IsAsking == true)
		{
			_bar.Leave();
			return;
		}
		if (!CanPlace(hwnd) || !FrameOf(hwnd, out Rectangle now))
		{
			return;
		}
		_picker?.Leave(giveBack: false);
		Rectangle area = TaskbarWorkArea.Current(Screen.FromRectangle(now));
		_bar ??= new SnapBar();
		SnapBar bar = _bar;
		bar.AskOver(area, ScaleAt(new Point(area.Left + area.Width / 2, area.Top + 1)), delegate(int layout, int place)
		{
			SnapPlaces.Place[] chosen = bar.Strip.Layouts[layout];
			bar.Leave();
			Put(hwnd, SnapPlaces.On(area, chosen[place]), now.Size);
			WindowList.TryActivate(hwnd);
			Offer(hwnd, area, chosen, place);
		}, delegate { WindowList.TryActivate(hwnd); });
	}

	// ----- the rest of the screen

	private void Offer(nint first, Rectangle area, SnapPlaces.Place[] layout, int place)
	{
		_picker?.Leave(giveBack: false);
		List<(nint Hwnd, string Title)> others = QaArea == null ? Others(first) : (QaWindows ?? Array.Empty<nint>()).Where(h => h != first).Select(h => (h, "Test")).ToList();   // in a test never a window of the user
		if (others.Count == 0 || layout.Length < 2)
		{
			return;
		}
		_picker = new SnapPicker(this, area, ScaleAt(new Point(area.Left + area.Width / 2, area.Top + 1)), layout, place, first, others);
		_picker.Closed += delegate(object? s, EventArgs _)
		{
			if (ReferenceEquals(_picker, s))
			{
				_picker = null;
			}
		};
		// after the placed window stands there, so the picker opens beside it and not over it
		SnapPicker mine = _picker;
		Later(90, delegate
		{
			if (ReferenceEquals(_picker, mine))
			{
				mine.Open();
			}
		});
	}

	// The other windows, the last used first; one that tends to be used together with this one moves up a little.
	internal static List<(nint Hwnd, string Title)> Others(nint first)
	{
		string? mine = Habits.KnownWindow(first);
		return WindowList.Enumerate(IntPtr.Zero).Where(w => w.Hwnd != first && CanPlace(w.Hwnd) && !WindowList.IsHung(w.Hwnd))
			.Select((w, i) => (w, Rank: i - 4.0 * (mine != null && Habits.KnownWindow(w.Hwnd) is string k ? Habits.Follows(mine, k) : 0.0)))
			.OrderBy(x => x.Rank).Take(12).Select(x => x.w).ToList();
	}

	// ----- placing

	internal void Put(nint hwnd, Rectangle place, System.Drawing.Size? was = null)
	{
		if (_placed.Count > 64)
		{
			foreach (nint gone in _placed.Keys.Where(h => !IsWindow(h)).ToArray())
			{
				_placed.Remove(gone);
			}
		}
		System.Drawing.Size size = _placed.TryGetValue(hwnd, out (Rectangle Place, System.Drawing.Size Was) p) ? p.Was : was ?? (FrameOf(hwnd, out Rectangle f) ? f.Size : place.Size);
		if (IsZoomed(hwnd) || IsIconic(hwnd))
		{
			size = NormalSize(hwnd) ?? size;
		}
		_placed[hwnd] = (place, size);
		Move(hwnd, place);
	}

	// Queued to the window; looked at again when it has drawn itself, because the invisible border of a window that was
	// minimized or maximized is known only then.
	private void Move(nint hwnd, Rectangle place)
	{
		bool resting = IsZoomed(hwnd) || IsIconic(hwnd);
		if (resting)
		{
			ShowWindowAsync(hwnd, 4);   // SW_SHOWNOACTIVATE: back to its own size, without the focus
		}
		(int L, int T, int R, int B) rim = resting ? UsualRim(hwnd) : RimOf(hwnd);
		bool fixedSize = (GetWindowLong(hwnd, -16) & 0x40000) == 0;
		void Go((int L, int T, int R, int B) r)
		{
			Rectangle o = SnapPlaces.Outer(place, r);
			if (fixedSize && GetWindowRect(hwnd, out RECT w))
			{
				// it cannot be resized: in the middle of its place
				SetWindowPos(hwnd, IntPtr.Zero, place.Left + (place.Width - (w.R - w.L)) / 2, place.Top + (place.Height - (w.B - w.T)) / 2, 0, 0, 0x4015u);
				return;
			}
			SetWindowPos(hwnd, IntPtr.Zero, o.Left, o.Top, o.Width, o.Height, 0x4014u);   // NOZORDER | NOACTIVATE | ASYNCWINDOWPOS
		}
		Go(rim);
		if (fixedSize)
		{
			return;
		}
		Later(140, delegate
		{
			if (IsWindow(hwnd) && !IsIconic(hwnd) && FrameOf(hwnd, out Rectangle f) && (Math.Abs(f.Left - place.Left) > 1 || Math.Abs(f.Top - place.Top) > 1 || Math.Abs(f.Right - place.Right) > 1 || Math.Abs(f.Bottom - place.Bottom) > 1))
			{
				Go(RimOf(hwnd));
			}
		});
	}

	private static (int L, int T, int R, int B) UsualRim(nint hwnd)
	{
		if ((GetWindowLong(hwnd, -16) & 0x40000) == 0)
		{
			return (0, 0, 0, 0);
		}
		int b = (int)Math.Round(7.0 * Math.Max(96u, GetDpiForWindow(hwnd)) / 96.0);
		return (b, 0, b, b);
	}

	private static (int L, int T, int R, int B) RimOf(nint hwnd)
	{
		if (!GetWindowRect(hwnd, out RECT w) || !FrameOf(hwnd, out Rectangle f))
		{
			return UsualRim(hwnd);
		}
		(int L, int T, int R, int B) r = (f.Left - w.L, f.Top - w.T, w.R - f.Right, w.B - f.Bottom);
		bool sane = Math.Min(Math.Min(r.L, r.T), Math.Min(r.R, r.B)) >= 0 && Math.Max(Math.Max(r.L, r.T), Math.Max(r.R, r.B)) <= 40;
		return sane ? r : UsualRim(hwnd);
	}

	internal static bool CanPlace(nint hwnd)
	{
		if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
		{
			return false;
		}
		int style = GetWindowLong(hwnd, -16), ex = GetWindowLong(hwnd, -20);
		return (style & 0x40000000) == 0 && (ex & 0x80) == 0 && (style & 0x50000) != 0;   // no child, no tool window; can be sized or maximized
	}

	// Windows' own chooser of windows, when it does come up: then ours stays away.
	// The one with the windows (tall) has the keyboard when it is really there; a host left over from the drag does not.
	private static bool NativeChoiceIsUp(int tall = 200)
	{
		nint front = GetForegroundWindow();
		nint h = IntPtr.Zero;
		while ((h = FindWindowEx(IntPtr.Zero, h, "XamlExplorerHostIslandWindow", null)) != IntPtr.Zero)
		{
			if (IsWindowVisible(h) && DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked == 0 && GetWindowRect(h, out RECT r) && r.R - r.L > 200 && r.B - r.T > tall && (tall < 200 || h == front))
			{
				return true;
			}
		}
		return false;
	}

	private void Later(int ms, Action act)
	{
		DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Input, _ui) { Interval = TimeSpan.FromMilliseconds(ms) };
		t.Tick += delegate
		{
			t.Stop();
			try
			{
				act();
			}
			catch (Exception ex)
			{
				Logger.Log("Snap layouts: " + ex.Message);
			}
		};
		t.Start();
	}

	// ----- Windows

	internal static bool FrameOf(nint hwnd, out Rectangle frame)
	{
		if (DwmGetWindowAttribute(hwnd, 9, out RECT r, Marshal.SizeOf<RECT>()) == 0 && r.R > r.L || GetWindowRect(hwnd, out r))
		{
			frame = Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
			return frame.Width > 0;
		}
		frame = default;
		return false;
	}

	private static System.Drawing.Size? NormalSize(nint hwnd)
	{
		WINDOWPLACEMENT p = new WINDOWPLACEMENT { Length = Marshal.SizeOf<WINDOWPLACEMENT>() };
		return GetWindowPlacement(hwnd, ref p) && p.Normal.R > p.Normal.L ? new System.Drawing.Size(p.Normal.R - p.Normal.L, p.Normal.B - p.Normal.T) : null;
	}

	internal static double ScaleAt(Point at)
	{
		nint m = MonitorFromPoint(new POINT { X = at.X, Y = at.Y }, 2u);
		return GetDpiForMonitor(m, 0, out uint x, out _) == 0 && x > 0 ? x / 96.0 : 1.0;
	}

	internal static Point Cursor() => WindowUtil.TryGetCursorPos(out int x, out int y) ? new Point(x, y) : System.Windows.Forms.Cursor.Position;

	internal static bool ButtonDown() => (GetAsyncKeyState(1) & 0x8000) != 0 || (GetAsyncKeyState(2) & 0x8000) != 0;

	private delegate void WinEventProc(nint hook, uint ev, nint hwnd, int idObject, int idChild, uint thread, uint time);

	[StructLayout(LayoutKind.Sequential)]
	internal struct RECT
	{
		public int L, T, R, B;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct POINT
	{
		public int X, Y;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct WINDOWPLACEMENT
	{
		public int Length, Flags, Show;

		public POINT Min, Max;

		public RECT Normal;
	}

	[DllImport("user32.dll")] private static extern nint SetWinEventHook(uint min, uint max, nint mod, WinEventProc cb, uint pid, uint thread, uint flags);

	[DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint h);

	[DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint what, uint a, out int v, uint flags);

	[DllImport("user32.dll")] private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")] private static extern bool GetWindowRect(nint h, out RECT r);

	[DllImport("user32.dll")] private static extern bool GetWindowPlacement(nint h, ref WINDOWPLACEMENT p);

	[DllImport("user32.dll")] private static extern bool IsWindow(nint h);

	[DllImport("user32.dll")] private static extern bool IsWindowVisible(nint h);

	[DllImport("user32.dll")] private static extern bool IsZoomed(nint h);

	[DllImport("user32.dll")] private static extern bool IsIconic(nint h);

	[DllImport("user32.dll")] private static extern int GetWindowLong(nint h, int i);

	[DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint h);

	[DllImport("user32.dll")] private static extern short GetAsyncKeyState(int k);

	[StructLayout(LayoutKind.Sequential)] private struct CURSORINFO { public int Size, Flags; public nint Cursor; public int X, Y; }

	[DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CURSORINFO c);

	[DllImport("user32.dll")] private static extern nint LoadCursorW(nint inst, nint name);

	[DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint h, int n);

	[DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int cx, int cy, uint flags);

	[DllImport("user32.dll")] private static extern nint MonitorFromPoint(POINT p, uint flags);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string cls, string? title);

	[DllImport("user32.dll")] private static extern nint SendMessageTimeout(nint h, uint msg, nint w, nint l, uint flags, uint ms, out nint result);

	[DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint m, int type, out uint x, out uint y);

	[DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint h, int attr, out RECT r, int size);

	[DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint h, int attr, out int v, int size);
}
