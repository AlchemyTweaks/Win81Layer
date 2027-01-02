#nullable enable

using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace Win81Layer;

// The picture QuickLook puts up: the file's contents in a window that never takes the keyboard, so the arrows go on
// choosing files behind it.
internal sealed class QuickLookWindow : Window
{
	private const double Head = 44.0, Foot = 34.0;

	private readonly HubPalette _pal = HubPalette.Compute();

	private readonly TextBlock _name = new TextBlock { FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

	private readonly TextBlock _facts = new TextBlock { FontSize = 12.0, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

	private readonly Border _open;

	private readonly TextBlock _openText = new TextBlock { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };

	private readonly Grid _body = new Grid();

	private CancellationTokenSource _stop = new CancellationTokenSource();

	private string _path = "";

	private int _count = 1;

	private nint _from;

	private bool _closed;

	internal QuickLookWindow()
	{
		Title = "Quick look";
		WindowStyle = WindowStyle.None;
		ResizeMode = ResizeMode.NoResize;
		ShowActivated = false;
		ShowInTaskbar = false;
		Topmost = true;
		Focusable = false;
		UseLayoutRounding = true;
		WindowStartupLocation = WindowStartupLocation.Manual;
		FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		bool glass = WindowGlass.On && !_pal.HighContrast;
		Background = glass ? WindowGlass.Tint(((SolidColorBrush)_pal.Page).Color, _pal.Ink2) : _pal.Page;
		Foreground = _name.Foreground = _pal.Ink;
		_facts.Foreground = _pal.Ink2;
		WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0.0, ResizeBorderThickness = default, GlassFrameThickness = WindowGlass.Frame(glass), CornerRadius = default, UseAeroCaptionButtons = false });
		_openText.Foreground = _pal.Ink;
		_open = new Border { Child = _openText, Background = _pal.Card, BorderBrush = _pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = Look.ControlRadius, Padding = new Thickness(11.0, 3.0, 11.0, 4.0), Margin = new Thickness(0.0, 0.0, 10.0, 0.0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
		_open.MouseEnter += delegate { _open.Background = _pal.RowHover; };
		_open.MouseLeave += delegate { _open.Background = _pal.Card; };
		_open.MouseLeftButtonDown += (_, e) => e.Handled = true;
		_open.MouseLeftButtonUp += delegate { Open(); };
		Grid head = new Grid { Height = Head, Background = Brushes.Transparent };
		head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44.0) });
		head.ColumnDefinitions.Add(new ColumnDefinition());
		head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		FrameworkElement dot = CloseDot(QuickLook.Close);
		head.Children.Add(dot);
		Grid.SetColumn(_name, 1);
		head.Children.Add(_name);
		Grid.SetColumn(_open, 2);
		head.Children.Add(_open);
		head.MouseLeftButtonDown += Drag;
		Border foot = new Border { Height = Foot, Child = _facts, Padding = new Thickness(16.0, 0.0, 16.0, 2.0) };
		DockPanel all = new DockPanel();
		DockPanel.SetDock(head, Dock.Top);
		DockPanel.SetDock(foot, Dock.Bottom);
		all.Children.Add(head);
		all.Children.Add(foot);
		all.Children.Add(_body);
		Content = all;
		SourceInitialized += delegate
		{
			nint h = new WindowInteropHelper(this).Handle;
			RenderDevice.Follow(this);
			Look.RoundWindow(h);
			WindowGlass.Moves(h);
			SetWindowLongPtrW(h, -20, GetWindowLongPtrW(h, -20) | 0x08000000 | 0x80);   // (never active, not among the windows)
			if (glass)
			{
				WindowGlass.Put(h, _pal.Dark);
				ContentRendered += delegate { WindowGlass.LooksActive(h); };
			}
		};
		Closed += delegate
		{
			_closed = true;
			_stop.Cancel();
			_body.Children.Clear();
		};
	}

	// The red dot of a Mac's window; the cross appears under the mouse.
	internal static FrameworkElement CloseDot(Action close)
	{
		System.Windows.Shapes.Path cross = new System.Windows.Shapes.Path { Data = Geometry.Parse("M3.8,3.8 L8.2,8.2 M8.2,3.8 L3.8,8.2"), Stroke = new SolidColorBrush(Color.FromArgb(0xB0, 0x4D, 0x00, 0x00)), StrokeThickness = 1.2, Opacity = 0.0 };
		Grid dot = new Grid { Width = 12.0, Height = 12.0, LayoutTransform = new ScaleTransform(WindowButtons.LightSize / 12.0, WindowButtons.LightSize / 12.0) };
		dot.Children.Add(new System.Windows.Shapes.Ellipse { Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x5F, 0x57)) });
		dot.Children.Add(cross);
		Border hit = new Border { Width = 36.0, Height = 36.0, Background = Brushes.Transparent, Child = dot, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6.0, 0.0, 0.0, 0.0), ToolTip = "Close" };
		System.Windows.Automation.AutomationProperties.SetName(hit, "Close");
		hit.MouseEnter += delegate { cross.Opacity = 1.0; };
		hit.MouseLeave += delegate { cross.Opacity = 0.0; };
		hit.MouseLeftButtonDown += (_, e) => e.Handled = true;
		hit.MouseLeftButtonUp += delegate { close(); };
		return hit;
	}

	internal async void Take(string path, int count, nint from)
	{
		if (path == _path && count == _count && IsVisible)
		{
			return;
		}
		_path = path;
		_count = count;
		_from = from;
		_stop.Cancel();
		CancellationTokenSource stop = _stop = new CancellationTokenSource();
		try
		{
			QuickLookFile file = await Task.Run(() => QuickLookFile.Read(path, stop.Token));
			if (stop.IsCancellationRequested || _closed)
			{
				return;
			}
			Rect room = Room();
			Put(file, room);
			bool first = !IsVisible;
			Place(room, first);
			if (first)
			{
				Show();
				Logger.Log($"[quick look] up in {QuickLook.SinceKey:0} ms ({(file.Pdf ? "pdf" : file.Text != null ? "text" : file.Picture != null ? "picture" : "facts")})");
			}
			if (MacTokens.NewNow)
			{
				if (Motion.Enabled)
				{
					Springs.Fade(_body, 1.0, from: first ? 0.0 : 0.4);
				}
			}
			else if (Motion.AllowPress)
			{
				_body.BeginAnimation(OpacityProperty, new DoubleAnimation(first ? 0.0 : 0.4, 1.0, TimeSpan.FromMilliseconds(120.0)));
			}
			if (file.Pdf)
			{
				await PutPages(file, stop.Token);
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Quick look: " + ex.Message);
		}
	}

	private Rect Room()
	{
		System.Drawing.Rectangle a = (_from == 0 ? System.Windows.Forms.Screen.PrimaryScreen! : System.Windows.Forms.Screen.FromHandle(_from)).WorkingArea;
		double s = _from == 0 ? 1.0 : Math.Max(96u, GetDpiForWindow(_from)) / 96.0;
		return new Rect(a.X / s, a.Y / s, a.Width / s, a.Height / s);
	}

	private void Place(Rect room, bool first)
	{
		if (first)
		{
			Left = Math.Round(room.X + (room.Width - Width) / 2.0);
			Top = Math.Round(room.Y + (room.Height - Height) / 2.0);
		}
		else
		{
			// the middle stays where it is, also after the window was moved, and all of it on the screen
			double x = _middle.X - Width / 2.0, y = _middle.Y - Height / 2.0;
			Left = Math.Round(Math.Clamp(x, room.X, Math.Max(room.X, room.Right - Width)));
			Top = Math.Round(Math.Clamp(y, room.Y, Math.Max(room.Y, room.Bottom - Height)));
			return;
		}
		_middle = new Point(Left + Width / 2.0, Top + Height / 2.0);
	}

	private Point _middle;

	// The contents and the size of the window for them.
	internal void Put(QuickLookFile f, Rect room)
	{
		_body.Children.Clear();
		_name.Text = f.Name;
		_openText.Text = f.Opens.Length > 0 && f.Opens.Length < 32 ? "Open with " + f.Opens : "Open";
		_facts.Text = string.Join("   \u00b7   ", new[] { _count > 1 ? $"1 of {_count} chosen" : "", f.Kind }.Concat(f.Facts).Concat(new[] { f.Note }).Where(t => t.Length > 0));
		double mostW = Math.Floor(room.Width * 0.74), mostH = Math.Floor(room.Height * 0.8) - Head - Foot;
		if (f.Pdf)
		{
			Size(Math.Min(820.0, mostW), mostH);
			_body.Children.Add(Waiting(f));
		}
		else if (f.Text != null)
		{
			TextBlock text = new TextBlock { Text = f.Text, FontFamily = f.Mono ? new FontFamily("Cascadia Mono, Consolas") : FontFamily, FontSize = f.Mono ? 12.5 : 14.0, LineHeight = f.Mono ? 18.0 : 21.0, TextWrapping = f.Mono ? TextWrapping.NoWrap : TextWrapping.Wrap, Foreground = _pal.Ink, Margin = new Thickness(20.0, 14.0, 20.0, 18.0) };
			ScrollViewer view = new ScrollViewer { Content = text, Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = f.Mono ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled };
			double wide = Math.Min(860.0, mostW);
			text.Measure(new Size(f.Mono ? double.PositiveInfinity : wide, double.PositiveInfinity));
			Size(wide, Math.Clamp(text.DesiredSize.Height + 4.0, 120.0, mostH));
			_body.Children.Add(Sheet(view));
		}
		else if (f.Picture is BitmapSource p && p.PixelWidth >= 120 && p.PixelHeight >= 60)
		{
			// as large as it is, or as the screen lets it be
			double fit = Math.Min(1.0, Math.Min(mostW / p.PixelWidth, mostH / p.PixelHeight)), w = p.PixelWidth * fit, h = p.PixelHeight * fit;
			Size(Math.Max(w, 380.0), Math.Max(h, 220.0));
			Image image = new Image { Source = p, Width = w, Height = h, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
			RenderOptions.SetBitmapScalingMode(image, fit < 1.0 ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor);
			_body.Children.Add(image);
		}
		else
		{
			Size(520.0, 208.0);
			_body.Children.Add(Plain(f));
		}
	}

	private void Size(double body, double high)
	{
		Width = Math.Round(Math.Max(body, 380.0));
		Height = Math.Round(high + Head + Foot);
	}

	private Border Sheet(UIElement inside) => new Border { Background = _pal.Card, BorderBrush = _pal.CardBorder, BorderThickness = new Thickness(0.0, 1.0, 0.0, 1.0), Child = inside };

	private UIElement Plain(QuickLookFile f)
	{
		StackPanel words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24.0, 0.0, 0.0, 0.0), Width = 290.0 };
		words.Children.Add(new TextBlock { Text = f.Name, FontSize = 18.0, FontWeight = FontWeights.SemiBold, Foreground = _pal.Ink, TextWrapping = TextWrapping.Wrap, MaxHeight = 72.0, TextTrimming = TextTrimming.CharacterEllipsis });
		foreach (string line in new[] { f.Kind }.Concat(f.Facts).Concat(new[] { f.Note }).Where(t => t.Length > 0))
		{
			words.Children.Add(new TextBlock { Text = line, FontSize = 13.0, Foreground = _pal.Ink2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0.0, 4.0, 0.0, 0.0) });
		}
		StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		Image icon = new Image { Source = f.Picture ?? f.Icon, Width = 144.0, Height = 144.0 };
		RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
		row.Children.Add(icon);
		row.Children.Add(words);
		_facts.Text = "";
		return row;
	}

	private static UIElement Waiting(QuickLookFile f)
	{
		Image icon = new Image { Source = f.Icon, Width = 96.0, Height = 96.0, Opacity = 0.6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
		return icon;
	}

	internal async Task PutPages(QuickLookFile f, CancellationToken stop)
	{
		StackPanel pages = new StackPanel { Margin = new Thickness(0.0, 14.0, 0.0, 4.0) };
		ScrollViewer view = new ScrollViewer { Content = pages, Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
		double wide = Width - 72.0;
		try
		{
			int all = await Task.Run(() => QuickLookFile.Pages(f.Path, (int)wide, (page, i) => Dispatcher.Invoke(delegate
			{
				if (stop.IsCancellationRequested)
				{
					return;
				}
				if (i == 0)
				{
					_body.Children.Clear();
					_body.Children.Add(Sheet(view));
				}
				pages.Children.Add(new Border { Background = Brushes.White, BorderBrush = _pal.CardBorder, BorderThickness = new Thickness(1.0), Margin = new Thickness(0.0, 0.0, 0.0, 12.0), HorizontalAlignment = HorizontalAlignment.Center, Child = new Image { Source = page, Width = page.PixelWidth, Height = page.PixelHeight, Stretch = Stretch.Fill } });
			}), stop), stop);
			if (!stop.IsCancellationRequested)
			{
				_facts.Text += "   \u00b7   " + (all > QuickLookFile.MostPages ? $"the first {QuickLookFile.MostPages} of {all} pages" : all == 1 ? "1 page" : all + " pages");
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			if (!stop.IsCancellationRequested && !_closed)
			{
				f.Note = "Its pages cannot be shown (a password, or a damaged file).";
				_body.Children.Clear();
				_body.Children.Add(Plain(f));
			}
		}
	}

	private void Open()
	{
		string path = _path;
		QuickLook.Close();
		Task.Run(delegate
		{
			if (OwnApps.TryFile(path))
			{
				return;
			}
			try
			{
				Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
			}
			catch (Exception ex)
			{
				Logger.Log("Quick look: open: " + ex.Message);
			}
		});
	}

	// Moved by hand: the usual way would make the window active.
	private void Drag(object sender, MouseButtonEventArgs e)
	{
		UIElement head = (UIElement)sender;
		Point at = e.GetPosition(this);
		head.CaptureMouse();
		void Move(object _, MouseEventArgs m)
		{
			Point now = m.GetPosition(this);
			Left += now.X - at.X;
			Top += now.Y - at.Y;
			_middle = new Point(Left + Width / 2.0, Top + Height / 2.0);
		}
		void Up(object _, MouseEventArgs m)
		{
			head.MouseMove -= Move;
			head.LostMouseCapture -= Up;
			head.MouseLeftButtonUp -= End;
		}
		void End(object _, MouseButtonEventArgs m) => head.ReleaseMouseCapture();
		head.MouseMove += Move;
		head.LostMouseCapture += Up;
		head.MouseLeftButtonUp += End;
	}

	[DllImport("user32.dll")]
	private static extern uint GetDpiForWindow(nint window);

	[DllImport("user32.dll")]
	private static extern nint GetWindowLongPtrW(nint window, int index);

	[DllImport("user32.dll")]
	private static extern nint SetWindowLongPtrW(nint window, int index, nint value);
}
