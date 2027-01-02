#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

namespace Win81Layer;

// The first notification of a program. Measured in test machines, without one exception: whoever makes the program's key below Windows'
// "Notifications\Settings" shows it. Windows decides 40 ms after it was sent and makes the key in that moment; what wakes us comes from that, so
// then it is too late whatever is written. Therefore:
//
//   Before it   While they are ours every program Windows can hear from has its key from us, also if it has never sent anything.
//   New ones    We are told of new names where programs are seen first (NoticesPlace) and make the key in the same moment.
//   Whose       The key was made by us: ours, with card and sound, like every other. By Windows: Windows', always; only in our list, and nobody
//               looks whether its banner is there, for that can stand in Windows' queue for half a minute. The next one is ours.
//   Never told  Windows shows nothing of a program that is written down nowhere, and tells nobody: in our list when we look the next time.
//
// What is written and how it is given back: NoticesSwitch. The times stand here and nowhere else (milliseconds).
internal static class NoticesFirst
{
	internal static readonly int[] PackageAt = { 0, 300, 1000, 3000 };   // after a package was installed: its name comes into Windows' book a little later

	internal const int ToldAfter = 2000;   // as old as this and Windows has written nothing below its key: nobody was told

	internal const int Undecided = 200;   // older than this when we take the programs: Windows has decided about it (it tells us after 55 to 115)

	// A program Windows knows already, and just while it is taken or given back: then it has to be looked at whether Windows shows this one.
	internal static readonly int[] Before = { 100, 300, 600, 1000 };   // Windows' banner there: only the list. Not there after the last look: ours comes.

	internal static readonly int[] After = { 1500, 2500 };   // ... and if Windows' comes after all, ours leaves

	internal static readonly int[] AfterSignIn = { 4000, 6000 };   // in the first two minutes Windows is late

	internal static readonly TimeSpan SignIn = TimeSpan.FromMinutes(2.0);

	internal static readonly TimeSpan OthersFor = TimeSpan.FromSeconds(7.0);   // a banner that is there can be that of a program left to Windows: then ours shows
}

internal sealed partial class NoticesWatch
{
	private readonly Dictionary<string, long> _windows = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);   // Windows had made its key: what came until then is Windows'

	private readonly HashSet<string> _names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // seen at one of the places (its own lock)

	private readonly Dictionary<string, long> _decided = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);   // the last one Windows had written down when we took it

	private long _tookAt;

	private IDisposable? _comes, _package;

	// Those Windows knows first: they send. Then the icons of the tray, the book, what is written down for notifications, and at last the Start menu.
	private void TakeAll()
	{
		_times.Clear();
		_windows.Clear();
		_decided.Clear();
		_tookAt = Time;
		lock (_names)
		{
			_names.Clear();
		}
		foreach (string p in NoticesSwitch.Changed(_times))
		{
			Beat();
			NoticeKey key = NoticesSwitch.Read(p);
			_sent[p] = key.Added;
			if (_tookAt - key.Added < TimeSpan.TicksPerSecond)
			{
				_decided[p] = key.Added;
			}
			if (WhoNow(p, in key).By == NoticeOwner.Ours && NoticesSwitch.Take(p))
			{
				_mine.Add(p);
			}
		}
		int known = _mine.Count, more = TakeThese(_w.Names(NoticesPlace.Tray)) + TakeThese(Senders()) + TakeThese(_w.Names(NoticesPlace.Registered));
		_w.Log($"taken: {known} of {_times.Count} programs, and {more} before their first");
		Do("the Start menu", delegate
		{
			if (_state == NoticesState.Ours && TakeThese(_w.Names(NoticesPlace.Menu)) is > 0 and int n)
			{
				_w.Log($"... and {n} of the Start menu");
			}
		});
	}

	// Programs that have no key yet. Returns how many have one from us now.
	private int TakeThese(IEnumerable<string> programs)
	{
		int n = 0;
		foreach (string p in programs)
		{
			Beat();
			bool had;
			lock (_names)
			{
				had = !_names.Add(p);
			}
			if (!had && !_times.ContainsKey(p) && !_mine.Contains(p) && WhoNow(p, default).By == NoticeOwner.Ours && NoticesSwitch.Take(p, out bool made))
			{
				Taken(p, made);
				n++;
			}
		}
		return n;
	}

	private List<string> Senders()
	{
		try
		{
			using NoticesBook? book = _w.Book(out _);
			return book?.Senders() ?? new List<string>();
		}
		catch (System.IO.IOException)
		{
			return new List<string>();   // (the next time; until then its first one can be Windows')
		}
	}

	// It is ours from this moment on. When the key was there before us, what has come until now is Windows'.
	private void Taken(string p, bool made)
	{
		_mine.Add(p);
		if (!made)
		{
			_windows[p] = NoticesSwitch.Since(p).From;
		}
	}

	// One we did not hold yet has just sent something.
	private void TakeNew(string p)
	{
		if (!_mine.Contains(p) && NoticesSwitch.Take(p, out bool made))
		{
			Taken(p, made);
			_w.Log(p + (made ? " is new, and ours from its first one" : " is new: its first one is Windows'"));
		}
	}

	// A new name at one of the places. On the thread that was told, past everything that waits in the row: the message of a new icon can come 30 ms
	// later. Nothing of the engine is changed here; its own part follows in the row.
	private void Comes(NoticesPlace where, string? which)
	{
		if (_over || _state != NoticesState.Ours)
		{
			return;
		}
		if (where == NoticesPlace.Package)
		{
			Do("a package", () => Package(0));
			return;
		}
		foreach (string p in which != null ? new[] { which } : _w.Names(where))
		{
			lock (_names)
			{
				if (!_names.Add(p))
				{
					continue;
				}
			}
			if (NoticesRules.Who(p, default, _c).By != NoticeOwner.Ours || NoticesSwitch.Read(p).There || !NoticesSwitch.Take(p, out bool made))
			{
				continue;   // (one that has a key already is no new one)
			}
			Do("a new program", delegate
			{
				if (_state == NoticesState.Ours && !_mine.Contains(p))
				{
					Taken(p, made);
					WhoNow(p, default);
				}
			});
		}
	}

	private void Package(int look)
	{
		_package?.Dispose();
		_package = null;
		if (_state != NoticesState.Ours)
		{
			return;
		}
		if (TakeThese(Senders()) is > 0 and int n)
		{
			_w.Log($"installed: {n} taken before their first");
		}
		if (++look < NoticesFirst.PackageAt.Length)
		{
			_package = After(NoticesFirst.PackageAt[look] - NoticesFirst.PackageAt[look - 1], "a package", () => Package(look));
		}
	}

	// --- whose one is that has come ---

	private NoticeWhose Whose(NoticeRow row, in NoticeKey key)
	{
		if (_state == NoticesState.Late)
		{
			return NoticeWhose.Look;
		}
		if (_windows.TryGetValue(row.Program, out long until) && row.Arrival <= until)
		{
			return NoticeWhose.Windows;
		}
		(long from, long to) = NoticesSwitch.Since(row.Program);
		long told = System.Threading.Interlocked.Read(ref _toldAt);
		if (row.Arrival < _tookAt)
		{
			// (it was there before they were ours, and nobody told us: Windows had decided if it had written it down)
			told = _decided.TryGetValue(row.Program, out long last) && last >= row.Arrival - 30L * TimeSpan.TicksPerMillisecond ? 0L : Math.Max(told, from);
		}
		// (made by us: Windows had not decided yet when it was made, whatever the clock says)
		return NoticesRules.Whose(key.Note == NoticesSwitch.New ? Math.Min(from, row.Arrival) : from, to, row.Arrival, told);
	}

	// Nobody was told of this one: Windows writes the time of each below the program's key, and here it has not.
	private bool Untold(NoticeRow row, in NoticeKey key) => _state == NoticesState.Ours && key.Added < row.Arrival - TimeSpan.TicksPerSecond && (Time - row.Arrival) / TimeSpan.TicksPerMillisecond > NoticesFirst.ToldAfter;

	// --- just while a program is taken or given back, or after Windows' service began anew: does Windows show it? ---

	private sealed class Searched
	{
		internal readonly Notice Notice;

		internal readonly NoticeRef Ref;

		internal readonly DateTimeOffset From;

		internal int Step;

		internal Searched(Notice n, NoticeRef r, DateTimeOffset from) => (Notice, Ref, From) = (n, r, from);
	}

	private readonly List<Searched> _looks = new List<Searched>();

	private DateTimeOffset _windowsAt;   // a program left to Windows sent something

	private void LookFor(Searched s)
	{
		_looks.Add(s);
		int[] all = NoticesFirst.Before.Concat(NoticesFirst.After).Concat(_w.SignedIn < NoticesFirst.SignIn ? NoticesFirst.AfterSignIn : Array.Empty<int>()).ToArray();
		Next();

		void Next() => After(all[s.Step] - (_w.Now - s.From).TotalMilliseconds, "is it there", delegate
		{
			if (!_looks.Contains(s))
			{
				return;
			}
			bool ours = s.Step >= NoticesFirst.Before.Length;
			if (_w.WindowsShowsOne())
			{
				_looks.Remove(s);
				_w.Log($"{s.Notice.Program}: Windows shows this one" + (ours ? ", ours leaves" : ""));
				if (ours)
				{
					TakeAway(s.Notice.Id);
				}
				return;
			}
			if (++s.Step == NoticesFirst.Before.Length)
			{
				Place(s.Notice, s.Ref);
			}
			if (s.Step >= all.Length)
			{
				_looks.Remove(s);
				return;
			}
			Next();
		});
	}
}
