using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

#nullable enable

namespace Win81Layer;

// --speakerstest <folder>: the profiles of the speakers on made outputs, one reading of the real ones, and pictures.
// --speakers round <file>: the real thing, 1, 2, 1 and back, with what plays meanwhile. It leaves everything as it was.
internal static partial class SeasonalDiagnostics
{
	private sealed class MadeWorld : SpeakerProfiles.IWorld
	{
		internal const string Id = "speakers", Head = "headphones", Calls = "calls", Mics = "mic|mic|mic";

		internal List<SpeakerProfiles.Output> All = new List<SpeakerProfiles.Output> { new(Id, "Speakers (Realtek(R) Audio)", 1), new("old", "Speakers (Realtek(R) Audio)", 4), new(Head, "Headset (Realtek(R) Audio)", 1), new("screen", "Screen (AMD High Definition Audio Device)", 1) };

		internal SpeakerProfiles.Now Is = new SpeakerProfiles.Now(Id, SpeakerProfiles.Stereo(192000, 32, 24, false), SpeakerProfiles.Stereo(192000, 32, 32, true), 0u, 0.37f, true, Head, Head, Calls, Mics);

		internal SpeakerProfiles.Obs Obs;

		internal string Breaks = "", Ignores = "", Drags = "";   // a call that fails, one that does nothing, one that takes the calls along

		internal readonly List<string> Did = new List<string>();

		public string Device { get; set; } = "";

		public string Kept { get; set; } = "";

		public List<SpeakerProfiles.Output> Outputs() => All;

		public int StateOf(string id) => All.FirstOrDefault(o => o.Id == id)?.State ?? 0;

		public SpeakerProfiles.Now Read(string id) => Is with { Id = id };

		private void Do(string what, Func<SpeakerProfiles.Now> now)
		{
			Did.Add(what);
			if (Breaks.Split(',').Contains(what))
			{
				throw new COMException("refused", unchecked((int)0x88890008));
			}
			if (Ignores != what)
			{
				Is = now();
			}
			if (Drags == what)
			{
				Is = Is with { Calls = Id };
			}
		}

		public void SetFormat(string id, byte[] format, byte[] mix) => Do("format", () => Is with { Format = format, Mix = mix });

		public void SetOff(string id, uint off) => Do("off", () => Is with { Off = off });

		public void SetVolume(string id, float volume) => Do("volume", () => Is with { Volume = volume });

		public void SetMuted(string id, bool muted) => Do("mute", () => Is with { Muted = muted });

		public void SetDefault(string id, int role) => Do("role" + role, () => role == 0 ? Is with { Console = id } : role == 1 ? Is with { Multimedia = id } : Is with { Calls = id });

		public SpeakerProfiles.Obs Recorder() => Obs;

		public void Wait(int ms) { }

		internal string All1 => SpeakerProfiles.Told(Is) + "|" + Is.Console + "|" + Is.Multimedia + "|" + Is.Calls + "|" + Is.Microphones;
	}

	internal static void BeginSpeakers(Application app, string[] args)
	{
		string outDir = args[Array.IndexOf(args, "--speakerstest") + 1];
		app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action)delegate
		{
			int code = 2;
			try
			{
				Directory.CreateDirectory(outDir);
				code = RunSpeakers(outDir);
			}
			catch (Exception ex)
			{
				File.WriteAllText(Path.Combine(outDir, "speakers-error.txt"), "FAIL " + ex);
			}
			finally
			{
				app.Shutdown(code);
			}
		});
	}

	private static int RunSpeakers(string outDir)
	{
		Notes n = new Notes(Path.Combine(outDir, "speakers-checks.txt"));
		SpeakerProfiles.Kind music = SpeakerProfiles.Kind.Music, movies = SpeakerProfiles.Kind.Movies;

		// one, two, one, back
		MadeWorld w = new MadeWorld();
		string at0 = w.All1;
		SpeakerProfiles.Result r1 = SpeakerProfiles.Apply(w, music);
		string at1 = w.All1;
		SpeakerProfiles.State s1 = SpeakerProfiles.Look(w);
		SpeakerProfiles.Result r2 = SpeakerProfiles.Apply(w, movies);
		string at2 = w.All1;
		SpeakerProfiles.State s2 = SpeakerProfiles.Look(w);
		w.Did.Clear();
		SpeakerProfiles.Result r3 = SpeakerProfiles.Apply(w, music);
		string did3 = string.Join(",", w.Did);
		w.Did.Clear();
		SpeakerProfiles.Result again = SpeakerProfiles.Apply(w, music);
		int idle = w.Did.Count;
		SpeakerProfiles.Result back = SpeakerProfiles.Restore(w);
		n.Check("music", r1.Done && s1.On == music && s1.CanRestore && at1 == "44100 Hz, 24 bit, 2 ch, mix 44100 Hz, enhancements off, volume 100, output for all yes, for calls no|speakers|speakers|calls|mic|mic|mic", at1);
		n.Check("movies", r2.Done && s2.On == movies && at2.StartsWith("48000 Hz, 24 bit, 2 ch, mix 48000 Hz, enhancements off, volume 100, output for all yes", StringComparison.Ordinal), at2);
		n.Check("only what is wrong is written", r3.Done && did3 == "format" && again.Done && idle == 0, did3 + "; again: " + idle);
		n.Check("restore", back.Done && w.All1 == at0 && w.Kept == "" && !w.Did.Contains("role2") && w.Device == MadeWorld.Id && !SpeakerProfiles.Restore(w).Done, w.All1);
		n.Check("tick from the device", SpeakerProfiles.Look(new MadeWorld { Kept = "x" }).On == SpeakerProfiles.Kind.None);

		// which output
		SpeakerProfiles.Result With(Action<MadeWorld> set, out MadeWorld m)
		{
			m = new MadeWorld();
			set(m);
			return SpeakerProfiles.Apply(m, music);
		}
		void Nothing(string name, Action<MadeWorld> set, string says)
		{
			SpeakerProfiles.Result r = With(set, out MadeWorld m);
			SpeakerProfiles.Result b = SpeakerProfiles.Restore(m);
			n.Check(name, !r.Done && !b.Done && m.Did.Count == 0 && m.All1 == at0 && r.Text.Contains(says, StringComparison.Ordinal) && r.Text.EndsWith(SpeakerProfiles.Untouched, StringComparison.Ordinal), r.Text);
		}
		SpeakerProfiles.Output Out(string id, int state, string name = "Speakers (Realtek(R) Audio)") => new SpeakerProfiles.Output(id, name, state);
		Nothing("not plugged in", m => { m.Device = "speakers"; m.All = new() { Out("speakers", 8), Out("other", 1) }; }, "not plugged in");
		Nothing("not plugged in, never seen", m => m.All = new() { Out("speakers", 8) }, "not plugged in");
		Nothing("switched off", m => { m.Device = "speakers"; m.All = new() { Out("speakers", 2) }; }, "switched off");
		Nothing("two of them", m => m.All = new() { Out("a", 1), Out("b", 1) }, "2 outputs");
		Nothing("none", m => m.All = new() { Out("a", 1, "Speakers (USB Audio)"), Out("b", 1, "Headset (Realtek(R) Audio)") }, "There is no output");
		SpeakerProfiles.Result moved = With(m => { m.Device = "gone"; m.All = new() { Out("gone", 4), Out(MadeWorld.Id, 1) }; }, out MadeWorld drv);
		n.Check("a new driver", moved.Done && drv.Device == MadeWorld.Id);

		// OBS
		Nothing("OBS records", m => m.Obs = SpeakerProfiles.Obs.Records, "recording or streaming");
		Nothing("OBS, not known", m => m.Obs = SpeakerProfiles.Obs.Unknown, "cannot be seen");
		MadeWorld live = new MadeWorld();
		SpeakerProfiles.Apply(live, music);
		live.Obs = SpeakerProfiles.Obs.Records;
		live.Did.Clear();
		n.Check("no way back while OBS records", !SpeakerProfiles.Restore(live).Done && live.Did.Count == 0 && live.Kept.Length > 0);
		string[] log = { "17:20:41.611: ==== Recording Start ===============", "17:20:50.000: something", "17:21:15.809: ==== Recording Stop ================", "17:22:00.000: ==== Streaming Start ===============" };
		n.Check("OBS' log", SpeakerProfiles.LastOf(log) == SpeakerProfiles.Obs.Records && SpeakerProfiles.LastOf(log.Take(3)) == SpeakerProfiles.Obs.Quiet && SpeakerProfiles.LastOf(log.Take(2)) == SpeakerProfiles.Obs.Records
			&& SpeakerProfiles.LastOf(new[] { "1: ==== Replay Buffer Start ===" }) == SpeakerProfiles.Obs.Records && SpeakerProfiles.LastOf(Array.Empty<string>()) == SpeakerProfiles.Obs.Quiet);

		// each thing failing in turn: refused, or taken and not done
		foreach ((string what, string says) in new[] { ("off", "the enhancements"), ("format", "the format"), ("volume", "the volume"), ("mute", "the mute"), ("role0", "the default"), ("role1", "the default") })
		{
			SpeakerProfiles.Result no = With(m => m.Breaks = what, out MadeWorld a), lie = With(m => m.Ignores = what, out MadeWorld b);
			n.Check("fails: " + what, !no.Done && !lie.Done && a.All1 == at0 && b.All1 == at0 && a.Kept == "" && b.Kept == "" && no.Text.Contains(says, StringComparison.Ordinal) && lie.Text.Contains(says, StringComparison.Ordinal) && no.Text.Contains("Everything is back", StringComparison.Ordinal) && lie.Text.Contains("Everything is back", StringComparison.Ordinal), no.Text);
		}
		SpeakerProfiles.Result drag = With(m => m.Drags = "role1", out MadeWorld dragged);
		n.Check("the calls moved along", !drag.Done && dragged.All1 == at0 && drag.Text.Contains("Everything is back", StringComparison.Ordinal) && drag.Text.Contains("calls", StringComparison.Ordinal), drag.Text);
		MadeWorld stuck = new MadeWorld();
		SpeakerProfiles.Apply(stuck, music);
		stuck.Ignores = "format";
		SpeakerProfiles.Result part = SpeakerProfiles.Restore(stuck);
		n.Check("back failing keeps the way back", !part.Done && stuck.Kept.Length > 0 && SpeakerProfiles.Look(stuck).On == music, part.Text);
		byte[] f = SpeakerProfiles.Stereo(44100, 32, 24, false);
		n.Check("format", Convert.ToHexString(f) == "FEFF020044AC000020620500080020001600180003000000" + "0100000000001000800000AA00389B71" && SpeakerProfiles.Rate(f) == 44100 && SpeakerProfiles.Bits(f) == 24);

		// the real ones, only read
		SpeakerProfiles.Real real = new SpeakerProfiles.Real();
		Stopwatch sw = Stopwatch.StartNew();
		SpeakerProfiles.State now = Task.Run(() => SpeakerProfiles.Look(real)).Result;
		double first = sw.Elapsed.TotalMilliseconds;
		sw.Restart();
		Task.Run(() => SpeakerProfiles.Look(real)).Wait();
		// ----- the icons
		string Icon(string name, int plug = -1, string bus = "", bool input = false, bool laptop = false) => SoundIcons.Guess(name, plug, bus, input, laptop);
		(string Want, string Got)[] kinds =
		{
			("speakers", Icon("Speakers (Realtek(R) Audio)", 1, "HDAUDIO")), ("laptop", Icon("Speakers (Realtek(R) Audio)", 1, "HDAUDIO", laptop: true)), ("headphones", Icon("MY HEADPHONES (Realtek(R) Audio)", 3, "HDAUDIO")),
			("headset", Icon("Headset (G435)", 5, "USB")), ("monitor", Icon("3 - LG ULTRAGEAR (AMD High Definition Audio Device)", 9, "HDAUDIO")), ("optical", Icon("Realtek Digital Output (Realtek(R) Audio)", 8, "HDAUDIO")),
			("stems", Icon("Headphones (Someone's AirPods Pro)", 3, "BTHENUM")), ("max", Icon("Headphones (AirPods Max)", 3, "BTHENUM")), ("buds", Icon("Headphones (Galaxy Buds2)", 3, "BTHENUM")), ("portable", Icon("Speakers (JBL Flip 6)", 1, "BTHENUM")),
			("portable", Icon("Speakers (My box)", 1, "BTHENUM")), ("interface", Icon("Speakers (Focusrite USB Audio)", 1, "USB")), ("vr", Icon("Headphones (Oculus Virtual Audio Device)".Replace("Virtual ", ""), 3)), ("pad", Icon("Speakers (DualSense Wireless Controller)", 1, "USB")),
			("virtual", Icon("CABLE Input (VB-Audio Virtual Cable)", 1)), ("s351", Icon("EDIFIER S351DB", 1, "BTHENUM")), ("blackshark", Icon("Speakers (Razer BlackShark V2 Pro)", 1, "USB")), ("speakers", Icon("", -1)),
			("seiren", Icon("Microphone (Razer Seiren Mini)", 4, "USB", true)), ("headset", Icon("Mic \u03b1\u03ba\u03bf\u03c5\u03c3\u03c4\u03b9\u03ba\u03c9\u03bd (Realtek(R) Audio)", 4, "HDAUDIO", true)), ("webcam", Icon("Microphone (HD Pro Webcam C920)", 4, "USB", true)),
			("deskmic", Icon("Microphone (USB Audio Device)", 4, "USB", true)), ("mic", Icon("Microphone (Realtek(R) Audio)", 4, "HDAUDIO", true)), ("laptopmic", Icon("Microphone Array (Realtek(R) Audio)", 4, "HDAUDIO", true, true)), ("jack", Icon("Line In (Realtek(R) Audio)", 2, "HDAUDIO", true)), ("virtual", Icon("Stereo Mix (Realtek(R) Audio)", 10, "HDAUDIO", true)),
			("broadcast", Icon("Microphone (Shure MV7)", 4, "USB", true)),
		};
		n.Check("kinds of devices", kinds.All(k => k.Want == k.Got), string.Join(", ", kinds.Where(k => k.Want != k.Got).Select(k => k.Want + " was " + k.Got)));
		string kept = SoundIcons.With(SoundIcons.With("", "{a}.{1}", "s351"), "{a}.{2}", "blackshark"), changed = SoundIcons.With(kept, "{A}.{1}", "tv"), without = SoundIcons.With(changed, "{a}.{1}", null);
		n.Check("icon chosen", SoundIcons.Chosen(kept, "{a}.{1}") == "s351" && SoundIcons.Chosen(changed, "{a}.{1}") == "tv" && SoundIcons.Chosen(changed, "{a}.{2}") == "blackshark" && SoundIcons.Chosen(without, "{a}.{1}") == null && without == "{a}.{2}=blackshark"
			&& SoundIcons.Chosen("x=nothing like it", "x") == null && SoundIcons.Chosen("x=file:Q:\\no\\such.png", "x") == null, without);
		foreach ((string look, Color back2, Color ink2) in new[] { ("dark", Color.FromRgb(0x23, 0x20, 0x1D), Colors.White), ("light", Color.FromRgb(0xF4, 0xF1, 0xED), Color.FromRgb(0x20, 0x1E, 0x1C)) })
		{
			SolidColorBrush ink = new SolidColorBrush(ink2);
			WrapPanel sheet = new WrapPanel { Width = 900.0, Background = new SolidColorBrush(back2) };
			foreach (SoundIcons.Kind k in SoundIcons.All)
			{
				StackPanel one = new StackPanel { Width = 100.0, Height = 132.0, Margin = new Thickness(0.0, 8.0, 0.0, 0.0) };
				one.Children.Add(SoundIcons.Draw(k.Id, 72.0, ink));
				one.Children.Add(new Border { Height = 30.0, Child = SoundIcons.Draw(k.Id, 24.0, ink) });
				one.Children.Add(new TextBlock { Text = k.Id, Foreground = ink, FontSize = 11.0, HorizontalAlignment = HorizontalAlignment.Center });
				sheet.Children.Add(one);
			}
			sheet.Measure(new Size(900.0, 5000.0));
			sheet.Arrange(new Rect(sheet.DesiredSize));
			sheet.UpdateLayout();
			System.Windows.Media.Imaging.RenderTargetBitmap all = new System.Windows.Media.Imaging.RenderTargetBitmap((int)sheet.ActualWidth, (int)sheet.ActualHeight, 96.0, 96.0, PixelFormats.Pbgra32);
			all.Render(sheet);
			SavePng(all, Path.Combine(outDir, "icons-" + look + ".png"));
		}
		List<AudioDevice> two = new List<AudioDevice> { new AudioDevice { Id = "a", Name = "Speakers (Realtek(R) Audio)", Plug = 1, IsDefault = true }, new AudioDevice { Id = "b", Name = "MY HEADPHONES (Realtek(R) Audio)", Plug = 3 } };
		List<AudioDevice> five = two.Concat(new[] { new AudioDevice { Id = "c", Name = "LG (AMD High Definition Audio Device)", Plug = 9 }, new AudioDevice { Id = "d", Name = "Headphones (AirPods Pro)", Plug = 3 }, new AudioDevice { Id = "e", Name = "Speakers (JBL Flip 6)", Plug = 1 } }).ToList();
		string chosen = "";
		ActionCenterQaMetrics panel2 = ActionCenter.QaRenderMetro(Path.Combine(outDir, "panel-two.png"), ActionCenterQaDevice.Desktop, currentTheme: true, outputs: two, then: a => chosen = a.QaPress(1));
		ActionCenterQaMetrics panel5 = ActionCenter.QaRenderMetro(Path.Combine(outDir, "panel-five.png"), ActionCenterQaDevice.Laptop, currentTheme: true, outputs: five);
		n.Check("outputs in the panel", chosen == "b|b" && panel2.SliderRows == 2 && panel5.SliderRows == 3 && panel2.HeightDiu == panel2.ExpectedHeightDiu, $"{chosen}; {panel2.HeightDiu} of {panel2.ExpectedHeightDiu}");
		n.Say($"INFO real: {(now.Found ? now.On + ", volume " + now.Volume : now.Why)}; read in {first:0.0} ms, again {sw.Elapsed.TotalMilliseconds:0.0} ms; OBS {real.Recorder()}");
		int refused = 0;
		foreach (Action a in new Action[] { () => real.SetVolume("x", 1f), () => real.SetDefault("x", 0), () => real.SetFormat("x", f, f), () => real.SetOff("x", 1u), () => real.SetMuted("x", false) })
		{
			try { a(); }
			catch (InvalidOperationException) { refused++; }
		}
		n.Check("a test writes nothing", refused == 5);

		// pictures, and the click
		TaskbarWindow bar = new TaskbarWindow { Left = -4000.0, Top = -4000.0, Width = 900.0, Height = 48.0 };
		bar.Show();
		bar.QaAudioSink = new List<string>();
		(Color, Color, bool) dark = (Color.FromRgb(0x1E, 0x1C, 0x1A), Color.FromRgb(0xC8, 0x8A, 0x4A), false), light = (Color.FromRgb(0xF4, 0xF1, 0xED), Color.FromRgb(0xA8, 0x62, 0x2A), false);
		int pictures = 0;
		void Draw(string name, SpeakerProfiles.State s, (Color, Color, bool) tones, double width = 376.0)
		{
			bar.QaSpeakers = s;
			SoundFlyoutQaMetrics m = bar.QaRenderSoundFlyout(Path.Combine(outDir, name + ".png"), width, tones: tones, probes: false);
			pictures++;
		}
		Draw("music", new SpeakerProfiles.State(true, "", music, 100, false, true), dark);
		Draw("movies-light", new SpeakerProfiles.State(true, "", movies, 100, false, true), light);
		Draw("quieter", new SpeakerProfiles.State(true, "", music, 60, false, true), dark);
		Draw("away", new SpeakerProfiles.State(false, "The speakers are not plugged in.", SpeakerProfiles.Kind.None, 0, false, false), dark, 332.0);
		SpeakerProfiles.QaGreek = true;
		Draw("greek", new SpeakerProfiles.State(true, "", movies, 80, false, true), dark);
		n.Check("in Greek", SpeakerProfiles.NameOf(music) == "Μουσική και βίντεο" && With(m => m.Obs = SpeakerProfiles.Obs.Records, out _).Text == "Το OBS γράφει ή εκπέμπει τώρα. Δεν άλλαξε τίποτα.");
		SpeakerProfiles.QaGreek = false;
		Draw("none", new SpeakerProfiles.State(true, "", SpeakerProfiles.Kind.None, 100, false, false), dark);
		MadeWorld clicked = new MadeWorld();
		bar.SpeakerWorld = clicked;
		string Click(int which)
		{
			Task t = bar.QaSpeakersClick(which);
			Until(() => t.IsCompleted, 4000);
			return bar.QaSpeakersSays;
		}
		string c1 = Click(1), c2 = Click(2), c3 = Click(0);
		clicked.Obs = SpeakerProfiles.Obs.Records;
		string c4 = Click(2);
		n.Check("clicks", c1 == "Music|On the speakers: treble 0, bass -2" && c2.StartsWith("Movies|", StringComparison.Ordinal) && c3.StartsWith("None|The sound is as it was", StringComparison.Ordinal) && c4.StartsWith("None|OBS is recording", StringComparison.Ordinal), string.Join(" / ", c1, c2, c3, c4));
		bar.Close();
		n.Say(n.Bad == 0 ? "ALL PASS" : n.Bad + " FAILED");
		return n.Bad == 0 ? 0 : 1;
	}

	// ---- the real thing

	private sealed class RoundWorld : SpeakerProfiles.IWorld
	{
		private readonly SpeakerProfiles.Real _r = new SpeakerProfiles.Real();

		internal int Written;   // formats

		public string Device { get; set; } = "";

		public string Kept { get; set; } = "";

		public List<SpeakerProfiles.Output> Outputs() => _r.Outputs();

		public int StateOf(string id) => _r.StateOf(id);

		public SpeakerProfiles.Now Read(string id) => _r.Read(id);

		public void SetFormat(string id, byte[] f, byte[] m) { Written++; _r.SetFormat(id, f, m); }

		public void SetOff(string id, uint off) => _r.SetOff(id, off);

		public void SetVolume(string id, float v) => _r.SetVolume(id, v);

		public void SetMuted(string id, bool m) => _r.SetMuted(id, m);

		public void SetDefault(string id, int role) => _r.SetDefault(id, role);

		public SpeakerProfiles.Obs Recorder() => _r.Recorder();

		public void Wait(int ms) => _r.Wait(ms);
	}

	// far: from another beginning (the calls' device as the output of everything, volume 60, enhancements on), so that every
	// step has something to do and something to put back.
	internal static void SpeakersRound(string file, bool far)
	{
		Notes n = new Notes(file);
		RoundWorld w = new RoundWorld();
		if (!far || SpeakerProfiles.Find(w).Device is not SpeakerProfiles.Output device || w.Recorder() != SpeakerProfiles.Obs.Quiet)
		{
			Round(n, w);
			return;
		}
		SpeakerProfiles.Now first = w.Read(device.Id);
		try
		{
			w.SetVolume(device.Id, 0.6f);
			w.SetOff(device.Id, 0u);
			w.SetDefault(first.Calls, 0);
			w.SetDefault(first.Calls, 1);
			Thread.Sleep(400);
			Round(n, w);
		}
		finally
		{
			SpeakerProfiles.Result r = SpeakerProfiles.Put(w, first);
			n.Check("everything as it was found", r.Done && Alike(first, w.Read(device.Id)), r.Text + SpeakerProfiles.Told(w.Read(device.Id)));
		}
	}

	private static void Round(Notes n, RoundWorld w)
	{

		// an output that is there but not plugged in: the message, and nothing changed
		(SpeakerProfiles.Output? device, string why) = SpeakerProfiles.Find(w);
		if (device == null)
		{
			n.Check("speakers", false, why);
			return;
		}
		SpeakerProfiles.Now start = w.Read(device.Id);
		n.Say("INFO start: " + SpeakerProfiles.Told(start));
		if (w.Outputs().FirstOrDefault(o => o.State == 8) is SpeakerProfiles.Output loose)
		{
			w.Device = loose.Id;
			SpeakerProfiles.Result no = SpeakerProfiles.Apply(w, SpeakerProfiles.Kind.Movies);
			n.Check("a real output that is not plugged in", !no.Done && w.Written == 0 && w.Kept == "" && Alike(start, w.Read(device.Id)), no.Text);
			w.Device = "";
		}
		string heard = Heard(start.Multimedia, out bool played);
		n.Say("INFO sound before: " + heard);
		foreach (SpeakerProfiles.Kind k in new[] { SpeakerProfiles.Kind.Music, SpeakerProfiles.Kind.Movies, SpeakerProfiles.Kind.Music, SpeakerProfiles.Kind.None })
		{
			int before = w.Written;
			Stopwatch sw = Stopwatch.StartNew();
			SpeakerProfiles.Result r = k == SpeakerProfiles.Kind.None ? SpeakerProfiles.Restore(w) : SpeakerProfiles.Apply(w, k);
			double took = sw.Elapsed.TotalMilliseconds;
			SpeakerProfiles.Now now = w.Read(device.Id);
			bool right = k == SpeakerProfiles.Kind.None ? Alike(start, now) : SpeakerProfiles.Look(w).On == k && now.Volume > 0.995f && !now.Muted;
			string sound = Heard(k == SpeakerProfiles.Kind.None ? start.Multimedia : device.Id, out bool plays);
			n.Check(k == SpeakerProfiles.Kind.None ? "back" : k.ToString(), r.Done && right && now.Calls == start.Calls && now.Microphones == start.Microphones && (!played || plays), $"{r.Text}{SpeakerProfiles.Told(now)}; formats written {w.Written - before}; {took:0} ms; calls and microphones the same; sound: {sound}");
		}
		n.Say(n.Bad == 0 ? "ALL PASS" : n.Bad + " FAILED");
	}

	private static bool Alike(SpeakerProfiles.Now a, SpeakerProfiles.Now b) => a.Format.SequenceEqual(b.Format) && a.Off == b.Off && Math.Abs(a.Volume - b.Volume) < 0.006f && a.Muted == b.Muted && a.Console == b.Console && a.Multimedia == b.Multimedia && a.Calls == b.Calls && a.Microphones == b.Microphones;

	// What comes out of an output during the next seconds (its meter), and how long until it does.
	private static string Heard(string id, out bool plays)
	{
		IMMDeviceEnumeratorFull en = (IMMDeviceEnumeratorFull)Activator.CreateInstance(System.Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;
		Marshal.ThrowExceptionForHR(en.GetDevice(id, out IMMDevice d));
		Guid meter = new Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064");
		Marshal.ThrowExceptionForHR(d.Activate(ref meter, 1, 0, out object o));
		IAudioMeterInformation m = (IAudioMeterInformation)o;
		Stopwatch sw = Stopwatch.StartNew();
		double since = -1.0;
		int loud = 0, all = 0;
		while (sw.ElapsedMilliseconds < (since < 0.0 ? 6000 : (long)since + 2000))
		{
			if (m.GetPeakValue(out float p) == 0 && p > 0.0005f)
			{
				since = since < 0.0 ? sw.Elapsed.TotalMilliseconds : since;
				loud++;
			}
			all += since < 0.0 ? 0 : 1;
			Thread.Sleep(40);
		}
		plays = since >= 0.0 && loud > all / 4;
		return since < 0.0 ? "none in 6 s" : $"after {since:0} ms, in {loud} of {all} looks";
	}
}
