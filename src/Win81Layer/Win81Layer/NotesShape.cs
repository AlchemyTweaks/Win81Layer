#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Win81Layer;

// What can be done with the lines and letters of any text. Text in, text out; line ends come out as \n and get the kind of their
// file afterwards.
internal static class NotesShape
{
	private static string[] Lines(string s, out bool ends)
	{
		string t = s.Replace("\r\n", "\n").Replace('\r', '\n');
		ends = t.EndsWith('\n');
		return (ends ? t.Substring(0, t.Length - 1) : t).Split('\n');
	}

	private static string Joined(IEnumerable<string> lines, bool ends) => string.Join("\n", lines) + (ends ? "\n" : "");

	private static NotesMade Changed(string[] from, List<string> to, bool ends, string one, string more)
	{
		int less = from.Length - to.Count;
		return less == 0 ? new NotesMade(null, "There is none of them in it.") : new NotesMade(Joined(to, ends && to.Count > 0), RegText.Many(less, one, more) + " taken out.");
	}

	internal static NotesMade Sort(string s, bool down)
	{
		string[] all = Lines(s, out bool ends);
		string[] now = all.Select((l, i) => (Line: l, At: i)).Order(Comparer<(string Line, int At)>.Create((a, b) => RegKeys.Order(a.Line, b.Line) is var c && c != 0 ? down ? -c : c : a.At.CompareTo(b.At))).Select(p => p.Line).ToArray();
		return new NotesMade(Joined(now, ends));
	}

	internal static NotesMade Reverse(string s) => new NotesMade(Joined(Lines(s, out bool ends).Reverse(), ends));

	internal static NotesMade Once(string s)
	{
		string[] all = Lines(s, out bool ends);
		HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
		// (free lines part the rest and are not the same thing twice)
		return Changed(all, all.Where(l => l.AsSpan().Trim().Length == 0 || seen.Add(l)).ToList(), ends, "line that was there already", "lines that were there already");
	}

	internal static NotesMade Full(string s)
	{
		string[] all = Lines(s, out bool ends);
		return Changed(all, all.Where(l => l.AsSpan().Trim().Length > 0).ToList(), ends, "empty line", "empty lines");
	}

	internal static NotesMade Trim(string s)
	{
		string[] all = Lines(s, out bool ends);
		int n = all.Count(l => l.Length > 0 && char.IsWhiteSpace(l[^1]));
		return n == 0 ? new NotesMade(null, "No line has space at its end.") : new NotesMade(Joined(all.Select(l => l.TrimEnd()), ends), RegText.Many(n, "line", "lines") + " trimmed.");
	}

	internal static NotesMade Join(string s) => new NotesMade(string.Join(" ", Lines(s, out bool ends).Select(l => l.Trim()).Where(l => l.Length > 0)) + (ends ? "\n" : ""));

	internal static NotesMade Number(string s)
	{
		string[] all = Lines(s, out bool ends);
		int wide = all.Length.ToString(CultureInfo.InvariantCulture).Length;
		return new NotesMade(Joined(all.Select((l, i) => ((i + 1).ToString(CultureInfo.InvariantCulture).PadLeft(wide) + "  " + l).TrimEnd()), ends));
	}

	internal static NotesMade With(string s, Func<string, bool> good)
	{
		List<string> some = new List<string>();
		foreach (ReadOnlySpan<char> line in s.AsSpan().EnumerateLines())
		{
			string l = line.ToString();
			if (good(l))
			{
				some.Add(l);
			}
		}
		return some.Count == 0 ? new NotesMade(null, "There is no such line.") : new NotesMade(Joined(some, true), RegText.Many(some.Count, "line", "lines") + ".");
	}

	// ----- letters

	internal static NotesMade Upper(string s) => new NotesMade(s.ToUpper(CultureInfo.CurrentCulture));

	internal static NotesMade Lower(string s) => new NotesMade(Small(s));

	internal static NotesMade Title(string s) => new NotesMade(Last(CultureInfo.CurrentCulture.TextInfo.ToTitleCase(Small(s))));

	private static string Small(string s) => Last(s.ToLower(CultureInfo.CurrentCulture));

	// A sigma at the end of a Greek word has a letter of its own.
	private static string Last(string s)
	{
		if (!s.Contains('\u03C3'))
		{
			return s;
		}
		StringBuilder b = new StringBuilder(s);
		for (int i = 1; i < b.Length; i++)
		{
			if (b[i] == '\u03C3' && char.IsLetter(b[i - 1]) && (i + 1 == b.Length || !char.IsLetter(b[i + 1])))
			{
				b[i] = '\u03C2';
			}
		}
		return b.ToString();
	}

	// ----- encodings

	// Where half a letter stands that has lost its other half: nothing that is made of bytes can hold it. -1: nowhere.
	private static int Half(string s)
	{
		for (int i = 0; i < s.Length; i++)
		{
			if (char.IsSurrogate(s[i]) && !(char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[++i])))
			{
				return i;
			}
		}
		return -1;
	}

	private const string HalfWord = "Here is half a letter, and that cannot be written so.";

	internal static NotesMade To64(string s, bool wide) => Half(s) is >= 0 and var at ? new NotesMade(null, HalfWord, at) : new NotesMade(Convert.ToBase64String((wide ? Encoding.Unicode : Encoding.UTF8).GetBytes(s)));

	internal static NotesMade From64(string s)
	{
		StringBuilder b = new StringBuilder(s.Length + 3);
		foreach (char c in s)
		{
			if (!char.IsWhiteSpace(c) && c != '=')
			{
				b.Append(c switch { '-' => '+', '_' => '/', _ => c });
			}
		}
		b.Append('=', (4 - b.Length % 4) % 4);
		byte[] data = new byte[b.Length];
		if (b.Length == 0 || !Convert.TryFromBase64String(b.ToString(), data, out int n))
		{
			return new NotesMade(null, "This is not Base64.");
		}
		data = data.AsSpan(0, n).ToArray();
		try
		{
			string text = new UTF8Encoding(false, true).GetString(data);
			if (!text.AsSpan().ContainsAnyInRange('\0', '\u0008'))
			{
				return new NotesMade(text.TrimStart('\uFEFF'));
			}
		}
		catch (DecoderFallbackException)
		{
		}
		// what powershell -EncodedCommand takes: two bytes a letter, and the upper ones are only a few different ones in a real text
		if (n > 1 && n % 2 == 0 && Enumerable.Range(0, n / 2).Select(i => data[i * 2 + 1]).Distinct().Count() * 3 <= n / 2 + 3)
		{
			try
			{
				string text = new UnicodeEncoding(false, false, true).GetString(data);
				if (!text.AsSpan().ContainsAnyInRange('\0', '\u0008'))
				{
					return new NotesMade(text.TrimStart('\uFEFF'));
				}
			}
			catch (DecoderFallbackException)
			{
			}
		}
		return new NotesMade(null, "This is Base64, but of " + RegText.Size(n) + " of data and not of a text.");
	}

	internal static NotesMade ToUrl(string s)
	{
		if (Half(s) is >= 0 and var at)
		{
			return new NotesMade(null, HalfWord, at);
		}
		StringBuilder b = new StringBuilder(s.Length + 16);
		foreach (ReadOnlySpan<char> part in Cut(s))
		{
			b.Append(Uri.EscapeDataString(part));
		}
		return new NotesMade(b.ToString());
	}

	private static Parts Cut(string s) => new Parts(s);

	// (.NET takes no more than 65,519 letters at once here)
	private ref struct Parts
	{
		private readonly string _s;

		private int _at, _n;

		internal Parts(string s) => _s = s;

		public readonly Parts GetEnumerator() => this;

		public readonly ReadOnlySpan<char> Current => _s.AsSpan(_at, _n);

		public bool MoveNext()
		{
			_at += _n;
			_n = Math.Min(30_000, _s.Length - _at);
			_n -= _n > 0 && _at + _n < _s.Length && char.IsHighSurrogate(_s[_at + _n - 1]) ? 1 : 0;
			return _n > 0;
		}
	}

	internal static NotesMade FromUrl(string s) => s.Contains('%') ? new NotesMade(Uri.UnescapeDataString(s)) : new NotesMade(null, "There is no %20 or the like in it.");

	internal static NotesMade ToEscapes(string s)
	{
		StringBuilder b = new StringBuilder(s.Length + 16);
		foreach (char c in s)
		{
			b.Append(c switch { '\\' => "\\\\", '"' => "\\\"", '\n' => "\\n", '\r' => "\\r", '\t' => "\\t", '\b' => "\\b", '\f' => "\\f", < ' ' => "\\u" + ((int)c).ToString("x4"), _ => c.ToString() });
		}
		return new NotesMade(b.ToString());
	}

	internal static NotesMade FromEscapes(string s)
	{
		// (the quotation marks around it only when they are its two ends, and not the first and the last of several)
		string t = s.Trim();
		int last = 1;
		while (last < t.Length && t[last] != '"')
		{
			last += t[last] == '\\' ? 2 : 1;
		}
		t = t.Length > 1 && t[0] == '"' && last == t.Length - 1 ? t.Substring(1, last - 1) : s;
		if (!t.Contains('\\'))
		{
			return new NotesMade(null, "There is no \\n or the like in it.");
		}
		StringBuilder b = new StringBuilder(t.Length);
		for (int i = 0; i < t.Length; i++)
		{
			if (t[i] != '\\' || i + 1 == t.Length)
			{
				b.Append(t[i]);
				continue;
			}
			char c = t[++i];
			int digits = c is 'u' ? 4 : c is 'x' ? 2 : 0;
			if (digits > 0 && i + digits < t.Length && ushort.TryParse(t.AsSpan(i + 1, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort n))
			{
				b.Append((char)n);
				i += digits;
				continue;
			}
			b.Append(c switch { 'n' => "\n", 'r' => "\r", 't' => "\t", 'b' => "\b", 'f' => "\f", 'a' => "\a", 'v' => "\v", '0' => "\0", '"' or '\'' or '\\' or '/' => c.ToString(), _ => "\\" + c });
		}
		return new NotesMade(b.ToString());
	}

	internal static NotesMade ToDecimal(string s)
	{
		string t = s.Trim();
		if (t.StartsWith("dword:", StringComparison.OrdinalIgnoreCase))
		{
			t = t.Substring(6);
		}
		bool bare = t.Length is > 0 and < 17 && t.All(char.IsAsciiHexDigit);
		if (bare && ulong.TryParse(t, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong one))
		{
			return Around(s, one.ToString(CultureInfo.InvariantCulture));
		}
		// every 0x.. that is in it
		StringBuilder b = new StringBuilder(s.Length);
		int found = 0;
		for (int i = 0; i < s.Length; i++)
		{
			if (s[i] == '0' && i + 2 < s.Length && s[i + 1] is 'x' or 'X' && (i == 0 || !char.IsLetterOrDigit(s[i - 1])))
			{
				int e = i + 2;
				while (e < s.Length && char.IsAsciiHexDigit(s[e]))
				{
					e++;
				}
				if (e - i is > 2 and < 19 && (e == s.Length || !char.IsLetterOrDigit(s[e])) && ulong.TryParse(s.AsSpan(i + 2, e - i - 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong n))
				{
					b.Append(n.ToString(CultureInfo.InvariantCulture));
					(i, found) = (e - 1, found + 1);
					continue;
				}
			}
			b.Append(s[i]);
		}
		return found > 0 ? new NotesMade(b.ToString(), RegText.Many(found, "number", "numbers") + ".") : new NotesMade(null, "Select a number like 0x1f first.");
	}

	internal static NotesMade ToHex(string s)
	{
		string t = Ungrouped(s.Trim());
		return ulong.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out ulong n) ? Around(s, "0x" + n.ToString("x"))
			: !long.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long m) ? new NotesMade(null, "Select a whole number first.")
			: m >= 0 ? Around(s, "0x" + m.ToString("x")) : m >= int.MinValue ? Around(s, "0x" + ((uint)(int)m).ToString("x8"), "In 32 bits.") : Around(s, "0x" + ((ulong)m).ToString("x16"), "In 64 bits.");
	}

	// The space that was selected with a number stays.
	private static NotesMade Around(string s, string made, string? word = null)
	{
		int front = s.Length - s.AsSpan().TrimStart().Length;
		return new NotesMade(s.Substring(0, front) + made + s.Substring(front + s.AsSpan().Trim().Length), word);
	}

	// 1,234,567 without its signs. (1.234 alone can be a little more than one: then only the sign this PC uses for it counts)
	private static string Ungrouped(string t)
	{
		foreach (char sign in ".,")
		{
			string[] groups = t.Split(sign);
			if (groups.Length > 1 && groups[0].TrimStart('-').Length is > 0 and < 4 && groups.Skip(1).All(g => g.Length == 3) && (groups.Length > 2 || CultureInfo.CurrentCulture.NumberFormat.NumberGroupSeparator == sign.ToString()))
			{
				return string.Concat(groups);
			}
		}
		return t;
	}

	internal static (int Words, int Letters, int Full, int Lines) Count(ReadOnlySpan<char> s)
	{
		int words = 0, letters = 0, full = 0, lines = 1;
		bool inside = false;
		for (int i = 0; i < s.Length; i++)
		{
			char c = s[i];
			if (c is '\r' or '\n')
			{
				lines += c == '\n' || i + 1 == s.Length || s[i + 1] != '\n' ? 1 : 0;
				inside = false;
				continue;
			}
			bool space = char.IsWhiteSpace(c);
			letters += char.IsLowSurrogate(c) ? 0 : 1;
			full += space || char.IsLowSurrogate(c) ? 0 : 1;
			bool word = char.IsLetterOrDigit(c) || c is '_' or '\'' or '\u2019' or '-' && inside || char.IsSurrogate(c);
			words += word && !inside ? 1 : 0;
			inside = word;
		}
		return (words, letters, full, lines);
	}
}

// Values with a sign between them: in columns to be read, and back.
internal static class NotesTable
{
	// "sep=;" in the first line, which says to Excel what stands between the fields.
	private static bool Says(string s) => s.Length > 4 && s.StartsWith("sep=", StringComparison.OrdinalIgnoreCase) && s[4] is not ('"' or '\r' or '\n') && (s.Length == 5 || s[5] is '\r' or '\n');

	// The sign that stands equally often in each of the first lines.
	internal static char Mark(string s)
	{
		if (Says(s))
		{
			return s[4];
		}
		char best = ',';
		double most = 0.0;
		foreach (char mark in "\t;,|")
		{
			int first = -1, same = 0, lines = 0;
			foreach (ReadOnlySpan<char> line in s.AsSpan(0, Math.Min(s.Length, 16_000)).EnumerateLines())
			{
				if (line.Trim().Length == 0 || lines > 60)
				{
					continue;
				}
				int n = 0;
				bool quoted = false, begins = true;   // (a quotation mark in the middle of a field is a letter like any other)
				for (int i = 0; i < line.Length; i++)
				{
					char c = line[i];
					if (c == '"' && (quoted || begins))
					{
						bool two = quoted && i + 1 < line.Length && line[i + 1] == '"';
						(quoted, begins, i) = (two || !quoted, false, two ? i + 1 : i);
					}
					else if (!quoted)
					{
						n += c == mark ? 1 : 0;
						begins = c == mark || begins && c == ' ';
					}
				}
				lines++;
				first = first < 0 ? n : first;
				same += n == first && n > 0 ? 1 : 0;
			}
			double points = lines == 0 ? 0.0 : (double)same / lines + first * 0.001;
			if (first > 0 && points > most)
			{
				(most, best) = (points, mark);
			}
		}
		return best;
	}

	// The fields as they are written, with their quotation marks.
	private static List<List<string>> Rows(string s, char mark, out int at) => Rows(s, mark, out at, out _, out _);

	// at: a field with a line end in it, or one that is not closed. begins, ends: where each row starts, and the line end behind it.
	private static List<List<string>> Rows(string s, char mark, out int at, out List<int> begins, out List<string> ends)
	{
		begins = new List<int> { 0 };
		ends = new List<string>();
		List<List<string>> all = new List<List<string>>();
		List<string> row = new List<string>();
		StringBuilder b = new StringBuilder();
		bool quoted = false;
		int from = -1;
		at = -1;
		for (int i = 0; i <= s.Length; i++)
		{
			char c = i < s.Length ? s[i] : '\n';
			if (c == '"' && (quoted || b.ToString().AsSpan().Trim().Length == 0))
			{
				if (quoted && i + 1 < s.Length && s[i + 1] == '"')
				{
					b.Append("\"\"");
					i++;
					continue;
				}
				quoted = !quoted;
				from = quoted ? i : from;
				b.Append(c);
			}
			else if (quoted && i < s.Length)
			{
				if (c is '\r' or '\n')
				{
					at = at < 0 ? from : at;
				}
				b.Append(c);
			}
			else if (c == mark)
			{
				row.Add(b.ToString());
				b.Clear();
			}
			else if (c is '\r' or '\n')
			{
				string end = i == s.Length ? "" : c.ToString();
				if (c == '\r' && i + 1 < s.Length && s[i + 1] == '\n')
				{
					(i, end) = (i + 1, "\r\n");
				}
				if (i == s.Length && row.Count == 0 && b.Length == 0)
				{
					break;
				}
				row.Add(b.ToString());
				b.Clear();
				all.Add(row);
				ends.Add(end);
				begins.Add(Math.Min(s.Length, i + 1));
				row = new List<string>();
			}
			else
			{
				b.Append(c);
			}
		}
		if (quoted)
		{
			at = from;
		}
		return all;
	}

	// (the line end of each row as it was: one inside a field is a part of it and can be another)
	private static NotesMade Made(IEnumerable<IEnumerable<string>> rows, string between, List<string> ends, string? word = null) => new NotesMade(string.Concat(rows.Select((r, i) => string.Join(between, r) + ends[i])), word, Ends: true);

	internal static NotesMade Align(string s)
	{
		char mark = Mark(s);
		List<List<string>> rows = Rows(s, mark, out int at, out _, out List<string> ends);
		if (at >= 0)
		{
			return new NotesMade(null, "A field with a line end in it, or one that is not closed, cannot stand in a column.", at);
		}
		rows = rows.Select(r => r.Select(c => c.Trim(' ')).ToList()).ToList();
		bool says = Says(s);
		List<int> wide = new List<int>();
		foreach (List<string> r in rows.Skip(says ? 1 : 0))
		{
			for (int i = 0; i < r.Count; i++)
			{
				if (i == wide.Count)
				{
					wide.Add(0);
				}
				wide[i] = Math.Max(wide[i], r.Count == 1 ? 0 : r[i].Length);
			}
		}
		// (a tab goes on to the next place of four: the field before it has to end on one)
		int most = mark == '\t' ? 4 : 1;
		string between = mark == '\t' ? "\t" : mark == '|' ? " | " : mark + " ";
		return Made(rows.Select((r, n) => says && n == 0 ? new[] { s.Substring(0, 5) } : new[] { string.Join(between, r.Select((c, i) => i == r.Count - 1 ? c : c.PadRight((wide[i] + most - 1) / most * most))).TrimEnd(' ') }), "", ends, "The spaces are only for reading, some programs take them for a part of the fields. The menu takes them out again.");
	}

	// Lines with more or fewer fields than most have.
	internal static List<NotesFault> Check(string s, out string good)
	{
		char mark = Mark(s);
		List<NotesFault> faults = new List<NotesFault>();
		List<List<string>> rows = Rows(s, mark, out int at, out List<int> begins, out _);
		List<int> full = Enumerable.Range(0, rows.Count).Where(i => !(i == 0 && Says(s))).Where(i => rows[i].Count > 1 || rows[i][0].Trim().Length > 0).ToList();
		int usual = full.Count == 0 ? 0 : full.GroupBy(i => rows[i].Count).OrderByDescending(g => g.Count()).First().Key;
		foreach (int i in full)
		{
			if (rows[i].Count != usual)
			{
				faults.Add(new NotesFault(begins[i], "this line has " + RegText.Many(rows[i].Count, "field", "fields") + ", most have " + usual.ToString("N0")));
			}
		}
		if (at >= 0 && faults.Count > 0)
		{
			faults.Add(new NotesFault(at, "a field with a line end in it, or one that is not closed"));
		}
		good = "No mistakes, " + RegText.Many(full.Count, "line", "lines") + " with " + RegText.Many(usual, "field", "fields") + " each.";
		return faults.OrderBy(f => f.At).ToList();
	}

	internal static NotesMade Tight(string s)
	{
		char mark = Mark(s);
		List<List<string>> rows = Rows(s, mark, out _, out _, out List<string> ends);
		return Made(rows.Select(r => r.Select(c => c.Trim(' '))), mark.ToString(), ends);
	}

	// Each field keeps what it says: one that has the new sign inside gets quotation marks, and those that are in it already are doubled.
	internal static NotesMade Marked(string s, char to)
	{
		char mark = Mark(s);
		if (mark == to)
		{
			return new NotesMade(null, "That is what it has already.");
		}
		List<List<string>> rows = Rows(s, mark, out _, out List<int> begins, out List<string> ends);
		if (Says(s))
		{
			rows[0] = new List<string> { s.Substring(0, 4) + to };
		}
		int n = 0;
		for (int i = Says(s) ? 1 : 0; i < rows.Count; i++)
		{
			for (int k = 0; k < rows[i].Count; k++)
			{
				string c = rows[i][k];
				if (!c.Contains(to))
				{
					continue;
				}
				int shut = Shut(c);
				if (shut == 0)
				{
					rows[i][k] = "\"" + c.Replace("\"", "\"\"") + "\"";
					n++;
				}
				else if (shut < 0 || c.AsSpan(shut).Contains(to))
				{
					return new NotesMade(null, "The quotation marks of a field in this line do not go around all of it, so nobody can tell what it says.", begins[i]);
				}
			}
		}
		return Made(rows, to.ToString(), ends, n == 0 ? null : RegText.Many(n, "field has", "fields have") + " the new sign inside and stand" + (n == 1 ? "s" : "") + " in quotation marks.");
	}

	// Where the quotation marks of a field end. 0: it has none around it. -1: they are not closed.
	private static int Shut(string c)
	{
		int i = c.Length - c.AsSpan().TrimStart().Length;
		if (i == c.Length || c[i] != '"')
		{
			return 0;
		}
		for (i++; i < c.Length; i++)
		{
			if (c[i] == '"')
			{
				if (i + 1 == c.Length || c[i + 1] != '"')
				{
					return i + 1;
				}
				i++;
			}
		}
		return -1;
	}
}

// Batch files and PowerShell: looked over and moved in by their blocks, without starting either.
internal static class NotesScript
{
	// ----- batch

	private static bool Word(string s, int i, string what) => i + what.Length <= s.Length && string.Compare(s, i, what, 0, what.Length, StringComparison.OrdinalIgnoreCase) == 0 && (i + what.Length == s.Length || !(char.IsLetterOrDigit(s[i + what.Length]) || s[i + what.Length] is '_' or '-'));

	private static int Skip(string s, int i, int end)
	{
		while (i < end && s[i] is ' ' or '\t' or '@' or ',' or ';' or '=')
		{
			i++;
		}
		return i;
	}

	// A word of a condition: up to the next space that is not in quotation marks.
	private static int Token(string s, int i, int end)
	{
		bool quoted = false;
		while (i < end && (quoted || s[i] is not (' ' or '\t')))
		{
			quoted ^= s[i] == '"';
			i += s[i] == '^' && !quoted && i + 1 < end ? 2 : 1;
		}
		return Math.Min(i, end);
	}

	// Goes through one line from a place where a command can begin.
	private static void Line(string s, int i, int end, Stack<int> open, List<NotesFault>? faults)
	{
		while (true)
		{
			i = Skip(s, i, end);
			if (i >= end || s[i] == ':' || Word(s, i, "rem"))
			{
				return;
			}
			if (s[i] == '(')
			{
				open.Push(i++);
				continue;
			}
			if (s[i] == ')')
			{
				Shut(i++);
				continue;
			}
			if (s[i] is '&' or '|')
			{
				i++;
				continue;
			}
			if (Word(s, i, "else") || Word(s, i, "do"))
			{
				i += s[i] is 'd' or 'D' ? 2 : 4;
				continue;
			}
			if (Word(s, i, "if"))
			{
				i = Skip(s, i + 2, end);
				while (Word(s, i, "/i") || Word(s, i, "not"))
				{
					i = Skip(s, i + (s[i] == '/' ? 2 : 3), end);
				}
				if (Word(s, i, "exist") || Word(s, i, "defined") || Word(s, i, "errorlevel") || Word(s, i, "cmdextversion"))
				{
					i = Token(s, Skip(s, Token(s, i, end), end), end);
					continue;
				}
				int from = i, a = Token(s, i, end);
				bool whole = s.AsSpan(from, a - from).Contains("==", StringComparison.Ordinal) && !s.AsSpan(from, a - from).EndsWith("==");
				i = Skip(s, a, end);
				if (!whole)
				{
					if (i < end && !(i >= 2 && s[i - 1] == '='))
					{
						bool sign = Word(s, i, "equ") || Word(s, i, "neq") || Word(s, i, "lss") || Word(s, i, "leq") || Word(s, i, "gtr") || Word(s, i, "geq");
						i = sign ? Skip(s, i + 3, end) : i;
					}
					i = Token(s, i, end);
				}
				continue;
			}
			if (Word(s, i, "for"))
			{
				int at = s.IndexOf(" in", i, end - i, StringComparison.OrdinalIgnoreCase), set = at < 0 ? -1 : Skip(s, at + 3, end);
				if (set > 0 && set < end && s[set] == '(')
				{
					bool q = false;
					int k = set + 1;
					while (k < end && (q || s[k] != ')'))
					{
						q ^= s[k] is '"';
						k++;
					}
					if (k >= end)
					{
						k = s.AsSpan(set, end - set).LastIndexOf(')') is var l && l > 0 ? set + l : end;
					}
					i = k + 1;
					continue;
				}
			}
			// an ordinary command: what comes behind it goes up to & | or the ) of a block
			bool quoted = false;
			while (i < end)
			{
				char c = s[i];
				if (c == '^' && !quoted)
				{
					i += 2;
					continue;
				}
				quoted ^= c == '"';
				if (!quoted && (c is '&' or '|' || c == ')' && open.Count > 0))
				{
					break;
				}
				i++;
			}
			if (i >= end)
			{
				return;
			}
		}

		void Shut(int at)
		{
			if (open.Count > 0)
			{
				open.Pop();
			}
			else
			{
				faults?.Add(new NotesFault(at, "this ) closes nothing"));
			}
		}
	}

	private const string TooDeep = "this is nested too deeply";

	internal static List<NotesFault> CheckBatch(string s, out string good)
	{
		List<NotesFault> faults = new List<NotesFault>();
		HashSet<string> labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "eof" };
		List<(string Name, int At)> jumps = new List<(string, int)>();
		Stack<int> open = new Stack<int>();
		int lines = 0;
		for (int i = 0; i < s.Length;)
		{
			int end = s.AsSpan(i).IndexOfAny('\r', '\n') is var n && n < 0 ? s.Length : i + n, from = i;
			// a ^ at the end joins the next line to this one
			while (end < s.Length && end > i && s[end - 1] == '^' && !(end - 1 > i && s[end - 2] == '^'))
			{
				int next = end + (s[end] == '\r' && end + 1 < s.Length && s[end + 1] == '\n' ? 2 : 1);
				end = s.AsSpan(next).IndexOfAny('\r', '\n') is var m && m < 0 ? s.Length : next + m;
			}
			i = end + (end + 1 < s.Length && s[end] == '\r' && s[end + 1] == '\n' ? 2 : 1);
			int a = Skip(s, from, end);
			if (a >= end || s[a] is '\r' or '\n')
			{
				continue;
			}
			lines++;
			if (s[a] == ':')
			{
				ReadOnlySpan<char> name = s.AsSpan(a + 1, end - a - 1).TrimStart();
				int stop = name.IndexOfAny(" \t:+,;=&|<>");
				labels.Add((stop < 0 ? name : name.Slice(0, stop)).ToString());
				continue;
			}
			if (Word(s, a, "rem"))
			{
				continue;
			}
			int marks = s.AsSpan(a, end - a).Count('"');
			if (marks % 2 == 1)
			{
				faults.Add(new NotesFault(s.LastIndexOf('"', end - 1), "a \" in this line has no partner"));
			}
			else
			{
				Line(s, a, end, open, faults);
			}
			// where it jumps to
			for (int k = a; k < end; k++)
			{
				bool begins = k == a || s[k - 1] is ' ' or '\t' or '&' or '|' or '(' or ')' or '@';
				if (!begins || s[k] is not ('g' or 'G' or 'c' or 'C') || !(Word(s, k, "goto") || Word(s, k, "call")))
				{
					continue;
				}
				bool call = s[k] is 'c' or 'C';
				int t = k + 4;
				while (t < end && s[t] is ' ' or '\t')
				{
					t++;
				}
				bool colon = t < end && s[t] == ':';
				t += colon ? 1 : 0;
				int e = t;
				while (e < end && s[e] is not (' ' or '\t' or '&' or '|' or ')' or '>' or '\r' or '\n'))
				{
					e++;
				}
				if (e > t && (colon || !call) && s.AsSpan(t, e - t).IndexOfAny('%', '!') < 0 && s.AsSpan(a, k - a).Count('"') % 2 == 0 && !Word(s, a, "echo"))
				{
					jumps.Add((s.Substring(t, e - t), k));
				}
			}
			if (Word(s, a, "set") && s.AsSpan(a + 3, end - a - 3).TrimStart() is { Length: > 0 } set && set[0] is not ('/' or '"') && set.IndexOf('=') is > 1 and var q && set[q - 1] is ' ' or '\t')
			{
				faults.Add(new NotesFault(a, "the space before the = becomes a part of the name"));
			}
		}
		foreach (int at in open)
		{
			faults.Add(new NotesFault(at, "this ( is never closed"));
		}
		foreach ((string name, int at) in jumps)
		{
			if (!labels.Contains(name))
			{
				faults.Add(new NotesFault(at, "there is no label :" + name));
			}
		}
		good = "No mistakes found in " + RegText.Many(lines, "line", "lines") + ".";
		return faults.OrderBy(f => f.At).ToList();
	}

	// Only the space before the lines changes: what stands behind them can be a part of a value.
	// from, to: only the lines that begin there, but what goes before them counts.
	internal static NotesMade IndentBatch(string s, int from = 0, int to = int.MaxValue)
	{
		if (CheckBatch(s, out _).Find(f => f.Why.Contains('(') || f.Why.Contains(')') || f.Why.Contains('"')) is { Why: not null } bad)
		{
			return new NotesMade(null, bad.Why, bad.At);
		}
		string step = NotesJson.Step(s, "    ");
		StringBuilder b = new StringBuilder(s.Length + 64);
		Stack<int> open = new Stack<int>();
		bool goes = false;
		for (int i = 0; i < s.Length;)
		{
			int end = s.AsSpan(i).IndexOfAny('\r', '\n') is var n && n < 0 ? s.Length : i + n, a = i, whole = end;
			while (a < end && s[a] is ' ' or '\t')
			{
				a++;
			}
			bool on = end > a && s[end - 1] == '^' && !(end - 2 >= a && s[end - 2] == '^');
			if (goes || a == end)
			{
				b.Append(s, i, goes || i < from || i >= to ? end - i : 0);
			}
			else
			{
				while (whole < s.Length && whole > a && s[whole - 1] == '^' && !(whole - 2 >= a && s[whole - 2] == '^'))
				{
					int next = whole + (s[whole] == '\r' && whole + 1 < s.Length && s[whole + 1] == '\n' ? 2 : 1);
					whole = s.AsSpan(next).IndexOfAny('\r', '\n') is var m && m < 0 ? s.Length : next + m;
				}
				int depth = open.Count - (s[a] == ')' ? 1 : 0);
				Line(s, a, whole, open, null);
				if (open.Count > 500)
				{
					return new NotesMade(null, TooDeep, a);
				}
				bool label = s[a] == ':' && !(a + 1 < end && s[a + 1] == ':'), stays = i < from || i >= to;
				for (int k = 0; k < depth && !label && !stays; k++)
				{
					b.Append(step);
				}
				b.Append(s, stays ? i : a, end - (stays ? i : a));
			}
			goes = on;
			i = end + (end + 1 < s.Length && s[end] == '\r' && s[end + 1] == '\n' ? 2 : 1);
			b.Append(s, end, Math.Min(i, s.Length) - end);
		}
		return new NotesMade(b.ToString(), Ends: true);
	}

	internal static NotesMade WithEchoOff(string s)
	{
		foreach (ReadOnlySpan<char> line in s.AsSpan().TrimStart('\uFEFF').EnumerateLines())
		{
			ReadOnlySpan<char> l = line.Trim();
			if (l.Length > 0)
			{
				return l.TrimStart('@').TrimStart().StartsWith("echo off", StringComparison.OrdinalIgnoreCase) ? new NotesMade(s, "It begins with it already.", Ends: true) : NotesEnds.Before("@echo off\n", s.TrimStart('\uFEFF', '\r', '\n'));
			}
		}
		return new NotesMade("@echo off\n");
	}

	internal static bool HasEchoOff(string s) => WithEchoOff(s).Word != null;

	// ----- PowerShell

	private sealed class Reader
	{
		private readonly string _s;

		internal readonly List<NotesFault> Faults = new List<NotesFault>();

		internal readonly List<(int At, int Line, bool In)> Open = new List<(int, int, bool)>();

		internal readonly List<(int At, int In, bool Free)> Lines = new List<(int, int, bool)>();   // each line: where, how deep, and whether its space may change

		private readonly HashSet<int> _told = new HashSet<int>();   // brackets that were closed by another kind: one word about them is enough

		private int _line;

		private bool _goes, _tied;   // the last line of code goes on here; and its last word with it, when nothing parts them

		private int _deep, _in, _inLine;   // texts in each other; how many of Open move their lines in, and how many of these stand in this line

		// (PowerShell takes the curly quotation marks for plain ones)
		internal Reader(string s) => _s = s.AsSpan().IndexOfAny("\u201C\u201D\u201E\u2018\u2019\u201A\u201B") < 0 ? s : s.Replace('\u201C', '"').Replace('\u201D', '"').Replace('\u201E', '"').Replace('\u2018', '\'').Replace('\u2019', '\'').Replace('\u201A', '\'').Replace('\u201B', '\'');

		internal void Go()
		{
			NewLine(0, free: true);
			int i = 0;
			Code(ref i, -1);
			foreach ((int at, _, _) in Open)
			{
				if (!_told.Contains(at))
				{
					Faults.Add(new NotesFault(at, "this " + _s[at] + " is never closed"));
				}
			}
		}

		private void NewLine(int at, bool free)
		{
			int a = at, less = 0;
			while (a < _s.Length && _s[a] is ' ' or '\t')
			{
				a++;
			}
			int k = Open.Count - 1;
			while (free && a < _s.Length && _s[a] is '}' or ')' or ']' && k >= 0)
			{
				less += Open[k--].In ? 1 : 0;
				a++;
			}
			bool closes = free && a < _s.Length && less > 0;
			int depth = _in - less + (_goes && !closes ? 1 : 0);
			free &= !_tied || at < _s.Length && _s[at] is ' ' or '\t';
			(_goes, _tied) = (false, false);
			(_line, _inLine) = (_line + 1, 0);
			Lines.Add((at, depth, free));
		}

		private void Shut(int least)
		{
			for (int k = Open.Count - 1; k >= least; k--)
			{
				_in -= Open[k].In ? 1 : 0;
				_inLine -= Open[k].In && Open[k].Line == _line ? 1 : 0;
				Open.RemoveAt(k);
			}
		}

		// (a text of nothing but brackets would otherwise need more memory for this than there is)
		private void TooMuch(ref int i)
		{
			Faults.Add(new NotesFault(Math.Min(i, _s.Length - 1), TooDeep));
			i = _s.Length;
			for (int k = 0; k < Open.Count; k++)
			{
				_told.Add(Open[k].At);
			}
		}

		private void Broken(ref int i, bool free)
		{
			i += _s[i] == '\r' && i + 1 < _s.Length && _s[i + 1] == '\n' ? 2 : 1;
			NewLine(i, free);
		}

		// until: how many brackets are open where a $( in a text ends. True: it did.
		private bool Code(ref int i, int until)
		{
			char last = '\0';   // the last sign of code in this line
			while (i < _s.Length)
			{
				char c = _s[i];
				switch (c)
				{
				case '\r' or '\n':
					_goes = last is '|' or '`';
					last = '\0';
					Broken(ref i, free: true);
					continue;
				case '`':
					int e = i + 1;
					while (e < _s.Length && _s[e] is ' ' or '\t')
					{
						e++;
					}
					if (e > i + 1 && (e == _s.Length || _s[e] is '\r' or '\n'))
					{
						Faults.Add(new NotesFault(i, "there is space behind this `, so the line does not go on"));
					}
					last = e == i + 1 && e < _s.Length && _s[e] is '\r' or '\n' ? '`' : 'x';
					_tied = last == '`' && i > 0 && _s[i - 1] is not (' ' or '\t');
					i += last == '`' ? 1 : 2;
					continue;
				case '#' when i == 0 || _s[i - 1] is ' ' or '\t' or '\r' or '\n' or ';' or '{' or '}' or '(' or ')' or '|' or ',':
					while (i < _s.Length && _s[i] is not ('\r' or '\n'))
					{
						i++;
					}
					continue;
				case '<' when i + 1 < _s.Length && _s[i + 1] == '#':
					int end = _s.IndexOf("#>", i + 2, StringComparison.Ordinal);
					if (end < 0)
					{
						Faults.Add(new NotesFault(i, "this remark has no end (#>)"));
					}
					Over(ref i, end < 0 ? _s.Length : end + 2);
					continue;
				case '@' when i + 1 < _s.Length && _s[i + 1] is '"' or '\'':
					Here(ref i);
					last = '"';
					continue;
				case '"':
					Text(ref i);
					last = '"';
					continue;
				case '\'':
					int q = i + 1;
					while (q < _s.Length && (_s[q] != '\'' || q + 1 < _s.Length && _s[q + 1] == '\''))
					{
						q += _s[q] == '\'' ? 2 : 1;
					}
					if (q >= _s.Length)
					{
						Faults.Add(new NotesFault(i, "this text has no closing '"));
					}
					Over(ref i, Math.Min(_s.Length, q + 1));
					last = '"';
					continue;
				case '(' or '{' or '[':
					if (Open.Count == 500)
					{
						TooMuch(ref i);
						return until >= 0;
					}
					bool first = _inLine == 0;
					Open.Add((i, _line, first));
					_in += first ? 1 : 0;
					_inLine += first ? 1 : 0;
					break;
				case ')' or '}' or ']':
					if (until >= 0 && Open.Count == until && c == ')')
					{
						i++;
						return true;
					}
					if (Open.Count == 0 || Open.Count == until)
					{
						Faults.Add(new NotesFault(i, "this " + c + " closes nothing"));
					}
					else
					{
						char with = _s[Open[^1].At], wanted = with switch { '(' => ')', '{' => '}', _ => ']' };
						if (wanted != c)
						{
							_told.Add(Open[^1].At);
							Faults.Add(new NotesFault(i, "a " + wanted + " is expected here for the " + with + " in line " + Open[^1].Line.ToString("N0") + ", and not a " + c));
							int back = Open.FindLastIndex(o => _s[o.At] == (c switch { ')' => '(', '}' => '{', _ => '[' }));
							if (back >= Math.Max(0, until))
							{
								Shut(back + 1);
							}
							else
							{
								break;
							}
						}
						Shut(Open.Count - 1);
					}
					break;
				}
				last = char.IsWhiteSpace(c) ? last : c;
				i++;
			}
			return false;
		}

		// (what is inside of a text or a remark keeps its space)
		private void Over(ref int i, int to)
		{
			while (i < to)
			{
				if (_s[i] is '\r' or '\n')
				{
					Broken(ref i, free: false);
				}
				else
				{
					i++;
				}
			}
		}

		private void Text(ref int i)
		{
			int from = i++;
			while (i < _s.Length)
			{
				char c = _s[i];
				if (c == '`')
				{
					i++;
					if (i < _s.Length && _s[i] is not ('\r' or '\n'))
					{
						i++;
					}
				}
				else if (c == '"')
				{
					i++;
					if (i >= _s.Length || _s[i] != '"')
					{
						return;
					}
					i++;
				}
				else if (c == '$' && i + 1 < _s.Length && _s[i + 1] == '(')
				{
					int at = i;
					i += 2;
					if (++_deep > 300)
					{
						TooMuch(ref i);
						return;
					}
					bool shut = Code(ref i, Open.Count);
					_deep--;
					if (!shut)
					{
						Faults.Add(new NotesFault(at, "this $( is never closed"));
						return;
					}
					if (Faults.Count > 0 && Faults[^1].Why == TooDeep)
					{
						return;
					}
				}
				else if (c is '\r' or '\n')
				{
					Broken(ref i, free: false);
				}
				else
				{
					i++;
				}
			}
			Faults.Add(new NotesFault(from, "this text has no closing \""));
		}

		private void Here(ref int i)
		{
			int from = i;
			char q = _s[i + 1];
			i += 2;
			while (i < _s.Length && _s[i] is ' ' or '\t')
			{
				i++;
			}
			if (i < _s.Length && _s[i] is not ('\r' or '\n'))
			{
				Faults.Add(new NotesFault(from, "the text has to begin in the line below this @" + q));
			}
			while (i < _s.Length)
			{
				if (_s[i] is '\r' or '\n')
				{
					Broken(ref i, free: false);
					if (i + 1 < _s.Length && _s[i] == q && _s[i + 1] == '@')
					{
						i += 2;
						return;
					}
				}
				else
				{
					i++;
				}
			}
			Faults.Add(new NotesFault(from, "this text has no end: " + q + "@ at the beginning of a line"));
		}
	}

	internal static List<NotesFault> CheckShell(string s, out string good)
	{
		Reader r = new Reader(s);
		r.Go();
		good = "No mistakes found in " + RegText.Many(r.Lines.Count, "line", "lines") + ".";
		return r.Faults.OrderBy(f => f.At).ToList();
	}

	internal static NotesMade IndentShell(string s, int from = 0, int to = int.MaxValue)
	{
		Reader r = new Reader(s);
		r.Go();
		if (r.Faults.Count > 0)
		{
			NotesFault f = r.Faults.OrderBy(f => f.At).First();
			return new NotesMade(null, f.Why, f.At);
		}
		StringBuilder b = new StringBuilder(s.Length + 64);
		for (int i = 0; i < r.Lines.Count; i++)
		{
			if (r.Lines[i].Free)
			{
				b.Append(s, r.Lines[i].At, (i + 1 < r.Lines.Count ? r.Lines[i + 1].At : s.Length) - r.Lines[i].At);
			}
		}
		string step = NotesJson.Step(b.ToString(), "    ");   // (not from a text in the script)
		b.Clear();
		for (int i = 0; i < r.Lines.Count; i++)
		{
			(int at, int depth, bool free) = r.Lines[i];
			int end = i + 1 < r.Lines.Count ? r.Lines[i + 1].At : s.Length, a = at;
			if (free && at >= from && at < to)
			{
				while (a < end && s[a] is ' ' or '\t')
				{
					a++;
				}
				for (int k = 0; k < depth && a < end && s[a] is not ('\r' or '\n'); k++)
				{
					b.Append(step);
				}
			}
			b.Append(s, a, end - a);
		}
		return new NotesMade(b.ToString(), Ends: true);
	}
}
