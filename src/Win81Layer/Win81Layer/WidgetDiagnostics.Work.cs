#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Rectangle = System.Drawing.Rectangle;

namespace Win81Layer;

// Part of --widgettest: the work cards. What is understood of typed lines, the book and its undo, the clock that rings once, dragging,
// and pictures of the cards when they are empty and when they are full of long words. All of it in memory; nothing is read or written.
internal static partial class WorkDiagnostics
{
	internal static readonly string[] Kinds = { "tasks", "plan", "timers", "clipboard", "shelf", "folders", "screen", "habits", "goals", "convert", "calc", "colour", "rest" };

	internal static void Run(string outDir, string scene, BitmapSource picture, Action<BitmapSource, string> save, Func<WidgetCard, double, double, string?> overflow, Action<string, bool, string> check)
	{
		Words(check);
		Store(check);
		Kept(check);
		Cards(outDir, save, check);
		More(picture, check);
		Again(outDir, save, check);
		States(outDir, scene, picture, save, overflow, check);
	}

	// ----- what is understood

	private static void Words(Action<string, bool, string> check)
	{
		DateTime now = new DateTime(2027, 1, 1, 10, 24, 0);   // a Friday
		CultureInfo was = CultureInfo.CurrentCulture;
		CultureInfo.CurrentCulture = new CultureInfo("el-GR");
		try
		{
			List<string> wrong = new List<string>();
			foreach ((string typed, string text, string day, string at) in new[]
			{
				("Call the bank tomorrow 18:00", "Call the bank", "2027-01-02", "18:00"), ("call the bank at 18:00 tomorrow", "call the bank", "2027-01-02", "18:00"), ("Buy milk", "Buy milk", "", ""), ("buy the Sunday paper", "buy the Sunday paper", "", ""),
				("Τηλέφωνο στη γραμματεία αύριο στις 6", "Τηλέφωνο στη γραμματεία", "2027-01-02", "06:00"), ("Γιατρός την Τρίτη 9:30", "Γιατρός", "2027-01-05", "09:30"), ("Λογαριασμοί μεθαύριο", "Λογαριασμοί", "2027-01-03", ""), ("αυριο: γυμναστήριο", "γυμναστήριο", "2027-01-02", ""),
				("report by friday", "report", "2027-01-08", ""), ("dentist 12/1", "dentist", "2027-01-12", ""), ("taxes 31/12", "taxes", "2027-12-31", ""), ("party 24 December", "party", "2027-12-24", ""), ("Γενέθλια 14 Φεβρουαρίου", "Γενέθλια", "2027-02-14", ""),
				("gym at 6 pm", "gym", "2027-01-01", "18:00"), ("standup 9:00", "standup", "2027-01-02", "09:00"), ("read chapter 12", "read chapter 12", "", ""), ("tomorrow", "tomorrow", "", ""), ("water plants in 3 days", "water plants", "2027-01-04", ""), ("plan next week", "plan", "2027-01-04", ""),
				("version 2.10 notes", "version 2.10 notes", "", ""), ("leap 29/2", "leap", "2028-02-29", ""), ("odd 31/2", "odd 31/2", "", ""), ("tomorrow 18:30 dinner", "dinner", "2027-01-02", "18:30")
			})
			{
				WorkWords.Due d = WorkWords.Task(typed, now);
				string got = d.Text + "|" + (d.Day is DateTime x ? WorkDesk.Key(x) : "") + "|" + (d.At is int m ? WorkWords.TimeKey(m) : "");
				if (got != text + "|" + day + "|" + at)
				{
					wrong.Add(typed + " -> " + got);
				}
			}
			check("work-task-words", wrong.Count == 0, string.Join(" ; ", wrong));
			wrong.Clear();
			foreach ((string typed, int seconds, string name) in new[]
			{
				("10 tea", 600, "Tea"), ("tea 4 min", 240, "Tea"), ("1h 20m report", 4800, "Report"), ("1:30 egg", 90, "Egg"), ("90s", 90, "1 min 30 s"), ("τσάι 4 λεπτά", 240, "Τσάι"), ("25", 1500, "25 min"), ("pizza for 12 minutes", 720, "Pizza"), ("call at 11:00", 2160, "Call"), ("2 h", 7200, "2 h"), ("1,5 ώρα βόλτα", 5400, "Βόλτα"), ("1:20:00 film", 4800, "Film"), ("tea", 0, ""), ("0", 0, ""), ("999 h", 0, "")
			})
			{
				(int Seconds, string Name)? t = WorkWords.Timer(typed, now);
				if ((t?.Seconds ?? 0) != seconds || (t?.Name ?? "") != name)
				{
					wrong.Add(typed + " -> " + t);
				}
			}
			check("work-timer-words", wrong.Count == 0, string.Join(" ; ", wrong));
			wrong.Clear();
			foreach ((string typed, string name, double done, double whole, string unit) in new[]
			{
				("Read 300 pages", "Read", 0.0, 300.0, "pages"), ("read 12/300 pages", "Read", 12.0, 300.0, "pages"), ("Save 1.500 €", "Save", 0.0, 1500.0, "€"), ("save 1500€", "Save", 0.0, 1500.0, "€"), ("Learn Greek", "Learn Greek", 0.0, 100.0, "%"), ("Διάβασμα 20 βιβλία", "Διάβασμα", 0.0, 20.0, "βιβλία"), ("$2,500 trip", "Trip", 0.0, 2500.0, "$"), ("run 42,2 km", "Run", 0.0, 42.2, "km")
			})
			{
				(string Name, double Done, double Whole, string Unit)? g = WorkWords.Goal(typed);
				if (g != (name, done, whole, unit))
				{
					wrong.Add(typed + " -> " + g);
				}
			}
			check("work-goal-words", wrong.Count == 0, string.Join(" ; ", wrong));
		}
		finally
		{
			CultureInfo.CurrentCulture = was;
		}
	}

	// ----- the book: written and read again, an undo, another place, the clock

	private static void Store(Action<string, bool, string> check)
	{
		DateTime now = new DateTime(2027, 1, 1, 10, 24, 0);
		Func<DateTime> clock = WorkDesk.Clock;
		Func<string, bool> on = WorkClock.On;
		WorkDesk.Clock = () => now;
		List<string> rung = new List<string>();
		WorkBell.ForTest = (title, text) => rung.Add(title + ": " + text);
		try
		{
			WorkBook b = new WorkBook { Tasks = { new WorkTask { Id = "a", Text = "γάλα \"x\"", Day = "2027-01-01", At = "11:00" }, new WorkTask { Id = "b", Text = "two" }, new WorkTask { Id = "c", Text = "three", Day = "2026-12-30" } }, Goals = { new WorkGoal { Name = "g", Done = 3.0, Whole = 7.5, Unit = "km" } } };
			WorkBook? back = WorkDesk.Read(WorkDesk.Write(b));
			check("work-file", back is { Tasks.Count: 3, Goals.Count: 1 } && back.Tasks[0].Text == "γάλα \"x\"" && back.Goals[0].Whole == 7.5 && back.Goals[0].Unit == "km" && WorkDesk.Read("{\"Tasks\":[") == null && WorkDesk.Read("{\"Tasks\":null,\"Habits\":[null]}") is { Tasks.Count: 0, Habits.Count: 0 }, WorkDesk.Write(b).Length + " letters");
			WorkDesk.Use(b);
			WorkDesk.Remove("tasks", b.Tasks, t => t.Id != "b", "two tasks");
			int left = b.Tasks.Count;
			bool offers = WorkDesk.JustGone("tasks") && !WorkDesk.JustGone("goals");
			WorkBook? kept = WorkDesk.Read(WorkDesk.Write(b));   // (the undo lives in the file: it is there after a restart)
			WorkDesk.Use(kept!);
			WorkDesk.Undo("tasks");
			check("work-undo", left == 1 && offers && string.Join("", kept!.Tasks.Select(t => t.Id)) == "abc" && kept.Gone == null, left + " " + string.Join("", kept.Tasks.Select(t => t.Id)));
			// the order of a day, and what a drop under another day does
			string Said(bool all) => string.Join(" ", TasksView.Order(kept.Tasks, now, all).Select(o => o.Task?.Id ?? "[" + o.Group + "]"));
			string today = Said(false), every = Said(true);
			TasksView.Place(kept.Tasks, "b", "#Late", "Late", now.Date);
			TasksView.Place(kept.Tasks, "c", "a", "Today", now.Date);
			TasksView.Place(kept.Tasks, "b", null, "Tomorrow", now.Date);
			check("work-order", today == "c a b" && every == "[Late] c [Today] a [Any day] b" && kept.Tasks.Single(t => t.Id == "c").Day == "2027-01-01" && kept.Tasks.Single(t => t.Id == "b").Day == "2027-01-02", today + " / " + every + " / " + Said(true));
			// the clock: one moment for all, it rings once, and only for cards that are there
			kept.Timers.Add(new WorkTimer { Id = "t", Name = "Tea", Length = 240, Until = now.ToUniversalTime().AddMinutes(4.0).Ticks });
			WorkClock.On = k => k is "tasks" or "timers";
			DateTime? first = WorkClock.Next(kept);
			now = now.AddMinutes(4.0).AddSeconds(1.0);
			WorkClock.Look();
			WorkClock.Look();
			DateTime? second = WorkClock.Next(kept);
			now = new DateTime(2027, 1, 1, 14, 0, 0);   // the PC slept past the task
			WorkClock.Look();
			WorkClock.Look();
			DateTime? none = WorkClock.Next(kept);
			check("work-clock", first == new DateTime(2027, 1, 1, 10, 28, 0).ToUniversalTime() && second == new DateTime(2027, 1, 1, 11, 0, 0).ToUniversalTime() && none == null && rung.Count == 2 && rung[0] == "Tea: Time is up: 4 min" && kept.Timers[0] is { Until: 0L, Ended: > 0L }, string.Join(" ; ", rung) + " next " + none);
			WorkClock.On = _ => false;
			kept.Timers[0].Until = now.ToUniversalTime().AddMinutes(1.0).Ticks;
			check("work-clock-no-card", WorkClock.Next(kept) == null, "");
		}
		finally
		{
			(WorkDesk.Clock, WorkClock.On, WorkBell.ForTest) = (clock, on, null);
			WorkDesk.Use(new WorkBook());
		}
	}

	// ----- the cards themselves, with a book in memory, beyond the edge of every screen

	// Waits until a card that should be in sight is drawn, and says how long it took; -1: not in 1.5 s.
	private static long InSight(WidgetWindow w)
	{
		long since = Environment.TickCount64;
		while (!w.Seen() && Environment.TickCount64 - since < 1500L)
		{
			System.Threading.Thread.Sleep(10);
			w.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, (Action)delegate { });
		}
		return w.Seen() ? Environment.TickCount64 - since : -1L;
	}

	private static WidgetWindow Open(string kind, string size, WidgetTone tone, Action<WidgetItem>? set = null)
	{
		WidgetItem item = new WidgetItem { Kind = kind, Size = size, Screen = "none" };
		set?.Invoke(item);
		WidgetWindow w = new WidgetWindow(item, tone);
		(double wide, double high) = Widgets.SizeOf(size, WidgetKind.Find(kind));
		w.Put(new Rectangle(-9000, -9000, (int)wide, (int)high));
		w.Appear(false);
		w.Refresh(Environment.TickCount64, false);
		w.Dispatcher.Invoke(DispatcherPriority.Loaded, (Action)delegate { });
		// (a card that is not drawn yet lets every question go through it, and with the screens switched off Windows draws later than we ask)
		InSight(w);
		return w;
	}

	private static IEnumerable<DependencyObject> Inside(DependencyObject of) => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(of)).Select(i => VisualTreeHelper.GetChild(of, i)).SelectMany(c => Inside(c).Prepend(c));

	private static void Press(WorkField f, Key key) => f.Box!.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(f)!, 0, key) { RoutedEvent = UIElement.PreviewKeyDownEvent });

	private static void Rest(int ms)
	{
		DispatcherFrame f = new DispatcherFrame();
		DispatcherTimer t = new DispatcherTimer(TimeSpan.FromMilliseconds(ms), DispatcherPriority.Background, delegate { f.Continue = false; }, Dispatcher.CurrentDispatcher);
		Dispatcher.PushFrame(f);
		t.Stop();
	}

	private static void Cards(string outDir, Action<BitmapSource, string> save, Action<string, bool, string> check)
	{
		WidgetTone mac = WidgetTone.Of(StyleKind.Mac, true);
		WorkBook b = new WorkBook();
		WorkDesk.Use(b);
		WidgetWindow w = Open("tasks", "L", mac);
		WorkField f = Inside(w.Card).OfType<WorkField>().Single();
		WorkList l = Inside(w.Card).OfType<WorkList>().Single();
		foreach (string typed in new[] { "one", "two tomorrow", "three", "four" })
		{
			f.Text = typed;
			Press(f, Key.Return);
		}
		bool empty = f.Text.Length == 0;
		w.Card.UpdateLayout();
		string shown = string.Join(" ", l.Lines.Select(x => x.Sign));
		check("work-tasks-typed", empty && b.Tasks.Count == 4 && b.Tasks[1].Day == WorkDesk.Key(DateTime.Today.AddDays(1.0)) && shown == "one three four" && l.Live.Count() == 3, shown);
		// a line in the hand: the others make room, it is let go between them
		WorkRow four = l.Find(b.Tasks[3].Id)!;
		l.Take(four);
		l.Follow(-20.0);
		Rest(500);
		WorkRow one = l.Find(b.Tasks[0].Id)!;
		double away = one.Glide.Value;
		l.Drop(true);
		Rest(700);
		string after = string.Join(" ", l.Lines.Select(x => x.Sign));
		check("work-tasks-dragged", Math.Abs(away - four.High) < 1.0 && after.StartsWith("four one three", StringComparison.Ordinal) && one.Glide.Resting && Math.Abs(one.Shift.Y - one.High) < 1.0, $"{away:0.0} {after} {one.Shift.Y:0.0}");
		// keys: down, space, delete, undo
		Press(f, Key.Down);
		Press(f, Key.Space);
		int done = b.Tasks.Count(t => t.Done > 0L);
		Press(f, Key.Down);
		Press(f, Key.Down);
		Press(f, Key.Delete);
		int less = b.Tasks.Count;
		bool pill = Inside(w.Card).OfType<TextBlock>().Any(t => t.Text == "Undo");
		WorkDesk.Undo("tasks");
		check("work-tasks-keys", done == 1 && less == 3 && pill && b.Tasks.Count == 4, $"{done} done, {less} left, undo offered {pill}, back {b.Tasks.Count}");
		// many lines: only those in sight exist
		for (int i = 0; i < 200; i++)
		{
			b.Tasks.Add(new WorkTask { Text = "n" + i });
		}
		Stopwatch sw = Stopwatch.StartNew();
		w.Refresh(Environment.TickCount64, false);
		w.Card.UpdateLayout();
		double ms = sw.Elapsed.TotalMilliseconds;
		check("work-tasks-many", l.Live.Count() < 24 && ms < 60.0, $"{l.Live.Count()} of {l.Count} lines are there, {ms:0.0} ms");
		w.Leave(false);
		WorkDesk.Use(new WorkBook());
	}

	// ----- pictures: full of long words in the dark, empty in the light; one picture for each style

	private const double Wide = 352.0, High = 708.0, Zoom = 1.1;

	private static void States(string outDir, string scene, BitmapSource picture, Action<BitmapSource, string> save, Func<WidgetCard, double, double, string?> overflow, Action<string, bool, string> check)
	{
		List<string> wrong = new List<string>();
		Rectangle screen = new Rectangle(0, 0, 1920, 1080);
		WidgetKind[] kinds = Kinds.Select(k => WidgetKind.Find(k)).Where(k => k != null).Select(k => k!).ToArray();
		foreach (StyleKind style in Enum.GetValues<StyleKind>())
		{
			int rows = style == StyleKind.Mac ? 3 : 2;
			Canvas desk = new Canvas { Width = (kinds.Length + 1) * Wide + 12.0, Height = rows * High };
			for (int row = 0; row < rows; row++)
			{
				WorkSample.State = row == 1 ? "empty" : "full";
				WidgetDiagnostics.Dress(style, row != 1);
				WidgetTone.QaContrast = row == 2;   // (the third row: the high contrast of Windows)
				WidgetTone tone = WidgetTone.Now();
				BitmapSource? glass = tone.Glassy ? GlassBack.ForDesktop(screen, tone.Body, GlassBack.GlassId, scene) : null;
				System.Windows.Shapes.Rectangle ground = new System.Windows.Shapes.Rectangle { Width = desk.Width, Height = High, Fill = new ImageBrush(picture) { Stretch = Stretch.UniformToFill } };
				Canvas.SetTop(ground, row * High);
				desk.Children.Add(ground);
				for (int i = 0; i < kinds.Length; i++)
				{
					WidgetKind k = kinds[i];
					double left = 12.0 + i * Wide, y = 8.0;
					foreach (string size in new[] { "S", "M", "L" }.Where(z => k.Sizes.Contains(z, StringComparison.Ordinal)))
					{
						(double w, double h) = Widgets.SizeOf(size, k);
						WidgetCard card = WidgetGallery.Card(k, size, tone);
						card.SetGlass(glass, new Rect(left % 1500.0 / Zoom / 8.0, (200.0 + y / Zoom) / 8.0, w / Zoom / 8.0, h / Zoom / 8.0));
						Canvas.SetLeft(card, left - WidgetCard.Shade);
						Canvas.SetTop(card, row * High + y - WidgetCard.Shade);
						desk.Children.Add(card);
						card.Measure(new Size(card.Width, card.Height));
						card.Arrange(new Rect(0.0, 0.0, card.Width, card.Height));
						card.UpdateLayout();
						if (overflow(card, w, h) is string over)
						{
							wrong.Add(style + " " + WorkSample.State + " " + k.Id + " " + size + ": " + over);
						}
						y += h + 12.0;
					}
				}
				// the magnifier of the colour picker, over a piece of the picture
				ColourLens lens = new ColourLens(new CroppedBitmap(picture, new Int32Rect(picture.PixelWidth / 2, picture.PixelHeight / 3, 340, 690)));
				Canvas.SetLeft(lens, 12.0 + kinds.Length * Wide);
				Canvas.SetTop(lens, row * High + 8.0);
				desk.Children.Add(lens);
				(lens.Width, lens.Height) = (340.0, 690.0);
				lens.Measure(new Size(340.0, 690.0));
				lens.Arrange(new Rect(0.0, 0.0, 340.0, 690.0));
				lens.Show(new Point(170.0, row == 1 ? 600.0 : 300.0));
			}
			desk.Measure(new Size(desk.Width, desk.Height));
			desk.Arrange(new Rect(0.0, 0.0, desk.Width, desk.Height));
			desk.UpdateLayout();
			RenderTargetBitmap shot = new RenderTargetBitmap((int)desk.Width, (int)desk.Height, 96.0, 96.0, PixelFormats.Pbgra32);
			shot.Render(desk);
			shot.Freeze();
			WidgetTone.QaContrast = false;
			save(shot, Path.Combine(outDir, "work-" + style + ".png"));
		}
		WorkSample.State = "usual";
		check("work-cards-fit", wrong.Count == 0, wrong.Count + ": " + string.Join(" | ", wrong.Take(30)));
	}
}
