#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Win81Layer;

// What one mode does. Each of these can be changed in PC settings; what is not said there is as written here.
internal sealed record WorkMode(string Id, string Name, char Glyph, string About)
{
	internal int Dim { get; init; }            // everything but the window in use gets darker, by this percent

	internal bool AllScreens { get; init; } = true;

	internal bool Quiet { get; init; }         // Windows' "Do not disturb"

	internal bool NoCards { get; init; }       // the cards on the desktop go

	internal int Warm { get; init; }           // the screens' white in kelvin, 0 as they are

	internal bool Awake { get; init; }         // the screens and the computer stay on

	internal bool Pause { get; init; }         // what plays stops when the mode begins

	internal int Minutes { get; init; }        // it ends after so long; 0 when it is ended

	internal int Work { get; init; }           // rounds of work and rest, in minutes; 0 none

	internal int Rest { get; init; }

	internal int LongRest { get; init; }

	internal int Rounds { get; init; }

	internal int Sleep { get; init; }          // the computer goes to sleep after so many minutes; 0 never

	internal bool Sound { get; init; }         // a soft sound when a round is over

	internal string From { get; init; } = "";  // begins and ends by itself at these hours

	internal string Until { get; init; } = "";
}

// Focus, study, winding down and recording: one click sets the computer up for it, another puts everything back.
internal static class WorkModes
{
	internal static readonly WorkMode[] Made =
	{
		new WorkMode("focus", "Focus", '\uE7B3', "One window at a time") { Dim = 45, Quiet = true, NoCards = true },
		new WorkMode("study", "Study", '\uE7BE', "Rounds of work with a rest between them") { Dim = 35, Quiet = true, NoCards = true, Work = 25, Rest = 5, LongRest = 15, Rounds = 4, Sound = true },
		new WorkMode("winddown", "Wind down", '\uE708', "Warm and quiet before sleep") { Quiet = true, Warm = 2300 },
		new WorkMode("recording", "Recording", '\uE7C8', "Nothing comes up on the screen, and it stays on") { Quiet = true, NoCards = true, Awake = true }
	};

	// ---- what the user changed

	private static string? _read;

	private static Dictionary<string, string> _kept = new Dictionary<string, string>(StringComparer.Ordinal);

	private static Dictionary<string, string> Kept()
	{
		string text = SettingsStore.FastSnapshot.ModesKept ?? "";
		if (!ReferenceEquals(text, _read))
		{
			_kept = text.Split('\n').Select(l => (l, l.IndexOf('='))).Where(l => l.Item2 > 0).GroupBy(l => l.l.Substring(0, l.Item2), StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last().l.Substring(g.Last().Item2 + 1), StringComparer.Ordinal);
			_read = text;
		}
		return _kept;
	}

	internal static string? Get(string key) => Kept().GetValueOrDefault(key);

	internal static void Set(string key, string? value)
	{
		Dictionary<string, string> all = new Dictionary<string, string>(Kept(), StringComparer.Ordinal);
		if (value == null)
		{
			all.Remove(key);
		}
		else
		{
			all[key] = value;
		}
		string text = string.Join('\n', all.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + "=" + k.Value));
		HubSettings.Update(s => s.ModesKept = text);
		Again();
	}

	internal static WorkMode Of(string id)
	{
		WorkMode m = Made.FirstOrDefault(x => x.Id == id) ?? Made[0];
		int N(string what, int otherwise, int least, int most) => int.TryParse(Get(m.Id + "." + what), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? Math.Clamp(v, least, most) : otherwise;
		bool B(string what, bool otherwise) => Get(m.Id + "." + what) is string v ? v == "1" : otherwise;
		return m with
		{
			Dim = N("dim", m.Dim, 0, 85),
			AllScreens = B("all", m.AllScreens),
			Quiet = B("quiet", m.Quiet),
			NoCards = B("nocards", m.NoCards),
			Warm = N("warm", m.Warm, 0, 6500),
			Awake = B("awake", m.Awake),
			Pause = B("pause", m.Pause),
			Minutes = N("minutes", m.Minutes, 0, 1440),
			Work = m.Work == 0 ? 0 : N("work", m.Work, 1, 240),
			Rest = N("rest", m.Rest, 1, 120),
			LongRest = N("longrest", m.LongRest, 1, 120),
			Rounds = N("rounds", m.Rounds, 1, 12),
			Sleep = N("sleep", m.Sleep, 0, 600),
			Sound = B("sound", m.Sound),
			From = Get(m.Id + ".from") ?? m.From,
			Until = Get(m.Id + ".until") ?? m.Until
		};
	}

	// ---- now

	internal sealed class Running
	{
		internal WorkMode Mode = null!;

		internal DateTime Began;

		internal DateTime? Ends;       // the whole of it

		internal int Round = 1;

		internal bool Resting;

		internal DateTime? Turns;      // this round or this rest

		internal TimeSpan? Held;       // paused, with this much left of the round

		internal DateTime? Sleeps;

		internal bool Told;            // that the computer goes to sleep in a minute

		internal bool ByItself;        // it began at its hour, and ends at its other one

		internal string? QuietBefore;  // what Windows' "Do not disturb" was, if it was changed

		internal bool Asked;           // it was asked for once: what the user does with it after that is theirs
	}

	internal static Running? Now { get; private set; }

	// It began, ended or went on: the bars, the tile and the page.
	internal static event Action? Changed;

	internal static Func<DateTime> Clock = () => DateTime.Now;

	internal static Hands Do = new Hands();

	private static DispatcherTimer? _timer;

	// The hours of the modes that begin by themselves: which day each last did, so that one ended by hand stays ended.
	private static readonly Dictionary<string, DateTime> ByHour = new Dictionary<string, DateTime>(StringComparer.Ordinal);

	internal static string Last => Get("last") is string id && Made.Any(m => m.Id == id) ? id : "focus";

	internal static void Start(string id, int? minutes = null, bool byItself = false)
	{
		WorkMode m = Of(id);
		string? quiet = null;
		if (Now is Running old)
		{
			quiet = old.QuietBefore;
			Undo(old, m);
		}
		DateTime now = Clock();
		int whole = minutes ?? m.Minutes;
		Running r = new Running { Mode = m, Began = now, Ends = whole > 0 ? now.AddMinutes(whole) : null, Turns = m.Work > 0 ? now.AddMinutes(m.Work) : null, Sleeps = m.Sleep > 0 ? now.AddMinutes(m.Sleep) : null, ByItself = byItself, QuietBefore = m.Quiet ? quiet : null, Asked = m.Quiet && quiet != null };
		if (byItself && EveningLight.Minutes(m.Until, -1.0) is double until && until >= 0.0)
		{
			DateTime at = now.Date.AddMinutes(until);
			r.Ends = at > now ? at : at.AddDays(1.0);
		}
		Now = r;
		if (!byItself && Last != id)
		{
			Set("last", id);
		}
		Logger.Log($"Mode: {m.Name} begins{(whole > 0 ? $" for {whole} min" : "")}{(byItself ? " at its hour" : "")}");
		Set(r);
		if (m.Pause)
		{
			Do.PauseMusic();
		}
		Do.Say(new Word(m.Glyph, m.Name, r.Turns != null ? "Round 1 of " + m.Rounds + ", " + Length(m.Work) : r.Ends is DateTime e ? "Until " + e.ToString("t", CultureInfo.CurrentCulture) : m.About, End: true), 3200);
		Keep();
		Tick();
		Changed?.Invoke();
	}

	internal static void Toggle()
	{
		if (Now != null)
		{
			End();
		}
		else
		{
			Start(Last);
		}
	}

	internal static void End(string? why = null)
	{
		if (Now is not Running r)
		{
			return;
		}
		Now = null;
		_timer?.Stop();
		Undo(r, null);
		int min = (int)Math.Round((Clock() - r.Began).TotalMinutes);
		Logger.Log($"Mode: {r.Mode.Name} is over after {min} min{(why == null ? "" : " (" + why + ")")}");
		Count(r);
		Do.Say(new Word(r.Mode.Glyph, r.Mode.Name + " is over", min > 0 ? Length(min) : "", End: false), 2200);
		Keep();
		Changed?.Invoke();
		Plan();
	}

	// Puts everything of a mode in place, or as far as its rest allows.
	private static void Set(Running r)
	{
		WorkMode m = r.Mode;
		bool still = !r.Resting && r.Held == null;
		Do.Veil(still ? m.Dim : 0, m.AllScreens);
		Do.Cards(!(m.NoCards && still));
		Do.Warm(m.Warm);
		Do.Awake(m.Awake);
		if (m.Quiet && r.QuietBefore == null && !r.Asked)
		{
			AskQuiet(r);
		}
	}

	private static void AskQuiet(Running r)
	{
		r.Asked = true;
		Do.Quiet(true, before =>
		{
			if (ReferenceEquals(Now, r) && before != null && NoticesWatch.LeavesWindowsQuiet)
			{
				Do.QuietBack(before);   // (they were ours again before Windows had answered)
			}
			else if (ReferenceEquals(Now, r))
			{
				r.QuietBefore ??= before;   // (asked twice, the second answer knows only what the first one did)
				Keep();
			}
			else if (before != null && Now?.QuietBefore == null && Now?.Mode.Quiet != true)
			{
				Do.QuietBack(before);   // (it was over before Windows had answered)
			}
		});
	}

	// While a mode wants quiet the notifications went from us to Windows, or came back: then Windows has to be quiet too, or need not be any more.
	internal static void NoticesMoved()
	{
		if (Now is not Running { Mode.Quiet: true } r)
		{
			return;
		}
		if (!NoticesWatch.LeavesWindowsQuiet)
		{
			if (r.QuietBefore == null)
			{
				AskQuiet(r);
			}
		}
		else if (r.QuietBefore != null)
		{
			Do.QuietBack(r.QuietBefore);
			r.QuietBefore = null;
			Keep();
		}
	}

	private static void Undo(Running r, WorkMode? next)
	{
		if (next == null)
		{
			Do.Veil(0, true);
			Do.Cards(true);
			Do.Warm(0);
			Do.Awake(false);
		}
		if (r.QuietBefore != null && next?.Quiet != true)
		{
			Do.QuietBack(r.QuietBefore);
			r.QuietBefore = null;
		}
	}

	// A setting of a mode was changed: the one that is on takes it over at once.
	private static void Again()
	{
		if (Now is Running r)
		{
			WorkMode m = Of(r.Mode.Id);
			if (m != r.Mode)
			{
				bool quiet = r.Mode.Quiet;
				if (m.Sleep != r.Mode.Sleep)
				{
					r.Sleeps = m.Sleep > 0 ? Clock().AddMinutes(m.Sleep) : null;
				}
				r.Mode = m;
				if (quiet && !m.Quiet && r.QuietBefore != null)
				{
					Do.QuietBack(r.QuietBefore);
					r.QuietBefore = null;
				}
				r.Asked &= m.Quiet;
				Set(r);
				Tick();
			}
		}
		else
		{
			Plan();
		}
	}

	// ---- its rounds

	internal static void Hold(bool on)
	{
		if (Now is not Running r || r.Turns == null == (r.Held == null))
		{
			return;
		}
		DateTime now = Clock();
		if (on && r.Turns is DateTime t)
		{
			r.Held = t > now ? t - now : TimeSpan.Zero;
			r.Turns = null;
		}
		else if (!on && r.Held is TimeSpan left)
		{
			r.Turns = now + left;
			r.Held = null;
		}
		Set(r);
		Keep();
		Tick();
		Changed?.Invoke();
	}

	internal static void More(int minutes)
	{
		if (Now is not Running r)
		{
			return;
		}
		if (r.Held is TimeSpan h)
		{
			r.Held = h + TimeSpan.FromMinutes(minutes);
		}
		else if (r.Turns is DateTime t)
		{
			r.Turns = t.AddMinutes(minutes);
		}
		else if (r.Ends is DateTime e)
		{
			r.Ends = e.AddMinutes(minutes);
		}
		if (r.Sleeps is DateTime s)
		{
			r.Sleeps = s.AddMinutes(minutes);
			r.Told = false;
		}
		Keep();
		Tick();
		Changed?.Invoke();
	}

	// It ends after so long from now; null: when the user ends it.
	internal static void EndAfter(int? minutes)
	{
		if (Now is Running r)
		{
			r.Ends = minutes is int m ? Clock().AddMinutes(m) : null;
			r.ByItself = false;
			Keep();
			Tick();
			Changed?.Invoke();
		}
	}

	internal static void Turn(bool byHand = false)
	{
		if (Now is not Running r || r.Mode.Work == 0)
		{
			return;
		}
		WorkMode m = r.Mode;
		DateTime now = Clock();
		r.Held = null;
		if (!r.Resting)
		{
			if (!byHand)
			{
				Done(m.Work);
			}
			r.Resting = true;
			bool last = r.Round >= m.Rounds;
			int rest = last ? m.LongRest : m.Rest;
			r.Turns = now.AddMinutes(rest);
			Do.Say(new Word('\uEC32', last ? "A longer rest" : "Take a break", Length(rest) + ", back at " + r.Turns.Value.ToString("t", CultureInfo.CurrentCulture), End: true, Skip: true), byHand ? 2600 : 9000);
		}
		else
		{
			r.Resting = false;
			r.Round = r.Round >= m.Rounds ? 1 : r.Round + 1;
			r.Turns = now.AddMinutes(m.Work);
			Do.Say(new Word(m.Glyph, "Back to it", "Round " + r.Round + " of " + m.Rounds + ", " + Length(m.Work), End: true), byHand ? 2600 : 6000);
		}
		if (m.Sound && !byHand)
		{
			Do.Ring();
		}
		Set(r);
		Keep();
		Tick();
		Changed?.Invoke();
	}

	// What is left of the round, or of the whole. Null: it has no end.
	internal static TimeSpan? Left => Now is not Running r ? null : r.Held ?? (r.Turns ?? r.Ends) - Clock();

	// The words on the bar: minutes, and seconds in the last one.
	internal static string Short()
	{
		if (Left is not TimeSpan l)
		{
			return "";
		}
		double s = Math.Max(0.0, l.TotalSeconds);
		return s < 59.5 ? (int)Math.Ceiling(s) + " s" : s >= 5970.0 ? Math.Round(s / 3600.0, 1).ToString("0.#", CultureInfo.CurrentCulture) + " h" : (int)Math.Ceiling(s / 60.0 - 0.01) + " min";
	}

	internal static string Length(int minutes) => minutes < 60 ? minutes + " min" : minutes % 60 == 0 ? minutes / 60 + " h" : minutes / 60 + " h " + minutes % 60 + " min";

	private static void Tick()
	{
		if (Now is not Running r)
		{
			return;
		}
		if (_timer == null)
		{
			_timer = new DispatcherTimer(DispatcherPriority.Normal);
			_timer.Tick += delegate { Step(); };
		}
		_timer.Stop();
		DateTime now = Clock();
		double wait = new[] { r.Turns, r.Ends, r.Sleeps - TimeSpan.FromSeconds(60.0), r.Sleeps }.Where(t => t != null && t > now).Select(t => (t!.Value - now).TotalSeconds).DefaultIfEmpty(3600.0).Min();
		// (and when the words on the bar change)
		if (r.Held == null && Left is TimeSpan l && l.TotalSeconds > 0.0)
		{
			double s = l.TotalSeconds;
			wait = Math.Min(wait, s <= 60.0 ? 1.0 : (s - 0.6) % 60.0 + 0.05);
		}
		_timer.Interval = TimeSpan.FromSeconds(Math.Clamp(wait, 0.05, 3600.0));
		if (!SettingsStore.ReadOnlyDiagnostics)
		{
			_timer.Start();
		}
	}

	internal static void Step()
	{
		if (Now is not Running r)
		{
			return;
		}
		DateTime now = Clock();
		if (r.Sleeps is DateTime s && now >= s)
		{
			End("the computer goes to sleep");
			// (after a long sleep, with the hour long past, it does not go back to sleep at once)
			if (now - s < TimeSpan.FromMinutes(1.0))
			{
				Do.Sleep();
			}
			return;
		}
		if (r.Ends is DateTime e && now >= e)
		{
			if (r.Mode.Work > 0 && !r.Resting && r.Turns is DateTime t0)
			{
				Done((int)Math.Round((r.Mode.Work * 60.0 - Math.Max(0.0, (t0 - now).TotalSeconds)) / 60.0));
			}
			End("its time is over");
			return;
		}
		if (r.Turns is DateTime t && now >= t)
		{
			// (the computer slept through it: the round does not count, and a new one begins when the user is back)
			if (now - t > TimeSpan.FromMinutes(10.0))
			{
				End("the computer slept");
				return;
			}
			Turn();
			return;
		}
		if (!r.Told && r.Sleeps is DateTime z && z - now <= TimeSpan.FromSeconds(61.0) && z - now > TimeSpan.FromSeconds(2.0))
		{
			r.Told = true;
			Do.Say(new Word('\uE708', "Going to sleep", "In a minute", End: true, Later: true), (int)(z - now).TotalMilliseconds);
		}
		Tick();
		Changed?.Invoke();
	}

	// ---- minutes of work today

	internal static int Today => Get("day") == Clock().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) && int.TryParse(Get("today"), out int m) ? m : 0;

	private static void Done(int minutes)
	{
		if (minutes <= 0)
		{
			return;
		}
		int all = Today + minutes;
		string day = Clock().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
		HubSettings.Update(delegate(AppSettings s)
		{
			string rest = string.Join('\n', (s.ModesKept ?? "").Split('\n').Where(l => l.Length > 0 && !l.StartsWith("day=", StringComparison.Ordinal) && !l.StartsWith("today=", StringComparison.Ordinal)));
			s.ModesKept = "day=" + day + "\ntoday=" + all + (rest.Length > 0 ? "\n" + rest : "");
		});
	}

	private static void Count(Running r)
	{
		if (r.Mode.Id == "focus")
		{
			Done((int)Math.Min(720.0, (Clock() - r.Began).TotalMinutes));
		}
		else if (r.Mode.Work > 0 && !r.Resting && Clock() is DateTime now && (r.Ends == null || now < r.Ends))
		{
			TimeSpan left = r.Held ?? (r.Turns is DateTime t && t > now ? t - now : TimeSpan.Zero);
			Done((int)(r.Mode.Work - left.TotalMinutes));
		}
	}

	// ---- its hours

	private static DispatcherTimer? _hours;

	// The next hour at which a mode begins by itself; no timer when none does.
	internal static void Plan()
	{
		_hours?.Stop();
		if (SettingsStore.ReadOnlyDiagnostics && !QaHours)
		{
			return;
		}
		DateTime now = Clock();
		double wait = double.MaxValue;
		foreach (WorkMode m in Made.Select(x => Of(x.Id)))
		{
			double from = EveningLight.Minutes(m.From, -1.0), until = EveningLight.Minutes(m.Until, -1.0);
			if (from < 0.0 || until < 0.0 || from == until)
			{
				continue;
			}
			DateTime begins = now.Date.AddMinutes(from);
			DateTime span = begins > now && now < now.Date.AddMinutes(until) && until < from ? begins.AddDays(-1.0) : begins;
			DateTime ends = span.AddMinutes((until - from + 1440.0) % 1440.0);
			if (now >= span && now < ends)
			{
				if (Now == null && ByHour.GetValueOrDefault(m.Id) != span)
				{
					ByHour[m.Id] = span;
					Start(m.Id, byItself: true);
				}
				else
				{
					ByHour[m.Id] = span;
				}
			}
			DateTime next = begins > now ? begins : begins.AddDays(1.0);
			wait = Math.Min(wait, (next - now).TotalSeconds);
		}
		if (wait == double.MaxValue || QaHours)
		{
			return;
		}
		if (_hours == null)
		{
			_hours = new DispatcherTimer(DispatcherPriority.Background);
			_hours.Tick += delegate { Plan(); };
		}
		_hours.Interval = TimeSpan.FromSeconds(Math.Clamp(wait + 1.0, 1.0, 1800.0));
		_hours.Start();
	}

	internal static bool QaHours;

	// ---- through a restart of the launcher

	private static string NowPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "mode-now.txt");

	internal static string Write(Running r) => string.Join('\n', r.Mode.Id, S(r.Began), S(r.Ends), r.Round.ToString(CultureInfo.InvariantCulture), r.Resting ? "1" : "0", S(r.Turns), r.Held?.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) ?? "", S(r.Sleeps), r.ByItself ? "1" : "0", r.QuietBefore ?? "");

	private static string S(DateTime? t) => t?.ToString("s", CultureInfo.InvariantCulture) ?? "";

	internal static Running? Read(string text)
	{
		string[] p = text.Replace("\r", "").Split('\n');
		if (p.Length < 10 || Made.All(m => m.Id != p[0]))
		{
			return null;
		}
		DateTime? T(string t) => DateTime.TryParseExact(t, "s", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime v) ? v : null;
		return new Running { Mode = Of(p[0]), Began = T(p[1]) ?? Clock(), Ends = T(p[2]), Round = int.TryParse(p[3], out int n) ? Math.Clamp(n, 1, 12) : 1, Resting = p[4] == "1", Turns = T(p[5]), Held = int.TryParse(p[6], out int h) ? TimeSpan.FromSeconds(h) : null, Sleeps = T(p[7]), ByItself = p[8] == "1", QuietBefore = p[9].Length > 0 ? p[9] : null, Asked = true };
	}

	private static void Keep()
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		try
		{
			if (Now is Running r)
			{
				File.WriteAllText(NowPath, Write(r));
			}
			else
			{
				File.Delete(NowPath);
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Mode: " + ex.Message);
		}
	}

	// After the launcher has started: the mode it was in goes on, or what it had changed is put back.
	internal static void Begin()
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		try
		{
			if (File.Exists(NowPath) && Read(File.ReadAllText(NowPath)) is Running r)
			{
				DateTime now = Clock();
				if (r.Ends is DateTime e && now >= e || r.Turns is DateTime t && now - t > TimeSpan.FromMinutes(10.0) || r.Sleeps is DateTime s && now >= s || now - r.Began > TimeSpan.FromHours(16.0))
				{
					File.Delete(NowPath);
					Undo(r, null);
				}
				else
				{
					Now = r;
					Logger.Log("Mode: " + r.Mode.Name + " goes on");
					Set(r);
					Tick();
					Changed?.Invoke();
				}
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Mode: " + ex.Message);
		}
		Plan();
	}

	// The launcher ends. If it comes back in a moment, the mode goes on then; else everything is put back now.
	internal static void Stop(bool restarts)
	{
		_timer?.Stop();
		_hours?.Stop();
		if (Now is Running r)
		{
			Do.Veil(0, true);
			if (!restarts)
			{
				Now = null;
				Undo(r, null);
				Do.Finish();
				Keep();
			}
		}
	}

	// Diagnostics.
	internal static void QaForget()
	{
		Now = null;
		ByHour.Clear();
	}

	// ---- what a mode has in its hands; the tests have others

	internal sealed record Word(char Glyph, string Title, string Text, bool End = false, bool Skip = false, bool Later = false);

	internal class Hands
	{
		internal virtual void Veil(int percent, bool allScreens) => Win81Layer.Veil.Show(percent, allScreens);

		internal virtual void Cards(bool shown) => Widgets.StepBack(!shown);

		internal virtual void Warm(int kelvin) => EveningLight.Mode(kelvin);

		internal virtual void Awake(bool on) => StayOn.Ask(typeof(WorkModes), on);

		internal virtual void Quiet(bool on, Action<string?> before)
		{
			if (NoticesWatch.LeavesWindowsQuiet)
			{
				before(null);   // the notifications are ours: they ask the mode themselves, and nothing of Windows is changed
				return;
			}
			Dispatcher ui = Dispatcher.CurrentDispatcher;
			Task.Run(delegate
			{
				string? was = QuietTime.Begin();
				ui.BeginInvoke(() => before(was));
			});
		}

		private Task? _back;

		internal virtual void QuietBack(string before) => _back = Task.Run(() => QuietTime.End(before));

		// The launcher ends: Windows still gets its answer (it takes a few ms).
		internal virtual void Finish() => _back?.Wait(800);

		internal virtual void PauseMusic() => MediaControls.PauseAll();

		internal virtual void Sleep() => PowerActions.Sleep();

		internal virtual void Ring() => ModeCard.Ring();

		internal virtual void Say(Word w, int ms) => ModeCard.Say(w, ms);

	}
}

// Windows' "Do not disturb". Windows has no documented way to it, so this is the one its own switch uses; when it does not
// answer as expected nothing is changed. Only ever switched on where it was off, and back only if it is still as it was left.
internal static class QuietTime
{
	private const string Off = "Microsoft.QuietHoursProfile.Unrestricted", On = "Microsoft.QuietHoursProfile.PriorityOnly";

	[ComImport, Guid("6bff4732-81ec-4ffb-ae67-b6c1bc29631f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IQuietHours
	{
		[return: MarshalAs(UnmanagedType.LPWStr)] string Get();

		void Put([MarshalAs(UnmanagedType.LPWStr)] string profile);
	}

	[DllImport("ole32.dll")] private static extern int CoCreateInstance(ref Guid cls, nint outer, uint context, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? made);

	private static IQuietHours? Open()
	{
		Guid cls = new Guid("f53321fa-34f8-4b7f-b9a3-361877cb94cf"), iid = typeof(IQuietHours).GUID;
		return CoCreateInstance(ref cls, 0, 4u, ref iid, out object? made) == 0 ? made as IQuietHours : null;
	}

	internal static string? Now()
	{
		try { return Open()?.Get(); }
		catch (Exception ex)
		{
			Logger.Log("Do not disturb: " + ex.Message);
			return null;
		}
	}

	// What it was, if it was off and is on now; null when there was nothing to do.
	internal static string? Begin()
	{
		if (SettingsStore.ReadOnlyDiagnostics || Now() != Off)
		{
			return null;
		}
		return Put(On) ? Off : null;
	}

	internal static void End(string before)
	{
		if (!SettingsStore.ReadOnlyDiagnostics && before == Off && Now() == On)
		{
			Put(before);
		}
	}

	private static bool Put(string profile)
	{
		try
		{
			IQuietHours? q = Open();
			q?.Put(profile);
			bool ok = q != null && q.Get() == profile;
			Logger.Log("Do not disturb: " + (profile == On ? "on" : "off") + (ok ? "" : ", but Windows did not take it"));
			return ok;
		}
		catch (Exception ex)
		{
			Logger.Log("Do not disturb: " + ex.Message);
			return false;
		}
	}
}
