#nullable enable

using System;
using System.Runtime.InteropServices;

namespace Win81Layer;

// The light way of running, for a laptop on battery and for a PC with little memory or few cores: the launcher counts as
// unused sooner (slow clock), the cards on the desktop refresh at their slow pace, its memory goes back after a minute, and
// nothing is made ready again ahead of time. What the user sees and clicks stays the same.
internal static class Lite
{
	internal enum Why { No, Chosen, Battery, SmallPc }

	internal static readonly string[] Choices = { "Auto", "On", "Off" };

	private static Why _why;

	private static long _askedAt = long.MinValue / 2;

	private static ulong _memory;

	internal static bool On => Reason != Why.No;

	// Asked again every 5 seconds at most: the power line can change at any time.
	internal static Why Reason
	{
		get
		{
			long now = Environment.TickCount64;
			if (now - _askedAt >= 5000L)
			{
				_askedAt = now;
				if (_memory == 0uL)
				{
					GetPhysicallyInstalledSystemMemory(out _memory);
				}
				Why was = _why;
				(bool present, _, _, bool saver) = PowerStatus.Read();
				_why = Decide(SettingsStore.FastSnapshot.LiteMode, present && PowerStatus.OnBattery, saver, _memory, Environment.ProcessorCount);
				if (was != _why)
				{
					Logger.Log("Light mode: " + _why);
				}
			}
			return _why;
		}
	}

	// memory: in KB, as built in (0: not known).
	internal static Why Decide(string? setting, bool onBattery, bool saver, ulong memory, int threads)
	{
		if (setting == "Off")
		{
			return Why.No;
		}
		if (setting == "On")
		{
			return Why.Chosen;
		}
		if (onBattery || saver)
		{
			return Why.Battery;
		}
		return memory is > 0uL and <= 8uL * 1048576uL || threads <= 4 ? Why.SmallPc : Why.No;
	}

	internal static void Forget() => _askedAt = long.MinValue / 2;

	[DllImport("kernel32.dll")] private static extern bool GetPhysicallyInstalledSystemMemory(out ulong kilobytes);
}
