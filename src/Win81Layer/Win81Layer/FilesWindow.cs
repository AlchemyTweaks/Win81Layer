#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Win81Layer;

// The launcher's own window for files, in the manner of the shell: a Mac's, that of Windows 11, of Windows 8.1 or of Windows 7.
// One window has several tabs and one list; folders are read away from the UI thread and watched while they are shown.
internal sealed partial class FilesWindow : Window
{
	private sealed record Step(string Place, double Offset, string? Pick);

	private sealed class Tab
	{
		internal string Place = FilePlace.Computer;
		internal readonly List<Step> Back = new List<Step>(), Ahead = new List<Step>();
		internal double Offset;
		internal string? Pick;
	}

	private static readonly List<FilesWindow> Open_ = new List<FilesWindow>();

	internal static bool IsOpen => Open_.Count > 0;

	internal static IReadOnlyList<FilesWindow> Live => Open_;

	private readonly FilesLook _look;

	private readonly FilePictures _pictures;

	private readonly List<Tab> _tabs = new List<Tab> { new Tab() };

	private Tab _tab;

	private FileManner _manner = new FileManner(FileView.Details, 64, FileSort.Name, false, FileGroup.None);

	private readonly FileList _list;

	private FileSide _side = null!;

	private FileWay _way = null!;

	private FileTabs _strip = null!;

	private FileZoom _zoom = null!;

	private FileDetails _details = null!;

	private TextBox _search = null!;

	private TextBlock _cue = null!, _title = null!, _count = null!;

	private Grid _host = null!;           // where the list, or the columns, are

	private ColumnDefinition _sideColumn = null!, _detailsColumn = null!;

	private RowDefinition _tabRow = null!;

	private UIElement _tabHolder = null!;

	private readonly List<(FilesButton Button, Func<bool> Can)> _ables = new List<(FilesButton, Func<bool>)>();

	private readonly List<(FilesButton Button, Func<bool> On)> _marks = new List<(FilesButton, Func<bool>)>();

	private CancellationTokenSource? _reading, _finding;

	private FileWatch? _watch;

	private DispatcherTimer? _said, _find;

	private bool _over, _late, _hidden, _ends;

	private string? _rename;   // what has just been made and is to get its name

	private double _lastRead;

	// What is to be chosen once a minimized window is there again.
	private string? _latePick;

	private FileReader.Listing? _found;   // what the search shows; null: the folder itself

	private nint _handle;

	private long _began;

	internal nint Handle => _handle;

	internal StyleKind Kind => _look.Kind;

	internal string Place => _tab.Place;

	// ----- opening

	// place null: This PC. pick: what is chosen there.
	internal static FilesWindow? Open(string? place, string? pick = null, bool front = true)
	{
		long t0 = Stopwatch.GetTimestamp();
		string? at = FilePlace.Of(place, out string? file);
		if (at == null)
		{
			return null;
		}
		pick ??= file;
		FilesWindow w = new FilesWindow(at, pick, t0);
		w.Put();
		w.ShowActivated = front;
		w.Show();
		if (front)
		{
			WindowUtil.ToFront(w);
		}
		return w;
	}

	private static FilesWindow? _lastFront;

	// A folder that is opened from anywhere else: the tab that shows it already, else a tab more in the window used last, else a window.
	internal static FilesWindow? Bring(string place, string? pick)
	{
		FilesWindow? w = Open_.Find(x => x.IsActive) ?? (_lastFront != null && Open_.Contains(_lastFront) ? _lastFront : Open_.LastOrDefault());
		if (w == null || FilesKept.Get("elsewhere") == "window")
		{
			return Open(place, pick);
		}
		if (FilePlace.Of(place, out string? file) is not string at)
		{
			return null;
		}
		pick ??= file;
		bool Same(Tab t) => t.Place.Equals(at, StringComparison.OrdinalIgnoreCase);
		if (!w._tabs.Exists(Same) && Open_.Find(x => x._tabs.Exists(Same)) is FilesWindow other)
		{
			w = other;
		}
		if (w._tabs.Find(Same) is Tab there)
		{
			if (there != w._tab)
			{
				there.Pick = pick ?? there.Pick;
				w.ToTab(there);
			}
			else if (pick != null)
			{
				w.Go(at, pick);
			}
		}
		else
		{
			w.NewTab(at, pick: pick);
		}
		if (w.WindowState == WindowState.Minimized)
		{
			SystemCommands.RestoreWindow(w);
		}
		w.Activate();
		WindowUtil.ToFront(w);
		return w;
	}

	// A tab that was drawn out of a window, or sent away by its menu: a window of its own, with the way it had gone. at: where it
	// was let go, in the pixels of the screen.
	private static void OpenTab(Tab t, Point? at)
	{
		FilesWindow w = new FilesWindow(t.Place, t.Pick, Stopwatch.GetTimestamp());
		w._tabs[0] = w._tab = t;
		w.Put();
		w.WindowState = WindowState.Normal;
		if (at is Point p)
		{
			System.Drawing.Rectangle s = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)p.X, (int)p.Y)).WorkingArea;
			double k = MonitorDpi.ScaleFor(s);
			w.Left = Math.Clamp(p.X / k - 120.0, s.Left / k, Math.Max(s.Left / k, s.Right / k - w.Width));
			w.Top = Math.Clamp(p.Y / k - 24.0, s.Top / k, Math.Max(s.Top / k, s.Bottom / k - w.Height));
		}
		w.Titles();
		w.Show();
		WindowUtil.ToFront(w);
	}

	// The tab leaves this window, which ends with its last one.
	private void Release(Tab t)
	{
		if (t == _tab)
		{
			(t.Offset, t.Pick) = (_front.Offset, _front.Focused is FileEntry f ? FileList.KeyOf(f) : null);
		}
		int i = _tabs.IndexOf(t);
		if (_tabs.Count == 1)
		{
			Close();
			return;
		}
		_tabs.RemoveAt(i);
		if (t == _tab)
		{
			ToTab(_tabs[Math.Min(i, _tabs.Count - 1)]);
		}
		else
		{
			Titles();
		}
	}

	// Drawn out of the row of tabs and let go: into the row of another of these windows, or into a window of its own.
	private void TornOut(int i, Point at)
	{
		Tab t = _tabs[i];
		FilesWindow? other = Open_.Find(x => x != this && x.WindowState != WindowState.Minimized && x._strip.IsVisible && x._strip.Holds(at));
		if (other == null && _tabs.Count == 1)
		{
			return;   // (it has a window of its own)
		}
		Release(t);
		if (other != null)
		{
			other._tabs.Insert(Math.Clamp(other._strip.PlaceAt(at), 0, other._tabs.Count), t);
			other.ToTab(t);
			other.Activate();
			WindowUtil.ToFront(other);
		}
		else
		{
			OpenTab(t, at);
		}
	}

	// Another program named files in a folder it has just opened here: these are chosen.
	internal static void Choose(string place, IReadOnlyList<string> names)
	{
		FilesWindow? w = Open_.Find(x => x._tab.Place.Equals(place, StringComparison.OrdinalIgnoreCase)) ?? Bring(place, names[0]);
		if (w == null)
		{
			return;
		}
		if (w._front.Data.Place.Equals(place, StringComparison.OrdinalIgnoreCase) && w._front.Data.All.Length > 0)
		{
			for (int i = 0; i < names.Count; i++)
			{
				w._front.Pick(names[i], show: i == 0, add: i > 0);
			}
		}
		if (w._front.PickedCount == 0)
		{
			w.Reload(names[0]);   // still being read, or newer than what is shown
		}
	}

	internal static FilesWindow? Of(nint window) => Open_.Find(w => w._handle == window);

	private void Put()
	{
		System.Drawing.Rectangle s = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
		double k = MonitorDpi.ScaleFor(s);
		WindowStartupLocation = WindowStartupLocation.Manual;
		Width = Math.Min(Width, s.Width / k - 40.0);
		Height = Math.Min(Height, s.Height / k - 40.0);
		int others = Open_.Count(w => w != this) % 6;
		Left = s.Left / k + Math.Clamp((s.Width / k - Width) / 2.0 + others * 28.0, 0.0, Math.Max(0.0, s.Width / k - Width));
		Top = s.Top / k + Math.Clamp((s.Height / k - Height) / 2.0 + others * 28.0, 0.0, Math.Max(0.0, s.Height / k - Height));
		if (FilesKept.Get("max") == "1" && Open_.Count <= 1)
		{
			WindowState = WindowState.Maximized;
		}
	}

	// wish: another program asks for a file, and this is the window to choose it in (FilesWindow.Pick.cs).
	internal FilesWindow(string place, string? pick = null, long began = 0, StyleKind? kind = null, bool? glass = null, PickWish? wish = null)
	{
		_wish = wish;
		_kindNow = wish?.Type ?? 0;
		_began = began == 0 ? Stopwatch.GetTimestamp() : began;
		_look = new FilesLook(kind ?? FilesLook.Wanted(SettingsStore.FastSnapshot), glass ?? WindowGlass.On);
		_tab = _tabs[0];
		_tab.Place = place;
		(_hidden, _, _ends) = FileReader.Windows();
		_hidden = FilesKept.Get("hidden") is string h ? h == "1" : _hidden;
		_ends = FilesKept.Get("ends") is string n ? n == "0" : _ends;
		// The folder is read while the window is being made
		_manner = FilesKept.Manner(place, Kind);
		FileReader.Wish how = WishNow();
		CancellationTokenSource stop = _reading = new CancellationTokenSource();
		Task<FileReader.Listing>? first = wish is { Known: false } ? null : Task.Run(() => FileReader.Read(place, how, stop.Token));

		_pictures = new FilePictures(Dispatcher, Pictured);
		_pulse = new FilesPulse(Dispatcher, () => $"{_manner.View} {_manner.Icon}, {_front?.Count ?? 0} item(s), {_pictures.Waiting} picture(s) on their way");
		Title = FilePlace.NameOf(place);
		WindowStyle = WindowStyle.None;
		ResizeMode = ResizeMode.CanResize;
		string[] size = (FilesKept.Get(Choosing ? "pick size" : "size") ?? "").Split('x');
		Width = size.Length == 2 && double.TryParse(size[0], out double wide) && double.IsFinite(wide) ? Math.Clamp(wide, 520.0, 4000.0) : Choosing ? 880.0 : Kind == StyleKind.Mac ? 960.0 : 1020.0;
		Height = size.Length == 2 && double.TryParse(size[1], out double high) && double.IsFinite(high) ? Math.Clamp(high, 340.0, 4000.0) : Choosing ? 560.0 : 620.0;
		MinWidth = Choosing ? 620.0 : 520.0;
		MinHeight = 340.0;
		UseLayoutRounding = true;
		FontFamily = _look.Face.FontFamily;
		FontSize = 13.0;
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		double caption = Kind switch { StyleKind.Mac => 56.0, StyleKind.Windows11 => 40.0, StyleKind.Windows81 => 30.0, _ => 66.0 };
		WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = caption, ResizeBorderThickness = new Thickness(6.0), GlassFrameThickness = WindowGlass.Frame(_look.Glass), CornerRadius = default, UseAeroCaptionButtons = false });
		Background = _look.Glass ? Brushes.Transparent : _look.Page;
		Foreground = _look.Ink;
		Resources["Hub.ScrollThumb"] = _look.Pal.ScrollThumb;
		Resources["Hub.ScrollThumbHover"] = _look.Pal.ScrollThumbHover;
		Resources["MenuAccent"] = _look.Accent;
		Resources["Metro81.TextSelection"] = _look.Accent;
		_list = NewList();
		_list.Zoomed = Zoom;
		_front = _list;
		Icon = PictureOf(place);
		Content = Build();
		if (Choosing)
		{
			ShowInTaskbar = false;
			ResizeMode = ResizeMode.CanResize;
			TakesDrops();
			Closing += delegate { Once(GaveUp); };
		}
		SourceInitialized += OnHandle;
		PreviewKeyDown += OnKey;
		PreviewMouseDown += delegate(object _, MouseButtonEventArgs e)
		{
			if (e.ChangedButton == MouseButton.XButton1)
			{
				e.Handled = true;
				Back();
			}
			else if (e.ChangedButton == MouseButton.XButton2)
			{
				e.Handled = true;
				Ahead();
			}
		};
		IsVisibleChanged += delegate { _pulse.Run(IsActive && IsVisible); };
		Deactivated += delegate { _pulse.Run(false); };
		Activated += delegate { _pulse.Run(true); };
		Activated += delegate
		{
			_lastFront = Choosing ? _lastFront : this;
			FileUndo.Said = Say;
			CutStill();
			if (_late)
			{
				Reload();
			}
			_side.Drives();
			// (another window may have changed how folders show)
			if (!Finding && _handle != 0 && FilesKept.Manner(_tab.Place, Kind) is FileManner now && now != _manner)
			{
				_manner = now;
				Marks();
				Reload();
			}
		};
		StateChanged += delegate
		{
			if (WindowState != WindowState.Minimized && _late)
			{
				Reload();
			}
		};
		SizeChanged += delegate { Narrow(); };
		if (!Choosing)
		{
			ShellTheme.Changed += Recolour;   // (one for choosing keeps its colours for the moment it is there)
		}
		Closed += delegate { Finish(); };
		ContentRendered += delegate { Logger.Log($"Files: open in {Stopwatch.GetElapsedTime(_began).TotalMilliseconds:0} ms, {_list.Count} item(s), read in {_lastRead:0.0} ms"); };
		if (!Choosing)
		{
			Open_.Add(this);
		}

		Titles();
		if (first != null)
		{
			First(first, stop, pick);
		}
		Loaded += delegate { NameFirst(); };
	}

	// With the first picture come the files, unless the folder takes its time
	private void First(Task<FileReader.Listing> first, CancellationTokenSource stop, string? pick)
	{
		try
		{
			if (first.Wait(120))
			{
				Take(first.Result, false, 0.0, pick);
			}
			else
			{
				first.ContinueWith(t => Dispatcher.BeginInvoke((Action)delegate
				{
					if (t.IsCompletedSuccessfully && !stop.IsCancellationRequested && !_over)
					{
						Take(t.Result, false, 0.0, pick);
					}
				}));
			}
		}
		catch (AggregateException ex)
		{
			Logger.Log("Files: " + ex.InnerException?.Message);
		}
	}

	// The window made and laid out once without being shown, while nobody is at the PC, so that the first opening after a start
	// of the shell is like any other.
	internal static void Rehearse()
	{
		if (IsOpen)
		{
			return;
		}
		long t0 = Stopwatch.GetTimestamp();
		string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		foreach (string place in new[] { FilePlace.Computer, home })
		{
			FilesWindow w = new FilesWindow(place);
			try
			{
				FrameworkElement root = (FrameworkElement)w.Content;
				w.Content = null;
				foreach (object key in w.Resources.Keys)
				{
					root.Resources[key] = w.Resources[key];
				}
				Size size = new Size(w.Width, w.Height);
				root.Measure(size);
				root.Arrange(new Rect(size));
			}
			finally
			{
				w.Close();
				w.Finish();   // (a window that was never shown does not say that it is closed)
			}
		}
		Logger.Log($"Files: made ready in {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms");
	}

	private void OnHandle(object? sender, EventArgs e)
	{
		_handle = new WindowInteropHelper(this).Handle;
		RenderDevice.Follow(this);
		Look.RoundWindow(_handle);
		WindowGlass.Moves(_handle);
		if (_look.Glass)
		{
			WindowGlass.Put(_handle, _look.Dark);
		}
		HwndSource? source = HwndSource.FromHwnd(_handle);
		source?.AddHook(PcSettingsWindow.FillsTheRoom);
		source?.AddHook(WindowEdges.Hook);
		source?.AddHook(Hook);
		if (Choosing)
		{
			NoBoxes(_handle);
		}
		else
		{
			OwnWindows.Put(_handle, OwnWindows.Explorer, "Files");
		}
	}

	private nint Hook(nint window, int what, nint w, nint l, ref bool handled)
	{
		if (what == 0x219 && w is 0x8000 or 0x8004 or 7)   // a drive came or went
		{
			_side.Drives();
			if (_tab.Place == FilePlace.Computer)
			{
				Reload();
			}
		}
		else if (what == 0x20E && _columnRoom != null)   // the wheel pushed sideways, or two fingers on a touchpad
		{
			handled = true;
			ColumnsBy((short)((w >> 16) & 0xFFFF));
		}
		else if (what == 0x319)   // the keys of a mouse or keyboard for back and forward
		{
			int key = (int)((l >> 16) & 0xFFF);
			if (key is 1 or 2)
			{
				handled = true;
				if (key == 1)
				{
					Back();
				}
				else
				{
					Ahead();
				}
				return 1;
			}
		}
		return 0;
	}

	private void Finish()
	{
		if (_over)
		{
			return;
		}
		_over = true;
		Open_.Remove(this);
		_lastFront = _lastFront == this ? null : _lastFront;
		ShellTheme.Changed -= Recolour;
		if (_handle != 0)
		{
			if (!Choosing)
			{
				OwnWindows.Gone(_handle);
			}
			if (WindowState == WindowState.Normal && ActualWidth > 0.0)
			{
				FilesKept.Set(Choosing ? "pick size" : "size", ActualWidth.ToString("0") + "x" + ActualHeight.ToString("0"));
			}
			if (!Choosing)
			{
				FilesKept.Set("max", WindowState == WindowState.Maximized ? "1" : null);
			}
		}
		_reading?.Cancel();
		_finding?.Cancel();
		_watch?.Dispose();
		_said?.Stop();
		_find?.Stop();
		_details?.Stop();
		foreach (FileWatch f in _columnWatches)
		{
			f.Dispose();
		}
		_pictures.Close();
		_pulse.Dispose();
		if (FileUndo.Said == Say)
		{
			FileUndo.Said = null;
		}
		if (Open_.Count == 0)
		{
			FilesSearch.Close();
			AfterWindow.Closed();
		}
	}

	// Light or dark, or another manner: every window is made again where it stands.
	private void Recolour(object? sender, EventArgs e) => Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
	{
		if (!_over)
		{
			Again();
		}
	});

	// Something about how folders show was changed in PC settings.
	internal static void Remanner()
	{
		(bool hidden, _, bool ends) = FileReader.Windows();
		foreach (FilesWindow w in Open_.ToArray())
		{
			w._hidden = FilesKept.Get("hidden") is string h ? h == "1" : hidden;
			w._ends = FilesKept.Get("ends") is string n ? n == "0" : ends;
			w._manner = FilesKept.Manner(w._tab.Place, w.Kind);
			w.Marks();
			w.Reload();
		}
	}

	// Another profile of the shell: windows that follow it change with it.
	internal static void Follow()
	{
		if (Open_.Exists(w => w.Kind != FilesLook.Now))
		{
			Restyle();
		}
	}

	internal static void Restyle()
	{
		foreach (FilesWindow w in Open_.ToArray())
		{
			w.Again();
		}
	}

	private void Again()
	{
		FilePictures.Forget();
		(Rect at, WindowState state, bool active) = (WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds, WindowState, IsActive);
		FilesWindow w = new FilesWindow(_tab.Place, _front.Focused?.Path) { WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = active };
		w._tabs.Clear();
		w._tabs.AddRange(_tabs);
		w._tab = _tab;
		w.Titles();
		if (!at.IsEmpty)
		{
			(w.Left, w.Top, w.Width, w.Height) = (at.X, at.Y, at.Width, at.Height);
		}
		w.Show();
		w.WindowState = state;
		if (active)
		{
			w.Activate();   // (showing it is not enough while the old one still has the front)
		}
		Close();
	}

	private ImageSource? PictureOf(string place)
	{
		string role = place == FilePlace.Computer ? "computer" : place == FilePlace.Bin ? "bin" : FileKnown.Of(place)?.Role ?? "folder";
		try { return FilePictures.System(role, 32, IconSets.Active(SettingsStore.FastSnapshot)); }
		catch { return null; }
	}

	private FileList NewList()
	{
		FileList l = new FileList(_look, _pictures);
		l.Opened = OpenOne;
		l.Chosen = delegate { Picked(l); };
		l.Menu = e => FileMenu(l, e);
		l.HeadMenu = HeadMenu;
		l.SortBy = by => SortBy(by);
		l.Renamed = Renamed;
		l.Dropped = Drop;
		l.GotKeys = delegate { Front(l); };
		l.Resized = KeepColumns;
		(l.One, l.Fixed) = (OneOnly, Choosing);
		return l;
	}

	private readonly FilesPulse _pulse;

	// Pictures that came: whatever shows files draws itself again, once for many.
	private void Pictured(bool small)
	{
		_list.Marked();
		foreach (FileList l in _columns)
		{
			l.Marked();
		}
		_details.Came();
		if (small)   // (those of rows, of the side and of the way)
		{
			_side.InvalidateVisual();
			_way.Refresh();
		}
	}

	// ----- where we are

	private FileReader.Wish WishNow() => new FileReader.Wish(_manner.Sort, _manner.Down, _manner.View == FileView.Columns ? FileGroup.None : _manner.Group, _hidden, _ends, FoldersFirst: FilesKept.Get("mixed") != "1", Only: OnlyNow);

	// Folders that were shown a moment ago, for going back and for the other tabs: they are there at once and are read again after.
	private readonly List<(string Place, FileReader.Wish Wish, FileReader.Listing Data)> _shownBefore = new List<(string, FileReader.Wish, FileReader.Listing)>();

	private void Remember(FileReader.Listing data, FileReader.Wish wish)
	{
		_shownBefore.RemoveAll(x => x.Place.Equals(data.Place, StringComparison.OrdinalIgnoreCase));
		if (data.Trouble == null)
		{
			_shownBefore.Add((data.Place, wish, data));
		}
		while (_shownBefore.Count > 10 || (_shownBefore.Count > 1 && _shownBefore.Sum(x => x.Data.All.Length) > 25000))
		{
			_shownBefore.RemoveAt(0);
		}
	}

	internal void Go(string place, string? pick = null, bool remember = true, double offset = 0.0)
	{
		bool same = string.Equals(place, _tab.Place, StringComparison.OrdinalIgnoreCase);
		if (same && !Finding && _find is not { IsEnabled: true })   // (words that were typed a moment ago are not looked for any more)
		{
			Reload(pick);
			return;
		}
		if (remember && !same)
		{
			_tab.Back.Add(new Step(_tab.Place, _front.Offset, _front.Focused is FileEntry f ? FileList.KeyOf(f) : null));
			if (_tab.Back.Count > 100)
			{
				_tab.Back.RemoveAt(0);
			}
			_tab.Ahead.Clear();
		}
		int from = !FilePlace.IsMade(_tab.Place) && (place == FilePlace.Computer || _tab.Place.StartsWith(place.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) ? -1 : 1;
		_tab.Place = place;
		ShowPlace(pick, offset, from);
	}

	private int? _comes;   // from which side the next folder comes in: 1 deeper, -1 back, 0 another tab

	private void ShowPlace(string? pick, double offset, int from = 1)
	{
		_comes = from;
		EndFind();
		_manner = FilesKept.Manner(_tab.Place, Kind);
		Titles();
		Read(false, offset, pick);
	}

	internal void Back()
	{
		if (Finding)
		{
			EndFind();
			Reload();
			return;
		}
		if (_tab.Back.Count > 0)
		{
			Step to = _tab.Back[^1];
			_tab.Back.RemoveAt(_tab.Back.Count - 1);
			_tab.Ahead.Add(new Step(_tab.Place, _front.Offset, _front.Focused is FileEntry f ? FileList.KeyOf(f) : null));
			_tab.Place = to.Place;
			ShowPlace(to.Pick, to.Offset, -1);
		}
	}

	internal void Ahead()
	{
		if (_tab.Ahead.Count > 0)
		{
			Step to = _tab.Ahead[^1];
			_tab.Ahead.RemoveAt(_tab.Ahead.Count - 1);
			_tab.Back.Add(new Step(_tab.Place, _front.Offset, _front.Focused is FileEntry f ? FileList.KeyOf(f) : null));
			_tab.Place = to.Place;
			ShowPlace(to.Pick, to.Offset);
		}
	}

	private ContextMenu WayBack(bool back)
	{
		List<Step> steps = back ? _tab.Back : _tab.Ahead;
		return Menu(Enumerable.Range(1, Math.Min(15, steps.Count)).Select(n =>
		{
			string place = steps[^n].Place;
			return (object?)Leaf((FileKnown.Of(place)?.Name ?? FilePlace.NameOf(place)).Replace("_", "__"), 0xE8B7, delegate
			{
				if (Finding)
				{
					EndFind();
				}
				List<Step> from = back ? _tab.Back : _tab.Ahead, to = back ? _tab.Ahead : _tab.Back;
				for (int i = 1; i < n && from.Count > 1; i++)
				{
					to.Add(new Step(_tab.Place, 0.0, null));
					_tab.Place = from[^1].Place;
					from.RemoveAt(from.Count - 1);
				}
				if (back)
				{
					Back();
				}
				else
				{
					Ahead();
				}
			});
		}).ToArray());
	}

	internal void Up()
	{
		string from = _tab.Place;
		if (FilePlace.Above(from) is string above)
		{
			Go(above, from);
		}
	}

	internal void Reload(string? pick = null)
	{
		if (Finding)
		{
			Find(quiet: true);
			return;
		}
		Read(true, 0.0, pick);
	}

	private void Read(bool again, double offset = 0.0, string? pick = null)
	{
		if (WindowState == WindowState.Minimized && again)
		{
			_late = true;
			_latePick = pick ?? _latePick;
			return;
		}
		_late = false;
		if (again)
		{
			pick ??= _latePick;
		}
		_latePick = null;
		_reading?.Cancel();
		CancellationTokenSource stop = _reading = new CancellationTokenSource();
		string place = _tab.Place;
		FileReader.Wish wish = WishNow();
		if (_manner.View == FileView.Columns && !FilePlace.IsMade(place))
		{
			ShowColumns(place, pick, again);
			return;
		}
		if (!again)
		{
			int known = _shownBefore.FindIndex(x => x.Wish == wish && x.Place.Equals(place, StringComparison.OrdinalIgnoreCase));
			if (known >= 0)
			{
				Take(_shownBefore[known].Data, false, offset, pick);
				again = true;
				(offset, pick) = (0.0, null);
			}
		}
		Task<FileReader.Listing> read = Task.Run(() => FileReader.Read(place, wish, stop.Token));
		// What is there in a moment is shown at once, without the old folder under the new name in between
		try
		{
			if (!again && read.Wait(24))
			{
				Take(read.Result, again, offset, pick);
				return;
			}
		}
		catch (AggregateException)
		{
		}
		read.ContinueWith(t => Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate
		{
			if (t.IsCompletedSuccessfully && !stop.IsCancellationRequested && !_over && !Finding)
			{
				Take(t.Result, again, offset, pick);
			}
			else if (t.IsFaulted)
			{
				Logger.Log("Files: " + t.Exception?.InnerException?.Message);
			}
		}));
	}

	private void Take(FileReader.Listing data, bool again, double offset, string? pick)
	{
		_lastRead = data.Ms;
		Remember(data, WishNow());
		if (again && data.Trouble != null && !FilePlace.IsMade(data.Place) && !Directory.Exists(data.Place))
		{
			// the folder was taken away while it was shown: up to the first one there is
			string? up = FilePlace.Above(data.Place);
			while (up != null && !FilePlace.IsMade(up) && !Directory.Exists(up))
			{
				up = FilePlace.Above(up);
			}
			Go(up ?? FilePlace.Computer, remember: false);
			return;
		}
		if (_manner.View == FileView.Columns && !FilePlace.IsMade(data.Place) && !Finding)
		{
			ShowColumns(data.Place, pick, again);
			return;
		}
		NoColumns();
		Dress(_list, data.Place);
		_list.Empty = data.Place == FilePlace.Bin ? "The Recycle Bin is empty" : "This folder is empty";
		_list.Show(data, again, offset, pick);
		_front = _list;
		if (_comes is int from)
		{
			_comes = null;
			_list.Come(from);
		}
		if (_many is { } many)
		{
			_many = null;
			_list.PickThose(e => many.Contains(e.Name));
		}
		Watch(data.Place);
		if (_rename != null)
		{
			string made = _rename;
			_rename = null;
			_list.Pick(made, show: true);
			if (_list.Focused is FileEntry e && e.Path.Equals(made, StringComparison.OrdinalIgnoreCase))
			{
				_list.Rename(e);
			}
		}
		else if (!again && IsActive && !Typing)
		{
			_list.TakeKeys();
		}
		Status();
	}

	private void Watch(string place)
	{
		if (_watch?.Place == place)
		{
			return;
		}
		_watch?.Dispose();
		_watch = FilePlace.IsMade(place) ? null : new FileWatch(place, Dispatcher, () => Math.Max(200.0, Math.Max(_lastRead, Finding ? _foundMs : 0.0) * 5.0), delegate
		{
			if (Finding && !_foundDone)
			{
				_findAgain = true;   // (a search that is under way goes on to its end, and is made once more then)
				return;
			}
			Reload();
		});
	}

	// The search that was made last: its words, how long it took, and whether the folder has changed while it was made.
	private string? _findText;

	private double _foundMs;

	private bool _findAgain;

	private void Searched(long began)
	{
		_foundMs = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
		if (_findAgain)
		{
			_findAgain = false;
			Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)async delegate
			{
				await Task.Delay(TimeSpan.FromMilliseconds(Math.Clamp(_foundMs * 5.0, 1000.0, 15000.0)));
				if (!_over && Finding && _foundDone)
				{
					Find(quiet: true);
				}
			});
		}
	}

	// The list gets the manner of the folder: columns, sizes, the order.
	private void Dress(FileList l, string place)
	{
		if (l.Columns.Count == 0)
		{
			foreach ((FileSort kind, string title, double width, bool right, bool shown) in new[]
			{
				(FileSort.Name, "Name", 0.0, false, true),
				(FileSort.Where, "Folder", 220.0, false, false),
				(FileSort.Changed, Kind == StyleKind.Mac ? "Date Modified" : "Date modified", 142.0, false, true),
				(FileSort.Kind, Kind == StyleKind.Mac ? "Kind" : "Type", 150.0, false, true),
				(FileSort.Size, "Size", 82.0, true, true),
				(FileSort.Made, Kind == StyleKind.Mac ? "Date Created" : "Date created", 142.0, false, false)
			})
			{
				l.Columns.Add(new FileColumn { Kind = kind, Title = title, Width = width, Right = right, Shown = shown, More = kind == FileSort.Kind ? 46.0 : 0.0 });
			}
			foreach (string c in (FilesKept.Get("columns") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries))
			{
				string[] p = c.Split(':');
				if (p.Length == 3 && int.TryParse(p[0], out int kind) && double.TryParse(p[1], out double width) && l.Columns.Find(x => (int)x.Kind == kind) is FileColumn own)
				{
					own.More = Math.Abs(width - own.Width) < 0.5 ? own.More : 0.0;
					(own.Width, own.Shown) = (Math.Clamp(width, 56.0, 460.0), p[2] == "1");
				}
			}
		}
		FileColumn where = l.Columns.Find(c => c.Kind == FileSort.Where)!;
		where.Shown = Finding || place == FilePlace.Bin;
		where.Title = place == FilePlace.Bin && !Finding ? "Original location" : "Folder";
		l.Columns.Find(c => c.Kind == FileSort.Changed)!.Title = place == FilePlace.Bin && !Finding ? "Date deleted" : Kind == StyleKind.Mac ? "Date Modified" : "Date modified";
		(l.Sort, l.Down) = Finding ? _foundBy ?? ((FileSort)(-1), false) : (_manner.Sort, _manner.Down);
		FileView view = Finding && _manner.View is FileView.Columns or FileView.Tiles ? FileView.Details : _manner.View == FileView.Columns ? FileView.Details : _manner.View;
		if (l.IconPx != _manner.Icon)
		{
			l.IconPx = _manner.Icon;
		}
		l.View = view;
		_zoom.Size = _manner.Icon;
		_zoom.Visibility = view == FileView.Icons ? Visibility.Visible : Visibility.Hidden;
	}

	private void KeepColumns()
	{
		if (_list.Columns.Count > 0)
		{
			FilesKept.Set("columns", string.Join('|', _list.Columns.Skip(1).Select(c => (int)c.Kind + ":" + c.Width.ToString("0") + ":" + (c.Shown ? "1" : "0"))));
		}
	}

	// ----- how it is shown

	private void Manner(FileManner m)
	{
		bool columns = _manner.View == FileView.Columns || m.View == FileView.Columns, order = m.Sort != _manner.Sort || m.Down != _manner.Down || m.Group != _manner.Group;
		_manner = m;
		FilesKept.Manner(_tab.Place, m, Kind);
		Marks();
		if (Finding)
		{
			Dress(_list, _tab.Place);
			return;
		}
		if (columns || order)
		{
			Read(true);
		}
		else
		{
			bool other = _list.View != m.View || _list.IconPx != m.Icon && !_list.Glides;
			Dress(_list, _tab.Place);
			if (other)
			{
				_list.Come(0);
			}
		}
	}

	private void ViewAs(FileView v, int? icon = null) => Manner(_manner with { View = v, Icon = icon ?? _manner.Icon });

	private void Zoom(int way)
	{
		if (_manner.View == FileView.Icons || Finding)
		{
			int i = Math.Clamp(FileZoom.Near(_manner.Icon) + way, 0, FileZoom.Sizes.Length - 1);
			if (way < 0 && FileZoom.Near(_manner.Icon) == 0)
			{
				ViewAs(FileView.Details);
			}
			else
			{
				ViewAs(FileView.Icons, FileZoom.Sizes[i]);
			}
		}
		else if (way > 0 && _manner.View != FileView.Columns)
		{
			ViewAs(FileView.Icons, FileZoom.Sizes[0]);
		}
	}

	private void SortBy(FileSort by, bool? down = null)
	{
		if (Finding)
		{
			_foundBy = _foundBy is (FileSort was, bool d) && was == by ? (by, !d) : (by, by is FileSort.Changed or FileSort.Size or FileSort.Made);
			ShowFound(true);
			return;
		}
		Manner(_manner with { Sort = by, Down = down ?? (_manner.Sort == by ? !_manner.Down : by is FileSort.Changed or FileSort.Size or FileSort.Made) });
	}

	// ----- names, buttons, the line below

	private void Titles()
	{
		string name = FileKnown.Of(_tab.Place)?.Name ?? FilePlace.NameOf(_tab.Place);
		Title = _wish?.Title ?? name;
		_title.Text = Choosing && Kind != StyleKind.Mac ? WhatFor : name;
		if (_whatLine != null)
		{
			_whatLine.Text = WhatFor;
		}
		_way.Place = _tab.Place;
		_side.At = _tab.Place;
		_strip.Show(_tabs.Select(t => (FileKnown.Of(t.Place)?.Name ?? FilePlace.NameOf(t.Place), t.Place)), _tabs.IndexOf(_tab));
		bool strip = !Choosing && (Kind == StyleKind.Windows11 || _tabs.Count > 1 || FilesKept.Get("tabs") != "0");
		_tabHolder.Visibility = strip ? Visibility.Visible : Visibility.Collapsed;
		if (Kind != StyleKind.Windows11)
		{
			_tabRow.Height = strip ? GridLength.Auto : new GridLength(0.0);
		}
		_cue.Text = Kind == StyleKind.Mac ? "Search" : "Search " + name;
		AutomationProperties.SetName(_search, "Search in " + name);
		Marks();
	}

	private void Marks()
	{
		foreach ((FilesButton b, Func<bool> can) in _ables)
		{
			b.IsEnabled = can();
		}
		foreach ((FilesButton b, Func<bool> on) in _marks)
		{
			b.On = on();
		}
		if (_go != null)
		{
			_go.IsEnabled = CanGo;
			_go.Opacity = CanGo ? 1.0 : 0.45;
		}
	}

	private void Picked(FileList l)
	{
		if (_quiet)
		{
			return;   // (a column that is being filled)
		}
		if (l != _front)
		{
			Front(l);
		}
		if (_columns.Contains(l))
		{
			ColumnPicked(l);
		}
		NamePicked();
		Status();
		if (QuickLook.LooksAt(_handle) && l.PickedCount > 0)
		{
			QuickLook.Look(l.Picked.Where(e => e.Was == null).Select(e => e.Path).ToList(), _handle);
		}
	}

	private string? _free;

	private void Status()
	{
		Marks();
		IReadOnlyList<FileEntry> picked = _front.Picked;
		_way.Chosen = Kind == StyleKind.Mac && picked.Count == 1 && !picked[0].Drive && picked[0].Was == null && picked[0].Role is null or "folder" && Path.GetDirectoryName(picked[0].Path) is { Length: > 0 } ? picked[0].Path : null;
		int all = _front.Count;
		string text = _front.Data.Trouble != null ? "" : Finding ? (_foundAll > all ? all.ToString("N0") + " of " + _foundAll.ToString("N0") : all.ToString("N0")) + " found" + (_foundDone ? "" : ", still looking") : all.ToString("N0") + (all == 1 ? " item" : " items");
		if (picked.Count > 0)
		{
			long size = picked.Where(e => !e.Drive).Sum(e => e.Size);
			text = (Kind == StyleKind.Mac ? picked.Count.ToString("N0") + " of " + all.ToString("N0") + " selected" : text + "     " + picked.Count.ToString("N0") + " selected") + (size > 0L && picked.All(e => !e.Folder) ? (Kind == StyleKind.Mac ? ", " : "     ") + QuickLookFile.Size(size) : "");
		}
		else if (Kind == StyleKind.Mac && !FilePlace.IsMade(_tab.Place) && !Finding)
		{
			FileDrives.Drive? d = Array.Find(FileDrives.Last, x => string.Equals(x.Path, Path.GetPathRoot(_tab.Place), StringComparison.OrdinalIgnoreCase));
			_free = d is { Size: > 0L } ? QuickLookFile.Size(d.Free) : null;
			text += _free != null ? ", " + _free + " available" : "";
		}
		if (_said == null || !_said.IsEnabled)
		{
			_count.Text = text;
			_count.Foreground = _look.Ink2;
		}
		_details.Show(picked, _tab.Place, all, _front.Data);
		_details.Copied = CopyThis;
	}

	// A sentence in the line below, for a few seconds.
	internal void Say(string text)
	{
		_count.Text = text;
		_count.Foreground = _look.Ink;
		if (_said == null)
		{
			_said = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.0) };
			_said.Tick += delegate
			{
				_said.Stop();
				Status();
			};
		}
		_said.Stop();
		_said.Start();
	}

	// ----- tabs

	private void NewTab(string place, bool front = true, string? pick = null)
	{
		if (Choosing)
		{
			Go(place, pick);   // (one window, one place)
			return;
		}
		Tab t = new Tab { Place = place, Pick = pick };
		_tabs.Insert(_tabs.IndexOf(_tab) + 1, t);
		if (front)
		{
			ToTab(t);
		}
		else
		{
			Titles();
		}
	}

	private void ToTab(Tab t)
	{
		if (t == _tab)
		{
			return;
		}
		if (_tabs.Contains(_tab))
		{
			(_tab.Offset, _tab.Pick) = (_front.Offset, _front.Focused is FileEntry f ? FileList.KeyOf(f) : null);
		}
		_tab = t;
		ShowPlace(t.Pick, t.Offset, 0);
	}

	private void CloseTab(int i)
	{
		if (_tabs.Count == 1)
		{
			Close();
			return;
		}
		Tab t = _tabs[i];
		_tabs.RemoveAt(i);
		_gone.Add((t, i));
		if (t == _tab)
		{
			ToTab(_tabs[Math.Min(i, _tabs.Count - 1)]);
		}
		else
		{
			Titles();
		}
	}

	private readonly List<(Tab Tab, int At)> _gone = new List<(Tab, int)>();

	// The tab that was closed last comes back, with the way it had gone.
	private void TabBack()
	{
		if (_gone.Count == 0)
		{
			Say("No tab was closed in this window");
			return;
		}
		(Tab t, int at) = _gone[^1];
		_gone.RemoveAt(_gone.Count - 1);
		_tabs.Insert(Math.Min(at, _tabs.Count), t);
		ToTab(t);
	}

	// ----- opening things

	private void OpenOne(FileEntry e, bool beside)
	{
		if (e.Was != null)
		{
			if (!Choosing)
			{
				FileMenu(_front, e);   // in the bin nothing opens
			}
			return;
		}
		if (e.Folder)
		{
			if (beside)
			{
				NewTab(e.Path, front: false);
			}
			else
			{
				Go(e.Path);
			}
			return;
		}
		// A shortcut to a folder opens here
		if (e.Ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
		{
			try
			{
				string target = ShellLinkFile.Target(e.Path);
				if (target.Length > 2 && Directory.Exists(target))
				{
					if (beside)
					{
						NewTab(target, front: false);
					}
					else
					{
						Go(target);
					}
					return;
				}
			}
			catch
			{
			}
		}
		if (Choosing)
		{
			Accept();
			return;
		}
		FileShell.Open(e.Path);
	}

	private void OpenPicked(bool beside = false)
	{
		IReadOnlyList<FileEntry> p = _front.Picked;
		if (p.Count == 1)
		{
			OpenOne(p[0], beside);
			return;
		}
		if (p.Count > 15)
		{
			Say("That is a lot at once: open up to 15 together");
			return;
		}
		foreach (FileEntry e in p)
		{
			OpenOne(e, e.Folder);
		}
	}

	// ----- searching

	private bool Finding => _found != null;

	private (FileSort By, bool Down)? _foundBy;

	private long _foundAll;

	private bool _foundDone;

	private void Searched()
	{
		_cue.Visibility = _search.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
		if (_search.Text.Trim().Length == 0)
		{
			if (Finding)
			{
				EndFind();
				Read(false);
			}
			return;
		}
		if (_find == null)
		{
			_find = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(70.0) };
			_find.Tick += delegate
			{
				_find.Stop();
				Find();
			};
		}
		_find.Stop();
		_find.Start();
	}

	// quiet: because something in the folder has changed, not because somebody asked.
	private void Find(bool quiet = false)
	{
		string text = _search.Text.Trim(), place = _tab.Place;
		if (text.Length == 0 || _over)
		{
			return;
		}
		_finding?.Cancel();
		CancellationTokenSource stop = _finding = new CancellationTokenSource();
		bool begins = !Finding, other = !begins && text != _findText, repeat = quiet && !begins && !other && _foundDone && _found?.Place == place;   // (the same again: what is shown stays until all of it is there)
		long began = Stopwatch.GetTimestamp();
		(_findText, _findAgain) = (text, false);
		_foundDone = false;
		if (begins || other)
		{
			_foundBy = begins ? null : _foundBy;
			// at once: the names of this very folder, or what fits among those found so far
			FileWish wish = FileWish.Of(text);
			string[] words = wish.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
			FileEntry[] here = _list.Data.Place == place && !wish.Nothing ? _list.Data.All.Where(e => wish.Is(e) && Array.TrueForAll(words, w => e.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToArray() : Array.Empty<FileEntry>();
			_foundAll = here.Length;
			Found(here, other);
		}
		if (place == FilePlace.Bin)
		{
			Task.Run(() => FileBin.Read(stop.Token).Where(e => e.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)).ToArray()).ContinueWith(t => Dispatcher.BeginInvoke((Action)delegate
			{
				if (t.IsCompletedSuccessfully && !stop.IsCancellationRequested)
				{
					(_foundAll, _foundDone) = (t.Result.Length, true);
					Found(t.Result, true);
				}
			}));
			return;
		}
		(bool hidden, bool ends) = (_hidden, _ends);
		Task.Run(delegate
		{
			try
			{
				FilesSearch.Run(place, text, hidden, ends, stop.Token, (list, count, done) =>
				{
					FileEntry[] a = list.ToArray();
					Dispatcher.BeginInvoke((Action)delegate
					{
						if (!stop.IsCancellationRequested && !_over && (done || !repeat))
						{
							(_foundAll, _foundDone) = (count, done);
							Found(a, true);
							if (done)
							{
								Searched(began);
							}
						}
					});
				});
			}
			catch (Exception ex)
			{
				Logger.Log("Files: search: " + ex.Message);
				Dispatcher.BeginInvoke((Action)delegate
				{
					if (!stop.IsCancellationRequested && !_over && Finding)
					{
						_foundDone = true;
						ShowFound(true);
					}
				});
			}
		});
	}

	private void Found(FileEntry[] all, bool again)
	{
		if (Choosing)
		{
			all = Array.FindAll(all, Fits);
			_foundAll = _foundDone ? all.Length : _foundAll;
		}
		NoColumns();
		_found = new FileReader.Listing(_tab.Place, all, new[] { new FileReader.Group(null, 0, all.Length) }, null, 0.0);
		ShowFound(again);
	}

	private void ShowFound(bool again)
	{
		FileReader.Listing f = _found!;
		if (_foundBy is (FileSort by, bool down))
		{
			FileEntry[] a = (FileEntry[])f.All.Clone();
			FileReader.Group[] g = FileReader.Order(ref a, new FileReader.Wish(by, down, FileGroup.None, true, _ends), CancellationToken.None);
			f = f with { All = a, Groups = g };
		}
		if (f.All.Length == 0)
		{
			f = f with { Groups = Array.Empty<FileReader.Group>() };
		}
		_front = _list;
		Dress(_list, _tab.Place);
		_list.Empty = _foundDone ? "Nothing found" : "Looking\u2026";
		_list.Show(f, again);
		Status();
	}

	private void EndFind()
	{
		_find?.Stop();
		_finding?.Cancel();
		_found = null;
		if (_search.Text.Length > 0)
		{
			_search.Text = "";
		}
		_cue.Visibility = Visibility.Visible;
	}

	private bool Typing => _search.IsKeyboardFocused || _nameBox is { IsKeyboardFocused: true } || _way.Typing || _list.Renaming || _columns.Exists(c => c.Renaming);

	// ----- for the tests

	internal FileList QaList => _front;

	internal FileSide QaSide => _side;

	internal FileTabs QaTabs => _strip;

	internal TextBox QaSearch => _search;

	internal int QaColumns => _columns.Count;

	internal FileList QaColumn(int i) => _columns[i];

	internal FileManner QaManner { get => _manner; set => Manner(value); }

	internal bool QaFinding => Finding;

	internal bool QaFoundDone => _foundDone;

	internal string QaStatus => _count.Text;

	internal void QaNewTab(string place) => NewTab(place);

	internal void QaCloseTab(int i) => CloseTab(i);

	internal void QaReload() => Reload();

	internal void QaBack() => Back();

	internal void QaToTab(int i) => ToTab(_tabs[i]);

	internal int QaTabCount => _tabs.Count;

	internal bool QaStrip => _tabHolder.Visibility == Visibility.Visible && _strip.ActualHeight > 0.0;

	internal string[] QaTabMenu(int i) => TabMenuOf(i >= 0 ? _tabs[i] : null).Items.OfType<System.Windows.Controls.MenuItem>().Select(m => m.Header as string ?? "").ToArray();

	internal void QaTorn(int i, Point at) => TornOut(i, at);

	internal FileWay QaWay => _way;

	internal ContextMenu QaMenu(string kind) => kind switch { "ground" => GroundMenu(), "search" => SearchMenu(), "back" => WayBack(true), _ => MenuFor(_front, _front.Focused) };

	internal string? QaTogether(string name) => _front.Focused is FileEntry f ? RenamedAll(f, name, _front.Picked.ToArray()) : "none";

	internal FileDetails QaDetails => _details;

	internal void QaDetailsSwitch() => DetailsSwitch();
}

// Tells when something in a folder changes, not more often than it can be read again.
internal sealed class FileWatch : IDisposable
{
	private readonly Dispatcher _ui;

	private readonly Func<double> _pause;

	private readonly Action _tell;

	private FileSystemWatcher? _watcher;

	private int _waiting;

	private volatile bool _over;

	internal string Place { get; }

	internal FileWatch(string place, Dispatcher ui, Func<double> pause, Action tell)
	{
		(Place, _ui, _pause, _tell) = (place, ui, pause, tell);
		lock (Alive)
		{
			Alive.Add(this);
		}
		Begin(first: true);
	}

	private static readonly HashSet<FileWatch> Alive = new HashSet<FileWatch>();

	// A folder can only be renamed, moved or deleted while nobody holds one inside it open, and a watched folder is held open:
	// for as long as the work takes, those of all windows that lie below these folders are let go.
	internal static void Without(IEnumerable<string> folders, Action work)
	{
		string[] over = folders.Select(f => f.TrimEnd('\\') + "\\").ToArray();
		FileWatch[] below;
		lock (Alive)
		{
			below = Alive.Where(w => Array.Exists(over, f => w.Place.Length > f.Length && w.Place.StartsWith(f, StringComparison.OrdinalIgnoreCase))).ToArray();
		}
		foreach (FileWatch w in below)
		{
			lock (w)
			{
				w._watcher?.Dispose();
				w._watcher = null;
				w._held = true;
			}
		}
		try
		{
			work();
		}
		finally
		{
			foreach (FileWatch w in below)
			{
				w._held = false;
				w.Begin(first: false);
			}
		}
	}

	private volatile bool _held;

	private void Begin(bool first)
	{
		// (a far drive may take its time to answer)
		Task.Run(delegate
		{
			string place = Place;
			if (!first && !Directory.Exists(place))
			{
				Later();   // (it went with the folder it was in)
				return;
			}
			try
			{
				FileSystemWatcher w = new FileSystemWatcher(place) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.Attributes, InternalBufferSize = 16384 };
				w.Created += delegate { Later(); };
				w.Deleted += delegate { Later(); };
				w.Changed += delegate { Later(); };
				w.Renamed += delegate { Later(); };
				w.Error += delegate { Later(); };
				lock (this)
				{
					if (_over || _held || _watcher != null)
					{
						w.Dispose();
						return;
					}
					_watcher = w;
					w.EnableRaisingEvents = true;
				}
				if (!first)
				{
					Later();   // (what came meanwhile)
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Files: watching: " + ex.Message);
			}
		});
	}

	private void Later()
	{
		if (_over || Interlocked.Exchange(ref _waiting, 1) == 1)
		{
			return;
		}
		Task.Delay(TimeSpan.FromMilliseconds(Math.Clamp(_pause(), 120.0, 4000.0))).ContinueWith(delegate
		{
			Interlocked.Exchange(ref _waiting, 0);
			if (!_over)
			{
				_ui.BeginInvoke(DispatcherPriority.Background, (Action)delegate
				{
					if (!_over)
					{
						_tell();
					}
				});
			}
		});
	}

	public void Dispose()
	{
		_over = true;
		if (Monitor.TryEnter(this))
		{
			try { LetGo(); }
			finally { Monitor.Exit(this); }
			return;
		}
		// (it is just being opened, and a far drive may take its time for that: the window does not wait)
		Task.Run(delegate
		{
			lock (this)
			{
				LetGo();
			}
		});
	}

	private void LetGo()
	{
		_watcher?.Dispose();
		_watcher = null;
		lock (Alive)
		{
			Alive.Remove(this);
		}
	}
}
