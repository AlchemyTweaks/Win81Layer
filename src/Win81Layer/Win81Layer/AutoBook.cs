#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Win81Layer;

// One that was switched off or on here: everything that was there before, to the letter.
internal sealed class AutoKept
{
	internal string File = "";

	internal DateTime When;

	internal AutoItem Item = new AutoItem();

	internal List<RegStep> Steps = new List<RegStep>();   // with what was there and what is there since

	internal int At;              // Line: the place of the entry in its list

	internal AutoBinding? Binding;

	internal bool Out => Item.How is AutoHow.Away or AutoHow.Line or AutoHow.Wmi;   // Windows knows nothing of it any more: only this copy does
}

// Where the copies are. The tests keep them in memory.
internal interface IAutoDisk
{
	Dictionary<string, byte[]> All(string end);

	void Write(string name, byte[] data);

	void Delete(string name);
}

internal sealed class AutoDisk : IAutoDisk
{
	private readonly string _folder;

	internal AutoDisk(string? folder = null) => _folder = folder ?? (AppsKept.Qa ? throw new InvalidOperationException("a test has to say where its copies are") : Path.Combine(AppsKept.Folder, "auto"));

	public Dictionary<string, byte[]> All(string end) => Directory.Exists(_folder) ? Directory.GetFiles(_folder, "*" + end).ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes) : new Dictionary<string, byte[]>();

	public void Write(string name, byte[] data)
	{
		Directory.CreateDirectory(_folder);
		string file = Path.Combine(_folder, name);
		using (FileStream f = new FileStream(file + ".part", FileMode.Create, FileAccess.Write))
		{
			f.Write(data);
			f.Flush(true);
		}
		File.Move(file + ".part", file, overwrite: true);
	}

	public void Delete(string name) => File.Delete(Path.Combine(_folder, name));
}

// What was switched here. What is there is written down first and changed afterwards; a change that Windows refuses half way is taken
// back as a whole. Tasks and services have a book of their own already, which their windows use as well.
internal sealed class AutoBook
{
	private readonly IAutoHost _h;

	private readonly IAutoDisk _disk;

	internal AutoBook(IAutoHost host, IAutoDisk disk) => (_h, _disk) = (host, disk);

	internal readonly record struct Answer(string? Wrong, string? Conflict = null, string? Note = null);

	// Whether this is what Windows says to somebody who is no administrator.
	internal static bool NeedsRights(string? wrong) => wrong != null && (wrong.Contains(RegKeys.Why(RegKeys.Denied), StringComparison.Ordinal) || wrong == new Win32Exception(5).Message);

	// ---- the copies

	private const string End = ".off";

	internal int Broken { get; private set; }   // copies that could not be read: they are left where they are

	internal List<AutoKept> All()
	{
		List<AutoKept> all = new List<AutoKept>();
		Broken = 0;
		foreach ((string name, byte[] data) in _disk.All(End))
		{
			try { all.Add(Read(name, data)); }
			catch (Exception ex) when (ex is IOException or ArgumentException or OverflowException or FormatException)
			{
				Broken++;
				Logger.Log("What starts: " + name + ": " + ex.Message);
			}
		}
		return all.OrderBy(k => k.When).ToList();
	}

	private static byte[] Packed(AutoKept k)
	{
		byte[] all = RegPack.Bytes(delegate(BinaryWriter w)
		{
			AutoItem i = k.Item;
			w.Write(1);
			w.Write(k.When.Ticks);
			w.Write((byte)i.Where);
			w.Write((byte)i.How);
			foreach (string s in new[] { i.Id, i.Name, i.About, i.Command, i.File, i.Host, i.Starts, i.Whom, i.Place, i.Entry, i.Between, i.Ask ?? "" })
			{
				RegPack.Text(w, s);
			}
			w.Write(i.Vague);
			w.Write(i.When.Ticks);
			w.Write(k.At);
			w.Write(k.Steps.Count);
			foreach (RegStep s in k.Steps)
			{
				w.Write((byte)s.Act);
				RegPack.Text(w, s.Path);
				RegPack.Text(w, s.Name);
				if (s.Act == RegAct.Value)
				{
					RegPack.Put(w, s.Was);
					RegPack.Put(w, s.Is);
				}
				else
				{
					RegPack.Put(w, s.WasBranch!);
				}
			}
			w.Write(k.Binding != null);
			if (k.Binding is AutoBinding b)
			{
				foreach (string s in new[] { b.Space, b.Name, b.Kind, b.Query, b.Does, b.File, b.Filter, b.Consumer })
				{
					RegPack.Text(w, s);
				}
				w.Write(b.Values.Count);
				foreach ((string name, int type, string value) in b.Values)
				{
					RegPack.Text(w, name);
					w.Write(type);
					RegPack.Text(w, value);
				}
			}
		});
		return BitConverter.GetBytes(RegLog.Sum(all)).Concat(all).ToArray();
	}

	private static AutoKept Read(string file, byte[] data)
	{
		if (data.Length < 4 || RegLog.Sum(data.AsSpan(4)) != BitConverter.ToUInt32(data))
		{
			throw new IOException("the copy is damaged");
		}
		using BinaryReader r = new BinaryReader(new MemoryStream(data, 4, data.Length - 4), Encoding.Unicode);
		if (r.ReadInt32() != 1)
		{
			throw new IOException("a newer version of this program wrote it");
		}
		AutoKept k = new AutoKept { File = file, When = new DateTime(r.ReadInt64()) };
		AutoItem i = k.Item;
		(i.Where, i.How, i.On) = ((AutoWhere)r.ReadByte(), (AutoHow)r.ReadByte(), false);
		(i.Id, i.Name, i.About, i.Command) = (RegPack.Text(r), RegPack.Text(r), RegPack.Text(r), RegPack.Text(r));
		(i.File, i.Host, i.Starts, i.Whom) = (RegPack.Text(r), RegPack.Text(r), RegPack.Text(r), RegPack.Text(r));
		(i.Place, i.Entry, i.Between) = (RegPack.Text(r), RegPack.Text(r), RegPack.Text(r));
		i.Ask = RegPack.Text(r) is { Length: > 0 } ask ? ask : null;
		(i.Vague, i.When, k.At) = (r.ReadBoolean(), new DateTime(r.ReadInt64()), r.ReadInt32());
		for (int n = r.ReadInt32(); n > 0; n--)
		{
			RegStep s = new RegStep { Act = (RegAct)r.ReadByte(), Path = RegPack.Text(r), Name = RegPack.Text(r) };
			if (s.Act == RegAct.Value)
			{
				(s.Was, s.Is) = (RegPack.Value(r), RegPack.Value(r));
			}
			else
			{
				s.WasBranch = RegPack.Branch(r);
			}
			k.Steps.Add(s);
		}
		if (r.ReadBoolean())
		{
			AutoBinding b = k.Binding = new AutoBinding { Space = RegPack.Text(r), Name = RegPack.Text(r), Kind = RegPack.Text(r), Query = RegPack.Text(r), Does = RegPack.Text(r), File = RegPack.Text(r), Filter = RegPack.Text(r), Consumer = RegPack.Text(r) };
			for (int n = r.ReadInt32(); n > 0; n--)
			{
				b.Values.Add((RegPack.Text(r), r.ReadInt32(), RegPack.Text(r)));
			}
		}
		i.Erasable = k.Out;
		i.Kept = k;
		return k;
	}

	// ---- switching

	internal Answer Set(AutoItem i, bool on, bool anyway = false)
	{
		try
		{
			switch (i.How)
			{
				case AutoHow.Task:
					return new Answer(TskBook.Set(_h.Tasks, (TskTask)i.Tag!, on));
				case AutoHow.Service:
					ServiceTable.Service s = (ServiceTable.Service)i.Tag!;
					bool had = _h.Started().TryGetValue(s.Name, out ServiceTable.Starts was);
					return new Answer(_h.Start(s, !on ? ServiceTable.Starts.Off : had && was != ServiceTable.Starts.Off ? was : i.Where == AutoWhere.Drivers ? ServiceTable.Starts.ByHand : ServiceTable.Starts.Automatic));
				case AutoHow.None:
					return new Answer("there is no switch for it");
			}
			if (i.On == on)
			{
				return new Answer(null);
			}
			// (off and on again at once: the row does not know of the copy yet)
			AutoKept? k = i.Kept ?? (on ? All().FirstOrDefault(x => x.Item.Where == i.Where && x.Item.Id.Equals(i.Id, StringComparison.OrdinalIgnoreCase)) : null);
			return k != null ? PutBack(k, anyway) : Change(i, on);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return new Answer("what it was could not be written down, so nothing was changed: " + ex.Message.TrimEnd('.'));
		}
	}

	// The rows of one place: what Windows has, what only the copies here know of, and how both compare with the saved state.
	internal List<AutoItem> Merge(AutoWhere where, List<AutoItem> live, List<AutoKept> kept, State? last)
	{
		Dictionary<string, AutoItem> there = new Dictionary<string, AutoItem>(StringComparer.OrdinalIgnoreCase);
		live.ForEach(i => there.TryAdd(i.Id, i));
		List<AutoItem> all = new List<AutoItem>(live);
		foreach (AutoKept k in kept.Where(k => k.Item.Where == where))
		{
			if (!there.TryGetValue(k.Item.Id, out AutoItem? now))
			{
				if (k.Out)
				{
					all.Add(k.Item);
					there[k.Item.Id] = k.Item;
				}
				else if (!Stands(k.Steps[0], before: false))
				{
					Forget(k.File);   // (the program and its switch are both gone: there is nothing left to put back)
				}
			}
			else if (k.Out)
			{
				now.Returned = k.When;
			}
			else if (k.Steps.All(s => Stands(s, before: true)))
			{
				Forget(k.File);       // (somebody else has put it back)
			}
			else
			{
				now.Kept = k;
			}
		}
		if (last == null)
		{
			return all;
		}
		foreach (AutoItem i in all)
		{
			bool had = last.All.TryGetValue(i.Key, out (string Name, string Command) was);
			i.News = !had;
			i.Changed = had && was.Command != i.Command.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
			i.Was = i.Changed ? was.Command : "";
		}
		string top = where + "|";
		foreach ((string key, (string name, string command)) in last.All)
		{
			if (key.StartsWith(top, StringComparison.Ordinal) && !there.ContainsKey(key.Substring(top.Length)))
			{
				all.Add(new AutoItem { Where = where, Id = key.Substring(top.Length), Name = name, Command = command, Gone = true, On = false, Locked = "It was here on " + last.When.ToString("d MMMM", CultureInfo.InvariantCulture) + " and is not any more." });
			}
		}
		return all;
	}

	private Answer Change(AutoItem i, bool on)
	{
		AutoKept k = new AutoKept { When = DateTime.Now, Item = i };
		switch (i.How)
		{
			case AutoHow.Wmi:
				k.Binding = (AutoBinding)i.Tag!;
				break;
			case AutoHow.Line:
				RegVal? now = _h.Value(i.Place, i.Entry, out int e);
				if (now == null)
				{
					return new Answer(RegKeys.Why(e == 0 ? RegKeys.Gone : e));
				}
				RegVal? then = AutoLines.Without(now, i.Command, i.Between, out k.At);
				if (then == null)
				{
					return new Answer("it is not in the list any more");
				}
				if (now.Type != RegVal.Multi && AutoLines.Of(then, i.Between).Count == 0 && i.Left != "")
				{
					then = i.Left == null ? null : RegVal.Of(now.Name, i.Left, now.Type);
				}
				k.Steps.Add(new RegStep { Act = RegAct.Value, Path = i.Place, Name = now.Name, Was = now, Is = then });
				break;
			default:
				foreach (RegStep s in (on ? i.Again : i.Off.Concat(i.More.Where(_ => i.How == AutoHow.Away).Select(m => RegStep.Key(m, null)))) ?? Enumerable.Empty<RegStep>())
				{
					RegStep step = s.Act == RegAct.Value ? RegStep.Value(s.Path, s.Name, s.Is) : RegStep.Key(s.Path, null);
					if (s.Act == RegAct.Value)
					{
						step.Was = _h.Value(s.Path, s.Name, out int error);
						if (error is not (0 or RegKeys.Gone or 3))
						{
							return new Answer(RegKeys.Why(error));
						}
						if (RegVal.Same(step.Was, step.Is))
						{
							continue;
						}
					}
					else
					{
						step.WasBranch = _h.Branch(s.Path, out string? wrong);
						if (wrong != null)
						{
							return new Answer(wrong);
						}
					}
					k.Steps.Add(step);
				}
				if (k.Steps.Count == 0)
				{
					return new Answer(i.How == AutoHow.Away ? "it is not there any more" : null);
				}
				break;
		}
		// (it came back after it had been switched off: this copy takes the place of the older one)
		List<string> old = All().Where(o => o.Item.Where == i.Where && o.Item.Id.Equals(i.Id, StringComparison.OrdinalIgnoreCase)).Select(o => o.File).ToList();
		k.File = k.When.ToString("yyyy-MM-dd HH.mm.ss.fff", CultureInfo.InvariantCulture) + End;
		_disk.Write(k.File, Packed(k));
		string? bad = Do(k.Steps) ?? (k.Binding != null ? _h.Bind(k.Binding, false) : null);
		Logger.Log("What starts: " + i.Name + (on ? ": on: " : ": off: ") + (bad ?? "done"));
		if (bad != null)
		{
			Forget(k.File);
			return new Answer(bad);
		}
		old.ForEach(Forget);
		return new Answer(null);
	}

	private void Forget(string file)
	{
		try { _disk.Delete(file); }
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Logger.Log("What starts: " + file + ": " + ex.Message); }
	}

	// All of them or none.
	private string? Do(List<RegStep> steps)
	{
		for (int n = 0; n < steps.Count; n++)
		{
			int e = _h.Apply(steps[n]);
			if (e == 0)
			{
				continue;
			}
			for (int b = n; b >= 0; b--)
			{
				if (!Stands(steps[b], before: true))
				{
					int back = _h.Apply(steps[b].Back());
					if (back != 0)
					{
						Logger.Log("What starts: " + steps[b].Path + " could not be put back: " + RegKeys.Why(back));
					}
				}
			}
			return RegKeys.Why(e);
		}
		return null;
	}

	private bool Stands(RegStep s, bool before)
	{
		if (s.Act == RegAct.Value)
		{
			return RegVal.Same(_h.Value(s.Path, s.Name, out _), before ? s.Was : s.Is);
		}
		RegBranch? now = _h.Branch(s.Path, out _), wanted = before ? s.WasBranch : s.IsBranch;
		return now == null ? wanted == null : RegBranch.Same(now, wanted);
	}

	// Everything as it was, to the letter, unless somebody has put something else there since.
	private Answer PutBack(AutoKept k, bool anyway)
	{
		string? note = null;
		List<RegStep> back = new List<RegStep>();
		foreach (RegStep s in k.Steps)
		{
			if (Stands(s, before: true))
			{
				continue;   // (somebody has done it already)
			}
			RegStep b = s.Back();
			if (!Stands(s, before: false))
			{
				if (k.Item.How == AutoHow.Line && _h.Value(s.Path, s.Name, out _) is RegVal now)
				{
					// (the list has other entries now, and they stay: only this one comes back to its place)
					if (AutoLines.Of(now, k.Item.Between).Contains(k.Item.Command, StringComparer.OrdinalIgnoreCase))
					{
						continue;
					}
					b.Is = AutoLines.With(now, k.Item.Command, k.Item.Between, k.At);
					b.Was = now;
					note = "The list was changed since, so its entry was added to it again.";
				}
				else if (!anyway && k.Item.How != AutoHow.Flag)
				{
					return new Answer(null, "Something else stands in its place now. Put the old one there instead?");
				}
			}
			back.Add(b);
		}
		string? bad = Do(back) ?? (k.Binding != null ? _h.Bind(k.Binding, true) : null);
		Logger.Log("What starts: " + k.Item.Name + ": as it was: " + (bad ?? "done"));
		if (bad == null)
		{
			Forget(k.File);
		}
		return new Answer(bad, null, note);
	}

	// ---- for good

	// Null: gone. Only one that is off already, and only after a question.
	internal string? Erase(AutoItem i)
	{
		if (i.On || !i.Erasable)
		{
			return "only one that is off can be deleted";
		}
		string what = "Deleted from what starts by itself: " + i.Name;
		switch (i.How)
		{
			case AutoHow.Task:
				return TskBook.Delete(_h.Tasks, (TskTask)i.Tag!);
			case AutoHow.Flag when i.Entry.Length > 0 && !i.Place.StartsWith("HKEY_", StringComparison.Ordinal):
				if (_h.Recycle(Path.Combine(i.Place, i.Entry)) is string refused)
				{
					return refused;
				}
				break;
			case AutoHow.Flag:
				if (_h.Erase(what, new List<RegStep> { RegStep.Value(i.Place, i.Entry, null) }) is string wrong)
				{
					return wrong;
				}
				break;
		}
		if (i.Kept is AutoKept k)
		{
			try { _disk.Delete(k.File); }
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message.TrimEnd('.'); }
		}
		Logger.Log("What starts: " + what);
		return null;
	}

	// ---- the saved state

	private const string Saved = "saved.txt";

	internal sealed record State(DateTime When, Dictionary<string, (string Name, string Command)> All);

	internal State? Last()
	{
		if (!_disk.All(Saved).TryGetValue(Saved, out byte[]? data))
		{
			return null;
		}
		string[] lines = Encoding.UTF8.GetString(data).Split('\n');
		if (!DateTime.TryParse(lines[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime when))
		{
			return null;
		}
		Dictionary<string, (string, string)> all = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
		foreach (string line in lines.Skip(1))
		{
			if (line.Split('\t') is { Length: 3 } p)
			{
				all[p[0]] = (p[1], p[2]);
			}
		}
		return new State(when, all);
	}

	internal State Save(IEnumerable<AutoItem> items)
	{
		static string One(string s) => s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
		DateTime now = DateTime.Now;
		_disk.Write(Saved, Encoding.UTF8.GetBytes(now.ToString("s", CultureInfo.InvariantCulture) + "\n" + string.Join('\n', items.Where(i => !i.Gone).Select(i => One(i.Key) + "\t" + One(i.Name) + "\t" + One(i.Command)))));
		return Last() ?? throw new IOException("the saved state could not be read again");
	}
}
