#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;

namespace Win81Layer;

// The engine of our notifications: hears from Windows that something came, takes its text from Windows' book and hands it to the screen.
//
// Everything that changes something runs in one row (Do), on a pool thread, one after the other. What others read are finished pictures of it that
// never change (Publish). At rest there is nothing: no timer, no thread, no window; two waits in the system's own pool.
internal sealed partial class NoticesWatch : NoticesEngine
{
	private readonly NoticesWorld _w;

	private readonly bool _safe;

	private NoticesWatch(NoticesWorld world, bool safe)
	{
		(_w, _safe) = (world, safe);
		_c = NoticesChoices.Of(world.Settings, null);
		_state = _c.On ? NoticesState.Waiting : NoticesState.Windows;   // (known at once: a focus mode that goes on after a restart asks for it)
	}

	// The one of this launcher. Begun after the bars are there.
	internal static NoticesWatch? Current { get; private set; }

	internal static NoticesWatch Begin(bool safe, NoticesWorld? world = null)
	{
		NoticesWatch w = new NoticesWatch(world ?? new NoticesWindows(), safe);
		Current = w;
		w.Do("begin", delegate
		{
			// (a launcher that was started again after Windows' service did the same: it cannot know, so it is written down for this sign-in)
			long late = NoticesSwitch.Number("Late");
			w._late = late != 0L && Math.Abs(late - w.SignInAt) < 10L * TimeSpan.TicksPerSecond;
			w.Consider();
		});
		return w;
	}

	// Everything back at once, on the calling thread, and nothing is taken after it: the first step of every end.
	internal static int End()
	{
		if (Current is NoticesWatch w)
		{
			w._over = true;
		}
		return NoticesSwitch.End();
	}

	// (the tests: as if the process was gone)
	internal void Close()
	{
		_over = true;
		Do("close", Deaf);
		Current = ReferenceEquals(Current, this) ? null : Current;
	}

	private volatile bool _over;

	// --- one after the other ---

	private readonly Queue<(string What, Action Act)> _jobs = new Queue<(string, Action)>();

	private bool _busy, _runs;   // the row has something in it; one of it runs just now

	private long _beatAt;   // when the one that runs began, or has last done something more

	private void Beat() => Interlocked.Exchange(ref _beatAt, _w.Now.UtcTicks);

	private bool _changed;

	private void Do(string what, Action act)
	{
		lock (_jobs)
		{
			_jobs.Enqueue((what, act));
			if (_busy)
			{
				return;
			}
			_busy = true;
		}
		_w.Run(Work);
	}

	private void Work()
	{
		while (true)
		{
			(string What, Action Act) job;
			lock (_jobs)
			{
				if (!_jobs.TryDequeue(out job))
				{
					_busy = false;
					return;
				}
				_runs = true;
				Beat();
			}
			Watch(job.What, Patience);
			Try(job.What, job.Act);
			lock (_jobs)
			{
				_runs = false;
			}
			_watch?.Dispose();
			_watch = null;
			if (_hung)
			{
				Try("it goes on", Unstuck);
			}
			Sift();
			if (_changed)
			{
				_changed = false;
				Publish();
				Notices.Tell();
			}
			if (Leaves != _leaves)
			{
				bool first = _leaves == null;
				_leaves = Leaves;
				if (!first || _c.On)
				{
					_w.Quiets(Leaves);   // (while Windows has them nothing has moved by our start: what the user did with Windows' quiet since stays)
				}
			}
		}
	}

	private void Try(string what, Action act)
	{
		try
		{
			act();
		}
		catch (Exception ex)
		{
			_w.Log($"{what}: {ex.GetType().Name} 0x{ex.HResult:X8}");   // (its words could be those of a notification)
		}
	}

	// --- something in the row does not come back ---

	// A file on a disk that sleeps, a question to another program: while something like that is waited for nobody would show anything. So whoever runs
	// has this long; after it, past the row, everything goes back to Windows, and nothing is taken until that one is done. Only while one runs.
	internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(3.0);

	private IDisposable? _watch;

	private volatile bool _hung;

	private DateTimeOffset _hungAt;

	private readonly object _giving = new object();

	private void Watch(string what, TimeSpan rest) => _watch = _w.After(rest, delegate
	{
		lock (_giving)
		{
			lock (_jobs)
			{
				if (!_runs)
				{
					return;
				}
				TimeSpan left = Patience - TimeSpan.FromTicks(Math.Clamp(_w.Now.UtcTicks - Interlocked.Read(ref _beatAt), 0L, Patience.Ticks));
				if (left > TimeSpan.Zero)
				{
					Watch(what, left);   // (many programs are taken one after the other: it goes on)
					return;
				}
				_hung = true;
				NoticesSwitch.Bar();
			}
			NoticesSwitch.Back();
		}
		_w.Log(what + " does not come back: Windows has them until it does");
		Notices.Tell();
	});

	private void Unstuck()
	{
		lock (_giving)
		{
			_hung = false;
			NoticesSwitch.Unbar();
		}
		_changed = true;
		if (_over)
		{
			return;
		}
		if (_hungAt != default && _w.Now - _hungAt < TimeSpan.FromMinutes(10.0))
		{
			_notBefore = _w.Now + TimeSpan.FromMinutes(1.0);   // (not in and out all the time)
		}
		_hungAt = _w.Now;
		if (Having)
		{
			Leave(NoticesState.Waiting);
		}
		Consider();
	}

	// What can take its time is asked beside the row: a short while is waited for it, and if it comes later "late" gets it, in the row (null: nothing came).
	// A few that hang are enough: then the next ones are not asked at all.
	private const int MostBeside = 4;

	private int _beside;

	private bool Beside<T>(Func<T?> ask, out T? got, Action<T?> late) where T : class
	{
		got = null;
		if (_beside >= MostBeside)
		{
			return false;
		}
		_beside++;
		bool there = _w.Beside(ask, out got, t => Do("it came late", delegate
		{
			_beside--;
			late(t);
		}));
		if (there)
		{
			_beside--;
		}
		return there;
	}

	private IDisposable After(double ms, string what, Action act) => _w.After(TimeSpan.FromMilliseconds(ms), () => Do(what, act));

	private long Time => _w.Now.ToFileTime();

	private long SignInAt => _w.SignedIn == TimeSpan.MaxValue ? -1L : Time - _w.SignedIn.Ticks;

	// --- who has them at the moment ---

	private volatile NoticesChoices _c;

	private volatile NoticesState _state;

	internal override NoticesState State => _hung && Having ? NoticesState.Waiting : _state;

	private bool Having => _state is NoticesState.Ours or NoticesState.Late;

	// A focus mode asks us for quiet, and not Windows.
	private bool Leaves => _c.On && _state is NoticesState.Ours or NoticesState.Late or NoticesState.Waiting && !_w.Settings.NoticesQuietWindows;

	private bool? _leaves;   // nothing: not told yet

	private bool _failed, _late, _alive, _asked, _locked;

	private int _unwatched;

	private DateTimeOffset _notBefore;

	private IDisposable? _again, _written, _anew, _session;

	internal override Task<bool> UseOurs(bool on)
	{
		TaskCompletionSource<bool> done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		if (!on)
		{
			NoticesSwitch.Back();   // (at once, whatever else is waiting)
			if (_hung)
			{
				_w.Save(static s => s.OwnNotices = false);   // (nobody knows when the row goes on)
			}
		}
		Do("switch", delegate
		{
			try
			{
				_w.Save(s => s.OwnNotices = on);
				_failed = false;
				_notBefore = default;
				_left.Clear();
				Consider();
			}
			finally
			{
				done.TrySetResult(on ? _state is NoticesState.Ours or NoticesState.Late or NoticesState.Waiting : _state == NoticesState.Windows);
			}
		});
		return done.Task;
	}

	// The one place where it is decided who has them. Everything that could make a difference comes by here.
	private void Consider()
	{
		if (_over)
		{
			return;
		}
		NoticesChoices c = NoticesChoices.Of(_w.Settings, _c);
		_changed |= !ReferenceEquals(c, _c);
		_c = c;
		if (c.On && !_safe)
		{
			_session ??= _w.Session(Locked);
		}
		else
		{
			Deaf();
		}
		NoticesState want = Want();
		if (want is NoticesState.Ours or NoticesState.Late)
		{
			if (!Having)
			{
				Take(want);
			}
			else if (want != _state)
			{
				Become(want);
			}
		}
		else if (Having)
		{
			Leave(want);
		}
		else
		{
			Become(want);
		}
		QuietChanged();
	}

	private NoticesState Want()
	{
		if (!_c.On)
		{
			return NoticesState.Windows;
		}
		if (_failed)
		{
			return NoticesState.Failed;
		}
		if (_safe)
		{
			return NoticesState.Waiting;
		}
		if (NoticesSwitch.OffInWindows())
		{
			return NoticesState.OffInWindows;
		}
		if (!_w.Unlocked)
		{
			_locked = true;
			return NoticesState.Waiting;
		}
		if (Having)
		{
			return _unwatched >= 2 ? NoticesState.Waiting : _late ? NoticesState.Late : NoticesState.Ours;
		}
		if (!_w.Watched)
		{
			return NoticesState.Waiting;
		}
		if (_w.Now < _notBefore)
		{
			Again(_notBefore - _w.Now);
			return NoticesState.Waiting;
		}
		using (NoticesBook? book = _w.Book(out NoticesBook.Found found))
		{
			if (found == NoticesBook.Found.Busy)
			{
				Again(TimeSpan.FromSeconds(3.0));
				return NoticesState.Waiting;
			}
			if (book == null)
			{
				return NoticesState.Unknown;
			}
		}
		if (!_alive)
		{
			// The shell has to have answered once since the last time everything was given back.
			if (!_asked)
			{
				_asked = Notices.Ask(() => Do("alive", delegate
				{
					(_asked, _alive) = (false, true);
					Consider();
				}));
			}
			return NoticesState.Waiting;
		}
		return _late ? NoticesState.Late : NoticesState.Ours;
	}

	private void Again(TimeSpan time)
	{
		_again?.Dispose();
		_again = _w.After(time + TimeSpan.FromMilliseconds(20.0), () => Do("again", Consider));
	}

	private void Become(NoticesState s)
	{
		if (_state != s)
		{
			_w.Log($"{_state} -> {s}");
			_state = s;
			_changed = true;
		}
	}

	private void Deaf()
	{
		_written?.Dispose();
		_anew?.Dispose();
		_session?.Dispose();
		_presence?.Dispose();
		_again?.Dispose();
		_comes?.Dispose();
		_package?.Dispose();
		(_written, _anew, _session, _presence, _again, _comes, _package) = (null, null, null, null, null, null, null);
	}

	// From here on they are ours.
	private void Take(NoticesState as_)
	{
		NoticesSwitch.Allow();
		if (NoticesSwitch.Stopped)
		{
			Become(NoticesState.Waiting);   // (this launcher is about to end)
			return;
		}
		NoticesSwitch.Warm();
		_unwatched = 0;
		_around = null;
		_written ??= _w.Written(Heard, Unheard);   // (first this: what comes from here on is heard)
		if (_written == null)
		{
			_w.Log("nobody can tell us what comes: Windows keeps them");
			Become(NoticesState.Waiting);
			Again(TimeSpan.FromSeconds(3.0));
			return;
		}
		if (as_ == NoticesState.Ours)
		{
			_comes ??= _w.Comes(Comes);
		}
		Service();
		try
		{
			CatchUp();
		}
		catch (System.IO.IOException)
		{
			Become(NoticesState.Waiting);
			Again(TimeSpan.FromSeconds(3.0));
			return;
		}
		Become(as_);
		NoticesSwitch.Keep("Taken", Time);
		if (as_ == NoticesState.Ours)
		{
			TakeAll();
		}
		Look();
		Free(atOnce: true);
		if (NoticesSwitch.Number("Told") == 0L)
		{
			Hand(new Notice
			{
				Id = FirstWord + ++_made, Kind = NoticeKind.Shell, ProgramName = Brand.Name, Title = "Notifications are ours now", When = _w.Now, Silent = true, Stays = true, Answers = true, Way = NoticeWay.Place,
				Lines = new[] { "They look like the rest of your desktop. Windows keeps its own list as before." },
				Buttons = new[] { new NoticeButton("OK"), new NoticeButton("Go back") }
			}, null);
		}
	}

	// Told when Windows' service for notifications begins anew. Where that cannot be watched it is tried again with every look (Ticked).
	private void Service() => _anew ??= _w.Anew(delegate
	{
		NoticesSwitch.Back();
		Do("service", delegate
		{
			if (!_late)
			{
				_w.Log("Windows' service for notifications began anew");
			}
			_late = true;
			NoticesSwitch.Keep("Late", SignInAt);
			if (Having)
			{
				Leave(NoticesState.Waiting);
			}
			Consider();
		});
	});

	// Windows' key cannot be listened to any more (it was thrown away and made anew): all back, and from the start.
	private void Unheard() => Do("deaf", delegate
	{
		if (_written == null || !Having)
		{
			return;
		}
		_w.Log("nobody tells us any more what comes");
		Leave(NoticesState.Waiting);
		Consider();
	});

	// From here on they are Windows' again. Why: what is wanted now.
	private void Leave(NoticesState why)
	{
		int n = NoticesSwitch.Back();
		_w.Log($"given back: {n} programs");
		_mine.Clear();
		_windows.Clear();
		_who.Clear();
		_alive = false;
		if (why is NoticesState.Windows or NoticesState.OffInWindows)
		{
			Clear();
			_held.Clear();
			_away.Clear();
			Notices.TakeAllAway();
		}
		_written?.Dispose();
		_comes?.Dispose();
		_package?.Dispose();
		(_written, _comes, _package) = (null, null, null);
		Become(why);
		_changed = true;

		void Clear()
		{
			_cards.Clear();
			_waiting.Clear();
			_looks.Clear();
			_kept.Clear();
			_presence?.Dispose();
			_presence = null;
		}
	}

	// The PC is locked, or somebody else has the screen: on the system's own thread, and the switches first. Windows shows them on its lock screen.
	private void Locked(bool locked)
	{
		if (!locked)
		{
			Do("unlocked", delegate
			{
				Consider();
				if (_c.On && !Having && !_w.Unlocked)
				{
					Again(TimeSpan.FromSeconds(1.5));   // (told before it counts)
				}
			});
			return;
		}
		NoticesSwitch.Back();
		Do("locked", delegate
		{
			if (!Having)
			{
				return;
			}
			_locked = true;
			foreach (NoticeRef r in _away)
			{
				_held.Add(r with { Why = NoticeHold.Away });
			}
			foreach (NoticeRef r in _cards.SelectMany(static c => c.Of).Where(r => _unseen.ContainsKey(r.Id) && !_held.Any(h => h.Id == r.Id)))
			{
				_held.Add(r with { Why = NoticeHold.Locked });
			}
			_away.Clear();
			_cards.Clear();
			_waiting.Clear();
			_looks.Clear();
			_kept.Clear();
			_presence?.Dispose();
			_presence = null;
			Notices.TakeAllAway();
			Leave(NoticesState.Waiting);
		});
	}

	// The existing slow tick of the shell (OnShellMaintenance), at most every 30 s. On the screen thread, so only a look at the clock.
	internal static void Tick()
	{
		long now = Environment.TickCount64;
		if (Current is NoticesWatch w && (w._c.On || SettingsStore.FastSnapshot.OwnNotices) && now - w._ticked >= 30000L)
		{
			w._ticked = now;
			w.Do("tick", w.Ticked);
		}
	}

	private long _ticked;

	internal void Ticked()
	{
		if (Having)
		{
			_unwatched = _w.Watched ? 0 : _unwatched + 1;
			Service();
			if (_state == NoticesState.Ours && NoticesSwitch.Stopped)
			{
				Leave(NoticesState.Waiting);   // (given back by another thread, and nobody has said why)
			}
		}
		Consider();
		if (_state == NoticesState.Late)
		{
			_toldAt = Time;
			Rows();   // nobody tells us of them any more
		}
	}

	internal static void Woke() => Current?.Do("woke", Current.Consider);

	// --- the programs ---

	private readonly Dictionary<string, (long At, bool Below)> _times = new Dictionary<string, (long, bool)>(StringComparer.OrdinalIgnoreCase);

	private readonly HashSet<string> _mine = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // we hold its switch

	private readonly HashSet<string> _left = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // the user switched it on again in Windows, and again: his

	private readonly Dictionary<string, long> _sent = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);   // when Windows says it sent something

	private readonly Dictionary<string, DateTimeOffset> _owed = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);   // ... and no text was found yet

	private readonly ConcurrentDictionary<string, NoticeWho> _who = new ConcurrentDictionary<string, NoticeWho>(StringComparer.OrdinalIgnoreCase);

	private NoticeWho WhoNow(string program, in NoticeKey key)
	{
		NoticeWho w = _left.Contains(program) && !NoticesKnown.IsFixed(program) && key.Enabled != 0u ? new NoticeWho(NoticeOwner.Windows, NoticeWhy.Chosen) : NoticesRules.Who(program, in key, _c);
		_who[program] = w;
		return w;
	}

	internal override NoticeWho Who(string program)
	{
		NoticeWho w = _who.TryGetValue(program, out NoticeWho known) ? known : NoticesRules.Who(program, default, _c);
		return w.By == NoticeOwner.Ours && !Having ? new NoticeWho(NoticeOwner.Windows, NoticeWhy.NotNow) : w;
	}

	// Another rule, or something learned: who is ours now, and who not any more.
	private void Sort(IEnumerable<string> programs)
	{
		if (_state != NoticesState.Ours)
		{
			_who.Clear();
			return;
		}
		foreach (string p in programs)
		{
			NoticeKey key = NoticesSwitch.Read(p);
			if (WhoNow(p, in key).By == NoticeOwner.Ours)
			{
				if (!_mine.Contains(p) && NoticesSwitch.Take(p))
				{
					_mine.Add(p);
				}
			}
			else if (_mine.Remove(p))
			{
				NoticesSwitch.Back(p);
				_windows.Remove(p);
			}
		}
	}

	// --- something was written below Windows' key for the programs ---

	private long _toldAt;

	private int _lookWaits;

	private IDisposable? _next;

	private DateTimeOffset _heardAt;

	private int _tries;

	private void Heard()
	{
		Interlocked.Exchange(ref _toldAt, Time);
		if (Interlocked.Exchange(ref _lookWaits, 1) == 0)
		{
			Do("look", delegate
			{
				Volatile.Write(ref _lookWaits, 0);
				_heardAt = _w.Now;
				_tries = 0;
				Look();
			});
		}
	}

	// First the switches, then the texts. What cannot be read yet is looked for again after 50 and 250 ms, and once more 1.5 s after the last word
	// from Windows: in a storm most of them are there only then.
	private void Look()
	{
		if (!Having || _over)
		{
			return;
		}
		if (_state == NoticesState.Ours && !Keys())
		{
			return;
		}
		bool any = Rows();
		_next?.Dispose();
		_next = null;
		double last = (_heardAt + TimeSpan.FromMilliseconds(1500.0) - _w.Now).TotalMilliseconds;
		if (_heardAt == default)
		{
			return;
		}
		if (last > 0.0)
		{
			double wait = !any && _tries < 2 ? _tries++ == 0 ? 50.0 : 200.0 : last;
			_next = After(Math.Min(wait, last), "look again", Look);
			return;
		}
		if (_owed.Count > 0)
		{
			DateTimeOffset old = _w.Now - TimeSpan.FromSeconds(5.0);
			foreach (string p in _owed.Where(o => o.Value <= old).Select(static o => o.Key).ToArray())
			{
				_w.Log($"{p} has sent something that is not in Windows' book");
				_owed.Remove(p);
			}
			if (_owed.Count > 0)
			{
				_next = After(5050.0 - (_w.Now - _owed.Values.Min()).TotalMilliseconds, "look for the rest", Look);
			}
		}
		if (_next == null)
		{
			_heardAt = default;
		}
	}

	// False: nothing is ours any more.
	private bool Keys()
	{
		foreach (string p in NoticesSwitch.Changed(_times))
		{
			if (NoticesSwitch.Stopped)
			{
				return false;   // given back by ourselves: whoever did it says why in a moment
			}
			NoticeKey key = NoticesSwitch.Read(p);
			if (_mine.Contains(p))
			{
				if (!key.Ours)
				{
					// The supervisor, the setup or the rescue page took the notes: they had a reason. Not again before a minute has passed.
					_w.Log("the notes were taken from outside");
					_notBefore = _w.Now + TimeSpan.FromSeconds(60.0);
					Leave(NoticesState.Waiting);
					Consider();
					return false;
				}
				if (NoticesSwitch.Check(p) == NoticesSwitch.Follow.Released)
				{
					_mine.Remove(p);
					_windows.Remove(p);
					if (key.There && key.Enabled != 0u && !key.Odd)
					{
						_left.Add(p);
					}
					key = NoticesSwitch.Read(p);
					WhoNow(p, in key);
					_w.Log($"{p} was changed in Windows: {_who[p].By}");
					_changed = true;
				}
			}
			else if (WhoNow(p, in key).By == NoticeOwner.Ours)
			{
				TakeNew(p);
			}
			if (key.Added > _sent.GetValueOrDefault(p))
			{
				_sent[p] = key.Added;
				_owed[p] = _w.Now;
			}
		}
		return true;
	}

	// --- the texts ---

	// What the page has changed in the settings counts from the next notification on.
	private void Renew()
	{
		NoticesChoices c = NoticesChoices.Of(_w.Settings, _c);
		_changed |= !ReferenceEquals(c, _c);
		_c = c;
	}

	private HashSet<(long Number, long Arrival)>? _known;   // handled already; null: this launcher has not looked yet

	private long _most, _lookedAt;   // the highest number there ever was, and when it was last looked

	// What is looked at are the last 400. When the newest of them goes (its program takes it back), older ones come into them again from below: those were
	// handled long ago. A number from down there is new only if it came after the last look: then the book itself is a new one and begins at 1 again.
	private bool IsNew(long number, long arrival) => !_known!.Contains((number, arrival)) && (number > _most - 400L || arrival > _lookedAt);

	private void Looked(List<(long Number, long Arrival)> recent)
	{
		if (recent.Count > 0)
		{
			long top = recent.Max(static r => r.Number);
			_most = top > _most || recent.Exists(r => r.Number <= _most - 400L && r.Arrival > _lookedAt) ? top : _most;
		}
		_lookedAt = Time;
	}

	private bool Rows()
	{
		try
		{
			return ReadRows();
		}
		catch (System.IO.IOException)
		{
			return false;   // (Windows is writing in it, for longer than we wait: the next look is set already)
		}
	}

	private bool ReadRows()
	{
		using NoticesBook? book = _w.Book(out NoticesBook.Found found);
		if (book == null)
		{
			if (found is NoticesBook.Found.Strange or NoticesBook.Found.Missing && Having)
			{
				Leave(NoticesState.Unknown);
			}
			return false;
		}
		List<(long Number, long Arrival)> recent = book.Recent();
		HashSet<(long, long)> there = recent.ToHashSet();
		bool any = false;
		_known ??= there;
		_around = null;
		List<NoticeRow> rows = new List<NoticeRow>();
		foreach ((long number, long arrival) in recent)
		{
			if (IsNew(number, arrival) && book.Row(number) is NoticeRow row && row.Arrival == arrival)
			{
				any = true;
				rows.Add(row);
			}
		}
		_known = there;   // (not before all of them are read)
		Looked(recent);
		int held = _held.Count;
		if (any)
		{
			Renew();
		}
		foreach (NoticeRow row in rows)
		{
			Beat();
			_owed.Remove(row.Program);
			try
			{
				Came(row);
			}
			catch (Exception ex)
			{
				_w.Log($"one of {row.Program}: {ex.GetType().Name} 0x{ex.HResult:X8}");
				if (CardOf(row.Id) == null && !_held.Exists(h => h.Id == row.Id))
				{
					Try("... and without its words", () => Came(row, bare: true));
				}
			}
		}
		TakenBack(book, recent, there);   // (after the new ones: one that takes the place of another has to find its card)
		if (held == 0 && _held.Count > 0)
		{
			QuietChanged();   // (from now on it is said why there are no cards)
		}
		return any;
	}

	// Since the launcher was last there, or since the PC was locked: what nobody has shown becomes one card.
	private void CatchUp()
	{
		using NoticesBook? book = _w.Book(out NoticesBook.Found found);
		if (book == null)
		{
			if (found == NoticesBook.Found.Busy)
			{
				throw new System.IO.IOException();   // (without this look nobody would ever say what was missed: nothing is taken, and it is tried again)
			}
			return;
		}
		List<(long Number, long Arrival)> recent = book.Recent();
		if (NoticesSwitch.Number("Taken") == 0L)
		{
			Learn(book.All());   // the first time ever: what these programs are like
		}
		long from = NoticesSwitch.Number("Seen"), to = NoticesSwitch.Number("Back");
		// What came just now is left for the look that follows when the switches are ours: Windows may not have decided about it.
		long undecided = Time - NoticesFirst.Undecided * TimeSpan.TicksPerMillisecond;
		HashSet<(long, long)> left = new HashSet<(long, long)>();
		bool first = _known == null;
		bool locked = _locked && !first;
		NoticeHold why = locked ? NoticeHold.Locked : NoticeHold.NotRunning;
		foreach ((long number, long arrival) in recent)
		{
			// (only what came between our last card and the moment Windows had them again. Later ones Windows has shown; on its lock screen nobody was there.)
			bool windows = NoticesRules.Whose(0L, to, arrival, 0L) == NoticeWhose.Windows;
			if (first ? from > 0L && arrival <= from : !IsNew(number, arrival))
			{
				continue;
			}
			if (arrival > undecided && windows)
			{
				left.Add((number, arrival));
				continue;
			}
			if (first && from == 0L)
			{
				continue;
			}
			if (!locked && windows)
			{
				continue;
			}
			if (book.Row(number) is not NoticeRow row || row.Arrival != arrival || Over(row))
			{
				continue;
			}
			NoticeKey key = NoticesSwitch.Read(row.Program);
			if (WhoNow(row.Program, in key).By == NoticeOwner.Windows)
			{
				continue;
			}
			NoticeRef r = new NoticeRef(row.Id, number, arrival, row.Program, NameOf(row.Program), why, _c.Through.Contains(row.Program));
			NoticeVerdict say = NoticesRules.Verdict(QuietIn(new NoticeNow { At = _w.Now, Locked = true }), new NoticeWho(NoticeOwner.Ours), _c.Rule(row.Program), r.Through, false, _c).Say;
			if (say != NoticeVerdict.Nothing)
			{
				_unseen[row.Id] = r;
				_changed = true;
				if (say != NoticeVerdict.ListOnly)
				{
					_held.Add(r);
				}
			}
		}
		_known = recent.Where(r => !left.Contains(r)).ToHashSet();
		Looked(recent);
		_locked = false;
	}

	private void Learn(List<NoticeRow> rows)
	{
		foreach (NoticeRow row in rows.Where(r => !r.Condensed && !NoticesKnown.IsFixed(r.Program)))
		{
			Beat();
			Try("learning about " + row.Program, delegate
			{
				(Notice n, NoticeSource s) = NoticesStore.Read(row, "", null, pictures: false);
				Learn(Ways(n, s), s);
			});
		}
	}

	// True: this program will be left to Windows from now on.
	private bool Learn(Notice n, NoticeSource s)
	{
		if (NoticesKnown.Trait(n, s.Live) is not NoticeTrait t || _c.Traits.ContainsKey(n.Program))
		{
			return false;
		}
		if (t == NoticeTrait.Answer && !_answerers.ContainsKey(n.Program))
		{
			return false;   // (who receives its answers is not known yet: the next one will tell)
		}
		_w.Save(a => a.NoticesTraits = NoticesKnown.Traits(NoticesKnown.Traits(a.NoticesTraits).Append(new KeyValuePair<string, NoticeTrait>(n.Program, t)).DistinctBy(static x => x.Key.ToLowerInvariant())));
		_c = NoticesChoices.Of(_w.Settings, _c);
		_changed = true;
		_w.Log($"{n.Program}: {t}");
		return _c.Rule(n.Program).By == null;
	}

	private bool Over(NoticeRow row) => row.Expiry > 0L && row.Expiry <= Time;

	// How a program is called, its sign, and who takes a click for it: from the shell and from files, so it is asked beside the row.
	private sealed record Sender(string Name, ImageSource? Icon);

	private sealed record Answerer(NoticeReceiver? To);

	private readonly Dictionary<string, Sender> _senders = new Dictionary<string, Sender>(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, Answerer> _answerers = new Dictionary<string, Answerer>(StringComparer.OrdinalIgnoreCase);

	private readonly HashSet<string> _asking = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // no answer yet

	private T? Of<T>(Dictionary<string, T> had, string program, string what, Func<T?> ask) where T : class
	{
		if (had.TryGetValue(program, out T? known))
		{
			return known;
		}
		string asked = what + program;
		if (_beside >= MostBeside || !_asking.Add(asked))
		{
			return null;
		}
		if (!Beside(ask, out T? got, delegate(T? late)
		{
			_asking.Remove(asked);
			if (late != null)
			{
				had[program] = late;
				Better(program);
			}
		}))
		{
			_w.Log($"{program}: its {what}takes its time");
			return null;
		}
		_asking.Remove(asked);
		return got == null ? null : had[program] = got;
	}

	private Sender SenderOf(string program) => Of(_senders, program, "name ", () => new Sender(_w.NameOf(program), _w.IconOf(program))) ?? new Sender(WidgetNotes.Plain(program), null);

	private string NameOf(string program) => SenderOf(program).Name;

	private Notice Ways(Notice n, NoticeSource s)
	{
		NoticeReceiver? r = Of(_answerers, n.Program, "receiver ", () => new Answerer(_w.Receiver(n.Program)))?.To;
		return NoticesClick.Ways(n, s, r, r is { Electron: true } && _w.Runs(n.Program, r), !_noPlan.Contains(n.Program), _w.Registered);
	}

	private (Notice, NoticeSource) Read(NoticeRow row)
	{
		Sender who = SenderOf(row.Program);
		(Notice n, NoticeSource s) = Text(row, who);
		n = Ways(n, s);
		return (n with { Code = _c.Codes ? NoticesRules.Code(n.Title, n.Lines) : "" }, s);
	}

	// Its words at once; its pictures with them when their files are there in time, and a moment later when not.
	private (Notice, NoticeSource) Text(NoticeRow row, Sender who)
	{
		if ((row.Xml.Contains("<image", StringComparison.OrdinalIgnoreCase) || row.Xml.Contains("imageUri", StringComparison.OrdinalIgnoreCase))
			&& Beside(() => NoticesStore.Read(row, who.Name, who.Icon).ToTuple(), out Tuple<Notice, NoticeSource>? got, delegate(Tuple<Notice, NoticeSource>? late)
			{
				if (late != null)
				{
					Better(n => n.Id == row.Id, (n, _) => n with { Face = late.Item1.Face, Picture = late.Item1.Picture, Buttons = late.Item1.Buttons });
				}
			}) && got != null)
		{
			return (got.Item1, got.Item2);
		}
		return NoticesStore.Read(row, who.Name, who.Icon, pictures: false);
	}

	// Nothing of it but whose it is: when its words or its pictures are made so that nobody can read them.
	private (Notice, NoticeSource) Bare(NoticeRow row)
	{
		Sender who = SenderOf(row.Program);
		return NoticesStore.Read(row with { Xml = "" }, who.Name, who.Icon, pictures: false);
	}

	private void Better(string program)
	{
		Sender who = SenderOf(program);
		Better(n => n.Program.Equals(program, StringComparison.OrdinalIgnoreCase), (n, s) => Ways(n with { ProgramName = who.Name, Icon = who.Icon }, s));
		foreach (NoticeRef r in _unseen.Values.Where(r => r.Program.Equals(program, StringComparison.OrdinalIgnoreCase)).ToArray())
		{
			_unseen[r.Id] = r with { Name = who.Name };
		}
	}

	// What was not there in time is put on the card that stands, and into the open list.
	private void Better(Func<Notice, bool> which, Func<Notice, NoticeSource, Notice> how)
	{
		foreach (Card c in _cards.Where(c => c.Notice.Kind is NoticeKind.Program or NoticeKind.Balloon && which(c.Notice)))
		{
			if (_sources.TryGetValue(c.Notice.Id, out NoticeSource? s))
			{
				c.Notice = how(c.Notice, s);
				Notices.Update(c.Notice.Id, c.Notice);
			}
		}
		if (_open)
		{
			_rows = _rows.Select(r => which(r.Notice) ? r with { Notice = how(r.Notice, r.Source) } : r).ToList();
			Show();
		}
		_changed = true;
	}

	// A new one. Bare: without its words, the second time, when something of it could not be read.
	private void Came(NoticeRow row, bool bare = false)
	{
		if (Over(row))
		{
			return;
		}
		NoticeKey key = NoticesSwitch.Read(row.Program);
		NoticeWho who = WhoNow(row.Program, in key);
		if (who.By == NoticeOwner.Ours && _state == NoticesState.Ours)
		{
			TakeNew(row.Program);   // (its row can be there before its key has told us)
			key = NoticesSwitch.Read(row.Program);
		}
		NoticeRule rule = _c.Rule(row.Program);
		bool through = _c.Through.Contains(row.Program);
		NoticeRef r = new NoticeRef(row.Id, row.Number, row.Arrival, row.Program, NameOf(row.Program), NoticeHold.None, through);
		if (row.Condensed)
		{
			if (who.By != NoticeOwner.Windows && who.Why != NoticeWhy.OffInWindows && rule.Place != NoticePlace.Off)
			{
				_unseen[r.Id] = r;   // its words are gone: only counted
				_changed = true;
			}
			return;
		}
		(Notice n, NoticeSource s) = bare ? Bare(row) : Read(row);
		s = s with { BannerOnly = s.BannerOnly || !NoticesSwitch.InList(row.Program) };
		string chat = bare ? "" : Chat(n);
		bool left = !bare && who.By == NoticeOwner.Ours && Learn(n, s);
		if (who.By == NoticeOwner.Windows)
		{
			_windowsAt = _w.Now;
			if (_open)
			{
				Build();
			}
			return;
		}
		NoticeRuling say = NoticesRules.Verdict(QuietIn(Around()), who, rule, through, IsMuted(row.Program, chat), _c);
		if (say.Say == NoticeVerdict.Nothing)
		{
			return;
		}
		NoticeWhose whose = Whose(row, in key);
		if (whose != NoticeWhose.Windows && say.Say != NoticeVerdict.ListOnly && Untold(row, in key))
		{
			say = say with { Say = NoticeVerdict.ListOnly };
		}
		_w.Log($"{row.Program}: {say.Say}{(say.Why == NoticeHold.None ? "" : " " + say.Why)}, {whose}, {(Time - row.Arrival) / TimeSpan.TicksPerMillisecond} ms after it came");
		n = n with
		{
			Chat = _c.Together ? chat : "",
			Silent = n.Silent || !say.Sound || whose == NoticeWhose.Look || NoticesSwitch.Parse(key.Note).Sound == "",
			Stays = n.Stays || rule.Place == NoticePlace.BannerStays || left,
			Hide = say.Hide
		};
		_sources[n.Id] = s;
		_unseen[n.Id] = r;
		_changed = true;
		if (say.Say == NoticeVerdict.ListOnly || whose == NoticeWhose.Windows)
		{
			Handled(row.Arrival);   // (a card counts when it is drawn, and what is held when it was told)
		}
		if (n.Kind == NoticeKind.Balloon || s.BannerOnly)
		{
			_balloons.Insert(0, n);   // gone from Windows in a few seconds
			if (_balloons.Count > 50)
			{
				_balloons.RemoveAt(50);
			}
		}
		if (whose != NoticeWhose.Windows)
		{
			switch (say.Say)
			{
			case NoticeVerdict.Hold:
				_held.Add(r with { Why = say.Why });
				break;
			case NoticeVerdict.Show when whose == NoticeWhose.Look && _looks.Count == 0 && _w.Now - _windowsAt > NoticesFirst.OthersFor:
				LookFor(new Searched(n, r, _w.Now));
				break;
			case NoticeVerdict.Show:
				Place(n, r);
				break;
			}
		}
		if (left)
		{
			Sort(new[] { row.Program });
		}
		if (_open)
		{
			Build();
		}
	}
}
