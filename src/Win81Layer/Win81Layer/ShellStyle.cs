#nullable enable

using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;

namespace Win81Layer;

internal enum StyleKind { Mac, Windows11, Windows81, Windows7 }

// Which of the four manners the launcher's own windows follow: its settings, its dialogs, its files. Taken from what is really
// on the screen (two bars or one, rounded or flat, which Start) and not from the name of the chosen style, so that a setup of
// one's own still gets windows that go with it.
internal static class ShellStyle
{
	// Diagnostics: this manner, whatever the settings say.
	internal static StyleKind? ForTest;

	internal static StyleKind Now
	{
		get
		{
			if (ForTest is StyleKind asked)
			{
				return asked;
			}
			try
			{
				return Of(SettingsStore.Peek());
			}
			catch
			{
				return StyleKind.Windows11;
			}
		}
	}

	internal static StyleKind Of(AppSettings s)
	{
		if (ShellProfileManager.StandsBack(s))
		{
			return StyleKind.Windows11;
		}
		if (!Look.Premium)
		{
			return s.Win7StartMenuEnabled ? StyleKind.Windows7 : StyleKind.Windows81;
		}
		return TaskbarWindow.WantsMenuBar(s) ? StyleKind.Mac : StyleKind.Windows11;
	}

	internal static bool Mac => Now == StyleKind.Mac;

	// The panels at the screen's edges (charms, the switcher at the left) are Windows 8.1's own.
	internal static bool Edges => Now == StyleKind.Windows81;

	internal static CornerRadius Card => Now switch { StyleKind.Mac => new CornerRadius(10.0), StyleKind.Windows11 => new CornerRadius(5.0), _ => default };

	// The small switch of a settings row: its template, and how far its knob goes.
	internal static string SwitchStyle => Now switch { StyleKind.Mac => "Metro81.ToggleSwitch.Mac", StyleKind.Windows7 => "Metro81.CheckBox.Aero", _ => "Metro81.ToggleSwitch.Compact" };

	internal static double SwitchTravel => Mac ? 16.0 : Look.SmallKnobTravel;

	// Our own words go with the style too: on a Mac the bar with the programs is the dock. (Windows' own settings keep their names.)
	internal static string Words(string text)
	{
		if (!Mac || string.IsNullOrEmpty(text) || !text.Contains("askbar", StringComparison.Ordinal))
		{
			return text;
		}
		return text.Replace("Windows taskbar", "Windows task\u200Bbar", StringComparison.Ordinal)
			.Replace("taskbar", "dock", StringComparison.Ordinal).Replace("Taskbar", "Dock", StringComparison.Ordinal)
			.Replace("task\u200Bbar", "taskbar", StringComparison.Ordinal);
	}

	// ----- which settings belong to which style

	// Diagnostics of the pages themselves look at every row.
	internal static bool Everything;

	// Some rows only say something in one style: tile sizes without a Start screen of tiles, a lock for a dock that cannot be
	// moved. They are left out there, unless they are on, and the page says so at its foot.
	internal static bool Fits(string? id, AppSettings s)
	{
		if (Everything || string.IsNullOrEmpty(id))
		{
			return true;
		}
		StyleKind k = Now;
		bool tiles = !s.Win7StartMenuEnabled || k == StyleKind.Windows81;
		bool dock = k == StyleKind.Mac;
		bool flat = k is StyleKind.Windows81 or StyleKind.Windows7;
		switch (id)
		{
		case "start.boot":
			return tiles || s.BootToStart;
		case "start.tiles":
		case "start.packed":
		case "start.background":
		case "start.bgcolor":
		case "start.matchtheme":
		case "appearance.restdim":
			return tiles;
		case "appearance.wallpaper81":
			return k == StyleKind.Windows81 || s.Win81Wallpaper;
		case "appearance.shellicons":
			return k == StyleKind.Windows81 || (s.ReplaceSystemIcons && IconSets.Active(s) == null);
		case "appearance.appicons":
			return k == StyleKind.Windows81 || (s.Replace81AppIcons && IconSets.Active(s) == null);
		case "appearance.frameaccent":
			return flat || s.FrameAccentSeparate;
		case "taskbar.joined":
		case "taskbar.makeroom":
		case "taskbar.menubarstays":
		case "frames.buttons":
		case "frames.buttonsize":
		case "files.signs":
			return dock;
		case "appearance.design":
			return dock && Look.Premium;
		case "taskbar.combine":
			return !dock || s.TaskbarCombine != "Always";
		case "taskbar.lock":
		case "taskbar.acpos":
			return !dock;
		case "taskbar.symbols":
			return flat || dock || TraySymbols.Style(s.TraySymbols) != TraySymbols.LineId;
		case "taskbar.hotcorners":
			return k == StyleKind.Windows81 || (s.HotCornersEnabled && s.SwitcherEdgeReveal);
		case "taskbar.edgecharms":
			return k == StyleKind.Windows81 || s.EdgeCharms;
		case "taskbar.switcheredge":
		case "taskbar.switchermode":
			return k == StyleKind.Windows81 || s.SwitcherEdgeReveal;
		case "taskbar.screenshot":
		case "frames.caption":
			return k == StyleKind.Windows81;
		case "launcher.fullscreen":
			return k == StyleKind.Windows81 || s.PcSettingsFullScreen;
		default:
			return true;
		}
	}
}

// The buttons that close, minimize and enlarge one of our windows, drawn as the style draws them: the three lights of a Mac, at
// the right or at the left as the user likes, signs at the right in Windows 11, the flat ones with the red cross of Windows 8.1, the glass ones of Windows 7.
internal sealed class WindowButtons : StackPanel
{
	// A light, and the place where a click counts as one on it: from light to light, and most of the bar's height.
	internal static (double Light, double Wide, double High) Size(string? s) => s switch { "Small" => (12.0, 20.0, 28.0), "Large" => (18.0, 30.0, 36.0), _ => (14.0, 24.0, 32.0) };

	private static (double Light, double Wide, double High) Chosen => Size(SettingsStore.FastSnapshot.MacButtonSize);

	internal static double LightSize => Chosen.Light;

	internal static double MacRoom => 20.0 + 2.5 * Chosen.Wide;   // what the lights take at their side

	private (double Light, double Wide, double High) _size;

	private readonly Window _w;

	private readonly Key _close, _min, _max;

	private StyleKind _kind = (StyleKind)(-1);

	internal bool Dark { get; private set; } = true;

	internal Brush Ink { get; private set; } = Brushes.White;

	internal StyleKind Kind => _kind;

	private bool _left;

	internal bool AtLeft => _kind == StyleKind.Mac && _left;

	// The lights stand at this distance from the top and from their own edge of the window: counted for the small ones, the others
	// keep the same middle.
	internal void Stand(double edge, double top)
	{
		(edge, top) = (edge + 10.0 - _size.Wide / 2.0, top + 10.0 - _size.High / 2.0);
		Margin = _left ? new Thickness(edge, top, 0.0, 0.0) : new Thickness(0.0, top, edge, 0.0);
	}

	// The other side or another size was chosen: the open windows follow at once.
	internal static void SideChanged()
	{
		FilesWindow.Restyle();
		ActivityWindow.Restyle();
		SmallApp.Restyle();
		OtherFrames.Follow();
		PcSettingsWindow.Redress();
		Win81Window.RefreshAllAccents();
	}

	internal WindowButtons(Window w, bool canMinimize = true, bool canEnlarge = true, Action? close = null)
	{
		_w = w;
		Orientation = Orientation.Horizontal;
		_close = new Key(this, 'x', "Close", close ?? w.Close);
		_min = new Key(this, '-', "Minimize", delegate { w.WindowState = WindowState.Minimized; }) { Visibility = canMinimize ? Visibility.Visible : Visibility.Collapsed };
		_max = new Key(this, '+', "Maximize", delegate { w.WindowState = w.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; }) { Visibility = canEnlarge ? Visibility.Visible : Visibility.Collapsed };
		// (a window that changes its colours makes new ones: the old ones let go of it, or each change would leave a whole frame behind)
		if (Last.TryGetValue(w, out WindowButtons? old))
		{
			old.Leave();
		}
		Last.AddOrUpdate(w, this);
		w.StateChanged += OnState;
		w.Activated += OnFront;
		w.Deactivated += OnFront;
		MouseEnter += delegate { Again(); };
		MouseLeave += delegate { Again(); };
		Background = Brushes.Transparent;
	}

	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, WindowButtons> Last = new System.Runtime.CompilerServices.ConditionalWeakTable<Window, WindowButtons>();

	private void OnState(object? sender, EventArgs e) => Follow();

	private void OnFront(object? sender, EventArgs e) => Again();

	private void Leave()
	{
		_w.StateChanged -= OnState;
		_w.Activated -= OnFront;
		_w.Deactivated -= OnFront;
	}

	// The manner, dark or light, and the ink of the bar they stand on.
	internal void Dress(StyleKind kind, bool dark, Brush ink)
	{
		(Dark, Ink) = (dark, ink);
		bool left = SettingsStore.FastSnapshot.MacButtons == "Left";
		if (_kind != kind || _left != left || _size != Chosen)
		{
			(_kind, _left, _size) = (kind, left, Chosen);
			Children.Clear();
			foreach (Key k in AtLeft ? new[] { _close, _min, _max } : new[] { _min, _max, _close })
			{
				(k.Width, k.Height) = kind switch
				{
					StyleKind.Mac => (_size.Wide, _size.High),
					StyleKind.Windows11 => (46.0, 32.0),
					StyleKind.Windows81 => (k == _close ? 45.0 : 28.0, 21.0),
					_ => (k == _close ? 48.0 : k == _min ? 29.0 : 27.0, 19.0)
				};
				Children.Add(k);
			}
			HorizontalAlignment = AtLeft ? HorizontalAlignment.Left : HorizontalAlignment.Right;
			VerticalAlignment = VerticalAlignment.Top;
			Margin = kind switch
			{
				StyleKind.Windows81 => new Thickness(0.0, 0.0, 6.0, 0.0),
				StyleKind.Windows7 => new Thickness(0.0, 0.0, 7.0, 0.0),
				_ => default
			};
			if (kind == StyleKind.Mac)
			{
				Stand(10.0, 10.0);
			}
		}
		Follow();
	}

	private void Follow()
	{
		_max.Named(_w.WindowState == WindowState.Maximized ? "Restore" : "Maximize");
		Again();
	}

	private void Again()
	{
		_close.InvalidateVisual();
		_min.InvalidateVisual();
		_max.InvalidateVisual();
	}

	private bool Big => _w.WindowState == WindowState.Maximized;

	private sealed class Key : Button
	{
		private readonly WindowButtons _all;

		private readonly char _what;

		internal Key(WindowButtons all, char what, string name, Action click)
		{
			(_all, _what) = (all, what);
			OverridesDefaultStyle = true;
			Style = null;
			Focusable = false;
			MinWidth = MinHeight = 0.0;
			SnapsToDevicePixels = true;
			WindowChrome.SetIsHitTestVisibleInChrome(this, true);
			Named(name);
			Click += delegate { click(); };
		}

		internal void Named(string name)
		{
			AutomationProperties.SetName(this, name);
			ToolTip = name;
			ToolTipService.SetInitialShowDelay(this, 700);
		}

		protected override void OnMouseEnter(MouseEventArgs e)
		{
			base.OnMouseEnter(e);
			InvalidateVisual();
		}

		protected override void OnMouseLeave(MouseEventArgs e)
		{
			base.OnMouseLeave(e);
			InvalidateVisual();
		}

		protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
		{
			base.OnIsPressedChanged(e);
			InvalidateVisual();
		}

		protected override void OnRender(DrawingContext dc)
		{
			double w = ActualWidth, h = ActualHeight;
			dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
			switch (_all._kind)
			{
			case StyleKind.Mac:
				Lights(dc, w, h);
				break;
			case StyleKind.Windows11:
				if (IsMouseOver)
				{
					Color c = _what == 'x' ? (IsPressed ? Color.FromRgb(0xC8, 0x3C, 0x31) : Color.FromRgb(0xC4, 0x2B, 0x1C)) : Color.FromArgb(IsPressed ? (byte)0x12 : (byte)0x1E, _all.Dark ? (byte)255 : (byte)0, _all.Dark ? (byte)255 : (byte)0, _all.Dark ? (byte)255 : (byte)0);
					dc.DrawRectangle(Solid(c), null, new Rect(0.0, 0.0, w, h));
				}
				Sign(dc, w / 2.0, h / 2.0, 10.0, _what == 'x' && IsMouseOver ? Brushes.White : _all.Ink, 1.0);
				break;
			case StyleKind.Windows81:
				Flat(dc, w, h);
				break;
			default:
				Glass(dc, w, h);
				break;
			}
		}

		// Three lights; grey while another window is in front (a share of white or black and no fixed grey: behind it may be glass over any
		// picture), their signs only while the pointer is near them.
		private void Lights(DrawingContext dc, double w, double h)
		{
			bool near = _all.IsMouseOver, front = _all._w.IsActive;
			Color c = !front && !near ? (_all.Dark ? Color.FromArgb(0x48, 255, 255, 255) : Color.FromArgb(0x2C, 0, 0, 0))
				: _what switch { 'x' => Color.FromRgb(0xFF, 0x5F, 0x57), '-' => Color.FromRgb(0xFE, 0xBC, 0x2E), _ => Color.FromRgb(0x28, 0xC8, 0x40) };
			if (IsPressed)
			{
				c = Color.FromArgb(c.A, (byte)(c.R * 0.78), (byte)(c.G * 0.78), (byte)(c.B * 0.78));
			}
			Point m = new Point(w / 2.0, h / 2.0);
			double r = _all._size.Light / 2.0 + (IsMouseOver ? 0.75 : 0.0), k = _all._size.Light / 12.0;   // (the one that a click would press is a little larger)
			dc.DrawEllipse(Solid(c), new Pen(Solid(Color.FromArgb(0x2E, 0, 0, 0)), 0.5), m, r, r);
			if (!near)
			{
				return;
			}
			Brush ink = Solid(Color.FromArgb(0x99, 0, 0, 0));
			Pen p = new Pen(ink, 1.2 * k) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
			if (_what == 'x')
			{
				double q = 2.4 * k;
				dc.DrawLine(p, new Point(m.X - q, m.Y - q), new Point(m.X + q, m.Y + q));
				dc.DrawLine(p, new Point(m.X + q, m.Y - q), new Point(m.X - q, m.Y + q));
			}
			else if (_what == '-')
			{
				dc.DrawLine(p, new Point(m.X - 3.2 * k, m.Y), new Point(m.X + 3.2 * k, m.Y));
			}
			else
			{
				// two small corners, away from each other or, when the window is large, towards each other
				double a = (_all.Big ? 0.5 : 3.0) * k, b = (_all.Big ? 3.6 : -1.4) * k;
				StreamGeometry g = new StreamGeometry();
				using (StreamGeometryContext c2 = g.Open())
				{
					c2.BeginFigure(new Point(m.X - a, m.Y - a), true, true);
					c2.LineTo(new Point(m.X - a, m.Y + (_all.Big ? -b : -b)), true, false);
					c2.LineTo(new Point(m.X + (_all.Big ? -b : -b), m.Y - a), true, false);
					c2.BeginFigure(new Point(m.X + a, m.Y + a), true, true);
					c2.LineTo(new Point(m.X + a, m.Y + b), true, false);
					c2.LineTo(new Point(m.X + b, m.Y + a), true, false);
				}
				g.Freeze();
				dc.DrawGeometry(ink, null, g);
			}
		}

		// Windows 8.1: flat, the cross always red.
		private void Flat(DrawingContext dc, double w, double h)
		{
			bool close = _what == 'x', front = _all._w.IsActive;
			Color? c = close ? (IsPressed ? Color.FromRgb(0x99, 0x3D, 0x3D) : IsMouseOver ? Color.FromRgb(0xE0, 0x43, 0x43) : front ? Color.FromRgb(0xC7, 0x50, 0x50) : Color.FromRgb(0xBC, 0xBC, 0xBC))
				: IsPressed ? Color.FromRgb(0x3D, 0x60, 0x99) : IsMouseOver ? Color.FromRgb(0x36, 0x65, 0xB3) : null;
			if (c is Color fill)
			{
				dc.DrawRectangle(Solid(fill), null, new Rect(0.0, 0.0, w, h - 1.0));
			}
			Sign(dc, w / 2.0, (h - 1.0) / 2.0, close ? 8.0 : 9.0, close || IsMouseOver ? Brushes.White : _all.Ink, close ? 1.5 : 1.0);
		}

		// Windows 7: one strip of glass with round feet, the cross on red.
		private void Glass(DrawingContext dc, double w, double h)
		{
			bool close = _what == 'x', front = _all._w.IsActive;
			(Color a, Color b, Color c, Color d) = close
				? IsMouseOver ? (Hex(0xF9B8A6), Hex(0xE8775F), Hex(0xD1311A), Hex(0xF07A45)) : (Hex(0xE8B0A4), Hex(0xD27968), Hex(0xBE4634), Hex(0xCC6A56))
				: IsMouseOver ? (Hex(0xC9E6FA), Hex(0x8CC7EE), Hex(0x3E9AD6), Hex(0x86DDF5)) : (Hex(0xDCE6F0), Hex(0xBACBDD), Hex(0x9AB0C8), Hex(0xBCCDDF));
			if (IsPressed)
			{
				(a, b, c, d) = (Down(a), Down(b), Down(c), Down(d));
			}
			LinearGradientBrush fill = new LinearGradientBrush { StartPoint = new Point(0.0, 0.0), EndPoint = new Point(0.0, 1.0), Opacity = front || IsMouseOver ? 1.0 : 0.55 };
			fill.GradientStops.Add(new GradientStop(a, 0.0));
			fill.GradientStops.Add(new GradientStop(b, 0.46));
			fill.GradientStops.Add(new GradientStop(c, 0.5));
			fill.GradientStops.Add(new GradientStop(d, 1.0));
			fill.Freeze();
			bool first = _what == '-' || (_what == '+' && _all._min.Visibility != Visibility.Visible) || (close && _all._min.Visibility != Visibility.Visible && _all._max.Visibility != Visibility.Visible);
			Geometry g = Feet(new Rect(0.5, -1.0, w - (close ? 1.0 : 0.0), h + 0.5), first ? 4.0 : 0.0, close ? 4.0 : 0.0);
			dc.PushClip(Whole(w, h));
			dc.DrawGeometry(fill, new Pen(Solid(Color.FromArgb(0xB0, 0x2A, 0x3A, 0x4C)), 1.0), g);
			dc.DrawLine(new Pen(Solid(Color.FromArgb(0x90, 255, 255, 255)), 1.0), new Point(1.5, 0.5), new Point(w - 1.5, 0.5));
			dc.Pop();
			Brush edge = Solid(Color.FromArgb(0x90, 0x2B, 0x36, 0x44));
			Sign(dc, w / 2.0, h / 2.0, close ? 8.0 : 9.0, edge, 3.0);
			Sign(dc, w / 2.0, h / 2.0, close ? 8.0 : 9.0, Brushes.White, 1.8);

			static Color Down(Color x) => Color.FromRgb((byte)(x.R * 0.72), (byte)(x.G * 0.72), (byte)(x.B * 0.74));
		}

		private static Geometry Whole(double w, double h)
		{
			RectangleGeometry r = new RectangleGeometry(new Rect(0.0, 0.0, w + 1.0, h));
			r.Freeze();
			return r;
		}

		private static Geometry Feet(Rect r, double left, double right)
		{
			StreamGeometry g = new StreamGeometry();
			using (StreamGeometryContext c = g.Open())
			{
				c.BeginFigure(r.TopLeft, true, true);
				c.LineTo(r.TopRight, true, false);
				c.LineTo(new Point(r.Right, r.Bottom - right), true, false);
				c.ArcTo(new Point(r.Right - right, r.Bottom), new Size(right, right), 0.0, false, SweepDirection.Clockwise, true, false);
				c.LineTo(new Point(r.Left + left, r.Bottom), true, false);
				c.ArcTo(new Point(r.Left, r.Bottom - left), new Size(left, left), 0.0, false, SweepDirection.Clockwise, true, false);
			}
			g.Freeze();
			return g;
		}

		// The cross, the line, the square or the two squares, on whole pixels.
		private void Sign(DrawingContext dc, double x, double y, double size, Brush ink, double thick)
		{
			double r = size / 2.0, l = Math.Round(x - r), t = Math.Round(y - r);
			Pen p = new Pen(ink, thick);
			if (_what == 'x')
			{
				dc.DrawLine(p, new Point(l, t), new Point(l + size, t + size));
				dc.DrawLine(p, new Point(l + size, t), new Point(l, t + size));
				return;
			}
			double half = 0.5;
			if (_what == '-')
			{
				double at = Math.Round(y) + (_all._kind == StyleKind.Windows11 ? 0.0 : 3.0) + half;
				dc.DrawLine(p, new Point(l, at), new Point(l + size, at));
				return;
			}
			if (_all.Big)
			{
				double s = size - 2.0;
				StreamGeometry g = new StreamGeometry();
				using (StreamGeometryContext c = g.Open())
				{
					c.BeginFigure(new Point(l + 2.0 + half, t + 2.0 + half), false, false);
					c.LineTo(new Point(l + 2.0 + half, t + half), true, false);
					c.LineTo(new Point(l + size + half, t + half), true, false);
					c.LineTo(new Point(l + size + half, t + s + half), true, false);
					c.LineTo(new Point(l + size - 2.0 + half, t + s + half), true, false);
				}
				g.Freeze();
				dc.DrawGeometry(null, p, g);
				dc.DrawRectangle(null, p, new Rect(l + half, t + 2.0 + half, s, s));
				return;
			}
			dc.DrawRectangle(null, p, new Rect(l + half, t + half, size - 1.0, size - 1.0));
			if (_all._kind == StyleKind.Windows81)
			{
				dc.DrawRectangle(ink, null, new Rect(l, t, size, 2.0));   // (its title bar)
			}
		}

		private static Color Hex(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

		private static SolidColorBrush Solid(Color c)
		{
			SolidColorBrush b = new SolidColorBrush(c);
			b.Freeze();
			return b;
		}
	}
}
