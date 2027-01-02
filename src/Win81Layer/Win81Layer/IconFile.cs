#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// Where an item's icon is: the file and its number in it, asked of the item itself (IExtractIcon).
//
// Why not simply ask the shell for the picture (IShellItemImageFactory): it puts every icon it is asked for, whatever the size,
// in the process's own copy of the system image list, 256 x 256 dots each, and nothing takes them out again. Measured: 48 links
// left 12 MB behind for as long as the process runs; read from their files they left 2.
internal static unsafe class IconFile
{
	// Null when the item has no icon file (packaged apps, folders with a handler of their own): then only the shell knows.
	internal static (string File, int Index)? Of(string path)
	{
		object? extract = null;
		AppInventory.IShellItem? item = null;
		try
		{
			Guid iid = typeof(AppInventory.IShellItem).GUID;
			if (SHCreateItemFromParsingName(path, 0, ref iid, out item) != 0 || item == null)
			{
				return null;
			}
			Guid ui = new Guid("3981e225-f559-11d3-8e3a-00c04f6837d5");   // BHID_SFUIObject
			Guid want = typeof(IExtractIconW).GUID;
			item.BindToHandler(0, ref ui, ref want, out extract);
			char[] at = new char[1040];
			if (extract is not IExtractIconW x || x.GetIconLocation(0u, at, (uint)at.Length, out int index, out uint flags) != 0)
			{
				return null;
			}
			int end = Array.IndexOf(at, '\0');
			string file = Environment.ExpandEnvironmentVariables(new string(at, 0, end < 0 ? at.Length : end)).Trim('"');
			if ((flags & NotAFile) != 0)
			{
				// "Not a file and a number", yet a program's own path: its first icon, and the number is only a mark for the shell's list.
				if ((flags & PerItem) == 0 || !file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
				{
					return null;
				}
				index = 0;
			}
			return file.Length > 3 && System.IO.File.Exists(file) ? (file, index) : null;
		}
		catch
		{
			return null;
		}
		finally
		{
			if (extract != null && Marshal.IsComObject(extract))
			{
				Marshal.ReleaseComObject(extract);
			}
			if (item != null)
			{
				Marshal.ReleaseComObject(item);
			}
		}
	}

	// The icon drawn by whoever knows it, for an item without an icon file (a packaged app): the same answer the shell gets, but
	// it does not go through the shell's list. Null when there is none.
	internal static BitmapSource? Drawn(string path, int px)
	{
		object? extract = null;
		AppInventory.IShellItem? item = null;
		nint large = 0, small = 0;
		try
		{
			Guid iid = typeof(AppInventory.IShellItem).GUID;
			if (SHCreateItemFromParsingName(path, 0, ref iid, out item) != 0 || item == null)
			{
				return null;
			}
			Guid ui = new Guid("3981e225-f559-11d3-8e3a-00c04f6837d5"), want = typeof(IExtractIconW).GUID;
			item.BindToHandler(0, ref ui, ref want, out extract);
			char[] at = new char[1040];
			if (extract is not IExtractIconW x || x.GetIconLocation(0u, at, (uint)at.Length, out int index, out uint flags) != 0 || (flags & NotAFile) == 0)
			{
				return null;
			}
			int end = Array.IndexOf(at, '\0');
			if (x.Extract(new string(at, 0, end < 0 ? at.Length : end), (uint)index, out large, out small, (uint)(px | 16 << 16)) != 0 || large == 0)
			{
				return null;
			}
			BitmapSource s = Imaging.CreateBitmapSourceFromHIcon(large, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
			s.Freeze();
			return s;
		}
		catch
		{
			return null;
		}
		finally
		{
			if (large != 0)
			{
				DestroyIcon(large);
			}
			if (small != 0 && small != large)
			{
				DestroyIcon(small);
			}
			if (extract != null && Marshal.IsComObject(extract))
			{
				Marshal.ReleaseComObject(extract);
			}
			if (item != null)
			{
				Marshal.ReleaseComObject(item);
			}
		}
	}

	// The sizes an icon in a program file is drawn in (256 is written as 0 there). Empty: no such icon.
	internal static List<int> Sizes(string file, int index)
	{
		List<int> sizes = new List<int>();
		nint h = LoadLibraryExW(file, 0, 0x2u | 0x20u);   // as data only: nothing in it runs
		if (h == 0)
		{
			return sizes;
		}
		try
		{
			nint found = 0;
			if (index < 0)
			{
				found = FindResourceW(h, -(nint)index, GroupIcon);
			}
			else
			{
				int n = 0;
				EnumResourceNamesW(h, GroupIcon, (_, _, name, _) =>
				{
					if (n++ < index)
					{
						return true;
					}
					found = FindResourceW(h, name, GroupIcon);   // (a name in letters is valid only here)
					return false;
				}, 0);
			}
			byte* p = found == 0 ? null : (byte*)LockResource(LoadResource(h, found));
			uint size = found == 0 ? 0u : SizeofResource(h, found);
			if (p != null && size >= 6u)
			{
				int count = *(ushort*)(p + 4);
				for (int i = 0; i < count && 6 + (i + 1) * 14 <= size; i++)
				{
					int w = p[6 + i * 14];
					sizes.Add(w == 0 ? 256 : w);
				}
			}
		}
		finally
		{
			FreeLibrary(h);
		}
		return sizes;
	}

	private const uint NotAFile = 0x8u, PerItem = 0x2u;   // GIL_NOTFILENAME, GIL_PERINSTANCE

	private const nint GroupIcon = 14;

	private delegate bool EachName(nint module, nint type, nint name, nint param);

	[ComImport]
	[Guid("000214fa-0000-0000-c000-000000000046")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IExtractIconW
	{
		[PreserveSig]
		int GetIconLocation(uint flags, [Out][MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] char[] file, uint length, out int index, out uint about);

		[PreserveSig]
		int Extract([MarshalAs(UnmanagedType.LPWStr)] string file, uint index, out nint large, out nint small, uint sizes);
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHCreateItemFromParsingName(string path, nint bind, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out AppInventory.IShellItem? item);

	[DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint LoadLibraryExW(string file, nint zero, uint flags);

	[DllImport("kernel32.dll")] private static extern bool FreeLibrary(nint module);

	[DllImport("kernel32.dll")] private static extern nint FindResourceW(nint module, nint name, nint type);

	[DllImport("kernel32.dll")] private static extern bool EnumResourceNamesW(nint module, nint type, EachName each, nint param);

	[DllImport("kernel32.dll")] private static extern nint LoadResource(nint module, nint found);

	[DllImport("kernel32.dll")] private static extern nint LockResource(nint loaded);

	[DllImport("kernel32.dll")] private static extern uint SizeofResource(nint module, nint found);
}
