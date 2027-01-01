#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Win81Layer;

// A mistake and its place in the text.
internal readonly record struct NotesFault(int At, string Why);

// A registry file as somebody wrote it: put in order with its remarks, looked over, said as commands and read back from them, and
// turned round into the file that undoes it. Nothing here ever writes to the registry.
internal static partial class NotesReg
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

		internal bool Left;           // what its text means is not what it looks like: its data stays as it is written, and that is told

		internal bool Mended;         // Windows would pass over this line for signs from a web page, and it can only mean one thing

		internal bool Short;          // a key that began with HKCU or the like: Windows passes over such a line too

		internal bool Bytes;          // a text with a CR inside, which is only kept right as bytes

		internal int From, To;        // its lines, without the end of the last one
	}

	// ----- reading

	private static List<Piece> Read(string s, List<NotesFault> faults)
	{
		List<Piece> all = new List<Piece>();
		if (!s.Contains('\n'))
		{
			s = s.Replace('\r', '\n');   // (the places stay the same)
		}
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
			Piece p = new Piece { At = a, Old = old, From = i };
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
					Piece q = new Piece { At = a, Old = old, From = i, Mended = true };
					int to = end;
					// (with half of its quotation marks plain ones Windows would read on in the lines below)
					if (line.IndexOfAny('\u201C', '\u201D', '\u201E') >= 0 && line.Count('"') % 2 == 0 && Value(q, flat ??= s.Replace('\u201C', '"').Replace('\u201D', '"').Replace('\u201E', '"'), a, ref to, curly))
					{
						faults.RemoveRange(known, faults.Count - known);
						faults.Add(new NotesFault(a + line.IndexOfAny('\u201C', '\u201D', '\u201E'), "curly quotation marks, the registry wants plain ones"));
						faults.AddRange(curly);
						(p, next) = (q, to);
					}
					else if (Bare(line))
					{
						faults.RemoveRange(known, faults.Count - known);
						faults.Add(new NotesFault(a, "a key stands in [ ], and without them the values below go to the key above"));
						(p.Kind, p.Path, p.Made) = (What.Odd, "?", line.ToString());
					}
					else
					{
						(p.Kind, p.Made) = (What.Odd, line.ToString());
					}
				}
			}
			p.To = next;
			all.Add(p);
			i = Behind(s, next);
		}
		return all;
	}

	private static int End(string s, int from) => s.AsSpan(from).IndexOfAny('\r', '\n') is var n && n < 0 ? s.Length : from + n;

	private static int Behind(string s, int end) => end >= s.Length ? s.Length : end + (s[end] == '\r' && end + 1 < s.Length && s[end + 1] == '\n' ? 2 : 1);

	private static bool Bare(ReadOnlySpan<char> line) => line.Contains('\\') && line.IndexOfAny('=', '"') < 0 && NotesKind.IsRegKey("[" + line.ToString() + "]") && PathOf(line.ToString()) != null;

	// A key as RegFile reads it between [ and ]. (A name may end in a quotation mark or a space, which RegKeys takes away where there are no brackets.)
	private static string? PathOf(string key) => key.Length > 0 && key[0] != '-' && RegKeys.Parse("[" + key + "]") is ({ Length: > 0 } path, _) ? path : null;

	// What is selected, widened to whole values: one can go on over several lines.
	internal static (int From, int To) Whole(string s, int from, int to)
	{
		foreach (Piece p in Read(s, new List<NotesFault>()))
		{
			(from, to) = (p.From < from && p.To > from ? p.From : from, p.From < to && p.To > to ? p.To : to);
		}
		return (from, to);
	}

	// (Path of a line that is not understood: it was to be a key, and nobody knows which one)
	private static void Key(Piece p, ReadOnlySpan<char> line, List<NotesFault> faults)
	{
		(p.Kind, p.Path, p.Made) = (What.Odd, "?", line.ToString());
		// (Windows takes the last ] of the line for the end of the name, whatever stands before it)
		int close = line.LastIndexOf(']');
		ReadOnlySpan<char> tail = close < 0 ? default : line.Slice(close + 1).Trim();
		if (close < 0 || tail.Length > 0 && tail[0] != ';')
		{
			faults.Add(new NotesFault(p.At, close < 0 ? "this key has no closing ]" : "something follows the key, a remark begins with ;"));
			return;
		}
		if (line.Slice(0, close).IndexOf("] ;") is > 0 and var c)
		{
			faults.Add(new NotesFault(p.At + c, "with a ] in the remark behind it, Windows takes all up to there for the name of the key"));
			return;
		}
		p.Away = line.StartsWith("[-");
		ReadOnlySpan<char> name = line.Slice(p.Away ? 2 : 1, close - (p.Away ? 2 : 1));
		if (PathOf(name.ToString()) is not string path)
		{
			faults.Add(new NotesFault(p.At, "this key does not begin with HKEY_LOCAL_MACHINE or another root"));
			p.Away = false;
			return;
		}
		if (!name.StartsWith("HKEY_", StringComparison.OrdinalIgnoreCase))
		{
			faults.Add(new NotesFault(p.At, "Windows wants the whole name here: " + path.Split('\\')[0]));
			p.Short = true;
		}
		(p.Kind, p.Path, p.Made, p.Tail) = (What.Key, path, (p.Away ? "[-" : "[") + path + "]", tail.ToString());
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
		int i = a, end = End(s, a), had = faults.Count;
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
			p.Left = faults.Count > had;
		}
		else
		{
			faults.Add(new NotesFault(a, s.AsSpan(a, end - a).Contains('=') ? "the name of a value stands in quotation marks" : "this is no key, no value and no remark (;)"));
			return false;
		}
		int behind = i;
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
		if (s.AsSpan(behind, i - behind).IndexOf('\u00A0') is >= 0 and var odd)
		{
			faults.Add(new NotesFault(behind + odd, "this is not a plain space but one from a web page (U+00A0)"));
			(p.Mended, had) = (true, had + 1);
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
			made = s.Substring(i, close + 1 - i);
			p.Left |= faults.Count > had;   // (a single stroke: "C:\new" has a line end in it for Windows, and nobody but the writer knows what it was to be)
			if (made.Replace("\r\n", "\n").Contains('\r'))
			{
				if (p.Old)
				{
					faults.Add(new NotesFault(i, "this text has a line end of an old kind in it (CR)"));
					return false;
				}
				p.Made = Hex(p.Name + "=hex(1):", RegFile.Parse(Head + "\n[HKEY_CURRENT_USER\\x]\n@=" + made + "\n").Wishes[1].Value!.Data);
				(made, p.Bytes) = ("", true);
			}
			made = made.Replace("\r\n", "\n");
			i = close + 1;
			end = End(s, i);
		}
		else if (s[i] == '-' && (i + 1 == end || s[i + 1] is ' ' or '\t' or ';'))
		{
			(made, i, p.Away) = ("-", i + 1, true);
		}
		else if (string.Compare(s, i, "dword:", 0, 6, StringComparison.OrdinalIgnoreCase) == 0)
		{
			int at = i += 6;
			while (i < end && char.IsAsciiHexDigit(s[i]))
			{
				i++;
			}
			if (!uint.TryParse(s.AsSpan(at, i - at), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint n) || i < end && char.IsLetterOrDigit(s[i]))
			{
				faults.Add(new NotesFault(at, at < end && s[at] is ' ' or '\t' ? "no space stands behind dword:" : i == at + 1 && i < end && s[at] == '0' && s[i] is 'x' or 'X' ? "dword is hexadecimal already, without 0x" : i - at > 8 ? "a dword has 8 digits at most" : "a dword is made of the digits 0 to 9 and a to f"));
				return false;
			}
			made = "dword:" + n.ToString("x8");
		}
		else if (string.Compare(s, i, "hex", 0, 3, StringComparison.OrdinalIgnoreCase) == 0)
		{
			int colon = s.IndexOf(':', i);
			ReadOnlySpan<char> sort = colon < 0 || colon > end ? default : s.AsSpan(i + 3, colon - i - 3);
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
				if (n >= s.Length || s[n] is not ('\r' or '\n'))
				{
					faults.Add(new NotesFault(i, n >= s.Length ? "the bytes do not go on behind this \\" : "a \\ only stands at the end of a line, where the bytes go on below"));
					return null;
				}
				int from = i;
				i = Behind(s, n);
				if (s.AsSpan(i).TrimStart(" \t") is not { Length: > 0 } rest || rest[0] is '\r' or '\n')
				{
					faults.Add(new NotesFault(from, "the bytes do not go on behind this \\"));
					return null;
				}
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
	private static string Hex(string front, IReadOnlyList<byte> data)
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

	// Whether a text is all there is to it: one without an end, with more behind its end or with half a letter is only right as bytes.
	private static bool Exact(RegVal v) => v.Type switch
	{
		RegVal.Sz or RegVal.Expand => v.Data.AsSpan().SequenceEqual(RegVal.Of(v.Name, RegText.Str(v.Data), v.Type).Data),
		RegVal.Multi => v.Data.AsSpan().SequenceEqual(RegVal.Of(v.Name, RegText.Lines(v.Data)).Data),
		RegVal.Dword => v.Data.Length == 4, RegVal.Qword => v.Data.Length == 8, RegVal.None or RegVal.Binary => true, _ => false
	};

	// Whether the one text asks Windows for the same as the other, in the same order, but for the lines that were mended.
	private static bool Alike(string was, string made, bool old, int mended)
	{
		string top = (old ? "REGEDIT4" : Head) + "\n[HKEY_CURRENT_USER\\x]\n";
		List<RegFile.Wish> a = RegFile.Parse(top + (was.Contains('\n') ? was : was.Replace('\r', '\n'))).Wishes, b = RegFile.Parse(top + made).Wishes;
		int k = 0;
		foreach (RegFile.Wish w in b)
		{
			if (k < a.Count && a[k] is var x && x.Path == w.Path && x.Away == w.Away && x.Name == w.Name && x.Value?.Type == w.Value?.Type && x.Value?.Data.AsSpan().SequenceEqual(w.Value!.Data) != false)
			{
				k++;
			}
			else if (--mended < 0)
			{
				return false;
			}
		}
		return k == a.Count;
	}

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

	internal static NotesMade WithHead(string s) => HasHead(s) ? new NotesMade(s, "It has its first line already.", Ends: true) : NotesEnds.Before(Head + "\n\n", s.TrimStart('\uFEFF', '\r', '\n'));

	// What a line asks for stays as it is, or the line does. part: a piece out of the middle of a file, which gets no first line.
	internal static NotesMade Tidy(string s, bool part = false)
	{
		List<NotesFault> faults = new List<NotesFault>();
		List<Piece> all = Read(s, faults);
		StringBuilder b = new StringBuilder(s.Length + 64);
		if (!part && !all.Exists(p => p.Kind == What.Head))
		{
			b.Append(Head).Append("\n\n");
		}
		for (int i = 0; i < all.Count; i++)
		{
			Piece p = all[i];
			if (p.Kind == What.Blank)
			{
				continue;
			}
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
		int left = all.Count(p => p.Kind == What.Odd || p.Left), whole = all.Count(p => p.Short), mended = all.Count(p => p.Mended), bytes = all.Count(p => p.Bytes);
		// (held against each other as Windows reads them: in a text that is not closed, for one, even an empty line counts)
		if (!Alike(s, made.Replace('\r', '\n'), all.Exists(p => p.Kind == What.Head && p.Made == "REGEDIT4"), mended))
		{
			NotesFault f = faults.Count == 0 ? new NotesFault(-1, "Nothing was done, because it would change what this file does.") : faults.MinBy(f => f.At);
			return new NotesMade(null, f.Why, f.At);
		}
		string word = string.Join(" ", new[]
		{
			left == 0 ? "" : RegText.Many(left, "line has a mistake in it and was left as it is, F8 shows it.", "lines have mistakes in them and were left as they are, F8 shows them."),
			whole == 0 ? "" : RegText.Many(whole, "key", "keys") + " with the whole name now.",
			mended == 0 ? "" : RegText.Many(mended, "line", "lines") + " with quotation marks or spaces from a web page put right.",
			bytes == 0 ? "" : RegText.Many(bytes, "text", "texts") + " with line ends of an old kind inside written as bytes."
		}.Where(x => x.Length > 0));
		return new NotesMade(made, word.Length == 0 ? null : word, left == 0 ? -1 : all.Find(p => p.Kind == What.Odd || p.Left)!.At);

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
		bool away = false, lost = false;   // lost: below a key that is not understood
		if (!all.Exists(p => p.Kind == What.Head))
		{
			faults.Insert(0, new NotesFault(0, all.Count == 0 ? "there is nothing in it" : "the first line has to be " + Head));
		}
		foreach (Piece p in all)
		{
			if (p.Kind == What.Key)
			{
				(keys, key, away, lost) = (keys + 1, p.Path, p.Away, false);
			}
			else if (p.Kind == What.Odd)
			{
				lost |= p.Path.Length > 0;
			}
			else if (p.Kind == What.Value && lost)
			{
				values++;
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

	// Null: a line for cmd cannot hold it. (reg.exe takes what is given for REG_NONE for a text, and not for its bytes)
	private static string? RegExe(string path, RegVal v)
	{
		string text = v.Name + (RegText.IsText(v.Type) ? RegText.Chars(v.Data) : "");
		return v.Type == RegVal.None || !Exact(v) || text.AsSpan().ContainsAnyInRange('\u0001', '\u0008') || text.AsSpan().ContainsAnyInRange('\u000A', '\u001F') ? null : RegText.RegExe(path, v, batch: true);
	}

	// The same for PowerShell, which takes some more signs for quotation marks than are told to it there.
	private static string? PowerShell(string path, RegVal v)
	{
		string text = path + v.Name + (RegText.IsText(v.Type) ? RegText.Chars(v.Data) : "");
		return !Exact(v) || text.AsSpan().IndexOfAny('\r', '\n') >= 0 && text.AsSpan().IndexOfAny('\u201C', '\u201D', '\u201E') >= 0 ? null
			: RegText.PowerShell(path, v) is string full ? full.Substring(full.LastIndexOf('\n') + 1) : null;
	}

	// A key or a name that PowerShell itself would take for something else, said to .NET. The closing bracket is still to come.
	private static string Net(string path, string act)
	{
		int cut = path.IndexOf('\\');
		return "[Microsoft.Win32.Registry]::" + (cut < 0 ? path : path.Substring(0, cut)) switch { "HKEY_CLASSES_ROOT" => "ClassesRoot", "HKEY_LOCAL_MACHINE" => "LocalMachine", "HKEY_USERS" => "Users", "HKEY_CURRENT_CONFIG" => "CurrentConfig", _ => "CurrentUser" } + "." + act + "(" + Ps(cut < 0 ? "" : path.Substring(cut + 1));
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
		string? key = null;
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
			if (p.Kind == What.Odd || p.Left || p.Kind == What.Value && key == null)
			{
				key = p.Kind == What.Odd && p.Path.Length > 0 ? null : key;
				Lost(p, p.Kind == What.Odd ? "not understood: " : p.Left ? "a single \\ in a text: " : "no key above: ");
				continue;
			}
			if (p.Kind == What.Key)
			{
				key = p.Away ? null : p.Path;
				string? make = p.Away ? batch ? "reg delete " + Arg(RegKeys.Short(p.Path)) + " /f" : p.Path.Contains('/') ? Net(p.Path, "DeleteSubKeyTree") + ", $false)" : "Remove-Item -LiteralPath " + Ps("Registry::" + p.Path) + " -Recurse -Force -ErrorAction SilentlyContinue"
					: batch && Follows(i) ? ""   // (a value makes its key by itself with reg.exe)
					: batch ? RegText.RegExe(p.Path, null, batch: true) : RegText.PowerShell(p.Path, null)?.Replace("\r\n", "\n");
				if (make == null || make.Length > 8000 && batch)
				{
					key = null;
					Lost(p, "too long or too odd for a command: ");
				}
				else if (make.Length > 0)
				{
					done++;
					b.Append(make).Append('\n');
				}
				continue;
			}
			if (p.Away)
			{
				string name = NameOf(p);
				if (name.Replace('\t', ' ').AsSpan().ContainsAnyInRange('\0', '\u001F'))
				{
					Lost(p, "a name that no command can hold: ");
					continue;
				}
				done++;
				b.Append(batch ? "reg delete " + Arg(RegKeys.Short(key!)) + " " + (name.Length == 0 ? "/ve" : "/v " + Arg(name)) + " /f\n"
					: key!.Contains('/') || name.AsSpan().IndexOfAny("*?[]`\\/") >= 0 || name.Equals("(default)", StringComparison.OrdinalIgnoreCase) ? Net(key, "CreateSubKey") + ").DeleteValue(" + Ps(name) + ", $false)\n"
					: "Remove-ItemProperty -LiteralPath $key -Name " + (name.Length == 0 ? "'(default)'" : Ps(name)) + " -Force -ErrorAction SilentlyContinue\n");
				continue;
			}
			RegVal? v = Meant(p);
			string? line = v == null ? null : batch ? RegExe(key!, v) : PowerShell(key!, v);
			if (line == null)
			{
				Lost(p, (batch ? "reg.exe" : "PowerShell") + " cannot say this: ");
				continue;
			}
			done++;
			b.Append(line).Append('\n');
		}
		return new NotesMade(b.ToString(), lost == 0 ? RegText.Many(done, "command", "commands") + "." : RegText.Many(lost, "line", "lines") + " could not be said as a command, see the remarks.", at);

		// (cmd joins the next line to a remark of one word with a ^ at its end, and looks at the signs that part commands: so never as the first word)
		void Remark(string text) => b.Append((remark + (batch && text.AsSpan().IndexOfAny("&|<>^") >= 0 ? "- " : "") + (batch ? text.Replace("%", "%%") : text)).TrimEnd()).Append('\n');

		void Lost(Piece p, string why)
		{
			lost++;
			at = at < 0 ? b.Length : at;
			string one = p.Made.Split('\n')[0];
			Remark(why + (one.Length > 200 ? one.Substring(0, 200) + "..." : one));
		}

		bool Follows(int i)
		{
			Piece p = all[i];
			while (++i < all.Count && all[i].Kind != What.Key && !(all[i].Kind == What.Odd && all[i].Path.Length > 0))
			{
				if (all[i].Kind == What.Value && !all[i].Away && !all[i].Left && Meant(all[i]) is { } v && RegExe(p.Path, v) != null)
				{
					return true;
				}
			}
			return false;
		}
	}

	private static string Ps(string s) => RegText.Ps(s);

	// ----- from commands

	private sealed class Written
	{
		private readonly StringBuilder _b = new StringBuilder(Head + "\n");

		private string? _key;

		internal int Done, Lost, Free;   // Free: values that PowerShell writes in the type they have already, if they are there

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
			Remark("not understood: " + line.Split('\n')[0]);
		}

		internal NotesMade Made()
		{
			_b.Append(_held.Length > 0 ? "\n" + _held : "");
			string all = _b.ToString();
			return Done == 0 ? new NotesMade(null, "There is no command in it that changes the registry.")
				: new NotesMade(all, (Lost == 0 ? RegText.Many(Done, "command", "commands") + " as a registry file." : RegText.Many(Lost, "line", "lines") + " could not be said in a registry file, see the remarks.")
					+ (Free == 0 ? "" : " " + RegText.Many(Free, "value has", "values have") + " no type there and " + (Free == 1 ? "is written as a new one." : "are written as new ones.")), Lost == 0 ? -1 : all.IndexOf("; not understood: ", StringComparison.Ordinal));
		}
	}

	private static string Quoted(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

	// As regedit writes it. A text that holds a CR, or is not all there is to it, is only right as bytes.
	private static string Line(RegVal v) => v.Type == RegVal.Sz && (!Exact(v) || RegText.Str(v.Data).Contains('\r')) ? Hex((v.Name.Length == 0 ? "@" : Quoted(v.Name)) + "=hex(1):", v.Data) : RegFile.Line(v).TrimEnd('\r', '\n').Replace("\r\n", "\n");

	internal static NotesMade FromBatch(string s)
	{
		Written w = new Written();
		StringBuilder whole = new StringBuilder();
		bool late = s.Contains("enabledelayedexpansion", StringComparison.OrdinalIgnoreCase);   // then !name! is a variable too
		List<bool> open = new List<bool>();   // the ( ) around a line, and whether they hang on a condition
		foreach (ReadOnlySpan<char> part in s.AsSpan().TrimStart('\uFEFF').EnumerateLines())
		{
			if ((part.Length - part.TrimEnd('^').Length) % 2 == 1 && GoesOn(whole.ToString() + part.ToString()))
			{
				whole.Append(part.Slice(0, part.Length - 1));
				continue;
			}
			string all = whole.Append(part).ToString().Trim().TrimStart('@').TrimStart();
			whole.Clear();
			if (all.Length == 0)
			{
				continue;
			}
			if (all.StartsWith("::", StringComparison.Ordinal) || all.StartsWith("rem ", StringComparison.OrdinalIgnoreCase) || all.Equals("rem", StringComparison.OrdinalIgnoreCase))
			{
				string text = all.Substring(all[0] == ':' ? 2 : 3).Trim().Replace("%%", "%");
				w.Remark(text.StartsWith("- ", StringComparison.Ordinal) && text.AsSpan().IndexOfAny("&|<>^") >= 0 ? text.Substring(2) : text);
				continue;
			}
			bool hangs = open.Contains(true);
			if (Missing(all) is string key)
			{
				if (hangs || !Reg("reg add " + key + " /f", w, only: true))
				{
					w.Odd(all);
				}
				continue;
			}
			if (all[0] == ')' && open.Count > 0)
			{
				open.RemoveAt(open.Count - 1);
				hangs = open.Contains(true);
			}
			foreach ((string one, bool sure) in all is "(" or ")" ? Array.Empty<(string, bool)>() : Commands(all))
			{
				if (NotesKind.IsRegLine(one) ? hangs || !sure || late && one.Contains('!') || !Reg(one, w) : !Idle(one))
				{
					w.Odd(one);
				}
			}
			if (all[^1] == '(' && !all.EndsWith("^(", StringComparison.Ordinal) && !Idle(all))
			{
				open.Add(all.Length > 1);
			}
		}
		return w.Made();
	}

	// Whether a ^ at the end of this line joins the next one to it: not in quotation marks, and not behind a REM of more than one word.
	private static bool GoesOn(string s)
	{
		ReadOnlySpan<char> t = s.AsSpan().TrimStart(" \t@");
		return s.Count(c => c == '"') % 2 == 0 && !(t.Length > 4 && t.StartsWith("rem", StringComparison.OrdinalIgnoreCase) && t[3] is ' ' or '\t' && t.Slice(4).TrimStart(" \t").IndexOfAny(' ', '\t') >= 0);
	}

	// The form in which a key is made only when it is missing: the key. ("reg add" alone also empties its default value.)
	private static string? Missing(string s)
	{
		const string query = "reg query ", or = " >nul 2>nul || (reg add ";
		int cut = s.IndexOf(or, StringComparison.Ordinal);
		if (cut < query.Length || !s.StartsWith(query, StringComparison.Ordinal))
		{
			return null;
		}
		string key = s.Substring(query.Length, cut - query.Length), rest = s.Substring(cut + or.Length);
		return rest == key + " /f && reg delete " + key + " /ve /f)" || rest == key + " /f && reg delete " + key + " /ve /f) >nul" ? key : null;
	}

	// A command that has nothing to do with the registry and always goes well.
	private static bool Idle(string one)
	{
		string word = one.Split(' ', '\t', '(')[0];
		return word.StartsWith("echo.", StringComparison.OrdinalIgnoreCase) || word.ToLowerInvariant() is "echo" or "chcp" or "setlocal" or "endlocal" or "pause" or "exit" or "cls" or "title" or "color" or "timeout";
	}

	// The commands of one line, parted at & and &&, without what is sent elsewhere by > and 2>. Sure: it runs whatever the ones before it did.
	private static IEnumerable<(string Text, bool Sure)> Commands(string s)
	{
		StringBuilder b = new StringBuilder();
		bool quoted = false, away = false, sure = true;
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
				string one = b.ToString().Trim();
				bool twice = i + 1 < s.Length && s[i + 1] == c;
				if (one.Length > 0)
				{
					yield return (one, sure);
				}
				// (behind || only when the one before failed, behind && only when it did not: that an "add" fails is not what anybody means)
				sure = !twice || c == '&' && sure && (one.Length == 0 || Idle(one) || NotesKind.IsRegLine(one) && Args(one)[1].Text.Equals("add", StringComparison.OrdinalIgnoreCase));
				b.Clear();
				away = false;
				i += twice ? 1 : 0;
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
			yield return (last, sure);
		}
	}

	// As cmd and then the program itself take a line apart. batch: false for a line of PowerShell, which knows no ^ and no %%.
	private static List<(string Text, bool Quoted)> Args(string s, bool batch = true)
	{
		StringBuilder b = new StringBuilder();
		bool quoted = false;
		for (int i = 0; i < s.Length; i++)
		{
			char c = s[i];
			quoted ^= c == '"';
			if (batch && c == '^' && !quoted && i + 1 < s.Length)
			{
				b.Append(s[++i]);
				continue;
			}
			if (batch && c == '%' && i + 1 < s.Length && s[i + 1] == '%')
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

	// A number as a program reads it, without anything around it.
	private static bool IsNumber(string s, int digits = 16) => s.Length > 2 && s[0] == '0' && s[1] is 'x' or 'X' ? s.Length <= digits + 2 && s.AsSpan(2).IndexOfAnyExcept(HexDigits) < 0 : s.Length is > 0 and < 21 && s.AsSpan().IndexOfAnyExceptInRange('0', '9') < 0;

	private static readonly System.Buffers.SearchValues<char> HexDigits = System.Buffers.SearchValues.Create("0123456789abcdefABCDEF");

	// only: the key and nothing else (see Missing).
	private static bool Reg(string line, Written w, bool batch = true, bool only = false)
	{
		// (cmd puts what a variable holds in the place of its name, in a key, a name and the data, and nobody knows it now)
		if (batch && line.Replace("%%", "").Contains('%'))
		{
			return false;
		}
		List<(string Text, bool Quoted)> a = Args(line, batch);
		bool add = a[1].Text.Equals("add", StringComparison.OrdinalIgnoreCase);
		if (a.Count < 3 || PathOf(a[2].Text) is not string path)
		{
			return false;
		}
		string? name = null, data = null, type = null, apart = "\\0";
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
				return false;   // (/va too: all the values of a key and not their names, such a file cannot say that)
			}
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
		bool bare = name == null && data == null && type == null;
		name ??= "";
		RegVal? v = (type ?? "REG_SZ") switch
		{
			"REG_SZ" => RegVal.Of(name, data ?? ""),
			"REG_EXPAND_SZ" => RegVal.Of(name, data ?? "", RegVal.Expand),
			"REG_MULTI_SZ" when data is { Length: > 0 } && apart.Length > 0 && (data.EndsWith(apart, StringComparison.Ordinal) ? data.Substring(0, data.Length - apart.Length) : data).Split(apart) is var lines && Array.TrueForAll(lines, l => l.Length > 0) => RegVal.Of(name, lines),
			"REG_DWORD" or "REG_DWORD_LITTLE_ENDIAN" when data != null && IsNumber(data) && RegText.Typed(data, false, wide: true) is ulong n && n <= uint.MaxValue => RegVal.Of(name, (uint)n),
			"REG_QWORD" or "REG_QWORD_LITTLE_ENDIAN" when IsNumber(data ?? "0") && RegText.Typed(data ?? "0", false, wide: true) is ulong n => RegVal.Of(name, n),
			"REG_BINARY" when (data ?? "") is var hex && hex.AsSpan().IndexOfAnyExcept(HexDigits) < 0 => new RegVal(name, RegVal.Binary, Convert.FromHexString(hex.Length % 2 == 0 ? hex : "0" + hex)),
			"REG_NONE" => new RegVal(name, RegVal.None, RegVal.Of(name, data ?? "").Data),
			_ => null
		};
		if (v == null)
		{
			return false;
		}
		w.Key(path, away: false);
		if (!(bare && only))
		{
			w.Value(Line(v));   // (a bare "reg add" empties the default value of the key: that is what it does)
		}
		w.Done++;
		return true;
	}

	// One argument, and whether it was a text or only a number or a word.
	private readonly record struct Bit(string Text, bool Quoted);

	// What a { } hangs on. Missing, There: on whether this key is there. Maybe: on something else.
	private enum Hang : byte { Nothing, Missing, There, Maybe }

	// The lines for PowerShell that are usual for this: New-Item, New-ItemProperty, Set-ItemProperty, Remove-.., SetValue of .NET, with
	// the path in the line or in a variable above.
	internal static NotesMade FromPowerShell(string s)
	{
		Written w = new Written();
		Dictionary<string, Bit> known = new Dictionary<string, Bit>(StringComparer.OrdinalIgnoreCase);
		List<(Hang On, string Path)> open = new List<(Hang, string)>();
		StringBuilder whole = new StringBuilder();
		string? until = null;   // inside of a remark or a text over several lines: what ends it
		string head = "";       // what the next { belongs to
		foreach (ReadOnlySpan<char> part in s.AsSpan().TrimStart('\uFEFF').EnumerateLines())
		{
			if (until != null)
			{
				string line = part.ToString();
				int at = until.Length == 1 ? PsEnd(until + line, 0) is var q && q > line.Length ? -1 : q - 1 : until[1] == '@' ? line.StartsWith(until, StringComparison.Ordinal) ? 0 : -1 : line.IndexOf(until, StringComparison.Ordinal);
				if (until == "#>")
				{
					w.Remark((at < 0 ? line : line.Substring(0, at)).Trim());
					if (at >= 0 && line.AsSpan(at + 2).Trim().Length > 0)
					{
						w.Odd(line);
					}
				}
				until = at < 0 ? until : null;
				continue;
			}
			if (part.EndsWith("`"))
			{
				whole.Append(part.Slice(0, part.Length - 1)).Append(' ');
				continue;
			}
			string all = Plain(whole.Append(part).ToString(), w, out until);
			whole.Clear();
			if (all.Length == 0)
			{
				continue;
			}
			if (until is { Length: 1 } or "\"@" or "'@")
			{
				Forget(all, known, true);
				w.Odd(all);
				continue;
			}
			if (all[0] == '$' && all.IndexOf('=') is > 1 and var e && all.AsSpan(1, e - 1).TrimEnd() is var name && name.IndexOfAnyExcept(Letters) < 0)
			{
				int p = e + 1;
				if (Value(all, ref p, known, false, out string? cast) is { Count: 1 } one && cast == null && all.AsSpan(p).Trim(" ;").Length == 0 && open.TrueForAll(o => o.On == Hang.Nothing))
				{
					known[name.ToString()] = one[0];
					continue;
				}
			}
			head = all[0] == '{' ? head : "";
			int found = 0, from = 0;
			bool good = true, chained = false;
			for (int i = 0; i < all.Length; i++)
			{
				char c = all[i];
				if (c is '\'' or '"')
				{
					i = PsEnd(all, i);
					continue;
				}
				if (c == '$' && i + 1 < all.Length && all[i + 1] == '{' && all.IndexOf('}', i) is > 0 and var shut)
				{
					i = shut;
					continue;
				}
				if (c == '{')
				{
					open.Add(Hangs(from == 0 && head.Length > 0 ? head : all.Substring(from, i - from), known));
				}
				else if (c == '}' && open.Count > 0)
				{
					open.RemoveAt(open.Count - 1);
				}
				if (c is '{' or '}' or ';')
				{
					(from, head) = (i + 1, "");
					continue;
				}
				if (c is '&' or '|' && i + 1 < all.Length && all[i + 1] == c)
				{
					(good, chained) = (false, true);   // (what comes behind it does not always run)
				}
				if (i > 0 && (char.IsLetterOrDigit(all[i - 1]) || all[i - 1] is '-' or '$' or '_' or '.' or '\\'))
				{
					continue;
				}
				string rest = all.Substring(i, Math.Min(60, all.Length - i)).ToLowerInvariant();
				bool sure = !chained && open.TrueForAll(o => o.On == Hang.Nothing);
				if (rest.StartsWith("[microsoft.win32.registry]::setvalue(", StringComparison.Ordinal))
				{
					found++;
					int p = i + 37;
					good &= sure && SetValue(all, ref p, known, w);
					i = p;
				}
				else if ((rest.StartsWith("[microsoft.win32.registry]::", StringComparison.Ordinal) || rest.StartsWith("[void][microsoft.win32.registry]::", StringComparison.Ordinal)) && NetLine().Match(all, i) is { Success: true } net)
				{
					found++;
					good &= sure && Taken(net, w);
					i += net.Length - 1;
				}
				else if (rest.StartsWith("reg add ", StringComparison.Ordinal) || rest.StartsWith("reg delete ", StringComparison.Ordinal) || rest.StartsWith("reg.exe ", StringComparison.Ordinal) && NotesKind.IsRegLine(all.AsSpan(i)))
				{
					found++;
					string line = all.Substring(i);
					for (int k = 0; k < line.Length; k++)
					{
						k = line[k] == '"' ? PsEnd(line, k) : k;
						line = k < line.Length && line[k] == '|' ? line.Substring(0, k) : line;
					}
					// (PowerShell has its own signs for quotation marks and variables, and says \" another way)
					good &= sure && line.AsSpan().IndexOfAny("$`'\u2018\u2019\u201A\u201B\u201C\u201D\u201E") < 0 && !line.Contains("\\\"", StringComparison.Ordinal) && !line.Contains("\"\"", StringComparison.Ordinal) && Reg(line, w, batch: false);
					i = all.Length;
				}
				else if (all.AsSpan(0, i).TrimEnd() is { Length: 0 } or [.., ';' or '{' or '}' or '(' or '|' or '='])
				{
					foreach (string verb in new[] { "new-itemproperty", "set-itemproperty", "remove-itemproperty", "new-item", "remove-item" })
					{
						if (rest.StartsWith(verb, StringComparison.Ordinal) && (rest.Length == verb.Length || rest[verb.Length] == ' '))
						{
							found++;
							int p = i + verb.Length;
							good &= !chained && Item(verb, all, ref p, known, open, w);
							i = p - 1;
							break;
						}
					}
				}
			}
			head = from < all.Length ? all.Substring(from) : head;
			string left = all.Trim(' ', '\t', '{', '}', ';');
			if (found == 0 && !(left.Length == 0 || left is ")" or "try" or "finally" or "catch" || Hangs(left, known).On is Hang.Missing or Hang.There) || !good)
			{
				w.Odd(all);
			}
			Forget(all, known, found == 0);
		}
		return w.Made();
	}

	// The line without its remarks. until: what ends a text or a remark that goes on in the next line.
	private static string Plain(string s, Written w, out string? until)
	{
		until = null;
		for (int i = 0; i < s.Length; i++)
		{
			char c = s[i];
			if (c == '@' && i + 1 < s.Length && s[i + 1] is '"' or '\'' && s.AsSpan(i + 2).Trim().Length == 0)
			{
				until = s[i + 1] + "@";
				break;
			}
			if (c is '\'' or '"')
			{
				i = PsEnd(s, i);
				until = i >= s.Length ? c.ToString() : null;
			}
			else if (c == '`')
			{
				i++;
			}
			else if (c == '<' && i + 1 < s.Length && s[i + 1] == '#')
			{
				int e = s.IndexOf("#>", i + 2, StringComparison.Ordinal);
				w.Remark((e < 0 ? s.Substring(i + 2) : s.Substring(i + 2, e - i - 2)).Trim());
				until = e < 0 ? "#>" : null;
				s = s.Substring(0, i) + (e < 0 ? "" : " " + s.Substring(e + 2));
				i--;
			}
			else if (c == '#' && (i == 0 || s[i - 1] is ' ' or '\t' or ';' or '{' or '}' or '(' or ')' or '|' or ','))
			{
				w.Remark(s.Substring(i).TrimStart('#').Trim());
				s = s.Substring(0, i);
			}
		}
		return s.Trim();
	}

	// What a { } hangs on that stands behind these words.
	private static (Hang On, string Path) Hangs(string s, Dictionary<string, Bit> known)
	{
		s = s.Trim();
		if (s.Length == 0 || s[^1] == '@' || Blocks().IsMatch(s))
		{
			return (Hang.Nothing, "");
		}
		if (Tests().Match(s) is { Success: true } m)
		{
			int p = m.Length;
			if (Value(s, ref p, known, true, out _) is { Count: 1 } one && PathOf(one[0].Text) is string path && s.AsSpan(p).Trim(" \t)").Length == 0)
			{
				return (m.Groups[1].Length > 0 ? Hang.Missing : Hang.There, path);
			}
		}
		return (Hang.Maybe, "");
	}

	// A variable that now holds something nobody can tell does not keep what it had before.
	private static void Forget(string s, Dictionary<string, Bit> known, bool whole)
	{
		if (known.Count > 0)
		{
			foreach (Match m in (whole && Lists().IsMatch(s) ? Named() : Sets()).Matches(s))
			{
				known.Remove(m.Groups[1].Value);
			}
		}
	}

	private const RegexOptions Any = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

	[GeneratedRegex(@"^(function|filter|try|finally|begin|process|end)\b", Any)]
	private static partial Regex Blocks();

	[GeneratedRegex(@"^if\s*\(\s*(!|-not\b)?\s*\(?\s*test-path\s+(?:-(?:literal)?path\s+)?", Any)]
	private static partial Regex Tests();

	[GeneratedRegex(@"^\s*(\[|param\b|function\b|filter\b|for(each)?\b|\$\w+\s*,)", Any)]
	private static partial Regex Lists();

	[GeneratedRegex(@"\$\{?(\w+)", Any)]
	private static partial Regex Named();

	[GeneratedRegex(@"\$\{?(\w+)\}?\s*(?:[-+*/%]?=(?!=)|\+\+|--|,|\s+in\b)", Any)]
	private static partial Regex Sets();

	// As "As PowerShell" writes what PowerShell itself has no words for.
	[GeneratedRegex(@"\G(?:\[void\])?\[Microsoft\.Win32\.Registry\]::(ClassesRoot|CurrentUser|LocalMachine|Users|CurrentConfig)\.(CreateSubKey|DeleteSubKeyTree)\('((?:[^'\u2018-\u201B]|''|\u2018\u2018|\u2019\u2019|\u201A\u201A|\u201B\u201B)*)'(, \$false)?\)(?:\.DeleteValue\('((?:[^'\u2018-\u201B]|''|\u2018\u2018|\u2019\u2019|\u201A\u201A|\u201B\u201B)*)', \$false\))?(?=\s*($|[;|}]))", Any)]
	private static partial Regex NetLine();

	private static bool Taken(Match m, Written w)
	{
		bool gone = m.Groups[2].Value.StartsWith("D", StringComparison.OrdinalIgnoreCase);
		string root = m.Groups[1].Value.ToLowerInvariant() switch { "classesroot" => "HKCR", "localmachine" => "HKLM", "users" => "HKU", "currentconfig" => "HKCC", _ => "HKCU" };
		if (PathOf(root + "\\" + Single(m.Groups[3].Value)) is not string path || gone && m.Groups[5].Success)
		{
			return false;
		}
		w.Key(path, away: gone);
		if (m.Groups[5].Success)
		{
			w.Value((m.Groups[5].Length == 0 ? "@" : Quoted(Single(m.Groups[5].Value))) + "=-");
		}
		w.Done++;
		return true;
	}

	private static string Single(string s) => s.Replace("''", "'").Replace("\u2018\u2018", "\u2018").Replace("\u2019\u2019", "\u2019").Replace("\u201A\u201A", "\u201A").Replace("\u201B\u201B", "\u201B");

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

	// One argument: a text, a number, a variable, or a list of them in @( ). cast: the [type] before it. word: it stands behind a command,
	// where a word needs no quotation marks. Null: something that has to be worked out, or that is not said clearly.
	private static List<Bit>? Value(string s, ref int p, Dictionary<string, Bit> known, bool word, out string? cast)
	{
		List<Bit> all = new List<Bit>();
		cast = null;
		int deep = 0;
		bool item = false;   // the last thing was one, and the next has to stand behind a comma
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
				string type = e < 0 ? "" : s.Substring(p + 1, e - p - 1).ToLowerInvariant();
				// (behind a command that is a word like any other, and a type in the list is for one of them only)
				if (word && deep == 0 || all.Count > 0 || cast != null || type is not ("string" or "string[]" or "byte[]" or "int" or "int32" or "uint32" or "long" or "int64" or "uint64") || e + 1 >= s.Length || s[e + 1] is ':' or '.')
				{
					return null;
				}
				(cast, p) = (type, e + 1);
			}
			else if (c == '(' || c == '@' && p + 1 < s.Length && s[p + 1] == '(')
			{
				if (all.Count > 0)
				{
					return null;
				}
				(deep, p) = (deep + 1, p + (c == '@' ? 2 : 1));
			}
			else if (c == ')' && deep > 0)
			{
				p++;
				if (--deep == 0)
				{
					return p >= s.Length || s[p] is ' ' or '\t' or ';' or '|' or '}' or ')' ? all : null;   // (not when something is asked of it: (..).Year)
				}
			}
			else if (c == ',')
			{
				if (!item)
				{
					return null;
				}
				(item, p) = (false, p + 1);
				while (p < s.Length && s[p] is ' ' or '\t')
				{
					p++;
				}
				if (deep == 0)
				{
					if (p >= s.Length || Single(s, ref p, known) is not Bit more || !word && !more.Quoted && !IsNumber(more.Text.TrimStart('-')))
					{
						return null;
					}
					all.Add(more);
					item = true;
				}
			}
			else if (c is ';' or '|' or '}' or ')')
			{
				return deep == 0 && item ? all : null;
			}
			else
			{
				// (a word in brackets, or behind a =, is a command)
				if (item || (deep > 0 || !word) && !(c is '\'' or '"' or '$' || char.IsAsciiDigit(c) || c == '-' && p + 1 < s.Length && char.IsAsciiDigit(s[p + 1])))
				{
					return null;
				}
				if (Single(s, ref p, known) is not Bit one)
				{
					return null;
				}
				all.Add(one);
				item = true;
			}
		}
		return deep == 0 && (item || all.Count == 0) ? all : null;
	}

	private static Bit? Single(string s, ref int p, Dictionary<string, Bit> known)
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
			// (PowerShell takes the curly ones for quotation marks too: one of them alone ends the text)
			if (c == '\'')
			{
				return inside.Replace("\u2018\u2018", "").Replace("\u2019\u2019", "").Replace("\u201A\u201A", "").Replace("\u201B\u201B", "").AsSpan().IndexOfAny("\u2018\u2019\u201A\u201B") >= 0 ? null : new Bit(Single(inside), true);
			}
			return inside.AsSpan().IndexOfAny("\u201C\u201D\u201E") < 0 && Filled(inside) is string text ? new Bit(text, true) : null;
		}
		int from = p;
		while (p < s.Length && s[p] is not (' ' or '\t' or ',' or ')' or ';' or '|' or '}' or '\'' or '"' or '('))
		{
			p += s[p] == '$' && p + 1 < s.Length && s[p + 1] == '{' && s.IndexOf('}', p) is > 0 and var shut ? shut - p + 1 : 1;
		}
		string word = s.Substring(from, p - from);
		if (word.Length == 0 || p < s.Length && s[p] is '(' or '\'' or '"' || word[0] == '-' && word.Length > 1 && char.IsLetter(word[1]) || word.AsSpan().IndexOfAny("\u2018\u2019\u201A\u201B\u201C\u201D\u201E") >= 0 || word.Replace("${", "").Contains('{'))
		{
			return null;
		}
		if (word[0] == '$' && known.TryGetValue(word.Substring(1).Trim('{', '}'), out Bit all))
		{
			return all;
		}
		return Filled(word) is string made ? new Bit(made, word.Contains('$')) : null;

		string? Filled(string t)
		{
			StringBuilder b = new StringBuilder();
			for (int i = 0; i < t.Length; i++)
			{
				if (t[i] == '`' && i + 1 < t.Length)
				{
					i++;
					if (t[i] is 'a' or 'b' or 'e' or 'f' or 'u' or 'v')
					{
						return null;
					}
					b.Append(t[i] switch { 'n' => '\n', 'r' => '\r', 't' => '\t', '0' => '\0', var x => x });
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
					// (a number comes out as PowerShell writes it, 0x10 as 16)
					if (e == a || !known.TryGetValue(t.Substring(a, e - a), out Bit v) || !v.Quoted && !Usual(v.Text) || braces != (e < t.Length && t[e] == '}' && braces) || e < t.Length && (t[e] == ':' || t[e] is '.' or '[' && c is not ('\'' or '"')))
					{
						return null;
					}
					b.Append(v.Text);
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

	// A whole number as PowerShell would write it itself.
	private static bool Usual(string s) => s.AsSpan().TrimStart('-') is var n && n.Length is > 0 and < 19 && s.Length - n.Length < 2 && n.IndexOfAnyExceptInRange('0', '9') < 0 && (n[0] != '0' || s == "0");

	private static bool Item(string verb, string s, ref int p, Dictionary<string, Bit> known, List<(Hang On, string Path)> open, Written w)
	{
		string? path = null, name = null, type = null, sort = null, cast = null;
		List<Bit>? data = null;
		List<(List<Bit> Of, string? Cast)> loose = new List<(List<Bit>, string?)>();
		bool good = true, force = false, pattern = true;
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
				if (which is "force" or "recurse" or "confirm" or "verbose" or "passthru")
				{
					int to = e < s.Length && s[e] == ':' && s.AsSpan(e).IndexOfAny(" ;|})") is var n ? n < 0 ? s.Length : e + n : e;
					force |= which == "force" && !s.AsSpan(e, to - e).Contains("$false", StringComparison.OrdinalIgnoreCase);
					p = to;
					continue;
				}
				p = e + (e < s.Length && s[e] == ':' ? 1 : 0);
				List<Bit>? v = Value(s, ref p, known, true, out string? of);
				string? one = v is { Count: 1 } && of is null or "string" ? v![0].Text : null;
				switch (which)
				{
				case "path" or "literalpath" or "lp" or "pspath":
					(path, pattern) = (one, which == "path");
					good &= path != null;
					break;
				case "name" or "n":
					name = one;
					good &= name != null;
					break;
				case "propertytype" or "type":
					type = one;
					good &= type != null;
					break;
				case "itemtype":
					sort = one;
					good &= sort != null;
					break;
				case "value" or "v":
					(data, cast) = (v, of);
					good &= v != null;
					break;
				case "erroraction" or "ea":
					break;
				default:
					good = false;   // (-WhatIf too: with that one nothing happens)
					break;
				}
				if (!good)
				{
					Leave(ref p);
					break;
				}
			}
			else if (Value(s, ref p, known, true, out string? with) is { } some)
			{
				loose.Add((some, with));
			}
			else
			{
				good = false;
				Leave(ref p);
				break;
			}
		}
		bool item = verb is "new-item" or "remove-item", gone = verb[0] == 'r';
		foreach ((List<Bit> of, string? with) in loose)
		{
			string? one = of.Count == 1 && with is null or "string" ? of[0].Text : null;
			if (path == null && one != null)
			{
				path = one;
			}
			else if (path != null && !item && name == null && one != null)
			{
				name = one;
			}
			else if (path != null && name != null && verb[0] == 's' && data == null)
			{
				(data, cast) = (of, with);
			}
			else
			{
				return false;
			}
		}
		// (in a path that is not said to be literal, and in the name of a value, * and [ stand for others)
		if (!good || path == null || pattern && verb != "new-item" && path.AsSpan().IndexOfAny("*?[") >= 0 || PathOf(path) is not string key)
		{
			return false;
		}
		key = item && name != null ? key + "\\" + name : key;
		if (!open.TrueForAll(o => o.On == Hang.Nothing || item && o.On == (gone ? Hang.There : Hang.Missing) && o.Path.Equals(key, StringComparison.OrdinalIgnoreCase)))
		{
			return false;
		}
		if (item)
		{
			if (gone && data != null || data != null && (data.Count != 1 || !data[0].Quoted || !(sort ?? "string").Equals("string", StringComparison.OrdinalIgnoreCase)))
			{
				return false;
			}
			if (!gone && force && open.TrueForAll(o => o.On == Hang.Nothing))
			{
				w.Remark("New-Item with -Force empties a key that is there already");
				w.Key(key, away: true);
			}
			w.Key(key, away: gone);
			if (data != null)
			{
				w.Value(Line(RegVal.Of("", data[0].Text)));
			}
			w.Done++;
			return true;
		}
		if (string.IsNullOrEmpty(name) || name.AsSpan().IndexOfAny("*?[") >= 0)
		{
			return false;
		}
		name = name.Equals("(default)", StringComparison.OrdinalIgnoreCase) ? "" : name;
		if (gone)
		{
			w.Key(key, away: false);
			w.Value((name.Length == 0 ? "@" : Quoted(name)) + "=-");
			w.Done++;
			return true;
		}
		bool put = Put(key, name, type, data, cast, w);
		w.Free += put && type == null && verb[0] == 's' ? 1 : 0;
		return put;

		void Leave(ref int p)
		{
			while (p < s.Length && s[p] is not (';' or '|' or '}'))
			{
				p = s[p] is '\'' or '"' ? PsEnd(s, p) + 1 : p + 1;
			}
		}
	}

	// net: said to .NET, which turns less into what is wanted than PowerShell does.
	private static bool Put(string key, string name, string? type, List<Bit>? data, string? cast, Written w, bool net = false)
	{
		if (data == null)
		{
			return false;
		}
		Bit one = data.Count > 0 ? data[0] : default;
		bool hex = one.Text is { Length: > 1 } t && t[1] is 'x' or 'X';
		// (without a type: a text stays one whatever is in it, and only a bare number that fits becomes a dword)
		string kind = type?.ToLowerInvariant() ?? cast switch
		{
			"string[]" => "multistring",
			"byte[]" => "binary",
			"string" when data.Count == 1 => "string",
			null or "int" or "int32" when data.Count == 1 => one.Quoted ? cast == null ? "string" : "" : IsNumber(one.Text, 8) && (hex || RegText.Typed(one.Text, false, wide: true) <= int.MaxValue) ? "dword" : "",
			_ => ""
		};
		if (!(cast == null || (cast, kind) is ("string[]", "multistring") or ("byte[]", "binary" or "none") or ("string", "string" or "expandstring") or ("int" or "int32" or "uint32", "dword") or ("int" or "int32" or "long" or "int64" or "uint64", "qword")))
		{
			return false;
		}
		bool number = data.Count == 1 && IsNumber(one.Text.StartsWith('-') ? one.Text.Substring(1) : one.Text, kind == "dword" ? 8 : 16) && !(net && one.Quoted && hex);
		bool texts = data.TrueForAll(d => d.Quoted || Usual(d.Text));
		RegVal? v = kind switch
		{
			"string" when data.Count == 1 && texts => RegVal.Of(name, one.Text),
			"expandstring" when data.Count == 1 && texts => RegVal.Of(name, one.Text, RegVal.Expand),
			"multistring" when texts && !data.Exists(d => d.Text.Contains('\0')) => RegVal.Of(name, data.Select(d => d.Text)),
			"dword" when number && Signed(one.Text, int.MinValue, net ? int.MaxValue : uint.MaxValue) is long n => RegVal.Of(name, (uint)n),
			"qword" when number && (hex ? (long?)RegText.Typed(one.Text, false, wide: true) : Signed(one.Text, long.MinValue, long.MaxValue)) is long n => RegVal.Of(name, (ulong)n),
			"binary" or "none" when data.TrueForAll(d => IsNumber(d.Text) && RegText.Typed(d.Text, false, wide: true) <= 255UL) => new RegVal(name, kind == "binary" ? RegVal.Binary : RegVal.None, data.Select(d => (byte)RegText.Typed(d.Text, false)!.Value).ToArray()),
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

		static long? Signed(string s, long least, long most) => s.Length > 1 && s[1] is 'x' or 'X' ? (long?)RegText.Typed(s, false, wide: true) : long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long n) && n >= least && n <= most ? n : null;
	}

	// [Microsoft.Win32.Registry]::SetValue(path, name, data, kind)
	private static bool SetValue(string s, ref int p, Dictionary<string, Bit> known, Written w)
	{
		List<(List<Bit> Of, string? Cast)> all = new List<(List<Bit>, string?)>();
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
				string one = s.Substring(from, i - from).Trim(), kind = one.Substring(one.LastIndexOf(':') + 1);
				string? cast = null;
				List<Bit>? v = one.Equals("[Microsoft.Win32.RegistryValueKind]::" + kind, StringComparison.OrdinalIgnoreCase) ? new List<Bit> { new Bit(kind, true) } : Value(one, ref q, known, false, out cast);
				if (v == null || q > 0 && one.AsSpan(q).Trim().Length > 0)
				{
					p = i;
					return false;
				}
				all.Add((v, cast));
				from = i + 1;
			}
			p = i;
		}
		return deep == 0 && all.Count is 3 or 4 && all[0].Of.Count == 1 && all[1].Of.Count == 1 && (all.Count == 3 || all[3].Of.Count == 1) && PathOf(all[0].Of[0].Text) is string key && Put(key, all[1].Of[0].Text, all.Count == 4 ? all[3].Of[0].Text : null, all[2].Of, all[2].Cast, w, net: true);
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
		int odd = all.Count(p => p.Kind == What.Odd);
		// what Windows would do with it, which knows nothing of mistakes, and what was meant as far as that is clear: more than is needed does no harm here
		foreach (RegFile.Wish x in RegFile.Parse((all.Exists(p => p.Kind == What.Head) ? "" : Head + "\n") + s.TrimStart('\uFEFF')).Wishes)
		{
			if (x.Name == null)
			{
				Key(x.Path, x.Away);
			}
			else
			{
				Name(x.Path, x.Name);
			}
		}
		foreach (Piece p in all)
		{
			if (p.Kind == What.Key)
			{
				key = p.Away ? null : p.Path;
				Key(p.Path, p.Away);
			}
			else if (p.Kind == What.Odd && p.Path.Length > 0)
			{
				key = null;
			}
			else if (p.Kind == What.Value && key != null)
			{
				Name(key, NameOf(p));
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
			Branch(g, b);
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
				if (name.Contains('\r'))
				{
					unread.Add(k + " " + name.Replace('\r', ' ').Replace('\n', ' '));
					continue;
				}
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

		void Key(string path, bool away)
		{
			if (away)
			{
				gone.Add(path);
			}
			else if (names.TryAdd(path, new List<string>()))
			{
				order.Add(path);
			}
		}

		void Name(string path, string name)
		{
			if (!names[path].Contains(name, StringComparer.OrdinalIgnoreCase))
			{
				names[path].Add(name);
			}
		}

		void Branch(string path, RegBranch b)
		{
			back.Append('[').Append(path).Append("]\n");
			foreach (RegVal v in b.Values)
			{
				if (v.Name.Contains('\r'))
				{
					unread.Add(path + " " + v.Name.Replace('\r', ' ').Replace('\n', ' '));   // (such a name has no form in a file)
					continue;
				}
				back.Append(Line(v)).Append('\n');
			}
			back.Append('\n');
			foreach (RegBranch sub in b.Subs)
			{
				Branch(path + "\\" + sub.Name, sub);
			}
		}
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
