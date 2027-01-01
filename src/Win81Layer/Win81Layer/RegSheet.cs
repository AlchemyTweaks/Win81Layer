#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// The lists and trees of the registry and of the policies, in the look of the windows of files: one element draws the rows that are
// on the screen, so 100 000 keys cost what 30 cost. Rows come from a SheetSource (Sheet.cs); with Branch and Depth it is a tree.
internal sealed class RegSheet : Grid
{
	internal const double RowH = 28.0;

	private const double Pad = 8.0, Arrow = 16.0, Pic = 23.0, BarRoom = 12.0;

	internal readonly SheetSource Source;

	internal readonly List<SheetColumn> Columns;

	internal int Sort;

	internal bool Up = true, InOrder, Tree;

	internal string Nothing = "";   // what stands there while it is empty

	internal Action? Sorted, Chosen, Changed, Copied;

	internal Action<int>? Opened, Branched, Drawn, Linked;   // Drawn: a row is on the screen and may want to know more about itself

	internal const string Ways = "ways";   // a column of this group holds addresses: what does not fit is left out in the middle, the end is always to be seen

	internal const string Link = "link";   // a column of this group holds a word that can be pressed: Linked

	internal Func<ContextMenu?>? Menu;

	internal Func<int, int, string?>? Hint;   // what there is to say about a row and a column of it when the mouse rests there

	private readonly FilesLook _look;

	private readonly bool _side, _heads;

	private readonly string _name;

	private readonly Body _body;

	private readonly Head _head;

	private readonly Border _hover;

	private readonly ScrollBar _down;

	private readonly Spring _slide = new Spring(0.0, 0.17, 1.0, 0.4);

	private readonly HashSet<object> _picked = new HashSet<object>();

	private object? _focus, _anchor;

	private bool _setting;

	private double _dpi = 1.0;

	private readonly Dictionary<(string, int, int), OneLine> _lines = new Dictionary<(string, int, int), OneLine>();

	private readonly Brush _good, _came, _went;

	private Brush? _linkInk;

	// A word that can be pressed has the colour of the theme, as strong as it has to be to be read.
	private Brush LinkInk
	{
		get
		{
			if (_linkInk == null)
			{
				SolidColorBrush b = new SolidColorBrush(HubPalette.UntilContrast((_look.Accent as SolidColorBrush)?.Color ?? Colors.Gray, _look.Dark ? Color.FromRgb(0x2A, 0x2A, 0x2A) : Color.FromRgb(0xEC, 0xEC, 0xEC), 5.5, darker: !_look.Dark));
				b.Freeze();
				_linkInk = b;
			}
			return _linkInk;
		}
	}

	internal RegSheet(FilesLook look, SheetSource source, IEnumerable<SheetColumn> columns, string name, bool heads = true, bool side = false)
	{
		(_look, Source, Columns, _name, _heads, _side) = (look, source, columns.ToList(), name, heads, side);
		_good = Solid(look.Dark ? 0xFF8FC07Au : 0xFF2F7A2Bu);
		_came = Solid(look.Dark ? 0x306FB055u : 0x386FB055u);
		_went = Solid(look.Dark ? 0x30D04A3Au : 0x28D04A3Au);
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		ClipToBounds = true;
		RowDefinitions.Add(new RowDefinition { Height = new GridLength(heads ? RowH : 0.0) });
		RowDefinitions.Add(new RowDefinition());
		_head = new Head(this);
		_body = new Body(this);
		_hover = new Border { Height = RowH - 1.0, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Background = side ? look.SideHover : look.Row, BorderBrush = look.RowEdge?.Brush, BorderThickness = new Thickness(look.RowEdge != null ? 1.0 : 0.0), CornerRadius = new CornerRadius(Round), IsHitTestVisible = false, Visibility = Visibility.Hidden, RenderTransform = new TranslateTransform() };
		_down = Sheet.Bar(true);
		_down.SmallChange = RowH;
		_down.Resources[SystemParameters.VerticalScrollBarButtonHeightKey] = 56.0;   // (the thumb is never shorter than half of it: in a long list it would be a dot)
		SetRow(_body, 1);
		SetRow(_hover, 1);
		SetRow(_down, 1);
		Children.Add(_hover);
		Children.Add(_body);
		if (heads)
		{
			Children.Add(_head);
		}
		Children.Add(_down);
		_down.ValueChanged += delegate
		{
			if (!_setting)
			{
				_slide.Jump(_down.Value);
				Redraw();
			}
		};
		_body.SizeChanged += delegate { Measure(); };
	}

	private static SolidColorBrush Solid(uint c)
	{
		SolidColorBrush b = new SolidColorBrush(Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c));
		b.Freeze();
		return b;
	}

	private double Round => _look.Mac ? 7.0 : _look.Round;

	private double In => _look.Kind switch { StyleKind.Mac => _side ? 7.0 : 6.0, StyleKind.Windows11 => _side ? 6.0 : 4.0, _ => _side ? 3.0 : 2.0 };

	// ----- what the windows use

	internal IReadOnlyCollection<object> Picked => _picked;

	internal object? Focused => _focus;

	internal UIElement Keys => _body;

	internal bool HasKeys => _body.IsKeyboardFocused;

	internal void Refresh()
	{
		Measure();
		Redraw();
	}

	internal void Top() => _slide.Jump(0.0);

	internal void Select(object? key, bool show, bool tell = true)
	{
		_picked.Clear();
		_focus = _anchor = key;
		if (key != null)
		{
			_picked.Add(key);
			if (show)
			{
				Show(Source.IndexOf(key));
			}
		}
		Redraw();
		if (tell)
		{
			Chosen?.Invoke();
		}
	}

	internal void Forget()
	{
		_picked.RemoveWhere(k => Source.IndexOf(k) < 0);
		if (_focus != null && Source.IndexOf(_focus) < 0)
		{
			_focus = _anchor = _picked.FirstOrDefault();
		}
	}

	internal void Show(int row, bool middle = false)
	{
		double h = _body.ActualHeight;
		if (row < 0 || h < RowH)
		{
			return;
		}
		double y = row * RowH, top = _slide.Target;
		if (y < top || y + RowH > top + h)
		{
			top = middle ? y - Math.Floor(h / RowH / 3.0) * RowH : y < top ? y : y + RowH - h;
			_slide.Jump(Math.Clamp(top, 0.0, Most));
		}
		Measure();
		Redraw();
	}

	internal string Layout
	{
		get => string.Join(",", Columns.Select(c => c.Kind + ":" + Math.Round(c.Width).ToString(CultureInfo.InvariantCulture))) + "|" + (Up ? "" : "-") + Sort;
		set
		{
			string[] parts = value.Split('|');
			foreach (string p in parts[0].Split(','))
			{
				string[] kw = p.Split(':');
				if (kw.Length == 2 && int.TryParse(kw[0], out int kind) && double.TryParse(kw[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out double wide) && Columns.Find(c => c.Kind == kind) is SheetColumn col)
				{
					col.Width = Math.Clamp(wide, 40.0, 1600.0);
				}
			}
			if (parts.Length == 2 && int.TryParse(parts[1].TrimStart('-'), out int sort) && Columns.Exists(c => c.Kind == sort))
			{
				(Sort, Up) = (sort, !parts[1].StartsWith('-'));
			}
		}
	}

	// The rows that are marked, as lines of a table.
	internal string Lines()
	{
		StringBuilder b = new StringBuilder();
		foreach (int i in _picked.Select(Source.IndexOf).Where(i => i >= 0).OrderBy(i => i))
		{
			b.AppendJoin('\t', Columns.Select(c => Source.Text(i, c.Kind))).Append("\r\n");
		}
		return b.ToString().TrimEnd('\r', '\n');
	}

	// A field over the name of a row. Enter: done with what was typed; anything else leaves it as it was.
	internal void Edit(int row, string text, Action<string> done)
	{
		Show(row);
		double x = In + Pad + Inward(Source.Depth(row)) + (Tree ? Arrow : 0.0) + (Source.Icons ? Pic : 0.0), wide = Math.Max(120.0, Math.Min(WidthOf(Columns[0]), _body.ActualWidth - 4.0) - x - 4.0);
		TextBox box = new TextBox { Text = text, Width = wide + 6.0, Height = RowH - 2.0, MinHeight = 0.0, Padding = new Thickness(4.0, 0.0, 2.0, 0.0), FontSize = 13.0, FontFamily = _look.Face.FontFamily, Foreground = _look.Ink, CaretBrush = _look.Ink, Background = _look.Dark ? Solid(0xFF2A2A2Au) : Brushes.White, BorderBrush = _look.Accent, BorderThickness = new Thickness(1.0), SelectionBrush = _look.Accent, VerticalContentAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(x - 6.0, row * RowH - _slide.Value + 1.0, 0.0, 0.0) };
		AutomationProperties.SetName(box, "New name");
		SetRow(box, 1);
		bool over = false;
		void End(bool take)
		{
			if (!over)
			{
				over = true;
				Children.Remove(box);
				if (box.IsKeyboardFocusWithin || take)
				{
					_body.Focus();
				}
				if (take && box.Text != text)
				{
					done(box.Text);
				}
			}
		}
		box.KeyDown += delegate(object _, KeyEventArgs e)
		{
			if (e.Key is Key.Enter or Key.Escape)
			{
				e.Handled = true;
				End(e.Key == Key.Enter);
			}
		};
		box.LostKeyboardFocus += delegate { End(false); };
		Children.Add(box);
		QaEdit = box;
		box.Focus();
		box.SelectAll();
	}

	internal TextBox? QaEdit;

	// ----- sizes

	private double Most => Math.Max(0.0, Source.Count * RowH + 4.0 - _body.ActualHeight);

	private bool Long => Most > 0.0;

	private static double Inward(int depth) => Math.Min(depth, 6) * 14.0 + Math.Max(0, depth - 6) * 8.0;

	private double WidthOf(SheetColumn c)
	{
		if (!c.Stretch)
		{
			return c.Width;
		}
		double others = Columns.Where(x => x != c).Sum(x => x.Width);
		return Math.Max(Math.Min(c.Width, 120.0), _body.ActualWidth - 2.0 * In - (Long ? BarRoom - In : 0.0) - others);
	}

	private void Measure()
	{
		if (_setting)
		{
			return;
		}
		_setting = true;
		double h = _body.ActualHeight, most = Most;
		_slide.Target = Math.Clamp(_slide.Target, 0.0, most);
		if (_slide.Value > most || !Frames.Moves)
		{
			_slide.Jump(_slide.Target);
			_body.InvalidateVisual();   // (when the list has just grown it was drawn with the old place already)
		}
		(_down.Maximum, _down.ViewportSize, _down.LargeChange, _down.Value) = (most, h, Math.Max(RowH, h - RowH), _slide.Value);
		_down.Visibility = most > 0.0 ? Visibility.Visible : Visibility.Collapsed;
		_setting = false;
		_head.InvalidateVisual();
	}

	private void Redraw()
	{
		_body.InvalidateVisual();
		_body.Over();
	}

	private bool Step(double dt)
	{
		bool more = _slide.Step(dt);
		_setting = true;
		_down.Value = _slide.Value;
		_setting = false;
		Redraw();
		return more;
	}

	// ----- drawing

	private readonly Dictionary<(string, int), string> _ways = new Dictionary<(string, int), string>();

	// HKLM\a\b\c as HKLM\…\c when there is no room for all of it.
	private string Fitting(string way, double room)
	{
		if (!way.Contains('\\') || way.Length * 4.0 < room)
		{
			return way;
		}
		(string, int) id = (way, (int)room);
		if (!_ways.TryGetValue(id, out string? fits))
		{
			if (_ways.Count > 2000)
			{
				_ways.Clear();
			}
			bool Fits(string s) => new OneLine(s, _look.Face, 12.5, _look.Ink, _dpi).Width <= room - 2.0;
			fits = way;
			if (!Fits(way))
			{
				string head = way.Substring(0, way.IndexOf('\\') + 1) + "…";
				int from = way.IndexOf('\\');
				do
				{
					from = way.IndexOf('\\', from + 1);
					fits = from < 0 ? "…" + way.Substring(way.LastIndexOf('\\')) : head + way.Substring(from);
				}
				while (from >= 0 && !Fits(fits));
			}
			_ways[id] = fits;
		}
		return fits;
	}

	private OneLine Line(string text, double width, int ink, Brush brush, double size = 12.5)
	{
		(string, int, int) k = (text, (int)width, ink + (int)(size * 2.0) * 32);
		if (!_lines.TryGetValue(k, out OneLine? l))
		{
			if (_lines.Count > 3000)
			{
				_lines.Clear();
			}
			_lines[k] = l = new OneLine(text.Length > 600 ? text.Substring(0, 600) : text, _look.Face, size, brush, _dpi, Math.Max(8.0, width));
		}
		return l;
	}

	protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
	{
		base.OnDpiChanged(oldDpi, newDpi);
		_lines.Clear();
		Redraw();
	}

	private sealed class Body : FrameworkElement
	{
		private readonly RegSheet _s;

		private int _over = -1;

		private string _typed = "";

		private long _typedAt;

		internal Body(RegSheet s)
		{
			_s = s;
			(Focusable, ClipToBounds, FocusVisualStyle) = (true, true, null);
			ToolTip = "";
			ToolTipService.SetInitialShowDelay(this, 500);
			ToolTipService.SetShowDuration(this, 30000);
			ToolTipOpening += Tip;
			IsKeyboardFocusedChanged += delegate { InvalidateVisual(); };
		}

		protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

		private sealed class Peer : FrameworkElementAutomationPeer
		{
			internal Peer(Body b) : base(b) { }

			protected override AutomationControlType GetAutomationControlTypeCore() => ((Body)Owner)._s.Tree ? AutomationControlType.Tree : AutomationControlType.Table;

			protected override string GetNameCore()
			{
				RegSheet s = ((Body)Owner)._s;
				int row = s._focus == null ? -1 : s.Source.IndexOf(s._focus);
				return s._name + ", " + s.Source.Count + " rows" + (row >= 0 ? ": " + string.Join(", ", s.Columns.Select(c => s.Source.Text(row, c.Kind)).Where(t => t.Length > 0)) : "");
			}
		}

		protected override void OnRender(DrawingContext dc)
		{
			double w = ActualWidth, h = ActualHeight, top = _s._slide.Value;
			dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
			_s._dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
			FilesLook look = _s._look;
			SheetSource src = _s.Source;
			int count = src.Count;
			if (count == 0 && _s.Nothing.Length > 0)
			{
				double size = 13.0, y = Math.Max(12.0, Math.Min(h / 2.0 - 20.0, 90.0));
				foreach (OneLine l in OneLine.Wrap(_s.Nothing, look.Face, size, _s._side ? look.SideInk2 : look.Ink2, _s._dpi, Math.Max(60.0, w - 48.0), 4))
				{
					l.Draw(dc, Math.Round((w - l.Width) / 2.0), Math.Round(y));
					y += l.Height + 3.0;
				}
				return;
			}
			double inside = _s.In, right = _s.Long ? BarRoom : inside, wide = Math.Max(0.0, w - inside - right), round = _s.Round;
			bool keys = IsKeyboardFocused;
			double[] widths = _s.Columns.Select(_s.WidthOf).ToArray();
			for (int i = Math.Max(0, (int)(top / RowH)); i < count; i++)
			{
				double y = Math.Round(i * RowH - top);
				if (y >= h)
				{
					break;
				}
				_s.Drawn?.Invoke(i);
				bool on = _s._picked.Contains(src.Key(i));
				int tint = src.Tint(i);
				Rect box = new Rect(inside, y + 0.5, wide, RowH - 1.0);
				if (tint != 0)
				{
					dc.DrawRoundedRectangle(tint == 2 ? _s._went : _s._came, null, box, round, round);
				}
				if (on)
				{
					bool strong = keys && !_s._side;
					Pen? edge = _s._side ? look.Kind is StyleKind.Windows81 or StyleKind.Windows7 ? look.PickedEdge : null : strong ? look.PickedEdge : look.FarEdge;
					dc.DrawRoundedRectangle(_s._side ? look.SidePicked : strong ? look.Picked : look.PickedFar, edge, edge == null ? box : new Rect(box.X + 0.5, box.Y, Math.Max(0.0, box.Width - 1.0), box.Height), round, round);
				}
				bool white = on && keys && !_s._side;
				Brush ink = _s._side ? on ? look.SidePickedInk : look.SideInk : white ? look.PickedInk : look.Ink, quiet = _s._side ? look.SideInk2 : white ? look.PickedInk2 : look.Ink2;
				double x = inside;
				for (int c = 0; c < widths.Length; c++)
				{
					SheetColumn col = _s.Columns[c];
					double from = x + Pad, room = Math.Min(widths[c], w - right - x) - 2.0 * Pad;
					if (c == 0)
					{
						double inward = Inward(src.Depth(i));
						if (_s.Tree)
						{
							int branch = src.Branch(i);
							if (branch != 0)
							{
								Chevron(dc, from + inward + 4.0, y + RowH / 2.0, branch == 2, quiet);
							}
							inward += Arrow;
						}
						if (src.Icons)
						{
							if (src.Icon(i) is ImageSource pic)
							{
								dc.DrawImage(pic, new Rect(Math.Round(from + inward), Math.Round(y + (RowH - 16.0) / 2.0), 16.0, 16.0));
							}
							inward += Pic;
						}
						(from, room) = (from + inward, room - inward);
					}
					string text = src.Text(i, col.Kind);
					if (text.Length > 0 && room > 6.0)
					{
						SheetTone tone = src.Tone(i, col.Kind);
						Brush b = white ? tone == SheetTone.Quiet ? quiet : ink : col.Group == Link ? _s.LinkInk : tone switch { SheetTone.Quiet => quiet, SheetTone.Bad => look.Pal.Error, SheetTone.Good => _s._good, _ => ink };
						text = col.Group == Ways ? _s.Fitting(text, room) : text;
						OneLine l = _s.Line(text, room, (col.Group == Link ? 16 : (int)tone) + (on ? white ? 8 : 4 : 0), b, _s._side || c == 0 ? 13.0 : 12.5);
						l.Draw(dc, Math.Round(col.Right ? from + room - Math.Min(room, l.Width) : from), Math.Round(y + (RowH - l.Height) / 2.0));
					}
					x += widths[c];
				}
			}
		}

		private static void Chevron(DrawingContext dc, double x, double y, bool open, Brush ink)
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
			Pen p = new Pen(ink, 1.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
			p.Freeze();
			dc.DrawGeometry(null, p, g);
		}

		private int RowAt(double y) => (int)((y + _s._slide.Value) / RowH) is int i && y >= 0.0 && i >= 0 && i < _s.Source.Count ? i : -1;

		internal void Over()
		{
			bool on = _over >= 0 && _over < _s.Source.Count && !_s._picked.Contains(_s.Source.Key(_over));
			_s._hover.Visibility = on ? Visibility.Visible : Visibility.Hidden;
			if (on)
			{
				_s._hover.Width = Math.Max(0.0, ActualWidth - _s.In - (_s.Long ? BarRoom : _s.In));
				((TranslateTransform)_s._hover.RenderTransform).X = _s.In;
				((TranslateTransform)_s._hover.RenderTransform).Y = Math.Round(_over * RowH - _s._slide.Value) + 0.5;
			}
		}

		protected override void OnMouseMove(MouseEventArgs e)
		{
			Point p = e.GetPosition(this);
			int now = RowAt(p.Y);
			if (now != _over)
			{
				_over = now;
				Over();
			}
			Cursor = now >= 0 && OnLink(now, p.X) ? Cursors.Hand : Cursors.Arrow;
		}

		private bool OnLink(int row, double at)
		{
			double x = _s.In;
			foreach (SheetColumn c in _s.Columns)
			{
				double wide = _s.WidthOf(c);
				if (at >= x && at < x + wide)
				{
					return c.Group == Link && _s.Source.Text(row, c.Kind).Length > 0;
				}
				x += wide;
			}
			return false;
		}

		protected override void OnMouseLeave(MouseEventArgs e)
		{
			_over = -1;
			Over();
		}

		protected override void OnMouseWheel(MouseWheelEventArgs e)
		{
			e.Handled = true;
			_s._slide.Go(Math.Clamp(_s._slide.Target - e.Delta / 120.0 * 3.0 * RowH, 0.0, _s.Most), MacSprings.Of27.Scroll);
			if (Motion.Enabled)
			{
				Frames.Run(_s.Step);
			}
			else
			{
				_s._slide.Jump(_s._slide.Target);
				_s.Refresh();
			}
		}

		private object? _right;

		protected override void OnMouseDown(MouseButtonEventArgs e)
		{
			_right = null;
			if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right))
			{
				return;
			}
			Focus();
			e.Handled = true;
			Point p = e.GetPosition(this);
			int row = RowAt(p.Y);
			if (row < 0)
			{
				if (!_s.Tree)
				{
					_s.Select(null, false);
				}
				return;
			}
			object key = _s.Source.Key(row);
			if (e.ChangedButton == MouseButton.Right)
			{
				_right = key;
				if (!_s._picked.Contains(key))
				{
					_s.Select(key, false);
				}
				else
				{
					_s._focus = key;
				}
				return;
			}
			if (_s.Tree && _s.Source.Branch(row) != 0 && p.X >= _s.In + Pad + Inward(_s.Source.Depth(row)) - 6.0 && p.X < _s.In + Pad + Inward(_s.Source.Depth(row)) + Arrow)
			{
				_s.Branched?.Invoke(row);
				return;
			}
			_s.Take(row, _s.Tree ? ModifierKeys.None : Keyboard.Modifiers);
			if (OnLink(row, p.X))
			{
				_s.Linked?.Invoke(row);
			}
			else if (e.ClickCount == 2)
			{
				_s.Opened?.Invoke(row);
			}
		}

		protected override void OnMouseUp(MouseButtonEventArgs e)
		{
			if (e.ChangedButton == MouseButton.Right)
			{
				e.Handled = true;
				object? pressed = _right;
				_right = null;
				if (pressed == null || pressed.Equals(_s._focus))   // (not when the row that was pressed could not be chosen)
				{
					_s.OpenMenu();
				}
			}
		}

		protected override void OnKeyDown(KeyEventArgs e)
		{
			int count = _s.Source.Count, at = _s._focus == null ? -1 : _s.Source.IndexOf(_s._focus), page = Math.Max(1, (int)(ActualHeight / RowH) - 1), to;
			bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
			if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0)
			{
				return;
			}
			switch (e.Key)
			{
			case Key.Down: to = at + 1; break;
			case Key.Up: to = Math.Max(0, at - 1); break;
			case Key.PageDown: to = at + page; break;
			case Key.PageUp: to = Math.Max(0, at - page); break;
			case Key.Home: to = 0; break;
			case Key.End: to = count - 1; break;
			case Key.Enter when at >= 0: e.Handled = true; _s.Opened?.Invoke(at); return;
			case Key.Left or Key.Right when _s.Tree && at >= 0:
				e.Handled = true;
				int branch = _s.Source.Branch(at);
				if (branch == (e.Key == Key.Left ? 2 : 1))
				{
					_s.Branched?.Invoke(at);
					return;
				}
				if (e.Key == Key.Right)
				{
					to = branch == 2 ? at + 1 : at;
					break;
				}
				int deep = _s.Source.Depth(at);
				for (to = at; to > 0 && _s.Source.Depth(to) >= deep && deep > 0;)
				{
					to--;
				}
				break;
			case Key.C when ctrl && _s.Copied != null: e.Handled = true; _s.Copied(); return;
			case Key.A when ctrl && !_s.Tree && count <= 50000:
				e.Handled = true;
				for (int i = 0; i < count; i++)
				{
					_s._picked.Add(_s.Source.Key(i));
				}
				InvalidateVisual();
				_s.Chosen?.Invoke();
				return;
			case Key.Apps: e.Handled = true; _s.OpenMenu(); return;
			default: return;
			}
			e.Handled = true;
			if (count > 0)
			{
				to = Math.Clamp(to, 0, count - 1);
				if (to != at || _s._picked.Count != 1)
				{
					_s.Take(to, _s.Tree ? ModifierKeys.None : Keyboard.Modifiers & ModifierKeys.Shift);
				}
				_s.Show(to);
			}
		}

		// Letters go to the next row that begins with them.
		protected override void OnTextInput(TextCompositionEventArgs e)
		{
			if (e.Text.Length == 0 || char.IsControl(e.Text[0]))
			{
				return;
			}
			e.Handled = true;
			bool again = Environment.TickCount64 - _typedAt < 900L;
			(_typed, _typedAt) = ((again ? _typed : "") + e.Text, Environment.TickCount64);
			int count = _s.Source.Count, from = _s._focus == null ? -1 : _s.Source.IndexOf(_s._focus), kind = _s.Columns[0].Kind;
			from = Math.Max(0, _typed.Length > 1 ? from : from + 1);
			for (int i = 0; i < count; i++)
			{
				int row = (from + i) % count;
				if (_s.Source.Text(row, kind).StartsWith(_typed, StringComparison.CurrentCultureIgnoreCase))
				{
					_s.Take(row, ModifierKeys.None);
					_s.Show(row);
					return;
				}
			}
		}

		// The whole text of what is cut.
		private void Tip(object sender, ToolTipEventArgs e)
		{
			Point p = Mouse.GetPosition(this);
			int row = RowAt(p.Y);
			double x = _s.In;
			for (int c = 0; row >= 0 && c < _s.Columns.Count; c++)
			{
				double wide = _s.WidthOf(_s.Columns[c]);
				if (p.X >= x && p.X < x + wide)
				{
					string text = _s.Source.Text(row, _s.Columns[c].Kind);
					double room = Math.Min(wide, ActualWidth - (_s.Long ? BarRoom : _s.In) - x) - 2.0 * Pad - (c == 0 ? Inward(_s.Source.Depth(row)) + (_s.Tree ? Arrow : 0.0) + (_s.Source.Icons ? Pic : 0.0) : 0.0);
					bool cut = text.Length > 0 && new OneLine(text.Length > 600 ? text.Substring(0, 600) : text, _s._look.Face, 13.0, _s._look.Ink, _s._dpi).Width > room;
					string? hint = _s.Hint?.Invoke(row, _s.Columns[c].Kind);
					if (cut || hint != null)
					{
						text = cut ? text.Length > 1200 ? text.Substring(0, 1200) + "…" : text : "";
						ToolTip = new TextBlock { Text = hint == null ? text : cut ? text + "\n" + hint : hint, TextWrapping = TextWrapping.Wrap, MaxWidth = 560.0 };
						return;
					}
				}
				x += wide;
			}
			e.Handled = true;
		}
	}

	internal void Take(int row, ModifierKeys keys)
	{
		object key = Source.Key(row);
		int from = _anchor == null ? -1 : Source.IndexOf(_anchor);
		if ((keys & ModifierKeys.Shift) != 0 && from >= 0)
		{
			_picked.Clear();
			for (int i = Math.Min(from, row); i <= Math.Max(from, row); i++)
			{
				_picked.Add(Source.Key(i));
			}
		}
		else if ((keys & ModifierKeys.Control) != 0)
		{
			if (!_picked.Remove(key))
			{
				_picked.Add(key);
			}
			_anchor = key;
		}
		else
		{
			_picked.Clear();
			_picked.Add(key);
			_anchor = key;
		}
		_focus = _picked.Contains(key) ? key : _picked.FirstOrDefault();
		Redraw();
		Chosen?.Invoke();
	}

	private void OpenMenu()
	{
		if (Menu?.Invoke() is ContextMenu m && m.Items.Count > 0)
		{
			m.PlacementTarget = this;
			m.IsOpen = true;
		}
	}

	private sealed class Head : FrameworkElement
	{
		private readonly RegSheet _s;

		private SheetColumn? _sizing, _pressed, _over;

		private double _from, _width;

		internal Head(RegSheet s)
		{
			_s = s;
			ClipToBounds = true;
		}

		protected override void OnRender(DrawingContext dc)
		{
			double w = ActualWidth, h = ActualHeight, x = _s.In;
			FilesLook look = _s._look;
			dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
			foreach (SheetColumn c in _s.Columns)
			{
				double wide = _s.WidthOf(c);
				bool on = !_s.InOrder && c.Kind == _s.Sort;
				if (c == _over && !_s.InOrder)
				{
					dc.DrawRoundedRectangle(look.Row, null, new Rect(x, 2.0, Math.Max(0.0, Math.Min(wide, w - _s.In - x) - 2.0), h - 4.0), look.Round, look.Round);
				}
				OneLine l = _s.Line(on ? c.Title + (_s.Up ? "  ↑" : "  ↓") : c.Title, wide - 2.0 * Pad, on ? 20 : 21, on ? look.Ink : look.Ink2, 12.0);
				l.Draw(dc, Math.Round(c.Right ? x + wide - Pad - Math.Min(wide - 2.0 * Pad, l.Width) : x + Pad), Math.Round((h - l.Height) / 2.0));
				x += wide;
				if (c != _s.Columns[^1])
				{
					dc.DrawRectangle(look.Line, null, new Rect(Math.Round(x) - 1.0, 7.0, 1.0, h - 14.0));
				}
			}
			dc.DrawRectangle(look.Line, null, new Rect(0.0, h - 1.0, w, 1.0));
		}

		private (SheetColumn? Edge, SheetColumn? In) At(double at)
		{
			double x = _s.In;
			SheetColumn? edge = null, inside = null;
			foreach (SheetColumn c in _s.Columns)
			{
				double wide = _s.WidthOf(c);
				inside = at >= x && at < x + wide ? c : inside;
				x += wide;
				edge = Math.Abs(at - x) < 5.0 && c != _s.Columns[^1] ? c : edge;
			}
			return (edge, inside);
		}

		protected override void OnMouseMove(MouseEventArgs e)
		{
			double x = e.GetPosition(this).X;
			if (_sizing != null)
			{
				// (the one that takes what is left gets or gives; when it is the one that is drawn, its neighbour does)
				SheetColumn c = _sizing.Stretch ? _s.Columns[_s.Columns.IndexOf(_sizing) + 1] : _sizing;
				c.Width = Math.Clamp(_width + (c == _sizing ? x - _from : _from - x), 40.0, Math.Max(40.0, ActualWidth - 80.0));
				_s._lines.Clear();
				_s.Refresh();
				return;
			}
			(SheetColumn? edge, SheetColumn? over) = At(x);
			Cursor = edge != null ? Cursors.SizeWE : Cursors.Arrow;
			over = edge != null ? null : over;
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
			e.Handled = true;
			_from = e.GetPosition(this).X;
			(SheetColumn? edge, SheetColumn? inside) = At(_from);
			if (edge != null)
			{
				SheetColumn c = edge.Stretch ? _s.Columns[_s.Columns.IndexOf(edge) + 1] : edge;
				if (e.ClickCount == 2)
				{
					double most = 40.0;
					for (int i = (int)(_s._slide.Value / RowH), n = 0; i < _s.Source.Count && n < 60; i++, n++)
					{
						most = Math.Max(most, new OneLine(_s.Source.Text(i, c.Kind), _s._look.Face, 13.0, _s._look.Ink, _s._dpi).Width + (c == _s.Columns[0] && _s.Source.Icons ? Pic : 0.0));
					}
					c.Width = Math.Clamp(Math.Ceiling(most) + 2.0 * Pad + 2.0, 40.0, 900.0);
					_s.Refresh();
					_s.Changed?.Invoke();
					return;
				}
				(_sizing, _width) = (edge, c.Width);
			}
			else
			{
				_pressed = inside;
			}
			CaptureMouse();
		}

		protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
		{
			e.Handled = true;
			SheetColumn? c = _pressed;
			bool sized = _sizing != null;
			_sizing = _pressed = null;
			ReleaseMouseCapture();
			if (sized)
			{
				_s.Changed?.Invoke();
			}
			else if (c != null && !_s.InOrder && At(e.GetPosition(this).X).In == c)
			{
				_s.SortBy(c.Kind);
			}
		}
	}

	internal void SortBy(int kind)
	{
		Up = Sort != kind || !Up;
		Sort = kind;
		Sorted?.Invoke();
		Changed?.Invoke();
		_head.InvalidateVisual();
	}
}
