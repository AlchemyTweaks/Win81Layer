using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.Media.Control;

namespace Win81Layer;

public partial class ThumbnailPreview : Window, IComponentConnector
{
	private struct RECT
	{
		public int Left;

		public int Top;

		public int Right;

		public int Bottom;
	}

	private readonly List<nint> _thumbs = new List<nint>();

	private readonly List<(Border Box, nint Hwnd)> _boxes = new List<(Border, nint)>();

	private nint _hwnd;

	private const int DWM_TNP_RECTDESTINATION = 1;

	private const int DWM_TNP_VISIBLE = 8;

	private const int DWM_TNP_OPACITY = 4;

	private const int DWM_TNP_SOURCECLIENTAREAONLY = 16;

	public bool IsHovering { get; private set; }

	public event Action? RequestHide;

	private StyleKind _kind;

	private readonly Border _shell;

	private GlassRim? _rim;

	public ThumbnailPreview()
	{
		InitializeComponent();
		_shell = (Border)base.Content;
		base.Loaded += delegate
		{
			_hwnd = new WindowInteropHelper(this).Handle;
		};
		base.MouseEnter += delegate
		{
			IsHovering = true;
		};
		base.MouseLeave += delegate
		{
			IsHovering = false;
			RequestHide?.Invoke();
		};
	}

	public void ShowFor(List<(nint Hwnd, ImageSource? Icon, string Title)> items, Rect anchorPx, double dpiX, double dpiY, string edge = "Bottom")
	{
		Unregister();
		if (items.Count == 0)
		{
			Cells.Children.Clear();
			_boxes.Clear();
			Hide();
			return;
		}
		double low = base.IsVisible ? base.ActualHeight : 0.0, wide = base.IsVisible ? base.ActualWidth : 0.0;
		Fill(items);
		(_anchor, _dpiX, _dpiY, _edge) = (anchorPx, dpiX, dpiY, edge);
		if (!base.IsVisible)
		{
			// (laid out before it is seen, so that it comes up where it belongs)
			UIElement all = (UIElement)base.Content;
			all.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
			System.Windows.Point at = Spot(all.DesiredSize.Width, all.DesiredSize.Height);
			(base.Left, base.Top) = (at.X, at.Y);
			nint handle = new WindowInteropHelper(this).EnsureHandle();
			Corners(handle);
		}
		Show();
		Place(low, wide);
		FindMedia(items);
	}

	// QA: the panel with these windows, without showing it.
	internal FrameworkElement QaFill(List<(nint Hwnd, ImageSource? Icon, string Title)> items, int under = -1)
	{
		Fill(items);
		if (under >= 0)
		{
			_near[under](true);
		}
		return (FrameworkElement)base.Content;
	}

	private readonly List<Action<bool>> _near = new List<Action<bool>>();

	private Rect _anchor;

	private double _dpiX = 1.0, _dpiY = 1.0;

	private string _edge = "Bottom";

	// Windows draws the round corners; Windows 7's are smaller, Windows 8.1 has none.
	private void Corners(nint handle)
	{
		if (_kind == StyleKind.Windows7 || !Look.Premium)
		{
			int corner = _kind == StyleKind.Windows7 ? 3 : 1;
			try { DwmSetWindowAttribute(handle, 33, ref corner, sizeof(int)); } catch { }
			return;
		}
		Look.RoundWindow(handle);
	}

	[DllImport("dwmapi.dll")]
	private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

	private void Fill(List<(nint Hwnd, ImageSource? Icon, string Title)> items)
	{
		Cells.Children.Clear();
		_boxes.Clear();
		_near.Clear();
		_kind = ShellStyle.Now;
		bool day = Daylight.On, rest = DarkRest.Visuals, premium = Look.Premium && !ShellSkin.GlassOn;
		System.Windows.Media.Color cc = System.Windows.Media.Color.FromRgb(32, 32, 32);
		try
		{
			cc = day ? Daylight.Body(TaskbarTheme.ChromeColor()) : TaskbarTheme.ChromeColor();
			cc.A = 0xFF;
		}
		catch
		{
		}
		bool dark = WindowGlass.IsDark(cc);
		System.Windows.Media.Brush ink = rest ? DarkRestPalette.Ink : day ? Daylight.Ink : dark ? Soft : Deep, ink2 = rest ? DarkRestPalette.Ink2 : day ? Daylight.Ink2 : dark ? Soft2 : Deep;
		if (premium)
		{
			base.Background = WindowGlass.Float(this, cc, ink2);
			(_shell.BorderThickness, _shell.Padding) = (new Thickness(0.0), new Thickness(_kind == StyleKind.Mac ? 7.0 : 6.0));
		}
		else if (_kind == StyleKind.Windows7 || ShellSkin.GlassOn)
		{
			// a pane of Windows 7: light from above, darker from the middle on, with a bright line inside a dark one
			LinearGradientBrush pane = new LinearGradientBrush { StartPoint = new System.Windows.Point(0.0, 0.0), EndPoint = new System.Windows.Point(0.0, 1.0) };
			double shine = dark ? 0.5 : 1.0;   // (light words stand on it)
			pane.GradientStops.Add(new GradientStop(ColorMath.Lighten(cc, 0.30 * shine), 0.0));
			pane.GradientStops.Add(new GradientStop(ColorMath.Lighten(cc, 0.14 * shine), 0.16));
			pane.GradientStops.Add(new GradientStop(cc, 0.17));
			pane.GradientStops.Add(new GradientStop(ColorMath.Lighten(cc, 0.08), 1.0));
			pane.Freeze();
			base.Background = pane;
			(_shell.BorderThickness, _shell.Padding) = (new Thickness(0.0), new Thickness(8.0));
		}
		else
		{
			// Windows 8.1: the flat colour of the taskbar with a lighter line around it
			base.Background = ColorMath.Frozen(cc);
			_shell.BorderBrush = ColorMath.Frozen(dark ? ColorMath.Lighten(cc, 0.26) : System.Windows.Media.Color.FromRgb((byte)(cc.R * 0.78), (byte)(cc.G * 0.78), (byte)(cc.B * 0.78)));
			(_shell.BorderThickness, _shell.Padding) = (new Thickness(1.0), new Thickness(4.0));
		}
		bool rim = _kind == StyleKind.Windows7 || (_kind == StyleKind.Mac && !SystemParameters.HighContrast);
		if (!ReferenceEquals(base.Content, _shell) || rim)
		{
			// (the light on its edge lies over everything and takes no clicks)
			(base.Content as Grid)?.Children.Clear();
			base.Content = null;
			if (rim)
			{
				_rim = new GlassRim(dark, _kind == StyleKind.Windows7 ? 4.0 : 8.0);
				base.Content = new Grid { Children = { _shell, _rim } };
			}
			else
			{
				base.Content = _shell;
			}
		}
		foreach ((nint hwnd, ImageSource? icon, string title) in items)
		{
			StackPanel cell = new StackPanel();
			Grid header = new Grid { Height = _kind == StyleKind.Mac ? 28.0 : 26.0, Width = 208.0 };
			bool lights = _kind == StyleKind.Mac, left = lights && SettingsStore.FastSnapshot.MacButtons == "Left";
			PreviewClose close = new PreviewClose(_kind, dark, ink) { HorizontalAlignment = left ? System.Windows.HorizontalAlignment.Left : System.Windows.HorizontalAlignment.Right };
			StackPanel named = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(left ? close.Width + 2.0 : 4.0, 0.0, 0.0, 0.0) };
			double room = 208.0 - close.Width - 8.0;
			if (icon != null)
			{
				double size = lights ? 18.0 : 16.0;
				System.Windows.Controls.Image picture = new System.Windows.Controls.Image { Source = day ? Daylight.Visible(icon) : icon, Width = size, Height = size, Margin = new Thickness(0.0, 0.0, 7.0, 0.0) };
				RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
				named.Children.Add(picture);
				room -= size + 7.0;
			}
			named.Children.Add(new TextBlock
			{
				Text = title, Foreground = ink, FontFamily = Face, FontSize = 12.0, FontWeight = lights ? FontWeights.SemiBold : FontWeights.Normal,
				VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = room
			});
			header.Children.Add(named);
			nint window = hwnd;
			close.Click += delegate
			{
				WindowList.Close(window);
				RequestHide?.Invoke();
			};
			header.Children.Add(close);
			cell.Children.Add(header);
			(double bw, double bh) = ThumbBox(hwnd);
			Border box = new Border { Width = bw, Height = bh, Background = System.Windows.Media.Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand, BorderThickness = new Thickness(1.0), BorderBrush = dark ? LineDark : LineLight };
			box.MouseLeftButtonUp += delegate
			{
				WindowList.Activate(window);
				RequestHide?.Invoke();
			};
			cell.Children.Add(box);
			Border card = new Border { CornerRadius = new CornerRadius(_kind switch { StyleKind.Mac => 8.0, StyleKind.Windows11 => 5.0, StyleKind.Windows7 => 3.0, _ => 0.0 }), BorderThickness = new Thickness(1.0), BorderBrush = System.Windows.Media.Brushes.Transparent,
				Padding = new Thickness(4.0, _kind == StyleKind.Mac ? 0.0 : 1.0, 4.0, 5.0), Background = System.Windows.Media.Brushes.Transparent, Child = cell, Tag = hwnd };
			// Only colours change under the pointer: the live picture is put by the window manager at fixed pixels and must not move.
			void Near(bool on)
			{
				card.Background = !on ? System.Windows.Media.Brushes.Transparent : _kind == StyleKind.Windows7 ? dark ? Glow : GlowLight : day ? Daylight.Low2 : Look.Premium ? Look.Lift2 : dark ? Flat : FlatLight;
				card.BorderBrush = on && _kind is StyleKind.Windows7 or StyleKind.Mac && on ? dark ? RimDark : LineLight : System.Windows.Media.Brushes.Transparent;
				close.Near = on;
			}
			card.MouseEnter += delegate { Near(true); };
			card.MouseLeave += delegate { Near(false); };
			_near.Add(Near);
			Cells.Children.Add(card);
			_boxes.Add((box, hwnd));
		}
	}

	private static readonly System.Windows.Media.FontFamily Face = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI");

	private static readonly System.Windows.Media.Brush Soft = Of(0xFF, 0xF2), Soft2 = Of(0xFF, 0xC8), Deep = Of(0xFF, 0x18), LineDark = Of(0x26, 0xFF), LineLight = Of(0x26, 0x00), RimDark = Of(0x38, 0xFF),
		Flat = Of(0x2C, 0xFF), FlatLight = Of(0x1C, 0x00), Glow = Fall(0x30, 0x14), GlowLight = Fall(0xB0, 0x50);

	private static System.Windows.Media.Brush Of(byte alpha, byte tone) => ColorMath.Frozen(System.Windows.Media.Color.FromArgb(alpha, tone, tone, tone));

	private static System.Windows.Media.Brush Fall(byte from, byte to)
	{
		LinearGradientBrush b = new LinearGradientBrush(System.Windows.Media.Color.FromArgb(from, 0xE4, 0xF2, 0xFF), System.Windows.Media.Color.FromArgb(to, 0xE4, 0xF2, 0xFF), 90.0);
		b.Freeze();
		return b;
	}

	// ----- what plays in the program

	private int _asked;

	// The keys of what plays come when Windows has said whether something does: that is asked of another process, and the panel does
	// not wait for it.
	private async void FindMedia(List<(nint Hwnd, ImageSource? Icon, string Title)> items)
	{
		int mine = ++_asked;
		try
		{
			string path = WindowList.GetExePath(items[0].Hwnd) ?? "";
			(GlobalSystemMediaTransportControlsSession session, bool playing) = await System.Threading.Tasks.Task.Run(() => MediaControls.LookupBounded(path, 400));
			if (mine != _asked || !base.IsVisible || (object)session == null)
			{
				return;
			}
			double low = base.ActualHeight, wide = base.ActualWidth;
			foreach (Border card in Cells.Children)
			{
				((StackPanel)card.Child).Children.Add(MediaKeys(session, playing));
			}
			Unregister();
			Place(low, wide);
		}
		catch (Exception ex)
		{
			Logger.Log("Preview, what plays: " + ex.Message);
		}
	}

	internal static Border MediaKeys(GlobalSystemMediaTransportControlsSession? session, bool playing)
	{
		StackPanel row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
		System.Windows.Controls.Button prev = Media("\ue892"), play = Media(playing ? "\ue769" : "\ue768"), next = Media("\ue893");
		play.FontSize = 17.0;
		if ((object?)session != null)
		{
			prev.Click += delegate { MediaControls.Previous(session); };
			play.Click += delegate
			{
				MediaControls.TogglePlayPause(session);
				play.Content = play.Content as string == "\ue769" ? "\ue768" : "\ue769";
			};
			next.Click += delegate { MediaControls.Next(session); };
		}
		row.Children.Add(prev);
		row.Children.Add(play);
		row.Children.Add(next);
		return new Border { CornerRadius = ShellStyle.Mac ? new CornerRadius(14.0) : Look.Round(5.0), Background = Daylight.On ? Daylight.Low1 : Look.Premium ? Look.Lift1 : Flat, Margin = new Thickness(0.0, 5.0, 0.0, 0.0), HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Child = row };
	}

	private System.Windows.Point Spot(double w, double h)
	{
		double cx = (_anchor.Left + _anchor.Width / 2.0) / _dpiX, cy = (_anchor.Top + _anchor.Height / 2.0) / _dpiY, gap = Look.FlyoutGap(6.0);
		Rectangle wa = TaskbarWorkArea.Current(Screen.FromPoint(new System.Drawing.Point((int)(_anchor.Left + _anchor.Width / 2.0), (int)(_anchor.Top + _anchor.Height / 2.0))));
		(double left, double top) = _edge switch
		{
			"Top" => (cx - w / 2.0, _anchor.Bottom / _dpiY + gap),
			"Left" => (_anchor.Right / _dpiX + gap, cy - h / 2.0),
			"Right" => (_anchor.Left / _dpiX - w - gap, cy - h / 2.0),
			_ => (cx - w / 2.0, _anchor.Top / _dpiY - h - gap)
		};
		left = Math.Max(wa.Left / _dpiX + 2.0, Math.Min(left, wa.Right / _dpiX - w - 2.0));
		top = Math.Max(wa.Top / _dpiY + 2.0, Math.Min(top, wa.Bottom / _dpiY - h - 2.0));
		return new System.Windows.Point(Math.Round(left), Math.Round(top));
	}

	private readonly Spring _x = new Spring(0.0, 0.24, 0.94), _y = new Spring(0.0, 0.24, 0.94);

	// It comes up a little way to its place, and from one icon to the next it slides there. (Windows itself moves it, live pictures
	// and glass together, so a step costs next to nothing.)
	private void Place(double low, double wide)
	{
		UpdateLayout();
		System.Windows.Point to = Spot(base.ActualWidth, base.ActualHeight);
		if (!Bloom.On || Motion.Mode == MotionMode.Off)
		{
			_x.Jump(to.X);
			_y.Jump(to.Y);
		}
		else
		{
			if (low <= 0.0)
			{
				_x.Jump(to.X + (_edge == "Left" ? -10.0 : _edge == "Right" ? 10.0 : 0.0));
				_y.Jump(to.Y + (_edge is "Left" or "Right" ? 0.0 : _edge == "Top" ? -10.0 : 10.0));
			}
			else
			{
				// (another size: what lies at the bar, and the middle of the rest, stay where they were)
				_x.Value += _edge == "Left" ? 0.0 : (wide - base.ActualWidth) * (_edge == "Right" ? 1.0 : 0.5);
				_y.Value += _edge == "Top" ? 0.0 : (low - base.ActualHeight) * (_edge is "Left" or "Right" ? 0.5 : 1.0);
			}
			(_x.Target, _y.Target) = (to.X, to.Y);
			if (MacTokens.NewNow)
			{
				MacSpring how = low <= 0.0 ? MacTokens.Now.Springs.Panel : MacTokens.Now.Springs.Move;
				_x.To(to.X, how);
				_y.To(to.Y, how);
				if (Motion.Still)
				{
					_x.Jump(to.X);
					_y.Jump(to.Y);
				}
			}
			Frames.Run(Go);
		}
		Put();
		((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
		{
			Unregister();
			Register(_dpiX, _dpiY);
		}, (DispatcherPriority)6, Array.Empty<object>());
	}

	private bool Go(double dt)
	{
		bool more = _x.Step(dt) | _y.Step(dt);
		Put();
		return more && base.IsVisible;
	}

	private void Put()
	{
		(double x, double y) = (Math.Round(_x.Value), Math.Round(_y.Value));
		if (base.Left != x)
		{
			base.Left = x;
		}
		if (base.Top != y)
		{
			base.Top = y;
		}
	}

	private static System.Windows.Controls.Button Media(string glyph)
	{
		return new System.Windows.Controls.Button
		{
			Content = glyph,
			FontFamily = new System.Windows.Media.FontFamily("Segoe MDL2 Assets"),
			FontSize = 14.0,
			Width = 40.0,
			Height = 28.0,
			Foreground = DarkRest.Visuals ? DarkRestPalette.Ink : Daylight.On ? Daylight.Ink : System.Windows.Media.Brushes.White,
			Background = System.Windows.Media.Brushes.Transparent,
			BorderThickness = new Thickness(0.0),
			Cursor = System.Windows.Input.Cursors.Hand,
			FocusVisualStyle = null,
			Template = MediaButtonTemplate()
		};
	}

	private void Register(double dpiX, double dpiY)
	{
		//IL_006b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0070: Unknown result type (might be due to invalid IL or missing references)
		//IL_0075: Unknown result type (might be due to invalid IL or missing references)
		foreach (var (box, srcHwnd) in _boxes)
		{
			try
			{
				System.Windows.Point tl = box.TransformToVisual(this).Transform(new System.Windows.Point(0.0, 0.0));
				nint thumb = DwmThumbs.TryRegister(_hwnd, srcHwnd,
					(int)Math.Round((tl.X + 1.0) * dpiX),
					(int)Math.Round((tl.Y + 1.0) * dpiY),
					(int)Math.Round((tl.X + box.ActualWidth - 1.0) * dpiX),
					(int)Math.Round((tl.Y + box.ActualHeight - 1.0) * dpiY));
				if (thumb != IntPtr.Zero)
				{
					_thumbs.Add(thumb);
				}
			}
			catch
			{
			}
		}
	}

	private void Unregister()
	{
		foreach (nint t in _thumbs)
		{
			DwmThumbs.Unregister(t);
		}
		_thumbs.Clear();
	}

	public new void Hide()
	{
		_asked++;
		Frames.Stop(Go);
		Unregister();
		base.Hide();
	}

	private static (double W, double H) ThumbBox(nint hwnd)
	{
		try
		{
			if (GetWindowRect(hwnd, out var r))
			{
				double sw = r.Right - r.Left;
				double sh = r.Bottom - r.Top;
				if (sw > 0.0 && sh > 0.0)
				{
					double h = Math.Clamp(200.0 * sh / sw, 96.0, 150.0);
					return (W: 200.0, H: h);
				}
			}
		}
		catch
		{
		}
		return (W: 200.0, H: 120.0);
	}

	private static ControlTemplate MediaButtonTemplate()
	{
		ControlTemplate t = new ControlTemplate(typeof(System.Windows.Controls.Button));
		FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border))
		{
			Name = "bd"
		};
		bd.SetValue(Border.BackgroundProperty, System.Windows.Media.Brushes.Transparent);
		bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(4.0));
		FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
		cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
		cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
		bd.AppendChild(cp);
		t.VisualTree = bd;
		Trigger hover = new Trigger
		{
			Property = UIElement.IsMouseOverProperty,
			Value = true
		};
		hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(System.Windows.Media.Color.FromArgb(85, byte.MaxValue, byte.MaxValue, byte.MaxValue)), "bd"));
		t.Triggers.Add(hover);
		return t;
	}

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint hwnd, out RECT r);
}
