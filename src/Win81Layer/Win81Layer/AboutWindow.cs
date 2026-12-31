#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace Win81Layer;

// "About This PC", from the menu of the sign at the top left: the PC with its own desktop on the screen, its name and what
// is in it. Read once when it opens.
internal sealed class AboutWindow : Window
{
	private static AboutWindow? _live;

	private readonly HubPalette _pal = HubPalette.Compute();

	private readonly Grid _facts = new Grid { Margin = new Thickness(0.0, 18.0, 0.0, 20.0), HorizontalAlignment = HorizontalAlignment.Center };

	internal static void Open()
	{
		if (_live == null)
		{
			_live = new AboutWindow();
			_live.Closed += delegate { _live = null; };
			_live.Show();
			_live.Read();
		}
		_live.Activate();
	}

	internal AboutWindow()
	{
		Title = "About This PC";
		Width = 380.0;
		SizeToContent = SizeToContent.Height;
		WindowStyle = WindowStyle.None;
		ResizeMode = ResizeMode.NoResize;
		WindowStartupLocation = WindowStartupLocation.CenterScreen;
		UseLayoutRounding = true;
		FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		bool glass = WindowGlass.On && !_pal.HighContrast;
		Background = glass ? WindowGlass.Tint(((SolidColorBrush)_pal.Page).Color, _pal.Ink2) : _pal.Page;
		Foreground = _pal.Ink;
		WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0.0, ResizeBorderThickness = default, GlassFrameThickness = WindowGlass.Frame(glass), CornerRadius = default, UseAeroCaptionButtons = false });
		_facts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104.0) });
		_facts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(222.0) });
		StackPanel all = new StackPanel();
		FrameworkElement dot = QuickLookWindow.CloseDot(Close);
		dot.Margin = new Thickness(6.0, 4.0, 0.0, 0.0);
		all.Children.Add(dot);
		all.Children.Add(Machine());
		all.Children.Add(new TextBlock { Text = SystemInfo.PcName, FontSize = 24.0, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(20.0, 18.0, 20.0, 0.0), TextTrimming = TextTrimming.CharacterEllipsis });
		all.Children.Add(new TextBlock { Text = SystemInfo.Edition, FontSize = 13.0, Foreground = _pal.Ink2, HorizontalAlignment = HorizontalAlignment.Center });
		all.Children.Add(_facts);
		Border more = new Border { Child = new TextBlock { Text = "More Info\u2026", FontSize = 13.0, Foreground = _pal.Ink }, Background = _pal.Card, BorderBrush = _pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = Look.ControlRadius, Padding = new Thickness(16.0, 5.0, 16.0, 6.0), HorizontalAlignment = HorizontalAlignment.Center, Cursor = Cursors.Hand };
		more.MouseEnter += delegate { more.Background = _pal.RowHover; };
		more.MouseLeave += delegate { more.Background = _pal.Card; };
		more.MouseLeftButtonDown += (_, e) => e.Handled = true;
		more.MouseLeftButtonUp += delegate
		{
			Close();
			(Application.Current as App)?.OpenPcSettings("about");
		};
		all.Children.Add(more);
		all.Children.Add(new TextBlock { Text = Brand.Name, FontSize = 11.0, Foreground = _pal.Ink2, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0.0, 16.0, 0.0, 16.0) });
		Content = new Border { Background = Brushes.Transparent, Child = all };
		MouseLeftButtonDown += delegate { DragMove(); };
		PreviewKeyDown += (_, e) =>
		{
			if (e.Key is Key.Escape or Key.Enter)
			{
				Close();
			}
		};
		SourceInitialized += delegate
		{
			nint h = new WindowInteropHelper(this).Handle;
			Look.RoundWindow(h);
			WindowGlass.Moves(h);
			if (glass)
			{
				WindowGlass.Put(h, _pal.Dark);
			}
		};
	}

	// A screen on its foot, or a laptop, with the desktop picture of this PC on it.
	private FrameworkElement Machine()
	{
		bool laptop = false;
		try { laptop = System.Windows.Forms.SystemInformation.PowerStatus.BatteryChargeStatus is not (System.Windows.Forms.BatteryChargeStatus.NoSystemBattery or System.Windows.Forms.BatteryChargeStatus.Unknown); } catch { }
		ImageSource? picture = null;
		try
		{
			if (TaskbarTheme.WallpaperPath() is string path && File.Exists(path))
			{
				picture = PcSettingsWindow.Thumb(path, 360);
			}
		}
		catch
		{
		}
		Brush metal = new LinearGradientBrush(Color.FromRgb(0xC9, 0xC7, 0xC4), Color.FromRgb(0x8E, 0x8B, 0x87), 90.0), edge = new SolidColorBrush(Color.FromRgb(0x14, 0x13, 0x12));
		StackPanel all = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
		Border inside = new Border { Width = 176.0, Height = 99.0, CornerRadius = new CornerRadius(3.0), Background = picture == null ? _pal.Card : new ImageBrush(picture) { Stretch = Stretch.UniformToFill } };
		all.Children.Add(new Border { Child = inside, Background = edge, BorderBrush = metal, BorderThickness = new Thickness(1.0), CornerRadius = new CornerRadius(8.0), Padding = new Thickness(5.0), HorizontalAlignment = HorizontalAlignment.Center });
		if (laptop)
		{
			all.Children.Add(new Border { Width = 230.0, Height = 8.0, CornerRadius = new CornerRadius(1.0, 1.0, 7.0, 7.0), Background = metal });
		}
		else
		{
			all.Children.Add(new Border { Width = 40.0, Height = 20.0, Background = metal, HorizontalAlignment = HorizontalAlignment.Center });
			all.Children.Add(new Border { Width = 78.0, Height = 4.0, CornerRadius = new CornerRadius(2.0), Background = metal, HorizontalAlignment = HorizontalAlignment.Center });
		}
		return all;
	}

	internal async void Read()
	{
		try
		{
			(string, string)[] facts = await Task.Run(Facts);
			Put(facts);
		}
		catch (Exception ex)
		{
			Logger.Log("About This PC: " + ex.Message);
		}
	}

	internal static (string, string)[] Facts()
	{
		ISettingsWorld w = SettingsWorld.Current;
		string disk = "";
		try
		{
			DriveInfo d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
			disk = $"{(d.VolumeLabel.Length > 0 ? d.VolumeLabel : "Windows")} ({d.Name[..2]}), {QuickLookFile.Size(d.AvailableFreeSpace)} free of {QuickLookFile.Size(d.TotalSize)}";
		}
		catch
		{
		}
		return new[]
		{
			("Processor", Short(SystemInfo.Processor)), ("Graphics", w.ReadGpu()), ("Memory", SystemInfo.InstalledRam), ("Startup disk", disk),
			("Displays", string.Join("\n", w.ReadMonitors().Select(m => m.ModeText))), ("Windows", PcSettingsWindow.WindowsVersion())
		};
	}

	// "Intel(R) Core(TM) i5-10400F CPU @ 2.90GHz": without the marks.
	internal static string Short(string processor)
	{
		string s = processor.Replace("(R)", "").Replace("(TM)", "").Replace("(r)", "").Replace("(tm)", "").Replace(" CPU", "").Replace(" Processor", "");
		int at = s.IndexOf('@');
		return string.Join(" ", (at > 0 ? s[..at] : s).Split(' ', StringSplitOptions.RemoveEmptyEntries));
	}

	internal void Put((string Name, string Value)[] facts)
	{
		_facts.Children.Clear();
		_facts.RowDefinitions.Clear();
		foreach ((string name, string value) in facts.Where(f => f.Value.Length > 0))
		{
			int row = _facts.RowDefinitions.Count;
			_facts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			TextBlock a = new TextBlock { Text = name, FontSize = 12.5, Foreground = _pal.Ink, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0.0, 0.0, 12.0, 5.0) };
			TextBlock b = new TextBlock { Text = value, FontSize = 12.5, Foreground = _pal.Ink2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0.0, 0.0, 0.0, 5.0) };
			Grid.SetRow(a, row);
			Grid.SetRow(b, row);
			Grid.SetColumn(b, 1);
			_facts.Children.Add(a);
			_facts.Children.Add(b);
		}
	}
}
