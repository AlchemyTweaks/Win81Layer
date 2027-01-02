#nullable enable

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using Point = System.Drawing.Point;

namespace Win81Layer;

// A screen as the tools for presentations see it. The tests have screens of their own, far off the real ones: then the windows stay
// behind everything and without the keyboard, and nothing of the real desktop is asked, neither its picture nor who is in front.
internal readonly record struct ShowScreen(Rectangle Px, double Scale, string Name)
{
	internal static List<ShowScreen>? Qa;

	internal static Point QaMouse;

	internal static nint QaFront;

	internal static Func<Rectangle, bool>? QaAway;

	internal static Func<ShowShot?>? QaPicture;

	internal static bool Fake => Qa != null;

	private static ShowScreen Of(System.Windows.Forms.Screen s) => new ShowScreen(s.Bounds, MonitorDpi.ScaleFor(s.Bounds), s.DeviceName);

	private static Point Middle(Rectangle r) => new Point(r.X + r.Width / 2, r.Y + r.Height / 2);

	internal static ShowScreen At(Point p)
	{
		if (Qa == null)
		{
			return Of(System.Windows.Forms.Screen.FromPoint(p));
		}
		ShowScreen on = Qa.Find(s => s.Px.Contains(p));
		return on.Px.IsEmpty ? Qa[0] : on;
	}

	internal static ShowScreen OfMouse() => At(Fake ? QaMouse : System.Windows.Forms.Cursor.Position);

	internal static ShowScreen Of(nint window) => Qa == null ? Of(System.Windows.Forms.Screen.FromHandle(window)) : GetWindowRect(window, out Box b) ? At(Middle(Rectangle.FromLTRB(b.Left, b.Top, b.Right, b.Bottom))) : default;

	internal static bool Same(nint window, nint other) => Of(window).Px == Of(other).Px;

	// The one Windows calls by this name, whatever size it has now.
	internal static ShowScreen? Named(string name)
	{
		ShowScreen on = Qa != null ? Qa.Find(s => s.Name == name) : System.Windows.Forms.Screen.AllScreens.Where(s => s.DeviceName == name).Select(Of).FirstOrDefault();
		return on.Px.IsEmpty ? null : on;
	}

	// Whether there is a screen at just this place still, and as large as it was.
	internal static bool Stands(Rectangle px, double? scale = null) => At(Middle(px)) is var on && on.Px == px && (scale == null || on.Scale == scale);

	internal static nint Front() => Fake ? QaFront : GetForegroundWindow();

	// Whether the launcher's bars are away on this screen, for a talk or a film that fills it. Then they stay away for what is laid
	// over that. The bars know it: it does not depend on who has the keyboard, which with two screens is often a window on the other one.
	internal static bool BarsAway(Rectangle px) => Fake ? QaAway?.Invoke(px) == true : Application.Current is App app && app.BarsAwayOn(px);

	// Over everything there, or in a test below everything, and never with the keyboard.
	internal static void Lay(nint window, Rectangle px, bool quiet) => SetWindowPos(window, quiet ? 1 : -1, px.X, px.Y, px.Width, px.Height, 0x10);

	// The keyboard for a tool that was called by its key. The fingers let go of that key while the picture of the screen is made, and those
	// letters go to the program in front: by then Windows may take that one for the program in use and refuse the front to us. Esc would
	// then do nothing until somebody clicks. So it is asked for in three ways, each only when the one before was refused.
	internal static void Keys(Window window, nint h, nint before, Func<bool> still)
	{
		string how = "at once";
		bool own = window.Activate() && GetForegroundWindow() == h;
		if (!own)
		{
			// (a movement of nothing by our own hand: with it the last input is ours, and the front may be asked for)
			how = "after an empty movement";
			EmptyMovement();
			own = SetForegroundWindow(h) && GetForegroundWindow() == h;
		}
		if (!own)
		{
			ForegroundBroker.Run(GetWindowThreadProcessId(before, out _), before, delegate { SetForegroundWindow(h); }, ForegroundBroker.TimeoutMs, still);
			own = GetForegroundWindow() == h;
			how = "beside the one before (" + ForegroundBroker.LastOutcome + ")";
		}
		if (!own || how != "at once")
		{
			Logger.Log($"[show] the keyboard {(own ? "came" : "was refused")} {how}; in front: {WindowUtil.ForegroundDescription()}");
		}
	}

	internal static void EmptyMovement() => SendInput(1, new Input[1], Marshal.SizeOf<Input>());

	[StructLayout(LayoutKind.Sequential)]
	private struct Input { public int Kind; public int Gap; public int X, Y; public uint Data, Flags, Time; public nint Extra; }   // (kind 0: the mouse)

	[DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] what, int size);

	[DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);

	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);

	// On its place again when Windows moved it. What lies over it goes on lying over it: a break over a drawing.
	internal static void Back(nint window, Rectangle px) => SetWindowPos(window, 0, px.X, px.Y, px.Width, px.Height, 0x14);

	internal static bool Lies(nint window, Rectangle px) => GetWindowRect(window, out Box b) && Rectangle.FromLTRB(b.Left, b.Top, b.Right, b.Bottom) == px;

	[StructLayout(LayoutKind.Sequential)]
	private struct Box { public int Left, Top, Right, Bottom; }

	[DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Box at);

	[DllImport("user32.dll")] private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint how);
}

// The wheel in whole notches. A touchpad sends many small pieces of one: they are added up, and what is over waits for the next.
internal struct ShowNotches
{
	private int _turned;

	internal int Take(int delta)
	{
		_turned = Math.Sign(delta) == -Math.Sign(_turned) ? delta : _turned + delta;
		int whole = _turned / 120;
		_turned -= whole * 120;
		return whole;
	}
}

// What was drawn on a page whose window had to go without being asked to: another window came in front of it, or its screen went.
// The next one finds it again. Places and colours only, no picture. What somebody leaves with Esc is not kept.
internal static class ShowKept
{
	private static readonly Dictionary<ShowGround, (ShowPage Page, System.Windows.Size Whole)> Pages = new Dictionary<ShowGround, (ShowPage, System.Windows.Size)>();

	private static ShowGround _last = ShowGround.White;

	// board: the one of the two that was seen last, if there was one.
	internal static void Keep(Dictionary<ShowGround, ShowPage> pages, ShowGround? board, System.Windows.Size whole)
	{
		_last = board ?? _last;
		foreach ((ShowGround on, ShowPage page) in pages)
		{
			if (page.CanUndo)
			{
				Pages[on] = (page, whole);
			}
		}
	}

	// The board to begin with: the one that was seen last, or else the one that has something on it.
	internal static ShowGround Board => Pages.TryGetValue(ShowGround.Black, out (ShowPage Page, System.Windows.Size) black) && (_last == ShowGround.Black || black.Page.Marks.Length > 0 && !Pages.ContainsKey(ShowGround.White)) ? ShowGround.Black : ShowGround.White;

	// A board comes back as it was. On the screen, which shows something else by now, what was there is one step back.
	internal static ShowPage? Take(ShowGround on, System.Windows.Size whole)
	{
		if (!Pages.Remove(on, out (ShowPage Page, System.Windows.Size Whole) kept))
		{
			return null;
		}
		kept.Page.Fits(kept.Whole, whole);
		if (on == ShowGround.Screen)
		{
			kept.Page.Clear();
		}
		return kept.Page;
	}

	internal static int QaCount => Pages.Count;
}
