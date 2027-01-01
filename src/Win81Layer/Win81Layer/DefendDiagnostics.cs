#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Win81Layer;

// --appstest <folder> defender: what may be left out, the menu, the change and the reading back, with a Defender made for the test.
// The real one is only asked whether it works here (which everybody may read); it is never told to change anything.
internal static class DefendDiagnostics
{
	private sealed class Fake : IDefend
	{
		internal bool On = true, Hidden, Locked, Stopped, Breaks;   // Stopped: the service does not run; Breaks: no list after a change

		internal string? Only;   // it takes nothing but this

		internal System.Threading.ManualResetEventSlim? Deaf;   // it does not answer until then

		internal string Says = "";

		internal int Behind, Changes;

		internal readonly List<string> Left = new List<string>();

		private List<string>? _before;

		public bool Works()
		{
			Deaf?.Wait(5000);
			return On && !Stopped;
		}

		public string[]? List()
		{
			Deaf?.Wait(5000);
			if (Stopped || Breaks && Changes > 0)
			{
				throw new InvalidOperationException("the service does not run");
			}
			if (Hidden)
			{
				return null;
			}
			if (Behind > 0 && _before != null)
			{
				Behind--;
				return _before.ToArray();
			}
			return Left.ToArray();
		}

		public string Change(bool add, string[] paths)
		{
			Changes++;
			_before = Left.ToList();
			if (!Locked)
			{
				foreach (string p in paths.Where(p => Only == null || p == Only))
				{
					Left.RemoveAll(l => l.Equals(p, StringComparison.OrdinalIgnoreCase));
					if (add)
					{
						Left.Add(p);
					}
				}
			}
			return Says;
		}
	}

	private static readonly DefendPlaces Places = new DefendPlaces(new[] { @"C:\Windows" }, new[] { @"C:\Users" }, new[]
	{
		(@"C:\Program Files", "Program Files"), (@"C:\Program Files (x86)", "Program Files (x86)"), (@"C:\Users\Ann", "Your user folder"), (@"D:\Loads", "Downloads"), (@"C:\Users\Ann\Downloads", "Downloads"),
		(@"C:\Users\Ann\Desktop", "Desktop"), (@"C:\Users\Ann\Documents", "Documents"), (@"C:\Users\Ann\AppData\Local", "AppData"), (@"C:\Users\Ann\AppData\Local\Temp", "Temp")
	});

	internal static string[] Left(IDefend fake) => ((Fake)fake).Left.ToArray();

	internal static void Run(AppsDiagnostics.Test t)
	{
		DefendSetupDiagnostics.Run(t, (hidden, deaf, left) =>
		{
			Fake f = new Fake { Hidden = hidden, Deaf = deaf };
			f.Left.AddRange(left);
			return f;
		});
		Rules(t);
		Linked(t);
		Changes(t);
		Halves(t);
		WithoutRights(t);
		NoAnswer(t);
		Menus(t);
		Page(t);
		Helper(t);
		Defend.Qa = null;
		Defend.QaReset();
		t.Check("without a Defender of the test nothing is asked and nothing is shown", !Defend.Works && !DefendMenu.Dress(new MenuItem(), @"C:\a.txt"));
		bool threw = false;
		try { new DefendReal().Change(true, new[] { @"C:\never" }); } catch (InvalidOperationException) { threw = true; }
		t.Check("the real one refuses to change anything in a test", threw);
		threw = false;
		try { DefendHelper.Ask(DefendHelper.Add, new[] { @"C:\never" }); } catch (InvalidOperationException) { threw = true; }
		t.Check("and no helper with rights is started in a test", threw);
		System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
		t.Note($"     the real Defender works on this PC: {new DefendReal().Works()} ({sw.ElapsedMilliseconds} ms)");
		// how a list goes over to WMI, with a class of Windows' own that is only prepared and never called
		try
		{
			object? back = DefendReal.Call(@"root\default", "StdRegProv", "SetMultiStringValue", "sValue", new[] { @"C:\one", @"C:\two words" }, really: false);
			t.Check("a list goes over to WMI as a list", back is Array { Length: 2 } a && a.GetValue(1) as string == @"C:\two words", back?.GetType().Name ?? "null");
		}
		catch (Exception ex)
		{
			t.Check("a list goes over to WMI as a list", false, (ex.InnerException ?? ex).Message);
		}
	}

	private static void Rules(AppsDiagnostics.Test t)
	{
		string? Why(string p) => DefendRules.Why(p, Places, far: x => x[0] == 'Z', mounted: x => x == @"C:\Mount");
		string[] no =
		{
			@"C:\", @"C:", @"D:\", @"C:\Windows", @"c:\windows\", @"C:\Windows\System32", @"C:\Windows\notepad.exe", @"C:\Program Files", @"C:\Program Files (x86)\", @"C:\Users", @"C:\Users\Ann", @"C:\Users\Bob", @"C:\Users\Bob\Downloads", @"C:\Users\Bob\appdata", @"C:\Users\Bob\AppData\Local", @"C:\Users\Bob\AppData\Roaming\", @"C:\Users\Bob\appdata\local\temp", @"C:\Users\Ann\AppData\LocalLow", @"C:\Mount\",
			@"C:\Users\Ann\Downloads", @"D:\Loads", @"C:\Users\Ann\Desktop", @"C:\Users\Ann\Documents", @"C:\Users\Ann\AppData", @"C:\Users\Ann\AppData\Local", @"C:\Users\Ann\AppData\Local\Temp\", @"\\server\share\x", @"\\?\UNC\server\share", @"Z:\work",
			@"C:\Work\..\Windows", @"C:\Work\%TEMP%", @"C:\Work\*", "", "name", @"C:\file.txt:hidden", @"\\?\C:\Windows", @"C:/Windows/System32"
		};
		string[] passed = no.Where(p => Why(p) == null).ToArray();
		t.Check("never left out as a whole", passed.Length == 0, string.Join("  ", passed));
		string[] yes = { @"C:\Program Files\Game", @"C:\Users\Ann\Downloads\tool.zip", @"C:\Users\Ann\Downloads\New folder", @"C:\Users\Ann\Desktop\a.exe", @"C:\Users\Ann\Documents\Work\", @"D:\Projects", @"C:\WindowsOld", @"C:\Users\Ann\Win81Layer\Launcher-x64", @"C:\Users\Ann\AppData\Local\Temp\one.bin", @"C:\Users\Bob\Downloads\x", @"C:\Users\Bob\AppData\Local\Game", @"C:\Users\Bob\AppData\Local\Temp\x", @"C:\Mount\Game" };
		string[] held = yes.Where(p => Why(p) != null).ToArray();
		t.Check("single files and folders inside are fine", held.Length == 0, string.Join("  ", held));
		t.Check("the reason names the place", Why(@"C:\Users\Ann\Downloads")!.StartsWith("Downloads as a whole", StringComparison.Ordinal) && Why(@"C:\")!.Contains("whole drive") && Why(@"\\a\b")!.Contains("network") && Why(@"C:\Users\Ann\AppData")!.Contains("is in it"), Why(@"C:\Users\Ann\AppData") ?? "");
		string[] list = { @"C:\Work", @"C:\Work\Deep", @"D:\one.exe", @"C:\Pat*", @"%TEMP%\x" };
		t.Check("which entry leaves it out", DefendRules.By(@"C:\work\a.txt", list) == @"C:\Work" && DefendRules.By(@"C:\Work\Deep\b", list) == @"C:\Work\Deep" && DefendRules.By(@"C:\Workshop\a", list) == null && DefendRules.By(@"D:\ONE.exe", list) == @"D:\one.exe" && DefendRules.By(@"D:\one.exe.txt", list) == null && DefendRules.By(@"C:\Path", list) == null);
		DefendPlaces here = DefendPlaces.Here;
		string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		t.Check("the places of this PC", here.Whole.Length >= 9 && DefendRules.Why(profile, here) != null && DefendRules.Why(Path.Combine(profile, "Downloads"), here) != null && DefendRules.Why(Path.GetTempPath(), here) != null && DefendRules.Why(Environment.SystemDirectory, here) != null && DefendRules.Why(Path.GetPathRoot(profile)!, here) != null);
		string sys = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), shortName = Path.GetPathRoot(sys) + "PROGRA~1";
		t.Check("a short name does not lead past the rules", !Directory.Exists(shortName) || DefendRules.Same(DefendRules.Real(shortName), sys), DefendRules.Real(shortName));
	}

	private static void Changes(AppsDiagnostics.Test t)
	{
		const string a = @"C:\Nowhere\a", b = @"C:\Nowhere\b.exe";
		Fake f = new Fake();
		Defend.Qa = f;
		Defend.QaReset();
		DefendSaid Do(bool add, params string[] p) => Defend.Do(f, add, p, Places);
		DefendSaid s = Do(true, a, b);
		t.Check("added, and read back", s.Answer == DefendAnswer.Done && s.List!.SequenceEqual(new[] { a, b }) && s.Had!.Length == 0);
		f.Behind = 2;
		s = Do(false, a);
		t.Check("a list that is a moment behind is asked again", s.Answer == DefendAnswer.Done && !f.Left.Contains(a), s.Answer.ToString());
		f.Locked = true;
		s = Do(true, a);
		t.Check("Defender takes it without a word and keeps its list: not done", s.Answer == DefendAnswer.NotAllowed, s.Answer.ToString());
		f.Says = "access denied";
		s = Do(true, a);
		t.Check("and with a word", s is { Answer: DefendAnswer.NotAllowed, Why: "access denied" });
		(f.Locked, f.Says, f.Hidden) = (false, "", true);
		t.Check("a hidden list: never called done", Do(true, a).Answer == DefendAnswer.Unseen);
		(f.Hidden, f.On) = (false, false);
		int n = f.Changes;
		t.Check("another antivirus: nothing is asked of Defender", Do(true, a).Answer == DefendAnswer.NotWorking && f.Changes == n);
		f.On = true;
		t.Check("the rules hold at the last place too", Do(true, @"C:\Windows") is { Answer: DefendAnswer.Refused, Why.Length: > 20 } && Do(true, @"D:\ok", @"C:\") is { Answer: DefendAnswer.Refused } && f.Changes == n && Do(true).Answer == DefendAnswer.Bad);

		// from the click to the note of what is ours
		List<(string Title, string Text)> asked = new List<(string, string)>(), told = new List<(string, string)>();
		bool answer = false;
		DefendMenu.QaAsk = (title, text) => { asked.Add((title, text)); return answer; };
		DefendMenu.QaTell = (title, text) => told.Add((title, text));
		try
		{
			f.Left.Clear();
			f.Left.Add(b);
			n = f.Changes;
			DefendMenu.Out(new[] { a });
			t.Check("the question is in plain words, with the name", t.Until(() => asked.Count == 1) && asked[0].Text.Contains("    a") && asked[0].Text.Contains("would not be found") && asked[0].Text.Contains("take this back"), asked.Count > 0 ? asked[0].Text.Replace("\n", " / ") : "");
			t.Rest(80);
			t.Check("no: nothing", f.Changes == n && told.Count == 0);
			answer = true;
			DefendMenu.Out(new[] { a, b });
			t.Check("yes: done, and only what was not there before is ours", t.Until(() => told.Count > 0) && told[0] == ("done", "out") && Defend.Ours.SequenceEqual(new[] { a }), string.Join(", ", Defend.Ours));
			told.Clear();
			DefendMenu.Out(new[] { Environment.GetFolderPath(Environment.SpecialFolder.Windows) });
			t.Check("refused with a reason, without a question", t.Until(() => told.Count > 0) && asked.Count == 2 && told.Count == 1 && told[0].Text.Contains("Windows itself"));
			told.Clear();
			DefendMenu.Again_(new[] { a });
			t.Check("taken back without a question", t.Until(() => told.Count > 0) && asked.Count == 2 && told[0] == ("done", "again") && Defend.Ours.Length == 0 && f.Left.SequenceEqual(new[] { b }));
			told.Clear();
			f.Locked = true;
			DefendMenu.Out(new[] { a });
			t.Check("not allowed: said in plain words, and not noted", t.Until(() => told.Count > 0) && told[0].Title == "Not left out" && told[0].Text.Contains("organisation") && Defend.Ours.Length == 0);
			f.Locked = false;
			told.Clear();
			DefendMenu.Out(new[] { a });
			t.Until(() => told.Count > 0);
			t.Check("the uninstaller takes back what is ours, and only that", Defend.PutBack() == "1 checked again" && f.Left.SequenceEqual(new[] { b }) && Defend.Ours.Length == 0 && Defend.PutBack() == "never changed");
		}
		finally
		{
			(DefendMenu.QaAsk, DefendMenu.QaTell) = (null, null);
		}
		t.Check("the note of the installation", Defend.Noted("{\"made\":\"x\",\"defender\":\"added\"}") && !Defend.Noted("{\"defender\":\"no\"}") && !Defend.Noted("{}") && !Defend.Noted("[]") && !Defend.Noted("{\"defender\":") && !Defend.BySetup);
		string[] many = Enumerable.Range(0, 40).Select(i => @"C:\Nowhere\file " + i).ToArray();
		t.Check("many names stay short", DefendMenu.Names(many).Split('\n').Length == 7 && DefendMenu.Names(many).EndsWith("and 34 more", StringComparison.Ordinal) && DefendMenu.Names(many.Take(7).ToArray()).Split('\n').Length == 7);
	}

	// A folder that was moved with a link has two names: neither leads past the rules, and the list is found by both.
	private static void Linked(AppsDiagnostics.Test t)
	{
		Dictionary<string, string> to = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [@"C:\Users\Ann\Downloads"] = @"D:\Moved", [@"C:\Users"] = @"E:\People", [@"C:\Users\Ann"] = @"E:\People\Ann" };
		DefendPlaces p = DefendPlaces.Of(@"C:\Windows", @"C:\Users", new[] { (@"C:\Users\Ann\Downloads", "Downloads"), (@"C:\Users\Ann", "Your user folder"), ("", "none") }, x => to.GetValueOrDefault(x, x));
		string? Why(string x) => DefendRules.Why(x, p, far: _ => false, mounted: _ => false);
		string[] no = { @"D:\Moved", @"C:\Users\Ann\Downloads", @"E:\People", @"E:\People\Ann", @"E:\People\Bob", @"E:\People\Bob\AppData\Local", @"C:\Users\Bob\Desktop", @"C:\Windows\x" };
		t.Check("a place that was moved with a link is known by both names", no.All(x => Why(x) != null) && Why(@"D:\Moved")!.StartsWith("Downloads as a whole", StringComparison.Ordinal) && Why(@"D:\Moved\one.zip") == null && Why(@"E:\People\Ann\Work") == null, string.Join("  ", no.Where(x => Why(x) == null)));
		// two links that every Windows has (only looked at)
		string users = Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) ?? "", data = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), link = Path.Combine(users, "All Users");
		if (DefendRules.Linked(link))
		{
			Defend.Qa = new Fake();
			Defend.QaReset();
			((Fake)Defend.Qa).Left.Add(Path.Combine(data, "Microsoft"));
			t.Check("the list is found through a link too", Ready(t, true) && DefendRules.Same(DefendRules.Real(link), data) && Defend.By(Path.Combine(link, "Microsoft")) != null && Defend.By(link) == null, DefendRules.Real(Path.Combine(link, "Microsoft")));
		}
		t.Check("a way without a link is not opened", !DefendRules.Linked(Environment.SystemDirectory) && !DefendRules.Linked(@"C:\") && !DefendRules.Linked(@"\\server\share\x") && !DefendRules.Linked(@"C:\never\there"));
	}

	// What goes wrong between the change and the answer.
	private static void Halves(AppsDiagnostics.Test t)
	{
		const string a = @"C:\Nowhere\a", b = @"C:\Nowhere\b.exe", old = @"C:\Nowhere\old";
		(Fake, DefendSaid) Try(Action<Fake> how, params string[] p)
		{
			Fake f = new Fake();
			f.Left.Add(old);
			how(f);
			Defend.Qa = f;
			return (f, Defend.Do(f, true, p, Places));
		}
		(Fake f, DefendSaid s) = Try(x => x.Behind = 7, a);
		t.Check("taken, but the list shows it too late: taken back, so \"as it was\" is true", s.Answer == DefendAnswer.NotAllowed && f.Left.SequenceEqual(new[] { old }) && !s.List!.Contains(a), s.Answer + " " + string.Join(", ", f.Left));
		(f, s) = Try(x => x.Only = b, a, b, old);
		t.Check("only a part taken: that goes back, and what was there before stays", s.Answer == DefendAnswer.NotAllowed && f.Left.SequenceEqual(new[] { old }), string.Join(", ", f.Left));
		(f, s) = Try(x => x.Breaks = true, a);
		t.Check("no list after the change: taken back too, and not called sure", s is { Answer: DefendAnswer.Silent, Had.Length: 0 } && f.Left.SequenceEqual(new[] { old }) && s.Why.Length > 0, s.Answer + " " + s.Why);

		// taking back while the guard is off, and while the service does not run
		List<(string Title, string Text)> told = new List<(string, string)>();
		DefendMenu.QaAsk = (_, _) => true;
		DefendMenu.QaTell = (title, text) => told.Add((title, text));
		try
		{
			string Back()
			{
				try { return Defend.PutBack(); } catch (InvalidOperationException ex) { return "ERROR " + ex.Message; }
			}
			f = new Fake();
			Defend.Qa = f;
			Defend.QaReset();
			DefendMenu.Out(new[] { a });
			t.Until(() => told.Count > 0);
			f.Stopped = true;
			string no = Back();
			t.Check("the service does not run: an error with the name, and still noted", no.StartsWith("ERROR Defender does not work here now", StringComparison.Ordinal) && no.Contains(a) && Defend.Ours.SequenceEqual(new[] { a }), no);
			(f.Stopped, f.On) = (false, false);
			t.Check("the guard is off: taken back all the same", Back() == "1 checked again" && f.Left.Count == 0 && Defend.Ours.Length == 0);
			t.Check("but nothing is left out then", Defend.Do(f, true, new[] { a }, Places).Answer == DefendAnswer.NotWorking && f.Left.Count == 0);
			AppsKept.Set("defender.maybe", a);
			f.Left.Add(a);
			no = Back();
			t.Check("what is perhaps ours is named and not taken away", no.StartsWith("ERROR perhaps", StringComparison.Ordinal) && no.Contains(a) && f.Left.Count == 1, no);
			f.Left.Clear();
			t.Check("and is forgotten when it is not there", Back() == "0 checked again" && Defend.Maybe.Length == 0);
		}
		finally
		{
			(DefendMenu.QaAsk, DefendMenu.QaTell) = (null, null);
		}
	}

	// Windows asks before it gives rights: the launcher sees no list by itself, and all goes through the helper (here one of the test).
	private static void WithoutRights(AppsDiagnostics.Test t)
	{
		const string a = @"C:\Nowhere\a", b = @"C:\Nowhere\b.exe", c = @"C:\Nowhere\c";
		Fake f = new Fake();
		bool mute = false;
		DefendSaid? last = null;
		Defend.Qa = f;
		Defend.QaReset();
		Defend.QaRights = false;
		Defend.QaHelper = (what, paths) =>
		{
			DefendSaid s = what == DefendHelper.Read ? Defend.Seen(f) : Defend.Do(f, what == DefendHelper.Add, paths, Places);
			return last = DefendHelper.Parsed(s.Answer, mute ? null : DefendHelper.Written(s));
		};
		List<(string Title, string Text)> told = new List<(string, string)>();
		string question = "";
		DefendMenu.QaAsk = (_, text) => { question = text; return true; };
		DefendMenu.QaTell = (title, text) => told.Add((title, text));
		try
		{
			DefendSaid Out(params string[] p)
			{
				told.Clear();
				last = null;
				DefendMenu.Out(p);
				t.Until(() => told.Count > 0);
				return last ?? new DefendSaid(DefendAnswer.Bad);
			}
			DefendAnswer All()
			{
				DefendAnswer? got = null;
				Defend.ReadAll(x => got = x);
				t.Until(() => got != null);
				return got ?? DefendAnswer.Bad;
			}
			f.Left.Add(a);
			t.Check("without rights nothing is known by itself", Ready(t, true) && Defend.Known is { Whole: false, All.Length: 0 });
			DefendSaid s = Out(a);
			t.Check("it was left out before: not ours, and nothing to undo", s.Answer == DefendAnswer.Done && Defend.Ours.Length == 0 && DefendMenu.Undo(new[] { a }, s).Length == 0 && question.Contains("administrator rights next"), string.Join(", ", Defend.Ours));
			t.Check("one of two was: Undo takes back the other", DefendMenu.Undo(new[] { a, b }, Out(a, b)).SequenceEqual(new[] { b }) && Defend.Ours.SequenceEqual(new[] { b }));
			t.Check("the list came with the answer", Defend.Known is { Whole: true, All.Length: 2 });
			Defend.QaLater(Defend.KeptMs + 1);
			t.Check("after some minutes it is no longer called the whole list", Defend.Known is { Whole: false } k && k.All.SequenceEqual(new[] { b }));
			f.Left.Add(c);
			t.Check("read again, it is as it is now", All() == DefendAnswer.Done && Defend.Known is { Whole: true, All.Length: 3 });
			Defend.QaRights = true;
			Defend.QaLater(Defend.KeptMs + 1);
			t.Check("with rights it stays: it is read again by itself", Defend.Known.Whole);
			Defend.QaRights = false;
			f.Left.Remove(c);

			// another administrator said yes and his answer could not be heard
			mute = true;
			t.Check("the list does not arrive: that is said", All() == DefendAnswer.Unseen);
			s = Out(c);
			t.Check("what nobody heard of is not called ours, and has no Undo", s is { Answer: DefendAnswer.Done, Heard: false } && !Defend.Ours.Contains(c) && Defend.Maybe.SequenceEqual(new[] { c }) && DefendMenu.Undo(new[] { c }, s).Length == 0 && !Defend.Known.Whole, string.Join(", ", Defend.Maybe));
			PcSettingsWindow hub = t.Show(new PcSettingsWindow(null!) { Width = 980.0, Height = 760.0 });
			hub.Navigate("privacy/defender", null, push: false);
			string Words() => string.Join("|", PcSettingsWindow.Descendants<TextBlock>(hub.QaPageElement!).Select(x => x.Text));
			bool Key(string text) => PcSettingsWindow.Descendants<Button>(hub.QaPageElement!).Any(x => x.Content as string == text);
			t.Check("the page names it as perhaps ours", t.Until(() => Words().Contains("Perhaps added here")) && Key("Show all"), Words());
			mute = false;
			All();
			hub.Navigate("privacy", null, push: false);
			hub.Navigate("privacy/defender", null, push: false);
			t.Check("with the whole list there is still a way to read it again", t.Until(() => Key("Read again")), Words());
			hub.Close();
			f.Left.Remove(c);
			All();
			t.Check("once the list is there, what is not in it is forgotten", Defend.Maybe.Length == 0);
			mute = true;
			s = new DefendSaid(DefendAnswer.Refused, Heard: false);
			t.Check("a refusal without its words still says something", DefendMenu.Wrong(true, new[] { c }, s).Length > 20);
			mute = false;
			t.Check("only the launcher's own folder gets the other question", DefendMenu.Starts(new[] { PcSettingsWindow.LauncherFolder }, false) && DefendMenu.Starts(new[] { Path.GetDirectoryName(PcSettingsWindow.LauncherFolder)! }, false) && DefendMenu.Starts(new[] { Path.Combine(PcSettingsWindow.LauncherFolder, "x.dll") }, false) && !DefendMenu.Starts(new[] { a }, false) && !DefendMenu.Starts(new[] { PcSettingsWindow.LauncherFolder }, true)
				&& DefendMenu.Question(new[] { PcSettingsWindow.LauncherFolder }, false).Contains("starts from there with administrator rights") && !DefendMenu.Question(new[] { a }, false).Contains("starts from there"));
			// left out at the installation and taken back here: the note of setup is not the last word
			Defend.QaReset();
			Defend.QaBySetup = true;
			f.Left.Clear();
			f.Left.Add(PcSettingsWindow.LauncherFolder);
			t.Check("what the installation left out is known without the list", Ready(t, true) && Defend.Known.All.SequenceEqual(new[] { PcSettingsWindow.LauncherFolder }));
			told.Clear();
			DefendMenu.Again_(new[] { PcSettingsWindow.LauncherFolder });
			t.Until(() => told.Count > 0);
			Defend.QaLater(Defend.KeptMs + 1);
			t.Check("and taken back it is not shown any more", f.Left.Count == 0 && Defend.Known.All.Length == 0);
		}
		finally
		{
			(DefendMenu.QaAsk, DefendMenu.QaTell, Defend.QaRights, Defend.QaHelper, Defend.QaBySetup) = (null, null, null, null, null);
		}
	}

	// Defender does not answer at all.
	private static void NoAnswer(AppsDiagnostics.Test t)
	{
		const string a = @"C:\Nowhere\a";
		int was = Defend.GiveUpMs;
		using System.Threading.ManualResetEventSlim go = new System.Threading.ManualResetEventSlim();
		Fake deaf = new Fake { Deaf = go };
		try
		{
			Defend.Qa = deaf;
			Defend.QaReset();
			bool first = false, second = false;
			Defend.Look(() => first = true, anew: true);
			Defend.Look(() => first = true);
			t.Check("whoever asks meanwhile waits with the first", Defend.QaWaiting == 2);
			Defend.Qa = new Fake();
			Defend.QaLater(Defend.GiveUpMs + 1);
			Defend.Look(() => second = true);
			t.Check("no answer: after a minute another asks, and nobody is kept waiting", t.Until(() => second) && Defend.Works && !first && Defend.QaWaiting == 0);
			deaf.On = false;
			Defend.GiveUpMs = 150;
			Defend.Qa = deaf;
			DefendSaid? said = null;
			Defend.Change(true, new[] { a }, s => said = s);
			t.Check("a change without an answer ends too", t.Until(() => said != null, 2000) && said is { Answer: DefendAnswer.Silent, Heard: false } && Defend.Maybe.SequenceEqual(new[] { a }));
			go.Set();
			t.Rest(120);
			t.Check("the late answer changes nothing", Defend.Works && !first && deaf.Left.Count == 0);
		}
		finally
		{
			go.Set();
			Defend.GiveUpMs = was;
			Defend.QaReset();
		}
	}

	// The rights on the pipe, tried with the user of the test: he gets what another administrator gets, and not what the owner of a pipe has besides.
	private static void Pipe(AppsDiagnostics.Test t)
	{
		string? Heard(System.IO.Pipes.PipeAccessRights rights)
		{
			string name = "AlchemyDefender." + Guid.NewGuid().ToString("N");
			System.IO.Pipes.PipeSecurity who = new System.IO.Pipes.PipeSecurity();
			who.AddAccessRule(new System.IO.Pipes.PipeAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User!, rights, System.Security.AccessControl.AccessControlType.Allow));
			who.AddAccessRule(new System.IO.Pipes.PipeAccessRule(new System.Security.Principal.SecurityIdentifier("S-1-3-4"), System.IO.Pipes.PipeAccessRights.Synchronize, System.Security.AccessControl.AccessControlType.Allow));
			using System.IO.Pipes.NamedPipeServerStream pipe = System.IO.Pipes.NamedPipeServerStreamAcl.Create(name, System.IO.Pipes.PipeDirection.In, 1, System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous, 0, 0, who);
			using System.Threading.CancellationTokenSource stop = new System.Threading.CancellationTokenSource();
			System.Threading.Tasks.Task<string> heard = DefendHelper.Hear(pipe, stop.Token);
			DefendHelper.Tell(name, new DefendSaid(DefendAnswer.Done, "words", new[] { @"C:\one" }));
			try
			{
				return heard.Wait(1000) ? heard.Result : null;
			}
			finally
			{
				stop.Cancel();
				try { heard.Wait(500); } catch (AggregateException) { }
			}
		}
		string? now = Heard(DefendHelper.Teller), before = Heard(System.IO.Pipes.PipeAccessRights.Write | System.IO.Pipes.PipeAccessRights.Synchronize);
		t.Check("another administrator can tell his answer", now != null && DefendHelper.Parsed(DefendAnswer.Done, now) is { Heard: true, Why: "words", List.Length: 1 }, now ?? "nothing");
		t.Check("(with the rights before that he could not)", before == null, before ?? "nothing");
	}

	private static string[] Heads(ItemsControl m) => m.Items.OfType<MenuItem>().Where(r => r.Visibility == Visibility.Visible).Select(r => r.Header as string ?? "").Where(h => h.Contains("Defender")).ToArray();

	private static bool Ready(AppsDiagnostics.Test t, bool works)
	{
		bool seen = false;
		Defend.Look(() => seen = true, anew: true);
		return t.Until(() => seen) && Defend.Works == works;
	}

	private static void Menus(AppsDiagnostics.Test t)
	{
		const string file = @"C:\Work\Deep\text.txt", folder = @"C:\Work\Deep";
		Fake f = new Fake { On = false };
		Defend.Qa = f;
		Defend.QaReset();
		ContextMenu Many(params string[] all) => FileContextMenu.Build(new DesktopPick(all[0], false, all), null);
		t.Check("another antivirus works: no row at all", Ready(t, false) && Heads(FileContextMenu.Build(file, false)).Length == 0 && Heads(FileContextMenu.Build(folder, true)).Length == 0 && Heads(Many(file, folder)).Length == 0);
		f.On = true;
		t.Check("Defender works: one row", Ready(t, true) && Heads(FileContextMenu.Build(file, false)).SequenceEqual(new[] { DefendMenu.Leave }) && Heads(FileContextMenu.Build(folder, true)).SequenceEqual(new[] { DefendMenu.Leave }) && Heads(FileContextMenu.Build(@"C:\a.exe", false)).Length == 1 && Heads(FileContextMenu.Build(@"C:\a.lnk", false)).Length == 0);
		ContextMenu many = Many(file, @"C:\Work\Deep\b.txt");
		MenuItem? sub = many.Items.OfType<MenuItem>().FirstOrDefault(r => r.Header as string == DefendMenu.Leave);
		t.Check("several: these, or their folder", sub != null && sub.Items.OfType<MenuItem>().Select(r => r.Header as string).SequenceEqual(new[] { "These 2 items", "The whole folder \"Deep\"" }), sub == null ? "" : string.Join(", ", sub.Items.OfType<MenuItem>().Select(r => r.Header)));
		f.Left.Add(folder);
		Ready(t, true);
		t.Check("left out itself", Heads(FileContextMenu.Build(folder, true)).SequenceEqual(new[] { DefendMenu.Again }));
		t.Check("left out with the folder above it: the row names it", Heads(FileContextMenu.Build(file, false)).SequenceEqual(new[] { "Let Defender check \"Deep\" again" }) && Heads(Many(file, @"C:\Work\Deep\b.txt")).SequenceEqual(new[] { "Let Defender check \"Deep\" again" }), string.Join(", ", Heads(Many(file, @"C:\Work\Deep\b.txt"))));
		f.Left.Clear();
		f.Left.AddRange(new[] { file, @"C:\Work\Deep\b.txt" });
		Ready(t, true);
		t.Check("several that are all left out", Heads(Many(file, @"C:\Work\Deep\b.txt")).SequenceEqual(new[] { "Let Defender check them again" }));
		System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
		MenuItem row = new MenuItem();
		for (int i = 0; i < 1000; i++)
		{
			DefendMenu.Dress(row, file);
		}
		t.Check("nothing is asked while a menu opens", sw.ElapsedMilliseconds < 200, $"{sw.Elapsed.TotalMilliseconds:0.0} ms for 1000");
		string deep = Path.Combine(Environment.SystemDirectory, "drivers", "etc");
		string[] all = Enumerable.Range(0, 200).Select(i => Path.Combine(deep, "hosts" + (i == 0 ? "" : i.ToString()))).ToArray();
		sw.Restart();
		MenuItem? of = DefendMenu.Many(all);
		t.Check("nor when a link is looked for on the way to 200 files", of != null && sw.ElapsedMilliseconds < 100, $"{sw.Elapsed.TotalMilliseconds:0.0} ms");
	}

	private static void Page(AppsDiagnostics.Test t)
	{
		Fake f = new Fake();
		Defend.Qa = f;
		Defend.QaReset();
		f.Left.AddRange(new[] { @"D:\Projects\Alchemy", @"C:\Tools\old program.exe" });
		DefendMenu.QaAsk = (_, _) => true;
		DefendMenu.QaTell = (_, _) => { };
		try
		{
			PcSettingsWindow Hub() => new PcSettingsWindow(null!) { Width = 980.0, Height = 760.0 };
			PcSettingsWindow hub = t.Show(Hub());
			hub.Navigate("privacy/defender", null, push: false);
			string Words() => string.Join("|", PcSettingsWindow.Descendants<TextBlock>(hub.QaPageElement!).Select(x => x.Text));
			t.Check("the page lists what is left out", t.Until(() => Words().Contains("Alchemy") && Words().Contains("old program.exe")) && Words().Contains("Added in Windows"), Words());
			System.Windows.Controls.Primitives.ToggleButton? own = PcSettingsWindow.Descendants<System.Windows.Controls.Primitives.ToggleButton>(hub.QaPageElement!).FirstOrDefault(x => System.Windows.Automation.AutomationProperties.GetName(x).StartsWith("Leave the launcher", StringComparison.Ordinal));
			t.Check("the launcher's own folder is not left out by itself", own is { IsChecked: false });
			own!.IsChecked = true;
			bool done = t.Until(() => f.Left.Count == 3 && Words().Contains("Added here"));
			string folder = PcSettingsWindow.LauncherFolder, why = DefendRules.Why(folder, DefendPlaces.Here) ?? "";
			t.Check("the switch leaves out the folder of the launcher, and nothing else", done && DefendRules.Same(f.Left[2], DefendRules.Real(folder)), why + " " + string.Join(", ", f.Left));
			Button? again = PcSettingsWindow.Descendants<Button>(hub.QaPageElement!).FirstOrDefault(x => x.Content as string == "Check again" && System.Windows.Automation.AutomationProperties.GetName(x).Contains("Alchemy"));
			again?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
			t.Check("\"Check again\" takes one back", again != null && t.Until(() => !f.Left.Contains(@"D:\Projects\Alchemy")) && f.Left.Count == 2);
			t.Rest(100);
			hub.Close();
			f.Hidden = true;
			Defend.QaReset();
			hub = t.Show(Hub());
			hub.Navigate("privacy/defender", null, push: false);
			t.Check("a list that is not shown: the page says so", t.Until(() => Words().Contains("The whole list")), Words());
			hub.Close();
			f.On = false;
			Defend.QaReset();
			hub = t.Show(Hub());
			hub.Navigate("privacy/defender", null, push: false);
			t.Rest(150);
			t.Check("another antivirus: which folder to allow there", Words().Contains("Another antivirus") && Words().Contains("allow this folder there"), Words());
			hub.Close();
			hub = t.Show(Hub());
			hub.Navigate("privacy", null, push: false);
			t.Rest(120);
			t.Check("the way there", Words().Contains("Defender") && Words().Contains("changes only what you ask for"));
			hub.Close();
			(f.On, f.Hidden) = (true, false);
			f.Left.Add(@"D:\Projects\Alchemy");
			Defend.QaReset();
			Ready(t, true);
			AppsKept.Set("defender.ours", @"D:\Projects\Alchemy");
			AskDiagnostics.Sheet(t, "page", 0.0, (k, g) => { PcSettingsWindow w = Hub(); (w.Width, w.Height) = (860.0, 640.0); w.Navigate("privacy/defender", null, push: false); return w; });
			string question = DefendMenu.Question(new[] { @"D:\Projects\Alchemy", @"C:\Tools\old program.exe" }, rights: false);
			AskDiagnostics.Sheet(t, "question", 0.0, (k, g) => new AskWindow(DefendMenu.Title, question, "Leave out", "Cancel", kind: k, glass: g));
			question = DefendMenu.Question(new[] { PcSettingsWindow.LauncherPlace }, rights: false);
			AskDiagnostics.Sheet(t, "careful", 0.0, (k, g) => new AskWindow(DefendMenu.Title, question, "Leave out", "Cancel", kind: k, glass: g, careful: true));
			bool Answer(bool careful, bool go)
			{
				AskWindow w = t.Show(new AskWindow(DefendMenu.Title, question, "Leave out", "Cancel", careful: careful));
				UIElement on = w;
				if (go)
				{
					on = PcSettingsWindow.Descendants<FrameworkElement>(w).First(x => x.Focusable && x != w.QaMain && System.Windows.Automation.AutomationProperties.GetName(x).StartsWith(careful ? "Leave" : "Cancel", StringComparison.Ordinal));
					on.Focus();
					System.Windows.Input.FocusManager.SetFocusedElement(w, on);
				}
				_ = go ? RunDiagnostics.Takes(w, on, System.Windows.Input.Key.Space, ime: false) : RunDiagnostics.Takes(w, on, System.Windows.Input.Key.Enter, ime: false);
				if (w.IsVisible)
				{
					w.Close();
				}
				return w.Yes;
			}
			t.Check("Enter means yes to the usual question, and no to the one about the launcher's own folder", Answer(careful: false, go: false) && !Answer(careful: true, go: false));
		}
		finally
		{
			(DefendMenu.QaAsk, DefendMenu.QaTell) = (null, null);
		}
	}

	private static void Helper(AppsDiagnostics.Test t)
	{
		DefendSaid s = DefendHelper.Parsed(DefendAnswer.Done, DefendHelper.Written(new DefendSaid(DefendAnswer.Done, "a\r\nreason", new[] { @"C:\one", "C:\\\u03b1\u03b2" }, new[] { @"C:\one" })));
		t.Check("what the helper tells arrives whole", s is { Why: "a  reason", List.Length: 2, Had.Length: 1 }, s.Why);
		t.Check("a hidden list stays one, and an empty one is not hidden", DefendHelper.Parsed(DefendAnswer.Unseen, DefendHelper.Written(new DefendSaid(DefendAnswer.Unseen))).List == null && DefendHelper.Parsed(DefendAnswer.Done, DefendHelper.Written(new DefendSaid(DefendAnswer.Done, "", Array.Empty<string>()))).List is { Length: 0 });
		t.Check("words that did not arrive are not taken for an empty answer", DefendHelper.Parsed(DefendAnswer.Done, "") is { Heard: false, List: null, Had: null } && !DefendHelper.Parsed(DefendAnswer.Done, null).Heard && DefendHelper.Parsed(DefendAnswer.Done, DefendHelper.Written(new DefendSaid(DefendAnswer.Done))).Heard);
		Pipe(t);
		string name = "AlchemyDefender." + new string('a', 32);
		t.Check("only a name of ours is answered to", DefendHelper.Named(name) && !DefendHelper.Named("x") && !DefendHelper.Named(name.Replace('a', '\\')) && !DefendHelper.Named(name + "a"));
		System.Diagnostics.ProcessStartInfo p = DefendHelper.Line(DefendHelper.Add, name, new[] { @"C:\two words", @"C:\b" });
		t.Check("the helper's line", p.Verb == "runas" && p.ArgumentList.SequenceEqual(new[] { "--defender", "add", name, @"C:\two words", @"C:\b" }) && ProgramFile.Is(p.FileName));
		t.Check("a wrong line does nothing", DefendHelper.Run(new[] { "--defender" }) == (int)DefendAnswer.Bad && DefendHelper.Run(new[] { "--defender", "add", name }) == (int)DefendAnswer.Bad && DefendHelper.Run(new[] { "--defender", "drop", name, @"C:\x" }) == (int)DefendAnswer.Bad && DefendHelper.Run(new[] { "--defender", "add", "other", @"C:\x" }) == (int)DefendAnswer.Bad);
	}
}
