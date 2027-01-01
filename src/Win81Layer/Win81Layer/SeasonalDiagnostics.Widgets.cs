#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Rectangle = System.Drawing.Rectangle;

namespace Win81Layer;

// --widgettest <dir>: the cards of the desktop, in pictures and checks. Read-only, nothing shows on the screen.
internal static partial class SeasonalDiagnostics
{
	internal static void BeginWidgets(Application app, string[] args)
	{
		string outDir = args[Array.IndexOf(args, "--widgettest") + 1];
		app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action)delegate
		{
			int code = 2;
			try
			{
				Directory.CreateDirectory(outDir);
				code = RunWidgets(outDir);
			}
			catch (Exception ex)
			{
				File.WriteAllText(Path.Combine(outDir, "widget-error.txt"), ex.ToString());
			}
			finally
			{
				app.Shutdown(code);
			}
		});
	}

	private static int RunWidgets(string outDir)
	{
		List<string> lines = new List<string>();
		int bad = 0;
		void Check(string name, bool ok, string note = "")
		{
			bad += ok ? 0 : 1;
			lines.Add((ok ? "PASS " : "FAIL ") + name + (note.Length > 0 ? "  " + note : ""));
			File.WriteAllLines(Path.Combine(outDir, "widget-checks.txt"), lines);
		}

		SettingsStore.DiagnosticsOverride = RestSettings(SettingsStore.Load());
		ShellTheme.ForceForTest(true);
		DarkRest.Sync();

		// the file
		WidgetBook book = new WidgetBook { Locked = true };
		book.Items.Add(new WidgetItem { Kind = "notes", Size = "M", X = 40.0, Y = 60.0, Set = { ["text"] = "γάλα\n\"a\"" } });
		book.Items.Add(new WidgetItem { Kind = "nothing-like-this" });
		book.Items.Add(new WidgetItem { Kind = "clock", Size = "HUGE" });
		WidgetBook? back = Widgets.Read(Widgets.Write(book));
		Check("file-round-trip", back is { Locked: true, Items.Count: 2 } && back.Items[0].Get("text") == "γάλα\n\"a\"" && back.Items[1].Size == "S");
		Check("file-broken", Widgets.Read("{ \"Items\": [") == null && Widgets.Read("") == null && Widgets.Read("{\"Items\":null}") == null);

		// places
		Rect area = new Rect(16.0, 16.0, 1888.0, 984.0);
		List<Rect> taken = new List<Rect>();
		foreach (string size in new[] { "S", "S", "M", "L", "S", "M", "L", "S", "S", "M" })
		{
			(double w, double h) = Widgets.SizeOf(size);
			(double X, double Y)? p = Widgets.First(area, w, h, taken);
			if (p == null)
			{
				Check("place-" + size, false, "no place");
				continue;
			}
			taken.Add(new Rect(p.Value.X, p.Value.Y, w, h));
		}
		bool apart = true, inside = taken.All(r => area.Contains(r));
		for (int i = 0; i < taken.Count; i++)
		{
			for (int k = i + 1; k < taken.Count; k++)
			{
				Rect grown = Rect.Inflate(taken[i], Widgets.Gap - 1.0, Widgets.Gap - 1.0);
				apart &= !grown.IntersectsWith(taken[k]);
			}
		}
		Check("places-apart", apart && inside, string.Join(" ", taken.Select(r => $"{r.X:0},{r.Y:0}")));
		Check("places-two-in-a-row", taken[0].Y == taken[1].Y && taken[1].X - taken[0].X == 2.0 * Widgets.Unit && taken[1].Right == area.Right);
		(double nx, double ny) = Widgets.Nearest(area, 164.0, 164.0, taken[0].X + 5.0, taken[0].Y + 3.0, taken);
		Check("drop-on-another", taken.All(r => !r.IntersectsWith(new Rect(nx, ny, 164.0, 164.0))), $"{nx:0},{ny:0}");
		(double fx, double fy) = Widgets.Nearest(area, 340.0, 340.0, -900.0, 5000.0, new List<Rect>());
		Check("drop-outside", area.Contains(new Rect(fx, fy, 340.0, 340.0)) && fx < 80.0 && fy > 600.0, $"{fx:0},{fy:0}");
		Rect screenArea = new Rect(16.0, 16.0, 1888.0, 984.0), other = new Rect(790.0, 896.0, 340.0, 52.0);
		(double X, double Y) mid = Widgets.Nearest(screenArea, 340.0, 52.0, 772.0, 900.0, new List<Rect>()), both = Widgets.Nearest(screenArea, 340.0, 52.0, 800.0, 470.0, new List<Rect>()), beside = Widgets.Nearest(screenArea, 340.0, 164.0, 1560.0, 414.0, new List<Rect>()), full = Widgets.Nearest(screenArea, 340.0, 52.0, 790.0, 896.0, new List<Rect> { other });
		Check("drop-in-the-middle", mid == (790.0, 896.0) && both == (790.0, 482.0) && beside == (1564.0, 412.0) && !other.IntersectsWith(new Rect(full.X, full.Y, 340.0, 52.0)), $"{mid} {both} {beside} {full}");
		Check("full-screen-no-place", Widgets.First(area, 340.0, 340.0, new List<Rect> { area }) == null);

		// months
		DateTime feb = new DateTime(2027, 2, 1), aug = new DateTime(2026, 8, 1);
		Check("month-weeks", WidgetMonth.Weeks(feb, DayOfWeek.Monday) == 4 && WidgetMonth.Weeks(aug, DayOfWeek.Monday) == 6 && WidgetMonth.FirstShown(aug, DayOfWeek.Monday) == new DateTime(2026, 7, 27) && WidgetMonth.FirstShown(aug, DayOfWeek.Sunday) == new DateTime(2026, 7, 26));

		// what comes from outside: read as it is, and nothing of it is ever run
		WidgetLines hub = GitHubView.Parse("""{"data":{"asked":{"issueCount":12,"nodes":[{"title":"A \"quoted\" one","url":"https://github.com/a/b/pull/7","number":7,"updatedAt":"2026-12-27T10:00:00Z","repository":{"name":"b"}},{}]},"mine":{"issueCount":0,"nodes":[]},"given":{"issueCount":1,"nodes":[{"title":"Two","url":"https://github.com/a/c/issues/2","number":2,"updatedAt":"2026-12-26T10:00:00Z","repository":{"name":"c"}}]}}}""");
		Check("github-lines", hub.Count == 13 && hub.Lines.Length == 2 && hub.Lines[0].Under == "Your review · b #7" && hub.Lines[1].Link == "https://github.com/a/c/issues/2");
		Check("github-none", GitHubView.Parse("""{"data":{"asked":{"issueCount":0,"nodes":[]},"mine":null,"given":{"issueCount":0,"nodes":[]}}}""") is { Lines.Length: 0, Says: not null });
		WidgetLines linear = LinearView.Parse("""{"data":{"viewer":{"assignedIssues":{"nodes":[{"identifier":"A-1","title":"Later","url":"https://linear.app/x/issue/A-1","priority":0,"updatedAt":"2026-12-27T10:00:00Z","state":{"name":"Todo","type":"unstarted","color":"#e2e2e2"}},{"identifier":"A-2","title":"Soon","url":"https://linear.app/x/issue/A-2","priority":1,"updatedAt":"2026-12-27T10:00:00Z","state":{"name":"Todo","type":"unstarted","color":"#e2e2e2"}},{"identifier":"A-3","title":"Now","url":"https://linear.app/x/issue/A-3","priority":3,"updatedAt":"2026-12-27T10:00:00Z","state":{"name":"In Progress","type":"started","color":"#f2c94c"}}]}}}}""");
		Check("linear-order", string.Join(" ", linear.Lines.Select(l => l.Title)) == "Now Soon Later" && linear.Lines[1].Under == "A-2 · Todo · Urgent");
		WidgetNotes.Note? note = WidgetNotes.Read("Chrome", "<toast launch=\"x\"><visual><binding template=\"ToastGeneric\"><text>Maria</text><text>Lunch &amp; a\n walk?</text><text placement=\"attribution\">app.slack.com</text></binding></visual></toast>\0", DateTime.Now);
		Check("notification-texts", note is { Title: "Maria", Text: "Lunch & a walk?", From: "app.slack.com" } && WidgetNotes.Read("x", "<toast><visual/></toast>", DateTime.Now) == null && WidgetNotes.Read("x", "<toast", DateTime.Now) == null);
		Check("app-names", WidgetNotes.Plain("com.squirrel.slack.slack") == "Slack" && WidgetNotes.Plain("Vendor.Mail_8wekyb3d8bbwe!App") == "Mail" && WidgetNotes.Plain("Chrome") == "Chrome");
		// Slack without a message: the card says why, and what to do
		DateTime then = new DateTime(2026, 12, 27, 18, 30, 0);
		Check("slack-window", WidgetPulse.Heard("general (Channel) - Acme - 3 new items - Slack") == (3, "Acme") && WidgetPulse.Heard("Maria (DM) - Acme - Slack") == (0, "Acme") && WidgetPulse.Heard("Slack") == (0, "") && WidgetPulse.Heard("a - b - Notepad") == (0, ""));
		WidgetPulse closed = new WidgetPulse("x!Slack", false, "", false, new DateTime(2026, 12, 24, 11, 48, 0)), idle = closed with { Runs = true, Window = "general (Channel) - Acme - Slack", Last = then.AddHours(-2.0) };
		WidgetPulse[] pulses = { closed, idle, idle with { Window = "general (Channel) - Acme - 3 new items - Slack" }, closed with { Quiet = true }, new WidgetPulse(null, false, "", false, null) };
		WidgetLines[] told = pulses.Select(p => p.Say(then)).ToArray();
		Check("slack-says", told[0] is { Says: "Slack is closed", Link: "app:x!Slack", Button: "Open Slack" } && told[0].More.EndsWith("came on 24 December.", StringComparison.Ordinal) && told[1].Says == "You are all caught up" && told[1].More.EndsWith("Acme show here. The last one came today at 16:30.", StringComparison.Ordinal)
			&& told[2] is { Says: "3 new items", More: "in Acme" } && told[3].Link == "ms-settings:notifications" && told[4].Link == "https://app.slack.com/client", string.Join(" | ", told.Select(t => t.Says + ": " + t.More)));
		WidgetNotes.Note first = new WidgetNotes.Note("s", "Maria", "1", "", then), second = first with { Text = "2", When = then.AddMinutes(1.0) };
		Check("slack-read-messages-stay", NewsView.Keep(new[] { first }).Length == 0 && NewsView.Keep(new[] { second }).SequenceEqual(new[] { first }) && NewsView.Keep(Array.Empty<WidgetNotes.Note>()).SequenceEqual(new[] { second, first }));
		(double mx, double my) = MapView.Pixel(0.0, 0.0, 1);
		(double ax, double ay) = MapView.Pixel(37.9838, 23.7275, 12);   // (Athens lies in tile 2317, 1580 of step 12)
		Check("map-place", mx == 256.0 && Math.Abs(my - 256.0) < 0.001 && (int)(ax / 256.0) == 2317 && (int)(ay / 256.0) == 1580, $"{ax / 256.0:0.00} {ay / 256.0:0.00}");
		Check("map-found", MapView.Found("""[{"lat":"37.97","lon":"23.72","name":"Acropolis","place_rank":30}]""", "acropolis") is { Name: "Acropolis", Zoom: 15 } && MapView.Found("[]", "x") == null);
		byte[] night = { 255, 255, 255, 0, 221, 211, 170, 0 };   // white, and the blue of the sea there
		MapView.Darken(night);
		Check("map-at-night", night[0] < 40 && night[2] < 40 && night[4] > night[6] + 8 && night[4] < 130, string.Join(",", night));

		// the search card: words are looked for, addresses are opened, and nothing but a web address ever leaves it
		Check("search-words", SearchView.Target("  καφές & τσάι ", 0) == "https://www.google.com/search?q=%CE%BA%CE%B1%CF%86%CE%AD%CF%82%20%26%20%CF%84%CF%83%CE%AC%CE%B9" && SearchView.Target("a\" --x=1", 1) == "https://www.bing.com/search?q=a%22%20--x%3D1" && SearchView.Target("  ", 0) == null);
		string[] sites = { "github.com", "www.google.gr/maps", "https://a.b/c d".Replace(" ", "%20"), "localhost:3000/x", "παράδειγμα.ελ" }, words = { "node.js", "readme.txt", "3.14", "file:///c:/x.exe", "javascript:alert(1)", "C:\\Windows\\notepad.exe", "e.g.", "--incognito", "a.b c.com", "shell:startup" };
		string[] gone = sites.Where(t => SearchView.Target(t, 0)!.Contains("google.com/search")).Concat(words.Where(t => !SearchView.Target(t, 0)!.StartsWith("https://www.google.com/search?q=", StringComparison.Ordinal))).ToArray();
		Check("search-addresses", gone.Length == 0 && SearchView.Target("github.com", 0) == "https://github.com/", string.Join(" | ", gone));
		Check("search-places", SearchView.Place("maps", "Πάτρα", 0).StartsWith("https://www.google.com/maps/search/?api=1&query=%CE", StringComparison.Ordinal) && SearchView.Place("images", "", 2) == "https://duckduckgo.com/" && SearchView.Place("youtube", "x y", 0).EndsWith("=x%20y", StringComparison.Ordinal));
		Check("browser-command", Browsers.Split("\"C:\\a b\\c.exe\" \"D:\\x\"") == ("C:\\a b\\c.exe", "\"D:\\x\"") && Browsers.Split("C:\\p q\\ie.exe") == ("C:\\p q\\ie.exe", "") && Browsers.Split(null) == ("", "") && Browsers.Short("Google Chrome") == "Chrome");
		Check("browsers", Browsers.All().Length > 0 && Browsers.All().All(b => File.Exists(b.Exe)), string.Join(", ", Browsers.All().Select(b => b.Name)) + "; Windows uses " + (Browsers.Default()?.Name ?? "another"));

		// pictures: every card in every size over a landscape, dark and light
		string scene = Path.Combine(outDir, "scene.png");
		SavePng(Scene(window: false), scene);
		TaskbarTheme.DiagnosticsWallpaperPath = scene;
		Rectangle screen = new Rectangle(0, 0, 1920, 1080);
		List<string> wrong = new List<string>();
		foreach (WidgetTone tone in new[] { WidgetTone.Dark, WidgetTone.Light })
		{
			Stopwatch sw = Stopwatch.StartNew();
			BitmapSource? glass = GlassBack.ForDesktop(screen, tone.Body, GlassBack.GlassId, scene);
			double glassMs = sw.Elapsed.TotalMilliseconds;
			Check("glass-" + (tone.IsDark ? "dark" : "light"), glass is { PixelWidth: 240, PixelHeight: 135, IsFrozen: true }, $"{glassMs:0} ms, {glass?.PixelWidth}x{glass?.PixelHeight}");
			foreach ((string part, string[] kinds) in new[] { ("a", new[] { "clock", "calendar", "weather" }), ("b", new[] { "music", "apps", "system" }), ("c", new[] { "drives", "notes", "photo" }), ("d", new[] { "github", "linear", "slack" }), ("e", new[] { "news", "map", "search" }), ("f", new[] { "slack", "slack", "slack" }), ("g", new[] { "slack", "slack" }), ("h", new[] { "claude", "drive", "sites" }), ("i", new[] { "focus", "world", "countdown" }), ("j", new[] { "battery", "chatgpt" }) })
			{
				Canvas desk = new Canvas { Width = 1920.0, Height = 1080.0, Background = new ImageBrush(LoadPng(scene)) };
				double left = 60.0;
				int turn = part == "g" ? 3 : 0;
				foreach (string kind in kinds)
				{
					WidgetPulse.Qa = part is "f" or "g" ? pulses[turn++] : null;
					WidgetKind k = WidgetKind.Find(kind)!;
					foreach ((string size, double x, double y) in new[] { ("S", 0.0, 0.0), ("M", 0.0, 176.0), ("L", 0.0, 352.0) }.Where(z => k.Sizes.Contains(z.Item1)))
					{
						(double w, double h) = Widgets.SizeOf(size, k);
						sw.Restart();
						WidgetView v = k.Make();
						v.Item = new WidgetItem { Kind = kind, Size = size };
						v.Tone = tone;
						v.Sample = true;
						FrameworkElement body = v.Build();
						v.Refresh();
						WidgetCard card = new WidgetCard(tone) { Width = w + 2.0 * WidgetCard.Shade, Height = h + 2.0 * WidgetCard.Shade, Child = body };
						Rect at = new Rect(left + x, 100.0 + y, w, h);
						card.SetGlass(glass, new Rect(at.X / 8.0, at.Y / 8.0, w / 8.0, h / 8.0));
						Canvas.SetLeft(card, at.X - WidgetCard.Shade);
						Canvas.SetTop(card, at.Y - WidgetCard.Shade);
						desk.Children.Add(card);
						desk.Measure(new Size(1920.0, 1080.0));
						desk.Arrange(new Rect(0.0, 0.0, 1920.0, 1080.0));
						desk.UpdateLayout();
						string? over = Overflow(card, w, h);
						if (over != null)
						{
							wrong.Add(kind + " " + size + ": " + over);
						}
					}
					left += 480.0;
				}
				RenderTargetBitmap shot = new RenderTargetBitmap(1920, 1080, 96.0, 96.0, PixelFormats.Pbgra32);
				shot.Render(desk);
				SavePng(new CroppedBitmap(shot, new Int32Rect(0, 60, 1500, 860)), Path.Combine(outDir, "cards-" + part + (tone.IsDark ? "-dark.png" : "-light.png")));
			}
		}
		WidgetPulse.Qa = null;
		Check("cards-fit", wrong.Count == 0, string.Join(" | ", wrong));

		// live content, menus, and the windows themselves, beyond the edge of every screen
		// a set that came without places: every card gets its own
		WidgetBook brought = Widgets.Read("{\"Items\":[{\"Kind\":\"clock\",\"Size\":\"S\",\"X\":-1},{\"Kind\":\"calendar\",\"Size\":\"S\",\"X\":-1},{\"Kind\":\"weather\",\"Size\":\"M\",\"X\":-1},{\"Kind\":\"apps\",\"Size\":\"M\",\"X\":-1},{\"Kind\":\"system\",\"Size\":\"M\",\"X\":-1}]}")!;
		Widgets.QaUse(brought, WidgetTone.Dark);
		Widgets.PlaceNew();
		Check("places-brought", brought.Items.Select(i => (i.X, i.Y)).Distinct().Count() == 5 && brought.Items.All(i => i.X > 0.0) && brought.Items[0].Y == brought.Items[1].Y && brought.Items[2].X == brought.Items[4].X && brought.Items[2].Y < brought.Items[3].Y,
			string.Join(" ", brought.Items.Select(i => $"{i.Kind}@{i.X:0},{i.Y:0}")));
		Widgets.QaUse(new WidgetBook(), WidgetTone.Dark);
		nint front = GetForegroundWindow();
		List<double> cost = new List<double>();
		foreach (WidgetKind k in WidgetKind.All)
		{
			try
			{
				Stopwatch sw = Stopwatch.StartNew();
				WidgetWindow w = new WidgetWindow(new WidgetItem { Kind = k.Id, Size = k.Fit("M"), Screen = "none" }, WidgetTone.Dark);
				w.Put(new Rectangle(-9000, -9000, 340, 164));
				w.Appear(false);
				w.Dispatcher.Invoke(DispatcherPriority.Loaded, (Action)delegate { });
				cost.Add(sw.Elapsed.TotalMilliseconds);
				nint h = new WindowInteropHelper(w).Handle;
				int ex = GetWindowLongW(h, -20);
				GetWindowRect(h, out RECT r);
				ContextMenu menu = w.BuildMenu();
				bool heads = menu.Items.Count >= 8;
				w.Put(new Rectangle(-9000, -9000, 340, 340));
				w.Item.Size = "L";
				w.Rebuild(WidgetTone.Light);
				w.Refresh(Environment.TickCount64, false);
				Check("window-" + k.Id, (ex & 0x08000088) == 0x08000080 && r.Right - r.Left == 360 && r.Bottom - r.Top == 184 && heads && w.Due > Environment.TickCount64, $"ex={ex:X8} {r.Right - r.Left}x{r.Bottom - r.Top} menu={menu.Items.Count} {cost[^1]:0} ms");
				w.Leave(false);
			}
			catch (Exception ex)
			{
				Check("window-" + k.Id, false, ex.GetType().Name + ": " + ex.Message + " " + ex.StackTrace?.Split('\n').FirstOrDefault());
			}
		}
		Check("focus-untouched", GetForegroundWindow() == front);
		// words, Enter, and they go once to the chosen browser; the field is empty again. A browser that is gone: the usual one
		List<string> opened = new List<string>();
		SearchView.OpenForTest = (b, link) => opened.Add((b?.Name ?? "-") + " " + link);
		try
		{
			Browsers.Browser one = Browsers.All()[^1];
			foreach (string id in new[] { one.Id, "gone" })
			{
				bool bar = id == "gone";
				WidgetItem item = new WidgetItem { Kind = "search", Size = bar ? "S" : "M", Screen = "none" };
				(item.Set["browser"], item.Set["engine"]) = (id, "duckduckgo");
				WidgetWindow w = new WidgetWindow(item, WidgetTone.Dark);
				w.Put(new Rectangle(-9000, -9000, 340, bar ? 52 : 164));
				w.Appear(false);
				w.Dispatcher.Invoke(DispatcherPriority.Loaded, (Action)delegate { });
				System.Windows.Controls.TextBox field = Parts(w.Card).OfType<System.Windows.Controls.TextBox>().Single();
				bool still = w.View.Closable;
				field.Text = "github.com/dotnet";
				w.Card.UpdateLayout();
				if (bar)
				{
					Check("search-bar", still && !w.View.Closable && field.ActualWidth > 150.0 && field.ActualHeight < 40.0, $"{field.ActualWidth:0}x{field.ActualHeight:0}");
				}
				w.Card.BeginAnimation(UIElement.OpacityProperty, null);
				RenderTargetBitmap typedShot = new RenderTargetBitmap((int)w.Card.ActualWidth * 2, (int)w.Card.ActualHeight * 2, 192.0, 192.0, PixelFormats.Pbgra32);
				typedShot.Render(w.Card);
				SavePng(typedShot, Path.Combine(outDir, bar ? "search-bar.png" : "search-medium.png"));
				foreach (string typed in new[] { "", "two words" })
				{
					field.Text = typed;
					field.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(field)!, 0, System.Windows.Input.Key.Return) { RoutedEvent = UIElement.KeyDownEvent });
				}
				opened.Add(field.Text.Length == 0 ? "empty" : "left");
				w.Leave(false);
			}
			const string to = " https://duckduckgo.com/?q=two%20words";
			Check("search-typed", opened.SequenceEqual(new[] { one.Name + to, "empty", (Browsers.Default()?.Name ?? "-") + to, "empty" }), string.Join(" | ", opened));
		}
		finally
		{
			SearchView.OpenForTest = null;
		}
		// once more, now that the code is warm: what one more card costs in the lighter drawing mode of the launcher
		RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
		List<string> parts = new List<string>();
		double sum = 0.0;
		foreach (WidgetKind k in WidgetKind.All)
		{
			Stopwatch sw = Stopwatch.StartNew();
			WidgetWindow w = new WidgetWindow(new WidgetItem { Kind = k.Id, Size = k.Fit("M"), Screen = "none" }, WidgetTone.Dark);
			double made = sw.Elapsed.TotalMilliseconds;
			w.Put(new Rectangle(-9000, -9000, 340, 164));
			double put = sw.Elapsed.TotalMilliseconds;
			w.Appear(false);
			double shown = sw.Elapsed.TotalMilliseconds;
			w.Dispatcher.Invoke(DispatcherPriority.Loaded, (Action)delegate { });
			double all = sw.Elapsed.TotalMilliseconds;
			sum += all;
			parts.Add($"{k.Id} {made:0}+{put - made:0}+{shown - put:0}+{all - shown:0}");
			w.Leave(false);
		}
		Check("window-cost", sum / WidgetKind.All.Length < 60.0, $"first round {cost.Average():0} ms each, second {sum / WidgetKind.All.Length:0} ms: " + string.Join(", ", parts));

		// the macOS style pointers: every role on light, grey and dark, large and at their real size
		AlchemyPalette mac = AlchemyPalettes.Find("mac")!;
		DrawingVisual pointers = new DrawingVisual();
		List<string> off = new List<string>();
		using (DrawingContext dc = pointers.RenderOpen())
		{
			Color[] grounds = { Color.FromRgb(0xF5, 0xF3, 0xF0), Color.FromRgb(0x80, 0x80, 0x80), Color.FromRgb(0x19, 0x16, 0x14) };
			for (int g = 0; g < grounds.Length; g++)
			{
				dc.DrawRectangle(new SolidColorBrush(grounds[g]), null, new Rect(0.0, g * 150.0, 17 * 104.0, 150.0));
				for (int i = 0; i < AlchemyCursorArt.Roles.Length; i++)
				{
					CursorRole role = AlchemyCursorArt.Roles[i];
					foreach ((int px, double y) in new[] { (96, 6.0), (32, 112.0) })
					{
						byte[] bgra = AlchemyCursorArt.RenderBgra(role, mac, px, 4);
						dc.DrawImage(BitmapSource.Create(px, px, 96.0, 96.0, PixelFormats.Bgra32, null, bgra, px * 4), new Rect(i * 104.0 + (104.0 - px) / 2.0, g * 150.0 + y, px, px));
						(int hx, int hy) = AlchemyCursorArt.Hotspot(role, px, mac);
						int shown = 0, edge = 0;
						for (int k = 0; k < px * px; k++)
						{
							int a = bgra[k * 4 + 3];
							shown += a > 128 ? 1 : 0;
							edge += a > 60 && (k % px == 0 || k % px == px - 1 || k / px == 0 || k / px == px - 1) ? 1 : 0;
						}
						if (g == 0 && (shown < px * px / 40 || edge > 0 || bgra[(hy * px + hx) * 4 + 3] < 100))
						{
							off.Add($"{role} {px}: shown={shown} edge={edge} at point={bgra[(hy * px + hx) * 4 + 3]}");
						}
					}
				}
			}
		}
		RenderTargetBitmap pointerSheet = new RenderTargetBitmap(17 * 104, 450, 96.0, 96.0, PixelFormats.Pbgra32);
		pointerSheet.Render(pointers);
		SavePng(pointerSheet, Path.Combine(outDir, "pointers.png"));
		Check("pointers-mac", off.Count == 0, string.Join(" | ", off));
		AppSettings chosen = new AppSettings { SeasonalActive = "rest" };
		PointerScheme.SetChoice(chosen, "mac");
		Check("pointers-choice", PointerScheme.Choice(chosen) == "mac" && PointerScheme.Effective(chosen, true) == new PointerTarget(PointerKind.Alchemy, "mac", "mac") && AlchemyPalettes.OtherTone("mac") == "" && PointerScheme.Choices().Take(6).Select(c => c.Id).SequenceEqual(new[] { "windows", "win81", "dark", "light", "auto", "mac" }));

		// the sign on the Start button: the shapes, a file of the user's own, and files that are no use
		string logos = Path.Combine(outDir, "mods", "logos");
		Directory.CreateDirectory(logos);
		File.WriteAllText(Path.Combine(logos, "Leaf.svg"), "<svg viewBox='0 0 24 24'><path d='M2 12a10 10 0 0110-10h10v10a10 10 0 01-10 10H2z'/></svg>");
		File.WriteAllText(Path.Combine(logos, "Broken.svg"), "<svg><circle r='3'/></svg>");
		foreach (string mine in Directory.EnumerateFiles(Path.Combine(outDir, "..", ".."), "logo-*.svg"))
		{
			File.Copy(mine, Path.Combine(logos, Path.GetFileName(mine).Substring(5)), overwrite: true);
		}
		Mods.TestFolder = Path.Combine(outDir, "mods");
		(string Id, string Label)[] choices = StartLogo.Choices();
		DrawingVisual signs = new DrawingVisual();
		List<string> drawn = new List<string>();
		using (DrawingContext dc = signs.RenderOpen())
		{
			dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x19, 0x16, 0x14)), null, new Rect(0.0, 0.0, choices.Length * 100.0, 130.0));
			for (int i = 0; i < choices.Length; i++)
			{
				SettingsStore.DiagnosticsOverride!.StartLogo = choices[i].Id;
				StartLogo.Apply();
				dc.DrawImage(StartLogo.Tinted(Color.FromRgb(0xF0, 0xE9, 0xE0), 64), new Rect(18.0 + i * 100.0, 10.0, 64.0, 64.0));
				dc.DrawImage(StartLogo.Tinted(Color.FromRgb(0xF0, 0xE9, 0xE0), 24), new Rect(38.0 + i * 100.0, 90.0, 24.0, 24.0));
				using System.Drawing.Icon tray = StartLogo.TrayIcon(32, System.Drawing.Color.White);
				drawn.Add(choices[i].Label + (StartLogo.IsOwn ? "=own" : "=drawn") + tray.Width);
			}
		}
		RenderTargetBitmap signPicture = new RenderTargetBitmap(choices.Length * 100, 130, 96.0, 96.0, PixelFormats.Pbgra32);
		signPicture.Render(signs);
		SavePng(signPicture, Path.Combine(outDir, "logos.png"));
		SettingsStore.DiagnosticsOverride!.StartLogo = "..\\..\\secret.svg";
		StartLogo.Apply();
		string own = Look.Premium && ShellStyle.Now == StyleKind.Windows11 ? "drawn" : "own";   // (Windows 11's flat squares are drawn)
		Check("start-logo", drawn.Contains("Windows=" + own + "32") && drawn.Contains("App grid=drawn32") && drawn.Contains("Leaf=drawn32") && drawn.Contains("Broken=" + own + "32") && StartLogo.IsOwn == (own == "own"), string.Join(", ", drawn));
		SettingsStore.DiagnosticsOverride!.StartLogo = "";
		StartLogo.Apply();
		Mods.TestFolder = null;

		// the gallery
		foreach (string kind in new[] { "clock", "search" })
		{
			WidgetGallery g = new WidgetGallery(System.Windows.Forms.Screen.PrimaryScreen!);
			g.Pick(WidgetKind.Find(kind)!);
			FrameworkElement content = (FrameworkElement)g.Content;
			g.Content = null;
			SavePng(SnapSurface.Picture(content, g.Background, WidgetGallery.WideDip, WidgetGallery.HighDip), Path.Combine(outDir, "gallery-" + kind + ".png"));
			g.Close();
		}
		TaskbarTheme.DiagnosticsWallpaperPath = null;
		lines.Add(bad == 0 ? "ALL PASS" : bad + " FAILED");
		File.WriteAllLines(Path.Combine(outDir, "widget-checks.txt"), lines);
		return bad == 0 ? 0 : 1;
	}

	// The first text or part that does not lie inside the card's body.
	private static IEnumerable<DependencyObject> Parts(DependencyObject of) => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(of)).Select(i => VisualTreeHelper.GetChild(of, i)).SelectMany(c => Parts(c).Prepend(c));

	private static string? Overflow(WidgetCard card, double w, double h)
	{
		string? found = null;
		void Walk(DependencyObject d)
		{
			for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d) && found == null; i++)
			{
				DependencyObject c = VisualTreeHelper.GetChild(d, i);
				if (c is Image)
				{
					continue;   // a photo is cut to the card on purpose
				}
				if (c is TextBlock or WidgetRing or WidgetBar or WidgetSky or WidgetMonth or WidgetDial or Button)
				{
					FrameworkElement f = (FrameworkElement)c;
					Rect r = Rect.Offset(f.TransformToAncestor(card).TransformBounds(new Rect(f.RenderSize)), -WidgetCard.Shade, -WidgetCard.Shade);
					if (r.Width > 0.0 && (r.Left < -0.5 || r.Top < -0.5 || r.Right > w + 0.5 || r.Bottom > h + 0.5 || (f is TextBlock && f.DesiredSize.Height > f.RenderSize.Height + 1.0 + f.Margin.Top + f.Margin.Bottom)))
					{
						found = c.GetType().Name + (c is TextBlock t ? " '" + t.Text + "'" : "") + $" {r.Left:0},{r.Top:0}-{r.Right:0},{r.Bottom:0}";
						return;
					}
				}
				Walk(c);
			}
		}
		Walk(card);
		return found;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct RECT
	{
		public int Left, Top, Right, Bottom;
	}

	[DllImport("user32.dll")] private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")] private static extern int GetWindowLongW(nint h, int i);

	[DllImport("user32.dll")] private static extern bool GetWindowRect(nint h, out RECT r);
}
