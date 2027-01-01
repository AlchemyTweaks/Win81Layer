#nullable enable

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Win81Layer;

// Shortcut files through the shell's own link object: any alphabet in the path, no script host started.
internal static class ShellLinkFile
{
	// key: as Windows keeps it, the letter and above it 1 Shift, 2 Ctrl, 4 Alt.
	internal static void Create(string lnk, string target, string arguments = "", string about = "", short key = 0)
	{
		IShellLinkW link = (IShellLinkW)new ShellLinkObject();
		try
		{
			link.SetPath(target);
			string? folder = Directory.Exists(target) ? target : Path.GetDirectoryName(target);
			if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
			{
				link.SetWorkingDirectory(folder);
			}
			if (arguments.Length > 0)
			{
				link.SetArguments(arguments);
			}
			if (about.Length > 0)
			{
				link.SetDescription(about);
			}
			if (key != 0)
			{
				link.SetHotkey(key);
			}
			((IPersistFile)link).Save(lnk, true);
		}
		finally
		{
			Marshal.FinalReleaseComObject(link);
		}
	}

	// The file or folder a shortcut points to; empty for a Store app, a web link or a broken file.
	internal static string Target(string lnk) => Command(lnk, 0).Target;

	// The same, and what it is told to do. Windows allows 32767 letters there, and a shortcut with something to hide uses them.
	internal static (string Target, string Arguments) Command(string lnk, int most = 32768)
	{
		if (!lnk.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
		{
			return (string.Empty, string.Empty);
		}
		IShellLinkW? link = null;
		try
		{
			link = (IShellLinkW)new ShellLinkObject();
			((IPersistFile)link).Load(lnk, 0);
			StringBuilder path = new StringBuilder(1024), arguments = new StringBuilder(most);
			if (link.GetPath(path, path.Capacity, IntPtr.Zero, 0u) != 0)
			{
				return (string.Empty, string.Empty);
			}
			if (most > 0)
			{
				link.GetArguments(arguments, arguments.Capacity);
			}
			return (path.ToString(), arguments.ToString().Trim());
		}
		catch
		{
			return (string.Empty, string.Empty);
		}
		finally
		{
			if (link != null)
			{
				Marshal.FinalReleaseComObject(link);
			}
		}
	}

	[ComImport, Guid("00021401-0000-0000-C000-000000000046")]
	private class ShellLinkObject
	{
	}

	// Vtable order as in shobjidl_core.h.
	[ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellLinkW
	{
		[PreserveSig]
		int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int length, IntPtr findData, uint flags);

		void GetIDList(out IntPtr pidl);

		void SetIDList(IntPtr pidl);

		void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int length);

		void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);

		void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder folder, int length);

		void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);

		void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int length);

		void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);

		void GetHotkey(out short key);

		void SetHotkey(short key);

		void GetShowCmd(out int show);

		void SetShowCmd(int show);

		void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int length, out int index);

		void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file, int index);

		void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string file, uint reserved);

		void Resolve(IntPtr window, uint flags);

		void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
	}
}
