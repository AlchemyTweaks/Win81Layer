#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// The groups and the drives at the side of Find files, with how many there are of each. One element, drawn.
internal sealed class SeekSide : FrameworkElement
{
	private sealed record Line(string Text, int Group, char Drive, string Sign);   // Group -1: of a drive; Sign "": a heading

	internal int Group;

	internal char Drive;

	internal Action? Chosen;

	private readonly FilesLook _look;

	private List<Line> _lines = new List<Line>();

	private SeekCounts? _counts;

	private char[] _letters = Array.Empty<char>(), _of = Array.Empty<char>();

	private IReadOnlyDictionary<char, string> _names = new Dictionary<char, string>();

	private int _over = -1;

	private double _top;

	private readonly Dictionary<(string, int, int), OneLine> _drawn = new Dictionary<(string, int, int), OneLine>();

	internal SeekSide(FilesLook look)
	{
		_look = look;
		(Focusable, ClipToBounds, FocusVisualStyle) = (true, true, null);
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		AutomationProperties.SetName(this, "Kinds and drives");
		IsKeyboardFocusedChanged += delegate { InvalidateVisual(); };
		Make();
	}

	private static readonly string[] Signs = { "all", "folder", "documents", "pictures", "music", "videos", "programs", "archives" };

	private double RowH => Math.Max(24.0, _look.SideRowH);

	private void Make()
	{
		_lines = SeekGroups.List.Select((g, i) => new Line(g.Name, i, '\0', Signs[i])).ToList();
		_lines.Insert(0, new Line("Kinds", -1, '\0', ""));
		if (_letters.Length > 0)
		{
			_lines.Add(new Line("Drives", -1, '\0', ""));
			if (_letters.Length > 1)
			{
				_lines.Add(new Line("All drives", -1, '\0', "computer"));
			}
			foreach (char c in _letters)
			{
				_lines.Add(new Line(_names.TryGetValue(c, out string? n) && n.Length > 0 ? c + ":  " + n : c + ":", -1, c, "drive"));
			}
		}
		_drawn.Clear();
		InvalidateVisual();
	}

	internal void Drives(char[] letters, IReadOnlyDictionary<char, string> names)
	{
		if (!letters.SequenceEqual(_letters) || !ReferenceEquals(names, _names))
		{
			(_letters, _names) = (letters, names);
			Make();
		}
	}

	internal void Counts(SeekCounts? n, char[] of)
	{
		(_counts, _of) = (n, of);
		InvalidateVisual();
	}

	private long Count(Line l)
	{
		if (_counts is not SeekCounts n)
		{
			return -1;
		}
		int chosen = Array.IndexOf(_of, Drive), drive = l.Drive == 0 ? -1 : Array.IndexOf(_of, l.Drive);
		return l.Group >= 0 ? Drive != 0 && chosen < 0 ? 0 : n.In(l.Group, chosen) : l.Drive != 0 && drive < 0 ? 0 : n.In(Group, drive);
	}

	internal Dictionary<string, long> QaCounts => _lines.Where(l => l.Sign.Length > 0).ToDictionary(l => l.Text, Count);

	private bool On(Line l) => l.Sign.Length > 0 && (l.Group >= 0 ? l.Group == Group : l.Drive == Drive);

	private double In => _look.Kind switch { StyleKind.Mac => 7.0, StyleKind.Windows11 => 6.0, _ => 3.0 };

	private double Most => Math.Max(0.0, _lines.Count * RowH + 8.0 - ActualHeight);

	private OneLine Text(string s, double size, Brush ink, int tone, double room, bool strong = false)
	{
		(string, int, int) k = (s, tone + (int)(size * 2.0) * 8, (int)room);
		if (!_drawn.TryGetValue(k, out OneLine? l))
		{
			if (_drawn.Count > 300)
			{
				_drawn.Clear();
			}
			_drawn[k] = l = new OneLine(s, strong ? _look.Strong : _look.Face, size, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip, Math.Max(10.0, room));
		}
		return l;
	}

	protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
	{
		base.OnDpiChanged(oldDpi, newDpi);
		_drawn.Clear();
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, inside = In, round = _look.Mac ? 7.0 : _look.Round;
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
		_top = Math.Clamp(_top, 0.0, Most);
		for (int i = 0; i < _lines.Count; i++)
		{
			Line l = _lines[i];
			double y = Math.Round(4.0 + i * RowH - _top);
			if (y + RowH < 0.0 || y > h)
			{
				continue;
			}
			if (l.Sign.Length == 0)
			{
				OneLine t = Text(l.Text, 11.0, _look.SideInk2, 2, w - 30.0, strong: true);
				t.Draw(dc, inside + 9.0, Math.Round(y + RowH - t.Height - 4.0));
				continue;
			}
			bool on = On(l);
			Rect box = new Rect(inside, y + 0.5, Math.Max(0.0, w - 2.0 * inside), RowH - 1.0);
			Pen? edge = on && _look.Kind is StyleKind.Windows81 or StyleKind.Windows7 && on ? _look.PickedEdge : null;
			if (on || i == _over)
			{
				dc.DrawRoundedRectangle(on ? _look.SidePicked : _look.SideHover, edge, edge == null ? box : new Rect(box.X + 0.5, box.Y, Math.Max(0.0, box.Width - 1.0), box.Height), round, round);
			}
			if (on && IsKeyboardFocused)
			{
				Pen p = new Pen(_look.Accent, 1.5);
				p.Freeze();
				dc.DrawRoundedRectangle(null, p, new Rect(box.X + 1.0, box.Y + 1.0, Math.Max(0.0, box.Width - 2.0), box.Height - 2.0), round, round);
			}
			Brush ink = on ? _look.SidePickedInk : _look.SideInk, sign = on && _look.Pal.HighContrast ? _look.SidePickedInk : _look.Sign;
			SeekSigns.Draw(dc, l.Sign, new Point(Math.Round(inside + 8.0), Math.Round(y + (RowH - FilesSigns.Size) / 2.0)), sign, FilesSigns.PenOf(sign));
			double from = inside + 34.0, right = w - inside - 9.0;
			if (Count(l) is long n and >= 0)
			{
				OneLine c = Text(n.ToString("N0"), 11.5, on && _look.Pal.HighContrast ? _look.SidePickedInk : _look.SideInk2, on ? 1 : 2, 90.0);
				if (right - c.Width > from + 30.0)
				{
					c.Draw(dc, Math.Round(right - c.Width), Math.Round(y + (RowH - c.Height) / 2.0));
					right -= c.Width + 8.0;
				}
			}
			OneLine name = Text(l.Text, 13.0, ink, on ? 3 : 4, right - from);
			name.Draw(dc, from, Math.Round(y + (RowH - name.Height) / 2.0));
		}
	}

	private int At(double y) => (int)Math.Floor((y - 4.0 + _top) / RowH) is int i && i >= 0 && i < _lines.Count && _lines[i].Sign.Length > 0 ? i : -1;

	private void Pick(int i)
	{
		Line l = _lines[i];
		if (l.Group >= 0)
		{
			Group = l.Group;
		}
		else
		{
			Drive = l.Drive == Drive ? '\0' : l.Drive;   // (a second click lets go of it)
		}
		InvalidateVisual();
		Chosen?.Invoke();
	}

	internal void Pick(int group, char drive)
	{
		(Group, Drive) = (group, drive);
		InvalidateVisual();
		Chosen?.Invoke();
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		int now = At(e.GetPosition(this).Y);
		if (now != _over)
		{
			_over = now;
			InvalidateVisual();
		}
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		_over = -1;
		InvalidateVisual();
	}

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		e.Handled = true;
		if (At(e.GetPosition(this).Y) is int i and >= 0)
		{
			Pick(i);
		}
	}

	protected override void OnMouseWheel(MouseWheelEventArgs e)
	{
		e.Handled = true;
		_top = Math.Clamp(_top - e.Delta / 120.0 * RowH * 2.0, 0.0, Most);
		InvalidateVisual();
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		if (e.Key is not (Key.Up or Key.Down) || Keyboard.Modifiers != ModifierKeys.None)
		{
			return;
		}
		e.Handled = true;
		bool drives = _at > _lines.FindIndex(l => l.Text == "Drives" && l.Sign.Length == 0) && _letters.Length > 0;
		int at = _lines.FindIndex(l => On(l) && (drives ? l.Group < 0 : l.Group >= 0)), step = e.Key == Key.Up ? -1 : 1;
		at += step;
		while (at >= 0 && at < _lines.Count && _lines[at].Sign.Length == 0)
		{
			at += step;
		}
		if (at < 0 || at >= _lines.Count)
		{
			return;
		}
		_at = at;
		if (!On(_lines[at]))
		{
			Pick(at);
		}
		double y = 4.0 + at * RowH;
		_top = y < _top ? y : y + RowH > _top + ActualHeight ? y + RowH - ActualHeight : _top;
		InvalidateVisual();
	}

	private int _at;

	protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

	private sealed class Peer(SeekSide s) : FrameworkElementAutomationPeer(s)
	{
		protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;

		protected override string GetNameCore()
		{
			SeekSide s = (SeekSide)Owner;
			return "Kinds and drives: " + SeekGroups.List[s.Group].Name + (s.Drive != 0 ? ", " + s.Drive + ":" : ", all drives");
		}
	}
}

// The signs that the places of the file windows do not have, on the same field of 18 by 18.
internal static class SeekSigns
{
	private static string Square(double x, double y) => System.FormattableString.Invariant($"M{x + 1.2},{y} H{x + 3.8} A1.2,1.2 0 0 1 {x + 5.0},{y + 1.2} V{y + 3.8} A1.2,1.2 0 0 1 {x + 3.8},{y + 5.0} H{x + 1.2} A1.2,1.2 0 0 1 {x},{y + 3.8} V{y + 1.2} A1.2,1.2 0 0 1 {x + 1.2},{y} Z ");

	private static readonly Dictionary<string, Geometry> Own = new Dictionary<string, Geometry>
	{
		["all"] = Geometry.Parse(Square(2.8, 2.8) + Square(10.2, 2.8) + Square(2.8, 10.2) + Square(10.2, 10.2)),
		["programs"] = Geometry.Parse("M3.5,2.5 H14.5 A2,2 0 0 1 16.5,4.5 V13.5 A2,2 0 0 1 14.5,15.5 H3.5 A2,2 0 0 1 1.5,13.5 V4.5 A2,2 0 0 1 3.5,2.5 Z M1.5,6.3 H16.5 M4.8,9.2 L6.8,11 L4.8,12.8 M8.6,12.8 H12"),
		["archives"] = Geometry.Parse("M2.6,2.8 H15.4 A1.1,1.1 0 0 1 16.5,3.9 V5.5 A1.1,1.1 0 0 1 15.4,6.6 H2.6 A1.1,1.1 0 0 1 1.5,5.5 V3.9 A1.1,1.1 0 0 1 2.6,2.8 Z M2.8,6.8 V13.2 A2,2 0 0 0 4.8,15.2 H13.2 A2,2 0 0 0 15.2,13.2 V6.8 M7,9.6 H11")
	};

	internal static void Draw(DrawingContext dc, string sign, Point at, Brush ink, Pen pen)
	{
		if (!Own.TryGetValue(sign, out Geometry? g))
		{
			FilesSigns.Draw(dc, sign, at, ink, pen);
			return;
		}
		dc.PushTransform(new TranslateTransform(at.X, at.Y));
		dc.DrawGeometry(null, pen, g);
		dc.Pop();
	}
}

// The words the search understands, each with what it does; a click puts it into the field.
internal sealed class SeekHelp : FrameworkElement
{
	// Put: what goes into the field, the part between [ and ] is marked there, ready to be typed over.
	private sealed record Word(string Put, string Says);

	private static readonly (string Head, Word[] Words)[] All =
	{
		("Words", new[]
		{
			new Word("[report 2026]", "both words, in any order"), new Word("[jpg]|png", "one or the other"), new Word("![draft]", "without this word"), new Word("\"[annual report]\"", "exactly like this, with the space"),
			new Word("[*.mp3]", "* is anything, ? is one letter"), new Word("case:[Report]", "large and small letters count"), new Word("regex:[^img_\\d+]", "a pattern")
		}),
		("Where", new[]
		{
			new Word("[d:]", "on this drive"), new Word("[work]\\", "in folders with this name"), new Word("[work]\\report", "a part of the path"), new Word("in:\"[C:\\Work]\"", "in this folder and all below it")
		}),
		("What", new[]
		{
			new Word("ext:[jpg;png]", "with one of these endings"), new Word("kind:[pictures]", "also documents, music, films"), new Word("file:", "no folders"), new Word("folder:", "only folders"), new Word("hidden:", "only what is hidden")
		}),
		("Size", new[]
		{
			new Word("size:>[10mb]", "larger than this; also < and >="), new Word("size:[1mb..5mb]", "from and to"), new Word("empty:", "nothing in it, files and folders")
		}),
		("Changed", new[]
		{
			new Word("changed:[today]", "also yesterday, week, month, year"), new Word("changed:[2026-12]", "a year, a month or a day"), new Word("changed:>[2026-12-01]", "after this day; also < and ..")
		}),
		("More", new[]
		{
			new Word("dupe:", "names used more than once"), new Word("<[a jpg]>|<b png>", "< > holds words together")
		})
	};

	private readonly FilesLook _look;

	private readonly Typeface _code = new Typeface(new FontFamily("Cascadia Mono, Consolas"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

	private readonly Action<string, int, int> _put;

	private readonly List<(Rect At, Word W)> _places = new List<(Rect, Word)>();

	private int _over = -1;

	private double _top, _high;

	internal SeekHelp(FilesLook look, Action<string, int, int> put)
	{
		(_look, _put) = (look, put);
		(Focusable, ClipToBounds, FocusVisualStyle) = (true, true, null);
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		AutomationProperties.SetName(this, "Words for searching: " + string.Join("; ", All.SelectMany(a => a.Words).Select(w => Plain(w.Put) + ", " + w.Says)) + "; " + Once);
		IsKeyboardFocusedChanged += delegate { InvalidateVisual(); };
	}

	private const string Once = "A file that has several names (hard links) is listed under one of them.";

	private static string Plain(string s) => s.Replace("[", "").Replace("]", "");

	internal readonly List<string> QaCut = new List<string>();   // what does not fit beside its example

	private const double RowH = 28.0;

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
		_places.Clear();
		QaCut.Clear();
		int columns = w > 860.0 ? 2 : 1;
		double edge = 20.0, gap = 28.0, wide = (w - 2.0 * edge - (columns - 1) * gap) / columns;
		// (the words stand under each other behind the widest example; without room for that, each below its example)
		double chips = Math.Min(wide * 0.55, All.SelectMany(a => a.Words).Max(e => new OneLine(Plain(e.Put), _code, 12.0, _look.Ink, dpi).Width) + 30.0);
		bool under = wide - chips < 205.0;
		double rowH = under ? RowH + 18.0 : RowH;
		// (the parts stay whole, about half of the lines in each column)
		double[] high = All.Select(a => 30.0 + a.Words.Length * rowH + 12.0).ToArray();
		double half = high.Sum() / 2.0;
		double[] y = { 0.0, 0.0 };
		for (int i = 0, at = 0; i < All.Length; i++)
		{
			if (columns == 2 && at == 0 && y[0] + high[i] / 2.0 > half)
			{
				at = 1;
			}
			double x = edge + at * (wide + gap), down = 18.0 + y[at] - _top;
			OneLine head = new OneLine(All[i].Head, _look.Strong, 13.0, _look.Ink, dpi);
			head.Draw(dc, x, Math.Round(down));
			down += 27.0;
			foreach (Word word in All[i].Words)
			{
				int n = _places.Count;
				Rect row = new Rect(x - 6.0, Math.Round(down), wide + 12.0, rowH);
				_places.Add((row, word));
				if (row.Bottom > 0.0 && row.Top < h)
				{
					if (n == _over)
					{
						dc.DrawRoundedRectangle(_look.Row, null, row, _look.Round, _look.Round);
					}
					OneLine put = new OneLine(Plain(word.Put), _code, 12.0, _look.Ink, dpi, (under ? wide : chips) - 18.0);
					Rect chip = new Rect(x, row.Top + 3.0, Math.Ceiling(put.Width) + 16.0, RowH - 6.0);
					double round = _look.Kind switch { StyleKind.Mac => 6.0, StyleKind.Windows11 => 4.0, StyleKind.Windows7 => 2.0, _ => 0.0 };
					dc.DrawRoundedRectangle(_look.Row, _look.Hair, new Rect(chip.X + 0.5, chip.Y + 0.5, chip.Width - 1.0, chip.Height - 1.0), round, round);
					put.Draw(dc, Math.Round(x + 8.0), Math.Round(chip.Top + (chip.Height - put.Height) / 2.0));
					if (new OneLine(word.Says, _look.Face, 12.5, _look.Ink2, dpi).Width > (under ? wide : wide - chips) + 1.0)
					{
						QaCut.Add(Plain(word.Put));
					}
					OneLine says = new OneLine(word.Says, _look.Face, 12.5, _look.Ink2, dpi, Math.Max(40.0, under ? wide : wide - chips));
					says.Draw(dc, Math.Round(under ? x + 1.0 : x + chips), Math.Round(under ? chip.Bottom + 2.0 : row.Top + (RowH - says.Height) / 2.0));
				}
				down += rowH;
			}
			y[at] += high[i];
		}
		_high = Math.Max(y[0], y[1]) + 20.0;
		foreach (OneLine l in OneLine.Wrap(Once, _look.Face, 12.0, _look.Ink2, dpi, Math.Max(60.0, w - 2.0 * edge), 3))
		{
			l.Draw(dc, edge, Math.Round(_high - _top));
			_high += l.Height + 2.0;
		}
		_high += 14.0;
		if (_top > Math.Max(0.0, _high - h))
		{
			_top = Math.Max(0.0, _high - h);
			Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, (Action)InvalidateVisual);
		}
	}

	private int At(Point p) => _places.FindIndex(x => x.At.Contains(p));

	private void Over(int now)
	{
		if (now != _over)
		{
			_over = now;
			InvalidateVisual();
		}
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		int now = At(e.GetPosition(this));
		Cursor = now >= 0 ? Cursors.Hand : Cursors.Arrow;
		Over(now);
	}

	protected override void OnMouseLeave(MouseEventArgs e) => Over(-1);

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		e.Handled = true;
		if (At(e.GetPosition(this)) is int i and >= 0)
		{
			Take(i);
		}
	}

	protected override void OnMouseWheel(MouseWheelEventArgs e)
	{
		e.Handled = true;
		_top = Math.Clamp(_top - e.Delta / 120.0 * RowH * 2.0, 0.0, Math.Max(0.0, _high - ActualHeight));
		InvalidateVisual();
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		if (e.Key is Key.Up or Key.Down)
		{
			e.Handled = true;
			int to = Math.Clamp(_over + (e.Key == Key.Up ? -1 : 1), 0, _places.Count - 1);
			Rect r = _places[to].At;
			_top = Math.Clamp(r.Top < 0.0 ? _top + r.Top - 30.0 : r.Bottom > ActualHeight ? _top + r.Bottom - ActualHeight + 8.0 : _top, 0.0, Math.Max(0.0, _high - ActualHeight));
			Over(to);
		}
		else if (e.Key == Key.Enter && _over >= 0)
		{
			e.Handled = true;
			Take(_over);
		}
	}

	internal static IEnumerable<string> QaWords => All.SelectMany(a => a.Words).Select(w => Plain(w.Put));

	internal void Take(int i)
	{
		string put = _places.Count > i ? _places[i].W.Put : All.SelectMany(a => a.Words).ElementAt(i).Put;
		int from = put.IndexOf('['), to = put.IndexOf(']');
		_put(Plain(put), from < 0 ? put.Length : from, from < 0 ? 0 : to - from - 1);
	}
}
