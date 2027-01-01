#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;

namespace Win81Layer;

// A mistake and its place in the text.
internal readonly record struct NotesFault(int At, string Why);

// A registry file as somebody wrote it: put in order with its remarks, looked over, said as commands and read back from them, and
// turned round into the file that undoes it. Nothing here ever writes to the registry.
internal static class NotesReg
{
	internal const string Head = "Windows Registry Editor Version 5.00";

	private enum What : byte { Blank, Remark, Head, Key, Value, Odd }

	private sealed class Piece
	{
		internal What Kind;

		internal int At;

		internal string Made = "";    // how it should stand there, with \n between its lines

		internal string Tail = "";    // a remark behind it in the same line

		internal string Path = "";    // of a key, spelled out

		internal string Name = "";    // of a value, as it is written (with its quotation marks)

		internal bool Away;           // a key or a value that is to go

		internal bool Old;            // the file is one of REGEDIT4
	}

	// ----- reading

	private static List<Piece> Read(string s, List<NotesFault> faults)
	{
		List<Piece> all = new List<Piece>();
		string? flat = null;
		bool old = false, began = false;
		int i = s.Length > 0 && s[0] == '\uFEFF' ? 1 : 0;
		while (i < s.Length)
		{
			int end = End(s, i), a = i;
			while (a < end && char.IsWhiteSpace(s[a]))
			{
				a++;
			}
			ReadOnlySpan<char> line = s.AsSpan(a, end - a).TrimEnd();
			Piece p = new Piece { At = a, Old = old };
			int next = end;
			if (line.Length == 0)
			{
				p.Kind = What.Blank;
			}
			else if (line[0] == ';')
			{
				(p.Kind, p.Made) = (What.Remark, line.ToString());
			}
			else if (!began && NotesKind.IsRegHead(line))
			{
				old = line[0] is 'R' or 'r';
				(p.Kind, p.Made, began) = (What.Head, old ? "REGEDIT4" : Head, true);
			}
			else if (line[0] == '[')
			{
				began = true;
				Key(p, line, faults);
			}
			else
			{
				began = true;
				int known = faults.Count;
				if (!Value(p, s, a, ref next, faults))
				{
					List<NotesFault> curly = new List<NotesFault>();
					Piece q = new Piece { At = a, Old = old };
					int to = end;
					if (line.IndexOfAny('\u201C', '\u201D', '\u201E') >= 0 && Value(q, flat ??= s.Replace('\u201C', '"').Replace('\u201D', '"').Replace('\u201E', '"'), a, ref to, curly))
					{
						faults.RemoveRange(known, faults.Count - known);
						faults.Add(new NotesFault(a + line.IndexOfAny('\u201C', '\u201D', '\u201E'), "curly quotation marks, the registry wants plain ones"));
						faults.AddRange(curly);
						(p, next) = (q, to);
					}
					else if (Bare(line) is string path)
					{
						faults.RemoveRange(known, faults.Count - known);
						faults.Add(new NotesFault(a, "a key stands in [ ]"));
						(p.Kind, p.Path, p.Made) = (What.Key, path, "[" + path + "]");
					}
					else
					{
						(p.Kind, p.Made) = (What.Odd, line.ToString());
					}
				}
			}
			all.Add(p);
			i = Behind(s, next);
		}
		return all;
	}

	private static int End(string s, int from) => s.AsSpan(from).IndexOfAny('\r', '\n') is var n && n < 0 ? s.Length : from + n;

	private static int Behind(string s, int end) => end >= s.Length ? s.Length : end + (s[end] == '\r' && end + 1 < s.Length && s[end + 1] == '\n' ? 2 : 1);

	private static string? Bare(ReadOnlySpan<char> line) => line.Contains('\\') && line.IndexOfAny('=', '"') < 0 && NotesKind.IsRegKey("[" + line.ToString() + "]") && RegKeys.Parse(line.ToString()) is ({ Length: > 0 } path, _) ? path : null;

	private static void Key(Piece p, ReadOnlySpan<char> line, List<NotesFault> faults)
	{
		int close = line.LastIndexOf(']');
		// (a ] may belong to the name of a key, and a ; too: what comes behind the last ] has to be a remark)
		while (close > 0 && line.Slice(close + 1).TrimStart() is { Length: > 0 } rest && rest[0] != ';')
		{
			close = line.Slice(0, close).LastIndexOf(']');
		}
		if (line.IndexOf("] ;") is > 0 and var c && c < close)
		{
			close = c;
		}
		if (close < 0)
		{
			faults.Add(new NotesFault(p.At, "this key has no closing ]"));
			(p.Kind, p.Made) = (What.Odd, line.ToString());
			return;
		}
		ReadOnlySpan<char> name = line.Slice(1, close - 1).Trim();
		p.Away = name.Length > 0 && name[0] == '-';
		name = (p.Away ? name.Slice(1) : name).Trim();
		if (RegKeys.Parse(name.ToString()) is not ({ Length: > 0 } path, _))
		{
			faults.Add(new NotesFault(p.At, "this key does not begin with HKEY_LOCAL_MACHINE or another root"));
			(p.Kind, p.Made) = (What.Odd, line.ToString());
			return;
		}
		if (!name.StartsWith("HKEY_", StringComparison.OrdinalIgnoreCase))
		{
			faults.Add(new NotesFault(p.At, "Windows wants the whole name here: " + path.Split('\\')[0]));
		}
		(p.Kind, p.Path, p.Made, p.Tail) = (What.Key, path, (p.Away ? "[-" : "[") + path + "]", line.Slice(close + 1).Trim().ToString());
	}

	// Where the quotation mark that closes the one at p stands. A text can go on over several lines; one that only forgot its mark
	// does not swallow the next value. -1: nowhere.
	private static int Close(string s, int p, List<NotesFault> faults)
	{
		int stop = -1, single = -1;
		for (int i = p + 1; i < s.Length; i++)
		{
			char c = s[i];
			if (c == '\\')
			{
				if (i + 1 < s.Length && s[i + 1] is not ('\\' or '"') && single < 0)
				{
					single = i;
				}
				else
				{
					i++;
				}
				continue;
			}
			if (c == '"')
			{
				// "C:\Folder\" : the last stroke was meant as one
				if (single >= 0)
				{
					faults.Add(new NotesFault(single, "a single \\ in a text, it has to be \\\\"));
				}
				return i;
			}
			if (c is '\r' or '\n')
			{
				if (stop < 0)
				{
					stop = i;
				}
				int a = i = Behind(s, i);
				while (a < s.Length && s[a] is ' ' or '\t')
				{
					a++;
				}
				ReadOnlySpan<char> line = s.AsSpan(a, End(s, a) - a).TrimEnd();
				if (i - p > 200_000 || line.Length > 0 && (NotesKind.IsRegKey(line) || line[0] is '"' or '@' && (line.Contains("\"=", StringComparison.Ordinal) || line.StartsWith("@=", StringComparison.Ordinal))))
				{
					return -1;
				}
				i--;
			}
		}
		return -1;
	}

	private static bool Value(Piece p, string s, int a, ref int next, List<NotesFault> faults)
	{
		int i = a, end = End(s, a);
		if (s[i] == '@')
		{
			(p.Name, i) = ("@", i + 1);
		}
		else if (s[i] == '"')
		{
			int close = Close(s, i, faults);
			if (close < 0 || close > end)
			{
				faults.Add(new NotesFault(a, "the name has no closing quotation mark"));
				return false;
			}
			(p.Name, i) = (s.Substring(i, close + 1 - i), close + 1);
		}
		else
		{
			faults.Add(new NotesFault(a, s.AsSpan(a, end - a).Contains('=') ? "the name of a value stands in quotation marks" : "this is no key, no value and no remark (;)"));
			return false;
		}
		Skip(ref i);
		if (i >= end || s[i] != '=')
		{
			faults.Add(new NotesFault(Math.Min(i, end), "a = is missing behind the name"));
			return false;
		}
		i++;
		Skip(ref i);
		int from = i;
		if (i >= end)
		{
			faults.Add(new NotesFault(i, "there is nothing behind the ="));
			return false;
		}
		string made;
		if (s[i] == '"')
		{
			int close = Close(s, i, faults);
			if (close < 0)
			{
				faults.Add(new NotesFault(i, "this text has no closing quotation mark"));
				return false;
			}
			made = s.Substring(i, close + 1 - i).Replace("\r\n", "\n").Replace('\r', '\n');
			if (made.Contains('\\') && !made.Contains("\\\\", StringComparison.Ordinal) && !made.Contains("\\\"", StringComparison.Ordinal))
			{
				made = made.Replace("\\", "\\\\");   // (a path as it stands in Explorer: nobody means one half of it)
			}
			i = close + 1;
			end = End(s, i);
		}
		else if (s[i] == '-' && (i + 1 == end || s[i + 1] is ' ' or '\t' or ';'))
		{
			(made, i, p.Away) = ("-", i + 1, true);
		}
		else if (string.Compare(s, i, "dword:", 0, 6, StringComparison.OrdinalIgnoreCase) == 0)
		{
			i += 6;
			Skip(ref i);
			int at = i;
			if (i + 1 < end && s[i] == '0' && s[i + 1] is 'x' or 'X')
			{
				faults.Add(new NotesFault(i, "dword is hexadecimal already, without 0x"));
				i = at += 2;
			}
			while (i < end && char.IsAsciiHexDigit(s[i]))
			{
				i++;
			}
			if (!uint.TryParse(s.AsSpan(at, i - at), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint n) || i < end && char.IsLetterOrDigit(s[i]))
			{
				faults.Add(new NotesFault(at, i - at > 8 ? "a dword has 8 digits at most" : "a dword is made of the digits 0 to 9 and a to f"));
				return false;
			}
			made = "dword:" + n.ToString("x8");
		}
		else if (string.Compare(s, i, "hex", 0, 3, StringComparison.OrdinalIgnoreCase) == 0)
		{
			int colon = s.IndexOf(':', i);
			ReadOnlySpan<char> sort = colon < 0 || colon > end ? default : s.AsSpan(i + 3, colon - i - 3).Trim();
			uint type = RegVal.Binary;
			if (colon < 0 || colon > end || sort.Length > 0 && !(sort[0] == '(' && sort[^1] == ')' && uint.TryParse(sort.Slice(1, sort.Length - 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out type)))
			{
				faults.Add(new NotesFault(i, "bytes are written hex: or hex(2):"));
				return false;
			}
			i = colon + 1;
			List<byte>? bytes = Bytes(s, ref i, faults);
			if (bytes == null)
			{
				return false;
			}
			made = Hex(p.Name + "=" + (sort.Length == 0 ? "hex:" : "hex(" + type.ToString("x") + "):"), bytes);
			end = End(s, i);
			p.Made = made;
			made = "";
		}
		else
		{
			faults.Add(new NotesFault(i, "a text stands in quotation marks, a number behind dword:"));
			return false;
		}
		p.Made = made.Length > 0 ? p.Name + "=" + made : p.Made;
		Skip(ref i);
		if (i < end && s[i] != ';')
		{
			faults.Add(new NotesFault(i, s[from] == '"' ? "something follows the text, a \" inside of it is written \\\"" : "something follows the value"));
			return false;
		}
		p.Tail = i < end ? s.Substring(i, end - i).TrimEnd() : "";
		p.Kind = What.Value;
		next = end;
		return true;

		void Skip(ref int i)
		{
			while (i < s.Length && s[i] is ' ' or '\t' or '\u00A0')
			{
				i++;
			}
		}
	}

	// 01,02,\ and on the next line: i ends where the line is over.
	private static List<byte>? Bytes(string s, ref int i, List<NotesFault> faults)
	{
		List<byte> all = new List<byte>();
		bool comma = true;
		while (i < s.Length)
		{
			char c = s[i];
			if (c is ' ' or '\t')
			{
				i++;
			}
			else if (c == ',')
			{
				(comma, i) = (true, i + 1);
			}
			else if (c == '\\')
			{
				int n = i + 1;
				while (n < s.Length && s[n] is ' ' or '\t')
				{
					n++;
				}
				if (n < s.Length && s[n] is not ('\r' or '\n'))
				{
					faults.Add(new NotesFault(i, "a \\ only stands at the end of a line, where the bytes go on below"));
					return null;
				}
				i = Behind(s, n);
			}
			else if (c is '\r' or '\n' or ';')
			{
				return all;
			}
			else
			{
				int n = i;
				while (n < s.Length && char.IsAsciiHexDigit(s[n]))
				{
					n++;
				}
				if (!comma || n - i is < 1 or > 2 || n < s.Length && char.IsLetterOrDigit(s[n]))
				{
					faults.Add(new NotesFault(i, n - i > 2 ? "one byte has two digits, with a comma behind it" : !comma ? "a comma is missing between two bytes" : $"{c} does not belong into a byte"));
					return null;
				}
				all.Add(byte.Parse(s.AsSpan(i, n - i), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));
				(comma, i) = (false, n);
			}
		}
		return all;
	}

	// The lines regedit itself would write.
	private static string Hex(string front, List<byte> data)
	{
		StringBuilder b = new StringBuilder(front);
		int column = b.Length;
		for (int i = 0; i < data.Count; i++)
		{
			b.Append("0123456789abcdef"[data[i] >> 4]).Append("0123456789abcdef"[data[i] & 15]);
			if (i < data.Count - 1)
			{
				b.Append(',');
				column += 3;
				if (column > 76)
				{
					b.Append("\\\n  ");
					column = 2;
				}
			}
		}
		return b.ToString();
	}

	// What the line of a value means, as Windows would take it.
	private static RegVal? Meant(Piece p) => p.Kind != What.Value || p.Away ? null : RegFile.Parse((p.Old ? "REGEDIT4" : Head) + "\n[HKEY_CURRENT_USER\\x]\n" + p.Made + "\n").Wishes is { Count: 2 } w ? w[1].Value : null;

	private static string NameOf(Piece p) => p.Name == "@" ? "" : RegFile.Parse(Head + "\n[HKEY_CURRENT_USER\\x]\n" + p.Name + "=-\n").Wishes is { Count: 2 } w ? w[1].Name ?? "" : "";

	// ----- acts

	internal static bool HasHead(string s)
	{
		foreach (ReadOnlySpan<char> line in s.AsSpan().TrimStart('\uFEFF').EnumerateLines())
		{
			ReadOnlySpan<char> l = line.Trim();
			if (l.Length > 0 && l[0] != ';')
			{
				return NotesKind.IsRegHead(l);
			}
		}
		return false;
	}

	internal static NotesMade WithHead(string s) => HasHead(s) ? new NotesMade(s, "It has its first line already.") : new NotesMade(Head + "\n\n" + s.TrimStart('\uFEFF', '\r', '\n'));

	// part: a piece out of the middle of a file, which gets no first line.
	internal static NotesMade Tidy(string s, bool part = false)
	{
		List<NotesFault> faults = new List<NotesFault>();
		List<Piece> all = Read(s, faults);
		StringBuilder b = new StringBuilder(s.Length + 64);
		if (!part && !all.Exists(p => p.Kind == What.Head))
		{
			b.Append(Head).Append("\n\n");
		}
		int odd = 0;
		for (int i = 0; i < all.Count; i++)
		{
			Piece p = all[i];
			if (p.Kind == What.Blank)
			{
				continue;
			}
			odd += p.Kind == What.Odd ? 1 : 0;
			bool free = i > 0 && all[i - 1].Kind == What.Blank;
			int k = i;
			while (k < all.Count && all[k].Kind == What.Remark)
			{
				k++;
			}
			// remarks right above a key belong to it, and the free line goes above them
			bool key = p.Kind == What.Key && !(i > 0 && all[i - 1].Kind == What.Remark) || p.Kind == What.Remark && k < all.Count && all[k].Kind == What.Key && (i == 0 || all[i - 1].Kind != What.Remark);
			bool first = b.Length == 0 || b.Length > 1 && b[^1] == '\n' && b[^2] == '\n';
			if (!first && (key || p.Kind == What.Remark && free || i > 0 && Last(i) is What.Head || p.Kind == What.Head))
			{
				b.Append('\n');
			}
			b.Append(p.Made).Append(p.Tail.Length > 0 ? " " + p.Tail : "").Append('\n');
		}
		string made = part && !(s.EndsWith('\n') || s.EndsWith('\r')) ? b.ToString().TrimEnd('\n') : b.ToString();
		return new NotesMade(made, odd == 0 ? null : RegText.Many(odd, "line was", "lines were") + " not understood and left as " + (odd == 1 ? "it is." : "they are."), odd == 0 ? -1 : all.Find(p => p.Kind == What.Odd)!.At);

		What Last(int i)
		{
			while (--i > 0 && all[i].Kind == What.Blank)
			{
			}
			return all[i].Kind;
		}
	}

	internal static List<NotesFault> Check(string s, out string good)
	{
		List<NotesFault> faults = new List<NotesFault>();
		List<Piece> all = Read(s, faults);
		int keys = 0, values = 0;
		string? key = null;
		Dictionary<string, int> seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		bool away = false;
		if (!all.Exists(p => p.Kind == What.Head))
		{
			faults.Insert(0, new NotesFault(0, all.Count == 0 ? "there is nothing in it" : "the first line has to be " + Head));
		}
		foreach (Piece p in all)
		{
			if (p.Kind == What.Key)
			{
				(keys, key, away) = (keys + 1, p.Path, p.Away);
			}
			else if (p.Kind == What.Value)
			{
				values++;
				if (key == null)
				{
					faults.Add(new NotesFault(p.At, "this value stands before the first key"));
				}
				else if (away)
				{
					faults.Add(new NotesFault(p.At, "the key above is deleted, so this value goes nowhere"));
				}
				else if (!seen.TryAdd(key + "\n" + p.Name, p.At))
				{
					faults.Add(new NotesFault(p.At, (p.Name == "@" ? "the default value" : p.Name) + " stands twice in this key, the last one counts"));
				}
			}
		}
		good = "No mistakes, " + RegText.Many(keys, "key", "keys") + " and " + RegText.Many(values, "value", "values") + ".";
		return faults.OrderBy(f => f.At).ToList();
	}

	// ----- as commands

	// One argument for a line in a batch file: for the program in quotation marks, for cmd with what has a meaning to it out of its way.
	private static string Arg(string s)
	{
		StringBuilder b = new StringBuilder("\"");
		int strokes = 0;
		bool inside = true;   // as cmd counts quotation marks, which knows nothing of \"
		foreach (char c in s)
		{
			if (c == '\\')
			{
				strokes++;
				b.Append(c);
				continue;
			}
			if (c == '"')
			{
				b.Append('\\', strokes + 1).Append('"');
				(strokes, inside) = (0, !inside);
				continue;
			}
			strokes = 0;
			b.Append(c == '%' ? "%%" : !inside && "&|<>^()".Contains(c) ? "^" + c : c.ToString());
		}
		return b.Append('\\', strokes).Append('"').ToString();
	}

	private static string? RegExe(string path, RegVal v)
	{
		string? line = RegText.RegExe("HKEY_CURRENT_USER\\x", v);   // (it knows what such a line cannot hold)
		if (line == null || v.Data.Length == 0)
		{
			return null;
		}
		string data = RegText.IsText(v.Type) ? Arg(v.Type == RegVal.Multi ? string.Join("\\0", RegText.Lines(v.Data)) : RegText.Str(v.Data)) : line.Substring(line.LastIndexOf(" /d ", StringComparison.Ordinal) + 4, line.Length - line.LastIndexOf(" /d ", StringComparison.Ordinal) - 7);
		return "reg add " + Arg(RegKeys.Short(path)) + " " + (v.Name.Length == 0 ? "/ve" : "/v " + Arg(v.Name)) + " /t " + RegText.TypeName(v.Type) + " /d " + data + " /f";
	}

	internal static NotesMade ToBatch(string s) => Said(s, batch: true);

	internal static NotesMade ToPowerShell(string s) => Said(s, batch: false);

	private static NotesMade Said(string s, bool batch)
	{
		List<NotesFault> faults = new List<NotesFault>();
		List<Piece> all = Read(s, faults);
		string remark = batch ? "REM " : "# ";
		StringBuilder b = new StringBuilder(s.Length);
		if (batch)
		{
			b.Append("@echo off\n");
			if (s.AsSpan().TrimStart('\uFEFF').IndexOfAnyExceptInRange('\0', '\u007F') >= 0)
			{
				b.Append("chcp 65001 >nul\n");
			}
			b.Append('\n');
		}
		string? key = null, said = null;
		int lost = 0, done = 0, at = -1;
		bool gap = false;
		for (int i = 0; i < all.Count; i++)
		{
			Piece p = all[i];
			if (p.Kind is What.Blank or What.Head)
			{
				gap |= p.Kind == What.Blank && b.Length > 0;
				continue;
			}
			if (gap && b.Length > 1 && b[^2] != '\n')
			{
				b.Append('\n');
			}
			gap = false;
			if (p.Kind == What.Remark)
			{
				Remark(p.Made.TrimStart(';').Trim());
				continue;
			}
			if (p.Tail.Length > 0)
			{
				Remark(p.Tail.TrimStart(';').Trim());
			}
			if (p.Kind == What.Odd || p.Kind == What.Value && key == null)
			{
				Lost(p, p.Kind == What.Odd ? "not understood: " : "no key above: ");
				continue;
			}
			if (p.Kind == What.Key)
			{
				key = p.Away ? null : p.Path;
				if (p.Away)
				{
					done++;
					b.Append(batch ? "reg delete " + Arg(RegKeys.Short(p.Path)) + " /f\n" : "Remove-Item -LiteralPath " + Ps("Registry::" + p.Path) + " -Recurse -Force -ErrorAction SilentlyContinue\n");
				}
				else if (!batch || !Follows(i))
				{
					// (a value makes its key by itself with reg.exe)
					done++;
					said = p.Path;
					b.Append(batch ? "reg add " + Arg(RegKeys.Short(p.Path)) + " /f\n" : RegText.PowerShell(p.Path, null).Replace("\r\n", "\n") + "\n");
				}
				continue;
			}
			if (p.Away)
			{
				done++;
				string name = NameOf(p);
				b.Append(batch ? "reg delete " + Arg(RegKeys.Short(key!)) + " " + (name.Length == 0 ? "/ve" : "/v " + Arg(name)) + " /f\n"
					: "Remove-ItemProperty -LiteralPath $key -Name " + (name.Length == 0 ? "'(default)'" : name.AsSpan().IndexOfAny("*?[]`") >= 0 ? "([WildcardPattern]::Escape(" + Ps(name) + "))" : Ps(name)) + " -Force -ErrorAction SilentlyContinue\n");
				continue;
			}
			RegVal? v = Meant(p);
			string? line = v == null ? null : batch ? RegExe(key!, v) : RegText.PowerShell(key!, v) is var full ? full.Substring(full.LastIndexOf('\n') + 1) : null;
			if (line == null)
			{
				Lost(p, "reg.exe cannot say this: ");
				continue;
			}
			done++;
			b.Append(line).Append('\n');
		}
		return new NotesMade(b.ToString(), lost == 0 ? RegText.Many(done, "command", "commands") + "." : RegText.Many(lost, "line", "lines") + " could not be said as a command, see the remarks.", at);

		void Remark(string text) => b.Append((remark + (batch ? text.Replace("%", "%%") : text)).TrimEnd()).Append('\n');

		void Lost(Piece p, string why)
		{
			lost++;
			at = at < 0 ? b.Length : at;
			string one = p.Made.Split('\n')[0];
			Remark(why + (one.Length > 200 ? one.Substring(0, 200) + "..." : one));
		}

		bool Follows(int i)
		{
			while (++i < all.Count && all[i].Kind != What.Key)
			{
				if (all[i].Kind == What.Value && !all[i].Away && Meant(all[i]) is { } v && RegExe("HKEY_CURRENT_USER", v) != null)
				{
					return true;
				}
			}
			return false;
		}
	}

	private static string Ps(string s) => "'" + s.Replace("'", "''").Replace("\u2018", "\u2018\u2018").Replace("\u2019", "\u2019\u2019") + "'";

	// ----- from commands

	private sealed class Written
	{
		private readonly StringBuilder _b = new StringBuilder(Head + "\n");

		private string? _key;

		internal int Done, Lost, At = -1;

		internal void Key(string path, bool away)
		{
			if (!away && path.Equals(_key, StringComparison.OrdinalIgnoreCase))
			{
				return;
			}
			_b.Append('\n').Append(_held).Append(away ? "[-" : "[").Append(path).Append("]\n");
			_held = "";
			_key = away ? null : path;
		}

		internal void Value(string line)
		{
			_b.Append(_held).Append(line).Append('\n');
			_held = "";
		}

		private string _held = "";   // remarks that wait for what they are about

		internal void Remark(string text) => _held += ("; " + text).TrimEnd() + "\n";

		internal void Odd(string line)
		{
			Lost++;
			Remark("not understood: " + line);
		}

		internal NotesMade Made()
		{
			_b.Append(_held.Length > 0 ? "\n" + _held : "");
			string all = _b.ToString();
			return Done == 0 ? new NotesMade(null, "There is no command in it that changes the registry.")
				: new NotesMade(all, Lost == 0 ? RegText.Many(Done, "command", "commands") + " as a registry file." : RegText.Many(Lost, "line", "lines") + " could not be said in a registry file, see the remarks.", Lost == 0 ? -1 : all.IndexOf("; not understood: ", StringComparison.Ordinal));
		}
	}

	private static string Quoted(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

	private static string Line(RegVal v) => RegFile.Line(v).TrimEnd('\r', '\n').Replace("\r\n", "\n");

	internal static NotesMade FromBatch(string s)
	{
		Written w = new Written();
		StringBuilder whole = new StringBuilder();
		foreach (ReadOnlySpan<char> part in s.AsSpan().TrimStart('\uFEFF').EnumerateLines())
		{
			ReadOnlySpan<char> line = part.TrimEnd();
			if (line.EndsWith("^") && !line.EndsWith("^^"))
			{
				whole.Append(line.Slice(0, line.Length - 1));
				continue;
			}
			string all = whole.Append(line).ToString().Trim().TrimStart('@').TrimStart();
			whole.Clear();
			if (all.Length == 0)
			{
				continue;
			}
			if (all.StartsWith("::", StringComparison.Ordinal) || all.StartsWith("rem ", StringComparison.OrdinalIgnoreCase) || all.Equals("rem", StringComparison.OrdinalIgnoreCase))
			{
				w.Remark(all.Substring(all[0] == ':' ? 2 : 3).Trim().Replace("%%", "%"));
				continue;
			}
			foreach (string one in Commands(all))
			{
				string word = one.Split(' ', '\t', '(')[0];
				if (!NotesKind.IsRegLine(one))
				{
					if (!(word.Equals("echo", StringComparison.OrdinalIgnoreCase) || word.StartsWith("echo.", StringComparison.OrdinalIgnoreCase) || word.ToLowerInvariant() is "chcp" or "setlocal" or "endlocal" or "pause" or "exit" or "cls" or "title" or "color" or "timeout"))
					{
						w.Odd(one);
					}
					continue;
				}
				if (!Reg(one, w))
				{
					w.Odd(one);
				}
			}
		}
		return w.Made();
	}

	// The commands of one line, parted at & and &&, without what is sent elsewhere by > and 2>.
	private static IEnumerable<string> Commands(string s)
	{
		StringBuilder b = new StringBuilder();
		bool quoted = false, away = false;
		for (int i = 0; i < s.Length; i++)
		{
			char c = s[i];
			if (c == '"')
			{
				quoted = !quoted;
			}
			else if (!quoted && c == '^' && i + 1 < s.Length)
			{
				b.Append(away ? "" : "^" + s[i + 1]);
				i++;
				continue;
			}
			else if (!quoted && c == '>')
			{
				if (b.Length > 1 && b[^1] is '1' or '2' && b[^2] == ' ')
				{
					b.Length--;
				}
				away = true;
				i += i + 1 < s.Length && s[i + 1] == '>' ? 1 : 0;
				i += i + 1 < s.Length && s[i + 1] == '&' ? 1 : 0;
				continue;
			}
			else if (!quoted && c is '&' or '|')
			{
				if (b.ToString().Trim() is { Length: > 0 } one)
				{
					yield return one;
				}
				b.Clear();
				away = false;
				i += i + 1 < s.Length && s[i + 1] == c ? 1 : 0;
				continue;
			}
			if (away)
			{
				away = c != ' ' || i > 0 && s[i - 1] == '>';
				if (away)
				{
					continue;
				}
			}
			b.Append(c);
		}
		if (b.ToString().Trim() is { Length: > 0 } last)
		{
			yield return last;
		}
	}

	// As cmd and then the program itself take a line apart.
	private static List<(string Text, bool Quoted)> Args(string s)
	{
		StringBuilder b = new StringBuilder();
		bool quoted = false;
		for (int i = 0; i < s.Length; i++)
		{
			char c = s[i];
			quoted ^= c == '"';
			if (c == '^' && !quoted && i + 1 < s.Length)
			{
				b.Append(s[++i]);
				continue;
			}
			if (c == '%' && i + 1 < s.Length && s[i + 1] == '%')
			{
				i++;
			}
			b.Append(c);
		}
		List<(string, bool)> all = new List<(string, bool)>();
		StringBuilder one = new StringBuilder();
		bool inside = false, any = false, marked = false;
		for (int i = 0; i < b.Length; i++)
		{
			char c = b[i];
			if (c == '\\')
			{
				int n = i;
				while (n < b.Length && b[n] == '\\')
				{
					n++;
				}
				int strokes = n - i;
				bool mark = n < b.Length && b[n] == '"';
				one.Append('\\', mark ? strokes / 2 : strokes);
				any = true;
				i = n - 1;
				if (mark && strokes % 2 == 1)
				{
					one.Append('"');
					i = n;
				}
			}
			else if (c == '"')
			{
				(inside, any, marked) = (!inside, true, true);
			}
			else if (!inside && c is ' ' or '\t')
			{
				if (any)
				{
					all.Add((one.ToString(), marked));
				}
				one.Clear();
				(any, marked) = (false, false);
			}
			else
			{
				one.Append(c);
				any = true;
			}
		}
		if (any)
		{
			all.Add((one.ToString(), marked));
		}
		return all;
	}

	private static bool Reg(string line, Written w)
	{
		List<(string Text, bool Quoted)> a = Args(line);
		bool add = a[1].Text.Equals("add", StringComparison.OrdinalIgnoreCase);
		string key = a.Count > 2 ? a[2].Text : "";
		if (key.Contains('%') || RegKeys.Parse(key) is not ({ Length: > 0 } path, _))
		{
			return false;
		}
		string? name = null, data = null, type = null, apart = "\\0";
		bool all = false;
		for (int i = 3; i < a.Count; i++)
		{
			string next = i + 1 < a.Count ? a[i + 1].Text : "";
			switch (a[i].Text.ToLowerInvariant())
			{
			case "/v" when i + 1 < a.Count:
				(name, i) = (next, i + 1);
				break;
			case "/ve":
				name = "";
				break;
			case "/va":
				all = true;
				break;
			case "/t" when i + 1 < a.Count:
				(type, i) = (next.ToUpperInvariant(), i + 1);
				break;
			case "/d" when i + 1 < a.Count:
				(data, i) = (next, i + 1);
				break;
			case "/s" when i + 1 < a.Count && add:
				(apart, i) = (next, i + 1);
				break;
			case "/f" or "/reg:64":
				break;
			default:
				return false;
			}
		}
		if (all)
		{
			return false;   // (all the values of a key and not their names: such a file cannot say that)
		}
		if (!add)
		{
			w.Key(path, away: name == null);
			if (name != null)
			{
				w.Value((name.Length == 0 ? "@" : Quoted(name)) + "=-");
			}
			w.Done++;
			return true;
		}
		if (name == null && data == null && type == null)
		{
			w.Key(path, away: false);
			w.Done++;
			return true;
		}
		name ??= "";
		if (data != null && type is null or "REG_SZ" && line.Replace("%%", "").Count(c => c == '%') > 1)
		{
			return false;   // (cmd puts the content of a variable here, and nobody knows it now)
		}
		RegVal? v = (type ?? "REG_SZ") switch
		{
			"REG_SZ" => RegVal.Of(name, data ?? ""),
			"REG_EXPAND_SZ" => RegVal.Of(name, data ?? "", RegVal.Expand),
			"REG_MULTI_SZ" => RegVal.Of(name, (data ?? "").Length == 0 ? Array.Empty<string>() : data!.Split(apart).Where(x => x.Length > 0)),
			"REG_DWORD" or "REG_DWORD_LITTLE_ENDIAN" when RegText.Typed(data ?? "0", false) is ulong n && n <= uint.MaxValue => RegVal.Of(name, (uint)n),
			"REG_DWORD_BIG_ENDIAN" when RegText.Typed(data ?? "0", false) is ulong n && n <= uint.MaxValue => new RegVal(name, RegVal.DwordBig, BitConverter.GetBytes((uint)n).Reverse().ToArray()),
			"REG_QWORD" or "REG_QWORD_LITTLE_ENDIAN" when RegText.Typed(data ?? "0", false, wide: true) is ulong n => RegVal.Of(name, n),
			"REG_BINARY" when RegText.Bytes(data ?? "") is { } bytes => new RegVal(name, RegVal.Binary, bytes),
			"REG_NONE" when RegText.Bytes(data ?? "") is { } bytes => new RegVal(name, RegVal.None, bytes),
			_ => null
		};
		if (v == null)
		{
			return false;
		}
		w.Key(path, away: false);
		w.Value(Line(v));
		w.Done++;
		return true;
	}

	// The lines for PowerShell that are usual for this: New-Item, New-ItemProperty, Set-ItemProperty, Remove-.., SetValue of .NET, with
	// the path in the line or in a variable above.
	internal static NotesMade FromPowerShell(string s)
	{
		Written w = new Written();
		Dictionary<string, string> known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		StringBuilder whole = new StringBuilder();
		foreach (ReadOnlySpan<char> part in s.AsSpan().TrimStart('\uFEFF').EnumerateLines())
		{
			ReadOnlySpan<char> line = part.TrimEnd();
			if (line.EndsWith("`"))
			{
				whole.Append(line.Slice(0, line.Length - 1)).Append(' ');
				continue;
			}
			string all = whole.Append(line).ToString().Trim();
			whole.Clear();
			if (all.Length == 0)
			{
				continue;
			}
			if (all[0] == '#')
			{
				w.Remark(all.TrimStart('#').Trim());
				continue;
			}
			if (all[0] == '$' && all.IndexOf('=') is > 1 and var e && all.AsSpan(1, e - 1).TrimEnd() is var name && name.IndexOfAnyExcept(Letters) < 0)
			{
				int p = e + 1;
				if (Value(all, ref p, known) is { Count: 1 } one && all.AsSpan(p).Trim(" ;").Length == 0)
				{
					known[name.ToString()] = one[0];
					continue;
				}
			}
			int found = 0;
			bool good = true;
			for (int i = 0; i < all.Length; i++)
			{
				if (all[i] is '\'' or '"')
				{
					i = PsEnd(all, i);
					continue;
				}
				bool start = i == 0 || !(char.IsLetterOrDigit(all[i - 1]) || all[i - 1] is '-' or '$' or '_');
				if (!start)
				{
					continue;
				}
				string rest = all.Substring(i, Math.Min(48, all.Length - i)).ToLowerInvariant();
				if (rest.StartsWith("[microsoft.win32.registry]::setvalue(", StringComparison.Ordinal))
				{
					found++;
					int p = i + 37;
					good &= SetValue(all, ref p, known, w);
					i = p;
				}
				else if (rest.StartsWith("reg add ", StringComparison.Ordinal) || rest.StartsWith("reg delete ", StringComparison.Ordinal) || rest.StartsWith("reg.exe ", StringComparison.Ordinal) && NotesKind.IsRegLine(all.AsSpan(i)))
				{
					found++;
					good &= !all.Contains('$') && Reg(all.Substring(i).Split('|')[0], w);
					i = all.Length;
				}
				else
				{
					foreach (string verb in new[] { "new-itemproperty", "set-itemproperty", "remove-itemproperty", "new-item", "remove-item" })
					{
						if (rest.StartsWith(verb, StringComparison.Ordinal) && (rest.Length == verb.Length || rest[verb.Length] == ' '))
						{
							found++;
							int p = i + verb.Length;
							good &= Item(verb, all, ref p, known, w);
							i = p;
							break;
						}
					}
				}
			}
			if (found == 0 && all is not ("{" or "}" or ")" or "try {" or "} catch {") || !good)
			{
				w.Odd(all);
			}
		}
		return w.Made();
	}

	private static readonly System.Buffers.SearchValues<char> Letters = System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_");

	private static int PsEnd(string s, int i)
	{
		char q = s[i++];
		while (i < s.Length)
		{
			if (s[i] == '`' && q == '"')
			{
				i++;
			}
			else if (s[i] == q)
			{
				if (i + 1 < s.Length && s[i + 1] == q)
				{
					i++;
				}
				else
				{
					return i;
				}
			}
			i++;
		}
		return s.Length;
	}

	// One argument: a text, a number, a variable, or a list of them in @( ) with [types] before it. Null: something that has to be worked out.
	private static List<string>? Value(string s, ref int p, Dictionary<string, string> known)
	{
		List<string> all = new List<string>();
		int deep = 0;
		while (p < s.Length)
		{
			char c = s[p];
			if (c is ' ' or '\t')
			{
				if (deep == 0 && all.Count > 0)
				{
					int n = p;
					while (n < s.Length && s[n] is ' ' or '\t')
					{
						n++;
					}
					if (n >= s.Length || s[n] != ',')
					{
						return all;
					}
					p = n;
					continue;
				}
				p++;
			}
			else if (c == '[')
			{
				int e = s.IndexOf(']', p);
				e += e > 0 && e + 1 < s.Length && s[e + 1] == ']' ? 1 : 0;
				if (e < 0)
				{
					return null;
				}
				p = e + 1;
			}
			else if (c == '(' || c == '@' && p + 1 < s.Length && s[p + 1] == '(')
			{
				(deep, p) = (deep + 1, p + (c == '@' ? 2 : 1));
			}
			else if (c == ')' && deep > 0)
			{
				p++;
				if (--deep == 0)
				{
					return p >= s.Length || s[p] is ' ' or '\t' or ';' or '|' or '}' ? all : null;   // (not when something is asked of it: (..).Year)
				}
			}
			else if (c == ',')
			{
				if (deep == 0 && all.Count == 0)
				{
					return null;
				}
				p++;
				while (p < s.Length && s[p] is ' ' or '\t')
				{
					p++;
				}
				if (deep == 0 && p < s.Length && Single(s, ref p, known) is string more)
				{
					all.Add(more);
				}
			}
			else if (c is ';' or '|' or '}' or ')')
			{
				return deep == 0 && all.Count > 0 ? all : null;
			}
			else
			{
				if (deep == 0 && all.Count > 0 || deep > 0 && char.IsLetter(c))
				{
					return null;   // (a word in brackets is a command)
				}
				if (Single(s, ref p, known) is not string one)
				{
					return null;
				}
				all.Add(one);
			}
		}
		return deep == 0 ? all : null;
	}

	private static string? Single(string s, ref int p, Dictionary<string, string> known)
	{
		char c = s[p];
		if (c is '\'' or '"')
		{
			int e = PsEnd(s, p);
			if (e >= s.Length)
			{
				return null;
			}
			string inside = s.Substring(p + 1, e - p - 1);
			p = e + 1;
			return c == '\'' ? inside.Replace("''", "'").Replace("\u2018\u2018", "\u2018").Replace("\u2019\u2019", "\u2019") : Filled(inside);
		}
		int from = p;
		while (p < s.Length && s[p] is not (' ' or '\t' or ',' or ')' or ';' or '|' or '}' or '\'' or '"' or '('))
		{
			p++;
		}
		string word = s.Substring(from, p - from);
		return word.Length == 0 || p < s.Length && s[p] is '(' or '\'' or '"' ? null : word[0] == '-' && word.Length > 1 && char.IsLetter(word[1]) ? null : Filled(word);

		string? Filled(string t)
		{
			StringBuilder b = new StringBuilder();
			for (int i = 0; i < t.Length; i++)
			{
				if (t[i] == '`' && i + 1 < t.Length)
				{
					b.Append(t[++i] switch { 'n' => '\n', 'r' => '\r', 't' => '\t', '0' => '\0', var x => x });
				}
				else if (t[i] == '"' && i + 1 < t.Length && t[i + 1] == '"')
				{
					b.Append(t[i++]);
				}
				else if (t[i] == '$' && i + 1 < t.Length)
				{
					bool braces = t[i + 1] == '{';
					int a = i + (braces ? 2 : 1), e = a;
					while (e < t.Length && (char.IsAsciiLetterOrDigit(t[e]) || t[e] == '_'))
					{
						e++;
					}
					if (e == a || !known.TryGetValue(t.Substring(a, e - a), out string? v) || e < t.Length && t[e] is ':' or '.')
					{
						return null;
					}
					b.Append(v);
					i = e - (braces ? 0 : 1);
				}
				else
				{
					b.Append(t[i]);
				}
			}
			return b.ToString();
		}
	}

	private static bool Item(string verb, string s, ref int p, Dictionary<string, string> known, Written w)
	{
		string? path = null, name = null, type = null;
		List<string>? data = null;
		List<string> loose = new List<string>();
		bool good = true;
		while (p < s.Length)
		{
			char c = s[p];
			if (c is ' ' or '\t')
			{
				p++;
			}
			else if (c is ';' or '|' or '}' or ')')
			{
				break;
			}
			else if (c == '-' && p + 1 < s.Length && char.IsLetter(s[p + 1]))
			{
				int e = p + 1;
				while (e < s.Length && char.IsLetter(s[e]))
				{
					e++;
				}
				string which = s.Substring(p + 1, e - p - 1).ToLowerInvariant();
				p = e + (e < s.Length && s[e] == ':' ? 1 : 0);
				if (which is "force" or "recurse" or "confirm" or "verbose" or "passthru" or "whatif")
				{
					p = e < s.Length && s[e] == ':' ? s.IndexOf(' ', e) is var n && n < 0 ? s.Length : n : p;
					continue;
				}
				List<string>? v = Value(s, ref p, known);
				switch (which)
				{
				case "path" or "literalpath" or "lp" or "pspath":
					path = v is { Count: 1 } ? v[0] : null;
					good &= path != null;
					break;
				case "name" or "n":
					name = v is { Count: 1 } ? v[0] : null;
					good &= name != null;
					break;
				case "propertytype" or "type" or "itemtype":
					type = v is { Count: 1 } ? v[0] : null;
					break;
				case "value" or "v":
					data = v;
					good &= v != null;
					break;
				case "erroraction" or "ea":
					break;
				default:
					good = false;
					break;
				}
				if (!good)
				{
					Leave(ref p);
					break;
				}
			}
			else if (Value(s, ref p, known) is { Count: 1 } one)
			{
				loose.Add(one[0]);
			}
			else
			{
				good = false;
				Leave(ref p);
				break;
			}
		}
		foreach (string one in loose)
		{
			(path, name) = path == null ? (one, name) : (path, name ?? one);
		}
		if (!good || path == null || RegKeys.Parse(path) is not ({ Length: > 0 } key, _))
		{
			return false;
		}
		bool item = verb is "new-item" or "remove-item";
		if (item)
		{
			key = name != null ? key + "\\" + name : key;
			w.Key(key, away: verb[0] == 'r');
			w.Done++;
			if (data is { Count: 1 })
			{
				w.Value("@=" + Quoted(data[0]));
			}
			return true;
		}
		if (name == null)
		{
			return false;
		}
		name = name.Equals("(default)", StringComparison.OrdinalIgnoreCase) ? "" : name;
		if (verb[0] == 'r')
		{
			w.Key(key, away: false);
			w.Value((name.Length == 0 ? "@" : Quoted(name)) + "=-");
			w.Done++;
			return true;
		}
		return Put(key, name, type, data, w);

		void Leave(ref int p)
		{
			while (p < s.Length && s[p] is not (';' or '|' or '}'))
			{
				p = s[p] is '\'' or '"' ? PsEnd(s, p) + 1 : p + 1;
			}
		}
	}

	private static bool Put(string key, string name, string? type, List<string>? data, Written w)
	{
		if (data == null)
		{
			return false;
		}
		string one = data.Count > 0 ? data[0] : "";
		type = (type ?? (data.Count > 1 ? "multistring" : one.Length > 0 && RegText.Typed(one, false) != null && !one.StartsWith('+') ? "dword" : "string")).ToLowerInvariant();
		ulong?[] numbers = type is "binary" or "none" ? data.Select(d => RegText.Typed(d, false)).ToArray() : Array.Empty<ulong?>();
		RegVal? v = type switch
		{
			"string" when data.Count < 2 => RegVal.Of(name, one),
			"expandstring" when data.Count < 2 => RegVal.Of(name, one, RegVal.Expand),
			"multistring" => RegVal.Of(name, data),
			"dword" when data.Count == 1 && RegText.Typed(one, false) is ulong n && n <= uint.MaxValue => RegVal.Of(name, (uint)n),
			"qword" when data.Count == 1 && RegText.Typed(one, false, wide: true) is ulong n => RegVal.Of(name, n),
			"binary" or "none" when numbers.All(n => n <= 255UL) => new RegVal(name, type == "binary" ? RegVal.Binary : RegVal.None, numbers.Select(n => (byte)n!.Value).ToArray()),
			_ => null
		};
		if (v == null)
		{
			return false;
		}
		w.Key(key, away: false);
		w.Value(Line(v));
		w.Done++;
		return true;
	}

	// [Microsoft.Win32.Registry]::SetValue(path, name, data, kind)
	private static bool SetValue(string s, ref int p, Dictionary<string, string> known, Written w)
	{
		List<List<string>> all = new List<List<string>>();
		int from = p;
		int deep = 1;
		for (int i = p; i < s.Length && deep > 0; i++)
		{
			if (s[i] is '\'' or '"')
			{
				i = PsEnd(s, i);
				continue;
			}
			deep += s[i] is '(' or '[' ? 1 : s[i] is ')' or ']' ? -1 : 0;
			if (deep == 0 || deep == 1 && s[i] == ',')
			{
				int q = 0;
				string one = s.Substring(from, i - from).Trim();
				if (Value(one, ref q, known) is not { } v)
				{
					p = i;
					return false;
				}
				all.Add(v);
				from = i + 1;
			}
			p = i;
		}
		return all.Count is 3 or 4 && all[0].Count == 1 && all[1].Count <= 1 && RegKeys.Parse(all[0][0]) is ({ Length: > 0 } key, _) && Put(key, all[1].Count == 1 ? all[1][0] : "", all.Count == 4 && all[3].Count == 1 ? all[3][0] : null, all[2], w);
	}

	// ----- the way back

	// The file that undoes this one: what the registry of this PC has now for every key and value that is named here, and what is not
	// there now as a deletion. It only reads.
	internal static NotesMade Undo(string s, string when, CancellationToken stop = default)
	{
		List<NotesFault> faults = new List<NotesFault>();
		List<Piece> all = Read(s, faults);
		List<string> gone = new List<string>(), order = new List<string>(), unread = new List<string>();
		Dictionary<string, List<string>> names = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
		string? key = null;
		int odd = 0;
		foreach (Piece p in all)
		{
			odd += p.Kind == What.Odd ? 1 : 0;
			if (p.Kind == What.Key)
			{
				key = p.Away ? null : p.Path;
				if (p.Away)
				{
					gone.Add(p.Path);
				}
				else if (names.TryAdd(p.Path, new List<string>()))
				{
					order.Add(p.Path);
				}
			}
			else if (p.Kind == What.Value && key != null && NameOf(p) is var name && !names[key].Contains(name, StringComparer.OrdinalIgnoreCase))
			{
				names[key].Add(name);
			}
		}
		if (gone.Count + order.Count == 0)
		{
			return new NotesMade(null, "There is no key in it.");
		}
		// (of two keys that go, the one above brings the one below with it)
		gone = gone.Where(g => !gone.Exists(o => o.Length < g.Length && RegKeys.Below(g, o))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
		StringBuilder away = new StringBuilder(), back = new StringBuilder();
		HashSet<string> taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		int same = 0, missing = 0;
		bool large = false;
		foreach (string g in gone)
		{
			RegBranch? b = RegKeys.Branch(g, unread, out int error, stop);
			if (stop.IsCancellationRequested)
			{
				return new NotesMade(null, "Stopped: " + RegKeys.Short(g) + " is too large to be read.");
			}
			if (b == null)
			{
				if (error is not (RegKeys.Gone or 3))
				{
					unread.Add(g);
				}
				continue;
			}
			(int keys, int values, long bytes) = b.Size();
			if (values > 200_000 || bytes > 40_000_000L)
			{
				large = true;
				away.Append("; ").Append(g).Append(" is too large to be put back from here.\n");
				continue;
			}
			same += values;
			if (order.Exists(o => RegKeys.Below(o, g)))
			{
				away.Append("[-").Append(g).Append("]\n\n");   // (what the file makes anew below it has to go first)
			}
			back.Append(RegFile.Text(g, b).Replace("\r\n", "\n").AsSpan(Head.Length).TrimStart('\n'));
			if (RegKeys.HoldsLink(b))
			{
				unread.Add(g + " (a link to another key)");
			}
		}
		foreach (string k in order)
		{
			if (stop.IsCancellationRequested)
			{
				return new NotesMade(null, "Stopped: this takes too long.");
			}
			if (gone.Exists(g => RegKeys.Below(k, g) && RegKeys.Exists(g)))
			{
				continue;
			}
			if (!RegKeys.Exists(k))
			{
				string top = k;
				while (RegKeys.ParentOf(top) is { Length: > 0 } above && above.Contains('\\') && !RegKeys.Exists(above))
				{
					top = above;
				}
				if (taken.Add(top))
				{
					away.Append("[-").Append(top).Append("]\n\n");
				}
				missing++;
				continue;
			}
			back.Append('[').Append(k).Append("]\n");
			foreach (string name in names[k])
			{
				RegVal? v = RegKeys.Value(k, name, out int error);
				if (v != null)
				{
					same++;
					back.Append(Line(v)).Append('\n');
				}
				else if (error is RegKeys.Gone or 3)
				{
					missing++;
					back.Append(name.Length == 0 ? "@" : Quoted(name)).Append("=-\n");
				}
				else
				{
					unread.Add(k + " " + RegText.NameOf(name));
				}
			}
			back.Append('\n');
		}
		StringBuilder made = new StringBuilder(Head).Append("\n\n; Undo file, made ").Append(when).Append(": what this PC had then.\n");
		foreach (string u in unread.Distinct(StringComparer.OrdinalIgnoreCase).Take(50))
		{
			made.Append("; Windows did not let this be read: ").Append(u).Append('\n');
		}
		if (odd > 0)
		{
			made.Append("; ").Append(RegText.Many(odd, "line of the other file was", "lines of the other file were")).Append(" not understood and not looked at.\n");
		}
		made.Append('\n').Append(away).Append(back);
		string word = RegText.Many(same, "value as it is now", "values as they are now") + (missing > 0 ? ", " + missing.ToString("N0") + " to be removed" : "") + (unread.Count > 0 || large || odd > 0 ? ". Not everything could be read, see the remarks." : ".");
		return new NotesMade(made.ToString().TrimEnd('\n') + "\n", word);
	}

	// ----- a word about one value

	// What the number or the bytes of this value say, in a line or a few. Null: nothing that is not seen anyway.
	internal static string? Meaning(string line)
	{
		Piece? p = Read(line, new List<NotesFault>()).Find(x => x.Kind == What.Value);
		if (p == null || Meant(p) is not { } v)
		{
			return null;
		}
		string raw = p.Made.Substring(p.Name.Length + 1);
		if (RegText.Number(v) is ulong n)
		{
			string hex = "0x" + n.ToString("x");
			bool below = v.Type == RegVal.Qword ? n > long.MaxValue : n > int.MaxValue;
			return n.ToString("N0", CultureInfo.CurrentCulture) + (below ? " or " + (v.Type == RegVal.Qword ? ((long)n).ToString("N0", CultureInfo.CurrentCulture) : ((int)(uint)n).ToString("N0", CultureInfo.CurrentCulture)) : "") + (n > 9UL ? "  (" + hex + ")" : "") + (v.Type == RegVal.Dword ? "" : "  " + RegText.TypeName(v.Type));
		}
		if (!raw.StartsWith("hex", StringComparison.Ordinal))
		{
			return null;
		}
		if (RegText.IsText(v.Type))
		{
			string text = v.Type == RegVal.Multi ? string.Join("\n", RegText.Lines(v.Data)) : RegText.Str(v.Data);
			return (text.Length > 600 ? text.Substring(0, 600) + "\u2026" : text.Length == 0 ? "(empty)" : text) + "\n" + RegText.TypeName(v.Type);
		}
		return RegText.Size(v.Data.Length) + "  " + RegText.TypeName(v.Type);
	}
}
