#nullable enable

using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Win81Layer;

// What the Slack card says when no message waits: whether Slack runs, what its window's title tells, whether Windows lets it
// speak, and when it last did. All of it is seen from outside, on this PC; Slack itself is not asked.
internal sealed record WidgetPulse(string? App, bool Runs, string Window, bool Quiet, DateTime? Last)
{
	private const string Classic = "com.squirrel.slack.slack";   // the one that does not come from the Store

	private static WidgetPulse? _now;

	private static long _at = -60000L;

	private static bool _busy;

	internal static WidgetPulse? Qa;

	// The last look; a new one is taken in the background, at most every four seconds.
	internal static WidgetPulse? Now()
	{
		if (!SettingsStore.ReadOnlyDiagnostics && !_busy && Environment.TickCount64 - _at >= 4000L)
		{
			_busy = true;
			Look();
		}
		return _now;
	}

	private static async void Look()
	{
		try
		{
			WidgetPulse seen = await Task.Run(See);
			if (seen != _now)
			{
				_now = seen;
				Widgets.Refresh("slack");
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Widgets: Slack: " + ex.GetType().Name);
		}
		finally
		{
			_at = Environment.TickCount64;
			_busy = false;
		}
	}

	private static WidgetPulse See()
	{
		string? app = AppLauncher.PackagedApp("Slack");
		Process[] own = Process.GetProcessesByName("slack");
		string window = "";
		foreach (Process p in own)
		{
			try { window = window.Length > 0 ? window : p.MainWindowTitle; }
			catch (InvalidOperationException) { }   // it has just ended
			p.Dispose();
		}
		(bool quiet, DateTime? last) = Told(app ?? Classic);
		return new WidgetPulse(app ?? (own.Length > 0 ? Classic : null), own.Length > 0, window, quiet, last);
	}

	private static (bool Quiet, DateTime? Last) Told(string app)
	{
		const string root = "Software\\Microsoft\\Windows\\CurrentVersion\\";
		using RegistryKey? all = Registry.CurrentUser.OpenSubKey(root + "PushNotifications"), own = Registry.CurrentUser.OpenSubKey(root + "Notifications\\Settings\\" + app);
		DateTime? last = own?.GetValue("LastNotificationAddedTime") is long t && t > 0L && t < DateTime.UtcNow.AddDays(1.0).ToFileTimeUtc() ? DateTime.FromFileTime(t) : null;
		return (all?.GetValue("ToastEnabled") is 0 || own?.GetValue("Enabled") is 0, last);
	}

	// "general (Channel) - Acme - 3 new items - Slack": the workspace, and how much is new in it.
	internal static (int New, string Space) Heard(string window)
	{
		string[] parts = window.Split(" - ", StringSplitOptions.TrimEntries);
		int fresh = 0;
		string space = "";
		if (parts.Length > 2 && parts[^1] == "Slack")
		{
			foreach (string p in parts[1..^1])
			{
				string[] words = p.Split(' ');
				if (words.Length == 3 && words[1] == "new" && int.TryParse(words[0], NumberStyles.None, CultureInfo.InvariantCulture, out int n))
				{
					fresh = n;
				}
				else
				{
					space = p;
				}
			}
		}
		return (fresh, space);
	}

	internal WidgetLines Say(DateTime now)
	{
		string last = Last is DateTime t ? " The last one came " + Day(t, now) + "." : "";
		if (Quiet)
		{
			return WidgetLines.Say("Slack's notifications are off", "Without them no message can show here.", "Turn on", "ms-settings:notifications");
		}
		if (!Runs)
		{
			return App != null ? WidgetLines.Say("Slack is closed", "Messages only come while it runs." + last, "Open Slack", "app:" + App)
				: WidgetLines.Say("Slack is not open", "Messages show here when it tells Windows about them.", "Open in the browser", "https://app.slack.com/client");
		}
		(int fresh, string space) = Heard(Window);
		return fresh > 0 ? WidgetLines.Say(fresh == 1 ? "1 new item" : fresh + " new items", space.Length > 0 ? "in " + space : "", "Open Slack", "app:" + App)
			: WidgetLines.Say("You are all caught up", (space.Length > 0 ? "New messages in " + space + " show here." : "New messages show here.") + last, "Open Slack", "app:" + App);
	}

	internal static string Day(DateTime t, DateTime now) => t.Date == now.Date ? "today at " + t.ToString("HH:mm", CultureInfo.InvariantCulture)
		: t.Date == now.Date.AddDays(-1.0) ? "yesterday at " + t.ToString("HH:mm", CultureInfo.InvariantCulture)
		: "on " + t.ToString(t.Year == now.Year ? "d MMMM" : "d MMMM yyyy", CultureInfo.InvariantCulture);
}
