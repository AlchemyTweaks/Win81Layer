#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// One line of the list: the head of a place, or something that starts there.
internal sealed class AutoRow
{
	internal AutoPlace Place = null!;

	internal AutoItem? Item;      // null: the head

	internal int Count;

	internal string Note = "";    // head: what is said at its right end

	internal bool Shut;

	internal string Key => Item?.Key ?? "." + Place.Where;
}

// What a row shows besides its name.
internal readonly record struct AutoSeen(string Line, bool Bad, string Who, string State, string Day, string Cost, ImageSource? Icon);

// The list. Every row that is on the screen is a drawing of its own that is only moved when the list is scrolled; the knob of a switch
// is one more in it. Nothing is drawn while nothing changes.
internal sealed class AutoList : Grid
{
	internal const double RowHigh = 44.0, HeadHigh = 38.0, Side = 12.0;

	private static readonly Typeface Face = new Typeface(ActivityWindow.Ui, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Bold = new Typeface(ActivityWindow.Semi, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Sign = new Typeface(ActivityWindow.Glyphs, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

	private readonly HubPalette _pal;

	private readonly StyleKind _kind;

	private readonly Board _board;

	private readonly ScrollBar _bar;

	private bool _setting;

	internal Func<AutoItem, AutoSeen> See = _ => default;

	internal Action<AutoItem>? Toggled;

	internal Action<AutoPlace>? Folded;

	internal Action? Chosen, Opened;

	internal Func<ContextMenu?>? Menu;

	internal bool Costs;          // whether there is a column for it

	internal AutoList(HubPalette pal)
	{
		_pal = pal;
		_kind = ShellStyle.Now;
		ClipToBounds = true;
		_board = new Board(this);
		_bar = Sheet.Bar(true);
		_bar.SmallChange = RowHigh;
		_bar.ValueChanged += delegate { if (!_setting) { _board.To(_bar.Value, glide: false); } };
		Children.Add(_board);
		Children.Add(_bar);
	}

	internal AutoItem? Selected => _board.Now?.Item;

	internal AutoRow? Now => _board.Now;

	internal bool HasKeys => _board.IsKeyboardFocused;

	internal new void Focus() => _board.Focus();

	internal void Set(List<AutoRow> rows, bool glide) => _board.Set(rows, glide);

	// Something about the rows is known now that was not before: the ones on the screen are drawn again if they look different.
	internal void Refresh() => _board.Again();

	internal void Select(string? key, bool show) => _board.Select(key, show);

	internal void End() => _board.End();

	private void Bar(double top, double most, double view)
	{
		_setting = true;
		double least = Math.Min(0.5, 32.0 / Math.Max(1.0, view));   // (however long the list is, the thumb can be taken hold of)
		_bar.Maximum = most;
		_bar.ViewportSize = Math.Max(view, most * least / (1.0 - least));
		_bar.LargeChange = Math.Max(RowHigh, view - RowHigh);
		_bar.Value = top;
		_bar.Visibility = most > 0.5 ? Visibility.Visible : Visibility.Collapsed;
		_setting = false;
	}

	// ---- where things stand

	private double SwitchWide => _kind == StyleKind.Mac ? 36.0 : _kind == StyleKind.Windows7 ? 16.0 : 40.0;

	private double Icon => Side + SwitchWide + 14.0;

	private double Text => Icon + 20.0 + 12.0;

	// ---- tests

	internal double QaTop => _board.Top;

	internal int QaDrawn => _board.Drawn;

	internal int QaVisuals => _board.Visuals;

	internal List<AutoRow> QaRows => _board.Rows;

	internal double QaPlace(string key) => _board.PlaceOf(key);

	internal void QaKey(Key k) => _board.Press(k);

	internal void QaPoint(string? key) => _board.QaPoint(key);

	internal void QaScroll(double to) => _board.To(to, glide: false);

	internal double QaMost => _board.Most;

	internal (string? Key, bool Switch) QaUnder(double x, double y) => _board.Under(new Point(x, y));

	// A row, or the knob in it.
	private sealed class Pic : DrawingVisual
	{
		internal AutoRow? Row;

		internal double From = double.NaN, Width;

		internal string Looks = "";       // what it was drawn from

		internal DrawingVisual? Knob;

		internal Spring? Slide;

		internal readonly Dictionary<string, (string Text, double Room, Brush Ink, OneLine Line)> Words = new Dictionary<string, (string, double, Brush, OneLine)>();

		internal Pic() => RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
	}

	private sealed class Board : FrameworkElement
	{
		private readonly AutoList _l;

		private readonly VisualCollection _all;

		private readonly ContainerVisual _rows = new ContainerVisual();

		private readonly Pic _stick = new Pic();

		private readonly DrawingVisual _edge = new DrawingVisual();   // the fine line below it

		private double _edged;

		private readonly Dictionary<string, Pic> _shown = new Dictionary<string, Pic>();

		internal List<AutoRow> Rows = new List<AutoRow>();

		private double[] _tops = { 0.0 };

		private Dictionary<string, int> _at = new Dictionary<string, int>();

		private string? _now, _over, _pressed;

		private bool _overSwitch, _keys;

		private readonly Spring _scroll = new Spring(0.0, 0.16, 1.0, 0.3), _move = new Spring(0.0, 0.3, 1.0, 0.004);

		private readonly Func<double, bool> _step;

		private double _dpi = 1.0;

		internal int Drawn;

		internal int Visuals => _shown.Count;

		internal double Top => _scroll.Value;

		internal double Most => Math.Max(0.0, _tops[^1] + 8.0 - ActualHeight);

		internal AutoRow? Now => _now != null && _at.TryGetValue(_now, out int i) ? Rows[i] : null;

		internal Board(AutoList l)
		{
			_l = l;
			_step = Step;
			Focusable = true;
			FocusVisualStyle = null;
			ClipToBounds = true;
			_all = new VisualCollection(this) { _rows, _stick, _edge };
			ToolTip = "";
			ToolTipService.SetInitialShowDelay(this, 500);
			ToolTipService.SetShowDuration(this, 30000);
			ToolTipOpening += Tip;
			SizeChanged += delegate { Clamp(); Place(); };
			Unloaded += delegate { Frames.Stop(_step); };
			AutomationProperties.SetName(this, "What starts by itself");
		}

		internal void End()
		{
			Frames.Stop(_step);
			_rows.Children.Clear();
			_shown.Clear();
			Rows = new List<AutoRow>();
			_tops = new[] { 0.0 };
			_at.Clear();
		}

		protected override int VisualChildrenCount => _all.Count;

		protected override Visual GetVisualChild(int index) => _all[index];

		protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

		protected override Size MeasureOverride(Size room) => default;

		protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
		{
			base.OnDpiChanged(oldDpi, newDpi);
			foreach (Pic p in _shown.Values.Append(_stick))
			{
				p.Words.Clear();
				p.Looks = "";
			}
			Place();
		}

		// ---- the rows

		private bool Moves => IsLoaded && Motion.AllowScale;

		internal void Set(List<AutoRow> rows, bool glide)
		{
			// What the user points at, or else what he chose, or else what stands at the top, stays where it is on the screen.
			string? held = null;
			double at = 0.0;
			foreach (string? k in new[] { IsMouseOver ? _over : null, _now, _scroll.Value > 0.5 && RowAt(HeadHigh) is int r && r >= 0 ? Rows[r].Key : null })
			{
				if (k != null && _at.TryGetValue(k, out int had) && _tops[had] - _scroll.Value is double y && y > -RowHigh && y < ActualHeight && rows.Exists(x => x.Key == k))
				{
					(held, at) = (k, y);
					break;
				}
			}
			foreach ((string key, Pic p) in _shown)
			{
				p.From = p.Offset.Y;
			}
			Rows = rows;
			_tops = new double[rows.Count + 1];
			_at = new Dictionary<string, int>(rows.Count);
			for (int i = 0; i < rows.Count; i++)
			{
				_at[rows[i].Key] = i;
				_tops[i + 1] = _tops[i] + (rows[i].Item == null ? HeadHigh : RowHigh);
			}
			if (_now != null && !_at.ContainsKey(_now))
			{
				_now = null;
				_l.Chosen?.Invoke();
			}
			if (held != null)
			{
				double to = Math.Clamp(_tops[_at[held]] - at, 0.0, Most), by = to - _scroll.Value;
				(_scroll.Value, _scroll.Target) = (to, Math.Clamp(_scroll.Target + by, 0.0, Most));
			}
			Clamp();
			if (glide && Moves)
			{
				_move.Jump(1.0);
				_move.Target = 0.0;
				Frames.Run(_step);
			}
			else
			{
				_move.Jump(0.0);
			}
			Place();
		}

		private void Clamp()
		{
			_scroll.Target = Math.Clamp(_scroll.Target, 0.0, Most);
			_scroll.Value = Math.Clamp(_scroll.Value, 0.0, Most);
			_l.Bar(_scroll.Value, Most, ActualHeight);
		}

		private int RowAt(double y)
		{
			y += _scroll.Value;
			if (y < 0.0 || y >= _tops[^1])
			{
				return -1;
			}
			int i = Array.BinarySearch(_tops, y);
			return i >= 0 ? i : ~i - 1;
		}

		private double Whole(double v) => Math.Round(v * _dpi) / _dpi;

		// Puts a drawing in every place that is on the screen; what has one already is only moved.
		internal void Place()
		{
			double w = ActualWidth, h = ActualHeight;
			if (w < 40.0 || h < 10.0)
			{
				return;
			}
			_dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
			int first = Math.Max(0, RowAt(0.0));
			HashSet<string> keep = new HashSet<string>();
			double part = _move.Value;
			for (int i = first; i < Rows.Count; i++)
			{
				double y = _tops[i] - _scroll.Value;
				if (y >= h)
				{
					break;
				}
				AutoRow r = Rows[i];
				string key = r.Key;
				keep.Add(key);
				if (!_shown.TryGetValue(key, out Pic? p))
				{
					_shown[key] = p = new Pic();
					_rows.Children.Add(p);
				}
				Draw(p, r, w);
				p.Offset = new Vector(0.0, Whole(part > 0.0 && !double.IsNaN(p.From) ? y + (p.From - y) * part : y));
				p.Opacity = part > 0.0 && double.IsNaN(p.From) ? 1.0 - part : 1.0;
			}
			foreach (string gone in _shown.Keys.Where(k => !keep.Contains(k)).ToList())
			{
				_rows.Children.Remove(_shown[gone]);
				_shown.Remove(gone);
			}
			// The head of the place one is in stays at the top, and the next one pushes it out.
			int head = first;
			while (head > 0 && Rows[head].Item != null)
			{
				head--;
			}
			bool sticks = Rows.Count > 0 && _scroll.Value > 0.5 && Rows[head].Item == null;
			double push = 0.0;
			if (sticks)
			{
				int next = head + 1;
				while (next < Rows.Count && Rows[next].Item != null)
				{
					next++;
				}
				push = next < Rows.Count ? Math.Min(0.0, _tops[next] - _scroll.Value - HeadHigh) : 0.0;
				Draw(_stick, Rows[head], w);
				_stick.Offset = new Vector(0.0, Whole(push));
			}
			if (_edged != (sticks ? w : 0.0))
			{
				_edged = sticks ? w : 0.0;
				using DrawingContext dc = _edge.RenderOpen();
				if (sticks)
				{
					dc.DrawRectangle(_l._pal.Separator, null, new Rect(0.0, HeadHigh - 1.0 / _dpi, Math.Max(0.0, w - 12.0), 1.0 / _dpi));
				}
			}
			_edge.Offset = _stick.Offset;
			_stick.Opacity = sticks ? 1.0 : 0.0;
			_rows.Clip = sticks ? new RectangleGeometry(new Rect(0.0, HeadHigh + Whole(push), w, h)) : null;
		}

		internal void Again()
		{
			Place();
			_l.Bar(_scroll.Value, Most, ActualHeight);
		}

		private bool Step(double dt)
		{
			bool more = _scroll.Step(dt);
			more |= _move.Step(dt);
			bool placed = more || _scroll.Value != _was || _move.Value != _moved;
			(_was, _moved) = (_scroll.Value, _move.Value);
			if (placed)
			{
				Place();
				_l.Bar(_scroll.Value, Most, ActualHeight);
			}
			foreach (Pic p in _shown.Values)
			{
				if (p.Slide is { Resting: false } s)
				{
					more |= s.Step(dt);
					p.Knob!.Offset = new Vector(s.Value, 0.0);
				}
			}
			return more;
		}

		private double _was, _moved;

		internal void To(double top, bool glide)
		{
			_scroll.Target = Math.Clamp(top, 0.0, Most);
			if (glide && Moves)
			{
				Frames.Run(_step);
				return;
			}
			_scroll.Jump(_scroll.Target);
			Place();
			_l.Bar(_scroll.Value, Most, ActualHeight);
		}

		// ---- drawing

		private OneLine Words(Pic p, string slot, string text, Typeface face, double size, Brush ink, double room)
		{
			if (!p.Words.TryGetValue(slot, out (string Text, double Room, Brush Ink, OneLine Line) had) || had.Text != text || had.Room != room || had.Ink != ink)
			{
				had = (text, room, ink, new OneLine(text.Length > 400 ? text.Substring(0, 400) : text, face, size, ink, _dpi, room));
				p.Words[slot] = had;
			}
			return had.Line;
		}

		private void Draw(Pic p, AutoRow r, double w)
		{
			AutoItem? i = r.Item;
			bool chosen = r.Key == _now, over = r.Key == _over, ring = chosen && _keys && IsKeyboardFocused;
			AutoSeen seen = i == null ? default : _l.See(i);
			string looks = i == null ? string.Join("|", r.Count, r.Note, r.Shut, over, chosen, ring) : string.Join("|", i.Name, seen.Line, seen.Bad, seen.Who, seen.State, seen.Day, seen.Cost, seen.Icon?.GetHashCode() ?? 0, i.On, i.Locked != null, over, chosen, ring, over && _overSwitch, r.Key == _pressed, _l.Costs);
			if (p.Looks == looks && p.Width == w && p.Row?.Key == r.Key)
			{
				p.Row = r;
				return;
			}
			bool same = p.Row?.Key == r.Key;
			(p.Looks, p.Width, p.Row) = (looks, w, r);
			Drawn++;
			HubPalette pal = _l._pal;
			double round = Look.Premium && _l._kind != StyleKind.Windows81 ? 8.0 : 0.0, high = i == null ? HeadHigh : RowHigh, wide = Math.Max(0.0, w - 12.0);
			using DrawingContext dc = p.RenderOpen();
			if (chosen || over)
			{
				Rect at = i == null ? new Rect(0.0, 5.0, wide, high - 7.0) : new Rect(0.0, 0.0, wide, high);
				if (pal.HighContrast)
				{
					// (the words keep their colour, and a filled row could swallow them: a frame says the same)
					double thick = chosen ? 2.0 : 1.0;
					at.Inflate(-thick / 2.0, -thick / 2.0);
					dc.DrawRoundedRectangle(null, new Pen(chosen ? pal.ToggleOn : pal.Ink, thick), at, round, round);
				}
				else
				{
					dc.DrawRoundedRectangle(chosen ? pal.Pressed : pal.RowHover, null, at, round, round);
				}
				if (ring && !pal.HighContrast)
				{
					at.Inflate(-0.75, -0.75);
					dc.DrawRoundedRectangle(null, new Pen(pal.ToggleOn, 1.5), at, Math.Max(0.0, round - 0.75), Math.Max(0.0, round - 0.75));
				}
			}
			if (i == null)
			{
				Head(dc, p, r, w);
				return;
			}
			double right = wide - Side, text = _l.Text, room = right - text;
			bool who = room >= 330.0, day = room >= 520.0, cost = _l.Costs && room >= 600.0;
			if (cost)
			{
				OneLine t = Words(p, "cost", seen.Cost, Face, 12.5, pal.Ink2, 0.0);
				t.Draw(dc, Whole(right - t.Width), Whole((high - t.Height) / 2.0));
				right -= 64.0;
			}
			if (day)
			{
				OneLine t = Words(p, "day", seen.Day, Face, 12.5, pal.Ink2, 0.0);
				t.Draw(dc, Whole(right - t.Width), Whole((high - t.Height) / 2.0));
				right -= 100.0;
			}
			if (who)
			{
				double column = Math.Min(200.0, room * 0.34);
				right -= column;
				OneLine? one = seen.Who.Length > 0 ? Words(p, "who", seen.Who, Face, 12.5, pal.Ink2, column) : null, two = seen.State.Length > 0 ? Words(p, "state", seen.State, Face, one == null ? 12.5 : 11.5, pal.Ink, column) : null;
				double y = (high - (one?.Height ?? 0.0) - (two?.Height ?? 0.0)) / 2.0;
				one?.Draw(dc, right, Whole(y));
				two?.Draw(dc, right, Whole(y + (one?.Height ?? 0.0)));
				right -= 16.0;
			}
			double names = Math.Max(24.0, right - text);
			if (seen.Icon != null)
			{
				if (!i.On)
				{
					dc.PushOpacity(0.5);
				}
				dc.DrawImage(seen.Icon, new Rect(_l.Icon, (high - 20.0) / 2.0, 20.0, 20.0));
				if (!i.On)
				{
					dc.Pop();
				}
			}
			else if (!i.Gone)
			{
				OneLine plain = Words(p, "plain", "\uECAA", Sign, 15.0, pal.Ink2, 0.0);   // (an app from the Store, a part of Windows, a file that is gone)
				dc.PushOpacity(0.6);
				plain.Draw(dc, Whole(_l.Icon + (20.0 - plain.Width) / 2.0), Whole((high - plain.Height) / 2.0));
				dc.Pop();
			}
			string line = who || seen.State.Length == 0 ? seen.Line : seen.State + "  ·  " + seen.Line;
			OneLine name = Words(p, "name", i.Name, Face, 13.5, i.On ? pal.Ink : pal.Ink2, names);
			OneLine? note = line.Length > 0 ? Words(p, "line", line, Face, 11.5, seen.Bad ? pal.Error : pal.Ink2, names) : null;
			double top = (high - name.Height - (note?.Height ?? 0.0)) / 2.0;
			name.Draw(dc, text, Whole(top));
			note?.Draw(dc, text, Whole(top + name.Height));
			Switch(dc, p, i, same, r.Key == _pressed, over && _overSwitch, high);
		}

		private void Head(DrawingContext dc, Pic p, AutoRow r, double w)
		{
			HubPalette pal = _l._pal;
			double right = w - 12.0 - Side, middle = 5.0 + (HeadHigh - 7.0) / 2.0;
			OneLine arrow = Words(p, r.Shut ? "shut" : "open", r.Shut ? "\uE76C" : "\uE70D", Sign, 9.5, pal.Ink2, 0.0);
			arrow.Draw(dc, Whole(right - arrow.Width), Whole(middle - arrow.Height / 2.0));
			right -= 24.0;
			OneLine name = Words(p, "name", r.Place.Name, Bold, 13.0, pal.Ink, Math.Max(24.0, right - Side));
			name.Draw(dc, Side, Whole(middle - name.Height / 2.0));
			double x = Side + name.Width + 8.0;
			if (r.Count > 0)
			{
				OneLine count = Words(p, "count", r.Count.ToString("N0"), Face, 12.5, pal.Ink2, 0.0);
				count.Draw(dc, Whole(x), Whole(middle - count.Height / 2.0));
				x += count.Width + 16.0;
			}
			if (r.Note.Length > 0 && right - x > 60.0)
			{
				OneLine note = Words(p, "note", r.Note, Face, 12.0, pal.Ink2, right - x);
				note.Draw(dc, Whole(right - note.Width), Whole(middle - note.Height / 2.0));
			}
		}

		private static Brush Own(string name, Brush or) => Application.Current?.TryFindResource(name) as Brush ?? or;

		// The switch of the style. A lock stands where nothing can be switched.
		private void Switch(DrawingContext dc, Pic p, AutoItem i, bool same, bool pressed, bool over, double high)
		{
			HubPalette pal = _l._pal;
			double wide = _l.SwitchWide;
			if (p.Knob != null && (i.Locked != null || _l._kind == StyleKind.Windows7))
			{
				p.Children.Remove(p.Knob);
				(p.Knob, p.Slide) = (null, null);
			}
			if (i.Gone)
			{
				return;
			}
			if (i.Locked != null)
			{
				OneLine held = Words(p, "lock", "\uE72E", Sign, 13.0, pal.Ink2, 0.0);
				held.Draw(dc, Whole(Side + (wide - held.Width) / 2.0), Whole((high - held.Height) / 2.0));
				return;
			}
			if (_l._kind == StyleKind.Windows7)
			{
				Rect box = new Rect(Side + 1.5, (high - 14.0) / 2.0 + 0.5, 13.0, 13.0);
				dc.DrawRectangle(pal.HighContrast ? pal.Field : pressed ? pal.Pressed : Own("Metro81.Surface", pal.Field), new Pen(over ? pal.ToggleOn : pal.HighContrast ? pal.Ink : Own("Metro81.FieldBorder", pal.Ink2), 1.0), box);
				if (i.On)
				{
					StreamGeometry g = new StreamGeometry();
					using (StreamGeometryContext c = g.Open())
					{
						c.BeginFigure(new Point(box.X + 2.6, box.Y + 6.4), false, false);
						c.LineTo(new Point(box.X + 5.4, box.Y + 9.4), true, true);
						c.LineTo(new Point(box.X + 10.4, box.Y + 3.0), true, true);
					}
					g.Freeze();
					dc.DrawGeometry(null, new Pen(pal.Ink, 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, g);
				}
				return;
			}
			bool mac = _l._kind == StyleKind.Mac, sharp = pal.HighContrast;
			double top = (high - 20.0) / 2.0, turn = mac ? 10.0 : Look.SmallSwitchRadius.TopLeft, size = mac ? 16.0 : Look.SmallKnobWidth, tall = mac ? 16.0 : Look.Premium ? Look.SmallKnobHeight : 20.0, inset = mac ? 2.0 : Look.SmallKnobMargin.Left, grown = pressed && turn > 0.0 ? 3.0 : 0.0;
			Rect track = new Rect(Side, top, wide, 20.0);
			if (sharp)
			{
				track.Inflate(-0.5, -0.5);
				dc.DrawRoundedRectangle(i.On ? pal.ToggleOn : pal.Field, new Pen(pal.Ink, 1.0), track, Math.Max(0.0, turn - 0.5), Math.Max(0.0, turn - 0.5));
			}
			else if (mac)
			{
				dc.DrawRoundedRectangle(i.On ? pal.ToggleOn : Own("Metro81.SwitchOff", pal.Separator), null, track, turn, turn);
			}
			else
			{
				track.Inflate(-0.5, -0.5);
				dc.DrawRoundedRectangle(i.On ? pal.ToggleOn : Own("Metro81.Surface", pal.Field), new Pen(over ? pal.Ink : i.On ? pal.ToggleOn : Own("Metro81.Border", pal.Separator), 1.0), track, Math.Max(0.0, turn - 0.5), Math.Max(0.0, turn - 0.5));
			}
			double to = i.On ? wide - 2.0 * inset - size - grown : 0.0;
			if (p.Knob == null)
			{
				p.Children.Add(p.Knob = new DrawingVisual());
				p.Slide = new Spring(to, 0.26, 0.86, 0.05);
			}
			Brush knob = sharp ? i.On ? SystemColors.HighlightTextBrush : pal.Ink : mac ? Own("Metro81.SwitchKnob", Brushes.White) : Own(i.On ? "Metro81.ToggleThumbOn" : "Metro81.ToggleThumb", pal.Ink);
			using (DrawingContext k = p.Knob.RenderOpen())
			{
				double round = turn > 0.0 ? tall / 2.0 : 0.0;
				k.DrawRoundedRectangle(knob, null, new Rect(Side + inset, top + (20.0 - tall) / 2.0, size + grown, tall), round, round);
			}
			if (same && Moves && p.Slide!.Target != to)
			{
				p.Slide.Target = to;
				Frames.Run(_step);
			}
			else if (!same || !Moves)
			{
				p.Slide!.Jump(to);
			}
			p.Knob.Offset = new Vector(p.Slide!.Value, 0.0);
		}

		// ---- the mouse

		internal (string? Key, bool Switch) Under(Point at)
		{
			int i = RowAt(at.Y);
			if (_stick.Opacity > 0.0 && at.Y < HeadHigh + _stick.Offset.Y && _stick.Row != null)
			{
				return (_stick.Row.Key, false);
			}
			return i < 0 || at.X > ActualWidth - 12.0 ? (null, false) : (Rows[i].Key, Rows[i].Item is { Gone: false } && at.X < Side + _l.SwitchWide + 8.0);
		}

		private void Point_(string? key, bool on)
		{
			if (key != _over || on != _overSwitch)
			{
				(_over, _overSwitch) = (key, on);
				Place();
			}
		}

		internal void QaPoint(string? key) => Point_(key, false);

		protected override void OnMouseMove(MouseEventArgs e)
		{
			(string? key, bool on) = Under(e.GetPosition(this));
			Point_(key, on);
			if (_pressed != null && (key != _pressed || !on))
			{
				_pressed = null;
				Place();
			}
		}

		protected override void OnMouseLeave(MouseEventArgs e)
		{
			_pressed = null;
			Point_(null, false);
			Place();
		}

		protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
		{
			Focus();
			_keys = false;
			e.Handled = true;
			(string? key, bool on) = Under(e.GetPosition(this));
			if (key == null)
			{
				Select(null, false);
				return;
			}
			AutoRow r = Rows[_at[key]];
			if (r.Item == null)
			{
				_l.Folded?.Invoke(r.Place);
				return;
			}
			if (on)
			{
				if (r.Item.Locked == null)
				{
					_pressed = key;
				}
				Select(key, false);
				Place();
				if (r.Item.Locked != null)
				{
					_l.Toggled?.Invoke(r.Item);   // (it says why)
				}
				return;
			}
			Select(key, true);
			if (e.ClickCount == 2)
			{
				_l.Opened?.Invoke();
			}
		}

		protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
		{
			if (_pressed != null)
			{
				string key = _pressed;
				_pressed = null;
				if (_at.TryGetValue(key, out int i) && Under(e.GetPosition(this)) == (key, true))
				{
					_l.Toggled?.Invoke(Rows[i].Item!);
				}
				Place();
				e.Handled = true;
			}
		}

		protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
		{
			Focus();
			_keys = false;
			(string? key, _) = Under(e.GetPosition(this));
			if (key != null && Rows[_at[key]].Item != null)
			{
				Select(key, false);
				OpenMenu(true);
			}
			e.Handled = true;
		}

		protected override void OnMouseWheel(MouseWheelEventArgs e)
		{
			To(_scroll.Target - e.Delta / 120.0 * RowHigh * 2.0, glide: true);
			Point at = e.GetPosition(this);
			Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, (Action)delegate { if (IsMouseOver) { (string? key, bool on) = Under(Mouse.GetPosition(this)); Point_(key, on); } });
			e.Handled = true;
		}

		private void OpenMenu(bool mouse)
		{
			if (_l.Menu?.Invoke() is ContextMenu m && m.Items.Count > 0)
			{
				m.PlacementTarget = this;
				if (!mouse && _now != null && _at.TryGetValue(_now, out int i))
				{
					m.Placement = PlacementMode.Relative;
					(m.HorizontalOffset, m.VerticalOffset) = (_l.Text, _tops[i] - _scroll.Value + RowHigh - 6.0);
				}
				m.IsOpen = true;
			}
		}

		// ---- the keys

		internal void Select(string? key, bool show)
		{
			bool other = key != _now;
			_now = key;
			if (show && key != null && _at.TryGetValue(key, out int i))
			{
				double y = _tops[i], h = Rows[i].Item == null ? HeadHigh : RowHigh, head = Rows[i].Item == null ? 0.0 : HeadHigh;
				if (y - head < _scroll.Target)
				{
					To(y - head, glide: true);
				}
				else if (y + h > _scroll.Target + ActualHeight)
				{
					To(y + h - ActualHeight + 8.0, glide: true);
				}
			}
			Place();
			if (other)
			{
				_l.Chosen?.Invoke();
				if (AutomationPeer.ListenerExists(AutomationEvents.AutomationFocusChanged))
				{
					UIElementAutomationPeer.FromElement(this)?.RaiseAutomationEvent(AutomationEvents.AutomationFocusChanged);
				}
			}
		}

		protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
		{
			base.OnGotKeyboardFocus(e);
			_keys = InputManager.Current.MostRecentInputDevice is KeyboardDevice;
			if (_keys && _now == null && Rows.Count > 0)
			{
				int i = Math.Max(0, Rows.FindIndex(r => r.Item != null));
				Select(Rows[i].Key, true);
			}
			Place();
		}

		protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
		{
			base.OnLostKeyboardFocus(e);
			Place();
		}

		protected override void OnKeyDown(KeyEventArgs e)
		{
			if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0 && Press(e.Key == Key.System ? e.SystemKey : e.Key))
			{
				e.Handled = true;
			}
			else if (e.Key == Key.Apps || e.SystemKey == Key.F10 && (Keyboard.Modifiers & ModifierKeys.Shift) != 0)
			{
				OpenMenu(false);
				e.Handled = true;
			}
		}

		internal bool Press(Key k)
		{
			int i = _now != null && _at.TryGetValue(_now, out int at) ? at : -1, page = Math.Max(1, (int)((ActualHeight - HeadHigh) / RowHigh) - 1);
			int to = k switch { Key.Down => i + 1, Key.Up => i < 0 ? 0 : i - 1, Key.PageDown => i + page, Key.PageUp => i - page, Key.Home => 0, Key.End => Rows.Count - 1, _ => -2 };
			if (to != -2)
			{
				if (Rows.Count > 0)
				{
					_keys = true;
					Select(Rows[Math.Clamp(to, 0, Rows.Count - 1)].Key, true);
				}
				return true;
			}
			if (i < 0)
			{
				return false;
			}
			AutoRow r = Rows[i];
			_keys = true;
			if (r.Item == null)
			{
				if (k is Key.Enter or Key.Space || k == Key.Left && !r.Shut || k == Key.Right && r.Shut)
				{
					_l.Folded?.Invoke(r.Place);
					return true;
				}
				return false;
			}
			switch (k)
			{
				case Key.Space:
					_l.Toggled?.Invoke(r.Item);
					return true;
				case Key.Enter:
					_l.Opened?.Invoke();
					return true;
				case Key.Left:
					Select("." + r.Place.Where, true);   // (to the head of its place)
					return true;
			}
			return false;
		}

		private void Tip(object sender, ToolTipEventArgs e)
		{
			AutoRow? r = _over != null && _at.TryGetValue(_over, out int i) ? Rows[i] : null;
			string? t = r == null ? null : r.Item == null ? r.Place.About + (r.Note.Length > 0 ? ".\n" + r.Note : ".") : r.Item.Locked ?? (_overSwitch ? (r.Item.On ? "Switch it off" : "Switch it on") + " (Space)" : r.Item.Name + "\n" + r.Item.Starts + (r.Item.Command.Length > 0 ? "\n" + (r.Item.Command.Length > 300 ? r.Item.Command.Substring(0, 300) + "…" : r.Item.Command) : ""));
			if (t == null)
			{
				e.Handled = true;
				return;
			}
			ToolTip = t;
		}

		internal double PlaceOf(string key) => _at.TryGetValue(key, out int i) ? _tops[i] - _scroll.Value : double.NaN;

		protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

		// For a screen reader the list is what is chosen in it: its words, and a switch.
		private sealed class Peer : FrameworkElementAutomationPeer, IToggleProvider
		{
			internal Peer(Board b) : base(b) { }

			private Board B => (Board)Owner;

			protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;

			public override object GetPattern(PatternInterface p) => p == PatternInterface.Toggle && B.Now?.Item is { Locked: null } ? this : base.GetPattern(p);

			public ToggleState ToggleState => B.Now?.Item?.On == true ? ToggleState.On : ToggleState.Off;

			public void Toggle() => B.Press(Key.Space);

			protected override string GetNameCore()
			{
				AutoRow? r = B.Now;
				string name = "What starts by itself, " + B.Rows.Count(x => x.Item != null) + " entries";
				if (r == null)
				{
					return name;
				}
				if (r.Item == null)
				{
					return r.Place.Name + ", " + r.Count + (r.Shut ? ", closed" : ", open") + (r.Note.Length > 0 ? ", " + r.Note : "");
				}
				AutoSeen s = B._l.See(r.Item);
				return string.Join(", ", new[] { r.Item.Name, r.Item.Gone ? "gone" : r.Item.On ? "on" : "off", s.Line, s.Who, s.State, r.Item.Locked ?? "" }.Where(x => x.Length > 0));
			}
		}
	}
}
