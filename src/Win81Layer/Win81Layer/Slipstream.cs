#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Win81Layer;

// Slipstream: while a game is in front, the launcher gets out of its way and the other programs give it room.
// - The launcher rests: no hook on the mouse (each report of a 1000 Hz mouse would go through it first), the slow clock, no
//   cards, meters or window sweeps, its own memory given back, Windows' efficiency mode for itself.
// - Other programs step back (SlipstreamEase): efficiency mode, a lower priority and memory that goes first when the game
//   needs some. Never the game, what started it, anti-cheat, voice, recording, sound, mice and keyboards, or Windows itself.
// The game is only ever looked at (its window and where its program lies); nothing is changed in it. The moment the user goes
// to another window or touches the taskbar the launcher is awake again, and all is as before when the game ends.
internal static class Slipstream
{
	internal const string Name = "Slipstream";

	// ---- what is a game

	// What can be seen of the window in front.
	internal readonly record struct Seen(string Path, string Class, bool Fills, bool KnownToWindows, bool Exclusive, bool EngineFiles);

	// Folders the game stores install into.
	private static readonly string[] GameFolders =
	{
		@"\steamapps\common\", @"\epic games\", @"\xboxgames\", @"\modifiablewindowsapps\", @"\riot games\", @"\gog galaxy\games\", @"\gog games\",
		@"\ubisoft game launcher\games\", @"\ea games\", @"\origin games\", @"\rockstar games\", @"\amazon games\library\", @"\itch\apps\",
		@"\world of warcraft\", @"\overwatch\", @"\diablo", @"\hearthstone\", @"\starcraft", @"\call of duty", @"\games\"
	};

	// Windows made by game engines.
	private static readonly HashSet<string> GameWindows = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"UnrealWindow", "UnityWndClass", "SDL_app", "GLFW30", "LWJGL", "Valve001", "RiotWindowClass", "grcWindow", "sgaWindow", "CryENGINE", "Engine", "YYGameMakerYY"
	};

	// Programs that fill the screen, or lie in a game folder, and are no games.
	private static readonly HashSet<string> NoGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "vivaldi", "arc", "librewolf", "waterfox", "iexplore", "chromium", "msedgewebview2",
		"vlc", "mpv", "mpc-hc", "mpc-hc64", "mpc-be", "mpc-be64", "potplayer", "potplayermini", "potplayermini64", "kmplayer", "kmplayer64", "wmplayer", "video.ui", "microsoft.media.player", "plex", "plexhtpc", "kodi", "stremio", "spotify", "netflix", "jellyfinmediaplayer",
		"zoom", "teams", "ms-teams", "slack", "discord", "webex", "skype", "telegram", "whatsapp", "obs64", "obs32", "streamlabs obs",
		"mstsc", "msrdc", "msrdcw", "vmware", "vmplayer", "vmware-vmx", "virtualboxvm", "vmconnect", "anydesk", "teamviewer", "rustdesk", "parsecd",
		"powerpnt", "winword", "excel", "acrobat", "acrord32", "sumatrapdf", "notion", "code", "devenv", "windowsterminal", "conhost", "notepad", "claude", "photos", "photoviewer",
		"resolve", "adobe premiere pro", "afterfx", "photoshop", "blender", "unity", "unity hub", "unrealeditor", "ue4editor", "godot", "krita", "aseprite", "fl64", "ableton live",
		"wallpaper32", "wallpaper64", "wallpaperservice32", "webwallpaper32", "ui32", "steam", "steamwebhelper", "steamerrorreporter", "gameoverlayui", "gameoverlayui64", "epicgameslauncher", "epicwebhelper", "riotclientux", "riotclientservices", "riotclientuxrender", "battle.net", "eadesktop", "ealauncher", "galaxyclient", "upc", "uplay", "ubisoftconnect", "rockstargameslauncher", "launcher", "vrmonitor", "vrserver", "steamtours", "crashreportclient", "unitycrashhandler64", "lossless scaling", "losslessscaling",
		"explorer", "searchhost", "searchapp", "startmenuexperiencehost", "shellexperiencehost", "shellhost", "lockapp", "logonui", "textinputhost", "applicationframehost", "systemsettings", "dwm", "taskmgr", "snippingtool", "screenclippinghost", "lightshot", "sharex", "win81layer", "alchemylauncher", "win81boot"
	};

	internal static bool IsGame(Seen s, ICollection<string> added, ICollection<string> not)
	{
		if (s.Path.Length == 0 || Has(not, s.Path))
		{
			return false;
		}
		if (Has(added, s.Path))
		{
			return true;
		}
		string stem = ProcessPaths.Stem(s.Path);
		if (!s.Fills || NoGames.Contains(stem) || s.Path.EndsWith(".scr", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		return s.KnownToWindows || s.Exclusive || s.EngineFiles || GameWindows.Contains(s.Class)
			|| stem.EndsWith("-shipping", StringComparison.Ordinal)
			|| GameFolders.Any(f => s.Path.Contains(f, StringComparison.OrdinalIgnoreCase));
	}

	private static bool Has(ICollection<string> list, string path) => list.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));

	internal static string[] ListOf(string? setting) => (setting ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

	internal static string WithPath(string? setting, string path, bool on)
	{
		List<string> all = ListOf(setting).Where(p => !string.Equals(p, path, StringComparison.OrdinalIgnoreCase)).ToList();
		if (on)
		{
			all.Add(path);
		}
		return string.Join("|", all);
	}

	// Files beside the program that only games bring.
	private static bool EngineFilesBeside(string path)
	{
		try
		{
			string? dir = Path.GetDirectoryName(path);
			return dir != null && (File.Exists(Path.Combine(dir, "UnityPlayer.dll")) || File.Exists(Path.Combine(dir, "steam_api64.dll")) || File.Exists(Path.Combine(dir, "steam_api.dll")) || File.Exists(Path.Combine(dir, "EOSSDK-Win64-Shipping.dll")));
		}
		catch
		{
			return false;
		}
	}

	// The programs Windows' own Game Bar holds for games.
	private static HashSet<string>? _windowsKnows;

	private static bool WindowsKnows(string path)
	{
		if (_windowsKnows == null)
		{
			HashSet<string> all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			try
			{
				using Microsoft.Win32.RegistryKey? k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children");
				foreach (string name in k?.GetSubKeyNames() ?? Array.Empty<string>())
				{
					using Microsoft.Win32.RegistryKey? c = k!.OpenSubKey(name);
					if (c?.GetValue("MatchedExeFullPath") is string p && p.Length > 0)
					{
						all.Add(p);
					}
				}
			}
			catch
			{
			}
			_windowsKnows = all;
		}
		return _windowsKnows.Contains(path);
	}

	// ---- when: the steps between seeing a game and resting, free of clocks and windows (tested with a made-up clock)

	internal const long SettleMs = 1500L;   // a game stays in front this long before anything changes

	internal const long AwayMs = 30000L;    // away from it this long, the other programs run as usual again

	internal const long TouchMs = 5000L;    // the launcher stays awake this long after it was used

	internal sealed class Course
	{
		internal bool Playing, Resting;

		private long _seen = long.MinValue, _front = long.MinValue / 2, _touched = long.MinValue / 2;

		internal void Touch(long now)
		{
			_touched = now;
			Resting = false;
		}

		// front: a game is in front now. there: the game still runs. busy: the launcher has something to do all the same (Start
		// or a panel is open, the pointer is on another screen, the game does not fill its own).
		internal void Step(long now, bool front, bool there, bool busy)
		{
			if (front)
			{
				_seen = _seen == long.MinValue ? now : _seen;
				_front = now;
				Playing |= now - _seen >= SettleMs;
			}
			else
			{
				_seen = long.MinValue;
				if (Playing && (!there || now - _front >= AwayMs))
				{
					Playing = false;
				}
			}
			Resting = Playing && front && !busy && now - _touched >= TouchMs;
		}

		internal void End()
		{
			Playing = Resting = false;
			_seen = long.MinValue;
		}
	}

	// ---- live (the bars' thread)

	private static readonly Course Now = new Course();

	internal static bool Playing => Now.Playing;

	// Read from other threads too.
	internal static bool Resting => _resting;

	private static volatile bool _resting;

	internal static string Game { get; private set; } = "";

	// The launcher goes to rest (true) or is awake again. Set by the application.
	internal static Action<bool>? Rest;

	// A game is in front (true) or not: for the Windows key.
	internal static Action<bool>? InFront;

	private static bool _inFront;

	private static System.Windows.Threading.DispatcherTimer? _pointer;

	internal static Func<bool>? SurfaceOpen;

	private static nint _window, _asked;

	private static uint _pid;

	private static long _started, _entered, _easedAt;

	private static bool _askedFills, _askedGame;

	private static string _path = "", _askedPath = "";

	// The last game seen since the launcher started, for the settings page.
	internal static string LastPath { get; private set; } = "";

	private static nint _hook;

	private static readonly EventProc Proc = OnFront;

	internal static bool On => SettingsStore.FastSnapshot.Slipstream && !SettingsStore.ReadOnlyDiagnostics;

	// The launcher has just started: what an earlier one that ended without a word left behind is put right first.
	internal static void Begin()
	{
		SlipstreamEase.Recover();
		MinimizedRest.Apply();
		if (!SettingsStore.ReadOnlyDiagnostics)
		{
			System.Threading.Tasks.Task.Run(EventSession.StopLeftOver);
		}
	}

	// Once per tick of the shell clock, and at once when another window comes to the front during a game.
	internal static void Look()
	{
		if (!On)
		{
			if (Now.Playing)
			{
				Leave("switched off");
			}
			return;
		}
		long now = Environment.TickCount64;
		nint w = GetAncestor(GetForegroundWindow(), 2u);
		uint pid = 0u;
		if (w != 0)
		{
			GetWindowThreadProcessId(w, out pid);
		}
		bool front;
		if (Now.Playing && pid != 0u && pid == _pid)
		{
			front = true;
			_window = w;
		}
		else
		{
			front = pid != 0u && pid != (uint)Environment.ProcessId && Judge(w, pid);
			if (front && Now.Playing && pid != _pid)
			{
				Leave("another game came to the front");
			}
			if (front)
			{
				_window = w;
				_pid = pid;
				_path = _askedPath;
			}
		}
		bool was = Now.Playing;
		string busy = !was || !front ? "" : !Fills(w) ? "the game does not fill the screen" : PointerElsewhere() ? "the pointer is on another screen" : SurfaceOpen?.Invoke() == true ? "a panel is open" : "";
		Now.Step(now, front, front || !was || Lives(), busy.Length > 0);
		if (Now.Playing && !was)
		{
			Enter(now);
		}
		else if (was && !Now.Playing)
		{
			Leave(Lives() ? "the user is elsewhere" : "the game has ended");
			return;
		}
		if (Now.Playing)
		{
			if (!front && w != 0 && pid != (uint)Environment.ProcessId)
			{
				SlipstreamEase.Free(pid);   // the program the user went to runs as usual at once
			}
			if (now - _easedAt >= 60000L)
			{
				_easedAt = now;
				SlipstreamEase.Ease(_pid, _path, false);   // programs that have started since
			}
		}
		SetFront(Now.Playing && front);
		SetResting(Now.Resting, busy.Length > 0 ? busy : front ? "it was used" : w == 0 ? "no window is in front" : Path.GetFileName(ProcessPaths.Ask(pid) ?? "another program") + " is in front");
		SlipstreamEase.Watch(now);
	}

	// The taskbar, a panel or the Windows key was used.
	internal static void Touched()
	{
		if (Now.Playing)
		{
			Now.Touch(Environment.TickCount64);
			if (_resting)
			{
				SetResting(false, "it was used");
				ShellClock.Current?.Kick();
			}
		}
	}

	// With the mouse unhooked nothing tells that the pointer has gone to another screen, where the taskbar and its edges are
	// to work as always: so with more than one screen its place is asked four times a second.
	private static void SetFront(bool on)
	{
		if (_inFront == on)
		{
			return;
		}
		_inFront = on;
		if (on && GetSystemMetrics(80) > 1)
		{
			if (_pointer == null)
			{
				_pointer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(250) };
				_pointer.Tick += delegate
				{
					if (PointerElsewhere() == _resting)   // it has left, or come back
					{
						Look();
						ShellClock.Current?.Kick();
					}
				};
			}
			_pointer.Start();
		}
		else
		{
			_pointer?.Stop();
		}
		try { InFront?.Invoke(on); }
		catch (Exception ex) { Logger.Log(Name + ": " + ex.Message); }
	}

	private static bool PointerElsewhere() => GetCursorPos(out Spot p) && MonitorFromPoint(p, 2u) != MonitorFromWindow(_window, 2u);

	private static bool Judge(nint w, uint pid)
	{
		bool fills = Fills(w);
		if (w == _asked && fills == _askedFills)
		{
			return _askedGame;
		}
		_asked = w;
		_askedFills = fills;
		_askedGame = false;
		AppSettings s = SettingsStore.FastSnapshot;
		string[] added = ListOf(s.SlipGames);
		if (!fills && added.Length == 0)
		{
			_asked = 0;
			return false;
		}
		string path = ProgramOf(w, out string name);
		_askedPath = path;
		_askedGame = path.Length > 0 && IsGame(new Seen(path, name, fills, fills && WindowsKnows(path), fills && Exclusive(), fills && EngineFilesBeside(path)), added, ListOf(s.SlipNotGames));
		return _askedGame;
	}

	// Empty when Windows does not say.
	internal static string ProgramOf(nint w) => ProgramOf(w, out _);

	// The program of a window; for a Store app the app, not the frame around it.
	private static string ProgramOf(nint w, out string name)
	{
		char[] cls = new char[64];
		name = new string(cls, 0, Math.Max(0, GetClassName(w, cls, cls.Length)));
		GetWindowThreadProcessId(w, out uint pid);
		if (name == "ApplicationFrameWindow" && FindWindowEx(w, 0, "Windows.UI.Core.CoreWindow", null) is nint core && core != 0)
		{
			GetWindowThreadProcessId(core, out pid);
		}
		return ProcessPaths.Ask(pid) ?? "";
	}

	// After the lists were changed in PC settings.
	internal static void Forget()
	{
		_asked = 0;
		if (Now.Playing && !On)
		{
			Look();
		}
	}

	private static void Enter(long now)
	{
		_entered = _easedAt = now;
		_started = SlipstreamEase.StartOf(_pid);
		Game = NameOf(_path);
		_told = 0;
		LastPath = _path;
		_hook = SetWinEventHook(3u, 3u, 0, Proc, 0u, 0u, 0u);
		Logger.Log($"{Name}: {Path.GetFileName(_path)} is in front");
		MinimizedRest.Pause();
		SlipstreamEase.Ease(_pid, _path, true);
	}

	private static void Leave(string why)
	{
		Now.End();
		if (_hook != 0)
		{
			UnhookWinEvent(_hook);
			_hook = 0;
		}
		SetFront(false);
		SetResting(false, "");
		long min = Math.Max(0L, (Environment.TickCount64 - _entered) / 60000L);
		Logger.Log($"{Name}: over after {min} min ({why})");
		SlipstreamEase.PutBack();
	}

	// The launcher ends or restarts.
	internal static void Stop()
	{
		if (Now.Playing)
		{
			Leave("the launcher ends");
		}
		SlipstreamEase.Finish();
	}

	private static int _told;

	private static void SetResting(bool on, string why)
	{
		if (_resting == on)
		{
			return;
		}
		_resting = on;
		System.Windows.Application.Current?.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, (Action)delegate
		{
			WindowGlass.Follow();
			RenderDevice.See();   // (a game has the graphics card to itself)
		});
		if (_told < 40 && (on || why.Length > 0))
		{
			_told++;
			Logger.Log(Name + ": the launcher " + (on ? "rests" : "is awake (" + why + ")"));
		}
		try { Rest?.Invoke(on); }
		catch (Exception ex) { Logger.Log(Name + ": " + ex.Message); }
	}

	private static bool Lives() => _pid != 0u && SlipstreamEase.StartOf(_pid) == _started && _started != 0L;

	internal static string NameOf(string path)
	{
		try
		{
			System.Diagnostics.FileVersionInfo v = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
			foreach (string? name in new[] { v.FileDescription, v.ProductName })
			{
				if (!string.IsNullOrWhiteSpace(name) && name!.Trim().Length > 1 && !name.Contains("BootstrapPackagedGame", StringComparison.OrdinalIgnoreCase))
				{
					return name.Trim();
				}
			}
		}
		catch
		{
		}
		return Path.GetFileNameWithoutExtension(path);
	}

	private static void OnFront(nint hook, uint what, nint window, int item, int child, uint thread, uint time)
	{
		if (item == 0)
		{
			bool rested = _resting;
			Look();
			if (rested && !_resting)
			{
				ShellClock.Current?.Kick();
			}
		}
	}

	private static bool Fills(nint w)
	{
		MonitorFacts m = new MonitorFacts { Size = Marshal.SizeOf<MonitorFacts>() };
		nint screen = MonitorFromWindow(w, 2u);
		return screen != 0 && GetWindowRect(w, out Edges r) && GetMonitorInfo(screen, ref m)
			&& r.Left <= m.Whole.Left && r.Top <= m.Whole.Top && r.Right >= m.Whole.Right && r.Bottom >= m.Whole.Bottom && !ScreenRoom.IsMaximized(w);
	}

	// A program holds the whole screen for itself through Direct3D.
	private static bool Exclusive() => SHQueryUserNotificationState(out int state) == 0 && state == 3;

	private delegate void EventProc(nint hook, uint what, nint window, int item, int child, uint thread, uint time);

	private struct Spot
	{
		public int X, Y;
	}

	private struct Edges
	{
		public int Left, Top, Right, Bottom;
	}

	private struct MonitorFacts
	{
		public int Size;
		public Edges Whole, Work;
		public uint Flags;
	}

	[DllImport("user32.dll")] private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")] private static extern int GetSystemMetrics(int what);

	[DllImport("user32.dll")] private static extern bool GetCursorPos(out Spot p);

	[DllImport("user32.dll")] private static extern nint MonitorFromPoint(Spot p, uint flags);

	[DllImport("user32.dll")] private static extern nint GetAncestor(nint w, uint which);

	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint w, out uint pid);

	[DllImport("user32.dll")] private static extern bool GetWindowRect(nint w, out Edges r);

	[DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint w, uint flags);

	[DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(nint monitor, ref MonitorFacts info);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint w, char[] name, int max);

	[DllImport("user32.dll", EntryPoint = "FindWindowExW", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string cls, string? title);

	[DllImport("user32.dll")] private static extern nint SetWinEventHook(uint min, uint max, nint mod, EventProc cb, uint pid, uint thread, uint flags);

	[DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint h);

	[DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
}
