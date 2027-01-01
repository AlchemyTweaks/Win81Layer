#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Win81Layer;

// What an act on a text has come to. Text null: it was not done and Word says why; At: where in the text the trouble is.
// Ends: its lines end as they should already, some of them perhaps another way than the rest, because they belong to a value.
internal readonly record struct NotesMade(string? Text, string? Word = null, int At = -1, bool Ends = false);

// JSON as it is written and not as it is meant: its pieces with their places, so that a number, the order of the names and a remark
// stay letter for letter as they were.
internal sealed class NotesJson
{
	internal enum What : byte { Open, Close, Comma, Colon, Value, Remark }

	// First: nothing but space before it in its line.
	internal readonly record struct Piece(What Kind, int At, int Length, bool First);

	private const int Deepest = 500;

	internal readonly List<Piece> Pieces = new List<Piece>();

	internal int Wrong = -1;

	internal string? Why;

	internal int Tops, Values, FirstRemark = -1, FirstLoose = -1, FirstOdd = -1;   // Loose: a comma with nothing behind it; Odd: a space that is none, from a web page

	internal bool Spread, Braces, Open;   // Spread: one of several values has more than one line; Braces: the first is { }; Open: the text ends in the middle

	private readonly string _s;

	private NotesJson(string s) => _s = s;

	// many: one value after the other, each on a line of its own. cut: the text goes on where this piece of it ends.
	internal static NotesJson Read(string s, bool cut = false, bool keep = true, bool many = false)
	{
		NotesJson j = new NotesJson(s);
		j.Go(cut, keep, many);
		return j;
	}

	private void Fail(int at, string why) => (Wrong, Why) = (Math.Min(at, _s.Length), why);

	private void Go(bool cut, bool keep, bool many)
	{
		string s = _s;
		Stack<(char Sign, int At)> open = new Stack<(char, int)>();
		// what may come: v a value, k a name or the end, n a name, : a colon, c a comma or the end, e nothing more
		char want = 'v';
		bool first = true, mayClose = false, line = false;
		int i = s.Length > 0 && s[0] == '\uFEFF' ? 1 : 0, comma = -1;
		while (true)
		{
			while (i < s.Length && s[i] is ' ' or '\t' or '\r' or '\n' or '\u00A0')
			{
				if (s[i] is '\r' or '\n')
				{
					(first, line) = (true, true);
					Spread |= many && open.Count > 0;
				}
				else if (s[i] == '\u00A0' && FirstOdd < 0)
				{
					FirstOdd = i;
				}
				i++;
			}
			if (i >= s.Length)
			{
				break;
			}
			char c = s[i];
			int at = i;
			if (c == '/' && i + 1 < s.Length && s[i + 1] is '/' or '*')
			{
				bool block = s[i + 1] == '*';
				int end = block ? s.IndexOf("*/", i + 2, StringComparison.Ordinal) : s.AsSpan(i).IndexOfAny('\r', '\n') is var e && e < 0 ? s.Length : i + e;
				if (end < 0)
				{
					if (!cut)
					{
						Fail(at, "this remark has no end");
					}
					Open = true;
					return;
				}
				i = block ? end + 2 : end;
				FirstRemark = FirstRemark < 0 ? at : FirstRemark;
				Put(What.Remark);
				continue;
			}
			if (want == 'e')
			{
				if (!many || !line || c is not ('{' or '['))
				{
					Fail(at, "nothing may follow the end");
					return;
				}
				want = 'v';
			}
			line = false;
			switch (c)
			{
			case '{' or '[' when want == 'v':
				if (open.Count >= Deepest)
				{
					Fail(at, "this is nested too deeply");
					return;
				}
				Braces |= Tops == 0 && open.Count == 0 && c == '{';
				open.Push((c, at));
				i++;
				Put(What.Open);
				(want, mayClose, comma) = (c == '{' ? 'k' : 'v', true, -1);
				continue;
			case '}' or ']':
				if (open.Count == 0)
				{
					Fail(at, $"this {c} closes nothing");
					return;
				}
				(char sign, int from) = open.Peek();
				if (sign == '{' != (c == '}'))
				{
					Fail(at, sign == '{' ? "a } is expected here, and not a ]" : "a ] is expected here, and not a }");
					return;
				}
				if (!(want == 'c' || mayClose && want is 'v' or 'k' || comma >= 0 && want is 'v' or 'k'))
				{
					Fail(at, want == ':' ? "a colon and a value are missing" : "a value is missing here");
					return;
				}
				if (comma >= 0 && want != 'c')
				{
					FirstLoose = FirstLoose < 0 ? comma : FirstLoose;
				}
				open.Pop();
				i++;
				Put(What.Close);
				After();
				continue;
			case ',' when want == 'c':
				comma = at;
				i++;
				Put(What.Comma);
				(want, mayClose) = (open.Peek().Sign == '{' ? 'k' : 'v', false);
				continue;
			case ':' when want == ':':
				i++;
				Put(What.Colon);
				(want, mayClose, comma) = ('v', false, -1);
				continue;
			}
			if (want == 'c')
			{
				Fail(at, c is ',' or ':' ? $"this {c} does not belong here" : "a comma is missing before this");
				return;
			}
			if (want == ':')
			{
				Fail(at, "a colon is missing after the name");
				return;
			}
			if (c is ',' or ':')
			{
				Fail(at, want == 'k' ? "a name in quotation marks is expected here" : "a value is missing here");
				return;
			}
			if (c == '"')
			{
				if (!String(ref i, cut))
				{
					return;
				}
			}
			else if (c is '\'' or '\u201C' or '\u201D' or '\u2018' or '\u2019')
			{
				Fail(at, "JSON wants plain double quotation marks (\") here");
				return;
			}
			else if (want == 'k')
			{
				Fail(at, "a name in quotation marks is expected here");
				return;
			}
			else if (!Word(ref i, cut))
			{
				return;
			}
			Put(What.Value);
			if (want == 'k')
			{
				(want, comma) = (':', -1);
			}
			else
			{
				Values++;
				After();
			}

			void Put(What kind)
			{
				if (keep)
				{
					Pieces.Add(new Piece(kind, at, i - at, first));
				}
				first = false;
			}

			void After()
			{
				comma = -1;
				want = open.Count == 0 ? 'e' : 'c';
				Tops += open.Count == 0 ? 1 : 0;
			}
		}
		if (cut)
		{
			Open = want != 'e';
			return;
		}
		if (open.Count > 0)
		{
			(char sign, int from) = open.Peek();
			Fail(from, $"this {sign} is never closed");
		}
		else if (want == 'v')
		{
			Fail(s.Length, "there is no value");
		}
	}

	private static readonly System.Buffers.SearchValues<char> Stops = System.Buffers.SearchValues.Create(string.Concat(Enumerable.Range(0, 32).Select(n => (char)n)) + "\"\\");

	private bool String(ref int i, bool cut)
	{
		string s = _s;
		int at = i++;
		while (i < s.Length)
		{
			int next = s.AsSpan(i).IndexOfAny(Stops);
			if (next < 0)
			{
				break;
			}
			i += next;
			if (s[i] == '"')
			{
				i++;
				return true;
			}
			if (s[i] != '\\')
			{
				Fail(s[i] is '\r' or '\n' ? at : i, s[i] is '\r' or '\n' ? "this text has no closing quotation mark in its line" : "a character that has to be written as an escape (\\t, \\u0000)");
				return false;
			}
			if (i + 1 >= s.Length)
			{
				break;
			}
			if (s[i + 1] == 'u')
			{
				for (int k = 2; k < 6; k++)
				{
					if (i + k >= s.Length)
					{
						break;
					}
					if (!char.IsAsciiHexDigit(s[i + k]))
					{
						Fail(i, "\\u needs four digits from 0 to f");
						return false;
					}
				}
				i = Math.Min(s.Length, i + 6);
				continue;
			}
			if (!"\"\\/bfnrt".Contains(s[i + 1]))
			{
				Fail(i, $"\\{s[i + 1]} means nothing in JSON, a single \\ is written \\\\");
				return false;
			}
			i += 2;
		}
		if (cut)
		{
			i = s.Length;
			Open = true;
			return false;
		}
		Fail(at, "this text has no closing quotation mark");
		return false;
	}

	private bool Word(ref int i, bool cut)
	{
		string s = _s;
		int at = i;
		while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] is '+' or '-' or '.' or '_' or '$'))
		{
			i++;
		}
		ReadOnlySpan<char> w = s.AsSpan(at, i - at);
		if (cut && i == s.Length)
		{
			Open = true;
			return false;
		}
		if (w.Length == 0)
		{
			Fail(at, $"{s[at]} does not belong here");
			return false;
		}
		if (w is "true" or "false" or "null")
		{
			return true;
		}
		if (w[0] == '-' || char.IsAsciiDigit(w[0]))
		{
			int k = w[0] == '-' ? 1 : 0, digits = k;
			while (k < w.Length && char.IsAsciiDigit(w[k]))
			{
				k++;
			}
			bool good = k > digits && (w[digits] != '0' || k == digits + 1);
			if (k > digits + 1 && w[digits] == '0' && w.Slice(digits).IndexOfAnyExceptInRange('0', '9') < 0)
			{
				Fail(at, "a number does not begin with 0");
				return false;
			}
			if (good && k < w.Length && w[k] == '.')
			{
				int from = ++k;
				while (k < w.Length && char.IsAsciiDigit(w[k]))
				{
					k++;
				}
				good = k > from;
			}
			if (good && k < w.Length && w[k] is 'e' or 'E')
			{
				k++;
				k += k < w.Length && w[k] is '+' or '-' ? 1 : 0;
				int from = k;
				while (k < w.Length && char.IsAsciiDigit(w[k]))
				{
					k++;
				}
				good = k > from;
			}
			if (good && k == w.Length)
			{
				return true;
			}
			Fail(at, $"\u201C{Short(w)}\u201D is not a number as JSON writes them");
			return false;
		}
		Fail(at, $"\u201C{Short(w)}\u201D needs quotation marks");
		return false;
	}

	private static string Short(ReadOnlySpan<char> w) => w.Length > 24 ? w.Slice(0, 24).ToString() + "\u2026" : w.ToString();

	// ----- acts

	// The space a line goes in by, as the text has it already.
	internal static string Step(string s, string usual)
	{
		for (int i = 0; i < s.Length && i < 20_000; i++)
		{
			if (s[i] is '\n' or '\r' && i + 1 < s.Length && s[i + 1] is ' ' or '\t')
			{
				int n = i + 1;
				while (n < s.Length && s[n] == s[i + 1])
				{
					n++;
				}
				if (n < s.Length && s[n] is not ('\r' or '\n' or ' ' or '\t'))
				{
					return s[i + 1] == '\t' ? "\t" : new string(' ', Math.Min(8, n - i - 1));
				}
			}
		}
		return usual;
	}

	private string At(Piece p) => _s.Substring(p.At, p.Length);

	internal static NotesMade Tidy(string s)
	{
		NotesJson j = Read(s, many: true);
		if (j.Wrong >= 0)
		{
			return new NotesMade(null, j.Why, j.Wrong);
		}
		if (j.Tops > 1 && !j.Spread && j.FirstRemark < 0)
		{
			return new NotesMade(j.Close_());   // (one value a line: that is what such a file lives by)
		}
		return new NotesMade(j.Wide(Step(s, "  ")) + (EndsWithLine(s) ? "\n" : ""));
	}

	private static bool EndsWithLine(string s) => s.Length > 0 && s[^1] is '\n' or '\r';

	private string Wide(string step)
	{
		StringBuilder b = new StringBuilder(_s.Length + _s.Length / 2);
		int depth = 0;
		bool down = false;   // the next piece begins a line
		for (int i = 0; i < Pieces.Count; i++)
		{
			Piece p = Pieces[i], before = i > 0 ? Pieces[i - 1] : default;
			if (p.Kind == What.Remark)
			{
				bool line = _s[p.At + 1] == '/', more = i + 1 < Pieces.Count, joined = !line && more && !Pieces[i + 1].First, value = more && Pieces[i + 1].Kind is What.Value or What.Open;
				if (p.First || down && joined && value)
				{
					if (i > 0)
					{
						Down();
					}
				}
				else
				{
					b.Append(b.Length > 0 && b[^1] is not (' ' or '\n') ? " " : "");
				}
				b.Append(_s, p.At, p.Length);
				down = line || !joined && (p.First || down);
				if (!down && value)
				{
					b.Append(' ');
				}
				continue;
			}
			if (p.Kind == What.Close)
			{
				depth--;
				if (before.Kind == What.Open)
				{
					down = false;
					b.Append(_s[p.At]);
					continue;
				}
				down = true;
			}
			else if (p.Kind is What.Comma or What.Colon && down && before.Kind != What.Remark)
			{
				down = false;
			}
			if (i > 0 && (down || depth == 0 && p.Kind is What.Open or What.Value && before.Kind != What.Remark))
			{
				Down();
			}
			b.Append(_s, p.At, p.Length);
			switch (p.Kind)
			{
			case What.Open:
				depth++;
				down = true;
				break;
			case What.Comma:
				down = true;
				break;
			case What.Colon:
				b.Append(' ');
				break;
			}
		}
		return b.ToString();

		void Down()
		{
			while (b.Length > 0 && b[^1] == ' ')
			{
				b.Length--;
			}
			b.Append('\n');
			for (int k = 0; k < depth; k++)
			{
				b.Append(step);
			}
			down = false;
		}
	}

	// Without a space that is not in a text. Several values stay one a line.
	private string Close_()
	{
		StringBuilder b = new StringBuilder(_s.Length);
		int depth = 0;
		foreach (Piece p in Pieces)
		{
			if (depth == 0 && b.Length > 0 && p.Kind is What.Open or What.Value)
			{
				b.Append('\n');
			}
			depth += p.Kind == What.Open ? 1 : p.Kind == What.Close ? -1 : 0;
			b.Append(_s, p.At, p.Length);
		}
		return b.Append(Tops > 1 && EndsWithLine(_s) ? "\n" : "").ToString();
	}

	internal static NotesMade Flat(string s)
	{
		NotesJson j = Read(s, many: true);
		if (j.Wrong >= 0)
		{
			return new NotesMade(null, j.Why, j.Wrong);
		}
		foreach (Piece p in j.Pieces)
		{
			if (p.Kind == What.Remark && s[p.At + 1] == '/')
			{
				return new NotesMade(null, "There are // remarks in it, and in one line they would swallow what follows.", p.At);
			}
		}
		return new NotesMade(j.Close_());
	}

	private sealed class Node
	{
		internal int From, To;   // pieces

		internal List<(string Name, int From, int To, Node Value)>? Members;

		internal List<Node>? Items;
	}

	internal static NotesMade Sort(string s)
	{
		NotesJson j = Read(s, many: true);
		if (j.Wrong >= 0)
		{
			return new NotesMade(null, j.Why, j.Wrong);
		}
		if (j.FirstRemark >= 0)
		{
			return new NotesMade(null, "There are remarks in it, and sorting would part them from what they are about.", j.FirstRemark);
		}
		bool wide = s.AsSpan().Trim().IndexOfAny('\r', '\n') >= 0 && (j.Tops == 1 || j.Spread);
		StringBuilder b = new StringBuilder(s.Length);
		int i = 0;
		while (i < j.Pieces.Count)
		{
			if (b.Length > 0)
			{
				b.Append('\n');
			}
			j.Write(j.Take(ref i), b);
		}
		string flat = b.ToString();
		if (wide)
		{
			NotesJson again = Read(flat, many: true);
			flat = again.Wide(Step(s, "  "));
		}
		return new NotesMade(flat + (EndsWithLine(s) ? "\n" : ""));
	}

	private Node Take(ref int i)
	{
		Node n = new Node { From = i };
		Piece p = Pieces[i++];
		if (p.Kind == What.Open)
		{
			bool named = _s[p.At] == '{';
			n.Members = named ? new List<(string, int, int, Node)>() : null;
			n.Items = named ? null : new List<Node>();
			while (Pieces[i].Kind != What.Close)
			{
				if (Pieces[i].Kind == What.Comma)
				{
					i++;
					continue;
				}
				if (named)
				{
					int at = i;
					i += 2;
					n.Members!.Add((At(Pieces[at]), at, at + 1, Take(ref i)));
				}
				else
				{
					n.Items!.Add(Take(ref i));
				}
			}
			i++;
		}
		n.To = i;
		return n;
	}

	private static string Plain(string name) => name.Contains('\\') ? NotesShape.FromEscapes(name).Text ?? name : name.Substring(1, name.Length - 2);

	private void Write(Node n, StringBuilder b)
	{
		if (n.Members == null && n.Items == null)
		{
			b.Append(_s, Pieces[n.From].At, Pieces[n.From].Length);
			return;
		}
		b.Append(n.Members != null ? '{' : '[');
		bool first = true;
		if (n.Members != null)
		{
			// (by what it says and not by how it is written: of two that are the same the last one counts, so they stay in their order)
			foreach ((string name, _, _, Node value) in n.Members.OrderBy(m => Plain(m.Name), StringComparer.OrdinalIgnoreCase).ThenBy(m => Plain(m.Name), StringComparer.Ordinal))
			{
				b.Append(first ? "" : ",").Append(name).Append(':');
				Write(value, b);
				first = false;
			}
		}
		else
		{
			foreach (Node item in n.Items!)
			{
				b.Append(first ? "" : ",");
				Write(item, b);
				first = false;
			}
		}
		b.Append(n.Members != null ? '}' : ']');
	}

	// One value a line, as one list; and a list with one value a line.
	internal static NotesMade ToList(string s)
	{
		NotesJson j = Read(s, many: true);
		if (j.Wrong >= 0)
		{
			return new NotesMade(null, j.Why, j.Wrong);
		}
		return j.FirstRemark >= 0 ? new NotesMade(null, "There are remarks in it, which have no place in a list.", j.FirstRemark) : new NotesMade(Read("[" + j.Close_().TrimEnd().Replace("\n", ",") + "]").Wide("  ") + "\n");
	}

	// What is to be said about it after a look: null at Wrong means it is good.
	internal static NotesMade Check(string s)
	{
		NotesJson j = Read(s, keep: false, many: true);
		if (j.Wrong >= 0)
		{
			return new NotesMade(null, j.Why, j.Wrong);
		}
		if (j.FirstOdd >= 0)
		{
			return new NotesMade(null, "this is not a plain space but one from a web page (U+00A0). Tidy takes them out", j.FirstOdd);
		}
		string values = j.Values.ToString("N0") + (j.Values == 1 ? " value" : " values");
		return j.FirstRemark >= 0 ? new NotesMade(s, $"No mistakes, {values}. It has remarks, which not every program takes.", j.FirstRemark)
			: j.FirstLoose >= 0 ? new NotesMade(s, $"No mistakes, {values}. It has a comma with nothing behind it, which not every program takes.", j.FirstLoose)
			: new NotesMade(s, j.Tops > 1 ? $"No mistakes in {j.Tops:N0} entries, {values}." : $"No mistakes, {values}.");
	}
}

// XML in the same spirit: looked at by .NET, moved as it is written.
internal static class NotesXml
{
	internal static NotesMade Check(string s, bool cut = false)
	{
		try
		{
			System.Xml.XmlReaderSettings how = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Ignore, XmlResolver = null, CheckCharacters = true };
			using System.Xml.XmlReader r = System.Xml.XmlReader.Create(new System.IO.StringReader(s), how);
			int n = 0;
			while (r.Read())
			{
				n += r.NodeType == System.Xml.XmlNodeType.Element ? 1 : 0;
			}
			return new NotesMade(s, "No mistakes, " + n.ToString("N0") + (n == 1 ? " element." : " elements."));
		}
		catch (System.Xml.XmlException ex)
		{
			int at = Place(s, ex.LineNumber, ex.LinePosition);
			if (cut && at >= s.Length - 2)
			{
				return new NotesMade(s);
			}
			string why = ex.Message;
			int place = why.LastIndexOf(" Line ", StringComparison.Ordinal);
			why = (place > 0 ? why.Substring(0, place) : why).TrimEnd('.', ' ');
			return new NotesMade(null, why.Length > 0 ? char.ToLowerInvariant(why[0]) + why.Substring(1) : "this is not complete", at);
		}
	}

	private static int Place(string s, int line, int column)
	{
		int i = 0;
		for (int n = 1; n < line && i < s.Length; n++)
		{
			int e = s.AsSpan(i).IndexOfAny('\r', '\n');
			if (e < 0)
			{
				return s.Length;
			}
			i += e + (s[i + e] == '\r' && i + e + 1 < s.Length && s[i + e + 1] == '\n' ? 2 : 1);
		}
		return Math.Min(s.Length, i + Math.Max(0, column - 1));
	}

	private enum What : byte { Open, Close, Whole, Text, Other }

	// (what XML calls white space: a space that does not break is a letter)
	private const string White = " \t\r\n";

	private sealed class Piece
	{
		internal What Kind;

		internal int At, Length, End = -1;   // End: of an opening one, which piece closes it

		internal bool Words;                 // there is text right inside of it: then nothing in it may move
	}

	private static List<Piece> Pieces(string s)
	{
		List<Piece> all = new List<Piece>();
		Stack<Piece> open = new Stack<Piece>();
		for (int i = s.Length > 0 && s[0] == '\uFEFF' ? 1 : 0; i < s.Length;)
		{
			int at = i;
			What kind;
			if (s[i] != '<')
			{
				int e = s.IndexOf('<', i);
				i = e < 0 ? s.Length : e;
				kind = What.Text;
				if (open.Count > 0 && s.AsSpan(at, i - at).Trim(White).Length > 0)
				{
					open.Peek().Words = true;
				}
			}
			else if (string.CompareOrdinal(s, i, "<!--", 0, 4) == 0)
			{
				(i, kind) = (Behind("-->", i + 4), What.Other);
			}
			else if (string.CompareOrdinal(s, i, "<![CDATA[", 0, 9) == 0)
			{
				(i, kind) = (Behind("]]>", i), What.Text);
				if (open.Count > 0)
				{
					open.Peek().Words = true;
				}
			}
			else if (string.CompareOrdinal(s, i, "<?", 0, 2) == 0)
			{
				(i, kind) = (Behind("?>", i), What.Other);
			}
			else
			{
				char quote = '\0';
				int deep = 0;
				bool note = s.Length > i + 1 && s[i + 1] == '!';
				for (i++; i < s.Length; i++)
				{
					char c = s[i];
					if (quote != '\0')
					{
						quote = c == quote ? '\0' : quote;
					}
					else if (c is '"' or '\'')
					{
						quote = c;
					}
					else if (note && c is '[' or ']')
					{
						deep += c == '[' ? 1 : -1;
					}
					else if (c == '>' && deep <= 0)
					{
						break;
					}
				}
				i = Math.Min(s.Length, i + 1);
				kind = note ? What.Other : s[at + 1] == '/' ? What.Close : s[i - 2] == '/' ? What.Whole : What.Open;
			}
			Piece p = new Piece { Kind = kind, At = at, Length = i - at };
			all.Add(p);
			if (kind == What.Open)
			{
				p.Words = s.AsSpan(p.At, p.Length).Contains("xml:space", StringComparison.Ordinal);
				open.Push(p);
			}
			else if (kind == What.Close && open.Count > 0)
			{
				open.Pop().End = all.Count - 1;
			}
		}
		return all;

		int Behind(string sign, int from) => s.IndexOf(sign, from, StringComparison.Ordinal) is var e && e < 0 ? s.Length : e + sign.Length;
	}

	internal static NotesMade Tidy(string s) => Made(s, wide: true);

	internal static NotesMade Flat(string s) => Made(s, wide: false);

	private static NotesMade Made(string s, bool wide)
	{
		int skip = s.Length - s.AsSpan().TrimStart().Length;
		if (skip > 0 && s.AsSpan(skip).StartsWith("<?xml", StringComparison.Ordinal))
		{
			NotesMade m = Made(s.Substring(skip), wide);   // (nothing may stand before that line)
			return m.At >= 0 ? m with { At = m.At + skip } : m;
		}
		NotesMade good = Check(s);
		if (good.Text == null)
		{
			return good;
		}
		string step = NotesJson.Step(s, "  ");
		List<Piece> all = Pieces(s);
		StringBuilder b = new StringBuilder(s.Length + 64);
		int depth = 0;
		bool gap = false;   // a free line was here, and one stays
		for (int i = 0; i < all.Count; i++)
		{
			Piece p = all[i];
			switch (p.Kind)
			{
			case What.Text:
				gap = b.Length > 0 && s.AsSpan(p.At, p.Length).Count('\n') > 1;
				Space(p);
				continue;
			case What.Close:
				depth--;
				gap = false;
				break;
			}
			if (wide && b.Length > 0)
			{
				b.Append(gap ? "\n\n" : "\n");
				for (int k = 0; k < depth; k++)
				{
					b.Append(step);
				}
			}
			gap = false;
			if (p.Kind == What.Open && p.End > 0 && (p.Words || all.Skip(i + 1).Take(p.End - i - 1).All(x => x.Kind == What.Text)))
			{
				Tag(p);
				b.Append(s, p.At + p.Length, all[p.End].At - p.At - p.Length);   // (a space or a line end alone can be a value too)
				Tag(all[p.End]);
				i = p.End;
				continue;
			}
			Tag(p);
			if (p.Kind == What.Open)
			{
				if (++depth > 500 && wide)
				{
					return new NotesMade(null, "this is nested too deeply", p.At);
				}
				if (i + 1 < all.Count && all[i + 1].Kind == What.Text)
				{
					Space(all[++i]);   // (no free line right behind an opening)
				}
			}
		}
		return new NotesMade(b.Append(wide && s.EndsWith('\n') ? "\n" : "").ToString());

		// (in one line: a space between two elements can part two words, one with a line end in it is there for the looks)
		void Space(Piece p) => b.Append(!wide && depth > 0 && s.AsSpan(p.At, p.Length).IndexOfAny('\r', '\n') < 0 ? " " : "");

		// (attributes one below the other stay so, unless it all has to be one line)
		void Tag(Piece p)
		{
			if (p.Kind == What.Other || wide && s.AsSpan(p.At, p.Length).IndexOfAny('\r', '\n') >= 0)
			{
				b.Append(s, p.At, p.Length);
				return;
			}
			char quote = '\0';
			for (int i = p.At; i < p.At + p.Length; i++)
			{
				char c = s[i];
				if (quote == '\0' && c is ' ' or '\t' or '\r' or '\n')
				{
					int n = i;
					while (s[n] is ' ' or '\t' or '\r' or '\n')
					{
						n++;
					}
					b.Append(s[n] == '>' ? "" : " ");
					i = n - 1;
					continue;
				}
				quote = quote != '\0' ? c == quote ? '\0' : quote : c is '"' or '\'' ? c : '\0';
				b.Append(c);
			}
		}
	}
}
