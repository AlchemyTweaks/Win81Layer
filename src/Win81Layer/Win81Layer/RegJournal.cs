#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Win81Layer;

// A file to which whole records are added and nothing else is ever done. Each has a mark, its length and a check sum: one that was
// cut in the middle (the power went) is passed over, and what was added after it is still found.
internal sealed class RegLog
{
	private static ReadOnlySpan<byte> Mark => "RGJ1"u8;

	private readonly string _file;

	internal RegLog(string file) => _file = file;

	private long _end = -1L;   // how long the file was when it was last read or written here

	// Whether everything in it has been read. Not when reading failed, and not when a window of its own rights has written to it.
	internal bool Known => _end >= 0L && _end == (new FileInfo(_file) is { Exists: true } f ? f.Length : 0L);

	// A record as it stands in the file.
	internal static byte[] Packed(byte[] record)
	{
		byte[] all = new byte[record.Length + 12];
		Mark.CopyTo(all);
		BitConverter.TryWriteBytes(all.AsSpan(4), record.Length);
		BitConverter.TryWriteBytes(all.AsSpan(8), Sum(record));
		record.CopyTo(all, 12);
		return all;
	}

	internal void Add(byte[] record)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
		byte[] all = Packed(record);
		using FileStream f = new FileStream(_file, FileMode.Append, FileAccess.Write, FileShare.Read, 1);
		long was = f.Length;
		f.Write(all);
		f.Flush(true);
		_end = was == _end ? was + all.Length : -1L;
	}

	internal List<byte[]> All(out int broken)
	{
		if (!File.Exists(_file))
		{
			(_end, broken) = (0L, 0);
			return new List<byte[]>();
		}
		byte[] all;
		using (FileStream f = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
		{
			all = new byte[f.Length];
			f.ReadExactly(all);
		}
		_end = all.Length;
		return Records(all, out broken);
	}

	internal static List<byte[]> Records(byte[] all, out int broken)
	{
		List<byte[]> records = new List<byte[]>();
		broken = 0;
		for (int at = 0; at + 12 <= all.Length;)
		{
			if (all.AsSpan(at, 4).SequenceEqual(Mark) && BitConverter.ToInt32(all, at + 4) is int length && length >= 0 && length <= all.Length - at - 12
				&& Sum(all.AsSpan(at + 12, length)) == BitConverter.ToUInt32(all, at + 8))
			{
				records.Add(all.AsSpan(at + 12, length).ToArray());
				at += 12 + length;
				continue;
			}
			broken++;
			int next = all.AsSpan(at + 1).IndexOf(Mark);
			if (next < 0)
			{
				break;
			}
			at += 1 + next;
		}
		return records;
	}

	private static uint[]? _table;

	internal static uint Sum(ReadOnlySpan<byte> data)
	{
		if (_table == null)
		{
			uint[] t = new uint[256];
			for (uint i = 0u; i < 256u; i++)
			{
				uint c = i;
				for (int k = 0; k < 8; k++)
				{
					c = (c & 1u) != 0u ? 0xEDB88320u ^ (c >> 1) : c >> 1;
				}
				t[i] = c;
			}
			_table = t;
		}
		uint sum = 0xFFFFFFFFu;
		foreach (byte b in data)
		{
			sum = _table[(sum ^ b) & 0xFF] ^ (sum >> 8);
		}
		return ~sum;
	}
}

internal enum RegAct : byte { Value, Branch, Rename }

// One thing that changes: a value (from one state to another, null: not there), a key with all below it (the same), or the name of a key.
internal sealed class RegStep
{
	internal RegAct Act;

	internal string Path = "", Name = "";   // Rename: the new name

	internal RegVal? Was, Is;

	private RegBranch? _was, _is;

	internal string? WasFile, IsFile;   // a large branch lies in a file of its own and is read when it is needed

	internal (int Keys, int Values, long Bytes) WasSize;

	internal bool HadKey, HasKey;       // Branch: whether the key was there before and is there afterwards

	internal RegBranch? WasBranch
	{
		get => HadKey ? _was ??= Load(WasFile) : null;
		set => (_was, HadKey, WasSize) = (value, value != null, value?.Size() ?? default);
	}

	internal RegBranch? IsBranch
	{
		get => HasKey ? _is ??= Load(IsFile) : null;
		set => (_is, HasKey) = (value, value != null);
	}

	internal void Forget() => (_was, _is) = (WasFile != null ? null : _was, IsFile != null ? null : _is);

	private static RegBranch Load(string? file) => file == null ? throw new IOException("the branch is not there") : RegPack.Load(file);

	internal static RegStep Value(string path, string name, RegVal? to) => new RegStep { Act = RegAct.Value, Path = path, Name = name, Is = to };

	internal static RegStep Key(string path, RegBranch? to) => new RegStep { Act = RegAct.Branch, Path = path, IsBranch = to };

	internal static RegStep Renamed(string path, string to) => new RegStep { Act = RegAct.Rename, Path = path, Name = to };

	internal string NewPath => RegKeys.ParentOf(Path) + "\\" + Name;

	// The way back.
	internal RegStep Back()
	{
		RegStep b = new RegStep { Act = Act, Path = Act == RegAct.Rename ? NewPath : Path, Name = Act == RegAct.Rename ? RegKeys.NameOf(Path) : Name, Was = Is, Is = Was };
		if (Act == RegAct.Branch)
		{
			(b.WasBranch, b.IsBranch) = (IsBranch, WasBranch);
		}
		return b;
	}

	// Whether the registry is now as this step left it (or, before: as it found it).
	internal bool Stands(bool before)
	{
		switch (Act)
		{
		case RegAct.Value:
			return RegVal.Same(RegKeys.Value(Path, Name, out _), before ? Was : Is);
		case RegAct.Rename:
			return RegKeys.Exists(before ? Path : NewPath) && !RegKeys.Exists(before ? NewPath : Path) || Path.Equals(NewPath, StringComparison.OrdinalIgnoreCase);
		default:
			if (!(before ? HadKey : HasKey))
			{
				return !RegKeys.Exists(Path);
			}
			return RegBranch.Same(RegKeys.Branch(Path, new List<string>(), out _), before ? WasBranch : IsBranch);
		}
	}

	internal int Apply() => Act switch
	{
		RegAct.Value => Is == null ? RegKeys.Unset(Path, Name) : RegKeys.Set(Path, Is),
		RegAct.Rename => RegKeys.Rename(Path, Name),
		_ => !HasKey ? RegKeys.Delete(Path) : RegKeys.Become(Path, IsBranch!)
	};
}

// Branches and values as bytes, for the journal and for what is remembered.
internal static class RegPack
{
	internal static void Put(BinaryWriter w, RegVal? v)
	{
		w.Write(v != null);
		if (v != null)
		{
			Text(w, v.Name);
			w.Write(v.Type);
			w.Write(v.Data.Length);
			w.Write(v.Data);
		}
	}

	internal static RegVal? Value(BinaryReader r) => r.ReadBoolean() ? new RegVal(Text(r), r.ReadUInt32(), r.ReadBytes(r.ReadInt32())) : null;

	// (names may hold halves of pairs, which UTF-8 would not keep)
	internal static void Text(BinaryWriter w, string s)
	{
		w.Write(s.Length);
		w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(s.AsSpan()));
	}

	internal static string Text(BinaryReader r) => new string(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, char>(r.ReadBytes(r.ReadInt32() * 2)));

	internal static void Put(BinaryWriter w, RegBranch b)
	{
		Text(w, b.Name);
		w.Write(b.Guard?.Length ?? 0);
		w.Write(b.Guard ?? Array.Empty<byte>());
		w.Write(b.Values.Count);
		b.Values.ForEach(v => Put(w, v));
		w.Write(b.Subs.Count);
		b.Subs.ForEach(s => Put(w, s));
	}

	internal static RegBranch Branch(BinaryReader r)
	{
		RegBranch b = new RegBranch(Text(r));
		b.Guard = r.ReadInt32() is int guard && guard > 0 ? r.ReadBytes(guard) : null;
		for (int i = r.ReadInt32(); i > 0; i--)
		{
			b.Values.Add(Value(r)!);
		}
		for (int i = r.ReadInt32(); i > 0; i--)
		{
			b.Subs.Add(Branch(r));
		}
		return b;
	}

	internal static byte[] Bytes(Action<BinaryWriter> write)
	{
		using MemoryStream m = new MemoryStream();
		using BinaryWriter w = new BinaryWriter(m, Encoding.Unicode);
		write(w);
		w.Flush();
		return m.ToArray();
	}

	internal static void Save(string file, RegBranch b)
	{
		byte[] all = Bytes(w => Put(w, b));
		Directory.CreateDirectory(Path.GetDirectoryName(file)!);
		using (FileStream f = new FileStream(file + ".part", FileMode.Create, FileAccess.Write))
		{
			f.Write(BitConverter.GetBytes(RegLog.Sum(all)));
			f.Write(all);
			f.Flush(true);
		}
		File.Move(file + ".part", file, overwrite: true);
	}

	internal static RegBranch Load(string file)
	{
		byte[] all = File.ReadAllBytes(file);
		if (all.Length < 4 || RegLog.Sum(all.AsSpan(4)) != BitConverter.ToUInt32(all))
		{
			throw new IOException("the file " + Path.GetFileName(file) + " is damaged");
		}
		using BinaryReader r = new BinaryReader(new MemoryStream(all, 4, all.Length - 4), Encoding.Unicode);
		return Branch(r);
	}
}

// Everything that was changed here, with the state before. What is to be changed is written down first and done afterwards, so that
// nothing can happen of which the journal does not know; a change that Windows refuses half way is taken back as a whole.
internal sealed class RegJournal
{
	internal sealed class Change
	{
		internal long Id;

		internal DateTime When;

		internal string What = "";

		internal List<RegStep> Steps = new List<RegStep>();

		internal bool Done = true;      // false: undone

		internal bool PutBack;          // its state before was brought back by a later change

		internal Change? Brings;        // (that later change: the one it brought back)
	}

	private enum Kind : byte { Change = 1, Undone = 2, Redone = 3, Failed = 4, PutBack = 5 }

	private const int Large = 256 * 1024;

	private static readonly Dictionary<string, RegJournal> Made = new Dictionary<string, RegJournal>(StringComparer.OrdinalIgnoreCase);

	internal static string? QaFolder;

	internal static string Folder => QaFolder ?? (AppsKept.Qa ? throw new InvalidOperationException("a test has to say where its journal is") : Path.Combine(AppsKept.Folder, "registry"));

	// The one of the whole program: every window adds to the same.
	internal static RegJournal Now
	{
		get
		{
			lock (Made)
			{
				return Made.TryGetValue(Folder, out RegJournal? j) ? j : Made[Folder] = new RegJournal(Folder);
			}
		}
	}

	private readonly string _folder;

	private readonly RegLog _log;

	private readonly List<Change> _all = new List<Change>();

	private readonly List<Change> _undo = new List<Change>(), _redo = new List<Change>();

	private long _next = 1L;

	internal int Broken { get; private set; }

	internal event Action<Change>? Changed;   // from any thread

	internal RegJournal(string folder) => (_folder, _log) = (folder, new RegLog(Path.Combine(folder, "changes.log")));

	internal List<Change> All
	{
		get
		{
			lock (this)
			{
				Read();
				return _all.ToList();
			}
		}
	}

	internal (string? Undo, string? Redo) Next
	{
		get
		{
			lock (this)
			{
				Read();
				return (_undo.LastOrDefault()?.What, _redo.LastOrDefault()?.What);
			}
		}
	}

	private void Read()
	{
		if (_log.Known)
		{
			return;
		}
		List<byte[]> records = _log.All(out int broken);   // (when this fails nothing is taken for read, and nothing is changed)
		Broken = broken;
		_all.Clear();
		_undo.Clear();
		_redo.Clear();
		Dictionary<long, Change> known = new Dictionary<long, Change>();
		foreach (byte[] one in records)
		{
			try
			{
				using BinaryReader r = new BinaryReader(new MemoryStream(one), Encoding.Unicode);
				Kind kind = (Kind)r.ReadByte();
				long id = r.ReadInt64(), when = r.ReadInt64();
				_next = Math.Max(_next, id + 1L);
				if (kind == Kind.Change)
				{
					Change c = new Change { Id = id, When = new DateTime(when, DateTimeKind.Utc).ToLocalTime(), What = RegPack.Text(r) };
					for (int i = r.ReadInt32(); i > 0; i--)
					{
						c.Steps.Add(Step(r));
					}
					known[id] = c;
					_all.Add(c);
					_undo.Add(c);
					_redo.Clear();
				}
				else if (known.TryGetValue(id, out Change? c))
				{
					if (kind == Kind.PutBack && known.TryGetValue(r.ReadInt64(), out Change? by))
					{
						by.Brings = c;
					}
					Follow(kind, c);
				}
			}
			catch (Exception ex) when (ex is EndOfStreamException or ArgumentException or OverflowException or IOException)
			{
				Broken++;
			}
		}
	}

	private void Follow(Kind kind, Change c)
	{
		switch (kind)
		{
		case Kind.Undone:
			c.Done = false;
			if (c.Brings != null)
			{
				c.Brings.PutBack = false;
			}
			_undo.Remove(c);
			_redo.Add(c);
			break;
		case Kind.Redone:
			c.Done = true;
			if (c.Brings != null)
			{
				c.Brings.PutBack = true;
			}
			_redo.Remove(c);
			_undo.Add(c);
			break;
		case Kind.Failed:
			_all.Remove(c);
			_undo.Remove(c);
			break;
		case Kind.PutBack:
			c.PutBack = true;
			break;
		}
	}

	private RegStep Step(BinaryReader r)
	{
		RegStep s = new RegStep { Act = (RegAct)r.ReadByte(), Path = RegPack.Text(r), Name = RegPack.Text(r) };
		if (s.Act == RegAct.Value)
		{
			(s.Was, s.Is) = (RegPack.Value(r), RegPack.Value(r));
		}
		else if (s.Act == RegAct.Branch)
		{
			(int, int, long) size = (r.ReadInt32(), r.ReadInt32(), r.ReadInt64());
			for (int i = 0; i < 2; i++)
			{
				byte how = r.ReadByte();   // 0: no key, 1: here, 2: in a file
				RegBranch? b = how == 1 ? RegPack.Branch(r) : null;
				string? file = how == 2 ? Path.Combine(_folder, "branches", RegPack.Text(r)) : null;
				if (i == 0)
				{
					(s.WasBranch, s.WasFile, s.HadKey) = (b, file, how != 0);
				}
				else
				{
					(s.IsBranch, s.IsFile, s.HasKey) = (b, file, how != 0);
				}
			}
			s.WasSize = size;
		}
		return s;
	}

	private byte[] Pack(Change c) => RegPack.Bytes(w =>
	{
		w.Write((byte)Kind.Change);
		w.Write(c.Id);
		w.Write(c.When.ToUniversalTime().Ticks);
		RegPack.Text(w, c.What);
		w.Write(c.Steps.Count);
		for (int i = 0; i < c.Steps.Count; i++)
		{
			RegStep s = c.Steps[i];
			w.Write((byte)s.Act);
			RegPack.Text(w, s.Path);
			RegPack.Text(w, s.Name);
			if (s.Act == RegAct.Value)
			{
				RegPack.Put(w, s.Was);
				RegPack.Put(w, s.Is);
			}
			else if (s.Act == RegAct.Branch)
			{
				w.Write(s.WasSize.Keys);
				w.Write(s.WasSize.Values);
				w.Write(s.WasSize.Bytes);
				s.WasFile = Put(w, s.WasBranch, c.Id + "-" + i + "-before");
				s.IsFile = Put(w, s.IsBranch, c.Id + "-" + i + "-after");
			}
		}
	});

	private string? Put(BinaryWriter w, RegBranch? b, string name)
	{
		if (b == null)
		{
			w.Write((byte)0);
			return null;
		}
		if (b.Size().Bytes < Large)
		{
			w.Write((byte)1);
			RegPack.Put(w, b);
			return null;
		}
		name += " " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture) + ".branch";
		string file = Path.Combine(_folder, "branches", name);
		RegPack.Save(file, b);
		w.Write((byte)2);
		RegPack.Text(w, name);
		return file;
	}

	private void Note(Kind kind, Change c, Change? by = null)
	{
		_log.Add(RegPack.Bytes(w =>
		{
			w.Write((byte)kind);
			w.Write(c.Id);
			w.Write(DateTime.UtcNow.Ticks);
			if (kind == Kind.PutBack)
			{
				w.Write(by?.Id ?? 0L);
			}
		}));
		Follow(kind, c);
	}

	private const string Merged = "HKEY_CLASSES_ROOT";

	// HKEY_CLASSES_ROOT is a view of two places, what belongs to this user over what belongs to everybody, and Windows takes away in
	// the one and makes again in the other. So a change is always made, and written down, where the thing really is.
	private static IEnumerable<RegStep> Real(RegStep s)
	{
		if (!RegKeys.Below(s.Path, Merged) || s.Path.Length <= Merged.Length + 1)
		{
			return new[] { s };
		}
		string rest = s.Path.Substring(Merged.Length);
		const string Mine = "HKEY_CURRENT_USER\\Software\\Classes", Everybody = "HKEY_LOCAL_MACHINE\\SOFTWARE\\Classes";
		(bool mine, bool everybody) = (RegKeys.Exists(Mine + rest), RegKeys.Exists(Everybody + rest));
		List<string> there = new List<string>();
		if (mine)
		{
			there.Add(Mine + rest);
		}
		if (everybody)
		{
			there.Add(Everybody + rest);
		}
		switch (s.Act)
		{
		case RegAct.Value when s.Is == null:
			return there.Where(p => RegKeys.Value(p, s.Name, out int e) != null || e is not 0 and not RegKeys.Gone).Select(p => RegStep.Value(p, s.Name, null));
		case RegAct.Value:
			return new[] { RegStep.Value(there.Count > 0 ? there[0] : Everybody + rest, s.Name, s.Is) };
		case RegAct.Rename:
			return there.Select(p => RegStep.Renamed(p, s.Name));
		}
		if (!s.HasKey)
		{
			return there.Select(p => RegStep.Key(p, null));
		}
		if (there.Count > 0)
		{
			return there.Select((p, i) => RegStep.Key(p, i == 0 ? s.IsBranch : null)).ToList();
		}
		for (string p = RegKeys.ParentOf(rest); p.Length > 0; p = RegKeys.ParentOf(p))
		{
			if (RegKeys.Exists(Everybody + p))
			{
				break;
			}
			if (RegKeys.Exists(Mine + p))
			{
				return new[] { RegStep.Key(Mine + rest, s.IsBranch) };
			}
		}
		return new[] { RegStep.Key(Everybody + rest, s.IsBranch) };
	}

	// Does it, and returns what went wrong in words (then nothing has changed). Steps that change nothing are left out.
	internal string? Do(string what, IEnumerable<RegStep> steps)
	{
		Change c = new Change { What = what, When = DateTime.Now };
		lock (this)
		{
			try
			{
				Read();
				// (what an earlier step of the same change will have made of a value: one that is taken away and comes again under the same name)
				Dictionary<(string, string), RegVal?> then = new Dictionary<(string, string), RegVal?>();
				foreach (RegStep s in steps.SelectMany(Real).ToList())
				{
					if (s.Act == RegAct.Value)
					{
						(string, string) id = (s.Path.ToUpperInvariant(), s.Name.ToUpperInvariant());
						int e = 0;
						s.Was = then.TryGetValue(id, out RegVal? made) ? made : RegKeys.Value(s.Path, s.Name, out e);
						then[id] = s.Is;
						if (e is not 0 and not RegKeys.Gone)
						{
							return Short(s) + ": " + RegKeys.Why(e) + ".";
						}
						if (RegVal.Same(s.Was, s.Is))
						{
							continue;
						}
					}
					else if (s.Act == RegAct.Branch)
					{
						List<string> unread = new List<string>();
						s.WasBranch = RegKeys.Branch(s.Path, unread, out int e);
						if (e is not 0 and not RegKeys.Gone)
						{
							return Short(s) + ": " + RegKeys.Why(e) + ".";
						}
						if (unread.Count > 0)
						{
							return RegText.Many(unread.Count, "key", "keys") + " below " + Short(s) + " cannot be read with your rights, so they could not be put back: " + RegKeys.Short(unread[0]) + (unread.Count > 1 ? " and others" : "") + ".";
						}
						if (s.WasBranch != null && RegKeys.HoldsLink(s.WasBranch))
						{
							return "Below " + Short(s) + " is a link to another key. Links are not changed here.";
						}
						if (RegBranch.Same(s.WasBranch, s.IsBranch))
						{
							continue;
						}
					}
					else if (RegKeys.Exists(s.NewPath) && !s.NewPath.Equals(s.Path, StringComparison.OrdinalIgnoreCase))
					{
						return "There is a key \"" + s.Name + "\" already.";
					}
					c.Steps.Add(s);
				}
				if (c.Steps.Count == 0)
				{
					return null;
				}
				c.Id = Math.Max(_next, DateTime.UtcNow.Ticks);   // (never one that another window has given)
				_next = c.Id + 1L;
				_log.Add(Pack(c));
				(int at, int error) = Run(c.Steps);
				_all.Add(c);
				_undo.Add(c);
				if (error != 0)
				{
					Note(Kind.Failed, c);
					return Short(c.Steps[at]) + ": " + RegKeys.Why(error) + ".";
				}
				_redo.Clear();
				c.Steps.ForEach(s => s.Forget());
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException)
			{
				return "It could not be written down for undoing (" + ex.Message.TrimEnd('.') + "), so nothing was changed.";
			}
		}
		Changed?.Invoke(c);
		return null;
	}

	private static string Short(RegStep s) => s.Act == RegAct.Value ? "\"" + RegText.NameOf(s.Name) + "\"" : RegKeys.Short(s.Path);

	// All of them or none: after an error what was done is taken back.
	private static (int At, int Error) Run(List<RegStep> steps)
	{
		for (int i = 0; i < steps.Count; i++)
		{
			int e = steps[i].Apply();
			if (e != 0)
			{
				for (int k = i; k >= 0; k--)
				{
					if (k < i || steps[k].Act == RegAct.Branch)
					{
						steps[k].Back().Apply();
					}
				}
				return (i, e);
			}
		}
		return (0, 0);
	}

	internal sealed record Answer(string? Error, string? Conflict, Change? Done);

	// The last change that stands, back to what was before. Something else has changed the same since: Conflict, and nothing is done.
	internal Answer Undo(bool anyway = false) => Step(back: true, anyway);

	internal Answer Redo(bool anyway = false) => Step(back: false, anyway);

	private Answer Step(bool back, bool anyway)
	{
		Change? c;
		lock (this)
		{
			try
			{
				Read();
				c = (back ? _undo : _redo).LastOrDefault();
				if (c == null)
				{
					return new Answer(null, null, null);
				}
				bool stands = Stands(c, before: !back);
				if (!anyway && !stands)
				{
					return new Answer(null, c.What, c);
				}
				List<RegStep> steps = back ? Enumerable.Reverse(c.Steps).Select(s => s.Back()).ToList() : c.Steps;
				if (!stands)
				{
					// what is there now is not what we know: it becomes a change of its own, so that it is not lost
					Note(back ? Kind.Undone : Kind.Redone, c);
					string? wrong = Do((back ? "Undo: " : "Redo: ") + c.What, steps.Select(Fresh).ToList());
					if (wrong != null)
					{
						Note(back ? Kind.Redone : Kind.Undone, c);   // (nothing has changed: it stands as before, and is the next one again)
					}
					return new Answer(wrong, null, c);
				}
				(int at, int error) = Run(steps);
				if (error != 0)
				{
					return new Answer(Short(steps[at]) + ": " + RegKeys.Why(error) + ".", null, c);
				}
				Note(back ? Kind.Undone : Kind.Redone, c);
				c.Steps.ForEach(s => s.Forget());
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException)
			{
				return new Answer(ex.Message, null, null);
			}
		}
		Changed?.Invoke(c);
		return new Answer(null, null, c);
	}

	// Whether all of it is as the change left it (before: as it found it). Of several steps with one value the last one counts (the first).
	private static bool Stands(Change c, bool before)
	{
		HashSet<(string, string)> seen = new HashSet<(string, string)>();
		return (before ? c.Steps : Enumerable.Reverse(c.Steps)).All(s => s.Act == RegAct.Value && !seen.Add((s.Path.ToUpperInvariant(), s.Name.ToUpperInvariant())) || s.Stands(before));
	}

	private static RegStep Fresh(RegStep s) => s.Act switch { RegAct.Value => RegStep.Value(s.Path, s.Name, s.Is), RegAct.Branch => RegStep.Key(s.Path, s.IsBranch), _ => RegStep.Renamed(s.Path, s.Name) };

	// Brings back what one change found, however long ago. That is a change of its own and can be undone like any other.
	internal Answer PutBack(long id, bool anyway = false)
	{
		lock (this)
		{
			try
			{
				Read();
				if (_all.Find(x => x.Id == id) is not Change c)
				{
					return new Answer("This change is not in the list any more.", null, null);
				}
				if (!anyway && !Stands(c, before: false))
				{
					return new Answer(null, c.What, c);
				}
				int had = _all.Count;
				string? error = Do("Put back: " + c.What, Enumerable.Reverse(c.Steps).Select(s => Fresh(s.Back())).ToList());
				if (error == null)
				{
					Change? by = _all.Count > had ? _all[^1] : null;
					if (by != null)
					{
						by.Brings = c;
					}
					Note(Kind.PutBack, c, by);
				}
				return new Answer(error, null, c);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException)
			{
				return new Answer(ex.Message, null, null);
			}
		}
	}

	// What a .reg file asks for, as steps against the registry as it is now. Later lines win over earlier ones, as when regedit does it.
	internal static List<RegStep> Plan(IEnumerable<RegFile.Wish> wishes)
	{
		List<RegStep> steps = new List<RegStep>();
		Dictionary<string, RegStep> roots = new Dictionary<string, RegStep>(StringComparer.OrdinalIgnoreCase);
		Dictionary<(string, string), RegStep> values = new Dictionary<(string, string), RegStep>();
		Dictionary<string, bool> there = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
		bool Exists(string path) => there.TryGetValue(path, out bool is_) ? is_ : there[path] = RegKeys.Exists(path);
		RegStep? Root(string path)
		{
			for (string p = path; p.Length > 0; p = RegKeys.ParentOf(p))
			{
				if (roots.TryGetValue(p, out RegStep? s))
				{
					return s;
				}
			}
			return null;
		}
		// the branch in memory that stands for this key, made when it is missing
		static RegBranch Inside(RegStep root, string path)
		{
			RegBranch b = root.IsBranch ??= new RegBranch(RegKeys.NameOf(root.Path));
			if (path.Length > root.Path.Length)
			{
				foreach (string part in path.Substring(root.Path.Length + 1).Split('\\'))
				{
					RegBranch? next = b.Sub(part);
					if (next == null)
					{
						b.Subs.Add(next = new RegBranch(part));
					}
					b = next;
				}
			}
			return b;
		}
		foreach (RegFile.Wish w in wishes)
		{
			RegStep? root = Root(w.Path);
			if (w.Name == null && w.Away)
			{
				if (root != null && root.Path.Length < w.Path.Length)
				{
					if (root.HasKey)
					{
						Inside(root, RegKeys.ParentOf(w.Path)).Subs.RemoveAll(s => s.Name.Equals(RegKeys.NameOf(w.Path), StringComparison.OrdinalIgnoreCase));
					}
				}
				else if (root != null)
				{
					root.IsBranch = null;
				}
				else if (Exists(w.Path))
				{
					// (what was wished for below it goes with it)
					foreach (RegStep s in steps.Where(s => RegKeys.Below(s.Path, w.Path)).ToList())
					{
						steps.Remove(s);
						roots.Remove(s.Path);
						values.Remove((s.Path.ToUpperInvariant(), s.Name.ToUpperInvariant()));
					}
					steps.Add(roots[w.Path] = RegStep.Key(w.Path, null));
				}
				continue;
			}
			if (root == null && !Exists(w.Path))
			{
				if (w.Away)
				{
					continue;
				}
				string top = w.Path;
				while (RegKeys.ParentOf(top) is { Length: > 0 } up && !Exists(up))
				{
					top = up;
				}
				steps.Add(root = roots[top] = RegStep.Key(top, new RegBranch(RegKeys.NameOf(top))));
			}
			if (root != null)
			{
				if (w.Name == null)
				{
					Inside(root, w.Path);
				}
				else if (w.Value != null)
				{
					Inside(root, w.Path).Put(w.Value);
				}
				else if (root.HasKey)
				{
					Inside(root, w.Path).Values.RemoveAll(v => v.Name.Equals(w.Name, StringComparison.OrdinalIgnoreCase));
				}
			}
			else if (w.Name != null)
			{
				(string, string) id = (w.Path.ToUpperInvariant(), w.Name.ToUpperInvariant());
				if (values.TryGetValue(id, out RegStep? had))
				{
					had.Is = w.Value;
				}
				else
				{
					steps.Add(values[id] = RegStep.Value(w.Path, w.Name, w.Value));
				}
			}
		}
		return steps;
	}
}
