#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// --modestest <dir>: the evening light on screens that are not there, the modes with a clock and hands of the test, and
// pictures of what they show. The one real thing is the veil, at one percent and for a moment.
internal static class ModesDiagnostics
{
	private static readonly List<string> Lines = new List<string>();

	private static bool _good = true;

	private static string _out = "";

	private static void Check(string name, bool ok, string note = "")
	{
		_good &= ok;
		Lines.Add((ok ? "PASS " : "FAIL ") + name + "  " + note);
	}

	internal static void Begin(Application app, string[] args)
	{
		app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
		RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
		_out = Path.GetFullPath(args[Array.IndexOf(args, "--modestest") + 1]);
		Directory.CreateDirectory(_out);
		app.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
		{
			int code = 1;
			try
			{
				Fresh();
				Sky();
				Screens();
				Panel();
				Evening();
				Modes();
				ByHours();
				Sheet();
				Pictures();
				code = _good ? 0 : 1;
			}
			catch (Exception ex)
			{
				Lines.Add("FAIL error  " + ex);
			}
			File.WriteAllLines(Path.Combine(_out, "modes.txt"), Lines);
			app.Shutdown(code);
		});
	}

	private static AppSettings Fresh()
	{
		AppSettings s = new AppSettings { ShellLook = Look.PremiumId, MenuBar = true, TaskbarEnabled = true, IconSet = "", WeatherCity = "" };
		SettingsStore.DiagnosticsOverride = s;
		return s;
	}

	private static bool Until(Func<bool> done, int ms = 5000)
	{
		Stopwatch w = Stopwatch.StartNew();
		while (!done() && w.ElapsedMilliseconds < ms)
		{
			Rest(5);
		}
		return done();
	}

	private static void Rest(int ms)
	{
		DispatcherFrame f = new DispatcherFrame();
		DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
		t.Tick += delegate
		{
			t.Stop();
			f.Continue = false;
		};
		t.Start();
		Dispatcher.PushFrame(f);
	}

	// ----- the sun, the hours and the colour

	private static void Sky()
	{
		string At((double Rise, double Set, bool Up, bool Down) s) => s.Up ? "up" : s.Down ? "down" : $"{(int)s.Rise / 60}:{(int)s.Rise % 60:00} {(int)s.Set / 60}:{(int)s.Set % 60:00}";
		// (from the almanac: Athens, London, Sydney, Quito; Tromso in winter and summer)
		(string Name, DateTime Day, double Lat, double Lon, double Utc, double Rise, double Set)[] known =
		{
			("Athens in winter", new DateTime(2026, 12, 21), 37.98, 23.73, 2.0, 7 * 60 + 37, 17 * 60 + 9),
			("Athens in summer", new DateTime(2026, 6, 21), 37.98, 23.73, 3.0, 6 * 60 + 2, 20 * 60 + 51),
			("London in winter", new DateTime(2026, 12, 21), 51.51, -0.13, 0.0, 8 * 60 + 4, 15 * 60 + 53),
			("Sydney in summer", new DateTime(2026, 12, 21), -33.87, 151.21, 11.0, 5 * 60 + 41, 20 * 60 + 5)
		};
		foreach ((string name, DateTime day, double lat, double lon, double utc, double rise, double set) in known)
		{
			(double r, double t, bool up, bool down) = EveningLight.Sun(day, lat, lon, utc);
			Check("sun " + name, !up && !down && Math.Abs(r - rise) <= 4.0 && Math.Abs(t - set) <= 4.0, At((r, t, up, down)));
		}
		Check("sun in the far north", EveningLight.Sun(new DateTime(2026, 12, 21), 69.65, 18.96, 1.0).Down && EveningLight.Sun(new DateTime(2026, 6, 21), 69.65, 18.96, 2.0).Up);

		double L(int h, int m) => EveningLight.Level(h * 60 + m, 21 * 60, 7 * 60);
		Check("hours", L(20, 59) == 0.0 && L(21, 15) == 0.5 && L(21, 30) == 1.0 && L(2, 0) == 1.0 && L(6, 45) == 0.5 && L(7, 0) == 0.0 && L(12, 0) == 0.0 && EveningLight.Level(600, 600, 600) == 0.0 && EveningLight.Level(610, 600, 620) == 1.0);
		double most = 0.0;
		for (int i = 0; i < 1440 * 15; i++)
		{
			double a = EveningLight.Level(i / 15.0, 1260, 420), b = EveningLight.Level((i + 1) / 15.0, 1260, 420);
			most = Math.Max(most, Light.Plain.Towards(Light.Of(1900), a).From(Light.Plain.Towards(Light.Of(1900), b)));
		}
		Check("comes slowly", most < 0.003, $"{most * 100.0:0.00} % at a time, every 4 s");

		Light w = Light.Of(6500), warm = Light.Of(3400), ember = Light.Of(1900);
		bool falls = true;
		for (int k = 6400; k >= 1200; k -= 100)
		{
			Light a = Light.Of(k + 100), b = Light.Of(k);
			falls &= b.R == 1.0 && b.G <= a.G && b.B <= a.B && b.G > 0.2;
		}
		Check("warmth", w == Light.Plain && falls && warm.G is > 0.7 and < 0.85 && warm.B is > 0.4 and < 0.65 && ember.B < 0.05, $"3400 K {warm.G:0.00} {warm.B:0.00}, 1900 K {ember.G:0.00} {ember.B:0.00}");
	}

	// ----- the curves

	private sealed class Made : ScreenLight.IWorld
	{
		internal readonly Dictionary<string, ushort[]> Curves = new Dictionary<string, ushort[]>();

		internal double Least;   // refuses curves whose white is below this

		internal int Written;

		internal string[] Here = Array.Empty<string>();

		public string[] Screens() => Here;

		public ushort[]? Read(string screen) => Curves.TryGetValue(screen, out ushort[]? c) ? (ushort[])c.Clone() : null;

		public bool Write(string screen, ushort[] curve)
		{
			if (!Curves.ContainsKey(screen) || curve[255] < Least * 65535.0 || curve[511] < Least * 65535.0 || curve[767] < Least * 65535.0)
			{
				return false;
			}
			Curves[screen] = (ushort[])curve.Clone();
			Written++;
			return true;
		}

		public string Kept { get; init; } = "";
	}

	private static Made World()
	{
		ushort[] own = ScreenLight.Straight();
		for (int i = 0; i < 256; i++)
		{
			own[512 + i] = (ushort)(own[512 + i] * 0.94);   // (a calibrated screen)
		}
		Made m = new Made { Kept = Path.Combine(_out, "curves.txt"), Here = new[] { "A", "B", "remote" } };
		m.Curves["A"] = ScreenLight.Straight();
		m.Curves["B"] = own;
		File.Delete(m.Kept);
		ScreenLight.World = m;
		ScreenLight.QaForget();
		return m;
	}

	private static double[] Whites(ushort[] c) => new[] { c[255] / 65535.0, c[511] / 65535.0, c[767] / 65535.0 };

	private static bool Near(ushort[] c, double r, double g, double b) => Whites(c) is double[] w && Math.Abs(w[0] - r) < 0.004 && Math.Abs(w[1] - g) < 0.004 && Math.Abs(w[2] - b) < 0.004;

	private static void Screens()
	{
		Made m = World();
		ushort[] a = m.Read("A")!, b = m.Read("B")!;
		Light warm = Light.Of(3400);
		ScreenLight.Go(warm, 300);
		Check("light comes", Until(() => ScreenLight.QaStill) && Near(m.Curves["A"], 1.0, warm.G, warm.B) && Near(m.Curves["B"], 1.0, warm.G, warm.B * 0.94) && m.Written is >= 10 and <= 40, m.Written + " curves on two screens in 300 ms");
		Check("light is kept in a file", File.ReadAllLines(m.Kept).Length == 2);
		m.Curves["A"] = ScreenLight.Straight();   // a game gave the plain curve back
		Check("light comes back", ScreenLight.Again() && Near(m.Curves["A"], 1.0, warm.G, warm.B) && !ScreenLight.Again());
		ScreenLight.Dim("B", 0.5);
		Check("one screen darker", Until(() => ScreenLight.QaStill) && Near(m.Curves["B"], 0.5, warm.G * 0.5, warm.B * 0.47) && Near(m.Curves["A"], 1.0, warm.G, warm.B));
		ScreenLight.Go(Light.Plain, 0);
		Check("and only it stays so", Until(() => ScreenLight.QaStill) && m.Curves["A"].SequenceEqual(a) && Near(m.Curves["B"], 0.5, 0.5, 0.47) && File.ReadAllLines(m.Kept).Length == 1);
		ScreenLight.Dim("B", 1.0);
		Check("as they were", Until(() => ScreenLight.QaStill) && m.Curves["A"].SequenceEqual(a) && m.Curves["B"].SequenceEqual(b) && !File.Exists(m.Kept) && !ScreenLight.Changed);

		// the launcher was ended by force with the light on: the next one puts back what the screens had, not what it finds
		ScreenLight.Go(warm, 0);
		Until(() => ScreenLight.QaStill);
		ScreenLight.QaForget();
		bool there = ScreenLight.Recover(on: false);
		Check("after a crash", there && m.Curves["A"].SequenceEqual(a) && m.Curves["B"].SequenceEqual(b) && !File.Exists(m.Kept));
		ScreenLight.Go(warm, 0);
		Until(() => ScreenLight.QaStill);
		ScreenLight.QaForget();
		ScreenLight.Recover(on: true);
		ScreenLight.Go(warm, 0);
		Until(() => ScreenLight.QaStill);
		bool once = Near(m.Curves["B"], 1.0, warm.G, warm.B * 0.94);
		ScreenLight.End();
		Check("after a restart", once && m.Curves["A"].SequenceEqual(a) && m.Curves["B"].SequenceEqual(b) && !File.Exists(m.Kept), "warm once, not twice");

		// Windows without the wide range
		m.Least = 0.5;
		ScreenLight.Go(Light.Of(1900), 0);
		bool still = Until(() => ScreenLight.QaStill);
		Check("as far as Windows lets it", still && m.Curves["A"][767] >= 0.5 * 65535 && m.Curves["A"][767] < 0.75 * 65535 && ScreenLight.Reach < 0.99, $"blue {m.Curves["A"][767] / 65535.0:0.00}, reach {ScreenLight.Reach:0.00}");
		ScreenLight.End();
		Check("and back", m.Curves["A"].SequenceEqual(a) && m.Curves["B"].SequenceEqual(b));
		// a screen that is unplugged in the middle
		m.Least = 0.0;
		ScreenLight.QaForget();
		ScreenLight.Go(warm, 0);
		Until(() => ScreenLight.QaStill);
		m.Here = new[] { "A" };
		ScreenLight.Go(Light.Plain, 0);
		Until(() => ScreenLight.QaStill);
		m.Here = new[] { "A", "B" };
		ScreenLight.Again();
		ScreenLight.Go(warm, 0);
		Until(() => ScreenLight.QaStill);
		ScreenLight.End();
		Check("a screen unplugged and back", m.Curves["A"].SequenceEqual(a) && m.Curves["B"].SequenceEqual(b));
	}

	// A laptop's own screen is not here to be tried. What is tried: that no screen on this desk is taken for one, and that the way
	// it is asked works, with a question and an order that go to this very process.
	private static void Panel()
	{
		bool laptop = PowerStatus.Read().present;
		string found = string.Join(", ", System.Windows.Forms.Screen.AllScreens.Select(s => $"{s.DeviceName} {(DisplayNames.BuiltIn(s.DeviceName) ? "built in" : "on a cable")}"));
		Check("panel.told-apart", laptop || !found.Contains("built in"), found);
		Check("panel.kinds", DisplayNames.Inside(int.MinValue) && DisplayNames.Inside(11) && DisplayNames.Inside(6) && !DisplayNames.Inside(5) && !DisplayNames.Inside(10) && !DisplayNames.Inside(0));
		Check("panel.none-says-so", laptop || PanelLight.Get() == -1 && !PanelLight.Set(50));
		string me = "SELECT * FROM Win32_Process WHERE ProcessId=" + Environment.ProcessId;
		Stopwatch w = Stopwatch.StartNew();
		object? name = Wmi.Read("root\\cimv2", me, "Name");
		double read = w.Elapsed.TotalMilliseconds;
		w.Restart();
		bool done = Wmi.Do("root\\cimv2", me, "SetPriority", ("Priority", 16384));
		double order = w.Elapsed.TotalMilliseconds;
		using Process p = Process.GetCurrentProcess();
		ProcessPriorityClass then = p.PriorityClass;
		p.PriorityClass = ProcessPriorityClass.Normal;
		Check("panel.the-way-works", done && then == ProcessPriorityClass.BelowNormal && name is string n && ProgramFile.Is(n + (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? "" : ".exe")), $"{name}, {then}; read {read:0} ms, order {order:0} ms");
	}

	private static void Evening()
	{
		AppSettings s = Fresh();
		(s.EveningLight, s.EveningWhen, s.EveningFrom, s.EveningTo, s.EveningKelvin, s.EveningDim) = (true, EveningLight.Hours, "21:00", "07:00", 3000, 20);
		DateTime day = new DateTime(2026, 12, 31);
		Light full = Light.Of(3000).Dimmed(0.8);
		Check("evening target", EveningLight.Target(s, day.AddHours(12), 0, false, false) == Light.Plain && EveningLight.Target(s, day.AddHours(23), 0, false, false).From(full) < 0.001
			&& EveningLight.Target(s, day.AddHours(23), 0, true, false) == Light.Plain && EveningLight.Target(s, day.AddHours(23), 0, false, true) == Light.Plain
			&& EveningLight.Target(s, day.AddHours(12), 2300, false, false) == Light.Of(2300) && EveningLight.Target(s, day.AddHours(23), 2300, false, false) is Light both && both.R == full.R && both.B == Light.Of(2300).B);
		Check("evening ends", EveningLight.Morning(s, day.AddHours(23)) == day.AddDays(1).AddHours(7) && EveningLight.Morning(s, day.AddHours(3)) == day.AddHours(7));
		EveningLight.QaPlace = () => (37.94, 23.65);
		s.EveningWhen = EveningLight.Sunset;
		(double from, double to) = EveningLight.Span(s, day)!.Value;
		double utc = TimeZoneInfo.Local.GetUtcOffset(day).TotalHours;
		Check("evening by the sun", Math.Abs(from - (15 * 60 + 15 + utc * 60 - 15)) < 5 && Math.Abs(to - (5 * 60 + 40 + utc * 60 + 15)) < 5, EveningLight.Hour(from) + " to " + EveningLight.Hour(to));
		s.EveningWhen = EveningLight.Always;
		Check("evening always", EveningLight.LevelNow(s, day.AddHours(12)) == 1.0);
		EveningLight.QaPlace = null;
		(string Screen, double Dim)[] d = EveningLight.DimsOf("\\\\.\\DISPLAY2=55|x=5|bad|y=abc");
		Check("kept brightness", d.Length == 2 && d[0] == ("\\\\.\\DISPLAY2", 0.55) && d[1] == ("x", 0.2));
	}

	// ----- the modes

	private sealed class Hands : WorkModes.Hands
	{
		internal int Dim, Kelvin, Music, Slept, Rang;

		internal bool Shown = true, On;

		internal string Before = "off";   // "Do not disturb" of this Windows

		internal bool Busy;

		internal readonly List<string> Said = new List<string>();

		internal override void Veil(int percent, bool allScreens) => Dim = percent;

		internal override void Cards(bool shown) => Shown = shown;

		internal override void Warm(int kelvin) => Kelvin = kelvin;

		internal override void Awake(bool on) => On = on;

		internal Action? Answer;

		internal bool Slow;

		internal override void Quiet(bool on, Action<string?> before)
		{
			void Do()
			{
				string? was = Busy ? null : Before;
				Busy = true;
				before(was);
			}
			if (Slow)
			{
				Answer = Do;
			}
			else
			{
				Do();
			}
		}

		internal override void QuietBack(string before) => Busy = false;

		internal override void PauseMusic() => Music++;

		internal override void Sleep() => Slept++;

		internal override void Ring() => Rang++;

		internal override void Say(WorkModes.Word w, int ms) => Said.Add(w.Title);

		internal bool Plain => Dim == 0 && Shown && Kelvin == 0 && !On && !Busy;
	}

	private static DateTime _now;

	private static Hands New()
	{
		Hands h = new Hands();
		WorkModes.QaForget();
		WorkModes.Do = h;
		WorkModes.Clock = EveningLight.Clock = () => _now;
		_now = new DateTime(2026, 12, 31, 10, 0, 0);
		return h;
	}

	private static void Pass(double minutes)
	{
		// (as the timer does: at every edge)
		DateTime to = _now.AddMinutes(minutes);
		while (_now < to)
		{
			_now = _now.AddSeconds(30.0) > to ? to : _now.AddSeconds(30.0);
			WorkModes.Step();
		}
	}

	private static void Modes()
	{
		AppSettings s = Fresh();
		Hands h = New();
		WorkModes.Start("focus");
		bool on = h.Dim == 45 && !h.Shown && h.Busy && h.Kelvin == 0 && WorkModes.Left == null && WorkModes.Short() == "";
		Pass(42);
		WorkModes.End();
		Check("focus", on && h.Plain && WorkModes.Now == null && WorkModes.Today == 42, $"{WorkModes.Today} min counted; said: {string.Join(", ", h.Said)}");

		// the user had "Do not disturb" on already: it stays on
		h = New();
		h.Busy = true;
		WorkModes.Start("focus");
		WorkModes.End();
		Check("quiet stays the user's", h.Busy);

		// Windows answers after the mode is over
		h = New();
		h.Slow = true;
		WorkModes.Start("focus");
		WorkModes.End();
		h.Answer!();
		Check("quiet answers late", !h.Busy);

		// from one mode to another
		h = New();
		WorkModes.Start("focus");
		WorkModes.Start("winddown");
		bool wind = h.Dim == 0 && h.Shown && h.Kelvin == 2300 && h.Busy;
		WorkModes.Start("recording");
		bool rec = h.Kelvin == 0 && !h.Shown && h.On && h.Busy;
		WorkModes.End();
		Check("one after the other", wind && rec && h.Plain);

		// rounds
		s = Fresh();
		h = New();
		WorkModes.Start("study");
		string first = WorkModes.Short();
		Pass(24.5);
		string near = WorkModes.Short();
		Pass(0.5);
		bool rest = WorkModes.Now is { Resting: true, Round: 1 } && h.Dim == 0 && h.Shown && h.Busy && h.Rang == 1 && WorkModes.Short() == "5 min";
		Pass(5);
		bool second = WorkModes.Now is { Resting: false, Round: 2 } && h.Dim == 35 && !h.Shown;
		Check("rounds", first == "25 min" && near == "30 s" && rest && second && WorkModes.Today == 25, $"{first}, {near}, {string.Join(", ", h.Said)}");
		Pass(10);
		WorkModes.Hold(true);
		string held = WorkModes.Short();
		bool lifted = h.Dim == 0;
		Pass(60);
		bool same = WorkModes.Short() == held && WorkModes.Now is { Round: 2 };
		WorkModes.More(5);
		WorkModes.Hold(false);
		Check("paused", held == "15 min" && lifted && same && WorkModes.Short() == "20 min" && h.Dim == 35, held + " then " + WorkModes.Short());
		WorkModes.Turn(byHand: true);
		WorkModes.Turn(byHand: true);
		WorkModes.Turn(byHand: true);
		WorkModes.Turn(byHand: true);
		bool fourth = WorkModes.Now is { Round: 4, Resting: false };
		Pass(25);
		bool longer = WorkModes.Now is { Resting: true } && WorkModes.Short() == "15 min";
		Pass(15);
		Check("longer rest after four", fourth && longer && WorkModes.Now is { Round: 1, Resting: false });
		Pass(7);
		WorkModes.End();
		Check("minutes of work", WorkModes.Today == 57 && h.Plain, WorkModes.Today + " min");
		_now = _now.AddDays(1.0);
		Check("a new day", WorkModes.Today == 0);

		// changed while it is on
		s = Fresh();
		h = New();
		WorkModes.Start("focus");
		WorkModes.Set("focus.dim", "60");
		bool darker = h.Dim == 60;
		WorkModes.Set("focus.quiet", "0");
		bool loud = !h.Busy;
		WorkModes.Set("focus.quiet", "1");
		bool quiet = h.Busy;
		WorkModes.Set("focus.nocards", "0");
		Check("changed while on", darker && loud && quiet && h.Shown && WorkModes.Of("focus").Dim == 60 && WorkModes.Of("study").Dim == 35, s.ModesKept.Replace('\n', ' '));
		WorkModes.Set("focus.dim", "900");
		WorkModes.Set("focus.minutes", "nonsense");
		Check("odd values", WorkModes.Of("focus") is { Dim: 85, Minutes: 0 } && WorkModes.Of("nothing").Id == "focus");
		WorkModes.End();

		// an end, and more time
		Fresh();
		h = New();
		WorkModes.Set("focus.pause", "1");
		WorkModes.Start("focus", 30);
		Pass(20);
		WorkModes.More(5);
		Pass(14.5);
		bool stays = WorkModes.Now != null && WorkModes.Short() == "30 s";
		Pass(0.5);
		Check("ends by itself", stays && WorkModes.Now == null && h.Plain && h.Music == 1);

		// the computer goes to sleep
		h = New();
		WorkModes.Set("winddown.sleep", "30");
		WorkModes.Start("winddown");
		Pass(29);
		bool told = h.Said.Contains("Going to sleep") && h.Slept == 0;
		WorkModes.More(15);
		Pass(15);
		bool later = h.Slept == 0;
		Pass(1);
		Check("goes to sleep", told && later && h.Said.Count(x => x == "Going to sleep") == 2 && h.Slept == 1 && h.Plain && WorkModes.Now == null);
		// it slept by itself long before that hour: awake again, it does not go straight back
		h = New();
		WorkModes.Start("winddown");
		_now = _now.AddHours(8.0);
		WorkModes.Step();
		Check("not again in the morning", h.Slept == 0 && WorkModes.Now == null && h.Plain);
		h = New();
		WorkModes.Start("study");
		Pass(5);
		_now = _now.AddHours(3.0);
		int before = WorkModes.Today;
		WorkModes.Step();
		Check("a round it slept through", WorkModes.Now == null && h.Plain && WorkModes.Today - before < 26);

		// the launcher starts again in the middle of it
		h = New();
		WorkModes.Start("study");
		Pass(30.5);
		WorkModes.Running r = WorkModes.Now!, back = WorkModes.Read(WorkModes.Write(r))!;
		WorkModes.Hold(true);
		WorkModes.Running paused = WorkModes.Read(WorkModes.Write(r))!;
		Check("through a restart", back.Mode == r.Mode && back.Round == 2 && !back.Resting && back.Turns != null && back.Began == r.Began && back.QuietBefore == "off" && paused.Held is TimeSpan t && Math.Abs(t.TotalMinutes - 24.5) < 0.1 && WorkModes.Read("") == null && WorkModes.Read("x\n1\n2\n3\n4\n5\n6\n7\n8\n9") == null);
		WorkModes.Stop(restarts: true);
		bool kept = h.Busy && WorkModes.Now != null;
		WorkModes.Stop(restarts: false);
		Check("the launcher ends", kept && WorkModes.Now == null && h.Plain);

		// the words of the search
		string[] Found(string text) => ModeMenu.Find(text).Select(f => f.Title).ToArray();
		New();
		Check("search", Found("focus").SequenceEqual(new[] { "Start Focus" }) && Found("διάβασμα").SequenceEqual(new[] { "Start Study" }) && Found("pomo").SequenceEqual(new[] { "Start Study" }) && Found("evening").SequenceEqual(new[] { "Turn on Evening light" }) && Found("fo").Length == 0 && Found("chrome").Length == 0 && Found("ύπνος").SequenceEqual(new[] { "Start Wind down" }), string.Join(" | ", Found("focus").Concat(Found("ύπνος")).Concat(Found("evening"))));
	}

	private static void ByHours()
	{
		Fresh();
		Hands h = New();
		WorkModes.QaHours = true;
		WorkModes.Set("winddown.from", "22:30");
		WorkModes.Set("winddown.until", "07:00");
		WorkModes.Plan();
		bool notYet = WorkModes.Now == null;
		_now = new DateTime(2026, 12, 31, 22, 31, 0);
		WorkModes.Plan();
		bool on = WorkModes.Now is { ByItself: true } n && n.Ends == new DateTime(2027, 1, 1, 7, 0, 0) && h.Kelvin == 2300;
		WorkModes.End();
		_now = new DateTime(2027, 1, 1, 1, 0, 0);
		WorkModes.Plan();
		bool stays = WorkModes.Now == null;
		_now = new DateTime(2027, 1, 1, 22, 30, 5);
		WorkModes.Plan();
		bool next = WorkModes.Now != null;
		_now = new DateTime(2027, 1, 2, 7, 0, 1);
		WorkModes.Step();
		Check("begins at its hour", notYet && on && stays && next && WorkModes.Now == null && h.Plain && WorkModes.Last == "focus", "ended by hand it stays ended until the next evening");
		// started after midnight, inside its hours
		h = New();
		_now = new DateTime(2027, 1, 3, 2, 0, 0);
		WorkModes.Plan();
		Check("begins late", WorkModes.Now is { ByItself: true } late && late.Ends == new DateTime(2027, 1, 3, 7, 0, 0));
		WorkModes.End();
		// another one is on: it is not taken away
		h = New();
		_now = new DateTime(2027, 1, 4, 22, 0, 0);
		WorkModes.Start("recording");
		_now = new DateTime(2027, 1, 4, 22, 31, 0);
		WorkModes.Plan();
		Check("not over another", WorkModes.Now?.Mode.Id == "recording");
		WorkModes.End();
		WorkModes.QaHours = false;
		WorkModes.QaForget();
	}

	// ----- the veil itself, too thin to be seen

	private static void Sheet()
	{
		Fresh();
		Window front = new Window { Left = -5000.0, Top = 200.0, Width = 320.0, Height = 200.0, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
		front.Show();
		Rest(60);
		nint w = new WindowInteropHelper(front).Handle;
		nint active = GetForegroundWindow();
		Veil.QaThin = true;
		try
		{
			Veil.Show(1, true);
			long t0 = Stopwatch.GetTimestamp();
			Veil.QaBehind(w);
			double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
			nint[] veils = Veil.QaWindows;
			nint below = w;
			List<nint> next = new List<nint>();
			for (int i = 0; i < 6 && (below = GetWindow(below, 2u)) != 0; i++)
			{
				next.Add(below);
			}
			bool behind = veils.Length == System.Windows.Forms.Screen.AllScreens.Length && veils.All(v => next.Contains(v) && IsWindowVisible(v));
			System.Drawing.Rectangle b = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
			nint hit = WindowFromPoint(new Pt { X = b.X + b.Width / 2, Y = b.Y + b.Height / 2 });
			bool through = !veils.Contains(hit);
			uint kept = 0;
			bool hidden = veils.All(v => GetWindowDisplayAffinity(v, out kept) && kept == 0x11u);
			bool calm = GetForegroundWindow() == active;
			Check("veil", behind && through && hidden && calm, $"{veils.Length} screens in {ms:0.0} ms; behind the window={behind}, the mouse goes through={through}, not in pictures={hidden}, nothing activated={calm}");
		}
		finally
		{
			Veil.Show(0, true);
			bool gone = Until(() => Veil.QaWindows.Length == 0, 2000);
			Veil.QaThin = false;
			front.Close();
			Check("veil goes", gone);
		}
	}

	// ----- pictures

	private static void Pictures()
	{
		string scene = Path.Combine(_out, "scene.png");
		DrawingVisual back = new DrawingVisual();
		using (DrawingContext dc = back.RenderOpen())
		{
			dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x5A, 0x3A, 0x2C), Color.FromRgb(0x1B, 0x20, 0x2A), 60.0), null, new Rect(0.0, 0.0, 1920.0, 1080.0));
		}
		PcSettingsWindow.SavePng(back, 1920, 1080, scene);
		TaskbarTheme.DiagnosticsWallpaperPath = scene;
		foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11 })
		{
			foreach (bool dark in new[] { true, false })
			{
				AppSettings s = Fresh();
				s.MenuBar = kind == StyleKind.Mac;
				s.TaskbarBody = GlassBack.GlassId;
				ShellStyle.ForTest = kind;
				ShellTheme.ForceForTest(dark);
				ShellTheme.SyncRest();
				TaskbarTheme.Invalidate();
				GlassBack.Reload();
				New();
				string n = kind.ToString().ToLowerInvariant() + (dark ? "-dark-" : "-light-");
				StackPanel cards = new StackPanel { Background = new ImageBrush(BitmapFrame.Create(new Uri(scene))), Width = 760.0 };
				foreach (WorkModes.Word w in new[] { new WorkModes.Word('\uE7B3', "Focus", "One window at a time", End: true), new WorkModes.Word('\uEC32', "Take a break", "5 min, back at 10:30", End: true, Skip: true), new WorkModes.Word('\uE708', "Going to sleep", "In a minute", End: true, Later: true), new WorkModes.Word('\uE7BE', "Study is over", "1 h 25 min") })
				{
					FrameworkElement card = ModeCard.QaCard(w);
					(card.Margin, card.HorizontalAlignment) = (new Thickness(20.0), HorizontalAlignment.Center);
					cards.Children.Add(card);
				}
				Save(cards, 760.0, n + "cards.png");

				WorkModes.Start("study");
				Pass(3);
				ContextMenu menu = ModeMenu.Whole();
				TaskbarContextMenu.PrepareForInstantOpen(menu);
				PcSettingsWindow.SavePng(menu, (int)menu.ActualWidth, (int)menu.ActualHeight, Path.Combine(_out, n + "menu.png"));
				string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
				string[] exes = new[] { "explorer.exe", "System32\\notepad.exe" }.Select(x => Path.Combine(win, x)).ToArray();
				BarRole role = kind == StyleKind.Mac ? BarRole.Menu : BarRole.Whole;
				TaskbarWindow bar = new TaskbarWindow(role) { Left = -4000.0, Top = -4000.0, Width = 1920.0, Height = role == BarRole.Menu ? 28.0 : 48.0 };
				bar.Show();
				bar.QaLookStrip(1920.0, exes, out _, out Rect tray);
				bar.ApplyMode();
				Rest(60);
				BitmapSource shot = bar.QaRedraw(1920.0, out _);
				Rect sign = bar.QaMode();
				Encode(new CroppedBitmap(shot, new Int32Rect(1220, 0, 700, shot.PixelHeight)), n + "bar.png");
				WorkModes.End();
				bar.ApplyMode();
				Rest(30);
				bool gone = bar.QaMode().IsEmpty || bar.QaMode().Width == 0.0;
				Check(n + "bar", sign.Width is > 40.0 and < 120.0 && sign.Left > 900.0 && sign.Right <= 1920.0 && gone, $"{sign.Left:0}..{sign.Right:0}, away after it={gone}");
				bar.Close();
			}
		}
		ShellStyle.ForTest = null;
	}

	private static void Save(FrameworkElement f, double wide, string name)
	{
		f.Measure(new Size(wide, 4000.0));
		f.Arrange(new Rect(0.0, 0.0, wide, f.DesiredSize.Height));
		f.UpdateLayout();
		PcSettingsWindow.SavePng(f, (int)wide, (int)f.DesiredSize.Height, Path.Combine(_out, name));
	}

	private static void Encode(BitmapSource b, string name)
	{
		PngBitmapEncoder enc = new PngBitmapEncoder();
		enc.Frames.Add(BitmapFrame.Create(b));
		using FileStream f = File.Create(Path.Combine(_out, name));
		enc.Save(f);
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Pt
	{
		internal int X, Y;
	}

	[DllImport("user32.dll")] private static extern nint WindowFromPoint(Pt p);

	[DllImport("user32.dll")] private static extern nint GetWindow(nint w, uint what);

	[DllImport("user32.dll")] private static extern bool IsWindowVisible(nint w);

	[DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(nint w, out uint affinity);

	[DllImport("user32.dll")] private static extern nint GetForegroundWindow();
}
