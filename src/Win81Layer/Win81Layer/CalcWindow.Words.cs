#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Win81Layer;

// The programmer's side of the calculator: whole numbers of 8 to 64 bits in four bases at once.
internal sealed partial class CalcWindow
{
	private readonly CalcWords _words = new CalcWords();

	private int _base = 10, _bits = 64;

	private bool _signed = true;

	private BigInteger? _value;

	private StackPanel? _forms;

	private CalcBits? _bitsAt;

	private CalcSwitch _widths = null!, _signs = null!;

	private CalcWord Word => new CalcWord(_bits, _signed);

	private bool Fronted => Kept("front") == "1";

	private void ReadWord()
	{
		_base = Kept("base") switch { "16" => 16, "8" => 8, "2" => 2, _ => 10 };
		_bits = Kept("bits") switch { "8" => 8, "16" => 16, "32" => 32, _ => 64 };
		_signed = Kept("signed") != "0";
		(_words.Word, _words.Base) = (Word, _base);
	}

	private static readonly (int Of, string Name, string Key)[] Bases = { (16, "Hexadecimal", "F5"), (10, "Decimal", "F6"), (8, "Octal", "F7"), (2, "Binary", "F8") };

	private static readonly int[] Widths = { 8, 16, 32, 64 };

	private void WordParts()
	{
		_forms = new StackPanel();
		foreach ((int of, string name, string key) in Bases)
		{
			CalcForm f = new CalcForm(_paint, of, name, key, delegate
			{
				SetBase(of);
				BackToWork();
			}, () => CopyForm(of)) { On = of == _base };
			f.MouseRightButtonUp += delegate(object _, MouseButtonEventArgs e)
			{
				e.Handled = true;
				FormMenu(of).IsOpen = true;
			};
			_forms.Children.Add(f);
		}
		Forward(_forms, p => p.Forms);
		Forward(_bitsAt = new CalcBits(_paint, Turn), p => p.Bits);
		_widths = new CalcSwitch(_paint, "Bits", Widths.Select((w, i) => (w.ToString(CultureInfo.InvariantCulture), 0, $"{w} bits ({new[] { "F4", "F3", "F2", "F12" }[i]})")).ToArray(), Array.IndexOf(Widths, _bits), i => SetWord(Widths[i], _signed)) { WordSize = 12.0 };
		_signs = new CalcSwitch(_paint, "Sign", new[] { ("Signed", 0, "With a sign: the first bit means minus (F9)"), ("Unsigned", 0, "Without a sign (F9)") }, _signed ? 0 : 1, i => SetWord(_bits, i == 0)) { WordSize = 12.0 };
		Forward(_widths, p => p.Widths);
		Forward(_signs, p => p.Signs);
	}

	private CalcPad WordKeys()
	{
		CalcKey Name(string word, string name, string gives) => Write(CalcPart.Science, word, name, gives);
		CalcPad pad = new CalcPad(3,
			Name("AND", "And (&)", " AND "), Name("OR", "Or (|)", " OR "), Name("XOR", "Exclusive or (^)", " XOR "),
			Key(CalcPart.Science, "NOT", "Not: every bit turned (~)", Not), Name("<<", "Shift to the left (<)", " << "), Name(">>", "Shift to the right (>)", " >> "),
			Name("RoL", "Turn to the left: what falls out comes in at the other end", " RoL "), Name("RoR", "Turn to the right: what falls out comes in at the other end", " RoR "), Name("Ans", "The last answer", "ans"),
			Number("D"), Number("E"), Number("F"),
			Number("A"), Number("B"), Number("C"));
		return pad;
	}

	private CalcKey[] WordDigits()
	{
		CalcKey[] all =
		{
			ClearKey, BracketKey, Write(CalcPart.Act, "mod", "Rest of a division (%)", " mod "), Divided,
			Number("7"), Number("8"), Number("9"), Times,
			Number("4"), Number("5"), Number("6"), Minus,
			Number("1"), Number("2"), Number("3"), Plus,
			Number("0"), Key(CalcPart.Digit, "\u00B1", "The other sign", Negate), BackKey, EqualKey
		};
		Alive();
		return all;
	}

	// Only the digits of the base that is typed.
	private void Alive()
	{
		foreach ((string word, CalcKey k) in _keys)
		{
			if (word.Length == 1 && CalcWords.Digit(word[0]) is < 16 and int d)
			{
				k.IsEnabled = d < _base;
			}
		}
	}

	private static bool GoesOn(string s) => s.Length > 0 && (s[0] is '+' or '\u2212' or '\u00D7' or '\u00F7' or '<' or '>' || s is "AND" or "OR" or "XOR" or "mod" or "RoL" or "RoR");

	private void TypedWord(char c)
	{
		(string? s, string key) = c switch
		{
			'&' => (" AND ", "AND"),
			'|' => (" OR ", "OR"),
			'^' => (" XOR ", "XOR"),
			'<' => (" << ", "<<"),
			'>' => (" >> ", ">>"),
			'%' => (" mod ", "mod"),
			'*' => ("\u00D7", "\u00D7"),
			'/' => ("\u00F7", "\u00F7"),
			'-' or '\u2212' => ("\u2212", "\u2212"),
			'+' => ("+", "+"),
			'(' or ')' => (c.ToString(), "( )"),
			'\u00D7' or '\u00F7' => (c.ToString(), c.ToString()),
			_ => ((string?)null, "")
		};
		if (s != null)
		{
			// (<<, >>, && and || as they are written in programs: the first of the two was enough)
			if (_done || c is not ('<' or '>' or '&' or '|') || !_box.Text.Substring(0, _box.SelectionStart).EndsWith(s, StringComparison.Ordinal))
			{
				Insert(s);
			}
			Flash(key);
			return;
		}
		switch (c)
		{
		case '=' or '\r' or '\n': Equal(); return;
		case '~' or '!': Flash("NOT"); Not(); return;
		}
		if (CalcWords.Digit(c) < _base)
		{
			string digit = char.ToUpperInvariant(c).ToString();
			Flash(digit);
			PutDigit(digit);
		}
	}

	// A digit that would make the number longer than its bits does not go in.
	private void PutDigit(string digit)
	{
		(string text, int at, bool done) = (_box.Text, _box.SelectionStart, _done);
		Insert(digit);
		try
		{
			_words.Read(_box.Text, unfinished: true);
		}
		catch (CalcTrouble trouble) when (trouble.Words.StartsWith("Does not fit", StringComparison.Ordinal))
		{
			_box.Text = text;
			_box.CaretIndex = at;
			_done = done;
			_figure!.Shake();
		}
		catch (CalcTrouble)
		{
		}
	}

	private bool Single => _done || (_box.Text.Trim() is { Length: > 0 } t && t.TrimStart('\u2212').All(char.IsAsciiLetterOrDigit) && t != "ans");

	// Turns the number that stands there, or is written before the next one.
	private void Not()
	{
		if (Single && _value != null)
		{
			string t = "NOT " + Word.Text(_value.Value, _base);
			Put(t);
			Equal();
		}
		else
		{
			Insert("NOT ");
		}
	}

	private void Negate()
	{
		if (Single && _value is { } v)
		{
			Put(Word.Text(Word.Wrap(-v), _base));
		}
		else
		{
			Insert("\u2212");
		}
	}

	private void Turn(int bit)
	{
		Put(Word.Text(Word.Wrap((_value ?? BigInteger.Zero) ^ (BigInteger.One << bit)), _base));
		BackToWork();
	}

	private void SetBase(int of)
	{
		if (_base != of)
		{
			Rewrite(of, _bits, _signed);
			Keep("base", of == 10 ? null : of.ToString(CultureInfo.InvariantCulture));
			foreach (CalcForm f in _forms!.Children)
			{
				f.On = f.Base == of;
			}
			Alive();
		}
	}

	private void SetWord(int bits, bool signed)
	{
		if ((bits, signed) != (_bits, _signed))
		{
			bool lines = bits == 64 != (_bits == 64);
			Rewrite(_base, bits, signed);
			Keep("bits", bits == 64 ? null : bits.ToString(CultureInfo.InvariantCulture));
			Keep("signed", signed ? null : "0");
			(_widths.On, _signs.On) = (Array.IndexOf(Widths, bits), signed ? 0 : 1);
			if (lines)
			{
				_desk.Again();
			}
		}
		BackToWork();
	}

	// What stands there, in another base or another word.
	private void Rewrite(int of, int bits, bool signed)
	{
		CalcWords before = new CalcWords { Base = _base, Word = Word };
		(bool done, bool single, BigInteger? value) = (_done, Single, _value);
		string text = _box.Text;
		(_base, _bits, _signed) = (of, bits, signed);
		(_words.Base, _words.Word) = (of, Word);
		_own = true;
		_box.Text = text.Length == 0 ? "" : single && !done && value is { } v ? Word.Text(Word.Wrap(v), of) : CalcWords.Again(text, before, _words);
		_own = false;
		_box.CaretIndex = _box.Text.Length;
		if (done && value is { } had)
		{
			StaysWord(had);
			return;
		}
		Changed();
	}

	// A result that stands there, in the base and the word that are on now. It is not worked out again: "ans" in its line means the one
	// before it.
	private void StaysWord(BigInteger n)
	{
		n = Word.Wrap(n);
		(_value, _done) = (n, true);
		_figure!.Show(Word.Text(n, _base, Culture), words: false, done: true);
		ShowForms(n);
	}

	private void ChangedWord()
	{
		string text = _box.Text;
		if (!AsksLast(text))
		{
			_ansWord = default;
		}
		_words.Last = _ansWord.Has ? _ansWord.Is : _lastWord;
		try
		{
			_value = _words.Read(text, unfinished: true);
			_figure!.Show(Word.Text(_value ?? BigInteger.Zero, _base, Culture), words: false, done: text.Length == 0);
			ShowForms(_value ?? BigInteger.Zero);
		}
		catch (CalcTrouble)
		{
			_value = null;
			_figure!.Show(_figure.Words ? "0" : _figure.Text, words: false, done: false);
		}
	}

	private void ShowForms(BigInteger n)
	{
		foreach (CalcForm f in _forms!.Children)
		{
			f.Text = Word.Text(n, f.Base, Culture);
		}
		_bitsAt!.Show(Word.Raw(n), _bits);
	}

	private bool EqualWord(string text)
	{
		_words.Last = _ansWord.Has ? _ansWord.Is : _lastWord;
		if (_words.Read(text) is not { } n)
		{
			return false;
		}
		_ansWord = AsksLast(text) ? (true, _words.Last) : default;
		(_value, _lastWord, _done, _recall) = (n, n, true, -1);
		string shown = Word.Text(n, _base, Culture);
		_figure!.Show(shown, words: false, done: true);
		ShowForms(n);
		Rise();
		Add(new Entry(text, shown, _base));
		_box.CaretIndex = _box.Text.Length;
		return true;
	}

	// ----- copied and pasted

	private string WordCopied(BigInteger n, int of)
	{
		string s = Word.Text(n, of).Replace('\u2212', '-');
		return Fronted ? CalcWord.Front(of) + s : s;
	}

	private void CopyForm(int of)
	{
		if (Copy(WordCopied(_value ?? BigInteger.Zero, of)))
		{
			_copied?.Say();
		}
		BackToWork();
	}

	private ContextMenu FormMenu(int of)
	{
		BigInteger n = _value ?? BigInteger.Zero;
		string s = Word.Text(n, of).Replace('\u2212', '-'), name = Bases.First(b => b.Of == of).Name;
		List<object> rows = new List<object> { TaskbarContextMenu.Leaf("Copy " + Cut(s), () => Copy(s)) };
		if (of != 10)
		{
			rows.Add(TaskbarContextMenu.Leaf("Copy " + Cut(CalcWord.Front(of) + s), () => Copy(CalcWord.Front(of) + s)));
		}
		rows.Add(TaskbarContextMenu.Sep());
		rows.Add(Keyed(TaskbarContextMenu.Choice($"Type in {name.ToLowerInvariant()}", of == _base, () => SetBase(of)), Bases.First(b => b.Of == of).Key));
		rows.Add(TaskbarContextMenu.Check("Copy with 0x or 0b in front", Fronted, on => Keep("front", on ? "1" : null)));
		return Menu(rows.ToArray());

		static string Cut(string s) => s.Length > 28 ? s.Substring(0, 26) + "\u2026" : s;
	}

	private void PasteWord(string s)
	{
		if (CalcWords.Foreign(s, _base) is (BigInteger n, _))
		{
			if (n > Word.Mask || n < -(BigInteger.One << (_bits - 1)))
			{
				Tell($"Does not fit in {_bits} bits");
				return;
			}
			Insert(Word.Text(Word.Wrap(n), _base), number: true);
			return;
		}
		// (an expression: if it makes sense as it is)
		try
		{
			_words.Read(s, unfinished: true);
			Insert(string.Concat(s.Select(c => c switch { '-' => '\u2212', '*' => '\u00D7', '/' => '\u00F7', '\r' or '\n' or '\t' => ' ', _ => c })));
		}
		catch (CalcTrouble trouble)
		{
			Tell(s.Any(char.IsAsciiDigit) && s.All(c => char.IsAsciiDigit(c) || c is '.' or ',' or '-' or '\u2212' or ' ') ? "Only whole numbers" : trouble.Words);
		}
	}

	private bool PressedWord(Key key, bool ctrl, bool alt)
	{
		if (ctrl || alt)
		{
			return false;
		}
		switch (key)
		{
		case System.Windows.Input.Key.F5: SetBase(16); return true;
		case System.Windows.Input.Key.F6: SetBase(10); return true;
		case System.Windows.Input.Key.F7: SetBase(8); return true;
		case System.Windows.Input.Key.F8: SetBase(2); return true;
		case System.Windows.Input.Key.F4: SetWord(8, _signed); return true;
		case System.Windows.Input.Key.F3: SetWord(16, _signed); return true;
		case System.Windows.Input.Key.F2: SetWord(32, _signed); return true;
		case System.Windows.Input.Key.F12: SetWord(64, _signed); return true;
		case System.Windows.Input.Key.F9: SetWord(_bits, !_signed); return true;
		}
		return false;
	}

	// ----- for the tests

	internal string QaForm(int of) => _forms!.Children.Cast<CalcForm>().First(f => f.Base == of).Text;

	internal void QaBase(int of) => _forms!.Children.Cast<CalcForm>().First(f => f.Base == of).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

	internal void QaCopyForm(int of) => CopyForm(of);

	internal void QaWord(int bits, bool signed) => SetWord(bits, signed);

	internal CalcBits QaBits => _bitsAt!;

	internal void QaFront(bool on) => Keep("front", on ? "1" : null);

	internal void QaFormMenu() => FormMenu(16);
}
