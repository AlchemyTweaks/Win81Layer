#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace Win81Layer;

// Whether folders open in the launcher's own windows, and the way in from everywhere: Win+E, the pin of File Explorer, a folder
// in Start, "Open file location". What these windows cannot show goes to Windows' File Explorer, as before.
internal static class FileBrowser
{
	internal static bool? ForTest;

	internal static Action<string, string?>? QaShown;   // tests: what is asked for, and nothing opens

	internal static bool On => ForTest ?? Wanted(SettingsStore.FastSnapshot);

	// In the native profile Windows keeps its own, unless a style was chosen for files.
	internal static bool Wanted(AppSettings s) => s.OwnFiles && !(string.IsNullOrEmpty(s.FilesStyle) && ShellProfileManager.StandsBack(s));

	// null: where File Explorer would begin.
	internal static bool TryShow(string? path = null, string? selectPath = null)
	{
		if (!On)
		{
			return false;
		}
		string? place = FilePlace.Of(path ?? Beginning(), out string? file);
		if (place == null)
		{
			return false;
		}
		return Show(place, selectPath ?? file, path != null);
	}

	// Asked for by name from outside the launcher (FilesOnly): a folder's path, or Windows' name of This PC or the bin.
	// `shown`: with the window it came into, on the UI thread.
	internal static bool TryShowNamed(string name, Action<nint>? shown = null) => On && name.Length > 0 && FilePlace.Of(name, out string? file) is string place && Show(place, file, true, shown);

	// The choice of Windows itself, "Open File Explorer to".
	private static string? Beginning()
	{
		if (FilesKept.Get("begin") is string own)
		{
			return FileKnown.All.FirstOrDefault(k => k.Role == own).Path;
		}
		try
		{
			using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced");
			return key?.GetValue("LaunchTo") is 3 ? FileKnown.ById(new Guid("374DE290-123F-4565-9164-39C4925E467B")) : null;
		}
		catch
		{
			return null;
		}
	}

	// named: this very folder was asked for (it may come as a tab); else a new window, as Win+E gives one.
	private static bool Show(string place, string? pick, bool named, Action<nint>? shown = null)
	{
		if (QaShown is { } ask)
		{
			ask(place, pick);
			return true;
		}
		Dispatcher? ui = Application.Current?.Dispatcher;
		if (ui == null)
		{
			return false;
		}
		if (ui.CheckAccess())
		{
			return Now(place, pick, named, shown);
		}
		ui.BeginInvoke(DispatcherPriority.Input, (Action)delegate
		{
			if (!Now(place, pick, named, shown))
			{
				InWindows(place, pick);
			}
		});
		return true;
	}

	private static bool Now(string place, string? pick, bool named, Action<nint>? shown)
	{
		try
		{
			FilesWindow? w = named ? FilesWindow.Bring(place, pick) : FilesWindow.Open(place, pick);
			if (w != null)
			{
				shown?.Invoke(w.Handle);
			}
			return w != null;
		}
		catch (Exception ex)
		{
			Logger.Log("Files: " + ex);
			return false;
		}
	}

	// A folder, or the folder a file is in with the file chosen.
	internal static bool TryShowLocation(string path)
	{
		if (!On || string.IsNullOrWhiteSpace(path))
		{
			return false;
		}
		try
		{
			if (Directory.Exists(path) && Path.GetDirectoryName(path.TrimEnd('\\')) is not { Length: > 0 })
			{
				return Show(path, null, true);
			}
			return (File.Exists(path) || Directory.Exists(path)) && Path.GetDirectoryName(path.TrimEnd('\\')) is { Length: > 0 } parent && Show(parent, path, true);
		}
		catch
		{
			return false;
		}
	}

	// A folder that is opened from anywhere in the launcher. On a worker: a far drive may take its time to answer.
	internal static bool TryOpenFolder(string path)
	{
		try
		{
			return On && Path.IsPathFullyQualified(path) && Directory.Exists(path) && Show(Path.GetFullPath(path), null, true);
		}
		catch
		{
			return false;
		}
	}

	// File Explorer by the name Windows has for it among its apps: so are its pin, its tile and its place in lists kept.
	internal static bool IsExplorerApp(string? launchPath)
	{
		string t = (launchPath ?? "").Trim().Trim('"');
		return (t.StartsWith(AppLauncher.AppsFolderPrefix, StringComparison.OrdinalIgnoreCase) ? t.Substring(AppLauncher.AppsFolderPrefix.Length) : t).Equals(AppLauncher.ExplorerId, StringComparison.OrdinalIgnoreCase);
	}

	internal static bool TryHandleExplorerLaunch(string launchPath, string? arguments, bool asAdmin)
	{
		if (asAdmin || !On || string.IsNullOrWhiteSpace(launchPath))
		{
			return false;
		}
		string file;
		try
		{
			file = Path.GetFileName(Environment.ExpandEnvironmentVariables(launchPath.Trim().Trim('"')));
		}
		catch
		{
			return false;
		}
		if (IsExplorerApp(launchPath) && string.IsNullOrWhiteSpace(arguments))
		{
			return TryShow();
		}
		if (!file.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase))
		{
			return TryOpenFolder(launchPath.Trim().Trim('"'));
		}
		string raw = (arguments ?? "").Trim();
		if (raw.StartsWith("/select,", StringComparison.OrdinalIgnoreCase))
		{
			return TryShowLocation(raw.Substring(8).Trim().Trim('"'));
		}
		if (raw.StartsWith("/e,", StringComparison.OrdinalIgnoreCase))
		{
			raw = raw.Substring(3).Trim();
		}
		raw = raw.Trim('"');
		return raw.Length == 0 ? TryShow() : TryShow(raw);   // (what is not a folder, such as shell:AppsFolder, stays with Windows)
	}

	// The same place in Windows' own File Explorer.
	internal static void InWindows(string place, string? pick)
	{
		ShellLaunch.Run(delegate
		{
			if (pick != null && (File.Exists(pick) || Directory.Exists(pick)))
			{
				FileShell.RevealInWindows(pick);
				return;
			}
			string what = place == FilePlace.Computer ? "shell:MyComputerFolder" : place == FilePlace.Bin ? "shell:RecycleBinFolder" : "\"" + place + "\"";
			Process.Start(new ProcessStartInfo(OwnWindows.Explorer, what) { UseShellExecute = true })?.Dispose();
		});
	}
}
