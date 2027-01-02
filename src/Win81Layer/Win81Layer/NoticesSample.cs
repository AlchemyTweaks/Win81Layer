#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace Win81Layer;

// Made-up notices, of every kind there is: for the tests, for the button "Show a sample" and for the screen while there is no engine.
// All names are invented. None of them can reach a program (Notice.MadeUp).
internal static class NoticesSample
{
	internal const string Chat = "chat", LongText = "long", Code = "code", Greek = "greek", Buttons = "buttons", Answer = "answer", Choice = "choice", Picture = "picture",
		Reminder = "reminder", Call = "call", Chat1 = "chat-1", Chat2 = "chat-2", Chat3 = "chat-3", Balloon = "balloon", Hostile = "hostile", Empty = "empty", Progress = "progress";

	private const string Talk = "Contoso.Talk", Mail = "Northwind.Mail_8wekyb3d8bbwe!Mail", Bank = "Fabrikam.Bank", Build = "Contoso.Build", Plan = "Northwind.Calendar", Cloud = "Fabrikam.Cloud";

	// All of them as they would have come, the oldest first and the newest at "now". Any thread; the pictures are frozen.
	internal static IReadOnlyList<Notice> All(DateTimeOffset? now = null)
	{
		DateTimeOffset end = now ?? DateTimeOffset.Now;
		Notice Of(string id, string program, string name, ImageSource? icon, string title, params string[] lines) => new Notice
		{
			Id = "sample:" + id, MadeUp = true, Program = program, ProgramName = name, Icon = icon, Title = title, Lines = lines,
			Way = NoticeWay.Place, Answers = true, CanRemind = true
		};
		ImageSource talk = Plate(0x7A5C9E, 0), mail = Plate(0x3F6FA8, 1), bank = Plate(0x3E7D57, 2), plan = Plate(0xA8503C, 1);
		NoticePicture mira = new NoticePicture(Portrait(0xC98F6B, 0x5A3B2E), Round: true, Words: "Mira"), team = new NoticePicture(Portrait(0x8FA38B, 0x38463A), Round: true, Words: "Harbour team");
		NoticeInput reply = new NoticeInput("reply", Hint: "Write an answer");
		Notice[] all =
		{
			Of(Empty, Cloud, "Fabrikam Cloud", null, "Everything is up to date"),
			Of(Balloon, "NotifyIconGeneratedAumid_1000000000000000001", "Old Backup", Plate(0x6B6B6B, 2), "Backup finished", "412 files were copied to the second drive.") with { Kind = NoticeKind.Balloon, Way = NoticeWay.Program, Answers = false, CanRemind = false },
			Of(LongText, Mail, "Northwind Mail", mail, "Minutes of the meeting about the new harbour and what each of us takes along until the next one",
				"Good morning everybody, here is what we agreed on. The drawings of the second pier go to the printer on Thursday, the numbers for the winter are checked once more before they are sent, and the list of guests stays open until the end of the week.",
				"Whoever wants to change something writes it below and not in a new letter, so that we find it again. The next meeting is on the ninth at ten, in the small room, because the large one is being painted. Please bring the keys.") with { From = "via harbour.example", Long = true, Sound = "Mail" },
			Of(Picture, "Fabrikam.Trails", "Fabrikam Trails", null, "Your walk is ready", "9.4 km along the coast, with 310 m up. Best before noon.") with { Picture = new NoticePicture(Landscape(), Hero: true, Words: "A coast in the evening") },
			Of(Greek, Mail, "Northwind Mail", mail, "Η παραλαβή σας είναι έτοιμη", "Το δέμα βρίσκεται στο κατάστημα της Παραλιακής και μπορείτε να το παραλάβετε μέχρι την Παρασκευή στις 20:30. Υπενθύμιση: χρειάζεται ταυτότητα.") with { Sound = "Mail" },
			Of(Buttons, Build, "Contoso Build", null, "Build 218 needs a decision", "All 1,204 checks passed. Should it go out now?") with
			{
				Buttons = new[] { new NoticeButton("Send it out", "yes", Tone: NoticeTone.Good), new NoticeButton("Stop it", "no", NoticeAct.Background, NoticeTone.Danger), new NoticeButton("Open the report", "https://build.example/218", NoticeAct.Link), new NoticeButton("Quiet for an hour", "mute", NoticeAct.Background, InMenu: true) }
			},
			Of(Progress, Cloud, "Fabrikam Cloud", null, "Copying to the cloud", "Holiday pictures") with { Silent = true, Progress = new NoticeProgress(0.62, "Copying ...", "holiday.zip", "31 of 50 files") },
			Of(Choice, Plan, "Northwind Calendar", plan, "Where do we meet?", "Planning of the week, tomorrow at 11:00") with
			{
				Inputs = new[] { new NoticeInput("room", "Room", Value: "small", Choices: new[] { new NoticeChoice("small", "Small room"), new NoticeChoice("large", "Large room"), new NoticeChoice("garden", "Garden"), new NoticeChoice("none", "On the screen only") }) },
				Buttons = new[] { new NoticeButton("Answer", "room", NoticeAct.Background), new NoticeButton("Not coming", "no", NoticeAct.Background) }
			},
			Of(Code, Bank, "Fabrikam Bank", bank, "Your sign-in code is 481 920", "It is good for 5 minutes. We never ask you for it on the telephone.") with { Code = "481 920" },
			Of(Reminder, Plan, "Northwind Calendar", plan, "Dentist", "15:30 to 16:15, Harbour Street 4") with
			{
				Scenario = NoticeScenario.Reminder, Stays = true, Sound = "Reminder",
				Inputs = new[] { new NoticeInput("snooze", Value: "10", Choices: new[] { new NoticeChoice("5", "5 minutes"), new NoticeChoice("10", "10 minutes"), new NoticeChoice("60", "1 hour") }) },
				Buttons = new[] { new NoticeButton("Snooze", "", NoticeAct.Snooze, Beside: "snooze"), new NoticeButton("Dismiss", "", NoticeAct.Dismiss) }
			},
			Of(Hostile, "x.y", new string('W', 90), null, "Donaudampfschifffahrts" + new string('m', 240), "\u202Eright to left\u202C \u200B" + new string('\u0301', 60) + " https://" + new string('a', 300) + ".example/ <b>not bold</b> & \uD83D\uDC69\u200D\uD83D\uDCBB" + new string('_', 200), "", "\t", "last line"),
			Of(Chat1, Talk, "Contoso Talk", talk, "Harbour team", "Jon: The boat is in.") with { Chat = "harbour", Face = team, Sound = "IM" },
			Of(Chat2, Talk, "Contoso Talk", talk, "Harbour team", "Jon: And it is smaller than we thought, so we have to take the other ropes.") with { Chat = "harbour", Face = team, Sound = "IM" },
			Of(Chat3, Talk, "Contoso Talk", talk, "Harbour team", "Mira: I bring them.") with { Chat = "harbour", Face = team, Sound = "IM" },
			Of(Call, Talk, "Contoso Talk", talk, "Mira", "Incoming call") with
			{
				Scenario = NoticeScenario.Call, Stays = true, Rings = true, Sound = "Looping.Call", Face = mira, CanRemind = false,
				Buttons = new[] { new NoticeButton("Decline", "no", NoticeAct.Background, NoticeTone.Danger), new NoticeButton("Answer", "yes", Tone: NoticeTone.Good) }
			},
			Of(Chat, Talk, "Contoso Talk", talk, "Mira", "Are you coming along tonight? We start at seven.") with { Chat = "mira", Face = mira, Sound = "IM" },
			Of(Answer, Talk, "Contoso Talk", talk, "Mira", "Shall I keep a seat for you?") with
			{
				Chat = "mira", Face = mira, Sound = "IM", Inputs = new[] { reply },
				Buttons = new[] { new NoticeButton("Send", "reply", NoticeAct.Background, Beside: "reply"), new NoticeButton("Yes, please", "yes", NoticeAct.Background) }
			}
		};
		return all.Select((n, i) => n with { When = end.AddMinutes((i - all.Length + 1) * 7) }).ToArray();
	}

	internal static Notice Of(string id) => All().First(n => n.Id == "sample:" + id) with { When = DateTimeOffset.Now };

	// The one of the button "Show a sample": every press is a new one.
	internal static Notice ForPage() => Of(Answer) with { Id = "sample:page:" + Guid.NewGuid().ToString("N"), Chat = "" };

	// --- an engine that is only in memory: the screen can be built and tested with it ---

	internal sealed class Engine : NoticesEngine
	{
		private readonly object _lock = new object();

		private readonly List<NoticeItem> _all = new List<NoticeItem>();   // the newest first

		private readonly List<NoticeItem> _cleared = new List<NoticeItem>();

		private readonly Dictionary<string, NoticeRule> _rules = new Dictionary<string, NoticeRule>();

		private readonly Dictionary<string, NoticeMuted> _muted = new Dictionary<string, NoticeMuted>();

		private readonly HashSet<string> _through = new HashSet<string>();

		private DateTimeOffset _until;

		private volatile NoticesState _state = NoticesState.Ours;

		private volatile NoticeQuiet _quiet = NoticeQuiet.No;

		// What was asked of it, in order: "gone sample:chat Time".
		internal readonly List<string> Asked = new List<string>();

		internal NoticeDone Answer = NoticeDone.Place;   // what the next click gives

		internal Engine(IEnumerable<Notice>? kept = null) => _all.AddRange((kept ?? All()).Reverse().Select(static n => new NoticeItem(n, false)));

		// As if it came from Windows: into the list, and to the screen.
		internal void Comes(Notice n, Action<NoticeTaken>? taken = null)
		{
			Change("comes " + n.Id, () => _all.Insert(0, new NoticeItem(n, false)));
			Notices.Show(n, taken);
		}

		private void Change(string what, Action? does = null)
		{
			lock (_lock)
			{
				Asked.Add(what);
				does?.Invoke();
			}
			Notices.Tell();
		}

		private T Read<T>(Func<T> what)
		{
			lock (_lock)
			{
				return what();
			}
		}

		private void See(Func<NoticeItem, bool> which)
		{
			for (int i = 0; i < _all.Count; i++)
			{
				if (which(_all[i]))
				{
					_all[i] = _all[i] with { Seen = true };
				}
			}
		}

		internal override NoticesState State => _state;

		internal override Task<bool> UseOurs(bool on)
		{
			_state = on ? NoticesState.Ours : NoticesState.Windows;
			Change("ours " + on);
			if (!on)
			{
				Notices.TakeAllAway();
			}
			return Task.FromResult(true);
		}

		internal override void Drawn(Notice n) => Read<object?>(() => { Asked.Add("drawn " + n.Id); return null; });

		internal override void Gone(Notice n, NoticeGone why) => Change("gone " + n.Id + " " + why, () => { if (why is NoticeGone.Time or NoticeGone.Hand) { See(i => i.Notice.Id == n.Id); } });

		protected override Task<NoticeDone> Opening(Notice n, int button, IReadOnlyDictionary<string, string> answers)
		{
			Change("open " + n.Id + " " + button + " " + answers.Count, () => { if (Answer != NoticeDone.Failed) { _all.RemoveAll(i => i.Notice.Id == n.Id); } });
			return Task.FromResult(Answer);
		}

		internal override Task<bool> Remind(Notice n, DateTimeOffset at)
		{
			Change("remind " + n.Id, () => _all.RemoveAll(i => i.Notice.Id == n.Id));
			return Task.FromResult(n.CanRemind);
		}

		internal override IReadOnlyList<NoticeItem> List => Read(() => _all.ToArray());

		internal override void ListOpened() => Change("list opened", () => See(static _ => true));

		internal override void ListClosed() => Change("list closed", _cleared.Clear);

		internal override void Clear(IReadOnlyList<string>? ids) => Change("clear " + (ids?.Count.ToString() ?? "all"), delegate
		{
			NoticeItem[] some = _all.Where(i => ids == null || ids.Contains(i.Notice.Id)).ToArray();
			_all.RemoveAll(some.Contains);
			_cleared.AddRange(some);
			_until = DateTimeOffset.Now.AddSeconds(10.0);
		});

		internal override NoticeCleared? Cleared => Read(() => _cleared.Count == 0 ? null : new NoticeCleared(_cleared.Count, _until));

		internal override void Undo() => Change("undo", delegate
		{
			_all.AddRange(_cleared);
			_cleared.Clear();
			_all.Sort(static (a, b) => b.Notice.When.CompareTo(a.Notice.When));
		});

		internal override void Remove(string id) => Change("remove " + id, () => _all.RemoveAll(i => i.Notice.Id == id));

		internal override NoticeQuiet Quiet => _quiet;

		internal override void SetQuiet(bool on, DateTimeOffset? until = null)
		{
			_quiet = on ? new NoticeQuiet(NoticeHold.Quiet, until) : NoticeQuiet.No;
			Change("quiet " + on);
		}

		internal override NoticeCount Count => Read(delegate
		{
			NoticeShare[] by = _all.Where(static i => !i.Seen).GroupBy(static i => i.Notice.Program).Select(static g => new NoticeShare(g.Key, g.First().Notice.Name, g.Sum(static i => i.Notice.Count))).ToArray();
			return new NoticeCount(by.Sum(static s => s.Count), by);
		});

		internal override void Mute(Notice n, DateTimeOffset? until) => Change("mute " + n.Id, () => _muted[n.Chat] = new NoticeMuted(n.Chat, n.Program, n.Title, until));

		internal override void Unmute(string key) => Change("unmute", () => _muted.Remove(key));

		internal override IReadOnlyList<NoticeMuted> Muted => Read(() => _muted.Values.ToArray());

		internal override void LetThrough(string program, bool on) => Change("through " + program + " " + on, () => _ = on ? _through.Add(program) : _through.Remove(program));

		internal override bool LetsThrough(string program) => Read(() => _through.Contains(program));

		internal override NoticeWho Who(string program)
		{
			NoticeRule? r = Read(() => _rules.GetValueOrDefault(program));
			return _state != NoticesState.Ours ? new NoticeWho(NoticeOwner.Windows, NoticeWhy.NotNow) : r?.By is NoticeOwner by ? new NoticeWho(by, NoticeWhy.Chosen)
				: program == Cloud ? new NoticeWho(NoticeOwner.Windows, NoticeWhy.Live) : new NoticeWho(NoticeOwner.Ours);
		}

		internal override Task<IReadOnlyList<NoticeProgram>> Programs() => Task.FromResult<IReadOnlyList<NoticeProgram>>(All().GroupBy(static n => n.Program)
			.Select(g => new NoticeProgram(g.Key, g.First().Name, g.First().Icon, Who(g.Key), Read(() => _rules.GetValueOrDefault(g.Key)) ?? new NoticeRule(), g.Max(static n => n.When)))
			.Append(new NoticeProgram("Contoso.Defence", "Contoso Defence", null, new NoticeWho(NoticeOwner.Windows, NoticeWhy.Fixed), new NoticeRule(), null))
			.Append(new NoticeProgram("Fabrikam.Shop", "Fabrikam Shop", null, new NoticeWho(NoticeOwner.Nobody, NoticeWhy.OffInWindows), new NoticeRule(), null))
			.OrderBy(static p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToArray());

		internal override void SetRule(string program, NoticeRule rule) => Change("rule " + program, () => _rules[program] = rule);
	}

	// --- and a screen that only writes down what it is told: for the engine ---

	internal sealed class Paper : NoticesScreen
	{
		internal readonly List<(string What, Notice? Notice, long At)> Told = new List<(string, Notice?, long)>();   // (read on the screen thread only)

		internal readonly List<Notice> Up = new List<Notice>();   // what stands there

		internal Func<Notice, NoticeTaken>? Takes;   // in place of a card: a full screen, a mistake

		internal bool Open;

		private NoticeTaken Say(string what, Notice? n, NoticeTaken t)
		{
			Told.Add((what + (n == null ? "" : " " + n.Id), n, Environment.TickCount64));
			Notices.CardsUp = Up.Count > 0;
			if (t is NoticeTaken.Card or NoticeTaken.InPlace && n != null)
			{
				Notices.Engine.Drawn(n);
			}
			return t;
		}

		internal override NoticeTaken Show(Notice n)
		{
			NoticeTaken t = Takes?.Invoke(n) ?? (Open ? NoticeTaken.List : NoticeTaken.Card);
			int at = Up.FindIndex(u => u.Id == n.Id || (n.Chat.Length > 0 && u.Chat == n.Chat && u.Program == n.Program));
			if (t == NoticeTaken.Card && at >= 0)
			{
				(Up[at], t) = (n, NoticeTaken.InPlace);
			}
			else if (t == NoticeTaken.Card)
			{
				Up.Add(n);
			}
			return Say("show", n, t);
		}

		internal override NoticeTaken Update(string id, Notice n)
		{
			int at = Up.FindIndex(u => u.Id == id);
			if (at >= 0)
			{
				Up[at] = n;
			}
			return Say("update", n, at >= 0 ? NoticeTaken.InPlace : NoticeTaken.List);
		}

		internal override void TakeAway(string id)
		{
			Up.RemoveAll(u => u.Id == id);
			Say("away " + id, null, NoticeTaken.InPlace);
		}

		internal override void TakeAllAway()
		{
			Up.Clear();
			Say("all away", null, NoticeTaken.InPlace);
		}

		internal override void UserIsBack() => Say("back", null, NoticeTaken.InPlace);

		internal override bool ListOpen => Open;
	}

	// --- pictures, drawn here so that no file is needed ---

	private static ImageSource Frozen(Action<DrawingContext> draws, double width, double height)
	{
		DrawingGroup g = new DrawingGroup();
		using (DrawingContext dc = g.Open())
		{
			dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, width, height));   // (the whole size, also where nothing is drawn)
			draws(dc);
		}
		DrawingImage i = new DrawingImage(g);
		i.Freeze();
		return i;
	}

	private static SolidColorBrush Plain(int rgb, double strength = 1.0)
	{
		SolidColorBrush b = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255.0 * strength), (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
		b.Freeze();
		return b;
	}

	// A program's icon: a round plate with a speech bubble, an envelope or a shield of the simplest form.
	private static ImageSource Plate(int colour, int form) => Frozen(dc =>
	{
		dc.DrawRoundedRectangle(Plain(colour), null, new Rect(2.0, 2.0, 60.0, 60.0), 14.0, 14.0);
		Brush white = Plain(0xFFFFFF, 0.94);
		Pen line = new Pen(Plain(colour), 3.0) { LineJoin = PenLineJoin.Round };
		if (form == 0)
		{
			dc.DrawRoundedRectangle(white, null, new Rect(15.0, 18.0, 34.0, 23.0), 9.0, 9.0);
			dc.DrawGeometry(white, null, Geometry.Parse("M 22,38 L 22,49 L 33,39 Z"));
		}
		else if (form == 1)
		{
			dc.DrawRoundedRectangle(white, null, new Rect(14.0, 20.0, 36.0, 25.0), 4.0, 4.0);
			dc.DrawGeometry(null, line, Geometry.Parse("M 15,23 L 32,35 L 49,23"));
		}
		else
		{
			dc.DrawGeometry(white, null, Geometry.Parse("M 32,14 L 47,20 C 47,36 41,45 32,50 C 23,45 17,36 17,20 Z"));
		}
	}, 64.0, 64.0);

	private static ImageSource Portrait(int light, int dark) => Frozen(dc =>
	{
		dc.DrawRectangle(Plain(light), null, new Rect(0.0, 0.0, 96.0, 96.0));
		dc.PushClip(new RectangleGeometry(new Rect(0.0, 0.0, 96.0, 96.0)));
		dc.DrawEllipse(Plain(dark), null, new Point(48.0, 39.0), 17.0, 19.0);
		dc.DrawEllipse(Plain(dark), null, new Point(48.0, 96.0), 34.0, 31.0);
		dc.Pop();
	}, 96.0, 96.0);

	private static ImageSource Landscape() => Frozen(static dc =>
	{
		dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xE8, 0xB4, 0x86), Color.FromRgb(0x8A, 0x5A, 0x50), 90.0), null, new Rect(0.0, 0.0, 728.0, 360.0));
		dc.DrawEllipse(Plain(0xFFE7C4), null, new Point(520.0, 150.0), 34.0, 34.0);
		dc.DrawGeometry(Plain(0x5C4A4A), null, Geometry.Parse("M 0,230 C 120,150 220,170 330,220 C 440,265 600,190 728,225 L 728,360 L 0,360 Z"));
		dc.DrawGeometry(Plain(0x33302F), null, Geometry.Parse("M 0,290 C 160,240 300,300 430,300 C 560,300 640,270 728,285 L 728,360 L 0,360 Z"));
	}, 728.0, 360.0);
}
