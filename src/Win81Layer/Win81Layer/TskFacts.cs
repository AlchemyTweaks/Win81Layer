#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace Win81Layer;

// One thing a task does.
internal sealed record TskAct(string What, string File, string Arguments, string Folder);

// A scheduled task as it stands now, with all that its description says, in words.
internal sealed class TskTask
{
	internal const int Off = 1, Queued = 2, Ready = 3, Running = 4;

	internal string Path = "", Name = "", Xml = "";

	internal int State;

	internal DateTime Last, Next;

	internal uint Result;

	internal int Missed;

	// from its description
	internal string Author = "", About = "", Account = "", Made = "";

	internal string[] When = Array.Empty<string>(), Only = Array.Empty<string>();   // what starts it, and under which conditions

	internal TskAct[] Acts = Array.Empty<TskAct>();

	internal bool Highest, Hidden, Password, Service;

	internal int LogonKind;

	internal string Folder => Path.LastIndexOf('\\') is int cut && cut > 0 ? Path.Substring(0, cut) : "\\";

	internal bool OfWindows => Path.StartsWith("\\Microsoft\\Windows\\", StringComparison.OrdinalIgnoreCase) || Path.StartsWith("\\Microsoft\\XblGameSave\\", StringComparison.OrdinalIgnoreCase);

	internal string Maker => Author.Length == 0 ? OfWindows ? "Microsoft" : "" : Author.Contains('\\') || Author.StartsWith("S-1-", StringComparison.Ordinal) ? (Author.Contains("NT AUTHORITY", StringComparison.OrdinalIgnoreCase) ? "" : TskWords.Cap(TskWords.User(Author))) : Author.StartsWith("Microsoft Corp", StringComparison.OrdinalIgnoreCase) ? "Microsoft" : Author;

	internal string File => Acts.FirstOrDefault(a => a.File.Length > 0)?.File ?? "";

	internal string StateName => State switch { Off => "Off", Queued => "Waiting", Ready => "Ready", Running => "Running", _ => "" };

	internal bool Failed => TskWords.Failed(Result) && State != Running;
}

// What the task scheduler says in numbers and in XML, in plain words.
internal static class TskWords
{
	internal const uint Never = 0x41303u;

	// (not let run, running already, this PC was going down: nothing went wrong with the task itself)
	internal static bool Failed(uint r) => r is not (0u or 0x40010004u or 0x800710E0u or 0x8007045Bu or 0x8004131Fu or 0x800704DDu) && (r & 0xFFFFF000u) != 0x41000u;

	internal static string Result(uint r) => r switch
	{
		0u => "It worked",
		0x41300u => "Ready for its next run",
		0x41301u => "Is running now",
		0x41302u => "Off",
		Never => "Has not run yet",
		0x41304u => "Has no more runs",
		0x41305u => "Nothing starts it",
		0x41306u => "Was stopped",
		0x41325u => "Waits for its turn",
		0x40010004u => "Ended with the session",
		0x8004131Fu => "It was running already",
		0x8004130Fu or 0x80041310u => "Its account or password is not right",
		0x800710E0u => "Was not let run",
		0x800704DDu => "Nobody was signed in",
		0x80070002u => "Its file is not there",
		0x80070003u => "The folder of its file is not there",
		0x80070005u => "It was not allowed",
		0x8007042Bu => "Ended unexpectedly",
		0x800706BAu => "Another part of Windows did not answer",
		0x8007045Bu => "Windows was shutting down",
		0x80040111u or 0x80040154u => "The part of Windows that does it is not there",
		0x80004005u => "Ended with an error that says no more",
		0xC000013Au => "Was ended from outside",
		0xC0000142u => "Its program could not start",
		0xC0000005u => "Its program crashed",
		_ when (r & 0xFFFF0000u) == 0x80070000u => new Win32Exception((int)(r & 0xFFFFu)).Message.TrimEnd('.', ' ', '\r', '\n'),
		_ when r < 0x10000u => "Ended with the number " + r.ToString(CultureInfo.InvariantCulture),
		_ => "Ended with an error"
	};

	internal static string Cap(string s) => s.Length == 0 ? s : char.ToUpper(s[0]) + s.Substring(1);

	internal static string Code(uint r) => r < 0x10000u ? r.ToString(CultureInfo.InvariantCulture) : "0x" + r.ToString("X8");

	// "PT1H30M" -> "1 hour 30 minutes"
	internal static string Span(string? iso)
	{
		if (string.IsNullOrEmpty(iso))
		{
			return "";
		}
		TimeSpan t;
		try { t = XmlConvert.ToTimeSpan(iso); } catch (Exception ex) when (ex is FormatException or OverflowException) { return iso; }
		List<string> p = new List<string>();
		void Add(int n, string one)
		{
			if (n > 0)
			{
				p.Add(RegText.Many(n, one, one + "s"));
			}
		}
		Add(t.Days, "day");
		Add(t.Hours, "hour");
		Add(t.Minutes, "minute");
		Add(t.Seconds, "second");
		return p.Count == 0 ? "" : string.Join(" ", p);
	}

	// "every minute", "every 2 hours"
	private static string Every(string iso) => Span(iso) is string s && s.StartsWith("1 ", StringComparison.Ordinal) && s.IndexOf(' ', 2) < 0 ? "every " + s.Substring(2) : "every " + Span(iso);

	internal static readonly XNamespace N = "http://schemas.microsoft.com/windows/2004/02/mit/task";

	// A description as it stands in a file, without the line that says how its bytes are to be read: here it is text already, and the
	// scheduler refuses a text that names anything but UTF-16 there.
	internal static string Told(byte[] b)
	{
		string? s = null;
		if (Array.IndexOf(b, (byte)0) < 0 && !System.Text.Unicode.Utf8.IsValid(b))
		{
			// (one byte for each letter: that line knows which letters they are, otherwise it has to be guessed)
			System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(Encoding.ASCII.GetString(b, 0, Math.Min(b.Length, 200)), "^\\s*<\\?xml[^>]*?\\bencoding\\s*=\\s*[\"']([^\"']+)");
			s = m.Success ? CodePagesEncodingProvider.Instance.GetEncoding(m.Groups[1].Value)?.GetString(b) : null;
		}
		s = (s ?? PlayText.Decode(b)).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
		return s.StartsWith("<?xml", StringComparison.Ordinal) && s.IndexOf("?>", StringComparison.Ordinal) is > 0 and int end ? s.Substring(end + 2).TrimStart() : s;
	}

	internal static string V(XElement? e, string name) => e?.Element(N + name)?.Value.Trim() ?? "";

	internal static bool Yes(XElement? e, string name, bool usual) => V(e, name) switch { "true" or "1" => true, "false" or "0" => false, _ => usual };

	internal static void Fill(TskTask t)
	{
		if (t.Xml.Length == 0)
		{
			return;
		}
		XElement top;
		try { top = XElement.Parse(t.Xml); } catch (XmlException ex) { Logger.Log("Tasks: " + t.Path + ": " + ex.Message); return; }
		XElement? about = top.Element(N + "RegistrationInfo"), set = top.Element(N + "Settings"), who = top.Element(N + "Principals")?.Element(N + "Principal");
		(t.Author, t.About, t.Made) = (Text(V(about, "Author")), Text(V(about, "Description")), V(about, "Date"));
		t.Account = V(who, "UserId") is { Length: > 0 } user ? user : V(who, "GroupId");
		t.Highest = V(who, "RunLevel") == "HighestAvailable";
		(t.Password, t.Hidden) = (V(who, "LogonType") is "Password" or "InteractiveTokenOrPassword", Yes(set, "Hidden", false));
		bool system = V(who, "UserId").ToUpperInvariant() is "S-1-5-18" or "S-1-5-19" or "S-1-5-20" or "SYSTEM" or "LOCALSYSTEM" or @"NT AUTHORITY\SYSTEM" or @"NT AUTHORITY\LOCALSERVICE" or @"NT AUTHORITY\NETWORKSERVICE";
		t.LogonKind = V(who, "GroupId").Length > 0 ? 4 : V(who, "LogonType") switch { "Password" => 1, "S4U" => 2, "InteractiveToken" => 3, "InteractiveTokenOrPassword" => 6, _ => system ? 5 : 0 };
		// (the account says what it may do, whatever stands beside it about the way it signs in)
		t.Service = system || V(who, "UserId").ToUpperInvariant() is @"NT AUTHORITY\LOCAL SERVICE" or @"NT AUTHORITY\NETWORK SERVICE";
		t.When = top.Element(N + "Triggers")?.Elements().Select(Trigger).Where(w => w.Length > 0).Distinct().ToArray() ?? Array.Empty<string>();
		List<string> only = new List<string>();
		if (Yes(set, "DisallowStartIfOnBatteries", true))
		{
			only.Add("Only on mains power");
		}
		if (Yes(set, "RunOnlyIfIdle", false))
		{
			only.Add("Only when nobody uses this PC");
		}
		if (Yes(set, "RunOnlyIfNetworkAvailable", false))
		{
			only.Add("Only with a network");
		}
		if (Yes(set, "WakeToRun", false))
		{
			only.Add("Wakes this PC");
		}
		if (Yes(set, "StartWhenAvailable", false))
		{
			only.Add("Makes up for a missed run");
		}
		if (V(set, "ExecutionTimeLimit") is { Length: > 0 } limit && limit != "PT0S" && limit != "P3D" && limit != "PT72H" && Span(limit).Length > 0)
		{
			only.Add("Is ended after " + Span(limit));
		}
		t.Only = only.ToArray();
		t.Acts = top.Element(N + "Actions")?.Elements().Select(Act).ToArray() ?? Array.Empty<TskAct>();
	}

	// A file may name the system in the language of another Windows. Asked only for one that comes from a file: it can take a while for
	// an account that lies elsewhere.
	internal static void Ask(TskTask t, Func<string, string?> number)
	{
		if (!t.Service && t.Account.Length > 0 && !t.Account.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase) && number(t.Account) == "S-1-5-18")
		{
			(t.Service, t.Account) = (true, "S-1-5-18");
		}
	}

	// The number Windows knows an account by.
	internal static string? Number(string account)
	{
		try { return new System.Security.Principal.NTAccount(account).Translate(typeof(System.Security.Principal.SecurityIdentifier)).Value; }
		catch (Exception ex) when (ex is System.Security.Principal.IdentityNotMappedException or ArgumentException or SystemException) { return null; }
	}

	private static TskAct Act(XElement a)
	{
		switch (a.Name.LocalName)
		{
			case "Exec":
				string command = Environment.ExpandEnvironmentVariables(V(a, "Command").Trim('"')), file = Found(command);
				return new TskAct("Runs " + (Path.GetFileName(command) is { Length: > 0 } n ? n : command), file, V(a, "Arguments"), Environment.ExpandEnvironmentVariables(V(a, "WorkingDirectory")));
			case "ComHandler":
				(string name, string library) = Part(V(a, "ClassId"));
				string whose = library.Length == 0 || library.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase) ? "A part of Windows" : "A part of a program";
				return new TskAct(name.Length > 0 ? whose + ": " + name : whose, library, V(a, "Data"), "");
			case "SendEmail": return new TskAct("Sends a mail (Windows no longer does this)", "", "", "");
			case "ShowMessage": return new TskAct("Shows a message (Windows no longer does this)", "", "", "");
			default: return new TskAct(a.Name.LocalName, "", "", "");
		}
	}

	// A name without a folder is looked for where Windows would.
	private static string Found(string command)
	{
		if (command.Length == 0 || command.Contains('\\'))
		{
			return command;
		}
		foreach (string folder in new[] { Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.Windows), Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0") })
		{
			foreach (string end in new[] { "", ".exe" })
			{
				string p = Path.Combine(folder, command + end);
				if (File.Exists(p))
				{
					return p;
				}
			}
		}
		return command;
	}

	private static readonly ConcurrentDictionary<string, (string, string)> Parts = new ConcurrentDictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);

	private static (string Name, string Library) Part(string id) => Parts.GetOrAdd(id, static i =>
	{
		try
		{
			using Microsoft.Win32.RegistryKey? k = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"CLSID\" + i), s = k?.OpenSubKey("InprocServer32") ?? k?.OpenSubKey("LocalServer32");
			return (k?.GetValue("") as string ?? "", Environment.ExpandEnvironmentVariables((s?.GetValue("") as string ?? "").Trim('"')));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
		{
			return ("", "");
		}
	});

	private static string Trigger(XElement t)
	{
		XElement? again = t.Element(N + "Repetition");
		string start = V(t, "StartBoundary"), delay = Span(V(t, "Delay")), w;
		bool timed = DateTime.TryParse(start, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime at);
		at = at.Kind == DateTimeKind.Utc ? at.ToLocalTime() : at;
		string clock = timed ? at.ToString("HH:mm", CultureInfo.InvariantCulture) : "";
		switch (t.Name.LocalName)
		{
			case "LogonTrigger": w = V(t, "UserId") is { Length: > 0 } u ? User(u) is var who && who.StartsWith("you (", StringComparison.Ordinal) ? "When you sign in" : "When " + who + " signs in" : "When anyone signs in"; break;
			case "BootTrigger": w = "When this PC starts"; break;
			case "TimeTrigger": w = again != null ? "" : timed ? "Once, on " + at.ToString("d MMMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture) : "Once"; break;
			case "CalendarTrigger": w = Calendar(t, clock); break;
			case "IdleTrigger": w = "When nobody uses this PC for a while"; break;
			case "RegistrationTrigger": w = "When the task is made or changed"; break;
			case "EventTrigger": w = Event(V(t, "Subscription")); break;
			case "SessionStateChangeTrigger":
				w = "When " + V(t, "StateChange") switch { "SessionLock" => "this PC is locked", "SessionUnlock" => "this PC is unlocked", "RemoteConnect" => "somebody connects from another PC", "RemoteDisconnect" => "a connection from another PC ends", "ConsoleConnect" => "somebody takes the seat at this PC", "ConsoleDisconnect" => "somebody leaves the seat at this PC", _ => "who is signed in changes" };
				break;
			case "WnfStateChangeTrigger": w = "When something in Windows changes"; break;
			default: w = "When something happens that only Windows knows"; break;
		}
		void Later()
		{
			if (delay.Length > 0)
			{
				w += ", " + delay + " later";
			}
			if (Span(V(t, "RandomDelay")) is { Length: > 0 } loose)
			{
				w += ", or up to " + loose + " later";
			}
		}
		bool first = w.Length > 0;
		if (first)
		{
			Later();
		}
		if (again != null && V(again, "Interval") is { Length: > 0 } each)
		{
			// (once more a day later, or all through a day, says nothing that "every day" has not said)
			bool daily = t.Name.LocalName == "CalendarTrigger";
			string span = Span(V(again, "Duration")), e = Every(each) + (span.Length > 0 && !(daily && span == "1 day") ? " for " + span : "");
			if (!first)
			{
				w = Cap(e) + (timed ? ", from " + (at > DateTime.Now ? at.ToString("d MMMM 'at' HH:mm", CultureInfo.InvariantCulture) : clock) + " on" : "");
			}
			else if (!(daily && Every(each) == "every day"))
			{
				w += ", then again " + e;
			}
		}
		if (!first)
		{
			Later();
		}
		if (!Yes(t, "Enabled", true))
		{
			w += " (off)";
		}
		else if (DateTime.TryParse(V(t, "EndBoundary"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime end) && end < DateTime.Now)
		{
			w += " (until " + end.ToString("d MMMM yyyy", CultureInfo.InvariantCulture) + ", over)";
		}
		return w;
	}

	private static string Calendar(XElement t, string clock)
	{
		string at = clock.Length > 0 ? " at " + clock : "";
		string Listed(XElement? of) => of == null ? "" : SvcTool.Names(of.Elements().Select(d => d.Name.LocalName == "Day" ? d.Value : d.Name.LocalName).ToList(), 12);
		if (t.Element(N + "ScheduleByDay") is XElement day)
		{
			return (V(day, "DaysInterval") is var n && n is "" or "1" ? "Every day" : "Every " + n + " days") + at;
		}
		if (t.Element(N + "ScheduleByWeek") is XElement week)
		{
			XElement? days = week.Element(N + "DaysOfWeek");
			string every = V(week, "WeeksInterval") is var n && n is "" or "1" ? "" : ", every " + n + " weeks";
			return (days?.Elements().Count() == 7 ? "Every day" : "On " + Listed(days)) + every + at;
		}
		if (t.Element(N + "ScheduleByMonth") is XElement month)
		{
			XElement? months = month.Element(N + "Months");
			return "On day " + Listed(month.Element(N + "DaysOfMonth")) + " of " + (months == null || months.Elements().Count() == 12 ? "every month" : Listed(months)) + at;
		}
		if (t.Element(N + "ScheduleByMonthDayOfWeek") is XElement some)
		{
			XElement? months = some.Element(N + "Months");
			string which = SvcTool.Names((some.Element(N + "Weeks")?.Elements().Select(x => x.Value switch { "1" => "first", "2" => "second", "3" => "third", "4" => "fourth", _ => "last" }) ?? Array.Empty<string>()).ToList());
			return "On the " + which + " " + Listed(some.Element(N + "DaysOfWeek")) + " of " + (months == null || months.Elements().Count() == 12 ? "every month" : Listed(months)) + at;
		}
		return "By a calendar" + at;
	}

	private static string Event(string query)
	{
		try
		{
			XElement q = XElement.Parse(query);
			string log = q.Descendants("Select").Select(s => s.Attribute("Path")?.Value).FirstOrDefault(p => p != null) ?? "", text = string.Concat(q.Descendants("Select").Select(s => s.Value));
			System.Text.RegularExpressions.Match id = System.Text.RegularExpressions.Regex.Match(text, @"EventID\s*=\s*(\d+)");
			log = log.Replace("Microsoft-Windows-", "").Replace("/Operational", "");
			return "When Windows writes down " + (id.Success ? "event " + id.Groups[1].Value : "an event") + (log.Length > 0 ? " in \"" + log + "\"" : "");
		}
		catch (XmlException)
		{
			return "When Windows writes down an event";
		}
	}

	private static readonly ConcurrentDictionary<string, string> Users = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	internal static string User(string u) => Users.GetOrAdd(u, static a =>
	{
		switch (a.ToUpperInvariant())
		{
			case "S-1-5-18" or "SYSTEM" or "LOCALSYSTEM" or @"NT AUTHORITY\SYSTEM": return "the system itself";
			case "S-1-5-19" or @"NT AUTHORITY\LOCALSERVICE" or @"NT AUTHORITY\LOCAL SERVICE": return "a service with few rights";
			case "S-1-5-20" or @"NT AUTHORITY\NETWORKSERVICE" or @"NT AUTHORITY\NETWORK SERVICE": return "a service with few rights, in the network";
			case "S-1-5-32-545": return "whoever is signed in";
			case "S-1-5-32-544": return "an administrator who is signed in";
			case "S-1-5-4": return "whoever sits at this PC";
			case "S-1-5-11": return "whoever is signed in";
			case "S-1-1-0": return "everyone";
		}
		try
		{
			if (a.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase))
			{
				a = ((System.Security.Principal.NTAccount)new System.Security.Principal.SecurityIdentifier(a).Translate(typeof(System.Security.Principal.NTAccount))).Value;
			}
		}
		catch (Exception ex) when (ex is System.Security.Principal.IdentityNotMappedException or ArgumentException or SystemException)
		{
			return "an account that is gone";
		}
		string name = a.Substring(a.LastIndexOf('\\') + 1);
		return name.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase) ? "you (" + name + ")" : name;
	});

	private static readonly ConcurrentDictionary<string, string> Texts = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

	// "$(@%SystemRoot%\system32\x.dll,-600)": the words lie in a library of Windows.
	private static string Text(string s) => !s.StartsWith("$(@", StringComparison.Ordinal) || !s.EndsWith(')') ? s : Texts.GetOrAdd(s, static t =>
	{
		char[] b = new char[2048];
		return SHLoadIndirectString(t.Substring(2, t.Length - 3), b, b.Length, 0) == 0 ? new string(b, 0, Math.Max(0, Array.IndexOf(b, '\0'))).Trim() : "";
	});

	[DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int SHLoadIndirectString(string source, [Out] char[] into, int size, nint zero);
}

// Why a task is asked about before it is touched, in plain words. Null: nothing special is known of it.
internal static class TskCare
{
	private static readonly (string Below, string Words)[] Known =
	{
		(@"UpdateOrchestrator\", Updates), (@"WindowsUpdate\", Updates), (@"InstallService\", "It keeps the apps from the Store up to date."), (@"WaaSMedic\", Updates), (@"Windows Defender\", "It is part of the protection of this PC against malware."), (@"ExploitGuard\", "It is part of the protection of this PC against malware."),
		(@"SystemRestore\", "It makes the restore points that bring this PC back after a mishap."), (@"Servicing\", "It tidies up after updates."), (@"SoftwareProtectionPlatform\", "It looks after the licence of Windows."), (@"License Manager\", "It looks after the licences of apps."), (@"Clip\", "It looks after the licences of apps."),
		(@"TPM\", "It looks after the keys of this PC."), (@"BitLocker\", "It looks after the keys of encrypted drives."), (@"CertificateServicesClient\", "It keeps the certificates in order that programs and sites are trusted by."), (@"PKI\", "It keeps the certificates in order that programs and sites are trusted by."),
		(@"Time Synchronization\", "It keeps the clock right."), (@"Chkdsk\", "It looks after the drives."), (@"Data Integrity Scan\", "It looks after the drives."), (@"Defrag\", "It looks after the drives: without it they slowly get slower."), (@"DiskDiagnostic\", "It warns when a drive is about to fail."), (@"Storage Tiers Management\", "It looks after the drives."), (@"Plug and Play\", "It looks after devices and their drivers."), (@"TextServicesFramework\", "It is needed to type in apps and in Start.")
	};

	private const string Updates = "It keeps Windows up to date. Without it the updates that close holes may stay away.";

	internal static string? Of(TskTask t)
	{
		if (t.File.Length > 0 && (ProgramFile.Is(t.File) || Path.GetFileName(t.File).Equals("Win81Boot.exe", StringComparison.OrdinalIgnoreCase)))
		{
			return "It belongs to this launcher. Without it the next sign-in may begin without the launcher.";
		}
		const string windows = @"\Microsoft\Windows\";
		return t.Path.StartsWith(windows, StringComparison.OrdinalIgnoreCase) ? Known.FirstOrDefault(k => t.Path.AsSpan(windows.Length).StartsWith(k.Below, StringComparison.OrdinalIgnoreCase)).Words : null;
	}
}

// Where the tasks come from and where the orders go. The tests put one of their own here.
internal interface ITskHost
{
	List<TskTask> Read(bool anew);

	TskTask? One(string path);

	string? Run(string path);

	string? Stop(string path);

	string? Switch(string path, bool on);

	HashSet<string> Running();

	(string? Xml, string? Guard, string? Wrong) Copy(string path);

	string? Delete(string path);

	string? Register(string path, string xml, int logon);

	// One that was deleted, as it was. Plain: it is there, but with the rights Windows gives by itself and not with its own.
	(string? Wrong, bool Plain) Back(string path, string xml, string? guard, int logon);
}

// The task scheduler of this PC, through its own interface. Everything here may be called from any thread that is not the window's.
internal sealed class TskReal : ITskHost
{
	private static ITaskService Service()
	{
		ITaskService s = (ITaskService)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("0f87369f-a4e5-4cfc-bd3e-73e6154572dd"))!)!;
		s.Connect(null, null, null, null);
		return s;
	}

	private readonly ConcurrentDictionary<string, (string Xml, TskTask Read)> _known = new ConcurrentDictionary<string, (string, TskTask)>(StringComparer.OrdinalIgnoreCase);

	// The folders are shared out: the service answers several at once, and most of the time is spent waiting for it.
	public List<TskTask> Read(bool anew)
	{
		ITaskService s = Service();
		List<string> folders = new List<string>();
		void Walk(ITaskFolder f)
		{
			string path = f.GetPath();
			folders.Add(path);
			try
			{
				ITaskFolderCollection all = f.GetFolders(0);
				Each(path, all.Count(), i => Walk(all.Item(i)));
			}
			catch (Exception ex) when (Unread(ex))
			{
				Logger.Log("Tasks: below " + path + ": " + ex.Message);
			}
		}
		Walk(s.GetFolder("\\"));
		ConcurrentBag<TskTask> found = new ConcurrentBag<TskTask>();
		Parallel.ForEach(Partitioner.Create(folders, EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = 4 }, Service, (folder, _, mine) =>
		{
			try
			{
				IRegisteredTaskCollection all = mine.GetFolder(folder).GetTasks(1);   // the hidden ones too
				Each(folder, all.Count(), i => found.Add(Of(all.Item(i))));
			}
			catch (Exception ex) when (Unread(ex))
			{
				Logger.Log("Tasks: " + folder + ": " + ex.Message);
			}
			return mine;
		}, _ => { });
		return found.ToList();
	}

	// (.NET has names of its own for some errors of Windows: a file that is not there, a right that is missing)
	private static bool Unread(Exception ex) => ex is COMException or UnauthorizedAccessException or IOException;

	// One after the other. One that cannot be read, because it is being made anew just now or its file is gone, costs only itself.
	internal static void Each(string where, int count, Action<int> one)
	{
		for (int i = 1; i <= count; i++)
		{
			try { one(i); }
			catch (Exception ex) when (Unread(ex)) { Logger.Log("Tasks: number " + i + " in " + where + ": " + ex.Message); }
		}
	}

	private TskTask Of(IRegisteredTask r)
	{
		TskTask t = new TskTask { Path = r.GetPath() };
		t.Name = t.Path.Substring(t.Path.LastIndexOf('\\') + 1);
		t.State = r.GetState();
		try { t.Xml = r.GetXml(); } catch (Exception ex) when (Unread(ex)) { Logger.Log("Tasks: " + t.Path + ": " + ex.Message); }
		(t.Last, t.Next, t.Result, t.Missed) = (Real(r.GetLastRunTime()), Real(r.GetNextRunTime()), unchecked((uint)r.GetLastTaskResult()), r.GetNumberOfMissedRuns());
		// (what stands in the description has only to be put into words again when it is another one)
		if (_known.TryGetValue(t.Path, out (string Xml, TskTask Read) k) && k.Xml == t.Xml)
		{
			TskTask o = k.Read;
			(t.Author, t.About, t.Account, t.Made, t.When, t.Only, t.Acts, t.Highest, t.Hidden, t.Password, t.Service, t.LogonKind) = (o.Author, o.About, o.Account, o.Made, o.When, o.Only, o.Acts, o.Highest, o.Hidden, o.Password, o.Service, o.LogonKind);
		}
		else
		{
			TskWords.Fill(t);
			_known[t.Path] = (t.Xml, t);
		}
		return t;
	}

	// (never: 30 December 1899, or some day in 1999)
	private static DateTime Real(DateTime t) => t.Year < 2000 ? default : t;

	public TskTask? One(string path)
	{
		try { return Of(Service().GetFolder("\\").GetTask(path)); }
		catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException) { return null; }
	}

	// The ones that run now: one question for all of them, so it can be asked again and again.
	public HashSet<string> Running()
	{
		HashSet<string> all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		IRunningTaskCollection now = (_mine ??= Service()).GetRunningTasks(1);
		for (int i = 1, n = now.Count(); i <= n; i++)
		{
			try { all.Add(now.Item(i).GetPath()); } catch (Exception) { }   // (it has just ended)
		}
		return all;
	}

	private ITaskService? _mine;

	internal const string Password = "it needs the password of its account, which only Windows' own list can ask for";

	internal static string Why(Exception ex) => unchecked((uint)ex.HResult) switch
	{
		0x80070005u or 0x8007051Bu or 0x80070522u => RegKeys.Why(RegKeys.Denied), 0x80070002u => "it is not there any more", 0x80041326u => "it is off", 0x8004131Fu => "it is running already", 0x8004130Bu => "it does not run", 0x800700B7u => "there is one with this name already",
		0x8004130Fu or 0x8007052Eu => Password, 0x80041309u or 0x8004131Au or 0x80041316u or 0x80041317u or 0x80041318u or 0x80041319u => "Windows does not understand its description", _ => ex.Message.TrimEnd('.', ' ', '\r', '\n')
	};

	private static string? Do(string path, Action<IRegisteredTask> act)
	{
		if (ToolRun.Testing)
		{
			return "tests change nothing";
		}
		try
		{
			act(Service().GetFolder("\\").GetTask(path));
			return null;
		}
		catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException or ArgumentException)
		{
			Logger.Log("Tasks: " + path + ": " + ex.Message);
			return Why(ex);
		}
	}

	public string? Run(string path) => Do(path, t => t.Run(null));

	public string? Stop(string path) => Do(path, t => t.Stop(0));

	public string? Switch(string path, bool on) => Do(path, t => t.PutEnabled(on));

	public (string? Xml, string? Guard, string? Wrong) Copy(string path)
	{
		try
		{
			IRegisteredTask t = Service().GetFolder("\\").GetTask(path);
			string? guard = null;
			try { guard = t.GetSecurityDescriptor(7); } catch (Exception ex) when (ex is COMException or UnauthorizedAccessException) { }
			return (t.GetXml(), guard, null);
		}
		catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException)
		{
			return (null, null, Why(ex));
		}
	}

	public string? Delete(string path) => Do(path, _ => Away(Service(), path));

	private static void Away(ITaskService s, string path) => s.GetFolder(path.LastIndexOf('\\') is > 0 and int cut ? path.Substring(0, cut) : "\\").DeleteTask(path.Substring(path.LastIndexOf('\\') + 1), 0);

	public string? Register(string path, string xml, int logon) => Put(path, root =>
	{
		root.RegisterTask(path, xml, Create, null, null, logon, null);
		return (null, false);
	}).Wrong;

	public (string? Wrong, bool Plain) Back(string path, string xml, string? guard, int logon) => Put(path, root =>
		Again(path, guard, (flags, rights) => root.RegisterTask(path, xml, flags, null, null, logon, rights), () => root.GetTask(path).GetSecurityDescriptor(7), () => Away(Service(), path), ToolRun.CanRise));

	private static (string? Wrong, bool Plain) Put(string path, Func<ITaskFolder, (string?, bool)> how)
	{
		if (ToolRun.Testing)
		{
			return ("tests change nothing", false);
		}
		try
		{
			return how(Service().GetFolder("\\"));
		}
		catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException or ArgumentException)
		{
			Logger.Log("Tasks: " + path + ": " + ex.Message);
			return (Why(ex), false);
		}
	}

	// (what Windows calls them: make it, and only if there is none; make it or change it; add no right for its account; do not start one
	// that runs whenever it is made or changed)
	internal const int Create = 2, Change = 6, AsGiven = 16, Still = 32;

	// It is made as it was, and then who may use it: that only when Windows did not give it the same by itself. When that is refused and
	// an administrator could do it, the task just made goes again: its copy is still here, and with it nothing is lost.
	internal static (string? Wrong, bool Plain) Again(string path, string? guard, Action<int, string?> register, Func<string> rights, Action away, bool canRise)
	{
		register(Create | Still, null);
		if (guard == null)
		{
			return (null, false);
		}
		try
		{
			if (rights() != guard)
			{
				register(Change | AsGiven | Still, guard);
			}
			return (null, false);
		}
		catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException or ArgumentException)
		{
			Logger.Log("Tasks: " + path + ": its own rights are refused: " + ex.Message);
		}
		if (canRise)
		{
			try
			{
				away();
				return (RegKeys.Why(RegKeys.Denied), false);
			}
			catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException or ArgumentException)
			{
				Logger.Log("Tasks: " + path + ": it stays without them: " + ex.Message);
			}
		}
		return (null, true);
	}

	// Its last runs as Windows wrote them down. Null: this log is off, as it is on most PCs.
	internal static List<SvcFacts.Event>? Runs(string path, int most = 12)
	{
		const string log = "Microsoft-Windows-TaskScheduler/Operational";
		try
		{
			using EventLogConfiguration c = new EventLogConfiguration(log);
			if (!c.IsEnabled)
			{
				return null;
			}
			List<SvcFacts.Event> all = new List<SvcFacts.Event>();
			string named = path.Contains('\'') ? "\"" + path.Replace("\"", "") + "\"" : "'" + path + "'";
			using EventLogReader r = new EventLogReader(new EventLogQuery(log, PathType.LogName, "*[EventData[Data[@Name='TaskName']=" + named + "]]") { ReverseDirection = true });
			for (int i = 0; i < most && r.ReadEvent() is EventRecord e; i++)
			{
				using (e)
				{
					string? text = null;
					try { text = e.FormatDescription(); } catch (EventLogException) { }
					all.Add(new SvcFacts.Event(e.TimeCreated ?? default, e.Level ?? 4, string.IsNullOrWhiteSpace(text) ? "Event " + e.Id : text.Trim(), e.RecordId ?? 0L));
				}
			}
			return all;
		}
		catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException)
		{
			Logger.Log("Tasks: runs of " + path + ": " + ex.Message);
			return null;
		}
	}

	// ----- the interface of Windows, as far as it is used (the order of the lines is the order in Windows)

	[ComImport, Guid("2faba4c7-4da9-4013-9697-20cc3fd40f85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
	private interface ITaskService
	{
		ITaskFolder GetFolder([MarshalAs(UnmanagedType.BStr)] string path);
		IRunningTaskCollection GetRunningTasks(int flags);
		[return: MarshalAs(UnmanagedType.IDispatch)] object NewTask(uint flags);
		void Connect([MarshalAs(UnmanagedType.Struct)] object? server, [MarshalAs(UnmanagedType.Struct)] object? user, [MarshalAs(UnmanagedType.Struct)] object? domain, [MarshalAs(UnmanagedType.Struct)] object? password);
	}

	[ComImport, Guid("8cfac062-a080-4c15-9a88-aa7c2af80dfc"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
	private interface ITaskFolder
	{
		[return: MarshalAs(UnmanagedType.BStr)] string GetName();
		[return: MarshalAs(UnmanagedType.BStr)] string GetPath();
		ITaskFolder GetFolder([MarshalAs(UnmanagedType.BStr)] string path);
		ITaskFolderCollection GetFolders(int flags);
		ITaskFolder CreateFolder([MarshalAs(UnmanagedType.BStr)] string name, [MarshalAs(UnmanagedType.Struct)] object? guard);
		void DeleteFolder([MarshalAs(UnmanagedType.BStr)] string name, int flags);
		IRegisteredTask GetTask([MarshalAs(UnmanagedType.BStr)] string path);
		IRegisteredTaskCollection GetTasks(int flags);
		void DeleteTask([MarshalAs(UnmanagedType.BStr)] string name, int flags);
		IRegisteredTask RegisterTask([MarshalAs(UnmanagedType.BStr)] string path, [MarshalAs(UnmanagedType.BStr)] string xml, int flags, [MarshalAs(UnmanagedType.Struct)] object? user, [MarshalAs(UnmanagedType.Struct)] object? password, int logon, [MarshalAs(UnmanagedType.Struct)] object? guard);
	}

	[ComImport, Guid("79184a66-8664-423f-97f1-637356a5d812"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
	private interface ITaskFolderCollection
	{
		int Count();
		ITaskFolder Item([MarshalAs(UnmanagedType.Struct)] object index);
	}

	[ComImport, Guid("86627eb4-42a7-41e4-a4d9-ac33a72f2d52"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
	private interface IRegisteredTaskCollection
	{
		int Count();
		IRegisteredTask Item([MarshalAs(UnmanagedType.Struct)] object index);
	}

	[ComImport, Guid("6a67614b-6828-4fec-aa54-6d52e8f1f2db"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
	private interface IRunningTaskCollection
	{
		int Count();
		IRunningTask Item([MarshalAs(UnmanagedType.Struct)] object index);
	}

	[ComImport, Guid("653758fb-7b9a-4f1e-a471-beeb8e9b834e"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
	private interface IRunningTask
	{
		[return: MarshalAs(UnmanagedType.BStr)] string GetName();
		[return: MarshalAs(UnmanagedType.BStr)] string GetInstance();
		[return: MarshalAs(UnmanagedType.BStr)] string GetPath();
	}

	[ComImport, Guid("9c86f320-dee3-4dd1-b972-a303f26b061e"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
	private interface IRegisteredTask
	{
		[return: MarshalAs(UnmanagedType.BStr)] string GetName();
		[return: MarshalAs(UnmanagedType.BStr)] string GetPath();
		int GetState();
		[return: MarshalAs(UnmanagedType.VariantBool)] bool GetEnabled();
		void PutEnabled([MarshalAs(UnmanagedType.VariantBool)] bool on);
		[return: MarshalAs(UnmanagedType.IDispatch)] object Run([MarshalAs(UnmanagedType.Struct)] object? with);
		[return: MarshalAs(UnmanagedType.IDispatch)] object RunEx([MarshalAs(UnmanagedType.Struct)] object? with, int flags, int session, [MarshalAs(UnmanagedType.BStr)] string user);
		[return: MarshalAs(UnmanagedType.IDispatch)] object GetInstances(int flags);
		DateTime GetLastRunTime();
		int GetLastTaskResult();
		int GetNumberOfMissedRuns();
		DateTime GetNextRunTime();
		[return: MarshalAs(UnmanagedType.IDispatch)] object GetDefinition();
		[return: MarshalAs(UnmanagedType.BStr)] string GetXml();
		[return: MarshalAs(UnmanagedType.BStr)] string GetSecurityDescriptor(int what);
		void SetSecurityDescriptor([MarshalAs(UnmanagedType.BStr)] string guard, int flags);
		void Stop(int flags);
	}
}

// What was changed here: which tasks were on or off before, and the ones that were deleted, each with its full description.
internal static class TskBook
{
	internal static string? QaFolder;

	internal static string Folder => QaFolder ?? Path.Combine(AppsKept.Folder, "tasks");

	private static string Switched => Path.Combine(Folder, "switched.txt");

	private static string Gone => Path.Combine(Folder, "deleted.txt");

	private static readonly object Gate = new object();

	// (the tests keep all of it here instead: on this PC a test makes only a few files)
	internal static ConcurrentDictionary<string, string>? QaKept;

	private static string[] Lines(string file) => QaKept != null ? QaKept.GetValueOrDefault(file)?.Split("\r\n", StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>() : File.Exists(file) ? File.ReadAllLines(file) : Array.Empty<string>();

	internal static string Text(string file) => QaKept == null ? File.ReadAllText(file) : file.Length == 0 || file.Contains('\0') ? throw new ArgumentException("no name of a file") : QaKept.TryGetValue(file, out string? s) ? s : throw new FileNotFoundException(file);

	// By its path: whether it was on before the first change here.
	internal static Dictionary<string, bool> Before()
	{
		try { return Exactly(); }
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Logger.Log("Tasks: what was before: " + ex.Message);
			return new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
		}
	}

	private static Dictionary<string, bool> Exactly()
	{
		Dictionary<string, bool> d = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
		foreach (string line in Lines(Switched))
		{
			if (line.Length > 2 && line[1] == '|')
			{
				d[line.Substring(2)] = line[0] == '1';
			}
		}
		return d;
	}

	private static void Write(string file, IEnumerable<string> lines)
	{
		if (QaKept != null)
		{
			QaKept[file] = string.Join("\r\n", lines);
			return;
		}
		Through(file + ".new", string.Concat(lines.Select(l => l + "\r\n")), new UTF8Encoding(false));
		File.Move(file + ".new", file, true);
	}

	// As far as the disk itself: the task is changed right after it, and when the power goes then, this must not be what is missing.
	private static void Through(string file, string text, Encoding letters)
	{
		Directory.CreateDirectory(Folder);
		using FileStream f = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None);
		f.Write(letters.GetPreamble());
		f.Write(letters.GetBytes(text));
		f.Flush(true);
	}

	// Null: done. What it was is written down first, and that is asked of Windows: the list may show what it was a while ago.
	internal static string? Set(ITskHost host, TskTask t, bool on)
	{
		lock (Gate)
		{
			if (host.One(t.Path) is not TskTask now)
			{
				return "it is not there any more";
			}
			bool was = now.State != TskTask.Off;
			Dictionary<string, bool> before;
			if (was == on)
			{
				// (somebody else has done it: when it is as it was before, there is nothing left to put back)
				try
				{
					before = Exactly();
					if (before.TryGetValue(t.Path, out bool first) && first == on)
					{
						before.Remove(t.Path);
						Write(Switched, before.Select(p => (p.Value ? "1|" : "0|") + p.Key));
					}
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
				{
					Logger.Log("Tasks: " + ex.Message);
				}
				return null;
			}
			bool added;
			try
			{
				before = Exactly();
				added = before.TryAdd(t.Path, was);
				if (added)
				{
					Write(Switched, before.Select(p => (p.Value ? "1|" : "0|") + p.Key));
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				return "what it was could not be written down, so nothing was changed: " + ex.Message;
			}
			string? wrong = host.Switch(t.Path, on);
			if (wrong == null ? before[t.Path] == on : added)
			{
				before.Remove(t.Path);
				try { Write(Switched, before.Select(p => (p.Value ? "1|" : "0|") + p.Key)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Logger.Log("Tasks: " + ex.Message); }
			}
			Logger.Log("Tasks: " + t.Path + (on ? ": on: " : ": off: ") + (wrong ?? "done"));
			return wrong;
		}
	}

	internal sealed record Deleted(DateTime When, string Path, string File, int Logon, string? Guard)
	{
		internal string Line => string.Join("|", When.ToString("s", CultureInfo.InvariantCulture), Logon.ToString(CultureInfo.InvariantCulture), File, Convert.ToBase64String(Encoding.UTF8.GetBytes(Guard ?? "")), Path);
	}

	// The lines as they stand in the file, understood or not. Another program may hold it for a moment; when it stays held the caller has
	// to know, because what could not be read must not be written over.
	private static string[] GoneLines()
	{
		for (int tries = 0; ; tries++)
		{
			try { return Lines(Gone); }
			catch (Exception ex) when (tries < 3 && ex is IOException or UnauthorizedAccessException) { System.Threading.Thread.Sleep(15); }
		}
	}

	// The ones that can be shown.
	internal static List<Deleted> All()
	{
		List<Deleted> all = new List<Deleted>();
		try
		{
			foreach (string line in GoneLines())
			{
				string[] p = line.Split('|', 5);
				if (p.Length == 5 && DateTime.TryParse(p[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime when) && int.TryParse(p[1], out int logon))
				{
					try
					{
						string guard = Encoding.UTF8.GetString(Convert.FromBase64String(p[3]));
						all.Add(new Deleted(when, p[4], p[2], logon, guard.Length > 0 ? guard : null));
					}
					catch (FormatException ex)
					{
						Logger.Log("Tasks: a line of the deleted ones is damaged: " + p[4] + ": " + ex.Message);
					}
				}
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Logger.Log("Tasks: deleted ones: " + ex.Message);
		}
		return all.OrderByDescending(d => d.When).ToList();
	}

	// Null: it is gone, and its description is kept. Without the copy nothing is deleted.
	internal static string? Delete(ITskHost host, TskTask t)
	{
		lock (Gate)
		{
			(string? xml, string? guard, string? wrong) = host.Copy(t.Path);
			if (xml == null)
			{
				return "its description could not be read, so it was not deleted: " + wrong;
			}
			// (the list may show what it was a while ago: how it signs in is taken from what is kept)
			TskTask now = new TskTask { Path = t.Path, Xml = xml };
			TskWords.Fill(now);
			if (now.Password && !t.Password)
			{
				return "it was changed meanwhile and runs with a password now. Look at it again first";
			}
			string name = string.Concat(t.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == '|' ? '_' : c)), file = Path.Combine(Folder, (name.Length > 80 ? name.Substring(0, 80) : name) + " " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss.fff", CultureInfo.InvariantCulture) + ".xml");
			try
			{
				string[] before = GoneLines();
				Keep(file, xml);
				Write(Gone, before.Prepend(new Deleted(DateTime.Now, t.Path, file, now.LogonKind, guard).Line));
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				Away(file);   // (no list knows of it)
				return "its copy could not be written, so it was not deleted: " + ex.Message;
			}
			wrong = host.Delete(t.Path);
			if (wrong != null)
			{
				Forget(file);
			}
			Logger.Log("Tasks: " + t.Path + ": deleted: " + (wrong ?? "done"));
			return wrong;
		}
	}

	// Only the line of this one goes. When the list cannot be read, both stay.
	private static void Forget(string file)
	{
		try
		{
			Write(Gone, GoneLines().Where(line => line.Split('|', 5) is not [_, _, string f, ..] || !f.Equals(file, StringComparison.OrdinalIgnoreCase)));
			Away(file);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Logger.Log("Tasks: " + ex.Message);
		}
	}

	private static void Keep(string file, string xml)
	{
		if (QaKept != null)
		{
			QaKept[file] = xml;
			return;
		}
		Through(file, xml, Encoding.Unicode);
	}

	private static void Away(string file)
	{
		if (QaKept != null)
		{
			QaKept.TryRemove(file, out _);
			return;
		}
		try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Logger.Log("Tasks: " + ex.Message); }
	}

	internal static string? PutBack(ITskHost host, Deleted d, out bool plain) => PutBack(host, d, out plain, out _);

	// plain: it is there again, but with the rights Windows gives by itself. over: one of its starts had its last time already, and is off.
	internal static string? PutBack(ITskHost host, Deleted d, out bool plain, out bool over)
	{
		(plain, over) = (false, false);
		lock (Gate)
		{
			string xml;
			try { xml = Text(d.File); }
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return "its copy cannot be read: " + ex.Message; }
			(string? wrong, plain) = host.Back(d.Path, TskAhead.Of(xml, DateTime.Now, out over), d.Guard, d.Logon);
			if (wrong == null)
			{
				Forget(d.File);
			}
			Logger.Log("Tasks: " + d.Path + ": put back: " + (wrong ?? "done"));
			return wrong != null && d.Logon is 1 or 6 ? wrong + ". Export it here and import it in Windows' own list, which asks for the password." : wrong;
		}
	}
}

// A new task as the form has it, and the description Windows wants.
internal sealed class TskNew
{
	internal const int SignIn = 0, Start = 1, Daily = 2, Once = 3, Idle = 4;

	internal static readonly string[] Words = { "When you sign in", "When this PC starts", "Every day", "Once", "When nobody uses this PC" };

	internal string Name = "", File = "", Arguments = "";

	internal int When;

	internal DateTime At = DateTime.Today.AddDays(1.0).AddHours(9.0);

	internal bool Highest;

	internal string? For;   // who sits at the screen, when this window runs in another account: an administrator had to give a password

	// (that one may have no administrator rights, and nobody is signed in when the PC starts: then it runs in the account of this window)
	private bool Apart => For != null && (When == Start || Highest);

	// Whose account it is, where that is not plain.
	internal string Runs(string user) => For == null ? When == Start ? "It runs in your account before anyone signs in, so it can show no window." : ""
		: When == Start ? "It runs in the account of " + user + " before anyone signs in, so it can show no window."
		: Highest ? "It runs in the account of " + user + ", which has the rights for it. " + For + " sees no window of it."
		: When == SignIn ? "It starts when " + For + " signs in, and runs in that account." : "It runs in the account of " + For + ", while that one is signed in.";

	// Null: it can be made. Otherwise what is missing.
	internal string? Wrong => Name.Trim().Length == 0 ? "Give it a name." : Name.AsSpan().IndexOfAny("\\/:*?\"<>|") >= 0 ? "A name cannot have \\ / : * ? \" < > | in it." : File.Trim().Length == 0 ? "Choose the program it runs." : When == Once && At <= DateTime.Now ? "This time is over." : null;

	// (at the start of the PC nobody is signed in yet: then it runs in your account without a window)
	internal int Logon => When == Start || Apart ? 2 : 3;

	// The next time this hour comes. (A start that is over already would be made up for at once.)
	internal static DateTime Coming(TimeSpan clock) => DateTime.Today + clock is var t && t > DateTime.Now ? t : t.AddDays(1.0);

	// user: the account of this window.
	internal string Xml(string user)
	{
		string who = For ?? user;
		XNamespace n = "http://schemas.microsoft.com/windows/2004/02/mit/task";
		string at = (When == Daily && At <= DateTime.Now ? Coming(At.TimeOfDay) : At).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
		XElement trigger = When switch
		{
			SignIn => new XElement(n + "LogonTrigger", new XElement(n + "Enabled", "true"), new XElement(n + "UserId", who)),
			Start => new XElement(n + "BootTrigger", new XElement(n + "Enabled", "true")),
			Daily => new XElement(n + "CalendarTrigger", new XElement(n + "StartBoundary", at), new XElement(n + "Enabled", "true"), new XElement(n + "ScheduleByDay", new XElement(n + "DaysInterval", "1"))),
			Once => new XElement(n + "TimeTrigger", new XElement(n + "StartBoundary", at), new XElement(n + "Enabled", "true")),
			_ => new XElement(n + "IdleTrigger", new XElement(n + "Enabled", "true"))
		};
		string file = File.Trim().Trim('"');
		XElement exec = new XElement(n + "Exec", new XElement(n + "Command", file));
		if (Arguments.Trim().Length > 0)
		{
			exec.Add(new XElement(n + "Arguments", Arguments.Trim()));
		}
		if (Path.GetDirectoryName(file) is { Length: > 0 } folder)
		{
			exec.Add(new XElement(n + "WorkingDirectory", folder));
		}
		return new XElement(n + "Task", new XAttribute("version", "1.2"),
			new XElement(n + "RegistrationInfo", new XElement(n + "Date", DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)), new XElement(n + "Author", who)),
			new XElement(n + "Triggers", trigger),
			new XElement(n + "Principals", new XElement(n + "Principal", new XAttribute("id", "Author"), new XElement(n + "UserId", Apart ? user : who), new XElement(n + "LogonType", Logon == 2 ? "S4U" : "InteractiveToken"), new XElement(n + "RunLevel", Highest ? "HighestAvailable" : "LeastPrivilege"))),
			new XElement(n + "Settings", new XElement(n + "MultipleInstancesPolicy", "IgnoreNew"), new XElement(n + "DisallowStartIfOnBatteries", "false"), new XElement(n + "StopIfGoingOnBatteries", "false"), new XElement(n + "StartWhenAvailable", When is Daily or Once ? "true" : "false"), new XElement(n + "ExecutionTimeLimit", "PT0S"), new XElement(n + "Enabled", "true")),
			new XElement(n + "Actions", new XAttribute("Context", "Author"), exec)).ToString();
	}
}
