#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// What there is to choose from.
// Bar: its small size is one line, as wide as a medium card. Group: where the gallery shows it (Groups). Hue: the colour of its signs
// on a Mac. Tile: its tile in Windows 8.1, one of the launcher's own tile colours. Object: what it is in Windows 7, in these sizes.
internal sealed record WidgetKind(string Id, string Name, string About, int Glyph, string Sizes, Func<WidgetView> Make, bool Bar = false, string Group = "Work", WidgetHue Hue = WidgetHue.Accent, int Tile = 0x4A5459, WidgetShape Object = WidgetShape.Pane, string ObjectIn = "SML")
{
	internal const string Time = "Time and plans", Work = "Work", Media = "Media", ThisPc = "This PC", Online = "Online", ForIt = "For IT";

	// In this order; one without kinds is not shown.
	internal static readonly string[] Groups = { Time, Work, Media, ThisPc, Online, ForIt };

	internal static readonly WidgetKind[] All =
	{
		new WidgetKind("clock", "Clock", "The time, as a round clock or in large figures.", 0xE823, "SML", () => new ClockView(), Group: Time, Hue: WidgetHue.Orange, Tile: 0xAC193D, Object: WidgetShape.Dial),
		new WidgetKind("calendar", "Calendar", "Today and the month. Turn the wheel over it for other months.", 0xE787, "SML", () => new CalendarView(), Group: Time, Hue: WidgetHue.Red, Tile: 0x5133AB, Object: WidgetShape.Page),
		new WidgetKind("world", "World clock", "The time in other cities.", 0xE909, "SML", () => new WorldView(), Group: Time, Hue: WidgetHue.Orange, Tile: 0xA20025, Object: WidgetShape.Dial, ObjectIn: "S"),
		new WidgetKind("focus", "Focus timer", "A stretch of work, then a short rest. 25 and 5 minutes, or longer.", 0xE916, "SML", () => new FocusTimerView(), Group: Time, Hue: WidgetHue.Orange, Tile: 0x6852C4),
		new WidgetKind("countdown", "Countdown", "The days left to New Year, to summer, or to a day of your own.", 0xEC92, "SML", () => new CountdownView(), Group: Time, Hue: WidgetHue.Pink, Tile: 0xC72382),
		new WidgetKind("notes", "Notes", "A sheet to write on. It is saved as you type.", 0xE70B, "SML", () => new NotesView(), Group: Work, Hue: WidgetHue.Yellow, Tile: 0x8A5A2B, Object: WidgetShape.Note),
		new WidgetKind("tasks", "Tasks", "A list to tick off. Type a task and press Enter; \u201Ctomorrow\u201D or a time at the end is understood.", 0xE9D5, "SML", () => new TasksView(), Group: Work, Tile: 0xB7472A),
		new WidgetKind("plan", "Day plan", "Today as a line of hours. Drag over them to plan; your Google calendar is shown with it if it is connected.", 0xE8BF, "SML", () => new PlanView(), Group: Work, Hue: WidgetHue.Indigo, Tile: 0x2B579A),
		new WidgetKind("timers", "Timers", "Several timers, each with a name, and a stopwatch. \u201C10 tea\u201D and Enter starts one.", 0xE916, "SML", () => new TimersView(), Group: Work, Hue: WidgetHue.Orange, Tile: 0xA4500F),
		new WidgetKind("clipboard", "Clipboard", "What you copied last, from Windows' own history. One click copies it again.", 0xE77F, "SML", () => new ClipboardView(), Group: Work, Hue: WidgetHue.Brown, Tile: 0x6B4A2E),
		new WidgetKind("shelf", "Shelf", "Put files or links down here while you work, and drag them out where you need them.", 0xE896, "SML", () => new ShelfView(), Group: Work, Tile: 0x4E6A1F),
		new WidgetKind("folders", "Project folders", "The folders you work in, each with its newest file.", 0xE8B7, "SML", () => new FoldersView(), Group: Work, Hue: WidgetHue.Yellow, Tile: 0x217346),
		new WidgetKind("screen", "Screen time", "Which programs you worked in today and this week. Counted on this PC only, while mouse or keys are used.", 0xE7F4, "SML", () => new ScreenView(), Group: Work, Hue: WidgetHue.Purple, Tile: 0x5132AA),
		new WidgetKind("habits", "Habits", "A small thing for every day, and the last seven days of it to tick.", 0xE8FB, "SML", () => new HabitsView(), Group: Work, Hue: WidgetHue.Green, Tile: 0x007500),
		new WidgetKind("goals", "Goals", "What you want to reach, as a bar you push: pages, kilometres, money saved.", 0xE7C1, "SML", () => new GoalsView(), Group: Work, Hue: WidgetHue.Pink, Tile: 0x80397B),
		new WidgetKind("convert", "Converter", "Lengths, weights, temperatures and more, and the time in other cities. Works without the internet.", 0xE8AB, "SML", () => new ConvertView(), Group: Work, Hue: WidgetHue.Blue, Tile: 0x0A5A9C),
		new WidgetKind("calc", "Calculator", "A line for sums: the answer stands there while you type.", 0xE8EF, "SM", () => new SumView(), Bar: true, Group: Work, Hue: WidgetHue.Orange, Tile: 0x44546A),
		new WidgetKind("colour", "Colour picker", "Takes the colour of any point of the screen, and keeps the last ones.", 0xEF3C, "SML", () => new ColourView(), Group: Work, Tile: 0x5A4A42),
		new WidgetKind("rest", "Rest reminder", "Every 20 minutes 20 seconds into the distance, or a rest every hour. Quiet: the card comes forward and goes back.", 0xE7B3, "SM", () => new RestView(), Group: Work, Hue: WidgetHue.Green, Tile: 0x3F6B4F),
		new WidgetKind("apps", "Apps", "The apps you use at this hour, or the ones you choose. Drop an app on it to add it.", 0xE71D, "SML", () => new AppsView(), Group: Work, Tile: 0x4C6A92),
		new WidgetKind("search", "Search", "Searches the web, or opens the address you type, in the browser you choose.", 0xE721, "SM", () => new SearchView(), Bar: true, Group: Work, Tile: 0x0072C6),
		new WidgetKind("claude", "Claude", "Write to Claude from the desktop: it opens as a new chat, in the browser you choose or in Claude's own app.", 0xE8BD, "SM", () => new AskView("claude"), Bar: true, Group: Work, Hue: WidgetHue.Orange, Tile: 0xB4532A),
		new WidgetKind("chatgpt", "ChatGPT", "Write to ChatGPT, Gemini or Perplexity from the desktop. It opens as a new chat in the browser you choose.", 0xE8F2, "SM", () => new AskView("chatgpt"), Bar: true, Group: Work, Hue: WidgetHue.Green, Tile: 0x1E7145),
		new WidgetKind("drive", "Google Drive", "A new document, sheet or slides with one click, your latest files and the room that is left.", 0xE753, "SML", () => new DriveView(), Group: Work, Hue: WidgetHue.Green, Tile: 0x1E7145),
		new WidgetKind("sites", "Sites", "The sites you open every day. Drop a link on it to add one.", 0xE774, "SML", () => new SitesView(), Group: Work, Tile: 0x3A5FC4),
		new WidgetKind(ShowCard.Id, "Presentation", ShowCard.About, ShowCard.Glyph, ShowCard.Sizes, () => new ShowToolsView(), Group: Work, Hue: WidgetHue.Indigo, Tile: 0x4C6A92),
		new WidgetKind("music", "Now playing", "What is playing in any app, with its buttons.", 0xE8D6, "SML", () => new MusicView(), Group: Media, Hue: WidgetHue.Pink, Tile: 0xD24726),
		new WidgetKind("photo", "Photo", "A picture of your own.", 0xE91B, "SML", () => new PhotoView(), Group: Media, Tile: 0x4A5459, Object: WidgetShape.Frame),
		new WidgetKind("system", "System", "Processor, memory and network.", 0xE9D9, "SML", () => new SystemView(), Group: ThisPc, Hue: WidgetHue.Green, Tile: 0x3F6B4F, Object: WidgetShape.Gauges),
		new WidgetKind("drives", "Drives", "How full each drive is. Click one to open it.", 0xEDA2, "SML", () => new DrivesView(), Group: ThisPc, Hue: WidgetHue.Purple, Tile: 0x2F6FA8),
		new WidgetKind("battery", "Batteries", "This laptop's battery and those of your wireless headphones, mouse and keyboard.", 0xE83F, "SML", () => new BatteryView(), Group: ThisPc, Hue: WidgetHue.Green, Tile: 0x008A17),
		new WidgetKind("weather", "Weather", "Now and the days ahead, for your city or another one.", 0xE706, "SML", () => new WeatherView(), Group: Online, Hue: WidgetHue.Yellow, Tile: 0x2671EC),
		new WidgetKind("map", "Map", "A place of your choice. The wheel brings it closer, a click opens the way there. The map comes from OpenStreetMap.", 0xE707, "SML", () => new MapView(), Group: Online, Hue: WidgetHue.Red, Tile: 0x2D7D2C),
		new WidgetKind("news", "Notifications", "The latest from every app, or only from those you choose: chats, mail, reminders.", 0xEA8F, "SML", () => new NewsView(), Group: Online, Hue: WidgetHue.Red, Tile: 0xCF2056),
		new WidgetKind("slack", "Slack", "The latest messages Slack has told Windows about. No sign-in is needed.", 0xE8BD, "SML", () => new NewsView("slack"), Group: Online, Hue: WidgetHue.Purple, Tile: 0x7436D6),
		new WidgetKind("github", "GitHub", "Reviews you are asked for, your issues and pull requests. Uses GitHub's own program (gh) if it is signed in, or a key of yours.", 0xE943, "SML", () => new GitHubView(), Group: Online, Hue: WidgetHue.Grey, Tile: 0x2E3B4E),
		new WidgetKind("linear", "Linear", "The issues assigned to you, with a key of yours.", 0xE9D5, "SML", () => new LinearView(), Group: Online, Hue: WidgetHue.Indigo, Tile: 0x6430D2),
		new WidgetKind("pc", "PC facts", "Build, uptime, whether a restart is pending and why, the last unexpected restart, BIOS, Secure Boot and TPM. Copies all of it as text.", 0xE946, "SML", () => new PcView(), Group: ForIt, Hue: WidgetHue.Blue, Tile: 0x2F6FA8),
		new WidgetKind("network", "Network", "Addresses, router, DNS and link speed, and how fast the hosts you choose answer a ping. Your public address only when you ask for it.", 0xE968, "SML", () => new NetworkView(), Group: ForIt, Hue: WidgetHue.Green, Tile: 0x1E7145),
		new WidgetKind("services", "Services", "The services you choose: which run, and which should and do not. A click opens one in the Services window, where it can be started and stopped.", 0xE9F5, "SML", () => new ServicesView(), Group: ForIt, Hue: WidgetHue.Indigo, Tile: 0x3A5FC4),
		new WidgetKind("sysinternals", "Sysinternals", "Process Explorer, Autoruns and the other tools, where they are on this PC. A missing one opens its page at Microsoft.", 0xE90F, "SML", () => new SysinternalsView(), Group: ForIt, Hue: WidgetHue.Orange, Tile: 0xB4532A),
		new WidgetKind("adk", "Windows kits", "The Windows ADK and the Performance Toolkit, and a button that records Windows with the profile you choose.", 0xE9F9, "SML", () => new AdkView(), Group: ForIt, Hue: WidgetHue.Purple, Tile: 0x5133AB),
		new WidgetKind("consoles", "Windows tools", "Event Viewer, Device Manager, Disk Management and more than twenty others. Choose the ones you need.", 0xE756, "SML", () => new ConsolesView(), Group: ForIt, Hue: WidgetHue.Grey, Tile: 0x4A5459),
		new WidgetKind("events", "Event log", "Errors in the System and Application logs, counted by source. A click shows them in Event Viewer.", 0xE7BA, "SML", () => new EventsView(), Group: ForIt, Hue: WidgetHue.Red, Tile: 0xA20025),
		new WidgetKind("ports", "Listening ports", "The ports programs listen on, whose they are, and whether the network can reach them.", 0xE839, "SML", () => new PortsView(), Group: ForIt, Hue: WidgetHue.Blue, Tile: 0x2671EC),
		new WidgetKind("hosts", "Hosts", "Whether the hosts you choose answer, how fast, and how many days their certificates are still good.", 0xEC05, "SML", () => new HostsView(), Group: ForIt, Hue: WidgetHue.Green, Tile: 0x3F6B4F),
		new WidgetKind("hash", "File hash", "Drop a file on it for its SHA-256, and compare that with the one you have copied.", 0xE928, "SML", () => new HashView(), Group: ForIt, Hue: WidgetHue.Yellow, Tile: 0x8A5A2B),
		new WidgetKind("disks", "Disk health", "Health, temperature, wear and hours of each disk, as Windows reports them.", 0xEDA2, "SML", () => new DisksView(), Group: ForIt, Hue: WidgetHue.Pink, Tile: 0x6852C4),
		new WidgetKind("power", "Power & timer", "The power plan and what it does with the processor, the power mode just now and the timer resolution.", 0xE945, "SML", () => new PowerView(), Group: ForIt, Hue: WidgetHue.Orange, Tile: 0x008A17)
	};

	internal static WidgetKind? Find(string? id) => Array.Find(All, k => k.Id == id);

	internal string Fit(string? size) => size != null && size.Length == 1 && Sizes.Contains(size, StringComparison.Ordinal) ? size : Sizes.Contains('S') ? "S" : Sizes.Substring(0, 1);
}

// ===== clock

internal sealed class ClockView : WidgetView
{
	private WidgetDial? _dial;

	private TextBlock? _time, _date, _day;

	private double _large;

	private static DateTime Now(bool sample) => sample ? new DateTime(2026, 12, 27, 10, 9, 0) : DateTime.Now;

	internal override bool OnlyWhenSeen => true;

	internal override FrameworkElement Build()
	{
		_dial = null;
		_time = _date = _day = null;
		double w = Room.Width, h = Room.Height;
		if (Tone.Shape == WidgetShape.Dial)
		{
			return Object(w, h);
		}
		if (Size == "S" && !Tone.Tiles)
		{
			_dial = new WidgetDial { Tone = Tone };
			return Tone.Mac ? Put(_dial, -5.0, -5.0, -5.0, -5.0) : _dial;
		}
		if (Size == "L" && !Tone.Tiles)
		{
			DockPanel d = new DockPanel();
			_date = Text("", Tone.Large, Tone.Ink2, Strong, HorizontalAlignment.Center);
			d.Children.Add(To(Put(_date, 0.0, 10.0), Dock.Bottom));
			d.Children.Add(_dial = new WidgetDial { Tone = Tone });
			return d;
		}
		// large figures; on a tile always, as its clock had them
		HorizontalAlignment at = Tone.Mac ? HorizontalAlignment.Center : HorizontalAlignment.Left;
		_large = Size == "S" ? 54.0 : Size == "M" ? Tone.Eleven ? 66.0 : 78.0 : 118.0;
		StackPanel s = new StackPanel { VerticalAlignment = Tone.Tiles ? VerticalAlignment.Top : VerticalAlignment.Center };
		s.Children.Add(_time = Put(Figure("", _large, at), at == HorizontalAlignment.Left ? -_large * 0.04 : 0.0, Tone.Tiles ? -6.0 : 0.0));
		if (Size == "M")
		{
			s.Children.Add(_date = Text("", Tone.Tiles ? Tone.Large : 15.0, Tone.Tiles ? Tone.Ink : Tone.Ink2, at: at));
			return s;
		}
		_day = Text("", Size == "S" ? 15.0 : Tone.Large, Tone.Ink, at: at);
		_date = Text("", Size == "S" ? 13.0 : Tone.Large, Tone.Ink2, at: at);
		s.Children.Add(Put(_day, 0.0, 4.0));
		s.Children.Add(_date);
		return s;
	}

	// Windows 7: the clock itself; the medium one with a plate of glass behind it for the time in figures.
	private FrameworkElement Object(double w, double h)
	{
		_dial = new WidgetDial { Tone = Tone };
		if (Size != "M")
		{
			return _dial;
		}
		Grid g = new Grid();
		g.Children.Add(Put(new WidgetPlate { Tone = Tone }, h * 0.5, 26.0, 0.0, 26.0));
		g.Children.Add(Put(_dial, across: HorizontalAlignment.Left));
		_dial.Width = h;
		_large = 46.0;
		StackPanel s = new StackPanel { Width = w - h - 12.0, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
		s.Children.Add(_time = Figure("", _large));
		s.Children.Add(_day = Text("", Tone.Normal + 1.0, Tone.Ink, FontWeights.SemiBold));
		s.Children.Add(_date = Text("", Tone.Normal + 1.0, Tone.Ink2));
		g.Children.Add(s);
		return g;
	}

	internal override void Refresh()
	{
		DateTime now = Now(Sample);
		if (_dial != null)
		{
			_dial.Time = now;
			_dial.Says = Size == "L" && Tone.Shape == WidgetShape.Dial ? Cap(now.ToString("ddd d MMMM", Local)) : "";
			_dial.InvalidateVisual();
		}
		if (_time != null)
		{
			string t = now.ToString("t", Local);
			_time.Text = t;
			double size = t.Length > 5 ? Math.Round(_large * 5.4 / t.Length) : _large;   // ("10:09 AM" is longer)
			if (_time.FontSize != size)
			{
				_time.FontSize = size;
				_time.LineHeight = Math.Round(size * 1.06);
			}
		}
		if (_day != null)
		{
			_day.Text = Cap(now.ToString("dddd", Local));
			_date!.Text = Cap(now.ToString("d MMMM", Local));
		}
		else if (_date != null)
		{
			_date.Text = Cap(now.ToString("dddd d MMMM", Local));
		}
	}

	internal override long Next(long now) => NextMinute(now);
}

// ===== calendar

internal sealed class CalendarView : WidgetView
{
	private TextBlock? _day, _name, _month;

	private WidgetMonth? _grid;

	private StackPanel? _events;

	private int _away;

	private DateTime _last;

	private DateTime Today => Sample ? new DateTime(2026, 12, 27) : DateTime.Today;

	internal override FrameworkElement Build()
	{
		_away = 0;
		_last = Today;
		_events = null;
		_grid = null;
		_day = _name = _month = null;
		bool page = Tone.Shape == WidgetShape.Page;
		double band = page ? WidgetCard.BandOf(Size) : 0.0;
		if (Size == "L")
		{
			DockPanel d = new DockPanel();
			_month = page ? Band(18.0) : Text("", Tone.Large, Tone.Sign, Strong);
			_month.MouseLeftButtonUp += delegate { Turn(-_away); };
			d.Children.Add(To(page ? new Grid { Height = band, Children = { _month } } : (FrameworkElement)Put(_month, Tone.Mac ? 4.0 : 0.0, Tone.Tiles ? -4.0 : 0.0, 0.0, 6.0), Dock.Top));
			_events = new StackPanel();
			d.Children.Add(To(page ? Put(_events, 16.0, 0.0, 16.0, 12.0) : _events, Dock.Bottom));
			d.Children.Add(_grid = new WidgetMonth { Tone = Tone, Font = 14.0 });
			return Wheel(page ? Inside(d, band) : d);
		}
		// the day: its name, a large number, the month
		double high = page ? Room.Height - band : Room.Height, size = Tone.Tiles ? 64.0 : Math.Min(Tone.Mac ? 80.0 : 62.0, high - 46.0);
		StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
		_name = Text("", Tone.Tiles ? 15.0 : Tone.Normal + 1.0, page ? Tone.Ink2 : Tone.Sign, Strong);
		_day = Figure("", size);
		_month = page ? Band(Size == "M" ? 14.0 : 13.0) : Text("", Tone.Tiles ? 13.0 : Tone.Normal + 1.0, Tone.Ink2);
		if (page)
		{
			_name.HorizontalAlignment = _day.HorizontalAlignment = HorizontalAlignment.Center;
			_day.FontWeight = FontWeights.SemiBold;
			s.Children.Add(_day);
			s.Children.Add(_name);
		}
		else
		{
			s.Children.Add(_name);
			s.Children.Add(Put(_day, -size * 0.05));
			s.Children.Add(_month);
			if (Tone.Mac || Tone.Tiles)
			{
				s.VerticalAlignment = VerticalAlignment.Top;
				s.Margin = new Thickness(0.0, Tone.Tiles ? -4.0 : 0.0, 0.0, 0.0);
			}
		}
		Grid g = new Grid();
		if (page)
		{
			g.Children.Add(new Grid { Height = band, VerticalAlignment = VerticalAlignment.Top, Children = { _month } });
			Put(s, 0.0, band, Size == "S" ? 0.0 : 196.0);
		}
		g.Children.Add(s);
		if (Size == "S")
		{
			return g;
		}
		_grid = new WidgetMonth { Tone = Tone, Font = 11.0, Width = 176.0, HorizontalAlignment = HorizontalAlignment.Right };
		g.Children.Add(page ? Put(_grid, 0.0, band + 4.0, 14.0, 12.0) : Put(_grid, 0.0, -4.0, -4.0, -4.0));
		return Wheel(g);
	}

	// The month on the coloured band of a page.
	private TextBlock Band(double size)
	{
		TextBlock t = Text("", size, Tone.OnSign, FontWeights.SemiBold, HorizontalAlignment.Center);
		t.VerticalAlignment = VerticalAlignment.Center;
		t.Margin = new Thickness(8.0, 3.0, 8.0, 0.0);
		return t;
	}

	private static Grid Inside(DockPanel d, double band)
	{
		((FrameworkElement)d.Children[2]).Margin = new Thickness(14.0, 4.0, 14.0, 12.0);
		return new Grid { Children = { d } };
	}

	private FrameworkElement Wheel(Panel p)
	{
		p.Background = Look.HitOnly;
		p.MouseWheel += delegate(object sender, MouseWheelEventArgs e)
		{
			e.Handled = true;
			Turn(e.Delta > 0 ? -1 : 1);
		};
		return p;
	}

	private void Turn(int by)
	{
		_away = Math.Clamp(_away + by, -1200, 1200);
		Fill();
	}

	internal override void Refresh()
	{
		if (_last != Today)
		{
			_last = Today;
			Change(Fill);   // a new day
		}
		else
		{
			Fill();
		}
		if (_events != null && !Sample && GoogleAuth.HasCalendarAccess)
		{
			Agenda();
		}
	}

	private void Fill()
	{
		DateTime t = Today, m = new DateTime(t.Year, t.Month, 1).AddMonths(_away);
		if (_name != null)
		{
			_name.Text = Cap(t.ToString("dddd", Local));
			_day!.Text = t.Day.ToString(Local);
			_month!.Text = Cap(m.ToString(_away == 0 && !(Tone.Shape == WidgetShape.Page && Size == "M") ? "MMMM" : "MMMM yyyy", Local));
		}
		else if (_month != null)
		{
			_month.Text = Cap(m.ToString("MMMM yyyy", Local));
		}
		if (_grid != null && (_grid.Month != m || _grid.Today != t))
		{
			_grid.Month = m;
			_grid.Today = t;
			_grid.InvalidateVisual();
		}
	}

	private long _asked = long.MinValue / 2;

	private async void Agenda()
	{
		if (Environment.TickCount64 - _asked < 600000)
		{
			return;
		}
		_asked = Environment.TickCount64;
		try
		{
			GoogleServices.AgendaSnapshot? a = await GoogleServices.GetAgendaSnapshotAsync();
			if (a == null || _events == null)
			{
				return;
			}
			_events.Children.Clear();
			foreach (GoogleServices.AgendaEvent e in a.Events.Where(e => e.End > DateTimeOffset.Now).OrderBy(e => e.Start).Take(2))
			{
				TextBlock line = Text((e.AllDay ? e.Start.ToString("ddd", Local) : e.Start.ToLocalTime().ToString(e.Start.LocalDateTime.Date == DateTime.Today ? "t" : "ddd t", Local)) + "  " + e.Title, 12.5, Tone.Ink2);
				line.Margin = new Thickness(6.0, 4.0, 0.0, 0.0);
				_events.Children.Add(line);
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Widgets: agenda: " + ex.Message);
		}
	}

	internal override long Next(long now) => _events != null && !Sample && GoogleAuth.HasCalendarAccess ? now + 600000 : NextDay(now);

	private static long NextDay(long now)
	{
		DateTime t = DateTime.Now;
		return now + Math.Min(3600000L, (long)(t.Date.AddDays(1.0) - t).TotalMilliseconds + 1000L);   // hourly at most, for changes of the clock
	}
}

// ===== weather

internal static class WidgetWeather
{
	private sealed class Place
	{
		internal WeatherService.Result? Now;

		internal long Asked = long.MinValue / 2;

		internal bool Busy;
	}

	private static readonly Dictionary<string, Place> Places = new Dictionary<string, Place>(StringComparer.OrdinalIgnoreCase);

	// What is known now; asks again when it is older than half an hour, and tells the cards when the answer is there.
	internal static WeatherService.Result? For(string city)
	{
		if (!Places.TryGetValue(city, out Place? p))
		{
			Places[city] = p = new Place();
		}
		long now = Environment.TickCount64;
		if (!p.Busy && now - p.Asked > 1800000)
		{
			p.Busy = true;
			Ask(city, p);
		}
		return p.Now;
	}

	private static async void Ask(string city, Place p)
	{
		bool got = false;
		try
		{
			if (p.Now == null)
			{
				WeatherService.Result? kept = await Task.Run(() => WeatherService.LoadCached(city));
				if (kept != null)
				{
					p.Now = kept;
					Widgets.Refresh("weather");
				}
				if (kept is { IsStale: false, Days.Length: > 0 })
				{
					got = true;
					return;
				}
			}
			WeatherService.Result? r = await Task.Run(() => WeatherService.GetAsync(city));
			if (r != null)
			{
				got = true;
				p.Now = r;
				Widgets.Refresh("weather");
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Widgets: weather: " + ex.Message);
		}
		finally
		{
			p.Busy = false;
			p.Asked = Environment.TickCount64 - (got ? 0L : 1800000L - 120000L);   // no answer: again in two minutes
		}
	}
}

internal sealed class WeatherView : WidgetView
{
	private TextBlock? _city, _now, _says, _range;

	private WidgetSky? _sky;

	private Panel? _days;

	private string _shown = "";

	private string City => Item.Get("city") ?? SettingsStore.FastSnapshot.WeatherCity;

	internal override FrameworkElement Build()
	{
		_shown = "";
		_days = null;
		double figure = Size == "L" ? 58.0 : Size == "M" ? Tone.Eleven ? 40.0 : 44.0 : Tone.Tiles ? 54.0 : 46.0;
		_city = Text("", Tone.Normal + 1.0, weight: Strong);
		_now = Put(Figure("", figure), -figure * 0.05);
		_says = Text("", Tone.Small + 1.0);
		_range = Text("", Tone.Small + 1.0, Tone.Ink2);
		_sky = new WidgetSky { Tone = Tone };
		if (Tone.Eleven)
		{
			_city.Visibility = Visibility.Collapsed;   // (its title row says the city)
		}
		if (Size == "S")
		{
			bool own = Room.Height > 126.0;   // the sign on a line of its own, or beside the number
			Grid s = new Grid();
			StackPanel top = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0.0, Tone.Tiles ? -3.0 : -1.0, 0.0, 0.0), Children = { _city, _now } };
			StackPanel low = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
			_sky.Width = _sky.Height = own ? 24.0 : 38.0;
			if (own)
			{
				low.Children.Add(Put(_sky, -2.0, 0.0, 0.0, 2.0, across: HorizontalAlignment.Left));
			}
			else
			{
				s.Children.Add(Put(_sky, 0.0, Tone.Tiles ? 18.0 : 4.0, 0.0, 0.0, VerticalAlignment.Top, HorizontalAlignment.Right));
			}
			low.Children.Add(_says);
			low.Children.Add(_range);
			s.Children.Add(top);
			s.Children.Add(low);
			return s;
		}
		DockPanel all = new DockPanel { Margin = new Thickness(0.0, Tone.Eleven ? -2.0 : -3.0, 0.0, 0.0) };
		Grid head = new Grid();
		StackPanel left = new StackPanel { Children = { _city, _now } };
		StackPanel right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Children = { _says, _range } };
		_says.HorizontalAlignment = _range.HorizontalAlignment = HorizontalAlignment.Right;
		_sky.Width = _sky.Height = Size == "L" ? 44.0 : Tone.Eleven ? 32.0 : 34.0;
		DockPanel sign = new DockPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0.0, Tone.Eleven ? 4.0 : 6.0, 0.0, 0.0), Children = { To(Put(_sky, 10.0), Dock.Right), right } };
		right.VerticalAlignment = VerticalAlignment.Center;
		head.Children.Add(left);
		head.Children.Add(sign);
		all.Children.Add(To(head, Dock.Top));
		_days = Size == "L" ? new UniformGrid { Columns = 1, Margin = new Thickness(0.0, 8.0, 0.0, 0.0) } : new UniformGrid { Rows = 1, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(-8.0, 0.0, -8.0, 0.0) };
		all.Children.Add(_days);
		return all;
	}

	private static readonly WeatherService.Result Pretended = new WeatherService.Result(17.0, "Partly cloudy", 19.0, 11.0, "Athens", ConditionKey: "partly", Days: new[]
	{
		new WeatherService.Day(new DateTime(2026, 12, 27), 19, 11, "partly"), new WeatherService.Day(new DateTime(2026, 12, 28), 18, 10, "clear"), new WeatherService.Day(new DateTime(2026, 12, 29), 15, 9, "rain"),
		new WeatherService.Day(new DateTime(2026, 12, 30), 12, 6, "thunder"), new WeatherService.Day(new DateTime(2026, 12, 31), 13, 7, "cloudy"), new WeatherService.Day(new DateTime(2027, 1, 1), 16, 8, "clear")
	});

	internal override void Refresh()
	{
		if (_city == null)
		{
			return;
		}
		WeatherService.Result? known = Sample ? Pretended : WidgetWeather.For(City);
		if (known is not WeatherService.Result r)
		{
			_city.Text = City;
			_now!.Text = "–";
			_says!.Text = "Looking for the weather";
			_range!.Text = "";
			Aside(Tone.Eleven ? City : "");
			return;
		}
		bool f = !Sample && string.Equals(SettingsStore.FastSnapshot.WeatherUnits, "F", StringComparison.OrdinalIgnoreCase);
		DateTime day = Sample ? new DateTime(2026, 12, 27) : DateTime.Today;
		bool night = !Sample && r.SunriseLocal is DateTimeOffset up && r.SunsetLocal is DateTimeOffset down && (DateTime.Now.TimeOfDay < up.TimeOfDay || DateTime.Now.TimeOfDay > down.TimeOfDay);
		string key = string.Join("|", r.City, Deg(r.TempC, f), r.Description, r.HiC, r.LoC, r.ConditionKey, night, day.Day, string.Join(";", (r.Days ?? Array.Empty<WeatherService.Day>()).Select(d => d.Date.Day + d.Key + Deg(d.Hi, f) + Deg(d.Lo, f))));
		if (key == _shown)
		{
			return;
		}
		bool first = _shown.Length == 0;
		_shown = key;
		if (first)
		{
			Fill(r, f, day, night);
		}
		else
		{
			Change(delegate { Fill(r, f, day, night); });
		}
	}

	private void Fill(WeatherService.Result r, bool f, DateTime day, bool night)
	{
		_city!.Text = string.IsNullOrWhiteSpace(r.City) ? City : r.City;
		Aside(Tone.Eleven ? _city.Text : "");
		_now!.Text = Deg(r.TempC, f);
		_says!.Text = r.Description;
		_range!.Text = r.HiC is double hi && r.LoC is double lo ? "↑ " + Deg(hi, f) + "  ↓ " + Deg(lo, f) : "";
		_sky!.Show(r.ConditionKey, night);
		if (_days == null)
		{
			return;
		}
		_days.Children.Clear();
		WeatherService.Day[] ahead = (r.Days ?? Array.Empty<WeatherService.Day>()).Where(d => d.Date >= day).Take(Size == "L" ? 6 : 5).ToArray();
		double least = ahead.Length == 0 ? 0.0 : ahead.Min(d => d.Lo), most = ahead.Length == 0 ? 1.0 : Math.Max(least + 1.0, ahead.Max(d => d.Hi));
		foreach (WeatherService.Day d in ahead)
		{
			string name = d.Date == day ? "Today" : Cap(d.Date.ToString("ddd", Local)).TrimEnd('.');
			WidgetSky sky = new WidgetSky { Tone = Tone, Width = 21.0, Height = 21.0 };
			sky.Show(d.Key, false);
			if (Size == "M")
			{
				StackPanel c = new StackPanel();
				c.Children.Add(Text(name, 11.0, Tone.Ink2, at: HorizontalAlignment.Center));
				c.Children.Add(Put(sky, 0.0, 2.0, 0.0, 2.0));
				TextBlock both = Text(Deg(d.Hi, f), 12.0, weight: Strong, at: HorizontalAlignment.Center);
				both.Inlines.Add(new System.Windows.Documents.Run(" " + Deg(d.Lo, f)) { Foreground = Tone.Ink2, FontWeight = FontWeights.Normal });
				c.Children.Add(both);
				_days.Children.Add(c);
				continue;
			}
			Grid row = new Grid { VerticalAlignment = VerticalAlignment.Center };
			foreach (double w in new[] { 58.0, 34.0, 38.0, 0.0, 36.0 })
			{
				row.ColumnDefinitions.Add(new ColumnDefinition { Width = w == 0.0 ? new GridLength(1.0, GridUnitType.Star) : new GridLength(w) });
			}
			TextBlock when = Text(name, Tone.Normal, weight: Strong), low = Even(Text(Deg(d.Lo, f), Tone.Normal, Tone.Ink2, at: HorizontalAlignment.Right)), high = Even(Text(Deg(d.Hi, f), Tone.Normal, weight: Strong, at: HorizontalAlignment.Right));
			WidgetBar bar = new WidgetBar { Tone = Tone, Height = Tone.Seven ? 8.0 : 5.0, From = (d.Lo - least) / (most - least), To = (d.Hi - least) / (most - least), Margin = new Thickness(10.0, 0.0, 0.0, 0.0) };
			FrameworkElement[] cells = { when, sky, low, bar, high };
			for (int i = 0; i < cells.Length; i++)
			{
				Grid.SetColumn(cells[i], i);
				cells[i].VerticalAlignment = VerticalAlignment.Center;
				row.Children.Add(cells[i]);
			}
			_days.Children.Add(row);
		}
	}

	private static string Deg(double c, bool f) => Math.Round(f ? c * 1.8 + 32.0 : c).ToString("0", CultureInfo.InvariantCulture) + "°";

	internal override long Next(long now) => now + 300000;

	internal override void Menu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Leaf("City: " + City, 0xE707, delegate
		{
			string? said = TextPrompt.Show("City for this card (empty: the launcher's own)", Item.Get("city") ?? "", "Weather");
			if (said == null)
			{
				return;
			}
			if (said.Trim().Length == 0)
			{
				Item.Set.Remove("city");
			}
			else
			{
				Item.Set["city"] = said.Trim();
			}
			Changed?.Invoke();
			Refresh();
		}));
	}
}

// ===== system

internal sealed class SystemView : WidgetView
{
	private static readonly PerfMonitor Meter = new PerfMonitor();

	private static long _measured = long.MinValue / 2;

	private static int _measuring;

	private WidgetRing? _cpu, _ram, _disk;

	private WidgetGraph? _graph;

	private TextBlock? _down, _up, _on, _room;

	internal override bool OnlyWhenSeen => true;

	private WidgetRing Ring(string label, double wide, double high) => new WidgetRing { Tone = Tone, Label = label, Width = wide, Height = high };

	private static string Drive => Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\');

	internal override FrameworkElement Build()
	{
		_disk = null;
		_graph = null;
		_on = _room = null;
		_down = Text("", Tone.Small + 1.0, Tone.Ink2);
		_up = Text("", Tone.Small + 1.0, Tone.Ink2);
		double w = Room.Width, h = Room.Height;
		if (Tone.Shape == WidgetShape.Gauges)
		{
			return Object(w, h);
		}
		if (Size == "S")
		{
			if (Tone.Tiles)
			{
				_cpu = Ring("Processor", w, 50.0);
				_ram = Ring("Memory", w, 50.0);
				return new StackPanel { Children = { _cpu, Put(_ram, 0.0, 12.0) } };
			}
			double side = Math.Min(62.0, (w - 8.0) / 2.0);
			_cpu = Ring("CPU", side, side);
			_ram = Ring("RAM", side, side);
			Grid two = new Grid { Children = { Put(_cpu, across: HorizontalAlignment.Left), Put(_ram, across: HorizontalAlignment.Right) } };
			return new DockPanel { LastChildFill = false, Children = { To(two, Dock.Top), To(_up, Dock.Bottom), To(_down, Dock.Bottom) } };
		}
		double one = Tone.Tiles ? (w - 32.0) / 3.0 : Math.Min(92.0, Size == "M" ? h - 26.0 : 92.0), high = Tone.Tiles ? 82.0 : one;
		_cpu = Ring(Tone.Tiles ? "Processor" : "CPU", one, high);
		_ram = Ring("Memory", one, high);
		_disk = Ring(Drive, one, high);
		Grid three = new Grid { Children = { Put(_cpu, across: HorizontalAlignment.Left), Put(_ram, across: HorizontalAlignment.Center), Put(_disk, across: HorizontalAlignment.Right) } };
		if (Size == "M")
		{
			Grid net = new Grid { VerticalAlignment = VerticalAlignment.Bottom };
			StackPanel line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = Tone.Tiles ? HorizontalAlignment.Left : HorizontalAlignment.Center, Children = { _down, Put(_up, 20.0) } };
			net.Children.Add(line);
			return new DockPanel { Children = { To(three, Dock.Top), net } };
		}
		return new DockPanel { Children = { To(three, Dock.Top), To(Facts(30.0), Dock.Bottom), Put(_graph = Graph(), 0.0, 12.0, 0.0, 6.0) } };
	}

	private WidgetGraph Graph()
	{
		WidgetGraph g = new WidgetGraph(60) { Tone = Tone };
		g.ToolTip = "Processor, the last two minutes";
		if (Sample)
		{
			Random r = new Random(7);
			double v = 0.2;
			g.Set(Enumerable.Range(0, 60).Select(i => v = Math.Clamp(v + (r.NextDouble() - 0.5) * 0.22 + (0.26 - v) * 0.2, 0.03, 0.9)));
		}
		return g;
	}

	private StackPanel Facts(double high)
	{
		foreach (TextBlock t in new[] { _down!, _up! })
		{
			(t.FontSize, t.Foreground, t.FontWeight) = (Tone.Normal, Tone.Ink, Strong);
		}
		_on = Text("", Tone.Normal, weight: Strong);
		StackPanel rows = new StackPanel();
		foreach ((string name, TextBlock value) in new[] { ("Download", _down!), ("Upload", _up!), ("On for", _on), ("Processor", Text(ProcessorName(), Tone.Normal, weight: Strong)) })
		{
			FrameworkElement f = Fact(name, value);
			f.Height = high;
			rows.Children.Add(f);
		}
		return rows;
	}

	// Windows 7: two gauges of metal, the one for the processor the larger; what else there is stands on glass behind them.
	private FrameworkElement Object(double w, double h)
	{
		Grid g = new Grid();
		WidgetPlate plate = new WidgetPlate { Tone = Tone };
		if (Size == "S")
		{
			g.Children.Add(Put(_ram = Ring("RAM", 86.0, 86.0), down: VerticalAlignment.Top, across: HorizontalAlignment.Right));
			g.Children.Add(Put(_cpu = Ring("CPU", 116.0, 116.0), down: VerticalAlignment.Bottom, across: HorizontalAlignment.Left));
			return g;
		}
		if (Size == "M")
		{
			g.Children.Add(Put(plate, 76.0, 20.0, 0.0, 14.0));
			g.Children.Add(Put(_ram = Ring("Memory", 112.0, 112.0), 128.0, down: VerticalAlignment.Center, across: HorizontalAlignment.Left));
			g.Children.Add(Put(_cpu = Ring("CPU", 152.0, 152.0), down: VerticalAlignment.Center, across: HorizontalAlignment.Left));
			_room = Text("", Tone.Small, Tone.Ink2);
			_down!.FontSize = _up!.FontSize = Tone.Small;
			StackPanel side = new StackPanel { Width = w - 248.0, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Children = { _down, Put(_up, 0.0, 6.0), Put(_room, 0.0, 6.0) } };
			g.Children.Add(side);
			return g;
		}
		g.Children.Add(Put(plate, 0.0, 84.0));
		g.Children.Add(Put(_cpu = Ring("CPU", 168.0, 168.0), 10.0, down: VerticalAlignment.Top, across: HorizontalAlignment.Left));
		g.Children.Add(Put(_ram = Ring("Memory", 136.0, 136.0), 0.0, 22.0, 12.0, down: VerticalAlignment.Top, across: HorizontalAlignment.Right));
		StackPanel facts = Facts(27.0);
		((Border)facts.Children[0]).BorderThickness = default;
		DockPanel low = new DockPanel { Margin = new Thickness(Tone.Edge, 174.0, Tone.Edge, 8.0), Children = { To(facts, Dock.Bottom), Put(_graph = Graph(), 0.0, 0.0, 0.0, 4.0) } };
		g.Children.Add(low);
		return g;
	}

	private string ProcessorName()
	{
		if (Sample)
		{
			return "8 cores";
		}
		try
		{
			using Microsoft.Win32.RegistryKey? k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0");
			string name = (k?.GetValue("ProcessorNameString") as string ?? "").Trim();
			int cut = name.IndexOf(" with ", StringComparison.OrdinalIgnoreCase);
			cut = cut < 0 ? name.IndexOf(" CPU @", StringComparison.OrdinalIgnoreCase) : cut;
			name = (cut > 0 ? name.Substring(0, cut) : name).Replace("(R)", "").Replace("(TM)", "").Replace(" Processor", "");
			return name.Length > 0 ? name : Environment.ProcessorCount + " threads";
		}
		catch
		{
			return Environment.ProcessorCount + " threads";
		}
	}
	internal override void Refresh()
	{
		if (Sample)
		{
			Show(0.24, 0.47, 0.62, 1258291.0, 86016.0);
			return;
		}
		Show(Meter.CpuPercent / 100.0, Meter.RamPercent / 100.0, _full, Meter.DownBytesPerSec, Meter.UpBytesPerSec);
		_graph?.Add(Meter.CpuPercent / 100.0);
		long now = Environment.TickCount64;
		if (now - _measured < 1500 || Interlocked.Exchange(ref _measuring, 1) != 0)
		{
			return;
		}
		bool disk = now - _diskAt > 60000;
		Task.Run(delegate
		{
			try
			{
				Meter.Update();
				if (disk)
				{
					DriveInfo c = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
					_full = 1.0 - (double)c.TotalFreeSpace / c.TotalSize;
					_diskAt = now;
				}
			}
			catch
			{
			}
			finally
			{
				_measured = Environment.TickCount64;
				Volatile.Write(ref _measuring, 0);
			}
		});
	}

	private static double _full;

	private static long _diskAt = long.MinValue / 2;

	private void Show(double cpu, double ram, double disk, double down, double up)
	{
		_cpu!.Share = cpu;
		_ram!.Share = ram;
		if (_disk != null)
		{
			_disk.Share = disk;
		}
		if (_room != null)
		{
			_room.Text = Drive + " " + Math.Round(disk * 100.0).ToString("0", CultureInfo.InvariantCulture) + "% full";
		}
		_down!.Text = (_on != null ? "" : "↓ ") + PerfMonitor.Rate(down);
		_up!.Text = (_on != null ? "" : "↑ ") + PerfMonitor.Rate(up);
		if (_on != null)
		{
			TimeSpan t = Sample ? TimeSpan.FromMinutes(385) : TimeSpan.FromMilliseconds(Environment.TickCount64);
			_on.Text = t.TotalDays >= 1.0 ? $"{(int)t.TotalDays} d {t.Hours} h" : $"{t.Hours} h {t.Minutes} min";
		}
	}

	internal override long Next(long now) => now + 2000;

	internal override void Menu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Leaf("Task Manager", 0xE9D9, ActivityWindow.OpenTaskManager));
	}
}

// ===== drives

internal sealed class DrivesView : WidgetView
{
	private readonly record struct Drive(string Letter, string Name, long Free, long All);

	private Grid? _host;

	private Drive[] _shown = Array.Empty<Drive>();

	internal override FrameworkElement Build()
	{
		_shown = Array.Empty<Drive>();
		return _host = new Grid();
	}

	internal override void Refresh()
	{
		if (Sample)
		{
			Show(new[] { new Drive("C:", "System", 212L << 30, 931L << 30), new Drive("D:", "Projects", 640L << 30, 1863L << 30), new Drive("H:", "Games", 96L << 30, 953L << 30) });
			return;
		}
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		Task.Run(delegate
		{
			List<Drive> list = new List<Drive>();
			foreach (DriveInfo d in DriveInfo.GetDrives())
			{
				try
				{
					if (d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady && d.TotalSize > 0)
					{
						list.Add(new Drive(d.Name.TrimEnd('\\'), string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Local disk" : d.VolumeLabel, d.TotalFreeSpace, d.TotalSize));
					}
				}
				catch
				{
				}
			}
			string own = Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\');
			Drive[] sorted = list.OrderBy(d => d.Letter == own ? 0 : 1).ThenBy(d => d.Letter, StringComparer.Ordinal).ToArray();
			ui.BeginInvoke(DispatcherPriority.Background, (Action)delegate { Show(sorted); });
		});
	}

	private static string Space(long bytes) => bytes >= 1L << 40 ? (bytes / (double)(1L << 40)).ToString("0.0", CultureInfo.InvariantCulture) + " TB" : (bytes / (double)(1L << 30)).ToString("0", CultureInfo.InvariantCulture) + " GB";

	private void Show(Drive[] drives)
	{
		if (_host == null || drives.Length == 0 || (drives.Length == _shown.Length && drives.Zip(_shown).All(p => p.First.Letter == p.Second.Letter && p.First.Name == p.Second.Name && Space(p.First.Free) == Space(p.Second.Free))))
		{
			return;
		}
		_shown = drives;
		_host.Children.Clear();
		if (Size == "S")
		{
			Drive d = drives.FirstOrDefault(x => x.Letter == Item.Get("drive"), drives[0]);
			double share = 1.0 - (double)d.Free / d.All, side = Math.Min(104.0, Room.Height - 26.0);
			StackPanel s = new StackPanel { VerticalAlignment = Tone.Tiles ? VerticalAlignment.Top : VerticalAlignment.Center };
			WidgetRing ring = new WidgetRing { Tone = Tone, Label = Tone.Tiles ? d.Letter + " " + d.Name : d.Letter, Share = share, Height = side, Width = Tone.Tiles ? Room.Width : side };
			s.Children.Add(Tone.Tiles ? Put(ring, 0.0, -10.0) : ring);
			s.Children.Add(Put(Text(Space(d.Free) + " free", Tone.Small + 1.0, Tone.Ink2, at: Tone.Tiles ? HorizontalAlignment.Left : HorizontalAlignment.Center), 0.0, 6.0));
			_host.Children.Add(Open(s, d));
			return;
		}
		int room = Size == "L" ? Math.Clamp(drives.Length, 3, 6) : 3;
		double high = Room.Height / room;
		bool more = high > 66.0;   // room to say how much is used
		UniformGrid list = Rows(drives.Take(room).Select(d =>
		{
			double full = 1.0 - (double)d.Free / d.All;
			DockPanel row = new DockPanel { Children = { To(Even(Text(Space(d.Free) + " free", Tone.Small + 1.0, Tone.Ink2)), Dock.Right), Text(d.Letter + "  " + d.Name, Tone.Normal, weight: Strong) } };
			StackPanel two = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { row, Put(new WidgetBar { Tone = Tone, Height = Tone.Seven ? 11.0 : Tone.Mac ? 6.0 : 4.0, To = full, Ink = full >= 0.9 ? Tone.Hot : null }, 0.0, high > 42.0 ? 7.0 : 4.0) } };
			if (more)
			{
				two.Children.Add(Put(Text(Space(d.All - d.Free) + " of " + Space(d.All) + " used", Tone.Small + 1.0, Tone.Ink2), 0.0, 6.0));
			}
			return (UIElement)Open(two, d);
		}), room);
		_host.Children.Add(list);
	}

	private FrameworkElement Open(FrameworkElement inner, Drive d) => Press(inner, "Open " + d.Letter, delegate
	{
		if (!Sample)
		{
			ShellLaunch.Run(delegate { AppLauncher.TryLaunch(d.Letter + "\\", null, null, false, out _); });
		}
	}, back: null);

	internal override long Next(long now) => now + 60000;

	internal override void Menu(ContextMenu m)
	{
		if (Size != "S")
		{
			return;
		}
		foreach (Drive d in _shown.Take(8))
		{
			m.Items.Add(TaskbarContextMenu.Choice(d.Letter + "  " + d.Name, d.Letter == (Item.Get("drive") ?? _shown[0].Letter), delegate
			{
				Item.Set["drive"] = d.Letter;
				Changed?.Invoke();
				_shown = Array.Empty<Drive>();
				Refresh();
			}));
		}
	}
}

// ===== apps

internal sealed class AppsView : WidgetView
{
	private static readonly JsonSerializerOptions Json = new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

	private Grid? _host;

	private string _shown = "";

	private readonly List<(string? Key, UIElement Dot)> _dots = new List<(string?, UIElement)>();

	private int Most => Size == "L" ? 16 : Size == "M" ? 8 : 4;

	// The user's own choice, or null: the ones in use at this hour.
	private List<PinnedApp>? Own()
	{
		try
		{
			return Item.Get("apps") is string s ? JsonSerializer.Deserialize<List<PinnedApp>>(s, Json) : null;
		}
		catch
		{
			return null;
		}
	}

	private void Keep(List<PinnedApp>? list)
	{
		if (list == null || list.Count == 0)
		{
			Item.Set.Remove("apps");
		}
		else
		{
			Item.Set["apps"] = JsonSerializer.Serialize(list, Json);
		}
		Changed?.Invoke();
		Refresh();
	}

	// What is used now, then what is pinned to the bar.
	private List<PinnedApp> Automatic(int room)
	{
		List<PinnedApp> pins = TaskbarPins.Load(), list = new List<PinnedApp>();
		HashSet<string> have = new HashSet<string>(StringComparer.Ordinal);
		foreach (string key in Habits.On ? Habits.Usual(DateTime.Now, room) : new List<string>())
		{
			PinnedApp? p = pins.FirstOrDefault(x => Habits.KeyFor(x) == key);
			if (p == null && Habits.Programs.ByKey.TryGetValue(key, out AppEntry? a))
			{
				p = new PinnedApp { Name = a.Name, LaunchPath = a.LaunchPath };
			}
			if (p != null && have.Add(key))
			{
				list.Add(p);
			}
		}
		foreach (PinnedApp p in pins)
		{
			if (list.Count < room && have.Add(Habits.KeyFor(p) ?? p.LaunchPath))
			{
				list.Add(p);
			}
		}
		return list;
	}

	internal override FrameworkElement Build()
	{
		_shown = "";
		return _host = new Grid { Background = Look.HitOnly };
	}

	internal override void Refresh()
	{
		if (_host == null)
		{
			return;
		}
		if (Sample)
		{
			string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
			Show(new[] { ("File Explorer", "explorer.exe"), ("Notepad", "System32\\notepad.exe"), ("Paint", "System32\\mspaint.exe"), ("Terminal", "System32\\cmd.exe"), ("Registry", "regedit.exe"), ("Tasks", "System32\\Taskmgr.exe"), ("Console", "System32\\mmc.exe"), ("Characters", "System32\\charmap.exe") }
				.Select(x => new PinnedApp { Name = x.Item1, LaunchPath = Path.Combine(win, x.Item2), ExePath = Path.Combine(win, x.Item2) }).Where(x => File.Exists(x.LaunchPath)).ToList());
			return;
		}
		Show((Own() ?? Automatic(Most)).Take(Most).ToList());
		foreach ((string? key, UIElement dot) in _dots)
		{
			dot.Visibility = key != null && Habits.IsOpen(key) ? Visibility.Visible : Visibility.Hidden;
		}
	}

	private void Show(List<PinnedApp> apps)
	{
		string now = string.Join("|", apps.Select(a => a.Name + "=" + a.LaunchPath + a.Args));
		if (now == _shown)
		{
			return;
		}
		_shown = now;
		_host!.Children.Clear();
		_dots.Clear();
		if (apps.Count == 0)
		{
			_host.Children.Add(Empty(0xE71D, "Drop an app here"));
			return;
		}
		if (Size == "S" && apps.Count == 1)
		{
			_host.Children.Add(Tile(apps[0], 72.0, true));
			return;
		}
		(int across, int down) = Places(Size, apps.Count);
		double high = Room.Height / down, side = Math.Min(Size == "S" ? 46.0 : Size == "M" ? 40.0 : down == 2 ? 84.0 : down == 3 ? 58.0 : 44.0, high - (Size == "S" ? 12.0 : 28.0));
		UniformGrid g = new UniformGrid { Columns = across, Rows = down };
		foreach (PinnedApp a in apps.Take(Most))
		{
			g.Children.Add(Tile(a, Math.Floor(side), Size != "S"));
		}
		_host.Children.Add(Put(g, -4.0, -4.0, -4.0, -4.0));
	}

	// How many beside and under each other. The large card has as few and as large ones as there are, so it is never half empty.
	internal static (int Across, int Down) Places(string size, int count)
	{
		int n = count <= 4 ? 2 : count <= 9 ? 3 : 4;
		return size == "L" ? (n, n) : (size == "S" ? 2 : 4, 2);
	}

	private FrameworkElement Tile(PinnedApp a, double side, bool named)
	{
		StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
		Image icon = new Image { Width = side, Height = side, HorizontalAlignment = HorizontalAlignment.Center };
		RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
		IconLater(a, icon, (int)Math.Ceiling(side * 1.5));
		s.Children.Add(icon);
		if (named)
		{
			s.Children.Add(Put(Text(a.Name, 11.0, at: HorizontalAlignment.Center), 2.0, 2.0, 2.0));
		}
		// (open: a small mark under it, where a Mac's dock has it)
		Border dot = new Border { Width = Tone.Mac ? 4.0 : 14.0, Height = Tone.Mac ? 4.0 : 2.0, CornerRadius = new CornerRadius(Tone.Tiles ? 0.0 : 2.0), Background = Tone.Mac ? Tone.Ink2 : Tone.Accent, HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Hidden };
		s.Children.Add(Put(dot, 0.0, 1.0));
		string? key = Sample ? null : Habits.KeyFor(a);
		_dots.Add((key, dot));
		return Press(s, a.Name, delegate { Start(a, key); }, Tone.Mac ? 12.0 : null, tip: !named);
	}

	// Its window comes forward when there is one; otherwise it is started.
	private static void Start(PinnedApp a, string? key)
	{
		if (key == null || !Habits.IsOpen(key))
		{
			TaskbarPins.LaunchPin(a);
			return;
		}
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		Habits.WindowOf(key, hwnd => ui.BeginInvoke(DispatcherPriority.Send, (Action)delegate
		{
			if (hwnd == 0 || !WindowList.TryActivate(hwnd))
			{
				TaskbarPins.LaunchPin(a);
			}
		}));
	}

	internal static void IconLater(PinnedApp a, Image into, int px)
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			into.Source = AppInventory.LoadIcon(a.ExePath ?? a.LaunchPath, px);
			return;
		}
		Dispatcher ui = into.Dispatcher;
		Thread t = new Thread(delegate()
		{
			try
			{
				ImageSource? i = TaskbarWindow.IconOf(a, px);
				if (i is Freezable { IsFrozen: false, CanFreeze: true } f)
				{
					f.Freeze();
				}
				if (i is Freezable { IsFrozen: true })
				{
					ui.BeginInvoke(DispatcherPriority.Background, (Action)delegate { into.Source = i; });
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Widgets: icon '" + a.Name + "': " + ex.Message);
			}
		})
		{ IsBackground = true, Name = "WidgetIcon" };
		t.SetApartmentState(ApartmentState.STA);
		t.Start();
	}

	internal override long Next(long now) => Item.Get("apps") == null ? NextMinute(now) + 9 * 60000L : long.MaxValue;   // what is usual changes with the hour

	internal override void Menu(ContextMenu m)
	{
		List<PinnedApp>? own = Own();
		m.Items.Add(TaskbarContextMenu.Check("Choose by itself, from my use", own == null, delegate(bool on) { Keep(on ? null : Automatic(Most)); }));
		List<PinnedApp> all = Automatic(Most);
		foreach (PinnedApp o in own ?? new List<PinnedApp>())
		{
			if (all.All(x => x.LaunchPath != o.LaunchPath || x.Args != o.Args))
			{
				all.Add(o);
			}
		}
		foreach (PinnedApp p in TaskbarPins.Load())
		{
			if (all.Count < 24 && all.All(x => x.LaunchPath != p.LaunchPath || x.Args != p.Args))
			{
				all.Add(p);
			}
		}
		MenuItem[] rows = all.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).Select(p => TaskbarContextMenu.Check(p.Name, (own ?? Automatic(Most)).Any(x => x.LaunchPath == p.LaunchPath && x.Args == p.Args), delegate(bool on)
		{
			List<PinnedApp> list = Own() ?? Automatic(Most);
			list.RemoveAll(x => x.LaunchPath == p.LaunchPath && x.Args == p.Args);
			if (on)
			{
				if (list.Count >= Most)
				{
					list.RemoveAt(list.Count - 1);
				}
				list.Add(p);
			}
			Keep(list);
		})).ToArray();
		m.Items.Add(TaskbarContextMenu.Sub("Apps", 0xE71D, rows.Cast<object>().ToArray()));
	}

	internal override bool Drops => true;

	internal override bool Takes(IDataObject data) => ShellDropResolver.CanPin(data);

	internal override void Take(IDataObject data)
	{
		List<PinnedApp> list = Own() ?? Automatic(Most);
		foreach (PinnedApp p in ShellDropResolver.Resolve(data).Take(Most))
		{
			if (list.All(x => x.LaunchPath != p.LaunchPath || x.Args != p.Args))
			{
				if (list.Count >= Most)
				{
					list.RemoveAt(list.Count - 1);
				}
				list.Insert(0, p);
			}
		}
		Keep(list);
	}
}

// ===== notes

internal sealed class NotesView : WidgetView
{
	private TextBox? _text;

	private DispatcherTimer? _save;

	internal override bool Titled => true;

	internal override FrameworkElement Build()
	{
		string text = Sample ? "Call Maria about Sunday\nMilk, coffee, bread\nVideo at 18:30" : Item.Get("text") ?? "";
		double size = Tone.Shape == WidgetShape.Note ? 13.0 : 14.0;
		if (Sample)
		{
			TextBlock still = Text(text, size);
			still.TextWrapping = TextWrapping.Wrap;
			return new Border { ClipToBounds = true, Child = still };
		}
		FrameworkElementFactory inner = new FrameworkElementFactory(typeof(ScrollViewer)) { Name = "PART_ContentHost" };
		_text = new TextBox
		{
			Template = new ControlTemplate(typeof(TextBox)) { VisualTree = inner },
			Text = text,
			AcceptsReturn = true,
			TextWrapping = TextWrapping.Wrap,
			Background = Look.HitOnly,
			BorderThickness = default,
			Foreground = Tone.Ink,
			CaretBrush = Tone.Ink,
			SelectionBrush = Tone.Accent,
			FontFamily = Tone.Words,
			FontSize = size,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			ContextMenu = null,
			MaxLength = 20000,
			Margin = new Thickness(-2.0, 0.0, -6.0, 0.0)
		};
		System.Windows.Automation.AutomationProperties.SetName(_text, "Notes");
		_text.PreviewMouseDown += delegate
		{
			Owner?.StartWriting();
			_text.Focus();
		};
		_text.TextChanged += delegate
		{
			Item.Set["text"] = _text.Text;
			_save ??= Later();
			_save.Stop();
			_save.Start();
		};
		TextBlock hint = Text("Click to write", size, Tone.Ink2);
		hint.IsHitTestVisible = false;
		hint.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
		_text.GotKeyboardFocus += delegate { hint.Visibility = Visibility.Collapsed; };
		_text.LostKeyboardFocus += delegate { hint.Visibility = _text.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
		return new Grid { Children = { hint, _text } };
	}

	private DispatcherTimer Later()
	{
		DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1.0) };
		t.Tick += delegate
		{
			t.Stop();
			Changed?.Invoke();
		};
		return t;
	}

	internal override void Dispose()
	{
		if (_save is { IsEnabled: true })
		{
			_save.Stop();
			Changed?.Invoke();
		}
	}
}

// ===== photo

internal sealed class PhotoView : WidgetView
{
	private Grid? _host;

	internal override bool Bleeds => true;

	internal override bool Drops => true;

	internal override FrameworkElement Build()
	{
		_host = new Grid { Background = Look.HitOnly };
		if (Tone.Eleven)
		{
			_host.Clip = new RectangleGeometry(new Rect(0.0, 0.0, Room.Width, Room.Height), Tone.Inner, Tone.Inner);
		}
		return _host;
	}

	internal override void Refresh()
	{
		if (_host == null)
		{
			return;
		}
		_host.Children.Clear();
		string? path = Sample ? TaskbarTheme.DiagnosticsWallpaperPath : Item.Get("path");
		if (path == null)
		{
			_host.Children.Add(Put(Empty(0xE91B, "A picture of your own", button: "Choose", click: Choose), Tone.Edge, 0.0, Tone.Edge, Tone.Tiles ? 22.0 : 0.0));
			return;
		}
		(double w, double h) = (Room.Width, Room.Height);
		Image into = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		RenderOptions.SetBitmapScalingMode(into, BitmapScalingMode.HighQuality);
		_host.Children.Add(into);
		if (Sample)
		{
			into.Source = Load(path, w, h);
			return;
		}
		Dispatcher ui = _host.Dispatcher;
		Task.Run(delegate
		{
			BitmapSource? made = null;
			try
			{
				made = Load(path, w * 1.5, h * 1.5);
			}
			catch (Exception ex)
			{
				Logger.Log("Widgets: photo: " + ex.Message);
			}
			ui.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				into.Source = made;
				if (made == null && _host != null)
				{
					_host.Children.Add(Put(Empty(0xE91B, "The picture is not there any more", button: "Choose another", click: Choose), Tone.Edge, 0.0, Tone.Edge));
				}
			});
		});
	}

	// Only as many pixels as the card needs are kept.
	private static BitmapSource Load(string path, double w, double h)
	{
		using FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
		BitmapFrame head = BitmapFrame.Create(f, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
		double k = Math.Min(1.0, Math.Max(w / head.PixelWidth, h / head.PixelHeight));
		int turn = 0;
		try
		{
			turn = (head.Metadata as BitmapMetadata)?.GetQuery("System.Photo.Orientation") is ushort o ? o : 0;
		}
		catch
		{
		}
		int wide = Math.Max(16, (int)Math.Ceiling(head.PixelWidth * k));
		f.Position = 0;
		BitmapImage i = new BitmapImage();
		i.BeginInit();
		i.CacheOption = BitmapCacheOption.OnLoad;
		i.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
		i.DecodePixelWidth = wide;
		i.Rotation = turn switch { 6 => Rotation.Rotate90, 3 => Rotation.Rotate180, 8 => Rotation.Rotate270, _ => Rotation.Rotate0 };
		i.StreamSource = f;
		i.EndInit();
		i.Freeze();
		return i;
	}

	private void Choose()
	{
		Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { Title = "Choose a picture", Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.heic;*.tif;*.tiff|All files|*.*" };
		if (d.ShowDialog() == true)
		{
			Use(d.FileName);
		}
	}

	private void Use(string path)
	{
		Item.Set["path"] = path;
		Changed?.Invoke();
		Refresh();
	}

	internal override void Menu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Leaf("Choose a picture", 0xE91B, Choose));
	}

	internal override bool Takes(IDataObject data) => data.GetDataPresent(DataFormats.FileDrop);

	internal override void Take(IDataObject data)
	{
		if (data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
		{
			Use(files[0]);
		}
	}
}
