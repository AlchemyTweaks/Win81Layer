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

	internal static FileManner Manner(string place, StyleKind kind)
	{
		if (Get("view:" + place) is string own && FileManner.Of(own) is FileManner m)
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
		if (FileKnown.Of(place)?.Role == "downloads")
		{
			return new FileManner(FileView.Details, 64, FileSort.Changed, true, FileGroup.Changed);
		}
		if (Get("view") is string all && FileManner.Of(all) is FileManner usual)
		{
			return usual;
		}
		for (string? p = place; p != null; p = FilePlace.Above(p))
		{
			if (FileKnown.Of(p)?.Role is "pictures" or "videos")
			{
				return new FileManner(FileView.Icons, 96, FileSort.Name, false, FileGroup.None);
			}
		}
		return new FileManner(kind == StyleKind.Mac ? FileView.Icons : FileView.Details, 64, FileSort.Name, false, FileGroup.None);
	}

	internal static void Manner(string place, FileManner m) => Set("view:" + place, m.Text);

	private static bool OfFolder(string key) => key.StartsWith("view:", StringComparison.OrdinalIgnoreCase);

	// How many folders are shown in a manner of their own.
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
		lock (typeof(FilesKept))
		{
			foreach (string k in All.Keys.Where(k => k.StartsWith("view:", StringComparison.OrdinalIgnoreCase) && !k.Contains("::", StringComparison.Ordinal)).ToArray())
			{
				All.Remove(k);
			}
		}
		Set("view", m.Text);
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
		List<FileEntry> all = new List<FileEntry>();
		long count = 0;
		List<string> walk = new List<string>();
		foreach (string root in roots)
		{
			FileNames.Found? found = Listed(root, text, stop);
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
				if (FileReader.One(h.Path, hideEnds) is FileEntry e && (hidden || !e.Hidden))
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
		more(all, Math.Max(count, all.Count), walk.Count == 0);
		if (walk.Count > 0)
		{
			Walk(walk, text, hidden, hideEnds, all, stop, more);
		}
	}

	private static FileNames.Found? Listed(string root, string text, CancellationToken stop)
	{
		if (Folder(root) is not (char letter, uint rec) || NamesFile.Latest(FileNames.Folder, letter) == null)
		{
			return null;
		}
		FileNames names;
		lock (Gate)
		{
			names = _names ??= new FileNames();
		}
		return names.Open(new[] { letter }).Length > 0 ? null : names.Find(text, null, 400, stop, (letter, rec));
	}

	private static void Walk(List<string> roots, string text, bool hidden, bool hideEnds, List<FileEntry> all, CancellationToken stop, Action<List<FileEntry>, long, bool> more)
	{
		string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(NameQuery.Fold).ToArray();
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
					if (Array.TrueForAll(words, w => w.StartsWith("*.", StringComparison.Ordinal) ? name.EndsWith(w.AsSpan(1), StringComparison.Ordinal) : name.Contains(w, StringComparison.Ordinal)))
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
