#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace Win81Layer;

internal sealed class SheetColumn
{
	internal readonly int Kind;

	internal readonly string Title, Group;

	internal readonly bool Right, First, Stretch;   // First: shown unless the user takes it away

	internal readonly double Usual;

	internal double Width;

	internal bool Shown;

	internal SheetColumn(Enum kind, string title, double width, bool right = false, bool first = true, bool stretch = false, string group = "")
	{
		Kind = Convert.ToInt32(kind);
		Title = title;
		Width = Usual = width;
		Right = right;
		Shown = First = first;
		Stretch = stretch;
		Group = group;
	}
}

internal enum SheetTone { Ink, Quiet, Bad, Good }

// What a sheet shows. Only the rows on screen are ever asked for.
internal abstract class SheetSource
{
	internal abstract int Count { get; }

	internal abstract string Text(int row, int column);

	internal abstract object Key(int row);

	internal abstract int IndexOf(object key);

	internal virtual ImageSource? Icon(int row) => null;

	internal virtual bool Icons => false;

	internal virtual int Depth(int row) => 0;

	internal virtual int Branch(int row) => 0;   // 0: none, 1: closed, 2: open

	internal virtual SheetTone Tone(int row, int column) => SheetTone.Ink;

	internal virtual int Tint(int row) => 0;     // 1: just came, 2: just went

	internal virtual double Heat(int row, int column) => 0.0;
}

// A light table: one element draws the rows on screen, so a list of 200 000 costs what 30 rows cost. The first column stays
// when the others are scrolled sideways.
internal sealed class Sheet : Grid
{
	internal const double RowHeight = 26.0, HeadHeight = 28.0;

	internal readonly SheetSource Source;

	internal readonly List<SheetColumn> Columns;

	private readonly List<SheetColumn> _usual;

	internal int Sort;

	internal bool Up;

	internal bool InOrder;   // the rows come in their own order: the heads do not sort

	internal Action? Sorted, Chosen, Changed;   // Changed: the columns

	internal Action<int>? Opened, Branched;

	internal Func<ContextMenu?>? Menu;

	private readonly HashSet<object> _selected = new HashSet<object>();

	private object? _focus, _anchor;

	private readonly HubPalette _pal;

	private readonly Body _body;

	private readonly Border _hover;   // under the rows, so that the mouse passing over them does not draw them again

	private readonly Head _head;

	private readonly ScrollBar _down, _side;

	private readonly string _name;

	private double _top, _left, _extra;

	private bool _setting;

	private long _moved = long.MinValue / 2;

	private readonly Typeface _face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

	private readonly Dictionary<(string, int, int), FormattedText> _texts = new Dictionary<(string, int, int), FormattedText>();

	private readonly Brush _heatInk, _good, _came, _went;

	private readonly Pen _line;

	private double _dpi = 1.0;

	internal Sheet(HubPalette pal, SheetSource source, IEnumerable<SheetColumn> columns, string name)
	{
		_pal = pal;
		Source = source;
		Columns = columns.ToList();
		_usual = Columns.ToList();
		_name = name;
		Color warm = (pal.SliderFill as SolidColorBrush)?.Color ?? pal.AccentColor;
		_heatInk = Frozen(warm);
		_good = Frozen(pal.Dark ? Color.FromRgb(0x8F, 0xC0, 0x7A) : Color.FromRgb(0x2F, 0x7A, 0x2B));
		_came = Frozen(Color.FromArgb(0x2C, 0x6F, 0xB0, 0x55));
		_went = Frozen(Color.FromArgb(0x34, 0xD0, 0x4A, 0x3A));
		_line = new Pen(pal.Separator, 1.0);
		_line.Freeze();
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		RowDefinitions.Add(new RowDefinition { Height = new GridLength(HeadHeight) });
		RowDefinitions.Add(new RowDefinition());
		RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		_head = new Head(this);
		_body = new Body(this);
		SetRow(_body, 1);
		_hover = new Border { Height = RowHeight - 1.0, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0.0, 0.0, 12.0, 0.0), Background = pal.RowHover, CornerRadius = new CornerRadius(Look.Premium ? 6.0 : 0.0), IsHitTestVisible = false, Visibility = Visibility.Hidden, RenderTransform = new TranslateTransform() };
		SetRow(_hover, 1);
		ClipToBounds = true;
		_down = Bar(true);
		SetRow(_down, 1);
		_side = Bar(false);
		SetRow(_side, 2);
		Children.Add(_hover);
		Children.Add(_head);
		Children.Add(_body);
		Children.Add(_down);
		Children.Add(_side);
		_down.ValueChanged += delegate { if (!_setting) { _top = _down.Value; Redraw(); } };
		_side.ValueChanged += delegate { if (!_setting) { _left = _side.Value; Redraw(); _head.InvalidateVisual(); } };
		_body.SizeChanged += delegate { Measure(); };   // (also when a scroll bar comes or goes)
	}

	private static SolidColorBrush Frozen(Color c)
	{
		SolidColorBrush b = new SolidColorBrush(c);
		b.Freeze();
		return b;
	}

	// ---- what the pages use

	internal IReadOnlyCollection<object> Selected => _selected;

	internal object? Focused => _focus;

	internal new UIElement Focusable => _body;

	internal bool HasKeys => _body.IsKeyboardFocused;

	// Nothing changes places under the mouse.
	internal bool Steady => _body.IsMouseOver && Environment.TickCount64 - _moved < 2500L;

	internal bool AtEnd => _top >= Most - RowHeight;

	internal void Release() => _moved = long.MinValue / 2;

	internal void Refresh(bool toEnd = false)
	{
		Measure(toEnd);
		Redraw();
	}

	internal void Select(object? key, bool show)
	{
		_selected.Clear();
		_focus = _anchor = key;
		if (key != null)
		{
			_selected.Add(key);
			if (show)
			{
				Show(Source.IndexOf(key));
			}
		}
		Redraw();
		Chosen?.Invoke();
	}

	// Keys that are not there any more are forgotten.
	internal void Forget(Func<object, bool> gone)
	{
		if (_selected.RemoveWhere(k => gone(k)) > 0)
		{
			if (_focus != null && gone(_focus))
			{
				_focus = _anchor = _selected.FirstOrDefault();
			}
			Chosen?.Invoke();
		}
	}

	// Rows left at the top of a list that is being read: what is on the screen stays where it is.
	internal void Dropped(int rows) => _top = Math.Max(0.0, _top - rows * RowHeight);

	internal void Show(int row)
	{
		if (row < 0)
		{
			return;
		}
		double y = row * RowHeight, h = _body.ActualHeight;
		if (y < _top || h < RowHeight)
		{
			_top = y;
		}
		else if (y + RowHeight > _top + h)
		{
			_top = y + RowHeight - h;
		}
		Measure();
		Redraw();
	}

	internal SheetColumn? Of(int kind) => Columns.FirstOrDefault(c => c.Kind == kind);

	internal string TextOf(IEnumerable<int> rows, char between, bool heads)
	{
		StringBuilder b = new StringBuilder();
		List<SheetColumn> shown = Columns.Where(c => c.Shown).ToList();
		if (heads)
		{
			b.AppendJoin(between, shown.Select(c => c.Title)).Append("\r\n");
		}
		foreach (int r in rows)
		{
			b.AppendJoin(between, shown.Select(c => Source.Text(r, c.Kind))).Append("\r\n");
		}
		return b.ToString();
	}

	// One cell of a CSV file. A text that begins like a formula would be reckoned by Excel: a mark before it keeps it a text.
	internal static string Csv(string s) => "\"" + (s.Length > 1 && s[0] is '=' or '+' or '-' or '@' && !double.TryParse(s, out _) ? "'" : "") + s.Replace("\"", "\"\"") + "\"";

	internal void Copy()
	{
		List<int> rows = _selected.Select(Source.IndexOf).Where(i => i >= 0).OrderBy(i => i).ToList();
		if (rows.Count > 0)
		{
			try { Clipboard.SetDataObject(TextOf(rows, '\t', false).TrimEnd(), true); } catch { }
		}
	}

	// "3:120,5:80|-3": the columns from left to right with their widths, and what the rows are sorted by
	internal string Layout
	{
		get => string.Join(",", Columns.Where(c => c.Shown).Select(c => c.Kind + ":" + Math.Round(c.Width))) + "|" + (Up ? "" : "-") + Sort;
		set
		{
			try
			{
				string[] parts = value.Split('|');
				List<SheetColumn> order = new List<SheetColumn>();
				foreach (string p in parts[0].Split(',', StringSplitOptions.RemoveEmptyEntries))
				{
					string[] kw = p.Split(':');
					SheetColumn? c = Of(int.Parse(kw[0], CultureInfo.InvariantCulture));
					if (c != null && !order.Contains(c))
					{
						double wide = double.Parse(kw[1], CultureInfo.InvariantCulture);
						c.Width = double.IsNaN(wide) ? c.Usual : Math.Clamp(wide, 36.0, 1600.0);
						order.Add(c);
					}
				}
				if (order.Count == 0 || !order.Contains(_usual[0]))
				{
					return;
				}
				foreach (SheetColumn c in Columns)
				{
					c.Shown = order.Contains(c);
				}
				order.Remove(_usual[0]);
				order.Insert(0, _usual[0]);
				order.AddRange(_usual.Where(c => !c.Shown));
				Columns.Clear();
				Columns.AddRange(order);
				if (parts.Length > 1 && int.TryParse(parts[1].TrimStart('-'), out int sort) && Of(sort) != null)
				{
					Sort = sort;
					Up = !parts[1].StartsWith('-');
				}
			}
			catch (Exception ex) when (ex is FormatException or IndexOutOfRangeException or OverflowException)
			{
			}
			Measure();
		}
	}

	private void Usual()
	{
		foreach (SheetColumn c in _usual)
		{
			c.Shown = c.First;
			c.Width = c.Usual;
		}
		Columns.Clear();
		Columns.AddRange(_usual);
		After();
	}

	private void After()
	{
		_texts.Clear();
		Measure();
		Redraw();
		Changed?.Invoke();
	}

	internal ContextMenu ColumnsMenu()
	{
		ContextMenu m = new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"], PlacementTarget = this };
		TaskbarContextMenu.ApplyTheme(m);
		MenuItem Item(SheetColumn c)
		{
			MenuItem i = TaskbarContextMenu.Leaf(c.Title, delegate { c.Shown = !c.Shown; After(); });
			i.IsCheckable = true;
			i.IsChecked = c.Shown;
			i.StaysOpenOnClick = true;
			return i;
		}
		foreach (IGrouping<string, SheetColumn> g in _usual.Skip(1).GroupBy(c => c.Group))
		{
			if (g.Key.Length == 0)
			{
				foreach (SheetColumn c in g)
				{
					m.Items.Add(Item(c));
				}
			}
			else
			{
				m.Items.Add(TaskbarContextMenu.Sub(g.Key, g.Select(c => (object)Item(c)).ToArray()));
			}
		}
		m.Items.Add(TaskbarContextMenu.Sep());
		m.Items.Add(TaskbarContextMenu.Leaf("Usual columns", Usual));
		return m;
	}

	// ---- sizes

	private double Most => Math.Max(0.0, Source.Count * RowHeight - _body.ActualHeight);

	// How far in a row of a tree stands: deep ones take smaller steps, so that their names keep some room.
	private static double Inward(int depth) => Math.Min(depth, 4) * 16.0 + Math.Max(0, depth - 4) * 7.0;

	private double WidthOf(SheetColumn c) => c.Width + (c.Stretch ? _extra : 0.0);

	private void Measure(bool toEnd = false)
	{
		if (_setting)
		{
			return;
		}
		_setting = true;
		(double, double, double) before = (_extra, _left, _top);
		double w = _body.ActualWidth, h = _body.ActualHeight, all = Columns.Where(c => c.Shown).Sum(c => c.Width);
		_extra = Columns.Any(c => c.Shown && c.Stretch) ? Math.Max(0.0, w - 14.0 - all) : 0.0;
		_top = toEnd ? Most : Math.Clamp(_top, 0.0, Most);
		_down.Maximum = Most;
		_down.ViewportSize = h;
		_down.LargeChange = Math.Max(RowHeight, h - RowHeight);
		_down.Value = _top;
		_down.Visibility = Most > 0.0 ? Visibility.Visible : Visibility.Collapsed;
		double more = Math.Max(0.0, all + _extra + 14.0 - w);
		_left = Math.Clamp(_left, 0.0, more);
		_side.Maximum = more;
		_side.ViewportSize = w;
		_side.LargeChange = Math.Max(40.0, w / 2.0);
		_side.Value = _left;
		_side.Visibility = more > 1.0 && w > 0.0 ? Visibility.Visible : Visibility.Collapsed;
		_setting = false;
		_head.InvalidateVisual();
		if (before != (_extra, _left, _top))
		{
			Redraw();   // the rows follow the head
		}
	}

	private void Redraw()
	{
		_body.InvalidateVisual();
		_body.Over();
	}

	private void Scroll(double by)
	{
		_top = Math.Clamp(_top + by, 0.0, Most);
		Measure();
		Redraw();
	}

	// ---- drawing

	private FormattedText Words(string text, double width, SheetTone tone)
	{
		(string, int, int) key = (text, (int)width, (int)tone);
		if (_texts.TryGetValue(key, out FormattedText? had))
		{
			return had;
		}
		if (_texts.Count > 3000)
		{
			_texts.Clear();
		}
		Brush ink = tone switch { SheetTone.Quiet => _pal.Ink2, SheetTone.Bad => _pal.Error, SheetTone.Good => _good, _ => _pal.Ink };
		// (a line far too long for any screen is cut before it is laid out)
		FormattedText t = new FormattedText(text.Length > 600 ? text.Substring(0, 600) : text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, _face, 12.5, ink, null, TextFormattingMode.Display, _dpi);
		if (t.WidthIncludingTrailingWhitespace > width)
		{
			t.MaxTextWidth = Math.Max(8.0, width);
			t.MaxLineCount = 1;
			t.Trimming = TextTrimming.CharacterEllipsis;
		}
		_texts[key] = t;
		return t;
	}

	private void Cell(DrawingContext dc, string text, double x, double y, double width, double height, bool right, SheetTone tone)
	{
		if (text.Length == 0 || width < 6.0)
		{
			return;
		}
		FormattedText t = Words(text, width, tone);
		double at = right ? x + width - Math.Min(width, t.WidthIncludingTrailingWhitespace) : x;
		dc.DrawText(t, new Point(Math.Round(at), Math.Round(y + (height - t.Height) / 2.0)));
	}

	protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
	{
		base.OnDpiChanged(oldDpi, newDpi);
		_texts.Clear();
		Redraw();
	}

	private (SheetColumn Column, double X, double Width)? At(double x)
	{
		double from = 0.0;
		bool first = true;
		foreach (SheetColumn c in Columns)
		{
			if (!c.Shown)
			{
				continue;
			}
			double w = WidthOf(c), left = first ? 0.0 : from - _left;
			if (x >= left && x < left + w && (first || x >= WidthOf(Columns[0])))
			{
				return (c, left, w);
			}
			from += w;
			first = false;
		}
		return null;
	}

	private const double Pad = 8.0, Arrow = 16.0, Pic = 22.0;

	private sealed class Body : FrameworkElement
	{
		private readonly Sheet _s;

		private int _hover = -1;

		internal Body(Sheet s)
		{
			_s = s;
			Focusable = true;
			ClipToBounds = true;
			FocusVisualStyle = null;
			ToolTip = "";
			ToolTipService.SetInitialShowDelay(this, 500);
			ToolTipService.SetShowDuration(this, 30000);
			ToolTipOpening += Tip;
		}

		protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

		private sealed class Peer : FrameworkElementAutomationPeer
		{
			internal Peer(Body b) : base(b) { }

			protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Table;

			protected override string GetNameCore()
			{
				Sheet s = ((Body)Owner)._s;
				int row = s._focus == null ? -1 : s.Source.IndexOf(s._focus);
				return s._name + ", " + s.Source.Count + " rows" + (row >= 0 ? ": " + s.TextOf(new[] { row }, '\t', false).Trim().Replace("\t", ", ") : "");
			}
		}

		protected override void OnRender(DrawingContext dc)
		{
			double w = ActualWidth, h = ActualHeight;
			dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
			SheetSource src = _s.Source;
			int count = src.Count, first = (int)(_s._top / RowHeight);
			_s._dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
			SheetColumn lead = _s.Columns[0];
			double leadWidth = _s.WidthOf(lead), radius = Look.Premium ? 6.0 : 0.0;
			double wide = Math.Min(w - 12.0, _s.Columns.Where(c => c.Shown).Sum(_s.WidthOf) - _s._left);
			for (int i = first; i < count; i++)
			{
				double y = i * RowHeight - _s._top;
				if (y >= h)
				{
					break;
				}
				Rect all = new Rect(0.0, y + 0.5, Math.Max(0.0, w - 12.0), RowHeight - 1.0);
				int tint = src.Tint(i);
				if (tint != 0)
				{
					dc.DrawRoundedRectangle(tint == 1 ? _s._came : _s._went, null, all, radius, radius);
				}
				if (_s._selected.Contains(src.Key(i)))
				{
					dc.DrawRoundedRectangle(_s._pal.Pressed, null, all, radius, radius);
				}
			}
			if (w > leadWidth)
			{
				dc.PushClip(new RectangleGeometry(new Rect(leadWidth, 0.0, Math.Max(0.0, w - 12.0 - leadWidth), h)));
				double x = leadWidth - _s._left;
				foreach (SheetColumn c in _s.Columns)
				{
					if (!c.Shown || c == lead)
					{
						continue;
					}
					double cw = _s.WidthOf(c);
					if (x + cw > leadWidth && x < w)
					{
						for (int i = first; i < count; i++)
						{
							double y = i * RowHeight - _s._top;
							if (y >= h)
							{
								break;
							}
							double heat = src.Heat(i, c.Kind);
							if (heat > 0.005)
							{
								dc.PushOpacity(0.06 + 0.34 * Math.Sqrt(Math.Min(1.0, heat)));
								dc.DrawRoundedRectangle(_s._heatInk, null, new Rect(x + 2.0, y + 2.0, Math.Max(0.0, cw - 4.0), RowHeight - 4.0), Look.Premium ? 4.0 : 0.0, Look.Premium ? 4.0 : 0.0);
								dc.Pop();
							}
							_s.Cell(dc, src.Text(i, c.Kind), x + Pad, y, cw - 2.0 * Pad, RowHeight, c.Right, src.Tone(i, c.Kind));
						}
					}
					x += cw;
				}
				dc.Pop();
			}
			for (int i = first; i < count; i++)
			{
				double y = i * RowHeight - _s._top;
				if (y >= h)
				{
					break;
				}
				double x = Pad + Inward(src.Depth(i));
				int branch = src.Branch(i);
				if (branch != 0 && x < leadWidth)
				{
					Chevron(dc, x + 5.0, y + RowHeight / 2.0, branch == 2);
				}
				bool tree = _s._branches;
				x += tree ? Arrow : 0.0;
				if (src.Icons)
				{
					if (x + Pic < leadWidth && src.Icon(i) is ImageSource pic)
					{
						dc.DrawImage(pic, new Rect(Math.Round(x), Math.Round(y + 5.0), 16.0, 16.0));
					}
					x += Pic;
				}
				_s.Cell(dc, src.Text(i, lead.Kind), x, y, leadWidth - x - Pad, RowHeight, lead.Right, src.Tone(i, lead.Kind));
			}
		}

		private void Chevron(DrawingContext dc, double x, double y, bool open)
		{
			StreamGeometry g = new StreamGeometry();
			using (StreamGeometryContext c = g.Open())
			{
				if (open)
				{
					c.BeginFigure(new Point(x - 3.5, y - 1.5), false, false);
					c.LineTo(new Point(x, y + 2.0), true, true);
					c.LineTo(new Point(x + 3.5, y - 1.5), true, true);
				}
				else
				{
					c.BeginFigure(new Point(x - 1.5, y - 3.5), false, false);
					c.LineTo(new Point(x + 2.0, y), true, true);
					c.LineTo(new Point(x - 1.5, y + 3.5), true, true);
				}
			}
			g.Freeze();
			dc.DrawGeometry(null, _s._chevron ??= new Pen(_s._pal.Ink2, 1.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, g);
		}

		private int RowAt(double y)
		{
			int i = (int)((y + _s._top) / RowHeight);
			return y >= 0.0 && i >= 0 && i < _s.Source.Count ? i : -1;
		}

		// The mark under the mouse, at its row.
		internal void Over()
		{
			bool on = _hover >= 0 && _hover < _s.Source.Count && !_s._selected.Contains(_s.Source.Key(_hover));
			_s._hover.Visibility = on ? Visibility.Visible : Visibility.Hidden;
			if (on)
			{
				((TranslateTransform)_s._hover.RenderTransform).Y = _hover * RowHeight - _s._top + 0.5;
			}
		}

		protected override void OnMouseMove(MouseEventArgs e)
		{
			_s._moved = Environment.TickCount64;
			int now = RowAt(e.GetPosition(this).Y);
			if (now != _hover)
			{
				_hover = now;
				Over();
			}
		}

		protected override void OnMouseLeave(MouseEventArgs e)
		{
			_hover = -1;
			Over();
		}

		protected override void OnMouseWheel(MouseWheelEventArgs e)
		{
			if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
			{
				_s._side.Value = Math.Clamp(_s._side.Value - e.Delta, 0.0, _s._side.Maximum);
			}
			else
			{
				_s.Scroll(-e.Delta / 120.0 * RowHeight * 3.0);
			}
			e.Handled = true;
		}

		protected override void OnMouseDown(MouseButtonEventArgs e)
		{
			Focus();
			Point p = e.GetPosition(this);
			int row = RowAt(p.Y);
			if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right))
			{
				return;
			}
			e.Handled = true;
			if (row < 0)
			{
				_s.Select(null, false);
				return;
			}
			object key = _s.Source.Key(row);
			if (e.ChangedButton == MouseButton.Right)
			{
				if (!_s._selected.Contains(key))
				{
					_s.Select(key, false);
				}
				else if (!key.Equals(_s._focus))
				{
					_s._focus = key;   // the menu is about the row under the mouse
					_s.Chosen?.Invoke();
				}
				return;
			}
			int branch = _s.Source.Branch(row);
			double arrow = Pad + Inward(_s.Source.Depth(row));
			if (branch != 0 && p.X >= arrow - 4.0 && p.X < arrow + Arrow && p.X < _s.WidthOf(_s.Columns[0]))
			{
				_s.Branched?.Invoke(row);
				return;
			}
			_s.Take(row, Keyboard.Modifiers);
			if (e.ClickCount == 2)
			{
				_s.Opened?.Invoke(row);
			}
		}

		protected override void OnMouseUp(MouseButtonEventArgs e)
		{
			if (e.ChangedButton == MouseButton.Right)
			{
				e.Handled = true;
				_s.OpenMenu();
			}
		}

		protected override void OnKeyDown(KeyEventArgs e)
		{
			int count = _s.Source.Count, at = _s._focus == null ? -1 : _s.Source.IndexOf(_s._focus), page = Math.Max(1, (int)(ActualHeight / RowHeight) - 1);
			bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
			int to = -1;
			switch (e.Key)
			{
				case Key.Down: to = at + 1; break;
				case Key.Up: to = Math.Max(0, at - 1); break;
				case Key.PageDown: to = at + page; break;
				case Key.PageUp: to = Math.Max(0, at - page); break;
				case Key.Home: to = 0; break;
				case Key.End: to = count - 1; break;
				case Key.Enter when at >= 0: _s.Opened?.Invoke(at); e.Handled = true; return;
				case Key.Left or Key.Right when at >= 0 && _s.Source.Branch(at) == (e.Key == Key.Left ? 2 : 1): _s.Branched?.Invoke(at); e.Handled = true; return;
				case Key.Left or Key.Right:
					// to the one it belongs to; never out of the list
					e.Handled = true;
					if (e.Key == Key.Left && at >= 0 && _s.Source.Depth(at) is int deep && deep > 0)
					{
						to = at - 1;
						while (to > 0 && _s.Source.Depth(to) >= deep)
						{
							to--;
						}
						break;
					}
					return;
				case Key.C when ctrl: _s.Copy(); e.Handled = true; return;
				case Key.A when ctrl && count <= 20000:
					_s._selected.Clear();
					for (int i = 0; i < count; i++)
					{
						_s._selected.Add(_s.Source.Key(i));
					}
					InvalidateVisual();
					_s.Chosen?.Invoke();
					e.Handled = true;
					return;
				case Key.Apps: _s.OpenMenu(); e.Handled = true; return;
				default: return;
			}
			e.Handled = true;
			if (count > 0)
			{
				to = Math.Clamp(to, 0, count - 1);
				_s.Take(to, Keyboard.Modifiers & ModifierKeys.Shift);
				_s.Show(to);
			}
		}

		// The whole text of a cell that is cut.
		private void Tip(object sender, ToolTipEventArgs e)
		{
			Point p = Mouse.GetPosition(this);
			int row = RowAt(p.Y);
			if (row >= 0 && _s.At(p.X) is (SheetColumn c, _, double width))
			{
				string text = _s.Source.Text(row, c.Kind);
				double room = width - 2.0 * Pad - (c == _s.Columns[0] ? Inward(_s.Source.Depth(row)) + (_s._branches ? Arrow : 0.0) + (_s.Source.Icons ? Pic : 0.0) : 0.0);
				if (text.Length > 0 && _s._texts.TryGetValue((text, (int)room, (int)_s.Source.Tone(row, c.Kind)), out FormattedText? t) && t.Trimming != TextTrimming.None && !double.IsInfinity(t.MaxTextWidth) && t.MaxTextWidth > 0.0)
				{
					ToolTip = new TextBlock { Text = text.Length > 1200 ? text.Substring(0, 1200) + "…" : text, TextWrapping = TextWrapping.Wrap, MaxWidth = 560.0 };
					return;
				}
			}
			e.Handled = true;
		}
	}

	private Pen? _chevron;

	private bool _branches;

	// Room for the arrows of a tree.
	internal bool Tree { set { if (_branches != value) { _branches = value; Redraw(); } } }

	internal void Take(int row, ModifierKeys keys)
	{
		object key = Source.Key(row);
		int from = _anchor == null ? -1 : Source.IndexOf(_anchor);
		if ((keys & ModifierKeys.Shift) != 0 && from >= 0)
		{
			_selected.Clear();
			for (int i = Math.Min(from, row); i <= Math.Max(from, row); i++)
			{
				_selected.Add(Source.Key(i));
			}
		}
		else if ((keys & ModifierKeys.Control) != 0)
		{
			if (!_selected.Remove(key))
			{
				_selected.Add(key);
			}
			_anchor = key;
			if (!_selected.Contains(key))
			{
				// what the menus and buttons work on is always one that is marked
				_focus = _selected.OrderBy(k => Math.Abs(Source.IndexOf(k) - row)).FirstOrDefault();
				Redraw();
				Chosen?.Invoke();
				return;
			}
		}
		else
		{
			_selected.Clear();
			_selected.Add(key);
			_anchor = key;
		}
		_focus = key;
		Redraw();
		Chosen?.Invoke();
	}

	private void OpenMenu()
	{
		if (_selected.Count > 0 && Menu?.Invoke() is ContextMenu m && m.Items.Count > 0)
		{
			m.PlacementTarget = this;
			m.IsOpen = true;
		}
	}

	private sealed class Head : FrameworkElement
	{
		private readonly Sheet _s;

		private SheetColumn? _sizing, _moving, _over;

		private double _from, _width;

		private bool _dragged;

		internal Head(Sheet s)
		{
			_s = s;
			ClipToBounds = true;
		}

		protected override void OnRender(DrawingContext dc)
		{
			double w = ActualWidth, h = ActualHeight;
			dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
			SheetColumn lead = _s.Columns[0];
			double leadWidth = _s.WidthOf(lead);
			dc.PushClip(new RectangleGeometry(new Rect(Math.Min(w, leadWidth), 0.0, Math.Max(0.0, w - leadWidth), h)));
			double x = -_s._left;
			foreach (SheetColumn c in _s.Columns)
			{
				double cw = _s.WidthOf(c);
				if (c.Shown && c != lead && x + cw > leadWidth && x < w)
				{
					Title(dc, c, x, cw, h);
				}
				x += c.Shown ? cw : 0.0;
			}
			dc.Pop();
			Title(dc, lead, 0.0, leadWidth, h);
			dc.DrawLine(_s._line, new Point(0.0, h - 0.5), new Point(w - 12.0, h - 0.5));
		}

		private void Title(DrawingContext dc, SheetColumn c, double x, double cw, double h)
		{
			bool on = c.Kind == _s.Sort && !_s.InOrder;
			if (c == _over || (c == _moving && _dragged))
			{
				dc.DrawRoundedRectangle(_s._pal.RowHover, null, new Rect(x + 1.0, 2.0, Math.Max(0.0, cw - 2.0), h - 5.0), Look.Premium ? 5.0 : 0.0, Look.Premium ? 5.0 : 0.0);
			}
			_s.Cell(dc, on ? c.Title + (_s.Up ? "  ↑" : "  ↓") : c.Title, x + Pad, 0.0, cw - 2.0 * Pad, h - 1.0, c.Right, on ? SheetTone.Ink : SheetTone.Quiet);
		}

		private SheetColumn? Edge(double x)
		{
			double from = 0.0;
			SheetColumn? found = null;
			for (int i = 0; i < _s.Columns.Count; i++)
			{
				SheetColumn c = _s.Columns[i];
				if (c.Shown)
				{
					from += _s.WidthOf(c);
					if (Math.Abs(x - (i == 0 ? from : from - _s._left)) < 4.0)
					{
						found = c;
					}
				}
			}
			return found;
		}

		protected override void OnMouseMove(MouseEventArgs e)
		{
			double x = e.GetPosition(this).X;
			if (_sizing != null)
			{
				_sizing.Width = Math.Clamp(_width + x - _from, 36.0, 1600.0);
				_s.Measure();
				_s.Redraw();
				return;
			}
			if (_moving != null)
			{
				_dragged |= Math.Abs(x - _from) > 8.0;
				if (_dragged && _moving != _s.Columns[0] && _s.At(x) is (SheetColumn to, double left, double wide) && to != _moving && to != _s.Columns[0])
				{
					int a = _s.Columns.IndexOf(_moving), b = _s.Columns.IndexOf(to);
					// past the middle of the other one, so two of different widths do not swap back and forth
					if (a < b ? x > left + wide / 2.0 : x < left + wide / 2.0)
					{
						_s.Columns.RemoveAt(a);
						_s.Columns.Insert(b, _moving);
						_s.Measure();
						_s.Redraw();
					}
				}
				InvalidateVisual();
				return;
			}
			Cursor = Edge(x) != null ? Cursors.SizeWE : Cursors.Arrow;
			SheetColumn? over = Edge(x) != null ? null : _s.At(x)?.Column;
			if (over != _over)
			{
				_over = over;
				InvalidateVisual();
			}
		}

		protected override void OnMouseLeave(MouseEventArgs e)
		{
			_over = null;
			InvalidateVisual();
		}

		protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
		{
			_from = e.GetPosition(this).X;
			_dragged = false;
			_sizing = Edge(_from);
			if (_sizing != null)
			{
				if (e.ClickCount == 2)
				{
					Fit(_sizing);
					_sizing = null;
					return;
				}
				_width = _sizing.Width;
			}
			else
			{
				_moving = _s.At(_from)?.Column;
			}
			CaptureMouse();
			e.Handled = true;
		}

		// As wide as what it shows.
		private void Fit(SheetColumn c)
		{
			double most = 40.0;
			int count = _s.Source.Count, first = (int)(_s._top / RowHeight);
			for (int i = first; i < Math.Min(count, first + 60); i++)
			{
				string t = _s.Source.Text(i, c.Kind);
				double lead = c == _s.Columns[0] ? Inward(_s.Source.Depth(i)) + (_s._branches ? Arrow : 0.0) + (_s.Source.Icons ? Pic : 0.0) : 0.0;
				most = Math.Max(most, lead + _s.Words(t, 5000.0, SheetTone.Ink).WidthIncludingTrailingWhitespace);
			}
			c.Width = Math.Clamp(Math.Ceiling(Math.Max(most, _s.Words(c.Title + "  ↓", 5000.0, SheetTone.Ink).WidthIncludingTrailingWhitespace)) + 2.0 * Pad + 2.0, 36.0, 1600.0);
			_s.After();
		}

		protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
		{
			SheetColumn? c = _moving;
			bool changed = _sizing != null || _dragged;
			_sizing = _moving = null;
			ReleaseMouseCapture();
			if (changed)
			{
				_s.After();
			}
			else if (c != null && !_s.InOrder)
			{
				_s.Up = _s.Sort == c.Kind ? !_s.Up : !c.Right;
				_s.Sort = c.Kind;
				_s.Release();
				_s.Sorted?.Invoke();
				_s.Changed?.Invoke();
				InvalidateVisual();
			}
			e.Handled = true;
		}

		protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
		{
			e.Handled = true;
			_s.ColumnsMenu().IsOpen = true;
		}
	}

	// ---- the bars

	private static ControlTemplate? _downTemplate, _sideTemplate;

	private static ScrollBar Bar(bool down)
	{
		ControlTemplate t = down ? _downTemplate ??= BarTemplate(true) : _sideTemplate ??= BarTemplate(false);
		ScrollBar b = new ScrollBar { Orientation = down ? Orientation.Vertical : Orientation.Horizontal, Template = t, Focusable = false, OverridesDefaultStyle = true, SmallChange = RowHeight, Visibility = Visibility.Collapsed };
		if (down)
		{
			b.Width = 12.0;
			b.MinWidth = 0.0;
			b.HorizontalAlignment = HorizontalAlignment.Right;
		}
		else
		{
			b.Height = 12.0;
			b.MinHeight = 0.0;
		}
		return b;
	}

	private static ControlTemplate BarTemplate(bool down)
	{
		string way = down ? "Vertical" : "Horizontal", less = down ? "PageUpCommand" : "PageLeftCommand", more = down ? "PageDownCommand" : "PageRightCommand";
		string page(string command) => "<RepeatButton Command=\"ScrollBar." + command + "\" Focusable=\"False\" IsTabStop=\"False\" OverridesDefaultStyle=\"True\"><RepeatButton.Template><ControlTemplate TargetType=\"RepeatButton\"><Border Background=\"Transparent\" /></ControlTemplate></RepeatButton.Template></RepeatButton>";
		string size = down ? "Width" : "Height", place = down ? "Width=\"6\" Margin=\"0,2,3,2\" HorizontalAlignment=\"Right\"" : "Height=\"6\" Margin=\"2,0,2,3\" VerticalAlignment=\"Bottom\"";
		return (ControlTemplate)XamlReader.Parse("<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" TargetType=\"ScrollBar\"><Grid Background=\"Transparent\"><Track x:Name=\"PART_Track\" Orientation=\"" + way + "\"" + (down ? " IsDirectionReversed=\"True\"" : "") + ">"
			+ "<Track.DecreaseRepeatButton>" + page(less) + "</Track.DecreaseRepeatButton><Track.IncreaseRepeatButton>" + page(more) + "</Track.IncreaseRepeatButton>"
			+ "<Track.Thumb><Thumb " + (down ? "MinHeight" : "MinWidth") + "=\"28\" Focusable=\"False\" OverridesDefaultStyle=\"True\"><Thumb.Template><ControlTemplate TargetType=\"Thumb\"><Border Background=\"Transparent\"><Border x:Name=\"Bd\" " + place + " SnapsToDevicePixels=\"True\" Background=\"{DynamicResource Hub.ScrollThumb}\"" + (Look.Premium ? " CornerRadius=\"3\"" : "") + " /></Border>"
			+ "<ControlTemplate.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"Bd\" Property=\"" + size + "\" Value=\"9\" /><Setter TargetName=\"Bd\" Property=\"Background\" Value=\"{DynamicResource Hub.ScrollThumbHover}\" /></Trigger></ControlTemplate.Triggers></ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track></Grid></ControlTemplate>");
	}
}
