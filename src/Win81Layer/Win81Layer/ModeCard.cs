#nullable enable

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Win81Layer;

// The word of a mode: a small card that comes out of the middle of the upper edge, says what begins or ends, and goes. It
// never takes the keyboard, and stays for as long as the mouse is on it.
internal sealed class ModeCard : Window
{
	private static ModeCard? _one;

	private readonly RimBorder _card;

	private readonly TextBlock _glyph = new TextBlock { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 17.0, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

	private readonly Ellipse _disc = new Ellipse { Width = 34.0, Height = 34.0 };

	private readonly TextBlock _title = new TextBlock { FontSize = 13.5, FontWeight = FontWeights.SemiBold };

	private readonly TextBlock _text = new TextBlock { FontSize = 12.5, Margin = new Thickness(0.0, 1.0, 0.0, 0.0) };

	private readonly StackPanel _buttons = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18.0, 0.0, 0.0, 0.0) };

	private readonly DispatcherTimer _hide = new DispatcherTimer();

	private bool _leaving;

	private ModeCard()
	{
		Title = "Mode";
		WindowStyle = WindowStyle.None;
		ResizeMode = ResizeMode.NoResize;
		ShowInTaskbar = false;
		Topmost = true;
		ShowActivated = false;
		AllowsTransparency = true;
		Background = Brushes.Transparent;
		Focusable = false;
		SizeToContent = SizeToContent.WidthAndHeight;
		UseLayoutRounding = true;
		FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
		Grid sign = new Grid { Width = 34.0, Height = 34.0, VerticalAlignment = VerticalAlignment.Center, Children = { _disc, _glyph } };
		StackPanel words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12.0, 0.0, 0.0, 1.0), MinWidth = 96.0, Children = { _title, _text } };
		StackPanel row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Children = { sign, words, _buttons } };
		_card = new RimBorder { BorderBrush = Look.Rim, BorderThickness = new Thickness(1.0), Padding = new Thickness(11.0, 9.0, 14.0, 9.0), Child = row };
		Content = _card;
		SourceInitialized += delegate
		{
			nint h = new WindowInteropHelper(this).Handle;
			SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000080);   // never active, not in Alt+Tab
		};
		_hide.Tick += delegate
		{
			if (IsMouseOver)
			{
				_hide.Interval = TimeSpan.FromMilliseconds(900.0);
				return;
			}
			_hide.Stop();
			Leave();
		};
	}

	internal static void Say(WorkModes.Word w, int ms)
	{
		if (SettingsStore.ReadOnlyDiagnostics || Slipstream.Playing || WorkModes.Get("quietly") == "1" && !w.Later && !w.Skip)
		{
			return;
		}
		try
		{
			_one ??= new ModeCard();
			_one.Put(w);
			_one.Come(ms);
		}
		catch (Exception ex)
		{
			Logger.Log("Mode card: " + ex.Message);
		}
	}

	internal static void Ring() => SoundSets.Ring();

	private void Put(WorkModes.Word w)
	{
		bool rest = DarkRest.Visuals;
		Brush ink = rest ? DarkRestPalette.Ink : Brushes.White;
		bool round = ShellStyle.Now is StyleKind.Mac or StyleKind.Windows11 && Look.Premium;
		_card.CornerRadius = round ? new CornerRadius(27.0) : Look.PanelRadius;
		_card.Background = OsdWindow.CardBackground();
		_disc.Fill = Look.Lift3;
		_disc.Visibility = round ? Visibility.Visible : Visibility.Hidden;
		_glyph.Text = w.Glyph.ToString();
		_title.Text = w.Title;
		_text.Text = w.Text;
		_text.Visibility = w.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		_glyph.Foreground = _title.Foreground = _text.Foreground = ink;
		_text.Opacity = 0.72;
		_buttons.Children.Clear();
		if (w.Later)
		{
			_buttons.Children.Add(Pill("Not yet", ink, round, delegate { WorkModes.More(15); }));
		}
		if (w.Skip)
		{
			_buttons.Children.Add(Pill("Skip", ink, round, delegate { WorkModes.Turn(byHand: true); }));
		}
		if (w.End)
		{
			_buttons.Children.Add(Pill("End", ink, round, delegate { WorkModes.End(); }));
		}
		_buttons.Visibility = _buttons.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
		AutomationProperties.SetName(this, w.Title + (w.Text.Length > 0 ? ", " + w.Text : ""));
	}

	private Border Pill(string word, Brush ink, bool round, Action click)
	{
		Border b = new Border
		{
			Background = Look.Lift2,
			CornerRadius = round ? new CornerRadius(14.0) : Look.SmallRadius,
			Height = 28.0,
			Padding = new Thickness(13.0, 0.0, 13.0, 1.0),
			Margin = new Thickness(_buttons.Children.Count > 0 ? 6.0 : 0.0, 0.0, 0.0, 0.0),
			Child = new TextBlock { Text = word, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = ink, VerticalAlignment = VerticalAlignment.Center }
		};
		AutomationProperties.SetName(b, word);
		b.MouseEnter += delegate { b.Background = Look.Lift3; };
		b.MouseLeave += delegate { b.Background = Look.Lift2; };
		b.MouseLeftButtonUp += delegate(object _, System.Windows.Input.MouseButtonEventArgs e)
		{
			e.Handled = true;
			_hide.Stop();
			Leave();
			click();
		};
		return b;
	}

	private void Come(int ms)
	{
		bool opening = !IsVisible;
		if (opening)
		{
			Opacity = 0.0;
		}
		Show();
		UpdateLayout();
		Screen screen = Screen.FromPoint(System.Windows.Forms.Cursor.Position);
		if (PresentationSource.FromVisual(this)?.CompositionTarget is CompositionTarget target)
		{
			double sx = target.TransformToDevice.M11, sy = target.TransformToDevice.M22;
			bool below = TaskbarWindow.TwoBars(SettingsStore.FastSnapshot) || SettingsStore.FastSnapshot is { TaskbarEnabled: true, TaskbarPosition: "Top" };
			Left = Math.Round((screen.Bounds.Left + screen.Bounds.Width / 2.0) / sx - ActualWidth / 2.0);
			Top = below ? Math.Max(screen.WorkingArea.Top / sy, screen.Bounds.Top / sy + TaskbarWindow.MenuHeight) + 8.0 : screen.Bounds.Top / sy + 14.0;
			_card.TakeGlass(new System.Drawing.Rectangle((int)Math.Round(Left * sx), (int)Math.Round(Top * sy), (int)Math.Round(_card.ActualWidth * sx), (int)Math.Round(_card.ActualHeight * sy)));
		}
		_leaving = false;
		_hide.Stop();
		_hide.Interval = TimeSpan.FromMilliseconds(Math.Clamp(ms, 800, 70000));
		_hide.Start();
		if (Bloom.On)
		{
			Opacity = 1.0;
			if (opening || Bloom.Going(_card))
			{
				Bloom.Open(_card, new Point(_card.ActualWidth / 2.0, -14.0), 0.72, 0.38, 0.74);
			}
			return;
		}
		BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1.0, Motion.Dur(Motion.Tok.FadeInShort)));
	}

	private void Leave()
	{
		_leaving = true;
		void Gone()
		{
			if (_leaving)
			{
				Hide();
			}
		}
		if (Bloom.On)
		{
			Bloom.Close(_card, Gone, 0.8);
			return;
		}
		System.Windows.Media.Animation.DoubleAnimation a = new System.Windows.Media.Animation.DoubleAnimation(0.0, Motion.Dur(Motion.Tok.FadeOutLong));
		a.Completed += delegate { Gone(); };
		BeginAnimation(OpacityProperty, a);
	}

	internal static (Window Of, Action Open, Action Close) QaPace(WorkModes.Word w)
	{
		ModeCard c = new ModeCard();
		c.Put(w);
		return (c, () => c.Come(60000), c.Leave);
	}

	// Offscreen, for the pictures.
	internal static FrameworkElement QaCard(WorkModes.Word w)
	{
		ModeCard c = new ModeCard();
		c.Put(w);
		c.Content = null;
		c._card.Measure(new Size(700.0, 200.0));
		c._card.Arrange(new Rect(c._card.DesiredSize));
		c._card.UpdateLayout();
		return c._card;
	}

	[DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint w, int what);

	[DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint w, int what, int value);
}
