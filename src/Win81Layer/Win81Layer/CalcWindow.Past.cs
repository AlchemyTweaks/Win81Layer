#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Win81Layer;

// The history at the right of the calculator: what was worked out, to be used again. What the programmer worked out is kept apart, with
// its base. In the converter the same pane shows the number in all units.
internal sealed partial class CalcWindow
{
	private sealed record Entry(string Typed, string Result, int Base = 0);

	private readonly List<Entry> _past = new List<Entry>();

	private FrameworkElement? _history;

	private StackPanel _list = null!;

	private TextBlock _nothing = null!;

	private FilesButton? _clears;

	private TextBox? _find;

	private Grid? _findAt;

	private const int Many = 12;   // from so many on they can be searched

	private bool Words => _mode == CalcMode.Programmer;

	private IEnumerable<Entry> Shown => _past.Where(e => e.Base > 0 == Words);

	private void ReadPast()
	{
		foreach (string line in (Kept("history") ?? "").Split('\u001E', StringSplitOptions.RemoveEmptyEntries))
		{
			string[] parts = line.Split('\u001F');
			if (parts.Length == 2)
			{
				_past.Add(new Entry(parts[0], parts[1]));
			}
		}
		foreach (string line in (Kept("history.words") ?? "").Split('\u001E', StringSplitOptions.RemoveEmptyEntries))
		{
			string[] parts = line.Split('\u001F');
			if (parts.Length == 3 && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int of) && of is 2 or 8 or 10 or 16)
			{
				_past.Add(new Entry(parts[0], parts[1], of));
			}
		}
	}

	private void KeepPast()
	{
		string[] plain = _past.Where(e => e.Base == 0).TakeLast(50).Select(e => e.Typed + '\u001F' + e.Result).ToArray(), words = _past.Where(e => e.Base > 0).TakeLast(50).Select(e => e.Typed + '\u001F' + e.Result + '\u001F' + e.Base).ToArray();
		Keep("history", plain.Length == 0 ? null : string.Join('\u001E', plain));
		Keep("history.words", words.Length == 0 ? null : string.Join('\u001E', words));
	}

	// The pane, made when it is wanted and not before.
	private void PutPast()
	{
		if (_history != null)
		{
			_desk.Take(_history);
		}
		(_history, _find, _findAt, _clears) = (null, null, null, null);
		if (!Remembers)
		{
			return;
		}
		_list = new StackPanel { Margin = new Thickness(0.0, 0.0, 9.0, 0.0) };   // (the scroll bar has a lane of its own)
		ScrollViewer scroll = new ScrollViewer { Content = _list, Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, OverridesDefaultStyle = true, Template = NotesEditor.View };
		_nothing = Text("What you work out is kept here.", 12.0, L.Ink2);
		(_nothing.TextWrapping, _nothing.TextAlignment, _nothing.Margin, _nothing.VerticalAlignment, _nothing.HorizontalAlignment) = (TextWrapping.Wrap, TextAlignment.Center, new Thickness(16.0), VerticalAlignment.Center, HorizontalAlignment.Center);
		TextBlock head = Text(_mode == CalcMode.Convert ? "In all units" : "History", 13.0, L.Ink, strong: true);
		head.Margin = new Thickness(10.0, 0.0, 0.0, 0.0);
		DockPanel top = new DockPanel { Height = 34.0, LastChildFill = true };
		if (_mode != CalcMode.Convert)
		{
			_clears = Act(0xE74D, "", "Clear the history", ClearPast);
			_clears.SignSize = 14.0;
			DockPanel.SetDock(_clears, Dock.Right);
			top.Children.Add(_clears);
			(_findAt, _find) = base.Field("Search", double.NaN);
			_findAt.Margin = new Thickness(4.0, 2.0, 4.0, 6.0);
			_find.TextChanged += delegate { ListPast(); };
		}
		top.Children.Add(head);
		Grid all = new Grid { Margin = new Thickness(6.0, 4.0, 6.0, 6.0) };
		all.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		all.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		all.RowDefinitions.Add(new RowDefinition());
		all.Children.Add(top);
		if (_findAt != null)
		{
			Grid.SetRow(_findAt, 1);
			all.Children.Add(_findAt);
		}
		Grid.SetRow(scroll, 2);
		Grid.SetRow(_nothing, 2);
		all.Children.Add(scroll);
		all.Children.Add(_nothing);
		_history = Mac ? Pane(all, default) : new Border { Child = all, BorderBrush = L.Line, BorderThickness = new Thickness(1.0, 0.0, 0.0, 0.0), Background = Kind == StyleKind.Windows7 ? L.Bar : Brushes.Transparent };
		_desk.Put(_history, p => p.Past);
		ListPast();
	}

	private CalcLine LineOf(Entry e)
	{
		CalcLine line = new CalcLine(_paint, e.Typed, e.Result, delegate
		{
			Use(e);
			BackToWork();
		}) { Tag = e };
		line.ContextMenuOpening += delegate(object _, ContextMenuEventArgs a)
		{
			a.Handled = true;
			ContextMenu m = EntryMenu(e);
			m.PlacementTarget = line;
			m.IsOpen = true;
		};
		line.ContextMenu = new ContextMenu();   // (without one the event above does not come)
		return line;
	}

	private void ListPast()
	{
		if (_history == null)
		{
			return;
		}
		if (_mode == CalcMode.Convert)
		{
			ListUnits();
			return;
		}
		string asked = _find?.Text.Trim() ?? "";
		Entry[] all = Shown.Reverse().ToArray();
		if (_findAt != null)
		{
			_findAt.Visibility = all.Length > Many || asked.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		}
		_list.Children.Clear();
		foreach (Entry e in all)
		{
			if (asked.Length == 0 || Found(e, asked))
			{
				_list.Children.Add(LineOf(e));
			}
		}
		Nothing(all.Length == 0 ? "What you work out is kept here." : "Nothing found.");
	}

	private void Nothing(string words)
	{
		_nothing.Text = words;
		_nothing.Visibility = _list.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
		if (_clears != null)
		{
			_clears.IsEnabled = Shown.Any();
		}
	}

	// (typed as it is seen, or with the signs of the keyboard, or without the signs between the thousands)
	private static bool Found(Entry e, string asked)
	{
		string a = asked.Replace('*', '\u00D7').Replace('/', '\u00F7').Replace('-', '\u2212');
		return e.Typed.Contains(a, StringComparison.OrdinalIgnoreCase) || e.Result.Contains(a, StringComparison.OrdinalIgnoreCase) || Bare(e.Result).Contains(a, StringComparison.OrdinalIgnoreCase);
	}

	private void Add(Entry e)
	{
		if (Shown.LastOrDefault() == e)
		{
			return;
		}
		_past.Add(e);
		if (Shown.Count() > 100)
		{
			_past.Remove(Shown.First());
		}
		KeepPast();
		if (_history == null)
		{
			return;
		}
		if (_find?.Text.Length > 0 || Shown.Count() == Many + 1 || _list.Children.Count != Shown.Count() - 1)
		{
			ListPast();
			return;
		}
		// (only the new one is made; the others stay)
		CalcLine line = LineOf(e);
		_list.Children.Insert(0, line);
		line.Come();
		Nothing("");
	}

	private ContextMenu EntryMenu(Entry e) => Menu(
		TaskbarContextMenu.Leaf("Work it out again", () => Use(e)),
		TaskbarContextMenu.Leaf("Use the result", delegate
		{
			if (e.Base > 0 && e.Base != _base)
			{
				SetBase(e.Base);
			}
			Insert(Bare(e.Result), number: true);
			BackToWork();
		}),
		TaskbarContextMenu.Sep(),
		TaskbarContextMenu.Leaf("Copy the result", () => Copy(Bare(e.Result).Replace('\u2212', '-'))),
		TaskbarContextMenu.Leaf("Remove", delegate
		{
			_past.Remove(e);
			KeepPast();
			ListPast();
		}));

	// Without the signs between the thousands.
	private static string Bare(string shown)
	{
		string group = Culture.NumberFormat.NumberGroupSeparator;
		shown = shown.Replace(" ", "");
		return group.Length > 0 && group != Point ? shown.Replace(group, "") : shown;
	}

	private void Use(Entry e)
	{
		if (e.Base > 0 && e.Base != _base)
		{
			_own = true;
			_box.Text = "";
			_own = false;
			SetBase(e.Base);
		}
		Put(e.Typed);
	}

	private void Put(string typed)
	{
		_done = false;
		NewLine();
		_box.Text = typed;
		_box.CaretIndex = typed.Length;
	}

	private void ClearPast()
	{
		_past.RemoveAll(e => e.Base > 0 == Words);
		KeepPast();
		if (_find != null)
		{
			_find.Text = "";
		}
		ListPast();
	}

	private void Recall(int way)
	{
		Entry[] all = Shown.ToArray();
		if (all.Length == 0 || _mode == CalcMode.Convert)
		{
			return;
		}
		int at = _recall < 0 ? all.Length : _recall;
		at = Math.Clamp(at + way, 0, all.Length);
		if (at == all.Length)
		{
			Put("");
		}
		else
		{
			Use(all[at]);
		}
		_recall = at == all.Length ? -1 : at;
	}

	internal int QaLines => _list.Children.Count;

	internal void QaFind(string s) => _find!.Text = s;

	internal bool QaCanFind => _findAt is { Visibility: Visibility.Visible };

	internal void QaUse(int line) => _list.Children[line].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
