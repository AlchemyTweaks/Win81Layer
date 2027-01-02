#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Win81Layer;

// --put-all-back <report>: everything the shell has changed in Windows for this user goes back to what was there before, each
// part from the note the shell kept when it changed it. For the uninstaller, with the shell itself stopped. The user's own
// settings of the shell stay in their file: whoever installs it again finds it as it was.
internal static class PutAllBack
{
	internal const string Switch = "--put-all-back";

	private const int DefenderMs = 20000;

	internal static bool Run(string report)
	{
		SettingsGuard.ThrowIfReadOnly("everything the shell changed");
		List<string> said = new List<string>();
		bool good = true;
		void Step(string what, Func<string> how)
		{
			try
			{
				string note = how();
				said.Add("ok    " + what + (note.Length > 0 ? ": " + note : ""));
			}
			catch (Exception ex)
			{
				good = false;
				said.Add("ERROR " + what + ": " + ex.Message);
				Logger.Log("Putting back, " + what + ": " + ex);
			}
		}
		Dictionary<string, byte[]> kept = Files().Where(File.Exists).ToDictionary(f => f, File.ReadAllBytes);
		AppSettings plain = SettingsStore.Load();
		plain.IconSet = "";
		plain.IconDesktopFolders = false;
		plain.SoundSet = "";
		PointerScheme.SetChoice(plain, PointerScheme.WindowsChoice);
		Step("pointers", () => PointerScheme.ApplyBlocking(plain, "the shell is leaving").Message);
		Step("season and dark rest", () => SeasonalTheme.ApplyBlocking(SeasonalTheme.Normal) is { Success: false } r ? throw new InvalidOperationException(r.Message) : "");
		Step("sounds", () => { SoundScheme.Sync(plain); return ""; });
		Step("folders open in File Explorer", () => { bool had = FilesOnly.Registered; FilesOnly.Remove(); return had ? "Windows' own" : "never changed"; });
		Step("icons", () => { SystemIcons81.Restore(); return ""; });
		Step("colours of windows", () => DesktopComposition.PutColoursBack() ? "Windows' own" : "never changed");
		Step("title bars of other programs", () => OtherFrames.PutBack() is int n and > 0 ? n + " windows as Windows has them" : "never changed");
		Step("file dialogs of other programs", () => PickerMark.PutBack(all: true) is int n and > 0 ? n + " seen again" : "none was hidden");
		Step("frame on the desktop", () => DesktopFrame.PutBack() ? "as it was" : "never changed");
		Step("bar of arrangements at the top", () => { bool had = SnapNative.Changed; SnapNative.Follow(false); return SnapNative.Changed ? throw new InvalidOperationException("the setting of Windows could not be written") : had ? "Windows' own" : "never changed"; });
		Step("notifications", () =>
		{
			int n = NoticesSwitch.Back();
			NativeBanner.RestoreLegacySuppression();
			NoticesSwitch.Forget();
			return n > 0 ? n + " programs as Windows had them" : "Windows' own";
		});
		Step("light of the screens", () => { ScreenLight.Recover(on: false); return ""; });
		Step("Windows' own parts", () => { NativeShell.ResumeAll(); return ""; });
		Step("rescue shortcut", () => { bool had = File.Exists(Rescue.ShortcutPath); Rescue.KeepShortcut(false); return had ? "gone" : "never made"; });
		Step("desktop picture", () =>
		{
			bool had = OwnArt.CanPutBack;
			string no = had ? OwnArt.PutBack() : "";
			return no.Length > 0 ? throw new InvalidOperationException(no) : had ? "your own" : "never changed";
		});
		Step("free area of the screens", () => { TaskbarWorkArea.Restore(); return ""; });
		Step("Windows' taskbar", () => { AppBar.ShowNativeTaskbar(); return ""; });
		Step("Windows' memory savers", () =>
		{
			string before = SettingsStore.Load().MemorySaversBefore;
			return string.IsNullOrEmpty(before) ? "never changed" : MemorySavers.Run(new[] { MemorySavers.Switch, "off", before }) == 0 ? "as before" : throw new InvalidOperationException("administrator rights are needed");
		});
		Step("Notes in the place of Notepad", () => { bool had = OwnNotepad.IsSet; return OwnNotepad.PutBack() ? had ? "Windows' own" : "never changed" : throw new InvalidOperationException("administrator rights are needed"); });
		Step("Notepad and calculator of other programs", () => { bool had = OwnOutside.IsSet; OwnOutside.Forget(); return had ? "Windows' own" : "never changed"; });
		Step("for programs of the administrator", ElevatedToo.Remove);
		Step("start with Windows", () =>
		{
			Autostart.SetEnabled(false);
			bool all = LogonTask.SetEnabled(false) & BootCoverTask.Remove() & WarmTask.Sync(false);
			return all ? "" : throw new InvalidOperationException("a task is still there (administrator rights are needed)");
		});
		foreach ((string file, byte[] was) in kept)
		{
			try
			{
				File.WriteAllBytes(file, was);
			}
			catch (Exception ex)
			{
				said.Add("note  " + Path.GetFileName(file) + ": " + ex.Message);
			}
		}
		Step("left out of Defender's checks", () => Defender(DefenderMs));   // (last: it may be waited for)
		AppsKept.Write();   // (what is no longer noted: this process ends before that is written by itself)
		said.Insert(0, good ? "everything is back" : "not everything is back");
		File.WriteAllLines(report, said);
		return good;
	}

	// Not waited for without an end: Defender may not answer at all, and the report has to be written.
	internal static string Defender(int ms)
	{
		if (Defend.Ours.Length + Defend.Maybe.Length == 0)
		{
			return "never changed";
		}
		Task<string> asked = Task.Run(Defend.PutBack);
		return Task.WaitAny(new Task[] { asked }, ms) == 0 ? asked.GetAwaiter().GetResult() : throw new InvalidOperationException("Defender does not answer: " + string.Join(", ", Defend.Ours.Concat(Defend.Maybe)));
	}

	// What the steps would change of the user's own choices.
	private static IEnumerable<string> Files()
	{
		string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer");
		yield return Path.Combine(home, "settings.json");
	}
}
