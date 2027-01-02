#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using Microsoft.Win32;

namespace Win81Layer;

// The hard cases of the engine, each of them one that once lost a notification or kept something from Windows: something that does not come back,
// the end in the middle of taking, nobody who tells, old ones that come again, texts made to do harm.
internal static partial class NoticesDiagnostics
{
	private static int Sources(NoticesWatch e) => ((ICollection)typeof(NoticesWatch).GetField("_sources", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(e)!).Count;

	// A chat sends each message under one name, and its card stands five seconds.
	private static void OneNameForAll()
	{
		foreach (double every in new[] { 8000.0, 11000.0 })
		{
			using Pretend w = new Pretend();
			w.Has("Zqx.Chat", banner: 1);
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			List<Sent> all = new List<Sent>();
			for (int i = 0; i < 12; i++)
			{
				if (all.Count > 0)
				{
					w.Delete(all[^1]);   // (measured: the old row goes, one with another number comes)
				}
				all.Add(w.Send("Zqx.Chat", W + " Mira", "message " + i, tag: "chat7", group: "g"));
				w.Go(5500.0);
				Time(e, p, NoticeGone.Time);
				w.Go(every - 5500.0);
			}
			T.Check($"12 messages of one chat under one name, every {every / 1000.0} s: each on a card", all.All(x => w.Seen(p, x) == 1), string.Join(" ", all.Select(x => w.Seen(p, x))));
		}
		using Pretend v = new Pretend();
		v.Has("Zqx.Files", banner: 1);
		(NoticesWatch f, NoticesSample.Paper q) = v.Begin();
		Sent a = v.Send("Zqx.Files", W, "one", tag: "t", group: "g");
		v.Go(5500.0);
		Time(f, q, NoticeGone.Time);
		Sent b = v.Send("Zqx.Files", W, "one", tag: "t", group: "g");
		v.Go(1000.0);
		T.Check("... the same words again: only in the list", v.Seen(q, a) == 1 && v.Seen(q, b) == 0 && !b.Windows, v.Seen(q, b) + "");
		// (said again every five minutes: the one that was not shown does not make the next one silent too)
		Sent[] more = new Sent[3];
		for (int i = 0; i < more.Length; i++)
		{
			v.Go(300000.0);
			more[i] = v.Send("Zqx.Files", W, "one");
			v.Go(5500.0);
			Time(f, q, NoticeGone.Time);
		}
		T.Check("... and ten minutes after the last card there is one again", more.Count(x => v.Seen(q, x) == 1) >= 1, string.Join(" ", more.Select(x => v.Seen(q, x))));
	}

	private static void Time(NoticesWatch e, NoticesSample.Paper p, NoticeGone why)
	{
		foreach (Notice n in p.Up.ToArray())
		{
			e.Gone(n, why);
		}
		p.Up.Clear();
		Notices.CardsUp = false;
	}

	// One question in the row does not come back: Windows has them as long as that lasts.
	private static void StuckRow()
	{
		using (Pretend w = new Pretend())
		{
			w.Has("Zqx.A", banner: 1);
			w.Has("Zqx.B", banner: 1);
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			Sent? early = null, late = null;
			string during = "";
			int hangs = 1;
			w.Asked = delegate(string what)
			{
				if (what != "around" || hangs-- <= 0)
				{
					return;
				}
				w.Go(1000.0, pump: false);
				early = w.Send("Zqx.B", W + " early");   // (Windows is still silent: this one has to come from us when the row goes on)
				w.Go(2500.0, pump: false);
				during = $"{e.State}, notes {w.Notes}, {(w.On("Zqx.A") && w.On("Zqx.B") ? "on" : "off")}, {Notices.Ours}";
				late = w.Send("Zqx.B", W + " late");
				w.Go(60000.0, pump: false);
				NoticesWatch.Woke();
				w.Go(1000.0, pump: false);
				during += $", {w.Notes}";
			};
			Sent a = w.Send("Zqx.A", W + " a");
			w.Go(5000.0);
			T.Check("something in the row does not come back: after 3 s Windows has them, and nothing is taken until it does", during == "Waiting, notes 0, on, False, 0", during);
			T.Check("... Windows shows what comes then", late!.Windows && w.Seen(p, late) == 1, late.Windows + "");
			w.Go(6000.0);   // (the hours above went by inside of it)
			T.Check("... then they are ours again, and the ones before it are on a card", e.State == NoticesState.Ours && w.Notes == 2 && w.Seen(p, a) == 1 && w.Seen(p, early!) == 1, $"{e.State} {w.Notes} {w.Seen(p, a)} {w.Seen(p, early!)}");
			w.Go(5000.0);
			T.Check("... and nothing waits", w.Waiting == 0, w.Waiting + "");
			hangs = 1;
			w.Send("Zqx.A", W + " again");
			w.Go(5000.0);
			bool stays = e.State == NoticesState.Waiting && w.Notes == 0;
			w.Go(62000.0);
			T.Check("a second time within ten minutes: a minute of rest first", stays && e.State == NoticesState.Ours && w.Notes == 2, $"{stays} {e.State} {w.Notes}");
		}
		// a thread of its own that stands still, and the switch
		using (Held w = new Held())
		{
			w.Has("Zqx.A", banner: 1);
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			w.Holds = true;
			w.Send("Zqx.A", W + " a");
			w.Real = true;
			w.Go(100.0);
			w.Reached.Wait(2000);
			Task<bool> back = e.UseOurs(false);
			T.Check("the way back does not wait for it", w.On("Zqx.A") && w.Notes == 0);
			w.Go(4000.0);
			_ = e.UseOurs(false);
			T.Check("... and it is kept", !w.Kept.OwnNotices && !Notices.Ours);
			w.Free.Set();
			T.Check("... also when it goes on", T.Until(() => back.IsCompleted) && e.State == NoticesState.Windows && w.Notes == 0, e.State + "");
			T.Until(() => Pretend.Idle(e));
			w.Real = false;
		}
		// names, signs and pictures that come late
		using (Pretend w = new Pretend())
		{
			w.Has("Zqx.Late", banner: 1);
			for (int i = 0; i < 7; i++)
			{
				w.Has("Zqx.P" + i, banner: 1);
			}
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			DrawingImage sign = new DrawingImage();
			sign.Freeze();
			w.Icon = sign;
			w.Slow = true;
			Sent s = w.Send("Zqx.Late", W + " late", more: "<actions><action content=\"Open\" arguments=\"x\"/></actions>");
			w.Go(1000.0);
			Notice n = p.Up.Single();
			T.Check("a sign that takes its time does not hold up the card", n.Id == s.Id && n.Icon == null && n.Name == "Late" && !n.Answers && w.Late.Count == 2, $"{n.Name} {n.Answers} {w.Late.Count}");
			w.Send("Zqx.Late", W + " another", more: "");
			w.Go(1000.0);
			T.Check("... and is not asked a second time meanwhile, and nothing is learned from it", w.Late.Count == 2 && p.Up.Count == 2 && w.Kept.NoticesTraits.Length == 0, $"{w.Late.Count} {p.Up.Count}");
			w.Slow = false;
			foreach (Action late in w.Late.ToArray())
			{
				late();
			}
			w.Go(10.0);
			n = p.Up.First(u => u.Id == s.Id);
			T.Check("... and is on it when it has come, with its buttons", ReferenceEquals(n.Icon, sign) && n.Answers && n.Way == NoticeWay.Place, $"{n.Icon != null} {n.Answers}");
			w.Slow = true;
			w.Late.Clear();
			for (int i = 0; i < 7; i++)
			{
				w.Send("Zqx.P" + i, W + " p" + i);
				w.Go(1000.0);
			}
			T.Check("... when many do not answer, the next ones are not asked", w.Late.Count == 4 && p.Up.Count == 9, $"{w.Late.Count} {p.Up.Count}");
		}
		// the real one: another thread, and a limit
		NoticesWindows real = new NoticesWindows();
		using ManualResetEventSlim go = new ManualResetEventSlim(false);
		string? said = null;
		long at = Environment.TickCount64;
		bool there = real.Beside(() => "now", out string? now, static _ => { }), not = real.Beside(delegate { go.Wait(5000); return "later"; }, out string? none, x => said = x);
		long took = Environment.TickCount64 - at;
		go.Set();
		T.Check("... Windows is asked on a thread of its own, and not for long", there && now == "now" && !not && none == null && took is >= 250 and < 1500 && T.Until(() => said == "later"), $"{took} ms, {said}");
	}

	// With threads of its own, and one question that waits until it is let go.
	private sealed class Held : Pretend
	{
		internal volatile bool Holds, Real;

		internal readonly ManualResetEventSlim Free = new ManualResetEventSlim(false), Reached = new ManualResetEventSlim(false);

		internal override void Run(Action act)
		{
			if (Real)
			{
				Task.Run(act);
			}
			else
			{
				act();
			}
		}

		internal override NoticeNow Around()
		{
			if (Holds)
			{
				Holds = false;
				Reached.Set();
				Free.Wait(20000);
			}
			return base.Around();
		}

		public override void Dispose()
		{
			Free.Set();
			base.Dispose();
		}
	}

	private static void EndWins()
	{
		for (int at = 1; at <= 4; at++)
		{
			using Pretend w = new Pretend();
			w.Has("Zqx.A", banner: 1);
			int when = at;
			w.Opens = n =>
			{
				if (n == when)
				{
					NoticesWatch.End();
				}
			};
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			w.Go(5000.0);
			T.Check($"the launcher ends while the book is opened for the {at}. time: Windows has them", w.Notes == 0 && w.On("Zqx.A") && NoticesSwitch.Stopped, $"{e.State}, notes {w.Notes}, opened {w.Books}");
			NoticesSwitch.Allow();
			T.Check("... and nothing opens that door again", NoticesSwitch.Stopped && !NoticesSwitch.Take("Zqx.A"));
		}
	}

	private static void NobodyTells()
	{
		using (Pretend w = new Pretend())
		{
			w.NoWatch = true;
			w.Has("Zqx.A", banner: 1);
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			Sent a = w.Send("Zqx.A", W + " a");
			w.Go(1000.0);
			T.Check("nobody can tell us what comes: Windows has them", e.State == NoticesState.Waiting && w.Notes == 0 && a.Windows, $"{e.State} {w.Notes} {a.Windows}");
			w.NoWatch = false;
			w.Go(4000.0);
			T.Check("... and a moment later it is tried again", e.State == NoticesState.Ours && w.Notes == 1, $"{e.State} {w.Notes}");
			w.ToldLost!();
			w.Go(100.0);
			Sent b = w.Send("Zqx.A", W + " b");
			w.Go(1000.0);
			T.Check("the key that is listened to was thrown away: from the start, and the next one is ours", e.State == NoticesState.Ours && w.Notes == 1 && w.Seen(p, b) == 1 && !b.Windows, $"{e.State} {w.Notes}");
			w.NoWatch = true;
			w.ToldLost!();
			w.Go(100.0);
			T.Check("... and there is no new one: Windows has them", e.State == NoticesState.Waiting && w.Notes == 0, $"{e.State} {w.Notes}");
		}
		using (Pretend w = new Pretend())
		{
			w.NoService = true;
			w.Has("Zqx.A", banner: 1);
			(NoticesWatch e, _) = w.Begin();
			bool none = w.ToldAnew == null;
			w.NoService = false;
			e.Ticked();
			T.Check("Windows' service cannot be listened to: tried again with the next look", none && w.ToldAnew != null && e.State == NoticesState.Ours);
		}
		// the real way of being told, below a key of our own
		string root = @"Software\Win81Layer.Test\" + Environment.ProcessId + "-told";
		try
		{
			int told = 0, lost = 0;
			T.Check("a key that is not there cannot be listened to, unless it may be made", NoticesKeyWatch.Begin(root, static () => { }) == null);
			using NoticesKeyWatch? k = NoticesKeyWatch.Begin(root, () => Interlocked.Increment(ref told), make: true, lost: () => Interlocked.Increment(ref lost));
			Registry.CurrentUser.CreateSubKey(root + @"\a").Dispose();
			bool heard = T.Until(() => Volatile.Read(ref told) > 0);
			Registry.CurrentUser.DeleteSubKeyTree(root);
			T.Check("... then it tells, also that it is gone", k != null && heard && T.Until(() => Volatile.Read(ref lost) == 1), $"{told} {lost}");
			int names = 0;
			using NoticesNamesWatch n = NoticesNamesWatch.Begin(root + @"\names", false, () => Interlocked.Increment(ref names));
			Registry.CurrentUser.CreateSubKey(root + @"\names").Dispose();
			bool at = T.Until(() => n.QaAt == root + @"\names");
			Registry.CurrentUser.DeleteSubKeyTree(root);
			T.Until(() => n.QaAt != root + @"\names");
			int before = Volatile.Read(ref names);
			Registry.CurrentUser.CreateSubKey(root + @"\names\new").Dispose();
			T.Check("... and the places with names are listened to again after they were thrown away", at && T.Until(() => Volatile.Read(ref names) > before && n.QaAt == root + @"\names"), n.QaAt.Length + "");
		}
		finally
		{
			Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false);
			using RegistryKey? above = Registry.CurrentUser.OpenSubKey(@"Software\Win81Layer.Test");
			if (above is { SubKeyCount: 0, ValueCount: 0 })
			{
				Registry.CurrentUser.DeleteSubKey(@"Software\Win81Layer.Test", throwOnMissingSubKey: false);
			}
		}
	}

	private static void OldOnes()
	{
		using (Pretend w = new Pretend())
		{
			w.Has("Zqx.A", banner: 1);
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			Sent old = w.Send("Zqx.A", W + " old", number: 100L);
			w.Go(3000.0);
			w.Go(3600000.0);
			Sent top = w.Send("Zqx.A", W + " top", number: 501L);
			w.Go(400.0);
			w.Delete(top);
			w.Go(5000.0);
			T.Check("the newest is taken back: one from long ago does not come again", w.Seen(p, old) == 1, w.Seen(p, old) + "");
			Time(e, p, NoticeGone.Hand);
			w.Go(1000.0);
			w.Lock(true);
			w.Go(7200000.0);
			w.Lock(false);
			w.Go(5000.0);
			T.Check("... nor after the PC was locked", p.Up.Count == 0 && e.Count.All == 0, $"{p.Up.Count} {e.Count.All}");
			// Windows has made its book anew: its numbers begin at 1
			w.Sql("delete from Notification;");
			w.Go(1000.0);
			Sent[] fresh = { w.Send("Zqx.A", W + " one", number: 1L), w.Send("Zqx.A", W + " two", number: 2L) };
			w.Go(1000.0);
			Sent third = w.Send("Zqx.A", W + " three", number: 3L);
			w.Go(1000.0);
			T.Check("a new book that begins at 1 again: all of them come", fresh.Append(third).All(x => w.Seen(p, x) == 1), string.Join(" ", fresh.Append(third).Select(x => w.Seen(p, x))));
		}
		using (Pretend w = new Pretend())
		{
			w.Has("Zqx.A", banner: 1);
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			w.Send("Zqx.A", W + " old", number: 100L);
			w.Go(3000.0);
			Sent top = w.Send("Zqx.A", W + " top", number: 501L);
			w.Go(3000.0);
			Time(e, p, NoticeGone.Hand);
			w.Go(1000.0);
			w.Lock(true);
			w.Go(60000.0);
			w.Delete(top);
			w.Lock(false);
			w.Go(5000.0);
			T.Check("nothing came while it was locked, and the newest was taken back: no card that says otherwise", p.Up.Count == 0 && e.Count.All == 0, $"{p.Up.Count} {e.Count.All}");
		}
	}

	private static void BusyBook()
	{
		foreach (int at in new[] { 2, 3 })
		{
			using Pretend w = new Pretend();
			w.Has("Zqx.A", banner: 1);
			(NoticesWatch e, _) = w.Begin();
			w.Send("Zqx.A", W + " first");
			w.Go(3000.0);
			e.Close();   // (dies: the notes stay, and nobody shows what comes)
			for (int i = 0; i < 3; i++)
			{
				w.Send("Zqx.A", W + " m" + i);
				w.Go(2000.0);
			}
			NoticesSwitch.Back();
			w.Go(5000.0);
			int first = w.Books;
			w.Opens = n => w.Instead = n == first + at ? NoticesBook.Found.Busy : null;
			(e, NoticesSample.Paper p) = w.Begin();
			w.Go(8000.0);
			T.Check($"3 that nobody has shown, and the book is busy at look {at} of the next start: one card says so", p.Up is [{ Kind: NoticeKind.Summary, Summary.Count: 3 }] && e.Count.All == 3 && e.State == NoticesState.Ours, $"{e.State} {p.Up.Count} {e.Count.All}");
		}
		foreach (int at in new[] { 1, 2 })
		{
			using Pretend w = new Pretend();
			w.Has("Zqx.A", banner: 1);
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			w.Go(1000.0);
			w.Lock(true);
			w.Go(1000.0);
			for (int i = 0; i < 5; i++)
			{
				w.Send("Zqx.A", W + " m" + i);
				w.Go(3000.0);
			}
			int first = w.Books;
			w.Opens = n => w.Instead = n == first + at ? NoticesBook.Found.Busy : null;
			w.Lock(false);
			w.Go(8000.0);
			T.Check($"... 5 while it was locked, and busy at look {at} after that", p.Up is [{ Kind: NoticeKind.Summary, Summary: { Why: NoticeHold.Locked, Count: 5 } }], $"{p.Up.Count} {p.Up.FirstOrDefault()?.Summary}");
		}
	}

	private static void MadeToHarm()
	{
		// addresses, put together out of everything that could mean something in one
		string[] bits = { "ms-appx:", "ms-appdata:", "file:", "//", "/", "\\", "..", "local", "temp", "C:", "%00", "%2e", ":", "@", "?", "#", "[", "]", "a", " ", "\u202e", "%", "|", "*", "localhost", "//?/", "\0", "1:2" };
		Random r = new Random(5);
		List<string> bad = new List<string>();
		for (int i = 0; i < 20000; i++)
		{
			string a = i == 0 ? "file://\u202e?" : bits[r.Next(3)] + string.Concat(Enumerable.Range(0, r.Next(1, 7)).Select(_ => bits[r.Next(bits.Length)]));
			try
			{
				NoticesStore.Local(a, i % 2 == 0 ? "Zqx.Plain" : "Zqx.App_8wekyb3d8bbwe!App");
			}
			catch (Exception ex)
			{
				bad.Add(ex.GetType().Name);
			}
		}
		T.Check("20000 made-up addresses: none gets through as a mistake", bad.Count == 0, string.Join(" ", bad.Distinct()));
		using (Pretend w = new Pretend())
		{
			foreach (string n in new[] { "Good", "Bad", "Worse" })
			{
				w.Has("Zqx." + n, banner: 1);
			}
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			Sent good = w.Send("Zqx.Good", W + " good");
			w.Go(1000.0);
			Sent b = w.Send("Zqx.Bad", W, xml: $"<toast><visual><binding template=\"ToastGeneric\"><text>{W} bad</text><image placement=\"appLogoOverride\" src=\"file://\u202e?\"/></binding></visual></toast>");
			w.Go(1000.0);
			T.Check("a picture with an address made to do harm: a card with its words", w.Seen(p, b) == 1 && p.Up.Find(u => u.Id == b.Id) is { Title: W + " bad", Face: null });
			// something nobody has thought of: here the question who opens such an address
			w.Scheme = static _ => throw new InvalidOperationException("zqx");
			Sent worse = w.Send("Zqx.Worse", W + " worse", attributes: "activationType=\"protocol\" launch=\"zqx:1\"");
			w.Go(1000.0);
			T.Check("one that cannot be read at all: a card that says whose it is", w.Seen(p, worse) == 1 && p.Up.Find(u => u.Id == worse.Id) is { Title: "", Name: "Worse" }, w.Seen(p, worse) + "");
			p.Open = true;
			e.ListOpened();
			w.Go(1000.0);
			T.Check("... and in the list none takes the others with it", e.List.Count == 3 && e.List.Any(i => i.Notice.Title == W + " good") && e.List.Any(i => i.Notice.Id == worse.Id), e.List.Count + "");
			e.ListClosed();
			p.Open = false;
			w.Scheme = null;
			w.Asked = static what => { if (what == "around") { throw new InvalidOperationException("zqx"); } };
			Sent c = w.Send("Zqx.Good", W + " unasked");
			w.Go(1000.0);
			T.Check("what holds just now cannot be asked: a card, without a sound", w.Seen(p, c) == 1 && p.Up.Find(u => u.Id == c.Id) is { Silent: true }, w.Seen(p, c) + "");
		}
	}

	private static void NothingKept()
	{
		using Pretend w = new Pretend();
		w.Has("Zqx.A", banner: 1);
		w.Has("Zqx.B", banner: 1);
		w.Kept.NoticesPrograms = "Zqx.A=list;ours;sound";
		(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
		for (int i = 0; i < 1500; i++)
		{
			w.Send("Zqx.A", W + " " + i, new string('x', 200));
			w.Go(20.0);
			if (i % 100 == 99)
			{
				w.Sql("delete from Notification where Id < " + (w.Next - 20L));
			}
		}
		w.Go(5000.0);
		T.Check("1500 for the list only: no text of them is kept", Sources(e) == 0 && p.Told.Count == 0, Sources(e) + "");
		Sent s = w.Send("Zqx.B", W + " card");
		w.Go(1000.0);
		int one = Sources(e);
		NoticeDone d = e.Open(p.Up[0]).Result;
		w.Go(10.0);
		T.Check("... that of a card as long as it stands", one == 1 && d == NoticeDone.Place && Sources(e) == 0 && w.Clicked[^1].Id == s.Id, $"{one} {Sources(e)}");
		p.Up.Clear();
		w.Scene = w.Scene with { Game = true };
		for (int i = 0; i < 20; i++)
		{
			w.Send("Zqx.B", W + " held " + i);
			w.Go(50.0);
		}
		w.Go(5000.0);
		T.Check("... and of what is held back none", Sources(e) == 0 && e.Missed is { Count: 20 }, Sources(e) + "");
		e.ListOpened();
		w.Go(100.0);
		int open = Sources(e);
		e.ListClosed();
		w.Go(100.0);
		T.Check("... only the open list has them", open > 0 && Sources(e) == 0, $"{open} {Sources(e)}");
	}

	// The launcher is ended in the middle of a write, after everything was given back.
	private static void AfterAKill()
	{
		using Pretend w = new Pretend();
		NoticesSwitch.Allow();
		w.Has("Zqx.A", banner: 1, sound: "zqx.wav");
		w.Has("Zqx.Off", banner: 0, sound: "");
		using ManualResetEventSlim at = new ManualResetEventSlim(false), on = new ManualResetEventSlim(false), at2 = new ManualResetEventSlim(false), on2 = new ManualResetEventSlim(false);
		NoticesSwitch.Step = delegate(string s)
		{
			if (s == "noted")
			{
				at.Set();
				on.Wait();
			}
			else if (s == "sound")
			{
				at2.Set();
				on2.Wait();
			}
		};
		Thread t = new Thread(static () => NoticesSwitch.Take("Zqx.A")) { IsBackground = true };
		t.Start();
		at.Wait();
		NoticesSwitch.Back();
		on.Set();
		at2.Wait();   // (both values are written, and its note is gone: here it is ended)
		bool silent = w.Value("Zqx.A", "ShowBanner") is 0 && w.Notes == 0;
		int n = NoticesSwitch.BackAfter();
		T.Check("ended after one more write: the second look gives it back", silent && n == 1 && w.On("Zqx.A") && w.Value("Zqx.A", "SoundFile") is "zqx.wav", $"{silent} {n} {w.Value("Zqx.A", "ShowBanner")}");
		T.Check("... and what the user has switched off stays so", w.Value("Zqx.Off", "ShowBanner") is 0 && NoticesSwitch.BackAfter() == 0);
		NoticesSwitch.Step = null;
		on2.Set();
		t.Join();
	}

	// A focus mode asks us for quiet; when the notifications go to Windows in the middle of it, Windows has to be quiet, and not any more when they come back.
	private static void QuietGoesWithThem()
	{
		WorkModes.Hands before = WorkModes.Do;
		ModeHands h = new ModeHands();
		using Pretend w = new Pretend();
		try
		{
			WorkModes.Do = h;
			w.Has("Zqx.A", banner: 1);
			(NoticesWatch e, _) = w.Begin();
			WorkModes.Start(WorkModes.Made.First(static m => m.Quiet).Id);
			T.Check("a mode that wants quiet leaves Windows alone", !h.Windows && h.Asked == 0 && w.Quieted is [true], $"{h.Asked} {w.Quieted.Count}");
			_ = e.UseOurs(false);
			w.Go(10.0);
			bool told = w.Quieted is [true, false];
			WorkModes.NoticesMoved();
			T.Check("... the notifications go to Windows: now Windows is quiet", told && h.Windows && h.Asked == 1, $"{told} {h.Windows}");
			WorkModes.NoticesMoved();
			_ = e.UseOurs(true);
			w.Go(10.0);
			WorkModes.NoticesMoved();
			T.Check("... and not any more when they are ours again", h.Asked == 1 && !h.Windows && w.Quieted is [true, false, true], $"{h.Asked} {h.Windows}");
			w.Lock(true);
			w.Go(1000.0);
			w.Lock(false);
			w.Go(1000.0);
			T.Check("... a locked PC changes nothing of it", w.Quieted.Count == 3, w.Quieted.Count + "");
			void Go(bool ours)
			{
				_ = e.UseOurs(ours);
				w.Go(10.0);
				WorkModes.NoticesMoved();
			}
			h.Later = new Queue<Action>();
			Go(false);
			Go(true);
			h.Later.Dequeue()();
			T.Check("... ours again before Windows has answered: it is not quiet for ever", !h.Windows && h.Later.Count == 0, h.Windows + "");
			Go(false);
			Go(true);
			Go(false);
			int asked = h.Later.Count;
			h.Later.Dequeue()();
			h.Later.Dequeue()();
			bool on = h.Windows;
			Go(true);
			T.Check("... nor when it was asked twice", asked == 2 && on && !h.Windows, $"{asked} {on} {h.Windows}");
		}
		finally
		{
			WorkModes.End();
			WorkModes.Do = before;
			WorkModes.QaForget();
		}
	}

	private sealed class ModeHands : WorkModes.Hands
	{
		internal bool Windows;   // Windows' own do not disturb

		internal int Asked;

		internal Queue<Action>? Later;   // its answers, when they are to wait

		internal override void Veil(int percent, bool allScreens) { }

		internal override void Cards(bool shown) { }

		internal override void Warm(int kelvin) { }

		internal override void Awake(bool on) { }

		internal override void Quiet(bool on, Action<string?> before)
		{
			if (NoticesWatch.LeavesWindowsQuiet)
			{
				before(null);
				return;
			}
			string? was = Windows ? null : "off";
			(Windows, Asked) = (true, Asked + 1);
			if (Later != null)
			{
				Later.Enqueue(() => before(was));
				return;
			}
			before(was);
		}

		internal override void QuietBack(string before) => Windows = false;

		internal override void Finish() { }

		internal override void PauseMusic() { }

		internal override void Sleep() { }

		internal override void Ring() { }

		internal override void Say(WorkModes.Word w, int ms) { }
	}

	// Which windows are not even asked whose they are.
	private static void GuardsAreLeftAlone()
	{
		HashSet<uint> named = new HashSet<uint> { 7u };
		string? File(uint pid) => pid switch { 7u => @"C:\Zqx\a.exe", 8u => @"C:\Program Files (x86)\Symantec\Zqx\new.exe", 9u => @"C:\Zqx\b.exe", _ => null };
		T.Check("the programs of the virus scanner are left alone: by name, by folder, and when Windows does not say", NoticesClick.IsGuard(7u, named, File) && NoticesClick.IsGuard(8u, named, File) && NoticesClick.IsGuard(10u, named, File) && !NoticesClick.IsGuard(9u, named, File));
		T.Check("... and Windows says it without the process being opened", ProcessPaths.Told((uint)Environment.ProcessId) is string me && me.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
	}
}
