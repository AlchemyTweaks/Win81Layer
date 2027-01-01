#nullable enable

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Threading;
using System.Windows;

namespace Win81Layer;

// "--tool policy|registry|Services [where]": one window of the launcher in a process of its own, with administrator rights, on the
// user's own click. Where Windows asks before it gives such rights, the launcher itself does not have them, and what these windows
// change for the whole PC is refused. The process shows its window, writes none of the launcher's settings and ends with it.
internal static class ToolRun
{
	internal const string Switch = "--tool", Policy = "policy", Registry = "registry", Services = "Services", Svc = "svc", Tsk = "tsk", Auto = "auto";

	internal static bool On { get; private set; }

	private const string From = "--for=";

	// The one whose desktop this is, when the window runs in another account: on a standard account Windows asks for the password of an
	// administrator, and HKEY_CURRENT_USER, the startup folder and the folders for data are then that person's. Null: it is the same account.
	internal static SecurityIdentifier? For { get; private set; }

	// "DESKTOP\Maria", or the number when Windows has no name for it.
	internal static string NameOf(SecurityIdentifier who)
	{
		try
		{
			return who.Translate(typeof(NTAccount)).Value;
		}
		catch (Exception)
		{
			return who.Value;
		}
	}

	internal static SecurityIdentifier? Other(string? said, SecurityIdentifier? own)
	{
		try
		{
			return said != null && own != null && said.StartsWith(From, StringComparison.Ordinal) && new SecurityIdentifier(said.Substring(From.Length)) is { } who && who.IsAccountSid() && who != own ? who : null;
		}
		catch (ArgumentException)
		{
			return null;
		}
	}

	private static SecurityIdentifier? Own
	{
		get
		{
			using WindowsIdentity me = WindowsIdentity.GetCurrent();
			return me.User;
		}
	}

	// A process that changes nothing: a test, and not one of these.
	internal static bool Testing => SettingsStore.ReadOnlyDiagnostics && !On && !VmDiagnostics.Running;

	internal static bool CanRise => QaCanRise ?? (!On && !SettingsStore.ReadOnlyDiagnostics && !InteractiveProcessLauncher.Elevated);

	internal static bool? QaCanRise;

	// From Main, before the application's resources read the settings.
	internal static bool Asked(string[] args)
	{
		if (args.Length < 2 || args[0] != Switch)
		{
			return false;
		}
		SettingsStore.ReadOnlyDiagnostics = true;
		For = Other(args[^1], Own);
		Mark();
		return On = true;
	}

	internal const string Sign = "Local\\AlchemyTool.";

	private static Mutex? _sign;

	// Said first by everything that has the launcher's name and is not a shell: the helpers, the rescue page, these windows.
	internal static void Mark() => _sign ??= new Mutex(false, Sign + Environment.ProcessId);

	// Such a process has the launcher's name and is not a shell: the supervisor neither counts it nor ends it.
	internal static bool Is(int process)
	{
		try
		{
			if (!Mutex.TryOpenExisting(Sign + process, out Mutex? m))
			{
				return false;
			}
			m.Dispose();
			return true;
		}
		catch (UnauthorizedAccessException)
		{
			return true;   // it is there, and has more rights than this one
		}
		catch (Exception)
		{
			return false;
		}
	}

	internal static void Start(Application app, string[] args)
	{
		app.ShutdownMode = ShutdownMode.OnLastWindowClose;
		try { ShellTheme.Initialize(); ShellTheme.ApplyResourceTokens(); } catch (Exception) { }
		string? where = args.Length > 2 && !args[2].StartsWith(From, StringComparison.Ordinal) ? args[2] : null;
		switch (args[1])
		{
			case Policy: PolWindow.Open(where); break;
			case Registry: RegWindow.Open(where); break;
			case Services: ActivityWindow.Show(Services); break;
			case Svc: SvcWindow.Open(where); break;
			case Tsk: TskWindow.Open(where); break;
			case Auto: ActivityWindow.Show(AutoPage.Title); break;
			default: app.Shutdown(2); break;
		}
	}

	// True: the other window is on its way, this one can go. False: the user said no to Windows, or it did not start.
	internal static bool Rise(string tool, string? where = null)
	{
		try
		{
			ProcessStartInfo p = new ProcessStartInfo(ProgramFile.Here) { UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory };
			p.ArgumentList.Add(Switch);
			p.ArgumentList.Add(tool);
			if (!string.IsNullOrEmpty(where))
			{
				p.ArgumentList.Add(where);
			}
			if (Own is { } me)
			{
				p.ArgumentList.Add(From + me.Value);
			}
			using Process? _ = Process.Start(p);
			return true;
		}
		catch (Win32Exception ex)
		{
			Logger.Log("As administrator, " + tool + ": " + ex.Message);
			return false;
		}
	}
}
