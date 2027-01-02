#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// Our own notifications are two halves that know only this file and not each other. The engine (NoticesEngine) hears from Windows
// what came, decides what happens with it, keeps the list and hands a click on. The screen (NoticesScreen) draws cards and list.
// Both begin as halves that do nothing, so each works, and can be tested, without the other.
// Nothing here runs by itself: no timer, no thread, no file.

// --- What a notice is ---------------------------------------------------------------------------------------------------------

internal enum NoticeKind
{
	Program,   // a toast of a program
	Balloon,   // the message of a tray icon: Windows throws it away after some seconds, so a card or a row never leaves because of that
	Summary,   // ours: how many came while nothing was shown (Notice.Summary); the screen adds "Show" and "Later"
	Shell      // ours: a word about the notifications themselves ("Notifications are ours now")
}

internal enum NoticeScenario { Normal, Reminder, Alarm, Call, Urgent }

// What a button does. Snooze and Dismiss are Windows' own two; the engine does them.
internal enum NoticeAct { Program, Background, Link, Snooze, Dismiss }

internal enum NoticeTone { Plain, Good, Danger }

// What a click on the card can do. The card says so: "Open" or "Open (program)".
internal enum NoticeWay { Place, Program }

// One notice, complete, made by the engine on a pool thread and never changed: what changes is a new one (with { ... }).
// Every picture in it is frozen. The texts are as the program sent them, without control characters and with at most 4000 letters
// in all, but not shortened for a card, and not to be trusted: one word can be 500 letters long.
// No text of it may get into a log or a message: that is why ToString says only whose it is.
internal sealed record Notice
{
	// Unlike all others of this run, made by the engine; Windows gives its own numbers out twice. To everybody else only a name.
	internal required string Id { get; init; }

	// Windows' own number, 0 where there is none (ours, made up).
	internal long Number { get; init; }

	internal NoticeKind Kind { get; init; }

	// Of NoticesSample: looks like any other, but never reaches a program, the list of Windows or the count.
	internal bool MadeUp { get; init; }

	internal string Program { get; init; } = "";      // the name by which Windows knows the sender (AUMID)

	internal string ProgramName { get; init; } = "";  // ... and people

	internal ImageSource? Icon { get; init; }         // null: a plate with the first letter of ProgramName

	internal string Tag { get; init; } = "";

	internal string Group { get; init; } = "";

	internal NoticeHeader? Header { get; init; }

	// The chat or thread it belongs to, or "" when it belongs to none. Two notices with the same one share a card.
	internal string Chat { get; init; } = "";

	internal string Title { get; init; } = "";        // can be empty: then the program's name stands there

	internal IReadOnlyList<string> Lines { get; init; } = Array.Empty<string>();   // can be empty

	internal string From { get; init; } = "";         // the small line under it ("via ..."), Windows' attribution

	internal NoticePicture? Face { get; init; }       // in place of the program's icon

	internal NoticePicture? Picture { get; init; }

	internal IReadOnlyList<NoticeButton> Buttons { get; init; } = Array.Empty<NoticeButton>();   // in the order of the program; at most 5

	internal IReadOnlyList<NoticeInput> Inputs { get; init; } = Array.Empty<NoticeInput>();      // at most 5

	internal NoticeProgress? Progress { get; init; }

	internal DateTimeOffset When { get; init; }       // when it came: all rules go by this one

	internal DateTimeOffset? Shown { get; init; }     // the time the program wants to see beside it, if it names one

	internal DateTimeOffset? Expires { get; init; }

	internal NoticeScenario Scenario { get; init; }

	internal bool Long { get; init; }

	// No sound of ours: the program or the user wants none (NoticesSound and the rule of the program are in this already), Windows has
	// played it, or something is recording.
	internal bool Silent { get; init; }

	internal string Sound { get; init; } = "";        // Windows' name for it without the part before the dot ("Default", "IM", "Mail", "Looping.Call"); "" = Default

	internal string SoundFile { get; init; } = "";    // a local file of the program's own, or ""

	internal bool Rings { get; init; }                // the sound repeats until the card is gone

	// --- what the engine has found out about it ---

	internal NoticeWay Way { get; init; } = NoticeWay.Program;

	// Buttons and fields work. False: show none of them, and where there are some "Open to answer".
	internal bool Answers { get; init; }

	internal bool CanRemind { get; init; }            // "Remind me" is offered

	internal string Code { get; init; } = "";         // the one-time code as it stands in the text ("481 920"), or ""

	// The same text again, or more of the same chat: how many this one stands for.
	internal int Count { get; init; } = 1;

	internal bool Stays { get; init; }                // no time runs: until somebody does something with it, or UserIsBack

	internal bool Hide { get; init; }                 // only the program and "New notification", until the pointer or the keyboard is on it

	internal NoticeSummary? Summary { get; init; }

	// What goes to the clipboard: spaces and hyphens only where they belong to it ("G-481920").
	internal string CodeToCopy => Code.All(static c => char.IsAsciiDigit(c) || c is ' ' or '-' or '\u00A0') ? string.Concat(Code.Where(char.IsAsciiDigit)) : Code;

	internal string Name => ProgramName.Length > 0 ? ProgramName : Program;

	public override string ToString() => Kind + " " + Id + " of " + Program;
}

internal sealed record NoticeHeader(string Id, string Title)
{
	public override string ToString() => nameof(NoticeHeader);
}

// Image: frozen, from a local file or what Windows has already fetched. Round: a person. Hero: over the whole width. Words: for the screen reader.
internal sealed record NoticePicture(ImageSource Image, bool Round = false, bool Hero = false, string Words = "")
{
	public override string ToString() => nameof(NoticePicture);
}

// Arguments go back to the program as they are and are shown nowhere. InMenu: stands in the card's menu and not on the card.
// Beside: the field (NoticeInput.Id) this button belongs to: it is its "send".
internal sealed record NoticeButton(string Words, string Arguments = "", NoticeAct Act = NoticeAct.Program, NoticeTone Tone = NoticeTone.Plain, bool InMenu = false, string Beside = "", ImageSource? Icon = null, string Tip = "")
{
	public override string ToString() => nameof(NoticeButton);
}

// A field to write in, or with Choices one to choose from. Value: what is in it at first (the Id of a choice).
internal sealed record NoticeInput(string Id, string Title = "", string Hint = "", string Value = "", IReadOnlyList<NoticeChoice>? Choices = null)
{
	internal bool Chooses => Choices is { Count: > 0 };

	public override string ToString() => nameof(NoticeInput);
}

internal sealed record NoticeChoice(string Id, string Words)
{
	public override string ToString() => nameof(NoticeChoice);
}

// Value 0 to 1, null: not known. Only the first values can be read, so a bar that should move is left to Windows.
internal sealed record NoticeProgress(double? Value, string Status = "", string Title = "", string ValueWords = "")
{
	public override string ToString() => nameof(NoticeProgress);
}

// --- What is decided about it -------------------------------------------------------------------------------------------------

internal enum NoticeVerdict
{
	Show,       // a card, now
	Hold,       // no card now; what was held comes as one Summary when the reason is over
	ListOnly,   // no card, also not later; it is counted
	Nothing     // not ours at all: Windows', or switched off
}

// Why there is no card now. The first that holds is the one that counts: they stand in the order of their strength.
internal enum NoticeHold
{
	None,
	Game, Full, Presenting, Recording,
	Quiet, Hours, Mode,     // do not disturb, by the hours, by a focus mode: here "let through" works
	WindowsQuiet,           // Windows' own do not disturb
	Muted,                  // this chat
	ByProgram,              // the user wants this program only in the list
	Locked, Away,           // Windows had them on the lock screen; nobody was at the PC
	NotRunning,             // came while the launcher was not there
	Storm                   // many at once: made by the screen
}

// What holds at the moment a notice comes: asked once for each, on the engine's thread, nothing watches for it.
internal sealed record NoticeNow
{
	internal DateTimeOffset At { get; init; }

	internal bool Game { get; init; }

	internal bool Full { get; init; }            // a window fills the screen the card would come on

	internal bool Presenting { get; init; }

	internal bool Duplicated { get; init; }      // two screens show the same

	internal bool? Recording { get; init; }      // null: not known, which counts for the sound and not for the card

	internal bool Quiet { get; init; }

	internal DateTimeOffset? QuietUntil { get; init; }

	internal bool Hours { get; init; }

	internal string Mode { get; init; } = "";    // the name of the focus mode that wants quiet, or ""

	internal bool WindowsQuiet { get; init; }

	internal bool Locked { get; init; }
}

// Sound, Hide: how it is shown if it is.
internal readonly record struct NoticeRuling(NoticeVerdict Say, NoticeHold Why = NoticeHold.None, bool Sound = true, bool Hide = false);

// --- Who shows a program ------------------------------------------------------------------------------------------------------

internal enum NoticeOwner { Ours, Windows, Nobody }

internal enum NoticeWhy
{
	None,
	Chosen,          // by the user, on our page
	Fixed,           // security, sign-in, calls and alarms: always Windows'
	Rings,           // it once sent a call or an alarm
	Live,            // ... a bar that moves
	NeedsAnswer,     // ... something to answer that we cannot hand on
	OffInWindows,    // Nobody: switched off in Windows
	QuietInWindows,  // the user took its banner away in Windows: the list only
	Unclear,         // what stands in Windows is not what we know: not touched
	NotNow           // ours, but at the moment Windows has all (NoticesState)
}

internal readonly record struct NoticeWho(NoticeOwner By, NoticeWhy Why = NoticeWhy.None);

internal enum NoticePlace { Banner, BannerStays, ListOnly, Off }

// What the user has chosen for one program. By null: as the rules say.
internal sealed record NoticeRule(NoticePlace Place = NoticePlace.Banner, NoticeOwner? By = null, bool Sound = true, bool Hide = false);

internal sealed record NoticeProgram(string Id, string Name, ImageSource? Icon, NoticeWho Who, NoticeRule Rule, DateTimeOffset? Last);

// --- What the list, the bar and the page read ---------------------------------------------------------------------------------

internal sealed record NoticeItem(Notice Notice, bool Seen);

// Taken out of the list and still to be had back, until Until or until the list closes.
internal sealed record NoticeCleared(int Count, DateTimeOffset Until);

// Until null: until it is switched off, or the mode, the game, the film ends. Mode: its name.
internal sealed record NoticeQuiet(NoticeHold Why, DateTimeOffset? Until = null, string Mode = "")
{
	internal static readonly NoticeQuiet No = new NoticeQuiet(NoticeHold.None);

	internal bool On => Why != NoticeHold.None;
}

// Key: what Unmute takes. Words: the chat's name while this run knows it, else "" (on the disk there is none).
internal sealed record NoticeMuted(string Key, string Program, string Words, DateTimeOffset? Until)
{
	public override string ToString() => nameof(NoticeMuted) + " of " + Program;
}

internal readonly record struct NoticeShare(string Program, string Name, int Count);

// What has not been seen, by program, the newest first.
internal sealed record NoticeCount(int All, IReadOnlyList<NoticeShare> By)
{
	internal static readonly NoticeCount No = new NoticeCount(0, Array.Empty<NoticeShare>());
}

// How many came while there were no cards. By empty: too many to name them.
internal sealed record NoticeSummary(NoticeHold Why, int Count, IReadOnlyList<NoticeShare> By)
{
	internal string Title => Why switch
	{
		NoticeHold.Game => "While you were playing",
		NoticeHold.Full => "While the screen was full",
		NoticeHold.Presenting => "While you were presenting",
		NoticeHold.Recording => "While you were recording",
		NoticeHold.Locked or NoticeHold.Away => "While you were away",
		NoticeHold.NotRunning => "While " + Brand.Name + " was not running",
		NoticeHold.Storm => Count + " new notifications",
		_ => "While it was quiet"
	};

	// "Mail 3, Chat 2, Files 1 and 2 more"
	internal string Text => By.Count == 0 ? Count == 1 ? "1 notification" : Count + " notifications"
		: string.Join(", ", By.Take(3).Select(static s => s.Name + " " + s.Count)) + (Count - By.Take(3).Sum(static s => s.Count) is > 0 and int more ? " and " + more + " more" : "");
}

// Who shows the notifications of this PC at this moment.
internal enum NoticesState
{
	Windows,        // the switch says Windows
	Ours,
	Late,           // ours, but Windows' service for them began anew: they come late until the next sign-in
	Waiting,        // the switch says ours, and Windows has them for now: just started, locked, or nobody watches over us
	OffInWindows,   // switched off in Windows as a whole: there is nothing to show
	Unknown,        // Windows keeps them in a way we do not know: all stays with Windows
	Failed          // ours failed three times: Windows until "Try again" (UseOurs) or the next start
}

// --- What the halves tell each other ------------------------------------------------------------------------------------------

// What became of a notice that was handed to the screen.
internal enum NoticeTaken
{
	Card,      // it has one of its own
	InPlace,   // a card that was there shows it now
	List,      // no card: the list is open, no room, or the card to change is gone
	Failed     // it could not be shown, or there is no screen thread to do it
}

// Why a card left although nobody clicked it.
internal enum NoticeGone
{
	Time,      // it stood its time and somebody was there: seen
	Hand,      // flicked away, Esc: seen
	Nobody,    // it stood its time and nobody touched the PC: for "While you were away"
	NoRoom     // a newer one took its place before it could be read, or many were joined to one card: not seen
}

internal enum NoticeDone
{
	Place,     // the very place opens
	Program,   // its program comes forward or starts
	Sent,      // a button or an answer has reached the program, or Windows' plan for later
	Failed     // nothing happened: the card stays, and what was typed stays in it
}

// The half that knows Windows. Made and put in Notices.Engine by the engine; this one does nothing.
// What is read (the properties, Who, LetsThrough): from any thread, at once, from memory, never null, and what comes back never changes.
// What is done: from the screen thread, returns at once, works on a thread of its own; what has changed is then told by Notices.Changed.
// Nothing of it throws.
internal class NoticesEngine
{
	internal virtual NoticesState State => NoticesState.Windows;

	// The switch of the page and of the list's menu ("Let Windows show them"), and "Try again". Ends when Windows has answered;
	// true: it is as asked, or Waiting.
	internal virtual Task<bool> UseOurs(bool on) => Task.FromResult(!on);

	// --- a card ---

	// The first picture with this notice is on the screen: for a card of its own and for one that changed in place. On the screen thread.
	internal virtual void Drawn(Notice n) { }

	// A card left without a click. Counts for everything of the same chat this card has shown. Never for one that was clicked, cleared or
	// taken away by the engine.
	internal virtual void Gone(Notice n, NoticeGone why) { }

	// A click on the card (button -1) or on n.Buttons[button]; answers: what stands in the fields, by NoticeInput.Id. Has to be called from
	// within the click itself: only then may the other program come to the front. Ends on any thread, after 5 s at the latest, and never
	// with an exception. Except after Failed the engine takes the notice out of the list and out of Windows' own; the card leaves by the
	// screen's own hand. Not for a Summary: "Show" opens the list and "Later" is Gone(Hand).
	internal Task<NoticeDone> Open(Notice n, int button = -1, IReadOnlyDictionary<string, string>? answers = null)
	{
		if (n.MadeUp || n.Kind == NoticeKind.Summary || button >= n.Buttons.Count)
		{
			return Task.FromResult(n.MadeUp ? button < 0 ? NoticeDone.Place : NoticeDone.Sent : NoticeDone.Failed);
		}
		try
		{
			return Opening(n, button, answers ?? NoAnswers);
		}
		catch (Exception ex)
		{
			Logger.Log("Notices: open: " + ex.GetType().Name);
			return Task.FromResult(NoticeDone.Failed);
		}
	}

	private static readonly Dictionary<string, string> NoAnswers = new Dictionary<string, string>();

	protected virtual Task<NoticeDone> Opening(Notice n, int button, IReadOnlyDictionary<string, string> answers) => Task.FromResult(NoticeDone.Failed);

	// It comes again at that time. False: Windows does not take it, and nothing has changed.
	internal virtual Task<bool> Remind(Notice n, DateTimeOffset at) => Task.FromResult(false);

	// --- the list ---

	// The newest first, without what is cleared. Empty while the list is closed: the texts are in memory only as long as they are seen.
	internal virtual IReadOnlyList<NoticeItem> List => Array.Empty<NoticeItem>();

	// The list is there: everything is read anew (Changed follows, also when there is nothing) and counts as seen.
	internal virtual void ListOpened() { }

	// ... and gone: what was cleared is cleared for good.
	internal virtual void ListClosed() { }

	// Out of the list; 10 s later, or when the list closes, out of Windows' own. Ids null: all. A second one within that time joins the first.
	internal virtual void Clear(IReadOnlyList<string>? ids) { }

	internal virtual NoticeCleared? Cleared => null;

	// All that Cleared counts is back.
	internal virtual void Undo() { }

	// At once and for good.
	internal virtual void Remove(string id) { }

	// --- quiet ---

	// The one truth for the bar, the list, the tile and the page.
	internal virtual NoticeQuiet Quiet => NoticeQuiet.No;

	// Do not disturb. Until null: until it is switched off. Off also ends the mode or the hours that hold at the moment.
	internal virtual void SetQuiet(bool on, DateTimeOffset? until = null) { }

	// What has not been seen.
	internal virtual NoticeCount Count => NoticeCount.No;

	// What was held back and has not been told yet; null: nothing. The engine shows it itself when its time has come.
	internal virtual NoticeSummary? Missed => null;

	// This chat makes no card and no sound until then; only where n.Chat is not empty. Until null: until Unmute.
	internal virtual void Mute(Notice n, DateTimeOffset? until) { }

	internal virtual void Unmute(string key) { }

	internal virtual IReadOnlyList<NoticeMuted> Muted => Array.Empty<NoticeMuted>();

	internal virtual void LetThrough(string program, bool on) { }

	internal virtual bool LetsThrough(string program) => false;

	// --- the programs ---

	internal virtual NoticeWho Who(string program) => new NoticeWho(NoticeOwner.Windows, NoticeWhy.NotNow);

	// For the page: all Windows knows that may send, by name. Ends on any thread, never with an exception.
	internal virtual Task<IReadOnlyList<NoticeProgram>> Programs() => Task.FromResult<IReadOnlyList<NoticeProgram>>(Array.Empty<NoticeProgram>());

	internal virtual void SetRule(string program, NoticeRule rule) { }
}

// The half that draws. Made and put in Notices.Screen by the screen; this one shows nothing, and says so.
// Everything of it runs on the screen thread. The engine does not call it itself but through Notices, from any thread.
internal class NoticesScreen
{
	// A card for it, or the one of the same chat. Returns as soon as it has it; Engine.Drawn follows with the first picture.
	// The same Id twice: the second is taken as Update.
	internal virtual NoticeTaken Show(Notice n) => NoticeTaken.Failed;

	// The card with this id shows n from now on, without a new banner and without a sound. No such card: List.
	internal virtual NoticeTaken Update(string id, Notice n) => NoticeTaken.Failed;

	// Its program has taken it back, or Windows shows it after all. Not under a pressed mouse: then when it is let go.
	internal virtual void TakeAway(string id) { }

	// Windows has them again: all cards leave at once.
	internal virtual void TakeAllAway() { }

	// Somebody is at the PC again: a card that waited for that (Stays, with a Summary) has its normal time from now on.
	internal virtual void UserIsBack() { }

	internal virtual bool ListOpen => false;

	// Win+N, the count at the clock, the tile: opens the list on that screen or closes it. Null: the screen of the window in front.
	internal virtual void ToggleList(System.Windows.Forms.Screen? on = null) { }

	// Win+Shift+V: the keyboard goes to the newest card, again: to the next.
	internal virtual void NextCard() { }
}

// The place where both meet.
internal static class Notices
{
	private static volatile NoticesEngine _engine = new NoticesEngine();

	private static volatile NoticesScreen _screen = new NoticesScreen();

	private static int _telling;

	private static volatile bool _cards;

	internal static NoticesEngine Engine { get => _engine; set => _engine = value ?? new NoticesEngine(); }

	internal static NoticesScreen Screen { get => _screen; set => _screen = value ?? new NoticesScreen(); }

	// The thread the shell draws on; null: the one of the application.
	internal static Dispatcher? Thread { get; set; }

	// Ours are shown. From any thread, at once: also for the key hook, which may not wait.
	internal static bool Ours => _engine.State is NoticesState.Ours or NoticesState.Late;

	// Set by the screen. While there is none, Win+Shift+V goes on to Windows, which may be showing a call.
	internal static bool CardsUp { get => _cards; set => _cards = value; }

	// Something of what the engine lets read is different now. On the screen thread; many changes at once are told once.
	internal static event Action? Changed;

	// The engine, from any thread: something has changed.
	internal static void Tell()
	{
		if (Interlocked.Exchange(ref _telling, 1) == 0 && !Post(DispatcherPriority.Normal, static delegate
		{
			Volatile.Write(ref _telling, 0);
			foreach (Delegate d in Changed?.GetInvocationList() ?? Array.Empty<Delegate>())
			{
				Try("changed", (Action)d);
			}
		}))
		{
			Volatile.Write(ref _telling, 0);
		}
	}

	// --- the engine to the screen: from any thread, returns at once, done in the order of the calls ---

	// "taken" runs on the screen thread as soon as it has the notice, and at once on the calling one when there is no screen thread. It has to
	// be short. It does not come while that thread stands still: that is what the engine waits 1.5 s for. What was handed over is still shown
	// when the thread lives again: Windows has not shown it.
	internal static void Show(Notice n, Action<NoticeTaken>? taken = null) => Hand("show", s => s.Show(n), taken);

	internal static void Update(string id, Notice n, Action<NoticeTaken>? taken = null) => Hand("update", s => s.Update(id, n), taken);

	internal static void TakeAway(string id) => Hand("take away", s => { s.TakeAway(id); return NoticeTaken.InPlace; }, null);

	internal static void TakeAllAway() => Hand("take all away", static s => { s.TakeAllAway(); return NoticeTaken.InPlace; }, null);

	internal static void UserIsBack() => Hand("back", static s => { s.UserIsBack(); return NoticeTaken.InPlace; }, null);

	// Asks the screen thread for a sign of life; "alive" runs on it. False: there is none any more.
	internal static bool Ask(Action alive) => Post(DispatcherPriority.Normal, () => Try("ask", alive));

	private static void Hand(string what, Func<NoticesScreen, NoticeTaken> does, Action<NoticeTaken>? taken)
	{
		if (!Post(DispatcherPriority.Normal, delegate
		{
			NoticeTaken t = NoticeTaken.Failed;
			Try(what, () => t = does(_screen));
			if (taken != null)
			{
				Try(what, () => taken(t));
			}
		}) && taken != null)
		{
			Try(what, () => taken(NoticeTaken.Failed));
		}
	}

	private static bool Post(DispatcherPriority when, Action what)
	{
		Dispatcher? d = Thread ?? System.Windows.Application.Current?.Dispatcher;
		if (d == null || d.HasShutdownStarted)
		{
			return false;
		}
		d.BeginInvoke(when, what);
		return true;
	}

	// (only the kind of the mistake is written down: its words could be those of a notice)
	private static void Try(string what, Action does)
	{
		try
		{
			does();
		}
		catch (Exception ex)
		{
			Logger.Log("Notices: " + what + ": " + ex.GetType().Name);
		}
	}
}
