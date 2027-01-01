#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Unicode;

namespace Win81Layer;

internal enum NotesEnding { Crlf, Lf, Cr }

// How the lines of a text end: how often each of the three, and the longest line (a line of millions of letters is shown in part).
internal readonly record struct NotesEnds(int Crlf, int Lf, int Cr, int Longest)
{
	internal bool Mixed => (Crlf > 0 ? 1 : 0) + (Lf > 0 ? 1 : 0) + (Cr > 0 ? 1 : 0) > 1;

	internal int Lines => Crlf + Lf + Cr + 1;

	// The one a new line gets: the one the file has most of, and Windows' own in a file without any.
	internal NotesEnding Main => Crlf + Lf + Cr == 0 || (Crlf >= Lf && Crlf >= Cr) ? NotesEnding.Crlf : Lf >= Cr ? NotesEnding.Lf : NotesEnding.Cr;

	internal static string Sign(NotesEnding e) => e switch { NotesEnding.Crlf => "\r\n", NotesEnding.Lf => "\n", _ => "\r" };

	internal static string Name(NotesEnding e) => e switch { NotesEnding.Crlf => "Windows (CRLF)", NotesEnding.Lf => "Unix (LF)", _ => "Old Mac (CR)" };

	internal static NotesEnds Of(ReadOnlySpan<char> text)
	{
		int crlf = 0, lf = 0, cr = 0, longest = 0;
		while (true)
		{
			int i = text.IndexOfAny('\r', '\n');
			if (i < 0)
			{
				return new NotesEnds(crlf, lf, cr, Math.Max(longest, text.Length));
			}
			longest = Math.Max(longest, i);
			int step = 1;
			if (text[i] == '\n')
			{
				lf++;
			}
			else if (i + 1 < text.Length && text[i + 1] == '\n')
			{
				crlf++;
				step = 2;
			}
			else
			{
				cr++;
			}
			text = text.Slice(i + step);
		}
	}

	// Something in front of a text that stays letter for letter as it is, with its own line ends.
	internal static NotesMade Before(string front, string text) => text.AsSpan().IndexOfAny('\r', '\n') < 0 ? new NotesMade(front + text) : new NotesMade(Made(front, Of(text).Main) + text, Ends: true);

	// The same text with every line ending alike.
	internal static string Made(string text, NotesEnding to)
	{
		if (text.AsSpan().IndexOfAny('\r', '\n') < 0)
		{
			return text;
		}
		string sign = Sign(to);
		StringBuilder b = new StringBuilder(text.Length + 64);
		ReadOnlySpan<char> rest = text;
		while (true)
		{
			int i = rest.IndexOfAny('\r', '\n');
			if (i < 0)
			{
				return b.Append(rest).ToString();
			}
			b.Append(rest.Slice(0, i)).Append(sign);
			rest = rest.Slice(rest[i] == '\r' && i + 1 < rest.Length && rest[i + 1] == '\n' ? i + 2 : i + 1);
		}
	}
}

// What the bytes of a file say. Tail: bytes after the last whole character, kept so that they can be written again. Lossy: some
// bytes do not belong to this encoding and were read as a mark.
internal sealed record NotesText(string Text, NotesCoding Coding, NotesEnds Ends, byte[] Tail, bool Lossy);

// One way to write letters as bytes. What Read makes of bytes, Write makes the same bytes of again, for every file: UTF-16 is
// copied as it is (half pairs too), and in a code page of Windows a byte that means nothing gets a place of its own among the
// letters nobody uses.
internal sealed class NotesCoding
{
	private enum How { Utf8, Little16, Big16, Little32, Big32, Table, Other }

	internal readonly string Id, Name;

	internal readonly byte[] Mark;   // the bytes before the text that name the encoding

	private readonly How _how;

	private readonly Encoding? _encoding;

	private char[]? _letters;

	private Dictionary<char, byte>? _bytes;

	private NotesCoding(string id, string name, How how, byte[]? mark = null, Encoding? encoding = null) => (Id, Name, _how, Mark, _encoding) = (id, name, how, mark ?? Array.Empty<byte>(), encoding);

	internal static readonly NotesCoding Utf8 = new NotesCoding("utf8", "UTF-8", How.Utf8);

	internal static readonly NotesCoding Utf8Mark = new NotesCoding("utf8bom", "UTF-8 with BOM", How.Utf8, new byte[] { 0xEF, 0xBB, 0xBF });

	internal static readonly NotesCoding Little = new NotesCoding("utf16", "UTF-16 LE", How.Little16, new byte[] { 0xFF, 0xFE });

	internal static readonly NotesCoding LittleBare = new NotesCoding("utf16x", "UTF-16 LE without BOM", How.Little16);

	internal static readonly NotesCoding Big = new NotesCoding("utf16be", "UTF-16 BE", How.Big16, new byte[] { 0xFE, 0xFF });

	internal static readonly NotesCoding BigBare = new NotesCoding("utf16bex", "UTF-16 BE without BOM", How.Big16);

	internal static readonly NotesCoding Little32 = new NotesCoding("utf32", "UTF-32 LE", How.Little32, new byte[] { 0xFF, 0xFE, 0, 0 }, new UTF32Encoding(false, false, true));

	internal static readonly NotesCoding Big32 = new NotesCoding("utf32be", "UTF-32 BE", How.Big32, new byte[] { 0, 0, 0xFE, 0xFF }, new UTF32Encoding(true, false, true));

	private static readonly Dictionary<int, NotesCoding> Pages = new Dictionary<int, NotesCoding>();

	// A code page of Windows; Western where there is none of that number.
	internal static NotesCoding Page(int page)
	{
		lock (Pages)
		{
			if (Pages.TryGetValue(page, out NotesCoding? have))
			{
				return have;
			}
			Encoding? e = null;
			try
			{
				e = page is 65001 or 1200 or 1201 ? null : CodePagesEncodingProvider.Instance.GetEncoding(page, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback) ?? Encoding.GetEncoding(page, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback);
			}
			catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
			{
			}
			if (e == null)
			{
				return Pages[page] = page == 1252 ? throw new NotSupportedException("1252") : Page(1252);
			}
			string name = page switch
			{
				1250 => "Central European",
				1251 => "Cyrillic",
				1252 => "Western",
				1253 => "Greek",
				1254 => "Turkish",
				1255 => "Hebrew",
				1256 => "Arabic",
				1257 => "Baltic",
				1258 => "Vietnamese",
				737 => "Greek DOS",
				932 => "Japanese",
				936 => "Chinese simplified",
				949 => "Korean",
				950 => "Chinese traditional",
				_ => "Code page"
			};
			return Pages[page] = new NotesCoding("cp" + page.ToString(CultureInfo.InvariantCulture), name + " (" + page.ToString(CultureInfo.InvariantCulture) + ")", e.IsSingleByte ? How.Table : How.Other, null, e);
		}
	}

	internal static NotesCoding ById(string id)
	{
		foreach (NotesCoding c in new[] { Utf8, Utf8Mark, Little, LittleBare, Big, BigBare, Little32, Big32 })
		{
			if (c.Id == id)
			{
				return c;
			}
		}
		return id.StartsWith("cp", StringComparison.Ordinal) && int.TryParse(id.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out int page) ? Page(page) : Utf8;
	}

	[DllImport("kernel32.dll")]
	private static extern int GetACP();

	// The code page Windows uses for programs without Unicode. (Set to UTF-8, which has been tried by then: that of the region.)
	internal static int Ansi
	{
		get
		{
			int page = GetACP();
			if (page == 65001)
			{
				page = CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
			}
			return page is 0 or 65001 ? 1252 : page;
		}
	}

	internal bool HoldsAll => _how is not (How.Table or How.Other);

	// ----- bytes to text

	internal static NotesText Read(byte[] bytes, int length, NotesCoding? asked = null, int ansi = 0)
	{
		ReadOnlySpan<byte> all = bytes.AsSpan(0, length);
		NotesCoding c = asked == null ? Found(all, ansi == 0 ? Ansi : ansi) : Asked(all, asked);
		all = all.Slice(c.Mark.Length);
		int whole = c._how switch { How.Little16 or How.Big16 => all.Length & ~1, How.Little32 or How.Big32 => all.Length & ~3, _ => all.Length };
		byte[] tail = all.Slice(whole).ToArray();
		all = all.Slice(0, whole);
		string text;
		bool lossy = false;
		switch (c._how)
		{
		case How.Utf8:
			lossy = !Utf8_(all);
			text = Encoding.UTF8.GetString(all);
			break;
		case How.Little16:
			text = new string(MemoryMarshal.Cast<byte, char>(all));
			break;
		case How.Big16:
			text = new string('\0', whole / 2);
			BinaryPrimitives.ReverseEndianness(MemoryMarshal.Cast<byte, ushort>(all), MemoryMarshal.Cast<char, ushort>(Inside(text)));
			break;
		case How.Little32:
		case How.Big32:
			try
			{
				text = c._encoding!.GetString(all);
			}
			catch (ArgumentException)
			{
				lossy = true;
				text = new UTF32Encoding(c._how == How.Big32, false, false).GetString(all);
			}
			break;
		case How.Table:
			text = new string('\0', whole);
			Span<char> to = Inside(text);
			char[] letters = c.Letters;
			for (int i = 0; i < whole; i++)
			{
				to[i] = letters[all[i]];
			}
			break;
		default:
			text = c._encoding!.GetString(all);
			try
			{
				lossy = !c._encoding.GetBytes(text).AsSpan().SequenceEqual(all);
			}
			catch (EncoderFallbackException)
			{
				lossy = true;
			}
			break;
		}
		return new NotesText(text, c, NotesEnds.Of(text), tail, lossy);
	}

	private static bool Utf8_(ReadOnlySpan<byte> b) => System.Text.Unicode.Utf8.IsValid(b);

	// (a new string nobody else has yet: filled in place, so that a large file is in memory once and not twice)
	private static Span<char> Inside(string fresh) => MemoryMarshal.AsMemory(fresh.AsMemory()).Span;

	private static bool Starts(ReadOnlySpan<byte> b, NotesCoding c) => b.StartsWith(c.Mark);

	// The one that was asked for, with or without its mark as the file has it.
	private static NotesCoding Asked(ReadOnlySpan<byte> b, NotesCoding asked) => asked._how switch
	{
		How.Utf8 => Starts(b, Utf8Mark) ? Utf8Mark : Utf8,
		How.Little16 => Starts(b, Little) ? Little : LittleBare,
		How.Big16 => Starts(b, Big) ? Big : BigBare,
		_ => Starts(b, asked) ? asked : Found(b, Ansi)
	};

	private static NotesCoding Found(ReadOnlySpan<byte> b, int ansi)
	{
		if (Starts(b, Utf8Mark))
		{
			return Utf8Mark;
		}
		foreach (NotesCoding c in new[] { Little32, Big32 })
		{
			if (b.Length % 4 == 0 && Starts(b, c) && Fits(c, b.Slice(4)))
			{
				return c;
			}
		}
		if (Starts(b, Little))
		{
			return Little;
		}
		if (Starts(b, Big))
		{
			return Big;
		}
		bool utf8 = Utf8_(b);
		NotesCoding? wide = Wide(b.Slice(0, Math.Min(b.Length, 1 << 16)), utf8);
		return wide ?? (utf8 ? Utf8 : Page(Tongue(b.Slice(0, Math.Min(b.Length, 1 << 18)), ansi)));
	}

	private static bool Fits(NotesCoding c, ReadOnlySpan<byte> b)
	{
		try
		{
			c._encoding!.GetCharCount(b);
			return true;
		}
		catch (ArgumentException)
		{
			return false;
		}
	}

	// UTF-16 without a mark. Its spaces, line ends and Latin letters have a zero in one half of each pair, always the same half;
	// a text of single bytes has no zeros at all. The other halves say which script it is: one or two values for nearly all of it.
	private static NotesCoding? Wide(ReadOnlySpan<byte> b, bool utf8)
	{
		if (b.Length < 2 || b.IndexOf((byte)0) < 0)
		{
			return null;
		}
		int even = 0, odd = 0, pairs = b.Length / 2;
		for (int i = 0; i + 1 < b.Length; i += 2)
		{
			even += b[i] == 0 ? 1 : 0;
			odd += b[i + 1] == 0 ? 1 : 0;
		}
		bool big = even > odd;
		(int high, int low) = big ? (even, odd) : (odd, even);
		if (low * 20 > high)
		{
			return null;
		}
		Span<int> many = stackalloc int[256];
		int likely = 0;
		for (int i = 0; i + 1 < b.Length; i += 2)
		{
			byte h = big ? b[i] : b[i + 1], l = big ? b[i + 1] : b[i];
			many[h]++;
			likely += Likely((h << 8) | l) ? 1 : 0;
		}
		int first = 0, second = 0;
		foreach (int n in many)
		{
			(first, second) = n > first ? (n, first) : (first, Math.Max(second, n));
		}
		bool script = first + second >= pairs * 0.9, sure = likely >= pairs * 0.98;
		return sure && (script || (!utf8 && high * 100 >= pairs)) ? big ? BigBare : LittleBare : null;
	}

	private static bool Likely(int u) => u is 9 or 10 or 13 or (>= 0x20 and <= 0x7E) or (>= 0xA0 and <= 0x58F) or (>= 0x5D0 and <= 0x6FF) or (>= 0x900 and <= 0x109F) or (>= 0x1E00 and <= 0x206F) or (>= 0x20A0 and <= 0x27BF) or (>= 0x3000 and <= 0x30FF) or (>= 0x4E00 and <= 0x9FFF) or (>= 0xAC00 and <= 0xDFFF) or (>= 0xFF00 and <= 0xFFEF);

	// On a Windows set to Western a Greek file is common all the same. In Western text a letter with an accent stands alone among
	// plain ones; whole words of such bytes are Greek.
	private static int Tongue(ReadOnlySpan<byte> b, int ansi)
	{
		if (ansi != 1252)
		{
			return ansi;
		}
		int letters = 0, together = 0, strange = 0;
		for (int i = 0; i < b.Length; i++)
		{
			byte x = b[i];
			if (x < 0x80)
			{
				continue;
			}
			bool greek = x is 0xA2 or >= 0xB8 and not (0xBB or 0xBD or 0xD2 or 0xFF);
			if (!greek)
			{
				strange++;
				continue;
			}
			letters++;
			together += (i > 0 && b[i - 1] >= 0xB8) || (i + 1 < b.Length && b[i + 1] >= 0xB8) ? 1 : 0;
		}
		return letters >= 3 && together * 10 >= letters * 7 && strange * 4 <= letters ? 1253 : ansi;
	}

	private char[] Letters
	{
		get
		{
			if (_letters == null)
			{
				char[] all = new char[256];
				HashSet<char> seen = new HashSet<char>();
				byte[] one = new byte[1];
				for (int i = 0; i < 256; i++)
				{
					one[0] = (byte)i;
					string s = _encoding!.GetString(one);
					bool good = s.Length == 1 && s[0] != '\uFFFD' && seen.Add(s[0]);
					all[i] = good ? s[0] : (char)(0xF700 + i);
				}
				_letters = all;
			}
			return _letters;
		}
	}

	private Dictionary<char, byte> Bytes
	{
		get
		{
			if (_bytes == null)
			{
				Dictionary<char, byte> all = new Dictionary<char, byte>();
				char[] letters = Letters;
				for (int i = 0; i < 256; i++)
				{
					all[letters[i]] = (byte)i;
				}
				_bytes = all;
			}
			return _bytes;
		}
	}

	// ----- text to bytes

	private const int Piece = 1 << 18;

	// Piece by piece, so that a large text does not stand in memory a second time.
	internal void Write(Stream to, TextReader text, byte[] tail)
	{
		to.Write(Mark);
		char[] piece = new char[Piece + 1];
		byte[] bytes = new byte[_how switch { How.Utf8 or How.Other => 3 * (Piece + 1) + 16, How.Table => Piece + 1, How.Little32 or How.Big32 => 4 * (Piece + 1) + 16, _ => 2 * (Piece + 1) }];
		int held = 0;
		while (true)
		{
			int n = text.ReadBlock(piece, held, Piece - held) + held;
			if (n == 0)
			{
				break;
			}
			held = 0;
			char last = piece[n - 1];
			if (char.IsHighSurrogate(last) && n == Piece)
			{
				(held, n) = (1, n - 1);   // (its other half comes with the next piece)
			}
			ReadOnlySpan<char> now = piece.AsSpan(0, n);
			int made;
			switch (_how)
			{
			case How.Little16:
				to.Write(MemoryMarshal.AsBytes(now));
				made = 0;
				break;
			case How.Big16:
				BinaryPrimitives.ReverseEndianness(MemoryMarshal.Cast<char, ushort>(now), MemoryMarshal.Cast<byte, ushort>(bytes.AsSpan(0, n * 2)));
				made = n * 2;
				break;
			case How.Utf8:
				made = Encoding.UTF8.GetBytes(now, bytes);
				break;
			case How.Little32:
			case How.Big32:
				made = new UTF32Encoding(_how == How.Big32, false, false).GetBytes(now, bytes);
				break;
			case How.Table:
				Dictionary<char, byte> table = Bytes;
				for (int i = 0; i < n; i++)
				{
					char c = now[i];
					bytes[i] = table.TryGetValue(c, out byte b) ? b : (byte)'?';
				}
				made = n;
				break;
			default:
				Encoding soft = (Encoding)_encoding!.Clone();
				soft.EncoderFallback = new EncoderReplacementFallback("?");
				made = soft.GetBytes(now, bytes);
				break;
			}
			to.Write(bytes, 0, made);
			piece[0] = last;
			if (n + held < Piece)
			{
				break;
			}
		}
		to.Write(tail);
	}

	// How many characters this encoding has no bytes for, and the first of them: where it stands and what it is.
	internal (int Count, int At, string What) Cannot(TextReader text)
	{
		if (_how is How.Little16 or How.Big16)
		{
			return (0, -1, "");
		}
		int count = 0, at = -1, offset = 0;
		string what = "";
		char[] piece = new char[Piece];
		char high = '\0';
		int n;
		while ((n = text.ReadBlock(piece, 0, Piece)) > 0)
		{
			for (int i = 0; i < n; i++)
			{
				char c = piece[i];
				if (c < 0x80 && high == '\0')
				{
					continue;
				}
				if (high != '\0')
				{
					if (char.IsLowSurrogate(c))
					{
						string pair = new string(new[] { high, c });
						high = '\0';
						if (!Holds(pair))
						{
							Note(offset + i - 1, pair);
						}
						continue;
					}
					Note(offset + i - 1, "\uFFFD");
					high = '\0';
				}
				if (char.IsHighSurrogate(c))
				{
					high = c;
				}
				else if (char.IsLowSurrogate(c))
				{
					Note(offset + i, "\uFFFD");
				}
				else if (c >= 0x80 && !Holds(c))
				{
					Note(offset + i, c.ToString());
				}
			}
			offset += n;
		}
		if (high != '\0')
		{
			Note(offset - 1, "\uFFFD");
		}
		return (count, at, what);

		void Note(int where, string one)
		{
			if (count++ == 0)
			{
				(at, what) = (where, one);
			}
		}
	}

	private bool Holds(char c) => _how switch { How.Table => Bytes.ContainsKey(c), How.Other => Holds(c.ToString()), _ => true };

	private bool Holds(string s)
	{
		if (_how == How.Table)
		{
			return false;   // (no code page of single bytes has letters beyond the first 65536)
		}
		if (_how != How.Other)
		{
			return true;
		}
		try
		{
			_encoding!.GetByteCount(s);
			return true;
		}
		catch (EncoderFallbackException)
		{
			return false;
		}
	}

	internal byte[] All(string text, byte[]? tail = null)
	{
		using MemoryStream m = new MemoryStream();
		Write(m, new StringReader(text), tail ?? Array.Empty<byte>());
		return m.ToArray();
	}
}
