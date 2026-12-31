#nullable enable

using System;
using System.Collections.Generic;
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

// The icons and small pictures of a window of files. What is asked for last is what is seen now, so it is made first; each kind
// of file has its icon once; and of the pictures of single files only as many are kept as fit in a few megabytes. Everything goes
// when the window closes.
internal sealed class FilePictures
{
	private static readonly HashSet<string> Own = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".exe", ".lnk", ".ico", ".url", ".appref-ms", ".msc", ".scr", ".cpl", ".cur", ".ani" };

	private static readonly HashSet<string> Pictured = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".jfif", ".png", ".webp", ".gif", ".bmp", ".tif", ".tiff", ".heic", ".avif", ".dng", ".cr2", ".nef", ".arw", ".mp4", ".m4v", ".mov", ".mkv", ".avi", ".wmv", ".webm", ".mts", ".psd", ".pdf", ".svg", ".mp3", ".m4a", ".flac" };

	private const FileAttributes Away = (FileAttributes)0x441000;   // in the cloud only: looking into it would bring it down

	private const long Room = 40L * 1024L * 1024L;

	private readonly Dispatcher _ui;

	private readonly Action _came;

	private readonly Dictionary<string, ImageSource?> _kinds = new Dictionary<string, ImageSource?>(StringComparer.OrdinalIgnoreCase);

	private readonly LinkedList<(FileEntry E, long Bytes)> _own = new LinkedList<(FileEntry, long)>();

	private readonly LinkedList<(FileEntry E, int Px, string Key)>[] _asked = { new(), new() };   // quick ones; those that have to be made

	private readonly bool[] _busy = new bool[2];

	private long _bytes;

	private bool _gone, _told;

	private readonly string? _set;

	internal FilePictures(Dispatcher ui, Action came)
	{
		(_ui, _came) = (ui, came);
		_set = IconSets.Active(SettingsStore.FastSnapshot);
	}

	internal void Close()
	{
		_gone = true;
		lock (_asked)
		{
			_asked[0].Clear();
			_asked[1].Clear();
		}
		_kinds.Clear();
		_own.Clear();
	}

	internal static bool HasPicture(FileEntry e) => !e.Folder && Pictured.Contains(e.Ext);

	// What can be drawn of it now; what is missing comes later and Came is called.
	internal ImageSource? Of(FileEntry e, int px)
	{
		string kind = KindOf(e, px);
		if (e.PictureFor != px)
		{
			bool own = kind.Length == 0 || Own.Contains(e.Ext) || Pictured.Contains(e.Ext) || MayHaveOwn(e);
			if (!own && _kinds.TryGetValue(kind, out ImageSource? known))
			{
				(e.Picture, e.PictureFor) = (known, px);
				return known;
			}
			e.PictureFor = px;
			Ask(0, e, px, kind);
		}
		return e.Picture ?? (kind.Length > 0 && _kinds.TryGetValue(kind, out ImageSource? plain) ? plain : null);
	}

	private static bool MayHaveOwn(FileEntry e) => e.Folder && e.Role == null && (e.Is & (FileAttributes.ReadOnly | FileAttributes.System)) != 0;

	private static string KindOf(FileEntry e, int px) => (e.Role != null ? "<" + e.Role + ">" : e.Folder ? "<folder>" : e.Ext.Length == 0 ? "<file>" : e.Ext) + "|" + px;

	private void Ask(int line, FileEntry e, int px, string kind)
	{
		lock (_asked)
		{
			_asked[line].AddLast((e, px, kind));
			if (_asked[line].Count > 700)
			{
				_asked[line].First!.Value.E.PictureFor = 0;   // passed by long ago; asked for again when it is seen again
				_asked[line].RemoveFirst();
			}
			if (_busy[line])
			{
				return;
			}
			_busy[line] = true;
		}
		// (thumbnails are the shell's work, which wants a thread of its kind)
		Thread t = new Thread(() => Work(line)) { IsBackground = true, Name = "File pictures", Priority = ThreadPriority.BelowNormal };
		t.SetApartmentState(ApartmentState.STA);
		t.Start();
	}

	private void Work(int line)
	{
		while (true)
		{
			(FileEntry E, int Px, string Kind) a;
			lock (_asked)
			{
				if (_gone || _asked[line].Count == 0)
				{
					_busy[line] = false;
					return;
				}
				a = _asked[line].Last!.Value;
				_asked[line].RemoveLast();
			}
			ImageSource? own = null, kind = null;
			bool thumb = false, haveKind;
			lock (_kinds)
			{
				haveKind = _kinds.TryGetValue(a.Kind, out kind);
			}
			try
			{
				string path = a.E.Path;
				if (line == 1)
				{
					own = AppInventory.KeptThumbnail(path, a.Px, make: true);
					thumb = own != null;
				}
				else if (!a.E.Folder && Pictured.Contains(a.E.Ext))
				{
					own = AppInventory.KeptThumbnail(path, a.Px);
					thumb = own != null;
					// (what is kept can be far smaller than what is asked for: it is shown until the right one is made)
					if ((own is not BitmapSource kept || Math.Max(kept.PixelWidth, kept.PixelHeight) < a.Px) && (a.E.Is & Away) == 0)
					{
						Ask(1, a.E, a.Px, a.Kind);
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
				if (own == null && !haveKind)
				{
					kind = KindPicture(a.E, a.Px);
					haveKind = true;
				}
				own = own == null ? null : Fit(own, a.Px, thumb);
			}
			catch (Exception ex)
			{
				Logger.Log("Files: a picture: " + ex.Message);
			}
			if (own == null && line == 1)
			{
				continue;
			}
			bool made = haveKind && kind != null;
			_ui.BeginInvoke(DispatcherPriority.Render, (Action)(() => Put(a.E, a.Px, a.Kind, own, thumb, made ? kind : null)));
		}
	}

	private void Put(FileEntry e, int px, string kind, ImageSource? own, bool thumb, ImageSource? plain)
	{
		if (_gone)
		{
			return;
		}
		if (plain != null)
		{
			lock (_kinds)
			{
				_kinds[kind] = plain;
			}
		}
		if (e.PictureFor == px)
		{
			e.Picture = own ?? plain ?? e.Picture;
			e.Thumb = own != null && thumb;
			if (own is BitmapSource b)
			{
				long bytes = (long)b.PixelWidth * b.PixelHeight * 4L;
				_own.AddLast((e, bytes));
				_bytes += bytes;
				while (_bytes > Room && _own.First is { } old && !ReferenceEquals(old.Value.E, e))
				{
					_bytes -= old.Value.Bytes;
					(old.Value.E.Picture, old.Value.E.PictureFor, old.Value.E.Thumb) = (null, 0, false);
					_own.RemoveFirst();
				}
			}
		}
		if (!_told)
		{
			_told = true;
			_ui.BeginInvoke(DispatcherPriority.Render, (Action)(() => { _told = false; if (!_gone) { _came(); } }));
		}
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
