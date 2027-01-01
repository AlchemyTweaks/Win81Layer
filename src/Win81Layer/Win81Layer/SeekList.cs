#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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

// The results, in the look of the windows of files. One element draws the rows that are on the screen and knows only those: three
// million hits cost what thirty cost. What is chosen is a bit for each file, so all of them can be chosen too.
internal sealed class SeekList : Grid
{
	internal sealed class Column
	{
		internal SeekSort Is;
		internal string Title = "";
		internal double Width, Usual;   // Width 0: by itself (the name shares what is left with the folder)
		internal bool Right;
	}

	// A row that is on the screen, or was a moment ago.
	internal sealed class Row
	{
		internal int Number;
		internal FileEntry E = null!;
		internal string Size = "", When = "", Kind = "";
		internal bool Sure;
		internal (int At, int Length)[] Marks = Array.Empty<(int, int)>();
	}

	private const double Pad = 8.0, Pic = 24.0, BarRoom = 12.0;

	internal readonly List<Column> Columns = new List<Column>
	{
		new Column { Is = SeekSort.Name, Title = "Name", Usual = 1.0 },
		new Column { Is = SeekSort.Folder, Title = "Folder" },
		new Column { Is = SeekSort.Size, Title = "Size", Width = 84.0, Usual = 84.0, Right = true },
		new Column { Is = SeekSort.Changed, Title = "Changed", Width = 134.0, Usual = 134.0 },
		new Column { Is = SeekSort.Kind, Title = "Kind", Width = 160.0, Usual = 160.0 }
	};

	internal SeekSort Sort;

	internal bool Down;

	internal string Nothing = "";

	internal Action? Sorted, Chosen, Opened, Up, Dragged;   // Up: the keyboard leaves it at the top

	internal Action<List<int>>? Unsure;   // these are on the screen, and their size and date are not sure or their kind has no word yet

	internal Func<ContextMenu?>? Menu;

	private readonly FilesLook _look;

	private readonly Body _body;

	private readonly Head _head;

	private readonly Border _hover;

	private readonly ScrollBar _bar;

	private readonly Spring _slide = new Spring(0.0, 0.17, 1.0, 0.4);

	private readonly FilePictures _pictures;

	private readonly Brush _mark, _markOn;

	internal readonly double RowH;

	private SeekEngine.View? _v;

	private bool _setting;

	private double _dpi = 1.0;

	private readonly Dictionary<int, Row> _rows = new Dictionary<int, Row>();

	private readonly Dictionary<(string, int, int), OneLine> _lines = new Dictionary<(string, int, int), OneLine>();

	private readonly HashSet<int> _asked = new HashSet<int>();

	internal SeekList(FilesLook look)
	{
		_look = look;
		RowH = Math.Max(24.0, look.RowH);
		_mark = Wash(look.Pal.HighContrast ? (byte)0 : look.Dark ? (byte)0x4C : (byte)0x3A, (look.Accent as SolidColorBrush)?.Color ?? Colors.Gray);
		_markOn = look.PickedInk == look.Ink ? _mark : Wash(look.Pal.HighContrast ? (byte)0 : (byte)0x3C, Colors.White);
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		ClipToBounds = true;
		RowDefinitions.Add(new RowDefinition { Height = new GridLength(28.0) });
		RowDefinitions.Add(new RowDefinition());
		_head = new Head(this);
		_body = new Body(this);
		_hover = new Border { Height = RowH - 1.0, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Background = look.Row, BorderBrush = look.RowEdge?.Brush, BorderThickness = new Thickness(look.RowEdge != null ? 1.0 : 0.0), CornerRadius = new CornerRadius(look.Round), IsHitTestVisible = false, Visibility = Visibility.Hidden, RenderTransform = new TranslateTransform() };
		_bar = Sheet.Bar(true);
		_bar.SmallChange = RowH;
		_bar.Resources[SystemParameters.VerticalScrollBarButtonHeightKey] = 56.0;   // (the thumb is never shorter than half of it: here it would be a dot)
		SetRow(_body, 1);
		SetRow(_hover, 1);
		SetRow(_bar, 1);
		Children.Add(_hover);
		Children.Add(_body);
		Children.Add(_head);
		Children.Add(_bar);
		_bar.ValueChanged += delegate
		{
			if (!_setting)
			{
				_slide.Jump(_bar.Value);
				Redraw();
			}
		};
		_body.SizeChanged += delegate { Measure(); };
		_pictures = new FilePictures(Dispatcher, delegate { _body.InvalidateVisual(); });
	}

	private static Brush Wash(byte a, Color c)
	{
		SolidColorBrush b = new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B));
		b.Freeze();
		return b;
	}

	// The window is made anew or closes: nothing is held any more.
	internal void Close()
	{
		_pictures.Close();
		Frames.Stop(Step);
		_v?.Dispose();
		_v = null;
		_rows.Clear();
		_lines.Clear();
	}

	// ----- what the window uses

	internal SeekEngine.View? V => _v;

	internal int Count => _v?.Count ?? 0;

	internal UIElement Keys => _body;

	internal bool HasKeys => _body.IsKeyboardFocused;

	internal bool Editing => _edit != null;

	// Where the words that stand in the place of rows are over (two lines of them).
	internal double BelowWords => 28.0 + WordsAt(_body.ActualHeight) + 56.0;

	private static double WordsAt(double h) => Math.Max(12.0, Math.Min(h / 2.0 - 30.0, 110.0));

	internal double Place
	{
		get => _slide.Target;
		set => _slide.Jump(value);
	}

	// What the engine found, in the place of what was shown. The same search: what one looks at stays where it is.
	internal void Show(SeekEngine.View v, bool same)
	{
		SeekEngine.View? old = _v;
		int first = -1;
		double off = 0.0;
		bool other = old != null && !ReferenceEquals(old.Base, v.Base);
		if (same && old != null && !other && _slide.Value > 0.5)
		{
			int row = (int)(_slide.Value / RowH);
			first = row < old.Count ? old.At(row) : -1;
			off = _slide.Value - row * RowH;
		}
		if (other)
		{
			_picks.To(old!.Base, v.Base);
			(_focus, _anchor) = (Anew(old.Base, v.Base, _focus), Anew(old.Base, v.Base, _anchor));
			_body.First = Anew(old.Base, v.Base, _body.First);
			_rows.Clear();
			_asked.Clear();
			_loose = true;
		}
		if (old == null || !ReferenceEquals(old.Marks, v.Marks))
		{
			_rows.Clear();
		}
		if (!v.Live)
		{
			_asked.Clear();   // (what was asked for may have been cut short by this search)
		}
		_v = v;
		old?.Dispose();
		if (v.First == null && _loose)
		{
			Tidy(v);
		}
		if (first >= 0 && _slide.Resting && v.RowOf(first) is int now and >= 0)
		{
			_slide.Jump(Math.Clamp(now * RowH + off, 0.0, Most));
		}
		Measure();
		Redraw();
		_head.InvalidateVisual();
	}

	private bool _loose;   // something chosen was written or has another name: it may not be among what is shown any more

	// What is not in the list any more is not chosen either: nothing that cannot be seen is opened or deleted.
	private void Tidy(SeekEngine.View v)
	{
		_loose = false;
		int had = _picks.Count;
		if (had is > 0 and <= 8)
		{
			foreach (int r in _picks.All().ToArray())
			{
				if (v.RowOf(r) < 0)
				{
					_picks.Remove(r);
				}
			}
		}
		else if (had > 0)
		{
			List<int> still = new List<int>();
			for (int i = 0; i < v.Count; i++)
			{
				if (v.At(i) is int r and >= 0 && _picks.Has(r))
				{
					still.Add(r);
				}
			}
			if (still.Count < had)
			{
				_picks.Clear();
				still.ForEach(r => _picks.Add(r));
			}
		}
		_focus = _focus >= 0 && v.RowOf(_focus) < 0 ? -1 : _focus;
		_anchor = _anchor >= 0 && v.RowOf(_anchor) < 0 ? -1 : _anchor;
		if (_picks.Count != had)
		{
			Chosen?.Invoke();
		}
	}

	// The same file in lists that were opened anew. Its number alone does not tell: the drive gives the number of a file that is gone to a new one soon.
	internal static int Anew(SeekBase from, SeekBase to, int r)
	{
		if (r < 0 || Array.Find(to.Drives, d => d.Letter == from.DriveOf(r).Letter) is not SeekBase.Drive d)
		{
			return -1;
		}
		int n = to.Number(d, from.Rec(r));
		return n >= 0 && to.Parent(n) == from.Parent(r) && to.Raw(n).SequenceEqual(from.Raw(r)) ? n : -1;
	}

	// Files that went, came, or were written: what is known of them is not true any more.
	internal void Changed(SeekBase.News news)
	{
		if (news.Folders)
		{
			_rows.Clear();
		}
		bool picks = false;
		foreach (int r in news.Gone)
		{
			_rows.Remove(r);
			int now = news.Now.GetValueOrDefault(r, -1);
			if (_picks.Remove(r))
			{
				picks = true;
				if (now >= 0)
				{
					_picks.Add(now);
				}
			}
			_loose |= now >= 0 && (_picks.Has(now) || _focus == r || _anchor == r);
			_focus = _focus == r ? now : _focus;
			_anchor = _anchor == r ? now : _anchor;
			_body.First = _body.First == r ? now : _body.First;
		}
		foreach (int r in news.Written)
		{
			_rows.Remove(r);
			_asked.Remove(r);
			_loose |= _picks.Has(r) || _focus == r || _anchor == r;
		}
		_loose |= news.Folders && _picks.Count > 0;   // (a folder with another name: what is in it has another path)
		Redraw();
		if (picks)
		{
			Chosen?.Invoke();
		}
	}

	internal void Known()
	{
		_rows.Clear();
		Redraw();
	}

	internal void Top() => _slide.Jump(0.0);

	internal void Show(int row)
	{
		double h = _body.ActualHeight;
		if (row < 0 || h < RowH)
		{
			return;
		}
		double y = row * RowH, top = _slide.Target;
		if (y < top || y + RowH > top + h)
		{
			_slide.Jump(Math.Clamp(y < top ? y : y + RowH - h, 0.0, Most));
		}
		Measure();
		Redraw();
	}

	internal string Layout
	{
		get => string.Join(",", Columns.Where(c => c.Width > 0.0).Select(c => c.Is + ":" + Math.Round(c.Width).ToString(CultureInfo.InvariantCulture)));
		set
		{
			foreach (string p in value.Split(','))
			{
				string[] kw = p.Split(':');
				if (kw.Length == 2 && Enum.TryParse(kw[0], out SeekSort kind) && double.TryParse(kw[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out double wide) && Columns.Find(c => c.Is == kind && c.Usual > 0.0) is Column c)
				{
					c.Width = Math.Clamp(wide, 40.0, 1200.0);
				}
			}
		}
	}

	// ----- what is chosen

	private readonly SeekPicks _picks = new SeekPicks();

	private int _focus = -1, _anchor = -1;

	internal SeekPicks Picks => _picks;

	internal int Focus_ => _focus;

	internal void PickNone()
	{
		if (_picks.Count > 0 || _focus >= 0)
		{
			_picks.Clear();
			(_focus, _anchor) = (-1, -1);
			Redraw();
			Chosen?.Invoke();
		}
	}

	internal void PickAll()
	{
		if (_v is not { First: null } v)
		{
			return;   // (a moment later, when all are in order)
		}
		for (int i = 0; i < v.Count; i++)
		{
			_picks.Add(v.At(i));
		}
		_focus = _focus < 0 && v.Count > 0 ? v.At(0) : _focus;
		Redraw();
		Chosen?.Invoke();
	}

	internal void Take(int row, bool shift, bool ctrl)
	{
		if (_v is not SeekEngine.View v || row < 0 || row >= v.Count || v.At(row) is not (int r and >= 0))
		{
			return;
		}
		int from = shift && _anchor >= 0 ? v.RowOf(_anchor) : -1;
		if (from >= 0)
		{
			if (!ctrl)
			{
				_picks.Clear();
			}
			for (int i = Math.Min(from, row); i <= Math.Max(from, row); i++)
			{
				if (v.At(i) is int n and >= 0)
				{
					_picks.Add(n);
				}
			}
		}
		else
		{
			if (!ctrl)
			{
				_picks.Clear();
				_picks.Add(r);
			}
			else if (!_picks.Remove(r))
			{
				_picks.Add(r);
			}
			_anchor = r;
		}
		_focus = r;
		Redraw();
		Chosen?.Invoke();
	}

	// The chosen ones in the order they are shown in; most: no more than these.
	internal List<int> Picked(int most = int.MaxValue)
	{
		List<int> all = new List<int>();
		if (_v is SeekEngine.View v && _picks.Count > 0)
		{
			if (_picks.Count == 1 && _focus >= 0 && _picks.Has(_focus))
			{
				if (v.First != null || v.RowOf(_focus) >= 0)
				{
					all.Add(_focus);
				}
				return all;
			}
			for (int i = 0; i < v.Count && all.Count < Math.Min(most, _picks.Count); i++)
			{
				if (v.At(i) is int r and >= 0 && _picks.Has(r))
				{
					all.Add(r);
				}
			}
		}
		return all;
	}

	// ----- sizes

	private double Most => Math.Max(0.0, Count * RowH + 4.0 - _body.ActualHeight);

	private double In => _look.Kind switch { StyleKind.Mac => 6.0, StyleKind.Windows11 => 4.0, _ => 2.0 };

	private bool Long => Most > 0.0;

	// What fits beside each other: in a small window the last columns are left out before the names are cut.
	private List<(Column C, double X, double Wide)> Places()
	{
		double room = Math.Max(60.0, _body.ActualWidth - In - (Long ? BarRoom : In));
		List<Column> show = Columns.ToList();
		double name = Columns[0].Width;
		double Rest() => room - show.Where(c => c.Usual > 0.0 && c != Columns[0]).Sum(c => c.Width);
		foreach (Column c in new[] { Columns[4], Columns[3], Columns[2] })
		{
			if (Rest() < 330.0)
			{
				show.Remove(c);
			}
		}
		if (Rest() < 250.0)
		{
			show.Remove(Columns[1]);
			name = Rest();
		}
		else
		{
			name = Math.Min(name > 0.0 ? name : Math.Clamp(Rest() * 0.5, 170.0, 520.0), Rest() - 120.0);
		}
		List<(Column, double, double)> all = new List<(Column, double, double)>();
		double x = In;
		foreach (Column c in show)
		{
			double wide = c == Columns[0] ? name : c == Columns[1] ? Rest() - name : c.Width;
			all.Add((c, x, wide));
			x += wide;
		}
		return all;
	}

	internal List<(SeekSort, double)> QaPlaces => Places().Select(p => (p.C.Is, p.Wide)).ToList();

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
			_body.InvalidateVisual();
		}
		(_bar.Maximum, _bar.ViewportSize, _bar.LargeChange, _bar.Value) = (most, h, Math.Max(RowH, h - RowH), _slide.Value);
		_bar.Visibility = most > 0.0 ? Visibility.Visible : Visibility.Collapsed;
		_setting = false;
		_head.InvalidateVisual();
	}

	internal void Redraw()
	{
		_body.InvalidateVisual();
		_body.Over();
	}

	private bool Step(double dt)
	{
		bool more = _slide.Step(dt);
		_setting = true;
		_bar.Value = _slide.Value;
		_setting = false;
		Redraw();
		return more;
	}

	protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
	{
		base.OnDpiChanged(oldDpi, newDpi);
		_lines.Clear();
		Redraw();
	}

	// ----- one row

	internal Row? Of(int number)
	{
		if (_rows.TryGetValue(number, out Row? row))
		{
			return row;
		}
		SeekBase b = _v!.Base;
		if (b.Way(b.DriveOf(number), b.Parent(number)) is not string way)
		{
			return null;
		}
		if (_rows.Count > 600)
		{
			_rows.Clear();
		}
		SeekVolume.Seen seen = b.Fact(number, out bool sure);
		byte kind = b.Kind(number);
		bool folder = (kind & NamesFile.Dir) != 0;
		string name = b.Name(number);
		string? word = folder ? "Folder" : SeekSearch.KindNow(SeekSearch.Ending(name));
		DateTime when = seen.When == 0u ? default : SeekVolume.Time(seen.When);
		row = new Row
		{
			Number = number,
			E = new FileEntry { In = way, Name = name, Shown = name, Is = (folder ? FileAttributes.Directory : FileAttributes.Normal) | ((kind & NamesFile.Hidden) != 0 ? FileAttributes.Hidden : 0), Size = seen.Size, Changed = when },
			Size = folder || seen.When == 0u ? "" : QuickLookFile.Size(seen.Size),
			When = seen.When == 0u ? "" : FileReader.Date(when),
			Kind = word ?? "",
			Sure = sure && word != null,
			Marks = _mark == null ? Array.Empty<(int, int)>() : MarksIn(name)
		};
		_rows[number] = row;
		return row;
	}

	private string[]? _words;

	private List<byte[]>? _wordsOf;

	// Where the words that were typed are in the name.
	private (int, int)[] MarksIn(string name)
	{
		if (!ReferenceEquals(_wordsOf, _v!.Marks))
		{
			_wordsOf = _v.Marks;
			_words = _v.Marks.Select(Encoding.UTF8.GetString).Where(w => w.Length > 0).ToArray();
		}
		if (_words!.Length == 0)
		{
			return Array.Empty<(int, int)>();
		}
		string simple = NameQuery.Fold(name);
		List<(int At, int Length)> all = new List<(int, int)>();
		if (simple.Length == name.Length)
		{
			foreach (string w in _words)
			{
				int at = simple.IndexOf(w, StringComparison.Ordinal);
				if (at >= 0 && !all.Any(m => at < m.At + m.Length && m.At < at + w.Length))
				{
					all.Add((at, w.Length));
				}
			}
		}
		return all.ToArray();
	}

	private OneLine Line(string text, double width, int ink, Brush brush, double size)
	{
		(string, int, int) k = (text, (int)width, ink + (int)(size * 2.0) * 32);
		if (!_lines.TryGetValue(k, out OneLine? l))
		{
			if (_lines.Count > 1500)
			{
				_lines.Clear();
			}
			_lines[k] = l = new OneLine(text, _look.Face, size, brush, _dpi, Math.Max(8.0, width));
		}
		return l;
	}

	// C:\a\b\c as C:\…\b\c when there is no room for all of it: the end says more than the beginning.
	private string Fitting(string way, double room)
	{
		if (way.Length * 4.6 < room || way.Count(c => c == '\\') < 2)
		{
			return way;
		}
		bool Fits(string s) => new OneLine(s, _look.Face, 12.5, _look.Ink, _dpi).Width <= room - 2.0;
		(string, int, int) k = (way, (int)room, -1);
		if (_ways.TryGetValue(k, out string? fits))
		{
			return fits;
		}
		if (_ways.Count > 1500)
		{
			_ways.Clear();
		}
		fits = way;
		if (!Fits(way))
		{
			int from = way.IndexOf('\\');
			do
			{
				from = way.IndexOf('\\', from + 1);
				fits = from < 0 ? "…" + way.Substring(way.LastIndexOf('\\')) : way.Substring(0, 3) + "…" + way.Substring(from);
			}
			while (from >= 0 && !Fits(fits));
		}
		_ways[k] = fits;
		return fits;
	}

	private readonly Dictionary<(string, int, int), string> _ways = new Dictionary<(string, int, int), string>();

	// ----- the rows

	private sealed class Body : FrameworkElement
	{
		private readonly SeekList _s;

		private int _over = -1;

		internal Body(SeekList s)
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

		private sealed class Peer(Body b) : FrameworkElementAutomationPeer(b)
		{
			protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Table;

			protected override string GetNameCore()
			{
				SeekList s = ((Body)Owner)._s;
				string now = s._v != null && s._focus >= 0 && s._v.Base.Alive(s._focus) && s.Of(s._focus) is Row r ? ": " + string.Join(", ", new[] { r.E.Name, r.E.In, r.Size, r.When, r.Kind }.Where(t => t.Length > 0)) : "";
				return "Results, " + s.Count + " files" + now;
			}
		}

		protected override void OnRender(DrawingContext dc)
		{
			double w = ActualWidth, h = ActualHeight, top = _s._slide.Value;
			dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
			_s._dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
			FilesLook look = _s._look;
			if (_s._v is not { Count: > 0 } v)
			{
				double y = WordsAt(h);
				foreach (string line in _s.Nothing.Split('\n'))
				{
					foreach (OneLine l in OneLine.Wrap(line, look.Face, 13.0, look.Ink2, _s._dpi, Math.Max(60.0, w - 48.0), 4))
					{
						l.Draw(dc, Math.Round((w - l.Width) / 2.0), Math.Round(y));
						y += l.Height + 4.0;
					}
				}
				return;
			}
			double inside = _s.In, right = _s.Long ? BarRoom : inside, wide = Math.Max(0.0, w - inside - right), round = look.Round, rowH = _s.RowH;
			bool keys = IsKeyboardFocused;
			List<(Column C, double X, double Wide)> places = _s.Places();
			List<int>? unsure = null;
			int px = (int)Math.Round(16.0 * _s._dpi);
			_s._pictures.Begin();
			for (int i = Math.Max(0, (int)(top / rowH)); i < v.Count; i++)
			{
				double y = Math.Round(i * rowH - top);
				if (y >= h)
				{
					break;
				}
				int n = v.At(i);
				if (n < 0 || !v.Base.Alive(n) || _s.Of(n) is not Row row)
				{
					continue;
				}
				if (!row.Sure && _s._asked.Add(n))
				{
					(unsure ??= new List<int>()).Add(n);
				}
				bool on = _s._picks.Has(n);
				if (on)
				{
					Pen? edge = keys ? look.PickedEdge : look.FarEdge;
					Rect box = new Rect(inside, y + 0.5, wide, rowH - 1.0);
					dc.DrawRoundedRectangle(keys ? look.Picked : look.PickedFar, edge, edge == null ? box : new Rect(box.X + 0.5, box.Y, Math.Max(0.0, box.Width - 1.0), box.Height), round, round);
				}
				bool white = on && keys;
				Brush ink = white ? look.PickedInk : look.Ink, quiet = white ? look.PickedInk2 : look.Ink2;
				bool faint = row.E.Hidden;
				if (faint)
				{
					dc.PushOpacity(0.62);
				}
				foreach ((Column c, double x, double broad) in places)
				{
					double from = x + Pad, room = broad - 2.0 * Pad;
					string text = c.Is switch { SeekSort.Name => row.E.Name, SeekSort.Folder => row.E.In, SeekSort.Size => row.Size, SeekSort.Changed => row.When, _ => row.Kind };
					if (c.Is == SeekSort.Name)
					{
						if (_s._pictures.Of(row.E, px) is ImageSource pic)
						{
							dc.DrawImage(pic, new Rect(Math.Round(from), Math.Round(y + (rowH - 16.0) / 2.0), 16.0, 16.0));
						}
						(from, room) = (from + Pic, room - Pic);
					}
					if (text.Length == 0 || room < 8.0)
					{
						continue;
					}
					text = c.Is == SeekSort.Folder ? _s.Fitting(text, room) : text;
					bool first = c.Is == SeekSort.Name;
					OneLine l = _s.Line(text, room, (first ? 1 : 0) + (on ? white ? 8 : 4 : 0), first ? ink : quiet, first ? 13.0 : 12.5);
					double at = Math.Round(c.Right ? from + room - Math.Min(room, l.Width) : from), down = Math.Round(y + (rowH - l.Height) / 2.0);
					if (first)
					{
						foreach ((int letter, int length) in row.Marks)
						{
							double a = l.To(letter), b = Math.Min(l.Width, l.To(letter + length));
							if (b > a + 1.0)
							{
								dc.DrawRoundedRectangle(white ? _s._markOn : _s._mark, null, new Rect(at + a - 1.0, down, b - a + 2.0, l.Height), 3.0, 3.0);
							}
						}
					}
					l.Draw(dc, at, down);
				}
				if (faint)
				{
					dc.Pop();
				}
			}
			if (unsure != null)
			{
				_s.Unsure?.Invoke(unsure);
			}
		}

		internal int RowAt(double y) => y >= 0.0 && (long)((y + _s._slide.Value) / _s.RowH) is long i && i < _s.Count ? (int)i : -1;

		internal void Over()
		{
			bool on = _over >= 0 && _over < _s.Count && _s._v!.At(_over) is int n && n >= 0 && !_s._picks.Has(n);
			_s._hover.Visibility = on ? Visibility.Visible : Visibility.Hidden;
			if (on)
			{
				_s._hover.Width = Math.Max(0.0, ActualWidth - _s.In - (_s.Long ? BarRoom : _s.In));
				((TranslateTransform)_s._hover.RenderTransform).X = _s.In;
				((TranslateTransform)_s._hover.RenderTransform).Y = Math.Round(_over * _s.RowH - _s._slide.Value) + 0.5;
			}
		}

		private Point? _press;

		internal int First = -1;   // the file of the last single press

		private bool _late;   // the choice waits for the button to come up: it may be the start of a drag of all that is chosen

		private bool _right;

		protected override void OnMouseMove(MouseEventArgs e)
		{
			Point p = e.GetPosition(this);
			if (_press is Point from && e.LeftButton == MouseButtonState.Pressed)
			{
				if (Math.Abs(p.X - from.X) > SystemParameters.MinimumHorizontalDragDistance || Math.Abs(p.Y - from.Y) > SystemParameters.MinimumVerticalDragDistance)
				{
					(_press, _late, _over) = (null, false, -1);
					ReleaseMouseCapture();
					Over();
					_s.Dragged?.Invoke();
				}
				return;
			}
			int now = RowAt(p.Y);
			if (now != _over)
			{
				_over = now;
				Over();
			}
		}

		protected override void OnMouseLeave(MouseEventArgs e)
		{
			_over = -1;
			Over();
		}

		protected override void OnMouseWheel(MouseWheelEventArgs e)
		{
			e.Handled = true;
			_s._slide.Go(Math.Clamp(_s._slide.Target - e.Delta / 120.0 * 3.0 * _s.RowH, 0.0, _s.Most), MacSprings.Of27.Scroll);
			if (Motion.Enabled)
			{
				Frames.Run(_s.Step);
			}
			else
			{
				_s._slide.Jump(_s._slide.Target);
				_s.Measure();
				_s.Redraw();
			}
		}

		protected override void OnMouseDown(MouseButtonEventArgs e)
		{
			if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right))
			{
				return;
			}
			Focus();
			e.Handled = true;
			Point p = e.GetPosition(this);
			int row = RowAt(p.Y), n = row < 0 ? -1 : _s._v!.At(row);
			bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0, ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
			_right = e.ChangedButton == MouseButton.Right;
			if (!_right && e.ClickCount == 2 && !shift && !ctrl)
			{
				_press = null;
				Twice();
				return;
			}
			First = _right ? -1 : n;
			if (n < 0)
			{
				_right = false;
				_s.PickNone();
				return;
			}
			if (_right)
			{
				if (!_s._picks.Has(n))
				{
					_s.Take(row, false, false);
				}
				_s._focus = n;
				return;
			}
			_late = _s._picks.Has(n) && !shift && !ctrl && _s._picks.Count > 1;
			if (!_late)
			{
				_s.Take(row, shift, ctrl);
			}
			_press = p;
			CaptureMouse();
		}

		// The second press of two opens what the first one was on, also when a new file has moved the rows in between.
		private void Twice()
		{
			if (First >= 0 && _s._v is SeekEngine.View v && v.RowOf(First) is int row and >= 0)
			{
				_s.Take(row, false, false);
				_s.Opened?.Invoke();
			}
		}

		internal void QaTwice(int first)
		{
			First = first;
			Twice();
		}

		protected override void OnMouseUp(MouseButtonEventArgs e)
		{
			e.Handled = true;
			if (e.ChangedButton == MouseButton.Left)
			{
				ReleaseMouseCapture();
				if (_late && _press != null)
				{
					_s.Take(_s._v?.RowOf(First) ?? -1, false, false);
				}
				(_press, _late) = (null, false);
			}
			else if (e.ChangedButton == MouseButton.Right && _right)
			{
				_right = false;
				_s.OpenMenu(false);
			}
		}

		protected override void OnKeyDown(KeyEventArgs e)
		{
			if (_s._v is not SeekEngine.View v || (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
			{
				return;
			}
			int at = _s._focus < 0 ? -1 : v.RowOf(_s._focus), page = Math.Max(1, (int)(ActualHeight / _s.RowH) - 1), to;
			bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
			switch (e.Key)
			{
			case Key.Up when at <= 0 && !shift: e.Handled = true; _s.Up?.Invoke(); return;
			case Key.Down: to = at + 1; break;
			case Key.Up: to = at - 1; break;
			case Key.PageDown: to = at + page; break;
			case Key.PageUp: to = at - page; break;
			case Key.Home: to = 0; break;
			case Key.End: to = v.Count - 1; break;
			case Key.Apps: e.Handled = true; _s.OpenMenu(true); return;
			case Key.F10 when shift: e.Handled = true; _s.OpenMenu(true); return;
			case Key.A when ctrl: e.Handled = true; _s.PickAll(); return;
			default: return;
			}
			e.Handled = true;
			if (v.Count > 0)
			{
				to = Math.Clamp(to, 0, v.Count - 1);
				_s.Take(to, shift, false);
				_s.Show(to);
			}
		}

		// The whole text of what is cut.
		private void Tip(object sender, ToolTipEventArgs e)
		{
			Point p = Mouse.GetPosition(this);
			int row = RowAt(p.Y);
			if (row >= 0 && _s._v!.At(row) is int n && n >= 0 && _s._v.Base.Alive(n) && _s.Of(n) is Row r)
			{
				foreach ((Column c, double x, double wide) in _s.Places())
				{
					if (p.X >= x && p.X < x + wide)
					{
						string text = c.Is switch { SeekSort.Name => r.E.Name, SeekSort.Folder => r.E.In, SeekSort.Size => r.Size.Length == 0 ? "" : r.E.Size.ToString("N0") + " bytes", SeekSort.Changed => r.E.Changed == default ? "" : r.E.Changed.ToString("F"), _ => r.Kind };
						double room = wide - 2.0 * Pad - (c.Is == SeekSort.Name ? Pic : 0.0);
						if (c.Is is SeekSort.Size or SeekSort.Changed ? text.Length > 0 : new OneLine(text, _s._look.Face, 13.0, _s._look.Ink, _s._dpi).Width > room)
						{
							ToolTip = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 560.0 };
							return;
						}
					}
				}
			}
			e.Handled = true;
		}
	}

	private void OpenMenu(bool keys)
	{
		if (Menu?.Invoke() is ContextMenu m && m.Items.Count > 0)
		{
			m.PlacementTarget = _body;
			if (keys && _v != null && _focus >= 0)
			{
				double y = _v.RowOf(_focus) * RowH - _slide.Value + RowH;
				(m.Placement, m.HorizontalOffset, m.VerticalOffset) = (PlacementMode.Relative, In + Pad + Pic, Math.Clamp(y, 0.0, _body.ActualHeight));
				m.Closed += Back;
			}
			else
			{
				m.Placement = PlacementMode.MousePoint;
			}
			m.IsOpen = true;
		}

		static void Back(object? sender, RoutedEventArgs e)
		{
			ContextMenu m = (ContextMenu)sender!;
			m.Closed -= Back;
			(m.HorizontalOffset, m.VerticalOffset) = (0.0, 0.0);   // (the menus are kept and used again elsewhere)
		}
	}

	// ----- another name, in place

	private TextBox? _edit;

	internal TextBox? QaEdit => _edit;

	internal void QaTwice(int first) => _body.QaTwice(first);

	internal void Edit(int number, Action<string> done)
	{
		if (_edit != null || !IsVisible || _v is not SeekEngine.View v || v.RowOf(number) is not (int row and >= 0) || Of(number) is not Row r)
		{
			return;
		}
		Show(row);
		(Column _, double x, double wide) = Places()[0];
		x += Pad + Pic;
		wide = Math.Max(160.0, wide - 2.0 * Pad - Pic);
		TextBox box = new TextBox { Template = FileList.PlainTemplate, Text = r.E.Name, Width = wide + 10.0, Height = RowH - 2.0, MinHeight = 0.0, Padding = new Thickness(4.0, 0.0, 2.0, 0.0), FontSize = 13.0, FontFamily = _look.Face.FontFamily, Foreground = _look.Ink, CaretBrush = _look.Ink, Background = _look.Pal.HighContrast ? _look.Page : _look.Dark ? Wash(0xFF, Color.FromRgb(0x2A, 0x2A, 0x2A)) : Brushes.White, BorderBrush = _look.Accent, BorderThickness = new Thickness(1.0), SelectionBrush = _look.Accent, VerticalContentAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(x - 6.0, row * RowH - _slide.Value + 1.0, 0.0, 0.0) };
		AutomationProperties.SetName(box, "New name");
		SetRow(box, 1);
		string was = r.E.Name;
		void End(bool take)
		{
			if (_edit != null)
			{
				_edit = null;
				Children.Remove(box);
				_body.Focus();
				if (take && box.Text.Trim() != was && box.Text.Trim().Length > 0)
				{
					done(box.Text.Trim());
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
		_edit = box;
		Children.Add(box);
		box.Focus();
		int dot = r.E.Folder ? -1 : was.LastIndexOf('.');
		box.Select(0, dot > 0 ? dot : was.Length);
	}

	internal void EndEdit(bool take)
	{
		if (_edit != null)
		{
			_edit.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(_edit)!, 0, take ? Key.Enter : Key.Escape) { RoutedEvent = Keyboard.KeyDownEvent });
		}
	}

	// ----- the heads

	private sealed class Head : FrameworkElement
	{
		private readonly SeekList _s;

		private Column? _sizing, _pressed, _over;

		private double _from, _width;

		private bool _turned;   // the line that is dragged is at the left of its column: further right makes it smaller

		internal Head(SeekList s)
		{
			_s = s;
			ClipToBounds = true;
			ToolTip = "Click to sort, again for the other way round, a third time for the best first";
			ToolTipService.SetInitialShowDelay(this, 900);
			AutomationProperties.SetName(this, "Columns");
		}

		protected override void OnRender(DrawingContext dc)
		{
			double w = ActualWidth, h = ActualHeight;
			FilesLook look = _s._look;
			dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
			_s._dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
			List<(Column C, double X, double Wide)> places = _s.Places();
			for (int i = 0; i < places.Count; i++)
			{
				(Column c, double x, double wide) = places[i];
				bool on = c.Is == _s.Sort;
				if (c == _over)
				{
					dc.DrawRoundedRectangle(look.Row, null, new Rect(x, 2.0, Math.Max(0.0, wide - 2.0), h - 4.0), look.Round, look.Round);
				}
				OneLine l = _s.Line(on ? c.Title + (_s.Down ? "  ↓" : "  ↑") : c.Title, wide - 2.0 * Pad, on ? 20 : 21, on ? look.Ink : look.Ink2, 12.0);
				l.Draw(dc, Math.Round(c.Right ? x + wide - Pad - Math.Min(wide - 2.0 * Pad, l.Width) : x + Pad), Math.Round((h - l.Height) / 2.0));
				if (i < places.Count - 1)
				{
					dc.DrawRectangle(look.Line, null, new Rect(Math.Round(x + wide) - 1.0, 7.0, 1.0, h - 14.0));
				}
			}
			dc.DrawRectangle(look.Line, null, new Rect(0.0, h - 1.0, w, 1.0));
		}

		private (Column? Edge, bool Turned, Column? In) At(double at)
		{
			List<(Column C, double X, double Wide)> places = _s.Places();
			Column? edge = null, inside = null;
			bool turned = false;
			for (int i = 0; i < places.Count; i++)
			{
				(Column c, double x, double wide) = places[i];
				inside = at >= x && at < x + wide ? c : inside;
				if (i < places.Count - 1 && Math.Abs(at - x - wide) < 5.0)
				{
					(edge, turned) = c.Usual > 0.0 && i == 0 ? (c, false) : (places[i + 1].C, true);   // (what is behind the folders grows to the left)
				}
			}
			return (edge, turned, inside);
		}

		protected override void OnMouseMove(MouseEventArgs e)
		{
			double x = e.GetPosition(this).X;
			if (_sizing != null)
			{
				_sizing.Width = Math.Clamp(_width + (_turned ? _from - x : x - _from), 60.0, Math.Max(60.0, ActualWidth - 200.0));
				_s._ways.Clear();
				_s.Measure();
				_s.Redraw();
				return;
			}
			(Column? edge, _, Column? over) = At(x);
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
			(Column? edge, bool turned, Column? inside) = At(_from);
			if (edge != null)
			{
				if (e.ClickCount == 2)
				{
					edge.Width = edge == _s.Columns[0] ? 0.0 : edge.Usual;
					_s.Measure();
					_s.Redraw();
					_s.Sized?.Invoke();
					return;
				}
				(_sizing, _turned, _width) = (edge, turned, _s.Places().First(p => p.C == edge).Wide);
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
			Column? c = _pressed;
			bool sized = _sizing != null;
			_sizing = _pressed = null;
			ReleaseMouseCapture();
			if (sized)
			{
				_s.Sized?.Invoke();
			}
			else if (c != null && At(e.GetPosition(this).X).In == c)
			{
				_s.SortBy(c.Is);
			}
		}
	}

	// What is chosen goes to another program or folder by the mouse.
	internal void DragOut(string[] paths, IEnumerable<int> first) => FilesDrag.Begin(_body, _look, paths, first.Select(Of).Where(r => r != null).Select(r => _pictures.Of(new FileEntry { In = r!.E.In, Name = r.E.Name, Shown = r.E.Shown, Is = r.E.Is, Size = r.E.Size, Changed = r.E.Changed }, 48) ?? r.E.Picture).ToList());

	// The same window in another dress: what was shown and chosen stays.
	internal void Follow(SeekList old)
	{
		(Sort, Down, _focus, _anchor) = (old.Sort, old.Down, old._focus, old._anchor);
		foreach (int r in old._picks.All())
		{
			_picks.Add(r);
		}
		if (old._v != null)
		{
			_v = old._v.Hold();
		}
		_slide.Jump(old._slide.Target);
	}

	internal Action? Sized;

	// The largest and the newest first; the names from A. A third time: no column, the best first.
	internal void SortBy(SeekSort kind)
	{
		bool first = kind is SeekSort.Size or SeekSort.Changed;
		if (Sort != kind)
		{
			(Sort, Down) = (kind, first);
		}
		else if (Down == first)
		{
			Down = !first;
		}
		else
		{
			(Sort, Down) = (SeekSort.Best, false);
		}
		_head.InvalidateVisual();
		Sorted?.Invoke();
	}
}

// What is chosen: a bit for each file.
internal sealed class SeekPicks
{
	private ulong[] _bits = Array.Empty<ulong>();

	internal int Count { get; private set; }

	internal bool Has(int r) => (r >> 6) is int at && at < _bits.Length && (_bits[at] >> (r & 63) & 1uL) != 0;

	internal bool Add(int r)
	{
		if (Has(r))
		{
			return false;
		}
		if (r >> 6 >= _bits.Length)
		{
			Array.Resize(ref _bits, Math.Max((r >> 6) + 64, _bits.Length * 2));
		}
		_bits[r >> 6] |= 1uL << (r & 63);
		Count++;
		return true;
	}

	internal bool Remove(int r)
	{
		if (!Has(r))
		{
			return false;
		}
		_bits[r >> 6] &= ~(1uL << (r & 63));
		Count--;
		return true;
	}

	internal void Clear()
	{
		if (Count > 0)
		{
			Array.Clear(_bits);
			Count = 0;
		}
	}

	internal IEnumerable<int> All()
	{
		for (int w = 0; w < _bits.Length; w++)
		{
			for (ulong b = _bits[w]; b != 0; b &= b - 1)
			{
				yield return (w << 6) + System.Numerics.BitOperations.TrailingZeroCount(b);
			}
		}
	}

	// The same files under their numbers in lists that were opened anew. Very many are let go.
	internal void To(SeekBase from, SeekBase to)
	{
		if (Count == 0)
		{
			return;
		}
		int[] all = Count > 5000 ? Array.Empty<int>() : All().ToArray();
		Clear();
		foreach (int r in all)
		{
			if (SeekList.Anew(from, to, r) is int n and >= 0)
			{
				Add(n);
			}
		}
	}

	internal ulong[] Copy() => (ulong[])_bits.Clone();
}
