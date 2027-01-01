#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace Win81Layer;

internal enum RunKind { Nothing, Program, File, Folder, Web, Page, Unknown }

// What a line typed into Run means: what is started, with what after it, and what that is.
// File: what is handed to Windows; Full: the file or folder itself, for its picture and its name.
internal sealed record RunTarget(RunKind Kind, string File, string Args, string Full, string Title);

internal sealed record RunOffer(string Text, string Title, string Picture, bool Past, int Rank);

// The commands that were used before: the same list as that of Windows' own Run window, so both know the same.
internal static class RunPast
{
	private const string Shared = @"Software\Microsoft\Windows\CurrentVersion\Explorer\RunMRU";

	// (a test's own key)
	internal static string Key = Shared;

	internal const int Most = 26;

	internal static List<string> All()
	{
		List<string> all = new List<string>();
		try
		{
			using RegistryKey? k = Registry.CurrentUser.OpenSubKey(Key);
			foreach (char c in (k?.GetValue("MRUList") as string ?? "").Distinct())
			{
				if (k!.GetValue(c.ToString()) is string s && Bare(s) is { Length: > 0 } text && !all.Contains(text, StringComparer.OrdinalIgnoreCase))
				{
					all.Add(text);
				}
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Run: what was used before could not be read: " + ex.Message);
		}
		return all;
	}

	// (Windows ends each of them with "\1")
	private static string Bare(string s) => s.EndsWith("\\1", StringComparison.Ordinal) ? s[..^2] : s;

	// Windows keeps none when the user has asked it not to remember what is started.
	private static bool Wanted()
	{
		if (Key != Shared)
		{
			return true;
		}
		try
		{
			using RegistryKey? a = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
			using RegistryKey? p = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer");
			return a?.GetValue("Start_TrackProgs") is not 0 && p?.GetValue("NoRunMRU") is not 1;
		}
		catch
		{
			return true;
		}
	}

	internal static void Add(string text)
	{
		if (string.IsNullOrWhiteSpace(text) || !Wanted())
		{
			return;
		}
		List<string> all = All();
		all.RemoveAll(x => x.Equals(text, StringComparison.OrdinalIgnoreCase));
		all.Insert(0, text);
		Write(all);
	}

	internal static void Remove(string text)
	{
		List<string> all = All();
		if (all.RemoveAll(x => x.Equals(text, StringComparison.OrdinalIgnoreCase)) > 0)
		{
			Write(all);
		}
	}

	private static void Write(List<string> all)
	{
		try
		{
			using RegistryKey k = Registry.CurrentUser.CreateSubKey(Key);
			string order = "";
			for (int i = 0; i < Most; i++)
			{
				string name = ((char)('a' + i)).ToString();
				if (i < all.Count)
				{
					k.SetValue(name, all[i] + "\\1", RegistryValueKind.String);
					order += name;
				}
				else
				{
					k.DeleteValue(name, throwOnMissingValue: false);
				}
			}
			k.SetValue("MRUList", order, RegistryValueKind.String);
		}
		catch (Exception ex)
		{
			Logger.Log("Run: what was used could not be kept: " + ex.Message);
		}
	}
}

internal static class RunKnown
{
	// What people type most, with a name one can read and find it by.
	private static readonly Dictionary<string, string> Named = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		["cmd"] = "Command Prompt", ["powershell"] = "Windows PowerShell", ["pwsh"] = "PowerShell", ["wt"] = "Terminal", ["regedit"] = "Registry Editor", ["notepad"] = "Notepad", ["calc"] = "Calculator",
		["mspaint"] = "Paint", ["taskmgr"] = "Task Manager", ["explorer"] = "File Explorer", ["control"] = "Control Panel", ["msconfig"] = "System Configuration", ["msinfo32"] = "System Information",
		["dxdiag"] = "DirectX Diagnostic Tool", ["winver"] = "About Windows", ["cleanmgr"] = "Disk Cleanup", ["resmon"] = "Resource Monitor", ["perfmon"] = "Performance Monitor", ["mstsc"] = "Remote Desktop",
		["osk"] = "On-Screen Keyboard", ["magnify"] = "Magnifier", ["snippingtool"] = "Snipping Tool", ["charmap"] = "Character Map", ["rstrui"] = "System Restore", ["sigverif"] = "File Signature Verification",
		["mmc"] = "Management Console", ["services.msc"] = "Services", ["devmgmt.msc"] = "Device Manager", ["diskmgmt.msc"] = "Disk Management", ["compmgmt.msc"] = "Computer Management",
		["eventvwr.msc"] = "Event Viewer", ["taskschd.msc"] = "Task Scheduler", ["gpedit.msc"] = "Local Group Policy Editor", ["secpol.msc"] = "Local Security Policy", ["lusrmgr.msc"] = "Local Users and Groups",
		["certmgr.msc"] = "Certificates of this user", ["certlm.msc"] = "Certificates of this computer", ["wf.msc"] = "Windows Defender Firewall", ["printmanagement.msc"] = "Print Management", ["tpm.msc"] = "Trusted Platform Module",
		["fsmgmt.msc"] = "Shared Folders", ["rsop.msc"] = "Resultant Set of Policy", ["virtmgmt.msc"] = "Hyper-V Manager",
		["appwiz.cpl"] = "Programs and Features", ["ncpa.cpl"] = "Network Connections", ["sysdm.cpl"] = "System Properties", ["mmsys.cpl"] = "Sound", ["desk.cpl"] = "Display Settings", ["powercfg.cpl"] = "Power Options",
		["main.cpl"] = "Mouse Properties", ["inetcpl.cpl"] = "Internet Properties", ["firewall.cpl"] = "Windows Defender Firewall", ["timedate.cpl"] = "Date and Time", ["intl.cpl"] = "Region", ["joy.cpl"] = "Game Controllers",
		["hdwwiz.cpl"] = "Device Manager"
	};

	private static readonly string[] First = { "cmd", "regedit", "services.msc", "devmgmt.msc", "shell:startup", "%appdata%", "control" };

	private static readonly string[] Runs = { ".exe", ".com", ".bat", ".cmd" };

	private static readonly string[] Also = { ".msc", ".cpl", ".lnk" };

	private static readonly Regex Scheme = new Regex("^[a-z][a-z0-9+.-]+:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	internal static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

	// ----- what it is

	// ask: it is about to be started, so a place on the network may be asked what is there (that can take its time).
	internal static RunTarget Find(string typed, bool ask = false)
	{
		string t = Environment.ExpandEnvironmentVariables(typed.Trim());
		if (t.Length == 0)
		{
			return new RunTarget(RunKind.Nothing, "", "", "", "");
		}
		if (t[0] == '"')
		{
			int end = t.IndexOf('"', 1);
			string inside = end < 0 ? t[1..] : t[1..end], rest = end < 0 ? "" : t[(end + 1)..].Trim();
			return Thing(inside, rest) ?? new RunTarget(RunKind.Unknown, inside, rest, "", "");
		}
		if (t.StartsWith("~", StringComparison.Ordinal) && (t.Length == 1 || t[1] is '\\' or '/'))
		{
			t = Home + t[1..];
		}
		if (t.StartsWith("::{", StringComparison.Ordinal))
		{
			t = "shell:" + t;
		}
		if (Scheme.IsMatch(t))
		{
			string scheme = t[..t.IndexOf(':')].ToLowerInvariant();
			if (scheme == "file" && Uri.TryCreate(t, UriKind.Absolute, out Uri? local) && local.IsFile)
			{
				return Thing(local.LocalPath, "") ?? new RunTarget(RunKind.Unknown, local.LocalPath, "", "", "");
			}
			return scheme switch
			{
				"http" or "https" => new RunTarget(RunKind.Web, t, "", "", "Opens in the browser"),
				"shell" => new RunTarget(RunKind.Folder, t, "", t, "A folder of Windows"),
				"ms-settings" => new RunTarget(RunKind.Page, t, "", Win7StartMenu.SettingsAppPath, "A page of Settings"),
				_ when Protocol(scheme) => new RunTarget(RunKind.Page, t, "", "", "Opens with its program"),
				_ => new RunTarget(RunKind.Unknown, t, "", "", "")
			};
		}
		if (t.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
		{
			return new RunTarget(RunKind.Web, "https://" + t, "", "", "Opens in the browser");
		}
		// (a place on the network is taken for a folder without looking, so a program there with words behind it is looked for first)
		for (int at = ask && t.StartsWith("\\\\", StringComparison.Ordinal) ? t.IndexOf(' ') : -1; at > 0; at = t.IndexOf(' ', at + 1))
		{
			if (t[(at + 1)..].Trim() is { Length: > 0 } words && Thing(t[..at], words) is RunTarget far)
			{
				return far;
			}
		}
		// The whole line first, then up to each space: a path may have spaces in it without having quotes around it.
		if (Thing(t, "") is RunTarget whole)
		{
			return whole;
		}
		for (int at = t.IndexOf(' '); at > 0; at = t.IndexOf(' ', at + 1))
		{
			if (Thing(t[..at], t[(at + 1)..].Trim()) is RunTarget part && part.Kind != RunKind.Folder)
			{
				return part;
			}
			if (!t.Contains('\\') && !t.Contains('/'))
			{
				break;   // (a program by its name alone ends at the first space)
			}
		}
		int cut = t.IndexOf(' ');
		return new RunTarget(RunKind.Unknown, cut < 0 || t.Contains('\\') ? t : t[..cut], cut < 0 || t.Contains('\\') ? "" : t[(cut + 1)..].Trim(), "", "");
	}

	// A command of Windows typed whole ("winver", "msinfo32", "services"), for the searches: what to run, its file and its name. Those
	// of the old Control Panel only with their ending, as "main" and "desk" are words too. Asked while somebody types, so it looks in
	// the few places where these are, and not through all of PATH.
	internal static (string Run, string File, string Name)? Command(string typed)
	{
		string t = typed.Trim();
		if (t.Length is < 2 or > 24 || t.Contains(' '))
		{
			return null;
		}
		string key = Named.ContainsKey(t) ? t : t.Length > 3 && Named.ContainsKey(t + ".msc") ? t + ".msc" : t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? t[..^4] : "";
		if (!Named.TryGetValue(key, out string? name))
		{
			return null;
		}
		string system = Environment.SystemDirectory;
		if (Also.Contains(Path.GetExtension(key), StringComparer.OrdinalIgnoreCase))
		{
			string tool = Path.Combine(system, key);
			return System.IO.File.Exists(tool) ? (key, tool, name) : null;
		}
		string exe = key + ".exe";
		string? file = new[] { Path.Combine(system, exe), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), exe) }.FirstOrDefault(System.IO.File.Exists) ?? Registered(exe)
			?? new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft\\WindowsApps", exe) }.FirstOrDefault(System.IO.File.Exists);
		return file == null ? null : (key, file, name);
	}

	private static bool Protocol(string scheme)
	{
		try
		{
			using RegistryKey? k = Registry.ClassesRoot.OpenSubKey(scheme);
			return k?.GetValue("URL Protocol") != null;
		}
		catch
		{
			return false;
		}
	}

	private static RunTarget? Thing(string name, string args)
	{
		if (name.Length == 0 || name.IndexOfAny(new[] { '<', '>', '|', '*', '?', '"' }) >= 0)
		{
			return null;
		}
		name = name.Replace('/', '\\');
		try
		{
			if (name.StartsWith("\\\\", StringComparison.Ordinal))
			{
				return args.Length == 0 ? new RunTarget(RunKind.Folder, name, "", name, "On the network") : System.IO.File.Exists(name) ? Of(name, args) : null;
			}
			if (Path.IsPathRooted(name) || name.Contains('\\') || name is "." or "..")
			{
				string full = Path.GetFullPath(name.Length == 2 && name[1] == ':' ? name + "\\" : name, Home);
				if (args.Length == 0 && Directory.Exists(full))
				{
					return new RunTarget(RunKind.Folder, full, "", full, "Folder");
				}
				string? file = System.IO.File.Exists(full) ? full : Runs.Select(e => full + e).FirstOrDefault(System.IO.File.Exists);
				return file == null ? null : Of(file, args);
			}
			if (ByName(name) is string found)
			{
				return Of(found, args, name);
			}
			string beside = Path.Combine(Home, name);   // (Run stands in the user's own folder)
			if (args.Length == 0 && Directory.Exists(beside))
			{
				return new RunTarget(RunKind.Folder, beside, "", beside, "Folder");
			}
			return System.IO.File.Exists(beside) ? Of(beside, args) : null;
		}
		catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	// named: as it was typed, when Windows finds it by that itself (it then also gets the folders its program has registered).
	private static RunTarget Of(string file, string args, string? named = null)
	{
		bool program = Runs.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase) || Path.GetExtension(file).Equals(".msc", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(file).Equals(".cpl", StringComparison.OrdinalIgnoreCase);
		bool itself = named != null && !Also.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);
		return new RunTarget(program ? RunKind.Program : RunKind.File, itself ? named! : file, args, file, Title(file));
	}

	internal static string Title(string file)
	{
		string name = Path.GetFileName(file), bare = Path.GetFileNameWithoutExtension(file);
		if (Named.TryGetValue(name, out string? known) || (Runs.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase) && file.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase) && Named.TryGetValue(bare, out known)))
		{
			return known;
		}
		try
		{
			string? said = Path.GetExtension(file).ToLowerInvariant() is ".exe" or ".cpl" ? FileVersionInfo.GetVersionInfo(file).FileDescription?.Trim() : null;
			return string.IsNullOrEmpty(said) ? name : said;
		}
		catch
		{
			return name;
		}
	}

	private static string? ByName(string name)
	{
		string ext = Path.GetExtension(name);
		bool has = Runs.Concat(Also).Contains(ext, StringComparer.OrdinalIgnoreCase);
		if (!has && name.Equals("services", StringComparison.OrdinalIgnoreCase))
		{
			name += ".msc";   // (services.exe is the part of Windows that runs them, and nothing one can open)
			has = true;
		}
		string[] tries = has ? new[] { name } : Runs.Concat(Also).Select(e => name + e).Prepend(ext.Length > 0 ? name : "").Where(x => x.Length > 0).ToArray();
		foreach (string x in tries)
		{
			if (Registered(x) is string app)
			{
				return app;
			}
			foreach (string folder in Folders())
			{
				string file = Path.Combine(folder, x);
				if (System.IO.File.Exists(file))
				{
					return file;
				}
			}
		}
		return null;
	}

	private const string AppPaths = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths";

	private static string? Registered(string exe)
	{
		foreach (RegistryKey root in new[] { Registry.CurrentUser, Registry.LocalMachine })
		{
			try
			{
				using RegistryKey? k = root.OpenSubKey(AppPaths + "\\" + exe);
				if (k?.GetValue(null) is string s && Environment.ExpandEnvironmentVariables(s).Trim().Trim('"') is { Length: > 0 } file && System.IO.File.Exists(file))
				{
					return file;
				}
			}
			catch
			{
			}
		}
		return null;
	}

	private static IEnumerable<string> Folders()
	{
		string system = Environment.SystemDirectory, windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
		return new[] { system, windows }.Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')).Select(x => x.Trim().Trim('"')).Where(x => x.Length > 2 && !x.StartsWith("\\\\", StringComparison.Ordinal) && Path.IsPathRooted(x))
			.Distinct(StringComparer.OrdinalIgnoreCase);
	}

	// ----- what one may mean

	// Every program that can be called by its name: from the registered ones and the folders of PATH. Made on first use and let go
	// with the window.
	private static List<(string Name, string File, bool App)>? _all;

	private static List<string>? _places;

	internal static void Forget() => (_all, _places) = (null, null);

	private static List<(string Name, string File, bool App)> Programs()
	{
		if (_all is { } had)
		{
			return had;
		}
		Dictionary<string, (string File, bool App)> all = new Dictionary<string, (string, bool)>(StringComparer.OrdinalIgnoreCase);
		foreach (RegistryKey root in new[] { Registry.CurrentUser, Registry.LocalMachine })
		{
			try
			{
				using RegistryKey? k = root.OpenSubKey(AppPaths);
				foreach (string name in k?.GetSubKeyNames() ?? Array.Empty<string>())
				{
					if (Registered(name) is string file)
					{
						all.TryAdd(Short(name), (file, true));
					}
				}
			}
			catch
			{
			}
		}
		foreach (string folder in Folders())
		{
			try
			{
				foreach (string file in Directory.EnumerateFiles(folder))
				{
					string ext = Path.GetExtension(file);
					if (Runs.Contains(ext, StringComparer.OrdinalIgnoreCase) || ext.Equals(".msc", StringComparison.OrdinalIgnoreCase) || ext.Equals(".cpl", StringComparison.OrdinalIgnoreCase))
					{
						all.TryAdd(Short(Path.GetFileName(file)), (file, false));
					}
				}
			}
			catch
			{
			}
		}
		all.Remove("services");
		return _all = all.Select(x => (x.Key, x.Value.File, x.Value.App)).ToList();
	}

	private static string Short(string name) => name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

	// The names of Windows' own folders ("shell:startup").
	private static List<string> Places()
	{
		if (_places is { } had)
		{
			return had;
		}
		List<string> all = new List<string>();
		try
		{
			using RegistryKey? k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\FolderDescriptions");
			foreach (string id in k?.GetSubKeyNames() ?? Array.Empty<string>())
			{
				using RegistryKey? f = k!.OpenSubKey(id);
				if (f?.GetValue("Name") is string name)
				{
					all.Add("shell:" + name);
				}
			}
		}
		catch
		{
		}
		all.Sort(StringComparer.OrdinalIgnoreCase);
		return _places = all;
	}

	private static string[] Words(string title) => title.Split(' ', '-');

	// Any thread. The best first, `most` of them at the most.
	internal static List<RunOffer> Offers(string typed, IReadOnlyList<string> past, int most, CancellationToken stop)
	{
		string t = typed.TrimStart();
		Dictionary<string, RunOffer> all = new Dictionary<string, RunOffer>(StringComparer.OrdinalIgnoreCase);
		void Put(string text, string title, string picture, bool was, int rank)
		{
			string key = Short(text.Trim());
			if (!all.TryGetValue(key, out RunOffer? have) || have.Rank < rank)
			{
				all[key] = new RunOffer(text, title, picture, was || (have?.Past ?? false), rank);
			}
		}
		for (int i = 0; i < past.Count; i++)
		{
			int rank = t.Length == 0 ? 2000 - i : past[i].StartsWith(t, StringComparison.OrdinalIgnoreCase) ? 1500 - i : t.Length > 1 && past[i].Contains(t, StringComparison.OrdinalIgnoreCase) ? 500 - i : 0;
			if (rank > 0)
			{
				Put(past[i], "", "", true, rank);
			}
		}
		if (t.Length == 0)
		{
			for (int i = 0; i < First.Length; i++)
			{
				Put(First[i], "", "", false, 100 - i);
			}
		}
		else if (t.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
		{
			foreach (string p in Places().Where(x => x.StartsWith(t, StringComparison.OrdinalIgnoreCase)))
			{
				Put(p, "A folder of Windows", p, false, 900 - p.Length);
			}
		}
		else if (t.StartsWith("ms-s", StringComparison.OrdinalIgnoreCase))
		{
			foreach (SystemHit h in SystemSearchIndex.LoadFrom(SystemSearchIndex.CachePath)?.Hits.Where(h => h.Kind == SystemHitKind.SettingsPage && h.Target.StartsWith(t, StringComparison.OrdinalIgnoreCase)) ?? Enumerable.Empty<SystemHit>())
			{
				Put(h.Target, h.Name, Win7StartMenu.SettingsAppPath, false, 900 - h.Target.Length);
			}
		}
		else if (t.Contains('\\') || t.Contains('/') || t[0] is '%' or '~' || (t.Length == 2 && t[1] == ':'))
		{
			Inside(t, Put, stop);
		}
		else if (!Scheme.IsMatch(t) && !t.Contains(' '))
		{
			foreach ((string name, string file, bool app) in Programs())
			{
				if (stop.IsCancellationRequested)
				{
					return new List<RunOffer>();
				}
				Named.TryGetValue(name, out string? title);
				// (what people know by a name comes before the small tools of Windows that only begin with the same letters)
				int rank = name.Equals(t, StringComparison.OrdinalIgnoreCase) ? 1400
					: name.StartsWith(t, StringComparison.OrdinalIgnoreCase) && (title != null || app) ? (title != null ? 1000 : 900) - name.Length
					: title != null && Words(title).Any(w => w.StartsWith(t, StringComparison.OrdinalIgnoreCase)) ? 860 - name.Length
					: name.StartsWith(t, StringComparison.OrdinalIgnoreCase) ? 700 - name.Length
					: t.Length > 2 && (app || title != null) && name.Contains(t, StringComparison.OrdinalIgnoreCase) ? 300 - name.Length : 0;
				if (rank > 0)
				{
					// (the picture of a console file is a blank sheet: that of the program that shows it says more)
					Put(name, title ?? "", file.EndsWith(".msc", StringComparison.OrdinalIgnoreCase) ? Path.Combine(Environment.SystemDirectory, "mmc.exe") : file, false, rank);
				}
			}
			foreach (string p in Places())
			{
				if (t.Length > 2 && p.AsSpan(6).StartsWith(t, StringComparison.OrdinalIgnoreCase))
				{
					Put(p, "A folder of Windows", p, false, 560 - p.Length);
				}
			}
		}
		List<RunOffer> best = all.Values.OrderByDescending(o => o.Rank).ThenBy(o => o.Text, StringComparer.OrdinalIgnoreCase).Take(most).ToList();
		for (int i = 0; i < best.Count && !stop.IsCancellationRequested; i++)
		{
			RunOffer o = best[i];
			if (o.Title.Length == 0 || o.Picture.Length == 0)
			{
				RunTarget to = Find(o.Text);
				best[i] = o with { Title = o.Title.Length > 0 ? o.Title : to.Title, Picture = o.Picture.Length > 0 ? o.Picture : to.Full };
			}
		}
		return best;
	}

	// What a folder holds that begins with what was typed.
	private static void Inside(string t, Action<string, string, string, bool, int> put, CancellationToken stop)
	{
		bool quoted = t[0] == '"';
		string line = (quoted ? t[1..] : t).Replace('/', '\\');
		int cut = line.LastIndexOf('\\');
		if (cut < 0)
		{
			if (line[0] == '%')
			{
				foreach (string name in Environment.GetEnvironmentVariables().Keys.Cast<string>())
				{
					string v = "%" + name + "%";
					if (v.StartsWith(line, StringComparison.OrdinalIgnoreCase) && Environment.GetEnvironmentVariable(name) is { } at && at.Length > 2 && at[1] == ':' && Directory.Exists(at))
					{
						put(v.ToLowerInvariant(), at, at, false, 900 - name.Length);
					}
				}
			}
			return;
		}
		string head = line[..(cut + 1)], tail = line[(cut + 1)..], folder = Environment.ExpandEnvironmentVariables(head);
		if (folder.StartsWith("~\\", StringComparison.Ordinal))
		{
			folder = Home + folder[1..];
		}
		if (folder == "\\" || !Path.IsPathRooted(folder) || folder.Count(c => c == '\\') < (folder.StartsWith("\\\\", StringComparison.Ordinal) ? 4 : 1))
		{
			return;
		}
		int seen = 0;
		try
		{
			foreach (FileSystemInfo i in new DirectoryInfo(folder).EnumerateFileSystemInfos(tail.Replace("*", "").Replace("?", "") + "*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System }))
			{
				if (stop.IsCancellationRequested || ++seen > 4000)
				{
					return;
				}
				bool dir = (i.Attributes & FileAttributes.Directory) != 0;
				if (i.Name.StartsWith(tail, StringComparison.OrdinalIgnoreCase))
				{
					put((quoted ? "\"" : "") + head + i.Name + (dir ? "\\" : quoted ? "\"" : ""), dir ? "Folder" : "", i.FullName, false, (dir ? 900 : Runs.Contains(i.Extension, StringComparer.OrdinalIgnoreCase) ? 800 : 700) - Math.Min(200, seen));
				}
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
		{
		}
	}

	// ----- starting it

	// Not on the UI thread. Null: it was started (or the user said no to Windows' own question); otherwise why not, in plain words.
	internal static string? Start(string typed, bool asAdmin)
	{
		AppLauncher.RefreshEnvironment();
		RunTarget t = Find(typed, ask: true);
		if (t.Kind == RunKind.Nothing)
		{
			return null;
		}
		try
		{
			if (t.Kind == RunKind.Web)
			{
				WebOpen.Url(t.File);
				return null;
			}
			if (!asAdmin && (FileBrowser.TryHandleExplorerLaunch(t.File, t.Args, false) || OwnWindows.TryOwn(t.File, t.Args, false)))
			{
				return null;
			}
			Process.Start(new ProcessStartInfo(t.File) { Arguments = t.Args, UseShellExecute = true, WorkingDirectory = Home, Verb = asAdmin && t.Kind is RunKind.Program or RunKind.Unknown && asAdmin ? "runas" : "" })?.Dispose();
			return null;
		}
		catch (Win32Exception ex)
		{
			return Why(ex.NativeErrorCode, t, ex.Message);
		}
		catch (Exception ex)
		{
			return ex.Message;
		}
	}

	internal static string? Why(int code, RunTarget t, string said) => code switch
	{
		1223 => null,
		2 or 3 or 1201 => "Windows cannot find \u201C" + t.File + "\u201D. Look at how it is written and try again.",
		5 => "Windows does not allow \u201C" + t.File + "\u201D to be opened.",
		53 or 67 or 1231 => "\u201C" + t.File + "\u201D cannot be reached on the network.",
		1155 or -2147221003 => "There is no program for files of this kind yet.",
		_ => said
	};
}
