#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// --appstest <folder> slice [pace]: Start in the new design of the macOS style, from the press to the program that starts: each row of
// part 6.2 of its specification that can be looked at without a screen. What needs the hand of somebody (the real keyboard, the real
// mouse, what lies below the click) is not in here. pace: only how evenly it comes and goes.
internal static class StartSliceDiagnostics
{
	private const double Tick = 1.0 / 480.0;

	private static readonly (string Name, string Exe)[] Programs =
	{
		("Notepad", "notepad.exe"), ("Paint", "mspaint.exe"), ("Registry Editor", @"..\regedit.exe"), ("Character Map", "charmap.exe"), ("Command Prompt", "cmd.exe"), ("Remote Desktop Connection", "mstsc.exe"),
		("Task Manager", "taskmgr.exe"), ("System Information", "msinfo32.exe"), ("Disk Cleanup", "cleanmgr.exe"), ("Magnifier", "magnify.exe"), ("Resource Monitor", "resmon.exe"), ("On-Screen Keyboard", "osk.exe"),
		("Control Panel", "control.exe"), ("Calculator", "calc.exe"), ("File Explorer", @"..\explorer.exe"), ("Event Viewer", "eventvwr.exe"), ("Narrator", "narrator.exe"), ("Volume Mixer", "sndvol.exe"),
		("Performance Monitor", "perfmon.exe"), ("Fonts", "fontview.exe"), ("Services", "mmc.exe"), ("Screen Saver", "scrnsave.scr"), ("Snipping Tool", "snippingtool.exe"), ("Help", "winhlp32.exe")
	};

	internal static void Run(AppsDiagnostics.Test t)
	{
		App.ApplyProcessRenderMode(new AppSettings { ProcessSoftwareRender = true });
		PaceDiagnostics.Dress(ShellProfileIds.MacOS, dark: !t.More.Contains("light"));
		System.Windows.Forms.Screen screen = System.Windows.Forms.Screen.PrimaryScreen!;
		if (t.More.Contains("pace"))
		{
			int hz = PaceDiagnostics.Rate(screen.DeviceName);
			List<string> table = new List<string>();
			for (int i = 0; i < 3; i++)
			{
				PaceDiagnostics.Measure(t, PaceDiagnostics.Make(t, "start", screen.Bounds), hz, table);
			}
			return;
		}
		Win7StartMenu.QaWho = ("Alex", Face());
		try
		{
			Press(t);
			Frames.QaHeld = true;
			Motion.QaWindows = true;
			Path(t, screen.Bounds);
			Turns(t, screen.Bounds);
			Films(t, screen.Bounds);
			States(t, screen.Bounds);
			Frames.QaHeld = false;
			Hands(t, screen.Bounds);
		}
		finally
		{
			Frames.QaHeld = false;
			Motion.QaWindows = null;
			GlassBack.QaScreen = null;
			RimBorder.QaScale = 0.0;
			Win7StartMenu.QaWho = null;
		}
	}

	private static ImageSource Face()
	{
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext d = v.RenderOpen())
		{
			d.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xC9, 0x8B, 0x62), Color.FromRgb(0x6B, 0x4A, 0x38), 60.0), null, new Rect(0.0, 0.0, 96.0, 96.0));
		}
		RenderTargetBitmap r = new RenderTargetBitmap(96, 96, 96.0, 96.0, PixelFormats.Pbgra32);
		r.Render(v);
		r.Freeze();
		return r;
	}

	// A Start that nobody sees (Windows keeps it from the screen), with real signs and names, that starts nothing.
	private static Win7StartMenu Made(System.Drawing.Rectangle screen, Action<AppEntry>? started = null)
	{
		string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
		List<AppEntry> all = Programs.Select(p => new AppEntry { Name = p.Name, LaunchPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(system, p.Exe)), TileBrush = Brushes.Transparent }).Where(a => File.Exists(a.LaunchPath)).ToList();
		Win7StartMenu m = new Win7StartMenu(() => all, (a, _) => started?.Invoke(a));
		PaceDiagnostics.Hide(m);
		m.QaPaceReady(screen.Left + screen.Width / 2 - 320, screen.Bottom - 800);
		return m;
	}

	// How long it moves, in ms.
	private static double Finish(int most = 960)
	{
		int n = 0;
		while (Frames.QaMoving > 0 && n < most)
		{
			Frames.QaTurn(Tick);
			n++;
		}
		return n * Tick * 1000.0;
	}

	private static void Turn(double ms)
	{
		for (double left = ms; left > 0.01; left -= Tick * 1000.0)
		{
			Frames.QaTurn(Math.Min(Tick, left / 1000.0));
		}
	}

	// ----- the sign on the bar

	private static void Press(AppsDiagnostics.Test t)
	{
		TaskbarWindow bar = new TaskbarWindow(ShellStyle.Mac ? BarRole.Menu : BarRole.Whole) { Left = -6000.0, Top = -6000.0, Width = 1920.0, Height = 40.0, ShowActivated = false };
		bar.Show();
		t.Rest(150);
		(int lit, int off) = bar.QaPressStart();
		t.Check("press: the sign has its light in the very next picture", lit > 100, $"{lit} points of it are lighter at once, {off} are still when it is let go");
		bar.Close();
	}

	// ----- the way through it

	private static void Path(AppsDiagnostics.Test t, System.Drawing.Rectangle screen)
	{
		List<string> started = new List<string>();
		Win7StartMenu? menu = null;
		Win7StartMenu m = menu = Made(screen, a => started.Add($"{a.Name} seen {Bloom.Around(menu!.QaRoot, null)?.Seen ?? 1.0:0.00} moving {Frames.QaMoving}"));

		// open
		m.QaPaceOpen();
		m.UpdateLayout();
		byte start = Edge(m);
		double opaque = -1.0, written = -1.0, at = 0.0, most = 0.0;
		while (Frames.QaMoving > 0 && at < 2000.0)
		{
			Frames.QaTurn(Tick);
			at += Tick * 1000.0;
			(double wide, _, _, double seen) = Bloom.Around(m.QaRoot, null) ?? (1.0, 1.0, default, 1.0);
			most = Math.Max(most, wide);
			opaque = opaque < 0.0 && seen > 0.985 ? at : opaque;
			written = written < 0.0 && m.QaPage.Opacity > 0.90 ? at : written;
		}
		t.Check("open: the body can be read on within 60 ms", opaque is > 0.0 and <= 60.5, $"{opaque:0} ms; what is written stands at {written:0} ms, all rests at {at:0} ms, never larger than {most:0.000}");
		t.Check("open: its body is drawn smaller first", start == 0 && Edge(m) > 200, $"at its left edge {start}, then {Edge(m)} of 255");
		m.Dismiss("test", instant: true);

		// type
		m.QaPaceOpen();
		Turn(17.0);
		double grown = Bloom.Around(m.QaRoot, null)?.Wide ?? 1.0;
		List<double> cost = new List<double>();
		string typed = "";
		foreach (string letter in new[] { "c", "h", "a" })
		{
			long from = Stopwatch.GetTimestamp();
			m.QaLetter(letter);
			m.UpdateLayout();
			cost.Add(Stopwatch.GetElapsedTime(from).TotalMilliseconds);
			typed += letter;
			t.Check($"type: \"{typed}\" stands in the field while it grows", m.QaTyped == typed && m.QaRows > 0, $"{m.QaRows} results, {cost[^1]:0.0} ms, size {Bloom.Around(m.QaRoot, null)?.Wide ?? 1.0:0.000}");
			Turn(17.0);
		}
		Finish();
		t.Check("type: nothing is lost when it stands", m.QaTyped == "cha" && grown < 0.999 && m.QaMarks().Length == 1, $"\"{m.QaTyped}\", the first result is marked: {string.Join(", ", m.QaMarks())}");

		// launch
		string first = m.QaMarks().FirstOrDefault().Name ?? "";
		m.QaHit(Key.Enter);
		t.Check("launch: the program is started before anything moves", started.Count == 1 && started[0].EndsWith("seen 1.00 moving 0", StringComparison.Ordinal), string.Join(" | ", started));
		t.Check("launch: from then on the mouse reaches what lies behind", Bloom.QaPasses(m.QaRoot) && !m.QaRoot.IsHitTestVisible);
		t.Check("launch: its row blinks", m.QaMarks().Length == 0 && Frames.QaMoving > 0);
		m.QaHit(Key.Enter);
		m.QaHit(Key.Enter);
		t.Check("launch: pressing on starts nothing twice", started.Count == 1, started.Count.ToString());
		double dark = 0.0;
		while (m.QaMarks().Length == 0 && m.IsVisible && dark < 500.0)
		{
			Frames.QaTurn(Tick);
			dark += Tick * 1000.0;
		}
		double gone = Until(() => !m.IsVisible);
		t.Check("launch: it leaves after one blink", dark is > 40.0 and < 80.0 && !m.IsVisible && gone < 260.0, $"dark for {dark:0} ms, gone {gone:0} ms later, \"{first}\"");

		// select
		m.QaPaceOpen();
		Finish();
		m.QaHit(Key.Down);
		(string Name, double Light, bool Strong)[] one = m.QaMarks();
		m.QaHit(Key.Right);
		(string Name, double Light, bool Strong)[] two = m.QaMarks();
		t.Check("select: a key moves the mark in one picture", one.Length == 1 && two.Length == 1 && one[0].Name != two[0].Name && two[0] is { Light: 1.0, Strong: true } && Frames.QaMoving == 0, string.Join(", ", one) + " then " + string.Join(", ", two));
		m.QaPoint(4);
		Turn(25.0);
		(string Name, double Light, bool Strong)[] three = m.QaMarks();
		t.Check("select: the mouse takes the same mark over", three.Count(x => x.Light == 1.0) == 1 && three.Any(x => x is { Light: 1.0, Strong: false }) && Frames.QaMoving == 1 && three.Length == 2, string.Join(", ", three));
		double fades = Finish();
		m.QaHit(Key.Right);
		t.Check("select: and a key goes on from there", m.QaMarks() is [{ Strong: true }] && fades is > 100.0 and < 400.0, string.Join(", ", m.QaMarks()) + $"; the old mark was gone after {fades:0} ms");
		Brush? power = m.QaPower(byKey: true), passed = m.QaPower(byKey: false);
		t.Check("select: the power button has the same two marks", power == MacTokens.Now.Wash2 && passed == MacTokens.Now.Wash1, $"{power} by key, {passed} under the mouse");

		// close (what goes along with it, its shadow, is told the same as here)
		List<double> light = new List<double>();
		Bloom.Around(m.QaRoot, () =>
		{
			if (m.IsVisible)
			{
				light.Add(Bloom.Around(m.QaRoot, null)?.Seen ?? -1.0);
			}
		});
		bool leaves = Bloom.Leaving((FrameworkElement)m.QaBody);
		m.QaHit(Key.Escape);
		t.Check("close: the next click goes through at once", Bloom.QaPasses(m.QaRoot) && Bloom.Going(m.QaRoot));
		t.Check("close: for what opens over it, it is on its way out", !leaves && Bloom.Leaving((FrameworkElement)m.QaBody));
		gone = Until(() => !m.IsVisible);
		t.Check("close: it is gone in time", !m.IsVisible && gone < 260.0, $"{gone:0} ms");
		t.Check("close: its shadow does not come back before its window goes", light.Count > 2 && light[^1] == 0.0 && light.Zip(light.Skip(1), (a, b) => b - a).Max() <= 0.0, string.Join(" ", light.Select(l => l.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture))));
		m.QaPaceOpen();
		t.Check("close: opened again it takes clicks", !Bloom.QaPasses(m.QaRoot) && m.QaRoot.IsHitTestVisible && m.QaTyped.Length == 0 && !Bloom.Leaving((FrameworkElement)m.QaBody));
		Finish();
		t.Check("close: and it stands there whole", Bloom.Around(m.QaRoot, null) is { Seen: 1.0 } && m.QaRoot.Opacity == 1.0);

		// with less motion: the same, without a place that changes
		Motion.QaWindows = false;
		m.Dismiss("test", instant: true);
		m.QaPaceOpen();
		Turn(33.0);
		(double Wide, double High, Point From, double Seen)? half = Bloom.Around(m.QaRoot, null);
		bool still = half is null or { Wide: 1.0, High: 1.0 } && ((RimBorder)m.QaBody).QaGrown is not { } g || g.Width >= m.QaBody.ActualWidth - 0.01;
		t.Check("less motion: it stands where it will be, and comes by its light", still, $"{half}");
		Finish();
		m.QaHit(Key.Down);
		started.Clear();
		m.QaHit(Key.Enter);
		t.Check("less motion: nothing blinks", started.Count == 1 && m.QaMarks().Length == 1);
		gone = Until(() => !m.IsVisible);
		t.Check("less motion: it is gone in time", !m.IsVisible && gone < 200.0, $"{gone:0} ms");
		Motion.QaWindows = true;
		Motion.Mode = MotionMode.Off;
		m.QaPaceOpen();
		t.Check("without motion: it is there, and gone, at once", m.IsVisible && Frames.QaMoving == 0);
		m.QaHit(Key.Escape);
		t.Check("without motion: closed", !m.IsVisible);
		Motion.Mode = MotionMode.Fast;
		m.AllowClose = true;
		m.Close();
	}

	// What a quick hand does in between: another view while it grows, a folder, the mouse that is off a row that blinks, Start called again
	// while it blinks.
	private static void Turns(AppsDiagnostics.Test t, System.Drawing.Rectangle screen)
	{
		List<string> started = new List<string>();
		Win7StartMenu m = Made(screen, a => started.Add(a.Name));
		m.QaPaceOpen();
		Turn(17.0);
		m.QaAll();
		Turn(8.0);
		m.QaAll();
		Turn(8.0);
		m.QaAll();
		m.UpdateLayout();
		Finish();
		(double list, double aside, double page) = m.QaStands();
		t.Check("all apps: called while it grows, and back, and again, it stands whole", m.QaRows >= 10 && (list, aside, page) == (1.0, 0.0, 1.0) && Bloom.Around(m.QaRoot, null) is { Wide: 1.0, Seen: 1.0 }, $"{m.QaRows} rows, list {list:0.00}, {aside:0.0} aside, page {page:0.00}");
		(int before, int open, int after) = m.QaFolder();
		t.Check("all apps: a folder opens in its place, and closes", open > before && after == before && m.IsOpen && started.Count == 0, $"{before}, {open}, {after} rows");
		m.QaPoint(1);
		m.QaTake(1);
		Turn(20.0);
		m.QaAway(1);   // (from that moment the mouse is on what lies behind)
		double gone = Until(() => !m.IsVisible);
		m.QaPaceOpen();
		Finish();
		m.QaAll();
		Finish();
		t.Check("all apps: what was started is not marked any more the next time", started.Count == 1 && gone < 260.0 && m.QaMarks().Length == 0, $"{started.Count} started; marked: {string.Join(", ", m.QaMarks())}");
		m.QaPoint(1);
		m.QaTake(1);
		Turn(20.0);
		m.QaPaceOpen();
		(double wide, _, _, double seen) = Bloom.Around(m.QaRoot, null) ?? (1.0, 1.0, default, 1.0);
		t.Check("launch: called again while the row blinks it is still there", m.IsOpen && wide == 1.0 && seen == 1.0 && m.QaRoot.IsHitTestVisible && !Bloom.QaPasses(m.QaRoot), $"size {wide:0.000}, seen {seen:0.00}");
		Finish();
		t.Check("close: a press outside soon after it was called is not lost", Win7StartMenu.Grace == 120, $"{Win7StartMenu.Grace} ms");
		t.Check("launch: and stays, and nothing in it is marked", m.IsOpen && m.QaMarks().Length == 0 && m.QaPage.Opacity == 1.0, string.Join(", ", m.QaMarks()));

		// closed and called again on its way: from one picture to the next neither its size nor its light jumps
		(double Size, double Light) Now() => Bloom.Around(m.QaRoot, null) is (double w, _, _, double s) ? (w, s) : (1.0, 1.0);
		const double shot = 1000.0 / 144.0;
		List<string> jumps = new List<string>(), ways = new List<string>();
		foreach (double part in new[] { 0.25, 0.50, 0.75 })
		{
			m.Dismiss("test", instant: true);
			m.QaPaceOpen();
			(double Size, double Light) was = Now(), now = was;
			double begin = was.Size;
			void Next()
			{
				was = now;
				Turn(shot);
				now = Now();
			}
			void Seen(string what, double speed, double light)
			{
				(double v, double l) = (now.Size - was.Size, now.Light - was.Light);
				ways.Add($"{speed * 1000.0:0.0} to {v * 1000.0:0.0}");
				if (Math.Abs(v - speed) > 0.003 || Math.Abs(l) > Math.Abs(light) + 0.20 || Math.Abs(v) > 0.012)
				{
					jumps.Add($"{what} at {part:0%}: size {was.Size:0.0000} to {now.Size:0.0000} after {speed:0.0000}, light {was.Light:0.00} to {now.Light:0.00}");
				}
			}
			for (int i = 0; i < 200 && now.Size < begin + (1.0 - begin) * part; i++)
			{
				Next();
			}
			(double speed, double light) = (now.Size - was.Size, now.Light - was.Light);
			m.Dismiss("test");
			if (Now() != now)
			{
				jumps.Add($"closed at {part:0%}: {now} to {Now()} in the same picture");
			}
			Next();
			Seen("closed", speed, light);
			Next();
			(speed, light) = (now.Size - was.Size, now.Light - was.Light);
			m.QaPaceOpen();
			if (Now() != now)
			{
				jumps.Add($"called again at {part:0%}: {now} to {Now()} in the same picture");
			}
			Next();
			Seen("called again", speed, light);
			Finish();
			if (!m.IsOpen || Now() != (1.0, 1.0))
			{
				jumps.Add($"at {part:0%} it does not stand in the end");
			}
		}
		t.Check("turn round: at 25, 50 and 75 % nothing jumps", jumps.Count == 0, jumps.Count > 0 ? string.Join(" | ", jumps) : "thousandths of its size a picture, before and after: " + string.Join(", ", ways));

		// and it keeps nothing
		long Kept()
		{
			for (int i = 0; i < 25; i++)
			{
				m.QaPaceOpen();
				Turn(40.0);
				m.QaAll();
				m.QaLetter("m");
				Finish();
				m.QaPoint(0);
				m.Dismiss("test");
				Until(() => !m.IsVisible);
			}
			t.Rest(100);
			GC.Collect();
			GC.WaitForPendingFinalizers();
			return GC.GetTotalMemory(true);
		}
		Kept();
		long first = Kept(), then = Kept();
		t.Check("memory: 25 more openings keep nothing", then - first < 200_000, $"{first / 1024} KB, then {then / 1024} KB; {Frames.QaMoving} things still move");
		m.AllowClose = true;
		m.Close();
	}

	// How much there is of the panel 4 inside its left edge, half way down.
	private static byte Edge(Win7StartMenu m)
	{
		BitmapSource b = Shot(m, 1.0);
		byte[] p = new byte[4];
		b.CopyPixels(new Int32Rect((int)Win7StartMenu.QaBand + 4, b.PixelHeight / 2, 1, 1), p, 4, 0);
		return p[3];
	}

	private static double Until(Func<bool> done)
	{
		double ms = 0.0;
		while (!done() && ms < 1500.0)
		{
			Frames.QaTurn(Tick);
			ms += Tick * 1000.0;
		}
		return ms;
	}

	// ----- pictures

	private static BitmapSource Shot(Win7StartMenu m, double k, double scale = 1.0)
	{
		RenderTargetBitmap r = new RenderTargetBitmap((int)Math.Ceiling(m.ActualWidth * k * scale), (int)Math.Ceiling(m.ActualHeight * k * scale), 96.0 * k * scale, 96.0 * k * scale, PixelFormats.Pbgra32);
		r.Render((Visual)m.Content);
		r.Freeze();
		return r;
	}

	private static Brush Ground() => new LinearGradientBrush(Color.FromRgb(0x2E, 0x5E, 0x9E), Color.FromRgb(0xF2, 0xB4, 0x7C), 70.0);

	private static void Sheet(AppsDiagnostics.Test t, string name, List<(string Words, BitmapSource Picture)> all, int across)
	{
		double cw = all.Max(a => a.Picture.PixelWidth) + 8.0, ch = all.Max(a => a.Picture.PixelHeight) + 20.0;
		int down = (all.Count + across - 1) / across;
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext d = v.RenderOpen())
		{
			d.DrawRectangle(Ground(), null, new Rect(0.0, 0.0, cw * across, ch * down));
			for (int i = 0; i < all.Count; i++)
			{
				BitmapSource b = all[i].Picture;
				d.DrawImage(b, new Rect(i % across * cw + 4.0, i / across * ch + 18.0, b.PixelWidth, b.PixelHeight));
				d.DrawText(new FormattedText(all[i].Words, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12.0, Brushes.White, 1.0), new Point(i % across * cw + 10.0, i / across * ch + 3.0));
			}
		}
		RenderTargetBitmap r = new RenderTargetBitmap((int)(cw * across), (int)(ch * down), 96.0, 96.0, PixelFormats.Pbgra32);
		r.Render(v);
		t.Save(r, name);
	}

	private static void Films(AppsDiagnostics.Test t, System.Drawing.Rectangle screen)
	{
		const double k = 0.42;
		Win7StartMenu m = Made(screen);
		List<(string, BitmapSource)> film = new List<(string, BitmapSource)>();
		void Take(string words, params double[] steps)
		{
			double now = 0.0;
			foreach (double ms in steps)
			{
				Turn(ms - now);
				now = ms;
				m.UpdateLayout();
				film.Add(m.IsVisible ? ($"{words} {ms:0} ms", Shot(m, k)) : ($"{words} {ms:0} ms: gone", new RenderTargetBitmap(8, 8, 96.0, 96.0, PixelFormats.Pbgra32)));
			}
		}
		m.QaPaceOpen();
		Take("opens", 0.0, 7.0, 14.0, 21.0, 35.0, 49.0, 63.0, 83.0, 111.0, 146.0, 200.0, 300.0);
		Sheet(t, "film-open", film, 6);
		film.Clear();
		m.Dismiss("test", instant: true);
		m.QaPaceOpen();
		Take("opens", 21.0, 42.0, 63.0);
		m.Dismiss("test");
		Take("turns back", 7.0, 21.0, 35.0, 49.0);
		m.QaPaceOpen();
		Take("turns again", 7.0, 21.0, 42.0, 83.0, 200.0);
		Sheet(t, "film-turn", film, 6);
		film.Clear();
		Finish();
		m.QaHit(Key.Down);
		film.Add(("chosen", Shot(m, k)));
		m.QaHit(Key.Enter);
		Take("started", 7.0, 49.0, 69.0, 83.0, 97.0, 111.0, 125.0, 139.0, 153.0, 167.0, 181.0);
		Sheet(t, "film-launch", film, 6);
		m.AllowClose = true;
		m.Close();
	}

	// Main view with a chosen program, results, and half way open, for each way Windows can be set.
	private static void States(AppsDiagnostics.Test t, System.Drawing.Rectangle screen)
	{
		_ = SystemParameters.HighContrast;
		FieldInfo? contrast = typeof(SystemParameters).GetField("_highContrast", BindingFlags.Static | BindingFlags.NonPublic);   // (only this program is told that it is on)
		foreach ((string name, bool dark, bool solid, bool high, double scale) in new[] { ("dark", true, false, false, 1.0), ("light", false, false, false, 1.0), ("dark-solid", true, true, false, 1.0), ("light-solid", false, true, false, 1.0), ("contrast", false, false, true, 1.0), ("dark-150", true, false, false, 1.5), ("light-150", false, false, false, 1.5) })
		{
			if (high && contrast == null)
			{
				t.Note("     no picture in high contrast");
				continue;
			}
			if (high)
			{
				contrast!.SetValue(null, true);
			}
			try
			{
				PaceDiagnostics.Dress(ShellProfileIds.MacOS, dark, s => s.PanelGlass = solid ? GlassBack.SolidId : s.PanelGlass);
				RimBorder.QaScale = scale > 1.0 ? scale : 0.0;
				Win7StartMenu m = Made(screen);
				List<(string, BitmapSource)> sheet = new List<(string, BitmapSource)>();
				m.QaPaceOpen();
				Finish();
				m.QaHit(Key.Down);
				m.QaPoint(2);
				m.QaHit(Key.Right);
				m.QaLight(2);
				m.QaTakeGlass();
				m.UpdateLayout();
				sheet.Add((name + ": one chosen by key, one under the mouse", Shot(m, 1.0, scale)));
				m.QaLight(-1);
				m.QaLetter("m");
				Finish();
				m.UpdateLayout();
				sheet.Add((name + ": results", Shot(m, 1.0, scale)));
				if (scale > 1.0)
				{
					sheet.RemoveAt(1);
				}
				Sheet(t, "start-" + name, sheet, sheet.Count);
				t.Check("picture: " + name, m.IsVisible, $"glass={((RimBorder)m.QaBody).HasPane} contrast={MacTokens.Now.Contrast}");
				m.AllowClose = true;
				m.Close();
			}
			finally
			{
				RimBorder.QaScale = 0.0;
				if (high)
				{
					contrast!.SetValue(null, false);
				}
			}
		}
		PaceDiagnostics.Dress(ShellProfileIds.MacOS, dark: true);
	}

	// ----- with the real pictures of the screen: letters that come while it grows, and twenty openings

	private static void Hands(AppsDiagnostics.Test t, System.Drawing.Rectangle screen)
	{
		Win7StartMenu m = Made(screen);
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		List<double> keys = new List<double>(), opens = new List<double>(), works = new List<double>();
		List<(long From, int Left)> waits = new List<(long, int)>();
		long asked = 0L;
		TimeSpan last = TimeSpan.MinValue;
		void Seen(object? _, EventArgs e)
		{
			TimeSpan now = ((RenderingEventArgs)e).RenderingTime;
			if (now == last)
			{
				return;
			}
			last = now;
			if (asked != 0L)
			{
				opens.Add(Stopwatch.GetElapsedTime(asked).TotalMilliseconds);
				asked = 0L;
			}
			// (the picture that is begun now has the letter in it, and the one after it tells when that was drawn)
			for (int i = waits.Count - 1; i >= 0; i--)
			{
				(long from, int left) = waits[i];
				if (left == 0)
				{
					keys.Add(Stopwatch.GetElapsedTime(from).TotalMilliseconds);
					waits.RemoveAt(i);
				}
				else
				{
					waits[i] = (from, left - 1);
				}
			}
		}
		m.QaPaceOpen();
		t.Rest(400);
		m.Dismiss("test");
		t.Rest(300);
		CompositionTarget.Rendering += Seen;
		int whole = 0;
		for (int i = 0; i < 20; i++)
		{
			long called = asked = Stopwatch.GetTimestamp();
			m.QaPaceOpen();
			works.Add(Stopwatch.GetElapsedTime(called).TotalMilliseconds);
			if (i % 2 == 0)
			{
				System.Threading.Tasks.Task hand = System.Threading.Tasks.Task.Run(() =>
				{
					foreach (string letter in new[] { "p", "a", "i" })
					{
						System.Threading.Thread.Sleep(30);
						long at = Stopwatch.GetTimestamp();
						ui.BeginInvoke(DispatcherPriority.Input, (Action)delegate
						{
							m.QaLetter(letter);
							waits.Add((at, 1));
						});
					}
				});
				t.Until(() => hand.IsCompleted && Frames.QaMoving == 0 && waits.Count == 0, 1500);
				whole += m.QaTyped == "pai" ? 1 : 0;
			}
			else
			{
				t.Until(() => Frames.QaMoving == 0, 1500);
			}
			t.Rest(60);
			m.Dismiss("test");
			t.Until(() => !m.IsVisible, 1500);
			t.Rest(60);
		}
		CompositionTarget.Rendering -= Seen;
		static string Of(List<double> all, out double middle, out double late)
		{
			double[] s = all.OrderBy(x => x).ToArray();
			(middle, late) = s.Length == 0 ? (999.0, 999.0) : (s[s.Length / 2], s[Math.Min(s.Length - 1, (int)(s.Length * 0.95))]);
			return $"{s.Length} times, middle {middle:0.0} ms, 95 % {late:0.0}, longest {(s.Length == 0 ? 0.0 : s[^1]):0.0}";
		}
		string first = Of(opens, out double mid, out double slow);
		t.Check("open: first picture", mid <= 23.0 && slow < 45.0, first + "; its own work: " + Of(works, out _, out _));
		string key = Of(keys, out double typed, out _);
		t.Check("type: from the key to its picture, while it grows", typed < 50.0 && keys.Count == 30, key);
		t.Check("type: no letter was lost", whole == 10, $"{whole} of 10 words are whole");
		m.QaPaceOpen();
		(double busy, string what) = QuietCount.During(1200, 1000);
		t.Check("at rest: open, it does nothing", m.IsOpen && busy < 40.0, $"{busy:0} a second: {what}");
		m.Dismiss("test");
		(busy, what) = QuietCount.During(1200, 1000);
		t.Check("at rest: closed, it does nothing", !m.IsVisible && busy < 40.0, $"{busy:0} a second: {what}");
		m.AllowClose = true;
		m.Close();
	}
}

public sealed partial class Win7StartMenu
{
	internal FrameworkElement QaRoot => _root;

	internal FrameworkElement QaPage => _page!;

	internal Border QaBody => _glassOuter;

	internal string QaTyped => _search.Text;

	internal int QaRows => ListRows().Count;

	internal void QaLetter(string letter) => TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, _search, letter));

	internal void QaHit(Key key) => OnPreviewKey(this, new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this)!, Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });

	// As the mouse does it, without a mouse.
	internal void QaPoint(int row) => Select(Zone.Left, ListRows()[row], byKeyboard: false);

	// What marks the power button, chosen by key or under the mouse.
	internal Brush? QaPower(bool byKey)
	{
		Select(Zone.PowerArrow, _powerArrow, byKey);
		return (_powerArrow.Template?.FindName("HotLayer", _powerArrow) as Border)?.Background;
	}

	internal void QaTake(int row) => ActivateRow(ListRows()[row]);

	internal void QaAway(int row) => ListRows()[row].RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseLeaveEvent });

	internal void QaAll() => ToggleAllPrograms();

	internal (double List, double Aside, double Page) QaStands() => (_progScroll.Opacity, Math.Abs(Bloom.Aside(_progScroll.RenderTransform).X), _page!.Opacity);

	// The rows before a folder is opened, with it open, and after.
	internal (int Before, int Open, int After) QaFolder()
	{
		int before = ListRows().Count;
		TreeNode folder = _allNodes.First(n => n.Folder != null && n.Children is { Count: > 0 });
		ToggleFolder(folder, expand: null, bringIntoView: false);
		int open = ListRows().Count;
		ToggleFolder(folder, expand: null, bringIntoView: false);
		return (before, open, ListRows().Count);
	}

	// One more that looks as if the mouse were over it (-1: none), for a picture of both marks.
	internal void QaLight(int row)
	{
		foreach (W7Row r in ListRows())
		{
			if (!ReferenceEquals(r, _sel))
			{
				r.SetHot(row >= 0 && ReferenceEquals(r, ListRows()[row]), animate: false);
			}
		}
	}

	internal (string Name, double Light, bool Strong)[] QaMarks() => ListRows().Concat(_placeRows).Append(_cmdRow).Where(r => r.HotLayer is { Opacity: > 0.0 }).Select(r => (r.Text, Math.Round(r.HotLayer!.Opacity, 3), ReferenceEquals(r.HotLayer.Background, TryFindResource("W7.ChosenFill")))).ToArray();
}

public partial class TaskbarWindow
{
	// How many points of the sign's place are another colour right after it is pressed, and after it was let go.
	internal (int Lit, int Off) QaPressStart()
	{
		byte[] Look()
		{
			StartButton.UpdateLayout();
			RenderTargetBitmap r = new RenderTargetBitmap((int)StartButton.ActualWidth, (int)StartButton.ActualHeight, 96.0, 96.0, PixelFormats.Pbgra32);
			DrawingVisual v = new DrawingVisual();
			using (DrawingContext d = v.RenderOpen())
			{
				d.DrawRectangle(new VisualBrush(StartButton) { Stretch = Stretch.None }, null, new Rect(0.0, 0.0, StartButton.ActualWidth, StartButton.ActualHeight));
			}
			r.Render(v);
			byte[] p = new byte[r.PixelWidth * r.PixelHeight * 4];
			r.CopyPixels(p, r.PixelWidth * 4, 0);
			return p;
		}
		static int Apart(byte[] a, byte[] b) => Enumerable.Range(0, a.Length / 4).Count(i => Math.Abs(a[i * 4 + 3] - b[i * 4 + 3]) > 3 || Math.Abs(a[i * 4] - b[i * 4]) > 3);
		byte[] rest = Look();
		MouseButtonEventArgs e = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = PreviewMouseLeftButtonDownEvent };
		OnStartBtnDown(StartButton, e);
		byte[] down = Look();
		OnStartBtnUp(StartButton, e);
		return (Apart(rest, down), Apart(rest, Look()));
	}
}
