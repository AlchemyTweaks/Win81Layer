#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// What the work cards show in the gallery and in the tests. Nothing of it is the user's.
internal static class WorkSample
{
	// "usual", "empty", "full" (long words, many lines)
	internal static string State = "usual";

	internal static DateTime Now => DateTime.Today.AddHours(10.0).AddMinutes(24.0);

	internal static WorkBook Book => State switch { "empty" => new WorkBook(), "full" => Full(), _ => Usual() };

	private static string D(int days) => WorkDesk.Key(Now.AddDays(days));

	private static WorkBook Usual()
	{
		long utc = Now.ToUniversalTime().Ticks;
		WorkBook b = new WorkBook
		{
			Tasks =
			{
				new WorkTask { Id = "a", Text = "Send the invoice", Day = D(-1) }, new WorkTask { Id = "b", Text = "Call the bank", Day = D(0), At = "12:30" }, new WorkTask { Id = "c", Text = "Παρουσίαση για το συνέδριο", Day = D(0) },
				new WorkTask { Id = "d", Text = "Buy coffee and filters" }, new WorkTask { Id = "e", Text = "Renew the domain", Day = D(1) }, new WorkTask { Id = "f", Text = "Dentist", Day = D(4), At = "09:15" }, new WorkTask { Id = "g", Text = "Water the plants", Day = D(0), Done = utc }, new WorkTask { Id = "h", Text = "Back up the laptop", Done = utc }
			},
			Blocks =
			{
				new WorkBlock { Id = "a", Text = "Write the report", Day = D(0), From = 540, To = 660 }, new WorkBlock { Id = "b", Text = "Lunch", Day = D(0), From = 780, To = 825 }, new WorkBlock { Id = "c", Text = "Edit the video", Day = D(0), From = 870, To = 1020 }
			},
			Timers = { new WorkTimer { Id = "a", Name = "Tea", Length = 240, Until = utc + 158L * 10000000L }, new WorkTimer { Id = "b", Name = "Laundry", Length = 3000, Left = 1725 }, new WorkTimer { Id = "c", Name = "Stretch", Length = 600 } },
			Watch = { Had = 754000L },
			Habits =
			{
				new WorkHabit { Id = "a", Name = "Walk", Days = { D(-6), D(-5), D(-3), D(-2), D(-1), D(0) } }, new WorkHabit { Id = "b", Name = "Read", Days = { D(-5), D(-4), D(-1) } }, new WorkHabit { Id = "c", Name = "No sugar", Days = { D(-6), D(-4), D(-3), D(-2), D(-1) } }
			},
			Goals = { new WorkGoal { Id = "a", Name = "Read", Done = 184.0, Whole = 300.0, Unit = "pages" }, new WorkGoal { Id = "b", Name = "New site", Done = 65.0 }, new WorkGoal { Id = "c", Name = "Save", Done = 1500.0, Whole = 1500.0, Unit = "€" } },
			Colours = { "C8692F", "2F6F6A", "E9C46A", "5B4B8A", "B23A48", "F4EDE4", "3E5C38", "8C6A4F" },
			Sums = { "1250 * 1.24|1550", "18 * 7|126", "sqrt(2)|1.4142135623730951" }
		};
		return b;
	}

	private static WorkBook Full()
	{
		WorkBook b = Usual();
		string[] words =
		{
			"Ηλεκτροεγκεφαλογράφημα και ωτορινολαρυγγολόγος", "Συνεννόηση με τον λογιστή", "Αντικαταστατικότητα", "Μεταφορά της ιστοσελίδας σε νέο διακομιστή",
			"A task with a very long name that cannot fit on a card of any size", "Γυμναστήριο"
		};
		b.Tasks.InsertRange(0, words.Select((w, i) => new WorkTask { Id = "x" + i, Text = w, Day = D(i - 4), At = i % 2 == 0 ? "18:45" : null }));
		b.Tasks.AddRange(Enumerable.Range(0, 12).Select(i => new WorkTask { Id = "y" + i, Text = "Number " + (i + 1) }));
		b.Blocks = words.Take(5).Select((w, i) => new WorkBlock { Id = "x" + i, Text = w, Day = D(0), From = 420 + i * 120, To = 420 + i * 120 + (i % 2 == 0 ? 105 : 30) }).ToList();
		b.Blocks.Add(new WorkBlock { Id = "z", Text = "At the same time", Day = D(0), From = 450, To = 570 });
		b.Timers.InsertRange(0, words.Take(4).Select((w, i) => new WorkTimer { Id = "x" + i, Name = w, Length = 5400, Until = i == 1 ? Now.ToUniversalTime().Ticks + 4000L * 10000000L : 0L, Ended = i == 0 ? Now.ToUniversalTime().Ticks : 0L }));
		b.Habits.InsertRange(0, words.Take(5).Select((w, i) => new WorkHabit { Id = "x" + i, Name = w, Days = Enumerable.Range(-20, 21).Where(d => d % (i + 2) != 0).Select(D).ToList() }));
		b.Goals.InsertRange(0, words.Take(5).Select((w, i) => new WorkGoal { Id = "x" + i, Name = w, Done = 125000.0 * i, Whole = 1250000.0, Unit = "σελίδες" }));
		b.Colours = Enumerable.Range(0, 24).Select(i => WidgetTone.Mix(WidgetTone.Hex(0xC8692F), WidgetTone.Hex(0x2F4F6A), i / 23.0)).Select(c => $"{c.R:X2}{c.G:X2}{c.B:X2}").ToList();
		b.Sums = new List<string> { "123456789 * 987654321 / 3.14159265|38811920093938420", "(1 + 2) * (3 + 4) * (5 + 6) * (7 + 8)|3465", "2^200|1606938044258990275541962092341162602522202993782792835301376" };
		return b;
	}
}

// ===== tasks: type and Enter; a day or a time at the end of the line is understood. Today shows what is late, what is for today and what
// has no day; All shows every day under its name. A task dragged under another day moves to that day.

internal sealed class TasksView : WorkView
{
	private WorkField? _field;

	private TextBlock? _meant;

	private FrameworkElement? _none;

	private TextBlock? _noneText;

	private WorkSwitch? _which;

	private bool AllOf => Item.Get("show") == "all";

	internal override bool Titled => true;

	private double RowHigh => Size == "L" ? 28.0 : 26.0;

	private double FieldHigh => Size == "S" ? 26.0 : 30.0;

	protected override double UndoFoot => FieldHigh + 8.0;

	protected override FrameworkElement Make()
	{
		_meant = new TextBlock { FontFamily = Tone.Words, FontSize = Tone.Small, Foreground = Tone.Tiles && !Tone.Contrast ? WidgetTone.B(Tone.Body) : Tone.Accent, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0.0, 0.0, 10.0, 1.0) };
		_field = Field(FieldHigh, Size == "S" ? "New" : "New task", 0xE710, Add, _meant);
		_field.ToolTip = "Write a task and press Enter. A day or a time at the end is understood: \u201Ccall the bank tomorrow 18:00\u201D";
		_field.Typed = Meant;
		_field.Keys = Keyed;
		_which = Size == "S" ? null : new WorkSwitch(Tone, "Show", new[] { "Today", "All" }, AllOf ? 1 : 0, i =>
		{
			Keep("show", i == 1 ? "all" : null);
			Refresh();
		});
		DockPanel foot = new DockPanel { Margin = new Thickness(0.0, 6.0, 0.0, 0.0) };
		if (_which != null)
		{
			foot.Children.Add(To(Put(_which, 8.0), Dock.Right));
		}
		foot.Children.Add(_field);
		List = new WorkList(Tone) { Moved = Dropped };
		_noneText = Sentence("", Size == "S" ? Tone.Small + 1.0 : Tone.Normal);
		_none = new StackPanel { VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Visibility = Visibility.Collapsed, Children = { Put(Glyph(0xE930, Size == "S" ? 18.0 : 22.0, Tone.Ink2), 0.0, 0.0, 0.0, 5.0), _noneText } };
		return new DockPanel { Children = { To(foot, Dock.Bottom), new Grid { Children = { Put(List, -6.0, 0.0, -6.0), _none } } } };
	}

	// ----- what is shown, in which order

	private enum Part { Late, Today, None, Tomorrow, Later, Done }

	private static Part PartOf(WorkTask t, DateTime today)
	{
		if (t.Done > 0L)
		{
			return Part.Done;
		}
		DateTime? day = WorkDesk.Day(t.Day);
		return day == null ? Part.None : day < today ? Part.Late : day == today ? Part.Today : day == today.AddDays(1.0) ? Part.Tomorrow : Part.Later;
	}

	private static string NameOf(Part p) => p switch { Part.Late => "Late", Part.Today => "Today", Part.None => "Any day", Part.Tomorrow => "Tomorrow", Part.Later => "Later", _ => "Done" };

	internal static List<(string Group, WorkTask? Task)> Order(List<WorkTask> tasks, DateTime now, bool all)
	{
		DateTime today = now.Date;
		List<(string, WorkTask?)> list = new List<(string, WorkTask?)>();
		if (!all)
		{
			// what is late comes first; the rest as the user has put it; what was done today stays at the end until tomorrow
			list.AddRange(tasks.Where(t => PartOf(t, today) == Part.Late).Select(t => ("Late", (WorkTask?)t)));
			list.AddRange(tasks.Where(t => PartOf(t, today) is Part.Today or Part.None).Select(t => ("Today", (WorkTask?)t)));
			list.AddRange(tasks.Where(t => t.Done > 0L && new DateTime(t.Done, DateTimeKind.Utc).ToLocalTime().Date == today).OrderBy(t => t.Done).Select(t => ("Done", (WorkTask?)t)));
			return list;
		}
		foreach (Part p in Enum.GetValues<Part>())
		{
			IEnumerable<WorkTask> those = tasks.Where(t => PartOf(t, today) == p);
			those = p == Part.Later ? those.OrderBy(t => t.Day, StringComparer.Ordinal) : p == Part.Done ? those.OrderByDescending(t => t.Done) : those;
			bool named = false;
			foreach (WorkTask t in those)
			{
				if (!named)
				{
					list.Add((NameOf(p), null));
					named = true;
				}
				list.Add((NameOf(p), t));
			}
		}
		return list;
	}

	protected override void Fill()
	{
		if (List == null || List.Dragging)
		{
			return;
		}
		DateTime now = Now, today = now.Date;
		List<(string Group, WorkTask? Task)> order = Order(Book.Tasks, now, AllOf);
		List.Set(order.Select(o => o.Task == null
			? new WorkLine("#" + o.Group, o.Group, Tone.Mac ? 24.0 : 23.0, () => Heading("#" + o.Group, Tone.Mac ? 24.0 : 23.0, o.Group), Group: o.Group, Head: true)
			: new WorkLine(o.Task.Id, o.Task.Text, RowHigh, () => Line(o.Task), r => Update(r, o.Task, o.Group, now), o.Group)));
		int open = order.Count(o => o.Task is { Done: 0L }), done = order.Count(o => o.Task is { Done: > 0L });
		Aside(open > 0 ? open.ToString(Local) : "");
		bool none = order.Count == 0;
		_none!.Visibility = none || (open == 0 && !AllOf && done == 0) ? Visibility.Visible : Visibility.Collapsed;
		_noneText!.Text = AllOf ? "No tasks" : Size == "S" ? "Nothing to do" : "Nothing to do today";
	}

	private WorkRow Line(WorkTask t)
	{
		string id = t.Id;
		WorkTick tick = new WorkTick(Tone, t.Done > 0L, "Done: " + t.Text, on => Tick(id, on), 22.0, Size == "L" ? 17.0 : 16.0) { Margin = new Thickness(-3.0, 0.0, 0.0, 0.0), ToolTip = "Done" };
		WorkRow r = Entry(id, RowHigh, tick, t.Text, end: " ");
		r.Mark!.Margin = new Thickness(-3.0, 0.0, 6.0, 0.0);
		r.Click = delegate { if (Find(id) is WorkTask now) { Edit(r, Written(now, Now), text => Rewrite(id, text)); } };
		r.Tools = Size == "S" ? new (int, string, Action)[] { (0xE711, "Delete", delegate { Remove(id); }) } : new (int, string, Action)[] { (0xE787, "Another day", delegate { AskDay(id); }), (0xE711, "Delete", delegate { Remove(id); }) };
		r.Moves = true;
		return r;
	}

	private void Update(WorkRow r, WorkTask t, string group, DateTime now)
	{
		DateTime today = now.Date;
		DateTime? day = WorkDesk.Day(t.Day);
		int? at = WorkWords.Time(t.At);
		bool done = t.Done > 0L, late = !done && day != null && (day < today || (day == today && at is int m && today.AddMinutes(m) < now));
		WorkTick tick = (WorkTick)r.Mark!;
		tick.Set(done);
		tick.Ring = late && !Tone.Tiles ? Tone.Hot : null;
		r.Title!.Foreground = done ? Tone.Ink2 : Tone.Ink;
		r.Title.TextDecorations = done ? TextDecorations.Strikethrough : null;
		r.Title.FontWeight = late && Tone.Tiles ? FontWeights.SemiBold : FontWeights.Normal;
		string says = done || day == null ? "" : day == today ? at is int a ? WorkWords.Clock(a) : "" : group is "Tomorrow" ? at is int b ? WorkWords.Clock(b) : "" : WorkWords.Day(day.Value, today) + (at is int c && Size == "L" ? ", " + WorkWords.Clock(c) : "");
		if (Size == "S" && !late)
		{
			says = at != null && day == today && !done ? says : "";
		}
		else if (Size == "S")
		{
			says = "";   // (the red mark says it, there is no room for more)
		}
		r.End!.Text = says;
		r.End.Foreground = late ? Tone.Hot : Tone.Ink2;
		r.End.Visibility = says.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		r.Mark!.ToolTip = done ? "Not done yet" : "Done";
		AutomationProperties.SetName(r, t.Text + (done ? ", done" : late ? ", late" : "") + (says.Length > 0 ? ", " + says : ""));
	}

	private WorkTask? Find(string id) => Book.Tasks.Find(t => t.Id == id);

	// At midnight today is another day; a task with a time is late after it, and the clock of the work cards refreshes it then.
	protected override long Later(long now) => now + (long)Math.Clamp((Now.Date.AddDays(1.0) - Now).TotalMilliseconds + 500.0, 500.0, 90000000.0);

	// ----- what the user does

	private bool _plain;

	// What is understood of the line, while it is typed.
	private void Meant(string text)
	{
		WorkWords.Due d = WorkWords.Task(text, Now);
		_meant!.Text = d.Day is not DateTime day ? "" : (Size == "S" ? WorkWords.Day(day, Now.Date) is { Length: > 8 } ? day.ToString("d/M", CultureInfo.InvariantCulture) : WorkWords.Day(day, Now.Date) : WorkWords.Day(day, Now.Date) + (d.At is int m ? " " + WorkWords.Clock(m) : ""));
	}

	private void Add(string text)
	{
		WorkWords.Due d = WorkWords.Task(text, Now);
		WorkTask t = new WorkTask { Text = d.Text, Day = d.Day is DateTime day ? WorkDesk.Key(day) : null, At = d.At is int m ? WorkWords.TimeKey(m) : null };
		_field!.Text = "";
		Do(b => b.Tasks.Add(t));
		List?.Show(t.Id);
	}

	private void Tick(string id, bool on) => Do(b =>
	{
		if (Find(id) is WorkTask t)
		{
			t.Done = on ? WorkDesk.Utc.Ticks : 0L;
		}
	});

	// A task as it would be typed.
	internal static string Written(WorkTask t, DateTime now) => t.Text + When(t, now);

	private static string When(WorkTask t, DateTime now) => WorkDesk.Day(t.Day) is DateTime d && WorkWords.Time(t.At) is int m ? " " + WorkWords.Date(d, now.Date) + " " + WorkWords.TimeKey(m) : "";

	private void Rewrite(string id, string text) => Do(b =>
	{
		if (Find(id) is WorkTask t)
		{
			Rewrite(t, text, Now);
		}
	});

	// A task was written anew. What was not typed stays: the day and the time while they stand there as they were offered, and the day
	// when only a time was added.
	internal static void Rewrite(WorkTask t, string text, DateTime now)
	{
		text = text.Trim();
		string when = When(t, now);
		string line = " " + text + " ";
		int at = when.Length > 0 ? line.LastIndexOf(when + " ", StringComparison.Ordinal) : -1;
		if (at >= 0)
		{
			string words = (line.Substring(0, at).Trim() + " " + line.Substring(at + when.Length).Trim()).Trim();
			t.Text = words.Length > 0 ? words : t.Text;
			return;
		}
		WorkWords.Due d = WorkWords.Task(text, now), was = WorkWords.Task(t.Text, now);
		if (when.Length == 0 && was.Day != null && was.Day == d.Day && was.At == d.At)
		{
			t.Text = text;   // the day in it was a word of the task before
			return;
		}
		if (was.Day == null && d.Ahead.Length > 0 && WorkDesk.Day(t.Day) is DateTime has && has >= now.Date && (t.Text + " ").StartsWith(d.Ahead, StringComparison.OrdinalIgnoreCase))
		{
			d = d with { Text = d.Whole, Assumed = true };   // ("Friday dinner" of another day became "Friday at 6 dinner": only the hour was typed)
		}
		t.Text = d.Text;
		SetWhen(t, d, false, now);
	}

	// What was typed for the day of a task. A time alone leaves the day it has, if that is not over; a day alone leaves the time (keep).
	private static void SetWhen(WorkTask t, WorkWords.Due d, bool keep, DateTime now)
	{
		if (d.Day is not DateTime day)
		{
			return;
		}
		if (d.Assumed && WorkDesk.Day(t.Day) is DateTime has && has >= now.Date)
		{
			day = has;
		}
		SetDay(t, WorkDesk.Key(day), d.At is int m ? WorkWords.TimeKey(m) : keep ? t.At : null);
	}

	// The answer to "Another day or a time".
	internal static bool Answer(WorkTask t, string typed, DateTime now)
	{
		if (WorkWords.Task("x " + typed, now) is not { Day: not null, Text: "x" } d)
		{
			return false;
		}
		SetWhen(t, d, true, now);
		return true;
	}

	private static void SetDay(WorkTask t, string? day, string? at)
	{
		if (t.Day != day || t.At != at)
		{
			(t.Day, t.At, t.Told) = (day, at, false);
		}
	}

	private void Remove(string id)
	{
		if (Find(id) is WorkTask t)
		{
			Delete(Book.Tasks, x => x.Id == id, t.Text);
		}
	}

	private IEnumerable<object> Days(string id)
	{
		DateTime today = Now.Date;
		DateTime monday = today.AddDays(((int)DayOfWeek.Monday - (int)today.DayOfWeek + 6) % 7 + 1);
		string? has = Find(id)?.Day;
		object One(string says, DateTime? day) => TaskbarContextMenu.Choice(says, has == (day is DateTime d ? WorkDesk.Key(d) : null), delegate { Do(b => { if (Find(id) is WorkTask t) { SetDay(t, day is DateTime x ? WorkDesk.Key(x) : null, day == null ? null : t.At); } }); });
		yield return One("Today", today);
		yield return One("Tomorrow", today.AddDays(1.0));
		if (monday > today.AddDays(1.0))
		{
			yield return One("Next week, " + monday.ToString("dddd", Local), monday);
		}
		yield return One("In a week", today.AddDays(7.0));
		yield return One("Any day", null);
		yield return TaskbarContextMenu.Leaf("Another day or a time\u2026", 0xE787, delegate
		{
			string? typed = TextPrompt.Show("For example: friday, 24/12, in 3 days, tomorrow 18:00", "", "When");
			if (typed != null && WorkWords.Task("x " + typed, Now) is { Day: not null, Text: "x" })
			{
				Do(b => { if (Find(id) is WorkTask t) { Answer(t, typed, Now); } });
			}
		});
	}

	private void AskDay(string id) => Ask("When", Days(id));

	protected override void RowMenu(ContextMenu m, WorkRow row)
	{
		if (Find(row.Id) is not WorkTask t)
		{
			return;
		}
		string id = t.Id;
		m.Items.Add(TaskbarContextMenu.Leaf(t.Done > 0L ? "Not done yet" : "Done", 0xE73E, delegate { Tick(id, t.Done == 0L); }));
		m.Items.Add(TaskbarContextMenu.Sub("When", 0xE787, Days(id).ToArray()));
		m.Items.Add(TaskbarContextMenu.Leaf("Delete", 0xE74D, delegate { Remove(id); }));
	}

	protected override void CardMenu(ContextMenu m)
	{
		foreach ((string says, bool all) in new[] { ("Today", false), ("All tasks", true) })
		{
			m.Items.Add(TaskbarContextMenu.Choice(says, AllOf == all, delegate
			{
				Keep("show", all ? "all" : null);
				_which?.Set(all ? 1 : 0);
				Refresh();
			}));
		}
		if (Book.Tasks.Any(t => t.Done > 0L))
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Delete what is done", 0xE74D, delegate { Delete(Book.Tasks, t => t.Done > 0L, "what was done"); }));
		}
	}

	// A task was let go somewhere else: its place, and the day it lies under now.
	private void Dropped(string id, string? behind, string group)
	{
		if (Sample)
		{
			return;
		}
		Do(b => Place(b.Tasks, id, behind, group, Now.Date));
	}

	internal static void Place(List<WorkTask> tasks, string id, string? behind, string group, DateTime today)
	{
		if (tasks.Find(t => t.Id == id) is not WorkTask task)
		{
			return;
		}
		tasks.Remove(task);
		WorkTask? prior = behind == null ? null : tasks.Find(t => t.Id == behind);
		// (behind the name of a group: before the first of that group)
		int at = prior != null ? tasks.IndexOf(prior) + 1 : Math.Max(0, tasks.FindIndex(t => NameOf(PartOf(t, today)) == group));
		tasks.Insert(at, task);
		if (group == "Done")
		{
			task.Done = task.Done > 0L ? task.Done : WorkDesk.Utc.Ticks;
			return;
		}
		task.Done = 0L;
		DateTime? day = WorkDesk.Day(task.Day);
		switch (group)
		{
		case "Today" when day != null && day != today: SetDay(task, WorkDesk.Key(today), task.At); break;
		case "Today" when behind != null && behind.StartsWith('#') && day == null: SetDay(task, WorkDesk.Key(today), null); break;
		case "Any day": SetDay(task, null, null); break;
		case "Tomorrow": SetDay(task, WorkDesk.Key(today.AddDays(1.0)), task.At); break;
		case "Later" when day == null || day < today.AddDays(2.0): SetDay(task, prior?.Day ?? WorkDesk.Key(today.AddDays(7.0)), task.At); break;
		case "Late" when day == null || day >= today: SetDay(task, WorkDesk.Key(today), task.At); break;   // (nothing can be put into the past)
		}
	}

	// The keys while the card is written in: the arrows choose a task, and with the line empty space ticks it, Delete deletes it,
	// Enter changes it, Alt and an arrow move it.
	private bool Keyed(Key key, ModifierKeys with)
	{
		if (List == null)
		{
			return false;
		}
		string? id = List.Chosen;
		if (with == ModifierKeys.Alt && key is Key.Up or Key.Down && id != null && with == ModifierKeys.Alt)
		{
			List<(string Group, WorkTask? Task)> order = Order(Book.Tasks, Now, AllOf);
			int at = order.FindIndex(o => o.Task?.Id == id), to = at + (key == Key.Up ? -2 : 1);
			if (at >= 0 && to >= -1 && to < order.Count)
			{
				string group = to >= 0 ? order[to].Group : order[0].Group;
				Dropped(id, to < 0 ? null : order[to].Task?.Id ?? "#" + order[to].Group, group);
			}
			return true;
		}
		if (key is Key.Up or Key.Down && with == ModifierKeys.None)
		{
			List.Step(key == Key.Up ? -1 : 1);
			return true;
		}
		if (key == Key.Z && with == ModifierKeys.Control && _field!.Text.Length == 0)
		{
			WorkDesk.Undo("tasks");
			return true;
		}
		if (id == null || _field!.Text.Length > 0 || with != ModifierKeys.None || Find(id) is not WorkTask t)
		{
			return false;
		}
		switch (key)
		{
		case Key.Space:
			Tick(id, t.Done == 0L);
			return true;
		case Key.Delete:
			List.Step(1);
			Remove(id);
			return true;
		case Key.Return or Key.F2:
			if (List.Find(id) is WorkRow r)
			{
				r.Click?.Invoke();
			}
			return true;
		default:
			return false;
		}
	}
}
