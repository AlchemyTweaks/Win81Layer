using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Win81Layer;

// Programs that come or go while the shell runs. The list of Start and of the search was read once, at the start of the shell: a
// program installed today was found only after the next sign-in, and one that was taken off stayed there and opened nothing.
// Nothing of this runs while nothing changes: Windows rings when a shortcut in one of the two Start menu folders or an app package
// comes, goes or gets another name. The reading comes once the setup has gone quiet, on a thread of its own, and only when the list
// is really another one does the shell hear of it.
internal sealed class ProgramsWatch : IDisposable
{
	internal const string PackagesKey = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

	internal sealed record Change(List<AppEntry> List, List<AppEntry> Came, List<AppEntry> Gone);

	internal static ProgramsWatch? Current { get; private set; }

	private readonly Func<IReadOnlyList<AppEntry>?> _had;
	private readonly Func<List<AppEntry>?> _read;
	private readonly Func<string, bool> _exists;
	private readonly Func<Change, bool> _take;   // false = not now (Start is open): asked again a little later
	private readonly int _quiet, _late, _longest;
	private readonly List<FileSystemWatcher> _folders = new List<FileSystemWatcher>();
	private readonly TaskbandChangeWatcher? _packages;
	private readonly Timer _timer;
	private readonly object _gate = new object();
	private long _first;      // when the first ring of this row came (0 = none waits)
	private bool _second;     // the reading after the reading: the shell of Windows learns of a new shortcut a little later than the folder does
	private bool _reading, _again, _gone;

	internal int Readings { get; private set; }

	internal ProgramsWatch(IEnumerable<string> folders, string? packages, Func<IReadOnlyList<AppEntry>?> had, Func<List<AppEntry>?> read,
		Func<string, bool> exists, Func<Change, bool> take, int quietMs = 3000, int lateMs = 12000, int longestMs = 30000, string? packageFolders = null)
	{
		(_had, _read, _exists, _take, _quiet, _late, _longest) = (had, read, exists, take, quietMs, lateMs, longestMs);
		_timer = new Timer(_ => Look(), null, Timeout.Infinite, Timeout.Infinite);
		// (every app package has one folder there. An app that came with Windows and was never opened is not in the registry's list, and
		// taking it off rings nowhere else. Only the names of these folders are looked at, not what is in them)
		foreach ((string folder, bool deep) in folders.Select(static f => (f, true)).Concat(packageFolders == null ? Array.Empty<(string, bool)>() : new[] { (packageFolders, false) }))
		{
			try
			{
				if (!Directory.Exists(folder))
				{
					continue;
				}
				FileSystemWatcher w = new FileSystemWatcher(folder) { IncludeSubdirectories = deep, InternalBufferSize = 4096, NotifyFilter = deep ? NotifyFilters.FileName | NotifyFilters.DirectoryName : NotifyFilters.DirectoryName };
				w.Created += (_, _) => Ring();
				w.Deleted += (_, _) => Ring();
				w.Renamed += (_, _) => Ring();
				w.Error += delegate   // (more at once than its room holds: what came is read anyway)
				{
					Ring();
					try { w.EnableRaisingEvents = false; w.EnableRaisingEvents = true; } catch { }
				};
				w.EnableRaisingEvents = true;
				_folders.Add(w);
			}
			catch (Exception ex)
			{
				Logger.Log("Programs: no watch on " + folder + ": " + ex.Message);
			}
		}
		if (packages != null)
		{
			_packages = TaskbandChangeWatcher.TryCreate(packages, Ring, Ring, 500, new[] { 5000, 30000 }, 5, out string? error);
			if (_packages == null)
			{
				Logger.Log("Programs: no watch on the app packages: " + error);
			}
		}
	}

	internal static void Start(Func<IReadOnlyList<AppEntry>?> had, Func<Change, bool> take)
	{
		if (Current != null || SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		string[] folders = { Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Environment.GetFolderPath(Environment.SpecialFolder.Programs) };
		Current = new ProgramsWatch(folders.Where(f => f.Length > 0), PackagesKey, had, ReadNow, AppInventory.Exists, take,
			packageFolders: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages"));
		// One reading when the sign-in is long over: it finds what came while the shell was not there, and it tells the next sign-in how
		// many programs there are to wait for.
		Current.Ask(Math.Max(20000, 240000 - (int)Math.Min(240000, Environment.TickCount64)));
	}

	internal static void Stop()
	{
		ProgramsWatch? w = Current;
		Current = null;
		w?.Dispose();
	}

	private static List<AppEntry>? ReadNow()
	{
		List<(AppEntry Entry, AppInventory.IShellItem Item)> items = AppInventory.EnumerateAppsFolder();
		List<AppEntry> list = items.Select(i => i.Entry).ToList();
		AppInventory.ReleaseAppsFolderItems(items);
		if (list.Count >= AppInventory.LastGoodCount * 6 / 10)
		{
			AppInventory.NoteInventoryCount(list.Count);
		}
		return list;
	}

	internal void Ring()
	{
		lock (_gate)
		{
			if (_gone)
			{
				return;
			}
			long now = Environment.TickCount64;
			if (_first == 0)
			{
				_first = now;
			}
			_second = true;
			// a setup writes many of them: once it is quiet, and at the latest after half a minute
			_timer.Change(Math.Clamp(_longest - (now - _first), 0, _quiet), Timeout.Infinite);
		}
	}

	// Somebody saw that the list is not right (a program of it is not there any more), or it is time for the reading after the sign-in.
	internal void Ask(int inMs = 500)
	{
		lock (_gate)
		{
			if (!_gone && _first == 0)
			{
				_timer.Change(inMs, Timeout.Infinite);
			}
		}
	}

	private void Look()
	{
		lock (_gate)
		{
			if (_gone)
			{
				return;
			}
			_first = 0;
			if (_reading)
			{
				_again = true;
				return;
			}
			_reading = true;
		}
		Thread t = new Thread((ThreadStart)delegate
		{
			bool later = false;
			try
			{
				later = !Once();
			}
			catch (Exception ex)
			{
				Logger.Log("Programs: not read again: " + ex.Message);
			}
			lock (_gate)
			{
				_reading = false;
				bool again = _again, second = _second && !later;
				_again = false;
				if (second)
				{
					_second = false;
				}
				if (!_gone && _first == 0 && (again || second || later))
				{
					_timer.Change(again ? _quiet : later ? _quiet * 2 : _late, Timeout.Infinite);
				}
			}
		})
		{
			IsBackground = true,
			Name = "Programs",
			Priority = ThreadPriority.BelowNormal
		};
		t.SetApartmentState(ApartmentState.STA);
		t.Start();
	}

	private bool Once()
	{
		IReadOnlyList<AppEntry>? had = _had();
		if (had == null || had.Count == 0)
		{
			return true;   // (the first list is not there yet: it will be read whole)
		}
		Readings++;
		List<AppEntry>? now = _read();
		Change? c = now == null ? null : Compare(had, now, _exists);
		if (c == null)
		{
			return true;
		}
		return (c.Came.Count == 0 && c.Gone.Count == 0) || _take(c);
	}

	// What is new in the reading and what is not there any more. Null = a reading that cannot be trusted (Windows' own shell is just
	// starting again and shows half of it). An entry that stays is the same object as before, with its picture; what did not come from
	// Windows' list (the desktop, our settings, a program pinned by its file) stays as well.
	internal static Change? Compare(IReadOnlyList<AppEntry> had, IReadOnlyList<AppEntry> now, Func<string, bool> exists)
	{
		static bool Theirs(AppEntry a) => a.LaunchPath.StartsWith(NativePinSync.AppsFolderPrefix, StringComparison.OrdinalIgnoreCase);
		int before = had.Count(Theirs);
		if (now.Count == 0 || now.Count < before * 6 / 10)
		{
			return null;
		}
		Dictionary<string, AppEntry> there = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
		HashSet<string> names = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
		foreach (AppEntry a in now)
		{
			there.TryAdd(a.LaunchPath, a);
			names.Add(a.Name);
		}
		List<AppEntry> list = new List<AppEntry>(now.Count + 8), gone = new List<AppEntry>();
		HashSet<string> kept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (AppEntry a in had)
		{
			bool stays = !Theirs(a) || (there.TryGetValue(a.LaunchPath, out AppEntry? n) ? n.Name == a.Name : !names.Contains(a.Name) && exists(a.LaunchPath));
			if (stays)
			{
				list.Add(a);
				kept.Add(a.LaunchPath);
			}
			else
			{
				gone.Add(a);
			}
		}
		List<AppEntry> came = there.Values.Where(a => !kept.Contains(a.LaunchPath)).ToList();
		list.AddRange(came);
		return new Change(list, came, gone);
	}

	public void Dispose()
	{
		lock (_gate)
		{
			_gone = true;
		}
		_timer.Dispose();
		_packages?.Dispose();
		foreach (FileSystemWatcher w in _folders)
		{
			w.Dispose();
		}
	}
}
