#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Win81Layer;

// Tests of Find files. The files it looks through do not exist: a list of made-up names is written into the folder of the test, as the
// helper writes the real ones. With "real" the drives of this PC are read by the helper's own code into that folder; only
// counts and times are written down, and the lists are deleted again.
internal static partial class SeekDiagnostics
{
	internal static void Run(AppsDiagnostics.Test t)
	{
		if (t.More.Contains("real"))
		{
			Real(t);
			return;
		}
		SeekFacts.QaOld = true;   // (what an earlier run has written is not written anew)
		try
		{
			Order(t);
			Parts(t);
			Acts(t);
			Made small = Make(t, "small", 60000);
			Language(t, small);
			Live(t, small);
			Fresh(t, small);
			Made large = Make(t, "large", 1000000);
			Speed(t, large);
			Window(t, small, large);
			if (t.More.Contains("pictures"))   // (some 25 picture files: only where nothing takes that for an attack)
			{
				Pictures(t, large);
			}
		}
		finally
		{
			SeekFacts.QaOld = false;
		}
	}

	// ----- made-up files

	internal sealed record One(char Drive, uint Rec, uint Parent, string Name, bool Folder, bool Hidden, long Size, DateTime When)
	{
		internal string Path = "";
	}

	internal sealed record Made(string Folder, List<One> All);

	private static readonly string[] Words = { "report", "invoice", "holiday", "project", "budget", "meeting", "notes", "draft", "final", "summer", "winter", "garden", "house", "travel", "music", "backup", "config", "readme", "index", "main", "style", "photo", "scan", "letter", "contract", "offer", "plan", "design", "logo", "banner", "sample", "data", "table", "chart", "export", "import", "session", "profile", "user", "system", "update", "setup", "library", "module", "common", "shared", "private", "public", "archive", "old", "new", "copy", "version", "release", "test", "build", "source", "asset", "texture", "sound", "voice", "clip", "scene", "intro" };

	private static readonly string[] Other = { "Έκθεση", "τιμολόγιο", "Διακοπές", "σχέδιο", "Café", "Übersicht", "señal", "φωτογραφία" };

	private static readonly string[] Ends = { ".txt", ".pdf", ".docx", ".xlsx", ".jpg", ".jpg", ".jpg", ".png", ".png", ".mp3", ".mp4", ".zip", ".exe", ".dll", ".dll", ".json", ".js", ".js", ".cs", ".html", ".css", ".ini", ".log", ".dat", "", ".tmp", ".xyz", ".blend" };

	internal static readonly DateTime Now = new DateTime(2026, 12, 30, 15, 0, 0);

	internal static Made Make(AppsDiagnostics.Test t, string name, int count)
	{
		Stopwatch w = Stopwatch.StartNew();
		// (the same dice every time: lists that an earlier run has written are right for this one too, and nothing is written)
		string folder = Path.Combine(t.Out, name);
		string? had = Directory.GetParent(t.Out)?.Parent is { Exists: true } runs ? runs.GetDirectories().Select(d => Path.Combine(d.FullName, "seek", name)).FirstOrDefault(d => Directory.Exists(d) && "CD".All(c => NamesFile.Latest(d, c) is string f && File.Exists(SeekFacts.PathFor(f)))) : null;
		folder = had ?? folder;
		Random dice = new Random(7);
		List<One> all = new List<One>(count);
		foreach ((char letter, double part) in new[] { ('C', 0.7), ('D', 0.3) })
		{
			int n = (int)(count * part);
			NamesFile.Maker m = new NamesFile.Maker();
			List<(uint Rec, string Path, int Deep)> folders = new List<(uint, string, int)> { (Volume.Root, letter + ":", 0) };
			string[] top = letter == 'C' ? new[] { "Windows", "Program Files", "Users", "ProgramData", "Work" } : new[] { "Pictures", "Films", "Games", "Archive" };
			uint rec = 30;
			for (int i = 0; i < n; i++, rec += dice.Next(20) == 0 ? (uint)dice.Next(2, 90) : 1u)
			{
				bool dir = i < top.Length || dice.Next(14) == 0;
				(uint parent, string path, int deep) = i < top.Length ? folders[0] : folders[dice.Next(3) == 0 ? dice.Next(folders.Count) : Math.Max(0, folders.Count - 1 - dice.Next(Math.Min(folders.Count, 40)))];
				string a = Words[dice.Next(Words.Length)], b = Words[dice.Next(Words.Length)];
				string file = i < top.Length ? top[i] : dice.Next(60) == 0 ? Other[dice.Next(Other.Length)] + " " + dice.Next(1, 2000) : dice.Next(6) switch { 0 => a + "_" + b + "_" + dice.Next(1, 30000), 1 => char.ToUpperInvariant(a[0]) + a.Substring(1) + " " + b + " " + dice.Next(1, 400), 2 => a + dice.Next(1, 99999).ToString("00000"), 3 => a + "-" + b, 4 => char.ToUpperInvariant(a[0]) + a.Substring(1) + char.ToUpperInvariant(b[0]) + b.Substring(1) + dice.Next(0, 50), _ => "IMG_" + dice.Next(1000, 99999) };
				if (!dir)
				{
					file += Ends[dice.Next(Ends.Length)];
				}
				bool hidden = dice.Next(40) == 0;
				m.Add(rec, parent, file.AsSpan(), new NamesFile.Trait { Late = (ushort)dice.Next(65536), Kind = (byte)((dir ? NamesFile.Dir : 0) | (hidden ? NamesFile.Hidden : 0)) });
				long size = dir ? 0L : dice.Next(30) == 0 ? 0L : (long)Math.Pow(10.0, 1.5 + dice.NextDouble() * (dice.Next(200) == 0 ? 9.5 : 6.0));
				all.Add(new One(letter, rec, parent, file, dir, hidden, size, Now.AddSeconds(-Math.Pow(dice.NextDouble(), 3.0) * 3600.0 * 24.0 * 2500.0 - 60.0)) { Path = path + "\\" + file });
				if (dir && deep < 12)
				{
					folders.Add((rec, path + "\\" + file, deep + 1));
				}
			}
			if (had != null)
			{
				continue;
			}
			m.Place();
			m.Write(folder, letter, 1, 0, 0);
			int from = all.Count - n;
			using NamesFile names = NamesFile.Open(NamesFile.Latest(folder, letter)!)!;
			SeekFacts.Fact[] facts = new SeekFacts.Fact[n];
			for (int i = 0; i < n; i++)
			{
				facts[i] = SeekFacts.Fact.Of(new SeekVolume.Seen { Size = all[from + i].Size, When = SeekVolume.Seconds(all[from + i].When) }, 0u);
			}
			bool ranked = SeekFacts.Rank(names, facts);
			SeekFacts.Write(names, facts, ranked);
		}
		t.Note($"{count} made-up files {(had != null ? "of an earlier run" : "written")} in {w.ElapsedMilliseconds} ms");
		return new Made(folder, all);
	}

	// ----- the order of names

	private static unsafe void Order(AppsDiagnostics.Test t)
	{
		static int C(string a, string b)
		{
			byte[] x = Encoding.UTF8.GetBytes(NameQuery.Fold(a) + "\0"), y = Encoding.UTF8.GetBytes(NameQuery.Fold(b) + "\0");
			fixed (byte* p = x, q = y)
			{
				int c = Math.Sign(SeekOrder.Compare(p, x.Length - 1, q, y.Length - 1));
				for (int skip = 0; skip <= 64; skip += 8)
				{
					ulong k = SeekOrder.Key(p, x.Length - 1, skip), l = SeekOrder.Key(q, y.Length - 1, skip);
					if (k != l)
					{
						return (k < l ? -1 : 1) == c ? c : 99;   // (both ways have to say the same)
					}
				}
				return c == 0 ? 0 : 98;
			}
		}
		string[] right = { "_a", "1", "2", "3a", "10", "20 b", "100", "a", "a 2.txt", "a 10.txt", "a b", "a1", "a2b3", "a2b11", "a10", "aa", "b", "ζ", "φ" };
		List<string> wrong = new List<string>();
		for (int i = 0; i < right.Length; i++)
		{
			for (int j = 0; j < right.Length; j++)
			{
				if (C(right[i], right[j]) != Math.Sign(i.CompareTo(j)))
				{
					wrong.Add(right[i] + " / " + right[j] + " " + C(right[i], right[j]));
				}
			}
		}
		t.Check("names in the order of Explorer", wrong.Count == 0, string.Join(", ", wrong.Take(5)));
		t.Check("large, small and accents are the same", C("REPORT", "report") == 0 && C("Έκθεση", "εκθεση") == 0 && C("file007", "file7") == 0);
		Random dice = new Random(3);
		int odd = 0, notWindows = 0;
		for (int i = 0; i < 40000; i++)
		{
			string Some() => new string(Enumerable.Range(0, dice.Next(1, 24)).Select(_ => "ab01 9_-.Z"[dice.Next(10)]).ToArray());
			string a = Some(), b = dice.Next(3) == 0 ? a + Some() : Some();
			int c = C(a, b);
			odd += Math.Abs(c) > 1 || C(b, a) != -c ? 1 : 0;
			notWindows += a.All(char.IsLetterOrDigit) && b.All(char.IsLetterOrDigit) && !a.Contains("0") && !b.Contains("0") && c != 0 && Math.Sign(FileReader.Names(a, b)) != c ? 1 : 0;
		}
		t.Check("both ways of comparing agree", odd == 0, odd + " of 40000 differ");
		t.Check("and agree with Windows", notWindows == 0, notWindows + " differ");
		// radix
		int n = 200000;
		using SeekRoom k1 = new SeekRoom(n * 8L), i1 = new SeekRoom(n * 4L), k2 = new SeekRoom(n * 8L), i2 = new SeekRoom(n * 4L);
		ulong[] keys = new ulong[n];
		for (int i = 0; i < n; i++)
		{
			((ulong*)k1.P)[i] = keys[i] = (ulong)dice.NextInt64(1L << 44) >> dice.Next(40);
			((int*)i1.P)[i] = i;
		}
		bool second = SeekOrder.Radix((ulong*)k1.P, (int*)i1.P, (ulong*)k2.P, (int*)i2.P, n);
		int[] items = new Span<int>(second ? i2.P : i1.P, n).ToArray();
		t.Check("sorting by numbers", items.SequenceEqual(Enumerable.Range(0, n).OrderBy(i => keys[i])));
	}

	// ----- the language, against a second, simple reading of it

	private static SeekFound Find(SeekBase b, string text, SeekSort sort = SeekSort.Name)
	{
		using SeekQuery q = SeekQuery.Of(text);
		return Find(b, q, sort);
	}

	private static SeekFound Find(SeekBase b, SeekQuery q, SeekSort sort)
	{
		if (SeekSearch.ByFacts(q, sort))
		{
			b.AllSure(CancellationToken.None);
		}
		SeekFound f = SeekSearch.Find(b, q, CancellationToken.None, sort == SeekSort.Best)!;
		if (q.Dupe)
		{
			f = SeekSearch.Dupes(b, f);
		}
		return SeekSearch.Sorted(b, q, f, sort);
	}

	private static unsafe List<string> Paths(SeekBase b, SeekFound f) => Enumerable.Range(0, f.Count).Select(i => b.Path(f.At(i, false))!).ToList();

	private static void Language(AppsDiagnostics.Test t, Made made)
	{
		SeekQuery.QaNow = Now;
		SeekBase b = SeekBase.Open(made.Folder, new[] { 'C', 'D', 'E' });
		t.Check("the lists open", b.Drives.Length == 2 && b.HasFacts && b.Total == made.All.Count && b.Missing.SequenceEqual(new[] { 'E' }), b.Total + " files");
		int wrongFacts = made.All.Where((o, i) => b.Name(i) != o.Name || b.Path(i) != o.Path || b.Fact(i, out _).Size != o.Size || b.Fact(i, out _).When != SeekVolume.Seconds(o.When)).Count();
		t.Check("names, paths, sizes and dates come back as they were", wrongFacts == 0, wrongFacts + " wrong");
		static string F(string s) => NameQuery.Fold(s);
		static string End(One o) => o.Folder ? "-" : SeekSearch.Ending(F(o.Name)).TrimStart('.');
		DateTime day = Now.Date;
		HashSet<string> full = made.All.Select(o => Path.GetDirectoryName(o.Path)!).ToHashSet();
		Dictionary<string, int> names = made.All.GroupBy(o => F(o.Name)).ToDictionary(g => g.Key, g => g.Count());
		(string Text, Func<One, bool> Is)[] all =
		{
			("", o => true),
			("report", o => F(o.Name).Contains("report")),
			("e", o => F(o.Name).Contains('e')),
			("7", o => F(o.Name).Contains('7')),
			("report final", o => F(o.Name).Contains("report") && F(o.Name).Contains("final")),
			("final  REPORT ", o => F(o.Name).Contains("report") && F(o.Name).Contains("final")),
			("report !final", o => F(o.Name).Contains("report") && !F(o.Name).Contains("final")),
			("!e", o => !F(o.Name).Contains('e')),
			("report|invoice", o => F(o.Name).Contains("report") || F(o.Name).Contains("invoice")),
			("plan .jpg | .png", o => F(o.Name).Contains("plan") && (F(o.Name).Contains(".jpg") || F(o.Name).Contains(".png"))),
			("<report 12>|<invoice 34>", o => F(o.Name).Contains("report") && F(o.Name).Contains("12") || F(o.Name).Contains("invoice") && F(o.Name).Contains("34")),
			("!<report|plan> final", o => !(F(o.Name).Contains("report") || F(o.Name).Contains("plan")) && F(o.Name).Contains("final")),
			("\"garden house\"", o => F(o.Name).Contains("garden house")),
			("garden house", o => F(o.Name).Contains("garden") && F(o.Name).Contains("house")),
			("*.mp3", o => F(o.Name).EndsWith(".mp3")),
			("img_1*7.jpg", o => System.Text.RegularExpressions.Regex.IsMatch(F(o.Name), "^img_1.*7\\.jpg$")),
			("plan?????", o => System.Text.RegularExpressions.Regex.IsMatch(F(o.Name), "^plan.{5}$")),
			("case:Report", o => o.Name.Contains("Report")),
			("case:Έκθεση", o => o.Name.Contains("Έκθεση")),
			("case:έκθεση", o => o.Name.Contains("έκθεση")),
			("εκθεση", o => F(o.Name).Contains("εκθεση")),
			("ΈΚΘΕΣΗ 1", o => F(o.Name).Contains("εκθεση") && o.Name.Contains('1')),
			("cafe", o => F(o.Name).Contains("cafe")),
			("CAFÉ", o => F(o.Name).Contains("cafe")),
			("ubersicht", o => F(o.Name).Contains("ubersicht")),
			("senal|σχεδιο", o => F(o.Name).Contains("senal") || F(o.Name).Contains("σχεδιο")),
			("regex:^img_\\d{4}\\.(jpg|png)$", o => System.Text.RegularExpressions.Regex.IsMatch(F(o.Name), "^img_[0-9]{4}\\.(jpg|png)$")),
			("regex:\"^[a-z]+ [a-z]+ 7\\.\"", o => System.Text.RegularExpressions.Regex.IsMatch(F(o.Name), "^[a-z]+ [a-z]+ 7\\.")),
			("ext:jpg;png", o => End(o) is "jpg" or "png"),
			("ext:pdf report", o => End(o) == "pdf" && F(o.Name).Contains("report")),
			("ext:.JPG", o => End(o) == "jpg"),
			("ext:", o => End(o) == ""),
			("size:>10mb", o => !o.Folder && o.Size > 10L << 20),
			("size:>=1gb", o => !o.Folder && o.Size >= 1L << 30),
			("size:<1kb", o => !o.Folder && o.Size < 1024),
			("size:1mb..5mb", o => !o.Folder && o.Size >= 1L << 20 && o.Size < 6L << 20),
			("size:0", o => !o.Folder && o.Size == 0),
			("empty: file:", o => !o.Folder && o.Size == 0),
			("empty: folder:", o => o.Folder && !full.Contains(o.Path)),
			("changed:today", o => o.When.Date == day),
			("changed:yesterday", o => o.When.Date == day.AddDays(-1.0)),
			("changed:week", o => o.When >= day.AddDays(-6.0)),
			("changed:2026-12", o => o.When.Year == 2026 && o.When.Month == 12),
			("changed:2025", o => o.When.Year == 2025),
			("changed:>2026-12-01", o => o.When >= new DateTime(2026, 12, 2)),
			("changed:<2024", o => o.When < new DateTime(2024, 1, 1)),
			("changed:2026-06..2026-08", o => o.When >= new DateTime(2026, 6, 1) && o.When < new DateTime(2026, 9, 1)),
			("folder:", o => o.Folder),
			("file: plan", o => !o.Folder && F(o.Name).Contains("plan")),
			("folder:plan", o => o.Folder && F(o.Name).Contains("plan")),
			("hidden: e", o => o.Hidden && F(o.Name).Contains('e')),
			("kind:pictures", o => End(o) is "jpg" or "png"),
			("kind:doc", o => End(o) is "pdf" or "docx" or "txt" or "xlsx" or "json" or "html" or "ini" or "log"),
			("c:", o => o.Drive == 'C'),
			("d: report", o => o.Drive == 'D' && F(o.Name).Contains("report")),
			("windows\\", o => F(Path.GetDirectoryName(o.Path)! + "\\").Contains("windows\\")),
			("d:\\pictures\\ *.jpg", o => F(o.Path).StartsWith("d:\\pictures\\") && End(o) == "jpg"),
			("\\plan", o => F(o.Path).Contains("\\plan")),
			("users\\report", o => F(o.Path).Contains("users\\report")),
			("in:\"C:\\Program Files\"", o => F(o.Path).StartsWith("c:\\program files\\")),
			("in:C:\\Work report", o => F(o.Path).StartsWith("c:\\work\\") && F(o.Name).Contains("report")),
			("in:users", o => F(Path.GetDirectoryName(o.Path)! + "\\").Contains("\\users\\")),
			("!in:C:\\Windows c: .dll", o => o.Drive == 'C' && !F(o.Path).StartsWith("c:\\windows\\") && F(o.Name).Contains(".dll")),
			("dupe: file:", o => false),
			("foo:bar", o => false),
			("zzqqy", o => false)
		};
		List<string> wrong = new List<string>();
		foreach ((string text, Func<One, bool> isIt) in all)
		{
			HashSet<string> want;
			if (text.StartsWith("dupe"))
			{
				List<One> files = made.All.Where(o => !o.Folder).ToList();
				HashSet<string> twice = files.GroupBy(o => F(o.Name)).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
				want = files.Where(o => twice.Contains(F(o.Name))).Select(o => o.Path).ToHashSet();
			}
			else
			{
				want = made.All.Where(isIt).Select(o => o.Path).ToHashSet();
			}
			using SeekFound f = Find(b, text);
			List<string> got = Paths(b, f);
			if (got.Count != got.Distinct().Count() || !want.SetEquals(got))
			{
				wrong.Add($"[{text}] {got.Count} found, {want.Count} right, e.g. {want.Except(got).FirstOrDefault()} missing, {got.Except(want).FirstOrDefault()} too much");
			}
		}
		t.Check($"{all.Length} searches find what they should", wrong.Count == 0, string.Join("; ", wrong.Take(6)));

		// order
		Dictionary<string, One> by = made.All.GroupBy(o => o.Path).ToDictionary(g => g.Key, g => g.First());
		foreach ((string name, SeekSort sort, Func<One, One, int> c) in new (string, SeekSort, Func<One, One, int>)[]
		{
			("name", SeekSort.Name, (_, _) => 0),
			("size", SeekSort.Size, (x, y) => (x.Folder ? -1L : x.Size).CompareTo(y.Folder ? -1L : y.Size)),
			("changed", SeekSort.Changed, (x, y) => SeekVolume.Seconds(x.When).CompareTo(SeekVolume.Seconds(y.When))),
			("kind", SeekSort.Kind, (x, y) => x.Folder != y.Folder ? x.Folder ? -1 : 1 : x.Folder ? 0 : string.Compare(SeekSearch.KindOf(SeekSearch.Ending(x.Name)), SeekSearch.KindOf(SeekSearch.Ending(y.Name)), StringComparison.CurrentCultureIgnoreCase)),
			("folder", SeekSort.Folder, (x, y) => x.Drive.CompareTo(y.Drive))
		})
		{
			using SeekFound f = Find(b, "a", sort);
			List<string> got = Paths(b, f);
			int off = 0, names_ = 0;
			for (int i = 1; i < got.Count; i++)
			{
				One x = by[got[i - 1]], y = by[got[i]];
				int k = c(x, y);
				off += k > 0 ? 1 : 0;
				names_ += k == 0 && sort != SeekSort.Folder && Text(x.Name, y.Name) > 0 ? 1 : 0;
			}
			if (sort == SeekSort.Folder)
			{
				// (what is in one folder stands together, and a folder's inside after it)
				string[] ways = got.Select(p => Path.GetDirectoryName(p)!).ToArray();
				HashSet<string> done = new HashSet<string>();
				for (int i = 0; i < ways.Length; i++)
				{
					if (i > 0 && ways[i] != ways[i - 1])
					{
						off += done.Add(ways[i - 1]) ? 0 : 1;
						off += done.Contains(ways[i]) ? 1 : 0;
						off += ways[i - 1].StartsWith(ways[i] + "\\") ? 1 : 0;
					}
					names_ += i > 0 && ways[i] == ways[i - 1] && Text(Path.GetFileName(got[i - 1]), Path.GetFileName(got[i])) > 0 ? 1 : 0;
				}
			}
			t.Check("sorted by " + name, off == 0 && (names_ == 0 || sort == SeekSort.Name), $"{got.Count} files, {off} out of place, {names_} names out of place in the same");
			if (sort == SeekSort.Name)
			{
				int wrongNames = Enumerable.Range(1, got.Count - 1).Count(i => Text(by[got[i - 1]].Name, by[got[i]].Name) > 0);
				t.Check("by name over all drives", wrongNames == 0, wrongNames + " out of place");
			}
		}
		using (SeekFound best = Find(b, "report", SeekSort.Best))
		{
			List<string> got = Paths(b, best);
			t.Check("the best first", Path.GetFileName(got[0]).StartsWith("report", StringComparison.OrdinalIgnoreCase) && !got[0].Contains("Windows"), string.Join(", ", got.Take(4)));
		}

		// what is not understood
		foreach (string bad in new[] { "size:abc", "size:", "changed:2026-13", "changed:soon", "regex:(", "regex:", "kind:planets", "in:", "foo:bar", "case:", "|", "!", "<", ">", "<<a", "a>>", "\"", "\"a b", "size:>", "size:..", "a||b", "!!report", "ext:;;", "\\", "\\\\", "*", "???", "path:", "in:\"", "!<>", "regex:(a+)+$" })
		{
			using SeekQuery q = SeekQuery.Of(bad);
			try
			{
				using SeekFound f = Find(b, q, SeekSort.Name);
			}
			catch (Exception ex)
			{
				wrong.Add(bad + ": " + ex.GetType().Name);
			}
			if (bad.Contains(':') && !bad.StartsWith("regex:(a") && bad != "ext:;;" && q.Trouble.Count == 0)
			{
				wrong.Add(bad + ": nothing is said");
			}
		}
		t.Check("mistakes are said and never end it", wrong.Count == 0, string.Join("; ", wrong.Take(6)));
		wrong.Clear();
		foreach ((string text, SeekSort sort, bool down) in new[] { ("a", SeekSort.Best, false), ("", SeekSort.Best, false), ("a", SeekSort.Name, false), ("a", SeekSort.Name, true), ("a", SeekSort.Size, true), ("", SeekSort.Changed, true), ("", SeekSort.Size, false) })
		{
			using SeekQuery q = SeekQuery.Of(text);
			using SeekFound f = SeekSearch.Find(b, q, CancellationToken.None, sort == SeekSort.Best)!, whole = Find(b, text, sort);
			List<string> top = SeekSearch.Top(b, q, f, sort, down)!.Take(100).Select(r => b.Path(r)!).ToList(), right = Enumerable.Range(0, 100).Select(i => b.Path(whole.At(i, down))!).ToList();
			if (top.Zip(right).Count(x => x.First == x.Second) < 97)
			{
				wrong.Add($"top of [{text}] by {sort} {down}: {top.Zip(right).Count(x => x.First == x.Second)} of 100, {top.Intersect(right).Count()} the same files");
			}
		}
		t.Check("the first rows, before all are in order, are the right ones", wrong.Count == 0, string.Join("; ", wrong.Take(4)));
		SeekCounts n = SeekSearch.Count(b, Find(b, ""), CancellationToken.None)!;
		int[] groups = Enumerable.Range(0, SeekGroups.Count).Select(g => n.In(g, -1)).ToArray(), drives = Enumerable.Range(0, 2).Select(d => n.In(0, d)).ToArray();
		t.Check("the counts of groups and drives", groups[0] == made.All.Count && groups[SeekGroups.Folders] == made.All.Count(o => o.Folder) && groups[SeekGroups.Pictures] == made.All.Count(o => End(o) is "jpg" or "png") && drives[0] == made.All.Count(o => o.Drive == 'C'), string.Join(" ", groups) + " / " + string.Join(" ", drives));
		b.Dispose();
		SeekQuery.QaNow = null;
	}

	private static unsafe int Text(string a, string b)
	{
		byte[] x = Encoding.UTF8.GetBytes(NameQuery.Fold(a) + "\0"), y = Encoding.UTF8.GetBytes(NameQuery.Fold(b) + "\0");
		fixed (byte* p = x, q = y)
		{
			return SeekOrder.Compare(p, x.Length - 1, q, y.Length - 1);
		}
	}

	// ----- what happens while it is open

	private static void Live(AppsDiagnostics.Test t, Made made)
	{
		SeekBase b = SeekBase.Open(made.Folder, new[] { 'C', 'D' });
		List<(char, uint Rec, uint Parent, string Name, uint Reason, uint Attributes)> told = new List<(char, uint, uint, string, uint, uint)>();
		SeekBase.QaJournal = (letter, take) =>
		{
			foreach (var x in told.Where(x => x.Item1 == letter))
			{
				take(x.Rec, x.Parent, x.Name, x.Reason, x.Attributes);
			}
			return true;
		};
		Dictionary<(char, uint), SeekVolume.Seen> sizes = new Dictionary<(char, uint), SeekVolume.Seen>();
		SeekBase.QaSeen = (letter, rec) => sizes.TryGetValue((letter, rec), out SeekVolume.Seen s) ? s : new SeekVolume.Seen { Size = 5000, When = SeekVolume.Seconds(Now) };
		try
		{
			One folder = made.All.First(o => o.Folder && o.Path == "C:\\Work"), sub = made.All.First(o => o.Folder && o.Parent == folder.Rec && made.All.Any(x => x.Drive == 'C' && x.Parent == o.Rec)), file = made.All.First(o => !o.Folder && o.Name.Contains("report") && o.Drive == 'C' && o.Parent != sub.Rec), gone = made.All.First(o => !o.Folder && o.Name.Contains("report") && o.Drive == 'D');
			uint free = made.All.Max(o => o.Rec) + 500;
			List<string> wrong = new List<string>();
			// each step: what the journal says, then the shown list renewed has to be the same as a new search
			void Step(string what, string text, SeekSort sort, params (char, uint, uint, string, uint, uint)[] says)
			{
				using SeekQuery q = SeekQuery.Of(text);
				SeekFound before = Find(b, q, sort);
				told.Clear();
				told.AddRange(says);
				SeekBase.News news = b.Look();
				told.Clear();
				SeekFound now = SeekSearch.Again(q, sort, news) ? Find(b, q, sort) : SeekSearch.Renewed(b, q, before, news) ?? before.Hold();
				using SeekFound again = Find(b, q, sort);
				List<string?> x = Enumerable.Range(0, now.Count).Select(i => b.Path(now.At(i, false))).ToList(), y = Enumerable.Range(0, again.Count).Select(i => b.Path(again.At(i, false))).ToList();
				if (!x.SequenceEqual(y))
				{
					int at = Enumerable.Range(0, Math.Min(x.Count, y.Count)).FirstOrDefault(i => x[i] != y[i], -1);
					wrong.Add($"{what}: {x.Count} renewed, {y.Count} found anew, first different at {at}: {(at >= 0 ? x[at] + " / " + y[at] : "")}{(x.ToHashSet().SetEquals(y) ? " (same files)" : "")}");
				}
				before.Dispose();
				now.Dispose();
			}
			const uint made_ = 0x100, off = 0x200, named = 0x2000, written = 2;
			foreach (SeekSort sort in Enum.GetValues<SeekSort>())
			{
				uint n = free += 20;
				Step("a new file, " + sort, "report", sort, ('C', n, folder.Rec, "report of today.txt", made_ | written, 0x20));
				Step("another name, " + sort, "report", sort, ('C', n, sub.Rec, "Report 2 of today.txt", named, 0x20));
				Step("written again, " + sort, "report", sort, ('C', n, sub.Rec, "Report 2 of today.txt", written, 0x20));
				Step("with other letters, " + sort, "εκθεση", sort, ('D', n, Volume.Root, "Έκθεση 5.pdf", made_, 0x20));
				Step("gone, " + sort, "report", sort, ('C', n, sub.Rec, "Report 2 of today.txt", off, 0x20));
			}
			Step("one of the list gets another name", "report", SeekSort.Name, ('C', file.Rec, file.Parent, "report renamed.txt", named, 0x20));
			t.Check("it has its new name", b.Path(b.Number(b.Drives[0], file.Rec)) == Path.GetDirectoryName(file.Path) + "\\report renamed.txt", b.Path(b.Number(b.Drives[0], file.Rec)) ?? "");
			Step("one of the list is deleted", "report", SeekSort.Size, ('D', gone.Rec, gone.Parent, gone.Name, off, 0x20));
			sizes[('C', file.Rec)] = new SeekVolume.Seen { Size = 9L << 30, When = SeekVolume.Seconds(Now) };
			Step("one grows", "report", SeekSort.Size, ('C', file.Rec, file.Parent, "report renamed.txt", written, 0x20));
			t.Check("its new size", b.Fact(b.Number(b.Drives[0], file.Rec), out bool sure).Size == 9L << 30 && sure);
			Step("one grows into a search for sizes", "size:>8gb report", SeekSort.Name, ('C', file.Rec, file.Parent, "report renamed.txt", written, 0x20));
			int inside = made.All.Count(o => o.Path.StartsWith(sub.Path + "\\"));
			Step("a folder gets another name", "\\moved\\", SeekSort.Name, ('C', sub.Rec, folder.Rec, "moved", named, 0x10));
			using (SeekFound f = Find(b, "\\work\\moved\\"))
			{
				t.Check("what is in a folder with a new name has its new path", f.Count >= inside - 1 && inside > 0, f.Count + " of " + inside);
			}
			One aged = made.All.Where(o => o.Drive == 'C' && !o.Folder && o.Path.StartsWith("C:\\Work\\", StringComparison.Ordinal) && !o.Path.StartsWith(sub.Path, StringComparison.Ordinal)).MinBy(o => o.When)!;
			sizes[('C', aged.Rec)] = new SeekVolume.Seen { Size = 7, When = SeekVolume.Seconds(Now.AddHours(1.0)) };
			Step("an old one is written, and the newest come first", "", SeekSort.Best, ('C', aged.Rec, aged.Parent, aged.Name, written, 0x20));
			(char, uint, uint, string, uint, uint)[] lot = Enumerable.Range(0, 500).Select(i => ('C', free + 30000 + (uint)i, folder.Rec, "crowd " + i + ".tmp", made_ | written, 0x20u)).ToArray();
			for (int i = 0; i < lot.Length; i++)
			{
				sizes[('C', lot[i].Item2)] = new SeekVolume.Seen { Size = 1000 + i * 7919 % 500, When = SeekVolume.Seconds(Now) };
			}
			Step("more new ones than are asked about at once, by size", "crowd", SeekSort.Size, lot);
			Step("the same written again, and only the large ones", "size:>1200 crowd", SeekSort.Name, lot.Select(x => (x.Item1, x.Item2, x.Item3, x.Item4, written, x.Item6)).ToArray());
			Step("names that are there twice", "dupe: fresh", SeekSort.Name, ('D', free + 7, folder.Rec, "fresh two.txt", made_, 0x20), ('C', free + 7, folder.Rec, "Fresh two.txt", made_, 0x20));
			Step("its number is used again", "fresh", SeekSort.Name, ('D', gone.Rec, Volume.Root, "fresh one.txt", made_, 0x20));
			t.Check("the list that is shown stays right while files come and go", wrong.Count == 0, string.Join("; ", wrong.Take(4)));
			SeekBase.News none = b.Look();
			t.Check("nothing new: nothing to do", !none.Any);
			// very many at once
			told.Clear();
			for (uint i = 0; i < 20000; i++)
			{
				told.Add(('C', free + 100 + i, folder.Rec, "flood " + i + ".tmp", made_ | written, 0x20));
			}
			Stopwatch w = Stopwatch.StartNew();
			SeekBase.News flood = b.Look();
			told.Clear();
			double ms = w.Elapsed.TotalMilliseconds;
			using SeekFound many = Find(b, "flood", SeekSort.Name);
			t.Check("20 000 new files", many.Count == 20000 && flood.Came.Count == 20000, $"{ms:0} ms");
		}
		finally
		{
			SeekBase.QaJournal = null;
			SeekBase.QaSeen = null;
			b.Dispose();
		}
	}

	// ----- a million

	internal static double Best(int times, Action what)
	{
		double best = double.MaxValue;
		for (int i = 0; i < times; i++)
		{
			Stopwatch w = Stopwatch.StartNew();
			what();
			best = Math.Min(best, w.Elapsed.TotalMilliseconds);
		}
		return best;
	}

	private static void Speed(AppsDiagnostics.Test t, Made made)
	{
		long held = SeekRoom.Held;
		Stopwatch w = Stopwatch.StartNew();
		SeekBase b = SeekBase.Open(made.Folder, new[] { 'C', 'D' });
		t.Note($"a million names open in {w.Elapsed.TotalMilliseconds:0.0} ms");
		Patterns(t, b);
		Times(t, b, new[] { "report", "e", "", "report final", "img_1", "report|invoice", "\"garden house\"", "regex:^img_\\d+\\.jpg$", "regex:\\d{5}x?$", "ext:jpg;png", "size:>10mb", "changed:week", "windows\\", "in:\"C:\\Program Files\" .dll", "dupe:", "empty:", "!e", "*plan*" });
		b.Dispose();
		t.Check("no memory is left", SeekRoom.Held == held, SeekRoom.Held - held + " bytes");
		Back(t, made);
	}

	// Patterns with the kind that takes each letter once, and as they were before.
	private static void Patterns(AppsDiagnostics.Test t, SeekBase b)
	{
		foreach (string text in new[] { "regex:^img_\\d+\\.jpg$", "regex:\\d{5}x?$", "regex:(report|invoice).*\\d", "regex:[a-z]+_[a-z]+" })
		{
			double[] ms = new double[2];
			for (int k = 0; k < 2; k++)
			{
				SeekQuery.QaUsual = k == 1;
				ms[k] = Best(3, () =>
				{
					using SeekQuery q = SeekQuery.Of(text);
					using SeekFound f = SeekSearch.Find(b, q, CancellationToken.None)!;
				});
			}
			SeekQuery.QaUsual = false;
			t.Note($"[{text}] {ms[0]:0.0} ms, the usual kind {ms[1]:0.0} ms");
		}
	}

	private static void Times(AppsDiagnostics.Test t, SeekBase b, string[] texts)
	{
		foreach (string text in texts)
		{
			int count = 0;
			double find = Best(4, () =>
			{
				using SeekQuery q = SeekQuery.Of(text);
				using SeekFound f = SeekSearch.Find(b, q, CancellationToken.None)!;
				count = f.Count;
			});
			StringBuilder s = new StringBuilder($"[{text}] {count} hits in {find:0.0} ms");
			s.Append(text is "report" or "e" or "" ? " (Best: found and sorted)" : "");
			if (text is "report" or "e" or "" or "dupe:")
			{
				foreach ((SeekSort sort, bool down) in new[] { (SeekSort.Best, false), (SeekSort.Name, false), (SeekSort.Size, true) })
				{
					using SeekQuery q = SeekQuery.Of(text);
					SeekFound? f = null;
					double judged = Best(3, () => { f?.Dispose(); f = SeekSearch.Find(b, q, CancellationToken.None, sort == SeekSort.Best)!; }), first = Best(3, () => SeekSearch.Top(b, q, f!, sort, down));
					s.Append($", first rows by {sort} {judged:0.0} + {first:0.0}");
					if (sort == SeekSort.Name)
					{
						s.Append($", counted {Best(3, () => SeekSearch.Count(b, f!, CancellationToken.None)):0.0}");
					}
					f!.Dispose();
				}
				s.Append("\n      ");
				foreach (SeekSort sort in Enum.GetValues<SeekSort>())
				{
					using SeekQuery q = SeekQuery.Of(text);
					double least = double.MaxValue;
					for (int i = 0; i < 3; i++)
					{
						Stopwatch both = Stopwatch.StartNew();
						SeekFound f = SeekSearch.Find(b, q, CancellationToken.None, sort == SeekSort.Best)!;
						if (q.Dupe)
						{
							Stopwatch d = Stopwatch.StartNew();
							f = SeekSearch.Dupes(b, f);
							if (i == 2 && sort == 0)
							{
								s.Append($", {f.Count} double in {d.Elapsed.TotalMilliseconds:0.0}");
							}
						}
						Stopwatch w = Stopwatch.StartNew();
						f = SeekSearch.Sorted(b, q, f, sort);
						least = Math.Min(least, (sort == SeekSort.Best ? both : w).Elapsed.TotalMilliseconds);
						f.Dispose();
					}
					s.Append($", {sort} {least:0.0}");
				}
				SeekFound all = Find(b, text, SeekSort.Name);
				s.Append($", counted in {Best(3, () => SeekSearch.Count(b, all, CancellationToken.None)):0.0}");
				all.Dispose();
			}
			t.Note(s.ToString());
		}
	}

	// ----- the drives of this PC, read only

	private static void Real(AppsDiagnostics.Test t)
	{
		string folder = Path.Combine(t.Out, "lists");
		// (one drive, once: two files written and deleted again. With "all": every drive, twice)
		bool every = t.More.Contains("all");
		char[] letters = every ? FileNames.Letters() : FileNames.Letters().Take(1).ToArray();
		string asked = new string(letters.Select(char.ToLowerInvariant).ToArray());
		try
		{
			foreach (string how in every ? new[] { "the first time", "the next time" } : new[] { "the first time" })
			{
				Stopwatch w = Stopwatch.StartNew();
				using Process me = Process.GetCurrentProcess();
				TimeSpan cpu = me.TotalProcessorTime;
				FileNamesHelper.QaSaid = s =>
				{
					me.Refresh();
					t.Note($"  {s} (processor {(me.TotalProcessorTime - cpu).TotalMilliseconds:0} ms so far)");
				};
				FileNamesHelper.Run(new[] { FileNamesHelper.Switch, folder, asked });
				me.Refresh();
				t.Note($"the helper's work, {how}: {w.ElapsedMilliseconds} ms for {letters.Length} drives, {(me.TotalProcessorTime - cpu).TotalMilliseconds:0} ms of the processor");
			}
			foreach (char c in letters)
			{
				string names = NamesFile.Latest(folder, c)!;
				long a = new FileInfo(names).Length, b2 = File.Exists(SeekFacts.PathFor(names)) ? new FileInfo(SeekFacts.PathFor(names)).Length : 0L;
				t.Note($"{c}: names {a / 1048576.0:0.0} MB, sizes and dates {b2 / 1048576.0:0.0} MB");
			}
			t.Check("one list and one file of facts for each drive", Directory.GetFiles(folder).Length == letters.Length * 2, Directory.GetFiles(folder).Length + " files");
			long held = SeekRoom.Held;
			Stopwatch o = Stopwatch.StartNew();
			SeekBase b = SeekBase.Open(folder, letters);
			t.Note($"{b.Total} files open in {o.Elapsed.TotalMilliseconds:0.0} ms");
			o.Restart();
			SeekBase.News news = b.Look();
			t.Note($"the journals: {o.Elapsed.TotalMilliseconds:0.0} ms, {news.Came.Count} new, {news.Gone.Count} gone, {news.Written.Count} written");
			o.Restart();
			b.Look();
			t.Note($"and again: {o.Elapsed.TotalMilliseconds:0.00} ms");
			Times(t, b, new[] { "report", "e", "", "config", "a", "report|invoice", "ext:jpg;png", "size:>100mb", "changed:week", "windows\\", "dupe:", "regex:^img_\\d+" });
			b.Dispose();
			t.Check("no memory is left", SeekRoom.Held == held);
			Weight(t, folder, letters, "the drives of this PC");
		}
		finally
		{
			foreach (string f in Directory.Exists(folder) ? Directory.GetFiles(folder) : Array.Empty<string>())
			{
				File.Delete(f);
			}
		}
	}
}
