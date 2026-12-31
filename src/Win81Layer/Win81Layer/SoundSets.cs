#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Win81Layer;

// Sounds of the user's own. A folder with .wav files, put into the folder mods\sounds, is offered in "Sounds" by its
// name. An event the set has no file for keeps Windows' own sound. SoundScheme puts the choice on.
internal static class SoundSets
{
	internal const string Win81 = "81", Own = "set-";

	internal static string FolderPath => Path.Combine(Mods.TestFolder ?? Mods.Folder, "sounds");

	// What a file may be called for each of Windows' events, without the ending: a plain name first, then what a Mac calls
	// its own. The first name that is there wins.
	private static readonly Dictionary<string, string[]> Known = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
	{
		[".Default|.Default"] = new[] { "beep", "tink" },
		[".Default|SystemAsterisk"] = new[] { "information", "beep", "tink" },
		[".Default|SystemExclamation"] = new[] { "warning", "funk" },
		[".Default|SystemHand"] = new[] { "error", "basso" },
		[".Default|SystemNotification"] = new[] { "notification", "glass" },
		[".Default|Notification.Default"] = new[] { "notification", "glass" },
		[".Default|Notification.IM"] = new[] { "message", "ping" },
		[".Default|Notification.SMS"] = new[] { "message", "ping" },
		[".Default|MessageNudge"] = new[] { "nudge", "pop" },
		[".Default|Notification.Mail"] = new[] { "mail", "new-mail" },
		[".Default|MailBeep"] = new[] { "mail", "new-mail" },
		[".Default|Notification.Reminder"] = new[] { "reminder", "hero" },
		[".Default|DeviceConnect"] = new[] { "device-on", "volume_mount" },
		[".Default|DeviceDisconnect"] = new[] { "device-off", "volume_unmount" },
		[".Default|DeviceFail"] = new[] { "device-fail", "error", "basso" },
		[".Default|LowBatteryAlarm"] = new[] { "battery-low", "sosumi" },
		[".Default|CriticalBatteryAlarm"] = new[] { "battery-critical", "basso" },
		[".Default|WindowsUAC"] = new[] { "permission", "purr" },
		["Explorer|EmptyRecycleBin"] = new[] { "empty-bin", "empty_trash" }
	};

	private static bool IsName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 60 && name == name.Trim() && !name.EndsWith('.') && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

	// The chosen set, or null: also when its folder is gone.
	private static string? Active(AppSettings s) => IsName(s.SoundSet) && Directory.Exists(Path.Combine(FolderPath, s.SoundSet)) ? s.SoundSet : null;

	internal static string[] Names()
	{
		try
		{
			return Directory.Exists(FolderPath)
				? Directory.EnumerateDirectories(FolderPath).Select(d => Path.GetFileName(d)).Where(n => IsName(n) && Known.Keys.Any(e => FileOf(n, e) != null))
					.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).Take(12).ToArray()
				: Array.Empty<string>();
		}
		catch (Exception ex)
		{
			Logger.Log("Sounds: " + ex.Message);
			return Array.Empty<string>();
		}
	}

	// ----- the choice: "" Windows' own sounds, "81" those of Windows 8.1, or a set

	internal static string Choice(AppSettings s) => Active(s) is string set ? Own + set : s.UseWin81Sounds && SoundScheme.Has81 ? Win81 : "";

	internal static (string Id, string Label)[] Choices() => new[] { ("", "Original") }.Concat(SoundScheme.Has81 ? new[] { (Win81, "Windows 8.1") } : Array.Empty<(string, string)>())
		.Concat(Names().Select(n => (Own + n, n))).ToArray();

	internal static string LabelOf(string choice) => choice == Win81 ? "Windows 8.1" : choice.StartsWith(Own, StringComparison.Ordinal) ? choice.Substring(Own.Length) : "Original";

	internal static void Choose(string id)
	{
		Save(id);
		SettingsWorld.Current.ApplySounds();
	}

	private static void Save(string id) => SettingsStore.Update(delegate(AppSettings x)
	{
		x.SoundSet = id.StartsWith(Own, StringComparison.Ordinal) ? id.Substring(Own.Length) : "";
		x.UseWin81Sounds = id == Win81;
	});

	// The id for a name as it is typed: "original", "81" or a set there is. Null: there is none of that name.
	internal static string? IdOf(string? name) => string.Equals(name, "original", StringComparison.OrdinalIgnoreCase) ? "" : name == Win81 ? Win81
		: Names().FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) is string set ? Own + set : null;

	// --sound-set <name>: from another process; the running shell is told.
	internal static void ChooseFromOutside(string? name)
	{
		Save(IdOf(name) ?? throw new ArgumentException("--sound-set requires original, 81 or one of: " + string.Join(", ", Names())));
		SoundScheme.Sync(SettingsStore.Load());
		ShellProfileChangeSignal.Set();
		Logger.Log("Sounds: " + name + ", chosen by command.");
	}

	// For the macOS style: the user's own Apple set when there is one, otherwise Windows' own sounds.
	internal static string ForMac() => Names().FirstOrDefault(n => n.StartsWith("Apple", StringComparison.OrdinalIgnoreCase) || n.StartsWith("mac", StringComparison.OrdinalIgnoreCase)) ?? "";

	// The file of a set for one of Windows' events ("app|event"). Null: the set has none.
	internal static string? FileOf(string set, string evt) => Known.TryGetValue(evt, out string[]? names) ? names.Select(n => Path.Combine(FolderPath, set, n + ".wav")).FirstOrDefault(File.Exists) : null;

	internal static void OpenFolder()
	{
		try
		{
			Directory.CreateDirectory(FolderPath);
			System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(FolderPath) { UseShellExecute = true })?.Dispose();
		}
		catch (Exception ex)
		{
			Logger.Log("Sounds: " + ex.Message);
		}
	}

	// The sound of a notification as it is now.
	internal static void Ring() => Play(Active(SettingsStore.FastSnapshot) is string own ? Own + own : "");

	// The sound of a notification as the choice has it, once: so a choice is heard.
	internal static void Play(string choice)
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		Task.Run(delegate
		{
			try
			{
				string? wav = SoundScheme.FileFor(choice, ".Default|Notification.Default");
				if (wav != null && File.Exists(wav))
				{
					using System.Media.SoundPlayer p = new System.Media.SoundPlayer(wav);
					p.PlaySync();
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Sounds: " + ex.Message);
			}
		});
	}
}
