#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// Both halves together, as in the launcher: a row in a made-up book of Windows, the engine, the rules, a real card off the screen, a click on it,
// the way it takes, and the row taken out again.
internal static partial class NoticesDiagnostics
{
	private static readonly (string Name, Action Check)[] WholeParts =
	{
		("whole way", FromRowToClick),
		("whole list", TheWholeList),
		("whole storm", StormOnTheScreen),
		("whole back", BackUnderIt),
		("whole own", CardsOfOurOwn)
	};

	// The real surface, and a list of what it was given and what became of it.
	private sealed class Seer : NoticesScreen
	{
		internal readonly NoticesSurface Of = new NoticesSurface();

		internal readonly List<(string Id, Notice N, NoticeTaken How, DateTimeOffset At)> Shown = new List<(string, Notice, NoticeTaken, DateTimeOffset)>();

		internal required Func<DateTimeOffset> Clock;

		internal readonly HashSet<string> Away = new HashSet<string>();

		internal override NoticeTaken Show(Notice n)
		{
			NoticeTaken t = Of.Show(n);
			Shown.Add((n.Id, n, t, Clock()));
			return t;
		}

		internal override NoticeTaken Update(string id, Notice n)
		{
			NoticeTaken t = Of.Update(id, n);
			if (n.Id != id)
			{
				Shown.Add((n.Id, n, t, Clock()));
			}
			return t;
		}

		internal override void TakeAway(string id)
		{
			Away.Add(id);
			Of.TakeAway(id);
		}

		// (one that came in the same moment as the way back leaves before its first picture)
		internal override void TakeAllAway()
		{
			Away.UnionWith(Shown.Where(x => (Clock() - x.At).TotalMilliseconds < 50.0).Select(static x => x.Id));
			Of.TakeAllAway();
		}

		internal override void UserIsBack() => Of.UserIsBack();

		internal override bool ListOpen => Of.ListOpen;

		internal override void ToggleList(System.Windows.Forms.Screen? on = null) => Of.ToggleList(on);

		internal override void NextCard() => Of.NextCard();

		// In how many places a person could see it: a banner of Windows, and a card, a counting card or the list of ours.
		internal int Seen(Sent s) => (s.Windows ? 1 : 0) + (s.Windows && Away.Contains(s.Id) ? 0 : Shown.Count(x => x.Id == s.Id && x.How != NoticeTaken.Failed));
	}

	private static void Both(Action<Pretend, NoticesWatch, Seer> what, StyleKind kind = StyleKind.Mac, bool told = true, params string[] programs)
	{
		using Pretend w = new Pretend();
		foreach (string p in programs)
		{
			w.Has(p, banner: 1);
		}
		Seer s = new Seer { Clock = () => w.At };
		Notices.Screen = s;
		NoticesTime.QaTouch = Environment.TickCount64 + 3600000;   // (somebody is there)
		NoticesSounds.QaForget();
		(NoticesSurface.QaSpot, NoticesSurface.QaListSpot) = (l => Spot(l), l => Spot(l, list: true));
		try
		{
			Under(kind, true, false, delegate
			{
				NoticesWatch e = NoticesWatch.Begin(false, w);
				Notices.Engine = e;
				if (told)
				{
					NoticesSwitch.Keep("Told", 1L);
				}
				w.Go(0.0);
				what(w, e, s);
			});
		}
		finally
		{
			s.Of.TakeAllAway();
			s.Of.QaColumn?.QaSettle();
			if (s.ListOpen)
			{
				s.ToggleList();
				s.Of.QaList?.QaSettle();
			}
			T.Rest(30);
			(NoticesTime.QaTouch, NoticesSurface.QaSpot, NoticesSurface.QaListSpot) = (null, null, null);
		}
	}

	private static NoticesCard[] Cards(Seer s) => s.Of.QaColumn?.QaCards ?? Array.Empty<NoticesCard>();

	private static MenuItem? Row(ContextMenu? m, string word) => m?.Items.OfType<MenuItem>().FirstOrDefault(i => i.Header as string == word);

	private static void Pick(MenuItem? i) => i?.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, i));

	private static void FromRowToClick()
	{
		const string more = "<actions><input id=\"text\" type=\"text\" placeHolderContent=\"Reply\"/><action content=\"Send\" arguments=\"send\" hint-inputId=\"text\"/><action content=\"Later\" arguments=\"later\"/></actions>";
		foreach (StyleKind kind in Kinds)
		{
			Both((w, e, s) =>
			{
				NoticesBadge badge = new NoticesBadge(static () => null);
				Sent a = w.Send("Zqx.Mail", W + " one", W + " text", attributes: "launch=\"mail 7\"");
				w.Go(200.0);
				badge.Follow();
				T.Check($"{kind}: a row in the book is one card with its words", !a.Windows && s.Seen(a) == 1 && Cards(s) is [{ } c] && c.N.Id == a.Id && c.N.Title == a.Title && c.N.Lines is [W + " text"] && Notices.CardsUp && NoticesSounds.Qa.Count == 1, $"Windows {a.Windows}, {Cards(s).Length} cards, {string.Join(",", NoticesSounds.Qa)}");
				T.Check("... counted at the clock", e.Count.All == 1 && badge.QaWord == "1" && (badge.ToolTip as string ?? "").StartsWith("1 new notification: Mail 1", StringComparison.Ordinal), badge.ToolTip as string ?? "");
				T.Check("... and known as shown as soon as its picture is there", T.Until(() => NoticesSwitch.Number("Seen") == a.Arrival), NoticesSwitch.Number("Seen") - a.Arrival + "");
				w.Clicks = static _ => NoticeDone.Failed;
				s.Of.QaColumn!.Click(Cards(s)[0]);
				w.Go(10.0);
				T.Check("a click that reached nobody: the card stays and says so, and Windows keeps its row", Cards(s) is [{ QaFailed.Length: > 0 }] && w.Removed.Count == 0 && e.Count.All == 1);
				w.Clicks = static _ => NoticeDone.Place;
				NoticesColumn column = s.Of.QaColumn!;
				column.Click(Cards(s)[0]);
				w.Go(10.0);
				badge.Follow();
				T.Check("... one that did: the right way, once, with what the program had given it", w.Clicked.Count == 2 && w.Clicked[1] == (a.Id, -1, "") && w.Ways[1] is { By: NoticeRoute.Receiver, Arguments: "mail 7" }, string.Join(" ", w.Ways));
				T.Check("... the row is out of Windows' book, the card and the number are gone", w.Removed is [var gone] && gone == a.Number && e.Count.All == 0 && badge.QaWord.Length == 0 && Cards(s).Length == 0 && Settled(s.Of, column) && !Notices.CardsUp, $"{w.Removed.Count} {e.Count.All} {Cards(s).Length}");

				Sent q = w.Send("Zqx.Chat", W + " two", W + " question", more: more);
				w.Go(200.0);
				column = s.Of.QaColumn!;
				NoticesCard card = Cards(s)[0];
				card.Unfold(true);
				column.QaSettle();
				card.QaFields[0].Box.Text = "Yes, at ten";
				w.Clicks = static b => b < 0 ? NoticeDone.Place : NoticeDone.Sent;
				Press(card.QaFields[0].Send!);
				w.Go(10.0);
				T.Check("an answer goes to the program with its words", w.Clicked[^1] is (var id, 0, var words) && id == q.Id && words == "text=Yes, at ten" && w.Ways[^1] is { By: NoticeRoute.Receiver, Arguments: "send" } && w.Removed.Contains(q.Number) && Settled(s.Of, column), w.Clicked[^1].Button + " " + w.Ways[^1].Arguments);

				w.Receives = static _ => null;
				Sent none = w.Send("Zqx.Talk", W + " three", W + " question", more: more, attributes: "launch=\"zqx:3\" activationType=\"protocol\"");
				w.Go(200.0);
				column = s.Of.QaColumn!;
				T.Check("a program that cannot be answered from outside: one button that says so", Cards(s)[0].QaKeys.Select(static k => k.Word).SequenceEqual(new[] { "Open to answer" }), string.Join(",", Cards(s)[0].QaKeys.Select(static k => k.Word)));
				Press(Cards(s)[0].QaKeys[0]);
				w.Go(10.0);
				T.Check("... and it opens the place by its link", w.Clicked[^1] == (none.Id, -1, "") && w.Ways[^1] is { By: NoticeRoute.Link, Arguments: "zqx:3" } && w.Removed.Contains(none.Number) && Settled(s.Of, column), w.Ways[^1].Arguments);
			}, kind, true, "Zqx.Mail", "Zqx.Chat", "Zqx.Talk");
		}
		Both(static (w, e, s) =>
		{
			// its time is over
			Sent a = w.Send("Zqx.Mail", W + " a");
			w.Go(200.0);
			NoticesColumn c = s.Of.QaColumn!;
			c.QaTimeIsOver();
			w.Go(10.0);
			T.Check("its time is over: seen, off the screen, still in Windows' book", Settled(s.Of, c) && e.Count.All == 0 && w.Removed.Count == 0);
			// its program takes it back
			Sent b = w.Send("Zqx.Mail", W + " b");
			w.Go(200.0);
			c = s.Of.QaColumn!;
			w.Delete(b);
			w.Send("Zqx.Chat", W + " c");
			w.Go(200.0);
			c.QaSettle();
			T.Check("read on the telephone: its card leaves by itself", Cards(s) is [{ N.Title: W + " c" }] && e.Count.All == 1, Cards(s).Length + "");
			c.QaTimeIsOver();
			_ = Settled(s.Of, c);
			w.Go(10.0);
			// nobody is there
			NoticesTime.QaTouch = Environment.TickCount64 - 600000;
			w.Touched = false;
			Sent d = w.Send("Zqx.Mail", W + " d");
			w.Go(200.0);
			s.Of.QaColumn!.QaTimeIsOver();
			w.Go(10.0);
			s.Of.QaColumn?.QaSettle();
			T.Check("nobody is there: the card stays for as long as that is so", Cards(s) is [{ N.Stays: true }] one && one[0].N.Id == d.Id && double.IsInfinity(s.Of.QaColumn!.QaLeft(0)) && e.Count.All == 1 && w.ToldBack != null, Cards(s).Length + "");
			NoticesTime.QaTouch = Environment.TickCount64 + 3600000;
			w.Touched = true;
			w.ToldBack!();
			w.Go(10.0);
			T.Check("... somebody comes: from then on it has its usual time", Cards(s) is [{ N.Stays: false }] && s.Of.QaColumn!.QaLeft(0) is > 3000.0 and < 13000.0 && w.ToldBack == null, s.Of.QaColumn?.QaLeft(0).ToString("0") ?? "");
			c = s.Of.QaColumn!;
			c.QaTimeIsOver();
			w.Go(10.0);
			T.Check("... and then it goes", Settled(s.Of, c) && e.Count.All == 0);
			NoticesTime.QaTouch = Environment.TickCount64 - 600000;
			s.Of.QaCalm();   // (six within three seconds would be one card)
			w.Send("Zqx.Mail", W + " e");
			w.Go(200.0);
			s.Of.QaColumn!.QaTimeIsOver();
			w.Go(10.0);
			w.Send("Zqx.Chat", W + " f");
			w.Go(200.0);
			T.Check("... the next one stands beside it", Cards(s).Length == 2, Cards(s).Length + "");
			s.Of.QaColumn!.QaTimeIsOver();
			w.Go(10.0);
			s.Of.QaColumn!.QaSettle();
			T.Check("two of them are one card that counts", Cards(s) is [{ N.Summary: { Why: NoticeHold.Away, Count: 2 } }] && e.Count.All == 2, Cards(s).Length + " " + e.Count.All);
			NoticesTime.QaTouch = Environment.TickCount64 + 3600000;
			w.ToldBack!();
			w.Go(10.0);
			T.Check("... with its usual time when somebody comes", s.Of.QaColumn!.QaLeft(0) is > 9000.0 and < 14000.0, s.Of.QaColumn!.QaLeft(0).ToString("0"));
		}, StyleKind.Windows11, true, "Zqx.Mail", "Zqx.Chat");
	}

	private static void TheWholeList() => Both(static (w, e, s) =>
	{
		Sent a = w.Send("Zqx.Mail", W + " a", attributes: "launch=\"a\""), b = w.Send("Zqx.Chat", W + " b"), c = w.Send("Zqx.Mail", W + " c");
		w.Go(1000.0);
		NoticesColumn? column = s.Of.QaColumn;
		s.ToggleList();
		w.Go(10.0);
		_ = Settled(s.Of, column);
		NoticesList l = s.Of.QaList!;
		l.QaSettle();
		T.Check("the list has what Windows' book has, and all of it counts as seen", s.ListOpen && e.List.Count == 3 && l.QaCards.Sum(static x => x.Stands) == 3 && e.Count.All == 0 && s.Of.QaColumn == null, $"{e.List.Count} {l.QaCards.Length} {e.Count.All}");
		Sent d = w.Send("Zqx.Chat", W + " d");
		w.Go(200.0);
		l.QaSettle();
		T.Check("... one that comes now is in it and on no card", s.Seen(d) == 1 && e.List.Count == 4 && e.List[0].Notice.Id == d.Id && s.Of.QaColumn == null && e.Count.All == 0, e.List.Count + " " + e.Count.All);
		foreach (NoticesCard pile in l.QaCards.Where(static x => x.Under > 0).ToArray())
		{
			l.Click(pile);
			l.QaSettle();
		}
		l.Click(l.QaCards.First(x => x.N.Id == a.Id));
		w.Go(10.0);
		T.Check("... a click in it takes the same way", w.Clicked is [var k] && k == (a.Id, -1, "") && w.Ways[0].Arguments == "a" && w.Removed is [var gone] && gone == a.Number && e.List.All(i => i.Notice.Id != a.Id), w.Clicked.Count + "");
		if (!s.ListOpen)
		{
			s.ToggleList();
			w.Go(10.0);
		}
		l = s.Of.QaList!;
		l.QaSettle();
		l.Key_(Key.Delete, ModifierKeys.Control | ModifierKeys.Shift, true);
		w.Go(1000.0);
		bool kept = w.Removed.Count == 1 && e.List.Count == 0;
		l.Key_(Key.Z, ModifierKeys.Control, true);
		w.Go(20000.0);
		T.Check("all cleared, and back: Windows' book has not changed", kept && e.List.Count == 3 && w.Removed.Count == 1, $"{kept} {e.List.Count} {w.Removed.Count}");
		l.Key_(Key.Delete, ModifierKeys.Control | ModifierKeys.Shift, true);
		w.Go(10100.0);
		T.Check("... cleared and left: out of Windows' book too", e.List.Count == 0 && w.Removed.Count == 4 && new[] { b, c, d }.All(x => w.Removed.Contains(x.Number)), w.Removed.Count + "");
		// the way back, two clicks from the clock
		l.QaMenuOfHead();
		Pick(Row(l.QaMenu, "Let Windows show them"));
		Pump();
		T.Check("\"Let Windows show them\": everything is given back with the click", w.Notes == 0 && w.On("Zqx.Mail") && w.On("Zqx.Chat") && !w.Kept.OwnNotices && e.State == NoticesState.Windows && !Notices.Ours, w.Notes + " " + e.State);
		w.Go(10.0);
		l.QaSettle();
		Sent f = w.Send("Zqx.Mail", W + " f");
		w.Go(1000.0);
		T.Check("... and the next one is Windows'", f.Windows && s.Seen(f) == 1 && s.Of.QaColumn == null && T.Until(() => !s.ListOpen, 2000), $"{f.Windows} {s.Seen(f)}");
	}, StyleKind.Windows11, true, "Zqx.Mail", "Zqx.Chat");

	private static void StormOnTheScreen()
	{
		foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows81 })
		{
			Both((w, e, s) =>
			{
				Random r = new Random(81);
				List<Sent> sent = new List<Sent>();
				int most = 0;
				for (int i = 0; i < 200; i++)
				{
					sent.Add(w.Send("Zqx.P" + r.Next(6), W + " " + i, readable: r.Next(4) == 0 ? r.Next(1, 1600) : 0.0, reads: 46.0 + r.Next(40), tells: 90.0 + r.Next(60)));
					w.Go(15.0);
					most = Math.Max(most, Cards(s).Length);
				}
				w.Go(10000.0);
				s.Of.QaColumn?.QaSettle();
				int[] seen = sent.Select(s.Seen).ToArray();
				NoticesCard? sum = Cards(s).FirstOrDefault(static c => c.N.Summary != null);
				int alone = Cards(s).Count(static c => c.N.Summary == null);
				T.Check($"{kind}: 200 in 3 s, readable in any order: each handed over exactly once", seen.All(static n => n == 1), $"missing {seen.Count(static n => n == 0)}, twice {seen.Count(static n => n > 1)}, by Windows {sent.Count(static x => x.Windows)}");
				T.Check("... on the screen one card that counts them all", sum?.N.Summary is { Why: NoticeHold.Storm, Count: 200 } && Cards(s).Length == 1 && most <= NoticesColumn.AtMost, $"{sum?.N.Summary?.Count} and {alone} beside it, at most {most} at once");
				T.Check("... counted at the clock, and nothing waits any more", e.Count.All == 200 && e.Count.By.Sum(static b => b.Count) == 200 && w.Waiting == 0, $"{e.Count.All} {w.Waiting}");
				T.Check("... a start after this does not take them for missed", NoticesSwitch.Number("Seen") == sent.Max(static x => x.Arrival));
				NoticesColumn? column = s.Of.QaColumn;
				s.ToggleList();
				w.Go(100.0);
				T.Check("... and every one of them is in the list", e.List.Select(static i => i.Notice.Title).ToHashSet().SetEquals(sent.Select(static x => x.Title)) && e.List.Count == 200, e.List.Count + "");
				_ = Settled(s.Of, column);
			}, kind, true, Enumerable.Range(0, 6).Select(static i => "Zqx.P" + i).ToArray());
		}
	}

	// The switch is used while they come: whoever shows them, each is seen once. Windows takes the switch as it stands 41 to 80 ms after one came, and
	// tells us of it after 90 to 150.
	private static void BackUnderIt()
	{
		Both(static (w, e, s) =>
		{
			Random r = new Random(5);
			int lost = 0, twice = 0, windows = 0, gap = 0, shown = 0;
			for (int i = 0; i < 300; i++)
			{
				double reads = 41.0 + r.Next(40), tells = 90.0 + r.Next(60), at = r.Next(0, 300);
				int wait = r.Next(0, 250);
				bool on = !w.Kept.OwnNotices;
				s.Of.QaCalm();
				s.Shown.Clear();
				s.Away.Clear();
				w.Go(wait);
				Sent one = w.Send("Zqx.P" + i % 6, W + " " + i, reads: reads, tells: tells, shows: 300.0 + r.Next(500));
				w.Go(at);
				_ = e.UseOurs(on);
				w.Go(20000.0);
				int seen = s.Seen(one);
				bool between = !on && at >= reads && at <= tells;   // (Windows had looked already, and we had not been told yet)
				gap += between && seen == 0 ? 1 : 0;
				lost += seen == 0 && !between ? 1 : 0;
				if (seen != 1 && !between && shown++ < 12)
				{
					T.Note($"     on {on}, at {at:0}, reads {reads:0}, tells {tells:0}, seen {seen}, Windows {one.Windows}: {Last(w)}");
				}
				twice += seen > 1 ? 1 : 0;
				windows += one.Windows ? 1 : 0;
				s.Of.QaColumn?.QaTimeIsOver();
				s.Of.QaColumn?.QaSettle();
			}
			T.Check("the switch 300 times around one of them: none twice, none lost", lost == 0 && twice == 0 && windows is > 100 and < 200, $"lost {lost}, twice {twice}, by Windows {windows}; {gap} came in the last tenth of a second before the way back: they are in Windows' list, without a banner");
		}, StyleKind.Windows11, true, Enumerable.Range(0, 6).Select(static i => "Zqx.P" + i).ToArray());
		Both(static (w, e, s) =>
		{
			Random r = new Random(7);
			List<Sent> sent = new List<Sent>();
			int times = 0, ours = 0;
			List<(DateTimeOffset At, bool On)> turns = new List<(DateTimeOffset, bool)>();
			for (int i = 0; i < 240; i++)
			{
				sent.Add(w.Send("Zqx.P" + r.Next(6), W + " " + i, reads: 41.0 + r.Next(40), tells: 90.0 + r.Next(60), shows: 300.0 + r.Next(500)));
				w.Go(r.Next(5, 120));
				if (i % 12 == 7)
				{
					turns.Add((w.At, !w.Kept.OwnNotices));
					_ = e.UseOurs(!w.Kept.OwnNotices);
					times++;
				}
				ours += e.State == NoticesState.Ours ? 1 : 0;
			}
			w.Go(40000.0);
			int[] seen = sent.Select(s.Seen).ToArray();
			// Undecided: Windows looked at the switch before it was turned, and we were told after it.
			bool Undecided(Sent x, bool on) => turns.Exists(t => t.On == on && (t.At - DateTimeOffset.FromFileTime(x.Arrival)).TotalMilliseconds is >= 40.0 and <= 150.0);
			int missing = sent.Count(x => s.Seen(x) == 0), twice = sent.Count(x => s.Seen(x) > 1);
			foreach (Sent x in sent.Where(x => s.Seen(x) is not 1 && !Undecided(x, true) && !Undecided(x, false)).Take(12))
			{
				T.Note($"     seen {s.Seen(x)}, Windows {x.Windows}, {string.Join(",", s.Shown.Where(y => y.Id == x.Id).Select(static y => y.How + (y.N.Silent ? " silent" : "")))}, turned " + string.Join(", ", turns.Select(t => (t.On, (t.At - DateTimeOffset.FromFileTime(x.Arrival)).TotalMilliseconds)).Where(static t => Math.Abs(t.Item2) < 1000).Select(static t => $"{t.On} {t.Item2:0}")));
			}
			int told = s.Shown.Where(static x => x.N.Summary?.Why == NoticeHold.NotRunning).Sum(static x => x.N.Summary!.Count);
			T.Check($"the switch {times} times under 240 of them, 60 ms apart: what was undecided is told later or shown twice, nothing else is", sent.All(x => s.Seen(x) == 1 || s.Seen(x) == 0 && Undecided(x, false) || s.Seen(x) == 2 && (Undecided(x, true) || Undecided(x, false))) && told >= missing, $"without a banner {missing}, {told} on a card later, twice {twice}, by Windows {sent.Count(static x => x.Windows)}, by us {seen.Length - sent.Count(static x => x.Windows)}");
			T.Check("... both had their share", sent.Count(static x => x.Windows) > 40 && sent.Count(static x => !x.Windows) > 40 && ours > 40);
			_ = e.UseOurs(true);
			w.Go(10.0);
			NoticesColumn? old = s.Of.QaColumn;
			old?.QaTimeIsOver();
			s.Of.QaCalm();
			T.Rest(40);
			for (int i = 0; i < 3; i++)
			{
				w.Send("Zqx.P" + i, W + " up " + i);
			}
			w.Go(300.0);
			bool up = Cards(s).Length == 3 && Notices.CardsUp;
			NoticesColumn column = s.Of.QaColumn!;
			_ = e.UseOurs(false);
			bool back = w.Notes == 0 && Enumerable.Range(0, 6).All(i => w.On("Zqx.P" + i));
			w.Go(1.0);
			T.Check("back under three cards: Windows has everything at once, and they leave", up && back && Cards(s).Length == 0 && Settled(s.Of, column) && !Notices.CardsUp, $"{up} {back} {Cards(s).Length}");
			w.Go(5000.0);
			T.Check("... nothing waits, nothing listens", w.Waiting == 0 && w.Told == null && w.ToldNew == null && w.ToldBack == null, w.Waiting + "");
		}, StyleKind.Mac, true, Enumerable.Range(0, 6).Select(static i => "Zqx.P" + i).ToArray());
	}

	// The card of the first time, and the words of the desktop's own cards.
	private static void CardsOfOurOwn()
	{
		List<BitmapSource> sheet = new List<BitmapSource>();
		foreach (StyleKind kind in Kinds)
		{
			Both((w, e, s) =>
			{
				NoticesCard? first = Cards(s).FirstOrDefault();
				T.Check($"{kind}: the first time of all: one card with two buttons", Cards(s).Length == 1 && first!.N.Kind == NoticeKind.Shell && first.QaKeys.Select(static k => k.Word).SequenceEqual(new[] { "OK", "Go back" }) && NoticesSounds.Qa.Count == 0, string.Join(",", first?.QaKeys.Select(static k => k.Word) ?? Array.Empty<string>()));
				T.Check("... not said again once it was on the screen", T.Until(() => NoticesSwitch.Number("Told") > 0L));
				NoticesColumn column = s.Of.QaColumn!;
				NoticesWatch.Bell("Tea", "Time is up: 3 minutes");
				w.Go(10.0);
				column.QaSettle();
				T.Rest(40);
				double high = column.QaCards.Sum(static x => x.High + 12.0) + 60.0;
				sheet.Add(Cut(Over(column, column.QaSpot, false, 1.0), 1.0, new Rect(column.QaSpot.Left - 24.0, column.QaSpot.Top ? 0.0 : Math.Max(0.0, column.ActualHeight - high), column.QaSpot.Wide + 48.0, high)));
				Press(first!.QaKeys[1]);
				T.Check("... Go back gives back before the click is over", w.Notes == 0 && w.On("Zqx.Mail") && e.State == NoticesState.Windows && !w.Kept.OwnNotices, w.Notes + " " + e.State);
				w.Go(10.0);
				T.Check("... and the card goes", Settled(s.Of, column) && Cards(s).Length == 0);
			}, kind, told: false, "Zqx.Mail");
		}
		T.Save(Sheet(sheet, 4), "cards-own");
		Both(static (w, e, s) =>
		{
			NoticesWatch.Bell("Tea", "Time is up: 3 minutes");
			w.Go(10.0);
			NoticesCard? c = Cards(s).FirstOrDefault();
			T.Check("a timer of the desktop is over: a card of ours, which plays nothing itself", c is { N: { Kind: NoticeKind.Shell, Title: "Tea", Silent: true, Lines: ["Time is up: 3 minutes"] } } && c.QaKeys.Count == 0 && NoticesSounds.Qa.Count == 0);
			T.Check("... not counted, and the first time is still to be said where it was not", e.Count.All == 0 && NoticesSwitch.Number("Told") == 1L);
			NoticesColumn column = s.Of.QaColumn!;
			NoticesTime.QaTouch = Environment.TickCount64 - 600000;
			column.QaTimeIsOver();
			w.Go(10.0);
			s.Of.QaColumn?.QaSettle();
			T.Check("... nobody was there: it stays", Cards(s) is [{ N: { Title: "Tea", Stays: true } }] && e.Count.All == 0 && w.ToldBack != null, Cards(s).Length + "");
			NoticesTime.QaTouch = Environment.TickCount64 + 3600000;
			w.ToldBack!();
			w.Go(10.0);
			T.Check("... until somebody is", s.Of.QaColumn!.QaLeft(0) is > 20000.0 and < 26000.0, s.Of.QaColumn!.QaLeft(0).ToString("0"));
			column = s.Of.QaColumn!;
			column.Click(Cards(s)[0]);
			w.Go(10.0);
			T.Check("... a click puts it away and reaches no program", Settled(s.Of, column) && w.Clicked.Count == 0 && w.Removed.Count == 0 && e.State == NoticesState.Ours);
			e.SetQuiet(true);
			NoticesWatch.Bell("Tea", "");
			w.Go(10.0);
			T.Check("while it is quiet there is none", Cards(s).Length == 0);
			e.SetQuiet(false);
			w.Go(5000.0);
			w.Scene = w.Scene with { Game = true };
			NoticesWatch.Bell("Tea", "");
			w.Go(10.0);
			T.Check("... nor over a game", Cards(s).Length == 0);
			w.Scene = w.Scene with { Game = false };
			_ = e.UseOurs(false);
			NoticesWatch.Bell("Tea", "");
			w.Go(10.0);
			T.Check("... nor while Windows has the notifications", Cards(s).Length == 0 && w.Waiting == 0);
		}, StyleKind.Mac, true, "Zqx.Mail");
		NoticesWatch.Bell("Tea", "");
		T.Check("without an engine a word for it does nothing, and the desktop's cards still call their sound", NoticesWatch.Current == null && Calls(typeof(WorkBell), "Ring").Contains("NoticesWatch.Bell") && Calls(typeof(WorkBell), "Ring").Contains("SoundSets.Ring"));
	}
}
