#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Win81Layer;

// The folders on the user's desktop, and those a shortcut on it leads to. Where a folder shows a preview of its contents Windows draws it from pictures of its
// own, whatever the folder icon is; only a folder with an icon of its own is drawn with that. So, if the user wants it,
// each gets the set's icon through a small hidden desktop.ini. Folders that already have such a file, and Git working
// folders, are left alone, and all of it goes away without a trace.
// Windows keeps the pictures it has drawn by the date of the folder or shortcut, and may draw one while the icons are still
// changing. So it goes in two steps: Show puts the files there and leaves the date as it was, and Settle, once the shell's
// icons are all changed, moves the date by some milliseconds and says so. Every change has a number of its own: a date that
// was there before could bring up the picture that was drawn while its icon was going. Without an icon it is exactly the
// first date again.
internal static class DesktopFolders
{
	private static string NotePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "desktop-folders.snap");

	private static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

	// A folder that carries the icon. ReadOnly: it was so before. Ms: by how much its date is moved; At: the date it was given
	// (another one: the folder was changed since, and its date is its own). To: where the date still has to go.
	internal sealed class Entry
	{
		public bool ReadOnly { get; set; }

		public int Ms { get; set; }

		public long At { get; set; }

		public int? To { get; set; }

		public bool Fresh { get; set; }   // the number was not there before (an earlier version had one for each icon)
	}

	private static long _touchedAt;

	// Goes with the time, so a number comes again only by a rare chance; under two seconds in all.
	private static int NextMs(Dictionary<string, Entry> note)
	{
		int ms = 1 + (int)(DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond % 1999L);
		while (note.Values.Any(e => e.Ms == ms || e.To == ms))
		{
			ms = 1 + ms % 1999;
		}
		return ms;
	}

	private static Dictionary<string, Entry> ReadNote(string path)
	{
		Dictionary<string, Entry> note = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
		if (File.Exists(path))
		{
			using JsonDocument d = JsonDocument.Parse(File.ReadAllText(path));
			foreach (JsonProperty p in d.RootElement.EnumerateObject())
			{
				// (an earlier version noted only whether the folder was read-only, and moved every date by one)
				note[p.Name] = p.Value.ValueKind == JsonValueKind.Object ? p.Value.Deserialize<Entry>()! : new Entry { ReadOnly = p.Value.GetBoolean(), Ms = 1 };
			}
		}
		return note;
	}

	private static void WriteNote(string path, Dictionary<string, Entry> note)
	{
		if (note.Count > 0)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			File.WriteAllText(path, JsonSerializer.Serialize(note));
		}
		else
		{
			File.Delete(path);
		}
	}

	private static ILookup<string, string> Links(string desktop) => Directory.GetFiles(desktop, "*.lnk").ToLookup(ShellLinkFile.Target, StringComparer.OrdinalIgnoreCase);

	// Null: back to how they were. The number of folders that change.
	internal static int Show(string? icon) => Show(icon, Desktop, NotePath);

	internal static int Show(string? icon, string desktop, string notePath)
	{
		int changed = 0;
		try
		{
			if ((icon == null && !File.Exists(notePath)) || !Directory.Exists(desktop))
			{
				return 0;
			}
			Dictionary<string, Entry> note = ReadNote(notePath);
			int noted = note.Count, to = icon == null ? 0 : NextMs(note);
			foreach (string dir in Directory.GetDirectories(desktop).Concat(Links(desktop).Select(l => l.Key).Where(MayCarry)).Concat(note.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToArray())
			{
				try
				{
					Entry? entry = note.GetValueOrDefault(dir);
					if (!Directory.Exists(dir))
					{
						if (Directory.Exists(Path.GetPathRoot(dir)))   // (a drive that is not there now comes back)
						{
							note.Remove(dir);
						}
						continue;
					}
					string ini = Path.Combine(dir, "desktop.ini");
					string? now = SystemIcons81.ReadIniIconResource(ini);
					bool ours = SystemIcons81.IsOurs(now) && Path.GetFileName(now!).StartsWith("folder", StringComparison.OrdinalIgnoreCase);
					FileAttributes was = File.GetAttributes(dir);
					DateTime date = Directory.GetLastWriteTimeUtc(dir);
					if (icon != null)
					{
						bool there = now == icon + ",0";
						if ((there && entry is { To: null, Fresh: true }) || (!ours && File.Exists(ini)) || (was & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System)) != 0 || Path.Exists(Path.Combine(dir, ".git")))
						{
							continue;
						}
						note[dir] = entry ??= new Entry { ReadOnly = !ours && was.HasFlag(FileAttributes.ReadOnly) };
						entry.To = to;
						entry.Fresh = true;
						WriteNote(notePath, note);   // before the folder is touched
						if (!there)
						{
							Tell(dir, ini, icon);
							if (SystemIcons81.ReadIniIconResource(ini) != icon + ",0" || !File.GetAttributes(ini).HasFlag(FileAttributes.Hidden | FileAttributes.System))
							{
								SystemIcons81.WriteMergedIni(ini, icon + ",0");
							}
						}
						File.SetAttributes(dir, was | FileAttributes.ReadOnly);   // Windows looks for the file only then; the folder can be written to as before
					}
					else if (ours)
					{
						note[dir] = entry ??= new Entry();
						entry.To = 0;
						WriteNote(notePath, note);
						Tell(dir, ini, null);
						SystemIcons81.WriteMergedIni(ini, null);
						if (File.ReadAllLines(ini).All(l => l.Trim() is "" or "[.ShellClassInfo]"))
						{
							File.SetAttributes(ini, FileAttributes.Normal);
							File.Delete(ini);
						}
						File.SetAttributes(dir, File.Exists(ini) || entry.ReadOnly ? was | FileAttributes.ReadOnly : was & ~FileAttributes.ReadOnly);
					}
					else
					{
						if (entry is not { To: 0 })   // (0: it was on its way back when the launcher was closed)
						{
							note.Remove(dir);   // changed by the user since
						}
						continue;
					}
					Directory.SetLastWriteTimeUtc(dir, date);
					_touchedAt = Environment.TickCount64;
					changed++;
				}
				catch (Exception ex)
				{
					Logger.Log("[sysicons] a desktop folder keeps its icon: " + ex.GetType().Name);
				}
			}
			if (changed > 0 || note.Count != noted)
			{
				WriteNote(notePath, note);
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

	// Explorer keeps what a folder's desktop.ini said for about 30 seconds (measured), whatever the file says meanwhile and
	// however often it is told: two changes of the style in a row left the first one's icon there. Only when Windows' own call
	// makes the change does it look again at once. The call says nothing when the file has the icon already, so it goes first.
	private static void Tell(string dir, string ini, string? icon)
	{
		if (icon != null && !File.Exists(ini))
		{
			File.WriteAllText(ini, "[.ShellClassInfo]\r\n", System.Text.Encoding.Unicode);   // (Windows would make one without Unicode)
			File.SetAttributes(ini, FileAttributes.Hidden | FileAttributes.System);
		}
		FolderSettings s = new FolderSettings { Size = (uint)Marshal.SizeOf<FolderSettings>(), Mask = 0x10 /* the icon */, Icon = icon, IconLength = (uint)(icon?.Length ?? 0) };
		SHGetSetFolderCustomSettings(ref s, dir, 2u /* write */);
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct FolderSettings
	{
		public uint Size;
		public uint Mask;
		public nint View;
		public nint Template;
		public uint TemplateLength;
		public nint TemplateVersion;
		public nint Tip;
		public uint TipLength;
		public nint Class;
		public uint Flags;
		[MarshalAs(UnmanagedType.LPWStr)]
		public string? Icon;
		public uint IconLength;
		public int IconIndex;
		public nint Logo;
		public uint LogoLength;
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern int SHGetSetFolderCustomSettings(ref FolderSettings settings, string dir, uint how);

	// What Windows may still be drawing from before gets this long.
	private const int CalmMs = 700;

	// After the shell's icons are changed: the folders that Show has touched, and the shortcuts to them, are drawn anew.
	internal static void Settle() => Settle(Desktop, NotePath, CalmMs);

	internal static void Settle(string desktop, string notePath, int calmMs)
	{
		try
		{
			if (!File.Exists(notePath) || !Directory.Exists(desktop))
			{
				return;
			}
			Dictionary<string, Entry> note = ReadNote(notePath);
			if (note.Values.All(e => e.To == null))
			{
				return;
			}
			long left = _touchedAt + calmMs - Environment.TickCount64;
			if (left > 0)
			{
				System.Threading.Thread.Sleep((int)Math.Min(left, calmMs));
			}
			ILookup<string, string> links = Links(desktop);
			foreach ((string dir, Entry entry) in note.Where(e => e.Value.To != null && Directory.Exists(e.Key)).ToArray())
			{
				try
				{
					int to = entry.To!.Value, by = to - entry.Ms;
					DateTime date = Directory.GetLastWriteTimeUtc(dir);
					if (entry.At != 0 && entry.At != date.Ticks)
					{
						entry.Ms = 0;   // it was changed since: the date it has now is its own
					}
					date = date.AddMilliseconds(to - entry.Ms);
					Directory.SetLastWriteTimeUtc(dir, date);
					(entry.Ms, entry.At, entry.To) = (to, date.Ticks, null);
					if (to == 0)
					{
						note.Remove(dir);
					}
					SHChangeNotify(0x2000 /* UPDATEITEM */, 0x3005 /* a path, without waiting */, dir, 0);
					foreach (string link in links[dir])
					{
						try { File.SetLastWriteTimeUtc(link, File.GetLastWriteTimeUtc(link).AddMilliseconds(by)); } catch { }   // (read-only: it shows the change later)
						SHChangeNotify(0x2000, 0x3005, link, 0);
					}
				}
				catch (Exception ex)
				{
					Logger.Log("[sysicons] a desktop folder shows its icon later: " + ex.GetType().Name);
				}
			}
			WriteNote(notePath, note);
		}
		catch (Exception ex)
		{
			Logger.Log("[sysicons] desktop folders: " + ex.Message);
		}
	}

	// A shortcut's folder: an ordinary one on a drive of this PC, not a whole drive and nothing of Windows or its programs.
	internal static bool MayCarry(string dir)
	{
		try
		{
			string? root = Path.GetPathRoot(dir);
			return dir.Length > 3 && root?.Length == 3 && new DriveInfo(root).DriveType == DriveType.Fixed && Directory.Exists(dir)
				&& !new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData }
					.Select(Environment.GetFolderPath).Any(f => f.Length > 0 && (dir + "\\").StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase));
		}
		catch
		{
			return false;
		}
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern void SHChangeNotify(int what, uint flags, string path, nint other);
}
