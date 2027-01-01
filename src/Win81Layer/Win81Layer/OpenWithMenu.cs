#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Controls;

namespace Win81Layer;

// "Open with": the programs Windows itself recommends for this kind of file, most suitable first, then "Another app...".
// Asked for on a background thread when the menu opens and kept per file type, so the menu never waits for it.
internal static class OpenWithMenu
{
	internal sealed record Choice(string Name, System.Windows.Media.ImageSource? Icon);

	private const int MaxChoices = 5;

	private static readonly Dictionary<string, List<Choice>> Cache = new Dictionary<string, List<Choice>>(StringComparer.OrdinalIgnoreCase);

	private static readonly object Gate = new object();

	// Fills the submenu for the file the menu opened on. The last row ("Another app...") stays where it is.
	internal static void Fill(MenuItem sub, string path)
	{
		while (sub.Items.Count > 1)
		{
			sub.Items.RemoveAt(0);
		}
		string ext = System.IO.Path.GetExtension(path);
		if (ext.Length == 0)
		{
			return;
		}
		lock (Gate)
		{
			if (Cache.TryGetValue(ext, out List<Choice>? known))
			{
				Insert(sub, path, known);
				return;
			}
		}
		sub.Tag = path;
		Thread thread = new Thread((ThreadStart)delegate
		{
			List<Choice> found = Recommended(ext);
			lock (Gate)
			{
				Cache[ext] = found;
			}
			sub.Dispatcher.BeginInvoke((Action)delegate
			{
				if (sub.Tag as string == path && sub.Items.Count == 1)
				{
					Insert(sub, path, found);
				}
			});
		}) { IsBackground = true, Name = "Open with" };
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
	}

	private static void Insert(MenuItem sub, string path, List<Choice> choices)
	{
		int at = 0;
		foreach (Choice choice in choices)
		{
			MenuItem row = TaskbarContextMenu.Leaf(choice.Name, 0xE8A7, delegate { Open(choice, path); });
			if (choice.Icon is { } icon)
			{
				row.Icon = new Image { Source = icon, Width = 16.0, Height = 16.0 };
			}
			sub.Items.Insert(at++, row);
		}
	}

	internal static List<Choice> Recommended(string ext)
	{
		List<Choice> list = new List<Choice>();
		try
		{
			Each(ext, delegate(IAssocHandler handler)
			{
				handler.GetUIName(out string name);
				handler.GetName(out string exe);
				if (!string.IsNullOrWhiteSpace(name) && !list.Exists(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
				{
					list.Add(new Choice(name, IconOf(exe)));
				}
				return list.Count >= MaxChoices;
			});
		}
		catch (Exception ex)
		{
			Logger.Log("Open with: " + ext + ": " + ex.Message);
		}
		return list;
	}

	private static System.Windows.Media.ImageSource? IconOf(string? exe)
	{
		try
		{
			System.Windows.Media.ImageSource? icon = System.IO.File.Exists(exe) ? AppInventory.LoadIcon(exe) : null;
			if (icon is { IsFrozen: false, CanFreeze: true })
			{
				icon.Freeze();
			}
			return icon is { IsFrozen: true } ? icon : null;   // made on this thread, shown on the UI thread
		}
		catch
		{
			return null;
		}
	}

	private static void Open(Choice choice, string path)
	{
		ShellLaunch.Run(delegate
		{
			bool done = Invoke(path, (name, _) => string.Equals(name, choice.Name, StringComparison.OrdinalIgnoreCase));
			if (!done)
			{
				FileShell.OpenWith(path);   // Windows' own chooser
			}
		});
	}

	// The first program of this PC for such a file that is not the launcher. False: there is none. Any thread.
	internal static bool OpenWithAnother(string path) => Invoke(path, (name, exe) => !string.Equals(name, Brand.Name, StringComparison.OrdinalIgnoreCase) && !string.Equals(exe, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase));

	private static bool Invoke(string path, Func<string, string, bool> fits)
	{
		bool done = false;
		try
		{
			Guid itemId = typeof(IShellItemForData).GUID;
			SHCreateItemFromParsingName(path, IntPtr.Zero, ref itemId, out IShellItemForData item);
			Guid handlerId = new Guid("B8C0BD9F-ED24-455C-83E6-D5390C4FE8C4");   // BHID_DataObject
			Guid dataId = new Guid("0000010E-0000-0000-C000-000000000046");      // IDataObject
			item.BindToHandler(IntPtr.Zero, ref handlerId, ref dataId, out IntPtr data);
			try
			{
				Each(System.IO.Path.GetExtension(path), delegate(IAssocHandler handler)
				{
					handler.GetUIName(out string name);
					handler.GetName(out string exe);
					if (!fits(name, exe))
					{
						return false;
					}
					done = handler.Invoke(data) >= 0;
					return true;
				});
			}
			finally
			{
				Marshal.Release(data);
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Open with another program: " + ex.Message);
		}
		return done;
	}

	private static void Each(string ext, Func<IAssocHandler, bool> stop)
	{
		if (SHAssocEnumHandlers(ext, 1 /* recommended */, out IEnumAssocHandlers handlers) < 0)
		{
			return;
		}
		IAssocHandler[] one = new IAssocHandler[1];
		while (handlers.Next(1, one, out uint got) == 0 && got == 1)
		{
			if (stop(one[0]))
			{
				return;
			}
		}
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern int SHAssocEnumHandlers(string ext, int filter, out IEnumAssocHandlers handlers);

	[DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
	private static extern void SHCreateItemFromParsingName(string path, IntPtr bind, ref Guid id, out IShellItemForData item);

	[ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellItemForData
	{
		void BindToHandler(IntPtr bind, ref Guid handler, ref Guid id, out IntPtr result);
	}

	[ComImport, Guid("973810AE-9599-4B88-9E4D-6EE98C9552DA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IEnumAssocHandlers
	{
		[PreserveSig]
		int Next(uint count, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IAssocHandler[] items, out uint fetched);
	}

	[ComImport, Guid("F04061AC-1659-4A3F-A954-775AA57FC083"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	internal interface IAssocHandler
	{
		void GetName([MarshalAs(UnmanagedType.LPWStr)] out string name);

		void GetUIName([MarshalAs(UnmanagedType.LPWStr)] out string name);

		void GetIconLocation([MarshalAs(UnmanagedType.LPWStr)] out string path, out int index);

		[PreserveSig]
		int IsRecommended();

		void MakeDefault([MarshalAs(UnmanagedType.LPWStr)] string description);

		[PreserveSig]
		int Invoke(IntPtr dataObject);
	}
}
