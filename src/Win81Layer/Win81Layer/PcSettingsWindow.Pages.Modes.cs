#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Win81Layer;

// "Focus and modes": starting them, what each does, and the hours it begins by itself. And "Evening light".
public partial class PcSettingsWindow
{
	private string _modeShown = "";

	private static readonly int[] ModeEnds = { 0, 15, 25, 30, 45, 60, 90, 120, 180, 240 }, ModeSleeps = { 0, 15, 30, 45, 60, 90, 120 }, ModeWork = { 15, 20, 25, 30, 40, 45, 50, 60, 90 }, ModeRest = { 3, 5, 10, 15, 20, 30 }, ModeRounds = { 2, 3, 4, 5, 6, 8 };

	private static readonly (int Kelvin, string Name)[] ModeWarm = { (0, "As it is"), (4200, "A little warm"), (3400, "Warm"), (2700, "Very warm"), (2300, "Candle light"), (1900, "Embers") };

	private ScrollViewer ModesPage()
	{
		Pg pg = new Pg(this, "modes");
		if (_modeShown.Length == 0)
		{
			_modeShown = WorkModes.Now?.Mode.Id ?? WorkModes.Last;
		}
		WorkModes.Running? now = WorkModes.Now;
		int today = WorkModes.Today;
		pg.Header("Modes");
		foreach (WorkMode made in WorkModes.Made)
		{
			WorkMode m = WorkModes.Of(made.Id);
			bool on = now?.Mode.Id == m.Id;
			string hours = m.From.Length > 0 && m.Until.Length > 0 ? ". By itself from " + Hour(m.From) + " to " + Hour(m.Until) : "";
			pg.Add(ButtonRow("modes." + m.Id, on ? "End" : "Start", delegate
			{
				if (on)
				{
					WorkModes.End();
				}
				else
				{
					WorkModes.Start(m.Id);
				}
				RebuildCurrentPage();
			}, on ? ModeMenu.Line(now!).Replace(m.Name + ", ", "", StringComparison.Ordinal) is string line && line != m.Name ? "On, " + line : "On" : m.About + hours, accent: on));
		}
		if (today > 0)
		{
			pg.Add(InfoRow("modes.today", WorkModes.Length(today)));
		}

		pg.Header("What it does");
		string[] names = WorkModes.Made.Select(m => m.Name).ToArray();
		pg.Add(ChoiceRow("modes.which", names, Math.Max(0, Array.FindIndex(WorkModes.Made, m => m.Id == _modeShown)), delegate(int i)
		{
			_modeShown = WorkModes.Made[i].Id;
			RebuildCurrentPage();
		}));
		string id = _modeShown;
		WorkMode w = WorkModes.Of(id);
		void Put(string what, string? value) => WorkModes.Set(id + "." + what, value);
		void PutOn(string what, bool v) => Put(what, v ? "1" : "0");
		FrameworkElement Among(string row, string what, int[] choices, int value, Func<int, string> name, string? secondary = null, string? help = null)
		{
			int[] c = choices.Contains(value) ? choices : choices.Append(value).OrderBy(x => x).ToArray();
			return ChoiceRow(row, c.Select(name).ToArray(), Array.IndexOf(c, value), i => Put(what, c[i].ToString(System.Globalization.CultureInfo.InvariantCulture)), secondary: secondary, help: help);
		}
		if (w.Work > 0)
		{
			pg.Add(Among("modes.work", "work", ModeWork, w.Work, WorkModes.Length));
			pg.Add(Among("modes.rest", "rest", ModeRest, w.Rest, WorkModes.Length));
			pg.Add(Among("modes.rounds", "rounds", ModeRounds, w.Rounds, n => n + " rounds", secondary: "Then a longer rest"));
			pg.Add(Among("modes.longrest", "longrest", ModeRest, w.LongRest, WorkModes.Length));
			pg.Add(ToggleRow("modes.sound", w.Sound, v => PutOn("sound", v)));
		}
		pg.Add(SliderRow("modes.dim", 0.0, 85.0, w.Dim, v => Later(() => Put("dim", v.ToString(System.Globalization.CultureInfo.InvariantCulture))), v => v == 0 ? "Not darker" : v + " % darker", help: "A dark sheet lies right behind the window in use. It lets the mouse through, goes for films and games over the whole screen, and does not show in pictures and recordings of the screen."));
		if (System.Windows.Forms.Screen.AllScreens.Length > 1)
		{
			pg.Add(ToggleRow("modes.all", w.AllScreens, v => PutOn("all", v)));
		}
		pg.Add(ToggleRow("modes.quiet", w.Quiet, v => PutOn("quiet", v), "Windows' own Do not disturb goes on with the mode, and off again after it if it was off before.", secondary: Notices.Ours ? "Notifications wait in the list" : "Notifications wait in the notification centre"));
		pg.Add(ToggleRow("modes.nocards", w.NoCards, v => PutOn("nocards", v)));
		pg.Add(ChoiceRow("modes.warm", ModeWarm.Select(x => x.Name).ToArray(), Math.Max(0, Array.FindIndex(ModeWarm, x => x.Kelvin == w.Warm)), i => Put("warm", ModeWarm[i].Kelvin.ToString(System.Globalization.CultureInfo.InvariantCulture))));
		pg.Add(ToggleRow("modes.pause", w.Pause, v => PutOn("pause", v)));
		pg.Add(ToggleRow("modes.awake", w.Awake, v => PutOn("awake", v)));
		pg.Add(Among("modes.ends", "minutes", ModeEnds, w.Minutes, n => n == 0 ? "When I end it" : "After " + WorkModes.Length(n)));
		pg.Add(Among("modes.sleep", "sleep", ModeSleeps, w.Sleep, n => n == 0 ? "Stays on" : "Sleeps after " + WorkModes.Length(n), secondary: w.Sleep > 0 ? "It says so a minute before, and can be put off" : null));

		pg.Header("By itself");
		bool hours2 = w.From.Length > 0 && w.Until.Length > 0;
		pg.Add(ToggleRow("modes.hours", hours2, delegate(bool v)
		{
			Put("from", v ? id == "winddown" ? "22:30" : "09:00" : null);
			Put("until", v ? id == "winddown" ? "07:00" : "13:00" : null);
			RebuildCurrentPage();
		}, secondary: hours2 ? null : "Every day at the same time"));
		if (hours2)
		{
			pg.Add(HourRow("modes.from", w.From, v => Put("from", v)));
			pg.Add(HourRow("modes.until", w.Until, v => Put("until", v)));
		}

		pg.Header("More");
		pg.Add(ToggleRow("modes.card", WorkModes.Get("quietly") != "1", v => WorkModes.Set("quietly", v ? null : "1"), secondary: "A small card at the top of the screen. The end of a round shows in any case"));
		pg.Add(DrillRow("modes.evening", EveningLight.Status(), delegate { Navigate("displays/evening", null, push: true); }, "Warmer screens from sunset to sunrise"));
		pg.Add(ButtonRow("modes.reset", "Put back", delegate
		{
			foreach (string key in new[] { "dim", "all", "quiet", "nocards", "warm", "awake", "pause", "minutes", "work", "rest", "longrest", "rounds", "sleep", "sound", "from", "until" })
			{
				if (WorkModes.Get(id + "." + key) != null)
				{
					WorkModes.Set(id + "." + key, null);
				}
			}
			RebuildCurrentPage();
		}, w.Name + " as it was made"));
		pg.Footnote("Started here, from the Focus tile of the Action Center, from the search or from the menu of the logo. While one is on, its sign stands beside the clock.");
		return pg.Done();
	}

	private static string Hour(string h) => EveningLight.Hour(EveningLight.Minutes(h, 0.0));

	private static readonly string[] HalfHours = Enumerable.Range(0, 48).Select(i => (i / 2).ToString("00") + (i % 2 == 0 ? ":00" : ":30")).ToArray();

	private FrameworkElement HourRow(string row, string value, Action<string> set)
	{
		string[] all = HalfHours.Contains(value) ? HalfHours : HalfHours.Append(value).OrderBy(h => h, StringComparer.Ordinal).ToArray();
		return ChoiceRow(row, all.Select(Hour).ToArray(), Array.IndexOf(all, value), i => set(all[i]), width: 140.0);
	}

	private DispatcherTimer? _later;

	private Action? _laterDo;

	// A slider that is being moved: what it means is kept once it rests.
	private void Later(Action act)
	{
		_laterDo = act;
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			act();
			return;
		}
		if (_later == null)
		{
			_later = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250.0) };
			_later.Tick += delegate
			{
				_later!.Stop();
				_laterDo?.Invoke();
			};
		}
		_later.Stop();
		_later.Start();
	}

	private ScrollViewer EveningPage()
	{
		Pg pg = new Pg(this, "displays/evening");
		AppSettings s = SettingsStore.FastSnapshot;
		(double From, double To)? span = EveningLight.Span(s, DateTime.Now);
		string when = span is not (double from, double to) ? "All day" : from == to ? "The sun does not set today" : EveningLight.Hour(from) + " to " + EveningLight.Hour(to) + ", and it comes and goes slowly";
		pg.Header("Evening light");
		pg.Add(ToggleRow("evening.on", s.EveningLight, delegate(bool v)
		{
			EveningLight.Set(v);
			RebuildCurrentPage();
		}, "Less blue in the picture late in the day. It is done by the graphics card, so it costs nothing, and pictures and recordings of the screen keep their own colours.", secondary: s.EveningLight ? when : "Off"));
		if (EveningLight.Flux)
		{
			pg.Add(InlineNote("f.lux is running and does this already, so it is left to it. Close f.lux to use this one."));
		}
		if (s.EveningLight && (EveningLight.Lit || EveningLight.OffUntil > DateTime.Now))
		{
			bool off = EveningLight.OffUntil > DateTime.Now;
			pg.Add(ButtonRow("evening.off", off ? "Turn on" : "Turn off", delegate
			{
				EveningLight.Pause(off ? DateTime.MinValue : EveningLight.Morning(SettingsStore.FastSnapshot, DateTime.Now));
				RebuildCurrentPage();
			}, off ? "Off until " + EveningLight.OffUntil.ToString("t", System.Globalization.CultureInfo.CurrentCulture) : "It comes back the next evening"));
		}
		string[] ids = { EveningLight.Sunset, EveningLight.Hours, EveningLight.Always };
		bool known = EveningLight.Place().Known;
		pg.Add(ChoiceRow("evening.when", new[] { "Sunset to sunrise", "Between two hours", "Always" }, Math.Max(0, Array.IndexOf(ids, s.EveningWhen)), delegate(int i)
		{
			HubSettings.Update(x => x.EveningWhen = ids[i]);
			EveningLight.Changed();
			RebuildCurrentPage();
		}, secondary: s.EveningWhen is EveningLight.Hours or EveningLight.Always ? null : known ? "By the sun in " + s.WeatherCity : "About, by the clock. Choose a city under Start & search for the right time"));
		if (s.EveningWhen == EveningLight.Hours)
		{
			pg.Add(HourRow("evening.from", s.EveningFrom, delegate(string v) { HubSettings.Update(x => x.EveningFrom = v); EveningLight.Changed(); }));
			pg.Add(HourRow("evening.to", s.EveningTo, delegate(string v) { HubSettings.Update(x => x.EveningTo = v); EveningLight.Changed(); }));
		}
		pg.Add(SliderRow("evening.warmth", 19.0, 60.0, s.EveningKelvin / 100.0, delegate(int v)
		{
			EveningLight.Try(v * 100, SettingsStore.FastSnapshot.EveningDim);
			Later(delegate { HubSettings.Update(x => x.EveningKelvin = v * 100); });
		}, v => v * 100 + " K, " + (v < 23 ? "embers" : v < 27 ? "candle light" : v < 32 ? "a bulb" : v < 40 ? "warm white" : v < 50 ? "early sun" : "nearly as it is")));
		pg.Add(SliderRow("evening.dim", 0.0, 60.0, s.EveningDim, delegate(int v)
		{
			EveningLight.Try(SettingsStore.FastSnapshot.EveningKelvin, v);
			Later(delegate { HubSettings.Update(x => x.EveningDim = v); });
		}, v => v == 0 ? "As bright as by day" : v + " % darker"));
		if (ScreenLight.Reach < 0.99)
		{
			pg.Add(InlineNote("Windows does not let programs go that far on this computer, so it stops a little earlier."));
		}

		pg.Header("Where the colours must be right");
		pg.Add(ToggleRow("evening.games", s.EveningNotGames, delegate(bool v) { HubSettings.Update(x => x.EveningNotGames = v); }));
		foreach (string path in Slipstream.ListOf(s.EveningNot))
		{
			pg.Add(PathRow(path, "Not while it is in front", "Remove", delegate { HubSettings.Update(x => x.EveningNot = Slipstream.WithPath(x.EveningNot, path, false)); }));
		}
		pg.Add(ButtonRow("evening.not", "Choose", delegate
		{
			Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { Title = "Choose the program", Filter = "Programs (*.exe)|*.exe", CheckFileExists = true };
			if (d.ShowDialog(this) == true)
			{
				HubSettings.Update(x => x.EveningNot = Slipstream.WithPath(x.EveningNot, d.FileName, true));
				RebuildCurrentPage();
			}
		}, "For photos, video and design"));

		pg.Header("Windows");
		pg.Add(LinkRow("displays.nightlight", "Windows' own. One of the two is enough"));
		return pg.Done();
	}

	// A screen that takes no orders about its own brightness gets a darker picture instead.
	private FrameworkElement SoftBrightness(string title, string device)
	{
		int now = (int)Math.Round(EveningLight.DimsOf(SettingsStore.FastSnapshot.ScreenDims).Where(d => d.Screen.Equals(device, StringComparison.OrdinalIgnoreCase)).Select(d => d.Dim).DefaultIfEmpty(1.0).First() * 100.0);
		return SliderRow("displays.soft:" + device, 20.0, 100.0, now, delegate(int v)
		{
			EveningLight.DimScreen(device, v, keep: false);
			Later(() => EveningLight.DimScreen(device, v, keep: true));
		}, v => v + "%", help: "This screen does not let the computer change its own brightness, so the picture gets darker instead. For less light also turn it down on the screen itself.", title: title);
	}
}
