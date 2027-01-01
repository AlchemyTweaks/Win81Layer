#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace Win81Layer;

// What the launcher learns from the way it is used, and the questions the rest of it asks: which programs belong to this
// part of the day, what usually follows the one in front, which result was meant by these letters, which settings pages
// are opened. One small file on this PC (habits.json); nothing is sent anywhere. It holds programs, times and the letters
// typed in Start's search before a result was opened; never window titles, file names or addresses.
// Learning costs one queued call when another window comes to the front. Old habits fade: three weeks of use halve them.
internal static class Habits
{
	// Eight parts of the day (three hours each), working days and weekends apart.
	internal const int Parts = 16;

	internal const double HalfLifeDays = 21.0;

	// Days of use before the launcher proposes to move anything.
	internal const int EnoughDays = 5;

	internal sealed class Entry
	{
		public string Name { get; set; } = "";

		// days with some use, per part of the day (fading)
		public double[] Days { get; set; } = new double[Parts];

		// days with some use, whatever the hour (fading)
		public double Used { get; set; }

		// times it came to the front, and minutes in front (fading)
		public double Turns { get; set; }

		public double Minutes { get; set; }

		// the day and part it was last counted for
		public int Mark { get; set; } = -1;

		public int Day { get; set; } = -1;

		// how many days had been learned when it was last used
		public int At { get; set; }
	}

	internal sealed class Book
	{
		public int Version { get; set; } = 1;

		public long Since { get; set; }

		// days the PC was in use, per part of the day and in all (fading), and their plain number
		public double[] Days { get; set; } = new double[Parts];

		public double Used { get; set; }

		public int Seen { get; set; }

		public int Mark { get; set; } = -1;

		public int Day { get; set; } = -1;

		public Dictionary<string, Entry> Apps { get; set; } = new Dictionary<string, Entry>(StringComparer.Ordinal);

		public Dictionary<string, Dictionary<string, double>> Next { get; set; } = new Dictionary<string, Dictionary<string, double>>(StringComparer.Ordinal);

		public Dictionary<string, Dictionary<string, double>> Picks { get; set; } = new Dictionary<string, Dictionary<string, double>>(StringComparer.Ordinal);

		public Dictionary<string, double> Pages { get; set; } = new Dictionary<string, double>(StringComparer.Ordinal);

		// minutes in front, by day and program, of the last two weeks: for the card "Screen time"
		public Dictionary<int, Dictionary<string, double>> Screen { get; set; } = new Dictionary<int, Dictionary<string, double>>();

		// proposals the user put away, until this many days have been learned
		public Dictionary<string, int> Quiet { get; set; } = new Dictionary<string, int>(StringComparer.Ordinal);
	}

	private static readonly object Gate = new object();

	private static Book _book = new Book { Since = DateTime.UtcNow.Ticks };

	private static bool _loaded;

	private static bool _dirty;

	private static long _savedMs;

	internal static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "habits.json");

	private static readonly JsonSerializerOptions Json = new JsonSerializerOptions { WriteIndented = false };

	// "On", "Off", or empty: as Windows' own "let Start track app launches" is set.
	internal static bool On
	{
		get
		{
			if (QaOn is bool qa)
			{
				return qa;
			}
			if (SettingsStore.ReadOnlyDiagnostics)
			{
				return false;
			}
			string s = SettingsStore.FastSnapshot.LearnHabits ?? "";
			return s == "On" || (s != "Off" && (_windowsTracks ??= Win7StartMenu.ReadTrackProgs()));
		}
	}

	private static bool? _windowsTracks;

	internal static bool? QaOn;

	// ----- the file

	internal static void Load()
	{
		lock (Gate)
		{
			if (_loaded)
			{
				return;
			}
			_loaded = true;
			if (SettingsStore.ReadOnlyDiagnostics)
			{
				return;
			}
			try
			{
				if (File.Exists(FilePath))
				{
					_book = Read(File.ReadAllText(FilePath)) ?? _book;
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Habits: not read: " + ex.Message);
			}
			_savedMs = Environment.TickCount64;
		}
	}

	internal static Book? Read(string json)
	{
		Book? b = JsonSerializer.Deserialize<Book>(json, Json);
		if (b == null || b.Days is not { Length: Parts })
		{
			return null;
		}
		b.Apps = new Dictionary<string, Entry>((b.Apps ?? new Dictionary<string, Entry>()).Where(x => x.Value?.Days is { Length: Parts }), StringComparer.Ordinal);
		b.Next ??= new Dictionary<string, Dictionary<string, double>>();
		b.Picks ??= new Dictionary<string, Dictionary<string, double>>();
		b.Pages ??= new Dictionary<string, double>();
		b.Quiet ??= new Dictionary<string, int>();
		b.Screen = new Dictionary<int, Dictionary<string, double>>((b.Screen ?? new Dictionary<int, Dictionary<string, double>>()).Where(x => x.Value != null));
		return b;
	}

	internal static void Use(Book book)
	{
		lock (Gate)
		{
			_loaded = true;
			_book = book;
		}
	}

	internal static string Write()
	{
		lock (Gate)
		{
			return JsonSerializer.Serialize(_book, Json);
		}
	}

	// Written in the background at most every ten minutes, and when the launcher or the session ends.
	internal static void Save(bool now = false)
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		string json;
		lock (Gate)
		{
			if (!_dirty || !_loaded || (!now && Environment.TickCount64 - _savedMs < 600000L))
			{
				return;
			}
			_dirty = false;
			_savedMs = Environment.TickCount64;
			json = JsonSerializer.Serialize(_book, Json);
		}
		void Put()
		{
			try
			{
				string tmp = FilePath + ".tmp";
				File.WriteAllText(tmp, json);
				File.Move(tmp, FilePath, overwrite: true);
			}
			catch (Exception ex)
			{
				Logger.Log("Habits: not saved: " + ex.Message);
			}
		}
		if (now)
		{
			Put();
		}
		else
		{
			Post(Put);
		}
	}

	// Everything learned goes, at once and for good.
	internal static void Forget()
	{
		lock (Gate)
		{
			_book = new Book { Since = DateTime.UtcNow.Ticks };
			_front = null;
			_dirty = false;
		}
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		try
		{
			File.Delete(FilePath);
			Logger.Log("Habits: forgotten");
		}
		catch (Exception ex)
		{
			Logger.Log("Habits: not deleted: " + ex.Message);
		}
	}

	// ----- one quiet worker: everything that looks at other programs' windows runs there, in order

	private static readonly Queue<Action> Work = new Queue<Action>();

	private static bool _working;

	private static void Post(Action a)
	{
		lock (Work)
		{
			Work.Enqueue(a);
			if (_working)
			{
				return;
			}
			_working = true;
		}
		ThreadPool.UnsafeQueueUserWorkItem(static _ => Drain(), null);
	}

	private static void Drain()
	{
		while (true)
		{
			Action a;
			lock (Work)
			{
				if (Work.Count == 0)
				{
					_working = false;
					return;
				}
				a = Work.Dequeue();
			}
			try
			{
				a();
			}
			catch (Exception ex)
			{
				Logger.Log("Habits: " + ex.Message);
			}
		}
	}

	// ----- who a window, a pin or a program of the list is. One name for all three: the packaged app's id, the web app's
	// id, or the file name of the program (its folder changes with every update).

	private static readonly Regex WebApp = new Regex("(?:_crx_|--app-id=)([a-p]{16,40})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	internal static string? KeyFor(string? exe, string? appId, string? args = null)
	{
		Match web = WebApp.Match(appId ?? "");
		if (!web.Success)
		{
			web = WebApp.Match(args ?? "");
		}
		if (web.Success)
		{
			// long ids lose their middle in a window's app id
			string id = web.Groups[1].Value.ToLowerInvariant();
			return "web:" + id.Substring(0, 8) + id.Substring(id.Length - 8);
		}
		string file = FileOf(exe);
		if (!string.IsNullOrEmpty(appId))
		{
			string id = appId.Trim();
			if (id.Contains('!') || id.StartsWith("Microsoft.Windows.", StringComparison.OrdinalIgnoreCase))
			{
				return "app:" + id.ToLowerInvariant();
			}
			if (file.Length == 0)
			{
				string own = FileOf(id);
				if (own.EndsWith(".exe", StringComparison.Ordinal))
				{
					return "exe:" + own;
				}
				Match office = Regex.Match(id, @"\.([A-Za-z]+\.EXE)\.\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
				return office.Success ? "exe:" + office.Groups[1].Value.ToLowerInvariant() : "id:" + id.ToLowerInvariant();
			}
		}
		if (file.Length == 0 || file is "applicationframehost.exe" or "shellexperiencehost.exe" or "searchhost.exe" or "startmenuexperiencehost.exe" or "lockapp.exe" or "consent.exe")
		{
			return null;
		}
		return file == "explorer.exe" ? "app:microsoft.windows.explorer" : "exe:" + file;
	}

	private static string FileOf(string? path)
	{
		if (string.IsNullOrWhiteSpace(path))
		{
			return "";
		}
		string p = path.Trim().Trim('"');
		int cut = Math.Max(p.LastIndexOf('\\'), p.LastIndexOf('/'));
		return (cut < 0 ? p : p.Substring(cut + 1)).ToLowerInvariant();
	}

	internal static string? KeyFor(PinnedApp pin)
	{
		string? id = pin.Aumid;
		if (string.IsNullOrEmpty(id) && pin.LaunchPath.StartsWith(NativePinSync.AppsFolderPrefix, StringComparison.OrdinalIgnoreCase))
		{
			id = pin.LaunchPath.Substring(NativePinSync.AppsFolderPrefix.Length);
		}
		string? key = KeyFor(pin.ExePath ?? (id == null ? pin.LaunchPath : null), id, pin.Args);
		return key == null ? null : Known(key);
	}

	// Ids that say nothing about the program ("com.squirrel.Discord.Discord") are matched to it through the Start menu's
	// shortcut, once per list of programs.
	private static readonly Dictionary<string, string> Same = new Dictionary<string, string>(StringComparer.Ordinal);

	private static string Known(string key)
	{
		lock (Same)
		{
			return Same.TryGetValue(key, out string? other) ? other : key;
		}
	}

	internal sealed class Shelf
	{
		internal readonly Dictionary<string, AppEntry> ByKey = new Dictionary<string, AppEntry>(StringComparer.Ordinal);

		internal readonly Dictionary<string, string> KeyOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
	}

	private static volatile Shelf _shelf = new Shelf();

	internal static Shelf Programs => _shelf;

	internal static void QaPrograms(Shelf shelf) => _shelf = shelf;

	private static readonly Regex NotAProgram = new Regex(@"\buninstall\b|unins\d|\b(help|readme|website|documentation|manual|release notes)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	// UI thread: the list of programs came or changed.
	// Asked when learning is switched on: the list of programs is not kept while it is off.
	internal static Action? ProgramsNeeded;

	internal static void SetPrograms(IReadOnlyList<AppEntry> apps, Func<string, string?> shortcutTarget)
	{
		if (!On && !SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		AppEntry[] list = apps.ToArray();
		Post(delegate { _shelf = Sort(list, shortcutTarget); });
	}

	internal static Shelf Sort(AppEntry[] apps, Func<string, string?> shortcutTarget)
	{
		Shelf shelf = new Shelf();
		foreach (AppEntry a in apps)
		{
			string? key = null;
			if (a.LaunchPath.StartsWith(NativePinSync.AppsFolderPrefix, StringComparison.OrdinalIgnoreCase))
			{
				string id = a.LaunchPath.Substring(NativePinSync.AppsFolderPrefix.Length);
				key = KeyFor(null, id);
				if (key != null && key.StartsWith("id:", StringComparison.Ordinal))
				{
					string plain = key;
					string? target = null;
					try
					{
						target = shortcutTarget(a.Name);
					}
					catch
					{
					}
					string file = FileOf(target);
					if (file == "update.exe" && id.StartsWith("com.squirrel.", StringComparison.OrdinalIgnoreCase))
					{
						file = id.Substring(id.LastIndexOf('.') + 1).ToLowerInvariant() + ".exe";
					}
					else if (file == "update.exe")
					{
						file = "";
					}
					if (file.EndsWith(".exe", StringComparison.Ordinal))
					{
						key = KeyFor(target == null || FileOf(target) == "update.exe" ? file : target, null) ?? key;
						lock (Same)
						{
							Same[plain] = key;
						}
					}
				}
			}
			else if (!a.LaunchPath.Contains("://", StringComparison.Ordinal) && !a.LaunchPath.StartsWith("win81:", StringComparison.OrdinalIgnoreCase))
			{
				key = KeyFor(a.LaunchPath, null);
			}
			if (key == null)
			{
				continue;
			}
			shelf.KeyOf[a.LaunchPath] = key;
			if (!NotAProgram.IsMatch(a.Name) && (!shelf.ByKey.TryGetValue(key, out AppEntry? had) || a.Name.Length < had.Name.Length))
			{
				shelf.ByKey[key] = a;
			}
		}
		return shelf;
	}

	private static readonly System.Collections.Concurrent.ConcurrentDictionary<nint, (uint Pid, string? Key)> Windows = new System.Collections.Concurrent.ConcurrentDictionary<nint, (uint, string?)>();

	// The program of a window that was looked at before; asks nobody.
	internal static string? KnownWindow(nint hwnd) => Windows.TryGetValue(hwnd, out (uint Pid, string? Key) w) && w.Key != null ? Known(w.Key) : null;

	// Worker only: asks the window's process, once per window.
	private static string? KeyFor(nint hwnd)
	{
		uint pid = TrayReader.ProcessIdOf(hwnd);
		if (pid == 0 || (pid == (uint)Environment.ProcessId && !OwnWindows.Has(hwnd)))
		{
			return null;
		}
		if (Windows.TryGetValue(hwnd, out (uint Pid, string? Key) known) && known.Pid == pid)
		{
			return known.Key == null ? null : Known(known.Key);
		}
		if (Windows.Count > 256)
		{
			Windows.Clear();
		}
		string? exe = WindowList.GetExePath(hwnd);
		string? key = null;
		if (FileOf(exe) == "explorer.exe" && ClassOf(hwnd) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
		{
			key = null;   // the desktop is no program
		}
		else
		{
			key = KeyFor(exe, AppInventory.GetWindowAppId(hwnd) ?? TaskbarWindow.AppIdOfWindow(hwnd));
		}
		Windows[hwnd] = (pid, key);
		return key == null ? null : Known(key);
	}

	private static string ClassOf(nint hwnd)
	{
		System.Text.StringBuilder sb = new System.Text.StringBuilder(64);
		return GetClassName(hwnd, sb, sb.Capacity) == 0 ? "" : sb.ToString();
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetClassName(nint h, System.Text.StringBuilder buf, int max);

	// ----- learning

	private static nint _frontWindow;

	private static string? _front;

	private static long _frontMs;

	private static bool _away;

	// The program in front, and the ones with a window: what Start asks for when it opens.
	internal static string? Front
	{
		get
		{
			lock (Gate)
			{
				return _front;
			}
		}
	}

	private static volatile HashSet<string> _open = new HashSet<string>(StringComparer.Ordinal);

	internal static bool IsOpen(string key) => _open.Contains(key);

	// The front-most window of a program; `found` runs on the worker, with zero when there is none.
	internal static void WindowOf(string key, Action<nint> found)
	{
		Post(delegate
		{
			nint window = 0;
			foreach ((nint hwnd, string _) in WindowList.Enumerate(IntPtr.Zero))
			{
				if (KeyFor(hwnd) == key)
				{
					window = hwnd;
					break;
				}
			}
			found(window);
		});
	}

	// UI thread, from the shell hook: another window came to the front.
	internal static void Foreground(nint hwnd)
	{
		if (hwnd == IntPtr.Zero || hwnd == _frontWindow || !On)
		{
			return;
		}
		_frontWindow = hwnd;
		long ms = Environment.TickCount64;
		DateTime at = DateTime.Now;
		Post(delegate
		{
			string? key = KeyFor(hwnd);
			if (key != null)
			{
				Turn(key, ms, at);
			}
		});
	}

	private static int _windowsQueued;

	// UI thread, from the shell hook: a window opened or closed.
	internal static void WindowsChanged()
	{
		if (!On || Interlocked.Exchange(ref _windowsQueued, 1) != 0)
		{
			return;
		}
		Post(delegate
		{
			Thread.Sleep(400);   // a program opens several windows at a time
			Volatile.Write(ref _windowsQueued, 0);
			HashSet<string> open = new HashSet<string>(StringComparer.Ordinal);
			foreach ((nint hwnd, string _) in WindowList.Enumerate(IntPtr.Zero))
			{
				if (KeyFor(hwnd) is string key)
				{
					open.Add(key);
				}
			}
			_open = open;
		});
	}

	internal static void Turn(string key, long ms, DateTime at)
	{
		lock (Gate)
		{
			if (!_loaded)
			{
				return;
			}
			Day(at);
			string? before = _front;
			long stayed = ms - _frontMs;
			CountMinutes(ms, at);
			_front = key;
			_frontMs = ms;   // (a window that comes up by itself does not say that somebody is there: that is for the clock to say)
			int part = PartOf(at);
			int day = DayOf(at);
			Entry e = Of(key);
			if (before != key)
			{
				e.Turns += 1.0;
				// a window that was only passed on the way says nothing
				if (before != null && stayed >= 2000)
				{
					Add(_book.Next, before, key, 1.0);
				}
			}
			int mark = day * Parts + part;
			if (e.Mark != mark)
			{
				e.Mark = mark;
				e.Days[part] += 1.0;
			}
			if (e.Day != day)
			{
				e.Day = day;
				e.Used += 1.0;
			}
			e.At = _book.Seen;
			_dirty = true;
		}
		Save();
	}

	// What was in front when nobody was there any more, and the last moment somebody was.
	private static string? _left;

	private static long _leftMs;

	private static bool _slept, _plays;

	// The moment the user leaves and comes back (shell clock): time in front of an empty chair is not use.
	internal static void Away(bool away) => Away(away, Environment.TickCount64, DateTime.Now, away ? ShellClock.InputIdleMs() : 0L, ShellClock.Current?.CurrentMode ?? (away ? ShellClock.Mode.Idle : ShellClock.Mode.Active));

	// now: on the clock of the PC in milliseconds; at: the same moment; idle: how long no key and no mouse was touched.
	internal static void Away(bool away, long now, DateTime at, long idle, ShellClock.Mode mode)
	{
		lock (Gate)
		{
			if (away && !_away)
			{
				// Until the last touch it was use. How soon the clock calls it a pause differs: 15 seconds while it saves power, otherwise a
				// minute, and at once when the PC is locked. (A game is played without keys and mouse too: all of it counts.)
				idle = _plays ? 0L : Math.Clamp(idle, 0L, Math.Max(0L, now - _frontMs));
				CountMinutes(now - idle, at.AddMilliseconds(-idle));
				(_left, _leftMs, _slept, _away) = (_front, now - idle, false, true);
			}
			else if (!away && _away)
			{
				_away = false;
				if (_slept || now - _leftMs >= ShellClock.IdleAfterMs)
				{
					_frontMs = now;
				}
				else if (_frontMs > _leftMs)
				{
					// back within the minute, so it was no pause; another window has come in the meantime
					(string? front, long from) = (_front, _frontMs);
					(_front, _frontMs) = (_left, _leftMs);
					CountMinutes(from, at.AddMilliseconds(from - now));
					(_front, _frontMs) = (front, from);
				}
				else
				{
					_frontMs = _leftMs;
				}
			}
			_slept |= away && mode == ShellClock.Mode.Asleep;
			_plays = !away && mode == ShellClock.Mode.Playing;
		}
		if (away)
		{
			Save();
		}
	}

	private static void CountMinutes(long ms, DateTime at)
	{
		if (_front != null && !_away && ms > _frontMs)
		{
			double minutes = Math.Min(240.0, (ms - _frontMs) / 60000.0);
			Of(_front).Minutes += minutes;
			CountDay(_book.Screen, _front, minutes, at);
			_dirty = true;
		}
	}

	// The same minutes by the day; a stretch over midnight is parted.
	internal static void CountDay(Dictionary<int, Dictionary<string, double>> screen, string key, double minutes, DateTime until)
	{
		double today = Math.Min(minutes, until.TimeOfDay.TotalMinutes);
		foreach ((int day, double part) in new[] { (DayOf(until), today), (DayOf(until) - 1, minutes - today) })
		{
			if (part > 0.0)
			{
				if (!screen.TryGetValue(day, out Dictionary<string, double>? apps))
				{
					screen[day] = apps = new Dictionary<string, double>(StringComparer.Ordinal);
				}
				apps[key] = apps.GetValueOrDefault(key) + part;
			}
		}
	}

	// A day's screen time, the longest first, with the stretch that is still going on. back: 0 is today.
	internal static List<ScreenView.Used> ScreenOf(DateTime now, int back)
	{
		lock (Gate)
		{
			int day = DayOf(now) - back;
			Dictionary<string, double> apps = new Dictionary<string, double>(_book.Screen.GetValueOrDefault(day) ?? new Dictionary<string, double>(), StringComparer.Ordinal);
			if (_front != null && !_away && _loaded)
			{
				Dictionary<int, Dictionary<string, double>> on = new Dictionary<int, Dictionary<string, double>> { [day] = apps };
				CountDay(on, _front, Math.Clamp((Environment.TickCount64 - _frontMs) / 60000.0, 0.0, 240.0), now);
			}
			return apps.OrderByDescending(a => a.Value).Select(a => new ScreenView.Used(a.Key, _shelf.ByKey.TryGetValue(a.Key, out AppEntry? e) ? e.Name : _book.Apps.TryGetValue(a.Key, out Entry? had) ? had.Name : a.Key.Substring(a.Key.IndexOf(':') + 1), a.Value)).ToList();
		}
	}

	internal static void ForgetScreen()
	{
		lock (Gate)
		{
			_book.Screen.Clear();
			_frontMs = Environment.TickCount64;
			_dirty = true;
		}
		Save(now: true);
	}

	private static Entry Of(string key)
	{
		if (!_book.Apps.TryGetValue(key, out Entry? e))
		{
			_book.Apps[key] = e = new Entry { Name = _shelf.ByKey.TryGetValue(key, out AppEntry? a) ? a.Name : key.Substring(key.IndexOf(':') + 1) };
		}
		return e;
	}

	internal static int DayOf(DateTime local) => (int)(local.Date.Ticks / TimeSpan.TicksPerDay);

	internal static int PartOf(DateTime local) => local.Hour / 3 + (local.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? 8 : 0);

	// A new day of use: everything learned before it counts a little less.
	private static void Day(DateTime at)
	{
		int day = DayOf(at);
		int part = PartOf(at);
		if (_book.Day != day)
		{
			_book.Day = day;
			_book.Seen++;
			Trim(_book.Screen, day);
			Fade(_book, Math.Pow(0.5, 1.0 / HalfLifeDays));
			_book.Used += 1.0;
		}
		int mark = day * Parts + part;
		if (_book.Mark != mark)
		{
			_book.Mark = mark;
			_book.Days[part] += 1.0;
		}
	}

	// The two weeks of screen time that are kept: the newest fourteen days there are, whatever date the PC has. One with an empty battery
	// starts with any, and must not throw the others away. Days after today go only when the days before it bear the date out.
	internal static void Trim(Dictionary<int, Dictionary<string, double>> screen, int day)
	{
		int near = screen.Keys.Count(d => d >= day - 13 && d < day), ahead = screen.Keys.Count(d => d > day);
		foreach (int old in screen.Keys.Where(d => d > day && near > ahead).Concat(screen.Keys.Where(d => d <= day || near <= ahead).OrderByDescending(d => d).Skip(14)).ToArray())
		{
			screen.Remove(old);
		}
	}

	private static void Fade(Book b, double f)
	{
		b.Used *= f;
		for (int i = 0; i < Parts; i++)
		{
			b.Days[i] *= f;
		}
		foreach (string key in b.Apps.Keys.ToArray())
		{
			Entry e = b.Apps[key];
			e.Used *= f;
			e.Turns *= f;
			e.Minutes *= f;
			for (int i = 0; i < Parts; i++)
			{
				e.Days[i] *= f;
			}
			if (e.Used < 0.05)
			{
				b.Apps.Remove(key);
			}
		}
		Thin(b.Next, f);
		Thin(b.Picks, f);
		foreach (string key in b.Pages.Keys.ToArray())
		{
			if ((b.Pages[key] *= f) < 0.05)
			{
				b.Pages.Remove(key);
			}
		}
		foreach (string key in b.Quiet.Where(q => q.Value <= b.Seen).Select(q => q.Key).ToArray())
		{
			b.Quiet.Remove(key);
		}
	}

	private static void Thin(Dictionary<string, Dictionary<string, double>> map, double f)
	{
		foreach (string from in map.Keys.ToArray())
		{
			Dictionary<string, double> to = map[from];
			foreach (string key in to.Keys.ToArray())
			{
				if ((to[key] *= f) < 0.05)
				{
					to.Remove(key);
				}
			}
			if (to.Count == 0)
			{
				map.Remove(from);
			}
		}
	}

	private static void Add(Dictionary<string, Dictionary<string, double>> map, string from, string to, double weight)
	{
		if (!map.TryGetValue(from, out Dictionary<string, double>? list))
		{
			map[from] = list = new Dictionary<string, double>(StringComparer.Ordinal);
		}
		list[to] = list.GetValueOrDefault(to) + weight;
	}

	// ----- questions

	internal static int DaysLearned
	{
		get
		{
			lock (Gate)
			{
				return _book.Seen;
			}
		}
	}

	internal static T Ask<T>(Func<Book, T> read)
	{
		lock (Gate)
		{
			return read(_book);
		}
	}

	internal static void Tell(Action<Book> change)
	{
		lock (Gate)
		{
			change(_book);
			_dirty = true;
		}
		Save(now: true);
	}

	// 0 to 1: on how many of the days the program is used around this hour. The hours next to it count half, the other kind
	// of day a third, and a little doubt is added while few days are known.
	internal static double Chance(Book b, string key, int part)
	{
		if (!b.Apps.TryGetValue(key, out Entry? e))
		{
			return 0.0;
		}
		double used = 0.0, days = 1.0;
		int slot = part % 8, kind = part / 8;
		for (int near = -1; near <= 1; near++)
		{
			for (int k = 0; k < 2; k++)
			{
				double w = (near == 0 ? 1.0 : 0.5) * (k == kind ? 1.0 : 0.35);
				int i = (slot + near + 8) % 8 + k * 8;
				used += w * e.Days[i];
				days += w * b.Days[i];
			}
		}
		return Math.Clamp(used / days, 0.0, 1.0);
	}

	internal static double Chance(string key, DateTime at) => Ask(b => Chance(b, key, PartOf(at)));

	// 0 to 1: how often this one comes next after the one in front.
	internal static double Follows(string? front, string key)
	{
		if (front == null)
		{
			return 0.0;
		}
		return Ask(b => b.Next.TryGetValue(front, out Dictionary<string, double>? to) && to.TryGetValue(key, out double w) ? w / (to.Values.Sum() + 2.0) : 0.0);
	}

	// The programs that are in use at this hour on most days, the surest first.
	internal static List<string> Usual(DateTime at, int max = 6)
	{
		int part = PartOf(at);
		return Ask(b => b.Seen < EnoughDays ? new List<string>() : b.Apps.Where(a => a.Value.Used >= 3.0)
			.Select(a => (a.Key, Chance: Chance(b, a.Key, part))).Where(a => a.Chance >= 0.5)
			.OrderByDescending(a => a.Chance).ThenByDescending(a => b.Apps[a.Key].Turns).Take(max).Select(a => a.Key).ToList());
	}

	// ----- search

	internal const int PickLetters = 12;

	private static string Letters(string typed) => SearchText.Fold(typed.Trim());

	// A result was opened after these letters: it is meant by them, and a little by the letters before.
	internal static void Picked(string typed, string id)
	{
		string q = Letters(typed);
		if (!On || q.Length == 0 || q.Length > 40)
		{
			return;
		}
		lock (Gate)
		{
			for (int n = Math.Min(q.Length, PickLetters); n >= 1; n--)
			{
				Add(_book.Picks, q.Substring(0, n), id, n == Math.Min(q.Length, PickLetters) ? 1.0 : n >= 2 ? 0.5 : 0.25);
			}
			_dirty = true;
		}
		Save();
	}

	// The result these letters meant most of the times, once that happened more than once.
	internal static string? Meant(string typed)
	{
		if (!On)
		{
			return null;
		}
		string q = Letters(typed);
		if (q.Length == 0)
		{
			return null;
		}
		return Ask(b =>
		{
			for (int n = Math.Min(q.Length, PickLetters); n >= Math.Min(2, q.Length); n--)
			{
				if (b.Picks.TryGetValue(q.Substring(0, n), out Dictionary<string, double>? to))
				{
					KeyValuePair<string, double> best = to.MaxBy(x => x.Value);
					return best.Value >= 1.4 && best.Value >= to.Values.Sum() * 0.6 ? best.Key : null;
				}
			}
			return null;
		});
	}

	// ----- settings pages

	internal static void Page(string id)
	{
		if (!On || id is "home" or "recent" or "search")
		{
			return;
		}
		lock (Gate)
		{
			_book.Pages[id] = _book.Pages.GetValueOrDefault(id) + 1.0;
			_dirty = true;
		}
		Save();
	}

	internal static List<string> Pages(int max) => Ask(b => b.Pages.Where(p => p.Value >= 1.5).OrderByDescending(p => p.Value).Take(max).Select(p => p.Key).ToList());

	// ----- checks (--looktest)

	// What is counted for each program in a book of its own, with a clock of its own: what has the clock in milliseconds, the time and the book.
	internal static Dictionary<string, double> QaCounted(DateTime from, Action<Action<string, int>, Action<bool, int, int, ShellClock.Mode>> what)
	{
		lock (Gate)
		{
			(Book book, string? front, long frontMs, bool away, string? left, long leftMs, bool slept, bool plays, bool loaded, bool dirty) = (_book, _front, _frontMs, _away, _left, _leftMs, _slept, _plays, _loaded, _dirty);
			(_book, _front, _frontMs, _away, _left, _leftMs, _slept, _plays, _loaded) = (new Book(), null, 1000000L, false, null, 0L, false, false, true);
			try
			{
				what((key, s) => Turn(key, 1000000L + s * 1000L, from.AddSeconds(s)), (gone, s, idle, mode) => Away(gone, 1000000L + s * 1000L, from.AddSeconds(s), idle * 1000L, mode));
				return _book.Screen.Values.SelectMany(d => d).GroupBy(d => d.Key).ToDictionary(g => g.Key, g => Math.Round(g.Sum(d => d.Value) * 60.0, 3));
			}
			finally
			{
				(_book, _front, _frontMs, _away, _left, _leftMs, _slept, _plays, _loaded, _dirty) = (book, front, frontMs, away, left, leftMs, slept, plays, loaded, dirty);
			}
		}
	}

	internal static (bool Ok, string Note) Qa()
	{
		Book kept;
		lock (Gate)
		{
			kept = _book;
			_book = new Book();
			_front = null;
		}
		bool loaded = _loaded;
		bool? on = QaOn;
		_loaded = true;
		QaOn = true;
		List<string> bad = new List<string>();
		void Must(string what, bool ok)
		{
			if (!ok)
			{
				bad.Add(what);
			}
		}
		try
		{
			// three working weeks: mail in the morning, then the browser and chat; music only in the evening
			DateTime day = new DateTime(2026, 6, 1, 10, 0, 0);
			long ms = 1000000;
			for (int d = 0; d < 21; d++)
			{
				DateTime at = day.AddDays(d);
				if (at.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
				{
					continue;
				}
				foreach (string k in new[] { "exe:mail.exe", "exe:web.exe", "exe:chat.exe", "exe:web.exe", "exe:chat.exe" })
				{
					Turn(k, ms += 60000, at);
				}
				Turn("exe:web.exe", ms += 60000, at.AddHours(11));
				Turn("exe:music.exe", ms += 60000, at.AddHours(11));
				if (d == 0)
				{
					Turn("exe:once.exe", ms += 60000, at.AddHours(11));
				}
			}
			DateTime morning = new DateTime(2026, 6, 23, 10, 30, 0), evening = new DateTime(2026, 6, 23, 21, 30, 0);
			List<string> am = Usual(morning), pm = Usual(evening);
			Must("mornings: " + string.Join(",", am), am.Contains("exe:mail.exe") && am.Contains("exe:chat.exe") && !am.Contains("exe:music.exe"));
			Must("evenings: " + string.Join(",", pm), pm.Contains("exe:music.exe") && !pm.Contains("exe:mail.exe") && !pm.Contains("exe:once.exe"));
			Must("what follows", Follows("exe:web.exe", "exe:chat.exe") > 0.5 && Follows("exe:chat.exe", "exe:mail.exe") < 0.1);
			Must("minutes", Ask(b => b.Apps["exe:web.exe"].Minutes) > 10.0);
			Must("days", DaysLearned == 15);
			// letters: once is chance, twice is a habit, and a change of mind wins in the end
			Picked("vs", "code");
			Must("one pick", Meant("vs") == null);
			Picked("VS", "code");
			Must("two picks", Meant("vs") == "code" && Meant("vsc") == "code" && Meant("x") == null);
			for (int i = 0; i < 6; i++)
			{
				Picked("vs", "studio");
			}
			Must("change of mind", Meant("vs") == "studio");
			// names: updates, web apps and packaged apps
			Must("version folder", KeyFor(@"C:\a\app-1.0.9\Discord.exe", null) == "exe:discord.exe");
			Must("web app", KeyFor(@"C:\x\chrome.exe", "Chrome._crx_abcdefghijabcdef") == KeyFor(@"C:\x\chrome_proxy.exe", null, " --profile-directory=\"P\" --app-id=abcdefghkkkkkkkkkkkkkkkkijabcdef"));
			Must("packaged", KeyFor(@"C:\x\app\Claude.exe", "Claude_x!Claude") == "app:claude_x!claude" && KeyFor(null, "Microsoft.Office.EXCEL.EXE.15") == "exe:excel.exe" && KeyFor(null, @"{G}\VS\RevoUnin.exe") == "exe:revounin.exe");
			Must("explorer", KeyFor(@"C:\Windows\explorer.exe", null) == KeyFor(null, "Microsoft.Windows.Explorer"));
			string text = Write();
			Must("file " + text.Length, text.Length < 6000 && Read(text) is Book b2 && b2.Apps.Count == 5 && b2.Seen == 15);
		}
		finally
		{
			lock (Gate)
			{
				_book = kept;
				_front = null;
			}
			_loaded = loaded;
			QaOn = on;
		}
		return (bad.Count == 0, bad.Count == 0 ? "hours, days, what follows, letters, names" : string.Join(" | ", bad));
	}
}
