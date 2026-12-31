#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;

namespace Win81Layer;

// The second scheduled task: "Win81Layer Boot" starts Win81Boot.exe at sign-in, next to and independent of "Win81Layer Logon"
// (which is not touched in any way, so with the stub missing or failing a boot goes as it always did). Modelled on LogonTask,
// schtasks /XML only: the PowerShell task cmdlets fail on this principal.
internal static class BootCoverTask
{
	internal const string TaskName = "Win81Layer Boot";

	internal const string TaskSchemaMarker = "Win81Layer-BootTask-2026.11.04-v1";

	internal static string LauncherDir => Path.GetDirectoryName(LogonTask.CanonicalExe)!;

	internal static string StubExe => Path.Combine(LauncherDir, BootCover.StubFileName);

	// Registers or removes the task to match the setting. Spawns schtasks.exe: never on the UI thread. A run from anywhere but
	// the canonical folder (a development build) changes nothing.
	internal static bool Sync()
	{
		SettingsGuard.ThrowIfReadOnly("boot task");
		if (!string.Equals(Environment.ProcessPath, LogonTask.CanonicalExe, StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		AppSettings s = SettingsStore.Load();
		try
		{
			WarmTask.Sync(s.RunFirstTask && s.TaskbarEnabled);
		}
		catch (Exception ex)
		{
			Logger.Log("Warm task: " + ex.Message);
		}
		bool stubThere = File.Exists(StubExe);
		if (s.BootCover && s.RunFirstTask && s.TaskbarEnabled && stubThere)
		{
			return IsCanonical() || Create();
		}
		if (Run("/Query", "/TN", TaskName) != 0)
		{
			return true;
		}
		if (!stubThere)
		{
			Logger.Log("[boot-cover] " + BootCover.StubFileName + " is missing: removing the boot task");
		}
		int rc = Run("/Delete", "/TN", TaskName, "/F");
		Logger.Log($"Boot task delete rc={rc}");
		return rc == 0;
	}

	// Takes the task away whatever the settings say.
	internal static bool Remove()
	{
		SettingsGuard.ThrowIfReadOnly("boot task");
		return Run("/Query", "/TN", TaskName) != 0 || Run("/Delete", "/TN", TaskName, "/F") == 0;
	}

	private static bool Create()
	{
		SettingsGuard.ThrowIfReadOnly("boot task");
		string tmp = Path.Combine(Path.GetTempPath(), "win81layer_boot.xml");
		File.WriteAllText(tmp, BuildXml(CurrentUser(), LauncherDir), Encoding.Unicode);
		int rc = Run("/Create", "/TN", TaskName, "/XML", tmp, "/F");
		try
		{
			File.Delete(tmp);
		}
		catch
		{
		}
		Logger.Log($"Boot task ensured ({StubExe}), rc={rc}");
		return rc == 0;
	}

	internal static bool IsCanonical()
	{
		string? xml = CurrentDefinition(TaskName);
		return xml != null && IsCanonicalXml(xml, StubExe);
	}

	// The definition schtasks gives back (or BuildXml's own, which the test reads as text).
	internal static bool IsCanonicalXml(string xml, string stubExe)
	{
		try
		{
			return string.Equals(ElementValue(xml, "Command"), stubExe, StringComparison.OrdinalIgnoreCase)
				&& string.Equals(ElementValue(xml, "RunLevel"), "LeastPrivilege", StringComparison.OrdinalIgnoreCase)
				&& string.Equals(ElementValue(xml, "Priority"), "2", StringComparison.OrdinalIgnoreCase)
				&& string.IsNullOrWhiteSpace(ElementValue(xml, "Delay"))
				&& !xml.Contains("<BootTrigger", StringComparison.Ordinal)
				&& xml.Contains(TaskSchemaMarker, StringComparison.Ordinal);
		}
		catch
		{
			return false;
		}
	}

	internal static string CurrentUser()
	{
		try
		{
			return WindowsIdentity.GetCurrent().Name;
		}
		catch
		{
			return Environment.UserDomainName + "\\" + Environment.UserName;
		}
	}

	// Logon only (a cover has nothing to do before there is a desktop), LeastPrivilege so the stub shares the shell's
	// integrity on UAC systems, StartWhenAvailable off: a missed sign-in start must not show a cover minutes later. The time
	// limit is the outer backstop; the stub ends itself long before it.
	internal static string BuildXml(string user, string launcherDir)
	{
		string escapedUser = System.Security.SecurityElement.Escape(user) ?? string.Empty;
		string escapedDir = System.Security.SecurityElement.Escape(launcherDir) ?? string.Empty;
		string escapedExe = System.Security.SecurityElement.Escape(Path.Combine(launcherDir, BootCover.StubFileName)) ?? string.Empty;
		return $"<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\n  <RegistrationInfo><Description>{TaskSchemaMarker}: boot cover and preload, ends by itself</Description></RegistrationInfo>\n  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{escapedUser}</UserId></LogonTrigger></Triggers>\n  <Principals><Principal id=\"Author\"><UserId>{escapedUser}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>\n  <Settings>\n    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\n    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\n    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\n    <AllowHardTerminate>true</AllowHardTerminate>\n    <StartWhenAvailable>false</StartWhenAvailable>\n    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\n    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>\n    <AllowStartOnDemand>true</AllowStartOnDemand>\n    <Enabled>true</Enabled><Hidden>false</Hidden><RunOnlyIfIdle>false</RunOnlyIfIdle><WakeToRun>false</WakeToRun>\n    <ExecutionTimeLimit>PT2M</ExecutionTimeLimit><Priority>2</Priority>\n  </Settings>\n  <Actions Context=\"Author\"><Exec><Command>{escapedExe}</Command><WorkingDirectory>{escapedDir}</WorkingDirectory></Exec></Actions>\n</Task>";
	}

	internal static string? CurrentDefinition(string taskName)
	{
		SettingsGuard.ThrowIfReadOnly("boot task");
		try
		{
			ProcessStartInfo psi = new ProcessStartInfo("schtasks.exe")
			{
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true
			};
			foreach (string a in new[] { "/Query", "/TN", taskName, "/XML" })
			{
				psi.ArgumentList.Add(a);
			}
			using Process? p = Process.Start(psi);
			if (p == null)
			{
				return null;
			}
			string outp = p.StandardOutput.ReadToEnd();
			p.StandardError.ReadToEnd();
			p.WaitForExit(8000);
			return p.ExitCode == 0 ? outp : null;
		}
		catch
		{
			return null;
		}
	}

	internal static string? ElementValue(string xml, string localName)
	{
		XDocument document = XDocument.Parse(xml, LoadOptions.None);
		foreach (XElement element in document.Descendants())
		{
			if (element.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase))
			{
				return element.Value.Trim();
			}
		}
		return null;
	}

	internal static int Run(params string[] args)
	{
		SettingsGuard.ThrowIfReadOnly("boot task");
		ProcessStartInfo psi = new ProcessStartInfo("schtasks.exe")
		{
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true
		};
		foreach (string a in args)
		{
			psi.ArgumentList.Add(a);
		}
		using Process? p = Process.Start(psi);
		if (p == null)
		{
			return -1;
		}
		p.StandardOutput.ReadToEnd();
		p.StandardError.ReadToEnd();
		p.WaitForExit(8000);
		return p.HasExited ? p.ExitCode : -1;
	}
}
