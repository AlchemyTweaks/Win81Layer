#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Win81Layer;

// One running program, as Windows reports it in a single call for all of them.
internal struct ProcessRow
{
	public uint Pid, Parent, Session;

	public string Name;   // "chrome.exe"

	public int Threads, Handles, BasePriority;

	public bool Suspended;

	public long Started;   // file time: with the id it names one process, ids alone are used again

	public long CpuTime;   // 100 ns, all threads

	public long Private;   // bytes of memory only this process has in use

	public long Commit;

	public long Read, Written;   // bytes, all files and devices
}

// Every process of the PC in one call to Windows (about a millisecond), without opening any of them. Names are kept between
// calls. Not thread-safe: each user has its own.
internal sealed unsafe class ProcessTable : IDisposable
{
	private readonly SystemProcessSnapshot _snap = new SystemProcessSnapshot();

	private readonly Dictionary<uint, (long Started, string Name)> _names = new Dictionary<uint, (long, string)>();

	internal readonly List<ProcessRow> Rows = new List<ProcessRow>(256);

	internal bool Refresh()
	{
		Rows.Clear();
		if (!_snap.Refresh())
		{
			return false;
		}
		_snap.ReadAll(Rows, NameOf);
		if (_names.Count > Rows.Count * 2 + 64)
		{
			_names.Clear();
		}
		return Rows.Count > 0;
	}

	private string NameOf(uint pid, long started, nint text, int length)
	{
		if (_names.TryGetValue(pid, out (long Started, string Name) had) && had.Started == started)
		{
			return had.Name;
		}
		string name = text == 0 || length <= 0 ? (pid == 0 ? "Idle" : "System") : new string((char*)text, 0, length);
		_names[pid] = (started, name);
		return name;
	}

	public void Dispose() => _snap.Dispose();
}

// Where a process's program lies, asked once per process with the least right there is.
internal static class ProcessPaths
{
	private static readonly Dictionary<uint, (long Started, string? Path)> Known = new Dictionary<uint, (long, string?)>();

	internal static string? Of(uint pid, long started)
	{
		lock (Known)
		{
			if (Known.TryGetValue(pid, out (long Started, string? Path) had) && had.Started == started)
			{
				return had.Path;
			}
		}
		string? path = Ask(pid);
		lock (Known)
		{
			if (Known.Count > 2048)
			{
				Known.Clear();
			}
			Known[pid] = (started, path);
		}
		return path;
	}

	internal static string? Ask(uint pid)
	{
		nint h = pid <= 4u ? 0 : OpenProcess(0x1000u, false, pid);
		if (h == 0)
		{
			return null;
		}
		try
		{
			StringBuilder sb = new StringBuilder(1024);
			int n = sb.Capacity;
			return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null;
		}
		finally
		{
			CloseHandle(h);
		}
	}

	// "chrome" of "C:\...\chrome.exe"
	internal static string Stem(string? path)
	{
		try { return Path.GetFileNameWithoutExtension(path ?? "").ToLowerInvariant(); }
		catch { return ""; }
	}

	[DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, uint pid);

	[DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(nint h, int flags, StringBuilder name, ref int size);
}
