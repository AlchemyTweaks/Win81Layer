#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// --appstest <folder> ask: "Ask ..." from the menu to the chat, with a desk made for the test: nothing is opened, and the clipboard
// of the user is neither read nor written.
internal static class AskDiagnostics
{
	private sealed class Desk : IAskDesk
	{
		internal readonly List<string> Opened = new List<string>();

		internal bool App, Busy;

		internal int Longest = AskWho.LinkMost;

		// (the number, and what is on it: words, or files with | between them)
		internal uint Number = 7;

		internal string On = "what I had copied";

		internal bool Secret, Odd;

		internal int Reads;

		public bool HasApp(AskView.Service s) => App && s.App.Length > 0;

		public int Most(bool inApp) => inApp ? AskWho.ShellMost : Longest;

		public void Open(string link, bool inApp) => Opened.Add((inApp ? "app " : "web ") + link);

		public AskKept Keep()
		{
			Reads++;
			List<(uint, byte[])> all = new List<(uint, byte[])>();
			if (!Secret && !Odd && On.Length > 0)
			{
				all.Add((13, Encoding.Unicode.GetBytes(On)));
			}
			return new AskKept(all, Odd, Secret);
		}

		public uint Put(string? words, string[]? files)
		{
			if (Busy)
			{
				return 0;
			}
			On = words ?? string.Join("|", files!);
			return ++Number;
		}

		public bool GiveBack(AskKept kept, uint still)
		{
			if (Number != still || kept.Empty)
			{
				return false;
			}
			On = Encoding.Unicode.GetString(kept.All[0].Bytes);
			Number++;
			return true;
		}

		public uint Now() => Number;
	}

	internal static void Run(AppsDiagnostics.Test t)
	{
		Desk desk = new Desk();
		AskDesk.Qa = desk;
		AppSettings s = SettingsStore.DiagnosticsOverride!;
		try
		{
			Plans(t);
			Menus(t, s);
			Windows_(t, desk, s);
			Rest(t, desk, s);
			Pictures(t, desk);
		}
		finally
		{
			AskDesk.Qa = null;
			(s.AskWho, s.AskInApp) = ("", true);
		}
	}

	private static AskPlan Plan(string who, string question, string words, bool app = false, int most = AskWho.LinkMost, params string[] files) => AskPlan.Make(AskWho.Of(who)!, app, question, words, files, most);

	private static void Plans(AppsDiagnostics.Test t)
	{
		string[] none = Array.Empty<string>();
		t.Check("five assistants, and nobody at first", AskWho.All.Length == 5 && new AppSettings().AskWho == "" && AskWho.Of("") == null && AskWho.Of("somebody") == null);
		AskPlan p = Plan("chatgpt", "", "two words & more");
		t.Check("ChatGPT: words in the address", p.Link == "https://chatgpt.com/?q=two%20words%20%26%20more" && !p.Waits, p.Link);
		p = Plan("chatgpt", "What is this?", "text");
		t.Check("the question stands before the words", p.Link.EndsWith("?q=What%20is%20this%3F%0A%0Atext", StringComparison.Ordinal), p.Link);
		p = Plan("claude", "What is this?", "text");
		t.Check("Claude in the browser: words wait on the clipboard, and stay out of its history", p.Link == "https://claude.ai/new" && p.Words == "What is this?\r\n\r\ntext", p.Link);
		p = Plan("claude", "What is this?", "text", app: true);
		t.Check("Claude's own program: filled in", p.Link == "claude://claude.ai/new?q=What%20is%20this%3F%0A%0Atext" && p.InApp && !p.Waits, p.Link);
		foreach (string id in new[] { "gemini", "copilot" })
		{
			p = Plan(id, "", "text");
			t.Check(id + ": the clipboard", p.Link == AskWho.Of(id)!.Home && p.Words == "text", p.Link);
		}
		t.Check("no own program: the browser", !Plan("chatgpt", "", "a", app: true).InApp);
		string at = new string('a', AskWho.WordsMost), over = at + "a";
		t.Check("1,500 characters go with the address, one more does not", !Plan("chatgpt", "", at).Waits && Plan("chatgpt", "", over) is { Waits: true, Link: "https://chatgpt.com/" } && Plan("claude", "", over, app: true) is { Waits: true, Link: "claude://claude.ai/new" });
		string greek = string.Concat(Enumerable.Repeat("\u03ba\u03b1\u03bb\u03b7\u03bc\u03ad\u03c1\u03b1 ", 40));
		t.Check("Greek letters are six times as long in an address", !Plan("chatgpt", "", greek).Waits && Plan("chatgpt", "", greek, most: AskWho.ShellMost).Waits && Plan("claude", "", greek, app: true, most: AskWho.ShellMost).Waits, Uri.EscapeDataString(greek).Length + " for " + greek.Length);
		t.Check("an address never gets longer than it may", new[] { "claude", "chatgpt", "gemini", "perplexity", "copilot" }.All(id => new[] { 10, 400, 1499, 20000 }.All(n => Plan(id, "why?", new string('\u03c9', n)).Link.Length <= AskWho.LinkMost)));
		p = Plan("chatgpt", "", "a\nb");
		t.Check("line ends", Plan("gemini", "", "a\nb\r\nc").Words == "a\r\nb\r\nc" && p.Link.Contains("a%0Ab"));
		t.Check("nothing at all: a new chat", Plan("claude", "", " ") is { Waits: false, Link: "https://claude.ai/new" } n && n.Says == "Opens a new chat.");

		string[] two = { @"C:\A\one.pdf", @"C:\A\two.png" };
		p = Plan("claude", "Compare", "", false, AskWho.LinkMost, two);
		t.Check("files: on the clipboard, the question in the address", p.Files!.Length == 2 && p.Link == "https://claude.ai/new?q=Compare" && p.Later == null && p.Says.Contains("your question"), p.Link);
		p = Plan("gemini", "Compare", "", false, AskWho.LinkMost, two);
		t.Check("files where no question goes along: it is copied after them", p.Link == "https://gemini.google.com/app" && p.Later == "Compare");
		p = Plan("perplexity", "Compare", "", false, AskWho.LinkMost, two);
		t.Check("Perplexity answers at once: never before the files are there", p.Link == "https://www.perplexity.ai/" && p.Later == "Compare" && Plan("perplexity", "", "x").Says.Contains("at once"));
		t.Check("files without a question", Plan("claude", "", "", true, AskWho.ShellMost, two) is { Link: "claude://claude.ai/new", Later: null, Files.Length: 2 });
		t.Check("what it says is true: words in an address are not called kept", !Plan("chatgpt", "", "x").Says.Contains("nothing leaves") && Plan("gemini", "", "x").Says.Contains("nothing leaves"));
		t.Check("the program did not open: the same in the browser", AskPlan.Web("claude://claude.ai/new?q=a") == "https://claude.ai/new?q=a");
		t.Check("what can be asked about", new[] { @"C:\a.txt", @"C:\b.PDF", @"C:\c.cs", @"C:\Makefile", @"C:\d.jpg" }.All(AskWho.Fits) && !new[] { @"C:\a.lnk", @"C:\b.EXE", @"C:\c.iso", "", "::{645FF040}", "shell:RecycleBinFolder" }.Any(AskWho.Fits));
		t.Check("the beginning of a long text", AskAssistant.Beginning("  a \r\n\r\n\tb  ") == "a b" && AskAssistant.Beginning(new string('x', 1000000)).Length == 401 && AskAssistant.Beginning("") == "");
	}

	private static MenuItem[] Rows(ItemsControl m) => m.Items.OfType<MenuItem>().Where(r => r.Visibility == Visibility.Visible).ToArray();

	private static int Asks(ItemsControl m) => Rows(m).Count(r => r.Header is string h && h.StartsWith("Ask ", StringComparison.Ordinal));

	private static void Menus(AppsDiagnostics.Test t, AppSettings s)
	{
		const string text = @"C:\Folder\text.txt";
		ContextMenu Build(string path, bool dir = false) => FileContextMenu.Build(path, dir);
		s.AskWho = "";
		t.Check("nobody is chosen: no row", Asks(Build(text)) == 0 && AskMenu.Words(() => "x") == null && AskMenu.Files(new[] { text }) == null);
		s.AskWho = "claude";
		ContextMenu m = Build(text);
		t.Check("one row, without more below it", Asks(m) == 1 && Rows(m).Single(r => r.Header as string == "Ask Claude") is { HasItems: false, Icon: AskSign });
		s.AskWho = "chatgpt";
		t.Check("another is chosen: the same menu follows", Rows(Build(text)).Count(r => r.Header as string == "Ask ChatGPT") == 1);
		t.Check("not on folders, programs and shortcuts", Asks(Build(@"C:\Folder", true)) == 0 && Asks(Build(@"C:\Folder\a.exe")) == 0 && Asks(Build(@"C:\Folder\a.lnk")) == 0 && Asks(Build(@"C:\Folder\a.iso")) == 0);
		ContextMenu many = FileContextMenu.Build(new DesktopPick(text, false, new[] { text, @"C:\Folder\b.png", @"C:\Folder\c.exe" }), null);
		ContextMenu programs = FileContextMenu.Build(new DesktopPick(@"C:\a.exe", false, new[] { @"C:\a.exe", @"C:\b.lnk" }), null);
		t.Check("several at once", Asks(many) == 1 && Asks(programs) == 0);
		s.AskWho = "";
		t.Check("nobody again: gone", Asks(Build(text)) == 0);
		// our notepad: only with words picked
		NotesWindow notes = t.Show(NotesWindow.ForTest(StyleKind.Mac, false, restore: false));
		s.AskWho = "claude";
		try
		{
			ContextMenu page = notes.QaMenus()[4];
			t.Check("notepad: nothing is picked, no row", Asks(page) == 0 && Rows(page).Any(r => r.Header as string == "Select all"));
			if (PcSettingsWindow.Descendants<NotesEditor>(notes).FirstOrDefault() is { } editor)
			{
				editor.Text = "Some words to ask about";
				editor.Select(5, 5);
				page = notes.QaMenus()[4];
				t.Check("notepad: words are picked", Asks(page) == 1);
				editor.Text = "";
			}
			else
			{
				t.Check("notepad: words are picked", false, "no editor found");
			}
		}
		finally
		{
			notes.Close();
			s.AskWho = "";
		}
	}

	// Nothing of a test may ever be on a screen of the user, and a card places itself.
	private static void Away(AppsDiagnostics.Test t)
	{
		System.Drawing.Rectangle all = System.Windows.Forms.SystemInformation.VirtualScreen;
		t.Check("every window of this test is off the screen", Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible).All(w => w.Left + w.ActualWidth < Math.Min(all.Left, -3000) && w.Top + w.ActualHeight < Math.Min(all.Top, -3000)), string.Join(", ", Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible).Select(w => $"{w.GetType().Name} {w.Left:0},{w.Top:0}")));
	}

	private static AskAssistant Ask(AppsDiagnostics.Test t, string who, string words, params string[] files) => t.Show(new AskAssistant(AskWho.Of(who)!, words, files, StyleKind.Mac, false));

	private static void Windows_(AppsDiagnostics.Test t, Desk desk, AppSettings s)
	{
		AskAssistant w = Ask(t, "chatgpt", "some words");
		w.QaType("Why?");
		t.Check("it says what will happen", w.QaSays == "Opens ChatGPT in the browser with this in it.", w.QaSays);
		t.Check("nothing happens before Enter", desk.Opened.Count == 0 && desk.Reads == 0);
		w.QaKey(Key.Escape);
		t.Check("Esc: nothing at all", w.IsOver && desk.Opened.Count == 0 && desk.On == "what I had copied");
		w = Ask(t, "chatgpt", "some words");
		w.QaKey(Key.Enter);
		t.Check("Enter: the chat, and the clipboard is left alone", t.Until(() => w.IsOver) && desk.Opened.Single() == "web https://chatgpt.com/?q=some%20words" && desk.Reads == 0 && AskCard.Shown == null, string.Join(" ", desk.Opened));

		desk.Opened.Clear();
		w = Ask(t, "gemini", "some words");
		w.QaGo();
		t.Check("words on the clipboard, and the card", t.Until(() => AskCard.Shown != null) && desk.On == "some words" && desk.Opened.Single() == "web https://gemini.google.com/app" && AskCard.Shown!.QaText == "Press Ctrl+V in the chat|Done brings back what you had copied before.|Done", AskCard.Shown?.QaText ?? "");
		t.Check("the card does not take the keyboard", AskCard.Shown is { IsActive: false, ShowActivated: false });
		Away(t);
		t.Check("its place: lower right, above the bar", AskCard.Place(new System.Drawing.Rectangle(0, 0, 1920, 1040), 1.0, 372.0, 130.0) == (1532.0, 894.0) && AskCard.Place(new System.Drawing.Rectangle(1920, 0, 3840, 2080), 2.0, 372.0, 130.0) == (2492.0, 894.0));
		AskCard.Shown!.QaPress("Done");
		t.Check("Done: what was copied before is back", t.Until(() => desk.On == "what I had copied") && AskCard.Shown == null && !AskWait.QaWaits);

		w = Ask(t, "gemini", "first");
		w.QaGo();
		t.Until(() => AskCard.Shown != null);
		AskCard one = AskCard.Shown!;
		w = Ask(t, "gemini", "second");
		w.QaGo();
		t.Check("a second one before the first was pasted: one card", t.Until(() => AskCard.Shown != null && AskCard.Shown != one) && desk.On == "second");
		AskCard.Shown!.QaTimeOver();
		t.Check("... and what was there at the very beginning comes back, also by itself", t.Until(() => desk.On == "what I had copied"), desk.On);

		w = Ask(t, "gemini", "words");
		w.QaGo();
		t.Until(() => AskCard.Shown != null);
		(desk.On, desk.Number) = ("something newer", desk.Number + 1);
		AskWait.Copied();
		t.Rest(60);
		t.Check("something else was copied: that stays, the card goes", AskCard.Shown == null && desk.On == "something newer" && !AskWait.QaWaits);

		desk.Opened.Clear();
		w = Ask(t, "gemini", "", @"C:\A\one.pdf", @"C:\A\two.png");
		w.QaType("Compare them");
		w.QaGo();
		t.Check("files, and the question after them", t.Until(() => AskCard.Shown != null) && desk.On == @"C:\A\one.pdf|C:\A\two.png" && AskCard.Shown!.QaText.Contains("2 files wait") && AskCard.Shown.QaText.Contains("Copy the question"), AskCard.Shown?.QaText ?? "");
		AskCard.Shown!.QaPress("Copy the question");
		t.Check("the question is there now", t.Until(() => desk.On == "Compare them" && AskCard.Shown!.QaText.StartsWith("Now press", StringComparison.Ordinal)) && !AskCard.Shown!.QaText.Contains("Copy the question"), AskCard.Shown!.QaText);
		AskCard.Shown!.QaPress("Done");
		t.Check("and the clipboard is as it was", t.Until(() => desk.On == "something newer"), desk.On);

		desk.Secret = true;
		w = Ask(t, "gemini", "words");
		w.QaGo();
		t.Check("a copied password is not kept, and that is said", t.Until(() => AskCard.Shown != null) && AskCard.Shown!.QaText.Contains("private"), AskCard.Shown?.QaText ?? "");
		AskCard.Shown!.End();
		(desk.Secret, desk.Odd) = (false, true);
		w = Ask(t, "gemini", "words");
		w.QaGo();
		t.Check("something that cannot be kept: said too", t.Until(() => AskCard.Shown != null) && AskCard.Shown!.QaText.Contains("could not be kept"), AskCard.Shown?.QaText ?? "");
		AskCard.Shown!.End();
		(desk.Odd, desk.Busy, desk.On) = (false, true, "mine");
		desk.Opened.Clear();
		w = Ask(t, "gemini", "words");
		w.QaGo();
		t.Check("another program holds the clipboard: nothing opens, the window stays and says it", t.Until(() => w.QaCard.Length > 0) && !w.IsOver && desk.Opened.Count == 0 && desk.On == "mine", w.QaCard);
		w.Close();
		desk.Busy = false;

		// the assistant's own program
		(desk.App, s.AskInApp) = (true, true);
		t.Check("its own program, where it is installed and wanted", AskSend.InApp(AskWho.Of("claude")!) && !AskSend.InApp(AskWho.Of("chatgpt")!));
		w = Ask(t, "claude", "words");
		desk.Opened.Clear();
		w.QaGo();
		t.Check("Claude's own program", desk.Opened.Single() == "app claude://claude.ai/new?q=words", string.Join(" ", desk.Opened));
		s.AskInApp = false;
		t.Check("not wanted: the browser", !AskSend.InApp(AskWho.Of("claude")!));
		(desk.App, s.AskInApp) = (false, true);
		t.Check("in a test the real desk does nothing", AskDesk.Real.Put("x", null) == 0 && AskDesk.Real.Keep() is { Empty: true } && !AskDesk.Real.GiveBack(new AskKept(new List<(uint, byte[])> { (13, new byte[2]) }, false, false), AskDesk.Real.Now()));
	}

	// The windows do nothing by themselves, and open at once.
	private static void Rest(AppsDiagnostics.Test t, Desk desk, AppSettings s)
	{
		Ask(t, "claude", "warm").Close();
		System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
		AskAssistant w = new AskAssistant(AskWho.Of("claude")!, new string('a', 2000000), Array.Empty<string>(), StyleKind.Mac, false);
		double made = sw.Elapsed.TotalMilliseconds;
		t.Show(w);
		t.Check("made with two million characters", made < 120.0, $"{made:0} ms");
		(double n, string what) = QuietCount.During(1800, 1000);
		t.Check("quiet window", n < 40.0, $"{n:0} a second: {what}");
		w.Close();
		w = Ask(t, "gemini", "words");
		w.QaGo();
		t.Until(() => AskCard.Shown != null);
		AskCard card = AskCard.Shown!;
		Away(t);
		(n, what) = QuietCount.During(1500, 1000);
		t.Check("quiet card", n < 5.0, $"{n:0} a second: {what}");
		card.End();
		(n, what) = QuietCount.During(300, 500);
		t.Check("quiet after it", n < 40.0, $"{n:0} a second: {what}");
		// the rows in PC settings
		PcSettingsWindow hub = new PcSettingsWindow(null!) { Left = -6000.0, Top = -6000.0, ShowActivated = false, ShowInTaskbar = false, Width = 980.0, Height = 760.0 };
		hub.Show();
		try
		{
			hub.Navigate("programs", "programs.ask", push: false);
			t.Rest(150);
			ComboBox? pick = PcSettingsWindow.Descendants<ComboBox>(hub.QaPageElement!).FirstOrDefault(c => System.Windows.Automation.AutomationProperties.GetName(c).StartsWith("Ask about", StringComparison.Ordinal));
			bool had = pick != null;
			if (had)
			{
				pick!.SelectedIndex = 1;
				t.Rest(60);
			}
			t.Check("PC settings: one choice", had && s.AskWho == "claude", s.AskWho);
			bool App() => hub.QaRowElement("programs.askapp") != null;
			bool without = App();
			desk.App = true;
			hub.RefreshIfShowing("programs");
			t.Check("... and its own program, only where it is installed", !without && App());
			desk.App = false;
			t.Check("search leads to both pages", new[] { ("assistant", "programs.ask"), ("defender", "privacy.defender") }.All(q => hub.Rank(q.Item1).Any(r => r.RowId == q.Item2 && hub.QaRowElement(q.Item2) != null | q.Item2 != "programs.ask")) && hub.Rank("defender").All(r => r.RowId is not "defender.all"));
			s.AskWho = "";
		}
		finally
		{
			hub.Close();
		}
	}

	// All of them on one sheet: a test on this PC writes as few files as it can.
	internal static void Sheet(AppsDiagnostics.Test t, string name, double wide, params Func<StyleKind, bool, Window>[] make)
	{
		List<(BitmapSource Shot, int X, int Y)> all = new List<(BitmapSource, int, int)>();
		int y = 16, right = 0;
		foreach (Func<StyleKind, bool, Window> m in make)
		{
			foreach (bool dark in new[] { true, false })
			{
				ShellTheme.ForceForTest(dark);
				int x = 16, high = 0;
				foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 })
				{
					WindowGlass.Qa = kind == StyleKind.Mac;
					ShellStyle.ForTest = FilesLook.ForTest = kind;
					try
					{
						Window w = t.Show(m(kind, kind != StyleKind.Windows81));
						t.Rest(60);
						BitmapSource b = t.Shot(w);
						w.Close();
						all.Add((b, x, y));
						x += b.PixelWidth + 16;
						high = Math.Max(high, b.PixelHeight);
					}
					finally
					{
						(WindowGlass.Qa, ShellStyle.ForTest, FilesLook.ForTest) = (false, null, null);
					}
				}
				right = Math.Max(right, x);
				y += high + 16;
			}
		}
		ShellTheme.ForceForTest(true);
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80)), null, new Rect(0.0, 0.0, right, y));
			foreach ((BitmapSource b, int x, int top) in all)
			{
				dc.DrawImage(b, new Rect(x, top, b.PixelWidth, b.PixelHeight));
			}
		}
		RenderTargetBitmap r = new RenderTargetBitmap(right, y, 96.0, 96.0, PixelFormats.Pbgra32);
		r.Render(v);
		r.Freeze();
		t.Save(r, name);
	}

	private static void Pictures(AppsDiagnostics.Test t, Desk desk)
	{
		const string text = "The quarterly plan names three goals: a faster start of the program, fewer questions during the installation, and one place for everything that can be put back. Each of them has an owner and a date, and the second one depends on the first. What is missing is the order in which they are announced, and to whom, because the people who use it every day should not hear of it last.";
		string[] files = { @"C:\Work\Quarterly plan, second draft.docx", @"C:\Work\Budget.xlsx", @"C:\Work\Front page.png", @"C:\Work\Program.cs", @"C:\Work\e.txt", @"C:\Work\f.txt", @"C:\Work\g.txt" };
		Sheet(t, "windows", 0.0,
			(k, g) => new AskAssistant(AskWho.Of("claude")!, text, Array.Empty<string>(), k, g),
			(k, g) => { AskAssistant w = new AskAssistant(AskWho.Of("chatgpt")!, "", files, k, g); w.QaType("Do the numbers fit the plan?"); return w; });
		AskKept kept = new AskKept(new List<(uint, byte[])> { (13, new byte[2]) }, false, false);
		Sheet(t, "cards", 0.0,
			(k, g) => AskWait.Begin(AskPlan.Make(AskWho.Of("gemini")!, false, "Compare them", "", files.Take(3).ToArray(), AskWho.LinkMost), kept, 1, k, g, show: false),
			(k, g) => AskWait.Begin(AskPlan.Make(AskWho.Of("perplexity")!, false, "", text, Array.Empty<string>(), 0), kept, 1, k, g, show: false),
			(k, g) => DefendMenu.Card(true, new[] { @"D:\Projects\Alchemy" }, k, g));
	}
}
