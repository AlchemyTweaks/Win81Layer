#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// The side of a window of files: the user's own folders, in their own order, then the drives and the bin. Folders are dragged
// in to stay there, dragged up and down to change places, and files can be dropped on any of them.
internal sealed class FileSide : FrameworkElement
{
	private sealed class Row
	{
		internal string Name = "";
		internal string? Place;        // null: a heading
		internal FileEntry? Entry;
		internal char Sign;
		internal int Favourite = -1;
		internal double Y, H, In;
		internal bool Line;            // a hairline above it
	}

	private const string OwnFormat = "AlchemyShell.SidePlace";

	private readonly FilesLook _look;

	private readonly FilePictures _pictures;

	private readonly List<Row> _rows = new List<Row>();

	private readonly Dictionary<(string, int, bool, bool), OneLine> _lines = new Dictionary<(string, int, bool, bool), OneLine>();

	private readonly Spring _slide = new Spring(0.0, 0.17, 1.0, 0.4);

	private double _all;

	private int _hover = -1, _drop = -1, _between = -1, _pressed = -1;

	private Point _from;

	private string _at = "";

	internal Action<string, bool>? Opened;

	internal Action<string, bool>? Menu;   // a place, and whether it is one of the user's own

	internal Action<string[], string, DragDropEffects>? Dropped;

	internal Action? Changed;

	internal FileSide(FilesLook look, FilePictures pictures)
	{
		(_look, _pictures) = (look, pictures);
		ClipToBounds = true;
		AllowDrop = true;
		AutomationProperties.SetName(this, "Places");
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
		Fill();
		Drives();
	}

	// The drives are asked away from the UI thread: a sleeping disk takes its time.
	internal void Drives()
	{
		Task.Run(delegate
		{
			FileDrives.Drive[] had = FileDrives.Last, now = FileDrives.Read();
			if (!had.SequenceEqual(now) || had.Length == 0)
			{
				Dispatcher.BeginInvoke((Action)Fill);
			}
		});
	}

	internal string At
	{
		set
		{
			if (_at != value)
			{
				_at = value;
				InvalidateVisual();
			}
		}
	}

	internal void Fill()
	{
		_rows.Clear();
		StyleKind k = _look.Kind;
		bool tree = k is StyleKind.Windows81 or StyleKind.Windows7;
		void Head(string name)
		{
			_rows.Add(new Row { Name = name });
		}
		List<string> own = FilesKept.Favourites();
		if (k != StyleKind.Windows11)
		{
			Head(k == StyleKind.Mac ? "Favourites" : "Favorites");
		}
		for (int i = 0; i < own.Count; i++)
		{
			FileKnown.Known? known = FileKnown.Of(own[i]);
			_rows.Add(new Row { Name = known?.Name ?? FilePlace.NameOf(own[i]), Place = own[i], Favourite = i, Sign = known?.Sign ?? '\uE8B7', In = tree ? 12.0 : 0.0, Entry = Entry(own[i], known?.Role) });
		}
		if (k == StyleKind.Mac)
		{
			Head("Locations");
		}
		_rows.Add(new Row { Name = FilePlace.NameOf(FilePlace.Computer), Place = FilePlace.Computer, Sign = '\uE7F8', Entry = Entry(FilePlace.Computer, "computer"), Line = k != StyleKind.Mac });
		foreach (FileDrives.Drive d in FileDrives.Last)
		{
			_rows.Add(new Row { Name = FileDrives.NameOf(d.Path), Place = d.Path, Sign = d.Type switch { DriveType.CDRom => '\uE958', DriveType.Removable => '\uE88E', DriveType.Network => '\uE8CE', _ => '\uEDA2' }, In = k == StyleKind.Mac ? 0.0 : k == StyleKind.Windows11 ? 14.0 : 12.0,
				Entry = Entry(d.Path, d.Role, d.Size > 0L ? 1.0 - d.Free / (double)d.Size : 0.0) });
		}
		_rows.Add(new Row { Name = FilePlace.NameOf(FilePlace.Bin), Place = FilePlace.Bin, Sign = '\uE74D', Entry = Entry(FilePlace.Bin, "bin") });
		Arrange();
		InvalidateVisual();
	}

	private static FileEntry Entry(string place, string? role, double full = -1.0) => new FileEntry { At = place, Name = place, Is = FileAttributes.Directory, Role = role, Full = full };

	private void Arrange()
	{
		double y = _look.Kind == StyleKind.Mac ? 0.0 : 6.0;
		foreach (Row r in _rows)
		{
			if (r.Line)
			{
				y += _look.Kind == StyleKind.Windows11 ? 13.0 : 10.0;
			}
			if (r.Place == null && y > 8.0)
			{
				y += 10.0;
			}
			r.Y = y;
			r.H = r.Place == null ? _look.Mac ? 24.0 : _look.SideRowH : _look.SideRowH;
			y += r.H;
		}
		_all = y + 8.0;
		_slide.Target = Math.Clamp(_slide.Target, 0.0, Math.Max(0.0, _all - ActualHeight));
		_slide.Jump(_slide.Target);
	}

	protected override void OnRenderSizeChanged(SizeChangedInfo i)
	{
		base.OnRenderSizeChanged(i);
		Arrange();
	}

	private OneLine Text(string s, double size, bool strong, bool faint, double room, Brush ink)
	{
		(string, int, bool, bool) k = (s, (int)room * 100 + (int)(size * 4.0), strong, faint);
		if (!_lines.TryGetValue(k, out OneLine? l))
		{
			if (_lines.Count > 400)
			{
				_lines.Clear();
			}
			_lines[k] = l = new OneLine(s, strong ? _look.Strong : _look.Face, size, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip, room);
		}
		return l;
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
		if (w < 24.0)
		{
			return;
		}
		double top = _slide.Value, pad = _look.Kind is StyleKind.Mac ? 7.0 : _look.Kind == StyleKind.Windows11 ? 6.0 : 3.0;
		for (int i = 0; i < _rows.Count; i++)
		{
			Row r = _rows[i];
			double y = Math.Round(r.Y - top);
			if (r.Line && y > -20.0 && y < h + 20.0 && _look.Kind == StyleKind.Windows11)
			{
				dc.DrawRectangle(_look.Line, null, new Rect(14.0, y - 7.0, w - 28.0, 1.0));
			}
			if (y + r.H < 0.0 || y > h)
			{
				continue;
			}
			if (r.Place == null)
			{
				OneLine t = Text(r.Name, _look.Mac ? 11.0 : 12.5, _look.Mac, _look.Mac, w - 2.0 * pad - 10.0, _look.Mac ? _look.SideInk2 : _look.SideInk);
				t.Draw(dc, pad + (_look.Mac ? 8.0 : 24.0), y + Math.Round((r.H - t.Height) / 2.0));
				if (!_look.Mac)
				{
					OneLine star = new OneLine("\uE734", _look.Signs, 13.0, _look.Sign, dpi);
					star.Draw(dc, pad + 5.0, y + Math.Round((r.H - star.Height) / 2.0));
				}
				continue;
			}
			bool on = string.Equals(r.Place, _at, StringComparison.OrdinalIgnoreCase);
			Rect box = new Rect(pad, y + (_look.Kind == StyleKind.Windows11 ? 1.0 : 0.0), w - 2.0 * pad, r.H - (_look.Kind == StyleKind.Windows11 ? 2.0 : 0.0));
			Pen? edge = _look.Kind is StyleKind.Windows81 or StyleKind.Windows7 ? on ? _look.PickedEdge : _look.RowEdge : null;
			Rect inside = edge == null ? box : new Rect(box.X + 0.5, box.Y + 0.5, box.Width - 1.0, box.Height - 1.0);
			double round = _look.Mac ? 8.0 : _look.Round;
			if (_drop == i)
			{
				dc.DrawRoundedRectangle(_look.Drop, _look.DropEdge, new Rect(box.X + 0.5, box.Y + 0.5, box.Width - 1.0, box.Height - 1.0), round, round);
			}
			else if (on)
			{
				dc.DrawRoundedRectangle(_look.SidePicked, edge, inside, round, round);
			}
			else if (_hover == i && !_look.Mac)
			{
				dc.DrawRoundedRectangle(_look.SideHover, edge, inside, round, round);
			}
			double x = pad + 8.0 + r.In, middle = y + r.H / 2.0;
			Brush ink = on ? _look.SidePickedInk : _look.SideInk;
			if (_look.Mac)
			{
				if (_look.SidePictures && r.Entry != null)
				{
					if (_pictures.Of(r.Entry, (int)Math.Round(18.0 * dpi)) is ImageSource own)
					{
						dc.DrawImage(own, new Rect(x, Math.Round(middle - 9.0), 18.0, 18.0));
					}
				}
				else if (_look.SignPen != null)
				{
					FilesSigns.Draw(dc, r.Entry?.Role, new Point(Math.Round(x), Math.Round(middle - 9.0)), _look.Sign, _look.SignPen);
				}
				else
				{
					OneLine sign = SignOf(r.Sign, on, dpi);
					sign.Draw(dc, Math.Round(x + (18.0 - sign.Width) / 2.0), Math.Round(middle - sign.Height / 2.0));
				}
				x += 26.0;
			}
			else
			{
				if (r.Entry != null && _pictures.Of(r.Entry, (int)Math.Round(16.0 * dpi)) is ImageSource s)
				{
					dc.DrawImage(s, new Rect(x, Math.Round(middle - 8.0), 16.0, 16.0));
				}
				x += 23.0;
			}
			bool gauge = r.Entry is { Full: > 0.0 } && (r.Place.Length == 3);
			OneLine name = Text(r.Name, _look.Mac || _look.Kind == StyleKind.Windows11 ? 13.0 : 12.5, false, on, box.Right - x - (gauge ? 38.0 : 8.0), ink);
			name.Draw(dc, x, Math.Round(middle - name.Height / 2.0));
			if (gauge)
			{
				FileList.Gauge(dc, _look, r.Entry!.Full, new Rect(box.Right - 34.0, Math.Round(middle - 2.0), 26.0, _look.Mac || _look.Kind == StyleKind.Windows11 ? 4.0 : 6.0));
			}
		}
		if (_between >= 0)
		{
			double y = LineAt(_between) - top;
			dc.DrawRectangle(_look.Accent, null, new Rect(pad + 4.0, Math.Round(y) - 1.0, w - 2.0 * pad - 8.0, 2.0));
		}
		if (_all > h + 1.0 && IsMouseOver)
		{
			double size = Math.Max(24.0, h * h / _all);
			dc.DrawRoundedRectangle(_look.Pal.ScrollThumb, null, new Rect(w - 5.0, (h - size) * (top / Math.Max(1.0, _all - h)), 3.0, size), 1.5, 1.5);
		}
	}

	private readonly Dictionary<(char, bool), OneLine> _signs = new Dictionary<(char, bool), OneLine>();

	private OneLine SignOf(char c, bool on, double dpi)
	{
		if (!_signs.TryGetValue((c, on), out OneLine? l))
		{
			_signs[(c, on)] = l = new OneLine(c.ToString(), _look.Signs, 15.0, _look.Pal.HighContrast ? on ? _look.SidePickedInk : _look.SideInk : _look.Sign, dpi);
		}
		return l;
	}

	private double LineAt(int favourite)
	{
		Row? r = _rows.Find(x => x.Favourite == favourite) ?? _rows.LastOrDefault(x => x.Favourite >= 0);
		return r == null ? _rows[0].Y + _rows[0].H : r.Favourite == favourite ? r.Y : r.Y + r.H;
	}

	private int Find(Point p)
	{
		double y = p.Y + _slide.Value;
		return _rows.FindIndex(r => y >= r.Y && y < r.Y + r.H);
	}

	// ----- the mouse

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		Point p = e.GetPosition(this);
		if (_pressed >= 0 && e.LeftButton == MouseButtonState.Pressed && _rows[_pressed].Favourite >= 0 && (p - _from).Length > 6.0)
		{
			int row = _pressed;
			_pressed = -1;
			ReleaseMouseCapture();
			DataObject data = new DataObject();
			data.SetData(OwnFormat, _rows[row].Place!);
			try { DragDrop.DoDragDrop(this, data, DragDropEffects.Move); }
			catch (Exception ex) { Logger.Log("Files: side: " + ex.Message); }
			NoDrop();
			return;
		}
		int i = Find(p);
		if (i >= 0 && _rows[i].Place == null)
		{
			i = -1;
		}
		if (_hover != i)
		{
			_hover = i;
			ToolTip = i >= 0 && !FilePlace.IsMade(_rows[i].Place!) ? _rows[i].Place : null;
			InvalidateVisual();
		}
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		base.OnMouseLeave(e);
		_hover = -1;
		InvalidateVisual();
	}

	protected override void OnMouseDown(MouseButtonEventArgs e)
	{
		base.OnMouseDown(e);
		int i = Find(e.GetPosition(this));
		if (i < 0 || _rows[i].Place is not string place)
		{
			return;
		}
		e.Handled = true;
		if (e.ChangedButton == MouseButton.Left)
		{
			(_pressed, _from) = (i, e.GetPosition(this));
			CaptureMouse();
		}
		else if (e.ChangedButton == MouseButton.Middle)
		{
			Opened?.Invoke(place, true);
		}
	}

	protected override void OnMouseUp(MouseButtonEventArgs e)
	{
		base.OnMouseUp(e);
		int i = Find(e.GetPosition(this));
		if (e.ChangedButton == MouseButton.Left)
		{
			int was = _pressed;
			_pressed = -1;
			ReleaseMouseCapture();
			if (was >= 0 && was == i)
			{
				e.Handled = true;
				Opened?.Invoke(_rows[i].Place!, Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
			}
		}
		else if (e.ChangedButton == MouseButton.Right && i >= 0 && _rows[i].Place is string place)
		{
			e.Handled = true;
			Menu?.Invoke(place, _rows[i].Favourite >= 0);
		}
	}

	protected override void OnMouseWheel(MouseWheelEventArgs e)
	{
		base.OnMouseWheel(e);
		e.Handled = true;
		double most = Math.Max(0.0, _all - ActualHeight);
		_slide.Go(Math.Clamp(_slide.Target - e.Delta / 120.0 * 3.0 * _look.SideRowH, 0.0, most), MacSprings.Of27.Scroll);
		if (Motion.Enabled)
		{
			Frames.Run(Step);
		}
		else
		{
			_slide.Jump(_slide.Target);
			InvalidateVisual();
		}
	}

	private bool Step(double dt)
	{
		bool more = _slide.Step(dt);
		InvalidateVisual();
		return more;
	}

	// ----- what is dropped here

	private DispatcherTimer? _spring;

	private int _springOn = -1;

	protected override void OnDragOver(DragEventArgs e)
	{
		base.OnDragOver(e);
		e.Handled = true;
		e.Effects = DragDropEffects.None;
		Point p = e.GetPosition(this);
		int i = Find(p), drop = -1, between = -1;
		double y = p.Y + _slide.Value;
		string? moved = e.Data.GetDataPresent(OwnFormat) ? e.Data.GetData(OwnFormat) as string : null;
		string[] files = moved != null ? Array.Empty<string>() : FilesDrag.PathsOf(e.Data);
		int count = _rows.Count(r => r.Favourite >= 0);
		bool near = i >= 0 && (_rows[i].Favourite >= 0 || _rows[i].Place == null && i == 0);
		if (near && (moved != null || files.Length > 0 && files.All(Directory.Exists)))
		{
			Row r = _rows[i];
			double part = (y - r.Y) / r.H;
			if (r.Place == null)
			{
				between = 0;
			}
			else if (moved != null ? part < 0.5 : part < 0.25)
			{
				between = r.Favourite;
			}
			else if (moved != null || part > 0.75)
			{
				between = Math.Min(count, r.Favourite + 1);
			}
		}
		if (between >= 0)
		{
			e.Effects = moved != null ? DragDropEffects.Move : e.AllowedEffects.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link : DragDropEffects.Copy;
		}
		else if (i >= 0 && _rows[i].Place is string place && files.Length > 0)
		{
			e.Effects = FilesDrag.Effect(e, files, place);
			drop = e.Effects == DragDropEffects.None && place != FilePlace.Computer ? -1 : i;
		}
		if (_drop != drop || _between != between)
		{
			(_drop, _between) = (drop, between);
			InvalidateVisual();
		}
		if (_springOn != drop)
		{
			_springOn = drop;
			_spring?.Stop();
			if (drop >= 0)
			{
				_spring ??= new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(900.0) };
				_spring.Tick -= Spring;
				_spring.Tick += Spring;
				_spring.Start();
			}
		}
	}

	private void Spring(object? sender, EventArgs e)
	{
		_spring?.Stop();
		if (_springOn >= 0 && _springOn < _rows.Count && _rows[_springOn].Place is string place && place != FilePlace.Bin)
		{
			Opened?.Invoke(place, false);
		}
	}

	private void NoDrop()
	{
		_spring?.Stop();
		(_springOn, _drop, _between) = (-1, -1, -1);
		InvalidateVisual();
	}

	protected override void OnDragLeave(DragEventArgs e)
	{
		base.OnDragLeave(e);
		NoDrop();
	}

	protected override void OnDrop(DragEventArgs e)
	{
		base.OnDrop(e);
		OnDragOver(e);
		(int drop, int between) = (_drop, _between);
		string? moved = e.Data.GetDataPresent(OwnFormat) ? e.Data.GetData(OwnFormat) as string : null;
		string[] files = moved != null ? new[] { moved } : FilesDrag.PathsOf(e.Data);
		DragDropEffects how = e.Effects;
		string? place = drop >= 0 ? _rows[drop].Place : null;
		NoDrop();
		if (between >= 0)
		{
			Put(files, between);
			e.Effects = DragDropEffects.Link;   // (the folder itself stays where it is)
		}
		else if (place != null && how != DragDropEffects.None)
		{
			Dropped?.Invoke(files, place, how);
		}
	}

	internal void Put(string[] places, int at)
	{
		List<string> own = FilesKept.Favourites();
		at = Math.Clamp(at, 0, own.Count);
		foreach (string p in places)
		{
			int had = own.FindIndex(x => x.Equals(p, StringComparison.OrdinalIgnoreCase));
			if (had >= 0)
			{
				own.RemoveAt(had);
				if (had < at)
				{
					at--;
				}
			}
			own.Insert(at++, p);
		}
		FilesKept.Favourites(own);
		Changed?.Invoke();
	}

	internal void Remove(string place)
	{
		List<string> own = FilesKept.Favourites();
		own.RemoveAll(x => x.Equals(place, StringComparison.OrdinalIgnoreCase));
		FilesKept.Favourites(own);
		Changed?.Invoke();
	}

	protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

	private sealed class Peer : FrameworkElementAutomationPeer
	{
		internal Peer(FileSide s) : base(s) { }

		protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;
	}

	internal IReadOnlyList<string> QaPlaces => _rows.Where(r => r.Place != null).Select(r => r.Place!).ToList();

	internal Rect QaRect(string place)
	{
		Row r = _rows.First(x => x.Place == place);
		return new Rect(0.0, r.Y - _slide.Value, ActualWidth, r.H);
	}
}

// The way to the folder shown, each part a button and each arrow the folders beside it; a click behind them makes it a line
// to type in, which completes the names of folders by itself.
internal sealed class FileWay : Grid
{
	private readonly FilesLook _look;

	private readonly Crumbs _crumbs;

	private readonly TextBox _text;

	private string _place = "";

	private bool _own;   // the text changes by itself

	internal Action<string, bool>? Opened;

	internal Action<string>? Typed;

	internal Action<string, UIElement, double>? Inside;   // the folders in this one, below this point

	internal Action<string[], string, DragDropEffects>? Dropped;

	internal Action? Left;

	internal Action<string>? Copied;

	internal Action<string, UIElement>? Menu;   // for this part of the way

	private readonly FilesButton _copy;

	private DispatcherTimer? _done;

	internal FileWay(FilesLook look, FilePictures pictures, bool field)
	{
		_look = look;
		if (field)
		{
			Children.Add(new Border { Background = look.Field, BorderBrush = look.FieldEdge, BorderThickness = new Thickness(1.0), CornerRadius = new CornerRadius(look.Kind == StyleKind.Windows11 ? 5.0 : look.Mac ? 6.0 : look.Kind == StyleKind.Windows7 ? 2.0 : 0.0), SnapsToDevicePixels = true });
		}
		_crumbs = new Crumbs(this, pictures) { Margin = new Thickness(field ? 1.0 : 0.0) };
		Children.Add(_crumbs);
		_text = new TextBox { Visibility = Visibility.Collapsed, Background = Brushes.Transparent, BorderThickness = default, Foreground = look.Ink, CaretBrush = look.Ink, SelectionBrush = look.Accent, MinHeight = 0.0, FontFamily = look.Face.FontFamily, FontSize = 13.0, Margin = new Thickness(9.0, 0.0, 9.0, 1.0), VerticalContentAlignment = VerticalAlignment.Center, Template = PcSettingsWindow.PlainTextBoxTemplate(), FocusVisualStyle = null };
		AutomationProperties.SetName(_text, "Address");
		Children.Add(_text);
		_text.PreviewKeyDown += OnKey;
		_text.TextChanged += OnText;
		_text.LostKeyboardFocus += delegate { Done(); };
		_copy = new FilesButton(look, 0xE8C8, "", "Copy the path (Ctrl+Shift+C)", CopyShown) { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Height = look.Kind == StyleKind.Windows11 || look.Mac ? 24.0 : 20.0, SignSize = 13.0, Margin = new Thickness(0.0, 0.0, 3.0, 0.0), Visibility = Visibility.Collapsed };
		Children.Add(_copy);
		System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(this, true);
	}

	internal bool Typing => _text.IsKeyboardFocused;

	internal string Place
	{
		set
		{
			(_place, _chosen) = (value, null);
			Show();
		}
	}

	private string? _chosen;

	// A file that is chosen: the way goes on to it. null: only to the folder.
	internal string? Chosen
	{
		set
		{
			if (_chosen != value)
			{
				_chosen = value;
				Show();
			}
		}
	}

	// The whole of what is shown, as it is copied.
	internal string? Whole => _chosen ?? (FilePlace.IsMade(_place) || _place.Length == 0 ? null : _place);

	private void Show()
	{
		if (_chosen != null && Path.GetDirectoryName(_chosen) is string dir)
		{
			_crumbs.Show(dir, Path.GetFileName(_chosen));
		}
		else
		{
			_crumbs.Show(_place);
		}
		CopyThere();
	}

	private void CopyThere()
	{
		bool there = Whole != null && _text.Visibility != Visibility.Visible;
		_copy.Visibility = there ? Visibility.Visible : Visibility.Collapsed;
		Thickness room = new Thickness(_look.Mac ? 0.0 : 1.0, _look.Mac ? 0.0 : 1.0, there ? 32.0 : 1.0, _look.Mac ? 0.0 : 1.0);
		if (_crumbs.Margin != room)
		{
			_crumbs.Margin = room;
		}
	}

	private void CopyShown()
	{
		if (Whole is string path)
		{
			Copied?.Invoke(path);
			_copy.Shows(0xE73E, "");
			if (_done == null)
			{
				_done = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1300.0) };
				_done.Tick += delegate
				{
					_done.Stop();
					_copy.Shows(0xE8C8, "");
				};
			}
			_done.Stop();
			_done.Start();
		}
	}

	internal void Refresh() => _crumbs.InvalidateVisual();

	// As "C:\Users\..." instead of names with arrows between them.
	internal static bool Plainly => FilesKept.Get("way") == "text";

	internal void Again() => Show();

	internal string? QaWhole => Whole;

	internal string QaText => _text.Text;

	internal bool QaCopy => _copy.Visibility == Visibility.Visible && _copy.ActualWidth > 10.0;

	internal void Type(string? begin = null)
	{
		_own = true;
		_text.Text = begin ?? Whole ?? FilePlace.NameOf(_place);
		_own = false;
		_crumbs.Visibility = Visibility.Collapsed;
		_text.Visibility = Visibility.Visible;
		CopyThere();
		_text.Focus();
		_text.SelectAll();
	}

	private void Done()
	{
		if (_text.Visibility == Visibility.Visible)
		{
			_text.Visibility = Visibility.Collapsed;
			_crumbs.Visibility = Visibility.Visible;
			CopyThere();
		}
	}

	private void OnKey(object sender, KeyEventArgs e)
	{
		if (e.Key == Key.Enter)
		{
			e.Handled = true;
			string t = _text.Text;
			Left?.Invoke();
			Done();
			Typed?.Invoke(t);
		}
		else if (e.Key == Key.Escape)
		{
			e.Handled = true;
			Left?.Invoke();
			Done();
		}
		else if (e.Key == Key.Tab && _text.SelectionLength > 0)
		{
			e.Handled = true;
			_text.Select(_text.Text.Length, 0);
		}
		else if (e.Key is Key.Back or Key.Delete)
		{
			_deleted = true;
		}
	}

	private bool _deleted;

	private int _asked;

	// "C:\Us" becomes "C:\Us|ers|", the added letters chosen, so that typing on replaces them.
	private void OnText(object sender, TextChangedEventArgs e)
	{
		bool deleted = _deleted;
		_deleted = false;
		int asked = ++_asked;
		if (_own || deleted || !Typing || _text.CaretIndex != _text.Text.Length)
		{
			return;
		}
		string t = _text.Text;
		int cut = t.LastIndexOf('\\');
		if (cut < 2 || cut == t.Length - 1 || t[1] != ':')
		{
			return;
		}
		Task.Run(delegate
		{
			string? name = null;
			try
			{
				name = new DirectoryInfo(t.Substring(0, cut + 1)).EnumerateDirectories(t.Substring(cut + 1) + "*").Where(d => (d.Attributes & FileAttributes.Hidden) == 0).Select(d => d.Name).OrderBy(n => n, Comparer<string>.Create(FileReader.Names)).FirstOrDefault();
			}
			catch
			{
			}
			if (name == null)
			{
				return;
			}
			Dispatcher.BeginInvoke((Action)delegate
			{
				if (asked == _asked && _text.Text == t && _text.CaretIndex == t.Length && Typing)
				{
					_own = true;
					_text.Text = t.Substring(0, cut + 1) + name;
					_text.Select(t.Length, _text.Text.Length - t.Length);
					_own = false;
				}
			});
		});
	}

	private sealed class Crumbs : FrameworkElement
	{
		private readonly FileWay _way;

		private readonly FilePictures _pictures;

		private readonly List<(string Place, string Name)> _parts = new List<(string, string)>();

		private readonly List<(int Part, Rect At, bool Arrow)> _seen = new List<(int, Rect, bool)>();

		private int _hover = -1, _drop = -1;

		private FileEntry? _entry;

		internal Crumbs(FileWay way, FilePictures pictures)
		{
			(_way, _pictures) = (way, pictures);
			ClipToBounds = true;
			AllowDrop = true;
			AutomationProperties.SetName(this, "Path");
			TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		}

		private bool _plain;

		private int _file = -1;   // the part that is the chosen file

		internal void Show(string place, string? file = null)
		{
			_parts.Clear();
			_plain = Plainly && !FilePlace.IsMade(place);
			foreach (string p in FilePlace.Way(place))
			{
				if (!_plain || !FilePlace.IsMade(p))
				{
					_parts.Add((p, !_plain ? FileKnown.Of(p)?.Name ?? FilePlace.NameOf(p) : _parts.Count == 0 ? p.TrimEnd('\\') : Path.GetFileName(p) is { Length: > 0 } n ? n : p));
				}
			}
			_file = file == null ? -1 : _parts.Count;
			if (file != null)
			{
				_parts.Add((Path.Combine(place, file), file));
			}
			string? role = place == FilePlace.Computer ? "computer" : place == FilePlace.Bin ? "bin" : place.Length == 3 ? Array.Find(FileDrives.Last, d => d.Path.Equals(place, StringComparison.OrdinalIgnoreCase))?.Role ?? "drive" : FileKnown.Of(place)?.Role;
			_entry = new FileEntry { At = place, Name = Path.GetFileName(place), Is = FileAttributes.Directory, Role = role };
			InvalidateVisual();
		}

		protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

		protected override void OnRender(DrawingContext dc)
		{
			double w = ActualWidth, h = ActualHeight, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
			FilesLook k = _way._look;
			_seen.Clear();
			double x = k.Mac ? 8.0 : 7.0, size = k.Mac ? 12.0 : 13.0;
			if (_entry != null && _pictures.Of(_entry, (int)Math.Round(16.0 * dpi)) is ImageSource s)
			{
				dc.DrawImage(s, new Rect(x, Math.Round((h - 16.0) / 2.0), 16.0, 16.0));
			}
			x += 21.0;
			OneLine[] names = _parts.Select((p, i) => new OneLine(p.Name, k.Face, size, k.Mac && i < _parts.Count - 1 ? k.Ink2 : k.Ink, dpi, 220.0)).ToArray();
			OneLine arrow = _plain ? new OneLine("\\", k.Face, size, k.Ink2, dpi) : new OneLine("\uE76C", k.Signs, 8.0, k.Ink2, dpi);
			double Arrow = _plain ? 7.0 : 17.0, Side = _plain ? 2.0 : 5.0;
			// from the left what does not fit goes
			int first = 0;
			double all = names.Sum(n => n.Width + 2.0 * Side + Arrow);
			while (first < names.Length - 1 && all > w - x - 6.0)
			{
				all -= names[first].Width + 2.0 * Side + Arrow;
				first++;
			}
			if (first > 0)
			{
				OneLine dots = new OneLine("\u2026", k.Face, size, k.Ink2, dpi);
				Mark(dc, first - 1, new Rect(x, 0.0, dots.Width + 8.0, h), false, k);
				dots.Draw(dc, x + 4.0, Math.Round((h - dots.Height) / 2.0));
				x += dots.Width + 10.0;
			}
			for (int i = first; i < names.Length; i++)
			{
				double wide = names[i].Width + 2.0 * Side;
				Mark(dc, i, new Rect(x, 0.0, wide, h), false, k);
				names[i].Draw(dc, x + Side, Math.Round((h - names[i].Height) / 2.0) - (k.Kind == StyleKind.Windows11 ? 1.0 : 0.0));
				x += wide;
				if (i < names.Length - 1 || (!k.Mac && !_plain && _parts[i].Place != FilePlace.Bin))
				{
					Mark(dc, i, new Rect(x, 0.0, Arrow, h), true, k);
					arrow.Draw(dc, x + Math.Round((Arrow - arrow.Width) / 2.0), Math.Round((h - arrow.Height) / 2.0) + (_plain ? k.Kind == StyleKind.Windows11 ? -1.0 : 0.0 : 1.0));
					x += Arrow;
				}
			}
		}

		private void Mark(DrawingContext dc, int part, Rect at, bool arrow, FilesLook k)
		{
			int n = _seen.Count;
			_seen.Add((part, at, arrow));
			Rect r = new Rect(at.X, 3.0, at.Width, Math.Max(0.0, at.Height - 6.0));
			if (_drop == n)
			{
				dc.DrawRoundedRectangle(k.Drop, k.DropEdge, r, k.Round, k.Round);
			}
			else if (_hover == n && part != _file && (!arrow || (!k.Mac && !_plain)))
			{
				dc.DrawRoundedRectangle(k.SideHover, k.RowEdge, k.RowEdge == null ? r : new Rect(r.X + 0.5, r.Y + 0.5, r.Width - 1.0, r.Height - 1.0), k.Round, k.Round);
			}
		}

		private int At(Point p) => _seen.FindIndex(s => s.At.Contains(p));

		protected override void OnMouseMove(MouseEventArgs e)
		{
			base.OnMouseMove(e);
			int i = At(e.GetPosition(this));
			Cursor = i < 0 ? Cursors.IBeam : null;
			if (i != _hover)
			{
				_hover = i;
				InvalidateVisual();
			}
		}

		protected override void OnMouseLeave(MouseEventArgs e)
		{
			base.OnMouseLeave(e);
			_hover = -1;
			InvalidateVisual();
		}

		protected override void OnMouseDown(MouseButtonEventArgs e)
		{
			base.OnMouseDown(e);
			int i = At(e.GetPosition(this));
			if (e.ChangedButton == MouseButton.Left && (i < 0 || _seen[i].Part == _file))
			{
				e.Handled = true;
				_way.Type();
			}
			else if (e.ChangedButton is MouseButton.Left or MouseButton.Middle && i >= 0)
			{
				e.Handled = true;
				(int part, Rect at, bool arrow) = _seen[i];
				if (arrow && !_way._look.Mac && !_plain)
				{
					_way.Inside?.Invoke(_parts[part].Place, this, at.X);
				}
				else if (!arrow)
				{
					_way.Opened?.Invoke(_parts[part].Place, e.ChangedButton == MouseButton.Middle || Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
				}
			}
		}

		protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
		{
			base.OnMouseRightButtonUp(e);
			e.Handled = true;
			int i = At(e.GetPosition(this));
			_way.Menu?.Invoke(i >= 0 ? _parts[_seen[i].Part].Place : _way.Whole ?? _way._place, this);
		}

		protected override void OnDragOver(DragEventArgs e)
		{
			base.OnDragOver(e);
			int i = At(e.GetPosition(this));
			string[] files = FilesDrag.PathsOf(e.Data);
			e.Effects = i >= 0 && !_seen[i].Arrow && _seen[i].Part != _file ? FilesDrag.Effect(e, files, _parts[_seen[i].Part].Place) : DragDropEffects.None;
			e.Handled = true;
			int drop = e.Effects == DragDropEffects.None ? -1 : i;
			if (drop != _drop)
			{
				_drop = drop;
				InvalidateVisual();
			}
		}

		protected override void OnDragLeave(DragEventArgs e)
		{
			base.OnDragLeave(e);
			_drop = -1;
			InvalidateVisual();
		}

		protected override void OnDrop(DragEventArgs e)
		{
			base.OnDrop(e);
			OnDragOver(e);
			if (_drop >= 0)
			{
				_way.Dropped?.Invoke(FilesDrag.PathsOf(e.Data), _parts[_seen[_drop].Part].Place, e.Effects);
			}
			_drop = -1;
			InvalidateVisual();
		}
	}
}

// The tabs of a window of files. Drawn; they can be dragged to change places.
internal sealed class FileTabs : FrameworkElement
{
	private readonly FilesLook _look;

	private readonly List<(string Name, string Place)> _tabs = new List<(string, string)>();

	private int _on, _hover = -1, _dragged = -1;

	private bool _cross, _plusOver;

	private double _from;

	internal Action<int>? Chosen, Closed;

	internal Action<int, int>? Moved;

	internal Action? Added;

	internal Action<int>? Menu;

	internal Action<int, Point>? Torn;   // let go outside the row, at this point of the screen

	internal Action<string[], string, DragDropEffects>? Dropped;

	internal FileTabs(FilesLook look)
	{
		_look = look;
		_rim = new Pen(look.Rim, 1.0);
		_rim.Freeze();
		ClipToBounds = true;
		AllowDrop = true;
		AutomationProperties.SetName(this, "Tabs");
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(this, true);
	}

	internal void Show(IEnumerable<(string, string)> tabs, int on)
	{
		int count = _tabs.Count;
		_tabs.Clear();
		_tabs.AddRange(tabs);
		bool moved = _on != on;
		_on = on;
		if (Whole && ActualWidth > 0.0)
		{
			// the lifted piece glides to the tab that was chosen, as in the switches of a telephone
			_glide.Go(on, MacSprings.Of27.Control);
			if (count != _tabs.Count || !Motion.Enabled || !IsVisible)
			{
				_glide.Jump(on);
			}
			else if (moved)
			{
				Frames.Run(Glide);
			}
		}
		else
		{
			_glide.Jump(on);
		}
		// the row grows by a tab, or closes up
		_long.Go(_tabs.Count, MacSprings.Of27.Move);
		if (Whole && count > 0 && count != _tabs.Count && Motion.Enabled && IsVisible && ActualWidth > 0.0)
		{
			Frames.Run(Grow);
		}
		else if (count != _tabs.Count || !Whole)
		{
			_long.Jump(_tabs.Count);
		}
		InvalidateMeasure();
		InvalidateVisual();
	}

	private readonly Spring _glide = new Spring(0.0, 0.28, 0.86, 0.002);   // counted in tabs

	internal double QaMark => _glide.Value;

	private bool Glide(double dt)
	{
		bool more = _glide.Step(dt);
		InvalidateVisual();
		return more;
	}

	private readonly Spring _long = new Spring(0.0, 0.24, 1.0, 0.004);   // how many tabs long the row is drawn

	private bool Grow(double dt)
	{
		bool more = _long.Step(dt);
		InvalidateVisual();
		return more;
	}

	private double Drawn => Whole ? _long.Value : _tabs.Count;

	private bool Whole => _look.Mac;   // on a Mac the tabs share the whole width

	private double Plus => Whole ? 38.0 : 32.0;

	private const double Widest = 232.0;   // (one tab alone would be a bar across the whole window)

	private readonly Pen _rim;

	private double Each(double w) => _tabs.Count == 0 ? 0.0 : Whole ? Math.Min(Widest, (w - Plus) / _tabs.Count) : Math.Min(_look.Kind == StyleKind.Windows11 ? 220.0 : 190.0, Math.Max(60.0, (w - Plus) / _tabs.Count));

	protected override Size MeasureOverride(Size a) => new Size(double.IsInfinity(a.Width) || !Whole ? Math.Min(a.Width, _tabs.Count * 220.0 + Plus) : a.Width, double.IsNaN(Height) ? 30.0 : Height);

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, each = Each(w), dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		StyleKind k = _look.Kind;
		if (k != StyleKind.Windows11)
		{
			dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));   // (the free part of the row can be held too)
		}
		if (Whole && _tabs.Count > 0)
		{
			double tall = h - 8.0, long_ = Math.Round(Drawn * each), x = Math.Round(Math.Clamp(_glide.Value, -0.02, _tabs.Count - 0.98) * each);
			dc.DrawRoundedRectangle(_look.Sunk, _rim, new Rect(0.5, 2.5, Math.Max(0.0, long_ - 1.0), tall - 1.0), tall / 2.0, tall / 2.0);
			dc.PushClip(new RectangleGeometry(new Rect(0.0, 0.0, long_, h)));
			dc.DrawRoundedRectangle(_look.Pal.HighContrast ? _look.SidePicked : _look.Lifted, _look.Pal.HighContrast ? null : _rim, new Rect(x + 2.5, 4.5, Math.Max(0.0, Math.Round(each) - 5.0), tall - 5.0), tall / 2.0 - 2.0, tall / 2.0 - 2.0);
		}
		for (int i = 0; i < _tabs.Count; i++)
		{
			Rect r = new Rect(Math.Round(i * each), 0.0, Math.Round((i + 1) * each) - Math.Round(i * each), h);
			bool on = i == _on, over = i == _hover;
			if (k == StyleKind.Windows11)
			{
				Rect box = new Rect(r.X + 2.0, 7.0, r.Width - 4.0, h - 7.0);
				if (on)
				{
					dc.DrawGeometry(_look.Pal.Rest || _look.Pal.HighContrast ? _look.SidePicked : _look.Bar, null, Top(box, 7.0));
				}
				else if (over)
				{
					dc.DrawRoundedRectangle(_look.SideHover, null, new Rect(box.X, box.Y, box.Width, box.Height - 4.0), 6.0, 6.0);
				}
				r = box;
			}
			else if (k == StyleKind.Mac)
			{
				Rect box = new Rect(r.X + 3.0, 5.0, r.Width - 6.0, h - 14.0);
				if (over && !on)
				{
					dc.DrawRoundedRectangle(_look.SideHover, null, box, box.Height / 2.0, box.Height / 2.0);
				}
				r = new Rect(r.X, 2.0, r.Width, h - 8.0);
			}
			else
			{
				Rect box = new Rect(r.X + 0.5, on ? 1.5 : 3.5, r.Width - 1.0, h);
				dc.DrawRectangle(on ? _look.Page : over ? _look.Row : _look.Bar, _look.FarEdge, box);
			}
			if (i == _drop)
			{
				Rect into = Whole ? new Rect(r.X + 3.0, 5.0, r.Width - 6.0, h - 14.0) : r;
				dc.DrawRoundedRectangle(_look.Drop, _look.DropEdge, into, Whole ? into.Height / 2.0 : _look.Round, Whole ? into.Height / 2.0 : _look.Round);
			}
			OneLine name = new OneLine(_tabs[i].Name, _look.Face, 12.5, on ? _look.Ink : _look.Ink2, dpi, Math.Max(20.0, r.Width - 44.0));
			bool leaves = i == _dragged && _out;
			if (leaves)
			{
				dc.PushOpacity(0.35);
			}
			name.Draw(dc, Math.Round(Whole ? r.X + (r.Width - name.Width) / 2.0 : r.X + 12.0), Math.Round(r.Y + (r.Height - name.Height) / 2.0));
			if (leaves)
			{
				dc.Pop();
			}
			if ((over || (on && !Whole)) && !leaves)
			{
				Point m = CrossAt(r);
				if (over && _cross)
				{
					dc.DrawRoundedRectangle(_look.SidePicked, null, new Rect(m.X - 8.0, m.Y - 8.0, 16.0, 16.0), 4.0, 4.0);
				}
				Pen p = new Pen(_look.Ink2, 1.1);
				dc.DrawLine(p, new Point(m.X - 3.5, m.Y - 3.5), new Point(m.X + 3.5, m.Y + 3.5));
				dc.DrawLine(p, new Point(m.X + 3.5, m.Y - 3.5), new Point(m.X - 3.5, m.Y + 3.5));
			}
			if (Whole && i > 0 && i != _on && i != _on + 1)
			{
				dc.DrawRectangle(_look.Line, null, new Rect(r.X, 11.0, 1.0, h - 26.0));
			}
		}
		if (Whole && _tabs.Count > 0)
		{
			dc.Pop();
		}
		Rect plus = PlusAt(w);
		plus.X = Whole ? Math.Round(Drawn * each) : plus.X;
		dc.DrawRectangle(Brushes.Transparent, null, plus);
		if (Whole)
		{
			dc.DrawEllipse(_plusOver ? _look.Lifted : _look.Glassy, _rim, new Point(plus.X + 21.0, plus.Y + plus.Height / 2.0), 14.5, 14.5);
		}
		else if (_plusOver)
		{
			dc.DrawRoundedRectangle(_look.SideHover, null, new Rect(plus.X + 3.0, plus.Y + (plus.Height - 24.0) / 2.0, 26.0, 24.0), _look.Round, _look.Round);
		}
		Point c = new Point(Whole ? plus.X + 21.0 : Math.Round(plus.X + plus.Width / 2.0) + 0.5, Whole ? plus.Y + plus.Height / 2.0 : Math.Round(plus.Y + plus.Height / 2.0) + 0.5);
		Pen ink = new Pen(_look.Ink, 1.0);
		dc.DrawLine(ink, new Point(c.X - 5.0, c.Y), new Point(c.X + 5.0, c.Y));
		dc.DrawLine(ink, new Point(c.X, c.Y - 5.0), new Point(c.X, c.Y + 5.0));
	}

	private Rect PlusAt(double w)
	{
		double top = _look.Kind == StyleKind.Windows11 ? 7.0 : 0.0;
		if (Whole)
		{
			return new Rect(Math.Round(_tabs.Count * Each(w)), 2.0, Plus, Math.Max(0.0, ActualHeight - 8.0));
		}
		return new Rect(Math.Min(w - Plus, Math.Round(_tabs.Count * Each(w))), top, Plus, Math.Max(0.0, ActualHeight - top - (Whole ? 1.0 : 0.0)));
	}

	private Point CrossAt(Rect r) => new Point(Math.Round(Whole ? r.X + 19.0 : r.Right - 15.0) + 0.5, Math.Round(r.Y + r.Height / 2.0) - (Whole ? 0.5 : -0.5));

	private static Geometry Top(Rect r, double round)
	{
		StreamGeometry g = new StreamGeometry();
		using (StreamGeometryContext c = g.Open())
		{
			c.BeginFigure(new Point(r.X - round, r.Bottom), true, true);
			c.ArcTo(new Point(r.X, r.Bottom - round), new Size(round, round), 0.0, false, SweepDirection.Counterclockwise, false, false);
			c.LineTo(new Point(r.X, r.Y + round), false, false);
			c.ArcTo(new Point(r.X + round, r.Y), new Size(round, round), 0.0, false, SweepDirection.Clockwise, false, false);
			c.LineTo(new Point(r.Right - round, r.Y), false, false);
			c.ArcTo(new Point(r.Right, r.Y + round), new Size(round, round), 0.0, false, SweepDirection.Clockwise, false, false);
			c.LineTo(new Point(r.Right, r.Bottom - round), false, false);
			c.ArcTo(new Point(r.Right + round, r.Bottom), new Size(round, round), 0.0, false, SweepDirection.Counterclockwise, false, false);
		}
		g.Freeze();
		return g;
	}

	private int At(Point p, out bool cross)
	{
		double each = Each(ActualWidth);
		int i = each <= 0.0 ? -1 : (int)(p.X / each);
		cross = false;
		if (i < 0 || i >= _tabs.Count || PlusAt(ActualWidth).Contains(p))
		{
			return -1;
		}
		Rect r = new Rect(i * each + (Whole ? 0.0 : 2.0), 0.0, each - (Whole ? 0.0 : 4.0), ActualHeight);
		cross = Math.Abs(p.X - CrossAt(r).X) < 9.0;
		return i;
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		Point p = e.GetPosition(this);
		int i = At(p, out bool cross);
		bool plus = PlusAt(ActualWidth).Contains(p);
		if (_dragged >= 0 && e.LeftButton == MouseButtonState.Pressed)
		{
			Leaving(p);
		}
		if (_dragged >= 0 && !_out && e.LeftButton == MouseButtonState.Pressed && Math.Abs(p.X - _from) > 8.0 && i >= 0 && i != _dragged)
		{
			Moved?.Invoke(_dragged, i);
			_dragged = i;
			_from = p.X;
		}
		if (i != _hover || cross != _cross || plus != _plusOver)
		{
			(_hover, _cross, _plusOver) = (i, cross, plus);
			ToolTip = plus ? "New tab (Ctrl+T)\nThe right button shows more" : i >= 0 ? cross ? "Close tab (Ctrl+W)" : FilePlace.IsMade(_tabs[i].Place) ? null : _tabs[i].Place : null;
			InvalidateVisual();
		}
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		base.OnMouseLeave(e);
		(_hover, _cross, _plusOver) = (-1, false, false);
		InvalidateVisual();
	}

	protected override void OnMouseDown(MouseButtonEventArgs e)
	{
		base.OnMouseDown(e);
		Point p = e.GetPosition(this);
		int i = At(p, out bool cross);
		if (i < 0 && !PlusAt(ActualWidth).Contains(p))
		{
			// the free part of the row: two clicks make a tab, holding it moves the window
			if (e.ChangedButton == MouseButton.Left && _look.Kind != StyleKind.Windows11)
			{
				e.Handled = true;
				if (e.ClickCount == 2)
				{
					Added?.Invoke();
				}
				else if (Window.GetWindow(this) is { WindowState: WindowState.Normal } window && e.ButtonState == MouseButtonState.Pressed)
				{
					window.DragMove();
				}
			}
			return;
		}
		e.Handled = true;
		if (e.ChangedButton == MouseButton.Left)
		{
			if (i < 0)
			{
				Added?.Invoke();
			}
			else if (cross && (i == _hover || i == _on))
			{
				Closed?.Invoke(i);
			}
			else
			{
				(_dragged, _from) = (i, p.X);
				CaptureMouse();
				Chosen?.Invoke(i);
			}
		}
		else if (e.ChangedButton == MouseButton.Middle && i >= 0)
		{
			Closed?.Invoke(i);
		}
	}

	protected override void OnMouseUp(MouseButtonEventArgs e)
	{
		base.OnMouseUp(e);
		(int dragged, bool torn) = (_dragged, _out && e.ChangedButton == MouseButton.Left);
		Settle();
		ReleaseMouseCapture();
		if (torn && dragged >= 0 && dragged < _tabs.Count)
		{
			e.Handled = true;
			Point at = PointToScreen(e.GetPosition(this));
			Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, (Action)(() => Torn?.Invoke(dragged, at)));
		}
		else if (e.ChangedButton == MouseButton.Right)
		{
			e.Handled = true;
			Menu?.Invoke(At(e.GetPosition(this), out _));
		}
	}

	protected override void OnLostMouseCapture(MouseEventArgs e)
	{
		base.OnLostMouseCapture(e);
		Settle();
	}

	// ----- a tab that is drawn out of the row: its name goes with the pointer

	private bool _out;

	private System.Windows.Controls.Primitives.Popup? _name;

	private void Leaving(Point p)
	{
		bool out_ = p.Y < -22.0 || p.Y > ActualHeight + 22.0 || p.X < -60.0 || p.X > ActualWidth + 60.0;
		if (out_ != _out)
		{
			_out = out_;
			if (out_)
			{
				TextBlock text = new TextBlock { Text = _tabs[_dragged].Name, FontFamily = _look.Face.FontFamily, FontSize = 12.5, Foreground = _look.Ink, MaxWidth = 220.0, TextTrimming = TextTrimming.CharacterEllipsis };
				Border card = new Border { Background = _look.Pal.Card, BorderBrush = _look.Pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = new CornerRadius(_look.Mac ? 14.0 : _look.Round), Padding = new Thickness(14.0, 5.0, 14.0, 6.0), Child = text };
				_name = new System.Windows.Controls.Primitives.Popup { PlacementTarget = this, Placement = System.Windows.Controls.Primitives.PlacementMode.RelativePoint, AllowsTransparency = true, IsHitTestVisible = false, Child = card };
			}
			Close();
			InvalidateVisual();
		}
		if (_name != null)
		{
			(_name.HorizontalOffset, _name.VerticalOffset) = (p.X + 14.0, p.Y + 12.0);
			_name.IsOpen = true;
		}

		void Close()
		{
			if (!_out && _name != null)
			{
				_name.IsOpen = false;
				_name = null;
			}
		}
	}

	private void Settle()
	{
		(_dragged, _out) = (-1, false);
		if (_name != null)
		{
			_name.IsOpen = false;
			_name = null;
			InvalidateVisual();
		}
	}

	// Whether this point of the screen lies on the row, and where a tab would come in there.
	internal bool Holds(Point at)
	{
		Point p = PointFromScreen(at);
		return p.X >= 0.0 && p.X <= ActualWidth && p.Y >= -6.0 && p.Y <= ActualHeight + 6.0;
	}

	internal int PlaceAt(Point at)
	{
		double each = Each(ActualWidth);
		return each <= 0.0 ? 0 : (int)Math.Round(PointFromScreen(at).X / each);
	}

	internal bool QaOut => _out && _name is { IsOpen: true };

	internal void QaTear(int i, Point p)
	{
		_dragged = i;
		Leaving(p);
	}

	internal void QaSettle() => Settle();

	private long _since;

	private int _over = -1, _drop = -1;

	// files can be let go on a tab, which is its folder; held over it for a moment they bring it to the front
	protected override void OnDragOver(DragEventArgs e)
	{
		base.OnDragOver(e);
		e.Handled = true;
		int i = At(e.GetPosition(this), out _);
		e.Effects = i >= 0 ? FilesDrag.Effect(e, FilesDrag.PathsOf(e.Data), _tabs[i].Place) : DragDropEffects.None;
		int drop = e.Effects == DragDropEffects.None ? -1 : i;
		if (drop != _drop)
		{
			_drop = drop;
			InvalidateVisual();
		}
		long now = Environment.TickCount64;
		if (i != _over)
		{
			(_over, _since) = (i, now);
		}
		else if (i >= 0 && i != _on && now - _since > 500L)
		{
			_since = now;
			Chosen?.Invoke(i);
		}
	}

	protected override void OnDragLeave(DragEventArgs e)
	{
		base.OnDragLeave(e);
		(_over, _drop) = (-1, -1);
		InvalidateVisual();
	}

	protected override void OnDrop(DragEventArgs e)
	{
		base.OnDrop(e);
		OnDragOver(e);
		int i = _drop;
		(_over, _drop) = (-1, -1);
		InvalidateVisual();
		if (i >= 0)
		{
			Dropped?.Invoke(FilesDrag.PathsOf(e.Data), _tabs[i].Place, e.Effects);
		}
	}

	internal Rect QaRect(int i) => new Rect(i * Each(ActualWidth), 0.0, Each(ActualWidth), ActualHeight);
}

// How large the icons are: a line and a knob.
internal sealed class FileZoom : FrameworkElement
{
	internal static readonly int[] Sizes = { 32, 48, 64, 96, 128, 192, 256 };

	private readonly FilesLook _look;

	private int _at = 2;

	internal Action<int>? Chosen;

	internal FileZoom(FilesLook look)
	{
		_look = look;
		(Width, Height) = (92.0, 20.0);
		ToolTip = "Size of the icons (Ctrl and the wheel)";
		AutomationProperties.SetName(this, "Icon size");
	}

	internal static int Near(int px) => Enumerable.Range(0, Sizes.Length).OrderBy(i => Math.Abs(Sizes[i] - px)).First();

	internal int Size
	{
		set
		{
			_at = Near(value);
			InvalidateVisual();
		}
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, y = Math.Round(ActualHeight / 2.0), x = Math.Round(6.0 + (w - 12.0) * _at / (Sizes.Length - 1));
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, ActualHeight));
		dc.DrawRoundedRectangle(_look.Pal.ScrollThumb, null, new Rect(4.0, y - 1.5, w - 8.0, 3.0), 1.5, 1.5);
		dc.DrawRoundedRectangle(_look.Sign, null, new Rect(4.0, y - 1.5, x - 4.0, 3.0), 1.5, 1.5);
		if (_look.Kind is StyleKind.Windows81 or StyleKind.Windows7)
		{
			dc.DrawRectangle(_look.Ink, null, new Rect(x - 3.0, y - 6.0, 6.0, 12.0));
		}
		else
		{
			dc.DrawEllipse(_look.Ink, null, new Point(x, y), 5.0, 5.0);
		}
	}

	private void Take(double x)
	{
		int at = (int)Math.Round(Math.Clamp((x - 6.0) / (ActualWidth - 12.0), 0.0, 1.0) * (Sizes.Length - 1));
		if (at != _at)
		{
			_at = at;
			InvalidateVisual();
			Chosen?.Invoke(Sizes[at]);
		}
	}

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonDown(e);
		CaptureMouse();
		Take(e.GetPosition(this).X);
		e.Handled = true;
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		if (IsMouseCaptured)
		{
			Take(e.GetPosition(this).X);
		}
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonUp(e);
		ReleaseMouseCapture();
	}
}
