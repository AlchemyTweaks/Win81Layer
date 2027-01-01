#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;

namespace Win81Layer;

// Reads the real tasks of this PC and changes only ones that do not exist.
internal static class TskDiagnostics
{
	internal sealed class Fake : ITskHost
	{
		internal readonly Dictionary<string, TskTask> All = new Dictionary<string, TskTask>(StringComparer.OrdinalIgnoreCase);

		internal readonly List<string> Did = new List<string>();

		internal string Denied = "";

		private static string Xml(string triggers, string actions, string author = "", string about = "", string who = "<UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel>", string settings = "") =>
			"<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n<Task version=\"1.4\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><RegistrationInfo><Date>2026-03-14T09:26:53</Date><Author>" + author + "</Author><Description>" + about + "</Description></RegistrationInfo><Triggers>" + triggers + "</Triggers><Principals><Principal id=\"A\">" + who + "</Principal></Principals><Settings><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>" + settings + "</Settings><Actions Context=\"A\">" + actions + "</Actions></Task>";

		internal static string Exec(string file, string args = "") => "<Exec><Command>" + file + "</Command>" + (args.Length > 0 ? "<Arguments>" + args + "</Arguments>" : "") + "</Exec>";

		internal const string Mine = "<UserId>S-1-5-4</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel>";

		internal void Add(string path, int state, string xml, uint result = TskWords.Never, double lastHours = 0.0, double nextHours = 0.0)
		{
			// (whole hours, so that two pictures of it are the same)
			DateTime hour = DateTime.Today.AddHours(8.0);
			TskTask t = new TskTask { Path = path, Name = path.Substring(path.LastIndexOf('\\') + 1), State = state, Xml = xml, Result = result, Last = lastHours > 0.0 ? hour.AddHours(-lastHours) : default, Next = nextHours > 0.0 ? hour.AddHours(nextHours) : default };
			TskWords.Fill(t);
			All[path] = t;
		}

		internal Fake()
		{
			const string daily = "<CalendarTrigger><StartBoundary>2026-01-01T03:00:00</StartBoundary><Enabled>true</Enabled><ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay></CalendarTrigger>";
			const string logon = "<LogonTrigger><Enabled>true</Enabled></LogonTrigger>", boot = "<BootTrigger><Enabled>true</Enabled><Delay>PT5M</Delay></BootTrigger>";
			Add(@"\Contoso Update", 3, Xml(logon + "<CalendarTrigger><StartBoundary>2026-01-01T12:30:00</StartBoundary><Repetition><Interval>PT1H</Interval><Duration>P1D</Duration></Repetition><Enabled>true</Enabled><ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay></CalendarTrigger>", Exec("\"C:\\Program Files\\Contoso\\Update\\contosoupdate.exe\"", "/c /quiet"), "Contoso Ltd.", "Keeps your Contoso software up to date. If this task is disabled or stopped, your Contoso software will not be kept up to date.", settings: "<StartWhenAvailable>true</StartWhenAvailable><RunOnlyIfNetworkAvailable>true</RunOnlyIfNetworkAvailable>"), 0u, 19.5, 4.5);
			Add(@"\Fabrikam\Nightly backup", 3, Xml(daily, Exec(@"C:\Program Files\Fabrikam\backup.exe", "--all --to \"D:\\Backup\""), "Fabrikam", "Copies what has changed to the other drive.", Mine), 2u, 5.0, 19.0);
			Add(@"\Fabrikam\Sync at sign-in", 4, Xml(logon, Exec(@"C:\Program Files\Fabrikam\sync.exe"), "Fabrikam", "Keeps the folders of this PC and those in the cloud the same.", Mine), 0x41301u, 1.0);
			Add(@"\Fabrikam\Old report", 1, Xml("<TimeTrigger><StartBoundary>2025-06-01T10:00:00</StartBoundary><Enabled>true</Enabled></TimeTrigger>", Exec(@"C:\Program Files\Fabrikam\report.exe"), "Fabrikam", "", Mine));
			Add(@"\Microsoft\Windows\Defrag\ScheduledDefrag", 3, Xml("", Exec(@"%windir%\system32\defrag.exe", "-c -h -o -$"), "Microsoft Corporation", "This task optimizes local storage drives."), 0u, 60.0);
			Add(@"\Microsoft\Windows\UpdateOrchestrator\Schedule Scan", 3, Xml(daily + boot, Exec(@"%systemroot%\system32\usoclient.exe", "StartScan"), "Microsoft Corporation", "This task performs a scheduled Windows Update scan."), 0u, 3.0, 22.0);
			Add(@"\Microsoft\Windows\Maps\MapsUpdateTask", 1, Xml("<CalendarTrigger><StartBoundary>2026-01-01T02:00:00</StartBoundary><Enabled>true</Enabled><ScheduleByWeek><WeeksInterval>1</WeeksInterval><DaysOfWeek><Sunday/><Wednesday/></DaysOfWeek></ScheduleByWeek></CalendarTrigger>", "<ComHandler><ClassId>{00000000-0000-0000-0000-000000000000}</ClassId></ComHandler>", "Microsoft Corporation", "This task checks for updates to maps which you have downloaded for offline use."));
			Add(@"\Microsoft\Windows\Time Synchronization\SynchronizeTime", 3, Xml("<CalendarTrigger><StartBoundary>2026-01-01T01:00:00</StartBoundary><Enabled>true</Enabled><ScheduleByMonth><DaysOfMonth><Day>1</Day><Day>15</Day></DaysOfMonth><Months><January/><July/></Months></ScheduleByMonth></CalendarTrigger>", Exec(@"%windir%\system32\sc.exe", "start w32time task_started"), "Microsoft Corporation", "Maintains date and time synchronization."), 0u, 70.0);
			Add(@"\Microsoft\Windows\Diagnosis\Scheduled", 2, Xml("<IdleTrigger><Enabled>true</Enabled></IdleTrigger>", "<ComHandler><ClassId>{00000000-0000-0000-0000-000000000000}</ClassId></ComHandler>", "Microsoft Corporation", "The Windows Scheduled Maintenance Task performs periodic maintenance of the computer system."), 0x41325u, 30.0);
			Add(@"\Microsoft\Windows\Shell\FamilySafetyMonitor", 3, Xml("<SessionStateChangeTrigger><Enabled>true</Enabled><StateChange>SessionUnlock</StateChange></SessionStateChangeTrigger><EventTrigger><Enabled>true</Enabled><Subscription>&lt;QueryList&gt;&lt;Query Id='0' Path='System'&gt;&lt;Select Path='System'&gt;*[System[EventID=1]]&lt;/Select&gt;&lt;/Query&gt;&lt;/QueryList&gt;</Subscription></EventTrigger>", Exec("powershell.exe", "-File x.ps1"), "Microsoft Corporation", "Initializes Family Safety monitoring."), 0u, 8.0);
			Add(@"\Northwind Licence", 3, Xml(logon, Exec(@"C:\Program Files\Northwind\licence.exe"), "Northwind"), 0u, 4.0);
			Denied = @"\Northwind Licence";
		}

		private static TskTask Copied(TskTask t)
		{
			TskTask c = new TskTask { Path = t.Path, Name = t.Name, State = t.State, Xml = t.Xml, Result = t.Result, Last = t.Last, Next = t.Next };
			TskWords.Fill(c);
			return c;
		}

		public List<TskTask> Read(bool anew) { lock (All) { return All.Values.Select(Copied).ToList(); } }

		public TskTask? One(string path) { lock (All) { return All.TryGetValue(path, out TskTask? t) ? Copied(t) : null; } }

		public HashSet<string> Running() { lock (All) { return All.Values.Where(t => t.State == TskTask.Running).Select(t => t.Path).ToHashSet(StringComparer.OrdinalIgnoreCase); } }

		private string? Do(string what, string path, Action<TskTask> act)
		{
			lock (All)
			{
				if (path == Denied)
				{
					return RegKeys.Why(RegKeys.Denied);
				}
				if (!All.TryGetValue(path, out TskTask? t))
				{
					return "it is not there any more";
				}
				act(t);
				Did.Add(what + " " + t.Name);
				return null;
			}
		}

		public string? Run(string path) => Do("run", path, t => (t.State, t.Result, t.Last) = (TskTask.Running, 0x41301u, DateTime.Now));

		public string? Stop(string path) => Do("stop", path, t => (t.State, t.Result) = (TskTask.Ready, 0x41306u));

		public string? Switch(string path, bool on) => Do(on ? "on" : "off", path, t => t.State = on ? TskTask.Ready : TskTask.Off);

		public (string? Xml, string? Guard, string? Wrong) Copy(string path) { lock (All) { return All.TryGetValue(path, out TskTask? t) ? (t.Xml, "D:(A;;FA;;;BA)", null) : (null, null, "it is not there any more"); } }

		public string? Delete(string path) => Do("delete", path, t => All.Remove(t.Path));

		internal (string Path, string? Guard, int Logon) Last;

		public string? Register(string path, string xml, string? guard, int logon)
		{
			lock (All)
			{
				if (All.ContainsKey(path))
				{
					return "there is one with this name already";
				}
				Add(path, TskTask.Ready, xml);
				Last = (path, guard, logon);
				Did.Add("make " + All[path].Name);
				return null;
			}
		}
	}

	internal static void Run(AppsDiagnostics.Test t)
	{
		TskBook.QaFolder = Path.Combine(t.Out, "kept");
		if (Directory.Exists(TskBook.QaFolder))
		{
			Directory.Delete(TskBook.QaFolder, true);
		}
		Real(t);
		Words(t);
		Book(t);
		Window(t);
		Actual(t);
		if (!t.More.Contains("quick"))
		{
			Pictures(t);
		}
	}

	// ----- what this PC has: read only

	private static void Real(AppsDiagnostics.Test t)
	{
		TskReal host = new TskReal();
		Stopwatch w = Stopwatch.StartNew();
		List<TskTask> all = host.Read(true);
		double first = w.Elapsed.TotalMilliseconds;
		w.Restart();
		host.Read(true);
		double again = w.Elapsed.TotalMilliseconds;
		string some = all.First().Path;
		t.Check("a test changes nothing of this PC", ToolRun.Testing && new[] { host.Run(some), host.Stop(some), host.Switch(some, false), host.Delete(some), host.Register("\\x", "<Task/>", null, 3) }.All(r => r == "tests change nothing"));
		// (counted again by Windows' own command)
		int theirs = -1, off = -1;
		try
		{
			ProcessStartInfo i = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -Command \"$a = @(Get-ScheduledTask); '' + $a.Count + ' ' + @($a | ? State -eq Disabled).Count\"") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
			using Process p = Process.Start(i)!;
			if (p.WaitForExit(20000))
			{
				string[] n = p.StandardOutput.ReadToEnd().Trim().Split(' ');
				(theirs, off) = (int.Parse(n[0]), int.Parse(n[1]));
			}
			else
			{
				p.Kill();
			}
		}
		catch (Exception ex) { t.Note("Get-ScheduledTask: " + ex.Message); }
		t.Check("the tasks of this PC", all.Count > 50 && Math.Abs(all.Count - theirs) <= 2 && Math.Abs(all.Count(x => x.State == TskTask.Off) - off) <= 2, $"{all.Count} here in {first:0} ms, again in {again:0} ms; Get-ScheduledTask says {theirs}, {off} off; off here {all.Count(x => x.State == TskTask.Off)}, running {all.Count(x => x.State == TskTask.Running)}, failed {all.Count(x => x.Failed)}, not of Windows {all.Count(x => !x.OfWindows)}");
		t.Check("each one is in words", all.All(x => x.Acts.Length > 0 && x.Account.Length > 0) && all.SelectMany(x => x.When).All(s => s.Length > 5 && !s.Contains("PT")) && all.All(x => !x.About.StartsWith("$(", StringComparison.Ordinal) && !x.Author.StartsWith("$(", StringComparison.Ordinal)), $"{all.Count(x => x.About.Length > 0)} say what they are for, {all.Count(x => x.When.Length == 0)} are started by nothing");
		File.WriteAllLines(Path.Combine(t.Out, "words.txt"), all.OrderBy(x => x.Path).Select(x => x.Path + "\r\n\t" + x.StateName + "; " + TskWords.Result(x.Result) + " " + TskWords.Code(x.Result) + "; " + x.Maker + "; " + TskWords.User(x.Account) + "; " + TskCare.Of(x) + "\r\n\t" + string.Join("; ", x.When) + " | " + string.Join("; ", x.Only) + "\r\n\t" + string.Join("; ", x.Acts.Select(a => a.What + " [" + a.File + "]"))));
		List<string> odd = all.Where(x => x.Result != 0 && TskWords.Result(x.Result) == "Ended with an error").Select(x => TskWords.Code(x.Result)).Distinct().ToList();
		t.Note("numbers without words: " + string.Join(", ", odd));
		w.Restart();
		HashSet<string> now = host.Running();
		double one = w.Elapsed.TotalMilliseconds;
		w.Restart();
		for (int i = 0; i < 10; i++)
		{
			host.Running();
		}
		t.Check("which ones run", now.Count > 0 && now.All(n => n.StartsWith('\\')), $"{now.Count}: {string.Join(", ", now.Select(n => n.Substring(n.LastIndexOf('\\') + 1)))}; {one:0.0} ms, then {w.Elapsed.TotalMilliseconds / 10.0:0.0} ms each");
		TskTask? same = host.One(some);
		t.Check("one of them alone", same != null && same.Xml == all.First().Xml && host.One(@"\not there\at all") == null);
		(string? xml, string? guard, string? wrong) = host.Copy(some);
		t.Check("its copy, with who may do what", xml != null && guard != null && guard.Contains("D:"), guard ?? wrong ?? "");
		w.Restart();
		List<SvcFacts.Event>? runs = TskReal.Runs(some);
		t.Note($"its last runs: {(runs == null ? "the log is off" : runs.Count.ToString())} in {w.ElapsedMilliseconds} ms");
	}

	private static void Words(AppsDiagnostics.Test t)
	{
		Fake f = new Fake();
		string[] When(string p) => f.All[p].When;
		t.Check("triggers in words", When(@"\Contoso Update").SequenceEqual(new[] { "When anyone signs in", "Every day at 12:30, then again every hour" }) && When(@"\Microsoft\Windows\UpdateOrchestrator\Schedule Scan").SequenceEqual(new[] { "Every day at 03:00", "When this PC starts, 5 minutes later" })
			&& When(@"\Microsoft\Windows\Maps\MapsUpdateTask")[0] == "On Sunday and Wednesday at 02:00" && When(@"\Microsoft\Windows\Time Synchronization\SynchronizeTime")[0] == "On day 1 and 15 of January and July at 01:00" && When(@"\Microsoft\Windows\Shell\FamilySafetyMonitor").SequenceEqual(new[] { "When this PC is unlocked", "When Windows writes down event 1 in \"System\"" }) && When(@"\Fabrikam\Old report")[0] == "Once, on 1 June 2025 at 10:00",
			string.Join(" | ", f.All.Values.SelectMany(x => x.When)));
		t.Check("conditions in words", f.All[@"\Contoso Update"].Only.SequenceEqual(new[] { "Only with a network", "Makes up for a missed run" }), string.Join(" | ", f.All[@"\Contoso Update"].Only));
		t.Check("a program is found where Windows finds it", f.All[@"\Microsoft\Windows\Shell\FamilySafetyMonitor"].File.EndsWith(@"v1.0\powershell.exe", StringComparison.OrdinalIgnoreCase));
		t.Check("results in words", TskWords.Result(0u) == "It worked" && TskWords.Result(0x80070002u) == "Its file is not there" && TskWords.Failed(1u) && !TskWords.Failed(TskWords.Never) && !TskWords.Failed(0x41301u) && !TskWords.Failed(0x800710E0u) && TskWords.Result(77u) == "Ended with the number 77");
		t.Check("what is no description is not taken for one", new Func<bool>(() => { TskTask x = new TskTask { Xml = "<a><b></a>" }; TskWords.Fill(x); TskTask y = new TskTask { Xml = "<a/>" }; TskWords.Fill(y); return x.Acts.Length == 0 && y.Acts.Length == 0; })());
		TskNew n = new TskNew { Name = "Mine & yours", File = @"C:\Windows\notepad.exe", Arguments = "\"a <b>\"" };
		for (int when = 0; when < TskNew.Words.Length; when++)
		{
			n.When = when;
			n.Highest = when == TskNew.Daily;
			TskTask x = new TskTask { Path = "\\" + n.Name, Name = n.Name, Xml = n.Xml(Environment.UserDomainName + "\\" + Environment.UserName) };
			TskWords.Fill(x);
			t.Check("a new one: " + TskNew.Words[when].ToLowerInvariant(), x.When.Length == 1 && x.Acts is [{ File: @"C:\Windows\notepad.exe", Arguments: "\"a <b>\"" }] && x.Highest == n.Highest && x.LogonKind == n.Logon && x.Only.All(o => o == "Makes up for a missed run"), x.When.FirstOrDefault() + ", " + TskWords.User(x.Account));
		}
		t.Check("what is missing in a new one is said", new TskNew().Wrong == "Give it a name." && new TskNew { Name = "a/b", File = "x" }.Wrong!.StartsWith("A name cannot", StringComparison.Ordinal) && new TskNew { Name = "a", File = "x", When = TskNew.Once, At = DateTime.Now.AddMinutes(-1.0) }.Wrong == "This time is over." && new TskNew { Name = "a", File = "x" }.Wrong == null);
	}

	// ----- what is written down

	private static void Book(AppsDiagnostics.Test t)
	{
		Fake f = new Fake();
		TskTask a = f.All[@"\Contoso Update"];
		string? w = TskBook.Set(f, a, false);
		t.Check("switched off and written down", w == null && f.One(a.Path)!.State == TskTask.Off && TskBook.Before()[a.Path]);
		TskBook.Set(f, f.One(a.Path)!, true);
		t.Check("as it was: nothing to remember", TskBook.Before().Count == 0);
		w = TskBook.Set(f, f.All[f.Denied], false);
		t.Check("a change that Windows refuses leaves no trace", w == RegKeys.Why(RegKeys.Denied) && TskBook.Before().Count == 0);
		string xml = a.Xml;
		w = TskBook.Delete(f, a);
		List<TskBook.Deleted> gone = TskBook.All();
		t.Check("deleted, and its copy is kept", w == null && !f.All.ContainsKey(a.Path) && gone.Count == 1 && File.ReadAllText(gone[0].File) == xml && gone[0].Path == a.Path && gone[0].Logon == 5, gone.FirstOrDefault()?.Line.Substring(0, 30) ?? "");
		w = TskBook.PutBack(f, gone[0]);
		t.Check("put back with its rights", w == null && f.All[a.Path].Xml == xml && f.Last == (a.Path, "D:(A;;FA;;;BA)", 5) && TskBook.All().Count == 0 && !File.Exists(gone[0].File));
		w = TskBook.Delete(f, f.All[f.Denied]);
		t.Check("one that Windows does not let go leaves no copy", w == RegKeys.Why(RegKeys.Denied) && TskBook.All().Count == 0 && Directory.GetFiles(TskBook.Folder, "*.xml").Length == 0);
	}

	// ----- the window over tasks that do not exist

	private static void Window(AppsDiagnostics.Test t)
	{
		Fake f = new Fake();
		TskWindow w = t.Show(new TskWindow(host: f), 1320.0, 800.0);
		w.Live(false);
		t.Check("the list is there", t.Until(() => w.QaNames.Count == 11), w.QaNames.Count.ToString());
		t.Check("before one is chosen it says what to do", w.QaPage.Any(p => p.StartsWith("Choose a task", StringComparison.Ordinal)), string.Join(" | ", w.QaPage));
		t.Check("the groups", w.QaParts["Running"] == 1 && w.QaParts["Off"] == 2 && w.QaParts["Failed"] == 1 && w.QaParts["Not of Windows"] == 5 && w.QaParts["With the PC or you"] == 4 && w.QaParts["Deleted here"] == 0, string.Join(", ", w.QaParts.Select(p => p.Key + " " + p.Value)));
		t.Check("the folders", w.QaFolders.SequenceEqual(new[] { "All folders 11", " Not in a folder 2", " Fabrikam 3", " Microsoft 6" }), string.Join(" | ", w.QaFolders));
		w.Into(@"\Fabrikam");
		t.Check("one folder", w.QaNames.Count == 3 && w.QaParts["Failed"] == 1);
		w.Into("");
		w.QaFind("defrag.exe");
		t.Check("found by its program", w.QaNames.SequenceEqual(new[] { @"\Microsoft\Windows\Defrag\ScheduledDefrag" }));
		w.QaFind("unlocked");
		t.Check("found by what starts it", w.QaNames.Count == 1);
		w.QaFind("");

		const string contoso = @"\Contoso Update", backup = @"\Fabrikam\Nightly backup", sync = @"\Fabrikam\Sync at sign-in", scan = @"\Microsoft\Windows\UpdateOrchestrator\Schedule Scan";
		w.Reveal(backup);
		t.Check("one is shown with all its parts", new[] { "Nightly backup", "What starts it", "Every day at 03:00", "What it does", "How it runs", "Last runs", "Runs backup.exe" }.All(w.QaPage.Contains) && w.QaPage.Any(p => p.StartsWith("Its file is not there", StringComparison.Ordinal)), string.Join(" | ", w.QaPage));
		w.Run();
		t.Until(() => w.QaOf(backup).T.State == TskTask.Running && w.QaCard.Contains("started"));
		t.Check("run now", f.Did.SequenceEqual(new[] { "run Nightly backup" }) && w.QaParts["Running"] == 2, w.QaCard);
		lock (f.All)
		{
			(f.All[backup].State, f.All[backup].Result) = (TskTask.Ready, 0u);
		}
		w.Peek();
		t.Check("its end is seen by itself", t.Until(() => w.QaOf(backup).T.State == TskTask.Ready) && w.QaPage.Contains("It worked"), string.Join(" | ", w.QaPage.Take(6)));
		w.Reveal(sync);
		w.Halt();
		t.Check("stopped", t.Until(() => w.QaOf(sync).T.State == TskTask.Ready && w.QaOf(sync).Doing == null), w.QaCard);

		f.Did.Clear();
		w.Reveal(contoso);
		w.Turn(false);
		t.Until(() => w.QaOf(contoso).State == "Off");
		t.Check("one of another maker is switched off at once, and it says what it was", w.QaParts["Changed here"] == 1 && w.QaPage.Any(p => p == "Changed here. Before: on."), w.QaCard);
		w.PutBack(new List<TskWindow.Tsk> { w.QaOf(contoso) });
		t.Check("put back", t.Until(() => w.QaOf(contoso).State == "Ready" && w.QaParts["Changed here"] == 0) && f.Did.SequenceEqual(new[] { "off Contoso Update", "on Contoso Update" }), string.Join(", ", f.Did));
		w.Reveal(scan);
		w.Turn(false);
		t.Check("one of Windows is asked about", w.QaCard.Contains("keeps Windows up to date") && f.All[scan].State == TskTask.Ready, w.QaCard);
		w.QaAnswer("Cancel");

		w.Reveal(contoso);
		w.Delete();
		t.Check("deleting asks first", w.QaCard.Contains("can be put back") && f.All.ContainsKey(contoso), w.QaCard);
		w.QaAnswer("Delete");
		t.Check("deleted, and in its group", t.Until(() => w.QaParts["Deleted here"] == 1 && w.QaNames.Count == 10));
		w.To(TskWindow.G.Gone);
		w.QaPick(contoso);
		t.Check("the deleted one says all it did", w.QaPage.Contains("Runs contosoupdate.exe") && w.QaPage.Contains("Deleted"), string.Join(" | ", w.QaPage.Take(8)));
		w.Restore(new List<TskWindow.Tsk> { w.QaOf(contoso) });
		t.Check("and is put back", t.Until(() => w.QaParts["Deleted here"] == 0 && f.All.ContainsKey(contoso)), w.QaCard);
		w.To(TskWindow.G.All);

		ToolRun.QaCanRise = true;
		w.Reveal(f.Denied);
		w.Turn(false);
		t.Until(() => w.QaCard.Contains("administrator"));
		t.Check("without the rights the administrator is offered", w.QaCard.Contains("as administrator"), w.QaCard);
		w.QaAnswer("Cancel");
		ToolRun.QaCanRise = null;

		f.Did.Clear();
		w.QaPick(contoso, backup);
		t.Check("several are shown together", w.QaPage.Contains("2 tasks"));
		w.Turn(false);
		t.Check("several are switched off together", t.Until(() => w.QaParts["Changed here"] == 2) && f.Did.Count == 2, string.Join(", ", f.Did));

		w.NewOne(new TskNew { Name = "My reminder", File = @"C:\Windows\notepad.exe", When = TskNew.Daily });
		t.Check("the form of a new one", w.QaCover.Contains("A new task") && w.QaCover.Contains("My reminder"), string.Join(" | ", w.QaCover));
		w.Make();
		t.Check("made, and shown", t.Until(() => f.All.ContainsKey(@"\My reminder") && w.QaShown == @"\My reminder"), w.QaCard);

		string file = Path.Combine(t.Out, "Brought in.xml");
		w.Export(w.QaOf(backup), file);
		t.Until(() => w.QaCard.Contains("written"));
		w.Import(file);
		t.Until(() => w.QaCard.Contains("Take it in"));
		t.Check("a file says what it will do before it is let in", w.QaCard.Contains("backup.exe") && w.QaCard.Contains("every day at 03:00"), w.QaCard);
		w.QaAnswer("Take it in");
		t.Check("and is taken in", t.Until(() => f.All.ContainsKey(@"\Brought in")));

		w.Live(false);
		t.Until(() => w.QaCard.Length == 0, 8000);
		t.Rest(400);
		(double rest, string what) = QuietCount.During(300, 2500);
		t.Check("nothing moves while it rests", rest < 3.0, $"{rest:0.0} a second {what}");
		w.Close();
		t.Rest(50);
	}

	// ----- the window over the tasks of this PC

	private static void Actual(AppsDiagnostics.Test t)
	{
		// (the quickest of three counts: others may be busy on this PC)
		(double Made, double Full) best = (double.MaxValue, double.MaxValue);
		for (int i = 0; i < 3; i++)
		{
			Stopwatch c = Stopwatch.StartNew();
			TskWindow w = new TskWindow();
			// (not through the test's own Show, which waits a little)
			(w.WindowStartupLocation, w.Left, w.Top, w.ShowActivated, w.ShowInTaskbar, w.Width, w.Height) = (WindowStartupLocation.Manual, -6000.0, -6000.0, false, false, 1320.0, 800.0);
			w.Show();
			w.UpdateLayout();
			double made = c.Elapsed.TotalMilliseconds;
			t.Until(() => w.QaNames.Count > 0);
			double full = c.Elapsed.TotalMilliseconds;
			best = (Math.Min(best.Made, made), Math.Min(best.Full, full));
			t.Note($"opening: window in {made:0} ms, list in {full:0} ms (read in {w.QaRead:0} ms), {w.QaNames.Count} tasks");
			if (i == 2)
			{
				c.Restart();
				w.QaFind("windows");
				t.Note($"a search: {c.Elapsed.TotalMilliseconds:0.0} ms, {w.QaNames.Count} found");
				w.QaFind("");
				Process me = Process.GetCurrentProcess();
				w.Live(true);
				t.Rest(700);
				int peeks = w.QaPeeks;
				TimeSpan cpu = me.TotalProcessorTime;
				c.Restart();
				t.Rest(6500);
				me.Refresh();
				t.Note($"while it is in front: {(me.TotalProcessorTime - cpu).TotalMilliseconds / c.Elapsed.TotalMilliseconds * 100.0:0.00} % of one core, {w.QaPeeks - peeks} looks {w.QaCard}");
				t.Check("it asks again and again which ones run", w.QaPeeks > peeks);
			}
			w.Live(false);
			w.Close();
			t.Rest(50);
		}
		t.Check("it opens at once", best.Made < 200.0 && best.Full < 500.0, $"window in {best.Made:0} ms, list in {best.Full:0} ms");
	}

	private static void Pictures(AppsDiagnostics.Test t)
	{
		if (Directory.Exists(TskBook.QaFolder))
		{
			Directory.Delete(TskBook.QaFolder!, true);
		}
		t.Pictures((k, g) => new TskWindow(null, k, g, new Fake()), w =>
		{
			TskWindow s = (TskWindow)w;
			s.Live(false);
			t.Until(() => s.QaNames.Count > 0);
			s.Reveal(@"\Contoso Update");
			t.Rest(60);
		}, 1320.0, 860.0);
		TskWindow Mac(ITskHost? host = null, double wide = 1320.0, double high = 860.0)
		{
			TskWindow x = t.Show(new TskWindow(null, StyleKind.Mac, true, host ?? new Fake()), wide, high);
			x.Live(false);
			t.Until(() => x.QaNames.Count > 0);
			return x;
		}
		TskWindow w = Mac();
		w.Reveal(@"\Fabrikam\Nightly backup");
		t.Rest(60);
		t.Save(t.Shot(w), "failed");
		w.Reveal(@"\Microsoft\Windows\UpdateOrchestrator\Schedule Scan");
		w.Turn(false);
		t.Rest(60);
		t.Save(t.Shot(w), "question");
		w.QaAnswer("Cancel");
		w.QaPick(@"\Contoso Update", @"\Fabrikam\Nightly backup", @"\Fabrikam\Sync at sign-in", @"\Fabrikam\Old report");
		t.Rest(60);
		t.Save(t.Shot(w), "several");
		w.NewOne(new TskNew { Name = "Evening backup", File = @"C:\Program Files\Fabrikam\backup.exe", Arguments = "--all", When = TskNew.Once, Highest = true });
		t.Rest(60);
		t.Save(t.Shot(w), "new");
		w.Close();
		foreach (StyleKind k in new[] { StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 })
		{
			TskWindow n = t.Show(new TskWindow(null, k, false, new Fake()), 1100.0, 760.0);
			t.Until(() => n.QaNames.Count > 0);
			n.NewOne();
			t.Rest(60);
			t.Save(t.Shot(n), "new-" + k.ToString().ToLowerInvariant());
			n.Close();
		}
		TskWindow real = Mac(new TskReal());
		real.Into(@"\Microsoft\Windows");
		t.Rest(300);
		real.Reveal(real.QaNames.FirstOrDefault(n => n.EndsWith("ScheduledDefrag", StringComparison.OrdinalIgnoreCase)) ?? real.QaNames[0]);
		t.Rest(100);
		t.Save(t.Shot(real), "real");
		real.Close();
		TskWindow small = Mac(null, 820.0, 460.0);
		small.Reveal(@"\Contoso Update");
		t.Rest(60);
		t.Save(t.Shot(small), "small");
		t.Save(t.Shot(small, 2.25), "small-225");
		small.Close();
	}
}
