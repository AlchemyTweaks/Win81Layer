#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// ===== day plan: today (or tomorrow) as a line of hours. Drag over free hours for a new block, drag a block to another hour, its end to
// make it longer. What the Google calendar has is shown beside it if the user has connected it; tasks with a time are there too.

internal sealed class PlanView : WorkView
{
	private WorkDay? _day;

	private TextBlock? _what, _when, _then;

	private WorkField? _field;

	private Grid? _head;

	private FrameworkElement? _says;

	private WorkKey? _delete;

	private WorkSwitch? _which;

	private bool Tomorrow => Item.Get("day") == "tomorrow";

	private DateTime Shown => Now.Date.AddDays(Tomorrow ? 1.0 : 0.0);

	internal override bool OnlyWhenSeen => true;

	internal override bool Titled => Size != "S";

	protected override double UndoFoot => 4.0;

	protected override FrameworkElement Make()
	{
		_then = null;
		_which = null;
		_field = null;
		_day = new WorkDay(Tone, Size);
		_what = Text("", Size == "S" ? 15.0 : Tone.Mac ? 15.0 : 14.0, weight: Strong);
		_when = Even(Text("", Tone.Small + (Size == "S" ? 1.0 : 0.0), Tone.Ink2));
		if (Size == "S")
		{
			_what.TextWrapping = TextWrapping.Wrap;
			_what.MaxHeight = 42.0;
			_then = Text("", Tone.Small, Tone.Ink2);
			_day.IsHitTestVisible = false;
			_day.Height = Tone.Tiles ? 8.0 : 10.0;
			return new DockPanel { Children = { To(_day, Dock.Bottom), To(Put(_then, 0.0, 0.0, 0.0, 9.0), Dock.Bottom), new StackPanel { Children = { _when, Put(_what, 0.0, 1.0) } } } };
		}
		_says = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _what, _when } };
		_field = Field(28.0, "Report 9-11", 0xE70F, Written);
		_field.Visibility = Visibility.Collapsed;
		_delete = new WorkKey(Tone, 0xE74D, "Delete this block", delegate { if (_day.Chosen is string id) { Close(); Remove(id); } }, 26.0) { Visibility = Visibility.Collapsed };
		WorkKey add = new WorkKey(Tone, 0xE710, "A new block: write its name and the hours, \u201CReport 9-11\u201D", delegate { Open(null); }, 26.0) { Plate = true };
		_head = new Grid { Height = 34.0, Children = { _says, Put(_field, down: VerticalAlignment.Center) } };
		DockPanel top = new DockPanel();
		if (Size == "L")
		{
			_which = new WorkSwitch(Tone, "Day", new[] { "Today", "Tomorrow" }, Tomorrow ? 1 : 0, i => Turn(i == 1));
			top.Children.Add(To(Put(_which, 8.0), Dock.Right));
		}
		top.Children.Add(To(Put(add, 6.0), Dock.Right));
		top.Children.Add(To(Put(_delete, 6.0), Dock.Right));
		top.Children.Add(_head);
		_day.Pointed = delegate { Says(); };
		_day.Made = (from, to) => Open(null, (from, to));
		_day.Picked = id => Open(id);
		_day.Changed = (id, from, to) => Do(b =>
		{
			if (b.Blocks.Find(x => x.Id == id) is WorkBlock k)
			{
				(k.From, k.To) = (from, to);
			}
		});
		return new DockPanel { Children = { To(Put(top, 0.0, -2.0, 0.0, Size == "L" ? 8.0 : 4.0), Dock.Top), _day } };
	}

	private void Turn(bool tomorrow)
	{
		_told = null;
		Keep("day", tomorrow ? "tomorrow" : null);
		_which?.Set(tomorrow ? 1 : 0);
		Close();
		if (_day != null)
		{
			_day.Chosen = null;
			_day.Fresh();
		}
		Refresh();
	}

	// ----- what is on the line

	private List<WorkDay.Piece> Pieces()
	{
		DateTime day = Shown;
		string key = WorkDesk.Key(day);
		List<WorkDay.Piece> all = Book.Blocks.Where(b => b.Day == key).Select(b => new WorkDay.Piece(b.Id, b.Text, b.From, b.To, WorkDay.Of.Own)).ToList();
		foreach (GoogleServices.AgendaEvent e in Sample ? WorkSample.State == "empty" ? Array.Empty<GoogleServices.AgendaEvent>() : new[] { new GoogleServices.AgendaEvent("Team call", new DateTimeOffset(Now.Date.AddHours(11.5)), new DateTimeOffset(Now.Date.AddHours(12.5)), false, "") } : PlanCalendar.Of(day))
		{
			double from = (e.Start.LocalDateTime - day).TotalMinutes, to = (e.End.LocalDateTime - day).TotalMinutes;
			if (!e.AllDay && from < 1440.0 && to > 0.0)
			{
				all.Add(new WorkDay.Piece("g" + e.Start.Ticks + e.Title, e.Title, (int)Math.Max(0.0, from), (int)Math.Min(1440.0, to), WorkDay.Of.Calendar));
			}
		}
		if (Size != "M")
		{
			foreach (WorkTask t in Book.Tasks.Where(t => t.Done == 0L && t.Day == key))
			{
				if (WorkWords.Time(t.At) is int at)
				{
					all.Add(new WorkDay.Piece("t" + t.Id, t.Text, Math.Min(at, 1410), Math.Min(at, 1410) + 30, WorkDay.Of.Task));
				}
			}
		}
		return all.OrderBy(p => p.From).ThenByDescending(p => p.To).ToList();
	}

	protected override void Fill()
	{
		if (_day == null)
		{
			return;
		}
		if (!Sample)
		{
			PlanCalendar.Ask();
		}
		_day.Now = Tomorrow ? -1 : (int)Now.TimeOfDay.TotalMinutes;
		_day.Set(Pieces());
		int planned = _day.Pieces.Where(p => p.Kind != WorkDay.Of.Task).Sum(p => p.To - p.From);
		Aside(planned == 0 || Size == "S" ? "" : (planned / 60 > 0 ? planned / 60 + " h " : "") + (planned % 60 > 0 ? planned % 60 + " min " : "") + "planned");
		Name(Tomorrow ? "Tomorrow" : "Day plan");
		Says();
	}

	// Beside the line: the block under the pointer, otherwise what is now and what comes next.
	private void Says()
	{
		if (_day == null)
		{
			return;
		}
		if (_told is { } old && Environment.TickCount64 >= old.Until)
		{
			_told = null;   // (also while the pointer lies on a block: otherwise the card would be woken for it again and again)
		}
		if (_day.Over is WorkDay.Piece over)
		{
			_what!.Text = over.Text;
			_when!.Text = WorkDay.Span(over.From, over.To) + (over.Kind == WorkDay.Of.Calendar ? ", from your calendar" : over.Kind == WorkDay.Of.Task ? ", from your tasks" : "");
			return;
		}
		if (_told is { } told && Size != "S")
		{
			(_what!.Text, _when!.Text) = (told.What, told.When);
			return;
		}
		int now = Tomorrow ? 0 : (int)Now.TimeOfDay.TotalMinutes;
		WorkDay.Piece? on = Tomorrow ? null : _day.Pieces.LastOrDefault(p => p.Kind != WorkDay.Of.Task && p.From <= now && p.To > now), next = _day.Pieces.FirstOrDefault(p => p.From > now || (Tomorrow && p.From == 0));
		if (Size == "S")
		{
			_when!.Text = on != null ? "Until " + WorkWords.Clock(on.To) : next != null ? "Free until " + WorkWords.Clock(next.From) : "";
			_what!.Text = on?.Text ?? (next != null ? next.Text : _day.Pieces.Count > 0 ? "Done for today" : "Nothing planned");
			_when.Visibility = _when.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
			_then!.Text = on != null && next != null ? WorkWords.Clock(next.From) + " " + next.Text : "";
			return;
		}
		_what!.Text = on?.Text ?? (next != null ? (Tomorrow ? "First: " : "Next: ") + next.Text : _day.Pieces.Count > 0 ? "Nothing more today" : Tomorrow ? "A free day" : "Nothing planned yet");
		_when!.Text = on != null ? "Until " + WorkWords.Clock(on.To) + (next != null ? ", then " + next.Text : "") : next != null ? WorkDay.Span(next.From, next.To) : Size == "L" ? "Drag over the hours" : "Drag over the hours to plan them";
	}

	protected override long Later(long now)
	{
		DateTime t = Now;
		long next = now + 300000 - (t.Minute % 5 * 60000 + t.Second * 1000 + t.Millisecond) + 50;
		return _told is { } told && told.Until > now ? Math.Min(next, told.Until + 50) : next;
	}

	// A block was put on the day that is not shown: said for a few seconds beside the line.
	private (string What, string When, long Until)? _told;

	internal void QaLater(long ms) => _told = _told is { } told ? told with { Until = told.Until - ms } : null;

	// ----- writing: the line beside the day becomes the one to write on

	private (int From, int To)? _hours;

	private void Open(string? id, (int From, int To)? hours = null)
	{
		if (Sample || _field == null || !Ready)
		{
			_day?.Drop();
			return;
		}
		WorkBlock? block = id == null ? null : Book.Blocks.Find(b => b.Id == id);
		_hours = hours;
		_day!.Chosen = id;
		_field.Hint = hours is { } h ? "What, " + WorkDay.Span(h.From, h.To) : block != null ? "Name" : "Report 9-11";
		_field.Text = block?.Text ?? "";
		_field.Visibility = Visibility.Visible;
		_says!.Visibility = Visibility.Hidden;
		_delete!.Visibility = block != null ? Visibility.Visible : Visibility.Collapsed;
		if (_field.Box!.Tag == null)
		{
			_field.Box.Tag = this;
			_field.Box.LostKeyboardFocus += delegate
			{
				// (the button that deletes it is pressed without taking the keys)
				if (!Keyboard.IsKeyDown(Key.Escape) && _field.Visibility == Visibility.Visible && _day.Chosen != null)
				{
					_field.Enter();
				}
				Close();
			};
		}
		_field.Write();
		_field.Box.SelectAll();
	}

	private void Close()
	{
		if (_field == null || _field.Visibility != Visibility.Visible)
		{
			return;
		}
		_field.Visibility = Visibility.Collapsed;
		_says!.Visibility = Visibility.Visible;
		_delete!.Visibility = Visibility.Collapsed;
		_hours = null;
		_day!.Chosen = null;
		_day.Drop();
		Owner?.EndWriting();
	}

	private void Written(string text)
	{
		string? id = _day?.Chosen;
		(int From, int To)? hours = _hours;
		Close();
		Do(b =>
		{
			if (id != null)
			{
				if (b.Blocks.Find(x => x.Id == id) is WorkBlock old)
				{
					old.Text = text;
				}
				return;
			}
			WorkBlock made = New(text, hours, Shown, Now, b.Blocks);
			b.Blocks.Add(made);
			if (made.Day != WorkDesk.Key(Shown))
			{
				_told = (made.Text, WorkWords.Day(WorkDesk.Day(made.Day)!.Value, Now.Date) + ", " + WorkDay.Span(made.From, made.To), Environment.TickCount64 + 6000);
			}
		});
	}

	// A block as it was typed: on the day that was said, otherwise on the one that is shown; at the hour that was said or dragged over,
	// otherwise at the next free one; as long as was said or dragged over, otherwise an hour.
	internal static WorkBlock New(string text, (int From, int To)? hours, DateTime shown, DateTime now, List<WorkBlock> blocks)
	{
		WorkWords.Slot s = WorkWords.Block(text, now.Date);
		string day = WorkDesk.Key(s.Day ?? shown);
		int? from = s.From, to = s.To;
		if (hours is { } h && from == null)
		{
			(from, to) = (h.From, s.Long == null ? h.To : null);
		}
		int length = Math.Clamp(s.Long ?? 60, 15, 1440);
		int start = Math.Min(from ?? Free(blocks.Where(x => x.Day == day).Select(x => (x.From, x.To)).ToList(), day == WorkDesk.Key(now) ? ((int)now.TimeOfDay.TotalMinutes + 14) / 15 * 15 : 540, length), 1425);
		return new WorkBlock { Text = s.Name, Day = day, From = start, To = Math.Clamp(to ?? start + length, start + 15, 1440) };
	}

	// The next time nobody has, from this minute on: an hour, or as long as it takes.
	internal static int Free(List<(int From, int To)> taken, int from, int length = 60)
	{
		int last = Math.Max(1440 - length, Math.Min(from, 1380)), at = Math.Min(from, last);   // (what is longer than the rest of the day ends with it)
		foreach ((int f, int t) in taken.OrderBy(x => x.From))
		{
			if (f < at + length && t > at)
			{
				at = t;
			}
		}
		return at <= last ? at : Math.Min(from, last);
	}

	private void Remove(string id)
	{
		if (Book.Blocks.Find(b => b.Id == id) is WorkBlock k)
		{
			Delete(Book.Blocks, b => b.Id == id, k.Text);
		}
	}

	protected override void CardMenu(ContextMenu m)
	{
		if (_day?.Over is { Kind: WorkDay.Of.Own } p)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Change \u201C" + Short(p.Text) + "\u201D", 0xE70F, delegate { Open(p.Id); }));
			m.Items.Add(TaskbarContextMenu.Leaf("Delete", 0xE74D, delegate { Remove(p.Id); }));
			m.Items.Add(TaskbarContextMenu.Sep());
		}
		m.Items.Add(TaskbarContextMenu.Choice("Today", !Tomorrow, delegate { Turn(false); }));
		m.Items.Add(TaskbarContextMenu.Choice("Tomorrow", Tomorrow, delegate { Turn(true); }));
		if (Book.Blocks.Any(b => b.Day == WorkDesk.Key(Shown)))
		{
			string day = WorkDesk.Key(Shown);
			m.Items.Add(TaskbarContextMenu.Leaf("Clear the day", 0xE74D, delegate { Delete(Book.Blocks, b => b.Day == day, "the plan of the day"); }));
		}
	}
}

// The entries of the user's Google calendar, if it is connected already: read in the background every half hour while a plan can be
// seen. What has passed today stays, though Google no longer sends it.
internal static class PlanCalendar
{
	private static List<GoogleServices.AgendaEvent> _events = new List<GoogleServices.AgendaEvent>();

	private static string? _of;

	private static long _asked = long.MinValue;

	private static bool _asking;

	internal static IEnumerable<GoogleServices.AgendaEvent> Of(DateTime day) => _events.Where(e => e.Start.LocalDateTime < day.AddDays(1.0) && e.End.LocalDateTime > day);

	internal static void Ask()
	{
		long now = Environment.TickCount64;
		if (_asking || SettingsStore.ReadOnlyDiagnostics || (_asked != long.MinValue && now - _asked < 1800000L))
		{
			return;
		}
		(_asking, _asked) = (true, now);
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		string? had = _of;
		Task.Run(async delegate
		{
			string? key = null;
			GoogleServices.AgendaSnapshot? read = null;
			try
			{
				key = GoogleAuth.AgendaCacheKey;
				if (key != null)
				{
					if (had != key && LiveTileDataCache.Load<GoogleServices.AgendaSnapshot>(key, encrypted: true) is { Events: not null } kept)
					{
						Put(kept, key, last: false);
					}
					read = await GoogleServices.GetAgendaSnapshotAsync();
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Day plan: calendar: " + ex.GetType().Name);
			}
			Put(read, key, last: true);
		});

		void Put(GoogleServices.AgendaSnapshot? got, string? key, bool last) => ui.BeginInvoke(DispatcherPriority.Background, (Action)delegate
		{
			_asking &= !last;
			if (key == null || key != _of)
			{
				_events.Clear();
			}
			_of = key;
			if (got != null)
			{
				DateTimeOffset at = got.FetchedAt;
				_events = _events.Where(e => e.End <= at && e.End.LocalDateTime >= DateTime.Today).Concat(got.Events).ToList();
			}
			Widgets.Refresh("plan");
		});
	}
}

// The hours and the blocks on them, drawn: from left to right on the medium card, from the top down on the large one, and a thin line
// without words on the small one.
internal sealed class WorkDay : Thumb
{
	internal enum Of { Own, Calendar, Task }

	internal sealed record Piece(string Id, string Text, int From, int To, Of Kind);

	private sealed class Lane
	{
		internal int At, Count = 1;

		internal readonly Spring From = new Spring(0.0, 0.20, 0.92, 0.3), To = new Spring(0.0, 0.20, 0.92, 0.3);
	}

	private const int Step = 15;

	private readonly WidgetTone _tone;

	private readonly string _size;

	private readonly Dictionary<string, Lane> _lanes = new Dictionary<string, Lane>(StringComparer.Ordinal);

	private readonly Spring _scroll = new Spring(0.0, 0.30, 1.0, 0.3);

	private bool _placed;

	internal List<Piece> Pieces { get; private set; } = new List<Piece>();

	internal int Now = -1;

	internal Action? Pointed;

	internal Action<int, int>? Made;

	internal Action<string>? Picked;

	internal Action<string, int, int>? Changed;

	internal Piece? Over { get; private set; }

	private string? _chosen;

	internal string? Chosen
	{
		get => _chosen;
		set
		{
			_chosen = value;
			InvalidateVisual();
		}
	}

	internal WorkDay(WidgetTone tone, string size)
	{
		(_tone, _size) = (tone, size);
		Template = WorkKey.Nothing;
		Focusable = false;
		ClipToBounds = true;
		AutomationProperties.SetName(this, "The hours of the day");
		SizeChanged += delegate
		{
			if (!_placed)
			{
				Fresh();
			}
		};
	}

	private bool Down => _size == "L";

	// From left to right: the hours that are shown, at least a working day.
	private (int From, int To) Hours()
	{
		if (Down)
		{
			return (0, 1440);
		}
		int from = Math.Min(480, Pieces.Count > 0 ? Pieces.Min(p => p.From) / 60 * 60 : 480), to = Math.Max(1200, Pieces.Count > 0 ? (Pieces.Max(p => p.To) + 59) / 60 * 60 : 1200);
		return Now >= 0 ? (Math.Min(from, Now / 60 * 60), Math.Max(to, Math.Min(1440, (Now + 59) / 60 * 60))) : (from, to);
	}

	private const double HourHigh = 34.0, Ruler = 40.0;

	private double Scale
	{
		get
		{
			(int from, int to) = Hours();
			return Down ? HourHigh / 60.0 : Math.Max(0.01, ActualWidth - 1.0) / (to - from);
		}
	}

	private double At(double minute) => Down ? minute * Scale - _scroll.Value + 7.0 : (minute - Hours().From) * Scale;

	private int Minute(Point p) => (int)((Down ? p.Y + _scroll.Value - 7.0 : p.X) / Scale) + (Down ? 0 : Hours().From);

	private double Most => Math.Max(0.0, 24.0 * HourHigh + 14.0 - ActualHeight);

	// An hour before now stands at the top, or the first block of tomorrow.
	internal void Fresh()
	{
		_placed = ActualHeight > 0.0;
		if (Down)
		{
			int first = Now >= 0 ? Now - 75 : (Pieces.Count > 0 ? Pieces.Min(p => p.From) : 540) - 45;
			_scroll.Jump(Math.Clamp(Math.Max(0, first) / 60 * HourHigh, 0.0, Most));
		}
		InvalidateVisual();
	}

	internal void Set(List<Piece> pieces)
	{
		if (_what != Act.None && _what != Act.Ask)
		{
			return;   // (in the hand)
		}
		bool first = Pieces.Count == 0 && _lanes.Count == 0;
		Pieces = pieces;
		Arrange(first || !Motion.Enabled || !IsVisible);
		foreach (string gone in _lanes.Keys.Where(k => pieces.All(p => p.Id != k)).ToArray())
		{
			_lanes.Remove(gone);
		}
		if (Over != null)
		{
			Over = pieces.Find(p => p.Id == Over.Id);
		}
		if (_what == Act.Ask)
		{
			return;
		}
		InvalidateVisual();
	}

	// Blocks at the same time stand beside each other.
	private void Arrange(bool still)
	{
		List<Piece> group = new List<Piece>();
		int until = -1;
		foreach (Piece p in Pieces.OrderBy(p => p.From).ThenByDescending(p => p.To))
		{
			if (p.From >= until && group.Count > 0)
			{
				Close();
			}
			group.Add(p);
			until = Math.Max(until, p.To);
		}
		Close();
		if (!still)
		{
			Frames.Run(Move);
		}

		void Close()
		{
			List<int> ends = new List<int>();
			foreach (Piece p in group)
			{
				if (!_lanes.TryGetValue(p.Id, out Lane? l))
				{
					_lanes[p.Id] = l = new Lane();
					l.From.Jump(p.From);
					l.To.Jump(p.To);
				}
				int at = ends.FindIndex(e => e <= p.From);
				if (at < 0)
				{
					at = ends.Count;
					ends.Add(0);
				}
				ends[at] = p.To;
				l.At = at;
				(l.From.Target, l.To.Target) = (p.From, p.To);
				if (still)
				{
					l.From.Jump(p.From);
					l.To.Jump(p.To);
				}
			}
			foreach (Piece p in group)
			{
				_lanes[p.Id].Count = Math.Max(1, ends.Count);
			}
			group.Clear();
			until = -1;
		}
	}

	private bool Move(double dt)
	{
		bool more = _scroll.Step(dt);
		foreach (Lane l in _lanes.Values)
		{
			more |= l.From.Step(dt) | l.To.Step(dt);
		}
		InvalidateVisual();
		return more && IsVisible;
	}

	// ----- drawn

	internal static string Span(int from, int to) => WorkWords.Clock(from) + " \u2013 " + WorkWords.Clock(to);

	private FormattedText Write(string text, double size, Brush ink, FontWeight? weight = null) => new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(_tone.Words, FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal), size, ink, 1.25);

	private Rect Where(Piece p)
	{
		Lane l = _lanes.TryGetValue(p.Id, out Lane? x) ? x : new Lane();
		double a = At(_lanes.ContainsKey(p.Id) ? l.From.Value : p.From), b = At(_lanes.ContainsKey(p.Id) ? l.To.Value : p.To);
		if (Down)
		{
			double wide = (ActualWidth - Ruler) / l.Count;
			return new Rect(Ruler + l.At * wide, a + 0.5, Math.Max(1.0, wide - 2.0), Math.Max(3.0, b - a - 1.5));
		}
		if (_size == "S")
		{
			return new Rect(a + 0.5, 0.0, Math.Max(3.0, b - a - 1.0), ActualHeight);
		}
		double top = 17.0, high = (ActualHeight - top) / l.Count;
		return new Rect(a + 0.5, top + l.At * high, Math.Max(3.0, b - a - 1.0), Math.Max(2.0, high - (l.Count > 1 ? 1.5 : 0.0)));
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight;
		if (w < 20.0 || h < 4.0)
		{
			return;
		}
		dc.DrawRectangle(Look.HitOnly, null, new Rect(0.0, 0.0, w, h));
		(int from, int to) = Hours();
		bool thin = _size == "S";
		double round = _tone.Tiles ? 0.0 : _tone.Mac ? thin ? h / 2.0 : 6.0 : thin ? 2.0 : 3.0;
		if (thin)
		{
			dc.DrawRoundedRectangle(_tone.Track, null, new Rect(0.0, 0.0, w, h), round, round);
			dc.PushClip(new RectangleGeometry(new Rect(0.0, 0.0, w, h), round, round));
		}
		else
		{
			// (the lines of the hours go behind the blocks: none through their words)
			GeometryGroup free = new GeometryGroup { FillRule = FillRule.EvenOdd, Children = { new RectangleGeometry(new Rect(0.0, -20.0, w, h + 40.0)) } };
			foreach (Piece p in _draft != null ? Pieces.Append(_draft) : Pieces)
			{
				if (p.Kind != Of.Task)
				{
					free.Children.Add(new RectangleGeometry(Where(p), round, round));
				}
			}
			dc.PushClip(free);
		}
		if (Down)
		{
			for (int hour = 0; hour <= 24; hour++)
			{
				double y = Math.Round(At(hour * 60)) + 0.5;
				if (y < -8.0 || y > h + 8.0)
				{
					continue;
				}
				dc.DrawRectangle(_tone.Line, null, new Rect(Ruler - 4.0, y - 0.5, w - Ruler + 4.0, 1.0));
				if (Now < 0 || Math.Abs(At(Now) - y) > 9.0)
				{
					FormattedText t = Write(Hour(hour), 10.0, _tone.Ink2);
					if (y - t.Height / 2.0 > -3.0 && y + t.Height / 2.0 < h + 3.0)   // (no sliver of a number at the edge)
					{
						dc.DrawText(t, new Point(Ruler - 9.0 - t.Width, y - t.Height / 2.0));
					}
				}
			}
		}
		else if (!thin)
		{
			int each = (to - from) / 60 > 16 ? 3 : 2;
			for (int hour = from / 60; hour <= to / 60; hour++)
			{
				double x = Math.Round(At(hour * 60));
				bool named = (hour - from / 60) % each == 0;
				dc.DrawRectangle(_tone.Line, null, new Rect(Math.Min(x, w - 1.0), 17.0, 1.0, h - 17.0));
				if (named && (Now < 0 || Math.Abs(At(Now) - x) > 17.0 || Math.Abs(Now - hour * 60) < 2))
				{
					FormattedText t = Write(Hour(hour), 10.0, _tone.Ink2);
					dc.DrawText(t, new Point(Math.Clamp(x - t.Width / 2.0, 0.0, w - t.Width), 0.0));
				}
			}
		}
		if (!thin)
		{
			dc.Pop();
		}
		foreach (Piece p in _draft != null ? Pieces.Append(_draft) : Pieces)
		{
			Draw(dc, p, Where(p), round, thin);
		}
		if (Now >= 0 && !(_size == "S" && Pieces.Count == 0))
		{
			double at = At(Now);
			Brush red = _tone.Tiles ? _tone.Ink : _tone.Hot;
			if (Down)
			{
				string clock = WorkWords.Clock(Now);
				FormattedText t = Write(clock, 10.0, red, FontWeights.SemiBold);
				if (t.Width > Ruler - 9.0)
				{
					// (the hours beside it say which half of the day it is)
					t = Write(new string(clock.Where(static c => char.IsDigit(c) || c is ':' or '.').ToArray()).Trim('.'), 10.0, red, FontWeights.SemiBold);
				}
				dc.DrawText(t, new Point(Math.Max(0.0, Ruler - 9.0 - t.Width), at - t.Height / 2.0));
				dc.DrawRectangle(red, null, new Rect(Ruler - 3.0, at - 0.75, w - Ruler + 3.0, 1.5));
				dc.DrawEllipse(red, null, new Point(Ruler - 3.0, at), 3.0, 3.0);
			}
			else if (thin)
			{
				dc.DrawRectangle(_tone.Ink, null, new Rect(Math.Clamp(at - 1.0, 0.0, w - 2.0), 0.0, 2.0, h));
			}
			else
			{
				FormattedText t = Write(WorkWords.Clock(Now), 10.0, red, FontWeights.SemiBold);
				dc.DrawText(t, new Point(Math.Clamp(at - t.Width / 2.0, 0.0, w - t.Width), 0.0));
				dc.DrawRectangle(red, null, new Rect(at - 0.75, 15.0, 1.5, h - 15.0));
			}
		}
		if (thin)
		{
			dc.Pop();
		}
	}

	private static string Hour(int hour)
	{
		bool half = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('t');   // (9 AM)
		return half ? (hour % 12 == 0 ? 12 : hour % 12).ToString(CultureInfo.InvariantCulture) + (hour % 24 < 12 ? "a" : "p") : (hour % 24).ToString("00", CultureInfo.InvariantCulture);
	}

	private void Draw(DrawingContext dc, Piece p, Rect at, double round, bool thin)
	{
		if (at.Bottom < 0.0 || at.Top > ActualHeight)
		{
			return;
		}
		bool past = Now >= 0 && p.To <= Now && p.Id != _draft?.Id, chosen = p.Id == _chosen || p == _draft, held = _what != Act.None && _held?.Id == p.Id;
		Brush colour = p.Kind == Of.Calendar ? _tone.Ink2 : _tone.Sign;
		double r = Math.Min(round, Math.Min(at.Width, at.Height) / 2.0);
		if (thin)
		{
			dc.PushOpacity(past ? 0.35 : p.Kind == Of.Own ? 1.0 : 0.6);
			dc.DrawRectangle(colour, null, at);
			dc.Pop();
			return;
		}
		if (p.Kind != Of.Task)
		{
			dc.PushOpacity(held || chosen ? 0.55 : Over?.Id == p.Id ? 0.42 : past ? 0.16 : 0.28);
			dc.DrawRoundedRectangle(colour, null, at, r, r);
			dc.Pop();
			dc.PushOpacity(past ? 0.5 : 1.0);
			Rect bar = Down ? new Rect(at.X, at.Y, 3.0, at.Height) : new Rect(at.X, at.Y, 3.0, at.Height);
			dc.PushClip(new RectangleGeometry(at, r, r));
			dc.DrawRectangle(colour, null, bar);
			dc.Pop();
			dc.Pop();
		}
		else
		{
			dc.DrawEllipse(null, WidgetTone.Stroke(_tone.Sign, 1.5), new Point(at.X + 8.0, at.Y + 7.0), 3.5, 3.5);
		}
		double room = at.Width - (p.Kind == Of.Task ? 20.0 : 12.0);
		if (room < 22.0 || at.Height < 10.0)
		{
			return;
		}
		FormattedText t = Write(p.Text, Down && at.Height > 18.0 ? 12.0 : 11.0, past ? _tone.Ink2 : _tone.Ink, Down && p.Kind != Of.Task && !_tone.Tiles ? FontWeights.SemiBold : FontWeights.Normal);
		t.MaxTextWidth = room;
		t.Trimming = TextTrimming.CharacterEllipsis;
		t.MaxLineCount = Math.Max(1, (int)((at.Height - 4.0) / (Down ? 16.0 : 14.5)) - (Down && at.Height > 44.0 ? 1 : 0));
		t.MaxTextHeight = Math.Max(17.0, at.Height);
		double top = at.Height < 22.0 ? at.Y + (at.Height - t.Height) / 2.0 : at.Y + 3.0;
		dc.DrawText(t, new Point(at.X + (p.Kind == Of.Task ? 16.0 : 8.0), top));
		if (Down && at.Height > 34.0 && p.Kind != Of.Task && top + t.Height + 14.0 < at.Bottom)
		{
			FormattedText u = Write(Span(p.From, p.To), 11.0, _tone.Ink2);
			u.MaxTextWidth = room;
			u.MaxLineCount = 1;
			u.Trimming = TextTrimming.CharacterEllipsis;
			dc.DrawText(u, new Point(at.X + 8.0, top + t.Height));
		}
	}

	// ----- the hand

	private enum Act { None, New, Move, Start, End, Ask }

	private Act _what;

	private Piece? _held, _draft;

	private int _from, _had0, _had1;

	private Point _down;

	private bool _moved;

	private Piece? Hit(Point p) => Pieces.LastOrDefault(x => Where(x).Contains(p));

	private Act Part(Piece x, Point p)
	{
		Rect r = Where(x);
		double near = Math.Min(6.0, (Down ? r.Height : r.Width) / 4.0);
		return x.Kind != Of.Own ? Act.None : Down ? p.Y < r.Top + near ? Act.Start : p.Y > r.Bottom - near ? Act.End : Act.Move : p.X < r.Left + near ? Act.Start : p.X > r.Right - near ? Act.End : Act.Move;
	}

	private static int Snap(double m) => (int)Math.Round(m / Step) * Step;

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		Point p = e.GetPosition(this);
		Piece? hit = Hit(p);
		e.Handled = true;
		if (hit is { Kind: not Of.Own } || (Down && p.X < Ruler - 6.0))
		{
			return;
		}
		(_down, _moved) = (p, false);
		_from = Minute(p);
		if (hit != null)
		{
			(_held, _what, _had0, _had1) = (hit, Part(hit, p), hit.From, hit.To);
		}
		else
		{
			int at = Math.Clamp(_from / Step * Step, 0, 1440 - Step);
			_what = Act.New;
			_had0 = at;
			_held = _draft = new Piece("new", "", at, Math.Min(1440, at + 60), Of.Own);
			InvalidateVisual();
		}
		CaptureMouse();
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		Point p = e.GetPosition(this);
		if (_what is Act.None or Act.Ask || _held == null)
		{
			Piece? over = Hit(p);
			Cursor = over == null || over.Kind != Of.Own ? Cursors.Arrow : Part(over, p) is Act.Start or Act.End ? Down ? Cursors.SizeNS : Cursors.SizeWE : Cursors.Hand;
			if (over?.Id != Over?.Id)
			{
				Over = over;
				ToolTip = over != null && Down ? null : over?.Text;
				Pointed?.Invoke();
				InvalidateVisual();
			}
			return;
		}
		if (!_moved && Math.Abs(p.X - _down.X) + Math.Abs(p.Y - _down.Y) < 4.0)
		{
			return;
		}
		_moved = true;
		Drag(Minute(p) - _from, Minute(p));
	}

	internal void Drag(int by, int at)
	{
		(int from, int to) = (_had0, _had1);
		switch (_what)
		{
		case Act.Move:
			from = Math.Clamp(Snap(_had0 + by), 0, 1440 - (_had1 - _had0));
			to = from + _had1 - _had0;
			break;
		case Act.Start: from = Math.Clamp(Snap(_had0 + by), 0, _had1 - Step); break;
		case Act.End: to = Math.Clamp(Snap(_had1 + by), _had0 + Step, 1440); break;
		case Act.New:
			int end = Snap(at);
			(from, to) = end >= _had0 + Step ? (_had0, Math.Min(1440, end)) : (Math.Max(0, Math.Min(end, _had0)), _had0 + Step);
			_held = _draft = _draft! with { From = from, To = to };
			Over = _draft;
			Pointed?.Invoke();
			InvalidateVisual();
			return;
		}
		if (_held!.From == from && _held.To == to)
		{
			return;
		}
		int i = Pieces.FindIndex(p => p.Id == _held.Id);
		_held = _held with { From = from, To = to };
		if (i >= 0)
		{
			Pieces[i] = _held;
		}
		Over = _held;
		Arrange(!Motion.Enabled);
		Pointed?.Invoke();
		InvalidateVisual();
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		if (_what is Act.None or Act.Ask)
		{
			return;
		}
		e.Handled = true;
		ReleaseMouseCapture();
		LetGo();
	}

	private void LetGo()
	{
		(Act what, Piece? held) = (_what, _held);
		(_what, _held) = (Act.None, null);
		if (held == null)
		{
			return;
		}
		if (what == Act.New)
		{
			_what = Act.Ask;   // it stands there while its name is written
			Made?.Invoke(held.From, held.To);
		}
		else if (_moved)
		{
			Changed?.Invoke(held.Id, held.From, held.To);
		}
		else
		{
			Picked?.Invoke(held.Id);
		}
		InvalidateVisual();
	}

	protected override void OnLostMouseCapture(MouseEventArgs e)
	{
		if (_what is not (Act.None or Act.Ask))
		{
			// (taken away from the hand: as it was)
			if (_held != null && Pieces.FindIndex(p => p.Id == _held.Id) is >= 0 and int i)
			{
				Pieces[i] = _held with { From = _had0, To = _had1 };
				Arrange(false);
			}
			(_what, _held, _draft) = (Act.None, null, null);
			InvalidateVisual();
		}
	}

	// The new block was named, or not: its picture goes.
	internal void Drop()
	{
		(_what, _held, _draft) = (Act.None, null, null);
		if (Over?.Id == "new")
		{
			Over = null;
		}
		InvalidateVisual();
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		base.OnMouseLeave(e);
		if (_what is Act.None or Act.Ask && Over != null)
		{
			Over = null;
			Pointed?.Invoke();
			InvalidateVisual();
		}
	}

	protected override void OnMouseWheel(MouseWheelEventArgs e)
	{
		if (Down && Most > 0.0)
		{
			e.Handled = true;
			_scroll.Target = Math.Clamp(Math.Round((_scroll.Target - e.Delta / 120.0 * 2.0 * HourHigh) / HourHigh) * HourHigh, 0.0, Most);
			if (Motion.Enabled)
			{
				Frames.Run(Move);
			}
			else
			{
				_scroll.Jump(_scroll.Target);
				InvalidateVisual();
			}
		}
		base.OnMouseWheel(e);
	}

	// For the tests: a drag without a mouse.
	internal void QaDrag(string? id, int from, int by, bool end)
	{
		_moved = true;
		if (id == null)
		{
			(_what, _had0) = (Act.New, from);
			_held = _draft = new Piece("new", "", from, from + 60, Of.Own);
			Drag(by, from + by);
		}
		else
		{
			Piece p = Pieces.First(x => x.Id == id);
			(_held, _what, _had0, _had1) = (p, end ? Act.End : Act.Move, p.From, p.To);
			Drag(by, from + by);
		}
		LetGo();
	}

	protected override AutomationPeer OnCreateAutomationPeer() => new WorkPeer(this, AutomationControlType.Custom, null);
}
