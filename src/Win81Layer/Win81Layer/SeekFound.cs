#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Win81Layer;

internal enum SeekSort { Best, Name, Folder, Size, Changed, Kind }

// All hits of one search as numbers of files, in their order. Once made it does not change; who uses it holds it (Hold, Dispose).
internal sealed unsafe class SeekFound : IDisposable
{
	private readonly SeekRoom _room;

	private int _held = 1;

	internal readonly int* All;

	internal readonly int Count;

	internal SeekSort Sort;

	internal SeekRoom? Fit;   // beside each hit how well it fits (ushort); only between finding and sorting

	internal SeekFound(SeekRoom room, int count)
	{
		(_room, Count) = (room, count);
		All = (int*)room.P;
	}

	internal SeekFound Hold()
	{
		Interlocked.Increment(ref _held);
		return this;
	}

	public void Dispose()
	{
		if (Interlocked.Decrement(ref _held) == 0)
		{
			_room.Dispose();
			Fit?.Dispose();
			Fit = null;
		}
	}

	internal int At(int row, bool down) => All[down ? Count - 1 - row : row];

	// Where a file stands, or -1.
	internal int RowOf(int number, bool down)
	{
		int i = new ReadOnlySpan<int>(All, Count).IndexOf(number);
		return i < 0 ? -1 : down ? Count - 1 - i : i;
	}
}

// How many hits there are of each group on each drive.
internal sealed class SeekCounts(int drives)
{
	internal readonly int Drives = drives;

	internal readonly int[] Of = new int[SeekGroups.Count * drives];   // (group 0 here: those of none)

	// group 0: all of them; drive -1: all of them.
	internal int In(int group, int drive)
	{
		int sum = 0;
		for (int i = 0; i < Of.Length; i++)
		{
			sum += (group == 0 || i / Drives == group) && (drive < 0 || i % Drives == drive) ? Of[i] : 0;
		}
		return sum;
	}

	internal unsafe void Add(SeekBase b, int r, int n)
	{
		SeekEntry e = SeekEntry.Of(b, r);
		Of[SeekGroups.Of(e.Text, e.Length, e.Kind) * Drives + e.Drive.No] += n;
	}
}

internal static unsafe class SeekSearch
{
	private const int Part = 65536;

	// ----- finding. null: another search has come in between.

	// judge: how well each one fits is found out on the way, while its name is at hand.
	internal static SeekFound? Find(SeekBase b, SeekQuery q, CancellationToken stop, bool judge = false)
	{
		judge &= q.First != null;
		q.Begin(b);
		char only = Only(q.Root);
		List<(SeekBase.Drive Drive, int From, int To, long At)> parts = new List<(SeekBase.Drive, int, int, long)>();
		long room = 0;
		int wide = 0;
		foreach (SeekBase.Drive d in b.Drives)
		{
			if (only != 0 && d.Letter != only)
			{
				continue;
			}
			for (int i = 0; i < d.Count; i += Part)
			{
				int end = Math.Min(d.Count, i + Part);
				parts.Add((d, i, end, room));
				room += end - i;
			}
			if (q.Leads != null && d.Names.Head.Wide > 0)
			{
				parts.Add((d, -1, d.Names.Head.Wide, room));   // names with other letters are looked through in their simple form
				room += d.Names.Head.Wide;
				wide++;
			}
		}
		int items = b.ItemCount;
		if (items > 0)
		{
			parts.Add((null!, 0, items, room));
			room += items;
		}
		using SeekRoom raw = new SeekRoom(room * 4L), rawFit = new SeekRoom(judge ? room * 2L : 16L);
		nint hits = (nint)raw.P, fits = (nint)rawFit.P;
		int[] counts = new int[parts.Count];
		byte[][]? plain = q.Leads?.Where(l => l.All(x => x < 0x80)).ToArray();   // (the others are in no name that has only plain letters)
		Parallel.For(0, parts.Count, SeekOrder.Wide, (i, state) =>
		{
			if (stop.IsCancellationRequested)
			{
				state.Stop();
				return;
			}
			(SeekBase.Drive d, int from, int to, long at) = parts[i];
			Put into = new Put { At = (int*)hits + at, Fit = judge ? (ushort*)fits + at : null, Of = q, Stop = stop, Often = q.Root is { Cost: >= 200 } ? 0 : 1023 };
			counts[i] = d == null ? Fresh(b, q, to, only, into) : from < 0 ? Wide(b, d, q, into) : q.Root == null ? Every(d, from, to, into) : plain == null ? Each(b, d, q, from, to, into) : plain.Length == 1 ? Led(b, d, q, plain[0], from, to, into) : Led(b, d, q, plain, from, to, into);
		});
		if (stop.IsCancellationRequested)
		{
			return null;
		}
		q.Tell();
		long count = counts.Sum(c => (long)c);
		SeekRoom all = new SeekRoom(count * 4L);
		SeekRoom? fit = judge ? new SeekRoom(count * 2L) : null;
		long put = 0;
		for (int i = 0; i < parts.Count; i++)
		{
			long n = counts[i];
			Buffer.MemoryCopy((int*)hits + parts[i].At, (int*)all.P + put, n * 4L, n * 4L);
			if (fit != null)
			{
				Buffer.MemoryCopy((ushort*)fits + parts[i].At, (ushort*)fit.P + put, n * 2L, n * 2L);
			}
			put += n;
		}
		return new SeekFound(all, (int)count) { Fit = fit };
	}

	// Only one drive is asked for: the others are not even looked at.
	private static char Only(SeekTest? t) => t switch { SeekQuery.On o => o.Letter, SeekQuery.All a => a.Parts.Select(Only).FirstOrDefault(c => c != 0), _ => '\0' };

	// Where the hits of one part go.
	private struct Put
	{
		internal int* At;
		internal ushort* Fit;
		internal SeekQuery Of;
		internal int Count;
		internal CancellationToken Stop;
		internal int Often;   // after how many names it is asked whether the search is of any use any more; 0: a slow test, so every time

		private int _names;

		internal bool Over => (_names++ & Often) == 0 && Stop.IsCancellationRequested;

		internal void Add(ref SeekEntry e)
		{
			if (Fit != null)
			{
				Fit[Count] = (ushort)Of.Score(ref e);
			}
			At[Count++] = e.Number;
		}
	}

	private static int Every(SeekBase.Drive d, int from, int to, Put put)
	{
		int n = 0;
		int* into = put.At;
		for (int i = from; i < to; i++)
		{
			into[n] = d.Base + i;
			n += SeekBase.Drive.Is(d.Dead, i) ? 0 : 1;
		}
		return n;
	}

	private static SeekEntry Entry(SeekBase b, SeekBase.Drive d) => new SeekEntry { In = b, Drive = d };

	private static int Each(SeekBase b, SeekBase.Drive d, SeekQuery q, int from, int to, Put into)
	{
		SeekEntry e = Entry(b, d);
		NamesFile f = d.Names;
		SeekTest test = q.Root!;
		for (int i = from; i < to && !into.Over; i++)
		{
			if (SeekBase.Drive.Is(d.Dead, i))
			{
				continue;
			}
			(e.At, e.Number, e.Kind, e.Parent) = (i, d.Base + i, f.Traits[i].Kind, f.Parent[i]);
			if ((e.Kind & NamesFile.Wide) == 0)
			{
				uint at = f.At[i];
				e.Text = f.Names + at;
				e.Length = (int)(f.At[i + 1] - at) - 1;
			}
			else
			{
				e.Text = SeekFacts.Text(f, i, out e.Length);
			}
			if (test.Is(ref e))
			{
				into.Add(ref e);
			}
		}
		return into.Count;
	}

	// From one place where the piece is to the next: names without it are not even looked at.
	private static int Led(SeekBase b, SeekBase.Drive d, SeekQuery q, byte[] lead, int from, int to, Put into)
	{
		SeekEntry e = Entry(b, d);
		NamesFile f = d.Names;
		SeekTest? test = q.Root is SeekQuery.Has h && ReferenceEquals(h.Word, lead) ? null : q.Root;   // (that the piece is there is all that was asked)
		uint* at = f.At;
		long pos = at[from], last = at[to];
		int i = from;
		while ((pos = NameQuery.Next(f.Names, pos, last, lead)) >= 0 && !into.Over)
		{
			int step = 1, low = i, high = i + 1;
			while (high < to && at[high] <= pos)
			{
				low = high;
				high = Math.Min(to, high + step);
				step <<= 1;
			}
			while (high - low > 1)
			{
				int mid = (low + high) >>> 1;
				if (at[mid] <= pos) low = mid; else high = mid;
			}
			i = low;
			byte kind = f.Traits[i].Kind;
			if ((kind & NamesFile.Wide) == 0 && !SeekBase.Drive.Is(d.Dead, i))
			{
				(e.At, e.Number, e.Kind, e.Parent, e.Length) = (i, d.Base + i, kind, f.Parent[i], (int)(at[i + 1] - at[i]) - 1);
				e.Text = f.Names + at[i];
				if (test == null || test.Is(ref e))
				{
					into.Add(ref e);
				}
			}
			if (++i >= to)
			{
				break;
			}
			pos = at[i];
		}
		return into.Count;
	}

	// One of several pieces has to be there: each is looked for, and the names that have one are marked.
	private static int Led(SeekBase b, SeekBase.Drive d, SeekQuery q, byte[][] leads, int from, int to, Put into)
	{
		ulong* marks = stackalloc ulong[Part / 64];
		new Span<ulong>(marks, Part / 64).Clear();
		uint* at = d.Names.At;
		foreach (byte[] lead in leads)
		{
			long pos = at[from], last = at[to];
			for (int i = from; (pos = NameQuery.Next(d.Names.Names, pos, last, lead)) >= 0;)
			{
				int step = 1, low = i, high = i + 1;
				while (high < to && at[high] <= pos)
				{
					low = high;
					high = Math.Min(to, high + step);
					step <<= 1;
				}
				while (high - low > 1)
				{
					int mid = (low + high) >>> 1;
					if (at[mid] <= pos) low = mid; else high = mid;
				}
				marks[(low - from) >> 6] |= 1uL << ((low - from) & 63);
				i = low + 1;
				if (i >= to)
				{
					break;
				}
				pos = at[i];
			}
		}
		SeekEntry e = Entry(b, d);
		NamesFile f = d.Names;
		for (int w = 0; w < (to - from + 63) >> 6; w++)
		{
			for (ulong bits = marks[w]; bits != 0 && !into.Over; bits &= bits - 1)
			{
				int i = from + (w << 6) + System.Numerics.BitOperations.TrailingZeroCount(bits);
				byte kind = f.Traits[i].Kind;
				if ((kind & NamesFile.Wide) != 0 || SeekBase.Drive.Is(d.Dead, i))
				{
					continue;
				}
				(e.At, e.Number, e.Kind, e.Parent, e.Length) = (i, d.Base + i, kind, f.Parent[i], (int)(at[i + 1] - at[i]) - 1);
				e.Text = f.Names + at[i];
				if (q.Root!.Is(ref e))
				{
					into.Add(ref e);
				}
			}
		}
		return into.Count;
	}

	private static int Wide(SeekBase b, SeekBase.Drive d, SeekQuery q, Put into)
	{
		SeekEntry e = Entry(b, d);
		NamesFile f = d.Names;
		if (q.Leads!.Length > 1)
		{
			for (int k = 0; k < f.Head.Wide && !into.Over; k++)
			{
				int at = (int)f.WideIndex[k];
				if (SeekBase.Drive.Is(d.Dead, at))
				{
					continue;
				}
				(e.At, e.Number, e.Kind, e.Parent, e.Length) = (at, d.Base + at, f.Traits[at].Kind, f.Parent[at], (int)(f.WideAt[k + 1] - f.WideAt[k]) - 1);
				e.Text = f.WideNames + f.WideAt[k];
				if (q.Root!.Is(ref e))
				{
					into.Add(ref e);
				}
			}
			return into.Count;
		}
		byte[] lead = q.Leads[0];
		long pos = 0, last = f.WideAt[f.Head.Wide];
		int i = 0;
		while ((pos = NameQuery.Next(f.WideNames, pos, last, lead)) >= 0 && !into.Over)
		{
			while (f.WideAt[i + 1] <= pos)
			{
				i++;
			}
			int at = (int)f.WideIndex[i];
			if (!SeekBase.Drive.Is(d.Dead, at))
			{
				(e.At, e.Number, e.Kind, e.Parent, e.Length) = (at, d.Base + at, f.Traits[at].Kind, f.Parent[at], (int)(f.WideAt[i + 1] - f.WideAt[i]) - 1);
				e.Text = f.WideNames + f.WideAt[i];
				if (q.Root!.Is(ref e))
				{
					into.Add(ref e);
				}
			}
			pos = f.WideAt[i + 1];
		}
		return into.Count;
	}

	private static int Fresh(SeekBase b, SeekQuery q, int count, char only, Put into)
	{
		for (int i = 0; i < count && !into.Over; i++)
		{
			if (!b.Items[i].Gone && (only == 0 || b.Items[i].In.Letter == only))
			{
				SeekEntry e = SeekEntry.Of(b, b.Total + i);
				if (q.Root == null || q.Root.Is(ref e))
				{
					into.Add(ref e);
				}
			}
		}
		return into.Count;
	}

	internal static bool Fits(SeekBase b, SeekQuery q, int number)
	{
		if (q.Root == null)
		{
			return true;
		}
		SeekEntry e = SeekEntry.Of(b, number);
		return q.Root.Is(ref e);
	}

	// ----- a part of what was found

	// How many of each group and of each drive there are.
	internal static SeekCounts? Count(SeekBase b, SeekFound f, CancellationToken stop)
	{
		SeekCounts all = new SeekCounts(b.Drives.Length);
		Parallel.For(0, (f.Count + Part - 1) / Part, SeekOrder.Wide, () => new int[all.Of.Length], (part, state, mine) =>
		{
			if (stop.IsCancellationRequested)
			{
				state.Stop();
				return mine;
			}
			for (int i = part * Part, end = Math.Min(f.Count, i + Part); i < end; i++)
			{
				SeekEntry e = SeekEntry.Of(b, f.All[i]);
				mine[SeekGroups.Of(e.Text, e.Length, e.Kind) * all.Drives + e.Drive.No]++;
			}
			return mine;
		}, mine =>
		{
			lock (all)
			{
				for (int i = 0; i < mine.Length; i++) all.Of[i] += mine[i];
			}
		});
		return stop.IsCancellationRequested ? null : all;
	}

	// Those that a further test lets through. The given one is let go.
	internal static SeekFound Only(SeekBase b, SeekFound f, SeekTest test)
	{
		int parts = (f.Count + Part - 1) / Part;
		using SeekRoom raw = new SeekRoom(f.Count * 4L);
		nint to = (nint)raw.P;
		int[] counts = new int[parts];
		test.Begin(b);
		Parallel.For(0, parts, SeekOrder.Wide, part =>
		{
			int* into = (int*)to + part * (long)Part;
			int n = 0;
			for (int i = part * Part, end = Math.Min(f.Count, i + Part); i < end; i++)
			{
				SeekEntry e = SeekEntry.Of(b, f.All[i]);
				if (test.Is(ref e))
				{
					into[n++] = e.Number;
				}
			}
			counts[part] = n;
		});
		test.Dispose();
		f.Dispose();
		SeekRoom all = new SeekRoom(counts.Sum(c => (long)c) * 4L);
		long put = 0;
		for (int i = 0; i < parts; i++)
		{
			Buffer.MemoryCopy((int*)to + i * (long)Part, (int*)all.P + put, counts[i] * 4L, counts[i] * 4L);
			put += counts[i];
		}
		return new SeekFound(all, (int)put);
	}

	// Names that are there more than once. The given one is let go.
	internal static SeekFound Dupes(SeekBase b, SeekFound f)
	{
		int count = f.Count;
		using SeekRoom keys = new SeekRoom(count * 8L), items = new SeekRoom(count * 4L), keys2 = new SeekRoom(count * 8L), items2 = new SeekRoom(count * 4L);
		nint k = (nint)keys.P, n = (nint)items.P;
		Parallel.For(0, (count + Part - 1) / Part, SeekOrder.Wide, part =>
		{
			for (int i = part * Part, end = Math.Min(count, i + Part); i < end; i++)
			{
				int r = f.All[i];
				byte* t = b.Text(r, out int length);
				((ulong*)k)[i] = SeekText.Hash(t, length);
				((int*)n)[i] = r;
			}
		});
		bool second = SeekOrder.Radix((ulong*)k, (int*)n, (ulong*)keys2.P, (int*)items2.P, count);
		ulong* a = second ? (ulong*)keys2.P : (ulong*)k;
		int* all = second ? (int*)items2.P : (int*)n, into = second ? (int*)n : (int*)items2.P;
		int put = 0;
		for (int i = 0; i < count;)
		{
			int end = i + 1;
			while (end < count && a[end] == a[i]) end++;
			if (end - i > 1)
			{
				Buffer.MemoryCopy(all + i, into + put, (end - i) * 4L, (end - i) * 4L);
				put += end - i;
			}
			i = end;
		}
		f.Dispose();
		SeekRoom found = new SeekRoom(put * 4L);
		Buffer.MemoryCopy(into, found.P, put * 4L, put * 4L);
		return new SeekFound(found, put);
	}

	// ----- order

	// The same hits in this order, rising (Best: the best first). The given one is let go.
	internal static SeekFound Sorted(SeekBase b, SeekQuery q, SeekFound f, SeekSort sort)
	{
		int count = f.Count;
		if (count < 2)
		{
			f.Sort = sort;
			return f;
		}
		// the ones of the lists and, apart from them, the new ones, which have no place in the order of names
		using SeekRoom items = new SeekRoom(count * 4L), items2 = new SeekRoom(count * 4L);
		int* i1 = (int*)items.P, i2 = (int*)items2.P, sorted;
		ushort* fit = f.Fit == null ? null : (ushort*)f.Fit.P;
		int listed = 0;
		List<int> fresh = new List<int>();
		for (int i = 0; i < count; i++)
		{
			int r = f.All[i];
			if (r < b.Total)
			{
				if (fit != null)
				{
					fit[listed] = fit[i];
				}
				i1[listed++] = r;
			}
			else
			{
				fresh.Add(r);
			}
		}
		bool ranked = b.Drives.All(d => d.Facts is { Ranked: true });
		if (sort == SeekSort.Name && !ranked)
		{
			int[] all = new Span<int>(i1, listed).ToArray();
			SeekOrder.ByName(all, 0, listed, new Names(b));
			all.CopyTo(new Span<int>(i1, listed));
			sorted = i1;
		}
		else if (sort == SeekSort.Best && q.First != null)
		{
			using SeekRoom? made = fit == null ? new SeekRoom(listed * 2L) : null;
			if (made != null)
			{
				fit = (ushort*)made.P;
				Judge(b, q, i1, fit, listed);
			}
			Buckets(fit, i1, i2, listed);
			sorted = i2;
			// (those one sees first: where they fit as well as each other, by name)
			SeekEntry e;
			int[] top = new Span<int>(sorted, Math.Min(listed, 1000)).ToArray();
			Dictionary<int, int> fits = top.ToDictionary(r => r, r => { e = SeekEntry.Of(b, r); return q.Score(ref e); });
			top.AsSpan().Sort((x, y) => fits[x] != fits[y] ? fits[y].CompareTo(fits[x]) : ByName(b, x, y) is int c && c != 0 ? c : x.CompareTo(y));
			top.CopyTo(new Span<int>(sorted, top.Length));
		}
		else if (sort == SeekSort.Name)
		{
			sorted = Named(b, i1, i2, listed);
		}
		else
		{
			using SeekRoom keys = new SeekRoom(listed * 8L), keys2 = new SeekRoom(listed * 8L);
			Keys(b, q, sort, i1, (ulong*)keys.P, listed, ranked);
			bool second = SeekOrder.Radix((ulong*)keys.P, i1, (ulong*)keys2.P, i2, listed);
			sorted = second ? i2 : i1;
			if (ranked && b.Drives.Length > 1 && sort is SeekSort.Size or SeekSort.Changed or SeekSort.Kind)
			{
				Even(b, (ulong*)(second ? keys2 : keys).P, sorted, (ulong*)(second ? keys : keys2).P, second ? i1 : i2, listed);
			}
		}
		f.Dispose();
		SeekRoom done = new SeekRoom(count * 4L);
		Ranker order = new Ranker(b, q, sort);
		fresh.Sort(order);
		Insert(sorted, listed, fresh, order, (int*)done.P);
		return new SeekFound(done, count) { Sort = sort };
	}

	internal const int Head = 400;

	// The first ones in this order, before all of them are in order: with millions of hits that is what one sees at once. null: it would
	// not be quicker.
	internal static int[]? Top(SeekBase b, SeekQuery q, SeekFound f, SeekSort sort, bool down)
	{
		if (sort is SeekSort.Kind or SeekSort.Folder || !b.Drives.All(d => d.Facts is { Ranked: true }))
		{
			return null;
		}
		ushort* fit = f.Fit == null ? null : (ushort*)f.Fit.P;
		double[] scale = b.Drives.Select(d => 16777215.0 / Math.Max(1, d.Count)).ToArray();
		bool apart = sort != SeekSort.Best;   // (the names of two drives cannot be told apart by their places)
		int kinds = apart ? b.Drives.Length : 1;
		List<(ulong Key, int Row)>[] best = Enumerable.Range(0, kinds).Select(_ => new List<(ulong, int)>()).ToArray();
		List<int> fresh = new List<int>();
		nint fits = (nint)fit;
		Parallel.For(0, (f.Count + Part - 1) / Part, SeekOrder.Wide, part =>
		{
			(ulong Key, int Row)[] mine = new (ulong, int)[Head * 2];
			int n = 0, no = -1;
			ulong least = ulong.MaxValue;
			void Done()
			{
				Array.Sort(mine, 0, n);
				if (n > 0)
				{
					lock (best)
					{
						best[apart ? no : 0].AddRange(mine.Take(Math.Min(n, Head)));
					}
				}
				(n, least) = (0, ulong.MaxValue);
			}
			for (int i = part * Part, end = Math.Min(f.Count, i + Part); i < end; i++)
			{
				int r = f.All[i];
				if (r >= b.Total)
				{
					lock (fresh)
					{
						fresh.Add(r);
					}
					continue;
				}
				SeekBase.Drive d = b.DriveOf(r);
				if (apart && d.No != no)
				{
					Done();
					no = d.No;
				}
				int at = r - d.Base;
				ulong name = (ulong)(d.Facts!.At[at].Rank * scale[d.No]), key = sort switch
				{
					SeekSort.Name => 0uL,
					SeekSort.Size => (d.Names.Traits[at].Kind & NamesFile.Dir) != 0 ? 0uL : (ulong)Math.Min(SeekBase.Fact(d, at, out _).Size, SeekFacts.MostSize - 1L) + 1uL,
					SeekSort.Changed => SeekBase.Fact(d, at, out _).When,
					_ => fits != 0 ? 4095uL - ((ushort*)fits)[i] : (ulong)Group(d.Names.Traits[at].Place) << 32 | (uint.MaxValue - SeekBase.Fact(d, at, out _).When)
				};
				key = key << 24 | (sort == SeekSort.Best ? 0uL : name);
				key = down ? ulong.MaxValue - key : key;
				if (key < least)
				{
					mine[n++] = (key, down ? -r : r);
					if (n == mine.Length)
					{
						Array.Sort(mine);
						n = Head;
						least = mine[Head - 1].Key;
					}
				}
			}
			Done();
		});
		if (fresh.Count > 20000)
		{
			return null;
		}
		Ranker order = new Ranker(b, q, sort);
		IComparer<int> way = down ? Comparer<int>.Create((x, y) => order.Compare(y, x)) : order;
		List<(ulong Key, int Row)> mixed = best.SelectMany(l => l.Order().Take(Head).Select(x => (x.Key, Math.Abs(x.Row)))).ToList();
		if (apart && b.Drives.Length > 1)
		{
			mixed.Sort((x, y) => x.Key >> 24 != y.Key >> 24 ? x.Key.CompareTo(y.Key) : (ByName(b, x.Row, y.Row) is int c && c != 0 ? c : x.Row.CompareTo(y.Row)) * (down ? -1 : 1));
		}
		List<int> top = mixed.Select(x => x.Row).ToList();
		if (sort == SeekSort.Name || (sort == SeekSort.Best && q.First != null))
		{
			top.AddRange(fresh);
			top.Sort(way);
		}
		else if (fresh.Count > 0)   // (the others stand as they will stand when all are in order)
		{
			fresh.Sort(way);
			int[] all = top.ToArray(), both = new int[all.Length + fresh.Count];
			fixed (int* x = all, y = both)
			{
				Insert(x, all.Length, fresh, way, y);
			}
			return both.Take(Head).ToArray();
		}
		return top.Take(Head).ToArray();
	}

	private static void Judge(SeekBase b, SeekQuery q, int* items, ushort* fit, int count)
	{
		nint n = (nint)items, k = (nint)fit;
		Parallel.For(0, (count + Part - 1) / Part, SeekOrder.Wide, part =>
		{
			for (int i = part * Part, end = Math.Min(count, i + Part); i < end; i++)
			{
				SeekEntry e = SeekEntry.Of(b, ((int*)n)[i]);
				((ushort*)k)[i] = (ushort)q.Score(ref e);
			}
		});
	}

	// The best fit first; in one go, for there are only 4096 steps of it.
	private static void Buckets(ushort* fit, int* items, int* into, int count)
	{
		const int Steps = 4096;
		int parts = count < 60000 ? 1 : SeekOrder.Threads, piece = (count + parts - 1) / parts;
		int[] where = new int[parts * Steps];
		nint k = (nint)fit, n = (nint)items, o = (nint)into;
		Parallel.For(0, parts, SeekOrder.Wide, p =>
		{
			Span<int> mine = where.AsSpan(p * Steps, Steps);
			for (int i = p * piece, end = Math.Min(count, i + piece); i < end; i++)
			{
				mine[Steps - 1 - ((ushort*)k)[i]]++;
			}
		});
		for (int s = 0, sum = 0; s < Steps; s++)
		{
			for (int p = 0; p < parts; p++)
			{
				(where[p * Steps + s], sum) = (sum, sum + where[p * Steps + s]);
			}
		}
		Parallel.For(0, parts, SeekOrder.Wide, p =>
		{
			Span<int> mine = where.AsSpan(p * Steps, Steps);
			for (int i = p * piece, end = Math.Min(count, i + piece); i < end; i++)
			{
				((int*)o)[mine[Steps - 1 - ((ushort*)k)[i]]++] = ((int*)n)[i];
			}
		});
	}

	// By name: each drive has its own order already, kept with its list. To put the drives together every name takes its first eight steps
	// with it as a number, so that hardly any name has to be looked up again.
	private static int* Named(SeekBase b, int* items, int* items2, int count)
	{
		using SeekRoom keys = new SeekRoom(count * 8L), keys2 = new SeekRoom(count * 8L), names = new SeekRoom(count * 8L), places = new SeekRoom(count * 4L), places2 = new SeekRoom(count * 4L);
		nint n = (nint)items, k = (nint)keys.P, t = (nint)names.P, w = (nint)places.P;
		bool several = b.Drives.Length > 1;
		Parallel.For(0, (count + Part - 1) / Part, SeekOrder.Wide, part =>
		{
			for (int i = part * Part, end = Math.Min(count, i + Part); i < end; i++)
			{
				int r = ((int*)n)[i];
				SeekBase.Drive d = b.DriveOf(r);
				((ulong*)k)[i] = (ulong)d.No << 24 | (uint)d.Facts!.At[r - d.Base].Rank;
				((int*)w)[i] = i;
				if (several)
				{
					byte* s = SeekFacts.Text(d.Names, r - d.Base, out int length);
					((ulong*)t)[i] = SeekOrder.Key(s, length);
				}
			}
		});
		bool second = SeekOrder.Radix((ulong*)k, (int*)w, (ulong*)keys2.P, (int*)places2.P, count);
		nint p = second ? (nint)places2.P : w, m = (nint)keys.P, o = (nint)items2;
		Parallel.For(0, (count + Part - 1) / Part, SeekOrder.Wide, part =>
		{
			for (int i = part * Part, end = Math.Min(count, i + Part); i < end; i++)
			{
				int at = ((int*)p)[i];
				((int*)o)[i] = ((int*)n)[at];
				((ulong*)m)[i] = ((ulong*)t)[at];
			}
		});
		return several ? Merged(b, items2, (ulong*)m, items, (ulong*)keys2.P, count) : items2;
	}

	private readonly struct Names(SeekBase b) : SeekOrder.IText
	{
		public byte* Text(int item, out int length) => b.Text(item, out length);
	}

	// New ones between those that are in order already.
	private static void Insert(int* sorted, int count, List<int> fresh, IComparer<int> order, int* into)
	{
		int at = 0, put = 0;
		foreach (int r in fresh)
		{
			int low = at, high = count;
			while (low < high)
			{
				int mid = (low + high) >>> 1;
				if (order.Compare(sorted[mid], r) <= 0) low = mid + 1; else high = mid;
			}
			Buffer.MemoryCopy(sorted + at, into + put, (low - at) * 4L, (low - at) * 4L);
			put += low - at;
			at = low;
			into[put++] = r;
		}
		Buffer.MemoryCopy(sorted + at, into + put, (count - at) * 4L, (count - at) * 4L);
	}

	// What they are sorted by, as numbers: first what was asked for, behind it (24 bits) about where the name stands, so that those that
	// are the same come in the order of their names.
	private static void Keys(SeekBase b, SeekQuery q, SeekSort sort, int* items, ulong* keys, int count, bool ranked)
	{
		Dictionary<ulong, int>? kinds = sort == SeekSort.Kind ? Kinds(b, items, keys, count) : null;
		SeekRoom[] ways = sort == SeekSort.Folder ? b.Drives.Select(d => Ways(d, ranked)).ToArray() : Array.Empty<SeekRoom>();
		nint n = (nint)items, k = (nint)keys;
		double[] scale = b.Drives.Select(d => 16777215.0 / Math.Max(1, d.Count)).ToArray();
		Parallel.For(0, (count + Part - 1) / Part, SeekOrder.Wide, part =>
		{
			for (int i = part * Part, end = Math.Min(count, i + Part); i < end; i++)
			{
				int r = ((int*)n)[i];
				SeekBase.Drive d = b.DriveOf(r);
				int at = r - d.Base;
				ulong name = ranked ? (ulong)(d.Facts!.At[at].Rank * scale[d.No]) : 0uL, key;
				switch (sort)
				{
				case SeekSort.Size:
					key = (d.Names.Traits[at].Kind & NamesFile.Dir) != 0 ? 0uL : (ulong)Math.Min(SeekBase.Fact(d, at, out _).Size, SeekFacts.MostSize - 1L) + 1uL;
					break;
				case SeekSort.Changed:
					key = SeekBase.Fact(d, at, out _).When;
					break;
				case SeekSort.Kind:
					key = ((ulong*)k)[i] is ulong end2 && end2 == IsFolder ? 0uL : (ulong)kinds![end2];
					break;
				case SeekSort.Folder:
					uint parent = d.Names.Parent[at];
					int above = parent == Volume.Root ? -1 : d.Find(parent);
					key = (ulong)d.No << 32 | (above < 0 ? 0u : ((uint*)ways[d.No].P)[above]);
					break;
				default:
					key = (ulong)Group(d.Names.Traits[at].Place) << 32 | (uint.MaxValue - SeekBase.Fact(d, at, out _).When);
					name = 0uL;   // (the best first, which is the newest; the same second is rare)
					break;
				}
				((ulong*)k)[i] = key << 24 | name;
			}
		});
		foreach (SeekRoom w in ways)
		{
			w.Dispose();
		}
	}

	// Those that are the same (the same size, the same kind) in the order of their names. Of one drive they are already; where there are
	// some of several drives, the places of their names tell only about where they belong: here they are put together.
	private static void Even(SeekBase b, ulong* keys, int* items, ulong* room, int* room2, int count)
	{
		int parts = count < 20000 ? 1 : SeekOrder.Threads * 4;
		int[] cut = new int[parts + 1];
		cut[parts] = count;
		for (int p = 1; p < parts; p++)
		{
			int at = Math.Max(cut[p - 1], (int)((long)count * p / parts));
			while (at > 0 && at < count && keys[at] >> 24 == keys[at - 1] >> 24)
			{
				at++;
			}
			cut[p] = at;
		}
		nint k0 = (nint)keys, n0 = (nint)items, r0 = (nint)room, q0 = (nint)room2;
		Parallel.For(0, parts, SeekOrder.Wide, p =>
		{
			ulong* k = (ulong*)k0, steps = (ulong*)r0;
			int* n = (int*)n0, old = (int*)q0;
			int* from = stackalloc int[b.Drives.Length], to = stackalloc int[b.Drives.Length];
			for (int s = cut[p], e; s < cut[p + 1]; s = e)
			{
				ulong what = k[s] >> 24;
				SeekBase.Drive first = b.DriveOf(n[s]);
				bool several = false;
				for (e = s + 1; e < cut[p + 1] && k[e] >> 24 == what; e++)
				{
					several |= (uint)(n[e] - first.Base) >= (uint)first.Count;
				}
				if (!several)
				{
					continue;
				}
				// each drive's own behind each other, with the first steps of the names
				int at = s;
				foreach (SeekBase.Drive d in b.Drives)
				{
					from[d.No] = at;
					for (int i = s; i < e; i++)
					{
						if ((uint)(n[i] - d.Base) < (uint)d.Count)
						{
							byte* t = SeekFacts.Text(d.Names, n[i] - d.Base, out int length);
							steps[at] = SeekOrder.Key(t, length);
							old[at++] = n[i];
						}
					}
					to[d.No] = at;
				}
				for (int i = s; i < e; i++)
				{
					int best = -1;
					for (int d = 0; d < b.Drives.Length; d++)
					{
						if (from[d] < to[d] && (best < 0 || (steps[from[d]] is ulong x && steps[from[best]] is ulong y && x != y ? x < y : ByName(b, old[from[d]], old[from[best]]) < 0)))
						{
							best = d;
						}
					}
					n[i] = old[from[best]++];
				}
			}
		});
	}

	// Without a word to judge by: the user's own files first, the newest at the top.
	internal static int Group(byte place) => place switch { NamesFile.Own => 0, NamesFile.Programs => 1, NamesFile.Data => 2, NamesFile.System => 3, _ => 4 };

	// The lists of the drives, each in order, as one. The smallest two first, so that the largest is gone through only once.
	private static int* Merged(SeekBase b, int* from, ulong* names, int* room, ulong* room2, int count)
	{
		List<(int From, int To)> runs = new List<(int, int)>();
		int start = 0;
		foreach (SeekBase.Drive d in b.Drives)
		{
			int low = start, high = count;
			while (low < high)
			{
				int mid = (low + high) >>> 1;
				if (from[mid] < d.Base + d.Count) low = mid + 1; else high = mid;
			}
			if (low > start)
			{
				runs.Add((start, low));
			}
			start = low;
		}
		// (only neighbours can be put together where they lie)
		while (runs.Count > 1)
		{
			int at = Enumerable.Range(0, runs.Count - 1).MinBy(i => runs[i + 1].To - runs[i].From);
			(int f, int m) = runs[at];
			int t = runs[at + 1].To;
			Merge(b, from + f, names + f, m - f, from + m, names + m, t - m, room + f, room2 + f);
			Buffer.MemoryCopy(room + f, from + f, (t - f) * 4L, (t - f) * 4L);
			Buffer.MemoryCopy(room2 + f, names + f, (t - f) * 8L, (t - f) * 8L);
			runs[at] = (f, t);
			runs.RemoveAt(at + 1);
		}
		return from;
	}

	private static void Merge(SeekBase b, int* x, ulong* kx, int n, int* y, ulong* ky, int m, int* to, ulong* kto)
	{
		int parts = n + m < 20000 ? 1 : SeekOrder.Threads * 4;
		(int, int)[] cut = new (int, int)[parts + 1];
		cut[parts] = (n, m);
		for (int p = 1; p < parts; p++)
		{
			// how many of the first are among the smallest of both
			int want = (int)((long)(n + m) * p / parts), low = Math.Max(0, want - m), high = Math.Min(n, want);
			while (low < high)
			{
				int i = (low + high) >>> 1, j = want - i - 1;
				if (kx[i] != ky[j] ? kx[i] < ky[j] : ByName(b, x[i], y[j]) <= 0) low = i + 1; else high = i;
			}
			cut[p] = (low, want - low);
		}
		nint a = (nint)x, c = (nint)y, o = (nint)to, ka = (nint)kx, kc = (nint)ky, ko = (nint)kto;
		Parallel.For(0, parts, SeekOrder.Wide, p =>
		{
			(int i, int j) = cut[p];
			(int i2, int j2) = cut[p + 1];
			int* u = (int*)a, v = (int*)c, w = (int*)o + i + j;
			ulong* k = (ulong*)ka, l = (ulong*)kc, z = (ulong*)ko + i + j;
			while (i < i2 && j < j2)
			{
				if (k[i] != l[j] ? k[i] < l[j] : ByName(b, u[i], v[j]) <= 0)
				{
					*z++ = k[i];
					*w++ = u[i++];
				}
				else
				{
					*z++ = l[j];
					*w++ = v[j++];
				}
			}
			for (; i < i2; i++)
			{
				*z++ = k[i];
				*w++ = u[i];
			}
			for (; j < j2; j++)
			{
				*z++ = l[j];
				*w++ = v[j];
			}
		});
	}

	private static int ByName(SeekBase b, int x, int y)
	{
		byte* s = b.Text(x, out int n), t = b.Text(y, out int m);
		return SeekOrder.Compare(s, n, t, m);
	}

	// The place of every folder of a drive when one goes through them from the top, those in the same one by their names.
	private static SeekRoom Ways(SeekBase.Drive d, bool ranked)
	{
		int count = d.Count;
		SeekRoom room = new SeekRoom(count * 4L, zero: true);
		List<int> found = new List<int>();
		for (int i = 0; i < count; i++)
		{
			if ((d.Names.Traits[i].Kind & NamesFile.Dir) != 0)
			{
				found.Add(i);
			}
		}
		int n = found.Count;
		using SeekRoom keys = new SeekRoom(n * 8L), items = new SeekRoom(n * 4L), keys2 = new SeekRoom(n * 8L), items2 = new SeekRoom(n * 4L), firsts = new SeekRoom(count * 4L + 4L, zero: true);
		ulong* k = (ulong*)keys.P;
		int* f = (int*)items.P;
		int[] names = Array.Empty<int>();
		if (!ranked)
		{
			names = new int[count];
			int[] some = found.ToArray();
			SeekOrder.ByName(some, 0, n, new SeekFacts.Names(d.Names));
			for (int i = 0; i < n; i++)
			{
				names[some[i]] = i;
			}
		}
		for (int i = 0; i < n; i++)
		{
			int at = found[i];
			uint parent = d.Names.Parent[at];
			k[i] = (ulong)(uint)(parent == Volume.Root ? 0 : d.Find(parent) + 1) << 32 | (uint)(ranked ? d.Facts!.At[at].Rank : names[at]);
			f[i] = at;
		}
		if (SeekOrder.Radix(k, f, (ulong*)keys2.P, (int*)items2.P, n))
		{
			k = (ulong*)keys2.P;
			f = (int*)items2.P;
		}
		int* first = (int*)firsts.P;   // of every folder, where what is in it begins (and one more)
		for (int i = n - 1; i >= 0; i--)
		{
			first[k[i] >> 32] = i + 1;
		}
		uint* to = (uint*)room.P;
		uint number = 1;
		Stack<int> way = new Stack<int>();
		for (way.Push(first[0]); way.Count > 0;)
		{
			int i = way.Pop() - 1;
			if (i < 0)
			{
				continue;
			}
			if (i + 1 < n && k[i + 1] >> 32 == k[i] >> 32)
			{
				way.Push(i + 2);   // the next one beside it, after all that is in this one
			}
			to[f[i]] = number++;
			way.Push(first[f[i] + 1]);
		}
		return room;
	}

	// ----- kinds

	private const ulong IsFolder = ulong.MaxValue;

	// Every ending there is among them, with its place in the order of the words for it.
	// The ending of each goes into keys on the way.
	private static Dictionary<ulong, int> Kinds(SeekBase b, int* items, ulong* keys, int count)
	{
		Dictionary<ulong, int> all = new Dictionary<ulong, int>();
		object gate = new object();
		nint n = (nint)items, k = (nint)keys;
		Parallel.For(0, (count + Part - 1) / Part, SeekOrder.Wide, part =>
		{
			Dictionary<ulong, int> mine = new Dictionary<ulong, int>();
			for (int i = part * Part, end = Math.Min(count, i + Part); i < end; i++)
			{
				SeekEntry e = SeekEntry.Of(b, ((int*)n)[i]);
				ulong ends = e.Folder ? IsFolder : SeekText.End(e.Text, e.Length);
				((ulong*)k)[i] = ends;
				if (ends != IsFolder)
				{
					mine.TryAdd(ends, e.Number);
				}
			}
			lock (gate)
			{
				foreach (KeyValuePair<ulong, int> m in mine)
				{
					all.TryAdd(m.Key, m.Value);
				}
			}
		});
		int place = 1;
		string? before = null;
		Dictionary<ulong, int> places = new Dictionary<ulong, int>();
		foreach ((ulong end, string word) in all.Select(p => (p.Key, p.Key == 0uL ? KindOf("") : KindOf(Ending(b.Name(p.Value))))).OrderBy(p => p.Item2, StringComparer.CurrentCultureIgnoreCase))
		{
			place += before != null && !before.Equals(word, StringComparison.CurrentCultureIgnoreCase) ? 1 : 0;
			before = word;
			places[end] = place;
		}
		return places;
	}

	internal static string Ending(string name) => name.LastIndexOf('.') is int i && i >= 0 && i < name.Length - 1 ? name.Substring(i) : "";

	private static HashSet<string>? _known;

	private static long _knownAt;

	private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Words = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();

	// The word for a kind if it was looked up before. null: not yet (Windows' list of kinds takes a tenth of a second to read).
	internal static string? KindNow(string ending) => Words.TryGetValue(ending, out string? word) ? word : null;

	// The word for a kind. Windows is asked only for endings it has something to say about; there are tens of thousands of others on a PC.
	internal static string KindOf(string ending)
	{
		if (Words.TryGetValue(ending, out string? word))
		{
			return word;
		}
		HashSet<string>? known = Volatile.Read(ref _known);
		if (known == null || Environment.TickCount64 - _knownAt > 600000L)
		{
			try { known = Microsoft.Win32.Registry.ClassesRoot.GetSubKeyNames().Where(k => k.StartsWith('.')).ToHashSet(StringComparer.OrdinalIgnoreCase); }
			catch (Exception ex) when (ex is System.Security.SecurityException or System.IO.IOException or UnauthorizedAccessException) { known = new HashSet<string>(); }
			_knownAt = Environment.TickCount64;
			Volatile.Write(ref _known, known);
		}
		return Words[ending] = ending.Length == 0 || known.Contains(ending) ? FileKinds.Of(ending) : ending.Substring(1).ToUpperInvariant() + " file";
	}

	internal static void Forget()
	{
		Volatile.Write(ref _known, null);
		Words.Clear();
	}

	// ----- one against one: for what is new, which is little

	internal sealed class Ranker(SeekBase b, SeekQuery q, SeekSort sort) : IComparer<int>
	{
		public int Compare(int x, int y)
		{
			if (x == y)
			{
				return 0;
			}
			int c = sort switch
			{
				SeekSort.Size => Size(x).CompareTo(Size(y)),
				SeekSort.Changed => b.Fact(x, out _).When.CompareTo(b.Fact(y, out _).When),
				SeekSort.Kind => b.Folder(x) != b.Folder(y) ? b.Folder(x) ? -1 : 1 : b.Folder(x) ? 0 : string.Compare(KindOf(Ending(b.Name(x))), KindOf(Ending(b.Name(y))), StringComparison.CurrentCultureIgnoreCase),
				SeekSort.Folder => Folder(x, y),
				SeekSort.Best => Best(y).CompareTo(Best(x)),
				_ => 0
			};
			if (c == 0)
			{
				c = ByName(b, x, y);
			}
			return c != 0 ? c : x.CompareTo(y);
		}

		private long Size(int r) => b.Folder(r) ? -1L : b.Fact(r, out _).Size;

		private long Best(int r)
		{
			SeekEntry e = SeekEntry.Of(b, r);
			if (q.First != null)
			{
				return q.Score(ref e);
			}
			return (long)(7 - Group(e.Item?.Place ?? e.Drive.Names.Traits[e.At].Place)) << 32 | e.Fact.When;   // (the newest of the user's own files)
		}

		private int Folder(int x, int y)
		{
			SeekBase.Drive d = b.DriveOf(x), e = b.DriveOf(y);
			if (d != e)
			{
				return d.No.CompareTo(e.No);
			}
			List<int> u = Up(d, x), v = Up(e, y);
			int i = u.Count - 1, j = v.Count - 1;
			for (; i >= 0 && j >= 0; i--, j--)
			{
				if (u[i] != v[j] && ByName(b, u[i], v[j]) is int c && c != 0)
				{
					return c;
				}
			}
			return i.CompareTo(j);
		}

		private List<int> Up(SeekBase.Drive d, int r)
		{
			List<int> up = new List<int>();
			for (uint p = b.Parent(r); p != Volume.Root && up.Count < 300 && b.Number(d, p) is int n and >= 0; p = b.Parent(n))
			{
				up.Add(n);
			}
			return up;
		}
	}

	// Size or date decide what is shown, or where it stands. (Without words the newest come first.)
	internal static bool ByFacts(SeekQuery q, SeekSort sort) => q.Facts || sort is SeekSort.Size or SeekSort.Changed || (sort == SeekSort.Best && q.First == null);

	// Whether what has changed can change more than itself: then everything is looked for again. (Also when it is so much that size and date
	// of it were not asked for yet: without them it would be put in the wrong places.)
	internal static bool Again(SeekQuery q, SeekSort sort, SeekBase.News news) => (news.Folders && (q.Ways || sort == SeekSort.Folder)) || (q.Others && news.Gone.Count + news.Came.Count > 0) || (news.Came.Count + news.Written.Count > SeekBase.Few && ByFacts(q, sort));

	// What is shown, after something changed on the drives. null: nothing of it concerns what is shown.
	internal static SeekFound? Renewed(SeekBase b, SeekQuery q, SeekFound f, SeekBase.News news)
	{
		bool moves = ByFacts(q, f.Sort);
		HashSet<int> away = new HashSet<int>(news.Gone.Where(r => r >= b.Total || Fits(b, q, r)));
		List<int> come = news.Came.Where(r => b.Alive(r) && Fits(b, q, r)).ToList();
		if (moves)
		{
			foreach (int r in news.Written)
			{
				away.Add(r);
				if (b.Alive(r) && Fits(b, q, r))
				{
					come.Add(r);
				}
			}
		}
		if (away.Count + come.Count == 0)
		{
			return null;
		}
		come = come.Distinct().ToList();
		away.UnionWith(come);
		using SeekRoom kept = new SeekRoom(f.Count * 4L);
		int* k = (int*)kept.P;
		int n = 0;
		ulong* some = stackalloc ulong[1024];   // (a quick no for nearly all of them)
		new Span<ulong>(some, 1024).Clear();
		foreach (int r in away)
		{
			some[(r >> 6) & 1023] |= 1uL << (r & 63);
		}
		for (int i = 0; i < f.Count; i++)
		{
			int r = f.All[i];
			k[n] = r;
			n += (some[(r >> 6) & 1023] >> (r & 63) & 1uL) != 0 && away.Contains(r) ? 0 : 1;
		}
		if (n == f.Count && come.Count == 0)
		{
			return null;
		}
		Ranker order = new Ranker(b, q, f.Sort);
		come.Sort(order);
		SeekRoom done = new SeekRoom((n + come.Count) * 4L);
		Insert(k, n, come, order, (int*)done.P);
		return new SeekFound(done, n + come.Count) { Sort = f.Sort };
	}
}
