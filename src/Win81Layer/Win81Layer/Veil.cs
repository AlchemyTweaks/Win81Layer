#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Win81Layer;

// Everything but the window in use gets darker: a plain dark window right behind it on each screen, which lets the mouse
// through. It follows when another window comes to the front and does nothing in between. Pictures and recordings of the
// screen do not have it.
internal static class Veil
{
	private const string Class = "AlchemyShellVeil";

	private static readonly Dictionary<string, nint> Windows = new Dictionary<string, nint>(StringComparer.OrdinalIgnoreCase);

	private static int _percent;

	private static bool _all;

	private static nint _hook, _under;

	private static readonly EventProc Proc = OnFront;

	private static readonly WindowProc Own = OwnProc;

	private static bool _registered;

	private static DispatcherTimer? _turn;

	private static double _shown, _to;

	private static long _last;

	internal static bool Up => _percent > 0;

	// Diagnostics: a test may put it on too, but only too thin to be seen.
	internal static bool QaThin;

	internal static nint[] QaWindows => Windows.Values.ToArray();

	internal static void QaBehind(nint w) => Follow(w, again: true);

	// 0: away. The UI thread's.
	internal static void Show(int percent, bool allScreens)
	{
		if (SettingsStore.ReadOnlyDiagnostics && !(QaThin && percent <= 1))
		{
			return;
		}
		_all = allScreens;
		if (_percent == percent && percent == 0)
		{
			return;
		}
		_percent = percent;
		if (percent == 0)
		{
			if (_hook != 0)
			{
				UnhookWinEvent(_hook);
				_hook = 0;
			}
			_under = 0;
			Turn(0.0);
			return;
		}
		if (_hook == 0)
		{
			_hook = SetWinEventHook(3u, 3u, 0, Proc, 0u, 0u, 0u);
		}
		Follow(GetForegroundWindow(), again: true);
	}

	private static void OnFront(nint hook, uint ev, nint w, int obj, int child, uint thread, uint time)
	{
		if (_percent > 0 && obj == 0)
		{
			Follow(w, again: false);
		}
	}

	private static void Follow(nint w, bool again)
	{
		nint root = w == 0 ? 0 : GetAncestor(w, 3u);   // (a dialog brings its owner with it)
		if (root == 0)
		{
			return;
		}
		GetWindowThreadProcessId(root, out uint pid);
		if (pid == (uint)Environment.ProcessId && !OwnWindows.Has(root) && !QaThin)
		{
			return;   // the launcher's bars and panels stand above it anyway
		}
		if (root == _under && !again)
		{
			return;
		}
		if (IsDesktop(root) || Fills(root))
		{
			_under = root;
			Turn(0.0);
			return;
		}
		_under = root;
		Make(root);
		Place(root);
		Turn(_percent / 100.0);
	}

	private static bool IsDesktop(nint w)
	{
		char[] c = new char[32];
		string name = new string(c, 0, Math.Max(0, GetClassName(w, c, c.Length)));
		return name is "Progman" or "WorkerW" or "Shell_TrayWnd" or "XamlExplorerHostIslandWindow" or "ForegroundStaging" or "MultitaskingViewFrame";
	}

	// A film or a game over a whole screen has nothing beside it, and is not to be drawn through anything.
	private static bool Fills(nint w)
	{
		if (Slipstream.Playing)
		{
			return true;
		}
		System.Windows.Forms.Screen s = System.Windows.Forms.Screen.FromHandle(w);
		return GetWindowRect(w, out Box r) && r.L <= s.Bounds.Left && r.T <= s.Bounds.Top && r.R >= s.Bounds.Right && r.B >= s.Bounds.Bottom && !IsZoomed(w);
	}

	private static void Make(nint front)
	{
		if (!_registered)
		{
			WNDCLASS c = new WNDCLASS { proc = Marshal.GetFunctionPointerForDelegate(Own), brush = GetStockObject(4), name = Class, module = GetModuleHandle(null) };
			_registered = RegisterClass(ref c) != 0;
		}
		System.Windows.Forms.Screen on = System.Windows.Forms.Screen.FromHandle(front);
		System.Windows.Forms.Screen[] screens = System.Windows.Forms.Screen.AllScreens.Where(s => _all || s.DeviceName == on.DeviceName).ToArray();
		foreach (string gone in Windows.Keys.Where(k => screens.All(s => s.DeviceName != k)).ToArray())
		{
			DestroyWindow(Windows[gone]);
			Windows.Remove(gone);
		}
		foreach (System.Windows.Forms.Screen s in screens)
		{
			System.Drawing.Rectangle b = s.Bounds;
			if (Windows.TryGetValue(s.DeviceName, out nint has) && IsWindow(has))
			{
				if (!GetWindowRect(has, out Box r) || r.L != b.Left || r.T != b.Top || r.R != b.Right || r.B != b.Bottom)
				{
					SetWindowPos(has, 0, b.Left, b.Top, b.Width, b.Height, 0x0014u);
				}
				continue;
			}
			// layered, lets the mouse through, no button on the taskbar, never active
			nint made = CreateWindowEx(0x080800A0u, Class, "", 0x80000000u, b.Left, b.Top, b.Width, b.Height, 0, 0, GetModuleHandle(null), 0);
			if (made == 0)
			{
				continue;
			}
			SetLayeredWindowAttributes(made, 0u, (byte)Math.Round(_shown * 255.0), 2u);
			SetWindowDisplayAffinity(made, 0x11u);
			int none = 1;
			DwmSetWindowAttribute(made, 3, ref none, 4);   // no movement of Windows' own
			Windows[s.DeviceName] = made;
		}
	}

	// Right behind the window in use.
	private static void Place(nint front)
	{
		foreach (nint v in Windows.Values)
		{
			SetWindowPos(v, front, 0, 0, 0, 0, 0x0253u);   // no move, no size, not active, shown, no owner order
		}
	}

	private static void Turn(double to)
	{
		_to = to;
		if (_shown == _to && (to > 0.0 || Windows.Count == 0))
		{
			return;
		}
		if (MacTokens.NewNow)
		{
			_turn?.Stop();
			if (!Motion.Enabled || Motion.Still)
			{
				Frames.Stop(Dims);
				_shown = _to;
				Paint();
				return;
			}
			_dim.Value = _shown;
			_dim.Fade(_to, MacSprings.Of27.FadeIn);
			Frames.Run(Dims);
			return;
		}
		if (_turn == null)
		{
			_turn = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(12.0) };
			_turn.Tick += delegate { Step(); };
		}
		if (!_turn.IsEnabled)
		{
			_last = Stopwatch.GetTimestamp();
			_turn.Start();
		}
	}

	// The new design of the macOS style: in the time of every other fade, in step with the pictures of the screen.
	private static readonly Spring _dim = new Spring(0.0, MacSprings.Of27.Move, 0.004);

	private static bool Dims(double dt)
	{
		if (!MacTokens.NewNow)
		{
			_shown = _to;   // (another style meanwhile)
			Paint();
			return false;
		}
		bool more = _dim.Step(dt);
		_shown = more ? _dim.Value : _to;
		Paint();
		return more;
	}

	private static void Step()
	{
		long now = Stopwatch.GetTimestamp();
		double dt = Math.Min(0.05, (now - _last) / (double)Stopwatch.Frequency);
		_last = now;
		double part = 1.0 - Math.Exp(-dt / 0.07);
		_shown += (_to - _shown) * part;
		if (Math.Abs(_to - _shown) < 0.004 || !Motion.Enabled)
		{
			_shown = _to;
			_turn!.Stop();
		}
		Paint();
	}

	private static void Paint()
	{
		foreach (nint v in Windows.Values)
		{
			SetLayeredWindowAttributes(v, 0u, (byte)Math.Round(_shown * 255.0), 2u);
		}
		if (_shown == 0.0)
		{
			foreach (nint v in Windows.Values)
			{
				DestroyWindow(v);
			}
			Windows.Clear();
		}
	}

	private static nint OwnProc(nint w, uint msg, nint a, nint b) => msg switch
	{
		0x84 => -1,   // the mouse goes through
		0x21 => 3,
		_ => DefWindowProc(w, msg, a, b)
	};

	// Once per tick of the shell clock while it is there: a window that has grown over the whole screen, screens that changed.
	internal static void Look()
	{
		if (_percent == 0)
		{
			return;
		}
		nint w = GetForegroundWindow();
		if (w == 0)
		{
			return;
		}
		nint root = GetAncestor(w, 3u);
		if (root == _under && (_to == 0.0) == (IsDesktop(root) || Fills(root)) && (_to == 0.0 || (_all ? Windows.Count == System.Windows.Forms.Screen.AllScreens.Length : Windows.ContainsKey(System.Windows.Forms.Screen.FromHandle(root).DeviceName))))
		{
			return;
		}
		Follow(w, again: true);
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Box
	{
		internal int L, T, R, B;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct WNDCLASS
	{
		internal uint style;
		internal nint proc;
		internal int extra1, extra2;
		internal nint module, icon, cursor, brush;
		internal string? menu;
		internal string name;
	}

	private delegate nint WindowProc(nint w, uint msg, nint a, nint b);

	private delegate void EventProc(nint hook, uint ev, nint w, int obj, int child, uint thread, uint time);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClass(ref WNDCLASS c);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(uint ex, string cls, string title, uint style, int x, int y, int w, int h, nint owner, nint menu, nint module, nint data);

	[DllImport("user32.dll")] private static extern bool DestroyWindow(nint w);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint DefWindowProc(nint w, uint msg, nint a, nint b);

	[DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint w, uint key, byte alpha, uint flags);

	[DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint w, uint affinity);

	[DllImport("user32.dll")] private static extern bool SetWindowPos(nint w, nint after, int x, int y, int cx, int cy, uint flags);

	[DllImport("user32.dll")] private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")] private static extern nint GetAncestor(nint w, uint what);

	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint w, out uint pid);

	[DllImport("user32.dll")] private static extern bool GetWindowRect(nint w, out Box r);

	[DllImport("user32.dll")] private static extern bool IsZoomed(nint w);

	[DllImport("user32.dll")] private static extern bool IsWindow(nint w);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint w, [Out] char[] name, int max);

	[DllImport("user32.dll")] private static extern nint SetWinEventHook(uint min, uint max, nint mod, EventProc cb, uint pid, uint thread, uint flags);

	[DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);

	[DllImport("gdi32.dll")] private static extern nint GetStockObject(int id);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);

	[DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint w, int attr, ref int value, int size);
}
