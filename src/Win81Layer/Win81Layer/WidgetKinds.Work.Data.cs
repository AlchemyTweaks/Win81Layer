#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Win81Layer;

// WHAT THE WORK CARDS KNOW: everything the user types into them, in one file on this PC (work.json), and the moments something of it
// is due. Nothing of it is sent anywhere or written into the log.
//
//   WorkBook    the file: tasks, blocks of the day, timers, habits, goals, the shelf, project folders, colours, sums.
//   WorkDesk    reads it once in the background when the first card asks for it, changes it, keeps the last deletion for an undo.
//   WorkClock   one timer for all of them, set to the very moment the next timer, task or rest is due. No beat; none: no timer.
//   WorkBell    what is told when such a moment comes, in one place.

internal sealed class WorkTask
{
	public string Id { get; set; } = WorkDesk.NewId();

	public string Text { get; set; } = "";

	public string? Day { get; set; }   // yyyy-MM-dd

	public string? At { get; set; }   // HH:mm

	public long Done { get; set; }   // UTC ticks

	public bool Told { get; set; }   // the bell has rung for it
}

internal sealed class WorkBlock
{
	public string Id { get; set; } = WorkDesk.NewId();

	public string Text { get; set; } = "";

	public string Day { get; set; } = "";

	public int From { get; set; }   // minutes since midnight

	public int To { get; set; }
}

internal sealed class WorkTimer
{
	public string Id { get; set; } = WorkDesk.NewId();

	public string Name { get; set; } = "";

	public int Length { get; set; } = 300;   // seconds

	public long Until { get; set; }   // it runs: when it ends, UTC ticks

	public int Left { get; set; }   // it pauses: seconds left

	public long Ended { get; set; }   // it has ended and nobody has answered yet
}

// The one stopwatch. Since: it runs from then; Had: what it had before, in milliseconds.
internal sealed class WorkWatch
{
	public long Since { get; set; }

	public long Had { get; set; }

	public List<long> Laps { get; set; } = new List<long>();

	internal long At(DateTime utc) => Had + (Since > 0L ? Math.Max(0L, (utc.Ticks - Since) / TimeSpan.TicksPerMillisecond) : 0L);
}

internal sealed class WorkHabit
{
	public string Id { get; set; } = WorkDesk.NewId();

	public string Name { get; set; } = "";

	public List<string> Days { get; set; } = new List<string>();
}

internal sealed class WorkGoal
{
	public string Id { get; set; } = WorkDesk.NewId();

	public string Name { get; set; } = "";

	public double Done { get; set; }

	public double Whole { get; set; } = 100.0;

	public string Unit { get; set; } = "%";
}

// What was deleted last, each with the place it had.
internal sealed class WorkGone
{
	public string Kind { get; set; } = "";

	public string Says { get; set; } = "";

	public long When { get; set; }

	public List<int> Places { get; set; } = new List<int>();

	public List<string> Things { get; set; } = new List<string>();
}

internal sealed class WorkBook
{
	public int Version { get; set; } = 1;

	public List<WorkTask> Tasks { get; set; } = new List<WorkTask>();

	public List<WorkBlock> Blocks { get; set; } = new List<WorkBlock>();

	public List<WorkTimer> Timers { get; set; } = new List<WorkTimer>();

	public WorkWatch Watch { get; set; } = new WorkWatch();

	public List<WorkHabit> Habits { get; set; } = new List<WorkHabit>();

	public List<WorkGoal> Goals { get; set; } = new List<WorkGoal>();

	public List<string> Shelf { get; set; } = new List<string>();

	public List<string> Folders { get; set; } = new List<string>();

	public List<string> Colours { get; set; } = new List<string>();

	public List<string> Sums { get; set; } = new List<string>();

	public long RestAt { get; set; }   // when the next rest is, or this one ends, UTC ticks; 0: it is not counted

	public long RestFrom { get; set; }   // it rests since then

	public int RestEvery { get; set; }   // minutes; 0: 20

	public bool RestOff { get; set; }

	public bool RestSound { get; set; }

	public bool RestStay { get; set; }   // it does not come in front of the windows

	public WorkGone? Gone { get; set; }
}

internal static class WorkDesk
{
	private const string StateName = "work";

	internal static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "work.json");

	private static readonly JsonSerializerOptions Json = new JsonSerializerOptions { WriteIndented = false, PropertyNameCaseInsensitive = true, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault };

	internal static readonly string[] Kinds = { "tasks", "plan", "timers", "habits", "goals", "shelf", "folders", "colour", "calc", "rest" };

	internal static WorkBook Book { get; private set; } = new WorkBook();

	// The file has been read: only then is anything shown or changed.
	internal static bool Ready { get; private set; }

	private static bool _asked;

	// (the tests set another time)
	internal static Func<DateTime> Clock = () => DateTime.Now;

	internal static DateTime Now => Clock();

	internal static DateTime Utc => Clock().ToUniversalTime();

	internal static string NewId() => Guid.NewGuid().ToString("N").Substring(0, 8);

	internal static string Key(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

	internal static DateTime? Day(string? key) => DateTime.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime d) ? d : null;

	internal static WorkBook? Read(string json)
	{
		try
		{
			WorkBook? b = JsonSerializer.Deserialize<WorkBook>(json, Json);
			if (b == null)
			{
				return null;
			}
			b.Tasks = Clean(b.Tasks, t => !string.IsNullOrWhiteSpace(t.Text));
			b.Blocks = Clean(b.Blocks, t => Day(t.Day) != null && t.From >= 0 && t.To > t.From && t.To <= 1440);
			b.Timers = Clean(b.Timers, t => t.Length is > 0 and <= 360000);
			b.Habits = Clean(b.Habits, t => !string.IsNullOrWhiteSpace(t.Name));
			b.Goals = Clean(b.Goals, t => double.IsFinite(t.Done) && double.IsFinite(t.Whole) && t.Whole > 0.0);
			b.Shelf = Clean(b.Shelf, t => t.Length > 0);
			b.Folders = Clean(b.Folders, t => t.Length > 0);
			b.Colours = Clean(b.Colours, t => t.Length == 6 && t.All(char.IsAsciiHexDigit));
			b.Sums = Clean(b.Sums, t => t.Length > 0);
			b.Watch ??= new WorkWatch();
			b.Watch.Laps ??= new List<long>();
			foreach (WorkHabit h in b.Habits)
			{
				h.Days ??= new List<string>();
			}
			return b;
		}
		catch
		{
			return null;
		}
	}

	private static List<T> Clean<T>(List<T>? list, Func<T, bool> good) where T : class => (list ?? new List<T>()).Where(x => x != null && good(x)).ToList();

	internal static string Write(WorkBook b) => JsonSerializer.Serialize(b, Json);

	// The first card that needs it: read in the background, then every card that waits for it is filled.
	internal static void Want()
	{
		if (_asked || SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		_asked = true;
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		Task.Run(delegate
		{
			WorkBook? book = null;
			try
			{
				string? json = DurableStateStore.Read(StateName, FilePath, null, j => Read(j) != null, 4).Json;
				book = json == null ? null : Read(json);
			}
			catch (Exception ex)
			{
				Logger.Log("Work cards: not read: " + ex.GetType().Name);
			}
			ui.BeginInvoke(DispatcherPriority.Normal, (Action)delegate
			{
				Use(book ?? new WorkBook());
				foreach (string kind in Kinds)
				{
					Widgets.Refresh(kind);
				}
				WorkClock.Begin(ui);
				Widgets.Plan();
			});
		});
	}

	internal static void Use(WorkBook book)
	{
		Tidy(book, Now);
		Book = book;
		Ready = true;
	}

	// What nobody needs any more goes: tasks done a week ago, plans of past days, a deletion of yesterday, marks older than a year.
	internal static void Tidy(WorkBook b, DateTime now)
	{
		long week = now.ToUniversalTime().AddDays(-7.0).Ticks;
		b.Tasks.RemoveAll(t => t.Done > 0L && t.Done < week);
		string today = Key(now);
		b.Blocks.RemoveAll(x => string.CompareOrdinal(x.Day, today) < 0);
		if (b.Gone != null && b.Gone.When < now.ToUniversalTime().AddDays(-1.0).Ticks)
		{
			b.Gone = null;
		}
		string year = Key(now.AddDays(-370.0));
		foreach (WorkHabit h in b.Habits)
		{
			h.Days.RemoveAll(d => string.CompareOrdinal(d, year) < 0);
		}
	}

	internal static void Save()
	{
		if (SettingsStore.ReadOnlyDiagnostics || !Ready)
		{
			return;
		}
		try
		{
			DurableStateStore.CommitSoon(StateName, FilePath, Write(Book), j => Read(j) != null);
		}
		catch (Exception ex)
		{
			Logger.Log("Work cards: not saved: " + ex.GetType().Name);
		}
	}

	// Every change of the book goes through here: it is saved, the cards of this kind show it, and the clock is set again.
	internal static void Change(string kind, Action<WorkBook> change)
	{
		if (!Ready)
		{
			return;
		}
		change(Book);
		Save();
		Widgets.Refresh(kind);
		WorkClock.Plan();
		Widgets.Plan();
	}

	// ----- the last deletion can be taken back, also after a restart

	internal static void Remove<T>(string kind, List<T> from, Func<T, bool> which, string says)
	{
		List<int> places = Enumerable.Range(0, from.Count).Where(i => which(from[i])).ToList();
		if (places.Count == 0 || !Ready)
		{
			return;
		}
		Change(kind, b =>
		{
			b.Gone = new WorkGone { Kind = kind, Says = says, When = Utc.Ticks, Places = places, Things = places.Select(i => JsonSerializer.Serialize(from[i], Json)).ToList() };
			for (int i = places.Count - 1; i >= 0; i--)
			{
				from.RemoveAt(places[i]);
			}
		});
	}

	internal const double UndoSeconds = 10.0;

	// Just deleted: the card offers to take it back for a few seconds. (In its menu that stays possible until the next deletion.)
	internal static bool JustGone(string kind) => Book.Gone is WorkGone g && g.Kind == kind && Utc.Ticks - g.When is >= 0L and < (long)(UndoSeconds * 1e7);

	internal static void Undo(string kind)
	{
		if (Book.Gone is not WorkGone g || g.Kind != kind)
		{
			return;
		}
		Change(kind, b =>
		{
			b.Gone = null;
			switch (kind)
			{
			case "tasks": Back(b.Tasks, g); break;
			case "plan": Back(b.Blocks, g); break;
			case "timers": Back(b.Timers, g); break;
			case "habits": Back(b.Habits, g); break;
			case "goals": Back(b.Goals, g); break;
			case "shelf": Back(b.Shelf, g); break;
			case "folders": Back(b.Folders, g); break;
			case "colour": Back(b.Colours, g); break;
			case "calc": Back(b.Sums, g); break;
			}
		});
	}

	private static void Back<T>(List<T> into, WorkGone g)
	{
		for (int i = 0; i < Math.Min(g.Places.Count, g.Things.Count); i++)
		{
			if (JsonSerializer.Deserialize<T>(g.Things[i], Json) is T thing)
			{
				into.Insert(Math.Clamp(g.Places[i], 0, into.Count), thing);
			}
		}
	}

	// From one place of a list to another; to: the place it has afterwards.
	internal static void Move<T>(List<T> list, T thing, int to)
	{
		if (list.Remove(thing))
		{
			list.Insert(Math.Clamp(to, 0, list.Count), thing);
		}
	}
}

// What a card says when its time has come, in one place: our own sound, if one is chosen, and while our own notifications are on one of them, for
// the desktop may be covered. The card shows the rest itself.
internal static class WorkBell
{
	internal static Action<string, string>? ForTest;

	internal static void Ring(string title, string text)
	{
		if (ForTest != null)
		{
			ForTest(title, text);
			return;
		}
		if (!SettingsStore.ReadOnlyDiagnostics)
		{
			NoticesWatch.Bell(title, text);
			SoundSets.Ring();
		}
	}
}

// Wakes once, at the moment the next timer, task or rest is due, whether its card can be seen or not. Only for cards that stand on
// the desktop: one that was closed is not heard of. What came due while the PC was off or asleep is told once, when it is back.
internal static class WorkClock
{
	private static DispatcherTimer? _timer;

	private static Dispatcher? _ui;

	private static bool _watches;

	internal static Func<string, bool> On = Widgets.Any;

	internal static void Begin(Dispatcher ui)
	{
		_ui = ui;
		Look();
	}

	// The next moment, UTC; null: nothing waits.
	internal static DateTime? Next(WorkBook b)
	{
		long next = long.MaxValue;
		if (On("timers"))
		{
			foreach (WorkTimer t in b.Timers)
			{
				if (t.Until > 0L)
				{
					next = Math.Min(next, t.Until);
				}
			}
		}
		if (On("tasks"))
		{
			foreach (WorkTask t in b.Tasks)
			{
				if (DueOf(t) is DateTime due)
				{
					next = Math.Min(next, due.Ticks);
				}
			}
		}
		if (On("rest") && b.RestAt > 0L)
		{
			next = Math.Min(next, b.RestAt);
		}
		return next == long.MaxValue ? null : new DateTime(next, DateTimeKind.Utc);
	}

	// The moment a task rings: only one with a time, once.
	internal static DateTime? DueOf(WorkTask t) => t.Done == 0L && !t.Told && WorkDesk.Day(t.Day) is DateTime day && WorkWords.Time(t.At) is int minutes ? day.AddMinutes(minutes).ToUniversalTime() : null;

	internal static void Plan()
	{
		if (_ui == null || SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		DateTime? next = Next(WorkDesk.Book);
		Watch(next != null);
		if (next == null)
		{
			_timer?.Stop();
			return;
		}
		if (_timer == null)
		{
			_timer = new DispatcherTimer(DispatcherPriority.Normal, _ui);
			_timer.Tick += delegate { Look(); };
		}
		_timer.Stop();
		_timer.Interval = TimeSpan.FromMilliseconds(Math.Clamp((next.Value - WorkDesk.Utc).TotalMilliseconds + 15.0, 1.0, 20.0 * 86400000.0));
		_timer.Start();
	}

	// What is due now: each is marked, its card refreshed, and all of it told at once.
	internal static void Look()
	{
		WorkBook b = WorkDesk.Book;
		DateTime now = WorkDesk.Utc;
		List<(string Title, string Text)> says = new List<(string, string)>();
		bool changed = false;
		if (On("timers"))
		{
			foreach (WorkTimer t in b.Timers.Where(t => t.Until > 0L && t.Until <= now.Ticks))
			{
				(t.Ended, t.Until, t.Left) = (t.Until, 0L, 0);
				says.Add((t.Name, "Time is up: " + WorkWords.Length(t.Length)));
				changed = true;
			}
			if (changed)
			{
				Widgets.Refresh("timers");
			}
		}
		if (On("tasks"))
		{
			bool any = false;
			foreach (WorkTask t in b.Tasks.Where(t => DueOf(t) is DateTime due && due <= now))
			{
				t.Told = any = changed = true;
				says.Add((t.Text, "Due " + (WorkDesk.Day(t.Day) == WorkDesk.Now.Date ? "now" : WorkWords.Day(WorkDesk.Day(t.Day)!.Value, WorkDesk.Now.Date).ToLowerInvariant()) + ", " + WorkWords.Clock(WorkWords.Time(t.At)!.Value)));
			}
			if (any)
			{
				Widgets.Refresh("tasks");
			}
		}
		if (On("rest") && b.RestAt > 0L && b.RestAt <= now.Ticks)
		{
			changed = true;
			RestView.Due(b, now, says);
			Widgets.Refresh("rest");
		}
		if (changed)
		{
			WorkDesk.Save();
			Widgets.Plan();
		}
		if (says.Count > 0)
		{
			WorkBell.Ring(says[0].Title + (says.Count > 1 ? " and " + (says.Count - 1) + " more" : ""), says[0].Text);
		}
		Plan();
	}

	// The PC was asleep, or its clock was set: a timer of Windows does not count that.
	private static void Watch(bool on)
	{
		if (_watches == on)
		{
			return;
		}
		_watches = on;
		if (on)
		{
			SystemEvents.PowerModeChanged += Woke;
			SystemEvents.TimeChanged += Set;
		}
		else
		{
			SystemEvents.PowerModeChanged -= Woke;
			SystemEvents.TimeChanged -= Set;
		}
	}

	private static void Woke(object? sender, PowerModeChangedEventArgs e)
	{
		if (e.Mode == PowerModes.Resume)
		{
			Set(sender, e);
		}
	}

	private static void Set(object? sender, EventArgs e) => _ui?.BeginInvoke(DispatcherPriority.Background, (Action)Look);
}
