#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// What the windows of the services and of the scheduled tasks have in common: a list with a pane about the chosen row at its right,
// pages that lie over both for a moment, and the small parts such a pane is made of.
internal abstract class SvcTool : SmallApp
{
	protected SvcTool(string id, string title, double width, double height, StyleKind? kind, bool? glass) : base(id, title, System.IO.Path.Combine(Environment.SystemDirectory, "mmc.exe"), width, height, 820.0, 460.0, kind: kind, glass: glass) => SizeChanged += delegate { Fit(); };

	// ----- work that may wait, and what comes of it back in the window

	protected void Off<T>(Func<T> work, Action<T> then, Action? failed = null) => Task.Run(work).ContinueWith(t => Dispatcher.BeginInvoke((Action)delegate
	{
		if (IsOver)
		{
			return;
		}
		if (t.Exception?.GetBaseException() is Exception ex)
		{
			Logger.Log(Id + ": " + ex);
			failed?.Invoke();
			Say("That did not work: " + ex.Message, 7.0);
		}
		else
		{
			then(t.Result);
		}
	}), TaskScheduler.Default);

	internal string? QaCopied;

	protected void CopyText(string text)
	{
		if (AppsKept.Qa)
		{
			QaCopied = text;
			return;
		}
		try
		{
			Clipboard.SetDataObject(text, true);
		}
		catch (Exception ex)
		{
			Say("Another program holds the clipboard: " + ex.Message);
		}
	}

	protected static string Sentence(string s) => s.Length == 0 ? s : char.ToUpper(s[0]) + s.Substring(1) + (s[^1] is '.' or '?' or '!' ? "" : ".");

	// (the year only where it could be mistaken)
	internal static string When(DateTime t) => t == default ? "" : t.ToString(t.Date == DateTime.Today ? "'Today' HH:mm" : t.Date == DateTime.Today.AddDays(-1.0) ? "'Yesterday' HH:mm" : t.Date == DateTime.Today.AddDays(1.0) ? "'Tomorrow' HH:mm" : Math.Abs((t - DateTime.Now).TotalDays) < 300.0 ? "d MMM, HH:mm" : "d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);

	// "a", "a and b", "a, b and 3 more"
	internal static string Names(IReadOnlyList<string> all, int most = 6)
	{
		if (all.Count == 0)
		{
			return "";
		}
		if (all.Count == 1)
		{
			return all[0];
		}
		return all.Count <= most ? string.Join(", ", all.Take(all.Count - 1)) + " and " + all[^1] : string.Join(", ", all.Take(most - 1)) + " and " + (all.Count - most + 1) + " more";
	}

	// ----- the list, the line that can be dragged, and the pane

	private ColumnDefinition _wide = null!;

	protected Grid Details = null!;

	private double Wide => double.TryParse(Kept("details"), NumberStyles.Float, CultureInfo.InvariantCulture, out double w) ? Math.Max(300.0, w) : 388.0;

	// (in a small window the pane gives way before the list is pressed together)
	// (the room that Host is given: Host itself grows beyond it with columns that are too wide)
	private double Room => LayoutInformation.GetLayoutSlot(Host).Width;

	private double Fits => Room > 0.0 ? Math.Clamp(Wide, 300.0, Math.Max(300.0, Room - Host.Margin.Left - Host.Margin.Right - 228.0)) : Wide;

	private void Fit()
	{
		if (_wide != null && _wide.Width.Value != Fits)
		{
			_wide.Width = new GridLength(Fits);
		}
	}

	protected void Layout(UIElement list)
	{
		_wide = new ColumnDefinition { Width = new GridLength(Fits), MinWidth = 300.0 };
		Host.SizeChanged += delegate { Fit(); };
		Host.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 220.0 });
		Host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8.0) });
		Host.ColumnDefinitions.Add(_wide);
		RegGrip grip = new RegGrip(L, lying: false)
		{
			Now = () => _wide.ActualWidth,
			To = w => { Keep("details", Math.Clamp(w, 300.0, Math.Max(300.0, Host.ActualWidth - 230.0)).ToString("0", CultureInfo.InvariantCulture)); _wide.Width = new GridLength(Fits); }
		};
		Details = new Grid();
		Grid.SetColumn(grip, 1);
		Grid.SetColumn(Details, 2);
		Host.Children.Add(list);
		Host.Children.Add(grip);
		Host.Children.Add(Details);
		_over = null;
	}

	// The list can be made anew (other columns) without the rest.
	protected void Replace(UIElement list)
	{
		Host.Children.RemoveAt(0);
		Host.Children.Insert(0, list);
		list.Visibility = _over != null ? Visibility.Hidden : Visibility.Visible;
	}

	private FrameworkElement? _over;

	protected bool Covered => _over != null;

	// A page over the list and the pane, with its name and its keys above it. Null: away again.
	protected void Cover(string title, UIElement? page, string told = "", params UIElement[] keys)
	{
		if (_over != null)
		{
			Host.Children.Remove(_over);
			_over = null;
		}
		foreach (UIElement e in Host.Children)
		{
			e.Visibility = page != null ? Visibility.Hidden : Visibility.Visible;
		}
		if (page == null)
		{
			return;
		}
		DockPanel all = new DockPanel(), head = new DockPanel { Height = 40.0, Margin = new Thickness(Edge, 0.0, 10.0, 0.0) };
		StackPanel right = Row(keys);
		DockPanel.SetDock(right, Dock.Right);
		head.Children.Add(right);
		TextBlock name = Text(title, 13.0, L.Ink, strong: true), says = Text(told, 12.0, L.Ink2);
		says.Margin = new Thickness(12.0, 0.0, 0.0, 0.0);
		head.Children.Add(name);
		head.Children.Add(says);
		DockPanel.SetDock(head, Dock.Top);
		all.Children.Add(head);
		all.Children.Add(page);
		Grid.SetColumnSpan(all, 3);
		_over = all;
		Host.Children.Add(all);
	}

	// What the pane says, in a page that scrolls.
	protected void Pages(StackPanel p)
	{
		Details.Children.Clear();
		p.Margin = new Thickness(Edge, 12.0, Edge + 6.0, 18.0);
		Details.Children.Add(new ScrollViewer { Template = PcSettingsWindow.HubScrollViewerTemplate, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = p });
	}

	// The same row is shown again: the page stays where it was scrolled to.
	protected double Scrolled
	{
		get => Details.Children.Count > 0 && Details.Children[0] is ScrollViewer v ? v.VerticalOffset : 0.0;
		set { if (Details.Children.Count > 0 && Details.Children[0] is ScrollViewer v) { v.ScrollToVerticalOffset(value); } }
	}

	protected void Nobody(string text)
	{
		Details.Children.Clear();
		TextBlock t = Para(text, 13.0, L.Ink2);
		(t.HorizontalAlignment, t.VerticalAlignment, t.TextAlignment, t.MaxWidth) = (HorizontalAlignment.Center, VerticalAlignment.Center, TextAlignment.Center, 260.0);
		Details.Children.Add(t);
	}

	// ----- the parts of a pane

	protected double Edge => Mac ? 14.0 : 12.0;

	protected CornerRadius Corner(double more = 1.0) => new CornerRadius(Kind switch { StyleKind.Mac => 7.0 * more, StyleKind.Windows11 => 5.0 * more, StyleKind.Windows7 => 2.0, _ => 0.0 });

	protected TextBlock Para(string s, double size, Brush ink, bool strong = false, double above = 0.0) => new TextBlock { Text = s, FontFamily = strong ? L.Strong.FontFamily : L.Face.FontFamily, FontWeight = strong ? L.Strong.Weight : FontWeights.Normal, FontSize = size, Foreground = ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0.0, above, 0.0, 0.0) };

	protected TextBlock Head(string s)
	{
		TextBlock t = Para(s, 13.0, L.Ink, strong: true);
		t.Margin = new Thickness(0.0, 20.0, 0.0, 7.0);
		return t;
	}

	protected FilesButton Word(string word, Action act, bool main = false, string? name = null) => new FilesButton(L, 0, word, name ?? word, act) { Height = 28.0, Focusable = true, On = main, Margin = new Thickness(4.0, 0.0, 0.0, 0.0), VerticalAlignment = VerticalAlignment.Center };

	protected FilesButton Push(int sign, string word, string name, Action act, bool can) => new FilesButton(L, sign, word, name, act) { Height = 28.0, SignSize = 12.0, Focusable = true, IsEnabled = can, VerticalAlignment = VerticalAlignment.Center };

	// One card with lines in it; between two of them a fine line that begins where the words begin.
	protected Border Lines(params UIElement?[] lines)
	{
		StackPanel p = new StackPanel();
		foreach (UIElement? e in lines)
		{
			if (e == null)
			{
				continue;
			}
			if (p.Children.Count > 0)
			{
				p.Children.Add(new Border { Height = 1.0, Background = L.Line, Margin = new Thickness(12.0, 0.0, 0.0, 0.0), SnapsToDevicePixels = true });
			}
			p.Children.Add(e);
		}
		return new Border { Background = Mac ? L.Sunk : L.Pal.Card, BorderBrush = Mac ? L.Line : L.Pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = Corner(1.5), Child = p };
	}

	protected Border Card(UIElement inside)
	{
		Border b = Lines(inside);
		b.Padding = new Thickness(12.0, 9.0, 12.0, 10.0);
		b.Margin = new Thickness(0.0, 12.0, 0.0, 0.0);
		return b;
	}

	// A word at the left, what it is at the right: a text that can be marked, or any other part.
	protected Grid Line(string word, UIElement what, double left = 104.0)
	{
		Grid g = new Grid { MinHeight = 34.0 };
		g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(left) });
		g.ColumnDefinitions.Add(new ColumnDefinition());
		TextBlock t = Para(word, 12.5, L.Ink2);
		(t.Margin, t.VerticalAlignment) = (new Thickness(12.0, 8.0, 6.0, 8.0), VerticalAlignment.Top);
		g.Children.Add(t);
		Grid.SetColumn(what, 1);
		g.Children.Add(what);
		return g;
	}

	protected Grid Line(string word, string what) => Line(word, Plain(what, word));

	private static ControlTemplate? _plainText;

	// A text that can be marked and copied and looks like any other text. (Without a scroll viewer of its own, which would take the wheel.)
	protected TextBox Plain(string text, string name, double size = 12.5, Brush? ink = null)
	{
		_plainText ??= (ControlTemplate)System.Windows.Markup.XamlReader.Parse("<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" TargetType=\"TextBox\"><Decorator x:Name=\"PART_ContentHost\"/></ControlTemplate>");
		TextBox b = new TextBox { Text = text, IsReadOnly = true, IsReadOnlyCaretVisible = false, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent, BorderThickness = default, Padding = default, Margin = new Thickness(-2.0, 8.0, 10.0, 8.0), MinHeight = 0.0, Foreground = ink ?? L.Ink, FontFamily = L.Face.FontFamily, FontSize = size, SelectionBrush = L.Accent, IsTabStop = false, VerticalContentAlignment = VerticalAlignment.Top, VerticalAlignment = VerticalAlignment.Top, Template = _plainText };
		AutomationProperties.SetName(b, name);
		return b;
	}

	// A choice out of a few: the word that is chosen, with the others in a menu below it.
	protected FilesButton Drop(string now, string name, Func<ContextMenu> menu, bool can = true)
	{
		FilesButton b = null!;
		b = new FilesButton(L, 0, now, name, delegate { Below(menu(), b); }, menu: true) { Height = 28.0, Focusable = true, IsEnabled = can, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0.0, 3.0, 4.0, 3.0) };
		return b;
	}

	// The keys that belong to what is shown, with their words, in one capsule (on a Mac) or side by side. They go to the next line when there is no room.
	protected UIElement Keys(params FilesButton?[] keys)
	{
		FilesButton[] all = keys.Where(k => k != null).Select(k => k!).ToArray();
		if (!Mac)
		{
			WrapPanel w = new WrapPanel { Margin = new Thickness(-2.0, 12.0, 0.0, 0.0) };
			foreach (FilesButton k in all)
			{
				k.Margin = new Thickness(0.0, 0.0, 4.0, 4.0);
				w.Children.Add(Kind == StyleKind.Windows11 || Kind == StyleKind.Windows7 || Kind == StyleKind.Windows81 ? new Border { Background = L.Field, BorderBrush = L.FieldEdge, BorderThickness = new Thickness(1.0), CornerRadius = Corner(), Margin = new Thickness(0.0, 0.0, 6.0, 6.0), Child = Bare(k) } : k);
			}
			return w;
		}
		Border b = (Border)Group(all);
		b.Margin = new Thickness(-2.0, 14.0, 0.0, 0.0);
		b.HorizontalAlignment = HorizontalAlignment.Left;
		return b;

		static FilesButton Bare(FilesButton k)
		{
			k.Margin = default;
			return k;
		}
	}

	protected UIElement Warned(string text, SvcArt.Mood tone, int sign = 0xE7BA)
	{
		DockPanel d = new DockPanel();
		TextBlock s = new TextBlock { Text = char.ConvertFromUtf32(sign), FontFamily = PcSettingsWindow.Glyphs, FontSize = 14.0, Foreground = tone == SvcArt.Mood.Rest ? L.Ink2 : SvcArt.Tone(L, tone), Margin = new Thickness(0.0, 2.0, 10.0, 0.0), VerticalAlignment = VerticalAlignment.Top };
		DockPanel.SetDock(s, Dock.Left);
		d.Children.Add(s);
		d.Children.Add(Para(text, 12.5, L.Ink));
		return Card(d);
	}

	protected TextBlock Under(string text)
	{
		TextBlock t = Para(text, 12.5, L.Ink2);
		t.Margin = new Thickness(12.0, 8.0, 12.0, 9.0);
		return t;
	}

	protected TextBlock Quiet(string text)
	{
		TextBlock t = Para(text, 12.5, L.Ink2);
		t.Margin = new Thickness(1.0, 8.0, 0.0, 0.0);
		return t;
	}

	protected UIElement Back(string text, Action act, string name)
	{
		DockPanel d = new DockPanel { Margin = new Thickness(1.0, 6.0, 0.0, 0.0) };
		FilesButton b = Word("Put back", act, name: name);
		DockPanel.SetDock(b, Dock.Right);
		d.Children.Add(b);
		TextBlock t = Para(text, 12.5, L.Ink2);
		t.VerticalAlignment = VerticalAlignment.Center;
		d.Children.Add(t);
		return d;
	}

	// The first few lines, and the others when they are asked for.
	protected UIElement Folded(UIElement?[] lines, int most)
	{
		if (lines.Length <= most + 1)
		{
			return Lines(lines);
		}
		Border box = new Border();
		SvcLink more = new SvcLink(L, null, "Show " + (lines.Length - most) + " more", "", "Show all " + lines.Length, delegate { });
		UIElement few = Lines(lines.Take(most).Append(more).ToArray());
		more.Click += delegate
		{
			StackPanel inside = (StackPanel)((Border)few).Child;
			inside.Children.RemoveAt(inside.Children.Count - 1);
			foreach (UIElement? e in lines.Skip(most))
			{
				if (!(inside.Children[^1] is Border { Height: 1.0 }))
				{
					inside.Children.Add(new Border { Height = 1.0, Background = L.Line, Margin = new Thickness(12.0, 0.0, 0.0, 0.0), SnapsToDevicePixels = true });
				}
				inside.Children.Add(e!);
			}
			BackToWork();
		};
		box.Child = few;
		return box;
	}

	// What Windows wrote down, the newest first.
	protected Border Written(List<SvcFacts.Event> events) => Lines(events.Select(e =>
	{
		Grid g = new Grid { Margin = new Thickness(12.0, 7.0, 12.0, 8.0) };
		g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24.0) });
		g.ColumnDefinitions.Add(new ColumnDefinition());
		g.Children.Add(new Image { Source = SvcArt.State(L, e.Level is 1 or 2 ? SvcArt.Mood.Bad : e.Level == 3 ? SvcArt.Mood.Half : SvcArt.Mood.Rest, false), Width = 16.0, Height = 16.0, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left });
		StackPanel s = new StackPanel();
		s.Children.Add(Para(When(e.When.ToLocalTime()), 12.0, L.Ink2));
		TextBox t = Plain(e.Text.Length > 600 ? e.Text.Substring(0, 600) + "…" : e.Text, "Event", 12.5);
		t.Margin = new Thickness(-2.0, 2.0, 0.0, 0.0);
		s.Children.Add(t);
		Grid.SetColumn(s, 1);
		g.Children.Add(s);
		return (UIElement?)g;
	}).ToArray());

	// A field of one line for a pane.
	protected (Border Field, TextBox Box) Area(string name, string text)
	{
		TextBox box = new TextBox { Text = text, Background = Brushes.Transparent, BorderThickness = default, Foreground = L.Ink, CaretBrush = L.Ink, SelectionBrush = L.Accent, FontFamily = L.Face.FontFamily, FontSize = 13.0, MinHeight = 0.0, Padding = new Thickness(4.0, 0.0, 4.0, 0.0), VerticalContentAlignment = VerticalAlignment.Center };
		AutomationProperties.SetName(box, name);
		return (new Border { Background = L.Field, BorderBrush = L.FieldEdge, BorderThickness = new Thickness(1.0), CornerRadius = Corner(), Padding = new Thickness(4.0, 1.0, 2.0, 1.0), Height = 30.0, Child = box }, box);
	}

	// (long names without a space may be broken behind \ and between words written together)
	internal static string Soft(string s)
	{
		StringBuilder b = new StringBuilder(s.Length + 16);
		for (int i = 0; i < s.Length; i++)
		{
			b.Append(s[i]);
			if (s[i] is '\\' or '/' or '_' && i < s.Length - 1)
			{
				b.Append('\u200B');
			}
		}
		return b.ToString();
	}
}

// A line that can be pressed: a small picture, a name, a quiet word at its right.
internal sealed class SvcLink : Button
{
	private readonly FilesLook _look;

	private readonly ImageSource? _art;

	private readonly string _name, _word;

	private readonly bool _far;

	internal SvcLink(FilesLook look, ImageSource? art, string name, string word, string tip, Action act, bool far = false)
	{
		(_look, _art, _name, _word, _far) = (look, art, name, word, far);
		(OverridesDefaultStyle, Style, MinHeight, MinWidth, Height, Cursor, FocusVisualStyle) = (true, null, 0.0, 0.0, 32.0, Cursors.Hand, null);
		Focusable = true;
		SnapsToDevicePixels = true;
		ToolTip = tip;
		ToolTipService.SetInitialShowDelay(this, 600);
		AutomationProperties.SetName(this, word.Length > 0 ? name + ", " + word : name);
		Click += delegate { act(); };
		IsKeyboardFocusedChanged += delegate { InvalidateVisual(); };
	}

	protected override Size MeasureOverride(Size available) => new Size(double.IsInfinity(available.Width) ? 200.0 : available.Width, 32.0);

	protected override void OnMouseEnter(MouseEventArgs e)
	{
		base.OnMouseEnter(e);
		InvalidateVisual();
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		base.OnMouseLeave(e);
		InvalidateVisual();
	}

	protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
	{
		base.OnIsPressedChanged(e);
		InvalidateVisual();
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, x = 12.0, r = _look.Mac ? 7.0 : _look.Round;
		Rect all = new Rect(0.0, 0.0, w, h), box = new Rect(3.0, 2.0, Math.Max(0.0, w - 6.0), h - 4.0);
		dc.DrawRectangle(Brushes.Transparent, null, all);
		if (IsPressed)
		{
			dc.DrawRoundedRectangle(_look.SidePicked, null, box, r, r);
		}
		else if (IsMouseOver || IsKeyboardFocused)
		{
			dc.DrawRoundedRectangle(_look.Row, IsKeyboardFocused ? new Pen(_look.Ink2, 1.0) : null, box, r, r);
		}
		if (_art != null)
		{
			dc.DrawImage(_art, new Rect(x, Math.Round((h - 16.0) / 2.0), 16.0, 16.0));
			x += 24.0;
		}
		double end = w - 12.0;
		if (_far)
		{
			OneLine go = new OneLine("\uE76C", _look.Signs, 9.0, _look.Ink2, dpi);
			go.Draw(dc, Math.Round(end - go.Width), Math.Round((h - go.Height) / 2.0));
			end -= go.Width + 8.0;
		}
		if (_word.Length > 0)
		{
			OneLine q = new OneLine(_word, _look.Face, 12.0, _look.Ink2, dpi, Math.Max(20.0, (end - x) * 0.6));
			q.Draw(dc, Math.Round(end - q.Width), Math.Round((h - q.Height) / 2.0));
			end -= q.Width + 12.0;
		}
		if (end - x > 8.0)
		{
			OneLine n = new OneLine(_name, _look.Face, 13.0, _look.Ink, dpi, end - x);
			n.Draw(dc, x, Math.Round((h - n.Height) / 2.0));
		}
	}
}
