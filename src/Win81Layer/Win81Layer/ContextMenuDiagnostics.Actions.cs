#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Win81Layer;

// Every action of the file and desktop menus, done for real by clicking its row, on files made for the test in a scratch
// folder, and timed from the click to the result. The clipboard and the Recycle Bin are left as they were.
internal static partial class ContextMenuDiagnostics
{
	private static async Task<List<string>> RunActions()
	{
		List<string> lines = new List<string>();
		string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Win81Layer menu test");
		void Check(string name, bool ok, string detail = "") => lines.Add((ok ? "PASS " : "FAIL ") + name + (detail.Length > 0 ? ": " + detail : ""));
		string New(string name, string text = "test")
		{
			string path = Path.Combine(root, name);
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			File.WriteAllText(path, text);
			return path;
		}
		async Task Act(string name, ContextMenu menu, string row, Func<bool> done, int budgetMs)
		{
			MenuItem? item = Find(menu, row);
			if (item == null || item.Visibility != Visibility.Visible)
			{
				Check(name, false, "no row \"" + row + "\"");
				return;
			}
			Stopwatch watch = Stopwatch.StartNew();
			item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
			while (!Try(done) && watch.ElapsedMilliseconds < 10000)
			{
				await Task.Delay(5);
			}
			long ms = watch.ElapsedMilliseconds;
			Check(name, ms <= budgetMs, ms >= 10000 ? "nothing happened" : ms + " ms (limit " + budgetMs + ")");
		}
		ContextMenu Menu(string path) => FileContextMenu.Build(path, Directory.Exists(path));
		ContextMenu Many(params string[] paths) => FileContextMenu.Build(new DesktopPick(paths[0], false, paths), delegate { });

		IDataObject? clipboard = SaveClipboard();
		try
		{
			if (Directory.Exists(root))
			{
				Directory.Delete(root, recursive: true);
			}
			Directory.CreateDirectory(root);
			string sub = Path.Combine(root, "Έγγραφα v1.2");
			Directory.CreateDirectory(sub);

			// copy, cut, paste, path
			string note = New("σημείωση 1.txt", "καλημέρα");
			await Act("copy", Menu(note), "Copy", () => Clipboard.GetFileDropList().Cast<string>().SequenceEqual(new string[] { note }), 1000);
			await Act("paste-into-folder", Menu(sub), "Paste into folder", () => File.Exists(Path.Combine(sub, "σημείωση 1.txt")), 1500);
			FileShell.PasteInto(root);
			Check("paste-next-to-the-original", await Until(() => Directory.GetFiles(root, "σημείωση 1*.txt").Length == 2, 3000), string.Join(", ", Directory.GetFiles(root).Select(Path.GetFileName)));
			string move = New("move me.txt");
			await Act("cut", Menu(move), "Cut", () => Clipboard.GetFileDropList().Contains(move), 1000);
			await Act("paste-moves-a-cut-file", Menu(sub), "Paste into folder", () => File.Exists(Path.Combine(sub, "move me.txt")) && !File.Exists(move), 1500);
			int lost = 0;
			string lostWhy = "";
			for (int i = 1; i <= 25; i++)
			{
				// as fast as a machine can: cut, paste at once, look
				string quick = New("quick " + i + ".txt");
				FileShell.Cut(quick);
				bool onClipboard = await Until(() => Clipboard.GetFileDropList().Contains(quick), 2000);
				FileShell.PasteInto(sub);
				if (!await Until(() => !File.Exists(quick) && File.Exists(Path.Combine(sub, Path.GetFileName(quick))), 2500))
				{
					// late (the disk or the virus scanner was busy) or never, and what the clipboard held
					lost++;
					Stopwatch late = Stopwatch.StartNew();
					bool came = await Until(() => !File.Exists(quick) && File.Exists(Path.Combine(sub, Path.GetFileName(quick))), 4000);
					string held = "";
					Try(() => { held = string.Join("|", Clipboard.GetFileDropList().Cast<string>().Select(Path.GetFileName)); return true; });
					lostWhy += $"; #{i} cut seen={onClipboard} {(came ? $"came {2500 + late.ElapsedMilliseconds} ms after the paste" : $"never (source there={File.Exists(quick)}, copy there={File.Exists(Path.Combine(sub, Path.GetFileName(quick)))}, clipboard={held})")} {FileShell.LastPaste}";
				}
			}
			Check("cut-and-paste-25-times", lost == 0, lost + " lost" + lostWhy);

			// the same while another program keeps opening the clipboard (a clipboard manager, a remote desktop, the virus scanner)
			(int copied, int none, string how) = await Contended(sub, New, wait: true);
			Check("cut-stays-a-cut-on-a-busy-clipboard", copied == 0 && none == 0, copied + " copied, " + none + " not pasted" + how);
			(copied, none, how) = await Contended(sub, New, wait: false);
			Check("paste-right-after-the-cut", copied == 0 && none == 0, copied + " copied, " + none + " not pasted" + how);

			// cut in another program: its files come when asked for (as Explorer's do), and the clipboard is empty after the move
			string foreign = New("from another program.txt"), arrived = Path.Combine(sub, "from another program.txt");
			DataObject theirs = new DataObject();
			theirs.SetFileDropList(new System.Collections.Specialized.StringCollection { foreign });
			theirs.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(2)));
			await Until(() => { Clipboard.SetDataObject(theirs, copy: false); return true; }, 1000);
			FileShell.PasteInto(sub);
			bool moved = await Until(() => File.Exists(arrived) && !File.Exists(foreign), 2500);
			Check("cut-in-another-program", moved && await Until(() => !Clipboard.ContainsFileDropList(), 1000), "moved=" + moved + " " + FileShell.LastPaste);
			File.Delete(arrived);
			// what we cut is a cut for other programs too: they read it their own way
			string[] pair = new string[] { New("ένα.txt"), New("δύο.txt") };
			FileShell.Cut(pair);
			Check("cut-read-by-another-program", await Until(() => Clipboard.GetFileDropList().Cast<string>().SequenceEqual(pair) && Clipboard.GetData("Preferred DropEffect") is MemoryStream m && m.ReadByte() == 2, 1000));
			// held for longer than anyone waits: said, and nothing moved or copied
			string said = "";
			Action<string, string> tell = FileShell.Tell;
			FileShell.Tell = (title, text) => said = title + ": " + text;
			bool holding = false;
			System.Threading.Thread hold = new System.Threading.Thread((System.Threading.ThreadStart)delegate
			{
				using FileShell.ClipboardWindow window = new FileShell.ClipboardWindow();   // (without one, any other program may take it over)
				while (!OpenClipboard(window.Handle)) { System.Threading.Thread.Sleep(1); }
				holding = true;
				System.Threading.Thread.Sleep(3600);
				CloseClipboard();
			}) { IsBackground = true };
			hold.Start();
			await Until(() => holding, 3000);   // (a program that watches the clipboard may have it for a moment first)
			FileShell.PasteInto(sub);
			bool told = await Until(() => said.StartsWith("Paste: "), 3500);
			await Until(() => !hold.IsAlive, 1500);
			FileShell.Tell = tell;
			Check("busy-clipboard-is-said", told && pair.All(File.Exists) && !File.Exists(Path.Combine(sub, "ένα.txt")), said + " / " + FileShell.LastPaste);
			File.Delete(Path.Combine(sub, "ένα.txt"));
			File.Delete(Path.Combine(sub, "δύο.txt"));
			File.Delete(pair[0]);
			File.Delete(pair[1]);
			await Act("copy-path", Menu(note), "Copy path", () => Clipboard.GetText() == note, 1000);
			await Act("copy-path-quotes", Menu(note), "Copy path in quotes", () => Clipboard.GetText() == "\"" + note + "\"", 1000);

			// delete
			for (int i = 1; i <= 3; i++)
			{
				string gone = New("delete " + i + ".txt");
				await Act("delete-" + i, Menu(gone), "Delete", () => !File.Exists(gone), 700);
			}
			string[] five = Enumerable.Range(1, 5).Select(i => New("many " + i + ".txt")).ToArray();
			await Act("delete-5-selected", Many(five), "Delete 5 items", () => five.All(f => !File.Exists(f)), 900);
			string folder = Path.GetDirectoryName(New("full folder\\inside.txt"))!;
			await Act("delete-folder", Menu(folder), "Delete", () => !Directory.Exists(folder), 900);

			// rename
			string old = New("old.txt");
			Check("rename", FileShell.TryRename(old, "νέο όνομα.txt") == null && File.Exists(Path.Combine(root, "νέο όνομα.txt")) && !File.Exists(old));
			Check("rename-capitals-only", FileShell.TryRename(sub, "ΈΓΓΡΑΦΑ v1.2") == null && Directory.GetDirectories(root).Any(d => d.EndsWith("ΈΓΓΡΑΦΑ v1.2", StringComparison.Ordinal)));
			string taken = New("taken.txt");
			Check("rename-says-why-not", FileShell.TryRename(taken, "νέο όνομα.txt") is { } why && why.Contains("already exists") && FileShell.TryRename(taken, "a/b") != null && FileShell.TryRename(taken, " ") != null && File.Exists(taken));
			using (FileStream held = new FileStream(taken, FileMode.Open, FileAccess.Read, FileShare.None))
			{
				Check("rename-file-in-use", FileShell.TryRename(taken, "free.txt") is { } busy && busy.Contains("using it"));
			}
			Check("rename-hides-lnk-ending", FileShell.HiddenExtension("C:\\x\\NEXUS.lnk") == ".lnk" && FileShell.HiddenExtension(root) == "");

			// shortcuts
			await Act("create-shortcut", Menu(note), "Create shortcut", () => ShellLinkFile.Target(Path.Combine(root, "σημείωση 1 - Shortcut.lnk")) == note, 1000);
			await Act("delete-shortcut", Menu(Path.Combine(root, "σημείωση 1 - Shortcut.lnk")), "Delete", () => !File.Exists(Path.Combine(root, "σημείωση 1 - Shortcut.lnk")), 700);

			// open: started in its own folder, as by a double-click
			string batch = New("run me.cmd", "@cd > \"%~dp0where.txt\"\r\n");
			string where = Path.Combine(root, "where.txt");
			await Act("open-in-its-own-folder", Menu(batch), "Open", () => ReadNow(where).Trim() == root, 2500);
			File.Delete(where);
			await Act("run-as-administrator", Menu(batch), "Run as administrator", () => ReadNow(where).Trim() == root, 2500);

			// 7-Zip, or the launcher's own ZIP
			if (ArchiveTools.Available)
			{
				await Act("compress-zip", Menu(note), "ZIP file", () => Closed(Path.Combine(root, "σημείωση 1.zip")), 2500);
				await Act("compress-7z-folder-with-a-dot", Menu(sub), "7z file (smaller)", () => Closed(Path.Combine(root, "ΈΓΓΡΑΦΑ v1.2.7z")), 2500);
				string[] two = new string[] { New("α.txt"), New("β.txt") };
				await Act("compress-selected", Many(two), "ZIP file", () => Closed(Path.Combine(root, "α.zip")) && ZipCount(Path.Combine(root, "α.zip")) == 2, 2500);
				await Act("extract-to-a-new-folder", Menu(Path.Combine(root, "α.zip")), "Extract to a new folder", () => File.Exists(Path.Combine(root, "α", "β.txt")), 2500);
				File.Delete(two[0]);
				File.Delete(two[1]);
				await Act("extract-here", Menu(Path.Combine(root, "α.zip")), "Extract here", () => two.All(File.Exists), 2500);
			}
			FileShell.SendToZip(sub);
			Check("own-zip", await Until(() => Closed(Path.Combine(root, "ΈΓΓΡΑΦΑ v1.2.zip")) && ZipCount(Path.Combine(root, "ΈΓΓΡΑΦΑ v1.2.zip")) == 27, 3000));

			// properties: the window opens; it is closed again
			await Act("properties", Menu(note), "Properties", () => CloseDialog("σημείωση 1"), 3000);
			await Act("properties-of-the-recycle-bin", FileContextMenu.Build(DesktopShell.RecycleBinItem, isDir: false), "Properties", () => CloseDialog(DesktopShell.LabelOf(DesktopShell.RecycleBinItem)), 3000);

			// Windows' share window for a file (only when asked for: it covers the screen for a moment)
			if (Array.IndexOf(Environment.GetCommandLineArgs(), "share") >= 0)
			{
				HashSet<nint> before = Windows();
				Stopwatch watch = Stopwatch.StartNew();
				Window? host = FileVerbs.Share(new string[] { note });
				await Until(() => Windows().Any(w => !before.Contains(w) && Describe(w).Contains("Share", StringComparison.OrdinalIgnoreCase)), 6000);
				Check("share-window", host != null, watch.ElapsedMilliseconds + " ms, new windows: " + string.Join("; ", Windows().Where(w => !before.Contains(w)).Select(Describe)));
				await Task.Delay(1500);
				host?.Close();
			}

			// rows per kind of file
			List<string> Rows(string name) => Visible(FileContextMenu.Build(Path.Combine(root, name), isDir: false));
			List<string> text = Rows("a.txt"), picture = Rows("a.png"), script = Rows("a.ps1"), bat = Rows("a.bat"), disc = Rows("a.iso"), link = Rows("a.lnk"), app = Rows("a.exe");
			Check("rows-text", text.Contains(FileVerbs.EditsInNotes ? "Edit in Notes" : "Edit in Notepad") && text.Contains("Open with") && text.Contains("Print") == FileVerbs.PrintingWorks && !text.Contains("Set as wallpaper") && !text.Contains("Run as administrator"), string.Join(" | ", text));
			Check("rows-picture", picture.Contains("Set as wallpaper") && picture.Contains("Print") == FileVerbs.PrintingWorks && !picture.Contains("Edit in Notepad"), string.Join(" | ", picture));
			Check("rows-scripts", script.Contains("Run with PowerShell") && script.Contains(FileVerbs.EditsInNotes ? "Edit in Notes" : "Edit in Notepad") && bat.Contains("Run as administrator") && !bat.Contains("Run with PowerShell"));
			Check("rows-disc-image", disc.Contains("Mount as a drive") && !text.Contains("Mount as a drive"));
			Check("rows-shortcut-and-program", link.Contains("Run as administrator") && app.Contains("Run as administrator") && !link.Contains("Compress") && !link.Contains("Full Windows menu"));
			List<string> many = Visible(Many(five));
			Check("rows-many", many.Contains("Copy 5 items") && many.Contains("Full Windows menu") && !many.Contains("Rename"), string.Join(" | ", many));

			// the desktop menu's New rows, with the scratch folder as the desktop
			DesktopShell.TestDir = Path.Combine(root, "desktop");
			Directory.CreateDirectory(DesktopShell.TestDir);
			string desk = DesktopShell.TestDir;
			DesktopShell.CreateFolder("New folder");
			Check("new-folder", await Until(() => Directory.Exists(Path.Combine(desk, "New folder")), 2000));
			DesktopShell.CreateFolder("New folder");
			Check("new-folder-again", await Until(() => Directory.Exists(Path.Combine(desk, "New folder (2)")), 2000));
			DesktopShell.CreateFile(new ShellNewItem { Label = "Text Document", Ext = ".txt", Kind = ShellNewKind.NullFile }, "New Text Document");
			DesktopShell.CreateFile(new ShellNewItem { Label = "Text Document", Ext = ".txt", Kind = ShellNewKind.NullFile }, "notes.md");
			Check("new-text", await Until(() => File.Exists(Path.Combine(desk, "New Text Document.txt")) && File.Exists(Path.Combine(desk, "notes.md")), 2000));
			List<ShellNewItem> kinds = ShellNewItems.Enumerate();
			foreach (ShellNewItem kind in kinds)
			{
				DesktopShell.CreateFile(kind, "Νέο " + kind.Ext.TrimStart('.'));
			}
			Check("new-every-kind", await Until(() => kinds.All(k => File.Exists(Path.Combine(desk, "Νέο " + k.Ext.TrimStart('.') + "." + k.Ext.TrimStart('.')))), 4000), string.Join(" ", kinds.Select(k => k.Ext)));
			DesktopShell.CreateShortcut("https://example.com/a", "Σελίδα");
			DesktopShell.CreateShortcut(note, "Σημείωση");
			Check("new-shortcut", await Until(() => ReadNow(Path.Combine(desk, "Σελίδα.url")).Contains("URL=https://example.com/a") && ShellLinkFile.Target(Path.Combine(desk, "Σημείωση.lnk")) == note, 2000));
			await Act("desktop-paste", DesktopWithFile(note), "Paste", () => File.Exists(Path.Combine(desk, "σημείωση 1.txt")), 1500);
			DesktopShell.TestDir = null;

			// the real desktop, only read: each icon must be found as the exact file behind it
			Check("desktop-asked-only-when-it-stands", !DesktopView.MayAsk(3500, 60000) && !DesktopView.MayAsk(60000, 1000) && DesktopView.MayAsk(12000, 3000), DesktopView.Ready ? "ready" : "waits");
			bool ready = await Task.Run(() => DesktopView.WaitReady(15000));
			(int count, int exact, double ms, string wrong) = await OnSta(ReadDesktop);
			Check("desktop-icons-are-exact", count > 0 && exact == count, $"{exact} of {count}, {ms:F1} ms each{wrong}" + (ready && count == 0 ? " (Explorer does not list its desktop in this session)" : string.Empty));
		}
		catch (Exception ex)
		{
			lines.Add("FAIL actions: " + ex);
		}
		finally
		{
			DesktopShell.TestDir = null;
			RestoreClipboard(clipboard);
			lines.Add(CheckToggleGap());
			lines.Add(await CheckEmptyBinRow("while-the-bin-has-items"));
			int purged = PurgeRecycled(root);
			lines.Add(await CheckEmptyBinRow("after-the-clean-up"));
			try
			{
				Directory.Delete(root, recursive: true);
			}
			catch (Exception ex)
			{
				lines.Add("FAIL clean-up: " + ex.Message);
			}
			lines.Add("PASS clean-up: " + purged + " test item(s) taken out of the Recycle Bin");
		}
		return lines;
	}

	// The longest label of a menu sets its width, so it is the one that could touch its switch.
	private static string CheckToggleGap()
	{
		MenuItem row = TaskbarContextMenu.Check("Auto arrange icons", false, delegate { });
		row.ApplyTemplate();
		row.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
		row.Arrange(new Rect(row.DesiredSize));
		row.UpdateLayout();
		FrameworkElement toggle = (FrameworkElement)row.Template.FindName("Toggle", row);
		ContentPresenter label = ((Grid)toggle.Parent).Children.OfType<ContentPresenter>().First(c => Grid.GetColumn(c) == 1);
		double end = label.TranslatePoint(default, row).X + label.DesiredSize.Width - label.Margin.Left;
		double gap = toggle.TranslatePoint(default, row).X - end;
		return $"{(gap >= 12.0 ? "PASS" : "FAIL")} label-keeps-clear-of-its-switch: {gap:0.#} DIP";
	}

	// "Empty Recycle Bin" follows the real bin: usable with items in it, grey without. The bin itself is never emptied here.
	private static async Task<string> CheckEmptyBinRow(string when)
	{
		MenuItem row = TaskbarContextMenu.EmptyBinRow();
		long items = TaskbarContextMenu.BinItems();
		row.IsEnabled = items == 0;   // the wrong way round, so that only a real answer can pass
		TaskbarContextMenu.RefreshEmptyBinRow(row);
		bool ok = await Until(() => row.IsEnabled == (items != 0), 3000);
		return $"{(ok ? "PASS" : "FAIL")} empty-bin-row-{when}: {items} item(s), {(row.IsEnabled ? "usable" : "grey")}";
	}

	private static ContextMenu DesktopWithFile(string path)
	{
		Clipboard.SetFileDropList(new System.Collections.Specialized.StringCollection { path });
		return DesktopContextMenu.Build();
	}

	private static (int Count, int Exact, double Ms, string Wrong) ReadDesktop()
	{
		int count = DesktopView.Count(), exact = 0;
		StringBuilder wrong = new StringBuilder();
		double ms = 0.0;
		for (int i = 0; i < count; i++)
		{
			string label = DesktopView.LabelAt(i) ?? string.Empty;
			Stopwatch watch = Stopwatch.StartNew();
			DesktopPick? pick = DesktopView.Pick(i, label, select: false);
			ms += watch.Elapsed.TotalMilliseconds;
			if (pick != null && (DesktopShell.IsSystemItem(pick.Path) || File.Exists(pick.Path) || pick.IsDir) && DesktopShell.LabelOf(pick.Path) == label)
			{
				exact++;
			}
			else
			{
				wrong.Append(", not found: ").Append(label);
			}
		}
		return (count, exact, ms / Math.Max(1, count), wrong.ToString());
	}

	private static Task<T> OnSta<T>(Func<T> work)
	{
		TaskCompletionSource<T> done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
		System.Threading.Thread thread = new System.Threading.Thread((System.Threading.ThreadStart)delegate
		{
			try { done.SetResult(work()); }
			catch (Exception ex) { done.SetException(ex); }
		}) { IsBackground = true };
		thread.SetApartmentState(System.Threading.ApartmentState.STA);
		thread.Start();
		return done.Task;
	}

	private static MenuItem? Find(ItemsControl menu, string header)
	{
		foreach (MenuItem item in menu.Items.OfType<MenuItem>())
		{
			if (item.Header as string == header)
			{
				return item;
			}
			if (Find(item, header) is { } inner)
			{
				return inner;
			}
		}
		return null;
	}

	private static List<string> Visible(ItemsControl menu)
	{
		List<string> rows = new List<string>();
		foreach (MenuItem item in menu.Items.OfType<MenuItem>().Where(i => i.Visibility == Visibility.Visible))
		{
			rows.Add(item.Header as string ?? "");
			if (item.Header as string == "More")
			{
				rows.AddRange(Visible(item));
			}
		}
		return rows;
	}

	private static async Task<bool> Until(Func<bool> done, int limitMs)
	{
		Stopwatch watch = Stopwatch.StartNew();
		while (watch.ElapsedMilliseconds < limitMs)
		{
			if (Try(done))
			{
				return true;
			}
			await Task.Delay(10);
		}
		return false;
	}

	private static bool Try(Func<bool> done)
	{
		try { return done(); }
		catch { return false; }   // still being written, or the clipboard is held for a moment
	}

	private static string ReadNow(string path) => File.Exists(path) ? File.ReadAllText(path) : string.Empty;

	private static bool Closed(string path)
	{
		if (!File.Exists(path))
		{
			return false;
		}
		using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
		return stream.Length > 0;
	}

	private static int ZipCount(string path)
	{
		using System.IO.Compression.ZipArchive zip = System.IO.Compression.ZipFile.OpenRead(path);
		return zip.Entries.Count(e => e.Name.Length > 0);
	}

	// 12 cuts, each pasted (after a moment, or at once), with a second user of the clipboard: how many became copies, how many did nothing.
	private static async Task<(int Copied, int None, string How)> Contended(string sub, Func<string, string, string> make, bool wait)
	{
		bool stop = false;
		System.Threading.Thread other = new System.Threading.Thread((System.Threading.ThreadStart)delegate
		{
			Random r = new Random(7);
			while (!System.Threading.Volatile.Read(ref stop))
			{
				if (OpenClipboard(IntPtr.Zero))
				{
					System.Threading.Thread.Sleep(r.Next(5, 45));
					CloseClipboard();
				}
				System.Threading.Thread.Sleep(r.Next(1, 12));
			}
		}) { IsBackground = true };
		other.Start();
		int copied = 0, none = 0;
		string how = "";
		try
		{
			for (int i = 1; i <= 12; i++)
			{
				string file = make((wait ? "busy " : "at once ") + i + ".txt", "test"), there = Path.Combine(sub, Path.GetFileName(file));
				FileShell.Cut(file);
				if (wait)
				{
					await Task.Delay(250);
				}
				FileShell.PasteInto(sub);
				if (!await Until(() => !File.Exists(file) && File.Exists(there), 2500))
				{
					_ = File.Exists(there) ? copied++ : none++;
					how += "; #" + i + " " + FileShell.LastPaste;
				}
				File.Delete(file);
				File.Delete(there);
			}
		}
		finally
		{
			System.Threading.Volatile.Write(ref stop, true);
			other.Join(500);
		}
		return (copied, none, how);
	}

	[System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool OpenClipboard(nint owner);

	[System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool CloseClipboard();

	private static IDataObject? SaveClipboard()
	{
		try
		{
			DataObject copy = new DataObject();
			bool any = false;
			if (Clipboard.ContainsText()) { copy.SetText(Clipboard.GetText()); any = true; }
			if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } image) { copy.SetImage(image); any = true; }
			if (Clipboard.ContainsFileDropList())
			{
				copy.SetFileDropList(Clipboard.GetFileDropList());
				if (Clipboard.GetData("Preferred DropEffect") is MemoryStream effect) { copy.SetData("Preferred DropEffect", new MemoryStream(effect.ToArray())); }   // cut stays cut
				any = true;
			}
			return any ? copy : null;
		}
		catch
		{
			return null;
		}
	}

	private static void RestoreClipboard(IDataObject? saved)
	{
		try
		{
			if (saved != null) { Clipboard.SetDataObject(saved, copy: true); }
			else { Clipboard.Clear(); }
		}
		catch (Exception ex)
		{
			Logger.Log("menu test: clipboard not restored: " + ex.Message);
		}
	}

	// Takes only the test's own files out of the Recycle Bin: each $I file names where its $R file came from.
	private static int PurgeRecycled(string root)
	{
		int purged = 0;
		try
		{
			string bin = Path.Combine(Path.GetPathRoot(root)!, "$Recycle.Bin", System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value);
			foreach (string info in Directory.GetFiles(bin, "$I*"))
			{
				byte[] bytes = File.ReadAllBytes(info);
				if (bytes.Length <= 28 || !Encoding.Unicode.GetString(bytes, 28, bytes.Length - 28).TrimEnd('\0').StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				string content = Path.Combine(bin, "$R" + Path.GetFileName(info).Substring(2));
				if (Directory.Exists(content)) { Directory.Delete(content, recursive: true); }
				else { File.Delete(content); }
				File.Delete(info);
				purged++;
			}
		}
		catch (Exception ex)
		{
			Logger.Log("menu test: Recycle Bin clean-up: " + ex.Message);
		}
		return purged;
	}

	// Closes this process's own dialog whose title starts with the given name.
	private static bool CloseDialog(string name)
	{
		bool found = false;
		EnumWindows(delegate(nint window, nint _)
		{
			GetWindowThreadProcessId(window, out uint pid);
			if (pid != (uint)Environment.ProcessId || !IsWindowVisible(window))
			{
				return true;
			}
			StringBuilder title = new StringBuilder(256);
			GetWindowText(window, title, title.Capacity);
			if (!title.ToString().StartsWith(name, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
			PostMessage(window, 16u /* WM_CLOSE */, 0, 0);
			found = true;
			return false;
		}, 0);
		return found;
	}

	private static HashSet<nint> Windows()
	{
		HashSet<nint> all = new HashSet<nint>();
		EnumWindows(delegate(nint window, nint _)
		{
			if (IsWindowVisible(window)) { all.Add(window); }
			return true;
		}, 0);
		return all;
	}

	private static string Describe(nint window)
	{
		StringBuilder title = new StringBuilder(256), type = new StringBuilder(256);
		GetWindowText(window, title, title.Capacity);
		GetClassName(window, type, type.Capacity);
		GetWindowThreadProcessId(window, out uint pid);
		string process = "?";
		try { process = Process.GetProcessById((int)pid).ProcessName; } catch { }
		return process + "/" + type + "/" + title;
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetClassName(nint window, StringBuilder text, int length);

	private delegate bool WindowCallback(nint window, nint data);

	[DllImport("user32.dll")]
	private static extern bool EnumWindows(WindowCallback callback, nint data);

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint window, out uint pid);

	[DllImport("user32.dll")]
	private static extern bool IsWindowVisible(nint window);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetWindowText(nint window, StringBuilder text, int length);

	[DllImport("user32.dll")]
	private static extern bool PostMessage(nint window, uint message, nint w, nint l);
}
