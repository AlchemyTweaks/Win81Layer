#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace Win81Layer;

// Reads the real tasks of this PC and changes only ones that do not exist.
internal static partial class TskDiagnostics
{
	internal sealed class Fake : ITskHost
	{
		internal readonly Dictionary<string, TskTask> All = new Dictionary<string, TskTask>(StringComparer.OrdinalIgnoreCase);

		internal readonly List<string> Did = new List<string>();

		internal string Denied = "";

		// A look that takes its time: it has seen all of them and waits.
		internal ManualResetEventSlim? Holds;

		internal volatile bool Seen;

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
			Add(@"\Fabrikam\Nightly backup", 3, Xml(daily, Exec(@"C:\Program Files\Fabrikam\backup.exe", "--all --to \"D:\\Backup\""), "Fabrikam", "Copies what has changed to the other drive.", Mine), 0x80070002u, 5.0, 19.0);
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

		public List<TskTask> Read(bool anew)
		{
			List<TskTask> all;
			lock (All)
			{
				all = All.Values.Select(Copied).ToList();
			}
			if (Holds is ManualResetEventSlim hold)
			{
				Seen = true;
				hold.Wait(5000);
			}
			return all;
		}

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

		internal bool Plain;   // the rights of a task are refused

		public (string? Wrong, bool Plain) Back(string path, string xml, string? guard, int logon) => Put(path, xml, guard, logon) is string wrong ? (wrong, false) : (null, Plain);

		public string? Register(string path, string xml, int logon) => Put(path, xml, null, logon);

		private string? Put(string path, string xml, string? guard, int logon)
		{
			lock (All)
			{
				if (path == Denied)
				{
					return RegKeys.Why(RegKeys.Denied);
				}
				if (All.ContainsKey(path))
				{
					return "there is one with this name already";
				}
				// (both as Windows has it: a text that names other letters than UTF-16, and an account whose password is not given)
				if (xml.StartsWith("<?xml", StringComparison.Ordinal) && !xml.Substring(0, xml.IndexOf("?>", StringComparison.Ordinal)).Contains("UTF-16", StringComparison.OrdinalIgnoreCase))
				{
					return "Windows does not understand its description";
				}
				if (logon is 1 or 6)
				{
					return TskReal.Password;
				}
				Add(path, TskTask.Ready, xml);
				Last = (path, guard, logon);
				Did.Add("make " + All[path].Name);
				return null;
			}
		}
	}

	private static RegShots _shots = null!;

	internal static void Run(AppsDiagnostics.Test t)
	{
		_shots = new RegShots(t);
		TskBook.QaFolder = Path.Combine(t.Out, "kept");
		if (Directory.Exists(TskBook.QaFolder))
		{
			Directory.Delete(TskBook.QaFolder, true);
		}
		Real(t);
		Words(t);
		Letters(t);
		Each(t);
		Again(t);
		Accounts(t);
		Book(t);
		Kept(t);
		TskBook.QaKept = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();   // (from here on in memory)
		Ahead(t);
		Persons(t);
		Window(t);
		Form(t);
		Apart(t);
		Damaged(t);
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
		t.Check("a test changes nothing of this PC", ToolRun.Testing && new[] { host.Run(some), host.Stop(some), host.Switch(some, false), host.Delete(some), host.Register("\\x", "<Task/>", 3), host.Back("\\x", "<Task/>", null, 3).Wrong }.All(r => r == "tests change nothing"));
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
		t.Check("a small number is what the program itself said", TskWords.Result(2u) == "Ended with the number 2" && TskWords.Result(5u) == "Ended with the number 5" && TskWords.Result(0x80070005u) == "It was not allowed" && TskWords.Failed(2u));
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

	// The same description in the letters files come in, as the scheduler takes it: without the line that names them.
	private static void Letters(AppsDiagnostics.Test t)
	{
		Encoding greek = CodePagesEncodingProvider.Instance.GetEncoding(1253)!;
		const string body = "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><RegistrationInfo><Description>Κρατά τα αρχεία</Description></RegistrationInfo><Actions><Exec><Command>C:\\Εργαλεία\\tool.exe</Command></Exec></Actions></Task>";
		static string Line(string name) => "<?xml version=\"1.0\" encoding=\"" + name + "\"?>\r\n";
		(string Name, byte[] Bytes)[] all =
		{
			("UTF-8", Encoding.UTF8.GetBytes(Line("UTF-8") + body)), ("UTF-8 with its mark", Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(Line("utf-8") + body)).ToArray()), ("Windows-1253", greek.GetBytes(Line("windows-1253") + body)),
			("UTF-16 with its mark", Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(Line("UTF-16") + body)).ToArray()), ("UTF-16 is said, UTF-8 it is", Encoding.UTF8.GetBytes(Line("UTF-16") + body)), ("nothing is said", Encoding.UTF8.GetBytes(body))
		};
		List<string> bad = all.Where(a => TskWords.Told(a.Bytes) != body).Select(a => a.Name + ": " + TskWords.Told(a.Bytes)).ToList();
		// (mostly Latin letters and only one Greek word: nothing but the line says what they are)
		string few = Line("windows-1253") + "<Task><Actions><Exec><Command>" + string.Concat(Enumerable.Repeat(@"C:\Program Files\A long English path\", 20)) + "Ώρα.exe</Command></Exec></Actions></Task>";
		t.Check("a description in any letters", bad.Count == 0 && TskWords.Told(greek.GetBytes(few)).Contains("\\Ώρα.exe", StringComparison.Ordinal), string.Join("; ", bad));
	}

	// One that cannot be read costs only itself; what is a mistake of ours is not hidden.
	private static void Each(AppsDiagnostics.Test t)
	{
		List<int> read = new List<int>();
		TskReal.Each("a test", 6, i => { read.Add(i); if (i < 5) { throw i switch { 1 => new System.Runtime.InteropServices.COMException("changed", unchecked((int)0x80041321)), 2 => new FileNotFoundException(), 3 => new DirectoryNotFoundException(), _ => new UnauthorizedAccessException() }; } });
		bool told = false;
		try { TskReal.Each("a test", 2, _ => throw new InvalidOperationException()); } catch (InvalidOperationException) { told = true; }
		t.Check("one unreadable task hides no other", read.SequenceEqual(new[] { 1, 2, 3, 4, 5, 6 }) && told, string.Join(", ", read));
	}

	// What is asked of Windows when one is put back. Here it is only noted.
	private static void Again(AppsDiagnostics.Test t)
	{
		static (string Did, string? Wrong, bool Plain) Back(string? guard, string has, bool refused, bool canRise, bool stays = false)
		{
			List<string> did = new List<string>();
			(string? wrong, bool plain) = TskReal.Again("\\x", guard, (flags, rights) =>
			{
				did.Add(flags + (rights == null ? "" : " " + rights));
				if (refused && rights != null)
				{
					throw new System.Runtime.InteropServices.COMException("not this owner", unchecked((int)0x8007051B));
				}
			}, () => has, () => { did.Add("away"); if (stays) { throw new UnauthorizedAccessException(); } }, canRise);
			return (string.Join(", ", did), wrong, plain);
		}
		string denied = RegKeys.Why(RegKeys.Denied);
		t.Check("put back without being started, and its rights only when they are others", Back(null, "D:A", false, true) == ("34", null, false) && Back("D:A", "D:A", false, true) == ("34", null, false) && Back("O:BA", "D:A", false, true) == ("34, 54 O:BA", null, false), Back("O:BA", "D:A", false, true).ToString());
		t.Check("when its rights are refused an administrator can still do it, and otherwise it is said", Back("O:BA", "D:A", true, true) == ("34, 54 O:BA, away", denied, false) && Back("O:BA", "D:A", true, false) == ("34, 54 O:BA", null, true) && Back("O:BA", "D:A", true, true, stays: true) == ("34, 54 O:BA, away", null, true), Back("O:BA", "D:A", true, true).ToString());
		bool away = false, told = false;
		try { TskReal.Again("\\x", "O:BA", (_, _) => throw new System.Runtime.InteropServices.COMException("there is one", unchecked((int)0x800700B7)), () => "", () => away = true, true); } catch (System.Runtime.InteropServices.COMException) { told = true; }
		t.Check("one that is there already is left alone", told && !away);
		t.Check("a refused owner is a missing right", new[] { 0x80070005u, 0x8007051Bu, 0x80070522u }.All(n => TskReal.Why(new System.Runtime.InteropServices.COMException("x", unchecked((int)n))) == denied));
	}

	// As whom a task runs, and what that means.
	private static void Accounts(AppsDiagnostics.Test t)
	{
		static TskTask As(string who)
		{
			TskTask x = new TskTask { Xml = "<Task xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><Principals><Principal>" + who + "</Principal></Principals></Task>" };
			TskWords.Fill(x);
			return x;
		}
		TskTask quiet = As("<UserId>S-1-5-18</UserId><LogonType>InteractiveToken</LogonType>"), local = As(@"<UserId>NT Authority\Local Service</UserId>"), plain = As(@"<UserId>S-1-5-4</UserId><LogonType>InteractiveToken</LogonType>");
		t.Check("one that runs as the system is known by its account alone", quiet is { Service: true, Highest: false, LogonKind: 3 } && As("<UserId>SYSTEM</UserId>") is { Service: true, LogonKind: 5 } && local.Service && !plain.Service);
		List<string> asked = new List<string>();
		string? Number(string a) { asked.Add(a); return a == @"NT-AUTORITÄT\SYSTEM" ? "S-1-5-18" : null; }
		TskTask german = As(@"<UserId>NT-AUTORITÄT\SYSTEM</UserId>"), other = As(@"<UserId>HOME\System</UserId>");
		bool before = german.Service;
		foreach (TskTask x in new[] { german, other, quiet, plain })
		{
			TskWords.Ask(x, Number);
		}
		t.Check("also by the name it has in another language", !before && german.Service && TskWords.User(german.Account) == "the system itself" && german.LogonKind == 0 && !other.Service && asked.SequenceEqual(new[] { @"NT-AUTORITÄT\SYSTEM", @"HOME\System" }) && TskWords.Number("SYSTEM") == "S-1-5-18" && TskWords.Number(Environment.MachineName + @"\there is no such one") == null, string.Join(", ", asked));
		t.Check("both ways to sign in that need a password", As("<UserId>S-1-5-4</UserId><LogonType>InteractiveTokenOrPassword</LogonType>") is { Password: true, LogonKind: 6 } && As("<UserId>S-1-5-4</UserId><LogonType>Password</LogonType>") is { Password: true, LogonKind: 1 } && !quiet.Password);
	}

	// ----- what is written down

	// In files, once: as few as can be.
	private static void Kept(AppsDiagnostics.Test t)
	{
		TskBook.QaKept = null;
		Fake f = new Fake();
		TskTask a = f.All[@"\Contoso Update"], b = f.All[@"\Fabrikam\Nightly backup"];
		string list = Path.Combine(TskBook.Folder, "deleted.txt");
		string? w = TskBook.Set(f, a, false);
		bool noted = TskBook.Before()[a.Path] && TskBook.Delete(f, a) == null;
		TskBook.Deleted one = TskBook.All().Single();
		t.Check("the same in files", w == null && noted && File.ReadAllText(one.File) == a.Xml && File.ReadAllLines(list).Length == 1);
		byte[] copy = File.ReadAllBytes(one.File), lines = File.ReadAllBytes(list);
		t.Check("the letters in them are as they were, and nothing half written stays", copy.AsSpan().SequenceEqual(Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(a.Xml)).ToArray()) && lines.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(one.Line + "\r\n")) && Directory.GetFiles(TskBook.Folder, "*.new").Length == 0);
		string was = File.ReadAllText(list), refused, back;
		using (new FileStream(list, FileMode.Open, FileAccess.Read, FileShare.None))
		{
			refused = TskBook.Delete(f, b) ?? "";
			back = TskBook.PutBack(f, one, out _) ?? "";
		}
		t.Check("while another program holds the list nothing is deleted, and nothing in it is lost", refused.Contains("was not deleted") && f.All.ContainsKey(b.Path) && back == "" && f.All.ContainsKey(a.Path) && File.ReadAllText(list) == was && Directory.GetFiles(TskBook.Folder, "*.xml").SequenceEqual(new[] { one.File }), refused);
	}

	private static void Book(AppsDiagnostics.Test t)
	{
		System.Collections.Concurrent.ConcurrentDictionary<string, string> kept = TskBook.QaKept = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();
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
		t.Check("deleted, and its copy is kept", w == null && !f.All.ContainsKey(a.Path) && gone.Count == 1 && kept[gone[0].File] == xml && gone[0].Path == a.Path && gone[0].Logon == 5, gone.FirstOrDefault()?.Line.Substring(0, 30) ?? "");
		w = TskBook.PutBack(f, gone[0], out _);
		t.Check("put back with its rights", w == null && f.All[a.Path].Xml == xml && f.Last == (a.Path, "D:(A;;FA;;;BA)", 5) && TskBook.All().Count == 0 && !kept.ContainsKey(gone[0].File));
		w = TskBook.Delete(f, f.All[f.Denied]);
		t.Check("one that Windows does not let go leaves no copy", w == RegKeys.Why(RegKeys.Denied) && TskBook.All().Count == 0 && !kept.Keys.Any(k => k.EndsWith(".xml", StringComparison.Ordinal)));

		// a damaged line hides only itself, and stays as it is
		string list = Path.Combine(TskBook.Folder, "deleted.txt");
		TskBook.Delete(f, f.All[@"\Fabrikam\Old report"]);
		TskBook.Delete(f, f.All[@"\Microsoft\Windows\Maps\MapsUpdateTask"]);
		string[] two = kept[list].Split("\r\n"), broken = { two[0].Substring(0, 19) + "|5|C:\\x.xml|this is no base64!|\\Lost rights", "and this is no line at all" };
		kept[list] = string.Join("\r\n", broken[0], two[0], broken[1], two[1]);
		bool shown = TskBook.All().Select(d => d.Path).Order().SequenceEqual(new[] { @"\Fabrikam\Old report", @"\Microsoft\Windows\Maps\MapsUpdateTask" });
		TskBook.Delete(f, a = f.All[@"\Contoso Update"]);
		TskBook.Delete(f, f.All[f.Denied]);
		TskBook.PutBack(f, TskBook.All().First(d => d.Path == @"\Fabrikam\Old report"), out _);
		string[] now = kept[list].Split("\r\n");
		t.Check("a damaged line of the deleted ones costs nobody else", shown && now.Length == 4 && now[0].EndsWith("|" + a.Path, StringComparison.Ordinal) && now.Skip(1).SequenceEqual(new[] { broken[0], broken[1], two[1].EndsWith("MapsUpdateTask", StringComparison.Ordinal) ? two[1] : two[0] }.Order(Comparer<string>.Create((x, y) => Array.IndexOf(new[] { broken[0], two[0], broken[1], two[1] }, x) - Array.IndexOf(new[] { broken[0], two[0], broken[1], two[1] }, y)))) && TskBook.All().Count == 2, string.Join(" / ", now.Select(l => l.Substring(0, Math.Min(l.Length, 24)))));

		// what it was is asked of Windows, not of the list
		TskTask row = f.One(@"\Fabrikam\Nightly backup")!;
		f.All[row.Path].State = TskTask.Off;   // (somebody else)
		w = TskBook.Set(f, row, false);
		bool none = w == null && TskBook.Before().Count == 0;
		f.All[row.Path].State = TskTask.Ready;
		TskBook.Set(f, row, false);
		bool noted = TskBook.Before()[row.Path];
		f.All[row.Path].State = TskTask.Ready;   // (and again)
		w = TskBook.Set(f, row, true);
		t.Check("switched by somebody else since it was read", none && noted && w == null && TskBook.Before().Count == 0);
		f.All.Remove(row.Path);
		t.Check("one that is gone by now", TskBook.Set(f, row, false) == "it is not there any more" && TskBook.Before().Count == 0);

		// one with a password
		f.Add(@"\With a password", 3, row.Xml.Replace("InteractiveToken", "Password"));
		w = TskBook.Delete(f, f.All[@"\With a password"]);
		TskBook.Deleted locked = TskBook.All().First(d => d.Path == @"\With a password");
		string? no = TskBook.PutBack(f, locked, out _);
		t.Check("one that needs its password says where that can be given", w == null && locked.Logon == 1 && no == TskReal.Password + ". Export it here and import it in Windows' own list, which asks for the password." && kept.ContainsKey(locked.File) && TskBook.All().Contains(locked), no ?? "");
		f.Add(@"\With or without one", 3, row.Xml.Replace("InteractiveToken", "InteractiveTokenOrPassword"));
		TskBook.Delete(f, f.All[@"\With or without one"]);
		locked = TskBook.All().First(d => d.Path == @"\With or without one");
		no = TskBook.PutBack(f, locked, out _);
		t.Check("also one that can do without while somebody is signed in", locked.Logon == 6 && no?.StartsWith(TskReal.Password + ". Export it here", StringComparison.Ordinal) == true && TskBook.All().Contains(locked), no ?? "");

		// changed by somebody else since it was read: what is written down fits the description beside it
		const string changed = @"\Changed meanwhile";
		f.Add(changed, 3, row.Xml);
		TskTask old = f.One(changed)!;
		f.Add(changed, 3, row.Xml.Replace("InteractiveToken", "S4U"));
		w = TskBook.Delete(f, old);
		bool fits = w == null && old.LogonKind == 3 && TskBook.All().First(d => d.Path == changed).Logon == 2;
		f.Add(changed, 3, row.Xml.Replace("InteractiveToken", "Password"));
		int many = TskBook.All().Count;
		w = TskBook.Delete(f, old);
		t.Check("how it signs in is taken from what is kept, and a new password is asked about first", fits && w?.Contains("runs with a password now") == true && f.All.ContainsKey(changed) && TskBook.All().Count == many && TskBook.Delete(f, f.One(changed)!) == null && TskBook.All().First(d => d.Path == changed).Logon == 1, w ?? "");

		// its own rights are refused: it is there, and that is told
		f.Plain = true;
		w = TskBook.PutBack(f, TskBook.All().First(d => d.Path == @"\Microsoft\Windows\Maps\MapsUpdateTask"), out bool plain);
		t.Check("one that comes back without its own rights is told as such", w == null && plain && !TskBook.All().Exists(d => d.Path.EndsWith("MapsUpdateTask", StringComparison.Ordinal)));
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
		(string denied, f.Denied, ToolRun.QaCanRise) = (f.Denied, contoso, true);
		w.Restore(new List<TskWindow.Tsk> { w.QaOf(contoso) });
		t.Check("when Windows refuses it the administrator is offered, and its copy stays", t.Until(() => w.QaCard.Contains("as administrator")) && w.QaParts["Deleted here"] == 1 && TskBook.All().Count == 1 && w.QaAsAdmin is { Where: string place, Work: false } && place == TskBook.All()[0].File, w.QaCard);
		w.QaAnswer("Cancel");
		(f.Denied, ToolRun.QaCanRise, f.Plain) = (denied, null, true);
		w.Restore(new List<TskWindow.Tsk> { w.QaOf(contoso) });
		t.Check("and it says so when it comes back with other rights", t.Until(() => w.QaCard.Contains("is there again, but with the rights Windows gives by itself.")), w.QaCard);
		f.Plain = false;
		w.To(TskWindow.G.All);
		w.Reveal(contoso);
		w.Delete();
		w.QaAnswer("Delete");
		t.Until(() => w.QaParts["Deleted here"] == 1);
		w.To(TskWindow.G.Gone);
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

		// a look that began before an order is over after it
		w.Reveal(contoso);
		if (w.QaOf(contoso).State == "Off")
		{
			w.Turn(true);
			t.Until(() => w.QaOf(contoso).State == "Ready");
		}
		f.Did.Clear();
		using (ManualResetEventSlim hold = new ManualResetEventSlim())
		{
			(f.Seen, f.Holds) = (false, hold);
			w.Look();
			bool seen = t.Until(() => f.Seen);
			w.Turn(false);
			bool off = t.Until(() => w.QaOf(contoso).State == "Off" && f.Did.Count == 1);
			f.Holds = null;
			hold.Set();
			t.Until(() => !w.QaReading);
			t.Rest(60);
			t.Check("an older picture of the tasks does not undo what was done since", seen && off && w.QaOf(contoso).State == "Off" && w.QaPage.Contains("Changed here. Before: on."), w.QaOf(contoso).State);
			w.PutBack(new List<TskWindow.Tsk> { w.QaOf(contoso) });
			t.Check("so it can be put back", t.Until(() => w.QaOf(contoso).State == "Ready") && f.Did.SequenceEqual(new[] { "off Contoso Update", "on Contoso Update" }), string.Join(", ", f.Did));
		}

		// one with a password: it goes out as a file
		f.Add(@"\Fabrikam\With a password", 3, f.All[backup].Xml.Replace("InteractiveToken", "Password"));
		w.Look();
		t.Until(() => w.QaNames.Contains(@"\Fabrikam\With a password"));
		w.Reveal(@"\Fabrikam\With a password");
		w.Delete();
		w.QaAnswer("Delete");
		t.Until(() => w.QaParts["Deleted here"] == 1);
		string copy = TskBook.All()[0].File;
		w.To(TskWindow.G.All);
		w.Reveal(copy);
		t.Check("a deleted one is found by its copy", w.QaShown == copy && w.QaNames.SequenceEqual(new[] { @"\Fabrikam\With a password" }) && w.QaPage.Contains("Deleted") && !w.QaCard.Contains("no task"), w.QaShown + " " + w.QaCard);
		FilesButton? Key(string word) => Under(w).OfType<FilesButton>().FirstOrDefault(k => k.IsVisible && System.Windows.Automation.AutomationProperties.GetName(k).StartsWith(word, StringComparison.Ordinal));
		w.Restore(new List<TskWindow.Tsk> { w.QaOf(@"\Fabrikam\With a password") });
		t.Until(() => w.QaCard.Contains("Export it here"));
		t.Check("its page has a key for the file, and the answer names it", Key("Write its description to a file") is { IsEnabled: true } && w.QaCard.Contains("Export it here"), w.QaCard);

		string file = Path.Combine(t.Out, "Brought in.xml");
		w.Export(w.QaOf(@"\Fabrikam\With a password"), file);
		t.Until(() => w.QaCard.Contains("written"));
		t.Check("and it is written from the copy", File.ReadAllText(file) == TskBook.Text(copy), w.QaCard);
		w.To(TskWindow.G.All);
		w.Export(w.QaOf(backup), file);
		// (looked at in a way that lets another write it at the same time: otherwise the look itself can keep it from being written)
		static string Held(string file)
		{
			using FileStream s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
			using StreamReader r = new StreamReader(s, Encoding.Unicode);
			return r.ReadToEnd();
		}
		bool there = t.Until(() => Held(file) == f.All[backup].Xml);
		// (all of it can be there a moment before it is let go, and until then nobody else can read it)
		static bool Free(string file)
		{
			try { File.ReadAllBytes(file); return true; } catch (IOException) { return false; }
		}
		there &= t.Until(() => Free(file));
		static string Plain(IEnumerable<string> s) => string.Join(" | ", s).Replace("\u200B", "");
		w.Import(file);
		t.Until(() => w.QaCover.Contains("A task from a file"));
		t.Check("a file says what it will do before it is let in", there && Plain(w.QaCover).Contains(@"C:\Program Files\Fabrikam\backup.exe") && Plain(w.QaCover).Contains("--all --to \"D:\\Backup\"") && w.QaCover.Contains("Every day at 03:00") && !f.All.ContainsKey(@"\Brought in"), there + " " + Plain(w.QaCover) + " " + w.QaCard);
		Press(w.QaPart<FilesButton>("Take it in"));
		t.Check("and is taken in", t.Until(() => f.All.ContainsKey(@"\Brought in") && w.QaShown == @"\Brought in"), w.QaCard);

		// one that says UTF-8, with five actions and long words behind them, and that runs as the system without saying what that means
		f.All.Remove(@"\Brought in");
		w.Look();
		t.Until(() => !w.QaNames.Contains(@"\Brought in"));
		File.WriteAllText(file, Long("UTF-8"));
		w.Import(file);
		t.Until(() => w.QaCover.Contains("A task from a file"));
		string all = Plain(w.QaCover);
		t.Check("every action is shown with all its words", Enumerable.Range(1, 5).All(i => all.Contains("-step " + i + " ")) && all.Contains(new string('x', 900) + " end") && all.Contains("administrator rights") && all.Contains("It does 5 things") && all.Contains("Φτιάχνει"), all.Length + " letters");
		Press(w.QaPart<FilesButton>("Take it in"));
		t.Check("a file in UTF-8 is taken in", t.Until(() => f.All.ContainsKey(@"\Brought in")) && f.All[@"\Brought in"].About.StartsWith("Φτιάχνει", StringComparison.Ordinal) && f.All[@"\Brought in"].Acts.Length == 5, w.QaCard);

		w.Live(false);
		t.Until(() => w.QaCard.Length == 0, 8000);
		t.Rest(400);
		(double rest, string what) = QuietCount.During(300, 2500);
		t.Check("nothing moves while it rests", rest < 3.0, $"{rest:0.0} a second {what}");
		w.Close();
		t.Rest(50);
	}

	private static IEnumerable<DependencyObject> Under(DependencyObject o) => LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>().SelectMany(c => Under(c).Prepend(c));

	private static void Press(FilesButton b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

	private static string Long(string letters) => "<?xml version=\"1.0\" encoding=\"" + letters + "\"?>\r\n<Task version=\"1.4\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><RegistrationInfo><Author>Fabrikam</Author><Description>Φτιάχνει τα αρχεία</Description></RegistrationInfo><Triggers><LogonTrigger><Enabled>true</Enabled></LogonTrigger></Triggers><Principals><Principal id=\"A\"><UserId>S-1-5-18</UserId><LogonType>InteractiveToken</LogonType></Principal></Principals><Actions Context=\"A\">"
		+ string.Concat(Enumerable.Range(1, 5).Select(i => Fake.Exec("powershell.exe", "-w hidden -step " + i + " -c " + (i == 2 ? new string('x', 900) + " end" : "\"Get-Date\"")))) + "</Actions></Task>";

	// The form of a new one: the moment is what its fields say, whatever was chosen before.
	private static void Form(AppsDiagnostics.Test t)
	{
		TskWindow w = t.Show(new TskWindow(host: new Fake()), 1100.0, 760.0);
		w.Live(false);
		t.Until(() => w.QaNames.Count > 0);
		void Open() => w.NewOne(new TskNew { Name = "x", File = "x.exe" });
		void When(string word) => w.QaPart<RegTick>(word).IsChecked = true;
		void Write(string field, string text) => w.QaPart<TextBox>(field).Text = text;
		bool Can() => w.QaPart<FilesButton>("Make this task (Enter)").IsEnabled;
		const string day = "Day, as 2027-01-31", time = "Time, as 09:00";
		DateTime tomorrow = DateTime.Today.AddDays(1.0), far = DateTime.Today.AddDays(45.0);
		TimeSpan late = DateTime.Now.TimeOfDay < TimeSpan.FromHours(23.5) ? new TimeSpan(23, 59, 0) : new TimeSpan(0, 1, 0);

		Open();
		When("Once");
		Write(day, far.ToString("yyyy-MM-dd"));
		bool once = w.QaNew.At == far.AddHours(9.0) && Can();
		When("Every day");
		t.Check("a day written for \"Once\" does not hold back \"Every day\"", once && w.QaNew.At == TskNew.Coming(TimeSpan.FromHours(9.0)) && w.QaNew.At <= DateTime.Now.AddDays(1.0) && Can(), w.QaNew.At.ToString("s"));
		Open();
		When("Every day");
		Write(time, late.ToString("hh\\:mm"));
		bool soon = w.QaNew.At == TskNew.Coming(late);
		When("Once");
		t.Check("\"Once\" means the day that is shown", soon && w.QaNew.At == tomorrow + late && w.QaPart<TextBox>(day).Text == tomorrow.ToString("yyyy-MM-dd") && Can(), w.QaNew.At.ToString("s"));
		Open();
		When("Once");
		Write(day, "soon");
		bool wrong = !Can() && w.QaCover.Any(s => s.StartsWith("Write the day", StringComparison.Ordinal));
		When("Every day");
		bool free = Can();
		Write(time, "nine");
		t.Check("a day that is not shown holds nothing up", wrong && free && !Can() && w.QaCover.Contains("Write the time as 09:00."));
		// filled in, and then somebody takes his time
		Open();
		When("Once");
		bool can = Can();
		w.QaNew.At = DateTime.Now.AddSeconds(-1.0);
		can &= Can();
		w.Make();
		t.Check("when its time has passed meanwhile that is said", can && !Can() && w.QaCover.Contains("This time is over."), string.Join(" | ", w.QaCover.TakeLast(5)));
		// (the new window is not opened here: it is asked what it would be given, and whether this one would stay)
		(string? place, bool work) = w.QaAsAdmin;
		Press(w.QaPart<FilesButton>("Back to the list (Esc)"));
		w.Reveal(@"\Contoso Update");
		t.Check("what is filled in is not thrown away for a window with more rights", place == null && work && w.QaAsAdmin == (@"\Contoso Update", false), place + " " + work + " " + w.QaAsAdmin);
		w.Close();
		// (a start that is over would be made up for at once)
		TskNew n = new TskNew { Name = "x", File = "x.exe", When = TskNew.Daily, At = DateTime.Today.AddDays(-3.0).AddHours(9.0) };
		string xml = n.Xml("me");
		t.Check("a daily one begins the next time it comes", xml.Contains("<StartBoundary>" + TskNew.Coming(TimeSpan.FromHours(9.0)).ToString("s")) && TskNew.Coming(DateTime.Now.TimeOfDay.Add(TimeSpan.FromSeconds(-5.0))) > DateTime.Now);
	}

	// Switched off elsewhere after it was read here.
	private static void Apart(AppsDiagnostics.Test t)
	{
		TskBook.QaKept!.Clear();
		Fake f = new Fake();
		TskWindow w = t.Show(new TskWindow(host: f), 1100.0, 760.0);
		w.Live(false);
		t.Until(() => w.QaNames.Count > 0);
		lock (f.All)
		{
			f.All[@"\Contoso Update"].State = TskTask.Off;
		}
		w.Reveal(@"\Contoso Update");
		bool old = w.QaOf(@"\Contoso Update").State == "Ready";
		w.Turn(false);
		t.Check("one that was off already is not called changed here", old && t.Until(() => w.QaOf(@"\Contoso Update").State == "Off") && w.QaParts["Changed here"] == 0 && TskBook.Before().Count == 0 && f.Did.Count == 0, w.QaCard);
		w.Close();
		t.Rest(50);
	}

	// Lines of the deleted ones that name no file: the list comes all the same.
	private static void Damaged(AppsDiagnostics.Test t)
	{
		TskBook.QaKept!.Clear();
		TskBook.QaKept[Path.Combine(TskBook.Folder, "deleted.txt")] = "2027-01-01T10:00:00|5|||\\Without a name\r\n2027-01-01T11:00:00|5|C:\\x\0y.xml||\\With a zero";
		TskWindow w = t.Show(new TskWindow(host: new Fake()), 1100.0, 760.0);
		w.Live(false);
		bool there = t.Until(() => w.QaNames.Count == 11) && w.QaParts["Deleted here"] == 2;
		w.To(TskWindow.G.Gone);
		w.Restore(new List<TskWindow.Tsk> { w.QaOf(@"\Without a name") });
		t.Check("a line without the name of its copy does not keep the tasks away", there && t.Until(() => w.QaCard.Contains("its copy cannot be read")), w.QaNames.Count + " " + w.QaCard);
		w.Close();
		// (the same with files, which is only read)
		var kept = TskBook.QaKept;
		TskBook.QaKept = null;
		int no = 0;
		foreach (string name in new[] { "", "C:\\x\0y.xml" })
		{
			try { TskBook.Text(name); } catch (ArgumentException) { no++; }
		}
		TskBook.QaKept = kept;
		t.Check("as it is with files", no == 2);
		t.Rest(50);
	}

	// ----- the window over the tasks of this PC

	private static void Actual(AppsDiagnostics.Test t)
	{
		// (the quickest of three counts, or of up to ten while others are busy on this PC)
		(double Made, double Full) best = (double.MaxValue, double.MaxValue);
		for (int i = 0; i < 3 || i < 10 && best.Full >= 500.0; i++)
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
		TskBook.QaKept!.Clear();
		foreach (bool dark in new[] { true, false })
		{
			_shots.Styles(dark, (k, g) => new TskWindow(null, k, g, new Fake()), w =>
			{
				TskWindow s = (TskWindow)w;
				s.Live(false);
				t.Until(() => s.QaNames.Count > 0);
				s.Reveal(@"\Contoso Update");
				t.Rest(60);
			}, 1320.0, 860.0);
			_shots.Save(dark ? "dark" : "light", 2);
		}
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
		_shots.Add(w, "failed");
		w.Reveal(@"\Microsoft\Windows\UpdateOrchestrator\Schedule Scan");
		w.Turn(false);
		t.Rest(60);
		_shots.Add(w, "question");
		w.QaAnswer("Cancel");
		w.QaPick(@"\Contoso Update", @"\Fabrikam\Nightly backup", @"\Fabrikam\Sync at sign-in", @"\Fabrikam\Old report");
		t.Rest(60);
		_shots.Add(w, "several");
		w.NewOne(new TskNew { Name = "Evening backup", File = @"C:\Program Files\Fabrikam\backup.exe", Arguments = "--all", When = TskNew.Once, Highest = true });
		t.Rest(60);
		_shots.Add(w, "new");
		w.Close();
		TskWindow real = Mac(new TskReal());
		real.Into(@"\Microsoft\Windows");
		t.Rest(300);
		real.Reveal(real.QaNames.FirstOrDefault(n => n.EndsWith("ScheduledDefrag", StringComparison.OrdinalIgnoreCase)) ?? real.QaNames[0]);
		t.Rest(100);
		_shots.Add(real, "real");
		real.Close();
		TskWindow small = Mac(null, 820.0, 460.0);
		small.Reveal(@"\Contoso Update");
		t.Rest(60);
		_shots.Add(small, "small");
		small.Close();
		_shots.Save("pages", 2);
		foreach (StyleKind k in new[] { StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 })
		{
			TskWindow n = t.Show(new TskWindow(null, k, false, new Fake()), 1100.0, 760.0);
			t.Until(() => n.QaNames.Count > 0);
			n.NewOne();
			t.Rest(60);
			_shots.Add(n, "new " + k);
			n.Close();
		}
		// one that was deleted, and one that comes from a file
		string file = Path.Combine(t.Out, "Brought in.xml");
		foreach ((StyleKind k, double wide, double high) in new[] { (StyleKind.Mac, 1100.0, 760.0), (StyleKind.Mac, 820.0, 460.0), (StyleKind.Windows11, 1100.0, 760.0), (StyleKind.Windows81, 1100.0, 760.0) })
		{
			TskBook.QaKept.Clear();
			TskWindow x = t.Show(new TskWindow(null, k, k == StyleKind.Mac, new Fake()), wide, high);
			x.Live(false);
			t.Until(() => x.QaNames.Count > 0);
			x.Reveal(@"\Fabrikam\Nightly backup");
			x.Delete();
			x.QaAnswer("Delete");
			t.Until(() => x.QaParts["Deleted here"] == 1);
			x.Reveal(TskBook.All()[0].File);
			t.Rest(60);
			_shots.Add(x, "deleted " + k);
			x.Import(file);
			t.Until(() => x.QaCover.Count > 0);
			t.Rest(60);
			_shots.Add(x, "from a file " + k);
			x.Close();
		}
		_shots.Save("more", 3);
	}
}
