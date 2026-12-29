#nullable enable

using System;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace Win81Layer;

public sealed class PerfMonitor
{
	private struct MEMORYSTATUSEX
	{
		public uint dwLength;

		public uint dwMemoryLoad;

		public ulong ullTotalPhys;

		public ulong ullAvailPhys;

		public ulong ullTotalPageFile;

		public ulong ullAvailPageFile;

		public ulong ullTotalVirtual;

		public ulong ullAvailVirtual;

		public ulong ullAvailExtendedVirtual;
	}

	private long _prevIdle;

	private long _prevKernel;

	private long _prevUser;

	private long _prevRecv;

	private long _prevSent;

	private long _prevTicks;

	public int CpuPercent { get; private set; }

	public int RamPercent { get; private set; }

	public double DownBytesPerSec { get; private set; }

	public double UpBytesPerSec { get; private set; }

	// The adapters in use. Listing them asks Windows about every adapter there is (some 5 ms), reading the counters of a known
	// one takes microseconds: so they are listed again only when the network has changed, and every five minutes.
	private static NetworkInterface[]? _wires;

	private static long _listedAt;

	private NetworkInterface[]? _counted;

	internal long QaReceived => _prevRecv;

	internal static void NetworkChanged() => _wires = null;

	private static NetworkInterface[] Wires()
	{
		NetworkInterface[]? w = _wires;
		long now = Environment.TickCount64;
		if (w == null || now - _listedAt > 300000L)
		{
			_listedAt = now;
			NetworkInterface[] all = NetworkInterface.GetAllNetworkInterfaces();
			w = all.Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) && !NetCaps.IsFilter(n.Name, all)).ToArray();
			// What goes through a virtual machine's adapter or a VPN goes through the real one as well: counted once.
			NetworkInterface[] real = w.Where(n => !NetCaps.IsVirtualAdapter(n)).ToArray();
			_wires = w = real.Length > 0 ? real : w;
		}
		return w;
	}

	[DllImport("kernel32.dll")]
	private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

	[DllImport("kernel32.dll")]
	private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

	public void Update()
	{
		if (GetSystemTimes(out var idle, out var kernel, out var user))
		{
			long dIdle = idle - _prevIdle;
			long dKernel = kernel - _prevKernel;
			long dUser = user - _prevUser;
			long total = dKernel + dUser;
			if (_prevKernel != 0L && total > 0)
			{
				CpuPercent = (int)Math.Clamp(100.0 * (double)(total - dIdle) / (double)total, 0.0, 100.0);
			}
			_prevIdle = idle;
			_prevKernel = kernel;
			_prevUser = user;
		}
		MEMORYSTATUSEX mem = new MEMORYSTATUSEX
		{
			dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>()
		};
		if (GlobalMemoryStatusEx(ref mem))
		{
			RamPercent = (int)mem.dwMemoryLoad;
		}
		long recv = 0L;
		long sent = 0L;
		try
		{
			NetworkInterface[] wires = Wires();
			foreach (NetworkInterface ni in wires)
			{
				IPInterfaceStatistics s = ni.GetIPStatistics();
				recv += s.BytesReceived;
				sent += s.BytesSent;
			}
			if (wires != _counted)
			{
				if (_counted != null && !wires.Select(w => w.Id).SequenceEqual(_counted.Select(w => w.Id)))
				{
					_prevTicks = 0L;   // other adapters: their counters have nothing to do with the last ones
				}
				_counted = wires;
			}
		}
		catch
		{
			_wires = null;   // an adapter has gone
			_prevTicks = 0L;
		}
		long now = Environment.TickCount64;
		double secs = ((_prevTicks == 0L) ? 1.0 : Math.Max(0.001, (double)(now - _prevTicks) / 1000.0));
		if (_prevTicks != 0)
		{
			DownBytesPerSec = Math.Max(0.0, (double)(recv - _prevRecv) / secs);
			UpBytesPerSec = Math.Max(0.0, (double)(sent - _prevSent) / secs);
		}
		_prevRecv = recv;
		_prevSent = sent;
		_prevTicks = now;
	}

	public static string Rate(double bytesPerSec)
	{
		if (!(bytesPerSec >= 1048576.0))
		{
			if (!(bytesPerSec >= 1024.0))
			{
				return $"{bytesPerSec:0} B/s";
			}
			return $"{bytesPerSec / 1024.0:0} KB/s";
		}
		return $"{bytesPerSec / 1048576.0:0.0} MB/s";
	}
}
