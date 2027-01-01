#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;

namespace Win81Layer;

// What went wrong, in words for the user.
internal sealed class CalcTrouble(string words) : Exception
{
	internal readonly string Words = words;
}

// A number: a fraction of two whole numbers as long as that is possible (so 0.1 + 0.2 is 0.3 and 1 ÷ 3 × 3 is 1), otherwise the
// nearest one the processor knows.
internal readonly struct CalcNumber
{
	private const long Longest = 40_000;   // bits of a whole number before it is rounded

	internal readonly BigInteger Up, Down;

	internal readonly double Near;

	internal bool Exact => Down.Sign > 0;

	private CalcNumber(BigInteger up, BigInteger down, double near) => (Up, Down, Near) = (up, down, near);

	internal static CalcNumber Of(BigInteger up, BigInteger down)
	{
		if (down.Sign < 0)
		{
			(up, down) = (-up, -down);
		}
		BigInteger g = BigInteger.GreatestCommonDivisor(up, down);
		if (!g.IsOne)
		{
			(up, down) = (up / g, down / g);
		}
		return up.GetBitLength() > Longest || down.GetBitLength() > Longest ? Of(Quotient(up, down)) : new CalcNumber(up, down, 0.0);
	}

	internal static CalcNumber Of(BigInteger whole) => Of(whole, BigInteger.One);

	internal static CalcNumber Of(int whole) => Of((BigInteger)whole, BigInteger.One);

	internal static CalcNumber Of(double near)
	{
		if (double.IsNaN(near))
		{
			throw new CalcTrouble("Not a real number");
		}
		if (double.IsInfinity(near))
		{
			throw new CalcTrouble("Too large");
		}
		return new CalcNumber(default, default, near);
	}

	internal double Double => Exact ? Quotient(Up, Down) : Near;

	internal int Sign => Exact ? Up.Sign : Math.Sign(Near);

	internal bool Whole => Exact && Down.IsOne;

	private static double Quotient(BigInteger up, BigInteger down)
	{
		if (up.IsZero)
		{
			return 0.0;
		}
		BigInteger a = BigInteger.Abs(up);
		long shift = 64 - (a.GetBitLength() - down.GetBitLength());
		if (Math.Abs(shift) > 5000)
		{
			return shift > 0 ? 0.0 : up.Sign > 0 ? double.PositiveInfinity : double.NegativeInfinity;
		}
		BigInteger q = shift >= 0 ? (a << (int)shift) / down : a / (down << (int)-shift);
		double d = Math.ScaleB((double)q, (int)-shift);
		return up.Sign < 0 ? -d : d;
	}

	public static CalcNumber operator -(CalcNumber a) => a.Exact ? new CalcNumber(-a.Up, a.Down, 0.0) : new CalcNumber(default, default, -a.Near);

	public static CalcNumber operator +(CalcNumber a, CalcNumber b)
	{
		if (a.Exact && b.Exact)
		{
			return Of(a.Up * b.Down + b.Up * a.Down, a.Down * b.Down);
		}
		double x = a.Double, y = b.Double, s = x + y;
		// (what is left of two that are equal but for their last digits is nothing)
		return Of(Math.Abs(s) < Math.Max(Math.Abs(x), Math.Abs(y)) * 2e-15 ? 0.0 : s);
	}

	public static CalcNumber operator -(CalcNumber a, CalcNumber b) => a + -b;

	public static CalcNumber operator *(CalcNumber a, CalcNumber b) => a.Exact && b.Exact ? Of(a.Up * b.Up, a.Down * b.Down) : a is { Exact: true, Up.IsZero: true } || b is { Exact: true, Up.IsZero: true } ? Of(BigInteger.Zero) : Of(a.Double * b.Double);

	public static CalcNumber operator /(CalcNumber a, CalcNumber b)
	{
		if (b.Sign == 0)
		{
			throw new CalcTrouble("Cannot divide by zero");
		}
		return a.Exact && b.Exact ? Of(a.Up * b.Down, a.Down * b.Up) : Of(a.Double / b.Double);
	}

	internal static CalcNumber Rest(CalcNumber a, CalcNumber b)
	{
		if (b.Sign == 0)
		{
			throw new CalcTrouble("Cannot divide by zero");
		}
		if (a.Exact && b.Exact)
		{
			return a - b * Of(Floor(a.Up * b.Down, a.Down * b.Up));
		}
		double x = a.Double, y = b.Double;
		return Of(x - y * Math.Floor(x / y));
	}

	private static BigInteger Floor(BigInteger up, BigInteger down)
	{
		BigInteger q = BigInteger.DivRem(up, down, out BigInteger r);
		return !r.IsZero && r.Sign < 0 != down.Sign < 0 ? q - 1 : q;
	}

	// The whole number whose q-th power this is, if there is one.
	private static BigInteger? Root(BigInteger n, int q)
	{
		if (n.IsZero || n.IsOne)
		{
			return n;
		}
		// Newton from above
		BigInteger x = BigInteger.One << (int)((n.GetBitLength() + q - 1) / q + 1);
		while (true)
		{
			BigInteger y = ((q - 1) * x + n / BigInteger.Pow(x, q - 1)) / q;
			if (y >= x)
			{
				return BigInteger.Pow(x, q) == n ? x : null;
			}
			x = y;
		}
	}

	internal static CalcNumber Root(CalcNumber a, int q)
	{
		if (a.Sign < 0 && q % 2 == 0)
		{
			throw new CalcTrouble("Not a real number");
		}
		if (a.Exact && a.Up.GetBitLength() + a.Down.GetBitLength() < 6000 && Root(BigInteger.Abs(a.Up), q) is { } up && Root(a.Down, q) is { } down)
		{
			return Of(a.Sign * up, down);
		}
		double x = Math.Abs(a.Double), r = q == 2 ? Math.Sqrt(x) : q == 3 ? Math.Cbrt(x) : Math.Pow(x, 1.0 / q);
		return Of(a.Sign < 0 ? -r : r);
	}

	internal static CalcNumber Power(CalcNumber a, CalcNumber b)
	{
		if (a.Sign == 0)
		{
			return b.Sign < 0 ? throw new CalcTrouble("Cannot divide by zero") : Of(b.Sign == 0 ? BigInteger.One : BigInteger.Zero);
		}
		if (a.Exact && b.Whole)
		{
			BigInteger n = BigInteger.Abs(b.Up);
			long bits = Math.Max(a.Up.GetBitLength(), a.Down.GetBitLength());
			if (BigInteger.Abs(a.Up).IsOne && a.Down.IsOne)
			{
				return Of(a.Up.Sign < 0 && !n.IsEven ? BigInteger.MinusOne : BigInteger.One);
			}
			if (n * bits <= Longest)
			{
				(BigInteger up, BigInteger down) = (BigInteger.Pow(a.Up, (int)n), BigInteger.Pow(a.Down, (int)n));
				return b.Sign < 0 ? Of(down, up) : Of(up, down);
			}
		}
		else if (a.Exact && b.Exact && b.Down <= 64 && BigInteger.Abs(b.Up) <= 1000 && (a.Sign > 0 || !b.Down.IsEven))
		{
			return Power(Root(a, (int)b.Down), Of(b.Up));   // (8^(2/3) is 4, and (−8)^(1/3) is −2)
		}
		double r = Math.Pow(a.Double, b.Double);
		return r == 0.0 ? throw new CalcTrouble("Too small to show") : Of(r);
	}

	internal static CalcNumber Factorial(CalcNumber a)
	{
		if (!a.Whole || a.Sign < 0)
		{
			throw new CalcTrouble("Only for whole numbers from 0 up");
		}
		if (a.Up > 3200)
		{
			throw new CalcTrouble("Too large");
		}
		BigInteger p = BigInteger.One;
		for (int i = 2; i <= (int)a.Up; i++)
		{
			p *= i;
		}
		return Of(p);
	}

	// ----- as text

	// Digits without zeros at their end, and the power of ten of the first.
	private (string Digits, int Ten) Digits()
	{
		if (!Exact)
		{
			if (Near == 0.0)
			{
				return ("0", 0);
			}
			string e = Math.Abs(Near).ToString("E14", CultureInfo.InvariantCulture);
			int at = e.IndexOf('E');
			return (Trim(e.Remove(at).Replace(".", "")), int.Parse(e.AsSpan(at + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));
		}
		if (Up.IsZero)
		{
			return ("0", 0);
		}
		BigInteger up = BigInteger.Abs(Up);
		int ten = (int)Math.Floor(BigInteger.Log10(up) - BigInteger.Log10(Down));
		int most = ten is >= 10 and < 32 ? Math.Min(32, Math.Max(16, ten + 7)) : 16;
		// all of them, if there are not more than 32
		BigInteger rest = Down;
		int two = 0, five = 0;
		while (rest.IsEven && two < 200)
		{
			rest >>= 1;
			two++;
		}
		while (five < 200 && (rest % 5).IsZero)
		{
			rest /= 5;
			five++;
		}
		if (rest.IsOne)
		{
			int after = Math.Max(two, five);
			BigInteger whole = up * BigInteger.Pow(10, after) / Down;
			if (BigInteger.Log10(whole) < 400.0)
			{
				string s = whole.ToString(CultureInfo.InvariantCulture), t = Trim(s);
				if (t.Length <= 32)
				{
					return (t, s.Length - 1 - after);
				}
			}
		}
		while (true)
		{
			int scale = most - 1 - ten;
			BigInteger a = scale >= 0 ? up * BigInteger.Pow(10, scale) : up, b = scale >= 0 ? Down : Down * BigInteger.Pow(10, -scale);
			BigInteger q = (2 * a + b) / (2 * b);
			string s = q.ToString(CultureInfo.InvariantCulture);
			if (s.Length == most)
			{
				return (Trim(s), ten);
			}
			if (s.Length > most && Trim(s) == "1")
			{
				return ("1", ten + 1);   // (9.99… up to 10)
			}
			ten += s.Length > most ? 1 : -1;
		}
	}

	private static string Trim(string digits)
	{
		string t = digits.TrimEnd('0');
		return t.Length == 0 ? "0" : t;
	}

	// The same number with no more than so many digits; those before the decimal sign all stay (16 GiB are 17179869184 bytes and not
	// 17179869180). What is shown as a power of ten has none of them.
	internal CalcNumber Short(int most)
	{
		(string d, int ten) = Digits();
		if (ten < 32)
		{
			most = Math.Max(most, ten + 1);
		}
		if (d.Length <= most)
		{
			return this;
		}
		BigInteger n = BigInteger.Parse(d.AsSpan(0, most), NumberStyles.None, CultureInfo.InvariantCulture) + (d[most] >= '5' ? 1 : 0);
		ten -= most - 1;
		n = Sign < 0 ? -n : n;
		return ten >= 0 ? Of(n * BigInteger.Pow(10, ten)) : Of(n, BigInteger.Pow(10, -ten));
	}

	// groups: with the thousands apart, as it is shown. Without them it is a number that can be typed and pasted.
	internal string Text(CultureInfo c, bool groups = false, string minus = "\u2212")
	{
		(string d, int ten) = Digits();
		string point = Point(c);
		StringBuilder b = new StringBuilder();
		if (Sign < 0 && d != "0")
		{
			b.Append(minus);
		}
		if (Exact ? ten is >= 32 or < -24 || (ten < -7 && d.Length - ten > 24) : ten is >= 16 or < -7)
		{
			b.Append(d[0]);
			if (d.Length > 1)
			{
				b.Append(point).Append(d, 1, d.Length - 1);
			}
			return b.Append('E').Append(ten < 0 ? minus : "+").Append(Math.Abs(ten).ToString(CultureInfo.InvariantCulture)).ToString();
		}
		string whole = ten < 0 ? "0" : d.Length > ten + 1 ? d.Substring(0, ten + 1) : d.PadRight(ten + 1, '0');
		string part = ten < 0 ? new string('0', -ten - 1) + d : d.Length > ten + 1 ? d.Substring(ten + 1) : "";
		if (groups && whole.Length > (c.NumberFormat.NumberGroupSizes.Length == 1 && c.TwoLetterISOLanguageName is "es" or "pl" or "pt" ? 4 : 3))
		{
			whole = BigInteger.Parse(whole, CultureInfo.InvariantCulture).ToString("N0", c);
		}
		b.Append(whole);
		if (part.Length > 0)
		{
			b.Append(point).Append(part);
		}
		return b.ToString();
	}

	internal static string Point(CultureInfo c) => c.NumberFormat.NumberDecimalSeparator is "," ? "," : ".";
}

// Reads what is written: 2(3 + 4), 200 + 10%, √9, sin 30, 5!, 2^−3, with , or . as the decimal sign.
internal sealed class CalcReader
{
	private enum Kind { Number, Sign, Name }

	private readonly record struct Piece(Kind Kind, string Word, CalcNumber Value);

	internal bool Degrees = true;

	internal CalcNumber? Last;   // "ans"

	internal Func<string, CalcNumber?>? Known;   // numbers the program has written itself and knows better than their digits

	private List<Piece> _all = new List<Piece>();

	private int _at, _deep;

	internal static readonly string[] Functions = { "asinh", "acosh", "atanh", "asin", "acos", "atan", "sinh", "cosh", "tanh", "sin", "cos", "tan", "log2", "log", "ln", "sqrt", "cbrt", "abs", "exp", "round", "floor", "ceil" };

	private static readonly string[] Names = Functions.Concat(new[] { "ans", "mod", "pi", "\u03C0", "e", "x" }).OrderByDescending(n => n.Length).ToArray();

	// unfinished: it is still being typed; what is missing at its end is left out. Null: there is nothing yet.
	internal CalcNumber? Read(string text, bool unfinished = false)
	{
		if (text.Length > 2000)
		{
			throw new CalcTrouble("Too long");
		}
		_all = Pieces(text);
		if (unfinished)
		{
			while (_all.Count > 0 && _all[^1] is { Kind: Kind.Sign, Word: not (")" or "%" or "!" or "\u00B2" or "\u00B3" or "\u207B\u00B9") } or { Kind: Kind.Name, Word: not ("ans" or "pi" or "e") })
			{
				_all.RemoveAt(_all.Count - 1);
			}
		}
		if (_all.Count == 0)
		{
			return null;
		}
		(_at, _deep) = (0, 0);
		CalcNumber r = Sum();
		if (_at < _all.Count)
		{
			throw new CalcTrouble(_all[_at].Word == ")" ? "A bracket too many" : "Something is missing between two numbers");
		}
		return r;
	}

	private static List<Piece> Empty => new List<Piece>();

	private List<Piece> Pieces(string s)
	{
		List<Piece> all = Empty;
		for (int i = 0; i < s.Length;)
		{
			char c = s[i];
			if (char.IsWhiteSpace(c))
			{
				i++;
				continue;
			}
			if (char.IsAsciiDigit(c) || (c is '.' or ',' && i + 1 < s.Length && char.IsAsciiDigit(s[i + 1])))
			{
				int end = End(s, i);
				string word = s.Substring(i, end - i);
				all.Add(new Piece(Kind.Number, word, Known?.Invoke(word) ?? Number(word)));
				i = end;
				continue;
			}
			if (c is '.' or ',')
			{
				throw new CalcTrouble("Not complete");
			}
			if (char.IsLetter(c) && c != 'ª' && c != 'º')
			{
				string? name = Names.FirstOrDefault(n => string.Compare(s, i, n, 0, n.Length, StringComparison.OrdinalIgnoreCase) == 0);
				// (exp( typed on a Greek keyboard, whose P key gives the pi sign; without the bracket it is e times pi)
				if (string.Compare(s, i, "ex\u03C0(", 0, 4, StringComparison.OrdinalIgnoreCase) == 0)
				{
					all.Add(new Piece(Kind.Name, "exp", default));
					i += 3;
					continue;
				}
				if (name == null)
				{
					int end = i;
					while (end < s.Length && char.IsLetter(s[end]))
					{
						end++;
					}
					throw new CalcTrouble($"\u201C{(end - i > 12 ? s.Substring(i, 12) + "\u2026" : s.Substring(i, end - i))}\u201D is not known");
				}
				i += name.Length;
				// (sin⁻¹ as it is on the keys)
				if (name is "sin" or "cos" or "tan" or "sinh" or "cosh" or "tanh" && string.CompareOrdinal(s, i, "\u207B\u00B9", 0, 2) == 0)
				{
					name = "a" + name;
					i += 2;
				}
				if (name == "log" && i < s.Length && s[i] == '\u2082')
				{
					name = "log2";
					i++;
				}
				all.Add(name switch { "x" => new Piece(Kind.Sign, "*", default), "\u03C0" => new Piece(Kind.Name, "pi", default), "mod" => new Piece(Kind.Sign, "mod", default), _ => new Piece(Kind.Name, name, default) });
				continue;
			}
			if (c == '\u207B' && i + 1 < s.Length && s[i + 1] == '\u00B9')
			{
				all.Add(new Piece(Kind.Sign, "\u207B\u00B9", default));
				i += 2;
				continue;
			}
			if (c == '*' && i + 1 < s.Length && s[i + 1] == '*')
			{
				all.Add(new Piece(Kind.Sign, "^", default));
				i += 2;
				continue;
			}
			all.Add(c switch
			{
				'\u221A' => new Piece(Kind.Name, "sqrt", default),
				'\u221B' => new Piece(Kind.Name, "cbrt", default),
				_ => new Piece(Kind.Sign, c switch
				{
					'+' or '(' or ')' or '^' or '%' or '!' or '\u00B2' or '\u00B3' or '|' => c.ToString(),
					'-' or '\u2212' or '\u2013' => "-",
					'*' or '\u00D7' or '\u00B7' or '\u22C5' => "*",
					'/' or '\u00F7' or ':' or '\u2215' => "/",
					'[' or '{' => "(",
					']' or '}' => ")",
					'=' when s.AsSpan(i + 1).Trim().Length == 0 => "=",
					_ => throw new CalcTrouble($"\u201C{c}\u201D is not known")
				}, default)
			});
			i++;
		}
		if (all.Count > 0 && all[^1].Word == "=")
		{
			all.RemoveAt(all.Count - 1);
		}
		return all;
	}

	// Where the number that begins here ends: digits, decimal and group signs, and a power of ten.
	internal static int End(string s, int i)
	{
		int end = i;
		while (end < s.Length)
		{
			char c = s[end];
			bool three = end + 3 < s.Length && char.IsAsciiDigit(s[end + 1]) && char.IsAsciiDigit(s[end + 2]) && char.IsAsciiDigit(s[end + 3]) && (end + 4 == s.Length || !char.IsAsciiDigit(s[end + 4]));
			if (!char.IsAsciiDigit(c) && c is not ('.' or ',') && !(c is ' ' or '\u00A0' or '\u202F' or '\'' or '\u2019' && three && end > i && char.IsAsciiDigit(s[end - 1])))
			{
				break;
			}
			end++;
		}
		if (end < s.Length && s[end] is 'E' or 'e')
		{
			int n = end + 1;
			if (s[end] == 'E' && n < s.Length && s[n] is '+' or '-' or '\u2212')
			{
				n++;
			}
			if (n < s.Length && char.IsAsciiDigit(s[n]))
			{
				while (n < s.Length && char.IsAsciiDigit(s[n]))
				{
					n++;
				}
				end = n;
			}
		}
		return end;
	}

	internal static CalcNumber Number(string word)
	{
		int e = word.IndexOfAny(new[] { 'E', 'e' }), ten = 0;
		if (e >= 0)
		{
			string p = word.Substring(e + 1).Replace('\u2212', '-');
			if (!int.TryParse(p, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out ten) || Math.Abs(ten) > 9999)
			{
				throw new CalcTrouble(p.StartsWith('-') ? "Too small to show" : "Too large");
			}
			word = word.Substring(0, e);
		}
		string plain = string.Concat(word.Where(c => char.IsAsciiDigit(c) || c is '.' or ','));
		int dots = plain.Count(c => c == '.'), commas = plain.Count(c => c == ',');
		if (dots + commas > 1)
		{
			// with thousands apart: the last sign is the decimal one if it is another than the first
			int last = plain.LastIndexOfAny(new[] { '.', ',' }), first = plain.IndexOfAny(new[] { '.', ',' });
			char group = plain[first];
			bool both = plain[last] != group;
			string whole = both ? plain.Substring(0, last) : plain;
			string[] parts = whole.Split(group);
			if ((both && (plain[last] == '.' ? dots : commas) > 1) || parts.Skip(1).Any(p => p.Length != 3) || parts[0].Length is 0 or > 3)
			{
				throw new CalcTrouble("Two decimal signs in one number");
			}
			plain = string.Concat(parts) + (both ? "." + plain.Substring(last + 1) : "");
		}
		plain = plain.Replace(',', '.');
		int point = plain.IndexOf('.');
		string digits = plain.Replace(".", "");
		if (digits.Length == 0)
		{
			throw new CalcTrouble("Not complete");
		}
		ten -= point < 0 ? 0 : plain.Length - 1 - point;
		BigInteger n = BigInteger.Parse(digits, CultureInfo.InvariantCulture);
		return ten >= 0 ? CalcNumber.Of(n * BigInteger.Pow(10, ten)) : CalcNumber.Of(n, BigInteger.Pow(10, -ten));
	}

	private bool Takes(string sign)
	{
		if (_at < _all.Count && _all[_at].Kind == Kind.Sign && _all[_at].Word == sign)
		{
			_at++;
			return true;
		}
		return false;
	}

	private CalcNumber Sum()
	{
		if (++_deep > 150)
		{
			throw new CalcTrouble("Too many brackets");
		}
		CalcNumber r = Product(out _);
		while (true)
		{
			bool plus = Takes("+");
			if (!plus && !Takes("-"))
			{
				_deep--;
				return r;
			}
			CalcNumber b = Product(out bool percent);
			b = percent ? r * b : b;   // (200 + 10% is 220)
			r = plus ? r + b : r - b;
		}
	}

	private CalcNumber Product(out bool percent)
	{
		CalcNumber r = Signed(out percent);
		while (_at < _all.Count)
		{
			if (Takes("*"))
			{
				r *= Signed(out _);
			}
			else if (Takes("/"))
			{
				r /= Signed(out _);
			}
			else if (Takes("mod"))
			{
				r = CalcNumber.Rest(r, Signed(out _));
			}
			else if (_all[_at].Kind == Kind.Name || _all[_at] is { Kind: Kind.Sign, Word: "(" } || (_all[_at].Kind == Kind.Number && _all[_at - 1].Kind != Kind.Number))
			{
				r *= Raised(out _);   // (2π, 2(3 + 4))
			}
			else
			{
				break;
			}
			percent = false;
		}
		return r;
	}

	private CalcNumber Signed(out bool percent)
	{
		bool minus = false;
		while (true)
		{
			if (Takes("-"))
			{
				minus = !minus;
			}
			else if (!Takes("+"))
			{
				break;
			}
		}
		CalcNumber r = Raised(out percent);
		return minus ? -r : r;
	}

	private CalcNumber Raised(out bool percent)
	{
		CalcNumber r = After(out percent);
		if (Takes("^"))
		{
			if (++_deep > 150)
			{
				throw new CalcTrouble("Too long");
			}
			r = CalcNumber.Power(r, Signed(out _));
			_deep--;
			percent = false;
		}
		return r;
	}

	// What stands behind a number: 5!, 10%, 3²
	private CalcNumber After(out bool percent)
	{
		CalcNumber r = First();
		percent = false;
		while (true)
		{
			if (Takes("!"))
			{
				(r, percent) = (CalcNumber.Factorial(r), false);
			}
			else if (Takes("%"))
			{
				(r, percent) = (r / CalcNumber.Of(100), true);
			}
			else if (Takes("\u00B2"))
			{
				(r, percent) = (CalcNumber.Power(r, CalcNumber.Of(2)), false);
			}
			else if (Takes("\u00B3"))
			{
				(r, percent) = (CalcNumber.Power(r, CalcNumber.Of(3)), false);
			}
			else if (Takes("\u207B\u00B9"))
			{
				(r, percent) = (CalcNumber.Of(1) / r, false);
			}
			else
			{
				return r;
			}
		}
	}

	private CalcNumber First()
	{
		if (_at >= _all.Count)
		{
			throw new CalcTrouble("Not complete");
		}
		Piece p = _all[_at++];
		switch (p.Kind)
		{
		case Kind.Number:
			return p.Value;
		case Kind.Name:
			switch (p.Word)
			{
			case "pi": return CalcNumber.Of(Math.PI);
			case "e": return CalcNumber.Of(Math.E);
			case "ans": return Last ?? CalcNumber.Of(0);
			}
			if (++_deep > 150)
			{
				throw new CalcTrouble("Too long");
			}
			CalcNumber x = Argument(p.Word is "sqrt" or "cbrt");
			_deep--;
			return Function(p.Word, x);
		default:
			if (p.Word == "(")
			{
				if (_at < _all.Count && _all[_at].Word == ")")
				{
					throw new CalcTrouble("Nothing between the brackets");
				}
				CalcNumber r = Sum();
				if (!Takes(")") && _at < _all.Count)
				{
					throw new CalcTrouble("Something is missing between two numbers");
				}
				return r;   // (brackets left open at the end close by themselves)
			}
			throw new CalcTrouble(p.Word == ")" ? "A bracket too many" : "Not complete");
		}
	}

	// sin(30), and without brackets sin 30, sin 2π, √9
	private CalcNumber Argument(bool root)
	{
		if (_at < _all.Count && _all[_at] is { Kind: Kind.Sign, Word: "(" })
		{
			return First();
		}
		bool minus = false;
		while (Takes("-"))
		{
			minus = !minus;
		}
		CalcNumber r = root ? First() : Raised(out _);
		while (!root && _at < _all.Count && _all[_at] is { Kind: Kind.Name, Word: "pi" or "e" or "ans" })
		{
			r *= Raised(out _);
		}
		return minus ? -r : r;
	}

	private CalcNumber Function(string name, CalcNumber x)
	{
		static CalcNumber Near(double d) => CalcNumber.Of(d);
		switch (name)
		{
		case "sqrt": return CalcNumber.Root(x, 2);
		case "cbrt": return CalcNumber.Root(x, 3);
		case "abs": return x.Sign < 0 ? -x : x;
		case "floor": return x.Exact ? x - CalcNumber.Rest(x, CalcNumber.Of(1)) : Near(Math.Floor(x.Near));
		case "ceil": return -Function("floor", -x);
		case "round":
			CalcNumber half = CalcNumber.Of(1, 2);
			return x.Sign < 0 ? -Function("floor", -x + half) : Function("floor", x + half);
		case "sin" or "cos" or "tan":
			return Turn(name, x);
		case "asin" or "acos":
			if (Math.Abs(x.Double) > 1.0)
			{
				throw new CalcTrouble("Only for numbers from \u22121 to 1");
			}
			return Angle(name == "asin" ? Math.Asin(x.Double) : Math.Acos(x.Double));
		case "atan": return Angle(Math.Atan(x.Double));
		case "ln" or "log" or "log2":
			if (x.Sign <= 0)
			{
				throw new CalcTrouble("Only for numbers above 0");
			}
			double l = x.Exact ? BigInteger.Log(x.Up) - BigInteger.Log(x.Down) : Math.Log(x.Near);
			if (name == "ln")
			{
				return Near(l);
			}
			// (a power of ten or two exactly, however large)
			int ten = (int)Math.Round(l / (name == "log" ? Math.Log(10.0) : Math.Log(2.0)));
			BigInteger p = BigInteger.Pow(name == "log" ? 10 : 2, Math.Abs(ten));
			if (x.Exact && (ten >= 0 ? x.Up == p && x.Down.IsOne : x.Down == p && x.Up.IsOne))
			{
				return CalcNumber.Of(ten);
			}
			double d = x.Double;
			return Near(d is > 0.0 and < double.PositiveInfinity ? name == "log" ? Math.Log10(d) : Math.Log2(d) : l / (name == "log" ? Math.Log(10.0) : Math.Log(2.0)));
		case "exp": return CalcNumber.Power(Near(Math.E), x);
		case "sinh": return Near(Math.Sinh(x.Double));
		case "cosh": return Near(Math.Cosh(x.Double));
		case "tanh": return Near(Math.Tanh(x.Double));
		case "asinh": return Near(Math.Asinh(x.Double));
		case "acosh": return x.Double < 1.0 ? throw new CalcTrouble("Only for numbers from 1 up") : Near(Math.Acosh(x.Double));
		default: return Math.Abs(x.Double) >= 1.0 ? throw new CalcTrouble("Only for numbers between \u22121 and 1") : Near(Math.Atanh(x.Double));
		}
	}

	private CalcNumber Angle(double radians) => CalcNumber.Of(Degrees ? radians * 180.0 / Math.PI : radians);

	private CalcNumber Turn(string name, CalcNumber x)
	{
		if (Degrees && x.Exact)
		{
			CalcNumber in360 = CalcNumber.Rest(x, CalcNumber.Of(360));
			if (in360.Whole && (int)in360.Up is int w && (w % 30 == 0 || w % 45 == 0))
			{
				int sin = Sine(w), cos = Sine((w + 90) % 360);   // (in halves; 9: not a half)
				if (name == "tan")
				{
					if (cos == 0)
					{
						throw new CalcTrouble("Not defined here");
					}
					if (w % 45 == 0)
					{
						return CalcNumber.Of(sin == 0 ? 0 : w % 180 == 45 ? 1 : -1);
					}
				}
				else if ((name == "sin" ? sin : cos) is not 9 and int h)
				{
					return CalcNumber.Of(h, 2);
				}
			}
			x = in360;
		}
		double a = x.Double * (Degrees ? Math.PI / 180.0 : 1.0), least = 4e-16 * Math.Max(1.0, Math.Abs(a)), s = Math.Sin(a), c = Math.Cos(a);
		// (sin π is 0, though the processor's π is a little beside it)
		s = Math.Abs(s) < least && Math.Abs(a) > 1.0 ? 0.0 : s;
		c = Math.Abs(c) < least ? 0.0 : c;
		return name switch { "sin" => CalcNumber.Of(s), "cos" => CalcNumber.Of(c), _ => c == 0.0 ? throw new CalcTrouble("Not defined here") : CalcNumber.Of(s / c) };

		static int Sine(int w) => w switch { 0 or 180 => 0, 30 or 150 => 1, 90 => 2, 210 or 330 => -1, 270 => -2, _ => 9 };
	}
}
