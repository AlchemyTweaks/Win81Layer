#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Win81Layer;

// --appstest <folder> notices [words]: our own notifications, with made-up ones only and off the screen. Nothing here reads or changes what
// Windows has. Each half adds its checks in a file of its own (.Engine, .Surface; .Whole has both); with words after the key only the parts whose
// name has one of them are run.
internal static partial class NoticesDiagnostics
{
	private static AppsDiagnostics.Test T = null!;

	private static readonly (string Name, Action Check)[] JoinParts =
	{
		("join halves", Halves),
		("join hand over", HandOver),
		("join told once", ToldOnce),
		("join words", Words),
		("join settings", Kept),
		("join samples", Samples),
		("join made-up engine", MadeUpEngine)
	};

	internal static void Run(AppsDiagnostics.Test t)
	{
		T = t;
		foreach ((string name, Action check) in JoinParts.Concat(EngineParts).Concat(WholeParts).Concat(SurfaceParts))
		{
			if (t.More.Length > 0 && !t.More.Any(m => name.Contains(m, StringComparison.OrdinalIgnoreCase)))
			{
				continue;
			}
			long at = Environment.TickCount64;
			try
			{
				check();
			}
			catch (Exception ex)
			{
				t.Check(name, false, ex.ToString());
			}
			finally
			{
				(Notices.Engine, Notices.Screen, Notices.CardsUp) = (new NoticesEngine(), new NoticesScreen(), false);   // (no part finds what another one left)
			}
			t.Note($"     {name}: {Environment.TickCount64 - at} ms");
		}
	}

	// A half that is not there yet harms nobody, and says that it has shown nothing.
	private static void Halves()
	{
		NoticesEngine e = Notices.Engine;
		Notice n = NoticesSample.Of(NoticesSample.Chat) with { MadeUp = false };
		e.Drawn(n);
		e.Gone(n, NoticeGone.Time);
		e.Clear(null);
		e.Undo();
		e.Remove(n.Id);
		e.ListOpened();
		e.ListClosed();
		e.SetQuiet(true);
		e.Mute(n, null);
		e.Unmute("");
		e.LetThrough(n.Program, true);
		e.SetRule(n.Program, new NoticeRule());
		T.Check("without an engine Windows shows them", e.State == NoticesState.Windows && !Notices.Ours && e.Who(n.Program).By == NoticeOwner.Windows && !e.UseOurs(true).Result && e.UseOurs(false).Result);
		T.Check("... and nothing is read as null", e.List.Count == 0 && e.Muted.Count == 0 && e.Count.All == 0 && e.Programs().Result.Count == 0 && !e.Quiet.On && e.Cleared == null && e.Missed == null && !e.LetsThrough(""));
		T.Check("... and a click says that it did nothing", e.Open(n).Result == NoticeDone.Failed && !e.Remind(n, DateTimeOffset.Now).Result);
		NoticeTaken? got = null;
		Notices.Show(n, t => got = t);
		T.Check("without a screen a notice comes back as not shown", T.Until(() => got != null) && got == NoticeTaken.Failed, got.ToString() ?? "");
	}

	private static void HandOver()
	{
		NoticesSample.Paper paper = new NoticesSample.Paper();
		NoticesSample.Engine engine = new NoticesSample.Engine(Array.Empty<Notice>());
		(Notices.Screen, Notices.Engine) = (paper, engine);
		int screen = Environment.CurrentManagedThreadId, wrong = 0, taken = 0;
		Notice[] all = NoticesSample.All().Where(static n => n.Chat.Length == 0).ToArray();
		Task.Run(delegate
		{
			foreach (Notice n in all)
			{
				Notices.Show(n, t => { taken++; wrong += Environment.CurrentManagedThreadId != screen || t != NoticeTaken.Card ? 1 : 0; });
			}
			Notices.Update(all[0].Id, all[0] with { Count = 2 });
			Notices.TakeAway(all[1].Id);
			Notices.UserIsBack();
		}).Wait();
		T.Check("nothing is shown on the engine's own thread", paper.Told.Count == 0);
		T.Check("each is taken once, on the screen thread", T.Until(() => paper.Told.Count == all.Length + 3) && taken == all.Length && wrong == 0, $"{taken} of {all.Length}, {wrong} wrong");
		T.Check("... in the order they were handed over", paper.Told.Take(all.Length).Select(static x => x.What).SequenceEqual(all.Select(static n => "show " + n.Id)) && paper.Told[^1].What == "back");
		T.Check("... changed and taken away", paper.Up.Count == all.Length - 1 && paper.Up[0].Count == 2 && Notices.CardsUp && engine.Asked.Count(static a => a.StartsWith("drawn", StringComparison.Ordinal)) == all.Length + 1);
		NoticeTaken? got = null;
		paper.Takes = static _ => throw new InvalidOperationException("words of a notice");
		Notices.Show(all[2], t => got = t);
		T.Check("a mistake while showing comes back as not shown", T.Until(() => got != null) && got == NoticeTaken.Failed);
		paper.Takes = null;
		// (the screen thread stands still: no answer, and then it comes after all)
		bool alive = false, asked = false, early = false;
		Task.Run(() => asked = Notices.Ask(() => alive = true)).Wait();
		System.Threading.Thread.Sleep(120);
		early = alive;
		T.Check("a screen thread that stands still does not answer, and does later", asked && !early && T.Until(() => alive));
		Notices.TakeAllAway();
		T.Check("all away", T.Until(() => paper.Up.Count == 0) && !Notices.CardsUp);
		Dispatcher? gone = null;
		System.Threading.Thread other = new System.Threading.Thread(() => { gone = Dispatcher.CurrentDispatcher; gone.InvokeShutdown(); });
		other.Start();
		other.Join();
		Notices.Thread = gone;
		got = null;
		Notices.Show(all[2], t => got = t);
		T.Check("without a screen thread the answer comes at once", got == NoticeTaken.Failed && !Notices.Ask(static () => { }));
		Notices.Thread = null;
	}

	private static void ToldOnce()
	{
		int told = 0, other = 0;
		Action bad = static () => throw new InvalidOperationException(), one = () => told++, two = () => { if (++other == 1) { Notices.Tell(); } };
		Notices.Changed += bad;
		Notices.Changed += one;
		Notices.Changed += two;
		try
		{
			Parallel.For(0, 200, static _ => Notices.Tell());
			T.Rest(80);
			T.Check("200 changes are told once, and one made meanwhile once more", told == 2 && other == 2, told + " " + other);
		}
		finally
		{
			Notices.Changed -= bad;
			Notices.Changed -= one;
			Notices.Changed -= two;
		}
	}

	// What can get into a log by accident has no word of a notice.
	private static void Words()
	{
		List<string> leaks = new List<string>();
		foreach (Notice n in NoticesSample.All())
		{
			string[] words = new[] { n.Title, n.Code, n.Chat }.Concat(n.Lines).Concat(n.Buttons.Select(static b => b.Words)).Concat(n.Inputs.Select(static i => i.Hint)).Where(static w => w.Trim().Length > 2).ToArray();
			object?[] parts = new object?[] { n, new NoticeItem(n, false), n.Face, n.Picture, n.Progress, n.Header, new NoticeMuted(n.Chat, n.Program, n.Title, null), new NoticeHeader(n.Title, n.Title) }.Concat(n.Buttons).Concat(n.Inputs).Concat(n.Inputs.SelectMany(static i => i.Choices ?? Array.Empty<NoticeChoice>())).ToArray();
			// (the made-up id names its kind)
			string said = string.Join(" ", parts.Select(static p => p?.ToString())).Replace(n.Id, "", StringComparison.Ordinal);
			leaks.AddRange(words.Where(w => said.Contains(w, StringComparison.Ordinal)).Select(_ => n.Id));
		}
		T.Check("no words of a notice when it is written by accident", leaks.Count == 0, string.Join(", ", leaks.Distinct()));
		NoticeShare[] by = { new NoticeShare("a", "Mail", 3), new NoticeShare("b", "Chat", 2), new NoticeShare("c", "Files", 1), new NoticeShare("d", "Bank", 2) };
		T.Check("the words of a summary", new NoticeSummary(NoticeHold.Game, 8, by).Text == "Mail 3, Chat 2, Files 1 and 2 more" && new NoticeSummary(NoticeHold.Away, 3, by.Take(1).ToArray()).Text == "Mail 3" && new NoticeSummary(NoticeHold.Away, 23, Array.Empty<NoticeShare>()).Text == "23 notifications" && new NoticeSummary(NoticeHold.Storm, 6, by).Title == "6 new notifications");
		Notice c = NoticesSample.Of(NoticesSample.Code);
		T.Check("what is copied of a code", c.CodeToCopy == "481920" && (c with { Code = "G-481920" }).CodeToCopy == "G-481920" && (c with { Code = "1234-5678" }).CodeToCopy == "12345678" && (c with { Code = "" }).CodeToCopy == "");
	}

	private static void Kept()
	{
		AppSettings s = new AppSettings();
		T.Check("ours are off from the start", !s.OwnNotices && !FirstUse.Settings().OwnNotices);
		T.Check("the other start values", s is { NoticesPrograms: "", NoticesTraits: "", NoticesThrough: "", NoticesQuietUntil: "", NoticesHours: "", NoticesMuted: "", NoticesSound: true, NoticesInRecordings: false, NoticesQuietWindows: false, NoticesAutoQuiet: true, NoticesTogether: true, NoticesCodes: true, NoticesMissed: true, NoticesCount: true, NoticesHide: "Shared" });
		AppSettings back = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(new AppSettings { OwnNotices = true, NoticesPrograms = "a!b=stay;ours;;hide\nc\\d=off;;;", NoticesHours = "23:00-08:00", NoticesCount = false }))!;
		T.Check("they come back from the file, and an old file has the start values", back is { OwnNotices: true, NoticesPrograms: "a!b=stay;ours;;hide\nc\\d=off;;;", NoticesHours: "23:00-08:00", NoticesCount: false } && JsonSerializer.Deserialize<AppSettings>("{}") is { OwnNotices: false, NoticesCount: true, NoticesHide: "Shared" });
	}

	private static void Samples()
	{
		Notice[] all = Task.Run(static () => NoticesSample.All()).Result.ToArray();   // (made where the engine makes them: the pictures have to be frozen)
		T.Check("every kind once", all.Length == 17 && all.Select(static n => n.Id).Distinct().Count() == all.Length && all.All(static n => n.MadeUp && n.Program.Length > 0), all.Length.ToString());
		T.Check("all pictures can be drawn from here", all.SelectMany(static n => new[] { n.Icon, n.Face?.Image, n.Picture?.Image }).All(static i => i == null || (i.IsFrozen && i.Width > 0.0)));
		T.Check("the oldest first, each at another time", all.Zip(all.Skip(1)).All(static p => p.First.When < p.Second.When));
		T.Check("several of one chat", all.Count(static n => n.Chat == "harbour") == 3);
		T.Check("no long dashes", all.All(static n => !(n.Title + string.Concat(n.Lines)).Contains('\u2014')));
		NoticesSample.Engine e = new NoticesSample.Engine();
		T.Check("none reaches a program", all.All(n => e.Open(n).Result == NoticeDone.Place && (n.Buttons.Count == 0 || e.Open(n, 0).Result == NoticeDone.Sent)) && e.Asked.Count == 0);
		T.Check("each press of the page's button is a new one", NoticesSample.ForPage().Id != NoticesSample.ForPage().Id);
	}

	private static void MadeUpEngine()
	{
		NoticesSample.Engine e = new NoticesSample.Engine();
		NoticesSample.Paper paper = new NoticesSample.Paper();
		(Notices.Engine, Notices.Screen) = (e, paper);
		int all = e.List.Count;
		T.Check("the newest first, none seen", all == 17 && e.List[0].Notice.Id == "sample:" + NoticesSample.Answer && e.Count.All == 17 && e.Count.By[0].Name == "Contoso Talk" && e.Count.By.Sum(static b => b.Count) == 17, e.Count.All.ToString());
		string[] before = e.List.Select(static i => i.Notice.Id).ToArray();
		e.Clear(new[] { before[3] });
		e.Clear(new[] { before[0], before[9] });
		T.Check("two clearings are one to take back", e.Cleared?.Count == 3 && e.List.Count == all - 3);
		e.Undo();
		T.Check("all back in their place", e.Cleared == null && e.List.Select(static i => i.Notice.Id).SequenceEqual(before));
		e.Gone(e.List[0].Notice, NoticeGone.Nobody);
		int unseen = e.Count.All;
		e.Gone(e.List[0].Notice, NoticeGone.Hand);
		T.Check("seen or not, by why it left", unseen == 17 && e.Count.All == 16);
		e.ListOpened();
		e.Clear(null);
		e.ListClosed();
		e.Undo();
		T.Check("the list closes: cleared for good", e.List.Count == 0 && e.Count.All == 0 && e.Cleared == null);
		Notice n = NoticesSample.Of(NoticesSample.Chat) with { MadeUp = false };
		e.Comes(n);
		T.Check("one comes to list and screen", T.Until(() => paper.Up.Count == 1) && e.List.Count == 1);
		e.Answer = NoticeDone.Failed;
		NoticeDone first = e.Open(n).Result;
		int still = e.List.Count;
		e.Answer = NoticeDone.Place;
		T.Check("a click that failed leaves it there", first == NoticeDone.Failed && still == 1 && e.Open(n, 0).Result == NoticeDone.Failed && e.Open(n).Result == NoticeDone.Place && e.List.Count == 0);
		T.Check("the way back takes all cards away", e.UseOurs(false).Result && !Notices.Ours && T.Until(() => paper.Up.Count == 0));
	}
}
