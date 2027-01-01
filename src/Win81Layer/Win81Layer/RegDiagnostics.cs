#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;

namespace Win81Layer;

// Writes only below one key of its own, HKCU\Software\Win81Layer-RegTest-<random>, and takes it away again whatever happens.
internal static partial class RegDiagnostics
{
	private static string _top = "";

	private static RegShots _shots = null!;

	internal static void Run(AppsDiagnostics.Test t)
	{
		_top = @"HKEY_CURRENT_USER\Software\Win81Layer-RegTest-" + Guid.NewGuid().ToString("N").Substring(0, 10);
		string journal = Path.Combine(t.Out, "journal");
		if (Directory.Exists(journal))
		{
			Directory.Delete(journal, true);
		}
		RegJournal.QaFolder = journal;
		_shots = new RegShots(t);
		try
		{
			Leftovers(t);
			t.Check("the test key is new", !RegKeys.Exists(_top) && RegKeys.Create(_top) == 0);
			Paths(t);
			Types(t);
			Files(t);
			Commands(t);
			Scripts(t);
			Notes(t);
			Known(t);
			Changes(t);
			Together(t);
			Repairs(t);
			Cut(t);
			Renaming(t);
			Import(t);
			Refused(t);
			Kinds(t);
			Names(t);
			Spellings(t);
			Finding(t);
			Many(t);
			Windows(t);
			RenamingWindow(t);
			Classes(t);
			if (!t.More.Contains("quick"))
			{
				Pictures(t);
			}
			_shots.Save("window", 3);
		}
		finally
		{
			int e = RegKeys.Delete(_top);
			Away(_top);
			t.Check("the test key is gone", !RegKeys.Exists(_top), "delete " + e);
		}
	}

	private static byte[] U(string s) => Encoding.Unicode.GetBytes(s);

	// Who may do what with a key of the test, as Windows writes it down, and the same set anew.
	private static string Rights(string path)
	{
		using Microsoft.Win32.RegistryKey? k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path.Substring(path.IndexOf('\\') + 1), Microsoft.Win32.RegistryKeyPermissionCheck.ReadSubTree, System.Security.AccessControl.RegistryRights.ReadPermissions);
		return k?.GetAccessControl().GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access) ?? "no key";
	}

	private static void Rights(string path, string rights)
	{
		using Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path.Substring(path.IndexOf('\\') + 1), Microsoft.Win32.RegistryKeyPermissionCheck.ReadWriteSubTree, System.Security.AccessControl.RegistryRights.ChangePermissions | System.Security.AccessControl.RegistryRights.ReadPermissions)!;
		System.Security.AccessControl.RegistrySecurity s = new System.Security.AccessControl.RegistrySecurity();
		s.SetSecurityDescriptorSddlForm(rights, System.Security.AccessControl.AccessControlSections.Access);
		k.SetAccessControl(s);
	}

	// ----- spellings

	private static void Paths(AppsDiagnostics.Test t)
	{
		(string, string?, string?)[] all =
		{
			(@"HKLM\SOFTWARE\Microsoft", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft", null), (@"hkcu\Software\", @"HKEY_CURRENT_USER\Software", null), (@"Computer\HKEY_CLASSES_ROOT\.txt", @"HKEY_CLASSES_ROOT\.txt", null),
			(@"Υπολογιστής\HKEY_USERS\.DEFAULT", @"HKEY_USERS\.DEFAULT", null), (@"Registry::HKEY_LOCAL_MACHINE\SYSTEM", @"HKEY_LOCAL_MACHINE\SYSTEM", null), (@"Microsoft.PowerShell.Core\Registry::HKEY_CURRENT_USER\Environment", @"HKEY_CURRENT_USER\Environment", null),
			(@"HKLM:\SOFTWARE", @"HKEY_LOCAL_MACHINE\SOFTWARE", null), (@"[HKEY_CURRENT_USER\Software\A [b]]", @"HKEY_CURRENT_USER\Software\A [b]", null), (@"[-HKEY_CURRENT_USER\Software\X]", @"HKEY_CURRENT_USER\Software\X", null),
			("\"HKLM\\SOFTWARE\\Some thing\"", @"HKEY_LOCAL_MACHINE\SOFTWARE\Some thing", null), (@"\Registry\Machine\SYSTEM\Setup", @"HKEY_LOCAL_MACHINE\SYSTEM\Setup", null), ("HKLM/SOFTWARE/Classes", @"HKEY_LOCAL_MACHINE\SOFTWARE\Classes", null),
			(@"HKCR\MIME\Database\Content Type\text/html", @"HKEY_CLASSES_ROOT\MIME\Database\Content Type\text/html", null), ("reg add \"HKLM\\SOFTWARE\\A b\" /v \"My value\" /t REG_SZ /d 1 /f", @"HKEY_LOCAL_MACHINE\SOFTWARE\A b", "My value"), ("Computer", "", null), ("nothing at all", null, null), ("C:\\Windows", null, null), ("HKEY_CURRENT_USER", "HKEY_CURRENT_USER", null)
		};
		List<string> bad = all.Where(a => RegKeys.Parse(a.Item1) is var r && (r?.Path != a.Item2 || r?.Value != a.Item3)).Select(a => a.Item1 + " -> " + RegKeys.Parse(a.Item1)).ToList();
		t.Check("spellings of an address", bad.Count == 0, all.Length + " tried " + string.Join("; ", bad));
		t.Check("roots are never deleted", new[] { "HKEY_LOCAL_MACHINE", @"HKEY_LOCAL_MACHINE\SYSTEM", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft", @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet", @"HKEY_LOCAL_MACHINE\SYSTEM\ControlSet001\Services", @"HKEY_CURRENT_USER\Software", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion" }.All(RegKeys.Fixed) && !RegKeys.Fixed(_top) && !RegKeys.Fixed(@"HKEY_LOCAL_MACHINE\SOFTWARE\Example") && !RegKeys.Fixed(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Example"));
		t.Check("a word of warning where it is due", RegKeys.Warning(@"HKEY_LOCAL_MACHINE\SYSTEM\Setup") != null && RegKeys.Warning(@"HKEY_LOCAL_MACHINE\SAM") != null && RegKeys.Warning(@"HKEY_LOCAL_MACHINE\SECURITY\Policy") != null && RegKeys.Warning(@"HKEY_LOCAL_MACHINE\SOFTWARE") == null && RegKeys.Warning(@"HKEY_LOCAL_MACHINE\SYSTEMS") == null);
	}

	// ----- every type and every strange thing, there and back

	private static List<RegVal> Strange()
	{
		List<RegVal> all = new List<RegVal>
		{
			RegVal.Of("zz last", "plain"), RegVal.Of("", "the default"), new RegVal("unterminated", 1u, U("abc")), new RegVal("odd", 1u, new byte[] { 0x41, 0, 0x42 }), new RegVal("odd1", 1u, new byte[] { 0x41 }), new RegVal("no data", 1u, Array.Empty<byte>()),
			new RegVal("just nul", 1u, new byte[2]), new RegVal("inner nul", 1u, U("ab\0cd\0")), new RegVal("two nul", 1u, U("ab\0\0")), new RegVal("newline", 1u, U("one\r\ntwo\nthree\rfour\0")), RegVal.Of("quote \" back\\slash", "C:\\a \"b\"\\"), RegVal.Of(@"a\path\as a name", "x"),
			RegVal.Of("name\nline", "x"), RegVal.Of("Ελληνικά 🔧", "αβγ 🔧"), RegVal.Of("dw", 0x0201EEFFu), new RegVal("dw short", 4u, new byte[] { 1, 2 }), new RegVal("dw long", 4u, new byte[] { 1, 2, 3, 4, 5 }), new RegVal("dw none", 4u, Array.Empty<byte>()),
			RegVal.Of("qw", 0x0807060504030201UL), new RegVal("qw short", 11u, new byte[] { 1 }), new RegVal("be", 5u, new byte[] { 1, 2, 3, 4 }), RegVal.Of("exp", "%SystemRoot%\\system32\\something long enough to go on to the next line", 2u), new RegVal("exp open", 2u, U("%TEMP%")),
			RegVal.Of("multi", new[] { "one", "two", "three" }), RegVal.Of("multi none", Array.Empty<string>()), new RegVal("multi gap", 7u, U("a\0\0b\0\0")), new RegVal("multi open", 7u, U("a\0b")), new RegVal("none", 0u, new byte[] { 1, 2, 3 }), new RegVal("none0", 0u, Array.Empty<byte>()),
			new RegVal("bin0", 3u, Array.Empty<byte>()), new RegVal("type 200", 200u, new byte[] { 1, 2, 3 }), new RegVal("type big", 0xFFFFFFF0u, new byte[] { 9 }), new RegVal("resource", 8u, new byte[40]), RegVal.Of(" spaces ", " "), RegVal.Of(new string('n', 400), "long name"),
			new RegVal("half", 1u, RegVal.Units("A\uD83DB\0")), RegVal.Of("half a \uDD27 name", "x")
		};
		foreach (int n in new[] { 1, 11, 19, 20, 21, 22, 23, 24, 25, 26, 27, 47, 48, 49, 50, 51, 75, 76, 300 })
		{
			all.Add(new RegVal("b" + n, 3u, Enumerable.Range(1, n).Select(i => (byte)i).ToArray()));
		}
		for (int n = 1; n < 90; n += n < 8 ? 1 : 7)
		{
			all.Add(new RegVal(new string('m', n), 3u, Enumerable.Range(1, 60).Select(i => (byte)i).ToArray()));
			all.Add(new RegVal(new string('\\', n / 2) + "\"" + new string('q', n / 2), 2u, U("abcdefghijklmnopqrstuvwxyz\0")));
		}
		return all;
	}

	private static void Types(AppsDiagnostics.Test t)
	{
		string at = _top + @"\types";
		RegKeys.Create(at);
		List<RegVal> all = Strange();
		List<string> bad = new List<string>();
		foreach (RegVal v in all)
		{
			int e = RegKeys.Set(at, v);
			if (e != 0 || RegKeys.Value(at, v.Name, out _) is not RegVal r || !r.Same(v))
			{
				bad.Add(v.Name + " " + e);
			}
		}
		List<RegVal> read = RegKeys.Values(at, out _);
		bad.AddRange(all.Where(v => read.Find(r => r.Name == v.Name) is not RegVal r || !r.Same(v)).Select(v => "list: " + v.Name));
		t.Check("every type and odd data there and back", bad.Count == 0 && read.Count == all.Select(v => v.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count(), read.Count + " values " + string.Join("; ", bad));
		byte[] large = new byte[3_000_000];
		new Random(5).NextBytes(large);
		RegKeys.Set(at, new RegVal("large", 3u, large));
		t.Check("3 MB in one value", RegKeys.Values(at, out _).Find(v => v.Name == "large")?.Data.AsSpan().SequenceEqual(large) == true);
		RegKeys.Unset(at, "large");
		t.Check("texts", RegText.Show(RegVal.Of("", 10u)) == "0x0000000a  (10)" && RegText.Show(new RegVal("", 7u, U("a\0\0b\0\0"))) == "a  |    |  b" && RegText.Show(new RegVal("", 1u, U("abc"))) == "abc" && RegText.Show(new RegVal("", 3u, Array.Empty<byte>())) == RegText.NoData && RegText.Str(new byte[] { 0x41, 0, 0x42 }) == "AB");
		t.Check("bytes as they are typed", new[] { "01 02 ff", "0x01,0x02,0xFF", "0102FF", "hex:01,02,\\\r\n  ff", "1 2 ff" }.All(s => RegText.Bytes(s) is byte[] b && b.AsSpan().SequenceEqual(new byte[] { 1, 2, 255 })) && RegText.Bytes("xy") == null && RegText.Bytes("123") == null);
		t.Check("numbers as they are typed", RegText.Typed("12", false) == 12UL && RegText.Typed("0xC", false) == 12UL && RegText.Typed("c", true) == 12UL && RegText.Typed("-1", false) == 0xFFFFFFFFUL && RegText.Typed("x", false) == null);
		t.Check("one type as another", RegText.Number(RegText.As(RegVal.Of("", "42"), 4u)) == 42UL && RegText.Str(RegText.As(RegVal.Of("", 42u), 1u).Data) == "42" && RegText.Lines(RegText.As(RegVal.Of("", "a b"), 7u).Data).SequenceEqual(new[] { "a b" }));
	}

	// ----- files

	private static (int Exit, string Text) Command(string exe, string args)
	{
		using Process p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
		System.Threading.Tasks.Task<string> o = p.StandardOutput.ReadToEndAsync(), e = p.StandardError.ReadToEndAsync();
		if (!p.WaitForExit(20000))
		{
			p.Kill();   // (this one process, started here)
			return (-1, "took too long");
		}
		return (p.ExitCode, (o.Result + e.Result).Trim());
	}

	private static string System32(string name) => Path.Combine(Environment.SystemDirectory, name);

	private static void Files(AppsDiagnostics.Test t)
	{
		string at = _top + @"\types";
		foreach (string sub in new[] { "empty key [x]", "empty key [x]\\deep \"q\"", "Zeta", "alpha", "alpha-2", "alpha_1", "Ωμέγα", "10", "9", "a/b" })
		{
			RegKeys.Create(at + "\\" + sub);
		}
		RegKeys.Set(at + "\\alpha", RegVal.Of("one", 1u));
		// (reg.exe stops at a name of more than 255 letters and leaves out all values behind it without a word, so the long name is looked at by itself)
		string longest = _top + @"\long name";
		RegKeys.Create(longest);
		RegKeys.Set(longest, RegVal.Of(new string('n', 400), "long name"));
		RegKeys.Unset(at, new string('n', 400));
		t.Check("a name of 400 letters is in the file too", RegFile.Parse(RegFile.Text(longest, RegKeys.Branch(longest, new List<string>(), out _)!)).Wishes.Exists(w => w.Name?.Length == 400 && RegText.Str(w.Value!.Data) == "long name"));
		string ours = Path.Combine(t.Out, "ours.reg"), theirs = Path.Combine(t.Out, "reg-exe.reg");
		List<string> unread = new List<string>();
		int e = RegFile.Export(at, ours, unread);
		(int exit, string said) = Command(System32("reg.exe"), "export \"" + at + "\" \"" + theirs + "\" /y");
		byte[] a = File.ReadAllBytes(ours), b = exit == 0 ? File.ReadAllBytes(theirs) : Array.Empty<byte>();
		int differs = Enumerable.Range(0, Math.Min(a.Length, b.Length)).FirstOrDefault(i => a[i] != b[i], -1);
		t.Check("a .reg file is that of reg.exe, byte for byte", e == 0 && a.AsSpan().SequenceEqual(b) && unread.Count == 0, a.Length + " bytes, theirs " + b.Length + (differs >= 0 ? ", first other at " + differs + ": ..." + Encoding.Unicode.GetString(a, Math.Max(2, differs / 2 * 2 - 120), 160).Replace("\r\n", "|") + " / " + Encoding.Unicode.GetString(b, Math.Max(2, differs / 2 * 2 - 120), 160).Replace("\r\n", "|") : "") + " " + said);
		t.Check("the same from memory", RegFile.Text(at, RegKeys.Branch(at, unread, out _)!).Length * 2 + 2 == a.Length);

		byte[] big = a.AsSpan(2).ToArray();
		for (int i = 0; i + 1 < big.Length; i += 2)
		{
			(big[i], big[i + 1]) = (big[i + 1], big[i]);
		}
		string letters = new string(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, char>(a.AsSpan(2)));
		t.Check("the letters of a file as they are, in either order, with their mark and without", letters.Contains("A\uD83DB\"", StringComparison.Ordinal) && RegFile.Decode(a) == letters && RegFile.Decode(a.AsSpan(2).ToArray()) == letters && RegFile.Decode(big.Prepend((byte)0xFF).Prepend((byte)0xFE).ToArray()) == letters);

		// read again: everything that a file can say comes back as it was
		RegBranch now = RegKeys.Branch(at, unread, out _)!;
		RegFile.Read_ r = RegFile.Load(ours);
		RegBranch back = new RegBranch("types");
		foreach (RegFile.Wish w in r.Wishes)
		{
			RegBranch k = back;
			foreach (string part in w.Path.Substring(at.Length).Split('\\', StringSplitOptions.RemoveEmptyEntries))
			{
				RegBranch? s = k.Sub(part);
				if (s == null)
				{
					k.Subs.Add(s = new RegBranch(part));
				}
				k = s;
			}
			if (w.Value != null)
			{
				k.Put(w.Value);
			}
		}
		List<RegOther> other = RegDiff.Of(now, back, at);
		// (a text in a file always ends with one NUL and at its first one)
		string[] cannot = { "unterminated", "odd", "odd1", "no data", "inner nul", "two nul" };
		t.Check("and is read again", r.Odd.Count == 0 && other.All(o => o.Name != null && cannot.Contains(o.Name)), string.Join("; ", r.Odd.Concat(other.Select(o => o.What + " " + o.Name)).Take(12)));

		RegFile.Read_ hand = RegFile.Parse("Windows Registry Editor Version 5.00\n\n; a remark\n[hkey_current_user\\Software\\X]\n@=\"d\"\n \"a\" = dword:0000000A ; ten\n\"b\"=hex:1,2,\\ ; on\n  3\n\"c\"=-\n\"t\"=\"say \\\"hi\\\" C:\\\\x\"\nrubbish\n[-HKCU\\Software\\Y]\n\"lost\"=\"1\"\n");
		t.Check("a file written by hand", hand.IsReg && hand.Wishes.Count == 7 && hand.Odd.Count == 1 && hand.Wishes[0].Path == @"HKEY_CURRENT_USER\Software\X" && RegText.Number(hand.Wishes[2].Value!) == 10UL && hand.Wishes[3].Value!.Data.Length == 3 && hand.Wishes[4].Away && RegText.Str(hand.Wishes[5].Value!.Data) == "say \"hi\" C:\\x" && hand.Wishes[6].Away, hand.Wishes.Count + " wishes, odd: " + string.Join("; ", hand.Odd));
		RegFile.Read_ old = RegFile.Parse("REGEDIT4\r\n\r\n[HKEY_CURRENT_USER\\X]\r\n\"e\"=hex(2):25,54,25,00\r\n");
		t.Check("a file of version 4", old.IsReg && RegText.Str(old.Wishes[1].Value!.Data) == "%T%");
		t.Check("another file is none", !RegFile.Parse("hello\n[HKEY_CURRENT_USER\\X]\n").IsReg);
	}

	// ----- what is copied as a command does the same when it is run

	private static void Commands(AppsDiagnostics.Test t)
	{
		string from = _top + @"\from", reg = _top + @"\by reg & co", ps = _top + @"\by 'ps' $x [1]";
		RegVal[] all =
		{
			RegVal.Of("", "default"), RegVal.Of("plain", "a b"), RegVal.Of("quotes", "say \"hi\" \\"), RegVal.Of("path\\", "C:\\Program Files\\x\\"), RegVal.Of("percent", "%PATH% 100% %%"), RegVal.Of("exp", "%SystemRoot%\\x y", 2u), RegVal.Of("signs", "a & b | c > d ^ e ! ' ` $x"),
			RegVal.Of("multi", new[] { "one two", "%TEMP%", "3" }), RegVal.Of("dw", 0xFFFFFFFFu), RegVal.Of("qw", 0xFFFFFFFFFFFFFFF0UL), new RegVal("bin", 3u, new byte[] { 0, 1, 255 }), RegVal.Of("empty", ""), RegVal.Of("star*[a]", "x"), RegVal.Of("Ελ", "αβ"),
			RegVal.Of("two quoted", "\"C:\\x.exe\" \"http://x?a=1&ver\""), RegVal.Of("one quote", "5\" disk"), RegVal.Of("quoted percent", "\"%PATH%\""), RegVal.Of("percent after a stroke", "D:\\x\\%USERNAME%"), RegVal.Of("signs in quotes", "\"a & b | c\" > d ^ \"e (f) <g>"), RegVal.Of("a \"name\" & more", "x\\\""),
			RegVal.Of("\u201Alow\u2018 and \u201Bother\u2019", "\u201ATest\u2018"), RegVal.Of("a command", "\u201A; throw 'it ran' #")
		}, none = { new RegVal("no bytes", 3u, Array.Empty<byte>()), new RegVal("nothing", 0u, Array.Empty<byte>()), new RegVal("bytes of none", 0u, new byte[] { 1, 2, 3 }), RegVal.Of("no lines", Array.Empty<string>()), new RegVal("one empty line", 7u, new byte[4]), new RegVal("gap", 7u, U("a\0\0b\0\0")), RegVal.Of("lines", "one\r\ntwo `$x \"q\" \u201Elow\u201C $(throw 'it ran') \u201D") };
		RegKeys.Create(from);
		List<string> bat = new List<string>(), script = new List<string>();
		foreach (RegVal v in all)
		{
			if (RegText.RegExe(reg, v) is string line)
			{
				(int exit, string said) = Command(System32("cmd.exe"), "/d /s /c \"" + line + "\"");
				if (exit != 0 || RegKeys.Value(reg, v.Name, out _) is not RegVal got || !got.Same(v))
				{
					bat.Add(v.Name + ": " + line + " -> " + said + " " + RegText.Show(RegKeys.Value(reg, v.Name, out _)));
				}
			}
			else
			{
				bat.Add(v.Name + ": no line");
			}
			script.Add(RegText.PowerShell(ps, v) ?? "throw 'no command'");
		}
		t.Check("commands for reg.exe do the same", bat.Count == 0, all.Length + " run " + string.Join("; ", bat));
		script.AddRange(none.Select(v => RegText.PowerShell(ps, v) ?? "throw 'no command'"));
		// (and what the notes make of a registry file, with keys that have a / in their name and others that are called nearly so)
		string notes = _top + @"\by notes";
		foreach (string k in new[] { "\\RC4 128/128", "\\RC4 128\\128", "\\AES 256/256\\below", "\\AES 256\\256", "" })
		{
			RegKeys.Create(notes + k);
			RegKeys.Set(notes + k, RegVal.Of("Enabled", 1u));
			RegKeys.Set(notes + k, RegVal.Of("", "x"));
			RegKeys.Set(notes + k, RegVal.Of("Stays", 1u));
		}
		script.Add(NotesReg.ToPowerShell(NotesReg.Head + "\n\n[" + notes + "]\n\"Enabled\"=dword:00000007\n\n[" + notes + "\\RC4 128/128]\n\"Enabled\"=-\n@=-\n\"never was\"=-\n\n[-" + notes + "\\AES 256/256]\n\n[-" + notes + "\\not/there]\n\n[" + notes + "\\made/so]\n").Text!);
		string file = Path.Combine(t.Out, "commands.ps1");
		File.WriteAllText(file, string.Join("\r\n", script), new UTF8Encoding(true));
		(int e, string told) = Command(System32(@"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -ExecutionPolicy Bypass -File \"" + file + "\"");
		List<string> bad = all.Concat(none).Where(v => RegKeys.Value(ps, v.Name, out _) is not RegVal got || !got.Same(v)).Select(v => v.Name + " " + RegText.Show(RegKeys.Value(ps, v.Name, out _))).ToList();
		t.Check("commands for PowerShell do the same", e == 0 && bad.Count == 0, string.Join("; ", bad) + " " + told);
		static string Left(string at) => string.Join(",", RegKeys.Values(at, out _).Select(v => v.Name.Length == 0 ? "@" : v.Name).Order());
		t.Check("a script of the notes finds a key with a / in its name, and no other", Left(notes + "\\RC4 128/128") == "Stays" && !RegKeys.Exists(notes + "\\AES 256/256") && RegKeys.Exists(notes + "\\made/so") && new[] { "", "\\RC4 128\\128", "\\AES 256\\256" }.All(k => Left(notes + k) == "@,Enabled,Stays") && RegText.Number(RegKeys.Value(notes, "Enabled", out _)!) == 7UL,
			Left(notes + "\\RC4 128/128") + " | " + Left(notes) + " | " + string.Join(", ", RegKeys.Names(notes, out _)));
		// what PowerShell would write as another type, or shorter, is not said in its words but named
		RegVal[] other = { new RegVal("t5", 5u, new byte[] { 1, 2, 3, 4 }), new RegVal("t8", 8u, new byte[8]), new RegVal("t200", 200u, new byte[] { 1 }), new RegVal("dw short", 4u, new byte[] { 1, 2 }), new RegVal("qw long", 11u, new byte[9]), new RegVal("open", 1u, U("abc")), new RegVal("behind", 2u, U("ab\0cd\0")), new RegVal("lines open", 7u, U("a\0b")), new RegVal("half", 1u, RegVal.Units("A\uD83DB\0")), RegVal.Of("half \uD83D", "x") };
		using StringWriter said2 = new StringWriter();
		RegFile.Script(ps, said2, true, other.Append(RegVal.Of("good", "x")).ToList(), new List<string>(), out int left);
		t.Check("what PowerShell cannot write exactly is named in the script and counted", other.All(v => RegText.PowerShell(ps, v) == null) && left == other.Length && said2.ToString().Split("\r\n").Count(l => l.StartsWith("# left out", StringComparison.Ordinal)) == other.Length && said2.ToString().Contains("-Name 'good'", StringComparison.Ordinal) && RegText.PowerShell(ps + "\uD83D", null) == null && RegText.RegExe(ps, other[^1]) == null, left + " of " + other.Length);
		t.Check("every quotation mark PowerShell knows is written so that it stays a letter", RegText.Ps("' \u2018 \u2019 \u201A \u201B \" \u201C \u201D \u201E $x `") == "'\'\' \u2018\u2018 \u2019\u2019 \u201A\u201A \u201B\u201B \" \u201C \u201D \u201E $x `'" && RegText.Ps("\n ' \u201A \u201B \" \u201C \u201D \u201E $x `") == "\"`n ' \u201A \u201B `\" `\u201C `\u201D `\u201E `$x ``\"", RegText.Ps("\u201A\u201B") + " " + RegText.Ps("\n\u201C\u201D\u201E"));
		// (reg.exe keeps the letters for a REG_NONE, whatever they look like)
		Command(System32("reg.exe"), "add \"" + RegKeys.Short(reg) + "\" /v letters /t REG_NONE /d 0102 /f");
		RegVal? wrote = RegKeys.Value(reg, "letters", out _), meant = RegFile.Parse(NotesReg.FromBatch("reg add HKCU\\x /v letters /t REG_NONE /d 0102 /f").Text!).Wishes[^1].Value;
		t.Check("reg.exe has no words for the bytes of a REG_NONE", RegText.RegExe(reg, none[2]) == null && wrote?.Data.Length == 10 && RegVal.Same(wrote, meant), RegText.Hex(wrote?.Data ?? Array.Empty<byte>()) + " | " + RegText.Hex(meant?.Data ?? Array.Empty<byte>()));
		t.Check("what a line cannot hold is not offered", RegText.RegExe(from, RegVal.Of("x", "one\r\ntwo")) == null && RegText.RegExe(from, new RegVal("x", 1u, U("open"))) == null && RegText.RegExe(from, RegVal.Of("x", new string('a', 7990))) == null && RegText.RegExe(from, RegVal.Of("x", new string('"', 3000))) == null && RegText.RegExe(from, none[0]) == null);
		t.Check("a command that was copied here is understood again", RegKeys.Parse(RegText.RegExe(from, all[1])!) is (string back, "plain") && back == from && RegKeys.Parse(RegText.RegExe(from, all[6])!)?.Value == "signs");
	}

	// ----- a whole key as a script: what it makes is the key it was made from

	private static void Scripts(AppsDiagnostics.Test t)
	{
		string at = _top + @"\script & more";
		foreach ((string key, RegVal v) in new[] { ("", RegVal.Of("", "default")), ("", RegVal.Of("percent", "%PATH% 100%")), ("", RegVal.Of("multi", new[] { "one two", "%TEMP%" })), ("\\in [a] %x%", RegVal.Of("dw", 7u)), ("\\in [a] %x%", RegVal.Of("quote", "say \"hi\" \\")), ("\\in [a] %x%\\empty", RegVal.Of("Ελ", "αβ")), ("\\second", new RegVal("bin", 3u, new byte[] { 0, 1, 255 })),
			("\\second", RegVal.Of("two quoted", "\"C:\\x.exe\" \"http://x?a=1&ver\"")), ("\\second", RegVal.Of("one quote", "5\" disk")), ("\\second", RegVal.Of("quoted percent", "\"%PATH%\" \\\\%TEMP%\\")), ("\\second", RegVal.Of("percent after a stroke", "D:\\x\\%USERNAME%")), ("\\%x%\\below", RegVal.Of("%y%", "z")),
			("\\AES 128/128", RegVal.Of("Enabled", 0u)), ("\\AES 128/128", RegVal.Of("", "text/html")), ("\\\"%q%\" & (co)\\in it", RegVal.Of("a/b", "c")), ("\\bytes", new RegVal("no bytes", 3u, Array.Empty<byte>())), ("\\bytes", new RegVal("nothing", 0u, Array.Empty<byte>())) })
		{
			RegKeys.Create(at + key);
			RegKeys.Set(at + key, v);
		}
		RegKeys.Create(at + "\\%empty%");   // (made by a line of its own)
		RegKeys.Create(at + "\\one/two");
		RegBranch was = RegKeys.Branch(at, new List<string>(), out _)!;
		static string Flat(RegBranch b, string from = "") => string.Concat(b.Values.OrderBy(v => v.Name, StringComparer.Ordinal).Select(v => from + "|" + v.Name + "|" + v.Type + "|" + Convert.ToHexString(v.Data) + "\n")) + string.Concat(b.Subs.OrderBy(k => k.Name, StringComparer.Ordinal).Select(k => from + "\\" + k.Name + "\n" + Flat(k, from + "\\" + k.Name)));
		foreach (bool ps in new[] { true, false })
		{
			if (!ps)
			{
				RegKeys.Delete(at + "\\bytes");   // (reg.exe has no words for a value without bytes)
				was = RegKeys.Branch(at, new List<string>(), out _)!;
			}
			string file = Path.Combine(t.Out, ps ? "key.ps1" : "key.cmd");
			int e = RegFile.Script(at, file, ps, null, new List<string>(), out int left);
			RegKeys.Delete(at);
			(int exit, string told) = ps ? Command(System32(@"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -ExecutionPolicy Bypass -File \"" + file + "\"") : Command(System32("cmd.exe"), "/d /s /c \"\"" + file + "\"\"");
			RegBranch? now = RegKeys.Branch(at, new List<string>(), out _);
			t.Check("a whole key as " + (ps ? "a script for PowerShell" : "commands for reg.exe"), e == 0 && left == 0 && now != null && Flat(now) == Flat(was), exit + " " + told + (now == null ? " no key" : Flat(now) == Flat(was) ? "" : "\n" + Flat(was) + "---\n" + Flat(now)));
		}
		using StringWriter few = new StringWriter();
		RegFile.Script(at, few, false, new List<RegVal> { RegVal.Of("only", "x"), RegVal.Of("& lines", "one\r\ntwo") }, new List<string>(), out int missed);
		string[] said = few.ToString().Split("\r\n");
		t.Check("what does not fit into a command is told", missed == 1 && said.Count(l => l.StartsWith("rem left out", StringComparison.Ordinal) && l.EndsWith("& lines", StringComparison.Ordinal)) == 1);
		t.Check("only the chosen values", said.Count(l => l.Contains(" /v ")) == 1);
		// (one that is stopped, and one whose place is taken by a folder)
		string never = Path.Combine(t.Out, "never.ps1"), taken = Path.Combine(t.Out, "cut");
		Directory.CreateDirectory(taken);
		int stopped = RegFile.Script(at, never, true, null, new List<string>(), out _, new CancellationToken(true));
		bool fails = false;
		try { RegFile.Script(at, taken, true, null, new List<string>(), out _); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { fails = true; }
		t.Check("a script is there as a whole or not at all", stopped == 0 && fails && !File.Exists(never) && !File.Exists(never + ".part") && !File.Exists(taken + ".part"));
	}

	// A registry file said as commands in the notes, and read back from them. In memory.
	private static void Notes(AppsDiagnostics.Test t)
	{
		const string key = "HKEY_LOCAL_MACHINE\\SOFTWARE\\Example";
		string file = NotesReg.Head + "\n\n[" + key + "]\n\"Enabled\"=dword:00000001\n\"\u201Alow\u2018\"=\"\u201B; \u201C\u201Ex\u201D\u2019\"\n\"none\"=hex(0):01,02\n\n[" + key + "\\RC4 128/128]\n\"Enabled\"=-\n@=-\n\"it's\"=\"x\"\n\n[-" + key + "\\it's/gone]\n\n[" + key + "\\On/ly made]\n";
		static string Flat(string? s) => string.Join("\n", RegFile.Parse(s ?? "").Wishes.Select(w => w.Path + "|" + w.Away + "|" + w.Name + "|" + w.Value?.Type + "|" + (w.Value == null ? "" : Convert.ToHexString(w.Value.Data))));
		NotesMade ps = NotesReg.ToPowerShell(file), cmd = NotesReg.ToBatch(file), fromPs = NotesReg.FromPowerShell(ps.Text!), fromCmd = NotesReg.FromBatch(cmd.Text!);
		t.Check("a registry file as PowerShell and back, with / in the names of its keys", Flat(fromPs.Text) == Flat(file) && !ps.Text!.Contains("PropertyType None", StringComparison.Ordinal), ps.Word + " " + fromPs.Word + "\n" + (Flat(fromPs.Text) == Flat(file) ? "" : Flat(file) + "\n---\n" + Flat(fromPs.Text) + "\n---\n" + ps.Text));
		t.Check("and as commands, without the bytes that reg.exe has no words for", Flat(fromCmd.Text) == string.Join("\n", Flat(file).Split('\n').Where(l => !l.Contains("|none|", StringComparison.Ordinal))) && cmd.Text!.Contains("REM reg.exe cannot say this: \"none\"", StringComparison.Ordinal), cmd.Word + " " + fromCmd.Word);
		NotesMade odd = NotesReg.ToPowerShell(NotesReg.Head + "\n\n[" + key + "]\n\"a\"=hex(5):01,02,03,04\n\"b\"=dword:00000001\n");
		t.Check("what PowerShell cannot say is a remark there", odd.Text!.Contains("# PowerShell cannot say this: \"a\"", StringComparison.Ordinal) && odd.Text.Contains("-Name 'b'", StringComparison.Ordinal) && !odd.Text.Contains("reg.exe", StringComparison.Ordinal), odd.Word);
	}

	// ----- what is known of keys, and who may do what

	private static void Known(AppsDiagnostics.Test t)
	{
		List<string> all = RegKnown.All.ToList(), words = all.Select(k => RegKnown.Of(k) ?? "").ToList();
		t.Check("a sentence for the keys one knows", RegKnown.Count >= 40 && words.All(w => w.Length is > 10 and < 130 && w.EndsWith('.') && !w.Contains('{')), RegKnown.Count + " keys, " + all.Count(RegKeys.Exists) + " of " + all.Count + " addresses are on this PC");
		t.Check("the same key in other places", RegKnown.Of(@"HKEY_LOCAL_MACHINE\SYSTEM\ControlSet001\Services\Spooler") == RegKnown.Of(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Spooler") && RegKnown.Of(@"HKEY_USERS\S-1-5-21-1\Control Panel\Mouse") == RegKnown.Of(@"HKEY_CURRENT_USER\Control Panel\Mouse")
			&& RegKnown.Of(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run") is string you && you.Contains("you sign") && RegKnown.Of(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run")!.Contains("32 bits") && RegKnown.Of(_top) == null && RegKnown.Of(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Spooler\Parameters") == null);
		RegRights.Now mine = RegRights.Of(_top), run = RegRights.Of(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Run"), none = RegRights.Of(_top + @"\not there");
		t.Check("who may do what", mine.Error == null && mine.Change && mine.Owner.Length > 0 && mine.All.Any(e => e.Who.StartsWith("Windows itself", StringComparison.Ordinal) && e.May == "Everything") && run.All.Any(e => e.Who.Contains("Users") && !e.Change) && none.Error != null,
			"own: " + mine.Owner + ": " + string.Join("; ", mine.All.Select(e => e.Who + " " + e.May + " " + e.Where + " " + e.From)) + " | Run: " + run.Owner + ": " + string.Join("; ", run.All.Select(e => e.Who + " " + e.May + " " + e.Where)));
	}

	// ----- what was found in the fourth review

	// Keys that may be changed while their rights may not, and a list in which nobody stands.
	private static void Refused(AppsDiagnostics.Test t)
	{
		RegJournal j = RegJournal.Now;
		string at = _top + @"\refused", app = at + "\\app", tree = at + "\\tree", nobody = at + "\\nobody";
		foreach (string k in new[] { app, tree + "\\a", tree + "\\b", nobody })
		{
			RegKeys.Create(k);
			RegKeys.Set(k, RegVal.Of("v", 1u));
		}
		// (read, write and delete for everyone, and for the owner no more than that)
		const string most = "(A;CI;KRKWSD;;;WD)(A;;KRKWSD;;;OW)";
		Rights(app, "D:P" + most);
		bool shut = RegKeys.Open(app, 0x40000, out nint open) == RegKeys.Denied;
		if (!shut && open != 0)
		{
			RegKeys.Close(open);
		}
		RegBranch before = RegKeys.Branch(app, new List<string>(), out _)!;
		string? e = j.Do("import over it", RegJournal.Plan(RegFile.Parse("Windows Registry Editor Version 5.00\n\n[-" + app + "]\n\n[" + app + "]\n\"a\"=\"1\"\n").Wishes));
		bool did = e == null && RegKeys.Value(app, "v", out _) == null && RegKeys.Value(app, "a", out _) != null;
		RegJournal.Answer back = j.Undo();
		t.Check("a key whose rights may not be changed can be put back", shut && did && back is { Error: null, Conflict: null } && RegBranch.Same(RegKeys.Branch(app, new List<string>(), out _), before), shut + " " + did + " " + e + back.Error);

		try
		{
			Rights(tree + "\\a", "D:P(A;CI;KA;;;WD)(A;;KR;;;BG)");
			Rights(tree + "\\b", "D:P(A;CI;KA;;;WD)");
			Rights(tree, "D:P" + most);
			string[] keys = { tree, tree + "\\a", tree + "\\b" }, had = keys.Select(Rights).ToArray();
			// (somebody shuts it when it has been asked about already and one key has gone)
			int looked = 0;
			RegKeys.QaNames = l =>
			{
				if (l.Contains("b") && l.Contains("a") && ++looked == 2)
				{
					Rights(tree + "\\b", "D:P(A;;KR;;;WD)");
				}
			};
			string? no = j.Do("delete the tree", new[] { RegStep.Key(tree, null) });
			RegKeys.QaNames = null;
			string[] has = keys.Select(Rights).ToArray();
			t.Check("what was deleted until then comes back with its own rights when Windows refuses the rest", no != null && had[1].Contains(";BG)") && has.SequenceEqual(had) && RegKeys.Value(tree + "\\a", "v", out _) != null, no + " " + string.Join(" | ", had) + " is " + string.Join(" | ", has));
		}
		finally
		{
			RegKeys.QaNames = null;
			Rights(tree + "\\b", "D:P(A;;KA;;;WD)");
		}

		try
		{
			Rights(nobody, "D:P");
			RegRights.Now none = RegRights.Of(nobody), all = RegRights.Of(new System.Security.AccessControl.RawSecurityDescriptor("O:BAG:BA"), true, true);
			t.Check("a list in which nobody stands is not one that is not there", none is { Error: null, Open: false, Read: false, All.Count: 0 } && all is { Open: true, All.Count: 0 } && !RegRights.Of(new System.Security.AccessControl.RawSecurityDescriptor("O:BAG:BAD:"), true, true).Open, none.ToString());
		}
		finally
		{
			Rights(nobody, "D:P(A;;KA;;;WD)");
		}

		// (a change that Windows refuses after it was written down: what could be done again still can, also for who reads the journal anew)
		string put = at + "\\redo", below = put + "\\below";
		RegKeys.Create(below);
		RegKeys.Set(below, RegVal.Of("v", 1u));
		j.Do("below", new[] { RegStep.Value(below, "v", RegVal.Of("v", 2u)) });
		j.Do("above", new[] { RegStep.Value(put, "u", RegVal.Of("u", 1u)) });
		j.Undo();
		j.Undo();
		string? refused = j.Do("refused", new[] { RegStep.Value(put + "\\is not there", "x", RegVal.Of("x", 1u)) });
		string? one = j.Next.Redo, anew = new RegJournal(RegJournal.Folder).Next.Redo;
		RegKeys.Delete(below);
		Rights(put, "D:P(A;;KR;;;WD)");   // (so that the key cannot be made again for its value)
		RegJournal.Answer forced = j.Redo(anyway: true);
		Rights(put, "D:P(A;CI;KA;;;WD)");
		RegJournal fresh = new RegJournal(RegJournal.Folder);
		string? two = j.Next.Redo, again = fresh.Next.Redo;
		RegKeys.Create(below);
		RegKeys.Set(below, RegVal.Of("v", 1u));
		fresh.Redo();
		t.Check("a change that was refused takes nothing from what can be done again", refused != null && one == "below" && anew == "below" && forced.Error != null && two == "below" && again == "below" && fresh.Next.Redo == "above", refused + " " + one + ", " + anew + "; " + forced.Error + " " + two + ", " + again + ", then " + fresh.Next.Redo);
		// (at once: when a run is stopped later, nothing is left here that other programs cannot delete)
		t.Check("keys with few rights can be deleted", RegKeys.Delete(at) == 0 && !RegKeys.Exists(at));
	}

	// A key has a class that nobody sees, and may be one that goes when Windows ends.
	private static void Kinds(AppsDiagnostics.Test t)
	{
		string at = _top + @"\kinds", key = at + "\\passing";
		RegKeys.Create(at);
		string word = new string('c', 200);
		int made = RegKeys.Create(key, word, passing: true) | RegKeys.Create(key + "\\below", "b") | RegKeys.Create(at + "\\stays", "a class");
		RegKeys.Set(key, RegVal.Of("v", 1u));
		static bool Passing(string path)
		{
			// (Windows makes no lasting key below one that goes: asked of .NET)
			using Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path.Substring(path.IndexOf('\\') + 1), true)!;
			try { k.CreateSubKey("try", true, Microsoft.Win32.RegistryOptions.None).Dispose(); } catch (IOException) { return true; }
			k.DeleteSubKey("try");
			return false;
		}
		RegBranch before = RegKeys.Branch(at, new List<string>(), out _)!;
		bool read = before is { Class: "", Volatile: false } && before.Sub("passing") is { Volatile: true } p && p.Class == word && p.Sub("below") is { Class: "b", Volatile: true } && before.Sub("stays") is { Class: "a class", Volatile: false } && Passing(key) && !Passing(at + "\\stays");
		string? e = RegJournal.Now.Do("delete kinds", new[] { RegStep.Key(key, null) }) ?? RegJournal.Now.Do("delete kinds", new[] { RegStep.Key(at + "\\stays", null) });
		bool gone = !RegKeys.Exists(key);
		RegJournal j = new RegJournal(RegJournal.Folder);   // (from the file)
		j.Undo();
		j.Undo();
		RegBranch now = RegKeys.Branch(at, new List<string>(), out _)!;
		t.Check("a key comes back with its class, and one that goes with Windows as such a one", made == 0 && read && e == null && gone && now.Sub("passing") is { Volatile: true } q && q.Class == word && q.Sub("below")?.Class == "b" && now.Sub("stays") is { Class: "a class", Volatile: false } && Passing(key) && !Passing(at + "\\stays") && RegBranch.Same(now, before), $"{made} {read} {e} {gone} {now.Sub("passing")?.Class.Length} {now.Sub("passing")?.Volatile}");
		// what was written before there was this: the name, the rights, the values, the keys
		byte[] old = RegPack.Bytes(w =>
		{
			RegPack.Text(w, "old");
			w.Write(3);
			w.Write(new byte[] { 7, 8, 9 });
			w.Write(1);
			RegPack.Put(w, RegVal.Of("v", 5u));
			w.Write(1);
			RegPack.Text(w, "below");
			w.Write(0);
			w.Write(0);
			w.Write(0);
		});
		using BinaryReader r = new BinaryReader(new MemoryStream(old), Encoding.Unicode);
		RegBranch b = RegPack.Branch(r);
		t.Check("branches that were written before are read as ever", r.BaseStream.Position == old.Length && b is { Name: "old", Guard.Length: 3, Class: "", Volatile: false, Values.Count: 1, Subs: [{ Name: "below", Guard: null }] } && RegPack.Bytes(w => RegPack.Put(w, b)).AsSpan().SequenceEqual(old));
	}

	// Names as Windows may give them: with a zero inside, twice, in other letters than somebody writes them.
	private static void Names(AppsDiagnostics.Test t)
	{
		string at = _top + @"\names";
		void Anew()
		{
			foreach (string k in new[] { "a", "odd", "z" })
			{
				RegKeys.Create(at + "\\" + k);
			}
			RegKeys.Set(at + "\\a", RegVal.Of("v", 1u));
			RegKeys.Set(at, RegVal.Of("v", 1u));
		}
		Anew();
		bool All() => new[] { "a", "odd", "z" }.All(k => RegKeys.Exists(at + "\\" + k));
		try
		{
			// (no such key is made: Windows is only said to have named one)
			RegKeys.QaNames = n => { if (n.Contains("odd") && n.Contains("z")) { n.Add("odd\0name"); } };
			List<string> unread = new List<string>();
			RegBranch b = RegKeys.Branch(at, unread, out _)!;
			string? no = RegJournal.Now.Do("delete names", new[] { RegStep.Key(at, null) });
			bool kept = All() && RegKeys.Value(at, "v", out _) != null;
			bool shut = !RegKeys.Exists(at + "\\odd\0name") && RegKeys.Delete(at + "\\odd\0name") != 0 && RegKeys.Set(at, RegVal.Of("v\0more", 9u)) != 0 && RegKeys.Unset(at, "v\0more") != 0 && RegKeys.Value(at, "v\0more", out _) == null && RegKeys.Create(at + "\\new\0er") != 0 && !RegKeys.Exists(at + "\\new");
			t.Check("a name with a zero in it is never taken for the shorter one, and its key is not deleted", unread.Count == 1 && b.Subs.Count == 3 && no != null && no.Contains("cannot be read") && kept && shut && All() && RegText.Number(RegKeys.Value(at, "v", out _)!) == 1UL, unread.Count + " " + no);
			RegSearch s = new RegSearch("odd", RegHow.Text, true, true, true);
			List<RegHit> hits = Search(s, at);
			t.Check("a search passes it over", s.Looked == 4L && hits.Count == 1, s.Looked + " looked at, " + hits.Count + " found");

			// one that somebody else has just deleted, and one that is there and was not named
			RegKeys.QaNames = n => { if (n.Contains("odd") && n.Contains("z")) { n.Insert(0, "just gone"); n.Remove("z"); } };
			int e = RegKeys.Delete(at);
			bool left = e != 0 && RegKeys.Exists(at) && !RegKeys.Exists(at + "\\odd") && RegKeys.Exists(at + "\\z");
			Anew();
			RegKeys.QaNames = n => { if (n.Contains("odd") && n.Contains("z")) { n.Insert(0, "just gone"); } };
			int all = RegKeys.Delete(at);
			t.Check("deleting goes on behind a key that is gone, and says when something is left", left && all == 0 && !RegKeys.Exists(at), e + " " + all);

			// twice
			Anew();
			List<string> four = new List<string>();
			foreach (string n in new[] { "a", "b", "b", "c" })
			{
				RegKeys.Add(four, n);
			}
			RegKeys.QaNames = n => { if (n.Contains("odd") && n.Contains("z")) { n.Add("odd"); } };
			RegTree tree = new RegTree(System.Windows.Threading.Dispatcher.CurrentDispatcher);
			RegTree.Node? node = null;
			tree.Reach(at, n => node = n);
			t.Until(() => node != null);
			bool open = false, again = false;
			tree.Open(node!, () => open = true);
			t.Until(() => open);
			int first = node!.Kids!.Count;
			RegKeys.Create(at + "\\later");
			tree.Again(at, () => again = true);
			t.Until(() => again);
			t.Check("a name that comes twice does not stop the tree", string.Concat(four) == "abc" && first == 3 && again && node.Kids!.Select(k => k.Name).SequenceEqual(new[] { "a", "later", "odd", "z" }), string.Join(", ", node.Kids!.Select(k => k.Name)));
		}
		finally
		{
			RegKeys.QaNames = null;
		}

		RegKeys.Set(at, RegVal.Of("MyValue", 1u));
		string? w = RegJournal.Now.Do("import letters", RegJournal.Plan(RegFile.Parse("Windows Registry Editor Version 5.00\n\n[" + at + "]\n\"myvalue\"=-\n").Wishes));
		bool away = RegKeys.Value(at, "MyValue", out _) == null;
		string had = RegJournal.Now.All[^1].Steps[0].Was?.Name ?? "";
		RegJournal.Now.Undo();
		t.Check("a value comes back under its own name, not as the file has it", w == null && away && had == "MyValue" && RegKeys.Values(at, out _).Exists(v => v.Name == "MyValue"), had);
	}

	// One key under two addresses, and keys that are links.
	private static void Spellings(AppsDiagnostics.Test t)
	{
		static List<RegFile.Wish> Of(string s) => RegFile.Parse("Windows Registry Editor Version 5.00\n\n" + s).Wishes;
		string name = "Win81Layer-RegTest-" + Guid.NewGuid().ToString("N").Substring(0, 10), mine = @"HKEY_CURRENT_USER\Software\Classes\" + name, seen = @"HKEY_CLASSES_ROOT\" + name;
		RegJournal j = RegJournal.Now;
		try
		{
			RegKeys.Create(mine);
			List<RegFile.Wish> two = Of("[" + seen + "\\shell]\n\"one\"=\"1\"\n\n[" + mine + "\\shell]\n\"two\"=\"2\"\n"), placed = new List<RegFile.Wish>();
			List<RegStep> steps = RegJournal.Plan(two, placed);
			List<RegOther> show = RegDiff.Preview(placed, steps);
			string? e = j.Do("two spellings", steps);
			bool both = RegKeys.Value(mine + "\\shell", "one", out _) != null && RegKeys.Value(mine + "\\shell", "two", out _) != null;
			RegJournal.Answer back = j.Undo();
			t.Check("a key that a file names in two ways gets what stands under both", steps.Count == 1 && e == null && both && back is { Error: null, Conflict: null } && !RegKeys.Exists(mine + "\\shell") && show.Count == 3 && show.All(o => o.What == RegDiff.New && o.Path == mine + "\\shell"), steps.Count + " steps, " + e + " " + string.Join(", ", show.Select(o => o.What + " " + RegKeys.Short(o.Path) + " " + o.Name)));
			RegKeys.Set(mine, RegVal.Of("old", 1u));
			e = j.Do("away and back", RegJournal.Plan(Of("[-" + seen + "]\n\n[" + mine + "]\n\"a\"=\"1\"\n")));
			bool anew = RegKeys.Values(mine, out _).Select(v => v.Name).SequenceEqual(new[] { "a" });
			j.Undo();
			e ??= j.Do("value away", RegJournal.Plan(Of("[" + seen + "]\n\"old\"=-\n\"never was\"=-\n")));
			bool gone = RegKeys.Value(mine, "old", out _) == null;
			j.Undo();
			t.Check("one that is deleted under one address and made under the other", e == null && anew && gone && RegKeys.Value(mine, "old", out _) != null && RegKeys.Value(mine, "a", out _) == null, e ?? "");
			// (only planned: this one would be everybody's)
			List<RegStep> repair = RegJournal.Plan(Of("[HKEY_CURRENT_USER\\Software\\Classes\\.txt]\n\n[-HKEY_CURRENT_USER\\Software\\Classes\\.txt]\n\n[HKEY_CLASSES_ROOT\\.txt]\n@=\"zz\"\n")), own = RegJournal.Plan(Of("[HKEY_CURRENT_USER\\Software\\Classes\\.txt]\n\n[HKEY_CLASSES_ROOT\\.txt]\n@=\"zz\"\n"));
			t.Check("where a line lands follows from the lines before it", repair[^1] is { Act: RegAct.Value, Path: @"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\.txt" } && own.Count == 1 && RegKeys.Below(own[0].Path, @"HKEY_CURRENT_USER\Software\Classes\.txt"), string.Join(", ", repair.Concat(own).Select(s => s.Act + " " + RegKeys.Short(s.Path))));
		}
		finally
		{
			RegKeys.Delete(mine);
		}

		// a link that every Windows has, only looked at
		const string above = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Hardware Profiles", link = above + "\\Current";
		RegBranch itself = RegKeys.Branch(link, new List<string>(), out _)!, behind = RegKeys.Branch(link, new List<string>(), out _, link: false)!, everything = RegKeys.Branch(above, new List<string>(), out _)!;
		RegSearch at = new RegSearch("zqxj-not-there-4711", RegHow.Text, true, true, true), over = new RegSearch("zqxj-not-there-4711", RegHow.Text, true, true, true);
		Search(at, link);
		Search(over, above);
		t.Check("what is open is looked at also when it is a link, and links below it are not followed", RegKeys.HoldsLink(itself) && itself.Subs.Count == 0 && !RegKeys.HoldsLink(behind) && behind.Size().Keys > 0 && at.Looked == behind.Size().Keys + 1 && over.Looked == everything.Size().Keys + 1, at.Looked + " keys behind the link, " + over.Looked + " above it");
	}

	// ----- changes, back and forth

	private static void Changes(AppsDiagnostics.Test t)
	{
		string at = _top + @"\work";
		RegKeys.Create(at);
		for (int i = 0; i < 12; i++)
		{
			string k = at + "\\k" + i + (i % 3 == 0 ? "\\inner\\more" : "");
			RegKeys.Create(k);
			foreach (RegVal v in Strange().Skip(i * 3).Take(5))
			{
				RegKeys.Set(k, v);
			}
		}
		RegBranch Now() => RegKeys.Branch(at, new List<string>(), out _)!;
		RegBranch first = Now();
		Random dice = new Random(20270101);
		List<RegBranch> states = new List<RegBranch> { first };
		List<RegVal> stock = Strange();
		List<string> errors = new List<string>();
		Stopwatch sw = Stopwatch.StartNew();
		List<string> AllKeys(RegBranch b, string p) => b.Subs.SelectMany(s => AllKeys(s, p + "\\" + s.Name).Prepend(p + "\\" + s.Name)).ToList();
		for (int i = 0; i < 300; i++)
		{
			RegBranch now = states[^1];
			List<string> keys = AllKeys(now, at);
			string key = keys.Count == 0 ? at : keys[dice.Next(keys.Count)];
			List<RegVal> values = RegKeys.Values(key, out _);
			RegVal one = stock[dice.Next(stock.Count)];
			string? e;
			switch (dice.Next(9))
			{
			case 0: e = RegJournal.Now.Do("new key", new[] { RegStep.Key(key + "\\n" + i, new RegBranch("n" + i)) }); break;
			case 1 when keys.Count > 4: e = RegJournal.Now.Do("delete key", new[] { RegStep.Key(key, null) }); break;
			case 2 when key != at: e = RegJournal.Now.Do("rename key", new[] { RegStep.Renamed(key, "r" + i) }); break;
			case 3 when values.Count > 0: e = RegJournal.Now.Do("delete value", new[] { RegStep.Value(key, values[dice.Next(values.Count)].Name, null) }); break;
			case 4 when values.Count > 0:
				RegVal v = values[dice.Next(values.Count)];
				string to = v.Name.Any(char.IsLetter) && dice.Next(2) == 0 ? v.Name.ToUpperInvariant() == v.Name ? v.Name.ToLowerInvariant() : v.Name.ToUpperInvariant() : "renamed " + i;
				e = RegJournal.Now.Do("rename value", new[] { RegStep.Value(key, v.Name, null), RegStep.Value(key, to, v with { Name = to }) });
				break;
			case 5:
				e = RegJournal.Now.Do("several", Enumerable.Range(0, 5).Select(n => RegStep.Value(key, "s" + n, RegVal.Of("s" + n, (uint)(i * n)))).Append(RegStep.Key(key + "\\branch" + i, Made(i))));
				break;
			default: e = RegJournal.Now.Do("value", new[] { RegStep.Value(key, one.Name, one) }); break;
			}
			if (e != null)
			{
				errors.Add(i + ": " + e);
			}
			states.Add(Now());
		}
		int done = RegJournal.Now.All.Count;
		t.Check("a random series of 300 changes", errors.Count == 0 && done > 200, done + " that changed something, " + (sw.ElapsedMilliseconds / 300.0).ToString("0.0") + " ms each with its look at everything " + string.Join("; ", errors.Take(4)));
		RegBranch last = states[^1];
		// (as after the program was closed and opened again)
		RegJournal again = new RegJournal(RegJournal.Folder);
		sw.Restart();
		int undone = 0;
		RegJournal.Answer a;
		for (a = again.Undo(); a.Done != null && a.Error == null && a.Conflict == null; a = again.Undo())
		{
			undone++;
		}
		if (a.Done != null)
		{
			t.Note("     stopped at: " + a.Error + " / " + a.Conflict + ": " + string.Join("; ", a.Done.Steps.Select(s => s.Act + " " + RegKeys.Short(s.Path) + " [" + s.Name + "] is " + RegText.Show(RegKeys.Value(s.Path, s.Name, out _), 40) + ", was " + RegText.Show(s.Was, 40) + ", became " + RegText.Show(s.Is, 40))));
		}
		t.Check("undone one by one: exactly the first state", RegBranch.Same(Now(), first) && undone == done, undone + " undone by a journal that was opened anew, " + (sw.ElapsedMilliseconds / (double)Math.Max(1, undone)).ToString("0.0") + " ms each; left: " + string.Join("; ", RegDiff.Of(first, Now(), at).Take(4)));
		RegJournal third = new RegJournal(RegJournal.Folder);
		int redone = 0;
		for (a = third.Redo(); a.Done != null && a.Error == null && a.Conflict == null; a = third.Redo())
		{
			redone++;
		}
		t.Check("done again: exactly the last state", RegBranch.Same(Now(), last) && redone == done, redone + " redone; left: " + string.Join("; ", RegDiff.Of(last, Now(), at).Take(4)));

		// one change out of the middle, and something else that came in between
		RegJournal j = third;
		string put = at + "\\put back";
		j.Do("new key", new[] { RegStep.Key(put, new RegBranch("put back")) });
		j.Do("one", new[] { RegStep.Value(put, "v", RegVal.Of("v", 1u)) });
		long id = j.All[^1].Id;
		j.Do("other", new[] { RegStep.Value(put, "w", RegVal.Of("w", 2u)) });
		j.PutBack(id);
		t.Check("one change put back by itself", RegKeys.Value(put, "v", out _) == null && RegKeys.Value(put, "w", out _) != null && j.All.Find(c => c.Id == id)!.PutBack);
		j.Undo();
		t.Check("and that undone", RegText.Number(RegKeys.Value(put, "v", out _)!) == 1UL && !j.All.Find(c => c.Id == id)!.PutBack);
		RegKeys.Set(put, RegVal.Of("v", 77u));   // (somebody else)
		RegJournal.Answer c1 = j.PutBack(id);
		t.Check("what somebody else has changed is asked about", c1.Conflict != null && RegText.Number(RegKeys.Value(put, "v", out _)!) == 77UL);
		j.PutBack(id, anyway: true);
		bool gone = RegKeys.Value(put, "v", out _) == null;
		j.Undo();
		t.Check("and is not lost when it is done anyway", gone && RegText.Number(RegKeys.Value(put, "v", out _)!) == 77UL);

		// something Windows refuses in the middle: nothing is changed
		RegBranch before = Now();
		string? refused = j.Do("half", new[] { RegStep.Value(put, "v", RegVal.Of("v", 5u)), RegStep.Value(put, "x", RegVal.Of("x", 5u)), RegStep.Value(at + "\\is not there", "x", RegVal.Of("x", 1u)) });
		t.Check("a change is done as a whole or not at all", refused != null && RegBranch.Same(Now(), before) && new RegJournal(RegJournal.Folder).All.TrueForAll(c => c.What != "half"), refused ?? "");
		string? denied = j.Do("denied", new[] { RegStep.Value(@"HKEY_LOCAL_MACHINE\SAM\Nothing of this name", "x", RegVal.Of("x", 1u)) });
		t.Check("told in words when it does not work", denied is { Length: > 10 }, denied ?? "");

		// a large branch lies in a file of its own
		string heavy = at + "\\heavy";
		RegKeys.Create(heavy);
		byte[] mega = new byte[1_000_000];
		for (int i = 0; i < 6; i++)
		{
			new Random(i).NextBytes(mega);
			RegKeys.Create(heavy + "\\p" + i);
			RegKeys.Set(heavy + "\\p" + i, new RegVal("b", 3u, mega));
		}
		before = Now();
		sw.Restart();
		string? big = j.Do("delete large", new[] { RegStep.Key(heavy, null) });
		long took = sw.ElapsedMilliseconds;
		bool went = !RegKeys.Exists(heavy);
		RegJournal.Answer u = new RegJournal(RegJournal.Folder).Undo();
		t.Check("6 MB deleted and brought back", big == null && went && u.Error == null && RegBranch.Same(Now(), before) && Directory.GetFiles(Path.Combine(RegJournal.Folder, "branches")).Length > 0, took + " ms, journal " + new FileInfo(Path.Combine(RegJournal.Folder, "changes.log")).Length / 1024 + " KB");
		RegKeys.Delete(heavy);
	}

	private static RegBranch Made(int i)
	{
		RegBranch b = new RegBranch("branch" + i), c = new RegBranch("below");
		b.Values.Add(RegVal.Of("a", "b"));
		c.Values.Add(RegVal.Of("", (uint)i));
		b.Subs.Add(c);
		return b;
	}

	// Two processes with one journal, what stands in two hives at once, and keys with permissions of their own.
	private static void Together(AppsDiagnostics.Test t)
	{
		string at = _top + @"\together";
		RegKeys.Create(at);
		RegJournal one = new RegJournal(RegJournal.Folder), two = new RegJournal(RegJournal.Folder);
		_ = (one.All.Count, two.All.Count);
		one.Do("by one", new[] { RegStep.Value(at, "one", RegVal.Of("one", 1u)) });
		two.Do("by two", new[] { RegStep.Value(at, "two", RegVal.Of("two", 2u)) });
		one.Do("by one again", new[] { RegStep.Value(at, "three", RegVal.Of("three", 3u)) });
		bool all = new[] { one, two }.All(x => x.All.TakeLast(3).Select(c => c.What).SequenceEqual(new[] { "by one", "by two", "by one again" }));
		bool apart = one.All.Select(c => c.Id).Distinct().Count() == one.All.Count;
		two.Undo();
		two.Undo();
		t.Check("two journals of one folder know of each other", all && apart && RegKeys.Values(at, out _).Select(v => v.Name).SequenceEqual(new[] { "one" }), string.Join(", ", two.All.TakeLast(5).Select(c => c.What)));

		// an undo that was asked for anyway and does not work: the change stands as before, and is still the next one
		string a = at + "\\name A", b = at + "\\name B";
		RegKeys.Create(a);
		one.Do("rename it", new[] { RegStep.Renamed(a, "name B") });
		// (a program makes its key again, and one in it that nobody may take away)
		void Kept(string key, bool open)
		{
			RegKeys.Create(key + "\\kept");
			Rights(key + "\\kept", open ? "D:P(A;CI;KA;;;WD)" : "D:P(A;;KR;;;WD)");
		}
		Kept(a, open: false);
		bool Next(bool back, string what) => new[] { one, new RegJournal(RegJournal.Folder) }.All(x => (back ? x.Next.Undo : x.Next.Redo) == what && x.All[^1].What == what && x.All[^1].Done == back);
		RegJournal.Answer asks = one.Undo(), forced = one.Undo(anyway: true);
		bool stands = asks.Conflict != null && forced.Error?.Contains(RegKeys.Why(RegKeys.Denied), StringComparison.Ordinal) == true && RegKeys.Exists(b) && Next(back: true, "rename it");
		Kept(a, open: true);
		RegKeys.Delete(a);
		RegJournal.Answer undone = one.Undo();
		bool again = undone is { Error: null, Conflict: null } && RegKeys.Exists(a) && !RegKeys.Exists(b);
		Kept(b, open: false);
		forced = one.Redo(anyway: true);
		t.Check("an undo that fails leaves the change as done, and the next to undo", stands && again && forced.Error != null && Next(back: false, "rename it"), "undo " + stands + ", then " + again + ", redo " + forced.Error);
		Kept(b, open: true);
		RegKeys.Delete(b);

		// HKEY_CLASSES_ROOT is two hives in one: what was in the user's comes back into the user's
		string name = "Win81Layer-RegTest-" + Guid.NewGuid().ToString("N").Substring(0, 10), mine = @"HKEY_CURRENT_USER\Software\Classes\" + name, seen = @"HKEY_CLASSES_ROOT\" + name, theirs = @"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\" + name;
		try
		{
			RegKeys.Create(mine + "\\shell");
			RegKeys.Set(mine, RegVal.Of("v", "first"));
			RegBranch before = RegKeys.Branch(mine, new List<string>(), out _)!;
			string? e = one.Do("value", new[] { RegStep.Value(seen, "v", RegVal.Of("v", "second")) }) ?? one.Do("a value goes", new[] { RegStep.Value(seen, "v", null) }) ?? one.Do("the key goes", new[] { RegStep.Key(seen, null) });
			bool went = !RegKeys.Exists(mine);
			for (int i = 0; i < 3; i++)
			{
				e ??= one.Undo() is { Error: string no } ? no : null;
			}
			t.Check("what is changed under HKEY_CLASSES_ROOT comes back where it was", e == null && went && RegKeys.Branch(mine, new List<string>(), out _) is RegBranch now && RegBranch.Same(now, before) && !RegKeys.Exists(theirs), e ?? "");
		}
		finally
		{
			RegKeys.Delete(mine);
		}

		// permissions of its own
		string own = at + "\\own";
		string[] keys = { own, own + "\\inner", own + "\\inner\\below", own + "\\more", own + "\\more\\below", own + "\\closed", own + "\\closed\\below" };
		foreach (string k in keys)
		{
			RegKeys.Create(k);
		}
		// (handed down to the keys below: Users on the outer one, guests on one of them, and a third that takes nothing from above)
		foreach ((string path, System.Security.Principal.WellKnownSidType who, bool closed) in new[] { (own, System.Security.Principal.WellKnownSidType.BuiltinUsersSid, false), (own + "\\more", System.Security.Principal.WellKnownSidType.BuiltinGuestsSid, false), (own + "\\closed", System.Security.Principal.WellKnownSidType.BuiltinGuestsSid, true) })
		{
			using Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path.Substring(path.IndexOf('\\') + 1), true)!;
			System.Security.AccessControl.RegistrySecurity s = k.GetAccessControl();
			if (closed)
			{
				s.SetAccessRuleProtection(true, true);
			}
			s.AddAccessRule(new System.Security.AccessControl.RegistryAccessRule(new System.Security.Principal.SecurityIdentifier(who, null), System.Security.AccessControl.RegistryRights.SetValue, System.Security.AccessControl.InheritanceFlags.ContainerInherit, System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
			k.SetAccessControl(s);
		}
		string[] had = keys.Select(Rights).ToArray();
		string? gone = one.Do("with its permissions", new[] { RegStep.Key(own, null) });
		bool away = !RegKeys.Exists(own);
		new RegJournal(RegJournal.Folder).Undo();
		string[] has = keys.Select(Rights).ToArray();
		List<string> differ = keys.Select((k, i) => had[i] == has[i] ? "" : k.Substring(own.Length) + ": " + had[i] + " is " + has[i]).Where(s => s.Length > 0).ToList();
		t.Check("a deleted key comes back with its own permissions, and the keys below with what it hands down", gone == null && away && had.Distinct().Count() > 4 && had[1].Contains(";BU)") && !had[1].Contains(";BG)") && differ.Count == 0, differ.Count == 0 ? had[2] : string.Join("; ", differ));
		t.Check("a number below zero for 64 bits", RegText.Typed("-1", false, wide: true) == ulong.MaxValue && RegText.Typed("-1", false) == 0xFFFFFFFFUL && RegText.Number(RegText.As(RegVal.Of("", "-2"), 11u)) == ulong.MaxValue - 1UL);
	}

	private static void Cut(AppsDiagnostics.Test t)
	{
		// (in memory: a test on this PC writes only a few files)
		byte[] all = File.ReadAllBytes(Path.Combine(RegJournal.Folder, "changes.log"));
		int whole = RegLog.Records(all, out int broken).Count;
		Random dice = new Random(7);
		bool good = broken == 0;
		for (int i = 0; i < 40; i++)
		{
			byte[] left = all.AsSpan(0, dice.Next(1, all.Length)).ToArray();
			int n = RegLog.Records(left, out _).Count;
			List<byte[]> then = RegLog.Records(left.Concat(RegLog.Packed(new byte[] { 1, 2, 3 })).ToArray(), out _);
			good &= then.Count == n + 1 && then[^1].Length == 3 && n <= whole;
		}
		// one byte turned in the middle: only that record is lost
		byte[] turned = all.ToArray();
		turned[all.Length / 2] ^= 0x55;
		int rest = RegLog.Records(turned, out int one).Count;
		t.Check("the journal survives being cut anywhere", good, "40 cuts of " + whole + " records, what is added afterwards is found");
		t.Check("and a damaged place", rest >= whole - 2 && rest < whole && one >= 1, rest + " of " + whole);
		string folder = Path.Combine(t.Out, "cut"), log = Path.Combine(folder, "changes.log");
		Directory.CreateDirectory(folder);
		File.WriteAllBytes(log, all.AsSpan(0, all.Length - 5).ToArray());
		RegLog cut = new RegLog(log);
		int before = cut.All(out _).Count;
		cut.Add(new byte[] { 1, 2, 3 });
		t.Check("a record added to a cut file is found", cut.All(out _) is var added && added.Count == before + 1 && added[^1].Length == 3);
		RegJournal j = new RegJournal(folder);
		t.Check("a cut journal still opens", j.All.Count > 0, j.All.Count + " changes, " + j.Broken + " broken");
	}

	// ----- importing

	private static void Import(AppsDiagnostics.Test t)
	{
		string at = _top + @"\import";
		foreach (string k in new[] { "", "\\old", "\\old\\below", "\\again" })
		{
			RegKeys.Create(at + k);
			RegKeys.Set(at + k, RegVal.Of("keep", 1u));
			RegKeys.Set(at + k, RegVal.Of("change", 1u));
			RegKeys.Set(at + k, RegVal.Of("remove", "x"));
		}
		RegBranch before = RegKeys.Branch(at, new List<string>(), out _)!;
		string file = Path.Combine(t.Out, "import.reg");
		File.WriteAllText(file, "Windows Registry Editor Version 5.00\r\n\r\n[" + at + "]\r\n\"keep\"=dword:00000001\r\n\"change\"=dword:00000002\r\n\"remove\"=-\r\n\"fresh\"=\"new\"\r\n\"was never\"=-\r\n\r\n[-" + at + "\\old]\r\n\r\n[" + at + "\\new\\deep]\r\n@=\"d\"\r\n\r\n[-" + at + "\\again]\r\n\r\n[" + at + "\\again]\r\n\"only\"=\"this\"\r\n\r\n", Encoding.Unicode);
		RegFile.Read_ r = RegFile.Load(file);
		List<RegOther> show = RegDiff.Preview(r.Wishes, RegJournal.Plan(r.Wishes));
		int N(string what) => show.Count(o => o.What == what);
		t.Check("looking at a file changes nothing", RegBranch.Same(RegKeys.Branch(at, new List<string>(), out _), before));
		t.Check("it says what would change", N(RegDiff.New) == 1 + 3 + 1 && N(RegDiff.Other) == 1 && N(RegDiff.Gone) == 1 + 8 + 3 && N(RegDiff.Same) == 2, N(RegDiff.New) + " new, " + N(RegDiff.Other) + " other, " + N(RegDiff.Gone) + " removed, " + N(RegDiff.Same) + " same");
		string? e = RegJournal.Now.Do("import", RegJournal.Plan(r.Wishes));
		RegBranch ours = RegKeys.Branch(at, new List<string>(), out _)!;
		RegJournal.Now.Undo();
		bool back = RegBranch.Same(RegKeys.Branch(at, new List<string>(), out _), before);
		(int exit, _) = Command(System32("reg.exe"), "import \"" + file + "\"");
		t.Check("importing does what reg.exe does", e == null && exit == 0 && RegBranch.Same(ours, RegKeys.Branch(at, new List<string>(), out _)), string.Join("; ", RegDiff.Of(ours, RegKeys.Branch(at, new List<string>(), out _), at).Take(4)) + e);
		t.Check("and is undone as one", back);
	}

	// ----- search

	private static List<RegHit> Search(RegSearch s, string where)
	{
		System.Threading.Tasks.Task all = s.Begin(new[] { where });
		if (!all.Wait(40000))
		{
			// (it would go on beside the next one and slow it down, and it has no time of its own before it ends)
			s.Stop();
			all.Wait(10000);
		}
		return s.Found.ToList();
	}

	private static void Finding(AppsDiagnostics.Test t)
	{
		string at = _top + @"\find";
		for (int i = 0; i < 40; i++)
		{
			RegKeys.Create(at + "\\a" + i % 5 + "\\b" + i);
			RegKeys.Set(at + "\\a" + i % 5 + "\\b" + i, RegVal.Of("filler", "nothing " + i));
		}
		RegKeys.Create(at + "\\a3\\b3\\Needle-key");
		RegKeys.Set(at + "\\a1\\b1", RegVal.Of("the nEEdle name", "x"));
		RegKeys.Set(at + "\\a2\\b2", RegVal.Of("data", "hay NEEDLE hay"));
		RegKeys.Set(at + "\\a2\\b7", RegVal.Of("multi", new[] { "hay", "needles" }));
		RegKeys.Set(at + "\\a2\\b12", new RegVal("open", 2u, U("needle")));
		RegKeys.Set(at + "\\a4\\b4", RegVal.Of("number", 48879u));
		RegKeys.Set(at + "\\a4\\b9", RegVal.Of("number", 48879UL));
		RegKeys.Set(at + "\\a4\\b14", RegVal.Of("number", "48879"));
		RegKeys.Set(at + "\\a4\\b19", RegVal.Of("ΑΥΤΟ", "μια λέξη"));
		int N(string s, RegHow how = RegHow.Text, bool k = true, bool n = true, bool d = true) => Search(new RegSearch(s, how, k, n, d), at).Count;
		int[] got = { N("needle"), N("needle", k: false, d: false), N("needle", n: false, d: false), N("needle", k: false, n: false), N("needle", RegHow.Word), N("48879", RegHow.Number), N("0xBEEF", RegHow.Number), N("48879"), N("λέξη"), N("αυτο"), N("not there at all") };
		t.Check("a search finds what was hidden, and nothing else", got.SequenceEqual(new[] { 5, 1, 1, 3, 4, 2, 2, 1, 1, 1, 0 }), string.Join(",", got));
		List<RegHit> both = Search(new RegSearch("needle", RegHow.Text, true, true, true), _top).Where(h => h.Path.StartsWith(at, StringComparison.Ordinal)).ToList();
		t.Check("each once, with its place", both.Count == 5 && both.Select(h => h.Key).Distinct().Count() == 5 && both.Exists(h => h.Name == null && h.Path.EndsWith("Needle-key", StringComparison.Ordinal)));

		RegKeys.Set(at, new RegVal("large one", 3u, new byte[300_000]));
		string large = Search(new RegSearch("large one", RegHow.Text, true, true, true), at).Single().Data;
		t.Check("how large the data is, and not what was kept of it", large.EndsWith("(" + RegText.Size(300_000L) + ")", StringComparison.Ordinal), large.Substring(Math.Max(0, large.Length - 20)));
		RegKeys.Unset(at, "large one");

		RegSearch all = new RegSearch("zqxj-not-there-4711", RegHow.Text, true, true, true);
		Search(all, @"HKEY_LOCAL_MACHINE\SOFTWARE");
		if (all.Took.TotalSeconds >= 12.0)
		{
			// (others may be busy on this PC: the better of two counts)
			all = new RegSearch("zqxj-not-there-4711", RegHow.Text, true, true, true);
			Search(all, @"HKEY_LOCAL_MACHINE\SOFTWARE");
		}
		t.Check("all of HKLM\\SOFTWARE in a few seconds", all.Over && all.Took.TotalSeconds < 12.0 && all.Looked > 10000L, all.Looked.ToString("N0") + " keys in " + all.Took.TotalSeconds.ToString("0.00") + " s, " + all.Refused + " refused, " + all.Found.Count + " found");
		// (a part of it is enough to see that none is left out; on one thread all of it takes half a minute)
		const string part = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion";
		all = new RegSearch("zqxj-not-there-4711", RegHow.Text, true, true, true);
		Search(all, part);
		RegSearch one = new RegSearch("zqxj-not-there-4711", RegHow.Text, true, true, true);
		one.Begin(new[] { part }, 1).Wait(60000);
		t.Note("     " + all.Looked.ToString("N0") + " keys on many threads " + all.Took.TotalSeconds.ToString("0.00") + " s, on one thread " + one.Took.TotalSeconds.ToString("0.00") + " s");
		t.Check("on many threads no key is left out", Math.Abs(one.Looked - all.Looked) < 200, one.Looked + " and " + all.Looked);
		RegSearch stop = new RegSearch("a", RegHow.Text, true, true, true);
		Stopwatch sw = Stopwatch.StartNew();
		System.Threading.Tasks.Task run = stop.Begin(new[] { "" });
		Thread.Sleep(30);
		stop.Stop();
		bool ended = run.Wait(3000);
		t.Check("a search can be stopped, and ends at 20 000", ended && stop.Found.Count <= RegSearch.Most, sw.ElapsedMilliseconds + " ms, " + stop.Found.Count + " found");
	}

	// ----- a key with 10 000 keys

	private static void Many(AppsDiagnostics.Test t)
	{
		string at = _top + @"\many";
		Stopwatch sw = Stopwatch.StartNew();
		for (int i = 0; i < 10000; i++)
		{
			RegKeys.Create(at + "\\key " + i);
		}
		long made = sw.ElapsedMilliseconds;
		sw.Restart();
		int n = RegKeys.Names(at, out _).Count;
		double names = sw.Elapsed.TotalMilliseconds;
		RegWindow w = new RegWindow(_top, StyleKind.Mac, true);
		t.Show(w, 1080.0, 700.0);
		t.Until(() => w.QaTree.Find(_top) != null);
		t.Rest(200);
		sw.Restart();
		w.Go(at);
		t.Until(() => w.QaTree.Find(at) != null);
		RegTree.Node node = w.QaTree.Find(at)!;
		sw.Restart();
		w.QaTree.Open(node);
		t.Until(() => node.Open);
		double open = sw.Elapsed.TotalMilliseconds;
		w.UpdateLayout();
		t.Rest(60);
		t.Check("a key with 10 000 keys opens at once", n == 10000 && node.Kids!.Count == 10000 && open < 250.0, "names " + names.ToString("0") + " ms, in the tree after " + open.ToString("0") + " ms (made in " + made + " ms)");
		t.Check("in the order one expects", node.Kids[2].Name == "key 2" && node.Kids[10].Name == "key 10");
		_shots.Add(w, "many");
		w.Close();
		RegKeys.Delete(at);
	}

	// ----- the window

	// Somebody who looks at a key below HKEY_CLASSES_ROOT stays there when it gets another name, goes, and comes back.
	private static void Classes(AppsDiagnostics.Test t)
	{
		string name = "Win81Layer-RegTest-" + Guid.NewGuid().ToString("N").Substring(0, 10), mine = @"HKEY_CURRENT_USER\Software\Classes\" + name, seen = @"HKEY_CLASSES_ROOT\" + name;
		RegWindow? w = null;
		try
		{
			RegKeys.Create(mine + "\\one\\below");
			w = new RegWindow(seen + "\\one", StyleKind.Mac, true);
			(w.Width, w.Height) = (1080.0, 700.0);
			(w.WindowStartupLocation, w.Left, w.Top, w.ShowActivated, w.ShowInTaskbar) = (WindowStartupLocation.Manual, -6000.0, -6000.0, false, false);
			w.Show();
			t.Until(() => w.QaLoaded && w.QaTree.Find(seen + "\\one") != null);
			w.RenameKey("two");
			bool there = t.Until(() => w.QaPath == seen + "\\two" && w.QaTree.Find(seen + "\\two") != null && w.QaTree.Find(seen + "\\one") == null);
			string at = w.QaPath;
			RegJournal.Now.Undo();
			bool back = t.Until(() => w.QaPath == seen + "\\one" && w.QaTree.Find(seen + "\\one") != null);
			t.Check("a key below HKEY_CLASSES_ROOT is followed when its name changes", there && back && RegKeys.Exists(mine + "\\one\\below"), at + ", " + w.QaPath);
		}
		finally
		{
			w?.Close();
			RegKeys.Delete(mine);
		}
	}

	private static void Windows(AppsDiagnostics.Test t)
	{
		string at = _top + @"\window";
		RegKeys.Create(at + "\\sub one");
		RegKeys.Create(at + "\\sub two");
		RegKeys.Set(at, RegVal.Of("Text", "abc"));
		RegKeys.Set(at, RegVal.Of("Number", 5u));
		RegKeys.Set(at, new RegVal("Bytes", 3u, new byte[] { 1, 2, 3, 4 }));
		RegWindow w = null!;
		double last = 0.0, best = double.MaxValue;   // (the quickest counts: others may be busy on this PC)
		for (int i = 0; i < 3; i++)
		{
			w?.Close();
			Stopwatch sw = Stopwatch.StartNew();
			w = new RegWindow(at, StyleKind.Mac, true);
			(w.Width, w.Height) = (1080.0, 700.0);
			(w.WindowStartupLocation, w.Left, w.Top, w.ShowActivated, w.ShowInTaskbar) = (WindowStartupLocation.Manual, -6000.0, -6000.0, false, false);
			w.Show();
			w.UpdateLayout();
			last = sw.Elapsed.TotalMilliseconds;
			best = Math.Min(best, last);
			t.Until(() => w.QaLoaded);
			t.Note("     window " + (i + 1) + " made and laid out in " + last.ToString("0") + " ms, its values there after " + sw.Elapsed.TotalMilliseconds.ToString("0") + " ms");
		}
		t.Check("the window opens at once", best < 120.0, best.ToString("0") + " ms at best, " + last.ToString("0") + " ms the third time");
		ListSource<RegVal> v = w!.QaValues;
		t.Check("values are there, the default one first", v.Count == 4 && v.Rows[0].Name == "" && v.Text(0, 2) == "(not set)");

		t.Check("the tree knows when a key was last changed", t.Until(() => w.QaTree.Find(at)?.Written > DateTime.Now.AddMinutes(-5.0)), w.QaTree.Find(at)?.Written.ToString("HH:mm:ss") ?? "no");
		w.Show("rights");
		t.Check("the page of the rights", t.Until(() => w.QaRights.Count > 0 && w.QaTold.Contains("You can read and change it")), w.QaTold);
		w.Go(at + "\\sub one");
		t.Check("it goes with the key", t.Until(() => w.QaTold.Contains("You can read and change it")));
		w.Go(at);
		w.Show("");
		w.QaFavourite(at, "My place");
		t.Check("a favourite with a name of its own", w.QaFavourites.Contains("My place"), string.Join(", ", w.QaFavourites));
		w.QaFavourite(at, "");
		t.Check("and with that of its key again", w.QaFavourites.Contains("window") && !w.QaFavourites.Contains("My place"));
		t.Until(() => v.Count == 4);

		void Pick(string name) => w.QaList.Select(v.Key(v.IndexOf(name)), show: true);
		// a number
		Pick("Number");
		w.EditValue();
		t.Rest(30);
		System.Windows.Controls.TextBox[] boxes = Boxes(w, "Decimal", "Hexadecimal");
		boxes[0].Text = "255";
		bool live = boxes[1].Text == "0x000000ff";
		boxes[1].Text = "10";
		live &= boxes[0].Text == "16";
		boxes[0].Text = "4294967296";
		w.Save();
		t.Rest(150);
		t.Check("decimal and hexadecimal follow each other, too much is not taken", live && RegText.Number(RegKeys.Value(at, "Number", out _)!) == 5UL);
		boxes[0].Text = "300";
		w.Save();
		t.Check("a number is saved and shown", t.Until(() => RegText.Number(RegKeys.Value(at, "Number", out _)!) == 300UL) && t.Until(() => v.One("Number") is RegVal x && RegText.Number(x) == 300UL));
		// bytes
		Pick("Bytes");
		w.EditValue();
		t.Rest(30);
		RegHex hex = w.QaHex!;
		hex.Type("ff");
		hex.Key_(System.Windows.Input.Key.End, ctrl: true, shift: false);
		hex.Type("a");
		hex.Type("b");
		hex.Key_(System.Windows.Input.Key.Z, ctrl: true, shift: false);
		hex.Type("cd");
		hex.Key_(System.Windows.Input.Key.Home, ctrl: true, shift: false);
		hex.Key_(System.Windows.Input.Key.Insert, ctrl: false, shift: false);
		hex.Type("00");
		hex.Key_(System.Windows.Input.Key.Right, ctrl: false, shift: false);
		hex.Key_(System.Windows.Input.Key.Delete, ctrl: false, shift: false);
		hex.Paste("0x11, 0x22");
		byte[] wanted = { 0x00, 0xFF, 0x11, 0x22, 3, 4, 0xCD };
		t.Check("bytes can be typed, put in, taken out and undone", hex.Data.AsSpan().SequenceEqual(wanted), RegText.Hex(hex.Data));
		w.Save();
		t.Check("and are saved", t.Until(() => RegKeys.Value(at, "Bytes", out _)!.Data.AsSpan().SequenceEqual(wanted)));
		t.Until(() => w.QaPage.Length == 0);   // (its page closes a moment after it is there)
		// a new value, renamed, deleted after a question
		w.NewValue(RegVal.Multi);
		t.Rest(30);
		Boxes(w, "Name")[0].Text = "Lines";
		Boxes(w, "Data")[0].Text = "one\r\n\r\ntwo";
		w.Save();
		t.Check("a new value", t.Until(() => v.One("Lines") != null) && RegText.Lines(v.One("Lines")!.Data).SequenceEqual(new[] { "one", "two" }));
		// (a registry that lies in layers, as in the container of a packaged program, keeps the letters a name had before it was deleted;
		// whether it is so here is asked of .NET, not of our own code)
		bool keeps;
		using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(_top.Substring(_top.IndexOf('\\') + 1) + "\\layers"))
		{
			k.SetValue("Lines", "x");
			k.DeleteValue("Lines");
			k.SetValue("LINES", "x");
			keeps = k.GetValueNames()[0] == "Lines";
		}
		w.RenameValue(v.One("Lines")!, "LINES");
		t.Check("renamed, only the size of its letters", keeps || t.Until(() => v.Rows.Exists(x => x.Name == "LINES")), keeps ? "cannot be seen here: the registry of this process lies in layers and keeps the old letters" : "");
		t.Rest(200);
		w.RenameValue(v.One(keeps ? "Lines" : "LINES")!, "Rows");
		t.Check("renamed", t.Until(() => v.One("Rows") != null && v.Count == 5) && RegKeys.Value(at, "Lines", out _) == null && RegKeys.Value(at, "Rows", out _)!.Data.Length > 8);
		Pick("Rows");
		w.DeleteValues();
		t.Rest(30);
		bool asked = w.QaCard.Contains("Rows") && RegKeys.Value(at, "Rows", out _) != null;
		w.QaAnswer("Delete");
		t.Check("deleting asks first", asked && t.Until(() => RegKeys.Value(at, "Rows", out _) == null));
		Pick("Text");
		w.CopyAs("reg");
		t.Check("copied as a command", w.QaCopied?.StartsWith("reg add \"HKCU\\Software\\Win81Layer-RegTest-", StringComparison.Ordinal) == true && w.QaCopied.EndsWith("/v \"Text\" /t REG_SZ /d \"abc\" /f", StringComparison.Ordinal), w.QaCopied ?? "");
		// something else writes
		RegKeys.Set(at, RegVal.Of("From outside", "1"));
		t.Check("a change from outside is seen by itself and marked", t.Until(() => v.One("From outside") != null, 2500) && v.Tint(v.IndexOf("From outside")) == 1);
		RegKeys.Create(at + "\\from outside");
		RegTree.Node here = w.QaTree.Find(at)!;
		w.QaTree.Open(here);
		t.Check("new keys too", t.Until(() => here.Kids?.Exists(k => k.Name == "from outside") == true, 2500));
		// keys
		w.RenameKey("window 2");
		t.Check("the open key renamed, and the window stays with it", t.Until(() => w.At.EndsWith("window 2", StringComparison.Ordinal)) && RegKeys.Exists(_top + "\\window 2\\sub one"), w.At);
		RegJournal.Now.Undo();
		t.Check("and back", t.Until(() => w.At.EndsWith("window", StringComparison.Ordinal)), w.At);
		w.Visit(at + "\\sub one\\not there");
		t.Check("the nearest key when there is none", t.Until(() => w.At == at + "\\sub one") && t.Until(() => w.QaCard.Contains("nearest")));
		w.DeleteKey();
		t.Until(() => w.QaCard.Contains("Delete the key"));
		string question = w.QaCard;
		w.QaAnswer("Delete");
		t.Check("a key deleted, the one above it is open", t.Until(() => w.At == at) && !RegKeys.Exists(at + "\\sub one"), question);
		w.Go(@"HKEY_LOCAL_MACHINE\SOFTWARE");
		t.Rest(60);
		w.DeleteKey();
		t.Rest(60);
		t.Check("what Windows needs is not deleted", w.QaCard.Contains("needs this key"), w.QaCard);
		w.Visit("reg query HKCU\\Software\\" + _top.Substring(_top.LastIndexOf('\\') + 1) + "\\window /v Number");
		t.Check("an address with a value marks it", t.Until(() => w.At.Equals(at, StringComparison.OrdinalIgnoreCase)) && t.Until(() => "Number".Equals(w.QaList.Focused)), w.At + " " + w.QaList.Focused);
		t.Check("keys are offered while typing", RegWindow.Next("HKLM\\SOFTW").Contains("SOFTWARE") && RegWindow.Next("HKL").SequenceEqual(new[] { "HKEY_LOCAL_MACHINE" }) && RegWindow.Next(_top + "\\").Count > 5 && RegWindow.Next("nonsense\\x").Count == 0);
		w.Offer(_top + "\\");
		t.Until(() => w.QaHints > 0);
		t.Rest(40);
		_shots.Add(w, "offered");
		// remembered and compared
		w.Go(at);
		t.Until(() => w.QaLoaded);
		w.Remember();
		t.Until(() => RegWindow.Remembered(w.At).Count == 1);
		RegKeys.Set(at, RegVal.Of("Number", 9u));
		RegKeys.Set(at, RegVal.Of("Later", 9u));
		RegKeys.Unset(at, "Text");
		RegKeys.Create(at + "\\sub three");
		(DateTime when, string kept) = RegWindow.Remembered(w.At)[0];
		w.CompareWith(kept, when);
		t.Check("what is different since it was remembered", t.Until(() => w.QaOther.Count > 0) && string.Join(",", w.QaOther.Select(o => o.What + " " + (o.Name ?? RegKeys.NameOf(o.Path))).OrderBy(s => s)) == "Changed Number,Gone Text,New Later,New sub three", string.Join(",", w.QaOther.Select(o => o.What + " " + (o.Name ?? RegKeys.NameOf(o.Path)))));
		w.CompareWithKey(at);
		t.Check("a key with itself: nothing", t.Until(() => w.QaOther.Count == 0) && w.QaTold.Contains("no difference"), w.QaTold);
		string file = Path.Combine(t.Out, "compare.reg");
		using (ManualResetEventSlim hold = new ManualResetEventSlim())
		{
			RegWindow.QaHold = hold;
			w.Export(at, file);
			w.Close();
			bool stays = !w.IsOver && w.QaCard.Contains("still being written");
			w.QaAnswer("Cancel");
			hold.Set();
			bool wrote = t.Until(() => w.QaCard.Contains("is written"));
			t.Check("the window does not close while it writes a file", stays && wrote && RegFile.Load(file).Wishes.Count > 3, w.QaCard);
			// (another one, whose file cannot be made: there is no such folder)
			hold.Reset();
			RegWindow x = t.Show(new RegWindow(at, StyleKind.Mac, true), 1080.0, 700.0);
			t.Until(() => x.QaLoaded);
			x.Export(at, Path.Combine(t.Out, "no such folder", "x.reg"));
			x.Close();
			x.QaAnswer("Close anyway");
			bool waits = !x.IsOver;
			hold.Set();
			t.Check("and closes at its end when that was asked for", waits && t.Until(() => x.IsOver));
			RegWindow.QaHold = null;
		}
		// one that is closed while a key is still being read
		t.Rest(200);
		int watches = RegWatch.QaOpen;
		RegWindow soon = t.Show(new RegWindow(at, StyleKind.Mac, true), 1080.0, 700.0);
		t.Until(() => soon.QaLoaded);
		int more = RegWatch.QaOpen;
		soon.Go(_top + "\\find");
		soon.Close();
		t.Rest(300);
		t.Check("a window that is closed at once leaves nothing behind that watches", more == watches + 1 && t.Until(() => RegWatch.QaOpen == watches), watches + ", " + more + ", " + RegWatch.QaOpen);
		RegKeys.Set(at, RegVal.Of("Later", 10u));
		w.CompareWithFile(file);
		t.Check("against a file", t.Until(() => w.QaOther.Count == 1) && w.QaOther[0].Name == "Later");
		// a file that names two places far from each other: only those two are looked at
		string far = @"HKEY_LOCAL_MACHINE\SOFTWARE\Win81Layer-not-there-" + Guid.NewGuid().ToString("N").Substring(0, 10);
		File.WriteAllText(file, "Windows Registry Editor Version 5.00\r\n\r\n[" + at + "\\sub two]\r\n\"in the file\"=\"1\"\r\n\r\n[" + far + "]\r\n\"x\"=dword:00000001\r\n\r\n[" + at + "\\sub two\\below]\r\n", Encoding.Unicode);
		List<(string Path, RegBranch Is)> places = RegFile.Places(RegFile.Load(file));
		w.CompareWithFile(file);
		t.Check("a file with two places far apart", places.Count == 2 && places[0].Is.Subs.Count == 1 && t.Until(() => w.QaOther.Count == 4) && w.QaOther.All(o => o.What == RegDiff.Gone) && w.QaOther.Count(o => o.Path == far) == 2 && w.At == at + "\\sub two", w.At + ": " + string.Join(", ", w.QaOther.Take(8).Select(o => o.What + " " + RegKeys.Short(o.Path) + " " + o.Name)));
		_shots.Add(w, "two places");
		w.Go(at);
		w.CompareWithFile(file);
		w.CompareWithKey(at);   // (the first one is given up)
		t.Until(() => w.QaOther.Count == 0);
		t.Rest(300);
		t.Check("a new comparison ends the one before", w.QaOther.Count == 0 && w.At == at && w.QaTold.Contains("no difference"), w.QaTold);
		// a file, looked at and taken
		File.WriteAllText(file, "Windows Registry Editor Version 5.00\r\n\r\n[" + at + "]\r\n\"Later\"=dword:0000000a\r\n\"Imported\"=\"yes\"\r\n", Encoding.Unicode);
		w.ShowImport(file);
		t.Check("a file is shown before it is taken", t.Until(() => w.QaComing == 1) && RegKeys.Value(at, "Imported", out _) == null, w.QaTold);
		w.Import();
		t.Check("and taken", t.Until(() => RegKeys.Value(at, "Imported", out _) != null));
		// search in the window
		w.Show("search");
		w.Search("Imported", RegHow.Word, here: true);
		t.Check("search in the window", t.Until(() => !w.Searching) && t.Until(() => w.Hits.Count == 1), w.QaTold);
		// an undo that meets something else asks
		RegKeys.Set(at, RegVal.Of("Imported", "by somebody else"));
		w.PutBack(RegJournal.Now.All[^1].Id);
		t.Check("putting back what was changed since asks", t.Until(() => w.QaCard.Contains("Something else")), w.QaCard);
		w.Show("changes");
		t.Rest(150);
		_shots.Add(w, "window");
		w.Close();
		GC.Collect();
	}

	private static System.Windows.Controls.TextBox[] Boxes(DependencyObject w, params string[] names)
	{
		List<System.Windows.Controls.TextBox> all = new List<System.Windows.Controls.TextBox>();
		void Look(DependencyObject o)
		{
			for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(o); i++)
			{
				DependencyObject c = System.Windows.Media.VisualTreeHelper.GetChild(o, i);
				if (c is System.Windows.Controls.TextBox b)
				{
					all.Add(b);
				}
				Look(c);
			}
		}
		((FrameworkElement)w).UpdateLayout();
		Look(w);
		return names.Select(n => all.First(b => System.Windows.Automation.AutomationProperties.GetName(b) == n)).ToArray();
	}

	// ----- pictures

	private static void Pictures(AppsDiagnostics.Test t)
	{
		string at = _top + @"\Example program";
		foreach (string k in new[] { "", "\\Window", "\\Window\\Placement", "\\Recent files", "\\Languages" })
		{
			RegKeys.Create(at + k);
		}
		foreach (RegVal v in new[] { RegVal.Of("InstallFolder", "%ProgramFiles%\\Example\\Program", 2u), RegVal.Of("Language", "en-US"), RegVal.Of("FirstRun", 0u), RegVal.Of("LastUpdate", 133799040000000000UL), RegVal.Of("Recent", new[] { "report.docx", "numbers.xlsx", "photo.png" }), RegVal.Of("Zoom", 125u), RegVal.Of("Title", "A longer text that does not fit into the column however wide one makes the window, so that it has to be cut off at the end"), new RegVal("Placement", 3u, Enumerable.Range(0, 200).Select(i => (byte)(i * 37 + i / 3)).ToArray()), new RegVal("Signature", 3u, Encoding.ASCII.GetBytes("Example data, readable at the right side.")) })
		{
			RegKeys.Set(at, v);
		}
		for (int i = 0; i < 4; i++)
		{
			RegJournal.Now.Do(i == 0 ? "Change \"Zoom\"" : i == 1 ? "New value \"Theme\"" : i == 2 ? "Delete \"FirstRun\"" : "Import example.reg", i == 0 ? new[] { RegStep.Value(at, "Zoom", RegVal.Of("Zoom", 150u)) } : i == 1 ? new[] { RegStep.Value(at, "Theme", RegVal.Of("Theme", "dark")) } : i == 2 ? new[] { RegStep.Value(at, "FirstRun", null) } : new[] { RegStep.Value(at, "A", RegVal.Of("A", 1u)), RegStep.Value(at, "B", RegVal.Of("B", 2u)) });
		}
		RegJournal.Now.Undo();
		Window Made(StyleKind kind, bool glass) => new RegWindow(at, kind, glass);
		void Ready(RegWindow w)
		{
			t.Until(() => w.QaValues.Count > 5);
			t.Until(() => w.QaTree.Find(at) != null);
			t.Rest(60);
			w.QaList.Select("Language", show: true);
		}
		foreach (bool dark in new[] { true, false })
		{
			RegShots all = new RegShots(t);
			all.Styles(dark, Made, w => Ready((RegWindow)w), 1080.0, 660.0, "values");
			all.Styles(dark, Made, x =>
			{
				RegWindow w = (RegWindow)x;
				Ready(w);
				w.QaList.Select("Placement", show: true);
				w.EditValue();
			}, 1080.0, 660.0, "hex");
			all.Styles(dark, Made, x =>
			{
				RegWindow w = (RegWindow)x;
				Ready(w);
				w.Show("search");
				w.Search("example", RegHow.Text, here: true);
				t.Until(() => !w.Searching);
				t.Rest(60);
			}, 1080.0, 660.0, "search");
			all.Styles(dark, Made, x =>
			{
				RegWindow w = (RegWindow)x;
				Ready(w);
				w.Show("changes");
				t.Rest(80);
			}, 1080.0, 660.0, "changes");
			all.Save(dark ? "dark" : "light", 4);
		}
		// and two more pages, in two manners
		foreach ((StyleKind kind, string page) in new[] { (StyleKind.Mac, "rights"), (StyleKind.Windows11, "number"), (StyleKind.Mac, "text"), (StyleKind.Windows81, "new"), (StyleKind.Windows7, "compare") })
		{
			(ShellStyle.ForTest, FilesLook.ForTest) = (kind, kind);
			RegWindow w = new RegWindow(at, kind, false);
			t.Show(w, 1080.0, 660.0);
			Ready(w);
			switch (page)
			{
			case "number": w.QaList.Select("Zoom", true); w.EditValue(); break;
			case "text": w.QaList.Select("InstallFolder", true); w.EditValue(); break;
			case "new": w.NewKey(); break;
			case "rights": w.QaFavourite(at, "My example"); w.Go(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Run"); w.Show("rights"); t.Until(() => w.QaRights.Count > 0); break;
			default: w.CompareWithKey(at + "\\Window"); t.Until(() => w.QaOther.Count > 0); break;
			}
			t.Rest(120);
			_shots.Add(w, "page-" + page);
			w.Close();
			(ShellStyle.ForTest, FilesLook.ForTest) = (null, null);
		}
	}
}

// Pictures of a test, many in one file. A test on this PC makes only a few files: one that makes hundreds is taken for an attack.
internal sealed class RegShots
{
	private readonly AppsDiagnostics.Test _t;

	private readonly List<(string Name, System.Windows.Media.Imaging.BitmapSource Shot)> _all = new List<(string, System.Windows.Media.Imaging.BitmapSource)>();

	internal RegShots(AppsDiagnostics.Test t) => _t = t;

	internal void Add(Window w, string name, double scale = 1.0) => _all.Add((name, _t.Shot(w, scale)));

	// The program in each of the four styles, as Test.Pictures has it.
	internal void Styles(bool dark, Func<StyleKind, bool, Window> make, Action<Window> then, double width, double height, string tag = "")
	{
		ShellTheme.ForceForTest(dark);
		foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 })
		{
			(WindowGlass.Qa, ShellStyle.ForTest, FilesLook.ForTest) = (kind == StyleKind.Mac, kind, kind);
			try
			{
				Window w = _t.Show(make(kind, kind != StyleKind.Windows81), width, height);
				then(w);
				_t.Rest(150);
				Add(w, kind + (dark ? " dark " : " light ") + tag);
				w.Close();
				_t.Rest(30);
			}
			finally
			{
				(WindowGlass.Qa, ShellStyle.ForTest, FilesLook.ForTest) = (false, null, null);
			}
		}
		ShellTheme.ForceForTest(true);
	}

	// All of them side by side, with their names above, in one file.
	internal void Save(string name, int across)
	{
		if (_all.Count == 0)
		{
			return;
		}
		const double head = 22.0, gap = 8.0;
		double wide = 0.0, high = 0.0;
		System.Windows.Media.DrawingVisual v = new System.Windows.Media.DrawingVisual();
		using (System.Windows.Media.DrawingContext d = v.RenderOpen())
		{
			foreach ((string Name, System.Windows.Media.Imaging.BitmapSource Shot)[] row in _all.Chunk(across))
			{
				double x = 0.0;
				foreach ((string word, System.Windows.Media.Imaging.BitmapSource shot) in row)
				{
					d.DrawText(new System.Windows.Media.FormattedText(word, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new System.Windows.Media.Typeface("Segoe UI"), 14.0, System.Windows.Media.Brushes.Gray, 1.0), new Point(x + 4.0, high + 1.0));
					d.DrawImage(shot, new Rect(x, high + head, shot.PixelWidth, shot.PixelHeight));
					x += shot.PixelWidth + gap;
				}
				wide = Math.Max(wide, x - gap);
				high += head + row.Max(s => s.Shot.PixelHeight) + gap;
			}
		}
		System.Windows.Media.Imaging.RenderTargetBitmap r = new System.Windows.Media.Imaging.RenderTargetBitmap((int)wide, (int)high, 96.0, 96.0, System.Windows.Media.PixelFormats.Pbgra32);
		r.Render(v);
		r.Freeze();
		_t.Save(r, name);
		_all.Clear();
	}
}
