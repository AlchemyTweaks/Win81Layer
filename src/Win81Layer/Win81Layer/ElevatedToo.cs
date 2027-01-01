#nullable enable

using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Win81Layer;

// Programs that run as administrator ask for folders and files as well. With UAC on, Windows does not look for who answers them in
// the registry of the user but only in that of the PC, and without an answer there they get an error instead of a folder. So the two
// commands (FilesOnly, OwnOutside) are named there too, by the parts of the launcher that have the rights for it: the setup and the
// supervisor. Such a program is then answered by a helper with the same rights, which opens Windows' own (FilesOnly.Stand).
// With UAC off there is one kind of program only, and nothing is written.
internal static class ElevatedToo
{
	private const string At = "SOFTWARE\\Classes\\CLSID\\";

	private static readonly (Guid Id, string Name)[] Commands = { (FilesOnly.Command, Brand.Name + ", open a folder"), (OwnOutside.Command, Brand.Name + ", open a file") };

	private static bool _ready;

	private static string Place(Guid id) => At + id.ToString("B").ToUpperInvariant();

	// Whether the names of the user may stand now. Asked now and then; cheap once it is so.
	internal static bool Ready
	{
		get
		{
			if (!_ready)
			{
				_ready = Kind() != 3 || Array.TrueForAll(Commands, c => Server(c.Id) is string exe && File.Exists(exe));
			}
			return _ready;
		}
	}

	private static string? Server(Guid id)
	{
		using RegistryKey? k = Registry.LocalMachine.OpenSubKey(Place(id) + "\\LocalServer32");
		return (k?.GetValue("") as string)?.Trim('"');
	}

	// By a part of the launcher that has the rights. Without them, or with UAC off: nothing.
	internal static void Write(string exe)
	{
		if (Kind() != 2)
		{
			return;
		}
		foreach ((Guid id, string name) in Commands)
		{
			if (!string.Equals(Server(id), exe, StringComparison.OrdinalIgnoreCase))
			{
				using RegistryKey own = Registry.LocalMachine.CreateSubKey(Place(id)), server = own.CreateSubKey("LocalServer32");
				own.SetValue("", name);
				server.SetValue("", "\"" + exe + "\"");
			}
		}
	}

	// "Put everything back". What it did, in words; without the rights the names stay, and mean nothing without those of the user.
	internal static string Remove()
	{
		if (Array.TrueForAll(Commands, c => Server(c.Id) == null))
		{
			return "never changed";
		}
		try
		{
			foreach ((Guid id, _) in Commands)
			{
				Registry.LocalMachine.DeleteSubKeyTree(Place(id), throwOnMissingSubKey: false);
			}
			return "gone";
		}
		catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
		{
			return "two names stay, they do nothing by themselves (administrator rights are needed)";
		}
	}

	// 1: UAC is off or the user is no administrator, 2: with the rights, 3: an administrator's program without them.
	private static int Kind()
	{
		if (!OpenProcessToken(-1, 8u, out nint token))
		{
			return 1;
		}
		try
		{
			return GetTokenInformation(token, 18, out int kind, 4, out _) ? kind : 1;   // TokenElevationType
		}
		finally
		{
			CloseHandle(token);
		}
	}

	[DllImport("advapi32.dll")] private static extern bool OpenProcessToken(nint process, uint access, out nint token);

	[DllImport("advapi32.dll")] private static extern bool GetTokenInformation(nint token, int what, out int value, int size, out int got);

	[DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);
}
