#nullable enable

using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Win81Layer;

// An event by which one of our processes asks another for something. Where Windows asks before changes, the supervisor has
// administrator rights and the launcher and the rescue page have not: what such a process makes can only be set by others like
// it, unless it says otherwise. Here the person who sits at this session may set it; nobody from outside reaches the name.
internal static class NamedEvent
{
	internal static EventWaitHandle ForEverybodyHere(string name)
	{
		nint rights = 0;
		try
		{
			if (ConvertStringSecurityDescriptorToSecurityDescriptorW("D:(A;;GA;;;SY)(A;;GA;;;BA)(A;;GA;;;OW)(A;;0x100002;;;IU)", 1, out rights, 0))
			{
				Attributes a = new Attributes { Size = Marshal.SizeOf<Attributes>(), Rights = rights };
				nint h = CreateEventW(ref a, 0, 0, name);
				if (h != 0)
				{
					EventWaitHandle e = new EventWaitHandle(false, EventResetMode.AutoReset);
					e.SafeWaitHandle.Dispose();
					e.SafeWaitHandle = new SafeWaitHandle(h, ownsHandle: true);
					return e;
				}
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Event " + name + ": " + ex.Message);
		}
		finally
		{
			if (rights != 0)
			{
				Marshal.FreeHGlobal(rights);
			}
		}
		return new EventWaitHandle(false, EventResetMode.AutoReset, name);
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Attributes
	{
		internal int Size;

		internal nint Rights;

		internal int Inherit;
	}

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string text, int revision, out nint descriptor, nint size);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] private static extern nint CreateEventW(ref Attributes rights, int byHand, int set, string name);
}
