#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;

namespace Win81Layer;

// Never writes a policy: everything that is written goes into tables in memory.
internal static class PolDiagnostics
{
	internal static void Run(AppsDiagnostics.Test t)
	{
		string folder = Path.Combine(t.Out, "policies");
		if (Directory.Exists(folder))
		{
			Directory.Delete(folder, true);
		}
		PolBook.QaFolder = PolWindow.QaFolder = folder;
		Dictionary<string, byte[]> real = Real();
		try
		{
			PolBook book = Files(t);
			Versions(t, book);
			Find(t, book);
			Expected(t, book);
			Kinds(t);
			Every(t, book);
			Local(t, real);
			Undo(t, book);
			Order(t);
			Direct(t, book);
			Windows(t, book);
			if (!t.More.Contains("quick"))
			{
				Pictures(t, book);
			}
		}
		finally
		{
			Dictionary<string, byte[]> after = Real();
			t.Check("the local policy of this PC is untouched", real.Count == after.Count && real.All(f => after.TryGetValue(f.Key, out byte[]? b) && b.AsSpan().SequenceEqual(f.Value)), string.Join(", ", real.Select(f => Path.GetFileName(Path.GetDirectoryName(f.Key)) + "\\" + Path.GetFileName(f.Key) + " " + f.Value.Length)));
		}
	}

	private static Dictionary<string, byte[]> Real()
	{
		string at = Path.Combine(Environment.SystemDirectory, "GroupPolicy");
		return new[] { PolLocal.FileOf(true), PolLocal.FileOf(false), Path.Combine(at, "gpt.ini") }.Where(File.Exists).ToDictionary(f => f, File.ReadAllBytes);
	}

	// ----- the files of Windows

	private static PolBook Files(AppsDiagnostics.Test t)
	{
		PolBook first = PolBook.Load();
		PolBook kept = PolBook.Load();
		PolBook third = PolBook.Load();
		PolBook plain = PolBook.Load(cache: false);
		t.Check("all policy files of this PC are read", first.Policies.Count > 1000 && first.Skipped.Count == 0, first.Files + " files, " + first.Policies.Count.ToString("N0") + " policies, " + first.Categories.Count + " categories, " + first.Skipped.Count + " skipped " + string.Join("; ", first.Skipped.Take(4)));
		t.Check("well under two seconds", first.Took < 1500.0 && !first.FromCache && kept.FromCache && kept.Took < 400.0, first.Took.ToString("0") + " ms the first time with writing the kept file, " + plain.Took.ToString("0") + " ms again without it, " + kept.Took.ToString("0") + " and " + third.Took.ToString("0") + " ms with it (" + new FileInfo(Path.Combine(PolBook.Folder, "definitions.bin")).Length / 1024 + " KB)");
		string One(PolBook b) => string.Join("|", b.Policies.Select(p => p.Id + p.Title + p.Explain.Length + p.Supported + p.Fit + p.Shown.Length + p.In?.Path + string.Join(",", p.Elements.Select(e => e.Id + e.Kind + e.Min + e.Max + e.Prefix + e.Label + e.Default + e.Items.Length + e.Additive + e.Explicit)) + p.OnList.Length + p.OffList.Length + p.On?.Number + p.Off?.Number));
		t.Check("the kept file says the same", One(first) == One(kept) && One(first) == One(plain));
		t.Check("every policy has a title, a category and an explanation", first.Policies.All(p => p.Title.Length > 0 && p.In != null) && first.Policies.Count(p => p.In!.Title.StartsWith("Without", StringComparison.Ordinal)) < 4, first.Policies.Count(p => p.Explain.Length == 0) + " without an explanation, " + first.Policies.Count(p => p.Supported.Length == 0) + " that name a version no file describes; without a category: " + string.Join(", ", first.Policies.Where(p => p.In!.Title.StartsWith("Without", StringComparison.Ordinal)).Select(p => p.File + "/" + p.Name + " in " + p.Category).Take(6)));
		t.Check("the categories are those of the policy editor", first.Tops.Select(c => c.Title).Intersect(new[] { "Control Panel", "Network", "Printers", "System", "Windows Components", "Start Menu and Taskbar" }).Count() == 6, string.Join(", ", first.Tops.Select(c => c.Title)));
		// broken files and another language, in a folder of our own
		string own = Path.Combine(t.Out, "definitions");
		Directory.CreateDirectory(Path.Combine(own, "en-US"));
		Directory.CreateDirectory(Path.Combine(own, "el-GR"));
		foreach (string f in new[] { "Power", "ControlPanel" })
		{
			File.Copy(Path.Combine(PolBook.Definitions, f + ".admx"), Path.Combine(own, f + ".admx"), true);
			File.Copy(Path.Combine(PolBook.Definitions, "en-US", f + ".adml"), Path.Combine(own, "en-US", f + ".adml"), true);
		}
		File.WriteAllText(Path.Combine(own, "el-GR", "Power.adml"), File.ReadAllText(Path.Combine(own, "en-US", "Power.adml")).Replace("Turn off Power Throttling", "Απενεργοποίηση περιορισμού"));
		File.WriteAllText(Path.Combine(own, "Broken.admx"), "<policyDefinitions><policies><policy name=");
		File.WriteAllText(Path.Combine(own, "en-US", "Broken.adml"), "<policyDefinitionResources/>");
		File.WriteAllText(Path.Combine(own, "NoTexts.admx"), "<policyDefinitions/>");
		PolBook b = PolBook.Load(own, "el-GR", cache: false);
		t.Check("broken files are left out and counted", b.Skipped.Count == 2 && b.Policies.Count > 20, string.Join("; ", b.Skipped));
		t.Check("the language of the user first, English where it is missing", b.Policies.Exists(p => p.Title == "Απενεργοποίηση περιορισμού") && b.Policies.Exists(p => p.Name == "NoControlPanel" && p.Title.StartsWith("Prohibit access", StringComparison.Ordinal)));
		return first;
	}

	private static void Versions(AppsDiagnostics.Test t, PolBook book)
	{
		(string, PolFit)[] all =
		{
			("At least Windows Vista", PolFit.Yes), ("Windows XP Professional only", PolFit.No), ("At least Windows Server 2016, Windows 10 Version 1709", PolFit.Yes), ("At least Windows 11 Version 25H2", PolFit.No), ("At least Windows 11 Version 24H2", PolFit.Yes), ("Windows Server 2008, Windows 7, and Windows Vista", PolFit.No),
			("Windows 7 or computers with BITS 3.5 installed.", PolFit.Unknown), ("Only Internet Explorer 6.0", PolFit.No), ("At least Internet Explorer 7.0", PolFit.Unknown), ("Supported Windows Vista through Windows 7", PolFit.No), ("At least Windows Server 2008 R2 or Windows 7. Not supported on Windows 10 or later", PolFit.No),
			("At least Windows 11 Version 24H2 Enterprise or Windows 11 Version 24H2 Education", PolFit.No), ("At least Windows 11 Pro, Enterprise, or Education with Windows Sandbox", PolFit.Yes), ("", PolFit.Unknown), ("Windows Server 2003 only", PolFit.No), ("At least Windows Server 2016, Windows 10", PolFit.Yes), ("Windows Installer v3.0", PolFit.Unknown),
			("At least Windows Server 2008 R2 or Windows 7 through Windows Server 2022 or Windows 11 Version 22H2", PolFit.No), ("Windows Server 2012 R2, Windows 8.1 or Windows RT 8.1 only", PolFit.No), ("Microsoft Edge on Windows 10, Version 1809 or later", PolFit.Yes)
		};
		List<string> bad = all.Where(a => PolBook.Fits(a.Item1, 26100, "Professional") != a.Item2).Select(a => a.Item1 + " -> " + PolBook.Fits(a.Item1, 26100, "Professional")).ToList();
		t.Check("which Windows a policy is for", bad.Count == 0, all.Length + " sentences " + string.Join("; ", bad));
		t.Note("     on this PC: " + string.Join(", ", book.Policies.GroupBy(p => p.Fit).OrderBy(g => g.Key).Select(g => g.Count() + " " + g.Key)));
	}

	// ----- search

	private static void Find(AppsDiagnostics.Test t, PolBook book)
	{
		Stopwatch sw = Stopwatch.StartNew();
		PolIndex index = new PolIndex(book);
		long made = sw.ElapsedMilliseconds;
		(string Words, string Name, int Within)[] all =
		{
			("telemetry", "AllowTelemetry", 5), ("consumer experiences", "DisableWindowsConsumerFeatures", 1), ("updates automatic configure", "AutoUpdateCfg", 1), ("lock screen not display", "CPL_Personalization_NoLockScreen", 1), ("NoControlPanel", "NoControlPanel", 1), ("power throttling", "PowerThrottlingTurnOff", 1),
			("command prompt prevent", "DisableCMD", 1), ("registry editing", "DisableRegedit", 1), ("script execution turn on", "EnableScripts", 1), ("DenyDeviceIDs", "DeviceInstall_IDs_Deny", 3), ("quality updates receive", "DeferQualityUpdates", 2), ("cortana", "AllowCortana", 2)
		};
		List<string> bad = new List<string>();
		double most = 0.0;
		foreach ((string words, string name, int within) in all)
		{
			sw.Restart();
			List<Policy> found = index.Find(words);
			most = Math.Max(most, sw.Elapsed.TotalMilliseconds);
			int at = found.FindIndex(p => p.Name == name);
			if (at < 0 || at >= within)
			{
				bad.Add(words + ": " + name + " at " + (at + 1) + " of " + found.Count + ", first " + string.Join(" / ", found.Take(3).Select(p => p.Name)));
			}
		}
		t.Check("known policies are found at the top", bad.Count == 0, all.Length + " searches, the slowest " + most.ToString("0.0") + " ms, prepared in " + made + " ms " + string.Join("; ", bad));
		t.Check("words in any order, all of them", index.Find("prompt command prevent")[0].Name == "DisableCMD" && index.Find("command qqqzzz").Count == 0 && index.Find("").Count == book.Policies.Count);
	}

	// ----- what real policies write, looked up by hand in their files

	private static Policy P(PolBook b, string name, bool? user = null) => b.Policies.First(p => p.Name == name && (user != true || p.User) && (user != false || p.Machine));

	private static string Said(List<PolEntry> all) => string.Join("\n", all.Select(e => e.Key + " : " + e.Value.Name + " = " + e.Value.Type switch { RegVal.Dword => "dword " + RegText.Number(e.Value), RegVal.Sz => "sz '" + RegText.Str(e.Value.Data) + "'", RegVal.Expand => "expand '" + RegText.Str(e.Value.Data) + "'", RegVal.Multi => "multi " + string.Join("|", RegText.Lines(e.Value.Data)), _ => "type " + e.Value.Type }));

	private static PolChoice On(params (string Id, object Value)[] options)
	{
		PolChoice c = new PolChoice { State = PolState.Enabled };
		foreach ((string id, object v) in options)
		{
			c.Options[id] = v;
		}
		return c;
	}

	private static void Expected(AppsDiagnostics.Test t, PolBook b)
	{
		PolChoice off = new PolChoice { State = PolState.Disabled };
		const string explorer = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", update = @"Software\Policies\Microsoft\Windows\WindowsUpdate", axi = @"SOFTWARE\Policies\Microsoft\Windows\AxInstaller", shell = @"Software\Policies\Microsoft\Windows\PowerShell", privacy = @"Software\Policies\Microsoft\Windows\AppPrivacy", quota = @"Software\Policies\Microsoft\Windows NT\DiskQuota", time = @"Software\Policies\Microsoft\W32time", deny = @"Software\Policies\Microsoft\Windows\DeviceInstall\Restrictions", zones = @"Software\Policies\Microsoft\Windows\CurrentVersion\Internet Settings";
		(string Name, bool? User, PolChoice Choice, string[] Writes)[] all =
		{
			// without any value in its file: 1, and taken away
			("NoControlPanel", true, On(), new[] { explorer + " : NoControlPanel = dword 1" }),
			("NoControlPanel", true, off, new[] { explorer + " : **del.NoControlPanel = sz ' '" }),
			// values for both states
			("DisableWindowsConsumerFeatures", null, On(), new[] { @"Software\Policies\Microsoft\Windows\CloudContent : DisableWindowsConsumerFeatures = dword 1" }),
			("DisableWindowsConsumerFeatures", null, off, new[] { @"Software\Policies\Microsoft\Windows\CloudContent : DisableWindowsConsumerFeatures = dword 0" }),
			("PowerThrottlingTurnOff", null, On(), new[] { @"System\CurrentControlSet\Control\Power\PowerThrottling : PowerThrottlingOff = dword 1" }),
			// a choice of numbers
			("AllowTelemetry", false, On(("AllowTelemetry", 2)), new[] { @"Software\Policies\Microsoft\Windows\DataCollection : AllowTelemetry = dword 3" }),
			("AllowTelemetry", false, off, new[] { @"Software\Policies\Microsoft\Windows\DataCollection : **del.AllowTelemetry = sz ' '" }),
			("NoDrives", true, On(("NoDrivesDropdown", 5)), new[] { explorer + " : NoDrives = dword 67108863" }),
			("DisableCMD", true, On(("DisableCMDScripts", 1)), new[] { @"Software\Policies\Microsoft\Windows\System : DisableCMD = dword 2" }),
			("DisableCMD", true, off, new[] { @"Software\Policies\Microsoft\Windows\System : **del.DisableCMD = sz ' '" }),
			// a text and a choice of texts
			("Wallpaper", true, On(("WallpaperName", @"C:\Pictures\one.jpg"), ("WallpaperStyle", 4)), new[] { @"Software\Microsoft\Windows\CurrentVersion\Policies\System : Wallpaper = sz 'C:\Pictures\one.jpg'", @"Software\Microsoft\Windows\CurrentVersion\Policies\System : WallpaperStyle = sz '4'" }),
			("Wallpaper", true, off, new[] { @"Software\Microsoft\Windows\CurrentVersion\Policies\System : **del.Wallpaper = sz ' '", @"Software\Microsoft\Windows\CurrentVersion\Policies\System : **del.WallpaperStyle = sz ' '" }),
			("EnableScripts", false, On(("ExecutionPolicy", 1)), new[] { shell + " : EnableScripts = dword 1", shell + " : ExecutionPolicy = sz 'RemoteSigned'" }),
			("EnableScripts", false, off, new[] { shell + " : EnableScripts = dword 0", shell + " : **del.ExecutionPolicy = sz ' '" }),
			// numbers and texts beside the value of the policy
			("DeferQualityUpdates", null, On(("DeferQualityUpdatesPeriodId", 14UL), ("PauseQualityUpdatesStartId", "2027-01-01")), new[] { update + " : DeferQualityUpdates = dword 1", update + " : DeferQualityUpdatesPeriodInDays = dword 14", update + " : PauseQualityUpdatesStartTime = sz '2027-01-01'" }),
			("DeferQualityUpdates", null, off, new[] { update + " : DeferQualityUpdates = dword 0", update + " : **del.DeferQualityUpdatesPeriodInDays = sz ' '", update + " : **del.PauseQualityUpdatesStartTime = sz ' '" }),
			("TargetReleaseVersion", null, On(("ProductVersionId", "Windows 11"), ("TargetReleaseVersionId", "24H2")), new[] { update + " : TargetReleaseVersion = dword 1", update + " : ProductVersion = sz 'Windows 11'", update + " : TargetReleaseVersionInfo = sz '24H2'" }),
			("DNS_PrimaryDnsSuffix", null, On(("DNS_PrimaryDnsSuffixBox", "example.test")), new[] { @"Software\Policies\Microsoft\System\DNSClient : NV PrimaryDnsSuffix = sz 'example.test'" }),
			("DQ_Limit", null, On(("DQ_LimitValue", 500UL), ("DQ_LimitUnits", 2), ("DQ_ThresholdValue", 400UL), ("DQ_ThresholdUnits", 2)), new[] { quota + " : Limit = dword 500", quota + " : LimitUnits = dword 3", quota + " : Threshold = dword 400", quota + " : ThresholdUnits = dword 3" }),
			// options in other keys than the policy
			("W32TIME_POLICY_CONFIGURE_NTPCLIENT", null, On(("W32TIME_NtpServer", "time.example.test,0x9"), ("W32TIME_Type", 1), ("W32TIME_CrossSiteSyncFlags", 2UL), ("W32TIME_ResolvePeerBackoffMinutes", 15UL), ("W32TIME_ResolvePeerBackoffMaxTimes", 7UL), ("W32TIME_SpecialPollInterval", 1024UL), ("W32TIME_NtpClientEventLogFlags", 0UL)),
				new[] { time + @"\Parameters : NtpServer = sz 'time.example.test,0x9'", time + @"\Parameters : Type = sz 'NTP'", time + @"\TimeProviders\NtpClient : CrossSiteSyncFlags = dword 2", time + @"\TimeProviders\NtpClient : ResolvePeerBackoffMinutes = dword 15", time + @"\TimeProviders\NtpClient : ResolvePeerBackoffMaxTimes = dword 7", time + @"\TimeProviders\NtpClient : SpecialPollInterval = dword 1024", time + @"\TimeProviders\NtpClient : EventLogFlags = dword 0" }),
			// ticks with values and without
			("AxISURLZonePolicies", null, off, null!),
			// several lines
			("LetAppsAccessAccountInfo", null, On(("LetAppsAccessAccountInfo_Enum", 2), ("LetAppsAccessAccountInfo_UserInControlOfTheseApps_List", new[] { "one_8wekyb3d8bbwe", "two" }), ("LetAppsAccessAccountInfo_ForceAllowTheseApps_List", Array.Empty<string>()), ("LetAppsAccessAccountInfo_ForceDenyTheseApps_List", Array.Empty<string>())),
				new[] { privacy + " : LetAppsAccessAccountInfo = dword 2", privacy + " : LetAppsAccessAccountInfo_UserInControlOfTheseApps = multi one_8wekyb3d8bbwe|two", privacy + " : LetAppsAccessAccountInfo_ForceAllowTheseApps = multi ", privacy + " : LetAppsAccessAccountInfo_ForceDenyTheseApps = multi " }),
			// lists with numbers, with the text as the name, added to what is there, and with names of their own
			("DisallowApps", true, On(("DisallowAppsList", new[] { "a.exe", "b.exe" })), new[] { explorer + " : DisallowRun = dword 1", explorer + @"\DisallowRun : **delvals. = sz ' '", explorer + @"\DisallowRun : 1 = sz 'a.exe'", explorer + @"\DisallowRun : 2 = sz 'b.exe'" }),
			("DisallowApps", true, off, new[] { explorer + " : **del.DisallowRun = sz ' '", explorer + @"\DisallowRun : **delvals. = sz ' '" }),
			("RestrictApps", true, On(("RestrictApps_RestrictAppsList", new[] { "a.exe" })), new[] { explorer + " : RestrictRun = dword 1", explorer + @"\RestrictRun : a.exe = sz 'a.exe'" }),
			("RestrictApps", true, off, new[] { explorer + " : RestrictRun = dword 0", explorer + @"\RestrictRun : **delvals. = sz ' '" }),
			("EnableModuleLogging", false, On(("Listbox_ModuleNames", new[] { "*" })), new[] { shell + @"\ModuleLogging : EnableModuleLogging = dword 1", shell + @"\ModuleLogging\ModuleNames : **delvals. = sz ' '", shell + @"\ModuleLogging\ModuleNames : * = sz '*'" }),
			("DeviceInstall_IDs_Deny", null, On(("DeviceInstall_IDs_Deny_List", new[] { @"USB\COMPOSITE" }), ("DeviceInstall_IDs_Deny_Retroactive", false)), new[] { deny + " : DenyDeviceIDs = dword 1", deny + @"\DenyDeviceIDs : **delvals. = sz ' '", deny + @"\DenyDeviceIDs : 1 = sz 'USB\COMPOSITE'", deny + " : DenyDeviceIDsRetroactive = dword 0" }),
			("DeviceInstall_IDs_Deny", null, off, new[] { deny + " : DenyDeviceIDs = dword 0", deny + @"\DenyDeviceIDs : **delvals. = sz ' '", deny + " : DenyDeviceIDsRetroactive = dword 0" }),
			("ApprovedActiveXInstallSites", null, On(("ApprovedActiveXInstallSiteslist", new List<(string, string)> { ("https://one.example.test", "2,2,0,0"), ("https://two.example.test", "0") })), new[] { axi + " : ApprovedList = dword 1", axi + @"\ApprovedActiveXInstallSites : https://one.example.test = sz '2,2,0,0'", axi + @"\ApprovedActiveXInstallSites : https://two.example.test = sz '0'" }),
			("IZ_Zonemaps", true, On(("IZ_ZonemapPrompt", new List<(string, string)> { ("*.example.test", "1") })), new[] { zones + " : ListBox_Support_ZoneMapKey = dword 1", zones + @"\ZoneMapKey : *.example.test = sz '1'" }),
			("Run_1", true, On(("RunListBox1", new[] { "notepad.exe" })), new[] { explorer + @"\Run : **delvals. = sz ' '", explorer + @"\Run : 1 = sz 'notepad.exe'" })
		};
		List<string> bad = new List<string>();
		HashSet<string> names = new HashSet<string>();
		int looked = 0;
		foreach ((string name, bool? user, PolChoice choice, string[] writes) in all.Where(a => a.Writes != null))
		{
			looked++;
			names.Add(name);
			string got;
			try
			{
				got = Said(PolRules.Wanted(P(b, name, user), choice));
			}
			catch (InvalidOperationException)
			{
				got = "(there is no such policy here)";
			}
			if (got != string.Join("\n", writes))
			{
				bad.Add(name + " " + choice.State + ": " + got.Replace("\n", " + "));
			}
		}
		t.Check("what real policies write, against values looked up by hand", bad.Count == 0 && names.Count >= 15, looked + " cases of " + names.Count + " policies " + string.Join(" ;; ", bad));
		// (the quirk of this one: enabled writes 0, disabled writes 1; a tick without values is taken away when it is off)
		string au = update + @"\AU";
		PolChoice auto = PolRules.Usual(P(b, "AutoUpdateCfg"));
		auto.Options["AutoUpdateMode"] = 2;
		auto.Options["AutoUpdateAutomaticMaintenanceEnabled"] = false;
		string enabled = Said(PolRules.Wanted(P(b, "AutoUpdateCfg"), auto)), disabled = Said(PolRules.Wanted(P(b, "AutoUpdateCfg"), off));
		t.Check("automatic updates: 0 is on, 1 is off", enabled.StartsWith(au + " : NoAutoUpdate = dword 0\n" + au + " : AUOptions = dword 4\n" + au + " : **del.AutomaticMaintenanceEnabled = sz ' '", StringComparison.Ordinal) && disabled.StartsWith(au + " : NoAutoUpdate = dword 1\n" + au + " : **del.AUOptions = sz ' '", StringComparison.Ordinal), enabled.Replace("\n", " + "));
		t.Check("parts of Windows that have to hear of it", PolChanges.Extensions(P(b, "DQ_Limit")).SequenceEqual(new[] { new Guid("3610eda5-77ef-11d2-8dc5-00c04fa31a66") }) && PolChanges.Extensions(P(b, "NoControlPanel")).Count == 0);
		PolChoice w = PolRules.Usual(P(b, "DeferQualityUpdates"));
		w.Options["DeferQualityUpdatesPeriodId"] = 31UL;
		PolChoice missing = On(("WallpaperStyle", 1));
		t.Check("a choice that cannot be written is told", PolRules.Wrong(P(b, "DeferQualityUpdates"), w)?.Contains("between 0 and 30") == true && PolRules.Wrong(P(b, "Wallpaper"), missing)?.Contains("needs a text") == true && PolRules.Wrong(P(b, "NoControlPanel"), On()) == null, PolRules.Wrong(P(b, "DeferQualityUpdates"), w) ?? "");
	}

	// Kinds that no policy of this PC uses, or that are not seen above: a file made up for it.
	private static void Kinds(AppsDiagnostics.Test t)
	{
		string own = Path.Combine(t.Out, "kinds");
		Directory.CreateDirectory(Path.Combine(own, "en-US"));
		const string xmlns = "http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions";
		File.WriteAllText(Path.Combine(own, "Made.admx"), "<policyDefinitions xmlns=\"" + xmlns + "\" revision=\"1.0\" schemaVersion=\"1.0\"><policyNamespaces><target prefix=\"made\" namespace=\"Test.Made\"/></policyNamespaces><resources minRequiredRevision=\"1.0\"/><categories><category name=\"Cat\" displayName=\"$(string.Cat)\"/></categories><policies>"
			+ "<policy name=\"All\" class=\"Machine\" displayName=\"$(string.All)\" explainText=\"$(string.All)\" presentation=\"$(presentation.All)\" key=\"Software\\Policies\\Made\"><parentCategory ref=\"Cat\"/>"
			+ "<enabledList defaultKey=\"Software\\Policies\\Made\\Lists\"><item valueName=\"One\"><value><decimal value=\"1\"/></value></item><item key=\"Software\\Policies\\Made\\Else\" valueName=\"Two\"><value><string>two</string></value></item><item valueName=\"Three\"><value><delete/></value></item></enabledList>"
			+ "<disabledList defaultKey=\"Software\\Policies\\Made\\Lists\"><item valueName=\"One\"><value><decimal value=\"0\"/></value></item></disabledList>"
			+ "<elements><longDecimal id=\"Long\" valueName=\"Long\" maxValue=\"9999999999\"/><longDecimal id=\"LongText\" valueName=\"LongText\" maxValue=\"9999999999\" storeAsText=\"true\"/><decimal id=\"AsText\" valueName=\"AsText\" storeAsText=\"true\"/><decimal id=\"Soft\" valueName=\"Soft\" soft=\"true\"/><text id=\"Exp\" valueName=\"Exp\" expandable=\"true\"/>"
			+ "<boolean id=\"Tick\" valueName=\"Tick\"><trueValue><string>yes</string></trueValue><falseValue><string>no</string></falseValue><trueList><item key=\"Software\\Policies\\Made\\Tick\" valueName=\"With\"><value><decimal value=\"7\"/></value></item></trueList></boolean>"
			+ "<enum id=\"Pick\" valueName=\"Pick\"><item displayName=\"$(string.All)\"><value><decimal value=\"1\"/></value></item><item displayName=\"$(string.Cat)\"><value><delete/></value><valueList><item key=\"Software\\Policies\\Made\\Pick\" valueName=\"Also\"><value><decimal value=\"8\"/></value></item></valueList></item></enum></elements></policy></policies></policyDefinitions>");
		File.WriteAllText(Path.Combine(own, "en-US", "Made.adml"), "<policyDefinitionResources xmlns=\"" + xmlns + "\" revision=\"1.0\" schemaVersion=\"1.0\"><displayName/><description/><resources><stringTable><string id=\"Cat\">Made up</string><string id=\"All\">Every kind</string></stringTable><presentationTable><presentation id=\"All\"/></presentationTable></resources></policyDefinitionResources>");
		PolBook b = PolBook.Load(own, "en-US", cache: false);
		const string made = @"Software\Policies\Made";
		string got = b.Policies.Count != 1 ? "not read: " + string.Join("; ", b.Skipped) : Said64(PolRules.Wanted(b.Policies[0], On(("Long", 5000000000UL), ("LongText", 5000000001UL), ("AsText", 12UL), ("Soft", 5UL), ("Exp", @"%windir%\x"), ("Tick", true), ("Pick", 1))));
		string want = string.Join("\n", made + @"\Lists : One = dword 1", made + @"\Else : Two = sz 'two'", made + @"\Lists : **del.Three = sz ' '", made + " : Long = qword 5000000000", made + " : LongText = sz '5000000001'", made + " : AsText = sz '12'", made + " : **soft.Soft = dword 5", made + @" : Exp = expand '%windir%\x'", made + " : Tick = sz 'yes'", made + @"\Tick : With = dword 7", made + " : **del.Pick = sz ' '", made + @"\Pick : Also = dword 8");
		t.Check("64 bit numbers, numbers as text, soft values, %names%, lists of values", got == want, got == want ? "12 values" : got.Replace("\n", " + "));
		if (b.Policies.Count == 1)
		{
			PolChoice none = On(("Long", 1UL), ("LongText", 1UL), ("AsText", 1UL), ("Soft", 1UL), ("Exp", "x"), ("Tick", false), ("Pick", 0));
			t.Check("the same with the tick off", Said64(PolRules.Wanted(b.Policies[0], none)).Contains(made + " : Tick = sz 'no'", StringComparison.Ordinal));
			PolTable table = new PolTable();
			foreach (PolPatch x in PolRules.Patches(b.Policies[0], true, On(("Long", 5000000000UL), ("LongText", 5000000001UL), ("AsText", 12UL), ("Soft", 5UL), ("Exp", "x"), ("Tick", true), ("Pick", 1)), table))
			{
				table.Put(x.Key, x.Name, x.Is);
			}
			PolChoice back = PolRules.Read(b.Policies[0], table);
			t.Check("and read back", back.State == PolState.Enabled && back.Options["Long"] is 5000000000UL && back.Options["LongText"] is 5000000001UL && back.Options["AsText"] is 12UL && back.Options["Soft"] is 5UL && back.Options["Tick"] is true && back.Options["Pick"] is 1, string.Join(", ", back.Options.Select(o => o.Key + "=" + o.Value)));
		}
	}

	private static string Said64(List<PolEntry> all) => string.Join("\n", all.Select(e => e.Value.Type == RegVal.Qword ? e.Key + " : " + e.Value.Name + " = qword " + RegText.Number(e.Value) : Said(new List<PolEntry> { e })));

	// ----- every policy: written and read back

	private static object Filled(PolElement e, object? had) => e.Kind switch
	{
		PolPart.Text => had is string { Length: > 0 } s ? s : e.MaxLength is > 0 and < 4 ? "a" : "text",
		PolPart.MultiText => had is string[] { Length: > 0 } m ? m : new[] { "one", "two" },
		PolPart.List => e.Explicit ? new List<(string, string)> { ("name one", "1"), ("name two", "2") } : new[] { "first", "second", "third" },
		PolPart.Enum => had ?? 0,
		_ => had!
	};

	private static void Every(AppsDiagnostics.Test t, PolBook b)
	{
		(_, _, Dictionary<string, HashSet<string>> names) = PolWindow.Prepare(b);
		bool Others(string key, string name) => names.TryGetValue(key, out HashSet<string>? all) && all.Contains(name);
		List<string> states = new List<string>(), options = new List<string>(), rest = new List<string>();
		int empty = 0;
		Stopwatch sw = Stopwatch.StartNew();
		foreach (Policy p in b.Policies)
		{
			PolTable table = new PolTable();
			void Put(PolChoice c)
			{
				foreach (PolPatch x in PolRules.Patches(p, true, c, table, Others))
				{
					table.Put(x.Key, x.Name, x.Is);
				}
			}
			PolChoice on = PolRules.Usual(p);
			foreach (PolElement e in p.Elements)
			{
				on.Options[e.Id] = Filled(e, on.Options.GetValueOrDefault(e.Id));
			}
			// (a policy of ticks only, with none of them on, writes the same as when it is disabled: there is nothing to tell them apart)
			if (p.ValueName.Length == 0 && p.OnList.Length == 0 && p.Elements.All(e => e.Kind == PolPart.Boolean) && p.Elements.Length > 0)
			{
				on.Options[p.Elements[0].Id] = true;
			}
			if (PolRules.Wanted(p, on).Count == 0)
			{
				empty++;
				continue;
			}
			Put(on);
			PolChoice back = PolRules.Read(p, table, Others);
			if (back.State != PolState.Enabled)
			{
				states.Add(p.Name);
			}
			else if (!Said(PolRules.Wanted(p, back)).Equals(Said(PolRules.Wanted(p, on)), StringComparison.Ordinal))
			{
				options.Add(p.Name);
			}
			Put(new PolChoice { State = PolState.Disabled });
			if (PolRules.Read(p, table, Others).State != PolState.Disabled)
			{
				states.Add(p.Name + " (off)");
			}
			Put(new PolChoice());
			if (table.Count > 0)
			{
				rest.Add(p.Name);
			}
		}
		t.Check("every policy of this PC written, read back, taken away", states.Count <= 25 && options.Count <= 10 && rest.Count == 0, b.Policies.Count.ToString("N0") + " in " + sw.ElapsedMilliseconds + " ms; " + empty + " write nothing; state not clear from the values: " + states.Count + " (" + string.Join(", ", states.Take(30)) + "); options: " + options.Count + " (" + string.Join(", ", options.Take(12)) + "); left behind: " + rest.Count + " " + string.Join(", ", rest.Take(5)));
	}

	// ----- the local group policy, read only

	private static void Local(AppsDiagnostics.Test t, Dictionary<string, byte[]> real)
	{
		// the form of the file, made by hand from its description: [key;value;type;size;data]
		List<byte> f = new List<byte>(Encoding.ASCII.GetBytes("PReg")) { 1, 0, 0, 0 };
		void W(string s) => f.AddRange(Encoding.Unicode.GetBytes(s));
		void One(string key, string name, uint type, byte[] data)
		{
			W("[" + key + "\0;" + name + "\0;");
			f.AddRange(BitConverter.GetBytes(type));
			W(";");
			f.AddRange(BitConverter.GetBytes(data.Length));
			W(";");
			f.AddRange(data);
			W("]");
		}
		One(@"Software\Policies\A", "one", 4u, new byte[] { 1, 0, 0, 0 });
		One(@"Software\Policies\A", "**del.two", 1u, new byte[] { 32, 0, 0, 0 });
		One(@"Software\Policies\A", "]odd;[", 3u, Encoding.Unicode.GetBytes("];["));
		One(@"Software\Policies\B", "", 0u, Array.Empty<byte>());
		PolTable table = PolLocal.Parse(f.ToArray());
		bool cut = false;
		try
		{
			PolLocal.Parse(f.Take(f.Count - 9).ToArray());
		}
		catch (InvalidDataException)
		{
			cut = true;
		}
		t.Check("the form of the policy file", table.Count == 3 && RegText.Number(table.Get(@"software\policies\a", "ONE")!) == 1UL && table.Get(@"Software\Policies\A", "**del.two") != null && table.Get(@"Software\Policies\A", "]odd;[")!.Data.Length == 6 && cut);
		PolLocal local = new PolLocal();
		t.Check("the local policy of this PC can be read", local.View(true) is PolTable m && local.View(false) is PolTable u && (real.Count == 0 || m.Count + u.Count >= 0), ((PolTable)local.View(true)).Count + " values for the computer, " + ((PolTable)local.View(false)).Count + " for the user");
		(int error, string machine, string user, string name) = PolLocal.Look();
		t.Check("the object of Windows opens, read only, and lies where the files are", error == 0 && machine.Length > 0 && PolLocal.FileOf(true).StartsWith(machine, StringComparison.OrdinalIgnoreCase) && PolLocal.FileOf(false).StartsWith(user, StringComparison.OrdinalIgnoreCase), "0x" + error.ToString("x8") + " " + machine + " | " + user + " | " + name);
		bool refused = false;
		try
		{
			local.Write(new List<PolPatch>(), Array.Empty<Guid>());
		}
		catch (InvalidOperationException)
		{
			refused = true;
		}
		t.Check("a test cannot write into it", refused && PolStores.Make() is PolLocal);
	}

	// ----- undo

	private static string Whole(PolMemory m) => string.Join("\n", new[] { m.Machine, m.User }.SelectMany((x, i) => x.Keys.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).SelectMany(k => k.Value.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).Select(v => i + k.Key.ToUpperInvariant() + "|" + v.Name + "|" + v.Type + "|" + RegText.Hex(v.Data)))));

	private static void Undo(AppsDiagnostics.Test t, PolBook b)
	{
		string folder = Path.Combine(t.Out, "undo");
		if (Directory.Exists(folder))
		{
			Directory.Delete(folder, true);
		}
		(_, _, Dictionary<string, HashSet<string>> names) = PolWindow.Prepare(b);
		bool Others(string key, string name) => names.TryGetValue(key, out HashSet<string>? all) && all.Contains(name);
		PolMemory store = new PolMemory();
		// something is there before, also of others
		store.Machine.Put(@"Software\Policies\Other", "kept", RegVal.Of("kept", 7u));
		foreach (string n in new[] { "DisallowApps", "AllowTelemetry", "AutoUpdateCfg", "RestrictApps" })
		{
			foreach (PolEntry e in PolRules.Wanted(P(b, n), On(("DisallowAppsList", new[] { "x.exe" }), ("AllowTelemetry", 1), ("AutoUpdateMode", 1), ("RestrictApps_RestrictAppsList", new[] { "y.exe", "z.exe" }))))
			{
				(P(b, n).Machine ? store.Machine : store.User).Put(e.Key, e.Value.Name, e.Value);
			}
		}
		string first = Whole(store);
		PolChanges changes = new PolChanges(folder);
		Random dice = new Random(20270101);
		List<Policy> few = b.Policies.Where(p => p.Elements.Length > 0).OrderBy(_ => dice.Next()).Take(25).Concat(new[] { "DisallowApps", "AllowTelemetry", "AutoUpdateCfg", "RestrictApps", "NoControlPanel", "DeviceInstall_IDs_Deny" }.Select(n => P(b, n))).ToList();
		List<string> states = new List<string> { first }, errors = new List<string>();
		for (int i = 0; i < 300; i++)
		{
			Policy p = few[dice.Next(few.Count)];
			PolChoice c = PolRules.Usual(p);
			foreach (PolElement e in p.Elements)
			{
				c.Options[e.Id] = e.Kind == PolPart.Text ? "t" + dice.Next(9) : e.Kind == PolPart.List && !e.Explicit ? Enumerable.Range(0, dice.Next(4)).Select(n => "app" + n + ".exe").ToArray() : Filled(e, c.Options.GetValueOrDefault(e.Id));
			}
			c.State = (PolState)dice.Next(3);
			if (changes.Apply(p, p.Machine && (!p.User || dice.Next(2) == 0), c, store, Others) is string e2)
			{
				errors.Add(e2);
			}
			states.Add(Whole(store));
		}
		string last = states[^1];
		PolChanges again = new PolChanges(folder);
		List<PolChanges.Change> all = again.All;
		t.Check("300 random changes are written down", errors.Count == 0 && all.Count > 100 && all.Count == changes.All.Count, all.Count + " that changed something " + string.Join("; ", errors.Take(3)));
		int asked = 0;
		foreach (PolChanges.Change c in Enumerable.Reverse(all).ToList())
		{
			PolChanges.Answer a = again.Turn(c.Id, store, b.Find);
			asked += a.Error != null || a.Conflict != null ? 1 : 0;
		}
		t.Check("undone one by one from the last: the first state", Whole(store) == first && asked == 0 && new PolChanges(folder).All.TrueForAll(c => c.Undone), asked + " asked");
		foreach (PolChanges.Change c in again.All)
		{
			again.Turn(c.Id, store, b.Find);
		}
		t.Check("done again: the last state", Whole(store) == last);
		int writes = store.Writes;
		PolChanges.Answer back = new PolChanges(folder).AllBack(store, b.Find);
		t.Check("all put back at once, in one step", back is { Error: null, Conflict: null } && Whole(store) == first && store.Writes == writes + 1);
		// somebody else has been there
		Policy cp = P(b, "NoControlPanel");
		PolChanges third = new PolChanges(folder);
		third.Apply(cp, false, On(), store, Others);
		long id = third.All[^1].Id;
		store.User.Put(cp.Key, cp.ValueName, RegVal.Of(cp.ValueName, 5u));
		PolChanges.Answer asks = third.Turn(id, store, b.Find), does = third.Turn(id, store, b.Find, anyway: true);
		t.Check("what somebody else changed is asked about", asks.Conflict == cp.ValueName && does is { Error: null, Conflict: null } && Whole(store) == first);
		// two changes of one policy: the older one is not taken back from under the newer one
		Policy list = P(b, "DeviceInstall_IDs_Deny");
		string was = Whole(store);
		PolChoice L1 = PolRules.Usual(list), L2 = PolRules.Usual(list);
		PolElement names1 = list.Elements.First(e => e.Kind == PolPart.List);
		(L1.State, L2.State) = (PolState.Enabled, PolState.Enabled);
		(L1.Options[names1.Id], L2.Options[names1.Id]) = (new[] { "one" }, new[] { "one", "two" });
		third.Apply(list, true, L1, store, Others);
		long older = third.All[^1].Id;
		third.Apply(list, true, L2, store, Others);
		PolChanges.Answer later = third.Turn(older, store, b.Find);
		bool asksFirst = later is { Later: true, Conflict: not null, Error: null } && Whole(store) != was;
		PolChanges.Answer both = third.Turn(older, store, b.Find, anyway: true);
		t.Check("an older change of a policy takes the later ones back with it, after a question", asksFirst && both is { Error: null, Conflict: null } && Whole(store) == was && new PolChanges(folder).All.Where(c => c.Policy == list.Id && c.Id >= older).All(c => c.Undone), later.Conflict ?? "no question");
		store.Refuse = "no rights";
		string? told = third.Apply(cp, false, On(), store, Others);
		store.Refuse = null;
		t.Check("a change that fails is not in the list", told == "no rights" && third.All.Count(c => c.Policy == cp.Id && !c.Undone) == new PolChanges(folder).All.Count(c => c.Policy == cp.Id && !c.Undone) && !new PolChanges(folder).All.Exists(c => c.Policy == cp.Id && !c.Undone));
		string log = Path.Combine(folder, "changes.log");
		byte[] bytes = File.ReadAllBytes(log);
		File.WriteAllBytes(log, bytes.AsSpan(0, bytes.Length - 7).ToArray());
		t.Check("a list that was cut off can still be read", new PolChanges(folder).All.Count > 100);
	}

	// The mark "everything in this key goes" has to stand before what belongs to it, whatever is there already. In a key of the test's own.
	private static void Order(AppsDiagnostics.Test t)
	{
		string top = @"HKEY_CURRENT_USER\Software\Win81Layer-PolTest-" + Guid.NewGuid().ToString("N").Substring(0, 10);
		try
		{
			if (RegKeys.Create(top) != 0 || RegKeys.Open(top, 0x2001F, out nint root) != 0)
			{
				t.Check("a key for the order of the marks", false);
				return;
			}
			string Names() => string.Join(",", RegKeys.Values(top + "\\List", out _).Select(v => v.Name));
			PolPatch Of(string name, RegVal? v) => new PolPatch(true, "List", name, null, v);
			PolPatch mark = Of(PolRules.AllGone, RegVal.Of(PolRules.AllGone, " "));
			int e = 0;
			foreach (PolPatch p in new[] { Of("1", RegVal.Of("1", "a")), Of("2", RegVal.Of("2", "b")), mark }.OrderBy(PolLocal.Turn_))
			{
				e |= PolLocal.Put(root, p);
			}
			string fresh = Names();
			foreach (string n in new[] { PolRules.AllGone, "1", "2" })
			{
				e |= PolLocal.Put(root, Of(n, null));
			}
			bool empty = !RegKeys.Exists(top + "\\List");
			e |= PolLocal.Put(root, Of("theirs", RegVal.Of("theirs", "x")));
			e |= PolLocal.Put(root, mark);
			string after = Names();
			// (a registry that lies in layers, as programs in a container have it, gives a value its old place back)
			foreach (RegVal? v in new[] { RegVal.Of("a", 1u), RegVal.Of("b", 1u), null, RegVal.Of("a", 1u) })
			{
				e |= PolLocal.Put(root, new PolPatch(true, "Places", v?.Name ?? "a", null, v));
			}
			RegKeys.Close(root);
			bool layers = RegKeys.Values(top + "\\Places", out _)[0].Name == "a";
			t.Check("the mark that empties a list stands before its entries", e == 0 && empty && fresh == PolRules.AllGone + ",1,2" && (layers || after == PolRules.AllGone + ",theirs"), fresh + " | " + after + (layers ? " (the second cannot be seen here)" : ""));
		}
		finally
		{
			RegKeys.Delete(top);
		}
	}

	// ----- editions without a policy object: no marks, the values themselves. In memory too, nothing here writes into a registry.

	private static void Direct(AppsDiagnostics.Test t, PolBook b)
	{
		PolMemory store = new PolMemory(plain: true);
		string folder = Path.Combine(t.Out, "direct");
		if (Directory.Exists(folder))
		{
			Directory.Delete(folder, true);
		}
		PolChanges changes = new PolChanges(folder);
		Policy apps = P(b, "DisallowApps"), cp = P(b, "NoControlPanel"), au = P(b, "AutoUpdateCfg");
		string list = apps.Elements[0].Key;
		store.User.Put(list, "1", RegVal.Of("1", "old.exe"));
		store.User.Put(list, "7", RegVal.Of("7", "older.exe"));
		string first = Whole(store);
		string? e = changes.Apply(apps, false, On(("DisallowAppsList", new[] { "a.exe", "b.exe" })), store, null);
		IReadOnlyList<RegVal> now = store.User.All(list);
		bool on = e == null && now.Count == 2 && RegText.Str(store.User.Get(list, "1")!.Data) == "a.exe" && PolRules.Read(apps, store.View(false)) is { State: PolState.Enabled } c && ((string[])c.Options["DisallowAppsList"]).SequenceEqual(new[] { "a.exe", "b.exe" });
		changes.Apply(cp, false, On(), store, null);
		changes.Apply(cp, false, new PolChoice { State = PolState.Disabled }, store, null);
		bool off = store.User.Get(cp.Key, cp.ValueName) == null;
		changes.Apply(au, true, new PolChoice { State = PolState.Disabled }, store, null);
		bool machine = RegText.Number(store.Machine.Get(au.Key, "NoAutoUpdate")!) == 1UL;
		bool marks = new[] { store.Machine, store.User }.Any(x => x.Keys.Values.Any(k => k.Any(v => v.Name.StartsWith("**", StringComparison.Ordinal))));
		PolChanges.Answer back = changes.AllBack(store, b.Find);
		t.Check("without a policy object: the values themselves, no marks, and all of it back", on && off && machine && !marks && back is { Error: null, Conflict: null } && Whole(store) == first, on + " " + off + " " + machine + " " + !marks + " " + e);
		bool refused = false;
		try
		{
			new PolDirect().Write(new List<PolPatch>(), Array.Empty<Guid>());
		}
		catch (InvalidOperationException)
		{
			refused = true;
		}
		t.Check("a test cannot write into the registry either", refused);
	}

	// ----- the window

	private static PolMemory Seeded(PolBook b)
	{
		PolMemory m = new PolMemory();
		void Put(string name, bool machine, PolChoice c)
		{
			foreach (PolEntry e in PolRules.Wanted(P(b, name), c))
			{
				(machine ? m.Machine : m.User).Put(e.Key, e.Value.Name, e.Value);
			}
		}
		Put("DisableWindowsConsumerFeatures", true, On());
		Put("DisableSoftLanding", true, On());
		Put("NoControlPanel", false, new PolChoice { State = PolState.Disabled });
		Put("DeferQualityUpdates", true, On(("DeferQualityUpdatesPeriodId", 7UL), ("PauseQualityUpdatesStartId", "")));
		return m;
	}

	private static void Windows(AppsDiagnostics.Test t, PolBook b)
	{
		PolMemory store = Seeded(b);
		PolTable real = new PolTable();
		foreach (List<RegVal> _ in store.Machine.Keys.Values)
		{
		}
		foreach ((string key, List<RegVal> values) in store.Machine.Keys)
		{
			values.ForEach(v => real.Put(key, v.Name, v));
		}
		real.Put(@"Software\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", RegVal.Of("AllowTelemetry", 1u));
		PolWindow.QaReal = m => m ? real : store.User;
		PolWindow w = null!;
		double last = 0.0, best = double.MaxValue;   // (the quickest counts: others may be busy on this PC)
		for (int i = 0; i < 6; i++)
		{
			w?.Close();
			Stopwatch sw = Stopwatch.StartNew();
			w = new PolWindow(null, StyleKind.Windows11, false, store);
			(w.Width, w.Height) = (1180.0, 740.0);
			(w.WindowStartupLocation, w.Left, w.Top, w.ShowActivated, w.ShowInTaskbar) = (WindowStartupLocation.Manual, -6000.0, -6000.0, false, false);
			w.Show();
			w.UpdateLayout();
			last = sw.Elapsed.TotalMilliseconds;
			best = Math.Min(best, last);
			t.Until(() => w.QaReady, 8000);
			t.Note("     window " + (i + 1) + " made and laid out in " + last.ToString("0") + " ms, the policies there after " + sw.Elapsed.TotalMilliseconds.ToString("0") + " ms");
		}
		(double busy, string what) = QuietCount.During(1200, 600);
		t.Check("nothing goes on when nobody touches it", busy < 40.0, $"{busy:0} a second: {what}");
		t.Check("the window opens at once", best < 120.0, best.ToString("0") + " ms at best, " + last.ToString("0") + " ms the last time");
		t.Check("all of them, each for the computer and for the user", w!.QaRows.Count == b.Policies.Sum(p => (p.Machine ? 1 : 0) + (p.User ? 1 : 0)), w.QaCount);
		PolWindow.Row R(string n, bool m) => w.QaFind(n, m)!;
		t.Check("their states", R("DisableSoftLanding", true).State == PolState.Enabled && R("NoControlPanel", false).State == PolState.Disabled && R("NoAutoUpdate", false).State == PolState.NotConfigured && R("AllowTelemetry", true) is { State: PolState.NotConfigured, Real: PolState.Enabled, Outside: true });
		w.QaOnly(set: true, fit: false);
		t.Check("only what is set", w.QaRows.Count == 5, w.QaCount + ": " + string.Join(", ", w.QaRows.Rows.Select(r => r.P.Name)));
		w.QaOnly(set: false, fit: true);
		int fits = w.QaRows.Count;
		w.QaOnly(set: false, fit: false);
		t.Check("only what is for this Windows", fits < w.QaRows.Count && fits > 1500, fits + " of " + w.QaRows.Count);
		w.Search("consumer experiences");
		t.Check("searching", t.Until(() => w.QaRows.Count is > 0 and < 50) && w.QaRows.Rows[0].P.Name == "DisableWindowsConsumerFeatures", w.QaCount);
		// nothing by a single press
		w.Choose(R("DeferQualityUpdates", true));
		int writes = store.Writes;
		t.Check("its options are shown", w.QaDraft.State == PolState.Enabled && w.QaDraft.Options["DeferQualityUpdatesPeriodId"] is 7UL && !w.QaMay);
		w.Option("DeferQualityUpdatesPeriodId", 99UL);
		bool wrong = !w.QaMay;
		w.Option("DeferQualityUpdatesPeriodId", 21UL);
		t.Check("a wrong number cannot be applied, and nothing is written before Apply", wrong && w.QaMay && store.Writes == writes);
		w.Choose(R("NoControlPanel", false));
		t.Check("going elsewhere with something unapplied asks", w.QaCard.Contains("not applied") && w.QaRow!.P.Name == "DeferQualityUpdates", w.QaCard);
		w.Apply();
		t.Check("applied", t.Until(() => store.Writes == writes + 1) && t.Until(() => !w.QaMay && w.QaDraft.Options["DeferQualityUpdatesPeriodId"] is 21UL) && RegText.Number(store.Machine.Get(@"Software\Policies\Microsoft\Windows\WindowsUpdate", "DeferQualityUpdatesPeriodInDays")!) == 21UL);
		w.Choose(R("DisallowApps", false));
		w.Set(PolState.Enabled);
		w.Option("DisallowAppsList", new[] { "one.exe", "two.exe" });
		w.Apply();
		t.Check("a list", t.Until(() => R("DisallowApps", false).State == PolState.Enabled && !w.QaDirty) && store.User.Get(@"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer\DisallowRun", "2") != null);
		t.Rest(60);
		w.Set(PolState.Disabled);
		w.Revert();
		t.Check("revert", w.QaDraft.State == PolState.Enabled && !w.QaMay);
		string text = PolWindow.AsText(R("DisallowApps", false), PolRules.Wanted(P(b, "DisallowApps"), w.QaDraft)), reg = PolWindow.AsReg(R("DisallowApps", false), PolRules.Wanted(P(b, "DisallowApps"), w.QaDraft));
		t.Check("copied as text and as a file", text.Contains("DisallowRun  REG_DWORD  0x00000001") && text.Contains("All other values  are deleted") && RegFile.Parse(reg) is { IsReg: true, Odd.Count: 0 } r1 && r1.Wishes.Count == 6, reg.Replace("\r\n", "|"));
		w.QaPage(true);
		t.Check("my changes", t.Until(() => w.QaChanges.All.Count == 2));
		w.Turn(w.QaChanges.All[0].Id);
		t.Check("one undone", t.Until(() => RegText.Number(store.Machine.Get(@"Software\Policies\Microsoft\Windows\WindowsUpdate", "DeferQualityUpdatesPeriodInDays")!) == 7UL) && t.Until(() => w.QaChanges.All[0].Undone));
		w.PutAllBack();
		t.Until(() => w.QaCard.Contains("Put back"));
		string question = w.QaCard;
		bool stood = R("DisallowApps", false).State == PolState.Enabled;
		w.QaAnswer("Put back");
		t.Check("all of them put back after a question", stood && t.Until(() => R("DisallowApps", false).State == PolState.NotConfigured) && Whole(store) == Whole(Seeded(b)), question);
		w.QaPage(false);
		// where Windows asks before it gives administrator rights
		ToolRun.QaCanRise = true;
		w.QaSay("Nothing was changed. " + PolLocal.Refused);
		bool offers = w.QaCard.Contains("as administrator?");
		w.QaAnswer("Cancel");
		bool gone = w.QaCard.Length == 0;
		w.QaSay("Something else.");
		bool plain = w.QaCard == "Something else.";
		ToolRun.QaCanRise = false;
		w.QaSay("Nothing was changed. " + PolLocal.Refused);
		t.Check("without the rights: the window again as administrator", offers && gone && plain && !w.QaCard.Contains("as administrator?"), w.QaCard);
		ToolRun.QaCanRise = null;
		w.Close();
	}

	// ----- pictures

	private static void Pictures(AppsDiagnostics.Test t, PolBook b)
	{
		PolMemory store = Seeded(b);
		string folder = Path.Combine(t.Out, "pictures");
		if (Directory.Exists(folder))
		{
			Directory.Delete(folder, true);
		}
		PolWindow.QaFolder = folder;
		PolChanges c = new PolChanges(folder);
		c.Apply(P(b, "AutoUpdateCfg"), true, PolRules.Usual(P(b, "AutoUpdateCfg")), store, null);
		c.Apply(P(b, "EnableScripts"), true, On(("ExecutionPolicy", 1)), store, null);
		c.Apply(P(b, "DisallowApps"), false, On(("DisallowAppsList", new[] { "one.exe", "two.exe" })), store, null);
		c.Apply(P(b, "EnableScripts"), true, On(("ExecutionPolicy", 0)), store, null);
		c.Turn(c.All[2].Id, store, b.Find);
		PolTable real = new PolTable();
		foreach ((string key, List<RegVal> values) in store.Machine.Keys)
		{
			values.ForEach(v => real.Put(key, v.Name, v));
		}
		real.Put(@"Software\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", RegVal.Of("AllowTelemetry", 1u));
		PolWindow.QaReal = m => m ? real : store.User;
		Window Made(StyleKind kind, bool glass) => new PolWindow(null, kind, glass, store);
		void Ready(PolWindow w) => t.Until(() => w.QaReady, 8000);
		RegShots all = new RegShots(t);   // (a few files instead of many)
		foreach (bool dark in new[] { true, false })
		{
			all.Styles(dark, Made, x =>
			{
				PolWindow w = (PolWindow)x;
				Ready(w);
				w.QaReveal(w.QaFind("AutoUpdateCfg", true)!);
				t.Rest(60);
			}, 1180.0, 740.0, "policy");
			all.Styles(dark, Made, x =>
			{
				PolWindow w = (PolWindow)x;
				Ready(w);
				w.Search("telemetry");
				t.Until(() => w.QaRows.Count < 60);
				w.Choose(w.QaFind("AllowTelemetry", true)!);
				w.Set(PolState.Disabled);
				t.Rest(60);
			}, 1180.0, 740.0, "search");
			all.Styles(dark, Made, x =>
			{
				PolWindow w = (PolWindow)x;
				Ready(w);
				w.QaPage(true);
				t.Rest(80);
			}, 1180.0, 740.0, "changes");
			all.Save(dark ? "dark" : "light", 4);
		}
		foreach ((StyleKind kind, string name, bool machine) in new[] { (StyleKind.Mac, "ApprovedActiveXInstallSites", true), (StyleKind.Windows11, "LetAppsAccessAccountInfo", true), (StyleKind.Windows7, "W32TIME_POLICY_CONFIGURE_NTPCLIENT", true), (StyleKind.Windows81, "NoControlPanel", false) })
		{
			(ShellStyle.ForTest, FilesLook.ForTest) = (kind, kind);
			PolWindow w = new PolWindow(null, kind, false, store);
			t.Show(w, 1180.0, 740.0);
			Ready(w);
			w.QaReveal(w.QaFind(name, machine)!);
			w.Set(PolState.Enabled);
			if (name.StartsWith("Approved", StringComparison.Ordinal))
			{
				w.Option("ApprovedActiveXInstallSiteslist", new List<(string, string)> { ("https://one.example.test", "2,2,0,0") });
				w.Set(PolState.Disabled);
				w.Set(PolState.Enabled);
			}
			t.Rest(160);
			all.Add(w, "page-" + name);
			w.Close();
			(ShellStyle.ForTest, FilesLook.ForTest) = (null, null);
		}
		all.Save("pages", 2);
	}
}
