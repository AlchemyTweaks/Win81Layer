#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Win81Layer;

// What a list of names does not say: size, date and place in the order of names of every file, 12 bytes each, in the same order as the
// names. C-0013.facts belongs to C-0013.names. Like the names it is read where it lies. It is made only for those who use Find files,
// and a list without one goes on working as before.
internal sealed unsafe class SeekFacts : IDisposable
{
	// Size: 40 bits, up to 1 TB. Rank: 24 bits, the place of the name among all names of the drive.
	internal struct Fact
	{
		public uint Low, When, Mix;

		internal readonly long Size => Low | (long)(Mix >> 24) << 32;

		internal readonly int Rank => (int)(Mix & MostRank);

		internal static Fact Of(SeekVolume.Seen s, uint rank)
		{
			long size = Math.Clamp(s.Size, 0L, MostSize);
			return new Fact { Low = (uint)size, When = s.When, Mix = (uint)(size >> 32) << 24 | rank };
		}
	}

	internal const uint MostRank = 0xFFFFFF;

	internal const long MostSize = (1L << 40) - 1L;

	[StructLayout(LayoutKind.Sequential)]
	internal struct Header { public uint Magic, Version; public int Count; public uint Ranked; public ulong Journal; public long Next, Of, Made; }

	private const uint Magic = 0x54434146, Version = 2;   // (1: on disks with sectors of 4096 bytes all of it was zero)

	internal static bool QaOld;   // the tests: lists that an earlier run has written are still good

	internal readonly Header Head;

	internal readonly Fact* At;

	internal bool Ranked => Head.Ranked != 0;

	private readonly MemoryMappedFile _map;

	private readonly MemoryMappedViewAccessor _view;

	private SeekFacts(MemoryMappedFile map, MemoryMappedViewAccessor view, byte* p)
	{
		(_map, _view) = (map, view);
		Head = *(Header*)p;
		At = (Fact*)(p + sizeof(Header));
	}

	internal static string PathFor(string names) => Path.ChangeExtension(names, ".facts");

	// null: there are none, or they belong to another list.
	internal static SeekFacts? Open(NamesFile names)
	{
		MemoryMappedFile? map = null;
		MemoryMappedViewAccessor? view = null;
		try
		{
			string path = PathFor(names.Path);
			if (!File.Exists(path))
			{
				return null;
			}
			FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
			long size = file.Length;
			if (size != sizeof(Header) + (long)names.Count * sizeof(Fact))
			{
				file.Dispose();
				return null;
			}
			map = MemoryMappedFile.CreateFromFile(file, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: false);
			view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
			byte* p = null;
			view.SafeMemoryMappedViewHandle.AcquirePointer(ref p);
			Header h = *(Header*)p;
			if (h.Magic != Magic || (h.Version != Version && !(QaOld && h.Version == 1)) || !Whole(h, (Fact*)(p + sizeof(Header))) || h.Count != names.Count || h.Of != names.Head.Made || h.Next != names.Head.Next || h.Journal != names.Head.Journal)
			{
				view.SafeMemoryMappedViewHandle.ReleasePointer();
				view.Dispose();
				map.Dispose();
				return null;
			}
			return new SeekFacts(map, view, p);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			view?.Dispose();
			map?.Dispose();
			return null;
		}
	}

	// No two names have the same place: when the last two have, a power failure has cut it short and there are only zeros.
	internal static bool Whole(in Header h, Fact* at) => h.Ranked == 0 || h.Count < 2 || at[h.Count - 1].Rank != at[h.Count - 2].Rank;

	public void Dispose()
	{
		_view.SafeMemoryMappedViewHandle.ReleasePointer();
		_view.Dispose();
		_map.Dispose();
	}

	// ----- writing

	// The text by which a name is found and sorted: as it is, or its simple form when it has other than plain letters.
	internal static byte* Text(NamesFile f, int i, out int length)
	{
		if ((f.Traits[i].Kind & NamesFile.Wide) == 0)
		{
			length = (int)(f.At[i + 1] - f.At[i]) - 1;
			return f.Names + f.At[i];
		}
		int low = 0, high = f.Head.Wide - 1;
		while (low < high)
		{
			int mid = (low + high) >>> 1;
			if (f.WideIndex[mid] < (uint)i) low = mid + 1; else high = mid;
		}
		length = (int)(f.WideAt[low + 1] - f.WideAt[low]) - 1;
		return f.WideNames + f.WideAt[low];
	}

	internal readonly struct Names(NamesFile f) : SeekOrder.IText
	{
		public byte* Text(int item, out int length) => SeekFacts.Text(f, item, out length);
	}

	internal static void Write(NamesFile names, Fact[] facts, bool ranked)
	{
		string path = PathFor(names.Path), draft = path + ".new";
		Header h = new Header { Magic = Magic, Version = Version, Count = names.Count, Ranked = ranked ? 1u : 0u, Journal = names.Head.Journal, Next = names.Head.Next, Of = names.Head.Made, Made = DateTime.UtcNow.Ticks };
		using (FileStream f = new FileStream(draft, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
		{
			f.SetLength(sizeof(Header) + (long)facts.Length * sizeof(Fact));
			f.Write(new ReadOnlySpan<byte>(&h, sizeof(Header)));
			f.Write(MemoryMarshal.AsBytes(facts.AsSpan()));
			f.Flush(true);
		}
		File.Move(draft, path, overwrite: true);
	}

	// The place of every name in the order of all. was, kept: an earlier list and its order; what it knows is not sorted again.
	internal static bool Rank(NamesFile now, Fact[] facts, NamesFile? was = null, SeekFacts? kept = null)
	{
		int count = now.Count;
		if (count > MostRank)
		{
			return false;
		}
		int[] order = new int[count];
		int from = 0;
		if (was != null && kept is { Ranked: true })
		{
			// the names that are still the same, in the order they had
			int[] old = new int[was.Count];
			Array.Fill(old, -1);
			bool[] stays = new bool[count];
			for (int i = 0, k = 0; i < count && k < was.Count;)
			{
				uint a = now.Rec[i], b = was.Rec[k];
				if (a == b)
				{
					uint n = now.At[i + 1] - now.At[i];
					if (n == was.At[k + 1] - was.At[k] && new ReadOnlySpan<byte>(now.Names + now.At[i], (int)n).SequenceEqual(new ReadOnlySpan<byte>(was.Names + was.At[k], (int)n)))
					{
						old[kept.At[k].Rank] = i;
						stays[i] = true;
					}
					i++;
					k++;
				}
				else if (a < b) i++; else k++;
			}
			int[] steady = new int[count];
			int held = 0;
			foreach (int i in old)
			{
				if (i >= 0)
				{
					steady[held++] = i;
				}
			}
			int[] fresh = new int[count - held];
			for (int i = 0, k = 0; i < count; i++)
			{
				if (!stays[i])
				{
					fresh[k++] = i;
				}
			}
			SeekOrder.ByName(fresh, 0, fresh.Length, new Names(now));
			int at = 0;
			foreach (int f in fresh)
			{
				byte* t = Text(now, f, out int n);
				int low = at, high = held;
				while (low < high)
				{
					int mid = (low + high) >>> 1;
					byte* u = Text(now, steady[mid], out int m);
					if (SeekOrder.Compare(u, m, t, n) <= 0) low = mid + 1; else high = mid;
				}
				Array.Copy(steady, at, order, from, low - at);
				from += low - at;
				at = low;
				order[from++] = f;
			}
			Array.Copy(steady, at, order, from, held - at);
		}
		else
		{
			for (int i = 0; i < count; i++)
			{
				order[i] = i;
			}
			SeekOrder.ByName(order, 0, count, new Names(now));
		}
		for (int r = 0; r < count; r++)
		{
			ref Fact f = ref facts[order[r]];
			f.Mix = f.Mix & ~MostRank | (uint)r;
		}
		return true;
	}

	// ----- the helper's part: beside the names it writes what belongs to them. A drive is asked for with a small letter when this is
	// wanted; a drive that has it already keeps it.

	internal sealed class Step : IDisposable
	{
		private readonly NamesFile? _was;

		private readonly SeekFacts? _kept;

		private readonly bool _wanted;

		// Before the new names are written, for what is there goes away then.
		internal Step(string folder, char asked)
		{
			_was = NamesFile.Latest(folder, char.ToUpperInvariant(asked)) is string last ? NamesFile.Open(last) : null;
			_kept = _was == null ? null : SeekFacts.Open(_was);
			_wanted = char.IsLower(asked) || _kept != null || (_was != null && File.Exists(PathFor(_was.Path)));   // (also when they are of an older kind)
		}

		// How it was done, for the log.
		internal string After(string folder, char letter, SafeFileHandle volume, ulong journal, long first)
		{
			if (!_wanted || NamesFile.Latest(folder, letter) is not string latest || NamesFile.Open(latest) is not NamesFile now)
			{
				return "";
			}
			using (now)
			{
				string how = "changed";
				long began = System.Diagnostics.Stopwatch.GetTimestamp();
				Fact[] facts = new Fact[now.Count];
				HashSet<uint>? changed = null;
				if (_kept != null && _kept.Head.Journal == journal && _kept.Head.Next >= first)
				{
					changed = new HashSet<uint>();
					int most = now.Count / 8;   // (one file asked for costs as much as five in passing)
					if (SeekVolume.Changes(volume, journal, _kept.Head.Next, SeekVolume.Made | SeekVolume.Named | SeekVolume.Written, (rec, _, _, _, _) => changed.Add(rec)) < 0 || changed.Count > most)
					{
						changed = null;
					}
				}
				if (changed != null)
				{
					using SeekVolume.Asker ask = new SeekVolume.Asker(volume);
					NamesFile was = _was!;
					for (int i = 0, k = 0; i < now.Count; i++)
					{
						uint rec = now.Rec[i];
						while (k < was.Count && was.Rec[k] < rec) k++;
						if (k < was.Count && was.Rec[k] == rec && !changed.Contains(rec))
						{
							facts[i] = _kept!.At[k];
						}
						else
						{
							ask.Of(rec, out SeekVolume.Seen s);
							facts[i] = Fact.Of(s, 0u);
						}
					}
				}
				else
				{
					how = "read";
					if (SeekVolume.ReadAll(volume) is not SeekVolume.Seen[] all)
					{
						return "not readable";
					}
					FileNamesHelper.QaSaid?.Invoke($"{letter} file table read in {System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds:0}");
					int alone = 0;
					using SeekVolume.Asker ask = new SeekVolume.Asker(volume);
					for (int i = 0; i < now.Count; i++)
					{
						SeekVolume.Seen s = now.Rec[i] < all.Length ? all[now.Rec[i]] : default;
						if (s.When == 0u && s.Size == 0L)
						{
							alone++;
							ask.Of(now.Rec[i], out s);   // (its record was being written just then: Windows itself tells it)
						}
						facts[i] = Fact.Of(s, 0u);
					}
					FileNamesHelper.QaSaid?.Invoke($"{letter} {alone} asked about alone, {System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds:0}");
				}
				double read = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;
				bool ranked = Rank(now, facts, _was, _kept);
				double order = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds - read;
				Write(now, facts, ranked);
				return $"{how} in {read:0}, sorted in {order:0}";
			}
		}

		public void Dispose()
		{
			_kept?.Dispose();
			_was?.Dispose();
		}
	}

	// What is left of lists that are gone.
	internal static void Clean(string folder, char letter)
	{
		if (NamesFile.Latest(folder, letter) is not string latest)
		{
			return;
		}
		foreach (string f in Directory.EnumerateFiles(folder, letter + "-*.facts"))
		{
			if (!string.Equals(f, PathFor(latest), StringComparison.OrdinalIgnoreCase))
			{
				try { File.Delete(f); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
			}
		}
	}
}
