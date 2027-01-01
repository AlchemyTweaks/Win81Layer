#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Win81Layer;

// The places of Windows from which something starts without being asked for. They stand in the list in this order.
internal enum AutoWhere : byte { SignIn, Tasks, Services, Drivers, Explorer, Logon, Instead, Office, Setup, Network, Printing, Codecs, Boot, Wmi, Known }

// How one is switched off.
internal enum AutoHow : byte
{
	None,      // it is only shown
	Flag,      // Windows, or Office, looks at a switch of its own: that one is set
	Away,      // its value or key is taken out and kept here
	Line,      // its entry is taken out of the list a value holds
	Task, Service, Wmi
}

internal sealed class AutoItem
{
	internal AutoItem As(bool on)
	{
		AutoItem i = (AutoItem)MemberwiseClone();
		i.On = on;
		return i;
	}

	internal string Id = "";       // the same at every reading

	internal AutoWhere Where;

	internal string Name = "", About = "", Command = "";

	internal string File = "";     // what is really run or loaded: with "rundll32 x.dll" the library

	internal string Host = "";     // the program of Windows that runs it, if it is one that runs anything

	internal bool Vague;           // such a program does something here that is no file: whose it is cannot be said

	internal string Starts = "", Whom = "";

	internal string Place = "", Entry = "";   // the key (or folder, or task) and the name in it

	internal List<string> More = new List<string>();   // the other keys it stands in

	internal DateTime When;        // when its own key was written last; default: Windows keeps only one time for the whole place

	internal bool On = true;

	internal AutoHow How;

	internal List<RegStep> Off = new List<RegStep>();   // Flag, Away: what switches it off

	internal List<RegStep>? Again;  // Flag: what switches it on when it was not switched off here

	internal string Between = "";  // Line: what stands between two entries; "\0" for a value of several lines

	internal string? Left = "";    // Line: what the value becomes when it was the only entry; null: it goes

	internal string? Locked;       // why it is left alone

	internal string? IfWindows;    // the same, when Windows itself signed it

	internal string? Ask;          // what to know before it is switched off

	internal bool Erasable;        // its entry can go for good once it is off

	internal object? Tag;          // the service, the task, the binding

	internal AutoKept? Kept;       // it was changed here: what it was before

	internal bool WasOn = true;    // and whether it started by itself then

	internal bool Mine => Kept != null || Before;

	internal bool Before;          // a task or service that was changed here, in this list or in its own window

	internal DateTime Returned;      // it was switched off here at this time, and has come back by itself

	internal AutoCost? Cost;

	internal bool News, Changed, Gone;    // compared with the saved state

	internal string Was = "";      // the command it had then

	internal string Key => Where + "|" + Id;
}

// One reading of one place. What could not be read is noted, and the rest still comes.
internal sealed class AutoLook
{
	internal const string Machine = "HKEY_LOCAL_MACHINE", Me = "HKEY_CURRENT_USER", Users = "HKEY_USERS";

	internal const string Cv = @"\SOFTWARE\Microsoft\Windows\CurrentVersion", Narrow = @"\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion", Nt = @"\SOFTWARE\Microsoft\Windows NT\CurrentVersion", NarrowNt = @"\SOFTWARE\WOW6432Node\Microsoft\Windows NT\CurrentVersion";

	internal const string Control = Machine + @"\SYSTEM\CurrentControlSet\Control", Manager = Control + @"\Session Manager";

	internal readonly IAutoHost H;

	internal readonly AutoWhere Where;

	internal readonly CancellationToken Stop;

	internal readonly List<AutoItem> Found = new List<AutoItem>();

	internal readonly List<string> Unread = new List<string>();

	private readonly Dictionary<string, (string Name, string File, DateTime When)> _parts = new Dictionary<string, (string, string, DateTime)>(StringComparer.OrdinalIgnoreCase);

	internal AutoLook(IAutoHost h, AutoWhere where, CancellationToken stop) => (H, Where, Stop) = (h, where, stop);

	private void Note(string key, int error)
	{
		if (error is not (0 or RegKeys.Gone or 3))
		{
			Unread.Add(RegKeys.Short(key) + ": " + RegKeys.Why(error));
		}
	}

	internal List<RegVal> Values(string key)
	{
		Stop.ThrowIfCancellationRequested();
		List<RegVal> all = H.Values(key, out int e);
		Note(key, e);
		return all;
	}

	internal List<string> Names(string key)
	{
		Stop.ThrowIfCancellationRequested();
		List<string> all = H.Names(key, out int e);
		Note(key, e);
		return all;
	}

	internal RegVal? Value(string key, string name)
	{
		RegVal? v = H.Value(key, name, out int e);
		Note(key, e);
		return v;
	}

	internal string Text(string key, string name) => Value(key, name) is { } v && RegText.IsText(v.Type) ? v.Type == RegVal.Multi ? string.Join(" ", RegText.Lines(v.Data)) : RegText.Str(v.Data).Trim() : "";

	internal AutoItem Add(string name, string command, string place, string entry, bool narrow = false)
	{
		AutoItem i = new AutoItem { Where = Where, Name = name, Command = command, Place = place, Entry = entry, Id = place + "|" + entry };
		if (command.Length > 0)
		{
			(i.File, i.Host, i.Vague) = AutoFiles.Of(command, narrow, H);
		}
		Found.Add(i);
		return i;
	}

	// The program or library behind a number in braces.
	internal (string Name, string File, DateTime When) Part(string id, bool narrow = false)
	{
		if (_parts.TryGetValue(id + narrow, out (string, string, DateTime) had))
		{
			return had;
		}
		(string Name, string File, DateTime When) r = ("", "", default);
		string wide = Machine + @"\SOFTWARE\Classes\CLSID\", small = Machine + @"\SOFTWARE\Classes\WOW6432Node\CLSID\", mine = Me + @"\SOFTWARE\Classes\CLSID\";
		foreach (string top in narrow ? new[] { small, mine, wide } : new[] { mine, wide, small })
		{
			string at = top + id;
			string name = H.Value(at, "", out int e) is { } v ? RegText.Str(v.Data).Trim() : "";
			if (e is not (0 or RegKeys.Gone) || e == RegKeys.Gone && H.Written(at) == default)
			{
				continue;
			}
			string file = Server(at, "InprocServer32"), program = file.Length > 0 ? "" : Server(at, "LocalServer32");
			if (file.EndsWith("mscoree.dll", StringComparison.OrdinalIgnoreCase) && H.Value(at + @"\InprocServer32", "CodeBase", out _) is { } code)
			{
				file = RegText.Str(code.Data).Replace("file:///", "").Replace('/', '\\');   // (written in .NET: the library stands beside it)
			}
			if (file.Length == 0 && program.Length == 0 && H.Value(at, "AppID", out _) is { } app && H.Value(Machine + @"\SOFTWARE\Classes\AppID\" + RegText.Str(app.Data).Trim(), "LocalService", out _) is { } service)
			{
				file = H.Value(Machine + @"\SYSTEM\CurrentControlSet\Services\" + RegText.Str(service.Data).Trim() + @"\Parameters", "ServiceDll", out _) is { } of ? RegText.Str(of.Data).Trim() : "";   // (it lives in a service)
			}
			r = (r.Name.Length > 0 ? r.Name : Plain(name), file.Length > 0 ? AutoFiles.Whole(file, top == small, H) : program.Length > 0 ? AutoFiles.Of(program, false, H).File : "", H.Written(at));
			if (r.File.Length > 0)
			{
				break;
			}
		}
		_parts[id + narrow] = r;
		return r;
	}

	private string Server(string at, string kind) => H.Value(at + "\\" + kind, "", out _) is { } v ? RegText.Str(v.Data).Trim() : "";

	// "@%SystemRoot%\system32\x.dll,-12" is a place where a name lies, not a name.
	internal static string Plain(string s) => s.StartsWith('@') ? "" : s.Replace("&", "");
}

// A command as Windows reads it: which file it runs, and whose it is when a program of Windows is only the one that runs it.
internal static class AutoFiles
{
	internal static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows), System = Environment.SystemDirectory, Small = Windows + @"\SysWOW64";

	// What these do when they are told something is not theirs. Alone they are only themselves: the Explorer, the registry editor.
	private static readonly HashSet<string> Told = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "explorer.exe", "control.exe", "cmstp.exe", "net.exe", "net1.exe", "reg.exe", "regedit.exe", "hh.exe", "odbcconf.exe", "certutil.exe", "curl.exe", "wmic.exe", "sc.exe", "mmc.exe", "bitsadmin.exe", "netsh.exe", "runas.exe" };

	private static readonly HashSet<string> Hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "rundll32.exe", "regsvr32.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "wscript.exe", "cscript.exe", "mshta.exe", "msiexec.exe", "conhost.exe", "dllhost.exe", "forfiles.exe", "pcalua.exe", "installutil.exe", "regasm.exe", "msbuild.exe", "bash.exe", "wsl.exe", "schtasks.exe" };

	internal static (string File, string Host, bool Vague) Of(string command, bool narrow, IAutoHost h) => Of(command, narrow, h, 0);

	private static (string File, string Host, bool Vague) Of(string command, bool narrow, IAutoHost h, int deep)
	{
		string c = h.Expand(command.Trim());
		if (c.Length == 0)
		{
			return ("", "", false);
		}
		(string file, string rest) = Split(c, narrow, h);
		string name = Path.GetFileName(file.AsSpan()).ToString();
		if (!file.Contains('\\') && name.Length > 0)
		{
			// (only a name, and not in the folders of Windows: a program can have said where it lies. If not, nobody can say that it is gone)
			file = new[] { AutoLook.Me, AutoLook.Machine }.Select(top => h.Value(top + AutoLook.Cv + @"\App Paths\" + name, "", out _) is { } v ? h.Expand(RegText.Str(v.Data)).Trim('"') : "").FirstOrDefault(f => f.Contains('\\')) ?? "";
		}
		// (/NOUACCHECK is how Windows itself starts the desktop)
		if (!Hosts.Contains(name) && (!Told.Contains(name) || rest.Length == 0 || rest.Equals("/NOUACCHECK", StringComparison.OrdinalIgnoreCase)))
		{
			return (file, "", false);
		}
		string inner = "";
		switch (name.ToLowerInvariant())
		{
			case "rundll32.exe":
				while (rest.StartsWith('/') || rest.StartsWith('-'))
				{
					rest = rest.IndexOf(' ') is int next && next > 0 ? rest.Substring(next).Trim() : "";   // (rundll32 /d x.dll,Start)
				}
				inner = First(rest, ',');
				break;
			case "regsvr32.exe" or "regasm.exe" or "installutil.exe":
				inner = Words(rest).LastOrDefault(w => w[0] is not ('/' or '-')) ?? "";
				break;
			case "wscript.exe" or "cscript.exe" or "mshta.exe":
				inner = Words(rest).FirstOrDefault(w => w[0] != '/') ?? "";
				inner = inner.Contains(':') && inner.IndexOf(':') > 1 ? "" : inner;   // ("javascript:…": nothing that lies somewhere)
				break;
			case "powershell.exe" or "pwsh.exe":
				List<string> words = Words(rest);
				int at = words.FindIndex(w => w.StartsWith("-f", StringComparison.OrdinalIgnoreCase));
				inner = at >= 0 && at + 1 < words.Count ? words[at + 1] : "";
				break;
			case "cmd.exe":
				int then = Math.Max(rest.IndexOf("/c", StringComparison.OrdinalIgnoreCase), rest.IndexOf("/k", StringComparison.OrdinalIgnoreCase));
				if (then >= 0 && deep < 3 && !Several(rest.Substring(then + 2)))
				{
					string what = rest.Substring(then + 2).Trim();
					what = what.StartsWith("\"\"", StringComparison.Ordinal) ? what.Substring(1) : what;
					(string f, _, bool vague) = Of(what, narrow, h, deep + 1);
					inner = !vague && h.File(f).There ? f : "";
				}
				break;
			case "explorer.exe" or "control.exe" or "cmstp.exe" or "regedit.exe" or "hh.exe" or "mmc.exe":
				// ("explorer /root,C:\x.exe": what stands behind the comma is opened)
				inner = Words(rest).Select(w => w[0] == '/' ? w.Substring(w.IndexOf(',') + 1) : w).FirstOrDefault(w => w.Length > 0 && w[0] != '/' && h.File(Whole(w, narrow, h)).There) ?? "";
				break;
			case "reg.exe":
				inner = Words(rest) is { Count: > 1 } file_ && file_[0].Equals("import", StringComparison.OrdinalIgnoreCase) ? file_[1] : "";
				break;
			case "sc.exe" or "net.exe" or "net1.exe":
				inner = Service(Words(rest), name.StartsWith("sc", StringComparison.OrdinalIgnoreCase), h);
				break;
			case "conhost.exe":
				if (deep < 3 && rest.IndexOf(' ') is int cut && rest.StartsWith("--", StringComparison.Ordinal) && cut > 0)
				{
					(string f, _, bool vague) = Of(rest.Substring(cut), narrow, h, deep + 1);
					inner = vague ? "" : f;
				}
				break;
		}
		inner = inner.Length > 0 ? Whole(inner, narrow, h) : "";
		return inner.Contains('\\') ? (inner, name, false) : (file, name, true);
	}

	// "a.exe & b.exe": the first of them does not speak for the others. (Between marks it is a part of a name.)
	private static bool Several(string c)
	{
		bool quoted = false;
		foreach (char x in c.TrimStart().StartsWith("\"\"", StringComparison.Ordinal) ? c.TrimStart().AsSpan(1) : c)
		{
			quoted ^= x == '"';
			if (!quoted && x is '&' or '|')
			{
				return true;
			}
		}
		return false;
	}

	// "sc start wuauserv" and "sc config upnphost start= auto", as tasks of Windows do it: what runs then is the service, so its file is what
	// counts. Whatever stops it, switches it off or changes anything else about it runs nothing of it: that is not hidden behind its file.
	private static string Service(List<string> words, bool sc, IAutoHost h)
	{
		string Word(int n) => words[n].ToLowerInvariant();
		bool starts = words.Count >= 2 && Word(0) switch
		{
			"start" => true,
			"config" => sc && string.Concat(words.Skip(2)).ToLowerInvariant() is "start=auto" or "start=delayed-auto",
			"triggerinfo" => sc && words.Count > 2 && words.Skip(2).All(w => w.StartsWith("start/", StringComparison.OrdinalIgnoreCase)),
			_ => false
		};
		if (!starts)
		{
			return "";
		}
		string key = AutoLook.Machine + @"\SYSTEM\CurrentControlSet\Services\" + words[1];
		string Text(string at, string name) => h.Value(at, name, out _) is { } v && RegText.IsText(v.Type) ? RegText.Str(v.Data).Trim() : "";
		string dll = Text(key + @"\Parameters", "ServiceDll");
		dll = dll.Length > 0 ? dll : Text(key, "ServiceDll");
		string program = dll.Length > 0 ? "" : Text(key, "ImagePath");
		return dll.Length > 0 ? dll : program.Length == 0 || program.Contains("svchost.exe", StringComparison.OrdinalIgnoreCase) ? "" : Split(h.Expand(program), false, h).File;
	}

	private static string First(string s, char end)
	{
		s = s.Trim();
		if (s.StartsWith('"'))
		{
			int q = s.IndexOf('"', 1);
			return q > 1 ? s.Substring(1, q - 1) : "";
		}
		int at = s.IndexOf(end);
		return (at >= 0 ? s.Substring(0, at) : s.Split(' ')[0]).Trim();
	}

	internal static List<string> Words(string s)
	{
		List<string> all = new List<string>();
		StringBuilder b = new StringBuilder();
		bool quoted = false;
		foreach (char c in s + " ")
		{
			if (c == '"')
			{
				quoted = !quoted;
			}
			else if (c == ' ' && !quoted)
			{
				if (b.Length > 0)
				{
					all.Add(b.ToString());
					b.Clear();
				}
			}
			else
			{
				b.Append(c);
			}
		}
		if (b.Length > 0)
		{
			all.Add(b.ToString().Trim());
		}
		return all.Where(w => w.Length > 0).ToList();
	}

	// C:\Program Files\a b\c.exe -x: without marks around it every space can be the end, and Windows takes the first file that is there.
	private static (string File, string After) Split(string c, bool narrow, IAutoHost h)
	{
		if (c.StartsWith('"'))
		{
			int q = c.IndexOf('"', 1);
			return q > 0 ? (Whole(c.Substring(1, q - 1), narrow, h), c.Substring(q + 1).Trim()) : (Whole(c.Trim('"'), narrow, h), "");
		}
		for (int at = c.IndexOf(' '), tries = 0; at > 0 && tries < 12; at = c.IndexOf(' ', at + 1), tries++)
		{
			string f = Whole(c.Substring(0, at), narrow, h);
			if (h.File(f).There)
			{
				return (f, c.Substring(at + 1).Trim());
			}
		}
		string all = Whole(c, narrow, h);
		if (h.File(all).There)
		{
			return (all, "");
		}
		foreach (string end in new[] { ".exe", ".dll", ".sys", ".cmd", ".bat", ".com", ".scr", ".vbs", ".js" })
		{
			int at = c.IndexOf(end, StringComparison.OrdinalIgnoreCase);
			if (at > 0 && (at + end.Length == c.Length || c[at + end.Length] is ' ' or ',' or '"'))
			{
				return (Whole(c.Substring(0, at + end.Length), narrow, h), c.Substring(at + end.Length).Trim());
			}
		}
		int space = c.IndexOf(' ');
		return space > 0 ? (Whole(c.Substring(0, space), narrow, h), c.Substring(space + 1).Trim()) : (all, "");
	}

	// The full path of a file as Windows would find it. A program of 32 bits looks into a system folder of its own.
	internal static string Whole(string file, bool narrow, IAutoHost h)
	{
		string f = h.Expand(file.Trim().Trim('"'));
		f = f.StartsWith(@"\??\", StringComparison.Ordinal) ? f.Substring(4) : f.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase) ? Windows + f.Substring(11) : f.StartsWith(@"\\?\", StringComparison.Ordinal) ? f.Substring(4) : f;
		if (f.StartsWith(@"system32\", StringComparison.OrdinalIgnoreCase) || f.StartsWith(@"syswow64\", StringComparison.OrdinalIgnoreCase))
		{
			f = Windows + "\\" + f;
		}
		if (narrow && f.StartsWith(System + "\\", StringComparison.OrdinalIgnoreCase))
		{
			string small = Small + f.Substring(System.Length);
			f = h.File(small).There ? small : f;
		}
		if (f.Contains('\\') || f.Length == 0 || f.AsSpan().IndexOfAny("/<>|*?") >= 0)
		{
			return f.Contains('\\') && Path.GetExtension(f).Length == 0 && h.File(f + ".exe").There ? f + ".exe" : f;
		}
		foreach (string folder in narrow ? new[] { Small, System, Windows } : new[] { System, Windows, System + @"\wbem", System + @"\WindowsPowerShell\v1.0" })
		{
			foreach (string end in f.Contains('.') ? new[] { "", ".dll", ".exe" } : new[] { ".exe", ".dll", "" })
			{
				string at = folder + "\\" + f + end;
				if (h.File(at).There)
				{
					return at;
				}
			}
		}
		return f;
	}

	internal static bool InWindows(string file) => file.StartsWith(Windows + "\\", StringComparison.OrdinalIgnoreCase);
}

// A list inside one value: "a,b c", or several lines.
internal static class AutoLines
{
	internal static List<string> Of(RegVal v, string between)
	{
		if (v.Type == RegVal.Multi)
		{
			return RegText.Lines(v.Data).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
		}
		return Ranges(RegText.Str(v.Data), between).Select(r => r.Text).ToList();
	}

	private static List<(string Text, int From, int To)> Ranges(string s, string between)
	{
		List<(string, int, int)> all = new List<(string, int, int)>();
		bool quoted = false;
		for (int i = 0, from = 0; i <= s.Length; i++)
		{
			quoted ^= i < s.Length && s[i] == '"';
			if (i == s.Length || !quoted && between.Contains(s[i]))
			{
				if (s.Substring(from, i - from).Trim() is { Length: > 0 } t)
				{
					all.Add((t, from, i));
				}
				from = i + 1;
			}
		}
		return all;
	}

	// The value without this entry, everything else to the letter as it was; null: it is not in it. At: its place, to put it back there.
	internal static RegVal? Without(RegVal v, string entry, string between, out int at)
	{
		if (v.Type == RegVal.Multi)
		{
			List<string> lines = RegText.Lines(v.Data);
			at = lines.FindIndex(l => l.Trim().Equals(entry, StringComparison.OrdinalIgnoreCase));
			if (at < 0)
			{
				return null;
			}
			lines.RemoveAt(at);
			return RegVal.Of(v.Name, lines);
		}
		string s = RegText.Str(v.Data);
		List<(string Text, int From, int To)> all = Ranges(s, between);
		at = all.FindIndex(r => r.Text.Equals(entry, StringComparison.OrdinalIgnoreCase));
		if (at < 0)
		{
			return null;
		}
		(int from, int to) = at + 1 < all.Count ? (all[at].From, all[at + 1].From) : at > 0 ? (all[at - 1].To, all[at].To) : (0, s.Length);
		return RegVal.Of(v.Name, s.Remove(from, to - from), v.Type);
	}

	internal static RegVal With(RegVal v, string entry, string between, int at)
	{
		if (v.Type == RegVal.Multi)
		{
			List<string> lines = RegText.Lines(v.Data);
			lines.Insert(Math.Clamp(at, 0, lines.Count), entry);
			return RegVal.Of(v.Name, lines);
		}
		string s = RegText.Str(v.Data);
		List<(string Text, int From, int To)> all = Ranges(s, between);
		char c = between[0];
		return RegVal.Of(v.Name, all.Count == 0 ? entry : at < all.Count ? s.Insert(all[Math.Max(0, at)].From, entry + c) : s.Substring(0, all[^1].To) + c + entry + s.Substring(all[^1].To), v.Type);
	}
}

// One place: what it is called, what is said of it, and how it is read.
internal sealed class AutoPlace
{
	internal readonly AutoWhere Where;

	internal readonly string Name, About;

	internal readonly bool Slow;   // it takes longer than the blink in which the page opens

	internal readonly Action<AutoLook> Read;

	private AutoPlace(AutoWhere where, string name, string about, Action<AutoLook> read, bool slow = false) => (Where, Name, About, Read, Slow) = (where, name, about, read, slow);

	internal static readonly AutoPlace[] All =
	{
		new AutoPlace(AutoWhere.SignIn, "When somebody signs in", "Programs that open with the desktop", SignIn),
		new AutoPlace(AutoWhere.Tasks, "Scheduled tasks", "What Windows runs at a time, at an event or at sign-in", Tasks, slow: true),
		new AutoPlace(AutoWhere.Services, "Services", "Programs without a window that start with this PC. The ones that start on request are on the page Services", l => Services(l, false), slow: true),
		new AutoPlace(AutoWhere.Drivers, "Drivers", "What lets Windows work with devices, and what programs put as deep as that", l => Services(l, true), slow: true),
		new AutoPlace(AutoWhere.Explorer, "Inside Explorer", "Libraries that Explorer loads: lines in menus, marks on icons, and the like", Explorer, slow: true),
		new AutoPlace(AutoWhere.Logon, "Signing in itself", "What asks for your password, checks it, and brings the desktop", Logon),
		new AutoPlace(AutoWhere.Instead, "Instead of other programs", "What starts in place of a program, beside it, or when it ends", Instead),
		new AutoPlace(AutoWhere.Office, "Office add-ins", "What Word, Excel, Outlook and the others load when they open", Office),
		new AutoPlace(AutoWhere.Setup, "Once for every user", "What Windows runs the first time somebody signs in", Setup),
		new AutoPlace(AutoWhere.Network, "Network", "What stands between programs and the network", Network),
		new AutoPlace(AutoWhere.Printing, "Printing", "Libraries the print service loads", Printing),
		new AutoPlace(AutoWhere.Codecs, "Films, music and pictures", "What programs load to open them", Codecs, slow: true),
		new AutoPlace(AutoWhere.Boot, "Before Windows is there", "What runs while this PC starts, before services and sign-in", Boot),
		new AutoPlace(AutoWhere.Wmi, "At an event (WMI)", "What Windows' own management runs when something happens", Wmi, slow: true),
		new AutoPlace(AutoWhere.Known, "Libraries of every program", "Windows loads these from its own folder for every program that asks for them", Known)
	};

	internal static AutoPlace Of(AutoWhere w) => All[Array.FindIndex(All, p => p.Where == w)];

	private const string M = AutoLook.Machine, U = AutoLook.Me;

	// ---- when somebody signs in

	private const string Approved = AutoLook.Cv + @"\Explorer\StartupApproved\";

	private static void SignIn(AutoLook l)
	{
		Runs(l, U, l.H.You);
		Runs(l, M, "For everyone");
		// (who else is signed in just now: the others' settings are not loaded, and nothing of them starts)
		foreach (string sid in l.Names(AutoLook.Users))
		{
			if (sid.StartsWith("S-1-5-21-", StringComparison.Ordinal) && !sid.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase) && !sid.Equals(l.H.User, StringComparison.OrdinalIgnoreCase))
			{
				Runs(l, AutoLook.Users + "\\" + sid, "For " + TskWords.User(sid));
			}
		}
		foreach (bool everyone in new[] { false, true })
		{
			string folder = l.H.Startup(everyone);
			List<string> files = l.H.Files(folder, out string? wrong);
			if (wrong != null)
			{
				l.Unread.Add(folder + ": " + wrong);
			}
			foreach (string f in files)
			{
				string name = Path.GetFileName(f);
				if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				AutoItem i = l.Add(Path.GetFileNameWithoutExtension(f), "", folder, name);
				(string target, string arguments) = name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? l.H.Link(f) : ("", "");
				(i.File, i.Command) = (f, f);
				if (target.Length > 0)
				{
					// (a shortcut to PowerShell or to wscript runs whatever it is told: what counts is that, as with a command)
					i.Command = arguments.Length == 0 ? target : (target.Contains(' ') ? "\"" + target + "\"" : target) + " " + arguments;
					(i.File, i.Host, i.Vague) = AutoFiles.Of("\"" + target + "\" " + arguments, false, l.H);
					i.File = i.File.Length > 0 ? i.File : target;
				}
				(i.Starts, i.Whom) = ("From the startup folder", everyone ? "For everyone" : l.H.You);
				i.When = l.H.File(f).Written;
				i.Erasable = true;
				Switch(l, i, (everyone ? M : U) + Approved + "StartupFolder", name);
			}
		}
		Packages(l);
	}

	// Windows leaves the entry where it is and looks here whether it may start.
	private static void Switch(AutoLook l, AutoItem i, string key, string name)
	{
		byte[]? now = l.Value(key, name)?.Data;
		i.How = AutoHow.Flag;
		i.On = StartupItems.IsOn(now);
		i.Off.Add(RegStep.Value(key, name, new RegVal(name, RegVal.Binary, StartupItems.Value(false, DateTime.UtcNow))));
		i.Again = new List<RegStep> { RegStep.Value(key, name, new RegVal(name, RegVal.Binary, StartupItems.Value(true, DateTime.UtcNow))) };
	}

	private static void Runs(AutoLook l, string hive, string whom)
	{
		foreach (bool narrow in new[] { false, true })
		{
			string top = hive + (narrow ? AutoLook.Narrow : AutoLook.Cv);
			foreach ((string key, string starts) in new[] { (@"\Run", "At every sign-in"), (@"\RunOnce", "Once, at the next sign-in"), (@"\RunOnceEx", "Once, at the next sign-in"), (@"\RunServices", "Before the sign-in"), (@"\RunServicesOnce", "Once, before the sign-in"), (@"\Policies\Explorer\Run", "At every sign-in, by policy") })
			{
				Run(l, top + key, starts, whom, narrow, key == @"\Run" ? hive + Approved + (narrow ? "Run32" : "Run") : null);
				if (key == @"\RunOnceEx")
				{
					foreach (string sub in l.Names(top + key))
					{
						Run(l, top + key + "\\" + sub, starts, whom, narrow, null);
					}
				}
			}
		}
		if (hive == M)
		{
			return;
		}
		foreach ((string key, string name, string starts) in new[] { (AutoLook.Nt + @"\Windows", "Load", "At every sign-in, as in old Windows"), (AutoLook.Nt + @"\Windows", "Run", "At every sign-in, as in old Windows"), (@"\Environment", "UserInitMprLogonScript", "At every sign-in, before the desktop") })
		{
			if (l.Text(hive + key, name) is { Length: > 0 } command)
			{
				AutoItem i = l.Add(name, command, hive + key, name);
				(i.Starts, i.Whom, i.How) = (starts, whom, AutoHow.Away);
				i.Off.Add(RegStep.Value(hive + key, name, null));
			}
		}
	}

	private static void Run(AutoLook l, string key, string starts, string whom, bool narrow, string? approved)
	{
		foreach (RegVal v in l.Values(key))
		{
			if (!RegText.IsText(v.Type) || RegText.Str(v.Data).Trim() is not { Length: > 0 } command)
			{
				continue;
			}
			AutoItem i = l.Add(v.Name.TrimStart('!', '*') is { Length: > 0 } n ? n : "(Default)", command, key, v.Name, narrow);
			(i.Starts, i.Whom) = (starts, whom);
			if (approved != null)
			{
				Switch(l, i, approved, v.Name);
				i.Erasable = true;
				continue;
			}
			i.How = AutoHow.Away;
			i.Off.Add(RegStep.Value(key, v.Name, null));
		}
	}

	// Apps from the Store have a switch of their own.
	private static void Packages(AutoLook l)
	{
		const string top = U + @"\SOFTWARE\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";
		foreach (string package in l.Names(top))
		{
			foreach (string task in l.Names(top + "\\" + package))
			{
				string at = top + "\\" + package + "\\" + task;
				if (l.H.Value(at, "UserEnabledStartupOnce", out _) == null || l.H.Value(at, "State", out _) is not { } state || RegText.Number(state) is not ulong n)
				{
					continue;
				}
				AutoItem i = l.Add(StartupItems.PackageName(package), "", at, "State");
				(i.About, i.Starts, i.Whom, i.Command, i.When) = ("An app from the Store", "At every sign-in", l.H.You, package + "\\" + task, l.H.Written(at));
				(i.How, i.On) = (AutoHow.Flag, n is 2 or 4);
				i.Off.Add(RegStep.Value(at, "State", RegVal.Of("State", 1u)));
				i.Again = new List<RegStep> { RegStep.Value(at, "State", RegVal.Of("State", 2u)) };
			}
		}
	}

	// ---- tasks, services, drivers

	private static void Tasks(AutoLook l)
	{
		Dictionary<string, bool> before = l.H.Switched();
		foreach (TskTask t in l.H.Tasks.Read(false))
		{
			AutoItem i = new AutoItem { Where = AutoWhere.Tasks, Id = t.Path, Name = t.Name, Place = t.Path, About = t.About, How = AutoHow.Task, On = t.State != TskTask.Off, Tag = t, Erasable = true };
			if (t.Acts.FirstOrDefault(a => a.File.Length > 0) is TskAct a)
			{
				i.Command = (a.File.Contains(' ') && a.Arguments.Length > 0 ? "\"" + a.File + "\"" : a.File) + (a.Arguments.Length > 0 ? " " + a.Arguments : "");
				(i.File, i.Host, i.Vague) = AutoFiles.Of(i.Command, false, l.H);
			}
			else if (Between(t.Xml, "<ClassId>", "</ClassId>") is { Length: > 0 } id)
			{
				(i.File, i.Command) = (l.Part(id.ToUpperInvariant()).File, id);
			}
			i.About = i.About.Length > 0 ? i.About : t.Acts.FirstOrDefault()?.What ?? "";
			i.Starts = t.When.Length > 0 ? string.Join("  ·  ", t.When.Take(3)) : "When a program asks for it";
			i.Whom = t.Account.Length > 0 ? "As " + TskWords.User(t.Account) : "";
			i.When = DateTime.TryParse(t.Made, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateTime made) && made.Year > 2005 ? made : default;
			i.Before = before.TryGetValue(t.Path, out bool was) && was != i.On;
			i.Ask = TskCare.Of(t);
			l.Found.Add(i);
		}
	}

	private static string Between(string s, string from, string to) => s.IndexOf(from, StringComparison.Ordinal) is int a && a >= 0 && s.IndexOf(to, a, StringComparison.Ordinal) is int b && b > 0 ? s.Substring(a + from.Length, b - a - from.Length).Trim() : "";

	private static void Services(AutoLook l, bool drivers)
	{
		Dictionary<string, ServiceTable.Starts> before = l.H.Started();
		HashSet<string> copied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (ServiceTable.Service s in l.H.Services(drivers))
		{
			bool each = s.Template.Length > 0;   // (everybody who signs in has a copy of it: what starts is said once, where they are made from)
			if (each && !copied.Add(s.Book))
			{
				continue;
			}
			bool mine = before.TryGetValue(s.Book, out ServiceTable.Starts was), off = s.Start == ServiceTable.StartWords[(int)ServiceTable.Starts.Off], hand = s.Start == ServiceTable.StartWords[(int)ServiceTable.Starts.ByHand];
			if (!mine && (off || hand && !drivers) || s.Start.Length == 0 && s.Path.Length == 0)
			{
				continue;
			}
			string key = M + @"\SYSTEM\CurrentControlSet\Services\" + s.Book;
			AutoItem i = new AutoItem { Where = l.Where, Id = s.Book, Name = s.Title, About = s.About, Command = s.Path, File = s.File, Place = key, How = AutoHow.Service, On = !off && (!hand || drivers), Tag = s, Before = mine, WasOn = !mine || was != ServiceTable.Starts.Off && (was != ServiceTable.Starts.ByHand || drivers) };
			i.Starts = drivers ? hand ? "When its device or program is there" : s.Start == "With Windows" ? "With Windows itself" : "With this PC" : s.Start == ServiceTable.StartWords[(int)ServiceTable.Starts.Later] ? "With this PC, a little later" : hand ? "On request" : off ? "Not at all" : each ? "At every sign-in" : "With this PC";
			i.Whom = each ? "For everyone, a copy for each" : "";
			string end = s.Name.Substring(s.Book.Length);
			i.Name = each && s.Title.EndsWith(end, StringComparison.OrdinalIgnoreCase) ? s.Title.Substring(0, s.Title.Length - end.Length) : s.Title;   // ("Clipboard_4f2a1")
			if (!drivers && s.Group.Length > 0 && s.Path.Contains("svchost.exe", StringComparison.OrdinalIgnoreCase))
			{
				// (one of many in a program of Windows: what counts is its library)
				string dll = l.H.Value(key + @"\Parameters", "ServiceDll", out _) is { } d ? RegText.Str(d.Data) : l.H.Value(key, "ServiceDll", out _) is { } e ? RegText.Str(e.Data) : "";
				if (dll.Length == 0 && !each && s.Name.LastIndexOf('_') is int cut && cut > 0)
				{
					dll = l.H.Value(key.Substring(0, key.Length - s.Name.Length + cut) + @"\Parameters", "ServiceDll", out _) is { } p ? RegText.Str(p.Data) : "";   // (the copy of it that each user has)
				}
				i.Host = "svchost.exe";
				i.File = dll.Length > 0 ? AutoFiles.Whole(dll, false, l.H) : i.File;
				i.Vague = dll.Length == 0;
			}
			i.When = l.H.Written(key);
			i.Locked = SvcCare.Left(s);
			i.Ask = SvcCare.Of(s) ?? (drivers ? "The device or program it belongs to may stop working." : null);
			l.Found.Add(i);
		}
	}

	// ---- Explorer

	private static readonly string[] Views = { M + @"\SOFTWARE\Classes\", U + @"\SOFTWARE\Classes\", M + @"\SOFTWARE\Classes\WOW6432Node\" };

	private static void Explorer(AutoLook l)
	{
		const string blocked = @"\Shell Extensions\Blocked";
		Dictionary<string, AutoItem> known = new Dictionary<string, AutoItem>(StringComparer.OrdinalIgnoreCase);
		HashSet<string> off = l.Values(U + AutoLook.Cv + blocked).Concat(l.Values(M + AutoLook.Cv + blocked)).Select(v => v.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
		HashSet<string> everyone = l.Values(M + AutoLook.Cv + blocked).Select(v => v.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

		// The same library stands in the menus of files, folders, drives and so on: one line for all of them.
		void Handlers(string under, string kind, string says)
		{
			foreach (string view in Views)
			{
				foreach (string of in new[] { "*", "AllFilesystemObjects", "Directory", @"Directory\Background", "Folder", "Drive", "DesktopBackground", "LibraryFolder", @"LibraryFolder\Background" })
				{
					string key = view + of + @"\shellex\" + under;
					foreach (string name in l.Names(key))
					{
						string at = key + "\\" + name, id = name.StartsWith('{') ? name : l.H.Value(at, "", out _) is { } v ? RegText.Str(v.Data).Trim() : "";
						if (!id.StartsWith('{'))
						{
							continue;
						}
						bool narrow = view.Contains("WOW6432Node", StringComparison.OrdinalIgnoreCase);
						if (known.TryGetValue(kind + id, out AutoItem? had))
						{
							had.More.Add(at);
							continue;
						}
						(string called, string file, DateTime when) = l.Part(id, narrow);
						AutoItem i = new AutoItem { Where = AutoWhere.Explorer, Id = kind + "|" + id, Name = !name.StartsWith('{') ? name : called.Length > 0 ? called : id, File = file, Command = id, Place = at, Starts = says, When = l.H.Written(at), How = AutoHow.Flag, On = !off.Contains(id) };
						// (Explorer itself looks here before it loads one. In the user's own half it needs no administrator)
						i.Off.Add(RegStep.Value(U + AutoLook.Cv + blocked, id, RegVal.Of(id, i.Name)));
						i.Again = new List<RegStep> { RegStep.Value(U + AutoLook.Cv + blocked, id, null) };
						if (everyone.Contains(id))
						{
							i.Again.Add(RegStep.Value(M + AutoLook.Cv + blocked, id, null));
						}
						i.Whom = view.StartsWith(U, StringComparison.Ordinal) ? l.H.You : "For everyone";
						i.About = called;
						known[kind + id] = i;
						l.Found.Add(i);
					}
				}
			}
		}
		Handlers("ContextMenuHandlers", "menu", "Lines in the menu of the right button");
		Handlers("DragDropHandlers", "drag", "Lines in the menu after dragging");
		Handlers("PropertySheetHandlers", "pages", "Pages in Properties");
		Handlers("CopyHookHandlers", "copy", "Asked before a folder is copied or moved");
		Handlers("ColumnHandlers", "columns", "Columns in lists of files");

		AutoItem Part(string id, string name, string at, string entry, string says, bool narrow, bool value)
		{
			(string called, string file, DateTime when) = l.Part(id, narrow);
			AutoItem i = new AutoItem { Where = l.Where, Id = at + "|" + entry, Name = name.Length > 0 && !name.StartsWith('{') ? name.Trim() : called.Length > 0 ? called : id, About = called, File = file, Command = id, Place = at, Entry = entry, Starts = says, Whom = at.StartsWith(U, StringComparison.Ordinal) ? l.H.You : "For everyone", How = AutoHow.Away };
			i.When = value ? default : l.H.Written(at);
			i.Off.Add(value ? RegStep.Value(at, entry, null) : RegStep.Key(at, null));
			l.Found.Add(i);
			return i;
		}
		foreach (string hive in new[] { M + AutoLook.Cv, U + AutoLook.Cv, M + AutoLook.Narrow })
		{
			bool narrow = hive.EndsWith(AutoLook.Narrow, StringComparison.Ordinal);
			string overlays = hive + @"\Explorer\ShellIconOverlayIdentifiers", helpers = hive + @"\Explorer\Browser Helper Objects", objects = hive + @"\Explorer\ShellServiceObjects";
			foreach (string name in l.Names(overlays))
			{
				Part(l.Text(overlays + "\\" + name, ""), name, overlays + "\\" + name, "", "Marks on icons. Windows shows only the first 15 of these", narrow, false);
			}
			foreach (string id in l.Names(objects))
			{
				AutoItem i = Part(id, l.Text(objects + "\\" + id, ""), objects + "\\" + id, "", "Loaded with the taskbar", narrow, false);
				i.IfWindows = "The taskbar of Windows is built from it.";
			}
			foreach (string id in l.Names(helpers))
			{
				Part(id, l.Text(helpers + "\\" + id, ""), helpers + "\\" + id, "", "Loaded by the old Internet Explorer", narrow, false);
			}
			foreach ((string key, string says, bool byName) in new[] { (@"\Explorer\ShellExecuteHooks", "Asked before a program opens", true), (@"\ShellServiceObjectDelayLoad", "Loaded with the taskbar", false), (@"\Explorer\SharedTaskScheduler", "Loaded with the desktop", true) })
			{
				foreach (RegVal v in l.Values(hive + key))
				{
					string text = RegText.IsText(v.Type) ? RegText.Str(v.Data).Trim() : "", id = byName ? v.Name : text;
					if (id.StartsWith('{'))
					{
						Part(id, byName ? text : v.Name, hive + key, v.Name, says, narrow, true).IfWindows = "The desktop of Windows is built from it.";
					}
				}
			}
		}
		foreach ((string key, string says) in new[] { (M + @"\SOFTWARE\Classes\PROTOCOLS\Filter", "Reads pages and files for programs of Windows"), (M + @"\SOFTWARE\Classes\PROTOCOLS\Handler", "Opens addresses for programs of Windows") })
		{
			foreach (string name in l.Names(key))
			{
				if (l.Text(key + "\\" + name, "CLSID") is { Length: > 0 } id)
				{
					Part(id, name, key + "\\" + name, "", says, false, false).IfWindows = "Programs of Windows open addresses through it.";
				}
			}
		}
	}

	// ---- signing in itself

	private const string Desktop = "Without it nobody gets a desktop after signing in.", Words = "Windows checks passwords through it. Taking it out can lock everybody out.";

	// The password, the PIN, the card and the Microsoft account, by their numbers: they stay whatever becomes of their signature.
	private static readonly HashSet<string> Ways = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"{60b78e88-ead8-445c-9cfd-0b87f74ea6cd}", "{D6886603-9D2F-4EB2-B667-1971041FA96B}", "{cb82ea12-9f71-446d-89e1-8d0924e1256e}",
		"{8FD7E19C-3BF7-489B-A72C-846AB3678C96}", "{94596c7e-3744-41ce-893e-bbf09122f76a}", "{1b283861-754f-4022-ad47-a5eaaa618894}", "{1ee7337f-85ac-45e2-a23c-37c753209769}", "{F8A0B131-5F68-486c-8040-7E8FC3C85BB6}"
	};

	private static void Logon(AutoLook l)
	{
		foreach ((string hive, string whom) in new[] { (M, "For everyone"), (U, l.H.You) })
		{
			string win = hive + AutoLook.Nt + @"\Winlogon";
			foreach ((string name, string says) in new[] { ("Userinit", "First after the sign-in: it prepares the desktop"), ("Shell", "The desktop itself"), ("Taskman", "In place of the Task Manager"), ("AppSetup", "At every sign-in, before the desktop"), ("VmApplet", "The page of Windows that sets its memory") })
			{
				if (l.Value(win, name) is not { } v || !RegText.IsText(v.Type))
				{
					continue;
				}
				foreach (string one in AutoLines.Of(v, ","))
				{
					AutoItem i = l.Add(name == "VmApplet" ? "SystemPropertiesPerformance" : Path.GetFileNameWithoutExtension(AutoFiles.Of(one, false, l.H).File), one, win, name);
					(i.Id, i.Starts, i.Whom) = (win + "|" + name + "|" + one, says, whom);
					bool own = name is "Userinit" or "Shell" && hive == M && AutoFiles.InWindows(i.File) && Path.GetFileName(i.File).ToLowerInvariant() is "userinit.exe" or "explorer.exe";
					(i.How, i.Between) = (AutoHow.Line, ",");
					i.Left = name == "Shell" && hive == M ? "explorer.exe" : null;
					own |= name == "Userinit" && hive == M && AutoLines.Of(v, ",").Count == 1;
					i.Locked = own ? Desktop : name == "VmApplet" ? "It only opens when somebody changes the memory of Windows." : null;
					i.Ask = "It stands where Windows starts the desktop from.";
				}
			}
			if (l.Value(hive + AutoLook.Cv + @"\Policies\System", "Shell") is { } shell && RegText.Str(shell.Data).Trim() is { Length: > 0 } text)
			{
				AutoItem i = l.Add(Path.GetFileNameWithoutExtension(AutoFiles.Of(text, false, l.H).File), text, hive + AutoLook.Cv + @"\Policies\System", "Shell");
				(i.Starts, i.Whom, i.How, i.Ask) = ("The desktop itself, by policy", whom, AutoHow.Away, "It stands where Windows starts the desktop from.");
				i.Off.Add(RegStep.Value(i.Place, "Shell", null));
			}
		}
		string notify = M + AutoLook.Nt + @"\Winlogon\Notify";
		foreach (string name in l.Names(notify))
		{
			AutoItem i = l.Add(name, l.Text(notify + "\\" + name, "DLLName"), notify + "\\" + name, "");
			(i.Starts, i.How, i.When) = ("Told of every sign-in, as in old Windows", AutoHow.Away, l.H.Written(i.Place));
			i.Off.Add(RegStep.Key(i.Place, null));
		}
		foreach (bool narrow in new[] { false, true })
		{
			string key = M + (narrow ? AutoLook.NarrowNt : AutoLook.Nt) + @"\Windows";
			if (l.Value(key, "AppInit_DLLs") is not { } list || !RegText.IsText(list.Type))
			{
				continue;
			}
			bool used = l.Value(key, "LoadAppInit_DLLs") is { } load && RegText.Number(load) is ulong n && n != 0UL;
			foreach (string one in AutoLines.Of(list, ", "))
			{
				AutoItem i = l.Add(Path.GetFileName(one.Trim('"')), one, key, "AppInit_DLLs", narrow);
				(i.Id, i.How, i.Between, i.Starts) = (key + "|AppInit|" + one, AutoHow.Line, ", ", used ? "Loaded into every program that has a window" : "Windows leaves this list alone: it is switched off as a whole");
			}
		}
		foreach ((string key, string says) in new[] { ("Credential Providers", "A way to sign in: a password, a PIN, a card"), ("Credential Provider Filters", "Decides which ways to sign in are shown"), ("PLAP Providers", "A way to connect before signing in") })
		{
			string top = M + AutoLook.Cv + @"\Authentication\" + key;
			foreach (string id in l.Names(top))
			{
				(string called, string file, _) = l.Part(id);
				AutoItem i = new AutoItem { Where = l.Where, Id = top + "|" + id, Name = l.Text(top + "\\" + id, "") is { Length: > 0 } own ? own : called.Length > 0 ? called : id, File = file, Command = id, Place = top + "\\" + id, Starts = says, When = l.H.Written(top + "\\" + id), How = AutoHow.Away, IfWindows = "It is one of Windows' own ways to sign in.", Ask = "Make sure that you can sign in without it." };
				i.Locked = Ways.Contains(id) ? i.IfWindows : null;
				i.Off.Add(RegStep.Key(i.Place, null));
				l.Found.Add(i);
			}
		}
		foreach ((string key, string name, string says) in new[] { (@"\Lsa", "Authentication Packages", "Checks passwords"), (@"\Lsa", "Notification Packages", "Told of every new password"), (@"\Lsa", "Security Packages", "Proves who you are to other PCs"), (@"\Lsa\OSConfig", "Security Packages", "Proves who you are to other PCs"), (@"\SecurityProviders", "SecurityProviders", "Proves who you are to other PCs") })
		{
			if (l.Value(AutoLook.Control + key, name) is not { } v || !RegText.IsText(v.Type))
			{
				continue;
			}
			foreach (string one in AutoLines.Of(v, ","))
			{
				string file = one.Trim('"');
				if (file.Length == 0)
				{
					continue;
				}
				AutoItem i = l.Add(file, "", AutoLook.Control + key, name);
				(i.Id, i.Command, i.Starts, i.Locked) = (i.Place + "|" + name + "|" + one, one, says, Words);
				i.File = AutoFiles.Whole(file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? file : file + ".dll", false, l.H);
			}
		}
	}

	// ---- instead of others

	private static void Instead(AutoLook l)
	{
		foreach (bool narrow in new[] { false, true })
		{
			string nt = M + (narrow ? AutoLook.NarrowNt : AutoLook.Nt), top = nt + @"\Image File Execution Options";
			foreach (string program in l.Names(top))
			{
				string at = top + "\\" + program;
				// (a part of it can be for a program in one folder only)
				foreach (string key in new[] { at }.Concat(l.H.Names(at, out _).Select(s => at + "\\" + s)))
				{
					if (l.H.Value(key, "Debugger", out _) is { } v && RegText.Str(v.Data).Trim() is { Length: > 0 } command)
					{
						AutoItem i = l.Add(program, command, key, "Debugger", narrow);
						(i.Starts, i.How, i.When) = ("Every time somebody opens " + program, AutoHow.Away, l.H.Written(key));
						i.Off.Add(RegStep.Value(key, "Debugger", null));
						i.Locked = ProgramFile.Is(i.File) ? "It is this program. The settings have a switch for it, under Programs." : null;
						i.About = ProgramFile.Is(i.File) ? "This program opens its own window instead" : Path.GetFileName(i.File) + " opens instead";
					}
					if (l.H.Value(key, "VerifierDlls", out _) is { } d && RegText.Str(d.Data).Trim() is { Length: > 0 } dlls && l.H.Value(key, "GlobalFlag", out _) is { } flag && (RegText.Number(flag) ?? Hex(flag)) is ulong n && (n & 0x100UL) != 0UL)
					{
						AutoItem i = l.Add(program, dlls.Split(' ')[0], key, "VerifierDlls", narrow);
						(i.Starts, i.About, i.How, i.When) = ("Loaded into " + program, "A library is loaded into " + program, AutoHow.Away, l.H.Written(key));
						i.Off.Add(RegStep.Value(key, "VerifierDlls", null));
					}
				}
			}
			string ends = nt + @"\SilentProcessExit";
			foreach (string program in l.Names(ends))
			{
				if (l.Text(ends + "\\" + program, "MonitorProcess") is { Length: > 0 } command)
				{
					AutoItem i = l.Add(program, command, ends + "\\" + program, "MonitorProcess", narrow);
					(i.Starts, i.About, i.How, i.When) = ("When " + program + " ends", Path.GetFileName(i.File) + " runs when it ends", AutoHow.Away, l.H.Written(i.Place));
					i.Off.Add(RegStep.Value(i.Place, "MonitorProcess", null));
				}
			}
		}
		foreach (RegVal v in l.Values(AutoLook.Manager + @"\AppCertDlls"))
		{
			if (RegText.IsText(v.Type) && RegText.Str(v.Data).Trim() is { Length: > 0 } dll)
			{
				AutoItem i = l.Add(v.Name, dll, AutoLook.Manager + @"\AppCertDlls", v.Name);
				(i.Starts, i.How) = ("Loaded into every program that opens another one", AutoHow.Away);
				i.Off.Add(RegStep.Value(i.Place, v.Name, null));
			}
		}
		foreach (string hive in new[] { M + @"\SOFTWARE\Microsoft\Command Processor", U + @"\SOFTWARE\Microsoft\Command Processor", M + @"\SOFTWARE\WOW6432Node\Microsoft\Command Processor" })
		{
			if (l.Text(hive, "AutoRun") is { Length: > 0 } command)
			{
				AutoItem i = l.Add("Command Prompt", command, hive, "AutoRun");
				(i.Starts, i.How, i.Whom) = ("Every time a command prompt opens", AutoHow.Away, hive.StartsWith(U, StringComparison.Ordinal) ? l.H.You : "For everyone");
				i.Off.Add(RegStep.Value(hive, "AutoRun", null));
			}
		}
		foreach (string hive in new[] { M, U })
		{
			foreach ((string kind, string usual) in new[] { ("exefile", "\"%1\" %*"), ("comfile", "\"%1\" %*"), ("batfile", "\"%1\" %*"), ("cmdfile", "\"%1\" %*") })
			{
				string at = hive + @"\SOFTWARE\Classes\" + kind + @"\shell\open\command";
				if (l.H.Value(at, "", out _) is { } v && RegText.Str(v.Data).Trim() is { Length: > 0 } command && command != usual)
				{
					AutoItem i = l.Add("Every " + kind.Substring(0, 3) + " file", command, at, "");
					(i.Starts, i.Locked) = ("Every time such a file is opened", "Windows usually has only \"%1\" %* here. Programs open through this line, so it is put right in the registry editor and not taken out.");
				}
			}
		}
	}

	private static ulong? Hex(RegVal v) => RegText.IsText(v.Type) ? RegText.Typed(RegText.Str(v.Data), hex: true) : null;

	// ---- Office

	private static void Office(AutoLook l)
	{
		foreach ((string top, string whom) in new[] { (U + @"\SOFTWARE\Microsoft\Office\", l.H.You), (M + @"\SOFTWARE\Microsoft\Office\", "For everyone"), (M + @"\SOFTWARE\WOW6432Node\Microsoft\Office\", "For everyone"), (M + @"\SOFTWARE\Microsoft\Office\ClickToRun\REGISTRY\MACHINE\Software\Microsoft\Office\", "For everyone"), (M + @"\SOFTWARE\Microsoft\Office\ClickToRun\REGISTRY\MACHINE\Software\WOW6432Node\Microsoft\Office\", "For everyone") })
		{
			foreach (string app in new[] { "Word", "Excel", "PowerPoint", "Outlook", "Access", "OneNote", "Publisher", "MS Project", "Visio" })
			{
				string key = top + app + @"\Addins";
				foreach (string add in l.Names(key))
				{
					string at = key + "\\" + add;
					if (l.H.Value(at, "LoadBehavior", out _) is not { } how || RegText.Number(how) is not ulong n)
					{
						continue;
					}
					bool narrow = top.Contains("WOW6432Node", StringComparison.Ordinal);
					string id = new[] { U, M }.Select(h => l.H.Value(h + @"\SOFTWARE\Classes\" + (narrow ? @"WOW6432Node\" : "") + add + @"\CLSID", "", out _)).FirstOrDefault(v => v != null) is { } c ? RegText.Str(c.Data).Trim() : "";
					(_, string file, _) = id.StartsWith('{') ? l.Part(id, narrow) : default;
					// (the ones made with Visual Studio name a description of themselves)
					string manifest = l.Text(at, "Manifest").Split('|')[0].Replace("file:///", "").Replace('/', '\\');
					AutoItem i = new AutoItem { Where = l.Where, Id = at, Name = l.Text(at, "FriendlyName") is { Length: > 0 } own ? own : add, About = l.Text(at, "Description"), File = file is { Length: > 0 } ? file : manifest, Command = add, Place = at, Entry = "LoadBehavior", Starts = "Every time " + app + " opens", Whom = whom, When = l.H.Written(at), How = AutoHow.Flag, On = (n & 1UL) != 0UL || n == 16UL };
					i.Off.Add(RegStep.Value(at, "LoadBehavior", RegVal.Of(how.Name, n == 16UL ? 0u : (uint)n & ~1u)));
					i.Again = new List<RegStep> { RegStep.Value(at, "LoadBehavior", RegVal.Of(how.Name, 3u)) };
					l.Found.Add(i);
				}
			}
		}
	}

	// ---- once for every user

	private static void Setup(AutoLook l)
	{
		foreach (bool narrow in new[] { false, true })
		{
			string top = M + (narrow ? @"\SOFTWARE\WOW6432Node" : @"\SOFTWARE") + @"\Microsoft\Active Setup\Installed Components";
			foreach (string id in l.Names(top))
			{
				string at = top + "\\" + id, command = l.Text(at, "StubPath");
				if (command.Length == 0 || l.H.Value(at, "IsInstalled", out _) is { } there && RegText.Number(there) == 0UL)
				{
					continue;
				}
				if (!command.Contains('\\') && !command.Contains('.'))
				{
					continue;   // ("U", "/UserInstall": what older versions of Windows have left there runs nothing)
				}
				AutoItem i = l.Add(AutoLook.Plain(l.Text(at, "")) is { Length: > 0 } own ? own : l.Text(at, "ComponentID") is { Length: > 0 } part ? part : id, command, at, "StubPath", narrow);
				(i.Starts, i.How, i.When) = ("The first time somebody signs in, and after an update of it", AutoHow.Away, l.H.Written(at));
				i.Off.Add(RegStep.Value(at, "StubPath", null));
			}
		}
	}

	// ---- printing and network

	private static void Printing(AutoLook l)
	{
		const string print = AutoLook.Control + @"\Print\", why = "Windows prints through it.";
		foreach ((string key, string value, string says) in new[] { ("Monitors", "Driver", "Sends pages to printers"), ("Providers", "Name", "Finds printers of other PCs"), (@"Environments\Windows x64\Print Processors", "Driver", "Prepares pages for printers") })
		{
			foreach (string name in l.Names(print + key))
			{
				string at = print + key + "\\" + name, dll = l.Text(at, value);
				if (dll.Length == 0)
				{
					continue;   // (a folder of settings, no library)
				}
				AutoItem i = l.Add(name, "", at, "");
				string spool = AutoFiles.System + @"\spool\prtprocs\x64\" + dll;
				(i.Command, i.File, i.Starts, i.How, i.When, i.IfWindows, i.Ask) = (dll, value == "Driver" && key.EndsWith("Processors", StringComparison.Ordinal) && l.H.File(spool).There ? spool : AutoFiles.Whole(dll, false, l.H), says, AutoHow.Away, l.H.Written(at), why, "The printer it belongs to may stop printing.");
				i.Off.Add(RegStep.Key(at, null));
			}
		}
	}

	private static void Network(AutoLook l)
	{
		foreach (string order in new[] { "Order", "HwOrder" })
		{
			string key = AutoLook.Control + @"\NetworkProvider\" + order;
			if (l.Value(key, "ProviderOrder") is not { } v || order == "HwOrder" && l.Found.Count > 0 || !RegText.IsText(v.Type))
			{
				continue;   // (the second list is a copy of the first)
			}
			foreach (string one in AutoLines.Of(v, ","))
			{
				string at = M + @"\SYSTEM\CurrentControlSet\Services\" + one + @"\NetworkProvider";
				AutoItem i = l.Add(l.Text(at, "Name") is { Length: > 0 } own ? own : one, l.Text(at, "ProviderPath"), key, "ProviderOrder");
				(i.Id, i.Entry, i.How, i.Between, i.Starts, i.IfWindows, i.When) = (key + "|" + one, "ProviderOrder", AutoHow.Line, ",", "Told of every sign-in, to connect network drives", "Windows reaches the folders of other PCs through it.", l.H.Written(at));
				i.Command = one;
				i.Ask = "Network drives of it may stay away.";
			}
		}
		const string sock = M + @"\SYSTEM\CurrentControlSet\Services\WinSock2\Parameters\";
		Dictionary<string, AutoItem> known = new Dictionary<string, AutoItem>(StringComparer.OrdinalIgnoreCase);
		void One(string file, string name, string at, string says)
		{
			string whole = AutoFiles.Whole(file, false, l.H);
			if (known.TryGetValue(says + whole, out AutoItem? had))
			{
				had.More.Add(at);
				return;
			}
			AutoItem i = new AutoItem { Where = l.Where, Id = says + "|" + whole, Name = name.Length > 0 ? name : Path.GetFileName(whole), Command = file, File = whole, Place = at, Starts = says, When = l.H.Written(at), Locked = "The pieces of the network hang on one another here. Taking one out by hand can cut this PC off, so the program it came with has to do it." };
			known[says + whole] = i;
			l.Found.Add(i);
		}
		foreach (string n in l.Names(sock + @"Protocol_Catalog9\Catalog_Entries64"))
		{
			string at = sock + @"Protocol_Catalog9\Catalog_Entries64\" + n;
			if (l.H.Value(at, "PackedCatalogItem", out _) is { Data.Length: > 260 } packed)
			{
				int end = Array.IndexOf(packed.Data, (byte)0);
				string file = Encoding.Latin1.GetString(packed.Data, 0, end is >= 0 and < 260 ? end : 260);
				One(file, l.H.Value(at, "ProtocolName", out _) is { } p && AutoLook.Plain(RegText.Str(p.Data)) is { Length: > 0 } text ? text : "", at, "Between every program and the network");
			}
		}
		foreach (string n in l.Names(sock + @"NameSpace_Catalog5\Catalog_Entries64"))
		{
			string at = sock + @"NameSpace_Catalog5\Catalog_Entries64\" + n;
			if (l.Text(at, "LibraryPath") is { Length: > 0 } file)
			{
				One(file, AutoLook.Plain(l.Text(at, "DisplayString")), at, "Finds addresses for every program");
			}
		}
	}

	// ---- films, music and pictures

	private static void Codecs(AutoLook l)
	{
		const string why = "Windows plays films and music with it.";
		foreach (bool narrow in new[] { false, true })
		{
			string key = M + (narrow ? AutoLook.NarrowNt : AutoLook.Nt) + @"\Drivers32";
			foreach (RegVal v in l.Values(key))
			{
				if (RegText.IsText(v.Type) && RegText.Str(v.Data).Trim() is { Length: > 0 } dll)
				{
					AutoItem i = l.Add(v.Name, "", key, v.Name);
					(i.Command, i.File, i.How, i.IfWindows) = (dll, AutoFiles.Whole(dll, narrow, l.H), AutoHow.Away, why);
					i.Starts = (v.Name.StartsWith("vid", StringComparison.OrdinalIgnoreCase) ? "For films" : "For sound") + (narrow ? ", in programs of 32 bits" : "");
					i.Off.Add(RegStep.Value(key, v.Name, null));
				}
			}
			string classes = M + @"\SOFTWARE\Classes\" + (narrow ? @"WOW6432Node\" : "") + @"CLSID\";
			foreach ((string kind, string says, string left) in new[] { ("{083863F1-70DE-11d0-BD40-00A0C911CE86}", "For films and sound", why), ("{7ED96837-96F0-4812-B211-F13C24117ED3}", "To open pictures", "Windows opens pictures with it."), ("{AC757296-3522-4E11-9862-C17BE5A1767E}", "To save pictures", "Windows saves pictures with it.") })
			{
				string top = classes + kind + @"\Instance";
				foreach (string id in l.Names(top))
				{
					string real = l.H.Value(top + "\\" + id, "CLSID", out _) is { } c ? RegText.Str(c.Data).Trim() : id;
					(string called, string file, _) = l.Part(real, narrow);
					AutoItem i = new AutoItem { Where = l.Where, Id = top + "|" + id, Name = l.Text(top + "\\" + id, "FriendlyName") is { Length: > 0 } own ? own : called.Length > 0 ? called : id, File = file, Command = real, Place = top + "\\" + id, Starts = says + (narrow ? ", in programs of 32 bits" : ""), When = l.H.Written(top + "\\" + id), How = AutoHow.Away, IfWindows = left };
					i.Off.Add(RegStep.Key(i.Place, null));
					l.Found.Add(i);
				}
			}
		}
	}

	// ---- before Windows is there

	private static void Boot(AutoLook l)
	{
		foreach ((string name, string says) in new[] { ("BootExecute", "At every start of this PC"), ("BootExecuteNoPnpSync", "At every start of this PC"), ("PlatformExecute", "At every start of this PC"), ("SetupExecute", "At the next start of this PC, for a setup"), ("Execute", "At every start of this PC"), ("S0InitialCommand", "At the first start of this PC") })
		{
			if (l.Value(AutoLook.Manager, name) is not { } v || !RegText.IsText(v.Type))
			{
				continue;
			}
			foreach (string one in AutoLines.Of(v, "\0"))
			{
				string[] words = one.Split(' ', StringSplitOptions.RemoveEmptyEntries);
				bool check = words[0].Equals("autocheck", StringComparison.OrdinalIgnoreCase) && words.Length > 1;
				string program = check ? words[1] : words[0];
				AutoItem i = l.Add(program, "", AutoLook.Manager, name);
				(i.Id, i.Command, i.File, i.Starts, i.How, i.Between) = (i.Place + "|" + name + "|" + one, one, AutoFiles.Whole(program, false, l.H), says, AutoHow.Line, "\0");
				i.Locked = check && program.Equals("autochk", StringComparison.OrdinalIgnoreCase) ? "It checks the drives after a crash. Windows always has it." : null;
				i.Ask = "It runs before Windows is there, where nothing can help if something goes wrong. Its own program is the better place to take it out.";
			}
		}
	}

	private static void Wmi(AutoLook l)
	{
		foreach (AutoBinding b in l.H.Bindings())
		{
			AutoItem i = new AutoItem { Where = l.Where, Id = b.Space + "|" + b.Filter + "|" + b.Consumer, Name = b.Name, Command = b.Does, Place = b.Space, Entry = b.Kind, Starts = b.Query.Length > 0 ? "When this comes: " + b.Query : "When its event comes", How = AutoHow.Wmi, Tag = b };
			i.About = b.Kind switch { "CommandLineEventConsumer" => "Runs a command", "ActiveScriptEventConsumer" => "Runs a script", "LogFileEventConsumer" => "Writes to a file", "NTEventLogEventConsumer" => "Writes to the event log", "SMTPEventConsumer" => "Sends a mail", _ => b.Kind };
			if (b.File.Length > 0)
			{
				(i.File, i.Host, i.Vague) = AutoFiles.Of(b.File, false, l.H);
			}
			else if (b.Kind == "ActiveScriptEventConsumer")
			{
				i.Vague = true;
			}
			i.Locked = b.Kind == "NTEventLogEventConsumer" && b.Name == "SCM Event Log Consumer" ? "Every Windows has it. It only writes what services do to the event log." : null;
			l.Found.Add(i);
		}
	}

	private static void Known(AutoLook l)
	{
		foreach (RegVal v in l.Values(AutoLook.Manager + @"\KnownDLLs"))
		{
			if (!RegText.IsText(v.Type) || v.Name.StartsWith("DllDirectory", StringComparison.OrdinalIgnoreCase) || RegText.Str(v.Data).Trim() is not { Length: > 0 } dll)
			{
				continue;
			}
			if ((dll.StartsWith("xtajit", StringComparison.OrdinalIgnoreCase) || dll.StartsWith("wowarm", StringComparison.OrdinalIgnoreCase)) && System.Runtime.InteropServices.RuntimeInformation.OSArchitecture != System.Runtime.InteropServices.Architecture.Arm64)
			{
				continue;   // (Windows lists them everywhere, but only PCs with an ARM processor have them)
			}
			AutoItem i = l.Add(dll, "", AutoLook.Manager + @"\KnownDLLs", v.Name);
			(i.Command, i.File, i.Starts, i.Locked) = (dll, AutoFiles.Whole(dll, false, l.H), "With the first program that needs it", "Nearly every program needs it. Without this entry a program could be given a false one.");
		}
	}
}
