#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// --appstest <folder> springs [names]: every movement of the macOS style in its new design, turned round at 25, 50 and 75 % of its
// way, both while it comes and while it goes: its place and its speed do not jump, and it ends where it belongs. Then the same with
// reduced motion, ours and Windows', and with Windows' switch turned in the middle: nothing is ever seen between two places. No
// picture of the screen drives this: the test itself says how much time passes, so a busy PC changes nothing.
internal static class SpringDiagnostics
{
	// One thing that goes there and back. Place: where it is or how large it is, one number. Light: how much of it is seen.
	internal sealed record Way(string Name, Action There, Action Back, Func<double> Place, Func<double>? Light = null)
	{
		internal Action? Ready { get; init; }   // before it, and again with each kind of motion

		internal bool Anew { get; init; }   // each way shows something else, which begins to be seen from nothing

		internal Action? Shut { get; init; }
	}

	private const double Tick = 1.0 / 480.0, Tiny = 0.00001;

	internal static void Run(AppsDiagnostics.Test t)
	{
		App.ApplyProcessRenderMode(new AppSettings { ProcessSoftwareRender = true });
		PaceDiagnostics.Dress(ShellProfileIds.MacOS, dark: !t.More.Contains("light"));
		Motion.QaWindows = true;
		Frames.QaHeld = true;
		try
		{
			t.Check("the new design is on", MacTokens.NewNow && Motion.Mode == MotionMode.Fast && Motion.AllowScale);
			Engine(t);
			t.Note($"{"",-34}{"way",16}{"comes",8}{"goes",8}   speed and place where it turned");
			foreach (Func<IEnumerable<Way>> some in new Func<IEnumerable<Way>>[] { () => Panels(t), () => Start(t), () => Bar(t), () => Settings(t), () => Search(t), () => Tile(t), () => Card(t) })
			{
				try
				{
					foreach (Way w in some())
					{
						if (t.More.Length > 0 && !t.More.Contains("light") && !t.More.Any(m => w.Name.Contains(m, StringComparison.Ordinal)))
						{
							w.Shut?.Invoke();
							continue;
						}
						try
						{
							Turns((n, good, said) => t.Check(n, good, said), w);
							Less((n, good, said) => t.Check(n, good, said), w);
						}
						catch (Exception ex)
						{
							t.Check(w.Name, false, ex.ToString());
						}
						Plain();
						w.Shut?.Invoke();
					}
				}
				catch (Exception ex)
				{
					t.Check("a group of movements", false, ex.ToString());
				}
				Plain();
			}
			Moving(t);
			Scrolling(t);
			Menus(t);
			Halves(t);
			Unfolds(t);
			Shadow(t);
			Others(t);
			Film(t);
		}
		finally
		{
			Frames.QaHeld = false;
			Motion.QaWindows = null;
			GlassBack.QaScreen = null;
		}
	}

	// For the tests of files and of the calculator, which have windows of their own: these ways turned round, and with less motion.
	internal static void Ways(Action<string, bool, string> check, IEnumerable<Way> ways)
	{
		if (!MacTokens.NewNow)
		{
			return;   // (only the new design has the named springs)
		}
		MotionMode was = Motion.UserMode;
		bool? windows = Motion.QaWindows;
		Plain();
		Frames.QaHeld = true;
		try
		{
			foreach (Way w in ways)
			{
				Turns(check, w);
				Less(check, w);
				Plain();
				w.Shut?.Invoke();
			}
		}
		finally
		{
			Frames.QaHeld = false;
			(Motion.Mode, Motion.QaWindows) = (was, windows);
		}
	}

	private static void Plain()
	{
		Motion.Mode = MotionMode.Fast;
		Motion.QaWindows = true;
	}

	// ----- turning round

	private static List<(double Place, double Light)> Follow(Way w)
	{
		List<(double, double)> way = new List<(double, double)> { (w.Place(), w.Light?.Invoke() ?? 1.0) };
		for (int i = 0; i < 1500 && Frames.QaMoving > 0; i++)
		{
			Frames.QaTurn(Tick);
			way.Add((w.Place(), w.Light?.Invoke() ?? 1.0));
		}
		return way;
	}

	private static void Turns(Action<string, bool, string> check, Way w)
	{
		w.Ready?.Invoke();
		w.There();
		List<(double Place, double Light)> there = Follow(w);
		double open = w.Place();
		w.Back();
		List<(double Place, double Light)> back = Follow(w);
		double shut = w.Place();
		if (Frames.QaMoving > 0)
		{
			check(w.Name + ": comes to rest", false, $"{Frames.QaMoving} still move");
			return;
		}
		// (the last one may be the rest after it, as of a panel that is gone)
		there.RemoveAt(there.Count - 1);
		back.RemoveAt(back.Count - 1);
		// (and of something that is seen no more its place does not matter)
		back = back.Take(back.FindLastIndex(p => p.Light > 0.0) + 1).ToList();
		bool gone = (w.Light?.Invoke() ?? 1.0) == 0.0;
		if (there.Count < 10 || back.Count < 10)
		{
			check(w.Name + ": moves", false, $"{there.Count} and {back.Count} steps");
			return;
		}
		bool ok = true;
		string said = "";
		foreach (bool going in new[] { false, true })
		{
			List<(double Place, double Light)> way = going ? back : there;
			(Action go, Action turn) = going ? (w.Back, w.There) : (w.There, w.Back);
			double first = way[0].Place, range = Math.Abs(way[^1].Place - first), fastest = 0.0;
			for (int i = 1; i < way.Count; i++)
			{
				fastest = Math.Max(fastest, Math.Abs(way[i].Place - way[i - 1].Place) / Tick);
			}
			if (going)
			{
				w.There();
				Follow(w);
			}
			foreach (double part in new[] { 0.25, 0.50, 0.75 })
			{
				go();
				int n = way.FindIndex(p => Math.Abs(p.Place - first) >= part * range);
				for (int i = 0; i < n; i++)
				{
					Frames.QaTurn(Tick);
				}
				double a = w.Place();
				Frames.QaTurn(Tiny);
				double b = w.Place(), seen = w.Light?.Invoke() ?? 1.0;
				turn();
				double c = w.Place(), still = w.Light?.Invoke() ?? 1.0;
				Frames.QaTurn(Tiny);
				double d = w.Place(), before = (b - a) / Tiny, after = (d - c) / Tiny;
				bool good = Math.Abs(c - b) <= 0.0001 * range && Math.Abs(after - before) <= 0.06 * fastest && (w.Anew || Math.Abs(still - seen) < 0.0001);
				List<(double Place, double Light)> rest = Follow(w);
				double most = 0.0;
				for (int i = 1; i < rest.Count - 1; i++)
				{
					most = Math.Max(most, Math.Abs(rest[i].Place - rest[i - 1].Place));
				}
				bool ends = Frames.QaMoving == 0 && (!going && gone || Math.Abs(w.Place() - (going ? open : shut)) < 1e-9) && most < 0.12 * range;
				ok &= good && ends;
				said += good && ends ? $" {before / range:0.0}" : $" [{(going ? "going" : "coming")} {part:0.00}: place {b:0.0000} -> {c:0.0000}, speed {before:0.00} -> {after:0.00} of {fastest:0.00}, light {seen:0.00} -> {still:0.00}, ends {w.Place():0.0000} for {(going ? open : shut):0.0000}, step {most / range:0.00}]";
				// (from where it began, for the next one)
				if (going != (Math.Abs(part - 0.75) < 0.01))
				{
					continue;
				}
			}
			if (going)
			{
				w.Back();
				Follow(w);
			}
		}
		double Ms(List<(double Place, double Light)> way)
		{
			double end = way[^1].Place, range = Math.Abs(end - way[0].Place);
			return (way.FindLastIndex(p => Math.Abs(p.Place - end) > 0.02 * range) + 1) * Tick * 1000.0;
		}
		check($"{w.Name,-34}", ok, $"{there[0].Place,8:0.###} ->{there[^1].Place,7:0.###}{Ms(there),5:0} ms{Ms(back),5:0} ms  {said}");
	}

	// ----- with less motion

	private static void Less(Action<string, bool, string> check, Way w)
	{
		string said = "";
		bool ok = true;
		foreach (bool windows in new[] { false, true })
		{
			Plain();
			(Motion.Mode, Motion.QaWindows) = windows ? (MotionMode.Fast, false) : (MotionMode.Reduced, true);
			ok &= Motion.Still && Motion.Mode == MotionMode.Reduced;
			w.Ready?.Invoke();
			foreach (bool going in new[] { false, true })
			{
				(going ? w.Back : w.There)();
				List<(double Place, double Light)> way = Follow(w);
				double ms = (way.Count - 1) * Tick * 1000.0, at = way[Math.Min(1, way.Count - 1)].Place;   // (where it is in its first picture)
				bool still = way.Count < 3 || way.Skip(1).Take(way.Count - 2).All(p => Math.Abs(p.Place - at) < 1e-9), even = w.Light == null || way.Zip(way.Skip(1)).Take(Math.Max(0, way.Count - 2)).All(p => going && !w.Anew ? p.Second.Light <= p.First.Light + 1e-9 : p.Second.Light >= p.First.Light - 1e-9);
				bool good = still && even && ms <= 126.0;
				ok &= good;
				said += good ? $" {ms:0}" : $" [{(windows ? "Windows'" : "ours")} {(going ? "going" : "coming")}: {ms:0} ms, still {still} ({way.Min(p => p.Place):0.000} to {way.Max(p => p.Place):0.000}), even {even}]";
			}
		}
		// Windows' switch turned while it moves
		foreach (bool going in new[] { false, true })
		{
			Plain();
			w.Ready?.Invoke();
			if (going)
			{
				w.There();
				Follow(w);
			}
			(going ? w.Back : w.There)();
			for (int i = 0; i < 24; i++)
			{
				Frames.QaTurn(Tick);
			}
			Motion.QaWindows = false;
			Frames.QaTurn(Tick);
			double at = w.Place();
			List<(double Place, double Light)> way = Follow(w);
			bool still = way.Count < 3 || way.Take(way.Count - 1).All(p => Math.Abs(p.Place - at) < 1e-9);
			ok &= still && Frames.QaMoving == 0;
			said += still ? "" : $" [turned off while {(going ? "going" : "coming")}: {way.Min(p => p.Place):0.000} to {way.Max(p => p.Place):0.000}]";
			Plain();
			if (!going)
			{
				w.Back();
				Follow(w);
			}
		}
		check($"{w.Name,-34}", ok, "less motion, ms of its fades:" + said);
	}

	// ----- what moves

	private static IEnumerable<Way> Panels(AppsDiagnostics.Test t)
	{
		System.Drawing.Rectangle screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
		foreach (string name in new[] { "actioncenter", "clock", "volume", "network", "level", "mode", "switcher", "start" })
		{
			PaceDiagnostics.Surface s = PaceDiagnostics.Make(t, name, screen);
			// once: everything is made and laid out
			s.Open();
			t.Rest(200);
			Finish();
			FrameworkElement? root = Bloom.QaIn(s.Of);
			if (root == null)
			{
				t.Check(name, false, "nothing in it moves");
				continue;
			}
			s.Close();
			Finish();
			if (s.Of is LevelCard level)
			{
				s.Open();
				Finish();
				yield return new Way("the level, set by a key", () => level.ShowVolume(90, false), () => level.ShowVolume(62, false), () => level.QaLevel);
				s.Close();
				Finish();
			}
			yield return new Way("panel: " + name, s.Open, s.Close, () => Bloom.Around(root, null)!.Value.Wide, () => Math.Min(root.Opacity, Bloom.Around(root, null)!.Value.Seen)) { Shut = s.Of.Close };
		}
	}

	private static void Finish()
	{
		for (int i = 0; i < 2000 && Frames.QaMoving > 0; i++)
		{
			Frames.QaTurn(Tick);
		}
	}

	private static IEnumerable<Way> Start(AppsDiagnostics.Test t)
	{
		PaceDiagnostics.Surface s = PaceDiagnostics.Make(t, "start", System.Windows.Forms.Screen.PrimaryScreen!.Bounds);
		s.Open();
		t.Rest(200);
		Finish();
		foreach (Way w in ((Win7StartMenu)s.Of).QaWays())
		{
			yield return w;
		}
		s.Of.Close();
	}

	private static IEnumerable<Way> Bar(AppsDiagnostics.Test t)
	{
		string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
		string[] exes = new[] { "explorer.exe", "System32\\notepad.exe", "System32\\mmc.exe", "System32\\cmd.exe", "regedit.exe", "System32\\charmap.exe" }.Select(n => System.IO.Path.Combine(win, n)).ToArray();
		TaskbarWindow bar = new TaskbarWindow(BarRole.Dock) { Left = -6000.0, Top = -6000.0, Width = 1920.0, Height = 90.0, ShowActivated = false };
		bar.Show();
		bar.QaLookStrip(1920.0, exes, out _, out _);
		t.Rest(150);
		Finish();
		foreach (Way w in bar.QaWays())
		{
			yield return w;
		}
		bar.QaThrow(t);
		foreach (int open in new[] { 1, 2 })   // (not running, and running)
		{
			string hops = bar.QaHop(open);
			Motion.QaWindows = false;
			string twice = bar.QaPulse(open);
			Plain();
			t.Check("dock: a program that starts, " + open, hops.Length == 0 && twice.Length == 0, hops + " " + twice);
		}
		bar.Close();
	}

	private static IEnumerable<Way> Settings(AppsDiagnostics.Test t)
	{
		StackPanel on = new StackPanel { Width = 600.0, Height = 400.0 };
		Window w = t.Show(new Window { WindowStyle = WindowStyle.None, Content = on, Background = Brushes.DimGray }, 600.0, 400.0);
		ToggleButton flip = new ToggleButton { Style = (Style)Application.Current.FindResource("Metro81.ToggleSwitch.Mac") };
		WordSwitch words = new WordSwitch(HubPalette.Compute(), "Days", "Hours", false, "A test", delegate { });
		on.Children.Add(flip);
		on.Children.Add(words);
		t.Rest(150);
		Finish();
		yield return new Way("switch", () => flip.IsChecked = true, () => flip.IsChecked = false, () => SwitchMotion.QaState(flip).Place);
		yield return new Way("choice of two words", () => words.IsChecked = true, () => words.IsChecked = false, () => words.QaKnob);
		foreach (Way p in PcSettingsWindow.QaWays(t, on))
		{
			yield return p;
		}
		w.Close();
	}

	private static IEnumerable<Way> Search(AppsDiagnostics.Test t)
	{
		System.Drawing.Rectangle screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
		QuickSearchWindow q = new QuickSearchWindow();
		PaceDiagnostics.Hide(q);
		foreach (Way w in q.QaWays(screen))
		{
			yield return w;
		}
		q.Close();
	}

	private static IEnumerable<Way> Tile(AppsDiagnostics.Test t)
	{
		(Window w, Action open, Action _) = ActionCenter.QaPace(PaceDiagnostics.Hide, System.Windows.Forms.Screen.PrimaryScreen!.Bounds);
		open();
		t.Rest(100);
		Finish();
		yield return ((ActionCenter)w).QaWay();
		w.Close();
	}

	// ----- the engine itself

	// A widget: pressed, and let go of by a hand that still moves.
	private static IEnumerable<Way> Card(AppsDiagnostics.Test t)
	{
		WidgetWindow w = new WidgetWindow(new WidgetItem { Kind = "calendar", Size = "M", Screen = "none" }, WidgetTone.Of(StyleKind.Mac, true));
		System.Drawing.Rectangle home = new System.Drawing.Rectangle(-9000, -9000, 340, 164), there = new System.Drawing.Rectangle(-8700, -8900, 340, 164);
		w.Put(home);
		w.Appear(true);
		t.Rest(60);
		double small = ((ScaleTransform)w.Card.RenderTransform).ScaleX, seen = w.Card.Opacity;
		Finish();
		t.Check("a widget comes", small == 0.90 && seen == 0.0 && w.Card.Opacity == 1.0 && ((ScaleTransform)w.Card.RenderTransform).ScaleX == 1.0, $"from {small:0.00} and {seen:0.00} of its light");
		yield return new Way("a widget that is pressed", () => w.Card.Press(new Point(170.0, 80.0)), () => w.Card.Press(null), () => w.Card.RenderTransform?.Value.M11 ?? 1.0);
		w.QaThrow(1400.0, 0.0);
		w.Slide(there);
		double fast = w.QaOnWay.Fast, most = -9000.0;
		for (int i = 0; i < 1500 && Frames.QaMoving > 0; i++)
		{
			Frames.QaTurn(Tick);
			most = Math.Max(most, w.QaOnWay.X);
		}
		bool settled = w.QaAt == there;
		Motion.QaWindows = false;
		w.Slide(home);
		bool once = w.QaAt == home && Frames.QaMoving == 0;
		Plain();
		t.Check("a widget that is let go of", fast is > 1250.0 and < 1550.0 && settled && most < -8660.0 && once, $"goes on with {fast:0} of 1400 a second, {most + 8700.0:0.0} past its place, rests there {settled}; less motion: at once {once}");
		w.Leave(true);
		Frames.QaTurn(0.05);
		double half = w.Card.Opacity;
		Finish();
		Motion.QaWindows = false;
		WidgetWindow calm = new WidgetWindow(new WidgetItem { Kind = "calendar", Size = "M", Screen = "none" }, WidgetTone.Of(StyleKind.Mac, true));
		calm.Put(home);
		calm.Appear(true);
		double whole = calm.Card.RenderTransform?.Value.M11 ?? 1.0;
		Finish();
		calm.Leave(true);
		Frames.QaTurn(0.05);
		(double stays, double fades) = (calm.Card.RenderTransform?.Value.M11 ?? 1.0, calm.Card.Opacity);
		Finish();
		Plain();
		t.Check("a widget, less motion", whole == 1.0 && stays == 1.0 && fades is > 0.3 and < 0.7 && !calm.IsVisible, $"comes in its size {whole:0.00}, goes in its size {stays:0.00}, half way {fades:0.00} of its light");
		SnapStrip strip = new SnapStrip(SnapPlaces.For(new System.Drawing.Rectangle(0, 0, 1920, 1080), 1.0));
		bool comes = SnapBar.Comes(strip, new Point(0.0, 0.5));
		ScaleTransform grows = (ScaleTransform)strip.RenderTransform;
		(double first, double light) = (grows.ScaleX, strip.Opacity);
		Finish();
		t.Check("the snap bar comes", comes && first == 0.96 && light == 0.0 && grows.ScaleX == 1.0 && strip.Opacity == 1.0 && strip.RenderTransformOrigin.X == 0.0, $"from {first:0.00} and {light:0.00} of its light, from its edge");
		t.Check("a widget goes", half is > 0.3 and < 0.7 && !w.IsVisible, $"half way {half:0.00} of its light");
	}

	private static void Engine(AppsDiagnostics.Test t)
	{
		MacSprings s = MacTokens.Now.Springs;
		// the same end whatever the pace of the pictures, and the time of the other setting is a quarter longer
		double At(double step, double until)
		{
			Spring a = new Spring(0.0, s.Panel, 0.0001);
			a.To(1.0, s.Panel);
			for (double x = 0.0; x < until - 1e-9; x += step)
			{
				a.Step(step);
			}
			return a.Value;
		}
		double slow = At(1.0 / 60.0, 0.1), fast = At(1.0 / 240.0, 0.1), quick = At(0.02, 0.08);
		Motion.Mode = MotionMode.Authentic;
		double longer = At(0.02, 0.1);
		Plain();
		t.Check("a spring: the same at 60 and 240 pictures", Math.Abs(slow - fast) < 1e-9, $"{slow:0.000000} {fast:0.000000}");
		t.Check("a spring: one factor for Authentic", Math.Abs(longer - quick) < 1e-9, $"0.10 s there is 0.08 s here: {longer:0.0000} {quick:0.0000}");
		// it takes over the speed of a hand
		Hand h = new Hand();
		long began = System.Diagnostics.Stopwatch.GetTimestamp();
		for (int i = 0; i < 12; i++)
		{
			h.At(System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds * 900.0);
			System.Threading.Thread.Sleep(4);
		}
		double hand = h.Speed;
		System.Threading.Thread.Sleep(120);
		t.Check("a hand: its speed, and none once it stood still", hand is > 850.0 and < 950.0 && h.Speed == 0.0, $"{hand:0} of 900, then {h.Speed:0}");
		TranslateTransform x = new TranslateTransform(60.0, 0.0);
		Springs.To(x, TranslateTransform.XProperty, 0.0, s.Settle, 0.1, speed: 900.0);
		Frames.QaTurn(Tiny);
		double leaves = (x.X - 60.0) / Tiny;
		Finish();
		t.Check("let go: it leaves as fast as the hand was", Math.Abs(leaves - 900.0) < 30.0 && x.X == 0.0 && !Springs.Moves(x, TranslateTransform.XProperty), $"{leaves:0}");
		// what was told when it is there is told once, also when it turned in between
		int told = 0, other = 0;
		Springs.To(x, TranslateTransform.XProperty, 50.0, s.Move, 0.1, () => told++);
		Frames.QaTurn(0.05);
		Springs.To(x, TranslateTransform.XProperty, 0.0, s.Move, 0.1, () => other++);
		Finish();
		t.Check("the end is told once, and only of the last way", told == 0 && other == 1, $"{told} {other}");
		// the curve of another style that still holds it is taken over where it is
		x.BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(40.0, 40.0, TimeSpan.Zero));
		double held = x.X;
		Springs.To(x, TranslateTransform.XProperty, 0.0, s.Move, 0.1);
		double taken = x.X;
		Finish();
		t.Check("a curve is taken over where it is", Math.Abs(held - taken) < 1e-9 && x.X == 0.0 && !x.HasAnimatedProperties, $"{held} {taken}");
	}

	// Things whose place in the row changes while they are still on their way to it.
	private static void Moving(AppsDiagnostics.Test t)
	{
		AnimatedBar row = new AnimatedBar { Height = 40.0, HorizontalAlignment = HorizontalAlignment.Left };
		Border[] all = Enumerable.Range(0, 5).Select(i => new Border { Width = 50.0, Height = 40.0 }).ToArray();
		foreach (Border b in all)
		{
			row.Children.Add(b);
		}
		Window w = t.Show(new Window { WindowStyle = WindowStyle.None, Content = row }, 500.0, 60.0);
		Finish();
		double At() => all[0].TranslatePoint(default, row).X;
		void Put(int at)
		{
			row.Children.Remove(all[0]);
			row.Children.Insert(at, all[0]);
			row.UpdateLayout();
		}
		bool ok = true;
		string said = "";
		double start = At();
		foreach (double ms in new[] { 30.0, 60.0, 110.0 })
		{
			Put(3);
			double put = At();
			Frames.QaTurn(ms / 1000.0);
			double a = At();
			Frames.QaTurn(Tiny);
			double b = At();
			Put(1);
			double c = At();
			Frames.QaTurn(Tiny);
			double d = At(), before = (b - a) / Tiny, after = (d - c) / Tiny;
			Finish();
			double end = At();
			Put(0);
			Finish();
			ok &= Math.Abs(put - start) < 0.01 && Math.Abs(c - b) < 0.01 && Math.Abs(after - before) < 60.0 && Math.Abs(end - 50.0) < 0.01;
			said += $" {ms:0} ms: at {b:0.0} -> {c:0.0}, {before:0} -> {after:0} a second, ends at {end:0};";
		}
		t.Check("a button that gets another place on its way", ok, said);
		w.Close();
	}

	// The wheel over a page: even from notch to notch, to the dot where it should be, and at once with less motion. In real time.
	private static void Scrolling(AppsDiagnostics.Test t)
	{
		Border tall = new Border { Width = 200.0, Height = 4000.0, Background = Brushes.Gray };
		ScrollViewer page = new ScrollViewer { Content = tall, Width = 220.0, Height = 400.0, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
		SmoothScroll.Wheel(page);
		Window w = PaceDiagnostics.Stage(page, System.Windows.Forms.Screen.PrimaryScreen!.Bounds, 300.0, 500.0);
		w.Show();
		t.Rest(120);
		List<(double At, double Place)> way = new List<(double, double)>();
		long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
		EventHandler look = (_, _) => way.Add((System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds, page.VerticalOffset));
		void Wheel(int by) => tall.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, by) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
		CompositionTarget.Rendering += look;
		double notch = SystemParameters.WheelScrollLines * 16.0;
		for (int i = 0; i < 6; i++)
		{
			Wheel(-120);
			t.Rest(45);
		}
		t.Until(() => page.VerticalOffset == 6.0 * notch, 1500);
		t.Rest(40);
		double back = 0.0, most = 0.0;
		for (int i = 1; i < way.Count; i++)
		{
			back = Math.Max(back, way[i - 1].Place - way[i].Place);
			most = Math.Max(most, (way[i].Place - way[i - 1].Place) / Math.Max(6.9, way[i].At - way[i - 1].At));
		}
		double down = page.VerticalOffset;
		Wheel(120);
		t.Rest(25);
		page.ScrollToVerticalOffset(200.0);   // (the bar was taken by hand meanwhile)
		t.Rest(300);
		double hand = page.VerticalOffset;
		page.ScrollToVerticalOffset(0.0);
		t.Until(() => page.VerticalOffset == 0.0, 1500);
		t.Rest(60);
		Motion.QaWindows = false;
		SmoothScroll.ByVertical(page, 90.0);
		t.Until(() => page.VerticalOffset > 0.0, 400);
		double first = page.VerticalOffset;
		Plain();
		CompositionTarget.Rendering -= look;
		t.Check("the wheel over a page", down == 6.0 * notch && back <= 0.01 && way.Count > 20 && Math.Abs(hand - (down - notch)) < 1.0 && first == 90.0, $"{way.Count} pictures to {down:0}, back at most {back:0.0}, {most * 1000.0:0} a second at most; taken by hand on the way: {hand:0}; less motion: {first:0} at once");
		w.Close();
	}

	// A menu is complete in its first picture; one of a button of ours grows out of it.
	private static void Menus(AppsDiagnostics.Test t)
	{
		System.Drawing.Rectangle screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
		foreach (bool button in new[] { false, true })
		{
			foreach (bool less in new[] { false, true })
			{
				Motion.QaWindows = !less;
				Button sign = new Button { Width = 30.0, Height = 26.0, Content = "..." };
				Window on = PaceDiagnostics.Stage(new Border { Child = sign, Width = 60.0, Height = 40.0 }, screen, 300.0, 400.0);
				on.Show();
				t.Rest(60);
				ContextMenu menu = new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"], Placement = PlacementMode.Bottom, PlacementTarget = sign, StaysOpen = true };
				TaskbarContextMenu.ApplyTheme(menu);
				foreach (string line in new[] { "Open", "Copy", "Paste", "Rename", "Delete", "Properties" })
				{
					menu.Items.Add(TaskbarContextMenu.Leaf(line, delegate { }));
				}
				if (button)
				{
					MenuMotion.SetFrom(menu, sign);
				}
				menu.Opened += delegate
				{
					if (PresentationSource.FromVisual(menu) is HwndSource of)
					{
						PaceDiagnostics.Cloak(of.Handle);
					}
				};
				menu.IsOpen = true;
				(double wide, double high, Point from, double seen) = Bloom.Around(menu, null) ?? (1.0, 1.0, default, menu.Opacity);
				string name = $"a menu{(button ? " of a button" : "")}{(less ? ", less motion" : "")}";
				if (!button || less)
				{
					t.Check(name, wide == 1.0 && high == 1.0 && menu.Opacity == 1.0 && Frames.QaMoving == 0, $"complete at once: {wide:0.00} x {high:0.00}, seen {menu.Opacity:0.00}");
				}
				else
				{
					// where the button is, as the menu sees it, and where its own picture begins (before it is laid out with its new size)
					Point a = menu.PointFromScreen(sign.PointToScreen(default)), b = menu.PointFromScreen(sign.PointToScreen(new Point(30.0, 26.0)));
					Matrix size = Matrix.Identity;
					size.ScaleAt(wide, high, from.X, from.Y);
					Rect begins = Rect.Transform(new Rect(0.0, 0.0, menu.ActualWidth, menu.ActualHeight), size);
					(Point c, Point d) = (a, b);
					bool there = Math.Abs(begins.X - c.X) < 1.5 && Math.Abs(begins.Y - c.Y) < 1.5 && Math.Abs(begins.Right - d.X) < 1.5 && Math.Abs(begins.Bottom - d.Y) < 1.5;
					double last = wide, most = wide;
					int n = 0;
					while (Frames.QaMoving > 0 && n < 1000)
					{
						Frames.QaTurn(Tick);
						n++;
						last = Bloom.Around(menu, null)!.Value.Wide;
						most = Math.Max(most, last);
					}
					t.Check(name, there && last == 1.0 && most < 1.03 && menu.Opacity == 1.0 && menu.CacheMode == null, $"begins {begins.X:0},{begins.Y:0} {begins.Width:0}x{begins.Height:0} for the button {c.X:0},{c.Y:0} {d.X - c.X:0}x{d.Y - c.Y:0}, at most {most:0.000}, {n * Tick * 1000.0:0} ms");
				}
				menu.IsOpen = false;
				t.Rest(60);
				Finish();
				t.Rest(200);
				on.Close();
				Plain();
			}
		}
	}

	// The search unfolds over its results, and each thing at its foot is cut by itself: it looks as if all of it were cut at once.
	private static void Unfolds(AppsDiagnostics.Test t)
	{
		QuickSearch.Apps = (_, most) => new[] { "Word", "WordPad" }.Select(n => new AppEntry { Name = n, LaunchPath = Environment.ProcessPath!, TileBrush = Brushes.Transparent }).Take(most).ToList();
		QuickSearch.QaFind = _ => new FileNames.Found(Enumerable.Range(1, 12).Select(i => new FileNames.Hit($@"C:\Work\Word notes {i}.docx", $"Word notes {i}.docx", false, 900 - i)).ToList(), 2439, 5.0);
		QuickSearchWindow.QaStill = true;
		QuickSearchWindow w = new QuickSearchWindow { Left = -4000.0, Top = -4000.0, ShowActivated = false };
		try
		{
			w.QaEnter(-4000, -4000, null);
			w.Show();
			w.QaSettle();
			w.QaType("word");
			t.Rest(150);
			w.QaSettle();
			int seen = 0, other = 0;
			double least = double.MaxValue, most = 0.0;
			RenderTargetBitmap? middle = null;
			foreach (string text in new[] { "", "word" })   // (it folds up, and unfolds again)
			{
				w.QaType(text);
				t.Rest(150);   // (what was found comes from another thread)
				for (int i = 0; i < 400 && w.QaStep(1.0 / 144.0); i++)
				{
					if (!w.QaUnfolding || i % 3 != 0)
					{
						continue;
					}
					w.UpdateLayout();
					byte[] parts = Picture(out RenderTargetBitmap shown);
					(QuickSearchWindow.QaWhole, double high) = (true, w.QaCard.Height);
					w.QaPaint();
					w.UpdateLayout();   // (a cut that was not there before is made with the layout)
					byte[] whole = Picture(out RenderTargetBitmap one);
					QuickSearchWindow.QaWhole = false;
					w.QaPaint();
					(seen, least, most) = (seen + 1, Math.Min(least, high), Math.Max(most, high));
					int now = parts.Zip(whole).Count(p => Math.Abs(p.First - p.Second) > 3);   // (an edge cut twice is rounded twice: two steps of 255)
					if (now > 0 && other == 0)
					{
						t.Save(shown, "search-foot-parts");
						t.Save(one, "search-foot-whole");
					}
					other += now;
					middle ??= text.Length > 0 && high > 250.0 ? shown : null;
				}
			}
			t.Check("the search is cut at its foot", seen > 8 && most - least > 200.0 && other == 0, $"{seen} pictures between {least:0} and {most:0} high, {other} values that are others than with one cut over all of it");
			if (middle != null)
			{
				t.Save(middle, "search-unfolds");
			}

			byte[] Picture(out RenderTargetBitmap r)
			{
				r = new RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96.0, 96.0, PixelFormats.Pbgra32);
				r.Render(w.QaView);
				r.Freeze();
				byte[] px = new byte[r.PixelWidth * r.PixelHeight * 4];
				r.CopyPixels(px, r.PixelWidth * 4, 0);
				return px;
			}
		}
		finally
		{
			w.Close();
			(QuickSearchWindow.QaStill, QuickSearchWindow.QaWhole) = (false, false);
			(QuickSearch.Apps, QuickSearch.QaFind) = (null, null);
		}
	}

	// What is asked for in the middle of something else: nothing hangs half way, and nothing goes on for ever.
	private static void Halves(AppsDiagnostics.Test t)
	{
		MacSprings s = MacTokens.Now.Springs;
		// one that is done takes the others with it
		int ran = 0;
		Func<double, bool> a = _ => ++ran > 0, b = _ => ++ran > 0, last = null!;
		last = _ =>
		{
			Frames.Stop(a);
			Frames.Stop(b);
			return false;
		};
		Frames.Run(a);
		Frames.Run(b);
		Frames.Run(last);
		string said = "";
		try
		{
			Frames.QaTurn(0.01);
			Frames.QaTurn(0.01);
		}
		catch (Exception ex)
		{
			said = ex.Message;
		}
		t.Check("one that is done takes others with it", said.Length == 0 && ran == 0 && Frames.QaMoving == 0, $"{ran} {Frames.QaMoving} {said}");
		// a fade that gets another end by hand
		Spring light = new Spring(0.0, 0.2, 1.0, 0.01);
		light.Fade(1.0, 0.1);
		light.Step(0.05);
		light.Target = 0.0;
		int steps = 0;
		while (light.Step(0.01) && steps < 500)
		{
			steps++;
		}
		t.Check("a fade with another end", steps < 20 && light.Value == 0.0 && light.Resting, $"{steps} steps, at {light.Value:0.00}");
		// a panel that is opened again by what it tells when it is gone, and clicks while it goes
		Border panel = new Border { Width = 200.0, Height = 120.0, Background = Brushes.Gray };
		Window w = t.Show(new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Content = panel }, 220.0, 140.0);
		nint h = new WindowInteropHelper(w).Handle;
		bool Passes() => (GetWindowLongPtrW(h, -20) & 0x20) != 0;
		Bloom.Open(panel, new Point(100.0, 140.0));
		Finish();
		bool stands = !Passes();
		Bloom.Close(panel, () => Bloom.Open(panel, new Point(100.0, 140.0)));
		bool goes = Passes();
		for (int i = 0; i < 60; i++)
		{
			Frames.QaTurn(0.01);
		}
		t.Check("a panel that is asked for as it is gone", panel.Opacity == 1.0 && Bloom.Around(panel, null)!.Value.Wide == 1.0 && Frames.QaMoving == 0 && !Passes(), $"seen {panel.Opacity:0.00}, size {Bloom.Around(panel, null)!.Value.Wide:0.00}, {Frames.QaMoving} move");
		Bloom.Close(panel, delegate { });
		Frames.QaTurn(0.02);
		Bloom.Open(panel, new Point(100.0, 140.0));
		bool back = !Passes();
		Finish();
		Bloom.Close(panel, delegate { });
		Finish();
		t.Check("clicks reach what is behind a panel that goes", stands && goes && back && !Passes(), $"{stands} {goes} {back} {!Passes()}");
		// closed in its first moments it does not go on growing
		Bloom.Open(panel, new Point(100.0, 140.0), now: 0.3);
		Frames.QaTurn(0.02);
		double began = Bloom.Around(panel, null)!.Value.Wide, most = began;
		Bloom.Close(panel, delegate { });
		double speed = 0.0;
		while (Frames.QaMoving > 0 && speed++ < 500)
		{
			Frames.QaTurn(0.005);
			most = panel.Opacity > 0.0 && Frames.QaMoving > 0 ? Math.Max(most, Bloom.Around(panel, null)!.Value.Wide) : most;
		}
		t.Check("closed in its first moments", most < began + 0.12, $"{began:0.00}, at most {most:0.00}");
		w.Close();
		// a menu of a button that is let go of while it grows
		Button sign = new Button { Width = 30.0, Height = 26.0, Content = "..." };
		Window on = PaceDiagnostics.Stage(new Border { Child = sign, Width = 60.0, Height = 40.0 }, System.Windows.Forms.Screen.PrimaryScreen!.Bounds, 300.0, 400.0);
		on.Show();
		t.Rest(60);
		ContextMenu menu = new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"], Placement = PlacementMode.Bottom, PlacementTarget = sign, StaysOpen = true };
		TaskbarContextMenu.ApplyTheme(menu);
		foreach (string line in new[] { "Open", "Copy", "Paste", "Rename" })
		{
			menu.Items.Add(TaskbarContextMenu.Leaf(line, delegate { }));
		}
		MenuMotion.SetFrom(menu, sign);
		menu.Opened += delegate
		{
			if (PresentationSource.FromVisual(menu) is HwndSource of)
			{
				PaceDiagnostics.Cloak(of.Handle);
			}
		};
		menu.IsOpen = true;
		Frames.QaTurn(0.03);
		Frames.QaTurn(0.03);
		double size = Bloom.Around(menu, null)?.Wide ?? 1.0, seen = menu.Opacity, up = 0.0, was = seen;
		menu.IsOpen = false;
		for (int i = 0; i < 60 && Frames.QaMoving > 0; i++)
		{
			Frames.QaTurn(0.005);
			up = Math.Max(up, menu.Opacity - was);
			was = menu.Opacity;
		}
		t.Check("a menu let go of while it grows", size < 1.0 && seen > 0.2 && up <= 0.0 && was == 0.0 && Frames.QaMoving == 0, $"at {size:0.00} of its size and {seen:0.00} of its light; brighter by {up:0.00} on its way out, then {was:0.00}");
		t.Rest(300);
		menu.IsOpen = true;
		Finish();
		t.Check("and it comes back whole", (Bloom.Around(menu, null)?.Wide ?? 1.0) == 1.0 && menu.Opacity == 1.0 && menu.CacheMode == null, $"{menu.Opacity:0.00}");
		menu.IsOpen = false;
		t.Rest(60);
		Finish();
		t.Rest(250);
		on.Close();
	}

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	private static extern nint GetWindowLongPtrW(nint window, int what);

	// The shadow has the size and the strength of its panel in every picture.
	private static void Shadow(AppsDiagnostics.Test t)
	{
		PanelShadow.Qa = true;
		try
		{
			RimBorder panel = new RimBorder { Width = 376.0, Height = 450.0, CornerRadius = Look.PanelRadius, Background = Brushes.DimGray, Glass = true };
			Window w = t.Show(new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Content = panel }, 376.0, 450.0);
			t.Rest(200);
			double k = PresentationSource.FromVisual(panel)!.CompositionTarget.TransformToDevice.M11;
			Point at = panel.PointToScreen(default);
			panel.TakeGlass(new System.Drawing.Rectangle((int)Math.Round(at.X), (int)Math.Round(at.Y), (int)Math.Round(376.0 * k), (int)Math.Round(450.0 * k)));
			t.Rest(100);
			double worst = 0.0, pale = 0.0;
			int pictures = 0, before = PanelShadow.QaDrawn.Times;
			void Look2()
			{
				(double wide, double high, Point from, double seen) = Bloom.Around(panel, null)!.Value;
				(System.Drawing.Rectangle now, double strong, int _) = PanelShadow.QaDrawn;
				Rect own = new Rect(at.X + from.X * k * (1.0 - wide), at.Y + from.Y * k * (1.0 - high), 376.0 * k * wide, 450.0 * k * high);
				worst = new[] { worst, Math.Abs(now.Left - own.Left), Math.Abs(now.Top - own.Top), Math.Abs(now.Right - own.Right), Math.Abs(now.Bottom - own.Bottom) }.Max();
				pale = Math.Max(pale, Math.Abs(strong - seen));
				pictures++;
			}
			Bloom.Open(panel, new Point(300.0, 470.0));
			for (int i = 0; i < 12; i++)
			{
				Frames.QaTurn(1.0 / 144.0);
				Look2();
			}
			bool gone = false;
			Bloom.Close(panel, () => gone = true);
			for (int i = 0; i < 6; i++)
			{
				Frames.QaTurn(1.0 / 144.0);
				Look2();
			}
			Bloom.Open(panel, new Point(300.0, 470.0));
			while (Frames.QaMoving > 0)
			{
				Frames.QaTurn(1.0 / 144.0);
				Look2();
			}
			t.Check("the shadow goes along with its panel", pictures > 20 && worst <= 1.01 && pale < 0.005 && !gone && PanelShadow.QaUp == 1, $"{pictures} pictures, {PanelShadow.QaDrawn.Times - before} drawn, at most {worst:0.00} pixels and {pale:0.000} of its strength apart, one picture of it {PanelShadow.LastMs:0.00} ms");
			w.Close();
			t.Rest(60);
			t.Check("the shadow is gone with it", PanelShadow.QaUp == 0, $"{PanelShadow.QaUp}");
		}
		finally
		{
			PanelShadow.Qa = false;
		}
	}

	// What the other styles and the design before this one do is what they did.
	private static void Others(AppsDiagnostics.Test t)
	{
		AppSettings swift = new AppSettings { MotionMode = "Fast", DeskCompOptimizePerf = true };
		t.Check("optimize for performance says nothing about motion here", Motion.For(swift) == MotionMode.Fast, $"{Motion.For(swift)}");
		swift.MacDesign = MacTokens.BeforeId;
		foreach ((string name, string profile, Action<AppSettings>? more) in new (string, string, Action<AppSettings>?)[] { ("Windows 11", ShellProfileIds.Windows11, null), ("the design before", ShellProfileIds.MacOS, s => s.MacDesign = MacTokens.BeforeId) })
		{
			PaceDiagnostics.Dress(profile, dark: true, more);
			Motion.QaWindows = false;
			bool same = !MacTokens.NewNow && Motion.Mode == MotionMode.Fast && Motion.AllowScale && !Motion.Still;
			Motion.Mode = MotionMode.Reduced;
			same &= !Motion.Still && Motion.AllowPress && !Bloom.On;
			t.Check("as before: " + name, same && Motion.For(swift) == MotionMode.Reduced, $"{Motion.Mode}");
			Plain();
		}
		PaceDiagnostics.Dress(ShellProfileIds.MacOS, dark: true);
	}

	// ----- to look at: how some of it comes, picture by picture

	private static void Film(AppsDiagnostics.Test t)
	{
		System.Drawing.Rectangle screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
		foreach ((string name, double wide, double high, double k) in new[] { ("clock", 376.0, 560.0, 0.55), ("actioncenter", 376.0, 560.0, 0.55), ("start", 660.0, 760.0, 0.42) })
		{
			PaceDiagnostics.Surface s = PaceDiagnostics.Make(t, name, screen);
			s.Open();
			t.Rest(250);
			Finish();
			s.Close();
			Finish();
			double w = s.Of.ActualWidth, h = s.Of.ActualHeight;
			double[] come = { 0.0, 17.0, 33.0, 50.0, 83.0, 125.0, 200.0, 350.0 }, go = { 17.0, 33.0, 50.0, 83.0 };
			int cw = (int)(w * k) + 10, ch = (int)(h * k) + 24;
			DrawingVisual v = new DrawingVisual();
			using (DrawingContext d = v.RenderOpen())
			{
				d.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x2E, 0x5E, 0x9E), Color.FromRgb(0xF2, 0xB4, 0x7C), 70.0), null, new Rect(0.0, 0.0, cw * 6, ch * 2));
				s.Open();
				s.Of.UpdateLayout();   // (as before the first picture on a screen: what is drawn only then would be missing here)
				double now = 0.0;
				for (int i = 0; i < come.Length + go.Length; i++)
				{
					if (i == come.Length)
					{
						Finish();
						s.Close();
						now = 0.0;
					}
					double to = i < come.Length ? come[i] : go[i - come.Length];
					while (now < to - 0.01)
					{
						double step = Math.Min(1000.0 / 480.0, to - now);
						Frames.QaTurn(step / 1000.0);
						now += step;
					}
					RenderTargetBitmap r = new RenderTargetBitmap((int)(w * k), (int)(h * k), 96.0 * k, 96.0 * k, PixelFormats.Pbgra32);
					r.Render(s.Of);
					r.Freeze();
					Point at = new Point(i % 6 * cw + 5, i / 6 * ch + 20);
					d.DrawImage(r, new Rect(at.X, at.Y, r.PixelWidth, r.PixelHeight));
					d.DrawText(new FormattedText($"{(i < come.Length ? "comes" : "goes")} {to:0} ms", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12.0, Brushes.White, 1.0), new Point(at.X + 4.0, at.Y - 18.0));
				}
			}
			RenderTargetBitmap all = new RenderTargetBitmap(cw * 6, ch * 2, 96.0, 96.0, PixelFormats.Pbgra32);
			all.Render(v);
			t.Save(all, "film-" + name);
			Finish();
			s.Of.Close();
		}
	}
}

public sealed partial class Win7StartMenu
{
	internal IEnumerable<SpringDiagnostics.Way> QaWays()
	{
		TranslateTransform? T() => _progScroll.RenderTransform as TranslateTransform;
		yield return new SpringDiagnostics.Way("Start: another view", () =>
		{
			_view = View.AllPrograms;
			FadeInView();
		}, () =>
		{
			_view = View.Main;
			FadeInView();
		}, () => T()?.X ?? 0.0, () => _progScroll.Opacity) { Anew = true };
		W7Row tile = ListRows().First(r => r.RowKind == W7Row.Kind.Tile);
		yield return new SpringDiagnostics.Way("Start: a pin that is pressed", () => tile.SetPressed(true), () => tile.SetPressed(false), () => (tile.RenderTransform as ScaleTransform)?.ScaleX ?? 1.0);
	}
}

public partial class TaskbarWindow
{
	internal IEnumerable<SpringDiagnostics.Way> QaWays()
	{
		FrameworkElement place = (FrameworkElement)PinnedHost.ItemContainerGenerator.ContainerFromIndex(1), next = (FrameworkElement)PinnedHost.ItemContainerGenerator.ContainerFromIndex(4), icon = FindIcon(place)!;
		yield return new SpringDiagnostics.Way("dock: the icon under the mouse", () => Swell(place), () => Swell(null), () => (icon.RenderTransform as ScaleTransform)?.ScaleX ?? 1.0);
		yield return new SpringDiagnostics.Way("dock: a pin makes room", () => AnimateTx(next, 48.0), () => AnimateTx(next, 0.0), () => (next.RenderTransform as TranslateTransform)?.X ?? 0.0);
		yield return new SpringDiagnostics.Way("dock: two pins become a group", () => SetGroupHilite(3), ClearGroupHilite, () => ScaleInside((FrameworkElement)PinnedHost.ItemContainerGenerator.ContainerFromIndex(3))!.ScaleX);
		yield return new SpringDiagnostics.Way("clock: another month", () => AnimateMonthChange(1), () => AnimateMonthChange(-1), () => MonthGridSlide.X, () => MonthGrid.Opacity) { Anew = true };
		yield return new SpringDiagnostics.Way("sound: the arrow of a list", () => TurnChevron(InputChevronTurn, 180.0, animate: true), () => TurnChevron(InputChevronTurn, 0.0, animate: true), () => InputChevronTurn.Angle) { Ready = () => TurnChevron(InputChevronTurn, 0.0, animate: false) };
	}

	// A pin that is taken, carried and let go: it catches up with the hand, and goes home with the speed the hand had.
	internal void QaThrow(AppsDiagnostics.Test t)
	{
		FrameworkElement el = (FrameworkElement)PinnedHost.ItemContainerGenerator.ContainerFromIndex(2);
		TranslateTransform at = new TranslateTransform();
		el.RenderTransform = at;
		_pinDragging = true;
		_pinDragEl = el;
		(_pinDragFromVisible, _pinDragGrabOffset) = (2, 20.0);
		double home = 2 * PinSlot + 20.0;
		LiftPin(home + 16.0);   // (the hand went 16 before it was a drag)
		_pinHeldAt = 16.0;
		double caught = at.X + 0.0;
		Frames.QaTurn(0.001);
		double first = at.X;
		for (int i = 0; i < 100; i++)
		{
			Frames.QaTurn(0.005);
		}
		double held = at.X, size = ScaleInside(el)!.ScaleX;
		long began = System.Diagnostics.Stopwatch.GetTimestamp();
		for (int i = 0; i < 10; i++)
		{
			double x = 16.0 + System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds * 700.0;
			_pinHand.At(home + x);
			_pinHeldAt = x;
			Springs.Set(at, TranslateTransform.XProperty, x);
			System.Threading.Thread.Sleep(4);
		}
		double last = at.X;
		_pinDragging = false;
		DropPin(el, comesHome: true);
		Frames.QaTurn(0.00001);
		double speed = (at.X - last) / 0.00001;
		double far = last;
		for (int i = 0; i < 1000 && Frames.QaMoving > 0; i++)
		{
			Frames.QaTurn(0.002);
			far = Math.Max(far, at.X);
		}
		_pinDragEl = null;
		t.Check("dock: a pin in the hand", Math.Abs(first - caught) < 1.0 && Math.Abs(held - 16.0) < 0.01 && Math.Abs(size - 1.06) < 0.001 && speed is > 560.0 and < 780.0 && far > last && at.X == 0.0 && ScaleInside(el)!.ScaleX == 1.0,
			$"taken 16 away it starts at {first:0.0} and is at the hand ({held:0.0}), {size:0.00} of its size; let go at {last:0} with {speed:0} a second of 700 it goes on to {far:0} and home to {at.X:0}");
	}
}

public sealed partial class PcSettingsWindow
{
	internal static IEnumerable<SpringDiagnostics.Way> QaWays(AppsDiagnostics.Test t, Panel on)
	{
		PageHost pages = new PageHost { Height = 200.0 };
		on.Children.Add(pages);
		Border one = new Border { Background = Brushes.Gray }, two = new Border { Background = Brushes.DarkGray };
		pages.Child = one;
		t.Rest(60);
		yield return new SpringDiagnostics.Way("settings: another page", () =>
		{
			pages.Direction = 1;
			pages.Child = two;
		}, () =>
		{
			pages.Direction = -1;
			pages.Child = one;
		}, () => (two.RenderTransform as TranslateTransform)?.X ?? 0.0, () => pages.IsAncestorOf(two) ? two.Opacity : 0.0);
		// three steps quickly one after the other: the last one is there alone
		pages.Direction = 1;
		Border three = new Border();
		pages.Child = two;
		Frames.QaTurn(0.02);
		pages.Child = three;
		Frames.QaTurn(0.02);
		pages.Child = one;
		for (int i = 0; i < 300 && Frames.QaMoving > 0; i++)
		{
			Frames.QaTurn(0.005);
		}
		string twice = "";
		try
		{
			pages.Child = two;
			pages.Child = three;   // (before there was one picture of the second)
			pages.Child = one;
		}
		catch (Exception ex)
		{
			twice = ex.Message;
		}
		for (int i = 0; i < 300 && Frames.QaMoving > 0; i++)
		{
			Frames.QaTurn(0.005);
		}
		t.Check("settings: two steps before one picture", twice.Length == 0 && ReferenceEquals(pages.Child, one) && one.Opacity == 1.0 && one.IsHitTestVisible, $"{(VisualTreeHelper.GetParent(one) as Grid)?.Children.Count} there {twice}");
		t.Check("settings: three pages in a hurry", VisualTreeHelper.GetParent(one) is Grid { Children.Count: 1 } && one.Opacity == 1.0 && one.IsHitTestVisible && ((TranslateTransform)one.RenderTransform).X == 0.0, $"{(VisualTreeHelper.GetParent(one) as Grid)?.Children.Count} there, seen {one.Opacity:0.00}");
		PcSettingsWindow w = new PcSettingsWindow(null!) { Left = -6000.0, Top = -6000.0, ShowActivated = false, ShowInTaskbar = false, Width = 980.0, Height = 760.0 };
		w.Show();
		t.Rest(200);
		w.ShowUndoBar("A test", null);
		t.Rest(60);
		w.HideUndoBar();
		for (int i = 0; i < 300 && Frames.QaMoving > 0; i++)
		{
			Frames.QaTurn(0.005);
		}
		yield return new SpringDiagnostics.Way("settings: the bar with Undo", () => w.RevealUndoBar(60.0), w.HideUndoBar, () => UndoAt(w._undoBar!).Y, () => w._undoBar!.Visibility == Visibility.Visible ? w._undoBar.Opacity : 0.0);
		w.Close();
	}
}

internal sealed partial class QuickSearchWindow
{
	internal IEnumerable<SpringDiagnostics.Way> QaWays(System.Drawing.Rectangle screen)
	{
		(int x, int y) = QaHome(screen);
		yield return new SpringDiagnostics.Way("search: the field", () =>
		{
			if (!IsVisible)
			{
				QaEnter(x, y, new Point(screen.Left + screen.Width / 2 + 300, screen.Bottom - 40));
				Show();
			}
			else
			{
				Come(null);
			}
		}, () => Leave(), () => _w.Value, () => _root.Opacity);
		QaEnter(x, y, null);
		Show();
		QaSettle();
		yield return new SpringDiagnostics.Way("search: the results", () => Fold(5), () => Fold(-1), () => _h.Value);
		yield return new SpringDiagnostics.Way("search: what kind", () =>
		{
			SetKind(3);
			Move();
		}, () =>
		{
			SetKind(0);
			Move();
		}, () => _segX.Value);
	}
}

public sealed partial class ActionCenter
{
	internal SpringDiagnostics.Way QaWay()
	{
		MetroTile tile = _metroTiles.First(x => x.Root.IsVisible);
		return new SpringDiagnostics.Way("action center: a tile that is pressed", () => Press(tile, true), () => Press(tile, false), () => tile.Scale.ScaleX);
	}
}
