using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Win81Layer;

public static class AppBar
{
	private const int SM_CMONITORS = 80;

	[DllImport("user32.dll")]
	private static extern int GetSystemMetrics(int index);

	private const int SW_HIDE = 0;

	private const int SW_SHOW = 5;

	// The taskbars of Explorer seen visible here, per window: a bar's first show is behind it, so a later "not visible" means
	// hidden and not "created and not shown yet" (BootReadyGate). One flag would not do: the primary's show says nothing about
	// the secondary bars, which Explorer creates and shows after it.
	private static readonly HashSet<nint> SeenVisible = new HashSet<nint>();

	// Windows 11 fills its taskbar about a second after the bar's window is there, and not at all in this sign-in when it was
	// taken over before that (seen in two boot traces): with the launcher off there is then an empty strip where the bar should
	// be. So a bar is left alone until it has its content. At sign-in that is behind the boot cover.
	internal const long ContentBoundMs = 8000L;

	// The first sign of the content is not all of it yet.
	internal const long ContentSettleMs = 400L;

	// contentForMs: since the content was first seen, or -1 without it.
	internal static bool MayTake(long contentForMs, long explorerAgeMs) => contentForMs >= ContentSettleMs || explorerAgeMs >= ContentBoundMs;

	private static readonly bool FillsLater = Environment.OSVersion.Version.Build >= 22000;

	private static readonly Dictionary<nint, long> Filled = new Dictionary<nint, long>();   // since when

	private static uint _explorerPid;

	private static long _explorerStarted;

	private static bool _hide;

	private static int _waiting;

	private static long ContentForMs(nint bar)
	{
		lock (Filled)
		{
			if (Filled.TryGetValue(bar, out long since))
			{
				return Environment.TickCount64 - since;
			}
		}
		bool found = false;
		StringBuilder kind = new StringBuilder(128);
		EnumChildWindows(bar, delegate(nint child, nint _)
		{
			kind.Clear();
			GetClassName(child, kind, kind.Capacity);
			// Windows.UI.Composition.DesktopWindowContentBridge, or what is in it: Windows 26H2 was seen naming only the inner one
			string what = kind.ToString();
			found = what.Contains("Bridge", StringComparison.Ordinal) || what.Contains("InputSite", StringComparison.Ordinal);
			return !found;
		}, 0);
		if (found)
		{
			lock (Filled)
			{
				Filled.TryAdd(bar, Environment.TickCount64);
			}
		}
		return found ? 0L : -1L;
	}

	private static long ExplorerAgeMs(nint bar)
	{
		GetWindowThreadProcessId(bar, out uint pid);
		lock (Filled)
		{
			if (pid != _explorerPid)
			{
				long started = Environment.TickCount64;
				try
				{
					using Process explorer = Process.GetProcessById((int)pid);
					started -= (long)(DateTime.Now - explorer.StartTime).TotalMilliseconds;
				}
				catch
				{
				}
				(_explorerPid, _explorerStarted) = (pid, started);
				Filled.Clear();
			}
			return Environment.TickCount64 - _explorerStarted;
		}
	}

	private static bool MayTake(nint bar)
	{
		if (!FillsLater)
		{
			return true;
		}
		long age = ExplorerAgeMs(bar);
		return MayTake(ContentForMs(bar), age);
	}

	// Explorer's first taskbar is there and may be taken over.
	internal static bool NativeMayBeTaken()
	{
		nint bar = PrimaryNativeTaskbar();
		return bar != 0 && MayTake(bar);
	}

	public static void HideNativeTaskbar()
	{
		Volatile.Write(ref _hide, true);
		HideTipsSoon();
		if (HideFilled() || Interlocked.Exchange(ref _waiting, 1) != 0)
		{
			return;
		}
		Task.Run(delegate
		{
			try
			{
				while (Volatile.Read(ref _hide) && !HideFilled())
				{
					Thread.Sleep(50);
				}
			}
			finally
			{
				Volatile.Write(ref _waiting, 0);
			}
		});
	}

	// False when one of them has to be left alone for now.
	private static bool HideFilled()
	{
		bool all = true;
		ForEachTaskbar(delegate(nint t)
		{
			if (!MayTake(t))
			{
				all = false;
				return;
			}
			if (IsWindowVisible(t))
			{
				lock (SeenVisible)
				{
					SeenVisible.Add(t);
				}
			}
			ShowWindowAsync(t, 0);
			HideTips(t);
		});
		return all;
	}

	// A tip of Windows' own taskbar, like the one of its Start button while the pointer is in that corner, is a window of its
	// own: it would stay on the screen when the bar goes.
	internal static int HideTips(nint bar, string kind = "Xaml_WindowedPopupClass")
	{
		int hidden = 0;
		for (nint tip = 0; (tip = FindWindowEx(0, tip, kind, null)) != 0;)
		{
			if (IsWindowVisible(tip) && GetWindow(tip, 4u) == bar)
			{
				ShowWindowAsync(tip, 0);
				hidden++;
			}
		}
		return hidden;
	}

	private static int _tips;

	// One that was about to come while the bar went.
	private static void HideTipsSoon()
	{
		if (Interlocked.Exchange(ref _tips, 1) != 0)
		{
			return;
		}
		Task.Run(async delegate
		{
			await Task.Delay(1500);
			Volatile.Write(ref _tips, 0);
			if (Volatile.Read(ref _hide))
			{
				ForEachTaskbar(t => HideTips(t));
			}
		});
	}

	// True when there is a taskbar of Explorer and every one there is now has been seen visible.
	internal static bool NativeAllSeenVisible()
	{
		bool any = false;
		bool all = true;
		ForEachTaskbar(delegate(nint t)
		{
			any = true;
			lock (SeenVisible)
			{
				all &= SeenVisible.Contains(t);
			}
		});
		return any && all;
	}

	// How many secondary taskbars Explorer should end up with: one per other monitor, when "show my taskbar on all displays" is on.
	internal static int NativeSecondariesExpected()
	{
		try
		{
			using RegistryKey? advanced = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced");
			if (advanced?.GetValue("MMTaskbarEnabled") is int on && on != 0)
			{
				return Math.Max(GetSystemMetrics(SM_CMONITORS) - 1, 0);
			}
		}
		catch
		{
		}
		return 0;
	}

	public static bool ReassertHidden()
	{
		bool leaked = false;
		ForEachTaskbar(delegate(nint t)
		{
			if (IsWindowVisible(t) && MayTake(t))
			{
				ShowWindowAsync(t, 0);
				HideTips(t);
				leaked = true;
			}
		});
		if (leaked)
		{
			Logger.Log("[appbar] native taskbar leaked visible — re-hidden");
		}
		return leaked;
	}

	// True only with Explorer's primary taskbar found and every taskbar of Explorer not visible. Before Explorer is up there
	// is nothing to have hidden yet, so that is not "hidden": primaryFound says which of the two it is.
	public static bool NativeBarsHidden(out bool primaryFound)
	{
		return NativeBarsHidden(out primaryFound, out int _);
	}

	// secondaries: the secondary taskbars there are now. One Explorer has not created yet is not hidden by this, it shows later.
	public static bool NativeBarsHidden(out bool primaryFound, out int secondaries)
	{
		bool anyVisible = false;
		int count = 0;
		ForEachTaskbar(delegate(nint t)
		{
			anyVisible |= IsWindowVisible(t);
			count++;
		});
		primaryFound = PrimaryNativeTaskbar() != IntPtr.Zero;
		secondaries = Math.Max(count - (primaryFound ? 1 : 0), 0);
		return primaryFound && !anyVisible;
	}

	// Windows' own taskbar never got its content in this sign-in: nothing would be there to click on.
	internal static bool NativeIsEmpty()
	{
		nint bar = FillsLater ? PrimaryNativeTaskbar() : 0;
		return bar != 0 && ExplorerAgeMs(bar) >= ContentBoundMs && ContentForMs(bar) < 0L;
	}

	// The bar is about to be needed: Explorer makes it anew when it starts again. A folder window would close with it, so
	// then the user is asked, and while files are being copied it is left as it is.
	internal static void MendNative(bool ask)
	{
		if (!NativeIsEmpty())
		{
			return;
		}
		(bool folders, bool copying) = ExplorerWindows();
		if (copying || (folders && ask && System.Windows.MessageBox.Show("The Windows taskbar did not load when you signed in. File Explorer has to start again once to bring it back; open folder windows will close.\n\nStart it again now?",
			"Windows taskbar", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes))
		{
			Logger.Log("[appbar] Windows' own taskbar is empty and stays so: " + (copying ? "files are being copied" : "the user said no"));
			return;
		}
		Logger.Log("[appbar] Windows' own taskbar is empty: Explorer starts again (" + PartsOf(PrimaryNativeTaskbar()) + ")");
		if (ask)
		{
			Task.Run(ShellRestart.RestartShell);
		}
		else
		{
			ShellRestart.RestartShell();
		}
	}

	// For the log: what the bar is made of.
	private static string PartsOf(nint bar)
	{
		List<string> parts = new List<string>();
		StringBuilder kind = new StringBuilder(128);
		EnumChildWindows(bar, delegate(nint child, nint _)
		{
			kind.Clear();
			GetClassName(child, kind, kind.Capacity);
			parts.Add(kind.ToString());
			return parts.Count < 20;
		}, 0);
		return $"window {bar:X}, up for {ExplorerAgeMs(bar)} ms: " + string.Join(", ", parts);
	}

	private static (bool Folders, bool Copying) ExplorerWindows()
	{
		bool folders = false, copying = false;
		StringBuilder kind = new StringBuilder(128);
		EnumWindows(delegate(nint w, nint _)
		{
			if (IsWindowVisible(w))
			{
				kind.Clear();
				GetClassName(w, kind, kind.Capacity);
				string k = kind.ToString();
				folders |= k is "CabinetWClass" or "ExploreWClass";
				copying |= k == "OperationStatusWindow";
			}
			return true;
		}, 0);
		return (folders, copying);
	}

	public static void ShowNativeTaskbar()
	{
		Volatile.Write(ref _hide, false);
		TaskbarWorkArea.Restore();
		ForEachTaskbar(delegate(nint t)
		{
			ShowWindowAsync(t, 5);
		});
	}

	private static void ForEachTaskbar(Action<nint> action)
	{
		nint primary = PrimaryNativeTaskbar();
		if (primary != IntPtr.Zero)
		{
			action(primary);
		}
		nint sec = IntPtr.Zero;
		while ((sec = FindWindowEx(IntPtr.Zero, sec, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
		{
			action(sec);
		}
	}

	// EXPLORER's primary taskbar (class "Shell_TrayWnd"). We can't use a plain FindWindow("Shell_TrayWnd") anymore:
	// on Win11 the launcher hosts its OWN top-level "Shell_TrayWnd" (TrayHostService, the real tray host), and that
	// window is deliberately kept topmost so a naive FindWindow returns IT, not explorer's. Enumerate and skip any
	// window owned by this process so every "act on the native taskbar" path still targets explorer.
	public static nint PrimaryNativeTaskbar()
	{
		uint ownPid = (uint)Environment.ProcessId;
		GetWindowThreadProcessId(GetShellWindow(), out uint shellPid);
		nint h = IntPtr.Zero;
		while ((h = FindWindowEx(IntPtr.Zero, h, "Shell_TrayWnd", null)) != IntPtr.Zero)
		{
			GetWindowThreadProcessId(h, out uint pid);
			if (pid != ownPid && shellPid != 0 && pid == shellPid)
			{
				return h;
			}
		}
		return IntPtr.Zero;
	}

	private delegate bool EachWindow(nint window, nint data);

	[DllImport("user32.dll")]
	private static extern bool EnumWindows(EachWindow each, nint data);

	[DllImport("user32.dll")]
	private static extern bool EnumChildWindows(nint parent, EachWindow each, nint data);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetClassName(nint window, StringBuilder name, int length);

	[DllImport("user32.dll")]
	private static extern nint GetShellWindow();

	[DllImport("user32.dll")]
	private static extern nint GetWindow(nint window, uint which);

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint hWnd, out uint pid);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint FindWindow(string? cls, string? win);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint FindWindowEx(nint parent, nint after, string? cls, string? win);

	// Async: Explorer is busiest exactly when these run (TaskbarCreated, display changes), and a synchronous
	// ShowWindow on its taskbar would wait on its UI thread with no timeout. A hide or show need not be waited for.
	[DllImport("user32.dll")]
	private static extern bool ShowWindowAsync(nint hWnd, int nCmdShow);

	[DllImport("user32.dll")]
	private static extern bool IsWindowVisible(nint hWnd);

	internal static bool IsShown(nint window) => IsWindowVisible(window);

	internal static string KindOf(nint window)
	{
		StringBuilder name = new StringBuilder(128);
		GetClassName(window, name, name.Capacity);
		return name.ToString();
	}
}
