#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;

namespace Win81Layer;

// What works behind the window of Find files: one thread, there as long as the window is. It opens the lists, looks for what the window
// wishes, puts it in order, reads the journals once a second while the window is to be seen, and lets go of all of it at the end.
internal sealed class SeekEngine
{
	internal sealed record Wish(string Text, int Group, char Drive, SeekSort Sort, bool Down)
	{
		internal bool Same(Wish? o) => o != null && Text == o.Text && Group == o.Group && Drive == o.Drive;
	}

	// What the window shows: it stays as it is until the next one comes.
	internal sealed class View : IDisposable
	{
		internal SeekBase Base = null!;
		internal SeekFound? Found;
		internal int[]? First;          // the first rows, when the order of all is not ready yet
		internal int Count;
		internal Wish For = null!;
		internal List<byte[]> Marks = null!;
		internal List<string> Trouble = null!;
		internal bool Live;             // the same as before with what has changed since
		internal bool HasFacts;
		internal double Ms;
		internal readonly long Born = Stopwatch.GetTimestamp();

		private int _held = 1;

		internal int At(int row) => First != null ? row < First.Length ? First[row] : -1 : row < Found!.Count ? Found.At(row, For.Down) : -1;

		internal int RowOf(int number) => First != null ? Array.IndexOf(First, number) : Found!.RowOf(number, For.Down);

		internal View Hold()
		{
			Interlocked.Increment(ref _held);
			return this;
		}

		public void Dispose()
		{
			if (Interlocked.Decrement(ref _held) == 0)
			{
				Found?.Dispose();
				Base.Dispose();
			}
		}
	}

	// All of these come on the thread of the window, in the order in which they happened.
	internal Action<View>? Shown;

	internal Action<SeekCounts, char[]>? Counted;

	internal Action<SeekBase.News>? Changed;

	internal Action? Known;              // sizes and dates that were asked for

	internal Action<string, bool>? Said;   // a word for the foot; true: without it there is nothing to find

	internal Action<string>? Unread;     // the drives that could not be read, and why ("E: was not read yet"); empty: none

	internal Action<DateTime?>? Aged;    // the drives cannot be opened: what is shown is from this time

	private readonly Dispatcher _ui;

	private readonly string _folder;

	private readonly char[] _letters;

	private readonly object _gate = new object();

	private readonly Thread _thread;

	private Wish? _wish;

	private bool _over, _anew, _seen = true, _front = true;

	private readonly List<int> _asked = new List<int>();

	private SeekBase? _askedOf;     // the lists in which these numbers mean something

	private CancellationTokenSource _stop = new CancellationTokenSource();

	private volatile bool _closed;

	internal SeekEngine(Dispatcher ui, string folder, char[] letters)
	{
		(_ui, _folder, _letters) = (ui, folder, letters);
		_thread = new Thread(Work) { IsBackground = true, Name = "Find files" };
	}

	internal void Begin() => _thread.Start();

	internal void Find(Wish w)
	{
		lock (_gate)
		{
			if (_over)
			{
				return;
			}
			_wish = w;
			_stop.Cancel();   // (what was wished before is of no use any more)
			Monitor.PulseAll(_gate);
		}
	}

	// Size and date of these, which are not sure.
	internal void Ask(SeekBase of, List<int> some)
	{
		lock (_gate)
		{
			if (!ReferenceEquals(_askedOf, of))
			{
				_asked.Clear();
				_askedOf = of;
			}
			_asked.AddRange(some);
			Monitor.PulseAll(_gate);
		}
	}

	// seen: the window can be looked at; front: it is the one in use. Out of sight nothing at all happens.
	internal void See(bool seen, bool front)
	{
		lock (_gate)
		{
			(_seen, _front) = (seen, front);
			Monitor.PulseAll(_gate);
		}
	}

	// Something was done to a file here: look for it in the journals at once.
	internal void Soon()
	{
		lock (_gate)
		{
			_next = 0L;
			Monitor.PulseAll(_gate);
		}
	}

	internal void Close()
	{
		_closed = true;
		lock (_gate)
		{
			if (!_over)
			{
				_over = true;
				_stop.Cancel();
				Monitor.PulseAll(_gate);
			}
		}
	}

	internal bool QaGone => !_thread.IsAlive;

	internal static Action<string>? QaTook;   // the tests: what the thread did, and for how long (kinds of work only, no names)

	private long _step;

	private void Took(string what)
	{
		if (QaTook != null)
		{
			QaTook($"{what} {Stopwatch.GetElapsedTime(_step).TotalMilliseconds:0}");
			_step = Stopwatch.GetTimestamp();
		}
	}

	internal static int QaPause;   // the tests do not wait a second

	// ----- the thread

	private SeekBase? _base;

	private Wish? _did;

	private SeekQuery? _q, _text;   // what is shown: all of it, and only what was typed (for the counts)

	private SeekFound? _found;

	private SeekCounts? _counts;

	private long _next;             // when the journals are read again

	private double _took;

	private bool _count, _again;

	private long _searched;

	private readonly Dictionary<char, long> _sent = new Dictionary<char, long>();   // drives the helper was asked about, and when

	private readonly HashSet<char> _good = new HashSet<char>();    // what it wrote for these could be opened: they can be asked about again

	private readonly HashSet<char> _done = new HashSet<char>();    // (under the lock) it has just written these

	private readonly SortedDictionary<char, string> _bad = new SortedDictionary<char, string>();   // (under the lock) it could not read these

	private bool _risen, _rising;   // (under the lock)

	private bool _tried;            // the helper was here with administrator rights: what it has not read then cannot be read

	private DateTime? _aged;

	private void Post(Action what)
	{
		if (!_closed)
		{
			_ui.BeginInvoke(DispatcherPriority.Normal, (Action)delegate
			{
				if (!_closed)
				{
					what();
				}
			});
		}
	}

	private void Work()
	{
		try
		{
			Opened();
			while (true)
			{
				Wish? wish = null;
				int[]? ask = null;
				SeekBase? of;
				bool anew = false, look = false, count = false;
				CancellationToken stop;
				lock (_gate)
				{
					while (true)
					{
						long now = Environment.TickCount64;
						if (_over)
						{
							return;
						}
						anew = _anew;
						wish = _wish != null && !_wish.Equals(_did) ? _wish : null;
						ask = _asked.Count > 0 ? _asked.ToArray() : null;
						count = _count;
						look = _seen && _did != null && now >= _next && !Slipstream.Resting;
						if (anew || wish != null || ask != null || count || look)
						{
							break;
						}
						Monitor.Wait(_gate, !_seen || _did == null ? Timeout.Infinite : Slipstream.Resting ? 5000 : (int)Math.Clamp(_next - now, 20L, 5000L));
					}
					(_anew, _count, of) = (false, false, _askedOf);
					_asked.Clear();
					_askedOf = null;
					if (_stop.IsCancellationRequested)
					{
						_stop.Dispose();
						_stop = new CancellationTokenSource();
					}
					stop = _stop.Token;
				}
				_step = Stopwatch.GetTimestamp();
				if (anew)
				{
					Opened();
					if (_did != null && wish == null)
					{
						Search(_did, stop, live: true);
					}
					_next = 0L;
				}
				if (wish != null)
				{
					Search(wish, stop, live: false);
				}
				else if (ask != null && ReferenceEquals(of, _base))   // (numbers of lists that are gone: the rows of the new ones ask by themselves)
				{
					_count |= count;
					int[] alive = ask.Where(_base!.Alive).ToArray();
					List<int> unsure = alive.Where(r => { _base.Fact(r, out bool sure); return !sure; }).ToList();   // (the others want only the word for their kind)
					_base.Sure(unsure, stop);
					Took("sizes of " + unsure.Count);
					Kinds(_base, alive, stop);
					Took("kinds of " + alive.Length);
					Post(() => Known?.Invoke());
				}
				else if (count)
				{
					Counts(stop);
					Took("counts");
				}
				else if (look)
				{
					Look(stop);
					Took("journals");
				}
			}
		}
		catch (Exception ex)
		{
			Logger.Log("seek: " + ex);
			Post(() => Said?.Invoke("Something went wrong: " + ex.Message, false));
		}
		finally
		{
			Over();
		}
	}

	private void Opened()
	{
		SeekBase b = SeekBase.Open(_folder, _letters);
		_base?.Dispose();
		_found?.Dispose();
		(_base, _found, _counts) = (b, null, null);
		bool read = false;
		lock (_gate)
		{
			if (_risen)
			{
				_risen = false;
				_tried = true;
				_sent.Clear();
			}
			foreach (SeekBase.Drive d in b.Drives)
			{
				if (d.Facts != null && _done.Contains(d.Letter))
				{
					_good.Add(d.Letter);
				}
				read |= _bad.Remove(d.Letter);
			}
			_done.Clear();
		}
		if (read)
		{
			Bad();
		}
		Need();
	}

	// A drive the helper could not read: it is said at the foot, and in the list when nothing is found.
	internal void Failed(char letter, string why)
	{
		lock (_gate)
		{
			_bad[char.ToUpperInvariant(letter)] = why switch
			{
				"no journal" => "keeps no journal of its changes",
				"no access" => "could not be opened",
				"empty" => "has no names",
				"new" => "was not read yet",
				"never" => "could not be read",
				_ => "could not be read to its end"
			};
		}
		Bad();
	}

	private void Bad()
	{
		string said;
		lock (_gate)
		{
			said = string.Join("; ", _bad.GroupBy(x => x.Value).Select(g => string.Join(", ", g.Select(x => x.Key + ":")) + " " + g.Key));
		}
		Post(() => Unread?.Invoke(said));
	}

	// The names read with administrator rights, on the user's own click. Only the helper gets them, for the seconds it takes; Windows asks
	// before. This window and what it opens stay without.
	internal void Rise()
	{
		lock (_gate)
		{
			if (_over || _rising)
			{
				return;
			}
			_rising = true;
		}
		bool nothing = _base is not { Drives.Length: > 0 };
		Post(() => Said?.Invoke("Reading the names of your files as administrator\u2026", false));
		System.Threading.Tasks.Task.Run(async () =>
		{
			bool? did = await FileNamesHelper.Rise(_folder, _letters.Select(char.ToLowerInvariant).ToArray());
			lock (_gate)
			{
				_rising = false;
				if (did == true)
				{
					_risen = _anew = true;
					Monitor.PulseAll(_gate);
				}
			}
			Post(() => Said?.Invoke(did == true ? "" : nothing ? NoRights : did == null ? "" : "The names could not be read", did != true && nothing));
		});
	}

	internal static bool? QaReady;

	// Whether it can find anything here: there is a list of the drive of Windows, or the right to make one. Without both, a program the
	// user has asked for by its name is of more use than this one.
	internal static bool Ready()
	{
		char c = char.ToUpperInvariant(Environment.SystemDirectory[0]);
		return QaReady ?? (NamesFile.Latest(FileNames.Folder, c) != null || SeekBase.Opens(c));
	}

	// Lists that are not there yet, have no sizes, or are too old for the journal: the helper writes them, one program for a few seconds.
	private void Need()
	{
		SeekBase b = _base!;
		// (one whose journal was lost a second time is read a second time, not more often than once a minute)
		bool Asked(char c) => _sent.TryGetValue(c, out long when) && !(_good.Contains(c) && Environment.TickCount64 - when > (QaPause > 0 ? 0L : 60000L));
		char[] want = b.Drives.Where(d => d.Facts == null || d.Lost).OrderBy(d => d.Count).Select(d => d.Letter).Concat(b.Missing).Where(c => !Asked(c)).ToArray();
		void Sent()
		{
			foreach (char c in want)
			{
				_sent[c] = Environment.TickCount64;
				_good.Remove(c);
			}
		}
		if (want.Length == 0)
		{
			if (b.Drives.Length == 0 && !FileNamesHelper.Busy)
			{
				Nothing();
			}
			return;
		}
		if (QaAsk == null)
		{
			if ((SettingsStore.ReadOnlyDiagnostics && SeekBase.QaShut != true) || Slipstream.Playing || Slipstream.Resting || FileNamesHelper.Busy)
			{
				_wait = Environment.TickCount64 + 4000L;   // later
				return;
			}
			if (!want.Any(SeekBase.Opens))
			{
				Sent();
				if (b.Drives.Length == 0)
				{
					Nothing();
				}
				else
				{
					b.Missing.ForEach(c => Failed(c, _tried ? "never" : "new"));   // (the others are there: without a word nobody would know that this one is not)
				}
				return;
			}
		}
		_wait = 0L;
		bool names = b.Missing.Count > 0, lost = !names && b.Drives.Any(d => d.Lost && want.Contains(d.Letter));
		Sent();
		int left = want.Length;
		string Word() => left == 0 ? "" : $"{(lost ? "Reading the names of your files again" : (names ? "Reading the names of your files" : "Reading sizes and dates") + " for the first time")}, {left} {(left == 1 ? "drive" : "drives")} left";
		Post(() => Said?.Invoke(Word(), false));
		void Each(char letter, long n)
		{
			left--;
			string w = Word();
			Post(() => Said?.Invoke(w, false));
			lock (_gate)
			{
				if (n >= 0)
				{
					_anew = true;
					_done.Add(char.ToUpperInvariant(letter));
				}
				Monitor.PulseAll(_gate);
			}
		}
		char[] asked = want.Select(char.ToLowerInvariant).ToArray();
		_ = QaAsk != null ? QaAsk(asked, Each) : System.Threading.Tasks.Task.Run(async () =>
		{
			await FileNamesHelper.Ask(_folder, asked, Each, Failed);
			Post(() => Said?.Invoke("", false));
		});
	}

	private long _wait;

	internal static Func<char[], Action<char, long>, System.Threading.Tasks.Task>? QaAsk;

	internal const string NoRights = "The names on your drives can only be read with administrator rights.";

	private void Nothing()
	{
		lock (_gate)
		{
			if (_bad.Count > 0)
			{
				return;   // (why is said already)
			}
		}
		Post(() => Said?.Invoke(_letters.Length == 0 ? "There is no drive here whose names can be read at once (NTFS)." : NoRights, true));
	}

	private void Search(Wish w, CancellationToken stop, bool live)
	{
		long began = Stopwatch.GetTimestamp();
		_did = null;   // (until it is done: when it is given up half way, the one before it has to be looked for again if it is wished for again)
		SeekBase b = _base!;
		SeekQuery text = SeekQuery.Of(w.Text), q = SeekQuery.Of(w.Text);
		List<SeekTest> also = new List<SeekTest>();
		if (w.Drive != 0)
		{
			also.Add(new SeekQuery.On(w.Drive));
		}
		if (w.Group != 0)
		{
			also.Add(new SeekGroup(w.Group));
		}
		if (!q.Dupe)
		{
			also.ForEach(q.Also);
		}
		if (SeekSearch.ByFacts(q, w.Sort))
		{
			b.AllSure(stop);
		}
		SeekFound? f = SeekSearch.Find(b, q, stop, w.Sort == SeekSort.Best);
		if (f == null)
		{
			q.Dispose();
			text.Dispose();
			return;   // (the next wish is there)
		}
		if (q.Dupe)
		{
			f = SeekSearch.Dupes(b, f);
			foreach (SeekTest t in also)
			{
				f = SeekSearch.Only(b, f, t);
				q.Also(t);   // (for what comes later)
			}
		}
		Took("found");
		_q?.Dispose();
		_text?.Dispose();
		(_q, _text) = (q, text);
		SeekCounts? counts = null;
		if (f.Count > 200000)
		{
			if (!live && SeekSearch.Top(b, q, f, w.Sort, w.Down) is int[] top)
			{
				Show(w, null, top, f.Count, began, live);
				Took("first rows");
			}
			if (also.Count == 0)
			{
				counts = SeekSearch.Count(b, f, stop);   // (while they still lie as they do on the disk: later it takes ten times as long)
			}
			Took("counted");
			if (stop.IsCancellationRequested)
			{
				f.Dispose();
				return;
			}
		}
		f = SeekSearch.Sorted(b, q, f, w.Sort);
		Took("in order");
		_found?.Dispose();
		_found = f;
		_did = w;
		_again = false;
		_took = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
		_searched = Environment.TickCount64;
		Show(w, f, null, f.Count, began, live);
		_counts = counts;
		if (counts != null)
		{
			Tell();
		}
		else
		{
			_count = true;
		}
		if (_next == 0L || !live)
		{
			_next = Math.Min(_next, Environment.TickCount64 + 300L);   // (the first catching up comes right behind what is shown)
		}
	}

	// The words for the kinds of the rows that are to be seen are looked up here, so that the window does not have to wait for them.
	private static void Kinds(SeekBase b, int[] rows, CancellationToken stop)
	{
		foreach (int r in rows)
		{
			if (stop.IsCancellationRequested)
			{
				return;   // (the next search is more urgent; its rows ask again)
			}
			if (!b.Folder(r))
			{
				SeekSearch.KindOf(SeekSearch.Ending(b.Name(r)));
			}
		}
	}

	private void Show(Wish w, SeekFound? f, int[]? top, int count, long began, bool live)
	{
		View v = new View { Base = _base!.Hold(), Found = f?.Hold(), First = top, Count = count, For = w, Marks = _q!.Marks, Trouble = _q.Trouble, Live = live, HasFacts = _base.HasFacts, Ms = Stopwatch.GetElapsedTime(began).TotalMilliseconds };
		if (_closed)
		{
			v.Dispose();
			return;
		}
		_ui.BeginInvoke(DispatcherPriority.Normal, (Action)delegate
		{
			if (_closed)
			{
				v.Dispose();
			}
			else
			{
				Shown?.Invoke(v);
			}
		});
	}

	private void Counts(CancellationToken stop)
	{
		if (_did is not Wish w || _found == null)
		{
			return;
		}
		SeekBase b = _base!;
		if (w.Group == 0 && w.Drive == 0)
		{
			_counts = SeekSearch.Count(b, _found, stop);
		}
		else
		{
			using SeekFound? f = SeekSearch.Find(b, _text!, stop) is SeekFound all ? _text!.Dupe ? SeekSearch.Dupes(b, all) : all : null;
			_counts = f == null ? null : SeekSearch.Count(b, f, stop);
		}
		Tell();
	}

	private void Tell()
	{
		if (_counts is SeekCounts n)
		{
			SeekCounts now = new SeekCounts(n.Drives);
			n.Of.CopyTo(now.Of, 0);
			char[] letters = _base!.Drives.Select(d => d.Letter).ToArray();
			Post(() => Counted?.Invoke(now, letters));
		}
	}

	private void Look(CancellationToken stop)
	{
		SeekBase b = _base!;
		if (_wait != 0L && Environment.TickCount64 > _wait)
		{
			Need();
		}
		SeekBase.News news = b.Look();
		if (b.Drives.Any(d => d.Lost))
		{
			Need();
		}
		DateTime? aged = b.CanLook || b.Drives.Length == 0 ? null : new DateTime(b.Drives.Min(d => d.Names.Head.Made), DateTimeKind.Utc).ToLocalTime();
		if (aged != _aged)
		{
			_aged = aged;
			Post(() => Aged?.Invoke(aged));
		}
		bool large = _found is { Count: > 400000 };
		_next = Environment.TickCount64 + (QaPause > 0 ? QaPause : large && _took > 60.0 ? 3000L : _front ? 1000L : 2000L);
		if (_did is not Wish w || _found == null)
		{
			return;
		}
		if (news.Any)
		{
			Post(() => Changed?.Invoke(news));
			_again |= SeekSearch.Again(_q!, w.Sort, news);
		}
		if (_again)
		{
			if (Environment.TickCount64 - _searched > Math.Max(QaPause > 0 ? 0.0 : 2000.0, _took * 20.0))
			{
				Search(w, stop, live: true);
			}
			return;
		}
		if (!news.Any)
		{
			return;
		}
		if (_counts is SeekCounts n && n.Drives == b.Drives.Length && !_text!.Dupe)
		{
			bool other = false;
			SeekQuery said = w.Group == 0 && w.Drive == 0 ? _q! : _text;   // (only the one that was searched with knows the folders it asks for)
			foreach ((List<int> some, int by) in new[] { (news.Gone, -1), (news.Came, 1) })
			{
				foreach (int r in some)
				{
					if ((by < 0 || b.Alive(r)) && SeekSearch.Fits(b, said, r))
					{
						n.Add(b, r, by);
						other = true;
					}
				}
			}
			if (other)
			{
				Tell();
			}
		}
		if (SeekSearch.Renewed(b, _q!, _found, news) is SeekFound f)
		{
			_found.Dispose();
			_found = f;
			Show(w, f, null, f.Count, Stopwatch.GetTimestamp(), live: true);
		}
	}

	private void Over()
	{
		bool many = _base is { Many: true };
		char[] letters = _base?.Drives.Select(d => d.Letter).ToArray() ?? Array.Empty<char>();
		_q?.Dispose();
		_text?.Dispose();
		_found?.Dispose();
		_base?.Dispose();
		(_base, _found, _q, _text, _counts) = (null, null, null, null, null);
		SeekSearch.Forget();
		lock (_gate)
		{
			_over = true;   // (also when a fault has ended it: the window may still wish for something, and closes later)
			_stop.Dispose();
		}
		// (so much has changed since the lists were written that the next one would begin with catching up)
		if (many && QaAsk == null && !SettingsStore.ReadOnlyDiagnostics && !Slipstream.Playing && !Slipstream.Resting)
		{
			_ = FileNamesHelper.Ask(_folder, letters, (_, _) => { });
		}
	}
}
