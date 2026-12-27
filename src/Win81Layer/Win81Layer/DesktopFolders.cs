#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Win81Layer;

// The folders on the user's desktop. Where a folder shows a preview of its contents Windows draws it from pictures of its
// own, whatever the folder icon is; only a folder with an icon of its own is drawn with that. So, if the user wants it,
// each gets the set's icon through a small hidden desktop.ini. Folders that already have such a file, and Git working
// folders, are left alone, and all of it goes away without a trace. Windows keeps the pictures it has drawn by the date of
// the folder, so that moves by a millisecond, or the old picture would stay; afterwards it is exactly the first one again.
internal static class DesktopFolders
{
	private static string NotePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "desktop-folders.snap");

	private static readonly TimeSpan Shift = TimeSpan.FromMilliseconds(1);

	// Null: back to how they were.
	internal static void Show(string? icon) => Show(icon, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), NotePath);

	internal static int Show(string? icon, string desktop, string notePath)
	{
		int changed = 0;
		try
		{
			bool noted = File.Exists(notePath);
			if ((icon == null && !noted) || !Directory.Exists(desktop))
			{
				return 0;
			}
			// the folders that carry the icon, and whether each was read-only before
			Dictionary<string, bool> note = new Dictionary<string, bool>(noted ? JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllText(notePath)) ?? new() : new(), StringComparer.OrdinalIgnoreCase);
			foreach (string dir in Directory.GetDirectories(desktop).Concat(note.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToArray())
			{
				try
				{
					if (!Directory.Exists(dir))
					{
						note.Remove(dir);
						continue;
					}
					string ini = Path.Combine(dir, "desktop.ini");
					string? now = SystemIcons81.ReadIniIconResource(ini);
					bool ours = SystemIcons81.IsOurs(now) && Path.GetFileName(now!).StartsWith("folder", StringComparison.OrdinalIgnoreCase);
					FileAttributes was = File.GetAttributes(dir);
					DateTime date = Directory.GetLastWriteTimeUtc(dir);
					if (icon != null)
					{
						if (now == icon + ",0" || (!ours && File.Exists(ini)) || (was & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System)) != 0 || Path.Exists(Path.Combine(dir, ".git")))
						{
							continue;
						}
						if (!note.ContainsKey(dir))
						{
							date += ours ? TimeSpan.Zero : Shift;
							note[dir] = !ours && was.HasFlag(FileAttributes.ReadOnly);
							Directory.CreateDirectory(Path.GetDirectoryName(notePath)!);
							File.WriteAllText(notePath, JsonSerializer.Serialize(note));   // before the folder is touched
						}
						SystemIcons81.WriteMergedIni(ini, icon + ",0");
						File.SetAttributes(dir, was | FileAttributes.ReadOnly);   // Windows looks for the file only then; the folder can be written to as before
						Directory.SetLastWriteTimeUtc(dir, date);   // last: the picture for this date must be the new one
					}
					else if (ours)
					{
						SystemIcons81.WriteMergedIni(ini, null);
						if (File.ReadAllLines(ini).All(l => l.Trim() is "" or "[.ShellClassInfo]"))
						{
							File.SetAttributes(ini, FileAttributes.Normal);
							File.Delete(ini);
						}
						if (!File.Exists(ini) && !note.GetValueOrDefault(dir))
						{
							File.SetAttributes(dir, was & ~FileAttributes.ReadOnly);
						}
						Directory.SetLastWriteTimeUtc(dir, date - (note.ContainsKey(dir) ? Shift : TimeSpan.Zero));
						note.Remove(dir);
					}
					else
					{
						note.Remove(dir);   // changed by the user since
						continue;
					}
					changed++;
					SHChangeNotify(0x2000 /* UPDATEITEM */, 0x3005 /* a path, without waiting */, dir, 0);
				}
				catch (Exception ex)
				{
					Logger.Log("[sysicons] a desktop folder keeps its icon: " + ex.GetType().Name);
				}
			}
			if (note.Count > 0)
			{
				File.WriteAllText(notePath, JsonSerializer.Serialize(note));
			}
			else if (noted || File.Exists(notePath))
			{
				File.Delete(notePath);
			}
			if (changed > 0)
			{
				Logger.Log($"[sysicons] desktop folders: {changed} {(icon == null ? "back to their own icon" : "with the set's icon")}");
			}
		}
		catch (Exception ex)
		{
			Logger.Log("[sysicons] desktop folders: " + ex.Message);
		}
		return changed;
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern void SHChangeNotify(int what, uint flags, string path, nint other);
}
