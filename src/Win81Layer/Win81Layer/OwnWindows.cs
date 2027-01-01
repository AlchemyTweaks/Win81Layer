#nullable enable

using System.Collections.Concurrent;
using System.IO;

namespace Win81Layer;

// Windows of the launcher that the taskbar treats as those of a program: which program's button they share, and their name.
internal static class OwnWindows
{
	private static readonly ConcurrentDictionary<nint, (string Exe, string Name)> All = new ConcurrentDictionary<nint, (string, string)>();

	internal static readonly string Explorer = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.Windows), "explorer.exe");

	internal static readonly string TaskManager = Path.Combine(System.Environment.SystemDirectory, "Taskmgr.exe");

	// The Task Manager's pin and its place in Start and search: the launcher's own, when that is chosen.
	internal static bool TryTaskManager(string launchPath, string? arguments, bool asAdmin)
	{
		if (asAdmin || !string.IsNullOrWhiteSpace(arguments) || !SettingsStore.FastSnapshot.OwnTaskManager || !Path.GetFileNameWithoutExtension(launchPath.Trim().Trim('"')).Equals("taskmgr", System.StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		System.Windows.Application? app = System.Windows.Application.Current;
		if (app == null)
		{
			return false;
		}
		app.Dispatcher.BeginInvoke((System.Action)delegate { ActivityWindow.Show(); });
		return true;
	}

	// What Windows starts by a name and the launcher has a window of its own for.
	internal static bool TryOwn(string launchPath, string? arguments, bool asAdmin) => TryTaskManager(launchPath, arguments, asAdmin) || TryRun(launchPath, asAdmin) || TryAbout(launchPath, arguments, asAdmin) || string.IsNullOrWhiteSpace(arguments) && !asAdmin && TryControlPanel(launchPath) || OwnApps.TryProgram(launchPath, arguments, asAdmin) || string.IsNullOrWhiteSpace(arguments) && !asAdmin && OwnApps.TryFile(launchPath.Trim().Trim('"'));

	// The Control Panel as the desktop, Start, search and Run name it.
	internal static bool IsControlPanel(string launchPath)
	{
		string p = launchPath.Trim().Trim('"');
		return Named(p, "control") || p.EndsWith("Microsoft.Windows.ControlPanel", System.StringComparison.OrdinalIgnoreCase)
			|| p.EndsWith("::{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}", System.StringComparison.OrdinalIgnoreCase) || p.EndsWith("::{26EE0668-A00A-44D7-9371-BEB064C98683}", System.StringComparison.OrdinalIgnoreCase);
	}

	internal static bool TryControlPanel(string launchPath)
	{
		if (!SettingsStore.FastSnapshot.OwnControlPanel || !IsControlPanel(launchPath) || System.Windows.Application.Current is not App app)
		{
			return false;
		}
		app.Dispatcher.BeginInvoke((System.Action)delegate { app.OpenPcSettings("tools"); });
		return true;
	}

	private static bool TryAbout(string launchPath, string? arguments, bool asAdmin)
	{
		if (asAdmin || !string.IsNullOrWhiteSpace(arguments) || !SettingsStore.FastSnapshot.OwnAbout || !Named(launchPath, "winver") || System.Windows.Application.Current is not { } app)
		{
			return false;
		}
		app.Dispatcher.BeginInvoke((System.Action)WinverWindow.Open);
		return true;
	}

	// "winver", "winver.exe", or that file in Windows' own folder.
	internal static bool Named(string launchPath, string program)
	{
		try
		{
			string path = launchPath.Trim().Trim('"'), folder = Path.GetDirectoryName(path) ?? "";
			return Path.GetFileNameWithoutExtension(path).Equals(program, System.StringComparison.OrdinalIgnoreCase) && Path.GetExtension(path).ToLowerInvariant() is "" or ".exe" && (folder.Length == 0 || folder.StartsWith(System.Environment.GetFolderPath(System.Environment.SpecialFolder.Windows), System.StringComparison.OrdinalIgnoreCase));
		}
		catch
		{
			return false;
		}
	}

	// Windows' entry "Run" in Start and search.
	internal static bool TryRun(string launchPath, bool asAdmin)
	{
		if (asAdmin || !SettingsStore.FastSnapshot.OwnRun || !launchPath.EndsWith("Microsoft.Windows.Shell.RunDialog", System.StringComparison.OrdinalIgnoreCase) || System.Windows.Application.Current is not { } app)
		{
			return false;
		}
		app.Dispatcher.BeginInvoke((System.Action)RunWindow.Open);
		return true;
	}

	internal static void Put(nint window, string exe, string name) => All[window] = (exe, name);

	internal static void Gone(nint window) => All.TryRemove(window, out _);

	internal static bool Has(nint window) => All.ContainsKey(window);

	internal static string? Exe(nint window) => All.TryGetValue(window, out (string Exe, string Name) w) ? w.Exe : null;

	internal static string? Name(nint window) => All.TryGetValue(window, out (string Exe, string Name) w) ? w.Name : null;
}
