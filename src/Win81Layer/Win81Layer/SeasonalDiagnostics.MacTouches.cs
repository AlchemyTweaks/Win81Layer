#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// Part of --mactest: the look into a file with Space, the card for the level, About This PC, the menu of the sign at the
// left. On files of its own, off the screens; nothing is asked of Explorer and no key is taken.
internal static partial class SeasonalDiagnostics
{
	private static BitmapSource Drawn(FrameworkElement e, double w, double h, Brush? back)
	{
		Border around = new Border { Background = back, Child = e, Width = w, Height = double.IsNaN(h) ? double.NaN : h, UseLayoutRounding = true };
		TextOptions.SetTextFormattingMode(around, TextFormattingMode.Display);
		around.Measure(new Size(double.IsNaN(w) ? 4000.0 : w, double.IsNaN(h) ? 4000.0 : h));
		around.Arrange(new Rect(around.DesiredSize));
		around.UpdateLayout();
		RenderTargetBitmap r = new RenderTargetBitmap((int)Math.Ceiling(around.ActualWidth), (int)Math.Ceiling(around.ActualHeight), 96.0, 96.0, PixelFormats.Pbgra32);
		r.Render(around);
		r.Freeze();
		around.Child = null;
		return r;
	}

	private static BitmapSource WindowDrawn(Window w, double height = double.NaN)
	{
		FrameworkElement inside = (FrameworkElement)w.Content;
		w.Content = null;
		System.Windows.Documents.TextElement.SetFontFamily(inside, w.FontFamily);
		System.Windows.Documents.TextElement.SetForeground(inside, w.Foreground);
		return Drawn(inside, w.Width, height, w.Background);
	}

	// A small PDF with so many pages, each with its number.
	private static byte[] SmallPdf(int pages)
	{
		StringBuilder s = new StringBuilder("%PDF-1.4\n");
		List<int> at = new List<int>();
		void Add(string body)
		{
			at.Add(s.Length);
			s.Append(at.Count).Append(" 0 obj\n").Append(body).Append("\nendobj\n");
		}
		Add("<< /Type /Catalog /Pages 2 0 R >>");
		Add("<< /Type /Pages /Count " + pages + " /Kids [" + string.Join(" ", Enumerable.Range(0, pages).Select(i => (4 + 2 * i) + " 0 R")) + "] >>");
		Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
		for (int i = 0; i < pages; i++)
		{
			Add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents " + (5 + 2 * i) + " 0 R >>");
			string text = "BT /F1 40 Tf 60 740 Td (Page " + (i + 1) + ") Tj ET";
			Add("<< /Length " + text.Length + " >>\nstream\n" + text + "\nendstream");
		}
		int start = s.Length;
		s.Append("xref\n0 ").Append(at.Count + 1).Append("\n0000000000 65535 f \n");
		foreach (int o in at)
		{
			s.Append(o.ToString("D10")).Append(" 00000 n \n");
		}
		s.Append("trailer << /Size ").Append(at.Count + 1).Append(" /Root 1 0 R >>\nstartxref\n").Append(start).Append("\n%%EOF\n");
		return Encoding.ASCII.GetBytes(s.ToString());
	}

	private static void MacTouches(string outDir, string scene, Action<string, bool, string> check)
	{
		// ----- the key
		const nint window = 77;
		nint files = window;
		List<string> steps = new List<string>();
		bool Press(int vk, long at, bool modified = false, bool down = true) => QuickLook.Key(vk, down, modified, at, () => files, (w, open) => steps.Add(w + (open ? " open" : " next")));
		QuickLook.QaReset();
		bool first = Press(32, 10000), again = Press(32, 10030), up = Press(32, 10100, down: false);
		check("look-space", first && again && up && steps.SequenceEqual(new[] { "77 open" }), string.Join(",", steps));
		steps.Clear();
		QuickLook.QaReset();
		bool letter = Press('N', 20000), gap = Press(32, 20300), gapUp = Press(32, 20350, down: false), next = Press('F', 20500), later = Press(32, 22000);
		check("look-typing", !letter && !gap && !gapUp && !next && later && steps.Count == 1, "a name being typed keeps its spaces");
		steps.Clear();
		QuickLook.QaReset();
		files = 0;
		bool elsewhere = Press(32, 30000), elseUp = Press(32, 30050, down: false);
		files = window;
		bool ctrl = Press(32, 31000, modified: true);
		check("look-elsewhere", !elsewhere && !elseUp && !ctrl && steps.Count == 0, "");
		QuickLook.QaReset(open: true, from: window);
		bool arrow = Press(40, 40000), tab = Press(9, 40010), shut = Press(27, 40020), escUp = Press(27, 40030, down: false);
		bool space = Press(32, 40040);
		files = 5;
		QuickLook.QaReset(open: true, from: window);
		bool other = Press(27, 40050);
		check("look-open", !arrow && !tab && shut && !escUp && space && !other && steps.SequenceEqual(new[] { "77 next", "0 next", "0 next" }), string.Join(",", steps));
		QuickLook.QaReset();
		AppSettings with = new AppSettings { MenuBar = true, TaskbarEnabled = true }, kept = SettingsStore.DiagnosticsOverride ?? SettingsStore.Load();
		bool On(AppSettings s)
		{
			SettingsStore.DiagnosticsOverride = s;
			return QuickLook.On;
		}
		check("look-setting", On(with) && !On(new AppSettings()) && On(new AppSettings { QuickLook = true }) && !On(new AppSettings { MenuBar = true, TaskbarEnabled = true, QuickLook = false }), "");
		SettingsStore.DiagnosticsOverride = kept;

		// ----- a minimized window
		System.Drawing.Rectangle from = new System.Drawing.Rectangle(300, 100, 900, 600), icon = new System.Drawing.Rectangle(940, 1020, 48, 48);
		List<System.Drawing.Rectangle> At(double p)
		{
			int[] cut = new int[61];
			Genie.Cut(from, icon, p, 600, cut);
			return Enumerable.Range(0, 60).Select(i => Genie.Strip(from, icon, p, cut[i] / 600.0, cut[i + 1] / 600.0)).ToList();
		}
		bool whole = true, inside = true, joined = true;
		for (double p = 0.0; p <= 1.0; p += 0.05)
		{
			List<System.Drawing.Rectangle> now = At(p);
			joined &= Enumerable.Range(1, 59).All(i => now[i].Top == now[i - 1].Bottom);
			inside &= now.All(r => r.Left >= 300 && r.Right <= 1200 && r.Top >= 100 && r.Bottom <= 1044 && r.Width >= 1);
		}
		whole = At(0.0).All(r => r.Left == 300 && r.Right == 1200) && At(0.0)[0].Top == 100 && At(0.0)[59].Bottom == 700;
		check("pour-shape", whole && inside && joined && At(1.0).All(r => r.Height == 0 && r.Left >= 940 && r.Right <= 988) && At(0.5)[59].Width < 60 && At(0.5)[0].Width > 700, $"{At(0.5)[0].Width} and {At(0.5)[59].Width} wide half way");
		// a whole screen: the longest step of a side, against strips of the same height
		System.Drawing.Rectangle big = new System.Drawing.Rectangle(0, 27, 1920, 1053);
		double cutStep = 0.0, evenStep = 0.0;
		bool rising = true;
		for (double p = 0.05; p < 0.95; p += 0.05)
		{
			int[] cut = new int[Genie.Cap + 1];
			Genie.Cut(big, icon, p, 1053, cut);
			rising &= cut[0] == 0 && cut[^1] == 1053 && Enumerable.Range(1, Genie.Cap).All(i => cut[i] >= cut[i - 1]);
			System.Drawing.Rectangle[] own = Enumerable.Range(0, Genie.Cap).Where(i => cut[i + 1] > cut[i]).Select(i => Genie.Strip(big, icon, p, cut[i] / 1053.0, cut[i + 1] / 1053.0)).ToArray();
			System.Drawing.Rectangle[] even = Enumerable.Range(0, Genie.Cap).Select(i => Genie.Strip(big, icon, p, i / (double)Genie.Cap, (i + 1.0) / Genie.Cap)).ToArray();
			cutStep = Math.Max(cutStep, Enumerable.Range(1, own.Length - 1).Max(i => Math.Abs(own[i].Left - own[i - 1].Left)));
			evenStep = Math.Max(evenStep, Enumerable.Range(1, even.Length - 1).Max(i => Math.Abs(even[i].Left - even[i - 1].Left)));
		}
		check("pour-strips", rising && cutStep < evenStep && cutStep <= 18.0, $"{Genie.Cap} strips, the longest step of a side {cutStep:0} px, cut evenly {evenStep:0} px");

		// pictures that come late: fewer strips from the second one on, never too few, and more again after a turn without any
		int[] paced = new int[4];
		for (int i = 0; i < 3; i++)
		{
			Genie.Watch pace = new Genie.Watch(0.0, Genie.Cap);
			pace.Frame(5.0);
			pace.Frame(1005.0);
			pace.Frame(2005.0);
			paced[i] = pace.Use(Genie.Cap);
		}
		Genie.Watch calm = new Genie.Watch(0.0, Genie.Least);
		calm.Frame(1.0);
		calm.Say(0.0);
		paced[3] = Genie.Now;
		Genie.Now = Genie.Cap;
		check("pour-pace", paced.SequenceEqual(new[] { 48, 32, 32, 40 }), string.Join(", ", paced));

		// ----- taking a window of our own at its corner
		int Grip(double x, double y, double s = 1.0) => WindowEdges.At(x, y, 900.0 * s, 600.0 * s, s);
		bool corners = Grip(2, 2) == 13 && Grip(15, 1) == 13 && Grip(1, 15) == 13 && Grip(897, 2) == 14 && Grip(885, 1) == 14 && Grip(898, 15) == 14
			&& Grip(2, 597) == 16 && Grip(9, 590) == 16 && Grip(15, 598) == 16 && Grip(897, 597) == 17 && Grip(890, 590) == 17 && Grip(898, 585) == 17;
		bool sides = Grip(2, 300) == 10 && Grip(898, 300) == 11 && Grip(450, 2) == 12 && Grip(450, 598) == 15;
		bool insideGrip = Grip(450, 300) == 0 && Grip(9, 9) == 0 && Grip(880, 20) == 0 && Grip(-1, 5) == 0 && Grip(900, 5) == 0;
		check("edges", corners && sides && insideGrip && Grip(28, 2, 1.5) == 13 && Grip(1335, 885, 1.5) == 17, $"{corners} {sides} {insideGrip}");
		System.Drawing.Rectangle desk = new System.Drawing.Rectangle(0, 0, 1920, 1080);
		check("pour-where", Genie.Inside(icon, desk) && !Genie.Inside(new System.Drawing.Rectangle(4, 100, 48, 48), desk) && !Genie.Inside(new System.Drawing.Rectangle(2100, 1020, 48, 48), desk)
			&& Genie.IsMinimize(8, null, 10.0, 200.0) && !Genie.IsMinimize(9, true, 10.0, 60.0) && !Genie.IsMinimize(20, null, 10.0, 20.0) && Genie.IsMinimize(2, true, 10.0, 115.0) && !Genie.IsMinimize(2, false, 10.0, 70.0)
			&& Genie.IsMinimize(1, null, 15.0, 115.0) && !Genie.IsMinimize(1, null, 15.0, 70.0) && !Genie.IsMinimize(2, null, 15.0, 115.0), "");
		check("pour-setting", Genie.Of(new AppSettings { MenuBar = true, TaskbarEnabled = true }) == Genie.How.Pour && Genie.Of(new AppSettings()) == Genie.How.Scale && Genie.Of(new AppSettings { MinimizeEffect = "windows" }) == Genie.How.Windows, "");

		// ----- Alt+Tab
		SwitchKeys sk = new SwitchKeys();
		List<string> did = new List<string>();
		bool game = false;
		bool K(int vk, bool down = true, bool alt = true, bool shift = false, bool plain = true) => sk.Key(vk, down, alt, shift, plain, () => !game, (s, a) => did.Add(a == 0 ? s.ToString() : s + ":" + a));
		string Did() { string s = string.Join(",", did); did.Clear(); return s; }
		bool altDown = K(164), tab1 = K(9), tab1up = K(9, false), tab2 = K(9), tab2up = K(9, false), back = K(9, shift: true), typedF = K('F'), typedUp = K('F', false), shiftKey = K(160), go = K(164, false);
		check("switch-keys", !altDown && tab1 && tab1up && tab2 && tab2up && back && typedF && typedUp && !shiftKey && go && !sk.Open && Did() == "Open,Next,Back,Go:164", "");
		bool k1 = K(9), k1u = K(9, false), esc = K(27), escLet = K(27, false), rest = K('A'), altUp = K(165, false), second = K(165, false);
		check("switch-leave", k1 && k1u && esc && escLet && !rest && altUp && !second && Did() == "Open,Leave,Leave:165", "");
		bool r1 = K(9, shift: true), r2 = K(39), r3 = K(37), r4 = K(40), r5 = K(38), r6 = K(192), r7 = K(18, false);
		check("switch-arrows", r1 && r2 && r3 && r4 && r5 && r6 && r7 && Did() == "OpenBack,Next,Back,NextWindow,BackWindow,NextWindow,Go:18", "");
		game = true;
		check("switch-not-ours", !K(9) && !K(9, false) && !K(9, alt: false) && !K(164, false) && Did() == "" && !sk.Open, "a game in front keeps Windows' own");
		game = false;
		check("switch-plain", !K(9, plain: false) && !K(9, alt: false) && !K(18, false) && Did() == "", "");
		List<(nint, string)> z = new List<(nint, string)> { (5, "on top"), (1, "one"), (2, "two"), (9, "never used") };
		check("switch-order", string.Join(",", TaskbarWindow.Ordered(z, new List<nint> { 2, 7, 1, 5 }).Select(w => w.Hwnd)) == "2,1,5,9", "");
		object chrome = new object(), other2 = new object();
		List<SwitchPanel.App> read = SwitchPanel.Read(new (nint, string, object, string, ImageSource?)[] { (1, "Mail", chrome, "Chrome", null), (2, "notes", other2, "Notepad", null), (3, "News", chrome, "Chrome", null) });
		check("switch-apps", read.Count == 2 && read[0].Windows.Count == 2 && read[0].Windows[1].Title == "News" && read[1].Name == "Notepad", "");
		check("switch-setting", new AppSettings().AppCards == null, "");
		List<SwitchPanel.App> Made(int n) => Enumerable.Range(0, n).Select(i =>
		{
			SwitchPanel.App a = new SwitchPanel.App { Name = new[] { "File Explorer", "Google Chrome", "Notepad", "Paint", "Terminal", "Calculator", "Settings" }[i % 7], Icon = AppInventory.LoadIcon(Path.Combine(Environment.SystemDirectory, new[] { @"..\explorer.exe", "charmap.exe", "notepad.exe", "mspaint.exe", "cmd.exe", "calc.exe", "control.exe" }[i % 7])) };
			for (int k = 0; k < (i == 1 ? 3 : 1); k++)
			{
				a.Windows.Add((i * 10 + k, "Window " + k));
			}
			return a;
		}).ToList();
		foreach (int n in new[] { 7, 24 })
		{
			SavePng(Drawn(new Border { Padding = new Thickness(20.0), Child = SwitchPanel.QaCard(Made(n), 1, 1692.0) }, double.NaN, double.NaN, new SolidColorBrush(Color.FromRgb(0x3A, 0x34, 0x30))), Path.Combine(outDir, "switch-" + n + ".png"));
		}

		// ----- the files
		string at = Path.Combine(outDir, "look");
		Directory.CreateDirectory(at);
		string P(string name) => Path.Combine(at, name);
		PngBitmapEncoder png = new PngBitmapEncoder();
		png.Frames.Add(BitmapFrame.Create(new Uri(scene), BitmapCreateOptions.None, BitmapCacheOption.OnLoad));
		using (FileStream o = File.Create(P("Mountains.png")))
		{
			png.Save(o);
		}
		File.WriteAllText(P("notes.txt"), "Γεια σου κόσμε\nSecond line\n" + string.Join("\n", Enumerable.Range(3, 600).Select(i => "Line " + i)));
		Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
		File.WriteAllText(P("tool.cs"), "using System;\n\ninternal static class Program\n{\n\tprivate static void Main()\n\t{\n\t\tConsole.WriteLine(\"Hello\");\n\t}\n}\n");
		File.WriteAllBytes(P("data.bin"), Enumerable.Range(0, 5000).Select(i => (byte)(i * 7)).ToArray());
		File.WriteAllBytes(P("empty.txt"), Array.Empty<byte>());
		File.WriteAllBytes(P("broken.png"), new byte[] { 1, 2, 3, 4 });
		File.WriteAllBytes(P("Report.pdf"), SmallPdf(11));
		File.WriteAllText(P("broken.pdf"), "%PDF-1.4 nothing");
		File.Delete(P("Photos.zip"));
		using (ZipArchive zip = ZipFile.Open(P("Photos.zip"), ZipArchiveMode.Create))
		{
			zip.CreateEntryFromFile(P("notes.txt"), "texts/notes.txt");
			zip.CreateEntryFromFile(P("tool.cs"), "tool.cs");
		}
		QuickLookFile Read(string name) => QuickLookFile.Read(P(name), CancellationToken.None);
		QuickLookFile picture = Read("Mountains.png"), notes = Read("notes.txt"), code = Read("tool.cs"), data = Read("data.bin"), pdf = Read("Report.pdf"), zipped = Read("Photos.zip"), empty = Read("empty.txt"), broken = Read("broken.png"), gone = Read("gone.txt");
		QuickLookFile folder = QuickLookFile.Read(at, CancellationToken.None);
		check("look-picture", picture.Picture is BitmapSource { IsFrozen: true, PixelWidth: <= 1920 } && picture.Facts[0].Contains('\u00d7') && picture.Icon != null, string.Join(", ", picture.Facts));
		check("look-text", notes.Text!.StartsWith("Γεια σου κόσμε\n") && notes.Text.Split('\n').Length == QuickLookFile.TextLines && notes.Note.Length > 0 && !notes.Mono && code.Mono && code.Note.Length == 0 && code.Text!.Contains("    private static void Main()"), notes.Note);
		check("look-other", data.Text == null && data.Picture == null && data.Icon != null && empty.Text == null && broken.Picture == null && broken.Text == null && gone.Note.Length > 0 && gone.Text == null, gone.Note);
		check("look-folder", folder.Kind == "Folder" && folder.Facts[0].Contains("9 files"), folder.Facts[0]);
		check("look-zip", zipped.Text!.Contains("texts/notes.txt") && zipped.Facts[0].StartsWith("2 files"), zipped.Facts[0]);
		check("look-letters", QuickLookFile.Decode(Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("Ωμέγα")).ToArray(), true) == "Ωμέγα" && QuickLookFile.Decode(Encoding.UTF8.GetBytes("Ωμέγα")[..9], false) == "Ωμέγ" && QuickLookFile.Decode(new byte[] { 65, 0, 66 }, true) == null
			&& QuickLookFile.Decode(new byte[] { 0xC1, 0xE2 }, true) is { Length: 2 }, "");
		check("look-size", QuickLookFile.Size(1L) == "1 byte" && QuickLookFile.Size(1536L) == "2 KB" && QuickLookFile.Size(5L << 20) == "5 MB" && QuickLookFile.Size(1500L << 20).StartsWith("1") && QuickLookFile.Size(1500L << 20).EndsWith("GB"), QuickLookFile.Size(1500L << 20));

		// ----- the window
		Rect room = new Rect(0.0, 0.0, 1920.0, 1000.0);
		foreach ((QuickLookFile f, string name) in new[] { (picture, "picture"), (notes, "text"), (code, "code"), (data, "other"), (folder, "folder"), (zipped, "zip"), (pdf, "pdf") })
		{
			QuickLookWindow w = new QuickLookWindow();
			w.Put(f, room);
			if (f.Pdf)
			{
				Task pages = w.PutPages(f, CancellationToken.None);
				for (int i = 0; i < 80 && !pages.IsCompleted; i++)
				{
					Rest(50);
				}
				check("look-pdf", pages.IsCompletedSuccessfully && Below<Image>(w).Count(i => i.Source is BitmapImage { PixelWidth: > 500 }) == QuickLookFile.MostPages && Below<TextBlock>(w).Any(t => t.Text.Contains("8 of 11 pages")), "");
			}
			check("look-window-" + name, w.Width <= room.Width * 0.75 && w.Height <= room.Height * 0.81 && w.Width >= 380.0 && !w.IsVisible, $"{w.Width:0} x {w.Height:0}");
			SavePng(WindowDrawn(w, w.Height), Path.Combine(outDir, "look-" + name + ".png"));
			w.Close();
		}
		QuickLookFile bad = Read("broken.pdf");
		QuickLookWindow lost = new QuickLookWindow();
		lost.Put(bad, room);
		Task tried = lost.PutPages(bad, CancellationToken.None);
		for (int i = 0; i < 60 && !tried.IsCompleted; i++)
		{
			Rest(50);
		}
		check("look-pdf-broken", tried.IsCompletedSuccessfully && Below<TextBlock>(lost).Any(t => t.Text.Contains("cannot be shown")), "");
		lost.Close();

		// ----- the card for the level
		StackPanel cards = new StackPanel { Margin = new Thickness(20.0) };
		foreach ((string name, string kind, int pct, bool muted) in new[] { ("Speakers", "s351", 62, false), ("Headphones", "blackshark", 100, false), ("AirPods Pro", "stems", 0, true), ("Brightness", "sun", 35, false) })
		{
			FrameworkElement card = new LevelCard().QaCard(name, kind == "sun" ? "speakers" : kind, pct, muted);
			card.Margin = new Thickness(0.0, 0.0, 0.0, 12.0);
			cards.Children.Add(card);
		}
		SavePng(Drawn(cards, 330.0, double.NaN, new SolidColorBrush(Color.FromRgb(0x3A, 0x34, 0x30))), Path.Combine(outDir, "level.png"));

		// ----- the sign in the bar goes with the output
		TrayVm tray = new TrayVm { VolumePct = 50 };
		tray.SetTrayPx(20);
		SoundNow.Take("Speakers", "s351");
		ImageSource? speaker = tray.TrayVolumeImage;
		SoundNow.Take("Headphones", "blackshark");
		ImageSource? ears = tray.TrayVolumeImage;
		tray.Muted = true;
		ImageSource? quiet = tray.TrayVolumeImage;
		check("sign-headphones", TraySymbols.Line && ears != null && ears != speaker && quiet != ears && tray.VolumeTip.EndsWith("Headphones"), tray.VolumeTip.Replace("\n", " / "));
		SoundNow.Take("Speakers", "speakers");

		// ----- About This PC, and the menu it opens from
		AboutWindow about = new AboutWindow();
		(string, string)[] facts = AboutWindow.Facts();
		about.Put(new[] { ("Processor", AboutWindow.Short("Intel(R) Core(TM) i7-14700K CPU @ 3.40GHz")), ("Graphics", "GeForce RTX 4070"), ("Memory", "32 GB"), ("Startup disk", "Windows (C:), 412 GB free of 931 GB"), ("Displays", "2560 \u00d7 1440, 165 Hz\n1920 \u00d7 1080, 60 Hz"), ("Windows", "25H2 \u00b7 build 26200") });
		foreach (TextBlock t in Below<TextBlock>(about).Where(t => t.Text == SystemInfo.PcName))
		{
			t.Text = "Studio PC";
		}
		SavePng(WindowDrawn(about), Path.Combine(outDir, "about.png"));
		about.Close();
		check("about", facts.Length == 6 && facts.All(f => f.Item2.Length > 0) && AboutWindow.Short("Intel(R) Core(TM) i7-14700K CPU @ 3.40GHz") == "Intel Core i7-14700K" && AboutWindow.Short("AMD Ryzen 7 7800X3D 8-Core Processor") == "AMD Ryzen 7 7800X3D 8-Core", facts.Count(f => f.Item2.Length > 0) + " of 6 facts read");
		ContextMenu logo = TaskbarWindow.LogoMenu();
		check("logo-menu", string.Join("|", logo.Items.OfType<MenuItem>().Select(m => m.Header)) == "About This PC|System Settings\u2026|Task Manager|Bar and dock settings\u2026|Focus and modes|Sleep|Restart|Shut Down|Lock Screen", string.Join("|", logo.Items.OfType<MenuItem>().Select(m => m.Header)));
	}

	// --mactest <dir> explorer <window>: what is chosen in that Explorer window, and how many things on the desktop. Reads only.
	private static int RunChosen(string outDir, string window)
	{
		List<string> lines = new List<string>();
		foreach ((string name, nint top) in new[] { ("first", nint.Parse(window)), ("window", nint.Parse(window)), ("window", nint.Parse(window)), ("desktop", FindWindowW("Progman", null)) })
		{
			using ManualResetEventSlim done = new ManualResetEventSlim();
			IReadOnlyList<string> got = Array.Empty<string>();
			System.Diagnostics.Stopwatch t = System.Diagnostics.Stopwatch.StartNew();
			DesktopView.Chosen(top, 0, p => { got = p; done.Set(); });
			bool ok = done.Wait(15000);
			lines.Add($"{name}: {(ok ? got.Count + " chosen" : "no answer")} in {t.ElapsedMilliseconds} ms" + (name == "window" ? " " + string.Join("|", got.Select(Path.GetFileName)) : ""));
		}
		File.WriteAllLines(Path.Combine(outDir, "chosen.txt"), lines);
		return 0;
	}

	// --mactest <dir> genie <window>,<icon x>,<icon y>,<scale or genie>: minimizes and restores that one window three times and,
	// for it only, says where it goes.
	private static int RunGenie(string outDir, string what)
	{
		string[] w = what.Split(',');
		nint window = nint.Parse(w[0]);
		System.Drawing.Rectangle icon = new System.Drawing.Rectangle(int.Parse(w[1]) - 22, int.Parse(w[2]) - 22, 44, 44);
		Genie.QaHow = w[3] == "genie" ? Genie.How.Pour : Genie.How.Scale;
		Genie.QaMost = w.Length > 4 ? int.Parse(w[4]) : null;
		SettingsStore.DiagnosticsOverride = new AppSettings { ShellLook = "Premium", DominantMode = true, TaskbarEnabled = true, MenuBar = true };
		List<string> lines = new List<string>();
		int shell = RegisterWindowMessageW("SHELLHOOK");
		System.Windows.Interop.HwndSource ear = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("genie test") { WindowStyle = unchecked((int)0x80000000), Width = 1, Height = 1, PositionX = -5000 });
		ear.AddHook(delegate(nint h, int msg, nint wp, nint lp, ref bool handled)
		{
			if (msg != shell || (int)wp != 5)
			{
				return IntPtr.Zero;
			}
			long t = System.Diagnostics.Stopwatch.GetTimestamp();
			nint answer = Genie.Answer(lp);
			if (answer != IntPtr.Zero)
			{
				handled = true;
				lines.Add($"answered in {System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds:0.00} ms");
			}
			return answer;
		});
		Genie.PlaceOf = x => x == window ? icon : null;
		RegisterShellHookWindow(ear.Handle);
		File.WriteAllText(Path.Combine(outDir, "ready.txt"), "");
		for (int i = 0; i < 36; i++)
		{
			// three times: minimized as by a click on its icon, and brought back
			if (i % 12 == 1)
			{
				if (i < 24)
				{
					lines.Add(Genie.Minimize(window) ? "poured" : "left to Windows");
				}
				else
				{
					// the last time as by a press on its own button
					GetWindowRect(window, out Box at);
					Task<string> looked = Task.Run(() => { try { Genie.Look(at.Right - 122, at.Top + 15); return Genie.QaLook; } catch (Exception ex) { return ex.Message; } });
					Rest(90);
					lines.Add("pressed: " + (looked.IsCompleted ? looked.Result : "still asks"));
				}
				if (Genie.QaHow == Genie.How.Scale || i >= 24)
				{
					ShowWindowAsync(window, 6);
				}
			}
			else if (i % 12 == 8)
			{
				bool out1 = Genie.Restore(window, () => ShowWindowAsync(window, 4));
				lines.Add(out1 ? "poured back" : "left to Windows");
				if (!out1)
				{
					ShowWindowAsync(window, 4);
				}
			}
			Rest(100);
			if (Genie.QaLast.Length > 0)
			{
				lines.Add(Genie.QaLast);
				Genie.QaLast = "";
			}
		}
		ear.Dispose();
		File.WriteAllLines(Path.Combine(outDir, "genie.txt"), lines);
		return 0;
	}

	[System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
	private static extern int RegisterWindowMessageW(string name);

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	private static extern bool RegisterShellHookWindow(nint window);

	private struct Box { public int Left, Top, Right, Bottom; }

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint window, out Box at);

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	private static extern bool ShowWindowAsync(nint window, int how);

	[System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
	private static extern nint FindWindowW(string kind, string? name);

	private static IEnumerable<T> Below<T>(DependencyObject at) where T : DependencyObject
	{
		foreach (object child in LogicalTreeHelper.GetChildren(at))
		{
			if (child is DependencyObject d)
			{
				if (d is T t)
				{
					yield return t;
				}
				foreach (T deeper in Below<T>(d))
				{
					yield return deeper;
				}
			}
		}
	}
}
