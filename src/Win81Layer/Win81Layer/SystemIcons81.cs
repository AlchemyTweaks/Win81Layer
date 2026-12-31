using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace Win81Layer;

internal static class SystemIcons81
{
	private const string ThisPc = "{20D04FE0-3AEA-1069-A2D8-08002B30309D}";

	private const string Recycle = "{645FF040-5081-101B-9F08-00AA002F954E}";

	private const string Network = "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}";

	private const string ControlPanel = "{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}";

	private const string UsersFiles = "{59031a47-3f72-44a7-89c5-5595fe6b30ee}";

	// NOTE: the Recycle Bin unnamed (Default) value is NOT in this static table. It is what the desktop actually renders,
	// but it must track bin state, so it is written dynamically by SetRecycleDefault() (from Apply at startup and from
	// RecycleBinWatcher on every empty<->full transition). Keeping it out of the static table lets Apply's change-
	// detection stay stable across boots (a static default would mismatch the live state every boot and re-nuke the cache).
	private static readonly (string Clsid, string Value, string File)[] Overrides = new (string, string, string)[]
	{
		// thispc81b = user-supplied authentic Win8.1 Computer tile (grey #808080 + white monitor/grid). NEW filename
		// vs thispc81a so Apply() sees a changed DefaultIcon PATH -> RefreshIcons() clears the shell icon cache and the
		// native desktop/Explorer This PC actually repaints (overwriting the .ico in place would show the stale cache).
		("{20D04FE0-3AEA-1069-A2D8-08002B30309D}", "", "thispc81b.ico"),
		("{645FF040-5081-101B-9F08-00AA002F954E}", "empty", "recyclebin-empty81a.ico"),
		("{645FF040-5081-101B-9F08-00AA002F954E}", "full", "recyclebin-full81a.ico"),
		("{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", "", "network81.ico"),
		("{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}", "", "controlpanel81.ico"),
		("{59031a47-3f72-44a7-89c5-5595fe6b30ee}", "", "usersfiles81.ico"),
		("{26EE0668-A00A-44D7-9371-BEB064C98683}", "", "controlpanel81.ico"),   // the Control Panel by category
		// The same library folders as they are in This PC: Explorer takes their large pictures from here and not from the
		// folder's desktop.ini. An earlier version wrote these too and later ones no longer knew of them.
		("{d3162b92-9365-467a-956b-92703aca08af}", "", "documents81.ico"),
		("{3dfdf296-dbec-4fb4-81d1-6a3438bcf4de}", "", "music81.ico"),
		("{24ad3ad4-a569-4530-98e1-ab02f9417aa8}", "", "pictures81.ico"),
		("{f86fa3ab-70d2-4fc7-9c99-fcbf05467f3a}", "", "videos81.ico"),
		("{088e3905-0323-4b02-9826-5d99428e115f}", "", "downloads81.ico")
	};

	// This PC library folders (Documents/Music/Pictures/Videos/Downloads) resolve their icon from a desktop.ini INSIDE the
	// physical folder (IconResource=), NOT from the per-user CLSID path above — so they are handled by ApplyKnownFolderIcons
	// (reversible: the original desktop.ini bytes are snapshotted exactly). Desktop is omitted (no confirmed 8.1 icon).
	private static (string Path, string File)[] KnownFolderTargets()
	{
		string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		return new (string, string)[5]
		{
			(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "documents81.ico"),
			(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "music81.ico"),
			(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "pictures81.ico"),
			(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "videos81.ico"),
			(Path.Combine(profile, "Downloads"), "downloads81.ico")
		};
	}

	private static string KnownFoldersSnapPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "known-folders.snap");

	// -auth files = authentic Win8.1 icons extracted from the ISO (imageres.dll: This PC=109, Recycle empty=55, full=54);
	// the old thispc.ico/recyclebin-*.ico were recreations. Keep both old + new names in OwnFiles so IsOurs still recognizes
	// a previously-applied recreated value during Restore.
	private static readonly string[] OwnFiles = new string[19] { "thispc81b.ico", "thispc81a.ico", "recyclebin-empty81a.ico", "recyclebin-full81a.ico", "network81.ico", "controlpanel81.ico", "usersfiles81.ico", "thispc.ico", "recyclebin-empty.ico", "recyclebin-full.ico", "folder81b.ico", "folder-open81b.ico", "folder81.ico", "folder-open81.ico", "documents81.ico", "downloads81.ico", "music81.ico", "pictures81.ico", "videos81.ico" };

	// HKCU\...\Explorer\Shell Icons overrides the shell's default icon TABLE by numeric index — this is what retints icons
	// in NATIVE File Explorer (not just our CLSID desktop entries). Index 3 = generic closed folder, 4 = open folder. These
	// hit every folder shown in native Explorer + the desktop. Snapshotted/restored exactly like the CLSID overrides.
	private const string ShellIconsPath = "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Shell Icons";

	// folder81b/-open81b = the user-supplied authentic Win8.1 (build 7927) gold folder. NEW filenames vs folder81/-open81
	// so Apply() sees a changed Shell Icons path -> RefreshIcons() clears the shell icon cache and native Explorer folders
	// actually repaint (overwriting the .ico in place would keep showing the stale cached folder — the thispc81a->b lesson).
	private static readonly (string Index, string File)[] ShellIconOverrides = new (string, string)[2]
	{
		("3", "folder81b.ico"),
		("4", "folder-open81b.ico")
	};

	private const int SHCNE_ASSOCCHANGED = 134217728;

	private const uint SHCNF_IDLIST = 0u;

	private static string BundledDir => Path.Combine(AppContext.BaseDirectory, "Assets", "Win81Icons");

	private static string StableDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "icons");

	private static string SnapPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "system-icons.snap");

	private static string ShellIconsSnapPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "shell-icons.snap");

	internal static bool IsApplied => File.Exists(SnapPath);

	// The set of the user's own whose icons are used in place of the Windows 8.1 ones, or null.
	private static string? _set;

	private static readonly object _sync = new object();

	internal static bool Wanted(AppSettings s) => s.ReplaceSystemIcons || IconSets.Active(s) != null;

	// The shell's icons as the settings say: the Windows 8.1 ones, a set of the user's own, or the original ones.
	internal static void Sync(AppSettings s)
	{
		lock (_sync)
		{
			if (Wanted(s))
			{
				_set = IconSets.Active(s);
				Apply();
				RecycleBinWatcher.Start();
			}
			else
			{
				Restore();   // (stops the watcher)
			}
		}
	}

	// Only what every user of the PC shares (the plain folders): with UAC on, the shell itself may not write that.
	internal static void SyncMachine(AppSettings s)
	{
		lock (_sync)
		{
			if (Wanted(s))
			{
				_set = IconSets.Active(s);
				ApplyMachineFolders();
			}
			else
			{
				RestoreMachineFolders();
			}
		}
	}

	// The file that is to be shown in place of a Windows 8.1 one. Null: the original icon stays.
	private static string? IconPath(string file)
	{
		if (_set != null)
		{
			return IconSets.IcoFor(_set, file);
		}
		string icon = Path.Combine(StableDir, file);
		return File.Exists(icon) ? icon : null;
	}

	private static string KeyPath(string clsid)
	{
		return "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\CLSID\\" + clsid + "\\DefaultIcon";
	}

	private static void Apply()
	{
		SettingsGuard.ThrowIfReadOnly("shell icons");
		try
		{
			Directory.CreateDirectory(StableDir);
			string[] ownFiles = _set == null ? OwnFiles : Array.Empty<string>();
			foreach (string f in ownFiles)
			{
				string src = Path.Combine(BundledDir, f);
				string dst = Path.Combine(StableDir, f);
				try
				{
					if (File.Exists(src))
					{
						File.Copy(src, dst, overwrite: true);
					}
				}
				catch
				{
				}
			}
			Dictionary<string, string> snap = (File.Exists(SnapPath) ? (JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(SnapPath)) ?? new Dictionary<string, string>()) : new Dictionary<string, string>());
			bool snapChanged = false;
			(string, string, string)[] overrides = Overrides;
			for (int j = 0; j < overrides.Length; j++)
			{
				(string, string, string) tuple = overrides[j];
				string clsid = tuple.Item1;
				string value = tuple.Item2;
				string key = clsid + "|" + value;
				if (!snap.ContainsKey(key))
				{
					string cur = ReadValue(clsid, value);
					snap[key] = (IsOurs(cur) ? null : cur);
					snapChanged = true;
				}
			}
			if (snapChanged)
			{
				Directory.CreateDirectory(Path.GetDirectoryName(SnapPath));
				File.WriteAllText(SnapPath, JsonSerializer.Serialize(snap));
			}
			(string, string, string)[] overrides2 = Overrides;
			bool changed = false;
			for (int k = 0; k < overrides2.Length; k++)
			{
				(string, string, string) tuple2 = overrides2[k];
				string clsid2 = tuple2.Item1;
				string value2 = tuple2.Item2;
				string file = tuple2.Item3;
				string? icon = IconPath(file), now = ReadValue(clsid2, value2);
				// Only write (and thus flag a change) when the value is not already correct.
				if (icon != null && !string.Equals(now, icon, StringComparison.OrdinalIgnoreCase))
				{
					WriteValue(clsid2, value2, icon);
					changed = true;
				}
				else if (icon == null && _set != null && IsOurs(now))
				{
					PutBack(clsid2, value2, snap);   // from the choice before; this set has none
					changed = true;
				}
			}
			// The rendered Recycle Bin (Default) tracks the live bin state (see SetRecycleDefault).
			if (SetRecycleDefault(RecycleBinIsEmpty()))
			{
				changed = true;
			}
			// NATIVE folder icon override (Shell Icons\3,4) — retints every folder in real File Explorer.
			if (ApplyShellIcons())
			{
				changed = true;
			}
			// NATIVE library folders (Documents/Music/Pictures/Videos/Downloads) via their own desktop.ini.
			if (ApplyKnownFolderIcons())
			{
				changed = true;
			}
			DesktopFolders.Show(SettingsStore.FastSnapshot.IconDesktopFolders ? IconPath(ShellIconOverrides[0].File) : null);
			if (DriveIcons.Show(_set))
			{
				changed = true;
			}
			// CRITICAL: only clear the shell icon cache when a value ACTUALLY changed. Apply() runs on EVERY boot, and
			// RefreshIcons() calls ie4uinit -ClearIconCache — doing that unconditionally nukes the cache each boot and
			// makes This PC / Recycle Bin fail to load until a later refresh (the reported "icons don't load" bug).
			if (changed)
			{
				RefreshIcons();
			}
			else
			{
				SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);   // light nudge, no cache wipe
			}
			Logger.Log($"[sysicons] applied {(_set == null ? "Win8.1" : "the set '" + _set + "' for")} This PC / Recycle Bin / native folder + library icons (changed={changed})");
		}
		catch (Exception ex)
		{
			Logger.Log("[sysicons] apply failed: " + ex.Message);
		}
		finally
		{
			DesktopFolders.Settle();   // last: what is drawn from now on has the new icons
		}
	}

	// Writes the rendered Recycle Bin (Default) icon to match state. Returns true only if it actually changed. Called at
	// startup (Apply) and on every empty<->full transition (RecycleBinWatcher), so the desktop glyph always reflects the
	// real bin state. This is what actually fixes "stays full after emptying": we own the rendered value and swap it.
	internal static bool SetRecycleDefault(bool empty)
	{
		try
		{
			if (!IsApplied)
			{
				return false;
			}
			string? icon = IconPath(empty ? "recyclebin-empty81a.ico" : "recyclebin-full81a.ico"), now = ReadValue(Recycle, "");
			if (icon == null && _set != null && IsOurs(now))
			{
				PutBinBack(JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(SnapPath)), empty);
				return true;
			}
			if (icon == null || string.Equals(now, icon, StringComparison.OrdinalIgnoreCase))
			{
				return false;
			}
			WriteValue(Recycle, "", icon);
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static bool RecycleBinIsEmpty()
	{
		try
		{
			SHQUERYRBINFO info = default(SHQUERYRBINFO);
			info.cbSize = System.Runtime.InteropServices.Marshal.SizeOf<SHQUERYRBINFO>();
			return SHQueryRecycleBin(null, ref info) != 0 || info.i64NumItems <= 0;
		}
		catch
		{
			return true;
		}
	}

	[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
	private struct SHQUERYRBINFO
	{
		public int cbSize;
		public long i64Size;
		public long i64NumItems;
	}

	[System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
	private static extern int SHQueryRecycleBin(string? pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

	internal static void Restore()
	{
		SettingsGuard.ThrowIfReadOnly("shell icons");
		try
		{
			// Any revert path stops the live empty<->full watcher (no-op if it was never started).
			try { RecycleBinWatcher.Stop(); } catch { }
			// Revert the native folder-icon override (own snapshot; no-op if never applied). Done before the IsApplied guard
			// so folders return to native even if the CLSID snapshot is gone; the RefreshIcons at the end repaints them.
			RestoreShellIcons();
			// Revert the native library-folder desktop.ini icons (own snapshot; byte-exact original restored).
			bool mended = RestoreKnownFolderIcons() | RestoreMachineFolders() | DriveIcons.Show(null);
			DesktopFolders.Show(null);
			if (!IsApplied)
			{
				foreach ((string clsid, string value, _) in Overrides.Where(o => IsOurs(ReadValue(o.Clsid, o.Value))).ToArray())
				{
					DeleteValue(clsid, value);   // left by an earlier version, without a note of what was there
					RemoveIfEmpty(clsid);
					mended = true;
				}
				if (mended)
				{
					RefreshIcons();
					Logger.Log("[sysicons] icons were left from before; Windows' own are back");
				}
				return;   // already native — do NOT run RefreshIcons/ClearIconCache every boot (that blanks the icons)
			}
			Dictionary<string, string> snap = (File.Exists(SnapPath) ? (JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(SnapPath)) ?? new Dictionary<string, string>()) : new Dictionary<string, string>());
			// The Recycle Bin's unnamed (Default) is managed dynamically (SetRecycleDefault) and isn't in the Overrides table.
			if (IsOurs(ReadValue(Recycle, "")))
			{
				PutBinBack(snap, RecycleBinIsEmpty());
			}
			(string, string, string)[] overrides = Overrides;
			for (int i = 0; i < overrides.Length; i++)
			{
				(string, string, string) tuple = overrides[i];
				PutBack(tuple.Item1, tuple.Item2, snap);
			}
			foreach (string clsid2 in Overrides.Select(((string Clsid, string Value, string File) o) => o.Clsid).Distinct())
			{
				RemoveIfEmpty(clsid2);
			}
			try
			{
				if (File.Exists(SnapPath))
				{
					File.Delete(SnapPath);
				}
			}
			catch
			{
			}
			RefreshIcons();
			Logger.Log("[sysicons] restored original system icons");
		}
		catch (Exception ex)
		{
			Logger.Log("[sysicons] restore failed: " + ex.Message);
		}
		finally
		{
			DesktopFolders.Settle();
		}
	}

	private static void PutBack(string clsid, string value, Dictionary<string, string> snap) => Write(clsid, value, Original(snap, clsid, value));

	// The picture the bin shows is the unnamed value: Windows keeps "empty" or "full" there and writes it only when the bin
	// changes. Without it a full bin would look empty until then.
	private static void PutBinBack(Dictionary<string, string>? snap, bool empty) => Write(Recycle, "", OriginalBin(snap, empty));

	internal static string? OriginalBin(Dictionary<string, string>? snap, bool empty) => snap == null ? null : Original(snap, Recycle, empty ? "empty" : "full");

	private static string? Original(Dictionary<string, string> snap, string clsid, string value)
	{
		return snap.GetValueOrDefault(clsid + "|" + value) is string orig && !IsOurs(orig) && OriginalFileResolves(orig) ? orig : null;
	}

	private static void Write(string clsid, string value, string? data)
	{
		if (data == null)
		{
			DeleteValue(clsid, value);
		}
		else
		{
			WriteValue(clsid, value, data);
		}
	}

	internal static bool IsOurs(string? path)
	{
		if (string.IsNullOrWhiteSpace(path))
		{
			return false;
		}
		string p = path.Replace('/', '\\');
		if (p.Contains("\\Assets\\Win81Icons\\", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		if (p.Contains("\\Win81Layer\\icons\\", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		string[] ownFiles = OwnFiles;
		foreach (string f in ownFiles)
		{
			if (p.EndsWith("\\" + f, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	private static bool OriginalFileResolves(string value)
	{
		try
		{
			string s = value.Trim();
			int comma = s.LastIndexOf(',');
			if (comma > 0)
			{
				string text = s;
				int num = comma + 1;
				if (int.TryParse(text.Substring(num, text.Length - num).Trim(), out var _))
				{
					s = s.Substring(0, comma);
				}
			}
			s = s.Trim().Trim('"');
			s = Environment.ExpandEnvironmentVariables(s);
			return File.Exists(s);
		}
		catch
		{
			return false;
		}
	}

	private static string? ReadValue(string clsid, string value)
	{
		using RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyPath(clsid));
		return k?.GetValue(value) as string;
	}

	private static void WriteValue(string clsid, string value, string data)
	{
		using RegistryKey k = Registry.CurrentUser.CreateSubKey(KeyPath(clsid));
		k?.SetValue(value, data, RegistryValueKind.ExpandString);
	}

	private static void DeleteValue(string clsid, string value)
	{
		using RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyPath(clsid), writable: true);
		try
		{
			k?.DeleteValue(value, throwOnMissingValue: false);
		}
		catch
		{
		}
	}

	private static string ReadShellIcon(string index, bool machine = false)
	{
		using RegistryKey k = (machine ? Registry.LocalMachine : Registry.CurrentUser).OpenSubKey(ShellIconsPath);
		return k?.GetValue(index) as string;
	}

	private static void WriteShellIcon(string index, string data, bool machine = false)
	{
		using RegistryKey k = (machine ? Registry.LocalMachine : Registry.CurrentUser).CreateSubKey(ShellIconsPath);
		k?.SetValue(index, data, RegistryValueKind.ExpandString);
	}

	private static void DeleteShellIcon(string index)
	{
		using RegistryKey k = Registry.CurrentUser.OpenSubKey(ShellIconsPath, writable: true);
		try
		{
			k?.DeleteValue(index, throwOnMissingValue: false);
		}
		catch
		{
		}
	}

	// Overrides the NATIVE shell folder icons (Shell Icons\3 closed, \4 open) reversibly, so every folder in real File
	// Explorer shows the authentic Win8.1 folder. Snapshots the true pre-Apply values once (recording null when the current
	// value is already ours, so Restore deletes back to native). Returns true if a registry value actually changed.
	private static bool ApplyShellIcons()
	{
		bool changed = ApplyMachineFolders();
		try
		{
			Dictionary<string, string> snap = (File.Exists(ShellIconsSnapPath) ? (JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(ShellIconsSnapPath)) ?? new Dictionary<string, string>()) : new Dictionary<string, string>());
			bool snapChanged = false;
			(string, string)[] shellIcons = ShellIconOverrides;
			for (int i = 0; i < shellIcons.Length; i++)
			{
				string index = shellIcons[i].Item1;
				if (!snap.ContainsKey(index))
				{
					string cur = ReadShellIcon(index);
					snap[index] = (IsOurs(cur) ? null : cur);
					snapChanged = true;
				}
			}
			if (snapChanged)
			{
				Directory.CreateDirectory(Path.GetDirectoryName(ShellIconsSnapPath));
				File.WriteAllText(ShellIconsSnapPath, JsonSerializer.Serialize(snap));
			}
			for (int j = 0; j < shellIcons.Length; j++)
			{
				string index2 = shellIcons[j].Item1;
				string? icon = IconPath(shellIcons[j].Item2), now = ReadShellIcon(index2);
				if (icon != null && !string.Equals(now, icon, StringComparison.OrdinalIgnoreCase))
				{
					WriteShellIcon(index2, icon);
					changed = true;
				}
				else if (icon == null && _set != null && IsOurs(now))
				{
					PutShellIconBack(index2, snap);
					changed = true;
				}
			}
		}
		catch (Exception ex)
		{
			Logger.Log("[sysicons] shell-icons apply: " + ex.Message);
		}
		return changed;
	}

	private static void PutShellIconBack(string index, Dictionary<string, string> snap)
	{
		string? orig = snap.GetValueOrDefault(index);
		if (orig == null || IsOurs(orig) || !OriginalFileResolves(orig))
		{
			DeleteShellIcon(index);
		}
		else
		{
			WriteShellIcon(index, orig);
		}
	}

	// Windows 11 no longer looks at the user's values above: it takes the plain folder's icon for the whole PC only. So
	// these two are written there too, which needs an administrator; without one, plain folders keep their icon. The
	// pictures lie where every account can read them.
	// Every program looks at the value each time, so a change shows at once, but only until it finds none: from then on it
	// keeps Windows' own picture until it is started again (measured). So the value is never taken away: with the original
	// icons it names Windows' own two pictures.
	internal static string OwnFolder(string index) => Path.Combine(Environment.SystemDirectory, "imageres.dll") + ",-" + index;

	private static string SharedDir => Mods.TestFolder is string test ? Path.Combine(test, "Win81Layer", "icons") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Win81Layer", "icons");

	private static string MachineSnapPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "machine-icons.snap");

	internal static string Shared(string icon)
	{
		string shared = Path.Combine(SharedDir, Path.GetFileName(icon));
		if (!File.Exists(shared) || new FileInfo(shared).Length != new FileInfo(icon).Length)
		{
			Directory.CreateDirectory(SharedDir);
			File.Copy(icon, shared, overwrite: true);
		}
		return shared;
	}

	// What is in the shared folder and not in use any more; the folders go with the last picture.
	internal static void ClearShared(params string?[] keep) => ClearShared("folder*.ico", keep);

	internal static void ClearShared(string which, string?[] keep)
	{
		if (!Directory.Exists(SharedDir))
		{
			return;
		}
		foreach (string f in Directory.GetFiles(SharedDir, which).Where(f => !keep.Contains(f, StringComparer.OrdinalIgnoreCase)))
		{
			try { File.Delete(f); } catch (Exception ex) { Logger.Log("[sysicons] shared icon: " + ex.Message); }
		}
		foreach (string d in new[] { SharedDir, Path.GetDirectoryName(SharedDir)! })
		{
			if (!Directory.EnumerateFileSystemEntries(d).Any())
			{
				Directory.Delete(d);
			}
		}
	}

	private static bool ApplyMachineFolders()
	{
		bool changed = false;
		try
		{
			Dictionary<string, string?> snap = File.Exists(MachineSnapPath) ? JsonSerializer.Deserialize<Dictionary<string, string?>>(File.ReadAllText(MachineSnapPath)) ?? new() : new();
			if (ShellIconOverrides.All(o => IconPath(o.File) == null))
			{
				return RestoreMachineFolders();   // this set has no folders
			}
			foreach ((string index, _) in ShellIconOverrides.Where(o => !snap.ContainsKey(o.Index)))
			{
				string? now = ReadShellIcon(index, machine: true);
				snap[index] = IsOurs(now) || string.Equals(now, OwnFolder(index), StringComparison.OrdinalIgnoreCase) ? null : now;
			}
			File.WriteAllText(MachineSnapPath, JsonSerializer.Serialize(snap));   // before anything is written
			List<string?> used = new();
			foreach ((string index, string file) in ShellIconOverrides)
			{
				// a set with one of the two uses it for both: an open folder must not turn yellow
				string want = Shared((IconPath(file) ?? ShellIconOverrides.Select(o => IconPath(o.File)).First(i => i != null))!);
				used.Add(want);
				if (!string.Equals(ReadShellIcon(index, machine: true), want, StringComparison.OrdinalIgnoreCase))
				{
					WriteShellIcon(index, want, machine: true);
					changed = true;
				}
			}
			ClearShared(used.ToArray());
		}
		catch (Exception ex)
		{
			Logger.Log("[sysicons] plain folders keep their icon: " + ex.Message);
			if (!ShellIconOverrides.Any(o => IsOurs(ReadShellIcon(o.Index, machine: true))))
			{
				try { File.Delete(MachineSnapPath); ClearShared(); } catch { }   // nothing was written, nothing to put back
			}
		}
		return changed;
	}

	private static bool RestoreMachineFolders()
	{
		bool changed = false;
		try
		{
			Dictionary<string, string?> snap = File.Exists(MachineSnapPath) ? JsonSerializer.Deserialize<Dictionary<string, string?>>(File.ReadAllText(MachineSnapPath)) ?? new() : new();
			foreach ((string index, _) in ShellIconOverrides)
			{
				if (!IsOurs(ReadShellIcon(index, machine: true)))
				{
					continue;   // not there, or changed by something else since: left alone
				}
				WriteShellIcon(index, snap.GetValueOrDefault(index) is string orig && OriginalFileResolves(orig) ? orig : OwnFolder(index), machine: true);
				changed = true;
			}
			if (ShellIconOverrides.Any(o => IsOurs(ReadShellIcon(o.Index, machine: true))))
			{
				Logger.Log("[sysicons] the plain folders' icon could not be put back; tried again at the next start");
				return false;   // (the note and the pictures stay)
			}
			File.Delete(MachineSnapPath);
			ClearShared();
		}
		catch (Exception ex)
		{
			Logger.Log("[sysicons] plain folders restore: " + ex.Message);
		}
		return changed;
	}

	private static void RestoreShellIcons()
	{
		try
		{
			if (!File.Exists(ShellIconsSnapPath))
			{
				return;
			}
			Dictionary<string, string> snap = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(ShellIconsSnapPath)) ?? new Dictionary<string, string>();
			(string, string)[] shellIcons = ShellIconOverrides;
			for (int i = 0; i < shellIcons.Length; i++)
			{
				PutShellIconBack(shellIcons[i].Item1, snap);
			}
			try
			{
				File.Delete(ShellIconsSnapPath);
			}
			catch
			{
			}
		}
		catch (Exception ex)
		{
			Logger.Log("[sysicons] shell-icons restore: " + ex.Message);
		}
	}

	// Applies the authentic Win8.1 icon to the This PC library folders (Documents/Music/Pictures/Videos/Downloads) by
	// rewriting the IconResource= line in each folder's own desktop.ini. Snapshots the EXACT original desktop.ini bytes once
	// (base64), so Restore puts them back byte-for-byte (or removes the file if there was none). Returns true if something
	// actually changed. Change-detected: no rewrite once our icon is already set, so no per-boot cache churn.
	private static bool ApplyKnownFolderIcons()
	{
		bool changed = false;
		try
		{
			Dictionary<string, string> snap = (File.Exists(KnownFoldersSnapPath) ? (JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(KnownFoldersSnapPath)) ?? new Dictionary<string, string>()) : new Dictionary<string, string>());
			bool snapChanged = false;
			(string, string)[] targets = KnownFolderTargets();
			for (int i = 0; i < targets.Length; i++)
			{
				string path = targets[i].Item1;
				string file = targets[i].Item2;
				if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
				{
					continue;
				}
				string? icon = IconPath(file);
				string ini = Path.Combine(path, "desktop.ini");
				string key = path.ToLowerInvariant();
				if (icon == null)
				{
					if (_set != null && snap.TryGetValue(key, out string? first) && IsOurs(ReadIniIconResource(ini)))
					{
						PutIniBack(ini, first, file);   // from the choice before; it is noted anew when a set has one again
						snap.Remove(key);
						snapChanged = changed = true;
					}
					continue;
				}
				if (!snap.ContainsKey(key))
				{
					// Snapshot the true original once. Guard: if it already carries OUR icon (a prior apply whose snapshot
					// was lost), record ABSENT-of-ours so Restore strips our line rather than pinning it forever.
					if (File.Exists(ini) && IsOurs(ReadIniIconResource(ini)))
					{
						snap[key] = "\0OURS";
					}
					else
					{
						snap[key] = (File.Exists(ini) ? Convert.ToBase64String(File.ReadAllBytes(ini)) : "\0ABSENT");
					}
					SaveKnownFolders(snap);   // before the file is touched
				}
				string want = icon + ",0";
				if (!string.Equals(ReadIniIconResource(ini), want, StringComparison.OrdinalIgnoreCase))
				{
					WriteMergedIni(ini, want);
					changed = true;
				}
			}
			if (snapChanged)
			{
				SaveKnownFolders(snap);
			}
		}
		catch (Exception ex)
		{
			Logger.Log("[sysicons] known-folder apply: " + ex.Message);
		}
		return changed;
	}

	private static void SaveKnownFolders(Dictionary<string, string> snap)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(KnownFoldersSnapPath)!);
		File.WriteAllText(KnownFoldersSnapPath, JsonSerializer.Serialize(snap));
	}

	// Also mends what is left without a note of the original. True when something changed.
	private static bool RestoreKnownFolderIcons()
	{
		bool changed = false;
		try
		{
			Dictionary<string, string> snap = File.Exists(KnownFoldersSnapPath) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(KnownFoldersSnapPath)) ?? new Dictionary<string, string>() : new Dictionary<string, string>();
			foreach ((string path, string file) in KnownFolderTargets())
			{
				if (string.IsNullOrEmpty(path))
				{
					continue;
				}
				string ini = Path.Combine(path, "desktop.ini");
				if (snap.TryGetValue(path.ToLowerInvariant(), out string? original) || IsOurs(ReadIniIconResource(ini)))
				{
					PutIniBack(ini, original ?? "\0OURS", file);
					changed = true;
				}
			}
			File.Delete(KnownFoldersSnapPath);
		}
		catch (Exception ex)
		{
			Logger.Log("[sysicons] known-folder restore: " + ex.Message);
		}
		return changed;
	}

	// The icon Windows itself describes for a library folder.
	private static string? NativeIcon(string file)
	{
		string? id = file switch
		{
			"documents81.ico" => "{FDD39AD0-238F-46AF-ADB4-6C85480369C7}",
			"music81.ico" => "{4BD8D571-6D19-48D3-BE97-422220080E43}",
			"pictures81.ico" => "{33E28130-4E1E-4676-835A-98395C3BC3BB}",
			"videos81.ico" => "{18989B1D-99B5-455B-841C-AB7C74E4DDFC}",
			"downloads81.ico" => "{374DE290-123F-4565-9164-39C4925E467B}",
			_ => null
		};
		using RegistryKey? k = id == null ? null : Registry.LocalMachine.OpenSubKey("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Explorer\\FolderDescriptions\\" + id);
		return k?.GetValue("Icon", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
	}

	internal static void PutIniBack(string ini, string original, string file)
	{
		try
		{
			if (original == "\0ABSENT")
			{
				if (File.Exists(ini)) { File.SetAttributes(ini, FileAttributes.Normal); File.Delete(ini); }
			}
			else if (original == "\0OURS")
			{
				WriteMergedIni(ini, NativeIcon(file));   // the original is not known: Windows' own for this folder
			}
			else
			{
				if (File.Exists(ini)) { File.SetAttributes(ini, FileAttributes.Normal); }   // (a hidden file cannot be written over)
				File.WriteAllBytes(ini, Convert.FromBase64String(original));
				File.SetAttributes(ini, FileAttributes.Hidden | FileAttributes.System);
			}
		}
		catch (Exception ex)
		{
			Logger.Log("[sysicons] " + ini + ": " + ex.Message);
		}
	}

	// Reads the IconResource= value from a desktop.ini's [.ShellClassInfo] section (null if absent/unreadable).
	internal static string ReadIniIconResource(string ini)
	{
		try
		{
			if (!File.Exists(ini))
			{
				return null;
			}
			string[] lines = File.ReadAllLines(ini);
			for (int i = 0; i < lines.Length; i++)
			{
				string line = lines[i].Trim();
				if (line.StartsWith("IconResource=", StringComparison.OrdinalIgnoreCase))
				{
					return line.Substring("IconResource=".Length).Trim();
				}
			}
		}
		catch
		{
		}
		return null;
	}

	// Rewrites desktop.ini so [.ShellClassInfo] IconResource = iconResource, PRESERVING every other line (e.g. the
	// LocalizedResourceName that gives Documents its localised name). Legacy IconFile/IconIndex are dropped so they can't win.
	// iconResource == null removes our IconResource line (used by restore when the true original was unrecoverable). Written
	// UTF-16 (shell-safe); exact original bytes live in the snapshot for byte-perfect restore.
	internal static void WriteMergedIni(string ini, string iconResource)
	{
		List<string> lines = new List<string>();
		if (File.Exists(ini))
		{
			try { lines.AddRange(File.ReadAllLines(ini)); } catch { }
		}
		List<string> outLines = new List<string>();
		bool inShellClass = false;
		bool wroteIcon = (iconResource == null);
		bool sawSection = false;
		for (int i = 0; i < lines.Count; i++)
		{
			string line = lines[i];
			string t = line.Trim();
			if (t.StartsWith("[") && t.EndsWith("]"))
			{
				if (inShellClass && !wroteIcon)
				{
					outLines.Add("IconResource=" + iconResource);
					wroteIcon = true;
				}
				inShellClass = t.Equals("[.ShellClassInfo]", StringComparison.OrdinalIgnoreCase);
				if (inShellClass) { sawSection = true; }
				outLines.Add(line);
				continue;
			}
			if (inShellClass && (t.StartsWith("IconResource=", StringComparison.OrdinalIgnoreCase) || t.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase) || t.StartsWith("IconIndex=", StringComparison.OrdinalIgnoreCase)))
			{
				if (t.StartsWith("IconResource=", StringComparison.OrdinalIgnoreCase) && iconResource != null && !wroteIcon)
				{
					outLines.Add("IconResource=" + iconResource);
					wroteIcon = true;
				}
				continue;   // drop the old icon directive (replaced above, or removed when iconResource==null)
			}
			outLines.Add(line);
		}
		if (inShellClass && !wroteIcon)
		{
			outLines.Add("IconResource=" + iconResource);
			wroteIcon = true;
		}
		if (!sawSection && iconResource != null)
		{
			outLines.Insert(0, "[.ShellClassInfo]");
			outLines.Insert(1, "IconResource=" + iconResource);
		}
		try { if (File.Exists(ini)) { File.SetAttributes(ini, FileAttributes.Normal); } } catch { }
		File.WriteAllText(ini, string.Join("\r\n", outLines) + "\r\n", System.Text.Encoding.Unicode);
		try { File.SetAttributes(ini, FileAttributes.Hidden | FileAttributes.System); } catch { }
	}

	private static void RemoveIfEmpty(string clsid)
	{
		try
		{
			using (RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyPath(clsid)))
			{
				if (k == null || k.ValueCount > 0 || k.SubKeyCount > 0)
				{
					return;
				}
			}
			Registry.CurrentUser.DeleteSubKey(KeyPath(clsid), throwOnMissingSubKey: false);
		}
		catch
		{
		}
	}

	[DllImport("shell32.dll")]
	private static extern void SHChangeNotify(int eventId, uint flags, nint item1, nint item2);

	private static void RefreshIcons()
	{
		SHChangeNotify(134217728, 0u, IntPtr.Zero, IntPtr.Zero);
		try
		{
			string ie4 = Path.Combine(Environment.SystemDirectory, "ie4uinit.exe");
			// Win11 caches shell icons aggressively: clear the per-user icon cache FIRST so This PC / Recycle Bin actually
			// re-read the (changed or reverted) DefaultIcon instead of showing the stale cached glyph.
			if (File.Exists(ie4)) { try { Process.Start(new ProcessStartInfo(ie4, "-ClearIconCache") { UseShellExecute = false, CreateNoWindow = true }).WaitForExit(2000); } catch { } }
			if (File.Exists(ie4))
			{
				Process.Start(new ProcessStartInfo(ie4, "-show")
				{
					UseShellExecute = false,
					CreateNoWindow = true
				});
			}
		}
		catch (Exception ex)
		{
			Logger.Log("[sysicons] ie4uinit refresh: " + ex.Message);
		}
		SHChangeNotify(134217728, 0u, IntPtr.Zero, IntPtr.Zero);
	}
}
