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
				case "swift":
					Swift(args[at + 3], args.Contains("again"));
					break;
				case "stuck":
					Frames.LeaveOthers = args.Contains("old");
					Stuck(args[at + 3], args.Contains("one"));
					break;
				case "parts":
					Parts(args.Contains("card"));
					break;
				case "moves":
					Moves();
					break;
				case "cards":
					Cards(args[at + 3]);
					break;
				case "real":
					Real(args[at + 3], args.Contains("card"), args.Contains("away"), args.Contains("shell"));
					break;
				case "speed":
					Speed(at + 3 < args.Length ? args[at + 3] : null);
					break;
				default:
					Pieces();
					Pinned();
					OnlyOurs();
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

	[System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
	private static extern int SHParseDisplayName(string name, nint bind, out nint list, uint ask, out uint found);

	[System.Runtime.InteropServices.DllImport("shell32.dll")]
	private static extern nint ILFindLastID(nint list);

	// The names of the command that opens folders, in a place of the tests' own: written, taken back, nothing left behind.
	private const string AskList = """
		param($folder, $file, $reply)
		Add-Type @'
		using System; using System.Runtime.InteropServices;
		[ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ISW { void a(); void b(); void c(); void d(); [PreserveSig] int GetCount(out int n); void f(); void g(); void h(); void i(); void j(); void k(); void l();
		 [PreserveSig] int FindWindowSW([MarshalAs(UnmanagedType.Struct)] ref object at, [MarshalAs(UnmanagedType.Struct)] ref object root, int kind, out int h, int how, [MarshalAs(UnmanagedType.IDispatch)] out object found); }
		public static class Ask {
		 [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHParseDisplayName(string n, IntPtr b, out IntPtr l, uint a, out uint r);
		 [DllImport("shell32.dll")] static extern int SHOpenFolderAndSelectItems(IntPtr f, uint n, IntPtr[] i, uint d); [DllImport("shell32.dll")] static extern uint ILGetSize(IntPtr l);
		 public static string Go(string folder, string file) { IntPtr f, i; uint r; SHParseDisplayName(folder, IntPtr.Zero, out f, 0, out r); SHParseDisplayName(file, IntPtr.Zero, out i, 0, out r); byte[] b = new byte[ILGetSize(f)]; Marshal.Copy(f, b, 0, b.Length);
		  var all = (ISW)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"))); object at = b, root = null, found = null; int h = 0, hr = 1;
		  for (int k = 0; k < 40 && hr != 0; k++) { hr = all.FindWindowSW(ref at, ref root, 1, out h, 1, out found); if (hr != 0) System.Threading.Thread.Sleep(50); }
		  string s = "found 0x" + hr.ToString("X8") + " window " + (h != 0) + " object " + (found != null); if (hr != 0 || found == null) return s;
		  var t = System.Diagnostics.Stopwatch.StartNew(); hr = SHOpenFolderAndSelectItems(f, 1, new IntPtr[] { i }, 0); return s + "; chose 0x" + hr.ToString("X8") + " in " + t.ElapsedMilliseconds + " ms"; }
		}
		'@
		try { [Ask]::Go($folder, $file) | Out-File $reply -Encoding ascii } catch { "$_" | Out-File $reply -Encoding ascii }
		""";

	private static void OnlyOurs()
	{
		// what stands in Windows' list of folder windows: Windows must be able to take it, and a file that is named must arrive
		string here = Made("shown");
		File.WriteAllText(Path.Combine(here, "one.txt"), "1");
		SHParseDisplayName(here, 0, out nint folder, 0, out _);
		SHParseDisplayName(Path.Combine(here, "one.txt"), 0, out nint whole, 0, out _);
		FilesShownWindow stand = new FilesShownWindow(FilesShown.Bytes(folder)!, 0);
		string said = "";
		try
		{
			nint dispatch = System.Runtime.InteropServices.Marshal.GetIDispatchForObject(stand);
			Guid service = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837"), browser = typeof(FilesShown.IShellBrowser).GUID;
			((FilesShown.IServiceProvider)stand).QueryService(ref service, ref browser, out nint b);
			((FilesShown.IShellBrowser)stand).QueryActiveShellView(out FilesShown.IShellView? view);
			view!.SelectItem(ILFindLastID(whole), 0x1D);
			said = $"{dispatch != 0} {b != 0} {string.Join(", ", stand.Names())}";
			Check("only-ours-shown", dispatch != 0 && b != 0 && stand.Asked.IsSet && stand.Names().SequenceEqual(new[] { Path.Combine(here, "one.txt") }), said);
		}
		catch (Exception ex)
		{
			Check("only-ours-shown", false, said + ex.Message);
		}
		// the real list, asked by another program the way Windows does it (that one opens nothing: it goes on only when it was found)
		string script = Path.Combine(here, "ask.ps1"), reply = Path.Combine(here, "reply.txt");
		File.WriteAllText(script, AskList);
		int stays = FilesShown.StaysMs;
		FilesShown.StaysMs = 14000;
		FilesShown.Heard = new List<string>();
		FilesShown.Stand(FilesShown.Bytes(folder)!, here, new System.Windows.Interop.WindowInteropHelper(new System.Windows.Window()).EnsureHandle());
		System.Diagnostics.ProcessStartInfo ask = new System.Diagnostics.ProcessStartInfo("powershell.exe", $"-NoProfile -STA -ExecutionPolicy Bypass -File \"{script}\" \"{here}\" \"{Path.Combine(here, "one.txt")}\" \"{reply}\"") { CreateNoWindow = true, UseShellExecute = false };
		using (System.Diagnostics.Process other = System.Diagnostics.Process.Start(ask)!)
		{
			long until = Environment.TickCount64 + 15000;
			while (!other.HasExited && Environment.TickCount64 < until)
			{
				Thread.Sleep(50);
			}
			if (!other.HasExited)
			{
				other.Kill();
			}
		}
		FilesShown.StaysMs = stays;
		string answer = File.Exists(reply) ? File.ReadAllText(reply).Trim().Replace("\r\n", "; ") : "no reply";
		string[] heard;
		lock (FilesShown.Heard)
		{
			heard = FilesShown.Heard.Distinct().ToArray();
		}
		FilesShown.Heard = null;
		Check("only-ours-list", answer.Contains("chose 0x00000000"), answer + " | " + string.Join(", ", heard));
		const string Root = "Software\\AlchemyShellTest";
		static string Tree(Microsoft.Win32.RegistryKey k, string at = "") => string.Join("\n", k.GetValueNames().OrderBy(n => n).Select(n => at + "|" + n + "=" + k.GetValue(n)).Concat(k.GetSubKeyNames().OrderBy(n => n).Select(n => { using Microsoft.Win32.RegistryKey s = k.OpenSubKey(n)!; return at + "\\" + n + "\n" + Tree(s, at + "\\" + n); })));
		string All() { using Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Root)!; return Tree(k); }
		FilesOnly.QaClasses = Root + "\\Classes";
		try
		{
			using (Microsoft.Win32.RegistryKey c = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(FilesOnly.QaClasses))
			{
				// a folder's keys as another program left them, with a first command of its own; a drive's with one more command only
				using Microsoft.Win32.RegistryKey a = c.CreateSubKey("Directory\\shell"), b = c.CreateSubKey("Drive\\shell\\theirs\\command");
				a.SetValue("", "theirs");
				b.SetValue("", "theirs.exe \"%1\"");
			}
			string before = All();
			FilesOnly.Write("C:\\Some where\\Win81Layer.exe");
			bool there = FilesOnly.Registered;
			string once = All();
			FilesOnly.Write("C:\\Some where\\Win81Layer.exe");
			bool same = All() == once;
			using (Microsoft.Win32.RegistryKey other = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(FilesOnly.QaClasses + "\\Drive\\shell"))
			{
				other.SetValue("", "another");   // changed by somebody else in the meantime: stays
			}
			FilesOnly.Remove();
			string after = All();
			using (Microsoft.Win32.RegistryKey other = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(FilesOnly.QaClasses + "\\Drive\\shell"))
			{
				bool kept = other.GetValue("") as string == "another";
				other.DeleteValue("", throwOnMissingValue: false);
				Check("only-ours-names", there && same && kept && !FilesOnly.Registered && All() == before, $"written={there} again={same} theirs={kept}, {once.Split('\n').Length} lines, left over: {string.Join("; ", after.Split('\n').Except(before.Split('\n')))}");
			}
		}
		finally
		{
			FilesOnly.QaClasses = null;
			Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(Root, throwOnMissingSubKey: false);
		}
	}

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
		bool again = FileUndo.Next == null && FileUndo.NextAgain != null;
		FileUndo.QaAgain();
		again &= File.Exists(to) && !File.Exists(from) && FileUndo.Next != null && FileUndo.NextAgain == null;
		FileUndo.QaBack();
		Check("redo", again && File.Exists(from) && !File.Exists(to) && FileUndo.NextAgain != null);
		(int rc, bool stopped) = FileShell.Bring(new[] { from }, Path.Combine(root, "Assets"), move: false);
		Check("copy", rc == 0 && !stopped && File.Exists(from) && File.Exists(Path.Combine(root, "Assets", "notes.txt")));
		(rc, _) = FileShell.Bring(new[] { from, Path.Combine(root, "Drafts") }, Path.Combine(root, "Photos 2026"), move: true);
		Check("move", rc == 0 && !File.Exists(from) && Directory.Exists(Path.Combine(root, "Photos 2026", "Drafts", "Old")), "rc " + rc);
		FileUndo.QaBack();
		Check("move-back", File.Exists(from) && Directory.Exists(Path.Combine(root, "Drafts", "Old")) && !Directory.Exists(Path.Combine(root, "Photos 2026", "Drafts")));

		FileUndo.QaAgain();
		bool forth = !File.Exists(from) && File.Exists(Path.Combine(root, "Photos 2026", "notes.txt")) && Directory.Exists(Path.Combine(root, "Photos 2026", "Drafts", "Old"));
		FileUndo.QaBack();
		Check("redo-move", forth && File.Exists(from) && Directory.Exists(Path.Combine(root, "Drafts", "Old")));
		FileUndo.QaClear();
		FileUndo.Group("two names", delegate
		{
			FileShell.TryRename(from, "one of two.txt");
			FileShell.TryRename(Path.Combine(root, "setup.exe"), "two of two.exe");
		});
		bool both = File.Exists(Path.Combine(root, "one of two.txt")) && File.Exists(Path.Combine(root, "two of two.exe")) && FileUndo.Next == "two names";
		FileUndo.QaBack();
		Check("undo-group", both && File.Exists(from) && File.Exists(Path.Combine(root, "setup.exe")) && FileUndo.Next == null);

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
		Check("drag-right", FilesDrag.Effect(DragDropKeyStates.RightMouseButton, any, one, root, right: true) == DragDropEffects.Copy && FilesDrag.Effect(DragDropKeyStates.RightMouseButton, any, new[] { sub }, sub, right: true) == DragDropEffects.None);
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

		// kinds, sizes and dates in the search
		string Hits(string text)
		{
			List<FileEntry> got = new List<FileEntry>();
			bool over = false;
			FilesSearch.Run(root, text, false, false, CancellationToken.None, (f, _, end) => { got = f.ToList(); over |= end; });
			return over ? string.Join("|", got.Select(f => f.Name).OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) : "not over";
		}
		Check("search-kind", Hits("kind:pictures") == "Forest.png|One.png|Sunset.png" && Hits("kind:pic sun") == "Sunset.png", Hits("kind:pictures"));
		Check("search-kind-folders", Hits("kind:folders").Split('|').Length == 5, Hits("kind:folders"));
		Check("search-size", Hits("size:>1mb") == "Backup.zip|Song.mp3" && Hits("size:>1mb kind:music") == "Song.mp3" && Hits("report size:<1kb") == "report draft.txt|report oldest.txt", Hits("size:>1mb") + "; " + Hits("report size:<1kb"));
		Check("search-date", !Hits("date:week kind:documents").Contains("Contract") && Hits("date:month kind:documents").Contains("Contract") && Hits("date:today").Contains("notes.txt") == (File.GetLastWriteTime(Path.Combine(root, "notes.txt")).Date == DateTime.Today), Hits("date:week kind:documents"));
		Check("search-star", Hits("*.txt").Split('|').All(x => x.EndsWith(".txt")) && Hits("*.txt").Contains("notes.txt"), Hits("*.txt"));
		Check("search-words-empty", FileWish.Of("  ").Nothing && FileWish.Of("kind:").Nothing && !FileWish.Of("size:0").Nothing);

		// what files say about themselves, and Windows' own menu from a process of its own
		(string, string)[] facts = FileFacts.Of(Path.Combine(root, "Sunset.png"));
		Check("facts-picture", facts.Any(f => f.Item1 == "Dimensions" && f.Item2.Contains("640") && f.Item2.Contains("420")), string.Join(", ", facts.Select(f => f.Item1 + " " + f.Item2)));
		facts = FileFacts.Of(Path.Combine(Environment.SystemDirectory, "notepad.exe"));
		Check("facts-program", facts.Any(f => f.Item1 == "Version") && facts.Any(f => f.Item1 == "Made by" && f.Item2.Contains("Microsoft")), string.Join(", ", facts.Select(f => f.Item1 + " " + f.Item2)));
		File.Move(Path.Combine(root, "Sunset.png"), Path.Combine(root, "Sunset 2.png"));   // (nothing holds it)
		File.Move(Path.Combine(root, "Sunset 2.png"), Path.Combine(root, "Sunset.png"));
		foreach ((string which, string[] paths, bool ground) in new[] { ("file", new[] { from }, false), ("several", new[] { from, Path.Combine(root, "Budget.xlsx") }, false), ("folder", new[] { sub }, false), ("drive", new[] { @"C:\" }, false), ("ground", new[] { root }, true), ("computer", new[] { "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}" }, true) })
		{
			ProcessStartInfo info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = new System.Text.UTF8Encoding(false), CreateNoWindow = true };
			foreach (string a in new[] { WindowsMenu.Switch, "0", "0", ground ? "ground" : "items", "usual", "-", "dark", "list" })
			{
				info.ArgumentList.Add(a);
			}
			long m0 = Stopwatch.GetTimestamp();
			using Process p = Process.Start(info)!;
			p.StandardInput.Write(string.Join('\n', paths));
			p.StandardInput.Close();
			System.Threading.Tasks.Task<string> text = p.StandardOutput.ReadToEndAsync();
			bool ended = p.WaitForExit(15000);
			if (!ended)
			{
				p.Kill();   // (this one process, started here)
			}
			string[] rows = text.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x != "-").ToArray();
			Check("windows-menu-" + which, ended && p.ExitCode == 0 && rows.Length >= (which == "computer" ? 2 : which == "ground" ? 3 : 4), $"{Stopwatch.GetElapsedTime(m0).TotalMilliseconds:0} ms, {(ended ? p.ExitCode : -1)}: {string.Join(", ", rows)}");
		}

		// how it is kept
		FileManner m = new FileManner(FileView.Tiles, 96, FileSort.Size, true, FileGroup.Kind);
		Check("manner", FileManner.Of(m.Text) == m && FileManner.Of("x|y") == null);
		FilesKept.Manner(root, m, StyleKind.Mac);
		FileManner other1 = FilesKept.Manner(sub, StyleKind.Mac);
		Check("manner-kept", FilesKept.Manner(root, StyleKind.Mac) == m && other1 == new FileManner(FileView.Tiles, 96, FileSort.Name, false, FileGroup.None), other1.Text);
		Check("manner-made", FilesKept.Manner(FilePlace.Computer, StyleKind.Mac).View == FileView.Tiles && FilesKept.Manner(FilePlace.Bin, StyleKind.Mac).View == FileView.Details && FilesKept.Get("view:" + root) == null);
		// one order for all, and back to each its own
		FilesKept.OrderAll(m, StyleKind.Mac);
		Check("manner-order", FilesKept.Manner(sub, StyleKind.Mac) == m && !FilesKept.OwnOrder(root, StyleKind.Mac));
		FilesKept.Together(false, root, m with { View = FileView.Icons }, StyleKind.Mac);
		FilesKept.Manner(sub, m with { View = FileView.Details }, StyleKind.Mac);
		Check("manner-each", FilesKept.Each && FilesKept.Folders == 2 && FilesKept.Manner(root, StyleKind.Mac).View == FileView.Icons && FilesKept.Manner(sub, StyleKind.Mac).View == FileView.Details);
		FilesKept.Together(true, sub, FilesKept.Manner(sub, StyleKind.Mac), StyleKind.Mac);
		Check("manner-together", !FilesKept.Each && FilesKept.Manner(root, StyleKind.Mac).View == FileView.Details);
		foreach (string k in new[] { "view", "order", "view:" + root, "view:" + sub, "order:" + root, "order:" + sub })
		{
			FilesKept.Set(k, null);
		}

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

	private static string AutomationName(DependencyObject o) => System.Windows.Automation.AutomationProperties.GetName(o);

	private static void Press(FilesWindow w, Key k) => w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!, 0, k) { RoutedEvent = Keyboard.PreviewKeyDownEvent });

	// File Explorer pinned to the bar in any of its forms: the same pin, the picture of the set, the launcher's own windows
	// at a click, and an open one under it.
	private static void Pinned()
	{
		string root = Made("pinned"), id = AppLauncher.AppsFolderPrefix + AppLauncher.ExplorerId;
		PinnedApp fromWindow = new PinnedApp { Name = "explorer", LaunchPath = OwnWindows.Explorer, ExePath = OwnWindows.Explorer };
		PinnedApp ofFolder = new PinnedApp { Name = "Work", LaunchPath = OwnWindows.Explorer, Args = "\"" + root + "\"", ExePath = OwnWindows.Explorer };
		bool changed = AppLauncher.NormalizePinnedApp(fromWindow), again = AppLauncher.NormalizePinnedApp(fromWindow), other = AppLauncher.NormalizePinnedApp(ofFolder);
		Check("pin-one-form", changed && !again && fromWindow.Name == "File Explorer" && fromWindow.Aumid == AppLauncher.ExplorerId && fromWindow.LaunchPath == id && !other && ofFolder.LaunchPath == OwnWindows.Explorer && ofFolder.Name == "Work",
			$"{fromWindow.Name} {fromWindow.LaunchPath}; {ofFolder.Name} {ofFolder.LaunchPath}");
		Check("pin-is-explorer", FileBrowser.IsExplorerApp(id) && FileBrowser.IsExplorerApp(AppLauncher.ExplorerId) && !FileBrowser.IsExplorerApp(AppLauncher.AppsFolderPrefix + "Microsoft.Windows.ControlPanel") && !FileBrowser.IsExplorerApp(OwnWindows.Explorer) && !FileBrowser.IsExplorerApp(null));
		// a click on it: every form asks for a window of ours (none is opened here), and with ours off none does
		List<string> asked = new List<string>();
		bool? was = FileBrowser.ForTest;
		FileBrowser.QaShown = (place, _) => asked.Add(place);
		try
		{
			FileBrowser.ForTest = true;
			bool byName = FileBrowser.TryHandleExplorerLaunch(id, null, false), byFile = FileBrowser.TryHandleExplorerLaunch(OwnWindows.Explorer, null, false), byFolder = FileBrowser.TryHandleExplorerLaunch(OwnWindows.Explorer, ofFolder.Args, false);
			bool admin = FileBrowser.TryHandleExplorerLaunch(id, null, true);
			FileBrowser.ForTest = false;
			bool off = FileBrowser.TryHandleExplorerLaunch(id, null, false);
			Check("pin-opens-ours", byName && byFile && byFolder && !admin && !off && asked.Count == 3 && asked[0] == asked[1] && asked[2] == root, $"{byName} {byFile} {byFolder} {admin} {off}: {string.Join(" | ", asked)}");
		}
		finally
		{
			(FileBrowser.ForTest, FileBrowser.QaShown) = (was, null);
		}
		FilesWindow open = Show(root, StyleKind.Mac);
		TaskbarWindow bar = new TaskbarWindow(BarRole.Dock) { Left = -4000.0, Top = -4000.0, Width = 1920.0, Height = 70.0 };
		bar.Show();
		foreach ((string n, PinnedApp pin) in new[] { ("form", fromWindow), ("name-only", new PinnedApp { Name = "File Explorer", LaunchPath = id, Aumid = AppLauncher.ExplorerId }) })
		{
			(bool under, int buttons, ImageSource? icon) = bar.QaUnderPin(pin, open.Handle);
			Check("pin-window-" + n, under && buttons == 0 && icon != null, $"under it {under}, buttons beside it {buttons}");
		}
		bar.Close();
		open.Close();
		Rest(60);
	}

	private static void Windows()
	{
		string root = Made("window");
		FileShell.QaQuiet = true;
		FileUndo.QaClear();
		foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 })
		{
			string n = kind.ToString().ToLowerInvariant() + "-";
			foreach (string k in new[] { "view", "each", "tabs", "column width", "order:" + root })
			{
				FilesKept.Set(k, null);
			}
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
			// one name for several
			string[] three = { "Report 2.docx", "Budget.xlsx", "notes.txt" };
			w.QaList.Pick("Report 2.docx", show: true);
			w.QaList.PickThose(e => three.Contains(e.Name));
			w.QaTogether("Trip.docx");
			bool chosen = Until(() => w.QaList.PickedCount == 3 && w.QaList.Picked.All(e => e.Name.StartsWith("Trip (")));
			bool named = new[] { "Trip (1).docx", "Trip (2).xlsx", "Trip (3).txt" }.All(x => File.Exists(Path.Combine(root, x)) || File.Exists(Path.Combine(root, x.Replace("(2)", "(3)")) ) || File.Exists(Path.Combine(root, x.Replace("(3)", "(2)"))));
			string after = string.Join(", ", Directory.GetFiles(root, "Trip*").Select(Path.GetFileName));
			FileUndo.QaBack();
			Check(n + "names-together", named && chosen && three.All(x => File.Exists(Path.Combine(root, x))) && Directory.GetFiles(root, "Trip*").Length == 0, after);
			Until(() => w.QaList.Data.All.Any(e => e.Name == "Budget.xlsx") && w.QaList.Data.All.All(e => !e.Name.StartsWith("Trip")));
			// the path: whole, with its button, and on to the file that is chosen (Mac)
			w.QaList.Pick("notes.txt", show: true);
			Rest(60);
			string wants = kind == StyleKind.Mac ? Path.Combine(root, "notes.txt") : root;
			Check(n + "way", w.QaWay.QaWhole == wants && w.QaWay.QaCopy, $"{w.QaWay.QaWhole} {w.QaWay.QaCopy}");
			w.QaWay.Type();
			bool typed = !w.QaWay.QaCopy && w.QaWay.QaText == wants;
			w.QaList.TakeKeys();
			Rest(30);
			Check(n + "way-typed", typed, w.QaWay.QaText);
			foreach (string menu in new[] { "file", "ground", "search", "back" })
			{
				ContextMenu cm = w.QaMenu(menu);
				string[] rows = cm.Items.OfType<MenuItem>().Select(x => x.Header as string ?? AutomationName(x)).ToArray();
				bool full = menu switch { "file" => rows.Contains("Copy path") && rows.Contains("Full Windows menu"), "ground" => rows.Contains("Copy path") && rows.Contains("Full Windows menu"), "search" => rows.Contains("Kind") && rows.Contains("Size"), _ => rows.Length >= 1 };
				Check(n + "menu-" + menu, full, string.Join(", ", rows));
			}
			// words
			w.QaSearch.Text = "report";
			Check(n + "search", Until(() => w.QaFinding && w.QaFoundDone) && w.QaList.Count == 4, $"{w.QaList.Count}: {Names(w)}");
			// typed on: what was found for the old words does not stay under the new ones
			w.QaSearch.Text = "report zz";
			Check(n + "search-on", Until(() => w.QaList.Count == 0) && Until(() => w.QaFoundDone), $"{w.QaList.Count}: {Names(w)}");
			w.QaSearch.Text = "report";
			Until(() => w.QaFoundDone && w.QaList.Count == 4);
			w.QaSearch.Text = "";
			Check(n + "search-end", Until(() => !w.QaFinding && w.QaList.Count == 16));
			// tabs
			w.QaNewTab(FilePlace.Computer);
			Check(n + "tab", Until(() => w.QaList.Data.Place == FilePlace.Computer) && w.QaTabCount == 2 && w.QaList.Data.All.Any(e => e.Drive));
			w.QaCloseTab(1);
			Check(n + "tab-closed", Until(() => w.QaList.Data.Place == root) && w.QaTabCount == 1);
			Tabs(n, w, root, kind);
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
					// the edge of a column: the next one begins with the width given last, and two clicks fit the names
					double first = w.QaColumnWidth(0), wide = w.QaColumnWidth(had - 1, 310.0), last = w.QaColumnWidth(had);
					w.Up();
					Until(() => w.QaColumns == had);
					w.QaList.Pick("Assets", show: true);
					Until(() => w.QaColumns == had + 1);
					double next = w.QaColumnWidth(had), fits = w.QaColumnFits(had - 1), least = w.QaColumnWidth(had - 1, 10.0);
					Check(n + "column-width", first == 226.0 && wide == 310.0 && last == 226.0 && next == 310.0 && FilesKept.Get("column width") == "120" && least == 120.0, $"{first} {wide} {last} {next} {least}");
					Check(n + "column-fits", fits is > 130.0 and < 560.0, fits.ToString());
					// more columns than fit: a bar below them moves the row
					for (int i = 0; i <= had; i++)
					{
						w.QaColumnWidth(i, 520.0);
					}
					bool bar = Until(() => w.QaColumnsAt.Most > 0.0 && w.QaColumnsAt.Bar);
					Rest(400);   // (the newest column has come into view)
					w.QaColumnsBar(0.0);
					bool begin = Until(() => w.QaColumnsAt.At == 0.0);
					w.QaColumnsBy(200.0);
					bool by = Until(() => Math.Abs(w.QaColumnsAt.At - Math.Min(200.0, w.QaColumnsAt.Most)) < 1.5);
					w.QaColumnsBar(w.QaColumnsAt.Most);
					bool end = Until(() => Math.Abs(w.QaColumnsAt.At - w.QaColumnsAt.Most) < 1.5);
					string stood = w.QaColumnsAt.ToString();
					Save(Shot(w, 1.0), Path.Combine(_out, n + "columns-bar.png"));
					w.QaColumnsAll();
					double each = Math.Max(120.0, w.QaColumnsRoom / w.QaColumns);
					bool all = Until(() => Enumerable.Range(0, w.QaColumns).All(i => Math.Abs(w.QaColumnWidth(i) - each) < 1.0) && w.QaColumnsAt.Bar == w.QaColumnsAt.Most > 0.5);
					Check(n + "columns-bar", bar && begin && by && end && all, $"{bar} {begin} {by} {end} {all}; {stood}, {w.QaColumnsAt}");
					FilesKept.Set("column width", null);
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
		Open_();
	}

	// A folder whose subfolder stands open, in the columns of one window and in another window, is renamed and deleted all the
	// same, and what is made next belongs to the folder that is left.
	private static void Open_()
	{
		string top = Path.Combine(Made("window-columns"), "Columns"), a = Path.Combine(top, "First"), b = Path.Combine(top, "Second");
		Directory.CreateDirectory(Path.Combine(a, "Inner", "Deep"));
		FilesWindow other = Show(Path.Combine(a, "Inner", "Deep"), StyleKind.Mac), w = Show(top, StyleKind.Mac);
		w.QaManner = w.QaManner with { View = FileView.Columns };
		Until(() => w.QaColumns >= 1 && w.QaList.Count == 1);
		int had = w.QaColumns;
		w.QaList.Pick("First", show: true);
		Until(() => w.QaColumns == had + 1 && w.QaColumn(had).Count == 1);
		w.QaColumn(had).Pick("Inner", show: true);
		Until(() => w.QaColumns == had + 2);
		Rest(400);   // (every folder is watched now)
		string? trouble = FileShell.TryRename(a, "Second");
		bool renamed = trouble == null && Directory.Exists(b) && !Directory.Exists(a);
		bool left = Until(() => w.QaColumns == had && w.Place == top);
		Check("columns-rename-open", renamed && left, $"{trouble ?? "renamed"}; {w.QaColumns} of {had}, {w.Place}");
		Until(() => w.QaColumn(had - 1).Data.All.Any(e => e.Name == "Second"));
		w.QaColumn(had - 1).Pick("Second", show: true);
		Until(() => w.QaColumns == had + 1 && w.QaColumn(had).Count == 1);
		w.QaColumn(had).Pick("Inner", show: true);
		Until(() => w.QaColumns == had + 2);
		Rest(400);
		Exception? no = null;
		FileWatch.Without(new[] { b }, delegate
		{
			try { Directory.Move(b, Path.Combine(Path.GetDirectoryName(top)!, "Away")); } catch (Exception ex) { no = ex; }
		});
		left = Until(() => w.QaColumns == had && w.Place == top);
		Check("columns-gone", no == null && left, $"{no?.Message ?? "moved"}; {w.QaColumns} of {had}, {w.Place}");
		Directory.CreateDirectory(Path.Combine(top, "Third"));
		Check("columns-still-watched", Until(() => w.QaColumn(had - 1).Data.All.Any(e => e.Name == "Third")), "");
		(int rc, bool _) = FileShell.Bring(new[] { Path.Combine(top, "Third") }, a, move: false);
		Check("nothing-into-a-folder-that-is-gone", rc != 0 && !Directory.Exists(a) && !File.Exists(a) && FileShell.NewFolder(a, "New folder") == null, rc.ToString());
		w.Close();
		other.Close();
		Rest(30);
	}

	// Tabs and windows, and one view for all of them.
	private static void Tabs(string n, FilesWindow w, string root, StyleKind kind)
	{
		string sub = Path.Combine(root, "Assets"), drafts = Path.Combine(root, "Drafts");
		bool there = w.QaStrip;
		FilesKept.Set("tabs", "0");
		w.QaNewTab(sub);
		w.QaCloseTab(1);
		Until(() => w.QaList.Data.Place == root);
		w.UpdateLayout();
		bool gone = !w.QaStrip;
		FilesKept.Set("tabs", null);
		w.QaNewTab(sub);
		Until(() => w.QaList.Data.Place == sub);
		w.UpdateLayout();
		Check(n + "tabs-there", there && w.QaStrip && (gone || kind == StyleKind.Windows11), $"{there} {gone} {w.QaStrip}");
		string[] one = w.QaTabMenu(1), row = w.QaTabMenu(-1);
		Check(n + "tabs-menu", one.Contains("New tab") && one.Contains("New window") && one.Contains("Close") && one.Contains("Move it to a window of its own") && row.Contains("Open the closed tab again") && !row.Contains("Close"), string.Join(", ", one) + " / " + string.Join(", ", row));
		// drawn out of the row its name goes along; put back nothing has changed
		w.QaTabs.QaTear(1, new Point(80.0, 90.0));
		bool leaves = w.QaTabs.QaOut;
		w.QaTabs.QaTear(1, new Point(80.0, 12.0));
		bool back = !w.QaTabs.QaOut;
		w.QaTabs.QaSettle();
		// into another window, and out of it again into one of its own
		FilesWindow other = Show(drafts, kind);
		Until(() => other.QaList.Data.Place == drafts);
		other.Left = -3000.0;
		other.UpdateLayout();
		w.QaTorn(1, other.QaTabs.PointToScreen(new Point(4.0, 10.0)));
		bool joined = Until(() => w.QaTabCount == 1 && other.QaTabCount == 2 && other.Place == sub && other.QaList.Data.Place == sub && w.QaList.Data.Place == root);
		Check(n + "tab-joins", leaves && back && joined, $"{leaves} {back} {w.QaTabCount} {other.QaTabCount} {other.Place}");
		w.QaTorn(0, other.QaTabs.PointToScreen(new Point(500.0, 300.0)));   // (its only one, let go over nothing)
		Check(n + "tab-alone", w.QaTabCount == 1 && FilesWindow.Live.Count == 2);
		// the view chosen in one folder shows in the next one, in new windows, and in this one once it is used again
		FileManner before = w.QaManner;
		other.QaManner = other.QaManner with { View = FileView.Tiles };
		other.Go(drafts);
		bool next = Until(() => other.QaList.Data.Place == drafts && other.QaList.View == FileView.Tiles);
		other.QaManner = other.QaManner with { Sort = FileSort.Size, Down = true };
		other.Go(sub);
		bool order = Until(() => other.QaList.Data.Place == sub) && other.QaManner.Sort == FileSort.Name;
		FilesWindow third = Show(root, kind);
		bool made = third.QaManner.View == FileView.Tiles;
		third.Close();
		Check(n + "view-everywhere", next && order && made && before.View != FileView.Tiles, $"next {next}, order stays {order}, new window {made}");
		other.QaManner = other.QaManner with { View = before.View };
		other.Close();
		Rest(30);
		// the glass of a window that is not in front
		if (kind is StyleKind.Mac or StyleKind.Windows11)
		{
			FilesWindow g = Show(root, kind, glass: true);
			WindowGlass.LooksActive(g.Handle);
			bool on = WindowGlass.QaLooksActive(g.Handle);
			SendMessageW(g.Handle, 0x86, 0, 0);
			bool stays = WindowGlass.QaLooksActive(g.Handle);
			FilesWindow plain = Show(root, kind);
			WindowGlass.LooksActive(plain.Handle);
			SendMessageW(plain.Handle, 0x86, 0, 0);
			bool other_ = !WindowGlass.QaLooksActive(plain.Handle);
			g.Close();
			plain.Close();
			Check(n + "glass-stays", on && stays && other_, $"{on} {stays}, without glass {other_}");
		}
	}

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	private static extern nint SendMessageW(nint window, uint what, nint w, nint l);

	// ----- pictures

	// bare: without anything behind it, for a look at the glass over pictures of other things.
	private static BitmapSource Shot(FilesWindow w, double scale, bool bare = false)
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
		if (!bare)
		{
			r.Render(v);
		}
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
				FilesKept.Set("view", new FileManner(FileView.Details, 64, FileSort.Name, false, FileGroup.None).Text);
				FilesKept.Set("order:" + root, null);
				FilesKept.Set("details", null);
				WindowGlass.Qa = kind == StyleKind.Mac;   // (its whole sheet is glass, and carries a light of its own)
				FilesWindow w = Show(root, kind, glass: kind is StyleKind.Mac or StyleKind.Windows11 or StyleKind.Windows7, w: 1020.0, h: 600.0);
				w.QaList.Pick("Contract signed.pdf", show: true);
				Rest(450);
				Save(Shot(w, 1.0), Path.Combine(_out, n + "list.png"));
				w.QaList.Pick("Budget.xlsx", show: true);
				w.QaList.Pick("Forest.png", show: true, add: true);
				w.QaList.Pick("Contract signed.pdf", show: true, add: true);
				w.QaList.Pick("setup.exe", show: true, add: true);
				Rest(300);
				Save(Shot(w, 1.0), Path.Combine(_out, n + "several.png"));
				w.QaList.Pick("Sunset.png", show: true);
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
				// (what only has the picture of its kind: the large one too, after the small one of the list)
				string[] plain = { ".txt", ".pdf", ".docx", ".mp3" };
				Check(n + "icons-large", Until(() => w.QaList.Data.All.Where(e => plain.Contains(e.Ext)).All(e => e.Picture is BitmapSource p && Math.Max(p.PixelWidth, p.PixelHeight) >= 90)), string.Join(", ", w.QaList.Data.All.Where(e => plain.Contains(e.Ext)).Select(e => e.Ext + " " + (e.Picture as BitmapSource)?.PixelWidth)));
				Check(n + "pictures", Until(() => w.QaList.Data.All.Where(e => e.Ext == ".png").All(e => e.Picture is BitmapSource p && Math.Max(p.PixelWidth, p.PixelHeight) == 96)), string.Join(", ", w.QaList.Data.All.Where(e => e.Ext == ".png").Select(e => e.PictureFor + ": " + (e.Picture as BitmapSource)?.PixelWidth + "x" + (e.Picture as BitmapSource)?.PixelHeight)));
				// (the test pictures are lighter at the top)
				Check(n + "pictures-upright", w.QaList.Data.All.Where(e => e.Ext == ".png").All(e => e.Picture is BitmapSource p && Row(p, 4) > Row(p, p.PixelHeight - 5) + 20.0));
				Rest(120);
				Save(Shot(w, 1.0), Path.Combine(_out, n + "icons.png"));
				if (kind == StyleKind.Mac)
				{
					Save(Shot(w, 1.0, bare: true), Path.Combine(_out, n + "bare.png"));
				}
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

	// What was asked for has been drawn, by the render thread too.
	private static void Painted(FilesWindow w)
	{
		w.UpdateLayout();
		Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Loaded, (Action)delegate { });
		Drawn();
	}

	// WPF's render thread is through with all it was given.
	internal static void Drawn()
	{
		_complete ??= typeof(Visual).Assembly.GetType("System.Windows.Media.MediaContext")!.GetMethod("CompleteRender", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
		_context ??= typeof(Visual).Assembly.GetType("System.Windows.Media.MediaContext")!.GetMethod("From", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, new object[] { Dispatcher.CurrentDispatcher });
		_complete!.Invoke(_context, null);
	}

	private static System.Reflection.MethodInfo? _complete;

	private static object? _context;

	private static bool Seen(FilesWindow w) => w.QaList.Data.All.Length > 0 && w.QaList.QaSeen().All(e => e.PictureFor > 0 && e.Picture != null && (e.Ext is not (".jpg" or ".png") || e.Thumb));

	// Going from tab to tab, back and forth, and the pictures of a folder of photographs: photos is only copied from.
	private static void Swift(string photos, bool again)
	{
		void Say(string s) => Lines.Add("     " + s);
		string folder = Path.Combine(_out, "photos"), other = Made("rows", 400);
		if (!again || !Directory.Exists(folder))
		{
			Directory.CreateDirectory(folder);
			foreach (string f in Directory.GetFiles(photos))
			{
				File.Copy(f, Path.Combine(folder, Path.GetFileName(f)), true);
			}
		}
		FilesKept.Set("view", new FileManner(FileView.Icons, 128, FileSort.Name, false, FileGroup.None).Text);
		void Parts(string name, int threads, Func<string, bool> one)
		{
			string at = Path.Combine(_out, "parts " + name);
			Directory.CreateDirectory(at);
			string[] files = Directory.GetFiles(photos, "*.jpg").Take(24).Select((f, i) => { string to = Path.Combine(at, "p" + i + ".jpg"); File.Copy(f, to, true); return to; }).ToArray();
			Rest(300);
			int next = -1, good = 0;
			long p0 = Stopwatch.GetTimestamp();
			Thread[] all = Enumerable.Range(0, threads).Select(_ => new Thread(() =>
			{
				for (int i = Interlocked.Increment(ref next); i < files.Length; i = Interlocked.Increment(ref next))
				{
					if (one(files[i])) { Interlocked.Increment(ref good); }
				}
			}) { IsBackground = true }).ToArray();
			foreach (Thread t in all) { t.SetApartmentState(ApartmentState.STA); t.Start(); }
			foreach (Thread t in all) { t.Join(); }
			Say($"{name}, {threads} thread(s): {Stopwatch.GetElapsedTime(p0).TotalMilliseconds / files.Length:0.0} ms a photo, {good} of {files.Length}");
		}
		if (!again)
		{
			bool Shell(string f) => AppInventory.KeptThumbnail(f, 128, make: true) != null;
			bool Here(string f)
			{
				return FilePictures.Photo(f, 128) is { PixelWidth: 128 };
			}
			Parts("the shell a", 1, Shell);
			Parts("the shell b", 5, Shell);
			Parts("ours a", 1, Here);
			Parts("ours b", 5, Here);
			string kept = Path.Combine(_out, "parts the shell a");
			foreach (int threads in new[] { 1, 3, 6 })
			{
				string[] files = Directory.GetFiles(kept);
				int next = -1;
				long p0 = Stopwatch.GetTimestamp();
				Thread[] all = Enumerable.Range(0, threads).Select(_ => new Thread(() =>
				{
					for (int i = Interlocked.Increment(ref next); i < files.Length; i = Interlocked.Increment(ref next)) { AppInventory.KeptThumbnail(files[i], 128); }
				})).ToArray();
				foreach (Thread t in all) { t.SetApartmentState(ApartmentState.STA); t.Start(); }
				foreach (Thread t in all) { t.Join(); }
				Say($"kept by Windows, {threads} thread(s): {Stopwatch.GetElapsedTime(p0).TotalMilliseconds / files.Length:0.0} ms a photo");
			}
		}
		foreach ((double ww, double wh) in new[] { (1100.0, 700.0), (1920.0, 1040.0) })
		{
			long t0 = Stopwatch.GetTimestamp();
			double Ms() => Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
			FilesWindow w = new FilesWindow(folder, null, t0, StyleKind.Mac, true) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000.0, Top = -6000.0, Width = ww, Height = wh, ShowActivated = false };
			w.Show();
			Painted(w);
			double drawn = Ms();
			Until(() => Seen(w), 30000);
			Painted(w);
			Say($"{ww:0}x{wh:0}: photos open in {drawn:0} ms, {w.QaList.QaSeen().Count()} pictures all there after {Ms():0} ms");
			w.QaNewTab(other);
			Until(() => Seen(w), 8000);
			w.QaNewTab(FilePlace.Computer);
			Until(() => Seen(w), 8000);
			List<string> to = new List<string>();
			double all = 0.0, most = 0.0;
			for (int i = 0; i < 9; i++)
			{
				t0 = Stopwatch.GetTimestamp();
				w.QaToTab(i % 3);
				double act = Ms();
				Painted(w);
				double paint = Ms();
				Until(() => Seen(w), 8000);
				Painted(w);
				double full = Ms();
				to.Add($"{new[] { "photos", "rows", "This PC" }[i % 3]} {act:0}/{paint:0}/{full:0}");
				Rest(60);
			}
			Say("  tab: done / drawn / with every picture: " + string.Join(", ", to));
			// the short movement of a folder that comes: how many pictures the screen gets, and the longest wait between two
			for (int again_ = 0; again_ < 2; again_++)
			{
				List<double> gaps = new List<double>();
				for (int i = 0; i < 8; i++)
				{
					TimeSpan last = TimeSpan.MinValue;
					EventHandler count = (_, e) =>
					{
						TimeSpan now = ((RenderingEventArgs)e).RenderingTime;
						if (now != last)
						{
							if (last != TimeSpan.MinValue) { gaps.Add((now - last).TotalMilliseconds); }
							last = now;
						}
					};
					w.QaToTab(i % 2);
					CompositionTarget.Rendering += count;
					Until(() => w.QaList.QaRests, 2000);
					CompositionTarget.Rendering -= count;
					Rest(80);
				}
				gaps.Sort();
				Say($"  movement: {gaps.Count / 8} pictures each, between two {gaps[gaps.Count / 2]:0.0} ms, 95% {gaps[gaps.Count * 95 / 100]:0.0}, at most {gaps[^1]:0.0} ms, over 10 ms {gaps.Count(g => g > 10.0)} of {gaps.Count}");
			}
			Check("rests", w.QaList.QaRests);
			to.Clear();
			w.QaToTab(0);
			Until(() => Seen(w), 8000);
			w.Go(other);
			Until(() => Seen(w), 8000);
			for (int i = 0; i < 6; i++)
			{
				t0 = Stopwatch.GetTimestamp();
				if (i % 2 == 0) { w.Back(); } else { w.Ahead(); }
				double act = Ms();
				Painted(w);
				double paint = Ms();
				Until(() => Seen(w), 8000);
				Painted(w);
				to.Add($"{(i % 2 == 0 ? "back" : "ahead")} {act:0}/{paint:0}/{Ms():0}");
				Rest(60);
			}
			Say("  " + string.Join(", ", to));
			w.QaToTab(0);
			w.Go(folder);
			Until(() => Seen(w) && w.QaList.QaRests, 8000);
			t0 = Stopwatch.GetTimestamp();
			for (int i = 0; i < 20; i++)
			{
				w.QaList.QaScroll(i * 17.0);
				Painted(w);
			}
			Say($"  a step of scrolling photos: {Ms() / 20.0:0.0} ms");
			w.QaToTab(1);
			Until(() => Seen(w) && w.QaList.QaRests, 8000);
			t0 = Stopwatch.GetTimestamp();
			for (int i = 0; i < 20; i++)
			{
				w.QaList.QaScroll(i * 17.0);
				Painted(w);
			}
			Say($"  a step of scrolling rows: {Ms() / 20.0:0.0} ms");
			(double made, double laid) = (0.0, 0.0);
			t0 = Stopwatch.GetTimestamp();
			for (int i = 0; i < 40; i++)
			{
				double a0 = Ms();
				w.QaList.QaScroll(340.0 + i * 17.0);
				w.UpdateLayout();
				double a1 = Ms();
				Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Loaded, (Action)delegate { });
				made += a1 - a0;
				laid += Ms() - a1;
				Painted(w);
			}
			Say($"    drawn in {made / 40.0:0.00} ms, given on in {laid / 40.0:0.00} ms, of {Ms() / 40.0:0.0} ms");
			w.Close();
			Rest(300);
		}
	}

	// ----- whether the window answers while large pictures from a slow disk are on their way

	// Asks the window's thread for a moment again and again, as a mouse does, and notes how long each answer took.
	private sealed class Meter : IDisposable
	{
		private readonly List<double> _waits = new List<double>();

		private readonly TimeSpan _paused = GC.GetTotalPauseDuration();

		private readonly long _from = Stopwatch.GetTimestamp();

		private volatile bool _end;

		private readonly Thread _asks;

		// the longest pieces of work of the window's thread, by name
		private readonly List<(double Ms, double At, string Name)> _work = new List<(double, double, string)>();

		private readonly Stack<long> _began = new Stack<long>();

		private const int _deep = 0;

		private TimeSpan _cpu;

		private long _held, _most;

		private Timer? _watch;

		private readonly List<(double From, double Ms)> _long = new List<(double, double)>();

		private static readonly System.Reflection.FieldInfo? Method = typeof(DispatcherOperation).GetField("_method", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

		private void Began(object _, DispatcherHookEventArgs e)
		{
			_began.Push(Stopwatch.GetTimestamp());
			Note();
		}

		private void Ended(object _, DispatcherHookEventArgs e)
		{
			if (_began.TryPop(out long t) && _began.Count == _deep && Method?.GetValue(e.Operation) is Delegate d)
			{
				if (d.Method.Name.EndsWith("RenderMessageHandler", StringComparison.Ordinal))
				{
					if (_drawn != 0L) { _gaps.Add(Stopwatch.GetElapsedTime(_drawn).TotalMilliseconds); }
					_drawn = Frames.Moves ? Stopwatch.GetTimestamp() : 0L;
				}
				_work.Add((Stopwatch.GetElapsedTime(t).TotalMilliseconds, Stopwatch.GetElapsedTime(_from, t).TotalMilliseconds, d.Method.DeclaringType?.Name + "." + d.Method.Name));
			}
		}

		internal Meter()
		{
			Dispatcher ui = Dispatcher.CurrentDispatcher;
			ui.Hooks.OperationStarted += Began;
			ui.Hooks.OperationCompleted += Ended;
			_asks = new Thread(delegate()
			{
				using ManualResetEventSlim back = new ManualResetEventSlim();
				while (!_end)
				{
					long t = Stopwatch.GetTimestamp();
					back.Reset();
					ui.BeginInvoke(DispatcherPriority.Input, (Action)back.Set);
					while (!_end && !back.Wait(30))
					{
						_waiting = true;
					}
					_waiting = false;
					_waits.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
					if (_waits[^1] > 30.0)
					{
						_long.Add((Stopwatch.GetElapsedTime(_from, t).TotalMilliseconds, _waits[^1]));
					}
					Thread.Sleep(3);
				}
			}) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
			_asks.Start();
			_cpu = Environment.CpuUsage.TotalTime;
			_held = AfterWindow.Private();
			_watch = new Timer(delegate
			{
				long now = AfterWindow.Private();
				_most = Math.Max(_most, now);
			}, null, 0, 60);
		}

		[System.Runtime.InteropServices.DllImport("user32.dll")]
		private static extern uint MsgWaitForMultipleObjectsEx(uint count, nint none, uint ms, uint wake, uint how);

		private static readonly System.Reflection.FieldInfo? Posted = typeof(Dispatcher).GetField("_postedProcessingType", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

		private static uint Pending()
		{
			uint all = 0u;
			foreach (uint bit in new[] { 1u, 2u, 4u, 8u, 0x10u, 0x2000u, 0x400u, 0x800u, 0x1000u })
			{
				if (MsgWaitForMultipleObjectsEx(0u, 0, 0u, bit, 4u) == 0u) { all |= bit; }
			}
			return all | (uint)(int)(Posted?.GetValue(Dispatcher.CurrentDispatcher) ?? 9) << 16;
		}

		private void Note()
		{
			if (_waiting)
			{
				uint q = Pending();
				_queue[q] = _queue.GetValueOrDefault(q) + 1;
			}
		}

		private long _drawn;

		private readonly Dictionary<uint, int> _queue = new Dictionary<uint, int>();

		private volatile bool _waiting;

		private readonly List<double> _gaps = new List<double>();

		public void Dispose()
		{
			_end = true;
			_asks.Join(1000);
			_watch?.Dispose();
			Dispatcher.CurrentDispatcher.Hooks.OperationStarted -= Began;
			Dispatcher.CurrentDispatcher.Hooks.OperationCompleted -= Ended;
		}

		internal string Told()
		{
			Dispose();
			double[] w = _waits.OrderBy(x => x).ToArray(), f = _gaps.OrderBy(x => x).ToArray();
			return $"{Stopwatch.GetElapsedTime(_from).TotalMilliseconds:0} ms; the window answered after {w[w.Length / 2]:0.0} ms, 95% {w[w.Length * 95 / 100]:0.0}, at most {w[^1]:0.0}, over 30 ms {w.Count(x => x > 30.0)} times; in movement {f.Length} pictures, 95% {(f.Length > 0 ? f[f.Length * 95 / 100] : 0.0):0.0} ms apart, at most {(f.Length > 0 ? f[^1] : 0.0):0}; processor {(Environment.CpuUsage.TotalTime - _cpu).TotalMilliseconds:0} ms, memory {_held >> 20} MB, at most {_most >> 20}; waiting for {string.Join(" ", _queue.OrderByDescending(x => x.Value).Take(6).Select(x => $"{x.Key:X}:{x.Value}"))}; collections stopped it for {(GC.GetTotalPauseDuration() - _paused).TotalMilliseconds:0} ms"
				+ string.Concat(_long.OrderByDescending(x => x.Ms).Take(3).Select(l =>
				{
					var inside = _work.Where(x => x.At + x.Ms > l.From && x.At < l.From + l.Ms).ToArray();
					return $"{Environment.NewLine}         {l.Ms:0} ms at {l.From:0}: {inside.Length} pieces of work, {inside.Sum(x => x.Ms):0} ms: " + string.Join(", ", inside.GroupBy(x => x.Name).OrderByDescending(g => g.Sum(x => x.Ms)).Take(4).Select(g => $"{g.Key} {g.Count()}x {g.Sum(x => x.Ms):0} ms"));
				}));
		}
	}

	// ----- movement as the screen gets it. A window outside every screen is not drawn at all, so this one stands on the screen where
	// a window stands, but kept from being shown: Windows calls that cloaked. Nothing of it is seen and the mouse does not meet it.

	[System.Runtime.InteropServices.DllImport("dwmapi.dll")]
	internal static extern int DwmSetWindowAttribute(nint window, int what, ref int value, int size);

	// Looks at a window all the time from another thread: is there a moment in which it shows nothing, or something else?
	private sealed class Flashes
	{
		private readonly Thread _looks;

		private volatile bool _on = true;

		private readonly Dictionary<int, int> _colours = new Dictionary<int, int>();

		private int _changes, _times, _last = -1;

		internal Flashes(nint window)
		{
			_looks = new Thread(() =>
			{
				using System.Drawing.Bitmap b = new System.Drawing.Bitmap(1600, 920);
				using System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(b);
				while (_on)
				{
					nint dc = g.GetHdc();
					PrintWindow(window, dc, 2);
					g.ReleaseHdc(dc);
					int c = b.GetPixel(900, 700).ToArgb();   // (the page, where there is no file)
					_times++;
					_changes += _last != -1 && c != _last ? 1 : 0;
					_last = c;
					_colours[c] = _colours.GetValueOrDefault(c) + 1;
				}
			}) { IsBackground = true };
			_looks.Start();
		}

		internal string Told()
		{
			_on = false;
			_looks.Join(500);
			return $"while it changed over: looked {_times} times, {_changes} changes, colours {string.Join(", ", _colours.Select(c => c.Key.ToString("X8") + " x" + c.Value))}";
		}

		[System.Runtime.InteropServices.DllImport("user32.dll")]
		private static extern bool PrintWindow(nint window, nint dc, uint how);
	}

	internal sealed class Pace
	{
		private readonly List<double> _gaps = new List<double>();

		private readonly Dictionary<int, double> _threads = Threads();

		private readonly long _from = Stopwatch.GetTimestamp();

		private long _last;

		private bool _on = true, _moved;

		private readonly double _dwm = Dwm();

		internal readonly List<string> Late = new List<string>();   // when, and how long

		internal Pace() => Frames.Run(Next);

		private bool Next(double dt)
		{
			long now = Stopwatch.GetTimestamp();
			bool moved = _moved;
			_moved = Frames.QaMoving > 1;
			if (_last != 0L && moved && _moved)   // (when nothing changes WPF asks for a picture only now and then)
			{
				_gaps.Add(Stopwatch.GetElapsedTime(_last, now).TotalMilliseconds);
				if (_gaps[^1] > 10.0)
				{
					Late.Add($"{Stopwatch.GetElapsedTime(_from, now).TotalMilliseconds:0}:{_gaps[^1]:0}");
				}
			}
			_last = now;
			return _on;
		}

		// (Windows tells this only to an administrator: without those rights it is left out)
		private static double Dwm()
		{
			try
			{
				return Process.GetProcessesByName("dwm").Sum(p => p.TotalProcessorTime.TotalMilliseconds);
			}
			catch (System.ComponentModel.Win32Exception)
			{
				return 0.0;
			}
		}

		private static Dictionary<int, double> Threads()
		{
			using Process p = Process.GetCurrentProcess();
			Dictionary<int, double> all = new Dictionary<int, double>();
			foreach (ProcessThread t in p.Threads)
			{
				try { all[t.Id] = t.TotalProcessorTime.TotalMilliseconds; } catch (Exception) { }
			}
			return all;
		}

		[System.Runtime.InteropServices.DllImport("kernel32.dll")]
		private static extern int GetCurrentThreadId();

		internal string Told()
		{
			_on = false;
			Frames.Stop(Next);
			double ms = Stopwatch.GetElapsedTime(_from).TotalMilliseconds;
			int me = GetCurrentThreadId();
			var used = Threads().Select(t => (t.Key, Ms: t.Value - _threads.GetValueOrDefault(t.Key))).OrderByDescending(t => t.Ms).ToArray();
			double ui = used.FirstOrDefault(t => t.Key == me).Ms, draws = used.Where(t => t.Key != me).Select(t => t.Ms).FirstOrDefault(), dwm = Dwm() - _dwm;
			double[] g = _gaps.OrderBy(x => x).ToArray();
			int n = Math.Max(1, g.Length);
			ms = g.Sum();
			return g.Length == 0 ? "nothing moved" : $"{n / ms * 1000.0:0} pictures a second over {ms:0} ms, between two {g[n / 2]:0.0} ms, 95% {g[n * 95 / 100]:0.0}, at most {g[^1]:0.0}, over 10 ms {g.Count(x => x > 10.0)}; a picture costs window {ui / n:0.0} + drawing {draws / n:0.0} ms, dwm {dwm / n:0.0}";
		}
	}

	private sealed class Part : FrameworkElement
	{
		internal Action<DrawingContext, double>? Draw;

		internal double At;

		protected override void OnRender(DrawingContext dc) => Draw?.Invoke(dc, At);
	}

	// What each kind of thing costs to draw for every picture, in a window of the usual size.
	private static void Parts(bool card)
	{
		if (card)
		{
			System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.Default;
		}
		FilesLook look = new FilesLook(StyleKind.Mac, true);
		const double W = 1180.0, H = 780.0;
		System.Windows.Media.Imaging.BitmapSource Noise(int w, int h)
		{
			byte[] b = new byte[w * h * 4];
			new Random(3).NextBytes(b);
			for (int i = 3; i < b.Length; i += 4) { b[i] = 255; }
			System.Windows.Media.Imaging.BitmapSource made = System.Windows.Media.Imaging.BitmapSource.Create(w, h, 96.0, 96.0, PixelFormats.Pbgra32, null, b, w * 4);
			made.Freeze();
			return made;
		}
		System.Windows.Media.Imaging.BitmapSource icon = Noise(64, 64), large = Noise(96, 96);
		Brush page = look.Page;
		OneLine[] names = Enumerable.Range(0, 60).Select(i => new OneLine("Photograph " + i + ".jpg", look.Face, 12.5, look.Ink, 1.0, 90.0)).ToArray();
		void Icons(DrawingContext dc, double y, ImageSource of) { for (int i = 0; i < 60; i++) { dc.DrawImage(of, new Rect(20.0 + i % 12 * 96.0, y + i / 12 * 150.0, 64.0, 64.0)); } }
		void Names(DrawingContext dc, double y) { for (int i = 0; i < 60; i++) { names[i].Draw(dc, 12.0 + i % 12 * 96.0, y + 72.0 + i / 12 * 150.0); } }
		void Test(string name, Action<DrawingContext, double> draw, bool ground = true, bool cache = false, double step = 7.0, bool glass = true)
		{
			Part part = new Part { Draw = draw, Width = W, Height = H, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(260.0, 92.0, 0.0, 0.0) };
			Grid all = new Grid { ClipToBounds = true };
			if (ground) { all.Children.Add(new Border { Background = page }); }
			TranslateTransform move = new TranslateTransform();
			if (cache)
			{
				part.RenderTransform = move;
				part.CacheMode = new BitmapCache { SnapsToDevicePixels = true };
			}
			all.Children.Add(part);
			Window w = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.CanResize, WindowStartupLocation = WindowStartupLocation.Manual, Left = 160.0, Top = 60.0, Width = 1598.0, Height = 917.0, ShowActivated = false, ShowInTaskbar = false, UseLayoutRounding = true, Content = all, Background = glass ? Brushes.Transparent : Brushes.Black };
			System.Windows.Shell.WindowChrome.SetWindowChrome(w, new System.Windows.Shell.WindowChrome { CaptionHeight = 30.0, GlassFrameThickness = glass ? new Thickness(-1.0) : new Thickness(0.0, 0.0, 0.0, 1.0), CornerRadius = default, UseAeroCaptionButtons = false });
			w.SourceInitialized += delegate
			{
				nint h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
				int on = 1;
				if (DwmSetWindowAttribute(h, 13, ref on, sizeof(int)) != 0) { throw new InvalidOperationException("not cloaked"); }
				if (glass) { WindowGlass.Put(h, true); }
			};
			w.Show();
			Rest(350);
			int n = 0;
			bool going = true;
			Frames.Run(_ =>
			{
				n++;
				part.At = n % 40 * step / 2.0;
				if (cache) { move.Y = part.At; } else { part.InvalidateVisual(); }
				return going;
			});
			Pace p = new Pace();
			Rest(900);
			Lines.Add($"     {name,-34}{p.Told()}");
			going = false;
			w.Close();
			Rest(60);
		}
		Lines.Add("     drawn by the " + (card ? "graphics card" : "processor"));
		Test("an empty area", (dc, y) => dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, W, H)), ground: false);
		Test("the page under it", (dc, y) => dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, W, H)));
		Test("the page, a window without glass", (dc, y) => dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, W, H)), glass: false);
		Test("60 pictures, whole pixels", (dc, y) => Icons(dc, Math.Round(y), icon));
		Test("60 pictures, between pixels", (dc, y) => Icons(dc, y + 0.4, icon));
		Test("60 pictures, made smaller", (dc, y) => Icons(dc, Math.Round(y), large));
		Test("60 names, whole pixels", (dc, y) => Names(dc, Math.Round(y)));
		Test("60 names, between pixels", (dc, y) => Names(dc, y + 0.4));
		Test("60 round rectangles", (dc, y) => { for (int i = 0; i < 60; i++) { dc.DrawRoundedRectangle(look.Stripe, null, new Rect(20.0 + i % 12 * 96.0, Math.Round(y) + i / 12 * 150.0, 84.0, 110.0), 8.0, 8.0); } });
		Test("pictures and names", (dc, y) => { Icons(dc, Math.Round(y), icon); Names(dc, Math.Round(y)); });
		System.Windows.Media.Imaging.RenderTargetBitmap one = new System.Windows.Media.Imaging.RenderTargetBitmap((int)W, (int)H, 96.0, 96.0, PixelFormats.Pbgra32);
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen()) { Icons(dc, 0.0, icon); Names(dc, 0.0); }
		one.Render(v);
		one.Freeze();
		Test("the same as one picture", (dc, y) => dc.DrawImage(one, new Rect(0.0, Math.Round(y), W, H)));
		Test("the same, kept by WPF and moved", (dc, y) => { Icons(dc, 0.0, icon); Names(dc, 0.0); }, cache: true, step: 8.0);
		Check("measured", true);
	}

	// Files that move: to other places when one is taken away, comes, or the order or their size changes; out of a folder and back.
	private static void Moves()
	{
		void Say(string s)
		{
			Lines.Add("     " + s);
			File.WriteAllLines(Path.Combine(_out, "files.txt"), Lines);
		}
		App.ApplyProcessRenderMode(new AppSettings { ProcessSoftwareRender = true });
		string root = Made("Projects");
		FilesKept.Set("view", new FileManner(FileView.Icons, 64, FileSort.Name, false, FileGroup.None).Text);
		FilesKept.Set("details", "0");
		FilesWindow w = new FilesWindow(root, null, Stopwatch.GetTimestamp(), StyleKind.Mac, true) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 160.0, Top = 60.0, Width = 1100.0, Height = 700.0, ShowActivated = false, ShowInTaskbar = false };
		w.SourceInitialized += delegate { int on = 1; DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(w).Handle, 13, ref on, sizeof(int)); };
		w.Show();
		Painted(w);
		Until(() => RenderDevice.QaOnCard(w), 3000);
		Until(() => Seen(w), 8000);
		Rest(400);
		FileList l = w.QaList;
		string For(string what, Func<bool> begun)
		{
			Pace p = new Pace();
			bool there = Until(begun, 3000);
			int most = l.QaInAir;
			Until(() => l.QaRests, 3000);
			string told = p.Told();
			Say(what.PadRight(16) + told);
			Check(what, there && l.QaRests, $"{most} on their way");
			Fresh(what);
			return told;
		}
		// What is seen is what a list drawn from nothing would show.
		void Fresh(string what)
		{
			w.UpdateLayout();
			byte[] seen = Dots(Shot(w, 1.0));
			l.Again();
			w.UpdateLayout();
			byte[] anew = Dots(Shot(w, 1.0));
			int other = 0;
			for (int i = 0; i < seen.Length; i += 4)
			{
				other += Math.Abs(seen[i] - anew[i]) + Math.Abs(seen[i + 1] - anew[i + 1]) + Math.Abs(seen[i + 2] - anew[i + 2]) > 6 ? 1 : 0;
			}
			Check(what + "-nothing-old", other == 0, $"{other} other pixels");
		}
		static byte[] Dots(BitmapSource b)
		{
			byte[] d = new byte[b.PixelWidth * b.PixelHeight * 4];
			b.CopyPixels(d, b.PixelWidth * 4, 0);
			return d;
		}
		FileEntry gone = l.Data.All.First(e => !e.Folder), last = l.Data.All.Last();
		string away = gone.Path;
		File.Delete(away);
		w.QaReload();
		Until(() => l.QaInAir > 0, 3000);
		List<(string Key, Rect From, Rect To, int Way, Rect Now)> air = l.QaAir().ToList();
		Check("one-goes", air.Count(a => a.Way < 0) == 1 && air.Count(a => a.Way == 0 && a.From != a.To) > 0 && !l.Data.All.Any(e => e.Path == away), $"{air.Count} in the air, {air.Count(a => a.Way < 0)} going");
		l.QaFlight(0.45);
		w.UpdateLayout();
		Save(Shot(w, 1.0), Path.Combine(_out, "goes.png"));
		w.QaManner = w.QaManner with { Down = true };
		For("other-order", () => l.QaInAir > 0);
		w.QaManner = w.QaManner with { Icon = 96 };
		Check("larger-from-where-they-were", l.QaAir().Any(a => a.Way == 0 && Math.Abs(a.From.Height - a.To.Height) > 10.0), $"{l.QaInAir} in the air");
		l.QaFlight(0.4);
		w.UpdateLayout();
		Save(Shot(w, 1.0), Path.Combine(_out, "larger.png"));
		w.QaManner = w.QaManner with { Icon = 64, Down = false };
		For("smaller-again", () => l.QaInAir > 0);
		File.WriteAllText(away, "again");
		w.QaReload();
		For("one-comes", () => l.QaInAir > 0 && l.Data.All.Any(e => e.Path == away));
		double wide = w.Width;
		w.Width = wide - 230.0;
		w.UpdateLayout();
		For("narrower", () => l.QaInAir > 0);
		w.Width = wide;
		w.UpdateLayout();
		For("wide-again", () => l.QaInAir > 0);
		w.QaManner = w.QaManner with { View = FileView.Details };
		Rest(400);
		Fresh("as-rows");
		w.Width = wide - 120.0;
		w.UpdateLayout();
		Rest(200);
		Fresh("rows-narrower");
		w.Width = wide;
		w.QaManner = w.QaManner with { View = FileView.Icons };
		Rest(400);
		Fresh("as-icons");
		int folder = Array.FindIndex(l.Data.All, e => e.Folder);
		l.QaPress(folder);
		Rest(120);
		Check("gives-way", l.QaSizeOf(folder) is > 0.84 and < 0.975, l.QaSizeOf(folder).ToString("0.000"));
		Save(Shot(w, 1.0), Path.Combine(_out, "pressed.png"));
		l.QaPress(-1);
		Check("comes-back", Until(() => l.QaRests, 2000) && l.QaSizeOf(folder) == 1.0);
		l.QaOpen(folder);
		For("into-a-folder", () => l.Data.Place != root && !l.QaRests);
		w.QaBack();
		For("and-back", () => l.Data.Place == root && !l.QaRests);
		// turned round on the way
		FileEntry low = l.Data.All[^1];
		SpringDiagnostics.Ways(Check, new[]
		{
			new SpringDiagnostics.Way("files: larger signs", () => w.QaManner = w.QaManner with { Icon = 96 }, () => w.QaManner = w.QaManner with { Icon = 64 }, () => l.QaPlace(low)),
			new SpringDiagnostics.Way("files: one that is pressed", () => l.QaPress(folder), () => l.QaPress(-1), () => l.QaSizeOf(folder)),
			new SpringDiagnostics.Way("files: the side pane", w.QaFrame.Switch, w.QaFrame.Switch, w.QaFrame.Wide)
		});
		w.QaNewTab(root);
		Until(() => Seen(w) && !Frames.Moves, 4000);
		SpringDiagnostics.Ways(Check, new[] { new SpringDiagnostics.Way("files: the mark of the tabs", () => w.QaToTab(0), () => w.QaToTab(1), w.QaFrame.Mark) });
		// a menu out of its button
		FilesButton? from = Within(w).OfType<FilesButton>().LastOrDefault(b => b.IsVisible && b.ActualWidth is > 20.0 and < 60.0 && b.ActualHeight > 20.0);
		if (from != null)
		{
			ContextMenu hangs = w.QaMenu("ground");
			hangs.Opened += delegate
			{
				if (PresentationSource.FromVisual(hangs) is System.Windows.Interop.HwndSource of)
				{
					PaceDiagnostics.Cloak(of.Handle);
				}
			};
			bool calm = Motion.CalmOverride;
			Motion.CalmOverride = false;   // (Dark rest moves less)
			MenuMotion.Hook();   // (as the shell does at its start)
			w.QaBelow(hangs, from);
			double first = Bloom.Around(hangs, null)?.Wide ?? 1.0;
			bool whole = Until(() => hangs.IsVisible && (Bloom.Around(hangs, null)?.Wide ?? 1.0) == 1.0 && hangs.Opacity == 1.0 && !Frames.Moves, 2000);
			hangs.IsOpen = false;
			Motion.CalmOverride = calm;
			Check("menu-of-a-button", (MacTokens.NewNow ? first < 0.5 : true) && whole, $"from {first:0.00} of its width, whole {whole}");
		}
		w.Close();
		Rest(200);
	}

	private static IEnumerable<DependencyObject> Within(DependencyObject o)
	{
		for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
		{
			DependencyObject c = VisualTreeHelper.GetChild(o, i);
			yield return c;
			foreach (DependencyObject d in Within(c))
			{
				yield return d;
			}
		}
	}

	// What a menu and a second window cost while a window is on the graphics card. (Told to draw with the processor meanwhile, the
	// process takes that window off the card at its next picture.)
	private static void Cards(string photos)
	{
		void Say(string s)
		{
			Lines.Add("     " + s);
			File.WriteAllLines(Path.Combine(_out, "files.txt"), Lines);
		}
		App.ApplyProcessRenderMode(new AppSettings { ProcessSoftwareRender = true });
		string few = Made("few");
		FilesKept.Set("view", new FileManner(FileView.Icons, 64, FileSort.Name, false, FileGroup.None).Text);
		FilesKept.Set("details", "0");
		FilesWindow Open(double top)
		{
			FilesWindow w = new FilesWindow(few, null, Stopwatch.GetTimestamp(), StyleKind.Mac, true) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 160.0, Top = top, Width = 1598.0, Height = 917.0, ShowActivated = false, ShowInTaskbar = false };
			w.SourceInitialized += delegate { int on = 1; DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(w).Handle, 13, ref on, sizeof(int)); };
			w.Show();
			Painted(w);
			return w;
		}
		FilesWindow w = Open(60.0);
		Until(() => RenderDevice.QaOnCard(w), 3000);
		Rest(500);
		w.Go(photos);
		Until(() => Seen(w), 20000);
		Rest(300);
		void Scroll(string what) => Say(what + During(700, i => w.QaList.QaBody.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, i % 30 < 15 ? -120 : 120) { RoutedEvent = UIElement.MouseWheelEvent })));
		void Menu(string what)
		{
			List<double> took = new List<double>();
			for (int i = 0; i < 4; i++)
			{
				System.Windows.Controls.StackPanel rows = new System.Windows.Controls.StackPanel { Background = Brushes.DimGray, Width = 260.0 };
				for (int r = 0; r < 16; r++)
				{
					rows.Children.Add(new System.Windows.Controls.TextBlock { Text = "One of the rows " + r, Margin = new Thickness(12.0, 5.0, 12.0, 5.0) });
				}
				System.Windows.Controls.Primitives.Popup p = new System.Windows.Controls.Primitives.Popup { AllowsTransparency = true, StaysOpen = true, Child = rows, PlacementTarget = w, Placement = System.Windows.Controls.Primitives.PlacementMode.Center };
				p.Opened += delegate
				{
					if (PresentationSource.FromVisual(rows) is System.Windows.Interop.HwndSource source)
					{
						int on = 1;
						DwmSetWindowAttribute(source.Handle, 13, ref on, sizeof(int));
						RenderDevice.Small(source.CompositionTarget);
					}
				};
				long t = Stopwatch.GetTimestamp();
				p.IsOpen = true;
				Painted(w);
				took.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
				Rest(60);
				p.IsOpen = false;
				Rest(60);
			}
			Say(what + string.Join(", ", took.Select(t => t.ToString("0"))) + " ms");
		}
		void Second(string what)
		{
			long t = Stopwatch.GetTimestamp();
			FilesWindow other = Open(80.0);
			Say(what + $"{Stopwatch.GetElapsedTime(t).TotalMilliseconds:0} ms");
			Rest(700);
			other.Close();
			Rest(300);
		}
		Menu("menus:                    ");
		Scroll("scrolling:                ");
		Second("a second window:          ");
		w.QaList.To(0.0, false);
		Rest(300);
		Scroll("scrolling after it:       ");
		w.Close();
		Rest(200);
		Check("measured", true);
	}

	private static void Real(string photos, bool card, bool away, bool shell)
	{
		void Say(string s)
		{
			Lines.Add("     " + s);
			File.WriteAllLines(Path.Combine(_out, "files.txt"), Lines);   // (what there is, should it not come to the end)
		}
		if (card)
		{
			System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.Default;
		}
		if (shell)
		{
			App.ApplyProcessRenderMode(new AppSettings { ProcessSoftwareRender = true });
			RenderDevice.KeepSeconds = 3.0;
			_ = AfterWindow.GiveBack(test: true);
			Rest(1500);
			Rest(300);
			Say($"card there: tier {RenderCapability.Tier >> 16}; before any window {AfterWindow.Private() / 1048576} MB, {Process.GetCurrentProcess().HandleCount} handles");
		}
		string few = Made("few");
		Say($"drawn by the {(shell ? "card once it is open" : card ? "graphics card" : "processor")}, window {(away ? "outside the screen" : "on the screen, cloaked")}, glass {WindowGlass.On}");
		foreach ((double ww, double wh) in new[] { (1598.0, 917.0) })
		{
			FilesKept.Set("view", new FileManner(FileView.Icons, 64, FileSort.Name, false, FileGroup.None).Text);
			FilesKept.Set("details", "1");
			long t0 = Stopwatch.GetTimestamp();
			FilesWindow w = new FilesWindow(few, null, t0, StyleKind.Mac, true) { WindowStartupLocation = WindowStartupLocation.Manual, Left = away ? -6000.0 : 160.0, Top = 60.0, Width = ww, Height = wh, ShowActivated = false, ShowInTaskbar = false };
			w.SourceInitialized += delegate
			{
				int on = 1;
				int r = DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(w).Handle, 13, ref on, sizeof(int));
				if (r != 0) { throw new InvalidOperationException("not cloaked: " + r); }
			};
			w.Show();
			Painted(w);
			Say($"{ww:0}x{wh:0}: open in {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms");
			if (shell)
			{
				Flashes seen = new Flashes(new System.Windows.Interop.WindowInteropHelper(w).Handle);
				Until(() => RenderDevice.QaOnCard(w), 3000);
				long t1 = Stopwatch.GetTimestamp();
				double open = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
				Painted(w);
				Say($"on the card {open:0} ms after it was asked for, its first picture there took {Stopwatch.GetElapsedTime(t1).TotalMilliseconds:0} ms");
				Rest(300);
				Say(seen.Told());
			}
			Rest(700);
			Say("nothing moves:      " + During(700, _ => { }));
			w.Go(photos);
			Until(() => Seen(w), 20000);
			Rest(300);
			FileList list = w.QaList;
			void Wheel(int by) => list.QaBody.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, by) { RoutedEvent = UIElement.MouseWheelEvent });
			int left = 0;
			Say("wheel, icons:       " + During(1800, i => Wheel(i % 30 < 15 ? -120 : 120)));
			Until(() => Seen(w), 20000);
			w.QaManner = new FileManner(FileView.Details, 64, FileSort.Name, false, FileGroup.None);
			Rest(400);
			Say("wheel, rows:        " + During(1800, i => Wheel(i % 30 < 15 ? -120 : 120)));
			w.QaManner = new FileManner(FileView.Icons, 64, FileSort.Name, false, FileGroup.None);
			Until(() => Seen(w), 20000);
			Rest(300);
			Say("going down, keys:   " + During(1500, i => { if (i % 2 == 0) { list.QaKey(Key.Down); } }));
			Say("details, shut/open: " + During(1500, i => { if (i % 8 == 0) { w.QaDetailsSwitch(); } }));
			w.QaNewTab(few);
			Rest(500);
			Say("tab to tab:         " + During(1500, i => { if (i % 5 == 0) { w.QaToTab(left ^= 1); } }));
			w.QaToTab(0);
			Rest(300);
			int wide = 0;
			long until = Environment.TickCount64 + 1500L;   // (nothing of less priority than the drawing gets its turn meanwhile)
			Frames.Run(_ => { w.Width = ww - 300.0 + 3.0 * Math.Abs(wide++ % 200 - 100); return Environment.TickCount64 < until; });
			Say("size by the edge:   " + During(1500, _ => { }));
			Rest(100);
			w.Width = ww;
			Rest(200);
			Say($"memory with the window open: {AfterWindow.Private() / 1048576} MB, {Process.GetCurrentProcess().HandleCount} handles");
			w.Close();
			Rest(1200);
			Say($"after it: {AfterWindow.Private() / 1048576} MB");
			if (shell)
			{
				for (int i = 0; i < 3; i++)
				{
					t0 = Stopwatch.GetTimestamp();
					FilesWindow again = new FilesWindow(few, null, t0, StyleKind.Mac, true) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 160.0, Top = 60.0, Width = ww, Height = wh, ShowActivated = false, ShowInTaskbar = false };
					again.SourceInitialized += delegate { int on = 1; DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(again).Handle, 13, ref on, sizeof(int)); };
					again.Show();
					Painted(again);
					double drawn = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
					bool held = RenderDevice.Held;
					Until(() => RenderDevice.QaOnCard(again), 3000);
					long t1 = Stopwatch.GetTimestamp();
					Painted(again);
					Say($"opened again: {drawn:0} ms, then on the card ({(held ? "ready" : "asleep")}): {Stopwatch.GetElapsedTime(t1).TotalMilliseconds:0} ms");
					Rest(500);
					again.Close();
					Rest(i == 1 ? 5500 : 300);   // (the card has gone back before the last one)
				}
				Window other = new Window { Width = 40.0, Height = 40.0, Left = -4000.0, Top = -4000.0, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
				other.Show();   // (the shell always has a bar that is shown; the device goes with its pictures)
				Rest(5000);
				_ = AfterWindow.GiveBack(test: true);
			Rest(1500);
				Rest(300);
				Say($"the card given back: {AfterWindow.Private() / 1048576} MB, {Process.GetCurrentProcess().HandleCount} handles");
				other.Close();
			}
		}
		Check("measured", true);
	}

	private static string During(int ms, Action<int> act)
	{
		Pace p = new Pace();
		long t = Stopwatch.GetTimestamp();
		for (int i = 0; Stopwatch.GetElapsedTime(t).TotalMilliseconds < ms; i++)
		{
			act(i);
			Rest(50);
		}
		return p.Told();
	}

	[System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
	private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint how, uint flags, nint like);

	// Windows forgets what it holds of these files in memory: they come from the disk again.
	private static void Cold(string folder)
	{
		foreach (string f in Directory.GetFiles(folder))
		{
			if (folder.Contains("speed-test", StringComparison.Ordinal))   // (only what was made for this test)
			{
				File.SetLastWriteTimeUtc(f, DateTime.UtcNow);   // (what Windows has kept of them is out of date)
			}
			CreateFileW(f, 0x80000000u, 7u, 0, 3u, 0x20000000u, 0).Dispose();
		}
	}

	private static void Stuck(string folder, bool one)
	{
		void Say(string s) => Lines.Add("     " + s);
		string few = Made("few");
		long still = Environment.TickCount64 + 900L;
		Frames.Run(_ => Environment.TickCount64 < still);
		Meter idle = new Meter();
		Until(() => Environment.TickCount64 >= still, 3000);
		Say("a movement in which nothing changes: " + idle.Told());
		int all = Directory.GetFiles(folder).Length;
		bool Whole(FilesWindow w) => w.QaList.Data.All.Length == all && w.QaList.QaSeen().All(e => e.PictureFor > 0 && e.Picture != null && !e.Waits);
		foreach ((FileView view, int px) in one ? new[] { (FileView.Icons, 64) } : new[] { (FileView.Icons, 64), (FileView.Icons, 128), (FileView.Details, 64), (FileView.Columns, 64) })
		{
			FilesKept.Set("view", new FileManner(view, px, FileSort.Name, false, FileGroup.None).Text);
			Cold(folder);
			FilePictures.Forget();
			FilesWindow w = new FilesWindow(few, null, Stopwatch.GetTimestamp(), StyleKind.Mac, true) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000.0, Top = -6000.0, Width = 1500.0, Height = 900.0, ShowActivated = false };
			w.Show();
			Rest(500);
			Say($"{view} {px}, {all} files:");
			Meter m = new Meter();
			long t = Stopwatch.GetTimestamp();
			w.Go(folder);
			Until(() => w.QaList.Data.All.Length == all, 5000);
			double read = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
			bool whole = Until(() => Whole(w), 9000);
			Say($"  opening: files there after {read:0} ms, every picture seen after {(whole ? Stopwatch.GetElapsedTime(t).TotalMilliseconds.ToString("0") : "more than 9000")} ms; {m.Told()}");
			m = new Meter();
			double y = 0.0, end = Math.Max(1.0, w.QaList.QaHeight - 700.0);
			t = Stopwatch.GetTimestamp();
			int far = 0;
			while (Stopwatch.GetElapsedTime(t).TotalMilliseconds < 2500.0)
			{
				y = (y + 40.0) % end;
				w.QaList.QaScroll(y);
				far++;
				Rest(8);
			}
			Say($"  scrolling, {far} steps: {m.Told()}");
			w.QaList.QaScroll(0.0);
			w.QaList.QaChoose(0, false, false);
			if (view != FileView.Columns)
			{
				w.QaDetailsSwitch();
			}
			Rest(200);
			m = new Meter();
			for (int i = 0; i < 25; i++)
			{
				w.QaList.QaKey(Key.Down);
				Rest(60);
			}
			Say($"  going down with the keys, details {(view != FileView.Columns ? "beside" : "off")}: {m.Told()}");
			if (view != FileView.Columns)
			{
				w.QaDetailsSwitch();
			}
			w.Close();
			Rest(300);
		}
	}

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
