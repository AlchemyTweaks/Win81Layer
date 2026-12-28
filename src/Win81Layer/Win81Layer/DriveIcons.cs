#nullable enable

using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Win81Layer;

// The icons of the drives in This PC, from the chosen icon set. Windows takes a drive's icon from one place for the whole
// PC, by its letter; writing there needs an administrator. A drive that has an icon there from someone else (Google Drive
// writes its own) keeps it, so nothing has to be remembered: only what is ours is ever changed or taken away.
internal static class DriveIcons
{
	private static string Root => Mods.TestFolder == null ? "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Explorer\\DriveIcons" : TestRoot ?? throw new InvalidOperationException("no key for the test");

	private static RegistryKey Hive => Mods.TestFolder == null ? Registry.LocalMachine : Registry.CurrentUser;

	// QA: a key of the test's own in the user's hive.
	internal static string? TestRoot;

	private static string? FileFor(DriveInfo d, string? system)
	{
		try
		{
			return string.Equals(d.Name, system, StringComparison.OrdinalIgnoreCase) ? "drive-system" : d.DriveType switch
			{
				DriveType.Fixed => "drive",
				DriveType.Removable => "drive-usb",
				DriveType.CDRom => "drive-optical",
				DriveType.Network => "drive-network",
				_ => null
			};
		}
		catch
		{
			return null;
		}
	}

	// The drives as the set has them; null: every drive its own icon again. True when something changed.
	internal static bool Show(string? set)
	{
		bool changed = false;
		try
		{
			string? system = Path.GetPathRoot(Environment.SystemDirectory);
			(string Letter, string? Icon)[] want = set == null ? Array.Empty<(string, string?)>() : DriveInfo.GetDrives().Where(d => d.Name.Length >= 2 && d.Name[1] == ':')
				.Select(d => (d.Name.Substring(0, 1), FileFor(d, system) is string role && IconSets.IcoFor(set, role) is string made ? SystemIcons81.Shared(made) : null)).ToArray();
			foreach ((string letter, string? icon) in want.Where(w => w.Icon != null))
			{
				string? now = Read(letter);
				if ((now == null || SystemIcons81.IsOurs(now)) && !string.Equals(now, icon, StringComparison.OrdinalIgnoreCase))
				{
					using RegistryKey k = Hive.CreateSubKey(Root + "\\" + letter + "\\DefaultIcon");
					k.SetValue("", icon!, RegistryValueKind.String);
					changed = true;
				}
			}
			using (RegistryKey? root = Hive.OpenSubKey(Root))
			{
				foreach (string letter in (root?.GetSubKeyNames() ?? Array.Empty<string>()).Where(l => SystemIcons81.IsOurs(Read(l)) && !want.Any(w => w.Icon != null && w.Letter.Equals(l, StringComparison.OrdinalIgnoreCase))))
				{
					Remove(letter);
					changed = true;
				}
			}
			SystemIcons81.ClearShared("drive*.ico", want.Select(w => w.Icon).ToArray());
		}
		catch (Exception ex)
		{
			Logger.Log("[sysicons] drives: " + ex.Message);
		}
		return changed;
	}

	private static string? Read(string letter)
	{
		using RegistryKey? k = Hive.OpenSubKey(Root + "\\" + letter + "\\DefaultIcon");
		return k?.GetValue("") as string;
	}

	private static void Remove(string letter)
	{
		string drive = Root + "\\" + letter;
		Hive.DeleteSubKey(drive + "\\DefaultIcon", throwOnMissingSubKey: false);
		using (RegistryKey? k = Hive.OpenSubKey(drive))
		{
			if (k is not { ValueCount: 0, SubKeyCount: 0 })
			{
				return;   // a name of the drive, say, that is not ours
			}
		}
		Hive.DeleteSubKey(drive, throwOnMissingSubKey: false);
	}
}
