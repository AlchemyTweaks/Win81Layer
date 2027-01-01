#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Highlighting;

namespace Win81Layer;

// The notepad: bytes and endings back exactly, a long random session against a plain text, saving in all its cases, what is kept
// after a crash, finding, large files, and pictures.
internal static partial class NotesDiagnostics
{
	private static string _dir = "";

	private static readonly string[] Many = { "disk", "kept", "rough", "window", "session", "losses", "large", "pictures", "again" };

	private static bool _draws;   // pictures are kept

	internal static void Run(AppsDiagnostics.Test t)
	{
		_dir = Path.Combine(t.Out, "files");
		if (Directory.Exists(_dir))
		{
			foreach (string f in Directory.GetFiles(_dir, "*", SearchOption.AllDirectories))
			{
				File.SetAttributes(f, FileAttributes.Normal);
			}
			Directory.Delete(_dir, recursive: true);
		}
		Directory.CreateDirectory(_dir);
		NotesWindow.AnsiForTest = 1252;
		// Without a word only what makes fewer than ten small files: a virus scanner takes a program that writes and removes many of
		// them for one that holds files to ransom. The parts of Many, by their name or with "all", are for a virtual machine.
		string only = t.More.FirstOrDefault() ?? "";
		_draws = only.Length > 0;
		void Part(string name, Action<AppsDiagnostics.Test> run)
		{
			if (only.Length == 0 ? Many.Contains(name) : only != "all" && only != name)
			{
				return;
			}
			long t0 = Stopwatch.GetTimestamp();
			try
			{
				run(t);
			}
			catch (Exception ex)
			{
				t.Check(name, false, ex.ToString());
			}
			t.Note($"     ({name}: {Stopwatch.GetElapsedTime(t0).TotalSeconds:0.0} s)");
		}
		Part("speed", Speed);
		Part("bytes", Bytes);
		Part("disk", Disk);
		Part("kept", Kept);
		Part("find", Finds);
		Part("rough", Rough);
		Part("window", Window_);
		Part("session", Session);
		Part("losses", Losses);
		Part("kinds", Kinds);
		Part("reg", Reg);
		Part("undo", UndoFile);
		Part("json", Json);
		Part("shape", Shape);
		Part("exact", Exact);
		Part("paste", Paste);
		Part("again", Again);
		Part("small", Small);
		Part("colours", Colours);
		Part("large", Large);
		Part("leak", Leak);
		Part("pictures", Pictures);
		Part("forms", Forms);
	}

	private static byte[] B(string s) => Encoding.Latin1.GetBytes(s);

	private static byte[] Hex(string s) => Convert.FromHexString(s.Replace(" ", ""));

	// ----- bytes

	private static void Bytes(AppsDiagnostics.Test t)
	{
		Encoding greek = System.Text.CodePagesEncodingProvider.Instance.GetEncoding(1253)!;
		const string hellas = "Καλημέρα σας, πώς είστε;\r\nΌλα καλά εδώ.\r\n";
		(string Name, byte[] Of, string Id)[] cases =
		{
			("empty", Array.Empty<byte>(), "utf8"),
			("one letter", B("a"), "utf8"),
			("plain", B("one\r\ntwo\r\n"), "utf8"),
			("no last ending", B("one\r\ntwo"), "utf8"),
			("lf", B("one\ntwo\n"), "utf8"),
			("cr", B("one\rtwo\r"), "utf8"),
			("mixed", B("one\r\ntwo\nthree\rfour\n\r\r\n"), "utf8"),
			("only endings", B("\r\n\r\n\n\n\r"), "utf8"),
			("greek utf-8", Encoding.UTF8.GetBytes(hellas), "utf8"),
			("emoji utf-8", Encoding.UTF8.GetBytes("\U0001F600 x \U0001F468\u200D\U0001F469"), "utf8"),
			("utf-8 with mark", Hex("EFBBBF").Concat(Encoding.UTF8.GetBytes(hellas)).ToArray(), "utf8bom"),
			("only a mark", Hex("EFBBBF"), "utf8bom"),
			("two marks", Hex("EFBBBFEFBBBF41"), "utf8bom"),
			("greek 1253", greek.GetBytes(hellas), "cp1253"),
			("western 1252", B("caf\u00E9 cr\u00E8me, na\u00EFve \u00FCber alles"), "cp1252"),
			("quotes 1252", Hex("93 41 42 94 20 96 20 80 35"), "cp1252"),
			("all bytes", Enumerable.Range(0, 256).Select(i => (byte)i).ToArray(), "cp1252"),
			("half utf-8", Hex("41 C3"), "cp1252"),
			("overlong", Hex("C0 80 41"), "cp1252"),
			("utf-16 with mark", Hex("FFFE").Concat(Encoding.Unicode.GetBytes(hellas)).ToArray(), "utf16"),
			("utf-16 be with mark", Hex("FEFF").Concat(Encoding.BigEndianUnicode.GetBytes(hellas)).ToArray(), "utf16be"),
			("utf-16 bare latin", Encoding.Unicode.GetBytes("plain words\r\nand more"), "utf16x"),
			("utf-16 bare greek", Encoding.Unicode.GetBytes(hellas), "utf16x"),
			("utf-16 be bare greek", Encoding.BigEndianUnicode.GetBytes(hellas), "utf16bex"),
			("utf-16 be bare latin", Encoding.BigEndianUnicode.GetBytes("plain words\n"), "utf16bex"),
			("utf-16 odd", Hex("FFFE 4100 42"), "utf16"),
			("utf-16 only a mark", Hex("FFFE"), "utf16"),
			("lone halves", Hex("FFFE 3DD8 4100 00DE 00DE 3DD8"), "utf16"),
			("lone halves be", Hex("FEFF D83D 0041 DE00 D83D"), "utf16be"),
			("utf-32", Hex("FFFE0000 41000000 00F60100"), "utf32"),
			("utf-32 be", Hex("0000FEFF 00000041 0001F600"), "utf32be"),
			("not utf-32", Hex("FFFE0000 4100"), "utf16"),
			("zeros in a text", B("abc\0def"), "utf8"),
			("zeros at the end", B("words\r\n\0\0\0\0\0\0\0"), "utf8"),
			("only zeros", new byte[9], "utf8")
		};
		List<string> bad = new List<string>();
		foreach ((string name, byte[] of, string id) in cases)
		{
			NotesText r = NotesCoding.Read(of, of.Length, null, 1252);
			byte[] back = r.Coding.All(r.Text, r.Tail);
			if (!back.AsSpan().SequenceEqual(of) || r.Coding.Id != id || r.Lossy)
			{
				bad.Add($"{name}: {r.Coding.Id} for {id}, {(back.AsSpan().SequenceEqual(of) ? "same" : "other")} bytes");
			}
		}
		t.Check("bytes: " + cases.Length + " kinds of files back byte for byte, with the right encoding", bad.Count == 0, string.Join("; ", bad));

		// whatever a file holds
		Random dice = new Random(7);
		int tries = 0, wrong = 0;
		for (int i = 0; i < 4000; i++)
		{
			byte[] b = new byte[dice.Next(0, 80)];
			int kind = dice.Next(6);
			for (int k = 0; k < b.Length; k++)
			{
				b[k] = (byte)(kind switch { 0 => dice.Next(256), 1 => dice.Next(128), 2 => dice.Next(3) == 0 ? 0 : dice.Next(0x20, 0x7F), 3 => k % 2 == 0 ? dice.Next(256) : dice.Next(5), 4 => "\r\na "[dice.Next(4)], _ => dice.Next(0xC0, 0x100) });
			}
			if (dice.Next(5) == 0 && b.Length > 3)
			{
				(b[0], b[1]) = dice.Next(2) == 0 ? ((byte)0xFF, (byte)0xFE) : ((byte)0xFE, (byte)0xFF);
			}
			NotesText r = NotesCoding.Read(b, b.Length, null, dice.Next(4) switch { 0 => 1253, 1 => 1251, 2 => 1255, _ => 1252 });
			tries++;
			wrong += !r.Lossy && !r.Coding.All(r.Text, r.Tail).AsSpan().SequenceEqual(b) ? 1 : 0;
			wrong += r.Lossy && r.Coding.Id != "utf8bom" ? 1 : 0;
		}
		t.Check("bytes: random files back byte for byte", wrong == 0, $"{wrong} of {tries}");

		wrong = 0;
		byte[] every = Enumerable.Range(0, 256).Select(i => (byte)i).Concat(Enumerable.Range(0, 256).Reverse().Select(i => (byte)i)).ToArray();
		int[] pages = { 1250, 1251, 1252, 1253, 1254, 1255, 1256, 1257, 1258, 737, 437, 850, 874, 28591, 28597 };
		foreach (int page in pages)
		{
			NotesCoding c = NotesCoding.Page(page);
			NotesText r = NotesCoding.Read(every, every.Length, c);
			wrong += c.Id != "cp" + page || r.Lossy || !r.Coding.All(r.Text, r.Tail).AsSpan().SequenceEqual(every) ? 1 : 0;
		}
		t.Check("bytes: every byte of " + pages.Length + " code pages", wrong == 0, wrong.ToString());

		string big = string.Concat(Enumerable.Repeat("x\U0001F600Ω", 300_000)).Insert(1, "y");   // (pairs fall on the seams of the pieces)
		bool seams = new[] { NotesCoding.Utf8, NotesCoding.Little, NotesCoding.Big, NotesCoding.Little32, NotesCoding.Big32 }.All(c => c.All(big) is { } b && NotesCoding.Read(b, b.Length, c).Text == big) && NotesCoding.Utf8.All(big).AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(big));
		t.Check("bytes: pairs across the pieces of a long text", seams);

		(int count, int at, string what) = NotesCoding.Page(1252).Cannot(new StringReader("abc Ω \U0001F600 é"));
		(int lone, int where, _) = NotesCoding.Utf8.Cannot(new StringReader("ab\uD83Dc\uDE00"));
		t.Check("bytes: what an encoding cannot hold is found", count == 2 && at == 4 && what == "Ω" && lone == 2 && where == 2 && NotesCoding.Page(1253).Cannot(new StringReader(hellas)).Count == 0 && NotesCoding.Little.Cannot(new StringReader("\uD83D")).Count == 0, $"{count} at {at} {what}, {lone} at {where}");

		NotesEnds e = NotesEnds.Of("a\r\nb\nc\rd\r\n");
		t.Check("endings: counted and changed", e is { Crlf: 2, Lf: 1, Cr: 1, Mixed: true, Main: NotesEnding.Crlf, Lines: 5 } && NotesEnds.Made("a\r\nb\nc\rd\n\r", NotesEnding.Lf) == "a\nb\nc\nd\n\n" && NotesEnds.Made("\r\r\n", NotesEnding.Crlf) == "\r\n\r\n" && NotesEnds.Of("").Main == NotesEnding.Crlf && NotesEnds.Of("x\n").Main == NotesEnding.Lf);
	}

	// ----- files

	private static void Disk(AppsDiagnostics.Test t)
	{
		string spare = Path.Combine(_dir, "spare");
		string New(string name, string text)
		{
			string p = Path.Combine(_dir, name);
			File.WriteAllText(p, text);
			return p;
		}
		NotesAnswer Put(string p, string text, out NotesStamp s, NotesStamp? was = null) => NotesDisk.Save(p, () => new StringReader(text), NotesCoding.Utf8, Array.Empty<byte>(), was, spare, out s);

		string a = New("a.txt", "old");
		DateTime made = new DateTime(2020, 5, 4, 3, 2, 1, DateTimeKind.Utc);
		File.SetCreationTimeUtc(a, made);
		File.WriteAllText(a + ":mark", "a stream");
		FileSecurity s0 = new FileInfo(a).GetAccessControl();
		s0.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinGuestsSid, null), FileSystemRights.Read, AccessControlType.Allow));
		new FileInfo(a).SetAccessControl(s0);
		string rights = new FileInfo(a).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access);
		NotesAnswer done = Put(a, "new \u03A9", out NotesStamp stamp, NotesStamp.Of(a));
		t.Check("saving: the file keeps its rights, its stream and the day it was made", done == NotesAnswer.Done && File.ReadAllText(a) == "new \u03A9" && File.GetCreationTimeUtc(a) == made && File.ReadAllText(a + ":mark") == "a stream" && new FileInfo(a).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access) == rights && stamp == NotesStamp.Of(a) && !File.Exists(a + ".part"), done.ToString());

		string fresh = Path.Combine(_dir, "fresh.txt");
		t.Check("saving: a new file", Put(fresh, "x", out _) == NotesAnswer.Done && File.ReadAllText(fresh) == "x" && Put(Path.Combine(_dir, "none", "x.txt"), "x", out _) == NotesAnswer.NoFolder && Put(spare + "x\0", "x", out _) != NotesAnswer.Done);

		string others = New("others.txt", "1");
		File.WriteAllText(others + ".part", "a download of the user");
		t.Check("saving: somebody's .part is left alone", Put(others, "2", out _) == NotesAnswer.Done && File.ReadAllText(others) == "2" && File.ReadAllText(others + ".part") == "a download of the user" && !File.Exists(others + ".1.part"));

		string ro = New("readonly.txt", "keep");
		File.SetAttributes(ro, FileAttributes.ReadOnly);
		NotesAnswer r = Put(ro, "x", out _);
		t.Check("saving: read-only is told", r == NotesAnswer.ReadOnly && File.ReadAllText(ro) == "keep", r.ToString());
		File.SetAttributes(ro, FileAttributes.Normal);

		string no = New("denied.txt", "keep");
		FileSecurity s = new FileInfo(no).GetAccessControl();
		FileSystemAccessRule rule = new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.WriteData, AccessControlType.Deny);
		s.AddAccessRule(rule);
		new FileInfo(no).SetAccessControl(s);
		r = Put(no, "x", out _);
		t.Check("saving: no right to write is told", r == NotesAnswer.Denied && File.ReadAllText(no) == "keep" && !File.Exists(no + ".part"), r.ToString());

		string held = New("held.txt", "keep");
		using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.Read))
		{
			r = Put(held, "x", out _);
			t.Check("saving: held by another program is told", r == NotesAnswer.InUse && !File.Exists(held + ".part"), r.ToString());
		}
		using (FileStream f = new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
		{
			r = Put(held, "longer than before", out _);
			byte[] b = new byte[50];
			int n = f.Read(b);
			t.Check("saving: into a file another program keeps open", r == NotesAnswer.Done && Encoding.UTF8.GetString(b, 0, n) == "longer than before" && !File.Exists(held + ".part"), r.ToString());
		}

		string changed = New("changed.txt", "1");
		NotesStamp was = NotesStamp.Of(changed);
		File.WriteAllText(changed, "other");
		r = Put(changed, "mine", out _, was);
		t.Check("saving: changed by somebody else is told", r == NotesAnswer.Changed && File.ReadAllText(changed) == "other", r.ToString());

		string link = Path.Combine(_dir, "link.txt");
		try
		{
			File.CreateSymbolicLink(link, fresh);
			r = Put(link, "through", out _);
			t.Check("saving: through a link", r == NotesAnswer.Done && File.ReadAllText(fresh) == "through" && File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint), r.ToString());
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			t.Note("     (no link could be made here)");
		}

		NotesDisk.Loaded missing = NotesDisk.Load(Path.Combine(_dir, "nothing.txt")), folder = NotesDisk.Load(_dir);
		t.Check("reading: what is not there, and a folder", missing.Answer == NotesAnswer.Missing && folder.Answer == NotesAnswer.Folder);
		using (FileStream huge = new FileStream(Path.Combine(_dir, "huge.log"), FileMode.Create))
		{
			huge.SetLength(NotesDisk.Most + 1L);   // (it has no bytes of its own on the disk until somebody writes them)
		}
		t.Check("reading: too large is told before anything is read", NotesDisk.Load(Path.Combine(_dir, "huge.log")).Answer == NotesAnswer.TooLarge);
		File.Delete(Path.Combine(_dir, "huge.log"));
	}

	// ----- what is kept

	private static void Kept(AppsDiagnostics.Test t)
	{
		string at = Path.Combine(_dir, "kept");
		NotesKept k = new NotesKept(at);
		t.Check("kept: nothing yet", k.Read().Count == 0);
		NotesKept.Item one = new NotesKept.Item { Id = "one", Dirty = true, Edition = 1, Title = "first\tline", Caret = 3, Anchor = 1, Top = 12.5, Ending = NotesEnding.Lf, Coding = "cp1253" };
		NotesKept.Item two = new NotesKept.Item { Id = "two", Path = @"C:\x\δοκιμή.txt", On = true, Stamp = new NotesStamp(5, 6), Tail = new byte[] { 7 } };
		Dictionary<string, Func<TextReader>> texts = new Dictionary<string, Func<TextReader>> { ["one"] = () => new StringReader("half \uD83D and \0 zero\n") };
		k.Write(2, new[] { one, two }, texts);
		List<NotesKept.Item> back = new NotesKept(at).Read();
		t.Check("kept: comes back", back.Count == 2 && back[0].Title == "first line" && back[0].Caret == 3 && back[0].Anchor == 1 && back[0].Top == 12.5 && back[0].Ending == NotesEnding.Lf && back[0].Dirty && back[1].On && back[1].Path == two.Path && back[1].Stamp == two.Stamp && back[1].Tail.Length == 1 && k.TextOf(back[0]) == "half \uD83D and \0 zero\n");
		bool late = k.Write(1, Array.Empty<NotesKept.Item>(), texts);
		t.Check("kept: an older writing that comes late changes nothing", !late && k.Read().Count == 2);
		// the power goes between the new text and the new list
		File.WriteAllBytes(Path.Combine(at, "one-2.note"), Encoding.Unicode.GetBytes("newer"));
		File.WriteAllText(Path.Combine(at, "open.txt.part"), "not");
		back = new NotesKept(at).Read();
		t.Check("kept: after a break in the middle of writing the older state is whole", back.Count == 2 && k.TextOf(back[0]) == "half \uD83D and \0 zero\n");
		File.WriteAllText(Path.Combine(at, "open.txt"), "\0\0\0\0");
		back = new NotesKept(at).Read();
		t.Check("kept: without its list every text is found again", back.Count == 2 && back.All(i => i.Dirty && i.Path.Length == 0) && back.Any(i => k.TextOf(i) == "newer"), back.Count.ToString());
		two.Edition = 0;
		k.Write(5, new[] { two }, new Dictionary<string, Func<TextReader>>());
		t.Check("kept: texts nobody needs are taken away", Directory.GetFiles(at, "*.note").Length == 0);
	}

	// ----- finding

	private static void Finds(AppsDiagnostics.Test t)
	{
		Random dice = new Random(3);
		int wrong = 0;
		for (int i = 0; i < 400; i++)
		{
			StringBuilder b = new StringBuilder();
			int n = dice.Next(0, 400);
			for (int k = 0; k < n; k++)
			{
				b.Append("abAB αΑ_.\r\n"[dice.Next(11)]);
			}
			string text = b.ToString(), what = n > 5 && dice.Next(3) > 0 ? text.Substring(dice.Next(n - 3), dice.Next(1, 4)) : "ab";
			bool same = dice.Next(2) == 0, word = dice.Next(3) == 0;
			NotesHits hits = new NotesQuery(what, same, word, false).All(n, text.Substring, default);
			List<int> plain = new List<int>();
			for (int at = 0; at + what.Length <= n;)
			{
				bool here = string.Equals(text.Substring(at, what.Length), what, same ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
				bool L(char c) => char.IsLetterOrDigit(c) || c == '_';
				if (here && word && ((L(what[0]) && at > 0 && L(text[at - 1])) || (L(what[^1]) && at + what.Length < n && L(text[at + what.Length]))))
				{
					here = false;
				}
				if (here)
				{
					plain.Add(at);
				}
				at += here ? what.Length : 1;
			}
			wrong += hits.At.SequenceEqual(plain) ? 0 : 1;
		}
		t.Check("find: as a plain search finds them", wrong == 0, wrong.ToString());

		string seam = new string('x', (1 << 20) - 2) + "needle" + new string('y', (1 << 20) - 9) + "needle needle";
		NotesHits at3 = new NotesQuery("needle", true, false, false).All(seam.Length, seam.Substring, default);
		NotesHits word3 = new NotesQuery("needle", true, true, false).All(seam.Length, seam.Substring, default);
		t.Check("find: across the pieces of a long text", at3.Count == 3 && at3.At[0] == (1 << 20) - 2 && word3.Count == 1, $"{at3.Count}, {word3.Count}");

		int Count(string p, string text) => new NotesQuery(p, true, false, true).All(text.Length, text.Substring, default).Count;
		t.Check("find: patterns know all three line ends", Count("o$", "no\r\nso\ngo\rho") == 4 && Count("^.", "ab\r\ncd\nef\rgh") == 4 && Count("b.*", "abc\r\n") == 1 && new NotesQuery("b.*", true, false, true).All(5, "abc\r\n".Substring, default).Length(0) == 2 && Count(@"a\nb", "a\r\nb a\nb a\rb") == 3 && Count(@"a\r\nb", "a\r\nb") == 1 && Count("[^a.$]", "a.$x") == 1 && Count("$", "a\r\nb") == 2 && new NotesQuery("(", true, false, true).Wrong != null);

		NotesHits h = new NotesHits(new[] { 2, 10, 20 }, new[] { 3 }, false);
		t.Check("find: marks move with the text", h.Moved(5, 0, 4).At.SequenceEqual(new[] { 2, 14, 24 }) && h.Moved(11, 1, 0).At.SequenceEqual(new[] { 2, 19 }) && h.Moved(0, 30, 0).Count == 0 && h.Moved(10, 0, 1).At.SequenceEqual(new[] { 2, 11, 21 }));

		NotesQuery q = new NotesQuery(@"(\w+) = (\w+);", true, false, true);
		List<NotesQuery.Edit> e = q.Edits("a = b; c = d;", @"$2\t$1\n", "\r\n", default);
		t.Check("find: patterns replace with their groups", NotesQuery.Joined("a = b; c = d;", e).New == "b\ta\r\n d\tc\r\n");
	}

	// ----- a long session

	private static void Rough(AppsDiagnostics.Test t)
	{
		Random dice = new Random(20261231);
		int steps = 0, back = 0;
		foreach ((NotesEnding ending, string name) in new[] { (NotesEnding.Crlf, "crlf"), (NotesEnding.Lf, "lf"), (NotesEnding.Cr, "cr") })
		{
			string sign = NotesEnds.Sign(ending), file = Path.Combine(_dir, "rough-" + name + ".cs");
			string text = string.Join(sign, "class A", "{", "\tint x = 1;   // one", "", "    void B() { }", "}");
			File.WriteAllText(file, text);
			NotesWindow w = t.Show(NotesWindow.ForTest(StyleKind.Windows11, false, restore: false));
			_ = w.OpenFile(file);
			t.Until(() => w.QaTab.Editor?.Document?.TextLength == text.Length);
			NotesEditor e = w.QaPage;
			List<string> past = new List<string> { text };
			int now = 0;
			string last = "";
			for (int i = 0; i < 2000; i++)
			{
				// (never between the two halves of a line end)
				int Somewhere()
				{
					int o = dice.Next(text.Length + 1);
					return o > 0 && o < text.Length && text[o - 1] == '\r' && text[o] == '\n' ? o - 1 : o;
				}
				int from = Somewhere(), to = dice.Next(3) == 0 ? Somewhere() : from;
				(from, to) = (Math.Min(from, to), Math.Max(from, to));
				string was = text;
				int op = text.Length > 3000 ? 99 : dice.Next(12);
				if (op is 10 or 11)
				{
					int n = dice.Next(1, 6);
					bool undo = op == 10;
					for (int k = 0; k < n; k++)
					{
						bool can = undo ? now > 0 : now < past.Count - 1;
						if (can != (undo ? e.CanUndo : e.CanRedo))
						{
							t.Check("session " + name, false, $"step {i} after {last}: {(undo ? "undo" : "redo")} {can}");
							return;
						}
						if (can)
						{
							now += undo ? -1 : 1;
							_ = undo ? e.Undo() : e.Redo();
							back++;
						}
					}
					text = past[now];
					last = undo ? "undo" : "redo";
				}
				else
				{
					if (from == to)
					{
						e.TextArea.ClearSelection();
						e.CaretOffset = from;
					}
					else
					{
						e.Choose(from, to - from, dice.Next(2) == 0);
					}
					e.Pause();
					ICSharpCode.AvalonEdit.Document.ITextSourceVersion version = e.Document.Version;
					(List<(string Text, string End)> lines, int a, int b) = Lines(text, from, to);
					switch (op)
					{
					case 0 or 1:
						string word = new[] { "word", "λέξη", "x", "0", "//" }[dice.Next(5)];
						foreach (char c in word)
						{
							e.Type(c.ToString());
						}
						text = text.Substring(0, from) + word + text.Substring(to);
						last = "typing";
						break;
					case 2:
						string line = lines.Take(a).Aggregate("", (s, l) => s + l.Text + l.End);
						string before = text.Substring(line.Length, from - line.Length), indent = before.Substring(0, before.Length - before.TrimStart(' ', '\t').Length);
						e.Type("\n");
						text = text.Substring(0, from) + sign + indent + text.Substring(to);
						last = "a new line";
						break;
					case 3:
						string paste = new[] { "one\r\ntwo", "a\nb\rc", "plain", "\t\r\n" }[dice.Next(4)];
						e.Put(paste);
						text = text.Substring(0, from) + NotesEnds.Made(paste, ending) + text.Substring(to);
						last = "paste";
						break;
					case 4:
						(from == to ? EditingCommands.Backspace : EditingCommands.Delete).Execute(null, e.TextArea);
						if (from == to && from > 0)
						{
							from -= from > 1 && text[from - 1] == '\n' && text[from - 2] == '\r' ? 2 : 1;
						}
						text = text.Remove(from, to - from);
						last = "backspace";
						break;
					case 5:
						e.DuplicateLines();
						List<(string, string)> copy = lines.GetRange(a, b - a + 1);
						if (b == lines.Count - 1)
						{
							lines[b] = (lines[b].Text, sign);
							copy[^1] = (copy[^1].Item1, "");
						}
						lines.InsertRange(b + 1, copy);
						text = Whole(lines);
						last = "duplicate";
						break;
					case 6:
						e.DeleteLines();
						bool end = b == lines.Count - 1;
						lines.RemoveRange(a, b - a + 1);
						if (end && lines.Count > 0)
						{
							lines[^1] = (lines[^1].Text, "");
						}
						text = Whole(lines);
						last = "delete lines";
						break;
					case 7 or 8:
						bool up = op == 7;
						e.MoveLines(up);
						int other = up ? a - 1 : b + 1;
						if (other >= 0 && other < lines.Count)
						{
							string[] ends = lines.Select(l => l.End).ToArray();
							(string, string) gone = lines[other];
							lines.RemoveAt(other);
							lines.Insert(up ? b : a, gone);
							text = string.Concat(lines.Select((l, k) => l.Text + ends[k]));
						}
						last = "move lines";
						break;
					case 9:
						e.Comment("//", "");
						List<int> full = Enumerable.Range(a, b - a + 1).Where(k => lines[k].Text.Trim().Length > 0).ToList();
						if (full.Count > 0)
						{
							bool all = full.All(k => lines[k].Text.TrimStart().StartsWith("//"));
							int least = full.Min(k => lines[k].Text.Length - lines[k].Text.TrimStart().Length);
							foreach (int k in full)
							{
								string s = lines[k].Text;
								int at = s.Length - s.TrimStart().Length;
								lines[k] = (all ? s.Remove(at, s.Length > at + 2 && s[at + 2] == ' ' ? 3 : 2) : s.Insert(least, "// "), lines[k].End);
							}
							text = Whole(lines);
						}
						last = "comment";
						break;
					default:
						e.Choose(200, 2500);
						e.Put("-");
						text = text.Substring(0, 200) + "-" + text.Substring(2700);
						last = "a large cut";
						break;
					}
					if (text != was || version.CompareAge(e.Document.Version) != 0)   // (a word over the same word is a step too)
					{
						past.RemoveRange(now + 1, past.Count - now - 1);
						past.Add(text);
						now++;
					}
				}
				steps++;
				if (e.Document.Text != text)
				{
					t.Check("session " + name, false, $"step {i}, {last} at {from}-{to}: {Show(e.Document.Text, text)} for {Show(text, e.Document.Text)}");
					return;
				}
				if (i % 50 == 0)
				{
					t.Rest(1);   // (drawn in between)
				}
			}
			// ends that were on both sides of a cut can meet: the file is written as the text stands there
			w.Save(w.QaTab);
			t.Until(() => !w.QaTab.Dirty);
			t.Check("session " + name + ": saved as it stands there", File.ReadAllText(file) == text && !w.QaTab.Dirty);
			while (e.CanUndo)
			{
				e.Undo();
			}
			t.Check("session " + name + ": undone to the first letter", e.Document.Text == past[0]);
			w.QaCrash();
		}
		t.Check("session: thousands of random steps as in a plain text", steps >= 6000, $"{steps} steps, {back} back and forward");

		// where they part
		static string Show(string s, string other)
		{
			int at = Math.Max(0, s.AsSpan().CommonPrefixLength(other) - 20);
			return at + ": " + s.Substring(at, Math.Min(60, s.Length - at)).Replace("\r", "\\r").Replace("\n", "\\n");
		}

		static string Whole(List<(string Text, string End)> lines) => string.Concat(lines.Select(l => l.Text + l.End));

		static (List<(string Text, string End)>, int, int) Lines(string text, int from, int to)
		{
			List<(string, string)> all = new List<(string, string)>();
			int start = 0, a = 0, b = 0, bStart = 0;
			for (int i = 0; i <= text.Length; i++)
			{
				if (i == text.Length || text[i] is '\r' or '\n')
				{
					string end = i == text.Length ? "" : text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? "\r\n" : text[i].ToString();
					if (from >= start && from <= i)
					{
						a = all.Count;
					}
					if (to >= start && to <= i)
					{
						(b, bStart) = (all.Count, start);
					}
					all.Add((text.Substring(start, i - start), end));
					i += Math.Max(0, end.Length - 1);
					start = i + 1;
				}
			}
			return (all, a, b > a && to == bStart ? b - 1 : b);
		}
	}

	// ----- the window

	private static void Window_(AppsDiagnostics.Test t)
	{
		NotesWindow w = t.Show(NotesWindow.ForTest(StyleKind.Mac, false, restore: false));
		t.Check("window: begins with an empty note", w.QaTabs.Count == 1 && w.QaTab.Blank && w.QaPage.Document.TextLength == 0 && w.QaWhere == "Line 1, column 1", w.QaWhere);
		string a = Path.Combine(_dir, "w-a.txt"), b = Path.Combine(_dir, "w-b.txt");
		File.WriteAllText(a, string.Join("\n", Enumerable.Range(1, 500).Select(i => "line " + i)));
		File.WriteAllBytes(b, Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("δύο\r\n")).ToArray());
		_ = w.OpenFile(a, 300);
		t.Until(() => w.QaTab.Path == a && w.QaTab.Reading == null);
		t.Rest(60);
		t.Check("window: the first file takes the empty tab and shows the line", w.QaTabs.Count == 1 && w.QaPage.TextArea.Caret.Line == 300 && w.QaPage.VerticalOffset > 1000.0 && w.QaTab.Ending == NotesEnding.Lf && w.QaFoot.Contains("Unix (LF)"), w.QaFoot);
		_ = w.OpenFile(b);
		t.Until(() => w.QaTab.Path == b && w.QaTab.Reading == null);
		t.Check("window: the next one a tab of its own", w.QaTabs.Count == 2 && w.QaPage.Document.Text == "δύο\r\n" && w.QaTab.Coding.Id == "utf16");
		t.Rest(40);
		t.Check("window: characters are counted without the halves of a line end", w.QaCount == "4 characters", w.QaCount);
		_ = w.OpenFile(a.ToUpperInvariant());
		t.Check("window: a file that is open comes to the front", w.QaTabs.Count == 2 && w.QaTab.Path == a);

		// saving
		byte[] before = File.ReadAllBytes(b);
		w.QaTo(1);
		w.QaPage.CaretOffset = 0;
		w.QaPage.Type("ω");
		t.Check("window: a change is seen on the tab", w.QaTab.Dirty && !w.QaTabs[0].Dirty);
		w.QaPage.Undo();
		t.Check("window: taken back, nothing is left to save", !w.QaTab.Dirty);
		w.QaPage.Type("ω");
		Task<bool> save = w.Save(w.QaTab);
		t.Until(() => save.IsCompleted);
		t.Check("window: saved in the encoding it came in", save.Result && !w.QaTab.Dirty && File.ReadAllBytes(b).Length == before.Length + 2 && File.ReadAllText(b) == "ωδύο\r\n" && File.ReadAllBytes(b)[0] == 0xFF);

		// an encoding that cannot hold it
		save = w.SaveWith(NotesCoding.Page(1252));
		t.Until(() => save.IsCompleted);
		t.Rest(20);
		t.Check("window: what an encoding cannot hold is asked before anything is written", !save.Result && w.QaCard.Contains("4 characters") && w.QaCard.Contains("ω") && File.ReadAllText(b) == "ωδύο\r\n", w.QaCard);
		w.QaAnswer("Save as UTF-8");
		t.Until(() => w.QaTab.Coding == NotesCoding.Utf8);
		t.Check("window: as UTF-8 instead", File.ReadAllBytes(b)[0] == 0xCF && File.ReadAllText(b) == "ωδύο\r\n");
		save = w.SaveWith(NotesCoding.Page(1253));
		t.Until(() => save.IsCompleted);
		t.Check("window: as Greek", save.Result && File.ReadAllBytes(b).Length == 6 && File.ReadAllBytes(b)[0] == 0xF9);
		w.OpenAgain(NotesCoding.Page(1251));
		t.Until(() => w.QaTab.Coding.Id == "cp1251");
		t.Check("window: open again with another encoding, and back", w.QaPage.Document.Text == "щдэп\r\n", w.QaPage.Document.Text);
		w.OpenAgain(NotesCoding.Page(1253));
		t.Until(() => w.QaTab.Coding.Id == "cp1253");
		t.Check("window: and nothing was written by that", w.QaPage.Document.Text == "ωδύο\r\n" && !w.QaTab.Dirty && File.ReadAllBytes(b).Length == 6);

		// changed by others
		File.WriteAllText(b, "from outside\r\nωδύο\r\n");
		w.LookOutside();
		t.Until(() => w.QaPage.Document.Text.StartsWith("from"));
		t.Check("window: changed outside, read again by itself", w.QaPage.Document.Text == "from outside\r\nωδύο\r\n" && !w.QaTab.Dirty && w.QaCard == "", w.QaCard);
		w.QaPage.Type("mine ");
		File.WriteAllText(b, "outside again, longer");
		w.LookOutside();
		t.Until(() => w.QaCard.Length > 0);
		t.Check("window: with changes of one's own it asks", w.QaCard.Contains("changed by another program") && w.QaPage.Document.Text.Contains("mine "), w.QaCard);
		w.QaAnswer("Keep mine");
		save = w.Save(w.QaTab);
		t.Until(() => w.QaCard.Length > 0);
		t.Check("window: saving over a file that changed asks too", w.QaCard.Contains("changed by another program") && File.ReadAllText(b) == "outside again, longer", w.QaCard);
		w.QaAnswer("Save mine");
		t.Until(() => !w.QaTab.Dirty);
		t.Check("window: and then writes", File.ReadAllText(b).Contains("mine "));
		File.Delete(b);
		w.LookOutside();
		t.Until(() => w.QaTab.Gone);
		t.Check("window: a file that was taken away stays here", w.QaTab.Dirty && w.QaPage.Document.TextLength > 0 && w.QaCard.Contains("no longer"), w.QaCard);
		save = w.Save(w.QaTab);
		t.Until(() => save.IsCompleted);
		t.Check("window: and can be saved again", File.Exists(b) && !w.QaTab.Dirty);

		File.SetAttributes(b, FileAttributes.ReadOnly);
		w.QaPage.Type("x");
		save = w.Save(w.QaTab);
		t.Until(() => w.QaCard.Contains("read-only"));
		string c = Path.Combine(_dir, "w-c.cs");
		w.AskPathForTest = _ => c;
		t.Check("window: read-only is told", w.QaCard.Contains("read-only"), w.QaCard);
		w.QaAnswer("Save as");
		t.Until(() => w.QaTab.Path == c && !w.QaTab.Dirty);
		t.Check("window: and saved as another file", File.Exists(c) && w.QaTab.Path == c && w.QaPage.Numbers && w.QaPage.SyntaxHighlighting?.Name == "C#");
		File.SetAttributes(b, FileAttributes.Normal);

		// finding
		w.QaTo(0);
		w.QaPage.CaretOffset = 0;
		w.QaFind("line 4");
		t.Until(() => w.QaHits.Length > 0 && w.QaHits != "Not found" && w.QaHits.Contains("of"));
		t.Check("window: found and counted", w.QaHits == "1 of 111" && w.QaPage.SelectedText == "line 4", w.QaHits);
		w.Step(1);
		t.Check("window: the next one", w.QaHits == "2 of 111" && w.QaPage.TextArea.Caret.Line == 40, w.QaHits + " line " + w.QaPage.TextArea.Caret.Line);
		w.Step(-1);
		w.Step(-1);
		t.Check("window: and around the end", w.QaHits == "111 of 111" && w.QaPage.TextArea.Caret.Line == 499, w.QaHits);
		string whole = w.QaPage.Document.Text;
		w.QaFind("line 4(\\d)$", pattern: true, with: "row $1");
		t.Until(() => w.QaHits.EndsWith("of 10"));
		w.ReplaceOne();
		t.Until(() => w.QaHits.EndsWith("of 9"), 2000);
		t.Check("window: one replaced, on to the next", w.QaPage.Document.Text.Contains("row ") && w.QaHits.EndsWith("of 9"), w.QaHits);
		Task all = w.ReplaceAll();
		t.Until(() => all.IsCompleted);
		t.Check("window: all replaced", w.QaPage.Document.Text == System.Text.RegularExpressions.Regex.Replace(whole, "(?m)line 4(\\d)$", "row $1"));
		w.QaPage.Undo();
		w.QaPage.Undo();
		t.Check("window: and each of it one step back", w.QaPage.Document.Text == whole && !w.QaTab.Dirty);
		w.QaFind("[", pattern: true);
		t.Rest(40);
		t.Check("window: a pattern that is not finished", w.QaHits == "Not a complete pattern", w.QaHits);
		w.QaCloseBar();

		// endings
		w.Endings(NotesEnding.Crlf);
		t.Check("window: other line endings", w.QaPage.Document.Text == whole.Replace("\n", "\r\n") && w.QaTab.Dirty && w.QaTab.Ending == NotesEnding.Crlf);
		w.QaPage.Undo();
		t.Check("window: taken back, new lines end as before too", w.QaPage.Document.Text == whole && w.QaTab.Ending == NotesEnding.Lf && !w.QaTab.Dirty);

		// keys, zoom, tabs
		w.QaKey(Key.OemPlus, ctrl: true);
		double larger = w.QaPage.FontSize;
		w.QaKey(Key.D0, ctrl: true);
		t.Check("window: zoom", Math.Abs(larger - 15.4) < 0.01 && w.QaPage.FontSize == 14.0);
		w.QaKey(Key.T, ctrl: true);
		t.Check("window: a new tab, and its name are its first words", w.QaTabs.Count == 3 && w.QaTab.Blank);
		w.QaPage.Type("Shopping for the weekend and a good deal more than that");
		t.Rest(40);
		t.Check("window: title", w.Title == "Shopping for the weekend and a - Notes", w.Title);
		w.QaKey(Key.Tab, ctrl: true);
		t.Check("window: Ctrl+Tab goes round", w.QaTab == w.QaTabs[(w.QaTabs.FindIndex(x => x.Path == null) + 1) % 3]);
		w.CloseTab(w.QaTabs.First(x => x.Path == null));
		t.Check("window: closing a tab with changes asks", w.QaCard.Contains("Save the changes") && w.QaTabs.Count == 3, w.QaCard);
		w.QaAnswer("Do not save");
		t.Check("window: closed", w.QaTabs.Count == 2);
		w.QaKey(Key.T, ctrl: true, shift: true);
		t.Check("window: and brought back", w.QaTabs.Count == 3 && w.QaPage.Document.Text.StartsWith("Shopping"));
		w.QaPage.Document.Text = "";
		t.Check("window: every menu can be made", w.QaMenus().All(m => m.Items.Count > 0));

		// a clipboard of our own
		DataObject mine = new DataObject();
		mine.SetText("1\n2");
		NotesEditor.ClipboardForTest = () => mine;
		w.QaTo(w.QaTabs.FindIndex(x => x.Path == a));
		w.QaPage.TextArea.ClearSelection();
		w.QaPage.CaretOffset = 0;
		ApplicationCommands.Paste.Execute(null, w.QaPage.TextArea);
		NotesEditor.ClipboardForTest = null;
		t.Check("window: paste takes the file's own endings", w.QaPage.Document.Text.StartsWith("1\n2line 1"), w.QaPage.Document.Text.Substring(0, 12));

		// a file that is not there, a folder
		_ = w.OpenFile(Path.Combine(_dir, "not-there.txt"));
		t.Until(() => w.QaCard.Length > 0);
		t.Check("window: a name that is not there yet", w.QaCard.Contains("is not there"), w.QaCard);
		int had = w.QaTabs.Count;
		w.QaAnswer("Close");
		t.Check("window: and not kept", w.QaTabs.Count == had - 1);
		_ = w.OpenFile(_dir);
		t.Until(() => w.QaCard.Length > 0);
		t.Check("window: a folder is told", w.QaCard.Contains("is a folder"), w.QaCard);

		// without bringing back: closing asks
		w.Close();
		t.Check("window: without keeping, closing asks", w.IsVisible && w.QaCard.Contains("not saved") || w.QaCard.Contains("Save the changes"), w.QaCard);
		w.QaAnswer("Do not save");
		t.Rest(30);
		t.Check("window: closed", !w.IsVisible && !SmallApp.All<NotesWindow>().Any());

		// one line of a million letters
		string long_ = Path.Combine(_dir, "long.json");
		File.WriteAllText(long_, "{\"a\":\"" + new string('x', 3_000_000) + "\"}");
		NotesWindow l = t.Show(NotesWindow.ForTest(StyleKind.Windows11, false, restore: false));
		long t0 = Stopwatch.GetTimestamp();
		_ = l.OpenFile(long_);
		t.Until(() => l.QaTab.Reading == null);
		l.UpdateLayout();
		double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
		t0 = Stopwatch.GetTimestamp();
		l.QaPage.CaretOffset = 5;
		l.QaPage.Type("y");
		l.UpdateLayout();
		double key = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
		t.Check("window: a line of 3 million letters", ms < 1500.0 && key < 120.0 && l.QaPage.Document.TextLength == 3_000_009, $"open {ms:0} ms, a key {key:0} ms");
		l.QaCrash();
	}

	// ----- closing, crashing and coming back

	private static void Session(AppsDiagnostics.Test t)
	{
		string folder = Path.Combine(_dir, "session");
		NotesWindow.FolderForTest = folder;
		try
		{
			string a = Path.Combine(_dir, "s-a.txt"), c = Path.Combine(_dir, "s-c.txt");
			File.WriteAllText(a, string.Join("\r\n", Enumerable.Range(1, 400).Select(i => "row " + i)));
			File.WriteAllText(c, "clean");
			NotesWindow w = t.Show(NotesWindow.ForTest(StyleKind.Mac, false));
			w.QaPage.Type("an idea");
			w.QaPage.Type(" that has no file");
			_ = w.OpenFile(c);
			t.Until(() => w.QaTab.Path == c && w.QaTab.Reading == null);
			_ = w.OpenFile(a, 250);
			t.Until(() => w.QaTab.Path == a && w.QaTab.Reading == null);
			t.Rest(60);
			w.QaPage.Type("changed ");
			w.QaPage.Choose(w.QaPage.CaretOffset - 8, 7);
			double top = w.QaPage.VerticalOffset;
			t.Until(() => Directory.Exists(folder) && Directory.GetFiles(folder, "*.note").Length == 2, 3000);
			t.Rest(100);
			t.Check("session: kept a second after typing", Directory.GetFiles(folder, "*.note").Length == 2 && File.ReadAllText(a).Contains("row 250") && !File.ReadAllText(a).Contains("changed"));
			w.QaCrash();   // (nothing is written any more)

			w = t.Show(NotesWindow.ForTest(StyleKind.Mac, false));
			t.Until(() => w.QaTabs.Count == 3 && w.QaTab.Editor?.Document != null && w.QaTab.Reading == null);
			t.Rest(80);
			t.Check("session: after a crash everything is back", w.QaTabs.Count == 3 && w.QaTab.Path == a && w.QaTab.Dirty && w.QaPage.Document.Text.Contains("changed row 250") && !w.QaTabs[1].Dirty && w.QaTabs[0].Dirty && w.QaTabs[0].Name == "an idea that has no file", string.Join(",", w.QaTabs.Select(x => x.Name + (x.Dirty ? "*" : ""))));
			t.Check("session: with selection and place", w.QaPage.SelectedText.Length <= 8 && Math.Abs(w.QaPage.VerticalOffset - top) < 40.0, $"\"{w.QaPage.SelectedText}\" {w.QaPage.VerticalOffset:0} for {top:0}");
			w.QaTo(0);
			t.Until(() => w.QaTab.Editor?.Document != null && w.QaTab.Reading == null);
			t.Check("session: the note without a file", w.QaPage.Document.Text == "an idea that has no file");
			w.QaPage.CaretOffset = 0;
			w.QaPage.Type("Still ");
			w.Close();   // (at once: the last letters are kept by the closing)
			t.Check("session: closing asks nothing", !w.IsVisible);

			File.WriteAllText(c, "changed while closed");
			w = t.Show(NotesWindow.ForTest(StyleKind.Mac, false));
			t.Until(() => w.QaTab.Editor?.Document != null && w.QaTab.Reading == null);
			t.Check("session: the last letters too", w.QaPage.Document.Text == "Still an idea that has no file", w.QaPage.Document.Text);
			w.QaTo(1);
			t.Until(() => w.QaTab.Editor?.Document != null && w.QaTab.Reading == null);
			t.Check("session: a file without changes is read as it is now", w.QaPage.Document.Text == "changed while closed" && !w.QaTab.Dirty);
			w.QaTo(2);
			t.Until(() => w.QaTab.Editor?.Document != null && w.QaTab.Reading == null);
			Task<bool> save = w.Save(w.QaTab);
			t.Until(() => save.IsCompleted);
			t.Check("session: what came back can be saved", save.Result && File.ReadAllText(a).Contains("changed row 250") && !w.QaTab.Dirty);

			w.QaSet("restore", "0");
			w.QaTo(0);
			t.Until(() => w.QaTab.Reading == null);
			w.Close();
			t.Check("session: without bringing back, closing asks", w.IsVisible && w.QaCard.Length > 0, w.QaCard);
			w.QaAnswer("Do not save");
			t.Rest(50);
			t.Check("session: and nothing is left behind", !w.IsVisible && Directory.GetFiles(folder, "*.note").Length == 0);
			w = t.Show(NotesWindow.ForTest(StyleKind.Mac, false));
			t.Check("session: the next one begins empty", w.QaTabs.Count == 1 && w.QaTab.Blank);
			w.QaSet("restore", null);
			w.Close();
		}
		finally
		{
			NotesWindow.FolderForTest = null;
		}
	}

	// Each of these once lost letters, or wrote over something that nobody had been asked about.
	private static void Losses(AppsDiagnostics.Test t)
	{
		string folder = Path.Combine(_dir, "losses");
		NotesWindow.FolderForTest = folder;
		try
		{
			string a = Path.Combine(_dir, "l-a.txt"), b = Path.Combine(_dir, "l-b.txt"), u = Path.Combine(_dir, "l-u.txt");
			File.WriteAllText(a, "one");
			File.WriteAllText(b, "from the disk");
			File.WriteAllText(u, "sixteen", Encoding.Unicode);
			NotesWindow w = null!;
			bool Ready(string path) => t.Until(() => w.QaTab.Path == path && w.QaTab.Editor?.Document != null && w.QaTab.Reading == null);
			bool Saved()
			{
				Task<bool> s = w.Save(w.QaTab);
				return t.Until(() => s.IsCompleted) && s.Result;
			}
			w = t.Show(NotesWindow.ForTest(StyleKind.Mac, false));
			_ = w.OpenFile(a);
			Ready(a);
			w.QaPage.CaretOffset = 3;
			w.QaPage.Type(" two");
			bool saved = Saved(), clean = !w.QaTab.Dirty;
			w.QaPage.Type("!");
			t.Check("losses: a letter typed right after a save is a change", saved && clean && w.QaTab.Dirty && File.ReadAllText(a) == "one two");
			Saved();
			clean = !w.QaTab.Dirty;
			t.Rest(1300);
			File.Delete(a);
			w.LookOutside();
			bool gone = t.Until(() => w.QaTab.Gone);
			w.Close();
			w = t.Show(NotesWindow.ForTest(StyleKind.Mac, false));
			Ready(a);
			t.Check("losses: a file that was deleted after a save is kept as a note", clean && gone && w.QaTab.Dirty && w.QaPage.Document.Text == "one two!", w.QaPage.Document?.Text ?? "nothing");

			_ = w.OpenFile(b);
			Ready(b);
			w.QaPage.Type("kept ");
			w.QaKeepNow();
			t.Until(() => Directory.GetFiles(folder, "*.note").Length == 2);
			t.Rest(200);
			w.QaCrash();
			NotesWindow.SlowForTest = 500;
			w = t.Show(NotesWindow.ForTest(StyleKind.Mac, false));
			NotesWindow.SlowForTest = 0;
			_ = w.OpenFile(b);   // (opened again before what was kept has been read)
			t.Until(() => w.QaTabs.Any(x => x.Path == b && x.Dirty), 3000);
			w.QaTo(w.QaTabs.FindIndex(x => x.Path == b));
			Ready(b);
			t.Check("losses: opened before the kept text was read, the kept text stays", w.QaTabs.Count(x => x.Path == b) == 1 && w.QaTab.Dirty && w.QaPage.Document.Text == "kept from the disk", w.QaPage.Document.Text);
			w.QaKeepNow();
			t.Rest(400);
			w.QaCrash();

			FileStream[] held = Directory.GetFiles(folder, "*.note").Select(f => new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None)).ToArray();
			w = t.Show(NotesWindow.ForTest(StyleKind.Mac, false));
			t.Until(() => w.QaCard.Length > 0, 6000);
			string told = w.QaCard;
			w.QaKeepNow();
			t.Rest(300);
			bool there = w.QaTabs.Exists(x => x.Path == b) && Directory.GetFiles(folder, "*.note").Length == held.Length;
			Array.ForEach(held, f => f.Dispose());
			w.QaAnswer("Try again");
			Ready(b);
			t.Check("losses: a kept text that cannot be read is told, and waited for", told.Contains("cannot be read now") && there && t.Until(() => w.QaPage.Document?.Text == "kept from the disk"), told);

			int notes = w.QaTabs.Count;
			w.NewTab("mine");
			w.AskPathForTest = _ => b;
			saved = Saved();
			w.AskPathForTest = null;
			t.Check("losses: saved over a file whose tab has changes, the changes stay as a note", saved && File.ReadAllText(b) == "mine" && w.QaTabs.Count(x => x.Path == b) == 1 && w.QaTabs.Count == notes + 1 && w.QaTabs.Exists(x => x.Path == null && x.Dirty), string.Join(", ", w.QaTabs.Select(x => x.Name + (x.Dirty ? "*" : "") + (x.Path == null ? " (note)" : ""))));

			_ = w.OpenFile(u);
			Ready(u);
			w.QaKey(Key.W, ctrl: true);
			bool closed = !w.QaTabs.Exists(x => x.Path == u);
			w.QaKey(Key.T, ctrl: true, shift: true);
			Ready(u);
			w.QaPage.Type("is ");
			saved = Saved();
			byte[] now = File.ReadAllBytes(u);
			t.Check("losses: a tab that was closed comes back with its encoding", closed && saved && now.Length > 2 && now[0] == 0xFF && now[1] == 0xFE && File.ReadAllText(u) == "is sixteen", w.QaTab.Coding.Name);
			w.QaSet("restore", "0");
			w.Close();
			w.QaAnswer("Do not save");
			w.QaSet("restore", null);
		}
		finally
		{
			NotesWindow.SlowForTest = 0;
			NotesWindow.FolderForTest = null;
		}
	}

	// ----- colours

	private static void Colours(AppsDiagnostics.Test t)
	{
		List<string> bad = new List<string>();
		double least = 99.0;
		foreach (bool dark in new[] { true, false })
		{
			ShellTheme.ForceForTest(dark);
			foreach (StyleKind k in Enum.GetValues<StyleKind>())
			{
				WindowGlass.Qa = k == StyleKind.Mac;
				FilesLook look = new FilesLook(k, glass: k == StyleKind.Mac);
				foreach (NotesColours.Part p in Enum.GetValues<NotesColours.Part>().Where(p => p != NotesColours.Part.Plain))
				{
					double c = FlyoutPalette.Contrast(NotesColours.Tone(p, look), ((SolidColorBrush)look.Plain).Color);
					least = Math.Min(least, c);
					if (c < 4.5)
					{
						bad.Add($"{k} {(dark ? "dark" : "light")} {p} {c:0.0}");
					}
				}
				WindowGlass.Qa = false;
			}
		}
		ShellTheme.ForceForTest(true);
		t.Check("colours: all readable on every page", bad.Count == 0, $"least {least:0.0}:1 {string.Join(", ", bad)}");
		t.Check("colours: every kind of code is known", NotesColours.Names.All(n => NotesTongues.Names.Contains(n) || HighlightingManager.Instance.GetDefinition(n) != null));
		t.Note("     " + string.Join(" ", NotesColours.Names.Except(NotesTongues.Names).SelectMany(n => HighlightingManager.Instance.GetDefinition(n).NamedHighlightingColors).GroupBy(c => c.Name).Select(g => g.Key + "=" + NotesColours.Of(g.First()))));
	}

	// ----- large files

	private static void Large(AppsDiagnostics.Test t)
	{
		foreach (int mb in new[] { 20, 100 })
		{
			string file = Path.Combine(_dir, "large-" + mb + ".log");
			byte[] line = B("2026-12-31 12:34:56.789 [info] something happened in the service, number 000000, and that was all there was\r\n");
			using (FileStream f = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
			{
				long n = (long)mb << 20;
				for (long i = 0; f.Position < n; i++)
				{
					string digits = (i % 1000000).ToString("000000");
					for (int k = 0; k < 6; k++)
					{
						line[73 + k] = (byte)digits[k];
					}
					f.Write(line);
				}
			}
			NotesWindow w = t.Show(NotesWindow.ForTest(StyleKind.Mac, false, restore: false));
			long longest = 0L, last = Stopwatch.GetTimestamp(), t0 = last;
			TimeSpan paused = GC.GetTotalPauseDuration();
			_ = w.OpenFile(file);
			string words = "";
			while (w.QaTab.Reading != null && Stopwatch.GetElapsedTime(t0).TotalSeconds < 30.0)
			{
				t.Rest(1);
				long now = Stopwatch.GetTimestamp();
				longest = Math.Max(longest, now - last);
				last = now;
				words = w.QaWaits.Length > words.Length ? w.QaWaits : words;
			}
			w.UpdateLayout();
			longest = Math.Max(longest, Stopwatch.GetTimestamp() - last);
			double open = Stopwatch.GetElapsedTime(t0).TotalMilliseconds, held = longest * 1000.0 / Stopwatch.Frequency;
			t.Check($"large: {mb} MB open without holding up the window", w.QaPage.Document.TextLength >= mb << 20 && held < 500.0 && !w.QaPage.Wraps, $"{open:0} ms, at most {held:0} ms without an answer (collections {(GC.GetTotalPauseDuration() - paused).TotalMilliseconds:0} ms in all), \"{words}\", {w.QaPage.Document.LineCount:N0} lines");
			t0 = Stopwatch.GetTimestamp();
			w.QaPage.ScrollToVerticalOffset(w.QaPage.ExtentHeight / 2.0);
			w.UpdateLayout();
			double scroll = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
			w.QaPage.CaretOffset = w.QaPage.Document.TextLength / 2;
			t0 = Stopwatch.GetTimestamp();
			for (int i = 0; i < 20; i++)
			{
				w.QaPage.Type("x");
				w.UpdateLayout();
			}
			double key = Stopwatch.GetElapsedTime(t0).TotalMilliseconds / 20.0;
			w.QaFind("number 0001");
			t0 = Stopwatch.GetTimestamp();
			t.Until(() => w.QaHits.Length > 0, 15000);
			double find = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
			w.QaCloseBar();
			t0 = Stopwatch.GetTimestamp();
			Task<bool> save = w.Save(w.QaTab);
			double held2 = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
			t.Until(() => save.IsCompleted, 20000);
			double wrote = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
			t.Check($"large: {mb} MB scrolled, typed into, searched, saved", save.Result && new FileInfo(file).Length == w.QaPage.Document.TextLength && key < 30.0 && scroll < 200.0, $"to the middle {scroll:0} ms, a key {key:0.0} ms, all \"{"number 0001"}\" {find:0} ms, saved in {wrote:0} ms ({held2:0} ms of it on the window)");
			w.QaCrash();
			t.Rest(30);
			File.Delete(file);
		}
		GC.Collect();
	}

	// ----- speed and memory

	private static void Speed(AppsDiagnostics.Test t)
	{
		List<double> made = new List<double>(), laid = new List<double>();
		for (int i = 0; i < 8; i++)
		{
			long t0 = Stopwatch.GetTimestamp();
			NotesWindow w = NotesWindow.ForTest(StyleKind.Mac, false, restore: false);
			double m = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
			FrameworkElement root = (FrameworkElement)w.Content;
			w.Content = null;
			foreach (object key in w.Resources.Keys)
			{
				root.Resources[key] = w.Resources[key];
			}
			root.Measure(new Size(860.0, 620.0));
			root.Arrange(new Rect(0.0, 0.0, 860.0, 620.0));
			double l = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
			made.Add(m);
			laid.Add(l);
			w.Content = root;
			w.Close();
			t.Rest(5);
		}
		double warm = laid.Skip(2).OrderBy(x => x).ElementAt(3);
		t.Check("speed: made and laid out", warm < 60.0, $"the first time {laid[0]:0} ms (made {made[0]:0}), the second {laid[1]:0} ms, then {warm:0.0} ms (made {made.Skip(2).OrderBy(x => x).ElementAt(3):0.0})");
		t.Check("speed: a window that was never shown leaves nothing open", !SmallApp.All<NotesWindow>().Any());
		NotesWindow.Rehearse();
		t.Check("speed: rehearsed and gone", !SmallApp.All<NotesWindow>().Any());
		string file = Path.Combine(_dir, "small.txt");
		File.WriteAllText(file, string.Join("\r\n", Enumerable.Repeat("a usual line of text in a usual file", 300)));
		List<double> shown = new List<double>();
		for (int i = 0; i < 4; i++)
		{
			long t0 = Stopwatch.GetTimestamp();
			NotesWindow w = NotesWindow.ForTest(StyleKind.Mac, false, restore: false);
			_ = w.OpenFile(file);
			(w.WindowStartupLocation, w.Left, w.Top, w.ShowActivated, w.ShowInTaskbar) = (WindowStartupLocation.Manual, -6000.0, -6000.0, false, false);
			w.Show();
			w.UpdateLayout();
			shown.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
			if (i == 0)
			{
				t.Check("speed: a small file is there with the window", w.QaPage?.Document.TextLength > 1000);
			}
			w.QaCrash();
			t.Rest(20);
		}
		t.Note("     made, filled from a file and shown: " + string.Join(", ", shown.Select(x => x.ToString("0"))) + " ms");
	}

	private static void Leak(AppsDiagnostics.Test t)
	{
		foreach ((string what, Action<NotesWindow> with) in new (string, Action<NotesWindow>)[]
		{
			("typed into, searched, its menus opened", w =>
			{
				w.NewTab("class A { }");
				w.QaPage.Type("x");
				w.QaFind("class");
				t.Rest(60);
				w.QaMenus();
			}),
			("pasted into, with the line there", w => w.QaPage.Pasted(RegFull)),
			("pasted into, checked and tidied", w =>
			{
				w.QaPage.Pasted("{\"a\": [1, 2]}");
				w.Tidy();
				w.Check();
				w.QaPage.Undo();
				w.QaKindMenu();
			})
		})
		{
			List<WeakReference> all = new List<WeakReference>();
			for (int i = 0; i < 4; i++)
			{
				all.AddRange(One(t, with));
			}
			for (int i = 0; i < 12 && all.Any(r => r.IsAlive); i++)
			{
				t.Rest(60);
				GC.Collect();
				GC.WaitForPendingFinalizers();
				GC.Collect();
			}
			// (the last one that had the keyboard may still be held by WPF's own input)
			int alive = all.Count(r => r.IsAlive);
			t.Check("memory: closed windows, pages and texts are let go, " + what, alive <= 3, $"{alive} of {all.Count} still there: {string.Join(", ", all.Where(r => r.IsAlive).Select(r => r.Target?.GetType().Name))}");
		}

		// other colours make the frame anew: the light behind the line of before no longer listens to the page (it held the old frame)
		NotesWindow o = t.Show(NotesWindow.ForTest(StyleKind.Mac, false, restore: false));
		int Ears() => (typeof(ICSharpCode.AvalonEdit.Editing.Caret).GetField("PositionChanged", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(o.QaPage.TextArea.Caret) as Delegate)?.GetInvocationList().Length ?? -1;
		int before = Ears();
		for (int i = 0; i < 6; i++)
		{
			ShellTheme.ForceForTest(i % 2 != 0);
			t.Rest(30);
		}
		t.Check("memory: other colours leave nothing behind on the page", before > 0 && Ears() == before, $"{before} listen, then {Ears()}");
		o.QaCrash();

		[MethodImpl(MethodImplOptions.NoInlining)]
		static WeakReference[] One(AppsDiagnostics.Test t, Action<NotesWindow> with)
		{
			NotesWindow w = t.Show(NotesWindow.ForTest(StyleKind.Mac, false, restore: false));
			with(w);
			t.Rest(60);
			WeakReference[] r = { new WeakReference(w), new WeakReference(w.QaPage), new WeakReference(w.QaPage.Document) };
			w.QaCrash();
			return r;
		}
	}

	// ----- pictures

	private static void Pictures(AppsDiagnostics.Test t)
	{
		string text = Path.Combine(_dir, "Meeting notes.txt"), code = Path.Combine(_dir, "Greeter.cs"), list = Path.Combine(_dir, "Shopping.txt");
		File.WriteAllText(text, "Meeting, Thursday\r\n\r\nThe new front page goes live on the 14th. Anna has the texts, the pictures are still missing, and nobody has looked at the old links yet. We meet again on Monday at ten, in the small room because the large one is taken.\r\n\r\nTo do\r\n- ask for the pictures\r\n- go through the old links\r\n- a word to the people who write the newsletter\r\n\r\nΣημείωση: τα κείμενα στα ελληνικά τα έχει η Μαρία.\r\n\r\nNumbers from last month: 12 408 visits, 3.1 pages each, 41 % on a telephone.\r\n");
		File.WriteAllText(list, "bread\r\n");
		File.WriteAllText(code, "using System;\r\n\r\n// Says hello to whoever is named on the line.\r\npublic sealed class Greeter\r\n{\r\n\tprivate const int Most = 3;\r\n\r\n\tpublic static int Main(string[] names)\r\n\t{\r\n\t\tforeach (string name in names)\r\n\t\t{\r\n\t\t\tif (name.Length > Most && name != null)\r\n\t\t\t{\r\n\t\t\t\tConsole.WriteLine(\"Hello, \" + name + '!');\r\n\t\t\t}\r\n\t\t}\r\n\t\treturn 0;\r\n\t}\r\n}\r\n");
		NotesWindow Made(StyleKind k, bool g)
		{
			NotesWindow w = NotesWindow.ForTest(k, g, restore: false);
			_ = w.OpenFile(list);
			t.Until(() => w.QaTab.Reading == null);
			_ = w.OpenFile(text);
			t.Until(() => w.QaTab.Reading == null);
			w.NewTab("An idea for the garden");
			w.QaTo(1);
			return w;
		}
		t.Pictures(Made, w =>
		{
			NotesEditor e = ((NotesWindow)w).QaPage;
			e.Choose(e.Document.Text.IndexOf("Anna", StringComparison.Ordinal), 18);
		}, 860.0, 560.0);
		t.Pictures(Made, w =>
		{
			((NotesWindow)w).QaFind("the", with: "a");
			t.Until(() => ((NotesWindow)w).QaHits.Length > 0);
			t.Rest(60);
		}, 760.0, 520.0, "find");
		t.Pictures((k, g) =>
		{
			NotesWindow w = NotesWindow.ForTest(k, g, restore: false);
			_ = w.OpenFile(code);
			t.Until(() => w.QaTab.Reading == null);
			return w;
		}, w =>
		{
			NotesEditor e = ((NotesWindow)w).QaPage;
			e.CaretOffset = e.Document.Text.IndexOf("if (name", StringComparison.Ordinal);
			e.Type("x");
			((NotesWindow)w).CloseTab(((NotesWindow)w).QaTab);
			t.Rest(60);
		}, 760.0, 520.0, "code");
		// (they have unsaved text, so that closing them only asked)
		foreach (NotesWindow w in SmallApp.All<NotesWindow>().ToArray())
		{
			w.QaCrash();
		}
		t.Check("pictures", !SmallApp.All<NotesWindow>().Any());
	}
}
