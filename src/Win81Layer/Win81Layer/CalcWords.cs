#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;

namespace Win81Layer;

// A whole number of so many bits, with or without a sign, as a processor has it.
internal readonly record struct CalcWord(int Bits, bool Signed)
{
	internal BigInteger Mask => (BigInteger.One << Bits) - 1;

	internal BigInteger Most => Signed ? (BigInteger.One << (Bits - 1)) - 1 : Mask;

	internal BigInteger Least => Signed ? -(BigInteger.One << (Bits - 1)) : BigInteger.Zero;

	// What is left of a number in these bits.
	internal BigInteger Wrap(BigInteger n)
	{
		n &= Mask;
		return Signed && !(n >> (Bits - 1)).IsZero ? n - (BigInteger.One << Bits) : n;
	}

	internal ulong Raw(BigInteger n) => (ulong)(n & Mask);

	// Its digits in a base. Only the decimal form has a sign; the others are the bits as they are.
	internal string Text(BigInteger n, int of, CultureInfo? groups = null)
	{
		if (of == 10)
		{
			string d = Wrap(n).ToString(groups != null ? "N0" : "R", groups ?? CultureInfo.InvariantCulture);
			return Wrap(n).Sign < 0 ? "\u2212" + d.TrimStart('-', '\u2212') : d;
		}
		ulong raw = Raw(n);
		if (raw == 0)
		{
			return "0";
		}
		StringBuilder b = new StringBuilder();
		int shift = of == 16 ? 4 : of == 8 ? 3 : 1, apart = of == 8 ? 3 : 4;
		for (int i = 0; raw != 0; i++)
		{
			if (groups != null && i > 0 && i % apart == 0)
			{
				b.Insert(0, ' ');
			}
			b.Insert(0, "0123456789ABCDEF"[(int)(raw & (ulong)(of - 1))]);
			raw >>= shift;
		}
		if (groups != null && of == 2)
		{
			while (b.ToString().Split(' ')[0].Length < 4)
			{
				b.Insert(0, '0');
			}
		}
		return b.ToString();
	}

	internal static string Front(int of) => of switch { 16 => "0x", 8 => "0o", 2 => "0b", _ => "" };
}

// Reads what a programmer writes: FF AND 0F, 1 << 4, NOT 5, in the base that is typed; every step stays within the bits of the word.
// The order is that of C: first NOT and the sign, then × ÷ mod, + −, shifts, AND, XOR, OR.
internal sealed class CalcWords
{
	internal CalcWord Word = new CalcWord(64, true);

	internal int Base = 10;

	internal BigInteger? Last;

	private readonly record struct Piece(string Sign, BigInteger Value, bool Number, int At, int Long);

	internal static readonly string[] Names = { "NAND", "NOR", "NOT", "AND", "XOR", "OR", "MOD", "ROL", "ROR", "ANS" };

	private List<Piece> _all = new List<Piece>();

	private int _at, _deep;

	internal static int Digit(char c) => c is >= '0' and <= '9' ? c - '0' : c is >= 'A' and <= 'F' ? c - 'A' + 10 : c is >= 'a' and <= 'f' ? c - 'a' + 10 : 99;

	private List<Piece> Pieces(string s)
	{
		List<Piece> all = new List<Piece>();
		for (int i = 0; i < s.Length;)
		{
			char c = s[i];
			if (char.IsWhiteSpace(c))
			{
				i++;
				continue;
			}
			// (no name can be taken for a number: each has a letter that is no digit before the end of its first two)
			string? name = Names.FirstOrDefault(n => string.Compare(s, i, n, 0, n.Length, StringComparison.OrdinalIgnoreCase) == 0);
			if (name != null)
			{
				all.Add(new Piece(name, default, false, i, name.Length));
				i += name.Length;
				continue;
			}
			int of = Base, from = i;
			if (c == '0' && i + 2 < s.Length && (s[i + 1] is 'x' or 'X' or 'o' or 'O' || (s[i + 1] is 'b' or 'B' && Base != 16)))
			{
				of = s[i + 1] is 'x' or 'X' ? 16 : s[i + 1] is 'o' or 'O' ? 8 : 2;
				i += 2;
			}
			if (Digit(s[i]) < of)
			{
				BigInteger n = BigInteger.Zero;
				while (i < s.Length && Digit(s[i]) < of && !(of == 16 && Names.Any(x => string.Compare(s, i, x, 0, x.Length, StringComparison.OrdinalIgnoreCase) == 0)))
				{
					n = n * of + Digit(s[i]);
					i++;
				}
				all.Add(new Piece("", n, true, from, i - from));
				continue;
			}
			if (char.IsLetterOrDigit(s[i]))
			{
				throw new CalcTrouble(Digit(s[i]) < 16 ? $"\u201C{char.ToUpperInvariant(s[i])}\u201D is no digit here" : $"\u201C{s[i]}\u201D is not known");
			}
			bool twice = i + 1 < s.Length && s[i + 1] == c;
			string sign = c switch
			{
				'+' or '(' or ')' => c.ToString(),
				'-' or '\u2212' => "-",
				'*' or '\u00D7' => "*",
				'/' or '\u00F7' => "/",
				'%' => "MOD",
				'&' => "AND",
				'|' => "OR",
				'^' => "XOR",
				'~' => "NOT",
				'<' when twice => "<<",
				'>' when twice => ">>",
				'=' when s.AsSpan(i + 1).Trim().Length == 0 => "=",
				_ => throw new CalcTrouble($"\u201C{c}\u201D is not known")
			};
			int step = c is '<' or '>' || c is '&' or '|' && twice ? 2 : 1;
			if (sign != "=")
			{
				all.Add(new Piece(sign, default, false, i, step));
			}
			i += step;
		}
		return all;
	}

	// unfinished: what is missing at the end is left out. Null: there is nothing yet.
	internal BigInteger? Read(string text, bool unfinished = false)
	{
		if (text.Length > 2000)
		{
			throw new CalcTrouble("Too long");
		}
		_all = Pieces(text);
		while (unfinished && _all.Count > 0 && _all[^1] is { Number: false, Sign: not (")" or "ANS") })
		{
			_all.RemoveAt(_all.Count - 1);
		}
		if (_all.Count == 0)
		{
			return null;
		}
		(_at, _deep) = (0, 0);
		BigInteger r = Or();
		if (_at < _all.Count)
		{
			throw new CalcTrouble(_all[_at].Sign == ")" ? "A bracket too many" : "Something is missing between two numbers");
		}
		return r;
	}

	private bool Takes(string sign)
	{
		if (_at < _all.Count && !_all[_at].Number && _all[_at].Sign == sign)
		{
			_at++;
			return true;
		}
		return false;
	}

	private BigInteger Or()
	{
		if (++_deep > 120)
		{
			throw new CalcTrouble("Too many brackets");
		}
		BigInteger r = Xor();
		while (true)
		{
			if (Takes("OR"))
			{
				r = Word.Wrap(r | Xor());
			}
			else if (Takes("NOR"))
			{
				r = Word.Wrap(~(r | Xor()));
			}
			else
			{
				_deep--;
				return r;
			}
		}
	}

	private BigInteger Xor()
	{
		BigInteger r = And();
		while (Takes("XOR"))
		{
			r = Word.Wrap(r ^ And());
		}
		return r;
	}

	private BigInteger And()
	{
		BigInteger r = Shift();
		while (true)
		{
			if (Takes("AND"))
			{
				r = Word.Wrap(r & Shift());
			}
			else if (Takes("NAND"))
			{
				r = Word.Wrap(~(r & Shift()));
			}
			else
			{
				return r;
			}
		}
	}

	private BigInteger Shift()
	{
		BigInteger r = Sum();
		while (true)
		{
			if (Takes("<<"))
			{
				r = Move(r, Sum(), 1);
			}
			else if (Takes(">>"))
			{
				r = Move(r, Sum(), -1);
			}
			else if (Takes("ROL"))
			{
				r = Turn(r, Sum());
			}
			else if (Takes("ROR"))
			{
				r = Turn(r, -Sum());
			}
			else
			{
				return r;
			}
		}
	}

	// (to the right a number with a sign keeps it)
	internal BigInteger Move(BigInteger n, BigInteger by, int way)
	{
		if (by.Sign < 0)
		{
			throw new CalcTrouble("Cannot shift by less than nothing");
		}
		int k = by > Word.Bits ? Word.Bits : (int)by;
		return Word.Wrap(way > 0 ? n << k : n >> k);
	}

	internal BigInteger Turn(BigInteger n, BigInteger by)
	{
		int k = (int)(((by % Word.Bits) + Word.Bits) % Word.Bits);
		BigInteger raw = n & Word.Mask;
		return Word.Wrap((raw << k) | (raw >> (Word.Bits - k)));
	}

	private BigInteger Sum()
	{
		BigInteger r = Product();
		while (true)
		{
			if (Takes("+"))
			{
				r = Word.Wrap(r + Product());
			}
			else if (Takes("-"))
			{
				r = Word.Wrap(r - Product());
			}
			else
			{
				return r;
			}
		}
	}

	private BigInteger Product()
	{
		BigInteger r = Signed();
		while (true)
		{
			if (Takes("*"))
			{
				r = Word.Wrap(r * Signed());
			}
			else if (Takes("/"))
			{
				r = Word.Wrap(BigInteger.Divide(r, Some(Signed())));
			}
			else if (Takes("MOD"))
			{
				r = Word.Wrap(BigInteger.Remainder(r, Some(Signed())));
			}
			else
			{
				return r;
			}
		}

		static BigInteger Some(BigInteger n) => n.IsZero ? throw new CalcTrouble("Cannot divide by zero") : n;
	}

	private BigInteger Signed()
	{
		if (++_deep > 120)
		{
			throw new CalcTrouble("Too long");
		}
		try
		{
			if (Takes("-"))
			{
				// (−128 is a number of 8 bits, though 128 is none)
				return _at < _all.Count && _all[_at].Number ? Given(_all[_at++].Value, true) : Word.Wrap(-Signed());
			}
			if (Takes("+"))
			{
				return Signed();
			}
			return Takes("NOT") ? Word.Wrap(~Signed()) : First();
		}
		finally
		{
			_deep--;
		}
	}

	private BigInteger First()
	{
		if (_at >= _all.Count)
		{
			throw new CalcTrouble("Not complete");
		}
		Piece p = _all[_at++];
		if (p.Number)
		{
			return Given(p.Value, false);
		}
		if (p.Sign == "ANS")
		{
			return Word.Wrap(Last ?? BigInteger.Zero);
		}
		if (p.Sign != "(")
		{
			throw new CalcTrouble(p.Sign == ")" ? "A bracket too many" : "Not complete");
		}
		if (_at < _all.Count && _all[_at].Sign == ")" && !_all[_at].Number)
		{
			throw new CalcTrouble("Nothing between the brackets");
		}
		BigInteger r = Or();
		if (!Takes(")") && _at < _all.Count)
		{
			throw new CalcTrouble("Something is missing between two numbers");
		}
		return r;
	}

	// A number as it was typed: it has to go into the word (one that is no decimal is its bits, and may fill them all).
	private BigInteger Given(BigInteger n, bool minus)
	{
		if (n > (Base == 10 ? minus ? -Word.Least : Word.Most : Word.Mask) && !(minus && !Word.Signed && n <= Word.Mask))
		{
			throw new CalcTrouble($"Does not fit in {Word.Bits} bits");
		}
		return Word.Wrap(minus ? -n : n);
	}

	// The same expression in another base or another word. What no longer fits loses its upper bits.
	internal static string Again(string text, CalcWords was, CalcWords now)
	{
		List<Piece> all;
		try
		{
			all = was.Pieces(text);
		}
		catch (CalcTrouble)
		{
			return text;
		}
		StringBuilder b = new StringBuilder(text);
		for (int i = all.Count - 1; i >= 0; i--)
		{
			if (!all[i].Number)
			{
				continue;
			}
			// (the smallest number of a word is only one together with its minus: 128 alone is none of 8 bits, and would come out as a
			// second minus)
			if (was.Word.Signed && i > 0 && all[i].Value == -was.Word.Least && all[i - 1] is { Number: false, Sign: "-" } && (i == 1 || all[i - 2] is { Number: false, Sign: not (")" or "ANS") }))
			{
				int from = all[i - 1].At;
				b.Remove(from, all[i].At + all[i].Long - from).Insert(from, now.Word.Text(was.Word.Least, now.Base));
				i--;
				continue;
			}
			b.Remove(all[i].At, all[i].Long).Insert(all[i].At, now.Word.Text(was.Word.Wrap(all[i].Value), now.Base));
		}
		return b.ToString();
	}

	// Are the points or commas in it signs between thousands? One and the same each time, and three digits behind it. A single one that is
	// the user's own decimal sign is that: 1.234 is a little more than one where the point stands for that.
	private static bool Thousands(string s)
	{
		int first = s.AsSpan().IndexOfAny(',', '.');
		string[] parts = s.Split(s[first]);
		return s.Length > 0 && s[0] != '0' && first <= 3 && parts.All(p => p.Length is > 0 and <= 3 && p.All(char.IsAsciiDigit)) && parts.Skip(1).All(p => p.Length == 3) && (parts.Length > 2 || s[first].ToString() != CalcNumber.Point(CultureInfo.CurrentCulture));
	}

	// A single number that comes from somewhere else: 0xFF, 0b1010, &HFF, $FF, FFh, 1111 0000, 1_000. Null: it is none in any way.
	internal static (BigInteger Value, bool Sure)? Foreign(string text, int of)
	{
		string s = text.Trim().TrimEnd(';', ',');
		bool minus = s.StartsWith('-') || s.StartsWith('\u2212'), sure = true;
		s = minus ? s.Substring(1).TrimStart() : s;
		if (s.Length == 0)
		{
			return null;
		}
		bool Starts(string with) => s.StartsWith(with, StringComparison.OrdinalIgnoreCase);
		if (Starts("0x") || Starts("&h"))
		{
			(s, of) = (s.Substring(2), 16);
		}
		else if (Starts("0o") || Starts("&o"))
		{
			(s, of) = (s.Substring(2), 8);
		}
		else if ((Starts("0b") || Starts("&b")) && s.Length > 2 && s.AsSpan(2).IndexOfAnyExcept("01_' ") < 0)
		{
			(s, of) = (s.Substring(2), 2);
		}
		else if (Starts("$") || Starts("#"))
		{
			(s, of) = (s.Substring(1), 16);
		}
		else if (s.Length > 1 && s[^1] is 'h' or 'H')
		{
			(s, of) = (s.Remove(s.Length - 1), 16);
		}
		else
		{
			sure = false;
		}
		s = s.TrimEnd('u', 'U', 'l', 'L');   // (as it is written in C)
		if (of == 10 && s.AsSpan().IndexOfAny(',', '.') >= 0 && !Thousands(s))
		{
			return null;
		}
		BigInteger n = BigInteger.Zero;
		int digits = 0;
		foreach (char c in s)
		{
			if (c is '_' or '\'' or ' ' or '\u00A0' or '\u202F' || (of == 10 && c is ',' or '.'))
			{
				continue;
			}
			if (Digit(c) >= of)
			{
				return null;
			}
			n = n * of + Digit(c);
			digits++;
		}
		return digits == 0 ? null : (minus ? -n : n, sure);
	}
}
