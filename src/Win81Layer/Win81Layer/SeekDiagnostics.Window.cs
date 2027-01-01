#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Windows;
using System.Windows.Input;

namespace Win81Layer;

// The window of Find files over the made-up lists: what it shows, what it does, what it costs, and how it looks.
internal static partial class SeekDiagnostics
{
	private static SeekWindow Open(AppsDiagnostics.Test t, string folder, string text, StyleKind kind = StyleKind.Mac, double width = 1120.0, double height = 720.0, char[]? letters = null)
	{
		SeekWindow w = t.Show(new SeekWindow(text, kind, kind == StyleKind.Mac, folder, letters ?? new[] { 'C', 'D' }), width, height);
		t.Until(() => w.QaSettled, 8000);
		return w;
	}

	private static void Type(AppsDiagnostics.Test t, SeekWindow w, string text)
	{
		w.QaText = text;
		t.Until(() => w.QaSettled, 8000);
	}

	private static void Window(AppsDiagnostics.Test t, Made made, Made large)
	{
		AppsKept.Qa = true;
		List<(char, uint Rec, uint Parent, string Name, uint Reason, uint Attributes)> told = new List<(char, uint, uint, string, uint, uint)>();
		SeekBase.QaJournal = (letter, take) =>
		{
			lock (told)
			{
				foreach (var x in told.Where(x => x.Item1 == letter).ToList())
				{
					take(x.Rec, x.Parent, x.Name, x.Reason, x.Attributes);
					told.Remove(x);
				}
			}
			return true;
		};
		SeekBase.QaSeen = (_, _) => new SeekVolume.Seen { Size = 5000, When = SeekVolume.Seconds(Now) };
		SeekEngine.QaPause = 40;
		SeekQuery.QaNow = Now;
		long held = SeekRoom.Held;
		try
		{
			Use(t, made, told);
			t.Check("closed: nothing of the lists is held", t.Until(() => SeekRoom.Held == held), (SeekRoom.Held - held) + " bytes");
			Missing(t, made);
			Faults(t, made, told);
			Lost(t, made);
			Rights(t, made);
			Opening(t, large);
			Weight(t, large.Folder, new[] { 'C', 'D' }, "a million made-up names");
		}
		finally
		{
			(SeekBase.QaJournal, SeekBase.QaSeen, SeekEngine.QaPause, SeekQuery.QaNow) = (null, null, 0, null);
		}
	}

	private static void Use(AppsDiagnostics.Test t, Made made, List<(char, uint Rec, uint Parent, string Name, uint Reason, uint Attributes)> told)
	{
		int Count(Func<One, bool> f) => made.All.Count(f);
		Stopwatch cold = Stopwatch.StartNew();
		SeekWindow w = new SeekWindow("", StyleKind.Mac, true, made.Folder, new[] { 'C', 'D' });
		double first = 0.0;
		w.ContentRendered += delegate { first = cold.Elapsed.TotalMilliseconds; };
		t.Show(w, 1120.0, 720.0);
		t.Until(() => w.QaSettled && first > 0.0);
		t.Note($"the very first window of a program that has shown none yet: {first:0} ms");
		t.Check("without words everything is there", w.QaCount == made.All.Count, w.QaFoot);
		Type(t, w, "report");
		int reports = Count(o => NameQuery.Fold(o.Name).Contains("report"));
		t.Check("one word", w.QaCount == reports && w.QaRows().All(p => NameQuery.Fold(Path.GetFileName(p)).Contains("report")), w.QaFoot);
		List<string> came = new List<string>();
		w.QaCame = v => came.Add(v.For.Text);
		string[] typed = { "i", "in", "inv", "invo", "invoi", "invoic", "invoice" };
		foreach (string s in typed)
		{
			w.QaText = s;
		}
		t.Until(() => w.QaSettled);
		// (how many of them are answered depends on who is faster; that none comes late does not)
		t.Check("typed fast: the last one stands, none comes late", w.QaCount == Count(o => NameQuery.Fold(o.Name).Contains("invoice")) && came[^1] == "invoice" && came.Distinct().Select(c => Array.IndexOf(typed, c)).SequenceEqual(came.Distinct().Select(c => Array.IndexOf(typed, c)).Order()), came.Count + " answers, " + w.QaCount + " files");
		using (System.Threading.CancellationTokenSource off = new System.Threading.CancellationTokenSource())
		{
			off.Cancel();
			using SeekBase b = SeekBase.Open(made.Folder, new[] { 'C', 'D' });
			using SeekQuery q = SeekQuery.Of("e");
			t.Check("a search that is of no use any more stops", SeekSearch.Find(b, q, off.Token, true) == null);
		}
		w.QaCame = null;

		// groups and drives
		Type(t, w, "report");
		t.Until(() => w.QaSide.QaCounts["Everything"] == reports);   // (until they are there, those of the search before stand at the side)
		Dictionary<string, long> counts = w.QaSide.QaCounts;
		int pictures = made.All.Count(o => !o.Folder && NameQuery.Fold(o.Name).Contains("report") && Path.GetExtension(o.Name) is ".jpg" or ".png" && NameQuery.Fold(o.Name).Contains("report"));
		t.Check("the counts at the side", counts["Everything"] == reports && counts["Pictures"] == pictures && counts["All drives"] == reports && counts["C:"] + counts["D:"] == reports, string.Join(", ", counts.Select(c => c.Key + " " + c.Value)));
		w.QaSide.Pick(SeekGroups.Pictures, 'D');
		t.Until(() => w.QaSettled);
		int there = made.All.Count(o => o.Drive == 'D' && !o.Folder && NameQuery.Fold(o.Name).Contains("report") && Path.GetExtension(o.Name) is ".jpg" or ".png" && o.Drive == 'D' && NameQuery.Fold(o.Name).Contains("report"));
		t.Check("a group on one drive", w.QaCount == there && w.QaRows().All(p => p[0] == 'D'), w.QaFoot);
		w.QaPress(Key.D0, ctrl: true);
		t.Until(() => w.QaSettled);
		t.Check("Ctrl+0: everything again", w.QaCount == reports);

		// sorting
		SeekList l = w.QaList;
		foreach ((SeekSort by, Func<One, object> what) in new (SeekSort, Func<One, object>)[] { (SeekSort.Size, o => o.Size), (SeekSort.Changed, o => o.When) })
		{
			l.SortBy(by);
			t.Until(() => w.QaSettled);
			One[] right = made.All.Where(o => NameQuery.Fold(o.Name).Contains("report") && !(by == SeekSort.Size && o.Folder)).OrderByDescending(what).ToArray();
			One top1 = made.All.First(o => o.Path == w.QaRows(1)[0]);   // (several may be of the same second)
			t.Check("the largest and the newest first: " + by, l.Down && (by == SeekSort.Size ? top1.Size == right[0].Size : SeekVolume.Seconds(top1.When) == SeekVolume.Seconds(right[0].When)), w.QaRows(1)[0]);
			l.SortBy(by);
			t.Until(() => w.QaSettled);
			t.Check("the other way round: " + by, !l.Down && w.QaRows(1)[0] != top1.Path);
			l.SortBy(by);
			t.Until(() => w.QaSettled);
			t.Check("the third time: the best first", l.Sort == SeekSort.Best);
		}

		// choosing
		l.Take(0, false, false);
		l.Take(9, true, false);
		l.Take(3, false, true);
		List<string> ten = w.QaRows(10), picked = w.QaPicked;
		long sum = picked.Sum(p => made.All.First(o => o.Path == p) is { Folder: false } o ? o.Size : 0L);
		t.Check("a row, to another, and one of them not", picked.Count == 9 && picked.SequenceEqual(ten.Where((_, i) => i != 3)) && w.QaFoot.Contains("9 chosen") && w.QaFoot.EndsWith(QuickLookFile.Size(sum)), w.QaFoot);
		w.QaPress(Key.Escape);
		Type(t, w, "");
		Stopwatch all = Stopwatch.StartNew();
		l.PickAll();
		double ms = all.Elapsed.TotalMilliseconds;
		long total = made.All.Where(o => !o.Folder).Sum(o => o.Size);
		bool summed = t.Until(() => w.QaFoot.EndsWith(QuickLookFile.Size(total)));
		t.Check("all of them chosen, and how much that is", l.Picks.Count == made.All.Count && summed, $"{w.QaFoot}, {ms:0} ms");

		// what is done with them
		List<(string What, List<string> Paths)> did = new List<(string, List<string>)>();
		w.QaDo = (what, paths) => did.Add((what, paths.ToList()));
		w.QaPress(Key.C, ctrl: true, shift: true);
		t.Check("too many at once: nothing is done", did.Count == 0 && w.QaCard.Length > 0, w.QaCard);
		Type(t, w, "report");
		t.Check("another search: nothing is chosen any more", l.Picks.Count == 0);
				w.QaPress(Key.Enter);
		l.Take(0, false, false);
		l.Take(2, true, false);
		w.QaCopy(false);
		w.QaCopy(true);
		w.QaPress(Key.C, ctrl: true, shift: true);
		w.QaProperties();
		w.QaDrag();
		w.QaDelete();
		string asked = w.QaCard;
		int before = did.Count;
		w.QaAnswer("To the Recycle Bin");
		t.Rest(40);
		w.QaDelete(true);
		t.Check("copy, cut, path, properties, drag, delete", string.Join(",", did.Select(d => d.What + " " + d.Paths.Count)) is "copy 3,cut 3,path 3,properties 3,drag 3,recycle 3,delete for good 3" or "open 1,copy 3,cut 3,path 3,properties 3,drag 3,recycle 3,delete for good 3" && before == did.Count - 2 && did.Skip(1).All(d => d.Paths.SequenceEqual(w.QaRows(3)) || d.What == "open"), string.Join(",", did.Select(d => d.What + " " + d.Paths.Count)) + "; " + asked);

		// another name, in place (told to the test, nothing is renamed)
		l.Take(1, false, false);
		string named = Path.GetFileName(w.QaPicked[0]);
		w.QaRename();
		bool edits = l.Editing && l.QaEdit!.Text == named && named.StartsWith(l.QaEdit!.SelectedText) && l.QaEdit!.SelectedText.Length > 0;
		l.QaEdit!.Text = "other name.txt";
		l.EndEdit(true);
		t.Check("F2: another name in place", edits && did[^1].What == "rename to other name.txt" && did[^1].Paths.SequenceEqual(w.QaPicked) && !l.Editing, did[^1].What);
		before = did.Count;
		w.QaRename();
		l.QaEdit!.Text = "never.txt";
		l.EndEdit(false);
		t.Check("Esc leaves the name as it was", did.Count == before && !l.Editing);

		// what fits beside each other
		foreach ((double wide, int columns) in new[] { (1120.0, 5), (700.0, 3), (640.0, 2) })
		{
			w.Width = wide;
			t.Rest(60);
			List<(SeekSort Is, double Wide)> at = l.QaPlaces;
			t.Check("columns at " + wide, at.Count >= columns && at[0].Wide >= 150.0 && at.Where(c => c.Is == SeekSort.Folder).All(c => c.Wide >= 120.0) && at.Sum(c => c.Wide) <= wide, string.Join(", ", at.Select(c => c.Is + " " + c.Wide.ToString("0"))));
			(double field, double lost) = w.QaField;
			t.Check("the field is whole at " + wide, field >= 110.0 && lost < 0.5, $"{field:0} wide, {lost:0} cut off");
			w.QaHelp();
			t.Rest(60);
			List<string> cut = w.QaHelpCut;
			t.Check("the help has room at " + wide, cut.Count == 0, string.Join("; ", cut));
			w.QaHelp();
		}
		w.Width = 1120.0;
		t.Rest(60);

		// live
		One work = made.All.First(o => o.Folder && o.Path == "C:\\Work");
		uint n = made.All.Max(o => o.Rec) + 900u;
		void Tell(params (char, uint, uint, string, uint, uint)[] says)
		{
			lock (told) { told.AddRange(says); }
		}
		Type(t, w, "zebra");
		t.Check("nothing found is said", w.QaCount == 0 && l.Nothing.Contains("zebra"), l.Nothing);
		Tell(('C', n, work.Rec, "zebra one.txt", 0x102u, 0x20u), ('C', n + 1, work.Rec, "zebra two.txt", 0x102u, 0x20u));
		t.Check("new files come by themselves", t.Until(() => w.QaCount == 2), string.Join(", ", w.QaRows()));
		t.Until(() => w.QaSide.QaCounts["Everything"] == 2);
		t.Check("and the counts follow", w.QaSide.QaCounts["Documents"] == 2 && w.QaSide.QaCounts["C:"] == 2);
		int row = w.QaRows().IndexOf("C:\\Work\\zebra one.txt");
		l.Take(row, false, false);
		Tell(('C', n, work.Rec, "zebra new name.txt", 0x2000u, 0x20u));
		t.Check("a new name is followed, and stays chosen", t.Until(() => w.QaRows().Contains("C:\\Work\\zebra new name.txt")) && w.QaPicked.SequenceEqual(new[] { "C:\\Work\\zebra new name.txt" }), string.Join(", ", w.QaPicked));
		Tell(('C', n, work.Rec, "zebra new name.txt", 0x200u, 0x20u));
		t.Check("a file that is gone goes", t.Until(() => w.QaCount == 1) && w.QaPicked.Count == 0, w.QaFoot);
		w.QaEngine.See(false, false);
		t.Rest(120);
		Tell(('C', n + 2, work.Rec, "zebra three.txt", 0x102u, 0x20u));
		t.Rest(300);
		int hidden = w.QaCount;
		w.QaEngine.See(true, true);
		t.Check("out of sight nothing is read, and it is caught up with at once", hidden == 1 && t.Until(() => w.QaCount == 2), hidden + ", then " + w.QaCount);

		// what one looks at stays where it is while files come
		Type(t, w, "report");
		l.SortBy(SeekSort.Name);
		t.Until(() => w.QaSettled);
		l.Show(300);
		t.Rest(60);
		double place = l.Place;
		int top = l.V!.At((int)(place / l.RowH));
		Tell(('C', n + 3, work.Rec, "_ report.txt", 0x102u, 0x20u));
		t.Until(() => w.QaCount == reports + 1);
		t.Rest(60);
		t.Check("a new file above: the list does not jump", l.V!.At((int)(l.Place / l.RowH)) == top && Math.Abs(l.Place - place - l.RowH) < 1.0, $"{place:0} then {l.Place:0}");

		// the words
		t.Check("the help opens", !w.QaHelps);
		List<string> wrong = new List<string>();
		int word = 0;
		foreach (string s in SeekHelp.QaWords)
		{
			w.QaText = "";
			w.QaHelp();
			t.Rest(15);
			w.QaTake(word++);
			t.Until(() => w.QaSettled);
			if (w.QaText != s || w.QaRight.Length > 0 || w.QaHelps)
			{
				wrong.Add(s + " -> " + w.QaText + " " + w.QaRight);
			}
		}
		t.Check("every word of the help can be put in and is understood", wrong.Count == 0 && word > 15, string.Join("; ", wrong) + " " + word + " words");
		w.QaText = "";
		w.QaHelp();
		w.QaTake(12);
		t.Check("the part to be changed is marked", w.QaMarked.Length > 0 && w.QaText.Contains(w.QaMarked), w.QaText + " / " + w.QaMarked);
		Type(t, w, "regex:[");
		t.Check("a mistake is said quietly", w.QaRight.Length > 0, w.QaRight);

		// the list as a file
		Type(t, w, "report ext:pdf");
		using MemoryStream csv = new MemoryStream();
		System.Threading.Tasks.Task e = w.Export("list.csv", csv);
		t.Until(() => e.IsCompleted);
		string[] lines = System.Text.Encoding.UTF8.GetString(csv.ToArray()).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
		t.Check("the list as a table", lines.Length == w.QaCount + 1 && lines[0] == "Name,Folder,Size,Changed,Kind" && lines.Skip(1).All(x => x.Contains(".pdf")), lines.Length + " lines");
		WeakReference gone = new WeakReference(l);
		SeekEngine engine = w.QaEngine;
		l = null!;
		w.Close();
		t.Check("closed: its thread ends", t.Until(() => engine.QaGone));
	}

	// Lists that are not there: the helper is asked, and each drive is there as soon as it is written.
	private static void Missing(AppsDiagnostics.Test t, Made made)
	{
		SeekBase.QaAway = new HashSet<char> { 'C', 'D' };
		string asked = "";
		Action<char, long> each = null!;
		SeekEngine.QaAsk = (letters, done) =>
		{
			asked = new string(letters);
			each = done;
			return System.Threading.Tasks.Task.CompletedTask;
		};
		try
		{
			SeekWindow w = Open(t, made.Folder, "report");
			t.Until(() => asked.Length > 0);
			t.Check("lists that are missing are asked for, with sizes", asked == "cd" && w.QaCount == 0 && t.Until(() => w.QaRight.Length > 0), asked + ": " + w.QaRight);
			SeekBase.QaAway = new HashSet<char> { 'C' };
			each('d', 1);
			t.Check("the first drive is there at once", t.Until(() => w.QaCount > 0 && w.QaRows().All(p => p[0] == 'D')), w.QaFoot + ", " + w.QaRight);
			SeekBase.QaAway = null;
			w.QaList.Take(0, false, false);
			string kept = w.QaPicked[0];
			each('c', 1);
			int all = made.All.Count(o => NameQuery.Fold(o.Name).Contains("report"));
			t.Check("then the next, and what is chosen stays", t.Until(() => w.QaCount == all) && w.QaPicked.SequenceEqual(new[] { kept }) && t.Until(() => w.QaRight.Length == 0), w.QaFoot + ", " + w.QaRight);
			SeekEngine e = w.QaEngine;
			w.Close();
			t.Until(() => e.QaGone);
			SeekEngine.QaAsk = null;
			SeekWindow none = t.Show(new SeekWindow("report", StyleKind.Mac, true, Path.Combine(t.Out, "none"), Array.Empty<char>()), 900.0, 560.0);
			t.Check("no drive that can be read: it is said in the list", t.Until(() => none.QaList.Nothing.Length > 20), none.QaList.Nothing);
			none.Close();
		}
		finally
		{
			SeekEngine.QaAsk = null;
			SeekBase.QaAway = null;
		}
	}

	private static void Opening(AppsDiagnostics.Test t, Made large)
	{
		foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11 })
		{
			ShellStyle.ForTest = FilesLook.ForTest = kind;
			List<(double Window, double Rows)> times = new List<(double, double)>();
			for (int i = 0; i < 5; i++)
			{
				Stopwatch s = Stopwatch.StartNew();
				double shown = 0.0, rows = 0.0;
				SeekWindow w = new SeekWindow("report", kind, kind == StyleKind.Mac, large.Folder, new[] { 'C', 'D' }) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000.0, Top = -6000.0, ShowActivated = false, ShowInTaskbar = false };
				double made = s.Elapsed.TotalMilliseconds, posted = 0.0;
				w.QaCame = v => (rows, posted) = rows == 0.0 ? (s.Elapsed.TotalMilliseconds, Stopwatch.GetElapsedTime(v.Born).TotalMilliseconds) : (rows, posted);
				w.ContentRendered += delegate { shown = s.Elapsed.TotalMilliseconds; };
				w.Show();
				double back = s.Elapsed.TotalMilliseconds;
				t.Until(() => shown > 0.0 && rows > 0.0);
				times.Add((shown, rows));
				t.Note($"  made {made:0}, Show back {back:0}, drawn {shown:0}, rows {rows:0}, which waited {posted:0} ms for the window");
				w.Close();
				t.Rest(60);
			}
			t.Check("opens in " + kind, times.Min(x => x.Window) < 150.0, $"the first time {times[0].Window:0} ms, then {times.Min(x => x.Window):0} ms (results after {times.Min(x => x.Rows):0} ms)");
			ShellStyle.ForTest = FilesLook.ForTest = null;
		}
	}

	private static (double Private, double Working) Memory()
	{
		GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
		GC.Collect(2, GCCollectionMode.Aggressive, true, true);
		GC.WaitForPendingFinalizers();
		GC.Collect(2, GCCollectionMode.Aggressive, true, true);
		using Process me = Process.GetCurrentProcess();
		return (me.PrivateMemorySize64 / 1048576.0, me.WorkingSet64 / 1048576.0);
	}

	// What the open window takes: memory with every file as a hit, in order of size, and after closing; and the processor while it rests.
	private static void Weight(AppsDiagnostics.Test t, string folder, char[] letters, string what)
	{
		AppsKept.Qa = true;
		// (once before, so that only what the window takes each time is counted, not the code of WPF that is loaded with the first one)
		SeekWindow w = Open(t, folder, "report", letters: letters);
		SeekEngine e = w.QaEngine;
		w.Close();
		t.Until(() => e.QaGone);
		t.Rest(300);
		long held = SeekRoom.Held;
		(double p0, double w0) = Memory();
		w = Open(t, folder, "", letters: letters);
		t.Rest(500);
		(double p1, double w1) = Memory();
		List<string> told = new List<string>();
		SeekEngine.QaTook = s => { lock (told) { told.Add(s); } };
		foreach (string s in new[] { "report", "e", "config", "" })
		{
			Stopwatch c = Stopwatch.StartNew();
			double first = 0.0, whole = 0.0;
			w.QaCame = v =>
			{
				first = first == 0.0 ? c.Elapsed.TotalMilliseconds : first;
				whole = v.First == null && whole == 0.0 ? c.Elapsed.TotalMilliseconds : whole;
				lock (told) { told.Add($"(shown, waited {Stopwatch.GetElapsedTime(v.Born).TotalMilliseconds:0})"); }
			};
			w.QaText = s;
			t.Until(() => w.QaSettled && first > 0.0, 8000);
			t.Note($"  in the window, {what}: [{s}] first rows after {first:0.0} ms, all in order after {whole:0.0} ms, {w.QaFoot}");
			lock (told)
			{
				t.Note("    " + string.Join(", ", told));
				told.Clear();
			}
		}
		SeekEngine.QaTook = null;
		w.QaList.SortBy(SeekSort.Size);
		t.Until(() => w.QaSettled, 8000);
		t.Rest(300);
		(double p2, double w2) = Memory();
		int rows = w.QaCount;
		w.QaCame = null;
		t.Rest(1500);
		(double posts, string names) = QuietCount.During(300, 2500);
		using Process me = Process.GetCurrentProcess();
		TimeSpan cpu = me.TotalProcessorTime;
		Stopwatch rest = Stopwatch.StartNew();
		System.Threading.Thread.Sleep(5000);   // (this thread does nothing: what is used is used by the window's own)
		me.Refresh();
		double used = (me.TotalProcessorTime - cpu).TotalMilliseconds / rest.Elapsed.TotalSeconds;
		t.Check("it rests: " + what, posts < 12.0, $"{posts:0.0} pieces of work a second in the window ({names}), {used:0.00} ms of processor time a second");
		e = w.QaEngine;
		w.Close();
		w = null!;
		t.Until(() => e.QaGone);
		t.Rest(500);
		(double p3, double w3) = Memory();
		t.Note($"  memory, {what}, private / in use (MB): before {p0:0.0} / {w0:0.0}; open with {rows:N0} hits {p1:0.0} / {w1:0.0}; in order of size {p2:0.0} / {w2:0.0}; closed {p3:0.0} / {w3:0.0}");
		t.Check("closed: all is given back, " + what, SeekRoom.Held == held && p3 < p0 + 12.0, $"{SeekRoom.Held - held} bytes, {p3 - p0:0.0} MB more than before");
	}

	// ----- pictures

	private static void Pictures(AppsDiagnostics.Test t, Made large)
	{
		AppsKept.Set("seek.sort", null);
		SeekBase.QaJournal = (_, _) => true;
		SeekQuery.QaNow = Now;
		Dictionary<char, string> names = new Dictionary<char, string> { ['C'] = "System", ['D'] = "Archive" };
		SeekWindow Ready(Window x, string text, int pick = 2)
		{
			SeekWindow w = (SeekWindow)x;
			w.QaNames(names);
			t.Until(() => w.QaSettled && w.QaSide.QaCounts.Values.All(n => n >= 0), 8000);
			if (pick >= 0 && w.QaCount > pick)
			{
				w.QaList.Take(pick, false, false);
			}
			t.Rest(250);
			return w;
		}
		try
		{
			t.Pictures((k, g) => new SeekWindow("report 20", k, g, large.Folder, new[] { 'C', 'D' }), w => Ready(w, ""), 1120.0, 700.0);
			SeekWindow Mac(string text, double wide = 1120.0, double high = 700.0) => Ready(Open(t, large.Folder, text, StyleKind.Mac, wide, high), text);
			WindowGlass.Qa = true;
			ShellStyle.ForTest = FilesLook.ForTest = StyleKind.Mac;
			SeekWindow m = Mac("");
			m.QaList.SortBy(SeekSort.Size);
			t.Until(() => m.QaSettled);
			m.QaList.Take(1, false, false);
			m.QaList.Take(5, true, false);
			t.Rest(200);
			t.Save(t.Shot(m), "all-by-size");
			m.QaHelp();
			t.Rest(400);
			t.Save(t.Shot(m), "help");
			m.QaHelp();
			Type(t, m, "nothing like this");
			t.Rest(100);
			t.Save(t.Shot(m), "nothing");
			Type(t, m, "size:>lots report");
			t.Rest(100);
			t.Save(t.Shot(m), "mistake");
			Type(t, m, "garden jpg");
			m.QaList.Take(1, false, false);
			m.QaDo = (_, _) => { };
			m.QaRename();
			t.Rest(100);
			t.Save(t.Shot(m), "rename");
			m.QaList.EndEdit(false);
			m.QaList.Take(0, false, false);
			m.QaList.Take(4, true, false);
			m.QaDelete();
			t.Rest(250);
			t.Save(t.Shot(m), "question");
			m.Close();
			SeekWindow small = Mac("report", 640.0, 380.0);
			t.Save(t.Shot(small), "small");
			t.Save(t.Shot(small, 2.25), "small-225");
			small.QaHelp();
			t.Rest(400);
			t.Save(t.Shot(small), "small-help");
			small.Close();
			ShellTheme.ForceForTest(false);
			SeekWindow light = Mac("");
			light.QaHelp();
			t.Rest(400);
			t.Save(t.Shot(light), "help-light");
			light.Close();
			ShellTheme.ForceForTest(true);
			(WindowGlass.Qa, ShellStyle.ForTest, FilesLook.ForTest) = (false, StyleKind.Windows11, StyleKind.Windows11);
			SeekWindow eleven = Ready(Open(t, large.Folder, "", StyleKind.Windows11), "");
			eleven.QaHelp();
			t.Rest(400);
			t.Save(t.Shot(eleven), "help-windows11");
			eleven.Close();
		}
		finally
		{
			(WindowGlass.Qa, ShellStyle.ForTest, FilesLook.ForTest, SeekBase.QaJournal, SeekQuery.QaNow) = (false, null, null, null, null);
		}
	}
}
