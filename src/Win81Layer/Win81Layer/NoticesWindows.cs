#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using Microsoft.Win32;
using Windows.UI.Notifications;

namespace Win81Layer;

// Where a program can be seen before it has ever sent anything: the number of a tray icon, a name written down for notifications, an entry of the
// Start menu, and a package, which says only that something was installed.
internal enum NoticesPlace { Tray, Registered, Menu, Package }

// Everything the engine (NoticesWatch) hears, asks and does outside itself. Windows is one of these, and the tests have a made-up one: nothing of
// the engine can reach the real thing past it.
internal abstract class NoticesWorld
{
	internal abstract DateTimeOffset Now { get; }

	internal abstract void Run(Action act);   // on a pool thread

	internal abstract IDisposable After(TimeSpan time, Action act);   // once, on a pool thread

	// Asked on another pool thread, and waited for as long as nobody notices. False: no answer yet; late gets it when it has come (null: a mistake).
	internal abstract bool Beside<T>(Func<T?> ask, out T? got, Action<T?> late) where T : class;

	internal abstract AppSettings Settings { get; }

	internal abstract void Save(Action<AppSettings> change);

	internal abstract NoticesBook? Book(out NoticesBook.Found found);

	// What is told: something was written below Windows' key for the programs; its service began anew; locked and unlocked; somebody is there again.
	// Null: it cannot be listened to. Lost: it could until now.
	internal abstract IDisposable? Written(Action told, Action lost);

	internal abstract IDisposable? Anew(Action told);

	internal abstract IDisposable? Comes(Action<NoticesPlace, string?> told);   // a new name at one of the places; which, where that is known at once

	internal abstract IEnumerable<string> Names(NoticesPlace where);   // the programs at a place. The Start menu takes its time: 100 ms

	internal abstract IDisposable? Session(Action<bool> locked);

	internal abstract IDisposable? Presence(Action back);

	internal abstract bool Unlocked { get; }

	internal abstract bool Watched { get; }     // somebody would give everything back if this process died now

	internal abstract TimeSpan SignedIn { get; }   // for how long

	internal abstract bool UserTouched { get; }    // the mouse or a key within the last seconds

	internal abstract NoticeNow Around();   // without what the engine knows itself (quiet, hours, mode, locked)

	internal abstract (string Id, string Name, DateTimeOffset? Ends)? Mode { get; }   // the focus mode that wants quiet

	internal abstract void Quiets(bool ours);   // from now on a focus mode asks us for quiet, or Windows

	internal abstract bool WindowsShowsOne();   // a banner of Windows is on the screen

	internal abstract string NameOf(string program);

	internal abstract ImageSource? IconOf(string program);

	internal abstract NoticeReceiver? Receiver(string program);

	internal abstract bool Runs(string program, NoticeReceiver receiver);

	internal abstract bool Registered(string scheme);

	internal abstract Task<NoticeDone> Click(Notice n, NoticeSource s, int button, IReadOnlyDictionary<string, string> answers);

	internal abstract bool Remove(long number);   // out of Windows' own list

	internal abstract bool Later(string program, string xml, string tag, string group, DateTimeOffset at);

	internal abstract void Log(string what);   // names of programs, times, numbers and reasons. Never a word of a notification.
}

// The real one.
internal sealed unsafe class NoticesWindows : NoticesWorld
{
	private sealed class Ends : IDisposable
	{
		private Action? _how;

		internal Ends(Action how) => _how = how;

		public void Dispose() => Interlocked.Exchange(ref _how, null)?.Invoke();
	}

	internal override DateTimeOffset Now => DateTimeOffset.Now;

	internal override void Run(Action act) => ThreadPool.UnsafeQueueUserWorkItem(static a => ((Action)a!)(), act);

	internal override IDisposable After(TimeSpan time, Action act) => new Timer(static a => ((Action)a!)(), act, (long)Math.Clamp(time.TotalMilliseconds, 0.0, 4.0e9), Timeout.Infinite);

	private const int BesideMs = 300;

	internal override bool Beside<T>(Func<T?> ask, out T? got, Action<T?> late) where T : class
	{
		Task<T?> t = Task.Run(delegate
		{
			try
			{
				return ask();
			}
			catch (Exception)
			{
				return null;
			}
		});
		if (t.Wait(BesideMs))
		{
			got = t.Result;
			return true;
		}
		got = null;
		_ = t.ContinueWith(x => late(x.Result), TaskScheduler.Default);
		return false;
	}

	internal override void Quiets(bool ours) => (Notices.Thread ?? System.Windows.Application.Current?.Dispatcher)?.BeginInvoke(static () => WorkModes.NoticesMoved());

	internal override AppSettings Settings => SettingsStore.FastSnapshot;

	internal override void Save(Action<AppSettings> change) => HubSettings.Update(change);

	internal override NoticesBook? Book(out NoticesBook.Found found) => NoticesBook.Open(NoticesBook.Real, out found);

	internal override void Log(string what) => Logger.Log("Notices: " + what);

	internal override string NameOf(string program) => NoticesStore.NameOf(program);

	internal override ImageSource? IconOf(string program) => NoticesStore.IconOf(program, 64);

	internal override NoticeReceiver? Receiver(string program) => NoticesClick.ReceiverOf(program);

	internal override bool Runs(string program, NoticeReceiver receiver) => NoticesClick.Runs(program, receiver);

	internal override bool Registered(string scheme) => NoticesClick.Registered(scheme);

	internal override Task<NoticeDone> Click(Notice n, NoticeSource s, int button, IReadOnlyDictionary<string, string> answers) => NoticesClick.Go(n, s, button, answers);

	internal override bool Remove(long number) => NoticesClick.Remove(number);

	internal override bool Later(string program, string xml, string tag, string group, DateTimeOffset at) => NoticesClick.Later(program, xml, tag, group, at);

	// --- being told ---

	// (a PC on which nothing has ever sent a notification has no such key yet: then it is made, as Windows would)
	internal override IDisposable? Written(Action told, Action lost) => NoticesKeyWatch.Begin(NoticesSwitch.Watched, told, make: NoticesSwitch.MayWrite, lost: lost);

	private const string TrayAt = @"Control Panel\NotifyIconSettings", RegisteredAt = @"Software\Classes\AppUserModelId",
		PackagesAt = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

	// One notice for each place, on names alone: at rest four keys and two folders are open, and nothing runs.
	internal override IDisposable? Comes(Action<NoticesPlace, string?> told)
	{
		List<IDisposable?> all = new List<IDisposable?>
		{
			NoticesNamesWatch.Begin(TrayAt, false, () => told(NoticesPlace.Tray, null)),   // (this first: a new icon can send its message 30 ms later)
			NoticesNamesWatch.Begin(RegisteredAt, false, () => told(NoticesPlace.Registered, null)),
			NoticesNamesWatch.Begin(RegisteredAt, true, () => told(NoticesPlace.Registered, null)),
			NoticesNamesWatch.Begin(PackagesAt, false, () => told(NoticesPlace.Package, null))
		};
		foreach (Environment.SpecialFolder menu in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms })
		{
			try
			{
				FileSystemWatcher f = new FileSystemWatcher(Environment.GetFolderPath(menu), "*.lnk") { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
				all.Add(f);
				void Link(string file)
				{
					if (NoticesClick.IdOf(file) is string id)   // (not written to its end yet: then it is told once more)
					{
						told(NoticesPlace.Menu, id);
					}
				}
				f.Created += (_, e) => Link(e.FullPath);
				f.Changed += (_, e) => Link(e.FullPath);
				f.Renamed += (_, e) => Link(e.FullPath);
				f.EnableRaisingEvents = true;
			}
			catch (Exception ex)
			{
				Log("the Start menu cannot be watched: " + ex.GetType().Name);
			}
		}
		return new Ends(delegate
		{
			foreach (IDisposable? one in all)
			{
				one?.Dispose();
			}
		});
	}

	internal override IEnumerable<string> Names(NoticesPlace where)
	{
		switch (where)
		{
		case NoticesPlace.Tray:
			return Below(Registry.CurrentUser, TrayAt).Select(NoticesKnown.TrayName);
		case NoticesPlace.Registered:
			return Below(Registry.CurrentUser, RegisteredAt).Concat(Below(Registry.LocalMachine, RegisteredAt));
		case NoticesPlace.Menu:
			return NoticesClick.InStartMenu();
		default:
			return Array.Empty<string>();
		}
	}

	private static string[] Below(RegistryKey hive, string path)
	{
		try
		{
			using RegistryKey? k = hive.OpenSubKey(path);
			return k?.GetSubKeyNames() ?? Array.Empty<string>();
		}
		catch (Exception)
		{
			return Array.Empty<string>();
		}
	}

	// On the system's own thread for such events: the one of the shell can be busy, and this must not wait for it.
	internal override IDisposable? Session(Action<bool> locked)
	{
		SessionSwitchEventHandler h = (_, e) =>
		{
			if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect or SessionSwitchReason.SessionLogoff)
			{
				locked(true);
			}
			else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect or SessionSwitchReason.SessionLogon)
			{
				locked(false);
			}
		};
		// (SystemEvents calls back where it was asked: from a thread without a dispatcher that is its own one)
		Task.Run(() => SystemEvents.SessionSwitch += h).Wait(2000);
		return new Ends(() => Task.Run(() => SystemEvents.SessionSwitch -= h));
	}

	// Windows' service for notifications ends or begins: after that nobody is told of new ones any more.
	internal override IDisposable? Anew(Action told)
	{
		if (ServiceName() is not string name)
		{
			Once("the service for notifications was not found");
			return null;
		}
		nint scm = OpenSCManagerW(0, 0, 1u), service = scm == 0 ? 0 : OpenServiceW(scm, name, 4u), sub = 0;
		ServiceTold act = (what, _) =>
		{
			if ((what & 0x7u) != 0u)   // stopped, starts, stops
			{
				told();
			}
		};
		int error = service == 0 ? 1 : SubscribeServiceChangeNotifications(service, 2, act, 0, out sub);   // (2: its state; 1 would be its settings)
		if (scm != 0)
		{
			CloseServiceHandle(scm);
		}
		if (error != 0)
		{
			Once("the service for notifications cannot be watched: " + error);
			if (service != 0)
			{
				CloseServiceHandle(service);
			}
			return null;   // (it is tried again with the next look)
		}
		return new Ends(delegate
		{
			if (sub != 0)
			{
				UnsubscribeServiceChangeNotifications(sub);   // (waits for a call that runs)
			}
			if (service != 0)
			{
				CloseServiceHandle(service);
			}
			GC.KeepAlive(act);
		});
	}

	private static string _said = "";

	private void Once(string what)
	{
		if (Interlocked.Exchange(ref _said, what) != what)
		{
			Log(what);
		}
	}

	// Each user who is signed in has one of his own: "WpnUserService_" and a number.
	internal static string? ServiceName()
	{
		nint scm = OpenSCManagerW(0, 0, 4u);
		if (scm == 0)
		{
			return null;
		}
		try
		{
			int resume = 0;
			EnumServicesStatusExW(scm, 0, 0x30u, 1u, null, 0, out int need, out _, ref resume, 0);
			byte[] all = new byte[need + 8192];
			resume = 0;
			fixed (byte* p = all)
			{
				if (!EnumServicesStatusExW(scm, 0, 0x30u, 1u, p, all.Length, out _, out int count, ref resume, 0))
				{
					return null;
				}
				uint mine = (uint)Process.GetCurrentProcess().SessionId;
				for (int i = 0; i < count; i++)
				{
					byte* one = p + i * 56;
					string name = new string(*(char**)one);
					if (name.StartsWith("WpnUserService_", StringComparison.OrdinalIgnoreCase) && ProcessIdToSessionId(*(uint*)(one + 44), out uint session) && session == mine)
					{
						return name;
					}
				}
			}
			return null;
		}
		finally
		{
			CloseServiceHandle(scm);
		}
	}

	// Windows says "present" at once when it is asked, also when nobody has been there for a minute: only a change counts.
	internal override IDisposable? Presence(Action back)
	{
		int last = -1;
		PowerTold act = (_, _, what) =>
		{
			int now = what != 0 && Marshal.ReadInt32(what, 16) >= 4 ? Marshal.ReadInt32(what, 20) : -1, was = Interlocked.Exchange(ref last, now);
			if (now == 0 && was > 0)
			{
				back();
			}
			return 0u;
		};
		Guid present = new Guid("3C0F4548-C03F-4C4D-B9F2-237EDE686376");
		POWER_TOLD p = new POWER_TOLD { Call = Marshal.GetFunctionPointerForDelegate(act) };
		if (PowerSettingRegisterNotification(ref present, 2u, ref p, out nint handle) != 0u)
		{
			return null;
		}
		return new Ends(delegate
		{
			PowerSettingUnregisterNotification(handle);
			GC.KeepAlive(act);
		});
	}

	// --- what is asked ---

	// Asked and not remembered: a launcher that was started on the lock screen has never heard of a lock.
	internal override bool Unlocked
	{
		get
		{
			if (!WTSQuerySessionInformationW(0, -1, 25, out nint info, out int size))
			{
				return false;
			}
			try
			{
				return size >= 24 && Marshal.ReadInt32(info) == 1 && Marshal.ReadInt32(info, 12) == 0 && Marshal.ReadInt32(info, 16) == 1;   // the first form; connected; not locked
			}
			finally
			{
				WTSFreeMemory(info);
			}
		}
	}

	internal override bool Watched => Lives("Local\\Win81Layer.Supervisor.v2") || Lives("Local\\Win81Layer.Watch.v1");

	private static bool Lives(string mutex)
	{
		nint h = OpenMutexW(0x00100000u, false, mutex);
		if (h == 0)
		{
			return false;
		}
		CloseHandle(h);
		return true;
	}

	internal override TimeSpan SignedIn
	{
		get
		{
			long at = 0L;
			if (WTSQuerySessionInformationW(0, -1, 24, out nint info, out int size))
			{
				at = size >= 208 ? Marshal.ReadInt64(info, 200) : 0L;   // WTSINFO.LogonTime
				WTSFreeMemory(info);
			}
			return at > 0L ? DateTime.UtcNow - DateTime.FromFileTimeUtc(at) : TimeSpan.MaxValue;
		}
	}

	internal override bool UserTouched
	{
		get
		{
			LASTINPUTINFO i = new LASTINPUTINFO { Size = 8 };
			return GetLastInputInfo(ref i) && unchecked((uint)Environment.TickCount - i.Time) < 3000u;
		}
	}

	internal override (string Id, string Name, DateTimeOffset? Ends)? Mode => WorkModes.Now is { Mode: { Quiet: true } m } r ? (m.Id, m.Name, r.Ends is DateTime e ? new DateTimeOffset(e) : null) : null;

	private static (long At, bool? Records) _recorder;

	internal override NoticeNow Around()
	{
		int state = SHQueryUserNotificationState(out int s) == 0 ? s : 0;
		long now = Environment.TickCount64;
		if (_recorder.At == 0L || now - _recorder.At > 2000L)
		{
			_recorder = (now, new SpeakerProfiles.Real().Recorder() switch { SpeakerProfiles.Obs.Records => true, SpeakerProfiles.Obs.Quiet => false, _ => null });
		}
		return new NoticeNow
		{
			At = DateTimeOffset.Now,
			Game = Slipstream.Playing,
			Full = state == 3 || FrontIsFull(),
			Presenting = state == 4,
			Duplicated = Duplicated(),
			Recording = _recorder.Records,
			WindowsQuiet = WindowsMode() is int mode ? mode != 0 : state == 6
		};
	}

	private static bool FrontIsFull()
	{
		string[] full = Widgets.FullOn;
		return full.Length > 0 && GetForegroundWindow() is nint front && front != 0 && full.Contains(System.Windows.Forms.Screen.FromHandle(front).DeviceName);
	}

	// How quiet Windows itself is at this moment: 0 all, 1 priority only, 2 alarms only. Also where it has switched that on by itself. Null: this
	// Windows does not tell.
	internal static int? WindowsMode()
	{
		try
		{
			ToastNotificationManagerForUser all = ToastNotificationManager.GetDefault();
			Guid iid = new Guid("3EFCB176-6CC1-56DC-973B-251F7AACB1C5");   // IToastNotificationManagerForUser3: newer than what this program is built with
			if (Marshal.QueryInterface(((WinRT.IWinRTObject)all).NativeObject.ThisPtr, in iid, out nint p) != 0)
			{
				return null;
			}
			try
			{
				int mode;
				return ((delegate* unmanaged[Stdcall]<nint, int*, int>)(*(void***)p)[6])(p, &mode) == 0 ? mode : null;
			}
			finally
			{
				Marshal.Release(p);
			}
		}
		catch (Exception)
		{
			return null;
		}
	}

	// Two outputs that show the same picture come from one and the same source.
	internal static bool Duplicated()
	{
		if (GetDisplayConfigBufferSizes(2u, out int paths, out int modes) != 0 || paths < 2)
		{
			return false;
		}
		byte[] path = new byte[paths * 72], mode = new byte[modes * 64];
		if (QueryDisplayConfig(2u, ref paths, path, ref modes, mode, 0) != 0)
		{
			return false;
		}
		HashSet<(long, int)> sources = new HashSet<(long, int)>();
		for (int i = 0; i < paths; i++)
		{
			if (!sources.Add((BitConverter.ToInt64(path, i * 72), BitConverter.ToInt32(path, i * 72 + 8))))
			{
				return true;
			}
		}
		return false;
	}

	// One of Windows' banners: a window of its host for such things, as high as a banner with something in it. The notification center is one too,
	// and higher. By its kind and its process: the title is in the user's language.
	internal override bool WindowsShowsOne()
	{
		HashSet<uint>? host = null;
		for (nint w = FindWindowExW(0, 0, "Windows.UI.Core.CoreWindow", null); w != 0; w = FindWindowExW(0, w, "Windows.UI.Core.CoreWindow", null))
		{
			if (!IsWindowVisible(w) || (DwmGetWindowAttribute(w, 14, out int cloaked, 4) == 0 && cloaked != 0) || !GetWindowRect(w, out RECT r))
			{
				continue;
			}
			double height = (r.Bottom - r.Top) * 96.0 / Math.Max(96u, GetDpiForWindow(w));
			if (height <= 60.0 || r.Bottom - r.Top >= System.Windows.Forms.Screen.FromHandle(w).Bounds.Height / 2)
			{
				continue;
			}
			host ??= NoticesClick.Ids("ShellExperienceHost");
			GetWindowThreadProcessId(w, out uint pid);
			if (host.Contains(pid))
			{
				return true;
			}
		}
		return false;
	}

	[UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void ServiceTold(uint what, nint context);

	[UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate uint PowerTold(nint context, uint kind, nint what);

	[StructLayout(LayoutKind.Sequential)]
	private struct POWER_TOLD
	{
		public nint Call;
		public nint Context;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct LASTINPUTINFO
	{
		public uint Size;
		public uint Time;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct RECT
	{
		public int Left;
		public int Top;
		public int Right;
		public int Bottom;
	}

	[DllImport("advapi32.dll")] private static extern nint OpenSCManagerW(nint machine, nint database, uint access);
	[DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern nint OpenServiceW(nint scm, string name, uint access);
	[DllImport("advapi32.dll")] private static extern bool CloseServiceHandle(nint h);
	[DllImport("advapi32.dll")] private static extern bool EnumServicesStatusExW(nint scm, int level, uint type, uint state, byte* into, int size, out int need, out int count, ref int resume, nint group);
	[DllImport("sechost.dll")] private static extern int SubscribeServiceChangeNotifications(nint service, int kind, ServiceTold told, nint context, out nint sub);
	[DllImport("sechost.dll")] private static extern void UnsubscribeServiceChangeNotifications(nint sub);
	[DllImport("kernel32.dll")] private static extern bool ProcessIdToSessionId(uint process, out uint session);
	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint OpenMutexW(uint access, bool inherit, string name);
	[DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);
	[DllImport("wtsapi32.dll")] private static extern bool WTSQuerySessionInformationW(nint server, int session, int what, out nint info, out int size);
	[DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(nint info);
	[DllImport("powrprof.dll")] private static extern uint PowerSettingRegisterNotification(ref Guid setting, uint flags, ref POWER_TOLD told, out nint handle);
	[DllImport("powrprof.dll")] private static extern uint PowerSettingUnregisterNotification(nint handle);
	[DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
	[DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO i);
	[DllImport("user32.dll")] private static extern nint GetForegroundWindow();
	[DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out int paths, out int modes);
	[DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref int paths, [Out] byte[] path, ref int modes, [Out] byte[] mode, nint topology);
	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string cls, string? title);
	[DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
	[DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out RECT r);
	[DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
	[DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int what, out int value, int size);
}

// Tells of every write below a key of the registry. At rest: one key and one event, no thread of its own and no timer.
internal sealed class NoticesKeyWatch : IDisposable
{
	private readonly nint _key;

	private readonly AutoResetEvent _event = new AutoResetEvent(false);

	private readonly Action _told;

	private readonly Action? _lost;

	private readonly bool _names;

	private RegisteredWaitHandle? _wait;

	private volatile bool _over;

	private NoticesKeyWatch(nint key, bool names, Action told, Action? lost) => (_key, _names, _told, _lost) = (key, names, told, lost);

	// names: only that a key directly below it comes or goes. machine: below the part of the registry that is for all users. make: where there is none
	// it is made. lost: it cannot be watched any more, for the key was thrown away; nothing is told after that.
	internal static NoticesKeyWatch? Begin(string path, Action told, bool names = false, bool machine = false, bool make = false, Action? lost = null)
	{
		nint hive = unchecked((nint)(int)(machine ? 0x80000002 : 0x80000001));
		if (RegOpenKeyExW(hive, path, 0, 0x20019, out nint key) != 0 && (!make || RegCreateKeyExW(hive, path, 0, 0, 0, 0x20019, 0, out key, 0) != 0))
		{
			return null;
		}
		NoticesKeyWatch w = new NoticesKeyWatch(key, names, told, lost);
		if (!w.Arm())
		{
			w.Dispose();
			return null;
		}
		w._wait = ThreadPool.RegisterWaitForSingleObject(w._event, static (s, _) => ((NoticesKeyWatch)s!).Rang(), w, Timeout.Infinite, executeOnlyOnce: false);
		return w;
	}

	// All below it, its names and its values, or names alone; and not bound to the thread that asks.
	private bool Arm() => RegNotifyChangeKeyValue(_key, !_names, (_names ? 0x1 : 0x1 | 0x4) | 0x10000000, _event.SafeWaitHandle.DangerousGetHandle(), true) == 0;

	private void Rang()
	{
		if (_over)
		{
			return;
		}
		bool again = Arm();   // first this: what is written from here on rings again
		_told();
		if (!again && !_over)
		{
			_lost?.Invoke();
		}
	}

	public void Dispose()
	{
		if (_over)
		{
			return;
		}
		_over = true;
		_wait?.Unregister(null);
		RegCloseKey(_key);
		_event.Dispose();
	}

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int RegOpenKeyExW(nint hive, string path, int options, int rights, out nint key);
	[DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int RegCreateKeyExW(nint hive, string path, int reserved, nint kind, int options, int rights, nint security, out nint key, nint what);
	[DllImport("advapi32.dll")] private static extern int RegNotifyChangeKeyValue(nint key, bool below, int what, nint rings, bool later);
	[DllImport("advapi32.dll")] private static extern int RegCloseKey(nint key);
}

// The names below a key, also while there is no such key yet (a new PC has none for notifications): then the nearest one above it is watched until
// it comes.
internal sealed class NoticesNamesWatch : IDisposable
{
	private readonly string _path;

	private readonly bool _machine;

	private readonly Action _told;

	private readonly object _gate = new object();

	private NoticesKeyWatch? _watch;

	private string _at = "";

	private bool _over;

	private NoticesNamesWatch(string path, bool machine, Action told) => (_path, _machine, _told) = (path, machine, told);

	internal static NoticesNamesWatch Begin(string path, bool machine, Action told)
	{
		NoticesNamesWatch w = new NoticesNamesWatch(path, machine, told);
		w.Look();
		return w;
	}

	// True: a nearer one than before is watched now.
	private bool Look()
	{
		lock (_gate)
		{
			int cut = _path.Length;
			for (string p = _path; !_over && cut > 0 && p.Length > _at.Length; cut = p.LastIndexOf('\\'), p = p[..Math.Max(0, cut)])
			{
				if (NoticesKeyWatch.Begin(p, Rang, names: true, machine: _machine, lost: Lost) is NoticesKeyWatch w)
				{
					_watch?.Dispose();
					(_watch, _at) = (w, p);
					return true;
				}
			}
			return false;
		}
	}

	private void Rang()
	{
		if (_at.Length == _path.Length)
		{
			_told();
			return;
		}
		while (Look())   // (the next one can have come while this was asked)
		{
		}
		if (_at.Length == _path.Length)
		{
			_told();
		}
	}

	// The key that was watched is thrown away: from the start, and whoever is told looks for himself what is there now.
	private void Lost()
	{
		lock (_gate)
		{
			_at = "";
		}
		while (Look())
		{
		}
		_told();
	}

	internal string QaAt => _at;

	public void Dispose()
	{
		lock (_gate)
		{
			_over = true;
			_watch?.Dispose();
			_watch = null;
		}
	}
}
