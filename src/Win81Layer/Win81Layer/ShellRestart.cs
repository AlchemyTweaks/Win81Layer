using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace Win81Layer;

public static class ShellRestart
{
	// Only the Explorer that is the shell; Windows starts it again by itself, or it is started here. Waits until it is back,
	// at most about three seconds.
	internal static void RestartShell()
	{
		try
		{
			GetWindowThreadProcessId(GetShellWindow(), out uint pid);
			if (pid == 0)
			{
				return;
			}
			using (Process shell = Process.GetProcessById((int)pid))
			{
				if (!shell.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase))
				{
					return;
				}
				shell.Kill();
				shell.WaitForExit(1000);
			}
			for (int i = 0; i < 20 && GetShellWindow() == 0; i++)
			{
				System.Threading.Thread.Sleep(100);
				if (i == 14 && Process.GetProcessesByName("explorer").Length == 0)
				{
					Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true })?.Dispose();
				}
			}
			Logger.Log("Explorer started again: " + (GetShellWindow() != 0));
		}
		catch (Exception ex)
		{
			Logger.Log("Explorer restart failed: " + ex.Message);
		}
	}

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	private static extern nint GetShellWindow();

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint window, out uint pid);

	public static void RestartExplorer()
	{
		try
		{
			Process[] processesByName = Process.GetProcessesByName("explorer");
			foreach (Process p in processesByName)
			{
				try
				{
					p.Kill();
				}
				catch
				{
				}
			}
			Task.Run(async delegate
			{
				await Task.Delay(1500);
				if (Process.GetProcessesByName("explorer").Length == 0)
				{
					try
					{
						Process.Start(new ProcessStartInfo("explorer.exe")
						{
							UseShellExecute = true
						});
					}
					catch (Exception ex2)
					{
						Logger.Log("Explorer relaunch failed: " + ex2.Message);
					}
				}
			});
			Logger.Log("Explorer restart requested");
		}
		catch (Exception ex)
		{
			Logger.Log("Explorer restart failed: " + ex.Message);
		}
	}
}
