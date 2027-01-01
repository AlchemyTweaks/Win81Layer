#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Win81Layer;

// Size and date of files from the file system's own table. Every file has one record of (mostly) 1 KB in it: a few of them are asked for
// one by one, a whole drive is read from end to end, which is ten times as fast for each file. Nothing is ever written. Needs administrator rights.
internal static unsafe class SeekVolume
{
	internal struct Seen { public long Size; public uint When; }

	// Seconds since 1980, good until 2116. 0: not known.
	private const long Start = 119600064000000000L;

	internal static uint Seconds(long fileTime) => fileTime <= Start ? 0u : (uint)Math.Min(uint.MaxValue, (fileTime - Start) / 10000000L);

	internal static DateTime Time(uint seconds) => DateTime.FromFileTimeUtc(Start + seconds * 10000000L).ToLocalTime();

	internal static uint Seconds(DateTime local) => local.Year <= 1980 ? 0u : Seconds(local.ToUniversalTime().ToFileTimeUtc());

	// What one record says. whose: the file it belongs to (a large file has several; the others name the first one).
	// 1: there is a size, 2: there is a date.
	internal static int Parse(byte* r, int length, uint number, out uint whose, out Seen s)
	{
		s = default;
		whose = number;
		if (length < 48 || *(uint*)r != 0x454C4946u || (*(ushort*)(r + 22) & 1) == 0)   // "FILE", and in use
		{
			return 0;
		}
		ulong first = *(ulong*)(r + 32) & 0xFFFFFFFFFFFFuL;
		if (first != 0)
		{
			whose = (uint)first;
		}
		int got = 0, end = Math.Min(length, *(int*)(r + 24));
		for (int at = *(ushort*)(r + 20); at + 24 <= end;)
		{
			byte* a = r + at;
			uint kind = *(uint*)a;
			int size = *(int*)(a + 4);
			if (kind == 0xFFFFFFFFu || size < 24 || at + size > end)
			{
				break;
			}
			if (kind == 0x10u && a[8] == 0)
			{
				int value = *(ushort*)(a + 20);
				if (value + 16 <= size)
				{
					s.When = Seconds(*(long*)(a + value + 8));
					got |= 2;
				}
			}
			else if (kind == 0x80u && a[9] == 0)   // (with a name it is something laid beside the file)
			{
				if (a[8] == 0)
				{
					s.Size = *(uint*)(a + 16);
					got |= 1;
				}
				else if (size >= 64 && *(long*)(a + 16) == 0L)   // (the later pieces do not tell the size)
				{
					s.Size = *(long*)(a + 48);
					got |= 1;
				}
			}
			else if (kind > 0x80u)
			{
				break;   // (they stand in rising order)
			}
			at += size;
		}
		return got;
	}

	// Two bytes at the end of every sector of a record stand elsewhere in it: a record that was written only in part is known by them.
	private static bool Mend(byte* r, int length, int sector)
	{
		int at = *(ushort*)(r + 4), count = *(ushort*)(r + 6);
		if (*(uint*)r != 0x454C4946u || count < 2 || at + count * 2 > length || (count - 1) * sector > length)
		{
			return false;
		}
		ushort mark = *(ushort*)(r + at);
		for (int i = 1; i < count; i++)
		{
			ushort* last = (ushort*)(r + i * sector - 2);
			if (*last != mark)
			{
				return false;
			}
			*last = *(ushort*)(r + at + i * 2);
		}
		return true;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Facts
	{
		public long Serial, Sectors, Clusters, Free, Reserved;
		public int Sector, Cluster, Record, RecordClusters;
		public long TableBytes, TableAt, Table2At, ZoneFrom, ZoneTo;
	}

	// What the journal says of a file: its number, the folder it is in, its name, what happened to it, and what it is.
	internal delegate void Take(uint rec, uint parent, ReadOnlySpan<char> name, uint reason, uint attributes);

	internal const uint Made = 0x100, Deleted = 0x200, Named = 0x2000, Written = 0x7 | 0x8000;   // (Written: what is in it, its dates and attributes)

	// Everything that happened from there on, for these reasons. The place up to which it has read, or -1: the journal is gone.
	internal static long Changes(SafeFileHandle volume, ulong journal, long from, uint reasons, Take take)
	{
		const int Room = 1 << 17;
		long* ask = stackalloc long[5];
		byte* b = (byte*)NativeMemory.Alloc(Room);
		try
		{
			while (true)
			{
				(ask[0], ask[1], ask[2], ask[3], ask[4]) = (from, reasons, 0, 0, (long)journal);
				if (!DeviceIoControl(volume, 0x000900BBu, ask, 40u, b, Room, out uint got, 0))
				{
					return -1;
				}
				for (uint at = 8; at + 60 <= got;)
				{
					byte* r = b + at;
					uint length = *(uint*)r;
					if (length < 60 || at + length > got)
					{
						break;
					}
					uint rec = (uint)(*(ulong*)(r + 8) & 0xFFFFFFFFFFFF);
					if (*(ushort*)(r + 4) == 2 && rec >= 24)
					{
						take(rec, (uint)(*(ulong*)(r + 16) & 0xFFFFFFFFFFFF), new ReadOnlySpan<char>(r + *(ushort*)(r + 58), *(ushort*)(r + 56) / 2), *(uint*)(r + 40), *(uint*)(r + 52));
					}
					at += length;
				}
				long next = got >= 8 ? *(long*)b : from;
				if (got <= 8 || next == from)
				{
					return next;
				}
				from = next;
			}
		}
		finally
		{
			NativeMemory.Free(b);
		}
	}

	// One file. false: its record is not there any more.
	internal sealed class Asker : IDisposable
	{
		private readonly SafeFileHandle _volume;

		private readonly byte* _buffer = (byte*)NativeMemory.Alloc(Room);

		private const int Room = 16384;

		internal Asker(SafeFileHandle volume) => _volume = volume;

		internal bool Of(uint rec, out Seen s)
		{
			int got = Ask(rec, out s, out uint list, out ulong id);
			if (got < 0)
			{
				return false;
			}
			if ((got & 1) != 0 || list == 0u)
			{
				return true;
			}
			// (a file in very many pieces keeps its size in another record; the first one names it, or says only that there is a long list)
			if (list != Long && Ask(list, out Seen more, out _, out _) is int other and > 0 && (other & 1) != 0)
			{
				s.Size = more.Size;
			}
			else
			{
				Opened++;
				s.Size = Ask(id);
			}
			return true;
		}

		private const uint Long = uint.MaxValue;

		internal int Opened;

		// Through the file itself: slow, for the few whose record does not tell.
		private long Ask(ulong id)
		{
			FileId which = new FileId { Size = 24u, Id = id };
			using SafeFileHandle file = OpenFileById(_volume, &which, 0x80u, 7u, 0, 0x02000000u);
			return !file.IsInvalid && GetFileSizeEx(file, out long size) ? size : 0L;
		}

		private int Ask(uint rec, out Seen s, out uint elsewhere, out ulong id)
		{
			(s, elsewhere, id) = (default, 0u, 0uL);
			long number = rec;
			if (!DeviceIoControl(_volume, 0x00090068u, &number, 8u, _buffer, Room, out uint got, 0) || got < 64 || (*(long*)_buffer & 0xFFFFFFFFFFFF) != rec)
			{
				return -1;
			}
			byte* r = _buffer + 12;
			int length = Math.Min(*(int*)(_buffer + 8), (int)got - 12);
			int said = Parse(r, length, rec, out _, out s);
			if ((said & 1) == 0 && (*(ushort*)(r + 22) & 2) == 0)   // (a folder has none)
			{
				elsewhere = Elsewhere(r, length);
				id = rec | (ulong)*(ushort*)(r + 16) << 48;
			}
			return said;
		}

		// The record in which the list of pieces has the first one of what is in the file.
		private static uint Elsewhere(byte* r, int length)
		{
			int end = Math.Min(length, *(int*)(r + 24));
			for (int at = *(ushort*)(r + 20); at + 24 <= end;)
			{
				byte* a = r + at;
				uint kind = *(uint*)a;
				int size = *(int*)(a + 4);
				if (kind > 0x20u || size < 24 || at + size > end)
				{
					return 0u;
				}
				if (kind == 0x20u)
				{
					if (a[8] != 0)
					{
						return Long;   // (longer than a record: a file torn into many thousand pieces)
					}
					byte* p = a + *(ushort*)(a + 20), last = p + *(int*)(a + 16);
					while (p + 26 <= last && p < r + length)
					{
						if (*(uint*)p == 0x80u && p[6] == 0 && *(long*)(p + 8) == 0L)
						{
							return (uint)(*(ulong*)(p + 16) & 0xFFFFFFFFFFFFuL);
						}
						int step = *(ushort*)(p + 4);
						if (step < 26)
						{
							return 0u;
						}
						p += step;
					}
					return 0u;
				}
				at += size;
			}
			return 0u;
		}

		public void Dispose() => NativeMemory.Free(_buffer);
	}

	// The whole table, in the order it lies on the disk. by: what was found, at the number of each file. null: it cannot be read this way.
	internal static Seen[]? ReadAll(SafeFileHandle volume)
	{
		Facts f;
		if (!DeviceIoControl(volume, 0x00090064u, null, 0u, &f, (uint)sizeof(Facts), out uint got, 0) || got < 64 || f.Record is < 512 or > 16384 || f.Cluster <= 0 || f.Sector <= 0)
		{
			return null;
		}
		List<(long At, long Clusters)>? runs = Runs(volume, f);
		if (runs == null)
		{
			return null;
		}
		long records = f.TableBytes / f.Record;
		if (records > 400000000L)
		{
			return null;
		}
		Seen[] by = new Seen[records];
		const int Piece = 1 << 20;
		byte* buffer = (byte*)NativeMemory.AlignedAlloc(Piece, 4096);
		try
		{
			long number = 0;
			int whole = Math.Max(f.Record, f.Cluster);
			fixed (Seen* all = by)
			{
				foreach ((long at, long clusters) in runs)
				{
					long from = at * f.Cluster, left = clusters * f.Cluster;
					while (left > 0 && number < records)
					{
						int want = (int)Math.Min(left, Piece / whole * whole);
						NativeOverlapped where = new NativeOverlapped { Low = (uint)from, High = (uint)(from >> 32) };
						if (!ReadFile(volume, buffer, (uint)want, out uint read, &where) || read < want)
						{
							return null;
						}
						for (int i = 0; i + f.Record <= want && number < records; i += f.Record, number++)
						{
							byte* r = buffer + i;
							if (!Mend(r, f.Record, f.Sector))
							{
								continue;
							}
							int said = Parse(r, f.Record, (uint)number, out uint whose, out Seen s);
							if (said == 0 || whose >= records)
							{
								continue;
							}
							if ((said & 1) != 0)
							{
								all[whose].Size = s.Size;
							}
							if ((said & 2) != 0 && whose == number)
							{
								all[whose].When = s.When;
							}
						}
						from += want;
						left -= want;
					}
				}
			}
			return number >= records ? by : null;
		}
		finally
		{
			NativeMemory.AlignedFree(buffer);
		}
	}

	// Where the table lies: its own first record tells it. null: in so many pieces that the first record does not hold them all.
	private static List<(long, long)>? Runs(SafeFileHandle volume, in Facts f)
	{
		byte* b = stackalloc byte[16384 + 12];
		long zero = 0;
		if (!DeviceIoControl(volume, 0x00090068u, &zero, 8u, b, 16384 + 12, out uint got, 0) || got < 64)
		{
			return null;
		}
		byte* r = b + 12;
		int end = Math.Min(*(int*)(b + 8), *(int*)(r + 24));
		for (int at = *(ushort*)(r + 20); at + 24 <= end;)
		{
			byte* a = r + at;
			uint kind = *(uint*)a;
			int size = *(int*)(a + 4);
			if (kind == 0xFFFFFFFFu || size < 24 || at + size > end)
			{
				return null;
			}
			if (kind == 0x80u && a[9] == 0 && a[8] != 0)
			{
				List<(long, long)> runs = new List<(long, long)>();
				long lcn = 0, clusters = 0;
				byte* p = a + *(ushort*)(a + 32), last = a + size;
				while (p < last && *p != 0)
				{
					int n = *p & 15, m = *p >> 4;
					p++;
					if (n == 0 || n > 8 || m == 0 || m > 8 || p + n + m > last)
					{
						return null;
					}
					long count = 0, step = 0;
					for (int i = 0; i < n; i++) count |= (long)p[i] << (8 * i);
					p += n;
					for (int i = 0; i < m; i++) step |= (long)p[i] << (8 * i);
					if (m < 8 && (p[m - 1] & 0x80) != 0) step |= -1L << (8 * m);
					p += m;
					lcn += step;
					runs.Add((lcn, count));
					clusters += count;
				}
				return clusters * f.Cluster >= f.TableBytes ? runs : null;
			}
			at += size;
		}
		return null;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct NativeOverlapped { public nint A, B; public uint Low, High; public nint Event; }

	[StructLayout(LayoutKind.Sequential)]
	private struct FileId { public uint Size, Kind; public ulong Id, More; }

	[DllImport("kernel32.dll", SetLastError = true)] private static extern SafeFileHandle OpenFileById(SafeFileHandle volume, FileId* which, uint access, uint share, nint security, uint flags);
	[DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetFileSizeEx(SafeFileHandle file, out long size);
	[DllImport("kernel32.dll", SetLastError = true)] private static extern bool ReadFile(SafeFileHandle file, void* into, uint bytes, out uint got, NativeOverlapped* where);
	[DllImport("kernel32.dll", SetLastError = true)] private static extern bool DeviceIoControl(SafeFileHandle device, uint code, void* input, uint inputSize, void* output, uint outputSize, out uint got, nint overlapped);
}
