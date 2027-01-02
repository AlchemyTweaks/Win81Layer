#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

internal enum FileView { Icons, Details, Tiles, Columns }

internal sealed class FileColumn
{
	internal FileSort Kind;

	internal string Title = "";

	internal double Width;

	internal double More;   // what it takes besides when the names have room to spare (until its width is set by hand)

	internal bool Right, Shown = true;
}

// The files of a place. One element draws what is on the screen, so a folder of 100 000 costs what 40 rows cost; it scrolls on
// a spring, chooses with the mouse, a frame or the keyboard, renames in place, and files can be dragged out of it and into it.
internal sealed partial class FileList : Grid
{
	internal readonly FilesLook Look;

	internal readonly FilePictures Pictures;

	internal readonly List<FileColumn> Columns = new List<FileColumn>();

	internal Action<FileEntry, bool>? Opened;   // true: beside, in a new tab

	internal Action? Chosen, Resized;

	internal Action<FileEntry?>? Menu;

	internal Action<UIElement>? HeadMenu;

	internal Action<FileSort>? SortBy;

	internal Func<FileEntry, string, string?>? Renamed;

	internal Action<string[], string, DragDropEffects>? Dropped;

	internal Action? GotKeys;

	internal FileReader.Listing Data = new FileReader.Listing("", Array.Empty<FileEntry>(), Array.Empty<FileReader.Group>(), null, 0.0);

	internal FileSort Sort;

	internal bool Down;

	internal bool Chevrons;   // a column of the Mac's view by columns

	internal bool One, Fixed;   // only one can be chosen; nothing is dragged away or renamed by a second click (a window for choosing)

	internal readonly HashSet<string> Cut = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	internal string Empty = "This folder is empty";

	private readonly HashSet<string> _picked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private readonly Body _body;

	private readonly Head _head;

	private readonly ScrollBar _bar;

	private readonly Canvas _over;

	private readonly Spring _slide = new Spring(0.0, 0.17, 1.0, 0.4);

	private FileView _view = FileView.Details;

	private int _icon = 64;

	private double _top, _cellW, _cellH, _all, _dpi = 1.0;

	private int _perRow = 1, _focus = -1, _anchor = -1;

	private bool _setting;

	private struct Band
	{
		internal string? Title;
		internal int From, Count;
		internal double Y, Head, H;
	}

	private int _laid;   // what the list was last laid out for

	private Band[] _bands = Array.Empty<Band>();

	private readonly Dictionary<(string, int, int, Brush), OneLine> _lines = new Dictionary<(string, int, int, Brush), OneLine>();

	private readonly Dictionary<(string, int, Brush), OneLine[]> _names = new Dictionary<(string, int, Brush), OneLine[]>();

	internal FileList(FilesLook look, FilePictures pictures)
	{
		(Look, Pictures) = (look, pictures);
		ClipToBounds = true;
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
		RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		RowDefinitions.Add(new RowDefinition());
		_head = new Head(this) { Height = look.HeadH };
		_body = new Body(this);
		SetRow(_body, 1);
		_bar = Sheet.Bar(true);
		SetRow(_bar, 1);
		_over = new Canvas { ClipToBounds = true };
		SetRow(_over, 1);
		Children.Add(_head);
		Children.Add(_body);
		Children.Add(_bar);
		Children.Add(_over);
		_bar.ValueChanged += delegate { if (!_setting) { Stop(); _top = _bar.Value; _slide.Jump(_top); _body.Shift(); } };
		_body.SizeChanged += delegate { Measure(); };
	}

	// ----- what the window uses

	internal FileView View
	{
		get => _view;
		set
		{
			Visibility head = value == FileView.Details && !Chevrons ? Visibility.Visible : Visibility.Collapsed;
			if (_view != value || _head.Visibility != head)
			{
				(_view, _head.Visibility) = (value, head);
				Forget();
				Land();
			}
			_quiet = true;
			Measure();
			_quiet = false;
		}
	}

	internal int IconPx
	{
		get => _icon;
		set
		{
			if (_icon != value)
			{
				// what is in the middle stays there while the pictures grow
				int middle = _view == FileView.Icons ? At(new Point(_body.ActualWidth / 3.0, _body.ActualHeight / 2.0), true) : -1;
				Dictionary<string, Was>? was = _view == FileView.Icons ? Places() : null;
				_icon = value;
				_names.Clear();
				_quiet = true;
				Measure();
				_quiet = false;
				if (middle >= 0)
				{
					Rect r = RectOf(middle);
					To(r.Y + r.Height / 2.0 - _body.ActualHeight / 2.0, false);
				}
				Fly(was);
			}
		}
	}

	internal double Offset => _slide.Target;

	internal bool HasKeys => _body.IsKeyboardFocused;

	internal bool Renaming => _edit != null;

	internal void TakeKeys() => _body.Focus();

	internal int Count => Data.All.Length;

	internal IReadOnlyList<FileEntry> Picked => _picked.Count == 0 ? Array.Empty<FileEntry>() : _picked.Count == 1 && _focus >= 0 && _focus < Count && _picked.Contains(KeyOf(Data.All[_focus])) ? new[] { Data.All[_focus] } : Data.All.Where(e => _picked.Contains(KeyOf(e))).ToArray();

	internal int PickedCount => _picked.Count;

	internal FileEntry? Focused => _focus >= 0 && _focus < Count ? Data.All[_focus] : null;

	internal static string KeyOf(FileEntry e) => e.At ?? e.Name;

	// Another list, or the same one read again: then what is chosen, seen and drawn stays.
	internal void Show(FileReader.Listing data, bool again, double offset = 0.0, string? pick = null)
	{
		Dictionary<string, Was>? was = again && data.Place == Data.Place ? Places() : null;
		if (again)
		{
			Dictionary<string, FileEntry> had = new Dictionary<string, FileEntry>(Count, StringComparer.OrdinalIgnoreCase);
			foreach (FileEntry e in Data.All)
			{
				had[KeyOf(e)] = e;
			}
			bool same = data.All.Length == Data.All.Length && data.Place == Data.Place;
			for (int i = 0; i < data.All.Length; i++)
			{
				// (the same one stays, with its picture and with the one that is on its way)
				FileEntry e = data.All[i];
				if (had.Remove(KeyOf(e), out FileEntry? old) && old.Changed == e.Changed && old.Size == e.Size && old.Is == e.Is && old.Role == e.Role)
				{
					same &= ReferenceEquals(Data.All[same ? i : 0], old) && old.Shown == e.Shown && old.Note == e.Note && old.Full == e.Full;
					(old.Shown, old.Note, old.Full, old.Made) = (e.Shown, e.Note, e.Full, e.Made);
					data.All[i] = old;
				}
				else
				{
					same = false;
				}
			}
			string? focus = Focused is FileEntry f ? KeyOf(f) : null;
			HashSet<string> now = new HashSet<string>(data.All.Select(KeyOf), StringComparer.OrdinalIgnoreCase);
			int before = _picked.Count;
			_picked.RemoveWhere(k => !now.Contains(k));
			if (same && data.Trouble == Data.Trouble && data.Groups.SequenceEqual(Data.Groups))
			{
				Data = data;   // nothing has changed: nothing is drawn
				_head.InvalidateVisual();
				if (pick != null)
				{
					Pick(pick, show: true);
				}
				return;
			}
			Data = data;
			_focus = _anchor = focus == null ? -1 : Array.FindIndex(data.All, e => KeyOf(e).Equals(focus, StringComparison.OrdinalIgnoreCase));
			offset = _slide.Target;
			if (_edit != null)
			{
				PlaceEdit();
			}
			if (before != _picked.Count)
			{
				Chosen?.Invoke();
			}
		}
		else
		{
			EndEdit(false);
			_picked.Clear();
			_focus = _anchor = -1;
			Data = data;
		}
		_hover = _popped = _held = -1;
		_body.NoDrop();   // (a row's number means another one now)
		_sizes.Clear();
		_quiet = true;
		Measure();
		_quiet = false;
		To(offset, false);
		if (was != null)
		{
			Fly(was);
		}
		else
		{
			Land();
		}
		if (pick != null)
		{
			Pick(pick, show: true);
		}
		_head.InvalidateVisual();
	}

	internal void Pick(string? key, bool show, bool add = false)
	{
		if (!add)
		{
			_picked.Clear();
		}
		int i = key == null ? -1 : Array.FindIndex(Data.All, e => KeyOf(e).Equals(key, StringComparison.OrdinalIgnoreCase) || e.Path.Equals(key, StringComparison.OrdinalIgnoreCase));
		if (i >= 0)
		{
			_picked.Add(KeyOf(Data.All[i]));
			_focus = _anchor = i;
			if (show)
			{
				Bring(i, false);
			}
		}
		Marked();
		Chosen?.Invoke();
	}

	internal void PickAll()
	{
		if (One)
		{
			return;
		}
		foreach (FileEntry e in Data.All)
		{
			_picked.Add(KeyOf(e));
		}
		Marked();
		Chosen?.Invoke();
	}

	internal void PickThose(Func<FileEntry, bool> which)
	{
		_picked.Clear();
		foreach (FileEntry e in Data.All)
		{
			if (which(e))
			{
				_picked.Add(KeyOf(e));
			}
		}
		Marked();
		Chosen?.Invoke();
	}

	internal void PickOthers()
	{
		if (One)
		{
			return;
		}
		foreach (FileEntry e in Data.All)
		{
			if (!_picked.Remove(KeyOf(e)))
			{
				_picked.Add(KeyOf(e));
			}
		}
		Marked();
		Chosen?.Invoke();
	}

	internal void PickNone()
	{
		if (_picked.Count > 0)
		{
			_picked.Clear();
			Marked();
			Chosen?.Invoke();
		}
	}

	// Everything that is seen, drawn again; and only what looks different from when it was drawn.
	internal void Again() => _body.All();

	internal void Marked() => _body.InvalidateVisual();

	// How wide a column of the view by columns has to be for its longest name. (Of thousands only the longest are measured.)
	internal double Wants()
	{
		double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, wide = 0.0;
		foreach (string name in Data.All.Select(e => e.Shown).OrderByDescending(n => n.Length).Take(60))
		{
			wide = Math.Max(wide, new OneLine(name, Look.Face, NameSize, Look.Ink, dpi).Width);
		}
		return wide + 2.0 * Pad + 12.0 + 18.0 + 34.0 + 4.0;
	}

	internal void Forget()
	{
		_lines.Clear();
		_names.Clear();
		_head.InvalidateVisual();
		_body.All();
	}

	// Where a thing is on the screen, for a menu opened with the keyboard and for what grows out of it.
	internal Rect? PlaceOf(FileEntry e)
	{
		int i = Array.IndexOf(Data.All, e);
		if (i < 0)
		{
			return null;
		}
		Rect r = RectOf(i);
		return new Rect(_body.TranslatePoint(new Point(r.X, r.Y - _top), this), r.Size);
	}

	// ----- sizes

	private double Wide => Math.Max(40.0, _body.ActualWidth);

	private double Most => Math.Max(0.0, _all - _body.ActualHeight);

	private double Line => Math.Ceiling(Look.Kind == StyleKind.Mac ? 16.0 : 16.0);

	private double Pad => _view == FileView.Icons ? 10.0 : _view == FileView.Tiles ? 14.0 : Look.Kind == StyleKind.Mac || Look.Kind == StyleKind.Windows11 ? 6.0 : 2.0;

	private void Measure()
	{
		if (_setting)
		{
			return;
		}
		_setting = true;
		(int perRow, double cellH) = (_perRow, _cellH);
		Dictionary<string, Was>? was = _quiet ? null : Places();
		double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		if (dpi != _dpi)
		{
			_dpi = dpi;
			_lines.Clear();
			_names.Clear();
		}
		double w = Wide - (_view is FileView.Icons or FileView.Tiles ? 12.0 : 0.0);
		switch (_view)
		{
		case FileView.Icons:
			double least = Math.Max(88.0, _icon + 32.0);
			_perRow = Math.Max(1, (int)((w - 2.0 * Pad) / least));
			_cellW = Math.Min(least * 1.55, Math.Floor((w - 2.0 * Pad) / _perRow));
			_cellH = _icon + 14.0 + 2.0 * Line + 6.0;
			break;
		case FileView.Tiles:
			_perRow = Math.Max(1, (int)((w - 2.0 * Pad) / 250.0));
			_cellW = Math.Min(310.0, Math.Floor((w - 2.0 * Pad) / _perRow));
			_cellH = 68.0;
			break;
		default:
			_perRow = 1;
			_cellW = Wide;
			_cellH = Look.RowH;
			break;
		}
		double y = Pad / 2.0 + 2.0;
		_bands = new Band[Data.Groups.Length];
		for (int i = 0; i < _bands.Length; i++)
		{
			FileReader.Group g = Data.Groups[i];
			double head = g.Title == null ? 0.0 : 34.0, h = Math.Ceiling(g.Count / (double)_perRow) * _cellH;
			_bands[i] = new Band { Title = g.Title, From = g.From, Count = g.Count, Y = y, Head = head, H = h };
			y += head + h + (g.Title == null ? 0.0 : 6.0);
		}
		_all = y + 6.0;
		double top = Math.Clamp(_top, 0.0, Most);
		if (top != _top)
		{
			_top = top;
			_slide.Jump(top);
		}
		_bar.Maximum = Most;
		_bar.ViewportSize = _body.ActualHeight;
		_bar.LargeChange = Math.Max(_cellH, _body.ActualHeight - _cellH);
		_bar.SmallChange = _cellH;
		_bar.Value = _top;
		_bar.Visibility = Most > 0.0 ? Visibility.Visible : Visibility.Collapsed;
		_setting = false;
		Fit();
		if (_edit != null)
		{
			PlaceEdit();
		}
		HashCode laid = default;
		laid.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Data));
		laid.Add((_view, Wide, _perRow, _cellW, _cellH, _icon));
		foreach ((FileColumn c, double cx, double cw) in _shown)
		{
			laid.Add((c.Kind, cx, cw));
		}
		if (laid.ToHashCode() != _laid)
		{
			_laid = laid.ToHashCode();
			_body.All();   // other files, or the same ones in other places
		}
		else
		{
			_body.InvalidateVisual();
		}
		_head.InvalidateVisual();
		if (was != null && (perRow != _perRow || cellH != _cellH))
		{
			Fly(was);
		}
		else if (_air.Count > 0)
		{
			Aim();
		}
	}

	// The columns there is room for: the name keeps 180, the least needed go first.
	private readonly List<(FileColumn Column, double X, double W)> _shown = new List<(FileColumn, double, double)>();

	private void Fit()
	{
		_shown.Clear();
		if (Columns.Count == 0)
		{
			return;
		}
		double room = Wide - 12.0 - 2.0 * Pad;
		List<FileColumn> take = Columns.Skip(1).Where(c => c.Shown).ToList();
		foreach (FileSort last in new[] { FileSort.Made, FileSort.Kind, FileSort.Size, FileSort.Changed, FileSort.Where })
		{
			if (room - take.Sum(c => c.Width) >= 180.0)
			{
				break;
			}
			take.RemoveAll(c => c.Kind == last);
		}
		double name = Math.Max(60.0, room - take.Sum(c => c.Width)), more = Math.Clamp(name - 340.0, 0.0, take.Sum(c => c.More));
		name -= more;
		double x = Pad + name;
		_shown.Add((Columns[0], Pad, name));
		foreach (FileColumn c in Columns.Skip(1).Where(take.Contains))
		{
			double w = c.Width + (c.More > 0.0 ? Math.Round(more) : 0.0);
			_shown.Add((c, x, w));
			x += w;
		}
	}

	private Rect RectOf(int i)
	{
		foreach (Band b in _bands)
		{
			if (i < b.From + b.Count)
			{
				int n = i - b.From;
				return new Rect((_perRow == 1 && _view is not (FileView.Icons or FileView.Tiles) ? 0.0 : Pad) + n % _perRow * _cellW, b.Y + b.Head + n / _perRow * _cellH, _cellW, _cellH);
			}
		}
		return default;
	}

	private int At(Point p, bool near = false)
	{
		double y = p.Y + _top;
		foreach (Band b in _bands)
		{
			if (y < b.Y + b.Head)
			{
				return near ? b.From : -1;
			}
			if (y < b.Y + b.Head + b.H)
			{
				int row = (int)((y - b.Y - b.Head) / _cellH), column = _perRow == 1 ? 0 : (int)Math.Floor((p.X - Pad) / _cellW);
				if (_perRow > 1 && (column < 0 || column >= _perRow))
				{
					if (!near)
					{
						return -1;
					}
					column = Math.Clamp(column, 0, _perRow - 1);
				}
				if (_perRow == 1 && _view is FileView.Icons or FileView.Tiles && p.X > Pad + _cellW && !near)
				{
					return -1;
				}
				int n = row * _perRow + column;
				return n < b.Count ? b.From + n : near ? b.From + b.Count - 1 : -1;
			}
		}
		return near ? Count - 1 : -1;
	}

	// ----- scrolling

	internal void To(double y, bool gently)
	{
		y = Math.Clamp(y, 0.0, Most);
		if (gently && Motion.Enabled)
		{
			_slide.Go(y, MacSprings.Of27.Scroll);
			Frames.Run(Step);
			return;
		}
		Stop();
		_slide.Jump(y);
		_top = y;
		_setting = true;
		_bar.Value = y;
		_setting = false;
		_body.Shift();
	}

	private void Stop() => Frames.Stop(Step);

	private bool Step(double dt)
	{
		bool more = _slide.Step(dt);
		_top = Math.Clamp(_slide.Value, 0.0, Most);
		_setting = true;
		_bar.Value = _top;
		_setting = false;
		_body.Shift();
		if (_edit != null)
		{
			PlaceEdit();
		}
		return more;
	}

	private void Bring(int i, bool gently = true)
	{
		Rect r = RectOf(i);
		double y = _slide.Target, h = _body.ActualHeight;
		double head = _bands.FirstOrDefault(b => b.From == i).Head;
		if (h < 8.0)
		{
			return;
		}
		if (r.Y - head - 2.0 < y)
		{
			To(r.Y - head - 2.0, gently);
		}
		else if (r.Bottom + 4.0 > y + h)
		{
			To(r.Bottom + 4.0 - h, gently);
		}
	}

	// ----- choosing

	private void Choose(int i, bool range, bool toggle, bool gently = true)
	{
		(range, toggle) = (range && !One, toggle && !One);
		if (i < 0 || i >= Count)
		{
			return;
		}
		if (range)
		{
			int from = _anchor < 0 ? 0 : _anchor;
			if (!toggle)
			{
				_picked.Clear();
			}
			for (int n = Math.Min(from, i); n <= Math.Max(from, i); n++)
			{
				_picked.Add(KeyOf(Data.All[n]));
			}
		}
		else if (toggle)
		{
			string k = KeyOf(Data.All[i]);
			if (!_picked.Remove(k))
			{
				_picked.Add(k);
			}
			_anchor = i;
		}
		else
		{
			if (gently && !_picked.Contains(KeyOf(Data.All[i])))
			{
				Pop(i);
			}
			_picked.Clear();
			_picked.Add(KeyOf(Data.All[i]));
			_anchor = i;
		}
		_focus = i;
		Bring(i, gently);
		Marked();
		Chosen?.Invoke();
	}

	internal void Move(int by, bool range = false, bool only = false)
	{
		int i = _focus < 0 ? (by >= 0 ? 0 : Count - 1) : Math.Clamp(_focus + by, 0, Count - 1);
		if (Count == 0)
		{
			return;
		}
		if (only)
		{
			_focus = i;
			Bring(i);
			Marked();
			return;
		}
		Choose(i, range, false);
	}

	// One row up or down in a grid whose rows end with each group.
	private int Vertical(int way)
	{
		if (_focus < 0)
		{
			return 0;
		}
		Rect r = RectOf(_focus);
		double x = r.X + r.Width / 2.0;
		for (int i = _focus + way; i >= 0 && i < Count; i += way)
		{
			Rect t = RectOf(i);
			if ((way > 0 ? t.Y > r.Y + 1.0 : t.Y < r.Y - 1.0) && (Math.Abs(t.X + t.Width / 2.0 - x) < 1.0 || LastOf(i) && t.X + t.Width / 2.0 < x))
			{
				return i;
			}
		}
		return _focus;

		bool LastOf(int i) => i + 1 >= Count || RectOf(i + 1).Y != RectOf(i).Y;
	}

	internal bool OnKey(KeyEventArgs e)
	{
		ModifierKeys m = Keyboard.Modifiers;
		bool shift = m.HasFlag(ModifierKeys.Shift), ctrl = m.HasFlag(ModifierKeys.Control);
		if (m.HasFlag(ModifierKeys.Alt) || Count == 0)
		{
			return false;
		}
		bool grid = _view is FileView.Icons or FileView.Tiles;
		int page = Math.Max(1, (int)(_body.ActualHeight / _cellH) - 1) * _perRow;
		int? to = e.Key switch
		{
			Key.Down => grid ? Vertical(1) : _focus < 0 ? 0 : _focus + 1,
			Key.Up => grid ? Vertical(-1) : _focus < 0 ? Count - 1 : _focus - 1,
			Key.Right when grid => _focus + 1,
			Key.Left when grid => _focus < 0 ? 0 : _focus - 1,
			Key.PageDown => (_focus < 0 ? 0 : _focus) + page,
			Key.PageUp => (_focus < 0 ? 0 : _focus) - page,
			Key.Home => 0,
			Key.End => Count - 1,
			_ => null
		};
		if (to is int i)
		{
			i = Math.Clamp(i, 0, Count - 1);
			if (ctrl && !shift)
			{
				_focus = i;
				Bring(i);
				Again();
			}
			else
			{
				Choose(i, shift, false, gently: !e.IsRepeat);
			}
			return true;
		}
		if (e.Key == Key.Space && ctrl && _focus >= 0)
		{
			Choose(_focus, false, true);
			return true;
		}
		return false;
	}

	private string _typed = "";

	private long _typedAt;

	internal bool Typing => _typed.Length > 0 && Environment.TickCount64 - _typedAt < 900L;

	// A name is typed: the first that begins so.
	internal void OnLetters(string text)
	{
		long now = Environment.TickCount64;
		_typed = now - _typedAt < 900L ? _typed + text : text;
		_typedAt = now;
		if (Count == 0)
		{
			return;
		}
		bool same = _typed.Length > 1 && _typed.All(c => char.ToUpperInvariant(c) == char.ToUpperInvariant(_typed[0]));
		string look = same ? _typed.Substring(0, 1) : _typed;
		int from = _focus < 0 ? 0 : _focus + (same || _typed.Length == 1 ? 1 : 0);
		for (int n = 0; n < Count; n++)
		{
			int i = (from + n) % Count;
			if (Data.All[i].Shown.StartsWith(look, StringComparison.CurrentCultureIgnoreCase))
			{
				Choose(i, false, false);
				return;
			}
		}
	}

	// ----- a new name, in place

	private TextBox? _edit;

	private FileEntry? _editing;

	private bool _ending;

	internal void Rename(FileEntry e)
	{
		int i = Array.IndexOf(Data.All, e);
		if (i < 0 || Renamed == null || e.Drive || e.Role != null || e.Was != null)
		{
			return;
		}
		EndEdit(true);
		Bring(i, false);
		_editing = e;
		string text = e.Shown;
		_edit = new TextBox
		{
			Text = text, FontSize = NameSize, FontFamily = Look.Face.FontFamily, Foreground = Look.Ink, Background = Look.Pal.HighContrast ? SystemColors.WindowBrush : Look.Plain, BorderBrush = Look.Accent, BorderThickness = new Thickness(1.0),
			CaretBrush = Look.Ink, Padding = new Thickness(3.0, 0.0, 3.0, 0.0), MinHeight = 0.0, MinWidth = 0.0, VerticalContentAlignment = VerticalAlignment.Center, SelectionBrush = Look.Accent,
			TextWrapping = _view == FileView.Icons ? TextWrapping.Wrap : TextWrapping.NoWrap, TextAlignment = _view == FileView.Icons ? TextAlignment.Center : TextAlignment.Left, OverridesDefaultStyle = true, Template = PlainTemplate, MaxLength = 250, ContextMenu = null
		};
		System.Windows.Automation.AutomationProperties.SetName(_edit, "New name for " + text);
		_over.Children.Add(_edit);
		PlaceEdit();
		_edit.PreviewKeyDown += delegate(object _, KeyEventArgs k)
		{
			if (k.Key is Key.Enter or Key.Tab)
			{
				k.Handled = true;
				FileEntry was = _editing!;
				int next = Array.IndexOf(Data.All, was) + (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
				if (EndEdit(true) && k.Key == Key.Tab && next >= 0 && next < Count)
				{
					Choose(next, false, false);
					Rename(Data.All[next]);
				}
			}
			else if (k.Key == Key.Escape)
			{
				k.Handled = true;
				EndEdit(false);
			}
		};
		_edit.LostKeyboardFocus += delegate { if (!_ending) { EndEdit(true, focus: false); } };
		_edit.Focus();
		int dot = e.Folder ? -1 : text.LastIndexOf('.');
		_edit.Select(0, dot > 0 ? dot : text.Length);
	}

	private static ControlTemplate? _plainTemplate;

	internal static ControlTemplate PlainTemplate => _plainTemplate ??= (ControlTemplate)System.Windows.Markup.XamlReader.Parse("<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" TargetType=\"TextBox\"><Border Background=\"{TemplateBinding Background}\" BorderBrush=\"{TemplateBinding BorderBrush}\" BorderThickness=\"{TemplateBinding BorderThickness}\" CornerRadius=\"" + (Win81Layer.Look.Premium ? "4" : "0") + "\" SnapsToDevicePixels=\"True\"><ScrollViewer x:Name=\"PART_ContentHost\" Focusable=\"False\" HorizontalScrollBarVisibility=\"Hidden\" VerticalScrollBarVisibility=\"Hidden\" Margin=\"{TemplateBinding Padding}\" VerticalAlignment=\"{TemplateBinding VerticalContentAlignment}\" /></Border></ControlTemplate>");

	private double NameSize => Look.Kind == StyleKind.Mac ? 13.0 : 12.5;

	private void PlaceEdit()
	{
		int i = _editing == null || _edit == null ? -1 : Array.FindIndex(Data.All, e => KeyOf(e) == KeyOf(_editing));
		if (i < 0)
		{
			EndEdit(false);
			return;
		}
		Rect r = RectOf(i);
		double y = r.Y - _top;
		if (_view == FileView.Icons)
		{
			_edit!.Width = r.Width - 4.0;
			_edit.Height = 2.0 * Line + 8.0;
			Canvas.SetLeft(_edit, r.X + 2.0);
			Canvas.SetTop(_edit, y + _icon + 11.0);
		}
		else if (_view == FileView.Tiles)
		{
			_edit!.Width = r.Width - 74.0;
			_edit.Height = 22.0;
			Canvas.SetLeft(_edit, r.X + 66.0);
			Canvas.SetTop(_edit, y + 10.0);
		}
		else
		{
			double wide = _shown.Count == 0 || Chevrons ? Wide - 40.0 : _shown[0].W - 30.0;
			_edit!.Width = Math.Clamp(wide, 60.0, 460.0);
			_edit.Height = Math.Min(24.0, _cellH);
			Canvas.SetLeft(_edit, Pad + 24.0);
			Canvas.SetTop(_edit, y + Math.Round((_cellH - _edit.Height) / 2.0));
		}
	}

	// False: the name cannot be; it stays there to be put right, and the reason has been said.
	internal bool EndEdit(bool keep, bool focus = true)
	{
		if (_edit == null || _editing == null || _ending)
		{
			return true;
		}
		_ending = true;
		try
		{
			string text = _edit.Text.Trim();
			if (keep && text.Length > 0 && text != _editing.Shown && Renamed?.Invoke(_editing, text + _editing.Name.Substring(_editing.Shown.Length)) is not null && focus)
			{
				_edit.SelectAll();
				_edit.Focus();
				return false;
			}
			_over.Children.Remove(_edit);
			_edit = null;
			_editing = null;
			if (focus)
			{
				_body.Focus();
			}
			return true;
		}
		finally
		{
			_ending = false;
		}
	}

	// ----- drawing

	private int _hover = -1, _drop = -1;

	private bool _dropHere;

	private OneLine Text(string s, Typeface face, double size, double room, Brush ink)
	{
		(string, int, int, Brush) k = (s, (int)(size * 4.0) * (ReferenceEquals(face, Look.Strong) ? -1 : 1), (int)room, ink);
		if (!_lines.TryGetValue(k, out OneLine? l))
		{
			if (_lines.Count > 4000)
			{
				_lines.Clear();
			}
			_lines[k] = l = new OneLine(s, face, size, ink, _dpi, room);
		}
		return l;
	}

	private string TextOf(FileEntry e, FileSort c) => c switch
	{
		FileSort.Changed => FileReader.Date(e.Changed),
		FileSort.Made => FileReader.Date(e.Made),
		FileSort.Kind => e.Kind,
		FileSort.Size => e.Folder && e.Was == null ? Look.Mac ? "--" : "" : QuickLookFile.Size(e.Size),
		FileSort.Where => e.Was ?? e.In,
		_ => e.Shown
	};

	// The files are drawn in pieces of a few rows, and scrolling only moves the pieces. One is drawn again when something in it looks
	// different: Stamp says so without drawing.
	private int PieceRows => Math.Max(1, (int)(240.0 / _cellH));

	private bool Front => _body.IsKeyboardFocused || _edit != null;

	private void PaintTitle(DrawingContext dc, in Band b)
	{
		double w = _body.ActualWidth;
		OneLine t = Text(b.Title!, Look.Strong, Look.Kind == StyleKind.Windows7 ? 12.5 : 13.0, w - 80.0, Look.Kind is StyleKind.Windows81 or StyleKind.Windows7 && !Look.Pal.HighContrast ? Look.Pal.Link : Look.Ink);
		const double y = 11.0;
		t.Draw(dc, Pad + 8.0, y);
		OneLine n = Text(Look.Kind == StyleKind.Mac ? b.Count.ToString() : "(" + b.Count + ")", Look.Face, 12.0, 0.0, Look.Ink2);
		n.Draw(dc, Pad + 14.0 + t.Width, y + 1.0);
		if (Look.Kind != StyleKind.Mac)
		{
			double x = Pad + 24.0 + t.Width + n.Width;
			dc.DrawRectangle(Look.Line, null, new Rect(x, y + 9.0, Math.Max(0.0, w - x - 16.0), 1.0));
		}
	}

	private void PaintPiece(DrawingContext dc, in Band b, int piece, double from)
	{
		bool front = Front;
		int each = PieceRows * _perRow;
		for (int n = piece * each; n < Math.Min(b.Count, (piece + 1) * each); n++)
		{
			Rect r = RectOfIn(b, n);
			r.Y -= from;
			if (r.Width < 100.0 && _view != FileView.Icons)
			{
				break;
			}
			int i = b.From + n;
			FileEntry e = Data.All[i];
			bool on = _picked.Contains(KeyOf(e)), faint = Faint(e);
			switch (_view)
			{
			case FileView.Icons:
				PaintIcon(dc, e, r, on, front, faint, i);
				break;
			case FileView.Tiles:
				PaintTile(dc, e, r, on, front, faint, i);
				break;
			default:
				PaintRow(dc, b, e, r, on, front, faint, i, n);
				break;
			}
		}
	}

	private bool Faint(FileEntry e) => e.Hidden || (Cut.Count > 0 && Cut.Contains(e.Path));

	private int StampOf(in Band b, int piece)
	{
		HashCode h = default;
		bool front = Front, keys = _body.IsKeyboardFocused;
		int each = PieceRows * _perRow;
		if (_view is not (FileView.Icons or FileView.Tiles))
		{
			h.Add((Joins(b, piece * each - 1) ? 1 : 0) | (Joins(b, (piece + 1) * each) ? 2 : 0));   // (its first and last row join those of its neighbours)
		}
		for (int n = piece * each; n < Math.Min(b.Count, (piece + 1) * each); n++)
		{
			int i = b.From + n;
			FileEntry e = Data.All[i];
			bool on = _picked.Contains(KeyOf(e));
			h.Add((on ? front ? 2 : 1 : 0) | (Faint(e) ? 4 : 0) | (_drop == i ? 8 : 0) | (i == _focus && keys ? 16 : 0) | (e.Waits ? 32 : 0) | (e.Thumb ? 64 : 0));
			h.Add(_sizes.Count == 0 && i != _popped ? 0.0 : SizeOf(i) * 8.0 + PopOf(i));
			h.Add(e.Picture == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(e.Picture));
		}
		return h.ToHashCode();
	}

	// What lies over the list and does not move with it.
	private void PaintNote(DrawingContext dc)
	{
		double w = _body.ActualWidth, h = _body.ActualHeight;
		if (Count == 0 && Data.Place.Length > 0)
		{
			OneLine t = Text(Data.Trouble ?? Empty, Look.Face, 14.0, Math.Max(60.0, w - 40.0), Look.Ink2);
			t.Draw(dc, Math.Round((w - t.Width) / 2.0), Math.Round(Math.Max(20.0, h * 0.4)));
		}
		if (_dropHere)
		{
			dc.DrawRoundedRectangle(null, Look.DropEdge, new Rect(1.5, 1.5, Math.Max(0.0, w - 3.0), Math.Max(0.0, h - 3.0)), Look.Round, Look.Round);
		}
	}

	private Rect RectOfIn(in Band b, int n) => new Rect((_view is FileView.Icons or FileView.Tiles ? Pad : 0.0) + n % _perRow * _cellW, b.Y + b.Head + n / _perRow * _cellH, _cellW, _cellH);

	private (Brush Fill, Pen? Edge, Brush Ink, Brush Ink2) Dress(bool on, bool front) => on ? front ? (Look.Picked, Look.PickedEdge, Look.PickedInk, Look.PickedInk2) : (Look.PickedFar, Look.FarEdge, Look.Pal.HighContrast ? Look.PickedInk : Look.Ink, Look.Pal.HighContrast ? Look.PickedInk : Look.Ink2) : (Brushes.Transparent, null, Look.Ink, Look.Ink2);

	// Chosen rows that follow each other are one piece in the macOS style: round only where it begins and ends.
	private bool Joins(in Band b, int n) => Look.Mac && !Look.Pal.HighContrast && n >= 0 && n < b.Count && _picked.Count > 1 && _picked.Contains(KeyOf(Data.All[b.From + n]));

	private static Geometry Joined(Rect r, double top, double foot)
	{
		StreamGeometry g = new StreamGeometry();
		using (StreamGeometryContext c = g.Open())
		{
			c.BeginFigure(new Point(r.X, r.Y + top), true, true);
			Corner(c, new Point(r.X + top, r.Y), top);
			c.LineTo(new Point(r.Right - top, r.Y), false, false);
			Corner(c, new Point(r.Right, r.Y + top), top);
			c.LineTo(new Point(r.Right, r.Bottom - foot), false, false);
			Corner(c, new Point(r.Right - foot, r.Bottom), foot);
			c.LineTo(new Point(r.X + foot, r.Bottom), false, false);
			Corner(c, new Point(r.X, r.Bottom - foot), foot);
		}
		g.Freeze();
		return g;

		static void Corner(StreamGeometryContext c, Point to, double round)
		{
			if (round > 0.0)
			{
				c.ArcTo(to, new Size(round, round), 0.0, false, SweepDirection.Clockwise, false, false);
			}
		}
	}

	private void Wash(DrawingContext dc, Rect r, bool on, bool front, int i, bool above = false, bool below = false)
	{
		Rect at = new Rect(r.X + 0.5, r.Y + 0.5, Math.Max(0.0, r.Width - 1.0), Math.Max(0.0, r.Height - 1.0));
		if (on)
		{
			(Brush fill, Pen? edge, _, _) = Dress(on, front);
			if (above || below)
			{
				dc.DrawGeometry(fill, null, Joined(r, above ? 0.0 : Look.Round, below ? 0.0 : Look.Round));
			}
			else
			{
				dc.DrawRoundedRectangle(fill, edge, edge == null ? r : at, Look.Round, Look.Round);
			}
		}
		if (_drop == i)
		{
			dc.DrawRoundedRectangle(Look.Drop, Look.DropEdge, at, Look.Round, Look.Round);
		}
		else if (i == _focus && !on && _body.IsKeyboardFocused)
		{
			dc.DrawRoundedRectangle(null, Look.FarEdge ?? Look.Hair, at, Look.Round, Look.Round);
		}
	}

	private void PaintRow(DrawingContext dc, in Band b, FileEntry e, Rect r, bool on, bool front, bool faint, int i, int n)
	{
		Rect row = new Rect(Pad, r.Y, Math.Max(0.0, Wide - 12.0 - 2.0 * Pad), r.Height);
		if ((n & 1) == 1 && !on && !Chevrons && Look.Mac)
		{
			dc.DrawRoundedRectangle(Look.Stripe, null, row, Look.Round, Look.Round);
		}
		Wash(dc, Look.Kind == StyleKind.Windows11 ? new Rect(row.X, row.Y + 1.0, row.Width, Math.Max(0.0, row.Height - 2.0)) : row, on, front, i, on && Joins(b, n - 1), on && Joins(b, n + 1));
		(_, _, Brush ink, Brush ink2) = Dress(on, front);
		if (faint)
		{
			dc.PushOpacity(0.5);
		}
		Picture(dc, e, new Rect(Pad + 6.0, r.Y + Math.Round((r.Height - 16.0) / 2.0), 16.0, 16.0));
		double x = Pad + 28.0, size = NameSize, room = (Chevrons || _shown.Count == 0 ? row.Width - (Chevrons ? 18.0 : 0.0) : _shown[0].W) - 34.0;
		OneLine name = Text(e.Shown, Look.Face, size, room, ink);
		name.Draw(dc, x, r.Y + Math.Round((r.Height - name.Height) / 2.0));
		if (Chevrons)
		{
			if (e.Folder)
			{
				OneLine c = Text("\uE76C", Look.Signs, 8.0, 0.0, ink2);
				c.Draw(dc, row.Right - 14.0, r.Y + Math.Round((r.Height - c.Height) / 2.0));
			}
		}
		else
		{
			for (int k = 1; k < _shown.Count; k++)
			{
				(FileColumn c, double cx, double cw) = _shown[k];
				string s = TextOf(e, c.Kind);
				if (s.Length > 0)
				{
					OneLine t = Text(s, Look.Face, size - 0.5, cw - 16.0, ink2);
					t.Draw(dc, c.Right ? Math.Round(cx + cw - 10.0 - t.Width) : cx + 6.0, r.Y + Math.Round((r.Height - t.Height) / 2.0));
				}
			}
		}
		if (faint)
		{
			dc.Pop();
		}
	}

	private void PaintIcon(DrawingContext dc, FileEntry e, Rect r, bool on, bool front, bool faint, int i)
	{
		Rect box = new Rect(r.X + Math.Round((r.Width - _icon) / 2.0), r.Y + 6.0, _icon, _icon);
		bool mac = Look.Mac && !Look.Pal.HighContrast;
		if (!mac)
		{
			Wash(dc, new Rect(r.X + 2.0, r.Y + 1.0, r.Width - 4.0, r.Height - 3.0), on, front, i);
		}
		else if (on || _drop == i)
		{
			double small = (1.0 - PopOf(i)) * 0.12 * box.Width;
			Rect around = new Rect(box.X - 5.0 + small, box.Y - 5.0 + small, Math.Max(0.0, box.Width + 10.0 - 2.0 * small), Math.Max(0.0, box.Height + 10.0 - 2.0 * small));
			dc.DrawRoundedRectangle(_drop == i ? Look.Drop : Look.PickedFar, _drop == i ? Look.DropEdge : null, around, 8.0, 8.0);
		}
		if (faint)
		{
			dc.PushOpacity(0.5);
		}
		Sized(dc, e, box, i);
		(_, _, Brush ink, _) = Dress(on, front);
		double room = r.Width - 10.0;
		(string, int, Brush) key = (e.Shown, (int)room, ink);
		if (!_names.TryGetValue(key, out OneLine[]? lines))
		{
			if (_names.Count > 3000)
			{
				_names.Clear();
			}
			_names[key] = lines = OneLine.Wrap(e.Shown, Look.Face, 12.5, ink, _dpi, room, 2);
		}
		double y = box.Bottom + 7.0;
		foreach (OneLine l in lines)
		{
			double x = Math.Round(r.X + (r.Width - l.Width) / 2.0);
			if (mac && on)
			{
				dc.DrawRoundedRectangle(front ? Look.Picked : Look.PickedFar, null, new Rect(x - 4.0, y - 0.5, l.Width + 8.0, Line + 1.0), 4.0, 4.0);
			}
			l.Draw(dc, x, y);
			y += Line;
		}
		if (e.Full >= 0.0)
		{
			Gauge(dc, e.Full, new Rect(r.X + r.Width / 2.0 - 34.0, y + 3.0, 68.0, 4.0));
		}
		if (faint)
		{
			dc.Pop();
		}
	}

	private void PaintTile(DrawingContext dc, FileEntry e, Rect r, bool on, bool front, bool faint, int i)
	{
		Wash(dc, new Rect(r.X + 2.0, r.Y + 2.0, r.Width - 4.0, r.Height - 4.0), on, front, i);
		(_, _, Brush ink, Brush ink2) = Dress(on, front);
		if (faint)
		{
			dc.PushOpacity(0.5);
		}
		Sized(dc, e, new Rect(r.X + 10.0, r.Y + 10.0, 48.0, 48.0), i);
		double x = r.X + 68.0, room = r.Width - 80.0;
		bool gauge = e.Full >= 0.0;
		string note = e.Note ?? (e.Folder ? "" : QuickLookFile.Size(e.Size));
		OneLine name = Text(e.Shown, Look.Face, 13.0, room, ink);
		double y = r.Y + (gauge ? 10.0 : note.Length > 0 ? 16.0 : 25.0);
		name.Draw(dc, x, y);
		if (gauge && e.Size > 0L)
		{
			Gauge(dc, e.Full, new Rect(x, y + 20.0, room, Look.Kind is StyleKind.Windows81 or StyleKind.Windows7 ? 13.0 : 6.0));
		}
		if (note.Length > 0)
		{
			Text(note, Look.Face, 12.0, room, ink2).Draw(dc, x, gauge && e.Size > 0L ? r.Y + r.Height - (Look.Kind is StyleKind.Windows81 or StyleKind.Windows7 ? 23.0 : 27.0) : y + 18.0);
		}
		if (faint)
		{
			dc.Pop();
		}
	}

	// How full a drive is; past nine tenths it says so.
	internal void Gauge(DrawingContext dc, double full, Rect r) => Gauge(dc, Look, full, r);

	internal static void Gauge(DrawingContext dc, FilesLook look, double full, Rect r)
	{
		double round = look.Kind is StyleKind.Mac or StyleKind.Windows11 ? r.Height / 2.0 : 0.0;
		bool edged = round == 0.0;
		Brush fill = full > 0.9 ? look.Pal.Error : look.Sign;
		dc.DrawRoundedRectangle(look.SidePicked is SolidColorBrush && !edged ? look.Pal.ScrollThumb : look.Row, edged ? look.FarEdge ?? look.Hair : null, edged ? new Rect(r.X + 0.5, r.Y + 0.5, r.Width - 1.0, r.Height - 1.0) : r, round, round);
		double w = Math.Max(full > 0.0 ? 2.0 * round : 0.0, (edged ? r.Width - 2.0 : r.Width) * Math.Clamp(full, 0.0, 1.0));
		dc.DrawRoundedRectangle(fill, null, edged ? new Rect(r.X + 1.0, r.Y + 1.0, w, r.Height - 2.0) : new Rect(r.X, r.Y, w, r.Height), round, round);
	}

	// The picture of one that is pressed, or that something is held over.
	private void Sized(DrawingContext dc, FileEntry e, Rect box, int i)
	{
		double k = SizeOf(i);
		if (k == 1.0)
		{
			Picture(dc, e, box);
			return;
		}
		dc.PushTransform(new ScaleTransform(k, k, box.X + box.Width / 2.0, box.Y + box.Height / 2.0));
		dc.PushOpacity(k < 1.0 ? 1.0 - (1.0 - k) * 2.2 : 1.0);
		Picture(dc, e, box);
		dc.Pop();
		dc.Pop();
	}

	private void Picture(DrawingContext dc, FileEntry e, Rect box)
	{
		int px = (int)Math.Round(box.Width * _dpi);
		if (Pictures.Of(e, px) is not ImageSource s)
		{
			if (e.Waits)
			{
				// a quiet place for a photograph that is on its way
				double q = Math.Round(box.Width * 0.12);
				dc.DrawRoundedRectangle(Look.Row, null, new Rect(box.X + q, box.Y + q, box.Width - 2.0 * q, box.Height - 2.0 * q), 6.0, 6.0);
			}
			return;
		}
		double w = s is System.Windows.Media.Imaging.BitmapSource b ? b.PixelWidth / _dpi : s.Width, h = s is System.Windows.Media.Imaging.BitmapSource b2 ? b2.PixelHeight / _dpi : s.Height;
		double k = Math.Min(1.0, Math.Min(box.Width / w, box.Height / h));
		if (w < box.Width * 0.6 && h < box.Height * 0.6 && !e.Thumb)
		{
			k = Math.Min(box.Width / w, box.Height / h);   // (an icon that has no larger size)
		}
		(w, h) = (Math.Round(w * k), Math.Round(h * k));
		Rect at = new Rect(Math.Round(box.X + (box.Width - w) / 2.0), Math.Round(e.Thumb && box.Height > 24.0 ? box.Bottom - h : box.Y + (box.Height - h) / 2.0), w, h);
		dc.DrawImage(s, at);
		if (e.Thumb && box.Width >= 32.0)
		{
			dc.DrawRectangle(null, Look.Hair, new Rect(at.X + 0.5, at.Y + 0.5, Math.Max(0.0, w - 1.0), Math.Max(0.0, h - 1.0)));
		}
	}

	// The next page is made ready while nothing else is to be done, so that scrolling meets pictures and not empty places.
	private void Ahead()
	{
		_ahead = false;
		if (_view != FileView.Icons || _icon < 40 || Count == 0)
		{
			return;
		}
		int px = (int)Math.Round(_icon * _dpi), left = 60;
		double h = _body.ActualHeight;
		int from = Math.Max(0, At(new Point(Pad + 2.0, h - 1.0), true)), to = Math.Min(Count - 1, At(new Point(Pad + 2.0, 2.0 * h), true) + _perRow);
		for (int i = from; i <= to && left > 0; i++)
		{
			FileEntry e = Data.All[i];
			if (e.PictureFor != px && FilePictures.HasPicture(e))
			{
				Pictures.Soon(e, px);
				left--;
			}
		}
	}

	private bool _ahead;

	// ----- the part that is seen

	private sealed class Body : FrameworkElement
	{
		private readonly FileList _l;

		private readonly DrawingVisual _under = new DrawingVisual(), _note = new DrawingVisual(), _frame = new DrawingVisual();

		private readonly ContainerVisual _sheet = new ContainerVisual();   // as long as the whole list; what is in view of it has its pieces

		private readonly ContainerVisual _cards = new ContainerVisual(), _heads = new ContainerVisual(), _sky = new ContainerVisual();

		// While files are on their way to other places they are drawn one by one, and the pieces stand aside.
		internal void Up(bool up)
		{
			_sky.Children.Clear();
			_sheet.Children.Remove(up ? _cards : _sky);
			if (up)
			{
				foreach (Flyer f in _l._air)
				{
					_sky.Children.Add(f);
				}
			}
			ContainerVisual now = up ? _sky : _cards;
			if (!_sheet.Children.Contains(now))
			{
				_sheet.Children.Add(now);
			}
			InvalidateVisual();
		}

		private Point? _press;      // where the button went down

		private int _on = -1;       // and on what

		private bool _late;         // the choice waits for the button to come up: it may be the start of a drag

		private bool _framing;

		private HashSet<string>? _kept;

		private DispatcherTimer? _slow;   // a second, slow click on a name asks for a new one

		private bool _wasOnly;

		internal Body(FileList l)
		{
			_l = l;
			Focusable = true;
			ClipToBounds = true;
			FocusVisualStyle = null;
			AllowDrop = true;
			_sheet.Children.Add(_under);
			_sheet.Children.Add(_heads);
			_sheet.Children.Add(_cards);
			AddVisualChild(_sheet);
			AddVisualChild(_note);
			AddVisualChild(_frame);
			ToolTip = "";
			ToolTipService.SetInitialShowDelay(this, 900);
			ToolTipService.SetShowDuration(this, 20000);
			ToolTipOpening += Tip;
			IsKeyboardFocusedChanged += delegate
			{
				InvalidateVisual();
				if (IsKeyboardFocused)
				{
					_l.GotKeys?.Invoke();
				}
			};
		}

		protected override int VisualChildrenCount => 3;

		protected override Visual GetVisualChild(int i) => i switch { 0 => _sheet, 1 => _note, _ => _frame };

		protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

		protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

		private sealed class Peer : FrameworkElementAutomationPeer
		{
			internal Peer(Body b) : base(b) { }

			protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;

			protected override string GetNameCore()
			{
				FileList l = ((Body)Owner)._l;
				return "Files, " + l.Count + (l.Focused is FileEntry e ? ": " + e.Shown + ", " + e.Kind + (e.Folder ? "" : ", " + QuickLookFile.Size(e.Size)) : "");
			}
		}

		protected override void OnRender(DrawingContext dc)
		{
			dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, ActualWidth, ActualHeight));
			Place();
			Fill(look: true);
			Under();
			using (DrawingContext note = _note.RenderOpen())
			{
				_l.PaintNote(note);
			}
			Soon();
		}

		private void Soon()
		{
			if (!_l._ahead && _l._view == FileView.Icons)
			{
				_l._ahead = true;
				Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)_l.Ahead);
			}
		}

		private sealed class Piece : DrawingVisual
		{
			internal int Stamp;

			internal double Y, Tall;

			internal bool Old = true, Seen;
		}

		private readonly Dictionary<(int Band, int Piece), Piece> _pieces = new Dictionary<(int, int), Piece>();

		internal void All()
		{
			foreach (Piece p in _pieces.Values)
			{
				p.Old = true;
			}
			InvalidateVisual();
		}

		// Only the place in the list is another one.
		internal void Shift()
		{
			Place();
			Fill(look: false);
		}

		internal void Place()
		{
			double k = _l._dpi;
			_sheet.Offset = new Vector(0.0, -Math.Round((_l._top - _l._give.Value) * k) / k);   // (whole pixels: letters and pictures stay sharp)
		}

		private void Fill(bool look)
		{
			double top = _l._top, h = ActualHeight, tall = _l.PieceRows * _l._cellH;
			bool begun = false;
			foreach (Piece p in _pieces.Values)
			{
				p.Seen = false;
			}
			for (int i = 0; i < _l._bands.Length && tall > 0.0; i++)
			{
				Band b = _l._bands[i];
				double y = b.Y + b.Head;
				if (y + b.H < top)
				{
					continue;
				}
				if (b.Y > top + h)
				{
					break;
				}
				if (b.Title != null && y >= top)
				{
					One(i, -1, b.Y, b.Head);
				}
				int last = (int)Math.Ceiling(b.H / tall) - 1;
				for (int n = Math.Max(0, (int)((top - y) / tall)); n <= last && y + n * tall <= top + h; n++)
				{
					One(i, n, y + n * tall, tall);
				}
			}
			List<(int, int)>? gone = null;
			foreach (KeyValuePair<(int, int), Piece> p in _pieces)
			{
				// (one that has just left the view may come back at once)
				if (!p.Value.Seen && (p.Value.Old || p.Value.Y > top + 2.0 * h || p.Value.Y + p.Value.Tall < top - h))
				{
					(gone ??= new List<(int, int)>()).Add(p.Key);
				}
			}
			if (begun)
			{
				Soon();
			}
			foreach ((int, int) k in gone ?? Enumerable.Empty<(int, int)>())
			{
				(k.Item2 < 0 ? _heads : _cards).Children.Remove(_pieces[k]);
				_pieces.Remove(k);
			}

			void One(int band, int n, double at, double high)
			{
				if (!_pieces.TryGetValue((band, n), out Piece? p))
				{
					_pieces[(band, n)] = p = new Piece();
					(n < 0 ? _heads : _cards).Children.Add(p);
				}
				p.Seen = true;
				Band b = _l._bands[band];
				if (!p.Old && (!look || n < 0 || p.Stamp == _l.StampOf(b, n)))
				{
					return;
				}
				if (!begun)
				{
					begun = true;
					_l.Pictures.Begin();
				}
				double k = _l._dpi, from = Math.Round(at * k) / k;
				(p.Old, p.Y, p.Tall, p.Offset) = (false, at, high, new Vector(0.0, from));
				using (DrawingContext dc = p.RenderOpen())
				{
					if (n < 0)
					{
						_l.PaintTitle(dc, b);
					}
					else
					{
						_l.PaintPiece(dc, b, n, at);
					}
				}
				p.Stamp = n < 0 ? 0 : _l.StampOf(b, n);   // (drawing it has found some of its pictures)
			}
		}

		private void Under()
		{
			using DrawingContext dc = _under.RenderOpen();
			int i = _l._hover;
			if (i < 0 || i >= _l.Count || _l._picked.Contains(KeyOf(_l.Data.All[i])) || (_l.Look.Mac && _l._view != FileView.Tiles))
			{
				return;   // (a Mac's lists do not answer to the pointer alone)
			}
			Rect r = _l.RectOf(i);
			FilesLook k = _l.Look;
			r = _l._view switch
			{
				FileView.Icons => new Rect(r.X + 2.0, r.Y + 1.0, r.Width - 4.0, r.Height - 3.0),
				FileView.Tiles => new Rect(r.X + 2.0, r.Y + 2.0, r.Width - 4.0, r.Height - 4.0),
				_ => new Rect(_l.Pad, r.Y + (k.Kind == StyleKind.Windows11 ? 1.0 : 0.0), Math.Max(0.0, _l.Wide - 12.0 - 2.0 * _l.Pad), r.Height - (k.Kind == StyleKind.Windows11 ? 2.0 : 0.0))
			};
			dc.DrawRoundedRectangle(k.Row, k.RowEdge, k.RowEdge == null ? r : new Rect(r.X + 0.5, r.Y + 0.5, r.Width - 1.0, r.Height - 1.0), k.Round, k.Round);
		}

		private void Tip(object sender, ToolTipEventArgs e)
		{
			int i = _l.At(Mouse.GetPosition(this));
			if (i < 0 || _l.Renaming)
			{
				e.Handled = true;
				return;
			}
			FileEntry f = _l.Data.All[i];
			string more = f.Drive ? f.Note ?? "" : (f.Folder ? "Folder" : f.Kind + ", " + QuickLookFile.Size(f.Size)) + (f.Changed.Year > 1980 ? "\n" + FileReader.Date(f.Changed) : "");
			ToolTip = f.Name.Length > 0 && !f.Drive ? f.Name + "\n" + more + (f.Was == null ? "\n" + f.In : "") : f.Shown + "\n" + more;
		}

		private void Hover(int i)
		{
			if (_l._hover != i)
			{
				_l._hover = i;
				Under();
			}
		}

		protected override void OnMouseLeave(MouseEventArgs e)
		{
			base.OnMouseLeave(e);
			Hover(-1);
			(_right, _rightOn) = (false, null);
		}

		protected override void OnMouseWheel(MouseWheelEventArgs e)
		{
			base.OnMouseWheel(e);
			if (_l.Chevrons && Keyboard.Modifiers == ModifierKeys.Shift)
			{
				return;   // (a column: Shift and the wheel move the whole row)
			}
			e.Handled = true;
			if (Keyboard.Modifiers == ModifierKeys.Control)
			{
				_l.Zoomed?.Invoke(e.Delta > 0 ? 1 : -1);
				return;
			}
			_l.Land();
			double step = _l._view is FileView.Icons or FileView.Tiles ? Math.Max(90.0, _l._cellH * 0.8) : Math.Max(3, SystemParameters.WheelScrollLines) * _l._cellH;
			double to = _l._slide.Target - e.Delta / 120.0 * step, past = to - Math.Clamp(to, 0.0, _l.Most);
			if (past != 0.0 && Math.Abs(_l._top - Math.Clamp(to, 0.0, _l.Most)) < step)
			{
				_l.Give(past);
			}
			_l.To(to, true);
			Hover(-1);
		}

		protected override void OnMouseDown(MouseButtonEventArgs e)
		{
			base.OnMouseDown(e);
			if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right or MouseButton.Middle))
			{
				return;
			}
			_slow?.Stop();
			bool had = IsKeyboardFocused;
			_l.EndEdit(true, focus: false);
			Focus();
			Point p = e.GetPosition(this);
			int i = _l.At(p);
			ModifierKeys m = Keyboard.Modifiers;
			bool shift = m.HasFlag(ModifierKeys.Shift), ctrl = m.HasFlag(ModifierKeys.Control);
			e.Handled = true;
			if (e.ChangedButton == MouseButton.Middle)
			{
				if (i >= 0 && _l.Data.All[i].Folder)
				{
					_l.Opened?.Invoke(_l.Data.All[i], true);
				}
				return;
			}
			if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2 && i >= 0 && !shift && !ctrl)
			{
				_press = null;
				_l.Press(-1);
				_l.Hit(i);
				_l.Opened?.Invoke(_l.Data.All[i], false);
				return;
			}
			bool on = i >= 0 && _l._picked.Contains(KeyOf(_l.Data.All[i]));
			_wasOnly = had && on && _l._picked.Count == 1 && e.ClickCount == 1;
			(_press, _on, _late) = (p, i, false);
			if (e.ChangedButton == MouseButton.Right)
			{
				(_right, _rightOn) = (true, i >= 0 ? _l.Data.All[i] : null);
			}
			if (i < 0)
			{
				if (!shift && !ctrl)
				{
					_l.PickNone();
				}
				_kept = new HashSet<string>(_l._picked, StringComparer.OrdinalIgnoreCase);
				if (e.ChangedButton == MouseButton.Left)
				{
					CaptureMouse();
				}
				return;
			}
			if (on && !shift)
			{
				_late = e.ChangedButton == MouseButton.Left;   // (several are chosen: they are dragged together)
				_l._focus = i;
				InvalidateVisual();
			}
			else
			{
				_l.Choose(i, shift, ctrl);
			}
			if (e.ChangedButton == MouseButton.Left)
			{
				_l.Press(i);
				CaptureMouse();
			}
		}

		protected override void OnMouseMove(MouseEventArgs e)
		{
			base.OnMouseMove(e);
			Point p = e.GetPosition(this);
			bool right = e.RightButton == MouseButtonState.Pressed && e.LeftButton != MouseButtonState.Pressed && _on >= 0;
			if (_press is not Point from || (e.LeftButton != MouseButtonState.Pressed && !right))
			{
				Hover(_l.At(p));
				return;
			}
			if (_framing)
			{
				Frame(from, p);
				return;
			}
			if (Math.Abs(p.X - from.X) < SystemParameters.MinimumHorizontalDragDistance + 1.0 && Math.Abs(p.Y - from.Y) < SystemParameters.MinimumVerticalDragDistance + 1.0)
			{
				return;
			}
			if (_l.Fixed && (_on >= 0 || _l.One))
			{
				return;
			}
			if (_on < 0)
			{
				_framing = true;
				_origin = new Point(from.X, from.Y + _l._top);
				Frame(from, p);
				return;
			}
			_press = null;
			_late = false;
			(_right, _rightOn) = (false, null);   // (letting go belongs to the drag)
			ReleaseMouseCapture();
			Hover(-1);
			FilesDrag.Begin(this, _l, right);
		}

		private Point _origin;

		private DispatcherTimer? _edge;

		// The frame that is drawn over free space: what it touches is chosen; at the edge the list moves on.
		private void Frame(Point from, Point p)
		{
			double y0 = _origin.Y - _l._top;
			Rect r = new Rect(new Point(_origin.X, y0), p);
			using (DrawingContext dc = _frame.RenderOpen())
			{
				Rect seen = Rect.Intersect(r, new Rect(-2.0, -2.0, ActualWidth + 4.0, ActualHeight + 4.0));
				if (!seen.IsEmpty)
				{
					dc.DrawRoundedRectangle(_l.Look.Net, _l.Look.NetEdge, new Rect(Math.Round(seen.X) + 0.5, Math.Round(seen.Y) + 0.5, Math.Round(seen.Width), Math.Round(seen.Height)), _l.Look.Mac ? 2.0 : 0.0, _l.Look.Mac ? 2.0 : 0.0);
				}
			}
			Rect all = new Rect(r.X, r.Y + _l._top, r.Width, r.Height);
			_l._picked.Clear();
			_l._picked.UnionWith(_kept!);
			bool grid = _l._view is FileView.Icons or FileView.Tiles;
			foreach (Band b in _l._bands)
			{
				if (b.Y + b.Head > all.Bottom || b.Y + b.Head + b.H < all.Top)
				{
					continue;
				}
				int first = Math.Max(0, (int)((all.Top - b.Y - b.Head) / _l._cellH)) * _l._perRow, last = Math.Min(b.Count - 1, ((int)((all.Bottom - b.Y - b.Head) / _l._cellH) + 1) * _l._perRow - 1);
				for (int n = first; n <= last; n++)
				{
					Rect c = _l.RectOfIn(b, n);
					if (grid)
					{
						c.Inflate(-8.0, -4.0);
					}
					if (c.IntersectsWith(all))
					{
						string k = KeyOf(_l.Data.All[b.From + n]);
						if (!_kept!.Contains(k) || !Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
						{
							_l._picked.Add(k);
						}
						else
						{
							_l._picked.Remove(k);
						}
					}
				}
			}
			InvalidateVisual();
			_l.Chosen?.Invoke();
			if (p.Y < 12.0 || p.Y > ActualHeight - 12.0)
			{
				if (_edge == null)
				{
					_edge = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30.0) };
					_edge.Tick += delegate
					{
						Point q = Mouse.GetPosition(this);
						double by = q.Y < 12.0 ? Math.Max(-60.0, q.Y - 12.0) : q.Y > ActualHeight - 12.0 ? Math.Min(60.0, q.Y - ActualHeight + 12.0) : 0.0;
						if (!_framing || by == 0.0)
						{
							_edge?.Stop();
							return;
						}
						_l.To(_l._top + by * 0.6, false);
						Frame(from, q);
					};
				}
				_edge.Start();
			}
		}

		private void EndFrame()
		{
			_edge?.Stop();
			if (_framing)
			{
				_framing = false;
				using (_frame.RenderOpen())
				{
				}
			}
		}

		protected override void OnLostMouseCapture(MouseEventArgs e)
		{
			base.OnLostMouseCapture(e);
			EndFrame();
			_l.Press(-1);
			_press = null;
		}

		protected override void OnMouseUp(MouseButtonEventArgs e)
		{
			base.OnMouseUp(e);
			Point p = e.GetPosition(this);
			int i = _l.At(p);
			if (e.ChangedButton == MouseButton.Left)
			{
				bool framed = _framing;
				bool pressed = _press != null;
				ReleaseMouseCapture();
				_press = null;
				if (framed || !pressed)
				{
					return;
				}
				if (_late && _on >= 0 && _on < _l.Count)
				{
					_l.Choose(_on, false, Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
				}
				if (_wasOnly && !_l.Fixed && i >= 0 && i == _on && Keyboard.Modifiers == ModifierKeys.None && OnName(i, p))
				{
					FileEntry f = _l.Data.All[i];
					_slow ??= new DispatcherTimer(DispatcherPriority.Input);
					_slow.Interval = TimeSpan.FromMilliseconds(System.Windows.Forms.SystemInformation.DoubleClickTime + 60);
					_slow.Tick -= _slowly;
					_slowly = delegate
					{
						_slow.Stop();
						if (IsKeyboardFocused && _l._picked.Count == 1 && _l._picked.Contains(KeyOf(f)))
						{
							_l.Rename(f);
						}
					};
					_slow.Tick += _slowly;
					_slow.Start();
				}
				e.Handled = true;
			}
			else if (e.ChangedButton == MouseButton.Right)
			{
				e.Handled = true;
				if (!_right)
				{
					// (the press went to a menu that was open, and closed it)
					_rightOn = i >= 0 ? _l.Data.All[i] : null;
					if (i < 0)
					{
						_l.PickNone();
					}
					else if (!_l._picked.Contains(KeyOf(_l.Data.All[i])))
					{
						_l.Choose(i, false, false);
					}
				}
				FileEntry? on = _rightOn;   // (the one that was pressed and is marked, also when the list has moved under the pointer)
				(_press, _on, _right, _rightOn) = (null, -1, false, null);
				_l.Menu?.Invoke(on);
			}
		}

		private bool _right;

		private FileEntry? _rightOn;

		private EventHandler? _slowly;

		private bool OnName(int i, Point p)
		{
			Rect r = _l.RectOf(i);
			r.Y -= _l._top;
			if (_l._view == FileView.Icons)
			{
				return p.Y > r.Y + _l._icon + 8.0;
			}
			double from = _l._view == FileView.Tiles ? r.X + 66.0 : _l.Pad + 26.0;
			OneLine t = _l.Text(_l.Data.All[i].Shown, _l.Look.Face, _l._view == FileView.Tiles ? 13.0 : _l.NameSize, 600.0, _l.Look.Ink);
			return p.X >= from && p.X <= from + t.Width + 6.0;
		}

		protected override void OnTextInput(TextCompositionEventArgs e)
		{
			base.OnTextInput(e);
			if (e.Text.Length > 0 && !char.IsControl(e.Text[0]) && (e.Text != " " || _l.Typing))
			{
				_l.OnLetters(e.Text);
				e.Handled = true;
			}
		}

		// ----- files brought here

		private DispatcherTimer? _spring;

		private int _springOn = -1;

		protected override void OnDragOver(DragEventArgs e)
		{
			base.OnDragOver(e);
			Point p = e.GetPosition(this);
			int i = _l.At(p);
			string[] files = FilesDrag.PathsOf(e.Data);
			string? target = null;
			int on = -1;
			if (i >= 0 && _l.Data.All[i].Folder && _l.Data.All[i].Was == null && !files.Contains(_l.Data.All[i].Path, StringComparer.OrdinalIgnoreCase))
			{
				(target, on) = (_l.Data.All[i].Path, i);
			}
			else if (_l.Data.Place != FilePlace.Computer && _l.Data.Place.Length > 0)
			{
				target = _l.Data.Place;
			}
			e.Effects = FilesDrag.Effect(e, files, target);
			e.Handled = true;
			bool here = on < 0 && e.Effects != DragDropEffects.None;
			if (e.Effects == DragDropEffects.None)
			{
				on = -1;
			}
			if (_l._drop != on || _l._dropHere != here)
			{
				_l.Size(_l._drop, 1.0);
				_l.Size(on, 1.12);
				(_l._drop, _l._dropHere) = (on, here);
				InvalidateVisual();
			}
			if (_springOn != on)
			{
				_springOn = on;
				_spring?.Stop();
				if (on >= 0)
				{
					// held over a folder: it opens
					_spring ??= new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(900.0) };
					_spring.Tick -= Open;
					_spring.Tick += Open;
					_spring.Start();
				}
			}
			if (p.Y < 24.0 || p.Y > ActualHeight - 24.0)
			{
				_l.To(_l._slide.Target + (p.Y < 24.0 ? -18.0 : 18.0), true);
			}
		}

		private void Open(object? sender, EventArgs e)
		{
			_spring?.Stop();
			if (_springOn >= 0 && _springOn < _l.Count)
			{
				FileEntry f = _l.Data.All[_springOn];
				_springOn = -1;
				_l.Opened?.Invoke(f, false);
			}
		}

		internal void NoDrop()
		{
			_spring?.Stop();
			_springOn = -1;
			if (_l._drop >= 0 || _l._dropHere)
			{
				_l.Size(_l._drop, 1.0);
				(_l._drop, _l._dropHere) = (-1, false);
				InvalidateVisual();
			}
		}

		protected override void OnDragLeave(DragEventArgs e)
		{
			base.OnDragLeave(e);
			NoDrop();
		}

		protected override void OnDrop(DragEventArgs e)
		{
			base.OnDrop(e);
			OnDragOver(e);   // (the list may have changed since the mouse moved last)
			string target = _l._drop >= 0 && _l._drop < _l.Count ? _l.Data.All[_l._drop].Path : _l.Data.Place;
			string[] files = FilesDrag.PathsOf(e.Data);
			DragDropEffects how = FilesDrag.Effect(e, files, target);
			e.Handled = true;
			e.Effects = how;
			NoDrop();
			if (how != DragDropEffects.None)
			{
				_l.Dropped?.Invoke(files, target, how);
			}
		}
	}

	internal Action<int>? Zoomed;

	// ----- the names of the columns

	private sealed class Head : FrameworkElement
	{
		private readonly FileList _l;

		private int _over = -1, _size = -1;

		private double _from, _was;

		private bool _down;

		internal Head(FileList l)
		{
			_l = l;
			ClipToBounds = true;
		}

		private int At(double x, out bool edge)
		{
			edge = false;
			for (int i = 0; i < _l._shown.Count; i++)
			{
				(_, double left, double w) = _l._shown[i];
				if (i > 0 && Math.Abs(x - left) < 5.0)
				{
					edge = true;
					return i;
				}
				if (x >= left && x < left + w)
				{
					return i;
				}
			}
			return -1;
		}

		protected override void OnRender(DrawingContext dc)
		{
			double w = ActualWidth, h = ActualHeight;
			FilesLook k = _l.Look;
			dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
			for (int i = 0; i < _l._shown.Count; i++)
			{
				(FileColumn c, double x, double cw) = _l._shown[i];
				if (i == _over && _size < 0)
				{
					dc.DrawRoundedRectangle(k.Row, null, new Rect(x + 1.0, 1.0, cw - 2.0, h - 2.0), k.Round, k.Round);
				}
				bool sorted = c.Kind == _l.Sort;
				double left = x + (i == 0 ? 8.0 : 6.0);
				OneLine t = _l.Text(c.Title, sorted && k.Mac ? k.Strong : k.Face, 12.0, cw - 26.0, sorted ? k.Ink : k.Ink2);
				double at = c.Right ? Math.Round(x + cw - 10.0 - t.Width) : left;
				t.Draw(dc, at, Math.Round((h - t.Height) / 2.0));
				if (sorted)
				{
					OneLine a = _l.Text(_l.Down ? "\uE70D" : "\uE70E", k.Signs, 8.0, 0.0, k.Ink2);
					if (k.Kind is StyleKind.Windows81 or StyleKind.Windows7 or StyleKind.Windows11)
					{
						a.Draw(dc, Math.Round(x + cw / 2.0 - 4.0), 0.0);
					}
					else
					{
						a.Draw(dc, c.Right ? at - 14.0 : Math.Round(x + cw - 16.0), Math.Round((h - a.Height) / 2.0));
					}
				}
				if (i > 0)
				{
					dc.DrawRectangle(k.Line, null, new Rect(Math.Round(x), 5.0, 1.0, h - 10.0));
				}
			}
			dc.DrawRectangle(k.Line, null, new Rect(0.0, h - 1.0, w, 1.0));
		}

		protected override void OnMouseMove(MouseEventArgs e)
		{
			base.OnMouseMove(e);
			double x = e.GetPosition(this).X;
			if (_size > 0 && e.LeftButton == MouseButtonState.Pressed)
			{
				// the edge follows the pointer; the name takes what is left
				(_l._shown[_size].Column.Width, _l._shown[_size].Column.More) = (Math.Clamp(_was - (x - _from), 56.0, 460.0), 0.0);
				_l.Measure();
				_l.Forget();
				return;
			}
			int i = At(x, out bool edge);
			Cursor = edge ? Cursors.SizeWE : null;
			if (_over != (edge ? -1 : i))
			{
				_over = edge ? -1 : i;
				InvalidateVisual();
			}
		}

		protected override void OnMouseLeave(MouseEventArgs e)
		{
			base.OnMouseLeave(e);
			_over = -1;
			InvalidateVisual();
		}

		protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
		{
			base.OnMouseLeftButtonDown(e);
			int i = At(e.GetPosition(this).X, out bool edge);
			_down = !edge && i >= 0;
			if (edge)
			{
				(_size, _from, _was) = (i, e.GetPosition(this).X, _l._shown[i].W);
				CaptureMouse();
			}
			e.Handled = true;
		}

		protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
		{
			base.OnMouseLeftButtonUp(e);
			if (_size >= 0)
			{
				_size = -1;
				ReleaseMouseCapture();
				_l.Resized?.Invoke();
				return;
			}
			int i = At(e.GetPosition(this).X, out bool edge);
			if (_down && !edge && i >= 0)
			{
				_l.SortBy?.Invoke(_l._shown[i].Column.Kind);
			}
			_down = false;
		}

		protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
		{
			base.OnMouseRightButtonUp(e);
			e.Handled = true;
			_l.HeadMenu?.Invoke(this);
		}
	}

	// ----- for the tests

	internal Point QaCenter(int i)
	{
		Rect r = RectOf(i);
		return new Point(r.X + Math.Min(r.Width / 2.0, 120.0), r.Y - _top + r.Height / 2.0);
	}

	internal FrameworkElement QaBody => _body;

	internal void QaKey(Key k, bool shift = false) { int? _ = null; Move(k switch { Key.Down => _view is FileView.Icons or FileView.Tiles ? Vertical(1) - Math.Max(0, _focus) : 1, Key.Up => _view is FileView.Icons or FileView.Tiles ? Vertical(-1) - Math.Max(0, _focus) : -1, Key.Right => 1, Key.Left => -1, _ => 0 }, shift); }

	internal TextBox? QaEdit => _edit;

	internal void QaChoose(int i, bool range, bool toggle) => Choose(i, range, toggle, false);

	internal void QaScroll(double y) => To(y, false);

	internal IEnumerable<FileEntry> QaSeen()
	{
		for (int i = 0; i < Count; i++)
		{
			Rect r = RectOf(i);
			if (r.Bottom > _top + 1.0 && r.Y < _top + _body.ActualHeight - 1.0)
			{
				yield return Data.All[i];
			}
		}
	}

	internal double QaHeight => _all;
}
