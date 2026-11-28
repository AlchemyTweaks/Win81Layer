using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Win81Layer;

internal static class DesktopHit
{
	private struct POINT
	{
		public int X;

		public int Y;
	}

	private const uint GA_ROOT = 2u;

	[DllImport("user32.dll")]
	private static extern nint WindowFromPoint(POINT p);

	[DllImport("user32.dll")]
	private static extern nint GetAncestor(nint h, uint flags);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetClassName(nint h, StringBuilder buf, int max);

	// MSAA, not the managed UIA client: UIA keeps a QueueProcessor thread and WinEvent hooks on explorer alive forever.
	[DllImport("oleacc.dll")]
	private static extern int AccessibleObjectFromPoint(POINT pt, [MarshalAs(UnmanagedType.Interface)] out Accessibility.IAccessible acc, out object child);

	private const int ROLE_SYSTEM_LISTITEM = 34;

	internal static bool IsDesktop(int sx, int sy)
	{
		nint h = WindowFromPoint(new POINT
		{
			X = sx,
			Y = sy
		});
		if (h == IntPtr.Zero)
		{
			return false;
		}
		nint root = GetAncestor(h, 2u);
		if (root == IntPtr.Zero)
		{
			return false;
		}
		StringBuilder sb = new StringBuilder(64);
		GetClassName(root, sb, sb.Capacity);
		string text = sb.ToString();
		return (text == "Progman" || text == "WorkerW") ? true : false;
	}

	// The exact (deepest) window under the point - the desktop SysListView32 when the point is over an icon. Used as the
	// target for a WM_CONTEXTMENU that asks Explorer to show that icon's menu directly.
	internal static nint LeafUnder(int sx, int sy)
	{
		return WindowFromPoint(new POINT
		{
			X = sx,
			Y = sy
		});
	}

	// The top-level desktop window (Progman or WorkerW) under the point, or zero if the point is not on the desktop.
	// Used to give the desktop the foreground before re-injecting a right-click, so Explorer's native icon menu stays up.
	internal static nint DesktopRootAt(int sx, int sy)
	{
		nint h = WindowFromPoint(new POINT
		{
			X = sx,
			Y = sy
		});
		if (h == IntPtr.Zero)
		{
			return IntPtr.Zero;
		}
		nint root = GetAncestor(h, 2u);
		if (root == IntPtr.Zero)
		{
			return IntPtr.Zero;
		}
		StringBuilder sb = new StringBuilder(64);
		GetClassName(root, sb, sb.Capacity);
		string c = sb.ToString();
		return (c == "Progman" || c == "WorkerW") ? root : IntPtr.Zero;
	}

	internal static bool IsEmptyBackground(int sx, int sy)
	{
		return IsEmptyBackground(sx, sy, out _, out _);
	}

	// Same classification, but also reports the MSAA role observed at the point and, for a desktop icon, its accessible
	// name (the icon label). Role legend for the diagnostic: -2 = not the desktop; -1 = AccessibleObjectFromPoint failed/
	// returned null; -4 = accRole was not an int; the shell-background list reports ROLE_SYSTEM_LIST (33) and a desktop icon
	// reports ROLE_SYSTEM_LISTITEM (34). "Empty" is still role != 34 - behaviour is unchanged by the extra out values. The
	// icon name lets the caller show the launcher's own file context menu for that item instead of Explorer's native menu.
	internal static bool IsEmptyBackground(int sx, int sy, out int role, out string? itemName)
	{
		role = -2;
		itemName = null;
		if (!IsDesktop(sx, sy))
		{
			return false;
		}
		try
		{
			if (AccessibleObjectFromPoint(new POINT
			{
				X = sx,
				Y = sy
			}, out var acc, out object child) != 0 || acc == null)
			{
				role = -1;
				return false;
			}
			try
			{
				role = ((acc.get_accRole(child) is int r) ? r : (-4));
				if (role == ROLE_SYSTEM_LISTITEM)
				{
					try { itemName = acc.get_accName(child); } catch { itemName = null; }
				}
				return role != ROLE_SYSTEM_LISTITEM;
			}
			finally
			{
				Marshal.ReleaseComObject(acc);
			}
		}
		catch
		{
			role = -3;
			return false;
		}
	}
}
