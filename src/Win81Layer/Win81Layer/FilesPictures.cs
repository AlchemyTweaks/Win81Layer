#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// The icons and small pictures of the windows of files. Those on the screen come first, from the top down, several at a time; what
// has been made once stays for every tab and window, as many as fit in some megabytes, so going back to a folder shows it whole
// at once. Soon after the last window is closed everything goes.
internal sealed class FilePictures
{
	private static readonly HashSet<string> Own = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".exe", ".lnk", ".ico", ".url", ".appref-ms", ".msc", ".scr", ".cpl", ".cur", ".ani" };

	private static readonly HashSet<string> Pictured = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".jfif", ".png", ".webp", ".gif", ".bmp", ".tif", ".tiff", ".heic", ".avif", ".dng", ".cr2", ".nef", ".arw", ".mp4", ".m4v", ".mov", ".mkv", ".avi", ".wmv", ".webm", ".mts", ".psd", ".pdf", ".svg", ".mp3", ".m4a", ".flac" };

	internal const FileAttributes Away = (FileAttributes)0x441000;   // in the cloud only: looking into it would bring it down

	private const long Room = 64L * 1024L * 1024L, RoomClosed = 16L * 1024L * 1024L;

	// ----- what has been made, for all windows (UI thread)

	private sealed class Made
	{
		internal string Path = "";
		internal int Px;
		internal DateTime Changed;
		internal long Size, Bytes;
		internal ImageSource? Picture;   // null: it has none of its own
		internal bool Thumb;
		internal FileEntry? By;          // the entry that shows it
	}

	private sealed class SamePath : IEqualityComparer<(string Path, int Px)>
	{
		public bool Equals((string Path, int Px) a, (string Path, int Px) b) => a.Px == b.Px && a.Path.Equals(b.Path, StringComparison.OrdinalIgnoreCase);

		public int GetHashCode((string Path, int Px) a) => StringComparer.OrdinalIgnoreCase.GetHashCode(a.Path) * 31 + a.Px;
	}

	private static readonly Dictionary<(string, int), LinkedListNode<Made>> Known = new Dictionary<(string, int), LinkedListNode<Made>>(new SamePath());

	private static readonly LinkedList<Made> ByUse = new LinkedList<Made>();

	private static readonly Dictionary<string, ImageSource?> Kinds = new Dictionary<string, ImageSource?>(StringComparer.OrdinalIgnoreCase);

	private static long _held;

	private static int _open;

	private static DispatcherTimer? _later;

	internal static long Held => _held;

	private static void Keep(FileEntry e, int px, ImageSource? picture, bool thumb)
	{
		string path = e.Path;
		if (Known.Remove((path, px), out LinkedListNode<Made>? old))
		{
			_held -= old.Value.Bytes;
			ByUse.Remove(old);
		}
		Made m = new Made { Path = path, Px = px, Changed = e.Changed, Size = e.Size, Picture = picture, Thumb = thumb, By = e, Bytes = 300L + (picture is BitmapSource b ? (long)b.PixelWidth * b.PixelHeight * 4L : 0L) };
		Known[(path, px)] = ByUse.AddLast(m);
		_held += m.Bytes;
		Shrink(Room, e);
	}

	private static void Shrink(long room, FileEntry? but = null)
	{
		while (_held > room && ByUse.First is { } first && (but == null || !ReferenceEquals(first.Value.By, but)))
		{
			Made m = first.Value;
			ByUse.RemoveFirst();
			Known.Remove((m.Path, m.Px));
			_held -= m.Bytes;
			Leave(m);
		}
	}

	private static void Leave(Made m)
	{
		if (m.By is FileEntry e && e.PictureFor == m.Px)
		{
			(e.Picture, e.PictureFor, e.Thumb) = (null, 0, false);
		}
		m.By = null;
	}

	private static bool Take(FileEntry e, int px)
	{
		if (!Known.TryGetValue((e.Path, px), out LinkedListNode<Made>? n) || n.Value.Changed != e.Changed || n.Value.Size != e.Size)
		{
			return false;
		}
		Made m = n.Value;
		if (m.By != null && !ReferenceEquals(m.By, e))
		{
			Leave(m);   // (the same file in another tab or window; it is taken from here again when it is seen again)
		}
		m.By = e;
		ByUse.Remove(n);
		ByUse.AddLast(n);
		(e.Picture, e.PictureFor, e.Thumb, e.Waits) = (m.Picture, px, m.Thumb && m.Picture != null, false);
		return true;
	}

	// Another set of icons, other colours.
	internal static void Forget()
	{
		Shrink(-1L);
		lock (Kinds)
		{
			Kinds.Clear();
		}
	}

	// ----- one window

	private sealed class Asked
	{
		internal FileEntry E = null!;
		internal int Px;
		internal string Kind = "";
	}

	// What is to be made: the newest drawing first, and in it from the top down.
	private sealed class Line
	{
		internal readonly LinkedList<Queue<Asked>> Wanted = new LinkedList<Queue<Asked>>();
		internal int Count, Batch = -1, Working, Idle, Most;
	}

	private const int LingerMs = 1500;

	private readonly Dispatcher _ui;

	private readonly Action<bool> _came;

	// Those Windows has kept; those that have to be made; and those Windows is to keep for the next time, once all is shown.
	private readonly Line[] _lines = { new Line { Most = 3 }, new Line { Most = Math.Clamp(Environment.ProcessorCount / 2, 2, 6) }, new Line { Most = 1 } };

	private volatile bool _gone;

	private int _batch;

	private readonly string? _set;

	internal FilePictures(Dispatcher ui, Action<bool> came)
	{
		(_ui, _came) = (ui, came);
		_set = IconSets.Active(SettingsStore.FastSnapshot);
		_open++;
		_later?.Stop();
	}

	internal void Close()
	{
		if (_gone)
		{
			return;
		}
		_gone = true;
		foreach (Line l in _lines)
		{
			lock (l)
			{
				l.Wanted.Clear();
				l.Count = 0;
				Monitor.PulseAll(l);
			}
		}
		if (--_open > 0)
		{
			return;
		}
		Shrink(RoomClosed);
		if (_later == null)
		{
			_later = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(90.0) };
			_later.Tick += delegate
			{
				_later!.Stop();
				if (_open == 0)
				{
					Forget();
					AfterWindow.Closed();
				}
			};
		}
		_later.Start();
	}

	internal int Waiting => _lines[0].Count + _lines[1].Count;

	internal static bool HasPicture(FileEntry e) => !e.Folder && Pictured.Contains(e.Ext);

	// A new drawing begins: what it asks for goes before what was asked for earlier.
	internal void Begin() => _batch++;

	// What can be drawn of it now; what is missing comes later and Came is called.
	internal ImageSource? Of(FileEntry e, int px) => Of(e, px, false);

	// Not seen yet, but soon: made when nothing else is waiting.
	internal void Soon(FileEntry e, int px)
	{
		if (e.PictureFor != px && e.Picture == null)
		{
			Of(e, px, true);
		}
	}

	private ImageSource? Of(FileEntry e, int px, bool soon)
	{
		if (e.Asked == 1 && !soon)
		{
			e.Asked = 2;
		}
		if (e.PictureFor == px && e.Picture != null)
		{
			return e.Picture;
		}
		string kind = KindOf(e, px);
		if (e.PictureFor != px)
		{
			bool own = Own.Contains(e.Ext) || Pictured.Contains(e.Ext) || MayHaveOwn(e);
			if (!own && Plain(kind) is ImageSource known)
			{
				(e.Picture, e.PictureFor) = (known, px);
				return known;
			}
			if (!own || !Take(e, px) || (e.Picture == null && Plain(kind) == null))
			{
				e.PictureFor = px;
				e.Waits = px > 40 && e.Picture == null && HasPicture(e) && (e.Is & Away) == 0;
				e.Asked = soon ? 1 : 2;
				Ask(0, new Asked { E = e, Px = px, Kind = kind }, soon);
			}
		}
		return e.Picture ??= e.Waits ? null : Plain(kind);
	}

	private static ImageSource? Plain(string kind)
	{
		lock (Kinds)
		{
			return Kinds.TryGetValue(kind, out ImageSource? s) ? s : null;
		}
	}

	private static bool MayHaveOwn(FileEntry e) => e.Folder && e.Role == null && (e.Is & (FileAttributes.ReadOnly | FileAttributes.System)) != 0;

	private string KindOf(FileEntry e, int px) => (e.Role != null ? "<" + e.Role + ">" : e.Folder ? "<folder>" : e.Ext.Length == 0 ? "<file>" : e.Ext) + "|" + px + "|" + _set;

	private void Ask(int line, Asked a, bool soon)
	{
		Line l = _lines[line];
		lock (l)
		{
			if (_gone)
			{
				return;
			}
			if (soon)
			{
				if (l.Wanted.First is not { Value.Count: < 200 } first || l.Wanted.Count == 1)
				{
					first = l.Wanted.AddFirst(new Queue<Asked>());
				}
				first.Value.Enqueue(a);
			}
			else
			{
				if (l.Batch != _batch || l.Wanted.Count == 0)
				{
					l.Batch = _batch;
					l.Wanted.AddLast(new Queue<Asked>());
				}
				l.Wanted.Last!.Value.Enqueue(a);
			}
			l.Count++;
			while (l.Count > 700 && l.Wanted.Count > 1)
			{
				foreach (Asked old in l.Wanted.First!.Value)
				{
					old.E.PictureFor = 0;   // passed by long ago; asked for again when it is seen again
				}
				l.Count -= l.Wanted.First.Value.Count;
				l.Wanted.RemoveFirst();
			}
			if (l.Idle > 0)
			{
				Monitor.Pulse(l);
				if (l.Count <= l.Idle)
				{
					return;
				}
			}
			if (l.Working >= l.Most)
			{
				return;
			}
			l.Working++;
		}
		// (thumbnails are the shell's work, which wants a thread of its kind)
		Thread t = new Thread(() => Work(line)) { IsBackground = true, Name = "File pictures", Priority = line == 0 ? ThreadPriority.Normal : line == 1 ? ThreadPriority.BelowNormal : ThreadPriority.Lowest };
		t.SetApartmentState(ApartmentState.STA);
		t.Start();
	}

	private Asked? Next(Line l)
	{
		lock (l)
		{
			while (true)
			{
				if (_gone)
				{
					l.Working--;
					return null;
				}
				while (l.Wanted.Last is { } last)
				{
					if (!last.Value.TryDequeue(out Asked? a))
					{
						l.Wanted.RemoveLast();
						continue;
					}
					l.Count--;
					if (!a.E.Passed)
					{
						return a;
					}
				}
				l.Idle++;
				bool more = Monitor.Wait(l, LingerMs);
				l.Idle--;
				if (!more && l.Count == 0)
				{
					l.Working--;
					return null;
				}
			}
		}
	}

	private void Work(int line)
	{
		if (line == 2)
		{
			Late();
			return;
		}
		while (Next(_lines[line]) is Asked a)
		{
			ImageSource? own = null, kind = Plain(a.Kind);
			bool thumb = false, last = true, late = false;
			try
			{
				string path = a.E.Path;
				if (line == 1)
				{
					own = Photo(path, a.Px);
					late = own != null && a.E.Size > 400_000L;
					own ??= AppInventory.KeptThumbnail(path, a.Px, make: true);
					thumb = own != null;
				}
				else if (!a.E.Folder && Pictured.Contains(a.E.Ext))
				{
					own = AppInventory.KeptThumbnail(path, a.Px);
					thumb = own != null;
					// (what is kept can be far smaller than what is asked for: it is shown until the right one is made)
					if ((own is not BitmapSource kept || Math.Max(kept.PixelWidth, kept.PixelHeight) < a.Px) && (a.E.Is & Away) == 0)
					{
						last = false;
					}
				}
				else if (!a.E.Folder && Own.Contains(a.E.Ext) && (a.E.Is & Away) == 0)
				{
					own = AppIconOverrides.ForRow(path, Path.GetFileNameWithoutExtension(path), a.Px) ?? AppInventory.LoadIcon(path, a.Px);
				}
				else if (MayHaveOwn(a.E) && File.Exists(Path.Combine(path, "desktop.ini")) && IconFile.Of(path) is (string file, int index) && !IsPlain(file, index))
				{
					own = AppInventory.ExactExtractIcon(file, index, a.Px) ?? AppInventory.ExactIconFile(file, a.Px);
				}
				if (own == null && kind == null)
				{
					kind = KindPicture(a.E, a.Px);
				}
				own = own == null ? null : Fit(own, a.Px, thumb);
			}
			catch (Exception ex)
			{
				Logger.Log("Files: a picture: " + ex.Message);
			}
			_here.Enqueue(new Here(a, own, thumb, kind, last));
			if (Interlocked.Exchange(ref _telling, 1) == 0)
			{
				_ui.BeginInvoke(DispatcherPriority.Loaded, (Action)Hand);
			}
			if (!last || late)
			{
				Ask(last ? 2 : 1, a, false);
			}
		}
	}

	// Windows makes its own of the photographs that were shown, as in a folder of its Explorer: the next time they are only fetched.
	private void Late()
	{
		SetThreadPriority(GetCurrentThread(), 0x00010000);   // THREAD_MODE_BACKGROUND_BEGIN: the disk too is asked last
		while (Next(_lines[2]) is Asked a)
		{
			while (!_gone && (_lines[0].Count > 0 || _lines[1].Count > 0 || Lite.On))
			{
				Thread.Sleep(250);
			}
			if (!_gone)
			{
				AppInventory.KeptThumbnail(a.E.Path, 256, make: true);
			}
		}
	}

	private static readonly HashSet<string> Read = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".jfif", ".png", ".bmp", ".gif", ".webp", ".tif", ".tiff" };

	// A photograph made small here: Windows makes one after the other, this goes several at a time. null: Windows is to do it.
	internal static BitmapSource? Photo(string path, int px)
	{
		string ext = Path.GetExtension(path);
		if (!Read.Contains(ext))
		{
			return null;
		}
		try
		{
			bool jpeg = ext.StartsWith(".j", StringComparison.OrdinalIgnoreCase);
			// (a camera's own small picture is at the start of the file; everything else needs all of it: read in one go, for several
			// that read bit by bit at the same time keep a hard disk busy with moving its head)
			using WholeFile? whole = jpeg && px <= 160 ? null : WholeFile.Read(path);
			using Stream s = whole != null ? whole.Open() : new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536);
			BitmapFrame f = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
			int w = f.PixelWidth, h = f.PixelHeight, most = Math.Max(w, h);
			if (!jpeg && (long)w * h > 50_000_000L)
			{
				return null;
			}
			int turned = 1;
			try
			{
				turned = jpeg && (f.Metadata as BitmapMetadata)?.GetQuery("System.Photo.Orientation") is ushort o ? o : 1;
			}
			catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException or IOException)
			{
			}
			BitmapSource? small = null;
			// The small picture the camera itself put into the file, if it is large enough and of the same shape
			if (jpeg && px <= 160)
			{
				try
				{
					small = f.Thumbnail is BitmapSource t && Math.Max(t.PixelWidth, t.PixelHeight) >= px && Math.Abs((double)t.PixelWidth / t.PixelHeight - (double)w / h) < 0.02 ? t : null;
				}
				catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or IOException or FileFormatException)
				{
				}
			}
			if (small == null)
			{
				using WholeFile? all = whole == null ? WholeFile.Read(path) : null;
				using Stream? again = all?.Open();
				s.Position = 0L;
				BitmapImage b = new BitmapImage();
				b.BeginInit();
				(b.CacheOption, b.CreateOptions, b.StreamSource) = (BitmapCacheOption.OnLoad, BitmapCreateOptions.IgnoreColorProfile, again ?? s);
				if (most > px)
				{
					if (w >= h)
					{
						b.DecodePixelWidth = px;
					}
					else
					{
						b.DecodePixelHeight = px;
					}
				}
				b.EndInit();
				small = b;
			}
			most = Math.Max(small.PixelWidth, small.PixelHeight);
			double k = most > px ? (double)px / most : 1.0;
			if (turned > 1 || k < 1.0)
			{
				TransformGroup g = new TransformGroup();
				g.Children.Add(new ScaleTransform(turned is 2 or 4 or 5 or 7 ? -k : k, k));
				if (turned is 3 or 4 or 5 or 6 or 7 or 8)
				{
					g.Children.Add(new RotateTransform(turned is 3 or 4 ? 180.0 : turned is 5 or 8 ? 270.0 : 90.0));
				}
				small = new TransformedBitmap(small, g);
			}
			// (a picture of its own in the shape the screen is drawn from, without the file behind it)
			BitmapSource flat = new CachedBitmap(new FormatConvertedBitmap(small, small.Format == PixelFormats.Bgr32 || small.Format == PixelFormats.Bgr24 || small.Format == PixelFormats.Rgb24 || small.Format == PixelFormats.Gray8 ? PixelFormats.Bgr32 : PixelFormats.Pbgra32, null, 0.0), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
			flat.Freeze();
			return flat;
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			return null;   // (not a picture, or of a kind nothing here can read)
		}
	}

	// A file in memory that is given back at once, not when the next collection comes.
	private sealed unsafe class WholeFile : IDisposable
	{
		private const long Most = 80L * 1024L * 1024L;

		private byte* _at;

		private long _size;

		internal static WholeFile? Read(string path)
		{
			using Microsoft.Win32.SafeHandles.SafeFileHandle h = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan);
			long size = RandomAccess.GetLength(h);
			if (size is <= 0L or > Most)
			{
				return null;
			}
			WholeFile f = new WholeFile { _at = (byte*)NativeMemory.Alloc((nuint)size), _size = size };
			try
			{
				long at = 0L;
				while (at < size)
				{
					int n = RandomAccess.Read(h, new Span<byte>(f._at + at, (int)Math.Min(size - at, 1L << 20)), at);
					if (n <= 0)
					{
						break;
					}
					at += n;
				}
				f._size = at;
				return f;
			}
			catch
			{
				f.Dispose();
				throw;
			}
		}

		internal Stream Open() => new UnmanagedMemoryStream(_at, _size);

		public void Dispose()
		{
			NativeMemory.Free(_at);
			_at = null;
		}
	}

	[DllImport("kernel32.dll")]
	private static extern nint GetCurrentThread();

	[DllImport("kernel32.dll")]
	private static extern bool SetThreadPriority(nint thread, int priority);

	// ----- what is ready goes to the window

	private readonly record struct Here(Asked A, ImageSource? Own, bool Thumb, ImageSource? Plain, bool Last);

	private readonly ConcurrentQueue<Here> _here = new ConcurrentQueue<Here>();

	private int _telling;

	private long _handed;

	private DispatcherTimer? _pause;

	private const double EveryMs = 33.0;

	// The first at once, the others together, thirty times a second at most: every time the whole list is drawn, and one drawing
	// for each picture left the window without an ear for the mouse and the keys while a folder of photographs came in.
	private void Hand()
	{
		_pause?.Stop();
		if (_gone)
		{
			_here.Clear();
			return;
		}
		double left = _handed == 0L ? 0.0 : EveryMs - Stopwatch.GetElapsedTime(_handed).TotalMilliseconds;
		if (left > 1.0)
		{
			if (_pause == null)
			{
				_pause = new DispatcherTimer(DispatcherPriority.Loaded, _ui);
				_pause.Tick += delegate { Hand(); };
			}
			_pause.Interval = TimeSpan.FromMilliseconds(left);
			_pause.Start();
			return;
		}
		Interlocked.Exchange(ref _telling, 0);
		bool drawn = false, small = false;
		while (_here.TryDequeue(out Here h))
		{
			if (Put(h.A, h.Own, h.Thumb, h.Plain, h.Last))
			{
				drawn = true;
				small |= h.A.Px <= 40;
			}
		}
		if (drawn)
		{
			_handed = Stopwatch.GetTimestamp();
			_came(small);
		}
	}

	// true: something that is on the screen looks different now
	private bool Put(Asked a, ImageSource? own, bool thumb, ImageSource? plain, bool last)
	{
		FileEntry e = a.E;
		bool drawn = false;
		if (plain != null)
		{
			lock (Kinds)
			{
				Kinds[a.Kind] = plain;
			}
		}
		if (e.PictureFor == a.Px)
		{
			(ImageSource? had, bool waited) = (e.Picture, e.Waits);
			if (own != null)
			{
				(e.Picture, e.Thumb, e.Waits) = (own, thumb, false);
			}
			else if (last || !e.Waits)
			{
				e.Waits &= !last;
				e.Picture = plain ?? e.Picture;   // (what it had can be the small one of the list)
			}
			if (last)
			{
				bool plainly = ReferenceEquals(e.Picture, plain);
				if (!plainly || Pictured.Contains(e.Ext) || Own.Contains(e.Ext) || MayHaveOwn(e))
				{
					Keep(e, a.Px, plainly ? null : e.Picture, e.Thumb);
				}
			}
			drawn = e.Asked == 2 && (e.Waits != waited || !ReferenceEquals(e.Picture, had));
			if (last)
			{
				e.Asked = 0;
			}
		}
		return drawn;
	}

	private static bool IsPlain(string file, int index) => index is 3 or -3 or 0 && (file.EndsWith("imageres.dll", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(file).StartsWith("folder-", StringComparison.OrdinalIgnoreCase));

	// One picture element for each dot of the screen: scaling them anew for every drawing would cost each time.
	private static ImageSource Fit(ImageSource s, int px, bool thumb)
	{
		if (s is not BitmapSource b)
		{
			return s;
		}
		int most = Math.Max(b.PixelWidth, b.PixelHeight);
		if (most == px || (thumb && most < px))
		{
			return b;
		}
		if (b.PixelWidth == b.PixelHeight && most > px)
		{
			return IconSets.Sized(b, px);
		}
		if (most <= px)
		{
			return b;
		}
		TransformedBitmap t = new TransformedBitmap(b, new ScaleTransform((double)px / most, (double)px / most));
		BitmapSource flat = new CachedBitmap(t, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
		flat.Freeze();
		return flat;
	}

	// ----- by kind

	private ImageSource? KindPicture(FileEntry e, int px)
	{
		if (e.Role != null || e.Folder)
		{
			return System(e.Role ?? "folder", px, _set, e.Role is null or "bin" ? null : e.Path);
		}
		if (e.Ext.Length > 0)
		{
			if (FileKinds.Icon(e.Ext) is (string file, int index))
			{
				string end = Path.GetExtension(file);
				ImageSource? icon = end.Equals(".ico", StringComparison.OrdinalIgnoreCase) ? AppInventory.ExactIconFile(file, px) : AppInventory.ExactExtractIcon(file, index, px);
				if (icon != null)
				{
					return Fit(icon, px, false);
				}
			}
			if (Packaged(e.Ext, px) is ImageSource made)
			{
				return Fit(made, px, false);
			}
		}
		return Paper(e.Ext, px);
	}

	// A place's picture: from the set of icons in use, else the one Windows shows for it.
	internal static ImageSource? System(string role, int px, string? set, string? path = null)
	{
		(string asset, int number) = role switch
		{
			"documents" => ("documents81.ico", -112), "downloads" => ("downloads81.ico", -184), "music" => ("music81.ico", -108), "pictures" => ("pictures81.ico", -113),
			"videos" => ("videos81.ico", -189), "desktop" => ("folder81b.ico", -183), "computer" => ("thispc81b.ico", -109), "network" => ("network81.ico", -25),
			"bin" => ("recyclebin-empty81a.ico", -55), "bin-full" => ("recyclebin-full81a.ico", -54),
			"drive" => ("drive", -30), "drive-system" => ("drive-system", -36), "drive-usb" => ("drive-usb", -35), "drive-cd" => ("drive-optical", -30), "drive-network" => ("drive-network", -33),
			_ => ("folder81b.ico", 3)
		};
		if (set != null && IconSets.PictureFor(set, asset, small: px <= 96) is BitmapSource own)
		{
			return Fit(own, px, false);
		}
		if (path != null && IconFile.Of(path) is (string file, int index))
		{
			ImageSource? shown = file.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) ? AppInventory.ExactIconFile(file, px) : AppInventory.ExactExtractIcon(file, index, px);
			if (shown != null)
			{
				return Fit(shown, px, false);
			}
		}
		if (role == "folder" && IconFile.Of(Environment.SystemDirectory) is (string plain, int at) && plain.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) && AppInventory.ExactIconFile(plain, px) is ImageSource chosen)
		{
			return Fit(chosen, px, false);   // (the folders' icon is a file of one's own)
		}
		return AppInventory.ExactExtractIcon(Path.Combine(Environment.SystemDirectory, "imageres.dll"), number, px) is ImageSource w ? Fit(w, px, false) : null;
	}

	// The icon a packaged app has for this kind of file: a picture among its files, in several sizes.
	private static ImageSource? Packaged(string ext, int px)
	{
		StringBuilder name = new StringBuilder(1040);
		uint length = 1040u;
		if (AssocQueryStringW(0u, 15, ext, null, name, ref length) != 0 || name.Length < 3 || name[0] != '@')
		{
			return null;
		}
		StringBuilder at = new StringBuilder(1040);
		if (SHLoadIndirectString(name.ToString(), at, 1040u, 0) != 0 || !File.Exists(at.ToString()))
		{
			return null;
		}
		string file = at.ToString();
		string stem = Path.GetFileName(file);
		int dot = stem.IndexOf('.');
		string? best = null;
		int size = 0;
		try
		{
			foreach (string f in Directory.EnumerateFiles(Path.GetDirectoryName(file)!, stem.Substring(0, dot) + ".targetsize-*.png"))
			{
				string n = Path.GetFileName(f);
				int from = n.IndexOf("targetsize-", StringComparison.OrdinalIgnoreCase) + 11, to = from;
				while (to < n.Length && char.IsAsciiDigit(n[to]))
				{
					to++;
				}
				if (n.Contains("contrast", StringComparison.OrdinalIgnoreCase) || !int.TryParse(n.AsSpan(from, to - from), out int s))
				{
					continue;
				}
				if (best == null || (size < px ? s > size : s >= px && s < size))
				{
					(best, size) = (f, s);
				}
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
		using FileStream stream = File.OpenRead(best ?? file);
		BitmapSource b = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
		b.Freeze();
		return b;
	}

	// A sheet of paper with a folded corner and the ending on it, for the kinds nobody has an icon for.
	internal static ImageSource Paper(string ext, int px)
	{
		DrawingVisual v = new DrawingVisual();
		double w = Math.Round(px * 0.76), left = Math.Round((px - w) / 2.0), fold = Math.Round(px * 0.24);
		using (DrawingContext dc = v.RenderOpen())
		{
			StreamGeometry sheet = new StreamGeometry(), corner = new StreamGeometry();
			using (StreamGeometryContext c = sheet.Open())
			{
				c.BeginFigure(new Point(left + 0.5, 0.5), true, true);
				c.LineTo(new Point(left + w - fold - 0.5, 0.5), true, true);
				c.LineTo(new Point(left + w - 0.5, fold + 0.5), true, true);
				c.LineTo(new Point(left + w - 0.5, px - 0.5), true, true);
				c.LineTo(new Point(left + 0.5, px - 0.5), true, true);
			}
			using (StreamGeometryContext c = corner.Open())
			{
				c.BeginFigure(new Point(left + w - fold - 0.5, 0.5), true, true);
				c.LineTo(new Point(left + w - fold - 0.5, fold + 0.5), true, true);
				c.LineTo(new Point(left + w - 0.5, fold + 0.5), true, true);
			}
			dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0xF8, 0xF8, 0xF8)), new Pen(new SolidColorBrush(Color.FromRgb(0xB4, 0xB4, 0xB4)), 1.0), sheet);
			dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0xDF, 0xDF, 0xDF)), new Pen(new SolidColorBrush(Color.FromRgb(0xB4, 0xB4, 0xB4)), 1.0), corner);
			string word = ext.TrimStart('.').ToUpperInvariant();
			if (px >= 32 && word.Length is > 0 and <= 5)
			{
				double size = Math.Max(7.0, px * (word.Length <= 3 ? 0.2 : 0.16));
				FormattedText t = new FormattedText(word, global::System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size, new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x8A)), 1.0);
				dc.DrawText(t, new Point(Math.Round((px - t.Width) / 2.0), Math.Round(px * 0.6)));
			}
		}
		RenderTargetBitmap r = new RenderTargetBitmap(px, px, 96.0, 96.0, PixelFormats.Pbgra32);
		r.Render(v);
		r.Freeze();
		return r;
	}

	[DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
	private static extern int AssocQueryStringW(uint flags, int what, string of, string? verb, StringBuilder answer, ref uint length);

	[DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
	private static extern int SHLoadIndirectString(string of, StringBuilder answer, uint length, nint zero);
}
