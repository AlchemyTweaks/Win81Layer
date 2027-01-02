#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace Win81Layer;

// --findtest <dir>: the search in file names, with a list made up here. --findtest <dir> real <folder>: how long it takes
// with the lists the helper wrote into that folder (only counts and times are written down, no names).
internal static class FindDiagnostics
{
	internal static int Run(string outDir, string[] more)
	{
		Directory.CreateDirectory(outDir);
		if (more.Length > 0 && more[0] == "movement")
		{
			SettingsStore.DiagnosticsOverride = new AppSettings { ShellLook = Look.PremiumId, MenuBar = true, TaskbarEnabled = true };
			return BloomDiagnostics.Run(outDir);
		}
		if (more.Length > 0 && more[0] == "pace")
		{
			return Pace(outDir);
		}
		return more.Length > 1 && more[0] == "real" ? Real(outDir, more[1]) : Made(outDir) | Window(outDir);
	}

	private static int Made(string outDir)
	{
		List<string> lines = new List<string>();
		bool good = true;
		void Check(string name, bool ok, string note)
		{
			good &= ok;
			lines.Add((ok ? "PASS " : "FAIL ") + name + "  " + note);
		}
		string folder = Path.Combine(outDir, "names");
		Directory.CreateDirectory(folder);
		foreach (string f in Directory.GetFiles(folder))
		{
			File.Delete(f);
		}
		NamesFile.Maker m = new NamesFile.Maker();
		NamesFile.Trait dir = new NamesFile.Trait { Kind = NamesFile.Dir }, file = default;
		void Add(uint rec, uint parent, string name, NamesFile.Trait t) => m.Add(rec, parent, name.AsSpan(), t);
		Add(30, 5, "Windows", dir);
		Add(31, 30, "WinSxS", dir);
		Add(32, 31, "word.exe", file);
		Add(33, 5, "Users", dir);
		Add(34, 33, "me", dir);
		Add(35, 34, "AppData", dir);
		Add(36, 35, "word.txt", file);
		Add(37, 34, "Word", dir);
		Add(38, 34, "My Word file.docx", file);
		Add(39, 34, "password.txt", file);
		Add(40, 34, "Έργο Ψηφιακό.psd", file);
		Add(41, 34, "Thumb_Final_v2.png", file);
		Add(42, 37, "notes about nothing.md", file);
		Add(43, 34, "café menu.pdf", file);
		// (enough others that every way of stepping through the names is taken)
		for (uint i = 0; i < 300000; i++)
		{
			Add(1000 + i, 34, "file " + i + (i % 3 == 0 ? ".bin" : ".dat"), file);
		}
		m.Place();
		m.Write(folder, 'Q', 1, 100, 0);
		using FileNames names = new FileNames();
		FileNames.TestFolder = folder;
		char[] missing = names.Open(new[] { 'Q', 'Y' });
		string All(string q, bool? folders = null) => names.Find(q, folders, 50, CancellationToken.None) is FileNames.Found f ? string.Join("|", f.Hits.Select(h => h.Path[3..])) : "none";
		long Many(string q) => names.Find(q, null, 50, CancellationToken.None)!.Count;
		Check("list", missing.SequenceEqual(new[] { 'Y' }) && names.Count == 300014, $"missing {new string(missing)}, {names.Count}");
		string word = All("word");
		Check("order", word == @"Users\me\Word|Users\me\My Word file.docx|Users\me\AppData\word.txt|Windows\WinSxS\word.exe|Users\me\password.txt" || word.StartsWith(@"Users\me\Word|", StringComparison.Ordinal) && word.Split('|').Length == 5, word);
		Check("greek", All("εργο") == @"Users\me\Έργο Ψηφιακό.psd" && All("ΨΗΦΙΑΚΌ εργο") == @"Users\me\Έργο Ψηφιακό.psd" && All("psd") == @"Users\me\Έργο Ψηφιακό.psd", All("εργο"));
		Check("accents", All("cafe") == @"Users\me\café menu.pdf" && All("CAFÉ") == @"Users\me\café menu.pdf", All("cafe"));
		Check("words", All("final thumb") == @"Users\me\Thumb_Final_v2.png" && All("\"my word\"") == @"Users\me\My Word file.docx" && All("final nothing") == "", All("final thumb"));
		Check("path", All(@"word\notes") == @"Users\me\Word\notes about nothing.md" && All(@"windows\word") == "", All(@"word\notes"));
		Check("ending", All("*.png") == @"Users\me\Thumb_Final_v2.png" && Many("*.bin") == 100000 && Many("file 12*.dat") > 0, $"{Many("*.bin")}");
		Check("kinds", All("word", true) == @"Users\me\Word" && !All("word", false).Split('|').Contains(@"Users\me\Word"), All("word", true));
		Check("last one", All("file 299999") == @"Users\me\file 299999.dat" && All("file 0.bin").StartsWith(@"Users\me\file 0.bin", StringComparison.Ordinal) && Many("file") == 300001, $"{Many("file")}");
		Check("short", names.Find("w", null, 50, CancellationToken.None)!.Hits.Count == 0 && names.Find("", null, 50, CancellationToken.None)!.Count == 0, "");
		Random r = new Random(7);
		bool same = true;
		byte[] text = new byte[400];
		for (int i = 0; i < 4000 && same; i++)
		{
			for (int k = 0; k < text.Length; k++)
			{
				text[k] = (byte)"abAB_ .0"[r.Next(8)];
			}
			byte[] w = Enumerable.Range(0, r.Next(1, 6)).Select(_ => (byte)"ab_ .0"[r.Next(6)]).ToArray();
			string low = System.Text.Encoding.ASCII.GetString(text).ToLowerInvariant();
			int from = r.Next(0, 390);
			unsafe
			{
				fixed (byte* p = text)
				{
					same = NameQuery.Next(p, from, text.Length, w) == low.IndexOf(System.Text.Encoding.ASCII.GetString(w), from, StringComparison.Ordinal);
				}
			}
		}
		Check("finder", same, "");
		names.Dispose();
		Check("closed", names.Find("word", null, 5, CancellationToken.None) == null, "");
		File.WriteAllLines(Path.Combine(outDir, "find.txt"), lines);
		return good ? 0 : 1;
	}

	private static int Window(string outDir)
	{
		List<string> lines = new List<string>();
		bool good = true;
		void Check(string name, bool ok, string note)
		{
			good &= ok;
			lines.Add((ok ? "PASS " : "FAIL ") + name + "  " + note);
		}
		SettingsStore.DiagnosticsOverride = new AppSettings { ShellLook = Look.PremiumId, MenuBar = true, TaskbarEnabled = true };
		SystemSearchIndex.Ensure(synchronous: true);
		string sys = Environment.GetFolderPath(Environment.SpecialFolder.System), win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
		List<AppEntry> apps = new List<AppEntry> { new AppEntry { TileBrush = System.Windows.Media.Brushes.Transparent, Name = "Word", LaunchPath = Path.Combine(sys, "write.exe") }, new AppEntry { TileBrush = System.Windows.Media.Brushes.Transparent, Name = "WordPad", LaunchPath = Path.Combine(sys, "notepad.exe") }, new AppEntry { TileBrush = System.Windows.Media.Brushes.Transparent, Name = "Password Safe", LaunchPath = Path.Combine(sys, "cmd.exe") } };
		QuickSearch.Apps = (q, max) => apps.Where(a => SearchScore.Name(a.Name, q.ToLowerInvariant()) > 0).OrderByDescending(a => SearchScore.Name(a.Name, q.ToLowerInvariant())).Take(max).ToList();
		QuickSearch.QaFind = q => q.StartsWith("word", StringComparison.OrdinalIgnoreCase)
			? new FileNames.Found(Enumerable.Range(1, 60).Select(i => new FileNames.Hit(i % 3 == 0 ? $@"D:\Work\Clients\Word {i}" : i % 3 == 1 ? $@"C:\Users\me\Documents\Word notes {i}.docx" : $@"C:\Windows\word{i}.dll", i % 3 == 0 ? $"Word {i}" : i % 3 == 1 ? $"Word notes {i}.docx" : $"word{i}.dll", i % 3 == 0, 900 - i)).ToList(), 2439, 5.0)
			: new FileNames.Found(new List<FileNames.Hit>(), 0, 1.0);
		GlassBack.QaScreen = Behind;
		QuickSearchWindow.QaStill = true;   // the pictures are taken at chosen moments
		QuickSearchWindow w = new QuickSearchWindow { Left = -4000.0, Top = -4000.0, ShowActivated = false };
		w.QaEnter(-4000, -4000, null);
		w.Show();
		void Rest(int ms)
		{
			System.Windows.Threading.DispatcherFrame f = new System.Windows.Threading.DispatcherFrame();
			System.Windows.Threading.DispatcherTimer t = new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(ms), System.Windows.Threading.DispatcherPriority.Background, delegate { f.Continue = false; }, w.Dispatcher);
			System.Windows.Threading.Dispatcher.PushFrame(f);
			t.Stop();
		}
		System.Windows.Media.Imaging.RenderTargetBitmap Look2(double scale)
		{
			w.UpdateLayout();
			System.Windows.Media.Imaging.RenderTargetBitmap r = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(w.ActualWidth * scale), (int)(w.ActualHeight * scale), 96.0 * scale, 96.0 * scale, System.Windows.Media.PixelFormats.Pbgra32);
			System.Windows.Media.DrawingVisual v = new System.Windows.Media.DrawingVisual();
			using (System.Windows.Media.DrawingContext d = v.RenderOpen())
			{
				d.DrawImage(Behind(new System.Drawing.Rectangle(-4000, -4000, (int)w.ActualWidth, (int)w.ActualHeight)), new System.Windows.Rect(0.0, 0.0, w.ActualWidth, w.ActualHeight));
			}
			r.Render(v);
			r.Render(w.QaView);
			return r;
		}
		void Save(System.Windows.Media.Imaging.BitmapSource r, string name)
		{
			System.Windows.Media.Imaging.PngBitmapEncoder png = new System.Windows.Media.Imaging.PngBitmapEncoder();
			png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(r));
			using FileStream o = File.Create(Path.Combine(outDir, name + ".png"));
			png.Save(o);
		}
		void Shot(string name)
		{
			w.QaSettle();
			Save(Look2(2.0), name);
		}
		// A row of moments, one below the other.
		void Film(string name, double tall, params int[] at)
		{
			System.Windows.Media.DrawingVisual v = new System.Windows.Media.DrawingVisual();
			int now = 0;
			using (System.Windows.Media.DrawingContext d = v.RenderOpen())
			{
				for (int i = 0; i < at.Length; i++)
				{
					for (; now < at[i]; now += 4)
					{
						w.QaStep(0.004);
					}
					System.Windows.Media.Imaging.CroppedBitmap part = new System.Windows.Media.Imaging.CroppedBitmap(Look2(1.0), new System.Windows.Int32Rect(0, 0, (int)w.ActualWidth, (int)tall));
					d.DrawImage(part, new System.Windows.Rect(i % 3 * (w.ActualWidth + 6.0), i / 3 * (tall + 6.0), w.ActualWidth, tall));
				}
			}
			System.Windows.Media.Imaging.RenderTargetBitmap all = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(3 * (w.ActualWidth + 6.0)), (int)((at.Length + 2) / 3 * (tall + 6.0)), 96.0, 96.0, System.Windows.Media.PixelFormats.Pbgra32);
			all.Render(v);
			Save(all, name);
		}
		Check("window-start", w.QaCard.Height == 58.0 && w.QaCard.Width is > 300.0 and < 500.0, $"{w.QaCard}");
		Rest(80);
		Film("opening", 150.0, 8, 40, 72, 104, 136, 168, 216, 264, 400);
		Shot("empty");
		double small = w.QaCard.Height;
		w.QaType("word");
		Rest(500);
		Film("unfolding", 560.0, 24, 64, 104, 144, 200, 300);
		Shot("word");
		// Enter before the files have answered: the file with that name is opened, not a search of the web for it
		Func<string, FileNames.Found?> quick = QuickSearch.QaFind;
		QuickItem? opened = null;
		w.QaOpened = i => opened = i;
		QuickSearch.QaFind = q =>
		{
			System.Threading.Thread.Sleep(350);
			return new FileNames.Found(new List<FileNames.Hit> { new FileNames.Hit(@"D:\Work\" + q + ".docx", q + ".docx", false, 900) }, 1, 350.0);
		};
		w.QaType("zzqx invoice");
		Rest(150);
		w.QaKey(System.Windows.Input.Key.Enter);
		bool waited = opened == null;
		Rest(500);
		Check("window-enter-waits-for-files", waited && opened?.Path == @"D:\Work\zzqx invoice.docx", $"waited {waited}, opened {opened?.Title}");
		opened = null;
		w.QaType("wordpad");
		Rest(150);
		w.QaKey(System.Windows.Input.Key.Enter);
		Check("window-enter-on-a-program-at-once", opened?.App != null, $"opened {opened?.Title}");
		Rest(500);
		// a command of Windows comes before files that have its name, and a word that is none brings no tool
		QuickSearch.QaFind = q => new FileNames.Found(new List<FileNames.Hit> { new FileNames.Hit(@"C:\Old\Windows\WinSxS\x\" + q + ".exe", q + ".exe", false, 900) }, 1, 1.0);
		foreach ((string typed, string name) in new[] { ("winver", "About Windows"), ("msinfo32", "System Information"), ("services", "Services"), ("regedit", "Registry Editor"), ("gpedit.msc", "Local Group Policy Editor"), ("WINVER.EXE", "About Windows"), ("notepad", "Notepad"), ("mspaint", "Paint"), ("eventvwr", "Event Viewer"), ("main", ""), ("desk", ""), ("win", "") })
		{
			w.QaType(typed);
			Rest(120);
			long c0 = System.Diagnostics.Stopwatch.GetTimestamp();
			RunKnown.Command(typed);
			double cost = System.Diagnostics.Stopwatch.GetElapsedTime(c0).TotalMilliseconds;
			QuickItem top = w.QaItems[0];
			bool tool = top.Run != null;
			Check("quick: " + typed, cost < 2.0, $"{cost:0.00} ms");
			Check("command: " + typed, name.Length == 0 ? !tool : tool && top.Title == name && w.QaItems.Any(i => i.Path?.Contains("WinSxS") == true), $"{top.Title} ({top.Detail}) {cost:0.00} ms");
		}
		Check("copies inside Windows are last", NamesFile.PlaceIn(NamesFile.Own, "WinSxS"u8, false) == NamesFile.Deep && NamesFile.PlaceIn(NamesFile.System, "servicing"u8, false) == NamesFile.Deep && NamesFile.PlaceIn(NamesFile.Own, "installer"u8, false) == NamesFile.Own, "");
		w.QaOpened = null;
		QuickSearch.QaFind = quick;
		w.QaType("word");
		Rest(300);
		foreach ((string q, string want) in new[] { ("desktop pictures", "Desktop pictures"), ("dock", ""), ("sound", ""), ("bluetooth", ""), ("night light", ""), ("mouse speed", ""), ("wallpaper", ""), ("built-in programs", "Built-in programs"), ("\u03B5\u03B9\u03BA\u03CC\u03BD\u03B5\u03C2", "Desktop pictures"), ("display", ""), ("magnif", "") })
		{
			long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
			List<(SystemHit Hit, int Match)> got = QuickSearchWindow.Ranked(SystemSearchIndex.Current!, q, 0);
			double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
			Check("settings: " + q, want.Length == 0 || got.Count > 0 && got[0].Hit.Name == want && got[0].Hit.Target.StartsWith(HubCatalog.Link, StringComparison.Ordinal), $"{ms:0.0} ms  " + string.Join(", ", got.Take(7).Select(g => (g.Hit.Target.StartsWith(HubCatalog.Link, StringComparison.Ordinal) ? "*" : "") + g.Hit.Name + " " + g.Match)));
		}
		IReadOnlyList<QuickItem> items = w.QaItems;
		Check("window-order", items[0].Title == "Word" && items[0].App != null && items[1].Title == "WordPad" && items.Any(i => i.Path != null) && items[^1].Do != null, string.Join(", ", items.Take(8).Select(i => i.Title)));
		int weak = items.ToList().FindIndex(i => i.Title == "Password Safe"), file = items.ToList().FindIndex(i => i.Path != null);
		Check("window-weak-later", weak > file && file > 0, $"{file} before {weak}");
		Check("window-size", small == 58.0 && w.QaCard.Height is > 440.0 and < 500.0 && w.QaCard.Width == 640.0, $"{small:0} and {w.QaCard.Height:0}");
		// the line chosen slides on (it is there at once in the new design, as on a Mac), and the rest of its name stands behind what was typed
		w.QaKey(System.Windows.Input.Key.Down);
		double from = w.QaMoves.Glow;
		w.QaStep(0.03);
		double way = w.QaMoves.Glow;
		string rest = w.QaMoves.Ghost;
		Save(Look2(2.0), "chosen-moving");
		w.QaSettle();
		Check("window-slide", (MacTokens.NewNow ? from == 46.0 && way == 46.0 : from == 0.0 && way is > 2.0 and < 44.0) && w.QaMoves.Glow == 46.0 && rest == "Pad" && w.QaMoves.Tell.StartsWith("Open"), $"{from:0}, {way:0.0}, {w.QaMoves.Glow:0}, {rest}, {w.QaMoves.Tell}");
		w.QaKey(System.Windows.Input.Key.Right);
		Rest(60);
		Check("window-complete", w.QaText == "WordPad", w.QaText);
		w.QaType("word", 3);
		w.QaStep(0.04);
		Rest(60);
		Shot("folders");
		Check("window-kinds", w.QaItems.Count > 1 && w.QaItems.All(i => i.Path != null || i == w.QaItems[^1] && i.Title == "All results in Find files"), $"{w.QaItems.Count}");
		w.QaType("nothing like this", 2);
		Rest(100);
		w.QaSettle();
		w.QaKey(System.Windows.Input.Key.Enter);
		w.QaStep(0.04);
		double aside = Math.Abs(w.QaMoves.Shake);
		w.QaSettle();
		Shot("nothing");
		Check("window-no", w.QaItems.Count == 0 && aside > 3.0 && w.QaMoves.Shake == 0.0, $"{w.QaItems.Count} lines, {aside:0.0} aside");
		w.QaType("12*7");
		Rest(200);
		Check("window-answer", w.QaItems[0].Title == "84" && w.QaMoves.Tell.StartsWith("Copy"), w.QaItems[0].Title);
		Shot("answer");
		w.QaType("mouse");
		Rest(300);
		Shot("mouse");
		Check("window-settings", w.QaItems.Any(i => i.Setting != null), string.Join(", ", w.QaItems.Take(4).Select(i => i.Title)));
		// what one picture costs while it moves, drawn as the bars are (without the graphics card)
		w.QaEnter(-4000, -4000, new System.Windows.Point(-3200.0, -3100.0));
		double paint = 0.0;
		Stopwatch one = new Stopwatch();
		for (int i = 0; i < 60; i++)
		{
			one.Restart();
			w.QaStep(0.007);
			w.UpdateLayout();
			paint = Math.Max(paint, one.Elapsed.TotalMilliseconds);
		}
		Check("window-light", paint < 5.0, $"{paint:0.00} ms at most for a picture on the thread of the bars");
		w.QaSettle();
		Check("window-home", w.QaCard.Width == 640.0 && w.QaCard.Height == 58.0, $"{w.QaCard}");
		// In the middle of the screen, from above as from the side; with its list it has gone up by half of what it grew
		foreach (System.Drawing.Rectangle s in new[] { new System.Drawing.Rectangle(0, 0, 1920, 1080), new System.Drawing.Rectangle(1920, 0, 1920, 1080), new System.Drawing.Rectangle(-1366, 120, 1366, 768) })
		{
			(int X, int Y) at = w.QaHome(s);
			(double x, double y) = w.QaMiddle(at);
			Check("window-middle " + s.Width, Math.Abs(x - (s.X + s.Width / 2.0)) <= 1.0 && Math.Abs(y - (s.Y + s.Height / 2.0)) <= 1.0, $"{x:0.0},{y:0.0} of {s}");
		}
		QuickSearchWindow.QaStill = false;
		Rest(30);
		// how long a letter holds up the thread of the bars, and when its results are there
		double held = 0.0, there = 0.0;
		for (int i = 0; i < 20; i++)
		{
			IReadOnlyList<QuickItem> old = w.QaItems;
			Stopwatch t2 = Stopwatch.StartNew();
			w.QaType(i % 2 == 0 ? "wor" : "word");
			w.UpdateLayout();
			held += t2.Elapsed.TotalMilliseconds;
			while (ReferenceEquals(old, w.QaItems) && t2.ElapsedMilliseconds < 500)
			{
				Rest(1);
			}
			there += t2.Elapsed.TotalMilliseconds;
		}
		Check("window-typing", held / 20.0 < 8.0 && there / 20.0 < 60.0, $"{held / 20.0:0.0} ms for each letter, results after {there / 20.0:0.0} ms");
		// going: the picture of it, then gone
		w.QaType("word");
		Rest(500);
		QuickSearchWindow.QaStill = true;
		w.Leave();
		Film("going", 560.0, 16, 40, 72);
		QuickSearchWindow.QaStill = false;
		for (int i = 0; i < 100 && w.QaStep(0.01); i++)
		{
		}
		Check("window-gone", !w.IsVisible, "");
		w.Close();
		GlassBack.QaScreen = null;
		Check("wanted", QuickSearch.Wanted(new AppSettings()) && !QuickSearch.Wanted(new AppSettings { ShellLook = Look.ClassicId }) && QuickSearch.Wanted(new AppSettings { ShellLook = Look.ClassicId, SearchStyle = "Window" }) && !QuickSearch.Wanted(new AppSettings { SearchStyle = "Pane" }), "");
		File.WriteAllLines(Path.Combine(outDir, "window.txt"), lines);
		return good ? 0 : 1;
	}

	// A desktop with something on it: a dark picture, a light window with text and coloured things.
	private static System.Windows.Media.Imaging.BitmapSource? _scene;

	internal static System.Windows.Media.Imaging.BitmapSource Behind(System.Drawing.Rectangle at)
	{
		if (_scene == null)
		{
			System.Windows.Media.DrawingVisual v = new System.Windows.Media.DrawingVisual();
			using (System.Windows.Media.DrawingContext d = v.RenderOpen())
			{
				d.DrawRectangle(new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Color.FromRgb(0x1C, 0x2A, 0x4A), System.Windows.Media.Color.FromRgb(0x7A, 0x33, 0x4E), 35.0), null, new System.Windows.Rect(0.0, 0.0, 760.0, 600.0));
				d.DrawEllipse(System.Windows.Media.Brushes.Goldenrod, null, new System.Windows.Point(120.0, 110.0), 90.0, 90.0);
				d.DrawRoundedRectangle(System.Windows.Media.Brushes.WhiteSmoke, null, new System.Windows.Rect(330.0, 30.0, 400.0, 520.0), 8.0, 8.0);
				for (int i = 0; i < 22; i++)
				{
					d.DrawRectangle(i % 7 == 3 ? System.Windows.Media.Brushes.SteelBlue : System.Windows.Media.Brushes.DimGray, null, new System.Windows.Rect(350.0, 60.0 + i * 22.0, 200.0 + i * 53 % 160, 6.0));
				}
				d.DrawRectangle(System.Windows.Media.Brushes.SeaGreen, null, new System.Windows.Rect(40.0, 330.0, 220.0, 160.0));
			}
			System.Windows.Media.Imaging.RenderTargetBitmap r = new System.Windows.Media.Imaging.RenderTargetBitmap(760, 600, 96.0, 96.0, System.Windows.Media.PixelFormats.Pbgra32);
			r.Render(v);
			r.Freeze();
			_scene = r;
		}
		int x = Math.Clamp(at.X + 4000, 0, 700), y = Math.Clamp(at.Y + 4000, 0, 540);
		System.Windows.Media.Imaging.CroppedBitmap c = new System.Windows.Media.Imaging.CroppedBitmap(_scene, new System.Windows.Int32Rect(x, y, Math.Min(at.Width, 760 - x), Math.Min(at.Height, 600 - y)));
		c.Freeze();
		return c;
	}

	// How it comes and goes on a real screen: the window is there but Windows does not show it (cloaked), for outside the screens
	// WPF draws nothing and everything looks fast.
	private static int Pace(string outDir)
	{
		List<string> lines = new List<string>();
		App.ApplyProcessRenderMode(new AppSettings { ProcessSoftwareRender = true });
		SettingsStore.DiagnosticsOverride = new AppSettings { ShellLook = Look.PremiumId, MenuBar = true, TaskbarEnabled = true, MotionMode = "Fast" };
		SystemSearchIndex.Ensure(synchronous: true);
		QuickSearch.QaFind = q => new FileNames.Found(Enumerable.Range(1, 60).Select(i => new FileNames.Hit($@"D:\Work\Clients\Word {i}", $"Word {i}", true, 5)).ToList(), 60, 1.0);
		QuickSearch.Apps = (_, _) => new List<AppEntry>();
		System.Drawing.Rectangle screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
		QuickSearchWindow? w = null;
		for (int round = 0; round < 3; round++)
		{
			long t0 = Stopwatch.GetTimestamp();
			if (w == null)
			{
				w = new QuickSearchWindow { ShowActivated = false };
				WindowUtil.Rehearse(w);
				lines.Add($"made ready in {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms");
				Rest(300);
				int on = 1;
				FilesDiagnostics.DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(w).Handle, 13, ref on, sizeof(int));
				t0 = Stopwatch.GetTimestamp();
			}
			(int X, int Y) = w.QaHome(screen);
			w.QaEnter(X, Y, new System.Windows.Point(screen.Left + screen.Width / 2 + 300, screen.Bottom - 40));
			double entered = Stopwatch.GetElapsedTime(t0).TotalMilliseconds, first = 0.0, there = 0.0;
			FilesDiagnostics.Pace p = new FilesDiagnostics.Pace();
			w.Show();
			for (long to = Environment.TickCount64 + 1500L; Environment.TickCount64 < to && Frames.QaMoving > 1;)
			{
				Rest(1);
				first = first == 0.0 ? Stopwatch.GetElapsedTime(t0).TotalMilliseconds : first;
				there = there == 0.0 && w.QaThere ? Stopwatch.GetElapsedTime(t0).TotalMilliseconds : there;
			}
			lines.Add($"coming:    made in {entered:0} ms, first step {first:0} ms, there {there:0} ms, still {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms; {p.Told()}");
			Rest(200);
			p = new FilesDiagnostics.Pace();
			t0 = Stopwatch.GetTimestamp();
			w.QaType("word");
			Rest(700);
			lines.Add("unfolding: " + p.Told());
			lines.Add("           late at " + string.Join(" ", p.Late) + " still moving: " + w.QaMoving);
			p = new FilesDiagnostics.Pace();
			t0 = Stopwatch.GetTimestamp();
			w.Leave();
			while (w.IsVisible && Stopwatch.GetElapsedTime(t0).TotalMilliseconds < 1500.0)
			{
				Rest(1);
			}
			lines.Add($"going:     gone after {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms; {p.Told()}");
			Rest(200);
		}
		w!.Close();
		File.WriteAllLines(Path.Combine(outDir, "pace.txt"), lines);
		return 0;

		static void Rest(int ms)
		{
			System.Windows.Threading.DispatcherFrame f = new System.Windows.Threading.DispatcherFrame();
			System.Windows.Threading.DispatcherTimer t = new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(ms), System.Windows.Threading.DispatcherPriority.Loaded, delegate { f.Continue = false; }, System.Windows.Threading.Dispatcher.CurrentDispatcher);
			System.Windows.Threading.Dispatcher.PushFrame(f);
			t.Stop();
		}
	}

	private static int Real(string outDir, string folder)
	{
		List<string> lines = new List<string>();
		FileNames.TestFolder = folder;
		Process me = Process.GetCurrentProcess();
		string Mem()
		{
			me.Refresh();
			return $"private {me.PrivateMemorySize64 >> 20} MB, in memory {me.WorkingSet64 >> 20} MB";
		}
		lines.Add("before: " + Mem());
		FileNames names = new FileNames();
		Stopwatch t = Stopwatch.StartNew();
		char[] letters = FileNames.Letters();
		char[] missing = names.Open(letters);
		lines.Add($"drives {new string(letters)}, missing '{new string(missing)}', {names.Count:N0} names, open in {t.Elapsed.TotalMilliseconds:0.0} ms");
		foreach (string q in new[] { "word", "word", "wo", "alchemy", "alchemy logo", "*.psd", "e", "ex", "exe", "windows\\notepad", "έργο", "zzzzqqq", "setup exe", "png" })
		{
			FileNames.Found f = names.Find(q, null, 100, CancellationToken.None)!;
			lines.Add($"'{q}': {f.Count:N0} in {f.Ms:0.0} ms, shown {f.Hits.Count}, there {f.Hits.Count(h => File.Exists(h.Path) || Directory.Exists(h.Path))}");
		}
		lines.Add("open: " + Mem());
		// a file of our own that comes, gets another name and goes
		string own = Path.Combine(outDir, "a quite unusual name " + Environment.ProcessId + ".tmp"), other = own.Replace("unusual", "strange");
		File.WriteAllText(own, "");
		Thread.Sleep(800);
		int Seen(string q) => names.Find(q, null, 10, CancellationToken.None)!.Hits.Count(h => File.Exists(h.Path));
		int came = Seen("quite unusual name " + Environment.ProcessId);
		File.Move(own, other);
		Thread.Sleep(800);
		int gone = Seen("quite unusual name " + Environment.ProcessId), renamed = Seen("quite strange name " + Environment.ProcessId);
		File.Delete(other);
		Thread.Sleep(800);
		int deleted = names.Find("quite strange name " + Environment.ProcessId, null, 10, CancellationToken.None)!.Hits.Count;
		lines.Add($"{(came == 1 && gone == 0 && renamed == 1 && deleted == 0 ? "PASS" : "FAIL")} changes: came {came}, old name {gone}, new name {renamed}, deleted {deleted}");
		names.Dispose();
		GC.Collect();
		lines.Add("closed: " + Mem());
		File.WriteAllLines(Path.Combine(outDir, "real.txt"), lines);
		return 0;
	}
}
