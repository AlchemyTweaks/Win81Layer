#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Win81Layer;

// One check for each fault a review has found. Disks, journals and rights are made up in memory; of files only one small list and a
// cut copy of it are written into the folder of the test.
internal static partial class SeekDiagnostics
{
	// ----- without a window

	private static unsafe void Parts(AppsDiagnostics.Test t)
	{
		// a record of 4096 bytes has nine marks, one for each 512
		static bool Mended(int length, bool torn)
		{
			byte[] record = new byte[length];
			fixed (byte* r = record)
			{
				int marks = length / 512;
				(*(uint*)r, *(ushort*)(r + 4), *(ushort*)(r + 6)) = (0x454C4946u, 0x30, (ushort)(marks + 1));
				ushort* kept = (ushort*)(r + 0x30);
				kept[0] = 0x1234;
				for (int i = 1; i <= marks; i++)
				{
					(kept[i], *(ushort*)(r + i * 512 - 2)) = ((ushort)(i * 7), (ushort)(torn && i == marks ? 0x1233 : 0x1234));
				}
				return SeekVolume.Mend(r, length) && Enumerable.Range(1, marks).All(i => record[i * 512 - 2] == i * 7);
			}
		}
		t.Check("a record of the file table is put right, on disks with sectors of 512 and of 4096 bytes", Mended(1024, false) && Mended(4096, false) && !Mended(1024, true) && !Mended(4096, true));
		t.Check("how much of the table is read next is never nothing", SeekVolume.Next(2L << 20) == 1 << 20 && SeekVolume.Next(64L << 20) == 1 << 20 && SeekVolume.Next(4096L) == 4096 && SeekVolume.Next(long.MaxValue) == 1 << 20);

		Cut(t);
		Reading(t);
		Links(t);

		string[] some = { @"C:\Work\old", @"C:\Work\old\a.txt", @"C:\work\OLD\b\c.txt", @"C:\Work\older.txt", @"D:\Work\old\a.txt", @"C:\Work\older\x.txt" };
		t.Check("what lies in a folder that is deleted or moved goes with it", FileShell.Topmost(some).SequenceEqual(new[] { some[0], some[3], some[4], some[5] }) && FileShell.Topmost(new[] { @"D:\", @"D:\a.txt" }).SequenceEqual(new[] { @"D:\" }) && FileShell.Topmost(new[] { @"C:\a.txt" }).Length == 1, string.Join(", ", FileShell.Topmost(some)));
		string far = @"C:\Work\" + new string('x', 200) + "\\" + new string('y', 60) + ".txt", near = (@"C:\Work\" + new string('z', 300)).Substring(0, 259);
		(string[] few, string[] much) = FileShell.ByLength(new[] { @"C:\Work\a.txt", far, near });
		t.Check("one path that is too long does not stop the others", few.SequenceEqual(new[] { @"C:\Work\a.txt", near }) && much.SequenceEqual(new[] { far }), few.Length + " to the Recycle Bin, " + much.Length + " asked about");
		AppSettings on = new AppSettings { OwnSeek = true };
		OwnApps.App app = OwnApps.All.First(a => a.Id == "seek");
		try
		{
			SeekEngine.QaReady = false;
			OwnUse without = app.Use(on);
			SeekEngine.QaReady = true;
			t.Check("it takes the place of Everything only where it can find something", without == OwnUse.Off && app.Use(on) == OwnUse.Instead && app.Use(new AppSettings()) == OwnUse.Off, without + ", " + app.Use(on));
		}
		finally
		{
			SeekEngine.QaReady = null;
		}
	}

	// A list whose end a power failure has turned into zeros.
	private static unsafe void Cut(AppsDiagnostics.Test t)
	{
		string folder = Path.Combine(t.Out, "cut");
		NamesFile.Maker m = new NamesFile.Maker();
		for (uint i = 0; i < 300; i++)
		{
			m.Add(30 + i * 3, Volume.Root, ("file " + i + (i % 9 == 0 ? " Έκθεση" : "") + ".txt").AsSpan(), default(NamesFile.Trait));
		}
		Mixed(m);
		m.Place();
		m.Write(folder, 'Y', 1, 0, Disk);
		string path = NamesFile.Latest(folder, 'Y')!;
		bool opens;
		using (NamesFile? f = NamesFile.Open(path))
		{
			opens = f?.Count == m.Count;
		}
		byte[] all = File.ReadAllBytes(path);
		bool Whole(byte[] b)
		{
			fixed (byte* p = b)
			{
				return NamesFile.Whole(p);
			}
		}
		List<int> missed = new List<int>();
		byte[]? cut = null;
		foreach (int from in new[] { all.Length - 4, all.Length - 64, all.Length / 2, all.Length / 4, 200 })
		{
			byte[] c = (byte[])all.Clone();
			Array.Clear(c, from, c.Length - from);
			cut ??= c;
			if (Whole(c))
			{
				missed.Add(from);
			}
		}
		string bad = path.Replace("Y-", "Z-");
		File.WriteAllBytes(bad, cut!);
		using (NamesFile? f = NamesFile.Open(bad))
		{
			t.Check("a list that was cut short is not opened", opens && Whole(all) && missed.Count == 0 && f == null && bad != path, string.Join(", ", missed));
		}
		SeekFacts.Fact[] facts = Enumerable.Range(0, 50).Select(i => SeekFacts.Fact.Of(new SeekVolume.Seen { Size = i, When = 5u }, (uint)(49 - i))).ToArray();
		SeekFacts.Header head = new SeekFacts.Header { Count = 50, Ranked = 1 };
		fixed (SeekFacts.Fact* p = facts)
		{
			bool good = SeekFacts.Whole(head, p);
			Array.Clear(facts, 30, 20);
			t.Check("nor are sizes that were cut short", good && !SeekFacts.Whole(head, p));
		}
		File.Delete(bad);
		Chosen(t, folder);
		File.Delete(path);
		Directory.Delete(folder);
	}

	// The table of a drive that answers with mistakes.
	private static unsafe void Reading(AppsDiagnostics.Test t)
	{
		// (each answer: names from a number on, or an error)
		(bool Whole, int Names, int Unread, int Asked) Read(Func<int, long, (uint From, int Count, int Error)> answers)
		{
			NamesFile.Maker into = new NamesFile.Maker();
			int asked = 0;
			bool whole = Volume.ReadAll((long* ask, byte* b, uint room, out int error) =>
			{
				(uint from, int count, error) = answers(asked++, ask[0]);
				if (error != 0)
				{
					return 0u;
				}
				uint at = 8;
				for (int i = 0; i < count; i++)
				{
					string name = "name " + (from + i);
					uint length = (uint)((60 + name.Length * 2 + 7) & ~7);
					new Span<byte>(b + at, (int)length).Clear();
					(*(uint*)(b + at), *(ushort*)(b + at + 4), *(ulong*)(b + at + 8), *(ulong*)(b + at + 16)) = (length, 2, from + (ulong)i, 5uL);
					(*(ushort*)(b + at + 56), *(ushort*)(b + at + 58)) = ((ushort)(name.Length * 2), 60);
					name.AsSpan().CopyTo(new Span<char>(b + at + 60, name.Length));
					at += length;
				}
				*(long*)b = from + count;
				return at;
			}, 0L, into);
			return (whole, into.Count, into.Unread, asked);
		}
		var good = Read((n, _) => n < 3 ? (100u + (uint)n * 50u, 50, 0) : (0u, 0, 38));
		var broken = Read((n, _) => n < 2 ? (100u + (uint)n * 50u, 50, 0) : (0u, 0, 5));
		var spot = Read((n, from) => n == 0 ? (100u, 50, 0) : from < 400 ? (0u, 0, 23) : from < 2000 ? (2000u, 50, 0) : (0u, 0, 38));
		var dead = Read((n, _) => n == 0 ? (100u, 50, 0) : (0u, 0, 1117));
		t.Check("a table that could not be read to its end is no list", good is (true, 150, 0, 4) && !broken.Whole && !dead.Whole && dead.Asked < 80, $"{good}, {broken}, {dead}");
		t.Check("one bad spot is stepped over", spot.Whole && spot.Names == 100 && spot.Unread is > 0 and < 10, spot.ToString());
	}

	private static unsafe void Links(AppsDiagnostics.Test t)
	{
		byte[] record = new byte[1024];
		List<(uint, string)> names = new List<(uint, string)>();
		fixed (byte* start = record)
		{
			byte* r = start;
			int at = 56;
			void Attribute(uint kind, int value, Action<IntPtr>? fill)
			{
				int size = (24 + value + 7) & ~7;
				(*(uint*)(r + at), *(int*)(r + at + 4), *(int*)(r + at + 16), *(ushort*)(r + at + 20)) = (kind, size, value, 24);
				fill?.Invoke((IntPtr)(r + at + 24));
				at += size;
			}
			void Name(uint parent, string name, byte kind) => Attribute(0x30, 66 + name.Length * 2, p =>
			{
				byte* v = (byte*)p;
				(*(ulong*)v, v[64], v[65]) = (parent | 3uL << 48, (byte)name.Length, kind);
				name.AsSpan().CopyTo(new Span<char>(v + 66, name.Length));
			});
			*(ushort*)(r + 20) = 56;
			Attribute(0x10, 72, null);
			Name(40, "LONGNA~1.TXT", 2);
			Name(40, "long name.txt", 1);
			Name(77, "other name.txt", 0);
			*(uint*)(r + at) = uint.MaxValue;
			*(int*)(r + 24) = at + 8;
			SeekVolume.NamesIn(r, 1024, names, null);
		}
		t.Check("all names of a file are read, without the short ones", names.SequenceEqual(new[] { (40u, "long name.txt"), (77u, "other name.txt") }), string.Join(", ", names));
		t.Check("the name it is listed by stays while it has it", SeekVolume.Listed(names, (77u, "other name.txt")) == (77u, "other name.txt") && SeekVolume.Listed(names, (12u, "gone.txt")) == (40u, "long name.txt") && SeekVolume.Listed(names, null) == (40u, "long name.txt") && SeekVolume.Listed(null, (12u, "gone.txt")) == null);
	}

	// Files that came while it was open, over the made-up lists.
	private static void Fresh(AppsDiagnostics.Test t, Made made)
	{
		SeekBase b = SeekBase.Open(made.Folder, new[] { 'C', 'D' });
		One work = made.All.First(o => o.Path == "C:\\Work");
		uint n = made.All.Max(o => o.Rec) + 40000u;
		List<(uint Rec, string Name, uint Reason)> told = new List<(uint, string, uint)>();
		SeekBase.QaJournal = (letter, take) =>
		{
			foreach ((uint rec, string name, uint reason) in letter == 'C' ? told : new List<(uint, string, uint)>())
			{
				take(rec, work.Rec, name, reason, 0x20u);
			}
			told.Clear();
			return true;
		};
		SeekBase.QaSeen = (_, _) => default;
		List<(uint, string)>? has = null;
		SeekBase.QaNames = (_, _) => has;
		List<string> Names(string text)
		{
			using SeekFound f = Find(b, text);
			return Paths(b, f).Select(p => Path.GetFileName(p)).ToList();
		}
		try
		{
			told.Add((n, "ghost.txt", 0x100u));
			b.Look();
			t.Check("a file whose size could not be read is not said to be empty", Names("ghost").Count == 1 && Names("empty: ghost").Count == 0 && Names("size:0 ghost").Count == 0);

			// another name beside it, then the first one is taken away, then the last one
			told.Add((n + 1, "first.lnkd", 0x100u));
			b.Look();
			has = new List<(uint, string)> { (work.Rec, "first.lnkd"), (work.Rec, "second.lnkd") };
			told.Add((n + 1, "second.lnkd", SeekVolume.Linked));
			b.Look();
			string both = string.Join(",", Names(".lnkd"));
			has = new List<(uint, string)> { (work.Rec, "second.lnkd") };
			told.Add((n + 1, "first.lnkd", SeekVolume.Linked));
			b.Look();
			string one = string.Join(",", Names(".lnkd"));
			told.Add((n + 1, "second.lnkd", SeekVolume.Linked | SeekVolume.Deleted));
			b.Look();
			t.Check("a file with two names is followed when it loses one", both == "first.lnkd" && one == "second.lnkd" && Names(".lnkd").Count == 0, both + "; " + one);

			// a pattern that takes longer than the world has existed, on thirty names
			for (uint i = 0; i < 30; i++)
			{
				told.Add((n + 100 + i, "zq" + new string((char)('a' + i % 20), 45) + i, 0x100u));
			}
			b.Look();
			foreach ((string pattern, bool slow) in new[] { ("regex:^zq(?=(\\w+)+!)", true), ("regex:^zq(\\w+)+!", false), ("regex:^zq(\\w+)+[0-9]$", false) })
			{
				Stopwatch w = Stopwatch.StartNew();
				using SeekQuery q = SeekQuery.Of(pattern);
				using SeekFound f = SeekSearch.Find(b, q, CancellationToken.None)!;
				double ms = w.Elapsed.TotalMilliseconds;
				t.Check("a pattern without end comes to an end: " + pattern, ms < 3000.0 && q.Trouble.Contains(SeekQuery.TooLong) == slow && (!pattern.EndsWith('$') || f.Count == 30), $"{ms:0} ms, {f.Count} found, {q.Trouble.FirstOrDefault()}");
			}
			using CancellationTokenSource off = new CancellationTokenSource(150);
			Stopwatch c = Stopwatch.StartNew();
			using SeekQuery slowly = SeekQuery.Of("regex:^zq(?=(\\w+)+!)");
			using SeekFound? none = SeekSearch.Find(b, slowly, off.Token);
			t.Check("and can be given up at once", none == null && c.ElapsedMilliseconds < 500, c.ElapsedMilliseconds + " ms");
		}
		finally
		{
			(SeekBase.QaJournal, SeekBase.QaSeen, SeekBase.QaNames) = (null, null, null);
			b.Dispose();
		}
	}

	// A search that is given up after its first rows, for the one before it.
	private static void Back(AppsDiagnostics.Test t, Made large)
	{
		SeekEngine.View? last = null;
		List<string> came = new List<string>();
		SeekEngine e = new SeekEngine(Dispatcher.CurrentDispatcher, large.Folder, new[] { 'C', 'D' });
		e.Shown = v =>
		{
			last?.Dispose();
			last = v;
			came.Add(v.For.Text + (v.First != null ? " first" : ""));
		};
		SeekEngine.Wish old = new SeekEngine.Wish("report", 0, '\0', SeekSort.Name, false), other = old with { Text = "e" };
		try
		{
			e.Find(old);
			e.Begin();
			t.Until(() => last is { First: null }, 8000);
			int rows = last?.Count ?? 0;
			bool turned = false;
			SeekEngine.QaTook = s =>
			{
				if (!turned && s.StartsWith("first rows", StringComparison.Ordinal))
				{
					turned = true;
					e.Find(old);
				}
			};
			e.Find(other);
			bool back = t.Until(() => turned && last is { First: null } && last.For.Equals(old), 4000);
			t.Check("back to the search before, half way through another: it is there again, whole", back && last!.Count == rows && came.Contains("e first"), string.Join(", ", came));

			// numbers of other lists
			using SeekBase none = SeekBase.Open(large.Folder, Array.Empty<char>());
			e.Ask(none, new List<int> { 2000000000, -7 });
			t.Rest(100);
			e.Find(other);
			t.Check("numbers of lists that are gone do no harm", t.Until(() => last is { First: null } && last.For.Equals(other), 8000) && !e.QaGone);

			// (a fault nobody has thought of yet)
			string said = "";
			e.Said = (word, _) => said = word;
			SeekEngine.QaTook = _ => throw new InvalidOperationException("made by the test");
			e.Find(old);
			bool ended = t.Until(() => e.QaGone && said.Length > 0);
			SeekEngine.QaTook = null;
			string wrong = "";
			try
			{
				e.Find(other);
				e.Soon();
				e.Close();
			}
			catch (Exception ex)
			{
				wrong = ex.GetType().Name;
			}
			t.Check("a fault in the engine is said, and the window can still be typed in and closed", ended && wrong.Length == 0, said + " " + wrong);
		}
		finally
		{
			SeekEngine.QaTook = null;
			e.Close();
			t.Until(() => e.QaGone);
			last?.Dispose();
			GC.Collect();   // (the hits of the search the made-up fault has cut off: nobody else lets go of them)
			GC.WaitForPendingFinalizers();
		}
	}

	// ----- in the window

	private static void Faults(AppsDiagnostics.Test t, Made made, List<(char, uint Rec, uint Parent, string Name, uint Reason, uint Attributes)> told)
	{
		One work = made.All.First(o => o.Path == "C:\\Work");
		uint n = made.All.Max(o => o.Rec) + 70000u;
		void Tell(params (char, uint, uint, string, uint, uint)[] says)
		{
			lock (told)
			{
				told.AddRange(says);
			}
		}
		FileShell.QaQuiet = true;
		SeekWindow w = Open(t, made.Folder, "report");
		SeekList l = w.QaList;
		List<(string What, List<string> Paths)> did = new List<(string, List<string>)>();
		w.QaDo = (what, paths) => did.Add((what, paths.ToList()));
		string Did() => string.Join(", ", did.Select(d => d.What + " " + d.Paths.Count));

		// Enter before the answer
		w.QaText = "invoice";
		w.QaEnter(show: true);
		t.Until(() => w.QaSettled && did.Count > 0);
		t.Rest(60);
		t.Check("Ctrl+Enter before the answer shows, and opens nothing", did.Count == 1 && did[0].What == "show" && did[0].Paths.SequenceEqual(w.QaRows(1)), Did());
		did.Clear();
		w.QaText = "zzqqzz";
		w.QaEnter();
		t.Until(() => w.QaSettled);
		w.QaText = "zzqqzzz";
		w.QaEnter();
		w.QaText = "";
		t.Until(() => w.QaSettled);
		t.Rest(150);
		t.Check("Enter belongs to the words it was pressed with", did.Count == 0, Did());

		// a place to search in
		Type(t, w, "in:C:\\Work zebra");
		Tell(('C', n, work.Rec, "zebra here.txt", 0x102u, 0x20u));
		bool seen = t.Until(() => w.QaCount == 1);
		t.Until(() => w.QaSide.QaCounts["Everything"] == 1);
		Type(t, w, "report");
		t.Check("a new file while one looks in a folder", seen && !w.QaEngine.QaGone && w.QaCount > 0, w.QaFoot);

		// what is chosen gets a name that is not looked for
		Type(t, w, "zebra");
		l.Take(0, false, false);
		bool had = w.QaPicked.Count == 1;
		Tell(('C', n, work.Rec, "lion.txt", 0x2000u, 0x20u));
		t.Until(() => w.QaCount == 0);
		t.Rest(60);
		w.QaDelete();
		w.QaPress(Key.F2);
		t.Check("what is not in the list any more is not chosen", had && l.Picks.Count == 0 && l.Focus_ < 0 && w.QaPicked.Count == 0 && did.Count == 0 && !l.Editing && w.QaCard.Length == 0, w.QaFoot + Did());

		// the menu
		Type(t, w, "report file:");
		l.Take(0, false, false);
		l.Take(2, true, false);
		MenuItem Delete()
		{
			return w.QaMenu()!.Items.OfType<MenuItem>().First(m => m.Header is string s && s.StartsWith("Delete", StringComparison.Ordinal));
		}
		Delete().RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));
		bool several = t.Until(() => w.QaCard.Length > 0);
		string asked = w.QaCard;
		int before = did.Count;
		w.QaAnswer("Cancel");
		Type(t, w, "in:C:\\Windows report file:");
		l.Take(0, false, false);
		string windows = w.QaPicked[0];
		Delete().RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));
		bool strange = t.Until(() => w.QaCard.Length > 0);
		t.Check("Delete in the menu asks like the key does", several && strange && before == 0 && did.Count == 0 && asked.Contains("3 files") && w.QaCard.Contains("Windows"), asked + " / " + w.QaCard + Did());

		// a question goes with what it asked about
		w.QaText = "invoice";
		string left = w.QaCard;
		t.Until(() => w.QaSettled);
		l.Take(0, false, false);
		l.Take(2, true, false);
		w.QaDelete();
		bool again = w.QaCard.Length > 0;
		l.Take(5, false, false);
		string then = w.QaCard;
		w.QaSay("a word");
		l.Take(6, false, false);
		t.Check("a question goes with what it asked about, a word stays", left.Length == 0 && again && then.Length == 0 && w.QaCard == "a word" && did.Count == 0, left + "/" + then + "/" + w.QaCard + Did());

		// two presses, and a new file between them
		Type(t, w, "report");
		while (l.Sort != SeekSort.Name || l.Down)   // (the window before this one may have left it so)
		{
			l.SortBy(SeekSort.Name);
		}
		t.Until(() => w.QaSettled);
		int second = l.V!.At(2), count = w.QaCount;
		string meant = w.QaRows(3)[2];
		Tell(('C', n + 1, work.Rec, "_ report.txt", 0x102u, 0x20u));
		t.Until(() => w.QaCount == count + 1);
		bool moved = w.QaRows(3)[2] != meant;
		l.QaTwice(second);
		string opened = Did();
		bool right = did.Count == 1 && did[0].What == "open" && did[0].Paths.SequenceEqual(new[] { meant });
		l.QaTwice(-1);
		t.Check("the second press opens what the first one was on", moved && right && did.Count == 1, opened);
		did.Clear();

		// F2 behind the help
		w.QaHelp();
		w.QaPress(Key.F2);
		bool edits = l.Editing;
		w.QaHelp();
		t.Check("F2 does nothing while the help is open", !edits && !l.Editing);

		// a drive that cannot be read
		w.QaEngine.Failed('E', "no journal");
		bool said = t.Until(() => w.QaRight.Contains("E: keeps no journal"));
		Type(t, w, "zzqqy");
		t.Check("a drive that could not be read is said, with the reason", said && l.Nothing.Contains("E: keeps no journal"), w.QaRight + " / " + l.Nothing.Replace('\n', ' '));
		SeekEngine e = w.QaEngine;
		w.Close();
		t.Until(() => e.QaGone);
		FileShell.QaQuiet = false;
	}

	// A journal that is lost a second time, and a drive that could be read after all.
	private static void Lost(AppsDiagnostics.Test t, Made made)
	{
		Func<char, SeekVolume.Take, bool>? journal = SeekBase.QaJournal;
		bool lost = true;
		List<string> asked = new List<string>();
		Action<char, long> each = null!;
		SeekBase.QaJournal = (c, _) => c != 'C' || !lost;
		SeekEngine.QaAsk = (letters, done) =>
		{
			lock (asked)
			{
				asked.Add(new string(letters));
			}
			each = done;
			return System.Threading.Tasks.Task.CompletedTask;
		};
		SeekWindow? w = null;
		try
		{
			w = Open(t, made.Folder, "report");
			t.Until(() => asked.Count == 1);
			w.QaEngine.Failed('C', "not readable");
			bool said = t.Until(() => w.QaList.Nothing.Contains("C: could not be read"));
			t.Rest(150);
			int once = asked.Count;
			each('c', 1);
			bool twice = t.Until(() => asked.Count == 2);
			lost = false;
			each('c', 1);
			t.Check("a journal that is lost a second time is caught up with a second time", once == 1 && twice && asked.All(a => a == "c"), string.Join(",", asked));
			t.Check("a drive that could be read after all is not said to be missing", said && t.Until(() => w.QaRight.Length == 0), w.QaRight);
		}
		finally
		{
			(SeekBase.QaJournal, SeekEngine.QaAsk) = (journal, null);
			if (w != null)
			{
				SeekEngine e = w.QaEngine;
				w.Close();
				t.Until(() => e.QaGone);
			}
		}
	}

	// Without administrator rights: the helper alone gets them, on a click. Nothing is started here.
	private static void Rights(AppsDiagnostics.Test t, Made made)
	{
		(SeekBase.QaAway, SeekBase.QaShut, ToolRun.QaCanRise) = (new HashSet<char> { 'C', 'D' }, true, false);
		List<string> risen = new List<string>();
		bool? answer = null;
		FileNamesHelper.QaRise = (_, letters) =>
		{
			risen.Add(new string(letters));
			SeekBase.QaAway = answer == true ? null : SeekBase.QaAway;
			return answer;
		};
		SeekWindow? w = null;
		try
		{
			w = t.Show(new SeekWindow("report", StyleKind.Mac, true, made.Folder, new[] { 'C', 'D' }), 900.0, 560.0);
			bool said = t.Until(() => w.QaList.Nothing == SeekEngine.NoRights);
			t.Rest(60);
			bool none = !w.QaOffers.InList;
			w.QaPress(Key.R, ctrl: true);
			t.Rest(60);
			bool quiet = risen.Count == 0;
			w.Close();
			ToolRun.QaCanRise = true;
			w = t.Show(new SeekWindow("report", StyleKind.Mac, true, made.Folder, new[] { 'C', 'D' }), 900.0, 560.0);
			bool offered = t.Until(() => w.QaOffers.InList);
			w.QaPress(Key.R, ctrl: true);
			bool no = t.Until(() => risen.Count == 1 && w.QaOffers.InList && w.QaList.Nothing == SeekEngine.NoRights) && w.QaCount == 0;
			answer = true;
			t.Rest(60);
			w.QaPress(Key.R, ctrl: true);
			bool there = t.Until(() => w.QaCount > 0);
			bool aged = t.Until(() => w.QaOffers.AtFoot && w.QaRight.StartsWith("Names as of", StringComparison.Ordinal));
			t.Check("without the rights: it is said, and the helper alone is offered them", said && none && quiet && offered && no && there && risen.All(r => r == "cd") && risen.Count == 2 && !w.QaOffers.InList, $"{said} {none} {quiet} {offered} {no} {there} {string.Join(",", risen)}");
			t.Check("lists that cannot be kept up to date say from when they are", aged, w.QaRight);

			// one drive has a list, the other one none: both is said, and after the helper was there it has been read or it cannot be
			SeekEngine before = w.QaEngine;
			w.Close();
			t.Until(() => before.QaGone);
			SeekBase.QaAway = new HashSet<char> { 'D' };
			bool comes = false;
			FileNamesHelper.QaRise = (_, _) =>
			{
				SeekBase.QaAway = comes ? null : SeekBase.QaAway;
				return true;
			};
			w = t.Show(new SeekWindow("report", StyleKind.Mac, true, made.Folder, new[] { 'C', 'D' }), 640.0, 420.0);
			bool Foot(string end) => t.Until(() => w.QaOffers.AtFoot && w.QaRight.StartsWith("Names as of", StringComparison.Ordinal) && (end.Length == 0 ? !w.QaRight.Contains("D:") : w.QaRight.EndsWith(". D: " + end, StringComparison.Ordinal)));
			bool first = Foot("was not read yet");
			string said1 = w.QaRight;
			w.QaPress(Key.R, ctrl: true);
			bool tried = Foot("could not be read");
			string said2 = w.QaRight;
			w.QaPress(Key.R, ctrl: true);
			t.Rest(200);
			bool stays = Foot("could not be read");
			comes = true;
			w.QaPress(Key.R, ctrl: true);
			bool whole = Foot("");
			t.Check("one drive without a list: from when the others are is still said, and what the helper could not read is not called unread", first && tried && stays && whole, $"{said1} / {said2} / {stays} / {w.QaRight}");
		}
		finally
		{
			(SeekBase.QaAway, SeekBase.QaShut, ToolRun.QaCanRise, FileNamesHelper.QaRise) = (null, null, null, null);
			if (w != null)
			{
				SeekEngine e = w.QaEngine;
				w.Close();
				t.Until(() => e.QaGone);
			}
		}
	}
}
