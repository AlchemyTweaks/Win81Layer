#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Media;
using Microsoft.Win32;

namespace Win81Layer;

// One thing in a list of files.
internal sealed class FileEntry
{
	internal string In = "";       // the folder it is in, without a last backslash (a drive keeps it: "C:\")

	internal string Name = "";     // on the disk

	internal string Shown = "";    // on the screen

	internal FileAttributes Is;

	internal long Size;

	internal DateTime Changed, Made;

	internal string? At;           // its path, when that is not In + Name (drives, the Recycle Bin)

	internal string? Note;         // a second line: how full a drive is

	internal double Full = -1.0;   // of a drive, 0 to 1

	internal string? Role;         // the picture it has in a set of icons, when it is not a plain folder

	internal string? Was;          // the Recycle Bin: where it came from

	internal ImageSource? Picture;

	internal int PictureFor;       // the size that was asked for; 0: none yet

	internal bool Thumb;           // the picture shows what is in the file: it is drawn with an edge

	internal bool Waits;           // its picture is being made and there is nothing to show until then

	internal int Asked;            // its picture is on its way: 1 for later, 2 it is on the screen without it

	internal volatile bool Passed; // nobody shows it any more: no picture is made for it

	internal bool Folder => (Is & FileAttributes.Directory) != 0;

	internal bool Hidden => (Is & FileAttributes.Hidden) != 0;

	internal bool Drive => Full >= 0.0 || (At is { Length: 3 } && At[1] == ':');

	internal string Path => At ?? (In.EndsWith('\\') ? In + Name : In + "\\" + Name);

	internal string Ext => Folder ? "" : System.IO.Path.GetExtension(Name);

	internal string Kind => Drive ? "Drive" : Folder ? "Folder" : FileKinds.Of(Ext);
}

internal enum FileSort { Name, Changed, Kind, Size, Made, Where }

internal enum FileGroup { None, Changed, Kind }

// What Windows calls the kinds of files, read once per ending.
internal static class FileKinds
{
	private static readonly ConcurrentDictionary<string, string> Known = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	internal static string Of(string ext) => ext.Length == 0 ? "File" : Known.GetOrAdd(ext, static e =>
	{
		char[] name = new char[260];
		uint length = 260u;
		if (AssocQueryStringW(0x40u, 3, e, null, name, ref length) == 0 && length > 1u)   // ASSOCSTR_FRIENDLYDOCNAME, never one made up
		{
			return new string(name, 0, (int)length - 1);
		}
		return e.TrimStart('.').ToUpperInvariant() + " file";
	});

	// The file an icon of this kind is in, and its number there.
	internal static (string File, int Index)? Icon(string ext)
	{
		char[] at = new char[1040];
		uint length = 1040u;
		if (ext.Length == 0 || AssocQueryStringW(0u, 15, ext, null, at, ref length) != 0 || length < 4u)   // ASSOCSTR_DEFAULTICON
		{
			return null;
		}
		string s = Environment.ExpandEnvironmentVariables(new string(at, 0, (int)length - 1)).Trim();
		int comma = s.LastIndexOf(',');
		int index = 0;
		if (comma > 1 && int.TryParse(s.AsSpan(comma + 1), NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite, CultureInfo.InvariantCulture, out index))
		{
			s = s.Substring(0, comma);
		}
		s = s.Trim().Trim('"');
		if (s.Length < 4 || s[0] == '@' || s[0] == '%')
		{
			return null;
		}
		if (!Path.IsPathRooted(s))
		{
			s = Path.Combine(Environment.SystemDirectory, s);
		}
		return File.Exists(s) ? (s, index) : null;
	}

	[DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
	private static extern int AssocQueryStringW(uint flags, int what, string of, string? verb, [Out] char[] answer, ref uint length);
}

// The places that are no folders of the disk.
internal static class FilePlace
{
	internal const string Computer = "::computer", Bin = "::bin";

	internal static bool IsMade(string place) => place.StartsWith("::", StringComparison.Ordinal);

	internal static string NameOf(string place)
	{
		if (place == Computer)
		{
			return FilesLook.Now is StyleKind.Mac or StyleKind.Windows7 ? "Computer" : "This PC";
		}
		if (place == Bin)
		{
			return FilesLook.Now == StyleKind.Mac ? "Bin" : "Recycle Bin";
		}
		string cut = place.TrimEnd('\\');
		if (cut.Length == 2 && cut[1] == ':')
		{
			return FileDrives.NameOf(cut + "\\");
		}
		string name = Path.GetFileName(cut);
		return name.Length > 0 ? name : cut;
	}

	// The one above it; null at the top.
	internal static string? Above(string place)
	{
		if (IsMade(place))
		{
			return null;
		}
		string cut = place.TrimEnd('\\');
		if (cut.Length == 2 && cut[1] == ':')
		{
			return Computer;
		}
		string? above = Path.GetDirectoryName(cut);
		if (string.IsNullOrEmpty(above) || (above.StartsWith(@"\\", StringComparison.Ordinal) && above.IndexOf('\\', 2) < 0))
		{
			return Computer;
		}
		return above;
	}

	// The way to it from the top, itself last.
	internal static List<string> Way(string place)
	{
		List<string> way = new List<string>();
		for (string? p = place; p != null && way.Count < 64; p = Above(p))
		{
			way.Add(p);
		}
		way.Reverse();
		return way;
	}

	// What the user typed or a program asked for, as a place; null when there is no such folder. A file answers with its folder.
	internal static string? Of(string? text, out string? pick)
	{
		pick = null;
		if (string.IsNullOrWhiteSpace(text))
		{
			return Computer;
		}
		string t = PickWish.Expanded(text.Trim().Trim('"'));
		if (t is Computer or Bin)
		{
			return t;
		}
		if (t.Equals("This PC", StringComparison.OrdinalIgnoreCase) || t.Equals("Computer", StringComparison.OrdinalIgnoreCase) || t.EndsWith("MyComputerFolder", StringComparison.OrdinalIgnoreCase) || t.EndsWith("{20D04FE0-3AEA-1069-A2D8-08002B30309D}", StringComparison.OrdinalIgnoreCase))
		{
			return Computer;
		}
		if (t.Equals("Recycle Bin", StringComparison.OrdinalIgnoreCase) || t.EndsWith("RecycleBinFolder", StringComparison.OrdinalIgnoreCase) || t.EndsWith("{645FF040-5081-101B-9F08-00AA002F954E}", StringComparison.OrdinalIgnoreCase))
		{
			return Bin;
		}
		if (t.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
		{
			t = FileKnown.Shell(t.Substring(6)) ?? t;
		}
		if (t.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(t, UriKind.Absolute, out Uri? u))
		{
			t = u.LocalPath;
		}
		if (t.Length == 2 && t[1] == ':')
		{
			t += "\\";
		}
		if (!Path.IsPathRooted(t))
		{
			return null;
		}
		try
		{
			t = Path.GetFullPath(t);
			if (Directory.Exists(t))
			{
				return t.Length > 3 ? t.TrimEnd('\\') : t;
			}
			if (File.Exists(t))
			{
				pick = t;
				return Path.GetDirectoryName(t);
			}
		}
		catch
		{
		}
		return null;
	}
}

// The user's own folders.
internal static class FileKnown
{
	// (role: their picture in a set of icons and in Windows' own; asset: their name in the launcher's pictures)
	internal sealed record Known(string Name, string Role, string Path, char Sign);

	private static Known[]? _all;

	internal static Known[] All => _all ??= Make();

	private static Known[] Make()
	{
		static string P(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
		string downloads = Shell("Downloads") ?? Path.Combine(P(Environment.SpecialFolder.UserProfile), "Downloads");
		return new[]
		{
			new Known("Desktop", "desktop", P(Environment.SpecialFolder.DesktopDirectory), '\uE8FC'),
			new Known("Documents", "documents", P(Environment.SpecialFolder.MyDocuments), '\uE8A5'),
			new Known("Downloads", "downloads", downloads, '\uE896'),
			new Known("Pictures", "pictures", P(Environment.SpecialFolder.MyPictures), '\uE91B'),
			new Known("Music", "music", P(Environment.SpecialFolder.MyMusic), '\uE8D6'),
			new Known("Videos", "videos", P(Environment.SpecialFolder.MyVideos), '\uE714')
		}.Where(k => k.Path.Length > 0).ToArray();
	}

	private static HashSet<string>? _fixed;

	internal static string? QaStays;   // a folder of the tests that counts as one of them

	// Folders Windows, or every program, looks for where they are: they are not deleted, cut, moved or renamed from here. (Windows'
	// own File Explorer moves one's own folders properly, under their Properties.) The name of the first of them, or null.
	internal static string? Stays(IEnumerable<string> paths)
	{
		HashSet<string> all = _fixed ??= new HashSet<string>(All.Select(k => k.Path).Concat(new[]
		{
			Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.Windows, Environment.SpecialFolder.System, Environment.SpecialFolder.SystemX86, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
			Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.CommonStartMenu
		}.Select(Environment.GetFolderPath)).Append(Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) ?? "").Append(Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)) ?? "").Where(p => p.Length > 0).Select(p => p.TrimEnd('\\')), StringComparer.OrdinalIgnoreCase);
		foreach (string p in paths)
		{
			string at = p.TrimEnd('\\');
			if (at.Length < 3 || all.Contains(at) || (QaStays != null && at.Equals(QaStays, StringComparison.OrdinalIgnoreCase)))
			{
				return at.Length < 3 ? "The drive " + at : "\u201C" + Path.GetFileName(at) + "\u201D";
			}
		}
		return null;
	}

	internal static Known? Of(string path) => Array.Find(All, k => string.Equals(k.Path, path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));

	internal static string? Shell(string name)
	{
		Guid id = name.ToLowerInvariant() switch
		{
			"downloads" => new Guid("374DE290-123F-4565-9164-39C4925E467B"),
			"desktop" => new Guid("B4BFCC3A-DB2C-424C-B029-7FE99A87C641"),
			"personal" => new Guid("FDD39AD0-238F-46AF-ADB4-6C85480369C7"),
			"my pictures" => new Guid("33E28130-4E1E-4676-835A-98395C3BC3BB"),
			"my music" => new Guid("4BD8D571-6D19-48D3-BE97-422220080E43"),
			"my video" => new Guid("18989B1D-99B5-455B-841C-AB7C74E4DDFC"),
			"startup" => new Guid("B97D20BB-F46A-4C97-BA10-5E3608430854"),
			"sendto" => new Guid("8983036C-27C0-404B-8F08-102D10DCFD74"),
			"profile" => new Guid("5E6C858F-0E22-4760-9AFE-EA3317B67173"),
			_ => Guid.Empty
		};
		return id == Guid.Empty ? null : ById(id);
	}

	internal static string? ById(Guid id)
	{
		if (SHGetKnownFolderPath(ref id, 0x4000u, 0, out nint text) != 0 || text == 0)   // (KF_FLAG_DONT_VERIFY)
		{
			return null;
		}
		try { return Marshal.PtrToStringUni(text); }
		finally { Marshal.FreeCoTaskMem(text); }
	}

	[DllImport("shell32.dll")]
	private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, nint token, out nint path);
}

internal static class FileDrives
{
	internal sealed record Drive(string Path, string Label, DriveType Type, long Size, long Free, bool System)
	{
		internal string Role => Type switch { DriveType.CDRom => "drive-cd", DriveType.Removable => "drive-usb", DriveType.Network => "drive-network", _ => System ? "drive-system" : "drive" };
	}

	private static Drive[] _last = Array.Empty<Drive>();

	internal static Drive[] Last => _last;

	// Tests: these drives and not the real ones, whose free space is another one every time.
	internal static Drive[]? Qa;

	// Asks every drive: a sleeping disk or a lost network drive can take seconds, so never on the UI thread.
	internal static Drive[] Read()
	{
		if (Qa != null)
		{
			return _last = Qa;
		}
		string system = System.IO.Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
		List<Drive> all = new List<Drive>();
		foreach (DriveInfo d in DriveInfo.GetDrives())
		{
			try
			{
				bool ready = d.IsReady;
				if (!ready && d.DriveType is not (DriveType.CDRom or DriveType.Network))
				{
					continue;   // an empty card reader
				}
				string label = ready ? d.VolumeLabel : "";
				if (label.Length == 0)
				{
					label = d.DriveType switch { DriveType.CDRom => "CD drive", DriveType.Removable => "USB drive", DriveType.Network => "Network drive", _ => "Local Disk" };
				}
				all.Add(new Drive(d.Name, label, d.DriveType, ready ? d.TotalSize : 0L, ready ? d.AvailableFreeSpace : 0L, d.Name.Equals(system, StringComparison.OrdinalIgnoreCase)));
			}
			catch
			{
			}
		}
		return _last = all.OrderBy(d => d.Path, StringComparer.OrdinalIgnoreCase).ToArray();
	}

	internal static string NameOf(string root)
	{
		Drive? d = Array.Find(_last, x => x.Path.Equals(root, StringComparison.OrdinalIgnoreCase));
		string letter = root.TrimEnd('\\');
		return d == null ? (letter.Length == 2 ? "Local Disk (" + letter + ")" : letter) : FilesLook.Now == StyleKind.Mac ? d.Label + " (" + letter[0] + ")" : d.Label + " (" + letter + ")";
	}
}

// Reads folders, puts them in order and in groups. Everything here runs away from the UI thread.
internal static class FileReader
{
	internal sealed record Group(string? Title, int From, int Count);

	// Only: the patterns of the files that are wanted ("*.txt;*.md"), for a window in which a file is chosen; null: all of them.
	internal sealed record Wish(FileSort Sort, bool Down, FileGroup Group, bool Hidden, bool HideKnownEnds, bool FoldersFirst = true, string? Only = null);

	internal const string NoFiles = "";   // (only folders)

	internal static bool Fits(ReadOnlySpan<char> name, string? only)
	{
		if (only == null)
		{
			return true;
		}
		foreach (Range r in only.AsSpan().Split(';'))
		{
			ReadOnlySpan<char> p = only.AsSpan()[r].Trim();
			if (p.Length > 0 && (p is "*.*" || FileSystemName.MatchesSimpleExpression(p, name)))
			{
				return true;
			}
		}
		return false;
	}

	internal sealed record Listing(string Place, FileEntry[] All, Group[] Groups, string? Trouble, double Ms);

	// How Windows itself is set to show files.
	internal static (bool Hidden, bool System, bool HideEnds) Windows()
	{
		try
		{
			using RegistryKey? k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
			return (k?.GetValue("Hidden") is 1, k?.GetValue("ShowSuperHidden") is 1, k?.GetValue("HideFileExt") is not 0);
		}
		catch
		{
			return (false, false, true);
		}
	}

	internal static Listing Read(string place, Wish wish, CancellationToken stop)
	{
		long began = System.Diagnostics.Stopwatch.GetTimestamp();
		string? trouble = null;
		List<FileEntry> all = new List<FileEntry>();
		Group[]? groups = null;
		if (place == FilePlace.Computer)
		{
			(all, groups) = Computer();
		}
		else if (place == FilePlace.Bin)
		{
			all = FileBin.Read(stop);
		}
		else
		{
			try
			{
				Folder(place, wish, all, stop);
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch (UnauthorizedAccessException)
			{
				trouble = "Windows does not let you look into this folder.";
			}
			catch (DirectoryNotFoundException)
			{
				trouble = "This folder is no longer there.";
			}
			catch (IOException ex)
			{
				trouble = "This place does not answer: " + ex.Message;
			}
		}
		FileEntry[] a = all.ToArray();
		groups ??= Order(ref a, wish, stop);
		return new Listing(place, a, groups, trouble, System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds);
	}

	private static readonly EnumerationOptions Options = new EnumerationOptions { IgnoreInaccessible = false, RecurseSubdirectories = false, ReturnSpecialDirectories = false, AttributesToSkip = 0, BufferSize = 65536 };

	private static void Folder(string place, Wish wish, List<FileEntry> all, CancellationToken stop)
	{
		bool systemToo = wish.Hidden && Windows().System;
		int n = 0;
		foreach (FileEntry e in new FileSystemEnumerable<FileEntry>(place, (ref FileSystemEntry e) => Make(ref e, place, wish.HideKnownEnds), Options)
		{
			ShouldIncludePredicate = (ref FileSystemEntry e) => (wish.Hidden ? systemToo || (e.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != (FileAttributes.Hidden | FileAttributes.System) : (e.Attributes & FileAttributes.Hidden) == 0) && (wish.Only == null || e.IsDirectory || Fits(e.FileName, wish.Only))
		})
		{
			all.Add(e);
			if ((++n & 255) == 0)
			{
				stop.ThrowIfCancellationRequested();
			}
		}
	}

	private static FileEntry Make(ref FileSystemEntry e, string place, bool hideEnds)
	{
		string name = e.FileName.ToString();
		return new FileEntry
		{
			In = place,
			Name = name,
			Shown = ShownName(name, e.IsDirectory, hideEnds),
			Is = e.Attributes,
			Size = e.IsDirectory ? 0L : e.Length,
			Changed = e.LastWriteTimeUtc.LocalDateTime,
			Made = e.CreationTimeUtc.LocalDateTime
		};
	}

	internal static FileEntry? One(string path, bool hideEnds)
	{
		try
		{
			FileSystemInfo i = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
			if (!i.Exists)
			{
				return null;
			}
			bool folder = i is DirectoryInfo;
			return new FileEntry { In = Path.GetDirectoryName(path) ?? "", Name = i.Name, Shown = ShownName(i.Name, folder, hideEnds), Is = i.Attributes, Size = i is FileInfo f ? f.Length : 0L, Changed = i.LastWriteTime, Made = i.CreationTime, At = path.Length <= 3 ? path : null };
		}
		catch
		{
			return null;
		}
	}

	// Shortcuts never show their ending, as in Windows; the others when Windows is set to hide it.
	internal static string ShownName(string name, bool folder, bool hideEnds)
	{
		int dot = folder ? -1 : name.LastIndexOf('.');
		if (dot <= 0)
		{
			return name;
		}
		ReadOnlySpan<char> end = name.AsSpan(dot);
		bool link = end.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || end.Equals(".url", StringComparison.OrdinalIgnoreCase);
		return link || (hideEnds && end.Length <= 9) ? name.Substring(0, dot) : name;
	}

	private static (List<FileEntry>, Group[]) Computer()
	{
		List<FileEntry> all = new List<FileEntry>();
		foreach (FileKnown.Known k in FileKnown.All)
		{
			if (Directory.Exists(k.Path))
			{
				all.Add(new FileEntry { In = Path.GetDirectoryName(k.Path) ?? "", Name = Path.GetFileName(k.Path), Shown = k.Name, Is = FileAttributes.Directory, At = k.Path, Role = k.Role, Changed = Directory.GetLastWriteTime(k.Path) });
			}
		}
		int folders = all.Count;
		FileDrives.Drive[] drives = FileDrives.Read();
		foreach (FileDrives.Drive d in drives.OrderBy(d => d.Type == DriveType.Network))
		{
			all.Add(new FileEntry { Name = d.Path, Shown = FileDrives.NameOf(d.Path), Is = FileAttributes.Directory, At = d.Path, Role = d.Role, Size = d.Size, Full = d.Size > 0L ? Math.Clamp(1.0 - d.Free / (double)d.Size, 0.0, 1.0) : 0.0, Note = d.Size > 0L ? QuickLookFile.Size(d.Free) + " free of " + QuickLookFile.Size(d.Size) : "Not ready" });
		}
		int far = drives.Count(d => d.Type == DriveType.Network), near = drives.Length - far;
		List<Group> g = new List<Group> { new Group("Folders", 0, folders), new Group(FilesLook.Now == StyleKind.Mac ? "Disks" : "Devices and drives", folders, near) };
		if (far > 0)
		{
			g.Add(new Group("Network locations", folders + near, far));
		}
		return (all, g.Where(x => x.Count > 0).ToArray());
	}

	// ----- order

	[DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern int StrCmpLogicalW(string a, string b);

	// "file 2" before "file 10": the very order Explorer has.
	internal static int Names(string a, string b) => StrCmpLogicalW(a, b);

	internal static Group[] Order(ref FileEntry[] a, Wish w, CancellationToken stop)
	{
		if (a.Length == 0)
		{
			return Array.Empty<Group>();
		}
		int way = w.Down ? -1 : 1;
		int ByName(FileEntry x, FileEntry y)
		{
			int c = StrCmpLogicalW(x.Name, y.Name);
			return c != 0 ? c : string.CompareOrdinal(x.Path, y.Path);
		}
		int turn = 0;
		Comparison<FileEntry> by = (x, y) =>
		{
			if ((++turn & 4095) == 0)
			{
				stop.ThrowIfCancellationRequested();
			}
			if (w.FoldersFirst && x.Folder != y.Folder)
			{
				return x.Folder ? -1 : 1;
			}
			int c = w.Sort switch
			{
				FileSort.Changed => x.Changed.CompareTo(y.Changed),
				FileSort.Made => x.Made.CompareTo(y.Made),
				FileSort.Size => x.Size.CompareTo(y.Size),
				FileSort.Kind => string.Compare(x.Kind, y.Kind, StringComparison.CurrentCultureIgnoreCase),
				FileSort.Where => string.Compare(x.Was, y.Was, StringComparison.CurrentCultureIgnoreCase),
				_ => 0
			};
			return c != 0 ? c * way : ByName(x, y) * (w.Sort == FileSort.Name ? way : 1);
		};
		if (w.Group == FileGroup.None)
		{
			Sort(a, by);
			return new[] { new Group(null, 0, a.Length) };
		}
		DateTime today = DateTime.Today;
		(int Rank, string Title) Of(FileEntry e) => w.Group == FileGroup.Kind ? (e.Folder ? 0 : 1, e.Kind) : When(e.Changed, today);
		Dictionary<FileEntry, (int Rank, string Title)> of = new Dictionary<FileEntry, (int, string)>(a.Length, ReferenceEqualityComparer.Instance);
		foreach (FileEntry e in a)
		{
			of[e] = Of(e);
		}
		Sort(a, (x, y) =>
		{
			(int rx, string tx) = of[x];
			(int ry, string ty) = of[y];
			int c = rx != ry ? rx.CompareTo(ry) : string.Compare(tx, ty, StringComparison.CurrentCultureIgnoreCase);
			return c != 0 ? c : by(x, y);
		});
		List<Group> groups = new List<Group>();
		int from = 0;
		for (int i = 1; i <= a.Length; i++)
		{
			if (i == a.Length || of[a[i]] != of[a[from]])
			{
				groups.Add(new Group(of[a[from]].Title, from, i - from));
				from = i;
			}
		}
		return groups.ToArray();
	}

	private static void Sort(FileEntry[] a, Comparison<FileEntry> by)
	{
		try
		{
			Array.Sort(a, by);
		}
		catch (InvalidOperationException ex) when (ex.InnerException is OperationCanceledException stopped)
		{
			throw stopped;
		}
	}

	internal static (int, string) When(DateTime t, DateTime today)
	{
		int days = (int)(today - t.Date).TotalDays;
		int week = ((int)today.DayOfWeek - (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek + 7) % 7;
		return days < 0 ? (0, "Later") : days == 0 ? (1, "Today") : days == 1 ? (2, "Yesterday") : days <= week ? (3, "Earlier this week") : days <= week + 7 ? (4, "Last week")
			: t.Year == today.Year && t.Month == today.Month ? (5, "Earlier this month") : t.Year * 12 + t.Month == today.Year * 12 + today.Month - 1 ? (6, "Last month") : t.Year == today.Year ? (7, "Earlier this year") : (8, "A long time ago");
	}

	// ----- words

	internal static string Date(DateTime t)
	{
		if (t.Year < 1980)
		{
			return "";
		}
		CultureInfo c = CultureInfo.CurrentCulture;
		DateTime today = DateTime.Today;
		string time = t.ToString(c.DateTimeFormat.ShortTimePattern, c);
		return t.Date == today ? "Today, " + time : t.Date == today.AddDays(-1.0) ? "Yesterday, " + time : t.ToString(c.DateTimeFormat.ShortDatePattern, c) + "  " + time;
	}
}

// The Recycle Bin, read from the notes Windows keeps beside each thing in it ($I: where it was, how large, and when).
internal static class FileBin
{
	private static string? _sid;

	private static string Sid => _sid ??= System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value ?? "";

	internal static IEnumerable<string> Folders()
	{
		foreach (DriveInfo d in DriveInfo.GetDrives())
		{
			string? at = null;
			try
			{
				if (d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady)
				{
					at = Path.Combine(d.Name, "$Recycle.Bin", Sid);
					if (!Directory.Exists(at))
					{
						at = null;
					}
				}
			}
			catch
			{
			}
			if (at != null)
			{
				yield return at;
			}
		}
	}

	internal static List<FileEntry> Read(CancellationToken stop)
	{
		List<FileEntry> all = new List<FileEntry>();
		foreach (string bin in Folders())
		{
			string[] notes;
			try { notes = Directory.GetFiles(bin, "$I*"); }
			catch { continue; }
			foreach (string note in notes)
			{
				stop.ThrowIfCancellationRequested();
				if (Note(note) is not (string was, long size, DateTime gone))
				{
					continue;
				}
				string kept = Path.Combine(bin, "$R" + Path.GetFileName(note).Substring(2));
				bool folder = Directory.Exists(kept);
				if (!folder && !File.Exists(kept))
				{
					continue;   // brought back by other means: only the note is left
				}
				all.Add(new FileEntry { In = bin, Name = Path.GetFileName(was), Shown = FileReader.ShownName(Path.GetFileName(was), folder, false), Is = folder ? FileAttributes.Directory : FileAttributes.Normal, Size = size, Changed = gone, At = kept, Was = Path.GetDirectoryName(was) });
			}
		}
		return all;
	}

	internal static (string Was, long Size, DateTime Gone)? Note(string note)
	{
		try
		{
			byte[] b = File.ReadAllBytes(note);
			if (b.Length < 28)
			{
				return null;
			}
			long version = BitConverter.ToInt64(b, 0), size = BitConverter.ToInt64(b, 8), when = BitConverter.ToInt64(b, 16);
			string was = version switch
			{
				2L => Encoding.Unicode.GetString(b, 28, Math.Min(b.Length - 28, 2 * BitConverter.ToInt32(b, 24))),
				1L => Encoding.Unicode.GetString(b, 24, b.Length - 24),
				_ => ""
			};
			int end = was.IndexOf('\0');
			was = end >= 0 ? was.Substring(0, end) : was;
			return was.Length > 3 ? (was, size, DateTime.FromFileTime(when)) : null;
		}
		catch
		{
			return null;
		}
	}

	// The thing in the bin that was last at this path; null: none.
	internal static string? Kept(string was)
	{
		string? best = null;
		DateTime at = DateTime.MinValue;
		string? root = Path.GetPathRoot(was);
		foreach (string bin in Folders().Where(f => string.Equals(Path.GetPathRoot(f), root, StringComparison.OrdinalIgnoreCase)))
		{
			foreach (string note in Directory.GetFiles(bin, "$I*"))
			{
				if (Note(note) is (string path, _, DateTime gone) && gone > at && path.Equals(was, StringComparison.OrdinalIgnoreCase))
				{
					string kept = Path.Combine(bin, "$R" + Path.GetFileName(note).Substring(2));
					if (File.Exists(kept) || Directory.Exists(kept))
					{
						(best, at) = (kept, gone);
					}
				}
			}
		}
		return best;
	}

	// For good. False: something of it is in use.
	internal static bool Burn(string kept)
	{
		if (!kept.Contains("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(kept).StartsWith("$R", StringComparison.OrdinalIgnoreCase))
		{
			return false;   // (nothing but what lies in the bin)
		}
		try
		{
			if (Directory.Exists(kept))
			{
				// (a link to a folder goes as a link: nothing is touched where it leads)
				foreach (string f in (File.GetAttributes(kept) & FileAttributes.ReparsePoint) != 0 ? Array.Empty<string>() : Directory.EnumerateFiles(kept, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
				{
					if ((File.GetAttributes(f) & FileAttributes.ReadOnly) != 0)
					{
						File.SetAttributes(f, FileAttributes.Normal);
					}
				}
				Directory.Delete(kept, recursive: true);
			}
			else
			{
				File.SetAttributes(kept, FileAttributes.Normal);
				File.Delete(kept);
			}
			Forget(kept);
			return true;
		}
		catch (Exception ex)
		{
			Logger.Log("Files: bin: " + ex.Message);
			return false;
		}
	}

	// Its note, which Windows would leave behind when the thing itself is moved out.
	internal static void Forget(string kept)
	{
		string name = Path.GetFileName(kept);
		if (name.StartsWith("$R", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(kept) is string bin && bin.Contains("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) && !File.Exists(kept) && !Directory.Exists(kept))
		{
			try { File.Delete(Path.Combine(bin, "$I" + name.Substring(2))); }
			catch { }
		}
	}
}
