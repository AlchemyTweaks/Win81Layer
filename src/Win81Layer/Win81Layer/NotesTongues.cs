#nullable enable

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using Part = Win81Layer.NotesColours.Part;

namespace Win81Layer;

// The colours of what AvalonEdit does not know: registry files, batch files, INI, TOML, YAML, logs and tables. Each line that is
// shown is gone through once, letter by letter, and of a very long one only the beginning.
internal sealed class NotesTongues : DocumentColorizingTransformer
{
	internal static readonly string[] Names = { "Registry", "Batch", "INI", "TOML", "YAML", "Log", "CSV" };

	internal const int Most = 4000;

	internal readonly record struct Piece(int At, int Length, Part Part, bool Strong = false);

	private readonly string _name;

	private readonly Dictionary<Part, Brush> _inks = new Dictionary<Part, Brush>();

	private readonly List<Piece> _pieces = new List<Piece>();

	private ITextSourceVersion? _seen;

	private char _mark;

	internal NotesTongues(string name, FilesLook look)
	{
		_name = name;
		foreach (Part p in Enum.GetValues<Part>())
		{
			if (p != Part.Plain)
			{
				SolidColorBrush b = new SolidColorBrush(NotesColours.Tone(p, look));
				b.Freeze();
				_inks[p] = b;
			}
		}
	}

	internal string Name => _name;

	protected override void ColorizeLine(DocumentLine line)
	{
		TextDocument d = CurrentContext.Document;
		if (line.Length == 0)
		{
			return;
		}
		if (_name == "CSV" && !ReferenceEquals(_seen, d.Version))
		{
			(_seen, _mark) = (d.Version, NotesTable.Mark(d.GetText(0, Math.Min(d.TextLength, 8000))));
		}
		bool goes = _name == "Registry" && line.PreviousLine is { Length: > 0 } before && d.GetCharAt(before.EndOffset - 1) == '\\';
		_pieces.Clear();
		Read(_name, d.GetText(line.Offset, Math.Min(line.Length, Most)), _pieces, goes, line.LineNumber == 1, _mark);
		foreach (Piece p in _pieces)
		{
			if (p.Length > 0 && (p.Part != Part.Plain || p.Strong))
			{
				ChangeLinePart(line.Offset + p.At, line.Offset + p.At + p.Length, e => Dress(e, p));
			}
		}
	}

	private void Dress(VisualLineElement e, Piece p)
	{
		if (p.Part != Part.Plain)
		{
			e.TextRunProperties.SetForegroundBrush(_inks[p.Part]);
		}
		if (p.Strong)
		{
			Typeface t = e.TextRunProperties.Typeface;
			e.TextRunProperties.SetTypeface(new Typeface(t.FontFamily, t.Style, FontWeights.SemiBold, t.Stretch));
		}
	}

	// goes: the line before goes on here. first: this is the first line of the text. mark: what parts the values of a table.
	internal static void Read(string name, string s, List<Piece> into, bool goes = false, bool first = false, char mark = ',')
	{
		switch (name)
		{
		case "Registry": Registry(s, into, goes); break;
		case "Batch": Batch(s, into); break;
		case "INI" or "TOML": Ini(s, into, name == "TOML"); break;
		case "YAML": Yaml(s, into); break;
		case "Log": Log(s, into); break;
		case "CSV": Table(s, into, first, mark); break;
		}
	}

	private static int Blank(string s, int i = 0)
	{
		while (i < s.Length && s[i] is ' ' or '\t')
		{
			i++;
		}
		return i;
	}

	// Behind the quotation mark that closes the one at i, or the end of the line.
	private static int Shut(string s, int i, char escape = '\0')
	{
		char q = s[i++];
		while (i < s.Length && s[i] != q)
		{
			i += s[i] == escape && escape != '\0' ? 2 : 1;
		}
		return Math.Min(s.Length, i + 1);
	}

	private static void Registry(string s, List<Piece> into, bool goes)
	{
		int i = Blank(s);
		if (i == s.Length)
		{
			return;
		}
		if (goes)
		{
			into.Add(new Piece(i, s.Length - i, Part.Number));
			return;
		}
		if (s[i] == ';')
		{
			into.Add(new Piece(i, s.Length - i, Part.Comment));
			return;
		}
		if (s[i] == '[')
		{
			int e = s.LastIndexOf(']');
			e = e < 0 ? s.Length : e + 1;
			into.Add(new Piece(i, e - i, i + 1 < s.Length && s[i + 1] == '-' ? Part.Removed : Part.Keyword, true));
			Rest(e);
			return;
		}
		if (s[i] is not ('"' or '@'))
		{
			if (NotesKind.IsRegHead(s.AsSpan().Trim()))
			{
				into.Add(new Piece(i, s.Length - i, Part.Comment));
			}
			return;
		}
		int n = s[i] == '@' ? i + 1 : Shut(s, i, '\\');
		into.Add(new Piece(i, n - i, Part.Name));
		i = Blank(s, n);
		if (i >= s.Length || s[i] != '=')
		{
			return;
		}
		i = Blank(s, i + 1);
		if (i >= s.Length)
		{
			return;
		}
		if (s[i] == '"')
		{
			n = Shut(s, i, '\\');
			into.Add(new Piece(i, n - i, Part.String));
			Rest(n);
		}
		else if (s[i] == '-')
		{
			into.Add(new Piece(i, 1, Part.Removed, true));
			Rest(i + 1);
		}
		else if (s.IndexOf(':', i) is var c && c > 0)
		{
			into.Add(new Piece(i, c + 1 - i, Part.Keyword));
			int e = s.IndexOf(';', c);
			e = e < 0 ? s.Length : e;
			into.Add(new Piece(c + 1, e - c - 1, Part.Number));
			Rest(e);
		}

		void Rest(int from)
		{
			int k = Blank(s, from);
			if (k < s.Length && s[k] == ';')
			{
				into.Add(new Piece(k, s.Length - k, Part.Comment));
			}
		}
	}

	private static readonly HashSet<string> Commands = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"assoc", "attrib", "bcdedit", "bcdboot", "break", "call", "cd", "certutil", "chcp", "chdir", "chkdsk", "choice", "cls", "cmd", "color", "copy", "cscript", "curl", "date", "del", "dir", "dism", "diskpart", "do", "echo", "else", "endlocal", "erase", "exit", "expand", "fc", "find", "findstr", "for", "format", "fsutil", "ftype", "goto",
		"gpupdate", "icacls", "if", "in", "ipconfig", "md", "mkdir", "mklink", "more", "move", "msiexec", "net", "netsh", "nslookup", "path", "pause", "ping", "pnputil", "popd", "powercfg", "powershell", "prompt", "pushd", "rd", "reg", "regsvr32", "ren", "rename", "rmdir", "robocopy", "route", "rundll32", "sc", "schtasks", "set", "setlocal",
		"setx", "sfc", "shift", "shutdown", "sort", "start", "subst", "systeminfo", "takeown", "tar", "taskkill", "tasklist", "time", "timeout", "title", "tree", "type", "vssadmin", "wevtutil", "where", "whoami", "wmic", "xcopy"
	};

	private static readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> CommandsBy = Commands.GetAlternateLookup<ReadOnlySpan<char>>();

	private static readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> SignsBy = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "not", "exist", "defined", "errorlevel", "equ", "neq", "lss", "leq", "gtr", "geq", "nul" }.GetAlternateLookup<ReadOnlySpan<char>>();

	private static void Batch(string s, List<Piece> into)
	{
		int i = Blank(s);
		if (i == s.Length)
		{
			return;
		}
		int a = i;
		while (a < s.Length && s[a] is '@' or ' ')
		{
			a++;
		}
		ReadOnlySpan<char> line = s.AsSpan(a);
		if (line.StartsWith("::", StringComparison.Ordinal) || line.StartsWith("rem", StringComparison.OrdinalIgnoreCase) && (line.Length == 3 || line[3] is ' ' or '\t' or '.'))
		{
			into.Add(new Piece(a, s.Length - a, Part.Comment));
			return;
		}
		if (line.Length > 0 && line[0] == ':')
		{
			into.Add(new Piece(a, s.Length - a, Part.Name, true));
			return;
		}
		bool begins = true, quoted = false, says = false;
		int from = a;   // of the text in quotation marks that is being read
		for (i = a; i < s.Length;)
		{
			char c = s[i];
			if (c == '"')
			{
				if (quoted)
				{
					into.Add(new Piece(from, i + 1 - from, Part.String));
				}
				(quoted, from, begins) = (!quoted, i, false);
				i++;
				continue;
			}
			if (c is '%' or '!' && Variable(s, i) is int n && n > 0)
			{
				if (quoted)
				{
					into.Add(new Piece(from, i - from, Part.String));
				}
				into.Add(new Piece(i, n, Part.Name));
				i += n;
				from = i;
				begins = false;
				continue;
			}
			if (quoted)
			{
				i++;
				continue;
			}
			if (c is '&' or '|' or '(' or ')')
			{
				(begins, says) = (true, says && c is '(' or ')');
				i++;
				continue;
			}
			if (c == '^')
			{
				i += 2;
				continue;
			}
			if (c == '/' && !says && (i == 0 || s[i - 1] is ' ' or '\t'))
			{
				int e = i + 1;
				while (e < s.Length && (char.IsLetterOrDigit(s[e]) || s[e] is '?' or '-'))
				{
					e++;
				}
				into.Add(new Piece(i, e - i, Part.Number));
				i = e;
				continue;
			}
			if (char.IsAsciiLetter(c) && (i == 0 || !(char.IsLetterOrDigit(s[i - 1]) || s[i - 1] is '_' or '-' or '\\' or '.' or '$')))
			{
				int e = i + 1;
				while (e < s.Length && (char.IsAsciiLetterOrDigit(s[e]) || s[e] == '_'))
				{
					e++;
				}
				ReadOnlySpan<char> w = s.AsSpan(i, e - i);
				bool whole = e == s.Length || s[e] is not ('\\' or ':' or '-') || w.Equals("echo", StringComparison.OrdinalIgnoreCase);
				if (!says && whole && (begins && CommandsBy.Contains(w) || SignsBy.Contains(w) || w.Equals("do", StringComparison.OrdinalIgnoreCase) || w.Equals("in", StringComparison.OrdinalIgnoreCase)))
				{
					into.Add(new Piece(i, e - i, Part.Keyword));
					says = w.Equals("echo", StringComparison.OrdinalIgnoreCase) || w.Equals("title", StringComparison.OrdinalIgnoreCase);
					// (behind these a command begins again)
					begins = w.Equals("do", StringComparison.OrdinalIgnoreCase) || w.Equals("else", StringComparison.OrdinalIgnoreCase) || w.Equals("call", StringComparison.OrdinalIgnoreCase);
					if (w.Equals("if", StringComparison.OrdinalIgnoreCase) || w.Equals("for", StringComparison.OrdinalIgnoreCase))
					{
						begins = true;
					}
					// (add and delete of reg and sc are the verb)
					if (w.Equals("reg", StringComparison.OrdinalIgnoreCase) || w.Equals("sc", StringComparison.OrdinalIgnoreCase) || w.Equals("net", StringComparison.OrdinalIgnoreCase))
					{
						int v = Blank(s, e), z = v;
						while (z < s.Length && char.IsAsciiLetter(s[z]))
						{
							z++;
						}
						if (z > v)
						{
							into.Add(new Piece(v, z - v, Part.Keyword));
							e = z;
						}
					}
				}
				else
				{
					begins &= SignsBy.Contains(w);
				}
				i = e;
				continue;
			}
			begins &= c is ' ' or '\t' or '@' or '=' or ',';
			i++;
		}
		if (quoted)
		{
			into.Add(new Piece(from, s.Length - from, Part.String));
		}

		// %name%, %1, %~dp0, %%a, !name!
		static int Variable(string s, int i)
		{
			if (s[i] == '!')
			{
				int b = s.IndexOf('!', i + 1);
				return b > i + 1 && s.AsSpan(i + 1, b - i - 1).IndexOfAny(" \t\"") < 0 ? b + 1 - i : 0;
			}
			int p = i + 1;
			if (p < s.Length && s[p] == '%')
			{
				p++;
				int t = p;
				while (t < s.Length && (s[t] == '~' || t > p && s[p] == '~' && char.IsAsciiLetter(s[t])))
				{
					t++;
				}
				return t > p ? t - i : p < s.Length && char.IsAsciiLetter(s[p]) ? 3 : 2;
			}
			if (p < s.Length && s[p] is '~')
			{
				int t = p + 1;
				while (t < s.Length && char.IsAsciiLetter(s[t]))
				{
					t++;
				}
				return t < s.Length && char.IsAsciiDigit(s[t]) ? t + 1 - i : 0;
			}
			if (p < s.Length && (char.IsAsciiDigit(s[p]) || s[p] == '*'))
			{
				return 2;
			}
			int e = s.IndexOf('%', p);
			return e > p && s.AsSpan(p, e - p).IndexOfAny("\"\t") < 0 && e - p < 80 ? e + 1 - i : 0;
		}
	}

	private static Part Kind(ReadOnlySpan<char> v)
	{
		if (v.Length == 0)
		{
			return Part.Plain;
		}
		if (v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("false", StringComparison.OrdinalIgnoreCase) || v.Equals("null", StringComparison.OrdinalIgnoreCase) || v.Equals("yes", StringComparison.OrdinalIgnoreCase) || v.Equals("no", StringComparison.OrdinalIgnoreCase) || v.Equals("on", StringComparison.OrdinalIgnoreCase) || v.Equals("off", StringComparison.OrdinalIgnoreCase))
		{
			return Part.Number;
		}
		int i = v[0] is '-' or '+' ? 1 : 0;
		return i < v.Length && char.IsAsciiDigit(v[i]) && v.Slice(i).IndexOfAnyExcept("0123456789.,:-_xabcdefABCDEFTZ+") < 0 ? Part.Number : Part.Plain;
	}

	private static void Ini(string s, List<Piece> into, bool toml)
	{
		int i = Blank(s);
		if (i == s.Length)
		{
			return;
		}
		if (s[i] is ';' or '#')
		{
			into.Add(new Piece(i, s.Length - i, Part.Comment));
			return;
		}
		int eq = s.IndexOf('=');
		if (s[i] == '[' && (eq < 0 || s.IndexOf(']') is var c && c > 0 && c < eq))
		{
			int e = s.LastIndexOf(']') + 1;
			e = e <= 0 ? s.Length : e;
			into.Add(new Piece(i, e - i, Part.Keyword, true));
			return;
		}
		if (eq > i)
		{
			into.Add(new Piece(i, s.AsSpan(i, eq - i).TrimEnd().Length, Part.Name));
			i = Blank(s, eq + 1);
		}
		Values(s, i, into, toml ? '#' : '\0', lists: toml, toml ? '\\' : '\0');
	}

	// What stands behind a name: texts, numbers, and a remark at the end where that kind of file has them.
	private static void Values(string s, int i, List<Piece> into, char remark, bool lists, char escape)
	{
		int from = i;
		for (; i < s.Length; i++)
		{
			char c = s[i];
			if (c is '"' or '\'' && (i == from || lists && s[i - 1] is ' ' or '[' or ',' or '{' or '=' or ':'))
			{
				if (s.IndexOf(c, i + 1) < 0)
				{
					return;
				}
				int e = Shut(s, i, c == '"' ? escape : '\0');
				into.Add(new Piece(i, e - i, Part.String));
				(i, from) = (e - 1, e);
			}
			else if (c == remark && remark != '\0' && (i == 0 || s[i - 1] is ' ' or '\t'))
			{
				Word(i);
				into.Add(new Piece(i, s.Length - i, Part.Comment));
				return;
			}
			else if (lists && c is ',' or '[' or ']' or '{' or '}')
			{
				Word(i);
				from = i + 1;
			}
		}
		Word(s.Length);

		void Word(int to)
		{
			int a = from;
			while (a < to && s[a] is ' ' or '\t')
			{
				a++;
			}
			ReadOnlySpan<char> v = to > a ? s.AsSpan(a, to - a).TrimEnd() : default;
			if (Kind(v) is var k && k != Part.Plain)
			{
				into.Add(new Piece(a, v.Length, k));
			}
		}
	}

	private static void Yaml(string s, List<Piece> into)
	{
		int i = Blank(s);
		while (i + 1 < s.Length && s[i] == '-' && s[i + 1] == ' ')
		{
			i = Blank(s, i + 1);
		}
		if (i == s.Length)
		{
			return;
		}
		if (s[i] == '#' || s.StartsWith("---", StringComparison.Ordinal))
		{
			into.Add(new Piece(i, s.Length - i, Part.Comment));
			return;
		}
		int n = s[i] is '"' or '\'' ? Shut(s, i) : i;
		while (n < s.Length && !(s[n] == ':' && (n + 1 == s.Length || s[n + 1] == ' ')) && s[n] is not ('#' or '"' or '{' or '['))
		{
			n++;
		}
		if (n < s.Length && s[n] == ':')
		{
			into.Add(new Piece(i, n - i, Part.Name));
			i = Blank(s, n + 1);
		}
		Values(s, i, into, '#', lists: i < s.Length && s[i] is '[' or '{' or '"' or '\'', '\\');
	}

	private static void Log(string s, List<Piece> into)
	{
		int level = NotesKind.Level(s, out int at, out int length), stamp = NotesKind.Stamp(s.AsSpan(Blank(s)), out _);
		if (stamp > 0)
		{
			stamp += Blank(s);
			into.Add(new Piece(0, stamp, Part.Comment));
		}
		if (level > 0)
		{
			Part p = level == 2 ? Part.Removed : Part.Number;
			into.Add(new Piece(stamp, s.Length - stamp, p));
			into.Add(new Piece(at, length, p, true));
		}
		else if (level == 0)
		{
			into.Add(new Piece(at, length, Part.Keyword));
		}
	}

	private static readonly Part[] Columns = { Part.Plain, Part.Keyword, Part.String };

	private static void Table(string s, List<Piece> into, bool first, char mark)
	{
		int column = 0, from = 0;
		bool quoted = false;
		for (int i = 0; i <= s.Length && column < 200; i++)
		{
			if (i == s.Length || s[i] == mark && !quoted)
			{
				into.Add(new Piece(from, i - from, Columns[column % 3], first));
				if (i < s.Length)
				{
					into.Add(new Piece(i, 1, Part.Comment));
				}
				(column, from) = (column + 1, i + 1);
			}
			else
			{
				quoted ^= s[i] == '"';
			}
		}
	}
}
