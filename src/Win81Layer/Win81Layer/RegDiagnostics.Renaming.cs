#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Win81Layer;

// Another name for a key: a copy is made and compared, and the old key taken away. Cut off at every point there is, refused, cancelled,
// met by another program. All of it with a few dozen keys below the key of the test, and one file, the journal.
internal static partial class RegDiagnostics
{
	// A run that was stopped leaves its key behind. Only names that no one else gives, and only old ones: another run may be at work.
	private static void Leftovers(AppsDiagnostics.Test t)
	{
		List<string> old = new List<string>();
		foreach (string place in new[] { @"HKEY_CURRENT_USER\Software", @"HKEY_CURRENT_USER\Software\Classes" })
		{
			old.AddRange(RegKeys.Names(place, out _).Where(n => Regex.IsMatch(n, "^Win81Layer-RegTest-[0-9a-f]{10}$")).Select(n => place + "\\" + n).Where(p => RegKeys.Info(p).Written is DateTime w && w != default && w < DateTime.Now.AddHours(-1.0)));
		}
		old.ForEach(Away);
		t.Check("what runs that were stopped have left is taken away", old.TrueForAll(p => !RegKeys.Exists(p)), old.Count == 0 ? "nothing was there" : string.Join(", ", old.Select(RegKeys.NameOf)));
	}

	// A key of the test, also when it was left with rights that let nobody delete it.
	private static void Away(string path)
	{
		if (RegKeys.Delete(path) == 0)
		{
			return;
		}
		void Open(string p)
		{
			try { Rights(p, "D:P(A;CI;KA;;;WD)"); } catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or NullReferenceException) { }
			RegKeys.Names(p, out _).ForEach(n => Open(p + "\\" + n));
		}
		Open(path);
		RegKeys.Delete(path);
	}

	// 13 keys: values of every kind, a class, one that goes with Windows, one with rights of its own, one that is closed to the key above.
	private static void Dozen(string path)
	{
		Away(path);
		List<RegVal> stock = Strange();
		int n = 0;
		foreach (string k in new[] { "", "\\a", "\\a\\1", "\\a\\2", "\\a\\2\\deep", "\\b", "\\b\\1", "\\own", "\\own\\below", "\\shut", "\\shut\\below" })
		{
			RegKeys.Create(path + k, k == "\\b" ? "a class" : "");
			foreach (RegVal v in stock.Skip(n++ * 3).Take(4))
			{
				RegKeys.Set(path + k, v);
			}
		}
		RegKeys.Create(path + "\\passing", "", passing: true);
		RegKeys.Create(path + "\\passing\\below", "");
		RegKeys.Set(path + "\\passing", RegVal.Of("v", 1u));
		Rights(path + "\\own", "D:(A;CI;KR;;;BG)");
		Rights(path + "\\shut", "D:P(A;CI;KA;;;WD)(A;CI;KR;;;BG)");
	}

	// Who may do what with the keys whose rights come from above or are their own, without the marks that say where an entry came from.
	private static string Held(string path) => string.Join(" ", new[] { "", "\\own", "\\own\\below", "\\shut", "\\shut\\below" }.Select(k => Rights(path + k).Replace("ID;", ";").Replace("D:AI", "D:").Replace("D:PAI", "D:P")));

	private static RegBranch Now(string path) => RegKeys.Branch(path, new List<string>(), out _) ?? new RegBranch("not there");

	// What is not the same, for the one who reads the result.
	private static string Differs(RegBranch a, RegBranch b, string at = "")
	{
		static string Hex(byte[]? g) => g == null ? "none" : Convert.ToHexString(g, 0, Math.Min(g.Length, 160));
		string own = a.Class != b.Class ? "class " + a.Class + " is " + b.Class : a.Volatile != b.Volatile ? "goes with Windows: " + a.Volatile + " is " + b.Volatile
			: !RegKeys.SameRights(b.Guard, a.Guard) ? "rights " + Hex(a.Guard) + " is " + Hex(b.Guard) : !RegBranch.Same(a, b) ? "values or keys" : "";
		return string.Concat(a.Subs.Where(s => b.Sub(s.Name) != null).Select(s => Differs(s, b.Sub(s.Name)!, at + "\\" + s.Name)).Prepend(own.Length > 0 ? " [" + at + ": " + own + "]" : ""));
	}

	// Does something and lets it break off at one tick: as when the program ends there, nothing more is done and nothing more is written.
	private static bool CutAt(int tick, Action work)
	{
		int n = 0;
		RegGoing.QaTick = g =>
		{
			if (g.Word != "Reading" && ++n == tick)
			{
				throw new InvalidOperationException("the test ends it here");
			}
		};
		try
		{
			work();
		}
		finally
		{
			RegGoing.QaTick = null;
		}
		return n >= tick;
	}

	private static void Renaming(AppsDiagnostics.Test t)
	{
		string at = _top + @"\renaming", a = at + "\\First name", b = at + "\\second", folder = RegJournal.Folder, log = Path.Combine(folder, "changes.log");
		RegKeys.Create(at);
		bool keeps;   // (see the names of values in Windows())
		using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(at.Substring(at.IndexOf('\\') + 1)))
		{
			k.CreateSubKey("Layers").Dispose();
			k.DeleteSubKey("Layers");
			k.CreateSubKey("LAYERS").Dispose();
			keeps = k.GetSubKeyNames()[0] == "Layers";
			k.DeleteSubKey("LAYERS");
		}
		string[] Names() => RegKeys.Names(at, out _).ToArray();
		bool Only(string path) => Names() is { Length: 1 } n && (n[0] == RegKeys.NameOf(path) || keeps && n[0].Equals(RegKeys.NameOf(path), StringComparison.OrdinalIgnoreCase));
		RegJournal Anew() => new RegJournal(folder);

		// all of it, there and back
		Dozen(a);
		RegBranch first = Now(a);
		string closed = Rights(a + "\\shut"), handed = Rights(a + "\\own\\below");
		Stopwatch sw = Stopwatch.StartNew();
		RegGoing going = new RegGoing();
		string? e = RegJournal.Now.Do("rename all", new[] { RegStep.Renamed(a, "second") }, going);
		double took = sw.Elapsed.TotalMilliseconds;
		bool made = Only(b) && RegBranch.Same(Now(b), first, all: true) && Rights(b + "\\shut") == closed && Rights(b + "\\own\\below") == handed;
		RegJournal.Answer back = Anew().Undo();
		bool undone = back is { Error: null, Conflict: null } && Only(a) && RegBranch.Same(Now(a), first, all: true) && Rights(a + "\\shut") == closed;
		RegJournal.Answer again = Anew().Redo();
		t.Check("a key gets another name with everything in it: values, classes, rights, what goes with Windows", first.Size().Keys == 12 && e == null && made && undone && again is { Error: null, Conflict: null } && Only(b) && RegBranch.Same(Now(b), first, all: true) && Anew().Cut == null, took.ToString("0.0") + " ms for 13 keys " + e + back.Error + again.Error + " " + string.Join(", ", Names()));
		t.Check("how far it is can be seen", going is { Done: 13, Of: 13, Late: true } && !going.Cancel(), going.Done + " of " + going.Of);
		RegBranch other = Now(b), twin = Now(b);
		twin.Sub("shut")!.Guard = null;
		RegBranch lasting = Now(b);
		lasting.Sub("passing")!.Volatile = false;
		RegBranch word = Now(b);
		word.Sub("b")!.Class = "another";
		t.Check("the comparison sees rights, classes, and what goes with Windows", RegBranch.Same(other, first, all: true) && new[] { twin, lasting, word }.All(x => RegBranch.Same(x, first) && !RegBranch.Same(x, first, all: true)));
		Away(b);

		// only the size of the letters
		Dozen(a);
		e = RegJournal.Now.Do("rename letters", new[] { RegStep.Renamed(a, "FIRST NAME") });
		made = Only(at + "\\FIRST NAME") && RegBranch.Same(Now(a), first, all: true);
		back = Anew().Undo();
		t.Check("only the size of its letters", e == null && made && back is { Error: null, Conflict: null } && Only(a) && RegBranch.Same(Now(a), first, all: true) && Anew().Cut == null, (keeps ? "the registry of this process lies in layers and keeps the old letters " : "") + e + back.Error + " " + string.Join(", ", Names()));

		// what stands against it is said before anything is changed or written down
		RegKeys.Create(at + "\\other");
		List<string> bad = new List<string>();
		void No(string why, string name, string says)
		{
			long had = new FileInfo(log).Length;
			RegBranch all = Now(at);
			string? no = RegJournal.Now.Do("refused", new[] { RegStep.Renamed(a, name) });
			if (no == null || !no.Contains(says, StringComparison.OrdinalIgnoreCase) || new FileInfo(log).Length != had || !RegBranch.Same(Now(at), all, all: true))
			{
				bad.Add(why + ": " + no);
			}
		}
		No("there is one", "other", "already");
		No("no name", "", "cannot be empty");
		No("a stroke", "x\\y", "cannot have a \\");
		No("a zero", "x\0y", "does not take this name");
		No("too long", new string('x', 256), "255 letters");
		RegKeys.Set(a + "\\b\\1", new RegVal("link", RegVal.Link, U(@"\Registry\Machine\Nothing")));
		No("a link", "new", "is a link");
		RegKeys.Unset(a + "\\b\\1", "link");
		Rights(a + "\\a\\1", "D:P(A;;SDRCWD;;;WD)");
		No("one that cannot be read", "new", "cannot be read with your rights");
		Rights(a + "\\a\\1", "D:P(A;;CCDCLCSWRPSDWD;;;WD)(A;;SDWD;;;OW)");
		No("rights that are not told", "new", "may do what with");
		RegKeys.Delete(a + "\\a\\1");
		RegKeys.Create(a + "\\a\\1");
		Rights(a + "\\a\\1", "D:P(A;;KR;;;WD)");
		No("one that Windows does not let go", "new", RegKeys.Why(RegKeys.Denied));
		Rights(a + "\\a\\1", "D:P(A;CI;KA;;;WD)");
		(int, long) most = RegMove.Most;
		RegMove.Most = (12, 1L << 40);
		No("too much", "new", "too much to be copied");
		RegMove.Most = most;
		t.Check("what cannot be copied or put back is refused before anything is changed", bad.Count == 0, string.Join("; ", bad));
		string longest = new string('l', 255);
		e = RegJournal.Now.Do("longest", new[] { RegStep.Renamed(a, longest) });
		made = RegKeys.Exists(at + "\\" + longest) && !RegKeys.Exists(a);
		RegJournal.Now.Undo();
		t.Check("255 letters are a name", e == null && made && RegKeys.Exists(a), e ?? "");
		Away(at + "\\other");

		// a large one is asked about, and nothing is done until then
		(int, long) much = RegMove.Much;
		RegMove.Much = (12, 1L << 40);
		RegGoing asks = new RegGoing();
		RegJournal.Now.Do("large", new[] { RegStep.Renamed(a, "second") }, asks);
		bool asked = asks.Large is (12, > 0L) && Only(a);
		e = RegJournal.Now.Do("large", new[] { RegStep.Renamed(a, "second") }, new RegGoing { Agreed = true });
		RegMove.Much = much;
		t.Check("a large one is a question first", asked && e == null && Only(b), e ?? "");
		Away(b);

		Halves(t, at, a, b, first, Only);
		Cuts(t, at, a, b, Only);
		Away(at);
	}

	// Cancelled, refused half way, met by another program: everything is as before.
	private static void Halves(AppsDiagnostics.Test t, string at, string a, string b, RegBranch first, Func<string, bool> only)
	{
		RegJournal j = RegJournal.Now;
		string? During(string word, int n, Action<RegGoing> act, out RegGoing going)
		{
			going = new RegGoing();
			RegGoing.QaTick = g =>
			{
				if (g.Word == word && g.Done == n)
				{
					act(g);
				}
			};
			try
			{
				return j.Do("half way", new[] { RegStep.Renamed(a, "second") }, going);
			}
			finally
			{
				RegGoing.QaTick = null;
			}
		}
		int had = j.All.Count;
		Dozen(a);
		List<string> bad = new List<string>();
		foreach ((string word, int n) in new[] { ("Reading", 4), ("Copying", 7), ("Comparing", 20) })
		{
			string? no = During(word, n, g => g.Cancel(), out RegGoing going);
			if (no != RegMove.Cancelled || !only(a) || !RegBranch.Same(Now(a), first, all: true) || j.All.Count != had || going.Late)
			{
				bad.Add(word + ": " + no);
			}
		}
		bool? late = null;
		string? done = During("Taking the old key away", 2, g => late = g.Cancel(), out _);
		t.Check("cancelled before the old key begins to go: everything is as before; afterwards it is too late", bad.Count == 0 && done == null && late == false && only(b) && RegBranch.Same(Now(b), first, all: true), string.Join("; ", bad) + done);
		Away(b);

		// (another program writes into the key while it is copied)
		Dozen(a);
		string? met = During("Comparing", 3, _ => RegKeys.Set(a + "\\b", RegVal.Of("from outside", 7u)), out _);
		bool kept = only(a) && RegKeys.Value(a + "\\b", "from outside", out _) != null;
		RegKeys.Unset(a + "\\b", "from outside");
		t.Check("what another program writes meanwhile is not lost", met?.Contains("Another program") == true && kept && RegBranch.Same(Now(a), first, all: true), met ?? "");

		// (and makes a key in it while it is being taken away: Windows refuses the last step, when everything else has gone)
		string? half = During("Taking the old key away", 11, _ => RegKeys.Create(a + "\\made meanwhile"), out _);
		RegBranch now = Now(a);
		bool own = now.Subs.RemoveAll(s => s.Name == "made meanwhile") == 1;
		t.Check("when Windows refuses half way the old key is whole again, and the copy goes", half?.Contains("Another program") == true && own && only(a) && RegBranch.Same(now, first, all: true) && new RegJournal(RegJournal.Folder).Cut == null, half ?? "");

		// (two names in one change, as below HKEY_CLASSES_ROOT when both have the key: the second is taken by somebody else)
		Dozen(a);
		string c = at + "\\third", d = at + "\\fourth";
		RegKeys.Create(c + "\\below");
		RegGoing.QaTick = g =>
		{
			if (g.Word == "Comparing" && !RegKeys.Exists(d))
			{
				RegKeys.Create(d + "\\somebody's");
			}
		};
		string? two;
		try
		{
			two = j.Do("two names", new[] { RegStep.Renamed(a, "second"), RegStep.Renamed(c, "fourth") }, new RegGoing());
		}
		finally
		{
			RegGoing.QaTick = null;
		}
		t.Check("two names are given both or not at all, and a key that somebody makes meanwhile stays", two?.Contains("already") == true && RegBranch.Same(Now(a), first, all: true) && !RegKeys.Exists(b) && RegKeys.Exists(c + "\\below") && RegKeys.Exists(d + "\\somebody's") && j.All.Count == had + 1 && j.Cut == null, two ?? "");
		Away(c);
		Away(d);
	}

	// The program or the PC stops at some point, and the next start reads the journal and looks at the keys.
	private static void Cuts(AppsDiagnostics.Test t, string at, string a, string b, Func<string, bool> only)
	{
		// (a journal of its own: it is read anew hundreds of times)
		string folder = Path.Combine(t.Out, "names"), log = Path.Combine(folder, "changes.log");
		RegJournal Anew() => new RegJournal(folder);
		List<string> bad = new List<string>();
		int asked = 0, silent = 0;
		Stopwatch sw = Stopwatch.StartNew();
		foreach (bool letters in new[] { false, true })
		{
			string to = letters ? at + "\\FIRST NAME" : b;
			// (13 to copy, 26 to compare, 13 to take away; with a name in between twice that)
			foreach (int tick in letters ? new[] { 9, 41, 53, 61, 95, 104 } : new[] { 1, 9, 30, 46, 52 })
			{
				// (doing it at every point; undoing and doing again, which go the same way, at one in the copying and one in the taking away)
				for (int way = 0; way < (tick is 9 or 46 or 53 or 95 ? 3 : 1); way++)
				{
					foreach (bool back in new[] { false, true })
					{
						Away(at);
						Dozen(a);
						RegBranch before = Now(a);
						string held = Held(a);
						RegJournal j = Anew();
						string what = "cut " + letters + tick + way + back;
						bool cut;
						if (way == 0)
						{
							cut = CutAt(tick, () => j.Do(what, new[] { RegStep.Renamed(a, RegKeys.NameOf(to)) }, new RegGoing()));
						}
						else
						{
							j.Do(what, new[] { RegStep.Renamed(a, RegKeys.NameOf(to)) });
							if (way == 2)
							{
								j.Undo();
							}
							cut = CutAt(tick, () => _ = way == 1 ? j.Undo(going: new RegGoing()) : j.Redo(going: new RegGoing()));
						}
						RegJournal next = Anew();
						RegJournal.Moving? m = next.Cut;
						string? wrong = null;
						bool finished = m != null && !back;
						if (m != null)
						{
							asked++;
							wrong = (way == 2 ? next.Redo() : next.Undo()) is { Cut: not null } && next.All[^1].Cut ? null : "not said";
							wrong ??= next.Settle(m.Id, back) is { } x ? x.Error ?? x.Conflict : null;
						}
						else
						{
							silent++;
						}
						string now = (way == 1) == finished ? a : to;
						bool stands = (way == 1) != finished;   // whether the list has it as done
						foreach (RegJournal l in new[] { next, Anew() })
						{
							RegJournal.Change? c = l.All.Find(x => x.What == what);
							if (wrong == null && (!cut || l.Cut != null || !only(now) || Held(now) != held || !RegBranch.Same(Now(now), before, all: true) || (way == 0 && !finished ? c != null : c?.Done != stands)))
							{
								wrong = "cut " + cut + ", " + string.Join(", ", RegKeys.Names(at, out _)) + ", in the list " + c?.Done + Differs(before, Now(now)) + (Held(now) == held ? "" : " rights " + held + " are " + Held(now));
							}
						}
						// (and it goes on from there)
						if (wrong == null && way == 0 && finished && (next.Undo().Error != null || !only(a)))
						{
							wrong = "cannot be undone";
						}
						if (wrong != null)
						{
							bad.Add(what + ": " + wrong);
						}
					}
				}
			}
		}
		t.Check("cut off anywhere, at doing, undoing and doing again: finished or put back, and nothing is lost", bad.Count == 0 && asked > 35, asked + " questions, " + silent + " without one, " + sw.ElapsedMilliseconds + " ms " + bad.Count + " bad: " + string.Join("; ", bad.Take(4)));

		// everything was done, only the last words are missing in the journal
		Away(at);
		Dozen(a);
		RegBranch whole = Now(a);
		RegJournal one = Anew();
		one.Do("last word", new[] { RegStep.Renamed(a, "second") });
		byte[] all = File.ReadAllBytes(log);
		List<int> ends = new List<int>();
		for (int p = 0; p + 12 <= all.Length; p += 12 + BitConverter.ToInt32(all, p + 4))
		{
			ends.Add(p);
		}
		File.WriteAllBytes(log, all.AsSpan(0, ends[^2]).ToArray());   // (that the old key has gone, and that it is over)
		RegJournal less = Anew();
		t.Check("what was done is not asked about", less.Cut == null && less.Next.Undo == "last word" && only(b) && Anew().Cut == null);

		// the process that is at it is still there: it is not cut off
		Away(at);
		Dozen(a);
		CutAt(9, () => one.Do("at work", new[] { RegStep.Renamed(a, "second") }, new RegGoing()));
		RegJournal watch = Anew();
		long id = watch.All[^1].Id;
		bool quiet;
		using (Mutex sign = new Mutex(false, "Local\\AlchemyKeyName." + id))
		{
			quiet = watch.Cut == null && !watch.All[^1].Cut;
		}
		t.Check("another window that is at work is left alone", quiet && watch.Cut?.Id == id && watch.Settle(id, back: true).Error == null && only(a));

		// somebody has written into one of the keys since
		CutAt(46, () => one.Do("touched", new[] { RegStep.Renamed(a, "second") }, new RegGoing()));
		RegKeys.Set(a, RegVal.Of("since then", 5u));
		RegJournal meets = Anew();
		RegJournal.Moving? half = meets.Cut;
		RegJournal.Answer asks = meets.Settle(half?.Id ?? 0L, back: false);
		bool waits = asks.Conflict != null && RegKeys.Exists(a) && RegKeys.Exists(b);
		RegJournal.Answer anyway = meets.Settle(half?.Id ?? 0L, back: false, anyway: true);
		bool ended = only(b) && RegBranch.Same(Now(b), whole) && meets.Cut == null && Anew().Cut == null;
		meets.Undo();
		t.Check("what was written since is asked about, and can be brought back", waits && anyway is { Error: null, Conflict: null } && ended && RegText.Number(RegKeys.Value(a, "since then", out _) ?? RegVal.Of("", 0u)) == 5UL, asks.Error + anyway.Error + " " + waits + " " + ended);

		// what was written down cannot be read any more
		Away(at);
		Dozen(a);
		CutAt(46, () => one.Do("damaged", new[] { RegStep.Renamed(a, "second") }, new RegGoing()));
		RegJournal hurt = Anew();
		half = hurt.Cut;
		if (half != null)
		{
			half.Moves[0] = new RegMove(a, b, "", null, Path.Combine(t.Out, "no such file"));
		}
		RegJournal.Answer none = hurt.Settle(half?.Id ?? 0L, back: false);
		t.Check("without what was written down nothing is taken away", half != null && none.Error?.Contains("both keys stay") == true && RegKeys.Exists(a) && RegBranch.Same(Now(b), whole, all: true) && hurt.Cut == null && Anew().Cut == null, none.Error ?? "");

		// Windows writes the registry to the disk a little later than the journal is written: the power goes, and the keys are older
		static byte[] Over(long id) => RegPack.Bytes(w =>
		{
			w.Write((byte)8);
			w.Write(id);
			w.Write(DateTime.UtcNow.Ticks);
			w.Write(false);
		});
		try
		{
			Away(at);
			Dozen(a);
			CutAt(46, () => one.Do("behind", new[] { RegStep.Renamed(a, "second") }, new RegGoing()));
			RegLog file = new RegLog(log);
			file.Add(Over(Anew().All[^1].Id));
			bool same = Anew().Cut == null && RegKeys.Exists(a) && RegKeys.Exists(b);   // (as long as Windows runs there is nothing to fear)
			Thread.Sleep(30);
			RegJournal.QaStarted = DateTime.UtcNow;
			RegJournal behind = Anew();
			half = behind.Cut;
			RegJournal.Answer f = behind.Settle(half?.Id ?? 0L, back: false);
			t.Check("keys that are behind the journal after the power went are seen", same && half != null && f.Error == null && only(b) && RegBranch.Same(Now(b), whole, all: true) && Anew().Cut == null, f.Error ?? "");

			// (all of it was lost on the way to the disk: the old key is there as ever, and the list says so)
			RegJournal.QaStarted = null;
			one.Do("lost", new[] { RegStep.Renamed(b, "First name") });
			id = Anew().All[^1].Id;
			Away(at);
			Dozen(b);
			Thread.Sleep(30);
			file.Add(Over(id));
			Thread.Sleep(30);
			RegJournal.QaStarted = DateTime.UtcNow;
			RegJournal lost = Anew();
			t.Check("a new name that never reached the disk is not in the list", lost.Cut == null && !lost.All.Exists(c => c.Id == id) && only(b) && !Anew().All.Exists(c => c.Id == id));

			// (a program makes its key again under the old name: that is its own)
			RegJournal.QaStarted = null;
			one.Do("made again", new[] { RegStep.Renamed(b, "First name") });
			Thread.Sleep(30);
			RegKeys.Create(b);
			Thread.Sleep(30);
			RegJournal.QaStarted = DateTime.UtcNow;
			RegJournal made = Anew();
			t.Check("a key that a program has made again under the old name is no rest", made.Cut == null && RegKeys.Exists(a) && RegKeys.Exists(b) && made.Next.Undo == "made again");
		}
		finally
		{
			RegJournal.QaStarted = null;
		}
		Away(at);
	}

	private static void RenamingWindow(AppsDiagnostics.Test t)
	{
		string at = _top + @"\renaming window", a = at + "\\First name", b = at + "\\second";
		Dozen(a);
		RegBranch before = Now(a);
		RegWindow Open(string path)
		{
			RegWindow x = t.Show(new RegWindow(path, StyleKind.Mac, true), 1080.0, 700.0);
			t.Until(() => x.QaLoaded && x.QaTree.Find(path) != null);
			return x;
		}
		RegWindow w = Open(a);
		using ManualResetEventSlim hold = new ManualResetEventSlim();
		void Held(string word, int n) => RegGoing.QaTick = g =>
		{
			if (g.Word == word && g.Done == n)
			{
				hold.Wait(8000);
			}
		};
		try
		{
			Held("Copying", 5);
			w.RenameKey("second");
			bool shown = t.Until(() => w.QaGoing == "Copying: 5 of 13 keys");
			string card = w.QaGoing;
			_shots.Add(w, "new name");
			w.QaCancel();
			hold.Set();
			t.Check("the window says how far a new name is, and can cancel it", shown && t.Until(() => w.QaCard == "Nothing was changed. " + RegMove.Cancelled) && w.QaGoing == "" && w.At == a && !RegKeys.Exists(b) && RegBranch.Same(Now(a), before, all: true), card + " " + w.QaCard);

			hold.Reset();
			Held("Taking the old key away", 3);
			w.RenameKey("second");
			t.Until(() => w.QaGoing.StartsWith("Taking", StringComparison.Ordinal));
			w.Close();
			bool stays = !w.IsOver && w.QaCard.Contains("closes when that is done");
			hold.Set();
			t.Check("it does not close in the middle of it", stays && t.Until(() => w.IsOver) && RegKeys.Exists(b) && !RegKeys.Exists(a) && RegBranch.Same(Now(b), before, all: true), w.QaCard);
		}
		finally
		{
			hold.Set();
			RegGoing.QaTick = null;
		}

		// cut off: the next window says so
		CutAt(9, () => RegJournal.Now.Do("cut for a window", new[] { RegStep.Renamed(b, "First name") }, new RegGoing()));
		w = Open(b);
		bool says = t.Until(() => w.QaCard.Contains("was cut off half way"));
		string question = w.QaCard;
		w.Show("changes");
		t.Rest(120);
		_shots.Add(w, "cut off");
		w.QaAnswer("Finish it");
		t.Check("the next window asks about what was cut off, and finishes it", says && t.Until(() => w.QaCard.StartsWith("Finished", StringComparison.Ordinal)) && RegKeys.Exists(a) && !RegKeys.Exists(b) && RegBranch.Same(Now(a), before, all: true) && t.Until(() => w.At == a), question + " / " + w.QaCard);

		// a large one
		(int, long) much = RegMove.Much;
		try
		{
			RegMove.Much = (12, 1L << 40);
			w.RenameKey("second");
			bool asks = t.Until(() => w.QaCard.Contains("do not follow to the new name")) && RegKeys.Exists(a) && !RegKeys.Exists(b);
			question = w.QaCard;
			w.QaAnswer("Rename it");
			t.Check("a large key is a question in the window", asks && t.Until(() => w.At == b) && RegKeys.Exists(b) && !RegKeys.Exists(a), question);
		}
		finally
		{
			RegMove.Much = much;
		}
		w.RenameKey("x\\y");
		bool no = w.QaCard.Contains("cannot have a \\");
		w.RenameKey(new string('x', 256));
		t.Check("a name that is none is refused at once", no && w.QaCard.Contains("255"));
		w.Close();
		Away(at);
	}
}
