#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Win81Layer;

// What was open and what is not in its file yet: one list and one file for each tab with changes, in a folder of their own.
// A text is written under a new name first, then the list that names it, and only then are the older texts taken away, so that a
// list and its texts belong together whenever the power goes.
internal sealed class NotesKept
{
	internal sealed record Item
	{
		internal string Id = "", Path = "", Title = "", Coding = "utf8", DiskCoding = "utf8", Language = "";

		internal NotesEnding Ending;

		internal bool Dirty, On;

		internal int Caret, Anchor, Edition;   // Edition: which of its texts; 0: none, the tab is as its file

		internal double Top;

		internal NotesStamp Stamp;

		internal long Letters;

		internal byte[] Tail = Array.Empty<byte>();
	}

	private readonly string _folder;

	private readonly object _gate = new object();

	private long _written;

	internal NotesKept(string folder) => _folder = folder;

	internal string Folder => _folder;

	private string List => Path.Combine(_folder, "open.txt");

	private string TextAt(string id, int edition) => Path.Combine(_folder, id + "-" + edition.ToString(CultureInfo.InvariantCulture) + ".note");

	private static string Clean(string s) => s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

	// turn: counted up by the caller for each call; a later one that was faster is not written over by an earlier one. texts: what
	// is new since the last time, by id. Throws when it cannot be written (the caller then still has the text).
	internal bool Write(long turn, IReadOnlyList<Item> items, IReadOnlyDictionary<string, Func<TextReader>> texts)
	{
		lock (_gate)
		{
			if (turn <= _written)
			{
				return false;
			}
			Directory.CreateDirectory(_folder);
			foreach (Item i in items)
			{
				if (texts.TryGetValue(i.Id, out Func<TextReader>? text))
				{
					i.Letters = Put(TextAt(i.Id, i.Edition), text);
				}
			}
			StringBuilder b = new StringBuilder("notes\t1\n");
			foreach (Item i in items)
			{
				b.Append(string.Join('\t', i.Id, Clean(i.Path), Clean(i.Title), i.Coding, i.DiskCoding, ((int)i.Ending).ToString(CultureInfo.InvariantCulture), (i.Dirty ? "d" : "-") + (i.On ? "o" : "-"), N(i.Caret), N(i.Anchor), i.Top.ToString("0.##", CultureInfo.InvariantCulture), N(i.Stamp.Ticks), N(i.Stamp.Length), N(i.Edition), N(i.Letters), Clean(i.Language), Convert.ToHexString(i.Tail))).Append('\n');
			}
			b.Append("end\n");
			string part = List + ".part";
			using (FileStream f = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
			{
				f.Write(new UTF8Encoding(false).GetBytes(b.ToString()));
				f.Flush(flushToDisk: true);
			}
			File.Move(part, List, overwrite: true);
			_written = turn;
			HashSet<string> needed = items.Where(i => i.Edition > 0).Select(i => TextAt(i.Id, i.Edition)).ToHashSet(StringComparer.OrdinalIgnoreCase);
			foreach (string old in Directory.GetFiles(_folder, "*.note"))
			{
				if (!needed.Contains(old))
				{
					Gone(old);
				}
			}
			return true;
		}

		static string N(long n) => n.ToString(CultureInfo.InvariantCulture);
	}

	private static void Gone(string file)
	{
		try
		{
			File.Delete(file);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}

	// (the letters as they are in memory: also those no encoding of files would take)
	private static long Put(string to, Func<TextReader> text)
	{
		long n = 0L;
		string part = to + ".part";
		using (FileStream f = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
		{
			using TextReader r = text();
			char[] piece = new char[1 << 16];
			int got;
			while ((got = r.ReadBlock(piece, 0, piece.Length)) > 0)
			{
				f.Write(MemoryMarshal.AsBytes(piece.AsSpan(0, got)));
				n += got;
			}
			f.Flush(flushToDisk: true);
		}
		File.Move(part, to, overwrite: true);
		return n;
	}

	internal string? TextOf(Item i)
	{
		try
		{
			string at = TextAt(i.Id, i.Edition);
			lock (_gate)
			{
				return i.Edition > 0 && File.Exists(at) ? new string(MemoryMarshal.Cast<byte, char>(Patiently(() => File.ReadAllBytes(at)))) : null;
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Logger.Log("Notes: a kept text: " + ex.GetType().Name);
			return null;
		}
	}

	internal bool Has(Item i) => i.Edition > 0 && File.Exists(TextAt(i.Id, i.Edition));

	// (a scanner or a backup may hold a file for a moment)
	private static T Patiently<T>(Func<T> read)
	{
		for (int i = 0; ; i++)
		{
			try
			{
				return read();
			}
			catch (Exception ex) when (i < 8 && (ex is IOException || ex is UnauthorizedAccessException))
			{
				System.Threading.Thread.Sleep(60);
			}
		}
	}

	// What was open the last time. A text whose list is gone or damaged comes back as a note without a name.
	internal List<Item> Read()
	{
		List<Item> all = new List<Item>();
		lock (_gate)
		{
			if (!Directory.Exists(_folder))
			{
				return all;
			}
			try
			{
				string[] lines = File.Exists(List) ? Patiently(() => File.ReadAllLines(List)) : Array.Empty<string>();
				if (lines.Length >= 2 && lines[0] == "notes\t1")
				{
					foreach (string line in lines.Skip(1))
					{
						string[] p = line.Split('\t');
						if (p.Length == 16 && One(p) is { } i && (i.Edition == 0 || File.Exists(TextAt(i.Id, i.Edition))) && (i.Edition > 0 || i.Path.Length > 0))
						{
							all.Add(i);
						}
					}
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				Logger.Log("Notes: the list of open notes: " + ex.GetType().Name);
			}
			try
			{
				HashSet<string> known = all.Where(i => i.Edition > 0).Select(i => TextAt(i.Id, i.Edition)).ToHashSet(StringComparer.OrdinalIgnoreCase);
				HashSet<string> ids = all.Select(i => i.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
				foreach (FileInfo f in new DirectoryInfo(_folder).GetFiles("*.note").OrderBy(f => f.LastWriteTimeUtc))
				{
					string name = Path.GetFileNameWithoutExtension(f.Name);
					int dash = name.LastIndexOf('-');
					if (!known.Contains(f.FullName) && f.Length > 1 && dash > 0 && !ids.Contains(name.Substring(0, dash)) && int.TryParse(name.AsSpan(dash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int edition))
					{
						all.Add(new Item { Id = name.Substring(0, dash), Edition = edition, Dirty = true, Letters = f.Length / 2L, Title = "Found again" });
					}
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				Logger.Log("Notes: kept texts: " + ex.GetType().Name);
			}
		}
		return all;
	}

	private static Item? One(string[] p)
	{
		CultureInfo c = CultureInfo.InvariantCulture;
		try
		{
			return new Item
			{
				Id = p[0],
				Path = p[1],
				Title = p[2],
				Coding = p[3],
				DiskCoding = p[4],
				Ending = (NotesEnding)Math.Clamp(int.Parse(p[5], c), 0, 2),
				Dirty = p[6].StartsWith('d'),
				On = p[6].EndsWith('o'),
				Caret = int.Parse(p[7], c),
				Anchor = int.Parse(p[8], c),
				Top = double.Parse(p[9], c),
				Stamp = new NotesStamp(long.Parse(p[10], c), long.Parse(p[11], c)),
				Edition = int.Parse(p[12], c),
				Letters = long.Parse(p[13], c),
				Language = p[14],
				Tail = Convert.FromHexString(p[15])
			};
		}
		catch (Exception ex) when (ex is FormatException or OverflowException)
		{
			return null;
		}
	}
}
