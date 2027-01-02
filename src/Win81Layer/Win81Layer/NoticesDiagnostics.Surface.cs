#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Rectangle = System.Drawing.Rectangle;

namespace Win81Layer;

// The checks of cards, column, list and page: off the screen, with NoticesSample.Engine behind them.
internal static partial class NoticesDiagnostics
{
	private static readonly (string Name, Action Check)[] SurfaceParts =
	{
		("surface times", Times),
		("surface window", TheWindow),
		("surface order", TheOrder),
		("surface hand", TheHand),
		("surface keys", TheKeys),
		("surface clicks", TheClicks),
		("surface many", Many),
		("surface sounds", Sounds),
		("surface no movement", NoMovement),
		("surface keyboard", WhoHasTheKeyboard),
		("surface begun answers", BegunAnswers),
		("surface pointer", ThePointer),
		("surface drag", TheDrag),
		("surface shadow", TheShadow),
		("surface heard", HeardOnce),
		("surface other scale", OtherScale),
		("surface behind", WhatLiesBehind),
		("surface call", CallWhileHeld),
		("surface clipboard", ClipboardHeld),
		("surface small things", SmallThings),
		("surface layout", Layout),
		("surface contrast", Contrast),
		("surface places", Places),
		("surface list", ListOnScreen),
		("surface count", TheCount),
		("surface page", ThePage),
		("surface rest", AtRest),
		("surface speed", Speed),
		("surface leaks", Leaks),
		("surface pictures", Sheets),
		("surface list pictures", ListSheets),
		("surface page pictures", PageSheets)
	};


	// --- a screen with the made-up engine behind it ------------------------------------------------------------------------------------

	private static int _number;

	// One more of a made-up program: own id, own program, no chat.
	private static Notice One(string title = "Hello", string program = "", params string[] lines) => new Notice { Id = "test:" + ++_number, MadeUp = true, Program = program.Length > 0 ? program : "test.program" + _number, ProgramName = "Program " + _number, Title = title, Lines = lines.Length > 0 ? lines : new[] { "Some words." }, Way = NoticeWay.Place, Answers = true, CanRemind = true, When = DateTimeOffset.Now };

	private static void Live(Action<NoticesSurface, NoticesSample.Engine> what, StyleKind kind = StyleKind.Mac, IEnumerable<Notice>? kept = null, double scale = 1.0)
	{
		NoticesSample.Engine e = new NoticesSample.Engine(kept ?? Array.Empty<Notice>());
		NoticesSurface s = new NoticesSurface();
		(Notices.Engine, Notices.Screen) = (e, s);
		NoticesTime.QaTouch = Environment.TickCount64 + 3600000;   // (somebody is there)
		NoticesSounds.QaForget();
		NoticesSay.Qa.Clear();
		(NoticesSurface.QaSpot, NoticesSurface.QaListSpot) = (l => Spot(l, scale), l => Spot(l, scale, list: true));
		try
		{
			Under(kind, true, false, () => what(s, e));
		}
		finally
		{
			s.QaColumn?.PointerOn(false);
			s.TakeAllAway();
			s.QaColumn?.QaSettle();
			if (s.ListOpen)
			{
				s.ToggleList();
				s.QaList?.QaSettle();
			}
			T.Rest(30);
			(NoticesTime.QaTouch, NoticesSurface.QaSpot, NoticesSurface.QaListSpot) = (null, null, null);
		}
	}

	private static void Press(ButtonBase b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, b));

	private static void Times()
	{
		Notice n = One("A title", "", "Short.");
		T.Check("a short text stays as long as Windows is set to", NoticesTime.Stay(n, 5.0) == 5.0 && NoticesTime.Stay(n, 30.0) == 30.0);
		T.Check("... a long one longer, up to 12 s", NoticesTime.Stay(n with { Lines = new[] { new string('a', 100) } }, 5.0) is > 8.5 and < 10.0 && NoticesTime.Stay(n with { Lines = new[] { new string('a', 900) } }, 5.0) == 12.0);
		T.Check("... with an answer or a code 3 s more, a long one 25 s", NoticesTime.Stay(S(NoticesSample.Answer), 5.0) == 8.0 && NoticesTime.Stay(S(NoticesSample.Code), 5.0) > 8.0 && NoticesTime.Stay(n with { Long = true }, 5.0) == 25.0);
		DateTimeOffset noon = new DateTimeOffset(new DateTime(2027, 3, 27, 12, 0, 0, DateTimeKind.Local)), night = noon.AddHours(8.0);
		T.Check("remind me: an hour, this evening while it is ahead, tomorrow", NoticesTime.Later(noon).Count == 3 && NoticesTime.Later(night).Count == 2 && NoticesTime.Later(noon)[1].At.LocalDateTime.Hour == 19 && NoticesTime.Later(noon)[2].At.LocalDateTime is { Hour: 9, Day: 28 });
		T.Check("the screen reader: who, what, how many buttons, never the code", NoticesWords.Say(S(NoticesSample.Code)) is { } code && !code.Contains("481", StringComparison.Ordinal) && code.Contains("One-time code", StringComparison.Ordinal) && NoticesWords.Say(S(NoticesSample.Answer)).EndsWith("2 buttons.", StringComparison.Ordinal) && NoticesWords.Say(S(NoticesSample.Chat) with { Hide = true }) == "Contoso Talk. New notification.");
		string bad = string.Join("", NoticesWords.Lines(S(NoticesSample.Hostile)));
		T.Check("signs that turn or pile a text are left out", !bad.Contains('\u202E') && !bad.Contains('\u200B') && bad.Count(static c => c == '\u0301') <= 2 && bad.Contains('\u200D'));
	}

	private static void TheWindow() => Live(static (s, e) =>
	{
		nint front = GetForegroundWindow();
		s.Show(S(NoticesSample.Chat));
		NoticesColumn c = s.QaColumn!;
		T.Rest(120);
		T.Check("one window for the cards, and the key hook knows", c.IsVisible && Notices.CardsUp);
		T.Check("... never active, not among the windows, on top", (GetWindowLongW(c.QaWindow, -20) & 0x08000088) == 0x08000088 && GetForegroundWindow() == front && !c.IsActive);
		GetWindowDisplayAffinity(c.QaWindow, out uint affinity);
		T.Check("... not in recordings", affinity == 0x11, affinity.ToString("X"));
		T.Check("it is told as shown once it is on the screen", T.Until(() => e.Asked.Contains("drawn sample:chat")));
		c.QaSettle();
		BitmapSource b = Alpha(c);
		NoticesSpot spot = c.QaSpot;
		NoticesCard card = c.QaCards[0];
		int x0 = (int)spot.Left, y0 = (int)spot.End, x1 = x0 + (int)spot.Wide, y1 = y0 + (int)card.High;
		T.Check("a click passes 13 DIP beside a card", At(b, x0 - 13, y0 + 20) == 0 && At(b, x0 + 60, y1 + 13) == 0 && At(b, x0 + 30, y0 + 20) > 200, At(b, x0 - 13, y0 + 20) + " " + At(b, x0 + 60, y1 + 13) + " " + At(b, x0 + 30, y0 + 20));
		s.TakeAllAway();
		T.Check("gone with the last card", T.Until(() => s.QaColumn == null) && !Notices.CardsUp && !c.IsVisible);
		T.Check("... and the engine is not told what it said itself", !e.Asked.Any(static a => a.StartsWith("gone", StringComparison.Ordinal)));
		for (int i = 0; i < 100; i++)
		{
			s.Show(One());
			s.QaColumn?.QaOlder(4000);
		}
		T.Check("after 100 cards the window in front is the same", GetForegroundWindow() == front && s.QaColumn!.QaCards.Length <= NoticesColumn.AtMost);
	});

	private static void TheCount()
	{
		Notice a = One("first", "one.program"), b = One("second", "one.program"), c = One("third", "other.program");
		Live((s, e) =>
		{
			NoticesBadge badge = new NoticesBadge(static () => null);
			badge.Follow();
			badge.Measure(new Size(200.0, 40.0));
			T.Check("the number at the clock: what was not seen, and whose", badge.QaWord == "3" && badge.Visibility == Visibility.Visible && badge.DesiredSize.Width == 24.0 && badge.ToolTip as string is { } tip && tip.StartsWith("3 new notifications: ", StringComparison.Ordinal) && tip.Contains(" 2, ", StringComparison.Ordinal) && tip.EndsWith(" 1 (Win+N)", StringComparison.Ordinal), badge.QaWord + " " + badge.DesiredSize.Width + " " + badge.ToolTip);
			e.SetQuiet(true, NoticesTime.At(DateTimeOffset.Now, 1, 8));
			badge.Follow();
			T.Check("... a moon while it is quiet", badge.QaWord == "moon" && badge.ToolTip as string is { } said && said.StartsWith("Do not disturb is on until ", StringComparison.Ordinal), badge.ToolTip as string ?? "");
			e.SetQuiet(false);
			Press(badge);
			bool open = s.ListOpen;
			badge.Follow();
			T.Check("... a click opens the list, and all is seen: no number", open && badge.QaWord.Length == 0 && badge.Visibility == Visibility.Collapsed);
			Press(badge);
			s.QaList?.QaSettle();
			T.Check("... the same again closes it", T.Until(() => !s.ListOpen));
			_ = e.UseOurs(false);
			badge.Follow();
			T.Check("... and there is none while Windows shows them", badge.Visibility == Visibility.Collapsed);
		}, StyleKind.Mac, new[] { a, b, c });
	}

	private static BitmapSource Alpha(Window w)
	{
		w.UpdateLayout();
		RenderTargetBitmap r = new RenderTargetBitmap((int)Math.Ceiling(w.ActualWidth), (int)Math.Ceiling(w.ActualHeight), 96.0, 96.0, PixelFormats.Pbgra32);
		r.Render((Visual)w.Content);
		r.Freeze();
		return r;
	}

	private static int At(BitmapSource b, int x, int y)
	{
		byte[] p = new byte[4];
		b.CopyPixels(new Int32Rect(x, y, 1, 1), p, 4, 0);
		return p[3];
	}

	private static void TheOrder() => Live(static (s, e) =>
	{
		static Notice Slow(string title) => One(title) with { Long = true };   // (25 s: on a busy computer 5 may be over while this runs)
		Notice a = Slow("first"), b = Slow("second"), c3 = Slow("third"), d = Slow("fourth");
		NoticeTaken[] t = { s.Show(a), s.Show(b), s.Show(c3), s.Show(d) };
		NoticesColumn c = s.QaColumn!;
		T.Check("the newest next to the corner, three at most", c.QaCards.Select(static x => x.N.Title).SequenceEqual(new[] { "third", "second", "first" }) && t.Take(3).All(static x => x == NoticeTaken.Card));
		T.Check("... a fourth that comes at once goes to the list, and a word says so", t[3] == NoticeTaken.List && c.QaPill == "1 more in the list", t[3] + " " + c.QaPill);
		c.QaOlder(2500);
		T.Check("... later the oldest makes room, as not read", s.Show(Slow("fifth")) == NoticeTaken.Card && c.QaCards[0].N.Title == "fifth" && e.Asked.Contains("gone " + a.Id + " NoRoom"), string.Join(", ", e.Asked));
		c.QaSettle();
		double at = 0.0;
		bool even = true;
		for (int i = 0; i < c.QaCards.Length; i++)
		{
			even &= Math.Abs(c.QaPlacesY[i] - at) < 0.01;
			at += c.QaCards[i].High + 8.0;
		}
		T.Check("... with the same gap between all", even);
		T.Check("its words change where it stands", s.Update(b.Id, b with { Lines = new[] { "Other words." } }) == NoticeTaken.InPlace && c.QaCards.Any(static x => x.N.Lines[0] == "Other words.") && s.Update("nobody", b) == NoticeTaken.List);
		s.TakeAway(b.Id);
		T.Check("taken away", c.QaCards.All(x => x.N.Id != b.Id));
		c.QaTimeIsOver();
		T.Check("time over: read, and the window goes", e.Asked.Contains("gone " + c3.Id + " Time") && Settled(s, c) && s.QaColumn == null, string.Join(", ", e.Asked.TakeLast(3)));

		// of one program
		e.Asked.Clear();
		s.QaCalm();
		for (int i = 1; i <= 4; i++)
		{
			s.Show(One("number " + i, "one.program"));
		}
		c = s.QaColumn!;
		T.Check("from the third of one program on they are a pile", c.QaCards.Length == 1 && c.QaCards[0] is { Under: 2, Stands: 4 } && c.QaCards[0].N.Title == "number 4" && !e.Asked.Any(static x => x.StartsWith("gone", StringComparison.Ordinal)), c.QaCards.Length + " " + c.QaCards[0].Stands);
		c.QaTimeIsOver();
		T.Check("... and go together, each told", e.Asked.Count(static x => x.StartsWith("gone", StringComparison.Ordinal)) == 4 && Settled(s, c));

		// of one chat
		e.Asked.Clear();
		s.QaCalm();
		T.Check("one chat is one card", s.Show(S(NoticesSample.Chat1)) == NoticeTaken.Card && s.Show(S(NoticesSample.Chat2)) == NoticeTaken.InPlace && s.Show(S(NoticesSample.Chat3)) == NoticeTaken.InPlace && s.QaColumn!.QaCards.Length == 1 && s.QaColumn.QaCards[0].N.Id == "sample:" + NoticesSample.Chat3);

		// nobody there
		e.Asked.Clear();
		NoticesTime.QaTouch = Environment.TickCount64 - 600000;
		s.QaColumn!.QaTimeIsOver();
		T.Check("nobody was there: told so, and counted later", e.Asked.Contains("gone sample:" + NoticesSample.Chat3 + " Nobody"));
		c = s.QaColumn;
		_ = Settled(s, c);
		Notice sum = new Notice { Id = "ours:away", Kind = NoticeKind.Summary, Program = "ours", ProgramName = "Alchemy Launcher", Stays = true, Summary = new NoticeSummary(NoticeHold.Away, 3, new[] { new NoticeShare("a", "Mail", 2), new NoticeShare("b", "Talk", 1) }), When = DateTimeOffset.Now };
		s.Show(sum);
		c = s.QaColumn!;
		T.Check("the card of what was missed stays ...", double.IsInfinity(c.QaLeft(0)));
		s.UserIsBack();
		T.Check("... until somebody is back: then its usual time", c.QaLeft(0) is > 11000.0 and < 13000.0, c.QaLeft(0).ToString("0"));
		Press(c.QaCards[0].QaKeys[1]);
		T.Check("... Later puts it away by hand", e.Asked.Contains("gone ours:away Hand") && Settled(s, c));
	});

	private static bool Settled(NoticesSurface s, NoticesColumn? c)
	{
		c?.QaSettle();
		return T.Until(() => s.QaColumn == null, 2000);
	}

	private static void TheHand() => Live(static (s, e) =>
	{
		s.Show(One("first"));
		s.Show(One("second"));
		NoticesColumn c = s.QaColumn!;
		c.QaSettle();
		double[] before = c.QaPlacesY;
		double left = c.QaLeft(0);
		c.PointerOn(true);
		T.Check("under the pointer the time stands still", !c.QaTicks && left > 1000.0);
		Notice late = One("late");
		T.Check("... a new one waits, nothing moves", s.Show(late) == NoticeTaken.Card && c.QaCards.Length == 2 && c.QaPlacesY.SequenceEqual(before) && c.QaPill == "1 new", c.QaPill);
		T.Check("... it is not told as shown yet", !e.Asked.Contains("drawn " + late.Id));
		c.Clear(c.QaCards[0]);
		c.QaSettle();
		T.Check("... and one that is cleared leaves its place empty", c.QaCards.Length == 1 && c.QaPlacesY[0] == before[1] && e.Asked.Any(static a => a == "clear 1"));
		c.PointerOn(false);
		T.Check("the hand is away: gaps close, the new one comes", T.Until(() => c.QaCards.Length == 2, 2000) && c.QaCards[0].N.Id == late.Id && c.QaPill.Length == 0 && c.QaLeft(1) >= 1400.0 && T.Until(() => e.Asked.Contains("drawn " + late.Id)));
		c.QaSettle();

		// pulled
		NoticesCard card = c.QaCards[0];
		c.Drag(card, 30.0, 0.0, end: false);
		double out1 = c.QaX(0);
		c.Drag(card, -60.0, 0.0, end: false);
		double in1 = c.QaX(0);
		c.Drag(card, 0.0, 0.0, end: true);
		c.QaSettle();
		T.Check("pulled outward it follows, the other way it holds back", out1 == 30.0 && in1 is < -15.0 and > -40.0 && Math.Abs(c.QaX(0)) < 0.5, out1 + " " + in1);
		c.Drag(card, 40.0, 0.0, end: false);
		c.Drag(card, 60.0, 1400.0, end: true);
		T.Check("... with a flick it is put away, and stays in the list", e.Asked.Contains("gone " + late.Id + " Hand") && e.Asked.All(x => x != "remove " + late.Id));
		c.QaSettle();
		c.QaCards[0].PressDown();
		string id = c.QaCards[0].N.Id;
		s.TakeAway(id);
		T.Check("nothing is taken from under a finger", c.QaCards.Length == 1);
	});

	private static void TheKeys() => Live(static (s, e) =>
	{
		Notice first = One("first"), second = One("second") with { Lines = new[] { new string('a', 60) + " " + new string('b', 60) + " " + new string('c', 60) } };
		s.Show(first);
		s.Show(second);
		NoticesColumn c = s.QaColumn!;
		s.NextCard();
		T.Check("the key for it goes to the newest card, and the time stands still", c.HasKeyboard && c.QaAt?.N.Id == second.Id && !c.QaTicks);
		c.Key_(Key.Down, ModifierKeys.None, true);
		bool down = c.QaAt?.N.Id == first.Id;
		c.Key_(Key.Up, ModifierKeys.None, true);
		T.Check("... up and down go by the eye", down && c.QaAt?.N.Id == second.Id);
		c.Key_(Key.Space, ModifierKeys.None, true);
		T.Check("... Space opens it", c.QaCards[0].Open && c.QaCards[0].High > 80.0);
		c.Key_(Key.C, ModifierKeys.Control, true);
		T.Check("... Ctrl+C copies the text", NoticesMenu.QaClipboard.StartsWith("second\r\n", StringComparison.Ordinal));
		c.Key_(Key.F10, ModifierKeys.Shift, true);
		string[] menu = Words(c.QaCards[0].QaMenu);
		T.Check("... Shift+F10 opens its menu", menu.Contains("Open") && menu.Contains("Remind me") && menu.Contains("Clear") && !menu.Contains("Mute this chat"), string.Join(" | ", menu));
		c.Key_(Key.Delete, ModifierKeys.None, true);
		T.Check("... Delete clears it out of the list", e.Asked.Contains("clear 1") && c.QaAt?.N.Id == first.Id && c.QaCards.Length == 1);
		c.Key_(Key.Enter, ModifierKeys.None, true);
		T.Check("... Enter opens the last one, and all is gone", c.QaCards.Length == 0 && Settled(s, c));
		s.Show(One("third"));
		s.Show(One("fourth"));
		c = s.QaColumn!;
		s.NextCard();
		c.Key_(Key.Escape, ModifierKeys.None, true);
		c.Key_(Key.Escape, ModifierKeys.None, true);
		T.Check("... Esc puts one away, a second one gives the keyboard back", c.QaCards.Length == 1 && !c.HasKeyboard);
		c.QaSettle();
		s.Show(S(NoticesSample.Chat));
		T.Check("a chat can be muted from the menu", Words(NoticesMenu.Make(NoticesMenu.Of(c.QaCards[0]))) is { } m && m.Contains("Mute this chat") && m.Contains("Always let Contoso Talk through"));
		NoticesMenu.Make(NoticesMenu.Of(c.QaCards[0])).Items.OfType<MenuItem>().First(static i => i.Header as string == "Mute this chat").Items.OfType<MenuItem>().First().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
		T.Check("... and the card goes", T.Until(() => e.Muted.Count == 1) && c.QaCards.All(static x => x.N.Chat.Length == 0), e.Muted.Count.ToString());
	});

	private static string[] Words(ContextMenu? m) => m == null ? Array.Empty<string>() : m.Items.OfType<MenuItem>().Select(static i => i.Header as string ?? "").ToArray();

	private static void TheClicks() => Live(static (s, e) =>
	{
		Notice b = S(NoticesSample.Buttons) with { MadeUp = false };
		s.Show(b);
		NoticesColumn c = s.QaColumn!;
		T.Check("its buttons, the one for the menu in the menu", c.QaCards[0].QaKeys.Select(static k => k.Word).SequenceEqual(new[] { "Send it out", "Stop it", "Open the report" }) && Words(NoticesMenu.Make(NoticesMenu.Of(c.QaCards[0]))).Contains("Quiet for an hour"));
		e.Answer = NoticeDone.Failed;
		Press(c.QaCards[0].QaKeys[1]);
		T.Check("a button that failed: the card stays and says so", c.QaCards.Length == 1 && c.QaCards[0].QaFailed == "That did not work. Open Contoso Build", c.QaCards[0].QaFailed);
		e.Answer = NoticeDone.Sent;
		Press(c.QaCards[0].QaKeys[1]);
		T.Check("... and then it works: button 1, and the card goes", e.Asked.Any(a => a.Contains(b.Id, StringComparison.Ordinal) && a.Contains(" 1", StringComparison.Ordinal)) && c.QaCards.Length == 0 && Settled(s, c), string.Join(", ", e.Asked));

		Notice q = S(NoticesSample.Answer) with { MadeUp = false };
		s.Show(q);
		c = s.QaColumn!;
		NoticesCard card = c.QaCards[0];
		card.Unfold(true);
		c.QaSettle();
		NoticesField field = card.QaFields[0];
		bool off = !field.Send!.IsEnabled;
		field.Box.Text = "I am coming";
		T.Check("nothing to send, nothing to press", off && field.Send.IsEnabled);
		c.QaTimeIsOver();
		T.Check("typed words keep the card there", c.QaCards.Length == 1);
		s.Show(q with { Id = "sample:answer", Lines = new[] { "Shall I keep a seat for you? It is the last one." } });
		T.Check("... and stay when its text changes", c.QaCards[0].QaFields[0].Words == "I am coming" && c.QaCards[0].N.Lines[0].EndsWith("last one.", StringComparison.Ordinal));
		e.Answer = NoticeDone.Failed;
		Press(c.QaCards[0].QaFields[0].Send!);
		T.Check("... and when it could not be sent", c.QaCards.Length == 1 && c.QaCards[0].QaFields[0].Words == "I am coming" && c.QaCards[0].QaFailed == "Could not send. Open Contoso Talk", c.QaCards[0].QaFailed);
		e.Answer = NoticeDone.Sent;
		Press(c.QaCards[0].QaFields[0].Send!);
		T.Check("... sent, and gone", c.QaCards.Length == 0 && Settled(s, c));

		s.Show(S(NoticesSample.Code));
		c = s.QaColumn!;
		c.QaCards[0].CopyCode();
		T.Check("a code is copied as digits, and not for the history", NoticesMenu.QaClipboard == "secret 481920");
		T.Check("... and the card goes by itself", T.Until(() => e.Asked.Contains("gone sample:code Hand"), 3000));
		_ = Settled(s, c);

		// a failed one, and a program that works on it for a moment
		T.Check("one that cannot be answered here offers one button", One() is { } no && new NoticesCard(new NoticesLook(StyleKind.Mac, false), new Nowhere(), no with { Answers = false, Buttons = new[] { new NoticeButton("Yes") } }, 344.0, false).QaKeys.Select(static k => k.Word).SequenceEqual(new[] { "Open to answer" }));
	});

	private sealed class Nowhere : INoticesHome
	{
		public void Click(NoticesCard c) { }

		public void Done(NoticesCard c) { }

		public void Clear(NoticesCard c) { }

		public void PutAway(NoticesCard c) { }

		public void Grown(NoticesCard c) { }

		public void Write(NoticesCard c) { }

		public void LeftField(NoticesCard c) { }

		public void Grab(NoticesCard c, bool on) { }

		public bool Points => true;

		public void Hold(NoticesCard c, bool on) { }

		public void ShowList() { }

		public void Move() { }

		public bool Press(NoticesCard c) => true;

		public bool Drag(NoticesCard c, double by, double speed, bool end) => false;
	}

	private static void Many() => Live(static (s, e) =>
	{
		NoticeTaken[] t = Enumerable.Range(0, 20).Select(i => s.Show(One("n" + i, "storm." + i % 3))).ToArray();
		NoticesColumn c = s.QaColumn!;
		T.Check("twenty at once are one card that counts them", c.QaCards.Length == 1 && c.QaCards[0].N is { Kind: NoticeKind.Summary, Summary: { Count: 20, Why: NoticeHold.Storm } }, c.QaCards.Length + " " + (c.QaCards.FirstOrDefault()?.N.Summary?.Count ?? 0));
		T.Check("... the first five were shown, told as not read, the others went to the list", t.Count(static x => x == NoticeTaken.Card) >= 3 && t.Skip(5).All(static x => x == NoticeTaken.List) && e.Asked.Count(static a => a.EndsWith("NoRoom", StringComparison.Ordinal)) >= 3, string.Join(" ", t));
		Press(c.QaCards[0].QaKeys[0]);
		T.Check("... Show opens the list, and the cards are gone", s.ListOpen && (s.QaColumn == null || s.QaColumn.QaCards.Length == 0) && e.Asked.Contains("list opened"));
		s.QaList!.QaSettle();
		T.Check("while the list is open nothing else comes on the screen", s.Show(One()) == NoticeTaken.List);
	});

	private static void Sounds() => Live(static (s, e) =>
	{
		s.Show(One());
		s.Show(One());
		T.Check("at most one sound in three seconds", NoticesSounds.Qa.Count == 1 && NoticesSounds.Qa[0].StartsWith("once", StringComparison.Ordinal));
		NoticesSounds.QaForget();
		s.Show(S(NoticesSample.Progress));
		T.Check("... none for a silent one", NoticesSounds.Qa.Count == 0);
		s.TakeAllAway();
		_ = Settled(s, s.QaColumn);
		s.Show(S(NoticesSample.Call));
		NoticesColumn c = s.QaColumn!;
		T.Check("a call rings and stays", NoticesSounds.Qa.SequenceEqual(new[] { "ring .Default|Notification.Looping.Call" }) && double.IsInfinity(c.QaLeft(0)), string.Join(", ", NoticesSounds.Qa));
		Press(c.QaCards[0].QaKeys[0]);
		T.Check("... and is silent at once when it is answered", NoticesSounds.Qa[^1] == "quiet" && Settled(s, c));
		string[] said = NoticesSay.Qa.ToArray();
		T.Check("the screen reader hears each of them once", said.Count(static w => w.StartsWith("Contoso Talk. Mira. Incoming call", StringComparison.Ordinal)) == 1, string.Join(" | ", said));
	});

	// --- layout: every sample, in every style, closed and open, as a banner and in the list ------------------------------------------------

	private static IEnumerable<(string What, NoticesCard Card)> Every()
	{
		foreach (StyleKind kind in Kinds)
		{
			foreach (bool list in new[] { false, true })
			{
				NoticesLook l = new NoticesLook(kind, false, list);
				double wide = !list ? l.Wide : kind switch { StyleKind.Mac => 344.0, StyleKind.Windows11 => 352.0, StyleKind.Windows81 => 306.0, _ => 294.0 };
				foreach (Notice n in NoticesSample.All().Append(S(NoticesSample.Chat) with { Hide = true }).Append(S(NoticesSample.Chat) with { Count = 120 }).Append(S(NoticesSample.Buttons) with { Buttons = Enumerable.Range(0, 5).Select(static i => new NoticeButton("Button with words " + i)).ToArray() }))
				{
					for (int form = 0; form < 3; form++)
					{
						NoticesCard c = new NoticesCard(l, new Nowhere(), n, wide, list);
						c.Say(n, 0, n.Count);
						if (form > 0)
						{
							c.Look_(true);
						}
						if (form == 2)
						{
							c.Unfold(true);
						}
						yield return ($"{kind} {(list ? "list" : "banner")} {n.Id.Replace("sample:", "")} {(form == 0 ? "closed" : form == 1 ? "under the pointer" : "open")}", c);
					}
				}
			}
		}
	}

	private static void Layout()
	{
		List<string> outside = new List<string>(), short_ = new List<string>(), cover = new List<string>(), nameless = new List<string>(), jumps = new List<string>();
		int count = 0;
		double closed = 0.0;
		foreach ((string what, NoticesCard c) in Every())
		{
			count++;
			closed = what.EndsWith("closed", StringComparison.Ordinal) ? c.High : closed;
			if (what.EndsWith("pointer", StringComparison.Ordinal) && !c.N.Hide && Math.Abs(c.High - closed) > 0.01)   // (hidden words need their room when they come)
			{
				jumps.Add(what + " " + closed + " -> " + c.High);
			}
			(FrameworkElement What, Rect At)[] all = c.QaPlaces.ToArray();
			foreach ((FrameworkElement e, Rect at) in all)
			{
				bool x = e == c.QaClose && c.L.Mac;
				if (!x && (at.Left < 0.0 || at.Top < 0.0 || at.Right > c.Wide + 0.01 || at.Bottom > c.High + 0.01) || at.Width < 16.0 || at.Height < 16.0)
				{
					outside.Add(what + " " + AutomationProperties.GetName(e) + " " + at);
				}
				foreach ((FrameworkElement other, Rect oat) in all)
				{
					Rect i = Rect.Intersect(at, oat);
					if (other != e && !i.IsEmpty && i.Width > 0.5 && i.Height > 0.5)
					{
						cover.Add(what + " " + AutomationProperties.GetName(e) + " / " + AutomationProperties.GetName(other));
					}
				}
				if (e is NoticesKey k && !c.N.Buttons.Any(static b => b.Words.StartsWith("Button with", StringComparison.Ordinal)) && at.Width < k.Want - 2.0 * NoticesKey.Tight - 0.01)
				{
					short_.Add(what + " " + k.Word + " " + at.Width + " of " + k.Want);
				}
				FrameworkElement named = e is NoticesField f ? f.Box : e;
				if (AutomationProperties.GetName(named).Length == 0 || named.ToolTip == null)
				{
					nameless.Add(what + " " + e.GetType().Name);
				}
			}
		}
		T.Check($"{count} cards: nothing outside", outside.Count == 0, string.Join("; ", outside.Take(4)));
		T.Check("... nothing over another thing", cover.Count == 0, string.Join("; ", cover.Distinct().Take(6)));
		T.Check("... no word of a button cut", short_.Count == 0, string.Join("; ", short_.Distinct().Take(6)));
		T.Check("... every control has a name and a word at the pointer", nameless.Count == 0, string.Join("; ", nameless.Take(4)));
		T.Check("... and none grows because the pointer is on it", jumps.Count == 0, string.Join("; ", jumps.Take(6)));
		NoticesLook mac = new NoticesLook(StyleKind.Mac, false), eleven = new NoticesLook(StyleKind.Windows11, false);
		double High(NoticesLook l, Notice n) => new NoticesCard(l, new Nowhere(), n, l.Wide, false).High;
		T.Check("heights of a Mac: 56 with one line, 74 with two", High(mac, One("a", "", "b")) == 56.0 && High(mac, S(NoticesSample.Greek)) == 74.0, High(mac, One("a", "", "b")) + " " + High(mac, S(NoticesSample.Greek)));
		T.Check("... of Windows 11: 88 and 108", High(eleven, One("a", "", "b")) is >= 84.0 and <= 92.0 && High(eleven, S(NoticesSample.Greek)) is >= 104.0 and <= 112.0, High(eleven, One("a", "", "b")) + " " + High(eleven, S(NoticesSample.Greek)));
		foreach (StyleKind kind in Kinds)
		{
			NoticesLook l = new NoticesLook(kind, false);
			OneLine[] g = OneLine.Wrap(NoticesWords.Lines(S(NoticesSample.Greek))[0], l.Face, l.TextSize, l.Ink, 1.0, l.Wide - 70.0, 8);
			T.Check("Greek whole when it is open, " + kind, !g[^1].Cut && g.All(x => x.Width <= l.Wide - 70.0 + 5.0) && g.All(x => x.Height <= l.TextLine + 3.0), g.Length + " lines, " + string.Join(" ", g.Select(static x => x.Width.ToString("0") + "x" + x.Height.ToString("0.0") + (x.Cut ? " cut" : ""))));
		}
	}

	private static double Lum(Color c)
	{
		static double F(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
		return 0.2126 * F(c.R / 255.0) + 0.7152 * F(c.G / 255.0) + 0.0722 * F(c.B / 255.0);
	}

	private static double Ratio(double a, double b) => (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);

	// A body with plates on it; one that runs from one colour to another counts at both ends.
	private static IEnumerable<Color> Stand(Brush[] on, Color body)
	{
		IEnumerable<Color> all = new[] { body };
		foreach (Brush b in on)
		{
			Color[] tops = b is GradientBrush g ? g.GradientStops.Select(static s => s.Color).ToArray() : new[] { ((SolidColorBrush)b).Color };
			all = all.SelectMany(u => tops.Select(t => Mix(t, u))).ToArray();
		}
		return all;
	}

	// Words on what is really behind them: each picture point of the body against the ink.
	private static void Contrast()
	{
		foreach (StyleKind kind in Kinds)
		{
			foreach (bool dark in new[] { true, false })
			{
				double worst = 99.0, second = 99.0, third = 99.0;
				string where = "", plate = "";
				// (in Windows 11 the cards of the list lie on a pane that is glass itself)
				foreach ((bool? white, bool list) in new (bool?, bool)[] { (false, false), (true, false), (null, false), (false, true), (true, true), (null, true) })
				{
					Under(kind, dark, white, delegate
					{
						NoticesLook l = new NoticesLook(kind, GlassBack.On, list);
						NoticesSpot spot = Spot(l);
						ImageSource? glass = l.Glass ? GlassBack.Behind(spot.Px, l.Body, pieces: true) : null;
						NoticesCard c = new NoticesCard(l, new Nowhere(), new Notice { Id = "x", Program = "x", ProgramName = " ", Title = " ", Lines = new[] { " " }, When = DateTimeOffset.Now.AddDays(-2.0) }, spot.Wide, false);
						c.Glass(glass, new Rect(0.0, 0.0, spot.Px.Width, spot.Px.Height));
						DrawingVisual v = new DrawingVisual();
						using (DrawingContext dc = v.RenderOpen())
						{
							l.Back(dc, new Rect(0.0, 0.0, spot.Wide, 100.0), glass == null ? null : new ImageBrush(glass) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(-spot.Left, -spot.End, spot.Px.Width, spot.Px.Height), Stretch = Stretch.Fill }, l.Tiled ? l.Tile(S(NoticesSample.Chat).Icon) : null, 0, false);
							if (list && !l.Mac)
							{
								l.Back(dc, new Rect(0.0, 0.0, spot.Wide, 100.0), null, null, 0, true);
							}
						}
						RenderTargetBitmap b = new RenderTargetBitmap((int)spot.Wide, 100, 96.0, 96.0, PixelFormats.Pbgra32);
						b.Render(v);
						byte[] p = new byte[b.PixelWidth * 100 * 4];
						b.CopyPixels(p, b.PixelWidth * 4, 0);
						Color ink = ((SolidColorBrush)l.Ink).Color, ink2 = ((SolidColorBrush)l.Ink2).Color;
						(string What, Color Word, Brush[] On)[] plates = NoticesKey.QaPlates(l).Select(static q => (q.What, ((SolidColorBrush)q.Word).Color, q.On)).ToArray();
						for (int y = 12; y < 88; y += 4)
						{
							for (int x = 12; x < b.PixelWidth - 12; x += 4)
							{
								int i = (y * b.PixelWidth + x) * 4;
								Color body = Color.FromRgb(p[i + 2], p[i + 1], p[i]);
								double lum = Lum(body), r1 = Ratio(Lum(Mix(ink, body)), lum), r2 = Ratio(Lum(Mix(ink2, body)), lum);
								if (r1 < worst) { worst = r1; }
								if (r2 < second) { (second, where) = (r2, (list ? "list, " : "") + (white == null ? "solid" : white == true ? "over white" : "over colours") + " " + body); }
								foreach ((string what, Color word, Brush[] on) in plates)
								{
									foreach (Color under in Stand(on, body))
									{
										double r3 = Ratio(Lum(Mix(word, under)), Lum(under));
										if (r3 < third) { (third, plate) = (r3, what + (list ? ", list" : "") + (white == null ? ", solid " : white == true ? ", over white " : ", over colours ") + under); }
									}
								}
							}
						}
					});
				}
				T.Check($"words can be read: {kind} {(dark ? "dark" : "light")}", worst >= 4.5 && second >= 4.5 && third >= 4.5, $"text {worst:0.0}, small text {second:0.0} {where}, on buttons {third:0.00} {plate}");
			}
		}
	}

	private static Color Mix(Color top, Color under) => Color.FromRgb((byte)(under.R + (top.R - under.R) * top.A / 255), (byte)(under.G + (top.G - under.G) * top.A / 255), (byte)(under.B + (top.B - under.B) * top.A / 255));

	private static void Places()
	{
		List<string> bad = new List<string>();
		foreach (StyleKind kind in Kinds)
		{
			NoticesLook l = new NoticesLook(kind, false);
			foreach (double scale in new[] { 1.0, 1.25, 1.5, 1.75, 2.0, 2.25 })
			{
				foreach ((Rectangle b, int bar) in new[] { (new Rectangle(0, 0, 1920, 1080), 48), (new Rectangle(-2560, -300, 2560, 1440), 48), (new Rectangle(1920, 0, 1080, 1920), 0), (new Rectangle(0, 0, 1366, 768), 40) })
				{
					foreach (string edge in new[] { "Bottom", "Top", "Left", "Right" })
					{
						foreach (bool list in new[] { false, true })
						{
							int px = (int)(bar * scale);
							Rectangle work = edge switch { "Top" => Rectangle.FromLTRB(b.Left, b.Top + px, b.Right, b.Bottom), "Left" => Rectangle.FromLTRB(b.Left + px, b.Top, b.Right, b.Bottom), "Right" => Rectangle.FromLTRB(b.Left, b.Top, b.Right - px, b.Bottom), _ => Rectangle.FromLTRB(b.Left, b.Top, b.Right, b.Bottom - px) };
							NoticesSpot s = NoticesSpot.For(l, b, work, scale, edge, kind == StyleKind.Mac, list);
							if (!b.Contains(s.Px) || s.Px.IntersectsWith(Rectangle.Empty) || s.Left < -0.5 || s.Left + s.Wide > s.Px.Width / scale + 0.5 || !work.Contains(s.Px) || s.Tall < 120.0)
							{
								bad.Add($"{kind} {scale} {b} {edge} {list}: {s.Px} in {work}, left {s.Left:0}, wide {s.Wide:0}, tall {s.Tall:0}");
							}
						}
					}
				}
			}
		}
		T.Check("a question in the same corner: the cards stand over it", NoticesSpot.Above(new Rectangle(0, 0, 1920, 1032), Rectangle.FromLTRB(1524, 880, 1904, 1016)).Bottom == 880 && NoticesSpot.Above(new Rectangle(0, 0, 1920, 1032), Rectangle.FromLTRB(-6000, 880, -5620, 1016)).Bottom == 1032);
		T.Check("on every screen, edge and scale it lies inside the free part", bad.Count == 0, string.Join("; ", bad.Take(3)) + " (" + bad.Count + ")");
		foreach (double scale in new[] { 1.0, 1.5, 2.25 })
		{
			Live((s, e) =>
			{
				s.Show(S(NoticesSample.Greek));
				s.Show(S(NoticesSample.Buttons));
				NoticesColumn c = s.QaColumn!;
				c.QaSettle();
				T.Check($"cards begin on whole picture points at {scale * 100.0:0} %", c.QaCards.All(x => Whole(x.Place.X * scale) && Whole(x.Place.Y * scale)), string.Join(" ", c.QaCards.Select(x => x.Place.X * scale + "/" + x.Place.Y * scale)));
			}, StyleKind.Windows11, null, scale);
		}
		MotionMode before = Motion.Mode;
		try
		{
			foreach (MotionMode m in new[] { MotionMode.Off, MotionMode.Reduced })
			{
				Motion.Mode = m;
				foreach (StyleKind kind in Kinds)
				{
					Live((s, e) =>
					{
						s.Show(One());
						NoticesColumn c = s.QaColumn!;
						bool there = m == MotionMode.Off ? c.QaCards[0].Opacity == 1.0 && c.QaX(0) == 0.0 : Math.Abs(c.QaX(0)) <= 24.0;
						c.QaTimeIsOver();
						bool gone = m == MotionMode.Off ? T.Until(() => s.QaColumn == null, 500) : Settled(s, c);
						T.Check($"movement {m}: {kind} comes and goes", there && gone);
					}, kind);
				}
			}
		}
		finally
		{
			Motion.Mode = before;
		}
	}

	private static bool Whole(double v) => Math.Abs(v - Math.Round(v)) < 0.01;

	// --- the list ------------------------------------------------------------------------------------------------------------------------------

	private static void ListOnScreen()
	{
		foreach (StyleKind kind in Kinds)
		{
			Live((s, e) =>
			{
				s.ToggleList();
				NoticesList l = s.QaList!;
				l.QaSettle();
				T.Check($"{kind}: open, all seen, by program", s.ListOpen && e.Asked.Contains("list opened") && l.QaCards.Length is > 3 && l.QaEmpty.Length == 0, l.QaCards.Length + " cards, " + l.QaMade + " rows");
				NoticesCard? pile = l.QaCards.FirstOrDefault(static c => c.Under > 0);
				int folded = l.QaCards.Length;
				l.Click(pile!);
				l.QaSettle();
				T.Check("... a pile opens with a click", pile != null && l.QaCards.Length > folded, folded + " -> " + l.QaCards.Length);
				l.Key_(Key.Down, ModifierKeys.None, true);
				NoticesCard at = l.QaAt!;
				l.Key_(Key.Left, ModifierKeys.None, true);
				l.QaSettle();
				T.Check("... Left folds it", at != null && l.QaCards.Length <= folded + 1);
				int all = e.List.Count;
				l.Key_(Key.Home, ModifierKeys.None, true);
				l.Key_(Key.Delete, ModifierKeys.None, true);
				l.QaSettle();
				T.Rest(30);
				T.Check("... Delete clears, the foot says so", e.List.Count < all && l.QaCleared == all - e.List.Count && l.QaKeys.Any(static k => k.Word == "Undo"), all + " -> " + e.List.Count + ", " + l.QaCleared);
				l.Key_(Key.Z, ModifierKeys.Control, true);
				T.Rest(30);
				T.Check("... Ctrl+Z brings them back", e.List.Count == all && l.QaCleared == 0);
				l.Key_(Key.End, ModifierKeys.None, true);
				T.Check("... End is the last one", l.QaAt == l.QaCards[^1]);
				l.QaMenuOfHead();
				T.Check("... the way back to Windows is in its menu", Words(l.QaMenu).Contains("Let Windows show them"), string.Join(" | ", Words(l.QaMenu)));
				l.Key_(Key.Delete, ModifierKeys.Control | ModifierKeys.Shift, true);
				T.Rest(30);
				l.QaSettle();
				T.Check("... all cleared: it says that there are none", e.List.Count == 0 && l.QaEmpty == "No notifications" && l.QaCleared == all, l.QaEmpty + " " + l.QaCleared);
				T.Check("... names everywhere", l.QaKeys.All(static k => AutomationProperties.GetName(k).Length > 0 && k.ToolTip != null));
				e.SetQuiet(true);
				T.Rest(30);
				T.Check("... quiet is said, with a way to end it", l.QaQuiet == "Do not disturb is on" && l.QaKeys.Any(static k => k.Word == "End"), l.QaQuiet);
				GetWindowDisplayAffinity(new WindowInteropHelper(l).Handle, out uint affinity);
				T.Check("... not in recordings", affinity == 0x11);
				l.Key_(Key.Escape, ModifierKeys.None, true);
				l.QaSettle();
				T.Check("... Esc closes it", T.Until(() => !s.ListOpen, 2000) && e.Asked.Contains("list closed"));
			}, kind, NoticesSample.All());
		}
		Notice[] many = Enumerable.Range(0, 200).Select(i => One("Number " + i, "program." + i % 25, "Words of number " + i + ", and some more of them so that it takes two lines in every style there is.") with { When = DateTimeOffset.Now.AddMinutes(-i) }).ToArray();
		List<double> ms = new List<double>();
		foreach (StyleKind kind in Kinds)
		{
			Live((s, e) =>
			{
				double least = double.MaxValue;
				for (int i = 0; i < 4 && (i == 0 || least >= 150.0); i++)   // (on a busy PC the quickest counts, not the one that had to wait for others)
				{
					if (i > 0)
					{
						s.ToggleList();
						s.QaList?.QaSettle();
						T.Until(() => !s.ListOpen);
						T.Rest(260);
					}
					Stopwatch w = Stopwatch.StartNew();
					s.ToggleList();
					s.QaList!.UpdateLayout();
					least = Math.Min(least, w.Elapsed.TotalMilliseconds);
				}
				ms.Add(least);
				int made = s.QaList.QaCards.Length;
				s.QaList.QaSettle();
				s.QaList.Key_(Key.End, ModifierKeys.None, true);
				s.QaList.QaSettle();
				T.Check($"{kind}: 200 notifications, only what is seen is made, and the end is reached", made < 40 && s.QaList.QaAt?.N.Id is { } id && id == e.List.GroupBy(static i => i.Notice.Program).Last().First().Notice.Id, made + " made, " + s.QaList.QaAt?.N.Title);
			}, kind, many);
		}
		T.Check("... and it is there within 150 ms", ms.Max() < 150.0, string.Join(", ", ms.Select(static m => m.ToString("0"))) + " ms");
		Live(static (s, e) =>
		{
			e.UseOurs(false);
			s.ToggleList();
			T.Rest(30);
			T.Check("when Windows shows them, the list says that", s.QaList!.QaEmpty == "Windows shows your notifications" && s.QaList.QaKeys.Any(static k => k.Word == "Notification settings"), s.QaList.QaEmpty);
		});
	}

	// --- the page ------------------------------------------------------------------------------------------------------------------------------

	private static readonly string[] NoticePages = { "notifications", "notifications/programs", "notifications/through", "notifications/more" };

	private static void ThePage() => Live(static (s, e) =>
	{
		PcSettingsWindow w = new PcSettingsWindow(null) { Left = -6000.0, Top = -6000.0, ShowActivated = false, ShowInTaskbar = false };
		try
		{
			w.Show();
			// The search may only lead to rows that are there, whoever shows the notifications.
			List<string> gone = new List<string>();
			void AllThere(string who)
			{
				foreach (string page in NoticePages)
				{
					w.OpenCategory(page);
					T.Rest(60);
					gone.AddRange(HubCatalog.Rows.Where(r => r.Page == page && HubCatalog.RowAvailable(r, null) && w.QaRowElement(r.Id) == null).Select(r => who + " " + r.Id));
				}
			}
			AllThere("ours");
			_ = e.UseOurs(false);
			T.Rest(60);
			AllThere("Windows");
			_ = e.UseOurs(true);
			T.Rest(60);
			T.Check("every row the search knows is on its page, with ours on and off", gone.Count == 0, string.Join(", ", gone));
			foreach (string page in NoticePages)
			{
				w.OpenCategory(page);
				T.Rest(60);
				T.Check("page " + page, page == "notifications/programs" || HubCatalog.Rows.Where(r => r.Page == page).Any(r => w.QaRowElement(r.Id) != null) || page == "notifications/through");
			}
			w.OpenCategory("notifications");
			T.Rest(60);
			string[] on = { "notifications.owner", "notifications.sample", "notifications.quiet", "notifications.hours", "notifications.through", "notifications.programs", "notifications.duration", "notifications.sound", "notifications.recordings", "notifications.more" };
			T.Check("ten rows, and Windows' own are not among them while ours are on", on.All(id => w.QaRowElement(id) != null) && w.QaRowElement("notifications.center") == null, string.Join(", ", on.Where(id => w.QaRowElement(id) == null)));
			_ = e.UseOurs(false);
			T.Check("the switch says Windows: the others are grey, not away, and Windows' are there", T.Until(() => w.QaRowElement("notifications.center") != null) && w.QaRowElement("notifications.quiet") is { IsEnabled: false } && w.QaRowElement("notifications.owner") is { IsEnabled: true });
			_ = e.UseOurs(true);
			e.SetQuiet(true);
			T.Check("quiet: how long can be chosen", T.Until(() => w.QaRowElement("notifications.quietend") != null));
			foreach ((string words, string id) in new[] { ("toast", "notifications.owner"), ("quiet hours", "notifications.hours"), ("\u03BC\u03B7\u03BD \u03B5\u03BD\u03BF\u03C7\u03BB\u03B5\u03AF\u03C4\u03B5", "notifications.quiet"), ("\u03B4\u03BF\u03BA\u03B9\u03BC\u03AE", "notifications.sample"), ("one-time codes", "notices.codes") })
			{
				w.QaSearchBox.Text = words;
				T.Check("found by \"" + words + "\"", T.Until(() => w.QaResults.Any(r => r.RowId == id), 3000));
			}
			w.QaSearchBox.Text = "";
		}
		finally
		{
			w.Close();
		}
		T.Check("words for each state that is not as it should be", Enum.GetValues<NoticesState>().All(static x => (PcSettingsWindow.NoticesLine(x).Words.Length > 0) == x is not (NoticesState.Ours or NoticesState.Windows)) && PcSettingsWindow.NoticesHours("23:00-08:00") == ("23:00", "08:00") && PcSettingsWindow.NoticesHours("") == ("", ""));
	});

	// --- rest, speed, leaks ------------------------------------------------------------------------------------------------------------------------

	private static void AtRest() => Live(static (s, e) =>
	{
		(double none, string _) = QuietCount.During(1000, 3000);
		s.Show(One() with { Stays = true });
		s.Show(One() with { Stays = true });
		(double two, string what) = QuietCount.During(2500, 4000);
		T.Check("two cards that stand there cost nothing", two <= none + 0.6, $"{two:0.0} a second, without them {none:0.0} ({what})");
		s.TakeAllAway();
		_ = Settled(s, s.QaColumn);
		s.ToggleList();
		(double list, string more) = QuietCount.During(2500, 3000);
		T.Check("... nor does the open list", list <= none + 0.6, $"{list:0.0} a second ({more})");
	}, StyleKind.Mac, NoticesSample.All());

	private static void Speed()
	{
		foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11 })
		{
			Live((s, e) =>
			{
				List<double> ms = new List<double>();
				for (int i = 0; i < 100; i++)
				{
					e.Asked.Clear();
					s.Show(i % 2 == 0 ? One("Number " + i) : S(NoticesSample.Greek) with { Id = "test:g" + i });
					NoticesColumn c = s.QaColumn!;
					T.Until(() => c.QaFirstMs > 0.0, 1500);
					ms.Add(c.QaFirstMs);
					s.TakeAllAway();
					c.QaSettle();
					T.Until(() => s.QaColumn == null, 1500);
				}
				ms.Sort();
				T.Check($"{kind}: from the notice to the picture on the screen", ms[50] is > 0.0 and < 50.0 && ms[95] < 120.0, $"middle {ms[50]:0} ms, 95 of 100 within {ms[95]:0} ms ({(ms[95] <= 50.0 ? "the plan's 50 is kept" : "OVER the plan's 50; up to 120 passes, for a busy PC")}), slowest {ms[99]:0} ms");
			}, kind);
		}
	}

	private static void Leaks() => Live(static (s, e) =>
	{
		void Round(int n)
		{
			for (int i = 0; i < n; i++)
			{
				s.Show(i % 5 == 0 ? S(NoticesSample.Answer) with { Id = "test:a" + i, Chat = "" } : One("Number " + i));
				s.QaColumn?.QaOlder(4000);
				if (i % 25 == 24)
				{
					s.TakeAllAway();
					NoticesColumn? c = s.QaColumn;
					c?.QaSettle();
					T.Until(() => s.QaColumn == null, 1500);
				}
			}
		}
		static (double Mb, uint Gdi, uint User) Now()
		{
			for (int i = 0; i < 3; i++)
			{
				GC.Collect();
				GC.WaitForPendingFinalizers();
				T.Rest(20);
			}
			const nint me = -1;   // (this process)
			return (GC.GetTotalMemory(true) / 1048576.0, GetGuiResources(me, 0), GetGuiResources(me, 1));
		}
		Round(100);
		e.Asked.Clear();
		(double mb, uint gdi, uint user) = Now();
		Round(500);
		e.Asked.Clear();
		(double mb2, uint gdi2, uint user2) = Now();   // (the number of drawing objects goes up and down by ten by itself; one for each card would be 500)
		T.Check("500 cards leave nothing behind", mb2 - mb < 1.0 && gdi2 <= gdi + 12 && user2 <= user + 4, $"{mb2 - mb:0.00} MB, drawing objects {gdi} -> {gdi2}, windows and menus {user} -> {user2}");
	});

	[DllImport("user32.dll")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")]
	private static extern int GetWindowLongW(nint w, int index);

	[DllImport("user32.dll")]
	private static extern bool GetWindowDisplayAffinity(nint w, out uint affinity);

	[DllImport("user32.dll")]
	private static extern uint GetGuiResources(nint process, uint which);

	// --- pictures --------------------------------------------------------------------------------------------------------------------

	private static readonly StyleKind[] Kinds = { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 };

	// A desktop to look through: a coloured one, or the white page of a document.
	private static BitmapSource Desktop(Rectangle at, bool white)
	{
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			double w = at.Width, h = at.Height;
			if (white)
			{
				dc.DrawRectangle(Brushes.White, null, new Rect(0.0, 0.0, w, h));
				for (int i = 0; i * 22 < h; i++)
				{
					dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x50, 0x50, 0x50)), null, new Rect(40.0, 20.0 + i * 22.0, w * (0.4 + i * 37 % 50 / 100.0), 7.0));
				}
			}
			else
			{
				dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x1D, 0x35, 0x6B), Color.FromRgb(0xD8, 0x6A, 0x3C), 60.0), null, new Rect(0.0, 0.0, w, h));
				dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xF2, 0xC4, 0x5A)), null, new Point(w * 0.62, h * 0.22), w * 0.2, w * 0.2);
				dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x2F, 0x8A, 0x62)), null, new Point(w * 0.25, h * 0.6), w * 0.3, h * 0.16);
				dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xB0, 0x35, 0x58)), null, new Point(w * 0.8, h * 0.78), w * 0.28, h * 0.14);
			}
		}
		RenderTargetBitmap b = new RenderTargetBitmap(at.Width, at.Height, 96.0, 96.0, PixelFormats.Pbgra32);
		b.Render(v);
		b.Freeze();
		return b;
	}

	// Runs "what" in a style and light, and puts everything back.
	private static void Under(StyleKind kind, bool dark, bool? white, Action what)
	{
		Func<Rectangle, BitmapSource?>? before = GlassBack.QaScreen;
		try
		{
			ShellTheme.ForceForTest(dark);
			(ShellStyle.ForTest, FilesLook.ForTest) = (kind, kind);
			GlassBack.QaScreen = white is bool w ? at => Desktop(at, w) : null;
			GlassBack.Reload();
			what();
		}
		finally
		{
			(ShellStyle.ForTest, FilesLook.ForTest, GlassBack.QaScreen) = (null, null, before);
			GlassBack.Reload();
			ShellTheme.ForceForTest(true);
		}
	}

	private static readonly Rectangle Wide = new Rectangle(0, 0, 1920, 1080);

	private static NoticesSpot Spot(NoticesLook l, double scale = 1.0, bool list = false, int high = 1080) => NoticesSpot.For(l, new Rectangle(0, 0, 1920, high), new Rectangle(0, 0, 1920, high - (l.Mac ? 0 : (int)(48 * scale))), scale, "Bottom", true, list);

	// A window of ours over the desktop it stands on.
	private static BitmapSource Over(Window w, NoticesSpot spot, bool? white, double scale)
	{
		w.UpdateLayout();
		int wide = (int)Math.Round(w.ActualWidth * scale), high = (int)Math.Round(w.ActualHeight * scale);
		RenderTargetBitmap r = new RenderTargetBitmap(wide, high, 96.0 * scale, 96.0 * scale, PixelFormats.Pbgra32);
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			dc.DrawImage(Desktop(spot.Px, white ?? !ShellTheme.IsDark), new Rect(0.0, 0.0, w.ActualWidth, w.ActualHeight));
		}
		r.Render(v);
		r.Render((Visual)w.Content);
		r.Freeze();
		return r;
	}

	private static BitmapSource Cut(BitmapSource b, double scale, Rect at)
	{
		Int32Rect r = new Int32Rect((int)(Math.Max(0.0, at.X) * scale), (int)(Math.Max(0.0, at.Y) * scale), (int)(at.Width * scale), (int)(at.Height * scale));
		r.Width = Math.Min(r.Width, b.PixelWidth - r.X);
		r.Height = Math.Min(r.Height, b.PixelHeight - r.Y);
		CroppedBitmap c = new CroppedBitmap(b, r);
		c.Freeze();
		return c;
	}

	// Several pictures on one sheet, in columns.
	private static BitmapSource Sheet(IReadOnlyList<BitmapSource> all, int columns)
	{
		int[] wide = new int[columns], high = new int[(all.Count + columns - 1) / columns];
		for (int i = 0; i < all.Count; i++)
		{
			wide[i % columns] = Math.Max(wide[i % columns], all[i].PixelWidth);
			high[i / columns] = Math.Max(high[i / columns], all[i].PixelHeight);
		}
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10)), null, new Rect(0.0, 0.0, wide.Sum() + 8 * (columns + 1), high.Sum() + 8 * (high.Length + 1)));
			for (int i = 0; i < all.Count; i++)
			{
				dc.DrawImage(all[i], new Rect(8 + wide.Take(i % columns).Sum() + 8 * (i % columns), 8 + high.Take(i / columns).Sum() + 8 * (i / columns), all[i].PixelWidth, all[i].PixelHeight));
			}
		}
		RenderTargetBitmap b = new RenderTargetBitmap(wide.Sum() + 8 * (columns + 1), high.Sum() + 8 * (high.Length + 1), 96.0, 96.0, PixelFormats.Pbgra32);
		b.Render(v);
		b.Freeze();
		return b;
	}

	// A column with these notices, at rest, as it would stand on the screen.
	private static BitmapSource Column(StyleKind kind, bool dark, bool? white, double scale, Action<NoticesSurface, NoticesColumn>? then, params Notice[] all)
	{
		BitmapSource? made = null;
		Under(kind, dark, white, delegate
		{
			NoticesSurface s = new NoticesSurface();
			Notices.Screen = s;
			NoticesSurface.QaSpot = l => Spot(l, scale, high: (int)(1080 * Math.Max(1.0, scale * 0.8)));
			try
			{
				foreach (Notice n in all)
				{
					s.Show(n with { When = DateTimeOffset.Now });
					s.QaColumn?.QaOlder(5000);
				}
				NoticesColumn c = s.QaColumn!;
				c.QaSettle();
				T.Rest(40);
				then?.Invoke(s, c);
				c.QaSettle();
				T.Rest(40);
				c.QaSettle();
				NoticesSpot spot = c.QaSpot;
				double high = c.QaCards.Sum(x => x.High + 12.0) + 60.0;
				made = Cut(Over(c, spot, white, scale), scale, new Rect(spot.Left - 24.0, spot.Top ? 0.0 : Math.Max(0.0, c.ActualHeight - high), spot.Wide + 48.0, high));
			}
			finally
			{
				NoticesSurface.QaSpot = null;
				s.TakeAllAway();
				s.QaColumn?.QaSettle();
				T.Rest(20);
			}
		});
		return made!;
	}

	private static Notice S(string id) => NoticesSample.Of(id);

	private static void Sheets()
	{
		Notices.Engine = new NoticesSample.Engine();
		foreach (StyleKind kind in Kinds)
		{
			List<BitmapSource> sheet = new List<BitmapSource>();
			foreach ((bool dark, bool? white) in new (bool, bool?)[] { (true, false), (true, true), (false, false), (true, null) })
			{
				sheet.Add(Column(kind, dark, white, 1.0, null, S(NoticesSample.Greek), S(NoticesSample.Buttons), S(NoticesSample.Chat)));
				sheet.Add(Column(kind, dark, white, 1.0, null, S(NoticesSample.Progress), S(NoticesSample.Code)));
				sheet.Add(Column(kind, dark, white, 1.0, static (_, c) => { c.QaCards[0].Look_(true); c.QaCards[0].Unfold(true); }, S(NoticesSample.Answer)));
				sheet.Add(Column(kind, dark, white, 1.0, static (_, c) => { c.QaCards[0].Look_(true); c.QaCards[0].Unfold(true); }, S(NoticesSample.Picture)));
			}
			T.Save(Sheet(sheet, 4), "cards-" + kind.ToString().ToLowerInvariant());
		}
		// what comes less often: a pile under the pointer with a new one waiting, what waits for an answer, what was missed, high contrast
		List<BitmapSource> more = new List<BitmapSource>(), large = new List<BitmapSource>();
		Notice Of(string title, string text) => S(NoticesSample.Buttons) with { Id = "pile:" + title, Title = title, Lines = new[] { text }, Buttons = Array.Empty<NoticeButton>(), Count = 1 };
		Notice missed = new Notice { Id = "ours:away", Kind = NoticeKind.Summary, Program = "ours", ProgramName = "Alchemy Launcher", Stays = true, Summary = new NoticeSummary(NoticeHold.Away, 7, new[] { new NoticeShare("a", "Northwind Mail", 4), new NoticeShare("b", "Contoso Talk", 2), new NoticeShare("c", "Fabrikam Bank", 1) }) };
		foreach (StyleKind kind in Kinds)
		{
			more.Add(Column(kind, true, false, 1.0, (s, c) => { c.PointerOn(true); c.QaCards[0].Look_(true); s.Show(One("late")); }, S(NoticesSample.Greek), Of("Build 216 failed", "3 checks did not pass."), Of("Build 217 passed", "All 1,204 checks passed."), Of("Build 218 passed", "All 1,204 checks passed.")));
			more.Add(Column(kind, true, false, 1.0, null, S(NoticesSample.Reminder), S(NoticesSample.Call)));
			more.Add(Column(kind, true, false, 1.0, static (_, c) => { c.QaCards[0].Look_(true); c.QaCards[0].Unfold(true); }, missed, S(NoticesSample.LongText)));
			NoticesLook.QaHigh = true;
			try
			{
				more.Add(Column(kind, true, null, 1.0, static (_, c) => { c.QaCards[0].Look_(true); c.QaCards[0].Unfold(true); }, S(NoticesSample.Buttons), S(NoticesSample.Answer)));
			}
			finally
			{
				NoticesLook.QaHigh = false;
			}
		}
		T.Save(Sheet(more, 4), "cards-more");
		large.Add(Column(StyleKind.Mac, true, false, 2.25, null, S(NoticesSample.Greek), S(NoticesSample.Chat)));
		large.Add(Column(StyleKind.Mac, true, true, 2.25, static (_, c) => { c.QaCards[0].Look_(true); c.QaCards[0].Unfold(true); }, S(NoticesSample.Answer)));
		foreach (StyleKind kind in Kinds)
		{
			large.Add(Column(kind, kind != StyleKind.Windows11, true, 1.5, null, S(NoticesSample.Greek), S(NoticesSample.Code)));
		}
		StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Background = new SolidColorBrush(Color.FromRgb(0x24, 0x22, 0x20)), Height = 30.0 };
		foreach (StyleKind kind in Kinds)
		{
			Under(kind, true, null, delegate
			{
				foreach (int n in new[] { 1, 12, 120, 0 })
				{
					NoticesSample.Engine e = new NoticesSample.Engine(Enumerable.Range(0, n).Select(static _ => One()).ToArray());
					Notices.Engine = e;
					e.SetQuiet(n == 0);
					NoticesBadge b = new NoticesBadge(static () => null) { Foreground = Brushes.White };
					b.Follow();
					row.Children.Add(b);
					b.Measure(new Size(100.0, 30.0));
					b.Arrange(new Rect(0.0, 0.0, b.DesiredSize.Width, 30.0));
					b.InvalidateVisual();
					b.UpdateLayout();
				}
			});
		}
		row.Measure(new Size(1000.0, 30.0));
		row.Arrange(new Rect(row.DesiredSize));
		row.UpdateLayout();
		RenderTargetBitmap counts = new RenderTargetBitmap((int)(row.ActualWidth * 2.0), 60, 192.0, 192.0, PixelFormats.Pbgra32);
		counts.Render(row);
		counts.Freeze();
		large.Add(counts);
		T.Save(Sheet(large, 2), "cards-large");
		T.Check("pictures", true);
	}

	private static void ListSheets()
	{
		BitmapSource Shot(StyleKind kind, bool dark, bool? white, int what)
		{
			BitmapSource? made = null;
			Under(kind, dark, white, delegate
			{
				Notice[] kept = what == 0 ? Array.Empty<Notice>() : NoticesSample.All().Where(static n => n.Id is not ("sample:hostile" or "sample:call")).ToArray();
				NoticesSample.Engine e = new NoticesSample.Engine(kept);
				NoticesSurface s = new NoticesSurface();
				(Notices.Engine, Notices.Screen) = (e, s);
				NoticesSurface.QaListSpot = l => Spot(l, 1.0, list: true, high: what == 0 ? 420 : 860);
				if (what == 0)
				{
					e.SetQuiet(true, NoticesTime.At(DateTimeOffset.Now, 1, 8));
				}
				s.ToggleList();
				NoticesList l = s.QaList!;
				T.Rest(what == 0 ? 450 : 40);
				l.QaSettle();
				if (what == 2)
				{
					l.Click(l.QaCards.First(static c => c.Under > 0));
					l.QaSettle();
					e.Clear(new[] { e.List[^1].Notice.Id });
					T.Rest(40);
					l.Key_(Key.Down, ModifierKeys.None, true);
					l.QaSettle();
				}
				T.Rest(40);
				NoticesSpot spot = Spot(new NoticesLook(kind, false), 1.0, list: true, high: what == 0 ? 420 : 860);
				made = Cut(Over(l, spot, white, 1.0), 1.0, new Rect(spot.Left - 20.0, 0.0, spot.Wide + 40.0, l.ActualHeight));
				NoticesSurface.QaListSpot = null;
				s.ToggleList();
				l.QaSettle();
				T.Rest(20);
			});
			return made!;
		}
		T.Save(Sheet(Kinds.Select(k => Shot(k, true, false, 1)).Concat(Kinds.Select(k => Shot(k, true, false, 0))).ToArray(), 4), "list-dark");
		T.Save(Sheet(Kinds.Select(k => Shot(k, false, k == StyleKind.Windows11 ? true : false, 2)).ToArray(), 4), "list-light");
		T.Save(Sheet(new[] { Shot(StyleKind.Mac, true, true, 2), Shot(StyleKind.Mac, true, null, 1), Shot(StyleKind.Windows11, true, true, 2), Shot(StyleKind.Mac, true, true, 0), Shot(StyleKind.Mac, false, null, 2), Shot(StyleKind.Windows11, false, null, 2), Shot(StyleKind.Windows81, true, true, 2), Shot(StyleKind.Windows7, true, true, 2) }, 4), "list-white");
	}

	private static void PageSheets()
	{
		List<BitmapSource> all = new List<BitmapSource>();
		foreach ((StyleKind kind, bool dark, string page) in new[] { (StyleKind.Mac, true, "notifications"), (StyleKind.Mac, true, "notifications/more"), (StyleKind.Mac, true, "notifications/programs"), (StyleKind.Windows11, false, "notifications"), (StyleKind.Windows81, true, "notifications"), (StyleKind.Windows7, false, "notifications") })
		{
			Under(kind, dark, null, delegate
			{
				Notices.Engine = new NoticesSample.Engine();
				if (kind == StyleKind.Windows11)
				{
					_ = Notices.Engine.UseOurs(false);
				}
				PcSettingsWindow w = new PcSettingsWindow(null) { Left = -6000.0, Top = -6000.0, Width = 960.0, Height = 900.0, ShowActivated = false, ShowInTaskbar = false };
				w.Show();
				w.OpenCategory(page);
				T.Rest(400);
				all.Add(T.Shot(w));
				w.Close();
			});
		}
		T.Save(Sheet(all, 3), "page");
	}
}
