#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;

namespace Win81Layer;

// What Windows' registry says about one program's notifications, and what our note says about it.
internal readonly record struct NoticeKey(bool There, uint? Enabled, uint? Banner, string? Sound, bool Odd, long Added, string? Note)
{
	internal bool Ours => Note != null;
}

// Windows' own banners: off for one program after the other, and back in every case. Windows still keeps every notification.
//
// For each program two values are written below Windows' "Notifications\Settings\<program>": ShowBanner = 0 and SoundFile = "".
// What stood there before is noted first, in the same registry, so that everybody can give it back who finds the note: the launcher, the
// supervisor as its very first act, the rescue page, the setup. Nothing else of Windows is ever written.
//
// A program Windows has no key for gets one from us: whoever makes it shows the program's first notification (measured, no exception). Such a key
// goes again as long as there is nothing in it but what we have written.
//
// This class stands apart on purpose: the system's own calls, no other class of ours and no other assembly, no log, no settings. It has
// to work at once and when everything else is broken. It may run twice or in two processes at the same time without harm.
internal static unsafe class NoticesSwitch
{
	// "AlchemyLauncher.exe --notices-back": gives everything back and ends. For the setup, and by hand.
	internal const string Switch = "--notices-back";

	private const string Windows = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";

	private const string WindowsAll = @"Software\Microsoft\Windows\CurrentVersion\PushNotifications";

	private const string Policy = @"Software\Policies\Microsoft\Windows\CurrentVersion\PushNotifications";

	private const string Own = @"Software\Win81Layer\Notices";

	private const string Banner = "ShowBanner", Sound = "SoundFile", Enabled = "Enabled", Added = "LastNotificationAddedTime";

	// The tests put everything below a key of their own.
	internal static string? Root;

	internal static Action<string>? Step;   // the tests: what was just done, to do something in between

	internal static Func<long> Clock = static () => DateTime.UtcNow.ToFileTimeUtc();

	internal static string Watched => Settings;

	private static string Settings => Root == null ? Windows : Root + @"\Settings";

	private static string All => Root == null ? WindowsAll : Root + @"\PushNotifications";

	private static string Home => Root == null ? Own : Root + @"\Notices";

	private static string Was => Home + @"\Was";

	private static readonly object Gate = new object();

	// Nothing may be taken: from the start, and again after everything was given back for a reason. Only Allow ends that; it cannot end the other
	// two: this launcher ends (for good), or the engine is stuck in the middle of something (Bar, until Unbar).
	private const int Stopped_ = 1, Barred = 2, Ended = 4;

	private static int _shut = Stopped_;

	internal static bool Stopped => Volatile.Read(ref _shut) != 0;

	internal static void Allow() => Interlocked.And(ref _shut, ~Stopped_);

	internal static void Bar() => Interlocked.Or(ref _shut, Stopped_ | Barred);

	internal static void Unbar() => Interlocked.And(ref _shut, ~Barred);

	// The launcher ends: everything back, and whoever is just about to take one finds the door locked.
	internal static int End()
	{
		Interlocked.Or(ref _shut, Stopped_ | Ended);
		return Back();
	}

	// (the tests: the next launcher)
	internal static void Anew()
	{
		if (Testing)
		{
			Volatile.Write(ref _shut, Stopped_);
		}
	}

	internal static bool MayWrite => !Closed;

	// Since when a program is silent in Windows, and until when it was: whose a notification is goes by these times.
	private static readonly Dictionary<string, (long From, long To)> Times = new Dictionary<string, (long, long)>(StringComparer.OrdinalIgnoreCase);

	internal static (long From, long To) Since(string program)
	{
		lock (Times)
		{
			return Times.TryGetValue(program, out (long, long) t) ? t : (long.MaxValue, long.MaxValue);
		}
	}

	// A test process never touches what is real (set by SettingsStore.ReadOnlyDiagnostics).
	internal static volatile bool Testing;

	private static bool Closed => Testing && Root == null;

	// --- reading ---

	// Every program Windows has a key for.
	internal static List<string> Programs() => Changed(new Dictionary<string, (long, bool)>(StringComparer.OrdinalIgnoreCase));

	// Those whose key is new or was written to since the last time, by what "had" remembers. Windows tells the time of the last write of each
	// key while it counts them up, so only those are opened. Some names have a backslash in them: those are keys below keys.
	internal static List<string> Changed(Dictionary<string, (long At, bool Below)> had)
	{
		List<string> all = new List<string>();
		try
		{
			using Key k = Key.Open(Settings, write: false);
			if (k.Is)
			{
				Changed("", k, 0, had, all);
			}
		}
		catch (Exception)
		{
		}
		return all;
	}

	private static void Changed(string path, Key k, int depth, Dictionary<string, (long At, bool Below)> had, List<string> all)
	{
		foreach ((string name, long at) in k.Keys())
		{
			string p = path.Length == 0 ? name : path + "\\" + name;
			bool known = had.TryGetValue(p, out (long At, bool Below) h);
			if (known && h.At == at && !h.Below)
			{
				continue;
			}
			using Key sub = Key.Open(Settings + "\\" + p, write: false);
			if (!sub.Is)
			{
				continue;
			}
			bool below = depth < 8 && sub.HasKeys;
			if ((!known || h.At != at) && (!below || sub.HasValues))
			{
				all.Add(p);
			}
			// (Windows' clock for this moves in steps: one that was written just now is looked at once more the next time)
			had[p] = (DateTime.UtcNow.ToFileTimeUtc() - at is > -400000L and < 400000L ? at - 1L : at, below);
			if (below)
			{
				Changed(p, sub, depth + 1, had, all);
			}
		}
	}

	// The user does not want this one in Windows' list: then it is gone from there as soon as its banner is, and nothing can be read from that.
	internal static bool InList(string program)
	{
		using Key k = Key.Open(Settings + "\\" + program, write: false);
		return k.Number("ShowInActionCenter", out _) != 0u;
	}

	internal static NoticeKey Read(string program)
	{
		using Key home = Key.Open(Was, write: false);
		using Key k = Key.Open(Settings + "\\" + program, write: false);
		return Read(k, home.Is ? NoteOf(home, program) : null);
	}

	// A note of another kind than ours is still a note: we hold this program.
	private static string? NoteOf(Key home, string program) => home.Text(program, out bool there, out _) ?? (there ? "" : null);

	private static NoticeKey Read(Key k, string? note)
	{
		if (!k.Is)
		{
			return new NoticeKey(false, null, null, null, false, 0L, note);
		}
		uint? on = k.Number(Enabled, out bool odd1), banner = k.Number(Banner, out bool odd2);
		string? sound = k.Text(Sound, out bool there, out bool right);
		return new NoticeKey(true, on, banner, sound, odd1 || odd2 || (there && !right), k.Long(Added), note);
	}

	// Notifications are switched off in Windows as a whole: it keeps none, so there is nothing to show.
	internal static bool OffInWindows()
	{
		using Key all = Key.Open(All, write: false);
		if (all.Number("ToastEnabled", out _) == 0u)
		{
			return true;
		}
		if (Root != null)
		{
			return all.Number("NoToastApplicationNotification", out _) == 1u;
		}
		using Key mine = Key.Open(Policy, write: false);
		using Key machine = Key.Open(Policy, write: false, Key.Machine);
		return mine.Number("NoToastApplicationNotification", out _) == 1u || machine.Number("NoToastApplicationNotification", out _) == 1u;
	}

	internal static long Number(string name)
	{
		using Key k = Key.Open(Home, write: false);
		return k.Long(name);
	}

	// Numbers only: nothing of a notification is ever written down.
	internal static void Keep(string name, long value)
	{
		if (!Closed)
		{
			using Key k = Key.Make(Home, out _);
			k.Put(name, value);
		}
	}

	// --- off ---

	// The first write of a process takes up to 85 ms, every later one less than 2: once on a key of our own, before it counts.
	internal static void Warm()
	{
		if (Closed)
		{
			return;
		}
		using (Key k = Key.Make(Home + @"\Warm", out _))
		{
			k.Put(Banner, 0u);
			k.Put(Sound, "");
			k.Number(Banner, out _);
		}
		Key.Drop(Home + @"\Warm");
	}

	// This program is ours from now on: its banner and its sound. Whether it may be is decided by the caller (NoticesRules.Who). Without a note
	// nothing is written, and without the note still there at the end nothing stays written: then somebody has given everything back in the
	// meantime, and a launcher that was frozen in the middle of this has just woken up.
	internal static bool Take(string program) => Take(program, out _);

	// Made: its key is from us, so Windows has shown nothing of it yet.
	internal static bool Take(string program, out bool made)
	{
		made = false;
		if (program.Length == 0 || Stopped || Closed)
		{
			return false;
		}
		lock (Gate)
		{
			if (Stopped)
			{
				return false;
			}
			using Key home = Key.Make(Was, out _);
			if (!home.Is)
			{
				return false;
			}
			string path = Settings + "\\" + program;
			string? note = NoteOf(home, program);
			bool noted = note == null;
			if (note == null)
			{
				using Key there = Key.Open(path, write: false);
				NoticeKey was = Read(there, null);
				if (was.Odd || was.Enabled == 0u || !home.Put(program, note = was.There ? Note(was.Banner, was.Sound) : New))
				{
					return false;
				}
			}
			Step?.Invoke("noted");
			using Key k = Key.Make(path, out bool first);
			NoticeKey now = Read(k, note);
			if (!k.Is || now.Odd || now.Enabled == 0u)
			{
				if (noted)
				{
					home.Remove(program);
				}
				return false;
			}
			if (noted && note == New && !first)   // Windows was faster: what it has put there is what it gets back
			{
				if (NoteOf(home, program) == null || !home.Put(program, note = Note(now.Banner, now.Sound)))
				{
					return false;
				}
			}
			bool done = now.Banner == 0u || k.Put(Banner, 0u);
			Step?.Invoke("banner");
			done = done && (now.Sound == "" || k.Put(Sound, ""));
			Step?.Invoke("sound");
			if (!done || NoteOf(home, program) == null)
			{
				if (Return(program, note))
				{
					home.Remove(program);
				}
				else
				{
					home.Put(program, note);   // (could not be written back: the note stays, or comes back, for the next one who tries)
				}
				return false;
			}
			lock (Times)
			{
				if (noted || !Times.TryGetValue(program, out (long From, long To) t) || t.To != long.MaxValue)
				{
					Times[program] = (Clock(), long.MaxValue);
				}
			}
			made = note == New;
			return true;
		}
	}

	// --- back ---

	// What this process has given back, for BackAfter.
	private static readonly Dictionary<string, string> Gave = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	// For whoever has given everything back and then ended the launcher: one that stood still could go on for a single write in between, and was
	// gone before it saw that its note was. Then a program is silent and no note says so. So what was given back before is looked at once more.
	internal static int BackAfter()
	{
		int n = Back();
		if (Closed)
		{
			return n;
		}
		lock (Gave)
		{
			foreach ((string program, string note) in Gave)
			{
				NoticeKey now = Read(program);
				(uint? banner, string? sound) = Parse(note);
				if (now.There && !now.Ours && ((now.Banner == 0u && banner != 0u) || (now.Sound == "" && sound != "")) && Return(program, note))
				{
					n++;
				}
			}
			Gave.Clear();
		}
		return n;
	}

	// Everything as it was. Returns how many were given back.
	internal static int Back()
	{
		Interlocked.Or(ref _shut, Stopped_);
		// (held by a thread that stands still: on without it. At the worst a value is written twice.)
		bool held = Monitor.TryEnter(Gate, 1000);
		try
		{
			List<(string Program, string Note)> all;
			using (Key home = Key.Open(Was, write: false))
			{
				if (!home.Is)
				{
					return 0;
				}
				all = home.Texts();
			}
			if (all.Count == 0 || Closed)
			{
				return 0;
			}
			using Key notes = Key.Open(Was, write: true);
			int n = 0;
			foreach ((string program, string note) in all)
			{
				if (Return(program, note))
				{
					notes.Remove(program);
					n++;
					lock (Gave)
					{
						Gave[program] = note;
					}
				}
				Step?.Invoke("back");
			}
			Keep("Back", Clock());
			return n;
		}
		catch (Exception)
		{
			return 0;
		}
		finally
		{
			if (held)
			{
				Monitor.Exit(Gate);
			}
		}
	}

	// The shell leaves this PC: nothing of ours stays in the registry, unless a note could not be given back.
	internal static void Forget()
	{
		if (Closed)
		{
			return;
		}
		using (Key home = Key.Open(Was, write: false))
		{
			if (home.Is && home.Texts().Count > 0)
			{
				return;
			}
		}
		Key.Drop(Was);
		Key.Drop(Home + @"\Warm");
		Key.Drop(Home);
	}

	// This one is Windows' again.
	internal static bool Back(string program)
	{
		if (Closed)
		{
			return false;
		}
		lock (Gate)
		{
			using Key home = Key.Open(Was, write: true);
			if (!home.Is || NoteOf(home, program) is not string note || !Return(program, note))
			{
				return false;
			}
			home.Remove(program);
			return true;
		}
	}

	// What the user has changed himself since we took it stays as he made it.
	private static bool Return(string program, string note)
	{
		lock (Times)
		{
			if (Times.TryGetValue(program, out (long From, long To) t) && t.To == long.MaxValue)
			{
				Times[program] = (t.From, Clock());
			}
		}
		string path = Settings + "\\" + program;
		bool alone = false;
		using (Key k = Key.Open(path, write: true))
		{
			if (!k.Is)
			{
				return k.Missing;   // the program is gone with its key: only the note is left. (Refused: the note stays for the next one who tries.)
			}
			(uint? banner, string? sound) = Parse(note);
			NoticeKey now = Read(k, note);
			alone = note == New && !now.Odd && now.Banner is null or 0u && string.IsNullOrEmpty(now.Sound) && k.OnlyOurs;
			if (now.Banner == 0u && !alone)
			{
				// Where there was nothing: 1. Nothing at all should mean the same, but not every Windows has been seen to agree; 1 is what
				// Windows' own page writes.
				if (!k.Put(Banner, banner ?? 1u))
				{
					return false;
				}
			}
			if (now.Sound == "" && !alone)
			{
				if (sound != null ? sound.Length > 0 && !k.Put(Sound, sound) : !k.Remove(Sound))
				{
					return false;
				}
			}
		}
		if (!alone)
		{
			return true;
		}
		if (!Key.Drop(path))   // we had made this key, and nothing came into it: Windows makes it anew when it needs it
		{
			using Key k = Key.Open(path, write: true);
			return k.Missing || (k.Put(Banner, 1u) && k.Remove(Sound));
		}
		// (some names have backslashes in them: what was made above this key for it goes too, if it is empty)
		for (int cut = program.LastIndexOf('\\'); cut > 0; cut = program.LastIndexOf('\\', cut - 1))
		{
			path = Settings + "\\" + program[..cut];
			using (Key above = Key.Open(path, write: false))
			{
				if (!above.Is || above.HasKeys || above.HasValues)
				{
					break;
				}
			}
			if (!Key.Drop(path))
			{
				break;
			}
		}
		return true;
	}

	// --- what the user changes in Windows while we hold a program ---

	internal enum Follow { Same, Again, Released }

	private static readonly Dictionary<string, List<long>> Again = new Dictionary<string, List<long>>(StringComparer.OrdinalIgnoreCase);

	// Switched off in Windows: it is his again. The banner switched on: that is what it goes back to some day, and it is taken again; the third
	// time within an hour it stays as he wants it. Another sound: it goes back to that one.
	internal static Follow Check(string program)
	{
		if (Stopped || Closed)
		{
			return Follow.Same;
		}
		lock (Gate)
		{
			using Key home = Key.Open(Was, write: true);
			if (!home.Is || NoteOf(home, program) is not string note)
			{
				return Follow.Same;
			}
			NoticeKey now;
			using (Key k = Key.Open(Settings + "\\" + program, write: false))
			{
				now = Read(k, note);
			}
			bool banner = now.There && now.Banner != 0u, sound = now.There && now.Sound != "";
			if (now.There && !now.Odd && now.Enabled != 0u && !banner && !sound)
			{
				return Follow.Same;
			}
			if (banner && !now.Odd && now.Enabled != 0u)
			{
				long hour = Clock() - TimeSpan.TicksPerHour;
				List<long> times = Again.TryGetValue(program, out List<long>? had) ? had : Again[program] = new List<long>();
				times.RemoveAll(t => t < hour);
				times.Add(Clock());
				if (times.Count < 3)
				{
					(_, string? old) = Parse(note);
					home.Put(program, Note(now.Banner, sound ? now.Sound : old));
					return Take(program) ? Follow.Again : Follow.Released;
				}
			}
			else if (sound && !now.Odd && now.Enabled != 0u)
			{
				(uint? old, _) = Parse(note);
				home.Put(program, Note(old, now.Sound));
				return Take(program) ? Follow.Again : Follow.Released;
			}
			if (Return(program, note))
			{
				home.Remove(program);
			}
			return Follow.Released;
		}
	}

	// --- the note: "<number or ->|<- or =sound>" ---

	// ... or this one: there was no key, we have made it.
	internal const string New = "new|-";

	internal static string Note(uint? banner, string? sound) => (banner?.ToString(CultureInfo.InvariantCulture) ?? "-") + "|" + (sound == null ? "-" : "=" + sound);

	// One that cannot be read counts as "there was nothing": then the banner comes back in any case.
	internal static (uint? Banner, string? Sound) Parse(string? note)
	{
		int bar = note?.IndexOf('|') ?? -1;
		string rest = bar < 1 ? "" : note![(bar + 1)..];
		if (rest != "-" && !rest.StartsWith('='))
		{
			return (null, null);
		}
		string first = note![..bar];
		if (first == "-")
		{
			return (null, rest == "-" ? null : rest[1..]);
		}
		return uint.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out uint n) ? (n, rest == "-" ? null : rest[1..]) : (null, null);
	}

	// --- one key of the registry ---

	private readonly struct Key : IDisposable
	{
		internal const nint User = unchecked((nint)(int)0x80000001), Machine = unchecked((nint)(int)0x80000002);

		private const int Reads = 0x20019, Writes = 0x20006, NotFound = 2, NoPath = 3, Text_ = 1, Number_ = 4, Long_ = 11;

		private readonly nint _key;

		private readonly int _error;

		private Key(nint key, int error) => (_key, _error) = (key, error);

		internal bool Is => _key != 0;

		internal bool Missing => _error is NotFound or NoPath;

		internal static Key Open(string path, bool write, nint hive = User)
		{
			nint k;
			fixed (char* p = path)
			{
				int error = RegOpenKeyExW(hive, p, 0, write ? Reads | Writes : Reads, &k);
				return new Key(error == 0 ? k : 0, error);
			}
		}

		// Made: it was not there before, by Windows' own word for it.
		internal static Key Make(string path, out bool made)
		{
			nint k;
			int what = 0;
			fixed (char* p = path)
			{
				int error = RegCreateKeyExW(User, p, 0, null, 0, Reads | Writes, 0, &k, &what);
				made = error == 0 && what == 1;
				return new Key(error == 0 ? k : 0, error);
			}
		}

		// Only a key without others below it goes.
		internal static bool Drop(string path)
		{
			fixed (char* p = path)
			{
				return RegDeleteKeyExW(User, p, 0, 0) is 0 or NotFound;
			}
		}

		public void Dispose()
		{
			if (_key != 0)
			{
				RegCloseKey(_key);
			}
		}

		internal List<(string Name, long At)> Keys()
		{
			List<(string, long)> all = new List<(string, long)>();
			char* name = stackalloc char[256];
			for (int i = 0; ; i++)
			{
				int length = 256;
				long at;
				if (RegEnumKeyExW(_key, i, name, &length, 0, 0, 0, &at) != 0)
				{
					return all;
				}
				all.Add((new string(name, 0, length), at));
			}
		}

		internal bool HasKeys
		{
			get
			{
				char* name = stackalloc char[256];
				int length = 256;
				return RegEnumKeyExW(_key, 0, name, &length, 0, 0, 0, null) != 259;
			}
		}

		internal bool HasValues
		{
			get
			{
				int length = 4;
				char* name = stackalloc char[4];
				return RegEnumValueW(_key, 0, name, &length, 0, null, null, null) != 259;   // (no more; a longer name is an error too, and a value)
			}
		}

		// Nothing in it but the two values that we write.
		internal bool OnlyOurs
		{
			get
			{
				char* name = stackalloc char[64];
				for (int i = 0; ; i++)
				{
					int length = 64, error = RegEnumValueW(_key, i, name, &length, 0, null, null, null);
					if (error != 0)
					{
						return error == 259 && !HasKeys;
					}
					string n = new string(name, 0, length);
					if (!n.Equals(Banner, StringComparison.OrdinalIgnoreCase) && !n.Equals(Sound, StringComparison.OrdinalIgnoreCase))
					{
						return false;
					}
				}
			}
		}

		// All values with their text. One of another kind has the text "": a note that cannot be read.
		internal List<(string Name, string Text)> Texts()
		{
			List<(string, string)> all = new List<(string, string)>();
			char[] name = new char[16384];
			for (int i = 0; ; i++)
			{
				int length = name.Length;
				string found;
				fixed (char* p = name)
				{
					int error = RegEnumValueW(_key, i, p, &length, 0, null, null, null);
					if (error != 0)
					{
						return all;
					}
					found = new string(p, 0, length);
				}
				all.Add((found, Text(found, out _, out _) ?? ""));
			}
		}

		private byte[]? Value(string name, out int kind)
		{
			kind = 0;
			if (_key == 0)
			{
				return null;
			}
			fixed (char* n = name)
			{
				for (int size = 128, tries = 0; tries < 4; tries++)
				{
					byte[] data = new byte[size];
					int k, got = size;
					fixed (byte* d = data)
					{
						int error = RegQueryValueExW(_key, n, 0, &k, d, &got);
						if (error == 0)
						{
							kind = k;
							Array.Resize(ref data, got);
							return data;
						}
						if (error != 234)   // ERROR_MORE_DATA
						{
							return null;
						}
					}
					size = got + 2;
				}
			}
			return null;
		}

		// Null: nothing there, or (there, not right) something that is no text.
		internal string? Text(string name, out bool there, out bool right)
		{
			byte[]? d = Value(name, out int kind);
			there = d != null;
			right = kind == Text_;
			return d == null || !right ? null : MemoryMarshal.Cast<byte, char>(d.AsSpan(0, d.Length & ~1)).ToString().TrimEnd('\0');
		}

		internal uint? Number(string name, out bool odd)
		{
			byte[]? d = Value(name, out int kind);
			odd = d != null && (kind != Number_ || d.Length != 4);
			return d == null || odd ? null : BitConverter.ToUInt32(d, 0);
		}

		internal long Long(string name) => Value(name, out int kind) is byte[] { Length: 8 } d && kind == Long_ ? BitConverter.ToInt64(d, 0) : 0L;

		internal bool Put(string name, string text)
		{
			fixed (char* t = text + "\0")
			{
				return Put(name, Text_, (byte*)t, 2 * (text.Length + 1));
			}
		}

		internal bool Put(string name, uint number) => Put(name, Number_, (byte*)&number, 4);

		internal bool Put(string name, long number) => Put(name, Long_, (byte*)&number, 8);

		private bool Put(string name, int kind, byte* data, int size)
		{
			if (_key == 0)
			{
				return false;
			}
			fixed (char* n = name)
			{
				return RegSetValueExW(_key, n, 0, kind, data, size) == 0;
			}
		}

		internal bool Remove(string name)
		{
			if (_key == 0)
			{
				return false;
			}
			fixed (char* n = name)
			{
				return RegDeleteValueW(_key, n) is 0 or NotFound;
			}
		}
	}

	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern int RegOpenKeyExW(nint key, char* path, int options, int rights, nint* made);
	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern int RegCreateKeyExW(nint key, char* path, int reserved, char* kind, int options, int rights, nint security, nint* made, int* what);
	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern int RegCloseKey(nint key);
	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern int RegEnumKeyExW(nint key, int index, char* name, int* length, nint reserved, nint kind, nint kindLength, long* when);
	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern int RegEnumValueW(nint key, int index, char* name, int* length, nint reserved, int* kind, byte* data, int* size);
	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern int RegQueryValueExW(nint key, char* name, nint reserved, int* kind, byte* data, int* size);
	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern int RegSetValueExW(nint key, char* name, int reserved, int kind, byte* data, int size);
	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern int RegDeleteValueW(nint key, char* name);
	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern int RegDeleteKeyExW(nint key, char* path, int view, int reserved);
}
