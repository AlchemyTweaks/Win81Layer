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

	internal static void Run(AppsDiagnostics.Test t)
	{
		Registry.CurrentUser.DeleteSubKeyTree(Root, throwOnMissingSubKey: false);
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
		t.Check("a program that is switched off is not used", OwnOutside.Wish(@"C:\a.mp4", s) == null && OwnOutside.Wish(@"C:\a.JPG", s) != null && OwnOutside.Wish(@"C:\a.reg", s) != null);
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
