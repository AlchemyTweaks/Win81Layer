#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// What a card shows, chosen from a long list: a field to look for it, and the lines with a tick each. Every tick counts at once.
internal sealed class WidgetPick : SmallApp
{
	internal sealed record One(string Id, string Title, string Under);

	// (more lines than these help nobody: the field finds the rest)
	internal const int Most = 60;

	private readonly Func<List<One>> _read;

	private readonly Func<HashSet<string>> _chosen;

	private readonly Action<string, bool> _set;

	private readonly string _cue;

	private List<One>? _all;

	private StackPanel _list = null!;

	private TextBox _box = null!;

	private TextBlock _says = null!;

	private string _typed = "";

	internal WidgetPick(string title, string cue, Func<List<One>> read, Func<HashSet<string>> chosen, Action<string, bool> set, StyleKind? kind = null, bool? glass = null)
		: base("widgetpick", title, "", 420.0, 520.0, 360.0, 320.0, canEnlarge: false, kind, glass)
	{
		(_cue, _read, _chosen, _set) = (cue, read, chosen, set);
		ShowInTaskbar = false;
		Icon = StartLogo.Tinted(Color.FromRgb(0x9A, 0x8C, 0x80), 32);
		Dress();
		Loaded += delegate { _box.Focus(); };
	}

	protected override bool CanShrink => false;

	// One at a time; the list is read away from the window.
	internal static void Open(string title, string cue, Func<List<One>> read, Func<HashSet<string>> chosen, Action<string, bool> set)
	{
		foreach (WidgetPick had in All<WidgetPick>().ToArray())
		{
			had.Close();
		}
		WidgetPick w = new WidgetPick(title, cue, read, chosen, set);
		w.Present();
		System.Windows.Threading.Dispatcher ui = w.Dispatcher;
		System.Threading.Tasks.Task.Run(delegate
		{
			List<One> all;
			try
			{
				all = read();
			}
			catch (Exception ex)
			{
				Logger.Log("Widgets: list to choose from: " + ex.Message);
				all = new List<One>();
			}
			ui.BeginInvoke((Action)delegate { w.Show(all); });
		});
	}

	internal void Show(List<One> all)
	{
		_all = all;
		List();
	}

	protected override void Fill()
	{
		double edge = Mac ? 16.0 : 14.0;
		DockPanel page = new DockPanel { Margin = new Thickness(edge, Mac ? 0.0 : Kind == StyleKind.Windows11 ? 4.0 : 12.0, edge, edge) };
		(Grid field, TextBox box) = Field(_cue, double.NaN);
		(_box, box.Text) = (box, _typed);
		box.TextChanged += delegate
		{
			_typed = box.Text;
			List();
		};
		DockPanel.SetDock(field, Dock.Top);
		page.Children.Add(field);
		StackPanel keys = Row(new AskWindow.Key_(L, "Done", main: true, Close));
		keys.HorizontalAlignment = HorizontalAlignment.Right;
		_says = Text("", 12.0, L.Ink2);
		_says.VerticalAlignment = VerticalAlignment.Center;
		DockPanel foot = new DockPanel { Margin = new Thickness(0.0, 10.0, 0.0, 0.0) };
		DockPanel.SetDock(keys, Dock.Right);
		foot.Children.Add(keys);
		foot.Children.Add(_says);
		DockPanel.SetDock(foot, Dock.Bottom);
		page.Children.Add(foot);
		_list = new StackPanel();
		KeyboardNavigation.SetDirectionalNavigation(_list, KeyboardNavigationMode.Contained);
		page.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Margin = new Thickness(0.0, 10.0, 0.0, 0.0) });
		Host.Children.Add(page);
		List();
	}

	// The words looked for, in any order, in the title or the name; a beginning comes before a middle.
	internal static List<One> Found(List<One> all, string typed, HashSet<string> chosen)
	{
		string[] words = typed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		return all.Where(o => words.All(w => o.Title.Contains(w, StringComparison.CurrentCultureIgnoreCase) || o.Id.Contains(w, StringComparison.OrdinalIgnoreCase)))
			.OrderBy(o => words.Length == 0 ? chosen.Contains(o.Id) ? 0 : 1 : o.Title.StartsWith(words[0], StringComparison.CurrentCultureIgnoreCase) || o.Id.StartsWith(words[0], StringComparison.OrdinalIgnoreCase) ? 0 : 1)
			.ThenBy(o => o.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
	}

	private void List()
	{
		_list.Children.Clear();
		if (_all == null)
		{
			_says.Text = "Reading the list\u2026";
			return;
		}
		HashSet<string> chosen = _chosen();
		List<One> found = Found(_all, _typed, chosen);
		foreach (One o in found.Take(Most))
		{
			_list.Children.Add(Line(o, chosen.Contains(o.Id)));
		}
		Say_(found.Count, chosen.Count);
	}

	private void Say_(int found, int chosen) => _says.Text = found == 0 ? "Nothing has this name" : found > Most ? "The first " + Most + " of " + found : chosen + " chosen";

	private CheckBox Line(One o, bool on)
	{
		double round = Kind switch { StyleKind.Mac => 8.0, StyleKind.Windows11 => 5.0, StyleKind.Windows7 => 3.0, _ => 0.0 };
		FrameworkElementFactory back = new FrameworkElementFactory(typeof(Border)) { Name = "back" };
		back.SetValue(Border.CornerRadiusProperty, new CornerRadius(round));
		back.SetValue(Border.BackgroundProperty, Look.HitOnly);
		back.SetValue(Border.PaddingProperty, new Thickness(8.0, 5.0, 8.0, 5.0));
		FrameworkElementFactory dock = new FrameworkElementFactory(typeof(DockPanel));
		FrameworkElementFactory box = new FrameworkElementFactory(typeof(Border)) { Name = "box" };
		box.SetValue(FrameworkElement.WidthProperty, 16.0);
		box.SetValue(FrameworkElement.HeightProperty, 16.0);
		box.SetValue(FrameworkElement.MarginProperty, new Thickness(0.0, 0.0, 10.0, 0.0));
		box.SetValue(Border.CornerRadiusProperty, new CornerRadius(Math.Min(4.0, round)));
		box.SetValue(Border.BorderThicknessProperty, new Thickness(1.0));
		box.SetValue(Border.BorderBrushProperty, L.Ink2);
		box.SetValue(DockPanel.DockProperty, Dock.Left);
		FrameworkElementFactory tick = new FrameworkElementFactory(typeof(TextBlock)) { Name = "tick" };
		tick.SetValue(TextBlock.TextProperty, "\uE73E");
		tick.SetValue(TextBlock.FontFamilyProperty, PcSettingsWindow.Glyphs);
		tick.SetValue(TextBlock.FontSizeProperty, 11.0);
		tick.SetValue(TextBlock.ForegroundProperty, L.Pal.Rest ? DarkRestPalette.InkOnAccent : Brushes.White);
		tick.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
		tick.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
		tick.SetValue(VisibilityProperty, Visibility.Hidden);
		box.AppendChild(tick);
		dock.AppendChild(box);
		dock.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
		back.AppendChild(dock);
		ControlTemplate t = new ControlTemplate(typeof(CheckBox)) { VisualTree = back };
		Trigger ticked = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
		ticked.Setters.Add(new Setter(Border.BackgroundProperty, L.Accent, "box"));
		ticked.Setters.Add(new Setter(Border.BorderBrushProperty, L.Accent, "box"));
		ticked.Setters.Add(new Setter(VisibilityProperty, Visibility.Visible, "tick"));
		t.Triggers.Add(ticked);
		foreach (DependencyProperty p in new[] { IsMouseOverProperty, IsKeyboardFocusedProperty })
		{
			Trigger over = new Trigger { Property = p, Value = true };
			over.Setters.Add(new Setter(Border.BackgroundProperty, L.SideHover, "back"));
			t.Triggers.Add(over);
		}
		StackPanel two = new StackPanel { Children = { Text(o.Title, 13.0, L.Ink) } };
		if (o.Under.Length > 0)
		{
			two.Children.Add(Text(o.Under, 11.5, L.Ink2));
		}
		CheckBox c = new CheckBox { Template = t, Content = two, IsChecked = on, FocusVisualStyle = null };
		AutomationProperties.SetName(c, o.Title);
		c.Click += delegate
		{
			_set(o.Id, c.IsChecked == true);
			HashSet<string> now = _chosen();
			c.IsChecked = now.Contains(o.Id);   // (the card may have no room for more)
			Say_(Found(_all!, _typed, now).Count, now.Count);
		};
		return c;
	}

	protected override bool Pressed(Key key, bool ctrl, bool shift, bool alt)
	{
		switch (key)
		{
		case Key.Escape:
		case Key.Enter:
			Close();
			return true;
		case Key.Down when _box.IsKeyboardFocused && _list.Children.Count > 0:
			_list.Children[0].Focus();
			return true;
		}
		return false;
	}
}
