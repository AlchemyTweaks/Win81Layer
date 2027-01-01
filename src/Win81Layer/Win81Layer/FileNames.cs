#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace Win81Layer;

// The names of all files on the fixed drives, for Quick Search. A helper (FileNamesHelper: this program with --file-names)
// reads them from the file system's own table, writes them to one file per drive and ends. The search reads those files
// where they lie on the disk, and only while its window is open, so nothing of them stays with the launcher. What has
// changed since they were written is read from the drive's change journal, which takes a moment.
internal sealed unsafe class FileNames : IDisposable
{
	internal sealed record Hit(string Path, string Name, bool Folder, int Score);

	internal sealed record Found(List<Hit> Hits, long Count, double Ms);

	private const int Keep = 200;

	private readonly List<Drive> _drives = new List<Drive>();

	private readonly ReaderWriterLockSlim _use = new ReaderWriterLockSlim();

	private bool _gone;

	internal static string Folder => TestFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "names");

	internal static string? TestFolder;

	// The drives it knows: fixed, NTFS (only that has the table and the journal), and with a letter.
	internal static char[] Letters()
	{
		return DriveInfo.GetDrives().Where(d =>
		{
			try { return d.DriveType == DriveType.Fixed && d.IsReady && d.DriveFormat == "NTFS"; }
			catch { return false; }
		}).Select(d => char.ToUpperInvariant(d.Name[0])).OrderBy(c => c != char.ToUpperInvariant(Environment.SystemDirectory[0])).ToArray();
	}

	// Any thread but the bars': it opens the lists there are and reads what has changed since.
	// The drives whose list is missing, or too old for the journal, are returned.
	internal char[] Open(char[] letters)
	{
		List<char> missing = new List<char>();
		foreach (char letter in letters)
		{
			_use.EnterWriteLock();
			try
			{
				if (_gone)
				{
					return Array.Empty<char>();
				}
				Drive? old = _drives.Find(d => d.Letter == letter);
				if (old != null && !NamesFile.Fits(old.File.Head, letter))
				{
					_drives.Remove(old);   // (another disk has the letter now)
					old.File.Dispose();
					old = null;
				}
				string? file = NamesFile.Latest(Folder, letter);
				if (file == null)
				{
					missing.Add(letter);
				}
				else if (old == null || !string.Equals(old.File.Path, file, StringComparison.OrdinalIgnoreCase))
				{
					NamesFile? names = NamesFile.Open(file, letter);
					if (names == null)
					{
						missing.Add(letter);
						continue;
					}
					Drive now = new Drive(letter, names);
					if (old != null)
					{
						_drives[_drives.IndexOf(old)] = now;
						old.File.Dispose();
					}
					else
					{
						_drives.Add(now);
					}
				}
			}
			finally
			{
				_use.ExitWriteLock();
			}
		}
		foreach (Drive d in Drives())
		{
			if (!d.CatchUp())
			{
				missing.Add(d.Letter);
			}
		}
		return missing.ToArray();
	}

	private Drive[] Drives()
	{
		_use.EnterReadLock();
		try { return _drives.ToArray(); }
		finally { _use.ExitReadLock(); }
	}

	internal long Count => Drives().Sum(d => (long)d.File.Count);

	internal bool Many => Drives().Any(d => d.Fresh.Count > 40000);

	public void Dispose()
	{
		_use.EnterWriteLock();
		try
		{
			_gone = true;
			_drives.ForEach(d => d.File.Dispose());
			_drives.Clear();
		}
		finally
		{
			_use.ExitWriteLock();
		}
	}

	// folders: null for both, or only folders, or only files.
	// under: only what lies in this folder of this drive, or below it.
	internal Found? Find(string text, bool? folders, int max, CancellationToken stop, (char Letter, uint Folder)? under = null)
	{
		long began = System.Diagnostics.Stopwatch.GetTimestamp();
		if (NameQuery.Of(text) is not NameQuery q)
		{
			return new Found(new List<Hit>(), 0, 0.0);
		}
		_use.EnterReadLock();
		try
		{
			if (_gone)
			{
				return null;
			}
			foreach (Drive d in _drives)
			{
				d.CatchUp();
			}
			List<(Drive Drive, int From, int To)> parts = new List<(Drive, int, int)>();
			uint only = under is { Folder: not Volume.Root } u ? u.Folder : 0u;
			List<Drive> drives = under == null ? _drives : _drives.Where(d => d.Letter == under.Value.Letter).ToList();
			const int Part = 131072;
			foreach (Drive d in drives)
			{
				for (int i = 0; i < d.File.Count; i += Part)
				{
					parts.Add((d, i, Math.Min(d.File.Count, i + Part)));
				}
			}
			long count = 0;
			Best all = new Best(only);
			object gate = new object();
			Parallel.For(0, parts.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 6) }, () => new Best(only), (i, state, mine) =>
			{
				if (stop.IsCancellationRequested)
				{
					state.Stop();
					return mine;
				}
				parts[i].Drive.Search(q, folders, parts[i].From, parts[i].To, mine);
				return mine;
			}, mine =>
			{
				lock (gate)
				{
					count += mine.Count;
					all.Take(mine);
				}
			});
			foreach (Drive d in drives)
			{
				Best more = new Best(only);
				d.SearchRest(q, folders, more);
				count += more.Count;
				all.Take(more);
			}
			if (stop.IsCancellationRequested)
			{
				return null;
			}
			List<Hit> hits = new List<Hit>();
			HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach ((int score, Drive d, uint at) in all.Sorted())
			{
				if (d.Describe(at) is not (string path, string name, bool folder) || (q.PathPart.Length > 0 && !NameQuery.Fold(path).Contains(q.PathPart, StringComparison.Ordinal)))
				{
					count--;
					continue;
				}
				if (hits.Count < max && seen.Add(path))
				{
					hits.Add(new Hit(path, name, folder, score));
				}
			}
			return new Found(hits, Math.Max(count, hits.Count), System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds);
		}
		finally
		{
			_use.ExitReadLock();
		}
	}

	// The best of what one thread has found.
	private sealed class Best
	{
		private readonly PriorityQueue<(int Score, Drive Drive, uint At), int> _q = new PriorityQueue<(int, Drive, uint), int>(Keep + 1);

		internal long Count;

		private readonly uint _under;

		private Dictionary<uint, bool>? _in;

		internal Best(uint under) => _under = under;

		// Whether what this folder holds lies below the one that is searched; asked once for each folder.
		internal bool Takes(Drive d, uint folder)
		{
			if (_under == 0u)
			{
				return true;
			}
			_in ??= new Dictionary<uint, bool> { [_under] = true, [Volume.Root] = false };
			if (_in.TryGetValue(folder, out bool known))
			{
				return known;
			}
			List<uint> way = new List<uint>();
			bool yes = false;
			for (uint? f = folder; f is uint at && way.Count < 200; f = d.Above(at))
			{
				if (_in.TryGetValue(at, out bool there))
				{
					yes = there;
					break;
				}
				way.Add(at);
			}
			foreach (uint w in way)
			{
				_in[w] = yes;
			}
			return yes;
		}

		internal int Least => _q.Count < Keep ? int.MinValue : _q.Peek().Score;

		internal void Add(int score, Drive d, uint at)
		{
			Count++;
			Put(score, d, at);
		}

		private void Put(int score, Drive d, uint at)
		{
			if (_q.Count < Keep)
			{
				_q.Enqueue((score, d, at), score);
			}
			else if (score > _q.Peek().Score)
			{
				_q.EnqueueDequeue((score, d, at), score);
			}
		}

		internal void Take(Best other)
		{
			foreach (((int score, Drive d, uint at), _) in other._q.UnorderedItems)
			{
				Put(score, d, at);
			}
		}

		internal IEnumerable<(int Score, Drive Drive, uint At)> Sorted() => _q.UnorderedItems.Select(x => x.Element).OrderByDescending(x => x.Score).ThenBy(x => x.Drive.Letter).ThenBy(x => x.At);
	}

	// A file that came, went or got another name since the list was written.
	internal sealed record Change(uint Parent, string Name, NamesFile.Trait Is, bool Gone);

	private sealed class Drive
	{
		internal readonly char Letter;

		internal readonly NamesFile File;

		private readonly object _gate = new object();

		private long _next, _asked;

		private bool _lost;

		private const uint FreshBit = 0x80000000u;

		// (replaced as a whole when something changes: a search that is under way goes on with the one it has)
		internal volatile Dictionary<uint, Change> Fresh = new Dictionary<uint, Change>();

		internal Drive(char letter, NamesFile file)
		{
			Letter = letter;
			File = file;
			_next = file.Head.Next;
		}

		// False: the journal no longer reaches back to where the list was written.
		internal bool CatchUp()
		{
			lock (_gate)
			{
				long now = Environment.TickCount64;
				if (_lost || (_asked != 0 && now - _asked < 700))
				{
					return !_lost;
				}
				_asked = now;
				using SafeFileHandle volume = Volume.Open(Letter);
				if (volume.IsInvalid || !Volume.Journal(volume, out Volume.JournalFacts j))
				{
					return true;   // (what is there is still good for searching)
				}
				if (j.Id != File.Head.Journal || j.First > _next)
				{
					_lost = true;
					return false;
				}
				if (j.Next == _next)
				{
					return true;
				}
				Dictionary<uint, Change> fresh = new Dictionary<uint, Change>(Fresh);
				long next = Volume.Changes(volume, j.Id, _next, fresh);
				if (next < 0)
				{
					_lost = true;
					return false;
				}
				_next = next;
				Fresh = fresh;
				return true;
			}
		}

		internal void Search(NameQuery q, bool? folders, int from, int to, Best best)
		{
			if (!q.LeadIsPlain)
			{
				return;   // names with other than plain letters lie apart (SearchRest)
			}
			byte* names = File.Names;
			uint* at = File.At;
			NamesFile.Trait* traits = File.Traits;
			Dictionary<uint, Change> fresh = Fresh;
			long pos = at[from], end = at[to];
			int i = from;
			while (true)
			{
				pos = NameQuery.Next(names, pos, end, q.Lead);
				if (pos < 0)
				{
					return;
				}
				// which name that is: it cannot be far from the last one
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
				NamesFile.Trait t = traits[i];
				long start = at[i], stop = at[i + 1] - 1;
				if ((t.Kind & NamesFile.Wide) == 0 && (folders == null || folders == ((t.Kind & NamesFile.Dir) != 0)))
				{
					int score = q.Score(new ReadOnlySpan<byte>(names + start, (int)(stop - start)), (int)(pos - start), t, Letter);
					if (score > int.MinValue && (fresh.Count == 0 || !fresh.ContainsKey(File.Rec[i])) && best.Takes(this, File.Parent[i]))
					{
						best.Add(score, this, (uint)i);
					}
				}
				pos = stop + 1;
				if (++i >= to)
				{
					return;
				}
			}
		}

		// The names with other than plain letters, which are kept in a simple form for it, and those that are new.
		internal void SearchRest(NameQuery q, bool? folders, Best best)
		{
			Dictionary<uint, Change> fresh = Fresh;
			long pos = 0, end = File.WideAt[File.Head.Wide];
			int i = 0;
			while ((pos = NameQuery.Next(File.WideNames, pos, end, q.Lead)) >= 0)
			{
				while (File.WideAt[i + 1] <= pos)
				{
					i++;
				}
				uint index = File.WideIndex[i];
				NamesFile.Trait t = File.Traits[index];
				long start = File.WideAt[i], stop = File.WideAt[i + 1] - 1;
				if (folders == null || folders == ((t.Kind & NamesFile.Dir) != 0))
				{
					int score = q.Score(new ReadOnlySpan<byte>(File.WideNames + start, (int)(stop - start)), (int)(pos - start), t, Letter);
					if (score > int.MinValue && !fresh.ContainsKey(File.Rec[index]) && best.Takes(this, File.Parent[index]))
					{
						best.Add(score, this, index);
					}
				}
				pos = stop + 1;
			}
			foreach ((uint rec, Change c) in fresh)
			{
				if (c.Gone || (folders != null && folders != ((c.Is.Kind & NamesFile.Dir) != 0)))
				{
					continue;
				}
				byte[] name = Encoding.UTF8.GetBytes(NameQuery.Fold(c.Name));
				fixed (byte* n = name)
				{
					long found = n == null ? -1 : NameQuery.Next(n, 0, name.Length, q.Lead);
					if (found >= 0)
					{
						NamesFile.Trait t = c.Is;
						t.Place = PlaceOf(c.Parent, fresh);
						int score = q.Score(name, (int)found, t, Letter);
						if (score > int.MinValue && best.Takes(this, c.Parent))
						{
							best.Add(score, this, rec | FreshBit);
						}
					}
				}
			}
		}

		// The folder a folder is in; null: it is gone.
		internal uint? Above(uint folder)
		{
			if (Fresh.TryGetValue(folder, out Change? c))
			{
				return c.Gone ? null : c.Parent;
			}
			int i = File.Find(folder);
			return i < 0 ? null : File.Parent[i];
		}

		private byte PlaceOf(uint parent, Dictionary<uint, Change> fresh)
		{
			for (int deep = 0; deep < 64 && parent != Volume.Root; deep++)
			{
				if (!fresh.TryGetValue(parent, out Change? c))
				{
					int i = File.Find(parent);
					return i < 0 ? (byte)0 : File.Traits[i].Place;
				}
				parent = c.Parent;
			}
			return 0;
		}

		internal (string Path, string Name, bool Folder)? Describe(uint at)
		{
			Dictionary<uint, Change> fresh = Fresh;
			uint rec, parent;
			string name;
			bool folder;
			if ((at & FreshBit) != 0)
			{
				rec = at & ~FreshBit;
				if (!fresh.TryGetValue(rec, out Change? c) || c.Gone)
				{
					return null;
				}
				(parent, name, folder) = (c.Parent, c.Name, (c.Is.Kind & NamesFile.Dir) != 0);
			}
			else
			{
				(parent, name, folder) = (File.Parent[at], File.Name((int)at), (File.Traits[at].Kind & NamesFile.Dir) != 0);
			}
			List<string> up = new List<string> { name };
			while (parent != Volume.Root)
			{
				if (up.Count > 200)
				{
					return null;
				}
				if (fresh.TryGetValue(parent, out Change? c))
				{
					if (c.Gone)
					{
						return null;
					}
					up.Add(c.Name);
					parent = c.Parent;
				}
				else
				{
					int i = File.Find(parent);
					if (i < 0)
					{
						return null;
					}
					up.Add(File.Name(i));
					parent = File.Parent[i];
				}
			}
			up.Reverse();
			return (Letter + ":\\" + string.Join("\\", up), name, folder);
		}
	}
}

// What was typed: every word has to be in the name, a word with a backslash looks at the path, *.ext at the end of the name.
internal sealed class NameQuery
{
	private readonly List<byte[]> _others = new List<byte[]>();

	private byte[] _ends = Array.Empty<byte>();

	internal byte[] Lead = Array.Empty<byte>();

	internal string PathPart = "";

	internal bool LeadIsPlain;

	internal static NameQuery? Of(string text)
	{
		List<string> words = new List<string>();
		NameQuery q = new NameQuery();
		foreach (string part in Split(Fold(text)))
		{
			string word = part.Replace('/', '\\');
			int slash = word.LastIndexOf('\\');
			if (slash >= 0)
			{
				q.PathPart = word.TrimEnd('\\');
				word = slash == word.Length - 1 ? q.PathPart[(q.PathPart.LastIndexOf('\\') + 1)..] : word[(slash + 1)..];
			}
			if (word.Contains('*') || word.Contains('?'))
			{
				string[] pieces = word.Split('*', '?').Where(p => p.Length > 0).ToArray();
				if (pieces.Length > 0 && !word.EndsWith('*') && !word.EndsWith('?'))
				{
					q._ends = Encoding.UTF8.GetBytes(pieces[^1]);
				}
				words.AddRange(pieces);
			}
			else if (word.Length > 0)
			{
				words.Add(word);
			}
		}
		if (words.Count == 0)
		{
			return null;
		}
		// the longest word is looked for, the others only where it was found; plain letters are found faster
		List<byte[]> bytes = words.Select(Encoding.UTF8.GetBytes).ToList();
		int lead = Enumerable.Range(0, bytes.Count).OrderByDescending(i => bytes[i].Length).First();
		q.Lead = bytes[lead];
		q.LeadIsPlain = q.Lead.All(b => b < 0x80);
		bytes.RemoveAt(lead);
		q._others.AddRange(bytes);
		return q.Lead.Length < 2 ? null : q;
	}

	private static IEnumerable<string> Split(string text)
	{
		StringBuilder word = new StringBuilder();
		bool quoted = false;
		foreach (char c in text)
		{
			if (c == '"')
			{
				quoted = !quoted;
			}
			else if (char.IsWhiteSpace(c) && !quoted)
			{
				if (word.Length > 0)
				{
					yield return word.ToString();
				}
				word.Clear();
			}
			else
			{
				word.Append(c);
			}
		}
		if (word.Length > 0)
		{
			yield return word.ToString();
		}
	}

	// Small letters without accents, so that every way of writing a word is the same.
	internal static string Fold(string s)
	{
		if (System.Text.Ascii.IsValid(s))
		{
			return s.ToLowerInvariant();
		}
		try { s = s.Normalize(NormalizationForm.FormD); }
		catch (ArgumentException) { return s.ToLowerInvariant(); }
		StringBuilder b = new StringBuilder(s.Length);
		foreach (char c in s)
		{
			if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
			{
				char low = char.ToLowerInvariant(c);
				b.Append(low == '\u03C2' ? '\u03C3' : low);
			}
		}
		return b.ToString();
	}

	// int.MinValue: another word is missing. Higher is better: the whole name, its beginning, the beginning of a word in it,
	// then anywhere; the user's own files before programs' and Windows' own; what changed lately, short names, folders.
	internal int Score(ReadOnlySpan<byte> name, int at, NamesFile.Trait t, char drive)
	{
		foreach (byte[] other in _others)
		{
			if (!Has(name, other))
			{
				return int.MinValue;
			}
		}
		if (_ends.Length > 0 && (name.Length < _ends.Length || !Same(name[^_ends.Length..], _ends)))
		{
			return int.MinValue;
		}
		int best = Fit(name, at);
		// (the word may begin another part of the name further on)
		for (int from = at + 1; best < 600 && from + Lead.Length <= name.Length; from++)
		{
			if (Same(name.Slice(from, Lead.Length), Lead))
			{
				best = Math.Max(best, Fit(name, from));
			}
		}
		best -= t.Place switch { NamesFile.Own => 0, NamesFile.Programs => 90, NamesFile.System => 170, NamesFile.Data => 210, _ => 420 };
		if ((t.Kind & NamesFile.Hidden) != 0)
		{
			best -= 60;
		}
		if ((t.Kind & NamesFile.Dir) != 0)
		{
			best += 30;
		}
		else if (name.Length > 4 && (Same(name[^4..], ".exe"u8) || Same(name[^4..], ".lnk"u8)))
		{
			best += 25;
		}
		return best + t.Late * 80 / 65535 - Math.Min(name.Length, 80) / 2;
	}

	private int Fit(ReadOnlySpan<byte> name, int at)
	{
		int after = at + Lead.Length;
		bool whole = after == name.Length || !Letter(name[after]);
		if (at == 0)
		{
			return after == name.Length ? 1000 : name[after] == (byte)'.' && name[(after + 1)..].IndexOf((byte)'.') < 0 ? 960 : whole ? 840 : 800;
		}
		bool begins = !Letter(name[at - 1]) || (name[at] is >= (byte)'A' and <= (byte)'Z' && name[at - 1] is >= (byte)'a' and <= (byte)'z');
		return begins ? (whole ? 640 : 600) : 400;
	}

	private static bool Letter(byte b) => b >= 0x80 || (uint)(b - '0') <= 9 || (uint)((b | 0x20) - 'a') <= 25;

	private static bool Has(ReadOnlySpan<byte> name, byte[] word)
	{
		for (int i = 0; i + word.Length <= name.Length; i++)
		{
			if (Low(name[i]) == word[0] && Same(name.Slice(i, word.Length), word))
			{
				return true;
			}
		}
		return false;
	}

	private static byte Low(byte b) => (uint)(b - 'A') <= 25 ? (byte)(b | 0x20) : b;

	private static bool Same(ReadOnlySpan<byte> name, ReadOnlySpan<byte> word)
	{
		for (int i = 0; i < word.Length; i++)
		{
			if (Low(name[i]) != word[i])
			{
				return false;
			}
		}
		return true;
	}

	// Where the word is next, or -1. Thirty-two places at a time are asked for its first and its last letter.
	internal static unsafe long Next(byte* p, long from, long end, byte[] word)
	{
		int n = word.Length;
		long last = end - n;
		if (last < from)
		{
			return -1;
		}
		fixed (byte* w = word)
		{
			if (Vector256.IsHardwareAccelerated)
			{
				Vector256<byte> small = Vector256.Create((byte)0x20), first = Vector256.Create((byte)(w[0] | 0x20)), final = Vector256.Create((byte)(w[n - 1] | 0x20));
				for (; from + 32 <= last; from += 32)
				{
					uint bits = (Vector256.Equals(Vector256.Load(p + from) | small, first) & Vector256.Equals(Vector256.Load(p + from + n - 1) | small, final)).ExtractMostSignificantBits();
					while (bits != 0)
					{
						long at = from + System.Numerics.BitOperations.TrailingZeroCount(bits);
						if (Same(new ReadOnlySpan<byte>(p + at, n), word))
						{
							return at;
						}
						bits &= bits - 1;
					}
				}
			}
			else if (Vector128.IsHardwareAccelerated)
			{
				Vector128<byte> small = Vector128.Create((byte)0x20), first = Vector128.Create((byte)(w[0] | 0x20)), final = Vector128.Create((byte)(w[n - 1] | 0x20));
				for (; from + 16 <= last; from += 16)
				{
					uint bits = (Vector128.Equals(Vector128.Load(p + from) | small, first) & Vector128.Equals(Vector128.Load(p + from + n - 1) | small, final)).ExtractMostSignificantBits();
					while (bits != 0)
					{
						long at = from + System.Numerics.BitOperations.TrailingZeroCount(bits);
						if (Same(new ReadOnlySpan<byte>(p + at, n), word))
						{
							return at;
						}
						bits &= bits - 1;
					}
				}
			}
			for (; from <= last; from++)
			{
				if (Low(p[from]) == w[0] && Same(new ReadOnlySpan<byte>(p + from, n), word))
				{
					return from;
				}
			}
		}
		return -1;
	}
}
