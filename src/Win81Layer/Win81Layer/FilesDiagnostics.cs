#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// --filestest <dir>: checks of the launcher's own windows of files, on files made here. --filestest <dir> pictures: the four
// manners, dark and light. --filestest <dir> speed [folder]: how long things take.
internal static class FilesDiagnostics
{
	private static readonly List<string> Lines = new List<string>();

	private static bool _good = true;

	private static string _out = "";

	private static void Check(string name, bool ok, string note = "")
	{
		_good &= ok;
		Lines.Add((ok ? "PASS " : "FAIL ") + name + "  " + note);
		File.AppendAllText(Path.Combine(_out, "going.txt"), Lines[^1] + "\n");   // (seen even when the test never ends)
	}

	internal static void Begin(Application app, string[] args)
	{
		app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
		System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;   // (as the shell itself runs)
		int at = Array.IndexOf(args, "--filestest");
		_out = Path.GetFullPath(args[at + 1]);
		string what = at + 2 < args.Length ? args[at + 2] : "";
		Directory.CreateDirectory(_out);
		SettingsStore.DiagnosticsOverride = new AppSettings { ShellLook = Look.PremiumId, MenuBar = true, TaskbarEnabled = true, IconSet = "Mac", OwnFiles = true };
		FilesKept.Qa = true;
		app.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
		{
			int code = 1;
			try
			{
				switch (what)
				{
				case "pictures":
					Pictures();
					break;
				case "rough":
					Rough(at + 3 < args.Length && int.TryParse(args[at + 3], out int seed) ? seed : 1);
					break;
				case "ready":   // the first opening after the window was rehearsed
					string ready = Made("few", 16);
					Rest(400);
					long r0 = Stopwatch.GetTimestamp();
					FilesWindow.Rehearse();
					Lines.Add($"     rehearsing: {Stopwatch.GetElapsedTime(r0).TotalMilliseconds:0} ms");
					Rest(300);
					for (int i = 0; i < 4; i++)
					{
						long t0 = Stopwatch.GetTimestamp();
						FilesWindow w = new FilesWindow(ready, null, t0, null, glass: true) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000.0, Top = 100.0, ShowActivated = false };
						double at = 0.0;
						w.ContentRendered += delegate { at = Stopwatch.GetElapsedTime(t0).TotalMilliseconds; };
						w.Show();
						Until(() => at > 0.0);
						Lines.Add($"     opening {i + 1}: {at:0} ms");
						w.Close();
						Rest(200);
					}
					Check("rehearsed", !FilesWindow.IsOpen);
					break;
				case "speed":
					Speed(at + 3 < args.Length ? args[at + 3] : null);
					break;
				default:
					Pieces();
					Windows();
					break;
				}
				code = _good ? 0 : 1;
			}
			catch (Exception ex)
			{
				Lines.Add("FAIL error  " + ex);
			}
			File.WriteAllLines(Path.Combine(_out, "files.txt"), Lines);
			app.Shutdown(code);
		});
	}

	// ----- a folder of our own

	private static string Made(string name, int more = 0)
	{
		string root = Path.Combine(_out, name);
		if (Directory.Exists(root))
		{
			Directory.Delete(root, recursive: true);
		}
		Directory.CreateDirectory(root);
		foreach (string d in new[] { "Assets", "Drafts", "Κείμενα", "Photos 2026" })
		{
			Directory.CreateDirectory(Path.Combine(root, d));
		}
		DateTime now = DateTime.Now;
		void Put(string file, int size, double days)
		{
			string p = Path.Combine(root, file);
			File.WriteAllBytes(p, new byte[size]);
			File.SetLastWriteTime(p, now.AddDays(-days));
		}
		Put("Report 2.docx", 24_000, 0.02);
		Put("Report 10.docx", 31_000, 1.0);
		Put("Budget.xlsx", 18_300, 3.0);
		Put("Contract signed.pdf", 412_000, 9.0);
		Put("notes.txt", 1_250, 0.3);
		Put("Song.mp3", 4_100_000, 40.0);
		Put("Backup.zip", 9_800_000, 200.0);
		Put("setup.exe", 640_000, 400.0);
		Put("Σημειώσεις.md", 900, 2.0);
		Put("a very long name of a file that does not fit in the room it has here.txt", 10, 5.0);
		Put(".hidden settings", 30, 1.0);
		File.SetAttributes(Path.Combine(root, ".hidden settings"), FileAttributes.Hidden);
		Picture(Path.Combine(root, "Sunset.png"), 640, 420, Color.FromRgb(0xE8, 0x7A, 0x3C), Color.FromRgb(0x5B, 0x2B, 0x6B));
		Picture(Path.Combine(root, "Forest.png"), 420, 640, Color.FromRgb(0x4B, 0x8B, 0x4E), Color.FromRgb(0x12, 0x2A, 0x24));
		Picture(Path.Combine(root, "Photos 2026", "One.png"), 640, 640, Color.FromRgb(0x4C, 0x8B, 0xD8), Color.FromRgb(0xE8, 0xEC, 0xF2));
		File.WriteAllText(Path.Combine(root, "Assets", "logo note.txt"), "one");
		File.WriteAllText(Path.Combine(root, "Drafts", "report draft.txt"), "two words");
		Directory.CreateDirectory(Path.Combine(root, "Drafts", "Old"));
		File.WriteAllText(Path.Combine(root, "Drafts", "Old", "report oldest.txt"), "three");
		for (int i = 0; i < more; i++)
		{
			File.WriteAllBytes(Path.Combine(root, "item " + i + (i % 3 == 0 ? ".txt" : i % 3 == 1 ? ".dat" : ".log")), Array.Empty<byte>());
		}
		return root;
	}

	private static void Picture(string path, int w, int h, Color a, Color b)
	{
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			dc.DrawRectangle(new LinearGradientBrush(a, b, 90.0), null, new Rect(0.0, 0.0, w, h));
			dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xF0, 0xC8)), null, new Point(w * 0.6, h * 0.4), w * 0.12, w * 0.12);
		}
		RenderTargetBitmap r = new RenderTargetBitmap(w, h, 96.0, 96.0, PixelFormats.Pbgra32);
		r.Render(v);
		Save(r, path);
	}

	private static void Save(BitmapSource b, string path)
	{
		PngBitmapEncoder png = new PngBitmapEncoder();
		png.Frames.Add(BitmapFrame.Create(b));
		using FileStream o = File.Create(path);
		png.Save(o);
	}

	private static void Rest(int ms)
	{
		DispatcherFrame f = new DispatcherFrame();
		DispatcherTimer t = new DispatcherTimer(TimeSpan.FromMilliseconds(ms), DispatcherPriority.Background, delegate { f.Continue = false; }, Dispatcher.CurrentDispatcher);
		Dispatcher.PushFrame(f);
		t.Stop();
	}

	private static bool Until(Func<bool> done, int ms = 4000)
	{
		long end = Environment.TickCount64 + ms;
		while (!done())
		{
			if (Environment.TickCount64 > end)
			{
				return false;
			}
			Rest(15);
		}
		return true;
	}

	private static FilesWindow Show(string place, StyleKind kind, bool glass = false, string? pick = null, double w = 0.0, double h = 0.0)
	{
		FilesLook.ForTest = kind;
		FilesWindow f = new FilesWindow(place, pick, 0L, kind, glass) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000.0, Top = -6000.0, ShowActivated = false, ShowInTaskbar = false };
		if (w > 0.0)
		{
			(f.Width, f.Height) = (w, h);
		}
		f.Show();
		return f;
	}

	private static string Names(FilesWindow w) => string.Join("|", w.QaList.Data.All.Select(e => e.Shown));

	// ----- the pieces

	private static void Pieces()
	{
		string root = Made("files");
		FileReader.Wish plain = new FileReader.Wish(FileSort.Name, false, FileGroup.None, false, false);
		FileReader.Listing l = FileReader.Read(root, plain, CancellationToken.None);
		string all = string.Join("|", l.All.Select(e => e.Name));
		Check("read-order", l.All.Take(4).All(e => e.Folder) && all.IndexOf("Report 2", StringComparison.Ordinal) < all.IndexOf("Report 10", StringComparison.Ordinal) && !all.Contains(".hidden"), $"{l.All.Length} in {l.Ms:0.00} ms: {all}");
		Check("read-hidden", FileReader.Read(root, plain with { Hidden = true }, CancellationToken.None).All.Any(e => e.Name == ".hidden settings" && e.Hidden));
		Check("read-ends", FileReader.Read(root, plain with { HideKnownEnds = true }, CancellationToken.None).All.Any(e => e.Shown == "notes") && l.All.Any(e => e.Shown == "notes.txt"));
		FileEntry[] sized = FileReader.Read(root, plain with { Sort = FileSort.Size, Down = true }, CancellationToken.None).All.Where(e => !e.Folder).ToArray();
		Check("sort-size", sized[0].Name == "Backup.zip" && sized.Zip(sized.Skip(1)).All(p => p.First.Size >= p.Second.Size), sized[0].Name);
		FileEntry[] dated = FileReader.Read(root, plain with { Sort = FileSort.Changed, Down = true }, CancellationToken.None).All.Where(e => !e.Folder).ToArray();
		Check("sort-date", dated.Zip(dated.Skip(1)).All(p => p.First.Changed >= p.Second.Changed), dated[0].Name);
		FileReader.Listing grouped = FileReader.Read(root, plain with { Sort = FileSort.Changed, Down = true, Group = FileGroup.Changed }, CancellationToken.None);
		Check("groups", grouped.Groups.Length > 3 && grouped.Groups.Sum(g => g.Count) == grouped.All.Length && grouped.Groups.All(g => g.Title != null), string.Join(", ", grouped.Groups.Select(g => g.Title + " " + g.Count)));
		Check("read-missing", FileReader.Read(Path.Combine(root, "not there"), plain, CancellationToken.None).Trouble is { Length: > 5 } t, FileReader.Read(Path.Combine(root, "not there"), plain, CancellationToken.None).Trouble ?? "");
		FileReader.Listing computer = FileReader.Read(FilePlace.Computer, plain, CancellationToken.None);
		Check("computer", computer.All.Any(e => e.Drive && e.Path == @"C:\") && computer.Groups.Length >= 2, computer.All.Length + " in " + computer.Ms.ToString("0.0") + " ms");

		// places that are typed
		string? pick;
		Check("place-file", FilePlace.Of(Path.Combine(root, "notes.txt"), out pick) == root && pick == Path.Combine(root, "notes.txt"));
		Check("place-quoted", FilePlace.Of("\"" + root + "\\\"", out pick) == root && pick == null);
		Check("place-drive", FilePlace.Of("c:", out _)?.ToUpperInvariant() == @"C:\");
		Check("place-variable", FilePlace.Of("%SystemRoot%", out _)?.Equals(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase) == true);
		Check("place-shell", FilePlace.Of("shell:Downloads", out _) is { } dl && Directory.Exists(dl) && FilePlace.Of("shell:MyComputerFolder", out _) == FilePlace.Computer && FilePlace.Of("shell:RecycleBinFolder", out _) == FilePlace.Bin && FilePlace.Of("shell:AppsFolder", out _) == null);
		Check("place-none", FilePlace.Of(Path.Combine(root, "nothing here"), out _) == null);
		Check("place-above", FilePlace.Above(root) == Path.GetDirectoryName(root) && FilePlace.Above(@"C:\") == FilePlace.Computer && FilePlace.Above(FilePlace.Computer) == null);
		Check("place-way", string.Join(">", FilePlace.Way(@"C:\Windows\System32")) is string way && way.EndsWith(@"C:\>C:\Windows>C:\Windows\System32", StringComparison.Ordinal), string.Join(">", FilePlace.Way(@"C:\Windows\System32")));

		// acts, and taking them back
		FileUndo.QaClear();
		FileShell.QaQuiet = true;
		string from = Path.Combine(root, "notes.txt"), to = Path.Combine(root, "Notes 2.txt");
		Check("rename", FileShell.TryRename(from, "Notes 2.txt") == null && File.Exists(to) && FileUndo.Next != null, FileUndo.Next ?? "");
		Check("rename-taken", FileShell.TryRename(to, "Budget.xlsx") is { Length: > 3 } && File.Exists(to));
		Check("rename-signs", FileShell.TryRename(to, "a:b.txt") is { Length: > 3 } && File.Exists(to));
		FileUndo.QaBack();
		Check("rename-back", File.Exists(from) && !File.Exists(to));
		(int rc, bool stopped) = FileShell.Bring(new[] { from }, Path.Combine(root, "Assets"), move: false);
		Check("copy", rc == 0 && !stopped && File.Exists(from) && File.Exists(Path.Combine(root, "Assets", "notes.txt")));
		(rc, _) = FileShell.Bring(new[] { from, Path.Combine(root, "Drafts") }, Path.Combine(root, "Photos 2026"), move: true);
		Check("move", rc == 0 && !File.Exists(from) && Directory.Exists(Path.Combine(root, "Photos 2026", "Drafts", "Old")), "rc " + rc);
		FileUndo.QaBack();
		Check("move-back", File.Exists(from) && Directory.Exists(Path.Combine(root, "Drafts", "Old")) && !Directory.Exists(Path.Combine(root, "Photos 2026", "Drafts")));

		// the Recycle Bin, with one file made here, which leaves it again
		string gone = Path.Combine(root, "to be deleted " + Environment.ProcessId + ".txt");
		File.WriteAllText(gone, "own file of a test");
		FileUndo.QaClear();
		FileShell.RecycleNow(new[] { gone }, false);
		string? kept = FileBin.Kept(gone);
		Check("recycle", !File.Exists(gone) && kept != null && FileBin.Read(CancellationToken.None).Any(e => e.Name == Path.GetFileName(gone) && e.Was == root), kept ?? "not in the bin");
		FileUndo.QaBack();
		Check("recycle-back", File.Exists(gone) && File.ReadAllText(gone) == "own file of a test" && FileBin.Kept(gone) == null);
		FileShell.RecycleNow(new[] { gone }, false);
		kept = FileBin.Kept(gone);
		Check("burn", kept != null && FileBin.Burn(kept) && !File.Exists(kept) && FileBin.Kept(gone) == null);
		Check("burn-only-bin", !FileBin.Burn(from) && File.Exists(from));

		// what a drag would do
		string[] one = { from };
		DragDropEffects any = DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link;
		string sub = Path.Combine(root, "Assets");
		Check("drag-same-drive", FilesDrag.Effect(DragDropKeyStates.None, any, one, sub) == DragDropEffects.Move);
		Check("drag-other-drive", FilesDrag.Effect(DragDropKeyStates.None, any, one, root.StartsWith("C", StringComparison.OrdinalIgnoreCase) ? @"D:\" : @"C:\") == DragDropEffects.Copy);
		Check("drag-keys", FilesDrag.Effect(DragDropKeyStates.ControlKey, any, one, sub) == DragDropEffects.Copy && FilesDrag.Effect(DragDropKeyStates.ShiftKey, any, one, sub) == DragDropEffects.Move && FilesDrag.Effect(DragDropKeyStates.AltKey, any, one, sub) == DragDropEffects.Link);
		Check("drag-home", FilesDrag.Effect(DragDropKeyStates.None, any, one, root) == DragDropEffects.None && FilesDrag.Effect(DragDropKeyStates.None, any, new[] { sub }, sub) == DragDropEffects.None && FilesDrag.Effect(DragDropKeyStates.None, any, new[] { root }, sub) == DragDropEffects.None);

		// words in a folder and below it
		List<FileEntry> found = new List<FileEntry>();
		bool done = false;
		FilesSearch.Run(root, "report", false, false, CancellationToken.None, (f, _, end) =>
		{
			found = f.ToList();
			done |= end;
		});
		Check("search", done && found.Count == 4 && found.Any(f => f.Name == "report oldest.txt"), string.Join(", ", found.Select(f => f.Name)));

		// how it is kept
		FileManner m = new FileManner(FileView.Tiles, 96, FileSort.Size, true, FileGroup.Kind);
		Check("manner", FileManner.Of(m.Text) == m && FileManner.Of("x|y") == null);
		FilesKept.Manner(root, m);
		Check("manner-kept", FilesKept.Manner(root, StyleKind.Mac) == m && FilesKept.Manner(sub, StyleKind.Mac) != m);
		FilesKept.Set("view:" + root, null);

		// which windows open
		AppSettings s = new AppSettings { OwnFiles = true };
		// what is not touched
		string told = "", home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		FileShell.Tell = (_, text) => told = text;
		Check("stays", FileKnown.Stays(new[] { sub }) == null && FileKnown.Stays(new[] { Path.Combine(home, "x"), Path.Combine(home, "Desktop") }) != null && FileKnown.Stays(new[] { home + "\\" }) != null
			&& FileKnown.Stays(new[] { "C:\\" }) != null && FileKnown.Stays(new[] { Environment.SystemDirectory }) != null && FileKnown.Stays(new[] { Path.GetDirectoryName(home)! }) != null);
		string fast = FileKnown.QaStays = Path.Combine(root, "stays here"), away = Path.Combine(root, "Drafts");
		Directory.CreateDirectory(fast);
		bool name = FileShell.TryRename(fast, "Another") is string no && no.Contains("keeps");
		FileShell.Bring(new[] { fast }, away, move: true);
		bool moved = told.Length > 0 && Directory.Exists(fast);
		told = "";
		FileShell.Recycle(new[] { fast });
		Rest(200);
		Check("stays-put", name && moved && told.Length > 0 && Directory.Exists(fast), told);
		FileKnown.QaStays = null;
		Directory.Delete(fast);
		// a copy beside itself, and something else that came meanwhile
		string twin = Path.Combine(root, "twin.txt");
		File.WriteAllText(twin, "1");
		FileUndo.QaClear();
		FileShell.Bring(new[] { twin }, root, move: false);
		string[] copies = Directory.GetFiles(root, "twin - *.txt");
		string other = Path.Combine(root, "twins.txt");
		File.WriteAllText(other, "2");
		FileUndo.QaBack();
		Check("copy-beside", copies.Length == 1 && !File.Exists(copies[0]) && File.Exists(twin) && File.Exists(other), string.Join(", ", copies.Select(Path.GetFileName)));
		foreach (string f in new[] { twin, other })
		{
			File.Delete(f);
		}

		Check("own-off", !FileBrowser.Wanted(new AppSettings { OwnFiles = false }) && FileBrowser.Wanted(s));
	}

	// How light a row of a picture is.
	private static double Row(BitmapSource p, int y)
	{
		BitmapSource b = p.Format == PixelFormats.Bgra32 ? p : new FormatConvertedBitmap(p, PixelFormats.Bgra32, null, 0.0);
		byte[] row = new byte[b.PixelWidth * 4];
		b.CopyPixels(new Int32Rect(0, y, b.PixelWidth, 1), row, row.Length, 0);
		return Enumerable.Range(0, b.PixelWidth).Average(x => (row[x * 4] + row[x * 4 + 1] + row[x * 4 + 2]) / 3.0);
	}

	// ----- a window

	private static void Press(FilesWindow w, Key k) => w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!, 0, k) { RoutedEvent = Keyboard.PreviewKeyDownEvent });

	private static void Windows()
	{
		string root = Made("window");
		FileShell.QaQuiet = true;
		FileUndo.QaClear();
		foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 })
		{
			string n = kind.ToString().ToLowerInvariant() + "-";
			FilesKept.Set("view:" + root, null);
			FilesKept.Set("details", null);
			FilesWindow w = Show(root, kind);
			Check(n + "open", w.QaList.Count == 16 && w.Title == "window", w.QaList.Count + " items, " + w.QaStatus);
			w.QaList.Pick("Assets", show: true);
			Press(w, Key.Enter);
			Check(n + "enter", Until(() => w.Place == Path.Combine(root, "Assets") && w.QaList.Data.Place == w.Place), w.Place);
			Press(w, Key.Back);
			Check(n + "back", Until(() => w.QaList.Data.Place == root) && w.QaList.Focused?.Name == "Assets", w.QaList.Focused?.Name ?? "none");
			w.Ahead();
			Check(n + "ahead", Until(() => w.QaList.Data.Place == Path.Combine(root, "Assets")));
			w.Up();
			Check(n + "up", Until(() => w.QaList.Data.Place == root) && w.QaList.Focused?.Name == "Assets", w.QaList.Focused?.Name ?? "none");
			// what another program does is seen
			File.WriteAllText(Path.Combine(root, "came later.txt"), "x");
			Check(n + "watch-new", Until(() => w.QaList.Data.All.Any(e => e.Name == "came later.txt")));
			File.Delete(Path.Combine(root, "came later.txt"));
			Check(n + "watch-gone", Until(() => w.QaList.Data.All.All(e => e.Name != "came later.txt")));
			// a name is changed where it stands
			w.QaList.Pick("Budget.xlsx", show: true);
			Press(w, Key.F2);
			bool edits = w.QaList.QaEdit is { } b && b.Text == "Budget.xlsx" && b.SelectedText == "Budget";
			if (w.QaList.QaEdit is { } box)
			{
				box.Text = "Budget 2027.xlsx";
				w.QaList.EndEdit(true);
			}
			Check(n + "rename", edits && Until(() => w.QaList.Focused?.Name == "Budget 2027.xlsx") && File.Exists(Path.Combine(root, "Budget 2027.xlsx")), $"{edits} {w.QaList.Focused?.Name}");
			FileUndo.QaBack();
			Check(n + "rename-back", Until(() => w.QaList.Data.All.Any(e => e.Name == "Budget.xlsx")));
			// words
			w.QaSearch.Text = "report";
			Check(n + "search", Until(() => w.QaFinding && w.QaFoundDone) && w.QaList.Count == 4, $"{w.QaList.Count}: {Names(w)}");
			w.QaSearch.Text = "";
			Check(n + "search-end", Until(() => !w.QaFinding && w.QaList.Count == 16));
			// tabs
			w.QaNewTab(FilePlace.Computer);
			Check(n + "tab", Until(() => w.QaList.Data.Place == FilePlace.Computer) && w.QaTabCount == 2 && w.QaList.Data.All.Any(e => e.Drive));
			w.QaCloseTab(1);
			Check(n + "tab-closed", Until(() => w.QaList.Data.Place == root) && w.QaTabCount == 1);
			// the ways of showing them
			foreach (FileView v in new[] { FileView.Icons, FileView.Tiles, FileView.Columns, FileView.Details })
			{
				w.QaManner = w.QaManner with { View = v };
				bool ok = v == FileView.Columns ? Until(() => w.QaColumns >= 1 && w.QaList.Count == 16) : Until(() => w.QaList.View == v && w.QaList.Count == 16 && w.QaColumns == 0);
				Check(n + "view-" + v.ToString().ToLowerInvariant(), ok, w.QaColumns + " columns, " + w.QaList.Count);
				if (v == FileView.Columns)
				{
					int had = w.QaColumns;
					w.QaList.Pick("Drafts", show: true);
					Check(n + "column-opens", Until(() => w.QaColumns == had + 1) && w.Place == Path.Combine(root, "Drafts"), $"{had} -> {w.QaColumns}, {w.Place}");
					w.Up();
					Until(() => w.QaColumns == had);
				}
			}
			w.Go(root);
			Until(() => w.QaList.Data.Place == root);
			// details: the size of a folder is counted
			w.QaList.Pick("Drafts", show: true);
			if (kind != StyleKind.Windows7)
			{
				w.QaDetailsSwitch();
			}
			Check(n + "details", Until(() => w.QaDetails.QaBytes == 14L), w.QaDetails.QaBytes.ToString());
			w.Close();
			Rest(30);
			Check(n + "closed", !FilesWindow.IsOpen);
		}
		// a folder that is taken away while it is shown
		string gone = Path.Combine(root, "Drafts", "Old");
		FilesWindow g = Show(gone, StyleKind.Windows11);
		Directory.Delete(gone, recursive: true);
		Check("folder-gone", Until(() => g.Place == Path.Combine(root, "Drafts")), g.Place);
		g.Close();
		Rest(30);
	}

	// ----- pictures

	private static BitmapSource Shot(FilesWindow w, double scale)
	{
		w.UpdateLayout();
		RenderTargetBitmap r = new RenderTargetBitmap((int)(w.ActualWidth * scale), (int)(w.ActualHeight * scale), 96.0 * scale, 96.0 * scale, PixelFormats.Pbgra32);
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext d = v.RenderOpen())
		{
			Rect all = new Rect(0.0, 0.0, w.ActualWidth, w.ActualHeight);
			if (ShellTheme.IsDark)
			{
				d.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x3A, 0x2C, 0x26), Color.FromRgb(0x1D, 0x22, 0x2C), 20.0), null, all);
			}
			else
			{
				d.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xF3, 0xDD, 0xC8), Color.FromRgb(0xC9, 0xDC, 0xF0), 20.0), null, all);
			}
			if (w.Background is { } b && b != Brushes.Transparent)
			{
				d.DrawRectangle(b, null, all);
			}
		}
		r.Render(v);
		r.Render((Visual)w.Content);
		r.Freeze();
		return r;
	}

	private static void Pictures()
	{
		string root = Made("Projects");
		foreach (bool dark in new[] { true, false })
		{
			ShellTheme.ForceForTest(dark);
			foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 })
			{
				string n = kind.ToString().ToLowerInvariant() + (dark ? "-dark-" : "-light-");
				FilesKept.Set("view:" + root, new FileManner(FileView.Details, 64, FileSort.Name, false, FileGroup.None).Text);
				FilesKept.Set("details", null);
				FilesWindow w = Show(root, kind, glass: kind is StyleKind.Mac or StyleKind.Windows11 or StyleKind.Windows7, w: 1020.0, h: 600.0);
				w.QaList.Pick("Contract signed.pdf", show: true);
				Rest(450);
				Save(Shot(w, 1.0), Path.Combine(_out, n + "list.png"));
				w.QaManner = w.QaManner with { View = FileView.Icons, Icon = 96 };
				w.QaList.Pick("Sunset.png", show: true);
				if (kind != StyleKind.Windows7)
				{
					w.QaDetailsSwitch();
				}
				w.QaNewTab(root);
				Rest(700);
				w.QaList.Pick("Sunset.png", show: true);
				Rest(250);
				Check(n + "pictures", Until(() => w.QaList.Data.All.Where(e => e.Ext == ".png").All(e => e.Picture is BitmapSource p && Math.Max(p.PixelWidth, p.PixelHeight) == 96)), string.Join(", ", w.QaList.Data.All.Where(e => e.Ext == ".png").Select(e => e.PictureFor + ": " + (e.Picture as BitmapSource)?.PixelWidth + "x" + (e.Picture as BitmapSource)?.PixelHeight)));
				// (the test pictures are lighter at the top)
				Check(n + "pictures-upright", w.QaList.Data.All.Where(e => e.Ext == ".png").All(e => e.Picture is BitmapSource p && Row(p, 4) > Row(p, p.PixelHeight - 5) + 20.0));
				Rest(120);
				Save(Shot(w, 1.0), Path.Combine(_out, n + "icons.png"));
				if (dark)
				{
					if (kind != StyleKind.Windows7)
					{
						w.QaDetailsSwitch();
					}
					w.QaManner = w.QaManner with { View = FileView.Columns };
					Until(() => w.QaColumns >= 1 && w.QaList.Count > 0);
					w.QaList.Pick("Drafts", show: true);
					Rest(350);
					Save(Shot(w, 1.0), Path.Combine(_out, n + "columns.png"));
					w.QaManner = w.QaManner with { View = FileView.Details, Group = FileGroup.Changed, Sort = FileSort.Changed, Down = true };
					w.Go(root);
					Rest(300);
					Save(Shot(w, 1.0), Path.Combine(_out, n + "groups.png"));
					w.Go(FilePlace.Computer);
					Rest(400);
					Save(Shot(w, 1.0), Path.Combine(_out, n + "computer.png"));
					w.QaSearch.Text = "report";
					w.Go(root);
					w.QaSearch.Text = "report";
					Until(() => w.QaFinding && w.QaFoundDone);
					Rest(250);
					Save(Shot(w, 1.0), Path.Combine(_out, n + "search.png"));
				}
				w.Close();
				Rest(20);
			}
		}
	}

	// ----- anything, in any order

	private static void Rough(int seed)
	{
		string root = Made("rough", 300);
		FileShell.QaQuiet = true;
		Random r = new Random(seed);
		List<string> trouble = new List<string>(), last = new List<string>();
		Dispatcher.CurrentDispatcher.UnhandledException += (_, e) =>
		{
			trouble.Add(string.Join(", ", last.TakeLast(6)) + ": " + e.Exception);
			e.Handled = true;
		};
		int acts = 0;
		double slowest = 0.0;
		string slow = "";
		foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 })
		{
			FilesWindow w = Show(root, kind, glass: true);
			long end = Environment.TickCount64 + 11000L;
			int made = 0;
			while (Environment.TickCount64 < end)
			{
				int what = r.Next(34);
				last.Add(kind + " " + what);
				long t0 = Stopwatch.GetTimestamp();
				FileList l = w.QaList;
				try
				{
					switch (what)
					{
					case 0: w.QaManner = w.QaManner with { View = (FileView)r.Next(4) }; break;
					case 1: w.QaManner = w.QaManner with { Icon = FileZoom.Sizes[r.Next(FileZoom.Sizes.Length)] }; break;
					case 2: w.QaManner = w.QaManner with { Sort = (FileSort)r.Next(5), Down = r.Next(2) == 0 }; break;
					case 3: w.QaManner = w.QaManner with { Group = (FileGroup)r.Next(3) }; break;
					case 4: w.Back(); break;
					case 5: w.Ahead(); break;
					case 6: if (w.Place.Length > root.Length) { w.Up(); } break;
					case 7: w.Go(root); break;
					case 8: w.Go(FilePlace.Computer); break;
					case 9: w.Go(Path.Combine(root, "Drafts")); break;
					case 10: w.QaNewTab(root); break;
					case 11: if (w.QaTabCount > 1) { w.QaCloseTab(r.Next(w.QaTabCount)); } break;
					case 12: w.QaSearch.Text = new[] { "re", "item 1", "o", "nothing at all", "*.txt" }[r.Next(5)]; break;
					case 13: w.QaSearch.Text = ""; break;
					case 14: if (l.Count > 0) { l.QaChoose(r.Next(l.Count), r.Next(3) == 0, r.Next(3) == 0); } break;
					case 15: l.PickAll(); break;
					case 16: l.PickNone(); break;
					case 17: l.QaScroll(r.NextDouble() * l.QaHeight); break;
					case 18: Press(w, new[] { Key.Down, Key.Up, Key.Left, Key.Right, Key.Home, Key.End, Key.PageDown, Key.PageUp }[r.Next(8)]); break;
					case 19: Press(w, Key.F2); break;
					case 20: if (l.QaEdit is { } b) { b.Text = "renamed " + made++ + ".txt"; l.EndEdit(true); } break;
					case 21: l.EndEdit(false); break;
					case 22: (w.Width, w.Height) = (r.Next(520, 1500), r.Next(340, 900)); break;
					case 23: w.QaDetailsSwitch(); break;
					case 24: File.WriteAllText(Path.Combine(root, "new " + made++ + ".txt"), "x"); break;
					case 25: if (Directory.GetFiles(root, "new *.txt") is { Length: > 0 } f) { File.Delete(f[0]); } break;
					case 26: Press(w, Key.F5); break;
					case 27: Press(w, Key.Escape); break;
					case 28: if (l.Focused is { Folder: true, Drive: false } && w.Place.StartsWith(root, StringComparison.OrdinalIgnoreCase)) { Press(w, Key.Enter); } break;
					case 29: Directory.CreateDirectory(Path.Combine(root, "Drafts", "dir " + made++)); break;
					case 30: l.OnLetters("r"); break;
					case 31: if (Directory.Exists(Path.Combine(root, "Drafts")) && Directory.GetDirectories(Path.Combine(root, "Drafts"), "dir *") is { Length: > 0 } d) { Directory.Delete(d[^1], true); } break;
					case 32: FileUndo.QaBack(); break;
					case 33: w.QaWay.Type(); break;
					}
					w.UpdateLayout();
				}
				catch (Exception ex)
				{
					trouble.Add(string.Join(", ", last.TakeLast(6)) + ": " + ex);
				}
				double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
				if (ms > slowest)
				{
					(slowest, slow) = (ms, kind + " " + what + ", " + w.Place + ", " + l.Count);
				}
				acts++;
				Rest(r.Next(3) == 0 ? 25 : 1);
			}
			w.Go(root);
			Check(kind + "-still-right", Until(() => !w.QaFinding && w.QaList.Data.Place == root && w.QaList.Data.All.Count(e => !e.Folder) == Directory.GetFiles(root).Count(p => (File.GetAttributes(p) & FileAttributes.Hidden) == 0)), w.QaList.Data.All.Length + " shown, " + w.QaList.Data.Place);
			w.Close();
			Rest(60);
		}
		Check("rough", trouble.Count == 0, $"{acts} acts, seed {seed}, slowest {slowest:0} ms at {slow}{(trouble.Count > 0 ? "\n" + string.Join("\n", trouble.Take(6)) : "")}");
	}

	// ----- times

	private static void Speed(string? folder)
	{
		string few = Made("few"), many = folder ?? Made("many", 10000);
		FileReader.Wish plain = new FileReader.Wish(FileSort.Name, false, FileGroup.None, false, false);
		void Say(string s) => Lines.Add("     " + s);
		double Best(int n, Func<double> run) => Enumerable.Range(0, n).Select(_ => run()).OrderBy(x => x).ElementAt(n / 2);
		Say($"reading {FileReader.Read(few, plain, CancellationToken.None).All.Length} files: {Best(9, () => FileReader.Read(few, plain, CancellationToken.None).Ms):0.00} ms");
		Say($"reading {FileReader.Read(many, plain, CancellationToken.None).All.Length} files: {Best(5, () => FileReader.Read(many, plain, CancellationToken.None).Ms):0.0} ms");
		string sys = Environment.SystemDirectory;
		Say($"reading System32, {FileReader.Read(sys, plain, CancellationToken.None).All.Length} files: {Best(5, () => FileReader.Read(sys, plain, CancellationToken.None).Ms):0.0} ms");
		foreach ((string name, string place) in new[] { ("few", few), ("10,000", many), ("System32", sys), ("This PC", FilePlace.Computer) })
		{
			List<double> first = new List<double>();
			List<string> parts = new List<string>();
			for (int i = 0; i < 6; i++)
			{
				FileList? list = null;
				long t0 = Stopwatch.GetTimestamp();
				FilesLook.ForTest = StyleKind.Mac;
				FilesWindow w = new FilesWindow(place, null, t0, StyleKind.Mac, true) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000.0, Top = -6000.0, ShowActivated = false };
				bool drawn = false;
				double made = Stopwatch.GetElapsedTime(t0).TotalMilliseconds, handle = 0.0, at = 0.0;
				w.SourceInitialized += delegate { handle = Stopwatch.GetElapsedTime(t0).TotalMilliseconds; };
				w.ContentRendered += delegate { (drawn, at) = (true, Stopwatch.GetElapsedTime(t0).TotalMilliseconds); };
				w.Show();
				double shown = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
				list = w.QaList;
				Until(() => drawn && list.Count > 0, 8000);
				first.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
				parts.Add($"made {made:0}, handle {handle:0}, shown {shown:0}, drawn {at:0}");
				w.Close();
				Rest(40);
			}
			Say($"window on {name}: first {first[0]:0} ms, then {string.Join(" ", first.Skip(1).Select(x => x.ToString("0")))} ms");
			Say("  " + parts[^1]);
		}
		GC.Collect(2, GCCollectionMode.Aggressive, true, true);
		long before = AfterWindow.Private();
		FilesWindow m = Show(many, StyleKind.Mac, true);
		Rest(800);
		long open = AfterWindow.Private();
		m.QaList.QaScroll(m.QaList.QaHeight / 2.0);
		Rest(300);
		long t = Stopwatch.GetTimestamp();
		for (int i = 0; i < 40; i++)
		{
			m.QaList.QaScroll(m.QaList.QaHeight / 2.0 + i * 60.0);
			m.UpdateLayout();
			Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Loaded, (Action)delegate { });
		}
		Say($"scrolling 10,000: {Stopwatch.GetElapsedTime(t).TotalMilliseconds / 40.0:0.00} ms a step");
		m.Close();
		Rest(200);
		GC.Collect(2, GCCollectionMode.Aggressive, true, true);
		GC.WaitForPendingFinalizers();
		GC.Collect(2, GCCollectionMode.Aggressive, true, true);
		Rest(200);
		Say($"memory: {before / 1048576} MB before, {open / 1048576} MB open on 10,000 files, {AfterWindow.Private() / 1048576} MB after");
	}
}
