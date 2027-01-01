#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;

namespace Win81Layer;

// The other programs while a game is in front: what each had is written down first (slipstream.json), then it gets Windows'
// efficiency mode, a lower priority and memory that Windows takes first. All of it is put back when the game ends, or by the
// next start of the launcher when this one ended without a word. Work runs off the UI thread, one piece at a time.
internal static class SlipstreamEase
{
	// Never touched, by the start of the program's name: anti-cheat, voice, recording and streaming, sound, mice, keyboards
	// and pads, graphics drivers and meters, VR, game launchers, connections, security.
	private static readonly string[] Keep =
	{
		"easyanticheat", "eac", "beservice", "bedaisy", "vgc", "vgtray", "faceit", "punkbuster", "pnkbstr", "ricochet", "gameguard", "xigncode", "esportal", "anticheat",
		"discord", "teamspeak", "ts3client", "mumble", "ventrilo", "guilded", "steelseries", "sonar", "voicemod", "soundpad", "krisp", "voicemeeter", "vban", "wavelink", "elgato", "streamdeck", "nahimic", "dolby", "dts", "realtek", "rtk", "rav", "audio", "equalizer", "peace", "loopback", "vbaudio",
		"obs", "streamlabs", "xsplit", "medal", "outplayed", "overwolf", "shadowplay", "bandicam", "fraps", "action", "ffmpeg",
		"nv", "nvidia", "radeon", "amdrs", "amdow", "cncmd", "rtss", "encoderserver", "msiafterburner", "hwinfo", "capframex", "presentmon", "fpsmonitor", "igcc", "intelgraphics", "gpuz",
		"steam", "gameoverlay", "epicgames", "epicwebhelper", "riotclient", "battle.net", "agent", "eadesktop", "eabackground", "galaxyclient", "upc", "uplay", "ubisoft", "rockstar", "gamebar", "gamingservices", "xbox", "playnite",
		"lghub", "logi", "lcore", "razer", "rz", "synapse", "corsair", "icue", "cue", "hyperx", "ngenuity", "wooting", "roccat", "glorious", "pulsar", "armoury", "asus", "msicenter", "dragoncenter", "vantage", "lenovo", "ds4windows", "dualsense", "rewasd", "xpadder", "joytokey", "autohotkey", "interception", "x360ce", "vigem", "tobii", "trackir", "opentrack", "simhub",
		"vrserver", "vrmonitor", "vrcompositor", "oculus", "ovr", "virtualdesktop", "alvr", "sunshine", "parsec", "moonlight", "losslessscaling",
		"exitlag", "gearup", "noping", "mudfish", "wtfast", "wireguard", "openvpn", "nordvpn", "protonvpn", "expressvpn", "tailscale", "zerotier", "cloudflare",
		"win81", "hone"
	};

	// Security programs. They also note down everyone who asks to look into them, so nothing here ever asks.
	private static readonly string[] Guards = { "ccsvc", "sepm", "sepwsc", "smc", "msmp", "mpdefender", "securityhealth", "avp", "avg", "avast", "mbam", "ekrn", "bdservice", "sophos" };

	internal static bool Kept(string stem) => Keep.Any(k => stem.StartsWith(k, StringComparison.OrdinalIgnoreCase)) || Guard(stem);

	internal static bool Guard(string stem) => Guards.Any(k => stem.StartsWith(k, StringComparison.OrdinalIgnoreCase));

	// Which of the running programs step back for this game. path: where a program lies (null: Windows does not say, so it is
	// left alone). loud: programs that play or record sound now.
	internal static List<ProcessRow> Choose(List<ProcessRow> all, Func<ProcessRow, string?> path, uint game, string gamePath, uint self, uint session, ICollection<string> loud)
	{
		Dictionary<uint, ProcessRow> by = new Dictionary<uint, ProcessRow>();
		foreach (ProcessRow r in all)
		{
			by[r.Pid] = r;
		}
		HashSet<uint> family = new HashSet<uint> { game, self };
		// what started the game (its store), up to the desktop
		for (uint p = game; by.TryGetValue(p, out ProcessRow me) && by.TryGetValue(me.Parent, out ProcessRow up) && up.Started <= me.Started && family.Count < 24 && !Shell(up.Name); p = me.Parent)
		{
			family.Add(me.Parent);
		}
		// and all that they started
		for (bool more = true; more;)
		{
			more = false;
			foreach (ProcessRow r in all)
			{
				if (r.Pid != self && !family.Contains(r.Pid) && family.Contains(r.Parent) && r.Parent != self && by[r.Parent].Started <= r.Started)
				{
					more |= family.Add(r.Pid);
				}
			}
		}
		string home = HomeOf(gamePath);
		string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
		List<ProcessRow> list = new List<ProcessRow>();
		foreach (ProcessRow r in all)
		{
			if (r.Pid <= 4u || r.Session != session || r.Session == 0u || r.Suspended || family.Contains(r.Pid) || Kept(ProcessPaths.Stem(r.Name)))
			{
				continue;
			}
			string? at = path(r);
			if (at == null || at.StartsWith(windows, StringComparison.OrdinalIgnoreCase) || (home.Length > 0 && at.StartsWith(home, StringComparison.OrdinalIgnoreCase)) || loud.Contains(at))
			{
				continue;
			}
			list.Add(r);
		}
		return list;
	}

	private static bool Shell(string name) => name.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) || ProgramFile.Is(name) || name.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase);

	// The folder of the whole game: the one below the store's folder, or the program's own.
	internal static string HomeOf(string path)
	{
		int at = path.IndexOf(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase);
		if (at >= 0)
		{
			int end = path.IndexOf('\\', at + 18);
			return end > 0 ? path.Substring(0, end + 1) : "";
		}
		string? dir = null;
		try { dir = Path.GetDirectoryName(path); } catch { }
		return string.IsNullOrEmpty(dir) || dir!.Length < 4 ? "" : dir + "\\";
	}

	// ---- what each program had

	internal sealed class Was
	{
		public uint Pid { get; set; }
		public long Started { get; set; }
		public uint Priority { get; set; }
		public uint Control { get; set; }
		public uint State { get; set; }
		public uint Memory { get; set; }
		public bool Lowered { get; set; }   // the priority was changed too
		public bool Quick { get; set; }     // it has windows, or could listen to the mouse: only its memory was changed
		public string Path { get; set; } = "";
	}

	private sealed class Book
	{
		public List<Was> Eased { get; set; } = new List<Was>();
		public List<Was> Rested { get; set; } = new List<Was>();
		public List<string> Closed { get; set; } = new List<string>();
		public uint Game { get; set; }
		public long GameStarted { get; set; }
	}

	private static readonly object Gate = new object();

	private static Book _book = new Book();

	internal static readonly ProcessTable Table = new ProcessTable();   // inside Later only

	internal static readonly uint Session = ReadSession();

	private static uint ReadSession()
	{
		using Process me = Process.GetCurrentProcess();
		return (uint)me.SessionId;
	}

	private static string FilePath => QaFile ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "slipstream.json");

	internal static string? QaFile;

	internal static int Count
	{
		get { lock (Gate) { return _book.Eased.Count; } }
	}

	// For the settings page: what the last game got.
	internal static (int Programs, long Memory) Last { get; private set; }

	private static void Write()
	{
		try
		{
			if (_book.Eased.Count == 0 && _book.Rested.Count == 0 && _book.Closed.Count == 0)
			{
				File.Delete(FilePath);
				return;
			}
			string tmp = FilePath + ".tmp";
			File.WriteAllText(tmp, JsonSerializer.Serialize(_book));
			File.Move(tmp, FilePath, overwrite: true);
		}
		catch (Exception ex)
		{
			Logger.Log(Slipstream.Name + ": " + ex.Message);
		}
	}

	private static int _queued;

	private static bool _over;

	internal static void Later(Action work)
	{
		Interlocked.Increment(ref _queued);
		ThreadPool.UnsafeQueueUserWorkItem(delegate
		{
			try
			{
				lock (Gate)
				{
					RecoverOnce();
					work();
				}
			}
			catch (Exception ex)
			{
				Logger.Log(Slipstream.Name + ": " + ex.Message);
			}
			finally
			{
				Interlocked.Decrement(ref _queued);
			}
		}, null);
	}

	internal static void Ease(uint game, string gamePath, bool first)
	{
		AppSettings s = SettingsStore.FastSnapshot;
		bool ease = s.SlipEase;
		string[] close = first ? Slipstream.ListOf(s.SlipClose) : Array.Empty<string>();
		if (!ease && close.Length == 0)
		{
			return;
		}
		if (first)
		{
			_over = false;
		}
		Later(delegate
		{
			if (_over || !Table.Refresh())
			{
				return;
			}
			uint self = (uint)Environment.ProcessId;
			uint session = Session;
			if (first && close.Length > 0)
			{
				Close(close, game, session);
			}
			if (!ease)
			{
				return;
			}
			List<ProcessRow> list = Choose(Table.Rows, r => ProcessPaths.Of(r.Pid, r.Started), game, gamePath, self, session, AudioSessions.LoudPrograms());
			Apply(list);
			if (first)
			{
				Last = (_book.Eased.Count, list.Sum(r => r.Private));
				Logger.Log($"{Slipstream.Name}: {_book.Eased.Count} background processes step back ({list.Sum(r => r.Private) / 1048576} MB in use)");
			}
		});
	}

	// Writes down and changes the ones not yet eased.
	internal static void Apply(List<ProcessRow> list) => Take(list, _book.Eased);

	// The same for programs the user has minimized (MinimizedRest), in a list of their own. How many processes it was.
	internal static int Hold(List<ProcessRow> list) => Take(list, _book.Rested);

	private static int Take(List<ProcessRow> list, List<Was> into)
	{
		HashSet<(uint, long)> had = _book.Eased.Concat(_book.Rested).Select(w => (w.Pid, w.Started)).ToHashSet();
		List<(Was Was, nint Handle)> fresh = new List<(Was, nint)>();
		foreach (ProcessRow r in list)
		{
			if (had.Contains((r.Pid, r.Started)))
			{
				continue;
			}
			nint h = OpenProcess(0x1600u, false, r.Pid);   // set and ask information, nothing more
			if (h == 0)
			{
				continue;
			}
			// A program that listens to the mouse or the keyboard is asked by Windows before the game gets the report, so one
			// that is held back holds the mouse back. Who listens has an object of the window system; the many helpers of today's
			// programs, which do the work, have none.
			bool quick = GetGuiResources(h, 1u) > 0u;
			Throttling t = new Throttling { Version = 1u };
			uint memory = 5u, priority = GetPriorityClass(h);
			if (Started(h) != r.Started || priority is 0u or 0x80u or 0x100u || !GetProcessInformation(h, 4, ref t, 12u) || !GetProcessInformation(h, 0, ref memory, 4u))
			{
				CloseHandle(h);   // gone, or someone gave it a high priority on purpose
				continue;
			}
			fresh.Add((new Was { Pid = r.Pid, Started = r.Started, Priority = priority, Control = t.Control, State = t.State, Memory = memory, Quick = quick, Lowered = !quick && priority is 0x20u or 0x8000u, Path = ProcessPaths.Of(r.Pid, r.Started) ?? "" }, h));
		}
		if (fresh.Count == 0)
		{
			return 0;
		}
		into.RemoveAll(w => StartOf(w.Pid) != w.Started);
		into.AddRange(fresh.Select(f => f.Was));
		Write();   // before anything is changed
		foreach ((Was w, nint h) in fresh)
		{
			Throttling eco = new Throttling { Version = 1u, Control = w.Control | 1u, State = w.State | 1u };
			uint low = Math.Min(w.Memory, LowMemory);
			if (!w.Quick)
			{
				SetProcessInformation(h, 4, ref eco, 12u);
			}
			SetProcessInformation(h, 0, ref low, 4u);
			if (w.Lowered)
			{
				SetPriorityClass(h, 0x4000u);
			}
			CloseHandle(h);
		}
		return fresh.Count;
	}

	private const uint LowMemory = 2u;

	// Only what this changed and nobody has changed since: browsers set these for their own helpers, and may have done so already
	// for the window that is coming back.
	private static void Restore(Was w)
	{
		nint h = OpenProcess(0x1600u, false, w.Pid);
		if (h == 0)
		{
			return;
		}
		if (Started(h) == w.Started)
		{
			Throttling t = new Throttling { Version = 1u };
			if (!w.Quick && (w.State & 1u) == 0u && GetProcessInformation(h, 4, ref t, 12u) && (t.State & 1u) != 0u)
			{
				t.Control = (t.Control & ~1u) | (w.Control & 1u);
				t.State &= ~1u;
				SetProcessInformation(h, 4, ref t, 12u);
			}
			uint memory = 0u;
			if (w.Memory > LowMemory && GetProcessInformation(h, 0, ref memory, 4u) && memory == LowMemory)
			{
				memory = w.Memory;
				SetProcessInformation(h, 0, ref memory, 4u);
			}
			if (w.Lowered && GetPriorityClass(h) == 0x4000u)
			{
				SetPriorityClass(h, w.Priority);
			}
		}
		CloseHandle(h);
	}

	// A minimized program is back (null: all of them).
	internal static void Wake(string? path)
	{
		List<Was> them = _book.Rested.Where(w => path == null || string.Equals(w.Path, path, StringComparison.OrdinalIgnoreCase)).ToList();
		if (them.Count == 0)
		{
			return;
		}
		foreach (Was w in them)
		{
			Restore(w);
		}
		_book.Rested.RemoveAll(them.Contains);
		RaiseBorn(them);
		Write();
	}

	// What lowered programs started in the meantime was born with the lower priority.
	private static void RaiseBorn(List<Was> them)
	{
		Dictionary<uint, Was> lowered = them.Where(w => w.Lowered).GroupBy(w => w.Pid).ToDictionary(g => g.Key, g => g.Last());
		if (lowered.Count == 0 || !Table.Refresh())
		{
			return;
		}
		foreach (ProcessRow r in Table.Rows)
		{
			if (r.BasePriority == 6 && lowered.TryGetValue(r.Parent, out Was? from) && r.Started >= from.Started && !them.Any(w => w.Pid == r.Pid && w.Started == r.Started) && OpenProcess(0x1200u, false, r.Pid) is nint h && h != 0)
			{
				SetPriorityClass(h, 0x20u);
				CloseHandle(h);
			}
		}
	}

	// The user went to this program in the middle of a game: all of its processes run as usual.
	internal static void Free(uint pid)
	{
		if (Count == 0)
		{
			return;
		}
		Later(delegate
		{
			string? path = _book.Eased.FirstOrDefault(w => w.Pid == pid)?.Path;
			if (path == null)
			{
				return;
			}
			foreach (Was w in _book.Eased.Where(w => w.Path == path).ToList())
			{
				Restore(w);
				_book.Eased.Remove(w);
			}
			Write();
		});
	}

	internal static void PutBack()
	{
		_over = true;
		Later(PutBackNow);
	}

	private static void PutBackNow()
	{
		if (_book.Eased.Count > 0)
		{
			List<Was> eased = _book.Eased.ToList();
			foreach (Was w in eased)
			{
				Restore(w);
			}
			RaiseBorn(eased);
			_book.Eased.Clear();
			Write();
			Logger.Log($"{Slipstream.Name}: {eased.Count} background processes run as before");
		}
	}

	// ---- programs the user wants closed for a game

	private static HashSet<uint>? _qaOnly;

	// For the test: as Close, for this one process.
	internal static void QaClose(ProcessRow one)
	{
		lock (Gate)
		{
			_qaOnly = new HashSet<uint> { one.Pid };
			Table.Refresh();
			Close(new[] { ProcessPaths.Of(one.Pid, one.Started) ?? "" }, 0u, one.Session);
			_qaOnly = null;
		}
	}

	private static void Close(string[] paths, uint game, uint session)
	{
		List<(string Path, uint Pid, long Started)> found = new List<(string, uint, long)>();
		foreach (ProcessRow r in Table.Rows)
		{
			if (r.Session == session && r.Pid != game && (_qaOnly == null || _qaOnly.Contains(r.Pid)) && ProcessPaths.Of(r.Pid, r.Started) is string p && paths.Contains(p, StringComparer.OrdinalIgnoreCase))
			{
				found.Add((p, r.Pid, r.Started));
			}
		}
		if (found.Count == 0)
		{
			return;
		}
		_book.Closed = _book.Closed.Union(found.Select(f => f.Path), StringComparer.OrdinalIgnoreCase).ToList();
		_book.Game = game;
		_book.GameStarted = StartOf(game);
		Write();
		HashSet<uint> pids = found.Select(f => f.Pid).ToHashSet();
		foreach (nint w in WindowsOf(pids))
		{
			PostMessage(w, 0x0010u, 0, 0);   // as if the user had closed it
		}
		Timer? t = null;
		t = new Timer(delegate
		{
			t?.Dispose();
			Later(delegate
			{
				foreach (IGrouping<string, (string Path, uint Pid, long Started)> app in found.GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
				{
					if (WindowsOf(app.Select(a => a.Pid).ToHashSet()).Count > 0)
					{
						_book.Closed.RemoveAll(p => string.Equals(p, app.Key, StringComparison.OrdinalIgnoreCase));
						Logger.Log($"{Slipstream.Name}: {Path.GetFileName(app.Key)} still shows a window and was left open");
						continue;
					}
					foreach ((string _, uint pid, long started) in app)   // nothing open any more, only waiting beside the clock
					{
						if (OpenProcess(0x1001u, false, pid) is nint h && h != 0)
						{
							if (Started(h) == started)
							{
								TerminateProcess(h, 0u);
							}
							CloseHandle(h);
						}
					}
					Logger.Log($"{Slipstream.Name}: {Path.GetFileName(app.Key)} closed for the game");
				}
				Write();
			});
		}, null, 8000, Timeout.Infinite);
	}

	// For the Activity window: closed as its own X would. False when it has no window.
	internal static bool AskToClose(IEnumerable<uint> pids)
	{
		List<nint> windows = WindowsOf(pids.ToHashSet());
		foreach (nint w in windows)
		{
			PostMessage(w, 0x0010u, 0, 0);
		}
		return windows.Count > 0;
	}

	internal static bool End(uint pid, long started)
	{
		nint h = pid <= 4u || pid == (uint)Environment.ProcessId ? 0 : OpenProcess(0x1001u, false, pid);
		if (h == 0)
		{
			return false;
		}
		bool ended = Started(h) == started && TerminateProcess(h, 1u);
		CloseHandle(h);
		return ended;
	}

	// Windows' efficiency mode for one process, by the user's hand.
	internal static void SetCalm(uint pid, long started, bool on)
	{
		nint h = OpenProcess(0x1200u, false, pid);
		if (h == 0)
		{
			return;
		}
		if (Started(h) == started)
		{
			Throttling t = new Throttling { Version = 1u, Control = on ? 1u : 0u, State = on ? 1u : 0u };
			SetProcessInformation(h, 4, ref t, 12u);
			uint cls = GetPriorityClass(h);
			if (on ? cls is 0x20u or 0x8000u : cls == 0x4000u)
			{
				SetPriorityClass(h, on ? 0x4000u : 0x20u);
			}
		}
		CloseHandle(h);
	}

	private static List<nint> WindowsOf(HashSet<uint> pids)
	{
		List<nint> list = new List<nint>();
		EnumWindows(delegate(nint w, nint _)
		{
			GetWindowThreadProcessId(w, out uint pid);
			if (pids.Contains(pid) && IsWindowVisible(w) && GetWindow(w, 4u) == 0 && GetWindowTextLength(w) > 0)
			{
				list.Add(w);
			}
			return true;
		}, 0);
		return list;
	}

	private static long _lookedAt;

	// The clock, outside a game too: once the game itself has ended, what was closed for it is opened again.
	internal static void Watch(long now)
	{
		if (now - _lookedAt < 3000L || _book.Closed.Count == 0)
		{
			return;
		}
		_lookedAt = now;
		Later(delegate
		{
			if (_book.Closed.Count == 0 || (_book.Game != 0u && StartOf(_book.Game) == _book.GameStarted))
			{
				return;
			}
			Reopen();
		});
	}

	private static void Reopen()
	{
		List<string> back = _book.Closed;
		_book.Closed = new List<string>();
		_book.Game = 0u;
		Write();
		if (!SettingsStore.FastSnapshot.SlipReopen)
		{
			return;
		}
		Table.Refresh();
		foreach (string path in back)
		{
			if (!File.Exists(path) || Table.Rows.Any(r => string.Equals(r.Name, Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)))
			{
				continue;
			}
			try
			{
				Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) ?? "", WindowStyle = ProcessWindowStyle.Minimized })?.Dispose();
				Logger.Log($"{Slipstream.Name}: {Path.GetFileName(path)} opened again");
			}
			catch (Exception ex)
			{
				Logger.Log($"{Slipstream.Name}: {Path.GetFileName(path)} did not open again: {ex.Message}");
			}
		}
	}

	// ---- start and end of the launcher

	internal static void Recover() => Later(static delegate { });

	private static bool _recovered;

	private static void RecoverOnce()
	{
		if (_recovered)
		{
			return;
		}
		_recovered = true;
		try
		{
			if (!File.Exists(FilePath))
			{
				return;
			}
			_book = JsonSerializer.Deserialize<Book>(File.ReadAllText(FilePath)) ?? new Book();
			if (_book.GameStarted < DateTime.UtcNow.ToFileTimeUtc() - Environment.TickCount64 * 10000L)
			{
				_book.Closed.Clear();   // the PC has started since: nothing opens by itself at sign-in
			}
			PutBackNow();
			Wake(null);
			Write();
		}
		catch (Exception ex)
		{
			Logger.Log(Slipstream.Name + ": " + ex.Message);
			try { File.Delete(FilePath); } catch { }
		}
	}

	// What still waits is done now (the launcher ends).
	internal static void Finish()
	{
		_over = true;
		if (Volatile.Read(ref _queued) == 0 && _book.Eased.Count == 0 && _book.Rested.Count == 0)
		{
			return;
		}
		bool mine = false;
		try
		{
			Monitor.TryEnter(Gate, 2000, ref mine);
			if (mine)
			{
				PutBackNow();
				Wake(null);
			}
		}
		catch
		{
		}
		finally
		{
			if (mine)
			{
				Monitor.Exit(Gate);
			}
		}
	}

	internal static bool QaRecover()
	{
		lock (Gate)
		{
			_book = new Book();   // as if the launcher had ended without a word
			_recovered = false;
			RecoverOnce();
			return _book.Eased.Count == 0 && _book.Rested.Count == 0 && !File.Exists(FilePath);
		}
	}

	internal static bool QaPutBack()
	{
		lock (Gate)
		{
			PutBackNow();
			return _book.Eased.Count == 0 && _book.Rested.Count == 0 && !File.Exists(FilePath);
		}
	}

	// ---- one process

	// When it started; 0 when there is none with this id.
	internal static long StartOf(uint pid)
	{
		nint h = OpenProcess(0x1000u, false, pid);
		if (h == 0)
		{
			return 0L;
		}
		long at = GetExitCodeProcess(h, out uint code) && code != 259u ? 0L : Started(h);
		CloseHandle(h);
		return at;
	}

	private static long Started(nint h) => GetProcessTimes(h, out long at, out _, out _, out _) ? at : 0L;

	// 0x20 normal, 0x4000 below, ...; whether efficiency mode is on; the memory's rank (5 as usual).
	internal static (uint Priority, bool Eco, uint Memory) StateOf(uint pid)
	{
		nint h = OpenProcess(0x1000u, false, pid);
		if (h == 0)
		{
			return default;
		}
		Throttling t = new Throttling { Version = 1u };
		uint memory = 0u;
		GetProcessInformation(h, 4, ref t, 12u);
		GetProcessInformation(h, 0, ref memory, 4u);
		uint priority = GetPriorityClass(h);
		CloseHandle(h);
		return (priority, (t.State & 1u) != 0u, memory);
	}

	private struct Throttling
	{
		public uint Version, Control, State;
	}

	private delegate bool EnumProc(nint w, nint l);

	[DllImport("user32.dll")] private static extern uint GetGuiResources(nint process, uint what);

	[DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, uint pid);

	[DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);

	[DllImport("kernel32.dll")] private static extern bool TerminateProcess(nint h, uint code);

	[DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(nint h, out uint code);

	[DllImport("kernel32.dll")] private static extern bool GetProcessTimes(nint h, out long created, out long ended, out long kernel, out long user);

	[DllImport("kernel32.dll")] private static extern uint GetPriorityClass(nint h);

	[DllImport("kernel32.dll")] private static extern bool SetPriorityClass(nint h, uint cls);

	[DllImport("kernel32.dll")] private static extern bool GetProcessInformation(nint h, int what, ref Throttling t, uint size);

	[DllImport("kernel32.dll")] private static extern bool GetProcessInformation(nint h, int what, ref uint memory, uint size);

	[DllImport("kernel32.dll")] private static extern bool SetProcessInformation(nint h, int what, ref Throttling t, uint size);

	[DllImport("kernel32.dll")] private static extern bool SetProcessInformation(nint h, int what, ref uint memory, uint size);

	[DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, nint l);

	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint w, out uint pid);

	[DllImport("user32.dll")] private static extern bool IsWindowVisible(nint w);

	[DllImport("user32.dll")] private static extern nint GetWindow(nint w, uint which);

	[DllImport("user32.dll", EntryPoint = "GetWindowTextLengthW")] private static extern int GetWindowTextLength(nint w);

	[DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(nint w, uint msg, nint a, nint b);
}
