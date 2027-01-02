#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Win81Layer;

// What a bar carries. One bar with everything on each screen, or (AppSettings.MenuBar) two: a slim line at the top with
// Start, the name of the app in front, the tray and the clock, and a dock with the apps on the taskbar's own edge. Or
// (BarsJoined) one island in the middle of an edge, with Start, the apps, the tray and the clock on it.
public enum BarRole
{
	Whole,
	Menu,
	Dock,
	One
}

public partial class TaskbarWindow
{
	private readonly BarRole _role;

	internal BarRole Role => _role;

	internal const double MenuHeight = 28.0;

	// With the looks of a dock: larger icons that stand over a dot, hop, and go dark when pressed.
	private bool LikeDock => _role is BarRole.Dock or BarRole.One;

	private bool OnSide => _position is "Left" or "Right";

	internal const double Head = 10.0;

	// Clear space above the dock's island, for the icons that grow out of it (DIP). It lets the mouse through. (At the top
	// edge and at the sides they grow inside their own places.)
	private double Headroom => LikeDock && HasIslands && !OnSide && _position != "Top" ? Head : 0.0;

	// The side of an app's place on the bar.
	private const double Place = 48.0;

	// This bar's window, across its edge (DIP).
	public double HeightPx => _role == BarRole.Menu ? MenuHeight : _role == BarRole.One && OnSide ? Math.Max(Place, TaskbarMetrics.BarHeight) : TaskbarMetrics.BarHeight + Headroom;

	private double BarIcon => LikeDock ? TaskbarMetrics.IconSize + 4.0 : TaskbarMetrics.IconSize;

	private double StartGlyphDip => _role == BarRole.Menu ? 16.0 : TaskbarMetrics.StartGlyphSize;

	// The screen edge kept free for this bar. The menu bar's strip is added to what the dock asks for on the same screen.
	private void ReserveArea(int thickPx, bool again = false)
	{
		if (!_tbTargetValid)
		{
			return;   // a test bar off the screens
		}
		if (_role == BarRole.Menu)
		{
			TaskbarWorkArea.SetTop(_screen, thickPx);
			return;
		}
		int free = KeepsStrip(_role, SettingsStore.Current) ? thickPx - (int)Math.Round(Headroom * DpiScale()) : 0;
		if (again)
		{
			TaskbarWorkArea.EnsureReserved(_screen, _position, free);
		}
		else
		{
			TaskbarWorkArea.Reserve(_screen, _position, free);
		}
	}

	// The bars of the macOS style, as two or as one.
	internal static bool WantsMenuBar(AppSettings s) => s.MenuBar && s.TaskbarEnabled;

	internal static bool Joined(AppSettings s) => WantsMenuBar(s) && s.BarsJoined && Look.Premium;

	internal static bool TwoBars(AppSettings s) => WantsMenuBar(s) && !Joined(s);

	internal static BarRole[] RolesFor(AppSettings s) => Joined(s) ? new[] { BarRole.One } : WantsMenuBar(s) ? new[] { BarRole.Menu, BarRole.Dock } : new[] { BarRole.Whole };

	// The edge a bar of this role lies on: the menu bar always at the top, the dock on the taskbar's edge but never there.
	private string EdgeFor(AppSettings s) => _role switch
	{
		BarRole.Menu => "Top",
		BarRole.Dock => EdgeOfDock(s),
		_ => s.TaskbarPosition
	};

	// Where Start opens from: the edge of the bar with the Start button on it, and whether the panel stands in the middle.
	internal static (string Edge, bool Centered) StartPlace(AppSettings s) => TwoBars(s)
		? ("Top", false)
		: (string.IsNullOrEmpty(s.TaskbarPosition) ? "Bottom" : s.TaskbarPosition, Joined(s) || string.Equals(s.TaskbarAlignment, "Center", StringComparison.OrdinalIgnoreCase));

	// The parts this role does not have, once, before the first layout.
	private void SetUpRole()
	{
		if (_role == BarRole.Dock)
		{
			TrayRoot.Visibility = Visibility.Collapsed;
			StartButton.Visibility = Visibility.Collapsed;
		}
		else if (_role == BarRole.One)
		{
			ShowDesktop.Visibility = Visibility.Collapsed;
			ClockInLine(_orientedVertical != true);
			LeftCluster.Children.Add(_split);
			TrayRoot.Children.Insert(0, _splitTray);
		}
		else if (_role == BarRole.Menu)
		{
			PinnedHost.Visibility = Visibility.Collapsed;
			TaskArea.Visibility = Visibility.Collapsed;
			ShowDesktop.Visibility = Visibility.Collapsed;
			FrontApp.Visibility = Visibility.Visible;
			StartButton.Width = 42.0;
			// the search sign stands with the other signs, before the clock
			LeftCluster.Children.Remove(SearchBtn);
			TrayRoot.Children.Insert(TrayRoot.Children.IndexOf(ClockPanel), SearchBtn);
			SearchBtn.Width = 32.0;
			ClockInLine(true);
			ClockHover.Margin = new Thickness(1.0, 3.0, 5.0, 3.0);   // (the corner of the screen belongs to the clock too)
		}
	}

	// The clock as on a Mac: one line of the same writing, the day and the date, then the time. A bar at the side has the time
	// with the date below it. (Asked at every layout of the tray: only a change touches the words, or one layout asks for the next.)
	private bool? _clockLine;

	private void ClockInLine(bool line)
	{
		if (_clockLine == line)
		{
			return;
		}
		_clockLine = line;
		ClockText.Orientation = line ? Orientation.Horizontal : Orientation.Vertical;
		ClockText.Children.Remove(ClockDate);
		ClockText.Children.Insert(line ? 0 : 1, ClockDate);
		ClockDate.FontFamily = ClockTime.FontFamily = MenuFont;
		ClockTime.FontWeight = FontWeights.SemiBold;
		ClockDate.FontWeight = line ? FontWeights.SemiBold : FontWeights.Normal;
		ClockTime.FontSize = line && _role == BarRole.Menu ? 12.5 : 13.0;
		ClockDate.FontSize = line ? ClockTime.FontSize : 11.0;
		ClockDate.SetResourceReference(TextBlock.ForegroundProperty, line ? "TB.Ink" : "TB.WCC");
		ClockDate.Margin = new Thickness(0.0, 0.0, line ? 8.0 : 0.0, 0.0);
	}

	// The hair lines on the one bar: between Start and the apps, and between these and the tray.
	private readonly Border _split = new Border { IsHitTestVisible = false }, _splitTray = new Border { IsHitTestVisible = false };

	private static readonly FontFamily MenuFont = new FontFamily("Segoe UI Variable Text, Segoe UI");

	// A bar at the side has no room for "2:00 AM" in one line: what says morning or afternoon goes below the time.
	private void TellTime(DateTime now)
	{
		string time = ClockFormat.Short(now), date = now.ToString(ClockDateFormat);
		int gap = _orientedVertical == true ? time.IndexOf(' ') : -1;
		if (gap > 0)
		{
			(time, date) = (time[..gap], time[(gap + 1)..] + "\n" + date);
		}
		ClockDate.TextAlignment = gap > 0 ? TextAlignment.Center : TextAlignment.Left;
		(ClockTime.Text, ClockDate.Text) = (time, date);
	}

	private string ClockDateFormat => _orientedVertical == true ? "d/M" : _role is BarRole.Menu or BarRole.One ? "ddd d MMM" : "ddd, d MMM";

	// The buttons that belong to another bar of the same screen.
	private void ApplyRoleButtons()
	{
		AppSettings s = SettingsStore.Load();
		if (_role is BarRole.Menu or BarRole.Dock && s.SearchPlace == "Dock" != (_role == BarRole.Dock))
		{
			SearchBtn.Visibility = Visibility.Collapsed;
		}
		ShapeSigns(_role != BarRole.Menu && s.SearchShape == "Field" && _orientedVertical != true);
		if (_role == BarRole.Menu)
		{
			TaskViewBtn.Visibility = Visibility.Collapsed;
			AddressBox.Visibility = Visibility.Collapsed;
		}
	}

	internal Rect QaSearch() => SearchBtn.IsVisible ? SearchBtn.TransformToAncestor(this).TransformBounds(new Rect(0.0, 0.0, SearchBtn.ActualWidth, SearchBtn.ActualHeight)) : new Rect(0.0, 0.0, 0.0, 0.0);

	private string _signs = "";

	private static readonly FontFamily SignFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

	// The search and task view buttons. On the dock each of them is an icon like the others: a place of the same width, on the
	// same line, growing from its foot under the mouse and going dark when pressed. The search can be a small field instead.
	private void ShapeSigns(bool field)
	{
		bool dock = LikeDock && HasIslands, side = dock && OnSide;
		string shape = field ? "field " + TaskbarMetrics.BarHeight + ShellStyle.Now : side ? "dock at the side" : dock ? "dock" : "plain";
		if (_signs == shape)
		{
			return;
		}
		_signs = shape;
		ShapeSign(TaskViewBtn, "\uE7C4", dock, side);
		ShapeSign(SearchBtn, "\uE721", dock, side);
		if (_role == BarRole.Menu)
		{
			SearchBtn.Width = 32.0;
		}
		if (field)
		{
			TextBlock sign = new TextBlock { Text = "\uE721", FontSize = 13.0, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0.0, 0.0, 9.0, 0.0) };
			TextBlock word = new TextBlock { Text = "Search", FontFamily = MenuFont, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0.0, 0.0, 0.0, 1.0) };
			StackPanel both = new StackPanel { Orientation = Orientation.Horizontal };
			both.Children.Add(sign);
			both.Children.Add(word);
			(double high, double apart, double round) = FieldSize();
			Style lit = new Style(typeof(Border));
			lit.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("TB.Lift1")));
			foreach ((DependencyProperty when, string how) in new[] { (IsMouseOverProperty, "TB.Lift2"), (System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, "TB.Lift3") })
			{
				DataTrigger at = new DataTrigger { Binding = new System.Windows.Data.Binding(when.Name) { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) }, Value = true };
				at.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension(how)));
				lit.Triggers.Add(at);
			}
			SearchBtn.Content = new Border { Child = both, Style = lit, Width = 132.0, Height = high, CornerRadius = new CornerRadius(round), Padding = new Thickness(11.0, 0.0, 11.0, 0.0), VerticalAlignment = VerticalAlignment.Center };
			// the first thing on a dock stands as far from its end as from its top and its foot, and from the first icon as the icons from each other
			SearchBtn.Width = 132.0;
			SearchBtn.Margin = _role == BarRole.Dock && dock ? new Thickness(apart - 6.0, 0.0, (Place - TaskbarMetrics.IconSize) * 0.5, 0.0) : new Thickness(8.0, 0.0, 8.0, 0.0);
			SearchBtn.SetResourceReference(PaddingProperty, "TB.FieldLift");
			SearchBtn.Resources["TB.GlyphHover"] = SearchBtn.Resources["TB.GlyphPressed"] = Brushes.Transparent;
		}
	}

	// How tall the search field is on this bar, its distance from the island around it, and its corners: a pill in Windows 11, in
	// the others corners that run alongside the island's.
	private (double High, double Apart, double Round) FieldSize()
	{
		double bar = TaskbarMetrics.BarHeight;
		if (!Look.Premium)
		{
			return (Math.Min(32.0, bar - 8.0), 0.0, 0.0);
		}
		double apart = bar >= 50.0 ? 8.0 : bar >= 44.0 ? 7.0 : 5.0, high = bar - 2.0 * (bar >= 50.0 ? 4.0 : 3.0) - 2.0 * apart;
		return (high, apart, ShellStyle.Now == StyleKind.Windows11 ? high * 0.5 : AppIsland.CornerRadius.TopLeft > apart ? AppIsland.CornerRadius.TopLeft - apart : high * 0.5);
	}

	// QA: the field itself, in the bar.
	internal Rect QaField() => SearchBtn.Content is Border b && _signs.StartsWith("field") ? b.TransformToAncestor((FrameworkElement)base.Content).TransformBounds(new Rect(b.RenderSize)) : default;

	private static void ShapeSign(Button b, string sign, bool dock, bool side)
	{
		b.ClearValue(MarginProperty);
		b.Height = side ? Place : double.NaN;
		b.Resources.Clear();
		if (Look.Premium)
		{
			b.FontFamily = SignFont;   // (the same glass as in the search window, with its handle on the same side)
		}
		if (!dock)
		{
			b.Content = sign;
			b.Width = 44.0;
			b.ClearValue(PaddingProperty);
			return;
		}
		Border box = new Border { Background = Brushes.Transparent, Child = new TextBlock { Text = sign, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
		box.SetResourceReference(WidthProperty, "TB.IconSize");
		box.SetResourceReference(HeightProperty, "TB.IconSize");
		box.RenderTransformOrigin = new Point(0.5, 0.78);   // (the foot of the sign itself, which is smaller than its place)
		box.RenderTransform = new ScaleTransform(1.0, 1.0);
		b.Content = box;
		b.Width = Place;
		b.SetResourceReference(PaddingProperty, "TB.TileLift");
	}

	private bool IsDockSign(DependencyObject? place) => _signs is "dock" or "dock at the side" && (ReferenceEquals(place, SearchBtn) || ReferenceEquals(place, TaskViewBtn));

	// ----- the menu bar: the app in front

	private static readonly ConcurrentDictionary<string, string> AppNames = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	private readonly TaskWindow _front = new TaskWindow();

	private nint _frontAsked;

	private void ShowFrontApp(nint window)
	{
		if (window == _frontAsked && FrontApp.Content != null)
		{
			return;
		}
		_frontAsked = window;
		Task.Run(() =>
		{
			string name = "";
			try { name = FrontName(window); } catch { }
			TaskbarWorkArea.KeepClear(window);   // a window that has just opened may stand where the menu bar is
			Dispatcher.BeginInvoke((Action)(() =>
			{
				if (_stopped || window != _frontAsked)
				{
					return;
				}
				_front.Hwnd = name == DesktopName ? IntPtr.Zero : window;
				FrontApp.Content = name;
			}));
		});
	}

	private const string DesktopName = "Desktop";

	// Any thread. The name the program gives itself, for a window of a program that hosts others the window's own title.
	private static string FrontName(nint window)
	{
		if (window == IntPtr.Zero)
		{
			return DesktopName;
		}
		StringBuilder cls = new StringBuilder(64);
		GetClassName(window, cls, cls.Capacity);
		string kind = cls.ToString();
		if (kind is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
		{
			return DesktopName;
		}
		if (kind is "CabinetWClass" or "ExploreWClass")
		{
			return "File Explorer";
		}
		if (OwnWindows.Name(window) is string known)
		{
			return known;
		}
		string? exe = WindowList.GetExePath(window);
		string file = string.IsNullOrEmpty(exe) ? "" : Path.GetFileNameWithoutExtension(exe);
		if (file is "SearchHost" or "SearchApp" or "StartMenuExperienceHost" or "ShellExperienceHost" or "ShellHost" or "TextInputHost" or "LockApp")
		{
			return DesktopName;   // parts of Windows' own shell, and no program to anybody
		}
		bool ours = TrayReader.ProcessIdOf(window) == (uint)Environment.ProcessId;   // PC settings and the like
		if (ours || file.Length == 0 || file.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) || file.Equals("explorer", StringComparison.OrdinalIgnoreCase) || kind == "ConsoleWindowClass")
		{
			StringBuilder title = new StringBuilder(200);
			GetWindowText(window, title, title.Capacity);
			return title.Length > 0 ? title.ToString() : file.Length > 0 ? file : DesktopName;
		}
		return AppNames.GetOrAdd(exe!, path =>
		{
			string? own = null;
			try { own = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim(); } catch { }
			return string.IsNullOrEmpty(own) ? Path.GetFileNameWithoutExtension(path) : own;
		});
	}

	[System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
	private static extern int GetWindowText(nint window, StringBuilder text, int max);

	// A click on the name opens the same menu the app's own button has.
	private void OnFrontApp(object sender, MouseButtonEventArgs e)
	{
		e.Handled = true;
		if (_front.Hwnd != IntPtr.Zero && WindowList.IsWindowAlive(_front.Hwnd))
		{
			FrontApp.DataContext = _front;
			OnTaskRightClick(FrontApp, e);
		}
	}

	// ----- the menu of the sign at the left end, as on a Mac

	internal static ContextMenu LogoMenu()
	{
		ContextMenu m = new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"] };
		TaskbarContextMenu.ApplyTheme(m);
		m.Items.Add(TaskbarContextMenu.Leaf("About This PC", 0xE946, AboutWindow.Open));
		m.Items.Add(TaskbarContextMenu.Sep());
		m.Items.Add(TaskbarContextMenu.Leaf("System Settings\u2026", 0xE713, delegate { (Application.Current as App)?.OpenPcSettings("home"); }));
		m.Items.Add(TaskbarContextMenu.Leaf("Task Manager", 0xE9D9, ActivityWindow.OpenTaskManager));
		m.Items.Add(TaskbarContextMenu.Leaf(Joined(SettingsStore.FastSnapshot) ? "Bar settings\u2026" : "Bar and dock settings\u2026", 0xE90F, delegate { TaskbarContextMenu.OpenTaskbarProperties?.Invoke(); }));
		m.Items.Add(TaskbarContextMenu.Sub("Focus and modes", 0xE7B3, ModeMenu.Items().ToArray()));
		if (ShowTools.Menu() is { } show)
		{
			m.Items.Add(show);
		}
		m.Items.Add(TaskbarContextMenu.Sep());
		m.Items.Add(TaskbarContextMenu.Leaf("Sleep", 0xE708, PowerActions.Sleep));
		m.Items.Add(TaskbarContextMenu.Leaf("Restart", 0xE777, PowerActions.Restart));
		m.Items.Add(TaskbarContextMenu.Leaf("Shut Down", 0xE7E8, PowerActions.ShutDown));
		m.Items.Add(TaskbarContextMenu.Sep());
		m.Items.Add(TaskbarContextMenu.Leaf("Lock Screen", 0xE72E, PowerActions.Lock));
		return m;
	}

	private bool OpenLogoMenu()
	{
		if (_role is not (BarRole.Menu or BarRole.One) || !StartButton.IsMouseOver)
		{
			return false;
		}
		ContextMenu m = LogoMenu();
		m.PlacementTarget = StartButton;
		m.Placement = _role == BarRole.Menu ? PlacementMode.Bottom : FlyoutMode();
		(m.HorizontalOffset, m.VerticalOffset) = m.Placement switch { PlacementMode.Bottom => (0.0, 4.0), PlacementMode.Right => (4.0, 0.0), PlacementMode.Left => (-4.0, 0.0), _ => (0.0, Headroom - 4.0) };
		OpenTrackedMenu(m);
		return true;
	}

	// ----- where the icon of a window's app stands

	private static readonly System.Collections.Generic.List<TaskbarWindow> Standing = new System.Collections.Generic.List<TaskbarWindow>();

	// On the screen the window is on if there is a bar with it, else on another one. The place is that of the shown bar, also
	// while it is hidden. Null: no bar has it.
	internal static System.Drawing.Rectangle? IconPlace(nint window)
	{
		System.Drawing.Rectangle? other = null;
		foreach (TaskbarWindow bar in Standing)
		{
			if (bar._role != BarRole.Menu && !bar._stopped && bar._tbTargetValid && bar.PlaceOfIcon(window) is System.Drawing.Rectangle place)
			{
				if (bar.MonitorIs(window))
				{
					return place;
				}
				other ??= place;
			}
		}
		return other;
	}

	private System.Drawing.Rectangle? PlaceOfIcon(nint window)
	{
		FrameworkElement? button = null;
		foreach (PinItem p in _visiblePinItems)
		{
			if (p.RunningHwnds.Contains(window))
			{
				button = PinnedHost.ItemContainerGenerator.ContainerFromItem(p) as FrameworkElement;
				break;
			}
		}
		if (button == null)
		{
			foreach (TaskWindow t in _visibleTasks)
			{
				if (t.Hwnd == window || t.Members.Contains(window))
				{
					button = TaskHost.ItemContainerGenerator.ContainerFromItem(t) as FrameworkElement;
					break;
				}
			}
		}
		FrameworkElement? icon = button == null ? null : FindIcon(button) ?? button;
		if (icon == null || !icon.IsLoaded || icon.ActualWidth < 1.0 || Content is not Visual inside || !icon.IsDescendantOf(this))
		{
			return null;
		}
		Rect r = icon.TransformToAncestor(this).TransformBounds(new Rect(icon.RenderSize));
		double s = DpiScale();
		System.Drawing.Rectangle at = System.Drawing.Rectangle.FromLTRB((int)Math.Round(r.Left * s), (int)Math.Round(r.Top * s), (int)Math.Round(r.Right * s), (int)Math.Round(r.Bottom * s));
		at.Offset(_tbTargetX, _tbTargetY);
		return System.Drawing.Rectangle.Intersect(at, _screen.Bounds) is { Width: > 0, Height: > 0 } seen ? seen : null;
	}

	// ----- the open windows with the apps they belong to, the last used first (SwitchPanel)

	internal static System.Collections.Generic.List<(nint Window, string Title, object Of, string Name, ImageSource? Icon)> OpenApps()
	{
		System.Collections.Generic.Dictionary<nint, (object Of, string? Name, ImageSource? Icon)> known = new System.Collections.Generic.Dictionary<nint, (object, string?, ImageSource?)>();
		foreach (TaskbarWindow bar in Standing)
		{
			if (bar._role == BarRole.Menu || bar._stopped)
			{
				continue;
			}
			foreach (PinItem p in bar._pinItems)
			{
				foreach (nint w in p.RunningHwnds)
				{
					known.TryAdd(w, (p, p.Name, p.Icon));
				}
			}
			foreach (TaskWindow t in bar._tasks)
			{
				known.TryAdd(t.Hwnd, (t, null, t.Icon));
				foreach (nint w in t.Members)
				{
					known.TryAdd(w, (t, null, t.Icon));
				}
			}
		}
		return Ordered(WindowList.Enumerate(IntPtr.Zero, PcSettingsWindow.LiveHwnd), FrontWatch.Recent).Select(w =>
		{
			(object of, string? name, ImageSource? icon) = known.TryGetValue(w.Hwnd, out var k) ? k : (w.Hwnd, null, null);
			return (w.Hwnd, w.Title, of, name is { Length: > 0 } ? name : NameOf(w.Hwnd, w.Title), icon ?? (known.ContainsKey(w.Hwnd) ? null : WindowList.GetIcon(w.Hwnd)));
		}).ToList();
	}

	private static string NameOf(nint window, string title)
	{
		try { return FrontName(window); }
		catch { return title; }
	}

	// Windows' own order from the top down has the windows that always stay on top first; the order of use goes before it.
	internal static System.Collections.Generic.IEnumerable<(nint Hwnd, string Title)> Ordered(System.Collections.Generic.List<(nint Hwnd, string Title)> open, System.Collections.Generic.List<nint> recent)
	{
		return open.OrderBy(w => recent.IndexOf(w.Hwnd) is int i and >= 0 ? i : int.MaxValue);   // (equal ones keep their order)
	}

	// ----- the icon of a program that is starting hops until its window is there

	private const double HopTime = 0.62;

	private const int MostHops = 10;

	// With reduced motion nothing hops: the dot under the icon shows itself twice.
	private bool Pulse(FrameworkElement place)
	{
		if (!LikeDock || !SettingsStore.FastSnapshot.DockHop || VisualTreeHelper.GetChildrenCount(place) == 0 || VisualTreeHelper.GetChild(place, 0) is not Button button || button.Template?.FindName("Ind", button) is not FrameworkElement dot)
		{
			return false;
		}
		if (dot.HasAnimatedProperties)
		{
			return true;
		}
		bool open = dot.Visibility == Visibility.Visible;
		double low = open ? 0.25 : 0.0;
		MacSprings s = MacTokens.Now.Springs;
		dot.Visibility = Visibility.Visible;
		DoubleAnimationUsingKeyFrames twice = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
		double at = 0.0;
		twice.KeyFrames.Add(new DiscreteDoubleKeyFrame(low, KeyTime.FromTimeSpan(TimeSpan.Zero)));
		for (int i = 0; i < 2; i++)
		{
			foreach ((double to, double time) in new[] { (1.0, s.FadeIn), (1.0, 0.16), (i == 1 && open ? 1.0 : low, s.FadeOut), (i == 1 && open ? 1.0 : low, 0.14) })
			{
				twice.KeyFrames.Add(new LinearDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(at += time))));
			}
		}
		twice.Completed += delegate
		{
			dot.BeginAnimation(OpacityProperty, null);
			dot.ClearValue(VisibilityProperty);
		};
		dot.BeginAnimation(OpacityProperty, twice);
		return true;
	}

	// A program was started in Start: its icon on the bar hops as if it had been clicked there, until its window is there. (The new
	// design of the macOS style. One that is open already has nothing to wait for.)
	internal static void Started(AppEntry a)
	{
		if (!MacTokens.NewNow)
		{
			return;
		}
		foreach (TaskbarWindow bar in Standing)
		{
			if (bar._role != BarRole.Menu && !bar._stopped && bar.IsVisible)
			{
				bar.HopFor(a);
			}
		}
	}

	private bool HopFor(AppEntry a)
	{
		static bool Same(string? x, string? y) => !string.IsNullOrEmpty(x) && string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
		PinnedTile? pin = _visiblePinItems.OfType<PinnedTile>().FirstOrDefault(p => Same(p.LaunchPath, a.LaunchPath) || Same(p.ExePath, a.LaunchPath) || Same(p.Aumid, a.AppId))
			?? _visiblePinItems.OfType<PinnedTile>().FirstOrDefault(p => Same(p.Name, a.Name));
		// (the bar of each screen may show only its own windows: every bar is asked. Two pins can be one program started in two ways)
		bool Open() => Standing.Any(b => !b._stopped && b._allTiles.Any(t => t.RunningHwnds.Count > 0
			&& (ReferenceEquals(t, pin) || Same(t.LaunchPath, pin!.LaunchPath) && string.Equals(t.Args ?? "", pin.Args ?? "", StringComparison.OrdinalIgnoreCase))));
		return pin != null && !Open() && PinnedHost.ItemContainerGenerator.ContainerFromItem(pin) is FrameworkElement button && Hop(button, Open);
	}

	private bool Hop(FrameworkElement button, Func<bool> there)
	{
		if (Motion.Still)
		{
			return Motion.Enabled && Pulse(button);
		}
		if (!LikeDock || _orientedVertical == true || !Motion.AllowPress || !SettingsStore.FastSnapshot.DockHop
			|| FindIcon(button) is not { } icon || VisualTreeHelper.GetParent(icon) is not FrameworkElement place)
		{
			return false;
		}
		if (place.RenderTransform is TranslateTransform { IsFrozen: false, HasAnimatedProperties: true })
		{
			return true;   // (it hops already)
		}
		// the icon under the mouse is a large one and has no room above it: it takes its own size for the time
		if (ReferenceEquals(_swollen.Icon, icon))
		{
			Grow(icon, 1.0, now: false, _position);
		}
		double high = Math.Min(20.0, Math.Max(8.0, (button.ActualHeight - icon.ActualHeight) / 2.0 + Headroom - 2.0));
		if (MacTokens.NewNow)
		{
			high = Math.Min(high, 0.36 * icon.ActualHeight);
		}
		TranslateTransform move = new TranslateTransform();
		place.RenderTransform = move;
		int hops = 0;
		void Once()
		{
			DoubleAnimationUsingKeyFrames hop = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(HopTime), FillBehavior = FillBehavior.Stop };
			hop.KeyFrames.Add(new EasingDoubleKeyFrame(-high, KeyTime.FromPercent(0.42), HopUp));
			hop.KeyFrames.Add(new EasingDoubleKeyFrame(0.0, KeyTime.FromPercent(0.84), HopDown));
			hop.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.0, KeyTime.FromPercent(1.0)));
			hop.Completed += delegate
			{
				if (++hops < MostHops && !there() && button.IsLoaded)
				{
					Once();
					return;
				}
				if (ReferenceEquals(place.RenderTransform, move))
				{
					place.RenderTransform = Transform.Identity;
				}
				if (ReferenceEquals(_swollen.Icon, icon))
				{
					_swollen = default;   // (the next move of the mouse makes it large again)
				}
			};
			move.BeginAnimation(TranslateTransform.YProperty, hop);
		}
		Once();
		return true;
	}

	// (tests: with reduced motion its dot shows itself twice and is then as it was)
	internal string QaPulse(int which)
	{
		if (PinnedHost.ItemContainerGenerator.ContainerFromIndex(which) is not FrameworkElement place || VisualTreeHelper.GetChild(place, 0) is not Button button || button.Template.FindName("Ind", button) is not FrameworkElement dot)
		{
			return "no dot";
		}
		Visibility was = dot.Visibility;
		if (!Hop(place, () => false))
		{
			return "nothing happens";
		}
		int times = 0;
		bool up = false, moved = false;
		for (int i = 0; i < 90; i++)
		{
			System.Windows.Threading.DispatcherFrame wait = new System.Windows.Threading.DispatcherFrame();
			System.Windows.Threading.DispatcherTimer t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15.0) };
			t.Tick += delegate { t.Stop(); wait.Continue = false; };
			t.Start();
			System.Windows.Threading.Dispatcher.PushFrame(wait);
			if (!up && dot.IsVisible && dot.HasAnimatedProperties && dot.Opacity > 0.8)
			{
				(up, times) = (true, times + 1);
			}
			up &= dot.Opacity > 0.4;
			moved |= FindIcon(place) is { } icon && VisualTreeHelper.GetParent(icon) is FrameworkElement { RenderTransform.Value.IsIdentity: false };
		}
		return times == 2 && !moved && dot.Visibility == was && !dot.HasAnimatedProperties ? "" : $"{times} times, the icon moved: {moved}, {was} -> {dot.Visibility}";
	}

	// (tests: an icon hops, stays inside the window, and is still when its window is there; empty: as it should be)
	internal string QaHop(int which)
	{
		if (PinnedHost.ItemContainerGenerator.ContainerFromIndex(which) is not FrameworkElement place || FindIcon(place) is not { } icon || VisualTreeHelper.GetParent(icon) is not FrameworkElement moves)
		{
			return "no icon";
		}
		bool open = false;
		if (!Hop(place, () => open))
		{
			return "it does not hop";
		}
		double most = 0.0;
		for (int i = 0; i < 30; i++)
		{
			System.Windows.Threading.DispatcherFrame wait = new System.Windows.Threading.DispatcherFrame();
			System.Windows.Threading.DispatcherTimer t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25.0) };
			t.Tick += delegate { t.Stop(); wait.Continue = false; };
			t.Start();
			System.Windows.Threading.Dispatcher.PushFrame(wait);
			most = Math.Min(most, moves.RenderTransform.Value.OffsetY);
		}
		double top = icon.TranslatePoint(default, this).Y - moves.RenderTransform.Value.OffsetY + most;
		open = true;
		System.Windows.Threading.DispatcherFrame rest = new System.Windows.Threading.DispatcherFrame();
		System.Windows.Threading.DispatcherTimer end = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1100.0) };
		end.Tick += delegate { end.Stop(); rest.Continue = false; };
		end.Start();
		System.Windows.Threading.Dispatcher.PushFrame(rest);
		return most > -7.0 || top < 0.0 || !moves.RenderTransform.Value.IsIdentity ? $"up {-most:0.0}, top at {top:0.0}, after {moves.RenderTransform.Value.OffsetY:0.0}" : "";
	}

	private static readonly IEasingFunction HopUp = Frozen(new QuadraticEase { EasingMode = EasingMode.EaseOut }), HopDown = Frozen(new QuadraticEase { EasingMode = EasingMode.EaseIn });

	private static IEasingFunction Frozen(QuadraticEase e)
	{
		e.Freeze();
		return e;
	}

	// ----- the icon under the mouse grows

	private (FrameworkElement? Slot, FrameworkElement? Icon) _swollen;

	private bool Magnifies => Look.Premium && HasIslands && _role != BarRole.Menu && SettingsStore.Current.TaskbarMagnify;

	private double SwellMost => Headroom > 0.0 ? 0.55 : 0.28;

	// How large the icon under the mouse gets. It stays inside its own place on the bar, and it is the only one that grows:
	// the icon that stands out is the one a click opens, and none lies over the next one.
	internal static double SwellFor(double icon, double place, double most) => icon <= 0.0 || place <= 0.0 ? 1.0
		: Math.Clamp((place - 2.0) / icon, 1.0, 1.0 + (place > 72.0 ? Math.Min(most, 0.2) : most));   // (a wide place has a name beside the icon)

	private void SetUpMagnify()
	{
		RootLayout.MouseMove += (_, _) => Swell(PlaceUnderMouse());
		RootLayout.MouseLeave += (_, _) =>
		{
			Swell(null);
			Dim(null);
		};
		if (LikeDock)
		{
			RootLayout.PreviewMouseLeftButtonDown += (_, _) => Dim(_swollen.Icon);
			RootLayout.PreviewMouseLeftButtonUp += (_, _) => Dim(null);
		}
	}

	private FrameworkElement? _dimmed;

	private const double Pressed = 0.55;

	// The icon that is pressed goes dark until it is let go.
	private void Dim(FrameworkElement? icon)
	{
		if (ReferenceEquals(icon, _dimmed))
		{
			return;
		}
		if (MacTokens.NewNow)
		{
			if (_dimmed != null)
			{
				Springs.Fade(_dimmed, 1.0, seconds: 0.14 / (1.0 - Pressed));
			}
			_dimmed = icon;
			if (icon != null)
			{
				Springs.Set(icon, OpacityProperty, Pressed);   // (the answer to the button comes at once)
			}
			return;
		}
		_dimmed?.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(140.0)) { EasingFunction = Motion.Decelerate, FillBehavior = FillBehavior.Stop });
		_dimmed = icon;
		icon?.BeginAnimation(OpacityProperty, new DoubleAnimation(0.55, TimeSpan.FromMilliseconds(50.0)) { EasingFunction = Motion.Decelerate });
	}

	private FrameworkElement? PlaceUnderMouse()
	{
		if (_pinDragging || !Magnifies || !Motion.AllowPress)
		{
			return null;
		}
		foreach (ItemsControl host in new ItemsControl[] { PinnedHost, TaskHost })
		{
			for (int i = 0; host.IsMouseOver && i < host.Items.Count; i++)
			{
				if (host.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement { IsMouseOver: true } place)
				{
					return place;
				}
			}
		}
		return IsDockSign(SearchBtn) && SearchBtn.IsMouseOver ? SearchBtn : IsDockSign(TaskViewBtn) && TaskViewBtn.IsMouseOver ? TaskViewBtn : null;
	}

	private void Swell(FrameworkElement? place, bool now = false)
	{
		place = Motion.Still ? null : place;   // (a wash answers the mouse then)
		if (ReferenceEquals(place, _swollen.Slot) && (place == null || _swollen.Icon is { IsLoaded: true }))
		{
			return;
		}
		if (_swollen.Icon != null)
		{
			Grow(_swollen.Icon, 1.0, now, _position);
		}
		_swollen = (place, place == null ? null : place is Button { Content: Border box } ? box : FindIcon(place));
		if (_swollen.Icon != null)
		{
			Grow(_swollen.Icon, SwellFor(_swollen.Icon.ActualWidth, OnSide ? place!.ActualHeight : place!.ActualWidth, SwellMost), now, _position);
		}
	}

	private static void Grow(FrameworkElement icon, double to, bool now, string edge)
	{
		// (away from the dots, which lie towards the edge of the screen, and at the top under the icon)
		icon.RenderTransformOrigin = edge switch { "Left" => new Point(0.0, 0.5), "Right" => new Point(1.0, 0.5), _ => new Point(0.5, 1.0) };
		if (icon.RenderTransform is not ScaleTransform { IsFrozen: false } scale)
		{
			icon.RenderTransform = scale = new ScaleTransform(1.0, 1.0);
		}
		if (MacTokens.NewNow)
		{
			MacSprings s = MacTokens.Now.Springs;
			if (now)
			{
				Springs.Set(scale, ScaleTransform.ScaleXProperty, to, ScaleTransform.ScaleYProperty);
			}
			else
			{
				Springs.Size(scale, to, to > 1.0 ? s.Control : s.Leave);
			}
			return;
		}
		if (now)
		{
			scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
			scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
			scale.ScaleX = scale.ScaleY = to;
			return;
		}
		DoubleAnimation grow = new DoubleAnimation(to, TimeSpan.FromMilliseconds(to > 1.0 ? 110.0 : 150.0)) { EasingFunction = Motion.Decelerate };
		scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
		scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
	}

	private static FrameworkElement? FindIcon(DependencyObject at)
	{
		for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
		{
			DependencyObject child = VisualTreeHelper.GetChild(at, i);
			if (child is Image image)
			{
				return image;
			}
			if (FindIcon(child) is FrameworkElement deeper)
			{
				return deeper;
			}
		}
		return null;
	}

	// ----- the name of an app

	// It stands clear of the bar over the middle of the app's button. At the mouse, where hints usually are, it would lie on
	// the next icons. An open app shows the pictures of its windows there, with their names.
	private void OnNameOpening(object sender, ToolTipEventArgs e)
	{
		if (sender is FrameworkElement { ToolTip: string { Length: > 0 } name } button && (PinnedHost.IsAncestorOf(button) || TaskHost.IsAncestorOf(button) || IsDockSign(button)))
		{
			if (!IsDockSign(button) && HwndsFor(button.DataContext).Item1.Count > 0)
			{
				e.Handled = true;
				return;
			}
			PlaceName(button, name);
		}
	}

	private Size PlaceName(FrameworkElement button, string name)
	{
		ToolTip hint = new ToolTip();
		hint.BeginInit();
		hint.Content = name;
		hint.EndInit();
		hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
		Size size = hint.DesiredSize;
		const double gap = 4.0;
		PlacementMode mode = FlyoutMode();
		bool side = mode is PlacementMode.Left or PlacementMode.Right;
		ToolTipService.SetPlacement(button, mode);
		ToolTipService.SetHorizontalOffset(button, side ? (mode == PlacementMode.Left ? -gap : gap) : Math.Round((button.ActualWidth - size.Width) * 0.5));
		ToolTipService.SetVerticalOffset(button, side ? Math.Round((button.ActualHeight - size.Height) * 0.5) : mode == PlacementMode.Top ? -gap : gap);
		return size;
	}
}
