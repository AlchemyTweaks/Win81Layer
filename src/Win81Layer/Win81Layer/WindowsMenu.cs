#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Win81Layer;

// Windows' own menu for files, with everything other programs have added to it, for the launcher's windows of files. It is made
// in a process of its own, which ends when its work is done: what other programs put into that menu never comes into the
// launcher, cannot stop it and leaves nothing behind in it.
internal static class WindowsMenu
{
	internal const string Switch = "--windows-menu";

	// ----- the side of the launcher

	// ground: the menu of the free space in a folder. verb: no menu, only this ("properties").
	internal static void Show(IReadOnlyList<string> paths, bool ground, int x, int y, bool all, string? verb = null)
	{
		if (paths.Count == 0 || Environment.ProcessPath is not string exe)
		{
			return;
		}
		ShellLaunch.Run(delegate
		{
			try
			{
				ProcessStartInfo info = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardInput = true, StandardInputEncoding = new UTF8Encoding(false), CreateNoWindow = true };
				foreach (string a in new[] { Switch, x.ToString(), y.ToString(), ground ? "ground" : "items", all ? "all" : "usual", verb ?? "-", ShellTheme.IsLight ? "light" : "dark" })
				{
					info.ArgumentList.Add(a);
				}
				using Process? p = Process.Start(info);
				if (p != null)
				{
					ShellLaunch.AllowForeground();
					p.StandardInput.Write(string.Join('\n', paths));
					p.StandardInput.Close();
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Windows' menu: " + ex.Message);
			}
		});
	}

	// ----- the process of its own

	private static IContextMenu2? _two;

	private static IContextMenu3? _three;

	private static readonly WndProc Proc = OnMessage;   // (kept: Windows calls it)

	internal static int Run(string[] args)
	{
		if (args.Length < 7 || !int.TryParse(args[1], out int x) || !int.TryParse(args[2], out int y))
		{
			return 2;
		}
		bool ground = args[3] == "ground", all = args[4] == "all";
		string? verb = args[5] == "-" ? null : args[5];
		string[] paths;
		using (System.IO.StreamReader r = new System.IO.StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)))
		{
			paths = r.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
		}
		if (paths.Length == 0)
		{
			return 3;
		}
		OleInitialize(0);
		try { SetPreferredAppMode(args[6] == "light" ? 3 : 2); FlushMenuThemes(); } catch { }   // (the menu light or dark like the rest)
		nint own = Marshal.GetIUnknownForObject(new object());
		SHSetInstanceExplorer(own);   // what the shell starts for this menu holds on to this for as long as it works
		int before = Held(own);
		nint window = Window();
		IContextMenu? menu = ground ? OfGround(paths[0], window) : OfItems(paths);
		if (menu == null)
		{
			return 4;
		}
		_two = menu as IContextMenu2;
		_three = menu as IContextMenu3;
		nint popup = CreatePopupMenu();
		const uint First = 1u;
		menu.QueryContextMenu(popup, 0u, First, 0x7FFFu, all ? 0x100u : 0u);
		INVOKE i = new INVOKE { cbSize = Marshal.SizeOf<INVOKE>(), fMask = 0x4000u | 0x20000000u, hwnd = window, nShow = 1, X = x, Y = y };   // CMIC_MASK_UNICODE | CMIC_MASK_PTINVOKE
		nint a8 = 0, w16 = 0;
		if (verb != null)
		{
			(a8, w16) = (Marshal.StringToHGlobalAnsi(verb), Marshal.StringToHGlobalUni(verb));
			(i.lpVerb, i.lpVerbW) = (a8, w16);
		}
		else
		{
			if (args.Length > 7 && args[7] == "list")   // for the tests: what the menu holds
			{
				Console.OutputEncoding = new UTF8Encoding(false);
				for (int n = 0; n < GetMenuItemCount(popup); n++)
				{
					StringBuilder s = new StringBuilder(200);
					GetMenuString(popup, (uint)n, s, 200, 0x400u);
					Console.WriteLine(s.Length == 0 ? "-" : s.ToString());
				}
				return 0;
			}
			SetForegroundWindow(window);
			int chosen = TrackPopupMenuEx(popup, 0x100u | 0x2u, x, y, window, 0);   // TPM_RETURNCMD | TPM_RIGHTBUTTON
			PostMessage(window, 0u, 0, 0);
			if (chosen < (int)First)
			{
				OleUninitialize();
				return 0;
			}
			(i.lpVerb, i.lpVerbW) = ((nint)(chosen - (int)First), (nint)(chosen - (int)First));
			i.fMask |= (GetKeyState(0x10) < 0 ? 0x10000000u : 0u) | (GetKeyState(0x11) < 0 ? 0x40000000u : 0u);
		}
		int hr = menu.InvokeCommand(ref i);
		// It stays for as long as something of it is on the screen or at work: a copy, a window of properties.
		long rest = Environment.TickCount64;
		while (Environment.TickCount64 - rest < 1500L)
		{
			while (PeekMessage(out MSG m, 0, 0u, 0u, 1u))
			{
				TranslateMessage(ref m);
				DispatchMessage(ref m);
			}
			MsgWaitForMultipleObjectsEx(0u, 0, 200u, 0x4FFu, 0x4u);
			if (Held(own) > before || Seen())
			{
				rest = Environment.TickCount64;
			}
		}
		if (a8 != 0)
		{
			Marshal.FreeHGlobal(a8);
			Marshal.FreeHGlobal(w16);
		}
		OleFlushClipboard();   // what was copied stays there after the end
		OleUninitialize();
		return hr < 0 ? 5 : 0;
	}

	private static int Held(nint unknown)
	{
		Marshal.AddRef(unknown);
		return Marshal.Release(unknown);
	}

	private static bool Seen()
	{
		uint me = (uint)Environment.ProcessId;
		bool seen = false;
		EnumWindows((h, _) =>
		{
			GetWindowThreadProcessId(h, out uint of);
			seen = of == me && IsWindowVisible(h);
			return !seen;
		}, 0);
		return seen;
	}

	private static IContextMenu? OfItems(string[] paths)
	{
		nint[] ids = new nint[paths.Length];
		int n = 0;
		foreach (string p in paths)
		{
			if (SHParseDisplayName(p, 0, out nint id, 0u, out _) >= 0 && id != 0)
			{
				ids[n++] = id;
			}
		}
		if (n == 0 || SHCreateShellItemArrayFromIDLists((uint)n, ids, out IShellItemArray array) < 0)
		{
			return null;
		}
		Guid how = new Guid("3981e225-f559-11d3-8e3a-00c04f6837d5"), what = typeof(IContextMenu).GUID;   // BHID_SFUIObject
		return array.BindToHandler(0, ref how, ref what, out nint menu) < 0 ? null : (IContextMenu)Marshal.GetObjectForIUnknown(menu);
	}

	private static IContextMenu? OfGround(string folder, nint window)
	{
		if (SHParseDisplayName(folder, 0, out nint id, 0u, out _) < 0)
		{
			return null;
		}
		Guid f = typeof(IShellFolder).GUID, what = typeof(IContextMenu).GUID;
		return SHBindToObject(0, id, 0, ref f, out IShellFolder shell) < 0 || shell.CreateViewObject(window, ref what, out nint menu) < 0 ? null : (IContextMenu)Marshal.GetObjectForIUnknown(menu);
	}

	private static nint OnMessage(nint h, uint m, nint w, nint l)
	{
		try
		{
			if (m is 0x117 or 0x2B or 0x2C or 0x120)   // WM_INITMENUPOPUP, WM_DRAWITEM, WM_MEASUREITEM, WM_MENUCHAR: the parts of the menu that others draw and fill
			{
				if (_three != null && _three.HandleMenuMsg2(m, w, l, out nint answer) >= 0)
				{
					return answer;
				}
				if (_two != null && m != 0x120 && _two.HandleMenuMsg(m, w, l) >= 0)
				{
					return m == 0x117 ? 0 : 1;
				}
			}
		}
		catch (Exception ex) when (ex is COMException or InvalidCastException)
		{
		}
		return DefWindowProc(h, m, w, l);
	}

	private static nint Window()
	{
		WNDCLASS c = new WNDCLASS { lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Proc), lpszClassName = "Win81Layer.WindowsMenu" };
		RegisterClass(ref c);
		return CreateWindowEx(0x80u, c.lpszClassName, "", 0x80000000u, 0, 0, 0, 0, 0, 0, 0, 0);
	}

	// ----- Windows

	private delegate nint WndProc(nint h, uint m, nint w, nint l);

	private delegate bool EnumProc(nint h, nint l);

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct WNDCLASS
	{
		public uint style;
		public nint lpfnWndProc;
		public int cbClsExtra, cbWndExtra;
		public nint hInstance, hIcon, hCursor, hbrBackground;
		public string? lpszMenuName;
		public string lpszClassName;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct MSG
	{
		public nint hwnd;
		public uint message;
		public nint wParam, lParam;
		public uint time;
		public int x, y;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct INVOKE
	{
		public int cbSize;
		public uint fMask;
		public nint hwnd, lpVerb, lpParameters, lpDirectory;
		public int nShow;
		public uint dwHotKey;
		public nint hIcon, lpTitle, lpVerbW, lpParametersW, lpDirectoryW, lpTitleW;
		public int X, Y;
	}

	[ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IContextMenu
	{
		[PreserveSig] int QueryContextMenu(nint menu, uint at, uint first, uint last, uint flags);
		[PreserveSig] int InvokeCommand(ref INVOKE i);
		[PreserveSig] int GetCommandString(nint id, uint type, nint reserved, nint name, uint max);
	}

	[ComImport, Guid("000214f4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IContextMenu2
	{
		[PreserveSig] int QueryContextMenu(nint menu, uint at, uint first, uint last, uint flags);
		[PreserveSig] int InvokeCommand(ref INVOKE i);
		[PreserveSig] int GetCommandString(nint id, uint type, nint reserved, nint name, uint max);
		[PreserveSig] int HandleMenuMsg(uint m, nint w, nint l);
	}

	[ComImport, Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IContextMenu3
	{
		[PreserveSig] int QueryContextMenu(nint menu, uint at, uint first, uint last, uint flags);
		[PreserveSig] int InvokeCommand(ref INVOKE i);
		[PreserveSig] int GetCommandString(nint id, uint type, nint reserved, nint name, uint max);
		[PreserveSig] int HandleMenuMsg(uint m, nint w, nint l);
		[PreserveSig] int HandleMenuMsg2(uint m, nint w, nint l, out nint answer);
	}

	[ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellItemArray
	{
		[PreserveSig] int BindToHandler(nint context, ref Guid how, ref Guid what, out nint made);
	}

	[ComImport, Guid("000214e6-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellFolder
	{
		void ParseDisplayName();
		void EnumObjects();
		void BindToObject();
		void BindToStorage();
		void CompareIDs();
		[PreserveSig] int CreateViewObject(nint window, ref Guid what, out nint made);
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHParseDisplayName(string name, nint context, out nint id, uint ask, out uint told);
	[DllImport("shell32.dll")] private static extern int SHCreateShellItemArrayFromIDLists(uint count, [In] nint[] ids, out IShellItemArray array);
	[DllImport("shell32.dll")] private static extern int SHBindToObject(nint parent, nint id, nint context, ref Guid what, out IShellFolder made);
	[DllImport("shell32.dll")] private static extern void SHSetInstanceExplorer(nint unknown);
	[DllImport("ole32.dll")] private static extern int OleInitialize(nint reserved);
	[DllImport("ole32.dll")] private static extern void OleUninitialize();
	[DllImport("ole32.dll")] private static extern int OleFlushClipboard();
	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClass(ref WNDCLASS c);
	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(uint more, string of, string name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint module, nint data);
	[DllImport("user32.dll")] private static extern nint DefWindowProc(nint h, uint m, nint w, nint l);
	[DllImport("user32.dll")] private static extern nint CreatePopupMenu();
	[DllImport("user32.dll")] private static extern int GetMenuItemCount(nint menu);
	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetMenuString(nint menu, uint item, StringBuilder text, int max, uint flags);
	[DllImport("user32.dll")] private static extern int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint more);
	[DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint h);
	[DllImport("user32.dll")] private static extern bool PostMessage(nint h, uint m, nint w, nint l);
	[DllImport("user32.dll")] private static extern short GetKeyState(int key);
	[DllImport("user32.dll")] private static extern bool PeekMessage(out MSG m, nint h, uint from, uint to, uint how);
	[DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG m);
	[DllImport("user32.dll")] private static extern nint DispatchMessage(ref MSG m);
	[DllImport("user32.dll")] private static extern uint MsgWaitForMultipleObjectsEx(uint count, nint handles, uint ms, uint wake, uint flags);
	[DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc each, nint l);
	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint h, out uint process);
	[DllImport("user32.dll")] private static extern bool IsWindowVisible(nint h);
	[DllImport("uxtheme.dll", EntryPoint = "#135")] private static extern int SetPreferredAppMode(int mode);
	[DllImport("uxtheme.dll", EntryPoint = "#136")] private static extern void FlushMenuThemes();
}
