#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// The calculator: what is typed stands in a small line, its result live below it.
internal sealed class CalcWindow : SmallApp
{
	private sealed record Entry(string Typed, string Result);

	private readonly CalcReader _reader = new CalcReader();

	private static readonly Dictionary<string, CalcNumber> Written = new Dictionary<string, CalcNumber>();

	private static CalcNumber? _memory;

	private readonly List<Entry> _past = new List<Entry>();

	private TextBox _box = null!;

	private CalcFigure _figure = null!;

	private StackPanel _list = null!;

	private TextBlock _nothing = null!;

	private FilesButton _clears = null!;

	private FrameworkElement _history = null!;

	private FrameworkElement _science = null!;

	private readonly Dictionary<string, CalcKey> _keys = new Dictionary<string, CalcKey>();

	private readonly List<CalcKey> _needMemory = new List<CalcKey>();

	private CalcNumber? _now;      // the result that is shown

	private bool _done, _second, _own;

	private int _recall = -1;

	private CalcWindow(StyleKind? kind = null, bool? glass = null, long began = 0) : base("calc", "Calculator", "calc.exe", 320.0, 480.0, 200.0, 200.0, canEnlarge: false, kind: kind, glass: glass, began: began)
	{
		_reader.Degrees = Kept("angle") != "rad";
		_reader.Known = word => word.Length > 14 && Written.TryGetValue(word, out CalcNumber n) ? n : null;
		foreach (string line in (Kept("history") ?? "").Split('\u001E', StringSplitOptions.RemoveEmptyEntries))
		{
			string[] parts = line.Split('\u001F');
			if (parts.Length == 2)
			{
				_past.Add(new Entry(parts[0], parts[1]));
			}
		}
		Dress();
	}

	internal static void Open()
	{
		long began = Stopwatch.GetTimestamp();
		if (All<CalcWindow>().FirstOrDefault() is { } w)
		{
			w.Front();
		}
		else
		{
			w = new CalcWindow(began: began);
			w.Present();
		}
		w.BackToWork();
	}

	internal static CalcWindow ForTest(StyleKind? kind = null, bool? glass = null) => new CalcWindow(kind, glass);

	// Made and laid out once without being shown, so that the first real one opens quickly.
	internal static void Rehearse()
	{
		if (All<CalcWindow>().Any())
		{
			return;
		}
		Ready(new CalcWindow());
	}

	private static CultureInfo Culture => CultureInfo.CurrentCulture;

	private static string Point => CalcNumber.Point(Culture);

	// ----- how it is made

	private double Wide => Kind == StyleKind.Mac ? 64.0 : 72.0;

	private double High => Kind switch { StyleKind.Mac => 64.0, StyleKind.Windows11 => 50.0, _ => 46.0 };

	private double Gap => Kind switch { StyleKind.Mac => 10.0, StyleKind.Windows7 => 5.0, _ => 4.0 };

	private double Edge => Kind switch { StyleKind.Mac => 14.0, StyleKind.Windows11 => 8.0, _ => 10.0 };

	private const double Past = 236.0;

	private bool Scientific => Kept("science") == "1";

	private bool Remembers => Kept("past") == "1";

	protected override void Fill()
	{
		string had = _box?.Text ?? "";
		_keys.Clear();
		_needMemory.Clear();
		FilesButton fx = Act(0, Mac || Kind == StyleKind.Windows11 ? "fx" : "Scientific", "Scientific keys (Alt+2)", () => Science(!Scientific), on: () => Scientific);
		FilesButton past = Act(0xE81C, "", "History (Ctrl+H)", () => ShowPast(!Remembers), on: () => Remembers);
		if (Mac || Kind == StyleKind.Windows11)
		{
			Tools.Children.Add(Group(fx, past));
		}
		else
		{
			Lead.Children.Add(Act(0, "Basic", "Basic keys (Alt+1)", () => Science(false), on: () => !Scientific));
			Lead.Children.Add(fx);
			Tools.Children.Add(past);
		}

		// what is typed
		_box = new TextBox
		{
			Text = had,
			Background = Brushes.Transparent,
			BorderThickness = default,
			Foreground = L.Ink2,
			CaretBrush = L.Ink,
			SelectionBrush = L.Accent,
			FontSize = 16.0,
			MinHeight = 0.0,
			Padding = default,
			TextAlignment = TextAlignment.Right,
			VerticalContentAlignment = VerticalAlignment.Center,
			Height = 28.0,
			ContextMenu = null,
			MaxLength = 2000,
			IsUndoEnabled = true
		};
		AutomationProperties.SetName(_box, "What to work out");
		_box.PreviewTextInput += delegate(object _, TextCompositionEventArgs e)
		{
			e.Handled = true;
			foreach (char c in e.Text)
			{
				Typed(c);
			}
		};
		_box.TextChanged += delegate { Changed(); };
		_box.ContextMenuOpening += delegate(object _, ContextMenuEventArgs e) { e.Handled = true; };
		DataObject.AddPastingHandler(_box, delegate(object _, DataObjectPastingEventArgs e)
		{
			e.CancelCommand();
			Paste(e.SourceDataObject.GetData(DataFormats.UnicodeText) as string);
		});
		_figure = new CalcFigure(L);
		StackPanel display = new StackPanel { Margin = new Thickness(Edge + 2.0, Kind is StyleKind.Mac ? 2.0 : 8.0, Edge + 4.0, 4.0), Background = Brushes.Transparent, Children = { _box, _figure } };
		display.MouseRightButtonUp += delegate(object _, MouseButtonEventArgs e)
		{
			e.Handled = true;
			DisplayMenu().IsOpen = true;
		};
		display.MouseLeftButtonUp += delegate { BackToWork(); };

		// the keys
		FrameworkElement basic = Keys(4, 5, new[]
		{
			Key(CalcPart.Act, "AC", "Clear (Esc)", Clear), Key(CalcPart.Act, "( )", "Brackets", Brackets), Write(CalcPart.Act, "%", "Percent"), Write(CalcPart.Sign, "\u00F7", "Divided by"),
			Write(CalcPart.Digit, "7"), Write(CalcPart.Digit, "8"), Write(CalcPart.Digit, "9"), Write(CalcPart.Sign, "\u00D7", "Times"),
			Write(CalcPart.Digit, "4"), Write(CalcPart.Digit, "5"), Write(CalcPart.Digit, "6"), Write(CalcPart.Sign, "\u2212", "Minus"),
			Write(CalcPart.Digit, "1"), Write(CalcPart.Digit, "2"), Write(CalcPart.Digit, "3"), Write(CalcPart.Sign, "+", "Plus"),
			Write(CalcPart.Digit, "0"), Write(CalcPart.Digit, Point, "Decimal sign"), Key(CalcPart.Digit, "\uE750", "Delete the last one (Backspace)", Back, sign: true), Key(CalcPart.Equal, "=", "Result (Enter)", () => Equal())
		});
		_science = Keys(4, 5, new[]
		{
			Key(CalcPart.Science, "2nd", "The other functions of these keys", Second), Key(CalcPart.Science, _reader.Degrees ? "Deg" : "Rad", "Degrees or radians", Angle), Write(CalcPart.Science, "\u03C0", "Pi"), Write(CalcPart.Science, "e", "Euler's number"),
			Function("sin", "sin"), Function("cos", "cos"), Function("tan", "tan"), Write(CalcPart.Science, "x!", "Factorial", "!"),
			Function("ln", "ln"), Function("log", "log"), Function("log\u2082", "log\u2082"), Write(CalcPart.Science, "Ans", "The last answer", "ans"),
			Write(CalcPart.Science, "x\u00B2", "Squared", "\u00B2"), Write(CalcPart.Science, "x\u02B8", "To the power of", "^"), Write(CalcPart.Science, "\u221A", "Square root"), Write(CalcPart.Science, "\u221B", "Cube root"),
			Write(CalcPart.Science, "1/x", "One divided by it", "\u207B\u00B9"), Write(CalcPart.Science, "10\u02E3", "Ten to the power of", "10^"), Write(CalcPart.Science, "e\u02E3", "e to the power of", "e^"), Write(CalcPart.Science, "mod", "Rest of a division", " mod ")
		});
		_science.Margin = new Thickness(0.0, 0.0, Gap, 0.0);
		List<CalcKey> memory = new List<CalcKey>();
		foreach ((string word, string name, Action act) in new (string, string, Action)[] { ("MC", "Clear the memory (Ctrl+L)", () => Memory(null)), ("MR", "Put the memory in (Ctrl+R)", Recall), ("M+", "Add to the memory (Ctrl+P)", () => Memory(1)), ("M\u2212", "Take from the memory (Ctrl+Q)", () => Memory(-1)) })
		{
			CalcKey k = Key(CalcPart.Quiet, word, name, act);
			k.Height = 28.0;
			memory.Add(k);
			if (word is "MC" or "MR")
			{
				_needMemory.Add(k);
			}
		}
		StackPanel keys = Row(_science, basic);
		keys.HorizontalAlignment = HorizontalAlignment.Left;
		FrameworkElement words = Keys(4, 1, memory.ToArray(), 28.0);   // (each above a column of the digits)
		words.HorizontalAlignment = HorizontalAlignment.Right;
		words.Margin = new Thickness(Edge, 0.0, Edge, Mac ? 6.0 : 4.0);
		StackPanel left = new StackPanel { Children = { display, words, keys } };
		keys.Margin = new Thickness(Edge, 0.0, Edge, Edge);
		left.HorizontalAlignment = HorizontalAlignment.Stretch;

		Host.ColumnDefinitions.Add(new ColumnDefinition());
		Host.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		Host.Children.Add(left);
		_history = MakePast();
		Grid.SetColumn(_history, 1);
		Host.Children.Add(_history);

		_second = false;
		Fits();
		Fewer();
		ListPast();
		Changed();
	}

	private CalcKey Key(CalcPart part, string word, string name, Action act, bool sign = false)
	{
		CalcKey k = new CalcKey(L, part, word, name, delegate
		{
			act();
			BackToWork();
		}, sign) { Width = Wide, Height = High };
		_keys[word] = k;
		return k;
	}

	private CalcKey Write(CalcPart part, string word, string? name = null, string? gives = null)
	{
		CalcKey k = null!;
		k = Key(part, word, name ?? word, () => Insert(k.Gives));
		k.Gives = gives ?? word;
		return k;
	}

	private CalcKey Function(string word, string name) => Write(CalcPart.Science, word, name, name + "(");

	private FrameworkElement Keys(int columns, int rows, CalcKey[] keys, double high = 0.0)
	{
		high = high > 0.0 ? high : High;
		Grid g = new Grid();
		for (int i = 0; i < columns; i++)
		{
			g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Wide + (i < columns - 1 ? Gap : 0.0)) });
		}
		for (int i = 0; i < rows; i++)
		{
			g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(high + (i < rows - 1 ? Gap : 0.0)) });
		}
		for (int i = 0; i < keys.Length; i++)
		{
			(keys[i].HorizontalAlignment, keys[i].VerticalAlignment) = (HorizontalAlignment.Left, VerticalAlignment.Top);
			Grid.SetColumn(keys[i], i % columns);
			Grid.SetRow(keys[i], i / columns);
			g.Children.Add(keys[i]);
		}
		return g;
	}

	private FrameworkElement MakePast()
	{
		_list = new StackPanel { Margin = new Thickness(0.0, 0.0, 2.0, 0.0) };
		ScrollViewer scroll = new ScrollViewer { Content = _list, Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, OverridesDefaultStyle = true, Template = NotesEditor.View };
		_nothing = Text("What you work out is kept here.", 12.0, L.Ink2);
		(_nothing.TextWrapping, _nothing.TextAlignment, _nothing.Margin, _nothing.VerticalAlignment, _nothing.HorizontalAlignment) = (TextWrapping.Wrap, TextAlignment.Center, new Thickness(16.0), VerticalAlignment.Center, HorizontalAlignment.Center);
		TextBlock head = Text("History", 13.0, L.Ink, strong: true);
		head.Margin = new Thickness(10.0, 0.0, 0.0, 0.0);
		_clears = Act(0xE74D, "", "Clear the history", ClearPast);
		_clears.SignSize = 14.0;
		DockPanel top = new DockPanel { Height = 34.0, LastChildFill = true };
		DockPanel.SetDock(_clears, Dock.Right);
		top.Children.Add(_clears);
		top.Children.Add(head);
		Grid all = new Grid { Margin = new Thickness(6.0, 4.0, 6.0, 6.0) };
		all.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		all.RowDefinitions.Add(new RowDefinition());
		all.Children.Add(top);
		Grid.SetRow(scroll, 1);
		Grid.SetRow(_nothing, 1);
		all.Children.Add(scroll);
		all.Children.Add(_nothing);
		Border pane = Mac ? Pane(all, new Thickness(0.0, 0.0, Edge, Edge)) : new Border { Child = all, BorderBrush = L.Line, BorderThickness = new Thickness(1.0, 0.0, 0.0, 0.0), Background = Kind == StyleKind.Windows11 ? L.Bar : Brushes.Transparent };
		pane.Width = Mac ? Past - Edge : Past;
		return pane;
	}

	// The window is as large as what it shows.
	private void Fits()
	{
		double keys = 4.0 * Wide + 3.0 * Gap;
		_science.Visibility = Scientific ? Visibility.Visible : Visibility.Collapsed;
		_history.Visibility = Remembers ? Visibility.Visible : Visibility.Collapsed;
		double bars = Kind switch { StyleKind.Mac => 52.0, StyleKind.Windows11 => 48.0, StyleKind.Windows81 => 66.0, _ => 64.0 };
		double wide = 2.0 * Edge + keys + (Scientific ? keys + Gap : 0.0) + (Remembers ? Past : 0.0), high = bars + (Mac ? 2.0 : 8.0) + 28.0 + 56.0 + 4.0 + 28.0 + (Mac ? 6.0 : 4.0) + 5.0 * High + 4.0 * Gap + Edge;
		MinWidth = MinHeight = 0.0;
		(Width, Height) = (wide, high);
		if (IsVisible && !AppsKept.Qa && PresentationSource.FromVisual(this) is { CompositionTarget: { } target })
		{
			// not over the edge of the screen it is on
			System.Drawing.Rectangle s = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle).WorkingArea;
			double k = target.TransformToDevice.M11, most = s.Right / k - 8.0;
			if (Left + wide > most)
			{
				Left = Math.Max(s.Left / k, most - wide);
			}
		}
	}

	private void Science(bool on)
	{
		Keep("science", on ? "1" : null);
		Fits();
		Marks();
		BackToWork();
	}

	private void ShowPast(bool on)
	{
		Keep("past", on ? "1" : null);
		Fits();
		ListPast();
		Marks();
		BackToWork();
	}

	protected override void BackToWork() => _box.Focus();

	// ----- typing

	private void Typed(char c)
	{
		switch (c)
		{
		case '=' or '\r' or '\n':
			Equal();
			return;
		case '*':
			c = '\u00D7';
			break;
		case '/' or ':':
			c = '\u00F7';
			break;
		case '-':
			c = '\u2212';
			break;
		case '.' or ',':
			c = Point[0];
			break;
		}
		if (char.IsControl(c) || (!char.IsAsciiLetterOrDigit(c) && c != Point[0] && !"+\u2212\u00D7\u00F7^()%!\u03C0\u221A\u221B\u00B2\u00B3 []".Contains(c)))
		{
			return;
		}
		Insert(c.ToString());
		if (_keys.TryGetValue(c == '^' ? "x\u02B8" : c == '!' ? "x!" : c is '(' or ')' ? "( )" : c.ToString(), out CalcKey? k))
		{
			k.Flash();
		}
	}

	// At the caret. After a result a sign goes on with it, and anything else begins anew.
	// number: a whole number comes in (from the memory, the history, the clipboard); its minus is no sign that goes on.
	private void Insert(string s, bool number = false)
	{
		_recall = -1;
		if (_done)
		{
			bool on = !number && _now != null && s.Trim() is { Length: > 0 } t && (t[0] is '+' or '\u2212' or '\u00D7' or '\u00F7' or '^' or '%' or '!' or '\u00B2' or '\u00B3' or '\u207B' || t == "mod");
			string begins = on ? Plain(_now!.Value) : "";
			if (on && begins[0] == '\u2212' && s.Trim()[0] is ('^' or '!' or '\u00B2' or '\u00B3' or '\u207B'))
			{
				begins = "(" + begins + ")";   // (without it the sign would stay outside the power)
			}
			_done = false;
			_own = true;
			_box.Text = begins;
			_own = false;
			_box.CaretIndex = begins.Length;
		}
		int at = _box.SelectionStart;
		_box.SelectedText = s;
		_box.SelectionLength = 0;
		_box.CaretIndex = at + s.Length;
	}

	private void Back()
	{
		_done = false;
		if (_box.SelectionLength > 0)
		{
			_box.SelectedText = "";
			return;
		}
		int at = _box.CaretIndex, n = 1;
		if (at == 0)
		{
			return;
		}
		// a word goes as a whole: sin(, mod, ans
		string before = _box.Text.Substring(0, at);
		foreach (string word in CalcReader.Functions.Select(f => f + "(").Concat(new[] { "log\u2082(", "sin\u207B\u00B9(", "cos\u207B\u00B9(", "tan\u207B\u00B9(", " mod ", "ans", "\u207B\u00B9" }))
		{
			if (before.EndsWith(word, StringComparison.Ordinal) && word.Length > n)
			{
				n = word.Length;
			}
		}
		_box.Select(at - n, n);
		_box.SelectedText = "";
	}

	private void Clear()
	{
		(_done, _recall) = (false, -1);
		_box.Text = "";
	}

	// The bracket that is meant here: one that closes when one is open and something stands in it.
	private void Brackets()
	{
		string before = _done ? "" : _box.Text.Substring(0, _box.SelectionStart);
		int open = before.Count(c => c == '(') - before.Count(c => c == ')');
		char last = before.TrimEnd().LastOrDefault();
		Insert(open > 0 && (char.IsAsciiLetterOrDigit(last) || last is ')' or '%' or '!' or '\u03C0' or '\u00B2' or '\u00B3' or '\u00B9' or '.' or ',') ? ")" : "(");
	}

	private void Second()
	{
		_second = !_second;
		_keys["2nd"].On = _second;
		foreach ((string key, string gave, string other, string gives) in new[]
		{
			("sin", "sin(", "sin\u207B\u00B9", "sin\u207B\u00B9("), ("cos", "cos(", "cos\u207B\u00B9", "cos\u207B\u00B9("), ("tan", "tan(", "tan\u207B\u00B9", "tan\u207B\u00B9("),
			("ln", "ln(", "sinh", "sinh("), ("log", "log(", "cosh", "cosh("), ("log\u2082", "log\u2082(", "tanh", "tanh("), ("Ans", "ans", "|x|", "abs("), ("x\u00B2", "\u00B2", "x\u00B3", "\u00B3")
		})
		{
			CalcKey k = _keys[key];
			(k.Word, k.Gives) = _second ? (other, gives) : (key, gave);
			string name = k.Word switch { "Ans" => "The last answer", "|x|" => "Without its sign", "x\u00B2" => "Squared", "x\u00B3" => "Cubed", string word => word };
			AutomationProperties.SetName(k, name);
			k.ToolTip = name == k.Word ? null : name;
		}
	}

	private void Angle()
	{
		_reader.Degrees = !_reader.Degrees;
		Keep("angle", _reader.Degrees ? null : "rad");
		_keys.First(k => k.Key is "Deg" or "Rad").Value.Word = _reader.Degrees ? "Deg" : "Rad";
		Changed();
	}

	// ----- the result

	private void Changed()
	{
		if (_own)
		{
			return;
		}
		_done = false;
		string text = _box.Text;
		try
		{
			_now = _reader.Read(text, unfinished: true);
			_figure.Show(_now is { } n ? n.Text(Culture, groups: true) : "0", words: false, done: text.Length == 0);
		}
		catch (CalcTrouble)
		{
			// (told when it is asked for; until then the last number that made sense stays)
			_now = null;
			_figure.Show(_figure.Words ? "0" : _figure.Text, words: false, done: false);
		}
		Fewer();
	}

	private bool Equal()
	{
		string text = _box.Text.Trim();
		_keys["="].Flash();
		if (text.Length == 0 || _done)
		{
			return false;
		}
		try
		{
			if (_reader.Read(text) is not { } n)
			{
				return false;
			}
			(_now, _reader.Last, _done, _recall) = (n, n, true, -1);
			string shown = n.Text(Culture, groups: true);
			_figure.Show(shown, words: false, done: true);
			Entry e = new Entry(text, shown);
			if (_past.Count == 0 || _past[^1] != e)
			{
				_past.Add(e);
				if (_past.Count > 100)
				{
					_past.RemoveAt(0);
				}
				KeepPast();
				ListPast();
			}
			_box.CaretIndex = _box.Text.Length;
			Fewer();
			return true;
		}
		catch (CalcTrouble trouble)
		{
			_now = null;
			_figure.Show(trouble.Words, words: true, done: true);
			Fewer();
			return false;
		}
	}

	// A number as it is written into the line; what is behind its last digit is remembered.
	private static string Plain(CalcNumber n)
	{
		string s = n.Text(Culture);
		string key = s.TrimStart('\u2212');
		if (key.Length > 14)
		{
			if (Written.Count > 300)
			{
				Written.Clear();
			}
			Written[key] = n.Sign < 0 ? -n : n;
		}
		return s;
	}

	private void Fewer()
	{
		foreach (CalcKey k in _needMemory)
		{
			k.IsEnabled = _memory != null;
		}
	}

	// null: cleared; 1: added; −1: taken away
	private void Memory(int? sign)
	{
		if (sign == null)
		{
			_memory = null;
		}
		else if (_now is { } n)
		{
			try
			{
				_memory = (_memory ?? CalcNumber.Of(0)) + (sign > 0 ? n : -n);
			}
			catch (CalcTrouble trouble)
			{
				_figure.Show(trouble.Words, words: true, done: true);
			}
			_done = _box.Text.Length > 0;   // (the next number begins anew)
		}
		Fewer();
		_needMemory[1].ToolTip = _memory is { } m ? "Put the memory in (Ctrl+R)\n" + m.Text(Culture, groups: true) : "Put the memory in (Ctrl+R)";
	}

	private void Recall()
	{
		if (_memory is { } m)
		{
			Number(m);
		}
	}

	private void Number(CalcNumber n)
	{
		string s = Plain(n);
		Insert(s, number: true);
	}

	// ----- the history

	private void KeepPast() => Keep("history", _past.Count == 0 ? null : string.Join('\u001E', _past.TakeLast(50).Select(e => e.Typed + '\u001F' + e.Result)));

	private void ListPast()
	{
		if (!Remembers)
		{
			return;
		}
		_list.Children.Clear();
		for (int i = _past.Count - 1; i >= 0; i--)
		{
			Entry e = _past[i];
			CalcLine line = new CalcLine(L, e.Typed, e.Result, delegate
			{
				Put(e.Typed);
				BackToWork();
			});
			line.ContextMenuOpening += delegate(object _, ContextMenuEventArgs a)
			{
				a.Handled = true;
				ContextMenu m = EntryMenu(e);
				m.PlacementTarget = line;
				m.IsOpen = true;
			};
			line.ContextMenu = new ContextMenu();   // (without one the event above does not come)
			_list.Children.Add(line);
		}
		_nothing.Visibility = _past.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
		_clears.IsEnabled = _past.Count > 0;
	}

	private ContextMenu EntryMenu(Entry e) => Menu(
		TaskbarContextMenu.Leaf("Work it out again", () => Put(e.Typed)),
		TaskbarContextMenu.Leaf("Use the result", delegate
		{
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
		return group.Length > 0 && group != Point ? shown.Replace(group, "") : shown;
	}

	private void Put(string typed)
	{
		_done = false;
		_box.Text = typed;
		_box.CaretIndex = typed.Length;
	}

	private void ClearPast()
	{
		_past.Clear();
		KeepPast();
		ListPast();
	}

	private void Recall(int way)
	{
		if (_past.Count == 0)
		{
			return;
		}
		int at = _recall < 0 ? _past.Count : _recall;
		at = Math.Clamp(at + way, 0, _past.Count);
		Put(at == _past.Count ? "" : _past[at].Typed);
		_recall = at == _past.Count ? -1 : at;
	}

	// ----- copying

	internal static Action<string>? CopyForTest;

	private void Copy(string s)
	{
		if (CopyForTest != null)
		{
			CopyForTest(s);
			return;
		}
		try
		{
			Clipboard.SetDataObject(s, copy: true);
		}
		catch (System.Runtime.InteropServices.ExternalException)
		{
			Say("The clipboard is held by another program.");
		}
	}

	private void CopyResult()
	{
		if (_now is { } n)
		{
			Copy(n.Text(Culture, minus: "-"));
		}
	}

	private void PasteNow()
	{
		try
		{
			Paste(Clipboard.GetDataObject()?.GetData(DataFormats.UnicodeText) as string);
		}
		catch (System.Runtime.InteropServices.ExternalException)
		{
			Say("The clipboard is held by another program.");
		}
	}

	// A number in the user's own format is taken as that (1,234 is more than a thousand where the comma stands between thousands).
	private void Paste(string? s)
	{
		s = s?.Trim();
		if (string.IsNullOrEmpty(s) || s.Length > 2000)
		{
			return;
		}
		string plain = s.Trim().TrimEnd('=').Trim();
		string group = Culture.NumberFormat.NumberGroupSeparator, point = Culture.NumberFormat.NumberDecimalSeparator;
		string one = plain.Replace('\u2212', '-').Replace('\u00A0', ' ').Replace('\u202F', ' ');
		string apart = group.Replace('\u00A0', ' ').Replace('\u202F', ' ').Replace('\u2019', '\'');
		if (apart.Length == 1 && System.Text.RegularExpressions.Regex.IsMatch(one, @"^-?\d{1,3}(" + System.Text.RegularExpressions.Regex.Escape(apart) + @"\d{3})+(" + System.Text.RegularExpressions.Regex.Escape(point) + @"\d*)?$"))
		{
			plain = one.Replace(apart, "");
		}
		bool number = System.Text.RegularExpressions.Regex.IsMatch(plain.Replace('\u2212', '-'), @"^-?[\d.,]+$");
		Insert(string.Concat(plain.Select(c => c switch { '-' => '\u2212', '*' => '\u00D7', '/' => '\u00F7', '\r' or '\n' or '\t' => ' ', _ => c })), number);
	}

	private ContextMenu DisplayMenu()
	{
		MenuItem Keyed(string word, string keys, Action act, bool can)
		{
			MenuItem i = TaskbarContextMenu.Leaf(word, act);
			(i.InputGestureText, i.IsEnabled) = (keys, can);
			return i;
		}
		return Menu(Keyed("Copy the result", "Ctrl+C", CopyResult, _now != null), Keyed("Copy what was typed", "", () => Copy(_box.Text), _box.Text.Length > 0), Keyed("Paste", "Ctrl+V", PasteNow, true), TaskbarContextMenu.Sep(), Keyed("Clear", "Esc", Clear, _box.Text.Length > 0));
	}

	// ----- keys

	protected override bool Pressed(Key key, bool ctrl, bool shift, bool alt)
	{
		if (ctrl && alt)
		{
			return false;
		}
		switch (key)
		{
		case System.Windows.Input.Key.Enter: Equal(); return true;
		case System.Windows.Input.Key.Escape: _keys["AC"].Flash(); Clear(); return true;
		case System.Windows.Input.Key.Back when !ctrl: Back(); return true;
		case System.Windows.Input.Key.Up: Recall(-1); return true;
		case System.Windows.Input.Key.Down: Recall(1); return true;
		case System.Windows.Input.Key.D1 when alt: Science(false); return true;
		case System.Windows.Input.Key.D2 when alt: Science(true); return true;
		case System.Windows.Input.Key.H when ctrl: ShowPast(!Remembers); return true;
		case System.Windows.Input.Key.L when ctrl: Memory(null); return true;
		case System.Windows.Input.Key.R when ctrl: Recall(); return true;
		case System.Windows.Input.Key.P when ctrl: Memory(1); return true;
		case System.Windows.Input.Key.Q when ctrl: Memory(-1); return true;
		case System.Windows.Input.Key.W when ctrl: Close(); return true;
		case System.Windows.Input.Key.C when ctrl && _box.SelectionLength == 0: CopyResult(); return true;
		case System.Windows.Input.Key.V when ctrl: PasteNow(); return true;
		case System.Windows.Input.Key.Left or System.Windows.Input.Key.Right or System.Windows.Input.Key.Home or System.Windows.Input.Key.End or System.Windows.Input.Key.Delete: _done = false; return false;
		}
		return false;
	}

	protected override void Over() => KeepPast();

	// ----- for the tests

	internal string QaTyped => _box.Text;

	internal string QaShown => _figure.Text;

	internal bool QaWords => _figure.Words;

	internal double QaFigure => _figure.QaSize;

	internal int QaPast => _past.Count;

	internal string QaMemory => _memory?.Text(CultureInfo.InvariantCulture) ?? "";

	internal TextBox QaBox => _box;

	internal bool QaKey(Key key, bool ctrl = false, bool shift = false, bool alt = false) => Pressed(key, ctrl, shift, alt);

	internal void QaPress(string word) => _keys[word].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

	internal void QaPaste(string s) => Paste(s);

	internal IEnumerable<CalcKey> QaKeys => _keys.Values;

	internal void QaMode(bool science, bool past)
	{
		Science(science);
		ShowPast(past);
	}

	internal void QaMenus()
	{
		DisplayMenu();
		EntryMenu(new Entry("1+1", "2"));
	}

	internal (double, double) QaWants => (Width, Height);
}
