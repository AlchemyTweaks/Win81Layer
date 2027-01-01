#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Win81Layer;

// .reg files: written exactly as reg.exe and regedit write them, and read as they read them.
internal static class RegFile
{
	private const string Head = "Windows Registry Editor Version 5.00\r\n\r\n";

	// The letters of a .reg file as they are, two bytes each, with the mark at the beginning. The registry also keeps halves of pairs, and
	// Windows writes them as they are; the coding of .NET puts another sign in their place.
	internal static readonly Encoding Plain = new Units();

	private sealed class Units : Encoding
	{
		public override byte[] GetPreamble() => new byte[] { 0xFF, 0xFE };

		public override int GetMaxByteCount(int chars) => chars * 2;

		public override int GetMaxCharCount(int bytes) => bytes / 2;

		public override int GetByteCount(char[] chars, int from, int count) => count * 2;

		public override int GetCharCount(byte[] bytes, int from, int count) => count / 2;

		public override int GetBytes(char[] chars, int from, int count, byte[] bytes, int to)
		{
			MemoryMarshal.AsBytes(chars.AsSpan(from, count)).CopyTo(bytes.AsSpan(to));
			return count * 2;
		}

		public override int GetChars(byte[] bytes, int from, int count, char[] chars, int to)
		{
			bytes.AsSpan(from, count & ~1).CopyTo(MemoryMarshal.AsBytes(chars.AsSpan(to)));
			return count / 2;
		}
	}

	// Written beside its place first, so that the file is there as a whole or not at all. Returns the error, 0: done.
	private static int Whole(string to, Encoding how, CancellationToken stop, Func<StreamWriter, int> write)
	{
		string part = to + ".part";
		bool done = false;
		try
		{
			int error;
			using (StreamWriter w = new StreamWriter(new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16), how))
			{
				error = write(w);
				w.Flush();
				((FileStream)w.BaseStream).Flush(true);
			}
			if (error == 0 && !stop.IsCancellationRequested)
			{
				File.Move(part, to, overwrite: true);
				done = true;
			}
			return error;
		}
		finally
		{
			if (!done)
			{
				try { File.Delete(part); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Logger.Log("Reg: " + ex.Message); }
			}
		}
	}

	// Everything below a key, as a file. What could not be read is named.
	internal static int Export(string path, string to, List<string> unread, CancellationToken stop = default) => Whole(to, Plain, stop, w =>
	{
		w.Write(Head);
		return Key(w, path, unread, stop, 0);
	});

	// The same as commands: a script for PowerShell, or lines for reg.exe in a batch file. What neither of them can say exactly is told.
	internal static int Script(string path, string to, bool powerShell, List<RegVal>? only, List<string> unread, out int left, CancellationToken stop = default)
	{
		int missed = 0;
		int e = Whole(to, new UTF8Encoding(powerShell), stop, w => Script(path, w, powerShell, only, unread, out missed, stop));
		left = missed;
		return e;
	}

	internal static int Script(string path, TextWriter w, bool powerShell, List<RegVal>? only, List<string> unread, out int left, CancellationToken stop = default)
	{
		int missed = 0;
		static string Said(string s) => string.Concat(s.Select(c => c is '\r' or '\n' or '%' ? ' ' : c));
		void Put(string at, List<RegVal> values)
		{
			if (powerShell)
			{
				string? head = RegText.PowerShell(at, null);
				w.Write("\r\n" + (head ?? "# left out with all its values, it does not fit into a command: " + Said(at)) + "\r\n");
				missed += head == null ? values.Count + 1 : 0;
				foreach (RegVal v in head == null ? new List<RegVal>() : values)
				{
					string? one = RegText.PowerShell(at, v);
					missed += one == null ? 1 : 0;
					w.Write((one == null ? "# left out, it does not fit into a command: " + Said(RegText.NameOf(v.Name)) : one.StartsWith(head!, StringComparison.Ordinal) ? one.Substring(head!.Length).TrimStart('\r', '\n') : one) + "\r\n");
				}
				return;
			}
			foreach (RegVal? v in values.Count == 0 ? new List<RegVal?> { null } : values)   // (a key with values is made with the first of them)
			{
				string? line = RegText.RegExe(at, v, batch: true);
				missed += line == null ? 1 : 0;
				w.Write(line != null ? line + " >nul\r\n" : "rem left out, it does not fit into a command: " + Said(v == null ? at : RegText.NameOf(v.Name)) + "\r\n");
			}
		}
		int Walk(string at, int depth)
		{
			List<RegVal> values = RegKeys.Values(at, out int error, stop);
			if (error != 0)
			{
				unread.Add(at);
				return error;
			}
			Put(at, values);
			foreach (string name in depth < 512 ? RegKeys.Names(at, out _, stop, sorted: false) : new List<string>())
			{
				if (!stop.IsCancellationRequested)
				{
					Walk(at + "\\" + name, depth + 1);
				}
			}
			return 0;
		}
		w.Write(powerShell ? "# " + Said(path) + "\r\n" : "@echo off\r\nchcp 65001 >nul\r\n");
		if (only == null)
		{
			int e = Walk(path, 0);
			left = missed;
			return e;
		}
		Put(path, only);
		left = missed;
		return 0;
	}

	private static int Key(TextWriter w, string path, List<string> unread, CancellationToken stop, int depth)
	{
		List<RegVal> values = RegKeys.Values(path, out int error, stop);
		if (error != 0)
		{
			unread.Add(path);
			return error;
		}
		w.Write("[" + path + "]\r\n");
		foreach (RegVal v in values)
		{
			w.Write(Line(v));
		}
		w.Write("\r\n");
		if (depth < 512)
		{
			foreach (string name in RegKeys.Names(path, out _, stop, sorted: false))   // (in the order Windows has them, as in its own files)
			{
				if (!stop.IsCancellationRequested)
				{
					Key(w, path + "\\" + name, unread, stop, depth + 1);
				}
			}
		}
		return 0;
	}

	// The same of what is held in memory.
	internal static string Text(string path, RegBranch b)
	{
		StringBuilder s = new StringBuilder(Head);
		Add(s, path, b);
		return s.ToString();
	}

	private static void Add(StringBuilder s, string path, RegBranch b)
	{
		s.Append('[').Append(path).Append("]\r\n");
		foreach (RegVal v in b.Values)
		{
			s.Append(Line(v));
		}
		s.Append("\r\n");
		foreach (RegBranch sub in b.Subs)
		{
			Add(s, path + "\\" + sub.Name, sub);
		}
	}

	private static string Quoted(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\r\n") + "\"";

	internal static string Line(RegVal v)
	{
		string name = v.Name.Length == 0 ? "@" : Quoted(v.Name);
		if (v.Type == RegVal.Sz)
		{
			return name + "=" + Quoted(RegText.Str(v.Data)) + "\r\n";
		}
		if (v.Type == RegVal.Dword && v.Data.Length == 4)
		{
			return name + "=dword:" + BitConverter.ToUInt32(v.Data).ToString("x8") + "\r\n";
		}
		StringBuilder b = new StringBuilder(name).Append(v.Type == RegVal.Binary ? "=hex:" : "=hex(" + v.Type.ToString("x") + "):");
		int column = b.Length;
		for (int i = 0; i < v.Data.Length; i++)
		{
			b.Append("0123456789abcdef"[v.Data[i] >> 4]).Append("0123456789abcdef"[v.Data[i] & 15]);
			if (i < v.Data.Length - 1)
			{
				b.Append(',');
				column += 3;
				if (column > 76)
				{
					b.Append("\\\r\n  ");
					column = 2;
				}
			}
		}
		return b.Append("\r\n").ToString();
	}

	// ----- reading

	// One line that asks for something: a key that is to be there, a key that is to go, a value, a value that is to go.
	internal sealed record Wish(string Path, bool Away, string? Name, RegVal? Value);

	internal sealed class Read_
	{
		internal readonly List<Wish> Wishes = new List<Wish>();

		internal readonly List<string> Odd = new List<string>();   // lines that say nothing we know, with their numbers

		internal bool IsReg;
	}

	// What is to be there, as branches: one for each key that is named and does not lie below another one that is.
	internal static List<(string Path, RegBranch Is)> Places(Read_ r)
	{
		List<Wish> all = r.Wishes.Where(w => !w.Away).ToList();
		HashSet<string> named = all.Select(w => w.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
		Dictionary<string, RegBranch> by = new Dictionary<string, RegBranch>(StringComparer.OrdinalIgnoreCase);
		List<(string, RegBranch)> places = new List<(string, RegBranch)>();
		foreach (Wish w in all)
		{
			string top = w.Path;
			for (string p = RegKeys.ParentOf(top); p.Length > 0; p = RegKeys.ParentOf(p))
			{
				top = named.Contains(p) ? p : top;
			}
			if (!by.TryGetValue(top, out RegBranch? b))
			{
				places.Add((top, by[top] = b = new RegBranch(RegKeys.NameOf(top))));
			}
			foreach (string part in w.Path.Substring(top.Length).Split('\\', StringSplitOptions.RemoveEmptyEntries))
			{
				RegBranch? sub = b.Sub(part);
				if (sub == null)
				{
					b.Subs.Add(sub = new RegBranch(part));
				}
				b = sub;
			}
			if (w.Value != null)
			{
				b.Put(w.Value);
			}
		}
		return places;
	}

	internal static Read_ Load(string file) => Parse(Decode(File.ReadAllBytes(file)));

	internal static string Decode(byte[] all)
	{
		if (all.Length >= 2 && all[0] == 0xFF && all[1] == 0xFE)
		{
			return new string(MemoryMarshal.Cast<byte, char>(all.AsSpan(2)));
		}
		if (all.Length >= 2 && all[0] == 0xFE && all[1] == 0xFF)
		{
			char[] turned = MemoryMarshal.Cast<byte, char>(all.AsSpan(2)).ToArray();
			for (int i = 0; i < turned.Length; i++)
			{
				turned[i] = (char)System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(turned[i]);
			}
			return new string(turned);
		}
		if (all.Length >= 3 && all[0] == 0xEF && all[1] == 0xBB && all[2] == 0xBF)
		{
			return Encoding.UTF8.GetString(all, 3, all.Length - 3);
		}
		if (all.Length >= 4 && all[1] == 0 && all[3] == 0)
		{
			return new string(MemoryMarshal.Cast<byte, char>(all));
		}
		try
		{
			return new UTF8Encoding(false, true).GetString(all);
		}
		catch (DecoderFallbackException)
		{
			// (regedit takes such a file in the code page for programs without Unicode: 0 is that one)
			Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
			return Encoding.GetEncoding(0).GetString(all);
		}
	}

	internal static Read_ Parse(string text)
	{
		Read_ r = new Read_();
		int at = 0, line = 0;
		string? key = null;
		bool old = false;
		while (at < text.Length)
		{
			line++;
			int end = text.IndexOf('\n', at);
			end = end < 0 ? text.Length : end;
			string s = text.Substring(at, end - at).Trim();
			if (s.Length == 0 || s[0] == ';')
			{
				at = end + 1;
				continue;
			}
			if (!r.IsReg)
			{
				old = s.StartsWith("REGEDIT4", StringComparison.OrdinalIgnoreCase);
				r.IsReg = old || s.StartsWith("Windows Registry Editor Version", StringComparison.OrdinalIgnoreCase);
				if (!r.IsReg)
				{
					return r;
				}
				at = end + 1;
				continue;
			}
			if (s[0] == '[')
			{
				int close = s.LastIndexOf(']');
				bool away = s.StartsWith("[-", StringComparison.Ordinal);
				key = close > 0 && RegKeys.Parse(s.Substring(0, close + 1)) is ({ Length: > 0 } path, _) ? path : null;
				if (key == null)
				{
					r.Odd.Add(line + ": " + s);
				}
				else
				{
					r.Wishes.Add(new Wish(key, away, null, null));
					key = away ? null : key;
				}
				at = end + 1;
				continue;
			}
			// a value, which can go on over several lines
			int from = at, began = line;
			while (from < text.Length && char.IsWhiteSpace(text[from]))
			{
				from++;
			}
			int p = from;
			string? name = null;
			if (text[p] == '@')
			{
				(name, p) = ("", p + 1);
			}
			else if (text[p] == '"')
			{
				name = String(text, ref p, old);
			}
			while (p < text.Length && text[p] is ' ' or '\t')
			{
				p++;
			}
			RegVal? v = null;
			bool gone = false, good = name != null && p < text.Length && text[p] == '=';
			if (good)
			{
				p++;
				while (p < text.Length && text[p] is ' ' or '\t')
				{
					p++;
				}
				if (p < text.Length && text[p] == '"')
				{
					string? data = String(text, ref p, old);
					v = data == null ? null : RegVal.Of(name!, data);
				}
				else if (p < text.Length && text[p] == '-')
				{
					(gone, p) = (true, p + 1);
				}
				else
				{
					v = Number(text, ref p, name!, old);
				}
				good = v != null || gone;
			}
			if (!good)
			{
				r.Odd.Add(began + ": " + s);
				at = end + 1;
				continue;
			}
			if (key != null)
			{
				r.Wishes.Add(new Wish(key, gone, name, v));
			}
			end = text.IndexOf('\n', Math.Min(p, text.Length));
			end = end < 0 ? text.Length : end;
			for (int i = at; i < end; i++)
			{
				line += text[i] == '\n' ? 1 : 0;
			}
			at = end + 1;
		}
		return r;
	}

	// A string in quotation marks; p ends behind it. Line ends inside belong to it.
	private static string? String(string text, ref int p, bool old)
	{
		StringBuilder b = new StringBuilder();
		for (int i = p + 1; i < text.Length; i++)
		{
			char c = text[i];
			if (c == '"')
			{
				p = i + 1;
				return b.ToString();
			}
			if (c == '\\' && i + 1 < text.Length)
			{
				c = text[++i];
				b.Append(c switch { 'n' => "\n", 'r' => "\r", '0' => "\0", '\\' => "\\", '"' => "\"", _ => c.ToString() });
				continue;
			}
			if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
			{
				continue;   // (Windows writes the end of a line as two characters in the file, and reads them as one)
			}
			b.Append(c);
		}
		return null;
	}

	private static RegVal? Number(string text, ref int p, string name, bool old)
	{
		if (string.Compare(text, p, "dword:", 0, 6, StringComparison.OrdinalIgnoreCase) == 0)
		{
			int i = p + 6, from = i;
			while (i < text.Length && Uri.IsHexDigit(text[i]))
			{
				i++;
			}
			p = i;
			return uint.TryParse(text.AsSpan(from, i - from), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint n) ? RegVal.Of(name, n) : null;
		}
		if (string.Compare(text, p, "hex", 0, 3, StringComparison.OrdinalIgnoreCase) != 0)
		{
			return null;
		}
		int at = p + 3;
		uint type = RegVal.Binary;
		if (at < text.Length && text[at] == '(')
		{
			int close = text.IndexOf(')', at);
			if (close < 0 || !uint.TryParse(text.AsSpan(at + 1, close - at - 1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out type))
			{
				return null;
			}
			at = close + 1;
		}
		if (at >= text.Length || text[at] != ':')
		{
			return null;
		}
		List<byte> data = new List<byte>();
		int have = -1;
		for (at++; at < text.Length; at++)
		{
			char c = text[at];
			if (Uri.IsHexDigit(c))
			{
				int digit = Convert.ToInt32(c.ToString(), 16);
				if (have >= 0)
				{
					data.Add((byte)(have * 16 + digit));
				}
				have = have >= 0 ? -1 : digit;
			}
			else if (c is ',' or ' ' or '\t')
			{
				if (have >= 0)
				{
					data.Add((byte)have);   // ("1," is one byte too)
					have = -1;
				}
			}
			else if (c == '\\')
			{
				// on the next line; a remark may stand behind the stroke
				int next = text.IndexOf('\n', at);
				if (next < 0)
				{
					at = text.Length;
					break;
				}
				at = next;
			}
			else
			{
				break;
			}
		}
		if (have >= 0)
		{
			data.Add((byte)have);
		}
		p = Math.Min(at, text.Length);
		byte[] all = data.ToArray();
		if (old && type is RegVal.Expand or RegVal.Multi && old)
		{
			Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);   // (version 4 has the letters of these in one byte each)
			all = Encoding.Unicode.GetBytes(Encoding.GetEncoding(0).GetString(all));
		}
		return new RegVal(name, type, all);
	}
}
