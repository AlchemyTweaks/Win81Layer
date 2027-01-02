#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Win81Layer;

// The checks of the engine, the second half: quiet, the cards, the list, a click, the rules, Windows' book, and what it costs.
internal static partial class NoticesDiagnostics
{
	// --- quiet ---

	private static void HeldBack()
	{
		using (Pretend w = new Pretend())
		{
			w.Has("Zqx.Mail", banner: 1);
			w.Has("Zqx.Chat", banner: 1);
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			w.Scene = w.Scene with { Game = true };
			w.Send("Zqx.Mail", W + "1");
			w.Go(20.0);
			w.Send("Zqx.Chat", W + "2");
			Sent back = w.Send("Zqx.Chat", W + "3"), late = w.Send("Zqx.Chat", W + "4", lives: 60000.0);
			w.Send("Zqx.Chat", W + "5");
			w.Go(5000.0);
			T.Check("in a game: no card, and the bar knows how many", p.Up.Count == 0 && e.Missed is { Why: NoticeHold.Game, Count: 5 } && e.Count.All == 5 && e.Quiet.Why == NoticeHold.Game, $"{p.Up.Count} {e.Missed} {e.Quiet}");
			w.Delete(back);
			w.Go(120000.0);
			w.Scene = w.Scene with { Game = false };
			e.Fronted();
			w.Go(1000.0);
			w.Scene = w.Scene with { Game = true };
			w.Go(5000.0);
			T.Check("... one window to the next: not over yet", p.Up.Count == 0 && e.Missed != null);
			w.Scene = w.Scene with { Game = false };
			e.Fronted();
			w.Go(2100.0);
			T.Check("... over: one card for all, without what its program took back or what ran out", p.Up is [{ Kind: NoticeKind.Summary, Summary: { Why: NoticeHold.Game, Count: 3 } s }] && s.Text == "Chat 2, Mail 1" && e.Missed == null && !e.Quiet.On, $"{p.Up.Count} {p.Up.FirstOrDefault()?.Summary?.Text} {e.Missed}");
			w.Go(60000.0);
			T.Check("... and then nothing waits", w.Waiting == 0 && !late.Windows, w.Waiting + "");
			p.Up.Clear();
			w.Scene = w.Scene with { Full = true };
			Sent one = w.Send("Zqx.Mail", W + "6");
			w.Go(5000.0);
			w.Scene = w.Scene with { Full = false };
			e.Fronted();
			w.Go(2100.0);
			T.Check("one alone comes itself, without a sound", p.Up is [{ Silent: true }] && p.Up[0].Id == one.Id, p.Up.Count + "");
			p.Up.Clear();
			w.Kept.NoticesMissed = false;
			w.Scene = w.Scene with { Recording = true };
			Sent never = w.Send("Zqx.Mail", W + "7");
			w.Go(5000.0);
			w.Scene = w.Scene with { Recording = false };
			e.Fronted();
			w.Go(5000.0);
			T.Check("when the user does not want to be told of them: only counted", p.Up.Count == 0 && e.Missed == null && w.Seen(p, never) == 0);
			w.Kept.NoticesMissed = true;
			w.Kept.NoticesAutoQuiet = false;
			w.Scene = w.Scene with { Game = true, Recording = true };
			w.Send("Zqx.Mail", W + "8");
			w.Go(1000.0);
			T.Check("... or cards in a game too", p.Up is [{ Silent: true }], p.Up.Count + "");
		}
		// by hand, by the hours, by a mode
		using (Pretend w = new Pretend())
		{
			w.Has("Zqx.Mail", banner: 1);
			w.Has("Zqx.Boss", banner: 1);
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			int told = 0;
			Notices.Changed += Told;
			try
			{
				e.SetQuiet(true, w.At.AddHours(1.0));
				Pump();
				T.Check("do not disturb for an hour: said at once", e.Quiet.Why == NoticeHold.Quiet && e.Quiet.Until == w.At.AddHours(1.0) && told == 1, e.Quiet + ", told " + told);
				w.Go(10.0);
				e.LetThrough("Zqx.Boss", true);
				Sent a = w.Send("Zqx.Mail", W + "1"), b = w.Send("Zqx.Boss", W + "2");
				w.Go(5000.0);
				T.Check("... only who may comes through", w.Seen(p, a) == 0 && w.Seen(p, b) == 1 && e.Count.All == 2 && e.LetsThrough("zqx.boss") && !e.LetsThrough("Zqx.Mail"));
				w.Go(3600000.0);
				T.Check("... it ends by itself, and nothing is told afterwards", !e.Quiet.On && p.Up.Count == 1 && w.Kept.NoticesQuietUntil == "" && w.Waiting == 0 && e.Missed == null, $"{e.Quiet} {p.Up.Count} {w.Waiting}");
				e.SetQuiet(true);
				T.Check("... and without an end it has none", e.Quiet is { Why: NoticeHold.Quiet, Until: null } && w.Kept.NoticesQuietUntil == "on" && w.Waiting == 0);
				e.SetQuiet(false);
				p.Up.Clear();
				w.At = new DateTimeOffset(new DateTime(2026, 3, 4, 21, 59, 0, DateTimeKind.Local));
				w.Kept.NoticesHours = "22:00-07:00";
				NoticesWatch.Woke();
				T.Check("the hours: not yet, and one look at the clock is set", !e.Quiet.On && w.Waiting == 1, $"{e.Quiet} {w.Waiting}");
				w.Go(61000.0);
				T.Check("... they begin by themselves", e.Quiet is { Why: NoticeHold.Hours } q && q.Until == new DateTimeOffset(new DateTime(2026, 3, 5, 7, 0, 0, DateTimeKind.Local)), e.Quiet + "");
				Sent night = w.Send("Zqx.Mail", W + "3");
				w.Go(5000.0);
				e.SetQuiet(false);
				Sent awake = w.Send("Zqx.Mail", W + "4");
				w.Go(5000.0);
				T.Check("... switched off for this night", w.Seen(p, night) == 0 && w.Seen(p, awake) == 1 && !e.Quiet.On);
				w.Go(24.0 * 3600000.0);
				T.Check("... and the next one they are there again", e.Quiet.Why == NoticeHold.Hours, e.Quiet + "");
				w.Kept.NoticesHours = "";
				NoticesWatch.Woke();
				p.Up.Clear();
				w.Focus = ("work", "Deep work", w.At.AddHours(2.0));
				NoticesWatch.ModeChanged();
				w.Send("Zqx.Mail", W + "5");
				Sent boss = w.Send("Zqx.Boss", W + "6");
				w.Send("Zqx.Mail", W + "7");
				w.Go(5000.0);
				T.Check("a focus mode", e.Quiet is { Why: NoticeHold.Mode, Mode: "Deep work" } && e.Quiet.Until == w.Focus?.Item3 && p.Up.Count == 1 && p.Up[0].Id == boss.Id && e.Missed is { Count: 2 }, $"{e.Quiet} {p.Up.Count}");
				T.Check("... leaves Windows' own do not disturb alone", NoticesWatch.LeavesWindowsQuiet);
				e.SetQuiet(false);
				w.Go(5000.0);
				T.Check("... and can be ended for notifications only", !e.Quiet.On && p.Up.Any(static u => u.Summary is { Why: NoticeHold.Mode, Count: 2 }), $"{e.Quiet} {p.Up.Count}");
				w.Focus = null;
				NoticesWatch.ModeChanged();
				w.Focus = ("work", "Deep work", null);
				NoticesWatch.ModeChanged();
				T.Check("... until it begins again", e.Quiet.Why == NoticeHold.Mode);
				w.Focus = null;
				NoticesWatch.ModeChanged();
				_ = e.UseOurs(false);
				T.Check("when Windows has them the modes are as before", !NoticesWatch.LeavesWindowsQuiet && !e.Quiet.On && w.Waiting == 0, w.Waiting + "");
			}
			finally
			{
				Notices.Changed -= Told;
			}

			void Told() => told++;
		}
	}

	private static void WhileAway()
	{
		using Pretend w = new Pretend();
		w.Has("Zqx.Mail", banner: 1);
		w.Has("Zqx.Chat", banner: 1);
		(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
		Sent a = w.Send("Zqx.Mail", W + "1");
		w.Go(1000.0);
		void Nobody(int at = 0)
		{
			Notice n = p.Up[at];
			p.Up.RemoveAt(at);
			e.Gone(n, NoticeGone.Nobody);
			w.Go(10.0);
		}
		Nobody();
		T.Check("nobody was there: it stays", p.Up is [{ Stays: true, Silent: true }] && p.Up[0].Id == a.Id && w.ToldBack != null && e.Count.All == 1, p.Up.Count + "");
		w.Send("Zqx.Chat", W + "2");
		w.Go(1000.0);
		Nobody(1);
		T.Check("... two are one card", p.Up is [{ Kind: NoticeKind.Summary, Stays: true, Summary: { Why: NoticeHold.Away, Count: 2 } }], $"{p.Up.Count} {p.Up[^1].Summary?.Count}");
		string id = p.Up[0].Id;
		w.Send("Zqx.Chat", W + "3");
		w.Go(1000.0);
		Nobody(1);
		T.Check("... and more the same one", p.Up is [{ Summary.Count: 3 }] && p.Up[0].Id == id, $"{p.Up.Count} {p.Up[^1].Summary?.Count}");
		w.ToldBack!();
		w.Go(5000.0);
		T.Check("somebody is there: the screen is told, and nothing listens any more", p.Told[^1].What == "back" && w.ToldBack == null && w.Waiting == 0, p.Told[^1].What);
		Notice sum = p.Up[0];
		p.Up.Clear();
		e.Gone(sum, NoticeGone.Time);
		T.Check("... what was missed is still counted", e.Count.All == 3);
		Sent seen = w.Send("Zqx.Mail", W + "4");
		w.Go(1000.0);
		Notice last = p.Up[0];
		p.Up.Clear();
		e.Gone(last, NoticeGone.Time);
		w.Go(10.0);
		T.Check("one that stood its time with somebody there is seen", last.Id == seen.Id && e.Count.All == 3 && p.Up.Count == 0);
		w.Send("Zqx.Mail", W + "5");
		w.Go(1000.0);
		e.Gone(p.Up[0], NoticeGone.NoRoom);
		T.Check("one that had to make room is not", e.Count.All == 4);
	}

	// --- one card for what belongs together ---

	private static void OneCard()
	{
		using Pretend w = new Pretend();
		foreach (string n in new[] { "Mail", "Chat", "Files", "Ring" })
		{
			w.Has("Zqx." + n, banner: 1);
		}
		(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
		Sent a = w.Send("Zqx.Files", W + " 10", tag: "t", group: "g");
		w.Go(1000.0);
		Sent b = w.Send("Zqx.Files", W + " 20", tag: "t", group: "g");
		w.Go(1000.0);
		T.Check("the same tag within 10 s: the card says the new one", p.Up is [{ Count: 1 }] && p.Up[0].Id == b.Id && p.Told.Count(static t => t.What.StartsWith("show", StringComparison.Ordinal)) == 1, $"{p.Up.Count} {p.Up[0].Count}");
		w.Go(10000.0);
		w.Send("Zqx.Files", W + " 30", tag: "t", group: "g");
		w.Go(1000.0);
		T.Check("... and later: a card of its own, or the chat's", p.Told.Count(static t => t.What.StartsWith("show", StringComparison.Ordinal)) == 2);
		p.Up.Clear();
		w.Go(700000.0);
		w.Send("Zqx.Mail", W + " same");
		w.Go(60000.0);
		Sent again = w.Send("Zqx.Mail", W + " same");
		w.Go(1000.0);
		T.Check("the same words within ten minutes: no second banner, the card counts", p.Up is [{ Count: 2 }] && p.Up[0].Id == again.Id && e.Count.By.First(static s => s.Program == "Zqx.Mail").Count == 2, $"{p.Up.Count} {p.Up[0].Count}");
		p.Up.Clear();
		w.Go(700000.0);
		int shows = p.Told.Count(static t => t.What.StartsWith("show", StringComparison.Ordinal));
		w.Send("Zqx.Mail", W + " same");
		w.Go(1000.0);
		T.Check("... after that it is a new one", p.Told.Count(static t => t.What.StartsWith("show", StringComparison.Ordinal)) == shows + 1);
		p.Up.Clear();
		const string header = "<header id=\"h1\" title=\"zqxword\" arguments=\"\"/>";
		w.Send("Zqx.Chat", W + " x", more: header);
		w.Go(1000.0);
		w.Send("Zqx.Chat", W + " y", more: header);
		w.Send("Zqx.Chat", W + " z", more: header.Replace("h1", "h2"));
		w.Go(1000.0);
		T.Check("one chat is one card, another chat another", p.Up is [{ Count: 2 }, { Count: 1 }] && p.Up[0].Chat == "h:h1" && p.Up[0].Title == W + " y", string.Join(",", p.Up.Select(static u => u.Count)));
		w.Kept.NoticesTogether = false;
		NoticesWatch.Woke();
		w.Send("Zqx.Chat", W + " u", more: header);
		w.Go(1000.0);
		T.Check("... unless the user wants each alone", p.Up.Count == 3 && p.Up[2].Chat == "", p.Up.Count + "");
		// a chat that is silent
		w.Kept.NoticesTogether = true;
		NoticesWatch.Woke();
		Notice chat = p.Up[0];
		p.Up.Clear();
		e.Mute(chat, null);
		Sent mute = w.Send("Zqx.Chat", W + " v", more: header), other = w.Send("Zqx.Chat", W + " o", more: header.Replace("h1", "h2"));
		w.Go(1000.0);
		T.Check("a chat that is muted: only the list, the others come", w.Seen(p, mute) == 0 && w.Seen(p, other) == 1 && e.Muted is [{ Until: null }] && e.Muted[0].Words == chat.Title);
		T.Check("... and its name is not on the disk", !w.Kept.NoticesMuted.Contains(W, StringComparison.OrdinalIgnoreCase) && !w.Kept.NoticesMuted.Contains("h1", StringComparison.Ordinal) && !w.Kept.NoticesMuted.Contains("Chat", StringComparison.OrdinalIgnoreCase) && w.Kept.NoticesMuted.Length > 60);
		e.Unmute(e.Muted[0].Key);
		Sent loud = w.Send("Zqx.Chat", W + " l", more: header);
		w.Go(1000.0);
		T.Check("... and loud again", w.Seen(p, loud) == 1 && e.Muted.Count == 0);
		e.Mute(chat, w.At.AddHours(1.0));
		w.Go(3601000.0);
		Sent hour = w.Send("Zqx.Chat", W + " h", more: header);
		w.Go(1000.0);
		T.Check("... for an hour means an hour", w.Seen(p, hour) == 1);
		// read on the telephone; expired; a call that is over
		p.Up.Clear();
		Sent read = w.Send("Zqx.Mail", W + " read");
		w.Go(1000.0);
		w.Delete(read);
		w.Send("Zqx.Files", W + " other");
		w.Go(1000.0);
		T.Check("taken back by its program: its card leaves, and it is not counted", p.Up.Count == 1 && p.Up[0].Title == W + " other" && p.Told.Exists(t => t.What == "away " + read.Id));
		Sent over = w.Send("Zqx.Mail", W + " over", lives: 1.0);
		w.Go(1000.0);
		T.Check("one that has run out already: nothing", w.Seen(p, over) == 0);
		p.Up.Clear();
		Sent ring = w.Send("Zqx.Ring", W + " ring", attributes: "scenario=\"incomingCall\"");
		w.Go(3000.0);
		bool rings = p.Up is [{ Rings: true, Stays: true }];
		w.Delete(ring);
		w.Go(1100.0);
		T.Check("a call that is over stops ringing within a second", rings && p.Up.Count == 0);
		w.Go(5000.0);
		T.Check("... and nobody looks any more", w.Waiting == 0, w.Waiting + "");
		// the message of a tray icon: Windows throws it away after some seconds
		const string tray = "NotifyIconGeneratedAumid_42";
		w.Has(tray, banner: 1);
		w.Told!();
		w.Go(20000.0);
		Sent icon = w.Send(tray, W + " icon", "zqxword two");
		w.Go(6000.0);
		w.Delete(icon);
		w.Send("Zqx.Files", W + " after");
		w.Go(2000.0);
		T.Check("the message of a tray icon stays although Windows has thrown it away", p.Up.Exists(u => u.Id == icon.Id && u.Kind == NoticeKind.Balloon && u.Lines.Count == 1) && w.Seen(p, icon) == 1);
		e.ListOpened();
		w.Go(10.0);
		T.Check("... also in the list", e.List.Any(i => i.Notice.Id == icon.Id));
		e.ListClosed();
		// words of many are thrown away by Windows: only counted
		int all = e.Count.All;
		Sent many = w.Send("Zqx.Mail", "", type: "toastCondensed");
		w.Go(1000.0);
		T.Check("one without words is counted and never shown", e.Count.All == all + 1 && w.Seen(p, many) == 0);
	}

	// --- the list ---

	private static void TheList()
	{
		using Pretend w = new Pretend();
		w.Has("Zqx.Mail", banner: 1);
		w.Has("Zqx.Chat", banner: 1);
		(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
		for (int i = 0; i < 30; i++)
		{
			w.Send("Zqx.Mail", W + " " + i);
			w.Go(1000.0);
		}
		w.Go(700000.0);
		Sent x = w.Send("Zqx.Chat", W + " x");
		w.Go(60000.0);
		Sent y = w.Send("Zqx.Chat", W + " x");
		w.Go(1000.0);
		T.Check("closed: no words in memory", e.List.Count == 0 && e.Count.All == 32, e.Count.All + "");
		int told = 0;
		void Told() => told++;
		Notices.Changed += Told;
		p.Open = true;
		e.ListOpened();
		w.Go(10.0);
		T.Check("open: all, the newest first, the same words one row", e.List.Count == 31 && e.List[0].Notice is { Count: 2 } && e.List[0].Notice.Id == y.Id && e.List.Zip(e.List.Skip(1)).All(static z => z.First.Notice.When >= z.Second.Notice.When) && told > 0, e.List.Count + "");
		T.Check("... marked as new, and counted as seen from now on", e.List.All(static i => !i.Seen) && e.Count.All == 0);
		Sent now = w.Send("Zqx.Mail", W + " now");
		w.Go(1000.0);
		T.Check("one that comes now stands at the top", e.List[0].Notice.Id == now.Id && e.Count.All == 0 && !p.Up.Exists(u => u.Id == now.Id), $"{e.List.Count} {e.Count.All}");
		IReadOnlyList<NoticeItem> was = e.List;
		e.Clear(new[] { e.List[1].Notice.Id, e.List[2].Notice.Id });
		w.Go(10.0);
		T.Check("two cleared: gone, and to be had back", e.List.Count == 30 && e.Cleared is { Count: 2 } && was.Count == 32 && w.Removed.Count == 0, $"{e.List.Count} {e.Cleared?.Count}");
		w.Go(5000.0);
		e.Undo();
		T.Check("... and back", e.List.Count == 32 && e.Cleared == null && e.List[1].Notice.Id == was[1].Notice.Id);
		w.Go(11000.0);
		T.Check("... for good: nothing was taken from Windows", w.Removed.Count == 0);
		e.Clear(new[] { was[1].Notice.Id });
		w.Go(3000.0);
		e.Clear(new[] { was[3].Notice.Id });
		w.Go(8000.0);
		bool joined = w.Removed.Count == 0 && e.Cleared is { Count: 2 };
		w.Go(2100.0);
		T.Check("a second clearing joins the first, and after 10 s Windows forgets them too", joined && e.Cleared == null && w.Removed.Order().SequenceEqual(new[] { x.Number, y.Number, 128L }.Order()), string.Join(",", w.Removed));
		w.Removed.Clear();
		e.Remove(was[4].Notice.Id);
		T.Check("one removed: at once", w.Removed is [127L] && e.List.Count == 29, string.Join(",", w.Removed) + " " + e.List.Count);
		e.Clear(null);
		e.ListClosed();
		w.Go(10.0);
		T.Check("all cleared and closed: Windows has none any more", w.Removed.Count == 30 && e.List.Count == 0 && e.Cleared == null, w.Removed.Count + "");
		p.Open = false;
		e.ListOpened();
		w.Go(10.0);
		T.Check("... and nothing comes back", e.List.Count == 0);
		e.ListClosed();
		w.Go(20000.0);
		T.Check("nothing waits", w.Waiting == 0, w.Waiting + "");
		// cleared from the card's menu while the list is closed, and had back
		Sent c = w.Send("Zqx.Mail", W + " card");
		w.Go(1000.0);
		e.Clear(null);
		w.Go(10.0);
		bool away = p.Up.Count == 0 || !p.Up.Exists(u => u.Id == c.Id);
		e.Undo();
		T.Check("cleared while the list is closed, and had back: still counted", away && e.Count.All == 1, e.Count.All + "");
		Notices.Changed -= Told;
		Task<IReadOnlyList<NoticeProgram>> t = e.Programs();
		T.Check("the programs for the page", T.Until(() => t.IsCompleted) && t.Result is [{ Name: "Chat" }, { Name: "Mail", Last: not null }] && t.Result.All(static q => q.Who.By == NoticeOwner.Ours), t.Result.Count + "");
	}

	// --- a click ---

	private static void TheClick()
	{
		using (Pretend w = new Pretend())
		{
			w.Has("Zqx.Mail", banner: 1);
			w.Has("Chrome.Zqx", banner: 1);
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			const string more = "<actions><input id=\"text\" type=\"text\"/><input id=\"when\" type=\"selection\" defaultInput=\"15\"><selection id=\"5\" content=\"5 minutes\"/><selection id=\"15\" content=\"15 minutes\"/></input><action content=\"Send\" arguments=\"send\" hint-inputId=\"text\"/><action activationType=\"system\" arguments=\"snooze\" hint-inputId=\"when\" content=\"\"/><action activationType=\"system\" arguments=\"dismiss\" content=\"\"/></actions>";
			Sent a = w.Send("Zqx.Mail", W + " a", more: more);
			w.Go(1000.0);
			Notice n = p.Up[0];
			T.Check("it can be answered", n is { Answers: true, Way: NoticeWay.Place, CanRemind: true, Buttons.Count: 3, Inputs.Count: 2 });
			w.Clicks = static _ => NoticeDone.Failed;
			NoticeDone d = e.Open(n, 0, new Dictionary<string, string> { ["text"] = "zqxword" }).Result;
			w.Go(10.0);
			T.Check("an answer that did not arrive: everything stays", d == NoticeDone.Failed && w.Clicked is [(_, 0, "text=zqxword")] && w.Removed.Count == 0 && e.Count.All == 1);
			w.Clicks = static b => b < 0 ? NoticeDone.Place : NoticeDone.Sent;
			d = e.Open(n, 0).Result;
			w.Go(10.0);
			T.Check("... that did: gone from our list and from Windows'", d == NoticeDone.Sent && w.Removed is [var gone] && gone == a.Number && e.Count.All == 0);
			p.Up.Clear();
			Sent b = w.Send("Zqx.Mail", W + " b", more: more);
			w.Go(1000.0);
			d = e.Open(p.Up[0], 1, new Dictionary<string, string> { ["when"] = "5" }).Result;
			w.Go(10.0);
			T.Check("put off: Windows has the plan, and it is gone for now", d == NoticeDone.Sent && w.Planned is [("Zqx.Mail", _, var at)] && Math.Abs((at - w.At).TotalMinutes - 5.0) < 0.1 && w.Removed.Contains(b.Number), w.Planned.Count + "");
			p.Up.Clear();
			w.Go(300000.0);
			Sent later = w.Send("Zqx.Mail", W + " b", more: more);
			w.Go(1000.0);
			T.Check("... and comes with a card, although the words are the same", w.Seen(p, later) == 1 && p.Up.Count == 1);
			d = e.Open(p.Up[0], 2).Result;
			T.Check("dismissed", d == NoticeDone.Sent && w.Removed.Contains(later.Number) && w.Clicked.Count == 2);
			p.Up.Clear();
			w.Plans = false;
			Sent no = w.Send("Zqx.Mail", W + " no");
			w.Go(1000.0);
			Task<bool> plan = e.Remind(p.Up[0], w.At.AddHours(1.0));
			w.Go(10.0);
			T.Check("Windows takes no plan: nothing changes, and it is not offered again", T.Until(() => plan.IsCompleted) && !plan.Result && !w.Removed.Contains(no.Number) && e.Count.All == 1);
			w.Send("Zqx.Mail", W + " next");
			w.Go(1000.0);
			T.Check("... not offered", p.Up[^1] is { CanRemind: false });
			p.Up.Clear();
			Sent page = w.Send("Chrome.Zqx", W + " page");
			w.Go(1000.0);
			_ = e.Open(p.Up[0]).Result;
			w.Go(3000.0);
			bool still = !w.Removed.Contains(page.Number);
			w.Go(2000.0);
			T.Check("a page of a browser may still need its own for a moment", still && w.Removed.Contains(page.Number));
			// from a card whose words were forgotten long ago
			Sent old = w.Send("Zqx.Mail", W + " old");
			w.Go(1000.0);
			Notice o = p.Up[^1];
			e.Gone(o, NoticeGone.NoRoom);
			w.Go(60000.0);
			d = e.Open(o).Result;
			T.Check("a click long after", d == NoticeDone.Place && w.Clicked[^1].Id == old.Id);
			T.Check("a made-up one reaches nobody", e.Open(o with { MadeUp = true }).Result == NoticeDone.Place && w.Clicked.Count(c => c.Id == old.Id) == 1);
		}
		// the six ways
		NoticeReceiver electron = new NoticeReceiver(Guid.Empty, "", true), plain = new NoticeReceiver(Guid.Empty, "", false);
		Func<string, bool> has = static s => s is "https" or "claude" or "zqx";
		Notice m = new Notice { Id = "1", Program = "Zqx.Mail", Tag = "7" };
		NoticeSource none = NoticeSource.None, launch = none with { HasLaunch = true, Launch = "go" }, link = launch with { Activation = "protocol", Launch = "zqx:1" };
		Notice buttons = m with { Buttons = new[] { new NoticeButton("a", "x"), new NoticeButton("b"), new NoticeButton("c", "https://a.b/", NoticeAct.Link), new NoticeButton("d", "file:///c:/x.exe", NoticeAct.Link) } };
		const string local = "session-local_0123abcd-0123-0123-0123-0123456789ab", claude = "Claude_pzs8sxrjxfjjc!Claude";
		(string, Notice, NoticeSource, NoticeReceiver?, bool, int, bool, NoticeRoute, string)[] ways =
		{
			("a link", m, link, plain, true, -1, false, NoticeRoute.Link, "zqx:1"),
			("a link without a program for it", m, link with { Launch = "nix:1" }, plain, true, -1, false, NoticeRoute.Window, ""),
			("its receiver", m, launch, plain, true, -1, false, NoticeRoute.Receiver, "go"),
			("its receiver, with nothing to say", m, none, plain, true, -1, false, NoticeRoute.Receiver, ""),
			("an Electron program that runs", m, none, electron, true, -1, false, NoticeRoute.Receiver, "type=click&tag=7"),
			("... that does not", m, none, electron, false, -1, false, NoticeRoute.Window, ""),
			("a session of Claude", m with { Program = claude, Group = local, Tag = "" }, none, null, true, -1, false, NoticeRoute.Known, "claude://code/continue?session=local_" + local[14..]),
			("a program of the Store", m with { Program = "Zqx_1!App" }, launch, null, true, -1, false, NoticeRoute.Packaged, "go"),
			("the message of a tray icon", m with { Kind = NoticeKind.Balloon }, none, null, true, -1, false, NoticeRoute.Tray, ""),
			("nothing is known", m, launch, null, true, -1, false, NoticeRoute.Window, ""),
			("a button", buttons, launch, plain, true, 0, false, NoticeRoute.Receiver, "x"),
			("a button of Electron", buttons, launch, electron, true, 1, false, NoticeRoute.Receiver, "type=action&action=1&tag=7"),
			("an answer to Electron", buttons, launch, electron, true, 1, true, NoticeRoute.Receiver, "type=reply&tag=7"),
			("a button of Electron that does not run", buttons, launch, electron, false, 1, false, NoticeRoute.None, ""),
			("a button with a link", buttons, launch, null, true, 2, false, NoticeRoute.Link, "https://a.b/"),
			("... with a file", buttons, launch, plain, true, 3, false, NoticeRoute.None, ""),
			("a button without a receiver", buttons, launch, null, true, 0, false, NoticeRoute.None, ""),
			("no such button", buttons, launch, plain, true, 9, false, NoticeRoute.None, "")
		};
		foreach ((string what, Notice n, NoticeSource s, NoticeReceiver? r, bool runs, int button, bool answered, NoticeRoute by, string with) in ways)
		{
			NoticeStep step = NoticesClick.Route(n, s, r, runs, button, answered, has);
			T.Check("the way: " + what, step.By == by && step.Arguments == with, step.By + "");
		}
		string[] traps =
		{
			"session-local_0123abcd-0123-0123-0123-0123456789a", "session-local_0123abcd-0123-0123-0123-0123456789ab&x=1", "session-local_0123abcd-0123-0123-0123-0123456789ab ", "session-local_../../../../../../../../../a/b/c/d", "session_0123abcd-0123-0123-0123-0123456789ab",
			"Session-local_0123abcd-0123-0123-0123-0123456789ab", "", "session-local_{123abcd-0123-0123-0123-0123456789a}", "session-local_0123abcd%2D0123-0123-0123-012345678", "session-local_0123abcd012301230123-0123456789abcde"
		};
		T.Check("no address for what only looks like a session", traps.All(static g => NoticesKnown.Link(claude, g) == null) && NoticesKnown.Link("Claude", local) == null && NoticesKnown.Link("NotClaude_x!Claude", local) == null && NoticesKnown.Link(claude, local) != null);
		string[] bad =
		{
			"file:///c:/windows/system32/calc.exe", "FILE:///c:/x", "javascript:alert(1)", " https://a.b", "c:\\windows\\system32\\calc.exe", "\\\\pc\\share\\x.exe", "//pc/share", "search-ms:query=x&crumb=location:\\\\pc", "ms-msdt:/id", "shell:startup",
			"https:", "a:b:c", "nix:1", "https://a.b/\nx", "", "data:text/html,x", "ms-officecmd:%7B", "view-source:https://a.b", "1https://a.b", "ht tps://a.b"
		};
		T.Check("no address that is a file, a script or a tool opens", bad.All(b => !NoticesKnown.MayOpen(b, static s => s != "nix")), string.Join(" ", bad.Where(b => NoticesKnown.MayOpen(b, static s => s != "nix"))));
		T.Check("... and ordinary ones do", new[] { "https://a.b/c?d=e#f", "zqx:thing", "claude://code/x", "HTTPS://A.B" }.All(static b => NoticesKnown.MayOpen(b, static _ => true)));
		T.Check("the program in a line", NoticesClick.ProgramOf("\"C:\\a b\\c.exe\" -Embedding") == "C:\\a b\\c.exe" && NoticesClick.ProgramOf("C:\\a b\\c.exe -Embedding") == "C:\\a b\\c.exe" && NoticesClick.ProgramOf("c.dll") == "c.dll");
		T.Check("a click on a message tells the program what Windows tells it", TrayBalloonCodes());

		static bool TrayBalloonCodes() => Calls(typeof(TrayBalloon), "Click").Contains("TrayReader.Deliver");
	}

	// --- the rules ---

	private static void TheRules()
	{
		NoticesChoices Set(Action<AppSettings>? more = null)
		{
			AppSettings s = new AppSettings { OwnNotices = true };
			more?.Invoke(s);
			return NoticesChoices.Of(s, null);
		}
		NoticesChoices c = Set();
		NoticeWho ours = new NoticeWho(NoticeOwner.Ours);
		NoticeNow calm = new NoticeNow { Recording = false };
		NoticeRule rule = NoticesRules.Plain;
		(string, NoticeNow, NoticeWho, NoticeRule, bool Through, bool Muted, NoticesChoices, NoticeRuling)[] table =
		{
			("nothing special", calm, ours, rule, false, false, c, new(NoticeVerdict.Show)),
			("Windows'", calm, new(NoticeOwner.Windows), rule, true, false, c, new(NoticeVerdict.Nothing)),
			("switched off in Windows", calm, new(NoticeOwner.Nobody, NoticeWhy.OffInWindows), rule, true, false, c, new(NoticeVerdict.Nothing)),
			("switched off on our page", calm, ours, rule with { Place = NoticePlace.Off }, true, false, c, new(NoticeVerdict.Nothing)),
			("no banner in Windows", calm, new(NoticeOwner.Nobody, NoticeWhy.QuietInWindows), rule, true, false, c, new(NoticeVerdict.ListOnly, NoticeHold.ByProgram)),
			("the list only", calm, ours, rule with { Place = NoticePlace.ListOnly }, true, false, c, new(NoticeVerdict.ListOnly, NoticeHold.ByProgram)),
			("a muted chat", calm, ours, rule, true, true, c, new(NoticeVerdict.ListOnly, NoticeHold.Muted)),
			("in a game, also for who comes through", calm with { Game = true, Quiet = true }, ours, rule, true, false, c, new(NoticeVerdict.Hold, NoticeHold.Game)),
			("presenting", calm with { Presenting = true }, ours, rule, false, false, c, new(NoticeVerdict.Hold, NoticeHold.Presenting, true, true)),
			("recording", calm with { Recording = true }, ours, rule, false, false, c, new(NoticeVerdict.Hold, NoticeHold.Recording, false)),
			("perhaps recording: a card without a sound", calm with { Recording = null }, ours, rule, false, false, c, new(NoticeVerdict.Show, NoticeHold.None, false)),
			("two screens show the same", calm with { Duplicated = true }, ours, rule, false, false, c, new(NoticeVerdict.Show, NoticeHold.None, true, true)),
			("... and the user does not mind", calm with { Duplicated = true }, ours, rule, false, false, Set(static s => s.NoticesHide = "Never"), new(NoticeVerdict.Show)),
			("always without words", calm, ours, rule, false, false, Set(static s => s.NoticesHide = "Always"), new(NoticeVerdict.Show, NoticeHold.None, true, true)),
			("this one without words", calm, ours, rule with { Hide = true }, false, false, Set(static s => s.NoticesHide = "Never"), new(NoticeVerdict.Show, NoticeHold.None, true, true)),
			("no sound for this one", calm, ours, rule with { Sound = false }, false, false, c, new(NoticeVerdict.Show, NoticeHold.None, false)),
			("no sounds at all", calm, ours, rule, false, false, Set(static s => s.NoticesSound = false), new(NoticeVerdict.Show, NoticeHold.None, false)),
			("do not disturb", calm with { Quiet = true }, ours, rule, false, false, c, new(NoticeVerdict.ListOnly, NoticeHold.Quiet)),
			("... comes through", calm with { Quiet = true, Hours = true, Mode = "m" }, ours, rule, true, false, c, new(NoticeVerdict.Show)),
			("the hours", calm with { Hours = true }, ours, rule, false, false, c, new(NoticeVerdict.ListOnly, NoticeHold.Hours)),
			("a mode", calm with { Mode = "m", WindowsQuiet = true }, ours, rule, false, false, c, new(NoticeVerdict.Hold, NoticeHold.Mode)),
			("... that switched Windows' own on too, comes through", calm with { Mode = "m", WindowsQuiet = true }, ours, rule, true, false, c, new(NoticeVerdict.Show)),
			("Windows' own do not disturb", calm with { WindowsQuiet = true }, ours, rule, true, false, c, new(NoticeVerdict.Hold, NoticeHold.WindowsQuiet)),
			("locked", calm with { Locked = true }, ours, rule, false, false, c, new(NoticeVerdict.Hold, NoticeHold.Locked))
		};
		foreach ((string what, NoticeNow now, NoticeWho who, NoticeRule r, bool through, bool muted, NoticesChoices of, NoticeRuling want) in table)
		{
			NoticeRuling got = NoticesRules.Verdict(now, who, r, through, muted, of);
			T.Check("decided: " + what, got.Say == want.Say && (got.Say == NoticeVerdict.Nothing || got == want), got + "");
		}
		NoticeKey plain = new NoticeKey(true, null, 1u, null, false, 0L, null);
		(string, string, NoticeKey, NoticesChoices, NoticeWho)[] who2 =
		{
			("an ordinary one", "Zqx", plain, c, ours),
			("no key yet", "Zqx", default, c, ours),
			("security", "Symantec.Zqx", plain, Set(static s => s.NoticesPrograms = "Symantec.Zqx=banner;ours;sound"), new(NoticeOwner.Windows, NoticeWhy.Fixed)),
			("calls", "MSTeams_x!Y", plain, c, new(NoticeOwner.Windows, NoticeWhy.Fixed)),
			("a name that only begins alike", "SymantecX", plain, c, ours),
			("unclear", "Zqx", plain with { Odd = true }, c, new(NoticeOwner.Windows, NoticeWhy.Unclear)),
			("off in Windows, whatever our page says", "Zqx", plain with { Enabled = 0u }, Set(static s => s.NoticesPrograms = "Zqx=banner;ours;sound"), new(NoticeOwner.Nobody, NoticeWhy.OffInWindows)),
			("no banner in Windows", "Zqx", plain with { Banner = 0u }, c, new(NoticeOwner.Nobody, NoticeWhy.QuietInWindows)),
			("... by us", "Zqx", plain with { Banner = 0u, Note = "1|-" }, c, ours),
			("... and our page says ours", "Zqx", plain with { Banner = 0u }, Set(static s => s.NoticesPrograms = "Zqx=banner;ours;sound"), new(NoticeOwner.Ours, NoticeWhy.Chosen)),
			("it has rung once", "Zqx", plain, Set(static s => s.NoticesTraits = "Zqx=rings"), new(NoticeOwner.Windows, NoticeWhy.Rings)),
			("... and our page says ours", "Zqx", plain, Set(static s => (s.NoticesTraits, s.NoticesPrograms) = ("Zqx=rings", "zqx=banner;ours;sound")), new(NoticeOwner.Ours, NoticeWhy.Chosen)),
			("our page says Windows", "Zqx", plain, Set(static s => s.NoticesPrograms = "Zqx=banner;windows;sound"), new(NoticeOwner.Windows, NoticeWhy.Chosen))
		};
		foreach ((string what, string program, NoticeKey key, NoticesChoices of, NoticeWho want) in who2)
		{
			NoticeWho got = NoticesRules.Who(program, in key, of);
			T.Check("who: " + what, got == want, got + "");
		}
		T.Check("which chat: only where two say so", NoticesRules.Chat(new NoticeHeader("h", "x"), "g", "t", "T", true, true) == "h:h" && NoticesRules.Chat(null, "g", "t", "T", true, false).StartsWith("g:g", StringComparison.Ordinal) && NoticesRules.Chat(null, "g", "t", "T", false, false) == ""
			&& NoticesRules.Chat(null, "", "", "Anna", false, true) == "t:Anna" && NoticesRules.Chat(null, "", "", "Anna", false, false) == "" && NoticesRules.Chat(null, "", "", "", false, true) == "" && NoticesRules.Chat(null, "a", "b", "", true, false) != NoticesRules.Chat(null, "ab", "", "", true, false));
		(TimeSpan, TimeSpan)? night = NoticesRules.Hours("22:00-07:00"), day = NoticesRules.Hours("09:30 - 17:00");
		DateTimeOffset At(int h, int m) => new DateTimeOffset(new DateTime(2026, 3, 4, h, m, 0, DateTimeKind.Local));
		T.Check("the hours, also over midnight", NoticesRules.Within(night, new TimeSpan(22, 0, 0)) && NoticesRules.Within(night, new TimeSpan(6, 59, 0)) && !NoticesRules.Within(night, new TimeSpan(7, 0, 0)) && !NoticesRules.Within(night, new TimeSpan(21, 59, 0)) && NoticesRules.Within(day, new TimeSpan(9, 30, 0)) && !NoticesRules.Within(day, new TimeSpan(17, 0, 0))
			&& NoticesRules.Border(night, At(23, 0)) == At(7, 0).AddDays(1.0) && NoticesRules.Border(night, At(7, 0)) == At(22, 0) && NoticesRules.Border(null, At(7, 0)) == null);
		T.Check("... and what are none", new[] { "", "22:00", "22:00-22:00", "25:00-07:00", "a-b", "22:00-07:00-08:00", "2200-0700" }.All(static h => NoticesRules.Hours(h) == null && !NoticesRules.Within(NoticesRules.Hours(h), TimeSpan.Zero)));
		Dictionary<string, NoticeRule> rules = new Dictionary<string, NoticeRule> { ["Zqx=a;b"] = new(NoticePlace.BannerStays, NoticeOwner.Windows, false, true), [@"C:\x y\z.exe"] = new(NoticePlace.Off), ["Ζκξ"] = new(NoticePlace.ListOnly, NoticeOwner.Ours), ["plain"] = new() };
		Dictionary<string, NoticeRule> read = NoticesRules.Rules(NoticesRules.Rules(rules));
		T.Check("the rules come back from the settings as they went in", read.Count == 3 && read.All(r => rules[r.Key] == r.Value) && NoticesRules.Rules("garbage\n=x\n\n=\nx=").Count == 1);
		Dictionary<string, DateTimeOffset?> mute = new Dictionary<string, DateTimeOffset?> { ["A"] = null, ["B"] = At(7, 0) };
		(string salt, Dictionary<string, DateTimeOffset?> all) = NoticesRules.Muted(NoticesRules.Muted("s", mute));
		T.Check("... and the muted ones", salt == "s" && all.Count == 2 && all["A"] == null && all["B"] == At(7, 0) && NoticesRules.Muted("").All.Count == 0 && NoticesRules.Muted("x|y|=on|z=never").All.Count == 0);
		T.Check("... and what was learned", NoticesKnown.Traits(NoticesKnown.Traits(NoticesKnown.Traits("a=rings\nb=c=live\nc=7\nd=x\n=live\ne=answer"))).Count == 3);
		NoticeSummary sum = NoticesRules.Summary(NoticeHold.Game, new[] { ("a", "A", 1L, false), ("b", "B", 9L, false), ("c", "C", 2L, true), ("a", "A", 3L, false), ("d", "D", 4L, false) });
		T.Check("one card for many: who may come through first, then the newest", sum.Text == "C 1, B 1, D 1 and 2 more" && NoticesRules.Summary(NoticeHold.Away, Enumerable.Range(0, 30).Select(static i => ("p" + i, "P", 1L, false)).ToArray()).Text == "30 notifications", sum.Text);
		T.Check("the same words are the same, and of another program not", NoticesRules.Same("A", "x", new[] { "y" }) == NoticesRules.Same("a", "x", new[] { "y" }) && NoticesRules.Same("b", "x", new[] { "y" }) != NoticesRules.Same("a", "x", new[] { "y" }) && NoticesRules.Same("a", "x", new[] { "y", "z" }) != NoticesRules.Same("a", "x", new[] { "yz" }));
	}

	// --- the one-time code: a missed one is a small thing, a wrong one is not ---

	private static readonly (string Text, string Code)[] CodeTexts =
	{
		("Your verification code is 481920", "481920"), ("G-481920 is your Google verification code.", "G-481920"), ("481 920 is your code. Don't share it.", "481 920"), ("Use 123-456 to sign in with this code. It expires in 10 minutes.", "123-456"),
		("Ο κωδικός επαλήθευσης είναι 582913", "582913"), ("Κωδικός: 4821", "4821"), ("K7M2Q9 is your one-time code", "K7M2Q9"), ("Code: 48213", "48213"), ("PIN: 9034", "9034"), ("Your 2FA code is 1234-5678", "1234-5678"),
		("Use code 048213 to verify your e-mail address.", "048213"), ("Εισάγετε τον κωδικό 739201 για να συνδεθείτε.", "739201"), ("739201 είναι ο κωδικός σας. Λήγει σε 5 λεπτά.", "739201"), ("«582913» είναι ο κωδικός επιβεβαίωσης", "582913"), ("Security code\n559201", "559201"),
		("Your code is 559201. It was sent to you at 10:32.", "559201"), ("Your security code is 559201, valid until 14.03.2026", "559201"), ("559201 is your login code", "559201"), ("Κωδ. επαλήθευσης: 8841", "8841"), ("Verification code 8841 for the card ending in 1234", "8841"),
		("Ο κωδικός σας: 312 904", "312 904"), ("Your code: 559201. Again, your code: 559201", "559201"), ("code:481920", "481920"), ("Enter this passcode to continue: 90218834", "90218834"), ("ΚΩΔΙΚΟΣ ΜΙΑΣ ΧΡΗΣΗΣ: 665 120.", "665 120"),
		("[482913] verification code", "482913"), ("Ωραία! Κωδικός επιβεβαίωσης 1190. Μην τον πείτε σε κανέναν.", "1190"), ("Hi\nYour one-time password is\n771204\nDo not reply.", "771204"), ("OTP 663301 for your payment of 25.00 EUR", "663301"), ("Ο κωδικός 4471 λήγει στις 21:30", "4471"),
		// and traps: no button
		("Meeting at 1430 in room 2201", ""), ("Use code SAVE20 at checkout", ""), ("Use code WELCOME10 for your next order", ""), ("Your discount code is 482913", ""), ("Κωδικός έκπτωσης: 482913", ""), ("Έκπτωση 20% με κωδικό SPRING20", ""), ("The build stopped with exit code 80070", ""),
		("Your order 482913 is on its way. Tracking code 99120", ""), ("New code review request #4829", ""), ("Your PIN was changed. Call 2101234567", ""), ("Your PIN was changed. Call 1234 for help", ""), ("Κωδικός παραγγελίας 48213", ""), ("Ο κωδικός πελάτη σας είναι 48213", ""),
		("Your customer code is 48213", ""), ("Your booking code is 48213", ""), ("Our code of conduct was updated in 2026", ""), ("You used 4500 of 5000 minutes with this code", ""), ("Your account 48213 was charged 4500 EUR, verify it now", ""), ("Verify your email: 3 new devices", ""),
		("Pinned: 4829 messages", ""), ("Zip code 10558", ""), ("Τ.Κ. 10558, γράψτε τον κωδικό σας", ""), ("Flight A3 482913, verification needed", ""), ("Verification of 120000 items finished", ""), ("Passcode changed on 2026-03-04", ""), ("Your code was used at 10:32 from 192.168.1.24", ""),
		("Security code sent to +30 6912345678", ""), ("2FA enabled for user 48213", ""), ("482913 and 559201 are your verification codes, each a code", ""), ("The source code has 48213 lines", ""), ("Verification call from 2310 482 913", ""), ("Πληρωμή 48213 € με κωδικό", ""), ("Pay € 4500 with code", ""),
		("Ο κωδικός Wi-Fi δεν άλλαξε. Λογαριασμός 99120", ""), ("Stop code: 0x80070005", ""), ("QR code 482913", ""), ("Κωδικός προϊόντος 48213 διαθέσιμος", ""), ("Κωδικός κράτησης: K7M2Q9", ""), ("Promo! Your code: 7X2K9", ""), ("Κωδικός πληρωμής 90218834", ""), ("Version 48213 is ready, verify", "")
	};

	private static void TheCodes()
	{
		int right = 0, missed = 0, wrong = 0;
		List<string> bad = new List<string>();
		foreach ((string text, string code) in CodeTexts)
		{
			string[] lines = text.Split('\n');
			string got = NoticesRules.Code(lines.Length > 1 ? lines[0] : "", lines.Length > 1 ? lines[1..] : lines);
			string got2 = NoticesRules.Code(lines[0], lines[1..]);
			if (got == code && got2 == code)
			{
				right++;
				continue;
			}
			(missed, wrong) = got.Length == 0 && got2.Length == 0 ? (missed + 1, wrong) : (missed, wrong + 1);
			bad.Add($"\"{text.Replace('\n', '/')}\" -> \"{got}\"");
		}
		T.Check($"codes: {CodeTexts.Length} texts, none wrong", wrong == 0, string.Join("; ", bad));
		T.Check("... and at most 1 in 15 missed", missed * 15 <= CodeTexts.Count(static c => c.Code.Length > 0), $"{right} right, {missed} missed, {wrong} wrong");
		T.Check("a letter has no code", NoticesRules.Code("", new[] { "Your code is 481920 " + new string('a', 1300) }) == "");
	}

	// --- Windows' book and the texts in it ---

	private static void TheBook()
	{
		// a real file, as Windows keeps it: with its journal beside it, and somebody writing
		string file = Path.Combine(T.Out, "made-up.db");
		sqlite3_open_v2(Encoding.UTF8.GetBytes(file + "\0"), out nint db, 6, 0);
		try
		{
			Pretend.Exec(db, "pragma journal_mode=wal;");
			Pretend.Tables(db);
			Pretend.Exec(db, Pretend.Insert(5L, "Zqx.Mail", "toast", "", "", 50L, 0L, Pretend.Toast(W + " ά")) + Pretend.Insert(6L, "Zqx.Mail", "tile", "", "", 60L, 0L, "<tile/>") + Pretend.Insert(7L, "Zqx.Mail", "toastCondensed", "", "", 70L, 0L, "") + "insert into NotificationData values(5,'a','b');");
			using (NoticesBook? b = NoticesBook.Open(file, out NoticesBook.Found f))
			{
				T.Check("a book on the disk is read while another one writes", f == NoticesBook.Found.Open && b!.Recent() is [(5L, 50L), (7L, 70L)] && b.Row(5L) is { Program: "Zqx.Mail", Condensed: false, Id: "5@32" } && b.Row(6L) == null && b.Row(7L)!.Condensed && b.Arrival(5L) == 50L && b.Arrival(9L) == 0L, f + "");
				T.Check("... and not written to", b != null && Writes(b, "delete from Notification") == 8);
				Pretend.Exec(db, Pretend.Insert(8L, "Zqx.Mail", "toast", "", "", 80L, 0L, "x"));
				T.Check("... new ones are seen", b!.Recent().Count == 3);
			}
			Pretend.Exec(db, "drop table NotificationData; drop table Notification; create table Notification(Id integer, Whatever text);");
			NoticesBook.Open(file, out NoticesBook.Found strange)?.Dispose();
			NoticesBook.Open(Path.Combine(T.Out, "no", "such.db"), out NoticesBook.Found missing)?.Dispose();
			NoticesBook.Open(Path.Combine(T.Out, "going.txt"), out NoticesBook.Found text)?.Dispose();
			T.Check("another kind of book, none, or a file that is none", strange == NoticesBook.Found.Strange && missing == NoticesBook.Found.Missing && text == NoticesBook.Found.Strange, $"{strange} {missing} {text}");
		}
		finally
		{
			sqlite3_close(db);
			foreach (string f in new[] { file, file + "-wal", file + "-shm" })
			{
				File.Delete(f);
			}
		}
		(Notice, NoticeSource) Read(string xml, Dictionary<string, string>? values = null, string program = "Zqx.Mail") => NoticesStore.Read(new NoticeRow(1L, program, "toast", "", "", 1L, 0L, xml, values), "Mail", null);
		(string, string)[] broken = { ("nothing", ""), ("no XML", "zqxword"), ("half of it", "<toast><visual>"), ("another kind", "<html/>"), ("no texts", "<toast/>"), ("a list of its own", "<!DOCTYPE toast [<!ENTITY a \"zqxword\">]><toast><visual><binding template=\"ToastGeneric\"><text>&a;</text></binding></visual></toast>") };
		T.Check("what cannot be read gives a notice without words, and never none", broken.All(b => Read(b.Item2).Item1 is { Title: "", Lines.Count: 0 } n && n.Name == "Mail"));
		(Notice m, _) = Read(Pretend.Toast("a\u202Eb\u009Fc", "x\r\ny   z\n\n\nq\u2066"));
		T.Check("no signs that turn the writing round, no others that are not seen", m.Title == "ab c" && m.Lines.SequenceEqual(new[] { "x", "y z", "q" }), m.Title + "|" + string.Join("|", m.Lines));
		(m, _) = Read(Pretend.Toast(new string('a', 5000), new string('b', 5000)));
		T.Check("at most 4000 letters", m.Title.Length + m.Lines.Sum(static l => l.Length) <= 4000, m.Title.Length + "");
		(m, _) = Read(Encoding.UTF8.GetString(new UTF8Encoding(false).GetBytes(Pretend.Toast("\U0001F600", "x").Replace("x</text>", "\uD83D</text>"))));
		T.Check("half a letter harms nobody", m.Title == "\U0001F600");
		(m, NoticeSource s) = Read("<toast launch=\"\"><visual><binding template=\"ToastGeneric\"><text>{t}</text><text>{x}</text><progress value=\"{v}\" status=\"{s}\"/></binding></visual></toast>", new Dictionary<string, string> { ["t"] = "T", ["v"] = "7.5", ["s"] = "S" });
		T.Check("values beside it are filled in, and it is known that they move", m.Title == "T" && m.Lines is ["{x}"] && m.Progress is { Value: 1.0, Status: "S" } && s is { Live: true, HasLaunch: true, Launch: "" } && NoticesKnown.Trait(m, s.Live) == NoticeTrait.Live);
		foreach (string address in new[] { "https://a.b/c.png", "http://127.0.0.1:1/c.png", "\\\\127.0.0.1\\zqx\\c.png", "file://127.0.0.1/zqx/c.png", "//127.0.0.1/c.png", "ms-appx:///c.png", "ms-appdata:///local/../../../c.png", "c.png", "..\\c.png", "C:c.png", "C:\\a\\b.png:stream", "file:///\\\\pc\\x.png", "\\\\?\\C:\\x.png" })
		{
			string? got = NoticesStore.Local(address, "Zqx.Mail");
			T.Check("no picture from there: " + address, got == null, got ?? "");
		}
		T.Check("... and from this PC", NoticesStore.Local("file:///C:/Windows/zqx%20a.png", "Zqx.Mail") == @"C:\Windows\zqx a.png" && NoticesStore.Local(@"C:\Windows\..\x.png", "Zqx.Mail") == @"C:\x.png");
		T.Check("no text in what a notice says about itself", new object[] { m, s, new NoticeRow(1L, "P", "toast", W, W, 1L, 0L, W, null), new NoticeButton(W, W), new NoticeInput(W, W), new NoticeStep(NoticeRoute.Link, W) }.All(static o => !o.ToString()!.Contains(W, StringComparison.Ordinal)));

		static int Writes(NoticesBook b, string sql) => sqlite3_exec((nint)typeof(NoticesBook).GetField("_db", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(b)!, Encoding.UTF8.GetBytes(sql + "\0"), 0, 0, 0) & 0xFF;
	}

	// --- what the real Windows answers: only asked, and no notification is read ---

	private static void AskedOfWindows()
	{
		NoticesWindows w = new NoticesWindows();
		TimeSpan since = w.SignedIn;
		T.Check("since when somebody is signed in", since > TimeSpan.Zero && since < TimeSpan.FromDays(90.0), since + "");
		T.Check("locked or not, by two ways", w.Unlocked == (Process.GetProcessesByName("LogonUI").Length == 0), w.Unlocked + "");
		int? mode = NoticesWindows.WindowsMode();
		T.Check("how quiet Windows is", mode is null or >= 0 and <= 2, mode?.ToString(CultureInfo.InvariantCulture) ?? "not told");
		T.Check("whether two screens show the same", NoticesWindows.Duplicated() == false || System.Windows.Forms.Screen.AllScreens.Length < 9);
		bool? shows = null;
		T.Check("whether a banner of Windows is there", Record(() => shows = w.WindowsShowsOne()) == null && shows != null, shows + "");
		string? service = NoticesWindows.ServiceName();
		int told = 0;
		bool watched = false;
		T.Check("the service of this user, and it can be watched", service != null && service.StartsWith("WpnUserService_", StringComparison.Ordinal) && Record(delegate
		{
			using IDisposable? watch = w.Anew(() => told++);
			T.Rest(300);
			watched = watch != null;
		}) == null && watched && told == 0, $"{watched} {told}");
		NoticesBook.Open(NoticesBook.Real, out NoticesBook.Found found)?.Dispose();
		T.Check("its book is one we can read (no line of it is)", found == NoticesBook.Found.Open, found + "");
		// (only how many: no name of this PC is written down)
		string n = "";
		T.Check("where programs are written down before they send anything", Record(() => n = string.Join(", ", new[] { NoticesPlace.Tray, NoticesPlace.Registered, NoticesPlace.Menu }.Select(p => { Stopwatch sw = Stopwatch.StartNew(); int all = w.Names(p).Count(); return $"{p} {all} in {sw.ElapsedMilliseconds} ms"; }))) == null && !n.Contains("Menu 0"), n);
		int comes = 0;
		T.Check("... and it can be watched", Record(delegate
		{
			using IDisposable? watch = w.Comes((_, _) => comes++);
			T.Rest(300);
			watch!.Dispose();
		}) == null && comes < 10, comes + "");
		NoticeNow? now = null;
		T.Check("what holds at the moment", Record(() => now = w.Around()) == null && now != null, now is null ? "" : $"game {now.Game}, full {now.Full}, recording {now.Recording}");
		T.Check("nothing of the real switch can be written by a test", NoticesSwitch.Root == null && NoticesSwitch.Testing && !NoticesSwitch.Take("Zqx.Never") && NoticesSwitch.Back() == 0);

		static Exception? Record(Action act)
		{
			try
			{
				act();
				return null;
			}
			catch (Exception ex)
			{
				T.Note("     " + ex.GetType().Name);
				return ex;
			}
		}
	}

	// --- what it costs, with the system's own clock, threads and word from the registry ---

	private sealed class Alive : Pretend
	{
		internal int Rang, Timers;

		internal override DateTimeOffset Now => DateTimeOffset.Now;

		internal override void Run(Action act) => ThreadPool.UnsafeQueueUserWorkItem(static a => ((Action)a!)(), act);

		private sealed class Clock : IDisposable
		{
			internal Timer? Of;

			internal Action Ended = static () => { };

			private int _over;

			public void Dispose()
			{
				if (Interlocked.Exchange(ref _over, 1) == 0)
				{
					Of?.Dispose();
					Ended();
				}
			}
		}

		internal override IDisposable After(TimeSpan time, Action act)
		{
			Interlocked.Increment(ref Timers);
			Clock c = new Clock { Ended = () => Interlocked.Decrement(ref Timers) };
			c.Of = new Timer(delegate { c.Dispose(); act(); }, null, Timeout.Infinite, Timeout.Infinite);
			c.Of.Change((long)Math.Max(0.0, time.TotalMilliseconds), Timeout.Infinite);
			return c;
		}

		internal override IDisposable? Written(Action told, Action lost) => NoticesKeyWatch.Begin(NoticesSwitch.Watched, delegate { Interlocked.Increment(ref Rang); told(); }, make: NoticesSwitch.MayWrite, lost: lost);

		internal void Real(string program, string title)
		{
			long at = DateTime.UtcNow.ToFileTimeUtc();
			Sql(Insert(Next++, program, "toast", "", "", at, 0L, Toast(title)));
			Has(program, added: at);
		}
	}

	private static void EngineAtRest()
	{
		(double none, _) = QuietCount.During(1500, 1500);
		using Process me = Process.GetCurrentProcess();
		using Alive w = new Alive();
		for (int i = 0; i < 20; i++)
		{
			w.Has("Zqx.P" + i, banner: 1);
		}
		NoticesSwitch.Keep("Told", 1L);
		NoticesSample.Paper p = new NoticesSample.Paper();
		Notices.Screen = p;
		Stopwatch sw = Stopwatch.StartNew();
		NoticesWatch e = NoticesWatch.Begin(false, w);
		Notices.Engine = e;
		double begun = sw.Elapsed.TotalMilliseconds;
		bool there = T.Until(() => e.State == NoticesState.Ours && w.Notes == 20);
		T.Check("20 programs are ours, and the shell did not wait for it", there && begun < 20.0, $"{begun:0.0} ms on the screen thread, all after {sw.ElapsedMilliseconds} ms");
		T.Rest(2000);
		List<double> times = new List<double>();
		for (int i = 0; i < 20; i++)
		{
			int had = p.Up.Count;
			sw.Restart();
			w.Real("Zqx.P" + i, W + " first " + i);
			while (p.Up.Count == had && sw.ElapsedMilliseconds < 2000)
			{
				Pump();
			}
			times.Add(sw.Elapsed.TotalMilliseconds);
			T.Rest(60);
		}
		times.Sort();
		T.Check("told by the registry, read and handed to the screen", p.Up.Count == 20 && times[^2] < 250.0, $"middle {times[10]:0.0} ms, slowest {times[^1]:0.0} ms");
		int drawn = 0;
		void Away()
		{
			drawn += p.Up.Count;
			foreach (Notice n in p.Up.ToArray())
			{
				e.Gone(n, NoticeGone.Time);
			}
			p.Up.Clear();
			p.Told.Clear();
		}
		Away();
		T.Rest(2500);
		long before = GC.GetTotalMemory(forceFullCollection: true);
		int handles = Handles();
		drawn = 0;
		for (int i = 0; i < 500; i++)
		{
			w.Real("Zqx.P" + i % 20, W + " " + i);
			if (i % 20 == 19)
			{
				T.Until(() => p.Up.Count >= 20, 1000);
				Away();
			}
		}
		T.Until(() => e.Count.All == 0 && Volatile.Read(ref w.Timers) == 0, 8000);
		Away();
		T.Rest(300);
		long more = GC.GetTotalMemory(forceFullCollection: true) - before;
		T.Check("500 in a row, each on a card", drawn == 500, drawn + "");
		T.Check("... and after them within 1 MB, and no more handles", more < 1 << 20 && Handles() - handles < 25, $"{more / 1024} KB, {Handles() - handles} handles");
		int rang = Volatile.Read(ref w.Rang);
		(double n1, string what) = QuietCount.During(3000, 5000);
		T.Check("at rest: no timer, no word from the registry, and nothing for the screen thread to do", Volatile.Read(ref w.Timers) == 0 && Volatile.Read(ref w.Rang) == rang && n1 <= none + 0.5, $"{w.Timers} timers, {n1:0.0} a second (without: {none:0.0}) {what}");
		T.Check("... also none for the shell's own clock", !Calls(typeof(NoticesWatch), "Front").Contains("Timer..ctor") && FrontMs() < 0.01, $"{FrontMs() * 1000.0:0.00} us a look");
		// on and off twenty times
		handles = Handles();
		int missing = 0;
		for (int i = 0; i < 20; i++)
		{
			_ = e.UseOurs(false);
			missing += T.Until(() => w.Notes == 0 && e.State == NoticesState.Windows, 3000) ? 0 : 1;
			_ = e.UseOurs(true);
			missing += T.Until(() => w.Notes == 20 && e.State == NoticesState.Ours, 3000) ? 0 : 1;
		}
		T.Check("the switch twenty times off and on", missing == 0 && Handles() - handles < 25, $"{missing} missing, {Handles() - handles} handles");
		sw.Restart();
		int n2 = NoticesWatch.End();
		T.Check("20 programs given back", n2 == 20 && w.Notes == 0 && sw.Elapsed.TotalMilliseconds < 100.0, $"{sw.Elapsed.TotalMilliseconds:0.0} ms");
		Pretend.Ended(e);

		int Handles()
		{
			me.Refresh();
			return me.HandleCount;
		}

		static double FrontMs()
		{
			Stopwatch s = Stopwatch.StartNew();
			for (int i = 0; i < 1000; i++)
			{
				NoticesWatch.Front();
				NoticesWatch.Tick();
			}
			return s.Elapsed.TotalMilliseconds / 1000.0;
		}
	}

	// --- 8. no word of a notification in a log ---

	private static void NoWordsInTheLog()
	{
		StringBuilder? own = typeof(Logger).GetField("Pending", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) as StringBuilder;
		string all;
		lock (AllSaid)
		{
			all = string.Join("\n", AllSaid) + "\n" + own;
		}
		T.Check("the log has lines", T.More.Length > 0 || (AllSaid.Count > 300 && own != null), AllSaid.Count + "");
		string[] found = new[] { W, "481920", "h1", "session", "https:", "send" }.Where(s => all.Contains(s, StringComparison.OrdinalIgnoreCase)).ToArray();
		T.Check("... and none has a word of a notification", found.Length == 0, string.Join(",", found));
		T.Check("... which would be seen", (all + "\nx " + W).Contains(W, StringComparison.Ordinal));
	}
}
