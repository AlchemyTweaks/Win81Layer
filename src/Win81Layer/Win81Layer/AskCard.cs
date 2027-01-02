#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Win81Layer;

// A small card at the lower right of the screen that says one thing and never takes the keyboard: the chat in front of it keeps it.
// It goes by itself, once, after the time it was given.
internal sealed class AskCard : Window
{
	private const double Wide = 372.0, Edge = 16.0;

	private readonly FilesLook _l;

	private readonly StackPanel _words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

	private readonly TextBlock _first, _second;

	private readonly StackPanel _keys = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };

	private readonly TranslateTransform _up = new TranslateTransform();

	private readonly Grid _page;

	private readonly DispatcherTimer _end = new DispatcherTimer(DispatcherPriority.Background);

	private bool _over;

	// What happens when it goes without an answer: the time is over, or a newer card takes its place.
	internal Action? Ended;

	internal static AskCard? Shown { get; private set; }

	internal AskCard(FrameworkElement sign, string first, string second, double seconds, StyleKind? kind = null, bool? glass = null)
	{
		_l = new FilesLook(kind ?? ShellStyle.Now, glass ?? WindowGlass.On);
		bool clear = _l.Glass && !_l.Pal.HighContrast;
		Title = first;
		(WindowStyle, ResizeMode, ShowActivated, ShowInTaskbar, Topmost, Focusable, UseLayoutRounding) = (WindowStyle.None, ResizeMode.NoResize, false, false, true, false, true);
		WindowStartupLocation = WindowStartupLocation.Manual;
		FontFamily = _l.Face.FontFamily;
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		Background = clear ? WindowGlass.Tint(((SolidColorBrush)_l.Pal.Page).Color, _l.Pal.Ink2) : _l.Page;
		WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0.0, ResizeBorderThickness = default, GlassFrameThickness = WindowGlass.Frame(clear), CornerRadius = default, UseAeroCaptionButtons = false });
		_first = Line(first, 13.5, _l.Ink, FontWeights.SemiBold);
		_second = Line(second, 12.5, _l.Ink2, FontWeights.Normal);
		_second.Margin = new Thickness(0.0, 2.0, 0.0, 0.0);
		_second.Visibility = second.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		_words.Children.Add(_first);
		_words.Children.Add(_second);
		TextElement_(sign, AskSign.Tone(_l));
		Border plate = new Border { Width = 36.0, Height = 36.0, Child = sign, Background = _l.Mac ? _l.Glassy : _l.Field, BorderBrush = _l.Mac ? _l.Rim : _l.FieldEdge, BorderThickness = new Thickness(1.0), CornerRadius = new CornerRadius(_l.Kind switch { StyleKind.Mac => 18.0, StyleKind.Windows11 => 6.0, StyleKind.Windows7 => 3.0, _ => 0.0 }), Margin = new Thickness(0.0, 0.0, 12.0, 0.0), VerticalAlignment = VerticalAlignment.Top };
		_page = new Grid { Margin = new Thickness(Edge), RenderTransform = _up };
		_page.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		_page.ColumnDefinitions.Add(new ColumnDefinition());
		_page.RowDefinitions.Add(new RowDefinition { MinHeight = 36.0, Height = GridLength.Auto });
		_page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		Grid.SetColumn(_words, 1);
		Grid.SetRow(_keys, 1);
		Grid.SetColumnSpan(_keys, 2);
		_page.Children.Add(plate);
		_page.Children.Add(_words);
		_page.Children.Add(_keys);
		Grid all = new Grid();
		if (_l.Kind != StyleKind.Mac)
		{
			all.Children.Add(new Border { BorderBrush = _l.Pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = new CornerRadius(_l.Kind == StyleKind.Windows11 ? 8.0 : 0.0), IsHitTestVisible = false });
		}
		all.Children.Add(_page);
		Content = all;
		_end.Interval = TimeSpan.FromSeconds(seconds);
		_end.Tick += delegate { End(); };
		SourceInitialized += delegate
		{
			nint h = new WindowInteropHelper(this).Handle;
			RenderDevice.Follow(this);
			Look.RoundWindow(h);
			SetWindowLongPtrW(h, -20, GetWindowLongPtrW(h, -20) | 0x08000000 | 0x80);   // (never active, not among the windows)
			if (clear)
			{
				WindowGlass.Put(h, _l.Dark);
				ContentRendered += delegate { WindowGlass.LooksActive(h); };
			}
		};
		Closed += delegate
		{
			_over = true;
			_end.Stop();
			if (Shown == this)
			{
				Shown = null;
			}
		};
	}

	private TextBlock Line(string s, double size, Brush ink, FontWeight weight) => new TextBlock { Text = s, FontSize = size, FontWeight = weight, Foreground = ink, TextWrapping = TextWrapping.Wrap };

	private static void TextElement_(FrameworkElement sign, Brush ink) => System.Windows.Documents.TextElement.SetForeground(sign, ink);

	internal FilesLook L => _l;

	internal void Keys(params (string Word, bool Main, Action Act)[] keys)
	{
		_keys.Children.Clear();
		// (on a Mac the answer that is meant stands at the right, in Windows at the left)
		foreach ((string word, bool main, Action act) in _l.Mac ? keys.OrderBy(k => k.Main) : keys.OrderByDescending(k => k.Main))
		{
			_keys.Children.Add(new AskWindow.Key_(_l, word, main, act) { Focusable = false, ToolTip = word, Margin = new Thickness(_keys.Children.Count == 0 ? 0.0 : 8.0, 12.0, 0.0, 0.0) });
		}
		Fit();
	}

	internal void Says(string first, string second)
	{
		Title = _first.Text = first;
		_second.Text = second;
		_second.Visibility = second.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		Fit();
		Tell();
	}

	private void Fit()
	{
		Width = Wide;
		FrameworkElement all = (FrameworkElement)Content;
		all.Measure(new Size(Wide, double.PositiveInfinity));
		double high = Math.Ceiling(all.DesiredSize.Height);
		if (IsVisible)
		{
			Top += Height - high;   // (its lower edge stays where it is)
		}
		Height = high;
	}

	internal void Present()
	{
		Shown?.End();
		Shown = this;
		if (Height is double.NaN)
		{
			Fit();
		}
		double k = 1.0;
		if (SettingsStore.ReadOnlyDiagnostics && !VmDiagnostics.Running && SmallApp.QaScreen == null)
		{
			(Left, Top) = (-6000.0, -6000.0);   // (a test never puts anything on the screen of the user)
		}
		else
		{
			(System.Drawing.Rectangle s, k) = SmallApp.UnderPointer;
			(Left, Top) = Place(s, k, Width, Height);
			System.Drawing.Rectangle cards = NoticesSurface.Taken(System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position));
			if (!cards.IsEmpty && cards.Bottom > Top * k)
			{
				Left = Math.Round(cards.Left / k - Width - 10.0);   // (beside the notifications that stand there already)
			}
		}
		bool moves = Motion.Enabled;
		if (moves)
		{
			_page.Opacity = 0.0;
			_up.Y = 10.0;
		}
		SmallApp.ShowAt(this, k);
		_end.Start();
		Tell();
		if (moves)
		{
			Spring in_ = new Spring(10.0, 0.30, 1.0, 0.05) { Target = 0.0 };
			Frames.Run(dt =>
			{
				bool more = in_.Step(dt) && !_over;
				_up.Y = in_.Value;
				_page.Opacity = Math.Clamp(1.0 - in_.Value / 10.0, 0.0, 1.0);
				return more;
			});
		}
	}

	// At the lower right of the screen the pointer is on, above the bar.
	internal static (double Left, double Top) Place(System.Drawing.Rectangle work, double scale, double width, double height) => (Math.Round(work.Right / scale - width - 16.0), Math.Round(work.Bottom / scale - height - 16.0));

	// For screen readers, which hear of it although the keyboard is elsewhere.
	private void Tell()
	{
		AutomationProperties.SetLiveSetting(_first, AutomationLiveSetting.Polite);
		if (IsVisible && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
		{
			UIElementAutomationPeer.CreatePeerForElement(_first)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
		}
	}

	// It goes; what was to happen at its end happens now, once.
	internal void End()
	{
		if (_over)
		{
			return;
		}
		Action? ended = Ended;
		Ended = null;
		Close();
		ended?.Invoke();
	}

	internal string QaText => _first.Text + "|" + _second.Text + "|" + string.Join(",", _keys.Children.OfType<AskWindow.Key_>().Select(AutomationProperties.GetName));

	internal void QaPress(string word) => _keys.Children.OfType<AskWindow.Key_>().First(k => AutomationProperties.GetName(k) == word).Press();

	internal void QaTimeOver() => End();

	[DllImport("user32.dll")]
	private static extern nint GetWindowLongPtrW(nint window, int index);

	[DllImport("user32.dll")]
	private static extern nint SetWindowLongPtrW(nint window, int index, nint value);
}
