#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Rectangle = System.Drawing.Rectangle;

namespace Win81Layer;

// The windows of SnapLayouts. None of them is layered: the window manager rounds and shades them, and nothing large is
// copied for a drag.
internal abstract class SnapSurface : Window
{
	protected double Scale = 1.0;

	protected Rectangle At;

	protected SnapSurface(string name, bool activates)
	{
		Title = name;
		WindowStyle = WindowStyle.None;
		ResizeMode = ResizeMode.NoResize;
		ShowInTaskbar = false;
		Topmost = true;
		ShowActivated = false;
		Focusable = activates;
		UseLayoutRounding = true;
		SnapsToDevicePixels = true;
		WindowStartupLocation = WindowStartupLocation.Manual;
		FontFamily = new FontFamily("Segoe UI");
		FontSize = 13.0;
		Background = Body();
		Foreground = Ink;
		SourceInitialized += delegate
		{
			nint h = new WindowInteropHelper(this).Handle;
			SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80 | (activates ? 0 : 0x08000000));   // TOOLWINDOW, NOACTIVATE
			Look.RoundWindow(h);
		};
	}

	internal static readonly Brush Ink = Frozen(Color.FromRgb(0xF6, 0xF1, 0xEB)), Ink2 = Frozen(Color.FromArgb(0xB4, 0xF6, 0xF1, 0xEB));

	private static Brush Frozen(Color c)
	{
		SolidColorBrush b = new SolidColorBrush(c);
		b.Freeze();
		return b;
	}

	private static Brush Body()
	{
		Color c = TaskbarTheme.ChromeColor();
		// light bars get a dark body too: the pictures of the places are light
		if (c.R * 0.3 + c.G * 0.59 + c.B * 0.11 > 110.0)
		{
			c = Color.FromRgb(0x24, 0x20, 0x1D);
		}
		return Frozen(Color.FromRgb(c.R, c.G, c.B));
	}

	protected void ShowAt(Rectangle px, double scale)
	{
		At = px;
		Scale = scale;
		Background = Look.Premium && Body() is SolidColorBrush own ? WindowGlass.Float(this, own.Color, Ink2) : Body();
		Width = px.Width / scale;
		Height = px.Height / scale;
		nint h = new WindowInteropHelper(this).EnsureHandle();
		SetWindowPos(h, -1, px.Left, px.Top, px.Width, px.Height, 0x10u);
		if (!IsVisible)
		{
			Show();
		}
		SetWindowPos(h, -1, px.Left, px.Top, px.Width, px.Height, 0x10u);
	}

	internal static BitmapSource Picture(FrameworkElement content, Brush body, double w, double h)
	{
		content.Measure(new Size(w, h));
		content.Arrange(new Rect(0.0, 0.0, w, h));
		content.UpdateLayout();
		DrawingVisual back = new DrawingVisual();
		using (DrawingContext dc = back.RenderOpen())
		{
			dc.DrawRoundedRectangle(body, null, new Rect(0.0, 0.0, w, h), 8.0, 8.0);
		}
		RenderTargetBitmap bmp = new RenderTargetBitmap((int)Math.Ceiling(w), (int)Math.Ceiling(h), 96.0, 96.0, PixelFormats.Pbgra32);
		bmp.Render(back);
		bmp.Render(content);
		bmp.Freeze();
		return bmp;
	}

	[DllImport("user32.dll")] private static extern int GetWindowLong(nint h, int i);

	[DllImport("user32.dll")] private static extern int SetWindowLong(nint h, int i, int v);

	[DllImport("user32.dll")] protected static extern bool SetWindowPos(nint h, nint after, int x, int y, int cx, int cy, uint flags);
}

// The bar of arrangements under the top edge. During a drag it only shows (the mouse belongs to the window being
// dragged, SnapLayouts tells it what is lit); asked for with Win+Z it takes the keyboard and the mouse itself.
internal sealed class SnapBar : SnapSurface
{
	private const double Pad = 14.0;

	internal SnapStrip Strip { get; private set; } = new SnapStrip(Array.Empty<SnapPlaces.Place[]>());

	internal bool IsUp => IsVisible;

	internal bool IsAsking { get; private set; }

	private Action? _gaveUp;

	internal SnapBar() : base("Snap layouts", activates: true)
	{
		AutomationProperties.SetName(this, "Choose a place for the window");
		Deactivated += delegate
		{
			if (IsAsking)
			{
				Leave();
			}
		};
	}

	internal static double WidthFor(int layouts) => SnapStrip.WidthOf(layouts, 1.0) + 2.0 * Pad;

	internal const double HeightDip = SnapStrip.CellH + 2.0 * Pad;

	private void Fill(Rectangle area, double scale)
	{
		Strip = new SnapStrip(SnapPlaces.For(area, scale));
		TranslateTransform down = new TranslateTransform();
		Strip.RenderTransform = down;
		Content = new Border { Padding = new Thickness(Pad), Child = Strip };
		if (!Comes(Strip, new System.Windows.Point(0.5, 0.0)) && Motion.Enabled)
		{
			down.BeginAnimation(TranslateTransform.YProperty, Motion.Anim(-10.0, 0.0, Motion.Move(10.0)));
			Strip.BeginAnimation(OpacityProperty, Motion.Anim(0.0, 1.0, Motion.Move(10.0)));
		}
		int w = (int)Math.Ceiling(WidthFor(Strip.Layouts.Count) * scale), h = (int)Math.Ceiling(HeightDip * scale);
		ShowAt(new Rectangle(area.Left + (area.Width - w) / 2, area.Top + (int)Math.Round(12.0 * scale), w, h), scale);
	}

	// The new design of the macOS style: what is in it grows a little from the edge of the screen it stands at. False: another style.
	internal static bool Comes(FrameworkElement what, System.Windows.Point edge)
	{
		if (!MacTokens.NewNow || !Motion.Enabled)
		{
			return false;
		}
		ScaleTransform size = new ScaleTransform();
		what.RenderTransformOrigin = edge;
		what.RenderTransform = size;
		Springs.Size(size, 1.0, MacSprings.Of27.Panel, from: 0.96);
		Springs.Fade(what, 1.0, from: 0.0);
		return true;
	}

	internal void ShowOver(Rectangle area, double scale)
	{
		IsAsking = false;
		Fill(area, scale);
	}

	// Beside the left (-1) or right (1) edge, with the halves at the height of the pointer: going on to the edge or
	// letting go at once both mean a half.
	internal void ShowBeside(Rectangle area, double scale, int side, int y)
	{
		IsAsking = false;
		List<SnapPlaces.Place[]> list = SnapPlaces.For(area, scale);
		bool upwards = y > area.Top + area.Height / 2;
		if (upwards)
		{
			list.Reverse();
		}
		Strip = new SnapStrip(list, 1.0, tall: true);
		TranslateTransform from = new TranslateTransform();
		Strip.RenderTransform = from;
		Content = new Border { Padding = new Thickness(Pad), Child = Strip };
		if (!Comes(Strip, new System.Windows.Point(side < 0 ? 0.0 : 1.0, 0.5)) && Motion.Enabled)
		{
			from.BeginAnimation(TranslateTransform.XProperty, Motion.Anim(side * 10.0, 0.0, Motion.Move(10.0)));
			Strip.BeginAnimation(OpacityProperty, Motion.Anim(0.0, 1.0, Motion.Move(10.0)));
		}
		int w = (int)Math.Ceiling(SideWidthDip * scale), h = (int)Math.Ceiling((SnapStrip.HeightOf(list.Count, 1.0) + 2.0 * Pad) * scale), in_ = (int)Math.Round(SideInset * scale);
		int first = (int)Math.Round((Pad + SnapStrip.CellH / 2.0) * scale), room = (int)Math.Round(12.0 * scale);
		int top = Math.Clamp(upwards ? y - (h - first) : y - first, area.Top + room, Math.Max(area.Top + room, area.Bottom - room - h));
		ShowAt(new Rectangle(side < 0 ? area.Left + in_ : area.Right - in_ - w, top, w, h), scale);
	}

	internal const double SideInset = 20.0, SideWidthDip = SnapStrip.CellW + 2.0 * Pad;

	internal Rectangle Place => base.At;

	internal nint Handle => new WindowInteropHelper(this).Handle;

	internal void AskOver(Rectangle area, double scale, Action<int, int> chosen, Action gaveUp)
	{
		Fill(area, scale);
		Strip.Chosen = chosen;
		Strip.Step(1);
		_gaveUp = gaveUp;
		IsAsking = true;
		WindowUtil.ForceForeground(this);
		Focus();
	}

	internal (int Layout, int Place) At(System.Drawing.Point px)
	{
		if (!base.At.Contains(px))
		{
			return (-1, -1);
		}
		return Strip.HitAt(new Point((px.X - base.At.Left) / Scale - Pad, (px.Y - base.At.Top) / Scale - Pad), holds: true);
	}

	internal System.Drawing.Point PixelOf(int layout, int place)
	{
		Point p = Strip.CentreOf(layout, place);
		return new System.Drawing.Point(base.At.Left + (int)((p.X + Pad) * Scale), base.At.Top + (int)((p.Y + Pad) * Scale));
	}

	internal void Leave()
	{
		IsAsking = false;
		_gaveUp = null;
		if (IsVisible)
		{
			Hide();
		}
	}

	protected override void OnPreviewKeyDown(KeyEventArgs e)
	{
		if (!IsAsking)
		{
			return;
		}
		e.Handled = true;
		switch (e.Key)
		{
		case Key.Left:
		case Key.Up:
			Strip.Step(-1);
			break;
		case Key.Right:
		case Key.Down:
		case Key.Tab:
			Strip.Step(1);
			break;
		case Key.Enter:
		case Key.Space:
			Strip.Chosen?.Invoke(Strip.Hot.Layout, Strip.Hot.Place);
			break;
		case Key.Escape:
			Action? back = _gaveUp;
			Leave();
			back?.Invoke();
			break;
		default:
			e.Handled = false;
			break;
		}
	}
}

// The place the window will take: a plain see-through sheet under the dragged window that glides from place to place.
internal sealed class SnapGhost
{
	private nint _hwnd;

	private bool _up;

	private double _l, _t, _r, _b;

	private const string Class = "Win81Layer.SnapGhost";

	internal bool IsUp => _up;

	internal nint Handle => _hwnd;

	internal Rectangle Now => Rectangle.FromLTRB((int)Math.Round(_l), (int)Math.Round(_t), (int)Math.Round(_r), (int)Math.Round(_b));

	// Called on every step of the drag: each one covers a third of the way that is left. It goes right behind "under": the
	// dragged window, or the bar when Windows moves only an outline and the window itself still covers the screen.
	internal void ShowAt(Rectangle place, nint under)
	{
		if (_hwnd == IntPtr.Zero && !Create())
		{
			return;
		}
		if (!_up)
		{
			_l = place.Left + place.Width * 0.04;
			_r = place.Right - place.Width * 0.04;
			_t = place.Top + place.Height * 0.04;
			_b = place.Bottom - place.Height * 0.04;
		}
		double part = Motion.Enabled ? 0.34 : 1.0;
		double Step(double from, double to) => Math.Abs(to - from) < 1.0 ? to : from + (to - from) * part;
		Rectangle was = _up ? Now : Rectangle.Empty;
		_l = Step(_l, place.Left);
		_t = Step(_t, place.Top);
		_r = Step(_r, place.Right);
		_b = Step(_b, place.Bottom);
		if (Now != was)
		{
			SetWindowPos(_hwnd, under, Now.Left, Now.Top, Now.Width, Now.Height, 0x50u);   // NOACTIVATE | SHOWWINDOW
		}
		_up = true;
	}

	internal void Leave()
	{
		if (_up)
		{
			_up = false;
			ShowWindow(_hwnd, 0);
		}
	}

	internal void Close()
	{
		if (_hwnd != IntPtr.Zero)
		{
			DestroyWindow(_hwnd);
			_hwnd = IntPtr.Zero;
			_up = false;
		}
	}

	private bool Create()
	{
		Color c = ColorMath.Lighten(StartAccent.Color(), 0.12);
		nint module = GetModuleHandle(null);
		WNDCLASS wc = new WNDCLASS { Proc = GetProcAddress(GetModuleHandle("user32.dll"), "DefWindowProcW"), Instance = module, Back = CreateSolidBrush((uint)(c.R | c.G << 8 | c.B << 16)), Name = Class };
		RegisterClass(ref wc);   // fails when it is there already, which is fine
		_hwnd = CreateWindowEx(0x080800A0u, Class, "", 0x80000000u, 0, 0, 10, 10, IntPtr.Zero, IntPtr.Zero, module, IntPtr.Zero);   // LAYERED | NOACTIVATE | TOOLWINDOW | TRANSPARENT, POPUP
		if (_hwnd == IntPtr.Zero)
		{
			return false;
		}
		SetLayeredWindowAttributes(_hwnd, 0u, 88, 2u);
		Look.RoundWindow(_hwnd);
		return true;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct WNDCLASS
	{
		public uint Style;

		public nint Proc;

		public int ClsExtra, WndExtra;

		public nint Instance, Icon, Cursor, Back;

		public string? Menu;

		public string Name;
	}

	[DllImport("user32.dll", EntryPoint = "RegisterClassW", CharSet = CharSet.Unicode)] private static extern ushort RegisterClass(ref WNDCLASS c);

	[DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(uint ex, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);

	[DllImport("user32.dll")] private static extern bool DestroyWindow(nint h);

	[DllImport("user32.dll")] private static extern bool ShowWindow(nint h, int n);

	[DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int cx, int cy, uint flags);

	[DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, uint flags);

	[DllImport("gdi32.dll")] private static extern nint CreateSolidBrush(uint c);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);

	[DllImport("kernel32.dll", CharSet = CharSet.Ansi)] private static extern nint GetProcAddress(nint module, string name);
}

// The other windows, live, in the place that is still empty. One click puts a window there and moves on to the next
// place; the pictures at the foot change the arrangement. Esc or a click anywhere else ends it.
internal sealed class SnapPicker : SnapSurface
{
	private const double Edge = 16.0, HeadH = 40.0, FootH = 50.0, Space = 12.0, CardHead = 30.0;

	private readonly SnapLayouts _owner;

	private readonly Rectangle _area;

	private readonly nint _first;

	private readonly List<(nint Hwnd, string Title)> _windows;

	private SnapPlaces.Place[] _layout;

	// which window stands in which place of the arrangement
	private readonly nint[] _in = new nint[8];

	private int _place = -1;

	private nint _last;

	private readonly List<nint> _thumbs = new List<nint>();

	private readonly List<(Border Box, nint Hwnd)> _boxes = new List<(Border, nint)>();

	private readonly List<Button> _cards = new List<Button>();

	private bool _open, _left, _showing;

	private long _since;

	private int _retaken;

	private readonly DispatcherTimer _outside = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(50.0) };

	internal SnapPicker(SnapLayouts owner, Rectangle area, double scale, SnapPlaces.Place[] layout, int place, nint first, List<(nint Hwnd, string Title)> windows)
		: base("Snap windows", activates: true)
	{
		_owner = owner;
		_area = area;
		Scale = scale;
		_layout = layout;
		_first = _last = first;
		_windows = windows;
		_in[place] = first;
		AutomationProperties.SetName(this, "Choose a window for the empty part of the screen");
		Deactivated += delegate { OnDeactivated(); };
		_outside.Tick += delegate { LookOutside(); };
		Closed += delegate
		{
			_outside.Stop();
			DropThumbs();
		};
	}

	internal void Open()
	{
		_showing = true;
		try
		{
			if (!Next())
			{
				Leave(giveBack: false);
				return;
			}
			_open = true;
			ToFront();
		}
		finally
		{
			_showing = false;
		}
		_outside.Start();
		Logger.Log($"Snap layouts: {_windows.Count} windows offered, active={IsActive}");
	}

	private void ToFront()
	{
		_since = Environment.TickCount64;
		WindowUtil.ForceForeground(this);
		_cards.FirstOrDefault()?.Focus();
	}

	// The window that was just let go, or just placed, takes the focus once more by itself: that is not the user leaving.
	// Decided a moment later, and for a short time the focus is taken back.
	private void OnDeactivated()
	{
		if (_showing || _left)
		{
			return;
		}
		Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate
		{
			if (_left || IsActive)
			{
				return;
			}
			if (Environment.TickCount64 - _since < 800 && _retaken < 4 && !SnapLayouts.ButtonDown())
			{
				_retaken++;
				long since = _since;
				_showing = true;
				ToFront();
				_showing = false;
				_since = since;
				return;
			}
			Leave(giveBack: false);
		});
	}

	// A press anywhere else ends it, also when the focus never came here.
	private void LookOutside()
	{
		if (!_left && SnapLayouts.ButtonDown() && !At.Contains(SnapLayouts.Cursor()) && Environment.TickCount64 - _since > 250)
		{
			Leave(giveBack: false);
		}
	}

	internal void Leave(bool giveBack)
	{
		if (_left)
		{
			return;
		}
		_left = true;
		Close();
		if (giveBack)
		{
			WindowList.TryActivate(_last);
		}
	}

	private List<(nint Hwnd, string Title)> Left => _windows.Where(w => !_in.Contains(w.Hwnd)).ToList();

	// The first place nobody stands in.
	private bool Next()
	{
		_place = Enumerable.Range(0, _layout.Length).Where(i => _in[i] == IntPtr.Zero).DefaultIfEmpty(-1).First();
		List<(nint Hwnd, string Title)> left = Left;
		if (_place < 0 || left.Count == 0)
		{
			return false;
		}
		Rectangle r = SnapPlaces.On(_area, _layout[_place]);
		int inset = (int)Math.Round(10.0 * Scale);
		r.Inflate(-inset, -inset);
		DropThumbs();
		Content = Build(left, r.Width / Scale, r.Height / Scale);
		ShowAt(r, Scale);
		UpdateLayout();
		foreach ((Border box, nint hwnd) in _boxes)
		{
			Live(box, hwnd);
		}
		if (_open)
		{
			_cards.FirstOrDefault()?.Focus();
		}
		return true;
	}

	private void DropThumbs()
	{
		_thumbs.ForEach(DwmThumbs.Unregister);
		_thumbs.Clear();
	}

	private void Live(Border box, nint hwnd)
	{
		if (!SnapLayouts.FrameOf(hwnd, out Rectangle f) || f.Width < 40 || f.Height < 40)
		{
			return;   // minimized long ago: the icon stays
		}
		Point at = box.TranslatePoint(default, this);
		double w = box.ActualWidth * Scale, h = box.ActualHeight * Scale, fit = Math.Min(w / f.Width, h / f.Height);
		int tw = (int)(f.Width * fit), th = (int)(f.Height * fit), x = (int)(at.X * Scale + (w - tw) / 2.0), y = (int)(at.Y * Scale + (h - th) / 2.0);
		nint t = DwmThumbs.TryRegister(new WindowInteropHelper(this).Handle, hwnd, x, y, x + tw, y + th);
		if (t != IntPtr.Zero)
		{
			_thumbs.Add(t);
			box.Child.Visibility = Visibility.Hidden;
		}
	}

	internal bool QaChoose(nint hwnd)
	{
		bool there = _boxes.Any(b => b.Hwnd == hwnd);
		Choose(hwnd);
		return there;
	}

	internal int QaLive => _thumbs.Count;

	private void Choose(nint hwnd)
	{
		if (_left || _place < 0)
		{
			return;
		}
		_since = Environment.TickCount64;
		_retaken = 0;
		_in[_place] = _last = hwnd;
		_owner.Put(hwnd, SnapPlaces.On(_area, _layout[_place]));
		Raise(hwnd);
		if (!Next())
		{
			Leave(giveBack: true);
		}
	}

	private static void Raise(nint hwnd) => SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x4013u);   // HWND_TOP, NOSIZE | NOMOVE | NOACTIVATE | ASYNC

	// Another arrangement: who has a place keeps the same turn in the new one.
	private void Rearrange(SnapPlaces.Place[] layout)
	{
		nint[] standing = _in.Where(h => h != IntPtr.Zero).Take(layout.Length).ToArray();
		_since = Environment.TickCount64;
		_retaken = 0;
		_layout = layout;
		Array.Clear(_in);
		for (int i = 0; i < standing.Length; i++)
		{
			_in[i] = standing[i];
			_owner.Put(standing[i], SnapPlaces.On(_area, layout[i]));
		}
		if (!Next())
		{
			Leave(giveBack: true);
		}
	}

	// ----- what it looks like

	internal FrameworkElement Build(List<(nint Hwnd, string Title)> windows, double w, double h)
	{
		_boxes.Clear();
		_cards.Clear();
		DockPanel all = new DockPanel { Margin = new Thickness(Edge, 8.0, Edge, 8.0) };
		DockPanel head = new DockPanel { Height = HeadH, LastChildFill = false };
		head.Children.Add(new TextBlock { Text = "Choose a window for this side", FontFamily = new FontFamily("Segoe UI Semibold"), FontSize = 14.0, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
		Button shut = Plain(new TextBlock { Text = "\uE711", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12.0, Foreground = Ink2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, "Close", delegate { Leave(giveBack: true); });
		shut.Width = shut.Height = 30.0;
		shut.IsTabStop = false;
		DockPanel.SetDock(shut, Dock.Right);
		head.Children.Add(shut);
		DockPanel.SetDock(head, Dock.Top);
		all.Children.Add(head);

		List<SnapPlaces.Place[]> layouts = SnapPlaces.For(_area, Scale);
		double footScale = Math.Min(0.62, (w - 2.0 * Edge) / SnapStrip.WidthOf(layouts.Count, 1.0));
		SnapStrip foot = new SnapStrip(layouts, footScale) { VerticalAlignment = VerticalAlignment.Center, ToolTip = "Another arrangement" };
		foot.Chosen = (l, _) => Rearrange(layouts[l]);
		Border footRow = new Border { Height = FootH, Child = foot };
		DockPanel.SetDock(footRow, Dock.Bottom);
		all.Children.Add(footRow);

		double roomW = w - 2.0 * Edge, roomH = h - 16.0 - HeadH - FootH;
		(int cols, int rows, double cardW, double cardH) = Fit(windows.Count, roomW, roomH);
		System.Windows.Controls.Primitives.UniformGrid grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = cols, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		foreach ((nint hwnd, string title) in windows.Take(cols * rows))
		{
			grid.Children.Add(Card(hwnd, title, cardW, cardH));
		}
		KeyboardNavigation.SetDirectionalNavigation(grid, KeyboardNavigationMode.Cycle);
		all.Children.Add(grid);
		return all;
	}

	// The largest cards with which every window still fits; when there are too many, as many as are readable.
	internal static (int Cols, int Rows, double W, double H) Fit(int count, double roomW, double roomH)
	{
		(int Cols, int Rows, double W, double H) best = (1, 1, Math.Min(320.0, roomW), Math.Max(60.0, Math.Min(roomH, 220.0)));
		double most = -1.0;
		for (int cols = 1; cols <= 5; cols++)
		{
			double w = Math.Min(320.0, (roomW - cols * Space) / cols);
			if (w < 130.0)
			{
				break;
			}
			double h = CardHead + (w - 16.0) * 0.6 + 8.0;
			int rows = Math.Min((int)Math.Floor(roomH / (h + Space)), (int)Math.Ceiling(count / (double)cols));
			if (rows < 1)
			{
				continue;
			}
			double score = Math.Min(count, cols * rows) * 1000.0 + w;
			if (score > most)
			{
				most = score;
				best = (cols, rows, w, h);
			}
		}
		return best;
	}

	private Button Card(nint hwnd, string title, double w, double h)
	{
		Image small = new Image { Width = 16.0, Height = 16.0, Margin = new Thickness(0.0, 0.0, 8.0, 0.0), VerticalAlignment = VerticalAlignment.Center };
		Image large = new Image { Width = 40.0, Height = 40.0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		DockPanel p = new DockPanel { Margin = new Thickness(8.0, 0.0, 8.0, 8.0) };
		DockPanel head = new DockPanel { Height = CardHead };
		head.Children.Add(small);
		head.Children.Add(new TextBlock { Text = title, FontSize = 12.5, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
		DockPanel.SetDock(head, Dock.Top);
		p.Children.Add(head);
		Border box = new Border { Child = large, Background = Look.Dim, CornerRadius = Look.SmallRadius };
		p.Children.Add(box);
		Button b = Plain(p, title, delegate { Choose(hwnd); });
		b.Width = w;
		b.Height = h;
		b.Margin = new Thickness(Space / 2.0);
		_cards.Add(b);
		_boxes.Add((box, hwnd));
		if (hwnd != IntPtr.Zero)
		{
			Task.Run(delegate
			{
				ImageSource? icon = WindowList.GetIcon(hwnd);
				if (icon != null && icon.CanFreeze)
				{
					icon.Freeze();
				}
				Dispatcher.BeginInvoke((Action)delegate { small.Source = large.Source = icon; });
			});
		}
		return b;
	}

	private static Button Plain(UIElement content, string name, Action act)
	{
		Button b = new Button { Content = content, Focusable = true, FocusVisualStyle = null, Cursor = Cursors.Arrow };
		FrameworkElementFactory body = new FrameworkElementFactory(typeof(Border), "body");
		body.SetValue(Border.CornerRadiusProperty, Look.CardRadius);
		body.SetValue(Border.BackgroundProperty, Look.HitOnly);
		body.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
		ControlTemplate t = new ControlTemplate(typeof(Button)) { VisualTree = body };
		foreach ((DependencyProperty when, Brush lit) in new[] { (IsMouseOverProperty, Look.Lift2), (IsKeyboardFocusedProperty, Look.Lift2), (System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Look.Lift3) })
		{
			Trigger tr = new Trigger { Property = when, Value = true };
			tr.Setters.Add(new Setter(Border.BackgroundProperty, lit, "body"));
			t.Triggers.Add(tr);
		}
		b.Template = t;
		b.Click += delegate { act(); };
		AutomationProperties.SetName(b, name);
		return b;
	}

	protected override void OnPreviewKeyDown(KeyEventArgs e)
	{
		if (e.Key == Key.Escape)
		{
			e.Handled = true;
			Leave(giveBack: true);
		}
	}
}
