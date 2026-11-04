using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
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

	public static void HideNativeTaskbar()
	{
		ForEachTaskbar(delegate(nint t)
		{
			if (IsWindowVisible(t))
			{
				lock (SeenVisible)
				{
					SeenVisible.Add(t);
				}
			}
			ShowWindowAsync(t, 0);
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
			if (IsWindowVisible(t))
			{
				ShowWindowAsync(t, 0);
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

	public static void ShowNativeTaskbar()
	{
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

	[DllImport("user32.dll")]
	private static extern nint GetShellWindow();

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
}
