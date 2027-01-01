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
using System.Windows.Media.Animation;

namespace Win81Layer;

// ===== timers, each with a name, and a stopwatch. "10 tea" and Enter starts one. A timer that has ended stays in the list: one click
// starts it again. It counts from the moment it ends, so a card that is covered or a PC that sleeps never makes it wrong.

internal sealed class TimersView : WorkView
{
	private WidgetRing? _ring;

	private WorkField? _field;

	private WorkSwitch? _which;

	private TextBlock? _meant, _time;

	private FrameworkElement? _timers, _watch, _none;

	private WorkKey? _go, _lap;

	private WorkList? _laps;

	private bool Watches => Item.Get("show") == "watch";

	internal override bool Titled => true;

	internal override bool OnlyWhenSeen => true;

	protected override double UndoFoot => Size == "S" ? 2.0 : 38.0;

	protected override FrameworkElement Make()
	{
		(_ring, _field, _which, _meant, _time, _timers, _watch, _none, _go, _lap, _laps) = (null, null, null, null, null, null, null, null, null, null, null);
		if (Size == "S")
		{
			return Small();
		}
		_meant = Even(new TextBlock { FontFamily = Tone.Words, FontSize = Tone.Small, Foreground = Tone.Tiles && !Tone.Contrast ? WidgetTone.B(Tone.Body) : Tone.Accent, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0.0, 0.0, 10.0, 1.0) });
		_field = Field(30.0, "10 tea", 0xE710, Add, _meant);
		_field.ToolTip = "Write how long and what for, then Enter: \u201C10 tea\u201D, \u201C1h 20m report\u201D, \u201Ccall at 11:00\u201D";
		_field.Typed = text => _meant.Text = Meant(text, Now);
		_which = new WorkSwitch(Tone, "Show", new[] { "Timers", "Stopwatch" }, Watches ? 1 : 0, i => Turn(i == 1));
		// (the place of the field is kept while the stopwatch is shown: the switch does not move)
		DockPanel foot = new DockPanel { Height = 30.0, Margin = new Thickness(0.0, 6.0, 0.0, 0.0), Children = { To(Put(_which, 8.0), Dock.Right), _field } };
		List = new WorkList(Tone) { Moved = (id, behind, _) => Do(b =>
		{
			if (b.Timers.Find(t => t.Id == id) is WorkTimer t)
			{
				b.Timers.Remove(t);
				b.Timers.Insert(behind == null ? 0 : b.Timers.FindIndex(x => x.Id == behind) + 1, t);
			}
		}) };
		_none = Quick();
		_timers = new Grid { Children = { Put(List, -6.0, 0.0, -6.0), _none } };
		_watch = Stopwatch();
		return new DockPanel { Children = { To(foot, Dock.Bottom), new Grid { Children = { _timers, _watch } } } };
	}

	// The small card: the one timer that counts now, as a ring; a click stops it and lets it go on.
	private FrameworkElement Small()
	{
		_ring = new WidgetRing { Tone = Tone, Calm = true };
		if (!Tone.Tiles)
		{
			_ring.Width = _ring.Height = Math.Min(Room.Width, Room.Height);
		}
		_timers = Press(_ring, "Start or pause", delegate
		{
			if (Watches)
			{
				Run();
			}
			else if (First() is WorkTimer t)
			{
				Toggle(t.Id);
			}
		}, Tone.Mac ? 12.0 : null);
		_none = Quick();
		return new Grid { Children = { _timers, _none } };
	}

	// No timer yet: three that are wanted often.
	private FrameworkElement Quick()
	{
		UniformGrid three = new UniformGrid { Rows = 1, HorizontalAlignment = HorizontalAlignment.Center };
		double side = Size == "S" ? 38.0 : 48.0;
		foreach (int m in new[] { 5, 10, 25 })
		{
			TextBlock n = Even(Text(m.ToString(CultureInfo.InvariantCulture), Size == "S" ? 15.0 : 18.0, weight: Strong, at: HorizontalAlignment.Center));
			n.VerticalAlignment = VerticalAlignment.Center;
			FrameworkElement key = Press(n, m + " minutes", delegate { Begin(m * 60, m + " min"); }, Tone.Tiles ? null : Tone.Mac ? side / 2.0 : Tone.Inner, Tone.Lift);
			key.Width = key.Height = side;
			three.Children.Add(Put(key, 3.0, 0.0, 3.0));
		}
		TextBlock says = Text("minutes", Tone.Small, Tone.Ink2, at: HorizontalAlignment.Center);
		return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, Children = { three, Put(says, 0.0, 6.0) } };
	}

	private FrameworkElement Stopwatch()
	{
		_time = Figure("0:00", Size == "L" ? 54.0 : 40.0);
		_time.VerticalAlignment = VerticalAlignment.Center;
		double side = Size == "L" ? 44.0 : 38.0;
		_go = new WorkKey(Tone, 0xE768, "Start", Run, side, 15.0) { Plate = true };
		_lap = new WorkKey(Tone, 0xE72C, "Reset", Lap, side, 14.0) { Plate = true };
		DockPanel top = new DockPanel { Children = { To(Put(_go, 8.0), Dock.Right), To(_lap, Dock.Right), _time } };
		if (Size == "M")
		{
			return top;
		}
		_laps = new WorkList(Tone);
		return new DockPanel { Children = { To(Put(top, 0.0, 2.0, 0.0, 8.0), Dock.Top), Put(_laps, -6.0, 0.0, -6.0) } };
	}

	private void Turn(bool watch)
	{
		Keep("show", watch ? "watch" : null);
		_which?.Set(watch ? 1 : 0);
		Refresh();
	}

	// ----- what is shown

	private static int LeftOf(WorkTimer t, DateTime utc) => t.Until > 0L ? (int)Math.Max(0L, (t.Until - utc.Ticks + 9999999L) / 10000000L) : t.Left > 0 ? t.Left : t.Length;

	private DateTime UtcNow => Now.ToUniversalTime();

	// The one the small card shows: one that has ended, otherwise the next to end, otherwise one that waits.
	private WorkTimer? First() => Book.Timers.OrderBy(t => t.Ended > 0L ? 0 : t.Until > 0L ? 1 : t.Left > 0 ? 2 : 3).ThenBy(t => t.Until).FirstOrDefault();

	protected override void Fill()
	{
		DateTime utc = UtcNow;
		WorkWatch watch = Book.Watch;
		long ran = watch.At(utc);
		int running = Book.Timers.Count(t => t.Until > 0L);
		if (_ring != null)
		{
			WorkTimer? t = First();
			bool empty = !Watches && t == null;
			_none!.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
			_timers!.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
			Aside(!Watches && running > 1 ? running + " run" : "");
			if (Watches)
			{
				bool on = watch.Since > 0L;
				(_ring.InMiddle, _ring.Label, _ring.Share, _ring.Colour) = (Clock(ran, !on && ran > 0L && ran < 3600000L), on ? "" : ran > 0L ? "Paused" : "Start", on || ran > 0L ? ran % 60000L / 60000.0 : 0.0, on ? null : Tone.Ink2);
				Called("Stopwatch", on ? "Pause" : "Start");
			}
			else if (t != null)
			{
				int left = LeftOf(t, utc);
				_ring.InMiddle = t.Ended > 0L ? "0:00" : WorkWords.Left(left);
				_ring.Label = t.Name;
				_ring.Share = t.Ended > 0L ? 1.0 : (double)left / t.Length;
				_ring.Colour = t.Ended > 0L ? Tone.Hot : t.Until > 0L ? null : Tone.Ink2;
				Called(t.Name, t.Ended > 0L ? "Time is up. Done" : t.Until > 0L ? "Pause" : "Start");
				Beat(_ring, t.Ended);
			}
			_ring.InvalidateVisual();
			return;
		}
		_timers!.Visibility = Watches ? Visibility.Hidden : Visibility.Visible;
		_watch!.Visibility = Watches ? Visibility.Visible : Visibility.Hidden;
		_field!.Visibility = Watches ? Visibility.Hidden : Visibility.Visible;
		if (Watches)
		{
			bool on = watch.Since > 0L;
			Aside(running > 0 ? running == 1 ? "1 timer runs" : running + " timers run" : "");
			_time!.Text = Clock(ran, !on && ran > 0L && ran < 3600000L);
			_go!.Glyph = on ? 0xE769 : 0xE768;
			_go.Called(on ? "Pause" : "Start");
			_lap!.Glyph = on ? 0xE7C1 : 0xE72C;
			_lap.Called(on ? "Lap" : "Reset");
			_lap.Visibility = on || ran > 0L ? Visibility.Visible : Visibility.Hidden;
			_laps?.Set(Enumerable.Range(0, watch.Laps.Count).Reverse().Select(i => new WorkLine("l" + i, watch.Laps[i].ToString(CultureInfo.InvariantCulture), 26.0, () => Entry("l" + i, 26.0, null, "Lap " + (i + 1), end: Clock(watch.Laps[i] - (i > 0 ? watch.Laps[i - 1] : 0L), true) + "    " + Clock(watch.Laps[i], true)))));
			return;
		}
		Aside(running > 0 ? running == 1 ? "1 runs" : running + " run" : "");
		_none!.Visibility = Book.Timers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
		List!.Set(Book.Timers.Select(t => new WorkLine(t.Id, t.Name + t.Length, 36.0, () => Line(t), r => Update(r, t, utc))));
	}

	private void Called(string name, string what)
	{
		string says = what + ": " + name;
		if (_timers!.ToolTip as string != says)
		{
			_timers.ToolTip = says;
			AutomationProperties.SetName(_timers, says);
		}
	}

	internal static string Clock(long ms, bool fine) => WorkWords.Left((int)(ms / 1000L)) + (fine ? CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator + (ms % 1000L / 10L).ToString("00", CultureInfo.InvariantCulture) : "");

	private WorkRow Line(WorkTimer t)
	{
		string id = t.Id;
		WorkDial dial = new WorkDial(Tone, "Start " + t.Name, delegate { Toggle(id); });
		WorkRow r = Entry(id, 36.0, dial, t.Name, end: " ", size: Tone.Normal + 1.0);
		r.End!.FontSize = Tone.Normal + 2.0;
		r.End.FontFamily = Tone.Figures;
		r.Click = delegate { Toggle(id); };
		r.Tools = new (int, string, Action)[] { (0xE72C, "From the start", delegate { Back(id); }), (0xE711, "Delete", delegate { Remove(id); }) };
		r.Moves = true;
		return r;
	}

	private void Update(WorkRow r, WorkTimer t, DateTime utc)
	{
		int left = LeftOf(t, utc);
		WorkDial dial = (WorkDial)r.Mark!;
		bool runs = t.Until > 0L, over = t.Ended > 0L;
		dial.Show(over ? 1.0 : runs || t.Left > 0 ? (double)left / t.Length : 0.0, over ? 0xE73E : runs ? 0xE769 : 0xE768, over ? Tone.Hot : runs ? Tone.Sign : Tone.Ink2, (over ? "Done with " : runs ? "Pause " : "Start ") + t.Name);
		r.End!.Text = over ? "Time is up" : WorkWords.Left(left);
		r.End.FontSize = over ? Tone.Normal : Tone.Normal + 2.0;
		r.End.Foreground = over ? Tone.Hot : runs ? Tone.Ink : Tone.Ink2;
		Beat(dial, t.Ended);
		AutomationProperties.SetName(r, t.Name + ", " + (over ? "time is up" : WorkWords.Left(left) + (runs ? ", runs" : "")));
	}

	// It has just ended: the sign beats a few times, then it stays lit. (Nothing moves for hours on a desk where nobody sits.)
	private readonly HashSet<long> _beaten = new HashSet<long>();

	private void Beat(UIElement what, long ended)
	{
		if (ended <= 0L || Sample || !_beaten.Add(ended))
		{
			return;
		}
		if (Motion.Enabled && UtcNow.Ticks - ended < 200000000L)
		{
			what.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1.0, 0.3, TimeSpan.FromMilliseconds(420.0)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(5.0), FillBehavior = FillBehavior.Stop });
		}
	}

	// Each second while something counts and the card can be seen; otherwise never.
	protected override long Later(long now)
	{
		if (Sample)
		{
			return long.MaxValue;
		}
		DateTime utc = UtcNow;
		long next = long.MaxValue;
		if (Watches && Book.Watch.Since > 0L)
		{
			next = 1000L - Book.Watch.At(utc) % 1000L;
		}
		if (!Watches || Size != "S")
		{
			foreach (WorkTimer t in Book.Timers.Where(t => t.Until > 0L && !Watches))
			{
				next = Math.Min(next, Math.Max(0L, t.Until - utc.Ticks) / 10000L % 1000L);
			}
		}
		return next == long.MaxValue ? next : now + Math.Max(30L, next + 15L);
	}

	// ----- what the user does

	// What is understood while it is typed. An hour of the clock is shown as one: 11:00 alone would be eleven minutes.
	internal static string Meant(string text, DateTime now) => WorkWords.Counted(text, now) is not { } t ? "" : t.End is DateTime end ? "until " + end.ToLocalTime().ToString("t", CultureInfo.CurrentCulture) : WorkWords.Left(t.Seconds);

	private void Add(string text)
	{
		if (WorkWords.Counted(text, Now) is { } t)
		{
			_field!.Text = "";
			Begin(t.Seconds, t.Name, t.End);
		}
		else
		{
			_meant!.Text = "how long?";
		}
	}

	private void Begin(int seconds, string name, DateTime? end = null)
	{
		WorkTimer t = new WorkTimer { Name = name, Length = seconds, Until = end?.Ticks ?? UtcNow.Ticks + seconds * 10000000L, Fixed = end != null };
		Do(b => b.Timers.Add(t));
		List?.Show(t.Id);
	}

	private void With(string id, Action<WorkTimer> change) => Do(b =>
	{
		if (b.Timers.Find(t => t.Id == id) is WorkTimer t)
		{
			change(t);
		}
	});

	// Start, pause, go on; and after its end: seen.
	private void Toggle(string id) => With(id, t =>
	{
		DateTime utc = UtcNow;
		if (t.Ended > 0L)
		{
			(t.Ended, t.Left) = (0L, 0);
		}
		else if (t.Until > 0L)
		{
			(t.Left, t.Until, t.Fixed) = (Math.Max(1, LeftOf(t, utc)), 0L, false);
		}
		else
		{
			(t.Until, t.Left) = (utc.Ticks + LeftOf(t, utc) * 10000000L, 0);
		}
	});

	// From the start: it goes on running if it ran.
	private void Back(string id) => With(id, t => (t.Until, t.Left, t.Ended, t.Fixed) = (t.Until > 0L || t.Ended > 0L ? UtcNow.Ticks + t.Length * 10000000L : 0L, 0, 0L, false));

	// A timer as it would be typed.
	internal static string Written(WorkTimer t) => WorkWords.Length(t.Length) + (t.Name == WorkWords.Length(t.Length) ? "" : " " + t.Name);

	// A timer was written anew. Its length is offered without the seconds of a long one, so it is compared with what was offered: only
	// another one begins anew, a new name leaves the timer alone.
	internal static void Rewrite(WorkTimer t, string text, DateTime now)
	{
		string length = WorkWords.Length(t.Length);
		text = text.Trim();
		if (text == length || text.StartsWith(length + " ", StringComparison.Ordinal))
		{
			string name = text.Substring(length.Length).Trim(' ', ',', ':', '-');
			if (!WorkWords.IsLong(name) || (t.Name != length && WorkWords.IsLong(t.Name)))   // ("4 h 35 min 30 s call" is another length)
			{
				t.Name = name.Length > 0 ? WorkWords.Cap(name) : length;
				return;
			}
		}
		if (WorkWords.Counted(text, now) is not { } n)
		{
			t.Name = text;
			return;
		}
		t.Name = n.Name;
		if (n.End is DateTime end)
		{
			(t.Length, t.Left, t.Ended, t.Until, t.Fixed) = (n.Seconds, 0, 0L, end.Ticks, true);   // (an hour of the clock: it waits for that, whatever it did)
		}
		else if (n.Seconds != t.Length && n.Seconds != WorkWords.Counted(length, now)?.Seconds)
		{
			(t.Length, t.Left, t.Ended, t.Until, t.Fixed) = (n.Seconds, 0, 0L, t.Until > 0L ? now.ToUniversalTime().Ticks + n.Seconds * 10000000L : 0L, false);
		}
	}

	private void Remove(string id)
	{
		if (Book.Timers.Find(t => t.Id == id) is WorkTimer t)
		{
			Delete(Book.Timers, x => x.Id == id, t.Name);
		}
	}

	private void Run() => Do(b =>
	{
		DateTime utc = UtcNow;
		(b.Watch.Had, b.Watch.Since) = (b.Watch.At(utc), b.Watch.Since > 0L ? 0L : utc.Ticks);
	});

	private void Lap() => Do(b =>
	{
		if (b.Watch.Since > 0L)
		{
			b.Watch.Laps.Add(b.Watch.At(UtcNow));
		}
		else
		{
			b.Watch = new WorkWatch();
		}
	});

	// ----- the menu

	protected override void RowMenu(ContextMenu m, WorkRow row)
	{
		if (!Watches && Book.Timers.Find(t => t.Id == row.Id) is WorkTimer t)
		{
			One(m, t, row);
		}
	}

	private void One(ContextMenu m, WorkTimer t, WorkRow? row)
	{
		string id = t.Id;
		m.Items.Add(TaskbarContextMenu.Leaf(t.Ended > 0L ? "Done" : t.Until > 0L ? "Pause" : "Start", t.Ended > 0L ? 0xE73E : t.Until > 0L ? 0xE769 : 0xE768, delegate { Toggle(id); }));
		m.Items.Add(TaskbarContextMenu.Leaf("From the start", 0xE72C, delegate { Back(id); }));
		if (t.Until > 0L || t.Ended > 0L)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("One minute more", 0xE710, delegate { With(id, x => (x.Until, x.Ended, x.Fixed) = ((x.Until > 0L ? x.Until : UtcNow.Ticks) + 600000000L, 0L, x.Fixed && x.Until > 0L)); }));
		}
		if (row != null)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Change\u2026", 0xE70F, delegate
			{
				Edit(row, Written(t), text => With(id, x => Rewrite(x, text, Now)));
			}));
		}
		m.Items.Add(TaskbarContextMenu.Leaf("Delete", 0xE74D, delegate { Remove(id); }));
	}

	protected override void CardMenu(ContextMenu m)
	{
		if (Size == "S" && !Watches && First() is WorkTimer t)
		{
			One(m, t, null);
			m.Items.Add(TaskbarContextMenu.Sep());
		}
		if (Size == "S")
		{
			List<object> some = new[] { 5, 10, 15, 25, 60 }.Select(n => (object)TaskbarContextMenu.Leaf(n + " minutes", delegate { Turn(false); Begin(n * 60, n + " min"); })).ToList();
			some.Add(TaskbarContextMenu.Leaf("Another\u2026", delegate
			{
				if (TextPrompt.Show("How long and what for: \u201C10 tea\u201D", "", "New timer") is string typed && WorkWords.Counted(typed, Now) is { } n)
				{
					Turn(false);
					Begin(n.Seconds, n.Name, n.End);
				}
			}));
			m.Items.Add(TaskbarContextMenu.Sub("New timer", 0xE710, some.ToArray()));
		}
		m.Items.Add(TaskbarContextMenu.Choice("Timers", !Watches, delegate { Turn(false); }));
		m.Items.Add(TaskbarContextMenu.Choice("Stopwatch", Watches, delegate { Turn(true); }));
		if (Size == "S" && Watches && Book.Watch.At(UtcNow) > 0L)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Reset the stopwatch", 0xE72C, delegate { Do(b => b.Watch = new WorkWatch()); }));
		}
	}
}

// (a piece of a ring, for controls that are not drawn parts themselves)
internal abstract class WorkArc : WidgetPart
{
	internal static Geometry Of(Point c, double r, double share) => Arc(c, r, 0.0, share);
}

// A round button with the time that is left around it.
internal sealed class WorkDial : ButtonBase
{
	private readonly WidgetTone _tone;

	private readonly Action _click;

	private double _share;

	private int _glyph;

	private Brush? _colour;

	internal WorkDial(WidgetTone tone, string name, Action click, double side = 26.0)
	{
		(_tone, _click) = (tone, click);
		Template = WorkKey.Nothing;
		Focusable = false;
		Width = Height = side;
		Cursor = Cursors.Arrow;
		AutomationProperties.SetName(this, name);
	}

	internal void Show(double share, int glyph, Brush colour, string name)
	{
		if (Math.Abs(share - _share) >= 0.002 || glyph != _glyph || !ReferenceEquals(colour, _colour))
		{
			(_share, _glyph, _colour) = (share, glyph, colour);
			InvalidateVisual();
		}
		if (ToolTip as string != name)
		{
			ToolTip = name;
			AutomationProperties.SetName(this, name);
		}
	}

	protected override void OnClick()
	{
		base.OnClick();
		_click();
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

	protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
	{
		InvalidateVisual();
		base.OnIsPressedChanged(e);
	}

	protected override void OnRender(DrawingContext dc)
	{
		double side = Math.Min(ActualWidth, ActualHeight), wide = _tone.Mac ? 3.0 : 2.0, r = side / 2.0 - wide / 2.0;
		Point c = new Point(ActualWidth / 2.0, ActualHeight / 2.0);
		dc.DrawEllipse(IsPressed ? _tone.Lift2 : IsMouseOver ? _tone.Lift : Look.HitOnly, WidgetTone.Stroke(_tone.Track, wide), c, r, r);
		if (_share > 0.001)
		{
			dc.DrawGeometry(null, WidgetTone.Stroke(_colour ?? _tone.Sign, wide, _share < 0.999 && _tone.Mac), WorkArc.Of(c, r, _share));
		}
		FormattedText t = new FormattedText(((char)_glyph).ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(_tone.Symbols, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), side * 0.36, _tone.Ink, 1.25);
		dc.DrawText(t, new Point(c.X - t.Width / 2.0 + (_glyph == 0xE768 ? 0.5 : 0.0), c.Y - t.Height / 2.0));
	}

	protected override AutomationPeer OnCreateAutomationPeer() => new WorkPeer(this, AutomationControlType.Button, OnClick);
}
