#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Win81Layer;

// The page "Notifications": who shows them, when they are quiet, and what every program may do. What changes who shows them, quiet,
// rules and mute goes through the engine; the plain choices are settings that it reads.
public sealed partial class PcSettingsWindow
{
	private string _noticesSeen = "", _noticesNote = "";

	private bool _noticesBusy;

	private static NoticesEngine Say => Notices.Engine;

	internal static bool NoticesOurs => Say.State != NoticesState.Windows;

	private ScrollViewer? _noticesPage;

	private static string NoticesSignature() => Say.State + "|" + Say.Quiet.Why + "|" + Say.Quiet.Until + "|" + string.Join("|", Say.Muted.Select(static m => m.Key));

	// The page follows what happens elsewhere: the switch in the list, an hour that is over, a service that stopped.
	private ScrollViewer FollowNotices(ScrollViewer sv)
	{
		_noticesSeen = NoticesSignature();
		void Changed()
		{
			if (!_closed && ReferenceEquals(_noticesPage, sv) && !_noticesBusy && _noticesSeen != NoticesSignature() && _current.StartsWith("notifications", StringComparison.Ordinal))
			{
				RebuildCurrentPage();
			}
		}
		// (the page before leaves later than this one comes, while it fades away. Each has an ear of its own, as Changed knows its page:
		// it takes away its own and not this one's)
		sv.Loaded += delegate { _noticesPage = sv; Notices.Changed -= Changed; Notices.Changed += Changed; };
		sv.Unloaded += delegate
		{
			Notices.Changed -= Changed;
			if (ReferenceEquals(_noticesPage, sv))
			{
				_noticesPage = null;
			}
		};
		return sv;
	}

	private ScrollViewer NotificationsPage()
	{
		Pg pg = new Pg(this, "notifications");
		AppSettings s = SettingsStore.Load();
		ISettingsWorld w = SettingsWorld.Current;
		bool ours = NoticesOurs;
		// what only means something while ours are on stands grey, not away
		FrameworkElement Mine(FrameworkElement row)
		{
			if (!ours)
			{
				row.IsEnabled = false;
				row.Opacity = 0.45;
			}
			return row;
		}

		pg.Header("Who shows them");
		FrameworkElement owner = SegmentedRow("notifications.owner", new[] { Brand.Name, "Windows" }, ours ? 0 : 1, i => ChangeOwner(i == 0), "In your style, with a list at the clock. Calls, alarms and security questions always stay with Windows. You can go back at any time, at once.");
		pg.Add(owner);
		(string line, string? button) = _noticesNote.Length > 0 ? (_noticesNote, null) : NoticesLine(Say.State);
		_noticesNote = "";
		if (line.Length > 0)
		{
			pg.Add(CustomRow("notifications.line", NoticesLineRow(line, button)));
		}
		pg.Add(Mine(ButtonRow("notifications.sample", "Show", () => Notices.Show(NoticesSample.ForPage()), "One message with an answer field. It is not sent anywhere")));

		pg.Header("When it is quiet");
		NoticeQuiet quiet = Say.Quiet;
		pg.Add(Mine(ToggleRow("notifications.quiet", quiet.Why == NoticeHold.Quiet, on => Say.SetQuiet(on), "No banners and no sound. Everything waits in the list.", secondary: quiet.Why is NoticeHold.None or NoticeHold.Quiet ? null : NoticesList.QuietWords(quiet))));
		if (quiet.Why == NoticeHold.Quiet)
		{
			DateTimeOffset now = DateTimeOffset.Now;
			List<string> ends = new List<string> { "Until I turn it off", "For an hour", "Until tomorrow" };
			if (quiet.Until is { } until)
			{
				ends.Insert(0, "Until " + NoticesTime.Clock(until));
			}
			int more = ends.Count - 3;
			pg.Add(Mine(ChoiceRow("notifications.quietend", ends.ToArray(), 0, delegate(int i)
			{
				if (i >= more)
				{
					Say.SetQuiet(true, (i - more) switch { 1 => now.AddHours(1.0), 2 => NoticesTime.At(now, 1, 8), _ => null });
				}
			})));
		}
		(string from, string to) = NoticesHours(s.NoticesHours);
		pg.Add(Mine(ToggleRow("notifications.hours", from.Length > 0, delegate(bool on)
		{
			SetNotices(x => x.NoticesHours = on ? "23:00-08:00" : "");
			RebuildCurrentPage();
		}, secondary: from.Length > 0 ? null : "Every day, by itself")));
		if (from.Length > 0)
		{
			pg.Add(Mine(HourRow("notifications.hoursfrom", from, v => SetNotices(x => x.NoticesHours = v + "-" + NoticesHours(x.NoticesHours).To))));
			pg.Add(Mine(HourRow("notifications.hoursto", to, v => SetNotices(x => x.NoticesHours = NoticesHours(x.NoticesHours).From + "-" + v))));
		}
		int through = s.NoticesThrough.Split('|', StringSplitOptions.RemoveEmptyEntries).Length;
		pg.Add(Mine(DrillRow("notifications.through", through == 0 ? "Nobody yet" : through == 1 ? "1 program" : through + " programs", () => Navigate("notifications/through", null, push: true))));

		pg.Header("How they come");
		pg.Add(Mine(DrillRow("notifications.programs", null, () => Navigate("notifications/programs", null, push: true), "Banner, only the list, or off, for each program")));
		int? seconds = w.SpiGet(0x2016);
		pg.Add(DrillRow("notifications.duration", seconds == null ? null : seconds.Value + " seconds", delegate { Navigate("accessibility", "access.duration", push: true); }, ours ? "Longer texts stay a little longer" : null));
		pg.Add(Mine(ToggleRow("notifications.sound", s.NoticesSound, on => SetNotices(x => x.NoticesSound = on), secondary: "The sound of the style, or the one a program brings")));
		pg.Add(Mine(ToggleRow("notifications.recordings", s.NoticesInRecordings, on => SetNotices(x => x.NoticesInRecordings = on), "Off: you see them, a recording, a shared screen or a screenshot does not.")));
		pg.Add(Mine(DrillRow("notifications.more", null, () => Navigate("notifications/more", null, push: true))));

		if (!ours)
		{
			pg.Header("In Windows");
			FrameworkElement state = InfoRow("notifications.state", null);
			pg.Add(state);
			ReadAsync(w.ReadToastsEnabled, delegate(bool on) { SetInfo(state, on ? "On" : "Off"); });
			pg.Add(ButtonRow("notifications.center", "Open", delegate
			{
				bool sent = false;
				try
				{
					sent = w.SendChord(91, 78);
				}
				catch (Exception ex)
				{
					Logger.Log("PC settings: Win+N: " + ex.Message);
				}
				if (!sent)
				{
					SettingsLink.Open(LinkSpec.Page("ms-settings:notifications"), _caps);
				}
			}, "Win+N"));
		}
		pg.Card();
		pg.Add(LinkRow("notifications.settings", ours ? "While ours are on, banners are shown there as off. Change them here" : "Apps, senders and Do not disturb"));
		return FollowNotices(pg.Done());
	}

	private static void SetNotices(Action<AppSettings> change)
	{
		HubSettings.Update(change);
		Notices.Tell();
		NoticesWatch.Woke();   // (quiet hours hold from this moment on, and not from the next notice)
	}

	internal static (string From, string To) NoticesHours(string hours)
	{
		string[] p = hours.Split('-');
		return p.Length == 2 && p[0].Length == 5 && p[1].Length == 5 ? (p[0], p[1]) : ("", "");
	}

	// What is not as the switch says, in one line, and what can be done about it.
	internal static (string Words, string? Button) NoticesLine(NoticesState state) => state switch
	{
		NoticesState.OffInWindows => ("Notifications are off in Windows, so there is nothing to show.", "Open Windows' settings"),
		NoticesState.Failed => ("Windows shows your notifications. Ours could not start.", "Try again"),
		NoticesState.Unknown => ("Windows keeps its notifications in a way we do not know yet, so it goes on showing them. Nothing was changed.", "Try again"),
		NoticesState.Late => ("A service of Windows began anew. Until you sign in again, notifications come a little late.", null),
		NoticesState.Waiting => ("Windows shows them for the moment. Ours come back by themselves.", null),
		_ => ("", null)
	};

	private UIElement NoticesLineRow(string words, string? button)
	{
		DockPanel d = new DockPanel();
		if (button != null)
		{
			Button b = HubButton(button, delegate
			{
				if (button == "Try again")
				{
					ChangeOwner(true);
				}
				else
				{
					SettingsLink.Open(LinkSpec.Page("ms-settings:notifications"), _caps);
				}
			});
			(b.Margin, b.VerticalAlignment) = (new Thickness(16.0, 0.0, 0.0, 0.0), VerticalAlignment.Center);
			DockPanel.SetDock(b, Dock.Right);
			d.Children.Add(b);
		}
		TextBlock t = new TextBlock { Text = words, TextWrapping = TextWrapping.Wrap, FontFamily = SegoeUi, FontSize = 13.0, Foreground = _pal.Ink2, VerticalAlignment = VerticalAlignment.Center };
		d.Children.Add(t);
		return d;
	}

	// The switch: at once, without a new start. What Windows had is given back exactly by the engine.
	private async void ChangeOwner(bool ours)
	{
		if (_noticesBusy)
		{
			return;
		}
		_noticesBusy = true;
		bool done;
		try
		{
			done = await Say.UseOurs(ours);
		}
		catch (Exception ex)
		{
			Logger.Log("Notices: switch: " + ex.GetType().Name);
			done = false;
		}
		_noticesBusy = false;
		_noticesNote = done ? ours ? "" : "Windows shows your notifications again." : ours && Say.State == NoticesState.Windows ? "That did not work. Windows goes on showing them, and nothing was changed." : "";   // (else the page says itself why they wait)
		if (_current.StartsWith("notifications", StringComparison.Ordinal))
		{
			RebuildCurrentPage();
		}
	}

	// ===== Programs =====

	private string _noticesProgram = "";   // the one that is unfolded

	private static readonly string[] NoticePlaces = { "Banner and list", "Banner stays until you close it", "Only the list", "Off" };

	// Ours, or it would be if Windows had not all of them at the moment.
	private static bool ByUs(NoticeWho who) => who.By == NoticeOwner.Ours || who.Why == NoticeWhy.NotNow;

	// Why a program is left to Windows, in words.
	internal static string NoticesWhy(NoticeWho who) => who.By switch
	{
		NoticeOwner.Ours => "",
		NoticeOwner.Nobody => "Off in Windows",
		_ => who.Why switch
		{
			NoticeWhy.Chosen => "Shown by Windows: you chose it",
			NoticeWhy.Fixed => "Always shown by Windows",
			NoticeWhy.Rings => "Shown by Windows: it rings",
			NoticeWhy.Live => "Shown by Windows: it has a bar that moves",
			NoticeWhy.NeedsAnswer => "Shown by Windows: it needs an answer we cannot give",
			NoticeWhy.QuietInWindows => "Only the list: its banner is off in Windows",
			NoticeWhy.Unclear => "Shown by Windows: we do not know how it is set there",
			NoticeWhy.NotNow => "Shown by Windows for the moment",
			_ => "Shown by Windows"
		}
	};

	private ScrollViewer NoticesProgramsPage()
	{
		Pg pg = new Pg(this, "notifications/programs");
		pg.Header("Programs");
		FrameworkElement wait = NoticesNote("Looking for programs that send notifications...");
		pg.Add(wait);
		ScrollViewer sv = FollowNotices(pg.Done());
		FillPrograms(pg, wait, through: false);
		return sv;
	}

	private ScrollViewer NoticesThroughPage()
	{
		Pg pg = new Pg(this, "notifications/through");
		pg.Header("May speak when it is quiet");
		FrameworkElement wait = NoticesNote("Looking for programs that send notifications...");
		pg.Add(wait);
		ScrollViewer sv = FollowNotices(pg.Done());
		FillPrograms(pg, wait, through: true);
		return sv;
	}

	private async void FillPrograms(Pg pg, FrameworkElement wait, bool through)
	{
		int gen = _buildGen;
		_noticesLook = null;   // (the style may be another one by now)
		IReadOnlyList<NoticeProgram> all;
		try
		{
			all = await Say.Programs();
		}
		catch (Exception ex)
		{
			Logger.Log("Notices: programs: " + ex.GetType().Name);
			all = Array.Empty<NoticeProgram>();
		}
		if (gen != _buildGen)
		{
			return;   // (another page is here by now)
		}
		if (wait.Parent is Panel p)
		{
			p.Children.Remove(wait);
		}
		if (all.Count == 0)
		{
			pg.Add(NoticesNote("No program has sent a notification yet."));
			return;
		}
		foreach (NoticeProgram one in all.Where(x => !through || ByUs(x.Who)).OrderByDescending(static x => x.Last ?? DateTimeOffset.MinValue).ThenBy(static x => x.Name, StringComparer.CurrentCultureIgnoreCase))
		{
			if (through)
			{
				FrameworkElement t = ToggleRow("notifications.through:" + one.Id, Say.LetsThrough(one.Id), on => Say.LetThrough(one.Id, on), title: NoticesWords.Clean(one.Name));
				Signed(t, one);
				pg.Add(t);
				continue;
			}
			bool open = _noticesProgram == one.Id;
			string why = NoticesWhy(one.Who);
			FrameworkElement row = DrillRow("notifications.program:" + one.Id, one.Who.By == NoticeOwner.Ours ? NoticePlaces[(int)one.Rule.Place] is { Length: < 22 } place ? place : "Banner stays" : one.Who.By == NoticeOwner.Nobody ? "Off in Windows" : "Windows", delegate
			{
				_noticesProgram = open ? "" : one.Id;
				RebuildCurrentPage();
			}, null, NoticesWords.Clean(one.Name));
			Signed(row, one);
			pg.Add(row);
			if (!open)
			{
				continue;
			}
			PointDown(row);
			if (why.Length > 0)
			{
				pg.Add(NoticesNote(why + "."));
			}
			void Rule(NoticeRule rule)
			{
				Say.SetRule(one.Id, rule);
				RebuildCurrentPage();
			}
			if (one.Who is { By: NoticeOwner.Nobody } or { Why: NoticeWhy.QuietInWindows })
			{
				pg.Add(ButtonRow("notifications.inwindows:" + one.Id, "Open Windows' settings", () => SettingsLink.Open(LinkSpec.Page("ms-settings:notifications"), _caps), title: "Change it in Windows"));
			}
			if (one.Who.By == NoticeOwner.Nobody || one.Who.Why == NoticeWhy.Fixed)
			{
				continue;
			}
			pg.Add(SegmentedRow("notifications.by:" + one.Id, new[] { "Ours", "Windows" }, ByUs(one.Who) ? 0 : 1, i => Rule(one.Rule with { By = i == 0 ? NoticeOwner.Ours : NoticeOwner.Windows }), title: "Shown by"));
			if (one.Who.By != NoticeOwner.Ours)
			{
				continue;
			}
			pg.Add(ChoiceRow("notifications.place:" + one.Id, NoticePlaces, (int)one.Rule.Place, i => Rule(one.Rule with { Place = (NoticePlace)i }), title: "How it comes", width: 240.0));
			if (one.Rule.Place is NoticePlace.Banner or NoticePlace.BannerStays)
			{
				pg.Add(ToggleRow("notifications.psound:" + one.Id, one.Rule.Sound, on => Rule(one.Rule with { Sound = on }), title: "Sound"));
			}
			pg.Add(ToggleRow("notifications.phide:" + one.Id, one.Rule.Hide, on => Rule(one.Rule with { Hide = on }), title: "Hide the words", secondary: "They show when the pointer is on them"));
		}
		if (through)
		{
			pg.Footnote("You can also choose it from the menu of a notification.");
		}
		else if (all.Any(static x => x.Who is { By: NoticeOwner.Windows, Why: NoticeWhy.Rings or NoticeWhy.Live or NoticeWhy.NeedsAnswer or NoticeWhy.Unclear }))
		{
			pg.Footnote("Some programs are shown by Windows, because their notifications ring, or need an answer we cannot give.");
		}
	}

	// A line of words in a group, as far from its edges at all four sides as the rows are.
	private FrameworkElement NoticesNote(string text)
	{
		TextBlock t = InlineNote(text);
		t.Margin = default;
		return CustomRow(null, t, new Thickness(12.0, 11.0, 12.0, 11.0));
	}

	private NoticesLook? _noticesLook;

	// A program's own sign before its name, or its first letter as on a card; a very long name ends in dots.
	private void Signed(FrameworkElement row, NoticeProgram of)
	{
		if (Words(row) is not StackPanel line)
		{
			return;
		}
		if (line.Children[0] is TextBlock name)
		{
			(name.MaxWidth, name.TextTrimming) = (320.0, TextTrimming.CharacterEllipsis);
		}
		NoticesLook l = _noticesLook ??= new NoticesLook(ShellStyle.Now, false, list: true);
		NoticesDraws sign = new NoticesDraws { Width = 16.0, Height = 16.0, Margin = new Thickness(0.0, 0.0, 10.0, 0.0), VerticalAlignment = VerticalAlignment.Center };
		sign.What.Add(dc => NoticesCard.Icon(dc, l, of.Icon, NoticesWords.Clean(of.Name), false, new Rect(0.0, 0.0, 16.0, 16.0)));
		line.Children.Insert(0, sign);
	}

	private static StackPanel? Words(DependencyObject at)
	{
		foreach (object o in LogicalTreeHelper.GetChildren(at))
		{
			if (o is StackPanel { Orientation: Orientation.Horizontal } line && line.Children.Count > 0 && line.Children[0] is TextBlock && line.IsHitTestVisible)
			{
				return line;
			}
			if (o is DependencyObject d && Words(d) is StackPanel found)
			{
				return found;
			}
		}
		return null;
	}

	private static void PointDown(DependencyObject at)
	{
		foreach (object o in LogicalTreeHelper.GetChildren(at))
		{
			if (o is System.Windows.Shapes.Path p)
			{
				(p.RenderTransformOrigin, p.RenderTransform) = (new Point(0.5, 0.5), new RotateTransform(90.0));
			}
			else if (o is DependencyObject d)
			{
				PointDown(d);
			}
		}
	}

	// ===== More =====

	private static readonly string[] NoticeHides = { "Shared", "Always", "Never" };

	private ScrollViewer NoticesMorePage()
	{
		Pg pg = new Pg(this, "notifications/more");
		AppSettings s = SettingsStore.Load();
		pg.Header("On the cards");
		pg.Add(ToggleRow("notices.codes", s.NoticesCodes, on => SetNotices(x => x.NoticesCodes = on), secondary: "The copy stays out of the clipboard history"));
		pg.Add(ToggleRow("notices.together", s.NoticesTogether, on => SetNotices(x => x.NoticesTogether = on), secondary: "One card for one chat, and a number for the same text again"));
		pg.Add(ChoiceRow("notices.hide", new[] { "When the screen is shared", "Always", "Never" }, Math.Max(0, Array.IndexOf(NoticeHides, s.NoticesHide)), i => SetNotices(x => x.NoticesHide = NoticeHides[i]), "The words show when the pointer is on the card. Shared means duplicated to another screen or presented.", width: 220.0));
		pg.Header("Quiet by itself");
		pg.Add(ToggleRow("notices.autoquiet", s.NoticesAutoQuiet, on => SetNotices(x => x.NoticesAutoQuiet = on), secondary: "Also in full screen, recordings and presentations"));
		pg.Add(ToggleRow("notices.quietwindows", s.NoticesQuietWindows, on => SetNotices(x => x.NoticesQuietWindows = on), "Your focus modes then also switch on Windows' own Do not disturb, for the programs that are left to Windows.", secondary: "With the focus modes"));
		pg.Add(ToggleRow("notices.missed", s.NoticesMissed, on => SetNotices(x => x.NoticesMissed = on), secondary: "One card that counts them, when you are back"));
		pg.Header("At the clock");
		pg.Add(ToggleRow("notices.count", s.NoticesCount, on => SetNotices(x => x.NoticesCount = on)));
		IReadOnlyList<NoticeMuted> muted = Say.Muted;
		pg.Header("Muted now");
		if (muted.Count == 0)
		{
			pg.Add(NoticesNote("No chat is muted. Mute one from the menu of its notification."));
		}
		foreach (NoticeMuted m in muted)
		{
			pg.Add(ButtonRow("notices.muted:" + m.Key, "Turn on", () => Say.Unmute(m.Key), m.Until is { } u ? "Until " + NoticesTime.Clock(u) : "Until you turn it on", title: NoticesWords.Clean(m.Words.Length > 0 ? m.Words : m.Program)));
		}
		return FollowNotices(pg.Done());
	}
}
