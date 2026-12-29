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
// button or icon is clicked is poured into the icon: the compositor draws it in strips, nothing of it is copied, and the
// thread and the window for it exist only for that quarter of a second.
internal static class Genie
{
	internal enum How
	{
		Windows,
		Scale,
		Pour
	}

	internal static How? QaHow;

	internal static How Effect => QaHow ?? Of(SettingsStore.FastSnapshot);

	internal static How Of(AppSettings s) => (s.MinimizeEffect ?? (TaskbarWindow.WantsMenuBar(s) ? "genie" : "scale")) switch
	{
		"genie" => How.Pour,
		"windows" => How.Windows,
		_ => How.Scale
	};

	private const double Lasts = 300.0;

	// One window that is about to be minimized: its strips are made while it still stands there, and Windows' own movement
	// is called off for it. That works only beforehand, which is why any other minimized window shrinks into its icon.
	private sealed class Turn
	{
		internal nint Window;
		internal bool Minimize;
		internal Rectangle Icon;
	}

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
		if (_turn != null || IsIconic(window) || !IsWindowVisible(window) || IsHungAppWindow(window) || ShellProfileManager.StandsBack(SettingsStore.FastSnapshot)
			|| !SystemParameters.MinimizeAnimation || SystemParameters.IsRemoteSession || SystemParameters.PowerLineStatus == System.Windows.PowerLineStatus.Offline)
		{
			return false;
		}
		Turn t = new Turn { Window = window, Minimize = minimize, Icon = icon };
		if (Interlocked.CompareExchange(ref _turn, t, null) != null)
		{
			return false;
		}
		double lasts = Lasts * Motion.Dur(Motion.Tok.FadeInShort).TimeSpan.TotalMilliseconds / Motion.TokMs(Motion.Tok.FadeInShort, MotionMode.Authentic);
		new Thread(() =>
		{
			try
			{
				Play(t, lasts);
			}
			catch (Exception ex)
			{
				Logger.Log("[genie] " + ex.Message);
			}
			finally
			{
				_turn = null;
			}
		}) { IsBackground = true, Name = "Genie", Priority = ThreadPriority.AboveNormal }.Start();
		return true;
	}

	internal static double Ease(double x)
	{
		x = Math.Clamp(x, 0.0, 1.0);
		return x * x * (3.0 - 2.0 * x);
	}

	// One strip at a moment (0 to 1): the lower edge runs ahead into the icon, the sides follow it in a bend, the top comes last.
	internal static Rectangle Strip(Rectangle from, Rectangle icon, double p, int i, int of)
	{
		double x0 = from.Left, x1 = from.Right, y0 = from.Top, y1 = from.Bottom, ty = icon.Top + icon.Height / 2.0, tl = icon.Left + icon.Width * 0.12, tr = icon.Right - icon.Width * 0.12;
		double bend = Ease(p / 0.45), low = y1 + (ty - y1) * Ease(p / 0.5), top = y0 + (ty - y0) * Math.Pow(Math.Clamp((p - 0.22) / 0.78, 0.0, 1.0), 1.8);
		double a = top + (low - top) * i / of, b = top + (low - top) * (i + 1) / of, u = Ease(((a + b) / 2.0 - y0) / Math.Max(1.0, ty - y0)) * bend;
		int l = (int)Math.Round(x0 + (tl - x0) * u), r = (int)Math.Round(x1 + (tr - x1) * u);
		return Rectangle.FromLTRB(l, (int)Math.Round(a), Math.Max(l + 1, r), (int)Math.Round(b));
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
			canvas = CreateWindowEx(0x00200000 | 0x8 | 0x20 | 0x80000 | 0x80 | 0x08000000, "Static", "", 0x88000000u, screen.Left, screen.Top, screen.Width, screen.Height, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
			SetLayeredWindowAttributes(canvas, 0u, 255, 2u);
			if (canvas == IntPtr.Zero || DwmRegisterThumbnail(canvas, window, out nint first) != 0)
			{
				return;
			}
			strips = new nint[Math.Clamp(from.Height / 9, 20, 96)];
			strips[0] = first;
			if (DwmQueryThumbnailSourceSize(first, out System.Drawing.Size shown) != 0 || shown.Width < 40 || shown.Height < 24)
			{
				return;
			}
			for (int i = 1; i < strips.Length; i++)
			{
				DwmRegisterThumbnail(canvas, window, out strips[i]);
			}
			// from here on they stand exactly over the window and show what it shows, so nothing is missing for a moment when it goes
			Put(strips, shown, from, t.Icon, screen, 0.0);
			ShowWindow(canvas, 8);
			NextFrame();
			quiet = DwmSetWindowAttribute(window, 3, ref on, 4) == 0;
			if (!quiet)
			{
				return;
			}
			double ready = Since(), let = ready;
			if (t.Minimize)
			{
				ShowWindowAsync(window, 6);
				sent = true;
			}
			while (!IsIconic(window))
			{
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
			double begun = Since(), before = begun, longest = 0.0;
			int frames = 0;
			while (IsIconic(window))   // (it may be wanted back at once)
			{
				NextFrame();
				Pump();
				double now = Since(), p = (now - begun) / lasts;
				longest = Math.Max(longest, now - before);
				before = now;
				frames++;
				if (p >= 1.0)
				{
					break;
				}
				Put(strips, shown, from, t.Icon, screen, p);
			}
			QaLast = $"{strips.Length} strips ready in {ready:0.0} ms, window gone after {begun:0.0} ms, {frames} frames in {before - begun:0} ms, longest {longest:0.0} ms, from {from.Left},{from.Top} {from.Width}x{from.Height}";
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

	private static void Put(nint[] strips, System.Drawing.Size shown, Rectangle from, Rectangle icon, Rectangle screen, double p)
	{
		for (int i = 0; i < strips.Length; i++)
		{
			Rectangle to = Strip(from, icon, p, i, strips.Length);
			to.Offset(-screen.Left, -screen.Top);
			Piece look = new Piece
			{
				What = 1u | 2u | 4u | 8u,
				To = new Edges(to),
				From = new Edges(Rectangle.FromLTRB(0, shown.Height * i / strips.Length, shown.Width, shown.Height * (i + 1) / strips.Length)),
				Opacity = 255,
				Visible = to.Height > 0 ? 1 : 0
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
