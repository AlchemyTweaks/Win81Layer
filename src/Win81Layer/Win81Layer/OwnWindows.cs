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

	internal static void Put(nint window, string exe, string name) => All[window] = (exe, name);

	internal static void Gone(nint window) => All.TryRemove(window, out _);

	internal static bool Has(nint window) => All.ContainsKey(window);

	internal static string? Exe(nint window) => All.TryGetValue(window, out (string Exe, string Name) w) ? w.Exe : null;

	internal static string? Name(nint window) => All.TryGetValue(window, out (string Exe, string Name) w) ? w.Name : null;
}
