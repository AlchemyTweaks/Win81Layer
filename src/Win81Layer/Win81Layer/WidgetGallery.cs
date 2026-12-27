#nullable enable

using System;
using System.Collections.Generic;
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

// Where cards are chosen: the kinds on the left, the chosen one in its three sizes on the right. A click puts it on the
// desktop. While this is open the cards come in front of the windows, so they can be moved and closed at once.
internal sealed class WidgetGallery : SnapSurface
{
	internal const double WideDip = 716.0, HighDip = 616.0;

	private const double Shrink = 0.8;

	private static WidgetGallery? _open;

	private readonly Screen _screen;

	private readonly StackPanel _kinds = new StackPanel();

	private readonly Grid _show = new Grid();

	private readonly TextBlock _name = new TextBlock { FontSize = 20.0, FontWeight = FontWeights.SemiBold, Foreground = Ink }, _about = new TextBlock { FontSize = 13.0, Foreground = Ink2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0.0, 3.0, 0.0, 14.0) };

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
		int w = (int)Math.Round(WideDip * k), h = Math.Min(a.Height, (int)Math.Round(HighDip * k));
		// cards go to the right first: a little to the left of the middle leaves them in sight
		int x = a.X + Math.Max(0, (int)((a.Width - w) * 0.32)), y = a.Y + (a.Height - h) / 2;
		Widgets.Choose(true);
		ShowAt(new Rectangle(x, y, w, h), k);
		WindowUtil.ForceForeground(this);
		(_kinds.Children[0] as UIElement)?.Focus();
	}

	private FrameworkElement Build()
	{
		Grid all = new Grid();
		all.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(196.0) });
		all.ColumnDefinitions.Add(new ColumnDefinition());
		foreach (WidgetKind k in WidgetKind.All)
		{
			_kinds.Children.Add(KindButton(k));
		}
		StackPanel left = new StackPanel { Margin = new Thickness(12.0, 16.0, 8.0, 16.0) };
		left.Children.Add(new TextBlock { Text = "Widgets", FontSize = 20.0, FontWeight = FontWeights.SemiBold, Foreground = Ink, Margin = new Thickness(12.0, 0.0, 0.0, 12.0) });
		left.Children.Add(_kinds);
		all.Children.Add(left);
		DockPanel right = new DockPanel { Margin = new Thickness(20.0, 18.0, 20.0, 16.0) };
		Grid.SetColumn(right, 1);
		StackPanel head = new StackPanel();
		head.Children.Add(_name);
		head.Children.Add(_about);
		DockPanel.SetDock(head, Dock.Top);
		right.Children.Add(head);
		DockPanel foot = new DockPanel { LastChildFill = false, Margin = new Thickness(0.0, 10.0, 0.0, 0.0) };
		Button done = Flat("Done", Close, strong: true), clear = Flat("Remove all", Widgets.RemoveAll), hold = Flat("", null);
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

	private static readonly Brush Over = WidgetTone.B(Color.FromArgb(0x18, 0xFF, 0xF1, 0xE2)), Chosen = WidgetTone.B(Color.FromArgb(0x26, 0xFF, 0xF1, 0xE2));

	private static ControlTemplate Plate(double radius, Brush back)
	{
		FrameworkElementFactory b = new FrameworkElementFactory(typeof(Border)) { Name = "plate" };
		b.SetValue(Border.CornerRadiusProperty, new CornerRadius(Look.Premium ? radius : 0.0));
		b.SetValue(Border.BackgroundProperty, back);
		b.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));
		b.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
		FrameworkElementFactory c = new FrameworkElementFactory(typeof(ContentPresenter));
		c.SetValue(MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
		c.SetValue(HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
		c.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
		b.AppendChild(c);
		ControlTemplate t = new ControlTemplate(typeof(ButtonBase)) { VisualTree = b };
		Trigger over = new Trigger { Property = IsMouseOverProperty, Value = true };
		over.Setters.Add(new Setter(Border.BackgroundProperty, Over, "plate"));
		Trigger on = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
		on.Setters.Add(new Setter(Border.BackgroundProperty, Chosen, "plate"));
		Trigger keys = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
		keys.Setters.Add(new Setter(Border.BorderBrushProperty, DarkRestPalette.AccentInk, "plate"));
		t.Triggers.Add(over);
		if (back == Brushes.Transparent)
		{
			t.Triggers.Add(on);
		}
		t.Triggers.Add(keys);
		return t;
	}

	private RadioButton KindButton(WidgetKind k)
	{
		StackPanel row = new StackPanel { Orientation = Orientation.Horizontal };
		row.Children.Add(new TextBlock { Text = ((char)k.Glyph).ToString(), FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 16.0, Foreground = DarkRestPalette.AccentInk, Width = 30.0, VerticalAlignment = VerticalAlignment.Center });
		row.Children.Add(new TextBlock { Text = k.Name, FontSize = 14.0, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center });
		RadioButton b = new RadioButton { Template = new ControlTemplate(typeof(RadioButton)) { VisualTree = null }, Content = row, Height = 34.0, Padding = new Thickness(10.0, 0.0, 10.0, 0.0), HorizontalContentAlignment = HorizontalAlignment.Left, GroupName = "kind", FocusVisualStyle = null, Tag = k };
		b.Template = Plate(9.0, Brushes.Transparent);
		AutomationProperties.SetName(b, k.Name);
		b.Checked += delegate { Pick(k); };
		b.GotKeyboardFocus += delegate { b.IsChecked = true; };
		return b;
	}

	private static Button Flat(string text, Action? click, bool strong = false)
	{
		Button b = new Button { Content = text, Foreground = strong ? DarkRestPalette.AccentInk : Ink, FontSize = 13.0, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, Height = 34.0, MinWidth = 84.0, Padding = new Thickness(14.0, 0.0, 14.0, 1.0), HorizontalContentAlignment = HorizontalAlignment.Center, FocusVisualStyle = null, Template = Plate(17.0, Chosen) };
		if (click != null)
		{
			b.Click += delegate { click(); };
		}
		return b;
	}

	internal void Pick(WidgetKind k)
	{
		_kind = k;
		foreach (RadioButton b in _kinds.Children)
		{
			b.IsChecked = b.Tag == k;
		}
		_name.Text = k.Name;
		_about.Text = k.About;
		_show.Children.Clear();
		// small and medium above, large below
		(double across, double down) = k.Bar ? (0.0, Widgets.SizeOf("S", k).H + 2.0 * Widgets.Gap) : (2.0 * Widgets.Unit, 0.0);
		foreach ((string size, double x, double y) in new[] { ("S", 0.0, 0.0), ("M", across, down), ("L", 0.0, 2.0 * Widgets.Unit) })
		{
			if (k.Sizes.Contains(size, StringComparison.Ordinal))
			{
				_show.Children.Add(Offer(k, size, x * Shrink, y * Shrink));
			}
		}
	}

	private Button Offer(WidgetKind k, string size, double x, double y)
	{
		(double w, double h) = Widgets.SizeOf(size, k);
		WidgetTone tone = WidgetTone.Now();
		WidgetView v = k.Make();
		v.Item = new WidgetItem { Kind = k.Id, Size = size };
		v.Tone = tone;
		v.Sample = true;
		FrameworkElement body = v.Build();
		v.Refresh();
		WidgetCard card = new WidgetCard(tone) { Width = w + 2.0 * WidgetCard.Shade, Height = h + 2.0 * WidgetCard.Shade, Child = body, LayoutTransform = new ScaleTransform(Shrink, Shrink), IsHitTestVisible = false };
		string says = "Add " + k.Name.ToLowerInvariant() + ", " + (size switch { "S" => "small", "M" => "medium", _ => "large" });
		Button b = new Button { Content = card, ToolTip = says, Cursor = Cursors.Hand, FocusVisualStyle = null, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(x - WidgetCard.Shade * Shrink, y - WidgetCard.Shade * Shrink, 0.0, 0.0), Background = Look.HitOnly };
		b.Template = Plate(WidgetCard.RadiusFor(h), Look.HitOnly);
		AutomationProperties.SetName(b, says);
		b.Click += delegate
		{
			Widgets.Add(k.Id, size, _screen);
			SetWindowPos(new WindowInteropHelper(this).Handle, -1, 0, 0, 0, 0, 0x13u);
		};
		return b;
	}

	protected override void OnPreviewKeyDown(KeyEventArgs e)
	{
		if (e.Key == Key.Escape)
		{
			e.Handled = true;
			Close();
		}
		base.OnPreviewKeyDown(e);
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
