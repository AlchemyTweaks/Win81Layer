#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// THE PIECES OF THE WORK CARDS, on top of those in WidgetParts.cs.
//
//   WorkView    what every work card does alike: it waits for the file, offers to undo the last deletion, has the entries of the row
//               under the pointer at the head of its menu. A kind writes Make (its content), Fill (what is new) and Later (when next).
//   WorkList    lines under each other that scroll with the wheel, glide to a new place and can be dragged into another order. Only
//               the lines that can be seen exist. A line is described by WorkLine; the same Sign: the same line, it is only updated.
//   WorkRow     one such line: a mark, a title, a text under it, a word at its end, and small buttons that come under the pointer.
//   WorkField   a line to write on. Its text box is made when it is clicked, not before.
//   WorkTick    a mark to tick.  WorkKey: a small button with a sign.  WorkSwitch: one of two or three words.  WorkGrip: take it here.
// All of them are drawn, without templates, so a card full of lines opens as fast as an empty one.
internal abstract class WorkView : WidgetView
{
	private Grid? _all;

	private FrameworkElement? _undo;

	protected WorkList? List;

	protected WorkBook Book => Sample ? WorkSample.Book : WorkDesk.Book;

	// (the clipboard, screen time and the converter keep nothing in the book)
	private bool Bookless => !WorkDesk.Kinds.Contains(Item.Kind);

	protected bool Ready => Sample || WorkDesk.Ready || (WorkDesk.Held && Bookless);

	private bool _held;

	protected DateTime Now => Sample ? WorkSample.Now : WorkDesk.Now;

	protected abstract FrameworkElement Make();

	protected abstract void Fill();

	protected virtual long Later(long now) => long.MaxValue;

	internal sealed override FrameworkElement Build()
	{
		(_undo, List) = (null, null);
		if (!Sample)
		{
			WorkDesk.Want();
			// (once the card stands on the desktop: what it may ring for counts from now on)
			Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, (Action)WorkClock.Look);
		}
		_all = new Grid();
		_all.Children.Add(Make());
		return _all;
	}

	internal sealed override void Refresh()
	{
		if (_all == null)
		{
			return;
		}
		if (!Ready)
		{
			if (WorkDesk.Held)
			{
				_held = true;
				Aside("Not read yet");
			}
			return;
		}
		if (_held)
		{
			_held = false;
			Aside("");
		}
		Fill();
		bool gone = !Sample && WorkDesk.JustGone(Item.Kind);
		if (gone && _undo == null)
		{
			_undo = Undo();
			_all.Children.Add(_undo);
			if (Motion.Enabled)
			{
				_undo.BeginAnimation(UIElement.OpacityProperty, Motion.Anim(0.0, 1.0, Motion.Tok.FadeIn));
			}
		}
		else if (!gone && _undo != null)
		{
			_all.Children.Remove(_undo);
			_undo = null;
		}
	}

	internal sealed override long Next(long now)
	{
		long next = Later(now);
		// (only while it can be taken back: over a covered card the button stays until the card is seen again, and is no reason to wake)
		return !Sample && _undo != null && WorkDesk.JustGone(Item.Kind) && WorkDesk.Book.Gone is WorkGone g ? Math.Min(next, now + Math.Max(50L, (long)(WorkDesk.UndoSeconds * 1000.0) - (WorkDesk.Utc.Ticks - g.When) / 10000L + 50L)) : next;
	}

	// The room the undo stands in: above the line to write on, where there is one.
	protected virtual double UndoFoot => 2.0;

	private FrameworkElement Undo()
	{
		TextBlock word = Text("Undo", Tone.Normal, Tone.Tiles ? WidgetTone.B(Tone.Body) : Tone.Accent, Strong);
		Brush back = Tone.Tiles ? Brushes.White : WidgetTone.B(WidgetTone.Mix(Tone.Body, Tone.IsDark ? Colors.White : Colors.Black, Tone.Contrast ? 0.0 : Tone.IsDark ? 0.10 : 0.05));
		FrameworkElement b = Press(Put(word, 16.0, 4.0, 16.0, 5.0), "Undo: bring back \u201C" + Short(WorkDesk.Book.Gone?.Says ?? "") + "\u201D", delegate { WorkDesk.Undo(Item.Kind); Again(); }, Tone.Mac ? 14.0 : null, back);
		Border edge = new Border { BorderBrush = Tone.Tiles ? null : Tone.Line, BorderThickness = new Thickness(Tone.Tiles ? 0.0 : 1.0), CornerRadius = new CornerRadius(Tone.Mac ? 15.0 : Tone.Tiles ? 0.0 : Tone.Inner + 1.0), Child = b };
		return Put(edge, 0.0, 0.0, 0.0, UndoFoot, VerticalAlignment.Bottom, HorizontalAlignment.Center);
	}

	protected static string Short(string s) => s.Length <= 40 ? s : s.Substring(0, 38).TrimEnd() + "\u2026";

	// ----- changes

	protected void Do(Action<WorkBook> change)
	{
		if (!Sample)
		{
			WorkDesk.Change(Item.Kind, change);
			Again();
		}
	}

	protected void Delete<T>(List<T> from, Func<T, bool> which, string says)
	{
		if (!Sample)
		{
			WorkDesk.Remove(Item.Kind, from, which, says);
			Again();
		}
	}

	// (a card that is not among those on the desktop is refreshed by nobody else)
	private void Again()
	{
		if (Owner != null && !Widgets.Windows.Contains(Owner))
		{
			Refresh();
		}
	}

	// A choice of this one card.
	protected void Keep(string key, string? value)
	{
		if (value == null)
		{
			Item.Set.Remove(key);
		}
		else
		{
			Item.Set[key] = value;
		}
		Changed?.Invoke();
	}

	// ----- the menu: first what can be done with the line under the pointer

	protected virtual void RowMenu(ContextMenu m, WorkRow row)
	{
	}

	protected virtual void CardMenu(ContextMenu m)
	{
	}

	internal sealed override void Menu(ContextMenu m)
	{
		if (Sample || !Ready)
		{
			return;
		}
		if (List?.Pointed is WorkRow row)
		{
			int before = m.Items.Count;
			RowMenu(m, row);
			if (m.Items.Count > before)
			{
				m.Items.Add(TaskbarContextMenu.Sep());
			}
		}
		CardMenu(m);
		if (WorkDesk.Book.Gone is WorkGone g && g.Kind == Item.Kind)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Bring back \u201C" + Short(g.Says) + "\u201D", 0xE7A7, delegate { WorkDesk.Undo(Item.Kind); Again(); }));
		}
	}

	// ----- pieces

	// A line: mark, title, a text under it, a word at the end.
	protected WorkRow Entry(string id, double high, FrameworkElement? mark, string title, string under = "", string end = "", double? size = null)
	{
		WorkRow r = new WorkRow(Tone, id, high);
		DockPanel d = r.Dock;
		if (mark != null)
		{
			r.Mark = mark;
			mark.VerticalAlignment = VerticalAlignment.Center;
			mark.Margin = new Thickness(mark.Margin.Left, 0.0, 8.0, 0.0);
			d.Children.Add(To(mark, Dock.Left));
		}
		r.End = Even(Text(end, Tone.Small, Tone.Ink2));
		r.End.VerticalAlignment = VerticalAlignment.Center;
		r.End.Margin = new Thickness(8.0, 0.0, 0.0, 0.0);
		r.End.Visibility = end.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		d.Children.Add(To(r.End, Dock.Right));
		r.Title = Text(title, size ?? Tone.Normal);
		StackPanel two = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { r.Title } };
		if (under.Length > 0)
		{
			r.Title.FontWeight = Strong;
			two.Children.Add(r.Under = Text(under, Tone.Small, Tone.Ink2));
		}
		r.Middle.Children.Add(two);
		d.Children.Add(r.Middle);
		AutomationProperties.SetName(r, string.Join(", ", new[] { title, under, end }.Where(x => x.Length > 0)));
		return r;
	}

	// The name of a group of lines.
	protected WorkRow Heading(string id, double high, string says)
	{
		WorkRow r = new WorkRow(Tone, id, high) { IsHitTestVisible = false };
		TextBlock t = Text(says, Tone.Small, Tone.Mac ? Tone.Sign : Tone.Ink2, FontWeights.SemiBold);
		r.Child = Put(t, 6.0, 0.0, 6.0, 3.0, VerticalAlignment.Bottom);
		AutomationProperties.SetName(r, says);
		return r;
	}

	// A word in the place of what was copied, for a moment.
	protected static void Copied(TextBlock where, Action then)
	{
		where.Text = "Copied";
		DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1100.0) };
		t.Tick += delegate
		{
			t.Stop();
			then();
		};
		t.Start();
	}

	// (while the book cannot be read the line stays as it was typed, and the file is asked for again)
	protected WorkField Field(double high, string says, int glyph, Action<string> enter, FrameworkElement? end = null) => new WorkField(this, high, says, glyph, text =>
	{
		if (Ready || Bookless)
		{
			enter(text);
		}
		else
		{
			WorkDesk.Want();
		}
	}, end);

	// The title of a line becomes a line to write on. Enter or a click elsewhere keeps it, Esc does not.
	protected void Edit(WorkRow row, string text, Action<string> kept)
	{
		if (Sample || row.Writes || row.Title == null)
		{
			return;
		}
		TextBox box = WorkField.TextLine(Tone, row.Title.FontSize, Tone.Ink, Tone.Accent);
		box.Text = text;
		box.VerticalAlignment = VerticalAlignment.Center;
		box.Margin = new Thickness(-2.0, 0.0, 0.0, 1.0);
		AutomationProperties.SetName(box, "Change " + text);
		row.Title.Visibility = Visibility.Hidden;
		if (row.Under != null)
		{
			row.Under.Visibility = Visibility.Hidden;
		}
		row.Middle.Children.Add(box);
		row.Writes = true;
		bool over = false;
		box.KeyDown += delegate(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Return)
			{
				e.Handled = true;
				Over(true);
			}
		};
		box.LostKeyboardFocus += delegate { Over(!Keyboard.IsKeyDown(Key.Escape)); };
		Owner?.StartWriting();
		box.Focus();
		box.SelectAll();

		void Over(bool keep)
		{
			if (over)
			{
				return;
			}
			over = true;
			string now = box.Text.Trim();
			row.Middle.Children.Remove(box);
			row.Title!.Visibility = Visibility.Visible;
			if (row.Under != null)
			{
				row.Under.Visibility = Visibility.Visible;
			}
			row.Writes = false;
			Owner?.EndWriting();
			if (keep && now.Length > 0 && now != text)
			{
				kept(now);
			}
		}
	}

	// A menu of its own at the pointer: the day of a task, a unit.
	protected void Ask(string title, IEnumerable<object> rows)
	{
		if (Sample || Owner == null)
		{
			return;
		}
		ContextMenu m = new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"], Placement = PlacementMode.MousePoint, PlacementTarget = Owner };
		TaskbarContextMenu.ApplyTheme(m);
		m.Items.Add(TaskbarContextMenu.Caption(title));
		foreach (object i in rows)
		{
			m.Items.Add(i);
		}
		TaskbarWindow.OpenMenu(m);
	}
}

// What a drawn control says to a screen reader, and what it does when that presses it.
internal sealed class WorkPeer(FrameworkElement of, AutomationControlType type, Action? invoke) : FrameworkElementAutomationPeer(of), IInvokeProvider
{
	protected override AutomationControlType GetAutomationControlTypeCore() => type;

	protected override string GetClassNameCore() => Owner.GetType().Name;

	public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.Invoke && invoke != null ? this : base.GetPattern(pattern);

	public void Invoke() => Owner.Dispatcher.BeginInvoke(DispatcherPriority.Input, invoke);
}

internal sealed record WorkLine(string Id, string Sign, double High, Func<WorkRow> Make, Action<WorkRow>? Update = null, string Group = "", bool Head = false);

internal sealed class WorkRow : Border
{
	internal readonly string Id;

	internal readonly double High;

	internal readonly DockPanel Dock = new DockPanel { Margin = new Thickness(6.0, 0.0, 6.0, 0.0) };

	internal readonly Grid Middle = new Grid { VerticalAlignment = VerticalAlignment.Center };

	internal FrameworkElement? Mark;

	internal TextBlock? Title, Under, End;

	internal string Sign = "";

	internal Action? Click;

	// Shown under the pointer, from the right. (The grip is added by the list.)
	internal (int Glyph, string Name, Action Act)[] Tools = Array.Empty<(int, string, Action)>();

	internal bool Moves;

	internal bool Writes;

	// Where it stands in the list, how far it still is from there, and how much of it is there when it is new.
	internal double Top;

	internal readonly Spring Glide = new Spring(0.0, 0.34, 0.88, 0.25), Seen = new Spring(1.0, 0.28, 1.0, 0.01);

	internal readonly TranslateTransform Shift = new TranslateTransform();

	internal WorkList? List;

	private readonly WidgetTone _tone;

	private StackPanel? _tools;

	private bool _over, _down, _chosen, _held;

	internal WorkRow(WidgetTone tone, string id, double high)
	{
		(_tone, Id, High) = (tone, id, high);
		Height = high;
		VerticalAlignment = VerticalAlignment.Top;
		CornerRadius = new CornerRadius(tone.Tiles ? 0.0 : Math.Min(tone.Inner, high / 2.0));
		Background = Look.HitOnly;
		BorderThickness = new Thickness(0.0);
		RenderTransform = Shift;
		Child = Dock;
	}

	internal bool Chosen
	{
		get => _chosen;
		set
		{
			_chosen = value;
			Paint();
		}
	}

	// Taken by its grip: it lies above the others.
	internal bool Held
	{
		get => _held;
		set
		{
			_held = value;
			Panel.SetZIndex(this, value ? 5 : 0);
			Paint();
		}
	}

	private void Paint()
	{
		Background = _held ? _tone.Tiles ? WidgetTone.B(WidgetTone.Mix(_tone.Body, Colors.White, 0.22)) : WidgetTone.B(WidgetTone.Mix(_tone.Body, _tone.IsDark ? Colors.White : Colors.Black, _tone.Contrast ? 0.0 : 0.10)) : _chosen ? _tone.Lift2 : _over && Click != null ? _tone.Lift : Look.HitOnly;
		Dock.Opacity = _down ? 0.62 : 1.0;
	}

	protected override void OnMouseEnter(MouseEventArgs e)
	{
		_over = true;
		ShowTools(true);
		Paint();
		if (Title != null && !Writes)
		{
			// the whole of a text that does not fit
			TextBlock whole = new TextBlock { Text = Title.Text, FontFamily = Title.FontFamily, FontSize = Title.FontSize, FontWeight = Title.FontWeight };
			whole.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
			Title.ToolTip = whole.DesiredSize.Width > Title.ActualWidth + 1.0 ? Title.Text : null;
		}
		base.OnMouseEnter(e);
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		_over = _down = false;
		if (!_held)
		{
			ShowTools(false);
		}
		Paint();
		base.OnMouseLeave(e);
	}

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		_down = Click != null && !Writes;
		Paint();
		base.OnMouseLeftButtonDown(e);
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		bool click = _down;
		_down = false;
		Paint();
		if (click)
		{
			e.Handled = true;
			Click?.Invoke();
		}
		base.OnMouseLeftButtonUp(e);
	}

	internal void ShowTools(bool on)
	{
		if (on && _tools == null && (Tools.Length > 0 || Moves))
		{
			_tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4.0, 0.0, -4.0, 0.0) };
			double side = Math.Min(22.0, High - 2.0);
			foreach ((int glyph, string name, Action act) in Tools)
			{
				_tools.Children.Add(new WorkKey(_tone, glyph, name, act, side, 11.0) { Soft = true });
			}
			if (Moves)
			{
				_tools.Children.Add(new WorkGrip(_tone, this, side));
			}
			DockPanel.SetDock(_tools, System.Windows.Controls.Dock.Right);
			Dock.Children.Insert(0, _tools);
		}
		if (_tools != null)
		{
			_tools.Visibility = on && !Writes ? Visibility.Visible : Visibility.Collapsed;
		}
	}

	protected override AutomationPeer OnCreateAutomationPeer() => new WorkPeer(this, AutomationControlType.ListItem, Click);
}

// Lines under each other. See the head of this file.
internal sealed class WorkList : Panel
{
	private readonly WidgetTone _tone;

	private readonly Dictionary<string, WorkRow> _live = new Dictionary<string, WorkRow>(StringComparer.Ordinal);

	private List<WorkLine> _lines = new List<WorkLine>();

	private double[] _tops = Array.Empty<double>();

	private double _all, _turned;

	private readonly Spring _scroll = new Spring(0.0, 0.30, 1.0, 0.3);

	private readonly Border _bar;

	private readonly TranslateTransform _at = new TranslateTransform();

	private string? _chosen;

	// A line was dropped: its id, the line it stands behind now (null: the first) and the group that one is in.
	internal Action<string, string?, string>? Moved;

	internal WorkList(WidgetTone tone)
	{
		_tone = tone;
		ClipToBounds = true;
		Background = Look.HitOnly;
		_bar = new Border { Width = 3.0, CornerRadius = new CornerRadius(tone.Tiles ? 0.0 : 1.5), Background = tone.Ink2, Opacity = 0.0, IsHitTestVisible = false, RenderTransform = _at };
		SetZIndex(_bar, 9);
		Children.Add(_bar);
		SizeChanged += delegate
		{
			Realize();
			Settle();
		};
	}

	internal int Count => _lines.Count(l => !l.Head);

	internal IReadOnlyList<WorkLine> Lines => _lines;

	internal IEnumerable<WorkRow> Live => _live.Values;

	internal WorkRow? Find(string id) => _live.GetValueOrDefault(id);

	// The line under the pointer.
	internal WorkRow? Pointed => _live.Values.FirstOrDefault(r => r.IsMouseOver && r.IsHitTestVisible);

	private double Most => Math.Max(0.0, _all - ActualHeight);

	internal void Set(IEnumerable<WorkLine> lines)
	{
		List<WorkLine> now = lines.ToList();
		bool first = _lines.Count == 0, moves = !first && Motion.Enabled && IsVisible;
		Dictionary<string, double> was = new Dictionary<string, double>(StringComparer.Ordinal);
		for (int i = 0; i < _lines.Count; i++)
		{
			was[_lines[i].Id] = _tops[i] + (_live.TryGetValue(_lines[i].Id, out WorkRow? r) ? r.Glide.Value : 0.0);
		}
		_lines = now;
		_tops = new double[now.Count];
		_all = 0.0;
		HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
		for (int i = 0; i < now.Count; i++)
		{
			_tops[i] = _all;
			_all += now[i].High;
			ids.Add(now[i].Id);
		}
		foreach (WorkRow r in _live.Values.ToArray())
		{
			if (!ids.Contains(r.Id) && !r.Writes)
			{
				Forget(r);
			}
		}
		for (int i = 0; i < now.Count; i++)
		{
			WorkLine l = now[i];
			if (_live.TryGetValue(l.Id, out WorkRow? r) && (r.Sign != l.Sign || r.High != l.High) && !r.Writes)
			{
				double at = r.Glide.Value;
				Forget(r);
				r = Make(i);
				r.Glide.Jump(at);
			}
			if (r != null)
			{
				r.Top = _tops[i];
				if (!r.Held)
				{
					r.Glide.Value = moves && was.TryGetValue(l.Id, out double before) ? before - _tops[i] : 0.0;
					r.Glide.Target = 0.0;
				}
				l.Update?.Invoke(r);
			}
		}
		_scroll.Target = Math.Clamp(_scroll.Target, 0.0, Most);
		if (!moves)
		{
			_scroll.Jump(_scroll.Target);
		}
		Realize(moves ? was : null);
		Settle();
	}

	private WorkRow Make(int i)
	{
		WorkLine l = _lines[i];
		WorkRow r = l.Make();
		(r.Sign, r.Top, r.List) = (l.Sign, _tops[i], this);
		r.Chosen = l.Id == _chosen;
		_live[l.Id] = r;
		Children.Add(r);
		return r;
	}

	private void Forget(WorkRow r)
	{
		_live.Remove(r.Id);
		Children.Remove(r);
	}

	// Makes the lines that come into sight and lets go of those far away. was: where the lines stood before; one that is not in it is new.
	private void Realize(Dictionary<string, double>? was = null)
	{
		double from = Math.Min(_scroll.Value, _scroll.Target) + 0.5, to = Math.Max(_scroll.Value, _scroll.Target) + Math.Max(ActualHeight - 12.0, 1.0);   // (a line of which only the empty upper edge would be seen is not made; before the list has a size: the first line)
		for (int i = 0; i < _lines.Count; i++)
		{
			bool there = _live.TryGetValue(_lines[i].Id, out WorkRow? r), wanted = _tops[i] + _lines[i].High >= from && _tops[i] <= to;
			if (wanted && !there)
			{
				r = Make(i);
				_lines[i].Update?.Invoke(r);
				if (was != null && !was.ContainsKey(_lines[i].Id))
				{
					r.Seen.Jump(0.0);
					r.Seen.Target = 1.0;
				}
			}
			else if (!wanted && there && r is { Writes: false, Held: false } && r.Glide.Resting)
			{
				Forget(r);
			}
		}
	}

	private void Settle()
	{
		_scroll.Target = Math.Clamp(_scroll.Target, 0.0, Most);
		if (Motion.Enabled && IsVisible)
		{
			Frames.Run(Step);
		}
		else
		{
			_scroll.Jump(_scroll.Target);
			foreach (WorkRow r in _live.Values)
			{
				r.Glide.Jump(r.Glide.Target);
				r.Seen.Jump(1.0);
			}
		}
		Place();
	}

	private bool Step(double dt)
	{
		bool more = _scroll.Step(dt);
		if (_held != null && Near() is not 0.0 and double by)
		{
			double to = Math.Clamp(_scroll.Value + by * 220.0 * dt, 0.0, Most);
			if (to != _scroll.Value)
			{
				_scroll.Jump(to);
				Follow();
				more = true;
			}
		}
		if (more)
		{
			Realize();
		}
		foreach (WorkRow r in _live.Values)
		{
			more |= r.Glide.Step(dt) | r.Seen.Step(dt);
		}
		Place();
		return more && IsVisible;
	}

	// A line that is cut by the edge fades: the list ends softly, without a mask.
	private void Place()
	{
		double high = ActualHeight;
		if (high <= 0.0)
		{
			return;
		}
		foreach (WorkRow r in _live.Values)
		{
			double y = r.Top + r.Glide.Value - _scroll.Value, seen = Math.Clamp(Math.Min(y + r.High, high) - Math.Max(y, 0.0), 0.0, r.High) / r.High;
			r.Shift.Y = r.Glide.Resting && _scroll.Resting ? Math.Round(y) : y;
			double much = (r.Held || seen > 0.96 ? 1.0 : seen * seen) * Math.Clamp(r.Seen.Value, 0.0, 1.0);
			if (r.Opacity != much)
			{
				r.Opacity = much;
			}
			r.Visibility = seen > 0.0 || r.Held ? Visibility.Visible : Visibility.Hidden;
		}
		if (Most > 0.5)
		{
			_bar.Height = Math.Max(14.0, high * high / _all);
			_at.Y = (high - _bar.Height) * Math.Clamp(_scroll.Value / Most, 0.0, 1.0);
		}
		_bar.Opacity = Most > 0.5 && IsMouseOver ? 0.45 : 0.0;
	}

	protected override Size MeasureOverride(Size room)
	{
		double w = double.IsInfinity(room.Width) ? 300.0 : room.Width;
		foreach (UIElement c in Children)
		{
			c.Measure(new Size(w, c is WorkRow r ? r.High : double.PositiveInfinity));
		}
		return new Size(w, double.IsInfinity(room.Height) ? _all : Math.Min(room.Height, _all));
	}

	protected override Size ArrangeOverride(Size size)
	{
		foreach (UIElement c in Children)
		{
			c.Arrange(c is WorkRow r ? new Rect(0.0, 0.0, size.Width, r.High) : new Rect(size.Width - 3.0, 0.0, 3.0, _bar.Height is > 0.0 ? _bar.Height : 14.0));
		}
		return size;
	}

	// ----- the wheel, and the pointer

	protected override void OnMouseWheel(MouseWheelEventArgs e)
	{
		if (Most > 0.5 && _held == null)
		{
			e.Handled = true;
			_turned -= e.Delta / 120.0 * (ActualHeight > 160.0 ? 2.0 : 1.0);
			int by = (int)Math.Truncate(_turned);
			if (by != 0)
			{
				_turned -= by;
				int at = Array.FindIndex(_tops, t => t >= _scroll.Target - 0.5);
				To(_tops[Math.Clamp((at < 0 ? _tops.Length - 1 : at) + by, 0, _tops.Length - 1)]);
			}
		}
		base.OnMouseWheel(e);
	}

	private void To(double y)
	{
		_scroll.Target = Math.Clamp(y, 0.0, Most);
		Realize();
		Settle();
	}

	internal void Show(string id)
	{
		int i = _lines.FindIndex(l => l.Id == id);
		if (i >= 0)
		{
			double y = _scroll.Target;
			To(_tops[i] < y ? _tops[i] : _tops[i] + _lines[i].High > y + ActualHeight ? _tops[i] + _lines[i].High - ActualHeight : y);
		}
	}

	protected override void OnMouseEnter(MouseEventArgs e)
	{
		Place();
		base.OnMouseEnter(e);
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		_turned = 0.0;
		Place();
		base.OnMouseLeave(e);
	}

	// ----- a line chosen with the arrow keys

	internal string? Chosen
	{
		get => _chosen;
		set
		{
			_chosen = value;
			foreach (WorkRow r in _live.Values)
			{
				if (r.Chosen != (r.Id == value))
				{
					r.Chosen = r.Id == value;
				}
			}
			if (value != null)
			{
				Show(value);
			}
		}
	}

	internal void Step(int by)
	{
		List<WorkLine> can = _lines.Where(l => !l.Head).ToList();
		if (can.Count > 0)
		{
			int at = can.FindIndex(l => l.Id == _chosen);
			int to = at < 0 ? by > 0 ? 0 : can.Count - 1 : at + by;
			Chosen = to < 0 || to >= can.Count ? null : can[to].Id;
		}
	}

	// ----- another order

	private WorkRow? _held;

	private double _grab;

	private int _slot;

	internal bool Dragging => _held != null;

	internal void Take(WorkRow row)
	{
		_held = row;
		row.Held = true;
		_grab = Mouse.GetPosition(this).Y - (row.Top + row.Glide.Value - _scroll.Value);
		_slot = _lines.Where(l => l.Id != row.Id).TakeWhile((l, i) => _lines[i].Id != row.Id).Count();
		Follow();
	}

	private double Near()
	{
		double y = Mouse.GetPosition(this).Y;
		return y < 10.0 ? -1.0 : y > ActualHeight - 10.0 ? 1.0 : 0.0;
	}

	internal void Follow() => Follow(Mouse.GetPosition(this).Y);

	internal void Follow(double y)
	{
		if (_held == null)
		{
			return;
		}
		double at = Math.Clamp(y - _grab + _scroll.Value, -6.0, Math.Max(0.0, _all - _held.High) + 6.0), middle = at + _held.High / 2.0, top = 0.0;
		_held.Glide.Jump(at - _held.Top);
		List<WorkLine> others = _lines.Where(l => l.Id != _held.Id).ToList();
		int slot = 0;
		foreach (WorkLine l in others)
		{
			if (middle > top + l.High / 2.0)
			{
				slot++;
			}
			top += l.High;
		}
		_slot = Math.Max(slot, others.Count > 0 && others[0].Head ? 1 : 0);   // (nothing stands above the name of the first group)
		top = 0.0;
		for (int i = 0; i < others.Count; i++)
		{
			if (i == _slot)
			{
				top += _held.High;
			}
			if (_live.TryGetValue(others[i].Id, out WorkRow? r))
			{
				r.Glide.Target = top - r.Top;
			}
			top += others[i].High;
		}
		Settle();
	}

	internal void Drop(bool keep)
	{
		if (_held == null)
		{
			return;
		}
		WorkRow row = _held;
		_held = null;
		row.Held = false;
		row.ShowTools(row.IsMouseOver);
		List<WorkLine> others = _lines.Where(l => l.Id != row.Id).ToList();
		string? behind = _slot > 0 ? others[_slot - 1].Id : null;
		if (keep)
		{
			Moved?.Invoke(row.Id, behind, _slot > 0 ? others[_slot - 1].Group : others.Count > 0 ? others[0].Group : "");
		}
		foreach (WorkRow r in _live.Values)
		{
			r.Glide.Target = 0.0;
		}
		Settle();
	}

	protected override AutomationPeer OnCreateAutomationPeer() => new WorkPeer(this, AutomationControlType.List, null);
}

// A small button with a sign. Soft: quiet until the pointer is on it.
internal sealed class WorkKey : ButtonBase
{
	private readonly WidgetTone _tone;

	private readonly Action _click;

	private readonly double _size;

	private int _glyph;

	private FormattedText? _sign;

	internal bool Soft;

	// A plate behind it: for the one or two buttons a card is there for.
	internal bool Plate;

	internal Brush? Ink;

	internal static readonly ControlTemplate Nothing = new ControlTemplate(typeof(Control));

	internal WorkKey(WidgetTone tone, int glyph, string name, Action click, double side = 24.0, double size = 12.0)
	{
		(_tone, _glyph, _click, _size) = (tone, glyph, click, size);
		Template = Nothing;
		Focusable = false;
		Width = Height = side;
		VerticalAlignment = VerticalAlignment.Center;
		Cursor = Cursors.Arrow;
		Called(name);
	}

	internal void Called(string name)
	{
		if (ToolTip as string != name)
		{
			ToolTip = name;
			AutomationProperties.SetName(this, name);
		}
	}

	internal int Glyph
	{
		get => _glyph;
		set
		{
			if (_glyph != value)
			{
				(_glyph, _sign) = (value, null);
				InvalidateVisual();
			}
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
		double w = ActualWidth, h = ActualHeight, r = _tone.Tiles ? 0.0 : _tone.Mac ? Math.Min(w, h) / 2.0 : _tone.Inner;
		Rect all = new Rect(0.0, 0.0, w, h);
		if (Plate && _tone.Tiles)
		{
			dc.DrawEllipse(IsMouseOver ? _tone.Lift2 : Look.HitOnly, WidgetTone.Stroke(_tone.Ink, 1.5), new Point(w / 2.0, h / 2.0), w / 2.0 - 1.0, h / 2.0 - 1.0);
		}
		else
		{
			dc.DrawRoundedRectangle(IsMouseOver ? _tone.Lift2 : Plate ? _tone.Lift : Look.HitOnly, Plate && (_tone.Seven || _tone.Contrast) ? WidgetTone.Stroke(_tone.Line, 1.0) : null, all, r, r);
		}
		Brush ink = Ink ?? (Soft && !IsMouseOver ? _tone.Ink2 : _tone.Ink);
		_sign ??= new FormattedText(((char)_glyph).ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(_tone.Symbols, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), _size, ink, 1.25);
		_sign.SetForegroundBrush(ink);
		if (IsPressed)
		{
			dc.PushOpacity(0.55);
		}
		dc.DrawText(_sign, new Point((w - _sign.Width) / 2.0, (h - _sign.Height) / 2.0));
		if (IsPressed)
		{
			dc.Pop();
		}
	}

	protected override AutomationPeer OnCreateAutomationPeer() => new WorkPeer(this, AutomationControlType.Button, OnClick);
}

// Dots to take a line by.
internal sealed class WorkGrip : Thumb
{
	private readonly WidgetTone _tone;

	internal WorkGrip(WidgetTone tone, WorkRow row, double side)
	{
		_tone = tone;
		Template = WorkKey.Nothing;
		Focusable = false;
		Width = 18.0;
		Height = side;
		Cursor = Cursors.SizeNS;
		ToolTip = "Drag to another place";
		AutomationProperties.SetName(this, "Drag to another place");
		DragStarted += delegate { row.List?.Take(row); };
		DragDelta += delegate { row.List?.Follow(); };
		DragCompleted += delegate(object sender, DragCompletedEventArgs e) { row.List?.Drop(!e.Canceled); };
	}

	protected override void OnRender(DrawingContext dc)
	{
		dc.DrawRectangle(Look.HitOnly, null, new Rect(RenderSize));
		for (int i = 0; i < 6; i++)
		{
			dc.DrawEllipse(_tone.Ink2, null, new Point(ActualWidth / 2.0 - 2.5 + i % 2 * 5.0, ActualHeight / 2.0 - 5.0 + i / 2 * 5.0), 1.1, 1.1);
		}
	}
}

// A mark to tick: round on a Mac, a small box elsewhere. It fills from its middle, and the hook is drawn into it.
internal sealed class WorkTick : ToggleButton
{
	private readonly WidgetTone _tone;

	private readonly Action<bool> _click;

	private readonly double _mark;

	private readonly Spring _full;

	private readonly string _name;

	private Brush? _ring;

	// A day of a habit has a small letter in it while it is open.
	internal string Letter = "";

	internal Brush? Fill;

	// Made smaller and quieter: days that are over.
	internal bool Quiet;

	internal WorkTick(WidgetTone tone, bool on, string name, Action<bool> click, double side = 22.0, double mark = 17.0)
	{
		(_tone, _click, _mark, _name) = (tone, click, mark, name);
		_full = new Spring(on ? 1.0 : 0.0, 0.30, 0.72, 0.01);
		Template = WorkKey.Nothing;
		Focusable = false;
		Width = Height = side;
		Cursor = Cursors.Arrow;
		IsChecked = on;
		AutomationProperties.SetName(this, name);
	}

	// The colour of the empty mark: a task that is late.
	internal Brush? Ring
	{
		get => _ring;
		set
		{
			if (!ReferenceEquals(_ring, value))
			{
				_ring = value;
				InvalidateVisual();
			}
		}
	}

	internal void Set(bool on)
	{
		if (IsChecked != on)
		{
			IsChecked = on;
		}
	}

	protected override void OnClick()
	{
		base.OnClick();   // (it turns itself over)
		_click(IsChecked == true);
	}

	protected override void OnChecked(RoutedEventArgs e)
	{
		base.OnChecked(e);
		Go(1.0);
	}

	protected override void OnUnchecked(RoutedEventArgs e)
	{
		base.OnUnchecked(e);
		Go(0.0);
	}

	private void Go(double to)
	{
		if (_full == null)
		{
			return;   // (while it is made)
		}
		_full.Target = to;
		if (Motion.Enabled && IsVisible)
		{
			Frames.Run(Step);
		}
		else
		{
			_full.Jump(to);
		}
		InvalidateVisual();
	}

	private bool Step(double dt)
	{
		bool more = _full.Step(dt);
		InvalidateVisual();
		return more;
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
		double w = ActualWidth, h = ActualHeight, d = Math.Min(_mark, Math.Min(w, h)) * (IsPressed ? 0.90 : 1.0), full = Math.Clamp(_full.Value, 0.0, 1.15);
		dc.DrawRectangle(Look.HitOnly, null, new Rect(0.0, 0.0, w, h));
		Rect b = new Rect((w - d) / 2.0, (h - d) / 2.0, d, d);
		double r = _tone.Mac ? d / 2.0 : _tone.Eleven ? 4.0 : _tone.Seven ? 2.5 : 0.0, wide = _tone.Tiles ? 2.0 : 1.5;
		if (full < 1.0)
		{
			Rect line = Rect.Inflate(b, -wide / 2.0, -wide / 2.0);
			if (Quiet && _ring == null)
			{
				dc.DrawRoundedRectangle(IsMouseOver ? _tone.Lift2 : _tone.Lift, null, b, r, r);
			}
			else
			{
				dc.DrawRoundedRectangle(IsMouseOver ? _tone.Lift2 : null, WidgetTone.Stroke(_ring ?? (_tone.Tiles ? _tone.Ink : _tone.Ink2), wide), line, Math.Max(0.0, r - wide / 2.0), Math.Max(0.0, r - wide / 2.0));
			}
			if (Letter.Length > 0)
			{
				FormattedText t = new FormattedText(Letter, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(_tone.Words, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Math.Min(11.0, d * 0.5), _tone.Ink2, 1.25);
				dc.DrawText(t, new Point((w - t.Width) / 2.0, (h - t.Height) / 2.0 - 0.5));
			}
		}
		if (full > 0.0)
		{
			double s = 0.35 + 0.65 * full, half = d * s / 2.0;
			dc.PushOpacity(Math.Min(1.0, full * 1.6));
			dc.DrawRoundedRectangle(Fill ?? _tone.Sign, null, new Rect(w / 2.0 - half, h / 2.0 - half, 2.0 * half, 2.0 * half), r * s, r * s);
			Point a = new Point(b.X + d * 0.27, b.Y + d * 0.53), m = new Point(b.X + d * 0.43, b.Y + d * 0.68), z = new Point(b.X + d * 0.73, b.Y + d * 0.34);
			Pen pen = WidgetTone.Stroke(_tone.OnSign, Math.Max(1.5, d * 0.11), round: true);
			double go = Math.Clamp(full * 1.5 - 0.5, 0.0, 1.0);
			if (go > 0.0)
			{
				dc.DrawLine(pen, a, a + (m - a) * Math.Min(1.0, go / 0.35));
			}
			if (go > 0.35)
			{
				dc.DrawLine(pen, m, m + (z - m) * ((go - 0.35) / 0.65));
			}
			dc.Pop();
		}
	}
}

// One of two or three words; the plate behind the chosen one slides.
internal sealed class WorkSwitch : ButtonBase
{
	private readonly WidgetTone _tone;

	private readonly string[] _words;

	private readonly Action<int> _picked;

	private readonly Spring _at;

	private double[] _from = Array.Empty<double>();

	internal int Chosen { get; private set; }

	internal WorkSwitch(WidgetTone tone, string name, string[] words, int chosen, Action<int> picked, double high = 26.0)
	{
		(_tone, _words, _picked, Chosen) = (tone, words, picked, chosen);
		_at = new Spring(chosen, 0.30, 0.86, 0.004);
		Template = WorkKey.Nothing;
		Focusable = false;
		Height = high;
		VerticalAlignment = VerticalAlignment.Center;
		Cursor = Cursors.Arrow;
		AutomationProperties.SetName(this, name + ": " + words[chosen]);
		ToolTip = name;
	}

	private FormattedText Word(int i) => new FormattedText(_words[i], CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(_tone.Words, FontStyles.Normal, i == Chosen && !_tone.Tiles ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), _tone.Mac ? 12.0 : 12.0, i == Chosen ? _tone.Ink : _tone.Ink2, 1.25);

	protected override Size MeasureOverride(Size room)
	{
		_from = new double[_words.Length + 1];
		for (int i = 0; i < _words.Length; i++)
		{
			FormattedText t = new FormattedText(_words[i], CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(_tone.Words, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 12.0, _tone.Ink, 1.25);
			_from[i + 1] = _from[i] + Math.Ceiling(t.Width) + 18.0;
		}
		return new Size(_from[^1], Height);
	}

	internal void Set(int i)
	{
		if (i == Chosen)
		{
			return;
		}
		Chosen = i;
		_at.Target = i;
		AutomationProperties.SetName(this, (ToolTip as string) + ": " + _words[i]);
		if (Motion.Enabled && IsVisible)
		{
			Frames.Run(Step);
		}
		else
		{
			_at.Jump(i);
		}
		InvalidateVisual();
	}

	private bool Step(double dt)
	{
		bool more = _at.Step(dt);
		InvalidateVisual();
		return more;
	}

	protected override void OnClick()
	{
		base.OnClick();
		double x = Mouse.GetPosition(this).X;
		int i = Enumerable.Range(0, _words.Length).LastOrDefault(k => _from[k] <= x);
		Pick(i);
	}

	internal void Pick(int i)
	{
		if (i != Chosen)
		{
			Set(i);
			_picked(i);
		}
	}

	protected override void OnRender(DrawingContext dc)
	{
		double h = ActualHeight, r = _tone.Mac ? h / 2.0 : _tone.Tiles ? 0.0 : _tone.Inner;
		Rect all = new Rect(0.0, 0.0, _from[^1], h);
		bool plate = _tone.Mac || _tone.Seven || _tone.Contrast;
		dc.DrawRoundedRectangle(_tone.Mac ? _tone.Lift : Look.HitOnly, _tone.Seven || _tone.Contrast ? WidgetTone.Stroke(_tone.Line, 1.0) : null, all, r, r);
		double at = Math.Clamp(_at.Value, 0.0, _words.Length - 1);
		int low = (int)Math.Floor(at), high = Math.Min(_words.Length - 1, low + 1);
		double t = at - low, left = _from[low] + (_from[high] - _from[low]) * t, wide = _from[low + 1] - _from[low] + (_from[high + 1] - _from[high] - (_from[low + 1] - _from[low])) * t;
		if (plate)
		{
			dc.DrawRoundedRectangle(_tone.Lift2, null, Rect.Inflate(new Rect(left, 0.0, wide, h), -2.0, -2.0), Math.Max(0.0, r - 2.0), Math.Max(0.0, r - 2.0));
		}
		else
		{
			// (the two flat styles mark the word with a line under it)
			dc.DrawRoundedRectangle(_tone.Tiles ? _tone.Ink : _tone.Accent, null, new Rect(left + 9.0, h - 3.0, wide - 18.0, 2.0), 1.0, 1.0);
		}
		for (int i = 0; i < _words.Length; i++)
		{
			FormattedText w = Word(i);
			dc.DrawText(w, new Point(_from[i] + (_from[i + 1] - _from[i] - w.Width) / 2.0, (h - w.Height) / 2.0 - 0.5));
		}
	}

	protected override AutomationPeer OnCreateAutomationPeer() => new WorkPeer(this, AutomationControlType.Button, delegate { Pick((Chosen + 1) % _words.Length); });
}

// A line to write on, as the style has it: a pill on a Mac, paper on a tile of 8.1, a line at its foot in Windows 11. A click makes the
// text box and gives the card the keyboard; Enter hands the text over and the line is ready for the next; Esc gives the keys back.
internal sealed class WorkField : Border
{
	private readonly WidgetView _view;

	private readonly WidgetTone _tone;

	private readonly Grid _in = new Grid();

	private readonly TextBlock _hint;

	private readonly Action<string> _enter;

	private readonly Brush _ink, _edge;

	private readonly System.Windows.Shapes.Rectangle? _foot;

	private readonly double _size;

	internal TextBox? Box;

	internal Action<string>? Typed;

	// Keys the card wants first; true: taken.
	internal Func<Key, ModifierKeys, bool>? Keys;

	private static readonly Brush PaperInk = WidgetTone.B(WidgetTone.Hex(0x1A1A1A)), PaperInk2 = WidgetTone.B(WidgetTone.Hex(0x5E5E5E));

	internal WorkField(WidgetView view, double high, string says, int glyph, Action<string> enter, FrameworkElement? end, double? size = null, bool whole = false)
	{
		WidgetTone t = _tone = view.Tone;
		(_view, _enter) = (view, enter);
		bool paper = t.Tiles && !t.Contrast && !whole;
		_ink = paper ? PaperInk : t.Ink;
		_size = size ?? t.Normal;
		double round = t.Contrast || t.Tiles ? 0.0 : whole ? WidgetCard.RadiusFor(t, high) : t.Mac ? high / 2.0 : t.Inner;
		_edge = whole || paper || t.Mac && !t.Contrast ? Brushes.Transparent : t.Line;   // (whole: it is the whole card, which has its own body)
		Height = high;
		CornerRadius = new CornerRadius(round);
		Background = whole ? Look.HitOnly : paper ? Brushes.White : t.Lift;
		BorderThickness = new Thickness(1.0);
		BorderBrush = _edge;
		Cursor = Cursors.IBeam;
		Child = _in;
		_in.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(glyph == 0 ? t.Mac ? 12.0 : 8.0 : Math.Round(high * 0.92)) });
		_in.ColumnDefinitions.Add(new ColumnDefinition());
		_in.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		if (glyph != 0)
		{
			_in.Children.Add(new TextBlock { Text = ((char)glyph).ToString(), FontFamily = t.Symbols, FontSize = 12.0, Foreground = paper ? PaperInk2 : t.Ink2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
		}
		_hint = new TextBlock { Text = says, FontFamily = t.Words, FontSize = _size, Foreground = paper ? PaperInk2 : t.Ink2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0.0, 0.0, 6.0, 1.0), TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false };
		Grid.SetColumn(_hint, 1);
		_in.Children.Add(_hint);
		if (end != null)
		{
			end.VerticalAlignment = VerticalAlignment.Center;
			Grid.SetColumn(end, 2);
			_in.Children.Add(end);
		}
		if (t.Eleven)
		{
			_foot = new System.Windows.Shapes.Rectangle { Height = 2.0, Fill = t.Accent, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(2.0, 0.0, 2.0, 0.0), Opacity = 0.0, IsHitTestVisible = false };
			Grid.SetColumnSpan(_foot, 3);
			_in.Children.Add(_foot);
		}
		AutomationProperties.SetName(this, says);
	}

	internal string Hint
	{
		get => _hint.Text;
		set => _hint.Text = value;
	}

	// A card in the gallery: as if this had been written.
	internal void Pretend(string text) => (_hint.Text, _hint.Foreground) = (text, _ink);

	internal string Text
	{
		get => Box?.Text ?? "";
		set
		{
			if (Box == null)
			{
				Make();
			}
			Box!.Text = value;
		}
	}

	internal static TextBox TextLine(WidgetTone t, double size, Brush ink, Brush chosen)
	{
		FrameworkElementFactory inner = new FrameworkElementFactory(typeof(ScrollViewer)) { Name = "PART_ContentHost" };
		return new TextBox
		{
			Template = new ControlTemplate(typeof(TextBox)) { VisualTree = inner },
			Background = Look.HitOnly,
			BorderThickness = default,
			Foreground = ink,
			CaretBrush = ink,
			SelectionBrush = chosen,
			FontFamily = t.Words,
			FontSize = size,
			ContextMenu = null,
			MaxLength = 500
		};
	}

	private void Make()
	{
		TextBox box = Box = TextLine(_tone, _size, _ink, ReferenceEquals(_ink, PaperInk) ? PaperInk2 : _tone.Accent);
		box.VerticalAlignment = VerticalAlignment.Center;
		box.Margin = new Thickness(-2.0, 0.0, 4.0, 1.0);
		AutomationProperties.SetName(box, _hint.Text);
		Grid.SetColumn(box, 1);
		_in.Children.Add(box);
		box.TextChanged += delegate
		{
			_hint.Visibility = box.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
			Typed?.Invoke(box.Text);
		};
		box.GotKeyboardFocus += delegate { Lit(true); };
		box.LostKeyboardFocus += delegate { Lit(false); };
		box.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
		{
			if (Keys?.Invoke(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers) == true)
			{
				e.Handled = true;
			}
			else if (e.Key == Key.Return)
			{
				e.Handled = true;
				Enter();
			}
		};
	}

	internal void Enter()
	{
		string text = Box?.Text.Trim() ?? "";
		if (text.Length > 0)
		{
			_enter(text);
		}
	}

	private void Lit(bool on)
	{
		if (_foot != null)
		{
			_foot.Opacity = on ? 1.0 : 0.0;
		}
		else
		{
			BorderBrush = on ? _tone.Tiles ? _tone.Ink : _tone.Accent : _edge;
		}
	}

	internal void Write()
	{
		if (_view.Sample)
		{
			return;
		}
		if (Box == null)
		{
			Make();
		}
		_view.Owner?.StartWriting();
		Box!.Focus();
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		if (!e.Handled)
		{
			e.Handled = true;
			Write();
		}
		base.OnMouseLeftButtonUp(e);
	}

	protected override AutomationPeer OnCreateAutomationPeer() => new WorkPeer(this, AutomationControlType.Edit, Write);
}
