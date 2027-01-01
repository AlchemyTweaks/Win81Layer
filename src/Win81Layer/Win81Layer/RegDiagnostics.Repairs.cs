#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

namespace Win81Layer;

// What a review of the finished program found. Each of these went wrong before it was repaired, the worst first.
internal static partial class RegDiagnostics
{
	private const string Shut = "D:P(A;CI;KR;;;WD)", Free = "D:P(A;CI;KA;;;WD)";

	private static void Repairs(AppsDiagnostics.Test t)
	{
		Halves(t);
		Writing(t);
		Returning(t);
		Nowhere(t);
		SignedOut(t);
		Marks(t);
		Persons(t);
		Typed(t);
		Closing(t);
	}

	private static RegBranch Seen(string path) => RegKeys.Branch(path, new List<string>(), out _)!;

	private static RegVal One(string name, uint n) => RegVal.Of(name, n);

	private static void Put(string path, params RegVal[] values)
	{
		RegKeys.Create(path);
		foreach (RegVal v in values)
		{
			RegKeys.Set(path, v);
		}
	}

	private static bool Number(string path, string name, uint n) => RegKeys.Value(path, name, out _) is RegVal v && RegText.Number(v) == n;

	private static void Halves(AppsDiagnostics.Test t)
	{
		RegJournal j = RegJournal.Now;
		string at = _top + @"\halves", vendor = at + "\\vendor", data = vendor + "\\data", fresh = at + "\\fresh", torn = at + "\\torn";
		bool Known(string what) => new RegJournal(RegJournal.Folder).All.Exists(c => c.What == what);
		try
		{
			// a program's key as it often is: only to be read, with one in it where the program writes
			Put(data + "\\deep", One("setting", 7u));
			Put(data, One("v", 1u));
			Put(vendor + "\\kept", One("v", 2u));
			Rights(data, Free);
			Rights(vendor + "\\kept", Shut);
			Rights(vendor, Shut);
			RegBranch before = Seen(vendor);
			string? no = j.Do("delete vendor", new[] { RegStep.Key(vendor, null) });
			t.Check("a key that may not go keeps what is below it", no?.Contains(RegKeys.Why(RegKeys.Denied)) == true && RegBranch.Same(Seen(vendor), before) && Number(data + "\\deep", "setting", 7u) && !Known("delete vendor"), no ?? "no word of it");

			// the question before it does not promise what Undo cannot do
			RegWindow q = t.Show(new RegWindow(data, StyleKind.Mac, true), 1080.0, 700.0);
			t.Until(() => q.QaLoaded && q.QaTree.Find(data) != null);
			q.DeleteKey();
			t.Until(() => q.QaCard.Contains("Delete the key"));
			string asks = q.QaCard;
			_shots.Add(q, "not to be made again");
			Rights(vendor, Free);
			q.DeleteKey();
			t.Check("before a key is deleted it is said when it could not be made again", asks.Contains("with your rights Undo does not bring it back") && t.Until(() => q.QaCard.Contains("Undo brings it back.")), asks);
			q.Close();

			no = j.Do("import over vendor", RegJournal.Plan(RegFile.Parse("Windows Registry Editor Version 5.00\n\n[-" + vendor + "]\n\n[" + vendor + "]\n\"a\"=\"1\"\n").Wishes));
			t.Check("nor is it lost when a file takes the key away and makes it again", no?.Contains("kept") == true && RegBranch.Same(Seen(vendor), before) && !Known("import over vendor"), no ?? "no word of it");

			// the same with a key that was made here
			RegBranch made = new RegBranch("fresh");
			made.Subs.Add(new RegBranch("inner"));
			made.Subs[0].Values.Add(One("v", 3u));
			j.Do("new and open", new[] { RegStep.Key(fresh, made) });
			Rights(fresh + "\\inner", Free);
			Rights(fresh, Shut);
			RegJournal.Answer a = j.Undo();
			t.Check("nor when a new key is undone", a.Error?.Contains(RegKeys.Why(RegKeys.Denied)) == true && Number(fresh + "\\inner", "v", 3u) && j.Next.Undo == "new and open", a.Error ?? "no word of it");
			Rights(fresh, Free);
			j.Undo();

			// shut in the middle, so that neither the rest nor the way back is allowed
			Put(torn + "\\first", One("v", 4u));
			Put(torn, One("v", 5u));
			Rights(torn, Free);
			Rights(torn + "\\first", Free);   // (its own: what is shut above it does not reach it)
			before = Seen(torn);
			int looked = 0;
			RegKeys.QaNames = l =>
			{
				if (l.Contains("first") && ++looked == 2)
				{
					Rights(torn, Shut);
				}
			};
			RegGoing g = new RegGoing();
			no = j.Do("delete torn", new[] { RegStep.Key(torn, null) }, g);
			RegKeys.QaNames = null;
			bool lost = !RegKeys.Exists(torn + "\\first"), listed = new[] { j, new RegJournal(RegJournal.Folder) }.All(x => x.All[^1] is { What: "delete torn", Done: true } && x.Next.Undo == "delete torn");
			Rights(torn, Free);
			a = j.Undo();
			RegJournal.Answer forced = j.Undo(anyway: true);
			t.Check("what could be neither finished nor taken back stays in the list, and can be undone", lost && g.Half && no?.Contains("Undo brings back") == true && listed && a.Conflict != null && forced is { Error: null, Conflict: null } && RegBranch.Same(Seen(torn), before), lost + " " + g.Half + " " + listed + ": " + no + forced.Error);
			j.Undo();   // (the undo)

			// in the window: what is told does not begin with "nothing"
			RegKeys.Delete(torn);
			Put(torn + "\\first", One("v", 4u));
			Rights(torn, Free);
			Rights(torn + "\\first", Free);
			RegWindow w = t.Show(new RegWindow(torn, StyleKind.Mac, true), 1080.0, 700.0);
			t.Until(() => w.QaLoaded && w.QaTree.Find(torn) != null);
			w.DeleteKey();
			t.Until(() => w.QaCard.Contains("Delete the key"));
			string log = Path.Combine(RegJournal.Folder, "changes.log");
			long size = new FileInfo(log).Length;
			RegKeys.QaNames = l =>
			{
				// (the change is written down, so it has begun)
				if (l.Contains("first") && new FileInfo(log).Length > size)
				{
					RegKeys.QaNames = null;
					Rights(torn, Shut);
				}
			};
			w.QaAnswer("Delete");
			t.Until(() => w.QaCard.Contains(RegKeys.Why(RegKeys.Denied)));
			RegKeys.QaNames = null;
			string card = w.QaCard;
			_shots.Add(w, "half done");
			t.Check("and the window says so", card.Contains("Undo brings back") && !card.Contains("Nothing was changed") && RegKeys.Exists(torn) && !RegKeys.Exists(torn + "\\first"), card);
			w.Close();
			Rights(torn, Free);
			j.Undo(anyway: true);

			// and with what was done already, again: then the other way leads back
			made = new RegBranch("torn");
			made.Subs.Add(new RegBranch("first"));
			RegKeys.Delete(torn);
			j.Do("new torn", new[] { RegStep.Key(torn, made) });
			Rights(torn, Free);
			Rights(torn + "\\first", Free);
			looked = 0;
			RegKeys.QaNames = l =>
			{
				if (l.Contains("first") && ++looked == 2)
				{
					Rights(torn, Shut);
				}
			};
			a = j.Undo();
			RegKeys.QaNames = null;
			lost = RegKeys.Exists(torn) && !RegKeys.Exists(torn + "\\first");
			Rights(torn, Free);
			forced = j.Redo(anyway: true);
			t.Check("an undo that was cut off so is brought back by redo", lost && a.Error?.Contains("Redo brings back") == true && forced is { Error: null, Conflict: null, Done: not null } && RegKeys.Exists(torn + "\\first"), lost + ": " + a.Error + forced.Error);
		}
		finally
		{
			RegKeys.QaNames = null;
			foreach (string k in new[] { vendor, vendor + "\\kept", data, fresh, torn }.Where(RegKeys.Exists))
			{
				Rights(k, Free);
			}
			Away(at);
		}
	}

	// A change that takes a key away and writes somewhere else too. The writing is refused, and then the key could not be made again.
	private static void Writing(AppsDiagnostics.Test t)
	{
		RegJournal j = RegJournal.Now;
		string at = _top + @"\writing", vendor = at + "\\vendor", data = vendor + "\\data", kept = vendor + "\\kept", fresh = vendor + "\\fresh";
		const string head = "Windows Registry Editor Version 5.00\n\n";
		bool Known(string what) => new RegJournal(RegJournal.Folder).All.Exists(c => c.What == what);
		string? Import(string what, string file) => j.Do(what, RegJournal.Plan(RegFile.Parse(head + file).Wishes));
		bool Denied(string? no) => no?.Contains(RegKeys.Why(RegKeys.Denied)) == true;
		try
		{
			Put(data + "\\deep", One("setting", 7u));
			Put(kept, One("v", 2u));
			Rights(data, Free);
			Rights(kept, Shut);
			Rights(vendor, Shut);
			RegBranch before = Seen(vendor);
			(string What, string File)[] files =
			{
				("a value above it", "[-" + data + "]\n\n[" + vendor + "]\n\"Reset\"=dword:00000001\n"),
				("a value beside it", "[-" + data + "]\n\n[" + kept + "]\n\"v\"=-\n"),
				("a new key", "[-" + data + "]\n\n[" + fresh + "\\one\\two]\n"),
				("the key above it anew", "[-" + vendor + "]\n\n[" + kept + "]\n\"v\"=dword:00000003\n")
			};
			List<string> bad = new List<string>();
			foreach ((string what, string file) in files)
			{
				string? no = Import(what, file);
				if (!Denied(no) || !RegBranch.Same(Seen(vendor), before) || Known(what))
				{
					bad.Add(what + ": " + (no ?? "no word of it"));
				}
			}
			t.Check("a file that takes a key away changes nothing when what it writes is refused", bad.Count == 0, files.Length + " tried " + string.Join("; ", bad));
			string? did = Import("only that", "[-" + data + "]\n\n[" + kept + "]\n\"v\"=dword:00000002\n");
			bool went = !RegKeys.Exists(data);
			RegJournal.Answer a = j.Undo();
			t.Check("what Windows allows is still done, and undone only as a whole", did == null && went && Denied(a.Error) && j.Next.Undo == "only that", did + a.Error);
			Rights(vendor, Free);
			a = j.Undo();
			t.Check("and with the rights for it", a is { Error: null, Conflict: null } && RegBranch.Same(Seen(vendor), before), a.Error ?? "");

			// a key can be made there, and only then it turns out that nothing can be written into it
			Rights(data, Free);
			Rights(vendor, "D:P(A;;KA;;;WD)(A;CIIO;KR;;;WD)");
			string? late = Import("found out late", "[-" + data + "]\n\n[" + fresh + "]\n\"x\"=dword:00000001\n");
			t.Check("keys go last: when something is refused all the same, they are still there", Denied(late) && Number(data + "\\deep", "setting", 7u), late ?? "no word of it");
			if (RegKeys.Exists(fresh))
			{
				Rights(fresh, Free);
			}
			Rights(vendor, Free);
			a = j.Next.Undo == "found out late" ? j.Undo(anyway: true) : a;
			t.Check("and the rest can be taken back", a.Error == null && RegBranch.Same(Seen(vendor), before), a.Error ?? "");

			// the same with undo and redo
			string own = at + "\\own", sub = own + "\\sub";
			Put(own, One("v", 1u));
			RegBranch made = new RegBranch("sub");
			made.Values.Add(One("x", 1u));
			j.Do("a value and a key", new[] { RegStep.Value(own, "v", One("v", 2u)), RegStep.Key(sub, made) });
			Rights(sub, Free);
			Rights(own, Shut);
			a = j.Undo();
			t.Check("an undo is not begun either", Denied(a.Error) && Number(sub, "x", 1u) && Number(own, "v", 2u) && j.Next.Undo == "a value and a key", a.Error ?? "no word of it");
			Rights(own, Free);
			a = j.Undo();
			bool back = a is { Error: null, Conflict: null } && !RegKeys.Exists(sub) && Number(own, "v", 1u);
			Rights(own, Shut);
			a = j.Redo();
			t.Check("nor a redo", back && Denied(a.Error) && !RegKeys.Exists(sub) && Number(own, "v", 1u) && j.Next.Redo == "a value and a key", back + " " + a.Error);
			Rights(own, Free);
		}
		finally
		{
			foreach (string k in new[] { vendor, kept, data, fresh, at + "\\own", at + "\\own\\sub" }.Where(RegKeys.Exists))
			{
				Rights(k, Free);
			}
			Away(at);
		}
	}

	// A key that got another name, and whose program has made the old one again.
	private static void Returning(AppsDiagnostics.Test t)
	{
		RegJournal j = RegJournal.Now;
		string at = _top + @"\returning", app = at + "\\App", old = at + "\\App.old";
		Put(app + "\\colours", One("back", 1u));
		Put(app, One("v", 1u));
		j.Do("an earlier change", new[] { RegStep.Value(at, "earlier", One("earlier", 1u)) });
		j.Do("rename App", new[] { RegStep.Renamed(app, "App.old") });
		long id = j.All[^1].Id;
		RegKeys.Set(old, One("later", 2u));
		RegBranch mine = Seen(old);
		Put(app + "\\new", One("v", 9u));
		RegBranch theirs = Seen(app);
		bool Back() => RegBranch.Same(Seen(app), mine) && !RegKeys.Exists(old);
		RegJournal.Answer asks = j.Undo(), did = j.Undo(anyway: true);
		t.Check("a new name is taken back although the program has made its key again", asks.Conflict != null && did is { Error: null, Conflict: null } && Back(), did.Error ?? "");
		bool kept = j.Undo() is { Error: null, Conflict: null } && RegBranch.Same(Seen(app), theirs) && RegBranch.Same(Seen(old), mine);
		t.Check("and what the program had written can be put back as the question says", kept);
		t.Check("then the change before it is the next", j.Next.Undo == "an earlier change", j.Next.Undo ?? "none");
		asks = j.PutBack(id);
		did = j.PutBack(id, anyway: true);
		t.Check("the same from the list of changes", asks.Conflict != null && did is { Error: null, Conflict: null } && Back(), did.Error ?? "");
		j.Undo();
		did = j.Redo(anyway: true);
		t.Check("and done again", did.Error == null && Back(), did.Error ?? "");
		Away(at);
	}

	// Values and keys whose place has gone since.
	private static void Nowhere(AppsDiagnostics.Test t)
	{
		RegJournal j = RegJournal.Now;
		string at = _top + @"\nowhere", tool = at + "\\Tool", inner = tool + "\\inner";
		Put(inner, One("x", 1u));
		Put(tool, One("v", 1u), One("w", 1u));
		j.Do("change A", new[] { RegStep.Value(at, "a", One("a", 1u)) });
		j.Do("change B", new[] { RegStep.Value(tool, "v", One("v", 2u)), RegStep.Value(tool, "w", null), RegStep.Value(inner, "x", One("x", 2u)), RegStep.Value(inner, "new", One("new", 1u)) });
		RegKeys.Delete(tool);   // (it is taken off this PC)
		RegJournal.Answer asks = j.Undo(), did = j.Undo(anyway: true);
		t.Check("an undo makes the key again in which the value was", asks.Conflict != null && did is { Error: null, Conflict: null } && Number(tool, "v", 1u) && Number(tool, "w", 1u) && Number(inner, "x", 1u) && RegKeys.Value(inner, "new", out _) == null, did.Error ?? "");
		bool away = j.Undo() is { Error: null, Conflict: null } && !RegKeys.Exists(tool);
		t.Check("that can be undone, and the change before it is reached", away && j.Undo() is { Error: null, Conflict: null, Done.What: "change A" }, j.Next.Undo ?? "none");

		Put(tool, One("v", 1u));
		j.Do("change A", new[] { RegStep.Value(at, "a", One("a", 1u)) });
		j.Do("a value goes", new[] { RegStep.Value(tool, "v", null) });
		RegKeys.Delete(tool);
		asks = j.Undo();
		did = j.Undo(anyway: true);
		t.Check("a deleted value whose key has gone is asked about, and comes back with it", asks is { Conflict: not null, Error: null } && did is { Error: null, Conflict: null } && Number(tool, "v", 1u), asks.Error + " " + did.Error);
		j.Undo();

		Put(tool, One("v", 1u));
		j.Do("rename Tool", new[] { RegStep.Renamed(tool, "Tool.old") });
		RegKeys.Delete(at + "\\Tool.old");
		asks = j.Undo();
		did = j.Undo(anyway: true);
		t.Check("a key that has gone is not asked about: it says so, and can be left out", asks is { Conflict: null, Lost: true, Error: not null, Done.What: "rename Tool" } && did is { Lost: true }, asks.ToString());
		if (asks.Done != null)
		{
			j.Skip(asks.Done.Id, back: true);
		}
		t.Check("then the change before it is the next, after a new start too", new[] { j, new RegJournal(RegJournal.Folder) }.All(x => x.Next is { Undo: "change A", Redo: null }), j.Next.ToString());

		// in the window
		Put(tool, One("v", 1u));
		j.Do("rename Tool again", new[] { RegStep.Renamed(tool, "Tool.old") });
		RegKeys.Delete(at + "\\Tool.old");
		Put(tool, One("v", 3u));   // (its program makes it again under the old name)
		RegWindow w = t.Show(new RegWindow(tool, StyleKind.Mac, true), 1080.0, 700.0);
		t.Until(() => w.QaLoaded && w.At == tool);
		w.QaUndo();
		bool told = t.Until(() => w.QaCard.Contains("Leave it out?"));
		string card = w.QaCard;
		_shots.Add(w, "left out");
		if (told)
		{
			w.QaAnswer("Leave it out");
		}
		bool left = told && t.Until(() => j.Next.Undo == "change A");
		t.Rest(80);
		t.Check("the window offers to leave it out, and stays where it is", left && w.At == tool, card + " " + w.At);
		w.Close();
		Away(at);
	}

	// Changes in the settings of somebody who is not signed in now. They are written into the journal as another window would do it, and nothing of
	// these people is touched.
	private static void SignedOut(AppsDiagnostics.Test t)
	{
		RegJournal j = RegJournal.Now;
		RegLog log = new RegLog(Path.Combine(RegJournal.Folder, "changes.log"));
		string at = _top + @"\signed out";
		Put(at, One("v", 1u));
		j.Do("an earlier one", new[] { RegStep.Value(at, "a", One("a", 1u)) });
		long earlier = j.All[^1].Id;
		j.Do("one that is there", new[] { RegStep.Value(at, "v", One("v", 2u)) });
		long there = j.All[^1].Id, id = there;
		using WindowsIdentity me = WindowsIdentity.GetCurrent();
		// (the guest: every PC has this account, and nobody signs in with it)
		string sid = me.User!.Value, guest = sid.Substring(0, sid.LastIndexOf('-')) + "-501", name = RegKeys.NameOf(ToolRun.NameOf(new SecurityIdentifier(guest)));
		string words = name == guest ? "the person they belong to is not signed in" : "because " + name + " is not signed in";
		const string nobody = "S-1-5-21-1-2-3-1001";
		RegBranch branch = new RegBranch("Example");
		RegJournal.Change Theirs(string what, RegStep s)
		{
			RegJournal.Change c = new RegJournal.Change { Id = ++id, When = DateTime.Now, What = what, Steps = { s } };
			log.Add(j.Pack(c));
			return c;
		}
		string key = @"HKEY_USERS\" + guest + @"\Software\Example";
		(string Says, RegStep Step)[] all =
		{
			(words, new RegStep { Act = RegAct.Value, Path = key, Name = "v", Was = One("v", 1u), Is = One("v", 2u) }),
			(words, new RegStep { Act = RegAct.Value, Path = key, Name = "new", Is = One("new", 1u) }),
			(words, new RegStep { Act = RegAct.Branch, Path = @"HKEY_USERS\" + guest + @"_Classes\.example", WasBranch = branch }),
			("the person they belong to is not signed in", new RegStep { Act = RegAct.Branch, Path = @"HKEY_USERS\" + nobody + @"\Software\Example", IsBranch = branch }),
			("is not there now", new RegStep { Act = RegAct.Value, Path = @"HKEY_USERS\Win81Layer not loaded\Example", Name = "v", Was = One("v", 1u), Is = One("v", 2u) })
		};
		List<RegJournal.Change> made = all.Select((a, i) => Theirs("theirs " + i, a.Step)).ToList();
		List<string> bad = new List<string>();
		System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
		for (int i = all.Length - 1; i >= 0; i--)
		{
			RegJournal.Answer one = j.Undo(), two = j.Undo(anyway: true), put = j.PutBack(made[i].Id, anyway: true);
			if (new[] { one, two, put }.Any(x => x is not { Away: true, Lost: false, Conflict: null, Error: string e } || !e.Contains(all[i].Says) || x.Done?.What != "theirs " + i) || j.Next.Undo != "theirs " + i)
			{
				bad.Add(one + " " + two + " " + put);
			}
			j.Skip(made[i].Id, back: true);
		}
		t.Check("nothing is undone in the settings of somebody who is not signed in, and it says so", bad.Count == 0, all.Length + " tried in " + sw.ElapsedMilliseconds + " ms, " + words + string.Join("; ", bad));
		bool Listed(RegJournal x) => x.Next is { Undo: "one that is there", Redo: null } && made.TrueForAll(m => x.All.Find(c => c.Id == m.Id) is { Done: true, PutBack: false });
		t.Check("what is left out stays in the list as done, after a new start too", new[] { j, new RegJournal(RegJournal.Folder) }.All(Listed), j.Next.ToString());
		j.Skip(there, back: true);
		RegJournal.Answer did = j.PutBack(there);
		t.Check("and can be put back from there when it is possible again", did.Error == null && Number(at, "v", 1u) && j.All.Find(c => c.Id == there) is { Done: true, PutBack: true }, did.Error ?? "");
		j.Undo();
		bool next = Number(at, "v", 2u) && j.Undo() is { Error: null, Done.What: "an earlier one" };
		j.Skip(earlier, back: false);
		t.Check("the same for what could be done again", next && new[] { j, new RegJournal(RegJournal.Folder) }.All(x => x.Next.Redo != "an earlier one" && x.All.Find(c => c.Id == earlier) is { Done: false }), j.Next.ToString());

		// a new name that was cut off there is not asked about either
		id = Math.Max(id, j.All[^1].Id) + 1L;
		log.Add(j.Pack(new RegJournal.Moving { Id = id, Moves = { new RegMove(key, key + " too", "", branch) } }));
		id--;
		Theirs("their name", new RegStep { Act = RegAct.Rename, Path = key, Name = "Example too" });
		t.Check("a name that was cut off there waits", j.Cut == null && j.All[^1].Cut && j.Undo().Away);
		j.Skip(id, back: true);

		// in the window
		j.Do("before it", new[] { RegStep.Value(at, "b", One("b", 1u)) });
		id = j.All[^1].Id;
		Theirs("Change \"Zoom\"", all[0].Step);
		RegWindow w = t.Show(new RegWindow(at, StyleKind.Mac, true), 1080.0, 700.0);
		t.Until(() => w.QaLoaded);
		w.QaUndo();
		bool told = t.Until(() => w.QaCard.Contains("Leave it out?"));
		string card = w.QaCard;
		_shots.Add(w, "not signed in");
		if (told)
		{
			w.QaAnswer("Leave it out");
		}
		t.Check("the window says it and goes on with the one before", told && card.Contains(words) && card.Contains("put back later") && !card.Contains("any more") && t.Until(() => j.Next.Undo == "before it") && w.At == at, card);
		w.Close();
		Away(at);
	}

	// ----- rights

	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern int RegSetKeySecurity(nint key, int what, byte[] to);

	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern int RegGetKeySecurity(nint key, int what, byte[] to, ref int size);

	private static int Secure(string path, int what, string sddl)
	{
		RawSecurityDescriptor d = new RawSecurityDescriptor(sddl);
		byte[] all = new byte[d.BinaryLength];
		d.GetBinaryForm(all, 0);
		all[3] |= 1;   // (that an entry came from above is only kept when it is asked for)
		int e = RegKeys.Open(path, 0x40000 | 0x80000, out nint key);
		if (e == 0)
		{
			e = RegSetKeySecurity(key, what, all);
			RegKeys.Close(key);
		}
		return e;
	}

	// How far Windows has to trust a program that may write into it, as bytes: "" when nothing is said.
	private static string MarkOf(string path)
	{
		if (RegKeys.Open(path, 0x20000, out nint key) != 0)
		{
			return "no key";
		}
		byte[] d = new byte[1024];
		int size = d.Length, e = RegGetKeySecurity(key, 16, d, ref size);
		RegKeys.Close(key);
		return e != 0 ? "error " + e : new RawSecurityDescriptor(d, 0).SystemAcl is { Count: > 0 } all ? string.Join(" ", all.Cast<GenericAce>().Select(a =>
		{
			byte[] b = new byte[a.BinaryLength];
			a.GetBinaryForm(b, 0);
			return Convert.ToHexString(b);
		})) : "";
	}

	private static void Marks(AppsDiagnostics.Test t)
	{
		RegJournal j = RegJournal.Now;
		string at = _top + @"\marks", low = at + "\\low", shop = at + "\\shop", own = shop + "\\made by me";
		RegKeys.Create(low);
		int e = Secure(low, 16, "S:(ML;CI;NW;;;LW)");
		Put(low + "\\inner", One("v", 1u));
		string[] keys = { low, low + "\\inner" }, had = keys.Select(MarkOf).ToArray();
		string plain = MarkOf(at);
		string? no = j.Do("delete low", new[] { RegStep.Key(low, null) });
		j.Undo();
		string[] has = keys.Select(MarkOf).ToArray();
		t.Check("programs of little trust may write again into a key that was deleted and brought back", e == 0 && no == null && plain == "" && had.All(m => m.StartsWith("11", StringComparison.Ordinal)) && had[0] != had[1] && has.SequenceEqual(had) && Number(low + "\\inner", "v", 1u), e + " " + no + ": " + string.Join(", ", had) + " is " + string.Join(", ", has));
		no = j.Do("rename low", new[] { RegStep.Renamed(low, "low too") });
		has = new[] { at + "\\low too", at + "\\low too\\inner" }.Select(MarkOf).ToArray();
		t.Check("and into one that got another name", no == null && has.SequenceEqual(had), no + " " + string.Join(", ", has));
		byte[] marked = RegKeys.Guarded(at + "\\low too", out _)!, bare = RegKeys.Guarded(at, out _)!;
		t.Check("the comparison sees the difference, but not with what an older journal holds", !RegKeys.SameRights(bare, marked) && RegKeys.SameRights(marked, marked) && RegKeys.SameRights(marked, null));

		// what goes to whoever makes a key: an administrator puts it back, and it is still the maker's
		using WindowsIdentity me = WindowsIdentity.GetCurrent();
		string who = me.User!.Value;
		RegKeys.Create(shop);
		Rights(shop, "D:P(A;CIIO;KA;;;CO)(A;CI;KA;;;BA)(A;CI;KA;;;SY)(A;CI;KR;;;WD)");
		Put(own, One("v", 1u));
		e = Secure(own, 5, "O:" + who + "G:" + who + "D:AI(A;ID;KA;;;" + who + ")(A;CIIOID;KA;;;CO)(A;CIID;KA;;;BA)(A;CIID;KA;;;SY)(A;CIID;KR;;;WD)");
		string Entries(string path) => Rights(path) is string r && r.IndexOf('(') is int from && from > 0 ? r.Substring(from) : "";
		string mine = Entries(own);
		no = j.Do("delete mine", new[] { RegStep.Key(own, null) });
		j.Undo();
		string now = Entries(own);
		t.Check("a key that somebody made stays that one's when another one brings it back", e == 0 && no == null && mine.Contains(who) && now == mine, e + " " + no + ": " + mine + " is " + now);
		no = j.Do("rename mine", new[] { RegStep.Renamed(own, "still mine") });
		now = Entries(shop + "\\still mine");
		t.Check("and when another one gives it a new name", no == null && now == mine, no + " " + now);
		Away(at);
	}

	// ----- another account

	private static void Persons(AppsDiagnostics.Test t)
	{
		const string who = "S-1-5-21-1-2-3-1001", hive = @"HKEY_USERS\" + who;
		string To(string text) => RegWindow.Theirs(text, who, p => p == hive + @"\Software\Classes\.own");
		(string, string)[] all =
		{
			(@"HKEY_CURRENT_USER\Software\Example", hive + @"\Software\Example"), ("HKCU", hive), (@"HKEY_LOCAL_MACHINE\SOFTWARE\Example", @"HKEY_LOCAL_MACHINE\SOFTWARE\Example"), (@"HKEY_CLASSES_ROOT\.txt", @"HKEY_CLASSES_ROOT\.txt"),
			(@"HKEY_CLASSES_ROOT\.own", hive + @"\Software\Classes\.own"), ("reg query \"HKEY_CURRENT_USER\\Software\\A b\" /v \"One more\"", "reg query \"" + hive + "\\Software\\A b\" /v \"One more\""), ("nothing at all", "nothing at all")
		};
		List<string> bad = all.Where(a => To(a.Item1) != a.Item2).Select(a => a.Item1 + " -> " + To(a.Item1)).ToList();
		t.Check("the window in another account shows the settings of the person at the screen", bad.Count == 0, string.Join("; ", bad));

		using WindowsIdentity me = WindowsIdentity.GetCurrent();
		const string place = @"\Control Panel\Mouse";
		RegWindow w = t.Show(new RegWindow(RegWindow.Theirs("HKEY_CURRENT_USER" + place, me.User!.Value, RegKeys.Exists), StyleKind.Mac, true), 1080.0, 700.0);
		t.Check("that hive is there while somebody is signed in", t.Until(() => w.At == @"HKEY_USERS\" + me.User.Value + place && w.QaLoaded), w.At);
		w.Close();
		try
		{
			RegWindow.QaFor = new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null);
			string name = RegKeys.NameOf(ToolRun.NameOf(RegWindow.QaFor));
			w = t.Show(new RegWindow("HKEY_CURRENT_USER" + place, StyleKind.Mac, true), 1080.0, 700.0);
			bool other = t.Until(() => w.QaLoaded && w.QaWarn.Contains("not of " + name + "."));
			string says = w.QaWarn;
			_shots.Add(w, "another account");
			w.Go(@"HKEY_USERS\S-1-5-19");
			bool theirs = t.Until(() => w.QaWarn.Contains("the settings of " + name + "."));
			w.Go(@"HKEY_LOCAL_MACHINE\SOFTWARE");
			bool plain = t.Until(() => !w.QaWarn.Contains("the settings of"));
			w.Close();
			RegWindow.QaFor = null;
			w = t.Show(new RegWindow("HKEY_CURRENT_USER" + place, StyleKind.Mac, true), 1080.0, 700.0);
			t.Check("and says whose settings they are, but only then", other && theirs && plain && t.Until(() => w.QaLoaded) && !w.QaWarn.Contains("the settings of"), says);
			w.Close();
		}
		finally
		{
			RegWindow.QaFor = null;
		}
	}

	// ----- what was typed

	private static void Typed(AppsDiagnostics.Test t)
	{
		string at = _top + @"\typed";
		RegKeys.Create(at);
		RegKeys.Set(at, RegVal.Of("My text", "abc"));
		RegWindow w = t.Show(new RegWindow(at, StyleKind.Mac, true), 1080.0, 700.0);
		t.Until(() => w.QaLoaded);
		bool none = w.QaAsAdmin == (at, false);
		w.QaList.Select(w.QaValues.Key(w.QaValues.IndexOf("My text")), show: true);
		w.EditValue();
		t.Rest(40);
		bool begun = w.QaAsAdmin.Work;
		System.Windows.Controls.TextBox box = Boxes(w, "Data")[0];
		box.Text = "something long";
		bool typed = w.QaAsAdmin.Work;
		box.Text = "abc";
		bool same = w.QaAsAdmin.Work;
		w.Show("");
		bool closed = w.QaAsAdmin.Work;
		t.Check("a window with something typed in it stays when another one opens as administrator", none && !begun && typed && !same && !closed, none + " " + begun + " " + typed + " " + same + " " + closed);
		w.NewKey();
		t.Rest(40);
		bool empty = w.QaAsAdmin.Work;
		Boxes(w, "Name of the new key in " + RegKeys.Short(at))[0].Text = "k";
		bool key = w.QaAsAdmin.Work;
		w.NewValue(RegVal.Sz);
		t.Rest(40);
		empty |= w.QaAsAdmin.Work;
		Boxes(w, "Data")[0].Text = "x";
		t.Check("a new key and a new value too", !empty && key && w.QaAsAdmin.Work);
		w.Close();

		// what was refused is what the other window opens at: the value that could not be saved, or the key that is looked at by now
		string one = at + "\\one", two = at + "\\two";
		Put(one, RegVal.Of("My text", "abc"));
		Put(two, RegVal.Of("Other", "abc"));
		try
		{
			ToolRun.QaCanRise = true;
			Rights(one, Shut);
			Rights(two, Shut);
			w = t.Show(new RegWindow(one, StyleKind.Mac, true), 1080.0, 700.0);
			t.Until(() => w.QaLoaded);
			w.QaList.Select(w.QaValues.Key(w.QaValues.IndexOf("My text")), show: true);
			w.EditValue();
			t.Rest(40);
			w.Go(two);
			t.Until(() => w.At == two && w.QaValues.IndexOf("Other") >= 0 && w.QaTree.Find(two) != null);
			string Offered(Action act)
			{
				w.QaOffered = null;
				act();
				return t.Until(() => w.QaOffered != null && w.QaCard.Contains("as administrator")) ? w.QaOffered! : "nothing: " + w.QaCard;
			}
			string deleted = Offered(delegate
			{
				w.DeleteKey();
				t.Until(() => w.QaCard.Contains("Delete the key"));
				w.QaAnswer("Delete");
			});
			bool idle = !w.QaAsAdmin.Work;
			Boxes(w, "Data")[0].Text = "something long";
			string saved = Offered(w.Save);
			bool busy = w.QaAsAdmin.Work;
			string again = Offered(delegate
			{
				w.QaList.Select(w.QaValues.Key(w.QaValues.IndexOf("Other")), show: true);
				w.DeleteValues();
				t.Until(() => w.QaCard.Contains("Delete the value"));
				w.QaAnswer("Delete");
			});
			t.Check("as administrator it opens at what was refused, whatever page is open", deleted == two && idle && again == two && busy && RegKeys.Exists(two), deleted + ", " + saved + ", " + again);
			w.Close();
			ToolRun.QaCanRise = null;
			RegWindow other = t.Show(new RegWindow(saved, StyleKind.Mac, true), 1080.0, 700.0);
			t.Check("and after a value that could not be saved, at the value", t.Until(() => other.At == one && other.QaList.Focused is string on && on == "My text"), saved);
			other.Close();
		}
		finally
		{
			ToolRun.QaCanRise = null;
			Rights(one, Free);
			Rights(two, Free);
			Away(at);
		}
	}

	// ----- a process that ends with its window

	private static void Closing(AppsDiagnostics.Test t)
	{
		string at = _top + @"\closing", key = at + "\\to go", shut = at + "\\shut";
		Put(key + "\\inner", One("v", 1u));
		Put(shut + "\\inner", One("v", 1u));
		int here = Environment.CurrentManagedThreadId;
		using ManualResetEventSlim hold = new ManualResetEventSlim();
		RegWindow Begun(string path)
		{
			RegKeys.QaNames = null;
			hold.Reset();
			RegWindow w = t.Show(new RegWindow(path, StyleKind.Mac, true), 1080.0, 700.0);
			t.Until(() => w.QaLoaded && w.QaTree.Find(path) != null);
			w.DeleteKey();
			t.Until(() => w.QaCard.Contains("Delete the key"));
			RegKeys.QaNames = _ =>
			{
				if (Environment.CurrentManagedThreadId != here)
				{
					hold.Wait(8000);
				}
			};
			w.QaAnswer("Delete");
			t.Rest(60);
			w.Close();
			return w;
		}
		try
		{
			RegWindow.QaAlone = true;
			RegWindow w = Begun(key);
			bool stays = !w.IsOver && w.QaCard.Contains("closes when that is done");
			string card = w.QaCard;
			if (stays)
			{
				_shots.Add(w, "being changed");
			}
			hold.Set();
			t.Check("the window of an administrator does not close in the middle of a change", stays && t.Until(() => w.IsOver) && !RegKeys.Exists(key), card);

			Rights(shut, Shut);
			w = Begun(shut);
			stays = !w.IsOver;
			hold.Set();
			t.Check("and stays when that went wrong, so that it is read", stays && t.Until(() => w.QaCard.StartsWith("Nothing was changed", StringComparison.Ordinal)) && !w.IsOver && RegKeys.Exists(shut + "\\inner"), w.QaCard);
			w.Close();
			bool gone = w.IsOver;
			RegWindow.QaAlone = false;
			w = Begun(shut);
			t.Check("then it closes, and any other window does so at once", gone && w.IsOver);
			hold.Set();
			t.Rest(100);
		}
		finally
		{
			hold.Set();
			RegKeys.QaNames = null;
			RegWindow.QaAlone = null;
			Rights(shut, Free);
			Away(at);
		}
	}
}
