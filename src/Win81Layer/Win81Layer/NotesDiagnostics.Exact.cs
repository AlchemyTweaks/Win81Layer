#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows.Input;
using System.Xml;
using System.Xml.Linq;

namespace Win81Layer;

// No act may change what a text means: what it asks for before is what it asks for afterwards, or the act says what it left out. All
// of it in memory: nothing is written and nothing is run.
internal static partial class NotesDiagnostics
{
	private static readonly string[] Odd =
	{
		"", " ", "a", "a ", " a", "\"", "a\"b", "\"a\"", "a\\", "a\\\\", "\\\"", "\"a b\\\"", "C:\\new\\table", "100%", "%PATH%", "%%", "%%a", "50% of 20%", "^", "a^", "^&|<>", "a & b", "a&b|c>d", "!x!", "$x", "${x}", "$(Get-Date)", "`", "`n", "it's", "''", "'", "\u2018a\u2019", "\u201Cx\u201D", "\u201Aa\u201B", "\u00A0a\u00A0",
		"a\tb", "a\nb", "a\r\nb", "a\rb", "\r\n", "\n", "one\r\n\r\ntwo", "$a\nb\u201C", "; no remark", "# x", "x ; y", "καλημέρα", "\U0001F600", "\uD83D", "-", "-x", "/f", "/v", "@", "@=", "[x]", "]", "[-x]", "dword:1", "0", "007", "0x10", "1e400", "9007199254740993", "{0}", "a,b", "(x)", "a\\0b", "REM x", "a)b"
	};

	private static void Exact(AppsDiagnostics.Test t)
	{
		ExactReg(t);
		ExactCommands(t);
		ExactJson(t);
		ExactXml(t);
		ExactTables(t);
		ExactLetters(t);
		ExactScripts(t);
		ExactWindow(t);
	}

	private static string Seen(string? s) => (s ?? "(null)").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");

	// ----- registry files

	private static string Raw(string name, uint type, byte[] data) => Called(name) + "=hex(" + type.ToString("x") + "):" + string.Join(",", data.Select(b => b.ToString("x2")));

	private static string Called(string name) => name.Length == 0 ? "@" : "\"" + name.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

	// What a registry file asks for. (A key that is named twice in a row, or only to hold what follows, is no other wish.)
	private static List<string> Asks(string? s)
	{
		List<string> all = new List<string>();
		string? key = null;
		foreach (RegFile.Wish w in s == null ? new List<RegFile.Wish>() : RegFile.Parse(s).Wishes)
		{
			if (w.Name == null && !w.Away && w.Path == key)
			{
				continue;
			}
			key = w.Away && w.Name == null ? null : w.Path;
			all.Add($"{w.Path}|{w.Away}|{w.Name}|{w.Value?.Type}|{(w.Value == null ? "" : Convert.ToHexString(w.Value.Data))}");
		}
		return all;
	}

	// How many of a are missing in b, which may hold nothing else and nothing in another order. -1: it does.
	private static int Missing(List<string> a, List<string> b)
	{
		int k = 0;
		foreach (string x in a)
		{
			k += k < b.Count && b[k] == x ? 1 : 0;
		}
		return k == b.Count ? a.Count - k : -1;
	}

	// One file, tidied, and as commands and back.
	private static void There(string file, string what, List<string> bad, ref int told, List<string>? which = null)
	{
		List<string> asks = Asks(file);
		foreach (string end in new[] { "\r\n", "\n" })
		{
			string same = file.Replace("\r\n", end);
			NotesMade tidy = NotesReg.Tidy(same);
			if (tidy.Text == null || !Asks(NotesEnds.Made(tidy.Text, NotesEnding.Crlf)).SequenceEqual(Asks(same)) || !Asks(tidy.Text).SequenceEqual(Asks(same)))
			{
				bad.Add("tidy of " + what + ": " + (tidy.Text ?? tidy.Word));
			}
		}
		foreach ((string form, Func<string, NotesMade> there, Func<string, NotesMade> back) in new (string, Func<string, NotesMade>, Func<string, NotesMade>)[] { ("cmd", NotesReg.ToBatch, NotesReg.FromBatch), ("ps", NotesReg.ToPowerShell, NotesReg.FromPowerShell) })
		{
			NotesMade made = there(file);
			if (made.Text == null)
			{
				bad.Add(form + " of " + what + ": " + made.Word);
				continue;
			}
			NotesMade again = back(NotesEnds.Made(made.Text, NotesEnding.Crlf));
			int missing = Missing(asks, Asks(again.Text));
			if (missing != 0)
			{
				told++;
				which?.Add(form + " " + what);
			}
			if (missing < 0 || missing > 0 && string.IsNullOrEmpty(made.Word))
			{
				bad.Add(form + " of " + what + ": (" + made.Word + ") " + made.Text + " BACK " + (again.Text ?? again.Word));
			}
		}
	}

	private static void ExactReg(AppsDiagnostics.Test t)
	{
		const string key = "HKEY_CURRENT_USER\\Software\\T";
		List<string> bad = new List<string>(), left = new List<string>(), all = new List<string>();
		int told = 0, n = 0;
		void One(string line, string what, string at = key, bool keep = true)
		{
			n++;
			There($"{NotesReg.Head}\r\n\r\n[{at}]\r\n{line}\r\n", what, bad, ref told, left);
			if (keep)
			{
				all.Add(line);
			}
		}
		foreach (string s in Odd)
		{
			byte[] data = RegVal.Of("", s).Data;
			One(Raw("v", RegVal.Sz, data), "text " + s);
			One(Raw("v", RegVal.Expand, data), "expand " + s);
			if (s.Length > 0 && s.AsSpan().IndexOfAny('\r', '\n') < 0)
			{
				One(Called(s) + "=dword:00000001", "name " + s);
				One(Called(s) + "=-", "gone " + s);
			}
			if (!s.Contains('\r'))
			{
				One("\"v\"=" + Called("x" + s).Replace("\n", "\r\n"), "plain text " + s);
			}
		}
		foreach (string[] l in new[] { Array.Empty<string>(), new[] { "a" }, new[] { "a", "b" }, new[] { "a b", "%x%", "it's", "\"q\"", "a\\", "$y", "^" }, new[] { "" }, new[] { "a", "", "b" }, new[] { "a\\0b", "c" }, new[] { "a\nb" }, new[] { "ελληνικά" } })
		{
			One(Raw("v", RegVal.Multi, RegVal.Of("", l).Data), "lines " + string.Join("/", l));
		}
		foreach ((uint type, string hex) in new (uint, string)[]
		{
			(1, ""), (1, "61"), (1, "6100"), (1, "610000"), (1, "610000006200"), (1, "6100000062000000"), (1, "6100000000000000"), (1, "00000000"), (2, ""), (2, "2500"), (2, "2500000000000000"), (7, ""), (7, "0000"), (7, "00000000"), (7, "61000000"), (7, "6100"), (7, "610000006200000000000000"), (7, "6100000000006200000000"),
			(4, ""), (4, "01"), (4, "01000000"), (4, "0100000000"), (5, "00000001"), (6, "61000000"), (8, "0102"), (0xb, "0100000000000000"), (0xb, "01"), (0xb, ""), (0, ""), (0, "01"), (0, "3000310000"), (3, ""), (3, "0a"), (0x12345, "0102")
		})
		{
			One(Raw("v", type, Convert.FromHexString(hex)), $"hex({type:x}) {hex}");
		}
		foreach (ulong q in new[] { 0UL, 9UL, 10UL, 0x7FFFFFFFUL, 0x80000000UL, 0xFFFFFFFFUL, 9007199254740993UL, (ulong)long.MaxValue, 0x8000000000000000UL, ulong.MaxValue })
		{
			One(Raw("v", RegVal.Qword, BitConverter.GetBytes(q)), "qword " + q);
			One("\"v\"=dword:" + ((uint)q).ToString("x8"), "dword " + q);
		}
		One("@=\"\"", "default");
		One("@=-", "no default");
		One("", "nothing");
		foreach (string k in new[] { "a/b", "]", "[1]", "*", "a b", "100%", "%x%", "it's", "$x", "κλειδί", "a^b", "a&b", "x;y", "a`b", "\u2018q\u2019", "\u201Aq", "\u201Cq\u201D", "a\"b", "a ", "{0-1}", "-x", "!x!", "a]b", "?", "a\\b/c", "#x", "(Default)", "." })
		{
			foreach (string line in new[] { "", "\"v\"=\"x\"", "\"v\"=-", "@=-", "\"a/b\"=dword:00000001", "\"a/b\"=-", "\"*\"=-" })
			{
				One(line, "key " + k + " with " + line, key + "\\" + k, keep: false);
			}
			n++;
			There($"{NotesReg.Head}\r\n\r\n[-{key}\\{k}]\r\n", "no key " + k, bad, ref told, left);
			There($"{NotesReg.Head}\r\n\r\n[{key}\\other]\r\n\"a\"=\"b\"\r\n\r\n[{key}\\{k}]\r\n\"v\"=-\r\n", "after another key, " + k, bad, ref told, left);
		}
		There($"{NotesReg.Head}\r\n\r\n[HKEY_CURRENT_USER]\r\n\"v\"=\"x\"\r\n\r\n[HKEY_CLASSES_ROOT\\*\\shell]\r\n@=\"\"\r\n", "a root, and *", bad, ref told, left);
		t.Check("exact: a value alone, tidied and as commands and back", bad.Count == 0, Seen($"{bad.Count} of {n}: " + string.Join("; ", bad.Take(12))));
		t.Note(Seen($"     {n} values and keys; {told} times a command could not say it, and that is told: " + string.Join(", ", left)));
		// all of them in one, and in any order
		bad.Clear();
		told = 0;
		Random rnd = new Random(11);
		for (int i = 0; i < 400; i++)
		{
			StringBuilder b = new StringBuilder(NotesReg.Head + "\r\n\r\n");
			for (int k = rnd.Next(1, 5); k > 0; k--)
			{
				b.Append(rnd.Next(5) == 0 ? "[-" : "[").Append(key).Append('\\').Append("ab/c*"[rnd.Next(5)]).Append("]\r\n");
				for (int v = rnd.Next(0, 5); v > 0; v--)
				{
					b.Append(rnd.Next(8) == 0 ? "; & calc.exe ^\r\n" : "").Append(all[rnd.Next(all.Count)]).Append(rnd.Next(6) == 0 ? " ; a remark\r\n" : "\r\n").Append(rnd.Next(6) == 0 ? "\r\n" : "");
				}
				b.Append("\r\n");
			}
			There(b.ToString(), "file " + i, bad, ref told);
		}
		t.Check("exact: 400 files of them", bad.Count == 0, Seen($"{bad.Count}: " + string.Join("; ", bad.Take(3))));
		t.Note($"     ({told} of 800 with a line that could not be said)");

		// what has a mistake in it stays as it is written, or is put right and told
		bad.Clear();
		foreach ((string line, bool same, string word) in new[]
		{
			("\"Data\"=hex:01,02,\\", true, "mistake"), ("\"Data\"=hex:01,02,\\\n\n\"z\"=dword:00000001", true, "mistake"), ("\"P\"=\"C:\\new\"", true, "mistake"), ("\"a\\nb\"=dword:00000001", true, "mistake"), ("\"v\"=dword:0x10", true, "mistake"), ("\"v\"=dword: 1", true, "mistake"), ("\"v\"=dword:123456789", true, "mistake"),
			("HKEY_CURRENT_USER\\Software\\U", true, "mistake"), ("[HKEY_CURRENT_USER\\Software\\U] x", true, "mistake"), ("[HKXX\\U]", true, "mistake"), ("\u201Cv\u201D=\"x\"", false, "web page"), ("\"v\"\u00A0=\u00A0\"x\"", false, "web page"), ("[HKCU\\Software\\U]", false, "whole name")
		})
		{
			string file = $"{NotesReg.Head}\n\n[{key}]\n\"first\"=dword:00000001\n{line}\n";
			NotesMade m = NotesReg.Tidy(file);
			if (m.Text == null ? !same : m.Text.Contains("\n" + line + "\n", StringComparison.Ordinal) != same || !(m.Word ?? "").Contains(word, StringComparison.Ordinal) || same && !Asks(m.Text).SequenceEqual(Asks(file)))
			{
				bad.Add(line + " -> " + m.Word + " " + m.Text);
			}
			// (and no command comes of it but the one for the value above)
			foreach (NotesMade c in new[] { NotesReg.ToBatch(file), NotesReg.ToPowerShell(file) })
			{
				int acts = c.Text!.Split('\n').Count(l => l.StartsWith("reg ", StringComparison.Ordinal) || l.StartsWith("New-ItemProperty", StringComparison.Ordinal) || l.StartsWith("Remove", StringComparison.Ordinal) || l.StartsWith("[Micro", StringComparison.Ordinal));
				if (same && (acts != (line.Contains("\"z\"", StringComparison.Ordinal) ? 2 : 1) || string.IsNullOrEmpty(c.Word)))
				{
					bad.Add("commands of " + line + ": " + c.Word + " " + c.Text);
				}
			}
		}
		t.Check("exact: a line with a mistake is left, and it is said", bad.Count == 0, Seen(string.Join("; ", bad)));
		string lost = $"{NotesReg.Head}\n\n[{key}]\n\"a\"=dword:00000001\n[HKXX\\U]\n\"bb\"=dword:00000002\n";
		t.Check("exact: what stands below a broken key goes nowhere else", NotesReg.ToBatch(lost).Text!.Split('\n').Concat(NotesReg.ToPowerShell(lost).Text!.Split('\n')).All(l => !l.Contains("bb", StringComparison.Ordinal) || l.StartsWith("REM ", StringComparison.Ordinal) || l.StartsWith('#')), Seen(NotesReg.ToBatch(lost).Text + NotesReg.ToPowerShell(lost).Text));
		const string multi = "\"Data\"=hex:01,02,\\\n  03,04\n\"t\"=\"one\ntwo\"\n\"z\"=dword:00000001\n";
		(int, int)[] wide = { NotesReg.Whole(multi, 0, 18), NotesReg.Whole(multi, 19, 26), NotesReg.Whole(multi, 36, 40), NotesReg.Whole(multi, 41, 59) };
		t.Check("exact: a selection is widened to whole values", multi.Substring(wide[0].Item1, wide[0].Item2 - wide[0].Item1) == "\"Data\"=hex:01,02,\\\n  03,04" && wide[1] == wide[0] && multi.Substring(wide[2].Item1, wide[2].Item2 - wide[2].Item1) == "\"t\"=\"one\ntwo\"" && multi.Substring(wide[3].Item1, wide[3].Item2 - wide[3].Item1).TrimEnd() == "\"z\"=dword:00000001", string.Join(" ", wide));
		string calc = NotesReg.ToBatch($"{NotesReg.Head}\n; & calc.exe\n; one^\n; 100% of it\n[{key}]\n@=\"x\" ; | more\n").Text!;
		t.Check("exact: a remark stays one", calc.Contains("REM - & calc.exe\n", StringComparison.Ordinal) && calc.Contains("REM - one^\n", StringComparison.Ordinal) && calc.Contains("REM 100%% of it\n", StringComparison.Ordinal) && !calc.Split('\n').Any(l => l.StartsWith("REM &", StringComparison.Ordinal) || l.StartsWith("REM |", StringComparison.Ordinal)) && N(NotesReg.FromBatch(calc).Text).Contains("; & calc.exe\n; one^\n; 100% of it\n", StringComparison.Ordinal), Seen(calc + N(NotesReg.FromBatch(calc).Text)));
		t.Check("exact: a key for which nothing is set keeps its default value", N(NotesReg.ToBatch("[HKCR\\txtfile]\n\"NeverShowExt\"=-\n").Text).Contains(" >nul 2>nul || (reg add ", StringComparison.Ordinal));
	}

	// Commands as they can be written by anybody: what they ask for, or null for "not understood".
	private static void ExactCommands(AppsDiagnostics.Test t)
	{
		const string k = "HKCU\\Software\\T", full = "HKEY_CURRENT_USER\\Software\\T", p = "'HKCU:\\Software\\T'";
		List<string> bad = new List<string>();
		void Is(Func<string, NotesMade> from, string line, string? wanted)
		{
			NotesMade m = from(line);
			List<string> asks = Asks(m.Text), wish = wanted == null ? new List<string>() : Asks(NotesReg.Head + "\n\n[" + full + "]\n" + wanted + "\n");
			bool odd = m.Text == null || m.Text.Contains("not understood", StringComparison.Ordinal);
			// (of several commands the good ones are taken over: then only the last one counts)
			if (wanted == null ? !odd || asks.Exists(a => a.Contains("|a|", StringComparison.Ordinal)) : odd || !asks.SequenceEqual(wish))
			{
				bad.Add(line + " -> " + (m.Text ?? m.Word ?? "").Replace(NotesReg.Head, ""));
			}
		}
		foreach ((string line, string? wanted) in new (string, string?)[]
		{
			("reg add " + k + " /f", "@=\"\""), ("reg query \"" + k + "\" >nul 2>nul || (reg add \"" + k + "\" /f && reg delete \"" + k + "\" /ve /f)", ""), ("reg add " + k + " /v a /d x", "\"a\"=\"x\""), ("reg add " + k + " /v a /f", "\"a\"=\"\""), ("reg add " + k + " /v \"\" /d x /f", "@=\"x\""),
			("reg add " + k + " /v \"%NAME%\" /t REG_DWORD /d 1 /f", null), ("reg delete " + k + " /v %NAME% /f", null), ("reg add " + k + " /v a /d %1 /f", null), ("reg add " + k + "\\%X% /v a /d 1 /f", null), ("reg add " + k + " /v a /d 50% /f", null), ("reg add " + k + " /v \"100%%\" /d \"%%x%%\" /f", "\"100%\"=\"%x%\""),
			("reg add " + k + " /v a /t REG_DWORD /d 010 /f", "\"a\"=dword:0000000a"), ("reg add " + k + " /v a /t REG_DWORD /d 0X1f /f", "\"a\"=dword:0000001f"), ("reg add " + k + " /v a /t REG_DWORD /d -1 /f", null), ("reg add " + k + " /v a /t REG_DWORD /d 4294967296 /f", null), ("reg add " + k + " /v a /t REG_DWORD /f", null), ("reg add " + k + " /v a /t reg_dword /d 5 /f", "\"a\"=dword:00000005"), ("reg add " + k + " /v a /t REG_DWORD /d \"1 000\" /f", null),
			("reg add " + k + " /v a /t REG_QWORD /d 18446744073709551615 /f", "\"a\"=hex(b):ff,ff,ff,ff,ff,ff,ff,ff"), ("reg add " + k + " /v a /t REG_QWORD /d 9007199254740993 /f", "\"a\"=hex(b):01,00,00,00,00,00,20,00"), ("reg add " + k + " /v a /t REG_QWORD /f", "\"a\"=hex(b):00,00,00,00,00,00,00,00"), ("reg add " + k + " /v a /t REG_DWORD_BIG_ENDIAN /d 1 /f", null),
			("reg add " + k + " /v a /t REG_BINARY /d abc /f", "\"a\"=hex:0a,bc"), ("reg add " + k + " /v a /t REG_BINARY /d \"01 02\" /f", null), ("reg add " + k + " /v a /t REG_NONE /d 01 /f", "\"a\"=hex(0):30,00,31,00,00,00"), ("reg add " + k + " /v a /t REG_NONE /f", "\"a\"=hex(0):00,00"),
			("reg add " + k + " /v a /t REG_MULTI_SZ /d a\\0b /f", "\"a\"=hex(7):61,00,00,00,62,00,00,00,00,00"), ("reg add " + k + " /v a /t REG_MULTI_SZ /d a\\0\\0b /f", null), ("reg add " + k + " /v a /t REG_MULTI_SZ /s ; /d a;b /f", "\"a\"=hex(7):61,00,00,00,62,00,00,00,00,00"), ("reg add " + k + " /v a /d a\\0b /f", "\"a\"=\"a\\\\0b\""),
			("reg add " + k + " /va /f", null), ("reg delete " + k + " /va /f", null), ("reg delete " + k + " /ve /f", "@=-"), ("reg add " + k + " /v (Default) /d x /f", "\"(Default)\"=\"x\""), ("reg add " + k + " /v a /d \"it \\\"is\\\" so\" /f", "\"a\"=\"it \\\"is\\\" so\""), ("reg add " + k + " /v a /d \"C:\\x y\\\\\" /f", "\"a\"=\"C:\\\\x y\\\\\""), ("reg add " + k + " /v a /d x^&y /f", "\"a\"=\"x&y\""), ("reg add " + k + " /v a /d \"x^&y\" /f", "\"a\"=\"x^&y\""),
			("if exist x reg add " + k + " /v a /d 1 /f", null), ("if exist x (\r\nreg add " + k + " /v a /d 1 /f\r\n)", null), ("(\r\nreg add " + k + " /v a /d 1 /f\r\n)", "\"a\"=\"1\""), ("for %%i in (1 2) do reg add " + k + " /v a%%i /d 1 /f", null), ("ping x || reg add " + k + " /v a /d 1 /f", null), ("ping x && reg add " + k + " /v a /d 1 /f", null), ("reg delete " + k + " /v b /f && reg add " + k + " /v a /d 1 /f", null),
			("reg add " + k + " /v a /d 1 /f || echo no", "\"a\"=\"1\""), ("reg add " + k + " /v a /d 1 /f >nul && reg add " + k + " /v b /d 2 /f & echo done", "\"a\"=\"1\"\n\"b\"=\"2\""), ("reg add " + k + " /v a ^\r\n /d 1 /f", "\"a\"=\"1\""), ("reg add " + k + " /v a /d \"1^\" /f", "\"a\"=\"1^\""), ("rem two words^\r\nreg add " + k + " /v a /d 1 /f", "\"a\"=\"1\""), (":: two words^\r\nreg add " + k + " /v a /d 1 /f", null), ("reg add " + k + " /v a /d 1^^^\r\n2 /f", "\"a\"=\"1^2\""), ("setlocal enabledelayedexpansion\r\nreg add " + k + " /v a /d !x! /f", null), ("reg add " + k + " /v a /d !x! /f", "\"a\"=\"!x!\""),
			("echo reg add " + k + " /v a /d 1 /f", null), ("reg add \\\\other\\" + k + " /v a /d 1 /f", null), ("reg add " + k + " /v a /d 1 /f /reg:32", null), ("reg add " + k + " /v a /d 1 2 /f", null), ("reg add " + k + " /v ελλ /d \"ά έ\" /f", "\"ελλ\"=\"ά έ\"")
		})
		{
			Is(NotesReg.FromBatch, line + "\r\n", wanted);
		}
		t.Check("exact: commands of a batch file", bad.Count == 0, Seen(bad.Count + ": " + string.Join("; ", bad)));
		bad.Clear();
		foreach ((string line, string? wanted) in new (string, string?)[]
		{
			// (each as it was measured with PowerShell 5.1 on a key of its own)
			("Set-ItemProperty " + p + " a '0'", "\"a\"=\"0\""), ("Set-ItemProperty " + p + " a 0", "\"a\"=dword:00000000"), ("Set-ItemProperty " + p + " a 0xffffffff", "\"a\"=dword:ffffffff"), ("Set-ItemProperty " + p + " a 4294967295", null), ("Set-ItemProperty " + p + " a 0x1FFFFFFFF", null), ("Set-ItemProperty " + p + " a -1", null), ("Set-ItemProperty " + p + " a 1.50", null), ("Set-ItemProperty " + p + " a 1kb", null), ("Set-ItemProperty " + p + " a 007", "\"a\"=dword:00000007"), ("Set-ItemProperty " + p + " a -Value '0'", "\"a\"=\"0\""),
			("$v = '0'\nSet-ItemProperty " + p + " a $v", "\"a\"=\"0\""), ("$v = 5\nSet-ItemProperty " + p + " a $v", "\"a\"=dword:00000005"), ("$v = '0'\n$v = Get-Date\nSet-ItemProperty " + p + " a $v", null), ("$v = '0'\n$v += '1'\nSet-ItemProperty " + p + " a $v", null), ("$v = '0'\nforeach ($v in 1,2) { }\nSet-ItemProperty " + p + " a $v", null),
			("Set-ItemProperty " + p + " a ([string[]]('a','b'))", "\"a\"=hex(7):61,00,00,00,62,00,00,00,00,00"), ("Set-ItemProperty " + p + " a ([byte[]](1,2))", "\"a\"=hex:01,02"), ("Set-ItemProperty " + p + " a 'a','b'", null), ("Set-ItemProperty " + p + " a ([uint32]5)", null), ("Set-ItemProperty " + p + " a ([long]5)", null),
			("Set-ItemProperty " + p + " a -Type String -Value 0x10", null), ("Set-ItemProperty " + p + " a -Type String -Value 7", "\"a\"=\"7\""), ("Set-ItemProperty " + p + " a -Type String -Value (0x10)", null), ("Set-ItemProperty " + p + " a -Type String -Value 'a','b'", null), ("Set-ItemProperty " + p + " a -Type DWord -Value 4294967295", "\"a\"=dword:ffffffff"), ("Set-ItemProperty " + p + " a -Type DWord -Value '0x10'", "\"a\"=dword:00000010"), ("Set-ItemProperty " + p + " a -Type DWord -Value '010'", "\"a\"=dword:0000000a"), ("Set-ItemProperty " + p + " a -Type DWord -Value 0x1ffffffff", null),
			("Set-ItemProperty " + p + " a -Type Binary -Value 1,2", "\"a\"=hex:01,02"), ("Set-ItemProperty " + p + " a -Type Binary -Value 1,300", null), ("Set-ItemProperty " + p + " a -Type Binary -Value [byte[]](1,2)", null), ("Set-ItemProperty " + p + " a -Type QWord -Value 9007199254740993", "\"a\"=hex(b):01,00,00,00,00,00,20,00"), ("Set-ItemProperty " + p + " a -Type $kind -Value 1", null), ("Set-ItemProperty " + p + " a -Type Odd -Value 1", null),
			("Set-ItemProperty " + p + " a \"x`ny\" -Type String", "\"a\"=\"x\ny\""), ("Set-ItemProperty " + p + " a \"$env:TEMP\" -Type String", null), ("Set-ItemProperty " + p + " a \"$(1+1)\" -Type String", null), ("Set-ItemProperty " + p + " a \"a`$b\" -Type String", "\"a\"=\"a$b\""), ("Set-ItemProperty " + p + " a 'it''s $x' -Type String", "\"a\"=\"it's $x\""), ("Set-ItemProperty " + p + " a '%TEMP%' -Type ExpandString", "\"a\"=hex(2):25,00,54,00,45,00,4d,00,50,00,25,00,00,00"), ("$n = 0x10\nSet-ItemProperty " + p + " a \"n $n\"", null), ("$n = 16\nSet-ItemProperty " + p + " a \"n $n\"", "\"a\"=\"n 16\""), ("Set-ItemProperty " + p + " a ('x' + 'y')", null), ("Set-ItemProperty " + p + " a ('x').Length", null),
			("New-Item " + p, ""), ("New-Item " + p + " -Value 'x'", "@=\"x\""), ("New-Item " + p + " -Value 5", null), ("if (!(Test-Path " + p + ")) { New-Item " + p + " -Force | Out-Null }", ""), ("if (-not (Test-Path " + p + "))\n{\n    New-Item " + p + " -Force | Out-Null\n}", ""), ("if (Test-Path 'HKCU:\\Software\\U') { New-ItemProperty " + p + " a -Value 'x' }", null), ("if (Test-Path " + p + ") { Set-ItemProperty " + p + " a 1 }", null), ("if ($x) { Set-ItemProperty " + p + " a 1 }", null), ("try { Set-ItemProperty " + p + " a 1 } finally { }", "\"a\"=dword:00000001"), ("foreach ($i in 1..3) { Set-ItemProperty " + p + " a 1 }", null), ("Get-X || Set-ItemProperty " + p + " a 1", null),
			("Remove-ItemProperty " + p + " b", "\"b\"=-"), ("Remove-ItemProperty " + p + " 'a*'", null), ("Remove-ItemProperty 'HKCU:\\Software\\*' a", null), ("Remove-ItemProperty " + p + " '(default)'", "@=-"), ("Set-ItemProperty " + p + " '(Default)' 'x'", "@=\"x\""), ("Set-ItemProperty " + p + " a 1 -WhatIf", null), ("Set-ItemProperty " + p + " a 1 2", null), ("Set-ItemProperty " + p + " a", null), ("Write-Host \"Set-ItemProperty " + p + " a 1\"", null), ("# Set-ItemProperty " + p + " a 1", null),
			("[Microsoft.Win32.Registry]::SetValue('" + full + "', 'a', '5')", "\"a\"=\"5\""), ("[Microsoft.Win32.Registry]::SetValue('" + full + "', 'a', 5)", "\"a\"=dword:00000005"), ("[Microsoft.Win32.Registry]::SetValue('" + full + "', 'a', 4294967295)", null), ("[Microsoft.Win32.Registry]::SetValue('" + full + "', 'a', 1, [Microsoft.Win32.RegistryValueKind]::DWord)", "\"a\"=dword:00000001"), ("[Microsoft.Win32.Registry]::SetValue('" + full + "', 'a', $x, 'DWord')", null), ("[Microsoft.Win32.Registry]::SetValue('" + full + "', '', 'x')", "@=\"x\""),
			("reg add " + k + " /v a /t REG_DWORD /d 1 /f | Out-Null", "\"a\"=dword:00000001"), ("reg add \"" + k + "\" /v \"$n\" /d 1 /f", null), ("reg add " + k + " /v a /d 50% /f", "\"a\"=\"50%\""), ("reg add " + k + " /v a /d x^y /f", "\"a\"=\"x^y\""), ("$t = @'\nSet-ItemProperty " + p + " a 1\n'@", null), ("<#\nSet-ItemProperty " + p + " a 1\n#>", null), ("Set-ItemProperty " + p + " a \u2018x\u2019", null), ("Set-ItemProperty " + p + " a 'x\u2018\u2018y'", "\"a\"=\"x\u2018y\""), ("Set-ItemProperty " + p + " a `\n 1", "\"a\"=dword:00000001"), ("Set-ItemProperty " + p + " ελλ 'ά'", "\"ελλ\"=\"ά\"")
		})
		{
			Is(NotesReg.FromPowerShell, line + "\n", wanted);
		}
		t.Check("exact: commands of PowerShell", bad.Count == 0, Seen(bad.Count + ": " + string.Join("; ", bad)));
		t.Check("exact: New-Item that empties a key is a key taken out and made again", Asks(NotesReg.FromPowerShell("New-Item -Path " + p + " -Force\n").Text).SequenceEqual(Asks($"{NotesReg.Head}\n[-{full}]\n[{full}]\n")), Seen(NotesReg.FromPowerShell("New-Item -Path " + p + " -Force\n").Text));
		t.Check("exact: a value without a type is told", NotesReg.FromPowerShell("Set-ItemProperty " + p + " a '0'\n").Word!.Contains("no type", StringComparison.Ordinal) && !NotesReg.FromPowerShell("Set-ItemProperty " + p + " a '0' -Type String\n").Word!.Contains("no type", StringComparison.Ordinal));
	}

	// ----- JSON and XML

	// Every value with its numbers as they are written, the names in their order, and those that are there twice. sorted: by the names.
	private static void Tell(JsonElement e, StringBuilder b, bool sorted)
	{
		switch (e.ValueKind)
		{
		case JsonValueKind.Object:
			b.Append('{');
			foreach (JsonProperty p in sorted ? e.EnumerateObject().OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Name, StringComparer.Ordinal).ToArray() : e.EnumerateObject().ToArray())
			{
				b.Append(p.Name).Append('\u0001');
				Tell(p.Value, b, sorted);
			}
			b.Append('}');
			break;
		case JsonValueKind.Array:
			b.Append('[');
			foreach (JsonElement x in e.EnumerateArray())
			{
				Tell(x, b, sorted);
				b.Append(',');
			}
			b.Append(']');
			break;
		case JsonValueKind.String:
			b.Append('"').Append(e.GetString()).Append('"');
			break;
		default:
			b.Append(e.GetRawText());
			break;
		}
	}

	private static string Tell(string s, bool sorted = false)
	{
		using JsonDocument d = JsonDocument.Parse(s, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, MaxDepth = 1000 });
		StringBuilder b = new StringBuilder();
		Tell(d.RootElement, b, sorted);
		return b.ToString();
	}

	private static void ExactJson(AppsDiagnostics.Test t)
	{
		List<string> bad = new List<string>(), some = new List<string>
		{
			"{\"a\":9007199254740993,\"b\":1e400,\"c\":-0.0,\"d\":1.10,\"e\":12345678901234567890.12345678901234567890}", "{\"k\":1,\"K\":2,\"k\":3,\"\\u006b\":4}", "{\"\\u0062\":1,\"a\":2,\"b\":3,\"a\":{\"z\":1,\"z\":2}}", "{\"\":0,\" \":1,\"\\\"\":2,\"\\\\\":3}", "[\"// no remark\",\"/* nor this */\",\"{[,:]}\",\"a\\u0000b\",\"\\ud83d\\ude00\",\"\u00A0\",\"\\/\"]", "[]", "{}", "\"alone\"", " 1 ", "null",
			"[[[]],{},[{}],[0,[1,{\"a\":[]}]]]", "{\"ελληνικά\":\"ά\",\"\u2028\":\"\u2029\"}", "{ // one\n\"b\": \"x // y\", /* two */ \"a\": [1, // three\n2] }", "[1 /* a */, /* b */ 2]"
		};
		string[] whole = Odd.Where(s => s != "\uD83D").ToArray();
		some.Add("{" + string.Join(",", whole.Select((s, i) => JsonSerializer.Serialize(s) + ":" + JsonSerializer.Serialize(s + i))) + "}");
		foreach (string s in some)
		{
			foreach ((string name, Func<string, NotesMade> f, bool sorts) in new (string, Func<string, NotesMade>, bool)[] { ("tidy", NotesJson.Tidy, false), ("one line", NotesJson.Flat, false), ("sort", NotesJson.Sort, true) })
			{
				NotesMade m = f(s);
				// (with remarks in it, one line and sorting are refused)
				if (m.Text == null ? name == "tidy" || !s.Contains("/* ", StringComparison.Ordinal) || s.Contains("nor this", StringComparison.Ordinal) : Tell(m.Text) != Tell(s, sorts) || Tell(NotesEnds.Made(m.Text, NotesEnding.Crlf)) != Tell(s, sorts))
				{
					bad.Add(name + " of " + s + ": " + (m.Text ?? m.Word));
				}
			}
			if (NotesJson.ToList(s) is { Text: { } list } && Tell(list) != "[" + Tell(s) + ",]" && Tell(list) != Tell(s))
			{
				bad.Add("list of " + s + ": " + list);
			}
		}
		string deep = new string('[', 2000) + new string(']', 2000);
		t.Check("exact: JSON keeps every value, number and name", bad.Count == 0 && NotesJson.Tidy(deep).Text == null, Seen(bad.Count + ": " + string.Join("; ", bad.Take(5))));
		t.Check("exact: of two names that are the same the last one stays the last", NotesJson.Sort("{\"\\u0061\":1,\"b\":0,\"a\":2}").Text == "{\"\\u0061\":1,\"a\":2,\"b\":0}", NotesJson.Sort("{\"\\u0061\":1,\"b\":0,\"a\":2}").Text);
	}

	// The tree with all its texts. White space between elements counts where there is a text beside it or nothing else; with parts also
	// whether there is any that has no line end in it.
	private static void Tell(XNode n, StringBuilder b, bool parts)
	{
		if (n is not XElement e)
		{
			b.Append(n.NodeType).Append(':').Append(n is XText x ? x.Value : n.ToString()).Append(';');
			return;
		}
		b.Append('<').Append(e.Name).Append(string.Concat(e.Attributes().Select(a => " " + a.Name + "=" + a.Value + "|"))).Append('>');
		bool words = e.Nodes().OfType<XText>().Any(x => x.Value.Trim(' ', '\t', '\r', '\n').Length > 0 || x is XCData) || e.Nodes().All(x => x is XText);
		foreach (XNode c in e.Nodes())
		{
			if (!words && c is XText w)
			{
				b.Append(parts && w.Value.AsSpan().IndexOfAny('\r', '\n') < 0 ? " " : "");
				continue;
			}
			Tell(c, b, parts);
		}
		b.Append("</>");
	}

	private static string TellXml(string s, bool parts)
	{
		using XmlReader r = XmlReader.Create(new StringReader(s), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
		StringBuilder b = new StringBuilder();
		foreach (XNode n in XDocument.Load(r, LoadOptions.PreserveWhitespace).Nodes().Where(n => n is not XText))
		{
			Tell(n, b, parts);
		}
		return b.ToString();
	}

	private static void ExactXml(AppsDiagnostics.Test t)
	{
		List<string> bad = new List<string>();
		foreach (string s in new[]
		{
			"<p><b>a</b>\u00A0<b>b</b></p>", "<p><b>a</b>\u3000<b>b</b></p>", "<p><b>Hello</b> <i>world</i></p>", "<p> <b>a</b> <i>b</i> </p>", "<r><sep>\r\n</sep><sep> </sep><sep>\t</sep><sep></sep><sep/></r>", "<r><sep>" + new string(' ', 300) + "</sep></r>", "<r>\n  <a>1</a>\n  <b>2</b>\n</r>", "<r><a x=\"1  2\" y='a&#10;b' z=\"&quot;\"/></r>", "<r a=\"x\ny\"\n   b=\"2\"><c/></r>",
			"<r><t>one\n  two</t><t>  a  </t><t>a<u>b</u> c</t></r>", "<r><![CDATA[ a ]]><x> </x></r>", "<r><a><![CDATA[  ]]></a></r>", "<r><!-- x\n y --><?p  a  b ?><a>&#160;</a><a>&#32;</a></r>", "<r xml:space=\"preserve\"><a> </a> <b> x </b>\n</r>", "<r><a xml:space = 'preserve'> <b/> </a></r>", "<ελ ά=\"έ\">ή<ί> ό </ί></ελ>", "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<r>9007199254740993 1e400</r>"
		})
		{
			foreach ((string name, Func<string, NotesMade> f) in new (string, Func<string, NotesMade>)[] { ("tidy", NotesXml.Tidy), ("one line", NotesXml.Flat) })
			{
				bool parts = name != "tidy";
				NotesMade m = f(s);
				if (m.Text == null || TellXml(m.Text, parts) != TellXml(s, parts) || TellXml(NotesEnds.Made(m.Text, NotesEnding.Crlf), parts) != TellXml(s, parts) || f(m.Text).Text != m.Text)
				{
					bad.Add(name + " of " + s + ": " + (m.Text ?? m.Word));
				}
			}
		}
		t.Check("exact: XML keeps every text and the space that is one", bad.Count == 0, Seen(bad.Count + ": " + string.Join("; ", bad)));
		string deep = string.Concat(Enumerable.Repeat("<a>", 20_000)) + string.Concat(Enumerable.Repeat("</a>", 20_000));
		long t0 = Stopwatch.GetTimestamp();
		NotesMade no = NotesXml.Tidy(deep);
		double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
		t.Check("exact: XML of 20,000 levels is refused and holds nothing up", no is { Text: null, At: > 0 } && no.Word!.Contains("too deeply", StringComparison.Ordinal) && NotesXml.Flat(deep).Text == deep && ms < 1500.0, $"{ms:0} ms, {no.Word}");
	}

	// ----- tables, letters, scripts

	// What the fields say, as any reader of such files takes them.
	private static List<string[]> Fields(string s, char mark)
	{
		List<string[]> all = new List<string[]>();
		List<string> row = new List<string>();
		StringBuilder b = new StringBuilder();
		bool marked = false;   // this field had its quotation marks already
		for (int i = 0; i <= s.Length; i++)
		{
			char c = i < s.Length ? s[i] : '\n';
			if (c == '"' && !marked && b.ToString().Trim(' ').Length == 0)
			{
				b.Clear();
				for (i++; i < s.Length && (s[i] != '"' || i + 1 < s.Length && s[i + 1] == '"'); i++)
				{
					b.Append(s[i]);
					i += s[i] == '"' ? 1 : 0;
				}
				marked = true;
			}
			else if (c == mark || c is '\r' or '\n')
			{
				if (c == '\r' && i + 1 < s.Length && s[i + 1] == '\n')
				{
					i++;
				}
				if (c != mark && i >= s.Length && row.Count == 0 && b.Length == 0)
				{
					break;
				}
				row.Add(b.ToString());
				b.Clear();
				marked = false;
				if (c != mark)
				{
					all.Add(row.ToArray());
					row.Clear();
				}
			}
			else
			{
				b.Append(c);
			}
		}
		return all;
	}

	private static bool Same(List<string[]> a, List<string[]> b, bool trimmed) => a.Count == b.Count && a.Zip(b).All(p => p.First.Length == p.Second.Length && p.First.Zip(p.Second).All(q => trimmed ? q.First.Trim(' ') == q.Second.Trim(' ') : q.First == q.Second));

	private static void ExactTables(AppsDiagnostics.Test t)
	{
		List<string> bad = new List<string>();
		static string Cell(string s, char mark) => s.AsSpan().IndexOfAny('\r', '\n') >= 0 || s.Contains(mark) || s.TrimStart().StartsWith('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
		foreach (char mark in ",;\t|")
		{
			foreach (string end in new[] { "\r\n", "\n" })
			{
				string rows = string.Concat(Odd.Select((s, i) => i + mark.ToString() + Cell(s, mark) + mark + Cell("x" + s, mark) + mark + "z" + end));
				foreach (string table in new[] { "a" + mark + "b" + mark + "c" + mark + "d" + end + rows, "sep=" + mark + end + rows })
				{
					string from = Seen(mark.ToString()) + " ";
					if (NotesTable.Mark(table) != mark)
					{
						bad.Add(from + "is taken for " + NotesTable.Mark(table));
						continue;
					}
					foreach (char to in ",;\t|")
					{
						if (to == mark)
						{
							continue;
						}
						NotesMade m = NotesTable.Marked(table, to);
						List<string[]> now = m.Text == null ? new List<string[]>() : Fields(m.Text, to), was = Fields(table, mark);
						if (m.Text == null || !m.Ends || !Same(now, was, false) || NotesTable.Mark(m.Text) != to)
						{
							int at = now.Zip(was).TakeWhile(p => p.First.SequenceEqual(p.Second)).Count();
							bad.Add($"{from}to {to}: {m.Word}, row {at}: {string.Join("/", now.ElementAtOrDefault(at) ?? Array.Empty<string>())} and not {string.Join("/", was.ElementAtOrDefault(at) ?? Array.Empty<string>())}");
						}
					}
					NotesMade tight = NotesTable.Tight(table);
					if (!tight.Ends || !Same(Fields(tight.Text!, mark), Fields(table, mark), true))
					{
						bad.Add(from + "spaces out");
					}
					string flat = string.Concat(Odd.Where(s => s.AsSpan().IndexOfAny('\r', '\n') < 0).Select((s, i) => i + mark.ToString() + Cell(s, mark) + mark + Cell("x" + s, mark) + mark + "z" + end));
					NotesMade wide = NotesTable.Align(flat);
					if (wide.Text == null || wide.Word == null || !Same(Fields(wide.Text, mark), Fields(flat, mark), true) || NotesTable.Tight(wide.Text).Text != NotesTable.Tight(flat).Text || NotesTable.Align(wide.Text).Text != wide.Text)
					{
						bad.Add(from + "in columns: " + (wide.Text ?? wide.Word));
					}
				}
			}
		}
		t.Check("exact: a table keeps what its fields say", bad.Count == 0, Seen(bad.Count + ": " + string.Join("; ", bad.Take(8))));
		bad.Clear();
		foreach ((string table, char to, string? wanted) in new (string, char, string?)[]
		{
			("19\" monitor, black\t5\nx\t6\n", ',', "\"19\"\" monitor, black\",5\nx,6\n"), ("a,\"b\"c;d\n1,2\n", ';', null), ("a,\"b;c\"\n1,2\n", ';', "a;\"b;c\"\n1;2\n"), ("a,\"b;c\n1,2\n", ';', null), ("a,\"x\ny\"\r\n1,2\r\n", ';', "a;\"x\ny\"\r\n1;2\r\n"), ("a , b \n1 , 2 \n", ';', "a ; b \n1 ; 2 \n"), ("sep=;\r\na;b,c\r\n", ',', "sep=,\r\na,\"b,c\"\r\n")
		})
		{
			if (NotesTable.Marked(table, to).Text != wanted)
			{
				bad.Add(table + " -> " + (NotesTable.Marked(table, to).Text ?? "(null)"));
			}
		}
		t.Check("exact: another sign between the fields", bad.Count == 0, Seen(string.Join("; ", bad)));
	}

	private static void ExactLetters(AppsDiagnostics.Test t)
	{
		List<string> bad = new List<string>();
		void Is(string name, string? a, string? b)
		{
			if (a != b)
			{
				bad.Add(name + ": " + (a ?? "(null)") + " and not " + (b ?? "(null)"));
			}
		}
		foreach (string s in Odd.Where(s => s.Length > 0))
		{
			bool half = s == "\uD83D";
			Is("64 of " + s, NotesShape.To64(s, false).Text is { } a ? NotesShape.From64(a).Text : null, half ? null : s);
			Is("64 wide of " + s, NotesShape.To64(s, true).Text is { } b ? NotesShape.From64(b).Text : null, half || s == "\U0001F600" ? null : s);   // (of one such letter nobody can tell that it is a text)
			Is("url of " + s, NotesShape.ToUrl(s).Text is { } u ? u.Contains('%') ? NotesShape.FromUrl(u).Text : u : null, half ? null : s);
			string e = NotesShape.ToEscapes(s).Text!;
			Is("escapes of " + s, e.Contains('\\') ? NotesShape.FromEscapes(e).Text : e, s);
			Is("escapes of " + s + " in quotation marks", e.Contains('\\') ? NotesShape.FromEscapes("\"" + e + "\"").Text : e, s);
		}
		Is("two texts", NotesShape.FromEscapes("\"a\\n\", \"b\"").Text, "\"a\n\", \"b\"");
		Is("a mark that is not the end", NotesShape.FromEscapes("\"a\\\"").Text, "\"a\"");
		Is("space around", NotesShape.ToHex(" 255\r\n").Text, " 0xff\r\n");
		Is("space around a hex", NotesShape.ToDecimal(" ff ").Text, " 255 ");
		Is("thousands", NotesShape.ToHex("1,234,567").Text, "0x12d687");
		Is("no thousands", NotesShape.ToHex("1.5").Text, null);
		Is("no thousands either", NotesShape.ToHex("1,2,3").Text, null);
		Is("large", NotesShape.ToHex("9007199254740993").Text, "0x20000000000001");
		Is("large back", NotesShape.ToDecimal("0x20000000000001").Text, "9007199254740993");
		Is("too large", NotesShape.ToHex("18446744073709551616").Text, null);
		Is("below", NotesShape.ToHex("-2").Word, "In 32 bits.");
		Is("far below", NotesShape.ToHex("-3000000000").Text, "0xffffffff4d2fa200");
		t.Check("exact: letters there and back", bad.Count == 0, Seen(bad.Count + ": " + string.Join("; ", bad.Take(10))));
	}

	private static void ExactScripts(AppsDiagnostics.Test t)
	{
		List<string> bad = new List<string>();
		// (only the space before a line may change, and not where a line goes on inside of something)
		static string Bare(string s) => string.Join("\n", s.Split('\n').Select(l => l.TrimStart(' ', '\t')));
		const string bat = "@echo off\r\nif 1==1 (\r\nset \"x= a  b \" \r\necho one ^\r\n    two\r\n(\r\necho %%x%% ^^\r\n)\r\n)\r\n:end\r\n    echo last\r\n", ps = "function A {\r\nif ($x) {\r\n$t = @\"\r\n   keeps ( its space\r\n\"@\r\n$u = 'one\r\n      two'\r\nGet-Item a`\r\nb\r\nGet-Item a `\r\n    b\r\n<# x\r\n      y #>\r\n}\r\n}\r\n";
		NotesMade a = NotesScript.IndentBatch(bat), b = NotesScript.IndentShell(ps);
		if (!a.Ends || !b.Ends || Bare(a.Text!) != Bare(bat) || Bare(b.Text!) != Bare(ps) || !a.Text!.Contains("^\r\n    two\r\n", StringComparison.Ordinal) || !a.Text.Contains("    echo one", StringComparison.Ordinal))
		{
			bad.Add("whole: " + a.Text + b.Text);
		}
		foreach (string stays in new[] { "\r\n   keeps ( its space\r\n\"@\r\n", "'one\r\n      two'", "a`\r\nb\r\n", "<# x\r\n      y #>" })
		{
			if (!b.Text!.Contains(stays, StringComparison.Ordinal))
			{
				bad.Add("not kept: " + stays + " in " + b.Text);
			}
		}
		// a part: what stands around it counts, and does not move
		string part = NotesScript.IndentBatch(bat, bat.IndexOf("set ", StringComparison.Ordinal), bat.IndexOf("(\r\necho %", StringComparison.Ordinal)).Text!;
		string some = NotesScript.IndentShell(ps, ps.IndexOf("$t = ", StringComparison.Ordinal), ps.IndexOf("$u = ", StringComparison.Ordinal)).Text!;
		if (part != bat.Replace("set \"x", "    set \"x").Replace("echo one", "    echo one") || some != ps.Replace("$t = ", "        $t = "))
		{
			bad.Add("part: " + part + some);
		}
		const string mixed = "@echo off\r\necho a\necho b\r\r\n";
		if (NotesScript.IndentBatch(mixed).Text != mixed || NotesScript.WithEchoOff("dir\n").Text != "@echo off\ndir\n" || NotesScript.WithEchoOff("dir\r\n").Text != "@echo off\r\ndir\r\n" || NotesReg.WithHead("[HKCU\\x]\r\n\"a\"=\"one\r\r\ntwo\"\r\n").Text != NotesReg.Head + "\r\n\r\n[HKCU\\x]\r\n\"a\"=\"one\r\r\ntwo\"\r\n")
		{
			bad.Add("line ends: " + NotesScript.IndentBatch(mixed).Text);
		}
		t.Check("exact: scripts keep all but the space before their lines", bad.Count == 0, Seen(string.Join("; ", bad)));
		bad.Clear();
		long t0 = Stopwatch.GetTimestamp();
		foreach (string s in new[] { string.Concat(Enumerable.Repeat("\"$(", 60_000)), string.Concat(Enumerable.Repeat("(\n", 100_000)), new string('{', 200_000), string.Concat(Enumerable.Repeat("$(\"", 60_000)) })
		{
			List<NotesFault> f = NotesScript.CheckShell(s, out _);
			if (NotesScript.IndentShell(s).Text != null || !f.Exists(x => x.Why.Contains("too deeply", StringComparison.Ordinal)) || f.Exists(x => x.At < 0 || x.At > s.Length))
			{
				bad.Add(s.Substring(0, 6) + ": " + f.Count + " " + f.FirstOrDefault().Why);
			}
		}
		if (NotesScript.IndentBatch(string.Concat(Enumerable.Repeat("(\n", 50_000)) + string.Concat(Enumerable.Repeat(")\n", 50_000))).Text != null)
		{
			bad.Add("batch of 50,000 blocks");
		}
		double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
		t.Check("exact: scripts of nothing but brackets are refused and hold nothing up", bad.Count == 0 && ms < 3000.0, Seen($"{ms:0} ms {string.Join("; ", bad)}"));
	}

	// ----- in the window

	private static void ExactWindow(AppsDiagnostics.Test t)
	{
		string? tidies = AppsKept.Get("notes.tidies"), knows = AppsKept.Get("notes.knows");
		try
		{
			NotesWindow w = t.Show(NotesWindow.ForTest(StyleKind.Mac, false, restore: false));
			NotesEditor Page(string text, string language)
			{
				w.NewTab().Language = language;
				w.QaPage.Pasted(text);
				w.QaTab.Language = language;
				return w.QaPage;
			}
			void Tidies(NotesEditor e, string from, string to)
			{
				int a = e.Document.Text.IndexOf(from, StringComparison.Ordinal), b = e.Document.Text.IndexOf(to, a, StringComparison.Ordinal) + to.Length;
				e.Choose(a, b - a);
				w.QaKey(Key.F, shift: true, alt: true);
				t.Until(() => w.Working.IsCompleted);
			}
			string reg = NotesReg.Head + "\r\n\r\n[HKEY_CURRENT_USER\\Software\\T]\r\n\"Data\"=hex:01,02,\\\r\n  03,04\r\n\"b\"=dword:1\r\n\"c\"=dword:2\r\n";
			NotesEditor e = Page(reg, "Registry");
			Tidies(e, "Data", "Data");
			bool word = Asks(e.Document.Text).SequenceEqual(Asks(reg)) && e.Document.Text.Contains("=hex:01,02,03,04\r\n", StringComparison.Ordinal) && e.Document.Text.Contains("dword:00000002", StringComparison.Ordinal);
			string first = e.Document.Text;
			e = Page(reg, "Registry");
			Tidies(e, "03,04", "\"b\"=dword:1");
			t.Check("exact: a word or some lines of a registry file", word && Asks(e.Document.Text).SequenceEqual(Asks(reg)) && e.Document.Text.Contains("=hex:01,02,03,04\r\n\"b\"=dword:00000001\r\n\"c\"=dword:2\r\n", StringComparison.Ordinal), Seen(first + " AND " + e.Document.Text));
			const string ps = "function A {\r\n$t = @\"\r\n    keeps this\r\n\"@\r\nGet-Item b\r\n}\r\n";
			e = Page(ps, "PowerShell");
			Tidies(e, "keeps", "keeps");
			first = e.Document.Text;
			e = Page(ps, "PowerShell");
			Tidies(e, "    keeps", "Get-Item");
			t.Check("exact: a word or some lines of a script", first == "function A {\r\n    $t = @\"\r\n    keeps this\r\n\"@\r\n    Get-Item b\r\n}\r\n" && e.Document.Text == "function A {\r\n$t = @\"\r\n    keeps this\r\n\"@\r\n    Get-Item b\r\n}\r\n", Seen(first + " AND " + e.Document.Text));
			e = Page("<r><a>1</a>\r\n<b>2</b></r>\r\n", "XML");
			Tidies(e, "<b>", "<b>");
			first = e.Document.Text;
			e = Page("{\"b\":1,\r\n\"a\":2}\r\n", "Json");
			Tidies(e, "\"a\"", "\"a\"");
			t.Check("exact: a word in XML or JSON means all of it", first == "<r>\r\n  <a>1</a>\r\n  <b>2</b>\r\n</r>\r\n" && e.Document.Text == "{\r\n  \"b\": 1,\r\n  \"a\": 2\r\n}\r\n", Seen(first + " AND " + e.Document.Text));
			// a text that is tidy already, or cannot be, is not called "tidied", and no button takes the pasted text away
			w.QaSet("knows", null);
			w.QaSet("tidies", "1");
			bool Undoes() => w.QaTell.Contains("tidied", StringComparison.Ordinal) || w.QaTellActs.Any(x => x.StartsWith("Undo", StringComparison.Ordinal) && !x.StartsWith("Undo file", StringComparison.Ordinal));
			w.NewTab();
			w.QaPage.Pasted("{\n  \"b\": 1.0,\n  \"a\": 2\n}\n");
			bool same = w.QaTell.Length > 0 && !Undoes();
			string said = w.QaTell;
			w.NewTab();
			w.QaPage.Pasted("@echo off\r\nsetlocal\r\nif exist x (\r\necho one\r\n");
			bool refused = !Undoes();
			said += ", " + w.QaTell;
			w.NewTab();
			w.QaPage.Pasted("{\"b\":1.0,\n\"a\":2}\n");
			t.Check("exact: only what was tidied is called so", same && refused && Undoes(), $"{same} {refused} {said}, {w.QaTell}");
			w.QaCrash();
			t.Rest(30);
			NotesWindow q = t.Show(NotesWindow.ForTest(StyleKind.Mac, false, restore: false));
			(double n, string what) = QuietCount.During(1800, 1000);
			t.Check("exact: the window is quiet when nobody does anything", n < 40.0, $"{n:0} a second: {what}");
			q.QaCrash();
		}
		finally
		{
			AppsKept.Set("notes.tidies", tidies);
			AppsKept.Set("notes.knows", knows);
		}
	}
}
