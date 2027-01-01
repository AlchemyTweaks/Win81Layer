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
		Policies(t);
		Service(t);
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
