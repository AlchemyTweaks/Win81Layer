#nullable enable

using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Xml;
using System.Xml.Linq;

namespace Win81Layer;

// What a file says of itself.
internal readonly record struct AutoSays(string About, string Company, string Version);

internal readonly record struct AutoFile(bool There, DateTime Written, long Length);

// What Windows measured of a program the last time somebody signed in.
internal readonly record struct AutoCost(double Seconds, double Read, DateTime When);

// Something that WMI starts when an event comes: the event, and what is done then.
internal sealed class AutoBinding
{
	internal string Space = "", Name = "", Kind = "", Query = "", Does = "", File = "";

	internal string Filter = "", Consumer = "";   // the two objects the binding ties together, as WMI names them

	internal readonly List<(string Name, int Type, string Value)> Values = new List<(string, int, string)>();   // what else the binding says
}

// Everything the places ask of this PC, and everything that is changed. The tests put a PC of their own here.
internal interface IAutoHost
{
	string User { get; }   // whose HKEY_CURRENT_USER is read

	string? Other => null;     // and their name, when that is not the account this window runs in

	string You => Other is string name ? "For " + name : "For you";

	bool Admin => true;        // whether it is read with an administrator's rights

	string Expand(string s) => Environment.ExpandEnvironmentVariables(s);

	List<string> Names(string key, out int error);

	List<RegVal> Values(string key, out int error);

	RegVal? Value(string key, string name, out int error);

	DateTime Written(string key);

	RegBranch? Branch(string key, out string? wrong);

	int Apply(RegStep step);

	// What was changed in the key is on the disk when this comes back with 0.
	int Flush(string key) => 0;

	// An entry that goes for good is taken out through the journal of the registry editor, which can still undo it.
	string? Erase(string what, List<RegStep> steps);

	AutoFile File(string path);

	AutoSays Says(string path);

	string Signer(string path);

	string Sum(string path);

	string Startup(bool everyone);

	List<string> Files(string folder, out string? wrong);

	(string File, string Arguments) Link(string shortcut);

	string? Recycle(string file);

	ITskHost Tasks { get; }

	Dictionary<string, bool> Switched();

	List<ServiceTable.Service> Services(bool drivers);

	Dictionary<string, ServiceTable.Starts> Started();

	string? Start(ServiceTable.Service s, ServiceTable.Starts to);

	List<AutoBinding> Bindings();

	string? Bind(AutoBinding b, bool on);

	Dictionary<string, AutoCost> Costs();
}

// This PC. Nothing here belongs on the window's thread.
internal sealed class AutoReal : IAutoHost
{
	private readonly string? _below;   // (the test that writes: every key lies below one of its own)

	private readonly AutoPerson? _who;   // whose "HKEY_CURRENT_USER" is meant, when it is not that of the account this runs in

	internal AutoReal(string? below = null, AutoPerson? who = null) => (_below, _who) = (below, who ?? AutoPerson.Now);

	private string At(string key) => _below == null ? _who?.Key(key) ?? key : _below + "\\" + key;

	private static string? _user;

	internal static string Me => _user ??= WindowsIdentity.GetCurrent().User?.Value ?? "";

	public string User => _who?.Sid ?? Me;

	public string? Other => _who?.Name;

	public bool Admin => InteractiveProcessLauncher.Elevated;

	public string Expand(string s) => _who?.Expand(s) ?? Environment.ExpandEnvironmentVariables(s);

	public List<string> Names(string key, out int error) => RegKeys.Names(At(key), out error, default, sorted: false);

	public List<RegVal> Values(string key, out int error) => RegKeys.Values(At(key), out error);

	public RegVal? Value(string key, string name, out int error) => RegKeys.Value(At(key), name, out error);

	public DateTime Written(string key) => RegKeys.Info(At(key)).Written;

	public RegBranch? Branch(string key, out string? wrong)
	{
		List<string> unread = new List<string>();
		RegBranch? b = RegKeys.Branch(At(key), unread, out int error);
		wrong = b == null ? RegKeys.Why(error == 0 ? RegKeys.Gone : error) : unread.Count > 0 ? "a part of it could not be read" : RegKeys.HoldsLink(b) ? "it holds a link to another key" : null;
		return wrong == null ? b : null;
	}

	public int Apply(RegStep s)
	{
		if (ToolRun.Testing && _below == null)
		{
			return RegKeys.Denied;   // tests change nothing
		}
		RegStep at = s.Act == RegAct.Value ? RegStep.Value(At(s.Path), s.Name, s.Is) : RegStep.Key(At(s.Path), s.IsBranch);
		// (a list of switches that Windows has not needed yet is not there)
		int e = at.Act == RegAct.Value && at.Is != null && !RegKeys.Exists(at.Path) ? RegKeys.Create(at.Path) : 0;
		return e != 0 ? e : at.Apply();
	}

	public int Flush(string key)
	{
		string at = At(key);
		int e = RegKeys.Open(at, 1, out nint k);   // (to ask for its values is enough)
		if (e is RegKeys.Gone or RegKeys.DeletedKey)
		{
			e = RegKeys.Open(RegKeys.ParentOf(at), 1, out k);   // (it was taken out: that is a change of the one above)
		}
		if (e != 0)
		{
			return e;
		}
		e = RegFlushKey(k);
		RegKeys.Close(k);
		return e;
	}

	[DllImport("advapi32.dll")] private static extern int RegFlushKey(nint key);

	public string? Erase(string what, List<RegStep> steps)
	{
		if (ToolRun.Testing)
		{
			return "tests change nothing";
		}
		steps.ForEach(s => s.Path = At(s.Path));
		return RegJournal.Now.Do(what, steps);
	}

	public AutoFile File(string path)
	{
		try
		{
			FileInfo f = new FileInfo(path);
			return f.Exists ? new AutoFile(true, f.LastWriteTime, f.Length) : default;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			return default;
		}
	}

	public AutoSays Says(string path)
	{
		// (not through the list of what is known of programs that run: a thousand files that nobody asks for again would stay in it)
		try
		{
			FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
			return new AutoSays((v.FileDescription ?? "").Trim(), (v.CompanyName ?? "").Trim(), (v.FileVersion ?? "").Trim());
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
		{
			return new AutoSays("", "", "");
		}
	}

	public string Signer(string path) => Win81Layer.Signer.Of(path);

	public string Sum(string path)
	{
		using FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 131072, FileOptions.SequentialScan);
		return Convert.ToHexStringLower(SHA256.HashData(f));
	}

	public string Startup(bool everyone) => !everyone && _who != null ? _who.Startup : Environment.GetFolderPath(everyone ? Environment.SpecialFolder.CommonStartup : Environment.SpecialFolder.Startup);

	public List<string> Files(string folder, out string? wrong)
	{
		wrong = null;
		try
		{
			return Directory.Exists(folder) ? Directory.GetFiles(folder).ToList() : new List<string>();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			wrong = ex.Message;
			return new List<string>();
		}
	}

	public (string File, string Arguments) Link(string shortcut) => ShellLinkFile.Command(shortcut);

	public string? Recycle(string file)
	{
		if (ToolRun.Testing)
		{
			return "tests change nothing";
		}
		FileShell.Recycle(file);
		return null;
	}

	private ITskHost? _tasks;

	public ITskHost Tasks => _tasks ??= new TskReal();

	public Dictionary<string, bool> Switched() => TskBook.Before();

	public List<ServiceTable.Service> Services(bool drivers)
	{
		ServiceTable.Forget();   // (another program may have changed how one starts)
		List<ServiceTable.Service> all = ServiceTable.Read(drivers);
		ServiceTable.Forget();   // (and nothing of a thousand of them stays)
		return all;
	}

	public Dictionary<string, ServiceTable.Starts> Started() => ServiceTable.Before();

	public string? Start(ServiceTable.Service s, ServiceTable.Starts to) => ServiceTable.SetStart(s, to);

	public List<AutoBinding> Bindings() => AutoWmi.Read();

	public string? Bind(AutoBinding b, bool on) => ToolRun.Testing ? "tests change nothing" : AutoWmi.Set(b, on);

	// Windows measures the programs of a sign-in on some starts and keeps that in files only administrators read. Most PCs have none.
	public Dictionary<string, AutoCost> Costs()
	{
		Dictionary<string, AutoCost> all = new Dictionary<string, AutoCost>(StringComparer.OrdinalIgnoreCase);
		try
		{
			DirectoryInfo d = new DirectoryInfo(Path.Combine(Environment.SystemDirectory, @"WDI\LogFiles\StartupInfo"));
			if (d.Exists && d.GetFiles(User + "_StartupInfo*.xml").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault() is FileInfo last)
			{
				Costs(System.IO.File.ReadAllText(last.FullName), last.LastWriteTime, all);
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Logger.Log("What starts: the measured times: " + ex.Message);
		}
		return all;
	}

	internal static void Costs(string xml, DateTime when, Dictionary<string, AutoCost> into)
	{
		XElement top;
		try { top = XElement.Parse(xml); }
		catch (XmlException ex) { Logger.Log("What starts: the measured times: " + ex.Message); return; }
		static double Number(XElement? e) => double.TryParse(e?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n * (((string?)e!.Attribute("Units"))?.ToLowerInvariant() switch { "us" => 1e-6, "ms" => 1e-3, "kb" => 1024.0, "mb" => 1048576.0, _ => 1.0 }) : 0.0;
		foreach (XElement p in top.Descendants().Where(e => e.Name.LocalName == "Process"))
		{
			if ((string?)p.Attribute("Name") is string path && path.Contains('\\'))
			{
				// (one that started several times counts with all of them)
				AutoCost had = into.GetValueOrDefault(path);
				into[path] = new AutoCost(had.Seconds + Number(p.Elements().FirstOrDefault(e => e.Name.LocalName == "CpuUsage")), had.Read + Number(p.Elements().FirstOrDefault(e => e.Name.LocalName == "DiskUsage")), when);
			}
		}
	}
}

// What WMI does by itself when something happens, read and taken out through Windows' own scripting objects.
internal static class AutoWmi
{
	private static readonly string[] Spaces = { @"root\subscription", @"root\default" };

	private static object? Ask(object on, string what, BindingFlags how, params object?[] with)
	{
		try { return on.GetType().InvokeMember(what, how, null, on, with, CultureInfo.InvariantCulture); }
		catch (TargetInvocationException ex) when (ex.InnerException != null) { throw ex.InnerException; }
	}

	private static object Of(string space)
	{
		Type kind = Type.GetTypeFromProgID("WbemScripting.SWbemLocator") ?? throw new InvalidOperationException("there is no WMI on this PC");
		object locator = Activator.CreateInstance(kind)!;
		try { return Ask(locator, "ConnectServer", BindingFlags.InvokeMethod, ".", space)!; }
		finally { Marshal.FinalReleaseComObject(locator); }
	}

	private static string Text(object of, string name)
	{
		try { return Ask(of, name, BindingFlags.GetProperty)?.ToString() ?? ""; }
		catch (Exception ex) when (ex is COMException or MissingMethodException) { return ""; }
	}

	internal static List<AutoBinding> Read()
	{
		List<AutoBinding> all = new List<AutoBinding>();
		foreach (string space in Spaces)
		{
			object service = Of(space);
			try
			{
				object? found;
				try { found = Ask(service, "ExecQuery", BindingFlags.InvokeMethod, "SELECT * FROM __FilterToConsumerBinding"); }
				catch (COMException ex) when (space != Spaces[0] && ex.HResult != unchecked((int)0x80041003)) { continue; }   // (the older place has no such class on most PCs)
				foreach (object b in (IEnumerable)found!)
				{
					AutoBinding one = new AutoBinding { Space = space, Filter = Text(b, "Filter"), Consumer = Text(b, "Consumer") };
					foreach (object p in (IEnumerable)Ask(b, "Properties_", BindingFlags.GetProperty)!)
					{
						string name = Text(p, "Name");
						if (name is not ("Filter" or "Consumer" or "CreatorSID") && Ask(p, "Value", BindingFlags.GetProperty) is object v and not Array)
						{
							one.Values.Add((name, Convert.ToInt32(Ask(p, "CIMType", BindingFlags.GetProperty), CultureInfo.InvariantCulture), Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""));
						}
						Marshal.FinalReleaseComObject(p);
					}
					Fill(service, one);
					all.Add(one);
					Marshal.FinalReleaseComObject(b);
				}
				Marshal.FinalReleaseComObject(found!);
			}
			finally
			{
				Marshal.FinalReleaseComObject(service);
			}
		}
		return all;
	}

	private static void Fill(object service, AutoBinding b)
	{
		int dot = b.Consumer.IndexOf(".Name=", StringComparison.OrdinalIgnoreCase), from = b.Consumer.LastIndexOf(':', Math.Max(0, dot));
		b.Kind = dot > 0 ? b.Consumer.Substring(from + 1, dot - from - 1) : "";
		b.Name = b.Consumer.Split('"') is { Length: > 1 } parts ? parts[1] : b.Consumer;
		try
		{
			object filter = Ask(service, "Get", BindingFlags.InvokeMethod, b.Filter)!;
			b.Query = Text(filter, "Query");
			Marshal.FinalReleaseComObject(filter);
			object consumer = Ask(service, "Get", BindingFlags.InvokeMethod, b.Consumer)!;
			b.Does = b.Kind switch
			{
				"CommandLineEventConsumer" => Text(consumer, "CommandLineTemplate") is { Length: > 0 } line ? line : Text(consumer, "ExecutablePath"),
				"ActiveScriptEventConsumer" => Text(consumer, "ScriptFileName") is { Length: > 0 } file ? file : Text(consumer, "ScriptText"),
				"LogFileEventConsumer" => Text(consumer, "Filename"),
				"NTEventLogEventConsumer" => "Writes to the event log: " + Text(consumer, "SourceName"),
				"SMTPEventConsumer" => "Sends a mail to " + Text(consumer, "ToLine"),
				_ => ""
			};
			b.File = b.Kind == "CommandLineEventConsumer" ? Text(consumer, "ExecutablePath") is { Length: > 0 } exe ? exe : b.Does : b.Kind == "ActiveScriptEventConsumer" ? Text(consumer, "ScriptFileName") : "";
			Marshal.FinalReleaseComObject(consumer);
		}
		catch (COMException ex)
		{
			Logger.Log("What starts: WMI: " + b.Name + ": " + ex.Message);   // (the event or what it does is gone: the binding is shown all the same)
		}
	}

	// Only the tie between the event and what it does is taken away or made again: the two themselves stay as they are.
	internal static string? Set(AutoBinding b, bool on)
	{
		object? service = null;
		try
		{
			service = Of(b.Space);
			if (!on)
			{
				foreach (object one in (IEnumerable)Ask(service, "ExecQuery", BindingFlags.InvokeMethod, "SELECT * FROM __FilterToConsumerBinding")!)
				{
					if (Text(one, "Filter") == b.Filter && Text(one, "Consumer") == b.Consumer)
					{
						Ask(one, "Delete_", BindingFlags.InvokeMethod);
					}
					Marshal.FinalReleaseComObject(one);
				}
				return null;
			}
			object kind = Ask(service, "Get", BindingFlags.InvokeMethod, "__FilterToConsumerBinding")!, made = Ask(kind, "SpawnInstance_", BindingFlags.InvokeMethod)!;
			Ask(made, "Filter", BindingFlags.SetProperty, b.Filter);
			Ask(made, "Consumer", BindingFlags.SetProperty, b.Consumer);
			foreach ((string name, int type, string value) in b.Values)
			{
				Ask(made, name, BindingFlags.SetProperty, type switch { 11 => bool.Parse(value), 8 or 101 => value, _ => (object)int.Parse(value, CultureInfo.InvariantCulture) });
			}
			Ask(made, "Put_", BindingFlags.InvokeMethod);
			Marshal.FinalReleaseComObject(made);
			Marshal.FinalReleaseComObject(kind);
			return null;
		}
		catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException or FormatException)
		{
			Logger.Log("What starts: WMI: " + b.Name + ": " + ex.Message);
			return unchecked((uint)ex.HResult) is 0x80041003u or 0x80070005u ? RegKeys.Why(RegKeys.Denied) : ex.Message.TrimEnd('.', ' ', '\r', '\n');
		}
		finally
		{
			if (service != null)
			{
				Marshal.FinalReleaseComObject(service);
			}
		}
	}
}
