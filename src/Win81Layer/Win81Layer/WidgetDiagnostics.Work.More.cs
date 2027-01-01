#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// The other work cards: a block of the day in the hand, timers, shelf, folders, screen time, habits, goals, converter, sums, colours and
// the rest. With a clock and a book of its own; the clipboard of this PC is only asked whether it keeps a history, never what is in it.
internal static partial class WorkDiagnostics
{
	private static void More(BitmapSource picture, Action<string, bool, string> check)
	{
		DateTime now = new DateTime(2027, 1, 1, 10, 24, 0);
		(Func<DateTime> clock, Func<string, bool> on, Func<long> idle) = (WorkDesk.Clock, WorkClock.On, RestView.Idle);
		CultureInfo was = CultureInfo.CurrentCulture;
		CultureInfo.CurrentCulture = new CultureInfo("el-GR");
		WorkDesk.Clock = () => now;
		List<string> rung = new List<string>();
		WorkBell.ForTest = (title, text) => rung.Add(title);
		WidgetTone mac = WidgetTone.Of(StyleKind.Mac, true);
		try
		{
			// ----- day plan: a block goes half an hour later, gets longer, and never leaves the day
			WorkBook b = new WorkBook { Blocks = { new WorkBlock { Id = "p", Text = "Report", Day = WorkDesk.Key(now), From = 660, To = 720 } } };
			WorkDesk.Use(b);
			WidgetWindow w = Open("plan", "L", mac);
			WorkDay day = Inside(w.Card).OfType<WorkDay>().Single();
			WorkBlock p = b.Blocks[0];
			day.QaDrag("p", 660, 30, false);
			string moved = p.From + "-" + p.To;
			day.QaDrag("p", 690, 47, true);
			string longer = p.From + "-" + p.To;
			day.QaDrag("p", 690, 2000, false);
			check("work-plan-dragged", moved == "690-750" && longer == "690-795" && p.To == 1440 && p.To - p.From == 105, moved + " " + longer + " " + p.From + "-" + p.To);
			w.Leave(false);
			string Said((string Name, int? From, int? To) x) => x.Name + "|" + x.From + "|" + x.To;
			string blocks = string.Join(" ", new[] { "Report 9-11", "Lunch 13:00", "gym 18:00 1h 30m", "call at 9:30 20 min", "Write" }.Select(x => Said(WorkWords.Block(x))));
			int free = PlanView.Free(new List<(int, int)> { (600, 660), (660, 700), (800, 900) }, 610);
			check("work-plan-words", blocks == "Report|540|660 Lunch|780| Gym|1080|1170 Call|570|590 Write||" && free >= 700 && free < 800, blocks + " free " + free);

			// ----- timers: typed, held, gone on, ended (told once), seen
			WorkDesk.Use(b = new WorkBook());
			WorkClock.On = k => k is "timers" or "rest";
			w = Open("timers", "M", mac);
			WorkField f = Inside(w.Card).OfType<WorkField>().First();
			f.Text = "4 min tea";
			Press(f, Key.Return);
			w.Card.UpdateLayout();
			WorkTimer t = b.Timers.Single();
			bool runs = t.Until == now.ToUniversalTime().AddMinutes(4.0).Ticks;
			void Dial() => typeof(ButtonBase).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(Inside(w.Card).OfType<WorkDial>().First(), null);
			now = now.AddSeconds(60.0);
			Dial();
			bool held = t is { Until: 0L, Left: 180 } && WorkClock.Next(b) == null;
			now = now.AddMinutes(30.0);
			Dial();
			bool goes = t.Until == now.ToUniversalTime().AddSeconds(180.0).Ticks && t.Left == 0;
			now = now.AddSeconds(181.0);
			WorkClock.Look();
			WorkClock.Look();
			w.Refresh(Environment.TickCount64, false);
			bool says = Inside(w.Card).OfType<System.Windows.Controls.TextBlock>().Any(x => x.Text == "Time is up");
			bool ended = t.Ended > 0L && rung.Count == 1 && WorkClock.Next(b) == null;
			Dial();
			check("work-timers", runs && held && goes && ended && says && t is { Ended: 0L, Until: 0L }, $"runs {runs}, held {held}, goes {goes}, ended {ended}, says {says}, rung {rung.Count}");
			w.Leave(false);

			// ----- clipboard: the card asks Windows and is told honestly
			Task<string> state = ClipboardView.QaState();
			for (int i = 0; i < 40 && !state.IsCompleted; i++)
			{
				Rest(50);
			}
			check("work-clipboard-asked", state.IsCompletedSuccessfully, state.IsCompletedSuccessfully ? state.Result : state.Exception?.GetBaseException().GetType().Name ?? "no answer");

			// ----- shelf: kept as names only; dragged out as a copy or a link
			List<string> shelf = new List<string>();
			string exe = Environment.ProcessPath!, dll = typeof(WorkDiagnostics).Assembly.Location.Length > 0 ? typeof(WorkDiagnostics).Assembly.Location : Path.ChangeExtension(exe, ".dll");
			ShelfView.Put(shelf, new[] { exe, "https://www.wikipedia.org/" });
			ShelfView.Put(shelf, new[] { dll, exe.ToUpperInvariant() });
			DataObject packed = ShelfView.Pack(shelf.ToArray());
			string[] files = (string[])packed.GetData(DataFormats.FileDrop);
			check("work-shelf", shelf.Count == 3 && shelf[0] == dll && files.Length == 2 && ((string)packed.GetData(DataFormats.UnicodeText)).StartsWith("https://", StringComparison.Ordinal) && !packed.GetDataPresent("Preferred DropEffect") && File.Exists(exe), string.Join(" ", packed.GetFormats()));

			// ----- folders: the newest file of this program's own folder (read only), and one that is not there
			System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
			FoldersView.Newest found = FoldersView.Find(AppContext.BaseDirectory, 1500), none = FoldersView.Find(Path.Combine(AppContext.BaseDirectory, "no such folder"), 1500);
			check("work-folders", found is { There: true, File: not null } && none is { There: false, File: null }, sw.ElapsedMilliseconds + " ms for both");

			// ----- screen time: by the day, parted at midnight
			Dictionary<int, Dictionary<string, double>> screen = new Dictionary<int, Dictionary<string, double>>();
			Habits.CountDay(screen, "a", 30.0, new DateTime(2027, 1, 1, 12, 0, 0));
			Habits.CountDay(screen, "a", 30.0, new DateTime(2027, 1, 2, 0, 10, 0));
			Habits.CountDay(screen, "b", 5.0, new DateTime(2027, 1, 2, 9, 0, 0));
			int[] days = screen.Keys.OrderBy(d => d).ToArray();
			check("work-screen-days", days.Length == 2 && Math.Abs(screen[days[0]]["a"] - 50.0) < 0.001 && Math.Abs(screen[days[1]]["a"] - 10.0) < 0.001 && screen[days[1]]["b"] == 5.0, string.Join(" ", screen.Select(d => string.Join("+", d.Value.Values))));

			// ----- habits and goals
			WorkHabit h = new WorkHabit { Name = "Walk", Days = { "2026-12-29", "2026-12-30", "2026-12-31", "2026-12-27" } };
			int before = HabitsView.Streak(h, now.Date);
			h.Days.Add("2027-01-01");
			double[] steps = new[] { 5.0, 42.2, 100.0, 300.0, 1500.0, 1250000.0 }.Select(GoalsView.Push).ToArray();
			check("work-habits", before == 3 && HabitsView.Streak(h, now.Date) == 4 && HabitsView.Streak(h, now.Date.AddDays(2.0)) == 0, before.ToString(CultureInfo.InvariantCulture));
			check("work-goal-steps", steps.SequenceEqual(new[] { 0.1, 1.0, 2.0, 5.0, 50.0, 50000.0 }), string.Join(" ", steps));

			Sums(mac, now, check);

			// ----- rest: in time, not while nobody is there, and the card goes back by itself
			WorkDesk.Use(b = new WorkBook());
			rung.Clear();
			long away = 0L;
			RestView.Idle = () => away;
			w = Open("rest", "M", mac);
			bool counts = b.RestAt == now.ToUniversalTime().AddMinutes(20.0).Ticks && !w.InFront;
			now = now.AddMinutes(20.0);
			WorkClock.Look();
			w.Refresh(Environment.TickCount64, false);
			bool rests = b.RestFrom > 0L && w.InFront && WorkClock.Next(b) == now.ToUniversalTime().AddSeconds(20.0);
			now = now.AddSeconds(20.0);
			WorkClock.Look();
			w.Refresh(Environment.TickCount64, false);
			bool over = b.RestFrom == 0L && !w.InFront && b.RestAt == now.ToUniversalTime().AddMinutes(20.0).Ticks;
			away = 600000L;
			now = now.AddMinutes(20.0);
			WorkClock.Look();
			bool quiet = b.RestFrom == 0L && b.RestAt > now.ToUniversalTime().Ticks && rung.Count == 0;
			away = 0L;
			(b.RestSound, b.RestStay, b.RestEvery) = (true, true, 60);
			now = now.AddMinutes(20.0);
			WorkClock.Look();
			w.Refresh(Environment.TickCount64, false);
			bool stays = b.RestFrom > 0L && !w.InFront && rung.Count == 1 && WorkClock.Next(b) == now.ToUniversalTime().AddMinutes(5.0);
			check("work-rest", counts && rests && over && quiet && stays, $"counts {counts}, rests {rests}, over {over}, nobody there {quiet}, stays {stays}");
			w.Leave(false);

			// ----- all of them at once, and then nothing happens
			WorkDesk.Clock = clock;
			WorkDesk.Use(b = new WorkBook { Timers = { new WorkTimer { Name = "Tea", Length = 600 } }, Tasks = { new WorkTask { Text = "one" } }, Habits = { new WorkHabit { Name = "Walk" } }, Goals = { new WorkGoal { Name = "Read", Done = 20.0 } }, Colours = { "C8692F" } });
			sw.Restart();
			List<WidgetWindow> all = Kinds.Select(k => Open(k, "M", mac)).ToList();
			double opened = sw.Elapsed.TotalMilliseconds;
			(double busy, string what) = QuietCount.During(5000, 2000);   // (the timer that ended above beats for four seconds)
			all.ForEach(x => x.Leave(false));
			if (busy >= 4.0)
			{
				// which one is it?
				what = string.Join(", ", Kinds.Select(k =>
				{
					WidgetWindow one = Open(k, "M", mac);
					double own = QuietCount.During(400, 500).PerSecond;
					one.Leave(false);
					return k + " " + own.ToString("0");
				}));
			}
			check("work-at-rest", busy < 4.0, $"{all.Count} cards in {opened:0} ms, {busy:0.0} a second: {what}");
		}
		finally
		{
			CultureInfo.CurrentCulture = was;
			(WorkDesk.Clock, WorkClock.On, WorkBell.ForTest, RestView.Idle) = (clock, on, null, idle);
			WorkDesk.Use(new WorkBook());
		}

		// ----- colours: the three ways to write one, the list, and the magnifier over a made-up picture
		string hsl = ColourView.Hsl(Color.FromRgb(0xC8, 0x69, 0x2F)) + " / " + ColourView.Hsl(Colors.Black) + " / " + ColourView.Hsl(Color.FromRgb(0x40, 0x80, 0xFF));
		List<string> kept = new List<string>();
		foreach (string hex in new[] { "112233", "AABBCC", "112233" })
		{
			ColourView.Put(kept, hex);
		}
		byte[] dots = { 0x2F, 0x69, 0xC8, 0, 0x10, 0x20, 0x30, 0 };
		ColourLens lens = new ColourLens(BitmapSource.Create(2, 1, 96.0, 96.0, PixelFormats.Bgr32, null, dots, 8));
		lens.Measure(new Size(200.0, 100.0));
		lens.Arrange(new Rect(0.0, 0.0, 200.0, 100.0));
		Color chosen = default;
		lens.Chosen = c => chosen = c;
		lens.Show(new Point(150.0, 20.0));
		lens.Choose();
		check("work-colour", hsl == "23, 62%, 48% / 0, 0%, 0% / 220, 100%, 63%" && string.Join(" ", kept) == "112233 AABBCC" && chosen == Color.FromRgb(0x30, 0x20, 0x10) && lens.Of(0, 0) == Color.FromRgb(0xC8, 0x69, 0x2F), hsl + " " + chosen);
	}

	// ----- converter and the line for sums

	private static void Sums(WidgetTone tone, DateTime now, Action<string, bool, string> check)
	{
		WidgetWindow w = Open("convert", "M", tone, i => i.Set["value"] = "12");
		WorkField f = Inside(w.Card).OfType<WorkField>().Single();
		string Shows() => string.Join(" ", Inside(w.Card).OfType<System.Windows.Controls.TextBlock>().Where(x => x.IsVisible || x.Text.Length > 0).Select(x => x.Text));
		List<string> wrong = new List<string>();
		foreach ((string typed, string shows) in new[] { ("5 km in mi", "3,10"), ("2*3", "3,72"), ("20 °C", "68"), ("1,5 kg", "3,30"), ("100 kg in g", "100.000"), ("200 mod 3", "2.000"), ("5 nonsense", "") })
		{
			f.Text = typed;
			Press(f, Key.Return);
			if (!Shows().Contains(shows, StringComparison.Ordinal))
			{
				wrong.Add(typed + " -> " + Shows());
			}
		}
		check("work-convert", wrong.Count == 0, wrong.Count > 0 ? string.Join(" ; ", wrong) : Shows());
		w.Leave(false);
		// 18:00 here, in a city behind and one before us, whatever the zone of this PC is
		DateTime utc = new DateTime(2027, 1, 1, 9, 0, 0, DateTimeKind.Utc), at = ConvertView.Moment(utc, "New York", 18 * 60);
		check("work-zones", at == new DateTime(2027, 1, 1, 23, 0, 0, DateTimeKind.Utc) && ConvertView.Moment(utc, "Tokyo", 9 * 60) == new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc) && ConvertView.Moment(utc, "Tokyo", null) == utc, at.ToString("s", CultureInfo.InvariantCulture));

		WorkBook b = WorkDesk.Book;
		w = Open("calc", "M", tone);
		f = Inside(w.Card).OfType<WorkField>().Single();
		f.Text = "12*3+";
		string half = Shows();
		f.Text = "12*3+0,5";
		string whole = Shows();
		Press(f, Key.Return);
		string answer = f.Text;
		f.Text = "1/0";
		Press(f, Key.Return);
		string odd = Shows();
		w.Card.UpdateLayout();
		WidgetWindow line = Open("calc", "S", tone);
		WorkField g = Inside(line.Card).OfType<WorkField>().Single();
		g.Text = "2^10";
		line.Card.UpdateLayout();
		bool closes = line.View.Closable;
		string s = string.Join(" ", Inside(line.Card).OfType<System.Windows.Controls.TextBlock>().Select(x => x.Text));
		check("work-calc", half.Contains("= 36", StringComparison.Ordinal) && whole.Contains("= 36,5", StringComparison.Ordinal) && answer == "36,5" && b.Sums.SequenceEqual(new[] { "12*3+0,5|36.5" }) && s.Contains("= 1.024", StringComparison.Ordinal) && !closes && odd.Length > 0, half + " / " + whole + " / " + answer + " / " + odd + " / " + s);
		w.Leave(false);
		line.Leave(false);
	}
}
