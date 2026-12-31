#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Win81Layer;

// Windows makes memory go further by itself: it compresses what programs at rest hold, and keeps one copy of pages that are
// equal. The service SysMain does both. Many a "tweak" switches it off; here it can be seen and switched on again, and what
// there was before is kept so that it can be put back. Measured on a test machine with 3 GB, each time after a fresh start:
// 1823 and 2051 MB in use at rest with it, 2232 and 2315 MB without.
internal static class MemorySavers
{
	internal const string Switch = "--memory-savers";

	private const string Manager = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", Choices = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Superfetch";

	internal enum State { On, Off, AfterRestart, Ours }   // Ours: on, because it was switched on here

	internal static State? ForTest;

	internal static State Now
	{
		get
		{
			if (ForTest is State t)
			{
				return t;
			}
			bool set = Read(@"SYSTEM\CurrentControlSet\Services\SysMain", "Start", 2) != 4 && Read(Manager, "DisablePageCombining", 0) == 0;
			if (!set)
			{
				return State.Off;
			}
			Process[] p = Process.GetProcessesByName("Memory Compression");   // there since Windows started, where it compresses
			foreach (Process x in p)
			{
				x.Dispose();
			}
			return string.IsNullOrEmpty(SettingsStore.FastSnapshot.MemorySaversBefore) ? p.Length > 0 ? State.On : State.Off : p.Length > 0 ? State.Ours : State.AfterRestart;
		}
	}

	private static int Read(string key, string name, int or)
	{
		try
		{
			using RegistryKey? k = Registry.LocalMachine.OpenSubKey(key);
			return k?.GetValue(name) is int v ? v : or;
		}
		catch
		{
			return or;
		}
	}

	// What there is now, to be put back later as it was: how the service starts, the switch of the memory manager, and what
	// the service was told to do and not to do (-1: nothing is written there).
	private static string Note() => string.Join(";", Read(@"SYSTEM\CurrentControlSet\Services\SysMain", "Start", 2), Read(Manager, "DisablePageCombining", -1), Read(Choices, "AdminDisable", -1), Read(Choices, "AdminEnable", -1));

	// The user's own click. A process of its own does it, with the rights it needs; done: on the UI thread, whether it went well.
	internal static void Set(bool on, Action<bool> done)
	{
		SettingsGuard.ThrowIfReadOnly("Windows' memory savers");
		string before = on ? Note() : SettingsStore.FastSnapshot.MemorySaversBefore;
		System.Windows.Threading.Dispatcher ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
		Task.Run(delegate
		{
			bool good = false;
			try
			{
				ProcessStartInfo info = new ProcessStartInfo(Environment.ProcessPath!, $"{Switch} {(on ? "on" : "off")} {before}") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
				using Process? p = Process.Start(info);
				good = p != null && p.WaitForExit(60000) && p.ExitCode == 0;
			}
			catch (Exception ex)
			{
				Logger.Log("Memory savers (or cancelled): " + ex.Message);
			}
			ui.BeginInvoke((Action)delegate
			{
				if (good)
				{
					SettingsStore.Update(s => s.MemorySaversBefore = on ? before : "");
				}
				Logger.Log($"Windows' memory savers {(on ? "on" : "put back")}: {(good ? "done" : "not done")}");
				done(good);
			});
		});
	}

	// In the process of its own: "on", or "off" with the note of what there was.
	internal static int Run(string[] args)
	{
		try
		{
			bool on = args.Length > 1 && args[1] == "on";
			string[] was = (args.Length > 2 ? args[2] : "").Split(';');
			int[] v = new int[4];
			if (!on && (was.Length != 4 || !Enumerable.Range(0, 4).All(i => int.TryParse(was[i], out v[i]))))
			{
				return 2;
			}
			int start = on ? 2 : Math.Clamp(v[0], 2, 4);
			if (!on || Read(Manager, "DisablePageCombining", -1) > 0)
			{
				Write(Manager, "DisablePageCombining", on ? 0 : v[1]);
			}
			nint scm = OpenSCManagerW(null, null, 1u), s = scm == 0 ? 0 : OpenServiceW(scm, "SysMain", 0x0002u | 0x0010u | 0x0020u);
			if (s == 0)
			{
				return 3;
			}
			bool set = ChangeServiceConfigW(s, -1, start, -1, null, null, 0, null, null, null, null);
			if (!on)
			{
				// it keeps its own choices while it runs, so it rests while they are written
				int[] status = new int[7];
				ControlService(s, 1, status);
				for (int i = 0; i < 100 && QueryServiceStatus(s, status) && status[1] != 1; i++)
				{
					Thread.Sleep(100);
				}
				Write(Choices, "AdminDisable", v[2]);
				Write(Choices, "AdminEnable", v[3]);
			}
			if (start != 4)
			{
				StartServiceW(s, 0, 0);   // (it may run already)
			}
			CloseServiceHandle(s);
			CloseServiceHandle(scm);
			if (on)
			{
				TurnOn();
			}
			return set ? 0 : 4;
		}
		catch (Exception ex)
		{
			Logger.Log("Memory savers: " + ex.Message);
			return 1;
		}
	}

	private static void Write(string key, string name, int value)
	{
		using RegistryKey k = Registry.LocalMachine.OpenSubKey(key, writable: true) ?? throw new IOException(key);
		if (value < 0)
		{
			k.DeleteValue(name, throwOnMissingValue: false);
		}
		else
		{
			k.SetValue(name, value, RegistryValueKind.DWord);
		}
	}

	// Windows' own command for it.
	private static void TurnOn()
	{
		ProcessStartInfo info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -NonInteractive -Command \"Enable-MMAgent -MemoryCompression; Enable-MMAgent -PageCombining\"") { UseShellExecute = false, CreateNoWindow = true };
		using Process? p = Process.Start(info);
		p?.WaitForExit(40000);
	}

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern nint OpenSCManagerW(string? machine, string? database, uint access);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern nint OpenServiceW(nint scm, string name, uint access);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern bool ChangeServiceConfigW(nint service, int type, int start, int error, string? path, string? group, nint tag, string? needs, string? account, string? password, string? title);

	[DllImport("advapi32.dll", SetLastError = true)]
	private static extern bool StartServiceW(nint service, int count, nint args);

	[DllImport("advapi32.dll", SetLastError = true)]
	private static extern bool ControlService(nint service, int what, [Out] int[] status);

	[DllImport("advapi32.dll", SetLastError = true)]
	private static extern bool QueryServiceStatus(nint service, [Out] int[] status);

	[DllImport("advapi32.dll")]
	private static extern bool CloseServiceHandle(nint handle);
}
