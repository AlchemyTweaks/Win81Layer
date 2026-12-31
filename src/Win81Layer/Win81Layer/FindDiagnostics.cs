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
		QuickSearchWindow w = new QuickSearchWindow { Left = -4000.0, Top = -4000.0, ShowActivated = false };
		w.Show();
		void Rest(int ms)
		{
			System.Windows.Threading.DispatcherFrame f = new System.Windows.Threading.DispatcherFrame();
			System.Windows.Threading.DispatcherTimer t = new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(ms), System.Windows.Threading.DispatcherPriority.Background, delegate { f.Continue = false; }, w.Dispatcher);
			System.Windows.Threading.Dispatcher.PushFrame(f);
			t.Stop();
		}
		void Shot(string name)
		{
			w.UpdateLayout();
			System.Windows.Media.Imaging.RenderTargetBitmap r = new System.Windows.Media.Imaging.RenderTargetBitmap((int)w.ActualWidth * 2, (int)w.ActualHeight * 2, 192.0, 192.0, System.Windows.Media.PixelFormats.Pbgra32);
			System.Windows.Media.DrawingVisual v = new System.Windows.Media.DrawingVisual();
			using (System.Windows.Media.DrawingContext d = v.RenderOpen())
			{
				d.DrawRectangle(w.Background, null, new System.Windows.Rect(0.0, 0.0, w.ActualWidth, w.ActualHeight));
				d.DrawRectangle(new System.Windows.Media.VisualBrush(w.QaView) { ViewboxUnits = System.Windows.Media.BrushMappingMode.Absolute, Viewbox = new System.Windows.Rect(0.0, 0.0, w.ActualWidth, w.ActualHeight) }, null, new System.Windows.Rect(0.0, 0.0, w.ActualWidth, w.ActualHeight));
			}
			r.Render(v);
			System.Windows.Media.Imaging.PngBitmapEncoder png = new System.Windows.Media.Imaging.PngBitmapEncoder();
			png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(r));
			using FileStream o = File.Create(Path.Combine(outDir, name + ".png"));
			png.Save(o);
		}
		Rest(80);
		Shot("empty");
		double small = w.ActualHeight;
		w.QaType("word");
		Rest(500);
		Shot("word");
		IReadOnlyList<QuickItem> items = w.QaItems;
		Check("window-order", items[0].Title == "Word" && items[0].App != null && items[1].Title == "WordPad" && items.Any(i => i.Path != null) && items[^1].Do != null, string.Join(", ", items.Take(8).Select(i => i.Title)));
		int weak = items.ToList().FindIndex(i => i.Title == "Password Safe"), file = items.ToList().FindIndex(i => i.Path != null);
		Check("window-weak-later", weak > file && file > 0, $"{file} before {weak}");
		Check("window-size", small < 70.0 && w.ActualHeight is > 440.0 and < 500.0 && w.ActualWidth == 640.0, $"{small:0} and {w.ActualHeight:0}");
		w.QaType("word", 3);
		Rest(60);
		Check("window-kinds", w.QaItems.All(i => i.Path != null), $"{w.QaItems.Count}");
		w.QaType("12*7");
		Rest(200);
		Check("window-answer", w.QaItems[0].Title == "84", w.QaItems[0].Title);
		w.QaType("mouse");
		Rest(300);
		Shot("mouse");
		Check("window-settings", w.QaItems.Any(i => i.Setting != null), string.Join(", ", w.QaItems.Take(4).Select(i => i.Title)));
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
		w.Close();
		Check("wanted", QuickSearch.Wanted(new AppSettings()) && !QuickSearch.Wanted(new AppSettings { ShellLook = Look.ClassicId }) && QuickSearch.Wanted(new AppSettings { ShellLook = Look.ClassicId, SearchStyle = "Window" }) && !QuickSearch.Wanted(new AppSettings { SearchStyle = "Pane" }), "");
		File.WriteAllLines(Path.Combine(outDir, "window.txt"), lines);
		return good ? 0 : 1;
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
