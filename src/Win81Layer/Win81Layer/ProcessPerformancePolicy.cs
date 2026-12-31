using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Win81Layer;

internal static class ProcessPerformancePolicy
{
	private const int ProcessPowerThrottling = 4;

	private const uint ExecutionSpeed = 0x1;

	[StructLayout(LayoutKind.Sequential)]
	private struct PROCESS_POWER_THROTTLING_STATE
	{
		internal uint Version;
		internal uint ControlMask;
		internal uint StateMask;
	}

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool SetProcessInformation(
		nint hProcess,
		int processInformationClass,
		ref PROCESS_POWER_THROTTLING_STATE processInformation,
		uint processInformationSize);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool GetProcessInformation(
		nint hProcess,
		int processInformationClass,
		ref PROCESS_POWER_THROTTLING_STATE processInformation,
		uint processInformationSize);

	internal static void ApplyInteractiveShell()
	{
		try
		{
			Thread.CurrentThread.Priority = ThreadPriority.AboveNormal;
		}
		catch (Exception ex)
		{
			Logger.Log("Interactive UI thread priority policy failed: " + ex.Message);
		}

		try
		{
			using Process process = Process.GetCurrentProcess();
			PROCESS_POWER_THROTTLING_STATE state = new PROCESS_POWER_THROTTLING_STATE
			{
				Version = 1,
				ControlMask = ExecutionSpeed,
				StateMask = 0
			};
			if (!SetProcessInformation(process.Handle, ProcessPowerThrottling, ref state, (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>()))
			{
				Logger.Log("Interactive HighQoS policy unavailable: Win32 " + Marshal.GetLastWin32Error());
				return;
			}
			Logger.Log("Interactive performance policy applied: UI thread AboveNormal, process HighQoS (EcoQoS disabled)");
		}
		catch (Exception ex)
		{
			Logger.Log("Interactive performance policy failed: " + ex.Message);
		}
	}

	// While a game is in front (Slipstream): Windows' efficiency mode for the launcher, except for the thread that answers the
	// keyboard. Off again the moment the launcher is used.
	internal static void Rest(bool on)
	{
		_resting = on;
		if (_saving)
		{
			Quick(!on);
		}
		Whole(on);
	}

	// On battery and on a small PC (Lite): Windows decides which cores and what speed the launcher's background threads get, as
	// for any other program, and only the thread that answers the user keeps full speed. On the UI thread.
	internal static void Follow(bool save)
	{
		if (save == _saving)
		{
			return;
		}
		_saving = save;
		if (!_resting)
		{
			Quick(save);
			Whole(false);
		}
	}

	private static bool _saving, _resting;

	private static void Whole(bool rest)
	{
		try
		{
			PROCESS_POWER_THROTTLING_STATE state = new PROCESS_POWER_THROTTLING_STATE { Version = 1, ControlMask = rest || !_saving ? ExecutionSpeed : 0u, StateMask = rest ? ExecutionSpeed : 0u };
			SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref state, (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
		}
		catch (Exception ex)
		{
			Logger.Log("Efficiency mode: " + ex.Message);
		}
	}

	// The calling thread never gets efficiency mode, whatever the process has.
	internal static void AlwaysQuick() => Quick(true);

	private static void Quick(bool on)
	{
		try
		{
			PROCESS_POWER_THROTTLING_STATE state = new PROCESS_POWER_THROTTLING_STATE { Version = 1, ControlMask = on ? ExecutionSpeed : 0u, StateMask = 0u };
			SetThreadInformation(GetCurrentThread(), 3, ref state, (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
		}
		catch
		{
		}
	}

	[DllImport("kernel32.dll")]
	private static extern nint GetCurrentProcess();

	[DllImport("kernel32.dll")]
	private static extern nint GetCurrentThread();

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool SetThreadInformation(nint thread, int what, ref PROCESS_POWER_THROTTLING_STATE state, uint size);

	internal static string Describe()
	{
		try
		{
			using Process process = Process.GetCurrentProcess();
			PROCESS_POWER_THROTTLING_STATE state = new PROCESS_POWER_THROTTLING_STATE { Version = 1 };
			if (!GetProcessInformation(process.Handle, ProcessPowerThrottling, ref state, (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>()))
			{
				return "unavailable:" + Marshal.GetLastWin32Error();
			}
			bool controlled = (state.ControlMask & ExecutionSpeed) != 0;
			bool eco = (state.StateMask & ExecutionSpeed) != 0;
			return controlled && !eco ? "high-qos" : eco ? "eco-qos" : "system-managed";
		}
		catch (Exception ex)
		{
			return "error:" + ex.GetType().Name;
		}
	}
}
