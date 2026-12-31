#nullable enable

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Win81Layer;

// The screens get warmer in the evening, from sunset to sunrise, between two hours or always: less blue light late in the day.
internal static class EveningLight
{
	internal const string Sunset = "Sun", Hours = "Hours", Always = "Always";

	// It comes and goes this slowly by itself.
	internal const double GlideMinutes = 30.0;

	private static readonly object Gate = new object();

	private static Timer? _timer;

	private static DateTime _offUntil = DateTime.MinValue;

	private static int _mode;   // the warmth a mode asks for (WorkModes), 0 none

	private static bool _begun, _away, _flux;

	private static long _fluxAsked = long.MinValue / 2;

	private static nint _front;

	// Something about it changed: the page and the tile draw themselves again.
	internal static event Action? Told;

	internal static Func<DateTime> Clock = () => DateTime.Now;

	internal static Func<(double Lat, double Lon)?>? QaPlace;

	internal static bool Wanted => SettingsStore.FastSnapshot.EveningLight;

	// It colours the screens at this moment.
	internal static bool Lit => ScreenLight.To != Light.Plain;

	internal static bool Flux => _flux;

	internal static DateTime OffUntil => _offUntil;

	// ---- when (pure)

	// How much of the evening it is: 0 day, 1 evening. from and to in minutes of the day; half an hour to come and to go.
	internal static double Level(double minute, double from, double to)
	{
		double since = Wrap(minute - from), whole = Wrap(to - from);
		if (whole == 0.0)
		{
			return 0.0;
		}
		double glide = Math.Min(GlideMinutes, whole / 2.0);
		return since >= whole ? 0.0 : Math.Min(1.0, Math.Min(since / glide, (whole - since) / glide));
	}

	private static double Wrap(double m) => (m % 1440.0 + 1440.0) % 1440.0;

	// The minutes of the day the sun rises and sets (NOAA's short form, to about two minutes). Up: it does not set; down: it
	// does not rise.
	internal static (double Rise, double Set, bool Up, bool Down) Sun(DateTime day, double lat, double lon, double hoursFromUtc)
	{
		double g = 2.0 * Math.PI / (DateTime.IsLeapYear(day.Year) ? 366.0 : 365.0) * (day.DayOfYear - 1);
		double eq = 229.18 * (0.000075 + 0.001868 * Math.Cos(g) - 0.032077 * Math.Sin(g) - 0.014615 * Math.Cos(2 * g) - 0.040849 * Math.Sin(2 * g));
		double tilt = 0.006918 - 0.399912 * Math.Cos(g) + 0.070257 * Math.Sin(g) - 0.006758 * Math.Cos(2 * g) + 0.000907 * Math.Sin(2 * g) - 0.002697 * Math.Cos(3 * g) + 0.00148 * Math.Sin(3 * g);
		double rad = Math.PI / 180.0;
		double c = Math.Cos(90.833 * rad) / (Math.Cos(lat * rad) * Math.Cos(tilt)) - Math.Tan(lat * rad) * Math.Tan(tilt);
		if (c < -1.0 || c > 1.0)
		{
			return (0.0, 0.0, c < -1.0, c > 1.0);
		}
		double half = Math.Acos(c) / rad * 4.0, noon = 720.0 - 4.0 * lon - eq + hoursFromUtc * 60.0;
		return (Wrap(noon - half), Wrap(noon + half), false, false);
	}

	internal static double Minutes(string? hour, double otherwise) => TimeSpan.TryParseExact(hour, new[] { "h\\:mm", "hh\\:mm" }, CultureInfo.InvariantCulture, out TimeSpan t) ? t.TotalMinutes : otherwise;

	// Where the sun is looked at from: the city of the weather, else as far east as the clock says and in the middle north.
	internal static (double Lat, double Lon, bool Known) Place()
	{
		if (QaPlace != null)
		{
			return QaPlace() is (double a, double o) ? (a, o, true) : (40.0, 0.0, false);
		}
		string city = SettingsStore.FastSnapshot.WeatherCity ?? "";
		if (_place.City == city && _place.Known)
		{
			return (_place.Lat, _place.Lon, true);
		}
		if (WeatherService.LoadCached(city) is WeatherService.Result { Latitude: double lat, Longitude: double lon })
		{
			_place = (city, lat, lon, true);
			return (lat, lon, true);
		}
		return (40.0, TimeZoneInfo.Local.BaseUtcOffset.TotalHours * 15.0, false);
	}

	private static (string City, double Lat, double Lon, bool Known) _place = ("", 0.0, 0.0, false);

	// The hours it lasts today, in minutes of the day. Null: all day; from = to: not at all.
	internal static (double From, double To)? Span(AppSettings s, DateTime now)
	{
		switch (s.EveningWhen)
		{
		case Always:
			return null;
		case Hours:
			return (Minutes(s.EveningFrom, 1260.0), Minutes(s.EveningTo, 420.0));
		default:
			(double lat, double lon, _) = Place();
			(double rise, double set, bool up, bool down) = Sun(now.Date, lat, lon, TimeZoneInfo.Local.GetUtcOffset(now).TotalHours);
			return down ? null : up ? (0.0, 0.0) : (Wrap(set - GlideMinutes / 2.0), Wrap(rise + GlideMinutes / 2.0));
		}
	}

	internal static double LevelNow(AppSettings s, DateTime now) => Span(s, now) is (double from, double to) ? Level(now.TimeOfDay.TotalMinutes, from, to) : 1.0;

	internal static Light Target(AppSettings s, DateTime now, int mode, bool off, bool away)
	{
		if (away)
		{
			return Light.Plain;
		}
		double level = s.EveningLight && !off ? LevelNow(s, now) : 0.0;
		Light l = Light.Plain.Towards(Light.Of(s.EveningKelvin).Dimmed(1.0 - Math.Clamp(s.EveningDim, 0, 60) / 100.0), level);
		if (mode > 0)
		{
			Light m = Light.Of(mode);
			l = new Light(Math.Min(l.R, m.R), Math.Min(l.G, m.G), Math.Min(l.B, m.B));
		}
		return l;
	}

	// ---- on

	// After the launcher has started: what an earlier one left behind first.
	internal static void Begin()
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		AppSettings s = SettingsStore.FastSnapshot;
		if (!s.EveningLight && s.ScreenDims.Length == 0 && _mode == 0 && !File.Exists(ScreenLight.World.Kept))
		{
			_begun = true;
			return;
		}
		Task.Run(delegate
		{
			foreach ((string screen, double dim) in DimsOf(s.ScreenDims))
			{
				ScreenLight.Dim(screen, dim);
			}
			bool on = Target(s, Clock(), _mode, false, false) != Light.Plain || s.ScreenDims.Length > 0;
			bool goes = ScreenLight.Recover(on);
			_begun = true;
			Look(goes ? 0 : 1200);   // (it was on until a moment ago: no way there from the plain light)
		});
	}

	internal static void Changed(int ms = 500)
	{
		if (!_begun)
		{
			return;
		}
		Task.Run(() => Look(ms));
	}

	// Works out what the screens are to show now, and when to look again.
	private static void Look(int ms)
	{
		lock (Gate)
		{
			AppSettings s = SettingsStore.FastSnapshot;
			DateTime now = Clock();
			bool any = s.EveningLight || _mode > 0;
			if (any && Environment.TickCount64 - _fluxAsked > 300000L)
			{
				_fluxAsked = Environment.TickCount64;
				bool flux = FluxRuns();
				if (flux != _flux)
				{
					_flux = flux;
					Logger.Log("Evening light: f.lux " + (flux ? "is running, so the screens are left to it" : "is gone"));
				}
			}
			Light to = _flux ? Light.Plain : _try is Light seen && Environment.TickCount64 < _tryUntil ? seen : Target(s, now, _mode, now < _offUntil, _away);
			bool was = Lit;
			if (to != ScreenLight.To)
			{
				ScreenLight.Go(to, ms);
			}
			else
			{
				ScreenLight.Again();
			}
			if (!any && s.ScreenDims.Length == 0)
			{
				_timer?.Change(Timeout.Infinite, Timeout.Infinite);
			}
			else
			{
				// (while it comes or goes a little every few seconds, too little to be seen; else once a minute, to see that a
				// screen has not lost it)
				double level = s.EveningLight ? LevelNow(s, now) : 0.0;
				_timer ??= new Timer(delegate { Look(0); });
				_timer.Change(level > 0.0 && level < 1.0 && !_away ? 4000 : 60000, Timeout.Infinite);
			}
			if (was != Lit)
			{
				Told?.Invoke();
			}
		}
	}

	private static Light? _try;

	private static long _tryUntil;

	// The user is choosing: the screens show it at once, whatever the hour, and go back to theirs two seconds after.
	internal static void Try(int kelvin, int dim)
	{
		if (!_begun || _flux)
		{
			return;
		}
		_try = Light.Of(kelvin).Dimmed(1.0 - Math.Clamp(dim, 0, 60) / 100.0);
		_tryUntil = Environment.TickCount64 + 2000L;
		ScreenLight.Go(_try.Value, 120);
		_back ??= new Timer(delegate
		{
			_try = null;
			Look(700);
		});
		_back.Change(2050, Timeout.Infinite);
	}

	private static Timer? _back;

	private static bool FluxRuns()
	{
		Process[] all = Process.GetProcessesByName("flux");
		foreach (Process p in all)
		{
			p.Dispose();
		}
		return all.Length > 0;
	}

	// The switch of the tile and the page.
	internal static void Set(bool on)
	{
		HubSettings.Update(s => s.EveningLight = on);
		_offUntil = DateTime.MinValue;
		Changed();
		Told?.Invoke();
	}

	// Off for a while, or (MinValue) on again.
	internal static void Pause(DateTime until)
	{
		_offUntil = until;
		Changed();
		Told?.Invoke();
	}

	// Until it would have ended by itself.
	internal static DateTime Morning(AppSettings s, DateTime now)
	{
		double to = Span(s, now)?.To ?? 420.0;
		DateTime at = now.Date.AddMinutes(to);
		return at > now ? at : at.AddDays(1.0);
	}

	// What the tile clicks through: on in the evening, off until the morning, on again.
	internal static void Toggle()
	{
		AppSettings s = SettingsStore.FastSnapshot;
		if (!s.EveningLight)
		{
			Set(true);
		}
		else if (Lit)
		{
			Pause(Morning(s, Clock()));
		}
		else if (Clock() < _offUntil)
		{
			Pause(DateTime.MinValue);
		}
		else
		{
			Set(false);
		}
	}

	internal static string Status()
	{
		AppSettings s = SettingsStore.FastSnapshot;
		if (!s.EveningLight)
		{
			return _mode > 0 && Lit ? "On" : "Off";
		}
		return Clock() < _offUntil ? "Off till morning" : Lit ? "On" : Span(s, Clock()) is (double from, double to) && from != to ? "At " + Hour(from) : "Off";
	}

	internal static string Hour(double minutes) => DateTime.Today.AddMinutes(Math.Round(minutes)).ToString("t", CultureInfo.CurrentCulture);

	internal static void Mode(int kelvin)
	{
		if (_mode != kelvin)
		{
			_mode = kelvin;
			Changed(1500);
		}
	}

	// ---- colours that must be right: a game, or one of the user's programs in front

	// Once per tick of the shell clock (UI thread): costs nothing while the window in front stays the same.
	internal static void Front()
	{
		AppSettings s = SettingsStore.FastSnapshot;
		if (!_begun || (!s.EveningLight && _mode == 0))
		{
			return;
		}
		bool away = s.EveningNotGames && Slipstream.Playing;
		if (!away && s.EveningNot.Length > 0)
		{
			nint w = GetForegroundWindow();
			if (w == _front && w != 0)
			{
				return;
			}
			_front = w;
			string path = w == 0 ? "" : Slipstream.ProgramOf(w);
			away = path.Length > 0 && Slipstream.ListOf(s.EveningNot).Contains(path, StringComparer.OrdinalIgnoreCase);
		}
		else
		{
			_front = 0;
		}
		if (away != _away)
		{
			_away = away;
			Changed(350);
		}
	}

	// ---- screens that take no orders about their brightness

	internal static (string Screen, double Dim)[] DimsOf(string? kept) => (kept ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=')).Where(p => p.Length == 2 && int.TryParse(p[1], out _)).Select(p => (p[0], Math.Clamp(int.Parse(p[1]), 20, 100) / 100.0)).ToArray();

	internal static void DimScreen(string screen, int percent, bool keep)
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		ScreenLight.Dim(screen, percent / 100.0);
		if (keep)
		{
			HubSettings.Update(s => s.ScreenDims = string.Join('|', DimsOf(s.ScreenDims).Where(d => !d.Screen.Equals(screen, StringComparison.OrdinalIgnoreCase)).Select(d => d.Screen + "=" + (int)Math.Round(d.Dim * 100.0)).Concat(percent < 100 ? new[] { screen + "=" + Math.Clamp(percent, 20, 100) } : Array.Empty<string>())));
			Changed(0);
		}
	}

	// Windows has given the screens new modes, or the computer has woken up.
	internal static void ScreensChanged()
	{
		if (_begun && (Lit || SettingsStore.FastSnapshot.ScreenDims.Length > 0))
		{
			Task.Delay(700).ContinueWith(delegate { Look(0); });
		}
	}

	// restarts: the next launcher takes over in a moment, and the light stays as it is until then.
	internal static void End(bool restarts)
	{
		_begun = false;
		_timer?.Dispose();
		_timer = null;
		if (!restarts && ScreenLight.Changed)
		{
			ScreenLight.End();
		}
	}

	[System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetForegroundWindow();
}
