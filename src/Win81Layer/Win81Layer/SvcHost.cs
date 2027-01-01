#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Win81Layer;

internal enum SvcOrder { Start, Stop, Restart, Pause, GoOn }

// Where the services come from and where the orders go. The tests put one of their own here, with services that do not exist.
internal interface ISvcHost
{
	List<ServiceTable.Service> Read(bool drivers, bool anew);

	Dictionary<string, uint> Exits(bool drivers);

	HashSet<string> WhenNeeded(IEnumerable<string> names);

	SvcMore More(ServiceTable.Service s);

	(int State, int Takes)? State(string name);

	int Start(string name);

	int Control(string name, int what);

	Dictionary<string, ServiceTable.Starts> Before();

	string? SetStart(ServiceTable.Service s, ServiceTable.Starts to);

	SvcRecovery? Recovery(string name);

	int SetRecovery(string name, SvcRecovery to);
}

// The services of this PC. How one starts is read, changed and written down by ServiceTable, so the Activity window shows the same.
internal sealed class SvcReal : ISvcHost
{
	private const int NotInTests = 1223;   // ("the user has called it off")

	public List<ServiceTable.Service> Read(bool drivers, bool anew)
	{
		if (anew)
		{
			ServiceTable.Forget();   // (somebody else may have changed how one starts)
		}
		return ServiceTable.Read(drivers);
	}

	public Dictionary<string, uint> Exits(bool drivers) => SvcFacts.Exits(drivers);

	public HashSet<string> WhenNeeded(IEnumerable<string> names) => SvcFacts.WhenNeeded(names);

	public SvcMore More(ServiceTable.Service s) => SvcFacts.More(s);

	public (int, int)? State(string name) => SvcFacts.Status(name) is { } s ? (s.State, s.Takes) : null;

	public int Start(string name) => ToolRun.Testing ? NotInTests : SvcFacts.Start(name);

	public int Control(string name, int what) => ToolRun.Testing ? NotInTests : SvcFacts.Control(name, what);

	public Dictionary<string, ServiceTable.Starts> Before() => ServiceTable.Before();

	public string? SetStart(ServiceTable.Service s, ServiceTable.Starts to)
	{
		string? wrong = ToolRun.Testing ? "tests change nothing" : ServiceTable.SetStart(s, to);
		return wrong == Refused ? RegKeys.Why(RegKeys.Denied) : wrong;   // (in the words the window knows, so that it can offer the administrator's rights)
	}

	private static readonly string Refused = new System.ComponentModel.Win32Exception(5).Message;

	public SvcRecovery? Recovery(string name) => SvcFacts.RecoveryOf(name);

	public int SetRecovery(string name, SvcRecovery to) => ToolRun.Testing ? NotInTests : SvcFacts.SetRecovery(name, to);
}

// What was done on a failure before it was changed here: one line for each service, beside the list of how they started.
internal static class SvcBook
{
	private static string At => Path.Combine(AppsKept.Folder, "services-failure.txt");

	internal static string? QaFile;

	private static string Now => QaFile ?? At;

	internal static Dictionary<string, SvcRecovery> Before()
	{
		try
		{
			return Exactly();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
		{
			Logger.Log("Services: what was done on a failure before: " + ex.Message);
			return new Dictionary<string, SvcRecovery>(StringComparer.OrdinalIgnoreCase);
		}
	}

	private static Dictionary<string, SvcRecovery> Exactly() => File.Exists(Now) ? Parsed(File.ReadAllText(Now)) : new Dictionary<string, SvcRecovery>(StringComparer.OrdinalIgnoreCase);

	// (after a power cut a file can be full of zeros: that is no empty list, and it is not written over)
	internal static Dictionary<string, SvcRecovery> Parsed(string text)
	{
		Dictionary<string, SvcRecovery> d = new Dictionary<string, SvcRecovery>(StringComparer.OrdinalIgnoreCase);
		foreach (string line in text.Split('\n'))
		{
			int cut = line.IndexOf('|');
			if (cut > 0 && SvcRecovery.Of(line.Substring(cut + 1).TrimEnd('\r')) is SvcRecovery r)
			{
				d[line.Substring(0, cut)] = r;
			}
		}
		return text.Contains('\0') || d.Count == 0 && text.Trim().Length > 0 ? throw new InvalidDataException("the list of what was changed here before is damaged") : d;
	}

	private static void Write(Dictionary<string, SvcRecovery> d) =>
		AutoShared.Write(Now, System.Text.Encoding.UTF8.GetBytes(string.Concat(d.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p => p.Key + "|" + p.Value.Line + "\r\n"))));

	private static readonly object Gate = new object();

	// Null: done. What it was is written down first; when it is that again, there is nothing to remember.
	internal static string? Set(ISvcHost host, string name, SvcRecovery to)
	{
		lock (Gate)
		{
			if (host.Recovery(name) is not SvcRecovery now)
			{
				return "what is done now could not be read, so nothing was changed";
			}
			if (now.Line == to.Line)
			{
				// (somebody else has put it back already: then there is nothing to remember either)
				try
				{
					Dictionary<string, SvcRecovery> noted = Exactly();
					if (noted.TryGetValue(name, out SvcRecovery? first) && first.Line == now.Line)
					{
						noted.Remove(name);
						Write(noted);
					}
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
				{
					Logger.Log("Services: " + ex.Message);
				}
				return null;
			}
			Dictionary<string, SvcRecovery> before;
			bool added;
			try
			{
				before = Exactly();
				added = before.TryAdd(name, now);
				if (added)
				{
					Write(before);
				}
			}
			catch (InvalidDataException ex)
			{
				try { File.Move(Now, Now + ".damaged", true); } catch (Exception no) when (no is IOException or UnauthorizedAccessException) { return ex.Message + ", so nothing was changed: " + no.Message; }
				return ex.Message + ", so nothing was changed. It was put aside, and a new one begins with the next try";
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				return "what it was could not be written down, so nothing was changed: " + ex.Message;
			}
			int e = host.SetRecovery(name, to);
			if (e == 0 ? before[name].Line == to.Line : added)
			{
				before.Remove(name);
				try { Write(before); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Logger.Log("Services: " + ex.Message); }
			}
			Logger.Log($"Services: {name}: on a failure: {now.Words} -> {to.Words}: {(e == 0 ? "done" : e.ToString())}");
			return e == 0 ? null : SvcFacts.Why(e);
		}
	}
}

// Orders that need more than one step: what needs a service is stopped before it, and started again behind it.
internal static class SvcOrders
{
	internal static int Patience = 30000;   // ms for one of them to stop or start

	// Null: it is as wanted. Otherwise what went wrong, in words.
	internal static string? Do(ISvcHost host, ServiceTable.Service s, SvcOrder order, CancellationToken stop = default)
	{
		string? wrong = order switch
		{
			SvcOrder.Start => Started(host, s.Name, stop, s),
			SvcOrder.Stop => Stopped(host, s, stop),
			SvcOrder.Pause => Told(host, s.Name, 2, SvcFacts.Paused, stop),
			SvcOrder.GoOn => Told(host, s.Name, 3, SvcFacts.Running, stop),
			_ => Again(host, s, stop)
		};
		Logger.Log($"Services: {s.Name}: {order}: {wrong ?? "done"}");
		return wrong;
	}

	// When it stays after all, what was stopped for it runs again.
	private static string? Stopped(ISvcHost host, ServiceTable.Service s, CancellationToken stop)
	{
		string? wrong = StoppedWithAll(host, s, out List<(string Name, string Title)> others, stop);
		if (wrong == null || host.State(s.Name)?.State is null or SvcFacts.Stopped or SvcFacts.Stopping)
		{
			return wrong;
		}
		others.Reverse();
		List<string> down = others.Where(o => Started(host, o.Name, stop) != null).Select(o => o.Title).ToList();
		return wrong + (down.Count > 0 ? ". " + string.Join(", ", down) + (down.Count == 1 ? " was stopped for it and did not start again" : " were stopped for it and did not start again") : "");
	}

	private static string? Again(ISvcHost host, ServiceTable.Service s, CancellationToken stop)
	{
		string? wrong = StoppedWithAll(host, s, out List<(string Name, string Title)> others, stop);
		if (host.State(s.Name)?.State == SvcFacts.Stopped)
		{
			wrong ??= Started(host, s.Name, stop, s);
		}
		// (also when it did not work: what ran before shall run again)
		others.Reverse();
		foreach ((string name, string title) in others)
		{
			string? w = Started(host, name, stop);
			wrong ??= w == null ? null : title + ": " + w;
		}
		return wrong;
	}

	private static string? StoppedWithAll(ISvcHost host, ServiceTable.Service s, out List<(string Name, string Title)> others, CancellationToken stop)
	{
		others = new List<(string, string)>();
		foreach ((string name, string title, int state) in host.More(s).NeededBy.Where(n => n.State != SvcFacts.Stopped))
		{
			if (Told(host, name, 1, SvcFacts.Stopped, stop) is string w)
			{
				return title + " needs it and could not be stopped: " + w;
			}
			others.Add((name, title));
		}
		return Told(host, s.Name, 1, SvcFacts.Stopped, stop);
	}

	private static string? Started(ISvcHost host, string name, CancellationToken stop, ServiceTable.Service? s = null)
	{
		int e = host.Start(name);
		return e is 0 or 1056 ? Wait(host, name, SvcFacts.Running, stop) : s != null ? SvcCare.Unstarted(s, e) : SvcFacts.Why(e);
	}

	private static string? Told(ISvcHost host, string name, int what, int wanted, CancellationToken stop)
	{
		int e = host.Control(name, what);
		return e == 0 || e == 1062 && what == 1 ? Wait(host, name, wanted, stop) : SvcFacts.Why(e);
	}

	private static string? Wait(ISvcHost host, string name, int wanted, CancellationToken stop)
	{
		long limit = Patience, began = Environment.TickCount64;
		for (int pause = 10; ; pause = Math.Min(250, pause * 2))
		{
			if (host.State(name) is not { } now)
			{
				return SvcFacts.Why(1060);
			}
			if (now.State == wanted)
			{
				return null;
			}
			if (wanted == SvcFacts.Running && now.State == SvcFacts.Stopped)
			{
				return host.Exits(false).GetValueOrDefault(name) is uint exit and > 0u ? SvcFacts.Why((int)exit) : null;   // (it had nothing to do and went again)
			}
			if (Environment.TickCount64 - began > limit)
			{
				if (wanted == SvcFacts.Stopped && now.State == SvcFacts.Stopping && limit == Patience)
				{
					limit = 6L * Patience;   // (it is on its way, and is down for good if nobody waits for it to start it again)
					continue;
				}
				return "it has not got there in " + limit / 1000 + " seconds. Look at its state again in a moment";
			}
			if (stop.WaitHandle.WaitOne(pause))
			{
				return "called off";
			}
		}
	}
}

// What the processes of the services take. Two looks are needed for the share of the processor, so the first one has none.
internal sealed class SvcLoad : IDisposable
{
	internal readonly record struct Use(double Cpu, long Memory, long Started);

	private readonly ProcessTable _table = new ProcessTable();

	private Dictionary<(uint, long), long> _last = new Dictionary<(uint, long), long>();

	private long _at;

	private bool _over;

	internal Dictionary<uint, Use> Look(HashSet<uint> wanted)
	{
		Dictionary<uint, Use> all = new Dictionary<uint, Use>();
		lock (_table)
		{
			if (_over || !_table.Refresh())
			{
				return all;
			}
			long now = Environment.TickCount64;
			double span = _at == 0L ? 0.0 : Math.Max(1.0, now - _at) * 10000.0 * Environment.ProcessorCount;
			_at = now;
			Dictionary<(uint, long), long> next = new Dictionary<(uint, long), long>();
			foreach (ProcessRow r in _table.Rows)
			{
				if (r.Pid != 0u && wanted.Contains(r.Pid))
				{
					next[(r.Pid, r.Started)] = r.CpuTime;
					double cpu = span > 0.0 && _last.TryGetValue((r.Pid, r.Started), out long was) ? Math.Max(0.0, (r.CpuTime - was) / span) : -1.0;
					all[r.Pid] = new Use(cpu, r.Private, r.Started);
				}
			}
			_last = next;
		}
		return all;
	}

	public void Dispose()
	{
		lock (_table)
		{
			_over = true;
			_table.Dispose();
		}
	}
}

// Services one should think about before touching them, and what goes wrong without them, in one plain sentence.
internal static class SvcCare
{
	private static readonly Dictionary<string, string> Words = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		["RpcSs"] = "Nearly every part of Windows talks to the others through it. Without it this PC has to be restarted.",
		["RpcEptMapper"] = "Nearly every part of Windows talks to the others through it. Without it this PC has to be restarted.",
		["DcomLaunch"] = "It starts the parts of Windows that others ask for. Without it this PC restarts by itself.",
		["LSM"] = "It looks after everyone who is signed in. Without it nobody can sign in.",
		["SamSs"] = "It keeps the accounts of this PC. Without it nobody can sign in.",
		["Power"] = "It looks after sleep, the battery and the speed of the processor.",
		["PlugPlay"] = "Without it Windows does not see that a device was plugged in or taken out.",
		["BrokerInfrastructure"] = "It decides which apps may work in the background. Without it Start and apps stop working.",
		["SystemEventsBroker"] = "It tells tasks and apps what has happened. Without it they no longer start by themselves.",
		["ProfSvc"] = "It loads the settings and files of whoever signs in. Without it nobody can sign in properly.",
		["UserManager"] = "Apps and Start need it to know who is signed in. Without it signing in hangs.",
		["EventLog"] = "Windows writes down what happens through it, and many others wait for it.",
		["Schedule"] = "All scheduled tasks stop without it, and Windows no longer looks after itself.",
		["CoreMessagingRegistrar"] = "Windows passes what you type and touch through it. Without it the desktop stops answering.",
		["gpsvc"] = "It applies the policies when this PC starts and when somebody signs in.",
		["CryptSvc"] = "It checks the signatures of programs and drivers. Updates and many setups fail without it.",
		["StateRepository"] = "It keeps the list of apps. Without it Start and apps do not open.",
		["AppXSvc"] = "It installs and opens apps from the Store.",
		["KeyIso"] = "It keeps the keys of this PC. Without it Wi-Fi, PINs and secure pages may fail.",
		["VaultSvc"] = "It keeps your saved passwords for Windows and for other PCs.",
		["TrustedInstaller"] = "It installs the updates of Windows.",
		["Winmgmt"] = "Many programs ask it about this PC, and the security of Windows does too.",
		["nsi"] = "The network needs it. Without it this PC is offline.",
		["Dhcp"] = "It gets this PC its address in the network. Without it you may be offline.",
		["Dnscache"] = "It finds the addresses of web pages. Without it you may be offline.",
		["NlaSvc"] = "It tells which network this PC is in. Windows may say it is offline without it.",
		["netprofm"] = "It tells which network this PC is in. Windows may say it is offline without it.",
		["AudioEndpointBuilder"] = "There is no sound without it.",
		["Audiosrv"] = "There is no sound without it.",
		["DeviceInstall"] = "New devices are not set up without it.",
		["BFE"] = "The firewall works through it. Without it this PC is not protected.",
		["mpssvc"] = "It is the firewall. Without it this PC is not protected, and apps do not install.",
		["WinDefend"] = "It protects this PC against harmful programs.",
		["WdNisSvc"] = "It protects this PC against attacks from the network.",
		["MDCoreSvc"] = "It belongs to the protection of this PC.",
		["Sense"] = "It belongs to the protection of this PC.",
		["wscsvc"] = "It watches whether this PC is protected and tells you when it is not.",
		["SecurityHealthService"] = "It shows how well this PC is protected.",
		["webthreatdefsvc"] = "It warns of harmful pages and of passwords typed in the wrong place.",
		["SgrmBroker"] = "It watches that Windows itself was not changed.",
		["wuauserv"] = "Windows gets no updates without it.",
		["UsoSvc"] = "It decides when updates are installed. Windows gets none without it.",
		["WaaSMedicSvc"] = "It repairs the updates of Windows. Windows starts it again by itself."
	};

	// Without these Windows does not start or nobody can sign in, and these protect the PC: how they start is not changed here at all.
	private static readonly HashSet<string> Core = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "RpcSs", "RpcEptMapper", "DcomLaunch", "LSM", "SamSs", "Power", "PlugPlay", "BrokerInfrastructure", "SystemEventsBroker", "ProfSvc", "UserManager", "CoreMessagingRegistrar", "gpsvc", "nsi" };

	private static readonly HashSet<string> Guard = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "BFE", "mpssvc", "WinDefend", "WdNisSvc", "MDCoreSvc", "Sense", "wscsvc", "SecurityHealthService", "webthreatdefsvc", "SgrmBroker" };

	internal static string Keyboard(string through = "it") => "A Bluetooth keyboard or mouse works through " + through + ". Without another keyboard nobody could sign in.";

	// Why Windows did not start it. The copy of a service that somebody got at the sign-in stays as it was made then, whatever is changed
	// since: "choose how it starts first" would send around in a circle.
	internal static string Unstarted(ServiceTable.Service s, int e) => e != 1058 || s.Template.Length == 0 ? SvcFacts.Why(e) :
		"it was off at this sign-in. " + (s.Start == ServiceTable.StartWords[3] ? "Choose how it starts, and after the next sign-in it can be started" : "How it starts was changed since, and after the next sign-in it can be started");

	// Null: an ordinary one.
	internal static string? Of(ServiceTable.Service s) => ServiceTable.Fixed(s) is not string plain ? ServiceTable.Wireless(s) ? Keyboard() : null : Words.GetValueOrDefault(s.Name) ?? Words.GetValueOrDefault(s.Name.Split('_')[0]) ?? plain;

	// Null: how it starts can be changed (after a question, when it is one of these). Otherwise why it is left alone.
	internal static string? Left(ServiceTable.Service s)
	{
		if (ServiceTable.Fixed(s) is not string plain)
		{
			return null;
		}
		return Core.Contains(s.Name) ? "Windows does not start without it, so how it starts is left alone." : Guard.Contains(s.Name) ? "It protects this PC. How it starts is changed in Windows Security, not here." : Words.ContainsKey(s.Name.Split('_')[0]) ? null : plain;
	}
}
