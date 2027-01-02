#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Rectangle = System.Drawing.Rectangle;
using Screen = System.Windows.Forms.Screen;

namespace Win81Layer;

// Where the column stands on a screen. Px: the window (it ends where the screen or the bar does, so that a card slides out there and
// never over the next screen). Left, End: the free space beside and before the first card in it. Top: the first card is the upper one.
internal readonly record struct NoticesSpot(Rectangle Px, double Scale, bool Top, int Side, double Left, double End, double Wide, double Most, double Tall)
{
	internal const double Room = 72.0;   // beside the cards: for the shadow, the x and a card that is pulled the other way

	internal static NoticesSpot For(NoticesLook l, Rectangle bounds, Rectangle work, double scale, string edge, bool menuBar, bool list = false)
	{
		bool mac = l.Mac, metro = l.Metro, top = mac || metro || edge == "Top";
		int side = !mac && !metro && edge == "Left" ? -1 : 1;
		double beside = mac ? 14.0 : metro ? 0.0 : l.Aero ? 6.0 : 10.0, end = mac ? menuBar ? 8.0 : 14.0 : metro ? list ? 0.0 : 20.0 : l.Aero ? 6.0 : 10.0;
		int from = top ? Math.Max(work.Top, mac && menuBar ? bounds.Top + (int)Math.Round(TaskbarWindow.MenuHeight * scale) : bounds.Top) : work.Bottom;
		double high = (top ? work.Bottom - from : from - work.Top) / scale, wide = Math.Min(list ? mac ? 344.0 : metro ? 346.0 : l.Aero ? 320.0 : 376.0 : l.Wide, work.Width / scale - 32.0);
		double most = work.Height / scale / 2.0, tall = list ? high - end - (mac ? 14.0 : metro ? 0.0 : Math.Max(end, NoticesLook.Far)) : Math.Min(high - end - NoticesLook.Far, Math.Max(most, 560.0));
		int w = (int)Math.Ceiling((Room + wide + beside) * scale), h = Math.Min((int)Math.Ceiling((tall + end + NoticesLook.Far) * scale), (int)(high * scale));
		w = Math.Min(w, work.Width);
		return new NoticesSpot(new Rectangle(side > 0 ? work.Right - w : work.Left, top ? from : from - h, w, h), scale, top, side, side > 0 ? w / scale - beside - wide : beside, end, wide, most, tall);
	}

	internal static NoticesSpot On(NoticesLook l, Screen screen, bool list = false)
	{
		Rectangle work = TaskbarWorkArea.Current(screen);
		if (work.IsEmpty)
		{
			work = screen.WorkingArea;
		}
		AppSettings s = SettingsStore.FastSnapshot;
		if (!list && !l.Mac && !l.Metro && AskCard.Shown is { IsVisible: true, IsLoaded: true } ask)
		{
			Point a = ask.PointToScreen(default), b = ask.PointToScreen(new Point(ask.ActualWidth, ask.ActualHeight));
			work = Above(work, Rectangle.FromLTRB((int)a.X, (int)a.Y, (int)b.X, (int)b.Y));
		}
		return For(l, screen.Bounds, work, MonitorDpi.ScaleFor(screen.Bounds), TaskbarWindow.StartPlace(s).Edge, TaskbarWindow.WantsMenuBar(s), list);
	}

	// The question of a program that wants to come forward stands in the same corner: the cards begin over it.
	internal static Rectangle Above(Rectangle work, Rectangle ask) => work.IntersectsWith(ask) && ask.Right > work.Right - work.Width / 3 && ask.Top - work.Top > work.Height / 2 ? Rectangle.FromLTRB(work.Left, work.Top, work.Right, ask.Top) : work;

	internal double Snap(double v) => Math.Round(v * Scale) / Scale;
}

// Keeps a window exactly where it was meant to be.
internal static class NoticesPlaceOf
{
	internal static void Keep(nint w, Rectangle px)
	{
		if (w != 0 && GetWindowRect(w, out RECT r) && (r.Left, r.Top, r.Right, r.Bottom) != (px.Left, px.Top, px.Right, px.Bottom))
		{
			SetWindowPos(w, 0, px.Left, px.Top, px.Width, px.Height, 0x0014);
		}
	}

	// (a test window stays where it is, off the screen)
	internal static Rectangle Qa(nint w, Rectangle px) => GetWindowRect(w, out RECT r) ? new Rectangle(r.Left, r.Top, px.Width, px.Height) : px;

	internal static (int Wide, int High) Size(nint w) => GetWindowRect(w, out RECT r) ? (r.Right - r.Left, r.Bottom - r.Top) : default;

	[StructLayout(LayoutKind.Sequential)]
	private struct RECT
	{
		public int Left, Top, Right, Bottom;
	}

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint w, out RECT r);

	[DllImport("user32.dll")]
	private static extern bool SetWindowPos(nint w, nint after, int x, int y, int wide, int high, uint how);
}

// The list of cards for a screen reader.
internal sealed class NoticesStack : Canvas
{
	internal string Says = "Notifications";

	protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

	private sealed class Peer : FrameworkElementAutomationPeer
	{
		private readonly NoticesStack _s;

		internal Peer(NoticesStack s) : base(s) => _s = s;

		protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;

		protected override string GetNameCore() => _s.Says;

		protected override bool IsControlElementCore() => true;
	}
}

// The one window for banners. It is made with the first card and closed with the last one. It never becomes active by itself; each card
// in it is a piece of its own, and between them the mouse reaches what lies beneath. At rest one timer waits for the next end, no more.
internal sealed class NoticesColumn : Window, INoticesHome
{
	private sealed class Slot
	{
		internal required NoticesCard Card;

		internal readonly List<Notice> All = new List<Notice>();   // the newest first; more than one: a pile

		internal required Spring X, Y;   // X: away from its place, Y: from the corner

		internal Spring? Lift;           // (Windows 7 and calm movement: a short way up instead of a long one from the side)

		internal double Fade = 1.0, FadeTo = 1.0, FadeTime = 0.12;

		internal long First, Came, Ends = long.MaxValue;   // when it appeared, when its newest words did, when its time is over

		internal double Left = double.PositiveInfinity;    // ... what is left of it while the time stands still (ms)

		internal bool Leaves, AwayWhenUp, TakenBack;       // TakenBack: its program has withdrawn it, and somebody is still writing in it

		internal double Grab;                              // where it was when the hand came down on it, outward

		internal Notice N => All[0];

		internal bool Keeps => N.Stays || Card.Typed || Card.Writes || N.Rings;
	}

	internal const int AtMost = 3;

	private readonly NoticesSurface _of;

	private NoticesLook _l;

	private readonly NoticesSpot _spot;

	internal readonly Screen? Where;

	private readonly NoticesStack _stack = new NoticesStack();

	private readonly List<Slot> _slots = new List<Slot>();   // the one next to the corner first; those that leave are still in it

	private readonly List<Notice> _waiting = new List<Notice>();

	private readonly HashSet<NoticesCard> _holds = new HashSet<NoticesCard>();

	private readonly DispatcherTimer _clock = new DispatcherTimer(DispatcherPriority.Background), _away = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(400.0) };

	private ImageSource? _glass;

	private long _glassAt;

	private nint _glassOver;   // the window in front when it was made

	private readonly Rect _whole;   // (not Width and Height: a screen of another scale changes those for a moment)

	private NoticesKey? _pill;

	private readonly Spring _pillY = new Spring(0.0, 0.28 * NoticesCard.Slow, 1.0);

	private readonly TranslateTransform _pillPlace = new TranslateTransform();

	private double _pillTo = 1.0;

	private int _more;   // had no room since the column is there

	private bool _closed, _over;

	private readonly long _made = System.Diagnostics.Stopwatch.GetTimestamp();

	private static bool Tests => SettingsStore.ReadOnlyDiagnostics && !VmDiagnostics.Running;

	internal NoticesColumn(NoticesSurface of, NoticesLook look, NoticesSpot spot, Screen? where)
	{
		(_of, _l, _spot, Where) = (of, look, spot, where);
		Title = "Notifications";
		(WindowStyle, ResizeMode, AllowsTransparency, Background) = (WindowStyle.None, ResizeMode.NoResize, true, Brushes.Transparent);
		(ShowActivated, ShowInTaskbar, Topmost, Focusable, UseLayoutRounding, WindowStartupLocation) = (false, false, true, false, false, WindowStartupLocation.Manual);
		FontFamily = look.Face.FontFamily;
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		(Width, Height) = (spot.Px.Width / spot.Scale, spot.Px.Height / spot.Scale);
		(Left, Top) = Tests ? (-6000.0, -6000.0) : (spot.Px.Left / spot.Scale, spot.Px.Top / spot.Scale);
		_whole = new Rect(0.0, 0.0, Width, Height);
		(_stack.Width, _stack.Height) = (Width, Height);
		KeyboardNavigation.SetTabNavigation(_stack, KeyboardNavigationMode.Cycle);
		Content = _stack;
		_clock.Tick += delegate { TimeOver(); };
		_away.Tick += delegate { _away.Stop(); Free(); };
		SourceInitialized += delegate { Begin(); };
		Closed += delegate
		{
			_closed = true;
			_clock.Stop();
			_away.Stop();
			Frames.Stop(Step);
			ShellTheme.Changed -= Repaint;
			CompositionTarget.Rendering -= Drawn;
			_glass = null;
		};
		ShellTheme.Changed += Repaint;
	}

	private nint _window;

	private void Begin()
	{
		_window = new WindowInteropHelper(this).Handle;
		SetWindowLongPtrW(_window, -20, GetWindowLongPtrW(_window, -20) | NoActivate | 0x80);   // (never active, not among the windows)
		if (RenderOptions.ProcessRenderMode == RenderMode.Default && PresentationSource.FromVisual(this) is HwndSource { CompositionTarget: not null } source)
		{
			source.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;   // (the card needs 200 ms for the first picture of a new window)
		}
		// Before anything of it can be seen: what is recorded or shared does not have it. Set always, so it can never come too late.
		if (!SettingsStore.FastSnapshot.NoticesInRecordings && !SetWindowDisplayAffinity(_window, 0x11))
		{
			Logger.Log("Notices: not kept out of recordings: " + Marshal.GetLastWin32Error());
		}
		if (!Tests)
		{
			NoticesPlaceOf.Keep(_window, _spot.Px);   // (exactly, also on a screen of another scale)
		}
	}

	// It was made with the scale of the first screen: where another one begins, Windows and WPF make it larger or smaller by themselves.
	protected override void OnDpiChanged(DpiScale before, DpiScale now)
	{
		base.OnDpiChanged(before, now);
		Dispatcher.BeginInvoke(DispatcherPriority.Send, (Action)(() => NoticesPlaceOf.Keep(_window, Stand)));
	}

	private Rectangle Stand => Tests ? NoticesPlaceOf.Qa(_window, _spot.Px) : _spot.Px;

	protected override AutomationPeer OnCreateAutomationPeer() => new LatePeer(this, _shown == 0 ? TimeSpan.Zero : System.Diagnostics.Stopwatch.GetElapsedTime(_shown));

	private long _shown;

	// --- cards come -----------------------------------------------------------------------------------------------------------------

	private IEnumerable<Slot> Live => _slots.Where(static s => !s.Leaves);

	internal bool Any => Live.Any();

	internal bool Rings => Live.Any(static s => s.N.Rings);

	// Nothing moves under the hand.
	private bool Held => _over || _keyboard || _holds.Count > 0 || Live.Any(static s => s.Card.Pressed || s.Card.HasMenu);

	internal bool Has(string id) => Live.Any(s => s.All.Any(a => a.Id == id));

	internal bool Knows(string id) => Has(id) || _waiting.Any(w => w.Id == id);

	// The place the cards take on the screen, in pixels.
	internal Rectangle Px
	{
		get
		{
			double high = Extent, y = _spot.Top ? _spot.End : _whole.Height - _spot.End - high;
			return new Rectangle(_spot.Px.X + (int)(_spot.Left * _spot.Scale), _spot.Px.Y + (int)(y * _spot.Scale), (int)(_spot.Wide * _spot.Scale), (int)(high * _spot.Scale));
		}
	}

	// How far the cards reach from the corner (with the places that cleared ones have left).
	private double Extent => Live.Select(s => s.Y.Target + s.Card.High + _l.Gap).DefaultIfEmpty(0.0).Max();

	internal NoticeTaken Take(Notice n)
	{
		Slot? s = Live.FirstOrDefault(x => x.All.Any(a => a.Id == n.Id || n.Chat.Length > 0 && a.Chat == n.Chat && a.Program == n.Program));
		if (s != null && (!Held || s.All.Any(a => a.Id == n.Id)))
		{
			Renew(s, n);
			return NoticeTaken.InPlace;
		}
		if (Held && n.Rings)
		{
			NoticesSounds.For(n);
			return AtEnd(n);
		}
		if (Held)
		{
			int same = _waiting.FindIndex(w => w.Id == n.Id || n.Chat.Length > 0 && w.Chat == n.Chat && w.Program == n.Program);
			if (same >= 0)
			{
				_waiting[same] = n;
				return NoticeTaken.InPlace;
			}
			if (_waiting.Count >= AtMost)
			{
				_more++;
				Pill();
				return NoticeTaken.List;
			}
			_waiting.Add(n);
			NoticesSounds.For(n);
			Pill();
			return s != null ? NoticeTaken.InPlace : NoticeTaken.Card;
		}
		NoticeTaken t = Put(n);
		if (t == NoticeTaken.Card)
		{
			NoticesSounds.For(n);
		}
		return t;
	}

	// Somebody calls while the hand is on a card: it cannot wait, and nothing may move under the hand. So it comes at the far end, and the small word
	// goes on by one card. When that is over the edge of the screen it takes the place of the last one that nobody holds.
	private NoticeTaken AtEnd(Notice n)
	{
		NoticesCard card = new NoticesCard(_l, this, n, _spot.Wide, false);
		card.Say(n, 0, Math.Max(1, n.Count));
		double at = Extent;
		int place = _slots.Count;
		if (at + card.High > _spot.Tall)
		{
			if (Live.LastOrDefault(static s => !s.Keeps && !s.Card.Open && !s.Card.Over && !s.Card.Pressed && !s.Card.HasMenu) is Slot old)
			{
				(at, place) = (old.Y.Target, _slots.IndexOf(old));
				Leave(old, NoticeGone.NoRoom);
				place = Math.Min(place, _slots.Count);
			}
			else
			{
				at = Math.Max(0.0, _spot.Tall - card.High);   // (rather over one that is held than where nobody sees it)
			}
		}
		Slot made = New(card, n);
		_slots.Insert(place, made);
		Enter(made);
		made.Y.Jump(at);
		Position(made);
		Begin(made);
		Rests();
		Later(n);
		Tell(n);
		Settle();
		Move();
		return NoticeTaken.Card;
	}

	private static Slot New(NoticesCard card, Notice n)
	{
		Slot made = new Slot { Card = card, X = new Spring(0.0, 0.28 * NoticesCard.Slow, 1.0), Y = new Spring(0.0, 0.28 * NoticesCard.Slow, 1.0), First = Environment.TickCount64, Came = Environment.TickCount64 };
		made.All.Add(n);
		return made;
	}

	// The card that is there shows it now: the words change where they stand, its time begins anew, but it does not stay for ever.
	private void Renew(Slot s, Notice n)
	{
		int at = s.All.FindIndex(a => a.Id == n.Id || n.Chat.Length > 0 && a.Chat == n.Chat && a.Program == n.Program);
		bool other = s.All[at].Id != n.Id || !s.All[at].Lines.SequenceEqual(n.Lines) || s.All[at].Title != n.Title;
		s.All.RemoveAt(at);
		s.All.Insert(0, n);
		Say(s);
		if (other)
		{
			NoticesSounds.For(n);
			Tell(n.Hide ? NoticesWords.Say(n) : string.Join(" ", NoticesWords.Lines(n)), n.Id, false);
		}
		s.Came = Environment.TickCount64;
		Begin(s);
		Later(n);
	}

	internal NoticeTaken Change(string id, Notice n)
	{
		int w = _waiting.FindIndex(x => x.Id == id);
		if (w >= 0)
		{
			_waiting[w] = n;
			return NoticeTaken.InPlace;
		}
		Slot? s = Live.FirstOrDefault(x => x.All.Any(a => a.Id == id));
		if (s == null)
		{
			return NoticeTaken.List;
		}
		bool waited = s.N.Stays;
		s.All[s.All.FindIndex(a => a.Id == id)] = n;
		Say(s);
		if (waited && !s.N.Stays)
		{
			s.First = s.Came = Environment.TickCount64;   // (it has waited for somebody: its time begins now)
			Begin(s);
		}
		Later(n);
		return NoticeTaken.InPlace;
	}

	private static void Say(Slot s) => s.Card.Say(s.N, Math.Min(2, s.All.Count - 1), s.All.Sum(static a => Math.Max(1, a.Count)));

	private static bool Piles(Notice n) => n.Kind is NoticeKind.Program or NoticeKind.Balloon && n.Scenario == NoticeScenario.Normal && !n.Stays;

	private NoticeTaken Put(Notice n)
	{
		// from the third of one program on they make a pile: the newest in front, the others look out below it
		Slot[] same = Piles(n) ? Live.Where(s => s.N.Program == n.Program && Piles(s.N) && !s.Card.Open && !s.Card.Typed).ToArray() : Array.Empty<Slot>();
		if (same.Sum(static s => s.All.Count) >= 2)
		{
			Slot front = same[0];
			foreach (Slot s in same.Skip(1))
			{
				front.All.AddRange(s.All);
				s.Leaves = true;
				(s.FadeTo, s.FadeTime) = (0.0, 0.16);
				s.Card.IsHitTestVisible = false;
				Panel.SetZIndex(s.Card, -1);
				Aim(s.Y, front.Y.Target);
			}
			front.All.Insert(0, n);
			_slots.Remove(front);
			_slots.Insert(0, front);
			Say(front);
			front.Came = Environment.TickCount64;
			Begin(front);
			Settle();
			Later(n);
			Tell(n);
			return NoticeTaken.Card;
		}
		NoticesCard card = new NoticesCard(_l, this, n, _spot.Wide, false);
		card.Say(n, 0, Math.Max(1, n.Count));
		// no room: the oldest goes, unless nobody can have read it yet
		while (Live.Count() >= AtMost || Any && Live.Sum(s => s.Card.High + _l.Gap) + card.High > Math.Max(_spot.Most, card.High))
		{
			long now = Environment.TickCount64;
			Slot? old = Live.LastOrDefault(static s => !s.Keeps && !s.Card.Open);
			if (old == null || now - old.First < 2000)
			{
				_more++;
				Pill();
				return NoticeTaken.List;
			}
			Leave(old, now - old.Came >= Math.Min(5000.0, NoticesTime.Stay(old.N, Base) * 600.0) ? NoticeGone.Time : NoticeGone.NoRoom);
		}
		Slot made = New(card, n);
		_slots.Insert(0, made);
		Enter(made);
		Arrange(first: made);
		Begin(made);
		Later(n);
		Tell(n);
		Settle();
		return NoticeTaken.Card;
	}

	// The card gets its picture of what lies behind it, and the way it comes in.
	private void Enter(Slot made)
	{
		Fresh();
		_stack.Children.Add(made.Card);
		made.Card.Glass(_glass, _whole);
		Panel.SetZIndex(made.Card, 1);
		if (Motion.Enabled)
		{
			switch (Motion.Mode == MotionMode.Reduced ? StyleKind.Windows7 : _l.Kind)
			{
			case StyleKind.Windows7:
				made.X.Jump(0.0);
				(made.Fade, made.FadeTime) = (0.0, 0.12);
				made.Lift = new Spring(12.0, 0.25 * NoticesCard.Slow, 1.0) { Target = 0.0 };
				break;
			case StyleKind.Windows81:
				made.X.Value = 80.0 * _spot.Side;
				(made.Fade, made.FadeTime) = (0.0, 0.083);
				break;
			default:
				made.X.Value = Out;
				break;
			}
		}
	}

	// What lies behind may be another window by now. Looked at when a card comes, not by a clock: older than a second, or another window in front.
	// (When our cards may be recorded they would be in that picture themselves.)
	private void Fresh()
	{
		if (_shown == 0 || !_l.Glass || SettingsStore.FastSnapshot.NoticesInRecordings || _glass == null)
		{
			return;
		}
		nint front = GetForegroundWindow();
		if (Environment.TickCount64 - _glassAt < 1000 && front == _glassOver || GlassBack.Behind(_spot.Px, _l.Body, pieces: true) is not ImageSource now)
		{
			return;
		}
		(_glass, _glassAt, _glassOver) = (now, Environment.TickCount64, front);
		foreach (Slot s in _slots)
		{
			s.Card.Glass(now, _whole, soft: true);
		}
	}

	private double Out => (_spot.Wide + (_whole.Width - _spot.Left - _spot.Wide) + NoticesLook.Far) * _spot.Side;

	private static double Base => _base;

	private static double _base = 5.0;

	private void Tell(Notice n) => Tell(NoticesWords.Say(n), n.Id, n.Scenario is NoticeScenario.Urgent or NoticeScenario.Call or NoticeScenario.Alarm);

	// The first card is there before its window is: a screen reader would not hear it. So it is said with its first picture.
	private void Tell(string words, string id, bool important)
	{
		if (_seen)
		{
			NoticesSay.Out(_stack, words, id, important);
		}
		else
		{
			_says.Add((words, id, important));
		}
	}

	private readonly List<(string Words, string Id, bool Important)> _says = new List<(string, string, bool)>();

	private bool _seen;

	// Shows the window with its first card: the picture behind it is taken before it is there.
	internal void Present()
	{
		_base = NoticesTime.Base;
		if (_l.Glass)
		{
			_glass = GlassBack.Behind(_spot.Px, _l.Body, pieces: true);
			(_glassAt, _glassOver) = (Environment.TickCount64, GetForegroundWindow());
		}
		_shown = System.Diagnostics.Stopwatch.GetTimestamp();
		foreach (Slot s in _slots)
		{
			s.Card.Glass(_glass, _whole);
		}
		Rests();
		Show();
		if (!Tests)
		{
			NoticesPlaceOf.Keep(_window, _spot.Px);
		}
	}

	// --- places ----------------------------------------------------------------------------------------------------------------------

	private static void Aim(Spring s, double to)
	{
		if (Motion.Enabled)
		{
			s.Target = to;
		}
		else
		{
			s.Jump(to);
		}
	}

	// Each live card gets its place, counted from the corner; the one that has just come is there at once.
	private void Arrange(Slot? first = null)
	{
		Rests();
		double at = 0.0;
		foreach (Slot s in Live)
		{
			if (s == first)
			{
				s.Y.Jump(at);
			}
			else
			{
				Aim(s.Y, at);
			}
			at += s.Card.High + _l.Gap;
		}
		foreach (Slot s in _slots)
		{
			Position(s);
		}
		Aim(_pillY, at);
		PillAt();
		if (first == null)
		{
			Move();
		}
	}

	private void Position(Slot s)
	{
		double lift = s.Lift?.Value ?? 0.0, y = _spot.Top ? _spot.End + s.Y.Value - lift : _whole.Height - _spot.End - s.Y.Value - s.Card.Tall + lift, x = _spot.Left + s.X.Value;
		s.Card.At(s.X.Resting ? _spot.Snap(x) : x, _spot.Snap(y));
		double far = Math.Abs(s.X.Value), near = s.Card.IsDragged ? 1.0 - 0.4 * Math.Clamp(far / _spot.Wide, 0.0, 1.0) * (Math.Sign(s.X.Value) == _spot.Side ? 1.0 : 0.0) : 1.0;
		s.Card.Opacity = Math.Clamp(s.Fade, 0.0, 1.0) * near;
	}

	public void Move()
	{
		if (!_closed)
		{
			Frames.Run(Step);
		}
	}

	private bool Step(double dt)
	{
		if (_closed)
		{
			return false;
		}
		bool more = false;
		foreach (Slot s in _slots.ToArray())
		{
			bool moves = s.X.Step(dt) | s.Y.Step(dt);
			if (moves && _rests && _spot.Px.Contains(_rest.X, _rest.Y))
			{
				_still = Environment.TickCount64 + 350;
			}
			moves |= s.Card.Step(dt);
			if (s.Lift != null)
			{
				moves |= s.Lift.Step(dt);
			}
			if (s.Fade != s.FadeTo)
			{
				double by = dt / Math.Max(0.01, s.FadeTime);
				s.Fade = s.Fade < s.FadeTo ? Math.Min(s.FadeTo, s.Fade + by) : Math.Max(s.FadeTo, s.Fade - by);
				moves |= s.Fade != s.FadeTo;
			}
			Position(s);
			if (s.Leaves && (s.Fade <= 0.0 || s.X.Resting && Math.Abs(s.X.Value) >= Math.Abs(Out) - 1.0))
			{
				_slots.Remove(s);
				_stack.Children.Remove(s.Card);
				continue;
			}
			more |= moves;
		}
		more |= PillStep(dt);
		if (_slots.Count == 0 && _waiting.Count == 0)
		{
			End();
			return false;
		}
		return more;
	}

	private void End()
	{
		if (!_closed)
		{
			GiveKeyboardBack();
			Close();
		}
	}

	// --- cards go ---------------------------------------------------------------------------------------------------------------------

	private enum Way { Side, Shrink, Flick }

	// why: what the engine hears; null: it knows already.
	private void Leave(Slot s, NoticeGone? why, Way way = Way.Side, double speed = 0.0)
	{
		if (s.Leaves)
		{
			return;
		}
		s.Leaves = true;
		s.Ends = long.MaxValue;
		s.Card.IsHitTestVisible = false;
		_holds.Remove(s.Card);
		Panel.SetZIndex(s.Card, 0);
		if (why is NoticeGone gone)
		{
			foreach (Notice n in s.All.Skip(s.TakenBack ? 1 : 0))
			{
				Notices.Engine.Gone(n, gone);
			}
		}
		bool slide = way == Way.Flick || way == Way.Side && !_l.Metro && !_l.Aero;
		if (!Motion.Enabled)
		{
			_slots.Remove(s);
			_stack.Children.Remove(s.Card);
		}
		else if (slide && Motion.Mode != MotionMode.Reduced)
		{
			s.X = new Spring(s.X.Value, 0.20 * NoticesCard.Slow, 1.0) { Speed = speed != 0.0 ? speed : s.X.Speed, Target = Out };
		}
		else
		{
			(s.FadeTo, s.FadeTime) = (0.0, 0.10);
			if (way == Way.Shrink && Motion.AllowScale && !_l.Metro && !_l.Aero)
			{
				s.Card.Shrink();
			}
			else if (_l.Metro && way == Way.Side)
			{
				s.X = new Spring(s.X.Value, 0.10, 1.0) { Target = 40.0 * _spot.Side };
			}
		}
		if (!Rings)
		{
			NoticesSounds.Quiet();
		}
		if (_keyboard && (!Any || _writes == s.Card))
		{
			GiveKeyboardBack();   // (somebody has answered in this one: the others have nothing to do with the keyboard)
		}
		else if (_keyboard && _at == s.Card)
		{
			Go(Live.OrderBy(x => Math.Abs(x.Y.Target - s.Y.Target)).First().Card);
		}
		if (_slots.Count == 0 && _waiting.Count == 0)
		{
			Settle();
			// (no movement: gone in one picture, and not from within a call of a card. By then another one may have come)
			Dispatcher.BeginInvoke(delegate
			{
				if (_slots.Count == 0 && _waiting.Count == 0)
				{
					End();
				}
			});
			return;
		}
		if (!Held)
		{
			Arrange();
		}
		Settle();
		Move();
		Arm();
		if (!Any && _waiting.Count > 0)
		{
			_away.Stop();
			_away.Start();
		}
	}

	internal void Away(string id)
	{
		_waiting.RemoveAll(n => n.Id == id);
		Slot? s = Live.FirstOrDefault(x => x.All.Any(a => a.Id == id));
		if (s == null)
		{
			Pill();
			return;
		}
		if (s.N.Id == id && (s.Card.Typed || s.Card.Writes))
		{
			s.TakenBack = true;
			s.Card.TakenBack();   // (what somebody has written is not taken from him)
			return;
		}
		if (s.All.Count > 1)
		{
			s.All.RemoveAll(a => a.Id == id);
			Say(s);
			return;
		}
		if (s.Card.Pressed)
		{
			s.AwayWhenUp = true;   // (not from under the finger)
			return;
		}
		Leave(s, null, Way.Shrink);
	}

	// why null: everybody knows. Otherwise each one is told.
	internal void AllAway(NoticeGone? why)
	{
		foreach (Notice n in _waiting)
		{
			if (why != null)
			{
				Notices.Engine.Gone(n, NoticeGone.NoRoom);
			}
		}
		_waiting.Clear();
		_holds.Clear();
		_over = false;
		foreach (Slot s in Live.ToArray())
		{
			Leave(s, why);
		}
		if (_slots.Count == 0)
		{
			End();
		}
	}

	// The cards of a storm make room for the one that counts them.
	internal void Join(Func<Notice, bool> which)
	{
		foreach (Notice n in _waiting.Where(which).ToArray())
		{
			_waiting.Remove(n);
			Notices.Engine.Gone(n, NoticeGone.NoRoom);
		}
		foreach (Slot s in Live.Where(s => s.All.All(which) && !s.Keeps && !s.Card.Open).ToArray())
		{
			Leave(s, NoticeGone.NoRoom, Way.Shrink);
		}
	}

	internal bool CanJoin => !Held;

	internal void UserIsBack()
	{
		foreach (Slot s in Live.Where(static s => s.N.Kind == NoticeKind.Summary && s.N.Stays).ToArray())
		{
			s.All[0] = s.N with { Stays = false };
			s.Card.Say(s.N, 0, 1);
			s.First = s.Came = Environment.TickCount64;
			Begin(s);
		}
	}

	// --- time --------------------------------------------------------------------------------------------------------------------------

	private void Begin(Slot s)
	{
		long now = Environment.TickCount64;
		s.TakenBack = false;
		double ms = s.N.Stays ? double.PositiveInfinity : NoticesTime.Stay(s.N, Base) * 1000.0;
		if (!double.IsInfinity(ms) && s.Came != s.First)
		{
			// (words that change again and again do not keep it there for ever)
			ms = Math.Min(ms, Math.Max(1500.0, s.First + Math.Max(30000.0, Base * 1000.0) - now));
		}
		s.Left = ms;
		s.Ends = double.IsInfinity(ms) ? long.MaxValue : now + (long)ms;
		Arm();
	}

	// One timer for all, for the nearest end. None while the time stands still.
	private void Arm()
	{
		_clock.Stop();
		if (_closed || Held)
		{
			return;
		}
		long next = Live.Where(static s => !s.Keeps).Select(static s => s.Ends).DefaultIfEmpty(long.MaxValue).Min();
		if (next != long.MaxValue)
		{
			_clock.Interval = TimeSpan.FromMilliseconds(Math.Clamp(next - Environment.TickCount64, 1, int.MaxValue / 2));
			_clock.Start();
		}
	}

	internal void TimeOver()
	{
		_clock.Stop();
		if (Held || _closed)
		{
			return;
		}
		long now = Environment.TickCount64, touch = NoticesTime.LastTouch;
		foreach (Slot s in Live.Where(s => !s.Keeps && s.Ends <= now + 8).ToArray())
		{
			Leave(s, touch >= s.First ? NoticeGone.Time : NoticeGone.Nobody);
		}
		Arm();
	}

	// The time stands still for all while the hand is on one of them.
	private void Pause()
	{
		if (!_paused)
		{
			_paused = true;
			_clock.Stop();
			long now = Environment.TickCount64;
			foreach (Slot s in Live)
			{
				s.Left = s.Ends == long.MaxValue ? double.PositiveInfinity : Math.Max(0.0, s.Ends - now);
			}
		}
	}

	private bool _paused;

	private void Resume()
	{
		if (!_paused || Held)
		{
			return;
		}
		_paused = false;
		long now = Environment.TickCount64;
		foreach (Slot s in Live)
		{
			s.Ends = double.IsPositiveInfinity(s.Left) ? long.MaxValue : now + (long)Math.Max(1500.0, s.Left);
		}
		Arm();
	}

	// The hand has been away for a moment: gaps close, and what has waited comes.
	internal void Free()
	{
		if (Held || _closed)
		{
			return;
		}
		Resume();
		Arrange();
		Notice[] all = _waiting.ToArray();
		_waiting.Clear();
		foreach (Notice n in all)
		{
			Slot? s = Live.FirstOrDefault(x => x.All.Any(a => a.Id == n.Id || n.Chat.Length > 0 && a.Chat == n.Chat && a.Program == n.Program));
			if (s != null)
			{
				Renew(s, n);
			}
			else if (Put(n) != NoticeTaken.Card)
			{
				Notices.Engine.Gone(n, NoticeGone.NoRoom);
			}
		}
		Settle();
		Move();
		if (_slots.Count == 0)
		{
			End();
		}
	}

	private void Settle()
	{
		_of.Changed();
		Pill();
	}

	// --- the small word at the far end --------------------------------------------------------------------------------------------------

	private void Pill()
	{
		string words = _waiting.Count > 0 ? _waiting.Count + " new" : _more > 0 && Any ? _more + " more in the list" : "";
		if (words.Length == 0)
		{
			if (_pill != null)
			{
				_pillTo = 0.0;
				_pill.IsHitTestVisible = false;
				Move();
				if (!Motion.Enabled)
				{
					PillStep(1.0);
				}
			}
			return;
		}
		Aim(_pillY, Extent);
		if (_pill == null)
		{
			_pill = new NoticesKey(_l, NoticesForm.Small, "", NoticesSign.None, "", delegate
			{
				if (_waiting.Count > 0)
				{
					_over = false;
					_holds.Clear();
					Free();
				}
				else
				{
					ShowList();
				}
			})
			{ Main = true, RenderTransform = _pillPlace, Opacity = Motion.Enabled ? 0.0 : 1.0 };
			_pillY.Jump(_pillY.Target);
			_stack.Children.Add(_pill);
		}
		(_pillTo, _pill.IsHitTestVisible) = (1.0, true);
		if (_pill.Word != words)
		{
			_pill.Word = words;
			_pill.Names(_waiting.Count > 0 ? "Show " + words : words);
			(_pill.Width, _pill.Height) = (_pill.Want, _pill.High);
		}
		PillAt();
		Move();
	}

	private void PillAt()
	{
		if (_pill != null)
		{
			double y = _pillY.Value;
			(_pillPlace.X, _pillPlace.Y) = (_spot.Snap(_spot.Left + (_spot.Wide - _pill.Width) / 2.0), _spot.Snap(_spot.Top ? _spot.End + y : _whole.Height - _spot.End - y - _pill.Height));
		}
	}

	// It moves with the cards, and comes and goes softly.
	private bool PillStep(double dt)
	{
		if (_pill == null)
		{
			return false;
		}
		bool more = _pillY.Step(dt);
		if (_pill.Opacity != _pillTo)
		{
			_pill.Opacity = _pill.Opacity < _pillTo ? Math.Min(_pillTo, _pill.Opacity + dt / 0.12) : Math.Max(_pillTo, _pill.Opacity - dt / 0.12);
			more |= _pill.Opacity != _pillTo;
		}
		PillAt();
		if (_pillTo == 0.0 && _pill.Opacity == 0.0)
		{
			_stack.Children.Remove(_pill);
			_pill = null;
			return false;
		}
		return more;
	}

	// --- what cards ask for (INoticesHome) ------------------------------------------------------------------------------------------------

	private Slot? Of(NoticesCard c) => _slots.FirstOrDefault(s => s.Card == c);

	public void Click(NoticesCard c) => c.Do(-1);

	public void Done(NoticesCard c)
	{
		if (Of(c) is Slot s)
		{
			// (the others of a pile are still unread: they stay, one card less)
			if (s.All.Count > 1)
			{
				s.All.RemoveAt(0);
				Say(s);
				s.Came = Environment.TickCount64;
				Begin(s);
				if (_writes == c)
				{
					GiveKeyboardBack();   // (answered: see Leave)
				}
				return;
			}
			Leave(s, null);
		}
	}

	public void Clear(NoticesCard c)
	{
		if (Of(c) is Slot { Leaves: false } s)
		{
			if (s.N.Kind is NoticeKind.Summary)
			{
				Leave(s, NoticeGone.Hand, Way.Shrink);
				return;
			}
			foreach (Notice n in s.All)
			{
				NoticesDrafts.Drop(n);
			}
			Notices.Engine.Clear(s.All.Where(static n => n.Kind != NoticeKind.Shell).Select(static n => n.Id).ToArray());
			Leave(s, s.N.Kind == NoticeKind.Shell ? NoticeGone.Hand : null, Way.Shrink);
		}
	}

	public void PutAway(NoticesCard c)
	{
		if (Of(c) is Slot s)
		{
			Leave(s, NoticeGone.Hand);
		}
	}

	public void Grown(NoticesCard c)
	{
		if (Of(c) is { Leaves: false })
		{
			Arrange();
		}
	}

	private NoticesCard? _writes;   // the keyboard came with a click into the field of this one: it goes with it

	public void Write(NoticesCard c)
	{
		if (!_keyboard || _writes != null)
		{
			_writes = c;
		}
		TakeKeyboard();
	}

	public void LeftField(NoticesCard c)
	{
		if (_writes == c && !c.Typed)
		{
			GiveKeyboardBack();
		}
	}

	public void Hold(NoticesCard c, bool on)
	{
		if (on)
		{
			_holds.Add(c);
			Pause();
		}
		else if (_holds.Remove(c) || !Held)
		{
			Slip();
		}
	}

	public void ShowList() => _of.ToggleList(Where);

	// Nobody meant to click what has just slid under a pointer that stood still.
	public bool Press(NoticesCard c)
	{
		Look();
		return Environment.TickCount64 >= (_rests ? Math.Max(_until, _still) : _until) && Of(c) is { Leaves: false };
	}

	private long _until, _still;   // _still: for a pointer that has not moved, and for as long as the cards do

	public void Grab(NoticesCard c, bool on)
	{
		if (Of(c) is not Slot s || s.Leaves)
		{
			return;
		}
		if (on)
		{
			double x = s.X.Value * _spot.Side;
			s.Grab = x >= 0.0 ? x : x / 0.55 / Math.Max(0.05, 1.0 + x / 60.0);   // (pulled the other way it gives less than the hand: see below)
			s.X.Jump(s.X.Value);
			return;
		}
		(c.IsDragged, s.Grab) = (false, 0.0);
		if (s.AwayWhenUp)
		{
			Dispatcher.BeginInvoke(Slip);   // (unless this was a click, which does its work first)
			return;
		}
		Return(s, 0.0);
	}

	private void Return(Slot s, double speed)
	{
		if (Motion.Enabled)
		{
			if (s.X.Value != 0.0 || speed != 0.0)
			{
				s.X = new Spring(s.X.Value, 0.28 * NoticesCard.Slow, 1.0) { Speed = speed, Target = 0.0 };
				Move();
			}
		}
		else
		{
			s.X.Jump(0.0);
			Position(s);
		}
	}

	public bool Drag(NoticesCard c, double by, double speed, bool end)
	{
		if (Of(c) is not Slot s || s.Leaves)
		{
			return false;
		}
		int side = _spot.Side;
		double x = s.Grab + by * side;   // outward
		double to = x >= 0.0 ? x : x * 0.55 / (1.0 + Math.Abs(x) * 0.55 / 60.0);
		if (!end)
		{
			c.IsDragged = true;
			s.X.Jump(to * side);
			Position(s);
			return true;
		}
		(c.IsDragged, s.Grab) = (false, 0.0);
		if (s.AwayWhenUp)
		{
			Leave(s, null, Way.Flick, speed);
		}
		else if (x > 0.0 && (x + speed * side * 0.12 > 0.4 * _spot.Wide || speed * side > 900.0))
		{
			Leave(s, NoticeGone.Hand, Way.Flick, speed);
		}
		else
		{
			Return(s, speed);
		}
		return true;
	}

	// --- pointer over the column ----------------------------------------------------------------------------------------------------------

	// Where the pointer was when a card last came or moved. As long as it lies there a card has come to it, and not the other way round: then nobody
	// points at anything, the time goes on, and for a third of a second a click is not meant for what has just slid under it.
	private (int X, int Y) _rest;

	private bool _rests;

	internal static (int X, int Y)? QaPointer;

	private static (int X, int Y) Pointer
	{
		get
		{
			if (Tests)
			{
				return QaPointer ?? (-30000, -30000);
			}
			GetCursorPos(out POINT p);
			return (p.X, p.Y);
		}
	}

	private void Rests()
	{
		if (_over)
		{
			return;
		}
		(_rest, _rests) = (Pointer, true);
		if (_spot.Px.Contains(_rest.X, _rest.Y))
		{
			_until = Environment.TickCount64 + 350;
		}
	}

	// The pointer is over the column: does somebody point?
	private void Look()
	{
		if (_rests)
		{
			(int x, int y) = Pointer;
			_rests = Math.Abs(x - _rest.X) < 3 && Math.Abs(y - _rest.Y) < 3;
		}
	}

	public bool Points
	{
		get
		{
			Look();
			if (!_rests)
			{
				PointerOn(true);
			}
			return !_rests;
		}
	}

	protected override void OnMouseEnter(MouseEventArgs e)
	{
		base.OnMouseEnter(e);
		_ = Points;
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		_ = Points;
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		base.OnMouseLeave(e);
		PointerOn(false);
	}

	internal void PointerOn(bool on)
	{
		if (on == _over)
		{
			return;
		}
		_over = on;
		if (on)
		{
			_away.Stop();
			Pause();
		}
		else
		{
			Slip();
		}
	}

	private void Slip()
	{
		foreach (Slot s in Live.Where(static s => (s.AwayWhenUp || s.TakenBack && !s.Card.Typed && !s.Card.Writes) && !s.Card.Pressed).ToArray())
		{
			if (s.TakenBack && s.All.Count > 1)
			{
				s.TakenBack = false;
				s.All.RemoveAt(0);   // (the others under it are still there)
				Say(s);
				continue;
			}
			Leave(s, null, Way.Shrink);
		}
		if (!Held)
		{
			_away.Stop();
			_away.Start();
		}
	}

	protected override void OnMouseUp(MouseButtonEventArgs e)
	{
		base.OnMouseUp(e);
		Slip();
	}

	// Over a pile the wheel goes through its cards, one for each notch.
	protected override void OnMouseWheel(MouseWheelEventArgs e)
	{
		base.OnMouseWheel(e);
		if (Live.FirstOrDefault(static s => s.Card.IsMouseOver && s.All.Count > 1) is Slot s)
		{
			e.Handled = true;
			if (e.Delta < 0)
			{
				s.All.Add(s.All[0]);
				s.All.RemoveAt(0);
			}
			else
			{
				s.All.Insert(0, s.All[^1]);
				s.All.RemoveAt(s.All.Count - 1);
			}
			Say(s);
		}
	}

	// --- keyboard --------------------------------------------------------------------------------------------------------------------------

	private const nint NoActivate = 0x08000000;

	private bool _keyboard, _escaped;

	private nint _before;

	internal bool HasKeyboard => _keyboard;

	private long _wanted;   // until then the window may still become active, because we have asked for it

	internal static bool QaRefused;   // (Windows does not give us the keyboard)

	// Only when somebody asks for it: a key for it, or a click into an answer field. Windows may say no, or not yet: then nothing waits for a hand
	// that is not there, and when the window becomes active after all it has the keyboard.
	private void TakeKeyboard()
	{
		if (_keyboard)
		{
			return;
		}
		_keyboard = true;
		Pause();
		if (Tests)
		{
			if (QaRefused)
			{
				Refused();
			}
			return;
		}
		nint front = GetForegroundWindow();
		if (front != _window)
		{
			_before = front;
		}
		SetWindowLongPtrW(_window, -20, GetWindowLongPtrW(_window, -20) & ~NoActivate);
		Focusable = true;
		if (!Activate() && GetForegroundWindow() != _window)
		{
			nint w = _window;
			ForegroundBroker.Run(GetWindowThreadProcessId(front, out _), front, () => SetForegroundWindow(w), 150);
			if (GetForegroundWindow() != w)
			{
				Refused();
			}
		}
	}

	private void Refused()
	{
		(NoticesCard? writes, nint before) = (_writes, _before);
		LoseKeyboard();
		(_writes, _before, _wanted) = (writes, before, Environment.TickCount64 + 1500);
	}

	protected override void OnActivated(EventArgs e)
	{
		base.OnActivated(e);
		Active();
	}

	internal void Active()
	{
		if (_keyboard || _closed || Environment.TickCount64 > _wanted)
		{
			return;
		}
		(_keyboard, _wanted) = (true, 0);
		Pause();
		if (_writes == null && Live.FirstOrDefault(s => s.Card == _at)?.Card is NoticesCard c)
		{
			Go(c);
		}
	}

	private void GiveKeyboardBack()
	{
		if (!_keyboard)
		{
			return;
		}
		nint back = _before;
		bool front = !Tests && GetForegroundWindow() == _window;
		LoseKeyboard();
		if (front && back != 0)
		{
			SetForegroundWindow(back);
		}
	}

	private void LoseKeyboard()
	{
		(_keyboard, _escaped, _before, _writes, _wanted) = (false, false, 0, null, 0);
		foreach (Slot s in _slots)
		{
			s.Card.ShowRing(false);
			if (!s.Card.IsMouseOver || !_over)
			{
				s.Card.Look_(false);
			}
		}
		if (!_closed)
		{
			SetWindowLongPtrW(_window, -20, GetWindowLongPtrW(_window, -20) | NoActivate);
			Slip();
		}
	}

	protected override void OnDeactivated(EventArgs e)
	{
		base.OnDeactivated(e);
		if (_keyboard && !Live.Any(static s => s.Card.HasMenu))
		{
			Keyboard.ClearFocus();
			LoseKeyboard();
		}
	}

	private NoticesCard? _at;

	internal NoticesCard? QaAt => _at;

	internal void Next()
	{
		Slot[] all = Live.ToArray();
		if (all.Length == 0)
		{
			return;
		}
		int i = _keyboard ? Array.FindIndex(all, s => s.Card == _at) + 1 : 0;
		_writes = null;
		TakeKeyboard();
		if (_keyboard)
		{
			Go(all[i % all.Length].Card);
		}
		else
		{
			_at = all[0].Card;   // (it goes there when the window becomes active)
		}
	}

	private void Go(NoticesCard c)
	{
		if (_at != null && _at != c)
		{
			_at.ShowRing(false);
			if (!_at.IsMouseOver || !_over)
			{
				_at.Look_(false);
			}
		}
		_at = c;
		c.Focus();
		c.Look_(true);
		c.ShowRing(true);
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		base.OnKeyDown(e);
		if (!e.Handled && e.OriginalSource is not TextBox)
		{
			e.Handled = Key_(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers, e.OriginalSource is NoticesCard);
		}
	}

	internal bool Key_(Key key, ModifierKeys with, bool onCard)
	{
		Slot[] all = Live.ToArray();
		NoticesCard? c = _at != null && all.Any(s => s.Card == _at) ? _at : all.FirstOrDefault()?.Card;
		if (c == null)
		{
			return false;
		}
		bool escaped = _escaped;
		_escaped = false;
		int i = Array.FindIndex(all, s => s.Card == c);
		switch (key)
		{
		case Key.Escape:
			if (escaped)
			{
				GiveKeyboardBack();
				return true;
			}
			_escaped = true;
			if (all.Length > 1)
			{
				Go(all[i + 1 < all.Length ? i + 1 : i - 1].Card);
			}
			PutAway(c);
			return true;
		case Key.Up or Key.Down when with == 0:
		{
			// (by the eye: down is down, whichever end the column begins at)
			int to = i + (key == Key.Down == _spot.Top ? 1 : -1);
			if (to >= 0 && to < all.Length)
			{
				Go(all[to].Card);
			}
			return true;
		}
		case Key.Left or Key.Right when with == 0:
			if (Keyboard.FocusedElement is UIElement at)
			{
				at.MoveFocus(new TraversalRequest(key == Key.Right ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous));
			}
			return true;
		}
		if (key == Key.Delete && with == 0 && all.Length > 1)
		{
			Go(all[i + 1 < all.Length ? i + 1 : i - 1].Card);
			Clear(c);
			return true;
		}
		return (onCard || key is not (Key.Enter or Key.Space)) && c.Key_(key, with);
	}

	// --- light and dark, first picture -------------------------------------------------------------------------------------------------------

	private void Repaint(object? sender, EventArgs e) => Dispatcher.BeginInvoke(delegate
	{
		if (_closed)
		{
			return;
		}
		_l = new NoticesLook(ShellStyle.Now, GlassBack.On);
		foreach (Slot s in Live.ToArray())
		{
			if (s.Card.Writes)
			{
				continue;   // (nobody is thrown out of his sentence for a colour)
			}
			NoticesCard c = new NoticesCard(_l, this, s.N, _spot.Wide, false);
			c.Glass(_l.Glass ? _glass : null, _whole);
			_stack.Children.Remove(s.Card);
			_stack.Children.Add(c);
			_holds.Remove(s.Card);
			bool open = s.Card.Open;
			(_at, _writes) = (_at == s.Card ? c : _at, _writes == s.Card ? c : _writes);
			s.Card = c;
			Say(s);
			if (open)
			{
				c.Unfold(true);
			}
			if (_keyboard && _at == c && _writes == null)
			{
				Go(c);
			}
		}
		Arrange();
	});

	private readonly List<(Notice N, int Pictures)> _soon = new List<(Notice, int)>();

	// It counts as shown with the second picture after it was handed over: then the first one is on the screen.
	private void Later(Notice n)
	{
		if (_soon.Count == 0)
		{
			CompositionTarget.Rendering += Drawn;
		}
		_soon.Add((n, 0));
	}

	private void Drawn(object? sender, EventArgs e)
	{
		if (_shown == 0)
		{
			return;
		}
		for (int i = _soon.Count - 1; i >= 0; i--)
		{
			if (_soon[i].Pictures == 0)
			{
				_soon[i] = (_soon[i].N, 1);
				continue;
			}
			Notice n = _soon[i].N;
			_soon.RemoveAt(i);
			if (!_seen)
			{
				_seen = true;
				foreach ((string words, string id, bool important) in _says)
				{
					NoticesSay.Out(_stack, words, id, important);
				}
				_says.Clear();
			}
			if (QaFirstMs == 0.0)
			{
				QaFirstMs = System.Diagnostics.Stopwatch.GetElapsedTime(_made).TotalMilliseconds;
			}
			if (!(n.Kind == NoticeKind.Summary && n.Id.StartsWith(NoticesSurface.Storms, StringComparison.Ordinal)))
			{
				Notices.Engine.Drawn(n);
			}
		}
		if (_soon.Count == 0)
		{
			CompositionTarget.Rendering -= Drawn;
		}
	}

	// --- diagnostics ------------------------------------------------------------------------------------------------------------------------

	internal double QaFirstMs { get; private set; }

	internal nint QaWindow => _window;

	internal NoticesSpot QaSpot => _spot;

	internal NoticesCard[] QaCards => Live.Select(static s => s.Card).ToArray();

	internal double[] QaPlacesY => Live.Select(s => s.Y.Target).ToArray();

	internal string QaPill => _pillTo > 0.0 ? _pill?.Word ?? "" : "";

	internal (double Y, double To, double Opacity) QaPillAt => (_pillY.Value, _pillY.Target, _pill?.Opacity ?? 0.0);

	internal void QaGlassOld() => _glassAt -= 2000;

	internal NoticesKey? QaPillKey => _pill;

	internal bool QaTicks => _clock.IsEnabled || _away.IsEnabled;

	internal double QaLeft(int i) => Live.ElementAt(i) is Slot s ? _paused ? s.Left : s.Ends == long.MaxValue ? double.PositiveInfinity : s.Ends - Environment.TickCount64 : 0.0;

	internal double QaX(int i) => Live.ElementAt(i).X.Value;

	// Everything at the end of its way.
	internal void QaSettle()
	{
		for (int i = 0; i < 200 && Step(0.04); i++)
		{
		}
	}

	internal void QaTimeIsOver()
	{
		foreach (Slot s in Live)
		{
			s.Ends = Environment.TickCount64;
		}
		TimeOver();
	}

	internal void QaOlder(long ms)
	{
		foreach (Slot s in Live)
		{
			s.First -= ms;
			s.Came -= ms;
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct POINT
	{
		public int X;
		public int Y;
	}

	[DllImport("user32.dll")]
	private static extern bool GetCursorPos(out POINT at);

	[DllImport("user32.dll")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")]
	private static extern bool SetForegroundWindow(nint w);

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint w, out uint process);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool SetWindowDisplayAffinity(nint w, uint affinity);

	[DllImport("user32.dll")]
	private static extern nint GetWindowLongPtrW(nint window, int index);

	[DllImport("user32.dll")]
	private static extern nint SetWindowLongPtrW(nint window, int index, nint value);
}
