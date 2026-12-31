#nullable enable

using System;
using System.Runtime.InteropServices;

namespace Win81Layer;

// What this PC has, asked once, and what the launcher makes of it. No WPF and nothing of the launcher's own in here: WarmStart
// asks it too, before anyone has signed in.
internal static unsafe class Hardware
{
	// Strong: how many of the cores are the fast kind, 0 when all are the same. MemoryMb: as built in, 0 when not known.
	internal readonly record struct Facts(int Threads, int Cores, int Strong, long MemoryMb, bool Spins);

	private static Facts? _facts;

	internal static Facts Now => _facts ??= Read();

	private static Facts Read()
	{
		(int cores, int strong) = Cores();
		GetPhysicallyInstalledSystemMemory(out ulong kb);
		return new Facts(Environment.ProcessorCount, cores, strong, (long)(kb / 1024uL), Spins(Environment.SystemDirectory));
	}

	// Readers side by side help a solid state disk and slow a hard disk down: its head goes back and forth between them.
	internal static int Readers(bool spins, int threads) => spins ? 1 : Math.Clamp(threads / 2, 2, 4);

	internal static string Say(Facts f, bool battery)
	{
		string cores = f.Cores <= 0 ? f.Threads + " processor threads" : f.Strong > 0 ? f.Strong + " fast and " + (f.Cores - f.Strong) + " saving cores" : f.Cores + (f.Cores == 1 ? " core" : " cores");
		return cores + (f.MemoryMb > 0 ? ", " + Math.Round(f.MemoryMb / 1024.0) + " GB" : "") + (f.Spins ? ", Windows on a hard disk" : ", Windows on an SSD") + (battery ? ", a battery" : "");
	}

	// Does the disk with this folder have a head to move ("seek penalty")? Asks for no rights.
	internal static bool Spins(string folder)
	{
		if (folder.Length < 2 || folder[1] != ':')
		{
			return false;
		}
		nint h = CreateFileW(@"\\.\" + folder.Substring(0, 2), 0u, 3u, 0, 3u, 0u, 0);
		if (h == -1)
		{
			return false;
		}
		uint* ask = stackalloc uint[3];
		ask[0] = 7u;   // StorageDeviceSeekPenaltyProperty
		ask[1] = ask[2] = 0u;
		byte* answer = stackalloc byte[12];
		bool spins = DeviceIoControl(h, 0x2D1400u, ask, 12, answer, 12, out int got, 0) != 0 && got >= 9 && answer[8] != 0;
		CloseHandle(h);
		return spins;
	}

	private static (int All, int Strong) Cores()
	{
		uint size = 0u;
		GetLogicalProcessorInformationEx(0, null, ref size);
		if (size is 0u or > 1048576u)
		{
			return (0, 0);
		}
		byte[] room = new byte[size];
		fixed (byte* p = room)
		{
			if (GetLogicalProcessorInformationEx(0, p, ref size) == 0)
			{
				return (0, 0);
			}
			int all = 0, best = -1, strong = 0;
			for (uint i = 0u; i + 10u <= size; i += *(uint*)(p + i + 4))
			{
				all++;
				int kind = p[i + 9];   // EfficiencyClass: higher is faster
				if (kind > best)
				{
					best = kind;
					strong = 0;
				}
				strong += kind == best ? 1 : 0;
				if (*(uint*)(p + i + 4) == 0u)
				{
					break;
				}
			}
			return (all, strong == all ? 0 : strong);
		}
	}

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern bool GetPhysicallyInstalledSystemMemory(out ulong kilobytes);

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int GetLogicalProcessorInformationEx(int relation, byte* into, ref uint size);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern nint CreateFileW(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int DeviceIoControl(nint h, uint code, void* ask, int asked, void* answer, int room, out int got, nint later);

	[DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int CloseHandle(nint handle);
}
