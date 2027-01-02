#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Win81Layer;

// What this process holds at one moment, and for the heaps of Windows every block in use, so that two moments can be compared.
internal static partial class PerfProbeDiagnostics
{
	internal sealed record Hold(double Private, double HeapUsed, double HeapCommitted, double Gc, double GcLive, double Stacks, double Rest, int Handles, int Gdi, int User, int Threads, int Windows, int Sources, int Methods)
	{
		internal double HeapFree => HeapCommitted - HeapUsed;

		internal string Line() => FormattableString.Invariant($"private {Private,6:0.0}  heaps {HeapUsed,5:0.0} used {HeapFree,5:0.0} free  .NET {Gc,5:0.0} (live {GcLive,5:0.0})  stacks {Stacks,4:0.0}  rest {Rest,5:0.0}  handles {Handles,5}  gdi {Gdi,4}  user {User,3}  threads {Threads,3}  windows {Windows,2}/{Sources,2}  methods {Methods,6}");
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct HoldPart
	{
		public nint Base, Block;
		public uint BlockProtect;
		public ushort Partition;
		public nuint Size;
		public uint State, Protect, Kind;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct HoldSum
	{
		public uint Size;
		public nuint Allocated, Committed, Reserved, MaxReserve;
	}

	[StructLayout(LayoutKind.Explicit, Size = 40)]
	private struct HoldEntry
	{
		[FieldOffset(0)] public nint Data;
		[FieldOffset(8)] public uint Bytes;
		[FieldOffset(12)] public byte Over;
		[FieldOffset(13)] public byte Region;
		[FieldOffset(14)] public ushort Flags;
	}

	private static Hold HoldNow()
	{
		double mb = 1048576.0, stacks = 0.0, used = 0.0, committed = 0.0;
		nint[] heaps = new nint[256];
		uint count = Math.Min(256u, GetProcessHeaps(256u, heaps));
		for (int i = 0; i < count; i++)
		{
			HoldSum s = new HoldSum { Size = (uint)Marshal.SizeOf<HoldSum>() };
			if (HeapSummary(heaps[i], 0u, ref s))
			{
				used += s.Allocated / mb;
				committed += s.Committed / mb;
			}
		}
		// a stack is the block with a guard page in it
		double size = 0.0;
		nint block = -1, at = 0;
		bool guard = false;
		while (VirtualQuery(at, out HoldPart r, (nuint)Marshal.SizeOf<HoldPart>()) != 0)
		{
			if (r.Block != block)
			{
				stacks += guard ? size : 0.0;
				(block, size, guard) = (r.Block, 0.0, false);
			}
			if (r.State == 0x1000u && r.Kind == 0x20000u)
			{
				size += r.Size / mb;
				guard |= (r.Protect & 0x100u) != 0;
			}
			nint next = r.Base + (nint)r.Size;
			if (next <= at)
			{
				break;
			}
			at = next;
		}
		GetProcessHandleCount(GetCurrentProcess(), out uint handles);
		using Process own = Process.GetCurrentProcess();
		double all = own.PrivateMemorySize64 / mb, gc = GC.GetGCMemoryInfo(GCKind.Any).TotalCommittedBytes / mb;
		int windows = 0;
		EnumWindows((h, _) =>
		{
			GetWindowThreadProcessId(h, out uint pid);
			windows += pid == (uint)Environment.ProcessId ? 1 : 0;
			return true;
		}, 0);
		return new Hold(all, used, committed, gc, GC.GetTotalMemory(false) / mb, stacks, all - committed - gc - stacks, (int)handles, (int)GetGuiResources(GetCurrentProcess(), 0), (int)GetGuiResources(GetCurrentProcess(), 1), own.Threads.Count, windows, PresentationSource.CurrentSources.Cast<object>().Count(), (int)System.Runtime.JitInfo.GetCompiledMethodCount(false));
	}

	// ----- every block in use

	[StructLayout(LayoutKind.Sequential)]
	private struct HeldBlock
	{
		public nint At, First;
		public uint Bytes;
		public int Heap;
	}

	private sealed unsafe class Blocks : IDisposable
	{
		internal const int Most = 1200000;

		internal HeldBlock* All = (HeldBlock*)VirtualAlloc(0, (nuint)((long)Most * sizeof(HeldBlock)), 0x3000u, 4u);

		internal int Count;

		internal long Free, Uncommitted;

		internal int FreeCount;

		internal long Bytes()
		{
			long sum = 0L;
			for (int i = 0; i < Count; i++)
			{
				sum += All[i].Bytes;
			}
			return sum;
		}

		public void Dispose()
		{
			if (All != null)
			{
				VirtualFree((nint)All, 0, 0x8000u);
				All = null;
			}
		}
	}

	// Nothing is allocated between the lock and the unlock, and no collection can begin: one that wants a heap we hold would wait
	// for us, and we for it.
	private static unsafe Blocks TakeBlocks()
	{
		Blocks b = new Blocks();
		nint[] heaps = new nint[256];
		int count = (int)Math.Min(256u, GetProcessHeaps(256u, heaps));
		Walk(HeapCreate(0u, 0u, 0u), -1, b);   // (everything it calls is compiled before the first heap is held)
		b.Count = 0;
		bool still = GC.TryStartNoGCRegion(1 << 20);
		try
		{
			for (int i = 0; i < count; i++)
			{
				Walk(heaps[i], i, b);
			}
		}
		finally
		{
			if (still && System.Runtime.GCSettings.LatencyMode == System.Runtime.GCLatencyMode.NoGCRegion)
			{
				GC.EndNoGCRegion();
			}
		}
		return b;
	}

	private static unsafe void Walk(nint heap, int index, Blocks b)
	{
		if (!HeapLock(heap))
		{
			return;
		}
		HoldEntry e = default;
		while (HeapWalk(heap, ref e))
		{
			if ((e.Flags & 4) != 0)
			{
				if (b.Count < Blocks.Most)
				{
					HeldBlock* to = b.All + b.Count++;
					to->At = e.Data;
					to->Bytes = e.Bytes;
					to->Heap = index;
					to->First = e.Bytes >= 8u ? *(nint*)e.Data : 0;
				}
			}
			else if ((e.Flags & 2) != 0)
			{
				b.Uncommitted += e.Bytes;
			}
			else if ((e.Flags & 1) == 0)
			{
				b.Free += e.Bytes;
				b.FreeCount++;
			}
		}
		HeapUnlock(heap);
		if (index < 0)
		{
			HeapDestroy(heap);
		}
	}

	// Every piece of private memory with its owner: a heap of Windows (by number), the .NET heap, a stack, the written pages of a
	// module, else the module most of the addresses in it point to.
	private static unsafe (Dictionary<string, double> Sums, string Big) MapNow(Blocks b)
	{
		using Process own = Process.GetCurrentProcess();
		(nint From, nint To, string Name)[] modules = own.Modules.Cast<ProcessModule>().Select(m => (m.BaseAddress, m.BaseAddress + m.ModuleMemorySize, m.ModuleName)).OrderBy(m => m.BaseAddress).ToArray();
		nint[] starts = modules.Select(m => m.From).ToArray();
		int ModuleAt(nint v)
		{
			if (v < starts[0] || v >= modules[^1].To)
			{
				return -1;
			}
			int m = Array.BinarySearch(starts, v);
			m = m >= 0 ? m : ~m - 1;
			return v < modules[m].To ? m : -1;
		}
		Dictionary<nint, int> heapAt = new Dictionary<nint, int>();
		for (int i = 0; i < b.Count; i++)
		{
			nint page = b.All[i].At >> 16;
			heapAt[page] = b.All[i].Heap;
		}
		Dictionary<nint, (double Size, double Reserved, bool Guard, string Who)> pieces = new Dictionary<nint, (double, double, bool, string)>();
		Dictionary<string, double> sums = new Dictionary<string, double>();
		nint at = 0;
		byte[] copy = new byte[65536];
		Dictionary<nint, Dictionary<int, int>> points = new Dictionary<nint, Dictionary<int, int>>();
		while (VirtualQuery(at, out HoldPart r, (nuint)Marshal.SizeOf<HoldPart>()) != 0)
		{
			double size = r.Size / 1048576.0;
			if (r.State == 0x1000u && r.Kind == 0x1000000u && (r.Protect & 0x44u) != 0)
			{
				int m = ModuleAt(r.Base);
				string who = "written pages of " + (m >= 0 ? modules[m].Name : "?");
				sums[who] = sums.GetValueOrDefault(who) + size;
			}
			else if (r.State != 0x10000u && r.Kind == 0x20000u)
			{
				pieces.TryGetValue(r.Block, out (double Size, double Reserved, bool Guard, string? Who) p);
				string? who = p.Who;
				if (r.State == 0x1000u && who == null && !(r.Protect is 0u or 1u) && (r.Protect & 0x100u) == 0)
				{
					for (nint page = r.Base >> 16; who == null && page <= (r.Base + (nint)r.Size - 1) >> 16; page++)
					{
						if (heapAt.TryGetValue(page, out int heap))
						{
							who = "heap " + heap;
						}
					}
					if (who == null && r.Size < 0x4000000u)
					{
						if (!points.TryGetValue(r.Block, out Dictionary<int, int>? to))
						{
							points[r.Block] = to = new Dictionary<int, int>();
						}
						for (nint off = 0; off < (nint)r.Size; off += 65536)
						{
							int want = (int)Math.Min(65536L, (long)((nint)r.Size - off));
							if (!ReadProcessMemory(-1, r.Base + off, copy, want, out _))
							{
								continue;
							}
							fixed (byte* c = copy)
							{
								for (int i = 0; i + 8 <= want; i += 8)
								{
									int m = ModuleAt(*(nint*)(c + i));
									if (m >= 0)
									{
										to[m] = to.GetValueOrDefault(m) + 1;
									}
								}
							}
						}
					}
				}
				pieces[r.Block] = (p.Size + (r.State == 0x1000u ? size : 0.0), p.Reserved + size, p.Guard || (r.State == 0x1000u && (r.Protect & 0x100u) != 0), who!);
			}
			nint next = r.Base + (nint)r.Size;
			if (next <= at)
			{
				break;
			}
			at = next;
		}
		List<(double, string)> big = new List<(double, string)>();
		foreach ((nint block, (double size, double reserved, bool guard, string? who)) in pieces)
		{
			string name = reserved >= 4096.0 ? ".NET heap" : guard ? "stacks" : who ?? (points.TryGetValue(block, out Dictionary<int, int>? to) && to.Count > 0 ? "points to " + modules[to.MaxBy(x => x.Value).Key].Name : reserved >= 64.0 ? ".NET tables" : "nobody");
			sums[name] = sums.GetValueOrDefault(name) + size;
			if (size >= 0.75)
			{
				big.Add((size, $"{size:0.0}/{reserved:0.0} {name}"));
			}
		}
		return (sums, string.Join(", ", big.OrderByDescending(x => x.Item1).Select(x => x.Item2)));
	}

	// Blocks of one kind: with an address inside a module at the start (the table of a class), else of one size.
	private static unsafe Dictionary<string, (int Count, long Bytes)> Kinds(Blocks b)
	{
		using Process own = Process.GetCurrentProcess();
		(nint From, nint To, string Name)[] modules = own.Modules.Cast<ProcessModule>().Select(m => (m.BaseAddress, m.BaseAddress + m.ModuleMemorySize, m.ModuleName)).OrderBy(m => m.BaseAddress).ToArray();
		nint[] starts = modules.Select(m => m.From).ToArray();
		Dictionary<string, (int, long)> kinds = new Dictionary<string, (int, long)>();
		for (int i = 0; i < b.Count; i++)
		{
			HeldBlock h = b.All[i];
			string kind = $"{h.Bytes} bytes";
			int m = Array.BinarySearch(starts, h.First);
			m = m >= 0 ? m : ~m - 1;
			if (m >= 0 && h.First < modules[m].To)
			{
				kind = $"{modules[m].Name}+{h.First - modules[m].From:x} ({h.Bytes})";
			}
			kind = $"heap {h.Heap}: {kind}";
			kinds.TryGetValue(kind, out (int Count, long Bytes) k);
			kinds[kind] = (k.Count + 1, k.Bytes + h.Bytes);
		}
		return kinds;
	}

	// Each with what stands in it: letters say more than numbers.
	private static unsafe string[] LargeBlocks(Blocks b, int most)
	{
		List<(uint, string)> all = new List<(uint, string)>();
		byte[] copy = new byte[65536];
		for (int i = 0; i < b.Count; i++)
		{
			HeldBlock h = b.All[i];
			if (h.Bytes < 40000u || !ReadProcessMemory(-1, h.At, copy, (nint)Math.Min(65536u, h.Bytes), out nint read))
			{
				continue;
			}
			StringBuilder words = new StringBuilder();
			for (int k = 0; k < read && words.Length < 120; k++)
			{
				if (copy[k] is > 31 and < 127 && (k + 2 >= read || copy[k + 1] is > 31 and < 127 || (copy[k + 1] == 0 && copy[k + 2] is > 31 and < 127) || (k >= 2 && copy[k - 1] == 0 && copy[k - 2] is > 31 and < 127)))
				{
					words.Append((char)copy[k]);
				}
			}
			all.Add((h.Bytes, $"{h.Bytes / 1024.0,8:0.0} KB  heap {h.Heap}  {Convert.ToHexString(copy, 0, 24)}  {words}"));
		}
		return all.OrderByDescending(x => x.Item1).Take(most).Select(x => x.Item2).ToArray();
	}

	private static string[] MoreOf(Dictionary<string, (int Count, long Bytes)> was, Dictionary<string, (int Count, long Bytes)> now, int most) =>
		now.Select(k => (k.Key, More: k.Value.Count - was.GetValueOrDefault(k.Key).Count, Bytes: k.Value.Bytes - was.GetValueOrDefault(k.Key).Bytes))
			.Concat(was.Where(k => !now.ContainsKey(k.Key)).Select(k => (k.Key, More: -k.Value.Count, Bytes: -k.Value.Bytes)))
			.Where(k => k.More != 0).OrderByDescending(k => Math.Abs(k.Bytes)).Take(most).Select(k => $"{k.Bytes / 1024.0,9:+0.0;-0.0} KB  {k.More,7:+0;-0}  {k.Key}").ToArray();

	// The line through the values: how much is added with each round.
	internal static double Slope(IReadOnlyList<double> v)
	{
		int n = v.Count;
		if (n < 2)
		{
			return 0.0;
		}
		double mx = (n - 1) / 2.0, my = v.Average(), up = 0.0, down = 0.0;
		for (int i = 0; i < n; i++)
		{
			up += (i - mx) * (v[i] - my);
			down += (i - mx) * (i - mx);
		}
		return up / down;
	}

	// What a piece of memory nobody is known to own looks like: how much of it is empty, how much was written since the start of
	// the page, and the first words of a few of its pages.
	private static unsafe string[] Peek(double least)
	{
		List<string> lines = new List<string>();
		nint at = 0;
		byte[] copy = new byte[4096];
		Dictionary<nint, (long Pages, long Empty, List<string> Seen)> all = new Dictionary<nint, (long, long, List<string>)>();
		while (VirtualQuery(at, out HoldPart r, (nuint)Marshal.SizeOf<HoldPart>()) != 0)
		{
			if (r.State == 0x1000u && r.Kind == 0x20000u && r.Protect == 4u)
			{
				all.TryGetValue(r.Block, out (long Pages, long Empty, List<string>? Seen) p);
				List<string> seen = p.Seen ?? new List<string>();
				long empty = p.Empty, pages = p.Pages;
				for (nint off = 0; off < (nint)r.Size; off += 4096)
				{
					pages++;
					if (!ReadProcessMemory(-1, r.Base + off, copy, 4096, out _))
					{
						continue;
					}
					if (!copy.AsSpan().ContainsAnyExcept((byte)0))
					{
						empty++;
					}
					else if (pages % 397 == 1 && seen.Count < 10)
					{
						seen.Add($"{r.Base + off - r.Block:x}: {Convert.ToHexString(copy, 0, 48)} {new string(copy.Take(256).Select(c => c is > 31 and < 127 ? (char)c : '.').ToArray())}");
					}
				}
				all[r.Block] = (pages, empty, seen);
			}
			nint next = r.Base + (nint)r.Size;
			if (next <= at)
			{
				break;
			}
			at = next;
		}
		foreach ((nint block, (long pages, long empty, List<string> seen)) in all.Where(a => a.Value.Pages * 4096 / 1048576.0 >= least).OrderByDescending(a => a.Value.Pages))
		{
			lines.Add($"piece {block:x}: {pages / 256.0:0.0} MB, {empty / 256.0:0.0} MB of it empty");
			lines.AddRange(seen.Select(s => "      " + s));
		}
		return lines.ToArray();
	}

	private delegate bool EachWindow(nint hwnd, nint data);

	[DllImport("user32.dll")] private static extern bool EnumWindows(EachWindow each, nint data);
	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
	[DllImport("user32.dll")] private static extern uint GetGuiResources(nint process, uint what);
	[DllImport("kernel32.dll")] private static extern nuint VirtualQuery(nint at, out HoldPart r, nuint size);
	[DllImport("kernel32.dll")] private static extern bool ReadProcessMemory(nint process, nint at, byte[] into, nint size, out nint read);
	[DllImport("kernel32.dll")] private static extern nint VirtualAlloc(nint at, nuint size, uint how, uint protect);
	[DllImport("kernel32.dll")] private static extern bool VirtualFree(nint at, nuint size, uint how);
	[DllImport("kernel32.dll")] private static extern uint GetProcessHeaps(uint count, nint[] heaps);
	[DllImport("kernel32.dll")] private static extern bool HeapSummary(nint heap, uint flags, ref HoldSum sum);
	[DllImport("kernel32.dll")] private static extern nint HeapCreate(uint options, nuint first, nuint most);
	[DllImport("kernel32.dll")] private static extern bool HeapDestroy(nint heap);
	[DllImport("kernel32.dll")] private static extern bool HeapLock(nint heap);
	[DllImport("kernel32.dll")] private static extern bool HeapUnlock(nint heap);
	[DllImport("kernel32.dll")] private static extern bool HeapWalk(nint heap, ref HoldEntry entry);
}
