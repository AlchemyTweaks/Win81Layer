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
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Win81Layer;

// One picture at a time, and the others of its folder one key away.
internal sealed partial class PhotosWindow : SmallApp
{
	private static readonly HashSet<string> Known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".bmp", ".dib", ".gif", ".tif", ".tiff", ".ico", ".webp", ".heic", ".heif", ".avif", ".jxl", ".jxr", ".wdp", ".dng", ".cr2", ".cr3", ".nef", ".arw", ".orf", ".rw2", ".raf", ".pef", ".srw" };

	internal static IEnumerable<string> Kinds => Known;

	internal static bool CanShow(string path) => Known.Contains(Path.GetExtension(path));

	internal static string Taken => Path.Combine(Environment.SystemDirectory, "mspaint.exe");

	internal static void Open(string path)
	{
		if (Application.Current is { } app && !app.Dispatcher.CheckAccess())
		{
			app.Dispatcher.BeginInvoke((Action)delegate { Open(path); });
			return;
		}
		if (All<PhotosWindow>().FirstOrDefault() is PhotosWindow w)
		{
			w.Look(path, newFolder: true);
			w.Front();
			return;
		}
		new PhotosWindow(path).Present();
	}

	// Made and laid out once without being shown, while nobody is at the PC: the first opening is then like any other.
	internal static void Rehearse()
	{
		if (All<PhotosWindow>().Any())
		{
			return;
		}
		Ready(new PhotosWindow(null));
	}

	// ----- what it is working on (outlives Fill)

	private readonly PhotosStage _stage = new PhotosStage();

	private readonly PhotosReader _reader;

	private readonly PhotosFull _full;

	private string _path = "";

	private int _page = -1;

	private sealed record Shot(string Name, long Size, DateTime Changed);

	private List<Shot> _all = new List<Shot>();

	private string _folder = "";

	private DateTime _folderAt;

	private int _at = -1, _way = 1, _pending;

	private readonly Dictionary<string, PhotosSheet> _sheets = new Dictionary<string, PhotosSheet>(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, string> _bad = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, int> _turned = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

	private PhotosReader.Job? _sharp;

	private PhotosFilm? _film;

	private CancellationTokenSource _stop = new CancellationTokenSource(), _facts = new CancellationTokenSource();

	private DispatcherTimer? _late, _show, _rest, _noteOff;

	private bool _strips, _details, _first = true;

	private PhotosComes _comes = PhotosComes.Slide;   // how the next one takes its place

	private readonly long _born = Stopwatch.GetTimestamp();

	internal PhotosWindow(string? path, StyleKind? kind = null, bool? glass = null) : base("photos", "Photos", Taken, 1040.0, 740.0, 500.0, 360.0, canEnlarge: true, kind, glass)
	{
		_reader = new PhotosReader(Dispatcher, Came);
		_full = new PhotosFull(this);
		(_strips, _details) = (Kept("strip") == "1", Kept("details") == "1");
		_stage.Wants = Wants;
		_stage.Moved = Percent;
		_stage.Placed = Placed;
		_stage.Many = () => _all.Count > 1 && _at >= 0;
		_stage.Beside = way => _at < 0 || _all.Count < 2 ? null : _sheets.GetValueOrDefault(PathOf(((_at + way) % _all.Count + _all.Count) % _all.Count));
		_stage.BesideTurned = way => QuartersOf(PathOf(((_at + way) % _all.Count + _all.Count) % _all.Count));
		_stage.Go = Go;
		_stage.EdgeAt = p => _all.Count > 1 && !_stage.Larger && (p.X < EdgeWide || p.X > _stage.ActualWidth - EdgeWide);
		_stage.Free = () => _crop == null;
		AllowDrop = true;
		DragOver += (_, e) =>
		{
			e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
			e.Handled = true;
		};
		Drop += (_, e) =>
		{
			if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
			{
				Look(files[0], newFolder: true);
				Front();
			}
		};
		Activated += delegate
		{
			FileUndo.Said = Undone;
			Fresh();
		};
		StateChanged += delegate { Seen_(!Down); };
		if (path != null)
		{
			Look(path, newFolder: true);
		}
		Dress();
		if (path != null)
		{
			Ask();   // (the room the picture has is known now)
		}
		Loaded += delegate { _stage.Focus(); };
		SourceInitialized += delegate { HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(Tips); };
	}

	private bool Down => WindowState == WindowState.Minimized;

	// Down on the bar nobody sees it: a film rests, a slide show waits where it is, and the screen may go off.
	private void Seen_(bool seen)
	{
		if (_film != null)
		{
			_film.Rests = !seen;
		}
		if (_show == null)
		{
			return;
		}
		(bool screen, bool starts, _showRests) = PhotosRules.Show(!seen, _show.IsEnabled || _showWaits, _showRests);
		if (!seen)
		{
			_show.Stop();
			_showWaits = false;
		}
		else if (starts)
		{
			_show.Start();
		}
		StayOn.Ask(this, screen);
	}

	private const double EdgeWide = 96.0;

	// Two fingers to the side on a touchpad, which WPF says nothing of.
	private nint Tips(nint window, int what, nint w, nint l, ref bool handled)
	{
		if (what == 0x020E && _stage.IsMouseOver)
		{
			_stage.Sideways((short)((long)w >> 16));
			handled = true;
		}
		return 0;
	}

	protected override void BackToWork() => _stage.Focus();

	protected override bool MayClose()
	{
		EndFull();
		return true;
	}

	protected override void Over()
	{
		EndShow();
		_full.Forget();
		_reader.Close();
		_strip?.Close();
		_stop.Cancel();
		_facts.Cancel();
		_film?.Dispose();
		_film = null;
		foreach (DispatcherTimer? t in new[] { _late, _show, _rest, _noteOff })
		{
			t?.Stop();
		}
		_stage.Rest();
		_stage.Clear();
		_sheets.Clear();
		if (FileUndo.Said == Undone)
		{
			FileUndo.Said = null;
		}
	}

	// ----- which picture

	private string PathOf(int i) => Path.Combine(_folder, _all[i].Name);

	internal string Shown => _path;

	internal int Count => _all.Count;

	internal PhotosStage Stage => _stage;

	// newFolder: its neighbours are not known yet
	internal void Look(string path, bool newFolder = false)
	{
		try
		{
			path = Path.GetFullPath(path);
		}
		catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
		{
			Say("That is not a file: " + path);
			return;
		}
		if (_crop != null)
		{
			EndCrop();
		}
		bool again = path.Equals(_path, StringComparison.OrdinalIgnoreCase);
		_path = path;
		_page = -1;
		_sharp = null;
		_film?.Dispose();
		_film = null;
		_trouble = null;
		if (newFolder)
		{
			_comes = PhotosComes.Grow;
			_bad.Remove(path);
			string folder = Path.GetDirectoryName(path) ?? path;
			if (!folder.Equals(_folder, StringComparison.OrdinalIgnoreCase) || !Find())
			{
				(_folder, _all, _at, _unreached) = (folder, new List<Shot>(), -1, false);
				ReadFolder();
			}
		}
		else
		{
			Find();
		}
		Named();
		_late?.Stop();
		if (_sheets.TryGetValue(path, out PhotosSheet? have))
		{
			Put(have);
		}
		else if (_bad.Remove(path, out string? why))
		{
			Trouble(why);   // (said at once, and read once more: it may have been a drive that was away, or a file that was still being copied)
		}
		else if (!again)
		{
			// (a large one that is not read yet: the small picture of the strip goes ahead)
			if (_comes == PhotosComes.Slide && _at >= 0 && _all[_at].Size > 1L << 20 && _strip?.Small(_at) is { } small && (!_stage.Empty || _stage.Stands))
			{
				_stage.StandIn(path, small, QuartersOf(path), _way);
			}
			// (the last picture stays for a moment: no flash of nothing between two. But never longer: what is deleted is what the title says)
			_late ??= Later(300.0, delegate
			{
				if (_stage.Sheet?.Path.Equals(_path, StringComparison.OrdinalIgnoreCase) != true && _stage.StandsFor?.Equals(_path, StringComparison.OrdinalIgnoreCase) != true)
				{
					_stage.Clear();
				}
			});
			_late.Start();
		}
		if (_dressed)
		{
			_troubleCard!.Visibility = _trouble == null ? Visibility.Collapsed : Visibility.Visible;
			Ask();
			_strip?.Goes(_at);
			Facts();
			Marks();
		}
	}

	private DispatcherTimer Later(double ms, Action act)
	{
		DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(ms) };
		t.Tick += delegate
		{
			t.Stop();
			if (!IsOver)
			{
				act();
			}
		};
		return t;
	}

	private bool Find()
	{
		string name = Path.GetFileName(_path);
		_at = _all.FindIndex(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
		return _at >= 0;
	}

	internal void Go(int by)
	{
		if (_at < 0 || _all.Count == 0)
		{
			_pending += by;   // (the folder is still being read)
			return;
		}
		if (_all.Count < 2)
		{
			return;
		}
		_way = by < 0 ? -1 : 1;
		Look(PathOf(((_at + by) % _all.Count + _all.Count) % _all.Count));
	}

	private void GoTo(int i)
	{
		if (i >= 0 && i < _all.Count && i != _at)
		{
			_way = i < _at ? -1 : 1;
			Look(PathOf(i));
		}
	}

	private void Turn(int pages)
	{
		if (_stage.Sheet is { Pages: > 1, Film: false } s)
		{
			int to = Math.Clamp(s.Page + pages, 0, s.Pages - 1);
			if (to != s.Page)
			{
				_page = to;
				_sheets.Remove(_path);
				Ask();
			}
		}
	}

	private bool _freshAfter;

	private bool _listing, _unreached;   // the folder is being read; it could not be, the last time

	private void ReadFolder()
	{
		_stop.Cancel();
		CancellationToken stop = (_stop = new CancellationTokenSource()).Token;
		_listing = true;
		string folder = _folder, opened = Path.GetFileName(_path);
		Task.Run(() => List(folder, opened, stop)).ContinueWith(t => Dispatcher.BeginInvoke((Action)delegate
		{
			if (IsOver || stop.IsCancellationRequested)
			{
				return;
			}
			_listing = false;
			if (_freshAfter)
			{
				_freshAfter = false;
				Dispatcher.BeginInvoke((Action)Fresh);
			}
			if (!t.IsCompletedSuccessfully || t.Result is not { } read)
			{
				// (what is known of it stays: a drive that is away for a moment is no empty folder)
				_pending = 0;
				if (!_unreached)
				{
					_unreached = true;
					Say("The folder cannot be reached.");   // (once, not each time the window comes to the front)
				}
				return;
			}
			_unreached = false;
			(_all, _folderAt) = read;
			_bad.Clear();
			int was = _at;
			if (!Find() && _all.Count > 0)
			{
				// (it has gone: the one that took its place)
				_at = Math.Clamp(was, 0, _all.Count - 1);
				Look(PathOf(_at));
			}
			else if (_all.Count == 0)
			{
				Empty();
			}
			Named();
			_strip?.Takes(_folder, _all.Select(s => (s.Name, s.Size, s.Changed)).ToList(), _at);
			if (_pending != 0 && _at >= 0)
			{
				int by = _pending;
				_pending = 0;
				Go(by);
			}
			else
			{
				Ask();
			}
			Marks();
			// (the list has other times than what was read: the files are asked themselves, for a list can be behind)
			List<(string, DateTime)> doubt = _sheets.Where(s => Path.GetFileName(s.Key) is string name && _all.Find(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } shot && shot.Changed != s.Value.Changed).Select(static s => (s.Key, s.Value.Changed)).ToList();
			if (doubt.Count > 0)
			{
				Task.Run(() => PhotosRules.Old(doubt, PhotosWic.TimeOf)).ContinueWith(o => Dispatcher.BeginInvoke((Action)delegate
				{
					if (o.IsCompletedSuccessfully && !IsOver)
					{
						Forget(o.Result);
					}
				}));
			}
		}));
	}

	private readonly HashSet<string> _writing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // this window itself is just writing them

	// Another program has written these files since they were read: what was read of them is of no use any more, nor how they were turned.
	private bool Forget(List<(string Path, DateTime Changed)> old)
	{
		bool any = false;
		foreach ((string path, DateTime changed) in old)
		{
			if (!_writing.Contains(path) && _sheets.TryGetValue(path, out PhotosSheet? s) && s.Changed == changed)
			{
				_sheets.Remove(path);
				_turned.Remove(path);
				any = true;
			}
		}
		if (any)
		{
			Ask();
		}
		return any;
	}

	// For the tests: a folder that is only in memory.
	internal static Func<string, IReadOnlyList<(string Name, long Size, DateTime Changed)>?>? QaFolder;

	// Nothing: it could not be read.
	private static (List<Shot>, DateTime)? List(string folder, string opened, CancellationToken stop)
	{
		List<Shot> all = new List<Shot>();
		DateTime at = default;
		try
		{
			at = Directory.GetLastWriteTimeUtc(folder);
			IReadOnlyList<(string Name, long Size, DateTime Changed)>? made = QaFolder?.Invoke(folder);
			if (made != null)
			{
				all.AddRange(made.Select(static f => new Shot(f.Name, f.Size, f.Changed)));
			}
			foreach (FileInfo f in made != null ? Array.Empty<FileInfo>() : new DirectoryInfo(folder).EnumerateFiles())
			{
				stop.ThrowIfCancellationRequested();
				if ((Known.Contains(f.Extension) && (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0) || f.Name.Equals(opened, StringComparison.OrdinalIgnoreCase))
				{
					all.Add(new Shot(f.Name, f.Length, f.LastWriteTimeUtc));
				}
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
		{
			Logger.Log("Photos: the folder: " + ex.Message);
			return null;
		}
		all.Sort(static (a, b) => FileReader.Names(a.Name, b.Name) is int c && c != 0 ? c : string.CompareOrdinal(a.Name, b.Name));
		return (all, at);
	}

	// The window is in front again: pictures may have come and gone, or been changed by another program.
	private void Fresh()
	{
		if (_folder.Length == 0)
		{
			return;
		}
		if (_bad.Count > 0)
		{
			_bad.Clear();   // (the drive may be back)
			Ask();
		}
		if (_listing)
		{
			_freshAfter = true;   // (the folder is being read since before: what came after that is asked once it is done)
			return;
		}
		string folder = _folder;
		DateTime had = _folderAt;
		List<(string, DateTime)> read = _sheets.Select(static s => (s.Key, s.Value.Changed)).ToList();   // (all of them: the next one was read ahead)
		Task.Run(() => (Directory.GetLastWriteTimeUtc(folder) != had, PhotosRules.Old(read, PhotosWic.TimeOf))).ContinueWith(t => Dispatcher.BeginInvoke((Action)delegate
		{
			if (!t.IsCompletedSuccessfully || IsOver || folder != _folder)
			{
				return;
			}
			if (Forget(t.Result.Item2) || t.Result.Item1)
			{
				ReadFolder();   // (also for the strip, which shows the old one as well)
			}
		}));
	}

	private void Empty()
	{
		_path = "";
		_at = -1;
		_stage.Clear();
		_sheets.Clear();
		Trouble("There are no pictures left in this folder.");
	}

	// ----- reading

	private bool _dressed;

	private int QuartersOf(string path) => _turned.GetValueOrDefault(path);

	// The room a picture has, in dots of the screen: before the window is laid out it is worked out from its size.
	private (int W, int H) Box(string path)
	{
		double w, h, dpi;
		if (_stage.IsArrangeValid && _stage.ActualWidth > 0.0)
		{
			(w, h, dpi) = (_stage.Room.Width, _stage.Room.Height, VisualTreeHelper.GetDpi(_stage).PixelsPerDip);
		}
		else
		{
			System.Drawing.Rectangle s = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
			dpi = MonitorDpi.ScaleFor(s);
			w = Math.Min(Width, s.Width / dpi - 40.0) - _stage.Edge.Left - _stage.Edge.Right;
			h = Math.Min(Height, s.Height / dpi - 40.0) - _stage.Edge.Top - _stage.Edge.Bottom - Kind switch { StyleKind.Mac => 0.0, StyleKind.Windows11 => 48.0, StyleKind.Windows81 => 66.0, _ => 64.0 };
		}
		(int a, int b) = (Math.Max(16, (int)Math.Round(w * dpi)), Math.Max(16, (int)Math.Round(h * dpi)));
		return QuartersOf(path) % 2 != 0 ? (b, a) : (a, b);
	}

	private bool Good(PhotosSheet s)
	{
		(int w, int h) = Box(s.Path);
		return PhotosWic.Fit(s.W, s.H, w, h) == (s.Picture.PixelWidth, s.Picture.PixelHeight);
	}

	// What is to be read now: this picture, its sharp version, and the ones that probably come next.
	private void Ask()
	{
		if (IsOver || !_dressed)
		{
			return;
		}
		List<PhotosReader.Job> jobs = new List<PhotosReader.Job>();
		void Add(string path, PhotosReader.Need need, int page)
		{
			if (!_bad.ContainsKey(path) && !(_sheets.TryGetValue(path, out PhotosSheet? have) && Good(have)) && !jobs.Exists(j => j.Path == path))
			{
				(int w, int h) = Box(path);
				jobs.Add(new PhotosReader.Job { Path = path, For = need, Page = page, BoxW = w, BoxH = h, Early = need == PhotosReader.Need.Now && _stage.Sheet?.Path != path });
			}
		}
		if (_path.Length > 0)
		{
			Add(_path, PhotosReader.Need.Now, _page);
		}
		if (_sharp != null)
		{
			jobs.Add(_sharp);
		}
		if (_all.Count > 1 && _at >= 0)
		{
			foreach (int by in new[] { _way, 2 * _way, -_way })
			{
				Add(PathOf(((_at + by) % _all.Count + _all.Count) % _all.Count), PhotosReader.Need.Ahead, -1);
			}
		}
		_reader.Want(jobs);
	}

	internal Action<string>? QaCame;

	private void Came(PhotosReader.Job j, PhotosSheet? s, string? trouble)
	{
		bool now = j.Path.Equals(_path, StringComparison.OrdinalIgnoreCase);
		if (j.For == PhotosReader.Need.Sharp)
		{
			if (s != null && now && ReferenceEquals(j, _sharp) || s != null && now && _sharp != null && _sharp.Same(j))
			{
				Away(_stage.Sharp);
				_stage.PutSharp(s);
				_sharp = null;
				QaCame?.Invoke("sharp");
			}
			else if (trouble != null && now)
			{
				_sharp = null;
				Say(trouble);
			}
			return;
		}
		if (trouble != null)
		{
			_bad[j.Path] = trouble;
			if (now)
			{
				Trouble(trouble);
				QaCame?.Invoke("trouble");
			}
			else if (_showWaits && _at >= 0)
			{
				ShowNext();   // (it waited for this one: it does not stand still because of it)
			}
			return;
		}
		if (_reader.Early)
		{
			if (now && _stage.Sheet?.Path != j.Path)
			{
				Put(s!);
				QaCame?.Invoke("early");
			}
			return;
		}
		if (_sheets.TryGetValue(j.Path, out PhotosSheet? old))
		{
			Away(old);
		}
		_sheets[j.Path] = s!;
		Trim();
		if (now)
		{
			Put(s!);
			QaCame?.Invoke("picture");
		}
		if (_showWaits && _at >= 0)
		{
			ShowNext();
		}
	}

	private const long MostKept = 140L << 20;

	// This one, two ahead and one behind; less when they are large.
	private void Trim()
	{
		if (_at < 0)
		{
			return;
		}
		int n = _all.Count;
		List<string> keep = new List<string> { _path };
		foreach (int by in new[] { _way, -_way, 2 * _way })
		{
			string p = PathOf(((_at + by) % n + n) % n);
			if (keep.Sum(k => _sheets.GetValueOrDefault(k)?.Bytes ?? 0L) + (_sheets.GetValueOrDefault(p)?.Bytes ?? 0L) <= MostKept)
			{
				keep.Add(p);
			}
		}
		foreach (string p in _sheets.Keys.Where(p => !keep.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList())
		{
			Away(_sheets[p]);
			_sheets.Remove(p);
		}
	}

	private static long _dropped;

	// A bitmap's memory is given back when a collection finds it, and the shell makes too little else for one to come by itself.
	private static void Away(PhotosSheet? s)
	{
		if (s != null && Interlocked.Add(ref _dropped, s.Bytes) > 96L << 20)
		{
			Interlocked.Exchange(ref _dropped, 0L);
			Task.Run(delegate { GC.Collect(2, GCCollectionMode.Forced, blocking: false); });
		}
	}

	private void Put(PhotosSheet s)
	{
		_late?.Stop();
		_trouble = null;
		if (_troubleCard != null)
		{
			_troubleCard.Visibility = Visibility.Collapsed;
		}
		bool same = _stage.Sheet?.Path == s.Path && _stage.Sheet.Page == s.Page, again = same && _stage.Sheet!.Changed == s.Changed;
		int q = QuartersOf(s.Path);
		bool stays = again && ((_stage.Quarters % 4) + 4) % 4 == q;   // (the stage counts on: to the left is -1, four times to the right 4)
		Away(_stage.Sharp);
		_stage.Put(s, q, stays, _first ? PhotosComes.Grow : same ? PhotosComes.Swap : _comes, _way);
		_comes = PhotosComes.Slide;
		if (!stays && _crop != null && _scale != null)
		{
			_stage.Lean = _scale.Value;   // (another version of the picture that is being cut: as straight as the scale says)
			_crop.Changed?.Invoke();
		}
		_ground?.Takes(s.Tones);
		if (!s.Film || !again)
		{
			_film?.Dispose();
			_film = null;
		}
		else if (_film?.Shown is { } runs)
		{
			_stage.PutFilm(runs);   // (only its first picture was read again, for another size)
		}
		if (s.Film && _film == null)
		{
			_film = new PhotosFilm { Rests = Down };
			_film.Begin(s.Path, first =>
			{
				if (_stage.Sheet?.Path == s.Path)
				{
					_stage.PutFilm(first);
				}
			});
		}
		if (!again && s.Cut)
		{
			Say("The file is damaged or not complete: only a part of the picture can be shown.");
		}
		if (!again)
		{
			Named();
			Facts();
		}
		Percent();
		Marks();
		if (_first)
		{
			_first = false;
			Logger.Log($"Photos: first picture after {Stopwatch.GetElapsedTime(_born).TotalMilliseconds:0} ms");
		}
	}

	// At rest: need dots of the screen per pixel of the picture.
	private void Wants(double need)
	{
		if (_stage.Sheet is not PhotosSheet s || s.Path != _path || s.Film)
		{
			return;
		}
		if (_stage.Fits)
		{
			DropSharp();
			if (!_sheets.TryGetValue(_path, out PhotosSheet? have) || !Good(have))
			{
				Ask();
			}
			return;
		}
		if (need <= s.Scale * 1.02 || s.Scale >= 0.999)
		{
			DropSharp();
			return;
		}
		int shrink = 1;
		while (shrink < 8 && 1.0 / (shrink * 2) >= need)
		{
			shrink *= 2;
		}
		int w = (s.W + shrink - 1) / shrink, h = (s.H + shrink - 1) / shrink;
		Int32Rect? part = null;
		if ((long)w * h > PhotosStage.WholeMost)
		{
			Rect seen = _stage.Seen;
			double k = 1.0 / shrink;
			Rect at = new Rect(seen.X * k, seen.Y * k, Math.Max(1.0, seen.Width * k), Math.Max(1.0, seen.Height * k));
			if (_stage.Sharp is { } have && Math.Abs(have.Scale - k) < k * 0.01)
			{
				Rect wanted = seen;
				wanted.Inflate(seen.Width * 0.12, seen.Height * 0.12);
				wanted.Intersect(new Rect(0.0, 0.0, s.W, s.H));
				if (have.Part.Contains(wanted))
				{
					return;
				}
			}
			at.Inflate(at.Width * 0.6, at.Height * 0.6);
			int x0 = Math.Max(0, (int)at.X & ~63), y0 = Math.Max(0, (int)at.Y & ~63), x1 = Math.Min(w, ((int)at.Right + 63) & ~63), y1 = Math.Min(h, ((int)at.Bottom + 63) & ~63);
			part = new Int32Rect(x0, y0, x1 - x0, y1 - y0);
		}
		else if (_stage.Sharp is { } whole && Math.Abs(whole.Picture.PixelWidth - w) <= 1 && whole.Part.Width >= s.W - 1.0)
		{
			return;
		}
		_sharp = new PhotosReader.Job { Path = _path, Page = s.Page, For = PhotosReader.Need.Sharp, W = w, H = h, Part = part };
		Ask();
	}

	private void DropSharp()
	{
		_sharp = null;
		if (_stage.Sharp is { } s)
		{
			Away(s);
			_stage.DropSharp();
		}
	}

	// ----- turning, deleting, saving

	private void Rotate(int quarters)
	{
		if (_stage.Sheet?.Path != _path || _path.Length == 0)
		{
			return;
		}
		if (_crop != null)
		{
			EndCrop();
		}
		Turned(_path, PhotosRules.Left(QuartersOf(_path), -quarters));
		DropSharp();
		_stage.Turn(quarters);
		Marks();
	}

	private void Turned(string path, int quarters)
	{
		if (quarters == 0)
		{
			_turned.Remove(path);
		}
		else
		{
			_turned[path] = quarters;
		}
	}

	private bool CanSave => _path.Length > 0 && QuartersOf(_path) != 0 && _stage.Sheet?.Path == _path && !_saving;

	private bool _saving;

	private void Save()
	{
		if (!CanSave || _stage.Sheet is not PhotosSheet s)
		{
			return;
		}
		if (!s.Jpeg)
		{
			SaveCopy();
			return;
		}
		string path = _path;
		int quarters = QuartersOf(path);
		_saving = true;
		_writing.Add(path);
		FileShell.Work("photos: save", delegate
		{
			string? trouble = null;
			try
			{
				PhotosKeep.Save(path, quarters, s.Changed);
			}
			catch (Exception ex)
			{
				Logger.Log("Photos: save: " + ex.Message);
				trouble = ex is PhotosTrouble ? ex.Message : ex is UnauthorizedAccessException ? "The file is read-only or you are not allowed to change it." : "It could not be saved: " + ex.Message;
			}
			Dispatcher.BeginInvoke((Action)delegate
			{
				_saving = false;
				_writing.Remove(path);
				if (IsOver)
				{
					return;
				}
				if (trouble != null)
				{
					Say(trouble, 8.0);
					Fresh();
				}
				else
				{
					Turned(path, PhotosRules.Left(QuartersOf(path), quarters));   // (turned once more while it was saved: that one is left)
					_sheets.Remove(path);
					_folderAt = default;
					Say("Saved");
					Ask();
				}
				Marks();
			});
		});
	}

	// A picture of its own in a place that is asked for. part: in what one sees.
	private void SaveCopy(Int32Rect? part = null, int w = 0, int h = 0)
	{
		if (_stage.Sheet is not PhotosSheet s || s.Path != _path)
		{
			return;
		}
		string path = _path, name = PhotosKeep.FreeName(path, part != null ? "cropped" : w > 0 ? w + " x " + h : QuartersOf(path) != 0 ? "turned" : "copy");
		Microsoft.Win32.SaveFileDialog ask = new Microsoft.Win32.SaveFileDialog { Title = "Save a copy", InitialDirectory = Path.GetDirectoryName(path), FileName = Path.GetFileName(name), AddExtension = true, OverwritePrompt = true, Filter = string.Join("|", PhotosKeep.Kinds.Select(k => k.Name + "|*" + k.Ext)) };
		ask.FilterIndex = 1 + Math.Max(0, Array.FindIndex(PhotosKeep.Kinds, k => k.Ext == Path.GetExtension(name)));
		// (while it is asked the window goes on: a slide show rests, and what is saved is the picture of now)
		int quarters = QuartersOf(path);
		double lean = _stage.Lean;
		bool shows = _show is { IsEnabled: true };
		_show?.Stop();
		bool yes = ask.ShowDialog(this) == true;
		if (shows && Down)
		{
			_showRests = true;
		}
		else if (shows)
		{
			_show?.Start();
		}
		if (yes && !IsOver)
		{
			CopyTo(ask.FileName, part, w, h, s, quarters, lean);
		}
	}

	internal void CopyTo(string to, Int32Rect? part, int w, int h)
	{
		if (_stage.Sheet is PhotosSheet s)
		{
			CopyTo(to, part, w, h, s, QuartersOf(s.Path), _stage.Lean);
		}
	}

	private void CopyTo(string to, Int32Rect? part, int w, int h, PhotosSheet s, int quarters, double lean)
	{
		string path = s.Path;
		int page = s.Page;
		if (!PhotosKeep.Writes(to))
		{
			Say("A picture is saved as JPEG, PNG, TIFF or BMP. Choose a name that ends with one of these.", 8.0);
			return;
		}
		if (to.Equals(path, StringComparison.OrdinalIgnoreCase))
		{
			if (s.Pages > 1)
			{
				Say(Path.GetFileName(path) + " has " + s.Pages + " pages, and only this one would be left. Choose another name.", 8.0);
				return;
			}
			Ask("This replaces the original picture. What is cut off and the size it had are lost." + PhotosRules.Lost(s.Noted, s.Bits, s.Print, s.Toned), ("Replace", delegate { Start(); }));
			_answer = FocusManager.GetFocusedElement(this) as FilesButton;
			return;
		}
		Start();

		void Start()
		{
			Say("Saving\u2026", 60.0);
			_writing.Add(to);
			FileShell.Work("photos: a copy", delegate
			{
				string? trouble = null;
				try
				{
					PhotosKeep.Copy(path, page, to, quarters, part, w, h, CancellationToken.None, lean, s.Changed);
				}
				catch (Exception ex)
				{
					Logger.Log("Photos: a copy: " + ex.Message);
					trouble = ex is PhotosTrouble ? ex.Message : "The copy could not be saved: " + ex.Message;
				}
				Dispatcher.BeginInvoke((Action)delegate
				{
					_writing.Remove(to);
					if (IsOver)
					{
						return;
					}
					Say(trouble ?? "Saved as " + Path.GetFileName(to), trouble != null ? 8.0 : 4.0);
					if (trouble != null)
					{
						Fresh();
						QaCame?.Invoke("refused");
					}
					else
					{
						if (_crop != null && path == _path)
						{
							EndCrop();
						}
						// (the original, turned once more meanwhile, or another picture of the folder that is a new one now)
						Turned(to, to.Equals(path, StringComparison.OrdinalIgnoreCase) ? PhotosRules.Left(QuartersOf(path), quarters) : 0);
						_sheets.Remove(to);
						if (Path.GetDirectoryName(to)?.Equals(_folder, StringComparison.OrdinalIgnoreCase) == true)
						{
							ReadFolder();
						}
						QaCame?.Invoke("copied");
					}
				});
			});
		}
	}

	private void Delete()
	{
		if (_at < 0 || _path.Length == 0)
		{
			return;
		}
		string path = _path;
		FileShell.Work("recycle", delegate
		{
			FileShell.RecycleNow(new[] { path }, forever: false);
			bool gone = !File.Exists(path);
			Dispatcher.BeginInvoke((Action)delegate
			{
				if (IsOver || !gone)
				{
					return;   // (the user said no to Windows' question)
				}
				int i = _all.FindIndex(s => Path.Combine(_folder, s.Name).Equals(path, StringComparison.OrdinalIgnoreCase));
				if (i >= 0)
				{
					_all.RemoveAt(i);
					_sheets.Remove(path);
					_turned.Remove(path);
					if (_all.Count == 0)
					{
						Empty();
						_strip?.Takes(_folder, Array.Empty<(string, long, DateTime)>(), -1);
						Named();
						Marks();
					}
					else if (path.Equals(_path, StringComparison.OrdinalIgnoreCase))
					{
						int to = Math.Min(_way < 0 ? Math.Max(0, i - 1) : i, _all.Count - 1);
						(_comes, _way) = (PhotosComes.Shrink, to < i ? -1 : 1);
						Look(PathOf(to));
						_strip?.Takes(_folder, _all.Select(s => (s.Name, s.Size, s.Changed)).ToList(), _at);
					}
				}
				Note("Deleted " + Path.GetFileName(path), "Undo", FileUndo.Back);
			});
		});
	}

	private void Undone(string what)
	{
		if (IsOver)
		{
			return;
		}
		Say(what);
		_folderAt = default;
		ReadFolder();
	}

	private void CopyPicture()
	{
		if (_path.Length == 0)
		{
			return;
		}
		string path = _path;
		int page = _stage.Sheet?.Page ?? -1, quarters = QuartersOf(path);
		FileShell.Work("copy picture", delegate
		{
			try
			{
				Clipboard.SetDataObject(Packed(path, page, quarters), copy: true);
				Dispatcher.BeginInvoke((Action)delegate { Say("Copied", 1.6); });
			}
			catch (Exception ex)
			{
				Logger.Log("Photos: copy: " + ex.Message);
				Dispatcher.BeginInvoke((Action)delegate { Say("It could not be copied: " + PhotosReader.Words(ex)); });
			}
		});
	}

	// The whole picture for the clipboard, as a bitmap for every program and as PNG for those that know what is see-through.
	internal static DataObject Packed(string path, int page, int quarters)
	{
		using PhotosWic f = new PhotosWic(path, CancellationToken.None, page);
		PhotosSheet s = f.Make(f.W, f.H, null, CancellationToken.None);
		BitmapSource b = quarters == 0 ? s.Picture : new TransformedBitmap(s.Picture, new RotateTransform(quarters * 90.0));
		b.Freeze();
		DataObject data = new DataObject();
		data.SetImage(b);
		if (s.Alpha)
		{
			MemoryStream png = new MemoryStream();
			PngBitmapEncoder e = new PngBitmapEncoder();
			e.Frames.Add(BitmapFrame.Create(b));
			e.Save(png);
			data.SetData("PNG", png);
		}
		return data;
	}

	// ----- full screen and the slide show

	internal void Full()
	{
		if (_full.On)
		{
			EndFull();
			return;
		}
		if (_crop != null)
		{
			EndCrop();
		}
		Loose(_view!);
		_full.Begin(_view!);
		if (!_full.On)
		{
			_viewAt!.Children.Add(_view!);
			return;
		}
		Lays(atOnce: true);
		OnBlack(true);
		_stage.Focus();
		Hides();
	}

	private void EndFull()
	{
		if (!_full.On)
		{
			return;
		}
		EndShow();
		_full.End();
		Lays(atOnce: true);
		Loose(_view!);
		_viewAt!.Children.Insert(0, _view!);
		OnBlack(false);
		_rest?.Stop();
		_view!.ClearValue(CursorProperty);
		_stage.Focus();
	}

	private void OnBlack(bool on)
	{
		_stage.PageDark = on || L.Dark;
		_back!.Wears(on ? _black : _glass);
		_on!.Wears(on ? _black : _glass);
		_back.See(false);
		_on.See(false);
		NoNote();
		_fullRise!.Go(on);
		FullNow();
	}

	// When the pointer rests, the buttons go; in full screen the pointer itself and everything else with them.
	private void Hides()
	{
		_rest ??= Later(2200.0, delegate
		{
			if (_view == null)
			{
				return;
			}
			if (_full.On && _fullBar!.IsMouseOver || _back!.IsMouseOver || _on!.IsMouseOver)
			{
				Hides();   // (it rests on one of them)
				return;
			}
			_back.See(false);
			_on.See(false);
			if (_full.On)
			{
				_view.Cursor = Cursors.None;
				_fullRise?.Go(false);
			}
		});
		_rest.Stop();
		_rest.Start();
	}

	internal static double ShowSeconds = 4.0;

	private bool _showWaits, _showRests;   // for a picture that is on its way; until the window is seen again

	internal bool Shows => _show != null;

	protected override bool MovesByItself => Shows;

	internal void Show_()
	{
		if (_show != null)
		{
			EndShow();
			return;
		}
		if (_all.Count < 2)
		{
			Say("There is only one picture in this folder.");
			return;
		}
		if (!_full.On)
		{
			Full();
		}
		_way = 1;
		_fullRise?.Go(false);
		_show = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromSeconds(ShowSeconds) };
		_show.Tick += delegate { ShowNext(); };
		_showRests = false;
		_show.Start();
		StayOn.Ask(this, true);
		FullNow();
	}

	private void ShowNext()
	{
		if (_show == null || _at < 0)
		{
			return;
		}
		if (Down)
		{
			Seen_(false);
			return;
		}
		string next = PathOf((_at + 1) % _all.Count);
		if (!_sheets.ContainsKey(next) && !_bad.ContainsKey(next))
		{
			_showWaits = true;   // (it is on its way: the change comes with it)
			_show.Stop();
			return;
		}
		_showWaits = false;
		_comes = PhotosComes.Fade;
		Go(1);
		_show.Stop();
		_show.Start();
	}

	private void EndShow()
	{
		if (_show != null)
		{
			_show.Stop();
			_show = null;
			_showWaits = _showRests = false;
			StayOn.Ask(this, false);
			FullNow();
		}
	}

	// ----- keys

	private FilesButton? _answer;   // the first answer to a question, as long as it is asked

	protected override bool Pressed(Key key, bool ctrl, bool shift, bool alt)
	{
		// While something is asked, Enter and the keys from one answer to the next belong to the question, not to the crop or the picture.
		if (_answer is { IsVisible: true } && !ctrl && !alt && key is Key.Enter or Key.Space or Key.Tab or Key.Left or Key.Right or Key.Up or Key.Down)
		{
			IInputElement? at = FocusManager.GetFocusedElement(this);
			if (at is FilesButton { IsVisible: true } || at is TextBox && key != Key.Enter)
			{
				return false;   // (the button takes it itself)
			}
			_answer.Focus();   // (one was elsewhere: nothing is replaced before one has seen which answer is chosen)
			return true;
		}
		if (Keyboard.FocusedElement is TextBox && key is not (Key.Escape or Key.F11 or Key.F5))
		{
			if (key == Key.Enter && _crop != null)
			{
				SaveCrop();
				return true;
			}
			return false;
		}
		if (alt)
		{
			if (key == Key.Enter)
			{
				Full();
				return true;
			}
			return false;
		}
		if (_crop != null)
		{
			if (key == Key.Escape)
			{
				EndCrop();
				return true;
			}
			if (key == Key.Enter)
			{
				SaveCrop();
				return true;
			}
			if (_crop.Keys(key, shift, ctrl))
			{
				return true;
			}
			if (key is Key.OemComma or Key.OemPeriod && _scale != null)
			{
				_scale.Value += (key == Key.OemComma ? -1.0 : 1.0) * (shift ? 1.0 : 0.1);
				return true;
			}
		}
		switch (key)
		{
		case Key.Right when !ctrl: Go(1); return true;
		case Key.Left when !ctrl: Go(-1); return true;
		case Key.Space when _show != null: Pause(); return true;
		case Key.Space: Go(shift ? -1 : 1); return true;
		case Key.Home: GoTo(0); return true;
		case Key.End: GoTo(_all.Count - 1); return true;
		case Key.PageDown or Key.PageUp when _stage.Sheet is { Pages: > 1, Film: false }: Turn(key == Key.PageDown ? 1 : -1); return true;
		case Key.PageDown: Go(1); return true;
		case Key.PageUp: Go(-1); return true;
		case Key.Up when _stage.Larger: _stage.Pan(new Vector(0.0, 80.0)); return true;
		case Key.Down when _stage.Larger: _stage.Pan(new Vector(0.0, -80.0)); return true;
		case Key.D0 or Key.NumPad0: _stage.Whole(); return true;
		case Key.D1 or Key.NumPad1: _stage.OneToOne(); return true;
		case Key.OemPlus or Key.Add: _stage.By(1.25); return true;
		case Key.OemMinus or Key.Subtract: _stage.By(0.8); return true;
		case Key.R when !ctrl: Rotate(shift ? -1 : 1); return true;
		case Key.Delete: Delete(); return true;
		case Key.Z when ctrl: FileUndo.Said = Undone; FileUndo.Back(); return true;
		case Key.C when ctrl && shift: CopyPath(); return true;
		case Key.C when ctrl: CopyPicture(); return true;
		case Key.S when ctrl && shift: SaveCopy(); return true;
		case Key.S when ctrl: Save(); return true;
		case Key.W when ctrl: Close(); return true;
		case Key.C or Key.X when !ctrl && !_full.On: Crop(); return true;
		case Key.I when !ctrl && !_full.On: Details(); return true;
		case Key.T when !ctrl && !_full.On: Strips(); return true;
		case Key.F or Key.F11 or Key.Enter: Full(); return true;
		case Key.F5: Show_(); return true;
		case Key.Escape when _show != null || _full.On: EndFull(); return true;
		}
		return false;
	}

	private void Pause()
	{
		if (_show!.IsEnabled || _showWaits)
		{
			_show.Stop();
			_showWaits = false;
			Say("Paused", 1.2);
		}
		else
		{
			_show.Start();
			Say("Goes on", 1.2);
		}
		FullNow();
	}

	private void CopyPath()
	{
		if (_path.Length > 0)
		{
			FileShell.CopyText(_path);
			Say("Path copied", 1.6);
		}
	}

	internal string QaTrouble => _trouble ?? "";

	internal bool QaFilms => _film?.Shown != null;

	internal int QaFilmTurns => _film?.Turns ?? 0;

	internal int QaKept => _sheets.Count;

	internal IReadOnlyList<string> QaNames => _all.Select(s => s.Name).ToList();

	// Read again although nothing else was asked for: the file, or the room it has, is another one.
	internal void QaAgain()
	{
		_sheets.Remove(_path);
		Ask();
	}

	internal bool QaPress(Key key, bool ctrl = false, bool shift = false) => Pressed(key, ctrl, shift, false);

	internal bool QaBusy => _reader.Busy;

	internal string QaReader => $"{_reader.QaState}; cannot be read: {string.Join(", ", _bad.Keys.Select(Path.GetFileName))}; listing {_listing}";

	internal string QaState => _reader.QaState;

	internal bool QaFull => _full.On;

	internal bool QaCanSave => CanSave;

	internal bool QaHas(string path) => _sheets.ContainsKey(path);

	internal DateTime? QaTime(string path) => _sheets.GetValueOrDefault(path)?.Changed;

	internal void QaFresh() => Fresh();
}
