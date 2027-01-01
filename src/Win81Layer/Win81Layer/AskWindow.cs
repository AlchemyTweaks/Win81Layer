#nullable enable

using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// A question, a message, or a line to type, in the style of the preset. Only the window it belongs to waits for the answer; the
// bars and the other windows go on.
internal sealed class AskWindow : SmallApp
{
	private readonly string _text, _yes, _first;

	private readonly string? _no, _cue;

	private readonly int _select;

	private readonly bool _secret, _careful;

	private string? _typed;

	private TextBox? _box;

	private PasswordBox? _hidden;

	private Key_ _main = null!;

	internal bool Yes { get; private set; }

	internal string Typed => _typed ?? "";

	// cue: what to type (null = nothing is typed); no: the other button (null = there is only one).
	// careful: Enter means no, and the other answer has to be chosen.
	internal AskWindow(string title, string text, string yes, string? no, string? cue = null, string first = "", int select = -1, bool secret = false, StyleKind? kind = null, bool? glass = null, bool careful = false)
		: base("ask", title, "", 420.0, 160.0, 420.0, 120.0, canEnlarge: false, kind, glass)
	{
		(_text, _yes, _no, _cue, _first, _select, _secret, _careful) = (text, yes, no, cue, first, select, secret, careful && no != null);
		ShowInTaskbar = false;
		Icon = StartLogo.Tinted(Color.FromRgb(0x9A, 0x8C, 0x80), 32);
		Dress();
		FrameworkElement page = (FrameworkElement)Host.Children[0];
		page.Measure(new Size(Width, double.PositiveInfinity));
		MinHeight = Height = Math.Min(Caption + Math.Ceiling(page.DesiredSize.Height), 640.0);
		Loaded += delegate { BackToWork(); };
	}

	private double Caption => Kind switch { StyleKind.Mac => 52.0, StyleKind.Windows11 => 48.0, _ => 30.0 };

	protected override bool CanShrink => false;

	protected override void Fill()
	{
		double edge = Mac ? 20.0 : 18.0;
		StackPanel page = new StackPanel { Margin = new Thickness(edge, Mac ? 2.0 : Kind == StyleKind.Windows11 ? 8.0 : 16.0, edge, edge), VerticalAlignment = VerticalAlignment.Top };
		if (_text.Length > 0)
		{
			TextBlock t = Text(_text, 13.0, L.Ink);
			(t.TextWrapping, t.TextTrimming, t.LineHeight) = (TextWrapping.Wrap, TextTrimming.None, 19.0);
			// (a very long reason of Windows is read by scrolling, the buttons stay in sight)
			page.Children.Add(new ScrollViewer { Content = t, MaxHeight = 420.0, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
		}
		if (_cue != null)
		{
			(Grid field, TextBox box) = Field(_cue, double.NaN, lens: false);
			field.Margin = new Thickness(0.0, _text.Length > 0 ? 10.0 : 0.0, 0.0, 0.0);
			(string was, _box, _hidden) = (_typed ?? _first, box, null);
			if (_secret)
			{
				_hidden = new PasswordBox { Background = Brushes.Transparent, BorderThickness = default, Foreground = L.Ink, CaretBrush = L.Ink, SelectionBrush = L.Accent, MinHeight = 0.0, FontSize = 13.0, Padding = default, Margin = box.Margin, VerticalAlignment = VerticalAlignment.Center, MaxLength = 400, Password = was };
				AutomationProperties.SetName(_hidden, _cue);
				_hidden.PasswordChanged += delegate { _typed = _hidden.Password; };
				(field.Children[field.Children.IndexOf(box)], box.Visibility) = (_hidden, Visibility.Collapsed);
				((UIElement)field.Children[^1]).Visibility = Visibility.Collapsed;
			}
			else
			{
				box.Text = was;
				box.TextChanged += delegate { _typed = box.Text; };
			}
			_typed = was;
			page.Children.Add(field);
		}
		StackPanel keys = Row();
		(keys.HorizontalAlignment, keys.Margin) = (HorizontalAlignment.Right, new Thickness(0.0, 18.0, 0.0, 0.0));
		Key_ say = new Key_(L, _yes, main: !_careful, delegate { Done(true); });
		Key_? not = _no == null ? null : new Key_(L, _no, main: _careful, delegate { Done(false); });
		(_main, Key_? other) = _careful ? (not!, say) : (say, not);
		// (on a Mac the answer that is meant stands at the right, in Windows at the left of the two)
		foreach (Key_ k in new[] { Mac ? other : _main, Mac ? _main : other }.OfType<Key_>())
		{
			k.Margin = new Thickness(keys.Children.Count == 0 ? 0.0 : 8.0, 0.0, 0.0, 0.0);
			keys.Children.Add(k);
		}
		page.Children.Add(keys);
		Host.Children.Add(page);
	}

	protected override void BackToWork()
	{
		if (_secret)
		{
			_hidden?.Focus();
		}
		else if (_box != null)
		{
			_box.Focus();
			_box.Select(0, _select < 0 ? _box.Text.Length : Math.Min(_select, _box.Text.Length));
		}
		else
		{
			_main.Focus();
		}
	}

	protected override bool Pressed(Key key, bool ctrl, bool shift, bool alt)
	{
		switch (key)
		{
		case Key.Enter when !alt:
			(Keyboard.FocusedElement as Key_ ?? _main).Press();
			return true;
		case Key.Escape:
			Done(false);
			return true;
		case Key.C when ctrl && _box == null && _hidden == null:   // (as in every message of Windows)
			CopyText(Title + Environment.NewLine + Environment.NewLine + _text);
			return true;
		}
		return false;
	}

	private static void CopyText(string text)
	{
		try
		{
			Clipboard.SetText(text);
		}
		catch (Exception ex)
		{
			Logger.Log("Ask copy: " + ex.Message);
		}
	}

	private void Done(bool yes)
	{
		Yes = yes;
		Close();
	}

	internal void QaPress(bool yes) => Done(yes);

	internal void QaType(string text) => _box!.Text = text;

	internal FrameworkElement QaMain => _main;

	// ----- asking

	internal static bool Ask(string title, string text, string yes, string no = "Cancel", Window? owner = null, bool careful = false) => Run(() => new AskWindow(title, text, yes, no, careful: careful), owner)?.Yes == true;

	// From any thread: a copy that could not be made tells it from its own.
	internal static void Tell(string title, string text, Window? owner = null)
	{
		if (Application.Current?.Dispatcher is not { HasShutdownStarted: false } d)
		{
			return;
		}
		if (!d.CheckAccess())
		{
			d.BeginInvoke((Action)(() => Tell(title, text, owner)));
			return;
		}
		if (Run(() => new AskWindow(title, text, "OK", null), owner) == null)
		{
			MessageBox.Show(text, title, MessageBoxButton.OK, MessageBoxImage.Information);
		}
	}

	internal static string? Type(string title, string text, string cue, string first, int select = -1, bool secret = false) => Run(() => new AskWindow(title, text, "OK", "Cancel", cue, first, select, secret), null) is { Yes: true } w ? w.Typed : null;

	private static AskWindow? Run(Func<AskWindow> make, Window? owner)
	{
		AskWindow w;
		nint behind = 0;
		DispatcherFrame wait = new DispatcherFrame();
		try
		{
			owner ??= Application.Current?.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive && x.IsVisible);
			w = make();
			if (owner is { IsVisible: true })
			{
				w.Owner = owner;
				behind = new WindowInteropHelper(owner).Handle;
				EnableWindow(behind, false);
			}
			w.Closing += delegate { EnableWindow(behind, true); };   // (before it goes, so that Windows gives the keyboard back to it)
			w.Closed += delegate { wait.Continue = false; };
			w.Present();
		}
		catch (Exception ex)
		{
			EnableWindow(behind, true);
			Logger.Log("Ask: " + ex.Message);
			return null;
		}
		Dispatcher.PushFrame(wait);
		return w;
	}

	[DllImport("user32.dll")]
	private static extern bool EnableWindow(nint window, bool on);

	// ----- its buttons

	internal sealed class Key_ : Button
	{
		private readonly FilesLook _l;

		private readonly bool _main;

		private readonly OneLine _word;

		private readonly Pen? _edge;

		private readonly Action _act;

		internal Key_(FilesLook l, string word, bool main, Action act)
		{
			(_l, _main, _act, OverridesDefaultStyle, Style, FocusVisualStyle, SnapsToDevicePixels) = (l, main, act, true, null, null, true);
			_word = new OneLine(word, l.Face, 13.0, main ? l.Pal.Rest ? DarkRestPalette.InkOnAccent : Brushes.White : l.Ink, 1.0);
			Height = l.Kind switch { StyleKind.Mac => 30.0, StyleKind.Windows11 => 32.0, _ => 28.0 };
			Width = Math.Max(92.0, Math.Ceiling(_word.Width) + 32.0);
			_edge = main ? null : new Pen(l.FieldEdge, 1.0);
			AutomationProperties.SetName(this, word);
			Click += delegate { act(); };
		}

		internal void Press() => _act();

		protected override Size MeasureOverride(Size available) => new Size(Width, Height);

		protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
		{
			base.OnPropertyChanged(e);
			if (e.Property == IsMouseOverProperty || e.Property == IsPressedProperty || e.Property == IsKeyboardFocusedProperty)
			{
				InvalidateVisual();
			}
		}

		protected override void OnRender(DrawingContext dc)
		{
			double w = ActualWidth, h = ActualHeight, r = _l.Kind switch { StyleKind.Mac => h / 2.0, StyleKind.Windows11 => 5.0, StyleKind.Windows7 => 3.0, _ => 0.0 };
			Rect at = new Rect(0.5, 0.5, w - 1.0, h - 1.0);
			dc.DrawRoundedRectangle(_main ? _l.Pal.ToggleOn : _l.Field, _edge, at, r, r);
			if (IsMouseOver || IsPressed)
			{
				dc.DrawRoundedRectangle(_main ? new SolidColorBrush(Color.FromArgb(IsPressed ? (byte)0x30 : (byte)0x18, 0, 0, 0)) : _l.SideHover, null, at, r, r);
			}
			if (IsKeyboardFocused && InputManager.Current.MostRecentInputDevice is KeyboardDevice)
			{
				dc.DrawRoundedRectangle(null, new Pen(_l.Ink2, 1.0), new Rect(3.5, 3.5, w - 7.0, h - 7.0), Math.Max(0.0, r - 3.0), Math.Max(0.0, r - 3.0));
			}
			_word.Draw(dc, Math.Round((w - _word.Width) / 2.0), Math.Round((h - _word.Height) / 2.0));
		}
	}
}
