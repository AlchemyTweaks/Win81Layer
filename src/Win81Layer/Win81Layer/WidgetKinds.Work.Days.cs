#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// ===== screen time: how long which program was in front today and on the days before, from what the launcher notes itself (Habits).
// It is counted only while mouse or keys are used, it stays on this PC, and the card has the button that forgets it.

internal sealed class ScreenView : WorkView
{
	internal sealed record Used(string Key, string Name, double Minutes);

	private TextBlock? _total, _under, _none;

	private WorkWeek? _week;

	private FrameworkElement? _off, _all;

	private WorkParts? _parts;

	// The day that is shown: 0 is today, 1 yesterday.
	private int _back;

	private static readonly string[] Names = { "Visual Studio", "Chrome", "Discord", "Ηλεκτροεγκεφαλογράφημα και ωτορινολαρυγγολόγος", "Photoshop", "Explorer", "OBS Studio", "Notepad" };

	internal override bool Titled => true;

	internal override bool OnlyWhenSeen => true;

	protected override FrameworkElement Make()
	{
		(_week, _under, _back) = (null, null, 0);
		_total = Figure("", Size == "S" ? 27.0 : 32.0);
		_none = Sentence("Nothing counted yet today", Size == "S" ? Tone.Small + 1.0 : Tone.Normal);
		_none.VerticalAlignment = VerticalAlignment.Center;
		_off = Size == "S" ? Empty(0xE823, "Not counted", "", "Turn on", TurnOn) : Empty(0xE823, "Screen time is not counted", Size == "L" ? "The launcher would note which program is in front and for how long. Only on this PC." : "", "Turn it on", TurnOn);
		_off.Visibility = _none.Visibility = Visibility.Collapsed;
		if (Size == "S")
		{
			_parts = new WorkParts { Tone = Tone, Height = Tone.Tiles ? 8.0 : 8.0 };
			_under = Text("", Tone.Small, Tone.Ink2);
			_all = new DockPanel { Children = { To(_under, Dock.Bottom), To(Put(_parts, 0.0, 0.0, 0.0, 7.0), Dock.Bottom), Put(_total, down: VerticalAlignment.Center) } };
		}
		else
		{
			List = new WorkList(Tone);
			_under = Text("", Tone.Small, Tone.Ink2);
			if (Size == "M")
			{
				_all = new DockPanel { Children = { To(new StackPanel { Width = 112.0, VerticalAlignment = VerticalAlignment.Center, Children = { _total, _under } }, Dock.Left), Put(List, 0.0, 0.0, -6.0) } };
			}
			else
			{
				_week = new WorkWeek(Tone) { Height = 78.0, Picked = i => { _back = i; Refresh(); } };
				_all = new DockPanel { Children = { To(new DockPanel { Children = { To(new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Width = 116.0, Children = { _total, _under } }, Dock.Left), _week } }, Dock.Top), Put(List, -6.0, 10.0, -6.0) } };
			}
		}
		return new Grid { Children = { _all, _none, _off } };
	}

	private static void TurnOn()
	{
		if (!SettingsStore.ReadOnlyDiagnostics)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.LearnHabits = "On"; });
			Habits.ProgramsNeeded?.Invoke();
			Widgets.Refresh("screen");
		}
	}

	private List<Used> Of(int back)
	{
		if (!Sample)
		{
			return Habits.ScreenOf(DateTime.Now, back);
		}
		double f = back switch { 0 => 1.0, 1 => 1.3, 2 => 0.5, 3 => 1.7, 4 => 1.1, 5 => 0.2, _ => 0.9 };
		return WorkSample.State == "empty" ? new List<Used>() : Names.Where((_, i) => WorkSample.State == "full" || i != 3).Select((n, i) => new Used("s" + i, n, 128.0 * f / (1.0 + i * 0.9))).ToList();
	}

	// "3 h 42 min", "42 min"
	internal static string Span(double minutes)
	{
		int m = (int)Math.Round(minutes);
		return m < 1 ? "under 1 min" : m < 60 ? m + " min" : m / 60 + " h" + (m % 60 > 0 ? " " + m % 60 + " min" : "");
	}

	private static string Tight(double minutes)
	{
		int m = (int)Math.Round(minutes);
		return m < 60 ? m + " min" : m / 60 + ":" + (m % 60).ToString("00", CultureInfo.InvariantCulture) + " h";
	}

	protected override void Fill()
	{
		bool on = Sample ? WorkSample.State != "empty" : Habits.On;
		List<Used> all = on ? Of(_back) : new List<Used>();
		double total = all.Sum(u => u.Minutes);
		bool none = on && total < 0.5 && _week == null;
		_off!.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
		_none!.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
		_all!.Visibility = on && !none ? Visibility.Visible : Visibility.Hidden;
		if (!on)
		{
			return;
		}
		_total!.Text = Tight(total);
		DateTime day = DateTime.Today.AddDays(-_back);
		double before = Of(_back + 1).Sum(u => u.Minutes);
		if (Size == "S")
		{
			_parts!.Set(all.Select(u => u.Minutes).ToArray());
			_under!.Text = all.Count > 0 ? all[0].Name : "";
			return;
		}
		_under!.Text = _back > 0 ? WorkWords.Day(day, DateTime.Today) : before >= 1.0 ? "yesterday " + Tight(before) : "today";
		_week?.Set(Enumerable.Range(0, 7).Select(i => (i == _back ? total : i == _back + 1 ? before : Of(i).Sum(u => u.Minutes), DateTime.Today.AddDays(-i))).ToArray(), _back);
		double most = all.Count > 0 ? all[0].Minutes : 1.0, high = Size == "M" ? 27.0 : 32.0;
		List!.Set(all.Where(u => u.Minutes >= 0.5).Take(12).Select(u => new WorkLine(u.Key, u.Name, high, () => Line(u, high), r => Update(r, u, most))));
	}

	private WorkRow Line(Used u, double high)
	{
		double side = Size == "M" ? 16.0 : 20.0;
		Image i = new Image { Width = side, Height = side, Stretch = Stretch.Uniform };
		if (!Sample && Habits.Programs.ByKey.TryGetValue(u.Key, out AppEntry? a))
		{
			AppsView.IconLater(new PinnedApp { Name = a.Name, LaunchPath = a.LaunchPath }, i, (int)Math.Ceiling(side * 1.5));
		}
		FrameworkElement mark = Sample ? new Border { Width = side, Height = side, CornerRadius = new CornerRadius(Tone.Tiles ? 0.0 : 5.0), Background = Tone.Lift2, Child = Text(u.Name.Substring(0, 1), Tone.Small, at: HorizontalAlignment.Center) } : i;
		WorkRow r = Entry(u.Key, high, mark, u.Name, end: " ");
		WidgetBar bar = new WidgetBar { Tone = Tone, Height = Tone.Seven ? 6.0 : 4.0, VerticalAlignment = VerticalAlignment.Bottom, Ink = Tone.Sign };
		r.Middle.VerticalAlignment = VerticalAlignment.Stretch;
		r.Middle.Margin = new Thickness(0.0, 2.0, 0.0, Size == "M" ? 3.0 : 4.0);
		((FrameworkElement)r.Middle.Children[0]).VerticalAlignment = VerticalAlignment.Top;
		r.Middle.Children.Add(bar);
		r.Tag = bar;
		r.End!.MinWidth = 46.0;
		r.End.TextAlignment = TextAlignment.Right;
		return r;
	}

	private void Update(WorkRow r, Used u, double most)
	{
		r.End!.Text = Tight(u.Minutes);
		r.End.Visibility = Visibility.Visible;
		WidgetBar bar = (WidgetBar)r.Tag;
		double to = u.Minutes / Math.Max(1.0, most);
		if (Math.Abs(bar.To - to) > 0.002)
		{
			bar.To = to;
			bar.InvalidateVisual();
		}
		AutomationProperties.SetName(r, u.Name + ", " + Span(u.Minutes));
	}

	protected override long Later(long now) => Habits.On && !Sample ? now + 60000L : long.MaxValue;

	protected override void CardMenu(ContextMenu m)
	{
		if (Habits.On)
		{
			for (int i = 0; i < 2 && Size == "M"; i++)
			{
				int back = i;
				m.Items.Add(TaskbarContextMenu.Choice(i == 0 ? "Today" : "Yesterday", _back == i, delegate { _back = back; Refresh(); }));
			}
			m.Items.Add(TaskbarContextMenu.Leaf("Forget all screen time", 0xE74D, delegate
			{
				Habits.ForgetScreen();
				Refresh();
			}));
		}
		else
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Count screen time", 0xE823, TurnOn));
		}
	}
}

// The parts of a whole beside each other on one line: the largest in the full colour, the next ones quieter.
internal sealed class WorkParts : WidgetPart
{
	private double[] _all = Array.Empty<double>();

	internal void Set(double[] all)
	{
		if (!all.SequenceEqual(_all))
		{
			_all = all;
			InvalidateVisual();
		}
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, r = Tone.Tiles ? 0.0 : h / 2.0, whole = _all.Sum(), x = 0.0;
		dc.PushClip(new RectangleGeometry(new Rect(0.0, 0.0, w, h), r, r));
		dc.DrawRectangle(Tone.Track, null, new Rect(0.0, 0.0, w, h));
		for (int i = 0; i < Math.Min(4, _all.Length) && whole > 0.0; i++)
		{
			double wide = _all[i] / whole * w;
			dc.PushOpacity(1.0 - i * 0.24);
			dc.DrawRectangle(Tone.Sign, null, new Rect(x, 0.0, Math.Max(0.0, wide - 1.5), h));
			dc.Pop();
			x += wide;
		}
		dc.Pop();
	}
}

// Seven days as bars, today at the right; a click shows that day.
internal sealed class WorkWeek : ButtonBase
{
	private readonly WidgetTone _tone;

	private (double Minutes, DateTime Day)[] _days = Array.Empty<(double, DateTime)>();

	private int _chosen, _over = -1;

	internal Action<int>? Picked;

	internal WorkWeek(WidgetTone tone)
	{
		_tone = tone;
		Template = WorkKey.Nothing;
		Focusable = false;
		Cursor = Cursors.Arrow;
		AutomationProperties.SetName(this, "The last seven days");
	}

	internal void Set((double, DateTime)[] days, int chosen)
	{
		if (chosen != _chosen || !days.SequenceEqual(_days))
		{
			(_days, _chosen) = (days, chosen);
			InvalidateVisual();
		}
	}

	private int At(double x) => _days.Length == 0 ? -1 : _days.Length - 1 - Math.Clamp((int)(x / Math.Max(1.0, ActualWidth) * _days.Length), 0, _days.Length - 1);

	protected override void OnMouseMove(MouseEventArgs e)
	{
		int over = At(e.GetPosition(this).X);
		if (over != _over)
		{
			_over = over;
			ToolTip = over >= 0 ? WorkWords.Day(_days[over].Day, DateTime.Today) + ": " + ScreenView.Span(_days[over].Minutes) : null;
			InvalidateVisual();
		}
		base.OnMouseMove(e);
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		_over = -1;
		InvalidateVisual();
		base.OnMouseLeave(e);
	}

	protected override void OnClick()
	{
		base.OnClick();
		int i = At(Mouse.GetPosition(this).X);
		if (i >= 0)
		{
			Picked?.Invoke(i);
		}
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, each = w / Math.Max(1, _days.Length), foot = h - 16.0, most = Math.Max(60.0, _days.Length > 0 ? _days.Max(d => d.Minutes) : 0.0);
		dc.DrawRectangle(Look.HitOnly, null, new Rect(0.0, 0.0, w, h));
		for (int i = 0; i < _days.Length; i++)
		{
			double x = (_days.Length - 1 - i) * each, wide = Math.Min(18.0, each * 0.6), tall = Math.Max(3.0, (foot - 2.0) * _days[i].Minutes / most), r = _tone.Tiles ? 0.0 : _tone.Mac ? Math.Min(5.0, tall / 2.0) : Math.Min(2.0, tall / 2.0);
			Brush b = i == _chosen ? _tone.Sign : i == _over ? _tone.Ink2 : _tone.Track;
			dc.DrawRoundedRectangle(b, null, new Rect(Math.Round(x + (each - wide) / 2.0), foot - tall, wide, tall), r, r);
			FormattedText t = new FormattedText(WorkWords.Letter(_days[i].Day), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(_tone.Words, FontStyles.Normal, i == _chosen ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), 10.5, i == _chosen ? _tone.Ink : _tone.Ink2, 1.25);
			dc.DrawText(t, new Point(x + (each - t.Width) / 2.0, h - t.Height));
		}
	}
}

// ===== habits: the last seven days of each, today at the right. A click marks a day, another takes the mark away.

internal sealed class HabitsView : WorkView
{
	private WorkField? _field;

	private FrameworkElement? _none;

	internal override bool Titled => true;

	protected override double UndoFoot => (Size == "S" ? 26.0 : 30.0) + 8.0;

	private double High => Size == "L" ? 40.0 : Size == "M" ? 36.0 : 26.0;

	protected override FrameworkElement Make()
	{
		_field = Field(Size == "S" ? 26.0 : 30.0, Size == "S" ? "New" : "New habit: walk, read, no sugar", 0xE710, Add);
		List = new WorkList(Tone) { Moved = (id, behind, _) => Do(b =>
		{
			if (b.Habits.Find(h => h.Id == id) is WorkHabit x)
			{
				b.Habits.Remove(x);
				b.Habits.Insert(behind == null ? 0 : b.Habits.FindIndex(h => h.Id == behind) + 1, x);
			}
		}) };
		_none = new StackPanel { VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Visibility = Visibility.Collapsed, Children = { Put(Glyph(0xE8FB, Size == "S" ? 18.0 : 22.0, Tone.Ink2), 0.0, 0.0, 0.0, 5.0), Sentence(Size == "S" ? "No habits yet" : "A small thing for every day", Size == "S" ? Tone.Small + 1.0 : Tone.Normal) } };
		return new DockPanel { Children = { To(Put(_field, 0.0, 6.0), Dock.Bottom), new Grid { Children = { Put(List, -6.0, 0.0, -6.0), _none } } } };
	}

	// Days in a row up to today; today itself may still be open.
	internal static int Streak(WorkHabit h, DateTime today)
	{
		HashSet<string> days = h.Days.ToHashSet(StringComparer.Ordinal);
		DateTime d = days.Contains(WorkDesk.Key(today)) ? today : today.AddDays(-1.0);
		int n = 0;
		while (days.Contains(WorkDesk.Key(d)))
		{
			(n, d) = (n + 1, d.AddDays(-1.0));
		}
		return n;
	}

	protected override void Fill()
	{
		DateTime today = Now.Date;
		string key = WorkDesk.Key(today);
		List<WorkHabit> all = Book.Habits;
		_none!.Visibility = all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
		int done = all.Count(h => h.Days.Contains(key));
		Aside(all.Count == 0 ? "" : done == all.Count ? "All done" : done + " of " + all.Count);
		List!.Set(all.Select(h => new WorkLine(h.Id, h.Name + key, High, () => Line(h, today), r => Update(r, h, today))));
	}

	private WorkRow Line(WorkHabit h, DateTime today)
	{
		string id = h.Id;
		if (Size == "S")
		{
			WorkTick now = new WorkTick(Tone, h.Days.Contains(WorkDesk.Key(today)), h.Name + ", today", on => Mark(id, today, on), 22.0, 16.0) { ToolTip = "Done today" };
			WorkRow s = Entry(id, High, now, h.Name, end: " ");
			s.Mark!.Margin = new Thickness(-3.0, 0.0, 6.0, 0.0);
			s.Tag = new[] { now };
			s.Click = delegate { now.IsChecked = now.IsChecked != true; Mark(id, today, now.IsChecked == true); };
			s.Moves = true;
			return s;
		}
		WorkRow r = new WorkRow(Tone, id, High);
		double side = Size == "L" ? 24.0 : 22.0;
		StackPanel week = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
		WorkTick[] ticks = new WorkTick[7];
		for (int i = 0; i < 7; i++)
		{
			DateTime day = today.AddDays(i - 6);
			ticks[i] = new WorkTick(Tone, h.Days.Contains(WorkDesk.Key(day)), h.Name + ", " + WorkWords.Day(day, today), on => Mark(id, day, on), side, Size == "L" ? 20.0 : 18.0) { Letter = WorkWords.Letter(day), Quiet = i < 6, ToolTip = WorkWords.Day(day, today) };
			week.Children.Add(ticks[i]);
		}
		r.Tag = ticks;
		r.Dock.Children.Add(To(week, Dock.Right));
		r.Title = Text(h.Name, Tone.Normal);
		r.Under = Text("", Tone.Small, Tone.Ink2);
		r.Middle.Margin = new Thickness(0.0, 0.0, 8.0, 0.0);
		r.Middle.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { r.Title, r.Under } });
		r.Dock.Children.Add(r.Middle);
		r.Click = delegate { Edit(r, h.Name, text => Do(_ => h.Name = text)); };
		return r;
	}

	private void Update(WorkRow r, WorkHabit h, DateTime today)
	{
		WorkTick[] ticks = (WorkTick[])r.Tag;
		for (int i = 0; i < ticks.Length; i++)
		{
			ticks[i].Set(h.Days.Contains(WorkDesk.Key(today.AddDays(i - ticks.Length + 1))));
		}
		int n = Streak(h, today);
		string says = n > 1 ? n + " days in a row" : n == 1 ? "1 day" : "";
		if (r.Under != null)
		{
			r.Under.Text = says;
			r.Under.Visibility = says.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		}
		else
		{
			r.End!.Text = n > 1 ? n.ToString(Local) : "";
			r.End.ToolTip = says;
			r.End.Visibility = n > 1 ? Visibility.Visible : Visibility.Collapsed;
		}
		AutomationProperties.SetName(r, h.Name + (says.Length > 0 ? ", " + says : ""));
	}

	protected override long Later(long now) => now + (long)Math.Clamp((Now.Date.AddDays(1.0) - Now).TotalMilliseconds + 500.0, 500.0, 90000000.0);

	private void Mark(string id, DateTime day, bool on) => Do(b =>
	{
		if (b.Habits.Find(h => h.Id == id) is WorkHabit h)
		{
			string key = WorkDesk.Key(day);
			h.Days.Remove(key);
			if (on)
			{
				h.Days.Add(key);
			}
		}
	});

	private void Add(string text)
	{
		WorkHabit h = new WorkHabit { Name = WorkWords.Cap(text) };
		_field!.Text = "";
		Do(b => b.Habits.Add(h));
		List?.Show(h.Id);
	}

	protected override void RowMenu(ContextMenu m, WorkRow row)
	{
		if (Book.Habits.Find(h => h.Id == row.Id) is not WorkHabit h)
		{
			return;
		}
		m.Items.Add(TaskbarContextMenu.Leaf("Change its name", 0xE70F, delegate { Edit(row, h.Name, text => Do(_ => h.Name = text)); }));
		if (Book.Habits.IndexOf(h) > 0)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Move to the top", 0xE74A, delegate { Do(b => WorkDesk.Move(b.Habits, h, 0)); }));
		}
		m.Items.Add(TaskbarContextMenu.Leaf("Delete", 0xE74D, delegate { Delete(Book.Habits, x => x.Id == h.Id, h.Name); }));
	}
}

// ===== goals: a bar you push. Drag it, or turn the wheel over it.

internal sealed class GoalsView : WorkView
{
	private WorkField? _field;

	private FrameworkElement? _none;

	private WidgetRing? _ring;

	internal override bool Titled => true;

	protected override double UndoFoot => Size == "S" ? 2.0 : 38.0;

	private double High => Size == "L" ? 44.0 : 36.0;

	protected override FrameworkElement Make()
	{
		(_field, _ring) = (null, null);
		_none = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0.0, 0.0, 0.0, Size == "S" ? 30.0 : 0.0), Visibility = Visibility.Collapsed, IsHitTestVisible = false, Children = { Put(Glyph(0xE7C1, Size == "S" ? 18.0 : 22.0, Tone.Ink2), 0.0, 0.0, 0.0, 5.0), Sentence(Size == "S" ? "No goal yet" : "Something you want to reach", Size == "S" ? Tone.Small + 1.0 : Tone.Normal) } };
		if (Size == "S")
		{
			// the first goal as a ring; the wheel pushes it
			_field = Field(26.0, "300 pages", 0xE710, Add);
			_ring = new WidgetRing { Tone = Tone, Calm = true };
			if (!Tone.Tiles)
			{
				_ring.Width = _ring.Height = Math.Min(Room.Width, Room.Height);
			}
			Grid g = new Grid { Background = Look.HitOnly, Children = { _ring, _none, Put(_field, down: VerticalAlignment.Bottom) } };
			g.MouseWheel += delegate(object sender, MouseWheelEventArgs e)
			{
				if (Book.Goals.Count > 0)
				{
					e.Handled = true;
					Push(Book.Goals[0], e.Delta > 0 ? 1 : -1);
				}
			};
			return g;
		}
		_field = Field(30.0, "New goal: read 300 pages", 0xE710, Add);
		_field.ToolTip = "Write a goal and press Enter: \u201Cread 300 pages\u201D, \u201Csave 1500 \u20AC\u201D. Without a number it counts to 100 %";
		List = new WorkList(Tone) { Moved = (id, behind, _) => Do(b =>
		{
			if (b.Goals.Find(x => x.Id == id) is WorkGoal x)
			{
				b.Goals.Remove(x);
				b.Goals.Insert(behind == null ? 0 : b.Goals.FindIndex(h => h.Id == behind) + 1, x);
			}
		}) };
		return new DockPanel { Children = { To(Put(_field, 0.0, 6.0), Dock.Bottom), new Grid { Children = { Put(List, -6.0, 0.0, -6.0), _none } } } };
	}

	// How far one push goes: 1 for what is counted in pieces, a round part of it for large sums.
	internal static double Push(double whole)
	{
		double raw = whole / 60.0, ten = Math.Pow(10.0, Math.Floor(Math.Log10(Math.Max(raw, 1e-9)))), n = raw / ten;
		double step = (n <= 1.0 ? 1.0 : n <= 2.0 ? 2.0 : n <= 5.0 ? 5.0 : 10.0) * ten;
		return whole >= 10.0 ? Math.Max(1.0, step) : step >= 0.1 ? step : 0.1;
	}

	private static string Counted(WorkGoal g) => g.Unit == "%" ? Math.Round(g.Done / g.Whole * 100.0).ToString("0", CultureInfo.CurrentCulture) + "%" : WorkWords.Number(g.Done) + " of " + WorkWords.Number(g.Whole) + (g.Unit.Length > 0 ? " " + g.Unit : "");

	protected override void Fill()
	{
		List<WorkGoal> all = Book.Goals;
		_none!.Visibility = all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
		int reached = all.Count(g => g.Done >= g.Whole);
		Aside(reached > 0 && Size != "S" ? reached + " reached" : "");
		if (_ring != null)
		{
			_ring.Visibility = all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
			_field!.Visibility = all.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
			if (all.Count > 0)
			{
				WorkGoal g = all[0];
				_ring.Share = g.Done / g.Whole;
				_ring.Colour = g.Done >= g.Whole ? Tone.Good : null;
				_ring.Label = g.Name;
				_ring.ToolTip = g.Name + ": " + Counted(g) + ". Turn the wheel to push it";
				AutomationProperties.SetName(_ring, g.Name + ", " + Counted(g));
				_ring.InvalidateVisual();
			}
			return;
		}
		List!.Set(all.Select(g => new WorkLine(g.Id, g.Name + g.Whole + g.Unit, High, () => Line(g), r => Update(r, g))));
	}

	private WorkRow Line(WorkGoal g)
	{
		WorkRow r = Entry(g.Id, High, null, g.Name, end: " ");
		r.Dock.Children.Remove(r.Middle);
		r.Dock.Children.Remove(r.End);
		WorkPush bar = new WorkPush(Tone, g.Name, Push(g.Whole) / g.Whole, share =>
		{
			g.Done = Math.Round(share * g.Whole / Push(g.Whole)) * Push(g.Whole);
			r.End!.Text = Counted(g);
			r.End.Foreground = g.Done >= g.Whole ? Tone.Good : Tone.Ink2;
		}, () => Do(_ => g.Done = Math.Clamp(g.Done, 0.0, g.Whole))) { Height = 16.0 };
		DockPanel top = new DockPanel { Children = { r.End, r.Middle } };
		DockPanel.SetDock(r.End!, Dock.Right);
		r.Tag = bar;
		StackPanel two = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { top, Put(bar, 0.0, Size == "L" ? 2.0 : 0.0) } };
		r.Dock.Children.Add(two);
		r.Tools = new (int, string, Action)[] { (0xE711, "Delete", delegate { Delete(Book.Goals, x => x.Id == g.Id, g.Name); }) };
		r.MouseWheel += delegate(object sender, MouseWheelEventArgs e)
		{
			if (bar.IsMouseOver)
			{
				e.Handled = true;
				Push(g, e.Delta > 0 ? 1 : -1);
			}
		};
		return r;
	}

	private void Push(WorkGoal g, int by) => Do(_ => g.Done = Math.Clamp(Math.Round(g.Done / Push(g.Whole) + by) * Push(g.Whole), 0.0, g.Whole));

	private void Update(WorkRow r, WorkGoal g)
	{
		WorkPush bar = (WorkPush)r.Tag;
		bar.Set(g.Done / g.Whole, g.Done >= g.Whole);
		r.End!.Text = Counted(g);
		r.End.Visibility = Visibility.Visible;
		r.End.Foreground = g.Done >= g.Whole && !Tone.Tiles ? Tone.Good : Tone.Ink2;
		AutomationProperties.SetName(r, g.Name + ", " + Counted(g));
	}

	private void Add(string text)
	{
		if (WorkWords.Goal(text) is { } g)
		{
			WorkGoal now = new WorkGoal { Name = g.Name, Done = g.Done, Whole = g.Whole, Unit = g.Unit };
			_field!.Text = "";
			Do(b => b.Goals.Add(now));
			List?.Show(now.Id);
			if (Size == "S")
			{
				Owner?.EndWriting();
			}
		}
	}

	// A goal as it would be typed: the number first, so that a number in its name is not taken for it.
	internal static string Written(WorkGoal g) => g.Unit.Length > 0 ? WorkWords.Bare(g.Whole) + " " + g.Unit + " " + g.Name : g.Name + " " + WorkWords.Bare(g.Whole);

	// A goal was written anew. While its number and unit stand there as they were offered only the name is new; without any number too.
	internal static void Rewrite(WorkGoal g, string typed)
	{
		typed = typed.Trim();
		string number = WorkWords.Bare(g.Whole) + (g.Unit.Length > 0 ? " " + g.Unit : "");
		bool first = g.Unit.Length > 0;
		if (typed == number || (first ? typed.StartsWith(number + " ", StringComparison.Ordinal) : typed.EndsWith(" " + number, StringComparison.Ordinal)))
		{
			string name = (first ? typed.Substring(number.Length) : typed.Substring(0, typed.Length - number.Length)).Trim(' ', ',', ':', '-');
			g.Name = name.Length > 0 ? WorkWords.Cap(name) : g.Name;
		}
		else if (WorkWords.Goal(typed, out bool counted) is { } n)
		{
			g.Name = n.Name;
			if (counted)
			{
				(g.Whole, g.Unit, g.Done) = (n.Whole, n.Unit, Math.Min(n.Done > 0.0 ? n.Done : g.Done, n.Whole));
			}
		}
	}

	private void One(ContextMenu m, WorkGoal g, WorkRow? row)
	{
		m.Items.Add(TaskbarContextMenu.Leaf("How far are you?\u2026", 0xE70F, delegate
		{
			string was = WorkWords.Bare(g.Done);
			if (TextPrompt.Show(g.Name + ", of " + WorkWords.Number(g.Whole) + (g.Unit.Length > 0 ? " " + g.Unit : ""), was, "Goal") is string typed && typed.Trim() != was && WorkWords.Number(typed.Trim()) is double d)
			{
				Do(_ => g.Done = Math.Clamp(d, 0.0, g.Whole));
			}
		}));
		m.Items.Add(TaskbarContextMenu.Leaf("Change the goal\u2026", 0xE7C1, delegate
		{
			string was = Written(g);
			if (TextPrompt.Show("For example: read 300 pages", was, "Goal") is string typed && typed.Trim() != was && typed.Trim().Length > 0)
			{
				Do(_ => Rewrite(g, typed));
			}
		}));
		m.Items.Add(TaskbarContextMenu.Leaf("Delete", 0xE74D, delegate { Delete(Book.Goals, x => x.Id == g.Id, g.Name); }));
	}

	protected override void RowMenu(ContextMenu m, WorkRow row)
	{
		if (Book.Goals.Find(g => g.Id == row.Id) is WorkGoal g)
		{
			One(m, g, row);
		}
	}

	protected override void CardMenu(ContextMenu m)
	{
		if (Size == "S")
		{
			if (Book.Goals.Count > 0)
			{
				One(m, Book.Goals[0], null);
			}
			if (Book.Goals.Count > 1)
			{
				m.Items.Add(TaskbarContextMenu.Sub("Show", 0xE7C1, Book.Goals.Select((g, i) => (object)TaskbarContextMenu.Choice(g.Name, i == 0, delegate { Do(b => WorkDesk.Move(b.Goals, g, 0)); })).ToArray()));
			}
			m.Items.Add(TaskbarContextMenu.Leaf("New goal\u2026", 0xE710, delegate
			{
				if (TextPrompt.Show("For example: read 300 pages", "", "New goal") is string typed && WorkWords.Goal(typed) is { } n)
				{
					Do(b => b.Goals.Insert(0, new WorkGoal { Name = n.Name, Done = n.Done, Whole = n.Whole, Unit = n.Unit }));
				}
			}));
		}
	}
}

// The bar of a goal: pushed with the pointer, in steps; it fills with a spring.
internal sealed class WorkPush : Thumb
{
	private readonly WidgetTone _tone;

	private readonly Action<double> _moved;

	private readonly Action _done;

	private readonly double _step;

	private readonly Spring _at = new Spring(0.0, 0.26, 0.86, 0.0008);

	private bool _reached, _first = true;

	internal WorkPush(WidgetTone tone, string name, double step, Action<double> moved, Action done)
	{
		(_tone, _step, _moved, _done) = (tone, step, moved, done);
		Template = WorkKey.Nothing;
		Focusable = false;
		Cursor = Cursors.Hand;
		ToolTip = "Drag it, or turn the wheel";
		AutomationProperties.SetName(this, "How far: " + name);
		DragStarted += delegate { To(Mouse.GetPosition(this).X); };
		DragDelta += delegate { To(Mouse.GetPosition(this).X); };
		DragCompleted += delegate { _done(); };
	}

	internal void To(double x)
	{
		double share = Math.Clamp(Math.Round(x / Math.Max(1.0, ActualWidth) / _step) * _step, 0.0, 1.0);
		_moved(share);
		Set(share, share >= 1.0);
	}

	internal void Set(double share, bool reached)
	{
		share = Math.Clamp(share, 0.0, 1.0);
		if (share == _at.Target && reached == _reached && !_first)
		{
			return;
		}
		(_reached, _at.Target) = (reached, share);
		if (Motion.Enabled && IsVisible && !_first)
		{
			Frames.Run(Step);
		}
		else
		{
			_at.Jump(share);
		}
		_first = false;
		InvalidateVisual();
	}

	private bool Step(double dt)
	{
		bool more = _at.Step(dt);
		InvalidateVisual();
		return more && IsVisible;
	}

	protected override void OnMouseEnter(MouseEventArgs e)
	{
		InvalidateVisual();
		base.OnMouseEnter(e);
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		InvalidateVisual();
		base.OnMouseLeave(e);
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, thick = _tone.Tiles ? 6.0 : _tone.Mac ? IsMouseOver || IsDragging ? 8.0 : 6.0 : IsMouseOver || IsDragging ? 6.0 : 4.0, r = _tone.Tiles ? 0.0 : thick / 2.0, y = (h - thick) / 2.0, x = Math.Clamp(_at.Value, 0.0, 1.0) * w;
		Brush ink = _reached && !_tone.Tiles ? _tone.Good : _tone.Sign;
		dc.DrawRectangle(Look.HitOnly, null, new Rect(0.0, 0.0, w, h));
		dc.DrawRoundedRectangle(_tone.Track, null, new Rect(0.0, y, w, thick), r, r);
		if (x > 0.5)
		{
			dc.DrawRoundedRectangle(ink, null, new Rect(0.0, y, Math.Max(thick, x), thick), r, r);
		}
		if (IsMouseOver || IsDragging)
		{
			double k = IsDragging ? 7.0 : 6.0;
			Point c = new Point(Math.Clamp(x, k, w - k), h / 2.0);
			if (_tone.Tiles)
			{
				dc.DrawRectangle(_tone.Ink, null, new Rect(c.X - 3.0, 0.0, 6.0, h));
			}
			else
			{
				dc.DrawEllipse(Brushes.White, WidgetTone.Stroke(_tone.Line, 1.0), c, k, k);
				dc.DrawEllipse(ink, null, c, k - 3.0, k - 3.0);
			}
		}
	}
}
