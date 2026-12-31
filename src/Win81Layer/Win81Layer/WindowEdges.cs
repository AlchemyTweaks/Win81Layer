#nullable enable

using System;
using System.Runtime.InteropServices;

namespace Win81Layer;

// Where a window without Windows' own frame can be taken to change its size. WindowChrome gives such a window a thin edge
// all around, and a corner only where two edges cross: a few pixels that the round corner then cuts away. Here a corner
// reaches along both of its edges, and at the foot of the window a little into it, as with any other window.
internal static class WindowEdges
{
	private const double Edge = 6.0, Reach = 20.0, Foot = 12.0;

	// x, y inside a window of that size, all in the same unit. 0: not at the edge.
	internal static int At(double x, double y, double width, double height, double scale)
	{
		double edge = Edge * scale, reach = Reach * scale, foot = Foot * scale;
		if (x < 0.0 || y < 0.0 || x >= width || y >= height)
		{
			return 0;
		}
		double right = width - 1.0 - x, bottom = height - 1.0 - y;
		bool l = x < edge, r = right < edge, t = y < edge, b = bottom < edge;
		if (bottom < foot && (x < foot || right < foot))
		{
			return x < foot ? 16 : 17;   // HTBOTTOMLEFT, HTBOTTOMRIGHT
		}
		if (!l && !r && !t && !b)
		{
			return 0;
		}
		bool nearL = x < reach, nearR = right < reach, nearT = y < reach, nearB = bottom < reach;
		return nearT && nearL ? 13 : nearT && nearR ? 14 : nearB && nearL ? 16 : nearB && nearR ? 17
			: l ? 10 : r ? 11 : t ? 12 : 15;
	}

	// Added once the window has its handle, after WindowChrome's own hook: the hook that came last is asked first.
	internal static nint Hook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
	{
		if (msg != 0x0084 || IsZoomed(hwnd) || !GetWindowRect(hwnd, out Box w))
		{
			return IntPtr.Zero;
		}
		int at = At((short)(lParam & 0xFFFF) - w.Left, (short)((lParam >> 16) & 0xFFFF) - w.Top, w.Right - w.Left, w.Bottom - w.Top, Math.Max(1.0, GetDpiForWindow(hwnd) / 96.0));
		handled = at != 0;
		return at;
	}

	private struct Box { public int Left, Top, Right, Bottom; }

	[DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
	[DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Box at);
	[DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
}
