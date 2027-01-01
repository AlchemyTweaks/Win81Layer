#nullable enable

using System;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Win81Layer;

// Windows' own magnifying of the whole desktop, by its documented functions. The tests have one that only remembers.
internal interface IShowLens
{
	bool Begin();

	bool Set(float size, int x, int y);

	float Now();

	void End();
}

// Live zoom: the screen goes on working and is larger around the mouse. Which part is seen: the mouse moves freely in it, and the
// part moves along as soon as it comes near an edge.
internal sealed class ShowLens
{
	internal const double Near = 0.14;

	internal Rectangle At { get; private set; }

	internal double X, Y;     // the upper left corner of what is seen, in dots of the desktop

	internal readonly Spring Size = new Spring(0.0, 0.28, 1.0, 0.0008);

	internal double Z => Math.Pow(2.0, Size.Value);

	internal ShowLens(Rectangle at) => (At, X, Y) = (at, at.X, at.Y);

	internal double Wide => At.Width / Z;

	internal double High => At.Height / Z;

	// The mouse has gone to another screen, and the part that is seen goes with it: otherwise it would stay at the edge of the first
	// one, and half of the other could neither be seen nor pointed at.
	internal void Goes(Rectangle to) => At = to;

	internal void Follow(Point p)
	{
		(double w, double h) = (Wide, High);
		X = Along(X, p.X, w, At.X, At.Width);
		Y = Along(Y, p.Y, h, At.Y, At.Height);
	}

	private static double Along(double now, double p, double seen, double from, double all)
	{
		double near = seen * Near;
		return Math.Clamp(Math.Clamp(now, p - seen + near, p - near), from, from + all - seen);
	}

	// The size changes, and what the mouse is on stays where it is.
	internal bool Step(double dt, Point p)
	{
		double u = (p.X - X) / Wide, v = (p.Y - Y) / High;
		bool more = Size.Step(dt);
		(X, Y) = (p.X - u * Wide, p.Y - v * High);
		Follow(p);
		return more;
	}

	// As Windows wants it: every screen shows the desktop from here on, counted from the first screen's corner.
	internal (float Size, int X, int Y) Told
	{
		get
		{
			double z = Z;
			return ((float)z, (int)Math.Round(X - At.X / z), (int)Math.Round(Y - At.Y / z));
		}
	}
}

internal static class ShowLive
{
	internal static IShowLens? QaLens;

	internal static Func<Point?>? QaMouse;     // (null: Windows does not say where it is)

	private static IShowLens? _lens;

	private static ShowLens? _view;

	private static DispatcherTimer? _look;

	private static Point _mouse;

	private static double _still;       // for how long the mouse has not moved

	private static (float, int, int) _told;

	private static bool _ends, _exit;

	internal static bool On => _view != null;

	// (while the PC is locked or Windows asks for a permission nobody can tell: then it is where it was, and not in the corner)
	private static Point Mouse => (QaMouse != null ? QaMouse() : WindowUtil.TryGetCursorPos(out int x, out int y) ? new Point(x, y) : null) ?? _mouse;

	internal static double FirstSize => double.TryParse(AppsKept.Get("show.level"), NumberStyles.Float, CultureInfo.InvariantCulture, out double z) ? Math.Clamp(z, 1.25, 8.0) : 2.0;

	internal static void Toggle()
	{
		if (On && !_ends)
		{
			End(atOnce: false);
			return;
		}
		if (On)
		{
			(_ends, _view!.Size.Target) = (false, Math.Log2(FirstSize));
			Frames.Run(Moves);
			return;
		}
		Begin();
	}

	private static void Begin()
	{
		IShowLens lens = QaLens ?? new WindowsLens();
		if (!lens.Begin())
		{
			Says("Windows gives no live zoom here");
			return;
		}
		if (Math.Abs(lens.Now() - 1.0f) > 0.001f)
		{
			// (two would work against each other)
			lens.End();
			Says("The screen is magnified already");
			return;
		}
		if (!_exit)
		{
			_exit = true;
			AppDomain.CurrentDomain.ProcessExit += delegate { End(atOnce: true); };   // (never leave a large screen behind)
		}
		_mouse = Mouse;
		_lens = lens;
		_view = new ShowLens(ShowScreen.At(_mouse).Px);
		(_ends, _still, _told) = (false, 0.0, (1.0f, 0, 0));
		_view.Size.Target = Math.Log2(FirstSize);
		ShowChord key = ShowTools.KeyOf(ShowAct.Live);
		// (switched off, no key is taken for it either: what started it ends it)
		bool keys = key.Is && ShowTools.On, up = keys && ShowTools.TakeMore(Larger, key.Mods, 0x26), down = keys && ShowTools.TakeMore(Smaller, key.Mods, 0x28);
		if (Times() && QaLens == null)
		{
			string with = new ShowChord(key.Mods, 0x31).ToString();
			with = with.Length > 2 ? with.Substring(0, with.Length - 2) : "";
			Says((ShowTools.IsHeld(ShowAct.Live) ? key + " ends it" : "Start it again to end it") + (up && down ? ", " + with + " with Up and Down changes the size" : ""));
		}
		if (!Motion.Enabled)
		{
			_view.Size.Jump(_view.Size.Target);
		}
		Frames.Run(Moves);
	}

	private static bool Times()
	{
		int n = int.TryParse(AppsKept.Get("show.lived"), out int k) ? k : 0;
		AppsKept.Set("show.lived", Math.Min(9, n + 1).ToString(CultureInfo.InvariantCulture));
		return n < 3;
	}

	private static void Says(string what)
	{
		if (QaLens == null)
		{
			ShowWord.Say(what, null);
		}
		else
		{
			QaSaid = what;
		}
	}

	internal static string? QaSaid;

	private const int Larger = 11, Smaller = 12;

	internal static void Heard(int id)
	{
		if (_view != null && id is Larger or Smaller && !_ends)
		{
			Sizes(id == Larger ? 1 : -1);
		}
	}

	internal static void Sizes(int by)
	{
		double now = Math.Pow(2.0, _view!.Size.Target), to = Math.Clamp(now * Math.Pow(ShowView.Pace, by), 1.0, ShowView.Most);
		if (to < 1.02)
		{
			End(atOnce: false);
			return;
		}
		_view.Size.Target = Math.Log2(to);
		if (!Motion.Enabled)
		{
			_view.Size.Jump(_view.Size.Target);
		}
		_still = 0.0;
		Frames.Run(Moves);
	}

	// With the pictures of the screen while the mouse moves; when it rests a look 30 times a second, and only while live zoom is on.
	private static bool Moves(double dt)
	{
		if (_view == null)
		{
			return false;
		}
		Point p = Mouse;
		_still = p == _mouse ? _still + dt : 0.0;
		_mouse = p;
		if (!_view.At.Contains(p))
		{
			_view.Goes(ShowScreen.At(p).Px);
			_view.Follow(p);
		}
		bool more = _view.Step(dt, p);
		Tell();
		if (_view == null)
		{
			return false;
		}
		if (!more && _ends)
		{
			End(atOnce: true);
			return false;
		}
		if (more || _still < 0.4)
		{
			_look?.Stop();
			return true;
		}
		if (_look == null)
		{
			_look = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(33.0) };
			_look.Tick += delegate
			{
				if (_view != null && Mouse != _mouse)
				{
					_look!.Stop();
					_still = 0.0;
					Frames.Run(Moves);
				}
			};
		}
		_look.Start();
		return false;
	}

	private static void Tell()
	{
		(float, int, int) now = _view!.Told;
		if (now != _told)
		{
			_told = now;
			if (!_lens!.Set(now.Item1, now.Item2, now.Item3))
			{
				Logger.Log("For presentations: live zoom: Windows refused " + now);
				End(atOnce: true);
			}
		}
	}

	// Its screen has gone or has another size: everything is as it was. When it was another screen it goes on, and Windows is told once
	// more how large (that it keeps this over such a change is not written anywhere).
	internal static void ScreensChanged()
	{
		if (_view == null)
		{
			return;
		}
		if (!ShowScreen.Stands(_view.At))
		{
			End(atOnce: true);
			return;
		}
		_told = default;
		Tell();
	}

	internal static void End(bool atOnce)
	{
		if (_view == null)
		{
			return;
		}
		if (!atOnce && Motion.Enabled)
		{
			_ends = true;
			_view.Size.Target = 0.0;
			Frames.Run(Moves);
			return;
		}
		_view = null;
		_look?.Stop();
		_look = null;
		_lens!.Set(1.0f, 0, 0);
		_lens.End();
		_lens = null;
		ShowTools.FreeMore(Larger);
		ShowTools.FreeMore(Smaller);
	}

	// What it shows now on this screen, in the units of a window there: a still picture that takes its place begins just like it.
	internal static (double Size, System.Windows.Point Corner)? ViewOn(Rectangle screen, double scale) =>
		_view is { } v && v.At == screen && v.Z > 1.01 ? (v.Z, new System.Windows.Point(-(v.X - v.At.X) * v.Z / scale, -(v.Y - v.At.Y) * v.Z / scale)) : null;

	internal static ShowLens? QaView => _view;

	internal static bool QaStep(double dt) => Moves(dt);

	internal static bool QaLooks => _look?.IsEnabled == true;

	private sealed class WindowsLens : IShowLens
	{
		public bool Begin()
		{
			try
			{
				return MagInitialize();
			}
			catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
			{
				return false;
			}
		}

		public bool Set(float size, int x, int y) => MagSetFullscreenTransform(size, x, y);

		public float Now() => MagGetFullscreenTransform(out float size, out _, out _) ? size : 1.0f;

		public void End() => MagUninitialize();

		[DllImport("Magnification.dll")] private static extern bool MagInitialize();

		[DllImport("Magnification.dll")] private static extern bool MagUninitialize();

		[DllImport("Magnification.dll")] private static extern bool MagSetFullscreenTransform(float size, int x, int y);

		[DllImport("Magnification.dll")] private static extern bool MagGetFullscreenTransform(out float size, out int x, out int y);
	}
}
