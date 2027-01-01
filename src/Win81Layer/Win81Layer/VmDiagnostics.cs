#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Win81Layer;

// --appstest <folder> vm: what really changes Windows, tried for real. Only in a virtual machine that says so itself; on any
// other PC it ends before it has touched anything.
internal static class VmDiagnostics
{
	internal static bool IsVirtual => Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "SystemProductName", null) as string == "Virtual Machine" && Environment.GetEnvironmentVariable("WIN81LAYER_VM") == "1";

	internal static bool Running { get; private set; }

	internal static void Run(AppsDiagnostics.Test t)
	{
		if (!IsVirtual)
		{
			t.Check("this is a virtual machine", false, "nothing was touched");
			return;
		}
		Running = true;
		if (t.More.Length == 0)
		{
			Policies(t);
			Service(t);
			return;
		}
		if (t.More[0] == "pictures")
		{
			Pictures(t);
			return;
		}
		if (t.More[0] == "defender")
		{
			Defender(t);
			return;
		}
		if (t.More[0] == "ask")
		{
			Clipboard_(t);
			return;
		}
		Services(t);
		Tasks(t);
		AutoVm.Run(t, (exe, line) => Tool(exe, line));
	}

	// What Defender leaves out, with the real one: its state, one folder in, read back, out again, read back.
	private static void Defender(AppsDiagnostics.Test t)
	{
		bool was = SettingsStore.ReadOnlyDiagnostics;
		SettingsStore.ReadOnlyDiagnostics = false;
		string folder = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "Alchemy test " + Guid.NewGuid().ToString("N").Substring(0, 8));
		try
		{
			DefendReal real = new DefendReal();
			t.Check("Defender is the antivirus here", real.Works());
			string[]? before = real.List();
			t.Check("its list can be read", before != null, before == null ? "administrator rights?" : string.Join(", ", before));
			Directory.CreateDirectory(folder);
			DefendSaid said = Defend.Do(real, add: true, new[] { folder }, DefendPlaces.Here);
			t.Check("left out, and read back", said.Answer == DefendAnswer.Done && said.List!.Contains(folder, StringComparer.OrdinalIgnoreCase), said.Answer + " " + said.Why);
			said = Defend.Do(real, add: false, new[] { folder }, DefendPlaces.Here);
			t.Check("checked again, and read back", said.Answer == DefendAnswer.Done, said.Answer + " " + said.Why);
			t.Check("the list is as it was", before != null && real.List() is { } now && now.OrderBy(x => x).SequenceEqual(before.OrderBy(x => x)));
			t.Check("the folder of Windows is refused", Defend.Do(real, add: true, new[] { Environment.SystemDirectory }, DefendPlaces.Here).Answer == DefendAnswer.Refused);
			// and the same through the helper, as from a menu
			said = DefendHelper.Ask(DefendHelper.Add, new[] { folder });
			t.Check("through the helper", said.Answer == DefendAnswer.Done && said.List?.Contains(folder, StringComparer.OrdinalIgnoreCase) == true, said.Answer + " " + said.Why);
			said = DefendHelper.Ask(DefendHelper.Remove, new[] { folder });
			t.Check("and back", said.Answer == DefendAnswer.Done && said.List?.Contains(folder, StringComparer.OrdinalIgnoreCase) == false, said.Answer + " " + said.Why);
		}
		finally
		{
			try { Directory.Delete(folder); } catch (IOException) { }
			SettingsStore.ReadOnlyDiagnostics = was;
		}
	}

	// What waits on the clipboard for a chat, and what was there before, with the clipboard of Windows. Nothing is opened.
	private static void Clipboard_(AppsDiagnostics.Test t)
	{
		AskDesk desk = AskDesk.Real;
		System.Windows.DataObject had = new System.Windows.DataObject();
		had.SetData(System.Windows.DataFormats.UnicodeText, "what was there \u03b1");
		had.SetData(System.Windows.DataFormats.Html, "Version:0.9\r\nStartHTML:0000000000\r\n<b>what</b>");
		System.Windows.Clipboard.SetDataObject(had, copy: true);
		AskKept kept = desk.Keep();
		t.Check("kept: words and their form", kept is { Lost: false, Secret: false } && kept.All.Count >= 2, kept.All.Count.ToString());
		uint n = desk.Put(null, new[] { Environment.SystemDirectory + "\\notepad.exe" });
		t.Check("a file waits", n != 0 && System.Windows.Clipboard.ContainsFileDropList() && System.Windows.Clipboard.GetFileDropList()[0]!.EndsWith("notepad.exe", StringComparison.OrdinalIgnoreCase) && !System.Windows.Clipboard.ContainsText());
		t.Check("and goes again", desk.GiveBack(kept, n) && System.Windows.Clipboard.GetText() == "what was there \u03b1" && System.Windows.Clipboard.ContainsText(System.Windows.TextDataFormat.Html) && !System.Windows.Clipboard.ContainsFileDropList());
		n = desk.Put("words", null);
		t.Check("words of ours are not for the other PCs of the user", System.Windows.Clipboard.GetData("CanUploadToCloudClipboard") is MemoryStream { Length: 4 } no && no.ToArray().All(b => b == 0));
		System.Windows.Clipboard.SetText("newer");
		t.Check("something newer stays", !desk.GiveBack(kept, n) && System.Windows.Clipboard.GetText() == "newer");
		System.Windows.DataObject secret = new System.Windows.DataObject();
		secret.SetData(System.Windows.DataFormats.UnicodeText, "a password");
		secret.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[] { 1, 0, 0, 0 }));
		System.Windows.Clipboard.SetDataObject(secret, copy: true);
		t.Check("a password is not kept", desk.Keep() is { Secret: true, Empty: true });
	}

	// The user's own desktop picture, with Windows itself: it comes back also when its file is gone, and a plain colour too.
	private static void Pictures(AppsDiagnostics.Test t)
	{
		bool was = SettingsStore.ReadOnlyDiagnostics;
		SettingsStore.ReadOnlyDiagnostics = false;
		try
		{
			string mine = Path.Combine(t.Out, "mine.jpg"), two = Path.Combine(t.Out, "two.jpg");
			foreach ((string file, int art) in new[] { (mine, 1), (two, 3) })
			{
				System.Windows.Media.Imaging.JpegBitmapEncoder jpg = new System.Windows.Media.Imaging.JpegBitmapEncoder();
				jpg.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(OwnArt.Picture(OwnArt.All[art], 1280, 720)));
				using FileStream to = File.Create(file);
				jpg.Save(to);
			}
			string[] ours = WebPictures.All().Select(i => i.Path).ToArray();
			t.Check("the collection is in its place", ours.Length > 0, ours.Length + " in " + WebPictures.Folder);
			// (Windows tells of a new picture some time after it took it, in a slow machine seconds later: what has stayed the same for a while counts)
			string Now()
			{
				string last = "";
				for (long from = Environment.TickCount64, since = from; Environment.TickCount64 - from < 9000 && Environment.TickCount64 - since < 1500; System.Threading.Thread.Sleep(100))
				{
					string is_ = string.Join(" ", DesktopWallpaperApi.Capture(out _).Monitors.Select(m => m.Path));
					if (is_ != last)
					{
						(last, since) = (is_, Environment.TickCount64);
					}
				}
				return last;
			}
			string One(Action before)
			{
				string a = ours.Length > 0 ? OwnArt.SetFile(ours[0]) : OwnArt.Set(OwnArt.All[0]);
				string shown = Now();
				before();
				Now();
				string b = OwnArt.PutBack();
				return (a + b).Length > 0 ? "said: " + a + b : shown == Now() ? "nothing changed: " + shown : "";
			}
			if (t.More.Length > 1)   // (only one of ours on the desktop, for the uninstaller)
			{
				t.Check("one of ours on the desktop", ours.Length > 1 && OwnArt.SetFile(ours[^1]).Length == 0 && OwnArt.IsOurs(Now()), Now());
				return;
			}
			DesktopWallpaperApi.SetAll(mine);
			Now();
			string said = One(() => { });
			t.Check("an own picture comes back", said == "" && Now().Equals(mine, StringComparison.OrdinalIgnoreCase), said + " " + Now());
			DesktopWallpaperApi.SetAll(two);
			Now();
			File.Delete(two);
			said = One(() => { });
			t.Check("an own picture whose file is gone comes back", said == "" && Now().StartsWith(OwnArt.UserFolder, StringComparison.OrdinalIgnoreCase) && File.Exists(Now()), said + " " + Now());
			DesktopWallpaperApi.SetAll(mine);
			Now();
			said = One(() => DesktopWallpaperApi.SetPicture(mine));
			t.Check("what was chosen since stays", Now().Equals(mine, StringComparison.OrdinalIgnoreCase), said + " " + Now());
			DesktopWallpaperApi.SetPlain();
			string plain = Now();
			said = One(() => { });
			t.Check("a plain colour comes back", said == "" && plain.Trim().Length == 0 && Now() == plain, said + " [" + plain + "] [" + Now() + "]");
		}
		finally
		{
			SettingsStore.ReadOnlyDiagnostics = was;
		}
	}

	// The window of the services, with the ones of this machine.
	private static void Services(AppsDiagnostics.Test t)
	{
		const string name = "Spooler";
		SvcBook.QaFile = Path.Combine(t.Out, "failure.txt");
		ServiceTable.QaJournal = Path.Combine(t.Out, "starts.txt");
		SvcReal host = new SvcReal();
		SvcWindow w = t.Show(new SvcWindow(name, StyleKind.Mac, false, host));
		try
		{
			string Is() => Tool("sc.exe", "query " + name);
			string Asked(SvcOrder order, string answer)
			{
				string before = w.QaCard;
				w.Orders(order);
				t.Until(() => w.QaCard.Length > 0 && w.QaCard != before);
				string said = w.QaCard;
				if (said.Contains("part of Windows") || said.Contains("needs"))
				{
					w.QaAnswer(answer);
				}
				return said;
			}
			t.Check("the service is shown", t.Until(() => w.QaShown == name && w.QaState(name) == "Running", 20000), w.QaState(name));
			t.Save(t.Shot(w), "services");
			string said = Asked(SvcOrder.Stop, "Stop");
			t.Check("stopped", t.Until(() => w.QaState(name) == "Stopped", 40000) && Is().Contains("STOPPED"), said + " | " + w.QaCard);
			w.Orders(SvcOrder.Start);
			t.Check("started", t.Until(() => w.QaState(name) == "Running", 40000) && Is().Contains("RUNNING"), w.QaCard);
			string pid = Tool("sc.exe", "queryex " + name);
			said = Asked(SvcOrder.Restart, "Restart");
			t.Check("started again", t.Until(() => w.QaCard.Contains("started again"), 40000) && Is().Contains("RUNNING") && Tool("sc.exe", "queryex " + name) != pid, said + " | " + w.QaCard);

			string was = Tool("sc.exe", "qc " + name);
			w.QaStarts(name, ServiceTable.Starts.ByHand);
			if (t.Until(() => w.QaCard.Contains("part of Windows"), 1500))
			{
				w.QaAnswer("By hand");
			}
			t.Check("starts by hand", t.Until(() => Tool("sc.exe", "qc " + name).Contains("DEMAND_START"), 6000), w.QaCard);
			t.Until(() => w.QaParts["Changed here"] == 1);
			w.QaPutBack(name);
			t.Check("and as before", t.Until(() => Tool("sc.exe", "qc " + name) == was, 6000), Tool("sc.exe", "qc " + name));

			t.Until(() => w.QaParts["Changed here"] == 0);
			string fails = Tool("sc.exe", "qfailure " + name);
			SvcRecovery now = host.Recovery(name)!;
			w.QaFails(name, now.With(2, SvcRecovery.Again, 30000));
			t.Check("what happens on a failure", t.Until(() => Tool("sc.exe", "qfailure " + name) != fails, 6000), Tool("sc.exe", "qfailure " + name));
			t.Until(() => w.QaParts["Changed here"] == 1);
			w.QaPutBack(name);
			t.Check("and as before, the failure", t.Until(() => Tool("sc.exe", "qfailure " + name) == fails, 6000) && host.Recovery(name)!.Line == now.Line, Tool("sc.exe", "qfailure " + name));
			t.Check("nothing is left to remember", t.Until(() => w.QaParts["Changed here"] == 0), w.QaParts["Changed here"].ToString());
		}
		finally
		{
			w.Close();
			(SvcBook.QaFile, ServiceTable.QaJournal) = (null, null);
		}
	}

	// The window of the tasks: one of our own is made, run, switched, deleted and put back; one of Windows is switched off and on.
	private static void Tasks(AppsDiagnostics.Test t)
	{
		const string one = "\\Alchemy test", defrag = @"\Microsoft\Windows\Defrag\ScheduledDefrag";
		TskBook.QaFolder = Path.Combine(t.Out, "tasks");
		TskWindow w = t.Show(new TskWindow(null, StyleKind.Mac, false, new TskReal()));
		string Ask(string line) => Tool("schtasks.exe", line + " /tn \"" + one + "\"");
		try
		{
			t.Check("the tasks are there", t.Until(() => w.QaNames.Contains(defrag), 20000), w.QaNames.Count + " tasks");
			w.NewOne(new TskNew { Name = one.Substring(1), File = Path.Combine(Environment.SystemDirectory, "PING.EXE"), Arguments = "-n 4 127.0.0.1", When = TskNew.Once, At = DateTime.Today.AddDays(3.0).AddHours(9.0) });
			w.Make();
			t.Check("made", t.Until(() => w.QaShown == one, 8000) && Ask("/query").StartsWith("0", StringComparison.Ordinal), w.QaCard + " | " + Ask("/query"));
			t.Save(t.Shot(w), "task");
			w.Run();
			bool runs = t.Until(() => w.QaOf(one).T.State == TskTask.Running, 6000);
			t.Check("run, and its end is seen", runs && t.Until(() => w.QaOf(one).T.State == TskTask.Ready, 20000) && w.QaOf(one).T.Result == 0u, "ran " + runs + ", " + w.QaOf(one).T.Result + " | " + w.QaCard);
			w.Run();
			t.Until(() => w.QaOf(one).T.State == TskTask.Running, 6000);
			w.Halt();
			t.Check("stopped", t.Until(() => w.QaOf(one).T.State == TskTask.Ready && w.QaOf(one).Doing == null, 2500), w.QaCard);
			w.Turn(false);
			t.Check("switched off", t.Until(() => w.QaOf(one).State == "Off", 6000) && Ask("/query").Contains("Disabled"), w.QaCard);
			w.PutBack(new List<TskWindow.Tsk> { w.QaOf(one) });
			t.Check("and as before", t.Until(() => w.QaOf(one).State == "Ready", 6000) && Ask("/query").Contains("Ready"), w.QaCard);
			string xml = Ask("/query /xml");
			w.Delete();
			t.Until(() => w.QaCard.Contains("can be put back"));
			w.QaAnswer("Delete");
			t.Check("deleted", t.Until(() => w.QaParts["Deleted here"] == 1, 6000) && !Ask("/query").StartsWith("0", StringComparison.Ordinal), w.QaCard);
			w.To(TskWindow.G.Gone);
			w.QaPick(one);
			w.Restore(new List<TskWindow.Tsk> { w.QaOf(one) });
			bool back = t.Until(() => w.QaParts["Deleted here"] == 0, 6000);
			string again = Ask("/query /xml");
			t.Check("put back, the same to the letter", back && again == xml, w.QaCard + (again == xml ? "" : " | " + xml + " | " + again));
			w.To(TskWindow.G.All);

			w.Reveal(defrag);
			string was = Tool("schtasks.exe", "/query /xml /tn \"" + defrag + "\"");
			w.Turn(false);
			if (t.Until(() => w.QaCard.Length > 0 && w.QaOf(defrag).State != "Off", 1500))
			{
				t.Note("asked: " + w.QaCard);
				w.QaAnswer("Switch off");
			}
			bool off = t.Until(() => w.QaOf(defrag).State == "Off", 6000);
			w.PutBack(new List<TskWindow.Tsk> { w.QaOf(defrag) });
			t.Check("one of Windows goes off and comes back", off && t.Until(() => w.QaOf(defrag).State == "Ready", 6000) && Tool("schtasks.exe", "/query /xml /tn \"" + defrag + "\"") == was, "off " + off + " | " + w.QaCard);
			w.QaPick(one);
		}
		finally
		{
			t.Note("the one of the test: " + Ask("/delete /f"));
			w.Close();
			TskBook.QaFolder = null;
		}
	}

	private static string Tool(string exe, string line, int ms = 120000)
	{
		using Process p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), line) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
		string said = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
		return (p.WaitForExit(ms) ? p.ExitCode.ToString() : "no end") + " " + string.Join(" ", said.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
	}

	private static string Gpt()
	{
		string f = Path.Combine(Environment.SystemDirectory, "GroupPolicy", "gpt.ini");
		return File.Exists(f) ? string.Join(" | ", File.ReadAllLines(f).Where(l => l.Length > 0)) : "no gpt.ini";
	}

	private static void Policies(AppsDiagnostics.Test t)
	{
		PolBook.QaFolder = PolWindow.QaFolder = Path.Combine(t.Out, "policies");
		PolBook book = PolBook.Load();
		(_, _, Dictionary<string, HashSet<string>> names) = PolWindow.Prepare(book);
		bool Others(string key, string name) => names.TryGetValue(key, out HashSet<string>? all) && all.Contains(name);
		IPolicyStore store = PolStores.Make();
		PolChanges changes = new PolChanges(Path.Combine(t.Out, "changes"));
		t.Note("before: " + store.Place + "; " + Gpt());
		(string Name, bool Machine)[] tries =
		{
			("DisableWindowsConsumerFeatures", true), ("AutoUpdateCfg", true), ("EnableModuleLogging", true), ("DeviceInstall_IDs_Deny", true), ("ApprovedActiveXInstallSites", true), ("LetAppsAccessAccountInfo", true), ("NoControlPanel", false)
		};
		List<(Policy P, bool Machine, PolChoice C)> done = new List<(Policy, bool, PolChoice)>();
		foreach ((string name, bool machine) in tries)
		{
			if (book.Policies.Find(p => p.Name == name && (machine ? p.Machine : p.User)) is not Policy p)
			{
				t.Check("policy " + name, false, "not described on this PC");
				continue;
			}
			PolChoice c = PolRules.Usual(p);
			c.State = PolState.Enabled;
			foreach (PolElement e in p.Elements.Where(e => e.Kind == PolPart.List))
			{
				c.Options[e.Id] = e.Explicit ? new List<(string, string)> { ("http://test.example", "2,0,0,0") } : new[] { "Test.One", "Test.Two" };
			}
			long t0 = Stopwatch.GetTimestamp();
			string? wrong = changes.Apply(p, machine, c, store, Others);
			PolState now = PolRules.State(p, PolStores.Make().View(machine), Others);
			t.Check("enabled: " + name, wrong == null && now == PolState.Enabled, $"{wrong ?? "written"} in {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms, reads back {now}; {Gpt()}");
			done.Add((p, machine, c));
		}
		t.Note("gpupdate: " + Tool("gpupdate.exe", "/force"));
		foreach ((Policy p, bool machine, PolChoice c) in done)
		{
			PolView real = new PolRegistry(machine);
			List<PolEntry> want = PolRules.Wanted(p, c).Where(e => !e.Value.Name.StartsWith("**", StringComparison.Ordinal)).ToList();
			t.Check("Windows obeys: " + p.Name, want.Count > 0 && want.All(e => real.Get(e.Key, e.Value.Name) != null) && PolRules.State(p, real, Others) == PolState.Enabled, want.Count + " values, " + want[0].Key + "\\" + want[0].Value.Name);
		}
		if (done.Count == 0)
		{
			return;
		}
		// a list that goes and comes back: the mark that empties it stands before its entries, or Windows would find it empty
		if (done.Find(d => d.P.Name == "DeviceInstall_IDs_Deny") is { P: Policy list } l)
		{
			bool There() => PolRules.Wanted(list, l.C).Where(e => !e.Value.Name.StartsWith("**", StringComparison.Ordinal)).All(e => new PolRegistry(l.Machine).Get(e.Key, e.Value.Name) != null);
			string? left = changes.Apply(list, l.Machine, new PolChoice { State = PolState.NotConfigured }, store, Others);
			t.Note("gpupdate: " + Tool("gpupdate.exe", "/target:computer /force"));
			bool away = !There();
			PolChanges.Answer again = changes.Turn(changes.All.Max(x => x.Id), store, id => book.Policies.Find(x => x.Id == id));
			t.Note("gpupdate: " + Tool("gpupdate.exe", "/target:computer /force"));
			t.Check("a list goes and comes back with its entries", left == null && away && again is { Error: null, Conflict: null } && There(), left ?? again.Error ?? again.Conflict ?? "gone " + away + ", there " + There());
		}
		(Policy one, bool its, PolChoice was) = done[0];
		PolChoice off = new PolChoice { State = PolState.Disabled };
		string? no = changes.Apply(one, its, off, store, Others);
		t.Check("disabled", no == null && PolRules.State(one, PolStores.Make().View(its), Others) == PolState.Disabled, no ?? "");
		long last = changes.All.Max(x => x.Id);
		PolChanges.Answer a = changes.Turn(last, store, id => book.Policies.Find(x => x.Id == id));
		t.Check("one change back", a.Error == null && a.Conflict == null && PolRules.State(one, PolStores.Make().View(its), Others) == PolState.Enabled, a.Error ?? a.Conflict ?? "");
		a = changes.Turn(last, store, id => book.Policies.Find(x => x.Id == id));
		t.Check("and again", a.Error == null && a.Conflict == null && PolRules.State(one, PolStores.Make().View(its), Others) == PolState.Disabled, a.Error ?? a.Conflict ?? "");
		a = changes.AllBack(store, id => book.Policies.Find(x => x.Id == id));
		t.Check("all back", a.Error == null && a.Conflict == null && done.All(d => PolRules.State(d.P, PolStores.Make().View(d.Machine), Others) == PolState.NotConfigured), (a.Error ?? a.Conflict ?? "") + " " + Gpt());
		t.Note("gpupdate: " + Tool("gpupdate.exe", "/force"));
		foreach ((Policy p, bool machine, PolChoice c) in done)
		{
			PolView real = new PolRegistry(machine);
			t.Check("Windows forgets: " + p.Name, PolRules.Wanted(p, c).Where(e => !e.Value.Name.StartsWith("**", StringComparison.Ordinal)).All(e => real.Get(e.Key, e.Value.Name) == null));
		}
	}

	// A service of our own, which runs nothing.
	private static void Service(AppsDiagnostics.Test t)
	{
		const string name = "AlchemyLauncherTest";
		t.Note("service: " + Tool("sc.exe", "create " + name + " binPath= \"C:\\Windows\\System32\\svchost.exe -k AlchemyNothing\" start= demand"));
		ServiceTable.QaJournal = Path.Combine(t.Out, "services.txt");
		try
		{
			ServiceTable.Service? Now() => ServiceTable.Read().Find(s => s.Name == name);
			string Sc() => Tool("sc.exe", "qc " + name);
			foreach ((ServiceTable.Starts to, string says) in new[] { (ServiceTable.Starts.Automatic, "AUTO_START"), (ServiceTable.Starts.Later, "DELAYED"), (ServiceTable.Starts.Off, "DISABLED"), (ServiceTable.Starts.ByHand, "DEMAND_START") })
			{
				ServiceTable.Service? s = Now();
				string? wrong = s == null ? "it is not in the list" : ServiceTable.SetStart(s, to);
				string sc = Sc();
				t.Check("a service starts: " + to, wrong == null && sc.Contains(says) && Now()?.Start == ServiceTable.StartWords[(int)to], (wrong ?? "") + " " + sc[..Math.Min(140, sc.Length)]);
			}
			// put back from outside: nothing to remember either
			string? off = Now() is { } s1 ? ServiceTable.SetStart(s1, ServiceTable.Starts.Off) : "it is not in the list";
			bool kept = File.ReadAllText(ServiceTable.QaJournal).Contains(name);
			ServiceTable.Service? stale = Now();
			t.Note("outside: " + Tool("sc.exe", "config " + name + " start= demand"));
			off ??= stale == null ? "it is not in the list" : ServiceTable.SetStart(stale, ServiceTable.Starts.ByHand);
			t.Check("put back by somebody else", off == null && kept && Now()?.Start == ServiceTable.StartWords[(int)ServiceTable.Starts.ByHand], off ?? "");
			string left = File.Exists(ServiceTable.QaJournal) ? File.ReadAllText(ServiceTable.QaJournal).Trim() : "";
			t.Check("as it was leaves no note", !left.Contains(name), left);
		}
		finally
		{
			ServiceTable.QaJournal = null;
			t.Note("service: " + Tool("sc.exe", "delete " + name));
		}
	}
}
