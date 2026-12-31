#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Win81Layer;

// Programs the user has minimized take less until they come back: half a minute after the last window of a program went down,
// its helper processes get Windows' efficiency mode and a lower priority, and all of it memory that Windows takes first. The
// moment a window comes back everything is as it was. A program that plays or records sound, that is hard at work (an export, a
// build) or that is on one of the lists is left alone. What each process had is written down first, in the same book as
// Slipstream's (SlipstreamEase), so a launcher that ends without a word puts it right at its next start.
//
// Windows tells of a minimized window; nothing here looks around by itself while no program is minimized.
internal static class MinimizedRest
{
	// Sooner where it matters more: on battery and on a small PC.
	private static long AfterMs => Lite.On ? 10000L : 30000L;

	internal const long SampleMs = 10000L, AgainMs = 300000L, SoundMs = 60000L;

	// More than this share of one processor thread is work somebody waits for.
	internal const double WorkShare = 0.10;

	// Besides SlipstreamEase.Keep, by the start of the name: programs whose work goes on out of sight, and calls.
	private static readonly string[] Leave =
	{
		"windowsterminal", "openconsole", "conhost", "cmd", "powershell", "pwsh", "wsl", "mintty", "putty", "alacritty", "wezterm", "claude", "codex", "code", "devenv", "rider", "idea", "pycharm", "docker", "ollama", "lmstudio", "lm studio", "python", "java",
		"vmware", "vmplayer", "vmconnect", "vmwp", "virtualbox", "vboxheadless", "qemu", "mstsc", "msrdc", "anydesk", "teamviewer", "rustdesk", "zoom", "teams", "ms-teams", "skype", "webex", "signal", "whatsapp", "telegram", "viber",
		"resolve", "adobe premiere", "afterfx", "adobe media", "photoshop", "lightroom", "handbrake", "blender", "cinema", "capcut", "descript", "vegas", "audacity", "reaper", "ableton", "fl64", "cubase", "topaz",
		"qbittorrent", "utorrent", "transmission", "filezilla", "winscp", "7z", "winrar", "rufus", "macrium", "reflect", "acronis", "veeam", "setup", "install", "unins"
	};

	internal static bool Kept(string stem) => SlipstreamEase.Kept(stem) || Leave.Any(k => stem.StartsWith(k, StringComparison.OrdinalIgnoreCase));

	internal enum Next { Forget, Measure, Later, Rest }

	// What to do about a program whose turn has come. share: of one processor thread, below zero when not measured yet.
	internal static Next Decide(bool runs, bool minimized, bool loud, double share)
	{
		if (!runs || !minimized)
		{
			return Next.Forget;
		}
		if (loud)
		{
			return Next.Later;
		}
		return share < 0.0 ? Next.Measure : share >= WorkShare ? Next.Later : Next.Rest;
	}

	private sealed class Turn
	{
		internal long Due, MeasuredAt, Cpu;
	}

	private static readonly object Sync = new object();

	private static readonly Dictionary<string, Turn> Waiting = new Dictionary<string, Turn>(StringComparer.OrdinalIgnoreCase);

	private static readonly HashSet<string> Resting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private static nint _down, _front;

	private static readonly EventProc Proc = OnEvent;

	private static long _seedAt, _soundAt;

	private static int _told;

	private static volatile bool _any;   // something waits or rests: the clock has a look

	internal static bool On => SettingsStore.FastSnapshot.RestMinimized && !SettingsStore.ReadOnlyDiagnostics;

	internal static string[] Now
	{
		get { lock (Sync) { return Resting.Select(p => Path.GetFileNameWithoutExtension(p)).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToArray(); } }
	}

	// On the UI thread: the launcher has started, or the setting changed.
	internal static void Apply()
	{
		if (On == (_down != 0))
		{
			return;
		}
		if (_down == 0)
		{
			_down = SetWinEventHook(0x16u, 0x17u, 0, Proc, 0u, 0u, 2u);   // a window goes down, a window comes back
			_seedAt = Environment.TickCount64 + 60000L;   // what is minimized already
			_any = true;
			return;
		}
		UnhookWinEvent(_down);
		_down = 0;
		HookFront(false);
		lock (Sync)
		{
			Waiting.Clear();
			Resting.Clear();
			_any = false;
		}
		SlipstreamEase.Later(static () => SlipstreamEase.Wake(null));
	}

	// A game starts: everything is put back first, so that the game's own book starts from the truth. Their turn comes again after it.
	internal static void Pause()
	{
		lock (Sync)
		{
			if (Resting.Count == 0)
			{
				return;
			}
			long due = Environment.TickCount64 + AfterMs;
			foreach (string p in Resting)
			{
				Waiting[p] = new Turn { Due = due };
			}
			Resting.Clear();
		}
		HookFront(false);
		SlipstreamEase.Later(static () => SlipstreamEase.Wake(null));
	}

	// Once per tick of the shell clock.
	internal static void Tick(long now)
	{
		if (!_any || Slipstream.Playing)
		{
			return;
		}
		if (_seedAt != 0L && now >= _seedAt)
		{
			_seedAt = 0L;
			Seed(now);
		}
		List<string>? turn = null;
		bool rest;
		lock (Sync)
		{
			foreach ((string path, Turn t) in Waiting)
			{
				if (now >= t.Due)
				{
					t.Due = long.MaxValue;   // being looked at
					(turn ??= new List<string>()).Add(path);
				}
			}
			rest = Resting.Count > 0;
			_any = rest || Waiting.Count > 0 || _seedAt != 0L;
		}
		HookFront(rest);
		if (turn != null)
		{
			SlipstreamEase.Later(delegate { Look(turn); });
		}
		if (rest && now - _soundAt >= SoundMs)
		{
			_soundAt = now;
			SlipstreamEase.Later(Sounds);
		}
	}

	private static void HookFront(bool on)
	{
		if (on == (_front != 0))
		{
			return;
		}
		if (on)
		{
			_front = SetWinEventHook(3u, 3u, 0, Proc, 0u, 0u, 2u);
			return;
		}
		UnhookWinEvent(_front);
		_front = 0;
	}

	private static void OnEvent(nint hook, uint what, nint window, int item, int child, uint thread, uint time)
	{
		if (item != 0 || window == 0)
		{
			return;
		}
		try
		{
			if (what == 0x16u)
			{
				WentDown(window, Environment.TickCount64 + AfterMs);
			}
			else
			{
				CameBack(window);
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Minimized programs: " + ex.Message);
		}
	}

	private static void WentDown(nint window, long due)
	{
		string path = Slipstream.ProgramOf(window);
		if (!Fits(path))
		{
			return;
		}
		lock (Sync)
		{
			if (!Resting.Contains(path))
			{
				Waiting[path] = new Turn { Due = due };
				_any = true;
			}
		}
	}

	private static readonly string WindowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";

	internal static bool Fits(string path) => path.Length > 0 && !path.StartsWith(WindowsDir, StringComparison.OrdinalIgnoreCase) && !Kept(ProcessPaths.Stem(path));

	private static void CameBack(nint window)
	{
		lock (Sync)
		{
			if (Resting.Count == 0 && Waiting.Count == 0)
			{
				return;
			}
		}
		string path = Slipstream.ProgramOf(window);
		bool rested;
		lock (Sync)
		{
			Waiting.Remove(path);
			rested = Resting.Remove(path);
		}
		if (rested)
		{
			SlipstreamEase.Later(delegate { SlipstreamEase.Wake(path); });
		}
	}

	private static void Seed(long now)
	{
		HashSet<string> had = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		EnumWindows(delegate(nint w, nint _)
		{
			if (IsIconic(w) && IsWindowVisible(w) && GetWindow(w, 4u) == 0 && had.Add(Slipstream.ProgramOf(w)))
			{
				WentDown(w, now);
			}
			return true;
		}, 0);
	}

	// ---- off the UI thread, one piece at a time (SlipstreamEase.Later)

	private static void Look(List<string> paths)
	{
		if (!On || Slipstream.Playing || !SlipstreamEase.Table.Refresh())
		{
			lock (Sync)
			{
				foreach (string path in paths.Where(Waiting.ContainsKey))
				{
					Waiting[path].Due = Environment.TickCount64 + AfterMs;
				}
			}
			return;
		}
		HashSet<string> loud = AudioSessions.LoudPrograms();
		uint session = SlipstreamEase.Session;
		foreach (string path in paths)
		{
			List<ProcessRow> rows = SlipstreamEase.Table.Rows.Where(r => r.Session == session && !r.Suspended && string.Equals(ProcessPaths.Of(r.Pid, r.Started), path, StringComparison.OrdinalIgnoreCase)).ToList();
			long now = Environment.TickCount64, cpu = rows.Sum(r => r.CpuTime);
			bool away = rows.Count > 0 && OutOfSight(rows.Select(r => r.Pid).ToHashSet());
			bool rest = false;
			lock (Sync)
			{
				if (!Waiting.TryGetValue(path, out Turn? t))
				{
					continue;   // it came back in the meantime
				}
				double share = t.MeasuredAt == 0L ? -1.0 : Math.Max(0L, cpu - t.Cpu) / 10000.0 / Math.Max(1L, now - t.MeasuredAt);
				switch (Decide(rows.Count > 0, away, loud.Contains(path), share))
				{
					case Next.Forget:
						Waiting.Remove(path);
						break;
					case Next.Measure:
						t.MeasuredAt = now;
						t.Cpu = cpu;
						t.Due = now + SampleMs;
						break;
					case Next.Later:
						t.MeasuredAt = 0L;
						t.Due = now + AgainMs;
						break;
					default:
						Waiting.Remove(path);
						Resting.Add(path);
						_soundAt = now;
						rest = true;
						break;
				}
			}
			if (rest)
			{
				int n = SlipstreamEase.Hold(rows);   // a window that comes back from now on waits its turn behind this
				if (_told++ < 60)
				{
					Logger.Log($"Minimized programs: {Path.GetFileName(path)} rests ({n} processes, {rows.Sum(r => r.Private) / 1048576} MB)");
				}
			}
		}
	}

	// One of them began to play or record: it runs as usual, and is looked at again later.
	private static void Sounds()
	{
		HashSet<string> loud = AudioSessions.LoudPrograms();
		List<string> wake = new List<string>();
		lock (Sync)
		{
			foreach (string path in Resting.Where(loud.Contains).ToList())
			{
				Resting.Remove(path);
				Waiting[path] = new Turn { Due = Environment.TickCount64 + AgainMs };
				wake.Add(path);
			}
		}
		foreach (string path in wake)
		{
			SlipstreamEase.Wake(path);
		}
	}

	// At least one window, and none of them where it can be seen (a small player in a corner is a window too).
	internal static bool OutOfSight(HashSet<uint> pids)
	{
		int down = 0;
		bool seen = false;
		EnumWindows(delegate(nint w, nint _)
		{
			GetWindowThreadProcessId(w, out uint pid);
			if (!pids.Contains(pid) || !IsWindowVisible(w))
			{
				return true;
			}
			if (IsIconic(w))
			{
				down++;
				return true;
			}
			seen = GetWindowRect(w, out Edges r) && r.Right - r.Left >= 40 && r.Bottom - r.Top >= 40 && !(DwmGetWindowAttribute(w, 14u, out int cloaked, 4u) == 0 && cloaked != 0);
			return !seen;
		}, 0);
		return !seen && down > 0;
	}

	private struct Edges
	{
		public int Left, Top, Right, Bottom;
	}

	private delegate void EventProc(nint hook, uint what, nint window, int item, int child, uint thread, uint time);

	private delegate bool WindowProc(nint w, nint more);

	[DllImport("user32.dll")] private static extern nint SetWinEventHook(uint min, uint max, nint mod, EventProc cb, uint pid, uint thread, uint flags);

	[DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint h);

	[DllImport("user32.dll")] private static extern bool EnumWindows(WindowProc cb, nint more);

	[DllImport("user32.dll")] private static extern bool IsIconic(nint w);

	[DllImport("user32.dll")] private static extern bool IsWindowVisible(nint w);

	[DllImport("user32.dll")] private static extern nint GetWindow(nint w, uint which);

	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint w, out uint pid);

	[DllImport("user32.dll")] private static extern bool GetWindowRect(nint w, out Edges r);

	[DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint w, uint what, out int value, uint size);
}
