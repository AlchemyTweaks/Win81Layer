using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Win81Layer;

public sealed class WinKeyHook : IDisposable
{
	private delegate nint LowLevelProc(int nCode, nint wParam, nint lParam);

	private struct KBDLLHOOKSTRUCT
	{
		public int vkCode;

		public int scanCode;

		public int flags;

		public int time;

		public nuint dwExtraInfo;
	}

	private struct MSLLHOOKSTRUCT
	{
		public int ptX;

		public int ptY;

		public int mouseData;

		public int flags;

		public int time;

		public nuint dwExtraInfo;
	}

	private struct RECT
	{
		public int L;

		public int T;

		public int R;

		public int B;
	}

	private struct MSG
	{
		public nint hwnd;

		public uint message;

		public nint wParam;

		public nint lParam;

		public uint time;

		public int ptX;

		public int ptY;
	}

	private struct INPUT
	{
		public uint type;

		public InputUnion u;
	}

	[StructLayout(LayoutKind.Explicit)]
	private struct InputUnion
	{
		[FieldOffset(0)]
		public KEYBDINPUT ki;

		[FieldOffset(0)]
		public MOUSEINPUT mi;
	}

	private struct KEYBDINPUT
	{
		public ushort wVk;

		public ushort wScan;

		public uint dwFlags;

		public uint time;

		public nuint dwExtraInfo;
	}

	private struct MOUSEINPUT
	{
		public int dx;

		public int dy;

		public uint mouseData;

		public uint dwFlags;

		public uint time;

		public nuint dwExtraInfo;
	}

	private const int WH_KEYBOARD_LL = 13;

	private const int WH_MOUSE_LL = 14;

	private const int WM_KEYDOWN = 256;

	private const int WM_KEYUP = 257;

	private const int WM_SYSKEYDOWN = 260;

	private const int WM_SYSKEYUP = 261;

	private const int WM_LBUTTONDOWN = 513;

	private const int WM_RBUTTONDOWN = 516;

	private const int WM_RBUTTONUP = 517;

	private const int WM_MOUSEWHEEL = 522;

	private const int WM_QUIT = 18;

	private const uint MOUSEEVENTF_RIGHTDOWN = 8u;

	private const uint MOUSEEVENTF_RIGHTUP = 16u;

	private const int VK_LWIN = 91;

	private const int VK_RWIN = 92;

	private const int VK_CONTROL = 17;

	private const int VK_LCONTROL = 162;

	private const int VK_RCONTROL = 163;

	private const int VK_ESCAPE = 27;

	private const int VK_BACK = 8;

	private const int VK_RMENU = 165;   // right Alt = AltGr (LCtrl+RAlt); excluded from the panic combo so AltGr can't trigger it

	private const int VK_C = 67;

	private const int VK_I = 73;

	private const int VK_E = 69;

	private const int VK_TAB = 9;

	private const int VK_S = 83;

	private const int VK_SHIFT = 16;

	private const int VK_MENU = 18;

	private const int VK_LEFT = 37;

	private const int VK_RIGHT = 39;

	private const int VK_VOLUME_MUTE = 173;

	private const int VK_VOLUME_DOWN = 174;

	private const int VK_VOLUME_UP = 175;

	private static readonly nuint MagicExtra = 8519405u;

	private bool _swallowNextRUp;

	private int _rcX;

	private int _rcY;

	private bool _muteHeld;

	public static long LastTriggerTs;

	private readonly LowLevelProc _kbProc;

	private readonly LowLevelProc _mouseProc;

	private readonly Thread _thread;

	private uint _threadId;

	private nint _kbHook;

	private nint _mouseHook;

	// Hot-corner zones published by HotCorners as [left, top, right, bottom, bit] quintuples (physical pixels, the
	// same space as the hook's points). The move fast path tests them and reports only zone changes.
	private volatile int[] _hotZones = Array.Empty<int>();

	private int _hotMask;

	// Raised on the hook thread when the set of zones under the pointer changes (never per move).
	internal volatile Action<int>? HotZoneChanged;

	// Where the mouse is going with that change (hook thread). Windows moves the pointer only after the hook has answered, so
	// whoever asks Windows at this moment may still be told the place before.
	internal System.Drawing.Point HotAt;

	// Events each hook has seen (written by the hook thread only). The shell clock's liveness check compares them with
	// what the system saw (cursor movement, GetLastInputInfo) to tell a hook that Windows removed (see InputHookLiveness).
	private int _mouseEvents;

	private int _keyEvents;

	internal int MouseEvents => Volatile.Read(ref _mouseEvents);

	internal int KeyEvents => Volatile.Read(ref _keyEvents);

	// True while the low-level mouse hook is installed.
	internal bool MouseHookActive => _mouseHook != IntPtr.Zero;

	// Raised on the hook thread after the hooks were installed (or re-installed), and when an install failed.
	internal event Action? HooksInstalled;

	internal event Action? HookInstallFailed;

	internal int Reinstalls;

	private const uint WM_APP_REHOOK = 0x8001u;

	private bool _winDown;

	private bool _otherKeyWhileWin;

	private bool _swallowCUp;

	private bool _swallowIUp;

	private bool _swallowEUp;

	private bool _swallowRKeyUp;

	private bool _swallowTabUp;

	private bool _swallowSUp;

	private bool _swallowZUp;

	private bool _swallowNUp, _swallowVUp;

	private bool _swallowAUp;

	private bool _swallowLeftUp;

	private bool _swallowRightUp;

	private bool _comboConsumed;

	private bool _ctrlDown;

	private readonly uint _ownPid = (uint)Environment.ProcessId;

	private readonly List<RECT> _startRects = new List<RECT>();

	// Immutable copy of _startRects, published by the hook thread after each recompute, so the UI thread can hit-test
	// the native Start button without touching the list the hook thread clears and refills.
	private volatile RECT[] _startRectsSnap = Array.Empty<RECT>();

	private int _sbStamp = int.MinValue;

	public bool DominantMode { get; set; }

	// Windows' own shell is on: every key goes to Windows, except the way out (Ctrl+Alt+Shift+Backspace).
	private volatile bool _standsBack;

	public bool StandsBack { get { return _standsBack; } set { _standsBack = value; } }

	// While a game is in front (Slipstream) the mouse is not hooked at all: every report of the mouse goes through such a hook
	// first and waits for this program's answer. It is back the moment the launcher is used or another window is in front.
	internal void RestMouse(bool rest)
	{
		_mouseRests = rest;
		if (_threadId != 0)
		{
			PostThreadMessage(_threadId, WM_APP_REHOOK, rest ? 4 : 8, IntPtr.Zero);
		}
	}

	private volatile bool _mouseRests;

	// The Windows keys do nothing (a game is in front and the user wants it so).
	internal volatile bool NoWinKey;

	public bool ReplaceDesktopMenu { get; set; } = true;

	private volatile bool _handleVolumeKeys;
	// Set from a background Task (audio COM init moved off the boot path); read on the hook thread — volatile so the
	// hook sees the flip promptly (worst case volume keys stay native for a few extra ms at boot).
	public bool HandleVolumeKeys { get { return _handleVolumeKeys; } set { _handleVolumeKeys = value; } }

	public bool ReplaceStartButton { get; set; } = true;

	// True while the Metro Start screen is visible. Gates the global Start-button click interception so that, when
	// Start is open, clicks in the bottom-left (e.g. the Metro Apps down-arrow) are never swallowed to toggle Start.
	public bool StartOpen { get; set; }

	public bool ReplaceExplorerShortcut { get; set; } = true;

	public event Action? WinTapped;

	public event Action? WinCTapped;

	public event Action? WinITapped;

	public event Action? WinETapped;

	// Win+R, when the launcher has a Run window of its own; null leaves the keys to Windows.
	internal volatile Action? RunKeys;

	public event Action? WinTabTapped;

	public event Action? WinSTapped;

	public event Action? WinZTapped;

	public event Action? WinATapped;

	// Panic / escape hatch: Ctrl+Alt+Shift+Backspace. Deliberately obscure so it can never fire by accident — it
	// cleanly exits the launcher and restores the native Windows shell (see App wiring -> ExitApp).
	public event Action? PanicRestore;

	// Ctrl+Alt+Shift+R: the rescue page.
	public event Action? RescueAsked;

	public event Action? WinSnapLeft;

	public event Action? WinSnapRight;

	public event Action? WinMoveLeft;

	public event Action? WinMoveRight;

	public event Action? StartButtonClicked;

	// (x, y, time): time = MSLLHOOKSTRUCT.time, the input's own GetTickCount timestamp, so consumers can judge a press by when it
	// happened rather than when the threadpool + dispatcher hop delivered it.
	public event Action<int, int, int>? GlobalLeftDown;

	public event Action<int, int, int>? GlobalRightDown;

	// The foreground window at the moment of the last left press anywhere, stamped in the hook before the press is
	// delivered. A taskbar click decides minimize vs activate from it, as Explorer decides from the window that was
	// active when the button went down (a light dismiss on press can hand the foreground back before the release).
	internal sealed class PressStamp
	{
		public readonly nint Foreground;

		public readonly long Tick;

		public PressStamp(nint foreground, long tick)
		{
			Foreground = foreground;
			Tick = tick;
		}
	}

	internal static volatile PressStamp? LastLeftPress;

	// Left-button up + mouse move, surfaced ONLY while TrackMouseDrag is set (the charms edge-pull gesture arms it on
	// an edge mouse-down and clears it on release), so there is zero per-move overhead when no gesture is in progress.
	public event Action<int, int>? GlobalLeftUp;

	public event Action<int, int>? GlobalMouseMove;

	public bool TrackMouseDrag;

	public event Func<int, int, int, bool>? GlobalMouseWheel;

	// The keys of an open tray flyout (the clock and volume flyouts never take the foreground, so the keyboard reaches them
	// only through here). Raised on the hook thread with the key's vk (Escape, PageUp, PageDown, End, Home or an arrow,
	// pressed with no Ctrl, Alt, Shift or Win); true = the flyout took it, and neither the press nor its release reaches the
	// focused app.
	public event Func<int, bool>? GlobalFlyoutKey;

	// The flyout keys (bit vk - VK_ESCAPE) held by a press a flyout took (their repeats and releases are swallowed too), and
	// those held by a press the app got (their repeats are never offered to a flyout).
	private int _flyoutKeyUps;

	private int _appKeyDowns;

	// RouteFlyoutKey as one delegate (no allocation per key event).
	private readonly Func<int, bool> _routeFlyoutKey;

	public event Action<int, int>? DesktopRightClick;

	// Right-click on a desktop ICON that resolved to a file: x, y, the file path, and whether it is a directory. The shell
	// shows its own file context menu for it (Explorer's native icon menu is unreliable under the launcher's takeover).
	internal event Action<int, int, DesktopPick>? DesktopIconRightClick;

	// When the last right-click on the desktop was released: the menu logs how long it took to appear.
	internal static long DesktopClickStamp;

	// Ctrl+Shift+Esc (the application opens its own window, or Windows' Task Manager when it does not answer).
	internal Action? TaskManagerKeys;

	public event Action? VolumeUp;

	public event Action? VolumeDown;

	public event Action? VolumeMute;

	public WinKeyHook()
	{
		PerfProbe.Refuse("WinKeyHook");
		_kbProc = KeyboardCallback;
		_mouseProc = MouseCallback;
		_routeFlyoutKey = RouteFlyoutKey;
		_thread = new Thread(HookThread)
		{
			IsBackground = true,
			Priority = ThreadPriority.Highest,
			Name = "InputHook"
		};
		_thread.Start();
	}

	private void HookThread()
	{
		_threadId = GetCurrentThreadId();
		ProcessPerformancePolicy.AlwaysQuick();
		_kbHook = SetWindowsHookEx(13, _kbProc, IntPtr.Zero, 0u);
		_mouseHook = SetWindowsHookEx(14, _mouseProc, IntPtr.Zero, 0u);
		if (_kbHook == IntPtr.Zero || _mouseHook == IntPtr.Zero)
		{
			Logger.Log($"SetWindowsHookEx failed: kb={_kbHook}, mouse={_mouseHook}, err={Marshal.GetLastWin32Error()}");
			RaiseHookEvent(HookInstallFailed);
			return;
		}
		Logger.Log("Input hooks installed (keyboard + mouse)");
		RaiseHookEvent(HooksInstalled);
		MSG msg;
		while (GetMessage(out msg, IntPtr.Zero, 0u, 0u) > 0)
		{
			if (msg.hwnd == IntPtr.Zero && msg.message == WM_APP_REHOOK)
			{
				Rehook((int)msg.wParam);
				continue;
			}
			TranslateMessage(ref msg);
			DispatchMessage(ref msg);
		}
		if (_kbHook != IntPtr.Zero)
		{
			UnhookWindowsHookEx(_kbHook);
		}
		if (_mouseHook != IntPtr.Zero)
		{
			UnhookWindowsHookEx(_mouseHook);
		}
		_kbHook = (_mouseHook = IntPtr.Zero);
		Logger.Log("Input hooks removed");
	}

	// Windows removes a low-level hook silently when a callback overruns LowLevelHooksTimeout. Re-installing it on this
	// thread restores Start/Win-key interception or the hot corners (asked for by the shell clock's liveness check). Only
	// the hook proven dead is re-installed: a fresh hook goes to the front of the chain, ahead of hooks other programs
	// installed later (a fullscreen remote-desktop or VM client capturing the keyboard), so a live one is never touched.
	// which: 1 keyboard, 2 mouse.
	private void Rehook(int which)
	{
		if (which == 4)
		{
			if (_mouseHook != IntPtr.Zero && _mouseRests)
			{
				UnhookWindowsHookEx(_mouseHook);
				_mouseHook = IntPtr.Zero;
				_hotMask = 0;
			}
			return;
		}
		if (which == 8)
		{
			if (_mouseHook == IntPtr.Zero && !_mouseRests)
			{
				_mouseHook = SetWindowsHookEx(14, _mouseProc, IntPtr.Zero, 0u);
				RaiseHookEvent(_mouseHook != IntPtr.Zero ? HooksInstalled : HookInstallFailed);
			}
			return;
		}
		if (_mouseRests && (which &= 1) == 0)
		{
			return;
		}
		Reinstalls++;
		bool kb = (which & 1) != 0;
		bool mouse = (which & 2) != 0;
		if (kb)
		{
			if (_kbHook != IntPtr.Zero)
			{
				UnhookWindowsHookEx(_kbHook);   // fails harmlessly when Windows already removed it
			}
			_kbHook = SetWindowsHookEx(13, _kbProc, IntPtr.Zero, 0u);
		}
		if (mouse)
		{
			if (_mouseHook != IntPtr.Zero)
			{
				UnhookWindowsHookEx(_mouseHook);
			}
			_mouseHook = SetWindowsHookEx(14, _mouseProc, IntPtr.Zero, 0u);
		}
		string what = kb && mouse ? "keyboard + mouse" : (kb ? "keyboard" : "mouse");
		if ((kb && _kbHook == IntPtr.Zero) || (mouse && _mouseHook == IntPtr.Zero))
		{
			Logger.Log($"Input hook re-install failed ({what}): kb={_kbHook}, mouse={_mouseHook}, err={Marshal.GetLastWin32Error()}");
			if (_mouseHook == IntPtr.Zero)
			{
				RaiseHookEvent(HookInstallFailed);   // the hot corners fall back to their poll
			}
			return;
		}
		Logger.Log($"Input hook re-installed ({what})");
		if (mouse)
		{
			RaiseHookEvent(HooksInstalled);
		}
	}

	internal void RequestReinstall(bool keyboard, bool mouse)
	{
		int which = (keyboard ? 1 : 0) | (mouse ? 2 : 0);
		if (_threadId != 0 && which != 0)
		{
			PostThreadMessage(_threadId, WM_APP_REHOOK, which, IntPtr.Zero);
		}
	}

	internal void SetHotZones(int[] zones)
	{
		_hotMask = 0;
		_hotZones = zones ?? Array.Empty<int>();
	}

	private static void RaiseHookEvent(Action? handler)
	{
		if (handler == null)
		{
			return;
		}
		try
		{
			handler();
		}
		catch (Exception ex)
		{
			Logger.Log("Input hook event handler failed: " + ex.Message);
		}
	}

	private nint KeyboardCallback(int nCode, nint wParam, nint lParam)
	{
		_keyEvents++;
		if (ShellClock.WantKick)
		{
			ShellClock.RequestKick();
		}
		if (nCode >= 0)
		{
			KBDLLHOOKSTRUCT info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
			if (info.dwExtraInfo != MagicExtra)
			{
				int msg = (int)wParam;
				bool flag = ((msg == 256 || msg == 260) ? true : false);
				bool isDown = flag;
				flag = ((msg == 257 || msg == 261) ? true : false);
				bool isUp = flag;
				int vkCode = info.vkCode;
				flag = (uint)(vkCode - 91) <= 1u;
				bool curIsWin = flag;
				vkCode = info.vkCode;
				flag = (uint)(vkCode - 162) <= 1u;
				bool curIsCtrl = flag;
				if (_winDown && !curIsWin && (GetAsyncKeyState(91) & 0x8000) == 0 && (GetAsyncKeyState(92) & 0x8000) == 0)
				{
					_winDown = false;
					_otherKeyWhileWin = false;
					_comboConsumed = false;
					_swallowCUp = false;
					_swallowIUp = false;
					_swallowEUp = _swallowRKeyUp = false;
					_swallowTabUp = false;
					_swallowSUp = false;
					_swallowZUp = _swallowNUp = _swallowVUp = false;
					_swallowAUp = false;
					_swallowLeftUp = false;
					_swallowRightUp = false;
				}
				if (_ctrlDown && !curIsCtrl && (GetAsyncKeyState(17) & 0x8000) == 0)
				{
					_ctrlDown = false;
				}
				bool handleVolumeKeys = HandleVolumeKeys && !StandsBack;
				bool flag2 = handleVolumeKeys;
				if (flag2)
				{
					vkCode = info.vkCode;
					flag = (uint)(vkCode - 173) <= 2u;
					flag2 = flag;
				}
				if (flag2)
				{
					if (isDown)
					{
						if (info.vkCode == 175)
						{
							Raise(VolumeUp);
						}
						else if (info.vkCode == 174)
						{
							Raise(VolumeDown);
						}
						else if (!_muteHeld)
						{
							_muteHeld = true;
							Raise(VolumeMute);
						}
					}
					else if (isUp && info.vkCode == 173)
					{
						_muteHeld = false;
					}
					return 1;
				}
				vkCode = info.vkCode;
				if ((uint)(vkCode - 162) <= 1u)
				{
					_ctrlDown = isDown;
				}
				// PANIC / escape hatch: Ctrl+Alt+Shift+Backspace -> cleanly exit the launcher and restore the native
				// Windows shell. Deliberately obscure so it can never fire by accident; swallowed so it never leaks to
				// the focused app. Handled before any other combo so it works even if another key-state machine is mid-flight.
				if (isDown && info.vkCode == VK_BACK
					&& (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0
					&& (GetAsyncKeyState(VK_MENU) & 0x8000) != 0
					&& (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0
					&& (GetAsyncKeyState(VK_RMENU) & 0x8000) == 0)   // exclude AltGr (RAlt): it injects LCtrl+RAlt and would else false-fire
				{
					Raise(PanicRestore);
					return 1;
				}
				if (isDown && info.vkCode == 'R'
					&& (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0
					&& (GetAsyncKeyState(VK_MENU) & 0x8000) != 0
					&& (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0
					&& (GetAsyncKeyState(VK_RMENU) & 0x8000) == 0)
				{
					Raise(RescueAsked);
					return 1;
				}
				if (NoWinKey && info.vkCode is 91 or 92)
				{
					_winDown = false;
					return 1;
				}
				if (StandsBack)
				{
					_winDown = false;
					return CallNextHookEx(_kbHook, nCode, wParam, lParam);
				}
				if ((isDown || isUp) && (info.vkCode == VK_TAB || SwitchPanel.Keys.Open || info.vkCode is 18 or 164 or 165 || isUp)
					&& SwitchPanel.Keys.Key(info.vkCode, isDown, (info.flags & 0x20) != 0, (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0, !_winDown && (GetAsyncKeyState(VK_CONTROL) & 0x8000) == 0, SwitchPanel.May, SwitchPanel.Ask))
				{
					return 1;
				}
				if ((isDown || isUp) && QuickLook.On && QuickLook.Key(info.vkCode, isDown, info.vkCode == 32 && (_winDown || OtherModifierHeld())))
				{
					return 1;
				}
				vkCode = info.vkCode;
				if ((uint)(vkCode - 91) <= 1u)
				{
					if (isDown)
					{
						_winDown = true;
						_otherKeyWhileWin = false;
						_swallowCUp = (_swallowIUp = (_swallowEUp = (_swallowRKeyUp = (_swallowTabUp = (_swallowSUp = (_swallowLeftUp = (_swallowRightUp = false)))))));
						_swallowAUp = false;
						_swallowZUp = _swallowNUp = _swallowVUp = false;
					}
					else if (isUp && _winDown)
					{
						_winDown = false;
						_swallowCUp = (_swallowIUp = (_swallowEUp = (_swallowRKeyUp = (_swallowTabUp = (_swallowSUp = (_swallowLeftUp = (_swallowRightUp = false)))))));
						_swallowAUp = false;
						bool bareTap = !_otherKeyWhileWin;
						bool consumedCombo = _comboConsumed;
						_comboConsumed = false;
						if (bareTap | consumedCombo)
						{
							ushort vk = (ushort)info.vkCode;
							if (bareTap)
							{
								LastTriggerTs = Stopwatch.GetTimestamp();
							}
							ThreadPool.QueueUserWorkItem(delegate
							{
								InjectCancelSequence(vk);
								if (bareTap)
								{
									Raise(WinTapped);
								}
							});
							return 1;
						}
					}
				}
				else
				{
					if (((info.vkCode == 27) & isDown) && _ctrlDown && !_winDown && (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0)
					{
						Action? own = TaskManagerKeys;
						if (own == null)
						{
							return CallNextHookEx(_kbHook, nCode, wParam, lParam);   // Windows' own
						}
						Raise(own);
						return 1;
					}
					if (((info.vkCode == 27) & isDown) && _ctrlDown && !_winDown)
					{
						LastTriggerTs = Stopwatch.GetTimestamp();
						Raise(WinTapped);
						return 1;
					}
					// an open tray flyout's keys
					if (FlyoutKeyStep(ref _flyoutKeyUps, ref _appKeyDowns, info.vkCode, isDown, isUp, _winDown, _routeFlyoutKey))
					{
						return 1;
					}
					if (isDown && _winDown)
					{
						_otherKeyWhileWin = true;
						if (info.vkCode == 67)
						{
							_swallowCUp = true;
							_comboConsumed = true;
							Raise(WinCTapped);
							return 1;
						}
						if (info.vkCode == 73)
						{
							_swallowIUp = true;
							_comboConsumed = true;
							Raise(WinITapped);
							return 1;
						}
						if (info.vkCode == VK_E && DominantMode && ReplaceExplorerShortcut && !OtherModifierHeld())
						{
							if (!_swallowEUp)
							{
								_comboConsumed = true;
								Raise(WinETapped);
							}
							_swallowEUp = true;
							return 1;
						}
						if (info.vkCode == 0x52 && RunKeys is Action run && !OtherModifierHeld())
						{
							if (!_swallowRKeyUp)
							{
								_comboConsumed = true;
								Raise(run);
							}
							_swallowRKeyUp = true;
							return 1;
						}
						if (info.vkCode == 9 && ShellStyle.Edges)   // (in the other styles it is Windows' own view of all windows)
						{
							_swallowTabUp = true;
							_comboConsumed = true;
							Raise(WinTabTapped);
							return 1;
						}
						if (info.vkCode == 83 && DominantMode && !OtherModifierHeld())
						{
							if (!_swallowSUp)
							{
								_comboConsumed = true;
								Raise(WinSTapped);
							}
							_swallowSUp = true;
							return 1;
						}
						// Win+Z: the bar of arrangements for the window in front.
						if (info.vkCode == 90 && DominantMode && SnapLayouts.Instance != null && !OtherModifierHeld())
						{
							if (!_swallowZUp)
							{
								_comboConsumed = true;
								Raise(WinZTapped);
							}
							_swallowZUp = true;
							return 1;
						}
						// Win+N: our list of notifications, and Win+Shift+V: the keyboard to our newest card. While Windows shows them, or
						// no card of ours is up, both keys are Windows'.
						if (info.vkCode == 78 && Notices.Ours && !OtherModifierHeld())
						{
							if (!_swallowNUp)
							{
								_comboConsumed = true;
								Raise(static () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(static () => Notices.Screen.ToggleList()));
							}
							_swallowNUp = true;
							return 1;
						}
						if (info.vkCode == 86 && Notices.CardsUp && ShiftOnlyHeld())
						{
							if (!_swallowVUp)
							{
								_comboConsumed = true;
								Raise(static () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(static () => Notices.Screen.NextCard()));
							}
							_swallowVUp = true;
							return 1;
						}
						// Win+A → our Action Center (suppress the native one). Gated on DominantMode like Win+S.
						if (info.vkCode == 65 && DominantMode && !OtherModifierHeld())
						{
							if (!_swallowAUp)
							{
								_comboConsumed = true;
								Raise(WinATapped);
							}
							_swallowAUp = true;
							return 1;
						}
						if ((info.vkCode == 37 || info.vkCode == 39) && !OtherModifierHeld())
						{
							nint fg = GetForegroundWindow();
							if (fg == IntPtr.Zero)
							{
								return CallNextHookEx(_kbHook, nCode, wParam, lParam);
							}
							GetWindowThreadProcessId(fg, out var fgpid);
							if (fgpid == _ownPid)
							{
								return CallNextHookEx(_kbHook, nCode, wParam, lParam);
							}
							bool left = info.vkCode == 37;
							if (left ? (!_swallowLeftUp) : (!_swallowRightUp))
							{
								_comboConsumed = true;
								try
								{
									(left ? WinSnapLeft : WinSnapRight)?.Invoke();
								}
								catch (Exception ex)
								{
									Logger.Log("Snap raise failed: " + ex.Message);
								}
							}
							if (left)
							{
								_swallowLeftUp = true;
							}
							else
							{
								_swallowRightUp = true;
							}
							return 1;
						}
						if ((info.vkCode == 37 || info.vkCode == 39) && ShiftOnlyHeld())
						{
							nint fg2 = GetForegroundWindow();
							if (fg2 == IntPtr.Zero)
							{
								return CallNextHookEx(_kbHook, nCode, wParam, lParam);
							}
							GetWindowThreadProcessId(fg2, out var fgpid2);
							if (fgpid2 == _ownPid)
							{
								return CallNextHookEx(_kbHook, nCode, wParam, lParam);
							}
							bool left2 = info.vkCode == 37;
							if (left2 ? (!_swallowLeftUp) : (!_swallowRightUp))
							{
								_comboConsumed = true;
								try
								{
									(left2 ? WinMoveLeft : WinMoveRight)?.Invoke();
								}
								catch (Exception ex2)
								{
									Logger.Log("Move raise failed: " + ex2.Message);
								}
							}
							if (left2)
							{
								_swallowLeftUp = true;
							}
							else
							{
								_swallowRightUp = true;
							}
							return 1;
						}
					}
					else
					{
						if (isUp && _swallowCUp && info.vkCode == 67)
						{
							_swallowCUp = false;
							return 1;
						}
						if (isUp && _swallowIUp && info.vkCode == 73)
						{
							_swallowIUp = false;
							return 1;
						}
						if (isUp && _swallowEUp && info.vkCode == VK_E)
						{
							_swallowEUp = false;
							return 1;
						}
						if (isUp && _swallowRKeyUp && info.vkCode == 0x52)
						{
							_swallowRKeyUp = false;
							return 1;
						}
						if (isUp && _swallowTabUp && info.vkCode == 9)
						{
							_swallowTabUp = false;
							return 1;
						}
						if (isUp && _swallowSUp && info.vkCode == 83)
						{
							_swallowSUp = false;
							return 1;
						}
						if (isUp && _swallowNUp && info.vkCode == 78)
						{
							_swallowNUp = false;
							return 1;
						}
						if (isUp && _swallowVUp && info.vkCode == 86)
						{
							_swallowVUp = false;
							return 1;
						}
						if (isUp && _swallowZUp && info.vkCode == 90)
						{
							_swallowZUp = false;
							return 1;
						}
						if (isUp && _swallowAUp && info.vkCode == 65)
						{
							_swallowAUp = false;
							return 1;
						}
						if (isUp && _swallowLeftUp && info.vkCode == 37)
						{
							_swallowLeftUp = false;
							return 1;
						}
						if (isUp && _swallowRightUp && info.vkCode == 39)
						{
							_swallowRightUp = false;
							return 1;
						}
					}
				}
			}
		}
		return CallNextHookEx(_kbHook, nCode, wParam, lParam);
	}

	private nint MouseCallback(int nCode, nint wParam, nint lParam)
	{
		int wm = (int)wParam;
		_mouseEvents++;
		if (ShellClock.WantKick)
		{
			ShellClock.RequestKick();
		}
		// Most events are plain moves and nothing needs them unless a zone or a drag is armed.
		if (wm == 512 && !TrackMouseDrag && _hotZones.Length == 0)
		{
			return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
		}
		// Hot-corner zones: a few compares per move; only a change of the zones under the pointer is reported.
		if (wm == 512 && nCode >= 0)
		{
			int[] zones = _hotZones;
			if (zones.Length != 0)
			{
				int mx = Marshal.ReadInt32(lParam);
				int my = Marshal.ReadInt32(lParam, 4);
				int mask = HotCorners.ZoneMask(mx, my, zones);
				if (mask != _hotMask)
				{
					_hotMask = mask;
					HotAt = new System.Drawing.Point(mx, my);
					Action<int>? changed = HotZoneChanged;
					if (changed != null)
					{
						try
						{
							changed(mask);
						}
						catch
						{
						}
					}
				}
			}
		}
		// Charms edge-pull drag: only while armed. Pure OBSERVER — we never return 1, so the underlying window still
		// receives every move/up unchanged (no interference with scrollbars, resize borders, window drags, selection).
		if (nCode >= 0 && TrackMouseDrag && (wm == 512 || wm == 514))
		{
			MSLLHOOKSTRUCT dm = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
			if (dm.dwExtraInfo != MagicExtra)
			{
				int dx = dm.ptX;
				int dy = dm.ptY;
				Action<int, int>? dev = ((wm == 512) ? GlobalMouseMove : GlobalLeftUp);
				if (dev != null)
				{
					ThreadPool.QueueUserWorkItem(delegate { dev(dx, dy); });
				}
			}
			return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
		}
		if (nCode >= 0 && (wm == WM_LBUTTONDOWN || wm == WM_RBUTTONDOWN || wm == WM_RBUTTONUP || wm == WM_MOUSEWHEEL))
		{
			MSLLHOOKSTRUCT info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
			if (info.dwExtraInfo != MagicExtra)
			{
				if (wm == WM_LBUTTONDOWN)
				{
					// Before the press is delivered and before any light dismiss runs (both can move the foreground).
					LastLeftPress = new PressStamp(GetForegroundWindow(), Environment.TickCount64);
					Genie.Pressed(info.ptX, info.ptY);
				}
				int x = info.ptX;
				int y = info.ptY;
				if (wm == WM_MOUSEWHEEL)
				{
					int delta = unchecked((short)((uint)info.mouseData >> 16));
					Func<int, int, int, bool>? wheelRoute = GlobalMouseWheel;
					if (delta != 0 && wheelRoute != null)
					{
						try
						{
							if (wheelRoute(x, y, delta))
							{
								return 1;
							}
						}
						catch (Exception ex)
						{
							Logger.Log("Global mouse-wheel route failed: " + ex.Message);
						}
					}
					return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
				}
				if (wm == 517)
				{
					if (_swallowNextRUp)
					{
						_swallowNextRUp = false;
						int px = _rcX;
						int py = _rcY;
						DesktopClickStamp = System.Diagnostics.Stopwatch.GetTimestamp();
						ThreadPool.QueueUserWorkItem(delegate
						{
							ClassifyDesktopRightClick(px, py);
						});
						return 1;
					}
					return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
				}
				// The Start-button hit is decided before the press is broadcast: the hit test also publishes the rect
				// snapshot the UI thread's light dismiss reads, so even the first press never meets an empty snapshot.
				bool startHit = wm == 513 && ReplaceStartButton && !StartOpen && HitsStartButton(x, y);
				Action<int, int, int> ev = ((wm == 513) ? GlobalLeftDown : GlobalRightDown);
				if (ev != null)
				{
					int downTime = info.time;   // the input's own timestamp: immune to the hop delay below
					ThreadPool.QueueUserWorkItem(delegate
					{
						ev(x, y, downTime);
					});
				}
				if (startHit)
				{
					Raise(StartButtonClicked);
					return 1;
				}
				// Shift + right-click goes to Windows untouched: its own full menu, as everywhere else.
				if (wm == 516 && ReplaceDesktopMenu && (GetAsyncKeyState(VK_SHIFT) & 0x8000) == 0 && DesktopHit.IsDesktop(x, y))
				{
					_swallowNextRUp = true;
					_rcX = x;
					_rcY = y;
					return 1;
				}
			}
		}
		return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
	}

	private void ClassifyDesktopRightClick(int x, int y)
	{
		bool empty = false;
		int role = -9;
		string? name = null;
		DesktopPick? pick = null;
		long t0 = Environment.TickCount64;
		try
		{
			empty = EmptyBackgroundBounded(x, y, 400, out role, out name, out pick);
		}
		catch (Exception ex)
		{
			Logger.Log("Desktop RC classify: " + ex.Message);
		}
		if (empty)
		{
			Logger.Log("[rc-diag] pt=(" + x + "," + y + ") empty=True role=" + role + " ms=" + (Environment.TickCount64 - t0) + " -> launcher-menu");
			DesktopRightClick?.Invoke(x, y);
			return;
		}
		// Over an icon: the launcher's own menu for the file or the system item behind it. Anything that cannot be named with
		// certainty goes back to Explorer.
		bool exact = pick != null;
		if (pick == null && role == 34 /* ROLE_SYSTEM_LISTITEM = a desktop icon */ && !string.IsNullOrEmpty(name) && DesktopShell.ResolveDesktopItem(name, out string path, out bool isDir))
		{
			pick = new DesktopPick(path, isDir, new string[] { path });   // by its label, when the desktop did not say which file it is
		}
		bool ours = pick != null && pick.All.Count > 0;
		Logger.Log("[rc-diag] pt=(" + x + "," + y + ") empty=False role=" + role + " name='" + (name ?? "") + "' ms=" + (Environment.TickCount64 - t0) + " -> " + (ours ? ((exact ? "launcher-file-menu:" : "launcher-file-menu by label:") + pick!.Path + (pick.All.Count > 1 ? " +" + (pick.All.Count - 1) : "")) : "reinject-native"));
		if (ours)
		{
			DesktopIconRightClick?.Invoke(x, y, pick!);
			return;
		}
		ReinjectRightClick(x, y);
	}

	// The empty-vs-icon test uses MSAA (AccessibleObjectFromPoint), which blocks on Explorer's UI thread and can hang for
	// seconds when Explorer is busy (a taskbar fight, a display-driver reset) or for a specific item's accessibility
	// provider. The right-click has ALREADY been swallowed by the time we get here, so a hang here eats the click and the
	// menu never appears - exactly the "right-click does nothing and freezes on certain icons" report. Bound it: if the
	// check does not answer quickly, treat the point as not-empty and re-inject, so the worst case is the native menu a
	// moment later, never a lost click. The stuck probe is left on its own background thread; it returns or dies with us.
	private static bool EmptyBackgroundBounded(int x, int y, int timeoutMs, out int role, out string? itemName, out DesktopPick? pick)
	{
		bool result = false;
		int probedRole = -9;
		string? probedName = null;
		DesktopPick? probedPick = null;
		ManualResetEventSlim done = new ManualResetEventSlim(false);
		Thread probe = new Thread(delegate()
		{
			try
			{
				result = DesktopHit.IsEmptyBackground(x, y, out probedRole, out probedName, out int index);
				if (!result && !string.IsNullOrEmpty(probedName))
				{
					probedPick = DesktopView.Pick(index, probedName);
				}
			}
			catch
			{
				probedPick = null;   // the label still decides
			}
			finally
			{
				try { done.Set(); } catch { }
			}
		})
		{
			IsBackground = true,
			Name = "DesktopRCClassify"
		};
		probe.SetApartmentState(ApartmentState.STA);
		probe.Start();
		if (!done.Wait(timeoutMs))
		{
			role = -9;
			itemName = null;
			pick = null;
			Logger.Log("Desktop RC classify: accessibility check slow (> " + timeoutMs + " ms) - using the native menu");
			return false;
		}
		role = probedRole;
		itemName = probedName;
		pick = probedPick;
		return result;
	}

	// Hands the click back to Explorer as a real right-click, so Windows shows its own menu. The extra-info tag keeps our hook
	// from taking it again. (Posting WM_CONTEXTMENU instead opened nothing on the Recycle Bin: a posted message neither selects
	// the item nor carries the input the Windows 11 menu wants.)
	private static void ReinjectRightClick(int x, int y)
	{
		try
		{
			SetCursorPos(x, y);
			INPUT[] inputs = new INPUT[2]
			{
				MakeMouse(8u),
				MakeMouse(16u)
			};
			SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
		}
		catch (Exception ex)
		{
			Logger.Log("Reinject right-click: " + ex.Message);
		}
	}

	// "Full Windows menu": Windows' own menu at the same place. Waits until the launcher's menu is off the screen, so the
	// click lands on the desktop.
	internal static void ShowNativeMenu(int x, int y)
	{
		ThreadPool.QueueUserWorkItem(delegate
		{
			for (int i = 0; i < 40 && !DesktopHit.IsDesktop(x, y); i++)
			{
				Thread.Sleep(15);
			}
			if (DesktopHit.IsDesktop(x, y))
			{
				ReinjectRightClick(x, y);
			}
		});
	}

	private static INPUT MakeMouse(uint flags)
	{
		return new INPUT
		{
			type = 0u,
			u = new InputUnion
			{
				mi = new MOUSEINPUT
				{
					dwFlags = flags,
					dwExtraInfo = MagicExtra
				}
			}
		};
	}

	private bool HitsStartButton(int x, int y)
	{
		int now = Environment.TickCount;
		if (now - _sbStamp > 2000 || _sbStamp == int.MinValue)
		{
			_sbStamp = now;
			ComputeStartButtonRects();
		}
		foreach (RECT r in _startRects)
		{
			if (x >= r.L && x < r.R && y >= r.T && y < r.B)
			{
				return true;
			}
		}
		return false;
	}

	private void ComputeStartButtonRects()
	{
		_startRects.Clear();
		AddStartRect(AppBar.PrimaryNativeTaskbar());   // explorer's taskbar, not the launcher's own Shell_TrayWnd tray host
		nint sec = IntPtr.Zero;
		while ((sec = FindWindowEx(IntPtr.Zero, sec, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
		{
			AddStartRect(sec);
		}
		_startRectsSnap = _startRects.ToArray();
	}

	// Native Start button hit test for the UI thread (Windows 7 Start light dismiss). Reads only the published
	// snapshot and never recomputes.
	internal bool HitsNativeStartButtonSnapshot(int x, int y)
	{
		foreach (RECT r in _startRectsSnap)
		{
			if (x >= r.L && x < r.R && y >= r.T && y < r.B)
			{
				return true;
			}
		}
		return false;
	}

	private void AddStartRect(nint tray)
	{
		// The launcher hides Explorer's native taskbar (AppBar.HideNativeTaskbar -> SW_HIDE), so in the normal
		// takeover case the native tray is NOT visible and contributes no rect at all — HitsStartButton then stays
		// false and there is no oversized bottom-left catcher. This is the fix for "clicking almost anywhere bottom-
		// left toggles Start": the old code widened the rect to the rebar's left edge (rb.L), which for a centered/
		// Win11 taskbar spanned the whole bottom-left and swallowed clicks meant for the Metro Start Apps down-arrow.
		// Only a genuinely visible native bar now yields a small, clamped ~40-60px Start-button box.
		if (tray == IntPtr.Zero || !IsWindowVisible(tray) || !GetWindowRect(tray, out var tr))
		{
			return;
		}
		bool horizontal = tr.R - tr.L >= tr.B - tr.T;
		RECT r;
		if (horizontal)
		{
			int right = tr.L + Math.Clamp((tr.B - tr.T) * 3 / 2, 40, 60);
			r = new RECT
			{
				L = tr.L,
				T = tr.T,
				R = right,
				B = tr.B
			};
		}
		else
		{
			int bottom = tr.T + Math.Clamp((tr.R - tr.L) * 3 / 2, 40, 60);
			r = new RECT
			{
				L = tr.L,
				T = tr.T,
				R = tr.R,
				B = bottom
			};
		}
		_startRects.Add(r);
	}

	// The flyout keys' bookkeeping (pure, so QA can drive it): true = swallow this event. Only Escape and PageUp to Down
	// (0x1B, 0x21-0x28) are offered, never while Win is held. A press the flyout takes is its own, repeats and release
	// included; a press the app got stays the app's until it is released, so a held key never changes hands and the app never
	// misses a release. A repeat the flyout no longer takes (it closed) goes to the app as a fresh press, its release with it.
	internal static bool FlyoutKeyStep(ref int flyoutKeyUps, ref int appKeyDowns, int vk, bool isDown, bool isUp, bool winDown, Func<int, bool> route)
	{
		if (vk != VK_ESCAPE && (vk < 0x21 || vk > 0x28))
		{
			return false;
		}
		int bit = 1 << (vk - VK_ESCAPE);
		if (isDown)
		{
			if ((appKeyDowns & bit) == 0 && !winDown && route(vk))
			{
				flyoutKeyUps |= bit;
				return true;
			}
			flyoutKeyUps &= ~bit;
			appKeyDowns |= bit;
			return false;
		}
		if (isUp)
		{
			appKeyDowns &= ~bit;
			if ((flyoutKeyUps & bit) != 0)
			{
				flyoutKeyUps &= ~bit;
				return true;
			}
		}
		return false;
	}

	// Hook thread: offers a plain key (no modifier held) to an open tray flyout; a handler that throws keeps the key native.
	private bool RouteFlyoutKey(int vk)
	{
		Func<int, bool>? route = GlobalFlyoutKey;
		if (route == null || OtherModifierHeld())
		{
			return false;
		}
		try
		{
			return route(vk);
		}
		catch (Exception ex)
		{
			Logger.Log("Flyout key route failed: " + ex.Message);
			return false;
		}
	}

	private static bool OtherModifierHeld()
	{
		return (GetAsyncKeyState(16) & 0x8000) != 0 || (GetAsyncKeyState(18) & 0x8000) != 0 || (GetAsyncKeyState(17) & 0x8000) != 0;
	}

	private static bool ShiftOnlyHeld()
	{
		return (GetAsyncKeyState(16) & 0x8000) != 0 && (GetAsyncKeyState(18) & 0x8000) == 0 && (GetAsyncKeyState(17) & 0x8000) == 0;
	}

	private static void Raise(Action? handler)
	{
		if (handler == null)
		{
			return;
		}
		ThreadPool.QueueUserWorkItem(delegate
		{
			try
			{
				handler();
			}
			catch (Exception value)
			{
				Logger.Log($"Hook handler failed: {value}");
			}
		});
	}

	private static void InjectCancelSequence(ushort winVk)
	{
		INPUT[] inputs = new INPUT[3]
		{
			MakeKey(17, keyUp: false),
			MakeKey(winVk, keyUp: true),
			MakeKey(17, keyUp: true)
		};
		SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
	}

	// Lets go of a key the hook has kept from the program in front, so that it does not take it for a press of that key alone.
	internal static void LetGo(ushort vk) => InjectCancelSequence(vk);

	private static INPUT MakeKey(int vk, bool keyUp)
	{
		return new INPUT
		{
			type = 1u,
			u = new InputUnion
			{
				ki = new KEYBDINPUT
				{
					wVk = (ushort)vk,
					dwFlags = (keyUp ? 2u : 0u),
					dwExtraInfo = MagicExtra
				}
			}
		};
	}

	public void Dispose()
	{
		if (_threadId != 0)
		{
			PostThreadMessage(_threadId, 18u, IntPtr.Zero, IntPtr.Zero);
			_thread.Join(TimeSpan.FromSeconds(2L));
		}
		GC.SuppressFinalize(this);
	}

	[DllImport("user32.dll", SetLastError = true)]
	private static extern nint SetWindowsHookEx(int idHook, LowLevelProc lpfn, nint hMod, uint dwThreadId);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool UnhookWindowsHookEx(nint hhk);

	[DllImport("user32.dll")]
	private static extern nint CallNextHookEx(nint hhk, int nCode, nint wParam, nint lParam);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

	[DllImport("user32.dll")]
	private static extern bool SetCursorPos(int x, int y);

	[DllImport("user32.dll")]
	private static extern short GetAsyncKeyState(int vKey);

	[DllImport("user32.dll")]
	private static extern int GetMessage(out MSG lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

	[DllImport("user32.dll")]
	private static extern bool TranslateMessage(ref MSG lpMsg);

	[DllImport("user32.dll")]
	private static extern nint DispatchMessage(ref MSG lpMsg);

	[DllImport("user32.dll")]
	private static extern bool PostThreadMessage(uint idThread, uint msg, nint wParam, nint lParam);

	[DllImport("kernel32.dll")]
	private static extern uint GetCurrentThreadId();

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint FindWindow(string? lpClassName, string? lpWindowName);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint FindWindowEx(nint parent, nint after, string? cls, string? win);

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint hWnd, out RECT lpRect);

	[DllImport("user32.dll")]
	private static extern bool IsWindowVisible(nint hWnd);

	[DllImport("user32.dll")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint hWnd, out uint pid);

}
