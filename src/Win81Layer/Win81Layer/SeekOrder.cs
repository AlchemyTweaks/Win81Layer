#nullable enable

using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Win81Layer;

// Memory that is given back to Windows the moment it is not needed, and not when the collector finds the time: the lists of hits can be
// large and live only as long as they are shown.
internal sealed unsafe class SeekRoom : IDisposable
{
	internal void* P { get; private set; }

	internal readonly long Bytes;

	internal static long Held;   // for the tests: nothing may be left after closing

	internal SeekRoom(long bytes, bool zero = false)
	{
		Bytes = Math.Max(16L, bytes);
		P = zero ? NativeMemory.AllocZeroed((nuint)Bytes) : NativeMemory.Alloc((nuint)Bytes);
		System.Threading.Interlocked.Add(ref Held, Bytes);
	}

	public void Dispose()
	{
		Free();
		GC.SuppressFinalize(this);
	}

	private void Free()
	{
		if (P != null)
		{
			NativeMemory.Free(P);
			P = null;
			System.Threading.Interlocked.Add(ref Held, -Bytes);
		}
	}

	~SeekRoom() => Free();
}

// The order of names, as Explorer has it: signs, then numbers by their value ("file 2" before "file 10"), then letters, large and small alike.
// Names come as UTF-8; those with other than plain letters in their simple form (NameQuery.Fold), so an accent changes nothing.
internal static unsafe class SeekOrder
{
	internal static readonly int Threads = Math.Clamp(Environment.ProcessorCount / 2, 1, 6);

	internal static readonly ParallelOptions Wide = new ParallelOptions { MaxDegreeOfParallelism = Threads };

	private const int Digits = 50;

	private static readonly byte[] Weights = Make();

	private static byte[] Make()
	{
		byte[] w = new byte[256];
		byte sign = 2;
		for (int c = 0; c < 256; c++)
		{
			w[c] = c < 32 ? (byte)1 : c is >= '0' and <= '9' ? (byte)Digits : c is >= 'a' and <= 'z' ? (byte)(100 + c - 'a') : c is >= 'A' and <= 'Z' ? (byte)(100 + c - 'A') : c >= 128 ? (byte)c : sign++;
		}
		return w;
	}

	private static bool Digit(byte b) => (uint)(b - '0') <= 9u;

	internal static int Compare(byte* a, int la, byte* b, int lb)
	{
		int i = 0, j = 0;
		fixed (byte* w = Weights)
		{
			while (i < la && j < lb)
			{
				byte x = a[i], y = b[j];
				if (Digit(x) && Digit(y))
				{
					while (i < la && a[i] == '0') i++;
					while (j < lb && b[j] == '0') j++;
					int p = i, q = j;
					while (i < la && Digit(a[i])) i++;
					while (j < lb && Digit(b[j])) j++;
					int n = i - p, m = j - q;
					if (n != m)
					{
						return n - m;
					}
					for (int k = 0; k < n; k++)
					{
						if (a[p + k] != b[q + k])
						{
							return a[p + k] - b[q + k];
						}
					}
					continue;
				}
				if (x != y && w[x] != w[y])
				{
					return w[x] - w[y];
				}
				i++;
				j++;
			}
		}
		return (la - i) - (lb - j);
	}

	// Eight steps of that order as one number, from the step "skip" on: names can be told apart by comparing numbers.
	internal static ulong Key(byte* p, int n, int skip = 0)
	{
		ulong k = 0;
		int got = 0;
		fixed (byte* w = Weights)
		{
			for (int i = 0; i < n;)
			{
				byte c = p[i];
				if (!Digit(c))
				{
					i++;
					if (skip > 0)
					{
						skip--;
					}
					else
					{
						k = k << 8 | w[c];
						if (++got == 8)
						{
							return k;
						}
					}
					continue;
				}
				while (i < n && p[i] == '0') i++;
				int from = i;
				while (i < n && Digit(p[i])) i++;
				int many = Math.Min(i - from, 49);
				for (int s = -1; s < i - from; s++)
				{
					if (skip > 0)
					{
						skip--;
						continue;
					}
					k = k << 8 | (byte)(s < 0 ? Digits + many : 1 + p[from + s] - '0');
					if (++got == 8)
					{
						return k;
					}
				}
			}
		}
		return got == 0 ? 0uL : k << 8 * (8 - got);
	}

	// Where the text of a thing is that has a number.
	internal interface IText { byte* Text(int item, out int length); }

	internal static void ByName<T>(int[] items, int from, int count, T names) where T : struct, IText => Pairs(items, from, count, names, new ulong[count], 0);

	private static void Pairs<T>(int[] items, int from, int count, T names, ulong[] keys, int skip) where T : struct, IText
	{
		Parallel.For(0, (count + 16383) / 16384, Wide, part =>
		{
			for (int i = part * 16384, end = Math.Min(count, i + 16384); i < end; i++)
			{
				byte* t = names.Text(items[from + i], out int n);
				keys[i] = Key(t, n, skip);
			}
		});
		Span<int> mine = items.AsSpan(from, count);
		keys.AsSpan(0, count).Sort(mine);
		for (int i = 0; i < count;)
		{
			int end = i + 1;
			while (end < count && keys[end] == keys[i]) end++;
			if (end - i > 1)
			{
				if ((keys[i] & 0xFF) == 0 || skip > 2000)
				{
					mine.Slice(i, end - i).Sort();   // the same name: in the order of their numbers
				}
				else if (end - i <= 24)
				{
					mine.Slice(i, end - i).Sort((x, y) =>
					{
						byte* a = names.Text(x, out int n), b = names.Text(y, out int m);
						int c = Compare(a, n, b, m);
						return c != 0 ? c : x.CompareTo(y);
					});
				}
				else
				{
					Pairs(items, from + i, end - i, names, new ulong[end - i], skip + 8);
				}
			}
			i = end;
		}
	}

	// Numbers and what belongs to each, in rising order; those that are the same stay as they stand. Afterwards both lie in the first two
	// places again or in the second two: true for the second.
	internal static bool Radix(ulong* keys, int* items, ulong* keys2, int* items2, int count)
	{
		int parts = count < 60000 ? 1 : Threads, piece = (count + parts - 1) / Math.Max(1, parts);
		ulong any = 0, all = ulong.MaxValue;
		object gate = new object();
		void Each(Action<int> work)
		{
			if (parts == 1)
			{
				work(0);
			}
			else
			{
				Parallel.For(0, parts, Wide, work);
			}
		}
		nint k1 = (nint)keys, i1 = (nint)items, k2 = (nint)keys2, i2 = (nint)items2;
		Each(p =>
		{
			ulong o = 0, a = ulong.MaxValue;
			ulong* k = (ulong*)k1;
			for (int i = p * piece, end = Math.Min(count, i + piece); i < end; i++)
			{
				o |= k[i];
				a &= k[i];
			}
			lock (gate)
			{
				any |= o;
				all &= a;
			}
		});
		ulong differs = any & ~all;
		int[] where = new int[parts * 256];
		bool second = false;
		for (int shift = 0; shift < 64; shift += 8)
		{
			if ((differs >> shift & 0xFF) == 0)
			{
				continue;
			}
			nint ka = second ? k2 : k1, ia = second ? i2 : i1, kb = second ? k1 : k2, ib = second ? i1 : i2;
			int by = shift;
			Each(p =>
			{
				Span<int> n = where.AsSpan(p * 256, 256);
				n.Clear();
				ulong* k = (ulong*)ka;
				for (int i = p * piece, end = Math.Min(count, i + piece); i < end; i++)
				{
					n[(int)(k[i] >> by & 0xFF)]++;
				}
			});
			int sum = 0;
			for (int d = 0; d < 256; d++)
			{
				for (int p = 0; p < parts; p++)
				{
					int n = where[p * 256 + d];
					where[p * 256 + d] = sum;
					sum += n;
				}
			}
			Each(p =>
			{
				fixed (int* to = &where[p * 256])
				{
					ulong* k = (ulong*)ka, l = (ulong*)kb;
					int* i0 = (int*)ia, j0 = (int*)ib;
					for (int i = p * piece, end = Math.Min(count, i + piece); i < end; i++)
					{
						int at = to[(int)(k[i] >> by & 0xFF)]++;
						l[at] = k[i];
						j0[at] = i0[i];
					}
				}
			});
			second = !second;
		}
		return second;
	}
}
