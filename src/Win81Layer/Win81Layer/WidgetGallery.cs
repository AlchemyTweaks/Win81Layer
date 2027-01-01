#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Rectangle = System.Drawing.Rectangle;
using Screen = System.Windows.Forms.Screen;

namespace Win81Layer;

// Where cards are chosen, in the style of the cards: the kinds in their groups at the left with a field to look for one, the chosen
// kind in each of its sizes at the right, as it will stand on the desktop. A click puts it there. While this is open the cards come
// in front of the windows, so they can be moved and closed at once.
// Keys: letters look for a kind, Down and Up go through the list, Tab to the sizes, Enter adds, Esc closes.
internal sealed class WidgetGallery : SnapSurface
{
	internal const double WideDip = 744.0, HighDip = 664.0;

	private const double Shrink = 0.8, Side = 236.0;

	private static WidgetGallery? _open;

	private readonly Screen _screen;

	private readonly WidgetTone _tone = WidgetTone.Now();

	private readonly StackPanel _kinds = new StackPanel();

	private readonly Canvas _show = new Canvas();

	private readonly TextBlock _name, _about, _none;

	private readonly TextBox _look;

	private readonly List<(TextBlock Head, string Group)> _heads = new List<(TextBlock, string)>();

	private readonly Brush _body, _strong;

	private WidgetKind _kind = WidgetKind.All[0];

	internal static void Open(Screen on)
	{
		if (_open != null)
		{
			_open.Activate();
			return;
		}
		Widgets.LookForIcons();
		_open = new WidgetGallery(on);
		_open.Come();
	}

	internal WidgetGallery(Screen on) : base("Widgets", activates: true)
	{
		_screen = on;
		AutomationProperties.SetName(this, "Choose widgets");
		FontFamily = _tone.Words;
		// (a shade darker than a card, so the cards stand out on it)
		Color body = _tone.Contrast ? _tone.Body : WidgetTone.Mix(_tone.Body, Colors.Black, _tone.IsDark ? 0.14 : 0.05);
		_body = WidgetTone.B(body);
		_strong = _tone.Tiles && !_tone.Contrast ? WidgetTone.B(HubPalette.UntilContrast(((SolidColorBrush)_tone.Accent).Color, Colors.White, 4.5, darker: true)) : _tone.Accent;
		Background = _body;
		Foreground = _tone.Ink;
		_name = Words("", _tone.Tiles ? 26.0 : 20.0, _tone.Ink, _tone.Tiles ? FontWeights.Normal : FontWeights.SemiBold);
		if (_tone.Tiles)
		{
			_name.FontFamily = _tone.Figures;
		}
		_about = Words("", 13.0, _tone.Ink2);
		_about.TextWrapping = TextWrapping.Wrap;
		_about.Height = 36.0;
		_about.Margin = new Thickness(0.0, 3.0, 0.0, 12.0);
		_none = Words("No widget of that name", 13.0, _tone.Ink2);
		_none.Margin = new Thickness(12.0, 8.0, 12.0, 0.0);
		_none.TextWrapping = TextWrapping.Wrap;
		_look = Writes();
		Content = Build();
		Pick(_kind);
		Deactivated += delegate
		{
			// a click elsewhere ends it, a card of the launcher's own does not
			Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				if (IsVisible && TrayReader.ProcessIdOf(GetForegroundWindow()) != (uint)Environment.ProcessId)
				{
					Close();
				}
			});
		};
		Closed += delegate
		{
			if (_open == this)
			{
				_open = null;
				Widgets.Choose(false);
			}
		};
	}

	private void Come()
	{
		double k = MonitorDpi.ScaleFor(_screen.Bounds);
		Rectangle a = TaskbarWorkArea.Current(_screen) is { IsEmpty: false } free ? free : _screen.WorkingArea;
		int w = Math.Min(a.Width, (int)Math.Round(WideDip * k)), h = Math.Min(a.Height, (int)Math.Round(HighDip * k));
		// cards go to the right first: a little to the left of the middle leaves them in sight
		int x = a.X + Math.Max(0, (int)((a.Width - w) * 0.32)), y = a.Y + (a.Height - h) / 2;
		Widgets.Choose(true);
		ShowAt(new Rectangle(x, y, w, h), k);
		Background = Look.Premium && _tone.Glassy ? WindowGlass.Float(this, ((SolidColorBrush)_body).Color, _tone.Ink2) : _body;
		WindowUtil.ForceForeground(this);
		_look.Focus();
	}

	private TextBlock Words(string text, double size, Brush ink, FontWeight weight) => new TextBlock { Text = text, FontFamily = _tone.Words, FontSize = size, Foreground = ink, FontWeight = weight };

	private TextBlock Words(string text, double size, Brush ink) => Words(text, size, ink, FontWeights.Normal);

	private TextBlock Sign(int glyph, double size, Brush ink) => new TextBlock { Text = ((char)glyph).ToString(), FontFamily = _tone.Symbols, FontSize = size, Foreground = ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

	// The corners of a row, a field and a button of this style.
	private double Row => _tone.Contrast || _tone.Tiles ? 0.0 : _tone.Mac ? 8.0 : _tone.Seven ? 3.0 : 4.0;

	private double Pill(double high) => _tone.Mac && !_tone.Contrast ? high / 2.0 : Row;

	private FrameworkElement Build()
	{
		Grid all = new Grid();
		all.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Side) });
		all.ColumnDefinitions.Add(new ColumnDefinition());
		DockPanel left = new DockPanel();
		TextBlock title = Words("Widgets", _tone.Tiles ? 26.0 : 20.0, _tone.Ink, _tone.Tiles ? FontWeights.Normal : FontWeights.SemiBold);
		title.Margin = new Thickness(22.0, _tone.Tiles ? 10.0 : 16.0, 0.0, 10.0);
		if (_tone.Tiles)
		{
			title.FontFamily = _tone.Figures;
		}
		DockPanel.SetDock(title, Dock.Top);
		left.Children.Add(title);
		FrameworkElement field = Field();
		DockPanel.SetDock(field, Dock.Top);
		left.Children.Add(field);
		foreach (string group in WidgetKind.Groups)
		{
			WidgetKind[] own = WidgetKind.All.Where(k => k.Group == group).ToArray();
			if (own.Length == 0)
			{
				continue;
			}
			TextBlock head = Words(group, _tone.Small, _tone.Ink2, FontWeights.SemiBold);
			head.Margin = new Thickness(10.0, _heads.Count == 0 ? 2.0 : 12.0, 0.0, 4.0);
			_heads.Add((head, group));
			_kinds.Children.Add(head);
			foreach (WidgetKind k in own)
			{
				_kinds.Children.Add(KindButton(k));
			}
		}
		_kinds.Children.Add(_none);
		_kinds.Margin = new Thickness(12.0, 4.0, 12.0, 14.0);
		ScrollViewer list = new ScrollViewer { Content = _kinds, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Template = PcSettingsWindow.HubScrollViewerTemplate };
		list.Resources["Hub.ScrollThumb"] = _tone.Track;
		list.Resources["Hub.ScrollThumbHover"] = _tone.Ink2;
		left.Children.Add(list);
		all.Children.Add(new Border { Background = _tone.Lift, BorderBrush = _tone.Line, BorderThickness = new Thickness(0.0, 0.0, 1.0, 0.0), Child = left });
		DockPanel right = new DockPanel { Margin = new Thickness(26.0, _tone.Tiles ? 10.0 : 16.0, 20.0, 16.0) };
		Grid.SetColumn(right, 1);
		StackPanel top = new StackPanel { Children = { _name, _about } };
		DockPanel.SetDock(top, Dock.Top);
		right.Children.Add(top);
		DockPanel foot = new DockPanel { LastChildFill = false, Margin = new Thickness(0.0, 8.0, 0.0, 0.0) };
		Button done = Flat("Done", Close, strong: true), clear = Flat("Remove all", Widgets.RemoveAll), hold = Flat("", null);
		clear.ToolTip = "Takes every widget off the desktop";
		hold.ToolTip = "Widgets with locked places cannot be dragged";
		done.ToolTip = "Close (Esc)";
		void Say() => hold.Content = Widgets.Locked ? "Unlock places" : "Lock places";
		Say();
		hold.Click += delegate
		{
			Widgets.Lock(!Widgets.Locked);
			Say();
		};
		DockPanel.SetDock(done, Dock.Right);
		hold.Margin = new Thickness(8.0, 0.0, 0.0, 0.0);
		foot.Children.Add(done);
		foot.Children.Add(clear);
		foot.Children.Add(hold);
		DockPanel.SetDock(foot, Dock.Bottom);
		right.Children.Add(foot);
		right.Children.Add(_show);
		all.Children.Add(right);
		return all;
	}

	// ----- looking for one

	private TextBox Writes()
	{
		FrameworkElementFactory inner = new FrameworkElementFactory(typeof(ScrollViewer)) { Name = "PART_ContentHost" };
		TextBox t = new TextBox { Template = new ControlTemplate(typeof(TextBox)) { VisualTree = inner }, Background = Look.HitOnly, BorderThickness = default, Foreground = _tone.Ink, CaretBrush = _tone.Ink, SelectionBrush = _tone.Accent, FontFamily = _tone.Words, FontSize = 13.0, VerticalAlignment = VerticalAlignment.Center, ContextMenu = null, MaxLength = 60, FocusVisualStyle = null };
		AutomationProperties.SetName(t, "Search widgets");
		t.TextChanged += delegate { Find(t.Text); };
		return t;
	}

	private FrameworkElement Field()
	{
		DockPanel d = new DockPanel();
		TextBlock sign = Sign(0xE721, 12.0, _tone.Ink2), hint = Words("Search widgets", 13.0, _tone.Ink2);
		sign.Margin = new Thickness(10.0, 0.0, 8.0, 0.0);
		hint.IsHitTestVisible = false;
		hint.VerticalAlignment = VerticalAlignment.Center;
		hint.Margin = new Thickness(2.0, 0.0, 0.0, 0.0);
		DockPanel.SetDock(sign, Dock.Left);
		d.Children.Add(sign);
		d.Children.Add(new Grid { Children = { hint, _look } });
		Border b = new Border { Height = 30.0, Margin = new Thickness(14.0, 0.0, 14.0, 8.0), CornerRadius = new CornerRadius(Pill(30.0)), Background = _tone.Lift, BorderBrush = _tone.Line, BorderThickness = new Thickness(_tone.Tiles ? 2.0 : 1.0), Child = d, Cursor = Cursors.IBeam };
		_look.TextChanged += delegate { hint.Visibility = _look.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
		_look.GotKeyboardFocus += delegate { b.BorderBrush = _tone.Accent; };
		_look.LostKeyboardFocus += delegate { b.BorderBrush = _tone.Line; };
		b.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
		{
			e.Handled = true;
			_look.Focus();
		};
		return b;
	}

	// Kinds whose name, group or description has every word that was typed, as the beginning of a word. The first one is shown.
	internal void Find(string text)
	{
		string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		WidgetKind? first = null;
		HashSet<string> groups = new HashSet<string>();
		// (a name that fits comes before a word in a description)
		WidgetKind[] fit = WidgetKind.All.Where(k => words.All(w => Has(k.Name + " " + k.Group + " " + k.About, w))).ToArray();
		foreach (RadioButton b in _kinds.Children.OfType<RadioButton>())
		{
			WidgetKind k = (WidgetKind)b.Tag;
			bool on = fit.Contains(k);
			b.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
			if (on)
			{
				groups.Add(k.Group);
			}
		}
		foreach ((TextBlock head, string group) in _heads)
		{
			head.Visibility = groups.Contains(group) ? Visibility.Visible : Visibility.Collapsed;
		}
		_none.Visibility = fit.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
		first = words.Length == 0 ? null : fit.FirstOrDefault(k => words.All(w => Has(k.Name, w))) ?? fit.FirstOrDefault();
		if (first != null && first != _kind)
		{
			Pick(first);
		}
	}

	private static bool Has(string text, string word)
	{
		for (int i = text.IndexOf(word, StringComparison.CurrentCultureIgnoreCase); i >= 0; i = text.IndexOf(word, i + 1, StringComparison.CurrentCultureIgnoreCase))
		{
			if (i == 0 || !char.IsLetterOrDigit(text[i - 1]))
			{
				return true;
			}
		}
		return false;
	}

	// ----- rows and buttons

	private ControlTemplate Plate(double radius, Brush back, Brush over, Brush? on = null, Brush? edge = null, bool grows = false)
	{
		FrameworkElementFactory b = new FrameworkElementFactory(typeof(Border)) { Name = "plate" };
		b.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
		b.SetValue(Border.BackgroundProperty, back);
		b.SetValue(Border.BorderThicknessProperty, new Thickness(grows ? 2.0 : 1.0));
		b.SetValue(Border.BorderBrushProperty, edge ?? Brushes.Transparent);
		FrameworkElementFactory c = new FrameworkElementFactory(typeof(ContentPresenter)) { Name = "inside" };
		c.SetValue(MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
		c.SetValue(HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
		c.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
		b.AppendChild(c);
		ControlTemplate t = new ControlTemplate(typeof(ButtonBase)) { VisualTree = b };
		void When(DependencyProperty what, DependencyProperty set, object value, string part = "plate")
		{
			Trigger g = new Trigger { Property = what, Value = true };
			g.Setters.Add(new Setter(set, value, part));
			t.Triggers.Add(g);
		}
		When(IsMouseOverProperty, Border.BackgroundProperty, over);
		if (on != null)
		{
			When(ToggleButton.IsCheckedProperty, Border.BackgroundProperty, on);
		}
		When(ButtonBase.IsPressedProperty, OpacityProperty, 0.6, "inside");
		When(IsKeyboardFocusedProperty, Border.BorderBrushProperty, _tone.Accent);
		return t;
	}

	private RadioButton KindButton(WidgetKind k)
	{
		WidgetTone own = _tone.For(k, k.Fit("M"));
		StackPanel row = new StackPanel { Orientation = Orientation.Horizontal };
		FrameworkElement sign = _tone.Tiles && !_tone.Contrast
			? new Border { Width = 24.0, Height = 24.0, Background = own.Fill, Margin = new Thickness(0.0, 0.0, 10.0, 0.0), Child = Sign(k.Glyph, 13.0, Brushes.White) }
			: new Grid { Width = 20.0, Margin = new Thickness(0.0, 0.0, 10.0, 0.0), Children = { Sign(k.Glyph, 15.0, _tone.Mac ? own.Sign : _tone.Accent) } };
		row.Children.Add(sign);
		TextBlock name = Words(k.Name, 13.0, _tone.Ink);
		name.VerticalAlignment = VerticalAlignment.Center;
		row.Children.Add(name);
		RadioButton b = new RadioButton { Content = row, Height = _tone.Tiles ? 34.0 : 30.0, Padding = new Thickness(_tone.Tiles ? 5.0 : 9.0, 0.0, 9.0, 0.0), HorizontalContentAlignment = HorizontalAlignment.Left, GroupName = "kind", FocusVisualStyle = null, Tag = k, ToolTip = k.About };
		b.Template = Plate(Row, Look.HitOnly, _tone.Lift, _tone.Lift2);
		AutomationProperties.SetName(b, k.Name);
		b.Checked += delegate { Pick(k); };
		b.GotKeyboardFocus += delegate { b.IsChecked = true; };
		return b;
	}

	private Button Flat(string text, Action? click, bool strong = false)
	{
		Button b = new Button { Content = text, Foreground = strong ? OnStrong : _tone.Ink, FontFamily = _tone.Words, FontSize = 13.0, FontWeight = strong && !_tone.Tiles ? FontWeights.SemiBold : FontWeights.Normal, Height = 32.0, MinWidth = 84.0, Padding = new Thickness(14.0, 0.0, 14.0, 1.0), HorizontalContentAlignment = HorizontalAlignment.Center, FocusVisualStyle = null };
		b.Template = Plate(Pill(32.0), strong ? _strong : _tone.Lift2, strong ? Lighter(_strong) : _tone.Track, edge: _tone.Mac || strong ? null : _tone.Line);
		if (click != null)
		{
			b.Click += delegate { click(); };
		}
		return b;
	}

	private Brush OnStrong => FlyoutPalette.Contrast(((SolidColorBrush)_strong).Color, Colors.White) >= 4.0 ? Brushes.White : WidgetTone.B(WidgetTone.Hex(0x1C140E));

	private static Brush Lighter(Brush b) => WidgetTone.B(WidgetTone.Mix(((SolidColorBrush)b).Color, Colors.White, 0.14));

	internal void Pick(WidgetKind k)
	{
		_kind = k;
		foreach (RadioButton b in _kinds.Children.OfType<RadioButton>())
		{
			b.IsChecked = b.Tag == k;
		}
		_name.Text = k.Name;
		_about.Text = k.About;
		_show.Children.Clear();
		// small and medium above, large below; a bar above its medium card
		double under = 30.0;
		(double across, double down) = k.Bar ? (0.0, Widgets.SizeOf("S", k).H * Shrink + under) : (Widgets.SizeOf("S").W * Shrink + 16.0, 0.0);
		foreach ((string size, string says, double x, double y) in new[] { ("S", "Small", 0.0, 0.0), ("M", "Medium", across, down), ("L", "Large", 0.0, Widgets.SizeOf("S").H * Shrink + under) })
		{
			if (k.Sizes.Contains(size, StringComparison.Ordinal))
			{
				Offer(k, size, says, x, y);
			}
		}
	}

	private void Offer(WidgetKind k, string size, string says, double x, double y)
	{
		(double w, double h) = Widgets.SizeOf(size, k);
		WidgetCard card = Card(k, size, _tone);
		card.LayoutTransform = new ScaleTransform(Shrink, Shrink);
		card.IsHitTestVisible = false;
		string name = "Add " + k.Name + ", " + says.ToLowerInvariant();
		double room = WidgetCard.Shade * Shrink;
		Button b = new Button { Content = card, ToolTip = name + " (Enter)", Cursor = Cursors.Hand, FocusVisualStyle = null, HorizontalContentAlignment = HorizontalAlignment.Left };
		b.Template = Plate(WidgetCard.RadiusFor(card.Tone, h) * Shrink + room * 0.5, Look.HitOnly, _tone.Lift2, grows: true);
		AutomationProperties.SetName(b, name);
		b.Click += delegate
		{
			Widgets.Add(k.Id, size, _screen);
			SetWindowPos(new WindowInteropHelper(this).Handle, -1, 0, 0, 0, 0, 0x13u);
		};
		Canvas.SetLeft(b, x - room - 2.0);
		Canvas.SetTop(b, y - room - 2.0);
		_show.Children.Add(b);
		TextBlock under = Words(says, _tone.Small + 1.0, _tone.Ink2);
		under.Width = w * Shrink;
		under.TextAlignment = TextAlignment.Center;
		Canvas.SetLeft(under, x);
		Canvas.SetTop(under, y + h * Shrink + 8.0);
		_show.Children.Add(under);
	}

	// A card with pretend readings: nothing is asked from the system or the network.
	internal static WidgetCard Card(WidgetKind k, string size, WidgetTone tone)
	{
		(double w, double h) = Widgets.SizeOf(size, k);
		WidgetView v = k.Make();
		v.Item = new WidgetItem { Kind = k.Id, Size = size };
		v.Tone = tone.For(k, size);
		v.Sample = true;
		return new WidgetCard(v.Tone) { Width = w + 2.0 * WidgetCard.Shade, Height = h + 2.0 * WidgetCard.Shade, Child = WidgetFrame.Around(v, k) };
	}

	protected override void OnPreviewKeyDown(KeyEventArgs e)
	{
		if (e.Key == Key.Escape)
		{
			e.Handled = true;
			if (_look.Text.Length > 0)
			{
				_look.Text = "";
				_look.Focus();
			}
			else
			{
				Close();
			}
		}
		else if (_look.IsKeyboardFocusWithin && e.Key is Key.Down or Key.Return)
		{
			e.Handled = true;
			if (e.Key == Key.Return)
			{
				_show.Children.OfType<Button>().FirstOrDefault()?.Focus();
			}
			else
			{
				_kinds.Children.OfType<RadioButton>().FirstOrDefault(b => b.Tag == _kind && b.Visibility == Visibility.Visible)?.Focus();
			}
		}
		base.OnPreviewKeyDown(e);
	}

	// Letters typed anywhere look for a kind.
	protected override void OnPreviewTextInput(TextCompositionEventArgs e)
	{
		if (!_look.IsKeyboardFocusWithin && e.Text.Length > 0 && !char.IsControl(e.Text[0]) && e.Text[0] != ' ')
		{
			e.Handled = true;
			_look.Text = e.Text;
			_look.CaretIndex = _look.Text.Length;
			_look.Focus();
		}
		base.OnPreviewTextInput(e);
	}

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonDown(e);
		if (e.ButtonState == MouseButtonState.Pressed)
		{
			DragMove();
		}
	}

	[System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetForegroundWindow();
}
