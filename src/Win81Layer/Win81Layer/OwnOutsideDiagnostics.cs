#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Win81Layer;

// --appstest <folder> outside: the launcher's programs when Windows or another program asks. In a place of the registry made for
// the test and taken away again; the real one is only read, and nothing is opened.
internal static class OwnOutsideDiagnostics
{
	private const string Root = @"Software\AlchemyLauncherTest", Classes = Root + @"\Software\Classes";

	// Notes in the place of Notepad: the entry, its way back, what a line of Notepad means, and handing a file over.
	private static void Notepad(AppsDiagnostics.Test t)
	{
		const string place = Root + @"\Options", key = place + @"\notepad.exe", exe = @"C:\P\AlchemyLauncher.exe";
		string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
		OwnNotepad.QaRoot = place;
		try
		{
			void As11()
			{
				using RegistryKey k = Registry.CurrentUser.CreateSubKey(key);
				k.SetValue("UseFilter", 1);
				int n = 0;
				foreach (string p in new[] { @"\System32\notepad.exe", @"\SysWOW64\notepad.exe", @"\notepad.exe" })
				{
					using RegistryKey f = k.CreateSubKey(n++.ToString());
					f.SetValue("AppExecutionAliasRedirect", 1);
					f.SetValue("AppExecutionAliasRedirectPackages", "*");
					f.SetValue("FilterFullPath", windows + p);
				}
			}
			As11();
			string before = Dump(place);
			t.Check("notepad: nobody at first", OwnNotepad.Stands() == null && !OwnNotepad.IsSet);
			t.Check("notepad: written", OwnNotepad.Write(exe) && OwnNotepad.IsSet);
			string on = Dump(place);
			t.Note(on);
			t.Check("notepad: both of the system folders, never the one in the Windows folder", (Value(key + @"\0", "Debugger") as string)?.StartsWith("\"" + exe + "\" ") == true && Value(key + @"\1", "Debugger") != null && Value(key + @"\2", "Debugger") == null && Value(key + @"\2", "AppExecutionAliasRedirect") is 1 && Value(key + @"\0", "AppExecutionAliasRedirect") is 0);
			OwnNotepad.Write(exe);
			t.Check("notepad: a second time changes nothing", Dump(place) == on);
			OwnNotepad.Write(@"D:\Q\AlchemyLauncher.exe");
			t.Check("notepad: from another folder", (Value(key + @"\0", "Debugger") as string)?.Contains(@"D:\Q\") == true);
			OwnNotepad.Remove();
			t.Check("notepad: as Windows 11 has it again", Dump(place) == before, Dump(place));
			Registry.CurrentUser.DeleteSubKeyTree(key);
			string none = Dump(place);
			OwnNotepad.Write(exe);
			t.Check("notepad: also where Windows has no entry", OwnNotepad.IsSet);
			OwnNotepad.Remove();
			t.Check("notepad: and none is left", Dump(place) == none, Dump(place));
			using (RegistryKey k = Registry.CurrentUser.CreateSubKey(key))
			{
				k.SetValue("Debugger", "\"C:\\Editor\\other.exe\" -z");
			}
			string other = Dump(place);
			t.Check("notepad: another editor there stays", !OwnNotepad.Write(exe) && !OwnNotepad.IsSet && Dump(place) == other);
			OwnNotepad.Remove();
			t.Check("notepad: and is not taken away", Dump(place) == other);
			Registry.CurrentUser.DeleteSubKeyTree(key);
			As11();
			OwnNotepad.Write(exe);
			using (RegistryKey k = Registry.CurrentUser.CreateSubKey(key))
			{
				k.SetValue("Debugger", "\"C:\\Editor\\other.exe\" -z");
			}
			t.Check("notepad: ours is still seen below another editor's", OwnNotepad.IsSet && !OwnNotepad.Write(exe));
			OwnNotepad.Remove();
			t.Check("notepad: and only ours goes", !OwnNotepad.IsSet && Value(key, "Debugger") is string left && left.Contains("other.exe") && Value(key + @"\0", "Debugger") == null && Value(key + @"\0", "AppExecutionAliasRedirect") is 1, Dump(place));
			// the folder of the launcher, which the other accounts of this PC have to be able to read
			string home = Path.Combine(t.Out, "launcher");
			Directory.CreateDirectory(home);
			File.WriteAllText(Path.Combine(home, "x.dll"), "x");
			System.Security.AccessControl.DirectorySecurity only = new System.Security.AccessControl.DirectorySecurity();
			only.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
			only.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User!, System.Security.AccessControl.FileSystemRights.FullControl, System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit, System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
			new DirectoryInfo(home).SetAccessControl(only);
			string Rights(string at) => (Directory.Exists(at) ? (System.Security.AccessControl.FileSystemSecurity)new DirectoryInfo(at).GetAccessControl() : new FileInfo(at).GetAccessControl()).GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access);
			string mine = Rights(home), inside = Rights(Path.Combine(home, "x.dll"));
			Registry.CurrentUser.DeleteSubKeyTree(key);
			As11();
			bool closed = !OwnNotepad.Open(home), written = OwnNotepad.Write(Path.Combine(home, "AlchemyLauncher.exe"));
			t.Check("notepad: the others may read the launcher's folder", closed && written && OwnNotepad.Open(home) && Rights(Path.Combine(home, "x.dll")).Contains(";BU)"), Rights(Path.Combine(home, "x.dll")));
			OwnNotepad.Remove();
			t.Check("notepad: and no longer", Rights(home) == mine && Rights(Path.Combine(home, "x.dll")) == inside && Dump(place) == before, Rights(home) + " " + Dump(place));
		}
		finally
		{
			OwnNotepad.QaRoot = null;
		}
		string file = Path.Combine(t.Out, "a b.txt"), bare = Path.Combine(t.Out, "plain");
		File.WriteAllText(file, "x");
		File.WriteAllText(bare + ".txt", "x");
		t.Check("line: what stands behind the program", OwnNotepad.Behind("\"C:\\Windows\\System32\\notepad.exe\"  \"a b.txt\" ") == "\"a b.txt\"" && OwnNotepad.Behind("notepad.exe a b.txt") == "a b.txt" && OwnNotepad.Behind("notepad.exe") == "" && OwnNotepad.Behind("\"C:\\x\\notepad.exe\"") == "");
		t.Check("line: with quotes, without, beside, and without its ending", OwnNotepad.Read("\"" + file + "\"", @"C:\") == file && OwnNotepad.Read(file, @"C:\") == file && OwnNotepad.Read("a b.txt", t.Out) == file && OwnNotepad.Read("plain", t.Out) == bare + ".txt" && OwnNotepad.Read("", @"C:\") == "");
		t.Check("line: printing, a new file and nonsense are for Windows' own", OwnNotepad.Read("/p \"" + file + "\"", @"C:\") == null && OwnNotepad.Read("nothing here.txt", t.Out) == null && OwnNotepad.Read("\"" + file + "\" more", @"C:\") == null && OwnNotepad.Read("a|b", t.Out) == null);
		AppSettings s = new AppSettings { OwnNotes = OwnUse.Instead, OwnNotepad = true };
		int asked = 0;
		t.Check("wish: switched on, off, and a name that is no place", OwnNotepad.Wish(file, "1", s, _ => asked++) == 2 && OwnNotepad.Wish("", "1", s, _ => asked++) == 1 && OwnNotepad.Wish("a.txt", "1", s, _ => asked++) == 0 && OwnNotepad.Wish(file, "1", new AppSettings { OwnNotes = OwnUse.Off, OwnNotepad = true }, _ => asked++) == 0 && OwnNotepad.Wish(file, "1", new AppSettings { OwnNotes = OwnUse.Instead }, _ => asked++) == 0 && asked == 2);
	}

	internal static void Run(AppsDiagnostics.Test t)
	{
		Registry.CurrentUser.DeleteSubKeyTree(Root, throwOnMissingSubKey: false);
		try
		{
			Notepad(t);
		}
		finally
		{
			Registry.CurrentUser.DeleteSubKeyTree(Root, throwOnMissingSubKey: false);
		}
		OwnOutside.QaRoot = Root;
		try
		{
			// what may be there already: an empty key, a key with a value, an "Edit" of the user's own, another program's registration
			Registry.CurrentUser.CreateSubKey(Classes + @"\cmdfile\shell").Dispose();
			using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Classes + @"\batfile"))
			{
				k.SetValue("EditFlags", 1);
			}
			using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Classes + @"\VBSFile\shell\edit\command"))
			{
				k.SetValue("", "\"C:\\Editor\\other.exe\" \"%1\"");
			}
			using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Root + @"\Software\RegisteredApplications"))
			{
				k.SetValue("Another", "Software\\Another");
			}
			string before = Dump(Root);
			t.Check("nothing is set at first", !OwnOutside.IsSet);
			OwnOutside.Write(@"C:\P\AlchemyLauncher.exe");
			t.Check("without the list of Windows: no kind of file is claimed", OwnOutside.IsSet && !Dump(Root).Contains("AlchemyLauncher.notes") && Registry.CurrentUser.OpenSubKey(Root + @"\Software\AlchemyLauncher") == null);
			OwnOutside.Leave();
			t.Check("and nothing stays when the launcher ends", Dump(Root).Replace("[\\Software\\Classes\\CLSID]\n", "") == before);
			t.Check("said once", OwnOutside.Tell(@"C:\P\AlchemyLauncher.exe"));
			OwnOutside.Write(@"C:\P\AlchemyLauncher.exe");
			string on = Dump(Root);
			t.Note(on);
			t.Check("set", OwnOutside.IsSet);
			string? reg = Value(Classes + @"\regfile\shell\edit\command", "DelegateExecute") as string;
			t.Check("registry files and scripts: ours first", reg != null && Value(Classes + @"\batfile\shell\edit\command", "DelegateExecute") as string == reg && Value(Classes + @"\cmdfile\shell\edit\command", "DelegateExecute") as string == reg);
			t.Check("the line of Windows is kept for who reads it", (Value(Classes + @"\regfile\shell\edit\command", "") as string)?.Contains("notepad.exe", StringComparison.OrdinalIgnoreCase) == true);
			t.Check("opening a registry file or a script is never touched", Value(Classes + @"\regfile\shell\open\command", "DelegateExecute") == null && Registry.CurrentUser.OpenSubKey(Classes + @"\regfile\shell\open") == null && Registry.CurrentUser.OpenSubKey(Classes + @"\batfile\shell\open") == null);
			t.Check("the user's own \"Edit\" stays", Value(Classes + @"\VBSFile\shell\edit\command", "DelegateExecute") == null && (Value(Classes + @"\VBSFile\shell\edit\command", "") as string)?.Contains("other.exe") == true);
			t.Check("who answers is named", Value(Classes + @"\CLSID\" + reg + @"\LocalServer32", "") as string == "\"C:\\P\\AlchemyLauncher.exe\"");
			bool again = OwnOutside.Tell(@"C:\P\AlchemyLauncher.exe");
			OwnOutside.Write(@"C:\P\AlchemyLauncher.exe");
			t.Check("a second time changes nothing", !again && Dump(Root) == on);
			AppSettings less = new AppSettings { OwnNotes = OwnUse.Instead, OwnPhotos = OwnUse.Instead, OwnPlayer = OwnUse.Off };
			t.Check("the player is switched off: it is not offered any more", OwnOutside.Tell(@"C:\P\AlchemyLauncher.exe", less) && !Dump(Root).Contains("AlchemyLauncher.play") && Dump(Root).Contains("AlchemyLauncher.photos") && !OwnOutside.Tell(@"C:\P\AlchemyLauncher.exe", less));
			t.Check("and on again: as before", OwnOutside.Tell(@"C:\P\AlchemyLauncher.exe") && Dump(Root) == on);
			using (RegistryKey? kinds = Registry.CurrentUser.OpenSubKey(Root + @"\Software\AlchemyLauncher\Capabilities\FileAssociations"))
			{
				string Of(string kind) => kinds?.GetValue(kind) as string ?? "";
				t.Check("kinds of files for Windows' settings", Of(".txt") == "AlchemyLauncher.notes" && Of(".jpg") == "AlchemyLauncher.photos" && Of(".mp4") == "AlchemyLauncher.play" && new[] { ".exe", ".bat", ".cmd", ".reg", ".ps1", ".vbs", ".js", ".lnk" }.All(k => Of(k) == ""), $"{kinds?.ValueCount} kinds");
				t.Check("each has its command", kinds!.GetValueNames().All(k => Value(Classes + "\\" + Of(k) + @"\shell\open\command", "DelegateExecute") as string == reg));
			}
			OwnOutside.Leave();
			t.Check("the launcher ends: Notepad is back, the choice in Windows' settings stays", Registry.CurrentUser.OpenSubKey(Classes + @"\regfile") == null && Registry.CurrentUser.OpenSubKey(Classes + @"\cmdfile\shell\edit") == null && Value(Classes + @"\AlchemyLauncher.notes\shell\open\command", "DelegateExecute") as string == reg);
			OwnOutside.Write(@"C:\P\AlchemyLauncher.exe");
			t.Check("and ours again with the next start", Dump(Root) == on);
			OwnOutside.Forget();
			string after = Dump(Root);
			// (the key of all CLSIDs is there in every real registry)
			t.Check("switched off: exactly as it was", after.Replace("[\\Software\\Classes\\CLSID]\n", "") == before, after == before ? "" : after);
			t.Check("not set any more", !OwnOutside.IsSet);
		}
		finally
		{
			OwnOutside.QaRoot = null;
			Registry.CurrentUser.DeleteSubKeyTree(Root, throwOnMissingSubKey: false);
		}

		// which of ours opens what
		AppSettings s = new AppSettings { OwnNotes = OwnUse.Instead, OwnPhotos = OwnUse.Instead, OwnPlayer = OwnUse.Off };
		t.Check("a program that is switched off is not used", OwnOutside.Wish(@"C:\a.mp4", s) == null && OwnOutside.Wish(@"C:\a.JPG", s) == "photos" && OwnOutside.Wish(@"C:\a.reg", s) == "notes");
		s.OwnNotes = OwnUse.Off;
		t.Check("texts in Windows' Notepad, if that was chosen", OwnOutside.Wish(@"C:\a.reg", s) == null && OwnOutside.Wish(@"C:\a.txt", s) == null);

		foreach (string app in new[] { "notes", "photos", "play" })
		{
			string icon = Path.Combine(t.Out, app + ".ico");
			File.WriteAllBytes(icon, IcoFile.Of(size => AppArt.Of(app, size, StyleKind.Mac)));
			using FileStream i = File.OpenRead(icon);
			BitmapDecoder d = BitmapDecoder.Create(i, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
			t.Check("an icon with every size: " + app, IcoFile.Sizes.All(z => d.Frames.Any(f => f.PixelWidth == z)), new FileInfo(icon).Length / 1024 + " KB");
		}
	}

	private static object? Value(string key, string name)
	{
		using RegistryKey? k = Registry.CurrentUser.OpenSubKey(key);
		return k?.GetValue(name);
	}

	private static string Dump(string key)
	{
		using RegistryKey? k = Registry.CurrentUser.OpenSubKey(key);
		if (k == null)
		{
			return "";
		}
		List<string> all = new List<string>();
		void Walk(RegistryKey at, string name)
		{
			all.Add("[" + name + "]\n");
			all.AddRange(at.GetValueNames().OrderBy(n => n, StringComparer.Ordinal).Select(n => n + " = " + at.GetValueKind(n) + " " + at.GetValue(n) + "\n"));
			foreach (string n in at.GetSubKeyNames().OrderBy(n => n, StringComparer.Ordinal))
			{
				using RegistryKey sub = at.OpenSubKey(n)!;
				Walk(sub, name + "\\" + n);
			}
		}
		Walk(k, "");
		return string.Concat(all);
	}
}
