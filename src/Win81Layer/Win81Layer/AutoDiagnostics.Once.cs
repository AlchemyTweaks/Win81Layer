#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Win81Layer;

// What was wrong once, each with the steps that showed it.
internal static partial class AutoDiagnostics
{
	// It can be switched off: nothing of Windows' own keeps it.
	private static bool Free(Pc pc, AutoItem i) => i.Locked == null && AutoWords.Held(i, AutoSign.Of(pc, i.File), pc.Says(i.File)) == null;

	private static AutoItem One(Pc pc, AutoBook b, AutoWhere where, string name) => Read(pc, b, out _, where).First(i => i.Name == name && !i.Gone);

	private static void Once(AppsDiagnostics.Test t)
	{
		Hands(t);
		Twice(t);
		Shortcuts(t);
		Accounts(t);
		Planted(t);
		Unsure(t);
		Hosts(t);
		Power(t);
		Each(t);
		Rights(t);
		Catalogs(t);
	}

	// Keyboard, mouse and USB, and what hangs on all of them.
	private static void Hands(AppsDiagnostics.Test t)
	{
		static ServiceTable.Service Driver(string name, ServiceTable.Starts start, bool filter = false) => new ServiceTable.Service(name, name + " driver", 4, 0u, ServiceTable.StartWords[(int)start], "", "", "", 1, true, "Northwind", "", filter);
		Pc pc = new Pc();
		AutoBook b = new AutoBook(pc, new Memory());
		pc.Own.AddRange(new[] { Driver("kbdclass", ServiceTable.Starts.ByHand), Driver("USBXHCI", ServiceTable.Starts.ByHand), Driver("nwkeys", ServiceTable.Starts.ByHand, filter: true), Driver("nwcamera", ServiceTable.Starts.ByHand) });
		List<AutoItem> all = Read(pc, b, out _, AutoWhere.Drivers);
		string[] shut = all.Where(i => i.Locked != null).Select(i => i.Id).ToArray();
		AutoBook.Answer[] a = all.Where(i => i.Id is "kbdclass" or "USBXHCI" or "nwkeys").Select(i => b.Set(i, false)).ToArray();
		t.Check("drivers for keyboard, mouse and USB, and filters on them, stay on", new[] { "kbdclass", "USBXHCI", "nwkeys" }.All(shut.Contains) && !shut.Contains("nwcamera") && a.Length == 3 && a.All(x => x.Wrong != null) && pc.Was.Count == 0, string.Join(", ", shut) + " | " + a[0].Wrong);
		pc.Own.AddRange(new[] { Driver("BTHUSB", ServiceTable.Starts.ByHand), Driver("WUDFRd", ServiceTable.Starts.ByHand), Driver("mshidumdf", ServiceTable.Starts.ByHand) });
		all = Read(pc, b, out _, AutoWhere.Drivers);
		t.Check("what a Bluetooth keyboard needs: Bluetooth itself is asked about in words of its own, the rest stays on", all.First(i => i.Id == "BTHUSB") is { Locked: null } air && air.Ask == SvcCare.Keyboard() && all.Where(i => i.Id is "WUDFRd" or "mshidumdf").Count(i => i.Locked != null && b.Set(i, false).Wrong != null) == 2 && pc.Was.Count == 0);
		t.Check("one that is off already can be put back", ServiceTable.Fixed(Driver("kbdclass", ServiceTable.Starts.Off)) == null && ServiceTable.Fixed(Driver("nwkeys", ServiceTable.Starts.Off, filter: true)) == null);
		HashSet<string> filters = ServiceTable.Filters((key, value) => key.EndsWith("{4d36e96b-e325-11ce-bfc1-08002be10318}", StringComparison.Ordinal) && value == "UpperFilters" ? new[] { "nwkeys", "kbdclass" } : key.EndsWith("{71a27cdd-812a-11d0-bec7-08002be2092f}", StringComparison.Ordinal) && value == "LowerFilters" ? new[] { "nwdisk" } : Array.Empty<string>());
		t.Check("what hangs on all keyboards and disks is read from where Windows has it", filters.SetEquals(new[] { "nwkeys", "kbdclass", "nwdisk" }), string.Join(", ", filters));
	}

	// Switched here, then elsewhere, then here again.
	private static void Twice(AppsDiagnostics.Test t)
	{
		const string list = Pc.U + AutoLook.Cv + @"\Explorer\StartupApproved\Run";
		Pc pc = new Pc();
		Memory disk = new Memory();
		AutoBook b = new AutoBook(pc, disk);
		string first = pc.State();
		void Elsewhere(string name, byte how, byte time) => pc.Find(list, make: true)!.Put(new RegVal(name, RegVal.Binary, new byte[] { how, 0, 0, 0, time, time, time, time, time, time, time, time }));

		b.Set(One(pc, b, AutoWhere.SignIn, "Contoso Chat"), false);
		Elsewhere("Contoso Chat", 2, 0);
		AutoItem on = One(pc, b, AutoWhere.SignIn, "Contoso Chat");
		AutoBook.Answer a = b.Set(on, false);
		AutoItem off = One(pc, b, AutoWhere.SignIn, "Contoso Chat");
		t.Check("off here, on elsewhere, off here again: it is off", on.On && a.Wrong == null && !off.On && off.Kept != null && disk.Files.Count == 1, $"{on.On} {a} {off.On}, {disk.Files.Count} copies");
		b.Back(off);
		t.Check("and it goes back to how it was before the first change", One(pc, b, AutoWhere.SignIn, "Contoso Chat").On && pc.State() == first && disk.Files.Count == 0);

		b.Set(One(pc, b, AutoWhere.SignIn, "Fabrikam Sync"), true);
		Elsewhere("Fabrikam Sync", 3, 9);
		AutoItem again = One(pc, b, AutoWhere.SignIn, "Fabrikam Sync");
		a = b.Set(again, true);
		AutoItem there = One(pc, b, AutoWhere.SignIn, "Fabrikam Sync");
		b.Back(there);
		t.Check("the other way round as well", !again.On && a.Wrong == null && there.On && !There("Fabrikam Sync").On && pc.State() == first && disk.Files.Count == 0, $"{again.On} {a} {there.On}");
		AutoItem There(string name) => One(pc, b, AutoWhere.SignIn, name);

		// Windows refuses the second change: everything is as it was before that one, with the copy of the first.
		b.Set(There("Contoso Chat"), false);
		Elsewhere("Contoso Chat", 2, 0);
		string amid = pc.State();
		(pc.Applied, pc.FailAt) = (0, 0);
		a = b.Set(There("Contoso Chat"), false);
		pc.FailAt = -1;
		t.Check("when Windows refuses the second one, the first is still known", a.Wrong != null && pc.State() == amid && disk.Files.Count == 1 && b.Back(There("Contoso Chat")).Wrong == null && pc.State() == first, a.Wrong ?? "nothing");

		// Each kind of switch says in its own way whether it was on.
		List<string> wrong = new List<string>();
		foreach (AutoItem i in Read(pc, b).Where(i => i.How == AutoHow.Flag && Free(pc, i)).ToList())
		{
			bool was = i.On;
			b.Set(i, !was);
			AutoItem now = Read(pc, b, out _, i.Where).First(x => x.Id == i.Id);
			if (now.Kept == null || now.WasOn != was)
			{
				wrong.Add(i.Key);
			}
			b.Back(now);
		}
		t.Check("every kind of switch knows how it was", wrong.Count == 0 && pc.State() == first, string.Join(" | ", wrong));
	}

	// A shortcut that runs a script.
	private static void Shortcuts(AppsDiagnostics.Test t)
	{
		Pc pc = new Pc();
		AutoBook b = new AutoBook(pc, new Memory());
		string sys = AutoFiles.System, shell = sys + @"\WindowsPowerShell\v1.0\powershell.exe", at = @"C:\Users\Somebody\Startup\";
		pc.Have(sys + @"\wscript.exe", "Script Host", "Microsoft Corporation", Pc.Ms);
		(string Name, string Target, string Words, string File)[] all = { ("Helper", shell, "-w hidden -File \"C:\\x y\\z.ps1\"", @"C:\x y\z.ps1"), ("Script", sys + @"\wscript.exe", @"//B C:\x\a.vbs", @"C:\x\a.vbs"), ("Batch", sys + @"\cmd.exe", @"/c C:\x\b.cmd", @"C:\x\b.cmd"), ("Secret", shell, "-enc AAAA", shell) };
		foreach ((string name, string target, string words, string file) in all)
		{
			pc.Have(at + name + ".lnk", "", "", "");
			(pc.Links[at + name + ".lnk"], pc.Words[at + name + ".lnk"]) = (target, words);
			if (file != shell)
			{
				pc.Have(file, "", "", "Not signed");
			}
		}
		List<AutoItem> read = Read(pc, b, out _, AutoWhere.SignIn);
		List<string> wrong = all.Select(x => (x, I: read.First(i => i.Name == x.Name))).Where(x => !x.I.File.Equals(x.x.File, StringComparison.OrdinalIgnoreCase) || !x.I.Command.EndsWith(x.x.Words, StringComparison.Ordinal) || x.I.Host.Length == 0 || x.I.Vague != (x.x.Name == "Secret")).Select(x => x.I.Name + " => " + x.I.File + " / " + x.I.Host + " / " + x.I.Vague + " / " + x.I.Command).ToList();
		t.Check("a shortcut that runs a script shows the script", wrong.Count == 0 && read.First(i => i.Name == "Notes") is { Host: "", Vague: false, Command: @"C:\Program Files\Contoso\chat.exe" }, string.Join(" | ", wrong));

		// One that really lies there, in the folder that the copies had before.
		string folder = Path.Combine(t.Out, "store"), lnk = Path.Combine(folder, "long.lnk"), told = "/c echo " + new string('x', 3000);
		Directory.CreateDirectory(folder);
		try
		{
			ShellLinkFile.Create(lnk, sys + @"\cmd.exe", told);
			(string file, string words) = new AutoReal().Link(lnk);
			t.Check("what a shortcut says is read as a whole", file.Equals(sys + @"\cmd.exe", StringComparison.OrdinalIgnoreCase) && words == told && ShellLinkFile.Target(lnk) == file, file + " " + words.Length);
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	// The window of an administrator whose password was typed, over the desktop of somebody else.
	private static void Accounts(AppsDiagnostics.Test t)
	{
		const string sid = "S-1-5-21-7-7-7-1007", top = AutoLook.Users + "\\" + sid;
		Dictionary<string, string> has = new Dictionary<string, string> { [top + @"\Volatile Environment|USERPROFILE"] = @"D:\People\One", [top + @"\Volatile Environment|APPDATA"] = @"E:\Roaming\One", [top + AutoLook.Cv + @"\Explorer\User Shell Folders|Startup"] = @"%APPDATA%\My start", [AutoLook.Machine + AutoLook.Nt + @"\ProfileList\" + sid + "|ProfileImagePath"] = @"%SystemDrive%\Users\One" };
		AutoPerson who = new AutoPerson(sid, "Somebody", (key, name) => has.GetValueOrDefault(key + "|" + name, ""));
		t.Check("\"me\" is the one in front of the window: their keys", who.Key(AutoLook.Me + @"\SOFTWARE\x") == top + @"\SOFTWARE\x" && who.Key(AutoLook.Me) == top && who.Key(AutoLook.Me + "S") == AutoLook.Me + "S" && who.Key(AutoLook.Machine + @"\x") == AutoLook.Machine + @"\x");
		t.Check("their folders", who.Startup == @"E:\Roaming\One\My start" && who.Expand(@"%appdata%\a;%LocalAppData%\b;%SystemRoot%\c") == @"E:\Roaming\One\a;D:\People\One\AppData\Local\b;" + AutoFiles.Windows + @"\c", who.Startup + " " + who.Expand(@"%appdata%\a;%LocalAppData%\b;%SystemRoot%\c"));
		AutoPerson less = new AutoPerson(sid, "Somebody", (key, name) => name == "ProfileImagePath" ? has[key + "|" + name] : "");
		t.Check("and where nothing is said, the usual ones", less.Startup == Environment.ExpandEnvironmentVariables(@"%SystemDrive%\Users\One\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup"), less.Startup);

		// The one of this PC, read through HKEY_USERS: the same must come out.
		AutoReal plain = new AutoReal(), other = new AutoReal(null, new AutoPerson(AutoReal.Me, "Somebody", static (key, name) => RegKeys.Value(key, name, out _) is { } v && RegText.IsText(v.Type) ? RegText.Str(v.Data).Trim() : ""));
		static string Of(AutoReal h) => string.Join("|", new[] { AutoLook.Me + AutoLook.Cv, AutoLook.Me + AutoLook.Cv + @"\Run", AutoLook.Me + AutoLook.Cv + @"\Explorer" }.SelectMany(k => h.Names(k, out _).Concat(h.Values(k, out _).Select(v => v.Name + "=" + Convert.ToHexString(v.Data)))));
		t.Check("the same account by its number: the same keys and folders", Of(plain).Length > 100 && Of(plain) == Of(other) && plain.User == other.User && plain.Startup(false).Equals(other.Startup(false), StringComparison.OrdinalIgnoreCase) && plain.Expand("%APPDATA%|%TEMP%").Split('|')[0].Equals(other.Expand("%APPDATA%"), StringComparison.OrdinalIgnoreCase) && plain.Other == null && ((IAutoHost)plain).You == "For you" && ((IAutoHost)other).You == "For Somebody", plain.Startup(false) + " " + other.Startup(false));

		(Microsoft.Win32.RegistryKey hive, string path) = StartupItems.SwitchOf(StartupItems.Kind.UserRun, who);
		t.Check("the page At sign-in turns their switches too", hive == Microsoft.Win32.Registry.Users && path.StartsWith(sid + "\\", StringComparison.Ordinal) && StartupItems.SwitchOf(StartupItems.Kind.UserFolder, who).Hive == hive && StartupItems.SwitchOf(StartupItems.Kind.UserRun, null).Hive == Microsoft.Win32.Registry.CurrentUser && StartupItems.SwitchOf(StartupItems.Kind.AllRun, who).Hive == Microsoft.Win32.Registry.LocalMachine, path);
		Pc pc = new Pc { Whose = "Somebody" };
		List<AutoItem> all = Read(pc, new AutoBook(pc, new Memory()));
		t.Check("nothing says \"you\" that means somebody else", all.All(i => i.Whom != "For you") && all.Count(i => i.Whom == "For Somebody") > 5, all.Count(i => i.Whom == "For Somebody").ToString());
	}

	// Where the copies lie, and who could have written them.
	private static void Planted(AppsDiagnostics.Test t)
	{
		SecurityIdentifier me = new SecurityIdentifier("S-1-5-21-7-7-7-1007"), users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
		DirectorySecurity open = AutoShared.Rules(), owned = AutoShared.Rules(), inherit = AutoShared.Rules();
		open.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.CreateFiles, InheritanceFlags.ContainerInherit, PropagationFlags.None, AccessControlType.Allow));
		owned.SetOwner(me);
		inherit.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.CreatorOwnerSid, null), FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.InheritOnly, AccessControlType.Allow));
		t.Check("only a folder that administrators alone can write is used", AutoShared.Safe(AutoShared.Rules()) && !AutoShared.Safe(open) && !AutoShared.Safe(owned) && !AutoShared.Safe(inherit));
		bool there = Directory.Exists(AutoShared.Folder);
		t.Check("a test does not make it", !AutoShared.Make() && Directory.Exists(AutoShared.Folder) == there);

		// What is about the whole PC goes there, what is about one person does not.
		Pc pc = new Pc();
		string first = pc.State();
		Memory disk = new Memory { Places = (all, mine) => all && !mine ? AutoShared.Everyone : "" };
		AutoBook b = new AutoBook(pc, disk);
		b.Set(One(pc, b, AutoWhere.Instead, "sethc.exe"), false);
		b.Set(One(pc, b, AutoWhere.Wmi, "Northwind watcher"), false);
		b.Set(One(pc, b, AutoWhere.SignIn, "Contoso Chat"), false);
		t.Check("each copy is where it belongs", disk.Files.Count(f => f.Key.StartsWith(AutoShared.Everyone, StringComparison.Ordinal)) == 2 && disk.Files.Count == 3, string.Join(", ", disk.Files.Keys));

		// In the place of the account this runs in, "me" is somebody else.
		disk.Spots = name => name.Contains('\\') ? AutoSpot.Own : AutoSpot.Another;
		t.Check("what an administrator changed for himself is not shown as theirs", b.All().Count == 2 && b.All().All(k => !k.Mine), b.All().Count.ToString());

		// From where any program can write, nothing is put back with more rights before it was seen.
		disk.Spots = _ => AutoSpot.Open;
		AutoItem off = One(pc, b, AutoWhere.Instead, "sethc.exe");
		AutoBook.Answer a = b.Set(off, true);
		bool still = !One(pc, b, AutoWhere.Instead, "sethc.exe").On;
		t.Check("a copy that others could have written says what it would write", a.Wrong == null && a.Conflict != null && a.Conflict.Contains("sethc.exe") && a.Conflict.Contains("Debugger = cmd.exe") && still, a.Conflict ?? "no question");
		t.Check("and is put there after the answer; the own ones need no question", b.Set(off, true, anyway: true) is { Wrong: null, Conflict: null } && b.Set(One(pc, b, AutoWhere.SignIn, "Contoso Chat"), true) is { Wrong: null, Conflict: null });

		// Without the rights the copies of everyone can be read and not taken away.
		disk.Spots = name => name.Contains('\\') ? AutoSpot.Closed : AutoSpot.Own;
		b.Set(One(pc, b, AutoWhere.Instead, "taskmgr.exe"), false);
		string before = pc.State();
		a = b.Set(One(pc, b, AutoWhere.Instead, "taskmgr.exe"), true);
		t.Check("one whose copy would stay behind asks for the administrator first", AutoBook.NeedsRights(a.Wrong) && pc.State() == before, a.ToString());
		disk.Spots = null;
		b.Set(One(pc, b, AutoWhere.Instead, "taskmgr.exe"), true);
		b.Set(One(pc, b, AutoWhere.Wmi, "Northwind watcher"), true);
		t.Check("with them everything is as it was", pc.State() == first && disk.Files.Count == 0, string.Join(", ", disk.Files.Keys));
	}

	// The catalogs of Windows are damaged, so that nothing of it has a signature.
	private static void Unsure(AppsDiagnostics.Test t)
	{
		Pc pc = new Pc();
		foreach (string file in pc.All.Keys.Where(AutoFiles.InWindows).ToList())
		{
			pc.All[file] = pc.All[file] with { Signer = "Not signed" };
		}
		AutoBook b = new AutoBook(pc, new Memory());
		List<AutoItem> all = Read(pc, b);
		t.Check("the password stays whatever becomes of its signature", all.First(i => i.Name == "PasswordProvider") is { Locked: not null } p && b.Set(p, false).Wrong != null);
		string before = pc.State();
		List<AutoItem> own = all.Where(i => i.Locked == null && i.IfWindows != null && AutoFiles.InWindows(i.File) && i.File.Length > 0).ToList();
		List<string> gone = own.Where(i => b.Set(i, false).Wrong == null).Select(i => i.Key).ToList();
		t.Check("what says it is Windows' and cannot be confirmed is left alone", own.Count >= 2 && gone.Count == 0 && pc.State() == before, own.Count + " of them; off: " + string.Join(", ", gone));
		t.Check("one of another maker in the same list is not", b.Set(all.First(i => i.Name == "Northwind Port"), false).Wrong == null);
	}

	// Programs of Windows that do what they are told.
	private static void Hosts(AppsDiagnostics.Test t)
	{
		Pc pc = new Pc();
		string sys = AutoFiles.System, explorer = AutoFiles.Windows + @"\explorer.exe", chat = @"C:\Program Files\Contoso\chat.exe", services = AutoLook.Machine + @"\SYSTEM\CurrentControlSet\Services\";
		foreach (string file in new[] { "net.exe", "net1.exe", "reg.exe", "cmstp.exe", "control.exe", "nwpush.dll" })
		{
			pc.Have(sys + "\\" + file, file, "Microsoft Corporation", Pc.Ms);
		}
		pc.Have(@"C:\x\setup.inf", "", "", "Not signed");
		pc.Have(@"C:\R&D\a.exe", "", "", "Not signed");
		pc.Put(services + @"nwpush\Parameters", "ServiceDll", @"%SystemRoot%\System32\nwpush.dll", RegVal.Expand);
		pc.Put(services + "nwown", "ImagePath", "\"C:\\Program Files\\Fabrikam\\service.exe\" -s");
		List<string> wrong = new List<string>();
		foreach ((string command, string file, bool vague) in new[]
		{
			("explorer.exe http://example.invalid/a", explorer, true), ("explorer.exe \"" + chat + "\"", chat, false), ("explorer.exe /root," + chat.Replace("Program Files", "PROGRA~1"), explorer, true), ("explorer.exe /NOUACCHECK", explorer, false), ("explorer.exe", explorer, false),
			(@"cmstp.exe /s /ns C:\x\setup.inf", @"C:\x\setup.inf", false), (@"cmstp.exe /s http://example.invalid/b.inf", sys + @"\cmstp.exe", true), ("control.exe \"" + chat + "\"", chat, false), (@"net use z: \\server\share", sys + @"\net.exe", true),
			("reg import \"C:\\x y\\a.reg\"", @"C:\x y\a.reg", false), (@"reg add HKCU\x /v y", sys + @"\reg.exe", true),
			("sc.exe start nwpush", sys + @"\nwpush.dll", false), ("sc start nwown", @"C:\Program Files\Fabrikam\service.exe", false), ("sc config nwpush start= auto", sys + @"\nwpush.dll", false), (@"sc config nwpush binPath= C:\x\b.cmd", sys + @"\sc.exe", true), ("sc start nowhere", sys + @"\sc.exe", true), ("sc.exe", sys + @"\sc.exe", false),
			("sc.exe start nwpush login", sys + @"\nwpush.dll", false), ("net start nwpush", sys + @"\nwpush.dll", false), ("sc config nwpush start=delayed-auto", sys + @"\nwpush.dll", false), ("sc triggerinfo nwpush start/networkon", sys + @"\nwpush.dll", false),
			("sc stop nwpush", sys + @"\sc.exe", true), ("net stop nwpush", sys + @"\net.exe", true), ("net1.exe stop nwpush /y", sys + @"\net1.exe", true), ("sc config nwpush start= disabled", sys + @"\sc.exe", true), ("sc.exe config nwpush start=disabled", sys + @"\sc.exe", true), ("SC CONFIG nwpush START= DISABLED", sys + @"\sc.exe", true),
			("sc config nwpush start= demand", sys + @"\sc.exe", true), ("sc config nwpush start= auto depend= nowhere", sys + @"\sc.exe", true), ("sc delete nwpush", sys + @"\sc.exe", true), ("sc triggerinfo nwpush delete", sys + @"\sc.exe", true), ("sc triggerinfo nwpush start/networkon stop/networkoff", sys + @"\sc.exe", true),
			("cmd /c net start nwpush", sys + @"\nwpush.dll", false), ("cmd /c net stop nwpush", sys + @"\cmd.exe", true), ("cmd /c net start nwpush & sc stop nwown", sys + @"\cmd.exe", true), ("cmd /c \"\"" + chat + "\" -x & sc stop nwown\"", sys + @"\cmd.exe", true), (@"cmd /c ""C:\R&D\a.exe"" -x", @"C:\R&D\a.exe", false)
		})
		{
			(string f, _, bool v) = AutoFiles.Of(command, false, pc);
			if (!f.Equals(file, StringComparison.OrdinalIgnoreCase) || v != vague)
			{
				wrong.Add(command + " => " + f + " / " + v);
			}
		}
		t.Check("a program of Windows that is told what to do does not hide it", wrong.Count == 0, string.Join(" | ", wrong));
	}

	// The power goes right after something was put back.
	private static void Power(AppsDiagnostics.Test t)
	{
		Pc pc = new Pc();
		Memory disk = new Memory();
		AutoBook b = new AutoBook(pc, disk);
		string first = pc.State();
		int copies = -1;
		pc.OnFlush = () => copies = disk.Files.Count;
		b.Set(One(pc, b, AutoWhere.Instead, "taskmgr.exe"), false);
		RegBranch then = Pc.Copy(pc.Top);
		pc.NoFlush = 1450;
		AutoBook.Answer a = b.Set(One(pc, b, AutoWhere.Instead, "taskmgr.exe"), true);
		AutoItem back = One(pc, b, AutoWhere.Instead, "taskmgr.exe");
		t.Check("put back, but not on the disk yet: the copy stays and says nothing", a.Wrong == null && pc.State() == first && copies == 1 && disk.Files.Count == 1 && back is { On: true, Mine: false } && back.Returned == default, $"{a} {disk.Files.Count} {back.On} {back.Returned}");
		pc.Top.Subs.Clear();
		pc.Top.Subs.AddRange(then.Subs);   // (what Windows had on the disk)
		pc.NoFlush = 0;
		AutoItem lost = One(pc, b, AutoWhere.Instead, "taskmgr.exe");
		copies = -1;
		a = b.Set(lost, true);
		t.Check("after the power was gone it can still be put back", !lost.On && lost.Kept != null && a.Wrong == null && pc.State() == first && copies == 1 && disk.Files.Count == 0, $"{lost.On} {a} {copies} {disk.Files.Count}");
		b.Set(One(pc, b, AutoWhere.Instead, "taskmgr.exe"), false);
		pc.NoFlush = 5;
		b.Set(One(pc, b, AutoWhere.Instead, "taskmgr.exe"), true);
		pc.NoFlush = 0;
		t.Check("the next reading takes the copy away once it is sure", disk.Files.Count == 1 && One(pc, b, AutoWhere.Instead, "taskmgr.exe").On && disk.Files.Count == 0);

		int through = AutoShared.QaThrough;
		string folder = Path.Combine(t.Out, "store");
		new AutoDisk(folder).Write("one.off", new byte[] { 1, 2, 3 });
		t.Check("a copy is written through to the disk", AutoShared.QaThrough == through + 1 && new AutoDisk(folder).All(".off")["one.off"].Length == 3 && Directory.GetFiles(folder).Length == 1);
		Directory.Delete(folder, true);
	}

	private static ServiceTable.Service[] Copies(ServiceTable.Starts start) => new[] { "1a2b3", "9f01" }.Select(end => new ServiceTable.Service("NwMail_" + end, "Northwind Mail_" + end, 4, 900u, ServiceTable.StartWords[(int)start], "", "\"C:\\Program Files\\Fabrikam\\service.exe\" -m", "Mail for the one who is signed in.", 1, false, "Northwind", @"C:\Program Files\Fabrikam\service.exe", false, "NwMail")).ToArray();

	// A service of which everybody who signs in has a copy, with another name each time.
	private static void Each(AppsDiagnostics.Test t)
	{
		t.Check("which service a copy is made from", ServiceTable.TemplateOf("CDPUserSvc_4f2a1", 0xE0) == "CDPUserSvc" && ServiceTable.TemplateOf("CDPUserSvc_4f2a1", 0x20) == "" && ServiceTable.TemplateOf("Plain", 0xE0) == "" && ServiceTable.TemplateOf("a_b_9", 0xD0) == "a_b");
		Pc pc = new Pc();
		Memory disk = new Memory();
		AutoBook b = new AutoBook(pc, disk);
		b.Save(Read(pc, b).Append(new AutoItem { Where = AutoWhere.Services, Id = "NwMail_77777", Name = "Northwind Mail_77777", Command = Copies(ServiceTable.Starts.Automatic)[0].Path }));
		pc.Own.AddRange(Copies(ServiceTable.Starts.Automatic));
		AutoItem[] all = Read(pc, b, out _, AutoWhere.Services).Where(i => i.Id.StartsWith("NwMail", StringComparison.Ordinal)).ToArray();
		t.Check("all its copies are one line, and not new with every sign-in", all.Length == 1 && all[0] is { Id: "NwMail", Name: "Northwind Mail", Starts: "At every sign-in", News: false, Changed: false, Gone: false }, string.Join(", ", all.Select(i => i.Id + " " + i.News + " " + i.Gone + " " + i.Starts)));
		AutoBook.Answer a = b.Set(all[0], false);
		AutoItem off = Read(pc, b, out _, AutoWhere.Services).First(i => i.Id == "NwMail");
		pc.Own.RemoveAll(s => s.Name.StartsWith("NwMail_", StringComparison.Ordinal));
		pc.Own.AddRange(Copies(ServiceTable.Starts.Off).Select(s => s with { Name = "NwMail_cafe" }).Take(1));   // (the next sign-in)
		AutoItem next = Read(pc, b, out _, AutoWhere.Services).First(i => i.Id == "NwMail");
		t.Check("its start is changed where the copies are made from, and that is known after the next sign-in", a.Wrong == null && !off.On && pc.Was.Keys.SequenceEqual(new[] { "NwMail" }) && next is { On: false, Before: true } && b.Set(next, true).Wrong == null && pc.Was.Count == 0, a + " " + string.Join(", ", pc.Was.Keys));
	}

	// What cannot be read just now has not gone.
	private static void Rights(AppsDiagnostics.Test t)
	{
		static string Marked(List<AutoItem> all) => string.Join(", ", all.Where(i => i.Gone || i.News).Select(i => (i.Gone ? "gone " : "new ") + i.Name));
		const string closed = Pc.M + AutoLook.Cv + @"\Run";
		Pc pc = new Pc();
		AutoBook b = new AutoBook(pc, new Memory());
		b.Save(Read(pc, b));
		pc.Closed.Add(closed);
		string less = Marked(Read(pc, b, out _, AutoWhere.SignIn));
		t.Check("a key that cannot be read makes nothing gone", less == "", less);
		b.Save(Read(pc, b), new[] { AutoWhere.SignIn });
		pc.Closed.Clear();
		less = Marked(Read(pc, b, out _, AutoWhere.SignIn));
		t.Check("and nothing new when it can be read again", less == "" && b.Last()!.Unread.SetEquals(new[] { AutoWhere.SignIn }), less);

		b.Save(Read(pc, b));
		pc.High = false;
		pc.Ties.Clear();
		less = Marked(Read(pc, b, out _, AutoWhere.Wmi));
		pc.High = true;
		string more = Marked(Read(pc, b, out _, AutoWhere.Wmi));
		t.Check("what was seen with other rights is not compared", less == "" && more == "gone Northwind watcher", less + " | " + more);

		// A state of before this was written down: nobody knows with which rights it was read.
		pc = new Pc();
		Memory disk = new Memory();
		b = new AutoBook(pc, disk);
		b.Save(Read(pc, b));
		string name = disk.Files.Keys.First(k => k.EndsWith("saved.txt", StringComparison.Ordinal)), text = System.Text.Encoding.UTF8.GetString(disk.Files[name]);
		disk.Files[name] = System.Text.Encoding.UTF8.GetBytes(string.Join('\n', text.Split('\n').Where(l => !l.StartsWith("admin\t", StringComparison.Ordinal))));
		TskTask task = pc.Book.All.Values.First();
		pc.Book.All.Remove(task.Path);
		pc.Ties.Clear();
		pc.Put(closed, "Newcomer", @"C:\Program Files\Contoso\chat.exe");
		less = Marked(Read(pc, b));
		t.Check("an older state says nothing of tasks and WMI, and compares the rest", b.Last() is { Admin: null, All.Count: > 20 } old && !b.Compares(AutoWhere.Tasks, old) && less == "new Newcomer", less);
		b.Save(Read(pc, b));
		pc.Book.All[task.Path] = task;
		less = Marked(Read(pc, b));
		t.Check("saved once more, they are compared again", less == "new " + task.Name && b.Compares(AutoWhere.Tasks, b.Last()!), less);
	}

	// Which of the catalogs of Windows speaks for a file.
	private static void Catalogs(AppsDiagnostics.Test t)
	{
		List<string> asked = new List<string>();
		string? Ask(string?[] newer, string?[] older)
		{
			asked.Clear();
			return Signer.Any(number =>
			{
				asked.Add(number);
				string?[] of = number == "SHA256" ? newer : older;
				int at = -1;
				return (() => ++at < of.Length, () => { asked.Add(number + at); return of[at]; });
			});
		}
		bool second = Ask(new[] { null, "B", "C" }, new[] { "D" }) == "B" && asked.SequenceEqual(new[] { "SHA256", "SHA2560", "SHA2561" });
		bool older = Ask(Array.Empty<string?>(), new[] { null, "E" }) == "E" && asked.SequenceEqual(new[] { "SHA256", "SHA1", "SHA10", "SHA11" });
		t.Check("a file named in several catalogs, and only by the older number", second && older && Ask(new string?[] { null }, Array.Empty<string?>()) == null, $"{second} {older}");
	}

	// ---- the same in the window

	private static void Again(AppsDiagnostics.Test t)
	{
		const string program = @"C:\Program Files\Gone\player.exe", monitor = AutoLook.Control + @"\Print\Monitors\Northwind Port", port = @"C:\Program Files\Northwind\print.dll";
		string sys = AutoFiles.System, at = @"C:\Users\Somebody\Startup\";
		Pc pc = new Pc { Whose = "Somebody" };
		pc.Have(sys + @"\systray.exe", "Systray stub", "Microsoft Corporation", Pc.Ms);
		pc.Put(Pc.M + AutoLook.Nt + @"\Image File Execution Options\scanner.exe", "Debugger", "systray.exe");
		pc.Have(at + "Helper.lnk", "", "", "");
		(pc.Links[at + "Helper.lnk"], pc.Words[at + "Helper.lnk"]) = (sys + @"\WindowsPowerShell\v1.0\powershell.exe", @"-File C:\x\z.ps1");
		pc.Have(@"C:\x\z.ps1", "", "", "Not signed");
		pc.All[sys + @"\localspl.dll"] = pc.All[sys + @"\localspl.dll"] with { Signer = "Not signed" };
		pc.Own.AddRange(Copies(ServiceTable.Starts.Automatic));
		Memory disk = new Memory();
		(ActivityWindow w, AutoPage p) = Open(t, pc, disk);
		AutoList l = p.QaList;
		string[] shown = l.QaRows.Where(r => r.Item != null).Select(r => r.Item!.Name).ToArray();
		t.Check("a script behind a shortcut, and a program of Windows in the place of another, are shown", shown.Contains("Helper") && shown.Contains("scanner.exe") && !shown.Contains("SecurityHealth"), string.Join(", ", shown));
		t.Check("it says whose settings these are", w.QaFoot.Contains("The settings of Somebody"), w.QaFoot);
		t.Check("a port of Windows that cannot be confirmed is locked", p.QaItem("Local Port", AutoWhere.Printing)?.Locked?.Contains("cannot be confirmed") == true, p.QaItem("Local Port", AutoWhere.Printing)?.Locked ?? "free");

		// Another file comes into the place of the one that was looked at.
		bool Becomes(AutoState s)
		{
			p.Fresh();
			return t.Until(() => p.QaRead && !p.QaChecking && p.QaItem("Old Player") is AutoItem i && p.QaSign(i).State == s, 5000);
		}
		bool gone = p.QaSign(p.QaItem("Old Player")!).State == AutoState.Gone;
		pc.Have(program, "Player", "Gone Ltd.", "Gone Ltd.", 3);
		bool signed = Becomes(AutoState.Signed);
		pc.Have(program, "Something else", "", "Not signed", 5);
		bool other = Becomes(AutoState.Not);
		pc.All.Remove(program);
		t.Check("a file that was put there, replaced and taken away is looked at again", gone && signed && other && Becomes(AutoState.Gone), $"{gone} {signed} {other}");
		int looked = pc.Verified;
		p.Fresh();
		t.Rest(200);
		t.Until(() => p.QaRead && !p.QaChecking, 5000);
		t.Check("and the others are not", pc.Verified == looked, pc.Verified - looked + " more");

		// Two things wait for the same signature: the details and the switch.
		p.QaDetails(true);
		l.Select(p.QaItem("Contoso Chat")!.Key, true);
		p.QaDetails(true);
		pc.Slow = 700;
		pc.Have(port, "Northwind printer", "Northwind", "Not signed", 9);
		p.Fresh();
		bool open = t.Until(() => p.QaItem("Northwind Port") is AutoItem i && p.QaSign(i) == AutoSign.Later, 3000);
		l.Select(p.QaItem("Northwind Port")!.Key, true);
		t.Rest(60);
		p.QaTurn(p.QaItem("Northwind Port")!, false);
		bool waits = w.QaFoot.Contains("Looking who made Northwind Port");
		t.Check("a click while its file is looked at is not lost", open && waits && t.Until(() => w.QaAsked.Contains("Northwind Port"), 5000), $"{open} {waits} \"{w.QaAsked}\" \"{w.QaFoot}\"");
		pc.Slow = 0;
		t.Until(() => p.QaRead && !p.QaChecking, 9000);

		// While the question stands there, one of Windows takes its place.
		pc.Put(monitor, "Driver", "localspl.dll");
		p.Fresh();
		t.Until(() => p.QaRead && !p.QaChecking && p.QaItem("Northwind Port")!.File.EndsWith("localspl.dll", StringComparison.OrdinalIgnoreCase), 5000);
		string before = pc.State();
		bool answered = w.QaAnswer("Switch off");
		t.Rest(250);
		t.Check("the answer to an older question does not get past the lock", answered && pc.State() == before && disk.Files.Count == 0 && p.QaItem("Northwind Port")!.On && w.QaFoot.Contains("cannot be confirmed"), $"{answered} {disk.Files.Count} \"{w.QaFoot}\"");

		// One that each user has a copy of.
		AutoItem mail = p.QaItems.First(i => i.Id == "NwMail");
		p.QaTurn(mail, false);
		t.Until(() => !p.QaBusy && p.QaItems.First(i => i.Id == "NwMail") is { On: false, Mine: true }, 3000);
		t.Check("it says that it counts from the next sign-in on", w.QaFoot.Contains("next sign-in") && pc.Was.ContainsKey("NwMail"), w.QaFoot);
		p.QaPutBack(p.QaItems.First(i => i.Id == "NwMail"));
		t.Check("and back", t.Until(() => !p.QaBusy && p.QaItems.First(i => i.Id == "NwMail") is { On: true, Mine: false } && pc.Was.Count == 0, 3000), w.QaFoot);

		// Off here, on in the Task Manager of Windows, off here.
		AutoItem Chat() => p.QaItem("Contoso Chat", AutoWhere.SignIn)!;
		p.QaTurn(Chat(), false);
		t.Until(() => !p.QaBusy && Chat() is { On: false, Mine: true }, 3000);
		pc.Find(Pc.U + AutoLook.Cv + @"\Explorer\StartupApproved\Run", make: true)!.Put(new RegVal("Contoso Chat", RegVal.Binary, new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }));
		p.Fresh();
		bool on = t.Until(() => Chat().On && p.QaRead && !p.QaChecking, 5000);
		p.QaTurn(Chat(), false);
		t.Check("switched here after it was switched elsewhere it does what it says", on && t.Until(() => !p.QaBusy && Chat() is { On: false, Mine: true }, 3000) && w.QaFoot.Contains("does not start by itself any more"), w.QaFoot);
		p.QaPutBack(Chat());
		t.Check("Put back still knows the first state", t.Until(() => !p.QaBusy && Chat() is { On: true, Mine: false }, 3000) && pc.Value(Pc.U + AutoLook.Cv + @"\Explorer\StartupApproved\Run", "Contoso Chat", out _) == null && disk.Files.Count == 0, w.QaFoot);

		// A place that does not answer.
		p.QaRemember();
		t.Until(() => disk.All("saved.txt").Count == 1 && p.QaRead && !p.QaChecking, 8000);
		pc.Breaks = "tasks";
		p.Fresh();
		bool broke = t.Until(() => p.QaNote(AutoWhere.Tasks).Contains("does not answer") && p.QaRead && !p.QaChecking, 5000);
		t.Check("what does not answer has not gone", broke && p.QaItems.All(i => !i.Gone), broke + " " + string.Join(", ", p.QaItems.Where(i => i.Gone).Select(i => i.Name).Take(4)));
		p.QaRemember();
		t.Until(() => System.Text.Encoding.UTF8.GetString(disk.All("saved.txt")["saved.txt"]).Contains("unread\tTasks") && p.QaRead && !p.QaChecking, 8000);
		pc.Breaks = null;
		p.Fresh();
		bool well = t.Until(() => p.QaItems.Any(i => i.Where == AutoWhere.Tasks) && p.QaRead && !p.QaChecking, 5000);
		t.Check("and is not new when it answers again", well && p.QaItems.All(i => !i.News), string.Join(", ", p.QaItems.Where(i => i.News).Select(i => i.Name).Take(4)));

		// A copy that others could have written.
		disk.Spots = _ => AutoSpot.Open;
		p.QaTurn(p.QaItem("sethc.exe", AutoWhere.Instead)!, false);
		if (t.Until(() => w.QaAsked.Contains("sethc.exe"), 1000))
		{
			w.QaAnswer("Switch off");
		}
		t.Until(() => !p.QaBusy && p.QaItem("sethc.exe", AutoWhere.Instead) is { On: false, Mine: true }, 3000);
		p.QaPutBack(p.QaItem("sethc.exe", AutoWhere.Instead)!);
		bool asked = t.Until(() => w.QaAsked.Contains("Debugger = cmd.exe"), 3000);
		t.Rest(40);
		_asked = t.Shot(w);
		w.QaAnswer("Put it there");
		t.Check("the window shows what such a copy would write, and does it after the answer", asked && t.Until(() => !p.QaBusy && p.QaItem("sethc.exe", AutoWhere.Instead) is { On: true, Mine: false }, 3000), w.QaAsked + " | " + w.QaFoot);
		w.Close();
		(AutoPage.QaHost, AutoPage.QaDisk) = (null, null);
	}

	private static System.Windows.Media.Imaging.BitmapSource? _asked;   // the question, for the sheet of pictures
}
