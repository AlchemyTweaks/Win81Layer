#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

namespace Win81Layer;

// When it is quiet, why, until when, and what was held back meanwhile. Nothing watches for the end of a game or a film: what is held is looked at
// whenever the shell's own clock ticks (Front), and only while something is held.
internal sealed partial class NoticesWatch
{
	private readonly List<NoticeRef> _held = new List<NoticeRef>();

	private volatile bool _holds;

	private NoticeNow? _around;   // asked once for all that came together

	private NoticeNow Around()
	{
		try
		{
			return _around ??= _w.Around();
		}
		catch (Exception ex)
		{
			_w.Log("what holds just now was not told: " + ex.GetType().Name);
			return _around = new NoticeNow { At = _w.Now };   // (a card then, and without a sound: whether something records is not known)
		}
	}

	// Switched off by hand while a mode or the hours still hold: not before the next one.
	private string? _skipMode;

	private DateTimeOffset _skipHours;

	// What the engine knows itself.
	private NoticeNow QuietIn(NoticeNow now)
	{
		DateTimeOffset at = _w.Now;
		(string Id, string Name, DateTimeOffset? Ends)? mode = _w.Mode;
		if (mode?.Id != _skipMode)
		{
			_skipMode = null;
		}
		return now with
		{
			At = at,
			Quiet = _c.Quiet > at,
			QuietUntil = _c.Quiet == DateTimeOffset.MaxValue ? null : _c.Quiet,
			Hours = at >= _skipHours && NoticesRules.Within(_c.Hours, at.LocalDateTime.TimeOfDay),
			Mode = mode is { } m && _skipMode == null ? m.Name.Length > 0 ? m.Name : m.Id : ""
		};
	}

	private volatile NoticeQuiet _quiet = NoticeQuiet.No;

	internal override NoticeQuiet Quiet => _quiet;

	private NoticeQuiet QuietNow(NoticeNow now) => !_c.On ? NoticeQuiet.No
		: _held.Count > 0 && _c.AutoQuiet && now.Game ? new NoticeQuiet(NoticeHold.Game)
		: _held.Count > 0 && _c.AutoQuiet && now.Full ? new NoticeQuiet(NoticeHold.Full)
		: _held.Count > 0 && _c.AutoQuiet && now.Presenting ? new NoticeQuiet(NoticeHold.Presenting)
		: _held.Count > 0 && _c.AutoQuiet && now.Recording == true ? new NoticeQuiet(NoticeHold.Recording)
		: now.Quiet ? new NoticeQuiet(NoticeHold.Quiet, now.QuietUntil)
		: now.Hours ? new NoticeQuiet(NoticeHold.Hours, NoticesRules.Border(_c.Hours, now.At))
		: now.Mode.Length > 0 ? new NoticeQuiet(NoticeHold.Mode, _w.Mode?.Ends, now.Mode)
		: _held.Count > 0 && now.WindowsQuiet ? new NoticeQuiet(NoticeHold.WindowsQuiet) : NoticeQuiet.No;

	private IDisposable? _border;

	private DateTimeOffset? _borderAt;

	// One of the reasons began or ended, by hand or by the clock. The next time the clock does it there is one timer for it, and else none.
	private void QuietChanged()
	{
		Renew();
		DateTimeOffset now = _w.Now;
		if (_c.Quiet is DateTimeOffset until && until <= now)
		{
			_w.Save(static s => s.NoticesQuietUntil = "");
			_c = NoticesChoices.Of(_w.Settings, _c);
		}
		NoticeQuiet q = QuietNow(QuietIn(_held.Count > 0 ? Around() : new NoticeNow()));
		if (q != _quiet)
		{
			_quiet = q;
			_changed = true;
		}
		DateTimeOffset? next = _c.On ? new[] { _c.Quiet == DateTimeOffset.MaxValue ? null : _c.Quiet, NoticesRules.Border(_c.Hours, now), _skipHours > now ? _skipHours : null }.Where(static t => t != null).DefaultIfEmpty(null).Min() : null;
		if (next != _borderAt)
		{
			_border?.Dispose();
			_borderAt = next;
			_border = next == null ? null : After((next.Value - now).TotalMilliseconds + 20.0, "quiet by the clock", delegate
			{
				_borderAt = null;
				QuietChanged();
			});
		}
		Free();
	}

	internal override void SetQuiet(bool on, DateTimeOffset? until = null) => Do("quiet", delegate
	{
		_w.Save(s => s.NoticesQuietUntil = !on ? "" : until?.ToString("o", System.Globalization.CultureInfo.InvariantCulture) ?? "on");
		_c = NoticesChoices.Of(_w.Settings, _c);
		_skipMode = on ? null : _w.Mode?.Id;
		_skipHours = !on && NoticesRules.Within(_c.Hours, _w.Now.LocalDateTime.TimeOfDay) ? NoticesRules.Border(_c.Hours, _w.Now) ?? default : default;
		QuietChanged();
		_changed = true;
	});

	// A focus mode began or ended.
	internal static void ModeChanged() => Current?.Do("mode", Current.QuietChanged);

	// The focus modes set our own quiet and leave Windows' alone: some programs send nothing at all while that is on.
	internal static bool LeavesWindowsQuiet => Current is NoticesWatch { Leaves: true };

	// --- what was held ---

	private static long _looked;

	// From the shell's own clock, on the screen thread: nothing, as long as nothing is held.
	internal static void Front()
	{
		if (Current is not { _holds: true } w)
		{
			return;
		}
		long now = Environment.TickCount64;
		if (now - _looked >= 900L)
		{
			_looked = now;
			w.Do("held", w.Fronted);
		}
	}

	internal void Fronted()
	{
		_around = null;
		if (_away.Count > 0 && _w.UserTouched)
		{
			Back();
		}
		QuietChanged();
	}

	private DateTimeOffset? _freeSince;

	internal static readonly TimeSpan Settle = TimeSpan.FromSeconds(2.0);   // a film that is switched to the next one is not over

	// The reason is over: one card for all that came meanwhile. One alone comes itself.
	private void Free(bool atOnce = false)
	{
		if (_held.Count == 0 || !Having)
		{
			_freeSince = null;
			return;
		}
		DateTimeOffset now = _w.Now;
		NoticeRuling say = NoticesRules.Verdict(QuietIn(Around()), new NoticeWho(NoticeOwner.Ours), NoticesRules.Plain, false, false, _c);
		if (say.Say != NoticeVerdict.Show)
		{
			_freeSince = null;
			return;
		}
		if (!atOnce && _freeSince == null)
		{
			_freeSince = now;
			After(Settle.TotalMilliseconds, "is it over", delegate
			{
				_around = null;
				Free();
			});
			return;
		}
		if (!atOnce && now - _freeSince < Settle)
		{
			return;
		}
		_freeSince = null;
		List<NoticeRef> had = _held.ToList();
		try
		{
			Tell(say.Hide);
		}
		catch (System.IO.IOException)
		{
			_held.Clear();
			_held.AddRange(had);   // (the next time)
		}
	}

	private void Tell(bool hide)
	{
		List<NoticeRef> all = _held.DistinctBy(static h => h.Id).ToList();
		using NoticesBook? book = _c.Missed ? _w.Book(out _) : null;
		if (_c.Missed && book == null)
		{
			return;   // (Windows is writing in it: the next time)
		}
		_held.Clear();
		_changed = true;
		Handled(all.Max(static h => h.Arrival));
		QuietChanged();
		if (book == null)
		{
			return;
		}
		// What its program has taken back meanwhile, or what has run out, is not missed.
		long time = Time;
		all.RemoveAll(h => !_balloons.Exists(b => b.Id == h.Id) && !(book.Row(h.Number) is NoticeRow r && r.Id == h.Id && (r.Expiry <= 0L || r.Expiry > time)));
		if (all.Count == 0)
		{
			return;
		}
		if (all.Count == 1)
		{
			NoticeRef one = all[0];
			Notice? n = _balloons.Find(b => b.Id == one.Id);
			if (n == null && book.Row(one.Number) is { Condensed: false } row)
			{
				(n, NoticeSource s) = Read(row);
				_sources[n.Id] = s;
			}
			if (n != null)
			{
				Hand(n with { Silent = true, Hide = hide || _c.Rule(n.Program).Hide, Stays = n.Stays || _c.Rule(n.Program).Place == NoticePlace.BannerStays }, one);
				return;
			}
		}
		Hand(SummaryOf(all.Min(static h => h.Why), all), null);
	}

	// --- single chats, and programs that come through ---

	private readonly Dictionary<string, (string Program, string Words)> _mutedNames = new Dictionary<string, (string, string)>();

	private bool IsMuted(string program, string chat) => chat.Length > 0 && _c.Muted.Count > 0 && _c.Muted.TryGetValue(NoticesRules.MuteKey(_c.Salt, program, chat), out DateTimeOffset? until) && (until == null || until > _w.Now);

	internal override void Mute(Notice n, DateTimeOffset? until)
	{
		if (n.MadeUp || n.Chat.Length == 0)
		{
			return;
		}
		Do("mute", delegate
		{
			string key = "";
			_w.Save(delegate(AppSettings s)
			{
				(string salt, Dictionary<string, DateTimeOffset?> all) = NoticesRules.Muted(s.NoticesMuted);
				salt = salt.Length > 0 ? salt : Guid.NewGuid().ToString("N");
				key = NoticesRules.MuteKey(salt, n.Program, n.Chat);
				all[key] = until;
				s.NoticesMuted = NoticesRules.Muted(salt, all.Where(m => m.Value == null || m.Value > _w.Now));
			});
			_mutedNames[key] = (n.Program, n.Title);
			_c = NoticesChoices.Of(_w.Settings, _c);
			_changed = true;
		});
	}

	internal override void Unmute(string key) => Do("unmute", delegate
	{
		_w.Save(delegate(AppSettings s)
		{
			(string salt, Dictionary<string, DateTimeOffset?> all) = NoticesRules.Muted(s.NoticesMuted);
			all.Remove(key);
			s.NoticesMuted = NoticesRules.Muted(salt, all);
		});
		_c = NoticesChoices.Of(_w.Settings, _c);
		_changed = true;
	});

	internal override void LetThrough(string program, bool on)
	{
		if (program.Length == 0 || program.Contains('|'))
		{
			return;
		}
		Do("through", delegate
		{
			_w.Save(s => s.NoticesThrough = string.Join("|", s.NoticesThrough.Split('|', StringSplitOptions.RemoveEmptyEntries).Where(p => !p.Equals(program, StringComparison.OrdinalIgnoreCase)).Concat(on ? new[] { program } : Array.Empty<string>())));
			_c = NoticesChoices.Of(_w.Settings, _c);
			_changed = true;
		});
	}

	internal override bool LetsThrough(string program) => _c.Through.Contains(program);
}
