#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Rectangle = System.Drawing.Rectangle;

namespace Win81Layer;

// Part of --widgettest, alone with WIDGET_ONLY=tech: the cards for IT. All readings are made up; nothing is asked of Windows or the
// network. One sheet for each style in the dark and in the light with every size, and one with the empty, broken and full states.
internal static class WidgetTechDiagnostics
{
	private const double Wide = 352.0, High = 708.0, Zoom = 1.1;

	private const int Across = 6;

	// kind, size, state, and what its settings say
	private static readonly (string Kind, string Size, string State, string Set)[] States =
	{
		("pc", "S", "waits", ""), ("pc", "M", "waits", ""), ("pc", "L", "waits", ""), ("pc", "L", "none", ""),
		("network", "S", "none", ""), ("network", "M", "none", ""), ("network", "M", "lost", ""), ("network", "L", "error", ""), ("network", "L", "lost", "hosts=router\n8.8.8.8\nexample.com"),
		("services", "S", "error", ""), ("services", "M", "error", ""), ("services", "L", "error", ""), ("services", "M", "none", ""),
		("sysinternals", "S", "none", ""), ("sysinternals", "M", "none", ""), ("sysinternals", "L", "none", ""),
		("adk", "S", "recording", ""), ("adk", "M", "recording", ""), ("adk", "L", "recording", ""), ("adk", "M", "saving", ""), ("adk", "M", "saved", ""), ("adk", "L", "error", ""), ("adk", "S", "none", ""), ("adk", "M", "none", ""), ("adk", "L", "none", ""),
		("events", "S", "critical", ""), ("events", "M", "critical", ""), ("events", "L", "critical", ""), ("events", "S", "none", ""), ("events", "M", "none", ""), ("events", "L", "error", ""),
		("ports", "S", "none", ""), ("ports", "M", "none", ""), ("ports", "L", "", "udp=1"),
		("hosts", "S", "none", ""), ("hosts", "M", "none", ""), ("hosts", "M", "error", ""), ("hosts", "L", "odd", ""),
		("hash", "S", "none", ""), ("hash", "M", "none", ""), ("hash", "L", "none", ""), ("hash", "S", "busy", ""), ("hash", "M", "busy", ""), ("hash", "S", "other", ""), ("hash", "M", "other", ""), ("hash", "L", "sha1", ""), ("hash", "M", "error", ""),
		("disks", "S", "error", ""), ("disks", "M", "error", ""), ("disks", "L", "error", ""), ("disks", "S", "limited", ""), ("disks", "L", "limited", ""), ("disks", "M", "none", ""),
		("power", "S", "battery", ""), ("power", "M", "battery", ""), ("power", "L", "battery", ""), ("power", "L", "none", ""),
		("network", "L", "public", ""), ("network", "S", "", "hosts="), ("network", "M", "", "hosts="), ("network", "L", "public", "hosts="), ("hosts", "S", "offline", ""), ("hosts", "M", "offline", ""), ("hosts", "L", "offline", ""), ("hash", "S", "list", ""), ("hash", "M", "list", ""), ("hash", "L", "looks", ""),
		("hash", "S", "open", ""), ("hash", "M", "open", ""), ("hash", "L", "open", ""), ("hosts", "S", "waking", ""), ("hosts", "M", "waking", ""), ("hosts", "L", "waking", "")
	};

	internal static int Run(string outDir, Func<bool, BitmapSource> scene, Action<BitmapSource, string> save, Func<string, BitmapSource> load, Func<WidgetCard, double, double, string?> overflow)
	{
		List<string> lines = new List<string>();
		int bad = 0;
		void Check(string name, bool ok, string note = "")
		{
			bad += ok ? 0 : 1;
			lines.Add((ok ? "PASS " : "FAIL ") + name + (note.Length > 0 ? "  " + note : ""));
		}

		try
		{
			Facts(Check);
			WidgetTechLive.Run(Check, outDir);
			string at = Path.Combine(outDir, "scene.png");
			save(scene(false), at);
			Sheets(outDir, at, load(at), save, overflow, Check);
		}
		catch (Exception ex)
		{
			Check("ran-to-the-end", false, ex.ToString());
		}
		lines.Add(bad == 0 ? "ALL PASS" : bad + " FAILED");
		File.WriteAllLines(Path.Combine(outDir, "widget-checks.txt"), lines);
		return bad == 0 ? 0 : 1;
	}

	private static WidgetCard Card(WidgetKind k, string size, WidgetTone tone, string state, string set)
	{
		(double w, double h) = Widgets.SizeOf(size, k);
		WidgetView v = k.Make();
		v.Item = new WidgetItem { Kind = k.Id, Size = size };
		if (set.Length > 0)
		{
			v.Item.Set[set.Split('=')[0]] = set.Substring(set.IndexOf('=') + 1);
		}
		v.Tone = tone.For(k, size);
		v.Sample = true;
		((TechView)v).Pretend = state;
		return new WidgetCard(v.Tone) { Width = w + 2.0 * WidgetCard.Shade, Height = h + 2.0 * WidgetCard.Shade, Child = WidgetFrame.Around(v, k) };
	}

	private static void Sheets(string outDir, string scene, BitmapSource picture, Action<BitmapSource, string> save, Func<WidgetCard, double, double, string?> overflow, Action<string, bool, string> check)
	{
		WidgetKind[] kinds = WidgetKind.All.Where(k => k.Group == WidgetKind.ForIt).ToArray();
		List<string> wrong = new List<string>(), cut = new List<string>();
		Rectangle screen = new Rectangle(0, 0, 1920, 1080);
		Stopwatch build = new Stopwatch();
		int built = 0;

		void Put(Canvas desk, WidgetCard card, BitmapSource? glass, double left, double top, double y, string size, WidgetKind k, string what)
		{
			(double w, double h) = Widgets.SizeOf(size, k);
			card.SetGlass(glass, new Rect(left / Zoom / 8.0, (200.0 + y / Zoom) / 8.0, w / Zoom / 8.0, h / Zoom / 8.0));
			Canvas.SetLeft(card, left - WidgetCard.Shade);
			Canvas.SetTop(card, top + y - WidgetCard.Shade);
			desk.Children.Add(card);
			card.Measure(new Size(card.Width, card.Height));
			card.Arrange(new Rect(0.0, 0.0, card.Width, card.Height));
			card.UpdateLayout();
			if (overflow(card, w, h) is string over)
			{
				wrong.Add(what + ": " + over);
			}
			foreach (TextBlock t in Inside(card).OfType<TextBlock>().Where(t => t.TextWrapping == TextWrapping.NoWrap && t.Text.Length > 1 && t.IsVisible | true))
			{
				TextBlock free = new TextBlock { Text = t.Text, FontFamily = t.FontFamily, FontSize = t.FontSize, FontWeight = t.FontWeight };
				free.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
				if (free.DesiredSize.Width > t.RenderSize.Width + 1.5)
				{
					cut.Add(what + ": " + t.Text);
				}
			}
		}

		void Ground(Canvas desk, double top, double high)
		{
			System.Windows.Shapes.Rectangle g = new System.Windows.Shapes.Rectangle { Width = desk.Width, Height = high, Fill = new ImageBrush(picture) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0.0, 200.0, desk.Width / Zoom, high / Zoom), Stretch = Stretch.Fill } };
			Canvas.SetTop(g, top);
			desk.Children.Add(g);
		}

		foreach (StyleKind style in Enum.GetValues<StyleKind>())
		{
			foreach (bool dark in new[] { true, false })
			{
				WidgetDiagnostics.Dress(style, dark);
				WidgetTone tone = WidgetTone.Now();
				BitmapSource? glass = tone.Glassy ? GlassBack.ForDesktop(screen, tone.Body, GlassBack.GlassId, scene) : null;
				int across = Math.Min(Across, kinds.Length);
				Canvas desk = new Canvas { Width = across * Wide + 12.0, Height = (kinds.Length + across - 1) / across * High };
				for (int i = 0; i < kinds.Length; i++)
				{
					double left = 12.0 + i % across * Wide, top = i / across * High, y = 8.0;
					if (i % across == 0)
					{
						Ground(desk, top, High);
					}
					foreach (string size in new[] { "S", "M", "L" }.Where(z => kinds[i].Sizes.Contains(z, StringComparison.Ordinal)))
					{
						build.Start();
						WidgetCard card = Card(kinds[i], size, tone, "", "");
						build.Stop();
						built++;
						Put(desk, card, glass, left, top, y, size, kinds[i], style + (dark ? " dark " : " light ") + kinds[i].Id + " " + size);
						y += Widgets.SizeOf(size, kinds[i]).Item2 + 12.0;
					}
				}
				save(Shot(desk, desk.Width, desk.Height), Path.Combine(outDir, "tech-" + style + (dark ? "-dark.png" : "-light.png")));
			}
		}

		// the states, each in the next of these looks
		(StyleKind, bool)[] looks = { (StyleKind.Mac, true), (StyleKind.Mac, false), (StyleKind.Windows11, true), (StyleKind.Windows81, false), (StyleKind.Windows7, true) };
		Canvas all = new Canvas { Width = Across * Wide + 12.0, Height = High };
		double[] down = Enumerable.Repeat(8.0, Across).ToArray();
		double ground = 0.0;
		int n = 0;
		foreach ((string kind, string size, string state, string set) in States.Where(s => WidgetKind.Find(s.Kind) != null))
		{
			(StyleKind style, bool dark) = looks[n++ % looks.Length];
			WidgetDiagnostics.Dress(style, dark);
			WidgetTone tone = WidgetTone.Now();
			WidgetKind k = WidgetKind.Find(kind)!;
			int column = Array.IndexOf(down, down.Min());
			double left = 12.0 + column * Wide, y = down[column], high = Widgets.SizeOf(size, k).Item2;
			y = y % High + high > High ? Math.Floor(y / High + 1.0) * High + 8.0 : y;   // (each piece of the desktop ends after so much)
			for (; y + high > ground; ground += High)
			{
				Ground(all, ground, High);
			}
			Put(all, Card(k, size, tone, state, set), tone.Glassy ? GlassBack.ForDesktop(screen, tone.Body, GlassBack.GlassId, scene) : null, left, Math.Floor(y / High) * High, y % High, size, k, style + (dark ? " dark " : " light ") + kind + " " + size + " " + state);
			down[column] = y + high + 12.0;
		}
		all.Height = ground;
		save(Shot(all, all.Width, all.Height), Path.Combine(outDir, "tech-states.png"));
		save(Lists(), Path.Combine(outDir, "tech-pick.png"));
		WidgetDiagnostics.Dress(null, true);
		check("tech-cards-fit", wrong.Count == 0, wrong.Count + ": " + string.Join(" | ", wrong.Take(40)));
		check("tech-build-time", build.Elapsed.TotalMilliseconds / Math.Max(1, built) < 12.0, $"{build.Elapsed.TotalMilliseconds / Math.Max(1, built):0.0} ms a card, {built} cards");
		check("tech-texts-whole", cut.Count == 0, cut.Count + ":\n  " + string.Join("\n  ", cut.Distinct().Take(80)));
	}

	// The window in which the services are chosen, in the four styles.
	private static BitmapSource Lists()
	{
		List<WidgetPick.One> all = new[] { ("Dnscache", "DNS Client"), ("EventLog", "Windows Event Log"), ("Schedule", "Task Scheduler"), ("Spooler", "Print Spooler"), ("WSearch", "Windows Search"), ("W32Time", "Windows Time"), ("wuauserv", "Windows Update"), ("CDPUserSvc_", "Connected Devices Platform User Service"), ("BITS", "Background Intelligent Transfer Service"), ("RpcSs", "Remote Procedure Call (RPC)"), ("LanmanServer", "Server"), ("TermService", "Remote Desktop Services") }
			.Select(o => new WidgetPick.One(o.Item1, o.Item2, o.Item1.TrimEnd('_') + TechView.Mid + "Running")).ToList();
		HashSet<string> chosen = new HashSet<string> { "Dnscache", "Spooler", "WSearch" };
		Canvas desk = new Canvas { Width = 4 * 440.0, Height = 540.0, Background = Brushes.Gray };
		int n = 0;
		foreach ((StyleKind style, bool dark) in new[] { (StyleKind.Mac, true), (StyleKind.Windows11, false), (StyleKind.Windows81, false), (StyleKind.Windows7, true) })
		{
			WidgetDiagnostics.Dress(style, dark);
			WidgetPick w = new WidgetPick("Services to watch", "Look for a service", () => all, () => chosen, delegate { }, style, false);
			w.Show(all);
			FrameworkElement root = (FrameworkElement)w.Content;
			w.Content = null;
			foreach (object key in w.Resources.Keys)
			{
				root.Resources[key] = w.Resources[key];
			}
			Border page = new Border { Width = w.Width, Height = w.Height, Background = w.Background, Child = root };
			System.Windows.Documents.TextElement.SetFontFamily(page, w.FontFamily);
			Canvas.SetLeft(page, 10.0 + 440.0 * n++);
			Canvas.SetTop(page, 10.0);
			desk.Children.Add(page);
			w.Close();
		}
		return Shot(desk, desk.Width, desk.Height);
	}

	private static IEnumerable<DependencyObject> Inside(DependencyObject of) => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(of)).Select(i => VisualTreeHelper.GetChild(of, i)).SelectMany(c => Inside(c).Prepend(c));

	private static BitmapSource Shot(FrameworkElement part, double w, double h)
	{
		part.Measure(new Size(w, h));
		part.Arrange(new Rect(0.0, 0.0, w, h));
		part.UpdateLayout();
		RenderTargetBitmap b = new RenderTargetBitmap((int)Math.Ceiling(w), (int)Math.Ceiling(h), 96.0, 96.0, PixelFormats.Pbgra32);
		b.Render(part);
		b.Freeze();
		return b;
	}

	// ----- what is read, and what is made of it

	private static void Facts(Action<string, bool, string> check)
	{
		// how Windows ended
		const string head = "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><EventID>41</EventID><TimeCreated SystemTime='2027-01-01T13:54:10.4939552Z'/></System><EventData>";
		PcEnd? blue = PcEnd.Read(head + "<Data Name='BugcheckCode'>59</Data><Data Name='BugcheckParameter1'>0xc0000005</Data><Data Name='SleepInProgress'>0</Data><Data Name='PowerButtonTimestamp'>0</Data></EventData></Event>");
		PcEnd? held = PcEnd.Read(head + "<Data Name='BugcheckCode'>0</Data><Data Name='PowerButtonTimestamp'>132905</Data></EventData></Event>");
		PcEnd? lost = PcEnd.Read(head + "<Data Name='BugcheckCode'>0</Data><Data Name='SleepInProgress'>4</Data><Data Name='PowerButtonTimestamp'>0</Data></EventData></Event>");
		check("end-stop-code", blue is { Code: 0x3Bu, Short: "0x3B" } && blue.Why.Contains("SYSTEM_SERVICE_EXCEPTION (0xc0000005)") && blue.When.ToUniversalTime() == new DateTime(2027, 1, 1, 13, 54, 10, DateTimeKind.Utc).AddTicks(4939552), blue?.Why ?? "");
		check("end-power-button", held is { Short: "power button", Held: true } && lost is { Short: "no stop code", Asleep: true }, held?.Why + " / " + lost?.Why);
		check("end-report", PcEnd.Stop("0x00000133 (0x0000000000000001, 0x1e00, 0xfffff8034d8fb320, 0x0)") is { Code: 0x133u } r && r.More.Length == 4 && r.More[1] == "0x1e00" && PcEnd.Stop("nothing") == null && PcEnd.Stop(null) == null, "");
		check("end-broken", PcEnd.Read("<Event") == null && PcEnd.Read(head + "</EventData></Event>") is { Code: 0u, Held: false }, "");
		// what waits for a restart
		List<string> moves = PcFacts.Moves(new[] { @"\??\C:\a.tmp", "", @"\??\C:\b.new", @"!\??\C:\b.dll", "" });
		check("waits-files", moves.SequenceEqual(new[] { @"C:\a.tmp", @"C:\b.dll" }) && PcFacts.Moves(null).Count == 0, string.Join(" ", moves));
		check("bios-date", PcFacts.Day("06/10/2025") == new DateTime(2025, 6, 10) && PcFacts.Day("") == null, "");
		PcFacts waits = PcFacts.MadeUp("waits"), calm = PcFacts.MadeUp("");
		check("waits-words", waits.RestartShort == "2 reasons" && waits.RestartLong.Contains("Windows Update, Windows servicing") && calm.RestartShort == "Not needed", waits.RestartLong);
		string text = calm.Text(TechView.MadeNow);
		check("pc-text", text.Contains("Started: 2026-12-25 06:02, up 2 d 4 h") && text.Contains("BIOS: F12 of 2026-06-10") && text.Contains("DPC_WATCHDOG_VIOLATION") && text.Contains("Restart pending: no") && PcFacts.MadeUp("none").Text(TechView.MadeNow).Contains("Last unexpected restart: not known"), "\n" + text);
		check("spans", TechView.Span(new TimeSpan(2, 4, 59, 0)) == "2 d 4 h" && TechView.Span(new TimeSpan(0, 3, 7, 50)) == "3 h 7 min" && TechView.Span(new TimeSpan(0, 0, 0, 40)) == "0 min", "");

		// network
		check("link-speeds", NetFacts.SpeedWord(2500000000L) == "2.5 Gbps" && NetFacts.SpeedWord(1000000000L) == "1 Gbps" && NetFacts.SpeedWord(866700000L) == "866.7 Mbps" && NetFacts.SpeedWord(0L) == "Not known", "");
		PingLog p = new PingLog();
		foreach (int ms in new[] { 10, 14, -1, 12, 12 })
		{
			p.Add(ms);
		}
		check("ping-numbers", p.Average == 12.0 && p.Jitter is > 1.99 and < 2.01 && p.Lost == 20.0 && p.Word == "12 ms" && PingLog.Ms(0) == "< 1 ms" && PingLog.Ms(-1) == "No answer", p.Facts);
		for (int i = 0; i < 100; i++)
		{
			p.Add(5);
		}
		check("ping-keeps-60", p.Last.Count == 60 && p.Jitter == 0.0, "");
		More(check);
		check("ping-hosts", NetworkView.Hosts(null).SequenceEqual(new[] { "router", "8.8.8.8" }) && NetworkView.Hosts("router\n1.1.1.1\nbad host\n1.1.1.1\nexample.com").SequenceEqual(new[] { "router", "1.1.1.1", "example.com" }) && NetworkView.Hosts("").Count == 0, "");
	}

	private static void More(Action<string, bool, string> check)
	{
		// services: what should run and does not
		Watched W(int state, string start, uint exit, bool needed) => new Watched("a", "A", state, start, exit, needed);
		check("service-good", W(4, "By hand", 0u, false).Good == true && W(1, "Automatic", 0u, false).Good == false && W(1, "Automatic (later)", 0u, false).Good == false && W(1, "Automatic", 0u, true).Good == null && W(1, "By hand", 1077u, false).Good == null && W(1, "By hand", 1067u, false).Good == false && W(1, "Off", 0u, false).Good == null, W(1, "Automatic", 1067u, false).Long);
		check("service-names", ServicesView.Lasting("CDPUserSvc_1a2b3c") == "CDPUserSvc_" && ServicesView.Lasting("W32Time") == "W32Time" && ServicesView.Named("CDPUserSvc_", new[] { "CDPSvc", "CDPUserSvc_5d1f2" }) == "CDPUserSvc_5d1f2" && ServicesView.Named("spooler", new[] { "Spooler" }) == "Spooler" && ServicesView.Names("").Count == 0 && ServicesView.Names(null).Count == ServicesView.First.Length, "");
		List<WidgetPick.One> some = new List<WidgetPick.One> { new WidgetPick.One("Spooler", "Print Spooler", ""), new WidgetPick.One("WSearch", "Windows Search", ""), new WidgetPick.One("W32Time", "Windows Time", "") };
		check("pick-finds", WidgetPick.Found(some, "win", new HashSet<string>()).Count == 2 && WidgetPick.Found(some, "time win", new HashSet<string>()).Single().Id == "W32Time" && WidgetPick.Found(some, "", new HashSet<string> { "WSearch" })[0].Id == "WSearch" && WidgetPick.Found(some, "spoo", new HashSet<string>())[0].Id == "Spooler", "");

		// tools: where they are, and the one for the processor first
		HashSet<string> disk = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\A\procexp.exe", @"C:\B\procexp64.exe", @"C:\B\procexp.exe", @"C:\B\Autoruns64.exe", @"C:\B\Autoruns64a.exe", @"C:\A\ZoomIt.exe" };
		List<string> folders = new List<string> { @"C:\A", @"C:\B" };
		Dictionary<string, string> x64 = SysTools.Find(folders, System.Runtime.InteropServices.Architecture.X64, disk.Contains, p => !p.Contains("ZoomIt")), arm = SysTools.Find(folders, System.Runtime.InteropServices.Architecture.Arm64, disk.Contains, _ => true);
		check("tools-found", x64.Count == 2 && x64["procexp"] == @"C:\A\procexp.exe" && x64["autoruns"] == @"C:\B\Autoruns64.exe" && arm["autoruns"] == @"C:\B\Autoruns64a.exe" && arm.ContainsKey("zoomit"), string.Join(" ", x64.Values));
		check("tools-pages", SysTools.All.Select(t => t.Id).Distinct().Count() == SysTools.All.Length && Kits.All.Select(t => t.Id).Distinct().Count() == Kits.All.Length && ConsolesView.All.Select(t => t.Id).Distinct().Count() == ConsolesView.All.Length && SysTools.Suite.StartsWith("https://learn.microsoft.com/") && Kits.Page.StartsWith("https://learn.microsoft.com/"), "");

		// a recording, with a recorder that is not there
		Recorder(check);

		// event log
		DateTime now = TechView.MadeNow;
		List<LogLine> log = LogBook.MadeUp("critical");
		List<LogGroup> byCount = LogBook.Group(log, false), byTime = LogBook.Group(log, true);
		check("log-groups", byCount[0].Source == "Microsoft-Windows-Kernel-Power" && byCount[0].Worst == 1 && byCount[1] is { Count: 7, Name: "DistributedCOM" } && byTime[0].Name == "DistributedCOM" && byCount.Sum(g => g.Count) == log.Count && byCount[1].Last.At == now.AddHours(-0.4), string.Join(", ", byCount.Select(g => g.Count + " " + g.Name)));
		int[] day = LogBook.Bars(log, 24, now), week = LogBook.Bars(log, 168, now);
		check("log-bars", day.Length == 24 && day.Sum() == log.Count && day[23] == 1 && day[22] == 2 && week.Length == 7 && week[6] == log.Count, string.Join(" ", day));
		check("log-filter", LogBook.Viewer("System", 24, false, "Disk") == "/c:System /f:\"*[System[Provider[@Name='Disk'] and (Level=1 or Level=2) and TimeCreated[timediff(@SystemTime) <= 86400000]]]\"" && LogBook.Viewer("System", 24, false, "a'b") == "/c:System" && LogBook.Which(720, true, null, 55).Contains("or Level=3") && LogBook.Which(720, true, null, 55).EndsWith("<= 2592000000] and EventRecordID > 55]]"), LogBook.Viewer("Application", 168, true, "Application Error"));
		check("hint-lines", EventsView.Wrapped("one two three four", 9) == "one two\nthree\nfour", "");

		// ports
		NetTable.Line L(string protocol, string at, int port, string state, uint pid) => new NetTable.Line(protocol, at, port, "", 0, state, pid, protocol.EndsWith("6", StringComparison.Ordinal), 0u, 0u);
		List<Ear> ears = Ear.Made(new[] { L("TCP", "0.0.0.0", 445, "Listening", 4), L("TCP 6", "::", 445, "Listening", 4), L("TCP", "127.0.0.1", 5432, "Listening", 50), L("TCP 6", "::1", 5432, "Listening", 50), L("TCP", "192.168.1.24", 139, "Listening", 4), L("TCP", "192.168.1.24", 50000, "Established", 60), L("UDP", "0.0.0.0", 5353, "", 70) },
			new Dictionary<uint, string> { [4] = "System", [50] = "postgres.exe", [70] = "svchost.exe" }, new Dictionary<uint, List<string>> { [70] = new List<string> { "DNS Client" } });
		check("ports-grouped", ears.Count == 4 && ears[0] is { Port: 139, Where: "192.168.1.24", Here: false } && ears[1] is { Port: 445, Everywhere: true, Title: "System" } && ears[1].At.Length == 2 && ears[2] is { Protocol: "UDP", Title: "DNS Client" } && ears[3] is { Port: 5432, Here: true, Where: "This PC", Title: "postgres" }, string.Join(" | ", ears.Select(e => e.Protocol + " " + e.Port + " " + e.Where + " " + e.Title)));

		// hosts
		string Host(string typed) => HostEntry.Read(typed) is HostEntry e ? e.Host + " " + e.Port + (e.Tls ? " tls" : "") + (e.Free ? " free" : "") : "no";
		(string, string)[] typed = { ("Example.com", "example.com 443 tls free"), ("https://example.com/a?b", "example.com 443 tls"), ("http://example.com", "example.com 80"), ("example.com:8443", "example.com 8443 tls"), ("files:445", "files 445"), ("nas", "nas 0 free"), ("192.168.1.1", "192.168.1.1 0 free"), ("[2001:db8::1]:443", "2001:db8::1 443 tls"), ("2001:db8::1", "2001:db8::1 0 free"), ("ftp://a", "no"), ("a b", "no"), ("a:99999", "no"), ("", "no") };
		string[] other = typed.Where(t => Host(t.Item1) != t.Item2).Select(t => t.Item1 + " = " + Host(t.Item1)).ToArray();
		check("hosts-typed", other.Length == 0, string.Join(" | ", other));
		check("hosts-kept", HostsView.Entries("example.com\nhttps://example.com\nexample.com\n[2001:db8::1]:443\nbad host").Select(e => e.Name).SequenceEqual(new[] { "example.com", "example.com:443", "[2001:db8::1]:443" }), string.Join(" ", HostsView.Entries("example.com\nhttps://example.com\n[2001:db8::1]:443").Select(e => e.Name)));
		HostState Until(double days, string trouble = "") => new HostState(true, 5, "", now) { Ends = now.AddDays(days), Trouble = trouble };
		check("certificate-days", Until(61.5).CertWord(now) == "61 days left" && Until(0.5).CertWord(now) == "ends today" && Until(1.2).CertWord(now) == "1 day left" && Until(-0.1).CertWord(now) == "expired" && Until(13.9).Good(now) == false && Until(14.1).Good(now) && !Until(90, "for another name").Good(now) && new HostState(true, 1, "", now).Good(now), "");
		check("certificate-trouble", HostCheck.Trouble(System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors, new[] { System.Security.Cryptography.X509Certificates.X509ChainStatusFlags.NotTimeValid }) == "" && HostCheck.Trouble(System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors, new[] { System.Security.Cryptography.X509Certificates.X509ChainStatusFlags.UntrustedRoot }) == "not trusted" && HostCheck.Trouble(System.Net.Security.SslPolicyErrors.RemoteCertificateNameMismatch, Array.Empty<System.Security.Cryptography.X509Certificates.X509ChainStatusFlags>()) == "for another name", "");

		// hash: the values of FIPS 180 and RFC 1321 for "abc"
		string Hash(string kind)
		{
			HashJob j = new HashJob("abc", kind) { Size = 3 };
			Hashes.Run(j, new MemoryStream("abc"u8.ToArray()));
			return j.Hex + j.Done;
		}
		const string abc = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
		check("hash-values", Hash("SHA-256") == abc + "3" && Hash("SHA-1") == "a9993e364706816aba3e25717850c26c9cd0d89d3" && Hash("MD5") == "900150983cd24fb0d6963f7d28e17f723" && Hash("SHA-512").StartsWith("ddaf35a193617abacc417349ae204131") && Hash("SHA-384").StartsWith("cb00753f45a35e8bb5a03d699ac65007"), "");
		HashJob done = new HashJob("abc", "SHA-256") { Hex = abc };
		string Seen(string? clip)
		{
			done.Take(Hashes.Against(done.Hex, clip));
			return (done.Same?.ToString() ?? "-") + done.ClipKind;
		}
		check("hash-compared", Seen(abc.ToUpperInvariant()) == "True" && Seen("SHA256: " + abc + "  setup.exe") == "True" && Seen(string.Join(" ", abc.Chunk(2).Select(c => new string(c)))) == "True" && Seen(abc.Replace('b', 'c')) == "False" && Seen("a9993e364706816aba3e25717850c26c9cd0d89d") == "-SHA-1" && Seen("hello") == "-" && Seen(null) == "-" && Seen(abc.Replace('b', 'c') + " a.exe\n" + abc + " b.exe") == "True", "");
		check("hash-sizes", HashView.SizeWord(999) == "999 bytes" && HashView.SizeWord(1536) == "1.50 KB" && HashView.SizeWord(6114656256L) == "5.69 GB", HashView.SizeWord(6114656256L));

		// disks, power
		List<DiskFact> disks = DiskFact.MadeUp("");
		check("disk-words", disks[0].SizeWord == "1 TB" && disks[1].SizeWord == "240 GB" && disks[2].SizeWord == "4 TB" && disks[0].Kind == "NVMe SSD" && disks[0].Long.Contains("931.5 GiB") && DiskFact.MadeUp("limited")[0].Long.Contains("only to an administrator"), disks[2].Long);
		PowerFacts p = PowerFacts.MadeUp("battery");
		check("power-words", p.TimerWord == "15.625 ms" && PowerFacts.Ms(5000u) == "0.5 ms" && p.CounterWord == "10 MHz" && PowerFacts.Range((5, 100)) == "5\u2013100 %" && PowerFacts.MadeUp("none").Text().Contains("Power plan: not known"), "\n" + p.Text());
	}

	private static void Recorder(Action<string, bool, string> check)
	{
		List<string> orders = new List<string>();
		int answer = 0;
		Wpr.Fake = delegate(string order)
		{
			orders.Add(order);
			return System.Threading.Tasks.Task.FromResult(answer);
		};
		try
		{
			bool ok = Wpr.State.Step == WprStep.Idle;
			_ = Wpr.Begin("CPU", true, true);
			ok &= Wpr.State is { Step: WprStep.Recording, Profile: "CPU", Since: not null };
			_ = Wpr.Begin("GPU", false, false);   // (a second one is not begun)
			_ = Wpr.End(true);
			ok &= Wpr.State is { Step: WprStep.Idle, Saved: not null } s && s.Saved.EndsWith(".etl", StringComparison.Ordinal) && s.Saved.Contains("CPU 20");
			_ = Wpr.Begin("DotNET", true, false);
			_ = Wpr.End(false);
			ok &= Wpr.State is { Step: WprStep.Idle, Saved: null, Word: "Thrown away" };
			check("record-orders", ok && orders.Count == 4 && orders[0] == "-start CPU.light -filemode" && orders[1].StartsWith("-stop \"", StringComparison.Ordinal) && orders[2] == "-start DotNET.verbose" && orders[3] == "-cancel", string.Join(" | ", orders));
			answer = Wpr.Denied;
			_ = Wpr.Begin("CPU", false, false);
			bool no = Wpr.State is { Step: WprStep.Idle, Bad: true, Word: "This needs administrator rights" };
			answer = Wpr.Already;
			_ = Wpr.Begin("CPU", false, false);
			no &= Wpr.State is { Step: WprStep.Recording, Since: null, Profile: "" };
			answer = Wpr.None;
			_ = Wpr.End(true);
			no &= Wpr.State is { Step: WprStep.Idle, Saved: null, Bad: true };
			check("record-refused", no, Wpr.State.Word);
			WprState kept = new WprState(WprStep.Recording, "CPU", true, false, new DateTime(2026, 12, 27, 10, 0, 0));
			check("record-kept", Wpr.Of(Wpr.Line(kept)) == kept && Wpr.Of("") == null && Wpr.Of("a|b") == null && AdkView.Lasted(new TimeSpan(0, 2, 5)) == "2:05" && AdkView.Lasted(new TimeSpan(1, 2, 5)) == "1:02:05", "");
		}
		finally
		{
			Wpr.Fake = null;
			answer = 0;
		}
	}
}
