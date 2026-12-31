#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Win81Layer;

// Space on a chosen file shows what is in it, as on a Mac; Space or Esc puts it away again. Asked by the keyboard hook that
// is there anyway: nothing runs until Space is pressed with the files of an Explorer window or the desktop in front.
internal static class QuickLook
{
	// On by itself with the menu bar (the macOS style); the choice in PC settings goes before that.
	internal static bool On => QaOn ?? (SettingsStore.FastSnapshot is AppSettings s && (s.QuickLook ?? TaskbarWindow.WantsMenuBar(s)));

	internal static bool? QaOn;

	private const long TypingMs = 1000L;

	private static long _typedAt = long.MinValue / 2;

	private static bool _held;

	private static long _pressed;

	internal static double SinceKey => System.Diagnostics.Stopwatch.GetElapsedTime(_pressed).TotalMilliseconds;

	private static volatile bool _open;

	private static nint _from;

	private static QuickLookWindow? _window;

	private static DispatcherTimer? _watch;

	private static object? _click;

	private static int _asked;

	// ----- the key, on the hook's thread. True: the key goes no further.

	internal static bool Key(int vk, bool down, bool modified) => Key(vk, down, modified, Environment.TickCount64, FilesInFront, Step);

	internal static bool Key(int vk, bool down, bool modified, long now, Func<nint> files, Action<nint, bool> step)
	{
		if (!down)
		{
			if (vk == 32 && _held)
			{
				_held = false;
				return true;
			}
			return false;
		}
		if (vk == 32 && _held)
		{
			return true;   // (held down: once is enough)
		}
		if (_open)
		{
			nint here = files();
			if (here != 0 && here == _from)
			{
				if ((vk == 32 && !modified) || vk == 27)
				{
					_held = vk == 32;
					step(0, false);
					return true;
				}
				if (vk is >= 33 and <= 40)
				{
					step(here, false);   // (the arrows choose the next file in Explorer, the picture follows)
				}
			}
			return false;
		}
		if (vk != 32)
		{
			if (vk is >= 0x30 and <= 0x5A or >= 0x60 and <= 0x6F or >= 0xBA and <= 0xE2)
			{
				_typedAt = now;
			}
			return false;
		}
		if (modified)
		{
			return false;
		}
		if (now - _typedAt < TypingMs)
		{
			_typedAt = now;   // "new f...": a name is being typed to jump to it
			return false;
		}
		nint front = files();
		if (front == 0)
		{
			return false;
		}
		_held = true;
		_pressed = System.Diagnostics.Stopwatch.GetTimestamp();
		step(front, true);
		return true;
	}

	internal static void QaReset(bool open = false, nint from = 0)
	{
		_held = false;
		_open = open;
		_from = from;
		_typedAt = long.MinValue / 2;
	}

	// The Explorer window (or the desktop) in front, when the keyboard is on its files: not on the address, not on a name
	// being changed, not on a page of the Control Panel. Only names of windows are read, nobody is asked anything.
	private static nint FilesInFront()
	{
		nint top = GetForegroundWindow();
		if (top == 0 || ClassOf(top) is not ("CabinetWClass" or "Progman" or "WorkerW"))
		{
			return 0;
		}
		GUITHREADINFO info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
		if (!GetGUIThreadInfo(GetWindowThreadProcessId(top, out _), ref info) || info.hwndFocus == 0 || (info.flags & 0x1E) != 0)   // (a menu is open or a window is being moved)
		{
			return 0;
		}
		return ClassOf(info.hwndFocus) is "DirectUIHWND" or "SysListView32" && ClassOf(GetAncestor(info.hwndFocus, 1)) == "SHELLDLL_DefView" ? top : 0;
	}

	private static string ClassOf(nint window)
	{
		StringBuilder name = new StringBuilder(64);
		return GetClassNameW(window, name, name.Capacity) > 0 ? name.ToString() : "";
	}

	// ----- on the UI thread

	private static void Step(nint window, bool open)
	{
		Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate
		{
			if (window == 0)
			{
				Close();
			}
			else
			{
				Ask(window, open ? 0 : 40);
			}
		});
	}

	// From one of the launcher's own windows of files, which says itself what is chosen in it.
	internal static void Look(IReadOnlyList<string> paths, nint window)
	{
		_asked++;
		_from = window;
		Show(paths, window);
	}

	internal static bool LooksAt(nint window) => _open && _from == window;

	// What is chosen in that window, asked away from the UI thread; the last question wins.
	private static void Ask(nint window, int waitMs)
	{
		int asked = ++_asked;
		_from = window;
		DesktopView.Chosen(window, waitMs, paths =>
			Application.Current?.Dispatcher.BeginInvoke((Action)delegate
			{
				if (asked != _asked)
				{
					return;
				}
				if (paths.Count == 0)
				{
					Close();
					return;
				}
				Show(paths, window);
			}));
	}

	private static void Show(IReadOnlyList<string> paths, nint from)
	{
		try
		{
			if (_window == null)
			{
				_window = new QuickLookWindow();
				_window.Closed += delegate
				{
					_window = null;
					Forget();
				};
				_open = true;
				_click = WinKeyHook.LastLeftPress;
				_watch = new DispatcherTimer(TimeSpan.FromMilliseconds(200.0), DispatcherPriority.Background, delegate { Watch(); }, Application.Current.Dispatcher);
			}
			_window.Take(paths[0], paths.Count, from);
		}
		catch (Exception ex)
		{
			Logger.Log("Quick look: " + ex.Message);
			Close();
		}
	}

	// Only while the picture is up: another file was clicked, or another window came to the front.
	private static void Watch()
	{
		nint front = GetForegroundWindow();
		if (front != _from && (_window == null || front != new WindowInteropHelper(_window).Handle))
		{
			Close();
			return;
		}
		object? click = WinKeyHook.LastLeftPress;
		if (!ReferenceEquals(click, _click))
		{
			_click = click;
			if (_window is { IsMouseOver: false } && FilesWindow.Of(_from) == null)
			{
				Ask(_from, 80);
			}
		}
	}

	private static void Forget()
	{
		_asked++;
		_open = false;
		_watch?.Stop();
		_watch = null;
		_click = null;
	}

	internal static void Close()
	{
		Forget();
		_window?.Close();
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct GUITHREADINFO
	{
		public int cbSize;
		public int flags;
		public nint hwndActive;
		public nint hwndFocus;
		public nint hwndCapture;
		public nint hwndMenuOwner;
		public nint hwndMoveSize;
		public nint hwndCaret;
		public int left, top, right, bottom;
	}

	[DllImport("user32.dll")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint window, out uint process);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);

	[DllImport("user32.dll")]
	private static extern nint GetAncestor(nint window, uint which);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetClassNameW(nint window, StringBuilder name, int max);
}
