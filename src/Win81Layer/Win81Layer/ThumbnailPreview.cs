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

	public ThumbnailPreview()
	{
		InitializeComponent();
		if (Look.Premium && base.Content is Border shell)
		{
			// the window manager draws the round corners and the edge
			shell.BorderThickness = new Thickness(0.0);
			shell.Padding = new Thickness(6.0);
		}
		base.Loaded += delegate
		{
			_hwnd = new WindowInteropHelper(this).Handle;
			Look.RoundWindow(_hwnd);
			try
			{
				base.Resources["WindowAccent"] = new SolidColorBrush(StartAccent.Color());
			}
			catch
			{
			}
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
		Fill(items);
		Show();
		Place(anchorPx, dpiX, dpiY, edge);
	}

	// QA: the panel with these windows, without showing it.
	internal Border QaFill(List<(nint Hwnd, ImageSource? Icon, string Title)> items)
	{
		Fill(items);
		return (Border)base.Content;
	}

	private void Fill(List<(nint Hwnd, ImageSource? Icon, string Title)> items)
	{
		Cells.Children.Clear();
		_boxes.Clear();
		bool day = Daylight.On;
		try
		{
			System.Windows.Media.Color cc = day ? Daylight.Body(TaskbarTheme.ChromeColor()) : TaskbarTheme.ChromeColor();
			System.Windows.Media.Brush chrome;
			if (ShellSkin.GlassOn)
			{
				// Win7-Aero preview: a subtle top-lit accent gradient (opaque — this window stays non-transparent).
				chrome = new LinearGradientBrush(ColorMath.Lighten(cc, 0.18), System.Windows.Media.Color.FromRgb(cc.R, cc.G, cc.B), 90.0);
			}
			else
			{
				chrome = new SolidColorBrush(System.Windows.Media.Color.FromRgb(cc.R, cc.G, cc.B));
			}
			((Freezable)chrome).Freeze();
			base.Background = Look.Premium && !ShellSkin.GlassOn ? WindowGlass.Float(this, System.Windows.Media.Color.FromRgb(cc.R, cc.G, cc.B), DarkRest.Visuals ? DarkRestPalette.Ink : day ? Daylight.Ink : System.Windows.Media.Brushes.White) : chrome;
			base.Resources["WindowAccent"] = new SolidColorBrush(StartAccent.Color());
		}
		catch
		{
		}
		// Per-cell hover highlight: faint-white border by default, ACCENT border on hover so the window you're about
		// to activate is obvious. COLOR-ONLY (BorderThickness stays 1px) — the DWM live thumbnail is registered to a
		// fixed pixel rect and must never move, so we must not change the box's layout on hover. Built once from the
		// current accent and shared by every cell.
		System.Windows.Style boxStyle = new System.Windows.Style(typeof(Border));
		try
		{
			SolidColorBrush faintBorder = new SolidColorBrush(System.Windows.Media.Color.FromArgb(64, byte.MaxValue, byte.MaxValue, byte.MaxValue));
			((Freezable)faintBorder).Freeze();
			SolidColorBrush hoverBorder = new SolidColorBrush(ColorMath.Lighten(StartAccent.Color(), 0.15));
			((Freezable)hoverBorder).Freeze();
			if (Look.Premium)
			{
				faintBorder = hoverBorder = System.Windows.Media.Brushes.Transparent;
			}
			boxStyle.Setters.Add(new Setter(Border.BorderBrushProperty, faintBorder));
			Trigger hov = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
			hov.Setters.Add(new Setter(Border.BorderBrushProperty, hoverBorder));
			boxStyle.Triggers.Add(hov);
		}
		catch
		{
		}
		foreach (var it in items)
		{
			StackPanel cell = new StackPanel
			{
				Margin = new Thickness(3.0, 0.0, 3.0, 0.0)
			};
			Grid header = new Grid
			{
				Height = 24.0,
				Width = 208.0
			};
			StackPanel hp = new StackPanel
			{
				Orientation = System.Windows.Controls.Orientation.Horizontal,
				VerticalAlignment = VerticalAlignment.Center,
				Margin = new Thickness(3.0, 0.0, 0.0, 0.0)
			};
			if (it.Icon != null)
			{
				hp.Children.Add(new System.Windows.Controls.Image
				{
					Source = day ? Daylight.Visible(it.Icon) : it.Icon,
					Width = 16.0,
					Height = 16.0,
					Margin = new Thickness(0.0, 0.0, 6.0, 0.0)
				});
			}
			hp.Children.Add(new TextBlock
			{
				Text = it.Title,
				Foreground = DarkRest.Visuals ? DarkRestPalette.Ink : day ? Daylight.Ink : new SolidColorBrush(System.Windows.Media.Color.FromRgb(240, 240, 240)),
				FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
				FontSize = 12.0,
				VerticalAlignment = VerticalAlignment.Center,
				TextTrimming = TextTrimming.CharacterEllipsis,
				MaxWidth = 150.0
			});
			header.Children.Add(hp);
			nint hwndC = it.Hwnd;
			System.Windows.Controls.Button close = new System.Windows.Controls.Button
			{
				Content = "\ue8bb",
				FontFamily = new System.Windows.Media.FontFamily("Segoe MDL2 Assets"),
				FontSize = 9.0,
				Width = 22.0,
				Height = 22.0,
				HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
				Foreground = day ? Daylight.Ink2 : new SolidColorBrush(System.Windows.Media.Color.FromRgb(208, 208, 208)),
				Cursor = System.Windows.Input.Cursors.Hand,
				Background = System.Windows.Media.Brushes.Transparent,
				BorderThickness = new Thickness(0.0),
				FocusVisualStyle = null,
				Template = CloseButtonTemplate()
			};
			close.Click += delegate
			{
				WindowList.Close(hwndC);
				RequestHide?.Invoke();
			};
			header.Children.Add(close);
			cell.Children.Add(header);
			(double W, double H) tuple = ThumbBox(it.Hwnd);
			double bw = tuple.W;
			double bh = tuple.H;
			Border box = new Border
			{
				Width = bw,
				Height = bh,
				Background = System.Windows.Media.Brushes.Transparent,
				Cursor = System.Windows.Input.Cursors.Hand,
				BorderThickness = new Thickness(1.0),
				Style = boxStyle
			};
			box.MouseLeftButtonUp += delegate
			{
				WindowList.Activate(hwndC);
				RequestHide?.Invoke();
			};
			cell.Children.Add(box);
			// The media session lookup goes out of process (the system media broker): bounded, never a wait on the broker.
			(GlobalSystemMediaTransportControlsSession session, bool playing) = MediaControls.LookupBounded(WindowList.GetExePath(it.Hwnd), 150);
			if ((object)session != null)
			{
				StackPanel row = new StackPanel
				{
					Orientation = System.Windows.Controls.Orientation.Horizontal,
					HorizontalAlignment = System.Windows.HorizontalAlignment.Center
				};
				System.Windows.Controls.Button prev = Media("\ue892");
				prev.Click += delegate
				{
					MediaControls.Previous(session);
				};
				System.Windows.Controls.Button play = Media(playing ? "\ue769" : "\ue768");
				play.FontSize = 17.0;
				play.Click += delegate
				{
					MediaControls.TogglePlayPause(session);
					play.Content = ((play.Content as string == "\ue769") ? "\ue768" : "\ue769");
				};
				System.Windows.Controls.Button next = Media("\ue893");
				next.Click += delegate
				{
					MediaControls.Next(session);
				};
				row.Children.Add(prev);
				row.Children.Add(play);
				row.Children.Add(next);
				Border mediaBar = new Border
				{
					Background = day ? Daylight.Low1 : new SolidColorBrush(System.Windows.Media.Color.FromArgb(46, byte.MaxValue, byte.MaxValue, byte.MaxValue)),
					CornerRadius = new CornerRadius(5.0),
					Margin = new Thickness(0.0, 5.0, 0.0, 1.0),
					HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
					Child = row
				};
				cell.Children.Add(mediaBar);
			}
			Cells.Children.Add(Look.Premium ? Card(cell) : cell);
			_boxes.Add((box, it.Hwnd));
		}
	}

	private void Place(Rect anchorPx, double dpiX, double dpiY, string edge)
	{
		UpdateLayout();
		double w = base.ActualWidth;
		double h = base.ActualHeight;
		double anchorCxDiu = (anchorPx.Left + anchorPx.Width / 2.0) / dpiX;
		double anchorCyDiu = (anchorPx.Top + anchorPx.Height / 2.0) / dpiY;
		System.Drawing.Point centerPx = new System.Drawing.Point((int)(anchorPx.Left + anchorPx.Width / 2.0), (int)(anchorPx.Top + anchorPx.Height / 2.0));
		Rectangle wa = TaskbarWorkArea.Current(Screen.FromPoint(centerPx));
		double waL = (double)wa.Left / dpiX;
		double waR = (double)wa.Right / dpiX;
		double waT = (double)wa.Top / dpiY;
		double waB = (double)wa.Bottom / dpiY;
		double left;
		double top;
		switch (edge)
		{
		case "Top":
			left = anchorCxDiu - w / 2.0;
			top = anchorPx.Bottom / dpiY + 6.0;
			break;
		case "Left":
			left = anchorPx.Right / dpiX + 6.0;
			top = anchorCyDiu - h / 2.0;
			break;
		case "Right":
			left = anchorPx.Left / dpiX - w - 6.0;
			top = anchorCyDiu - h / 2.0;
			break;
		default:
			left = anchorCxDiu - w / 2.0;
			top = anchorPx.Top / dpiY - h - Look.FlyoutGap(6.0);
			break;
		}
		left = Math.Max(waL + 2.0, Math.Min(left, waR - w - 2.0));
		top = Math.Max(waT + 2.0, Math.Min(top, waB - h - 2.0));
		base.Left = left;
		base.Top = top;
		((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
		{
			Register(dpiX, dpiY);
		}, (DispatcherPriority)6, Array.Empty<object>());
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

	private static System.Windows.Style? _cardStyle;

	private static bool _cardDay;

	// One window of the premium preview: its title and picture on a card that lights up under the pointer. Only the colour
	// changes, so the live picture (placed by the window manager in fixed pixels) never moves.
	private static Border Card(StackPanel cell)
	{
		bool day = Daylight.On;
		if (_cardStyle == null || _cardDay != day)
		{
			_cardDay = day;
			System.Windows.Style s = new System.Windows.Style(typeof(Border));
			s.Setters.Add(new Setter(Border.BackgroundProperty, System.Windows.Media.Brushes.Transparent));
			Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
			hover.Setters.Add(new Setter(Border.BackgroundProperty, day ? Daylight.Low2 : Look.Lift2));
			s.Triggers.Add(hover);
			s.Seal();
			_cardStyle = s;
		}
		cell.Margin = new Thickness(0.0);
		return new Border { CornerRadius = Look.SmallRadius, Padding = new Thickness(5.0, 2.0, 5.0, 6.0), Style = _cardStyle, Child = cell };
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
					(int)Math.Round(tl.X * dpiX),
					(int)Math.Round(tl.Y * dpiY),
					(int)Math.Round((tl.X + box.ActualWidth) * dpiX),
					(int)Math.Round((tl.Y + box.ActualHeight) * dpiY));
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

	private static readonly System.Windows.Media.Brush RestCloseHover = ColorMath.Frozen(System.Windows.Media.Color.FromRgb(0x73, 0x4D, 0x4B));

	private static ControlTemplate CloseButtonTemplate()
	{
		ControlTemplate t = new ControlTemplate(typeof(System.Windows.Controls.Button));
		FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border))
		{
			Name = "bd"
		};
		bd.SetValue(Border.BackgroundProperty, System.Windows.Media.Brushes.Transparent);
		bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(3.0));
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
		// Dark rest: the muted close colour of the 8.1 captions with the soft ink, instead of the saturated red and white
		bool rest = DarkRest.Visuals;
		hover.Setters.Add(new Setter(Border.BackgroundProperty, rest ? RestCloseHover : new SolidColorBrush(System.Windows.Media.Color.FromArgb(224, 224, 67, 67)), "bd"));
		hover.Setters.Add(new Setter(System.Windows.Controls.Control.ForegroundProperty, rest ? DarkRestPalette.Ink : System.Windows.Media.Brushes.White));
		t.Triggers.Add(hover);
		return t;
	}

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint hwnd, out RECT r);
}
