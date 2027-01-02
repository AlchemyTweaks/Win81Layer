#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Win81Layer;

// The first notification of a program: on a made-up Windows that makes the key in the moment it decides, as the real one does.
internal static partial class NoticesDiagnostics
{
	private static void FirstOfAProgram()
	{
		// Nobody has heard of it: Windows makes its key, so this one is Windows', also when its banner waits behind others for half a minute.
		foreach ((string what, double reads, double shows) in new[] { ("at once", 41.0, 350.0), ("slowly", 88.0, 950.0), ("after half a minute in its queue", 60.0, 30000.0) })
		{
			using Pretend w = new Pretend();
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			w.Go(5000.0);
			Sent s = w.Send("Zqx.New", W, reads: reads, shows: shows);
			w.Go(91.0);
			T.Check($"the first of a program, Windows shows it {what}: both values stand at once", w.Value("Zqx.New", "ShowBanner") is 0 && w.Value("Zqx.New", "SoundFile") is "" && w.NoteOf("Zqx.New") == "-|-", w.NoteOf("Zqx.New") ?? "no note");
			w.Go(40000.0);
			T.Check("... once: in our list, without a card and without a word of ours", s.Windows && w.Seen(p, s) == 1 && p.Told.Count == 0 && e.Count.All == 1, $"Windows {s.Windows}, seen {w.Seen(p, s)}: {Last(w)}");
			T.Check("... nobody looks for Windows' banner or waits for it", w.AskedWindow == 0 && w.Waiting == 0, w.AskedWindow + " " + w.Waiting);
			Sent next = w.Send("Zqx.New", W + "2");
			w.Go(200.0);
			Notice? n = p.Up.Find(u => u.Id == next.Id);
			T.Check("... the next one is ours, with its sound", !next.Windows && n is { Silent: false }, next.Windows + "");
			NoticesWatch.End();
			T.Check("... and back: what Windows has made stays, and shows again", w.Notes == 0 && w.On("Zqx.New") && w.Value("Zqx.New", "ShowBanner") is 1 && w.Value("Zqx.New", "SoundFile") == null && w.Value("Zqx.New", "LastNotificationAddedTime") != null);
		}

		// Seen before it ever sent anything, at every place: its key is from us, so there is no first time.
		using (Pretend w = new Pretend())
		{
			w.Sql("insert into NotificationHandler(PrimaryId, HandlerType) values('Zqx.Book','app:desktop'),('Zqx_1!App','app:immersive'),('Symantec.Zqx','app:desktop'),('Zqx.Chosen','app:desktop')");
			w.Places[NoticesPlace.Tray].Add("NotifyIconGeneratedAumid_42");
			w.Places[NoticesPlace.Registered].AddRange(new[] { "Zqx.Registered", "Zqx.Book", "Zqx.Known" });
			w.Places[NoticesPlace.Menu].AddRange(new[] { "Zqx.Menu", @"{Zqx}\Some\Name.exe", "Microsoft.WindowsAlarms_1!App" });
			w.Has("Zqx.Known", banner: 1);
			w.Kept.NoticesPrograms = "Zqx.Chosen=banner;windows;sound";
			string before = w.Look();
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			string[] first = { "Zqx.Book", "Zqx_1!App", "NotifyIconGeneratedAumid_42", "Zqx.Registered", "Zqx.Menu", @"{Zqx}\Some\Name.exe" };
			T.Check("everybody who may send has a key from us before the first one", first.All(x => w.Value(x, "ShowBanner") is 0 && w.Value(x, "SoundFile") is "" && w.NoteOf(x) == "new|-") && w.NoteOf("Zqx.Known") == "1|-", string.Join(", ", first.Where(x => w.NoteOf(x) != "new|-")));
			T.Check("... but not those that stay with Windows", w.Key("Symantec.Zqx") == null && w.Key("Zqx.Chosen") == null && w.Key("Microsoft.WindowsAlarms_1!App") == null && w.Notes == first.Length + 1);
			IReadOnlyList<NoticeProgram> page = e.Programs().Result;
			T.Check("... and the page does not list them", !page.Any(x => first.Contains(x.Id)) && page.Any(static x => x.Id == "Zqx.Known"), page.Count + "");
			foreach (string x in first)
			{
				Sent s = w.Send(x, W + x);
				w.Go(150.0);
				Notice? n = p.Up.Find(u => u.Id == s.Id);
				T.Check($"the first one of {x}: ours, once, with its sound", !s.Windows && w.Seen(p, s) == 1 && n is { Silent: false }, Last(w));
				w.Go(3000.0);
			}
			T.Check("... from then on the page has them", e.Programs().Result.Count(x => first.Contains(x.Id)) == first.Length);
			_ = e.UseOurs(false);
			T.Check("... back: Windows uses these keys now, so they stay and show", w.Notes == 0 && first.All(x => w.Value(x, "ShowBanner") is 1 && w.Value(x, "SoundFile") == null), w.Notes + "");
			foreach (string x in first)
			{
				Registry.CurrentUser.DeleteSubKeyTree(w.Root + @"\Settings\" + x.Split('\\')[0], throwOnMissingSubKey: false);
			}
			w.Sql("delete from Notification");
			Task<bool> again = e.UseOurs(true);
			w.Go(10.0);
			int held = w.Notes;
			w.Lock(true);
			T.Check("a locked screen: nothing is left of those that never sent anything", again.Result && held == first.Length + 1 && w.Notes == 0 && Same(before, w.Look()), held + " " + Difference(before, w.Look()));
			w.Lock(false);
			w.Go(10.0);
			T.Check("... and unlocked they have their keys again", w.Notes == first.Length + 1 && e.State == NoticesState.Ours, w.Notes + " " + e.State);
			_ = e.UseOurs(false);
			T.Check("... the switch off: the same", w.Notes == 0 && Same(before, w.Look()), Difference(before, w.Look()));
		}

		// New while ours are on.
		using (Pretend w = new Pretend())
		{
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			w.Appears(NoticesPlace.Tray, "NotifyIconGeneratedAumid_77");
			Sent icon = w.Send("NotifyIconGeneratedAumid_77", W + " icon");
			w.Appears(NoticesPlace.Registered, "Zqx.Fresh");
			w.Go(50.0);
			Sent fresh = w.Send("Zqx.Fresh", W + " fresh");
			w.Appears(NoticesPlace.Menu, "Zqx.Entry");
			w.Appears(NoticesPlace.Menu, "Zqx.Entry");
			w.Go(2000.0);
			Sent entry = w.Send("Zqx.Entry", W + " entry");
			w.Go(150.0);
			T.Check("a new icon and its message in one breath, a program that registers itself, a new entry in the Start menu: ours from the first", new[] { icon, fresh, entry }.All(s => !s.Windows && w.Seen(p, s) == 1) && p.Told.Count(static t => t.Notice is { Silent: false }) == 3, Last(w));
			w.ToldNew!(NoticesPlace.Package, null);
			w.Go(700.0);
			w.Sql("insert into NotificationHandler(PrimaryId, HandlerType) values('Zqx_2!App','app:immersive')");
			bool early = w.Key("Zqx_2!App") != null;
			w.Go(400.0);
			bool there = w.NoteOf("Zqx_2!App") == "new|-";
			Sent pack = w.Send("Zqx_2!App", W + " package");
			w.Go(5000.0);
			T.Check("a package: its name is looked for in Windows' book a few times", !early && there && !pack.Windows && w.Seen(p, pack) == 1 && w.Waiting == 0, $"{early} {there} {w.Waiting}: {Last(w)}");
			w.Kept.NoticesPrograms = "Zqx.Left=banner;windows;sound";
			e.SetRule("Zqx.Left", new NoticeRule { By = NoticeOwner.Windows });
			w.Appears(NoticesPlace.Registered, "Zqx.Left");
			w.Appears(NoticesPlace.Registered, "Symantec.Zqx2");
			w.Has("Zqx.There", banner: 1);
			w.Appears(NoticesPlace.Registered, "Zqx.There");
			T.Check("... one that stays with Windows gets none, and one that has a key already is none", w.Key("Zqx.Left") == null && w.Key("Symantec.Zqx2") == null && w.NoteOf("Zqx.There") is null or "1|-");
			_ = e.UseOurs(false);
			T.Check("... while Windows shows them nobody listens", w.ToldNew == null && w.Told == null && w.Waiting == 0, w.Waiting + "");
			NoticesSwitch.Allow();
			Sent low = w.Send("Zqx.Late", W);
			w.Go(1000.0);
			T.Check("... and nothing is made", w.Key("Zqx.Late") is RegistryKey k && k.GetValue("ShowBanner") == null && low.Windows && w.Notes == 0);
		}

		// two new ones at once, and each of them only once
		using (Pretend w = new Pretend())
		{
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			Sent a = w.Send("Zqx.A", W + "a", reads: 60.0), b = w.Send("Zqx.B", W + "b", reads: 95.0, tells: 120.0);
			w.Go(20000.0);
			T.Check("two new programs at once: each exactly once", w.Seen(p, a) == 1 && w.Seen(p, b) == 1, $"{w.Seen(p, a)}, {w.Seen(p, b)}: {Last(w)}");
		}
		// another one wakes us before Windows has decided: the key is from us, so it is ours
		using (Pretend w = new Pretend())
		{
			w.Has("Zqx.Mail", banner: 1);
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			Sent other = w.Send("Zqx.Mail", W + " other");
			w.Go(70.0);
			Sent s = w.Send("Zqx.Quick", W + " quick", reads: 80.0, tells: 130.0);
			w.Go(20000.0);
			T.Check("read in Windows' book before Windows has decided: ours, once", !s.Windows && w.Seen(p, s) == 1 && w.Seen(p, other) == 1 && p.Told.Find(t => t.What == "show " + s.Id).Notice is { Silent: false }, $"Windows {s.Windows}, {w.Seen(p, s)}: {Last(w)}");
		}
		// written down nowhere: Windows shows nothing and tells nobody
		using (Pretend w = new Pretend())
		{
			w.Has("Zqx.Mail", banner: 1);
			(NoticesWatch e, NoticesSample.Paper p) = w.Begin();
			Sent s = w.Send("Zqx.Nowhere", W, nowhere: true);
			w.Go(60000.0);
			bool nothing = p.Told.Count == 0 && e.Count.All == 0;
			Sent other = w.Send("Zqx.Mail", W + "2");
			w.Go(3000.0);
			T.Check("a program that is written down nowhere: in the list when we look the next time, and no late card", nothing && !p.Told.Exists(t => t.What == "show " + s.Id) && w.Seen(p, other) == 1 && e.Count.All == 2, e.Count.All + ": " + Last(w));
		}
		// Windows makes the key between our look and our own
		using (Pretend w = new Pretend())
		{
			NoticesSwitch.Allow();
			NoticesSwitch.Step = s =>
			{
				if (s == "noted")
				{
					NoticesSwitch.Step = null;
					w.Has("Zqx.Race", banner: 1, sound: "ms-winsoundevent:Notification.IM");
				}
			};
			bool got = NoticesSwitch.Take("Zqx.Race", out bool made);
			string? note = w.NoteOf("Zqx.Race");
			NoticesSwitch.Back();
			T.Check("Windows was a moment faster: the note says what it had put there", got && !made && note == "1|=ms-winsoundevent:Notification.IM" && w.Value("Zqx.Race", "SoundFile") is "ms-winsoundevent:Notification.IM" && w.Value("Zqx.Race", "ShowBanner") is 1, note ?? "");
			NoticesSwitch.Allow();
			NoticesSwitch.Step = s =>
			{
				if (s == "noted")
				{
					NoticesSwitch.Step = null;
					w.Has("Zqx.Off", enabled: 0);
				}
			};
			T.Check("... and one that is off there is left alone", !NoticesSwitch.Take("Zqx.Off") && w.Notes == 0 && w.Value("Zqx.Off", "ShowBanner") == null);
			NoticesSwitch.Step = static s =>
			{
				if (s == "banner")
				{
					NoticesSwitch.Step = null;
					throw new InvalidOperationException();   // (as if the process had ended here)
				}
			};
			try
			{
				NoticesSwitch.Take(@"Zqx\Half\Way.exe");
			}
			catch (InvalidOperationException)
			{
			}
			bool half = w.Notes == 1 && w.Key(@"Zqx\Half\Way.exe") != null;
			NoticesSwitch.Back();
			T.Check("ended in the middle of making one: the next one takes it away, and what was made above it", half && w.Notes == 0 && w.Key("Zqx") == null);
		}

		// the very first time of all: one card, answered with "Go back"
		using (Pretend w = new Pretend())
		{
			NoticesSample.Paper p = new NoticesSample.Paper();
			Notices.Screen = p;
			w.Has("Zqx.Mail", banner: 1);
			NoticesWatch e = NoticesWatch.Begin(false, w);
			Notices.Engine = e;
			T.Check("a focus mode that begins with the launcher already leaves Windows' quiet alone", NoticesWatch.LeavesWindowsQuiet);
			T.Check("until the shell has answered nothing is taken", e.State == NoticesState.Waiting && w.Notes == 0 && w.On("Zqx.Mail"), e.State + "");
			w.Go(10.0);
			T.Check("the first time: one word about it", e.State == NoticesState.Ours && p.Up is [{ Kind: NoticeKind.Shell, Stays: true, Silent: true, Buttons.Count: 2 }] && NoticesSwitch.Number("Told") > 0L, e.State + ", up " + p.Up.Count);
			Task<NoticeDone> t = e.Open(p.Up[0], 1);
			w.Go(10.0);
			T.Check("... and Go back gives everything back", T.Until(() => t.IsCompleted) && t.Result == NoticeDone.Sent && e.State == NoticesState.Windows && w.Notes == 0 && w.On("Zqx.Mail") && !w.Kept.OwnNotices, t.Status + " " + e.State);
			Task<bool> again = e.UseOurs(true);
			w.Go(10.0);
			T.Check("... the switch takes them again, and it is not said twice", T.Until(() => again.IsCompleted) && again.Result && e.State == NoticesState.Ours && p.Up.Count == 0 && w.Notes == 1, e.State + "");
			Task<bool> off = e.UseOurs(false);
			T.Check("... and the way back is done before the call returns", w.Notes == 0 && w.On("Zqx.Mail") && off.Wait(1000) && off.Result);
		}
	}
}
