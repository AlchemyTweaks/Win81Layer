#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Win81Layer;

// One drive's list of names as it lies on the disk: the numbers of the files in rising order, of the folder each is in,
// where its name begins, what it is, and all names one after the other. It is read in place, never loaded.
internal sealed unsafe class NamesFile : IDisposable
{
	internal const byte Dir = 1, Hidden = 2, Wide = 4;

	internal const byte Own = 0, Programs = 1, System = 2, Data = 3, Deep = 4;

	internal struct Trait { public ushort Late; public byte Kind, Place; }

	[StructLayout(LayoutKind.Sequential)]
	internal struct Header
	{
		public uint Magic, Version;
		public int Count, Wide;
		public ulong Journal;
		public long Next, NameBytes, WideBytes, Made, Disk;   // Disk: the serial number of the disk; 0: not known (always so in lists from before it was written)
	}

	private const uint Magic = 0x534D414E, Version = 2, Oldest = 1;   // (1: the same file, with other places for some folders; it is made new in a quiet minute)

	internal readonly string Path;

	internal readonly Header Head;

	internal readonly uint* Rec, Parent, At, WideIndex, WideAt;

	internal readonly Trait* Traits;

	internal readonly byte* Names, WideNames;

	private readonly MemoryMappedFile _map;

	private readonly MemoryMappedViewAccessor _view;

	internal int Count => Head.Count;

	private NamesFile(string path, MemoryMappedFile map, MemoryMappedViewAccessor view, byte* p)
	{
		(Path, _map, _view) = (path, map, view);
		Head = *(Header*)p;
		p += sizeof(Header);
		Rec = (uint*)p;
		Parent = Rec + Head.Count;
		At = Parent + Head.Count;
		Traits = (Trait*)(At + Head.Count + 1);
		WideIndex = (uint*)(Traits + Head.Count);
		WideAt = WideIndex + Head.Wide;
		Names = (byte*)(WideAt + Head.Wide + 1);
		WideNames = Names + Head.NameBytes;
	}

	private static long SizeOf(in Header h) => sizeof(Header) + 4L * h.Count * 4 + 4 + 4L * h.Wide * 2 + 4 + h.NameBytes + h.WideBytes;

	// letter: the drive it is wanted for; a list of another disk that had this letter once is none then.
	internal static NamesFile? Open(string path, char letter = '\0')
	{
		MemoryMappedFile? map = null;
		MemoryMappedViewAccessor? view = null;
		try
		{
			FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
			long size = file.Length;
			if (size < sizeof(Header) + 8)
			{
				file.Dispose();
				return null;
			}
			map = MemoryMappedFile.CreateFromFile(file, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: false);
			view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
			byte* p = null;
			view.SafeMemoryMappedViewHandle.AcquirePointer(ref p);
			Header h = *(Header*)p;
			if (h.Magic != Magic || h.Version is < Oldest or > Version || h.Count < 0 || h.Wide < 0 || h.NameBytes < 0 || h.WideBytes < 0 || SizeOf(h) != size || !Whole(p) || (letter != '\0' && !Fits(h, letter)))
			{
				view.SafeMemoryMappedViewHandle.ReleasePointer();
				view.Dispose();
				map.Dispose();
				return null;
			}
			NamesFile f = new NamesFile(path, map, view, p);
			Range all = new Range { At = (nint)p, Size = (nint)size };
			PrefetchVirtualMemory(GetCurrentProcess(), 1, &all, 0);   // in one go, not page by page under the first search
			return f;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			view?.Dispose();
			map?.Dispose();
			return null;
		}
	}

	// A list that a power failure cut short has its full length, with zeros from somewhere on: then its ends do not say what its head says.
	internal static bool Whole(byte* p)
	{
		Header h = *(Header*)p;
		uint* at = (uint*)(p + sizeof(Header)) + 2L * h.Count, wide = at + 2L * h.Count + 1 + h.Wide;
		byte* names = (byte*)(wide + h.Wide + 1);
		// (the last letter of the last name; a name without letters has none)
		static bool Ends(uint* from, long count, byte* of, long bytes) => from[count] == bytes && (count == 0 || from[count - 1] + 2L > bytes || of[bytes - 2] != 0);
		return Ends(at, h.Count, names, h.NameBytes) && Ends(wide, h.Wide, names + h.NameBytes, h.WideBytes);
	}

	internal static bool Old(Header h) => h.Version < Version;

	// Two backup disks can take turns as E:. Asked without any rights; where one of the two numbers is not known the list is taken as it is.
	internal static bool Fits(in Header h, char letter) => h.Disk == 0L || Volume.Serial(letter) is not uint now || now == h.Disk;

	// Only its first lines, to see how old it is.
	internal static Header? Peek(string path)
	{
		try
		{
			using FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1);
			Header h;
			return f.Read(new Span<byte>(&h, sizeof(Header))) == sizeof(Header) && h.Magic == Magic && h.Version is >= Oldest and <= Version ? h : null;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	public void Dispose()
	{
		_view.SafeMemoryMappedViewHandle.ReleasePointer();
		_view.Dispose();
		_map.Dispose();
	}

	internal string Name(int i) => Encoding.UTF8.GetString(Names + At[i], (int)(At[i + 1] - At[i]) - 1);

	internal int Find(uint rec)
	{
		int low = 0, high = Head.Count - 1;
		while (low <= high)
		{
			int mid = (low + high) >>> 1;
			uint r = Rec[mid];
			if (r == rec)
			{
				return mid;
			}
			if (r < rec) low = mid + 1; else high = mid - 1;
		}
		return -1;
	}

	// ----- the newest list of a drive: C-0123.names. A list that is being read cannot be replaced, so each gets a name of its own.

	private static IEnumerable<(string Path, long Number)> All(string folder, char letter)
	{
		if (!Directory.Exists(folder))
		{
			yield break;
		}
		foreach (string f in Directory.EnumerateFiles(folder, letter + "-*.names"))
		{
			if (long.TryParse(global::System.IO.Path.GetFileNameWithoutExtension(f).AsSpan(2), out long n))
			{
				yield return (f, n);
			}
		}
	}

	internal static string? Latest(string folder, char letter) => All(folder, letter).OrderByDescending(f => f.Number).Select(f => f.Path).FirstOrDefault();

	internal static void Clean(string folder, char letter)
	{
		foreach ((string path, _) in All(folder, letter).OrderByDescending(f => f.Number).Skip(1))
		{
			try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
		}
	}

	// ----- writing one

	internal sealed class Maker
	{
		internal uint[] Rec = new uint[1 << 18], Parent = new uint[1 << 18], At = new uint[1 << 18];

		internal Trait[] Traits = new Trait[1 << 18];

		internal byte[] Names = new byte[1 << 23];

		internal int Count;

		internal int Unread;   // places in the table of the drive that could not be read

		internal long Bytes;

		internal void Add(uint rec, uint parent, ReadOnlySpan<char> name, Trait t)
		{
			int most = Encoding.UTF8.GetMaxByteCount(name.Length) + 1;
			Room(most);
			int n = Encoding.UTF8.GetBytes(name, Names.AsSpan((int)Bytes));
			if (n != name.Length)
			{
				t.Kind |= Wide;
			}
			Put(rec, parent, n, t);
		}

		internal void Add(uint rec, uint parent, ReadOnlySpan<byte> name, Trait t)
		{
			Room(name.Length + 1);
			name.CopyTo(Names.AsSpan((int)Bytes));
			Put(rec, parent, name.Length, t);
		}

		private void Room(int more)
		{
			if (Count == Rec.Length)
			{
				Array.Resize(ref Rec, Count * 2);
				Array.Resize(ref Parent, Count * 2);
				Array.Resize(ref At, Count * 2);
				Array.Resize(ref Traits, Count * 2);
			}
			if (Bytes + more > Names.Length)
			{
				Array.Resize(ref Names, (int)Math.Min(Array.MaxLength, Names.Length * 2L));
			}
		}

		private void Put(uint rec, uint parent, int bytes, Trait t)
		{
			(Rec[Count], Parent[Count], At[Count], Traits[Count]) = (rec, parent, (uint)Bytes, t);
			Bytes += bytes;
			Names[Bytes++] = 0;
			Count++;
		}

		private int Find(uint rec)
		{
			int i = Array.BinarySearch(Rec, 0, Count, rec);
			return i < 0 ? -1 : i;
		}

		private ReadOnlySpan<byte> Name(int i) => Names.AsSpan((int)At[i], (int)((i + 1 < Count ? At[i + 1] : Bytes) - At[i]) - 1);

		// Whether a file lies among the user's own or in a part of the drive that is hardly ever meant.
		internal void Place()
		{
			byte[] known = new byte[Count];   // 0: not known yet, else the place + 1
			List<int> way = new List<int>();
			for (int i = 0; i < Count; i++)
			{
				if ((Traits[i].Kind & Dir) == 0)
				{
					continue;
				}
				way.Clear();
				int at = i;
				byte place = Own;
				bool root = false;
				while (true)
				{
					if (known[at] != 0)
					{
						place = (byte)(known[at] - 1);
						break;
					}
					way.Add(at);
					if (Parent[at] == Volume.Root || way.Count > 300)
					{
						root = true;
						break;
					}
					int up = Find(Parent[at]);
					if (up < 0)
					{
						break;
					}
					at = up;
				}
				for (int k = way.Count - 1; k >= 0; k--)
				{
					place = PlaceIn(place, Name(way[k]), root && k == way.Count - 1);
					known[way[k]] = (byte)(place + 1);
				}
			}
			for (int i = 0; i < Count; i++)
			{
				if ((Traits[i].Kind & Dir) != 0)
				{
					Traits[i].Place = (byte)(known[i] - 1);
				}
				else
				{
					int up = Parent[i] == Volume.Root ? -1 : Find(Parent[i]);
					Traits[i].Place = up < 0 ? Own : (byte)(known[up] - 1);
				}
			}
		}

		internal void Write(string folder, char letter, ulong journal, long next, long disk)
		{
			List<uint> wideIndex = new List<uint>(), wideAt = new List<uint>();
			MemoryStream wide = new MemoryStream();
			for (int i = 0; i < Count; i++)
			{
				if ((Traits[i].Kind & Wide) != 0)
				{
					wideIndex.Add((uint)i);
					wideAt.Add((uint)wide.Length);
					wide.Write(Encoding.UTF8.GetBytes(NameQuery.Fold(Encoding.UTF8.GetString(Name(i)))));
					wide.WriteByte(0);
				}
			}
			wideAt.Add((uint)wide.Length);
			Header h = new Header { Magic = Magic, Version = Version, Count = Count, Wide = wideIndex.Count, Journal = journal, Next = next, NameBytes = Bytes, WideBytes = wide.Length, Made = DateTime.UtcNow.Ticks, Disk = disk };
			Directory.CreateDirectory(folder);
			string? last = Latest(folder, letter);
			long number = last == null ? 1 : long.Parse(global::System.IO.Path.GetFileNameWithoutExtension(last).AsSpan(2)) + 1;
			string path = global::System.IO.Path.Combine(folder, $"{letter}-{number:0000}.names"), draft = path + ".new";
			using (FileStream f = new FileStream(draft, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
			{
				f.SetLength(SizeOf(h));
				f.Write(new ReadOnlySpan<byte>(&h, sizeof(Header)));
				f.Write(MemoryMarshal.AsBytes(Rec.AsSpan(0, Count)));
				f.Write(MemoryMarshal.AsBytes(Parent.AsSpan(0, Count)));
				f.Write(MemoryMarshal.AsBytes(At.AsSpan(0, Count)));
				uint end = (uint)Bytes;
				f.Write(new ReadOnlySpan<byte>(&end, 4));
				f.Write(MemoryMarshal.AsBytes(Traits.AsSpan(0, Count)));
				f.Write(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(wideIndex)));
				f.Write(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(wideAt)));
				f.Write(Names.AsSpan(0, (int)Bytes));
				f.Write(wide.GetBuffer().AsSpan(0, (int)wide.Length));
				f.Flush(true);   // (on the disk before it takes the place of the list before it)
			}
			File.Move(draft, path);
			Clean(folder, letter);
		}
	}

	internal static byte PlaceIn(byte above, ReadOnlySpan<byte> name, bool root)
	{
		if (above == Deep)
		{
			return Deep;
		}
		string n = name.Length > 40 ? "" : Encoding.UTF8.GetString(name).ToLowerInvariant();
		if (root)
		{
			return n switch
			{
				"windows" => System,
				"program files" or "program files (x86)" => Programs,
				"programdata" => Data,
				"system volume information" or "recovery" or "windows.old" => Deep,
				_ => n.StartsWith('$') ? Deep : Own
			};
		}
		if (n == "winsxs")
		{
			return Deep;   // (also in the folder of another Windows)
		}
		if (above == System && n is "installer" or "servicing" or "softwaredistribution")
		{
			return Deep;
		}
		return n is "appdata" or "node_modules" or ".git" or "__pycache__" or ".cache" or "cache" or ".nuget" or "site-packages" && above != System ? Data : above;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Range { public nint At, Size; }

	[DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();
	[DllImport("kernel32.dll")] private static extern bool PrefetchVirtualMemory(nint process, nuint count, Range* ranges, uint flags);
}

// The file system's own table of names and its journal of changes, by the documented calls. Needs administrator rights.
internal static unsafe class Volume
{
	internal const uint Root = 5;   // the number of a drive's topmost folder

	internal struct JournalFacts { public ulong Id; public long First, Next, Most; }

	internal static SafeFileHandle Open(char letter) => CreateFileW(@"\\.\" + letter + ":", 0x80000000u, 7u, IntPtr.Zero, 3u, 0u, IntPtr.Zero);

	internal static Func<char, uint?>? QaSerial;   // the tests: disks that are made up

	// The number a disk got when it was formatted. null: it does not say one.
	internal static uint? Serial(char letter)
	{
		if (QaSerial != null)
		{
			return QaSerial(letter);
		}
		uint serial;
		return GetVolumeInformationW(letter + ":\\", null, 0u, &serial, null, null, null, 0u) && serial != 0u ? serial : null;
	}

	internal static bool Journal(SafeFileHandle volume, out JournalFacts facts)
	{
		long* data = stackalloc long[10];
		facts = default;
		if (!DeviceIoControl(volume, 0x000900F4u, null, 0u, data, 80u, out uint got, IntPtr.Zero) || got < 56)
		{
			return false;
		}
		facts = new JournalFacts { Id = (ulong)data[0], First = data[1], Next = data[2], Most = data[5] };
		return true;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Record
	{
		public uint Length;
		public ushort Major, Minor;
		public ulong File, Parent;
		public long Usn, Time;
		public uint Reason, Source, Security, Attributes;
		public ushort NameLength, NameAt;
	}

	// One piece of the table, from the number in ask on: how many bytes came, and why none did.
	internal delegate uint Piece(long* ask, byte* into, uint room, out int error);

	internal static bool ReadAll(SafeFileHandle volume, long next, NamesFile.Maker into) => ReadAll((long* ask, byte* b, uint room, out int error) =>
	{
		bool good = DeviceIoControl(volume, 0x000900B3u, ask, 24u, b, room, out uint got, IntPtr.Zero);
		error = good ? 0 : Marshal.GetLastPInvokeError();
		return good ? got : 0u;
	}, next, into);

	// All names of the drive, in rising order of their numbers. next: where the journal stood before. False: it was not read to its end, and
	// what there is of it is no list. A spot that cannot be read is stepped over, for a disk with one bad place still has all its other files.
	internal static bool ReadAll(Piece read, long next, NamesFile.Maker into)
	{
		const int End = 38, Crc = 23, Device = 1117, Corrupt = 1392, Most = 64;
		long* ask = stackalloc long[3] { 0, 0, long.MaxValue };
		long over = 64L;
		byte[] buffer = new byte[1 << 20];
		double span = Math.Log(1.0 + Math.Max(1, next));
		fixed (byte* b = buffer)
		{
			while (true)
			{
				uint got = read(ask, b, (uint)buffer.Length, out int error);
				if (error is Crc or Device or Corrupt && into.Unread < Most)
				{
					into.Unread++;
					ask[0] += over;
					over = Math.Min(over * 2L, 4096L);
					continue;
				}
				if (error != 0 || got <= 8)
				{
					return error is 0 or End;
				}
				over = 64L;
				for (uint at = 8; at + sizeof(Record) - 4 <= got;)
				{
					Record* r = (Record*)(b + at);
					if (r->Length == 0)
					{
						break;
					}
					uint rec = (uint)(r->File & 0xFFFFFFFFFFFF);
					if (r->Major == 2 && rec >= 24)   // (below: the file system's own)
					{
						double late = 1.0 - Math.Log(1.0 + Math.Max(0, next - r->Usn)) / span;
						into.Add(rec, (uint)(r->Parent & 0xFFFFFFFFFFFF), new ReadOnlySpan<char>((char*)((byte*)r + r->NameAt), r->NameLength / 2), new NamesFile.Trait { Late = (ushort)(Math.Clamp(late, 0.0, 1.0) * 65535.0), Kind = KindOf(r->Attributes) });
					}
					at += r->Length;
				}
				if (*(long*)b == ask[0])
				{
					return true;
				}
				ask[0] = *(long*)b;
			}
		}
	}

	private static byte KindOf(uint attributes) => (byte)(((attributes & 0x10) != 0 ? NamesFile.Dir : 0) | ((attributes & 0x6) != 0 ? NamesFile.Hidden : 0));

	// What came, went and was named anew from there on. The place up to which it has read, or -1: the journal is gone.
	// linked: files that got or lost one of several names, and their kind. The journal does not say which names are left.
	internal static long Changes(SafeFileHandle volume, ulong journal, long from, Dictionary<uint, FileNames.Change> into, Dictionary<uint, byte>? linked = null)
	{
		long* ask = stackalloc long[5];
		byte[] buffer = global::System.Buffers.ArrayPool<byte>.Shared.Rent(1 << 18);
		try
		{
			fixed (byte* b = buffer)
			{
				while (true)
				{
					ask[0] = from;
					ask[1] = 0x100 | 0x200 | 0x2000 | (linked != null ? 0x10000 : 0);   // made, deleted, new name, other names beside it
					ask[2] = ask[3] = 0;
					ask[4] = (long)journal;
					if (!DeviceIoControl(volume, 0x000900BBu, ask, 40u, b, 1u << 18, out uint got, IntPtr.Zero))
					{
						return -1;
					}
					for (uint at = 8; at + sizeof(Record) - 4 <= got;)
					{
						Record* r = (Record*)(b + at);
						if (r->Length == 0)
						{
							break;
						}
						uint rec = (uint)(r->File & 0xFFFFFFFFFFFF);
						if (r->Major == 2 && rec >= 24 && linked != null && (r->Reason & 0x10000) != 0)
						{
							linked[rec] = KindOf(r->Attributes);
						}
						if (r->Major == 2 && rec >= 24 && (r->Reason & 0x2300) != 0)
						{
							into[rec] = (r->Reason & 0x200) != 0
								? new FileNames.Change(0, "", default, true)
								: new FileNames.Change((uint)(r->Parent & 0xFFFFFFFFFFFF), new string((char*)((byte*)r + r->NameAt), 0, r->NameLength / 2), new NamesFile.Trait { Late = 65535, Kind = KindOf(r->Attributes) }, false);
						}
						at += r->Length;
					}
					long next = got >= 8 ? *(long*)b : from;
					if (got <= 8 || next == from)
					{
						return next;
					}
					from = next;
				}
			}
		}
		finally
		{
			global::System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
		}
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool GetVolumeInformationW(string root, char* name, uint nameRoom, uint* serial, uint* longest, uint* flags, char* system, uint systemRoom);
	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint how, uint flags, nint template);
	[DllImport("kernel32.dll", SetLastError = true)] private static extern bool DeviceIoControl(SafeFileHandle device, uint code, void* input, uint inputSize, void* output, uint outputSize, out uint got, nint overlapped);
}
