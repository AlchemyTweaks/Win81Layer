using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;

#nullable enable

namespace Win81Layer;

// Two ways of sounding for one pair of speakers, each with one click: for music and video (24 bit, 44.1 kHz) and for films
// (24 bit, 48 kHz). Both make the speakers the output of everything but calls, switch Windows' enhancements off and turn the
// volume fully up. What is in use is always read from Windows, never from what was clicked last. Before a change everything it
// touches is kept, after it everything is read again, and if one thing is not as it should be, all of it is put back. The
// microphones and the devices for calls are never written, only looked at to be sure they stayed the same.
// (Treble, bass and the input are knobs on the speakers themselves: for them there is only a reminder.)
internal static class SpeakerProfiles
{
	internal enum Kind { None, Music, Movies }

	// The words of the profiles in the language chosen for them: English like the rest of the launcher, or Greek.
	internal static string T(string english, string greek) => SettingsStore.FastSnapshot.SpeakerLanguage == "el" || QaGreek ? greek : english;

	internal static bool QaGreek;

	internal static string NameOf(Kind k) => k == Kind.Movies ? T("Movies", "Ταινίες") : T("Music and video", "Μουσική και βίντεο");

	internal static string UsualNote(Kind k) => k == Kind.Movies ? T("bass 0 for fuller effects, back to -2 for music", "bass 0 αν θες πιο γεμάτα εφέ, γύρνα το στο -2 για μουσική") : "treble 0, bass -2";

	internal static int RateOf(Kind k) => k == Kind.Movies ? 48000 : 44100;

	// The user's own words, or the usual ones (null: never written; "" is a wish for none).
	internal static string NoteOf(Kind k, AppSettings s) => ((k == Kind.Movies ? s.SpeakerMoviesNote : s.SpeakerMusicNote) ?? UsualNote(k)).Trim();

	// State: 1 in use, 2 switched off, 4 not there, 8 not plugged in.
	internal sealed record Output(string Id, string Name, int State);

	// Everything a profile changes (the format, the enhancements, the volume, the outputs) and what it must not (calls, microphones).
	internal sealed record Now(string Id, byte[] Format, byte[] Mix, uint Off, float Volume, bool Muted, string Console, string Multimedia, string Calls, string Microphones);

	internal enum Obs { Quiet, Records, Unknown }

	// Windows, or a made one in the tests.
	internal interface IWorld
	{
		string Device { get; set; }   // the speakers' id, as last found

		string Kept { get; set; }     // how everything was before the first profile

		List<Output> Outputs();

		int StateOf(string id);       // 0: not known at all

		Now Read(string id);

		void SetFormat(string id, byte[] format, byte[] mix);

		void SetOff(string id, uint off);

		void SetVolume(string id, float volume);

		void SetMuted(string id, bool muted);

		void SetDefault(string id, int role);

		Obs Recorder();

		void Wait(int ms);
	}

	internal sealed record Result(bool Done, string Text);

	// Found: Why says why not. On: the profile the speakers are in now. CanRestore: there is something to go back to.
	internal sealed record State(bool Found, string Why, Kind On, int Volume, bool Muted, bool CanRestore);

	private static readonly object One = new object();

	// ---- which output

	internal static string Untouched => T("Nothing was changed.", "Δεν άλλαξε τίποτα.");

	internal static (Output? Device, string Why) Find(IWorld w)
	{
		int known = w.Device.Length > 0 ? w.StateOf(w.Device) : 0;
		if (known == 1)
		{
			return (new Output(w.Device, "", 1), "");
		}
		if (known is 2 or 8)
		{
			return (null, Away(known));
		}
		// a new driver gives a new id: then the one output in use that is called Speakers and is Realtek's
		List<Output> like = w.Outputs().Where(o => IsSpeakers(o.Name)).ToList(), here = like.Where(o => o.State == 1).ToList();
		return here.Count == 1 ? (here[0], "")
			: here.Count > 1 ? (null, T(here.Count + " outputs of Realtek are called Speakers, so it is not clear which one to use.", "Βρέθηκαν " + here.Count + " έξοδοι «Speakers» της Realtek και δεν είναι σαφές ποια είναι τα ηχεία."))
			: (null, like.FirstOrDefault(o => o.State is 2 or 8) is Output away ? Away(away.State) : T("There is no output of Realtek called Speakers.", "Δεν βρέθηκε έξοδος «Speakers» της Realtek."));
	}

	private static string Away(int state) => state == 2 ? T("The speakers are switched off in Windows.", "Η έξοδος των ηχείων είναι απενεργοποιημένη στα Windows.") : T("The speakers are not plugged in.", "Τα ηχεία δεν είναι συνδεδεμένα στον υπολογιστή.");

	private static bool IsSpeakers(string name) => (name.StartsWith("Speakers", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Ηχεία", StringComparison.OrdinalIgnoreCase)) && name.Contains("Realtek", StringComparison.OrdinalIgnoreCase);

	// ---- how they are now

	internal static State Look(IWorld w)
	{
		try
		{
			(Output? device, string why) = Find(w);
			if (device == null)
			{
				return new State(false, why, Kind.None, 0, false, w.Kept.Length > 0);
			}
			Now now = w.Read(device.Id);
			return new State(true, "", On(now), (int)Math.Round(now.Volume * 100f), now.Muted, w.Kept.Length > 0);
		}
		catch (Exception ex)
		{
			Logger.Log("Speakers: " + ex.Message);
			return new State(false, Silent, Kind.None, 0, false, w.Kept.Length > 0);
		}
	}

	// The volume is not asked: turning it down does not make it another profile.
	private static Kind On(Now n) => n.Console != n.Id || n.Multimedia != n.Id || n.Off != 1u ? Kind.None : Is(n.Format, RateOf(Kind.Music)) ? Kind.Music : Is(n.Format, RateOf(Kind.Movies)) ? Kind.Movies : Kind.None;

	// ---- the format as Windows keeps it (WAVEFORMATEXTENSIBLE)

	internal static int Rate(byte[] f) => f.Length >= 16 ? BitConverter.ToInt32(f, 4) : 0;

	internal static int Channels(byte[] f) => f.Length >= 16 ? BitConverter.ToInt16(f, 2) : 0;

	internal static int Bits(byte[] f) => f.Length >= 40 && BitConverter.ToUInt16(f, 0) == 0xFFFE ? BitConverter.ToInt16(f, 18) : f.Length >= 16 ? BitConverter.ToInt16(f, 14) : 0;

	private static bool Is(byte[] f, int rate) => Rate(f) == rate && Channels(f) == 2 && Bits(f) == 24;

	private static bool Same(byte[] a, byte[] b) => Rate(a) == Rate(b) && Channels(a) == Channels(b) && Bits(a) == Bits(b);

	internal static byte[] Stereo(int rate, int room, int bits, bool real)
	{
		byte[] f = new byte[40];
		int block = 2 * room / 8;
		BitConverter.TryWriteBytes(f.AsSpan(0), (ushort)0xFFFE);
		BitConverter.TryWriteBytes(f.AsSpan(2), (short)2);
		BitConverter.TryWriteBytes(f.AsSpan(4), rate);
		BitConverter.TryWriteBytes(f.AsSpan(8), rate * block);
		BitConverter.TryWriteBytes(f.AsSpan(12), (short)block);
		BitConverter.TryWriteBytes(f.AsSpan(14), (short)room);
		BitConverter.TryWriteBytes(f.AsSpan(16), (short)22);
		BitConverter.TryWriteBytes(f.AsSpan(18), (short)bits);
		BitConverter.TryWriteBytes(f.AsSpan(20), 3);   // front left, front right
		new Guid(real ? 3 : 1, 0, 0x10, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71).TryWriteBytes(f.AsSpan(24));
		return f;
	}

	// ---- the change

	private sealed record Step(string Name, Func<Now, bool> Right, Action Do);

	private static string Silent => T("Windows does not answer about sound.", "Τα Windows δεν απαντούν για τον ήχο.");

	private static string TheFormat => T("the format", "η μορφή του ήχου");

	private static string TheEnhancements => T("the enhancements", "οι ενισχύσεις");

	private static string TheVolume => T("the volume", "η ένταση");

	private static string TheMute => T("the mute", "η σίγαση");

	private static string TheDefault => T("the default output", "η προεπιλεγμένη έξοδος");

	internal static Result Apply(IWorld w, Kind kind)
	{
		lock (One)
		{
			try
			{
				if (Blocked(w) is string why)
				{
					return new Result(false, why + " " + Untouched);
				}
				(Output? device, string not) = Find(w);
				if (device == null)
				{
					return new Result(false, not + " " + Untouched);
				}
				string id = device.Id;
				Now before = w.Read(id);
				bool first = w.Kept.Length == 0;
				if (first)
				{
					w.Kept = JsonSerializer.Serialize(before);
				}
				w.Device = id;
				int rate = RateOf(kind);
				// (the output last: until everything is right, the sound stays where it was)
				Result r = Change(w, before, new List<Step>
				{
					new Step(TheEnhancements, n => n.Off == 1u, () => w.SetOff(id, 1u)),
					new Step(TheFormat, n => Is(n.Format, rate), delegate
					{
						try { w.SetFormat(id, Stereo(rate, 32, 24, false), Stereo(rate, 32, 32, true)); }
						catch (COMException) { w.SetFormat(id, Stereo(rate, 24, 24, false), Stereo(rate, 32, 32, true)); }   // a driver that packs the 24 bits
					}),
					new Step(TheVolume, n => n.Volume > 0.995f, () => w.SetVolume(id, 1f)),
					new Step(TheMute, n => !n.Muted, () => w.SetMuted(id, false)),
					new Step(TheDefault, n => n.Console == id && n.Multimedia == id, delegate { w.SetDefault(id, 0); w.SetDefault(id, 1); })
				}, kind.ToString());
				if (!r.Done && first)
				{
					w.Kept = "";
				}
				return r;
			}
			catch (Exception ex)
			{
				Logger.Log("Speakers: " + ex.Message);
				return new Result(false, Silent + " " + Untouched);
			}
		}
	}

	// Back to how everything was before the first profile.
	internal static Result Restore(IWorld w)
	{
		lock (One)
		{
			try
			{
				if (w.Kept.Length == 0 || JsonSerializer.Deserialize<Now>(w.Kept) is not Now kept)
				{
					return new Result(false, T("There is nothing to go back to.", "Δεν υπάρχει κάτι για επαναφορά."));
				}
				if (Blocked(w) is string why)
				{
					return new Result(false, why + " " + Untouched);
				}
				int there = w.StateOf(kept.Id);
				if (there != 1)
				{
					return new Result(false, (there is 2 or 8 ? Away(there) : T("The output from before is not there any more.", "Η έξοδος που κρατήθηκε δεν υπάρχει πια.")) + " " + Untouched);
				}
				Result r = Change(w, w.Read(kept.Id), Back(w, kept), "back");
				if (r.Done)
				{
					w.Kept = "";
				}
				return r;
			}
			catch (Exception ex)
			{
				Logger.Log("Speakers: " + ex.Message);
				return new Result(false, Silent + " " + Untouched);
			}
		}
	}

	// (for the real test: from anywhere back to exactly this)
	internal static Result Put(IWorld w, Now to) => Change(w, w.Read(to.Id), Back(w, to), "put");

	private static string? Blocked(IWorld w) => w.Recorder() switch
	{
		Obs.Records => T("OBS is recording or streaming.", "Το OBS γράφει ή εκπέμπει τώρα."),
		Obs.Unknown => T("OBS is open and it cannot be seen whether it is recording.", "Το OBS είναι ανοιχτό και δεν φαίνεται αν γράφει."),
		_ => null
	};

	private static List<Step> Back(IWorld w, Now to) => new List<Step>
	{
		new Step(TheDefault, n => n.Console == to.Console && n.Multimedia == to.Multimedia, delegate
		{
			foreach ((string id, int role) in new[] { (to.Console, 0), (to.Multimedia, 1) })
			{
				if (id.Length > 0)
				{
					w.SetDefault(id, role);
				}
			}
		}),
		new Step(TheFormat, n => Same(n.Format, to.Format), () => w.SetFormat(to.Id, to.Format, to.Mix)),
		new Step(TheEnhancements, n => n.Off == to.Off, () => w.SetOff(to.Id, to.Off)),
		new Step(TheVolume, n => Math.Abs(n.Volume - to.Volume) < 0.006f, () => w.SetVolume(to.Id, to.Volume)),
		new Step(TheMute, n => n.Muted == to.Muted, () => w.SetMuted(to.Id, to.Muted))
	};

	// Only what is not right yet is written: a format written again cuts the sound for a moment.
	private static Result Change(IWorld w, Now before, List<Step> steps, string what)
	{
		string failed = "";
		try
		{
			foreach (Step s in steps.Where(s => !s.Right(before)))
			{
				failed = s.Name;
				s.Do();
			}
			failed = Wrong(w, before, steps);
			if (failed.Length == 0)
			{
				Logger.Log("Speakers: " + what + ": " + Told(w.Read(before.Id)));
				return new Result(true, "");
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Speakers: " + what + ": " + failed + ": " + ex.Message);
		}
		// all of it back, each thing for itself: one that fails must not keep the others from going back
		List<Step> back = Back(w, before);
		if (before.Calls.Length > 0)
		{
			back.Add(new Step(T("the device for calls", "η συσκευή για κλήσεις"), n => n.Calls == before.Calls, () => w.SetDefault(before.Calls, 2)));   // (only if Windows took it along)
		}
		foreach (Step s in back)
		{
			try
			{
				if (!s.Right(w.Read(before.Id)))
				{
					s.Do();
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Speakers: back: " + s.Name + ": " + ex.Message);
			}
		}
		string left;
		try { left = Wrong(w, before, back); }
		catch (Exception ex) { left = ex.Message; }
		Logger.Log("Speakers: " + what + " failed at: " + failed + (left.Length == 0 ? "; all put back" : "; not put back: " + left));
		return new Result(false, T("It did not work: ", "Δεν πέτυχε: ") + failed + ". " + (left.Length == 0 ? T("Everything is back as it was.", "Όλα γύρισαν όπως ήταν.") : T("Not put back: ", "Δεν γύρισε πίσω: ") + left + "."));
	}

	// Reads until everything is right, twice in a row, for at most two seconds. What is still wrong, or "".
	private static string Wrong(IWorld w, Now before, List<Step> steps)
	{
		string wrong = "";
		int right = 0;
		for (int i = 0; i < 14 && right < 2; i++)
		{
			if (i > 0)
			{
				w.Wait(150);
			}
			Now now = w.Read(before.Id);
			wrong = string.Join(", ", steps.Where(s => !s.Right(now)).Select(s => s.Name));
			if (now.Calls != before.Calls || now.Microphones != before.Microphones)
			{
				wrong += (wrong.Length > 0 ? ", " : "") + T("the devices for calls or the microphone changed", "άλλαξαν οι συσκευές για κλήσεις ή μικρόφωνο");
			}
			right = wrong.Length == 0 ? right + 1 : 0;
		}
		return wrong;
	}

	// One line for the log: values only, no names.
	internal static string Told(Now n) => $"{Rate(n.Format)} Hz, {Bits(n.Format)} bit, {Channels(n.Format)} ch, mix {Rate(n.Mix)} Hz, enhancements {(n.Off == 1u ? "off" : "on")}, volume {n.Volume * 100f:0}{(n.Muted ? " muted" : "")}, output for all {(n.Console == n.Id && n.Multimedia == n.Id ? "yes" : "no")}, for calls {(n.Calls == n.Id ? "yes" : "no")}";

	// ---- does OBS record or stream? Its log says so, line by line as it happens.

	internal static Obs LastOf(IEnumerable<string> log)
	{
		HashSet<string> on = new HashSet<string>(StringComparer.Ordinal);
		foreach (string line in log)
		{
			int at = line.IndexOf("==== ", StringComparison.Ordinal);
			if (at < 0)
			{
				continue;
			}
			foreach (string what in new[] { "Recording", "Streaming", "Replay Buffer" })
			{
				if (string.CompareOrdinal(line, at + 5, what + " Start", 0, what.Length + 6) == 0)
				{
					on.Add(what);
				}
				else if (string.CompareOrdinal(line, at + 5, what + " Stop", 0, what.Length + 5) == 0)
				{
					on.Remove(what);
				}
			}
		}
		return on.Count > 0 ? Obs.Records : Obs.Quiet;
	}

	private static Obs RecorderNow()
	{
		Process[] all = Process.GetProcessesByName("obs64").Concat(Process.GetProcessesByName("obs32")).ToArray();
		try
		{
			Obs said = Obs.Quiet;
			foreach (Process p in all)
			{
				DateTime started = p.StartTime.AddSeconds(-5.0);
				List<string> places = new List<string> { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio", "logs") };
				if (ProcessPaths.Ask((uint)p.Id) is string exe && Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(exe))) is string home)
				{
					places.Add(Path.Combine(home, "config", "obs-studio", "logs"));   // the portable one
				}
				List<FileInfo> logs = places.Where(Directory.Exists).SelectMany(d => new DirectoryInfo(d).GetFiles("*.txt")).Where(f => f.CreationTime >= started || f.LastWriteTime >= started).ToList();
				if (logs.Count == 0)
				{
					return Obs.Unknown;
				}
				foreach (FileInfo f in logs)
				{
					using StreamReader r = new StreamReader(new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
					said = LastOf(Lines(r)) == Obs.Records ? Obs.Records : said;
				}
			}
			return said;
		}
		catch (Exception ex)
		{
			Logger.Log("Speakers: OBS: " + ex.Message);
			return Obs.Unknown;
		}
		finally
		{
			foreach (Process p in all)
			{
				p.Dispose();
			}
		}
	}

	private static IEnumerable<string> Lines(StreamReader r)
	{
		while (r.ReadLine() is string line)
		{
			yield return line;
		}
	}

	// ---- Windows

	internal sealed class Real : IWorld
	{
		private static readonly Guid Volume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");

		private static readonly AUDIO_PROPERTYKEY NoEnhancements = new AUDIO_PROPERTYKEY { fmtid = new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), pid = 5 };

		private Guid _ctx;

		public string Device { get => SettingsStore.FastSnapshot.SpeakerDevice; set => Keep(value != Device, s => s.SpeakerDevice = value); }

		public string Kept { get => SettingsStore.FastSnapshot.SpeakerBefore; set => Keep(value != Kept, s => s.SpeakerBefore = value); }

		private static void Keep(bool other, Action<AppSettings> set)
		{
			if (other && !SettingsStore.TryUpdate(set))
			{
				throw new IOException("the settings could not be kept");   // nothing is changed that could not be put back
			}
		}

		private static T Made<T>(string clsid) => (T)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid(clsid))!)!;

		private static IMMDeviceEnumeratorFull Devices() => Made<IMMDeviceEnumeratorFull>("BCDE0395-E52F-467C-8E3D-C4579291692E");

		private static IPolicyConfig Policy() => Made<IPolicyConfig>("870af99c-171d-4f9e-af0d-e63df40c2bc9");

		private static void Must(int hr) => Marshal.ThrowExceptionForHR(hr);

		public List<Output> Outputs()
		{
			List<Output> l = new List<Output>();
			Must(Devices().EnumAudioEndpoints(0, 0xF, out IMMDeviceCollection all));
			all.GetCount(out int n);
			for (int i = 0; i < n; i++)
			{
				if (all.Item(i, out IMMDevice d) == 0 && d != null && d.GetId(out string id) == 0 && d.GetState(out int state) == 0)
				{
					l.Add(new Output(id, AudioDevices.FriendlyNameOf(d) ?? "", state & 0xF));
				}
			}
			return l;
		}

		public int StateOf(string id) => Devices().GetDevice(id, out IMMDevice d) == 0 && d != null && d.GetState(out int state) == 0 ? state & 0xF : 0;

		public Now Read(string id)
		{
			IPolicyConfig p = Policy();
			AUDIO_PROPERTYKEY k = NoEnhancements;
			uint off = p.GetPropertyValue(id, true, ref k, out AUDIO_PROPVARIANT v) == 0 && v.vt != 0 ? (uint)(ulong)v.p : 0u;   // (nothing there: they are on)
			IAudioEndpointVolume loud = Loud(id);
			Must(loud.GetMasterVolumeLevelScalar(out float level));
			Must(loud.GetMute(out bool muted));
			IMMDeviceEnumeratorFull en = Devices();
			string Of(int flow, int role) => en.GetDefaultAudioEndpoint(flow, role, out IMMDevice d) == 0 && d != null && d.GetId(out string at) == 0 ? at : "";
			return new Now(id, Taken(p.GetDeviceFormat(id, false, out nint f), f), Taken(p.GetMixFormat(id, out nint m), m), off, level, muted, Of(0, 0), Of(0, 1), Of(0, 2), Of(1, 0) + "|" + Of(1, 1) + "|" + Of(1, 2));
		}

		private static byte[] Taken(int hr, nint f)
		{
			Must(hr);
			byte[] b = new byte[18 + (ushort)Marshal.ReadInt16(f, 16)];
			Marshal.Copy(f, b, 0, b.Length);
			Marshal.FreeCoTaskMem(f);
			return b;
		}

		private static IAudioEndpointVolume Loud(string id)
		{
			Must(Devices().GetDevice(id, out IMMDevice d));
			Guid iid = Volume;
			Must(d.Activate(ref iid, 1, 0, out object o));
			return (IAudioEndpointVolume)o;
		}

		public void SetFormat(string id, byte[] format, byte[] mix)
		{
			SettingsGuard.ThrowIfReadOnly("format of an output");
			nint f = Marshal.AllocCoTaskMem(format.Length), m = Marshal.AllocCoTaskMem(mix.Length);
			try
			{
				Marshal.Copy(format, 0, f, format.Length);
				Marshal.Copy(mix, 0, m, mix.Length);
				Must(Policy().SetDeviceFormat(id, f, m));
			}
			finally
			{
				Marshal.FreeCoTaskMem(f);
				Marshal.FreeCoTaskMem(m);
			}
		}

		public void SetOff(string id, uint off)
		{
			SettingsGuard.ThrowIfReadOnly("enhancements of an output");
			AUDIO_PROPERTYKEY k = NoEnhancements;
			AUDIO_PROPVARIANT v = new AUDIO_PROPVARIANT { vt = 19, p = (nint)off };   // VT_UI4
			Must(Policy().SetPropertyValue(id, true, ref k, ref v));
		}

		public void SetVolume(string id, float volume)
		{
			SettingsGuard.ThrowIfReadOnly("volume of an output");
			Must(Loud(id).SetMasterVolumeLevelScalar(volume, ref _ctx));
		}

		public void SetMuted(string id, bool muted)
		{
			SettingsGuard.ThrowIfReadOnly("mute of an output");
			int hr = Loud(id).SetMute(muted, ref _ctx);   // (1: it was so already)
			Must(hr);
		}

		public void SetDefault(string id, int role)
		{
			SettingsGuard.ThrowIfReadOnly("default audio device");
			Must(Policy().SetDefaultEndpoint(id, role));
		}

		public Obs Recorder() => RecorderNow();

		public void Wait(int ms) => Thread.Sleep(ms);
	}

	// --speakers on | off | status | music | movies | restore: from another process, with the same steps as a click; the
	// running shell is told.
	internal static void FromOutside(string? what)
	{
		Real w = new Real();
		switch (what)
		{
		case "on" or "off":
			SettingsStore.TryUpdate(s => s.SpeakerButtons = what == "on");
			break;
		case "music" or "movies" or "restore":
			Result r = what == "restore" ? Restore(w) : Apply(w, what == "music" ? Kind.Music : Kind.Movies);
			Logger.Log("Speakers: " + what + " by command: " + (r.Done ? "done" : r.Text));
			if (!r.Done)
			{
				throw new InvalidOperationException(r.Text);
			}
			break;
		case "status":
			break;
		default:
			throw new ArgumentException("--speakers requires on, off, status, music, movies or restore.");
		}
		State now = Look(w);
		Logger.Log("Speakers: " + (SettingsStore.Load().SpeakerButtons ? "on" : "off") + ", " + (now.Found ? "profile " + now.On : now.Why) + (now.CanRestore ? ", can go back" : ""));
		if (what != "status")
		{
			ShellProfileChangeSignal.Set();
		}
	}
}
