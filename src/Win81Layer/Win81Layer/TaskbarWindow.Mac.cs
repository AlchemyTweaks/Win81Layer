#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Win81Layer;

// What a bar carries. One bar with everything on each screen, or (AppSettings.MenuBar) two: a slim line at the top with
// Start, the name of the app in front, the tray and the clock, and a dock with the apps on the taskbar's own edge.
public enum BarRole
{
	Whole,
	Menu,
	Dock
}

public partial class TaskbarWindow
{
	private readonly BarRole _role;

	internal BarRole Role => _role;

	private const double MenuHeight = 28.0;

	// Clear space above the dock's island, for the icons that grow out of it (DIP). It lets the mouse through.
	private double Headroom => _role == BarRole.Dock && HasIslands ? 10.0 : 0.0;

	// This bar's window, across its edge (DIP).
	public double HeightPx => _role == BarRole.Menu ? MenuHeight : TaskbarMetrics.BarHeight + Headroom;

	private double BarIcon => _role == BarRole.Dock ? TaskbarMetrics.IconSize + 4.0 : TaskbarMetrics.IconSize;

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
		int free = thickPx - (int)Math.Round(Headroom * DpiScale());
		if (again)
		{
			TaskbarWorkArea.EnsureReserved(_screen, _position, free);
		}
		else
		{
			TaskbarWorkArea.Reserve(_screen, _position, free);
		}
	}

	internal static bool WantsMenuBar(AppSettings s) => s.MenuBar && s.TaskbarEnabled;

	// The edge a bar of this role lies on: the menu bar always at the top, the dock on the taskbar's edge but never there.
	private string EdgeFor(AppSettings s) => _role switch
	{
		BarRole.Menu => "Top",
		BarRole.Dock => s.TaskbarPosition is "Left" or "Right" ? s.TaskbarPosition : "Bottom",
		_ => s.TaskbarPosition
	};

	// Where Start opens from: the edge of the bar with the Start button on it, and whether the panel stands in the middle.
	internal static (string Edge, bool Centered) StartPlace(AppSettings s) => WantsMenuBar(s)
		? ("Top", false)
		: (string.IsNullOrEmpty(s.TaskbarPosition) ? "Bottom" : s.TaskbarPosition, string.Equals(s.TaskbarAlignment, "Center", StringComparison.OrdinalIgnoreCase));

	// The parts this role does not have, once, before the first layout.
	private void SetUpRole()
	{
		if (_role == BarRole.Dock)
		{
			TrayRoot.Visibility = Visibility.Collapsed;
			StartButton.Visibility = Visibility.Collapsed;
		}
		else if (_role == BarRole.Menu)
		{
			PinnedHost.Visibility = Visibility.Collapsed;
			TaskArea.Visibility = Visibility.Collapsed;
			ShowDesktop.Visibility = Visibility.Collapsed;
			FrontApp.Visibility = Visibility.Visible;
			StartButton.Width = 42.0;
			OverflowChevron.Content = "\uE70D";
			// the search sign stands with the other signs, before the clock
			LeftCluster.Children.Remove(SearchBtn);
			TrayRoot.Children.Insert(TrayRoot.Children.IndexOf(ClockPanel), SearchBtn);
			SearchBtn.Width = 32.0;
			// one line: the date, then the time
			ClockText.Orientation = Orientation.Horizontal;
			ClockText.Children.Remove(ClockDate);
			ClockText.Children.Insert(0, ClockDate);
			ClockDate.FontSize = ClockTime.FontSize = 12.5;
			ClockDate.SetResourceReference(TextBlock.ForegroundProperty, "TB.Ink");
			ClockDate.Margin = new Thickness(0.0, 0.0, 8.0, 0.0);
		}
	}

	private string ClockDateFormat => _orientedVertical == true ? "d/M" : _role == BarRole.Menu ? "ddd d MMM" : "ddd, d MMM";

	// The buttons that belong to another bar of the same screen.
	private void ApplyRoleButtons()
	{
		if (_role == BarRole.Dock)
		{
			SearchBtn.Visibility = Visibility.Collapsed;
		}
		else if (_role == BarRole.Menu)
		{
			TaskViewBtn.Visibility = Visibility.Collapsed;
			AddressBox.Visibility = Visibility.Collapsed;
		}
	}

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
		string? exe = WindowList.GetExePath(window);
		string file = string.IsNullOrEmpty(exe) ? "" : Path.GetFileNameWithoutExtension(exe);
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

	// ----- the icons grow under the mouse

	private static readonly DependencyProperty SwellProperty = DependencyProperty.Register("Swell", typeof(double), typeof(TaskbarWindow), new PropertyMetadata(0.0, (d, _) => ((TaskbarWindow)d).Magnify()));

	private readonly List<(FrameworkElement Slot, FrameworkElement Icon)> _swelling = new List<(FrameworkElement, FrameworkElement)>();

	private double _swellAt;

	private bool _swellOn;

	private bool Magnifies => Look.Premium && HasIslands && _role != BarRole.Menu && SettingsStore.Current.TaskbarMagnify;

	// How far out of its place the icon right under the mouse grows, and how far to the sides that is felt (DIP).
	private double SwellMost => _role == BarRole.Dock ? 0.55 : 0.28;

	private const double SwellReach = 112.0;

	internal static double SwellFor(double distance, double most) => Math.Abs(distance) >= SwellReach ? 1.0 : 1.0 + most * 0.5 * (1.0 + Math.Cos(Math.PI * distance / SwellReach));

	private void SetUpMagnify()
	{
		RootLayout.MouseMove += (_, e) => MagnifyAt(e.GetPosition(RootLayout).X, PinnedHost.IsMouseOver || TaskHost.IsMouseOver);
		RootLayout.MouseLeave += (_, _) => MagnifyAt(_swellAt, false);
	}

	private void MagnifyAt(double x, bool over)
	{
		bool on = over && !_pinDragging && Magnifies && Motion.AllowPress;
		if (!on && !_swellOn)
		{
			return;
		}
		_swellAt = on ? x : _swellAt;
		if (on != _swellOn)
		{
			_swellOn = on;
			if (on)
			{
				FindSwelling();
			}
			BeginAnimation(SwellProperty, new DoubleAnimation(on ? 1.0 : 0.0, TimeSpan.FromMilliseconds(on ? 110.0 : 170.0)) { EasingFunction = Motion.Decelerate });
		}
		else
		{
			Magnify();
		}
	}

	private void FindSwelling()
	{
		foreach ((_, FrameworkElement icon) in _swelling)
		{
			icon.RenderTransform = Transform.Identity;
		}
		_swelling.Clear();
		foreach (ItemsControl host in new ItemsControl[] { PinnedHost, TaskHost })
		{
			for (int i = 0; i < host.Items.Count; i++)
			{
				if (host.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement slot && FindIcon(slot) is FrameworkElement icon)
				{
					icon.RenderTransformOrigin = new Point(0.5, 1.0);
					icon.RenderTransform = new ScaleTransform(1.0, 1.0);
					_swelling.Add((slot, icon));
				}
			}
		}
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

	private void Magnify()
	{
		double amount = (double)GetValue(SwellProperty);
		if (amount <= 0.0 && !_swellOn)
		{
			foreach ((_, FrameworkElement icon) in _swelling)
			{
				icon.RenderTransform = Transform.Identity;
			}
			_swelling.Clear();
			return;
		}
		foreach ((FrameworkElement slot, FrameworkElement icon) in _swelling)
		{
			// (a button that went away while the mouse was over the bar has no place any more)
			if (!slot.IsVisible || icon.RenderTransform is not ScaleTransform scale || !RootLayout.IsAncestorOf(slot))
			{
				continue;
			}
			double middle = slot.TranslatePoint(new Point(slot.ActualWidth * 0.5, 0.0), RootLayout).X;
			scale.ScaleX = scale.ScaleY = 1.0 + (SwellFor(_swellAt - middle, SwellMost) - 1.0) * amount;
		}
	}
}
