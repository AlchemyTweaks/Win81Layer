using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Win81Layer;

public partial class App : System.Windows.Application
{
	[Serializable]
	[CompilerGenerated]
	private sealed class _003C_003Ec
	{
		public static readonly _003C_003Ec _003C_003E9 = new _003C_003Ec();

		public static Func<(AppEntry Entry, AppInventory.IShellItem Item), AppEntry> _003C_003E9__30_104;

		public static Func<AppEntry, string> _003C_003E9__30_106;

		public static Func<SearchExtras.Setting, string> _003C_003E9__30_107;

		public static Func<JumpList.Item, string> _003C_003E9__30_108;

		public static Action<AppEntry> _003C_003E9__30_114;

		public static Action _003C_003E9__30_119;

		public static Action _003C_003E9__30_120;

		public static Action _003C_003E9__30_121;

		public static Action _003C_003E9__30_122;

		public static Func<IReadOnlyList<CharmListPane.Row>> _003C_003E9__30_118;

		public static DispatcherUnhandledExceptionEventHandler _003C_003E9__30_2;

		public static UnhandledExceptionEventHandler _003C_003E9__30_3;

		public static EventHandler<UnobservedTaskExceptionEventArgs> _003C_003E9__30_5;

		public static Action<AppSettings> _003C_003E9__30_6;

		public static Action _003C_003E9__30_7;

		public static Action _003C_003E9__30_128;

		public static Action _003C_003E9__30_129;

		public static Action _003C_003E9__30_130;

		public static Action _003C_003E9__30_131;

		public static Action _003C_003E9__30_31;

		public static Action _003C_003E9__30_145;

		public static Action _003C_003E9__30_146;

		public static Action _003C_003E9__30_147;

		public static Action _003C_003E9__30_148;

		public static CancelEventHandler _003C_003E9__30_49;

		public static Action _003C_003E9__30_171;

		public static Action _003C_003E9__30_175;

		public static EventHandler _003C_003E9__30_92;

		public static EventHandler _003C_003E9__30_94;

		internal AppEntry _003COnStartup_003Eb__30_104((AppEntry Entry, AppInventory.IShellItem Item) t)
		{
			return t.Entry;
		}

		internal string _003COnStartup_003Eb__30_106(AppEntry a)
		{
			return a.Name;
		}

		internal string _003COnStartup_003Eb__30_107(SearchExtras.Setting s)
		{
			return s.Name;
		}

		internal string _003COnStartup_003Eb__30_108(JumpList.Item i)
		{
			return i.Name;
		}

		internal void _003COnStartup_003Eb__30_114(AppEntry _)
		{
		}

		internal IReadOnlyList<CharmListPane.Row> _003COnStartup_003Eb__30_118()
		{
			return new CharmListPane.Row[4]
			{
				new CharmListPane.Row(59240, "Play", "Play on TV", delegate
				{
				}),
				new CharmListPane.Row(59209, "Print", "Print", delegate
				{
				}),
				new CharmListPane.Row(59380, "Project", "Project to a second screen", delegate
				{
				}),
				new CharmListPane.Row(59152, "Add a device", "Add a device", delegate
				{
				})
			};
		}

		internal void _003COnStartup_003Eb__30_119()
		{
		}

		internal void _003COnStartup_003Eb__30_120()
		{
		}

		internal void _003COnStartup_003Eb__30_121()
		{
		}

		internal void _003COnStartup_003Eb__30_122()
		{
		}

		internal void _003COnStartup_003Eb__30_2(object _, DispatcherUnhandledExceptionEventArgs args)
		{
			Logger.Log($"Dispatcher exception: {args.Exception}");
			args.Handled = true;
		}

		internal void _003COnStartup_003Eb__30_3(object _, UnhandledExceptionEventArgs args)
		{
			Logger.Log($"Unhandled exception: {args.ExceptionObject}");
			NativeShell.ResumeShellHosts();
			AppBar.ShowNativeTaskbar();
		}

		internal void _003COnStartup_003Eb__30_5(object? _, UnobservedTaskExceptionEventArgs args)
		{
			Logger.Log($"Unobserved task exception: {args.Exception}");
			args.SetObserved();
		}

		internal void _003COnStartup_003Eb__30_6(AppSettings s)
		{
			s.PackedGrid = false;
			s.FreeGridDefaultV1 = true;
		}

		internal void _003COnStartup_003Eb__30_7()
		{
			try
			{
				LogonTask.SetEnabled(enabled: true);
			}
			catch
			{
			}
			try
			{
				if (Autostart.IsEnabled())
				{
					Autostart.SetEnabled(enabled: false);
					Logger.Log("Autostart de-dup: removed HKCU Run key - logon task is the single autostart");
				}
			}
			catch
			{
			}
		}

		internal void _003COnStartup_003Eb__30_128()
		{
			Keystroke.Chord(91, 75);
		}

		internal void _003COnStartup_003Eb__30_129()
		{
			CharmListPane.Launch("DisplaySwitch.exe");
		}

		internal void _003COnStartup_003Eb__30_130()
		{
			CharmListPane.Launch("ms-settings:bluetooth");
		}

		internal void _003COnStartup_003Eb__30_131()
		{
			CharmListPane.Launch("ms-windows-store:");
		}

		internal void _003COnStartup_003Eb__30_31()
		{
			try
			{
				Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.Normal;
			}
			catch
			{
			}
		}

		internal void _003COnStartup_003Eb__30_145()
		{
			SnapService.SnapForeground(left: true);
		}

		internal void _003COnStartup_003Eb__30_146()
		{
			SnapService.SnapForeground(left: false);
		}

		internal void _003COnStartup_003Eb__30_147()
		{
			SnapService.MoveForegroundToNeighbor(left: true);
		}

		internal void _003COnStartup_003Eb__30_148()
		{
			SnapService.MoveForegroundToNeighbor(left: false);
		}

		internal void _003COnStartup_003Eb__30_49(object? sender, CancelEventArgs e)
		{
			ForegroundContext.Capture();
		}

		internal void _003COnStartup_003Eb__30_171()
		{
			TaskbarWindow.ReloadPins();
		}

		internal void _003COnStartup_003Eb__30_175()
		{
			TaskbarWindow.ReloadPerfMode();
		}

		internal void _003COnStartup_003Eb__30_92(object? sender, EventArgs e)
		{
			GoogleCalendarConnectWindow.ShowFor();
		}

		internal void _003COnStartup_003Eb__30_94(object? sender, EventArgs e)
		{
			ShellRestart.RestartExplorer();
		}
	}

	private StartScreen? _startScreen;

	private Win7StartMenu? _win7Start;   // lazily built; only used when AppSettings.Win7StartMenuEnabled

	private NativePinSyncService? _pinSync;   // native taskbar/Start pins -> launcher (primary shell only)

	private int _lastWin7Press;   // press time (GetTickCount clock) of the last accepted Win7 Start toggle

	private bool _hasWin7Press;

	private CharmsBar? _charmsBar;

	private SettingsPane? _settingsPane;

	private SearchPane? _searchPane;

	private CharmListPane? _devicesPane;

	private CharmListPane? _sharePane;

	private PcSettingsWindow? _pcSettings;

	private AppSwitcher? _appSwitcher;

	private SnapAssist? _snapAssist;

	private SnapWatcher? _snapWatcher;

	private HotCorners? _hotCorners;

	private CharmsEdgeGesture? _charmsGesture;

	private TaskbarManager? _taskbar;

	private WinKeyHook? _winHook;

	private readonly AudioController _osdAudio = new AudioController();

	private NotifyIcon? _trayIcon;

	private DispatcherTimer? _idleTrimTimer;

	private Process? _watchdog;

	private ShellClock? _shellClock;

	private IdleMaintenance? _idleMaintenance;

	private bool _profileSignalWatched;

	// Input-hook liveness, observed on every shell clock tick (see InputHookLiveness).
	private readonly InputHookLiveness _hookLiveness = new InputHookLiveness();

	// Last run of the stray frame-hook tripwire (every 45 s, independent of the idle trims).
	private long _lastTripwireMs;

	private bool _managed;   // true when launched by the supervisor (--managed) Ã¢â€ â€™ do not spawn a self-watchdog

	private volatile bool _sessionEnding;

	private int _cleanupStarted;

	private Mutex? _instanceMutex;

	private bool _isPrimary;

	private IdleAutoLock? _idleAutoLock;

	private int _lastToggleTick;

	internal static string CleanExitNote => CleanExitMarkerPath;

	// Set by the rescue page: a supervisor that stands aside starts the launcher again.
	internal const string SupervisorAgain = "Local\\Win81Layer.Supervisor.Again";

	private static string CleanExitMarkerPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "clean-exit.marker");

	private static string RelaunchStampPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "shell-relaunch.txt");

	// Safe-mode boot: count of consecutive unhealthy boots (within a 15-min window). After SafeModeThreshold the
	// supervisor boots the shell with only CORE surfaces (taskbar+Start); after SafeModeThreshold+SafeModeMaxAttempts
	// it stands down to the native shell. The counter is CLEARED after ~90s of sustained health (see OnStartup), and
	// the 15-min window is a hard age cap — together these guarantee safe-mode can never get permanently stuck.
	private static string UnhealthyBootStampPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "unhealthy-boots.txt");

	private const int SafeModeThreshold = 2;

	private const int SafeModeMaxAttempts = 2;

	private const double UnhealthyBootWindowMinutes = 15.0;

	private bool _safeMode;   // true when the supervisor escalated to --safe-mode after repeated unhealthy boots

	// Read by subsystems (e.g. StartScreen live tiles) to skip risky work in safe mode. In-memory ONLY — never
	// persisted to settings/profile, so it always resets to false on the next clean boot (cannot get stuck).
	internal static bool SafeMode { get; private set; }

	// ---- hang detection (frozen-UI heartbeat) ----
	// The UI thread stamps HeartbeatPath with Environment.TickCount64 on every _shellTimer tick. A frozen UI
	// thread can't run the DispatcherTimer, so the stamp goes stale. The watchdog (a separate process, same
	// system tick clock) compares the stamp to its own TickCount64; if the shell stops stamping for
	// HeartbeatHangThresholdMs AND the OS confirms the window is hung (or it stays stale past the hard
	// timeout), it kills the frozen shell and relaunches it through the same path a crash uses.
	private const long HeartbeatHangThresholdMs = 12000L;
	private const long HeartbeatHardHangMs = 25000L;

	// A shell that never produces a fresh (this-session) heartbeat within this window is treated as wedged-at-startup
	// and recovered (kill + --healed relaunch) Ã¢â‚¬â€ the auto-fix for a post-reboot cold-boot shell that never comes up.
	private const long StartupGraceMs = 90000L;
	private const int WatchdogPollMs = 2000;

	// pid of the shell the supervisor last launched. Enables HANG-PROOF liveness/kill by pid (a plain OpenProcess),
	// instead of Process.GetProcessesByName which can stall during the boot storm and freeze the whole recovery loop.
	private static int _supManagedPid;

	private static System.DateTime _supManagedLaunchUtc;   // when the CURRENT healthy managed shell was launched (for young-death detection)

	private static string HeartbeatPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "heartbeat.dat");

	// Startup stamp: the shared-memory beat and heartbeat.dat (wall-clock UTC ticks; see Heartbeat).
	private static void WriteHeartbeat()
	{
		Heartbeat.BeatNow();
	}

	// The fresher of the shell's shared-memory beat and heartbeat.dat (see Heartbeat); -1 when neither can be read.
	private static long ReadHeartbeat()
	{
		long beat = Heartbeat.ReadFreshest(HeartbeatPath);
		return beat > 0L ? beat : -1L;
	}

	[DllImport("user32.dll")]
	private static extern bool IsHungAppWindow(IntPtr hwnd);

	private static bool IsShellWindowHung(Process p)
	{
		try
		{
			p.Refresh();
			IntPtr h = p.MainWindowHandle;
			if (h == IntPtr.Zero)
			{
				return false;   // no top-level window to query Ã¢â‚¬â€ caller falls back to the hard timeout
			}
			return IsHungAppWindow(h);
		}
		catch
		{
			return false;
		}
	}

		// ---- live-apply hooks for the PC Settings "Launcher" page ----
	// PcSettingsWindow persists launcher settings via SettingsStore.Update, then calls these on the running App
	// (Application.Current as App) to apply the change LIVE through the App-private shell objects it cannot otherwise
	// reach Ã¢â‚¬â€ mirroring exactly what the tray-menu handlers do, so both surfaces stay in sync.
	public void ApplyHotCorners(bool on)
	{
		try { if (_hotCorners != null) { _hotCorners.Enabled = on && SettingsStore.FastSnapshot.SwitcherEdgeReveal; } } catch { }
	}

	// Turn the app-switcher mouse reveal on/off live. When off, the switcher opens only via Win+Tab or the taskbar Task View
	// button. The settings are already saved; on is SwitcherEdgeReveal.
	public void ApplySwitcherEdge(bool on)
	{
		ApplySwitcherReveal();
	}

	// The switcher's mouse reveal from the saved settings, live: off, Windows 8.1's corner-then-down gesture, or the old
	// anywhere-on-the-left-edge rest. Called by PC settings and by the switcher's own menu.
	internal void ApplySwitcherReveal()
	{
		try
		{
			if (_hotCorners == null) return;
			AppSettings s = SettingsStore.FastSnapshot;
			WireSwitcherReveal(_hotCorners, s, _switcherReveal ?? delegate { _appSwitcher?.ShowSwitcher(); });
			// Keep the poll stopped unless both gates allow a wired action (saves idle CPU). Setting Enabled also hands the
			// new zones to the mouse hook.
			_hotCorners.Enabled = s.SwitcherEdgeReveal && s.HotCornersEnabled;
		}
		catch { }
	}

	private Action? _switcherReveal;

	private static void WireSwitcherReveal(HotCorners corners, AppSettings s, Action reveal)
	{
		bool on = s.SwitcherEdgeReveal;
		bool edge = on && AppSettings.SwitcherRevealIsEdge(s.SwitcherRevealMode);
		corners.TopLeft = edge ? reveal : null;
		corners.LeftEdge = edge ? reveal : null;
		corners.CornerSlide = on && !edge ? reveal : null;
		corners.LeftEdgeDwellTicks = System.Math.Max(2, s.SwitcherEdgeDwellMs / 100);
	}

	// The switcher's own menu: save how the mouse opens it, apply it at once.
	private void SetSwitcherReveal(bool on, string mode)
	{
		SettingsStore.Update(delegate(AppSettings x)
		{
			x.SwitcherEdgeReveal = on;
			x.SwitcherRevealMode = mode;
			if (on)
			{
				x.HotCornersEnabled = true;   // the switcher is the only thing hot corners still open: a mouse choice must work
			}
		});
		ApplySwitcherReveal();
		try
		{
			_pcSettings?.RefreshIfShowing("taskbar");
		}
		catch
		{
		}
		Logger.Log("App switcher: mouse reveal " + (on ? mode : "off") + " (from the switcher's menu)");
	}

	public void ApplyReplaceStartButton(bool on)
	{
		try { if (_winHook != null) { _winHook.ReplaceStartButton = on; } } catch { }
	}

	public void ApplySuspendNativeStart(bool on)
	{
		try { if (on) { NativeShell.SuspendShellHosts(); } else { NativeShell.ResumeShellHosts(); } } catch { }
	}

	public void ApplyTaskbarEnabled(bool on)
	{
		try { TraySymbols.Reload(); } catch { }   // (without our bar the style is another one, and with it the signs)
		// The icons beside the clock belong to whichever bar is on.
		try { if (on && !_safeMode && !SettingsStore.ReadOnlyDiagnostics) { TrayHostService.Start(); } } catch { }
		try { if (_taskbar != null) { if (on) { _taskbar.Activate(); } else { _taskbar.Deactivate(); } } } catch { }
		try { if (!on) { TrayHostService.Stop(); } } catch { }
		ApplyStandsBack();
	}

	// With Windows' own shell on, the keys and the screen edges are Windows' too.
	private void ApplyStandsBack()
	{
		AppSettings s = SettingsStore.FastSnapshot;
		if (_winHook != null)
		{
			_winHook.StandsBack = ShellProfileManager.StandsBack(s);
		}
		ApplySnapLayouts(s.SnapLayouts);
		OtherFrames.Follow();
		Picker.Follow();
	}

	// The running shell itself, not a test or a maintenance command.
	internal bool IsRunningShell => _isPrimary && !SettingsStore.ReadOnlyDiagnostics;

	// Whether the bars of this screen are away for something that fills it.
	internal bool BarsAwayOn(System.Drawing.Rectangle screen) => _taskbar?.Bars.Any(b => b.AwayOn(screen)) == true;

	private bool _restarting;

	// Look.Premium is read once at start.
	internal static bool LookDiffers(AppSettings s) => Look.Premium == string.Equals(s.ShellLook, Look.ClassicId, StringComparison.OrdinalIgnoreCase);

	// A ready look changed more than colours: what can follow at once does.
	internal void ApplyLookPreset()
	{
		AppSettings s = SettingsStore.FastSnapshot;
		Motion.Mode = Motion.Parse(s.MotionMode);
		if (IsRunningShell)
		{
			Widgets.Apply(s.DesktopWidgets);
		}
	}

	internal void RestartForLook()
	{
		if (LookDiffers(SettingsStore.FastSnapshot))
		{
			RestartShell("another look");
		}
	}

	// Starts the launcher again: the new one waits for this one to leave, and the supervisor sees one of them all the time.
	// Windows' own taskbar is the one in use from now on. Not while the launcher is about to start again: the next one looks.
	private void MendNativeSoon()
	{
		if (IsRunningShell)
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				if (!_restarting)
				{
					AppBar.MendNative(ask: true);
				}
			}, (DispatcherPriority)2, Array.Empty<object>());
		}
	}

	internal void RestartShell(string why)
	{
		((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
		{
			if (!IsRunningShell || _restarting)
			{
				return;
			}
			try
			{
				_restarting = true;
				Logger.Log("Restart: " + why);
				Process.Start(new ProcessStartInfo(ProgramFile.Here, "--autostart --healed" + (_managed ? " --managed" : "") + (_pcSettings != null ? " --open-settings --settings-page=" + _pcSettings.CurrentPage : ""))
				{
					UseShellExecute = false,
					WorkingDirectory = AppContext.BaseDirectory
				})?.Dispose();
				_exitReason = "restart: " + why;
				ExitApp();
			}
			catch (Exception ex)
			{
				_restarting = false;
				Logger.Log("Restart failed: " + ex.Message);
			}
		}, Array.Empty<object>());
	}

	// Dominant mode cascades: it also flips suspend-native and the custom taskbar (matches the tray handler, which
	// toggles those two checkboxes). PcSettingsWindow persists all three fields; here we apply all three live.
	public void ApplyDominantMode(bool on)
	{
		try
		{
			if (_winHook != null) { _winHook.DominantMode = on; }
			ApplySuspendNativeStart(on);
			ApplyTaskbarEnabled(on);
		}
		catch { }
	}

	// Applies the already-persisted profile to live shell objects. Registry-backed side effects and composition are
	// handled by ShellProfileManager before this call; this method owns only App-private windows/hooks.
	// Dominance backstop: the composition/native-suppression applied at startup reads DesktopCompositionMode via an early
	// SettingsStore.Load(); if the config folder is briefly locked (session-ending churn / cold boot) that read returns
	// DEFAULTS (native, no suspend), leaving the native taskbar/Start showing (verified: those starts logged
	// "resumed(all)" + "composition native" and never suspended). A few seconds in the golden-primed settings are
	// reliable, so re-assert the persisted composition + native suppression. Idempotent (SuspendShellHosts self-guards).
	private void ScheduleDominanceBackstop()
	{
		int[] delays = new int[2] { 4000, 12000 };
		foreach (int ms in delays)
		{
			DispatcherTimer t = new DispatcherTimer((DispatcherPriority)4)
			{
				Interval = TimeSpan.FromMilliseconds(ms)
			};
			t.Tick += delegate
			{
				t.Stop();
				try
				{
					// Forced read bypasses any poisoned early cache (see SettingsStore.LoadForced): the persisted
					// dominance config is authoritative, never a native-defaults fallback cached during a cold-boot race.
					AppSettings s = SettingsStore.LoadForced();
					bool suspended = false;
					bool taskbar = false;
					bool reapplied = false;
					if (s.SuspendNativeStart)
					{
						NativeShell.SuspendShellHosts();   // idempotent-guarded; no-op if already suspended
						NativeHostWarden.RequestPass("dominance backstop");   // catch a host respawned during boot (pool thread)
						suspended = true;
					}
					if (s.TaskbarEnabled)
					{
						ApplyTaskbarEnabled(on: true);
						taskbar = true;
					}
					if (!string.Equals(DesktopComposition.AppliedMode, s.DesktopCompositionMode, StringComparison.OrdinalIgnoreCase))
					{
						DesktopComposition.ApplyPersistedModeTransition(s.DesktopCompositionMode);
						reapplied = true;
					}
					Logger.Log($"Dominance backstop @{ms}ms: want(mode={s.DesktopCompositionMode}, suspend={s.SuspendNativeStart}, taskbar={s.TaskbarEnabled}) applied={DesktopComposition.AppliedMode}; actions(suspend={suspended}, taskbar={taskbar}, reapplyComposition={reapplied})");
				}
				catch (Exception ex)
				{
					Logger.Log("Dominance backstop failed: " + ex.Message);
				}
			};
			t.Start();
		}
	}

	public void ApplyShellProfileLive(AppSettings settings)
	{
		if (settings == null)
		{
			throw new ArgumentNullException(nameof(settings));
		}
		try
		{
			if (_win7Start != null && _win7Start.IsVisible)
			{
				_win7Start.Dismiss("profile", instant: true);
			}
			if (_winHook != null)
			{
				_winHook.ReplaceStartButton = settings.ReplaceStartMenu;
				_winHook.ReplaceDesktopMenu = settings.ReplaceDesktopMenu;
				_winHook.DominantMode = settings.DominantMode;
			}
			ApplyHotCorners(settings.HotCornersEnabled);
			ApplySuspendNativeStart(settings.SuspendNativeStart);
			ApplyTaskbarEnabled(settings.TaskbarEnabled);
			if (!settings.TaskbarEnabled)
			{
				AppBar.ShowNativeTaskbar();
				MendNativeSoon();
			}
			else if (IsRunningShell)
			{
				TaskbarWorkArea.SettleDesktop();
			}
			_taskbar?.SyncRoles();
			FilesWindow.Follow();
			StartLogo.Apply();
			Widgets.Apply(settings.DesktopWidgets);
			TileMetrics.Scale = settings.TileScale;
			_startScreen?.SetTileDensity(settings.TileScale);
			_startScreen?.RefreshBackground();
			Motion.Mode = Motion.For(settings);
			TaskbarWindow.RaiseTaskbarPositionChanged();
			TaskbarWindow.RaiseTaskbarSizeChanged();
			TaskbarWindow.RaiseTaskbarAlignmentChanged();
			TaskbarWindow.RaiseTaskbarButtonsChanged();
			TaskbarWindow.RaiseTaskbarColorChanged();
			TaskbarWindow.RaiseTaskbarLayoutChanged();
			TaskbarWindow.RaiseAutoHideChanged();
			Win81Window.RefreshAllAccents();
			Win81Window.RefreshAllShadows();
			Logger.Log($"Live shell profile refreshed: win7Start={settings.Win7StartMenuEnabled}, taskbar={settings.TaskbarEnabled}, dominant={settings.DominantMode}");
			ApplyWin7StartMenu(settings.Win7StartMenuEnabled);
		}
		catch (Exception ex)
		{
			Logger.Log("Live shell profile refresh failed: " + ex.Message);
			throw;
		}
	}

	// One bar or a menu bar with a dock.
	internal void ApplyMenuBar()
	{
		if (_win7Start != null && _win7Start.IsVisible)
		{
			_win7Start.Dismiss("bars", instant: true);
		}
		_taskbar?.SyncRoles();
		OtherFrames.Follow();
	}

	// Repaints everything that follows the seasonal look right away. Other surfaces (Action Center, Charms,
	// OSD, Snap, the switcher, thumbnails, PC Settings) read the new accent the next time they open.
	public void ApplySeasonalLive()
	{
		try
		{
			// Dark rest switches Windows light/dark: menus, tooltips, Metro controls and the Win7 Start menu repaint now.
			ShellTheme.Refresh();
			SeasonalTheme.InvalidateCache();
			DarkRest.Sync();
			// Dark rest's black control family at application scope (menus, tooltips, Metro controls), or gone again.
			ShellTheme.SyncRest();
			TaskbarTheme.Invalidate();
			_startScreen?.RefreshBackground();
			TaskbarWindow.RaiseTaskbarColorChanged(invalidateWallpaper: true);
			Win81Window.RefreshAllAccents();
			// An open PC Settings window takes the Dark rest colours (or loses them) right away.
			foreach (PcSettingsWindow pc in Windows.OfType<PcSettingsWindow>().ToList())
			{
				pc.SyncRestSkin();
			}
			// The Alchemy pointers take the season's colours, the Dark rest style, or go back to blue with Normal.
			PointerScheme.ReconcileAsync("season");
			// The Metro Tab browser extension follows the look (one small file in its folder, only when it changed).
			ShellLookLink.Sync("live");
			DesktopFrame.Follow();
			Logger.Log("Seasonal: live refresh applied (active=" + SettingsStore.FastSnapshot.SeasonalActive + ")");
		}
		catch (Exception ex)
		{
			Logger.Log("Seasonal: live refresh failed: " + ex.Message);
		}
	}

	public void ApplyTileDensity(double scale)
	{
		try { TileMetrics.Scale = scale; _startScreen?.SetTileDensity(scale); } catch { }
	}

	public void ApplyPackedGrid(bool on)
	{
		try { TilePanel.Packed = on; _startScreen?.RepackTiles(); } catch { }
	}

	public void ApplyAutoLock(int minutes)
	{
		try { _idleAutoLock?.SetMinutes(minutes); } catch { }
	}

	public void ApplyWeatherCity(string city)
	{
		try { _startScreen?.SetWeatherCity(city); } catch { }
	}

	public void ApplyWeatherUnits(string units)
	{
		try { _startScreen?.SetWeatherUnits(units); } catch { }
	}

	private NewsWindow? _newsWindow;
	public void ApplyNewsSource(string url)
	{
		_startScreen?.SetNewsSource(url);
		if (_newsWindow?.IsVisible == true) _ = _newsWindow.RefreshAsync();
	}
	public void PinNewsTile() => _startScreen?.AddLiveTile(LiveKind.News);
	public void OpenNews()
	{
		if (_newsWindow == null)
		{
			_newsWindow = new NewsWindow();
			_newsWindow.Closed += delegate { _newsWindow = null; };
		}
		_newsWindow.Show();
		_newsWindow.Activate();
	}

	public void RefreshGoogleTiles()
	{
		try { _startScreen?.RefreshGoogleTiles(); } catch { }
	}

	public void ClearGoogleTiles()
	{
		try { _startScreen?.ClearGoogleTiles(); } catch { }
	}

	private void GoogleConnectionChanged(object? sender, EventArgs e)
	{
		if (Dispatcher.HasShutdownStarted) return;
		Dispatcher.BeginInvoke(new Action(() =>
		{
			ClearGoogleTiles();
		}));
	}

	internal bool TryShowStartPersonalize()
	{
		if (_startScreen == null)
		{
			return false;
		}

		Dispatcher.BeginInvoke(new Action(_startScreen.ShowPersonalizeStandalone), DispatcherPriority.Input);
		return true;
	}

	// ---- supervisor (launched by the logon Task) ----
	// A tiny, UI-less, COM-less process that keeps a HEALTHY shell running, so IT can never wedge. It launches the
	// shell via Process.Start, verifies a fresh advancing wall-clock heartbeat, and RETRIES until healthy Ã¢â‚¬â€ then
	// monitors and relaunches on wedge/crash/freeze. Respects the clean-exit marker (user chose to quit). This is
	// the definitive cure for the boot-wedge: a shell that fails to come up is simply relaunched until one does.
	private void RunSupervisor()
	{
		BootTimeline.Mark("supervisor thread");
		bool ownsSupervisor = false;
		Mutex supervisorMutex = new Mutex(false, "Local\\Win81Layer.Supervisor.v2");
		try
		{
			try { ownsSupervisor = supervisorMutex.WaitOne(0); }
			catch (AbandonedMutexException) { ownsSupervisor = true; }
			if (!ownsSupervisor)
			{
				Logger.Log("Supervisor duplicate suppressed by Local\\Win81Layer.Supervisor.v2");
				Dispatcher.BeginInvoke(new Action(() => Shutdown()));   // off the UI thread now: Shutdown needs dispatcher access
				return;
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Supervisor mutex failed: " + ex.Message);
			supervisorMutex.Dispose();
			Dispatcher.BeginInvoke(new Action(() => Shutdown(1)));
			return;
		}
		GCHandle.Alloc(supervisorMutex);   // root for the process lifetime: the loop never returns, so a dead local could be finalized and drop the name
		using EventWaitHandle again = NamedEvent.ForEverybodyHere(SupervisorAgain);
		System.DateTime supStart = System.DateTime.UtcNow;
		bool gaveUp = false;   // hard cap hit THIS session: stay stood-down (native shell up) until the machine reboots (a new supervisor process resets this)
		try { Logger.Log($"=== Supervisor started (pid {Environment.ProcessId}) ==="); } catch { }
		BootTimeline.Mark("supervisor first log");
		SupervisorForensicsStart();   // last-breath record, previous-instance verdict, session/DWM watch, shell exit codes
		SupervisorAfterWatch();
		try { if (File.Exists(CleanExitMarkerPath)) { File.Delete(CleanExitMarkerPath); } } catch { }   // fresh boot Ã¢â€ â€™ run

		while (true)
		{
			try
			{
				// mtime-aware: honor the marker ONLY if written during THIS supervisor session (ignore a stale one
				// left by a previous shutdown whose boot-storm delete failed — else a degraded cold-boot shell is abandoned).
				if (gaveUp || CleanExitInProgress(supStart))
				{
					if (again.WaitOne(gaveUp ? 5000 : 3000))
					{
						// "Restart the launcher" on the rescue page
						Logger.Log("Supervisor: asked to begin again");
						try { File.Delete(CleanExitMarkerPath); } catch { }
						try { File.Delete(UnhealthyBootStampPath); } catch { }
						gaveUp = false;
					}
					continue;   // (closed on purpose, or a start that is known to fail: Windows' own desktop is up and stays until somebody asks)
				}
				if (EarlyShell.Note != null)
				{
					Logger.Log("Supervisor: early shell start failed, the normal path follows: " + EarlyShell.Note);
					EarlyShell.Note = null;
				}
				if (EarlyShell.Pid > 0)
				{
					int ahead = EarlyShell.Pid;
					EarlyShell.Pid = 0;
					_supManagedPid = ahead;
					SupervisorWatchShell(EarlyShell.Handle, ahead);
					Logger.Log($"Supervisor: shell pid={ahead} was started ahead of the supervisor; waiting for a healthy heartbeat...");
					SupervisorSettle(EarlyShell.StartedUtc, ahead);
					continue;
				}
				if (SupervisorShellHealthy())
				{
					again.Reset();
					SupervisorEnsureShellWatch();   // no-op while the launched shell is watched; covers a --healed restart
					BootTimeline.Close("a healthy shell is up");   // nothing to write if the launch below already closed it
					SupervisorHangSample(supStart);
					if (SupervisorHandOver())
					{
						return;
					}
					System.Threading.Thread.Sleep(4000);   // healthy Ã¢â‚¬â€ keep watching
					continue;
				}
				_steadyPid = 0;
				// Not healthy on the first read. Before killing anything, CONFIRM it is really down Ã¢â‚¬â€ a lone stale read
				// can be a transient heartbeat-file race (WriteHeartbeat truncates then writes) or a brief UI freeze.
				// Killing a healthy shell here would show the user a needless restart, which must never happen.
				SupervisorHangSample(supStart);
				bool reallyDown = SupervisorShellCount() == 0;
				for (int i = 0; !reallyDown && i < 3; i++)
				{
					System.Threading.Thread.Sleep(1500);
					if (CleanExitInProgress(supStart)) { break; }   // user quit THIS session mid-check (mtime-aware)
					if (SupervisorShellHealthy()) { break; }
					reallyDown = i == 2;
				}
				if (!reallyDown)
				{
					continue;
				}
				NoticesSwitch.Back();   // (whatever is done about it below, or waited for: nobody of ours shows notifications now)
				// Windows is ending (or asked to end) the session: a shell that left for that reason is not a failure,
				// and relaunching it mid-logoff would only fight the logoff. The hold expires by itself if the session
				// goes on (cancelled shutdown, Restart Manager, a spurious notification).
				if (SupervisorSessionHold())
				{
					System.Threading.Thread.Sleep(1000);
					continue;
				}
				// A shell that was declared healthy but then died YOUNG (before proving stable) is an unhealthy boot too.
				// The initial heartbeat can be stamped mid-OnStartup, so a post-heartbeat fatal fault would otherwise be
				// misclassified as healthy and never counted — this makes safe-mode / stand-down still engage on such loops.
				if (_supManagedLaunchUtc != default(System.DateTime) && System.DateTime.UtcNow - _supManagedLaunchUtc < System.TimeSpan.FromSeconds(90.0))
				{
					NoteUnhealthyBoot();
					Logger.Log($"Supervisor: previously-healthy shell died young (unhealthy boot #{UnhealthyBootCount()} in window).");
				}
				_supManagedLaunchUtc = default(System.DateTime);
				int staleShells = SupervisorShellCount();
				if (staleShells > 0)
				{
					SupervisorKillShells();
					System.Threading.Thread.Sleep(1200);
				}
				// Safe-mode escalation: after repeated unhealthy boots, launch with CORE surfaces only; once even safe-mode
				// has used its attempts, stand down to the native shell instead of looping forever on a deterministic fault.
				int unhealthyBoots = UnhealthyBootCount();
				if (unhealthyBoots >= SafeModeThreshold + SafeModeMaxAttempts)
				{
					gaveUp = true;   // terminal for this session: don't let the decaying counter resurrect a known-failing boot
					Logger.Log($"Supervisor: {unhealthyBoots} unhealthy boots in window - safe-mode also failing; standing down to native shell until next reboot.");
					BootCover.SignalReady("supervisor stand-down", shellUp: false);
					try { ShellSupervisor.RecoverAfterOurExit(); } catch (Exception exRec) { Logger.Log("Supervisor stand-down restore failed: " + exRec.Message); }
					try { DesktopFrame.PutBack(); } catch (Exception exFrame) { Logger.Log("frame on the desktop: " + exFrame.Message); }
					System.Threading.Thread.Sleep(5000);
					continue;
				}
				bool bootSafeMode = unhealthyBoots >= SafeModeThreshold;
				string shellArgs = bootSafeMode ? "--autostart --managed --safe-mode" : "--autostart --managed";
				System.DateTime launchUtc = System.DateTime.UtcNow;
				int launchedPid = 0;
				BootTimeline.Mark("shell launch call");
				try
				{
					if (!InteractiveProcessLauncher.TryStartManagedShell(ProgramFile.Here, shellArgs, out launchedPid, out IntPtr shellHandle, out string launchError))
					{
						throw new InvalidOperationException(launchError);
					}
					_supManagedPid = launchedPid;
					SupervisorWatchShell(shellHandle, launchedPid);   // exact exit time + exit code when this shell dies
					Logger.Log($"Supervisor: launched interactive-user shell pid={launchedPid} ({shellArgs}); waiting for a healthy heartbeat...");
				}
				catch (Exception ex)
				{
					Logger.Log("Supervisor: launch failed: " + ex.Message);
					System.Threading.Thread.Sleep(5000);
					continue;
				}
				SupervisorSettle(launchUtc, launchedPid);
			}
			catch (Exception ex)
			{
				try { Logger.Log("Supervisor loop error: " + ex.Message); } catch { }
				System.Threading.Thread.Sleep(3000);
			}
		}
	}

	// One look for the hang record, on the loop's own cadence: a stuck heartbeat gets a dump on a thread of its own (HangDump).
	// The session-end question is asked directly: SupervisorSessionHold is for a shell that is down, and logs that it is.
	private static void SupervisorHangSample(System.DateTime supStart)
	{
		try
		{
			HangDump.Sample(SessionEndPolicy.Hold(_supSession, System.DateTime.UtcNow, SessionEndPolicy.ShuttingDown()) != null || CleanExitInProgress(supStart));
		}
		catch (Exception ex)
		{
			Logger.Log("Supervisor hang sample failed: " + ex.Message);
		}
	}

	private static readonly Heartbeat.Pulse _pulse = new Heartbeat.Pulse();

	// Healthy = wall-clock heartbeat recent (advancing) AND at least one shell process alive. 30s tolerance so a
	// briefly-busy UI (Background-priority heartbeat momentarily starved) is never mistaken for a wedge.
	private static bool SupervisorShellHealthy()
	{
		try
		{
			long beat = ReadHeartbeat();
			if (!_pulse.Beats(beat, System.DateTime.UtcNow.Ticks, Environment.TickCount64)) { return false; }
			// Tracked pid alive short-circuits (fast + hang-proof). Only if it is genuinely dead do we fall back to the
			// bounded name count — which also covers a legit --healed self-relaunch that changed the pid out from under us.
			int tracked = _supManagedPid;
			return (tracked > 0 && SupervisorPidAlive(tracked)) || SupervisorShellCount() > 0;
		}
		catch { return false; }
	}

	private static bool SupervisorWaitHealthy(System.DateTime launchUtc, int pid, System.TimeSpan timeout)
	{
		System.DateTime began = System.DateTime.UtcNow;
		long tick = Environment.TickCount64;
		while (Environment.TickCount64 - tick < (long)timeout.TotalMilliseconds)
		{
			try
			{
				System.DateTime launched = launchUtc + Heartbeat.Moved(began, tick);   // (the clock may be set while this waits)
				long beat = ReadHeartbeat();
				if (beat > 0L)
				{
					System.DateTime b;
					try { b = new System.DateTime(beat, System.DateTimeKind.Utc); } catch { b = System.DateTime.MinValue; }
					if (b >= launched && (System.DateTime.UtcNow - b).TotalMilliseconds is > -2000.0 and < 12000.0)
					{
						return true;   // stamped a fresh beat AFTER we launched Ã¢â€ â€™ it came up
					}
				}
				if (pid > 0 && !SupervisorPidAlive(pid) && SupervisorShellCount() == 0 && System.DateTime.UtcNow > launched.AddSeconds(8.0))
				{
					return false;   // crashed out entirely Ã¢â‚¬â€ retry sooner
				}
			}
			catch { }
			System.Threading.Thread.Sleep(1500);
		}
		return false;
	}

	private static readonly int OwnSession = ReadOwnSession();

	private static int ReadOwnSession()
	{
		using Process self = Process.GetCurrentProcess();
		return self.SessionId;
	}

	private static int SupervisorShellCount()
	{
		int n = 0;
		// Bounded: Process.GetProcessesByName can stall while the boot storm churns the process table; if it does not
		// finish quickly we return 0 rather than let the enumeration wedge the whole recovery loop. A false 0 only ever
		// triggers a relaunch, and SupervisorShellHealthy checks the heartbeat first, so a healthy shell is not killed.
		RunBounded(delegate
		{
			int me = Environment.ProcessId;
			int c = 0;
			Process[] all = ProgramFile.Running();
			foreach (Process p in all)
			{
				try { if (p.Id != me && p.SessionId == OwnSession && !ToolRun.Is(p.Id)) { c++; } } catch { }   // not WarmStart, nor another user's shell
				try { p.Dispose(); } catch { }
			}
			n = c;
		}, 4000);
		return n;
	}

	private static void SupervisorKillShells()
	{
		NoticesSwitch.Back();
		SupervisorKillAll();
		NoticesSwitch.BackAfter();   // once more: one that only half stood still can have taken a program again until it was gone
	}

	private static void SupervisorKillAll()
	{
		// Kill the exact tracked shell first by pid (hang-proof), so the wedged shell always dies even if the name-based
		// sweep below stalls; then sweep for orphans under a time bound so it can never freeze the loop.
		int tracked = _supManagedPid;
		if (tracked > 0) { SupervisorKillPid(tracked); }
		RunBounded(delegate
		{
			int me = Environment.ProcessId;
			Process[] all = ProgramFile.Running();
			foreach (Process p in all)
			{
				try { if (p.Id != me && p.SessionId == OwnSession && !ToolRun.Is(p.Id)) { p.Kill(); } } catch { }
				try { p.Dispose(); } catch { }
			}
		}, 5000);
	}

	// Run an action on a background thread and wait at most ms for it. If it does not finish (e.g. a boot-stalled
	// process enumeration) we abandon it and move on — the supervisor loop must never wedge on a single hung call.
	private static void RunBounded(Action a, int ms)
	{
		try
		{
			Thread t = new Thread(delegate () { try { a(); } catch { } })
			{
				IsBackground = true
			};
			t.Start();
			t.Join(ms);
		}
		catch { }
	}

	// Hang-proof liveness for ONE pid: a plain OpenProcess + zero-timeout wait, never enumerates the process table.
	private static bool SupervisorPidAlive(int pid)
	{
		if (pid <= 0) { return false; }
		nint h = OpenProcess(0x00100000u /*SYNCHRONIZE*/, inherit: false, (uint)pid);
		if (h == IntPtr.Zero) { return false; }
		try { return WaitForSingleObject(h, 0u) == 0x00000102u; /*WAIT_TIMEOUT => still running*/ }
		finally { CloseHandle(h); }
	}

	// Hang-proof kill of ONE pid.
	private static void SupervisorKillPid(int pid)
	{
		if (pid <= 0) { return; }
		nint h = OpenProcess(0x0001u /*PROCESS_TERMINATE*/, inherit: false, (uint)pid);
		if (h == IntPtr.Zero) { return; }
		try { TerminateProcess(h, 1u); } catch { } finally { CloseHandle(h); }
	}

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern nint OpenProcess(uint access, bool inherit, uint pid);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool TerminateProcess(nint h, uint exitCode);

	[DllImport("kernel32.dll")]
	private static extern uint WaitForSingleObject(nint h, uint ms);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool CloseHandle(nint h);

	// A clean-exit marker is only honored if written DURING this watchdog session (mtime >= wdStart). A marker left
	// from a PREVIOUS boot's shutdown (a user Restart whose next-boot shell wedged before deleting it) is STALE:
	// ignore + delete it, so it can never make the watchdog stand down and abandon a wedged boot shell.
	private static readonly System.DateTime ClockAtStart = System.DateTime.UtcNow;

	private static readonly long TickAtStart = Environment.TickCount64;

	private static bool CleanExitInProgress(System.DateTime wdStart)
	{
		try
		{
			if (!File.Exists(CleanExitMarkerPath)) { return false; }
			System.TimeSpan moved = Heartbeat.Moved(ClockAtStart, TickAtStart);
			if (File.GetLastWriteTimeUtc(CleanExitMarkerPath) >= (moved < System.TimeSpan.Zero ? wdStart + moved : wdStart)) { return true; }   // (the clock was set back: later is earlier)
			try { File.Delete(CleanExitMarkerPath); } catch { }
			return false;
		}
		catch { return false; }
	}

	private void RunWatchdog(string? pidArg)
	{
		System.DateTime wdStart = System.DateTime.UtcNow;
		try
		{
			if (int.TryParse(pidArg, out var pid) && pid > 0)
			{
				try
				{
					using Process parent = Process.GetProcessById(pid);
					// Poll instead of a plain WaitForExit so we also catch a FROZEN (not just crashed) shell.
						while (!parent.WaitForExit(WatchdogPollMs))
						{
							if (parent.HasExited || CleanExitInProgress(wdStart))
							{
								continue;
							}
							long beatTicks = ReadHeartbeat();
							System.DateTime nowUtc = System.DateTime.UtcNow;
							bool freshBeat = false;
							double staleMs = double.MaxValue;
							if (beatTicks > 0L)
							{
								System.DateTime beat;
								try { beat = new System.DateTime(beatTicks, System.DateTimeKind.Utc); }
								catch { beat = System.DateTime.MinValue; }
								freshBeat = beat > wdStart;
								staleMs = (nowUtc - beat).TotalMilliseconds;
							}
							if (freshBeat && staleMs < (double)HeartbeatHangThresholdMs)
							{
								continue;
							}
							bool osConfirmsHung = IsShellWindowHung(parent);
							if (!freshBeat)
							{
								if (!osConfirmsHung && (nowUtc - wdStart).TotalMilliseconds < (double)StartupGraceMs)
								{
									continue;
								}
							}
							else
							{
								// A fresh beat that went stale while the window still RESPONDS = a busy/starved UI timer,
								// NOT a freeze Ã¢â‚¬â€ never kill it (that was false-killing healthy shells). Recover a
								// fresh-then-stale shell only when the OS confirms the window is actually hung.
								if (!osConfirmsHung)
								{
									continue;
								}
							}
							Logger.Log($"Watchdog: recovering shell (osHung={osConfirmsHung}, freshBeat={freshBeat}, staleMs={(long)staleMs}, wdAgeMs={(long)(nowUtc - wdStart).TotalMilliseconds}) - kill + relaunch");
							NoticesSwitch.Back();
							try { parent.Kill(); } catch { }
							try { parent.WaitForExit(5000); } catch { }
							NoticesSwitch.BackAfter();
							break;
							}
					}
					catch
				{
				}
			}
			ShellSupervisor.RecoverAfterOurExit();
			try
			{
				if (!CleanExitInProgress(wdStart) && RelaunchAllowed())
				{
					NoteRelaunch();
					Process.Start(new ProcessStartInfo(ProgramFile.Here, "--autostart --healed")
					{
						UseShellExecute = false,
						CreateNoWindow = true
					});
					Logger.Log("Watchdog: shell exited unexpectedly - relaunched (--autostart --healed)");
				}
				else if (CleanExitInProgress(wdStart))
				{
					Logger.Log("Watchdog: clean exit - not relaunching");
				}
				else
				{
					Logger.Log("Watchdog: relaunch anti-loop tripped (>=3 in 5min) - standing down, native shell left in place");
					DesktopFrame.PutBack();
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Watchdog relaunch failed: " + ex.Message);
			}
		}
		catch
		{
		}
		finally
		{
			Shutdown();
		}
	}

	private static bool RelaunchAllowed()
	{
		try
		{
			if (!File.Exists(RelaunchStampPath))
			{
				return true;
			}
			DateTime cutoff = DateTime.Now.AddMinutes(-5.0);
			int recent = 0;
			string[] array = File.ReadAllLines(RelaunchStampPath);
			foreach (string line in array)
			{
				if (DateTime.TryParse(line, out var t) && t > cutoff)
				{
					recent++;
				}
			}
			return recent < 3;
		}
		catch
		{
			return true;
		}
	}

	private static void NoteRelaunch()
	{
		try
		{
			DateTime cutoff = DateTime.Now.AddMinutes(-5.0);
			List<string> kept = new List<string>();
			if (File.Exists(RelaunchStampPath))
			{
				string[] array = File.ReadAllLines(RelaunchStampPath);
				foreach (string line in array)
				{
					if (DateTime.TryParse(line, out var t) && t > cutoff)
					{
						kept.Add(line);
					}
				}
			}
			kept.Add(DateTime.Now.ToString("o"));
			Directory.CreateDirectory(Path.GetDirectoryName(RelaunchStampPath));
			File.WriteAllLines(RelaunchStampPath, kept);
		}
		catch
		{
		}
	}

	// Count of unhealthy boots within the rolling 15-min window. Same shape as RelaunchAllowed.
	private static int UnhealthyBootCount()
	{
		try
		{
			if (!File.Exists(UnhealthyBootStampPath))
			{
				return 0;
			}
			DateTime cutoff = DateTime.Now.AddMinutes(0.0 - UnhealthyBootWindowMinutes);
			int recent = 0;
			string[] array = File.ReadAllLines(UnhealthyBootStampPath);
			foreach (string line in array)
			{
				if (DateTime.TryParse(line, out var t) && t > cutoff)
				{
					recent++;
				}
			}
			return recent;
		}
		catch
		{
			return 0;
		}
	}

	private static void NoteUnhealthyBoot()
	{
		try
		{
			DateTime cutoff = DateTime.Now.AddMinutes(0.0 - UnhealthyBootWindowMinutes);
			List<string> kept = new List<string>();
			if (File.Exists(UnhealthyBootStampPath))
			{
				string[] array = File.ReadAllLines(UnhealthyBootStampPath);
				foreach (string line in array)
				{
					if (DateTime.TryParse(line, out var t) && t > cutoff)
					{
						kept.Add(line);
					}
				}
			}
			kept.Add(DateTime.Now.ToString("o"));
			Directory.CreateDirectory(Path.GetDirectoryName(UnhealthyBootStampPath));
			File.WriteAllLines(UnhealthyBootStampPath, kept);
		}
		catch
		{
		}
	}

	// Cleared after ~90s of sustained health so a one-off bad boot can never keep the shell stuck in safe mode.
	internal static void ClearUnhealthyBoots()
	{
		try
		{
			if (File.Exists(UnhealthyBootStampPath))
			{
				File.Delete(UnhealthyBootStampPath);
			}
		}
		catch
		{
		}
	}

	private static bool _secondaryPopupRenderHooked;

	[StructLayout(LayoutKind.Sequential)]
	private struct MONITORINFO
	{
		public int cbSize;

		public int MonitorLeft, MonitorTop, MonitorRight, MonitorBottom;

		public int WorkLeft, WorkTop, WorkRight, WorkBottom;

		public uint dwFlags;
	}

	[DllImport("user32.dll")]
	private static extern nint MonitorFromWindow(nint hwnd, uint flags);

	[DllImport("user32.dll")]
	private static extern bool GetMonitorInfo(nint hMonitor, ref MONITORINFO mi);

	// Lighter rendering: the process renders in software, so no Direct3D device exists unless Metro Start shows, see RenderDevice
	// (about 88 MB less private memory and 1570 fewer handles, and the GPU memory the device holds). Read once at start, before
	// the first window.
	internal static bool ProcessSoftwareRendering { get; private set; }

	internal static void ApplyProcessRenderMode(AppSettings s)
	{
		try
		{
			if (s != null && s.ProcessSoftwareRender)
			{
				RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
				ProcessSoftwareRendering = true;
				Logger.Log("Lighter rendering: software, no Direct3D device unless Metro Start shows");
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Lighter rendering could not be set: " + ex.Message);
		}
	}

	// Tooltips and context menus are their own HwndSources: one drawn in hardware on a secondary monitor would create
	// that monitor's Direct3D device for the rest of the session, so they render in software there (as the bars do).
	private static void HookSecondaryMonitorPopupRendering()
	{
		if (_secondaryPopupRenderHooked)
		{
			return;
		}
		_secondaryPopupRenderHooked = true;
		RoutedEventHandler handler = OnPopupControlOpened;
		EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ToolTip), System.Windows.Controls.ToolTip.OpenedEvent, handler);
		EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ContextMenu), System.Windows.Controls.ContextMenu.OpenedEvent, handler);
	}

	// Opened fires right after the popup window is built (at its target's monitor) and before its first frame.
	private static void OnPopupControlOpened(object sender, RoutedEventArgs e)
	{
		try
		{
			if (sender is Visual visual && PresentationSource.FromVisual(visual) is System.Windows.Interop.HwndSource hs && !hs.IsDisposed)
			{
				System.Windows.Interop.HwndTarget target = hs.CompositionTarget;
				if (target != null)
				{
					RenderDevice.Small(target);
				}
				if (target != null && target.RenderMode != System.Windows.Interop.RenderMode.SoftwareOnly
					&& IsOnSecondaryMonitor(hs.Handle) && SettingsStore.FastSnapshot.SecondaryMonitorSoftwareRender)
				{
					target.RenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
				}
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Popup software render: " + ex.Message);
		}
	}

	private static bool IsOnSecondaryMonitor(nint hwnd)
	{
		nint monitor = MonitorFromWindow(hwnd, 2u);   // MONITOR_DEFAULTTONEAREST
		MONITORINFO mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
		return monitor != 0 && GetMonitorInfo(monitor, ref mi) && (mi.dwFlags & 1u) == 0;   // not MONITORINFOF_PRIMARY
	}

	// What the supervisor process needs on its UI thread. WPF would call Shutdown() on every WM_QUERYENDSESSION (even one
	// that is then cancelled); the guard answers the query itself so the supervisor's dispatcher survives a cancelled logoff.
	// See WpfSessionGuard. It needs nothing from the application's resources.
	internal bool PrepareSupervisorProcess(out string guardDetail)
	{
		ShutdownMode = ShutdownMode.OnExplicitShutdown;
		guardDetail = "";
		try
		{
			if (!WpfSessionGuard.TryInstall(this, out guardDetail))
			{
				Logger.Log("[forensics:supervisor] WPF end-session guard unavailable: " + guardDetail);
				return false;
			}
			return true;
		}
		catch (Exception ex)
		{
			guardDetail = ex.Message;
			return false;
		}
	}

	public App()
	{
		BootTimeline.Mark("app ctor");
	}

	// Only what decides which process this is. The shell's start is a 17 KB method with hundreds of eager R2R fixups, all resolved
	// before its first line runs (WinForms among them), so the supervisor must never enter it.
	protected override void OnStartup(StartupEventArgs e)
	{
		BootTimeline.Mark("OnStartup first line");
		base.OnStartup(e);
		if (Array.IndexOf(e.Args, "--leansupervisortest") >= 0)
		{
			StartLeanSupervisorTest(e.Args);
			return;
		}
		if (Array.IndexOf(e.Args, "--supervisor") >= 0)
		{
			StartSupervisorMode();
			return;
		}
		if (ToolRun.On)
		{
			ToolRun.Start(this, e.Args);
			return;
		}
		OnShellStartup(e);
	}

	// The supervisor's route without the supervisor: read-only, nothing launched, no mutex, its own deadline, self-exit.
	[MethodImpl(MethodImplOptions.NoInlining)]
	private void StartLeanSupervisorTest(string[] args)
	{
		SettingsStore.ReadOnlyDiagnostics = true;
		PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
		LeanSupervisorDiagnostics.Begin(this, args);
	}

	// The logon Task launches "--supervisor": a tiny, UI-less, COM-less process that keeps a HEALTHY shell running (launch,
	// verify a fresh heartbeat, retry until healthy, monitor). This is the definitive cure for the boot-wedge: a shell that fails
	// to come up is simply relaunched until one does. It runs on its own thread so this dispatcher keeps pumping: a blocked UI
	// thread left the process's hidden windows hung, stalling every non-SMTO_ABORTIFHUNG broadcast. Program.Main brings it
	// here without App.InitializeComponent: nothing it uses reads the application's resources.
	[MethodImpl(MethodImplOptions.NoInlining)]
	private void StartSupervisorMode()
	{
		BootTimeline.SetRole("supervisor");
		PrepareSupervisorProcess(out _);
		new Thread(RunSupervisor) { IsBackground = false, Name = "Supervisor" }.Start();
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private void OnShellStartup(StartupEventArgs e)
	{
		//IL_1adb: Unknown result type (might be due to invalid IL or missing references)
		//IL_1ae0: Unknown result type (might be due to invalid IL or missing references)
		//IL_1af7: Expected O, but got Unknown
		//IL_1517: Unknown result type (might be due to invalid IL or missing references)
		//IL_151c: Unknown result type (might be due to invalid IL or missing references)
		//IL_1522: Expected O, but got Unknown
		//IL_2e99: Unknown result type (might be due to invalid IL or missing references)
		//IL_2e9e: Unknown result type (might be due to invalid IL or missing references)
		//IL_2eb5: Expected O, but got Unknown
		//IL_2eda: Unknown result type (might be due to invalid IL or missing references)
		//IL_2ee4: Expected O, but got Unknown
		//IL_2ef2: Unknown result type (might be due to invalid IL or missing references)
		//IL_2efc: Expected O, but got Unknown
		//IL_2f0a: Unknown result type (might be due to invalid IL or missing references)
		//IL_2f14: Expected O, but got Unknown
		//IL_2f22: Unknown result type (might be due to invalid IL or missing references)
		//IL_2f2c: Expected O, but got Unknown
		//IL_2fed: Unknown result type (might be due to invalid IL or missing references)
		//IL_2ff2: Unknown result type (might be due to invalid IL or missing references)
		//IL_3009: Expected O, but got Unknown
		// Single light/dark authority: arm the OS preference hook and paint the semantic brush tokens before any
		// window is shown, so the whole shell (menus, controls, tooltips, dialogs) opens in the correct theme.
		try { ShellTheme.Initialize(); ShellTheme.ApplyResourceTokens(); } catch (Exception themeEx) { Logger.Log("ShellTheme init failed: " + themeEx.Message); }
		BootTimeline.Mark("after ShellTheme");
		if (e.Args.Contains("--metro-integration-test"))
		{
			SettingsStore.ReadOnlyDiagnostics = true;
			MetroIntegrationProbe.Begin(this);
			return;
		}
		if (e.Args.Contains("--place-search-test"))
		{
			SettingsStore.ReadOnlyDiagnostics = true;
			MetroPlaceSearchProbe.Begin(this);
			return;
		}
		if (e.Args.Contains("--launch-probe"))
		{
			Shutdown();
			return;
		}
		if (e.Args.Contains("--taskbar-lifecycle-probe"))
		{
			ShutdownMode = ShutdownMode.OnMainWindowClose;
			Window probe = new Window
			{
				Title = "Win81Layer Taskbar Lifecycle Probe",
				WindowStyle = WindowStyle.SingleBorderWindow,
				ResizeMode = ResizeMode.CanResize,
				ShowInTaskbar = true,
				Width = 640.0,
				Height = 420.0,
				WindowStartupLocation = WindowStartupLocation.CenterScreen,
				Background = System.Windows.Media.Brushes.White
			};
			MainWindow = probe;
			probe.Show();
			probe.Activate();
			return;
		}
		if (e.Args.Contains("--fullscreen-probe"))
		{
			// Separate-process, dependency-free fullscreen fixture used by TaskbarRuntimeDiagnostics.
			// The parent positions this HWND in physical pixels and closes it after the round trip.
			ShutdownMode = ShutdownMode.OnMainWindowClose;
			Window probe = new Window
			{
				Title = "Win81Layer Fullscreen QA Probe",
				WindowStyle = WindowStyle.None,
				ResizeMode = ResizeMode.NoResize,
				ShowInTaskbar = true,
				Topmost = true,
				Width = 320.0,
				Height = 200.0,
				Background = System.Windows.Media.Brushes.Black
			};
			MainWindow = probe;
			probe.Show();
			probe.Activate();
			return;
		}
		if (e.Args.Contains("--contextmenutest") || e.Args.Contains("--starttransitiontest") || e.Args.Contains("--taskbar-runtime-test") || e.Args.Contains("--taskbar-lifecycle-test") || e.Args.Contains("--uxpaneltest") || e.Args.Contains("--compositionqueuetest") || e.Args.Contains("--launchperformancetest") || e.Args.Contains("--switcher-edge-test") || e.Args.Contains("--clock-calendar-test") || e.Args.Contains("--sound-flyout-test") || e.Args.Contains("--network-flyout-test") || e.Args.Contains("--action-center-test") || e.Args.Contains("--directional-arrow-test") || e.Args.Contains("--weathertiletest") || e.Args.Contains("--metrotiletest") || e.Args.Contains("--flagtest") || e.Args.Contains("--win7starttest"))
		{
			SettingsStore.ReadOnlyDiagnostics = true;
		}
		if (e.Args.Contains("--switcher-edge-test"))
		{
			SwitcherEdgeDiagnostics.Begin(this);
			return;
		}
		if (e.Args.Contains("--toasttest"))
		{
			// The launcher no longer shows toasts of its own. Old scripts may still pass this switch: exit instead of
			// falling through to a real shell start.
			SettingsStore.ReadOnlyDiagnostics = true;
			PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
			Shutdown(2);
			return;
		}
		if (e.Args.Contains("--looktest"))
		{
			// Offscreen pictures of the current look. Read-only, exactly like --seasonaltest.
			SettingsStore.ReadOnlyDiagnostics = true;
			PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
			SeasonalDiagnostics.BeginLook(this, e.Args);
			return;
		}
		if (e.Args.Contains("--widgettest"))
		{
			// Offscreen pictures and checks of the cards for the desktop. Read-only, exactly like --looktest.
			SettingsStore.ReadOnlyDiagnostics = true;
			PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
			SeasonalDiagnostics.BeginWidgets(this, e.Args);
			return;
		}
		if (e.Args.Contains("--slipstreamtest"))
		{
			// Checks of Slipstream, the light mode and the Activity window. Read-only, like --looktest; it changes only programs
			// it started itself.
			SettingsStore.ReadOnlyDiagnostics = true;
			PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
			SeasonalDiagnostics.BeginSlipstream(this, e.Args);
			return;
		}
		if (e.Args.Contains("--activitytest"))
		{
			// Checks of the readings and pages of the Activity window, off the screens. Read-only, like --slipstreamtest; it
			// ends, suspends and takes files only from programs it started itself.
			SettingsStore.ReadOnlyDiagnostics = true;
			PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
			SeasonalDiagnostics.BeginActivity(this, e.Args);
			return;
		}
		if (e.Args.Contains("--speakerstest"))
		{
			// Checks of the speakers' profiles on made outputs, and pictures. Read-only, like --looktest.
			SettingsStore.ReadOnlyDiagnostics = true;
			PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
			SeasonalDiagnostics.BeginSpeakers(this, e.Args);
			return;
		}
		if (e.Args.Contains("--findtest"))
		{
			// Checks of the search in file names, and pictures of Quick Search. Read-only, like --looktest.
			SettingsStore.ReadOnlyDiagnostics = true;
			PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
			int at = Array.IndexOf(e.Args, "--findtest");
			int code = 1;
			try { code = FindDiagnostics.Run(e.Args[at + 1], e.Args.Skip(at + 2).ToArray()); }
			catch (Exception ex) { System.IO.File.WriteAllText(System.IO.Path.Combine(e.Args[at + 1], "error.txt"), "FAIL " + ex); }
			Shutdown(code);
			return;
		}
		if (e.Args.Contains("--filestest"))
		{
			// Checks and pictures of the launcher's own windows of files, on files made for it. Read-only, like --looktest.
			SettingsStore.ReadOnlyDiagnostics = true;
			PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
			FilesDiagnostics.Begin(this, e.Args);
			return;
		}
		if (e.Args.Contains("--appstest"))
		{
			// Checks and pictures of the launcher's small programs. Read-only, like --looktest.
			SettingsStore.ReadOnlyDiagnostics = true;
			PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
			AppsDiagnostics.Begin(this, e.Args);
			return;
		}
		if (e.Args.Contains("--modestest"))
		{
			// The modes and the evening light, on screens and with hands that are not real. Read-only, like --looktest.
			SettingsStore.ReadOnlyDiagnostics = true;
			PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
			ModesDiagnostics.Begin(this, e.Args);
			return;
		}
		if (e.Args.Contains("--mactest"))
		{
			// Offscreen pictures of the menu bar and the dock, and the macOS style profile. Read-only, like --looktest.
			SettingsStore.ReadOnlyDiagnostics = true;
			PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
			SeasonalDiagnostics.BeginMac(this, e.Args);
			return;
		}
		if (e.Args.Contains("--seasonaltest"))
		{
			// Offscreen QA of the seasonal presets. Read-only: settings/state writes throw and the desktop wallpaper
			// setters refuse to run, so it never reaches the startup path, the tray, the hooks or ResumeAll.
			SettingsStore.ReadOnlyDiagnostics = true;
			PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
			SeasonalDiagnostics.Begin(this, e.Args);
			return;
		}
		if (e.Args.Contains("--traytest"))
		{
			// Offscreen QA of the tray protocol, the tray table and the no-hang guarantees. Read-only: it never registers
			// a Shell_TrayWnd, never sends anything to a window it did not create, and writes results into the given
			// folder only.
			SettingsStore.ReadOnlyDiagnostics = true;
			PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
			TrayDiagnostics.Begin(this, e.Args);
			return;
		}
		if (e.Args.Contains("--pchubtest") || e.Args.Contains("--pcsettingstest"))
		{
			// Offscreen QA of the PC Settings hub. Read-only: a fake settings world records every would-be change,
			// settings and state writes throw, windows stay offscreen and are never activated, and it never creates a
			// taskbar, tray host, hook, supervisor or watchdog. Its own 180 s deadline; exits by itself (0 pass, 1 fail,
			// 2 bad arguments or refused folder, 3 deadline). --pcsettingstest is the retired name and needs a folder.
			SettingsStore.ReadOnlyDiagnostics = true;
			PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
			PcHubDiagnostics.Begin(this, e.Args);
			return;
		}
		if (e.Args.Contains("--cursortest"))
		{
			// Offscreen QA of the Alchemy pointers. Read-only: the pointer engine is driven against an in-memory
			// registry, files are drawn into the given folder only, and every real registry or state write throws.
			SettingsStore.ReadOnlyDiagnostics = true;
			PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
			CursorDiagnostics.Begin(this, e.Args);
			return;
		}
		if (e.Args.Contains("--pinsynctest"))
		{
			// Offscreen QA of the native pin sync. Read-only: settings and state writes throw, the native stores are only
			// read, every change is replayed against a fixture registry key (volatile, deleted afterwards), fixture
			// shortcuts and fixture start2.bin files in the given folder, an in-memory launcher and an in-memory
			// snapshot. It never creates a taskbar, tray host, hook, supervisor or watchdog and exits by itself.
			SettingsStore.ReadOnlyDiagnostics = true;
			PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
			NativePinSyncDiagnostics.Begin(this, e.Args);
			return;
		}
		if (e.Args.Contains("--perfprobe"))
		{
			// Offscreen performance probe. Read-only and isolated: settings and state writes throw, every window stays
			// offscreen and is never activated, and it never creates a taskbar, tray host, hook, supervisor or watchdog,
			// never touches native hosts, and exits by itself. Results go into the given folder only.
			SettingsStore.ReadOnlyDiagnostics = true;
			PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
			PerfProbe.Active = true;
			PerfProbeDiagnostics.Begin(this, e.Args);
			return;
		}
		if (e.Args.Contains("--bootcovertest"))
		{
			// Offscreen QA of the boot cover. Read-only: settings and state writes throw, the assets go to the given folder
			// only, the task is checked as text and never registered, and the real ready event is never touched. The only
			// process it starts is the stub with its test flags (a dry run or a far off-screen rect, its own event, its own
			// folder), each ended by pid. It never starts a tray host, hook, supervisor or watchdog. Exits by itself.
			SettingsStore.ReadOnlyDiagnostics = true;
			PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
			BootCoverDiagnostics.Begin(this, e.Args);
			return;
		}
		if (e.Args.Contains("--exitforensicstest"))
		{
			// Offscreen QA of the exit forensics and the session-end resilience. Read-only: settings and state writes
			// throw, the last-breath records go to a fixture folder inside the given folder, every window it creates is
			// its own (offscreen, never activated), the only processes it starts are cmd.exe / PING.EXE children it ends by pid,
			// and it never creates a taskbar, tray host, hook, supervisor or watchdog. Exits by itself.
			SettingsStore.ReadOnlyDiagnostics = true;
			PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
			ExitForensicsDiagnostics.Begin(this, e.Args);
			return;
		}
		// A shell started BY the supervisor is "managed" Ã¢â‚¬â€ it must NOT spawn its own watchdog (the supervisor is the
		// single monitor); double-monitoring would fight over kill/relaunch.
		_managed = e.Args.Contains("--managed");
		_safeMode = e.Args.Contains("--safe-mode");
		SafeMode = _safeMode;
		if (_safeMode) { Logger.Log("[safe-mode] booting with CORE surfaces only (taskbar + Start); composition/charms/tray-host/live-tiles/snap disabled."); }
		if (_managed)
		{
			try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.AboveNormal; } catch { }
		}
		int wdIdx = Array.IndexOf(e.Args, "--watchdog");
		if (wdIdx >= 0)
		{
			RunWatchdog((wdIdx + 1 < e.Args.Length) ? e.Args[wdIdx + 1] : null);
			return;
		}
		if (e.Args.Contains("--revert-icons"))
		{
			try
			{
				SystemIcons81.Restore();
				Logger.Log("[qa] --revert-icons done");
			}
			catch (Exception value)
			{
				Logger.Log($"[qa] --revert-icons failed: {value}");
			}
			Shutdown();
			return;
		}
		Logger.Log("=== Startup ===");
		BootTimeline.SetRole("shell");
		BootTimeline.Mark("=== Startup ===");
		bool experimentAudit = e.Args.Contains("--experiments-audit");
		bool persistenceSelfTest = e.Args.Contains("--persistence-selftest");
		bool persistenceMigrate = e.Args.Contains("--persistence-migrate");
		bool persistenceVerify = e.Args.Contains("--persistence-verify");
		bool persistenceExpect = e.Args.Contains("--persistence-expect");
		bool ensureLogonTask = e.Args.Contains("--ensure-logon-task");
		bool appLaunchTest = e.Args.Contains("--app-launch-test");
		bool restoreNativeShell = e.Args.Contains("--restore-native-shell");
		bool putAllBack = e.Args.Contains(PutAllBack.Switch);
		bool shellProfileSelfTest = e.Args.Contains("--shell-profile-selftest");
		bool shellProfileStatus = e.Args.Contains("--shell-profile-status");
		bool shellProfileApply = e.Args.Contains("--shell-profile-apply");
		bool shellProfileRestorePrevious = e.Args.Contains("--shell-profile-restore-previous");
		bool pcSettingsTest = e.Args.Contains("--pcsettingstest");
		bool iconTest = e.Args.Contains("--icontest");
		bool trayDump = e.Args.Contains("--traydump");
		bool uxPanelTest = e.Args.Contains("--uxpaneltest");
		bool compositionQueueTest = e.Args.Contains("--compositionqueuetest");
		bool dwmBlurGlassPolicyTest = e.Args.Contains("--dwmblurglasstest");
		bool dwmBlurGlassDetach = e.Args.Contains("--dwmblurglassdetach");
		bool contextMenuTest = e.Args.Contains("--contextmenutest");
		bool startTransitionTest = e.Args.Contains("--starttransitiontest");
		bool taskbarLayoutSelfTest = e.Args.Contains("--taskbar-layout-selftest");
		bool taskbarRuntimeTest = e.Args.Contains("--taskbar-runtime-test");
		bool launchPerformanceTest = e.Args.Contains("--launchperformancetest");
		bool clockCalendarTest = e.Args.Contains("--clock-calendar-test");
		bool soundFlyoutTest = e.Args.Contains("--sound-flyout-test");
		bool networkFlyoutTest = e.Args.Contains("--network-flyout-test");
		bool actionCenterTest = e.Args.Contains("--action-center-test");
		bool directionalArrowTest = e.Args.Contains("--directional-arrow-test");
		bool trayIconTest = e.Args.Contains("--trayicontest");
		bool weatherTileTest = e.Args.Contains("--weathertiletest") || e.Args.Contains("--metrotiletest");
		bool pinDropTest = e.Args.Contains("--pindroptest");
		bool seasonalRestore = e.Args.Contains("--seasonal-restore");
		bool iconSet = e.Args.Contains("--icon-set");
		bool soundSet = e.Args.Contains("--sound-set");
		bool speakers = e.Args.Contains("--speakers");
		bool persistenceCli = persistenceSelfTest || persistenceMigrate || persistenceVerify || persistenceExpect || ensureLogonTask || appLaunchTest || restoreNativeShell || putAllBack || shellProfileSelfTest || shellProfileStatus || shellProfileApply || shellProfileRestorePrevious || taskbarLayoutSelfTest || seasonalRestore || iconSet || soundSet || speakers;
		// Safety net: unconditionally resume any native host a PRIOR unclean exit may have left suspended (no-op if none).
		// Skip for mutex-free diagnostic CLIs: they must not resume hosts intentionally suspended by the live shell.
		// The isolated taskbar runtime test replaces the live shell, so it must recover stale suspension first.
		if (!e.Args.Contains("--dwmdiag") && !e.Args.Contains("--dwmperf") && !e.Args.Contains("--flagtest") && !e.Args.Contains("--win7starttest") && !experimentAudit && !persistenceCli && !pcSettingsTest && !iconTest && !trayDump && !uxPanelTest && !compositionQueueTest && !dwmBlurGlassPolicyTest && !dwmBlurGlassDetach && !contextMenuTest && !startTransitionTest && !launchPerformanceTest && !clockCalendarTest && !soundFlyoutTest && !networkFlyoutTest && !actionCenterTest && !directionalArrowTest && !trayIconTest && !weatherTileTest && !pinDropTest)
		{
			try { NativeShell.ResumeAll(); } catch { }
			BootTimeline.Mark("ResumeAll");
		}
		if (pinDropTest)
		{
			try
			{
				int pdi = Array.IndexOf(e.Args, "--pindroptest");
				string arg = ((pdi >= 0 && pdi + 1 < e.Args.Length) ? e.Args[pdi + 1] : "");
				PinnedApp resolved = ShellDropResolver.ResolveParsingName(arg);
				List<PinnedApp> current = TaskbarPins.Load();
				// Must mirror TaskbarWindow.SamePinIdentity exactly: exe + arguments + AUMID. Comparing the exe alone
				// would report a false "already pinned" for shortcuts that share an exe but differ in arguments
				// (e.g. a web app vs plain Chrome): the very bug this hook exists to catch.
				bool already = resolved != null && current.Any((PinnedApp p) =>
					string.Equals(p.ExePath ?? p.LaunchPath, resolved.ExePath ?? resolved.LaunchPath, StringComparison.OrdinalIgnoreCase)
					&& string.Equals(p.Args ?? "", resolved.Args ?? "", StringComparison.OrdinalIgnoreCase)
					&& string.Equals(p.Aumid ?? "", resolved.Aumid ?? "", StringComparison.OrdinalIgnoreCase));
				string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "qa");
				Directory.CreateDirectory(dir);
				string json = System.Text.Json.JsonSerializer.Serialize(new
				{
					arg,
					resolved = (resolved == null) ? null : new { resolved.Name, resolved.LaunchPath, resolved.ExePath, resolved.Aumid, resolved.Args },
					wouldPin = (resolved != null && !already),
					alreadyPinned = already
				}, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
				File.WriteAllText(Path.Combine(dir, "pindroptest.json"), json);
				Logger.Log("[pindroptest] " + json);
			}
			catch (Exception ex) { Logger.Log("[pindroptest] failed: " + ex); }
			Shutdown();
			return;
		}
		if (contextMenuTest)
		{
			ContextMenuDiagnostics.Begin(this);
			return;
		}
		if (startTransitionTest)
		{
			StartTransitionDiagnostics.Begin(this);
			return;
		}
		if (launchPerformanceTest)
		{
			LaunchPerformanceDiagnostics.Begin(this);
			return;
		}
		if (clockCalendarTest)
		{
			ClockCalendarDiagnostics.Begin(this, e.Args);
			return;
		}
		if (soundFlyoutTest)
		{
			SoundFlyoutDiagnostics.Begin(this, e.Args);
			return;
		}
		if (networkFlyoutTest)
		{
			NetworkFlyoutDiagnostics.Begin(this);
			return;
		}
		if (actionCenterTest)
		{
			ActionCenterDiagnostics.Begin(this, e.Args);
			return;
		}
		if (directionalArrowTest)
		{
			DirectionalArrow81Diagnostics.Begin(this);
			return;
		}
		if (trayIconTest)
		{
			TrayIconProbe.Begin(this);
			return;
		}
		if (weatherTileTest)
		{
			if (e.Args.Contains("--metrotiletest")) MetroTileProbe.Begin(this);
			else WeatherTileProbe.Begin(this);
			return;
		}
		if (experimentAudit)
		{
			try { ExperimentRegistry.WriteAuditReport(); }
			catch (Exception ex) { Logger.Log("[experiments-audit] failed: " + ex); }
			Shutdown();
			return;
		}
		if (persistenceCli)
		{
			try
			{
				if (taskbarLayoutSelfTest)
				{
					TaskbarDiagnostics.RunLayoutSelfTest();
				}
				else if (shellProfileSelfTest)
				{
					ShellProfileDiagnostics.RunSelfTest();
				}
				else if (shellProfileStatus)
				{
					ShellProfileDiagnostics.WriteStatus();
				}
				else if (shellProfileApply)
				{
					int profileIndex = Array.IndexOf(e.Args, "--shell-profile-apply");
					if (profileIndex < 0 || profileIndex + 1 >= e.Args.Length)
					{
						throw new ArgumentException("--shell-profile-apply requires windows81, windows7, macos, or native.");
					}
					ShellProfileApplyResult applied = ShellProfileManager.Apply(e.Args[profileIndex + 1]);
					if (!applied.Success)
					{
						throw new InvalidOperationException(applied.Message);
					}
					ShellProfileDiagnostics.WriteStatus();
				}
				else if (shellProfileRestorePrevious)
				{
					ShellProfileApplyResult restored = ShellProfileManager.RestorePrevious();
					if (!restored.Success)
					{
						throw new InvalidOperationException(restored.Message);
					}
					ShellProfileDiagnostics.WriteStatus();
				}
				else if (persistenceSelfTest)
				{
					PersistenceDiagnostics.RunSelfTest();
				}
				else if (seasonalRestore)
				{
					// Rescue path: restore the normal (non-seasonal) look, then ask the running shell to repaint.
					SeasonalResult normal = SeasonalTheme.ApplyBlocking(SeasonalTheme.Normal);
					ShellProfileChangeSignal.Set();
					if (!normal.Success)
					{
						throw new InvalidOperationException(normal.Message);
					}
					Logger.Log("Seasonal: normal look restored by maintenance command: " + normal.Message);
				}
				else if (iconSet)
				{
					// original, 81 or the name of a set in mods\icons; the running shell puts it on, as after a click.
					IconSets.ChooseFromOutside(e.Args.SkipWhile(a => a != "--icon-set").Skip(1).FirstOrDefault(), e.Args.SkipWhile(a => a != "--desktop-folders").Skip(1).FirstOrDefault());
				}
				else if (soundSet)
				{
					// original, 81 or the name of a set in mods\sounds
					SoundSets.ChooseFromOutside(e.Args.SkipWhile(a => a != "--sound-set").Skip(1).FirstOrDefault());
				}
				else if (speakers)
				{
					// on, off, status, music, movies, restore; round <file> tries them all and leaves everything as it was
					string[] said = e.Args.SkipWhile(a => a != "--speakers").Skip(1).ToArray();
					if (said.FirstOrDefault() == "round" && said.Length > 1)
					{
						SeasonalDiagnostics.SpeakersRound(said[1], said.Contains("far"));
					}
					else if (said.FirstOrDefault() == "icon" && said.Length > 2)
					{
						Logger.Log("Sound icon: " + SoundIcons.FromOutside(said[1], said[2]));
					}
					else
					{
						SpeakerProfiles.FromOutside(said.FirstOrDefault());
					}
				}
				else if (putAllBack)
				{
					if (!PutAllBack.Run(e.Args.SkipWhile(a => a != PutAllBack.Switch).Skip(1).FirstOrDefault() ?? throw new ArgumentException(PutAllBack.Switch + " requires the file for its report.")))
					{
						throw new InvalidOperationException("Not everything could be put back; the report says what.");
					}
				}
				else if (restoreNativeShell)
				{
					ShellProfileApplyResult recovery = ShellProfileManager.Apply(ShellProfileIds.Native);
					if (!recovery.Success)
					{
						throw new InvalidOperationException(recovery.Message);
					}
					PickerMark.PutBack(all: true);
					FilesOnly.Remove();
					OwnOutside.Leave();
					SnapNative.Follow(false);
					try { DesktopFrame.PutBack(); } catch (Exception exFrame) { Logger.Log("frame on the desktop: " + exFrame.Message); }
					NativeShell.ResumeAll();
					AppBar.ShowNativeTaskbar();
					Logger.Log("Native shell profile committed and explicitly restored by maintenance command.");
				}
				else if (appLaunchTest)
				{
					int testIndex = Array.IndexOf(e.Args, "--app-launch-test");
					if (testIndex < 0 || testIndex + 1 >= e.Args.Length)
					{
						throw new ArgumentException("--app-launch-test requires an AUMID argument.");
					}
					PersistenceDiagnostics.RunPackagedAppLaunchTest(e.Args[testIndex + 1]);
				}
				else if (ensureLogonTask)
				{
					if (!LogonTask.SetEnabled(true) || !LogonTask.IsCanonical())
					{
						throw new InvalidOperationException("Scheduled Task could not be updated to the canonical launcher definition.");
					}
					try { ElevatedToo.Write(LogonTask.CanonicalExe); } catch (Exception ex) { Logger.Log("Names for programs of the administrator: " + ex.Message); }
					// (with UAC on, the shell itself runs without the rights to make the other two)
					if (!BootCoverTask.Sync())
					{
						Logger.Log("The sign-in cover's task was not made; a sign-in goes without it.");
					}
					AppSettings chosen = SettingsStore.Load();
					if (chosen.FullShutDown)
					{
						PowerActions.EnsureFastStartupDisabled();
					}
					SystemIcons81.SyncMachine(chosen);
					PersistenceDiagnostics.WriteVerification("scheduled-task-update");
				}
				else if (persistenceMigrate)
				{
					string profileSource = null;
					int sourceIndex = Array.IndexOf(e.Args, "--profile-source");
					if (sourceIndex >= 0 && sourceIndex + 1 < e.Args.Length)
					{
						profileSource = e.Args[sourceIndex + 1];
					}
					PersistenceDiagnostics.MigrateActiveState(profileSource);
				}
				else if (persistenceExpect)
				{
					PersistenceDiagnostics.WriteRebootExpectation();
				}
				else
				{
					PersistenceDiagnostics.WriteVerification();
				}
			}
			catch (Exception ex)
			{
				Logger.Log("[persistence-cli] failed: " + ex);
				Shutdown(1);
				return;
			}
			Shutdown();
			return;
		}
		ExperimentRegistry.LogCompatibilitySummary();
		if (e.Args.Contains("--dwmdiag"))
		{
			// Phase-0 DWM diagnostics: one baseline (capabilities + system composition timing delta + live-shell process
			// counters), out-of-process, then exit. Runs BEFORE the single-instance mutex so it never disturbs the shell.
			try { string dp = DwmDiagnostics.Baseline(); Logger.Log("[dwmdiag] baseline: " + dp); }
			catch (Exception dex) { Logger.Log("[dwmdiag] failed: " + dex); }
			Shutdown();
			return;
		}
		if (e.Args.Contains("--dwmperf"))
		{
			// Phase-3 frame-timing VALIDATION. Unlike --dwmdiag (windowless → DWM 0x88980090), this creates a REAL
			// composed WPF window so THIS process owns a live composition session, then runs the bounded burst on a
			// background thread (the UI thread keeps pumping frames so the window keeps compositing) and exits. Proves
			// the in-shell tray / PC-Settings capture path returns real frame numbers. Second, mutex-free instance.
			try
			{
				Window probe = new Window
				{
					Width = 240.0,
					Height = 160.0,
					Left = -2400.0,
					Top = -2400.0,
					WindowStyle = WindowStyle.None,
					ShowInTaskbar = false,
					Topmost = false,
					Background = System.Windows.Media.Brushes.CornflowerBlue,
					Title = "dwmperf"
				};
				probe.Loaded += delegate
				{
					nint hh = new System.Windows.Interop.WindowInteropHelper(probe).EnsureHandle();
					System.Threading.Tasks.Task.Run(delegate
					{
						try { string pp = DwmDiagnostics.FrameTimingBurst(hh, 180, 16); Logger.Log("[dwmperf] report: " + pp); }
						catch (Exception pex) { Logger.Log("[dwmperf] burst failed: " + pex); }
						try { ((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate { Shutdown(); }, Array.Empty<object>()); } catch { }
					});
				};
				probe.Show();
				return;   // keep the WPF message loop running; the burst task calls Shutdown when done
			}
			catch (Exception dpx)
			{
				Logger.Log("[dwmperf] setup failed: " + dpx);
				Shutdown();
				return;
			}
		}
		int dumpIdx = Array.IndexOf(e.Args, "--dumpjl");
		if (dumpIdx >= 0 && dumpIdx + 1 < e.Args.Length)
		{
			List<JumpList.Item> items = JumpList.ReadFile(e.Args[dumpIdx + 1], 15);
			Logger.Log($"JL DUMP: {items.Count} items");
			foreach (JumpList.Item it in items)
			{
				Logger.Log("  JL: " + it.Name + "  <=  " + it.Path);
			}
			Shutdown();
			return;
		}
		// External invocation (§8): `Win81Layer.exe --uri "launcher://display/extend"` — routes through the SAME Action
		// Router. Transient process, so UI-bound routes (workspace/search) need the running launcher (their hooks are null
		// here); fire-and-forget routes (display/settings/bluetooth/action) work standalone. Input is validated by Invoke.
		int uriIdx = Array.IndexOf(e.Args, "--uri");
		if (uriIdx >= 0 && uriIdx + 1 < e.Args.Length)
		{
			string uri = e.Args[uriIdx + 1];
			bool ok = ActionRouter.Invoke(uri);
			Logger.Log($"URI '{uri}': {(ok ? "handled" : "rejected/unsupported")}");
			((DispatcherObject)this).Dispatcher.BeginInvoke((DispatcherPriority)4, (Delegate)(Action)delegate { Shutdown(); });
			return;
		}
		int expIdx = Array.IndexOf(e.Args, "--export-profile");
		if (expIdx >= 0 && expIdx + 1 < e.Args.Length)
		{
			bool ok = LauncherProfile.Export(e.Args[expIdx + 1], out string? err);
			Logger.Log($"EXPORT-PROFILE '{e.Args[expIdx + 1]}': {(ok ? "ok" : "failed: " + err)}");
			Shutdown();
			return;
		}
		int impIdx = Array.IndexOf(e.Args, "--import-profile");
		if (impIdx >= 0 && impIdx + 1 < e.Args.Length)
		{
			bool ok = LauncherProfile.Import(e.Args[impIdx + 1], out string? err);
			Logger.Log($"IMPORT-PROFILE '{e.Args[impIdx + 1]}': {(ok ? "ok (applies on next launch)" : "rejected: " + err)}");
			Shutdown();
			return;
		}
		int stIdx = Array.IndexOf(e.Args, "--searchtest");
		if (stIdx >= 0 && stIdx + 1 < e.Args.Length)
		{
			string q = e.Args[stIdx + 1];
			List<string> apps = (from tuple3 in AppInventory.EnumerateAppsFolder()
				select tuple3.Entry into a
				where SearchExtras.AppMatches(a.Name, q)
				select a.Name).Take(8).ToList();
			List<string> settingResults = (from setting in SearchExtras.MatchingSettings(q)
				select setting.Name).ToList();
			Logger.Log($"SEARCH '{q}': settings=[{string.Join(", ", settingResults)}] apps=[{string.Join(", ", apps)}]");
			Shutdown();
			return;
		}
		if (e.Args.Contains("--jltest"))
		{
			int withItems = 0;
			foreach (var item3 in AppInventory.EnumerateAppsFolder())
			{
				AppEntry entry = item3.Entry;
				List<JumpList.Item> items2 = JumpListApi.GetRecent(entry.AppId, 5);
				if (items2.Count > 0)
				{
					withItems++;
					Logger.Log($"JLAPI [{entry.Name}] appid={entry.AppId} {items2.Count}: {string.Join(" | ", from i in items2.Take(4)
						select i.Name)}");
				}
			}
			Logger.Log($"JLAPI: {withItems} apps with recent items");
			Shutdown();
			return;
		}
		if (e.Args.Contains("--flagtest"))
		{
			TaskbarWindow tb = new TaskbarWindow
			{
				Left = -4000.0,
				Top = -4000.0,
				Width = 220.0,
				Height = TaskbarMetrics.BarHeight
			};
			tb.Show();
			((DispatcherObject)this).Dispatcher.BeginInvoke((DispatcherPriority)6, (Delegate)(Action)delegate
			{
				//IL_005c: Unknown result type (might be due to invalid IL or missing references)
				//IL_0061: Unknown result type (might be due to invalid IL or missing references)
				//IL_0083: Unknown result type (might be due to invalid IL or missing references)
				//IL_0088: Unknown result type (might be due to invalid IL or missing references)
				//IL_009c: Unknown result type (might be due to invalid IL or missing references)
				//IL_00a1: Unknown result type (might be due to invalid IL or missing references)
				try
				{
					if (tb.FindName("StartButton") is System.Windows.Controls.Button startButton)
					{
						FrameworkElement frameworkElement = startButton;
						tb.PrepareStartButtonForDiagnostics("idle");
						frameworkElement.UpdateLayout();
						PresentationSource presentationSource = PresentationSource.FromVisual(tb);
						double? num3;
						if (presentationSource == null)
						{
							num3 = null;
						}
						else
						{
							CompositionTarget compositionTarget = presentationSource.CompositionTarget;
							if (compositionTarget == null)
							{
								num3 = null;
							}
							else
							{
								System.Windows.Media.Matrix transformToDevice = compositionTarget.TransformToDevice;
								num3 = transformToDevice.M11;
							}
						}
						double num4 = num3 ?? 1.0;
						System.Windows.Size renderSize = frameworkElement.RenderSize;
						int num5 = (int)Math.Ceiling(renderSize.Width * num4);
						renderSize = frameworkElement.RenderSize;
						int num6 = (int)Math.Ceiling(renderSize.Height * num4);
						string dataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer");
						(System.Windows.Media.Color? Surface, System.Windows.Media.Color? Frame, System.Windows.Media.Color? Glyph, bool OrbVisible, string Screenshot) RenderState(string state, string fileName)
						{
							tb.PrepareStartButtonForDiagnostics(state);
							frameworkElement.UpdateLayout();
							RenderTargetBitmap bitmap = new RenderTargetBitmap(Math.Max(num5, 1), Math.Max(num6, 1), 96.0 * num4, 96.0 * num4, PixelFormats.Pbgra32);
							bitmap.Render(frameworkElement);
							PngBitmapEncoder encoder = new PngBitmapEncoder
							{
								Frames = { BitmapFrame.Create(bitmap) }
							};
							string path = Path.Combine(dataDirectory, fileName);
							using (FileStream stream = File.Create(path))
							{
								encoder.Save(stream);
							}
							System.Windows.Controls.Border stateBorder = startButton.Template.FindName("Bd", startButton) as System.Windows.Controls.Border;
							System.Windows.Shapes.Rectangle stateGlyph = startButton.Template.FindName("StartGlyph", startButton) as System.Windows.Shapes.Rectangle;
							System.Windows.Shapes.Ellipse stateOrb = startButton.Template.FindName("StartOrb", startButton) as System.Windows.Shapes.Ellipse;
							return (
								(stateBorder?.Background as SolidColorBrush)?.Color,
								(stateBorder?.BorderBrush as SolidColorBrush)?.Color,
								(stateGlyph?.Fill as SolidColorBrush)?.Color,
								stateOrb?.Visibility == Visibility.Visible,
								path);
						}

						var idle = RenderState("idle", "flagtest.png");
						var pressed = RenderState("pressed", "flagtest-pressed.png");
						var open = RenderState("open", "flagtest-open.png");
						string mode = DesktopComposition.EffectiveMode;
						bool metroFrame = TaskbarWindow.UsesMetroStartFrame(mode);
						System.Windows.Media.Color expectedAccent = StartAccent.Color();
						System.Windows.Media.Color expectedPressedGlyph = TaskbarWindow.StartGlyphTone(mode, expectedAccent, false, false, true);
						System.Windows.Media.Color expectedOpenGlyph = TaskbarWindow.StartGlyphTone(mode, expectedAccent, true, false, false);
						bool visualContract = metroFrame
							? idle.Surface?.A == 0 && idle.Frame?.A == 0 && idle.Glyph == Colors.White && !idle.OrbVisible
								&& pressed.Surface == Colors.Black && pressed.Frame == Colors.Black && pressed.Glyph == expectedPressedGlyph && !pressed.OrbVisible
								&& open.Surface == Colors.Black && open.Frame == Colors.Black && open.Glyph == expectedOpenGlyph && !open.OrbVisible
							: idle.Surface?.A == 0 && pressed.Surface?.A == 0 && open.Surface?.A == 0
								&& idle.Glyph == Colors.White && idle.OrbVisible && pressed.OrbVisible && open.OrbVisible;
						object report = new
						{
							SchemaVersion = 2,
							GeneratedUtc = DateTime.UtcNow,
							Passed = visualContract,
							CompositionMode = mode,
							MetroPressFrame = metroFrame,
							Idle = new { SurfaceColor = idle.Surface?.ToString(), FrameColor = idle.Frame?.ToString(), GlyphColor = idle.Glyph?.ToString(), idle.OrbVisible, idle.Screenshot },
							Pressed = new { SurfaceColor = pressed.Surface?.ToString(), FrameColor = pressed.Frame?.ToString(), GlyphColor = pressed.Glyph?.ToString(), pressed.OrbVisible, pressed.Screenshot },
							Open = new { SurfaceColor = open.Surface?.ToString(), FrameColor = open.Frame?.ToString(), GlyphColor = open.Glyph?.ToString(), open.OrbVisible, open.Screenshot },
							ExpectedStartThemeAccent = expectedAccent.ToString(),
							ExpectedPressedGlyph = expectedPressedGlyph.ToString(),
							ExpectedOpenGlyph = expectedOpenGlyph.ToString(),
							WidthPx = num5,
							HeightPx = num6,
							StartGlyphSizeDiu = TaskbarMetrics.StartGlyphSize,
							IdleScreenshot = idle.Screenshot,
							PressedScreenshot = pressed.Screenshot,
							OpenScreenshot = open.Screenshot
						};
						string qaDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "qa");
						Directory.CreateDirectory(qaDirectory);
						File.WriteAllText(
							Path.Combine(qaDirectory, "start-button-render-latest.json"),
							System.Text.Json.JsonSerializer.Serialize(report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
						Logger.Log($"FLAGTEST: rendered idle/pressed/open Start button {num5}x{num6} @scale {num4} -> {dataDirectory}");
					}
				}
				catch (Exception value2)
				{
					Logger.Log($"FLAGTEST failed: {value2}");
				}
				finally
				{
					Shutdown();
				}
			});
			return;
		}
		if (e.Args.Contains("--importpins"))
		{
			List<PinnedApp> pins = TaskbarPins.ImportFromNative();
			if (pins.Count > 0)
			{
				TaskbarPins.Save(pins);
			}
			Shutdown();
			return;
		}
		if (e.Args.Contains("--audiotest"))
		{
			(string, bool)[] array = new(string, bool)[2]
			{
				("OUTPUT", false),
				("INPUT", true)
			};
			for (int num = 0; num < array.Length; num++)
			{
				(string, bool) tuple = array[num];
				string label = tuple.Item1;
				bool cap = tuple.Item2;
				List<AudioDevice> devs = AudioDevices.Enumerate(cap);
				Logger.Log($"AUDIO {label}: {devs.Count} devices");
				foreach (AudioDevice d in devs)
				{
					Logger.Log($"  {(d.IsDefault ? "*" : " ")} {d.Name}  [{d.Id}]");
				}
			}
			Shutdown();
			return;
		}
		if (e.Args.Contains("--grouptest"))
		{
			TaskbarWindow tb2 = new TaskbarWindow
			{
				Left = -4000.0,
				Top = -4000.0,
				Width = 300.0,
				Height = 40.0
			};
			tb2.Show();
			((DispatcherObject)this).Dispatcher.BeginInvoke((DispatcherPriority)6, (Delegate)(Action)delegate
			{
				try
				{
					string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "grouptest.png");
					tb2.QaRenderGroupFlyout(path);
				}
				catch (Exception value2)
				{
					Logger.Log($"GROUPTEST failed: {value2}");
				}
				finally
				{
					Shutdown();
				}
			});
			return;
		}
		if (e.Args.Contains("--charmstest"))
		{
			CharmsBar cb = new CharmsBar
			{
				Left = -4000.0,
				Top = -4000.0
			};
			((DispatcherObject)this).Dispatcher.BeginInvoke((DispatcherPriority)6, (Delegate)(Action)delegate
			{
				try
				{
					string outPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "charmstest.png");
					cb.QaRender(outPath);
				}
				catch (Exception value2)
				{
					Logger.Log($"CHARMSTEST failed: {value2}");
				}
				finally
				{
					Shutdown();
				}
			});
			return;
		}
		if (e.Args.Contains("--searchbench"))
		{
			List<AppEntry> apps3 = AppInventory.LoadFromStartMenuLinks();
			SearchPane bench = new SearchPane(() => apps3, delegate
			{
			})
			{
				Left = -4000.0,
				Top = -4000.0
			};
			((DispatcherObject)this).Dispatcher.BeginInvoke((DispatcherPriority)6, (Delegate)(Action)delegate
			{
				try
				{
					string outPathB = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "searchbench.txt");
					File.WriteAllText(outPathB, bench.RunBenchmark());
					Logger.Log("SEARCHBENCH -> " + outPathB);
				}
				catch (Exception valueB)
				{
					Logger.Log($"SEARCHBENCH failed: {valueB}");
				}
				finally
				{
					Shutdown();
				}
			});
			return;
		}
		if (e.Args.Contains("--searchpanetest"))
		{
			int qi = Array.IndexOf(e.Args, "--searchpanetest");
			string q2 = ((qi + 1 < e.Args.Length) ? e.Args[qi + 1] : "ca");
			List<AppEntry> apps2 = AppInventory.LoadFromStartMenuLinks();
			SearchPane pane = new SearchPane(() => apps2, delegate
			{
			})
			{
				Left = -4000.0,
				Top = -4000.0
			};
			((DispatcherObject)this).Dispatcher.BeginInvoke((DispatcherPriority)6, (Delegate)(Action)delegate
			{
				try
				{
					string outPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "searchpanetest.png");
					pane.QaRender(outPath, q2);
				}
				catch (Exception value2)
				{
					Logger.Log($"SEARCHPANETEST failed: {value2}");
				}
				finally
				{
					Shutdown();
				}
			});
			return;
		}
		if (e.Args.Contains("--win7starttest"))
		{
			// Offscreen QA of the Win7 Start menu: PNG renders of its states plus PASS/FAIL checks, a trace and the recorded
			// actions per tag. Read-only and invisible: settings writes throw, launches and shell actions are only recorded,
			// the window stays at (-4000,-4000) without activation. Forces the theme for this process only (no registry
			// change). Args: --win7starttest <outDir> [light|dark] [lnk|live]; default = both themes and both inventories.
			SettingsStore.ReadOnlyDiagnostics = true;
			int wi = Array.IndexOf(e.Args, "--win7starttest");
			string[] keywords = new string[4] { "light", "dark", "lnk", "live" };
			string outDir = (wi + 1 < e.Args.Length && !e.Args[wi + 1].StartsWith("--", StringComparison.Ordinal) && !keywords.Contains(e.Args[wi + 1]))
				? e.Args[wi + 1]
				: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "win7starttest");
			string[] themes = e.Args.Contains("dark") ? new string[1] { "dark" } : (e.Args.Contains("light") ? new string[1] { "light" } : new string[2] { "light", "dark" });
			bool wantLnk = e.Args.Contains("lnk") || !e.Args.Contains("live");
			bool wantLive = e.Args.Contains("live") || !e.Args.Contains("lnk");
			((DispatcherObject)this).Dispatcher.BeginInvoke((DispatcherPriority)6, (Delegate)(Action)delegate
			{
				try
				{
					Directory.CreateDirectory(outDir);
					if (wantLnk)
					{
						// The shortcut list, enriched with folders and install dates like the Start screen's own fallback list.
						List<AppEntry> lnk = AppInventory.LoadFromStartMenuLinks();
						EnrichFromStartMenuIndex(lnk);
						RunWin7StartQa(outDir, lnk, themes, string.Empty);
					}
					if (wantLive)
					{
						List<AppEntry> live = LoadWin7QaLiveInventory();
						if (live != null && live.Count > 0)
						{
							RunWin7StartQa(outDir, live, themes, "-live");
						}
						else
						{
							File.WriteAllText(Path.Combine(outDir, "win7start-live-skipped.txt"), "INFO live AppsFolder inventory unavailable; live renders skipped" + Environment.NewLine);
						}
					}
				}
				catch (Exception value2)
				{
					try { File.AppendAllText(Path.Combine(outDir, "win7start-error.txt"), value2 + Environment.NewLine); } catch { }
				}
				finally
				{
					Shutdown();
				}
			});
			return;
		}
		if (e.Args.Contains("--switchertest"))
		{
			AppSwitcher sw = new AppSwitcher();
			((DispatcherObject)this).Dispatcher.BeginInvoke((DispatcherPriority)6, (Delegate)(Action)delegate
			{
				try
				{
					string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer");
					sw.QaRender(Path.Combine(path, "switchertest.png"));
				}
				catch (Exception value2)
				{
					Logger.Log($"SWITCHERTEST: {value2}");
				}
				finally
				{
					Shutdown();
				}
			});
			return;
		}
		if (e.Args.Contains("--osdtest"))
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((DispatcherPriority)6, (Delegate)(Action)delegate
			{
				try
				{
					string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer");
					new OsdWindow().QaRender(Path.Combine(path, "osdtest_vol.png"));
					new OsdWindow().QaRender(Path.Combine(path, "osdtest_bri.png"), brightness: true);
				}
				catch (Exception value2)
				{
					Logger.Log($"OSDTEST: {value2}");
				}
				finally
				{
					Shutdown();
				}
			});
			return;
		}
		if (e.Args.Contains("--devicestest"))
		{
			CharmListPane dp = new CharmListPane("Devices", "Desktop", () => new CharmListPane.Row[4]
			{
				new CharmListPane.Row(59240, "Play", "Play on TV", delegate
				{
				}),
				new CharmListPane.Row(59209, "Print", "Print", delegate
				{
				}),
				new CharmListPane.Row(59380, "Project", "Project to a second screen", delegate
				{
				}),
				new CharmListPane.Row(59152, "Add a device", "Add a device", delegate
				{
				})
			})
			{
				Left = -4000.0,
				Top = -4000.0
			};
			((DispatcherObject)this).Dispatcher.BeginInvoke((DispatcherPriority)6, (Delegate)(Action)delegate
			{
				try
				{
					dp.QaRender(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "devicestest.png"));
				}
				catch (Exception value2)
				{
					Logger.Log($"DEVICESTEST: {value2}");
				}
				finally
				{
					Shutdown();
				}
			});
			return;
		}
		if (e.Args.Contains("--settingsblurcap"))
		{
			SettingsPane sp = new SettingsPane();
			((DispatcherObject)this).Dispatcher.BeginInvoke((DispatcherPriority)6, (Delegate)(Action)delegate
			{
				//IL_001c: Unknown result type (might be due to invalid IL or missing references)
				//IL_0021: Unknown result type (might be due to invalid IL or missing references)
				//IL_0038: Expected O, but got Unknown
				try
				{
					sp.QaShowBlur();
					DispatcherTimer t2 = new DispatcherTimer
					{
						Interval = TimeSpan.FromMilliseconds(1500L)
					};
					t2.Tick += delegate
					{
						t2.Stop();
						try
						{
							string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer");
							sp.QaCaptureScreen(Path.Combine(path, "settings_blur.png"));
						}
						catch (Exception value3)
						{
							Logger.Log($"SETTINGSBLURCAP capture failed: {value3}");
						}
						finally
						{
							Shutdown();
						}
					};
					t2.Start();
				}
				catch (Exception value2)
				{
					Logger.Log($"SETTINGSBLURCAP failed: {value2}");
					Shutdown();
				}
			});
			return;
		}
		if (e.Args.Contains("--settingstest"))
		{
			SettingsPane sp2 = new SettingsPane
			{
				Left = -4000.0,
				Top = -4000.0
			};
			((DispatcherObject)this).Dispatcher.BeginInvoke((DispatcherPriority)6, (Delegate)(Action)delegate
			{
				try
				{
					string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer");
					sp2.QaRender(Path.Combine(path, "settingstest.png"));
					sp2.QaRender(Path.Combine(path, "settings_customise.png"), 1040.0, customise: true);
					sp2.QaRender(Path.Combine(path, "settings_compact.png"), 1040.0, customise: false, true);
				}
				catch (Exception value2)
				{
					Logger.Log($"SETTINGSTEST failed: {value2}");
				}
				finally
				{
					Shutdown();
				}
			});
			return;
		}
		if (e.Args.Contains("--sessiontest"))
		{
			List<AudioSessionVm> sessions = AudioSessions.Enumerate();
			Logger.Log($"SESSIONTEST: {sessions.Count} sessions");
			foreach (AudioSessionVm s in sessions)
			{
				Logger.Log($"  session: {s.Name} vol={s.VolumePct} muted={s.Muted} icon={s.Icon != null}");
			}
			Shutdown();
			return;
		}
		if (e.Args.Contains("--applycursors"))
		{
			SettingsStore.Update(delegate(AppSettings appSettings) { PointerScheme.SetChoice(appSettings, PointerScheme.Win81Choice); });
			PointerResult applied = PointerScheme.ApplyBlocking("command line");
			ShellProfileChangeSignal.Set();
			Logger.Log("--applycursors: " + applied.Message);
			Shutdown(applied.Success ? 0 : 1);
			return;
		}
		int applyPointersIndex = Array.IndexOf(e.Args, "--applypointers");
		if (applyPointersIndex >= 0)
		{
			// --applypointers windows|win81|dark|light|auto|mac|set-<folder in mods\pointers>
			string choice = applyPointersIndex + 1 < e.Args.Length ? e.Args[applyPointersIndex + 1].Trim() : "";
			choice = PointerScheme.Choices().Select(c => c.Id).FirstOrDefault(id => string.Equals(id, choice, StringComparison.OrdinalIgnoreCase)) ?? "";
			if (choice.Length == 0)
			{
				Logger.Log("--applypointers needs windows, win81, dark, light, auto, mac or set- and the name of a folder in mods\\pointers.");
				Shutdown(2);
				return;
			}
			SettingsStore.Update(delegate(AppSettings appSettings) { PointerScheme.SetChoice(appSettings, choice); });
			PointerResult applied = PointerScheme.ApplyBlocking("command line");
			ShellProfileChangeSignal.Set();
			Logger.Log("--applypointers " + choice + ": " + applied.Message);
			Shutdown(applied.Success ? 0 : 1);
			return;
		}
		if (e.Args.Contains("--clocktest"))
		{
			CharmsClock clk = new CharmsClock
			{
				Left = -4000.0,
				Top = -4000.0
			};
			((DispatcherObject)this).Dispatcher.BeginInvoke((DispatcherPriority)6, (Delegate)(Action)delegate
			{
				try
				{
					string outPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "clocktest.png");
					clk.QaRender(outPath);
				}
				catch (Exception value2)
				{
					Logger.Log($"CLOCKTEST failed: {value2}");
				}
				finally
				{
					Shutdown();
				}
			});
			return;
		}
		if (e.Args.Contains("--icontest"))
		{
			string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "icontest");
			Directory.CreateDirectory(dir);
			foreach (string old in Directory.GetFiles(dir, "*.png"))
			{
				try { File.Delete(old); } catch { }
			}
			int n = 0;
			int ordinal = 0;
			HashSet<string> required = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
			{
				"LatencyMon",
				"Windows Performance Analyzer",
				"Windows Performance Recorder"
			};
			foreach (var (entry2, item) in AppInventory.EnumerateAppsFolder())
			{
				bool requiredProbe = required.Contains(entry2.Name);
				if (ordinal++ >= 28 && !requiredProbe)
				{
					continue;
				}
				if (!((AppInventory.LoadIcon(entry2.LaunchPath) ?? AppInventory.IconFromItem(item)) is BitmapSource src))
				{
					Logger.Log("ICON [" + entry2.Name + "] null");
					continue;
				}
				string safe = string.Concat(entry2.Name.Split(Path.GetInvalidFileNameChars()));
				PngBitmapEncoder enc = new PngBitmapEncoder();
				enc.Frames.Add(BitmapFrame.Create(src));
				using (FileStream fs = File.Create(Path.Combine(dir, $"{n:00}_{safe}_{src.PixelWidth}x{src.PixelHeight}.png")))
				{
					enc.Save(fs);
				}
				string resolved = AppInventory.ResolveFileBackedPath(entry2.LaunchPath) ?? "shell";
				Logger.Log($"ICON [{entry2.Name}] {src.PixelWidth}x{src.PixelHeight} source={resolved}");
				n++;
			}
			Shutdown();
			return;
		}
		if (e.Args.Contains("--traydump"))
		{
			List<TrayIconInfo> icons = TrayReader.Enumerate();
			Logger.Log($"TRAYDUMP: {icons.Count} notification icons");
			string dir2 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "traydump");
			Directory.CreateDirectory(dir2);
			foreach (string old in Directory.GetFiles(dir2, "*.png"))
			{
				try { File.Delete(old); } catch { }
			}
			int n2 = 0;
			foreach (TrayIconInfo ic in icons)
			{
				bool savedIcon = false;
				bool contrastAdjusted = false;
				try
				{
					if (ic.HIcon != IntPtr.Zero)
					{
						BitmapSource raw = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(ic.HIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
						ImageSource visible = AppInventory.EnsureVisibleOnDark(raw);
						contrastAdjusted = !ReferenceEquals(raw, visible);
						SavePng(raw, Path.Combine(dir2, $"icon_{n2:00}_raw.png"));
						if (visible is BitmapSource visibleBitmap)
						{
							SavePng(visibleBitmap, Path.Combine(dir2, $"icon_{n2:00}_dark.png"));
						}
						savedIcon = true;
					}
				}
				catch (Exception ex)
				{
					Logger.Log($"  icon {n2} capture failed: {ex.Message}");
				}
				Logger.Log($"  [{n2:00}] tip='{ic.Tooltip}' owner=0x{((IntPtr)ic.OwnerHwnd).ToInt64():X} id={ic.Id} msg=0x{ic.CallbackMessage:X} hidden={ic.Hidden} overflow={ic.FromOverflow} hIcon={ic.HIcon != IntPtr.Zero} savedPng={savedIcon} contrastAdjusted={contrastAdjusted}");
				n2++;
			}
			Shutdown();
			return;

			static void SavePng(BitmapSource bitmap, string path)
			{
				PngBitmapEncoder encoder = new PngBitmapEncoder();
				encoder.Frames.Add(BitmapFrame.Create(bitmap));
				using FileStream stream = File.Create(path);
				encoder.Save(stream);
			}
		}
		if (e.Args.Contains("--traytest"))
		{
			TaskbarWindow tb3 = new TaskbarWindow
			{
				Left = -4000.0,
				Top = -4000.0,
				Width = 900.0,
				Height = 40.0
			};
			tb3.Show();
			((DispatcherObject)this).Dispatcher.BeginInvoke((DispatcherPriority)6, (Delegate)(Action)delegate
			{
				try
				{
					string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer");
					tb3.QaRenderTray(Path.Combine(path, "traytest.png"));
					tb3.QaRenderFlyouts(Path.Combine(path, "flyout_volume.png"), Path.Combine(path, "flyout_clock.png"), Path.Combine(path, "flyout_network.png"));
				}
				catch (Exception value2)
				{
					Logger.Log($"TRAYTEST failed: {value2}");
				}
				finally
				{
					Shutdown();
				}
			});
			return;
		}
		if (uxPanelTest)
		{
			try
			{
				PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
				string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "uxqa");
				Directory.CreateDirectory(dir);
				(int wallpaperCount, long decodeMs) = StartScreen.QaWarmWallpaperThumbnails();
				StartScreen start = new StartScreen
				{
					Left = -4000.0,
					Top = -4000.0
				};
				long personalizeBuildMs = start.QaRenderPersonalize(Path.Combine(dir, "personalize.png"));
				start.Close();
				int quickActionCount = ActionCenter.QaRenderPanel(Path.Combine(dir, "action-center.png"));
				var report = new
				{
					generatedUtc = DateTime.UtcNow,
					wallpaperCount,
					wallpaperDecodeMs = decodeMs,
					personalizeControlBuildMs = personalizeBuildMs,
					quickActionCount,
					personalizeScreenshot = Path.Combine(dir, "personalize.png"),
					actionCenterScreenshot = Path.Combine(dir, "action-center.png")
				};
				string reportPath = Path.Combine(dir, "ux-panel-qa.json");
				File.WriteAllText(reportPath, System.Text.Json.JsonSerializer.Serialize(report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
				Logger.Log($"UXPANELTEST: actions={quickActionCount}, wallpapers={wallpaperCount}, decode={decodeMs}ms, controls={personalizeBuildMs}ms -> {reportPath}");
			}
			catch (Exception ex)
			{
				Logger.Log("UXPANELTEST failed: " + ex);
				Shutdown(1);
				return;
			}
			Shutdown();
			return;
		}
		if (compositionQueueTest)
		{
			DesktopComposition.TransientPreviewDiagnostics = true;
			string beforeMode = DesktopComposition.Mode;
			string targetMode = string.Equals(beforeMode, "windows81", StringComparison.OrdinalIgnoreCase) ? "native" : "windows81";
			string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "uxqa");
			Directory.CreateDirectory(dir);
			Stopwatch request = Stopwatch.StartNew();
			bool targetIdle = false;
			bool restoreIdle = false;
			bool targetForeignBorderOff = false;
			bool restoreForeignBorderOff = false;
			long targetBackgroundMs = -1;
			long restoreRequestMs = -1;
			long restoreBackgroundMs = -1;
			int broadcastsBefore = DesktopComposition.DiagnosticAccentBroadcastBatches;
			int bridgeRefreshesBefore = DwmBlurGlassBridge.DiagnosticRefreshPosts;
			int targetAccentBroadcastBatches = -1;
			int targetBridgeRefreshPosts = -1;
			int restoreAccentBroadcastBatches = -1;
			int restoreBridgeRefreshPosts = -1;
			int completedBefore = DesktopComposition.DiagnosticCompletedTransitions;
			int coalescedBefore = DesktopComposition.DiagnosticCoalescedTransitions;
			int targetCompletedTransitions = -1;
			int targetCoalescedTransitions = -1;
			int restoreCompletedTransitions = -1;
			try
			{
				// Simulate a user clicking through several mode tiles quickly. Only the final target may touch native
				// state; the first two requests must be coalesced during the 90 ms settle window.
				DesktopComposition.PreviewMode("alchemy-enhanced", 120);
				DesktopComposition.PreviewMode("native", 120);
				DesktopComposition.PreviewMode(targetMode, 120);
				request.Stop();
				Stopwatch targetBackground = Stopwatch.StartNew();
				targetIdle = DesktopComposition.WaitForIdle(TimeSpan.FromSeconds(90.0));
				targetBackground.Stop();
				targetBackgroundMs = targetBackground.ElapsedMilliseconds;
				targetAccentBroadcastBatches = DesktopComposition.DiagnosticAccentBroadcastBatches - broadcastsBefore;
				targetBridgeRefreshPosts = DwmBlurGlassBridge.DiagnosticRefreshPosts - bridgeRefreshesBefore;
				targetCompletedTransitions = DesktopComposition.DiagnosticCompletedTransitions - completedBefore;
				targetCoalescedTransitions = DesktopComposition.DiagnosticCoalescedTransitions - coalescedBefore;
				targetForeignBorderOff = !DesktopComposition.AccentBorderEnabledForDiagnostics;
				Stopwatch restoreRequest = Stopwatch.StartNew();
				DesktopComposition.EndPreview();
				restoreRequest.Stop();
				restoreRequestMs = restoreRequest.ElapsedMilliseconds;
				Stopwatch restoreBackground = Stopwatch.StartNew();
				restoreIdle = DesktopComposition.WaitForIdle(TimeSpan.FromSeconds(90.0));
				restoreBackground.Stop();
				restoreBackgroundMs = restoreBackground.ElapsedMilliseconds;
				restoreAccentBroadcastBatches = DesktopComposition.DiagnosticAccentBroadcastBatches - broadcastsBefore - targetAccentBroadcastBatches;
				restoreBridgeRefreshPosts = DwmBlurGlassBridge.DiagnosticRefreshPosts - bridgeRefreshesBefore - targetBridgeRefreshPosts;
				restoreCompletedTransitions = DesktopComposition.DiagnosticCompletedTransitions - completedBefore - targetCompletedTransitions;
				restoreForeignBorderOff = !DesktopComposition.AccentBorderEnabledForDiagnostics;
			}
			catch (Exception ex)
			{
				Logger.Log("COMPOSITIONQUEUETEST failed: " + ex);
				try { DesktopComposition.EndPreview(); } catch { }
			}
			AppSettings after = SettingsStore.Load();
			bool persistedRestored = string.Equals(after.DesktopCompositionMode, beforeMode, StringComparison.OrdinalIgnoreCase)
				&& string.IsNullOrEmpty(after.DeskCompPreviewMode)
				&& after.DeskCompPreviewUntilUtcTicks == 0L;
			var report = new
			{
				generatedUtc = DateTime.UtcNow,
				persistedMode = beforeMode,
				targetMode,
				requestReturnMs = request.ElapsedMilliseconds,
				targetBackgroundMs,
				targetIdle,
				targetAccentBroadcastBatches,
				targetBridgeRefreshPosts,
				targetCompletedTransitions,
				targetCoalescedTransitions,
				targetForeignBorderOff,
				restoreRequestMs,
				restoreBackgroundMs,
				restoreIdle,
				restoreAccentBroadcastBatches,
				restoreBridgeRefreshPosts,
				restoreCompletedTransitions,
				restoreForeignBorderOff,
				persistedRestored,
				lastStatus = DesktopComposition.LastStatus.ToString(),
				lastError = DesktopComposition.LastError
			};
			string reportPath = Path.Combine(dir, "composition-queue-qa.json");
			File.WriteAllText(reportPath, System.Text.Json.JsonSerializer.Serialize(report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
			Logger.Log($"COMPOSITIONQUEUETEST: request={request.ElapsedMilliseconds}ms apply-bg={targetBackgroundMs}ms restore-request={restoreRequestMs}ms restore-bg={restoreBackgroundMs}ms state-restored={persistedRestored} -> {reportPath}");
			Shutdown((targetIdle && restoreIdle && persistedRestored && targetForeignBorderOff && restoreForeignBorderOff) ? 0 : 1);
			return;
		}
		if (dwmBlurGlassPolicyTest)
		{
			try
			{
				PersistenceDiagnostics.SuppressAutomaticPostBootVerification = true;
				string reportPath = DwmBlurGlassDiagnostics.RunPolicyRoundTrip();
				Logger.Log("DWMBLURGLASSTEST passed -> " + reportPath);
			}
			catch (Exception ex)
			{
				Logger.Log("DWMBLURGLASSTEST failed: " + ex);
				Shutdown(1);
				return;
			}
			Shutdown();
			return;
		}
		if (dwmBlurGlassDetach)
		{
			try
			{
				DwmBlurGlassBridge.Disable();
				if (DwmBlurGlassBridge.Injected || DwmBlurGlassBridge.HostRunning || DwmBlurGlassBridge.RollbackSnapshotPresent)
				{
					throw new InvalidOperationException("DWMBlurGlass did not reach the fully detached, journal-free state.");
				}
				Logger.Log("DWMBLURGLASSDETACH passed: hook and host stopped; external config restored.");
			}
			catch (Exception ex)
			{
				Logger.Log("DWMBLURGLASSDETACH failed: " + ex);
				Shutdown(1);
				return;
			}
			Shutdown();
			return;
		}
		_instanceMutex = new Mutex(initiallyOwned: true, "Local\\Win81Layer.SingleInstance", out var createdNew);
		_isPrimary = createdNew;
		if (!createdNew)
		{
			if (Array.IndexOf(e.Args, "--healed") >= 0)
			{
				try
				{
					if (_instanceMutex.WaitOne(TimeSpan.FromSeconds(12L)))
					{
						_isPrimary = true;
					}
				}
				catch (AbandonedMutexException)
				{
					_isPrimary = true;
				}
			}
			if (!_isPrimary)
			{
				Logger.Log("Another Win81Layer instance is already running - exiting this one.");
				_instanceMutex = null;
				Shutdown();
				return;
			}
			Logger.Log("Self-heal (--healed): acquired the shell from the degraded instance.");
		}
		BootTimeline.Mark("mutex");
		Program.Stand(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));   // (never in the launcher's own folder)
		NoticesSwitch.Back();   // what a launcher that died has left of Windows' notifications
		// Lighter rendering (PC settings > Launcher > Performance): set before the shell's first window, read once.
		ApplyProcessRenderMode(SettingsStore.FastSnapshot);
		object obj = _003C_003Ec._003C_003E9__30_2;
		if (obj == null)
		{
			DispatcherUnhandledExceptionEventHandler val = delegate(object _, DispatcherUnhandledExceptionEventArgs args)
			{
				Logger.Log($"Dispatcher exception: {args.Exception}");
				args.Handled = true;
			};
			_003C_003Ec._003C_003E9__30_2 = val;
			obj = (object)val;
		}
		base.DispatcherUnhandledException += (DispatcherUnhandledExceptionEventHandler)obj;
		AppDomain.CurrentDomain.UnhandledException += delegate(object _, UnhandledExceptionEventArgs args)
		{
			Logger.Log($"Unhandled exception: {args.ExceptionObject}");
			// Last breath + synchronous log flush: a terminating exception ends the process before the async logger runs.
			string what = args.ExceptionObject is Exception uex ? uex.GetType().Name + ": " + uex.Message : "non-exception object";
			ExitForensics.Critical("unhandled-exception", what + (args.IsTerminating ? " (terminating)" : " (non-terminating)"), args.IsTerminating ? ExitForensics.StateCrashing : ExitForensics.StateRunning, logLine: false);
			if (!args.IsTerminating)
			{
				return;   // non-terminating (rare) — don't tear the shell down to native for a survivable fault
			}
			try { NativeShell.ResumeShellHosts(); } catch { }   // guard each so one failure can't skip the other
			try { AppBar.ShowNativeTaskbar(); } catch { }
		};
		AppDomain.CurrentDomain.ProcessExit += delegate
		{
			if (!_sessionEnding)
			{
				try { NativeShell.ResumeShellHosts(); } catch { }
				try { AppBar.ShowNativeTaskbar(); } catch { }
			}
			ExitForensics.NoteProcessExit(Environment.ExitCode, _sessionEnding ? ", session ending" : "");
			try
			{
				Logger.Flush();   // persist any buffered log lines before the process dies
				Process watchdog = _watchdog;
				if (watchdog != null && !watchdog.HasExited)
				{
					_watchdog.Kill();
				}
			}
			catch
			{
			}
		};
		TaskScheduler.UnobservedTaskException += delegate(object? _, UnobservedTaskExceptionEventArgs args)
		{
			Logger.Log($"Unobserved task exception (non-fatal, observed): {args.Exception}");
			args.SetObserved();
		};
		// Exit forensics + session-end resilience (App.Forensics.cs): last-breath record, verdict on the previous shell,
		// WPF end-session guard, session/DWM/display watch, console control events, supervisor exit watch.
		ShellForensicsStart();
		BootTimeline.Mark("ShellForensicsStart");
		// COLD-BOOT FIX: kick an off-UI settings prime as early as possible so the taskbar's first re-apply and the
		// Start screen build see the REAL saved settings (align=Center, custom wallpaper) instead of degraded defaults
		// when the boot storm briefly locks settings.json. Fire-and-forget; the UI Load below stays fast, and the
		// primed cache lands before the 2.5s/6s re-apply backstops read it. Idempotent with StartScreen's own prime.
		// The first synchronous Load warms the in-memory settings cache. Do it BEFORE spawning the deep-retry warm
		// thread — that thread can hold the settings lock across many cold-boot retries, so spawning it first could
		// head-of-line block this Load (and thus first taskbar paint). Subsequent Loads then hit the warm cache.
		AppSettings settings = SettingsStore.Load();
		BootTimeline.Mark("first settings");
		// A prepared profile transaction means the prior process stopped between prepare and commit. Restore its
		// source slot before any taskbar/native-host decision is made, then continue from the reconciled settings.
		try { ShellProfileManager.InitializeAndRecover(); } catch (Exception exRec) { Logger.Log("Profile InitializeAndRecover failed (continuing with current settings): " + exRec.Message); }
		// Seasonal theme: load its restore point; an interrupted change is finished on a worker once Explorer is up.
		try { SeasonalTheme.InitializeAndRecover(this); } catch (Exception exSeason) { Logger.Log("Seasonal InitializeAndRecover failed (continuing): " + exSeason.Message); }
		settings = SettingsStore.Load();
		BootTimeline.Mark("recoveries");
		if (_isPrimary)
		{
			try
			{
				System.Threading.Thread prime = new System.Threading.Thread((System.Threading.ThreadStart)delegate
				{
					SettingsStore.PrimeCacheOffThread();
				})
				{
					IsBackground = true,
					Name = "SettingsPrime",
					Priority = System.Threading.ThreadPriority.AboveNormal
				};
				prime.Start();
			}
			catch
			{
			}
		}
		if (_isPrimary && settings.TaskbarEnabled)
		{
			try
			{
				AppBar.HideNativeTaskbar();
			}
			catch
			{
			}
			BootTimeline.Mark("native hide");
		}
		try
		{
			Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.AboveNormal;
		}
		catch
		{
		}
		try { ProcessPerformancePolicy.ApplyInteractiveShell(); } catch (Exception exPol) { Logger.Log("ApplyInteractiveShell failed: " + exPol.Message); }
		try { ShellLaunch.Warm(); } catch (Exception exWarm) { Logger.Log("ShellLaunch.Warm failed: " + exWarm.Message); }
		if (_isPrimary)
		{
			try
			{
				File.Delete(CleanExitMarkerPath);
			}
			catch
			{
			}
		}
		// UsageStore.Load() (usage.json read/deserialize) moved off the boot UI thread to the head of the apps STA
		// thread (StartScreen.LoadAppsOnStaThread), before its first consumer UsageStore.RegisterInventory.
		Motion.Mode = Motion.Parse(settings.MotionMode);
		if (settings.MotionMode == "Authentic" && !SystemParameters.ClientAreaAnimation && !MacTokens.IsNew(settings))   // (that one asks Windows all the time, Motion.Mode)
		{
			Motion.Mode = Motion.Parse("Reduced");
		}
		// (what answers the mouse in the bar is another thing without motion)
		SystemParameters.StaticPropertyChanged += delegate(object? _, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(SystemParameters.ClientAreaAnimation) && MacTokens.NewNow)
			{
				Dispatcher.BeginInvoke((Action)MacTokens.Follow);
			}
		};
		// Dark rest's calmer animations (the Motion setting itself is not changed), and its surfaces stepping aside at
		// once when High Contrast is turned on.
		DarkRest.Sync();
		ShellTheme.SyncRest();
		DarkRest.WatchHighContrast(ApplySeasonalLive);
		if (_isPrimary)
		{
			// The Metro Tab browser extension learns the look once the shell is idle (nothing is written when its file
			// already matches).
			Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action)delegate
			{
				ShellLookLink.Sync("startup");
			});
		}
		if (!settings.FreeGridDefaultV1)
		{
			SettingsStore.Update(delegate(AppSettings appSettings)
			{
				appSettings.PackedGrid = false;
				appSettings.FreeGridDefaultV1 = true;
			});
			settings.PackedGrid = false;
		}
		TilePanel.Packed = settings.PackedGrid;
		TileMetrics.Scale = settings.TileScale;
		Task.Run((Action)Wallpapers.SeedFromPack);
		if (settings.RunFirstTask)
		{
			Task.Run(delegate
			{
				try
				{
					LogonTask.SetEnabled(enabled: true);
				}
				catch
				{
				}
				try
				{
					if (Autostart.IsEnabled())
					{
						Autostart.SetEnabled(enabled: false);
						Logger.Log("Autostart de-dup: removed HKCU Run key - logon task is the single autostart");
					}
				}
				catch
				{
				}
			});
		}
		else if (Autostart.IsEnabled())
		{
			Autostart.SetEnabled(enabled: true);
			Logger.Log("Autostart path refreshed -> " + Environment.ProcessPath);
		}
		Task.Run((Action)delegate
		{
			SoundScheme.Sync(settings);
		});
		Task.Run(delegate
		{
			SeedWin81CursorAssets();   // ensure the bundled aero cursors exist where CursorScheme.Resolve() looks
			if (settings.UseWin81Cursors)
			{
				CursorScheme.EnsureSchemeInstalled();
			}
			// Finishes an interrupted pointer change and puts on the chosen pointers; writes nothing when they are on.
			PointerScheme.InitializeAndReconcile();
		});
		// Alchemy "auto" follows light/dark mode; the handler ignores every other setting.
		ShellTheme.Changed += PointerScheme.OnThemeChanged;
		ShellTheme.Changed += delegate { Widgets.LooksChanged(); ActionCenter.ThemeChanged(); OtherFrames.Follow(); };
		TaskbarWorkArea.RecoverFromUncleanExit();
		BootTimeline.Mark("work-area recover");
		Task.Run((Action)DwmBlurGlassBridge.EnsureOnDemandAutostartPolicy);
		((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
		{
			DesktopComposition.Resume();
			OtherFrames.Begin();
			Picker.Begin();
			DesktopFrame.Begin();
			BootTimeline.Mark("composition applied");
		}, (DispatcherPriority)4, Array.Empty<object>());
		// The bars come first, synchronously and with no dispatcher turn in between: nothing queued can run until OnStartup
		// returns (the first frames do not pump), so every field below is still assigned before any closure on a bar can see it,
		// which is what deferring this block would break. The user sees real pins and a clock sooner; Start and the panes follow.
		TaskbarWindow.ExternalClock = true;
		// Win11: become the real shell tray host so third-party tray icons carry their owner window + callback message
		// and their OWN menus work (no-op on Win10/8.1, which keep the classic ToolbarWindow32 path). Hands the tray
		// back to explorer on exit. Before the bars, or their first refresh takes the registry reader once.
		// Fault isolation: a tray-takeover fault must not crash the whole shell; taskbar/Start keep working without it.
		try
		{
			if (!_safeMode && settings.TaskbarEnabled) { TrayHostService.Start(); }   // safe mode: leave the native tray host in place
			BootTimeline.Mark("TrayHost.Start");
		}
		catch (Exception exTray)
		{
			Logger.Log("Tray host init failed (shell continues): " + exTray.Message);
		}
		HookSecondaryMonitorPopupRendering();
		// one entrance for every menu and submenu (83 ms fade + 4 DIP slide; calm motion fades only, Off is instant)
		MenuMotion.Hook();
		_taskbar = new TaskbarManager();
		_taskbar.StartRequested += delegate
		{
			// Runs inside the bar's synchronous Click, so this is the mouse-up's own message time.
			int pressTime = WindowUtil.MessageTime();
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				ToggleStartAt(pressTime, "taskbar");
			}, Array.Empty<object>());
		};
		_taskbar.StartPeekRequested += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				StartScreen startScreen = _startScreen;
				// Win7 opt-in: never peek the Metro Start (it would flash before the Win7 menu opens on release).
				if (startScreen != null && !startScreen.IsVisible && !SettingsStore.Current.Win7StartMenuEnabled)
				{
					_startScreen.ShowPeek();
				}
			}, Array.Empty<object>());
		};
		_taskbar.StartPeekEnded += delegate(bool commit)
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				if (SettingsStore.Current.Win7StartMenuEnabled)
				{
					// No Metro peek was shown; a committed hold-release (StartRequested is suppressed on holds) opens the Win7 menu.
					if (commit)
					{
						ToggleStartAt(Environment.TickCount, "taskbar-hold");
					}
					return;
				}
				if (commit)
				{
					_startScreen?.CommitPeek();
				}
				else
				{
					_startScreen?.CancelPeek();
				}
			}, Array.Empty<object>());
		};
		if (settings.TaskbarEnabled)
		{
			// Activate() hides the native taskbar and builds ours; if it throws mid-build, re-assert the native
			// taskbar so the user is never left with NO taskbar at all.
			try
			{
				_taskbar.Activate();
				BootCover.OnBarsCreated(_taskbar);
				if (IsRunningShell)
				{
					TaskbarWorkArea.SettleDesktop();
				}
			}
			catch (Exception exTb)
			{
				Logger.Log("Taskbar activate failed - reverting to native taskbar: " + exTb.Message);
				try { _taskbar.Deactivate(); } catch { }
				try { AppBar.ShowNativeTaskbar(); } catch { }
				BootCover.SignalReady("taskbar activate failed");
			}
			if (taskbarRuntimeTest)
			{
				((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
				{
					TaskbarRuntimeDiagnostics.Begin(this, _taskbar);
				}, (DispatcherPriority)6, Array.Empty<object>());
			}
		}
		else if (taskbarRuntimeTest)
		{
			Logger.Log("[taskbar-runtime-qa] cannot start because the taskbar is disabled");
			Shutdown(1);
		}
		PinIconCache.Retire();   // from here on a pin that needs an icon gets a real one
		// StartScreen is the CORE Metro surface; it has 30+ synchronous call sites, so isolating it to null would just
		// move the crash to the first unguarded use. A ctor failure here is left FATAL by design — the supervisor +
		// safe-mode hard-cap fall back to the native shell, which is safer than a half-null limping shell.
		_startScreen = new StartScreen();
		MainWindow = _startScreen;   // a bar was the first window this time; Application would have made that the main one
		BootTimeline.Mark("StartScreen ctor");
		GoogleAuth.ConnectionChanged += GoogleConnectionChanged;
		// Fault isolation: the charm panes + charms bar are non-core and self-contained; a construction fault here must
		// not abort the whole boot (taskbar + Start keep working; only charms/search/settings-pane degrade).
		try
		{
		_settingsPane = new SettingsPane();
		BootTimeline.Mark("SettingsPane ctor");
		_settingsPane.PersonalizeRequested += delegate
		{
			_startScreen.ShowPersonalize();
		};
		_settingsPane.ChangePcSettingsRequested += OpenPcSettings;
		// Windows 7 Start mode: the Settings pane's Personalization links are the only way to the full Metro Start, so
		// the pane opening is the signal to prepare it in the background (no-op in Metro mode or once it is ready).
		_settingsPane.IsVisibleChanged += (DependencyPropertyChangedEventHandler)delegate(object _, DependencyPropertyChangedEventArgs e)
		{
			if ((bool)e.NewValue)
			{
				_startScreen?.PrepareInBackground("Settings pane opened");
			}
		};
		_searchPane = new SearchPane(() => _startScreen.Apps, delegate(AppEntry a)
		{
			_startScreen.LaunchApp(a);
		}, () => _startScreen.WorkspaceNames(), delegate(string name)
		{
			_startScreen.LaunchWorkspaceByName(name);
		});
		BootTimeline.Mark("SearchPane ctor");
		QuickSearch.Apps = _searchPane.MatchApps;
		QuickSearch.Launch = a => _startScreen.LaunchApp(a);
		_startScreen.SearchRequested += delegate
		{
			_searchPane.ShowPane();
		};
		// Unified Action Router hooks (marshal UI-touching routes to the UI thread) — Deep-Pin tiles, Search and launcher://
		// URIs all resolve through these to the SAME workspace/search backends.
		ActionRouter.WorkspaceLaunch = delegate(string name)
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate { _startScreen.LaunchWorkspaceByName(name); }, Array.Empty<object>());
		};
		ActionRouter.ShowSearch = delegate(string q)
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate { if (QuickSearch.Wanted(SettingsStore.FastSnapshot)) { QuickSearch.Open(q); } else { _searchPane.ShowQuery(q); } }, Array.Empty<object>());
		};
		_startScreen.PcSettingsRequested += OpenPcSettings;
		// UNIFIED DEVICE CENTER (directive §14-20): the four Win+P projection modes, cast/print, a Bluetooth toggle (only when
		// radios are present), sound settings, and per removable-drive Open/Eject — all reusing existing services. Per-open
		// factory so removable drives + radio presence are current each time.
		_devicesPane = new CharmListPane("Devices", "Desktop", delegate
		{
			List<CharmListPane.Row> rows = new List<CharmListPane.Row>
			{
				new CharmListPane.Row(59380, "Duplicate", "Show the same on both screens", delegate { DeviceActions.Display("/clone"); }),
				new CharmListPane.Row(59380, "Extend", "Extend across your screens", delegate { DeviceActions.Display("/extend"); }),
				new CharmListPane.Row(59380, "Second screen only", "Use the external display only", delegate { DeviceActions.Display("/external"); }),
				new CharmListPane.Row(59380, "PC screen only", "Use this display only", delegate { DeviceActions.Display("/internal"); }),
				new CharmListPane.Row(59240, "Play", "Cast to a wireless display or device", delegate { Keystroke.Chord(91, 75); }),
				new CharmListPane.Row(59209, "Print", "Print the current app", PrintForegroundApp)
			};
			if (NetCaps.RadiosPresent)
			{
				rows.Add(new CharmListPane.Row(59152, "Toggle Bluetooth", "Turn Bluetooth on or off", delegate { _ = RadioQuick.ToggleBluetooth(); }));
			}
			rows.Add(new CharmListPane.Row(59152, "Add a device", "Bluetooth & other devices", delegate { CharmListPane.Launch("ms-settings:bluetooth"); }));
			rows.Add(new CharmListPane.Row(59239, "Sound settings", "Output, input & volume", delegate { CharmListPane.Launch("ms-settings:sound"); }));
			foreach (string drive in DeviceActions.RemovableDrives())
			{
				string d = drive;
				rows.Add(new CharmListPane.Row(59152, "Open " + d, "Removable drive", delegate { DeviceActions.Open(d); }));
				rows.Add(new CharmListPane.Row(59152, "Eject " + d, "Safely remove hardware", delegate { DeviceActions.Eject(d); }));
			}
			return rows;
		});
		// CONTEXT-AWARE SHARE (directive §6/§22): compose rows from the app that was foreground when Charms opened — reliable
		// facts only (app name, window title, Explorer folder), via existing FileShell/Clipboard. Per-open factory.
		_sharePane = new CharmListPane("Share", "Desktop", delegate
		{
			List<CharmListPane.Row> rows = new List<CharmListPane.Row>
			{
				new CharmListPane.Row(59170, "Screenshot", "Capture the screen to a file & clipboard", CaptureScreenshot)
			};
			string? folder = ShareActions.ExplorerFolderPath();
			if (!string.IsNullOrEmpty(folder))
			{
				string f = folder;
				rows.Add(new CharmListPane.Row(59592, "Copy folder path", f, delegate { ShareActions.CopyText(f); }));
				rows.Add(new CharmListPane.Row(59222, "Open PowerShell here", f, delegate { FileShell.TerminalHere(f, powershell: true); }));
			}
			string title = ShareActions.ForegroundTitle();
			if (!string.IsNullOrEmpty(title))
			{
				string tt = title;
				rows.Add(new CharmListPane.Row(59592, "Copy window title", tt, delegate { ShareActions.CopyText(tt); }));
			}
			string app = ShareActions.ForegroundAppName();
			if (!string.IsNullOrEmpty(app))
			{
				string an = app;
				rows.Add(new CharmListPane.Row(59592, "Copy app name", an, delegate { ShareActions.CopyText(an); }));
			}
			rows.Add(new CharmListPane.Row(59161, "Find more apps in the Store", null, delegate { CharmListPane.Launch("ms-windows-store:"); }));
			return rows;
		});
		BootTimeline.Mark("CharmListPanes ctor");
		_charmsBar = new CharmsBar();
		BootTimeline.Mark("CharmsBar ctor");
		_charmsBar.StartRequested += ToggleStart;
		_charmsBar.SearchRequested += delegate
		{
			_searchPane.ShowPane();
		};
		_charmsBar.SettingsRequested += delegate
		{
			_settingsPane.ShowPane();
		};
		_charmsBar.DevicesRequested += delegate
		{
			_devicesPane.ShowPane();
		};
		_charmsBar.ShareRequested += delegate
		{
			_sharePane.ShowPane();
		};
		}
		catch (Exception exPanes)
		{
			Logger.Log("Charms/panes init failed (charms + search + settings pane degraded, shell continues): " + exPanes.Message);
		}
		Action topLeft = WindowUtil.OpenTaskView;
		try
		{
			_appSwitcher = new AppSwitcher();
			BootTimeline.Mark("AppSwitcher ctor");
			topLeft = delegate
			{
				if (ShellStyle.Edges)
				{
					_appSwitcher.ShowSwitcher();
				}
				else
				{
					WindowUtil.OpenTaskView();
				}
			};
			_appSwitcher.PinToStartRequested = delegate(string? exe, string name, string? appId)
			{
				((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
				{
					PinToActiveStart(exe, name, appId);
				}, Array.Empty<object>());
			};
			_appSwitcher.StartRequested = delegate
			{
				((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)new Action(ToggleStart), Array.Empty<object>());
			};
			_appSwitcher.RevealSettingRequested = delegate(bool on, string mode)
			{
				((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
				{
					SetSwitcherReveal(on, mode);
				}, Array.Empty<object>());
			};
			_appSwitcher.RevealSettingsPageRequested = delegate
			{
				((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
				{
					PcSettingsWindow.SetPendingLink("win81:pcsettings?page=taskbar&row=taskbar.switcheredge");
					OpenPcSettings(null);
				}, Array.Empty<object>());
			};
		}
		catch (Exception ex3)
		{
			Logger.Log("AppSwitcher init failed, keeping Task View: " + ex3.Message);
		}
		// the taskbar menu's Properties opens the launcher's own taskbar settings
		TaskbarContextMenu.OpenTaskbarProperties = delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				OpenPcSettings("taskbar");
			}, Array.Empty<object>());
		};
		FileContextMenu.PinToStart = delegate(string path, string? appId)
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				PinToActiveStart(path, string.Empty, appId);
			}, Array.Empty<object>());
		};
		FileContextMenu.PinToTaskbar = delegate(string path)
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				try
				{
					List<PinnedApp> list = TaskbarPins.Load();
					// A shortcut pins as its program (target, args, icon, "Start in"), the same shape as a drop on the bar;
					// a shortcut to a Store/AppsFolder app (no program file) pins as that app, like a drop of it.
					PinnedApp pin = path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
						? (TaskbarPins.FromDroppedPath(path) ?? ShellDropResolver.ResolveShortcutApp(path))
						: new PinnedApp
						{
							Name = Path.GetFileNameWithoutExtension(path),
							LaunchPath = path,
							ExePath = path
						};
					if (pin == null)
					{
						Logger.Log("pin-to-taskbar " + path + ": the shortcut does not point to a program or an app");
					}
					else if (!list.Any((PinnedApp p) => string.Equals(p.ExePath, path, StringComparison.OrdinalIgnoreCase) || string.Equals(p.LaunchPath, path, StringComparison.OrdinalIgnoreCase) || NativePinSync.LauncherKeys(p).Overlaps(NativePinSync.LauncherKeys(pin))))
					{
						list.Add(pin);
						TaskbarPins.Save(list);
						TaskbarWindow.ReloadPins();
					}
				}
				catch (Exception ex7)
				{
					Logger.Log("pin-to-taskbar " + path + ": " + ex7.Message);
				}
			}, Array.Empty<object>());
		};
		// Charms NO LONGER opens from the top-right / bottom-right hot corners — that caused constant accidental
		// activation (throwing the cursor toward Close, scrollbars, the clock or another monitor). Charms is now a
		// deliberate action only: the right-edge pull gesture (see CharmsEdgeGesture) or Win+C. RightCorners left
		// unset so the poll no longer triggers Charms. The switcher's reveal is the same kind of deliberate gesture by
		// default (top-left corner, then down); the old rest anywhere on the left edge is a choice.
		_switcherReveal = topLeft;
		_hotCorners = new HotCorners();
		WireSwitcherReveal(_hotCorners, settings, topLeft);
		// The only wired actions are SwitcherEdgeReveal-gated, so when reveal is off the 10Hz poll has nothing to do —
		// stop it entirely to cut idle CPU.
		_hotCorners.Enabled = settings.HotCornersEnabled && settings.SwitcherEdgeReveal;
		TaskbarWindow.SearchRequested += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				if (QuickSearch.Wanted(SettingsStore.FastSnapshot))
				{
					QuickSearch.Toggle();
				}
				else if (_searchPane.IsVisible)
				{
					_searchPane.HidePane();
				}
				else
				{
					_searchPane.ShowPane();
				}
			}, Array.Empty<object>());
		};
		TaskbarWindow.TaskViewRequested += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				if (_appSwitcher != null)
				{
					_appSwitcher.Toggle();
				}
				else
				{
					topLeft();
				}
			}, Array.Empty<object>());
		};
		// The boot cover never waits for its deadline on a path without bars (taskbar off, safe mode, Activate not run).
		((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)BootCover.IdleFallback, (DispatcherPriority)2, Array.Empty<object>());
		if (!settings.TaskbarEnabled)
		{
			MendNativeSoon();
		}
		_selfHealArgs = e.Args;   // stored so StartScreen can re-check after Profile.Load (dropped-tiles case)
		((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
		{
			MaybeSelfHealDegradedBoot(e.Args);
		}, (DispatcherPriority)2, Array.Empty<object>());
		ScheduleDominanceBackstop();   // re-assert dominant composition + native suppression if an early degraded read applied native
		AppLauncher.PrewarmIdentities();   // warm the packaged-app AUMID cache off-thread so the first app launch is instant
		// Native "Pin to taskbar" / "Pin to Start" made in Explorer's own menus -> our taskbar and Start. Started late,
		// once the taskbar and Start are up; reads run off the UI thread and the watchers cost nothing while idle.
		DispatcherTimer pinSyncDelay = new DispatcherTimer(DispatcherPriority.ApplicationIdle)
		{
			Interval = TimeSpan.FromSeconds(8.0)
		};
		pinSyncDelay.Tick += delegate
		{
			pinSyncDelay.Stop();
			StartNativePinSync();
			StartProgramsWatch();
			StartHabits();
		};
		pinSyncDelay.Start();
		// The cards on the desktop, once the shell itself stands: they are never waited for.
		DispatcherTimer widgetDelay = new DispatcherTimer(DispatcherPriority.ApplicationIdle)
		{
			Interval = TimeSpan.FromSeconds(1.5)
		};
		widgetDelay.Tick += delegate
		{
			widgetDelay.Stop();
			if (_isPrimary && !_safeMode)
			{
				Widgets.Start(((DispatcherObject)this).Dispatcher);
			}
		};
		widgetDelay.Start();
		// One coalesced shell clock (see ShellClock): heartbeat on every tick, the bars' refresh and fast checks, the
		// supervisor tick, idle maintenance and the native-host backstop, at a cadence that backs off when the user is
		// idle and nearly stops while the session is locked or the display is off.
		_idleMaintenance = new IdleMaintenance(AnyShellSurfaceOpen);
		_shellClock = new ShellClock(((DispatcherObject)this).Dispatcher);
		_shellClock.Heartbeat = Heartbeat.Beat;   // UI-thread liveness stamp (stays OUTSIDE every guard)
		_shellClock.Supervisor = delegate
		{
			if (!_profileSignalWatched && ShellProfileChangeSignal.TryConsume())
			{
				ApplyShellProfileSignal();
			}
			ShellSupervisor.Tick(_taskbar?.IsActive ?? false);
		};
		_shellClock.RefreshBars = delegate
		{
			_taskbar?.ClockRefreshAll();
		};
		_shellClock.FastBars = delegate
		{
			_taskbar?.ClockFastAll();
		};
		_shellClock.Telemetry = delegate
		{
			_taskbar?.ClockTelemetryAll();
		};
		_shellClock.Maintenance = OnShellMaintenance;
		_shellClock.Asleep = delegate(bool locked)
		{
			_idleMaintenance?.OnAsleep(locked);
		};
		Slipstream.Rest = RestForGame;
		Slipstream.InFront = delegate(bool on)
		{
			if (_winHook != null)
			{
				_winHook.NoWinKey = on && SettingsStore.FastSnapshot.SlipNoWinKey;
			}
		};
		Slipstream.SurfaceOpen = AnyShellSurfaceOpen;
		Slipstream.Begin();
		WorkModes.Changed += delegate
		{
			TaskbarWindow.ShowMode();
			ActionCenter.TilesChanged();
			NoticesWatch.ModeChanged();
		};
		EveningLight.Told += delegate { ((DispatcherObject)this).Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)ActionCenter.TilesChanged); };
		// (once the start is over: neither is worth making the bars wait for)
		DispatcherTimer modes = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2.5) };
		modes.Tick += delegate
		{
			modes.Stop();
			EveningLight.Begin();
			// Our own notifications: first the half that draws (Notices.Screen), then the one that hears. Before the focus modes, which ask who has them.
			Notices.Screen = new NoticesSurface();
			try { Notices.Engine = NoticesWatch.Begin(SafeMode); } catch (Exception ex) { Logger.Log("Notices: " + ex.GetType().Name + " " + ex.Message); }
			WorkModes.Begin();
		};
		modes.Start();
		_shellClock.ModeChanged = delegate(ShellClock.Mode was, ShellClock.Mode now)
		{
			Habits.Away(now != ShellClock.Mode.Active && now != ShellClock.Mode.Playing);
			if (now == ShellClock.Mode.Active)
			{
				WarmAgain();
			}
			else if (was == ShellClock.Mode.Active && now != ShellClock.Mode.Playing)
			{
				try { HabitAdvice.Idle(); } catch (Exception ex) { Logger.Log("Habits: " + ex.Message); }
			}
			if (was == ShellClock.Mode.Asleep && now != ShellClock.Mode.Asleep)
			{
				// Unlock or display-on: input typed on the lock screen or another desktop never reached the hooks.
				_hookLiveness.Grace(Environment.TickCount64);
				NoticesWatch.Woke();
				_taskbar?.ClockWakeAll();
				if (SettingsStore.FastSnapshot.SuspendNativeStart)
				{
					NativeHostWarden.RequestPass("wake");
				}
				_hotCorners?.CheckNow();
				EveningLight.ScreensChanged();
			}
		};
		_profileSignalWatched = ShellProfileChangeSignal.Watch(delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)new Action(ApplyShellProfileSignal), (DispatcherPriority)4, Array.Empty<object>());
		});
		WriteHeartbeat();   // initial stamp (section + file) so the watchdog has a baseline before it starts polling
		BootTimeline.Mark("first heartbeat");
		_shellClock.Start();
		UiStallWatch.Start(((DispatcherObject)this).Dispatcher);
		ClockWatch.Begin(((DispatcherObject)this).Dispatcher);
		SystemEvents.DisplaySettingsChanged += delegate
		{
			EveningLight.ScreensChanged();
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				ShowTools.ScreensChanged();
				TaskbarManager? taskbar = _taskbar;
				if (taskbar != null && taskbar.IsActive)
				{
					try
					{
						AppBar.ReassertHidden();
					}
					catch
					{
					}
				}
				Widgets.ScreensChanged();
			}, Array.Empty<object>());
		};
		((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
		{
			try
			{
				Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.Normal;
			}
			catch
			{
			}
		}, (DispatcherPriority)2, Array.Empty<object>());
		((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate { TaskbarContextMenu.Warm(); }, (DispatcherPriority)2, Array.Empty<object>());
		if (!_managed)
		{
			Task.Run(delegate
			{
				try
				{
					_watchdog = Process.Start(new ProcessStartInfo(Environment.ProcessPath, $"--watchdog {Environment.ProcessId}")
					{
						UseShellExecute = false,
						CreateNoWindow = true
					});
					Logger.Log($"Watchdog started pid={_watchdog?.Id}");
				}
				catch (Exception ex7)
				{
					Logger.Log("Watchdog start failed: " + ex7.Message);
				}
			});
		}
		if (e.Args.Contains("--samplewin"))
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)new Action(Win81Window.ShowSample), (DispatcherPriority)6, Array.Empty<object>());
		}
		BootTimeline.Mark("before hook ctor");
		_winHook = new WinKeyHook
		{
			ReplaceStartButton = settings.ReplaceStartMenu,
			ReplaceDesktopMenu = settings.ReplaceDesktopMenu,
			ReplaceExplorerShortcut = settings.DominantMode,
			DominantMode = settings.DominantMode,
			StandsBack = ShellProfileManager.StandsBack(settings)
		};
		BootTimeline.Mark("hook ctor");
		ApplyTaskManagerKeys();
		ApplyRunKeys();
		// Hot corners: armed by the mouse hook's zone changes instead of a 10 Hz poll; the poll comes back whenever the
		// mouse hook is not installed.
		_winHook.HooksInstalled += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				WinKeyHook? hook = _winHook;
				if (hook != null && hook.MouseHookActive)
				{
					_hotCorners?.AttachHook(hook);
				}
			}, Array.Empty<object>());
		};
		_winHook.HookInstallFailed += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				_hotCorners?.DetachHook();
			}, Array.Empty<object>());
		};
		if (_winHook.MouseHookActive)
		{
			_hotCorners?.AttachHook(_winHook);
		}
		_winHook.WinTapped += delegate
		{
			int pressTime = Environment.TickCount;
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				ToggleStartAt(pressTime, "win");
			}, Array.Empty<object>());
		};
		_winHook.WinCTapped += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				// the charms are Windows 8.1's; the other styles have the Action Center in their place
				if (ShellStyle.Edges)
				{
					_charmsBar?.ToggleCharms();
				}
				else
				{
					ToggleActionCenterFromKeyboard();
				}
			}, Array.Empty<object>());
		};
		_winHook.WinITapped += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)new Action(OpenPcSettings), Array.Empty<object>());
		};
		// Panic / escape hatch (Ctrl+Alt+Shift+Backspace): cleanly exit the launcher and hand the desktop back to the
		// native Windows shell. ExitApp writes the clean-exit marker (supervisor stands down until next reboot), reverts
		// composition, resumes the suspended native hosts and shows the native taskbar — the safe "give me Windows back".
		_winHook.PanicRestore += delegate
		{
			_exitReason = "panic hotkey";
			Logger.Log("Panic hotkey (Ctrl+Alt+Shift+Backspace): restoring native shell and exiting.");
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)new Action(ExitApp), Array.Empty<object>());
		};
		_winHook.RescueAsked += delegate { Rescue.Open(); };
		Rescue.Listen(delegate { RestartShell("asked on the rescue page"); }, delegate
		{
			_exitReason = "rescue page";
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)new Action(ExitApp), Array.Empty<object>());
		});
		BlackScreen.Start();
		Rescue.KeepShortcutLater();
		_winHook.WinETapped += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				if (!FileBrowser.TryShow())
				{
					try
					{
						// Off the UI thread: synchronous ShellExecuteEx can freeze the whole shell on a cold/loaded system.
						ShellLaunch.Run(delegate
						{
							if (!FileShell.TryOpenExplorerWindow())
							{
								Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
							}
						});
					}
					catch (Exception ex)
					{
						Logger.Log("Win+E fallback failed: " + ex.Message);
					}
				}
			}, Array.Empty<object>());
		};
		_winHook.WinTabTapped += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				_appSwitcher?.CycleOrShow();
			}, Array.Empty<object>());
		};
		_winHook.WinSTapped += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				if (QuickSearch.Wanted(SettingsStore.FastSnapshot))
				{
					QuickSearch.Toggle();
				}
				else
				{
					_searchPane.ShowPane();
				}
			}, Array.Empty<object>());
		};
		_winHook.WinATapped += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				ToggleActionCenterFromKeyboard();
			}, Array.Empty<object>());
		};
		_winHook.WinSnapLeft += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				SnapSide(left: true);
			}, Array.Empty<object>());
		};
		_winHook.WinSnapRight += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				SnapSide(left: false);
			}, Array.Empty<object>());
		};
		_winHook.WinZTapped += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate { SnapLayouts.Instance?.Ask(); }, Array.Empty<object>());
		};
		_winHook.WinMoveLeft += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				SnapService.MoveForegroundToNeighbor(left: true);
			}, Array.Empty<object>());
		};
		_winHook.WinMoveRight += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				SnapService.MoveForegroundToNeighbor(left: false);
			}, Array.Empty<object>());
		};
		_winHook.StartButtonClicked += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)new Action(ToggleStart), Array.Empty<object>());
		};
		_winHook.VolumeUp += delegate
		{
			AdjustVolume(2);
		};
		_winHook.VolumeDown += delegate
		{
			AdjustVolume(-2);
		};
		_winHook.VolumeMute += delegate
		{
			Task.Run(delegate
			{
				try
				{
					_osdAudio.ToggleMute();
					bool muted = _osdAudio.GetMute();
					int pct = (int)Math.Round(_osdAudio.GetVolume() * 100f);
					((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
					{
						OsdService.ShowVolume(pct, muted);
					}, Array.Empty<object>());
				}
				catch (Exception ex7)
				{
					Logger.Log("Volume mute: " + ex7.Message);
				}
			});
		};
		// Audio endpoint init does a full COM activation (CoCreateInstance MMDeviceEnumerator -> GetDefaultAudioEndpoint
		// -> Activate IAudioEndpointVolume) which can stall on cold boot while audiosrv is still starting. Off the
		// first-paint path; volume keys arm a beat later (HandleVolumeKeys is volatile — imperceptible).
		Task.Run(delegate
		{
			try
			{
				_osdAudio.GetVolume();
				_winHook.HandleVolumeKeys = true;
			}
			catch (Exception ex4)
			{
				Logger.Log("Volume keys left native (audio init failed): " + ex4.Message);
			}
		});
		// Presses on any bar's Action Center button belong to ActionCenter.Toggle, never to its light-dismiss.
		ActionCenter.IsToggleButtonAt = (int x, int y) => _taskbar?.HitsActionCenterButton(x, y) == true;
		// The clock and volume flyouts share the Action Center's place at the tray end: they close (no animation) before it shows.
		ActionCenter.BeforeShow = () => _taskbar?.CloseTrayFlyouts(animate: false);
		// Presses on a Start button (the launcher's or the native one) belong to the Win7 Start toggle, never to its light dismiss.
		Win7StartMenu.IsStartButtonAt = (int x, int y) => _taskbar?.HitsStartButton(x, y) == true || _winHook?.HitsNativeStartButtonSnapshot(x, y) == true;
		_winHook.GlobalLeftDown += delegate(int x, int y, int downTime)
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				_taskbar?.CloseFlyoutsOutside(x, y);
				TaskbarWindow.CloseContextMenuOnOutsideClick(x, y);
				ActionCenter.CloseOnOutsideClick(x, y, downTime, leftButton: true);
				_win7Start?.CloseOnOutsideClick(x, y, downTime, leftButton: true);
			}, Array.Empty<object>());
		};
		_winHook.GlobalRightDown += delegate(int x, int y, int downTime)
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				_taskbar?.CloseFlyoutsOutside(x, y);
				TaskbarWindow.CloseContextMenuOnOutsideClick(x, y);
				ActionCenter.CloseOnOutsideClick(x, y, downTime, leftButton: false);
				_win7Start?.CloseOnOutsideClick(x, y, downTime, leftButton: false);
			}, Array.Empty<object>());
		};
		_winHook.GlobalMouseWheel += delegate(int x, int y, int delta)
		{
			return _taskbar?.TryRouteGlobalFlyoutMouseWheel(x, y, delta) == true;
		};
		// The clock and volume flyouts never take the foreground: their keys (Escape, the arrows, PageUp / PageDown, Home)
		// come from the hook while one is open.
		_winHook.GlobalFlyoutKey += delegate(int vk)
		{
			return _taskbar?.TryRouteGlobalFlyoutKey(vk) == true;
		};
		_winHook.DesktopRightClick += delegate(int x, int y)
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				_taskbar?.ShowDesktopMenu(x, y);
			}, Array.Empty<object>());
		};
			_winHook.DesktopIconRightClick += delegate(int x, int y, DesktopPick pick)
			{
				((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
				{
					_taskbar?.ShowFileMenu(x, y, pick);
				}, Array.Empty<object>());
			};
		// Deliberate right-edge -> left DRAG opens Charms (replacing the removed hot corners): it arms only on a
		// mouse-down inside the thin OUTER-right edge zone, tracks the pointer progressively, and completes/cancels on
		// release. Disabled under a true-fullscreen app. Win+C (above) still toggles it instantly.
		if (!_safeMode && settings.EdgeCharms)
		{
		try
		{
		_charmsGesture = new CharmsEdgeGesture(_winHook)
		{
			OnProgress = delegate(double reveal)
			{
				((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate { _charmsBar?.TrackReveal(reveal); }, Array.Empty<object>());
			},
			OnCommit = delegate(bool open)
			{
				((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate { _charmsBar?.FinishReveal(open); }, Array.Empty<object>());
			},
			IsBlocked = () => TaskbarWindow.AnyFullscreenForeground() || ShellProfileManager.StandsBack(SettingsStore.FastSnapshot)
		};
		}
		catch (Exception exGesture) { Logger.Log("Charms edge gesture init failed: " + exGesture.Message); }
		}
		// Once, 12 s after the start: what the start itself needed and nobody uses any more (icons, tiles, the wallpaper) is given
		// back. Only the managed memory. The pages stay until the PC is left alone for a minute (IdleMaintenance): given back here
		// they had to be read again from a disk that is busiest at the sign-in, and on a small PC the bars stood still for seconds.
		DispatcherTimer bootTrim = new DispatcherTimer((DispatcherPriority)4)
		{
			Interval = TimeSpan.FromSeconds(12.0)
		};
		int bootTrimWaits = 0;
		bootTrim.Tick += delegate
		{
			// The blocking collection also pauses the managed input hook: wait (up to a minute) for a second without input.
			if (ShellClock.InputIdleMs() < 1000L && ++bootTrimWaits < 60)
			{
				bootTrim.Interval = TimeSpan.FromSeconds(1.0);
				return;
			}
			bootTrim.Stop();
			System.Threading.ThreadPool.UnsafeQueueUserWorkItem(delegate
			{
				try
				{
					// Aggressive (blocking + compacting) so the GC also decommits its free regions.
					GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
				}
				catch
				{
				}
			}, null);
		};
		bootTrim.Start();
		// Pre-warm our Start screen off the first-open critical path. A few seconds after boot — once the taskbar and
		// first paint are up — force one off-screen layout pass so the FIRST real Start open is instant instead of
		// paying WPF's first measure/arrange of the whole tile board + the initial tile-icon decode on the user's
		// click (this is why the first open used to lag the already-warm taskbar). Background priority; never shown.
		DispatcherTimer startWarm = new DispatcherTimer((DispatcherPriority)4)
		{
			Interval = TimeSpan.FromSeconds(2.0)   // warm the Start board sooner so an early first open is already fast
		};
		startWarm.Tick += delegate
		{
			startWarm.Stop();
			try
			{
				_startScreen?.Prewarm();
			}
			catch
			{
			}
		};
		startWarm.Start();
		// Safe-mode never-stuck guarantee: after ~90s of sustained health (the shell timer has been stamping the
		// heartbeat every second the whole time = every subsystem initialized without crashing), clear the unhealthy-boot
		// counter so a one-off bad boot can never keep the shell in safe mode. If the process dies first, the counter is
		// simply left to escalate (correct). One-shot, Background priority, guarded.
		DispatcherTimer healthClear = new DispatcherTimer((DispatcherPriority)4)
		{
			Interval = TimeSpan.FromSeconds(90.0)
		};
		healthClear.Tick += delegate
		{
			healthClear.Stop();
			try
			{
				ClearUnhealthyBoots();
				if (_safeMode)
				{
					Logger.Log("[safe-mode] shell healthy for 90s; unhealthy-boot counter cleared (next boot returns to full mode).");
				}
			}
			catch
			{
			}
		};
		healthClear.Start();
		// Unless the user left Windows' own way: re-assert Fast Startup OFF at boot so "Shut down" always does a real full power-off
		// (not a hybrid shutdown that behaves like sleep on this box). Succeeds only when elevated (logon task runs
		// HighestAvailable); a manual non-elevated launch no-ops. Background, guarded, only writes if not already 0.
		if (settings.FullShutDown)
		{
			Task.Run((Action)PowerActions.EnsureFastStartupDisabled);
		}
		// Notifications are entirely Windows' own: undo the old quiet-hours tile's switch-off of every native toast
		// (ToastEnabled=0) once, and only when the launcher's own snapshot proves the switch-off was the launcher's.
		if (!SettingsStore.ReadOnlyDiagnostics && !PerfProbe.Active)
		{
			Task.Run((Action)NativeBanner.RestoreLegacySuppression);
		}
		// Defer SnapAssist (a full WPF Window + WinEvent hook + a registry write) off the first-paint path; it's only
		// needed when the user snaps a window. Background priority runs it right after paint; only assigned here and
		// disposed on exit, so nothing dereferences it in between.
		// 2026-09-07 (user): DISABLED. The launcher must not overlay or manage other apps' windows. The custom Snap
		// system (SnapAssist panel drawn over the empty half + SnapWatcher WinEvent hook watching every window move +
		// its native-SnapAssist registry override) is exactly the kind of DWM/window feature that acted unbidden and
		// drew a panel over a maximized window. It is removed; Windows' OWN native snap (and native snap assist) is
		// used untouched. Reversible: restore the SnapAssist/SnapWatcher construction to bring the custom snap back.
		// 2026-12-27 (user): asked for the choice of places at the screen edges, which Windows' own does not show while
		// the launcher runs. SnapLayouts gives it only when the user drags or snaps a window, and leaves Windows' own
		// settings alone.
		((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
		{
			try { SnapWatcher.EnsureNativeSnapAssistRestored(); }
			catch (Exception ex5) { Logger.Log("Native snap-assist restore failed: " + ex5.Message); }
			ApplySnapLayouts(SettingsStore.FastSnapshot.SnapLayouts);
			if (Array.IndexOf(e.Args, "--open-settings") >= 0)
			{
				// it was open before the restart, on this page
				OpenPcSettings(Array.Find(e.Args, a => a.StartsWith("--settings-page=", StringComparison.Ordinal))?.Substring(16) is { Length: > 0 } page && HubCatalog.Pages.Any(p => p.Id == page) ? page : "Launcher");
			}
		}, DispatcherPriority.Background, Array.Empty<object>());
		// Custom Win8.1 system icons are DISABLED (user directive): they kept fighting Windows' icon cache, so we always
		// keep the NATIVE This PC / Recycle Bin icons regardless of the ReplaceSystemIcons setting (the setting/profile
		// layer kept flipping it back on). Restore() is change-detected — it no-ops once already native, so it never
		// wipes the icon cache on a normal boot. RE-ENABLED 2026-09-04 with AUTHENTIC imageres icons (This PC / Recycle Bin),
		// honoring the ReplaceSystemIcons setting. Apply is change-detected: it does a ONE-TIME icon-cache refresh when the
		// authentic icons first apply, then no-ops on later boots (so it won't re-nuke the cache every boot).
		Task.Run((Action)(() => { try { SystemIcons81.Sync(SettingsStore.Load()); } catch (Exception ex) { Logger.Log("[sysicons] boot: " + ex.Message); } }));
		// Our own tray flag: the first use of GDI+ and a synchronous send to whichever Shell_TrayWnd wins, so a Background op,
		// queued before the tray menu that attaches to it. Every use of _trayIcon is guarded for null.
		// Fault isolation: an icon-factory fault must not take anything else with it; the tray is non-core.
		((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
		{
			try
			{
				_trayIcon = new NotifyIcon
				{
					Icon = StartLogo.TrayIcon(32),
					Text = Brand.Name,
					Visible = true
				};
				BootTimeline.Mark("NotifyIcon");
				_trayIcon.DoubleClick += delegate
				{
					((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
					{
						if (ShellProfileManager.StandsBack(SettingsStore.FastSnapshot))
						{
							OpenPcSettings("Launcher");   // the way back from Windows' own shell
						}
						else
						{
							ToggleStart();
						}
					}, Array.Empty<object>());
				};
				StartLogo.Changed += delegate { TaskbarWindow.RaiseTaskbarColorChanged(invalidateWallpaper: false); };
				// Re-tint the tray flag to the Start-menu accent whenever the theme changes (sync with Start).
				TaskbarWindow.AccentChanged += delegate
				{
					((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
					{
						try
						{
							if (_trayIcon != null)
							{
								System.Drawing.Icon prev = _trayIcon.Icon;
								_trayIcon.Icon = StartLogo.TrayIcon(32);
								prev?.Dispose();
							}
						}
						catch (Exception exRt) { Logger.Log("Tray icon re-tint failed: " + exRt.Message); }
					}, DispatcherPriority.Background, Array.Empty<object>());
				};
			}
			catch (Exception exTray)
			{
				Logger.Log("Tray icon init failed (tray menu unavailable, shell continues): " + exTray.Message);
			}
		}, DispatcherPriority.Background, Array.Empty<object>());
		// These three submenu roots are hoisted to method scope because the AutoLockItem/ColorItem/MakeDensity local
		// functions capture them; the deferred build closure below assigns them.
		ToolStripMenuItem autoLockMenu = null!;
		ToolStripMenuItem colorMenu = null!;
		ToolStripMenuItem tileSize = null!;
		// Suppress native Start/Search a beat sooner: post it as its own Background op queued BEFORE the ~680-line menu
		// build below (it used to sit at that closure's TAIL, so native stayed live until the whole menu finished).
		// Idempotent + re-asserted by the 4s/12s dominance backstops; resume-on-exit safety net untouched.
		if (settings.SuspendNativeStart)
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				try { NativeShell.SuspendShellHosts(); } catch { }
				BootTimeline.Mark("hosts suspended");
			}, DispatcherPriority.Background, Array.Empty<object>());
		}
		// Defer the ~680-line tray menu build off the synchronous startup path — taskbar first-paint is gated behind
		// OnStartup returning, and this menu is only needed on right-click. Background priority runs it right after paint.
		((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
		{
		ContextMenuStrip menu = new ContextMenuStrip();
		// 8.1 Metro look, synced to the Start-menu theme (the renderer reads the theme live). The tray menu is the only
		// WinForms ToolStrip in this WPF app, so setting the global ToolStripManager.Renderer is safe and is what makes
		// SUBMENUS (which default to ManagerRenderMode) inherit the Metro style too.
		Win81TrayMenuRenderer metroRenderer = new Win81TrayMenuRenderer();
		ToolStripManager.Renderer = metroRenderer;
		menu.Renderer = metroRenderer;
		menu.BackColor = TrayMetro.Bg;
		menu.ForeColor = TrayMetro.Fg;
		menu.ShowImageMargin = true;   // keep the gutter so checkmarks/radios on the toggle items still render
		menu.Font = TrayMenuMetrics.CreateFont();
		// Nine top-level rows. Every launcher setting that used to be listed here lives in PC settings > Launcher
		// ("Launcher settings..."); the live tiles and the pin sync are under More.
		ToolStripMenuItem cornersItem = null!, charmsItem = null!, liveTiles = null!;
		bool syncingCorners = false;
		menu.Opening += delegate
		{
			ForegroundContext.Capture();
			// what only Windows 8.1 has is left out of the other styles
			if (charmsItem != null && liveTiles != null && cornersItem != null)
			{
				charmsItem.Available = ShellStyle.Edges;
				cornersItem.Available = ShellStyle.Edges || SettingsStore.FastSnapshot.HotCornersEnabled && SettingsStore.FastSnapshot.SwitcherEdgeReveal;
				liveTiles.Available = !SettingsStore.FastSnapshot.Win7StartMenuEnabled;
			}
			// PC settings can change hot corners meanwhile: show the current value without writing it back
			try
			{
				bool cornersOn = SettingsStore.FastSnapshot.HotCornersEnabled;
				if (cornersItem != null && cornersItem.Checked != cornersOn)
				{
					syncingCorners = true;
					cornersItem.Checked = cornersOn;
				}
			}
			catch
			{
			}
			finally
			{
				syncingCorners = false;
			}
			// rows and separators for the DPI of the monitor the menu last showed on (the strip moves between monitors)
			TrayMenuMetrics.Apply(menu);
		};
		// Four rows; what is used once in a while sits under More.
		ToolStripMenuItem moreMenu = new ToolStripMenuItem("More");
		ToolStripMenuItem openStartItem = new ToolStripMenuItem("Open Start")
		{
			ShortcutKeyDisplayString = "Win"
		};
		openStartItem.Click += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)new Action(ToggleStart), Array.Empty<object>());
		};
		menu.Items.Add(openStartItem);
		charmsItem = new ToolStripMenuItem("Charms")
		{
			ShortcutKeyDisplayString = "Win+C"
		};
		charmsItem.Click += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				_charmsBar?.ToggleCharms();
			}, Array.Empty<object>());
		};
		moreMenu.DropDownItems.Add(charmsItem);
		// No shortcut shown: this is the launcher's own lock overlay, while Win+L is Windows' secure lock.
		ToolStripMenuItem lockItem = new ToolStripMenuItem("Lock screen");
		lockItem.Click += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)new Action(LockScreen.Show), Array.Empty<object>());
		};
		moreMenu.DropDownItems.Add(lockItem);
		_idleAutoLock = new IdleAutoLock();
		_idleAutoLock.SetMinutes(settings.AutoLockMinutes);
		// Look: light, dark and Dark rest, one hover away (radio items)
		ToolStripMenuItem seasonalMenu = new ToolStripMenuItem("Look");
		foreach ((string seasonId, string seasonLabel, _) in Looks.Choices)
		{
			string sid = seasonId;
			ToolStripMenuItem seasonItem = new ToolStripMenuItem(seasonLabel)
			{
				Tag = sid
			};
			TrayMenuMetrics.MarkRadio(seasonItem);
			seasonItem.Click += async delegate
			{
				seasonalMenu.Enabled = false;
				try
				{
					SeasonalResult r = await Looks.ApplyAsync(sid);
					ApplySeasonalLive();
					if (!r.Success)
					{
						// log only (PC Settings shows the seasonal status inline); the launcher shows no toasts of its own
						Logger.Log("Seasonal: tray change could not apply '" + sid + "': " + r.Message);
					}
				}
				catch (Exception exSeason)
				{
					Logger.Log("Seasonal: tray change failed: " + exSeason.Message);
				}
				finally
				{
					seasonalMenu.Enabled = true;
				}
			};
			seasonalMenu.DropDownItems.Add(seasonItem);
		}
		seasonalMenu.DropDownOpening += delegate
		{
			string want = Looks.Now;
			foreach (ToolStripItem item in seasonalMenu.DropDownItems)
			{
				if (item is ToolStripMenuItem mi)
				{
					mi.Checked = string.Equals(mi.Tag as string, want, StringComparison.Ordinal);
				}
			}
		};
		moreMenu.DropDownItems.Add(seasonalMenu);
		cornersItem = new ToolStripMenuItem("Screen corners")
		{
			Checked = settings.HotCornersEnabled,
			CheckOnClick = true
		};
		cornersItem.CheckedChanged += delegate
		{
			if (syncingCorners)
			{
				return;
			}
			SettingsStore.Update(delegate(AppSettings appSettings)
			{
				appSettings.HotCornersEnabled = cornersItem.Checked;
			});
			// Route through the gated hook (stays in sync with PC Settings; keeps the SwitcherEdgeReveal gate so the
			// 10Hz poll never restarts with nothing to do; adds the null-guard the direct assignment lacked).
			ApplyHotCorners(cornersItem.Checked);
		};
		moreMenu.DropDownItems.Add(cornersItem);
		ToolStripMenuItem launcherSettingsItem = new ToolStripMenuItem("Launcher settings")
		{
			ToolTipText = "Startup, shell takeover, taskbar, Start screen, appearance, motion and recovery (PC settings > Launcher)."
		};
		launcherSettingsItem.Click += delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				OpenPcSettings("Launcher");
			}, Array.Empty<object>());
		};
		menu.Items.Add(launcherSettingsItem);
		// Style: Windows 11, macOS, Windows 8.1, Windows 7 or Windows itself, and the user's own setup once one was kept
		ToolStripMenuItem styleMenu = new ToolStripMenuItem("Style");
		foreach (ShellProfileDescriptor style in ShellProfileManager.Profiles.Append(ShellProfileManager.OwnSetup))
		{
			ToolStripMenuItem styleItem = new ToolStripMenuItem(style.Name)
			{
				Tag = style.Id,
				ToolTipText = style.Summary
			};
			TrayMenuMetrics.MarkRadio(styleItem);
			styleItem.Click += async delegate { await ShellProfileManager.ApplyAsync((string)styleItem.Tag); };
			styleMenu.DropDownItems.Add(styleItem);
		}
		styleMenu.DropDownOpening += delegate
		{
			ShellProfileStatus now = ShellProfileManager.Known;
			foreach (ToolStripMenuItem item in styleMenu.DropDownItems.OfType<ToolStripMenuItem>())
			{
				item.Checked = string.Equals(item.Tag as string, now.ActiveProfileId, StringComparison.OrdinalIgnoreCase);
				item.Available = !string.Equals(item.Tag as string, ShellProfileIds.Custom, StringComparison.OrdinalIgnoreCase) || now.HasOwnSetup;
			}
		};
		menu.Items.Add(styleMenu);
		// The Share charm's screenshot tool is chosen in PC settings; the first-run detection stays here.
		if (string.IsNullOrWhiteSpace(settings.ScreenshotApp))
		{
			string detected = DetectScreenshotApp();
			if (detected != null)
			{
				settings.ScreenshotApp = detected;
				SettingsStore.Update(delegate(AppSettings appSettings)
				{
					appSettings.ScreenshotApp = detected;
				});
			}
		}
		liveTiles = new ToolStripMenuItem("Add live tile");
		liveTiles.DropDownItems.Add("Clock", null, delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				_startScreen.AddLiveTile(LiveKind.Clock);
			}, Array.Empty<object>());
		});
		liveTiles.DropDownItems.Add("Calendar", null, delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				_startScreen.AddLiveTile(LiveKind.Calendar);
			}, Array.Empty<object>());
		});
		liveTiles.DropDownItems.Add("Weather", null, delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				_startScreen.AddLiveTile(LiveKind.Weather);
			}, Array.Empty<object>());
		});
		liveTiles.DropDownItems.Add("Photos", null, delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				_startScreen.AddLiveTile(LiveKind.Photo);
			}, Array.Empty<object>());
		});
		liveTiles.DropDownItems.Add("Mail", null, delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				_startScreen.AddLiveTile(LiveKind.Mail);
			}, Array.Empty<object>());
		});
		liveTiles.DropDownItems.Add("Agenda", null, delegate
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				_startScreen.AddLiveTile(LiveKind.Agenda);
			}, Array.Empty<object>());
		});
		liveTiles.DropDownItems.Add("News", null, delegate { Dispatcher.BeginInvoke(new Action(PinNewsTile)); });
		liveTiles.DropDownItems.Add("News sources...", null, delegate { Dispatcher.BeginInvoke(new Action(OpenNews)); });
		liveTiles.DropDownItems.Add(new ToolStripSeparator());
		ToolStripMenuItem cityItem = new ToolStripMenuItem("Weather city: " + settings.WeatherCity + "...");
		cityItem.Click += delegate
		{
			string text = PromptForCity(settings.WeatherCity);
			if (!string.IsNullOrWhiteSpace(text))
			{
				settings.WeatherCity = text.Trim();
				SettingsStore.Update(delegate(AppSettings appSettings)
				{
					appSettings.WeatherCity = settings.WeatherCity;
				});
				cityItem.Text = "Weather city: " + settings.WeatherCity + "...";
				((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
				{
					_startScreen.SetWeatherCity(settings.WeatherCity);
				}, Array.Empty<object>());
			}
		};
		liveTiles.DropDownItems.Add(cityItem);
		ToolStripMenuItem weatherUnitsItem = new ToolStripMenuItem("Weather units");
		string activeWeatherUnits = string.Equals(settings.WeatherUnits, "F", StringComparison.OrdinalIgnoreCase) ? "F" : "C";
		ToolStripMenuItem celsiusItem = new ToolStripMenuItem("Celsius") { Checked = activeWeatherUnits == "C" };
		TrayMenuMetrics.MarkRadio(celsiusItem);
		ToolStripMenuItem fahrenheitItem = new ToolStripMenuItem("Fahrenheit") { Checked = activeWeatherUnits == "F" };
		TrayMenuMetrics.MarkRadio(fahrenheitItem);
		Action<string> setWeatherUnits = delegate(string units)
		{
			settings.WeatherUnits = units;
			celsiusItem.Checked = units == "C";
			fahrenheitItem.Checked = units == "F";
			SettingsStore.Update(delegate(AppSettings appSettings) { appSettings.WeatherUnits = units; });
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				_startScreen.SetWeatherUnits(units);
			}, Array.Empty<object>());
		};
		celsiusItem.Click += delegate { setWeatherUnits("C"); };
		fahrenheitItem.Click += delegate { setWeatherUnits("F"); };
		weatherUnitsItem.DropDownItems.Add(celsiusItem);
		weatherUnitsItem.DropDownItems.Add(fahrenheitItem);
		liveTiles.DropDownItems.Add(weatherUnitsItem);
		moreMenu.DropDownItems.Add(liveTiles);
		ToolStripMenuItem syncPinsItem = new ToolStripMenuItem("Sync pins from Windows taskbar")
		{
			ToolTipText = "Mirror the apps currently pinned to your Windows taskbar."
		};
		syncPinsItem.Click += delegate
		{
			List<PinnedApp> list = TaskbarPins.ImportFromNative();
			if (list.Count > 0)
			{
				TaskbarPins.Save(list);
				((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
				{
					TaskbarWindow.ReloadPins();
				}, Array.Empty<object>());
			}
		};
		moreMenu.DropDownItems.Add(syncPinsItem);
		ToolStripMenuItem modsItem = new ToolStripMenuItem("Customize (mods folder)")
		{
			ToolTipText = "Your own menu rows and dark colours, in plain text files with examples."
		};
		modsItem.Click += delegate { Mods.OpenFolder(); };
		moreMenu.DropDownItems.Add(modsItem);
		menu.Items.Add(moreMenu);
		_startScreen.SetWeatherCity(settings.WeatherCity);
		_startScreen.SetWeatherUnits(settings.WeatherUnits);
		menu.Items.Add(new ToolStripSeparator());
		moreMenu.DropDownItems.Add("Restart Explorer", null, delegate
		{
			ShellRestart.RestartExplorer();
		});
		menu.Items.Add("Exit (back to the Windows taskbar)", null, delegate
		{
			_exitReason = "tray menu Exit";
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)new Action(ExitApp), Array.Empty<object>());
		});
		TrayMenuMetrics.Apply(menu);
		if (_trayIcon != null) { _trayIcon.ContextMenuStrip = menu; }
		}, (DispatcherPriority)4, Array.Empty<object>());
		_idleTrimTimer = new DispatcherTimer((DispatcherPriority)2)
		{
			Interval = TimeSpan.FromMilliseconds(45000L)
		};
		_idleTrimTimer.Tick += delegate
		{
			_idleTrimTimer.Stop();
			try
			{
			StartScreen? startScreen = _startScreen;
			if ((startScreen == null || !startScreen.IsVisible) && _win7Start?.IsVisible != true)
			{
				CharmsBar? charmsBar = _charmsBar;
				if (charmsBar == null || !charmsBar.IsVisible)
				{
					bool releasedApps = startScreen?.ReleaseIdleResources() == true;
					if (releasedApps)
					{
						GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: false);
					}
					// Suspended hosts were trimmed once when suspended (NativeHostWarden); running ones are trimmed off the
					// UI thread (three process enumerations used to run here).
					if (!SettingsStore.FastSnapshot.SuspendNativeStart)
					{
						System.Threading.Tasks.Task.Run(delegate
						{
							try { NativeShell.TrimHosts(); } catch { }
						});
					}
				}
			}
			}
			catch (Exception exTrim)
			{
				Logger.Log("idle trim failed (best-effort, skipped one cycle): " + exTrim.Message);
			}
		};
		_startScreen.IsVisibleChanged += (DependencyPropertyChangedEventHandler)delegate
		{
			ScheduleIdleTrim();
		};
		_startScreen.IsVisibleChanged += (DependencyPropertyChangedEventHandler)delegate
		{
			TaskbarWindow.RaiseStartOpen(_startScreen.IsVisible || _win7Start?.IsOpen == true);
			// Gate the global Start-button click hook while Metro Start is open so the Apps down-arrow (and tiles)
			// in the bottom-left are never swallowed as a Start toggle back to Desktop.
			if (_winHook != null)
			{
				_winHook.StartOpen = _startScreen.IsVisible;
			}
		};
		// _charmsBar may be null if the panes/charms ctor was caught (fault isolation). Guard the synchronous
		// IsVisibleChanged wire-ups so a failed charms bar degrades instead of crashing the pre-dispatcher boot body.
		if (_charmsBar != null)
		{
			_charmsBar.IsVisibleChanged += (DependencyPropertyChangedEventHandler)delegate
			{
				ScheduleIdleTrim();
			};
			_charmsBar.IsVisibleChanged += (DependencyPropertyChangedEventHandler)delegate
			{
				TaskbarWindow.RaiseCharmsOpen(_charmsBar.IsVisible);
			};
		}
		if (e.Args.Contains("--start"))
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				_startScreen.QaKeepOpen = true;
				_startScreen.ShowStart();
			}, (DispatcherPriority)6, Array.Empty<object>());
		}
		else if (e.Args.Contains("--apps"))
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				_startScreen.QaKeepOpen = true;
				_startScreen.ShowAppsList();
			}, (DispatcherPriority)6, Array.Empty<object>());
		}
		else if (e.Args.Contains("--speedtest"))
		{
			int n3 = 0;
			DispatcherTimer t = new DispatcherTimer
			{
				Interval = TimeSpan.FromMilliseconds(2000L)
			};
			t.Tick += delegate
			{
				if (_startScreen.IsVisible)
				{
					_startScreen.HideStart();
				}
				else
				{
					WinKeyHook.LastTriggerTs = Stopwatch.GetTimestamp();
					ToggleStart();
				}
				if (++n3 > 8)
				{
					t.Stop();
					Shutdown();
				}
			};
			t.Start();
		}
		else if (e.Args.Contains("--show") || (e.Args.Contains("--autostart") && settings.BootToStart))
		{
			WinKeyHook.LastTriggerTs = Stopwatch.GetTimestamp();
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)new Action(ToggleStart), Array.Empty<object>());
		}
		else
		{
			ScheduleIdleTrim();
		}
		Dispatcher.BeginInvoke(new Action(ActionCenter.Prewarm), DispatcherPriority.ApplicationIdle);
		Dispatcher.BeginInvoke(new Action(SwitchPanel.Prewarm), DispatcherPriority.ApplicationIdle);
		if (SettingsStore.FastSnapshot.Win7StartMenuEnabled)
		{
			// The opt-in Win7 menu is built at idle and kept hidden, so its first open is as fast as a warm one.
			Dispatcher.BeginInvoke(new Action(PrewarmWin7Start), DispatcherPriority.ApplicationIdle);
		}
		((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
		{
			BootTimeline.Mark("first Loaded turn");
		}, (DispatcherPriority)6, Array.Empty<object>());
		BootTimeline.Mark("OnStartup exit");
		ToolStripMenuItem AutoLockItem(string text, int minutes)
		{
			ToolStripMenuItem it2 = new ToolStripMenuItem(text)
			{
				Checked = (settings.AutoLockMinutes == minutes)
			};
			it2.Click += delegate
			{
				foreach (ToolStripMenuItem toolStripMenuItem in autoLockMenu.DropDownItems)
				{
					toolStripMenuItem.Checked = false;
				}
				it2.Checked = true;
				settings.AutoLockMinutes = minutes;
				SettingsStore.Update(delegate(AppSettings appSettings)
				{
					appSettings.AutoLockMinutes = minutes;
				});
				_idleAutoLock.SetMinutes(minutes);
			};
			return it2;
		}
		ToolStripMenuItem ColorItem(string text, string text2)
		{
			ToolStripMenuItem it2 = new ToolStripMenuItem(text)
			{
				Checked = (settings.TaskbarColorMode == text2)
			};
			it2.Click += delegate
			{
				foreach (ToolStripMenuItem toolStripMenuItem in colorMenu.DropDownItems)
				{
					toolStripMenuItem.Checked = false;
				}
				it2.Checked = true;
				SettingsStore.Update(delegate(AppSettings appSettings)
				{
					appSettings.TaskbarColorMode = text2;
				});
				((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)new Action(TaskbarWindow.RaiseTaskbarColorChanged), Array.Empty<object>());
			};
			return it2;
		}
		ToolStripMenuItem MakeDensity(string text, double scale)
		{
			ToolStripMenuItem item2 = new ToolStripMenuItem(text)
			{
				Checked = (Math.Abs(settings.TileScale - scale) < 0.01)
			};
			item2.Click += delegate
			{
				foreach (ToolStripMenuItem toolStripMenuItem in tileSize.DropDownItems)
				{
					toolStripMenuItem.Checked = false;
				}
				item2.Checked = true;
				SettingsStore.Update(delegate(AppSettings appSettings)
				{
					appSettings.TileScale = scale;
				});
				((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
				{
					_startScreen.SetTileDensity(scale);
				}, Array.Empty<object>());
			};
			return item2;
		}
		ToolStripMenuItem ModeItem(string text, string text2)
		{
			ToolStripMenuItem it2 = new ToolStripMenuItem(text)
			{
				Tag = text2,   // used by deskComp.DropDownOpening to recompute the checkmark live
				Checked = (CompositionProfiles.Resolve(DesktopComposition.Mode).Id == CompositionProfiles.Resolve(text2).Id)
			};
			it2.Click += delegate
			{
				DesktopComposition.SetMode(text2);   // check marks refresh on next DropDownOpening
			};
			return it2;
		}
		static void Open(string file, string? args = null)
		{
			try
			{
				Process.Start(new ProcessStartInfo(file, args ?? "")
				{
					UseShellExecute = true
				});
			}
			catch (Exception ex7)
			{
				Logger.Log("open " + file + ": " + ex7.Message);
			}
		}
		void SetBg(string startBgMode, string? customPath = null)
		{
			SettingsStore.Update(delegate(AppSettings appSettings)
			{
				appSettings.StartBgMode = startBgMode;
				if (customPath != null)
				{
					appSettings.StartBgCustomPath = customPath;
				}
			});
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
			{
				_startScreen.RefreshBackground();
			}, Array.Empty<object>());
		}
	}

	// Ctrl+Shift+Esc is what people press when the PC does not answer, so it never depends on this window alone: when the
	// launcher itself is stuck, Windows' Task Manager opens.
	internal void ApplyTaskManagerKeys()
	{
		if (_winHook == null)
		{
			return;
		}
		_winHook.TaskManagerKeys = !SettingsStore.FastSnapshot.OwnTaskManager ? null : delegate
		{
			DispatcherOperation open = Dispatcher.BeginInvoke(DispatcherPriority.Send, (Action)ActivityWindow.OpenTaskManager);
			Task.Delay(1500).ContinueWith(delegate
			{
				if (open.Status == DispatcherOperationStatus.Pending && open.Abort())
				{
					TaskbarContextMenu.Launch("taskmgr.exe");
				}
			}, TaskScheduler.Default);
		};
	}

	// Win+R: the same, for the same reason.
	internal void ApplyRunKeys()
	{
		if (_winHook == null)
		{
			return;
		}
		_winHook.RunKeys = !SettingsStore.FastSnapshot.OwnRun ? null : delegate
		{
			DispatcherOperation open = Dispatcher.BeginInvoke(DispatcherPriority.Send, (Action)RunWindow.Open);
			Task.Delay(1500).ContinueWith(delegate
			{
				if (open.Status == DispatcherOperationStatus.Pending && open.Abort())
				{
					TaskbarContextMenu.WindowsRun();
				}
			}, TaskScheduler.Default);
		};
	}

	// A game is in front, or is not any more (Slipstream).
	private void RestForGame(bool on)
	{
		_winHook?.RestMouse(on);
		ProcessPerformancePolicy.Rest(on);
		_taskbar?.SlipstreamPaceAll();
		if (on)
		{
			_idleMaintenance?.OnPlaying();
		}
	}

	private void ScheduleIdleTrim()
	{
		ShellActivity.Stamp();   // a surface just closed: the shell was in use
		if (_idleTrimTimer == null)
		{
			return;
		}
		_idleTrimTimer.Stop();
		StartScreen? startScreen = _startScreen;
		// IsOpen (not IsVisible): the Win7 menu reports closed before its last transparent frame hides the window.
		if ((startScreen == null || !startScreen.IsVisible) && _win7Start?.IsOpen != true)
		{
			CharmsBar? charmsBar = _charmsBar;
			if (charmsBar == null || !charmsBar.IsVisible)
			{
				_idleTrimTimer.Start();
			}
		}
	}

	// A profile change committed by a maintenance command (second process): re-read and apply it live.
	private void ApplyShellProfileSignal()
	{
		try
		{
			AppSettings before = SettingsStore.FastSnapshot;
			(string Set, bool Shell, bool Apps, bool Desk) had = (before.IconSet, before.ReplaceSystemIcons, before.Replace81AppIcons, before.IconDesktopFolders);
			AppSettings refreshed = SettingsStore.LoadForced();   // external profile change must bypass the Load() TTL
			SeasonalTheme.InvalidateCache();   // a maintenance command may also have changed the seasonal restore point
			DesktopComposition.ApplyPersistedModeTransition(refreshed.DesktopCompositionMode);
			ApplyShellProfileLive(refreshed);
			// A maintenance command (for example --seasonal-restore) may have changed the seasonal look.
			ApplySeasonalLive();
			ShellProfileManager.Describe();
			RestartForLook();
			if (had != (refreshed.IconSet, refreshed.ReplaceSystemIcons, refreshed.Replace81AppIcons, refreshed.IconDesktopFolders))
			{
				IconSets.Show();
			}
			Logger.Log("Shell profile refresh signal consumed by the managed shell.");
		}
		catch (Exception ex)
		{
			Logger.Log("Shell profile refresh failed: " + ex.Message);
		}
	}

	// Shell clock maintenance (UI thread): idle trims, the native-host backstop, the stray frame-hook tripwire, the hot
	// corners' cursor check and the input-hook liveness check.
	// Each part has its own guard, so one that keeps failing never stops the others.
	private void OnShellMaintenance(long now, long inputIdleMs)
	{
		UiStallWatch.Mark("shell clock: maintenance");
		try { _startScreen?.MaybeReleaseVisuals(now); } catch (Exception ex) { ShellClock.LogFailure("Start visual release", ex); }
		// The Settings/Control Panel search index: given back after 5 min unused while neither Start nor PC settings is open.
		try
		{
			if (SystemSearchIndex.MaybeRelease(now, _win7Start?.IsOpen == true || _pcSettings != null))
			{
				_idleMaintenance?.NoteIndexReleased();
			}
		}
		catch (Exception ex)
		{
			ShellClock.LogFailure("search index release", ex);
		}
		try { _idleMaintenance?.Tick(now, inputIdleMs); } catch (Exception ex) { ShellClock.LogFailure("idle maintenance", ex); }
		if (inputIdleMs > 60000L) { try { QuickSearch.Tend(); } catch (Exception ex) { ShellClock.LogFailure("file names", ex); } }
		try { FilesOnly.Tick(SafeMode); } catch (Exception ex) { ShellClock.LogFailure("folders from outside", ex); }
		try { NoticesWatch.Tick(); } catch (Exception ex) { ShellClock.LogFailure("notifications", ex); }
		try { OtherFrames.Tick(); } catch (Exception ex) { ShellClock.LogFailure("title bars of other programs", ex); }
		try { OwnOutside.Tick(SafeMode); } catch (Exception ex) { ShellClock.LogFailure("own programs for others", ex); }
		try { ShowTools.Tick(SafeMode); } catch (Exception ex) { ShellClock.LogFailure("keys for presentations", ex); }
		try { FirstOpenings.Tick(inputIdleMs, AnyShellSurfaceOpen, _startScreen); } catch (Exception ex) { ShellClock.LogFailure("first openings", ex); }
		ShellClock.Mode mode = _shellClock?.CurrentMode ?? ShellClock.Mode.Active;
		try { BootCover.Tick(now, inputIdleMs, mode == ShellClock.Mode.Asleep, AnyShellSurfaceOpen, _taskbar); } catch (Exception ex) { ShellClock.LogFailure("boot cover assets", ex); }
		try
		{
			if (now - NativeHostWarden.LastPassMs >= ShellClock.WardenEveryMs(mode) && SettingsStore.FastSnapshot.SuspendNativeStart)
			{
				NativeHostWarden.RequestPass("backstop");
			}
		}
		catch (Exception ex)
		{
			ShellClock.LogFailure("native-host backstop", ex);
		}
		// A frame hook left live with Start, the Windows 7 menu and Action Center hidden wakes the UI and render threads
		// every frame: stop it within 45 s whatever the trims do (it returns at once while one of them is shown).
		if (now - _lastTripwireMs >= 45000L)
		{
			_lastTripwireMs = now;
			try { TaskbarWindow.StopStrayFrameHooks(); } catch (Exception ex) { ShellClock.LogFailure("frame-hook tripwire", ex); }
		}
		if (mode != ShellClock.Mode.Asleep)
		{
			bool mouseHookSilent = false;
			try { mouseHookSilent = CheckInputHookLiveness(now, inputIdleMs, mode == ShellClock.Mode.Active); } catch (Exception ex) { ShellClock.LogFailure("input-hook liveness", ex); }
			try { _hotCorners?.ClockTick(mouseHookSilent); } catch (Exception ex) { ShellClock.LogFailure("hot-corner sweep", ex); }
		}
		else
		{
			_hookLiveness.Reset();
		}
	}

	// Windows removes a low-level hook without notice when one callback overruns LowLevelHooksTimeout: the Win key, the
	// Start button, light dismiss and the hot corners would all stop. InputHookLiveness tells a removed hook from one that
	// only saw no input (and which of the two hooks it is); only a hook proven dead is re-installed, so a live one never
	// moves in front of a remote-desktop or VM client's own capture hook. Returns true when the cursor moved since the
	// last tick without the mouse hook seeing it (the hot corners then poll until the hook sees the pointer again).
	private bool CheckInputHookLiveness(long now, long inputIdleMs, bool active)
	{
		WinKeyHook? hook = _winHook;
		if (hook == null || !hook.MouseHookActive)
		{
			_hookLiveness.Reset();
			return false;
		}
		InputHookLiveness.Sample s = default;
		s.Now = now;
		s.HaveCursor = WindowUtil.TryGetCursorPos(out s.X, out s.Y);
		s.MouseEvents = hook.MouseEvents;
		s.KeyEvents = hook.KeyEvents;
		s.InputIdleMs = inputIdleMs;
		if (!_hookLiveness.Observe(in s))
		{
			_hookLiveness.Judge(now, excused: false, active);   // nothing silent: clears the strikes
			return false;
		}
		// Something looked silent: the excuses (these may open a process on a cache miss, so only now).
		bool excused = WindowUtil.WindowAtInputHiddenFromHooks(s.X, s.Y) || WindowUtil.ForegroundIsElevatedOrUnknown() || WindowUtil.ForegroundIsInputCaptureClient();
		(bool keyboard, bool mouse) = _hookLiveness.Judge(now, excused, active);
		if (keyboard || mouse)
		{
			Logger.Log($"Input hook looks removed ({(mouse ? "the cursor moved" : "keys were typed")} for {InputHookLiveness.StrikesNeeded} shell ticks with no {(mouse ? "mouse" : "keyboard")}-hook event): re-installing {(keyboard && mouse ? "both" : (mouse ? "the mouse hook" : "the keyboard hook"))}");
			hook.RequestReinstall(keyboard, mouse);
		}
		return _hookLiveness.SilentMove;
	}

	// Win+A: the Action Center opens at the tray end of the bar on the monitor under the cursor (that bar's edge and rect);
	// with no launcher bar there, the configured taskbar edge and that monitor's work area.
	private void ToggleActionCenterFromKeyboard()
	{
		System.Windows.Forms.Screen screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position) ?? System.Windows.Forms.Screen.PrimaryScreen;
		string edge;
		System.Drawing.Rectangle? bar;
		if (_taskbar == null || !_taskbar.TryGetBarPlacement(screen, out edge, out bar))
		{
			edge = TaskbarWindow.StartPlace(SettingsStore.FastSnapshot).Edge;
			bar = null;
		}
		ActionCenter.Toggle(screen, edge, bar, fromKeyboard: true);
	}

	// True while a shell surface is on screen (idle maintenance never trims under an open surface).
	private static bool AnyShellSurfaceOpen()
	{
		foreach (Window w in System.Windows.Application.Current.Windows)
		{
			if (w.IsVisible && (w is StartScreen || w is Win7StartMenu || w is ActionCenter || w is AppSwitcher || w is CharmListPane || w is CharmsBar || w is CharmsClock || w is SearchPane || w is QuickSearchWindow || w is SettingsPane || w is SnapAssist || w is SnapSurface || w is ThumbnailPreview || w is OsdWindow))
			{
				return true;
			}
		}
		return false;
	}

	private void AdjustVolume(int deltaPct)
	{
		Task.Run(delegate
		{
			try
			{
				int pct = Math.Clamp((int)Math.Round(_osdAudio.GetVolume() * 100f) + deltaPct, 0, 100);
				_osdAudio.SetVolume((float)pct / 100f);
				if (pct > 0 && _osdAudio.GetMute())
				{
					_osdAudio.SetMute(mute: false);
				}
				bool muted = _osdAudio.GetMute();
				((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
				{
					OsdService.ShowVolume(pct, muted);
				}, Array.Empty<object>());
			}
			catch (Exception ex)
			{
				Logger.Log("Volume adjust: " + ex.Message);
			}
		});
	}

	private void OpenPcSettings()
	{
		OpenPcSettings(null);
	}

	// page: an optional PC settings category or page id to open (for example "Launcher"); a deep link
	// (win81:pcsettings?page=...&row=...) left by Start or the Windows 7 Start menu is taken too.
	internal void OpenPcSettings(string? page)
	{
		UiStallWatch.Mark("PC settings open");
		string? link = PcSettingsWindow.TakePendingLink();
		(string? linkPage, string? linkRow) = HubCatalog.ParseUri(link);
		page ??= linkPage;
		try
		{
			PcSettingsWindow existing = _pcSettings;
			if (existing != null)
			{
				try
				{
					if (existing.IsVisible)
					{
						if (existing.WindowState == WindowState.Minimized)
						{
							existing.WindowState = WindowState.Normal;
						}
						existing.Activate();
						if (linkRow != null)
						{
							existing.OpenUri(link);
						}
						else if (!string.IsNullOrEmpty(page))
						{
							existing.OpenCategory(page);
						}
						return;
					}
				}
				catch
				{
				}
				// A stale/broken instance (e.g. an earlier render failure that never fired Closed) would otherwise
				// block reopening: drop it and build a fresh window.
				try { existing.Close(); } catch { }
				_pcSettings = null;
			}
			PcSettingsWindow win = new PcSettingsWindow(_startScreen);
			win.Closed += delegate
			{
				if (_pcSettings == win)
				{
					_pcSettings = null;
				}
			};
			_pcSettings = win;
			win.ShowHub(page, linkRow);
		}
		catch (Exception ex)
		{
			Logger.Log("OpenPcSettings failed: " + ex.Message);
			_pcSettings = null;   // reset so the next attempt starts clean
		}
	}

	private void ToggleStart()
	{
		ToggleStartAt(Environment.TickCount, "other");
	}

	// Every Start route (taskbar button, Win key, charms, hot corner, tray) funnels here. The opt-in Win7 orb menu is
	// decided first, with its own press-time debounce; otherwise this is the original Metro toggle (Metro stays default).
	private void ToggleStartAt(int pressTime, string route)
	{
		UiStallWatch.Mark("Start toggle " + route);
		ShellActivity.Stamp();
		if (_startScreen == null)
		{
			return;
		}
		if (SettingsStore.FastSnapshot.Win7StartMenuEnabled)
		{
			ToggleWin7(pressTime, route);
			return;
		}
		int now = Environment.TickCount;
		if (now - _lastToggleTick >= 250)
		{
			_lastToggleTick = now;
			if (_win7Start != null && _win7Start.IsVisible)
			{
				_win7Start.Dismiss();   // flag was turned off while the Win7 menu was open
			}
			if (_startScreen.IsVisible)
			{
				_startScreen.HideStart(animate: true);
			}
			else
			{
				_startScreen.ShowStart();
			}
		}
	}

	// Win7 toggle. Duplicate presses (switch chatter can produce a second click 30-60 ms later) are dropped by comparing
	// the presses' own times, so a UI-thread stall can neither fake nor hide the gap. A menu that is mid-close counts as
	// closed.
	private void ToggleWin7(int pressTime, string route)
	{
		int since = unchecked(pressTime - _lastWin7Press);
		if (_hasWin7Press && since >= 0 && since < 120)
		{
			Logger.Log($"Win7 Start: toggle ignored (duplicate press {since}ms after the previous one, via {route})");
			return;
		}
		_hasWin7Press = true;
		_lastWin7Press = pressTime;
		if (_startScreen.IsVisible)
		{
			_startScreen.HideStart(animate: false);
		}
		Win7StartMenu menu = EnsureWin7Start();
		if (menu.IsOpen)
		{
			menu.Dismiss("toggle");
		}
		else
		{
			menu.ShowMenu(route);
		}
	}

	// "Pin to Start" from the launcher's own menus (file menu, search pane, taskbar button extras, app switcher) goes to
	// the Start the user uses. With the Windows 7 style on, the app joins that menu's pinned list. That menu shows
	// app-list entries only, so the entry is found by launch path, app id (the window's or pin's, or the shortcut's),
	// program file, or the Start-menu shortcut that starts the program (NativePinSync.FindStartEntry): Chrome, Discord and
	// other apps with their own app id are found from an exe path too. Anything outside the app list (a folder, a
	// document, a portable program) can only go to the Start screen board, and the log says so. With the Metro style
	// everything goes to the board, as before. UI thread.
	private void PinToActiveStart(string? path, string name, string? appId = null)
	{
		StartScreen? start = _startScreen;
		if (string.IsNullOrEmpty(path) || start == null)
		{
			return;
		}
		bool win7 = false;
		try
		{
			win7 = SettingsStore.FastSnapshot.Win7StartMenuEnabled;
			if (win7)
			{
				List<string?> ids = new List<string?> { appId };
				string? program = path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? path : null;
				if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
				{
					// A shortcut is matched by its program when it carries no arguments of its own, and by its app id.
					PinnedApp? viaLink = TaskbarPins.FromDroppedPath(path);
					if (viaLink != null)
					{
						program = string.IsNullOrEmpty(viaLink.Args) ? viaLink.LaunchPath : null;
					}
					else
					{
						ids.Add(ShellDropResolver.ResolveShortcutApp(path)?.Aumid);
					}
					ids.Add(JumpListApi.GetAppId(path));
				}
				AppEntry? entry = NativePinSync.FindStartEntry(start.AllApps, path, ids, program, StartMenuShortcutTarget);
				if (entry != null)
				{
					string launchPath = entry.LaunchPath;
					bool saved = SettingsStore.TryUpdate(delegate(AppSettings x)
					{
						x.Win7StartMenuPins ??= new List<string>();
						x.Win7StartMenuPins.RemoveAll((string p) => string.Equals(p, launchPath, StringComparison.OrdinalIgnoreCase));
						x.Win7StartMenuPins.Add(launchPath);
					});
					if (saved)
					{
						_win7Start?.RefreshAfterExternalPinChange();
						Logger.Log("Pin to Start: '" + entry.Name + "' -> Windows 7 menu (" + launchPath + ")");
					}
					else
					{
						Logger.Log("Pin to Start: '" + entry.Name + "' not saved (the settings could not be read)");
					}
					return;
				}
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Pin to Start (Windows 7 menu) failed: " + ex.Message);
		}
		if (!win7)
		{
			start.PinAppByPath(path, name);
			return;
		}
		// Not in the app list, so the Windows 7 menu cannot show it: it goes to the Start screen board (logged; the pin itself
		// is the visible feedback).
		start.PinAppByPath(path, name);
		Logger.Log("Pin to Start: '" + path + "' is not in the app list the Windows 7 menu shows; pinned to the Start screen board");
	}

	// Target of the Start-menu shortcut an app-list entry came from (by display name), parsed from the file without COM.
	internal static string? StartMenuShortcutTarget(string displayName)
	{
		if (!StartMenuIndex.Get().TryGetValue(displayName, out StartMenuIndex.Info? info) || string.IsNullOrEmpty(info.LnkPath))
		{
			return null;
		}
		return ShellLink.GetTargetPath(File.ReadAllBytes(info.LnkPath));
	}

	// Learning from use (see Habits): the programs of this PC by name once the list is there, and again when it changes.
	private void StartHabits()
	{
		if (!_isPrimary || _safeMode || SettingsStore.ReadOnlyDiagnostics || PerfProbe.Active)
		{
			return;
		}
		void Programs()
		{
			if (_startScreen != null && _startScreen.AllApps.Count > 0)
			{
				Habits.SetPrograms(_startScreen.AllApps, StartMenuShortcutTarget);
			}
		}
		bool brought = File.Exists(HabitAdvice.ImportPath);
		if (brought && !Habits.On)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.LearnHabits = "On"; });
		}
		Habits.ProgramsNeeded = Programs;
		HabitAdvice.StartPinsChanged = () => _win7Start?.RefreshAfterExternalPinChange();
		StartScreen.AppsReloaded += Programs;
		Programs();
		Habits.WindowsChanged();
		if (!brought)
		{
			return;
		}
		// after the list was sorted on the worker
		DispatcherTimer import = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(6.0) };
		int tries = 0;
		import.Tick += delegate
		{
			if (Habits.Programs.ByKey.Count > 0 || ++tries > 10)
			{
				import.Stop();
				HabitAdvice.TakeImport();
			}
		};
		import.Start();
	}

	internal void ApplySnapLayouts(bool on)
	{
		if (!_isPrimary || SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		if (_safeMode)
		{
			SnapNative.Follow(false);   // (ours does not run, and the last run may have ended without a word)
			return;
		}
		on &= !ShellProfileManager.StandsBack(SettingsStore.FastSnapshot);
		if (on && SnapLayouts.Instance == null)
		{
			SnapLayouts.Instance = new SnapLayouts();
			SnapLayouts.Instance.Start();
		}
		else if (!on)
		{
			SnapLayouts.Instance?.Dispose();
			SnapLayouts.Instance = null;
		}
		Task.Run(() => SnapNative.Follow(SnapLayouts.Instance is { Running: true }));   // (asked there: the last of several has the last word)
	}

	private static void SnapSide(bool left)
	{
		if (SnapLayouts.Instance != null)
		{
			SnapLayouts.Instance.SnapSide(left);
		}
		else
		{
			SnapService.SnapForeground(left);
		}
	}

	private int _warmTrims;

	// Back at the PC after a rest in which memory was given back: Start and the glass are made ready again before they are
	// asked for, instead of at the first click.
	private void WarmAgain()
	{
		if (_warmTrims == IdleMaintenance.TrimCount)
		{
			return;
		}
		_warmTrims = IdleMaintenance.TrimCount;
		if (Lite.On)
		{
			return;
		}
		((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
		{
			if (!AnyShellSurfaceOpen())
			{
				PrewarmWin7Start();
			}
		}, DispatcherPriority.ApplicationIdle, Array.Empty<object>());
	}

	// Native pin sync (see NativePinSync): the primary shell only, never in safe mode or a diagnostics run.
	private void StartNativePinSync()
	{
		if (!_isPrimary || _safeMode || _pinSync != null || SettingsStore.ReadOnlyDiagnostics || PerfProbe.Active || Interlocked.CompareExchange(ref _cleanupStarted, 0, 0) != 0)
		{
			return;
		}
		try
		{
			NativePinSyncService service = new NativePinSyncService(
				new NativePinSource(),
				new LauncherPinSyncTarget(Dispatcher, () => _startScreen, () => _win7Start),
				new DurablePinSnapshotStore());
			_pinSync = service;
			service.Start();
			Logger.Log($"Pin sync: started (taskbar watch={(service.TaskbarWatched ? "on" : "off")}, Start watch={(service.StartWatched ? "on" : "off")})");
		}
		catch (Exception ex)
		{
			Logger.Log("Pin sync: start failed, sync off for this session: " + ex.Message);
		}
	}

	// Programs that are installed or taken off from now on are in Start and in the search at once (see ProgramsWatch).
	private void StartProgramsWatch()
	{
		if (!_isPrimary || _safeMode || SettingsStore.ReadOnlyDiagnostics || PerfProbe.Active || Interlocked.CompareExchange(ref _cleanupStarted, 0, 0) != 0)
		{
			return;
		}
		ProgramsWatch.Start(() => _startScreen?.AllApps.ToArray(), c => _startScreen?.TakePrograms(c) == true);
	}

	// The Win7 menu is built once and reused. A menu that was really closed (it should never be; Alt+F4 only dismisses)
	// is rebuilt on the next use.
	private Win7StartMenu EnsureWin7Start()
	{
		Win7StartMenu existing = _win7Start;
		if (existing != null)
		{
			if (existing.OfThisDesign || existing.IsVisible)
			{
				return existing;
			}
			_win7Start = null;
			existing.DisposeMenu();
		}
		Win7StartMenu menu = new Win7StartMenu(() => _startScreen?.AllApps, delegate(AppEntry a, bool asAdmin)
		{
			_startScreen?.LaunchHeadless(a, asAdmin);
			TaskbarWindow.Started(a);
		}, OpenPcSettings);
		menu.StartButtonRectFor = delegate(Screen screen)
		{
			TaskbarManager taskbar = _taskbar;
			if (taskbar != null && taskbar.IsActive && taskbar.TryGetStartButtonRect(screen, out System.Drawing.Rectangle rect))
			{
				return rect;
			}
			return null;
		};
		menu.OpenChanged += delegate(bool open)
		{
			TaskbarWindow.RaiseStartOpen(open || _startScreen?.IsVisible == true);
			TaskbarWindow.RaiseClassicStartOpen(open ? menu.OpenDevice : null);
			if (!open)
			{
				ScheduleIdleTrim();
			}
		};
		menu.Closed += delegate
		{
			if (_win7Start == menu)
			{
				_win7Start = null;
			}
			TaskbarWindow.RaiseClassicStartOpen(null);
		};
		_win7Start = menu;
		return menu;
	}

	// Live switch for the Win7 Start option (PC Settings toggle and shell-profile changes). On prewarms the menu at idle
	// (or marks an existing one's palette for a re-check); off disposes it.
	public void ApplyWin7StartMenu(bool on)
	{
		try
		{
			OtherFrames.Follow();   // (the style goes by this too)
			_startScreen?.SetWin7Mode(on);
			if (on)
			{
				if (_win7Start == null)
				{
					Dispatcher.BeginInvoke(new Action(PrewarmWin7Start), DispatcherPriority.ApplicationIdle);
				}
				else
				{
					_win7Start.MarkPaletteDirty();
				}
				return;
			}
			Win7StartMenu menu = _win7Start;
			_win7Start = null;
			menu?.DisposeMenu();
			W7Icons.Clear();
		}
		catch (Exception ex)
		{
			Logger.Log("ApplyWin7StartMenu failed: " + ex.Message);
		}
	}

	// Idle prewarm of the Win7 menu: built (or reused) hidden, never shown. Skipped when the option was turned off in the
	// meantime or the menu is already open.
	private void PrewarmWin7Start()
	{
		try
		{
			if (!SettingsStore.FastSnapshot.Win7StartMenuEnabled || _startScreen == null)
			{
				return;
			}
			Win7StartMenu menu = EnsureWin7Start();
			if (!menu.IsVisible)
			{
				menu.Prewarm();
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Win7 Start prewarm failed: " + ex.Message);
		}
	}

	// Category (Start menu folder) and install date by display name, as StartScreen enriches its inventory.
	private static void EnrichFromStartMenuIndex(List<AppEntry> apps)
	{
		try
		{
			IReadOnlyDictionary<string, StartMenuIndex.Info> index = StartMenuIndex.Get();
			foreach (AppEntry entry in apps)
			{
				if (index.TryGetValue(entry.Name, out StartMenuIndex.Info info))
				{
					entry.Category = info.Category;
					if (info.Installed != DateTime.MinValue)
					{
						entry.InstallDate = info.Installed;
					}
				}
			}
		}
		catch
		{
		}
	}

	// Runs the Win7 Start QA for one inventory: every theme renders on one harness menu, which is then disposed.
	private static void RunWin7StartQa(string outDir, List<AppEntry> apps, string[] themes, string suffix)
	{
		Win7StartMenu menu = null;
		menu = new Win7StartMenu(() => apps, delegate(AppEntry a, bool asAdmin)
		{
			menu?.QaRecordLaunch(a, asAdmin);
		});
		menu.QaInit();
		string last = null;
		foreach (string theme in themes)
		{
			ShellTheme.ForceForTest(theme == "dark");
			last = theme + suffix;
			menu.QaRender(outDir, last);
		}
		if (last != null)
		{
			menu.QaDispose(outDir, last);
		}
	}

	// The AppsFolder inventory the live shell uses, enriched like StartScreen does (Category, install date), plus the
	// synthetic PC settings entry. Each shell item is released here. Returns null when enumeration fails.
	private static List<AppEntry> LoadWin7QaLiveInventory()
	{
		List<(AppEntry Entry, AppInventory.IShellItem Item)> raw;
		try
		{
			raw = AppInventory.EnumerateAppsFolderStable();
		}
		catch
		{
			return null;
		}
		List<AppEntry> apps = new List<AppEntry>(raw.Count + 1);
		foreach ((AppEntry entry, AppInventory.IShellItem item) in raw)
		{
			if (entry != null)
			{
				apps.Add(entry);
			}
			try
			{
				if (item != null && System.Runtime.InteropServices.Marshal.IsComObject(item))
				{
					System.Runtime.InteropServices.Marshal.FinalReleaseComObject(item);
				}
			}
			catch
			{
			}
		}
		EnrichFromStartMenuIndex(apps);
		System.Windows.Media.SolidColorBrush tile = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x3A, 0x6E, 0xA5));
		tile.Freeze();
		apps.Add(new AppEntry
		{
			Name = "PC settings",
			LaunchPath = "win81:pcsettings",
			TileBrush = tile,
			Icon = PcSettingsWindow.BuildGearGlyph(24)
		});
		return apps;
	}

	// Diagnostics accessor: the shell's own composed top-level HWND (materialised without showing Start) for the
	// Phase-3 in-shell frame-timing burst. Called on the UI thread (EnsureHandle requirement).
	public nint ShellHwndForDiagnostics()
	{
		try
		{
			return (_startScreen != null) ? new System.Windows.Interop.WindowInteropHelper(_startScreen).EnsureHandle() : 0;
		}
		catch
		{
			return 0;
		}
	}

	// Seed the bundled authentic 8.1 cursor files into the LocalAppData path CursorScheme.Resolve() searches, so the
	// pointer scheme resolves on ANY machine (not just where they were hand-placed). Idempotent; copies only missing files.
	private static void SeedWin81CursorAssets()
	{
		try
		{
			string src = Path.Combine(AppContext.BaseDirectory, "Assets", "Cursors81");
			if (!Directory.Exists(src))
			{
				return;
			}
			string dst = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "assets", "win81", "cursors");
			Directory.CreateDirectory(dst);
			foreach (string f in Directory.GetFiles(src))
			{
				string target = Path.Combine(dst, Path.GetFileName(f));
				if (!File.Exists(target))
				{
					File.Copy(f, target, overwrite: false);
				}
			}
		}
		catch (Exception ex)
		{
			try { Logger.Log("SeedWin81CursorAssets: " + ex.Message); } catch { }
		}
	}

	private static Image MakeThumb(string path)
	{
		using Image src = Image.FromFile(path);
		Bitmap thumb = new Bitmap(48, 27);
		using Graphics g = Graphics.FromImage(thumb);
		g.InterpolationMode = InterpolationMode.HighQualityBicubic;
		g.DrawImage(src, 0, 0, 48, 27);
		return thumb;
	}

	private static string ShotLabel(string path)
	{
		return "Screenshot app: " + (string.IsNullOrWhiteSpace(path) ? "(Print Screen)" : Path.GetFileNameWithoutExtension(path)) + "...";
	}

	private static string? DetectScreenshotApp()
	{
		string[] candidates = new string[4]
		{
			Environment.ExpandEnvironmentVariables("%ProgramFiles(x86)%\\Skillbrains\\lightshot\\Lightshot.exe"),
			Environment.ExpandEnvironmentVariables("%ProgramFiles%\\Skillbrains\\lightshot\\Lightshot.exe"),
			Environment.ExpandEnvironmentVariables("%ProgramFiles%\\Greenshot\\Greenshot.exe"),
			Environment.ExpandEnvironmentVariables("%ProgramFiles%\\ShareX\\ShareX.exe")
		};
		string[] array = candidates;
		foreach (string c in array)
		{
			if (File.Exists(c))
			{
				return c;
			}
		}
		return null;
	}

	private static string? PromptForCity(string current)
	{
		// Windows 8 Patterns: the weather-city prompt is the Metro flyout dialog, not a WinForms box.
		return TextPrompt.Show("Weather city", current ?? "");
	}

	private void PrintForegroundApp()
	{
		nint hwnd = ForegroundContext.Hwnd;
		if (hwnd == IntPtr.Zero)
		{
			CharmListPane.Launch("ms-settings:printers");
			return;
		}
		WindowList.Activate(hwnd);
		DelayThen(280, delegate
		{
			if (WindowList.IsForeground(hwnd))
			{
				Keystroke.Chord(17, 80);
			}
			else
			{
				Logger.Log("Print: target app didn't come to the foreground; Ctrl+P suppressed");
			}
		});
	}

	private void CaptureScreenshot()
	{
		nint hwnd = ForegroundContext.Hwnd;
		DelayThen(300, delegate
		{
			Task.Run(delegate
			{
				var (path, bmp) = ScreenCapture.CaptureToFile(hwnd);
				((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
				{
					if (bmp != null)
					{
						try
						{
							System.Windows.Forms.Clipboard.SetImage(bmp);
						}
						catch (Exception ex)
						{
							Logger.Log("clipboard image: " + ex.Message);
						}
						bmp.Dispose();
					}
					// log only: the launcher shows no toasts of its own
					if (path != null)
					{
						Logger.Log("Share: screen captured -> " + path + " (copied to clipboard)");
					}
					else
					{
						Logger.Log("Share: screenshot failed (no file captured)");
					}
				}, Array.Empty<object>());
			});
		});
	}

	private void DelayThen(int ms, Action action)
	{
		//IL_000f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0014: Unknown result type (might be due to invalid IL or missing references)
		//IL_0027: Expected O, but got Unknown
		DispatcherTimer t = new DispatcherTimer
		{
			Interval = TimeSpan.FromMilliseconds(ms)
		};
		t.Tick += delegate
		{
			t.Stop();
			try
			{
				action();
			}
			catch (Exception ex)
			{
				Logger.Log("DelayThen: " + ex.Message);
			}
		};
		t.Start();
	}

	private int _selfHealArmed;   // 0 until the self-heal restart is armed — armed AT MOST ONCE per process

	private string[]? _selfHealArgs;

	// Re-checkable from StartScreen AFTER Profile.Load has run. The profile-degraded / dropped-tiles case is NOT known
	// at the early OnStartup call (Profile.Load runs late in the inventory task), so this second trigger catches a
	// heartbeating shell that loaded a PARTIAL layout. Idempotent via the _selfHealArmed guard.
	public void MaybeSelfHealAfterLayout()
	{
		try { MaybeSelfHealDegradedBoot(_selfHealArgs ?? Array.Empty<string>()); } catch { }
	}

	private void MaybeSelfHealDegradedBoot(string[] args)
	{
		// A diagnostics or probe process must never arm the self-heal restart: it would start a REAL shell.
		if (SettingsStore.ReadOnlyDiagnostics || PerfProbe.Active)
		{
			return;
		}
		// A few saved tiles not resolving against a still-settling cold-boot AppsFolder (Profile.LastDropped > 0) is NOT a
		// reason to restart: those tiles are kept as launchable placeholders, and the --healed relaunch re-enters cold boot
		// and re-settles at the very same count, so the restart is futile and only flashes an uncovered second start. Only a
		// genuinely degraded load self-heals: an unreadable profile/pins recovery (LoadWasDegraded), a profile that
		// materialized under 60% of its tiles (Profile.cs sets LoadWasDegraded there too), or an inventory under 60% of
		// baseline (AppInventory.LastLoadDegraded).
		if (Array.IndexOf(args, "--healed") >= 0 || !AppInventory.ColdBoot() || (!Profile.LoadWasDegraded && !TaskbarPins.LoadWasDegraded && !AppInventory.LastLoadDegraded))
		{
			return;
		}
		if (System.Threading.Interlocked.Exchange(ref _selfHealArmed, 1) != 0)
		{
			return;   // self-heal already armed by an earlier trigger
		}
		Logger.Log($"Cold-boot DEGRADED start (profile={Profile.LoadWasDegraded} pins={TaskbarPins.LoadWasDegraded} inventory={AppInventory.LastLoadDegraded}) - self-heal will restart once the shell/files are ready.");
		Task.Run(async delegate
		{
			for (int waited = 0; waited < 240; waited += 5)
			{
				await Task.Delay(5000);
				if (waited >= 40 && EnvironmentReady())
				{
					break;
				}
			}
			if (!EnvironmentReady())
			{
				Logger.Log("Self-heal: shell/files still not ready after 4 min - giving up (data preserved; a manual restart fixes it).");
			}
			else
			{
				string exe = Environment.ProcessPath;
				if (exe != null)
				{
					await ((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)delegate
					{
						try
						{
							Logger.Log("Self-heal: shell ready - clean restart to load the real layout/pins/inventory.");
							_exitReason = "self-heal restart (--healed)";
							Process.Start(new ProcessStartInfo(exe, "--autostart --healed")
							{
								UseShellExecute = false,
								WorkingDirectory = AppContext.BaseDirectory
							});
							ExitApp();
						}
						catch (Exception ex)
						{
							Logger.Log("Self-heal restart failed: " + ex.Message);
						}
					}, Array.Empty<object>());
				}
			}
		});
	}

	private static bool EnvironmentReady()
	{
		try
		{
			string[] array = new string[2]
			{
				Profile.ProfilePath,
				TaskbarPins.PinsPath
			};
			foreach (string p in array)
			{
				if (File.Exists(p))
				{
					using (File.Open(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
					{
					}
				}
			}
		}
		catch
		{
			return false;
		}
		if (Process.GetProcessesByName("explorer").Length == 0)
		{
			return false;
		}
		if (AppInventory.LastLoadDegraded && AppInventory.LastGoodCount > 20)
		{
			return StaRescanCount() >= AppInventory.LastGoodCount * 7 / 10;
		}
		return true;
	}

	private static int StaRescanCount()
	{
		int result = 0;
		Thread t = new Thread((ThreadStart)delegate
		{
			result = AppInventory.RescanCount();
		});
		t.SetApartmentState(ApartmentState.STA);
		t.IsBackground = true;
		t.Start();
		t.Join(TimeSpan.FromSeconds(10L));
		return result;
	}

	private void ExitApp()
	{
		Cleanup();
		Shutdown();
	}

	// Reached only when WpfSessionGuard could not be installed (normally the guard answers WM_QUERYENDSESSION before WPF
	// sees it, and the real end is handled on WM_ENDSESSION in OnWindowsEndSession). WPF calls Shutdown() as soon as
	// this returns, on a mere query: exit fast, but withhold the clean-exit marker so that if the session survives
	// (cancelled shutdown, Restart Manager) the supervisor brings the shell back instead of standing down for good.
	protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
	{
		if (CancelSessionEndingForTest)
		{
			Interlocked.Increment(ref SessionEndingCallsForTest);
			e.Cancel = true;
			return;
		}
		_sessionEnding = true;
		_wpfSessionShutdown = true;
		if (_exitReason == null)
		{
			_exitReason = "WPF end-session fallback (" + e.ReasonSessionEnding + ")";
		}
		try { Logger.Log("Windows session ending (WPF fallback path, " + e.ReasonSessionEnding + "): fast cleanup armed, clean-exit marker withheld"); } catch { }
		ExitForensics.Critical("wpf-session-ending", "WPF SessionEnding (" + e.ReasonSessionEnding + ") without the guard: WPF is shutting the shell down", ExitForensics.StateSessionEnding, logLine: false);
		base.OnSessionEnding(e);
	}

	protected override void OnExit(ExitEventArgs e)
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			base.OnExit(e);
			return;
		}
		GoogleAuth.ConnectionChanged -= GoogleConnectionChanged;
		Cleanup();
		base.OnExit(e);
	}

	private void Cleanup()
	{
		if (!_isPrimary || Interlocked.Exchange(ref _cleanupStarted, 1) != 0)
		{
			if (!_isPrimary)
			{
				_cleanupDone.Set();
			}
			return;
		}
		// First of all: Windows shows the notifications again, whatever happens below.
		try { NoticesWatch.End(); } catch { }
		string exitReason = _exitReason ?? (_sessionEnding ? "Windows session ending" : "application shutdown");
		// Stop the native pin sync first: nothing may react to the native stores while the native shell comes back.
		try { _pinSync?.Dispose(); } catch { }
		try { ProgramsWatch.Stop(); } catch { }
		// Guard the exit flush so a flush fault can NEVER skip the clean-exit marker + native restore below (that would
		// turn a clean/panic exit into a supervisor relaunch loop with the native shell still hidden).
		try { _startScreen?.CommitActiveGroupEditAndFlush(); } catch (Exception exFlush) { Logger.Log("exit flush failed (continuing clean exit): " + exFlush.Message); }
		if (_wpfSessionShutdown)
		{
			// WPF fallback: we are exiting on a WM_QUERYENDSESSION that may still be cancelled. No stand-down marker, so
			// the supervisor (which holds relaunch while the session end is pending) restores the shell if it is.
			try { Logger.Log("Clean-exit marker withheld (WPF session-end fallback): the supervisor restores the shell if the session goes on."); } catch { }
		}
		else if (_restarting)
		{
			// no marker: if the new launcher does not come up, the supervisor starts one
		}
		else
		{
			try
			{
				File.WriteAllText(CleanExitMarkerPath, DateTime.Now.ToString("o"));
			}
			catch
			{
			}
		}
		try { Habits.Save(now: true); } catch { }
		// a note still being written goes to the file with the card
		try { Widgets.Apply(false); } catch { }
		try { SnapLayouts.Instance?.Dispose(); } catch { }
		if (!_restarting && !_sessionEnding)   // (at the end of a session it stays off: ours comes back with the next sign-in, and Explorer reads it before us)
		{
			SnapNative.Follow(false);
		}
		try { _shellClock?.Dispose(); } catch { }
		try { Slipstream.Stop(); } catch { }
		try { WorkModes.Stop(_restarting); } catch { }
		try { EveningLight.End(_restarting); } catch { }
		try { _idleMaintenance?.Dispose(); } catch { }
		try
		{
			_instanceMutex?.ReleaseMutex();
			_instanceMutex?.Dispose();
			_instanceMutex = null;
		}
		catch
		{
		}
		if (!_sessionEnding)
		{
			// Guard each restore step so one failure can't skip the others — native shell must come back fully.
			try { Picker.Stop(); } catch (Exception ex10) { Logger.Log("windows for choosing files: " + ex10.Message); }
			try { if (!_restarting) { OtherFrames.Stop(); } } catch (Exception ex7) { Logger.Log("title bars of other programs: " + ex7.Message); }
			try { if (!_restarting) { DesktopFrame.Stop(); } } catch (Exception ex9) { Logger.Log("frame on the desktop: " + ex9.Message); }
			try { DesktopComposition.RevertOnExit(); } catch (Exception ex1) { Logger.Log("RevertOnExit failed: " + ex1.Message); }
			try { if (!_restarting) { FilesOnly.Remove(); } } catch (Exception ex6) { Logger.Log("folders to Windows failed: " + ex6.Message); }
			try { if (!_restarting) { OwnOutside.Leave(); } } catch (Exception ex8) { Logger.Log("texts to Windows failed: " + ex8.Message); }
			try { NativeShell.ResumeShellHosts(); } catch (Exception ex2) { Logger.Log("ResumeShellHosts failed: " + ex2.Message); }
			bool barsComeBack = _restarting && SettingsStore.FastSnapshot.TaskbarEnabled;   // then Windows' own bar does not show in between
			try { _taskbar?.Deactivate(barsComeBack); } catch (Exception ex3) { Logger.Log("taskbar Deactivate failed: " + ex3.Message); }
			try { if (!barsComeBack) { AppBar.ShowNativeTaskbar(); } } catch (Exception ex4) { Logger.Log("ShowNativeTaskbar failed: " + ex4.Message); }
			try { AskWait.Leave(); } catch (Exception ex9) { Logger.Log("what was copied before: " + ex9.Message); }
		}
		// Last-breath "exiting" only now: it is a synchronous write-through file write, and the panic hotkey / tray Exit
		// must get the native shell back first. (On the session-end path the restore is skipped, so this stays early
		// inside the WM_ENDSESSION budget.)
		ExitForensics.WriteBreath(ExitForensics.StateExiting, exitReason, _sessionEnding ? "session ending" : "");
		TrayHostService.Stop();   // destroy our Shell_TrayWnd + broadcast TaskbarCreated so explorer reclaims the tray
		if (!_sessionEnding && !_restarting && !SettingsStore.ReadOnlyDiagnostics)
		{
			try { AppBar.MendNative(ask: false); } catch (Exception ex5) { Logger.Log("MendNative failed: " + ex5.Message); }
		}
		_winHook?.Dispose();
		_snapWatcher?.Dispose();
		try
		{
			if (!_sessionEnding && !_restarting && SystemIcons81.Wanted(SettingsStore.Load()))
			{
				SystemIcons81.Restore();
			}
		}
		catch
		{
		}
		_hotCorners?.Dispose();
		_charmsGesture?.Dispose();
		if (_trayIcon != null)
		{
			_trayIcon.Visible = false;
			_trayIcon.Dispose();
		}
		if (!_sessionEnding && TaskbarWorkArea.AnyPastEdge)
		{
			Thread.Sleep(150);   // the windows answer the change of the free area first
			TaskbarWorkArea.PutBackToEdge(last: true);
		}
		ExitForensics.WriteBreath(ExitForensics.StateExited, exitReason, _sessionEnding ? "session ending" : "");
		_cleanupDone.Set();
	}

	[CompilerGenerated]
	internal static void _003COnStartup_003Eg__Open_007C30_195(string file, string? args = null)
	{
		try
		{
			Process.Start(new ProcessStartInfo(file, args ?? "")
			{
				UseShellExecute = true
			});
		}
		catch (Exception ex)
		{
			Logger.Log("open " + file + ": " + ex.Message);
		}
	}
}
