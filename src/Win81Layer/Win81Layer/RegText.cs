#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Win81Layer;

// Values in words: the names of the types, the data as it is shown, and the same thing said to reg.exe and to PowerShell.
internal static class RegText
{
	internal static readonly (uint Type, string Name, string Word)[] Types =
	{
		(RegVal.Sz, "REG_SZ", "Text"), (RegVal.Expand, "REG_EXPAND_SZ", "Text with variables"), (RegVal.Multi, "REG_MULTI_SZ", "Several lines"),
		(RegVal.Dword, "REG_DWORD", "Number, 32 bits"), (RegVal.Qword, "REG_QWORD", "Number, 64 bits"), (RegVal.Binary, "REG_BINARY", "Bytes")
	};

	internal static string TypeName(uint type) => type switch
	{
		RegVal.None => "REG_NONE", RegVal.Sz => "REG_SZ", RegVal.Expand => "REG_EXPAND_SZ", RegVal.Binary => "REG_BINARY", RegVal.Dword => "REG_DWORD", RegVal.DwordBig => "REG_DWORD_BIG_ENDIAN",
		RegVal.Link => "REG_LINK", RegVal.Multi => "REG_MULTI_SZ", 8u => "REG_RESOURCE_LIST", 9u => "REG_FULL_RESOURCE_DESCRIPTOR", 10u => "REG_RESOURCE_REQUIREMENTS_LIST", RegVal.Qword => "REG_QWORD",
		_ => "0x" + type.ToString("x")
	};

	internal static bool IsText(uint type) => type is RegVal.Sz or RegVal.Expand or RegVal.Multi or RegVal.Link;

	// All characters that are there; half a character at the end counts as a whole one, as regedit has it.
	internal static string Chars(byte[] data)
	{
		if ((data.Length & 1) == 0)
		{
			return new string(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, char>(data));
		}
		byte[] even = new byte[data.Length + 1];
		data.CopyTo(even, 0);
		return new string(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, char>(even));
	}

	// A string up to its end.
	internal static string Str(byte[] data)
	{
		string s = Chars(data);
		int end = s.IndexOf('\0');
		return end < 0 ? s : s.Substring(0, end);
	}

	// The lines of a REG_MULTI_SZ, also of one that is not ended as it should be. Empty lines inside are kept.
	internal static List<string> Lines(byte[] data)
	{
		string s = Chars(data);
		if (s.EndsWith("\0\0", StringComparison.Ordinal))
		{
			s = s.Substring(0, s.Length - 2);
		}
		else if (s.EndsWith('\0'))
		{
			s = s.Substring(0, s.Length - 1);
		}
		return s.Length == 0 ? new List<string>() : s.Split('\0').ToList();
	}

	internal static ulong? Number(RegVal v) => v.Type switch
	{
		RegVal.Dword when v.Data.Length == 4 => BitConverter.ToUInt32(v.Data),
		RegVal.DwordBig when v.Data.Length == 4 => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(v.Data),
		RegVal.Qword when v.Data.Length == 8 => BitConverter.ToUInt64(v.Data),
		_ => null
	};

	internal static string Hex(ReadOnlySpan<byte> data, string between = " ")
	{
		StringBuilder b = new StringBuilder(data.Length * 3);
		for (int i = 0; i < data.Length; i++)
		{
			if (i > 0)
			{
				b.Append(between);
			}
			b.Append("0123456789abcdef"[data[i] >> 4]).Append("0123456789abcdef"[data[i] & 15]);
		}
		return b.ToString();
	}

	// Bytes as somebody writes or copies them: "01 02", "0x01,0x02", "0102", a piece of a .reg file. Null: these are none.
	internal static byte[]? Bytes(string s)
	{
		List<byte> all = new List<byte>();
		string t = s.Replace("0x", " ", StringComparison.OrdinalIgnoreCase).Replace("\\\r\n", "").Replace("\\\n", "");
		if (t.IndexOf(':') is int colon && colon >= 0 && t.StartsWith("hex", StringComparison.OrdinalIgnoreCase))
		{
			t = t.Substring(colon + 1);
		}
		foreach (string part in t.Split(new[] { ' ', ',', ';', '-', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
		{
			string p = part.Length == 1 ? "0" + part : part;
			if ((p.Length & 1) != 0)
			{
				return null;
			}
			for (int i = 0; i < p.Length; i += 2)
			{
				if (!byte.TryParse(p.AsSpan(i, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out byte one))
				{
					return null;
				}
				all.Add(one);
			}
		}
		return all.ToArray();
	}

	internal const string NoData = "(no data)";

	// What the list shows. Never longer than this, however much is stored. real: how much that is, when only its beginning is at hand.
	internal static string Show(RegVal? v, int most = 400, long real = 0L)
	{
		if (v == null)
		{
			return "";
		}
		switch (v.Type)
		{
		case RegVal.Sz or RegVal.Expand or RegVal.Link: return Cut(Str(v.Data), most);
		case RegVal.Multi: return Cut(string.Join("  |  ", Lines(v.Data)), most);
		case RegVal.Dword or RegVal.DwordBig or RegVal.Qword when Number(v) is ulong n: return "0x" + n.ToString(v.Type == RegVal.Qword ? "x16" : "x8") + "  (" + n + ")";
		default: return v.Data.Length == 0 ? NoData : Hex(v.Data.AsSpan(0, Math.Min(v.Data.Length, most / 3))) + (v.Data.Length > most / 3 ? " …  (" + Size(Math.Max(real, v.Data.Length)) + ")" : "");
		}
	}

	private static string Cut(string s, int most) => s.Length > most ? s.Substring(0, most) + "…" : s;

	internal static string Size(long bytes) => bytes < 1024L ? bytes + (bytes == 1L ? " byte" : " bytes") : bytes < 1048576L ? (bytes / 1024.0).ToString("0.#") + " KB" : (bytes / 1048576.0).ToString("0.#") + " MB";

	internal static string NameOf(string value) => value.Length == 0 ? "(Default)" : value;

	internal static string Many(long n, string one, string more) => n.ToString("N0") + " " + (n == 1 ? one : more);

	// A number as somebody types it, decimal or 0x.
	internal static ulong? Typed(string s, bool hex, bool wide = false)
	{
		s = s.Trim().Replace(" ", "");
		if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
		{
			(s, hex) = (s.Substring(2), true);
		}
		return hex ? ulong.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong h) ? h : null
			: ulong.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out ulong d) ? d
			: long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long m) ? !wide && m >= int.MinValue && m < 0L ? unchecked((uint)(int)m) : unchecked((ulong)m) : null;
	}

	// The same content in another type, as far as it can be said there.
	internal static RegVal As(RegVal v, uint type)
	{
		if (v.Type == type)
		{
			return v;
		}
		string text = v.Type == RegVal.Multi ? string.Join("\r\n", Lines(v.Data)) : IsText(v.Type) ? Str(v.Data) : Number(v) is ulong n ? n.ToString() : "";
		return type switch
		{
			RegVal.Sz or RegVal.Expand => RegVal.Of(v.Name, text.Replace("\r\n", " "), type),
			RegVal.Multi => RegVal.Of(v.Name, text.Length == 0 ? Array.Empty<string>() : text.Split("\r\n")),
			RegVal.Dword => RegVal.Of(v.Name, (uint)(Typed(text, false) ?? 0UL)),
			RegVal.Qword => RegVal.Of(v.Name, Typed(text, false, wide: true) ?? 0UL),
			_ => new RegVal(v.Name, type, v.Data)
		};
	}

	// ----- commands

	// One argument of a line for cmd.exe. First as the program wants it: in quotation marks, with \" for one inside and the strokes before
	// a quotation mark twice. Then as cmd wants it, which knows no \" and takes every quotation mark for the beginning or the end of a
	// quoted part: where the text has one itself, all signs that cmd knows get a ^ and it never sees a quoted part. The sign of percent is
	// written twice in a batch file; at the prompt it needs the ^ too, and that is only taken away outside of a quoted part.
	private static string Arg(string s, bool batch)
	{
		StringBuilder b = new StringBuilder("\"");
		int strokes = 0;
		foreach (char c in s)
		{
			if (c == '"')
			{
				b.Append('\\', strokes + 1);
			}
			strokes = c == '\\' ? strokes + 1 : 0;
			b.Append(c);
		}
		string arg = b.Append('\\', strokes).Append('"').ToString();
		if (s.Contains('"') || !batch && s.Contains('%'))
		{
			b.Clear();
			foreach (char c in arg)
			{
				b.Append(c is '"' or '&' or '|' or '<' or '>' or '^' or '(' or ')' || c == '%' && !batch ? "^" : "").Append(c);
			}
			arg = b.ToString();
		}
		return batch ? arg.Replace("%", "%%") : arg;
	}

	// Half of a pair of characters, which the registry takes and no command does: a script in UTF-8 and the clipboard both lose it.
	private static bool Half(string s)
	{
		for (int i = 0; i < s.Length; i++)
		{
			if (char.IsSurrogate(s[i]) && !(char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[++i])))
			{
				return true;
			}
		}
		return false;
	}

	// For the prompt, or for a batch file. Null: a line for cmd.exe cannot hold this.
	internal static string? RegExe(string path, RegVal? v, bool batch = false)
	{
		string key = Arg(RegKeys.Short(path), batch), text = v != null && IsText(v.Type) ? Chars(v.Data) : "", line;
		if (v == null)
		{
			// ("reg add" alone also writes an empty default value, over the one that may be there: so only when the key is missing, and without it afterwards)
			line = "reg query " + key + " >nul 2>nul || (reg add " + key + " /f && reg delete " + key + " /ve /f)";
		}
		else
		{
			string? data = v.Type switch
			{
				RegVal.Sz or RegVal.Expand when text.EndsWith('\0') && text.IndexOf('\0') == text.Length - 1 => "/d " + Arg(text.TrimEnd('\0'), batch),
				RegVal.Multi when text.EndsWith("\0\0", StringComparison.Ordinal) && Lines(v.Data) is var l && l.TrueForAll(x => x.Length > 0 && !x.Contains("\\0")) && l.Count > 0 => "/d " + Arg(string.Join("\\0", l), batch),
				RegVal.Dword or RegVal.Qword when Number(v) is ulong n => "/d " + (n < 10UL ? n.ToString() : "0x" + n.ToString("x")),
				RegVal.Binary when v.Data.Length > 0 => "/d " + Hex(v.Data, ""),   // (of REG_NONE it stores the letters it is given, not the bytes they stand for)
				_ => null
			};
			if (data == null)
			{
				return null;
			}
			line = "reg add " + key + " " + (v.Name.Length == 0 ? "/ve" : "/v " + Arg(v.Name, batch)) + " /t " + TypeName(v.Type) + " " + data + " /f";
		}
		// (cmd takes no line of more than 8191 letters, and a break ends it)
		return line.Length > 8000 || (v?.Name + text + path).AsSpan().IndexOfAny('\r', '\n') >= 0 || Half(line) ? null : line;
	}

	// A text as PowerShell reads it. It takes the quotation marks of printed books for its own, all of them.
	internal static string Ps(string s)
	{
		bool plain = s.AsSpan().IndexOfAny("\r\n\0") < 0;
		StringBuilder b = new StringBuilder(plain ? "'" : "\"");
		foreach (char c in s)
		{
			if (plain)
			{
				b.Append(c).Append(c is '\'' or (>= '\u2018' and <= '\u201B') ? c.ToString() : "");
			}
			else
			{
				b.Append(c is '`' or '$' or '"' or (>= '\u201C' and <= '\u201E') ? "`" + c : c switch { '\r' => "`r", '\n' => "`n", '\0' => "`0", _ => c.ToString() });
			}
		}
		return b.Append(plain ? '\'' : '"').ToString();
	}

	// A key with a / in its name, as .NET has it: its root, and the path below that. PowerShell's own commands would make two keys of such a
	// name, or find another one. Null: they can be used.
	internal static (string Root, string Sub)? Slashed(string path)
	{
		int cut = path.IndexOf('\\');
		return cut > 0 && path.Contains('/') && Array.Find(Nets, n => n.Root == path.Substring(0, cut)).Net is string net ? ("[Microsoft.Win32.Registry]::" + net, path.Substring(cut + 1)) : null;
	}

	internal static readonly (string Root, string Net)[] Nets = { ("HKEY_CLASSES_ROOT", "ClassesRoot"), ("HKEY_CURRENT_USER", "CurrentUser"), ("HKEY_LOCAL_MACHINE", "LocalMachine"), ("HKEY_USERS", "Users"), ("HKEY_CURRENT_CONFIG", "CurrentConfig") };

	// Makes the key when it is missing, then the value. Names that New-ItemProperty would take for a pattern go through .NET, and so does
	// all of a key with a / in its name. Null: what is stored there cannot be written exactly so from PowerShell.
	internal static string? PowerShell(string path, RegVal? v)
	{
		if (Half(path))
		{
			return null;
		}
		(string Root, string Sub)? slashed = Slashed(path);
		string key = slashed is var (root, sub) ? "[void]" + root + ".CreateSubKey(" + Ps(sub) + ")"
			: "$key = " + Ps("Registry::" + path) + "\r\nif (-not (Test-Path -LiteralPath $key)) { New-Item -Path $key -Force | Out-Null }";
		if (v == null)
		{
			return key;
		}
		// (.NET ends a text and a list of them itself, and takes only data that is of the type: anything else would become something else)
		List<string> lines = v.Type != RegVal.Multi ? new List<string>() : v.Data.Length == 4 && Lines(v.Data).Count == 0 ? new List<string> { "" } : Lines(v.Data);
		(string kind, string? data) = v.Type switch
		{
			RegVal.Sz or RegVal.Expand when RegVal.Of(v.Name, Str(v.Data), v.Type).Same(v) => (v.Type == RegVal.Sz ? "String" : "ExpandString", Ps(Str(v.Data))),
			RegVal.Multi when RegVal.Of(v.Name, lines).Same(v) => ("MultiString", "([string[]]@(" + string.Join(", ", lines.Select(Ps)) + "))"),
			RegVal.Dword when Number(v) is ulong n => ("DWord", n <= int.MaxValue ? n.ToString() : "0x" + n.ToString("x8")),
			RegVal.Qword when Number(v) is ulong n => ("QWord", n <= long.MaxValue ? n.ToString() : "0x" + n.ToString("x16")),
			RegVal.None or RegVal.Binary => (v.Type == RegVal.None ? "None" : "Binary", "([byte[]]@(" + string.Join(",", v.Data.Select(b => "0x" + b.ToString("x2"))) + "))"),
			_ => ("", null)
		};
		if (data == null || Half(v.Name + data))
		{
			return null;
		}
		bool plain = slashed == null && v.Name.Length > 0 && v.Name.AsSpan().IndexOfAny("*?[]`\\/") < 0 && !v.Name.Equals("(default)", StringComparison.OrdinalIgnoreCase) && v.Type != RegVal.None;
		return plain ? key + "\r\nNew-ItemProperty -LiteralPath $key -Name " + Ps(v.Name) + " -PropertyType " + kind + " -Value " + data + " -Force | Out-Null"
			: "[Microsoft.Win32.Registry]::SetValue(" + Ps(path) + ", " + Ps(v.Name) + ", " + data + ", '" + kind + "')";
	}
}
