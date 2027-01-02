#nullable enable

using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using Application = System.Windows.Application;
using SystemParameters = System.Windows.SystemParameters;

namespace Win81Layer;

// Where a minimized window goes. Windows asks the shell for the place just before it moves the window, and its own picture
// of it then flies there: with the place of the app's icon in our bar that costs nothing. With the macOS style a window whose
// button or icon is clicked is poured into the icon, and pours out of it again when it comes back: the compositor draws it
// in strips, nothing of it is copied, and the thread and the window for it exist only for that part of a second.
internal static class Genie
{
	internal enum How
	{
		Windows,
		Scale,
		Pour
	}

	internal static How? QaHow;

	// (reduced motion in the new design of the macOS style: Windows alone, and with its own switch off it does not move a window)
	internal static How Effect => QaHow ?? (Motion.Still ? How.Windows : Of(SettingsStore.Peek()));

	internal static How Of(AppSettings s) => (s.MinimizeEffect ?? (TaskbarWindow.WantsMenuBar(s) ? "genie" : "scale")) switch
	{
		"genie" => How.Pour,
		"windows" => How.Windows,
		_ => How.Scale
	};

	private const double Lasts = 280.0, BackLasts = 240.0;

	// How many strips there are at most, and how few it may come down to. What a strip costs the compositor grows with the
	// size of the window: 263 of them over a whole screen left out every other picture at 144 Hz.
	internal const int Cap = 72, Least = 32;

	// So many it takes on this computer: fewer as soon as pictures come late, more again when they all come in time.
	internal static int Now = Cap;

	internal static int? QaMost;

	// One window that is about to be minimized: its strips are made while it still stands there, and Windows' own movement
	// is called off for it. That works only beforehand, which is why any other minimized window shrinks into its icon.
	private sealed class Turn
	{
		internal nint Window;
		internal bool Minimize;
		internal Rectangle Icon;
		internal Rectangle From;   // coming back: where it stood
		internal Action? Back;     // coming back: what brings it, on the bars' thread
	}

	// Where each window that was poured away stood, and what Windows says of its place while it is away.
	private static readonly System.Collections.Generic.Dictionary<nint, (Rectangle From, Placement Kept)> _away = new();

	private static Turn? _turn;

	internal static string QaLast = "", QaLook = "";

	internal static Func<nint, Rectangle?> PlaceOf = TaskbarWindow.IconPlace;

	// The bars' thread, while the window's own program waits for the answer: nothing here may take time. 0: no answer.
	internal static nint Answer(nint info)
	{
		if (Effect == How.Windows || info == IntPtr.Zero)
		{
			return IntPtr.Zero;
		}
		nint window = Marshal.ReadIntPtr(info);
		if (PlaceOf(window) is not Rectangle icon)
		{
			return IntPtr.Zero;
		}
		// (the message carries the place in four halves, not in a RECT)
		Marshal.WriteInt16(info, 8, Half(icon.Left));
		Marshal.WriteInt16(info, 10, Half(icon.Top));
		Marshal.WriteInt16(info, 12, Half(icon.Right));
		Marshal.WriteInt16(info, 14, Half(icon.Bottom));
		return 1;
	}

	private static short Half(int v) => (short)Math.Clamp(v, short.MinValue, short.MaxValue);

	// A click on the app's icon or on our own button: the window is minimized as soon as the strips are there, a few
	// milliseconds later. False: the caller does it.
	internal static bool Minimize(nint window) => Pours && PlaceOf(window) is Rectangle icon && Begin(window, icon, minimize: true);

	private static bool Pours => Effect == How.Pour && !Slipstream.Resting && Motion.AllowPress;

	// The mouse hook, for every press of the left button: only a comparison here.
	internal static void Pressed(int x, int y)
	{
		if (Pours)
		{
			ThreadPool.QueueUserWorkItem(delegate
			{
				try { Look(x, y); }
				catch (Exception ex) { Logger.Log("[genie] " + ex.Message); }
			});
		}
	}

	// A press on the button that minimizes a window. Programs that draw their own buttons do not say which one it is: there
	// the usual place of it counts.
	internal static void Look(int x, int y)
	{
		nint window = GetAncestor(WindowFromPoint(new Point(x, y)), 2u);
		if (window == IntPtr.Zero || (GetWindowLong(window, -16) & 0x20000) == 0 || DwmGetWindowAttribute(window, 9, out Edges at, 16) != 0)
		{
			return;
		}
		double scale = Math.Max(1.0, GetDpiForWindow(window) / 96.0), down = (y - at.Top) / scale, fromRight = (at.Right - x) / scale;
		if (down is < 0.0 or > 48.0 || fromRight is < 0.0 or > 260.0)
		{
			return;
		}
		QaLook = $"{down:0} down, {fromRight:0} from the right";
		bool answered = SendMessageTimeout(window, 0x84u, IntPtr.Zero, (nint)((y << 16) | (x & 0xFFFF)), 2u, 60u, out nint hit) != IntPtr.Zero;
		QaLook += answered ? ", says " + hit : ", no answer";
		bool? drawn = GetWindowRect(window, out Edges whole) && DwmGetWindowAttribute(window, 5, out Edges three, 16) == 0 && three.Right - three.Left > 60 && three.Bottom > three.Top
			? x - whole.Left >= three.Left && x - whole.Left < three.Left + (three.Right - three.Left) / 3 && y - whole.Top < three.Bottom : null;
		QaLook += ", in the first of the three: " + drawn;
		if (answered && IsMinimize((int)hit, drawn, down, fromRight))
		{
			Application.Current?.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, (Action)(() =>
			{
				if (PlaceOf(window) is Rectangle icon)
				{
					Begin(window, icon, minimize: false);
				}
			}));
		}
	}

	// drawn: whether the place is that of the first of the three buttons Windows draws there. A window with Windows' own frame
	// calls all of them its title bar when it is asked from outside.
	internal static bool IsMinimize(int hit, bool? drawn, double down, double fromRight) => hit == 8 || (hit is 1 or 2 && (drawn ?? (hit == 1 && down <= 40.0 && fromRight is > 92.0 and < 140.0)));

	private static bool Begin(nint window, Rectangle icon, bool minimize)
	{
		if (_turn != null || IsIconic(window) || !IsWindowVisible(window) || IsHungAppWindow(window) || ShellProfileManager.StandsBack(SettingsStore.Peek())
			|| !Allowed)
		{
			return false;
		}
		return Start(new Turn { Window = window, Minimize = minimize, Icon = icon });
	}

	private static bool Allowed => SystemParameters.MinimizeAnimation && !SystemParameters.IsRemoteSession && (SystemParameters.PowerLineStatus != System.Windows.PowerLineStatus.Offline || !PowerStatus.Read().saver);

	// A window that was poured away comes back the same way; back is what shows it and brings it to the front, once it is
	// all there. False: the caller does that at once.
	internal static bool Restore(nint window, Action back)
	{
		(Rectangle From, Placement Kept) was;
		lock (_away)
		{
			if (!_away.Remove(window, out was))
			{
				return false;
			}
		}
		Placement now = new Placement { Size = Marshal.SizeOf<Placement>() };
		if (_turn != null || !Pours || !Allowed || !IsIconic(window) || IsHungAppWindow(window) || !GetWindowPlacement(window, ref now)
			|| now.Normal.Box != was.Kept.Normal.Box || (now.Flags & 2) != (was.Kept.Flags & 2) || PlaceOf(window) is not Rectangle icon)
		{
			return false;
		}
		return Start(new Turn { Window = window, Icon = icon, From = was.From, Back = back });
	}

	private static bool Start(Turn t)
	{
		if (Interlocked.CompareExchange(ref _turn, t, null) != null)
		{
			return false;
		}
		System.Windows.Threading.Dispatcher bars = System.Windows.Threading.Dispatcher.CurrentDispatcher;
		double lasts = (t.Back == null ? Lasts : BackLasts) * Motion.Dur(Motion.Tok.FadeInShort).TimeSpan.TotalMilliseconds / Motion.TokMs(Motion.Tok.FadeInShort, MotionMode.Authentic);
		new Thread(() =>
		{
			try
			{
				if (t.Back == null)
				{
					Play(t, lasts);
				}
				else
				{
					Return(t, lasts, bars);
				}
			}
			catch (Exception ex)
			{
				Logger.Log("[genie] " + ex.Message);
			}
			finally
			{
				_turn = null;
				Bring(t, bars);   // whatever happened, it comes back
			}
		}) { IsBackground = true, Name = "Genie", Priority = ThreadPriority.AboveNormal }.Start();
		return true;
	}

	private static void Bring(Turn t, System.Windows.Threading.Dispatcher bars)
	{
		if (Interlocked.Exchange(ref t.Back, null) is Action back)
		{
			bars.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, back);
		}
	}

	internal static double Ease(double x)
	{
		x = Math.Clamp(x, 0.0, 1.0);
		return x * x * (3.0 - 2.0 * x);
	}

	// The shape at a moment (0 to 1): the lower edge runs ahead into the icon, the sides follow it in a bend, the top comes last.
	private static (double Top, double Low, double Bend, double End) Shape(Rectangle from, Rectangle icon, double p)
	{
		double y0 = from.Top, y1 = from.Bottom, ty = icon.Top + icon.Height * 0.4, late = Math.Clamp((p - 0.2) / 0.8, 0.0, 1.0), bend = Ease(p / 0.5);
		return (y0 + (ty - y0) * (0.5 * late * late + 0.5 * Ease(late)), y1 + (ty - y1) * bend, bend, ty);
	}

	// The part of the window between two of its lines (0: its top, 1: its bottom).
	internal static Rectangle Strip(Rectangle from, Rectangle icon, double p, double first, double last)
	{
		(double top, double low, double bend, double ty) = Shape(from, icon, p);
		double x0 = from.Left, x1 = from.Right, tl = icon.Left + icon.Width * 0.12, tr = icon.Right - icon.Width * 0.12;
		double a = top + (low - top) * first, b = top + (low - top) * last, u = Ease(((a + b) / 2.0 - from.Top) / Math.Max(1.0, ty - from.Top)) * bend;
		int l = (int)Math.Round(x0 + (tl - x0) * u), r = (int)Math.Round(x1 + (tr - x1) * u);
		return Rectangle.FromLTRB(l, (int)Math.Round(a), Math.Max(l + 1, r), (int)Math.Round(b));
	}

	// Which lines the window is cut at, anew for every picture: close together where its sides bend the most and far apart
	// where they are almost straight, so that no step of a side is much longer than another.
	internal static void Cut(Rectangle from, Rectangle icon, double p, int lines, Span<int> at)
	{
		(double top, double low, double bend, double ty) = Shape(from, icon, p);
		const int Parts = 64;
		Span<double> way = stackalloc double[Parts + 1];
		double Side(double f) => Ease((top + (low - top) * f - from.Top) / Math.Max(1.0, ty - from.Top));
		double begin = Side(0.0), whole = Side(1.0) - begin, share = whole > 0.001 ? 0.75 * bend : 0.0;
		for (int k = 0; k <= Parts; k++)
		{
			double f = k / (double)Parts;
			way[k] = (1.0 - share) * f + (share > 0.0 ? share * (Side(f) - begin) / whole : 0.0);
		}
		int last = at.Length - 1, on = 0;
		at[0] = 0;
		at[last] = lines;
		for (int i = 1; i < last; i++)
		{
			double want = i / (double)last;
			while (on < Parts - 1 && way[on + 1] < want)
			{
				on++;
			}
			double f = (on + Math.Clamp((want - way[on]) / Math.Max(1e-9, way[on + 1] - way[on]), 0.0, 1.0)) / Parts;
			at[i] = Math.Clamp((int)Math.Round(f * lines), at[i - 1], lines);
		}
	}

	private static void Play(Turn t, double lasts)
	{
		long asked = System.Diagnostics.Stopwatch.GetTimestamp();
		double Since() => System.Diagnostics.Stopwatch.GetElapsedTime(asked).TotalMilliseconds;
		nint window = t.Window, canvas = IntPtr.Zero;
		nint[] strips = Array.Empty<nint>();
		int on = 1, off = 0;
		bool quiet = false, sent = false;
		try
		{
			MonitorFacts m = new MonitorFacts { Size = Marshal.SizeOf<MonitorFacts>() };
			if (DwmGetWindowAttribute(window, 9, out Edges at, 16) != 0 || !GetMonitorInfo(MonitorFromWindow(window, 2u), ref m) || !Inside(t.Icon, m.Whole.Box))
			{
				return;
			}
			Rectangle from = at.Box, screen = m.Whole.Box;
			// no picture of its own, above everything, never in the way of the mouse or the focus
			canvas = Canvas(screen);
			if (canvas == IntPtr.Zero || DwmRegisterThumbnail(canvas, window, out nint first) != 0)
			{
				return;
			}
			strips = new nint[QaMost ?? Now];
			strips[0] = first;
			int have = 1;
			if (DwmQueryThumbnailSourceSize(first, out System.Drawing.Size shown) != 0 || shown.Width < 40 || shown.Height < 24)
			{
				return;
			}
			// from here on the first of them stands exactly over the window and shows what it shows, so nothing is missing for a
			// moment when it goes; the others are made meanwhile, and the last of them while it is already moving
			Whole(first, shown, from, screen);
			ShowWindow(canvas, 8);
			NextFrame();
			quiet = DwmSetWindowAttribute(window, 3, ref on, 4) == 0;
			if (!quiet)
			{
				return;
			}
			if (t.Minimize)
			{
				ShowWindowAsync(window, 6);
				sent = true;
			}
			More(strips, ref have, 16, canvas, window);
			double ready = Since(), let = ready;
			while (!IsIconic(window))
			{
				More(strips, ref have, 8, canvas, window);
				NextFrame();
				Pump();
				if ((GetAsyncKeyState(1) & 0x8000) != 0)
				{
					let = Since();
				}
				if (Since() - let > 400.0 || Since() > 3000.0 || !IsWindowVisible(window))
				{
					return;   // (the button was let go of somewhere else)
				}
			}
			Placement kept = new Placement { Size = Marshal.SizeOf<Placement>() };
			if (GetWindowPlacement(window, ref kept))
			{
				lock (_away)
				{
					if (_away.Count > 60)
					{
						_away.Clear();
					}
					_away[window] = (from, kept);
				}
			}
			double begun = Since();
			Watch pace = new Watch(begun, have);
			while (IsIconic(window))   // (it may be wanted back at once)
			{
				NextFrame();
				Pump();
				double now = Since(), p = (now - begun) / lasts;
				pace.Frame(now);
				if (p >= 1.0)
				{
					break;
				}
				More(strips, ref have, 10, canvas, window);
				Put(strips, pace.Use(have), shown, from, t.Icon, screen, p);
				pace.Drawn(Since());
			}
			QaLast = $"begins after {ready:0.0} ms, window gone after {begun:0.0} ms, {pace.Say(begun)}, from {from.Left},{from.Top} {from.Width}x{from.Height}";
			Note(QaLast);
		}
		finally
		{
			if (t.Minimize && !sent)
			{
				ShowWindowAsync(window, 6);
			}
			if (quiet)
			{
				DwmSetWindowAttribute(window, 3, ref off, 4);
			}
			Clear(strips, canvas);
		}
	}

	// The way back: out of the icon and up to where it stood, quick at first and gently at the end. The window itself comes
	// under the strips once they cover all of it, and they go when it has been drawn.
	private static void Return(Turn t, double lasts, System.Windows.Threading.Dispatcher bars)
	{
		long asked = System.Diagnostics.Stopwatch.GetTimestamp();
		double Since() => System.Diagnostics.Stopwatch.GetElapsedTime(asked).TotalMilliseconds;
		nint window = t.Window, canvas = IntPtr.Zero;
		nint[] strips = Array.Empty<nint>();
		int on = 1, off = 0;
		bool quiet = false;
		try
		{
			MonitorFacts m = new MonitorFacts { Size = Marshal.SizeOf<MonitorFacts>() };
			if (!GetMonitorInfo(MonitorFromRect(new Edges(t.From), 2u), ref m) || !Inside(t.Icon, m.Whole.Box))
			{
				return;
			}
			Rectangle screen = m.Whole.Box;
			canvas = Canvas(screen);
			if (canvas == IntPtr.Zero || DwmRegisterThumbnail(canvas, window, out nint first) != 0)
			{
				return;
			}
			strips = new nint[QaMost ?? Now];
			strips[0] = first;
			int have = 1;
			// (a program may have let go of its picture while it was away)
			if (DwmQueryThumbnailSourceSize(first, out System.Drawing.Size shown) != 0 || Math.Abs(shown.Width - t.From.Width) > 40 || Math.Abs(shown.Height - t.From.Height) > 40)
			{
				return;
			}
			More(strips, ref have, 16, canvas, window);
			quiet = DwmSetWindowAttribute(window, 3, ref on, 4) == 0;
			if (!quiet)
			{
				return;
			}
			Put(strips, have, shown, t.From, t.Icon, screen, 1.0);
			ShowWindow(canvas, 8);
			double begun = Since();
			Watch pace = new Watch(begun, have);
			while (true)
			{
				NextFrame();
				Pump();
				double now = Since(), p = 1.0 - Math.Min(1.0, (now - begun) / lasts);
				pace.Frame(now);
				More(strips, ref have, 10, canvas, window);
				Put(strips, pace.Use(have), shown, t.From, t.Icon, screen, p);
				pace.Drawn(Since());
				if (p <= 0.0)
				{
					break;
				}
			}
			Bring(t, bars);
			double full = Since();
			while (IsIconic(window) && Since() - full < 500.0)
			{
				NextFrame();
				Pump();
			}
			double there = Since();
			while (Since() - there < 40.0)   // it draws itself anew, under its own picture
			{
				NextFrame();
				Pump();
			}
			QaLast = $"back: begins after {begun:0.0} ms, {pace.Say(begun)}, window there {there - full:0.0} ms later";
			Note(QaLast);
		}
		finally
		{
			if (quiet)
			{
				DwmSetWindowAttribute(window, 3, ref off, 4);
			}
			Clear(strips, canvas);
		}
	}

	private static nint Canvas(Rectangle screen)
	{
		nint canvas = CreateWindowEx(0x00200000 | 0x8 | 0x20 | 0x80000 | 0x80 | 0x08000000, "Static", "", 0x88000000u, screen.Left, screen.Top, screen.Width, screen.Height, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
		SetLayeredWindowAttributes(canvas, 0u, 255, 2u);
		return canvas;
	}

	// Makes some more of the strips: all of them at once would hold up the beginning.
	private static void More(nint[] strips, ref int have, int some, nint canvas, nint window)
	{
		for (; some > 0 && have < strips.Length; some--)
		{
			if (DwmRegisterThumbnail(canvas, window, out strips[have]) != 0)
			{
				return;
			}
			have++;
		}
	}

	// Whether the pictures come in time. Two late ones and it goes on with fewer strips, here and from then on.
	internal sealed class Watch
	{
		private readonly double _due = 1000.0 / Refresh();

		private double _before, _drawing, _longest;

		private int _frames, _late, _lately, _shown;

		internal Watch(double begun, int have) => (_before, _shown) = (begun, have);

		internal void Frame(double now)
		{
			double took = now - _before;
			_longest = Math.Max(_longest, took);
			if (took > 1.6 * _due && _frames > 0)
			{
				_late++;
				if (++_lately == 2 && QaMost == null)
				{
					_lately = 0;
					Now = Math.Max(Least, Math.Min(Now, _shown) * 2 / 3);
				}
			}
			_before = now;
			_frames++;
		}

		internal int Use(int have) => _shown = Math.Min(have, QaMost ?? Now);

		internal void Drawn(double now) => _drawing += now - _before;

		internal string Say(double begun)
		{
			if (_late == 0 && QaMost == null)
			{
				Now = Math.Min(Cap, Now + 8);
			}
			return $"{_shown} strips, {_frames} frames in {_before - begun:0} ms, {_late} late, longest {_longest:0.0} ms, {_drawing / Math.Max(1, _frames):0.00} ms each";
		}

		private static int Refresh()
		{
			nint dc = GetDC(IntPtr.Zero);
			int hz = GetDeviceCaps(dc, 116);   // VREFRESH
			ReleaseDC(IntPtr.Zero, dc);
			return hz < 24 ? 60 : hz;
		}
	}

	private static void Clear(nint[] strips, nint canvas)
	{
		foreach (nint s in strips)
		{
			if (s != IntPtr.Zero)
			{
				DwmUnregisterThumbnail(s);
			}
		}
		if (canvas != IntPtr.Zero)
		{
			DestroyWindow(canvas);
		}
	}

	private static void Whole(nint strip, System.Drawing.Size shown, Rectangle from, Rectangle screen)
	{
		from.Offset(-screen.Left, -screen.Top);
		Piece look = new Piece { What = 1u | 2u | 4u | 8u, To = new Edges(from), From = new Edges(new Rectangle(default, shown)), Opacity = 255, Visible = 1 };
		DwmUpdateThumbnailProperties(strip, ref look);
	}

	// It is poured downwards only.
	internal static bool Inside(Rectangle icon, Rectangle screen) => screen.Contains(icon.Left + icon.Width / 2, icon.Top + icon.Height / 2) && icon.Top + icon.Height / 2 >= screen.Top + screen.Height / 2;

	private static void Pump()
	{
		while (PeekMessage(out Message msg, IntPtr.Zero, 0u, 0u, 1u))
		{
			DispatchMessage(ref msg);
		}
	}

	private static void Put(nint[] strips, int use, System.Drawing.Size shown, Rectangle from, Rectangle icon, Rectangle screen, double p)
	{
		byte strength = (byte)Math.Round(255.0 * (1.0 - Ease((p - 0.86) / 0.14)));   // it melts into the icon instead of ending on it
		Span<int> at = stackalloc int[use + 1];
		Cut(from, icon, p, shown.Height, at);
		Piece none = new Piece { What = 8u };
		for (int i = 0; i < strips.Length && strips[i] != IntPtr.Zero; i++)
		{
			if (i >= use)
			{
				DwmUpdateThumbnailProperties(strips[i], ref none);
				continue;
			}
			Rectangle to = Strip(from, icon, p, at[i] / (double)shown.Height, at[i + 1] / (double)shown.Height);
			to.Offset(-screen.Left, -screen.Top);
			Piece look = new Piece
			{
				What = 1u | 2u | 4u | 8u,
				To = new Edges(to),
				From = new Edges(Rectangle.FromLTRB(0, at[i], shown.Width, at[i + 1])),
				Opacity = strength,
				Visible = to.Height > 0 && at[i + 1] > at[i] ? 1 : 0
			};
			DwmUpdateThumbnailProperties(strips[i], ref look);
		}
	}

	private static bool _noClock;

	// The compositor's own clock (Windows 11). Waiting until it has drawn what was just changed would leave out every other frame.
	private static void NextFrame()
	{
		if (!_noClock)
		{
			try
			{
				if (DCompositionWaitForCompositorClock(0u, IntPtr.Zero, 100u) == 0u)
				{
					return;
				}
			}
			catch (Exception)
			{
				_noClock = true;
			}
		}
		DwmFlush();
	}

	private static int _notes;

	private static void Note(string text)
	{
		if (!SettingsStore.ReadOnlyDiagnostics && _notes < 12)
		{
			_notes++;
			Logger.Log("[genie] " + text);
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Edges
	{
		public int Left, Top, Right, Bottom;

		internal Edges(Rectangle r) => (Left, Top, Right, Bottom) = (r.Left, r.Top, r.Right, r.Bottom);

		internal readonly Rectangle Box => Rectangle.FromLTRB(Left, Top, Right, Bottom);
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Piece
	{
		public uint What;
		public Edges To, From;
		public byte Opacity;
		public int Visible, ClientOnly;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct MonitorFacts
	{
		public int Size;
		public Edges Whole, Work;
		public uint Flags;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Message
	{
		public nint Window;
		public uint What;
		public nint W, L;
		public uint Time;
		public System.Drawing.Point At;
		public uint More;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Placement
	{
		public int Size, Flags, Show;
		public Point Min, Max;
		public Edges Normal;
	}

	[DllImport("user32.dll")] private static extern bool GetWindowPlacement(nint window, ref Placement place);
	[DllImport("user32.dll")] private static extern nint MonitorFromRect(in Edges place, uint flags);
	[DllImport("user32.dll")] private static extern bool IsIconic(nint window);
	[DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
	[DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(nint monitor, ref MonitorFacts info);
	[DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
	[DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Edges place);
	[DllImport("user32.dll")] private static extern bool IsHungAppWindow(nint window);
	[DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
	[DllImport("user32.dll")] private static extern nint WindowFromPoint(Point p);
	[DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint which);
	[DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int which);
	[DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
	[DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")] private static extern nint SendMessageTimeout(nint window, uint what, nint w, nint l, uint flags, uint ms, out nint answer);
	[DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int how);
	[DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int what, out Edges value, int size);
	[DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int what, ref int value, int size);
	[DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(int ex, string kind, string name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint module, nint more);
	[DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
	[DllImport("user32.dll")] private static extern nint GetDC(nint window);
	[DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
	[DllImport("gdi32.dll")] private static extern int GetDeviceCaps(nint dc, int what);
	[DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int how);
	[DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);
	[DllImport("user32.dll", EntryPoint = "PeekMessageW")] private static extern bool PeekMessage(out Message m, nint window, uint min, uint max, uint remove);
	[DllImport("user32.dll", EntryPoint = "DispatchMessageW")] private static extern nint DispatchMessage(ref Message m);
	[DllImport("dcomp.dll")] private static extern uint DCompositionWaitForCompositorClock(uint count, nint handles, uint ms);
	[DllImport("dwmapi.dll")] private static extern int DwmFlush();
	[DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(nint to, nint of, out nint thumbnail);
	[DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(nint thumbnail);
	[DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(nint thumbnail, out System.Drawing.Size size);
	[DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(nint thumbnail, ref Piece look);
}
