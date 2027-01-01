#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using Starts = Win81Layer.ServiceTable.Starts;

namespace Win81Layer;

// Reads the real services of this PC and changes only ones that do not exist.
internal static class SvcDiagnostics
{
	// Services that live in this class alone. They keep to the rules of the real ones: what is needed must run, and what is stopped with others running on it refuses.
	internal sealed class Fake : ISvcHost
	{
		internal sealed class One
		{
			internal string Name = "", Title = "", About = "", Path = "", Company = "", Template = "";

			internal int State = 1, Takes, Start = 2;   // Start as in ServiceTable.StartWords

			internal int Made;   // of a copy that somebody got at the sign-in: how it starts itself, whatever becomes of the one it was made from (that is Start)

			internal uint Pid, Exit;

			internal bool Called, Denied, Driver;

			internal string[] Needs = Array.Empty<string>();

			internal SvcRecovery Fail = new SvcRecovery();
		}

		internal readonly List<One> All = new List<One>();

		internal readonly Dictionary<string, Starts> Was = new Dictionary<string, Starts>(StringComparer.OrdinalIgnoreCase);

		internal readonly List<string> Did = new List<string>();

		internal Fake()
		{
			string w = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\System32\\";
			void Add(string name, string title, int state, int start, string about, string company = "", string path = "", string[]? needs = null, uint exit = 0u, bool called = false, int takes = 1, bool denied = false, SvcRecovery? fail = null, bool driver = false) => All.Add(new One { Name = name, Title = title, State = state, Start = start, About = about, Company = company, Path = path.Length > 0 ? path : w + "svchost.exe -k netsvcs -p", Needs = needs ?? Array.Empty<string>(), Exit = exit, Called = called, Takes = state == 4 ? takes : 0, Denied = denied, Pid = state == 4 ? (uint)(1000 + All.Count * 4) : 0u, Fail = fail ?? new SvcRecovery(), Driver = driver });
			SvcRecovery again = new SvcRecovery { Reset = 86400, Acts = new[] { (1, 60000), (1, 60000), (0, 0) } };
			Add("RpcSs", "Remote Procedure Call (RPC)", 4, 0, "The RPCSS service is the Service Control Manager for COM and DCOM servers.", takes: 0, fail: new SvcRecovery { Acts = new[] { (2, 60000) } });
			Add("Spooler", "Print Spooler", 4, 0, "This service spools print jobs and handles interaction with the printer. If you turn off this service, you won't be able to print or see your printers.", path: w + "spoolsv.exe", needs: new[] { "RpcSs" }, fail: again);
			Add("PrintNotify", "Printer Extensions and Notifications", 1, 2, "This service opens custom printer dialog boxes and handles notifications from a remote print server or a printer.", needs: new[] { "RpcSs" }, exit: 1077u);
			Add("BITS", "Background Intelligent Transfer Service", 1, 2, "Transfers files in the background using idle network bandwidth.", needs: new[] { "RpcSs" }, called: true, fail: again);
			Add("Themes", "Themes", 4, 0, "Provides user experience theme management.", fail: again);
			Add("EventLog", "Windows Event Log", 4, 0, "This service manages events and event logs.");
			Add("Schedule", "Task Scheduler", 4, 0, "Enables a user to configure and schedule automated tasks on this computer.", needs: new[] { "RpcSs", "EventLog" }, takes: 0);
			Add("WSearch", "Windows Search", 4, 1, "Provides content indexing, property caching, and search results for files, e-mail, and other content.", path: w + "SearchIndexer.exe /Embedding", needs: new[] { "RpcSs" }, fail: again);
			Add("Fax", "Fax", 1, 3, "Enables you to send and receive faxes, utilizing fax resources available on this computer or on the network.", path: w + "fxssvc.exe", needs: new[] { "Spooler" });
			Add("ContosoUpdate", "Contoso Update Service", 1, 0, "Keeps your Contoso software up to date. If this service is disabled or stopped, your Contoso software will not be kept up to date.", "Contoso Ltd.", "\"C:\\Program Files\\Contoso\\Update\\contosoupdate.exe\" /svc");
			Add("FabrikamSync", "Fabrikam Sync Engine", 1, 0, "Keeps the folders of this PC and those in the cloud the same.", "Fabrikam", "\"C:\\Program Files\\Fabrikam\\sync.exe\"", needs: new[] { "RpcSs" }, exit: 1067u, fail: new SvcRecovery { Reset = 3600, Acts = new[] { (1, 5000), (1, 30000), (3, 60000) }, Command = "\"C:\\Program Files\\Fabrikam\\repair.exe\"" });
			Add("FabrikamWatch", "Fabrikam Folder Watcher", 4, 2, "Tells the sync engine which files have changed.", "Fabrikam", "\"C:\\Program Files\\Fabrikam\\watch.exe\"", takes: 3);
			Add("FabrikamShare", "Fabrikam Sharing", 4, 0, "Lets others open the folders you share.", "Fabrikam", "\"C:\\Program Files\\Fabrikam\\share.exe\"", needs: new[] { "FabrikamWatch" });
			Add("Locked", "Northwind Licence Service", 4, 0, "Checks the licence of Northwind Studio.", "Northwind", "\"C:\\Program Files\\Northwind\\licence.exe\"", denied: true);
			Add("NwGpu", "Northwind Graphics Driver", 4, 2, "", "Northwind", w + "drivers\\nwgpu.sys", driver: true);
			Add("NwBoot", "Northwind Storage Driver", 4, -1, "", "Northwind", w + "drivers\\nwboot.sys", driver: true);
		}

		internal One Of(string name) => All.First(o => o.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

		public List<ServiceTable.Service> Read(bool drivers, bool anew)
		{
			lock (All)
			{
				return All.Where(o => o.Driver == drivers).Select(o => new ServiceTable.Service(o.Name, o.Title, o.State, o.Pid, o.Start < 0 ? "With Windows" : ServiceTable.StartWords[o.Start], "", o.Path, o.About, o.Takes, o.Driver, o.Company, o.Path.Split(" /")[0].Split(" -")[0].Trim('"'), false, o.Template)).ToList();
			}
		}

		public Dictionary<string, uint> Exits(bool drivers) => All.ToDictionary(o => o.Name, o => o.Exit, StringComparer.OrdinalIgnoreCase);

		public HashSet<string> WhenNeeded(IEnumerable<string> names) => All.Where(o => o.Called).Select(o => o.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

		private List<One> Above(string name)
		{
			List<One> all = new List<One>();
			foreach (One o in All.Where(o => o.Needs.Contains(name)))
			{
				all.AddRange(Above(o.Name));
				all.Add(o);
			}
			return all.Distinct().ToList();
		}

		public SvcMore More(ServiceTable.Service s)
		{
			One o = Of(s.Name);
			return new SvcMore { About = o.About, Command = o.Path, File = s.File, Account = o.Driver ? "" : o.Company.Length > 0 ? "LocalSystem" : @"NT AUTHORITY\LocalService", Needs = o.Needs.Select(n => (n, Of(n).Title, Of(n).State)).ToArray(), NeededBy = Above(o.Name).Select(n => (n.Name, n.Title, n.State)).ToArray(), Starters = o.Called ? new[] { "a program asks for it", "the network is there" } : Array.Empty<string>(), Recovery = o.Driver ? null : o.Fail.Copy(), Exit = o.Exit, Kind = o.Driver ? "Driver" : "Service with a process of its own", Maker = o.Company };
		}

		public (int State, int Takes)? State(string name) => (Of(name).State, Of(name).Takes);

		public int Start(string name)
		{
			One o = Of(name);
			if (o.Denied)
			{
				return 5;
			}
			if ((o.Template.Length > 0 ? o.Made : o.Start) == 3)
			{
				return 1058;
			}
			if (o.State == 4)
			{
				return 1056;
			}
			foreach (string n in o.Needs)
			{
				if (Of(n).State != 4 && Start(n) is int e and not 0)
				{
					return 1068;
				}
			}
			(o.State, o.Takes, o.Pid, o.Exit) = (4, 1, 4000u, 0u);
			Did.Add("start " + name);
			return 0;
		}

		public int Control(string name, int what)
		{
			One o = Of(name);
			if (o.Denied)
			{
				return 5;
			}
			if (o.State == 1)
			{
				return 1062;
			}
			if (what == 1)
			{
				if (Above(name).Any(a => a.State != 1))
				{
					return 1051;
				}
				(o.State, o.Takes, o.Pid) = (1, 0, 0u);
			}
			else
			{
				o.State = what == 2 ? 7 : 4;
			}
			Did.Add((what == 1 ? "stop " : what == 2 ? "pause " : "go on ") + name);
			return 0;
		}

		public Dictionary<string, Starts> Before() { lock (All) { return new Dictionary<string, Starts>(Was, StringComparer.OrdinalIgnoreCase); } }

		public string? SetStart(ServiceTable.Service s, Starts to)
		{
			One o = Of(s.Name);
			if (o.Denied)
			{
				return RegKeys.Why(RegKeys.Denied);
			}
			lock (All)
			{
				if (!Was.TryAdd(s.Book, (Starts)o.Start) && Was[s.Book] == to)
				{
					Was.Remove(s.Book);
				}
				o.Start = (int)to;
			}
			Did.Add("starts " + o.Name + " " + to);
			return null;
		}

		public SvcRecovery? Recovery(string name) => Of(name).Fail.Copy();

		public int SetRecovery(string name, SvcRecovery to)
		{
			if (Of(name).Denied)
			{
				return 5;
			}
			Of(name).Fail = to.Copy();
			return 0;
		}
	}

	internal static void Run(AppsDiagnostics.Test t)
	{
		SvcBook.QaFile = Path.Combine(t.Out, "failure.txt");
		SvcLists.QaFolder = Path.Combine(t.Out, "remembered");
		if (File.Exists(SvcBook.QaFile))
		{
			File.Delete(SvcBook.QaFile);
		}
		if (Directory.Exists(SvcLists.QaFolder))
		{
			Directory.Delete(SvcLists.QaFolder, true);
		}
		SvcOrders.Patience = 3000;
		Real(t);
		Lists(t);
		Book(t);
		Starting(t);
		Hands(t);
		Window(t);
		Each(t);
		Actual(t);
		if (!t.More.Contains("quick"))
		{
			Pictures(t);
		}
	}

	// ----- what this PC has: read only

	private static void Real(AppsDiagnostics.Test t)
	{
		SvcReal host = new SvcReal();
		t.Check("a test changes nothing of this PC", ToolRun.Testing && host.Start("Spooler") != 0 && host.Control("Spooler", 1) != 0 && host.SetRecovery("Spooler", new SvcRecovery()) != 0 && host.SetStart(ServiceTable.Read()[0], Starts.ByHand) == "tests change nothing");
		List<ServiceTable.Service> all = host.Read(false, true), drivers = host.Read(true, true);
		// (counted again in the registry, where Windows keeps them; without the patterns from which it makes those of each user)
		using Microsoft.Win32.RegistryKey book = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services")!;
		List<string> keys = book.GetSubKeyNames().Where(n => { using Microsoft.Win32.RegistryKey? k = book.OpenSubKey(n); return k?.GetValue("Type") is int type && (type & 0x30) != 0 && (type & 0xC0) != 0x40; }).ToList();
		List<string> strange = keys.Except(all.Select(s => s.Name), StringComparer.OrdinalIgnoreCase).Concat(all.Select(s => s.Name).Except(keys, StringComparer.OrdinalIgnoreCase)).ToList();
		t.Check("the services of this PC", all.Count > 100 && strange.Count <= 5, $"{all.Count} here, {keys.Count} in the registry, {all.Count(s => s.State == 4)} run; {drivers.Count} drivers, {drivers.Count(s => s.State == 4)} loaded; different: {string.Join(", ", strange)}");
		Dictionary<string, uint> exits = host.Exits(false);
		t.Check("how each one ended", all.All(s => exits.ContainsKey(s.Name)), all.Count(s => SvcFacts.Failed(s.State, exits.GetValueOrDefault(s.Name))) + " have failed: " + string.Join(", ", all.Where(s => SvcFacts.Failed(s.State, exits.GetValueOrDefault(s.Name))).Select(s => s.Name + " " + exits[s.Name])));
		HashSet<string> called = host.WhenNeeded(all.Select(s => s.Name));
		Stopwatch w = Stopwatch.StartNew();
		List<(ServiceTable.Service S, SvcMore M)> more = all.Select(s => (s, host.More(s))).ToList();
		double each = w.Elapsed.TotalMilliseconds / all.Count;
		t.Check("everything of each one", more.All(m => m.M.Command.Length > 0 && m.M.Kind.Length > 0) && more.Count(m => m.M.Recovery?.Any == true) > 50, $"{each:0.00} ms each; {more.Count(m => m.M.Recovery?.Any == true)} do something on a failure, {more.Count(m => m.M.Needs.Length > 0)} need others, {more.Count(m => m.M.NeededBy.Length > 0)} are needed, {more.Count(m => m.M.Locked)} cannot be stopped by anybody");
		List<string> odd = more.Where(m => m.M.Starters.Length > 0 != called.Contains(m.S.Name)).Select(m => m.S.Name).ToList();
		t.Check("what starts them, two ways of asking", odd.Count <= 3, called.Count + " are started when needed; different: " + string.Join(", ", odd));
		SvcMore rpc = more.First(m => m.S.Name == "RpcSs").M;
		t.Check("the one that all need", rpc.NeededBy.Length > 30 && rpc.Needs.Any(n => n.Name == "DcomLaunch" && n.State == 4) && rpc.Mine.EndsWith("rpcss.dll", StringComparison.OrdinalIgnoreCase), rpc.NeededBy.Length + " need it, " + rpc.Mine + ", " + rpc.Account);
		t.Check("who made the file", more.Count(m => m.M.Maker.Length > 0) > all.Count * 0.9, more.Count(m => m.M.Maker.Length > 0) + " of " + all.Count);
		t.Check("those that are asked about", all.Count(s => SvcCare.Of(s) != null) > 20 && all.Where(s => ServiceTable.Fixed(s) != null).All(s => SvcCare.Of(s)!.Length > 10) && all.First(s => s.Name == "RpcSs") is var r && SvcCare.Left(r) != null && SvcCare.Left(all.First(s => s.Name == "Themes")) == null);
		w.Restart();
		List<SvcFacts.Event> events = SvcFacts.Events("EventLog", all.First(s => s.Name == "EventLog").Title);
		t.Note($"events of the event log: {events.Count} in {w.ElapsedMilliseconds} ms");
		w.Restart();
		List<SvcFacts.Event> bits = SvcFacts.Events("BITS", all.FirstOrDefault(s => s.Name == "BITS")?.Title ?? "BITS");
		t.Note($"events of BITS: {bits.Count} in {w.ElapsedMilliseconds} ms{(bits.Count > 0 ? ", the newest: " + bits[0].When + " " + bits[0].Text.Split('\n')[0] : "")}");
		w.Restart();
		using SvcLoad load = new SvcLoad();
		HashSet<uint> pids = all.Where(s => s.Pid != 0u).Select(s => s.Pid).ToHashSet();
		load.Look(pids);
		t.Rest(300);
		Dictionary<uint, SvcLoad.Use> use = load.Look(pids);
		t.Check("what their processes take", use.Count == pids.Count && use.Values.All(u => u.Memory > 0L && u.Cpu >= 0.0 && u.Cpu <= 1.0), $"{use.Count} processes, {use.Values.Sum(u => u.Memory) / 1048576.0:0} MB");
	}

	// ----- as a file, and against an earlier one

	private static void Lists(AppsDiagnostics.Test t)
	{
		List<SvcLists.Entry> all = SvcLists.Of(new SvcReal().Read(false, false));
		string file = Path.Combine(t.Out, "list.csv");
		SvcLists.Save(file, all);
		List<SvcLists.Entry>? back = SvcLists.Load(file);
		t.Check("the list as a table, there and back", back != null && back.SequenceEqual(all), all.Count + " lines");
		t.Check("nothing is different from itself", SvcLists.Compare(back!, all).Count == 0);
		List<SvcLists.Entry> later = all.Where(e => e.Name != "Spooler").Select(e => e.Name == "Themes" ? e with { Starts = "Off", State = "Stopped" } : e).Append(new SvcLists.Entry("Fresh", "A fresh one", "Running", "Automatic", "", "c:\\x.exe", "")).ToList();
		List<SvcOther> diff = SvcLists.Compare(all, later);
		t.Check("what is different", diff.Count == 4 && diff.Any(d => d.What == SvcLists.New && d.Name == "Fresh") && diff.Any(d => d.What == SvcLists.Gone && d.Name == "Spooler") && diff.Count(d => d.Name == "Themes") == 2, string.Join("; ", diff.Select(d => d.What + " " + d.Name + " " + d.Field + " " + d.Was + " > " + d.Is)));
		SvcLists.Entry user = new SvcLists.Entry("CDPUserSvc_4f2a1", "x", "Running", "Automatic", "", "", "");
		t.Check("those made for each sign-in are the same ones", SvcLists.Compare(new List<SvcLists.Entry> { user }, new List<SvcLists.Entry> { user with { Name = "CDPUserSvc_91b3c" } }).Count == 0 && SvcLists.Compare(new List<SvcLists.Entry> { user with { Name = "My_Service" } }, new List<SvcLists.Entry> { user with { Name = "My_Other" } }).Count == 2);
		t.Check("any other file is not taken for a list", SvcLists.Read("hello") == null && SvcLists.Read("Name") == null && SvcLists.Read("Name;What\r\na;b") == null && SvcLists.Read("") == null);
		SvcLists.Entry nasty = new SvcLists.Entry("=cmd", "a \"b\"; c, d", "Running", "By hand", " x", "line\r\nline", "+1");
		t.Check("odd text in a table", SvcLists.Read(SvcLists.Text(new List<SvcLists.Entry> { nasty }, true)) is { Count: 1 } n && n[0] == nasty && SvcLists.Text(all, false).Split('\n').Length == all.Count + 2);
	}

	// ----- what is done on a failure, written down and put back

	private static void Book(AppsDiagnostics.Test t)
	{
		Fake f = new Fake();
		SvcRecovery was = f.Recovery("Spooler")!, to = was.With(0, SvcRecovery.Nothing).With(2, SvcRecovery.Reboot);
		string? w = SvcBook.Set(f, "Spooler", to);
		t.Check("what happens on a failure is changed and written down", w == null && f.Recovery("Spooler")!.Line == to.Line && SvcBook.Before()["Spooler"].Line == was.Line, was.Words + " > " + to.Words);
		SvcBook.Set(f, "Spooler", to.With(1, SvcRecovery.Nothing));
		t.Check("the first state is the one that is kept", SvcBook.Before()["Spooler"].Line == was.Line);
		SvcBook.Set(f, "Spooler", was);
		t.Check("as it was: nothing to remember", f.Recovery("Spooler")!.Line == was.Line && SvcBook.Before().Count == 0);
		w = SvcBook.Set(f, "Locked", to);
		t.Check("a change that Windows refuses leaves no trace", w == RegKeys.Why(RegKeys.Denied) && SvcBook.Before().Count == 0, w ?? "");
		SvcRecovery odd = new SvcRecovery { Reset = -1, Acts = new[] { (3, 1000) }, Command = "\"c:\\a b\\x.exe\" |%1", Message = "α\nb", Errors = true };
		t.Check("its line, there and back", SvcRecovery.Of(odd.Line)?.Line == odd.Line && SvcRecovery.Of("x") == null && SvcRecovery.Of("1|2|3|4|5") == null);
	}

	// ----- what is written down before a start is changed: a Windows that is only made up, and the list in memory

	private static void Starting(AppsDiagnostics.Test t)
	{
		static ServiceTable.Service One(string name, string template = "") => new ServiceTable.Service(name, name, 1, 0u, ServiceTable.StartWords[(int)Starts.Automatic], "", "", "", 0, Template: template);
		static string Text(AutoDiagnostics.Memory m, string name) => m.Files.TryGetValue(name, out byte[]? b) ? System.Text.Encoding.UTF8.GetString(b) : "";
		Dictionary<string, Starts> windows = new Dictionary<string, Starts> { ["NwOne"] = Starts.Automatic, ["NwTwo"] = Starts.Later, ["NwMail"] = Starts.ByHand };
		AutoDiagnostics.Memory kept = new AutoDiagnostics.Memory();
		string then = "";   // what was written down at the moment of the change
		int puts = 0;
		(ServiceTable.QaKept, ServiceTable.QaWindows) = (kept, (name => ServiceTable.StartWords[(int)windows[name]], (name, to) =>
		{
			(then, puts) = (Text(kept, "services.txt"), puts + 1);
			windows[name] = to;
			return null;
		}));
		try
		{
			string? w = ServiceTable.SetStart(One("NwOne"), Starts.Off);
			t.Check("how it started is written down before it is changed", w == null && then.Contains("NwOne|Automatic") && windows["NwOne"] == Starts.Off && ServiceTable.Before()["NwOne"] == Starts.Automatic, w ?? then);
			w = ServiceTable.SetStart(One("NwMail_4f2a1", "NwMail"), Starts.Off);
			t.Check("of a copy that each user has it is the one they are made from", w == null && windows["NwMail"] == Starts.Off && ServiceTable.Before()["NwMail"] == Starts.ByHand && ServiceTable.Before().Count == 2, w ?? Text(kept, "services.txt"));

			// The power went while the list was written: it has its length and nothing in it.
			byte[] zeros = new byte[kept.Files["services.txt"].Length];
			kept.Files["services.txt"] = zeros;
			puts = 0;
			w = ServiceTable.SetStart(One("NwTwo"), Starts.Off);
			string[] names = kept.Files.Keys.ToArray();
			t.Check("a damaged list is no empty one: nothing is changed and it is put aside", w != null && w.Contains("damaged") && puts == 0 && windows["NwTwo"] == Starts.Later && names.Length == 1 && names[0].StartsWith("damaged ", StringComparison.Ordinal) && kept.Files[names[0]].SequenceEqual(zeros), (w ?? "done") + " | " + string.Join(", ", names));
			w = ServiceTable.SetStart(One("NwTwo"), Starts.Off);
			t.Check("and the next try begins a new one", w == null && windows["NwTwo"] == Starts.Off && ServiceTable.Before().Count == 1 && ServiceTable.Before()["NwTwo"] == Starts.Later && kept.Files.Count == 2, w ?? Text(kept, "services.txt"));
			w = ServiceTable.SetStart(One("NwTwo"), Starts.Later);
			t.Check("as it was leaves nothing to remember", w == null && windows["NwTwo"] == Starts.Later && ServiceTable.Before().Count == 0);

			// The list of everybody and the own one of before.
			kept.Files.Clear();
			kept.Files["services.txt"] = System.Text.Encoding.UTF8.GetBytes("NwOne|Automatic\r\nNwTwo|ByHand\r\n");
			kept.Places = (_, _) => AutoShared.Everyone;
			ServiceTable.SetStart(One("NwTwo"), Starts.Off);
			w = ServiceTable.SetStart(One("NwMail_4f2a1", "NwMail"), Starts.Automatic);
			Dictionary<string, Starts> both = ServiceTable.Before();
			t.Check("what is changed now goes where every account finds it, and the older list still counts", w == null && both.Count == 3 && both["NwOne"] == Starts.Automatic && both["NwTwo"] == Starts.ByHand && Text(kept, AutoShared.Everyone + "services.txt") == "NwMail|Off\r\n", Text(kept, AutoShared.Everyone + "services.txt"));
			kept.Full = true;
			puts = 0;
			windows["NwNew"] = Starts.Automatic;
			w = ServiceTable.SetStart(One("NwNew"), Starts.Off);
			t.Check("what cannot be written down is not changed", puts == 0 && w != null, w ?? "done");
		}
		catch (KeyNotFoundException ex)
		{
			t.Check("the made up Windows knows them all", false, ex.Message);
		}
		finally
		{
			(ServiceTable.QaKept, ServiceTable.QaWindows) = (null, null);
		}
		int through = AutoShared.QaThrough;
		Fake f = new Fake();
		SvcRecovery was = f.Recovery("Spooler")!;
		SvcBook.Set(f, "Spooler", was.With(0, SvcRecovery.Nothing));
		string text = System.IO.File.ReadAllText(SvcBook.QaFile!);
		bool refused = false;
		try { SvcBook.Parsed(new string('\0', text.Length)); } catch (InvalidDataException) { refused = true; }
		t.Check("the list of what is done on a failure is written through to the disk, and a damaged one is no empty one", AutoShared.QaThrough == through + 1 && SvcBook.Parsed(text)["Spooler"].Line == was.Line && SvcBook.Parsed("").Count == 0 && refused, text.Trim());
		SvcBook.Set(f, "Spooler", was);
	}

	// ----- the drivers that this PC cannot do without

	private static void Hands(AppsDiagnostics.Test t)
	{
		static ServiceTable.Service Driver(string name, Starts start, bool filter = false) => new ServiceTable.Service(name, name, 4, 0u, ServiceTable.StartWords[(int)start], "", "", "", 1, true, "", "", filter);
		t.Check("what a Bluetooth keyboard goes through is held or asked about, unless it is off", new[] { "HidBth", "mshidumdf", "WUDFRd" }.All(n => SvcCare.Left(Driver(n, Starts.ByHand)) != null && SvcCare.Left(Driver(n, Starts.Off)) == null)
			&& new[] { "BTHUSB", "BTHPORT", "BthEnum", "BthLEEnum" }.All(n => SvcCare.Left(Driver(n, Starts.ByHand)) == null && SvcCare.Of(Driver(n, Starts.ByHand)) == SvcCare.Keyboard() && SvcCare.Of(Driver(n, Starts.Off)) == null));
		t.Check("keyboard, mouse and USB are left alone here too, unless they are off", new[] { "kbdclass", "i8042prt", "mouclass", "HidUsb", "USBXHCI", "USBHUB3", "mpsdrv" }.All(n => SvcCare.Left(Driver(n, Starts.ByHand)) != null && SvcCare.Left(Driver(n, Starts.Off)) == null) && SvcCare.Left(Driver("nwkeys", Starts.ByHand, filter: true)) != null && SvcCare.Left(Driver("nwkeys", Starts.Off, filter: true)) == null && SvcCare.Left(Driver("nwkeys", Starts.ByHand)) == null);

		ServiceTable.Forget();
		int asked = ServiceTable.QaFilters;
		List<ServiceTable.Service> services = ServiceTable.Read(), drivers = ServiceTable.Read(true);
		int once = ServiceTable.QaFilters - asked;
		ServiceTable.Read(true);
		string[] filters = drivers.Where(d => d.Filter).Select(d => d.Name + (d.Start == "With Windows" ? "" : " (" + d.Start.ToLowerInvariant() + ")")).ToArray();
		t.Check("the filters of this PC, looked up once", once == 1 && ServiceTable.QaFilters == asked + 1 && filters.Length > 2 && drivers.First(d => d.Name.Equals("kbdclass", StringComparison.OrdinalIgnoreCase)) is { Filter: true } k && ServiceTable.Fixed(k) != null && services.All(s => !s.Filter), string.Join(", ", filters) + "; left alone: " + drivers.Count(d => SvcCare.Left(d) != null) + " of " + drivers.Count);

		using Microsoft.Win32.RegistryKey book = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services")!;
		ServiceTable.Service[] each = services.Where(s => s.Template.Length > 0).ToArray();
		static int Number(string start) => start == "With Windows" ? 0 : Array.IndexOf(ServiceTable.StartWords, start) switch { 0 or 1 => 2, 2 => 3, 3 => 4, _ => -1 };
		string[] wrong = each.Where(s => { using Microsoft.Win32.RegistryKey? k = book.OpenSubKey(s.Template); return !s.Name.StartsWith(s.Template + "_", StringComparison.OrdinalIgnoreCase) || k?.GetValue("Start") is not int n || n != Number(s.Start); }).Select(s => s.Name + " " + s.Start).ToArray();
		t.Check("the copies that each user has show how the one they are made from starts", each.Length > 3 && wrong.Length == 0, each.Length + " of them: " + string.Join(", ", each.Select(s => s.Template)) + (wrong.Length > 0 ? " | " + string.Join(", ", wrong) : ""));
	}

	// ----- the window over a service that each user has a copy of

	private static void Each(AppsDiagnostics.Test t)
	{
		Fake f = new Fake();
		f.All.Add(new Fake.One { Name = "NwMail_4f2a1", Template = "NwMail", Title = "Northwind Mail_4f2a1", State = 4, Start = 0, About = "Mail for the one who is signed in.", Company = "Northwind", Path = "\"C:\\Program Files\\Northwind\\mail.exe\"", Takes = 1, Pid = 4444u });
		SvcWindow w = t.Show(new SvcWindow(host: f), 1100.0, 700.0);
		t.Until(() => w.QaNames.Count == 15);
		w.Reveal("NwMail_4f2a1");
		t.Until(() => w.QaShown == "NwMail_4f2a1");
		w.QaStarts("NwMail_4f2a1", Starts.Off);
		t.Until(() => w.QaParts["Changed here"] == 1);
		t.Check("it is known by the one it is made from, and says when it counts", f.Was.Keys.SequenceEqual(new[] { "NwMail" }) && w.QaParts["Changed here"] == 1 && w.QaCard.Contains("until the next sign-in"), string.Join(", ", f.Was.Keys) + " " + w.QaCard);

		// Until then it goes by how it was made, and is ordered about like any other.
		Fake.One copy = f.Of("NwMail_4f2a1");
		f.Did.Clear();
		w.Orders(SvcOrder.Restart);
		bool again = t.Until(() => f.Did.Count == 2 && w.QaState(copy.Name) == "Running" && w.QaCard.Contains("started again"), 3000);
		w.Orders(SvcOrder.Stop);
		t.Until(() => w.QaState(copy.Name) == "Stopped" && w.QaCard.Contains("is stopped"), 3000);
		w.Orders(SvcOrder.Start);
		bool on = t.Until(() => w.QaState(copy.Name) == "Running" && w.QaCard.Contains("is started"), 3000);
		t.Check("the copy of this sign-in is started and restarted without a question, and the \"off\" stays", again && on && f.Did.SequenceEqual(new[] { "stop NwMail_4f2a1", "start NwMail_4f2a1", "stop NwMail_4f2a1", "start NwMail_4f2a1" }) && copy.Start == 3 && f.Was["NwMail"] == Starts.Automatic, string.Join(", ", f.Did) + " | " + w.QaCard);

		// The one of the next sign-in is made off: Windows refuses, and nothing is changed for that.
		(copy.Made, copy.State, copy.Takes, copy.Pid) = (3, 1, 0, 0u);
		f.Did.Clear();
		w.Look(anew: true);
		t.Until(() => w.QaState(copy.Name) == "Stopped", 3000);
		w.Orders(SvcOrder.Start);
		bool told = t.Until(() => w.QaCard.Contains("was not started"), 3000);
		t.Check("one that was made off says when it can be started", told && w.QaCard.Contains("Choose how it starts, and after the next sign-in") && f.Did.Count == 0 && copy.Start == 3, w.QaCard);
		w.QaPutBack("NwMail_4f2a1");
		t.Check("and put back", t.Until(() => w.QaParts["Changed here"] == 0 && f.Was.Count == 0 && w.QaCard.Contains("as it was before"), 3000), w.QaCard);
		w.Orders(SvcOrder.Start);
		t.Until(() => w.QaCard.Contains("was not started"), 3000);
		t.Check("and does not send round in a circle once that is done", w.QaCard.Contains("was changed since") && !w.QaCard.Contains("Choose") && copy.Start == 0, w.QaCard);
		ServiceTable.Service one = new ServiceTable.Service("a_1", "a", 1, 0u, ServiceTable.StartWords[3], "", "", "", 0);
		t.Check("the key Start of the other page goes by the same", !one.CanStart && (one with { Template = "a" }).CanStart && (one with { Start = "By hand" }).CanStart && !(one with { Template = "a", State = 4 }).CanStart);

		// Bluetooth: somebody can want it off, and somebody else has nothing but a keyboard that hangs on it.
		f.All.Add(new Fake.One { Name = "BTHUSB", Title = "Bluetooth Radio USB Driver", State = 4, Company = "Microsoft Corporation", Path = @"C:\Windows\System32\drivers\bthusb.sys", Driver = true });
		f.All.Add(new Fake.One { Name = "WUDFRd", Title = "User-mode Driver Framework Reflector", State = 4, Company = "Microsoft Corporation", Path = @"C:\Windows\System32\drivers\wudfrd.sys", Driver = true });
		w.Show(drivers: true);
		t.Until(() => w.QaNames.Count == 4, 3000);
		w.Reveal("BTHUSB");
		t.Until(() => w.QaShown == "BTHUSB", 3000);
		bool says = w.QaPage.Contains(SvcCare.Keyboard());
		w.QaStarts("BTHUSB", Starts.Off);
		bool asks = t.Until(() => w.QaCard.Contains(SvcCare.Keyboard()), 3000) && f.Of("BTHUSB").Start == 2;
		string card = w.QaCard;
		if (!t.More.Contains("quick"))
		{
			t.Rest(60);
			t.Save(t.Shot(w), "bluetooth");
		}
		w.QaAnswer("Switch off");
		t.Check("Bluetooth is switched off after a question about the keyboard", says && asks && t.Until(() => f.Of("BTHUSB").Start == 3, 3000), card);
		t.Until(() => w.QaCard.Contains("\" is off"), 3000);   // (it says so a moment later, and would do it over what is said next)
		w.QaStarts("WUDFRd", Starts.Off);
		t.Rest(50);
		t.Check("what every keyboard of that kind goes through is not", f.Of("WUDFRd").Start == 2 && w.QaCard.Contains("Keyboard, mouse or USB"), w.QaCard);
		t.Until(() => w.QaStart("BTHUSB") == "Off", 3000);
		w.QaPutBack("BTHUSB");
		t.Until(() => w.QaStart("BTHUSB") == "By hand", 3000);
		w.QaPick("BTHUSB", "WUDFRd");
		t.Until(() => w.QaPage.Contains("2 drivers"), 3000);
		t.Check("and of several it says which", w.QaPage.Contains("Windows needs User-mode Driver Framework Reflector. " + SvcCare.Keyboard("Bluetooth Radio USB Driver")), string.Join(" | ", w.QaPage.Take(8)));
		w.Show(drivers: false);   // (the next window opens with what this one showed last)
		w.Close();
		t.Rest(50);
	}

	// ----- the window over services that do not exist

	private static void Window(AppsDiagnostics.Test t)
	{
		Fake f = new Fake();
		SvcWindow w = t.Show(new SvcWindow(host: f), 1320.0, 800.0);
		bool there = t.Until(() => w.QaNames.Count == 14);
		t.Check("the list is there", there, w.QaNames.Count + " " + w.QaCount);
		Dictionary<string, int> parts = w.QaParts;
		t.Check("before one is chosen it says what to do", w.QaPage.Any(p => p.StartsWith("Choose a service", StringComparison.Ordinal)), string.Join(" | ", w.QaPage));
		t.Check("the groups", parts["Running"] == 9 && parts["Failed"] == 1 && parts["Should be running"] == 2 && parts["Not of Windows"] == 5 && parts["Changed here"] == 0, string.Join(", ", parts.Select(p => p.Key + " " + p.Value)));
		w.QaFind("fabrikam");
		t.Check("found by name and maker", w.QaNames.Count == 3, string.Join(", ", w.QaNames));
		w.QaFind("print");
		t.Check("the name before the description", w.QaNames.Count == 2 && w.QaNames[0] == "Spooler" || w.QaNames[0] == "PrintNotify", string.Join(", ", w.QaNames));
		w.QaFind("searchindexer");
		t.Check("found by its file", w.QaNames.SequenceEqual(new[] { "WSearch" }));
		w.QaFind("");

		// one
		w.Reveal("Spooler");
		t.Until(() => w.QaShown == "Spooler");
		t.Check("one is shown with all its parts", new[] { "Print Spooler", "How it starts", "It needs", "These need it", "If it fails", "The program", "Last events" }.Count(x => w.QaPage.Contains(x)) >= 6, string.Join(" | ", w.QaPage.Take(14)));
		w.Orders(SvcOrder.Stop);
		t.Until(() => w.QaCard.Length > 0);
		t.Check("a question before one of Windows is stopped", w.QaCard.Contains("part of Windows") && f.Did.Count == 0, w.QaCard);
		w.QaAnswer("Stop");
		t.Until(() => f.Of("Spooler").State == 1 && w.QaState("Spooler") == "Stopped");
		t.Check("stopped", w.QaState("Spooler") == "Stopped" && f.Did.SequenceEqual(new[] { "stop Spooler" }), string.Join(", ", f.Did) + " " + w.QaCard);

		// with others on it
		f.Did.Clear();
		w.Reveal("FabrikamWatch");
		t.Until(() => w.QaShown == "FabrikamWatch");
		w.Orders(SvcOrder.Restart);
		t.Until(() => w.QaCard.Contains("Fabrikam Sharing"));
		t.Check("those that need it are named first", w.QaCard.Contains("\"Fabrikam Sharing\"") || w.QaCard.Contains("Fabrikam Sharing needs"), w.QaCard);
		w.QaAnswer("Restart");
		t.Until(() => f.Did.Count == 4 && w.QaCard.Contains("started again"));
		t.Check("restarted with what needs it, in the right order", f.Did.SequenceEqual(new[] { "stop FabrikamShare", "stop FabrikamWatch", "start FabrikamWatch", "start FabrikamShare" }), string.Join(", ", f.Did) + " | " + w.QaCard);

		// how it starts
		f.Did.Clear();
		w.Reveal("ContosoUpdate");
		t.Until(() => w.QaShown == "ContosoUpdate");
		w.QaStarts("ContosoUpdate", Starts.Off);
		t.Until(() => w.QaStart("ContosoUpdate") == "Off");
		t.Check("one of another maker is switched off at once", f.Of("ContosoUpdate").Start == 3 && w.QaParts["Changed here"] == 1, w.QaCard);
		t.Until(() => w.QaPage.Any(p => p.StartsWith("Changed here. Before: automatic", StringComparison.Ordinal)));
		t.Check("it says what it was", w.QaPage.Any(p => p.StartsWith("Changed here. Before: automatic", StringComparison.Ordinal)));
		w.Orders(SvcOrder.Start);
		t.Until(() => w.QaCard.Contains("is off"));
		t.Check("one that is off is not simply started", w.QaCard.Contains("is off and cannot be started"), w.QaCard);
		w.QaAnswer("Cancel");
		w.QaPutBack("ContosoUpdate");
		t.Until(() => w.QaStart("ContosoUpdate") == "Automatic" && w.QaParts["Changed here"] == 0);
		t.Check("put back", f.Of("ContosoUpdate").Start == 0 && f.Was.Count == 0);
		t.Until(() => w.QaCard.Contains("as it was before"));   // (it says so a moment later, and would do it over what is said next)
		w.QaStarts("Themes", Starts.Off);
		t.Until(() => w.QaCard.Length > 0 && w.QaCard.Contains("Themes"));
		t.Check("one of Windows is asked about", w.QaCard.Contains("part of Windows") && f.Of("Themes").Start == 0, w.QaCard);
		w.QaAnswer("Cancel");
		w.QaStarts("RpcSs", Starts.Off);
		t.Rest(50);
		t.Check("the ones Windows cannot do without are left alone", f.Of("RpcSs").Start == 0 && w.QaCard.Contains("does not start without"), w.QaCard);

		// without the rights
		ToolRun.QaCanRise = true;
		w.Reveal("Locked");
		t.Until(() => w.QaShown == "Locked");
		w.Orders(SvcOrder.Stop);
		t.Until(() => w.QaCard.Contains("administrator"));
		t.Check("without the rights the administrator is offered", w.QaCard.Contains("as administrator") && w.QaCard.Contains("Northwind"), w.QaCard);
		w.QaAnswer("Cancel");
		ToolRun.QaCanRise = null;

		// failures
		w.Reveal("Themes");
		t.Until(() => w.QaShown == "Themes");
		SvcRecovery now = f.Recovery("Themes")!;
		w.QaFails("Themes", now.With(2, SvcRecovery.Again, 30000));
		t.Until(() => w.QaParts["Changed here"] == 1);
		t.Check("what happens on a failure is changed in the window", f.Recovery("Themes")!.At(2) == (1, 30000) && w.QaParts["Changed here"] == 1);
		w.QaPutBack("Themes");
		t.Until(() => w.QaParts["Changed here"] == 0);
		t.Check("and put back", f.Recovery("Themes")!.Line == now.Line);

		// several
		f.Did.Clear();
		w.QaPick("FabrikamWatch", "FabrikamShare", "ContosoUpdate");
		t.Check("several are shown together", w.QaPage.Contains("3 services"), string.Join(" | ", w.QaPage.Take(6)));
		w.Orders(SvcOrder.Stop);
		t.Until(() => f.Did.Count == 2);
		t.Check("several are stopped together", f.Did.SequenceEqual(new[] { "stop FabrikamShare", "stop FabrikamWatch" }), string.Join(", ", f.Did) + " " + w.QaCard);
		t.Until(() => w.QaState("FabrikamWatch") == "Stopped");

		// remembered, and compared
		w.Remember();
		t.Until(() => SvcLists.Remembered(false).Count == 1);
		f.Of("FabrikamWatch").Start = 3;
		f.All.RemoveAll(o => o.Name == "Fax");
		w.Look(anew: true);
		t.Until(() => w.QaNames.Count == 13);
		w.Compare(SvcLists.Remembered(false)[0].File, "earlier");
		t.Until(() => w.QaCompared.Count > 0);
		t.Check("compared with how it was", w.QaCompared.Count == 2 && w.QaCompared.Contains("Gone Fax") && w.QaCompared.Contains("Changed FabrikamWatch"), string.Join(", ", w.QaCompared));
		w.Reveal("FabrikamWatch");

		// drivers
		w.Show(drivers: true);
		t.Until(() => w.QaNames.Count == 2);
		t.Check("the drivers", w.QaNames.Count == 2 && w.QaParts["Not of Windows"] == 2);
		w.Show(drivers: false);

		// quiet
		w.Live(false);
		GC.Collect();
		GC.WaitForPendingFinalizers();   // (the text boxes of the pages shown before say goodbye when they are collected: that is not this window at rest)
		t.Rest(400);
		(double rest, string what) = QuietCount.During(300, 2500);
		t.Check("nothing moves while it rests", rest < 3.0, $"{rest:0.0} a second {what}");
		w.Close();
		t.Rest(50);
	}

	// ----- the window over the services of this PC

	private static void Actual(AppsDiagnostics.Test t)
	{
		// (the quickest of three counts: others may be busy on this PC)
		(double Made, double Full) best = (double.MaxValue, double.MaxValue);
		for (int i = 0; i < 3; i++)
		{
			Stopwatch c = Stopwatch.StartNew();
			SvcWindow w = new SvcWindow();
			// (not through the test's own Show, which waits a little)
			(w.WindowStartupLocation, w.Left, w.Top, w.ShowActivated, w.ShowInTaskbar, w.Width, w.Height) = (WindowStartupLocation.Manual, -6000.0, -6000.0, false, false, 1320.0, 800.0);
			w.Show();
			w.UpdateLayout();
			double made = c.Elapsed.TotalMilliseconds;
			t.Until(() => w.QaNames.Count > 0);
			double full = c.Elapsed.TotalMilliseconds;
			best = (Math.Min(best.Made, made), Math.Min(best.Full, full));
			t.Note($"opening: window in {made:0} ms, list in {full:0} ms (read in {w.QaRead:0} ms), {w.QaNames.Count} services");
			if (i == 2)
			{
				c.Restart();
				w.QaFind("windows");
				t.Note($"a search: {c.Elapsed.TotalMilliseconds:0.0} ms, {w.QaNames.Count} found");
				w.QaFind("");
				Process me = Process.GetCurrentProcess();
				w.Live(true);
				t.Rest(700);
				TimeSpan cpu = me.TotalProcessorTime;
				c.Restart();
				t.Rest(8000);
				me.Refresh();
				t.Note($"while it is in front, with a look every 2 s: {(me.TotalProcessorTime - cpu).TotalMilliseconds / c.Elapsed.TotalMilliseconds * 100.0:0.00} % of one core, one look {w.QaRead:0.0} ms");
				w.Live(false);
			}
			w.Close();
			t.Rest(50);
		}
		t.Check("it opens at once", best.Made < 200.0 && best.Full < 500.0, $"window in {best.Made:0} ms, list in {best.Full:0} ms");
	}

	private static void Pictures(AppsDiagnostics.Test t)
	{
		t.Pictures((k, g) => new SvcWindow(null, k, g, new Fake()), w =>
		{
			SvcWindow s = (SvcWindow)w;
			t.Until(() => s.QaNames.Count > 0);
			s.Reveal("Spooler");
			t.Until(() => s.QaShown == "Spooler");
			t.Rest(60);
		}, 1320.0, 860.0);
		SvcWindow Mac(ISvcHost? host = null) => t.Show(new SvcWindow(null, StyleKind.Mac, true, host ?? new Fake()), 1320.0, 860.0);
		SvcWindow w = Mac();
		t.Until(() => w.QaNames.Count > 0);
		w.Reveal("FabrikamSync");
		t.Until(() => w.QaShown == "FabrikamSync");
		t.Rest(60);
		t.Save(t.Shot(w), "failed");
		w.QaScroll(900.0);
		t.Rest(60);
		t.Save(t.Shot(w), "failed-below");
		w.Reveal("FabrikamWatch");
		t.Until(() => w.QaShown == "FabrikamWatch");
		w.Orders(SvcOrder.Stop);
		t.Until(() => w.QaCard.Length > 0);
		t.Rest(60);
		t.Save(t.Shot(w), "question");
		w.QaAnswer("Cancel");
		w.QaPick("FabrikamWatch", "FabrikamShare", "ContosoUpdate", "Themes");
		t.Rest(60);
		t.Save(t.Shot(w), "several");
		w.Close();
		SvcWindow real = Mac(new SvcReal());
		t.Until(() => real.QaNames.Count > 0);
		real.Reveal("RpcSs");
		t.Until(() => real.QaShown == "RpcSs");
		t.Rest(400);
		t.Save(t.Shot(real), "real");
		real.Reveal("EventLog");
		t.Until(() => real.QaShown == "EventLog");
		real.QaReadEvents();
		t.Until(() => real.QaPage.Contains("Read again") || real.QaHasEvents, 9000);
		real.QaScroll(5000.0);
		t.Rest(100);
		t.Save(t.Shot(real), "events");
		real.Close();
		SvcWindow small = t.Show(new SvcWindow(null, StyleKind.Mac, true, new Fake()), 820.0, 460.0);
		t.Until(() => small.QaNames.Count > 0);
		small.Reveal("Spooler");
		t.Until(() => small.QaShown == "Spooler");
		t.Rest(60);
		t.Save(t.Shot(small), "small");
		t.Save(t.Shot(small, 2.25), "small-225");
		small.Close();
	}
}
