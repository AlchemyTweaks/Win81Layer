#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Win81Layer;

// The people signed in to this PC.
internal static class UserSessions
{
	internal sealed record Session(uint Id, string User, int State)
	{
		internal string StateName => State switch { 0 => "Active", 1 => "Connected", 4 => "Disconnected", _ => "Waiting" };
	}

	internal static uint Mine => ProcessIdToSessionId((uint)Environment.ProcessId, out uint s) ? s : 0u;

	internal static List<Session> Read()
	{
		List<Session> all = new List<Session>();
		if (!WTSEnumerateSessions(0, 0, 1, out nint list, out int count))
		{
			return all;
		}
		for (int i = 0; i < count; i++)
		{
			nint e = list + i * 24;
			uint id = (uint)Marshal.ReadInt32(e);
			int state = Marshal.ReadInt32(e + 16);
			if (WTSQuerySessionInformation(0, id, 5, out nint name, out _))
			{
				string user = Marshal.PtrToStringUni(name) ?? "";
				WTSFreeMemory(name);
				if (user.Length > 0)
				{
					all.Add(new Session(id, user, state));
				}
			}
		}
		WTSFreeMemory(list);
		return all;
	}

	internal static void Lock()
	{
		if (!SettingsStore.ReadOnlyDiagnostics)
		{
			LockWorkStation();
		}
	}

	// False: Windows did not allow it (another user, without administrator rights).
	internal static bool Leave(uint session, bool signOut)
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			return false;
		}
		return signOut ? WTSLogoffSession(0, session, false) : WTSDisconnectSession(0, session, false);
	}

	[DllImport("kernel32.dll")] private static extern bool ProcessIdToSessionId(uint pid, out uint session);
	[DllImport("wtsapi32.dll", EntryPoint = "WTSEnumerateSessionsW")] private static extern bool WTSEnumerateSessions(nint server, int reserved, int version, out nint list, out int count);
	[DllImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW")] private static extern bool WTSQuerySessionInformation(nint server, uint session, int what, out nint text, out int bytes);
	[DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(nint p);
	[DllImport("wtsapi32.dll")] private static extern bool WTSLogoffSession(nint server, uint session, bool wait);
	[DllImport("wtsapi32.dll")] private static extern bool WTSDisconnectSession(nint server, uint session, bool wait);
	[DllImport("user32.dll")] private static extern bool LockWorkStation();
}
