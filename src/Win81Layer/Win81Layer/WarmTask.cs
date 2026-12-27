#nullable enable

using System;
using System.IO;
using System.Text;

namespace Win81Layer;

// The third scheduled task, "Win81Layer Warm": runs WarmStart when Windows starts, before the sign-in screen is even done. It
// runs as the user with no password kept (S4U) and with least rights, which only an administrator may register: where that is
// refused nothing else changes and a sign-in goes as it always did. The arguments end in --bootcovertest on purpose: a build
// from before --warm, put back over this one, takes that switch with no folder after it, does nothing and exits.
internal static class WarmTask
{
	internal const string TaskName = "Win81Layer Warm";

	internal const string TaskSchemaMarker = "Win81Layer-WarmTask-2026.12.27-v1";

	internal const string Arguments = WarmStart.Switch + " --bootcovertest";

	// Follows "Start at sign-in". Spawns schtasks.exe: never on the UI thread. Called by BootCoverTask.Sync, behind its guards.
	internal static bool Sync(bool wanted)
	{
		SettingsGuard.ThrowIfReadOnly("warm task");
		string? xml = BootCoverTask.CurrentDefinition(TaskName);
		if (!wanted)
		{
			return xml == null || BootCoverTask.Run("/Delete", "/TN", TaskName, "/F") == 0;
		}
		if (xml != null && IsCanonicalXml(xml, LogonTask.CanonicalExe))
		{
			return true;
		}
		string tmp = Path.Combine(Path.GetTempPath(), "win81layer_warm.xml");
		File.WriteAllText(tmp, BuildXml(BootCoverTask.CurrentUser(), LogonTask.CanonicalExe), Encoding.Unicode);
		int rc = BootCoverTask.Run("/Create", "/TN", TaskName, "/XML", tmp, "/F");
		try
		{
			File.Delete(tmp);
		}
		catch
		{
		}
		Logger.Log($"Warm task ensured, rc={rc}");
		return rc == 0;
	}

	internal static bool IsCanonicalXml(string xml, string exe)
	{
		try
		{
			return string.Equals(BootCoverTask.ElementValue(xml, "Command"), exe, StringComparison.OrdinalIgnoreCase)
				&& string.Equals(BootCoverTask.ElementValue(xml, "Arguments"), Arguments, StringComparison.Ordinal)
				&& string.Equals(BootCoverTask.ElementValue(xml, "LogonType"), "S4U", StringComparison.OrdinalIgnoreCase)
				&& !xml.Contains("HighestAvailable", StringComparison.Ordinal)
				&& xml.Contains("<BootTrigger", StringComparison.Ordinal)
				&& !xml.Contains("<LogonTrigger", StringComparison.Ordinal)
				&& xml.Contains(TaskSchemaMarker, StringComparison.Ordinal);
		}
		catch
		{
			return false;
		}
	}

	// Priority 4: the normal class with normal disk priority (the default of 7 would read behind everything else).
	internal static string BuildXml(string user, string exe)
	{
		string escapedUser = System.Security.SecurityElement.Escape(user) ?? string.Empty;
		string escapedExe = System.Security.SecurityElement.Escape(exe) ?? string.Empty;
		return $"<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\n  <RegistrationInfo><Description>{TaskSchemaMarker}: reads the launcher's files into memory while Windows starts, ends by itself</Description></RegistrationInfo>\n  <Triggers><BootTrigger><Enabled>true</Enabled></BootTrigger></Triggers>\n  <Principals><Principal id=\"Author\"><UserId>{escapedUser}</UserId><LogonType>S4U</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>\n  <Settings>\n    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\n    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\n    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\n    <AllowHardTerminate>true</AllowHardTerminate>\n    <StartWhenAvailable>false</StartWhenAvailable>\n    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\n    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>\n    <AllowStartOnDemand>true</AllowStartOnDemand>\n    <Enabled>true</Enabled><Hidden>false</Hidden><RunOnlyIfIdle>false</RunOnlyIfIdle><WakeToRun>false</WakeToRun>\n    <ExecutionTimeLimit>PT1M</ExecutionTimeLimit><Priority>4</Priority>\n  </Settings>\n  <Actions Context=\"Author\"><Exec><Command>{escapedExe}</Command><Arguments>{Arguments}</Arguments></Exec></Actions>\n</Task>";
	}
}
