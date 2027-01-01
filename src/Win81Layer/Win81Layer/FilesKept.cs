#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace Win81Layer;

// How a folder is shown.
internal sealed record FileManner(FileView View, int Icon, FileSort Sort, bool Down, FileGroup Group)
{
	internal string Text => string.Join('|', (int)View, Icon, (int)Sort, Down ? 1 : 0, (int)Group);

	internal static FileManner? Of(string s)
	{
		string[] p = s.Split('|');
		return p.Length == 5 && p.All(x => int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out _)) && int.Parse(p[0]) is >= 0 and <= 3 and int v && int.Parse(p[2]) is >= 0 and <= 5 and int o && int.Parse(p[4]) is >= 0 and <= 2 and int g
			? new FileManner((FileView)v, Math.Clamp(int.Parse(p[1]), 32, 256), (FileSort)o, p[3] == "1", (FileGroup)g) : null;
	}
}

// What the windows of files remember: the folders at the side, how each folder is shown, sizes. A small file of its own, written
// a moment after something changed.
internal static class FilesKept
{
	private static Dictionary<string, string>? _all;

	private static Timer? _later;

	internal static bool Qa;   // the tests begin with nothing and write nothing

	private static string At => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "files.txt");

	private static Dictionary<string, string> All
	{
		get
		{
			if (_all == null)
			{
				Dictionary<string, string> all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
				try
				{
					if (!Qa && File.Exists(At))
					{
						foreach (string line in File.ReadAllLines(At))
						{
							int tab = line.IndexOf('\t');
							if (tab > 0)
							{
								all[line.Substring(0, tab)] = line.Substring(tab + 1);
							}
						}
					}
				}
				catch (Exception ex)
				{
					Logger.Log("Files: what was kept: " + ex.Message);
				}
				_all = all;
			}
			return _all;
		}
	}

	internal static string? Get(string name)
	{
		lock (typeof(FilesKept))
		{
			return All.GetValueOrDefault(name);
		}
	}

	internal static void Set(string name, string? value)
	{
		lock (typeof(FilesKept))
		{
			if (value == null ? !All.Remove(name) : All.TryGetValue(name, out string? old) && old == value)
			{
				return;
			}
			if (value != null)
			{
				All[name] = value.Replace('\n', ' ').Replace('\r', ' ');
			}
			if (Qa || SettingsStore.ReadOnlyDiagnostics)
			{
				return;
			}
			_later ??= new Timer(delegate { Write(); });
			_later.Change(700, Timeout.Infinite);
		}
	}

	internal static void Write()
	{
		string text;
		lock (typeof(FilesKept))
		{
			text = string.Join("\r\n", All.Select(p => p.Key + "\t" + p.Value));
		}
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(At)!);
			string part = At + ".part";
			File.WriteAllText(part, text, new UTF8Encoding(false));
			File.Move(part, At, overwrite: true);
		}
		catch (Exception ex)
		{
			Logger.Log("Files: keeping: " + ex.Message);
		}
	}

	// ----- the folders at the side

	internal static List<string> Favourites()
	{
		string? kept = Get("side");
		if (kept != null)
		{
			return kept.Split('|', StringSplitOptions.RemoveEmptyEntries).ToList();
		}
		// at first: one's own folders, and what is pinned in Windows
		List<string> first = FileKnown.All.Where(k => k.Role is "desktop" or "documents" or "downloads" or "pictures").Select(k => k.Path).ToList();
		foreach (string p in Qa ? new List<string>() : QuickAccess.Pinned())
		{
			if (!first.Contains(p, StringComparer.OrdinalIgnoreCase) && first.Count < 24)
			{
				first.Add(p);
			}
		}
		return first;
	}

	internal static void Favourites(IEnumerable<string> places) => Set("side", string.Join('|', places.Distinct(StringComparer.OrdinalIgnoreCase)));

	// ----- how a folder is shown

	// Every folder shows in the view that was chosen last, whichever it was chosen in; or each keeps its own ("each"). This PC and
	// the bin are no folders and always have their own. The order stays with the folder: names here, the newest first there.
	internal static bool Each => Get("each") == "1";

	private static FileManner Usual(StyleKind kind) => Get("view") is string all && FileManner.Of(all) is FileManner m ? m : new FileManner(kind == StyleKind.Mac ? FileView.Icons : FileView.Details, 64, FileSort.Name, false, FileGroup.None);

	internal static FileManner Manner(string place, StyleKind kind)
	{
		if ((Each || FilePlace.IsMade(place)) && Get("view:" + place) is string own && FileManner.Of(own) is FileManner m)
		{
			return m;
		}
		if (place == FilePlace.Computer)
		{
			return new FileManner(FileView.Tiles, 64, FileSort.Name, false, FileGroup.None);
		}
		if (place == FilePlace.Bin)
		{
			return new FileManner(FileView.Details, 64, FileSort.Changed, true, FileGroup.None);
		}
		bool downloads = FileKnown.Of(place)?.Role == "downloads";
		if (!Each)
		{
			FileManner one = Usual(kind);
			if (Get("order:" + place) is string order && FileManner.Of(order) is FileManner o)
			{
				return one with { Sort = o.Sort, Down = o.Down, Group = o.Group };
			}
			return downloads && Get("order") != "1" ? one with { Sort = FileSort.Changed, Down = true, Group = FileGroup.Changed } : one;
		}
		if (downloads)
		{
			return new FileManner(FileView.Details, 64, FileSort.Changed, true, FileGroup.Changed);
		}
		if (Get("view") == null)
		{
			for (string? p = place; p != null; p = FilePlace.Above(p))
			{
				if (FileKnown.Of(p)?.Role is "pictures" or "videos")
				{
					return new FileManner(FileView.Icons, 96, FileSort.Name, false, FileGroup.None);
				}
			}
		}
		return Usual(kind);
	}

	internal static void Manner(string place, FileManner m, StyleKind kind)
	{
		if (Each || FilePlace.IsMade(place))
		{
			Set("view:" + place, m.Text);
			return;
		}
		FileManner was = Manner(place, kind);
		if ((m.View, m.Icon) != (was.View, was.Icon))
		{
			Set("view", (Usual(kind) with { View = m.View, Icon = m.Icon }).Text);
		}
		if ((m.Sort, m.Down, m.Group) != (was.Sort, was.Down, was.Group))
		{
			Set("order:" + place, m.Text);
		}
	}

	// One view for all from now on, the one shown now; or each folder its own, and this one keeps what it has.
	internal static void Together(bool all, string place, FileManner now, StyleKind kind)
	{
		Set("each", all ? null : "1");
		if (!FilePlace.IsMade(place))
		{
			Manner(place, now, kind);
		}
	}

	internal static bool OwnOrder(string place, StyleKind kind)
	{
		(FileManner here, FileManner all) = (Manner(place, kind), Usual(kind));
		return (here.Sort, here.Down, here.Group) != (all.Sort, all.Down, all.Group);
	}

	// The order of this folder for all of them.
	internal static void OrderAll(FileManner m, StyleKind kind)
	{
		Drop(k => k.StartsWith("order:", StringComparison.OrdinalIgnoreCase));
		Set("view", (Usual(kind) with { Sort = m.Sort, Down = m.Down, Group = m.Group }).Text);
		Set("order", "1");
	}

	private static void Drop(Func<string, bool> which)
	{
		lock (typeof(FilesKept))
		{
			foreach (string k in All.Keys.Where(which).ToArray())
			{
				All.Remove(k);
			}
		}
	}

	private static bool OfFolder(string key) => key.StartsWith(Each ? "view:" : "order:", StringComparison.OrdinalIgnoreCase);

	// How many folders have a view, or an order, of their own.
	internal static int Folders
	{
		get
		{
			lock (typeof(FilesKept))
			{
				return All.Keys.Count(OfFolder);
			}
		}
	}

	internal static void Forget()
	{
		string[] all;
		lock (typeof(FilesKept))
		{
			all = All.Keys.Where(OfFolder).ToArray();
		}
		foreach (string k in all)
		{
			Set(k, null);
		}
	}

	// This manner for every folder that has none by its kind.
	internal static void Everywhere(FileManner m)
	{
		Drop(k => k.StartsWith("view:", StringComparison.OrdinalIgnoreCase) && !k.Contains("::", StringComparison.Ordinal));
		Set("view", m.Text);
	}
}

// What is asked for in the search of a window of files: words, and beside them "kind:pictures", "size:>10mb", "date:week", the
// way Windows' File Explorer takes them too.
internal sealed class FileWish
{
	internal static readonly (string Word, string Name, string[]? Ends)[] Kinds =
	{
		("folders", "Folders", null),
		("pictures", "Pictures", new[] { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp", ".heic", ".avif", ".tif", ".tiff", ".svg", ".psd", ".cr2", ".nef", ".arw", ".dng" }),
		("videos", "Videos", new[] { ".mp4", ".mov", ".mkv", ".avi", ".webm", ".wmv", ".m4v", ".mts" }),
		("music", "Music", new[] { ".mp3", ".flac", ".wav", ".m4a", ".aac", ".ogg", ".opus", ".wma" }),
		("documents", "Documents", new[] { ".pdf", ".docx", ".doc", ".xlsx", ".xls", ".csv", ".pptx", ".ppt", ".txt", ".md", ".rtf", ".odt", ".ods" }),
		("programs", "Programs", new[] { ".exe", ".msi", ".bat", ".cmd", ".ps1" }),
		("archives", "Archives", new[] { ".zip", ".7z", ".rar", ".iso", ".gz", ".tar" })
	};

	internal static readonly (string Word, string Name)[] Sizes = { (">1gb", "More than 1 GB"), (">100mb", "More than 100 MB"), (">10mb", "More than 10 MB"), ("<1mb", "Less than 1 MB"), ("0", "Empty") };

	internal static readonly (string Word, string Name)[] Dates = { ("today", "Today"), ("yesterday", "Since yesterday"), ("week", "The last 7 days"), ("month", "The last 30 days"), ("year", "The last 12 months") };

	internal string Text = "";

	internal bool? Folders;

	internal string[]? Ends;

	private long _least = -1L, _most = long.MaxValue;

	private DateTime _since = DateTime.MinValue;

	internal bool Looks => _least >= 0L || _most < long.MaxValue || _since > DateTime.MinValue;   // more than the name has to be looked at

	internal bool Nothing => Text.Length == 0 && Folders == null && !Looks;

	internal static FileWish Of(string text)
	{
		FileWish w = new FileWish();
		List<string> words = new List<string>();
		foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
		{
			int at = word.IndexOf(':');
			string value = at < 0 ? "" : word.Substring(at + 1).ToLowerInvariant();
			switch (at < 0 ? "" : word.Substring(0, at).ToLowerInvariant())
			{
			case "kind" or "type":
				if (value.Length > 1 && Array.Find(Kinds, k => k.Word.StartsWith(value, StringComparison.Ordinal) || k.Word.TrimEnd('s') == value) is { Word: not null } kind)
				{
					(w.Folders, w.Ends) = (kind.Ends == null, kind.Ends);
				}
				break;
			case "size":
				w.Size(value);
				break;
			case "date" or "modified" or "datemodified":
				w._since = value switch { "today" => DateTime.Today, "yesterday" => DateTime.Today.AddDays(-1.0), "week" or "thisweek" => DateTime.Now.AddDays(-7.0), "month" or "thismonth" => DateTime.Now.AddDays(-30.0), "year" or "thisyear" => DateTime.Now.AddYears(-1),
					_ => DateTime.TryParse(value.TrimStart('>', '='), out DateTime d) ? d : w._since };
				break;
			default:
				words.Add(word);
				break;
			}
		}
		w.Text = string.Join(' ', words);
		return w;
	}

	private void Size(string s)
	{
		string number = s.TrimStart('<', '>', '=');
		int letters = number.Length;
		while (letters > 0 && !char.IsAsciiDigit(number[letters - 1]))
		{
			letters--;
		}
		if (!double.TryParse(number.AsSpan(0, letters), NumberStyles.Float, CultureInfo.InvariantCulture, out double n))
		{
			return;
		}
		long bytes = (long)(n * number.Substring(letters) switch { "k" or "kb" => 1024.0, "m" or "mb" => 1048576.0, "g" or "gb" => 1073741824.0, _ => 1.0 });
		if (s.StartsWith('<'))
		{
			_most = bytes - 1L;
			_least = Math.Max(_least, 0L);
		}
		else if (s.StartsWith('>'))
		{
			_least = bytes;
		}
		else
		{
			(_least, _most) = (bytes, bytes);
		}
	}

	internal bool Is(FileEntry e) => Is(e.Name, e.Folder, e.Size, e.Changed);

	// Everything but the words.
	internal bool Is(string name, bool folder, long size, DateTime changed)
	{
		return (Folders is not bool f || f == folder) && (Ends == null || Array.Exists(Ends, e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
			&& (_least < 0L || (!folder && size >= _least)) && (folder ? _most == long.MaxValue : size <= _most) && changed >= _since;
	}
}

// Finds names in a folder and in all below it: at once from the lists of file names when there are any for that drive, else by
// going through the folders, and then what is found shows as it comes.
internal static class FilesSearch
{
	private static FileNames? _names;

	private static readonly object Gate = new object();

	internal static void Close()
	{
		lock (Gate)
		{
			_names?.Dispose();
			_names = null;
		}
	}

	internal const int Most = 1500;

	internal static void Run(string place, string text, bool hidden, bool hideEnds, CancellationToken stop, Action<List<FileEntry>, long, bool> more)
	{
		string[] roots = place == FilePlace.Computer ? FileDrives.Read().Where(d => d.Type == DriveType.Fixed).Select(d => d.Path).ToArray() : new[] { place };
		FileWish wish = FileWish.Of(text);
		if (wish.Nothing)
		{
			more(new List<FileEntry>(), 0, true);
			return;
		}
		List<FileEntry> all = new List<FileEntry>();
		long count = 0;
		List<string> walk = new List<string>();
		foreach (string root in roots)
		{
			FileNames.Found? found = Listed(root, wish, stop);
			if (stop.IsCancellationRequested)
			{
				return;
			}
			if (found == null)
			{
				walk.Add(root);
				continue;
			}
			count += found.Count;
			foreach (FileNames.Hit h in found.Hits)
			{
				if (stop.IsCancellationRequested)
				{
					return;
				}
				if (FileReader.One(h.Path, hideEnds) is FileEntry e && (hidden || !e.Hidden) && wish.Is(e))
				{
					e.At = h.Path;
					all.Add(e);
				}
				else
				{
					count--;
				}
			}
			if (stop.IsCancellationRequested)
			{
				return;
			}
		}
		if (all.Count > 0 || walk.Count == 0)   // (nothing yet is no answer)
		{
			more(all, wish.Looks ? all.Count : Math.Max(count, all.Count), walk.Count == 0);
		}
		if (walk.Count > 0)
		{
			Walk(walk, wish, hidden, hideEnds, all, stop, more);
		}
	}

	private static FileNames.Found? Listed(string root, FileWish wish, CancellationToken stop)
	{
		if ((wish.Text.Length < 2 && wish.Ends == null) || Folder(root) is not (char letter, uint rec) || NamesFile.Latest(FileNames.Folder, letter) == null)
		{
			return null;
		}
		FileNames names;
		lock (Gate)
		{
			names = _names ??= new FileNames();
		}
		if (names.Open(new[] { letter }).Length > 0)
		{
			return null;
		}
		int most = wish.Looks ? 4000 : 400;
		if (wish.Ends == null)
		{
			return names.Find(wish.Text, wish.Folders, most, stop, (letter, rec));
		}
		// a kind of file: each of its endings, one after the other
		List<FileNames.Hit> hits = new List<FileNames.Hit>();
		long count = 0;
		double ms = 0.0;
		foreach (string end in wish.Ends)
		{
			if (names.Find((wish.Text + " *" + end).Trim(), false, most, stop, (letter, rec)) is not FileNames.Found f)
			{
				return null;
			}
			hits.AddRange(f.Hits);
			(count, ms) = (count + f.Count, ms + f.Ms);
		}
		return new FileNames.Found(hits, count, ms);
	}

	private static void Walk(List<string> roots, FileWish wish, bool hidden, bool hideEnds, List<FileEntry> all, CancellationToken stop, Action<List<FileEntry>, long, bool> more)
	{
		string[] words = wish.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(NameQuery.Fold).ToArray();
		long said = Environment.TickCount64;
		int had = all.Count;
		Queue<string> dirs = new Queue<string>(roots);
		EnumerationOptions o = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = hidden ? 0 : FileAttributes.Hidden };
		while (dirs.Count > 0 && all.Count < Most)
		{
			string dir = dirs.Dequeue();
			if (stop.IsCancellationRequested)
			{
				return;
			}
			try
			{
				foreach (FileSystemInfo i in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", o))
				{
					bool folder = (i.Attributes & FileAttributes.Directory) != 0;
					if (folder && (i.Attributes & FileAttributes.ReparsePoint) == 0)
					{
						dirs.Enqueue(i.FullName);
					}
					string name = NameQuery.Fold(i.Name);
					if (wish.Is(i.Name, folder, (i as FileInfo)?.Length ?? 0L, i.LastWriteTime) && Array.TrueForAll(words, w => w.StartsWith("*.", StringComparison.Ordinal) ? name.EndsWith(w.AsSpan(1), StringComparison.Ordinal) : name.Contains(w, StringComparison.Ordinal)))
					{
						all.Add(new FileEntry { In = dir, Name = i.Name, At = i.FullName, Shown = FileReader.ShownName(i.Name, folder, hideEnds), Is = i.Attributes, Size = i is FileInfo f ? f.Length : 0L, Changed = i.LastWriteTime, Made = i.CreationTime });
					}
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
			}
			if (all.Count > had && Environment.TickCount64 - said > 250L)
			{
				said = Environment.TickCount64;
				had = all.Count;
				more(new List<FileEntry>(all), all.Count, false);
			}
		}
		if (!stop.IsCancellationRequested)
		{
			more(all, all.Count, true);
		}
	}

	// The number a folder has on its drive.
	private static (char, uint)? Folder(string path)
	{
		if (path.Length < 3 || path[1] != ':')
		{
			return null;
		}
		using SafeFileHandle h = CreateFileW(path, 0u, 7u, 0, 3u, 0x02000000u, 0);
		return h.IsInvalid || !GetFileInformationByHandle(h, out Facts f) ? null : (char.ToUpperInvariant(path[0]), f.Low);
	}

	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	private struct Facts
	{
		public uint Attributes;
		public long Made, Read, Written;
		public uint Volume, SizeHigh, SizeLow, Links, High, Low;
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint how, uint flags, nint like);
	[DllImport("kernel32.dll")] private static extern bool GetFileInformationByHandle(SafeFileHandle h, out Facts f);
}
