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

// The calculator: what is typed stands in a small line, its result live below it. This part: the window, its modes and sizes, typing
// and the result. What it is made of is in CalcWindow.Parts.cs, the programmer's side in CalcWindow.Words.cs, the units in
// CalcWindow.Units.cs, the history in CalcWindow.Past.cs.
internal sealed partial class CalcWindow : SmallApp
{
	private readonly CalcReader _reader = new CalcReader();

	private static readonly Dictionary<string, CalcNumber> Written = new Dictionary<string, CalcNumber>();

	private static CalcNumber? _memory;

	private TextBox _box = null!;      // the one that is typed in

	private CalcFigure? _figure;       // (the converter has none)

	private CalcNumber? _now;          // the result that is shown

	private bool _done, _second, _own;

	private int _recall = -1;

	private CalcMode _mode;

	private CalcWindow(StyleKind? kind = null, bool? glass = null, long began = 0) : base("calc", "Calculator", "calc.exe", 320.0, 480.0, 200.0, 200.0, canEnlarge: true, kind: kind, glass: glass, began: began)
	{
		_full = new PhotosFull(this);
		_reader.Degrees = Kept("angle") != "rad";
		_reader.Known = word => word.Length > 14 && Written.TryGetValue(word, out CalcNumber n) ? n : null;
		_mode = Kept("mode") switch { "basic" => CalcMode.Basic, "science" => CalcMode.Science, "programmer" => CalcMode.Programmer, "convert" => CalcMode.Convert, _ => Kept("science") == "1" ? CalcMode.Science : CalcMode.Basic };
		ReadPast();
		ReadWord();
		Dress();
		Fits();
		Topmost = OnTop;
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

	private bool Remembers => Kept("past") == "1";

	private bool OnTop => Kept("top") == "1";

	// ----- size: one for each mode, and the history beside it has its own width

	private Size _given;   // what the window was given last; another size is one the user chose

	private double Beside => Remembers ? CalcPlan.PastWide : 0.0;

	private static string NameOf(CalcMode m) => m switch { CalcMode.Science => "science", CalcMode.Programmer => "programmer", CalcMode.Convert => "convert", _ => "basic" };

	private void KeepSize()
	{
		if (!IsVisible || _full.On || ActualWidth <= 0.0)
		{
			return;
		}
		// (enlarged: the size it goes back to)
		Size now = WindowState == WindowState.Normal ? new Size(ActualWidth, ActualHeight) : RestoreBounds is { IsEmpty: false } r ? r.Size : _given;
		if (Math.Abs(now.Width - _given.Width) > 1.5 || Math.Abs(now.Height - _given.Height) > 1.5)
		{
			Keep("size." + NameOf(_mode), (now.Width - Beside).ToString("0", CultureInfo.InvariantCulture) + "x" + now.Height.ToString("0", CultureInfo.InvariantCulture));
		}
	}

	private void Fits()
	{
		Size least = CalcPlan.Least(_mode), size = CalcPlan.Usual(Kind, _mode);
		string[] kept = (Kept("size." + NameOf(_mode)) ?? "").Split('x');
		if (kept.Length == 2 && double.TryParse(kept[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double a) && double.TryParse(kept[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double b))
		{
			size = new Size(Math.Clamp(a, least.Width, 4000.0), Math.Clamp(b, least.Height, 4000.0));
		}
		if (_full.On)
		{
			return;   // (when it ends)
		}
		MinWidth = MinHeight = 0.0;
		_given = new Size(size.Width + Beside, size.Height);
		if (IsVisible && !AppsKept.Qa && WindowState == WindowState.Normal && PresentationSource.FromVisual(this) is { CompositionTarget: { } target })
		{
			// not over the edges of the screen it is on
			System.Drawing.Rectangle s = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle).WorkingArea;
			double k = target.TransformToDevice.M11;
			_given = new Size(Math.Min(_given.Width, s.Width / k - 16.0), Math.Min(_given.Height, s.Height / k - 16.0));
			(double right, double foot) = (s.Right / k - 8.0, s.Bottom / k - 8.0);
			if (Left + _given.Width > right)
			{
				Left = Math.Max(s.Left / k, right - _given.Width);
			}
			if (Top + _given.Height > foot)
			{
				Top = Math.Max(s.Top / k, foot - _given.Height);
			}
		}
		(Width, Height) = (_given.Width, _given.Height);
		(MinWidth, MinHeight) = (Math.Min(least.Width + Beside, _given.Width), Math.Min(least.Height, _given.Height));
	}

	// ----- the modes

	// What stood there when the mode was left or the window was made anew. A result is kept as the number it is: read again, "ans" in its
	// line would be the result itself.
	private (string Text, bool Done, CalcNumber? Value) _calcWas = ("", false, null);

	private (string Text, bool Done, System.Numerics.BigInteger? Value) _wordWas = ("", false, null);

	private CalcNumber? _last;   // the last answer

	private System.Numerics.BigInteger? _lastWord;

	// What "ans" means in the line that stands there, when that is not the last answer any more: the line was finished with it, and its own
	// result is the last answer now. Read again (degrees to radians, or put right) it still means the one before.
	private (bool Has, CalcNumber? Is) _ansHere;

	private (bool Has, System.Numerics.BigInteger? Is) _ansWord;

	// (another line begins; in the converter that of the calculator stays as it was)
	private void NewLine()
	{
		if (_mode == CalcMode.Programmer)
		{
			_ansWord = default;
		}
		else if (_mode != CalcMode.Convert)
		{
			_ansHere = default;
		}
	}

	private static bool AsksLast(string text) => text.Contains("ans", StringComparison.OrdinalIgnoreCase);

	private void Go(CalcMode to)
	{
		if (to == _mode)
		{
			BackToWork();
			return;
		}
		KeepSize();
		EndPick();
		int way = to > _mode ? 1 : -1;
		bool words = _mode == CalcMode.Programmer;
		if (words)
		{
			_wordWas = (_box.Text, _done, _value);
			if (to != CalcMode.Convert && _box.Text.Length > 0 && _value is { } v)
			{
				_calcWas = (Plain(CalcNumber.Of(v)), false, null);   // (the number goes along into the other mode)
			}
		}
		else if (_mode != CalcMode.Convert)
		{
			_calcWas = (_box.Text, _done, _now);
			if (to == CalcMode.Programmer && _box.Text.Length > 0 && _now is { Whole: true } n && n.Up >= Word.Least && n.Up <= Word.Most)
			{
				_wordWas = (Word.Text(n.Up, _base), false, null);
			}
		}
		_mode = to;
		Keep("mode", NameOf(to));
		Keep("science", null);
		Parts();
		Fits();
		_switch.On = (int)to;
		_desk.Again();
		Come(way);
		BackToWork();
	}

	private void ShowPast(bool on)
	{
		KeepSize();
		Keep("past", on ? "1" : null);
		PutPast();
		Fits();
		Marks();
		_desk.Again();
		BackToWork();
	}

	private void StayOnTop(bool on)
	{
		Keep("top", on ? "1" : null);
		Topmost = on || _full.On;
	}

	protected override void BackToWork()
	{
		if (_pick != null)
		{
			_pick.Box.Focus();
		}
		else
		{
			_box.Focus();
		}
	}

	// ----- full screen: the whole screen with the bars of the shell on it

	private readonly PhotosFull _full;

	private (CalcMode Mode, bool Past) _fullFrom;

	internal void Full()
	{
		EndPick();
		if (_full.On)
		{
			_full.End();
			Topmost = OnTop;
			PutBar();
			if (_fullFrom != (_mode, Remembers))
			{
				Fits();
			}
			else
			{
				(MinWidth, MinHeight) = (Math.Min(CalcPlan.Least(_mode).Width + Beside, _given.Width), Math.Min(CalcPlan.Least(_mode).Height, _given.Height));
			}
		}
		else
		{
			KeepSize();
			_fullFrom = (_mode, Remembers);
			MinWidth = MinHeight = 0.0;
			_full.Begin(null, Host);
			if (!_full.On)
			{
				return;
			}
			Ground();
			PutBar();
		}
		_desk.Again();
		BackToWork();
	}

	// Behind it lies the window's own page and not black: glass where the window has glass.
	private void Ground()
	{
		if (_full.On && Content is Grid { Children: { Count: > 0 } all } && all[0] is Border { Child: null } cover)
		{
			cover.Background = Kind == StyleKind.Windows11 ? L.Bar : L.Page;
		}
	}

	protected override void OnContentChanged(object oldContent, object newContent)
	{
		base.OnContentChanged(oldContent, newContent);
		if (newContent is Grid && _full is { On: true })
		{
			_full.Cover(null, Host);   // (another style was chosen while it fills the screen)
			Ground();
		}
	}

	// Another scaling (the window came to another screen): all lines are drawn for it anew.
	protected override void OnDpiChanged(DpiScale before, DpiScale now)
	{
		base.OnDpiChanged(before, now);
		Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, (Action)delegate
		{
			if (!IsOver)
			{
				Dress();
			}
		});
	}

	// ----- typing

	// The letter on the same key of a Greek keyboard: FF and sin are typed without changing the language. (The P key gives the pi sign,
	// which is meant as often.)
	private static char Latin(char c)
	{
		if (c == '\u03A0')
		{
			return '\u03C0';
		}
		const string greek = "\u03B1\u03B2\u03C8\u03B4\u03B5\u03C6\u03B3\u03B7\u03B9\u03BE\u03BA\u03BB\u03BC\u03BD\u03BF\u03C1\u03C3\u03C4\u03B8\u03C9\u03C2\u03C7\u03C5\u03B6", latin = "abcdefghijklmnorstuvwxyz";
		int at = greek.IndexOf(char.ToLowerInvariant(c));
		return at < 0 ? c : char.IsUpper(c) ? char.ToUpperInvariant(latin[at]) : latin[at];
	}

	// What is missing of a name on such a keyboard: its Q key gives a semicolon (sqrt), and pi is there with its first letter.
	private char Named(char c)
	{
		string before = _done ? "" : _box.Text.Substring(0, _box.SelectionStart);
		return c == ';' && before.EndsWith('s') ? 'q' : c == ';' && before.EndsWith('S') ? 'Q' : c is 'i' or 'I' && before.EndsWith('\u03C0') ? '\0' : c;
	}

	private void Typed(char c)
	{
		c = Latin(c);
		if (_mode == CalcMode.Programmer)
		{
			TypedWord(c);
			return;
		}
		c = Named(c);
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
		Flash(c == '^' ? "x\u02B8" : c == '!' ? "x!" : c is '(' or ')' ? "( )" : c.ToString());
	}

	private void Flash(string key)
	{
		if (_keys.TryGetValue(key, out CalcKey? k))
		{
			k.Flash();
		}
	}

	// At the caret. After a result a sign goes on with it, and anything else begins anew.
	// number: a whole number comes in (from the memory, the history, the clipboard); its minus is no sign that goes on.
	private void Insert(string s, bool number = false)
	{
		_recall = -1;
		// (as one change: the field waits for the screen after each, and it is one step for Ctrl+Z)
		using (_box.DeclareChangeBlock())
		{
			Put(s, number);
		}
	}

	private void Put(string s, bool number)
	{
		if (_done)
		{
			string begins = "";
			if (_mode == CalcMode.Programmer)
			{
				begins = !number && _value is { } v && GoesOn(s.Trim()) ? Word.Text(v, _base) : "";
			}
			else if (!number && _now != null && s.Trim() is { Length: > 0 } t && (t[0] is '+' or '\u2212' or '\u00D7' or '\u00F7' or '^' or '%' or '!' or '\u00B2' or '\u00B3' or '\u207B' || t == "mod"))
			{
				begins = Plain(_now!.Value);
				if (begins[0] == '\u2212' && t[0] is '^' or '!' or '\u00B2' or '\u00B3' or '\u207B')
				{
					begins = "(" + begins + ")";   // (without it the sign would stay outside the power)
				}
			}
			_done = false;
			NewLine();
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

	private static readonly string[] Whole = CalcReader.Functions.Select(f => f + "(").Concat(new[] { "log\u2082(", "sin\u207B\u00B9(", "cos\u207B\u00B9(", "tan\u207B\u00B9(", " mod ", "ans", "\u207B\u00B9", " AND ", " OR ", " XOR ", " RoL ", " RoR ", " << ", " >> ", "NOT " }).ToArray();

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
		foreach (string word in Whole)
		{
			if (before.EndsWith(word, StringComparison.Ordinal) && word.Length > n)
			{
				n = word.Length;
			}
		}
		using (_box.DeclareChangeBlock())
		{
			_box.Select(at - n, n);
			_box.SelectedText = "";
		}
	}

	private void Clear()
	{
		(_done, _recall) = (false, -1);
		if (_box.Text.Length == 0)
		{
			Changed();   // (words about what could not be worked out go too)
		}
		_box.Text = "";
	}

	// The bracket that is meant here: one that closes when one is open and something stands in it.
	private void Brackets()
	{
		string before = _done ? "" : _box.Text.Substring(0, _box.SelectionStart);
		int open = before.Count(c => c == '(') - before.Count(c => c == ')');
		char last = before.TrimEnd().LastOrDefault();
		bool name = _mode == CalcMode.Programmer && !before.EndsWith("ans", StringComparison.Ordinal) && (before.EndsWith(' ') || before.EndsWith("NOT", StringComparison.Ordinal));
		Insert(open > 0 && !name && (char.IsAsciiLetterOrDigit(last) || last is ')' or '%' or '!' or '\u03C0' or '\u00B2' or '\u00B3' or '\u00B9' or '.' or ',') ? ")" : "(");
	}

	private void Second()
	{
		_second = !_second;
		SecondNow();
	}

	private void SecondNow()
	{
		_keys["2nd"].On = _second;
		foreach ((string key, string gave, string other, string gives) in new[]
		{
			("sin", "sin(", "sin\u207B\u00B9", "sin\u207B\u00B9("), ("cos", "cos(", "cos\u207B\u00B9", "cos\u207B\u00B9("), ("tan", "tan(", "tan\u207B\u00B9", "tan\u207B\u00B9("),
			("ln", "ln(", "sinh", "sinh("), ("log", "log(", "cosh", "cosh("), ("log\u2082", "log\u2082(", "tanh", "tanh("), ("Ans", "ans", "|x|", "abs("), ("x\u00B2", "\u00B2", "x\u00B3", "\u00B3")
		})
		{
			CalcKey k = _keys[key];
			(k.Word, k.Gives) = _second ? (other, gives) : (key, gave);
			k.Named(k.Word switch { "Ans" => "The last answer", "|x|" => "Without its sign", "x\u00B2" => "Squared", "x\u00B3" => "Cubed", string word => word });
		}
	}

	private void Angle()
	{
		_reader.Degrees = !_reader.Degrees;
		Keep("angle", _reader.Degrees ? null : "rad");
		if (_keys.TryGetValue("angle", out CalcKey? k))
		{
			k.Word = _reader.Degrees ? "Deg" : "Rad";
		}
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
		if (_mode == CalcMode.Programmer)
		{
			ChangedWord();
			return;
		}
		if (_mode == CalcMode.Convert)
		{
			Across();
			return;
		}
		string text = _box.Text;
		if (!AsksLast(text))
		{
			_ansHere = default;
		}
		_reader.Last = _ansHere.Has ? _ansHere.Is : _last;
		try
		{
			_now = _reader.Read(text, unfinished: true);
			_figure!.Show(_now is { } n ? n.Text(Culture, groups: true) : "0", words: false, done: text.Length == 0);
		}
		catch (CalcTrouble)
		{
			// (told when it is asked for; until then the last number that made sense stays)
			_now = null;
			_figure!.Show(_figure.Words ? "0" : _figure.Text, words: false, done: false);
		}
		Fewer();
	}

	private bool Equal()
	{
		Flash("=");
		string text = _box.Text.Trim();
		if (text.Length == 0 || _done)
		{
			return false;
		}
		try
		{
			switch (_mode)
			{
			case CalcMode.Programmer:
				return EqualWord(text);
			case CalcMode.Convert:
				return EqualUnit(text);
			}
			_reader.Last = _ansHere.Has ? _ansHere.Is : _last;
			if (_reader.Read(text) is not { } n)
			{
				return false;
			}
			_ansHere = AsksLast(text) ? (true, _reader.Last) : default;
			(_now, _last, _done, _recall) = (n, n, true, -1);
			string shown = n.Text(Culture, groups: true);
			_figure!.Show(shown, words: false, done: true);
			Rise();
			Add(new Entry(text, shown));
			_box.CaretIndex = _box.Text.Length;
			Fewer();
			return true;
		}
		catch (CalcTrouble trouble)
		{
			(_now, _value) = (null, null);
			Tell(trouble.Words);
			Fewer();
			return false;
		}
	}

	private void Tell(string words)
	{
		if (_figure != null)
		{
			_figure.Show(words, words: true, done: true);
			_figure.Shake();
		}
		else
		{
			SayRatio(words, trouble: true);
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
		if (_mode is CalcMode.Programmer or CalcMode.Convert)
		{
			return;
		}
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
				Tell(trouble.Words);
			}
			_done = _box.Text.Length > 0;   // (the next number begins anew)
		}
		Fewer();
		_needMemory[1].ToolTip = _memory is { } m ? "Put the memory in (Ctrl+R)\n" + m.Text(Culture, groups: true) : "Put the memory in (Ctrl+R)";
	}

	private void Recall()
	{
		if (_memory is { } m && _mode is CalcMode.Basic or CalcMode.Science)
		{
			Insert(Plain(m), number: true);
		}
	}

	// ----- copying

	internal static Action<string>? CopyForTest;

	private bool Copy(string s)
	{
		if (CopyForTest != null)
		{
			CopyForTest(s);
			return true;
		}
		try
		{
			Clipboard.SetDataObject(s, copy: true);
			return true;
		}
		catch (System.Runtime.InteropServices.ExternalException)
		{
			Say("The clipboard is held by another program.");
			return false;
		}
	}

	private string? Result => _mode == CalcMode.Programmer ? _value is { } v ? WordCopied(v, _base) : null : _mode == CalcMode.Convert ? Converted?.Short(12).Text(Culture, minus: "-") : _now?.Text(Culture, minus: "-");

	private void CopyResult()
	{
		if (Result is { } s && Copy(s))
		{
			_copied?.Say();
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

	// Numbers in the user's own format are taken as that, each of them (1,234 is more than a thousand where the comma stands between
	// thousands; 0,125 is not, for no number with thousands begins with a zero). A sign of money is left out.
	private void Paste(string? s)
	{
		s = s?.Trim();
		if (string.IsNullOrEmpty(s) || s.Length > 2000)
		{
			return;
		}
		if (_mode == CalcMode.Programmer)
		{
			PasteWord(s);
			return;
		}
		string plain = string.Concat(s.Trim().TrimEnd('=').Where(c => char.GetUnicodeCategory(c) != UnicodeCategory.CurrencySymbol)).Trim();
		if (plain.Length == 0)
		{
			return;
		}
		string group = Culture.NumberFormat.NumberGroupSeparator, point = Culture.NumberFormat.NumberDecimalSeparator;
		string one = plain.Replace('\u2212', '-').Replace('\u00A0', ' ').Replace('\u202F', ' ');
		string apart = group.Replace('\u00A0', ' ').Replace('\u202F', ' ').Replace('\u2019', '\'');
		if (apart.Length == 1)
		{
			// (one with a power of ten behind it has no thousands: 1.234E+5 comes from a program and not from a hand)
			(string g, string p) = (System.Text.RegularExpressions.Regex.Escape(apart), System.Text.RegularExpressions.Regex.Escape(point));
			plain = System.Text.RegularExpressions.Regex.Replace(one, @"(?<![\d.,])[1-9]\d{0,2}(?:" + g + @"\d{3})+(?:" + p + @"\d*)?(?![\d.,]|[eE][+-]?\d)", m => m.Value.Replace(apart, ""));
		}
		bool number = System.Text.RegularExpressions.Regex.IsMatch(plain.Replace('\u2212', '-'), @"^-?[\d.,]+$");
		Insert(string.Concat(plain.Select(c => c switch { '-' => '\u2212', '*' => '\u00D7', '/' => '\u00F7', '\r' or '\n' or '\t' => ' ', _ => c })), number);
	}

	// ----- keys

	protected override bool Pressed(Key key, bool ctrl, bool shift, bool alt)
	{
		if (ctrl && alt)
		{
			return false;
		}
		if (_pick != null)
		{
			switch (key)
			{
			case System.Windows.Input.Key.Escape: EndPick(); return true;
			case System.Windows.Input.Key.Enter: _pick.Take(); return true;
			case System.Windows.Input.Key.Up: _pick.Aim(-1); return true;
			case System.Windows.Input.Key.Down: _pick.Aim(1); return true;
			case System.Windows.Input.Key.PageUp: _pick.Aim(-6); return true;
			case System.Windows.Input.Key.PageDown: _pick.Aim(6); return true;
			case System.Windows.Input.Key.F11: Full(); return true;
			case System.Windows.Input.Key.W when ctrl: Close(); return true;
			case System.Windows.Input.Key.D1 or System.Windows.Input.Key.D2 or System.Windows.Input.Key.D3 or System.Windows.Input.Key.D4 when alt: break;
			default: return false;
			}
		}
		if (_find is { IsKeyboardFocused: true })
		{
			switch (key)
			{
			case System.Windows.Input.Key.Escape: _find.Text = ""; BackToWork(); return true;
			case System.Windows.Input.Key.F11: Full(); return true;
			default: if (!alt && !(ctrl && key is System.Windows.Input.Key.H or System.Windows.Input.Key.W)) { return false; } break;
			}
		}
		if (_mode == CalcMode.Programmer && PressedWord(key, ctrl, alt) || _mode == CalcMode.Convert && PressedUnit(key, ctrl, shift, alt))
		{
			return true;
		}
		switch (key)
		{
		case System.Windows.Input.Key.Enter: Equal(); return true;
		case System.Windows.Input.Key.Escape:
			if (_full.On && _box.Text.Length == 0 && _figure is not { Words: true })
			{
				Full();   // (nothing to clear: out of the full screen)
				return true;
			}
			Flash("AC");
			Clear();
			return true;
		case System.Windows.Input.Key.F11: Full(); return true;
		case System.Windows.Input.Key.Back when !ctrl: Flash("\uE750"); Back(); return true;
		case System.Windows.Input.Key.Up: Recall(-1); return true;
		case System.Windows.Input.Key.Down: Recall(1); return true;
		case System.Windows.Input.Key.D1 or System.Windows.Input.Key.NumPad1 when alt: Go(CalcMode.Basic); return true;
		case System.Windows.Input.Key.D2 or System.Windows.Input.Key.NumPad2 when alt: Go(CalcMode.Science); return true;
		case System.Windows.Input.Key.D3 or System.Windows.Input.Key.NumPad3 when alt: Go(CalcMode.Programmer); return true;
		case System.Windows.Input.Key.D4 or System.Windows.Input.Key.NumPad4 when alt: Go(CalcMode.Convert); return true;
		case System.Windows.Input.Key.H when ctrl: ShowPast(!Remembers); return true;
		case System.Windows.Input.Key.T when ctrl: StayOnTop(!OnTop); return true;
		case System.Windows.Input.Key.L when ctrl: Flash("MC"); Memory(null); return true;
		case System.Windows.Input.Key.R when ctrl: Flash("MR"); Recall(); return true;
		case System.Windows.Input.Key.P when ctrl: Flash("M+"); Memory(1); return true;
		case System.Windows.Input.Key.Q when ctrl: Flash("M\u2212"); Memory(-1); return true;
		case System.Windows.Input.Key.W when ctrl: Close(); return true;
		case System.Windows.Input.Key.C when ctrl && _box.SelectionLength == 0: CopyResult(); return true;
		case System.Windows.Input.Key.V when ctrl: PasteNow(); return true;
		case System.Windows.Input.Key.F10 when shift: DisplayMenu().IsOpen = true; return true;
		case System.Windows.Input.Key.Apps: DisplayMenu().IsOpen = true; return true;
		case System.Windows.Input.Key.Left or System.Windows.Input.Key.Right or System.Windows.Input.Key.Home or System.Windows.Input.Key.End or System.Windows.Input.Key.Delete: _done = false; return false;
		}
		return false;
	}

	protected override bool MayClose()
	{
		KeepSize();
		return true;
	}

	protected override void Over()
	{
		_full.Forget();
		_copied?.Stop();
		KeepPast();
	}

	// ----- for the tests

	internal bool? QaHolds;   // (as if the line had the keyboard: no test takes it)

	internal string QaTyped => _box.Text;

	internal string QaShown => _figure?.Text ?? "";

	internal bool QaWords => _figure is { Words: true };

	internal CalcFigure? QaFigureAt => _figure;

	internal double QaFigure => _figure?.QaSize ?? 0.0;

	internal int QaPast => _past.Count;

	internal string QaMemory => _memory?.Text(CultureInfo.InvariantCulture) ?? "";

	internal TextBox QaBox => _box;

	internal bool QaKey(Key key, bool ctrl = false, bool shift = false, bool alt = false) => Pressed(key, ctrl, shift, alt);

	internal void QaPress(string word) => _keys[word].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

	internal void QaPaste(string s) => Paste(s);

	internal IEnumerable<CalcKey> QaKeys => _keys.Values;

	internal CalcKey QaKeyOf(string word) => _keys[word];

	internal CalcDesk QaDesk => _desk;

	internal CalcSwitch QaSwitch => _switch;

	internal FrameworkElement[] QaBar => new[] { _switch, (FrameworkElement)_tools };

	internal CalcMode QaModeNow => _mode;

	internal bool QaFull => _full.On;

	internal bool QaCopied => _copied is { Says: true };

	internal void QaMode(bool science, bool past)
	{
		Go(science ? CalcMode.Science : CalcMode.Basic);
		if (Remembers != past)
		{
			ShowPast(past);
		}
	}

	internal void QaMode(CalcMode mode, bool past)
	{
		Go(mode);
		if (Remembers != past)
		{
			ShowPast(past);
		}
	}

	internal void QaMenus()
	{
		DisplayMenu();
		More();
		EntryMenu(new Entry("1+1", "2"));
	}

	internal (double, double) QaWants => (Width, Height);
}
