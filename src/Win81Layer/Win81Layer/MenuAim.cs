#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// The way from a menu entry to its open submenu is mostly a slanted one, across the entries above or below it. WPF gives
// the submenu to whichever entry the pointer touches, after Windows' menu delay; with that delay at 0 it is gone before
// the pointer arrives. Here the crossed entries wait as long as the pointer is on its way to the open submenu: heading for
// it and still getting closer. When it stops or turns away the entry under it takes over at once, exactly as WPF would.
internal static class MenuAim
{
	private const int TickMs = 30, PatienceMs = 220;

	private const double Slack = 40.0;   // DIP above and below the submenu that still count as heading for it

	private static MenuItem? _open, _under;

	private static Point _from;

	private static double _best;

	private static long _since;

	private static bool _replay;

	private static DispatcherTimer? _timer;

	// where the pointer was on the entry with the open submenu, the last moments of it
	private static readonly Queue<(Point At, long When)> Trail = new Queue<(Point, long)>();

	internal static bool Off;   // the check shows with it what happens without this class

	internal static Func<Point>? QaPointer;

	private static Rect? _qaSubmenu;   // where the submenu would be, for a check that opens nothing on the screen

	private static bool _hooked;

	internal static void Hook()
	{
		if (_hooked)
		{
			return;
		}
		_hooked = true;
		EventManager.RegisterClassHandler(typeof(MenuItem), Mouse.MouseMoveEvent, new MouseEventHandler(OnMove));
		EventManager.RegisterClassHandler(typeof(MenuItem), Mouse.MouseLeaveEvent, new MouseEventHandler(OnLeave));
		EventManager.RegisterClassHandler(typeof(MenuItem), Mouse.MouseEnterEvent, new MouseEventHandler(OnEnter));
		EventManager.RegisterClassHandler(typeof(MenuItem), Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler(delegate { Release(); }));
	}

	private static Point Pointer()
	{
		if (QaPointer != null)
		{
			return QaPointer();
		}
		return WindowUtil.TryGetCursorPos(out int x, out int y) ? new Point(x, y) : default;
	}

	private static void OnMove(object sender, MouseEventArgs e)
	{
		if (Off || _open != null || sender is not MenuItem { IsSubmenuOpen: true } item || !item.IsMouseOver && QaPointer == null)
		{
			return;
		}
		long now = Environment.TickCount64;
		Point at = Pointer();
		if (ScreenRect(item) is not Rect own || !own.Contains(at))
		{
			Trail.Clear();   // moves inside the submenu pass through its entry too
			return;
		}
		Trail.Enqueue((at, now));
		while (Trail.Count > 1 && (Trail.Count > 12 || now - Trail.Peek().When > 120))
		{
			Trail.Dequeue();
		}
	}

	private static void OnLeave(object sender, MouseEventArgs e)
	{
		if (Off || _replay || sender is not MenuItem item)
		{
			return;
		}
		if (_open != null)
		{
			// an entry that was only crossed never knew the pointer was there
			e.Handled = ReferenceEquals(item, _under);
			return;
		}
		if (!item.IsSubmenuOpen || item.Role != MenuItemRole.SubmenuHeader || Trail.Count == 0 || SubmenuOf(item) is not Rect sub)
		{
			return;
		}
		Point now = Pointer(), from = Trail.Peek().At;
		Trail.Clear();
		if (sub.Contains(now) || !Heading(from, now, sub, ScaleOf(item)))
		{
			return;
		}
		_open = item;
		_under = null;
		_from = from;
		_best = Away(now, sub);
		_since = Environment.TickCount64;
		_timer ??= NewTimer();
		_timer.Start();
		e.Handled = true;
	}

	private static void OnEnter(object sender, MouseEventArgs e)
	{
		if (_replay || _open == null || sender is not MenuItem item)
		{
			return;
		}
		if (ReferenceEquals(item, _open) || !ReferenceEquals(ItemsControl.ItemsControlFromItemContainer(item), ItemsControl.ItemsControlFromItemContainer(_open)))
		{
			End();   // back again, or arrived
			return;
		}
		_under = item;
		e.Handled = true;
	}

	private static DispatcherTimer NewTimer()
	{
		DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(TickMs) };
		t.Tick += delegate { Look(); };
		return t;
	}

	private static void Look()
	{
		if (_open == null || !_open.IsSubmenuOpen || SubmenuOf(_open) is not Rect sub)
		{
			End();
			return;
		}
		Point now = Pointer();
		if (sub.Contains(now))
		{
			End();
			return;
		}
		double away = Away(now, sub);
		if (away < _best - 0.5)
		{
			_best = away;
			_since = Environment.TickCount64;
		}
		if (!Heading(_from, now, sub, ScaleOf(_open)) || Environment.TickCount64 - _since > PatienceMs)
		{
			Release();
		}
	}

	private static void End()
	{
		_timer?.Stop();
		_open = _under = null;
		Trail.Clear();
	}

	// The pointer is not going there after all: what was held back happens now.
	private static void Release()
	{
		MenuItem? open = _open, under = _under;
		if (open == null)
		{
			return;
		}
		End();
		_replay = true;
		try
		{
			Raise(open, Mouse.MouseLeaveEvent);
			if (under != null && under.IsVisible && ScreenRect(under) is Rect r && r.Contains(Pointer()))
			{
				Raise(under, Mouse.MouseEnterEvent);
			}
		}
		finally
		{
			_replay = false;
		}
	}

	private static void Raise(MenuItem item, RoutedEvent what) => item.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = what, Source = item });

	// Inside the wedge from where it started to the near side of the submenu, and nearer to it than at the start.
	internal static bool Heading(Point from, Point now, Rect sub, double scale)
	{
		bool right = sub.Left + sub.Width / 2.0 >= from.X;
		double near = right ? sub.Left : sub.Right, whole = Math.Max(1.0, Math.Abs(near - from.X)), gone = right ? now.X - from.X : from.X - now.X;
		if (gone < 1.0)
		{
			return false;
		}
		double part = Math.Min(1.0, gone / whole), slack = Slack * scale;
		return now.Y >= from.Y + (sub.Top - slack - from.Y) * part - 3.0 * scale && now.Y <= from.Y + (sub.Bottom + slack - from.Y) * part + 3.0 * scale;
	}

	private static double Away(Point p, Rect sub) => p.X < sub.Left ? sub.Left - p.X : p.X > sub.Right ? p.X - sub.Right : 0.0;

	private static double ScaleOf(Visual v) => PresentationSource.FromVisual(v)?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;

	private static Rect? SubmenuOf(MenuItem item) => _qaSubmenu != null ? item.IsSubmenuOpen ? _qaSubmenu : null : item.Template?.FindName("PART_Popup", item) is Popup { IsOpen: true, Child: FrameworkElement child } ? ScreenRect(child) : null;

	private static Rect? ScreenRect(FrameworkElement e)
	{
		if (e.ActualWidth < 1.0 || PresentationSource.FromVisual(e) == null)
		{
			return null;
		}
		return new Rect(e.PointToScreen(default), e.PointToScreen(new Point(e.ActualWidth, e.ActualHeight)));
	}

	// ----- check (--looktest): the entries of a menu are told of a pointer that goes the different ways

	private sealed class QaMenu : MenuBase
	{
	}

	// Without a popup, in a window off the screens that never takes the focus.
	internal static (bool Ok, string Note) Qa()
	{
		Hook();   // the diagnostics leave before the shell sets its menus up
		ControlTemplate plain = new ControlTemplate(typeof(MenuItem)) { VisualTree = new FrameworkElementFactory(typeof(Border)) };
		plain.VisualTree.SetValue(Border.BackgroundProperty, Brushes.Gray);
		MenuItem Row(bool sub)
		{
			MenuItem m = new MenuItem { Template = plain, Style = null, Width = 190.0, Height = 32.0 };
			if (sub)
			{
				m.Items.Add(new MenuItem { Header = "one" });
			}
			return m;
		}
		QaMenu menu = new QaMenu { Template = new ControlTemplate(typeof(QaMenu)) { VisualTree = new FrameworkElementFactory(typeof(ItemsPresenter)) } };
		MenuItem crossed = Row(true), header = Row(true);
		foreach (MenuItem m in new[] { Row(false), Row(false), crossed, header })
		{
			menu.Items.Add(m);
		}
		using System.Windows.Interop.HwndSource host = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("Menu test", 190, 128)
		{
			PositionX = -6000, PositionY = 300, WindowStyle = unchecked((int)0x90000000), ExtendedWindowStyle = 0x08000080
		});
		host.RootVisual = menu;
		SnapDiagnostics.Pump(80);
		try
		{
			if (ScreenRect(header) is not Rect row)
			{
				return (false, "the test menu has no place");
			}
			_qaSubmenu = new Rect(row.Right + 3.0, row.Bottom - 170.0, 200.0, 170.0);
			return Qa(menu, crossed, header);
		}
		finally
		{
			_qaSubmenu = null;
		}
	}

	// The real taskbar menu on the screen: only when the PC is free (WIN81LAYER_SNAP_FOCUS).
	internal static (bool Ok, string Note) QaReal()
	{
		Hook();
		MenuItem crossed = TaskbarContextMenu.Sub("Add to group", TaskbarContextMenu.Leaf("New group", delegate { })), header = TaskbarContextMenu.Sub("More",
			TaskbarContextMenu.Leaf("Open file location", delegate { }), TaskbarContextMenu.Leaf("Copy path", delegate { }), TaskbarContextMenu.Leaf("Run as administrator", delegate { }),
			TaskbarContextMenu.Leaf("Pin to Start", delegate { }), TaskbarContextMenu.Leaf("Properties", delegate { }));
		// at the foot of the screen, as over the taskbar: there the submenu reaches upwards, past the entry above its own
		ContextMenu menu = new ContextMenu { Placement = PlacementMode.AbsolutePoint, HorizontalOffset = 500.0, VerticalOffset = SystemParameters.WorkArea.Bottom - 4.0 };
		foreach (object o in new object[] { TaskbarContextMenu.Leaf("Open new window", delegate { }), TaskbarContextMenu.Leaf("Close window", delegate { }), TaskbarContextMenu.Sep(), crossed, header })
		{
			menu.Items.Add(o);
		}
		TaskbarContextMenu.ApplyTheme(menu);
		menu.IsOpen = true;
		SnapDiagnostics.Pump(300);
		try
		{
			return menu.IsOpen ? Qa(menu, crossed, header) : (false, "the menu does not stay open");
		}
		finally
		{
			menu.IsOpen = false;
			SnapDiagnostics.Pump(60);
		}
	}

	private static (bool Ok, string Note) Qa(ItemsControl menu, MenuItem crossed, MenuItem header)
	{
		List<string> bad = new List<string>();
		Point at = default;
		QaPointer = () => at;
		MenuItem? on = null;
		void To(Point p)
		{
			at = p;
			MenuItem? hit = SubmenuOf(header) is Rect s && s.Contains(p) ? null : menu.Items.OfType<MenuItem>().FirstOrDefault(m => ScreenRect(m) is Rect r && r.Contains(p));
			if (!ReferenceEquals(hit, on))
			{
				if (on != null)
				{
					Raise(on, Mouse.MouseLeaveEvent);
				}
				on = hit;
				if (on != null)
				{
					Raise(on, Mouse.MouseEnterEvent);
				}
			}
			if (on != null)
			{
				on.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseMoveEvent, Source = on });
			}
			SnapDiagnostics.Pump(12);
		}
		void Walk(Point a, Point b, int steps)
		{
			for (int i = 1; i <= steps; i++)
			{
				To(a + (b - a) * i / steps);
			}
		}
		Point Middle(MenuItem m)
		{
			Rect r = ScreenRect(m)!.Value;
			return new Point(r.Left + r.Width * 0.55, r.Top + r.Height / 2.0);
		}
		void Start()
		{
			End();
			on = null;
			crossed.IsSubmenuOpen = false;
			To(Middle(header));
			header.IsSubmenuOpen = true;
			SnapDiagnostics.Pump(250);
			To(Middle(header) + new Vector(2.0, 0.0));
		}
		int delay = SystemParameters.MenuShowDelay;
		string State() => (header.IsSubmenuOpen ? "kept" : "gone") + (crossed.IsSubmenuOpen ? ", the crossed one open" : "");
		string note = "menu delay " + delay + " ms";
		try
		{
			foreach (bool off in new[] { true, false })
			{
				Off = off;
				Start();
				if (SubmenuOf(header) is not Rect sub)
				{
					return (false, "the submenu does not open");
				}
				Rect wayRow = ScreenRect(crossed)!.Value;
				// to an entry of the submenu that is higher than the row above the header
				Point goal = new Point(sub.Left < wayRow.Left ? sub.Right - 14.0 : sub.Left + 14.0, wayRow.Top - 6.0);
				Walk(at, goal, 14);
				SnapDiagnostics.Pump(delay + 200);
				note += " | slanted " + (off ? "without: " : "with: ") + State();
				if (off ? header.IsSubmenuOpen && delay < 100 : !header.IsSubmenuOpen || crossed.IsSubmenuOpen)
				{
					bad.Add("slanted, off=" + off + ": " + State());
				}
			}
			Start();
			Walk(at, at + new Vector(SubmenuOf(header) is Rect beside ? (beside.Left > at.X ? beside.Left + 12.0 : beside.Right - 12.0) - at.X : 0.0, 0.0), 14);
			SnapDiagnostics.Pump(delay + 200);
			if (!header.IsSubmenuOpen)
			{
				bad.Add("straight across: " + State());
			}
			Start();
			Walk(at, Middle(crossed) - new Vector(3.0, 0.0), 6);
			SnapDiagnostics.Pump(delay + 60);
			if (header.IsSubmenuOpen || !crossed.IsSubmenuOpen)
			{
				bad.Add("straight up: " + State());
			}
			Start();
			Walk(at, Middle(crossed) + new Vector(26.0, 0.0), 6);
			bool held = header.IsSubmenuOpen;
			SnapDiagnostics.Pump(PatienceMs + delay + 160);
			if (!held || header.IsSubmenuOpen || !crossed.IsSubmenuOpen)
			{
				bad.Add("slanted, then resting: held=" + held + ", " + State());
			}
			note += " | straight up and resting switch";
		}
		finally
		{
			Off = false;
			QaPointer = null;
			End();
		}
		return (bad.Count == 0, bad.Count == 0 ? note : string.Join(" | ", bad) + " (" + note + ")");
	}
}
