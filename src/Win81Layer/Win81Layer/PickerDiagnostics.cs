#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// --appstest <folder> pick: the window for choosing a file for another program, and how its dialog is read, hidden and told. The
// dialogs are made up here, of the same parts as the real ones, and are never shown. The real ones are for the test machine.
internal static class PickerDiagnostics
{
	private static readonly List<string> Commands = new List<string>();

	internal static void Run(AppsDiagnostics.Test t)
	{
		string folder = Path.Combine(t.Out, "folder");
		if (Directory.Exists(folder))
		{
			Directory.Delete(folder, true);
		}
		Directory.CreateDirectory(Path.Combine(folder, "inner"));
		foreach (string n in new[] { "one.txt", "two words.txt", "notes.md", "numbers.csv" })
		{
			File.WriteAllText(Path.Combine(folder, n), "x");
		}
		try
		{
			Words(t, folder);
			Dialogs(t, folder);
			Held(t, folder);
			Windows(t, folder);
			Pictures(t, folder);
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	// ----- what is written in a dialog

	private static void Words(AppsDiagnostics.Test t, string folder)
	{
		(string Type, string? Mask)[] types =
		{
			("Text documents (*.txt)", "*.txt"), ("Pictures (*.png;*.jpg)", "*.png;*.jpg"), ("All files (*.*)", null), ("Text files", null),
			("Report (final) (*.doc; *.docx)", "*.doc;*.docx"), ("Logs (*.log*)", "*.log*"), ("Anything (new)", null), ("Set (data_*.csv)", "data_*.csv"), ("", null)
		};
		string bad = string.Join(", ", types.Where(x => PickWish.MaskOf(x.Type) != x.Mask).Select(x => $"{x.Type}: {PickWish.MaskOf(x.Type)}"));
		t.Check("the kinds of files are read from their words", bad.Length == 0, $"{types.Length} kinds {bad}");
		t.Check("patterns", FileReader.Fits("a.TXT", "*.txt;*.md") && FileReader.Fits("b.md", "*.txt;*.md") && !FileReader.Fits("c.doc", "*.txt;*.md") && FileReader.Fits("anything", null) && !FileReader.Fits("a.txt", FileReader.NoFiles) && FileReader.Fits("x.log1", "*.log*"));
		string greek = "\u0391\u03C1\u03C7\u03B5\u03AF\u03BF.txt";
		t.Check("one name, several names", PickWish.Names("two words.txt").SequenceEqual(new[] { "two words.txt" }) && PickWish.Names("\"a.txt\" \"" + greek + "\"").SequenceEqual(new[] { "a.txt", greek }) && PickWish.Names("\"a b.txt\"").SequenceEqual(new[] { "a b.txt" }) && PickWish.Names("  ").Length == 0);
		t.Check("what goes into the field", PickWish.Written(new[] { @"C:\a b.txt" }) == @"C:\a b.txt" && PickWish.Written(new[] { @"C:\a b.txt", @"D:\c.txt" }) == "\"C:\\a b.txt\" \"D:\\c.txt\"");
		bool throws = false;
		try { PickWish.FullOf("a|b<c", folder); } catch (ArgumentException) { throws = true; }
		t.Check("full paths", PickWish.FullOf("x.txt", folder) == Path.Combine(folder, "x.txt") && PickWish.FullOf(@"..\y.txt", Path.Combine(folder, "inner")) == Path.Combine(folder, "y.txt") && PickWish.FullOf("\"" + @"C:\z.txt" + "\"", folder) == @"C:\z.txt" && PickWish.FullOf("%SystemRoot%", folder) == Environment.GetFolderPath(Environment.SpecialFolder.Windows) && throws);
		string root = Path.GetPathRoot(folder)!, here = Path.Combine(folder, "inner");
		bool web = false;
		try { PickWish.FullOf("https://a.b/c.png", folder); } catch (ArgumentException) { web = true; }
		t.Check("a path without its beginning starts where the window is, not where this process stands", PickWish.FullOf(root.Substring(0, 2) + "x.txt", here) == Path.Combine(here, "x.txt") && PickWish.FullOf(@"\x.txt", here) == root + "x.txt" && web, $"{PickWish.FullOf(root.Substring(0, 2) + "x.txt", here) == Path.Combine(here, "x.txt")} {PickWish.FullOf(@"\x.txt", here) == root + "x.txt"} {web}");
		string why = "";
		try { File.ReadAllText(Path.Combine(folder, "a secret name.txt")); } catch (IOException ex) { why = Picker.Why(ex); }
		t.Check("the log says what went wrong and names no file", why.Contains("FileNotFoundException") && !why.Contains("secret") && !why.Contains('\\'), why);
		string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		(string Said, string? To)[] places = { ("Address: " + folder, folder), ("\u0394\u03B9\u03B5\u03CD\u03B8\u03C5\u03BD\u03C3\u03B7: " + folder, folder), ("Address: Documents", documents), ("Address: " + Path.GetFileName(home), home), ("Address: Local Disk (C:)", "C:\\"), ("Address: C:\\", "C:\\"), ("Address: This PC", FilePlace.Computer), ("Address: Nowhere at all", null), ("Address: C:\\not\\there", null), ("", null) };
		string wrong = string.Join(", ", places.Where(p => Picker.PlaceOf(p.Said) != p.To).Select(p => p.Said.Length + " letters -> " + (Picker.PlaceOf(p.Said) == null ? "nothing" : "something else")));
		t.Check("where it begins", wrong.Length == 0, $"{places.Length} ways to say it {wrong}");
	}

	// ----- made-up dialogs

	private const string Head =
		"Static|1092|40000000|\nStatic|1091|40000000|\nStatic|1093|40000000|\nListBox|1120|40000303|\nStatic|1095|40000000|\nButton|1038|48030000|&Help\n";

	private const string Bar =
		"WorkerW|0|56000000|\n ReBar|40965|56000000|\n  Address Band Root|41477|56010000|\n   Breadcrumb Parent|0|56000000|\n    ToolbarWindow32|1001|5600b84d|Address: @\n";

	private const string View =
		"DUIViewWndClassName|0|52000000|\n DirectUIHWND|0|56000000|\n  CtrlNotifySink|0|56000000|\n   NamespaceTreeControl|0|56000000|\n    SysTreeView32|100|5621922d|\n  CtrlNotifySink|0|56000000|\n   SHELLDLL_DefView|1121|56010000|ShellView\n    DirectUIHWND|0|56000000|\n     Button|77|50000000|inside\n";

	private const string OpenField = "Static|1090|50020102|File &name:\nComboBoxEx32|1148|50010042|\nStatic|1089|50020102|Files of &type:\nComboBox|1136|50010203|=\n";

	private const string Keys = "Button|1|50030001|&Open\nButton|2|50030000|Cancel\n";

	private const string OpenOne = View + OpenField + Keys + Head + Bar;

	private const string FolderOne = View + "Static|1090|50020102|Folder:\nEdit|1152|50010080|\nButton|1|50030001|Select Folder\nButton|2|50030000|Cancel\n" + Head + Bar;

	private const string SaveView = View + "  FloatNotifySink|0|56000000|\n   ComboBox|0|50010242|\n    Edit|1001|50000380|report.txt\n  FloatNotifySink|0|46000000|\n   Button|0|4001008c|\n  FloatNotifySink|0|56000000|\n   ComboBox|0|50030203|=\n";

	private const string SaveOne = SaveView + "ToolbarWindow32|0|5603915d|\nButton|1|50030001|&Save\nButton|2|50030000|Cancel\n" + Head + Bar;

	private static void Dialogs(AppsDiagnostics.Test t, string folder)
	{
		(string Name, string Parts, bool Is, Picker.Sense Sense, PickKind Kind)[] all =
		{
			("open", OpenOne, true, Picker.Sense.Clear, PickKind.Open),
			("open, still being built", OpenField + Keys + Head, true, Picker.Sense.NotYet, PickKind.Open),
			("open, no kinds", View + "Static|1090|50020102|File &name:\nComboBoxEx32|1148|50010042|\n" + Keys + Head + Bar, true, Picker.Sense.Clear, PickKind.Open),
			("folder", FolderOne, true, Picker.Sense.Clear, PickKind.Folder),
			("save", SaveOne, true, Picker.Sense.Clear, PickKind.Save),
			("open with a tick and a list of the program", View + "  FloatNotifySink|0|56000000|\n   Button|0|50032403|Keep the folder\n  FloatNotifySink|0|56000000|\n   ComboBox|0|50030203|=\n" + OpenField + Keys + Head + Bar, true, Picker.Sense.Strange, PickKind.Open),
			("open with a word of the program", View + "  FloatNotifySink|0|56000000|\n   Static|0|50000000|Only a word\n" + OpenField + Keys + Head + Bar, true, Picker.Sense.Strange, PickKind.Open),
			("open with a button more", OpenOne + "Button|0|50032000|More...\n", true, Picker.Sense.Strange, PickKind.Open),
			("open with a list at its button", OpenOne.Replace("50030001|&Open", "5003000d|&Open"), true, Picker.Sense.Strange, PickKind.Open),
			("open with a menu Tools", OpenOne + "ToolbarWindow32|0|5603994d|Tools\n", true, Picker.Sense.Strange, PickKind.Open),
			("open with Help", OpenOne.Replace("1038|48030000", "1038|50030000"), true, Picker.Sense.Strange, PickKind.Open),
			("save with a second list", SaveOne.Replace("ToolbarWindow32|0|5603915d|\n", "") .Replace("DUIViewWndClassName|0|52000000|\n DirectUIHWND|0|56000000|\n", "DUIViewWndClassName|0|52000000|\n DirectUIHWND|0|56000000|\n  FloatNotifySink|0|56000000|\n   ComboBox|0|50030203|=\n"), true, Picker.Sense.Strange, PickKind.Save),
			("open with a part of its own", OpenOne + "#32770|0|5000044c|\n", true, Picker.Sense.Strange, PickKind.Open),
			("the dialog of Windows XP", "Static|1091|50020102|Look &in:\nComboBox|1137|50010213|\nListBox|1120|40000303|\nSHELLDLL_DefView|1121|56010000|\n" + OpenField + Keys, false, Picker.Sense.NotYet, PickKind.Open),
			("a message", "Button|1|50030001|OK\nButton|2|50010000|Cancel\nStatic|65535|50022080|Is this a file dialog?\n", false, Picker.Sense.NotYet, PickKind.Open),
			("a dialog for colours", "Static|65535|50020000|&Basic colors:\nStatic|720|5003000b|\nButton|719|50030000|&Define\nButton|1|50030001|OK\nButton|2|50030000|Cancel\n", false, Picker.Sense.NotYet, PickKind.Open)
		};
		List<string> wrong = new List<string>();
		List<double> took = new List<double>();
		foreach ((string name, string parts, bool isOne, Picker.Sense sense, PickKind kind) in all)
		{
			nint h = Make(parts, folder);
			bool fresh = Picker.Fresh(h);
			long at = Stopwatch.GetTimestamp();
			Picker.Sense got = Picker.Understand(h, out Picker.Parts p);
			took.Add(Stopwatch.GetElapsedTime(at).TotalMilliseconds);
			if (fresh != isOne || isOne && (got != sense || p.Kind != kind || sense == Picker.Sense.Clear && (p.Name == 0 || p.Ok == 0 || p.Address != "Address: " + folder)))
			{
				wrong.Add($"{name}: {fresh} {got} {p.Kind}");
			}
			DestroyWindow(h);
		}
		t.Check("which dialogs are file dialogs, and which have something more in them", wrong.Count == 0, $"{all.Length} dialogs, {took.Max():0.00} ms at most; {string.Join("; ", wrong)}");

		// unseen and seen again
		nint d = Make(OpenOne, folder);
		int was = GetWindowLongW(d, -20);
		bool hid = PickerMark.Hide(d);
		GetLayeredWindowAttributes(d, out _, out byte alpha, out _);
		t.Check("unseen", hid && PickerMark.Has(d) && alpha == 0 && (GetWindowLongW(d, -20) & 0x80000) != 0, $"alpha {alpha}");
		int mine = PickerMark.PutBack();
		t.Check("a dialog of a shell that lives is left alone", mine == 0 && PickerMark.Has(d), $"{mine} given back");
		PickerMark.Show(d);
		t.Check("seen again, as it was", !PickerMark.Has(d) && GetWindowLongW(d, -20) == was, $"{was:x} {GetWindowLongW(d, -20):x}");
		PickerMark.Hide(d);
		SetPropW(d, PickerMark.Name, (nint)(0x12345670L | 77L << 32));   // (as a process left it that is gone)
		int back = PickerMark.PutBack();
		t.Check("a dialog of a shell that is gone is given back", back == 1 && !PickerMark.Has(d) && GetWindowLongW(d, -20) == was, $"{back} given back");
		PickerMark.Hide(d);
		t.Check("and all of them for who puts everything back", PickerMark.PutBack(all: true) == 1 && !PickerMark.Has(d) && GetWindowLongW(d, -20) == was);
		SetWindowLongW(d, -20, was | 0x80000);
		t.Check("one that is transparent by itself is not touched", !PickerMark.Hide(d) && !PickerMark.Has(d));
		DestroyWindow(d);

		// told what was chosen
		foreach ((string name, string parts) in new[] { ("open", OpenOne), ("folder", FolderOne), ("save", SaveOne) })
		{
			nint h = Make(parts, folder);
			Picker.Understand(h, out Picker.Parts p);
			Commands.Clear();
			string[] paths = name == "open" ? new[] { Path.Combine(folder, "one.txt"), Path.Combine(folder, "two words.txt") } : new[] { Path.Combine(folder, name == "save" ? "new \u03BD\u03AD\u03BF.md" : "inner") };
			Task<bool> told = Task.Run(() => Picker.Fill(h, p, new PickAnswer(paths, name == "open" ? 1 : -1), (uint)Environment.ProcessId));
			t.Until(() => told.IsCompleted);
			t.Until(() => Commands.Contains("button 1"), 1000);
			StringBuilder b = new StringBuilder(4000);
			SendMessageW(p.Name, 0x000Du, 4000, b);
			int at = name == "open" ? (int)SendMessageW(p.Types, 0x0147u, 0, 0) : 1;
			t.Check("told: " + name, told.IsCompletedSuccessfully && told.Result && b.ToString() == PickWish.Written(paths) && at == 1 && Commands[^1] == "button 1" && (name != "open" || Commands.Contains("kind 1136")), string.Join(", ", Commands));
			if (name == "save")
			{
				Commands.Clear();
				Task<bool> other = Task.Run(() => Picker.Fill(h, p, new PickAnswer(paths, 1), (uint)Environment.ProcessId));
				t.Until(() => other.IsCompleted);
				t.Rest(40);
				t.Check("another kind when saving is refused, and nothing is pressed", other.IsCompletedSuccessfully && !other.Result && Commands.Count == 0, string.Join(", ", Commands));
			}
			DestroyWindow(h);
		}
	}

	// A program that is busy or hangs while its dialog is hidden or given back: made up on a thread of its own, which then stands still.
	private sealed class Busy
	{
		internal nint Dialog;

		internal int Style;

		private readonly Thread _thread;

		private uint _id;

		internal Busy(string folder)
		{
			ManualResetEventSlim made = new ManualResetEventSlim();
			_thread = new Thread(() =>
			{
				Dialog = Make(OpenOne, folder);
				Style = GetWindowLongW(Dialog, -20);
				_id = GetCurrentThreadId();
				made.Set();
				while (GetMessageW(out Message m, 0, 0u, 0u) > 0)
				{
					if (m.What == 0x8001u)
					{
						Thread.Sleep((int)m.W);
						continue;
					}
					DispatchMessageW(ref m);
				}
				DestroyWindow(Dialog);
			}) { IsBackground = true };
			_thread.Start();
			made.Wait(5000);
		}

		internal void Stand(int ms)
		{
			PostThreadMessageW(_id, 0x8001u, ms, 0);
			Thread.Sleep(60);
		}

		internal bool SeenNow => (GetWindowLongW(Dialog, -20) & 0x80000) == 0 || GetLayeredWindowAttributes(Dialog, out _, out byte alpha, out _) && alpha == 255;

		internal bool AsBefore => GetWindowLongW(Dialog, -20) == Style && !PickerMark.Has(Dialog);

		internal void End()
		{
			PostThreadMessageW(_id, 0x0012u, 0, 0);
			_thread.Join(3000);
		}
	}

	private static void Held(AppsDiagnostics.Test t, string folder)
	{
		Busy one = new Busy(folder), two = new Busy(folder);
		// the program stands still while its dialog is being hidden, and somebody gives the dialog back in the meantime
		one.Stand(700);
		Task<bool> hide = Task.Run(() => PickerMark.Hide(one.Dialog));
		t.Rest(150);
		bool waited = !hide.IsCompleted;
		Task give = Task.Run(() => PickerMark.Show(one.Dialog));
		t.Until(() => hide.IsCompleted && give.IsCompleted, 5000);
		t.Rest(50);
		t.Check("given back while it was still being hidden: it is seen, for good", waited && hide.IsCompletedSuccessfully && !hide.Result && one.SeenNow && one.AsBefore, $"it had to wait {waited}, seen {one.SeenNow}, as before {one.AsBefore}, mark {PickerMark.Has(one.Dialog)}");
		// one program hangs: the dialogs of the others are seen at once, its own as well, and who asked goes on
		bool both = PickerMark.Hide(one.Dialog) && PickerMark.Hide(two.Dialog);
		one.Stand(3500);
		two.Stand(3500);
		long at = Stopwatch.GetTimestamp();
		Task<int> back = Task.Run(() => PickerMark.PutBack(all: true));
		bool soon = t.Until(() => one.SeenNow && two.SeenNow, 1000);
		double seen = Stopwatch.GetElapsedTime(at).TotalMilliseconds;
		t.Until(() => back.IsCompleted, 6000);
		double done = Stopwatch.GetElapsedTime(at).TotalMilliseconds;
		t.Check("two programs hang: both dialogs are seen at once, and putting everything back goes on", both && soon && back.IsCompletedSuccessfully && back.Result == 2 && done < 2500.0, $"hidden {both}, seen after {seen:0} ms, went on after {done:0} ms");
		t.Check("and when they answer again, all is as it was", t.Until(() => one.AsBefore && two.AsBefore, 6000));
		one.End();
		two.End();
	}

	private static WndProc? _dialog;

	private static nint _first;

	private static readonly HashSet<string> Made = new HashSet<string>();

	private static WndProc? _plain;

	// Text: | ends each part; = is a list with three kinds, @ the folder.
	private static nint Make(string parts, string folder)
	{
		if (_plain == null)
		{
			LoadLibraryW("comctl32.dll");
			Controls c = new Controls { Size = 8, What = 0x3FFF };
			InitCommonControlsEx(ref c);
			_plain = DefWindowProcW;
			foreach (string name in new[] { "DUIViewWndClassName", "DirectUIHWND", "CtrlNotifySink", "FloatNotifySink", "NamespaceTreeControl", "SHELLDLL_DefView", "WorkerW", "ReBar", "Address Band Root", "Breadcrumb Parent" })
			{
				Class k = new Class { Proc = Marshal.GetFunctionPointerForDelegate(_plain), Instance = GetModuleHandleW(null), Name = name };
				RegisterClassW(ref k);
				Made.Add(name);
			}
			_dialog = delegate(nint h, uint what, nint w, nint l)
			{
				if (what == 0x0111u)
				{
					Commands.Add((w >> 16) == 1 ? "kind " + (w & 0xFFFF) : "button " + (w & 0xFFFF));
				}
				return CallWindowProcW(_first, h, what, w, l);
			};
		}
		nint top = CreateWindowExW(0x00010101, "#32770", "Open", 0x86cc02c4, -9000, -9000, 960, 540, 0, 0, GetModuleHandleW(null), 0);
		_first = SetWindowLongPtrW(top, -4, Marshal.GetFunctionPointerForDelegate(_dialog!));
		List<nint> path = new List<nint> { top };
		foreach (string line in parts.Split('\n', StringSplitOptions.RemoveEmptyEntries))
		{
			int deep = line.Length - line.TrimStart(' ').Length;
			string[] p = line.Trim().Split('|');
			path.RemoveRange(deep + 1, path.Count - deep - 1);
			nint c = 0;
			if (p[0] == "Edit" && deep > 0)
			{
				// (a list with a field makes that by itself)
				c = FindWindowExW(path[deep], 0, "Edit", null);
				SetWindowTextW(c, p[3]);
			}
			if (c == 0)
			{
				c = CreateWindowExW(0, p[0], p[3] == "=" ? "" : p[3].Replace("@", folder), uint.Parse(p[2], System.Globalization.NumberStyles.HexNumber), 0, 0, 200, 24, path[deep], int.Parse(p[1]), GetModuleHandleW(null), 0);
			}
			if (p[0] == "ToolbarWindow32")
			{
				SetWindowTextW(c, p[3].Replace("@", folder));   // (it does not take the text it is made with)
			}
			if (p[3] == "=")
			{
				foreach (string type in new[] { "Text files (*.txt)", "Notes (*.md)", "All files (*.*)" })
				{
					SendMessageW(c, 0x0143u, 0, new StringBuilder(type));
				}
				SendMessageW(c, 0x014Eu, 0, 0);
			}
			path.Add(c);
		}
		return top;
	}

	// ----- the window

	private static PickWish Wish(string folder, PickKind kind, bool several = false, string name = "") => new PickWish
	{
		Kind = kind, Several = several, Place = folder, Name = name, Program = "Editor",
		Title = kind switch { PickKind.Save => "Save As", PickKind.Folder => "Select Folder", _ => "Open" }, Button = kind switch { PickKind.Save => "Save", PickKind.Folder => "Select Folder", _ => "Open" },
		Types = kind == PickKind.Folder ? Array.Empty<string>() : new[] { "Text files (*.txt)", "Notes (*.md)", "All files (*.*)" }
	};

	private static FilesWindow Opened(AppsDiagnostics.Test t, PickWish wish, StyleKind kind, List<string> said)
	{
		FilesWindow w = new FilesWindow(wish.Place, null, 0, kind, false, wish)
		{
			Chose = a => said.Add(string.Join("|", a.Paths.Select(Path.GetFileName)) + (a.Type >= 0 ? " kind " + a.Type : "")),
			GaveUp = () => said.Add("gave up"),
			WantsWindows = () => said.Add("Windows")
		};
		t.Show(w);
		t.Until(() => w.QaList.Count > 0);
		return w;
	}

	private static string Shown(FilesWindow w) => string.Join(",", w.QaList.Data.All.Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal));

	private static void Windows(AppsDiagnostics.Test t, string folder)
	{
		foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 })
		{
			FilesLook.ForTest = ShellStyle.ForTest = kind;
			List<string> said = new List<string>();
			FilesWindow w = Opened(t, Wish(folder, PickKind.Open), kind, said);
			string first = Shown(w);
			bool none = !w.QaCanGo;
			w.QaList.Pick("one.txt", show: true);
			t.Rest(20);
			bool can = w.QaCanGo;
			w.QaList.PickAll();
			int all = w.QaList.PickedCount;
			w.QaAccept();
			bool still = !w.QaCanGo;
			t.Check($"{kind}: open one", first == "inner,one.txt,two words.txt" && none && can && all == 1 && still && said.SequenceEqual(new[] { "one.txt" }), $"{first}; {string.Join("; ", said)}; all picks {all}");
			w.Anew();
			w.QaKind(1);
			t.Until(() => Shown(w) == "inner,notes.md", 2000);
			string second = Shown(w);
			w.QaList.Pick("notes.md", show: true);
			t.Rest(20);
			w.QaAccept();
			t.Check($"{kind}: another kind of files", second == "inner,notes.md" && said.Count == 2 && said[1] == "notes.md kind 1", $"{second}; {said[^1]}");
			w.Close();
			t.Check($"{kind}: closing it after the answer says nothing more", said.Count == 2);

			said.Clear();
			w = Opened(t, Wish(folder, PickKind.Save, name: "report.txt"), kind, said);
			bool named = w.QaName == "report.txt" && w.QaCanGo;
			string[] kinds = w.QaKindMenu();
			w.QaAccept();
			t.Until(() => said.Count > 0);
			t.Check($"{kind}: save", named && said.SequenceEqual(new[] { "report.txt" }), string.Join("; ", said));
			t.Check($"{kind}: another kind when saving is left to Windows' window", kinds.Length == 2 && kinds[1].Contains("Windows' window"), string.Join("; ", kinds));
			w.Close();

			said.Clear();
			w = Opened(t, Wish(folder, PickKind.Folder), kind, said);
			string folders = Shown(w);
			w.QaAccept();
			w.Anew();
			w.QaList.Pick("inner", show: true);
			t.Rest(20);
			w.QaAccept();
			t.Check($"{kind}: a folder", folders == "inner" && said.SequenceEqual(new[] { Path.GetFileName(folder), "inner" }), $"{folders}; {string.Join("; ", said)}");
			w.Close();
		}
		FilesLook.ForTest = ShellStyle.ForTest = StyleKind.Windows11;
		List<string> got = new List<string>();
		FilesWindow x = Opened(t, Wish(folder, PickKind.Open), StyleKind.Windows11, got);
		t.Check("it is none of the windows of files", !FilesWindow.IsOpen && !x.ShowInTaskbar && !x.QaStrip, $"open {FilesWindow.IsOpen}, in the bar {x.ShowInTaskbar}, tabs {x.QaStrip}");
		x.QaName = "\"one.txt\" \"two words.txt\"";
		x.QaAccept();
		t.Rest(20);
		t.Check("several typed before it is known whether it takes them: it waits", got.Count == 0 && x.QaPickSaid != "Only one can be chosen here", got.Count + " answers, " + x.QaPickSaid);
		x.QaName = "";
		x.KnowSeveral(true);
		t.Rest(60);
		t.Check("and is chosen as soon as it is known", got.Count == 1 && got[0] == "one.txt|two words.txt", string.Join("; ", got));
		got.Clear();
		x.Anew();
		x.QaName = "";
		x.QaList.Pick("one.txt", show: true);
		x.QaList.Pick("two words.txt", show: true, add: true);
		t.Rest(20);
		string field = x.QaName;
		x.QaAccept();
		t.Check("several", field == "\"one.txt\" \"two words.txt\"" && got[^1] == "one.txt|two words.txt", $"{field}; {got[^1]}");
		x.Anew();
		x.QaName = "numbers.csv";
		x.QaAccept();
		t.Until(() => got.Count == 2);
		x.Anew();
		x.QaName = "\"notes.md\" \"" + Path.Combine(folder, "one.txt") + "\"";
		x.QaAccept();
		t.Until(() => got.Count == 3);
		t.Check("names that were typed", got.Count == 3 && got[1] == "numbers.csv" && got[2] == "notes.md|one.txt", string.Join("; ", got));
		x.Anew();
		x.QaName = "*.csv";
		x.QaAccept();
		t.Until(() => Shown(x) == "inner,numbers.csv", 2000);
		string masked = Shown(x);
		x.QaName = Path.Combine(folder, "inner");
		x.QaAccept();
		bool inside = t.Until(() => x.Title == "Open" && x.QaList.Data.Place == Path.Combine(folder, "inner"), 2000);
		t.Check("*.csv shows those, a folder is gone to", masked == "inner,numbers.csv" && inside && got.Count == 3, $"{masked}; {inside}; {got.Count} answers");
		x.QaBrought(new[] { Path.Combine(folder, "one.txt") });
		bool there = t.Until(() => x.QaList.Data.Place == folder && x.QaList.PickedCount == 1, 2000);
		t.Check("a file that is dropped or pasted is shown where it is", there && x.QaName == "one.txt" && got.Count == 3, x.QaName);
		bool taken = new[] { (Key.Delete, false), (Key.F2, false), (Key.X, true), (Key.Z, true), (Key.T, true), (Key.W, true), (Key.N, true), (Key.F11, false) }.All(k => x.QaPickKey(k.Item1, k.Item2));
		string[] menu = x.QaPickMenu(x.QaList.Focused);
		t.Check("nothing here deletes, renames or moves", taken && !menu.Any(m => m.Contains("Delete") || m.Contains("Rename") || m.Contains("Cut") || m.Contains("Paste")) && File.Exists(Path.Combine(folder, "one.txt")), string.Join(", ", menu));
		x.QaPickKey(Key.Escape);
		x.QaPickKey(Key.Escape);
		t.Check("Esc is Cancel, once", got.Count == 4 && got[3] == "gave up", string.Join("; ", got));
		x.Close();
		t.Check("and closing says it no second time", got.Count == 4);
		got.Clear();
		x = Opened(t, Wish(folder, PickKind.Open), StyleKind.Windows11, got);
		x.Close();
		t.Check("closed by its cross: Cancel", got.SequenceEqual(new[] { "gave up" }), string.Join("; ", got));
		string[] bare = Parts(x).Where(e => e is Button && (AutomationProperties.GetName(e) is not { Length: > 0 })).Select(e => e.GetType().Name).ToArray();
		t.Check("every button has a name", bare.Length == 0, string.Join(", ", bare));
		Repaired(t, folder);
		// made while Windows' dialog is still being built, and told a moment later what is asked for: then like one that knew it from the start
		foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 })
		{
			FilesLook.ForTest = ShellStyle.ForTest = kind;
			got.Clear();
			FilesWindow e = new FilesWindow(Path.GetTempPath(), null, 0, kind, false, new PickWish { Kind = PickKind.Save, Place = Path.GetTempPath(), Known = false })
			{
				Chose = a => got.Add(string.Join("|", a.Paths.Select(Path.GetFileName)) + (a.Type >= 0 ? " kind " + a.Type : ""))
			};
			t.Show(e);
			t.Rest(30);
			bool waits = !e.QaCanGo && !Parts(e).Any(q => q is TextBox b && AutomationProperties.GetName(b) == "File name");
			long since = Stopwatch.GetTimestamp();
			e.Tell(Wish(folder, PickKind.Save, name: "report.txt"));
			double took = Stopwatch.GetElapsedTime(since).TotalMilliseconds;
			t.Until(() => e.QaList.Count > 0);
			string files = Shown(e), name = e.QaName;
			e.QaAccept();
			t.Until(() => got.Count > 0);   // (a name is looked at on another thread)
			t.Check($"{kind}: made before it is known what is asked for", waits && files == "inner,one.txt,two words.txt" && name == "report.txt" && e.Title == "Save As" && got.SequenceEqual(new[] { "report.txt kind 0" }) | got.SequenceEqual(new[] { "report.txt" }), $"{files}; {name}; {string.Join("; ", got)}; told in {took:0} ms");
			e.Close();
		}
		FilesLook.ForTest = ShellStyle.ForTest = StyleKind.Mac;
		List<double> ms = new List<double>();
		for (int i = 0; i < 6; i++)
		{
			long at = Stopwatch.GetTimestamp();
			FilesWindow y = new FilesWindow(folder, null, 0, StyleKind.Mac, false, Wish(folder, PickKind.Open)) { Left = -6000.0, Top = -6000.0, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
			y.Show();
			y.UpdateLayout();
			ms.Add(Stopwatch.GetElapsedTime(at).TotalMilliseconds);
			t.Rest(60);
			y.Close();
		}
		t.Check("made and laid out", ms.Skip(1).OrderBy(v => v).ElementAt(2) < 150.0, string.Join(", ", ms.Select(v => v.ToString("0"))) + " ms");
		FilesLook.ForTest = ShellStyle.ForTest = null;
	}

	private static void Repaired(AppsDiagnostics.Test t, string folder)
	{
		List<string> got = new List<string>();
		// a name on a drive that takes its time
		FilesWindow x = Opened(t, Wish(folder, PickKind.Open), StyleKind.Windows11, got);
		FilesWindow.QaFarMs = 500;
		x.QaName = "one.txt";
		x.QaAccept();
		bool looks = x.QaLooking && !x.QaCanGo;
		x.QaPickKey(Key.Escape);
		bool quick = got.SequenceEqual(new[] { "gave up" });
		t.Rest(700);
		t.Check("Cancel while a name is still looked up", looks && quick && got.Count == 1, $"{looks}; {string.Join("; ", got)}");
		x.Close();
		got.Clear();
		x = Opened(t, Wish(folder, PickKind.Open), StyleKind.Windows11, got);
		x.QaName = "one.txt";
		x.QaAccept();
		x.Close();
		t.Rest(700);
		t.Check("closed while a name is still looked up: Cancel, and no answer after it", got.SequenceEqual(new[] { "gave up" }), string.Join("; ", got));
		x = Opened(t, Wish(folder, PickKind.Open), StyleKind.Windows11, got);
		long at = Stopwatch.GetTimestamp();
		x.QaBrought(new[] { Path.Combine(folder, "inner", "..", "numbers.csv") });
		double held = Stopwatch.GetElapsedTime(at).TotalMilliseconds;
		t.Check("a file that is brought from a far drive does not hold up the window", held < 120.0 && t.Until(() => x.QaList.PickedCount == 1, 3000), $"{held:0} ms");
		x.Close();
		foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11 })
		{
			FilesLook.ForTest = ShellStyle.ForTest = kind;
			foreach (PickKind what in new[] { PickKind.Open, PickKind.Save })
			{
				got.Clear();
				x = Opened(t, Wish(folder, what, name: what == PickKind.Save ? "report.txt" : ""), kind, got);
				x.QaList.Pick("one.txt", show: true);
				t.Rest(20);
				x.QaBrought(new[] { Path.Combine(folder, "inner", "..", "numbers.csv") });
				x.QaPickKey(Key.Enter);
				bool none = got.Count == 0;
				t.Until(() => got.Count > 0, 3000);
				t.Rest(60);
				t.Check($"{kind}, {what}: Enter right after a file was pasted means that file", none && got.SequenceEqual(new[] { "numbers.csv" }), string.Join("; ", got));
				x.Close();
			}
		}
		FilesWindow.QaFarMs = 0;
		FilesLook.ForTest = ShellStyle.ForTest = StyleKind.Windows11;
		got.Clear();
		x = Opened(t, Wish(folder, PickKind.Open), StyleKind.Windows11, got);
		x.QaList.Pick("one.txt", show: true);
		t.Rest(20);
		x.QaGoing(Path.Combine(folder, "inner"));
		x.QaPickKey(Key.Enter);
		bool old = got.Count == 0;
		x.QaGoing(folder);
		x.QaPickKey(Key.Enter);
		t.Check("Enter while another folder is still being read does not take a file of the old one", old && got.SequenceEqual(new[] { "one.txt" }), $"{old}; {string.Join("; ", got)}");
		x.Anew();
		int pasted = 0;
		FilesWindow.QaPaste = () => pasted++;
		bool plain = x.QaPickKey(Key.V, ctrl: true), shifted = x.QaPickKey(Key.V, ctrl: true, shift: true);
		FilesWindow.QaPaste = null;
		t.Check("Ctrl+Shift+V is no other than Ctrl+V: nothing is copied or moved here", plain && shifted && pasted == 2, $"{plain} {shifted} {pasted}");
		x.Close();

		// saving, and a folder is chosen
		foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11 })
		{
			FilesLook.ForTest = ShellStyle.ForTest = kind;
			got.Clear();
			string inner = Path.Combine(folder, "inner");
			x = new FilesWindow(folder, null, 0, kind, false, Wish(folder, PickKind.Save, name: "report.txt")) { Chose = a => got.Add(a.Paths[0]), GaveUp = () => got.Add("gave up") };
			t.Show(x);
			t.Until(() => x.QaList.Count > 0);
			bool saves = !x.QaOpensFolder && x.QaCanGo;
			x.QaList.Pick("inner", show: true);
			t.Rest(20);
			bool opens = x.QaOpensFolder && x.QaName == "report.txt";
			x.QaAccept();
			bool inside = t.Until(() => x.QaList.Data.Place == inner, 2000);
			t.Rest(40);
			bool nothing = got.Count == 0, again = !x.QaOpensFolder;
			x.QaAccept();
			t.Until(() => got.Count > 0);
			t.Check($"{kind}: saving with a folder chosen: into it first, then saved there", saves && opens && inside && nothing && again && got.SequenceEqual(new[] { Path.Combine(inner, "report.txt") }), $"{saves} {opens} {inside} {nothing} {again} {got.Count}");
			x.Close();
			got.Clear();
			x = new FilesWindow(folder, null, 0, kind, false, Wish(folder, PickKind.Save, name: "report.txt")) { Chose = a => got.Add(a.Paths[0]) };
			t.Show(x);
			t.Until(() => x.QaList.Count > 0);
			x.QaList.Pick("inner", show: true);
			t.Rest(20);
			x.QaName = "other.txt";
			bool back = !x.QaOpensFolder;
			x.QaAccept();
			t.Until(() => got.Count > 0);
			t.Check($"{kind}: but a name that is written after that is saved where it is", back && got.SequenceEqual(new[] { Path.Combine(folder, "other.txt") }));
			x.Close();
		}
		FilesLook.ForTest = ShellStyle.ForTest = StyleKind.Windows11;
	}

	// What a program may say, however long: the row at the foot holds it at every width.
	private static readonly string[] LongTypes = { "All pictures and drawings of every kind (*.jfif;*.pjpeg;*.jpeg;*.pjp;*.jpg;*.png;*.webp;*.gif)", "All files (*.*)" };

	private static PickWish LongWish(string folder, PickKind what) => new PickWish
	{
		Kind = what, Place = folder, Name = what == PickKind.Save ? "a report with a rather long name for the year.txt" : "", Program = "Editor", Title = what == PickKind.Folder ? "Choose the folder for everything" : "Upload an image to the album",
		Button = what == PickKind.Folder ? "Select this folder" : what == PickKind.Save ? "Save" : "Upload these pictures to the album", Types = what == PickKind.Folder ? Array.Empty<string>() : LongTypes
	};

	private static IEnumerable<FrameworkElement> Parts(DependencyObject o)
	{
		for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
		{
			DependencyObject c = VisualTreeHelper.GetChild(o, i);
			if (c is FrameworkElement e)
			{
				yield return e;
			}
			foreach (FrameworkElement below in Parts(c))
			{
				yield return below;
			}
		}
	}

	// Three sheets dark, three light: the four styles, open above, save below; then long words and narrow windows, and folders.
	private static void Pictures(AppsDiagnostics.Test t, string folder)
	{
		List<string> tight = new List<string>();
		int seen = 0;
		foreach (bool dark in new[] { true, false })
		{
			ShellTheme.ForceForTest(dark);
			Sheet("sheet-", new[] { PickKind.Open, PickKind.Save }, 880.0, what => Wish(folder, what, name: what == PickKind.Save ? "report.txt" : ""));
			Sheet("narrow-", new[] { PickKind.Open, PickKind.Save }, 620.0, what => LongWish(folder, what));
			Sheet("long-", new[] { PickKind.Folder, PickKind.Save }, 880.0, what => LongWish(folder, what));

			void Sheet(string name, PickKind[] kinds, double wide, Func<PickKind, PickWish> wish)
			{
				List<BitmapSource> all = new List<BitmapSource>();
				foreach (PickKind what in kinds)
				{
					foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 })
					{
						WindowGlass.Qa = kind == StyleKind.Mac;
						ShellStyle.ForTest = FilesLook.ForTest = kind;
						FilesWindow w = new FilesWindow(folder, null, 0, kind, kind != StyleKind.Windows81, wish(what));
						t.Show(w, wide, 560.0);
						t.Until(() => w.QaList.Count > 0);
						t.Rest(600);   // (on a Mac they come flying)
						if (what == PickKind.Open)
						{
							w.QaList.Pick("two words.txt", show: true);
						}
						else if (wide < 800.0)
						{
							w.QaList.Pick("inner", show: true);
						}
						t.Rest(200);
						all.Add(t.Shot(w));
						foreach (double at in new[] { 620.0, 700.0, 780.0, 880.0, 1200.0 })
						{
							w.Width = at;
							w.UpdateLayout();
							w.UpdateLayout();
							seen++;
							if (w.QaFoot() is { Length: > 0 } bad)
							{
								tight.Add($"{kind} {what} at {at:0}: {bad}");
							}
						}
						w.Close();
						(WindowGlass.Qa, ShellStyle.ForTest, FilesLook.ForTest) = (false, null, null);
					}
				}
				DrawingVisual v = new DrawingVisual();
				using (DrawingContext d = v.RenderOpen())
				{
					for (int i = 0; i < all.Count; i++)
					{
						d.DrawImage(all[i], new Rect(i % 2 * (wide + 10.0), i / 2 * 570.0, wide, 560.0));
					}
				}
				RenderTargetBitmap sheet = new RenderTargetBitmap((int)wide * 2 + 10, 2270, 96.0, 96.0, PixelFormats.Pbgra32);
				sheet.Render(v);
				t.Save(sheet, name + (dark ? "dark" : "light"));
			}
		}
		ShellTheme.ForceForTest(true);
		t.Check("the row at the foot holds every word at every width", tight.Count == 0, $"{seen} windows; {string.Join(" | ", tight.Take(12))}");
	}

	// ----- Windows

	[StructLayout(LayoutKind.Sequential)]
	private struct Message { public nint Window; public uint What; public nint W, L; public uint Time; public int X, Y; }

	[DllImport("user32.dll")]
	private static extern int GetMessageW(out Message m, nint h, uint from, uint to);

	[DllImport("user32.dll")]
	private static extern nint DispatchMessageW(ref Message m);

	[DllImport("user32.dll")]
	private static extern bool PostThreadMessageW(uint thread, uint what, nint w, nint l);

	[DllImport("kernel32.dll")]
	private static extern uint GetCurrentThreadId();

	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate nint WndProc(nint h, uint what, nint w, nint l);

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct Class
	{
		public uint Style;
		public nint Proc;
		public int More, MoreOfWindow;
		public nint Instance, Icon, Cursor, Back;
		public string? Menu;
		public string Name;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Controls { public int Size, What; }

	[DllImport("comctl32.dll")]
	private static extern bool InitCommonControlsEx(ref Controls c);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
	private static extern nint LoadLibraryW(string name);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
	private static extern nint GetModuleHandleW(string? name);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern ushort RegisterClassW(ref Class c);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint CreateWindowExW(uint more, string name, string text, uint style, int x, int y, int w, int h, nint above, nint id, nint module, nint data);

	[DllImport("user32.dll")]
	private static extern bool DestroyWindow(nint h);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint DefWindowProcW(nint h, uint what, nint w, nint l);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint CallWindowProcW(nint first, nint h, uint what, nint w, nint l);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint SetWindowLongPtrW(nint h, int i, nint value);

	[DllImport("user32.dll")]
	private static extern int GetWindowLongW(nint h, int i);

	[DllImport("user32.dll")]
	private static extern int SetWindowLongW(nint h, int i, int value);

	[DllImport("user32.dll")]
	private static extern bool GetLayeredWindowAttributes(nint h, out uint key, out byte alpha, out uint flags);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern bool SetPropW(nint h, string name, nint value);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint FindWindowExW(nint above, nint after, string name, string? text);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern bool SetWindowTextW(nint h, string text);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint SendMessageW(nint h, uint what, nint w, StringBuilder l);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint SendMessageW(nint h, uint what, nint w, nint l);
}
