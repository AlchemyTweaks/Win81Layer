#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace Win81Layer;

// The list, what is cleared in it, the programs, and what others read of all this.
internal sealed partial class NoticesWatch
{
	private sealed record Row(Notice Notice, NoticeSource Source, List<NoticeRef> Of, bool Seen);

	private bool _open;

	private List<Row> _rows = new List<Row>();   // the newest first; only while the list is open

	private HashSet<string> _fresh = new HashSet<string>();   // had not been seen when it was opened

	private readonly HashSet<string> _removed = new HashSet<string>();   // gone for us; Windows may still have it for a moment

	private volatile IReadOnlyList<NoticeItem> _list = Array.Empty<NoticeItem>();

	internal override IReadOnlyList<NoticeItem> List => _list;

	internal override void ListOpened() => Do("list opened", delegate
	{
		_open = true;
		_fresh = _unseen.Keys.ToHashSet();
		_unseen.Clear();
		_changed = true;
		Build();
	});

	internal override void ListClosed() => Do("list closed", delegate
	{
		Commit();
		_open = false;
		_rows = new List<Row>();
		_list = Array.Empty<NoticeItem>();
		_fresh.Clear();
		_changed = true;
	});

	private void Build()
	{
		try
		{
			BuildRows();
		}
		catch (System.IO.IOException)
		{
			After(300.0, "the list again", delegate
			{
				if (_open)
				{
					Build();
				}
			});
		}
	}

	// Everything Windows keeps, read anew. What was there before is taken over as it was: its pictures are made already.
	private void BuildRows()
	{
		using NoticesBook? book = _w.Book(out _);
		if (book == null)
		{
			return;
		}
		List<NoticeRow> kept = book.All();
		_removed.IntersectWith(kept.Select(static r => r.Id));
		Dictionary<string, Row> had = _rows.ToDictionary(static r => r.Notice.Id);
		List<Row> rows = new List<Row>();
		NoticeNow now = Around();
		int made = 0;
		foreach (NoticeRow r in kept)
		{
			Beat();
			NoticeRule rule = _c.Rule(r.Program);
			if (r.Condensed || Over(r) || rule.Place == NoticePlace.Off || _balloons.Exists(b => b.Id == r.Id))
			{
				continue;
			}
			NoticeRef of = new NoticeRef(r.Id, r.Number, r.Arrival, r.Program, NameOf(r.Program), NoticeHold.None, false);
			if (had.TryGetValue(r.Id, out Row? was))
			{
				rows.Add(was with { Notice = was.Notice with { Count = 1 }, Of = new List<NoticeRef> { of } });
				continue;
			}
			Notice n;
			NoticeSource s;
			try
			{
				(n, s) = Read(r);
			}
			catch (Exception ex)
			{
				_w.Log($"one of {r.Program} in the list: {ex.GetType().Name}");
				(n, s) = Bare(r);   // (one that cannot be read must not take the others with it)
			}
			n = n with { Hide = NoticesRules.Verdict(QuietIn(now), new NoticeWho(NoticeOwner.Ours), rule, false, false, _c).Hide, Chat = _c.Together ? NoticesRules.Chat(n.Header, n.Group, n.Tag, n.Title, false, _people.Contains(n.Program)) : "" };
			_sources[n.Id] = s;
			rows.Add(new Row(n, s, new List<NoticeRef> { of }, !_fresh.Contains(r.Id)));
			if (++made == 12)   // (a screenful is there at once, the rest follows)
			{
				_rows = Joined(rows);
				Show();
				Publish();
				Notices.Tell();
			}
		}
		foreach (Notice b in _balloons)
		{
			rows.Add(new Row(b with { Count = 1 }, _sources.GetValueOrDefault(b.Id) ?? NoticeSource.None, new List<NoticeRef> { new NoticeRef(b.Id, 0L, b.When.ToFileTime(), b.Program, b.Name, NoticeHold.None, false) }, !_fresh.Contains(b.Id)));
		}
		_rows = Joined(rows);
		Show();
		_changed = true;
	}

	// The same words of the same program within ten minutes are one row.
	private static List<Row> Joined(List<Row> rows)
	{
		List<Row> all = new List<Row>();
		Dictionary<UInt128, int> last = new Dictionary<UInt128, int>();
		foreach (Row r in rows.OrderByDescending(static r => r.Notice.When))
		{
			UInt128 text = TextOf(r.Notice);
			if (last.TryGetValue(text, out int at) && all[at].Notice.When - r.Notice.When <= SameText && r.Notice.Program == all[at].Notice.Program)
			{
				Row one = all[at];
				all[at] = one with { Notice = one.Notice with { Count = one.Notice.Count + 1 }, Of = one.Of.Concat(r.Of).ToList(), Seen = one.Seen && r.Seen };
				continue;
			}
			last[text] = all.Count;
			all.Add(r);
		}
		return all;
	}

	private void Show() => _list = _rows.Where(r => !r.Of.Exists(o => _removed.Contains(o.Id) || _cleared.Exists(c => c.Id == o.Id))).Select(static r => new NoticeItem(r.Notice, r.Seen)).ToArray();

	// What stands behind one name: a row of the list, a card, or only one in Windows' book.
	private List<NoticeRef> Refs(string id)
	{
		List<NoticeRef> all = new List<NoticeRef>();
		if (CardOf(id) is { Notice.Kind: NoticeKind.Program or NoticeKind.Balloon } c)
		{
			all.AddRange(c.Of);
		}
		if (_rows.Find(r => r.Of.Exists(o => o.Id == id)) is Row row)
		{
			all.AddRange(row.Of);
		}
		if (all.Count == 0)
		{
			int at = id.IndexOf('@');
			if (_unseen.TryGetValue(id, out NoticeRef known))
			{
				all.Add(known);
			}
			else if (at > 0 && long.TryParse(id.AsSpan(0, at), NumberStyles.None, CultureInfo.InvariantCulture, out long number) && long.TryParse(id.AsSpan(at + 1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out long arrival))
			{
				all.Add(new NoticeRef(id, number, arrival, "", "", NoticeHold.None, false));
			}
		}
		return all.DistinctBy(static r => r.Id).ToList();
	}

	// --- cleared, and had back ---

	internal static readonly TimeSpan UndoFor = TimeSpan.FromSeconds(10.0);

	private readonly List<NoticeRef> _cleared = new List<NoticeRef>();

	private readonly List<NoticeRef> _clearedUnseen = new List<NoticeRef>();

	private int _clearedCount;

	private DateTimeOffset _clearedUntil;

	private IDisposable? _commit;

	private volatile NoticeCleared? _clearedNow;

	internal override NoticeCleared? Cleared => _clearedNow;

	internal override void Clear(IReadOnlyList<string>? ids)
	{
		string[]? some = ids?.ToArray();
		Do("clear", delegate
		{
			List<List<NoticeRef>> all;
			if (some != null)
			{
				all = some.Distinct().Select(Refs).ToList();
			}
			else if (_open)
			{
				all = _rows.Select(static r => r.Of.ToList()).ToList();   // (copies: a row whose own list is emptied would be seen again)
			}
			else
			{
				using NoticesBook? book = _w.Book(out _);
				all = (book?.All() ?? new List<NoticeRow>()).Select(static r => new NoticeRef(r.Id, r.Number, r.Arrival, r.Program, "", NoticeHold.None, false)).Concat(_balloons.Select(static b => new NoticeRef(b.Id, b.Number, b.When.ToFileTime(), b.Program, b.Name, NoticeHold.None, false))).DistinctBy(static r => r.Id).Select(static r => new List<NoticeRef> { r }).ToList();
			}
			foreach (List<NoticeRef> one in all)
			{
				one.RemoveAll(r => _removed.Contains(r.Id) || _cleared.Exists(c => c.Id == r.Id));
			}
			all.RemoveAll(static a => a.Count == 0);
			if (all.Count == 0)
			{
				return;
			}
			_clearedCount += all.Count;
			foreach (NoticeRef r in all.SelectMany(static a => a))
			{
				_cleared.Add(r);
				TakeAway(r.Id);
				if (_unseen.Remove(r.Id, out NoticeRef unseen))
				{
					_clearedUnseen.Add(unseen);
				}
			}
			_clearedUntil = _w.Now + UndoFor;
			_commit?.Dispose();
			_commit = _w.After(UndoFor, () => Do("cleared for good", Commit));
			Show();
			_changed = true;
		});
	}

	internal override void Undo() => Do("undo", delegate
	{
		if (_cleared.Count == 0)
		{
			return;
		}
		foreach (NoticeRef r in _clearedUnseen)
		{
			_unseen[r.Id] = r;
		}
		Uncleared();
	});

	private void Uncleared()
	{
		_cleared.Clear();
		_clearedUnseen.Clear();
		_clearedCount = 0;
		_commit?.Dispose();
		_commit = null;
		Show();
		_changed = true;
	}

	private void Commit()
	{
		if (_cleared.Count == 0)
		{
			return;
		}
		List<NoticeRef> all = _cleared.ToList();
		Forget(all);
		Uncleared();
		Out(all);
	}

	internal override void Remove(string id) => Do("remove", delegate
	{
		List<NoticeRef> all = Refs(id);
		TakeAway(id);
		Forget(all);
		Out(all);
	});

	// --- the programs, for the page ---

	internal override Task<IReadOnlyList<NoticeProgram>> Programs()
	{
		TaskCompletionSource<IReadOnlyList<NoticeProgram>> done = new TaskCompletionSource<IReadOnlyList<NoticeProgram>>(TaskCreationOptions.RunContinuationsAsynchronously);
		_w.Run(delegate
		{
			List<NoticeProgram> all = new List<NoticeProgram>();
			try
			{
				NoticesChoices c = _c = NoticesChoices.Of(_w.Settings, _c);
				Dictionary<string, long> sent = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
				using (NoticesBook? book = _w.Book(out _))
				{
					foreach (NoticeRow r in book?.All() ?? new List<NoticeRow>())
					{
						sent.TryAdd(r.Program, r.Arrival);
					}
				}
				foreach (string p in NoticesSwitch.Programs().Concat(sent.Keys).Concat(c.Rules.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
				{
					NoticeKey key = NoticesSwitch.Read(p);
					long last = Math.Max(key.Added, sent.GetValueOrDefault(p));
					// (Windows has a key for many parts of itself that have never said anything, and we have made some beforehand)
					if (last == 0L && !c.Rules.ContainsKey(p) && (key.Note == NoticesSwitch.New || p.StartsWith("Windows.", StringComparison.OrdinalIgnoreCase) || p.StartsWith("Microsoft.Windows.", StringComparison.OrdinalIgnoreCase)))
					{
						continue;
					}
					NoticeWho who = NoticesRules.Who(p, in key, c);
					all.Add(new NoticeProgram(p, _w.NameOf(p), _w.IconOf(p), who.By == NoticeOwner.Ours && !Having ? new NoticeWho(NoticeOwner.Windows, NoticeWhy.NotNow) : who, c.Rule(p), last > 0L ? NoticesStore.At(last) : null));
				}
			}
			catch (Exception ex)
			{
				_w.Log("programs: " + ex.GetType().Name);
			}
			finally
			{
				done.TrySetResult(all.OrderBy(static p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToArray());
			}
		});
		return done.Task;
	}

	internal override void SetRule(string program, NoticeRule rule)
	{
		if (program.Length == 0 || program.Contains('\n'))
		{
			return;
		}
		Do("rule", delegate
		{
			_w.Save(delegate(AppSettings s)
			{
				Dictionary<string, NoticeRule> all = NoticesRules.Rules(s.NoticesPrograms);
				all[program] = rule;
				s.NoticesPrograms = NoticesRules.Rules(all);
			});
			_c = NoticesChoices.Of(_w.Settings, _c);
			if (rule.By == NoticeOwner.Ours)
			{
				_left.Remove(program);
			}
			Sort(new[] { program });
			if (_open)
			{
				Build();
			}
			_changed = true;
		});
	}

	// --- what others read ---

	private volatile NoticeCount _count = NoticeCount.No;

	private volatile NoticeSummary? _missed;

	private volatile IReadOnlyList<NoticeMuted> _muted = Array.Empty<NoticeMuted>();

	internal override NoticeCount Count => _count;

	internal override NoticeSummary? Missed => _missed;

	internal override IReadOnlyList<NoticeMuted> Muted => _muted;

	private void Publish()
	{
		NoticeShare[] by = _unseen.Values.GroupBy(static r => r.Program, StringComparer.OrdinalIgnoreCase).OrderByDescending(static g => g.Max(static r => r.Arrival)).Select(static g => new NoticeShare(g.Key, g.First().Name, g.Count())).ToArray();
		_count = by.Length == 0 ? NoticeCount.No : new NoticeCount(_unseen.Count, by);
		_missed = _held.Count == 0 || !_c.Missed ? null : NoticesRules.Summary(_held.Min(static h => h.Why), _held.Select(static r => (r.Program, r.Name, r.Arrival, r.Through)).ToArray());
		_clearedNow = _cleared.Count == 0 ? null : new NoticeCleared(_clearedCount, _clearedUntil);
		_muted = _c.Muted.Where(m => m.Value == null || m.Value > _w.Now).Select(m => _mutedNames.TryGetValue(m.Key, out (string Program, string Words) n) ? new NoticeMuted(m.Key, n.Program, n.Words, m.Value) : new NoticeMuted(m.Key, "", "", m.Value)).ToArray();
		_holds = _held.Count > 0 || _away.Count > 0;
	}
}
