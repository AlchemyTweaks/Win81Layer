#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Input;

namespace Win81Layer;

// That what is done is done to the file that was meant, and that it is asked about where it has to be. The names are in the one small list
// that Cut writes (a drive Y: that is not there), disks are made up, and three small text files are moved about in the folder of the test.
internal static partial class SeekDiagnostics
{
	private const long Disk = 0x9234ABCDL;

	private const uint OfRoot = Volume.Root, Mixed0 = 2000u;

	private static readonly (uint Rec, uint In, string Name, bool Folder)[] Some =
	{
		(Mixed0, OfRoot, "Windows", true), (Mixed0 + 1, Mixed0, "Installer", true), (Mixed0 + 2, Mixed0 + 1, "1a2b3c.msi", false), (Mixed0 + 3, Mixed0, "Cache", true), (Mixed0 + 4, Mixed0 + 3, "font cache.dat", false),
		(Mixed0 + 5, OfRoot, "ProgramData", true), (Mixed0 + 6, Mixed0 + 5, "maker settings.dat", false), (Mixed0 + 7, OfRoot, "Work", true), (Mixed0 + 8, Mixed0 + 7, "mine.txt", false),
		(Mixed0 + 9, Mixed0 + 7, "Album", true), (Mixed0 + 10, Mixed0 + 7, "Album ", true), (Mixed0 + 11, Mixed0 + 7, "what?.txt", false), (Mixed0 + 12, Mixed0 + 7, "what1.txt", false), (Mixed0 + 13, Mixed0 + 7, "other.txt", false)
	};

	private static void Mixed(NamesFile.Maker m)
	{
		foreach ((uint rec, uint parent, string name, bool folder) in Some)
		{
			m.Add(rec, parent, name.AsSpan(), new NamesFile.Trait { Kind = folder ? NamesFile.Dir : (byte)0 });
		}
	}

	private static void Chosen(AppsDiagnostics.Test t, string folder)
	{
		char[] y = { 'Y' };
		bool kept = AppsKept.Qa;
		AppsKept.Qa = true;
		uint? disk = (uint)Disk;
		Volume.QaSerial = _ => disk;
		SeekBase.QaJournal = (_, _) => true;
		SeekBase.QaSeen = (_, _) => default;
		SeekEngine.QaAsk = (_, _) => System.Threading.Tasks.Task.CompletedTask;
		try
		{
			Disks(t, folder, y, n => disk = n);
			disk = (uint)Disk;
			Numbers(t, folder, y);
			Asked(t, folder, y);
			Places(t, folder, y);
			Quick(t);
		}
		finally
		{
			(Volume.QaSerial, SeekBase.QaJournal, SeekBase.QaSeen, SeekEngine.QaAsk, AppsKept.Qa) = (null, null, null, null, kept);
		}
	}

	// Two disks that take turns under one letter.
	private static void Disks(AppsDiagnostics.Test t, string folder, char[] y, Action<uint?> put)
	{
		string Lists()
		{
			using SeekBase b = SeekBase.Open(folder, y);
			return b.Drives.Length + "/" + new string(b.Missing.ToArray());
		}
		string same = Lists();
		put(7u);
		string other = Lists();
		put(null);
		string silent = Lists();
		t.Check("Find files: the list of another disk that had the letter is none", same == "1/" && other == "0/Y" && silent == "1/", $"{same}, another disk {other}, one without a number {silent}");

		string? was = FileNames.TestFolder;
		FileNames.TestFolder = folder;
		try
		{
			put((uint)Disk);
			using FileNames names = new FileNames();
			string before = new string(names.Open(y)) + names.Count;
			put(7u);
			string after = new string(names.Open(y)) + names.Count;
			t.Check("Quick Search: the same, also when its list is open already", before == (300 + Some.Length).ToString() && after == "Y0", before + ", then " + after);
		}
		finally
		{
			FileNames.TestFolder = was;
		}
		bool old = NamesFile.Fits(default, 'Y');
		Volume.QaSerial = null;
		uint? real = Volume.Serial(Environment.SystemDirectory[0]);
		Volume.QaSerial = _ => (uint)Disk;
		put((uint)Disk);
		t.Check("a list from before disks were marked stays good, and a real disk says its number", old && real is > 0u, $"{old} {real is > 0u}");

		// one drive is there, the other one's list is another disk's: that is said
		SeekBase.QaShut = true;
		Func<char[], Action<char, long>, System.Threading.Tasks.Task>? ask = SeekEngine.QaAsk;
		SeekEngine.QaAsk = null;
		SeekWindow w = Open(t, folder, "mine", letters: new[] { 'Y', 'X' });
		t.Check("a drive whose names are not there is said", t.Until(() => w.QaRight.Contains("X: was not read yet")) && w.QaCount == 1, w.QaRight);
		Gone(t, w);
		(SeekBase.QaShut, SeekEngine.QaAsk) = (null, ask);
	}

	// A drive gives the number of a file that is gone to a new one.
	private static void Numbers(AppsDiagnostics.Test t, string folder, char[] y)
	{
		using SeekBase from = SeekBase.Open(folder, y), to = SeekBase.Open(folder, y);
		bool told = false;
		SeekBase.QaJournal = (_, take) =>
		{
			if (!told)
			{
				take(Mixed0 + 8, Mixed0 + 7, "mine.txt", SeekVolume.Deleted, 0x20u);
				take(Mixed0 + 8, Mixed0 + 7, "theirs.txt", SeekVolume.Made, 0x20u);
				take(Mixed0 + 12, Mixed0 + 5, "what1.txt", SeekVolume.Named, 0x20u);
				told = true;
			}
			return true;
		};
		to.Look();
		SeekBase.QaJournal = (_, _) => true;
		static int At(SeekBase b, uint rec) => b.Number(b.Drives[0], rec);
		int Anew(uint rec) => SeekList.Anew(from, to, At(from, rec));
		SeekPicks picks = new SeekPicks();
		foreach (uint rec in new[] { 30u, Mixed0 + 2, Mixed0 + 8, Mixed0 + 12 })
		{
			picks.Add(At(from, rec));
		}
		picks.To(from, to);
		t.Check("after the names were read again another file under the same number is not the chosen one", to.Path(At(to, Mixed0 + 8)) == "Y:\\Work\\theirs.txt" && Anew(Mixed0 + 8) == -1 && Anew(Mixed0 + 12) == -1 && Anew(Mixed0 + 2) == At(to, Mixed0 + 2) && Anew(30u) == At(to, 30u) && picks.All().SequenceEqual(new[] { At(to, 30u), At(to, Mixed0 + 2) }),
			$"new file {Anew(Mixed0 + 8)}, other folder {Anew(Mixed0 + 12)}, chosen {string.Join(", ", picks.All().Select(to.Path))}");
	}

	private static void Asked(AppsDiagnostics.Test t, string folder, char[] y)
	{
		SeekWindow w = Open(t, folder, "mine", letters: y);
		List<string> did = new List<string>();
		w.QaDo = (what, paths) => did.Add(what + " " + string.Join("|", paths));
		SeekList l = w.QaList;
		string Delete(string name)
		{
			did.Clear();
			Type(t, w, name);
			l.Take(0, false, false);
			w.QaDelete();
			string asked = w.QaCard;
			if (asked.Length > 0)
			{
				w.QaAnswer("Cancel");
			}
			return asked;
		}
		string[] theirs = { "1a2b3c", "font cache", "maker settings" }, asked = theirs.Select(Delete).ToArray();
		t.Check("what Windows' installer, a cache of Windows and ProgramData keep is asked about before it goes", asked.All(a => a.Contains("belongs to Windows or to a program")) && did.Count == 0, string.Join(" / ", asked) + string.Join(", ", did));
		string own = Delete("mine");
		t.Check("a file of one's own goes without a question", own.Length == 0 && did.SequenceEqual(new[] { "recycle Y:\\Work\\mine.txt" }), own + string.Join(", ", did));

		// names that Windows' calls take for another file's
		List<string> wrong = new List<string>();
		foreach ((string look, string name, string why) in new[] { ("album", "Album ", "ends with a space"), ("what?", "what?.txt", "has a ? in it") })
		{
			did.Clear();
			Type(t, w, look == "what?" ? "what" : look);
			int row = w.QaRows().IndexOf("Y:\\Work\\" + name);
			l.Take(row, false, false);
			foreach ((string what, Action act) in new (string, Action)[] { ("delete", () => w.QaDelete()), ("delete for good", () => w.QaDelete(true)), ("open", () => w.QaEnter()), ("show", () => w.QaEnter(show: true)), ("copy", () => w.QaCopy(false)), ("cut", () => w.QaCopy(true)), ("drag", w.QaDrag), ("properties", w.QaProperties), ("menu", () => w.QaMenu()), ("rename", w.QaRename) })
			{
				w.QaSay("-");
				act();
				if (did.Count > 0 || l.Editing || !w.QaCard.Contains(why) || !w.QaCard.Contains("\u201C" + name + "\u201D"))
				{
					wrong.Add(what + " " + name + ": " + string.Join(", ", did) + " " + w.QaCard);
				}
				did.Clear();
				l.EndEdit(false);
			}
			w.QaPress(Key.C, ctrl: true, shift: true);
			if (row < 0 || !did.SequenceEqual(new[] { "path Y:\\Work\\" + name }))
			{
				wrong.Add("the path of " + name + " at " + row + ": " + string.Join(", ", did));
			}
		}
		t.Check("a name that Windows would take for another file's: nothing is done but its path copied, and it is said why", wrong.Count == 0, string.Join("; ", wrong.Take(4)));
		Gone(t, w);
	}

	// The search of the launcher finds the same names: nothing may be opened, run, shown or offered for one that means another file.
	private static void Quick(AppsDiagnostics.Test t)
	{
		(Func<string, FileNames.Found?>? find, Action<string, string> tell) = (QuickSearch.QaFind, FileShell.Tell);
		List<string> said = new List<string>(), wrong = new List<string>();
		FileShell.Tell = (_, text) => said.Add(text);
		QuickSearchWindow w = new QuickSearchWindow { Left = -4000.0, Top = -4000.0, ShowActivated = false, ShowInTaskbar = false };
		try
		{
			w.QaEnter(-4000, -4000, null);
			w.Show();
			foreach ((string name, bool folder, string why) in new[] { ("notes.txt ", false, "ends with a space"), ("Album.", true, "ends with a dot") })
			{
				QuickSearch.QaFind = _ => new FileNames.Found(new List<FileNames.Hit> { new FileNames.Hit("Y:\\Work\\" + name, name, folder, 900) }, 1, 1.0);
				foreach (Key key in new[] { Key.Apps, Key.Enter })
				{
					said.Clear();
					w.QaEnter(-4000, -4000, null);
					w.QaType("zzqx " + name.Trim() + " " + key, folder ? 3 : 2);
					bool there = t.Until(() => w.QaItems.Count > 0 && w.QaItems[0].Path == "Y:\\Work\\" + name);
					t.Rest(30);
					if (there)
					{
						w.QaKey(key);
					}
					if (!there || said.Count != 1 || !said[0].Contains(why) || !said[0].Contains("\u201C" + name + "\u201D"))
					{
						wrong.Add($"{key} on {name}: {there} {string.Join(" / ", said)}");
					}
				}
			}
		}
		finally
		{
			(QuickSearch.QaFind, FileShell.Tell) = (find, tell);
			w.Close();
		}
		t.Check("Quick Search: a name that Windows would take for another file's is not opened and has no menu, and it is said why", wrong.Count == 0, string.Join("; ", wrong));
	}

	private static void Gone(AppsDiagnostics.Test t, SeekWindow w)
	{
		SeekEngine e = w.QaEngine;
		w.Close();
		t.Until(() => e.QaGone);
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Box { public int Left, Top, Right, Bottom; }

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint window, out Box at);

	// The screen of the pointer is made up, far off every real one, and has another scaling than WPF takes there.
	private static void Places(AppsDiagnostics.Test t, string folder, char[] y)
	{
		System.Drawing.Rectangle work = new System.Drawing.Rectangle(-9000, -6000, 1920, 1040);
		double real = MonitorDpi.ScaleFor(work);
		List<string> wrong = new List<string>();
		foreach (double k in new[] { real, real * 1.5 })
		{
			SmallApp.QaScreen = (work, k);
			try
			{
				void Look(string what, System.Windows.Window w, double left, double top)
				{
					GetWindowRect(new System.Windows.Interop.WindowInteropHelper(w).Handle, out Box at);
					if (Math.Abs(at.Left - left * k) > 1.0 || Math.Abs(at.Top - top * k) > 1.0 || at.Right > work.Right || at.Bottom > work.Bottom)
					{
						wrong.Add($"{what} at {k:0.00}: {at.Left}, {at.Top} to {at.Right}, {at.Bottom} instead of {left * k:0}, {top * k:0}");
					}
				}
				SeekWindow w = new SeekWindow("mine", StyleKind.Mac, true, folder, y) { ShowInTaskbar = false };
				w.Present(activate: false);
				Look("a small program", w, work.Left / k + Math.Round((work.Width / k - w.Width) / 2.0), work.Top / k + Math.Round((work.Height / k - w.Height) / 2.0));
				Gone(t, w);
				AskCard card = new AskCard(new AskSign("claude", 18.0), "Press Ctrl+V in the chat", "a few words", 30.0, StyleKind.Mac, true);
				card.Present();
				(double x, double down) = AskCard.Place(work, k, card.Width, card.Height);
				Look("the card", card, x, down);
				card.End();
			}
			finally
			{
				SmallApp.QaScreen = null;
			}
		}
		t.Check("windows open where they were meant to, also where WPF counts with the scaling of another screen", wrong.Count == 0, string.Join("; ", wrong));
	}

	// ----- on real files, three small ones

	private static void Acts(AppsDiagnostics.Test t)
	{
		// several of one name, and what Windows made of them
		Dictionary<string, FileShell.Twins.Mark> disk = new Dictionary<string, FileShell.Twins.Mark>(StringComparer.OrdinalIgnoreCase);
		(Func<string, FileShell.Twins.Mark?> look, Func<string, List<string>> names) = (FileShell.Twins.Look, FileShell.Twins.Names);
		const string A = "Y:\\a\\report.docx", B = "Y:\\b\\report.docx", C = "Y:\\c\\report.docx", C2 = "Y:\\c\\report (2).docx", C3 = "Y:\\c\\report (3).docx";
		static FileShell.Twins.Mark Mark(long size, int s) => new FileShell.Twins.Mark(size, Now.AddSeconds(s));
		string Did(bool move, (string, FileShell.Twins.Mark)[] before, (string, FileShell.Twins.Mark)[] after)
		{
			disk.Clear();
			foreach ((string p, FileShell.Twins.Mark m) in before) disk[p] = m;
			FileShell.Twins? twins = FileShell.Twins.Of(new[] { (A, C), ("Y:\\a\\else.txt", "Y:\\c\\else.txt"), (B, C) });
			disk.Clear();
			foreach ((string p, FileShell.Twins.Mark m) in after) disk[p] = m;
			return twins == null || twins.Has("Y:\\c\\else.txt") || !twins.Has(C) ? "not seen" : string.Join(" ", twins.Did(move).OrderBy(d => d.Item1).Select(d => d.Item1[3] + ">" + Path.GetFileName(d.Item2).Replace("report", "r").Replace(".docx", "").Replace(" ", "")));
		}
		try
		{
			FileShell.Twins.Look = p => disk.TryGetValue(p, out FileShell.Twins.Mark m) ? m : null;
			FileShell.Twins.Names = _ => new[] { C, C2, C3 }.Where(disk.ContainsKey).ToList();
			FileShell.Twins.Mark one = Mark(10, 0), two = Mark(20, 90), third = Mark(10, 400);
			(string What, string Is, string Right)[] all =
			{
				("both kept", Did(true, new[] { (A, one), (B, two) }, new[] { (C, one), (C2, two) }), "a>r b>r(2)"),
				("replaced", Did(true, new[] { (A, one), (B, two) }, new[] { (C, two) }), "b>r"),
				("the second left", Did(true, new[] { (A, one), (B, two) }, new[] { (C, one), (B, two) }), "a>r"),
				("the name was taken before", Did(true, new[] { (A, one), (B, two), (C, third) }, new[] { (C, third), (C2, one), (C3, two) }), "a>r(2) b>r(3)"),
				("the one there before was replaced", Did(true, new[] { (A, one), (B, two), (C, third) }, new[] { (C, two) }), ""),
				("two that are alike, copied", Did(false, new[] { (A, one), (B, one) }, new[] { (A, one), (B, one), (C, one), (C2, one) }), "a>r b>r(2)")
			};
			t.Check("files of one name: each is known by the name it got", all.All(x => x.Is == x.Right) && FileShell.Twins.Of(new[] { (A, C), (B, C2) }) == null, string.Join("; ", all.Where(x => x.Is != x.Right).Select(x => x.What + ": " + x.Is)));
		}
		finally
		{
			(FileShell.Twins.Look, FileShell.Twins.Names) = (look, names);
		}

		// folders of one name: Windows makes one of them
		const string FA = "Y:\\a\\src", FB = "Y:\\b\\src", FC = "Y:\\c\\src";
		(Func<string, bool> isFolder, Func<string, DateTime, bool> touched) = (FileShell.Twins.Folder, FileShell.Twins.Touched);
		try
		{
			string Folders(bool move, bool whole, string[] before, string[] after, params string[] changed)
			{
				(FileShell.Twins.Folder, FileShell.Twins.Touched) = (before.Contains, (p, _) => changed.Contains(p));
				FileShell.Twins? twins = FileShell.Twins.Of(new[] { (FA, FC), (FB, FC) });
				FileShell.Twins.Folder = after.Contains;
				return twins == null ? "not seen" : string.Join(" ", twins.Did(move, whole).Select(d => d.Item1[3] + ">" + d.Item2[3])) + (twins.Joined.Count > 0 ? "joined " + string.Join(",", twins.Joined) : "");
			}
			(string What, string Is, string Right)[] all =
			{
				("moved, both", Folders(true, true, new[] { FA, FB }, new[] { FC }), "joined src"),
				("moved, the second refused", Folders(true, false, new[] { FA, FB }, new[] { FB, FC }), "a>c"),
				("moved, a part of the second", Folders(true, false, new[] { FA, FB }, new[] { FB, FC }, FB), "joined src"),
				("moved into one that was there", Folders(true, false, new[] { FA, FB, FC }, new[] { FB, FC }), "joined src"),
				("moved, none", Folders(true, false, new[] { FA, FB, FC }, new[] { FA, FB, FC }), ""),
				("moved, stopped in the first", Folders(true, false, new[] { FA, FB }, new[] { FA, FB, FC }, FA), ""),
				("copied", Folders(false, true, new[] { FA, FB }, new[] { FA, FB, FC }), "a>c"),
				("copied into one that was there", Folders(false, true, new[] { FA, FB, FC }, new[] { FA, FB, FC }), "joined src"),
				("the same, a part", Folders(false, false, new[] { FA, FB, FC }, new[] { FA, FB, FC }, FC), "joined src"),
				("the same, none", Folders(false, false, new[] { FA, FB, FC }, new[] { FA, FB, FC }), "")
			};
			t.Check("folders of one name: what can go back, and which were put together", all.All(x => x.Is == x.Right), string.Join("; ", all.Where(x => x.Is != x.Right).Select(x => x.What + ": " + x.Is)));
		}
		finally
		{
			(FileShell.Twins.Folder, FileShell.Twins.Touched) = (isFolder, touched);
		}

		string[] odd = { @"C:\Work\Album \a.txt", @"C:\Work\notes.", @"C:\Work\what?.txt", @"C:\Work\a*b\c", "C:\\Work\\a\"b", @"C:\Work\a<b", @"C:\Work\a|b", @"C:\Work\notes.txt:more", @"\\server\share\x \a" };
		string[] plain = { @"C:\Work\a.txt", @"C:\", @"C:\Work\Album\", @"C:\Work\a b.c..d", @"\\server\share\a.txt", "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", @"D:\Έκθεση (2).docx", @"C:\$Recycle.Bin\S-1\$RABC.txt", @"C:\.git" };
		t.Check("which names Windows' calls take for another file's", odd.All(p => FileShell.Odd(new[] { plain[0], p }) != null) && FileShell.Odd(plain) == null, string.Join(", ", odd.Where(p => FileShell.Odd(new[] { p }) == null)) + FileShell.Odd(plain));

		// three small text files: two of one name, and a copy
		string root = Path.Combine(t.Out, "acts"), a = Path.Combine(root, "a"), b = Path.Combine(root, "b"), c = Path.Combine(root, "c");
		string inA = Path.Combine(a, "same.txt"), inB = Path.Combine(b, "same.txt"), inC = Path.Combine(c, "same.txt"), other = Path.Combine(c, "same (2).txt");
		foreach (string d in new[] { a, b, c })
		{
			Directory.CreateDirectory(d);
		}
		File.WriteAllText(inA, "the first");
		File.WriteAllText(inB, "the second one");
		Action<string, string> tell = FileShell.Tell;
		List<string> said = new List<string>();
		FileShell.Tell = (_, text) => said.Add(text);
		bool quiet = FileShell.QaQuiet;
		FileShell.QaQuiet = true;
		FileUndo.QaClear();
		try
		{
			string? no = FileShell.TryRename(Path.Combine(a, "same.txt "), "theirs.txt");
			FileShell.RecycleNow(new[] { Path.Combine(a, "sam?.txt") }, false);
			FileShell.RecycleNow(new[] { Path.Combine(a, "same.txt.") }, false);
			(int rc, _) = FileShell.Bring(new[] { Path.Combine(a, "same.txt ") }, c, move: true);
			t.Check("a path that means another file is not renamed, deleted or moved", no != null && no.Contains("ends with a space") && said.Count == 3 && said[0].Contains("has a ? in it") && said[1].Contains("ends with a dot") && rc != 0 && File.Exists(inA) && !File.Exists(inC) && FileUndo.Next == null, no + " / " + string.Join(" / ", said));

			said.Clear();
			(rc, _) = FileShell.Bring(new[] { inA }, c + " ", move: true);
			FileShell.LinksIn(new[] { inA }, c + " ");
			t.Check("nothing is dropped on a folder whose name means another one", rc != 0 && said.Count == 2 && said.All(s => s.Contains("ends with a space")) && File.Exists(inA) && Directory.GetFileSystemEntries(c).Length == 0 && FileUndo.Next == null, string.Join(" / ", said));

			// (quiet: Windows takes every question for a yes, so the second one takes the place of the first)
			FileShell.Bring(new[] { inA, inB }, c, move: true);
			bool there = File.Exists(inC) && !File.Exists(inA) && !File.Exists(inB) && File.ReadAllText(inC) == "the second one";
			string? trouble = FileUndo.QaBack();
			t.Check("two of one name moved, the second in the place of the first: that one goes back to its own folder", there && trouble == null && File.Exists(inB) && File.ReadAllText(inB) == "the second one" && !File.Exists(inA) && !File.Exists(inC), $"{there} {trouble} a {File.Exists(inA)}, b {File.Exists(inB)}, c {File.Exists(inC)}");

			// a copy, and back
			FileUndo.QaClear();
			FileShell.Bring(new[] { inB }, a, move: false);
			bool copied = File.Exists(inA) && File.Exists(inB) && FileUndo.Next == "copy";
			FileUndo.QaBack();
			string? kept = null;
			t.Until(() => (kept = FileBin.Kept(inA)) != null);   // (another program may be reading the note of the bin at this moment)
			bool first = !File.Exists(inA) && File.Exists(inB);
			t.Check("a copy, taken back: it is in the Recycle Bin and the first one stays", copied && first && kept != null && FileBin.Burn(kept), $"{copied} {first} {kept != null}");

			// one that can not go back
			FileUndo.QaClear();
			FileUndo.Moved(new[] { (inC, inB), (inA, inB) });
			trouble = FileUndo.QaBack();
			t.Check("what did not go back is said", File.Exists(inC) && trouble != null && trouble.StartsWith("1 could not go back", StringComparison.Ordinal), trouble ?? "nothing said");

			// another name, and the same again and back
			FileUndo.QaClear();
			bool named = FileShell.TryRename(inC, "same (2).txt") == null && File.Exists(other) && FileShell.Twins.Names(inC).SequenceEqual(new[] { other });
			bool back = FileUndo.QaBack() == null && File.Exists(inC) && !File.Exists(other);
			t.Check("another name, taken back", named && back, $"{named} {back}");
			FileShell.Bring(new[] { inC }, b, move: true);
			bool gone = File.Exists(inB) && !File.Exists(inC) && FileUndo.Next == "move";
			FileUndo.QaBack();
			bool home = File.Exists(inC) && !File.Exists(inB);
			FileUndo.QaAgain();
			t.Check("one file moved, taken back and done again", gone && home && File.Exists(inB) && !File.Exists(inC), $"{gone} {home}");

			// two folders of one name, with nothing but a folder in each
			string srcA = Path.Combine(a, "src"), srcB = Path.Combine(b, "src"), srcC = Path.Combine(c, "src");
			Directory.CreateDirectory(Path.Combine(srcA, "one"));
			Directory.CreateDirectory(Path.Combine(srcB, "two"));
			bool One(string p) => Directory.Exists(Path.Combine(p, "one"));
			bool Two(string p) => Directory.Exists(Path.Combine(p, "two"));
			FileUndo.QaClear();
			FileUndo.Made(Path.Combine(root, "not there.txt"), false);   // (the step before: it must not be taken in the place of these)
			FileShell.Bring(new[] { srcA, srcB }, c, move: false);
			bool one = One(srcC) && Two(srcC) && One(srcA) && Two(srcB) && FileUndo.Next == "copy";
			trouble = FileUndo.QaBack();
			kept = null;
			t.Until(() => (kept = FileBin.Kept(srcC)) != null);
			t.Check("two folders of one name copied: what was made of them goes as one, and the step before stays", one && trouble == null && !Directory.Exists(srcC) && One(srcA) && Two(srcB) && FileUndo.Next == "new file" && kept != null && FileBin.Burn(kept), $"{one} {trouble} {kept != null} {FileUndo.Next}");

			FileShell.Bring(new[] { srcA, srcB, inB }, c, move: true);
			one = One(srcC) && Two(srcC) && !Directory.Exists(srcA) && !Directory.Exists(srcB) && File.Exists(inC) && FileUndo.Next == "move of 2 items";
			trouble = FileUndo.QaBack();
			t.Check("two folders of one name moved, and a file: the file goes back, the folders stay, and that is said", one && File.Exists(inB) && !File.Exists(inC) && One(srcC) && Two(srcC) && trouble != null && trouble.StartsWith("The folders called \u201Csrc\u201D were put together", StringComparison.Ordinal) && FileUndo.Next == "new file", $"{one} {trouble} {FileUndo.Next}");

			// the second one is refused: something in it is in use
			Directory.Move(srcC, srcA);
			Directory.CreateDirectory(srcB);
			string held = Path.Combine(srcB, "held.txt");
			using (FileStream use = new FileStream(held, FileMode.CreateNew, FileAccess.Write, FileShare.None))
			{
				Directory.SetLastWriteTimeUtc(srcB, DateTime.UtcNow.AddHours(-1.0));
				(rc, _) = FileShell.Bring(new[] { srcA, srcB }, c, move: true);
				one = One(srcC) && !Directory.Exists(srcA) && File.Exists(held) && !File.Exists(Path.Combine(srcC, "held.txt"));
				trouble = FileUndo.QaBack();
				t.Check("the second of them refused: the first one goes back to its place", rc != 0 && one && trouble == null && One(srcA) && Two(srcA) && !Directory.Exists(srcC) && File.Exists(held) && FileUndo.Next == "new file", $"rc {rc} {one} {trouble} {FileUndo.Next}");
			}
		}
		finally
		{
			(FileShell.Tell, FileShell.QaQuiet) = (tell, quiet);
			FileUndo.QaClear();
			Directory.Delete(root, recursive: true);
		}
	}
}
