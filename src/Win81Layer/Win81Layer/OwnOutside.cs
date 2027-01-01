#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace Win81Layer;

// The launcher's own programs when it was not the launcher that was asked: "Edit" on a script or a registry file in a menu of
// Windows, a text that Windows would give to Notepad, the calculator key of a keyboard. Like for folders (FilesOnly) Windows asks
// a registered command which this running program answers; nothing is started for it. All of it stands in the registry of this
// one user and needs no administrator:
//   - In the kinds of files that name Notepad, and only there, ours is put before it. Those go when the launcher ends.
//   - For Windows' own page of default programs the launcher says what it can open, once the user asks for that page here: with a
//     new name in the list Windows asks again, for each kind of file, what is to open it. What does is chosen there, by the user;
//     that choice is protected and never written here. These names stay when the launcher ends, or a choice would be lost.
//
// A program that starts notepad.exe by its name is a matter of its own (OwnNotepad).
internal static class OwnOutside
{
	internal static readonly Guid Command = new Guid("2C7F0D5A-4E0B-4C0A-9B61-7D1E5A9C3F48");

	private const string Notes = "Software\\Win81Layer\\OwnOutside", Able = "Software\\AlchemyLauncher\\Capabilities", Prog = "AlchemyLauncher.";

	private static readonly (string Place, string Verb)[] Texts =
	{
		("regfile", "edit"), ("batfile", "edit"), ("cmdfile", "edit"), ("JSFile", "edit"), ("JSEFile", "edit"), ("VBSFile", "edit"), ("VBEFile", "edit"), ("WSFFile", "edit"),
		("txtfile", "open"), ("inifile", "open"), ("inffile", "open"), ("scriptletfile", "open"), ("SystemFileAssociations\\text", "open"), ("SystemFileAssociations\\text", "edit")
	};

	private static readonly object Gate = new object();

	private static uint _cookie;

	private static bool _alive;

	private static FilesOnly.Factory? _factory;   // (Windows holds it through its COM face only)

	internal static string? QaRoot;   // tests: another place in HKEY_CURRENT_USER instead of the real one

	private static string At(string path) => QaRoot == null ? path : QaRoot + "\\" + path;

	private static string Id => Command.ToString("B").ToUpperInvariant();

	internal static bool IsSet
	{
		get
		{
			using RegistryKey? a = Registry.CurrentUser.OpenSubKey(At(Able)), n = Registry.CurrentUser.OpenSubKey(At(Notes));
			return a != null || n != null;
		}
	}

	// ----- the switch

	private static (bool, bool, bool, bool, bool, bool, bool, bool)? _followed;

	// What the registry and the keys go by.
	private static (bool, bool, bool, bool, bool, bool, bool, bool) Now(AppSettings s) => (ElevatedToo.Ready, s.OwnOutside, s.OwnKinds, s.OwnCalc, s.OwnNotes != OwnUse.Off, s.OwnPhotos != OwnUse.Off, s.OwnPlayer != OwnUse.Off, s.OwnNotepad);

	// Upkeep of the shell: some seconds after the start, and when one of the switches has changed. Until then Windows' own open.
	internal static void Tick(bool safeMode)
	{
		if (!safeMode && Now(SettingsStore.FastSnapshot) != _followed)
		{
			Follow();
		}
	}

	// UI thread.
	internal static void Follow(Action? then = null)
	{
		if (SettingsStore.ReadOnlyDiagnostics || Application.Current is not App { IsRunningShell: true })
		{
			return;
		}
		AppSettings s = SettingsStore.FastSnapshot;
		_followed = Now(s);
		// (in Windows' list only where somebody has asked for it: not because a settings file of another PC says so)
		bool on = s.OwnOutside, texts = on && s.OwnNotes != OwnUse.Off && ElevatedToo.Ready, kinds = on && s.OwnKinds && (then != null || Told);
		Ear(on && s.OwnCalc, OwnNotepad.Wanted(s));
		if (kinds)
		{
			MakeSigns();
		}
		string exe = Environment.ProcessPath ?? "";
		ThreadPool.QueueUserWorkItem(delegate
		{
			try
			{
				if (!on)
				{
					Forget();
					return;
				}
				Serve();
				if (texts)
				{
					Write(exe);
				}
				else
				{
					Leave();
				}
				if (kinds && Tell(exe, s))
				{
					SHChangeNotify(0x08000000, 0, 0, 0);   // SHCNE_ASSOCCHANGED
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Own programs for other programs: " + ex.Message);
			}
			finally
			{
				if (then != null)
				{
					ShellLaunch.Run(then);
				}
			}
		});
	}

	// Who answers, and who is started for it when the launcher is not there.
	private static void Name(string exe)
	{
		using RegistryKey own = Registry.CurrentUser.CreateSubKey(At("Software\\Classes\\CLSID\\" + Id)), server = own.CreateSubKey("LocalServer32");
		if (server.GetValue("") as string != "\"" + exe + "\"")
		{
			own.SetValue("", Brand.Name + ", open a file");
			server.SetValue("", "\"" + exe + "\"");
		}
	}

	private static bool Told
	{
		get
		{
			using RegistryKey? able = Registry.CurrentUser.OpenSubKey(At(Able));
			return able != null;
		}
	}

	// ----- where Windows names Notepad

	internal static void Write(string exe)
	{
		lock (Gate)
		{
			Name(exe);
			using RegistryKey classes = Registry.CurrentUser.CreateSubKey(At("Software\\Classes"));
			using RegistryKey notes = Registry.CurrentUser.CreateSubKey(At(Notes));
			foreach ((string place, string verb) in Texts)
			{
				string shell = place + "\\shell", mine = shell + "\\" + verb;
				if (notes.GetValue(mine) != null)
				{
					continue;
				}
				using RegistryKey? theirs = Registry.LocalMachine.OpenSubKey("Software\\Classes\\" + mine), command = theirs?.OpenSubKey("command");
				if (theirs == null || command?.GetValue("") is not string line || !line.Contains("notepad.exe", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				using (RegistryKey? had = classes.OpenSubKey(mine))
				{
					if (had != null)
					{
						continue;   // the user, or a program of theirs, has one here already
					}
				}
				// (two in one place: the second finds what was made for the first)
				string? first = notes.GetValueNames().FirstOrDefault(n => n.StartsWith(shell + "\\", StringComparison.Ordinal));
				notes.SetValue(mine, first != null ? notes.GetValue(first)! : string.Concat(Steps(shell).Select(p => Has(classes, p) ? 'k' : '-')));
				using RegistryKey k = classes.CreateSubKey(mine);
				foreach (string name in theirs.GetValueNames())
				{
					k.SetValue(name, theirs.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)!, theirs.GetValueKind(name));   // (its words)
				}
				using RegistryKey c = k.CreateSubKey("command");
				c.SetValue("", command.GetValue("", null, RegistryValueOptions.DoNotExpandEnvironmentNames)!, command.GetValueKind(""));   // for who reads the line itself
				c.SetValue("DelegateExecute", Id);
			}
		}
	}

	// The names where Notepad was go; what the user may have chosen in Windows' settings stays.
	internal static void Leave()
	{
		lock (Gate)
		{
			using (RegistryKey? notes = Registry.CurrentUser.OpenSubKey(At(Notes)))
			using (RegistryKey? classes = Registry.CurrentUser.OpenSubKey(At("Software\\Classes"), writable: true))
			{
				if (notes == null || classes == null)
				{
					return;
				}
				foreach (string mine in notes.GetValueNames())
				{
					using (RegistryKey? c = classes.OpenSubKey(mine + "\\command"))
					{
						if (c?.GetValue("DelegateExecute") as string != Id)
						{
							continue;
						}
					}
					classes.DeleteSubKeyTree(mine, throwOnMissingSubKey: false);
					string was = notes.GetValue(mine) as string ?? "";
					string[] steps = Steps(mine[..mine.LastIndexOf('\\')]).ToArray();
					for (int i = steps.Length - 1; i >= 0; i--)
					{
						if (i < was.Length && was[i] == '-')
						{
							Drop(classes, steps[i]);
						}
					}
				}
			}
			Registry.CurrentUser.DeleteSubKeyTree(At(Notes), throwOnMissingSubKey: false);
			if (!Told)
			{
				Registry.CurrentUser.DeleteSubKeyTree(At("Software\\Classes\\CLSID\\" + Id), throwOnMissingSubKey: false);
			}
			using (RegistryKey? up = Registry.CurrentUser.OpenSubKey(At("Software\\Win81Layer")))
			{
				if (up is not { SubKeyCount: 0, ValueCount: 0 })
				{
					return;
				}
			}
			Registry.CurrentUser.DeleteSubKey(At("Software\\Win81Layer"), throwOnMissingSubKey: false);
		}
	}

	// "a\b\c": a, a\b, a\b\c
	private static IEnumerable<string> Steps(string path)
	{
		string[] p = path.Split('\\');
		return Enumerable.Range(1, p.Length).Select(n => string.Join('\\', p.Take(n)));
	}

	private static bool Has(RegistryKey root, string path)
	{
		using RegistryKey? k = root.OpenSubKey(path);
		return k != null;
	}

	// A key that was made here goes when nobody else has put anything into it.
	private static void Drop(RegistryKey root, string path)
	{
		using (RegistryKey? key = root.OpenSubKey(path))
		{
			if (key == null || key.SubKeyCount > 0 || key.ValueCount > 0)
			{
				return;
			}
		}
		root.DeleteSubKey(path, throwOnMissingSubKey: false);
	}

	// ----- Windows' page of default programs

	private static readonly (string App, string Name, Func<IEnumerable<string>> Kinds)[] Files =
	{
		("notes", "Text", () => new[] { ".txt", ".log", ".ini", ".inf", ".cfg", ".conf", ".md", ".json", ".xml", ".yaml", ".yml", ".toml", ".csv", ".tsv", ".srt", ".nfo", ".sql", ".css", ".cs", ".cpp", ".h", ".py" }),
		("photos", "Picture", () => PhotosWindow.Kinds),
		("play", "Film or music", () => PlayFacts.Films.Concat(PlayFacts.Songs))
	};

	private static bool Used(string app, AppSettings? s) => s == null || (app switch { "notes" => s.OwnNotes, "photos" => s.OwnPhotos, _ => s.OwnPlayer }) != OwnUse.Off;

	// True: something was new. A program that is switched off is not offered.
	internal static bool Tell(string exe, AppSettings? s = null)
	{
		string stamp = "4|" + string.Join(',', Files.Where(f => Used(f.App, s)).Select(f => f.App)) + "|" + exe;
		using RegistryKey able = Registry.CurrentUser.CreateSubKey(At(Able));
		if (able.GetValue("Said") as string == stamp)
		{
			return false;
		}
		Name(exe);
		able.SetValue("ApplicationName", Brand.Name);
		able.SetValue("ApplicationDescription", "Notes, Photos and Player of " + Brand.Name);
		able.SetValue("ApplicationIcon", "\"" + exe + "\",0");
		able.DeleteSubKeyTree("FileAssociations", throwOnMissingSubKey: false);
		using (RegistryKey kinds = able.CreateSubKey("FileAssociations"))
		{
			foreach ((string app, string name, Func<IEnumerable<string>> all) in Files)
			{
				if (!Used(app, s))
				{
					Registry.CurrentUser.DeleteSubKeyTree(At("Software\\Classes\\" + Prog + app), throwOnMissingSubKey: false);
					continue;
				}
				using (RegistryKey c = Registry.CurrentUser.CreateSubKey(At("Software\\Classes\\" + Prog + app)))
				{
					c.SetValue("", name);
					using (RegistryKey about = c.CreateSubKey("Application"))
					{
						about.SetValue("ApplicationName", Brand.Name);
						about.SetValue("ApplicationIcon", "\"" + exe + "\",0");
					}
					using (RegistryKey open = c.CreateSubKey("shell\\open\\command"))
					{
						open.SetValue("DelegateExecute", Id);
					}
					if (QaRoot == null && File.Exists(Sign(app)))
					{
						using RegistryKey icon = c.CreateSubKey("DefaultIcon");
						icon.SetValue("", Sign(app));
					}
				}
				foreach (string kind in all())
				{
					kinds.SetValue(kind, Prog + app);
				}
			}
		}
		using (RegistryKey list = Registry.CurrentUser.CreateSubKey(At("Software\\RegisteredApplications")))
		{
			list.SetValue(Brand.Name, Able);
		}
		able.SetValue("Said", stamp);
		return true;
	}

	// Everything as it was.
	internal static void Forget()
	{
		Leave();
		lock (Gate)
		{
			Stop();
			if (!Told)
			{
				return;
			}
			using (RegistryKey? list = Registry.CurrentUser.OpenSubKey(At("Software\\RegisteredApplications"), writable: true))
			{
				list?.DeleteValue(Brand.Name, throwOnMissingValue: false);
			}
			foreach ((string app, _, _) in Files)
			{
				Registry.CurrentUser.DeleteSubKeyTree(At("Software\\Classes\\" + Prog + app), throwOnMissingSubKey: false);
			}
			Registry.CurrentUser.DeleteSubKeyTree(At("Software\\Classes\\CLSID\\" + Id), throwOnMissingSubKey: false);
			Registry.CurrentUser.DeleteSubKeyTree(At("Software\\AlchemyLauncher"), throwOnMissingSubKey: false);
			if (QaRoot == null)
			{
				SHChangeNotify(0x08000000, 0, 0, 0);
			}
		}
	}

	private static string Sign(string app) => Path.Combine(AppsKept.Folder, "signs", app + ".ico");

	// The pictures for these kinds of files, drawn once.
	private static void MakeSigns()
	{
		foreach ((string app, _, _) in Files)
		{
			try
			{
				if (!File.Exists(Sign(app)))
				{
					Directory.CreateDirectory(Path.GetDirectoryName(Sign(app))!);
					File.WriteAllBytes(Sign(app), IcoFile.Of(size => AppArt.Of(app, size, StyleKind.Mac)));
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Sign of " + app + ": " + ex.Message);
			}
		}
	}

	// The user's click: now the launcher is in that list, and the page opens.
	internal static void ChooseInWindows()
	{
		HubSettings.Update(s => s.OwnKinds = true);
		Follow(delegate
		{
			Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=" + Uri.EscapeDataString(Brand.Name)) { UseShellExecute = true })?.Dispose();
		});
	}

	// ----- the answer to Windows

	internal static void Serve()
	{
		lock (Gate)
		{
			if (_cookie != 0)
			{
				return;
			}
			if (!_alive)
			{
				_alive = FilesOnly.CoIncrementMTAUsage(out _) >= 0;   // Windows' own threads bring the calls, never the one of the windows
			}
			_factory ??= new FilesOnly.Factory(Asked);
			Guid id = Command;
			Marshal.ThrowExceptionForHR(FilesOnly.CoRegisterClassObject(ref id, _factory, 4u, 1u, out _cookie));
		}
	}

	internal static void Stop()
	{
		lock (Gate)
		{
			if (_cookie != 0)
			{
				FilesOnly.CoRevokeClassObject(_cookie);
				_cookie = 0;
			}
		}
	}

	// Windows wants these files opened. On a thread of its own, and it waits for the end of this. Songs and films go to the player
	// together, a picture brings those beside it along, and more texts at once than one can look through stay closed.
	private static void Asked(List<string> files)
	{
		const int MostTexts = 40;
		long t0 = Stopwatch.GetTimestamp();
		AppSettings? s = FilesOnly.Native != null ? null : SettingsStore.FastSnapshot;
		Dictionary<string, List<string>> ours = new Dictionary<string, List<string>>();
		foreach (string file in files.Where(Path.IsPathFullyQualified))
		{
			if (s == null || Wish(file, s) is not string app)
			{
				OpenNative(file);
			}
			else
			{
				(ours.TryGetValue(app, out List<string>? list) ? list : ours[app] = new List<string>()).Add(file);
			}
		}
		if (FilesOnly.Native != null)
		{
			FilesOnly.Native.Set();
			return;
		}
		foreach ((string app, List<string> list) in ours)
		{
			Application.Current.Dispatcher.BeginInvoke((Action)delegate
			{
				switch (app)
				{
				case "play":
					PlayWindow.Open(list.ToArray());
					break;
				case "photos":
					PhotosWindow.Open(list[0]);
					break;
				default:
					foreach (string text in list.Take(MostTexts))
					{
						NotesWindow.Open(text);
					}
					break;
				}
			});
		}
		Logger.Log($"Own programs: {files.Count} opened from outside, answered in {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0.0} ms" + (ours.TryGetValue("notes", out List<string>? texts) && texts.Count > MostTexts ? $", {texts.Count - MostTexts} texts left closed" : ""));
	}

	// Which of ours opens it. Null: that one is switched off.
	internal static string? Wish(string file, AppSettings s)
	{
		string app = Files.Skip(1).FirstOrDefault(f => f.Kinds().Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)).App ?? "notes";
		return Used(app, s) ? app : null;
	}

	// A text in Windows' Notepad, a picture or a film in the first program of the PC that is not ours. Without one Windows asks.
	private static void OpenNative(string file)
	{
		bool text = !Files[1].Kinds().Concat(Files[2].Kinds()).Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);
		if (!text && OpenWithMenu.OpenWithAnother(file))
		{
			return;
		}
		ProcessStartInfo p = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, text ? "notepad.exe" : "OpenWith.exe")) { UseShellExecute = false };
		p.ArgumentList.Add(file);
		p.Environment["ALCHEMY_OPEN"] = "1";   // (this one is meant to be Windows' own)
		Process.Start(p)?.Dispose();
	}

	// ----- a window that is never seen: the calculator key, and a file that was meant for Notepad

	private static HwndSource? _ear;

	private static bool _key, _notepad;

	private static void Ear(bool key, bool notepad)
	{
		if (key == _key && notepad == _notepad)
		{
			return;
		}
		_ear?.Dispose();   // (the key is free again with its window)
		_ear = null;
		(_key, _notepad) = (key, notepad);
		if (!key && !notepad)
		{
			return;
		}
		_ear = new HwndSource(new HwndSourceParameters(notepad ? OwnNotepad.Title : "AlchemyLauncher.Keys") { ParentWindow = new nint(-3), WindowStyle = 0 });   // HWND_MESSAGE
		_ear.AddHook(delegate(nint h, int message, nint w, nint l, ref bool handled)
		{
			if (message == 0x312)   // WM_HOTKEY
			{
				handled = true;
				CalcWindow.Open();
			}
			else if (message == 0x4A && _notepad)   // WM_COPYDATA
			{
				handled = true;
				try
				{
					return OwnNotepad.Heard(w, l);
				}
				catch (Exception ex)
				{
					Logger.Log("In the place of Notepad: " + ex.Message);
				}
			}
			return 0;
		});
		if (key && !RegisterHotKey(_ear.Handle, 1, 0x4000, 0xB7))   // MOD_NOREPEAT, VK_LAUNCH_APP2
		{
			Logger.Log("The calculator key belongs to another program");
		}
		if (notepad)
		{
			ChangeWindowMessageFilterEx(_ear.Handle, 0x4A, 1, 0);   // (the launcher has administrator rights, who asks may have fewer)
			ThreadPool.QueueUserWorkItem(delegate { try { OwnNotepad.Renew(); } catch (Exception ex) { Logger.Log("In the place of Notepad: " + ex.Message); } });
		}
	}

	[DllImport("user32.dll")]
	private static extern bool ChangeWindowMessageFilterEx(nint window, uint message, uint action, nint status);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

	[DllImport("shell32.dll")]
	private static extern void SHChangeNotify(int what, uint flags, nint a, nint b);
}
