#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace Win81Layer;

// All names of all drives while Find files is open: the lists as they lie on the disk, and beside them what has changed since. A file is a
// number: its place in the list of its drive after those of the drives before it, and behind all lists the files that are new. One thread
// (SeekEngine) changes this; the window reads names and paths from it at the same time.
internal sealed unsafe class SeekBase : IDisposable
{
	// A file that is not in the list, or not any more as it stands there. It is never changed, only put in the place of an older one.
	internal sealed class Item
	{
		internal Drive In = null!;
		internal uint Rec, Parent, When;
		internal long Size;
		internal string Name = "";
		internal byte* Text, Raw;
		internal int Length, RawLength;
		internal byte Kind, Place;
		internal bool Gone, Doubt;

		internal Item With(SeekVolume.Seen s)
		{
			Item i = (Item)MemberwiseClone();
			(i.Size, i.When, i.Doubt) = (s.Size, s.When, false);
			return i;
		}
	}

	internal sealed class Drive
	{
		internal char Letter;
		internal int No, Base, Count;
		internal NamesFile Names = null!;
		internal SeekFacts? Facts;
		internal long Next;
		internal bool Lost;   // the journal does not reach back to the list

		internal SeekRoom BlockRoom = null!, BitRoom = null!;

		internal uint* Blocks;     // for every 64 numbers of files, where they begin in the list

		internal uint MostRec;

		internal ulong* Dead, Doubt, Newer;   // a bit for each file of the list: gone or named anew; its size is not sure; its size is in Later

		internal int Doubts;

		internal readonly ConcurrentDictionary<int, SeekVolume.Seen> Later = new ConcurrentDictionary<int, SeekVolume.Seen>();

		internal readonly ConcurrentDictionary<uint, int> Fresh = new ConcurrentDictionary<uint, int>();   // the number of a file to its item

		// Its place in the list, or -1.
		internal int Find(uint rec)
		{
			if (rec > MostRec)
			{
				return -1;
			}
			int low = (int)Blocks[rec >> 6], high = (int)Blocks[(rec >> 6) + 1] - 1;
			uint* all = Names.Rec;
			while (low <= high)
			{
				int mid = (low + high) >>> 1;
				uint r = all[mid];
				if (r == rec)
				{
					return mid;
				}
				if (r < rec) low = mid + 1; else high = mid - 1;
			}
			return -1;
		}

		internal static bool Is(ulong* bits, int i) => (bits[i >> 6] >> (i & 63) & 1uL) != 0;

		internal static void Set(ulong* bits, int i) => bits[i >> 6] |= 1uL << (i & 63);

		internal static void Unset(ulong* bits, int i) => bits[i >> 6] &= ~(1uL << (i & 63));

		internal void Dispose()
		{
			Names.Dispose();
			Facts?.Dispose();
			BlockRoom.Dispose();
			BitRoom.Dispose();
		}
	}

	internal Drive[] Drives = Array.Empty<Drive>();

	internal int Total;   // in the lists; from there on: items

	internal volatile Item[] Items = new Item[64];

	internal int ItemCount;

	internal readonly List<char> Missing = new List<char>();   // drives without a list

	internal bool HasFacts => Drives.Length > 0 && Drives.All(d => d.Facts != null);

	internal bool CanLook = true;   // the drives themselves can be opened (administrator rights)

	internal static bool? QaShut;   // the tests: whether they can

	internal static bool Opens(char letter)
	{
		if (QaShut is bool shut)
		{
			return !shut;
		}
		using SafeFileHandle volume = Volume.Open(letter);
		return !volume.IsInvalid;
	}

	// Every drive that has a list. folder: where the lists are.
	internal static HashSet<char>? QaAway;   // the tests: drives whose lists are not there yet

	internal static SeekBase Open(string folder, char[] letters)
	{
		SeekBase b = new SeekBase();
		List<Drive> drives = new List<Drive>();
		foreach (char letter in letters)
		{
			if (QaAway?.Contains(letter) == true || NamesFile.Latest(folder, letter) is not string path || NamesFile.Open(path, letter) is not NamesFile names)
			{
				b.Missing.Add(letter);
				continue;
			}
			if ((long)b.Total + names.Count > 1900000000L)
			{
				names.Dispose();
				continue;
			}
			Drive d = new Drive { Letter = letter, No = drives.Count, Base = b.Total, Count = names.Count, Names = names, Facts = SeekFacts.Open(names), Next = names.Head.Next };
			d.MostRec = names.Count == 0 ? 0u : names.Rec[names.Count - 1];
			d.BlockRoom = new SeekRoom(((d.MostRec >> 6) + 2L) * 4L);
			d.Blocks = (uint*)d.BlockRoom.P;
			uint block = 0, blocks = (d.MostRec >> 6) + 2;
			for (int i = 0; i < names.Count; i++)
			{
				for (uint at = names.Rec[i] >> 6; block <= at && block < blocks;)
				{
					d.Blocks[block++] = (uint)i;
				}
			}
			for (; block < blocks; block++)
			{
				d.Blocks[block] = (uint)names.Count;
			}
			long words = (names.Count + 63L) / 64L + 1L;
			d.BitRoom = new SeekRoom(words * 24L, zero: true);
			d.Dead = (ulong*)d.BitRoom.P;
			d.Doubt = d.Dead + words;
			d.Newer = d.Doubt + words;
			b.Total += names.Count;
			drives.Add(d);
		}
		b.Drives = drives.ToArray();
		return b;
	}

	// ----- text of items: kept until all is closed

	private readonly List<SeekRoom> _texts = new List<SeekRoom>();

	private byte* _text;

	private int _textLeft;

	private byte* Keep(ReadOnlySpan<byte> s)
	{
		if (_textLeft < s.Length + 1)
		{
			SeekRoom r = new SeekRoom(Math.Max(1 << 16, s.Length + 1));
			_texts.Add(r);
			_text = (byte*)r.P;
			_textLeft = (int)r.Bytes;
		}
		byte* at = _text;
		s.CopyTo(new Span<byte>(at, s.Length));
		at[s.Length] = 0;
		_text += s.Length + 1;
		_textLeft -= s.Length + 1;
		return at;
	}

	private Item Make(Drive d, uint rec, uint parent, string name, byte kind)
	{
		byte[] raw = Encoding.UTF8.GetBytes(name);
		Item i = new Item { In = d, Rec = rec, Parent = parent, Name = name, Raw = Keep(raw), RawLength = raw.Length, Doubt = true };
		i.Text = i.Raw;
		(i.Length, i.Kind) = (raw.Length, kind);
		if (raw.Length != name.Length)
		{
			byte[] simple = Encoding.UTF8.GetBytes(NameQuery.Fold(name));
			i.Text = Keep(simple);
			(i.Length, i.Kind) = (simple.Length, (byte)(kind | NamesFile.Wide));
		}
		i.Place = PlaceOf(d, parent);
		return i;
	}

	private int Put(Item i)
	{
		if (ItemCount == Items.Length)
		{
			Item[] more = new Item[ItemCount * 2];
			Items.CopyTo(more, 0);
			Items = more;
		}
		Items[ItemCount] = i;
		i.In.Fresh[i.Rec] = ItemCount;
		return Total + ItemCount++;
	}

	private byte PlaceOf(Drive d, uint parent)
	{
		for (int deep = 0; deep < 64 && parent != Volume.Root; deep++)
		{
			int r = Number(d, parent);
			if (r < 0)
			{
				return 0;
			}
			if (r < Total)
			{
				return d.Names.Traits[r - d.Base].Place;
			}
			parent = Items[r - Total].Parent;
		}
		return 0;
	}

	// ----- what a number means

	internal Drive DriveOf(int r)
	{
		if (r >= Total)
		{
			return Items[r - Total].In;
		}
		Drive[] all = Drives;
		int i = all.Length - 1;
		while (i > 0 && all[i].Base > r) i--;
		return all[i];
	}

	// The file with this number on a drive as it is now: -1 when it is gone.
	internal int Number(Drive d, uint rec)
	{
		int i = d.Find(rec);
		if (i >= 0 && !Drive.Is(d.Dead, i))
		{
			return d.Base + i;
		}
		return d.Fresh.TryGetValue(rec, out int n) && !Items[n].Gone ? Total + n : -1;
	}

	internal bool Alive(int r)
	{
		if (r >= Total)
		{
			return !Items[r - Total].Gone;
		}
		Drive d = DriveOf(r);
		return !Drive.Is(d.Dead, r - d.Base);
	}

	internal byte* Text(int r, out int length)
	{
		if (r >= Total)
		{
			Item i = Items[r - Total];
			length = i.Length;
			return i.Text;
		}
		Drive d = DriveOf(r);
		return SeekFacts.Text(d.Names, r - d.Base, out length);
	}

	internal string Name(int r)
	{
		if (r >= Total)
		{
			return Items[r - Total].Name;
		}
		Drive d = DriveOf(r);
		return d.Names.Name(r - d.Base);
	}

	// The same letter for letter, without a text being made of it.
	internal ReadOnlySpan<byte> Raw(int r)
	{
		if (r >= Total)
		{
			Item i = Items[r - Total];
			return new ReadOnlySpan<byte>(i.Raw, i.RawLength);
		}
		Drive d = DriveOf(r);
		uint at = d.Names.At[r - d.Base];
		return new ReadOnlySpan<byte>(d.Names.Names + at, (int)(d.Names.At[r - d.Base + 1] - at) - 1);
	}

	internal byte Kind(int r)
	{
		if (r >= Total)
		{
			return Items[r - Total].Kind;
		}
		Drive d = DriveOf(r);
		return d.Names.Traits[r - d.Base].Kind;
	}

	internal bool Folder(int r) => (Kind(r) & NamesFile.Dir) != 0;

	internal uint Parent(int r)
	{
		if (r >= Total)
		{
			return Items[r - Total].Parent;
		}
		Drive d = DriveOf(r);
		return d.Names.Parent[r - d.Base];
	}

	internal uint Rec(int r)
	{
		if (r >= Total)
		{
			return Items[r - Total].Rec;
		}
		Drive d = DriveOf(r);
		return d.Names.Rec[r - d.Base];
	}

	// Size and date. sure: false when they may be older than the file is now.
	internal SeekVolume.Seen Fact(int r, out bool sure)
	{
		if (r >= Total)
		{
			Item i = Items[r - Total];
			sure = !i.Doubt;
			return new SeekVolume.Seen { Size = i.Size, When = i.When };
		}
		Drive d = DriveOf(r);
		return Fact(d, r - d.Base, out sure);
	}

	internal static SeekVolume.Seen Fact(Drive d, int at, out bool sure)
	{
		sure = !Drive.Is(d.Doubt, at);
		if (Drive.Is(d.Newer, at) && d.Later.TryGetValue(at, out SeekVolume.Seen s))
		{
			return s;
		}
		if (d.Facts == null)
		{
			sure = false;
			return default;
		}
		SeekFacts.Fact f = d.Facts.At[at];
		sure &= f.When != 0u || f.Size != 0L;   // (nothing at all: its record could not be read then)
		return new SeekVolume.Seen { Size = f.Size, When = f.When };
	}

	internal static readonly string[] Roots = Enumerable.Range(0, 26).Select(i => (char)('A' + i) + ":\\").ToArray();

	// The folder something is in, without a last backslash but for a drive. null: one above it is gone.
	internal string? Way(Drive d, uint parent)
	{
		if (parent == Volume.Root)
		{
			return Roots[d.Letter - 'A'];
		}
		List<string> up = new List<string>();
		int length = 2;
		while (parent != Volume.Root)
		{
			int r = Number(d, parent);
			if (r < 0 || up.Count > 300)
			{
				return null;
			}
			string n = Name(r);
			length += n.Length + 1;
			up.Add(n);
			parent = Parent(r);
		}
		return string.Create(length, (d.Letter, up), static (s, from) =>
		{
			(s[0], s[1]) = (from.Letter, ':');
			int at = 2;
			for (int i = from.up.Count - 1; i >= 0; i--)
			{
				s[at++] = '\\';
				from.up[i].CopyTo(s.Slice(at));
				at += from.up[i].Length;
			}
		});
	}

	internal string? Path(int r)
	{
		string? way = Way(DriveOf(r), Parent(r));
		return way == null ? null : way.Length == 3 ? way + Name(r) : way + "\\" + Name(r);
	}

	// The number of a path; -1: it is not known. For what the user names himself, not for many.
	internal int Number(string path)
	{
		if (path.Length < 4 || path[1] != ':' || Array.Find(Drives, x => x.Letter == char.ToUpperInvariant(path[0])) is not Drive d)
		{
			return -1;
		}
		uint at = Volume.Root;
		int found = -1;
		foreach (string part in path.Substring(3).Split('\\', StringSplitOptions.RemoveEmptyEntries))
		{
			found = Child(d, at, part);
			if (found < 0)
			{
				return -1;
			}
			at = Rec(found);
		}
		return found;
	}

	private int Child(Drive d, uint parent, string name)
	{
		byte[] word = Encoding.UTF8.GetBytes(NameQuery.Fold(name));
		foreach (KeyValuePair<uint, int> f in d.Fresh)
		{
			Item i = Items[f.Value];
			if (!i.Gone && i.Parent == parent && SeekText.Equal(i.Text, i.Length, word))
			{
				return Total + f.Value;
			}
		}
		for (int i = 0; i < d.Count; i++)
		{
			if (d.Names.Parent[i] == parent && !Drive.Is(d.Dead, i))
			{
				byte* t = SeekFacts.Text(d.Names, i, out int n);
				if (SeekText.Equal(t, n, word))
				{
					return d.Base + i;
				}
			}
		}
		return -1;
	}

	// ----- what has changed

	internal sealed class News
	{
		internal readonly List<int> Gone = new List<int>(), Came = new List<int>(), Written = new List<int>();

		internal readonly Dictionary<int, int> Now = new Dictionary<int, int>();   // a file that was named anew: its number before, and now

		internal bool Folders;   // a folder is among them: what lies in it has another path

		internal bool Any => Gone.Count + Came.Count + Written.Count > 0;
	}

	private sealed class Seen
	{
		internal string? Name;
		internal uint Parent, Attributes;
		internal bool Gone, Died;   // Died: one with this number went before; what has it now is another file
		internal bool Linked;       // it got or lost one of several names
	}

	internal const int Few = 400;   // for so many that have changed size and date are asked for at once

	internal static Func<char, SeekVolume.Take, bool>? QaJournal;   // the tests: changes that are made up

	// Reads every drive's journal from where it was left. Where nothing happened this is one short question for each drive.
	internal News Look()
	{
		News news = new News();
		bool tried = false, could = false;
		foreach (Drive d in Drives)
		{
			Dictionary<uint, Seen> seen = new Dictionary<uint, Seen>();
			void Take(uint rec, uint parent, ReadOnlySpan<char> name, uint reason, uint attributes)
			{
				if (!seen.TryGetValue(rec, out Seen? s))
				{
					seen[rec] = s = new Seen();
				}
				if ((reason & SeekVolume.Deleted) != 0)
				{
					(s.Gone, s.Died, s.Name, s.Linked) = (true, true, null, false);
					return;
				}
				if ((reason & SeekVolume.Linked) != 0)
				{
					(s.Linked, s.Attributes) = (true, attributes);
				}
				if ((reason & (SeekVolume.Made | SeekVolume.Named)) != 0)
				{
					s.Gone = false;
					s.Parent = parent;
					s.Attributes = attributes;
					if (s.Name == null || !name.SequenceEqual(s.Name))
					{
						s.Name = new string(name);
					}
				}
			}
			if (QaShut == true)
			{
				tried = true;
				continue;
			}
			if (QaJournal != null)
			{
				if (d.Lost || !QaJournal(d.Letter, Take))
				{
					d.Lost = true;
					continue;
				}
			}
			else
			{
				if (d.Lost)
				{
					continue;
				}
				using SafeFileHandle volume = Volume.Open(d.Letter);
				tried = true;
				if (volume.IsInvalid)
				{
					continue;   // (what is there is still good for searching)
				}
				could = true;
				if (!Volume.Journal(volume, out Volume.JournalFacts j) || j.Id != d.Names.Head.Journal || j.First > d.Next)
				{
					d.Lost = true;
					continue;
				}
				if (j.Next == d.Next)
				{
					continue;
				}
				long next = SeekVolume.Changes(volume, j.Id, d.Next, SeekVolume.Made | SeekVolume.Deleted | SeekVolume.Named | SeekVolume.Written | SeekVolume.Linked, Take);
				if (next < 0)
				{
					d.Lost = true;
					continue;
				}
				d.Next = next;
			}
			Links(d, seen);
			foreach ((uint rec, Seen s) in seen)
			{
				Apply(d, rec, s, news);
			}
		}
		CanLook = could || !tried;
		// few: asked at once, so that what is on the screen is right
		if (news.Written.Count + news.Came.Count is > 0 and <= Few)
		{
			Sure(news.Written.Concat(news.Came).ToList(), CancellationToken.None);
		}
		return news;
	}

	internal static Func<char, uint, List<(uint Parent, string Name)>?>? QaNames;

	// The journal says that a file got or lost one of several names, not which ones are left: the file itself is asked. The name it is
	// listed by stays while it has it; otherwise another one takes its place.
	private void Links(Drive d, Dictionary<uint, Seen> seen)
	{
		uint[] some = seen.Where(x => x.Value.Linked).Select(x => x.Key).ToArray();
		if (some.Length == 0)
		{
			return;
		}
		using SafeFileHandle? volume = QaNames == null ? Volume.Open(d.Letter) : null;
		if (volume is { IsInvalid: true })
		{
			return;
		}
		using SeekVolume.Asker? ask = volume == null ? null : new SeekVolume.Asker(volume);
		foreach (uint rec in some)
		{
			Seen s = seen[rec];
			int now = Number(d, rec);
			(uint, string)? was = s.Name != null ? (s.Parent, s.Name) : now >= 0 && !s.Died ? (Parent(now), Name(now)) : null;
			if (SeekVolume.Listed(QaNames != null ? QaNames(d.Letter, rec) : ask!.Names(rec), was) is (uint parent, string name) && was != (parent, name))
			{
				(s.Parent, s.Name, s.Gone) = (parent, name, false);
			}
		}
	}

	private void Apply(Drive d, uint rec, Seen s, News news)
	{
		int at = d.Find(rec), now = Number(d, rec);
		bool listed = at >= 0 && !Drive.Is(d.Dead, at);
		byte kind = (byte)(((s.Attributes & 0x10) != 0 ? NamesFile.Dir : 0) | ((s.Attributes & 0x6) != 0 ? NamesFile.Hidden : 0));
		if (s.Gone)
		{
			if (now >= 0)
			{
				news.Folders |= Folder(now);
				Kill(d, at, listed, now, news);
				d.Fresh.TryRemove(rec, out _);
			}
			return;
		}
		if (s.Name != null && (now < 0 || Parent(now) != s.Parent || (Kind(now) & ~NamesFile.Wide) != kind || Name(now) != s.Name))
		{
			news.Folders |= now >= 0 && Folder(now);
			Item i = Make(d, rec, s.Parent, s.Name, kind);
			if (now >= 0)
			{
				Kill(d, at, listed, now, news);
			}
			int come = Put(i);
			news.Came.Add(come);
			if (now >= 0 && !s.Died)
			{
				news.Now[now] = come;
			}
			return;
		}
		if (now >= Total)
		{
			Item i = Items[now - Total];
			if (!i.Doubt)
			{
				Item again = i.With(default);
				(again.Size, again.When, again.Doubt) = (i.Size, i.When, true);
				Items[now - Total] = again;
			}
			news.Written.Add(now);
		}
		else if (now >= 0)
		{
			if (!Drive.Is(d.Doubt, at))
			{
				Drive.Set(d.Doubt, at);
				d.Doubts++;
			}
			news.Written.Add(now);
		}
	}

	private void Kill(Drive d, int at, bool listed, int now, News news)
	{
		if (listed)
		{
			if (Drive.Is(d.Doubt, at))
			{
				Drive.Unset(d.Doubt, at);
				d.Doubts--;
			}
			Drive.Set(d.Dead, at);
		}
		else
		{
			Item gone = Items[now - Total].With(default);
			gone.Gone = true;
			Items[now - Total] = gone;
		}
		news.Gone.Add(now);
	}

	internal bool Many => ItemCount > 40000 || Drives.Sum(d => d.Doubts + d.Later.Count) > 40000;

	// Size and date of these files as they are now, from the file system itself.
	internal void Sure(List<int> some, CancellationToken stop)
	{
		foreach (IGrouping<Drive, int> g in some.GroupBy(DriveOf))
		{
			int[] all = g.ToArray();
			if (QaSeen != null)
			{
				foreach (int r in all)
				{
					Keep(r, QaSeen(g.Key.Letter, Rec(r)));
				}
				continue;
			}
			int threads = all.Length < 200 ? 1 : 4, piece = (all.Length + threads - 1) / threads;
			SeekVolume.Seen[] seen = new SeekVolume.Seen[all.Length];
			bool[] had = new bool[all.Length];
			Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads }, t =>
			{
				using SafeFileHandle volume = Volume.Open(g.Key.Letter);
				if (volume.IsInvalid)
				{
					// (without the rights: the ordinary way, which is slow)
					for (int i = t * piece; i < Math.Min(all.Length, (t + 1) * piece) && !stop.IsCancellationRequested; i++)
					{
						had[i] = Ordinary(all[i], out seen[i]);
					}
					return;
				}
				using SeekVolume.Asker ask = new SeekVolume.Asker(volume);
				for (int i = t * piece; i < Math.Min(all.Length, (t + 1) * piece) && !stop.IsCancellationRequested; i++)
				{
					had[i] = ask.Of(Rec(all[i]), out seen[i]);
				}
			});
			for (int i = 0; i < all.Length; i++)
			{
				if (had[i])
				{
					Keep(all[i], seen[i]);
				}
			}
		}
	}

	internal static Func<char, uint, SeekVolume.Seen>? QaSeen;

	private bool Ordinary(int r, out SeekVolume.Seen s)
	{
		s = default;
		try
		{
			if (Path(r) is not string path || FileShell.Odd(new[] { path }) != null)
			{
				return false;   // (not that of another file)
			}
			FileInfo f = new FileInfo(path);
			if ((int)f.Attributes == -1)
			{
				return false;
			}
			s = new SeekVolume.Seen { Size = (f.Attributes & FileAttributes.Directory) != 0 ? 0L : f.Length, When = SeekVolume.Seconds(f.LastWriteTimeUtc.ToFileTimeUtc()) };
			return true;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			return false;
		}
	}

	private void Keep(int r, SeekVolume.Seen s)
	{
		if (r >= Total)
		{
			if (!Items[r - Total].Gone)
			{
				Items[r - Total] = Items[r - Total].With(s);
			}
			return;
		}
		Drive d = DriveOf(r);
		int at = r - d.Base;
		d.Later[at] = s;
		Drive.Set(d.Newer, at);
		if (Drive.Is(d.Doubt, at))
		{
			Drive.Unset(d.Doubt, at);
			d.Doubts--;
		}
	}

	// Everything that is not sure, before sizes or dates are compared.
	internal void AllSure(CancellationToken stop)
	{
		List<int> some = new List<int>();
		foreach (Drive d in Drives)
		{
			for (long w = 0, words = (d.Count + 63L) / 64L; w < words && d.Doubts > 0; w++)
			{
				for (ulong bits = d.Doubt[w]; bits != 0; bits &= bits - 1)
				{
					some.Add(d.Base + (int)(w * 64L) + System.Numerics.BitOperations.TrailingZeroCount(bits));
				}
			}
		}
		for (int i = 0; i < ItemCount; i++)
		{
			if (Items[i] is { Doubt: true, Gone: false })
			{
				some.Add(Total + i);
			}
		}
		if (some.Count > 0)
		{
			Sure(some, stop);
		}
	}

	private int _held = 1;

	// The engine and the window have it at the same time: whoever lets go last frees it.
	internal SeekBase Hold()
	{
		Interlocked.Increment(ref _held);
		return this;
	}

	public void Dispose()
	{
		if (Interlocked.Decrement(ref _held) != 0)
		{
			return;
		}
		foreach (Drive d in Drives)
		{
			d.Dispose();
		}
		Drives = Array.Empty<Drive>();
		_texts.ForEach(t => t.Dispose());
		_texts.Clear();
	}
}
