#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Win81Layer;

// Everything that is known of the chosen row, in a card beside the list (or below it, when the window is narrow).
internal sealed class AutoPane : Border
{
	internal sealed record Act(int Glyph, string Name, string Tip, Action Do, bool On = true);

	private readonly ActivityWindow _w;

	private readonly HubPalette _pal;

	private readonly Image _icon;

	private readonly TextBlock _name, _what;

	private readonly StackPanel _body = new StackPanel { Margin = new Thickness(16.0, 0.0, 14.0, 12.0) };

	private readonly WrapPanel _acts = new WrapPanel { Margin = new Thickness(8.0, 6.0, 8.0, 8.0) };

	private readonly ScrollViewer _scroll;

	private readonly Spring _in = new Spring(1.0, 0.3, 1.0, 0.004);

	private readonly TranslateTransform _from = new TranslateTransform();

	private readonly Func<double, bool> _step;

	private string _shown = "";

	internal Func<string, string>? Sum;    // the check sum of a file, worked out when it is asked for

	internal Action? Closed;

	internal bool Below;

	internal AutoPane(ActivityWindow w)
	{
		_w = w;
		_pal = w.Palette;
		_step = Step;
		Background = _pal.Card;
		BorderBrush = _pal.CardBorder;
		BorderThickness = new Thickness(1.0);
		CornerRadius = ShellStyle.Now == StyleKind.Windows81 ? default : Look.Round(12.0);
		RenderTransform = _from;
		DockPanel all = new DockPanel();
		Grid top = new Grid { Margin = new Thickness(16.0, 14.0, 8.0, 10.0) };
		top.ColumnDefinitions.Add(_iconWide);
		top.ColumnDefinitions.Add(new ColumnDefinition());
		top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		_icon = new Image { Width = 32.0, Height = 32.0, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0.0, 2.0, 0.0, 0.0) };
		RenderOptions.SetBitmapScalingMode(_icon, BitmapScalingMode.HighQuality);
		top.Children.Add(_icon);
		StackPanel names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
		_name = w.Text("", 15.0, _pal.Ink, ActivityWindow.Semi);
		_name.TextWrapping = TextWrapping.Wrap;
		_name.MaxHeight = 42.0;
		_what = w.Text("", 12.0, _pal.Ink2);
		_what.TextWrapping = TextWrapping.Wrap;
		_what.MaxHeight = 50.0;
		_what.Margin = new Thickness(0.0, 2.0, 0.0, 0.0);
		names.Children.Add(_name);
		names.Children.Add(_what);
		Grid.SetColumn(names, 1);
		top.Children.Add(names);
		TextBlock x = w.Text("\uE8BB", 10.0, _pal.Ink2, ActivityWindow.Glyphs);
		x.HorizontalAlignment = HorizontalAlignment.Center;
		Button close = w.Soft(x, "Close the details", delegate { Closed?.Invoke(); });
		(close.Width, close.Height, close.VerticalAlignment, close.ToolTip) = (28.0, 28.0, VerticalAlignment.Top, "Close the details (Enter)");
		close.Margin = new Thickness(6.0, -4.0, 0.0, 0.0);
		Grid.SetColumn(close, 2);
		top.Children.Add(close);
		DockPanel.SetDock(top, Dock.Top);
		all.Children.Add(top);
		Border line = new Border { BorderBrush = _pal.Separator, BorderThickness = new Thickness(0.0, 1.0, 0.0, 0.0), Child = _acts };
		DockPanel.SetDock(line, Dock.Bottom);
		all.Children.Add(line);
		_scroll = new ScrollViewer { Template = PcSettingsWindow.HubScrollViewerTemplate, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = _body };
		all.Children.Add(_scroll);
		Child = all;
		Unloaded += delegate { Frames.Stop(_step); };
		AutomationProperties.SetName(this, "Details");
	}

	// It comes from its edge; the list has made room for it already.
	internal void Open()
	{
		if (!IsLoaded && !_w.IsLoaded || !Motion.AllowScale)
		{
			_in.Jump(1.0);
		}
		else
		{
			_in.Jump(0.0);
			_in.Target = 1.0;
			Frames.Run(_step);
		}
		Step(0.0);
	}

	private bool Step(double dt)
	{
		bool more = _in.Step(dt);
		Opacity = Math.Clamp(_in.Value, 0.0, 1.0);
		double away = Math.Round((1.0 - _in.Value) * 20.0);
		(_from.X, _from.Y) = Below ? (0.0, away) : (away, 0.0);
		return more;
	}

	private readonly ColumnDefinition _iconWide = new ColumnDefinition();

	internal void Icon(ImageSource? icon)
	{
		_icon.Source = icon;
		_iconWide.Width = new GridLength(icon != null ? 44.0 : 0.0);
	}

	private TextBox Plain(string text, bool ink = true) => new TextBox { Text = text, IsReadOnly = true, IsReadOnlyCaretVisible = false, Background = Brushes.Transparent, BorderThickness = default, Foreground = ink ? _pal.Ink : _pal.Ink2, SelectionBrush = _pal.ToggleOn, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, MinHeight = 0.0, Padding = default, Template = PcSettingsWindow.PlainTextBoxTemplate(), FocusVisualStyle = null, IsTabStop = false };

	internal void Show(AutoItem i, AutoSign sign, AutoSays says, AutoFile file, IReadOnlyList<string> facts, IReadOnlyList<Act> acts, ImageSource? icon)
	{
		string looks = string.Join("|", i.Key, i.On, sign, says, file, i.Locked, string.Join("|", facts), string.Join("|", ActNames(acts)));
		Icon(icon);
		if (looks == _shown)
		{
			return;   // (the same as it stands there: what somebody has marked in it stays marked)
		}
		bool other = !_shown.StartsWith(i.Key + "|", StringComparison.Ordinal);
		_shown = looks;
		_name.Text = i.Name;
		_name.ToolTip = i.Name;
		string what = AutoWords.What(i, says);
		_what.Text = what == i.Starts ? "" : what;   // (that stands below)
		_what.Visibility = _what.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		_what.ToolTip = _what.Text;
		_body.Children.Clear();
		if (i.Locked != null)
		{
			Fact(0xE72E, i.Locked);
		}
		foreach (string f in facts)
		{
			Fact(0xE946, f);
		}
		Row("Starts", i.Starts);
		Row("For", i.Whom);
		Row("Made by", sign.State == AutoState.Signed && sign.Who.Length > 0 ? sign.Who : says.Company.Length > 0 ? sign.State is AutoState.Not or AutoState.Wrong ? "It says: " + says.Company : says.Company : "");
		Row("Signature", sign.State is AutoState.None or AutoState.Gone ? "" : sign.State == AutoState.Unknown && sign.Says.Length == 0 ? "Being checked…" : sign.Says);
		Row("File", i.File);
		Row("Version", says.Version);
		Row("Size", file.There ? RegText.Size(file.Length) + "  ·  from " + file.Written.ToString("d MMMM yyyy", CultureInfo.InvariantCulture) : "");
		Row(i.Command.StartsWith('{') ? "Its number" : "Command", i.Command.Equals(i.File, StringComparison.OrdinalIgnoreCase) ? "" : i.Command);
		Row(i.Where == AutoWhere.Tasks ? "Task" : i.Place.StartsWith("HKEY_", StringComparison.Ordinal) ? "Written in" : "Place", (i.Place.StartsWith("HKEY_", StringComparison.Ordinal) ? RegKeys.Short(AutoPerson.Now?.Key(i.Place) ?? i.Place) : i.Place) + (i.Entry.Length > 0 ? "  ›  " + i.Entry : "") + (i.More.Count > 0 ? "\nand " + RegText.Many(i.More.Count, "other key", "other keys") : ""));
		Row("Added or changed", i.When == default ? "" : i.When.ToString("d MMMM yyyy, HH:mm", CultureInfo.InvariantCulture));
		if (file.There && Sum != null)
		{
			SumRow(i.File);
		}
		_acts.Children.Clear();
		foreach (Act a in acts)
		{
			StackPanel p = new StackPanel { Orientation = Orientation.Horizontal };
			TextBlock g = _w.Text(char.ConvertFromUtf32(a.Glyph), 13.0, _pal.Ink2, ActivityWindow.Glyphs);
			g.Margin = new Thickness(0.0, 0.0, 8.0, 0.0);
			p.Children.Add(g);
			p.Children.Add(_w.Text(a.Name, 12.5, _pal.Ink));
			Button b = _w.Soft(p, a.Name, a.Do);
			(b.Height, b.ToolTip, b.IsEnabled) = (30.0, a.Tip, a.On);
			_acts.Children.Add(b);
		}
		if (other)
		{
			_scroll.ScrollToTop();
		}
	}

	private static IEnumerable<string> ActNames(IReadOnlyList<Act> acts)
	{
		foreach (Act a in acts)
		{
			yield return a.Name + a.On;
		}
	}

	private void Fact(int glyph, string text)
	{
		Grid g = new Grid { Margin = new Thickness(0.0, 0.0, 0.0, 8.0) };
		g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22.0) });
		g.ColumnDefinitions.Add(new ColumnDefinition());
		TextBlock s = _w.Text(char.ConvertFromUtf32(glyph), 13.0, _pal.ToggleOn, ActivityWindow.Glyphs);
		(s.VerticalAlignment, s.Margin) = (VerticalAlignment.Top, new Thickness(0.0, 2.0, 0.0, 0.0));
		g.Children.Add(s);
		TextBlock t = _w.Text(text, 12.5, _pal.Ink);
		t.TextWrapping = TextWrapping.Wrap;
		Grid.SetColumn(t, 1);
		g.Children.Add(t);
		_body.Children.Add(g);
	}

	private void Row(string name, string text)
	{
		if (text.Length == 0)
		{
			return;
		}
		TextBlock n = _w.Text(name, 11.5, _pal.Ink2);
		n.Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
		_body.Children.Add(n);
		TextBox v = Plain(text);
		v.Margin = new Thickness(-2.0, 0.0, 0.0, 2.0);   // (the box has two points of its own at its left)
		AutomationProperties.SetName(v, name);
		_body.Children.Add(v);
	}

	private void SumRow(string file)
	{
		TextBlock n = _w.Text("SHA-256", 11.5, _pal.Ink2);
		n.Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
		_body.Children.Add(n);
		Button b = _w.Soft(_w.Text("Work it out", 12.5, _pal.Ink), "Work out the SHA-256 of the file", delegate { }, wide: true);
		(b.Height, b.HorizontalAlignment, b.Margin, b.Padding, b.ToolTip) = (28.0, HorizontalAlignment.Left, new Thickness(-8.0, 0.0, 0.0, 0.0), new Thickness(8.0, 0.0, 8.0, 0.0), "Reads the whole file and makes the number by which others know it");
		string shown = _shown;
		b.Click += delegate
		{
			b.IsEnabled = false;
			((TextBlock)b.Content).Text = "Reading…";
			System.Threading.Tasks.Task.Run(delegate
			{
				string sum;
				try { sum = Sum!(file); }
				catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { sum = ex.Message; }
				Dispatcher.BeginInvoke((Action)delegate
				{
					if (_shown != shown || b.Parent is not StackPanel p)
					{
						return;
					}
					int at = p.Children.IndexOf(b);
					p.Children.RemoveAt(at);
					TextBox v = Plain(sum);
					v.Margin = new Thickness(-2.0, 0.0, 0.0, 2.0);
					v.FontFamily = new FontFamily("Cascadia Mono, Consolas");
					v.FontSize = 11.5;
					AutomationProperties.SetName(v, "SHA-256");
					p.Children.Insert(at, v);
					Button copy = _w.Soft(_w.Text("Copy", 12.5, _pal.Ink), "Copy the SHA-256", delegate { AutoPage.Copy(sum); _w.Say("Copied."); }, wide: true);
					(copy.Height, copy.HorizontalAlignment, copy.Margin, copy.Padding, copy.ToolTip) = (28.0, HorizontalAlignment.Left, new Thickness(-8.0, 0.0, 0.0, 0.0), new Thickness(8.0, 0.0, 8.0, 0.0), "Copy it");
					p.Children.Insert(at + 1, copy);
				});
			});
		};
		_body.Children.Add(b);
	}

	internal string QaText
	{
		get
		{
			List<string> all = new List<string> { _name.Text, _what.Text };
			foreach (object o in _body.Children)
			{
				all.Add(o switch { TextBlock t => t.Text + ":", TextBox b => b.Text, Grid { Children: [_, TextBlock f] } => f.Text, _ => "" });
			}
			return string.Join("\n", all);
		}
	}

	internal void QaSum()
	{
		foreach (object o in _body.Children)
		{
			if (o is Button b)
			{
				b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, b));
				return;
			}
		}
	}
}
