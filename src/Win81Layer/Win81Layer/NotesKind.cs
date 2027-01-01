#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

namespace Win81Layer;

internal enum NotesForm { Plain, Registry, Batch, PowerShell, Json, JsonNotes, JsonLines, Xml, Html, Css, JavaScript, CSharp, Cpp, Java, Php, Python, Sql, Yaml, Toml, Ini, Csv, Markdown, Diff, Log }

// What a text is, told by its marks: text in, kind out, nothing else touched. A single word is never enough, and prose, a letter, a
// list, a chat, a path or a link stays plain: a wrong answer there is worse than none. Only the beginning of a long text is looked at.
internal static class NotesKind
{
	internal const int Looks = 1 << 16;

	internal const double Enough = 0.6;

	internal readonly record struct Guess(NotesForm Form, double Sure);

	private static readonly Guess None = new Guess(NotesForm.Plain, 0.0);

	// The names the colours go by, which are also what is kept of a tab.
	internal static string Language(NotesForm f) => f switch
	{
		NotesForm.Registry => "Registry", NotesForm.Batch => "Batch", NotesForm.PowerShell => "PowerShell", NotesForm.Json or NotesForm.JsonNotes or NotesForm.JsonLines => "Json", NotesForm.Xml => "XML", NotesForm.Html => "HTML",
		NotesForm.Css => "CSS", NotesForm.JavaScript => "JavaScript", NotesForm.CSharp => "C#", NotesForm.Cpp => "C++", NotesForm.Java => "Java", NotesForm.Php => "PHP", NotesForm.Python => "Python", NotesForm.Sql => "TSQL", NotesForm.Yaml => "YAML",
		NotesForm.Toml => "TOML", NotesForm.Ini => "INI", NotesForm.Csv => "CSV", NotesForm.Markdown => "MarkDown", NotesForm.Diff => "Patch", NotesForm.Log => "Log", _ => ""
	};

	// What a file with this in it is called at the end. Empty: nothing to say.
	internal static string Ending(string language, string text) => language switch
	{
		"Registry" => ".reg", "Batch" => ".bat", "PowerShell" => ".ps1", "Json" => NotesJson.Read(Head(text, out bool cut), cut, keep: false, many: true) is { Wrong: < 0, Tops: > 1, Spread: false } ? ".jsonl" : ".json", "XML" => ".xml", "HTML" => ".html", "CSS" => ".css", "JavaScript" => ".js",
		"C#" => ".cs", "C++" => ".cpp", "Java" => ".java", "PHP" => ".php", "Python" => ".py", "TSQL" => ".sql", "VB" => ".vbs", "YAML" => ".yaml", "TOML" => ".toml", "INI" => ".ini", "CSV" => text.AsSpan(0, Math.Min(text.Length, 4000)).Contains('\t') && NotesTable.Mark(text) == '\t' ? ".tsv" : ".csv",
		"MarkDown" => ".md", "Patch" => ".diff", "Log" => ".log", _ => ""
	};

	// In words, for the line that appears after something was pasted.
	internal static string Words(string language) => language switch
	{
		"Registry" => "Registry file", "Batch" => "Batch file", "INI" => "INI file", "CSV" => "Table", "Log" => "Log", "Patch" => "Diff", "" => "Text", _ => NotesColours.Shown(language)
	};

	private static string Head(string text, out bool cut)
	{
		cut = text.Length > Looks;
		if (!cut)
		{
			return text;
		}
		int end = text.AsSpan(0, Looks).LastIndexOfAny('\r', '\n');
		return text.Substring(0, end > Looks / 2 ? end + 1 : Looks);
	}

	internal static Guess Of(string text)
	{
		string head = Head(text, out bool cut);
		int from = 0, to = head.Length;
		while (from < to && (char.IsWhiteSpace(head[from]) || head[from] == '\uFEFF'))
		{
			from++;
		}
		while (to > from && char.IsWhiteSpace(head[to - 1]))
		{
			to--;
		}
		if (to - from < 6)
		{
			return None;
		}
		if (head[from] is '{' or '[')
		{
			NotesJson j = NotesJson.Read(head, cut, keep: false, many: true);
			if (j.Wrong < 0 && (j.Values > 1 || j.Values == 1 && j.Braces) && (j.Tops > 0 || j.Open))
			{
				return j.Tops > 1 && !j.Spread ? new Guess(NotesForm.JsonLines, 0.95) : new Guess(j.FirstRemark >= 0 || j.FirstLoose >= 0 ? NotesForm.JsonNotes : NotesForm.Json, cut ? 0.9 : 1.0);
			}
		}
		if (head[from] == '<' && Angles(head, from, cut) is { Sure: > 0.0 } a)
		{
			return a;
		}
		Text t = new Text(head);
		if (t.Full == 0)
		{
			return None;
		}
		Guess g = Registry(t);
		g = g.Sure >= Enough ? g : Diff(t);
		g = g.Sure >= Enough ? g : Fenced(t) ? Markdown(t) : None;
		g = g.Sure >= Enough ? g : Log(t);
		g = g.Sure >= Enough ? g : Css(t);
		g = g.Sure >= Enough ? g : Code(t);
		g = g.Sure >= Enough ? g : Sections(t);
		g = g.Sure >= Enough ? g : Yaml(t);
		g = g.Sure >= Enough ? g : Table(t);
		g = g.Sure >= Enough ? g : Markdown(t);
		return g.Sure >= Enough ? g : None;
	}

	// ----- lines

	private sealed class Text
	{
		private const int Most = 400, Wide = 600;

		internal readonly string S;

		private readonly List<(int At, int Length)> _lines = new List<(int, int)>();   // without the space before and behind

		private readonly List<int> _in = new List<int>();

		internal int Full;   // lines with something in them

		internal Text(string s)
		{
			S = s;
			int at = s.Length > 0 && s[0] == '\uFEFF' ? 1 : 0;
			while (at <= s.Length && _lines.Count < Most)
			{
				int n = s.AsSpan(at).IndexOfAny('\r', '\n'), end = n < 0 ? s.Length : at + n, a = at, b = end;
				while (a < b && char.IsWhiteSpace(s[a]))
				{
					a++;
				}
				while (b > a && char.IsWhiteSpace(s[b - 1]))
				{
					b--;
				}
				_lines.Add((a, Math.Min(Wide, b - a)));
				_in.Add(a - at);
				Full += b > a ? 1 : 0;
				at = end + (end + 1 < s.Length && s[end] == '\r' && s[end + 1] == '\n' ? 2 : 1);
			}
		}

		internal int Count => _lines.Count;

		internal ReadOnlySpan<char> this[int i] => S.AsSpan(_lines[i].At, _lines[i].Length);

		internal int In(int i) => _in[i];

		internal int Start(int i) => _lines[i].At - _in[i];
	}

	private static bool At(ReadOnlySpan<char> s, string what) => s.StartsWith(what, StringComparison.OrdinalIgnoreCase);

	private static bool Has(ReadOnlySpan<char> s, string what) => s.Contains(what, StringComparison.Ordinal);

	private static bool Letter(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';

	// The word a line begins with, and what comes behind it.
	private static ReadOnlySpan<char> Word(ReadOnlySpan<char> s, out ReadOnlySpan<char> rest)
	{
		int n = 0;
		while (n < s.Length && (Letter(s[n]) || s[n] is '-' or '.'))
		{
			n++;
		}
		rest = s.Slice(n).TrimStart();
		return s.Slice(0, n);
	}

	// A sentence and not a line of a program.
	private static bool Sentence(ReadOnlySpan<char> s) => s.Length > 12 && s[^1] is '.' or '?' or '!' or ':' && s.Count(' ') > 2;

	// ----- registry files

	internal static bool IsRegHead(ReadOnlySpan<char> s) => At(s, "Windows Registry Editor Version ") && s.Length < 48 || s.Equals("REGEDIT4", StringComparison.OrdinalIgnoreCase);

	private static readonly string[] Hives = { "HKEY_LOCAL_MACHINE", "HKEY_CURRENT_USER", "HKEY_CLASSES_ROOT", "HKEY_USERS", "HKEY_CURRENT_CONFIG", "HKLM", "HKCU", "HKCR", "HKU", "HKCC" };

	// A key as such a file has it: [HKLM\..], [-HKEY_..\..], [Computer\HKEY_..].
	internal static bool IsRegKey(ReadOnlySpan<char> s)
	{
		if (s.Length < 6 || s[0] != '[' || s[^1] != ']')
		{
			return false;
		}
		s = s.Slice(1, s.Length - 2).TrimStart('-').TrimStart();
		if (Hive(s))
		{
			return true;
		}
		int cut = s.IndexOf('\\');   // (Computer, in whatever language)
		return cut is > 2 and < 24 && Hive(s.Slice(cut + 1));

		static bool Hive(ReadOnlySpan<char> s)
		{
			foreach (string h in Hives)
			{
				if (At(s, h) && (s.Length == h.Length || s[h.Length] == '\\'))
				{
					return true;
				}
			}
			return false;
		}
	}

	private static Guess Registry(Text t)
	{
		int keys = 0, away = 0, values = 0, typed = 0, other = 0;
		bool goes = false, head = false, first = true;
		for (int i = 0; i < t.Count; i++)
		{
			ReadOnlySpan<char> s = t[i];
			if (s.Length == 0)
			{
				continue;
			}
			if (first)
			{
				first = false;
				head = IsRegHead(s);
				if (head)
				{
					continue;
				}
			}
			if (goes)
			{
				goes = s[^1] == '\\';   // (the bytes of the line before go on)
			}
			else if (s[0] == '[' && IsRegKey(s))
			{
				keys++;
				away += s[1] == '-' ? 1 : 0;
			}
			else if (s[0] is '"' or '@' or '\u201C' or '\u201D' && s.LastIndexOfAny("\"@\u201C\u201D") is >= 0 && Value(s, out bool number))
			{
				values++;
				typed += number ? 1 : 0;
				goes = number && s[^1] == '\\';
			}
			else if (s[0] != ';')
			{
				other++;
			}
		}
		if (head)
		{
			return new Guess(NotesForm.Registry, other <= (keys + values) / 2 + 1 ? 1.0 : 0.7);
		}
		int all = keys + values + other;
		if (all == 0 || other * 10 > all * 3)
		{
			return None;
		}
		return keys > 0 && values > 0 ? new Guess(NotesForm.Registry, 0.97) : keys > 0 && (away == keys || keys > 1) || typed > 0 ? new Guess(NotesForm.Registry, 0.85) : keys == 1 && other == 0 ? new Guess(NotesForm.Registry, 0.65) : None;

		// "name"=something, @=something
		static bool Value(ReadOnlySpan<char> s, out bool number)
		{
			number = false;
			int p = 1;
			if (s[0] != '@')
			{
				while (p < s.Length && s[p] is not ('"' or '\u201C' or '\u201D'))
				{
					p += s[p] == '\\' ? 2 : 1;
				}
				p++;
			}
			if (p >= s.Length)
			{
				return false;
			}
			s = s.Slice(p).TrimStart();
			if (s.Length < 2 || s[0] != '=')
			{
				return false;
			}
			s = s.Slice(1).TrimStart();
			number = At(s, "dword:") || At(s, "hex:") || At(s, "hex(");
			return number || s.Length > 0 && (s[0] is '"' or '\u201C' or '\u201D' || s[0] == '-' && (s.Length == 1 || s[1] is ' ' or ';'));
		}
	}

	// ----- < >

	private static readonly HashSet<string> Html = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"html", "head", "body", "div", "span", "p", "a", "ul", "ol", "li", "table", "tr", "td", "th", "thead", "tbody", "h1", "h2", "h3", "h4", "h5", "h6", "img", "br", "hr", "input", "button", "form", "label", "select", "option", "textarea", "script", "style",
		"link", "meta", "nav", "section", "article", "header", "footer", "main", "strong", "em", "b", "i", "u", "code", "pre", "iframe", "video", "audio", "canvas", "small", "blockquote", "figure", "aside"
	};

	private static Guess Angles(string s, int from, bool cut)
	{
		ReadOnlySpan<char> h = s.AsSpan(from);
		if (At(h, "<!doctype html") || At(h, "<html") && h.Length > 5 && h[5] is '>' or ' ' or '\r' or '\n')
		{
			return new Guess(NotesForm.Html, 1.0);
		}
		if (At(h, "<?php") || At(h, "<?=") )
		{
			return new Guess(NotesForm.Php, 1.0);
		}
		// how many of its elements are those of a page
		int known = 0, all = 0, ends = 0;
		bool first = true, page = false;
		for (int i = from; i < s.Length && all < 300; i++)
		{
			if (s[i] != '<' || i + 1 >= s.Length)
			{
				continue;
			}
			bool end = s[i + 1] == '/';
			int a = i + (end ? 2 : 1), b = a;
			while (b < s.Length && (char.IsAsciiLetterOrDigit(s[b]) || s[b] is ':' or '-' or '_' or '.'))
			{
				b++;
			}
			if (b == a)
			{
				continue;
			}
			bool mine = b < s.Length && s[b] is '>' or ' ' or '/' or '\t' or '\r' or '\n' && Html.Contains(s.Substring(a, b - a));
			(known, all, ends) = (known + (mine ? 1 : 0), all + 1, ends + (end || s.IndexOf('>', b) is var g && g > 0 && s[g - 1] == '/' ? 1 : 0));
			if (first)
			{
				(first, page) = (false, mine);
			}
		}
		if (all == 0 || ends == 0)
		{
			return None;
		}
		if (!page && NotesXml.Check(cut ? s.Substring(from, s.LastIndexOf('>') + 1 - from) : s.Substring(from), cut).Text != null)
		{
			return new Guess(NotesForm.Xml, cut ? 0.9 : 1.0);
		}
		return page && known >= 2 && known * 10 >= all * 7 ? new Guess(NotesForm.Html, known > 3 ? 0.9 : 0.7) : None;
	}

	// ----- what one program says another should change

	private static Guess Diff(Text t)
	{
		int hunks = 0, from = -2, files = 0;
		bool git = false;
		for (int i = 0; i < t.Count; i++)
		{
			ReadOnlySpan<char> s = t[i];
			git |= s.StartsWith("diff --git ", StringComparison.Ordinal);
			if (s.StartsWith("--- ", StringComparison.Ordinal))
			{
				from = i;
			}
			files += s.StartsWith("+++ ", StringComparison.Ordinal) && from == i - 1 ? 1 : 0;
			if (s.StartsWith("@@ -", StringComparison.Ordinal) && s.Slice(4).IndexOf(" @@") is > 0 and var n && s.Slice(4, n).Contains(" +", StringComparison.Ordinal))
			{
				hunks++;
			}
		}
		return hunks > 0 && (files > 0 || git || t[0].StartsWith("@@", StringComparison.Ordinal)) || git && files > 0 ? new Guess(NotesForm.Diff, 0.97) : None;
	}

	// ----- logs

	private static readonly string[] Levels = { "ERROR", "WARN", "WARNING", "INFO", "DEBUG", "TRACE", "FATAL", "CRITICAL", "VERBOSE", "NOTICE", "INFORMATION" };

	// 2: error, 1: warning, 0: something else, -1: no level at all. at: where the word stands.
	internal static int Level(ReadOnlySpan<char> s, out int at, out int length)
	{
		(at, length) = (-1, 0);
		int looked = Math.Min(s.Length, 120);
		for (int i = 0; i < looked; i++)
		{
			if (!char.IsAsciiLetter(s[i]) || i > 0 && (Letter(s[i - 1]) || s[i - 1] is '\\' or '/' or '.' or '-'))
			{
				continue;
			}
			int e = i;
			while (e < s.Length && char.IsAsciiLetter(s[e]))
			{
				e++;
			}
			ReadOnlySpan<char> w = s.Slice(i, e - i);
			bool marked = e < s.Length && s[e] is ']' or ':' or '|' or ')' || i > 0 && s[i - 1] is '[' or '|' or '(' or '<' || e + 1 < s.Length && s[e] == ' ' && s[e + 1] == ' ';
			bool shouted = w.IndexOfAnyInRange('a', 'z') < 0;
			if ((marked || shouted) && w.Length is > 2 and < 12 && (e >= s.Length || s[e] is not ('=' or '_' or '.' or '(' )))
			{
				int k = Named(w);
				if (k >= 0)
				{
					(at, length) = (i, e - i);
					return k;
				}
			}
			i = e;
		}
		return -1;

		static int Named(ReadOnlySpan<char> w)
		{
			if (w.Equals("ERR", StringComparison.OrdinalIgnoreCase) || w.Equals("ERROR", StringComparison.OrdinalIgnoreCase) || w.Equals("FATAL", StringComparison.OrdinalIgnoreCase) || w.Equals("CRITICAL", StringComparison.OrdinalIgnoreCase) || w.Equals("CRIT", StringComparison.OrdinalIgnoreCase) || w.Equals("FAILED", StringComparison.Ordinal))
			{
				return 2;
			}
			if (w.Equals("WARN", StringComparison.OrdinalIgnoreCase) || w.Equals("WARNING", StringComparison.OrdinalIgnoreCase) || w.Equals("WRN", StringComparison.OrdinalIgnoreCase))
			{
				return 1;
			}
			foreach (string l in Levels)
			{
				if (w.Equals(l, StringComparison.OrdinalIgnoreCase))
				{
					return 0;
				}
			}
			return w.Equals("INF", StringComparison.OrdinalIgnoreCase) || w.Equals("DBG", StringComparison.OrdinalIgnoreCase) ? 0 : -1;
		}
	}

	// How many letters at the beginning say when it was; whole: with the day and the second.
	internal static int Stamp(ReadOnlySpan<char> s, out bool whole)
	{
		whole = false;
		int i = s.Length > 0 && s[0] is '[' or '(' ? 1 : 0, from = i;
		bool day = false, second = false, clock = false;
		while (i < s.Length && i < 40)
		{
			int n = i;
			while (n < s.Length && char.IsAsciiDigit(s[n]))
			{
				n++;
			}
			int digits = n - i;
			if (digits is < 1 or > 4)
			{
				break;
			}
			char sign = n < s.Length ? s[n] : '\0';
			if (!day && !clock && sign is '-' or '/' or '.' && Group(s, n + 1, 2, out int m) && m < s.Length && s[m] == sign && Group(s, m + 1, 4, out int y) && (digits == 4 || y - m > 2))
			{
				(day, i) = (true, y);
				while (i < s.Length && s[i] is ' ' or 'T' or ',')
				{
					i++;
				}
				continue;
			}
			if (!clock && sign == ':' && digits <= 2 && Group(s, n + 1, 2, out int min) && min - n == 3)
			{
				(clock, i) = (true, min);
				if (i < s.Length && s[i] == ':' && Group(s, i + 1, 2, out int sec) && sec - i == 3)
				{
					(second, i) = (true, sec);
					if (i < s.Length && s[i] is '.' or ',' && Group(s, i + 1, 7, out int part))
					{
						i = part;
					}
				}
				i += i < s.Length && s[i] == 'Z' ? 1 : 0;
				if (i + 5 < s.Length && s[i] is '+' or '-' && char.IsAsciiDigit(s[i + 1]))
				{
					i += s[i + 3] == ':' ? 6 : 5;
				}
			}
			break;
		}
		if (!clock)
		{
			return 0;
		}
		i += from == 1 && i < s.Length && s[i] is ']' or ')' ? 1 : 0;
		whole = day && second;
		return Math.Min(i, s.Length);

		static bool Group(ReadOnlySpan<char> s, int from, int most, out int end)
		{
			end = from;
			while (end < s.Length && end - from < most && char.IsAsciiDigit(s[end]))
			{
				end++;
			}
			return end > from;
		}
	}

	private static readonly string[] Months = { "Jan ", "Feb ", "Mar ", "Apr ", "May ", "Jun ", "Jul ", "Aug ", "Sep ", "Oct ", "Nov ", "Dec " };

	private static Guess Log(Text t)
	{
		int lines = 0, stamped = 0, full = 0, level = 0, levelFirst = 0, said = 0, system = 0, web = 0;
		for (int i = 0; i < t.Count; i++)
		{
			ReadOnlySpan<char> s = t[i];
			if (s.Length == 0 || t.In(i) > 0 && lines > 0 || At(s, "at ") || At(s, "---") || s[0] == '#')
			{
				continue;   // (what belongs to the line before)
			}
			lines++;
			int stamp = Stamp(s, out bool whole), l = Level(s, out int at, out _);
			stamped += stamp > 0 ? 1 : 0;
			full += whole ? 1 : 0;
			level += l >= 0 ? 1 : 0;
			levelFirst += l >= 0 && at <= 1 ? 1 : 0;
			if (stamp > 0 && l < 0)
			{
				// "14:32 Anna: see you" is people talking
				ReadOnlySpan<char> rest = s.Slice(stamp).TrimStart(" -\u2013]|");
				int colon = rest.IndexOf(": ");
				said += colon is > 0 and < 32 && rest.Slice(0, colon).IndexOfAny("[](){}=/\\_") < 0 ? 1 : 0;
			}
			if (stamp == 0 && s.Length > 18)
			{
				foreach (string m in Months)
				{
					if (s.StartsWith(m, StringComparison.Ordinal) && (s[6] == ' ' && Stamp(s.Slice(7), out _) >= 8) && Has(s, ": "))
					{
						system++;
						break;
					}
				}
				web += char.IsAsciiDigit(s[0]) && s.IndexOf(" [") is > 7 and < 80 && (Has(s, "\"GET ") || Has(s, "\"POST ") || Has(s, "\"HEAD ") || Has(s, "\"PUT ")) ? 1 : 0;
			}
		}
		if (lines == 0)
		{
			return None;
		}
		if (lines > 1 && level * 10 >= lines * 6 && (stamped * 2 >= lines || levelFirst * 10 >= lines * 6 && lines > 2))
		{
			return new Guess(NotesForm.Log, 0.95);
		}
		if (lines > 2 && full * 10 >= lines * 7 && level * 5 >= lines || system * 10 >= lines * 7 && lines > 1 || web * 10 >= lines * 7)
		{
			return new Guess(NotesForm.Log, 0.9);
		}
		return lines > 2 && full * 10 >= lines * 8 && said * 2 < lines ? new Guess(NotesForm.Log, 0.7) : None;
	}

	// ----- style sheets

	private static readonly HashSet<string> Styles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"color", "background", "background-color", "margin", "margin-top", "margin-bottom", "margin-left", "margin-right", "padding", "padding-top", "padding-bottom", "padding-left", "padding-right", "display", "position", "top", "left", "right", "bottom", "width", "height",
		"max-width", "min-width", "max-height", "min-height", "font", "font-size", "font-family", "font-weight", "line-height", "border", "border-radius", "border-color", "border-bottom", "border-top", "box-shadow", "opacity", "z-index", "overflow", "cursor", "transition", "transform",
		"text-align", "text-decoration", "flex", "flex-direction", "justify-content", "align-items", "gap", "grid-template-columns", "content", "float", "animation", "box-sizing", "white-space", "visibility", "filter", "outline", "letter-spacing", "fill", "stroke"
	};

	private static Guess Css(Text t)
	{
		string s = t.S;
		if (!s.Contains('{') || !s.Contains(':') || s.Contains("=>", StringComparison.Ordinal) || s.Contains("==", StringComparison.Ordinal))
		{
			return None;
		}
		int depth = 0, blocks = 0, known = 0, unknown = 0, from = 0, most = Math.Min(s.Length, 20_000);
		for (int i = 0; i < most; i++)
		{
			char c = s[i];
			if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
			{
				int e = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
				i = e < 0 ? most : e + 1;
				from = i + 1;
			}
			else if (c == '{')
			{
				ReadOnlySpan<char> name = s.AsSpan(from, i - from).Trim();
				if (name.Length is 0 or > 400 || name.IndexOfAny(";=$") >= 0 && name.IndexOf('[') < 0 || name[^1] == ')' && name[0] is not ('.' or '#' or '@' or ':') && name.IndexOf(':') < 0)
				{
					return None;
				}
				(depth, blocks, from) = (depth + 1, blocks + 1, i + 1);
			}
			else if (c is ';' or '}')
			{
				ReadOnlySpan<char> d = s.AsSpan(from, i - from).Trim();
				int colon = d.IndexOf(':');
				if (d.Length > 0 && depth > 0)
				{
					bool mine = colon > 0 && (d.StartsWith("--", StringComparison.Ordinal) || d[0] == '-' || Styles.Contains(d.Slice(0, colon).TrimEnd().ToString()));
					(known, unknown) = (known + (mine ? 1 : 0), unknown + (mine ? 0 : 1));
				}
				depth -= c == '}' ? 1 : 0;
				from = i + 1;
				if (depth < 0)
				{
					return None;
				}
			}
		}
		return blocks > 0 && known > 1 && known >= unknown && (depth == 0 || s.Length > most) ? new Guess(NotesForm.Css, 0.92) : None;
	}

	// ----- programs

	private ref struct Tally
	{
		internal double Points;

		internal int Lines;

		private ulong _once, _twice;

		// The same mark counts once, and half a second time.
		internal void Mark(int which, double worth)
		{
			ulong bit = 1UL << which;
			if ((_once & bit) == 0)
			{
				(_once, Points) = (_once | bit, Points + worth);
			}
			else if ((_twice & bit) == 0)
			{
				(_twice, Points) = (_twice | bit, Points + worth / 2.0);
			}
		}

		internal readonly bool Done(int which) => (_twice & (1UL << which)) != 0;
	}

	private static readonly (string What, double Worth)[] SharpIn =
	{
		("Console.Write", 3.0), ("Console.Read", 3.0), ("{ get;", 3.0), ("{ get }", 1.0), ("async Task", 3.0), ("foreach (", 2.0), ("string.", 1.5), ("internal ", 2.0), ("readonly ", 1.0), ("nameof(", 2.5), (" => ", 0.5), ("var ", 0.5), ("string ", 1.0), ("bool ", 0.5), ("public ", 1.0), ("private ", 1.0),
		("namespace ", 1.5), ("static void Main", 2.0), ("List<", 1.0), ("Dictionary<", 1.5), ("#region", 2.0), ("[DllImport", 4.0), ("out _", 2.0), ("new ", 0.5), ("sealed ", 2.0), ("record ", 1.0), (" is null", 1.5), ("$\"", 1.0), ("IEnumerable<", 2.0), ("TimeSpan.", 2.0), ("Environment.", 1.0), ("catch (Exception", 2.0), ("override ", 1.0)
	};

	private static readonly (string What, double Worth)[] CppIn =
	{
		("std::", 3.0), ("cout <<", 3.0), ("printf(", 2.0), ("int main(", 3.0), ("nullptr", 2.0), ("->", 1.0), ("void ", 0.5), ("char *", 2.0), ("char* ", 2.0), ("const char", 2.0), ("DWORD ", 2.0), ("HRESULT ", 2.5), ("HANDLE ", 2.0), ("LPCWSTR", 2.5), ("uint32_t", 2.0), ("uint8_t", 2.0), ("size_t", 2.0), ("template <", 3.0), ("template<", 3.0), ("public:", 2.0),
		("private:", 2.0), ("typedef ", 2.0), ("struct ", 1.0), ("sizeof(", 1.5), ("malloc(", 2.0), ("NULL", 1.0), ("unsigned ", 1.0), ("WINAPI", 2.0), ("using namespace ", 2.5), ("auto ", 0.5), ("int ", 0.5)
	};

	private static readonly (string What, double Worth)[] JavaIn =
	{
		("System.out.", 4.0), ("String[] args", 3.0), ("public class ", 1.5), ("import java", 4.0), ("@Override", 3.0), (" implements ", 2.0), (" extends ", 1.0), ("final ", 1.0), ("boolean ", 2.0), ("private ", 1.0), ("public ", 1.0), ("String ", 1.0), ("throws ", 2.0), ("new ArrayList", 2.5), ("package ", 1.5)
	};

	private static readonly (string What, double Worth)[] ScriptIn =
	{
		("console.log(", 4.0), ("document.", 2.0), ("window.", 2.0), (" === ", 3.0), (" !== ", 3.0), ("require('", 3.0), ("require(\"", 3.0), ("module.exports", 4.0), ("function(", 2.0), ("function (", 2.0), ("() => ", 1.5), (") => {", 2.0), ("addEventListener(", 3.0), ("const ", 1.0), ("let ", 1.0), ("async function", 2.5), ("await ", 0.5), ("JSON.stringify(", 3.0),
		("JSON.parse(", 3.0), (".forEach(", 1.5), (".map(", 1.5), (".then(", 2.0), ("undefined", 1.5), (": string", 1.5), (": number", 1.5), (": boolean", 1.5), ("typeof ", 1.5), ("Math.", 1.0), ("import {", 2.0), ("export ", 1.5), ("`", 0.5)
	};

	private static readonly (string What, double Worth)[] PythonIn =
	{
		("self.", 2.0), ("__init__", 4.0), ("__name__", 4.0), ("range(", 1.5), ("lambda ", 1.5), ("print(", 1.5), (" None", 1.0), ("True", 0.5), ("False", 0.5), ("len(", 1.0), (" in ", 0.3), ("open(", 0.5), (".append(", 1.5), (".format(", 1.0), ("os.path", 2.5), ("f\"", 0.5), ("sys.argv", 3.0), ("np.", 1.0), ("pd.", 1.0), ("\"\"\"", 1.0)
	};

	private static readonly (string What, double Worth)[] ShellIn =
	{
		("$_", 2.0), ("$true", 2.5), ("$false", 2.5), ("$null", 2.5), ("$env:", 3.0), ("$PSScriptRoot", 4.0), ("$PSVersionTable", 4.0), (" -eq ", 2.0), (" -ne ", 2.0), (" -like ", 2.0), (" -match ", 2.0), (" -gt ", 1.5), (" -lt ", 1.5), (" -and ", 1.0), (" -not ", 1.0), ("HKLM:\\", 2.0), ("HKCU:\\", 2.0), ("Registry::", 2.0), ("[pscustomobject]", 3.0),
		("[PSCustomObject]", 3.0), ("[CmdletBinding", 4.0), ("-ErrorAction ", 2.0), ("@{", 1.0), ("@(", 1.0), ("[string]$", 3.0), ("[int]$", 3.0), ("[switch]$", 3.0), ("[System.", 1.0), ("<#", 2.0), ("#Requires", 4.0), ("param(", 2.0), ("param (", 2.0), ("foreach ($", 3.0), ("if (-not", 2.5), ("| Out-Null", 2.0)
	};

	private static void Marks(ref Tally t, ReadOnlySpan<char> s, (string What, double Worth)[] all)
	{
		for (int i = 0; i < all.Length; i++)
		{
			if (!t.Done(i) && Has(s, all[i].What))
			{
				t.Mark(i, all[i].Worth);
			}
		}
	}

	private static Guess Code(Text t)
	{
		Tally batch = default, shell = default, sharp = default, cpp = default, java = default, script = default, python = default, sql = default;
		int shaped = 0, full = 0;
		ReadOnlySpan<char> one = t[0];
		if (one.StartsWith("#!", StringComparison.Ordinal))
		{
			return one.Contains("python", StringComparison.Ordinal) ? new Guess(NotesForm.Python, 1.0) : one.Contains("pwsh", StringComparison.Ordinal) ? new Guess(NotesForm.PowerShell, 1.0) : one.Contains("node", StringComparison.Ordinal) ? new Guess(NotesForm.JavaScript, 1.0) : None;
		}
		for (int i = 0; i < t.Count; i++)
		{
			ReadOnlySpan<char> s = t[i];
			if (s.Length == 0)
			{
				continue;
			}
			full++;
			char last = s[^1];
			bool remark = s.StartsWith("//", StringComparison.Ordinal) || s.StartsWith("/*", StringComparison.Ordinal) || s[0] == '*' && (s.Length == 1 || s[1] is ' ' or '/');
			bool shape = remark || last is ';' or '{' or '}' or '(' || last is ',' or ')' or ':' && (t.In(i) > 0 || s.IndexOfAny("(=<") >= 0) || s[0] is '#' or '@' or '{' or '}' || s[0] == '[' && last == ']' || t.In(i) > 0 && s.IndexOfAny("=(.<") >= 0 && !Sentence(s);
			shaped += shape ? 1 : 0;
			Batch(ref batch, s);
			Shell(ref shell, s, t.In(i) > 0);
			if (!remark)
			{
				Marks(ref sharp, s, SharpIn);
				Marks(ref cpp, s, CppIn);
				Marks(ref java, s, JavaIn);
				Marks(ref script, s, ScriptIn);
				if (s.StartsWith("using ", StringComparison.Ordinal) && last == ';')
				{
					sharp.Mark(60, At(s, "using System") ? 4.0 : At(s, "using namespace") ? 0.0 : 2.5);
				}
				if (s.StartsWith("#include", StringComparison.Ordinal) && s.IndexOfAny("<\"") > 0)
				{
					cpp.Mark(60, 5.0);
				}
				if (s[0] == '#' && (At(s, "#define ") || At(s, "#pragma ") || At(s, "#ifdef ") || At(s, "#ifndef ") || At(s, "#endif")))
				{
					cpp.Mark(61, 2.5);
				}
				if (s.StartsWith("import ", StringComparison.Ordinal) && (Has(s, " from '") || Has(s, " from \"")) || s.StartsWith("export default ", StringComparison.Ordinal))
				{
					script.Mark(60, 5.0);
				}
				if ((s.StartsWith("const ", StringComparison.Ordinal) || s.StartsWith("let ", StringComparison.Ordinal) || s.StartsWith("var ", StringComparison.Ordinal)) && s.IndexOf('=') > 0)
				{
					script.Mark(61, s[0] == 'v' ? 1.0 : 2.5);
				}
			}
			Python(ref python, s, t.In(i) > 0, last);
			Sql(ref sql, s, t.In(i) > 0, last);
		}
		// a program is made of lines that look like one
		double c = shaped >= full * 0.55 ? 1.0 : 0.0;
		bool single = full == 1, sentence = single && Sentence(one.Length > 0 ? one : t[Math.Min(1, t.Count - 1)]);
		ReadOnlySpan<double> points = stackalloc double[]
		{
			batch.Lines >= full * 0.6 ? batch.Points : 0.0, shell.Lines >= full * 0.6 ? shell.Points : 0.0, sharp.Points * c, cpp.Points * c, java.Points * c, script.Points * c, python.Lines >= full * 0.7 ? python.Points : 0.0, sql.Lines >= full * 0.6 ? sql.Points : 0.0
		};
		ReadOnlySpan<NotesForm> forms = stackalloc NotesForm[] { NotesForm.Batch, NotesForm.PowerShell, NotesForm.CSharp, NotesForm.Cpp, NotesForm.Java, NotesForm.JavaScript, NotesForm.Python, NotesForm.Sql };
		int best = 0;
		double next = 0.0;
		for (int i = 1; i < points.Length; i++)
		{
			if (points[i] > points[best])
			{
				(next, best) = (Math.Max(next, points[best]), i);
			}
			else
			{
				next = Math.Max(next, points[i]);
			}
		}
		double most = points[best] - (sentence ? 2.5 : 0.0);
		return most >= 4.0 && points[best] - next >= 0.75 ? new Guess(forms[best], Math.Min(0.97, 0.5 + most / 20.0)) : None;
	}

	// ----- batch files

	private static readonly HashSet<string> Programs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"bcdedit", "powercfg", "netsh", "schtasks", "taskkill", "icacls", "takeown", "dism", "sfc", "fsutil", "wmic", "robocopy", "xcopy", "attrib", "rmdir", "mkdir", "chkdsk", "ipconfig", "regsvr32", "rundll32", "bcdboot", "diskpart", "pnputil", "wevtutil", "gpupdate", "cscript", "certutil", "tasklist", "reagentc", "dispdiag", "w32tm", "lodctr"
	};

	private static readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> ProgramsBy = Programs.GetAlternateLookup<ReadOnlySpan<char>>();

	internal static bool IsRegLine(ReadOnlySpan<char> s)
	{
		s = s.TrimStart("@ \t");
		ReadOnlySpan<char> w = Word(s, out ReadOnlySpan<char> rest);
		if (!w.Equals("reg", StringComparison.OrdinalIgnoreCase) && !w.Equals("reg.exe", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		w = Word(rest, out rest);
		return (w.Equals("add", StringComparison.OrdinalIgnoreCase) || w.Equals("delete", StringComparison.OrdinalIgnoreCase)) && At(rest.TrimStart('"'), "HK");
	}

	private static void Batch(ref Tally t, ReadOnlySpan<char> line)
	{
		ReadOnlySpan<char> s = line.TrimStart('@').TrimStart(), w = Word(s, out ReadOnlySpan<char> rest);
		if (s.Length == 0)
		{
			return;
		}
		bool hit = true, named = rest.Length > 0 && (rest[0] is '"' or '%' or '/' or '\\' or '*' or '.' || rest.Length > 1 && rest[1] == ':' || rest.IndexOf(' ') is var sp && (sp < 0 ? rest : rest.Slice(0, sp)).Contains('\\'));
		bool Is(ReadOnlySpan<char> w, string what) => w.Equals(what, StringComparison.OrdinalIgnoreCase) || w.Length == what.Length + 4 && w.StartsWith(what, StringComparison.OrdinalIgnoreCase) && w.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
		if (s.StartsWith("::", StringComparison.Ordinal) || Is(w, "rem"))
		{
			t.Mark(0, 1.5);
		}
		else if (Is(w, "echo"))
		{
			bool off = Is(rest, "off") || Is(rest, "on");
			t.Mark(1, off ? line[0] == '@' ? 5.0 : 3.0 : 1.0);
		}
		else if (At(s, "echo.") || At(s, "echo:"))
		{
			t.Mark(2, 2.0);
		}
		else if (s[0] == ':' && s.Length > 3 && char.IsAsciiLetter(s[1]) && s.Slice(1).IndexOfAny(" :.,;)(") < 0)
		{
			t.Mark(3, 2.0);
		}
		else if (Is(w, "goto") && rest.Length > 0 && rest.IndexOf(' ') < 0)
		{
			t.Mark(4, 2.5);
		}
		else if (Is(w, "setlocal") || Is(w, "endlocal") || Is(w, "pushd") || Is(w, "popd"))
		{
			t.Mark(5, 2.5);
		}
		else if (Is(w, "set") && (At(rest, "/a ") || At(rest, "/p ") || Name(rest)))
		{
			t.Mark(6, 2.5);
		}
		else if (Is(w, "if") && (rest = At(rest, "not ") ? rest.Slice(4).TrimStart() : rest).Length > 0 && (At(rest, "exist ") || At(rest, "defined ") || At(rest, "errorlevel ") || At(rest, "/i ") || rest[0] is '"' or '%' or '!'))
		{
			t.Mark(7, 3.0);
		}
		else if (Is(w, "for") && (At(rest, "/f ") || At(rest, "/d ") || At(rest, "/l ") || At(rest, "/r ") || rest.Length > 1 && rest[0] == '%'))
		{
			t.Mark(8, 4.0);
		}
		else if (Is(w, "call") && (rest.Length > 0 && rest[0] is ':' or '"' or '%' || rest.Contains(".bat", StringComparison.OrdinalIgnoreCase) || rest.Contains(".cmd", StringComparison.OrdinalIgnoreCase)))
		{
			t.Mark(9, 2.5);
		}
		else if (Is(w, "reg") && (IsRegLine(s) || At(rest, "query ") || At(rest, "import ") || At(rest, "export ") || At(rest, "load ") || At(rest, "unload ")))
		{
			t.Mark(10, IsRegLine(s) ? 4.5 : 3.0);
		}
		else if (Is(w, "sc") && (At(rest, "config ") || At(rest, "stop ") || At(rest, "start ") || At(rest, "delete ") || At(rest, "create ") || At(rest, "query") || At(rest, "failure ") || At(rest, "sdset ")))
		{
			t.Mark(rest[1] is 'o' or 'O' ? 11 : 12, 2.5);
		}
		else if (Is(w, "net") && (At(rest, "stop ") || At(rest, "start ") || At(rest, "user ") || At(rest, "use ") || At(rest, "localgroup ") || At(rest, "accounts")))
		{
			t.Mark(13, 2.5);
		}
		else if (ProgramsBy.Contains(w.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? w.Slice(0, w.Length - 4) : w))
		{
			bool way = named || rest.Length == 0 || rest.IndexOf('/') >= 0 || rest.IndexOf('-') >= 0 || rest.IndexOf('=') >= 0 || !Sentence(s);
			t.Mark(14 + (w.Length + w[0]) % 12, way ? 2.0 : 0.0);
			hit = way;
		}
		else if (Is(w, "pause") && rest.Length == 0 || Is(w, "cls") && rest.Length == 0 || Is(w, "exit") && (rest.Length == 0 || At(rest, "/b")))
		{
			t.Mark(w.Length == 4 ? 27 : 28, 1.5);
		}
		else if (Is(w, "timeout") && (At(rest, "/t") || rest.Length > 0 && char.IsAsciiDigit(rest[0])) || Is(w, "shutdown") && named || Is(w, "chcp") || Is(w, "ping") && Has(rest, "-n ") || Is(w, "start") && (named || At(rest, "http")) || Is(w, "powershell") && At(rest, "-") || Is(w, "color") && rest.Length is 1 or 2)
		{
			t.Mark(29, 2.0);
		}
		else if (named && (Is(w, "cd") || Is(w, "copy") || Is(w, "move") || Is(w, "del") || Is(w, "erase") || Is(w, "md") || Is(w, "rd") || Is(w, "ren") || Is(w, "type") || Is(w, "find") || Is(w, "findstr") || Is(w, "curl")))
		{
			t.Mark(30, 2.0);
		}
		else if (Is(w, "title") && rest.Length > 0)
		{
			t.Mark(31, 0.5);
		}
		else
		{
			hit = s[0] is '(' or ')' || s[0] == '%' || At(s, "if ") || At(s, "for ") || At(s, "else");
		}
		if (line.Contains("%~", StringComparison.Ordinal))
		{
			t.Mark(32, 3.0);
		}
		int p = line.IndexOf('%');
		if (p >= 0 && line.Slice(p + 1).IndexOf('%') is > 1 and var e && line.Slice(p + 1, e).IndexOfAnyExcept(Names) < 0)
		{
			t.Mark(33, 1.5);
		}
		if (line.Contains(">nul", StringComparison.OrdinalIgnoreCase) || line.Contains("> nul", StringComparison.OrdinalIgnoreCase))
		{
			t.Mark(34, 2.0);
		}
		t.Lines += hit ? 1 : 0;

		// name=, "name=
		static bool Name(ReadOnlySpan<char> s)
		{
			s = s.TrimStart('"');
			int e = s.IndexOf('=');
			return e > 0 && s.Slice(0, e).IndexOfAnyExcept(Names) < 0;
		}
	}

	private static readonly System.Buffers.SearchValues<char> Names = System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_()");

	// ----- PowerShell

	private static readonly HashSet<string> Verbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"Get", "Set", "New", "Remove", "Add", "Start", "Stop", "Restart", "Enable", "Disable", "Import", "Export", "ConvertTo", "ConvertFrom", "Write", "Read", "Test", "Invoke", "Select", "Where", "ForEach", "Out", "Register", "Unregister", "Install", "Uninstall", "Update", "Join", "Split",
		"Copy", "Move", "Rename", "Clear", "Measure", "Sort", "Group", "Format", "Resolve", "Wait", "Push", "Pop", "Enter", "Exit", "Suspend", "Resume", "Save", "Show", "Checkpoint", "Optimize", "Repair", "Compare", "Expand", "Compress", "Find", "Unblock"
	};

	private static readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> VerbsBy = Verbs.GetAlternateLookup<ReadOnlySpan<char>>();

	// A command of PowerShell at this place: its length, or 0.
	internal static int Cmdlet(ReadOnlySpan<char> s)
	{
		int n = 0;
		while (n < s.Length && char.IsAsciiLetter(s[n]))
		{
			n++;
		}
		if (n < 3 || n + 3 >= s.Length || s[n] != '-' || !char.IsAsciiLetterUpper(s[n + 1]) && !char.IsAsciiLetterUpper(s[0]) || !VerbsBy.Contains(s.Slice(0, n)))
		{
			return 0;
		}
		int e = n + 1;
		while (e < s.Length && char.IsAsciiLetterOrDigit(s[e]))
		{
			e++;
		}
		return e - n > 3 && (e == s.Length || s[e] is not ('-' or '.')) ? e : 0;
	}

	private static void Shell(ref Tally t, ReadOnlySpan<char> s, bool inside)
	{
		bool hit = s[0] is '#' or '}' or '{' or ')' or '(' or '|' or '@' or '\'' or '"' or '[' or '<' or '.' or '&' or '-';
		if (s[0] == '$')
		{
			int n = 1;
			while (n < s.Length && (Letter(s[n]) || s[n] is ':' or '.'))
			{
				n++;
			}
			ReadOnlySpan<char> rest = s.Slice(n).TrimStart();
			if (n > 1 && rest.Length > 0 && (rest[0] == '=' || At(rest, "+=") || At(rest, "|")))
			{
				t.Mark(50, 2.5);
				hit = true;
			}
			hit |= n > 2;
		}
		else if (At(s, "function ") && s.Slice(9) is var f && f.Length > 0)
		{
			t.Mark(51, Cmdlet(f) > 0 || f.IndexOf('-') > 0 ? 4.0 : 0.5);
			hit = true;
		}
		// commands stand where a statement begins
		bool start = true;
		int found = 0;
		for (int i = 0; i < s.Length && found < 3; i++)
		{
			char c = s[i];
			if (start && char.IsAsciiLetter(c))
			{
				int n = Cmdlet(s.Slice(i));
				if (n > 0)
				{
					found++;
					t.Mark(52 + (n + s[i + n - 1]) % 6, 2.5);
					hit = true;
					ReadOnlySpan<char> rest = s.Slice(i + n);
					int dash = rest.IndexOf(" -");
					if (dash >= 0 && dash + 3 < rest.Length && char.IsAsciiLetterUpper(rest[dash + 2]) && char.IsAsciiLetterLower(rest[dash + 3]))
					{
						t.Mark(58, 2.0);
					}
					i += n;
				}
				while (i < s.Length && Letter(s[i]))
				{
					i++;
				}
				start = false;
				i--;
				continue;
			}
			start = c is '|' or '(' or '=' or '{' or ';' or '&' || start && c is ' ' or '\t';
		}
		Marks(ref t, s, ShellIn);
		if (s[0] == '#')
		{
			return;
		}
		hit |= inside || At(s, "if (") || At(s, "if(") || At(s, "foreach") || At(s, "try") || At(s, "catch") || At(s, "finally") || At(s, "else") || At(s, "param") || At(s, "return") || At(s, "while") || At(s, "switch") || Has(s, " -") && Has(s, "$");
		t.Lines += hit ? 1 : 0;
	}

	// ----- Python

	private static void Python(ref Tally t, ReadOnlySpan<char> s, bool inside, char last)
	{
		bool hit = inside || s[0] is '#' or '@' or ')' or ']' or '}' or '"' or '\'';
		if (s[0] == '#')
		{
			t.Lines++;
			return;
		}
		if (last == ':')
		{
			if ((At(s, "def ") || At(s, "async def ")) && Has(s, "("))
			{
				t.Mark(40, 4.0);
				hit = true;
			}
			else if (s.StartsWith("class ", StringComparison.Ordinal) && s.Count(' ') < 4)
			{
				t.Mark(41, 3.0);
				hit = true;
			}
			else if (s.StartsWith("if ", StringComparison.Ordinal) || s.StartsWith("elif ", StringComparison.Ordinal) || s.StartsWith("while ", StringComparison.Ordinal) || s.StartsWith("with ", StringComparison.Ordinal) || s.StartsWith("for ", StringComparison.Ordinal) && Has(s, " in "))
			{
				t.Mark(s[0] == 'f' ? 42 : 43, s.IndexOfAny("=(<>._[") > 0 ? 2.5 : 1.0);
				hit = true;
			}
			else if (s is "else:" or "try:" or "finally:" || s.StartsWith("except", StringComparison.Ordinal))
			{
				t.Mark(44, 2.5);
				hit = true;
			}
		}
		else if (s.StartsWith("import ", StringComparison.Ordinal) && last != ';' && s.Slice(7).IndexOfAny("'\"{/") < 0 && (s.Count(' ') == 1 || Has(s, " as ") || Has(s, ", ")))
		{
			t.Mark(45, 2.5);
			hit = true;
		}
		else if (s.StartsWith("from ", StringComparison.Ordinal) && Has(s, " import ") && last != '.')
		{
			t.Mark(46, 3.5);
			hit = true;
		}
		Marks(ref t, s, PythonIn);
		hit |= last != ';' && s.IndexOfAny("=(") > 0 && !Sentence(s);
		t.Lines += hit ? 1 : 0;
	}

	// ----- SQL

	private static readonly (string What, double Worth)[] SqlAt =
	{
		("SELECT ", 1.5), ("INSERT INTO ", 3.5), ("DELETE FROM ", 2.5), ("CREATE TABLE ", 4.0), ("CREATE VIEW ", 3.5), ("CREATE INDEX ", 3.5), ("CREATE PROCEDURE ", 3.5), ("CREATE DATABASE ", 3.5), ("CREATE FUNCTION ", 3.0), ("CREATE OR REPLACE ", 3.0), ("ALTER TABLE ", 4.0), ("DROP TABLE ", 4.0), ("FROM ", 1.5), ("WHERE ", 1.5), ("INNER JOIN ", 2.5), ("LEFT JOIN ", 2.5), ("JOIN ", 1.5),
		("ORDER BY ", 1.5), ("GROUP BY ", 1.5), ("HAVING ", 1.5), ("VALUES ", 1.5), ("VALUES(", 2.0), ("DECLARE @", 3.5), ("AND ", 0.5), ("SET ", 0.5), ("BEGIN", 0.5), ("END", 0.5), ("COMMIT", 1.0), ("EXEC ", 1.5)
	};

	private static readonly (string What, double Worth)[] SqlIn = { (" FROM ", 1.0), (" WHERE ", 1.0), (" VALUES", 1.0), (" ORDER BY ", 1.0), (" GROUP BY ", 1.0), (" JOIN ", 1.5), ("SELECT * ", 2.0), ("COUNT(", 1.0), ("VARCHAR", 2.0), ("PRIMARY KEY", 2.0), ("NOT NULL", 1.5), (" SET ", 1.0) };

	private static void Sql(ref Tally t, ReadOnlySpan<char> s, bool inside, char last)
	{
		if (s.StartsWith("--", StringComparison.Ordinal))
		{
			t.Lines++;
			return;
		}
		bool hit = inside || s[0] is '(' or ')' || last == ',';
		for (int i = 0; i < SqlAt.Length; i++)
		{
			if (At(s, SqlAt[i].What))
			{
				t.Mark(i, SqlAt[i].Worth);
				if (SqlAt[i].Worth >= 1.5 && s.StartsWith(SqlAt[i].What, StringComparison.Ordinal))
				{
					t.Mark(50, 1.0);   // (written in capitals)
				}
				hit = true;
				break;
			}
		}
		if (At(s, "UPDATE ") && s.Contains(" SET ", StringComparison.OrdinalIgnoreCase) && s.IndexOf('=') > 0)
		{
			t.Mark(51, 4.0);
			hit = true;
		}
		if (s is "GO")
		{
			t.Mark(52, 1.5);
			hit = true;
		}
		if (hit)
		{
			for (int i = 0; i < SqlIn.Length; i++)
			{
				if (!t.Done(30 + i) && s.Contains(SqlIn[i].What, StringComparison.OrdinalIgnoreCase))
				{
					t.Mark(30 + i, SqlIn[i].Worth);
				}
			}
			if (last == ';')
			{
				t.Mark(53, 1.0);
			}
		}
		t.Lines += hit ? 1 : 0;
	}

	// ----- INI and TOML

	private static Guess Sections(Text t)
	{
		int sections = 0, pairs = 0, remarks = 0, other = 0, toml = 0, loose = 0;
		for (int i = 0; i < t.Count; i++)
		{
			ReadOnlySpan<char> s = t[i];
			if (s.Length == 0)
			{
				continue;
			}
			if (s[0] is ';' or '#')
			{
				remarks++;
				continue;
			}
			int e = s.IndexOf('=');
			if (s[0] == '[' && s.Length > 2 && (s[^1] == ']' || s.IndexOf("] #") > 0 || s.IndexOf("] ;") > 0) && e < 0)
			{
				ReadOnlySpan<char> name = s.Slice(1).TrimStart('[');
				if (char.IsAsciiDigit(name[0]) && Stamp(name, out _) > 0)
				{
					other++;   // (the time of a message)
					continue;
				}
				sections++;
				toml += s.StartsWith("[[", StringComparison.Ordinal) ? 2 : 0;
				continue;
			}
			if (e > 0 && e < 120 && s.Slice(0, e).IndexOfAny("(){};<>") < 0)
			{
				pairs++;
				ReadOnlySpan<char> v = s.Slice(e + 1).Trim();
				bool quoted = v.Length > 1 && v[0] is '"' or '\'', list = v.Length > 0 && v[0] is '[' or '{';
				bool typed = quoted || list || v is "true" or "false" || v.Length > 0 && (char.IsAsciiDigit(v[0]) || v[0] is '-' or '+');
				toml += (quoted || list) && s[e - 1] == ' ' ? 1 : 0;
				loose += typed ? 0 : 1;
				continue;
			}
			other++;
		}
		if (sections == 0 || pairs == 0 || pairs + sections < 3 || other * 10 > (pairs + sections + other) * 2)
		{
			return None;
		}
		return toml > 0 && loose == 0 ? new Guess(NotesForm.Toml, 0.9) : new Guess(NotesForm.Ini, pairs > 1 ? 0.9 : 0.7);
	}

	// ----- YAML

	private static readonly HashSet<string> Usual = new HashSet<string>(StringComparer.Ordinal)
	{
		"version", "services", "name", "image", "on", "jobs", "steps", "env", "apiVersion", "kind", "metadata", "spec", "hosts", "tasks", "build", "run", "uses", "with", "ports", "volumes", "environment", "depends_on", "runs-on", "branches", "script", "stages", "dependencies", "language", "title", "description", "type", "default", "properties", "openapi", "paths", "host", "port", "config", "settings", "enabled"
	};

	private static Guess Yaml(Text t)
	{
		int keys = 0, items = 0, other = 0, low = 0, usual = 0, nests = 0, typed = 0, open = -1;
		bool begins = false;
		for (int i = 0; i < t.Count; i++)
		{
			ReadOnlySpan<char> s = t[i];
			if (s.Length == 0 || s[0] == '#')
			{
				continue;
			}
			if (s is "---")
			{
				begins |= keys + items + other == 0;
				continue;
			}
			int depth = t.In(i);
			if (open >= 0)
			{
				nests += depth > open || depth == open && s[0] == '-' ? 1 : 0;
				open = -1;
			}
			ReadOnlySpan<char> v = s;
			bool item = s.StartsWith("- ", StringComparison.Ordinal);
			if (item)
			{
				items++;
				v = s.Slice(2).TrimStart();
			}
			int n = 0;
			while (n < v.Length && (Letter(v[n]) || v[n] is '-' or '.' or '/'))
			{
				n++;
			}
			if (n > 0 && n < v.Length && v[n] == ':' && (n + 1 == v.Length || v[n + 1] == ' ') && char.IsAsciiLetter(v[0]))
			{
				keys++;
				low += char.IsAsciiLetterLower(v[0]) ? 1 : 0;
				usual += Usual.Contains(v.Slice(0, n).ToString()) ? 1 : 0;
				ReadOnlySpan<char> value = v.Slice(n + 1).Trim();
				if (value.Length == 0 || value is "|" or ">" or "|-" or ">-")
				{
					open = depth;
				}
				else
				{
					typed += value is "true" or "false" || value[0] is '"' or '\'' or '[' or '{' || char.IsAsciiDigit(value[0]) ? 1 : 0;
				}
			}
			else if (!item && depth == 0)
			{
				other++;
			}
		}
		if (other > 0 || keys < 2 || low * 10 < keys * 7)
		{
			return None;
		}
		return begins && keys > 1 || nests > 0 && keys > 2 && (usual > 0 && (usual > 1 || typed > 0) || typed > 1) ? new Guess(NotesForm.Yaml, usual > 1 ? 0.9 : 0.75) : None;
	}

	// ----- tables

	private static Guess Table(Text t)
	{
		if (t.Full < 2)
		{
			return None;
		}
		foreach (char mark in "\t;,|")
		{
			int lines = 0, same = -1, loose = 0, wordy = 0, sums = 0;
			bool good = mark != '|' || !Ruled(t);
			for (int i = 0; i < t.Count && good; i++)
			{
				ReadOnlySpan<char> s = t.S.AsSpan(t.Start(i), t[i].Length + t.In(i));   // (a tab at the beginning counts)
				if (t[i].Length == 0)
				{
					continue;
				}
				int n = 0;
				bool quoted = false;
				for (int k = 0; k < s.Length; k++)
				{
					if (s[k] == '"')
					{
						quoted = !quoted;
					}
					else if (s[k] == mark && !quoted)
					{
						n++;
						loose += k + 1 < s.Length && s[k + 1] == ' ' ? 1 : 0;
					}
				}
				// (empty fields at the end were cut off with the space)
				good = n > 0 && (same < 0 || n == same || mark == '\t' && n < same);
				same = Math.Max(same, n);
				lines++;
				wordy += Sentence(t[i]) ? 1 : 0;
				sums += t[i].IndexOfAnyExcept("0123456789,. ") < 0 && mark == ',' ? 1 : 0;
			}
			if (!good || lines < 2 || wordy * 3 > lines)
			{
				continue;
			}
			int marks = lines * same;
			if (mark == '\t' ? same > 1 || lines > 2 : same > 1 && lines > 2 && loose * 2 < marks && sums < lines)
			{
				return new Guess(NotesForm.Csv, mark == '|' ? 0.65 : 0.85);
			}
			if (mark != '\t' && same == 1 && lines > 3 && loose == 0 && mark != '|' && sums < lines)
			{
				// two columns: only with a line of names and numbers below it
				int numbers = 0;
				for (int i = 1; i < t.Count; i++)
				{
					int m = t[i].LastIndexOf(mark);
					numbers += m >= 0 && m + 1 < t[i].Length && (char.IsAsciiDigit(t[i][m + 1]) || t[i][m + 1] is '-' or '"') ? 1 : 0;
				}
				ReadOnlySpan<char> one = t[0];
				if (numbers >= lines - 1 && one.IndexOfAnyInRange('0', '9') < 0)
				{
					return new Guess(NotesForm.Csv, 0.75);
				}
			}
		}
		return None;
	}

	// ----- Markdown

	// The line |---|---| below the names of a table.
	private static bool Rule(ReadOnlySpan<char> s) => s.Length > 4 && s.IndexOfAnyExcept("|-: ") < 0 && s.Contains("--", StringComparison.Ordinal) && s.Contains('|');

	private static bool Ruled(Text t) => t.Count > 2 && (Rule(t[1]) && t[0].Contains('|') || Rule(t[2]) && t[1].Contains('|'));

	private static bool Fenced(Text t)
	{
		int n = 0;
		for (int i = 0; i < t.Count; i++)
		{
			n += t[i].StartsWith("```", StringComparison.Ordinal) ? 1 : 0;
		}
		return n > 1;
	}

	private static Guess Markdown(Text t)
	{
		int heads = 0, deep = 0, fences = 0, links = 0, bold = 0, tables = 0, tasks = 0, code = 0;
		bool inside = false;
		for (int i = 0; i < t.Count; i++)
		{
			ReadOnlySpan<char> s = t[i];
			if (s.Length == 0)
			{
				continue;
			}
			if (s.StartsWith("```", StringComparison.Ordinal))
			{
				(inside, fences) = (!inside, fences + 1);
				continue;
			}
			if (inside)
			{
				continue;
			}
			int n = 0;
			while (n < s.Length && s[n] == '#')
			{
				n++;
			}
			if (n is > 0 and < 7 && s.Length > n + 1 && s[n] == ' ' && t.In(i) == 0)
			{
				// (one line of # below the other is a remark in some file)
				if (!(i > 0 && t[i - 1].StartsWith("#", StringComparison.Ordinal)) && !(i + 1 < t.Count && t[i + 1].StartsWith("#", StringComparison.Ordinal) && n == 1))
				{
					heads++;
					deep += n > 1 ? 1 : 0;
				}
			}
			int a = s.IndexOf("](");
			links += a > 0 && s.Slice(a).IndexOf(')') > 2 && s.Slice(0, a).IndexOf('[') >= 0 ? 1 : 0;
			int b = s.IndexOf("**");
			bold += b >= 0 && s.Slice(b + 2).IndexOf("**") > 0 ? 1 : 0;
			tables += Rule(s) && i > 0 && t[i - 1].Contains('|') ? 1 : 0;
			tasks += s.StartsWith("- [ ] ", StringComparison.Ordinal) || s.StartsWith("- [x] ", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
			code += s.Count('`') > 1 ? 1 : 0;
		}
		int kinds = (heads > 0 ? 1 : 0) + (fences > 1 ? 1 : 0) + (links > 0 ? 1 : 0) + (bold > 0 ? 1 : 0) + (tables > 0 ? 1 : 0) + (tasks > 0 ? 1 : 0) + (code > 0 ? 1 : 0);
		bool frame = heads > 0 || fences > 1 || tables > 0;
		return frame && kinds > 1 ? new Guess(NotesForm.Markdown, kinds > 2 ? 0.92 : 0.75) : heads > 1 && deep > 0 ? new Guess(NotesForm.Markdown, 0.8) : tables > 0 ? new Guess(NotesForm.Markdown, 0.7) : None;
	}

	// What a text wants to be that is not recognised because it has a mistake in it: only asked when it is to be checked or tidied.
	internal static string Meant(ReadOnlySpan<char> s)
	{
		s = s.TrimStart().TrimStart('\uFEFF');
		ReadOnlySpan<char> rest = s.Length < 2 ? default : s.Slice(1).TrimStart();
		return rest.Length == 0 ? "" : s[0] == '{' && rest[0] is '"' or '\'' or '\u201C' or '/' || s[0] == '[' && rest[0] is '"' or '{' or '[' ? "Json" : s[0] == '<' && (char.IsLetter(s[1]) || s[1] is '?' or '!') ? "XML" : "";
	}

	// ----- a name for it

	// What a note of this kind is called until it has a name of its own: its first line is often only a bracket. Empty: by its first words.
	internal static string Title(string language, string start)
	{
		switch (language)
		{
		case "Registry":
			foreach (ReadOnlySpan<char> line in start.AsSpan().EnumerateLines())
			{
				ReadOnlySpan<char> s = line.Trim();
				if (IsRegKey(s))
				{
					s = s.Slice(1, s.Length - 2).TrimStart('-');
					string name = Clean(s.Slice(s.LastIndexOf('\\') + 1), "Registry");
					return start.Contains("; Undo file, made ", StringComparison.Ordinal) ? "Undo " + name : name;
				}
			}
			return "Registry";
		case "Batch":
			foreach (ReadOnlySpan<char> line in start.AsSpan().EnumerateLines())
			{
				ReadOnlySpan<char> s = line.Trim().TrimStart('@');
				if (At(s, "title ") || At(s, "rem ") || s.StartsWith("::", StringComparison.Ordinal))
				{
					s = s.StartsWith("::", StringComparison.Ordinal) ? s.Slice(2) : s.Slice(s.IndexOf(' '));
					string name = Clean(s.Trim(" =-*#:"), "");
					if (name.Length > 2)
					{
						return name;
					}
				}
			}
			return "Batch file";
		case "PowerShell":
			foreach (ReadOnlySpan<char> line in start.AsSpan().EnumerateLines())
			{
				ReadOnlySpan<char> s = line.Trim();
				if (At(s, "function ") || s.StartsWith("# ", StringComparison.Ordinal))
				{
					s = s[0] == '#' ? s.Slice(2) : Word(s.Slice(9), out _);
					string name = Clean(s.Trim(" =-*#"), "");
					if (name.Length > 2)
					{
						return name;
					}
				}
			}
			return "Script";
		case "CSV":
			char mark = NotesTable.Mark(start);
			return Clean(string.Join(", ", start.AsSpan().TrimStart().ToString().Split('\n', 2)[0].Split(mark).Select(f => f.Trim(" \t\r\"".ToCharArray())).Where(f => f.Length > 0)), "Table");
		case "Log":
			foreach (ReadOnlySpan<char> line in start.AsSpan().EnumerateLines())
			{
				ReadOnlySpan<char> s = line.TrimStart("[( ");
				if (s.Length > 9 && char.IsAsciiDigit(s[0]) && char.IsAsciiDigit(s[9]) && s[4] is '-' or '/' or '.' && s[7] == s[4])
				{
					return "Log " + s.Slice(0, 10).ToString().Replace('/', '-').Replace('.', '-');
				}
			}
			return "Log";
		case "Json":
			int q = start.IndexOf('"');
			foreach (string key in new[] { "\"name\"", "\"title\"" })
			{
				int at = start.IndexOf(key, StringComparison.Ordinal);
				if (at is >= 0 and < 400 && start.AsSpan(at + key.Length).TrimStart(" :") is var rest && rest.Length > 2 && rest[0] == '"' && rest.Slice(1).IndexOf('"') is > 0 and < 60 and var e)
				{
					return Clean(rest.Slice(1, e), "JSON");
				}
			}
			return q >= 0 && start.AsSpan().TrimStart() is ['{', ..] && start.AsSpan(q + 1).IndexOf('"') is > 0 and < 60 and var n ? Clean(start.AsSpan(q + 1, n), "JSON") : "JSON";
		case "XML" or "HTML":
			int title = start.IndexOf("<title>", StringComparison.OrdinalIgnoreCase);
			if (title >= 0 && start.AsSpan(title + 7).IndexOf('<') is > 0 and < 120 and var t)
			{
				return Clean(start.AsSpan(title + 7, t), language);
			}
			for (int i = start.IndexOf('<'); i >= 0 && i + 1 < start.Length; i = start.IndexOf('<', i + 1))
			{
				if (char.IsAsciiLetter(start[i + 1]))
				{
					return language == "HTML" ? "Page" : Clean(Word(start.AsSpan(i + 1), out _), "XML");
				}
			}
			return language;
		default:
			return "";
		}

		static string Clean(ReadOnlySpan<char> s, string otherwise)
		{
			s = s.Trim();
			s = s.Length > 32 ? s.Slice(0, 32).TrimEnd() : s;
			return s.Length == 0 ? otherwise : s.ToString();
		}
	}
}
