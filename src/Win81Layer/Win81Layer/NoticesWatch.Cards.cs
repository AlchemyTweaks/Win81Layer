#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace Win81Layer;

// A notification by its names only: what is kept of it when nobody reads its words.
internal readonly record struct NoticeRef(string Id, long Number, long Arrival, string Program, string Name, NoticeHold Why, bool Through);

// What is on the screen, what becomes of it, and what a click does.
internal sealed partial class NoticesWatch
{
	private sealed class Card
	{
		internal Notice Notice;

		internal readonly List<NoticeRef> Of = new List<NoticeRef>();   // the newest last

		internal Card(Notice n) => Notice = n;
	}

	// One that made a card, and for how long the same one again makes none.
	private sealed record Past(string Program, string Tag, string Group, UInt128 Text, DateTimeOffset At, string Id);

	private static readonly TimeSpan SameTag = TimeSpan.FromSeconds(10.0), SameText = TimeSpan.FromMinutes(10.0);

	private readonly List<Card> _cards = new List<Card>();

	private readonly List<Past> _past = new List<Past>();

	private readonly HashSet<UInt128> _planned = new HashSet<UInt128>();   // put off by the user: comes with the same words, and has to

	private readonly HashSet<string> _noPlan = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // Windows takes no plan for these

	private readonly Dictionary<string, NoticeRef> _unseen = new Dictionary<string, NoticeRef>();

	private readonly ConcurrentDictionary<string, NoticeSource> _sources = new ConcurrentDictionary<string, NoticeSource>();

	private readonly List<Notice> _balloons = new List<Notice>();   // the newest first; nobody else has them

	private int _made;   // names for our own ones

	private const string FirstWord = "shell:";

	// A word of the desktop's own cards (a timer is over, a task is due), as a card that is not in the list: Windows does not know of it. The card on
	// the desktop says it too, so nothing is lost while Windows has the notifications or while it is quiet: then there is none. Without a sound;
	// whoever calls plays his own.
	internal static void Bell(string title, string text)
	{
		if (Current is NoticesWatch w && w.Having)
		{
			w.Do("a word of a desktop card", () => w.Rung(title, text));
		}
	}

	private void Rung(string title, string text)
	{
		_around = null;
		if (Having && !_over && NoticesRules.Verdict(QuietIn(Around()), new NoticeWho(NoticeOwner.Ours), NoticesRules.Plain, false, false, _c) is { Say: NoticeVerdict.Show } say)
		{
			Hand(new Notice { Id = "bell:" + ++_made, Kind = NoticeKind.Shell, ProgramName = Brand.Name, Title = title, Lines = text.Length > 0 ? new[] { text } : Array.Empty<string>(), When = _w.Now, Silent = true, Hide = say.Hide, Answers = true, Way = NoticeWay.Place }, null);
		}
	}

	private static UInt128 TextOf(Notice n) => NoticesRules.Same(n.Program, n.Title, n.Lines);

	private Card? CardOf(string id) => _cards.Find(c => c.Notice.Id == id || c.Of.Exists(r => r.Id == id));

	// --- which chat ---

	private readonly Dictionary<string, UInt128> _pairs = new Dictionary<string, UInt128>();

	private readonly HashSet<string> _people = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private string Chat(Notice n)
	{
		if (n.Kind != NoticeKind.Program)
		{
			return "";
		}
		if (n.Face?.Round == true || n.Inputs.Any(static i => !i.Chooses))
		{
			_people.Add(n.Program);
		}
		UInt128 text = TextOf(n);
		string pair = n.Program.ToLowerInvariant() + "\u001F" + n.Group + "\u001F" + n.Tag;
		bool before = _pairs.TryGetValue(pair, out UInt128 had) && had != text;
		if (_pairs.Count > 500)
		{
			_pairs.Clear();
		}
		_pairs[pair] = before ? 0 : text;   // (once two texts had it, it is a chat for good)
		return NoticesRules.Chat(n.Header, n.Group, n.Tag, n.Title, before, _people.Contains(n.Program));
	}

	// --- to the screen ---

	private void Place(Notice n, NoticeRef r)
	{
		DateTimeOffset now = _w.Now;
		UInt128 text = TextOf(n);
		_past.RemoveAll(p => now - p.At > SameText);
		Past? tag = n.Tag.Length + n.Group.Length == 0 ? null : _past.FindLast(p => p.Program == n.Program && p.Tag == n.Tag && p.Group == n.Group && now - p.At <= SameTag);
		Past? again = _planned.Remove(text) ? null : _past.FindLast(p => p.Text == text);
		// No second banner while the card is there: it says the new one, or how often it came. Is the card gone, only the same words stay without one:
		// a chat sends each of its messages under one and the same name, and nobody else would show them.
		Card? there = tag == null ? null : CardOf(tag.Id);
		bool inPlace = there != null;
		there ??= again == null ? null : CardOf(again.Id);
		if (there == null && again != null)
		{
			return;   // (only in the list; and it does not count as shown, or the next ones would stay silent because of it)
		}
		_past.Add(new Past(n.Program, n.Tag, n.Group, text, now, n.Id));
		if (_past.Count > 400)
		{
			_past.RemoveAt(0);
		}
		if (there != null)
		{
			string old = there.Notice.Id;
			there.Notice = n with { Count = inPlace ? there.Notice.Count : there.Notice.Count + 1 };
			if (inPlace)
			{
				there.Of.RemoveAll(x => x.Id == tag!.Id);
			}
			there.Of.Add(r);
			Notices.Update(old, there.Notice, t => Do("taken", () => Taken(n.Id, t)));
			return;
		}
		Card? chat = n.Chat.Length == 0 ? null : _cards.Find(c => c.Notice.Chat == n.Chat && c.Notice.Program == n.Program);
		Hand(chat == null ? n : n with { Count = chat.Notice.Count + 1 }, r, chat);
	}

	private readonly Dictionary<string, DateTimeOffset> _waiting = new Dictionary<string, DateTimeOffset>();   // handed over, no answer yet

	private IDisposable? _overdue;

	private readonly List<DateTimeOffset> _fails = new List<DateTimeOffset>();

	internal const double AnswerMs = 1500.0;

	private void Hand(Notice n, NoticeRef? r, Card? into = null)
	{
		Card c = into ?? new Card(n);
		c.Notice = n;
		if (r is NoticeRef known && !c.Of.Exists(x => x.Id == known.Id))
		{
			c.Of.Add(known);
		}
		if (into == null)
		{
			_cards.Add(c);
			if (_cards.Count > 100)
			{
				_cards.RemoveAt(0);
			}
		}
		_waiting[n.Id] = _w.Now;
		_overdue ??= After(AnswerMs, "no answer", Overdue);
		Notices.Show(n, t => Do("taken", () => Taken(n.Id, t)));
		if (n.Rings)
		{
			Ring(n.Id, 1);
		}
	}

	private void Taken(string id, NoticeTaken t)
	{
		_waiting.Remove(id);
		if (t is NoticeTaken.Card or NoticeTaken.InPlace)
		{
			return;
		}
		if (CardOf(id) is Card c)
		{
			_cards.Remove(c);
			if (t == NoticeTaken.List)
			{
				Listed(c);
			}
		}
		if (t == NoticeTaken.List)
		{
			if (_open && _unseen.Remove(id))
			{
				_changed = true;
			}
			return;
		}
		DateTimeOffset now = _w.Now;
		_fails.RemoveAll(f => now - f > TimeSpan.FromMinutes(10.0));
		_fails.Add(now);
		_w.Log("one could not be shown");
		if (_fails.Count >= 3 && Having)
		{
			_fails.Clear();
			_failed = true;
			Leave(NoticesState.Failed);
		}
	}

	// The shell stands still: then Windows has to show them, and ours are not taken again before it has answered. What it was given already it
	// still shows when it lives again: Windows has not.
	private void Overdue()
	{
		_overdue = null;
		if (_waiting.Count == 0)
		{
			return;
		}
		double left = AnswerMs - (_w.Now - _waiting.Values.Min()).TotalMilliseconds;
		if (left > 0.0)
		{
			_overdue = After(left, "no answer", Overdue);
			return;
		}
		_waiting.Clear();
		if (Having)
		{
			_w.Log("the shell does not answer");
			Leave(NoticesState.Waiting);
			Consider();
		}
	}

	private void TakeAway(string id)
	{
		if (CardOf(id) is Card c)
		{
			_cards.Remove(c);
			Notices.TakeAway(c.Notice.Id);
		}
	}

	// Its program has taken it back (read on the telephone, answered elsewhere). Windows says nothing about that: it is seen whenever something
	// else is looked at.
	private void TakenBack(NoticesBook book, List<(long Number, long Arrival)> recent, HashSet<(long, long)> there)
	{
		long floor = recent.Count > 0 ? recent.Max(static r => r.Number) - 400L : 0L;
		bool IsGone(NoticeRef r) => r.Number > 0L && !there.Contains((r.Number, r.Arrival)) && !_balloons.Exists(b => b.Id == r.Id) && (r.Number > floor || book.Arrival(r.Number) != r.Arrival);
		foreach (Card c in _cards.Where(c => c.Notice.Kind is NoticeKind.Program or NoticeKind.Balloon && c.Of.Count > 0 && IsGone(c.Of[^1])).ToArray())
		{
			TakeAway(c.Notice.Id);
		}
		foreach (NoticeRef r in _unseen.Values.Where(IsGone).ToArray())
		{
			_unseen.Remove(r.Id);
			_changed = true;
		}
		while (_unseen.Count > 1000)
		{
			_unseen.Remove(_unseen.Values.MinBy(static r => r.Arrival).Id);
		}
	}

	// A call that is over has to stop ringing, and nobody tells us: looked at once a second for a minute, and only while it rings.
	private void Ring(string id, int n) => After(1000.0, "does it still ring", delegate
	{
		if (CardOf(id) is not Card c || c.Of.Count == 0 || c.Notice.Kind == NoticeKind.Balloon)
		{
			return;
		}
		try
		{
			using NoticesBook? book = _w.Book(out _);
			if (book != null && (book.Arrival(c.Of[^1].Number) != c.Of[^1].Arrival || c.Notice.Expires <= _w.Now))
			{
				TakeAway(id);
				return;
			}
		}
		catch (System.IO.IOException)
		{
		}
		if (n < 60)
		{
			Ring(id, n + 1);
		}
	});

	// --- what the screen tells ---

	internal override void Drawn(Notice n)
	{
		if (n.MadeUp || n.Kind == NoticeKind.Summary)
		{
			return;
		}
		Do("drawn", delegate
		{
			if (n.Kind == NoticeKind.Shell)
			{
				if (n.Id.StartsWith(FirstWord, StringComparison.Ordinal))
				{
					NoticesSwitch.Keep("Told", Time);
				}
			}
			else
			{
				Handled(n.When.ToFileTime());
			}
		});
	}

	// Up to here everything was shown or put aside on purpose: what came later and before Windows had them again was seen by nobody.
	// What is still held counts as not handled, whatever came after it.
	private void Handled(long arrival)
	{
		_top = Math.Max(_top, arrival);
		long to = _held.Count == 0 ? _top : Math.Min(_top, _held.Min(static h => h.Arrival) - 1L);
		if (to > _handled)
		{
			_handled = to;
			NoticesSwitch.Keep("Seen", to);
		}
	}

	// In the list, or on a card that counts many: also that is shown, and a later start must not take it for missed.
	private void Listed(Card c)
	{
		if (c.Of.Count > 0)
		{
			Handled(c.Of.Max(static r => r.Arrival));
		}
	}

	private long _top, _handled;

	internal override void Gone(Notice n, NoticeGone why)
	{
		if (n.MadeUp)
		{
			return;
		}
		Do("gone", delegate
		{
			if (CardOf(n.Id) is not Card c)
			{
				return;
			}
			_cards.Remove(c);
			if (why == NoticeGone.NoRoom)
			{
				Listed(c);
			}
			if (c.Notice.Kind == NoticeKind.Shell)
			{
				if (why == NoticeGone.Nobody && Having)
				{
					Wait(c);
				}
				return;
			}
			if (c.Notice.Kind == NoticeKind.Summary)
			{
				_away.RemoveAll(a => c.Of.Exists(r => r.Id == a.Id));
				return;
			}
			if (why is NoticeGone.Time or NoticeGone.Hand)
			{
				foreach (NoticeRef r in c.Of)
				{
					_unseen.Remove(r.Id);
				}
				_away.RemoveAll(a => c.Of.Exists(r => r.Id == a.Id));
				_changed = true;
			}
			else if (why == NoticeGone.Nobody && _c.Missed && Having)
			{
				Away(c);
			}
			else if (why == NoticeGone.Nobody)
			{
				_changed = true;
			}
		});
	}

	// What a program has sent is in memory as long as somebody can click on it: a card, the message of a tray icon (nobody else has that one), the
	// open list. All others are read from Windows' book again when they are asked for. After everything that runs in the row.
	private void Sift()
	{
		if (_open || _sources.IsEmpty)
		{
			return;
		}
		HashSet<string> needed = _cards.Select(static c => c.Notice.Id).Concat(_balloons.Select(static b => b.Id)).Concat(_looks.Select(static l => l.Notice.Id)).ToHashSet();
		foreach (string id in _sources.Keys.Where(id => !needed.Contains(id)).ToArray())
		{
			_sources.TryRemove(id, out _);
		}
	}

	// --- while nobody was there ---

	private readonly List<NoticeRef> _away = new List<NoticeRef>();

	private IDisposable? _presence;

	private Card? _awayCard;

	private readonly List<Notice> _kept = new List<Notice>();   // cards that wait for somebody, as they were

	private void Wait(Card c)
	{
		_kept.Add(c.Notice);
		Hand(c.Notice with { Stays = true, Silent = true }, c.Of.Count > 0 ? c.Of[0] : null);
		_presence ??= _w.Presence(static () => Current?.Do("somebody is there", Current.Back));
	}

	// It stood its time and nobody was at the PC: it stays, and more of them become one card, until somebody is there again.
	private void Away(Card c)
	{
		foreach (NoticeRef r in c.Of)
		{
			_away.RemoveAll(a => a.Id == r.Id);
			_away.Add(r with { Why = NoticeHold.Away });
		}
		_presence ??= _w.Presence(static () => Current?.Do("somebody is there", Current.Back));
		if (_awayCard != null && !_cards.Contains(_awayCard))
		{
			_awayCard = null;
		}
		if (_awayCard == null && c.Of.Count == 1 && _away.Count == 1)
		{
			Wait(c);
			_awayCard = _cards[^1];
			return;
		}
		if (_awayCard is { Notice.Kind: not NoticeKind.Summary } one)
		{
			TakeAway(one.Notice.Id);
			_awayCard = null;
		}
		Notice n = SummaryOf(NoticeHold.Away, _away) with { Stays = true };
		if (_awayCard is Card had)
		{
			n = n with { Id = had.Notice.Id };
			had.Of.Clear();
		}
		Hand(n, null, _awayCard);
		(_awayCard ??= _cards[^1]).Of.AddRange(_away);
	}

	private void Back()
	{
		_presence?.Dispose();
		_presence = null;
		foreach (Notice n in _kept)
		{
			if (CardOf(n.Id) is Card c && c.Notice.Id == n.Id && c.Notice.Stays)
			{
				c.Notice = n;
				Notices.Update(n.Id, n);   // (from now on it has its usual time)
			}
		}
		_kept.Clear();
		if (_away.Count > 0)
		{
			_away.Clear();
			_awayCard = null;
			Notices.UserIsBack();
			_changed = true;
		}
	}

	private Notice SummaryOf(NoticeHold why, IReadOnlyList<NoticeRef> all) => new Notice
	{
		Id = "summary:" + (++_made).ToString(CultureInfo.InvariantCulture), Kind = NoticeKind.Summary, ProgramName = Brand.Name, When = _w.Now, Silent = true,
		Summary = NoticesRules.Summary(why, all.Select(static r => (r.Program, r.Name, r.Arrival, r.Through)).ToArray())
	};

	// --- a click ---

	protected override Task<NoticeDone> Opening(Notice n, int button, IReadOnlyDictionary<string, string> answers)
	{
		if (n.Kind == NoticeKind.Shell)
		{
			Do("gone", () => TakeAwayQuiet(n.Id));
			return button == 1 ? UseOurs(false).ContinueWith(static t => t.Result ? NoticeDone.Sent : NoticeDone.Failed, TaskScheduler.Default) : Task.FromResult(NoticeDone.Sent);
		}
		NoticeButton? b = button < 0 ? null : n.Buttons[button];
		if (b?.Act == NoticeAct.Dismiss)
		{
			Do("dismissed", () => Finish(n));
			return Task.FromResult(NoticeDone.Sent);
		}
		if (b?.Act == NoticeAct.Snooze)
		{
			double minutes = b.Beside.Length > 0 && answers.TryGetValue(b.Beside, out string? said) && double.TryParse(said, NumberStyles.None, CultureInfo.InvariantCulture, out double m) && m is >= 1.0 and <= 100000.0 ? m : 9.0;   // (9: Windows' own)
			return Remind(n, _w.Now.AddMinutes(minutes)).ContinueWith(static t => t.Result ? NoticeDone.Sent : NoticeDone.Failed, TaskScheduler.Default);
		}
		// (from within the click, and at once: only now may the other program come to the front)
		return _sources.TryGetValue(n.Id, out NoticeSource? s) ? Ends(_w.Click(n, s, button, answers)) : Ask();

		Task<NoticeDone> Ends(Task<NoticeDone> click) => click.ContinueWith(delegate(Task<NoticeDone> t)
		{
			NoticeDone d = t.IsCompletedSuccessfully ? t.Result : NoticeDone.Failed;
			if (d != NoticeDone.Failed)
			{
				Do("clicked", () => Finish(n));
			}
			return d;
		}, TaskContinuationOptions.ExecuteSynchronously);

		async Task<NoticeDone> Ask()
		{
			try
			{
				return SourceOf(n) is NoticeSource found ? await Ends(_w.Click(n, found, button, answers)).ConfigureAwait(false) : NoticeDone.Failed;
			}
			catch (System.IO.IOException)
			{
				return NoticeDone.Failed;
			}
		}
	}

	private NoticeSource? SourceOf(Notice n)
	{
		if (_sources.TryGetValue(n.Id, out NoticeSource? s))
		{
			return s;
		}
		using NoticesBook? book = _w.Book(out _);
		return n.Number > 0L && book?.Row(n.Number) is NoticeRow row && row.Id == n.Id ? NoticesStore.Read(row, "", null, pictures: false).Source : n.Kind == NoticeKind.Balloon ? NoticeSource.None : null;
	}

	private void TakeAwayQuiet(string id)
	{
		if (CardOf(id) is Card c)
		{
			_cards.Remove(c);
		}
	}

	// Done with it: out of our list and out of Windows'. A browser's page may still need its own until its window is there.
	private void Finish(Notice n)
	{
		List<NoticeRef> all = Refs(n.Id);
		TakeAwayQuiet(n.Id);
		Forget(all);
		bool page = n.Program.StartsWith("Chrome", StringComparison.OrdinalIgnoreCase) || n.Program.StartsWith("MSEdge", StringComparison.OrdinalIgnoreCase) || n.Program.StartsWith("Brave", StringComparison.OrdinalIgnoreCase) || n.Program.StartsWith("Vivaldi", StringComparison.OrdinalIgnoreCase) || n.Program.StartsWith("Opera", StringComparison.OrdinalIgnoreCase);
		if (page)
		{
			After(4000.0, "out of Windows' list", () => Out(all));
		}
		else
		{
			Out(all);
		}
	}

	private void Forget(List<NoticeRef> all)
	{
		foreach (NoticeRef r in all)
		{
			_unseen.Remove(r.Id);
			_removed.Add(r.Id);
			_held.RemoveAll(h => h.Id == r.Id);
			_away.RemoveAll(h => h.Id == r.Id);
			_balloons.RemoveAll(b => b.Id == r.Id);
			_sources.TryRemove(r.Id, out _);
		}
		Show();
		_changed = true;
	}

	private void Out(List<NoticeRef> all)
	{
		foreach (NoticeRef r in all.Where(static r => r.Number > 0L))
		{
			_w.Remove(r.Number);
		}
	}

	internal override Task<bool> Remind(Notice n, DateTimeOffset at)
	{
		if (n.MadeUp || n.Kind != NoticeKind.Program)
		{
			return Task.FromResult(false);
		}
		TaskCompletionSource<bool> done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		Do("remind", delegate
		{
			bool ok = false;
			try
			{
				ok = SourceOf(n) is { Xml.Length: > 0 } s && _w.Later(n.Program, s.Xml, n.Tag, n.Group, at);
				if (ok)
				{
					_planned.Add(TextOf(n));
					Finish(n);
				}
				else
				{
					_noPlan.Add(n.Program);
				}
			}
			finally
			{
				done.TrySetResult(ok);
			}
		});
		return done.Task;
	}
}
