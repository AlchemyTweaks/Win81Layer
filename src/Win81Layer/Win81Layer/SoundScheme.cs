#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Win32;

namespace Win81Layer;

// Windows' event sounds. The launcher's are sound schemes of their own beside the user's ("Windows 8.1", or a set of
// SoundSets), put on the way the Sound control panel does it, so the user's scheme is never written to and comes back with
// "Original". Until 2026-12-28 the 8.1 files were written into the user's own scheme, and the way back was lost with
// it: Mend puts Windows' own files back there, which have the same names.
internal static class SoundScheme
{
	// What the ids of the launcher's schemes start with.
	private const string Mark = "Win81Layer.";

	// Diagnostics: a key of their own in place of AppEvents, with its files in Mods.TestFolder.
	internal static string? TestKey;

	private static readonly object Gate = new object();

	private static string Root => (TestKey ?? "AppEvents") + "\\Schemes";

	private static string DataDir => TestKey != null ? Mods.TestFolder! : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer");

	private static string BeforePath => Path.Combine(DataDir, "sound-before.json");

	private static string OldSnapshotPath => Path.Combine(DataDir, "sound-snapshot.json");

	private static string MediaDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");

	private static string[] Folders81 => TestKey != null
		? new[] { Path.Combine(Mods.TestFolder!, "sounds81") }
		: new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Sounds Windows 8.1"), Path.Combine(DataDir, "assets", "win81") };

	private static Dictionary<string, string>? _wavs81;

	private static string? _wavs81Of;

	internal static bool Has81 => Wavs81().Count > 0;

	private static Dictionary<string, string> Wavs81()
	{
		string of = string.Join("|", Folders81);
		if (_wavs81 != null && _wavs81Of == of)
		{
			return _wavs81;
		}
		Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		try
		{
			if (Folders81.FirstOrDefault(Directory.Exists) is string folder)
			{
				foreach (string wav in Directory.EnumerateFiles(folder, "*.wav", SearchOption.AllDirectories))
				{
					map[Path.GetFileName(wav)] = wav;
				}
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Sounds: " + ex.Message);
		}
		(_wavs81, _wavs81Of) = (map, of);
		return map;
	}

	private sealed class Before
	{
		public string Scheme { get; set; } = ".Default";

		public Dictionary<string, string> Current { get; set; } = new Dictionary<string, string>();
	}

	// The sounds as the settings say.
	internal static void Sync(AppSettings s)
	{
		if (TestKey == null)
		{
			SettingsGuard.ThrowIfReadOnly("sound scheme");
		}
		string choice = SoundSets.Choice(s);
		lock (Gate)
		{
			try
			{
				if (choice.Length > 0)
				{
					Apply(choice);
				}
				else
				{
					Revert();
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Sounds: could not change to " + SoundSets.LabelOf(choice) + ": " + ex.Message);
			}
		}
	}

	internal static bool Matches(AppSettings s)
	{
		string choice = SoundSets.Choice(s);
		try
		{
			using RegistryKey? schemes = Registry.CurrentUser.OpenSubKey(Root);
			string active = Text(schemes, "");
			return choice.Length == 0 ? !IsOurs(active) : active == IdOf(choice) && Text(schemes, "Names\\" + active) == SoundSets.LabelOf(choice);
		}
		catch
		{
			return false;
		}
	}

	private static bool IsOurs(string scheme) => scheme.StartsWith(Mark, StringComparison.OrdinalIgnoreCase);

	private static string IdOf(string choice) => Mark + (choice == SoundSets.Win81 ? "81" : "Set");

	private static string Text(RegistryKey? parent, string path)
	{
		if (path.Length == 0)
		{
			return parent?.GetValue("") as string ?? "";
		}
		using RegistryKey? k = parent?.OpenSubKey(path);
		return k?.GetValue("") as string ?? "";
	}

	// How many values were written, for the checks.
	internal static int Writes { get; private set; }

	// Every write tells Windows that the registry changed, so only what differs is written.
	private static int Put(RegistryKey parent, string path, string value)
	{
		using RegistryKey k = parent.CreateSubKey(path);
		if (k.GetValue("") is string now && now == value)
		{
			return 0;
		}
		k.SetValue("", value, value.Contains('%') ? RegistryValueKind.ExpandString : RegistryValueKind.String);
		Writes++;
		return 1;
	}

	private static IEnumerable<string> Events(RegistryKey apps)
	{
		foreach (string app in apps.GetSubKeyNames())
		{
			using RegistryKey? k = apps.OpenSubKey(app);
			foreach (string evt in k?.GetSubKeyNames() ?? Array.Empty<string>())
			{
				yield return app + "|" + evt;
			}
		}
	}

	private static string PathOf(string evt) => evt.Replace('|', '\\') + "\\";

	// What the choice plays for an event ("app|event"); null when it is silent.
	internal static string? FileFor(string choice, string evt)
	{
		using RegistryKey? apps = Registry.CurrentUser.OpenSubKey(Root + "\\Apps");
		string file = FileFor(choice, evt, Text(apps, PathOf(evt) + ".Default"));
		return file.Length > 0 ? file : null;
	}

	private static string FileFor(string choice, string evt, string windows)
	{
		if (choice == SoundSets.Win81)
		{
			return windows.Length > 0 && Wavs81().TryGetValue(Path.GetFileName(windows), out string? wav) ? wav : windows;
		}
		return choice.StartsWith(SoundSets.Own, StringComparison.Ordinal) ? SoundSets.FileOf(choice.Substring(SoundSets.Own.Length), evt) ?? windows : windows;
	}

	private static void Apply(string choice)
	{
		using RegistryKey? schemes = Registry.CurrentUser.OpenSubKey(Root, writable: true);
		using RegistryKey? apps = schemes?.OpenSubKey("Apps", writable: true);
		if (schemes == null || apps == null)
		{
			return;
		}
		string[] events = Events(apps).ToArray();
		string active = Text(schemes, "");
		int mended = Mend(apps, events, IsOurs(active));
		if (!IsOurs(active))
		{
			Before before = new Before { Scheme = active.Length > 0 ? active : ".Default" };
			foreach (string evt in events)
			{
				if (Text(apps, PathOf(evt) + ".Current") is { Length: > 0 } now)
				{
					before.Current[evt] = now;
				}
			}
			Directory.CreateDirectory(DataDir);
			File.WriteAllText(BeforePath, JsonSerializer.Serialize(before));
		}
		string id = IdOf(choice);
		int written = 0;
		foreach (string evt in events)
		{
			string file = FileFor(choice, evt, Text(apps, PathOf(evt) + ".Default"));
			if (file.Length > 0 || Text(apps, PathOf(evt) + ".Current").Length > 0 || Text(apps, PathOf(evt) + id).Length > 0)
			{
				written += Put(apps, PathOf(evt) + id, file) + Put(apps, PathOf(evt) + ".Current", file);
			}
		}
		written += Put(schemes, "Names\\" + id, SoundSets.LabelOf(choice));
		if (active != id)
		{
			schemes.SetValue("", id);
			written++;
		}
		Clean(schemes, apps, events, id);
		if (written + mended > 0)
		{
			Logger.Log($"Sounds: {SoundSets.LabelOf(choice)} on ({written} written, {mended} mended).");
		}
	}

	private static void Revert()
	{
		using RegistryKey? schemes = Registry.CurrentUser.OpenSubKey(Root, writable: true);
		using RegistryKey? apps = schemes?.OpenSubKey("Apps", writable: true);
		if (schemes == null || apps == null)
		{
			return;
		}
		string[] events = Events(apps).ToArray();
		string active = Text(schemes, "");
		int written = 0, mended = Mend(apps, events, IsOurs(active));
		if (IsOurs(active))
		{
			Before before = ReadBefore();
			using (RegistryKey? there = schemes.OpenSubKey("Names\\" + before.Scheme))
			{
				if (there == null)
				{
					before = new Before();
				}
			}
			foreach (string evt in events)
			{
				string file = before.Current.TryGetValue(evt, out string? was) ? was : before.Current.Count > 0 ? "" : Text(apps, PathOf(evt) + before.Scheme);
				if (file.Length > 0 || Text(apps, PathOf(evt) + ".Current").Length > 0)
				{
					written += Put(apps, PathOf(evt) + ".Current", file);
				}
			}
			schemes.SetValue("", before.Scheme);
			written++;
		}
		Clean(schemes, apps, events, "");
		File.Delete(BeforePath);
		if (written + mended > 0)
		{
			Logger.Log($"Sounds: Windows' own again ({written} written, {mended} mended).");
		}
	}

	private static Before ReadBefore()
	{
		try
		{
			return File.Exists(BeforePath) ? JsonSerializer.Deserialize<Before>(File.ReadAllText(BeforePath)) ?? new Before() : new Before();
		}
		catch (Exception ex)
		{
			Logger.Log("Sounds: " + ex.Message);
			return new Before();
		}
	}

	// The launcher's schemes that are not on are taken out of Windows' list.
	private static void Clean(RegistryKey schemes, RegistryKey apps, string[] events, string but)
	{
		using RegistryKey? names = schemes.OpenSubKey("Names", writable: true);
		foreach (string id in (names?.GetSubKeyNames() ?? Array.Empty<string>()).Where(n => IsOurs(n) && !string.Equals(n, but, StringComparison.OrdinalIgnoreCase)))
		{
			foreach (string evt in events)
			{
				using RegistryKey? k = apps.OpenSubKey(evt.Replace('|', '\\'), writable: true);
				k?.DeleteSubKey(id, throwOnMissingSubKey: false);
			}
			names!.DeleteSubKey(id, throwOnMissingSubKey: false);
		}
	}

	private static int Mend(RegistryKey apps, string[] events, bool ours)
	{
		Dictionary<string, string> old = new Dictionary<string, string>();
		try
		{
			if (File.Exists(OldSnapshotPath))
			{
				old = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(OldSnapshotPath)) ?? old;
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Sounds: " + ex.Message);
		}
		int mended = 0;
		foreach (string evt in events)
		{
			using RegistryKey? k = apps.OpenSubKey(evt.Replace('|', '\\'), writable: true);
			foreach (string scheme in k?.GetSubKeyNames() ?? Array.Empty<string>())
			{
				if (IsOurs(scheme) || (ours && scheme == ".Current"))
				{
					continue;
				}
				string file = Text(k, scheme);
				if (!Is81(file))
				{
					continue;
				}
				string name = Path.GetFileName(file);
				string right = old.TryGetValue(evt, out string? was) && !Is81(was) ? was
					: !File.Exists(Path.Combine(MediaDir, name)) ? ""
					: scheme == ".Current" ? Path.Combine(MediaDir, name) : "%SystemRoot%\\media\\" + name;
				mended += Put(k!, scheme, right);
			}
		}
		File.Delete(OldSnapshotPath);
		return mended;
	}

	private static bool Is81(string file) => file.Length > 0 && Folders81.Any(f => file.StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase));
}
