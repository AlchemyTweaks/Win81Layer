#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Win81Layer;

internal enum RegHow { Text, Word, Number }

internal sealed record RegHit(string Path, string? Name, uint Type, string Data, string Where, int No)
{
	internal string Key => Path + "\0" + Name;
}

// Looks through a part of the registry on several threads. Each works its way down by itself and gives keys away as soon as another
// one has nothing to do, so a single large key keeps all of them busy. Links are not followed: nothing is found twice. Only where it
// begins one is: what somebody has open and searches is what is behind it.
internal sealed class RegSearch
{
	internal const int Most = 20000;

	private readonly string _for;

	private readonly RegHow _how;

	private readonly bool _keys, _names, _data;

	private readonly ulong? _number;

	private readonly CancellationTokenSource _stop = new CancellationTokenSource();

	private readonly ConcurrentStack<string> _wait = new ConcurrentStack<string>();

	private readonly HashSet<string> _tops = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // (read by all the threads, written before they begin)

	private readonly Stopwatch _clock = Stopwatch.StartNew();

	private int _busy, _idle, _hits, _workers;

	private long _looked, _refused;

	internal readonly ConcurrentQueue<RegHit> Found = new ConcurrentQueue<RegHit>();

	internal long Looked => Interlocked.Read(ref _looked);

	internal long Refused => Interlocked.Read(ref _refused);

	internal bool Full => _hits >= Most;

	internal bool Over { get; private set; }

	internal bool Stopped => _stop.IsCancellationRequested && !Full;

	internal TimeSpan Took { get; private set; }

	internal RegSearch(string what, RegHow how, bool keys, bool names, bool data)
	{
		(_for, _how, _keys, _names, _data) = (what, how, keys, names, data);
		_number = how == RegHow.Number ? RegText.Typed(what, hex: false) : null;
	}

	internal bool Fine => _how == RegHow.Number ? _number != null : _for.Length > 0;

	internal void Stop() => _stop.Cancel();

	internal Task Begin(IEnumerable<string> tops, int threads = 0)
	{
		foreach (string t in tops)
		{
			if (t.Length == 0)
			{
				// (the two others show parts of these three again)
				foreach (string r in new[] { "HKEY_CURRENT_USER", "HKEY_USERS", "HKEY_LOCAL_MACHINE" })
				{
					_wait.Push(r);
				}
			}
			else
			{
				_wait.Push(t);
				_tops.Add(t);
			}
		}
		threads = threads > 0 ? threads : Math.Clamp(Environment.ProcessorCount - 2, 2, 12);
		_workers = threads;
		Task[] all = Enumerable.Range(0, threads).Select(_ => Task.Factory.StartNew(Work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
		return Task.WhenAll(all).ContinueWith(delegate
		{
			Took = _clock.Elapsed;
			Over = true;
		}, TaskScheduler.Default);
	}

	private sealed unsafe class Room : IDisposable
	{
		internal char* Name = (char*)NativeMemory.Alloc(32768);

		internal byte* Data = (byte*)NativeMemory.Alloc(65536);

		internal int Size = 65536;

		internal void Grow(int to)
		{
			NativeMemory.Free(Data);
			Size = Math.Max(to, Size * 2);
			Data = (byte*)NativeMemory.Alloc((nuint)Size);
		}

		public void Dispose()
		{
			NativeMemory.Free(Name);
			NativeMemory.Free(Data);
		}
	}

	private void Work()
	{
		Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
		using Room room = new Room();
		SpinWait spin = default;
		bool idle = false;
		while (!_stop.IsCancellationRequested)
		{
			Interlocked.Increment(ref _busy);   // (before it takes: who finds nobody busy and nothing waiting may go)
			if (_wait.TryPop(out string? path))
			{
				if (idle)
				{
					Interlocked.Decrement(ref _idle);
					idle = false;
				}
				spin.Reset();
				if (RegKeys.Open(path, 9, out nint key, link: !_tops.Contains(path)) is int e && e == 0)
				{
					Look(key, path, room);
					RegKeys.Close(key);
				}
				else if (e == RegKeys.Denied)
				{
					Interlocked.Increment(ref _refused);
				}
				Interlocked.Decrement(ref _busy);
				continue;
			}
			if (Interlocked.Decrement(ref _busy) == 0 && _wait.IsEmpty)
			{
				return;
			}
			if (!idle)
			{
				Interlocked.Increment(ref _idle);
				idle = true;
			}
			if (spin.NextSpinWillYield)
			{
				Thread.Sleep(0);
			}
			spin.SpinOnce(sleep1Threshold: 20);
		}
	}

	private unsafe void Look(nint key, string path, Room room)
	{
		if (_stop.IsCancellationRequested)
		{
			return;
		}
		Interlocked.Increment(ref _looked);
		if (_names || _data)
		{
			for (int i = 0;;)
			{
				int length = 16384, size = room.Size;
				// (the data is only asked for when somebody wants to look at it)
				int e = RegEnumValueW(key, i, room.Name, ref length, 0, out uint type, _data ? room.Data : null, ref size);
				if (e == RegKeys.MoreData && _data)
				{
					room.Grow(size);
					continue;
				}
				if (e != 0)
				{
					break;
				}
				i++;
				ReadOnlySpan<char> name = new ReadOnlySpan<char>(room.Name, length);
				bool inName = _names && Fits(name);
				bool inData = _data && Fits(type, new ReadOnlySpan<byte>(room.Data, size));
				if (inName || inData)
				{
					string n = name.ToString();
					RegVal? v = _data ? new RegVal(n, type, new ReadOnlySpan<byte>(room.Data, Math.Min(size, 2048)).ToArray()) : RegKeys.Value(path, n, out _);
					Hit(new RegHit(path, n, type, RegText.Show(v, 300, size), inName && inData ? "Name and data" : inName ? "Name" : "Data", 0));
				}
			}
		}
		List<string>? later = null;
		for (int i = 0; !_stop.IsCancellationRequested; i++)
		{
			int length = 260;
			if (RegEnumKeyExW(key, i, room.Name, ref length, 0, 0, 0, 0) != 0)
			{
				break;
			}
			string name = new string(room.Name, 0, length), at = path + "\\" + name;
			if (_keys && Fits(name))
			{
				Hit(new RegHit(at, null, 0u, "", "Key", 0));
			}
			(later ??= new List<string>()).Add(at);
		}
		if (later == null)
		{
			return;
		}
		for (int i = 0; i < later.Count; i++)
		{
			if (_idle > 0 && _wait.Count < _workers * 2 && i < later.Count - 1)
			{
				// somebody waits for work: what is left here is shared out
				_wait.Push(later[later.Count - 1]);
				later.RemoveAt(later.Count - 1);
			}
			string at = later[i];
			// (a name with a zero in it would open the key with the shorter name)
			(nint sub, int e) = (0, RegKeys.Denied);
			if (!at.Contains('\0'))
			{
				e = RegOpenKeyExW(key, at.Substring(path.Length + 1), 8, 9 | 0x100, out sub);
			}
			if (e == 0)
			{
				Look(sub, at, room);
				RegKeys.Close(sub);
			}
			else if (e == RegKeys.Denied)
			{
				Interlocked.Increment(ref _refused);
			}
			if (_stop.IsCancellationRequested)
			{
				return;
			}
		}
	}

	private void Hit(RegHit h)
	{
		int n = Interlocked.Increment(ref _hits);
		if (n <= Most)
		{
			Found.Enqueue(h with { No = n });
		}
		if (n == Most)
		{
			_stop.Cancel();
		}
	}

	private bool Fits(ReadOnlySpan<char> s)
	{
		if (_how == RegHow.Number)
		{
			return false;
		}
		int from = 0;
		while (true)
		{
			int at = s.Slice(from).IndexOf(_for, StringComparison.OrdinalIgnoreCase);
			if (at < 0)
			{
				return false;
			}
			if (_how == RegHow.Text)
			{
				return true;
			}
			at += from;
			int end = at + _for.Length;
			if ((at == 0 || !char.IsLetterOrDigit(s[at - 1]) || !char.IsLetterOrDigit(_for[0])) && (end == s.Length || !char.IsLetterOrDigit(s[end]) || !char.IsLetterOrDigit(_for[^1])))
			{
				return true;
			}
			from = at + 1;
		}
	}

	private bool Fits(uint type, ReadOnlySpan<byte> data)
	{
		if (_how == RegHow.Number)
		{
			return type switch
			{
				RegVal.Dword when data.Length == 4 => MemoryMarshal.Read<uint>(data) == _number,
				RegVal.DwordBig when data.Length == 4 => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(data) == _number,
				RegVal.Qword when data.Length == 8 => MemoryMarshal.Read<ulong>(data) == _number,
				_ => false
			};
		}
		return RegText.IsText(type) && Fits(MemoryMarshal.Cast<byte, char>(data));
	}

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int RegOpenKeyExW(nint key, string sub, int options, int rights, out nint opened);

	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern unsafe int RegEnumKeyExW(nint key, int i, char* name, ref int length, nint zero, nint kind, nint kindLength, nint written);

	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern unsafe int RegEnumValueW(nint key, int i, char* name, ref int length, nint zero, out uint type, byte* data, ref int size);
}

// What is different between two states of a key.
internal sealed record RegOther(string What, string Path, string? Name, RegVal? Was, RegVal? Is)
{
	internal string Key => What + "\0" + Path + "\0" + Name;
}

internal static class RegDiff
{
	internal const string New = "New", Gone = "Gone", Other = "Changed", Same = "Same";

	internal static List<RegOther> Of(RegBranch? was, RegBranch? now, string path)
	{
		List<RegOther> all = new List<RegOther>();
		Add(all, was, now, path);
		return all;
	}

	private static void Add(List<RegOther> all, RegBranch? was, RegBranch? now, string path)
	{
		if (was == null || now == null)
		{
			RegBranch? one = was ?? now;
			if (one == null)
			{
				return;
			}
			string what = was == null ? New : Gone;
			all.Add(new RegOther(what, path, null, null, null));
			foreach (RegVal v in one.Values)
			{
				all.Add(new RegOther(what, path, v.Name, was == null ? null : v, was == null ? v : null));
			}
			foreach (RegBranch s in one.Subs)
			{
				Add(all, was == null ? null : s, was == null ? s : null, path + "\\" + s.Name);
			}
			return;
		}
		Dictionary<string, RegVal> had = was.Values.GroupBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
		foreach (RegVal v in now.Values.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase))
		{
			if (!had.Remove(v.Name, out RegVal? old))
			{
				all.Add(new RegOther(New, path, v.Name, null, v));
			}
			else if (!old.Same(v))
			{
				all.Add(new RegOther(Other, path, v.Name, old, v));
			}
		}
		foreach (RegVal v in had.Values)
		{
			all.Add(new RegOther(Gone, path, v.Name, v, null));
		}
		Dictionary<string, RegBranch> subs = was.Subs.GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
		foreach (RegBranch s in now.Subs)
		{
			subs.Remove(s.Name, out RegBranch? old);
			Add(all, old, s, path + "\\" + s.Name);
		}
		foreach (RegBranch s in subs.Values)
		{
			Add(all, s, null, path + "\\" + s.Name);
		}
	}

	// What an import would do, line by line: each wish of the file against what is there.
	internal static List<RegOther> Preview(IEnumerable<RegFile.Wish> wishes, IEnumerable<RegStep> steps)
	{
		List<RegOther> all = new List<RegOther>();
		HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (RegStep s in steps)
		{
			if (s.Act == RegAct.Value)
			{
				RegVal? was = RegKeys.Value(s.Path, s.Name, out _);
				string what = was == null ? s.Is == null ? Same : New : s.Is == null ? Gone : was.Same(s.Is) ? Same : Other;
				all.Add(new RegOther(what, s.Path, s.Name, was, s.Is));
			}
			else
			{
				RegBranch? was = RegKeys.Branch(s.Path, new List<string>(), out _);
				all.AddRange(Of(was, s.IsBranch, s.Path));
				seen.Add(s.Path);
			}
		}
		// (keys that are only named and are there already)
		seen.UnionWith(all.Select(o => o.Path));
		foreach (RegFile.Wish w in wishes)
		{
			if (w.Name == null && !w.Away && seen.Add(w.Path))
			{
				all.Add(new RegOther(Same, w.Path, null, null, null));
			}
		}
		return all;
	}
}

// Tells when something in a key changes: a value, or the names of the keys right below it. Costs nothing while nothing happens.
internal sealed class RegWatch : IDisposable
{
	private readonly nint _key;

	private readonly AutoResetEvent _rang = new AutoResetEvent(false);

	private readonly RegisteredWaitHandle? _wait;

	private bool _over;

	internal static RegWatch? Of(string path, Action changed)
	{
		if (path.Length == 0 || RegKeys.Open(path, RegKeys.Notify_, out nint key) != 0)
		{
			return null;
		}
		return new RegWatch(key, changed);
	}

	internal static int QaOpen;   // how many there are

	private RegWatch(nint key, Action changed)
	{
		_key = key;
		Interlocked.Increment(ref QaOpen);
		if (Arm())
		{
			_wait = ThreadPool.RegisterWaitForSingleObject(_rang, delegate
			{
				lock (_rang)
				{
					if (_over)
					{
						return;
					}
					Arm();   // (not any more when the key was deleted: whoever shows it finds out when it reads)
				}
				changed();
			}, null, Timeout.Infinite, executeOnlyOnce: false);
		}
	}

	// (names, values and their data; not bound to the thread that asks)
	private bool Arm() => RegNotifyChangeKeyValue(_key, false, 0x10000005, _rang.SafeWaitHandle, true) == 0;

	public void Dispose()
	{
		lock (_rang)
		{
			if (_over)
			{
				return;
			}
			_over = true;
		}
		Interlocked.Decrement(ref QaOpen);
		_wait?.Unregister(null);
		RegKeys.Close(_key);
		_rang.Dispose();
	}

	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern int RegNotifyChangeKeyValue(nint key, bool below, uint what, SafeHandle rang, bool later);
}
