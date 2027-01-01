#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;

namespace Win81Layer;

internal static class RunDiagnostics
{
	internal static void Run(AppsDiagnostics.Test t)
	{
		string real = RunPast.Key, mine = @"Software\Win81Layer-RunTest-" + Guid.NewGuid().ToString("N")[..8];
		RunPast.Key = mine;
		string folder = Path.Combine(t.Out, "a folder with spaces");
		Directory.CreateDirectory(folder);
		string note = Path.Combine(folder, "my note.txt");
		File.WriteAllText(note, "x");
		try
		{
			Means(t, folder, note);
			Past(t);
			Offers(t, folder);
			Window(t);
			t.Pictures((kind, glass) => new RunWindow(kind, glass), w =>
			{
				RunWindow r = (RunWindow)w;
				r.QaType("re");
				t.Until(() => r.QaOffers.Contains("regedit") && r.QaPictures);
				t.Rest(150);
			});
			About(t);
			Asked(t);
			InPlace(t);
			WayOut(t);
			Pictures(t);
			Collection(t);
		}
		finally
		{
			RunPast.Key = real;
			Registry.CurrentUser.DeleteSubKeyTree(mine, throwOnMissingSubKey: false);
		}
	}

	// The rescue page: every choice can be read, hit and heard on any screen; nothing of it is done here.
	private static void WayOut(AppsDiagnostics.Test t)
	{
		System.Drawing.Size[] screens = { new(1920, 1080), new(1024, 768), new(3840, 2160), new(1080, 1920), new(800, 600) };
		bool all = true;
		foreach (System.Drawing.Size s in screens)
		{
			using System.Drawing.Bitmap b = Rescue.Page(s, 1, '6', "Press 6 once more: Restart the PC. What is not saved is lost. Esc: no.", s.Width == 1024 ? 18 : 0, true, false);
			b.Save(Path.Combine(t.Out, $"rescue-{s.Width}x{s.Height}.png"));
			int[] hit = Enumerable.Range(0, s.Height).Select(y => Rescue.At(s, s.Width / 2, y)).Where(i => i >= 0).ToArray();
			all &= hit.Distinct().Count() == Rescue.Choices.Length && hit.GroupBy(i => i).All(g => g.Count() >= 40) && Rescue.At(s, 2, s.Height / 2) == -1;
		}
		t.Check("Every way out can be hit on every screen", all);
		t.Check("Every way out has its number and is heard", Rescue.Choices.Select((c, i) => c.Key == '1' + i && Rescue.Greeting().Contains("Press " + c.Key + ": " + c.Name) && c.Said.Length > 8).All(x => x));
		t.Check("What closes programs asks twice", Rescue.Choices.Where(c => c.Sure).Select(c => c.Key).SequenceEqual(new[] { '6', '7' }));
		byte[] black = new byte[400], light = new byte[400];
		light[201] = 60;
		t.Check("Black is told from almost black", BlackScreen.IsBlack(black) && !BlackScreen.IsBlack(light) && !BlackScreen.IsBlack(Array.Empty<byte>()));
		t.Check("It comes by itself once, and not when nobody is there", BlackScreen.Allowed(0, long.MinValue, false, 0) && !BlackScreen.Allowed(60000, 0, true, 0) && BlackScreen.Allowed(3700000, 0, true, 0) && !BlackScreen.Allowed(0, long.MinValue, false, 200000) && BlackScreen.Allowed(0, long.MinValue, true, 200000));
		long t0 = Stopwatch.GetTimestamp();
		byte[] now = BlackScreen.Sample(System.Windows.Forms.Screen.PrimaryScreen!.Bounds);
		t.Check("The look at the picture", now.Length == 48 * 27 * 4, $"{Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms, black: {BlackScreen.IsBlack(now)}");
		t.Check("The state of Windows recovery", PcSettingsWindow.RecoveryState() is null or "Ready" or "Off", PcSettingsWindow.RecoveryState() ?? "not known");
	}

	// The launcher's own desktop pictures: all on one sheet, one of them at full size.
	private static void Pictures(AppsDiagnostics.Test t)
	{
		const int w = 480, h = 270;
		System.Windows.Media.DrawingVisual sheet = new System.Windows.Media.DrawingVisual();
		using (System.Windows.Media.DrawingContext dc = sheet.RenderOpen())
		{
			for (int i = 0; i < OwnArt.All.Length; i++)
			{
				dc.DrawImage(OwnArt.Picture(OwnArt.All[i], w, h), new Rect(i % 3 * (w + 6), i / 3 * (h + 6), w, h));
			}
		}
		void Keep(System.Windows.Media.Imaging.BitmapSource b, string name)
		{
			System.Windows.Media.Imaging.PngBitmapEncoder png = new System.Windows.Media.Imaging.PngBitmapEncoder();
			png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b));
			using FileStream to = File.Create(Path.Combine(t.Out, name));
			png.Save(to);
		}
		System.Windows.Media.Imaging.RenderTargetBitmap all = new System.Windows.Media.Imaging.RenderTargetBitmap(3 * (w + 6) - 6, (OwnArt.All.Length + 2) / 3 * (h + 6) - 6, 96.0, 96.0, System.Windows.Media.PixelFormats.Pbgra32);
		all.Render(sheet);
		Keep(all, "own-pictures.png");
		List<string> slow = new List<string>();
		double worst = 0.0;
		foreach (OwnArt.Art a in OwnArt.All)
		{
			long t0 = Stopwatch.GetTimestamp();
			byte[] px = OwnArt.Pixels(a, 1920, 1080);
			double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
			worst = Math.Max(worst, ms);
			double sum = 0.0;
			for (int i = 0; i < px.Length; i += 404)
			{
				sum += 0.11 * px[i] + 0.59 * px[i + 1] + 0.3 * px[i + 2];
			}
			double mean = sum / (px.Length / 404);
			if (ms > 3000.0 || (a.Dark ? mean > 120.0 : mean < 120.0))
			{
				slow.Add($"{a.Id}: {ms:0} ms, mean light {mean:0}");
			}
			if (Environment.GetEnvironmentVariable("WIN81LAYER_FULLART") == "1")
			{
				Keep(OwnArt.Picture(a, 1920, 1080), "art-" + a.Id + ".png");
			}
		}
		t.Check("The launcher's own desktop pictures", slow.Count == 0 && OwnArt.All.Select(a => a.Id).Distinct().Count() == OwnArt.All.Length, slow.Count == 0 ? $"{OwnArt.All.Length} pictures, the slowest {worst:0} ms at 1920 x 1080" : string.Join("; ", slow));
		t.Check("None is set by itself", OwnArt.IsOurs(Path.Combine(OwnArt.Folder, "ember-1x1.png")) && !OwnArt.IsOurs(@"C:\Pictures\mine.png") && !OwnArt.IsOurs(null));
	}

	// The collection in C:\Windows\Web: what its list may name, the order for a style, and the page that shows it (with the real
	// pictures when WIN81LAYER_WEB names their folder).
	private static void Collection(AppsDiagnostics.Test t)
	{
		string dir = Path.Combine(t.Out, "web");
		Directory.CreateDirectory(dir);
		void Save(string name, OwnArt.Art art)
		{
			System.Windows.Media.Imaging.JpegBitmapEncoder jpg = new System.Windows.Media.Imaging.JpegBitmapEncoder { QualityLevel = 80 };
			jpg.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(OwnArt.Picture(art, 480, 270)));
			using FileStream to = File.Create(Path.Combine(dir, name));
			jpg.Save(to);
		}
		Save("one.jpg", OwnArt.All[0]);
		Save("two.jpg", OwnArt.All[2]);
		File.WriteAllText(Path.Combine(dir, "pictures.json"), """
			[{"file":"one.jpg","name":"One","group":"Shapes","styles":["Mac","Windows11"],"dark":true},
			 {"file":"two.jpg","name":"Two","group":"no such group","styles":["Mac"],"dark":false},
			 {"file":"..\\web\\one.jpg","name":"Out of the folder","group":"City","styles":["Mac"],"dark":true},
			 {"file":"missing.jpg","name":"Missing","group":"City","styles":["Mac"],"dark":true},
			 {"file":"two.jpg","name":"","group":"City","styles":["Mac"],"dark":true}]
			""");
		try
		{
			WebPictures.FolderForTest = dir;
			WebPictures.Item[] all = WebPictures.All();
			string day = string.Join(",", WebPictures.For(all, StyleKind.Mac, dark: false).Select(i => i.Name)), night = string.Join(",", WebPictures.For(all, StyleKind.Mac, dark: true).Select(i => i.Name)), eleven = string.Join(",", WebPictures.For(all, StyleKind.Windows11, dark: false).Select(i => i.Name));
			t.Check("The collection: only files of its own folder", all.Length == 2 && all[1].Group == WebPictures.Groups[^1], string.Join(", ", all.Select(i => i.Name + " in " + i.Group)));
			t.Check("The collection: the style's own first, light by day", day == "Two,One" && night == "One,Two" && eleven == "One", $"{day} / {night} / {eleven}");
			t.Check("The collection is ours", OwnArt.IsOurs(all[0].Path) && !OwnArt.IsMade(all[0].Path) && !OwnArt.IsOurs(@"C:\Windows\Web\Wallpaper\Windows\img0.jpg"));
			OwnArtDiagnostics.Run(t, all.Select(i => i.Path).ToArray());
			File.WriteAllText(Path.Combine(dir, "pictures.json"), "{ not a list");
			t.Check("The collection: a broken list shows none", WebPictures.All().Length == 0);
			if (Environment.GetEnvironmentVariable("WIN81LAYER_WEB") is { Length: > 0 } real)
			{
				WebPictures.FolderForTest = real;
				PcSettingsWindow hub = new PcSettingsWindow(null!) { Left = -6000.0, Top = -6000.0, ShowActivated = false, ShowInTaskbar = false };
				hub.QaRender(Path.Combine(t.Out, "collection.png"), "appearance/pictures", 1100.0, 1900.0);
				t.Check("The collection: the page", File.Exists(Path.Combine(t.Out, "collection.png")), WebPictures.All().Length + " pictures");
			}
		}
		finally
		{
			WebPictures.FolderForTest = null;
		}
	}

	// Which of the launcher's own programs opens what.
	private static void InPlace(AppsDiagnostics.Test t)
	{
		const string store = "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App\n", old = "C:\\Windows\\system32\\notepad.exe\n", code = "C:\\Apps\\VS Code\\Code.exe\n", plus = "C:\\Program Files\\Notepad++\\notepad++.exe\n";
		AppSettings s = new AppSettings();
		string? By(string path, string with) => OwnApps.ForFile(path, _ => with, s)?.Id;
		t.Check("A text that Windows' notepad would open", By("C:\\a\\b.txt", store) == "notes" && By("C:\\a\\b.txt", old) == "notes" && By("C:\\a\\b.strange", old) == "notes");
		t.Check("One that nothing opens", By("C:\\a\\b.cs", "") == "notes" && By("C:\\a\\b.strange", "") == null);
		t.Check("A chosen editor keeps its files", By("C:\\a\\b.json", code) == null && By("C:\\a\\b.txt", plus) == null);
		t.Check("What does something is never only shown", new[] { "a.bat", "a.reg", "a.ps1", "a.lnk", "a.exe", "a.html", "a" }.All(n => By("C:\\a\\" + n, old) == null && By("C:\\a\\" + n, "") == null));
		const string viewer = "C:\\Windows\\System32\\rundll32.exe \"C:\\Program Files\\Windows Photo Viewer\\PhotoViewer.dll\", ImageView_Fullscreen %1", vlc = "C:\\Program Files\\VideoLAN\\VLC\\vlc.exe";
		t.Check("Registry and policies", OwnApps.ByName("regedit")?.Id == "reg" && OwnApps.ByName("C:\\Windows\\regedit.exe")?.Id == "reg" && OwnApps.ByName("gpedit.msc")?.Id == "pol" && OwnApps.ByName("C:\\Windows\\System32\\gpedit.msc")?.Id == "pol" && OwnApps.ByName("services.msc")?.Id == "svc" && OwnApps.ByName("taskschd.msc")?.Id == "tsk" && OwnApps.ByName("diskmgmt.msc") == null && !new AppSettings().OwnAdvanced);
		t.Check("Pictures and films", By("C:\\a\\b.JPG", viewer) == "photos" && By("C:\\a\\b.png", "Microsoft.Windows.Photos_8wekyb3d8bbwe!App") == "photos" && By("C:\\a\\b.png", "") == "photos" && By("C:\\a\\b.mp4", vlc) == null && By("C:\\a\\b.mp4", "Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic") == "play");
		s.OwnPlayer = OwnUse.Always;
		t.Check("A chosen player gives way only when that is said", By("C:\\a\\b.mp4", vlc) == "play");
		s.OwnNotes = OwnUse.Always;
		t.Check("For every file it can show", By("C:\\a\\b.json", code) == "notes" && By("C:\\a\\b.ps1", code) == null);
		s.OwnNotes = OwnUse.Off;
		t.Check("Never", By("C:\\a\\b.txt", store) == null);
		t.Check("Programs by their names", OwnApps.ByName("notepad")?.Id == "notes" && OwnApps.ByName("C:\\Windows\\System32\\notepad.exe")?.Id == "notes" && OwnApps.ByName("shell:AppsFolder\\Microsoft.WindowsNotepad_8wekyb3d8bbwe!App")?.Id == "notes"
			&& OwnApps.ByName("shell:AppsFolder\\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App")?.Id == "calc" && OwnApps.ByName("C:\\Program Files\\Notepad++\\notepad++.exe") == null && OwnApps.ByName("C:\\tools\\notepad.exe") == null);
		t.Check("The Control Panel by its names", new[] { "control", "control.exe", "C:\\Windows\\System32\\control.exe", "shell:AppsFolder\\Microsoft.Windows.ControlPanel", "shell:::{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}" }.All(OwnWindows.IsControlPanel) && !OwnWindows.IsControlPanel("C:\\tools\\control.exe") && !OwnWindows.IsControlPanel("mmsys.cpl"));
		string real = OwnApps.Handler(".txt");
		t.Check("What Windows opens a text with is known", real.Length > 0, real.Trim().Replace("\n", " | "));
		System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
		for (int i = 0; i < 20; i++)
		{
			OwnApps.Handler(".png");
		}
		t.Note($"asking Windows for it: {watch.Elapsed.TotalMilliseconds / 20.0:0.00} ms");
		foreach (string kind in new[] { ".png", ".mp4", ".mp3", ".json", ".cs" })
		{
			t.Note(kind + ": " + OwnApps.Handler(kind).Trim().Replace("\n", " | "));
		}
	}

	// The questions and messages of the launcher.
	private static void Asked(AppsDiagnostics.Test t)
	{
		AskWindow w = t.Show(new AskWindow("Rename", "", "OK", "Cancel", "New name", "holiday.jpg", 7));
		t.Check("A name to type", w.Typed == "holiday.jpg" && System.Windows.Automation.AutomationProperties.GetName(w.QaMain) == "OK");
		w.QaType("summer.jpg");
		ShellTheme.ForceForTest(false);   // the light changes while it is open
		t.Rest(200);
		t.Check("What was typed stays when the light changes", w.Typed == "summer.jpg");
		ShellTheme.ForceForTest(true);
		t.Rest(100);
		w.QaPress(true);
		t.Check("The answer", w is { Yes: true, IsOver: true });
		t.Check("It has no button on the taskbar", !OwnWindows.Named("", "ask"));
		t.Pictures((kind, glass) => new AskWindow("Import profile", "Your current layout and settings are backed up first and then replaced. The changes apply after the launcher restarts.", "Import", "Cancel", kind: kind, glass: glass), tag: "ask");
		t.Pictures((kind, glass) => new AskWindow("New shortcut", "Type a link or a file path", "OK", "Cancel", "", "https://example.com", kind: kind, glass: glass), tag: "type");
	}

	private static void About(AppsDiagnostics.Test t)
	{
		string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
		t.Check("Winver by every name", OwnWindows.Named("winver", "winver") && OwnWindows.Named("WINVER.EXE", "winver") && OwnWindows.Named(Path.Combine(windows, "System32", "winver.exe"), "winver") && !OwnWindows.Named("C:\\tools\\winver.exe", "winver") && !OwnWindows.Named("winver.txt", "winver"));
		string own = Path.Combine(t.Out, "maker.txt");
		File.WriteAllText(own, "  Somebody, Somewhere \r\nsecond line");
		string? read = Brand.Read(own);
		File.WriteAllText(own, new string('x', 200));
		t.Check("The maker's line", read == "Somebody, Somewhere" && Brand.Read(own) == null && Brand.Read(Path.Combine(t.Out, "nothing.txt")) == null && Brand.Maker.Length > 0 && Brand.Version.Length > 0 && WinverWindow.Owner().Length > 0, Brand.Maker + ", " + Brand.Version);
		t.Pictures((kind, glass) => new WinverWindow(kind, glass), tag: "about-");
	}

	// The commands below are only read, never started.
	private static void Means(AppsDiagnostics.Test t, string folder, string note)
	{
		string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows), system = Environment.SystemDirectory;
		(string Typed, RunKind Kind, string File, string Args)[] all =
		{
			("", RunKind.Nothing, "", ""), ("   ", RunKind.Nothing, "", ""),
			("cmd", RunKind.Program, "cmd", ""), ("CMD /k ver", RunKind.Program, "CMD", "/k ver"), ("notepad.exe", RunKind.Program, "notepad.exe", ""),
			("regedit", RunKind.Program, "regedit", ""), ("services.msc", RunKind.Program, Path.Combine(system, "services.msc"), ""), ("services", RunKind.Program, Path.Combine(system, "services.msc"), ""),
			("ncpa.cpl", RunKind.Program, Path.Combine(system, "ncpa.cpl"), ""), ("control printers", RunKind.Program, "control", "printers"),
			("%windir%", RunKind.Folder, windows, ""), ("C:", RunKind.Folder, "C:\\", ""), ("c:/windows/system32", RunKind.Folder, "c:\\windows\\system32", ""),
			(folder, RunKind.Folder, folder, ""), (note, RunKind.File, note, ""), ("\"" + note + "\"", RunKind.File, note, ""), ("\"" + Path.Combine(system, "cmd.exe") + "\" /c exit", RunKind.Program, Path.Combine(system, "cmd.exe"), "/c exit"),
			(Path.Combine(system, "cmd.exe") + " /c exit", RunKind.Program, Path.Combine(system, "cmd.exe"), "/c exit"), (Path.Combine(system, "cmd"), RunKind.Program, Path.Combine(system, "cmd.exe"), ""),
			("~", RunKind.Folder, RunKnown.Home, ""), (".", RunKind.Folder, RunKnown.Home, ""), ("\\\\some-pc\\share", RunKind.Folder, "\\\\some-pc\\share", ""),
			("shell:startup", RunKind.Folder, "shell:startup", ""), ("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", RunKind.Folder, "shell:::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", ""),
			("ms-settings:display", RunKind.Page, "ms-settings:display", ""), ("https://example.com/a b", RunKind.Web, "https://example.com/a b", ""), ("www.example.com", RunKind.Web, "https://www.example.com", ""),
			("surely-nothing-like-this", RunKind.Unknown, "surely-nothing-like-this", ""), ("surely-nothing /x", RunKind.Unknown, "surely-nothing", "/x"), ("nothing-here:abc", RunKind.Unknown, "nothing-here:abc", ""), ("<>|", RunKind.Unknown, "<>|", "")
		};
		List<string> wrong = new List<string>();
		foreach ((string typed, RunKind kind, string file, string args) in all)
		{
			RunTarget r = RunKnown.Find(typed);
			if (r.Kind != kind || !r.File.Equals(file, StringComparison.OrdinalIgnoreCase) || r.Args != args)
			{
				wrong.Add($"[{typed}] -> {r.Kind} [{r.File}] [{r.Args}]");
			}
		}
		string far = @"\\127.0.0.1\" + system[0] + "$" + system[2..] + @"\where.exe";
		RunTarget there = File.Exists(far) ? RunKnown.Find(far + " /Q cmd", ask: true) : new RunTarget(RunKind.Program, far, "/Q cmd", "", "");
		if (there.Kind != RunKind.Program || !there.File.Equals(far, StringComparison.OrdinalIgnoreCase) || there.Args != "/Q cmd" || RunKnown.Find(far + " /Q cmd").Kind != RunKind.Folder)
		{
			wrong.Add($"[{far} /Q cmd] -> {there.Kind} [{there.File}] [{there.Args}]");
		}
		t.Check("What a line means", wrong.Count == 0, all.Length + " lines; " + string.Join("; ", wrong));
		t.Check("Names one can read", RunKnown.Find("cmd").Title == "Command Prompt" && RunKnown.Find("services.msc").Title == "Services" && RunKnown.Find("sc").Title.Length > 2, RunKnown.Find("sc").Title);
		string name = "Local\\Win81Layer.Test." + Guid.NewGuid().ToString("N");
		using (System.Threading.EventWaitHandle e = NamedEvent.ForEverybodyHere(name))
		{
			bool found = System.Threading.EventWaitHandle.TryOpenExisting(name, out System.Threading.EventWaitHandle? same), quiet = !e.WaitOne(0);
			same?.Set();
			string rights = System.Threading.ThreadingAclExtensions.GetAccessControl(e).GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access);
			t.Check("An event that a process with fewer rights may set", found && quiet && e.WaitOne(0) && !e.WaitOne(0) && rights.Contains("0x100002;;;IU"), rights);
			same?.Dispose();
		}
		t.Check("Words when it fails", RunKnown.Why(1223, RunKnown.Find("cmd"), "x") == null && RunKnown.Why(2, RunKnown.Find("abc-x"), "x")!.Contains("abc-x") && RunKnown.Why(77, RunKnown.Find("cmd"), "said") == "said");
	}

	private static void Past(AppsDiagnostics.Test t)
	{
		t.Check("Nothing yet", RunPast.All().Count == 0);
		for (int i = 0; i < 30; i++)
		{
			RunPast.Add("command " + i);
		}
		List<string> all = RunPast.All();
		t.Check("Keeps the last 26, newest first", all.Count == 26 && all[0] == "command 29" && all[25] == "command 4", all.Count + " " + all.FirstOrDefault());
		RunPast.Add("COMMAND 10");
		all = RunPast.All();
		t.Check("The same one only moves up", all.Count == 26 && all[0] == "COMMAND 10" && all.Count(x => x.Equals("command 10", StringComparison.OrdinalIgnoreCase)) == 1);
		using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunPast.Key)!)
		{
			t.Check("Written as Windows writes it", (k.GetValue("a") as string) == "COMMAND 10\\1" && (k.GetValue("MRUList") as string) == "abcdefghijklmnopqrstuvwxyz");
		}
		RunPast.Remove("command 10");
		t.Check("One can be forgotten", RunPast.All().Count == 25 && RunPast.All()[0] == "command 29");
		foreach (string x in RunPast.All())
		{
			RunPast.Remove(x);
		}
		RunPast.Add("notepad");
		RunPast.Add("regedit");
	}

	private static void Offers(AppsDiagnostics.Test t, string folder)
	{
		List<string> past = RunPast.All();
		string[] Of(string typed) => RunKnown.Offers(typed, past, 6, CancellationToken.None).Select(o => o.Text).ToArray();
		RunKnown.Forget();
		long t0 = Stopwatch.GetTimestamp();
		string[] first = Of("c");
		double cold = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
		t0 = Stopwatch.GetTimestamp();
		string[] cmd = Of("cm");
		double warm = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
		for (int i = 0; i < 3; i++)   // (other tests may run at the same time: the best of a few)
		{
			t0 = Stopwatch.GetTimestamp();
			Of("cm");
			warm = Math.Min(warm, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
		}
		t.Check("cm offers cmd first", cmd.FirstOrDefault() == "cmd", string.Join(", ", cmd));
		t.Check("re offers what was used first", Of("re").FirstOrDefault() == "regedit");
		t.Check("device offers Device Manager", Of("device").Contains("devmgmt.msc"), string.Join(", ", Of("device")));
		t.Check("An empty line offers the last ones, then usual ones", Of("") is { Length: 6 } e && e[0] == "regedit" && e[1] == "notepad" && e.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 6, string.Join(", ", Of("")));
		t.Check("Windows' folders", Of("shell:st").Any(x => x.Equals("shell:Startup", StringComparison.OrdinalIgnoreCase)), string.Join(", ", Of("shell:st")));
		t.Check("Inside a folder", Of(folder + "\\my").SequenceEqual(new[] { folder + "\\my note.txt" }) && Of(Path.GetDirectoryName(folder) + "\\a fol").Contains(folder + "\\"), string.Join(", ", Of(folder + "\\")));
		t.Check("Variables", Of("%app").Any(x => x.Equals("%appdata%", StringComparison.OrdinalIgnoreCase)), string.Join(", ", Of("%app")));
		t.Check("Quick", warm < 60.0, $"first {cold:0} ms, next {warm:0} ms");
		t.Check("Odd lines do no harm", new[] { "\\", "\\\\", "/", "%", "\"", "~", ":", "a:b:c", "*", "C:\\*", "%%", "..\\" }.All(x => Of(x) != null));
		t.Note("first letter: " + string.Join(", ", first));
	}

	// A key as WPF gives it on while an input method (Japanese, Chinese, Korean) puts a word together. Does the window take it for
	// itself? Then the input method never gets it.
	internal static bool Takes(Window w, UIElement on, Key key, bool ime)
	{
		KeyEventArgs e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
		if (ime)
		{
			typeof(KeyEventArgs).GetMethod("MarkImeProcessed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(e, null);
			if (e.Key != Key.ImeProcessed || e.ImeProcessedKey != key)
			{
				throw new InvalidOperationException("the key was not marked");
			}
		}
		on.RaiseEvent(e);
		return e.Handled;
	}

	private static void Window(AppsDiagnostics.Test t)
	{
		List<(string Text, bool Admin)> started = new List<(string, bool)>();
		RunWindow Make(string? answer = null)
		{
			RunWindow w = t.Show(new RunWindow());
			w.Starter = (x, a) => { started.Add((x, a)); return answer; };
			return w;
		}
		RunWindow w = Make();
		t.Check("Opens with the last command", w.QaLine == "regedit" && t.Until(() => w.QaOffers.Length == 6), w.QaLine + " | " + string.Join(", ", w.QaOffers));
		t.Check("Says what it is", t.Until(() => w.QaWhat.StartsWith("Registry Editor", StringComparison.Ordinal)), w.QaWhat);
		t.Check("Every row has its picture", t.Until(() => w.QaPictures));
		w.QaPress(Key.Down);
		w.QaPress(Key.Down);
		t.Check("The arrows choose", w.QaLine == "notepad", w.QaLine);
		w.QaPress(Key.Up);
		w.QaPress(Key.Up);
		t.Check("And lead back to what was typed", w.QaLine == "regedit", w.QaLine);
		Key[] words = { Key.Enter, Key.Escape, Key.Down, Key.Up, Key.Tab };
		System.Windows.Controls.TextBox line = PcSettingsWindow.Descendants<System.Windows.Controls.TextBox>(w).First();
		t.Check("A word that is being put together keeps its Enter, Esc, arrows and Tab", !words.Any(k => Takes(w, line, k, ime: true)) && !w.IsOver && started.Count == 0 && w.QaLine == "regedit", w.QaLine);
		t.Check("Without one they are the window's, and where nothing is typed too", Takes(w, line, Key.Down, ime: false) && Takes(w, line, Key.Up, ime: false) && Takes(w, w, Key.Down, ime: true) && Takes(w, w, Key.Up, ime: true) && w.QaLine == "regedit", w.QaLine);
		w.QaType("surely-nothing-like-this");
		t.Check("Unknown is said", t.Until(() => w.QaWhat.StartsWith("Nothing is known", StringComparison.Ordinal)), w.QaWhat);
		w.QaType("cmd /k ver");
		w.QaPress(Key.Enter, ctrl: true, shift: true);
		t.Check("Starts once as administrator and closes", t.Until(() => w.IsOver) && started.SequenceEqual(new[] { ("cmd /k ver", true) }), string.Join("; ", started));
		t.Check("And is kept", t.Until(() => RunPast.All().FirstOrDefault() == "cmd /k ver"));
		started.Clear();
		w = Make("It is not there.");
		w.QaType("surely-nothing");
		w.QaPress(Key.Enter);
		t.Check("Stays and says why when it fails", t.Until(() => w.QaWhat == "It is not there.") && !w.IsOver && w.IsVisible && !RunPast.All().Contains("surely-nothing"), w.QaWhat);
		w.QaPress(Key.Delete, shift: true);
		w.QaType("");
		t.Check("An empty line starts nothing", w.QaPress(Key.Enter) && started.Count == 1);
		w.QaPress(Key.Escape);
		t.Check("Escape closes", t.Until(() => w.IsOver));
		t.Check("One window only", !SmallApp.All<RunWindow>().Any());
		List<double> ms = new List<double>();
		for (int i = 0; i < 6; i++)
		{
			long t0 = Stopwatch.GetTimestamp();
			RunWindow x = new RunWindow { Left = -6000.0, Top = -6000.0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false };
			x.Show();
			x.UpdateLayout();
			ms.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
			x.Close();
			t.Rest(40);
		}
		t.Check("Opens quickly", ms.Skip(1).Order().ElementAt(2) < 120.0, string.Join(", ", ms.Select(m => m.ToString("0"))) + " ms");
	}
}
