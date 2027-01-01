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

	internal bool Done;          // it is back in its place already, and only waited until that was sure to be on the disk

	internal bool Everyone => Binding != null || Steps.Exists(s => !RegKeys.Below(s.Path, AutoLook.Me));   // it is about more than HKEY_CURRENT_USER

	internal bool Mine => Steps.Exists(s => RegKeys.Below(s.Path, AutoLook.Me));

	internal bool Out => Item.How is AutoHow.Away or AutoHow.Line or AutoHow.Wmi;   // Windows knows nothing of it any more: only this copy does
}

// Where the copies are. The tests keep them in memory.
internal interface IAutoDisk
{
	Dictionary<string, byte[]> All(string end);

	void Write(string name, byte[] data);

	void Delete(string name);

	// What stands before the name of a new one: everyone, it is about the whole PC; mine, about HKEY_CURRENT_USER.
	string Where(bool everyone, bool mine) => "";

	AutoSpot Spot(string name) => AutoSpot.Own;
}

internal sealed class AutoDisk : IAutoDisk
{
	private readonly string _own;

	private readonly bool _shared;   // it also looks into the folder for all accounts, and writes there what belongs there

	private readonly string _me = ToolRun.For?.Value ?? AutoReal.Me;   // whose part of that one

	// Without a folder: the one of this page, and the one for all accounts. With one: only that, unless it is said.
	internal AutoDisk(string? folder = null, bool shared = false) => (_own, _shared) = (folder ?? (AppsKept.Qa ? throw new InvalidOperationException("a test has to say where its copies are") : Path.Combine(AppsKept.Folder, "auto")), shared || folder == null);

	private string At(string name) => Path.Combine(name.Contains('\\') ? AutoShared.Folder : _own, name);

	public Dictionary<string, byte[]> All(string end)
	{
		Dictionary<string, byte[]> all = new Dictionary<string, byte[]>();
		void Of(string before)
		{
			string folder = At(before);
			foreach (string f in Directory.Exists(folder) ? Directory.GetFiles(folder, "*" + end) : Array.Empty<string>())
			{
				all[before + Path.GetFileName(f)] = File.ReadAllBytes(f);
			}
		}
		Of("");
		if (_shared && AutoShared.Ready())
		{
			Of(AutoShared.Everyone);
			Of(_me + "\\");
		}
		return all;
	}

	public void Write(string name, byte[] data) => AutoShared.Write(At(name), data);

	public void Delete(string name) => File.Delete(At(name));

	public string Where(bool everyone, bool mine)
	{
		if (!_shared || ToolRun.For == null && !everyone)
		{
			return "";
		}
		if (AutoShared.Make())
		{
			return everyone && !mine ? AutoShared.Everyone : _me + "\\";
		}
		// (in the folder of an administrator, what is about "me" would later be taken for theirs)
		return ToolRun.For == null || !mine ? "" : throw new IOException("the folder for all accounts cannot be used");
	}

	public AutoSpot Spot(string name) =>
		name.Contains('\\') ? InteractiveProcessLauncher.Elevated ? AutoSpot.Own : AutoSpot.Closed :
		!_shared ? AutoSpot.Own : (ToolRun.For != null ? AutoSpot.Another : AutoSpot.Own) | (InteractiveProcessLauncher.Elevated && AutoShared.Asks ? AutoSpot.Open : AutoSpot.Own);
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
			try
			{
				AutoKept k = Read(name, data);
				if (!k.Mine || (_disk.Spot(name) & AutoSpot.Another) == 0)   // (there "me" is the administrator, whose desktop this is not)
				{
					all.Add(k);
				}
			}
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
			if (k.Done)
			{
				w.Write(true);   // (an older version does not read on to here, and is none the worse)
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
		k.Done = r.BaseStream.Position < r.BaseStream.Length && r.ReadBoolean();
		i.Erasable = k.Out;
		i.Kept = k;
		return k;
	}

	// ---- switching

	internal Answer Set(AutoItem i, bool on, bool anyway = false)
	{
		try
		{
			if (!on && Held(i) is string why)
			{
				return new Answer(why.TrimEnd('.'));
			}
			switch (i.How)
			{
				case AutoHow.Task:
					return new Answer(TskBook.Set(_h.Tasks, (TskTask)i.Tag!, on));
				case AutoHow.Service:
					ServiceTable.Service s = (ServiceTable.Service)i.Tag!;
					bool had = _h.Started().TryGetValue(s.Book, out ServiceTable.Starts was);
					return new Answer(_h.Start(s, !on ? ServiceTable.Starts.Off : had && was != ServiceTable.Starts.Off ? was : i.Where == AutoWhere.Drivers ? ServiceTable.Starts.ByHand : ServiceTable.Starts.Automatic));
				case AutoHow.None:
					return new Answer("there is no switch for it");
			}
			if (i.On == on)
			{
				return new Answer(null);
			}
			// (off and on again at once: the row does not know of the copy yet)
			AutoKept? k = i.Kept ?? (on || i.How == AutoHow.Flag ? CopyOf(i) : null);
			// (Windows and other programs turn the same switch. When what was there before the first change here is not what is wanted now,
			// putting it back would do nothing, or the opposite: then it is switched, and the copy goes on knowing how it was at first)
			return k == null ? Change(i, on, null) : i.How == AutoHow.Flag && WasOn(k) != on ? Change(i, on, k) : PutBack(k, anyway);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return new Answer("what it was could not be written down, so nothing was changed: " + ex.Message.TrimEnd('.'));
		}
	}

	// As it was before the first change here, whether that is on or off.
	internal Answer Back(AutoItem i, bool anyway = false)
	{
		try
		{
			return (i.Kept ?? CopyOf(i)) is AutoKept k ? PutBack(k, anyway) : new Answer("there is no copy of it any more");
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return new Answer("its copy could not be read, so nothing was changed: " + ex.Message.TrimEnd('.'));
		}
	}

	private AutoKept? CopyOf(AutoItem i) => All().LastOrDefault(k => k.Item.Where == i.Where && k.Item.Id.Equals(i.Id, StringComparison.OrdinalIgnoreCase));

	// Why it is not switched off. The page asks the same before; here nothing gets past it, whatever the page knew at that moment.
	private string? Held(AutoItem i) => i.Locked ?? (i.IfWindows != null && i.File.Length > 0 ? AutoWords.Held(i, AutoSign.Of(_h, i.File), _h.Says(i.File)) : null);

	// Whether it started by itself before it was changed here: each kind of switch says it in its own way.
	internal static bool WasOn(AutoKept k)
	{
		if (k.Out || k.Steps.Count == 0)
		{
			return true;
		}
		RegStep s = k.Steps[0];
		if (s.Path.Contains(@"\StartupApproved\", StringComparison.OrdinalIgnoreCase))
		{
			return StartupItems.IsOn(s.Was?.Data);
		}
		if (s.Path.EndsWith(@"\Shell Extensions\Blocked", StringComparison.OrdinalIgnoreCase))
		{
			return k.Steps.TrueForAll(x => x.Was == null);   // (a line there keeps it out)
		}
		return s.Was != null && RegText.Number(s.Was) is ulong n && (s.Name.Equals("State", StringComparison.OrdinalIgnoreCase) ? n is 2UL or 4UL : (n & 1UL) != 0UL || n == 16UL);
	}

	// The rows of one place: what Windows has, what only the copies here know of, and how both compare with the saved state.
	// whole: everything there could be read. Otherwise what is missing can simply not be seen just now, and nothing is said of it.
	internal List<AutoItem> Merge(AutoWhere where, List<AutoItem> live, List<AutoKept> kept, State? last, bool whole = true)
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
				else if (whole && !Stands(k.Steps[0], before: false))
				{
					Forget(k.File);   // (the program and its switch are both gone: there is nothing left to put back)
				}
			}
			else if (k.Out)
			{
				if (!k.Done)
				{
					now.Returned = k.When;
				}
				else if (Sure(k) == 0)
				{
					Forget(k.File);   // (it was put back here, and now that is on the disk as well)
				}
			}
			else if (k.Steps.All(s => Stands(s, before: true)))
			{
				Forget(k.File);       // (somebody else has put it back)
			}
			else
			{
				(now.Kept, now.WasOn) = (k, WasOn(k));
			}
		}
		// (without an administrator's rights Windows leaves out tasks and says nothing, and keeps WMI shut: two readings with different
		// rights say nothing about what has come or gone)
		if (last == null || !Compares(where, last))
		{
			return all;
		}
		// (what each user has a copy of had another ending at every sign-in, and older states still name it with that)
		List<string> copies = where == AutoWhere.Services ? last.All.Keys.Where(k => k.StartsWith("Services|", StringComparison.Ordinal) && k.Contains('_')).ToList() : new List<string>();
		bool known = !last.Unread.Contains(where);
		foreach (AutoItem i in all)
		{
			bool had = last.All.TryGetValue(i.Key, out (string Name, string Command) was) || i.Tag is ServiceTable.Service { Template.Length: > 0 } && copies.Find(k => k.StartsWith(i.Key + "_", StringComparison.OrdinalIgnoreCase)) is string as_ && last.All.TryGetValue(as_, out was);
			i.News = !had && known;
			i.Changed = had && was.Command != i.Command.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
			i.Was = i.Changed ? was.Command : "";
		}
		string top = where + "|";
		foreach ((string key, (string name, string command)) in last.All)
		{
			if (whole && key.StartsWith(top, StringComparison.Ordinal) && !there.ContainsKey(key.Substring(top.Length)) && !(copies.Contains(key) && there.TryGetValue(key.Substring(top.Length, key.LastIndexOf('_') - top.Length), out AutoItem? of) && of.Tag is ServiceTable.Service { Template.Length: > 0 }))
			{
				all.Add(new AutoItem { Where = where, Id = key.Substring(top.Length), Name = name, Command = command, Gone = true, On = false, Locked = "It was here on " + last.When.ToString("d MMMM", CultureInfo.InvariantCulture) + " and is not any more." });
			}
		}
		return all;
	}

	// (older versions did not write down with which rights a state was read: then nobody knows, and the next one that is saved says it)
	internal bool Compares(AutoWhere where, State last) => where is not (AutoWhere.Tasks or AutoWhere.Wmi) || last.Admin == _h.Admin;

	// first: the copy of an older change, which knows better than the present what was there before all of them.
	private Answer Change(AutoItem i, bool on, AutoKept? first)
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
		List<RegStep> steps = k.Steps;   // (these go back to what is there now when Windows refuses)
		if (first != null)
		{
			k.Steps = steps.Select(s => first.Steps.Find(f => Same(f, s)) is RegStep f ? new RegStep { Act = s.Act, Path = s.Path, Name = s.Name, Was = f.Was, Is = s.Is, WasBranch = f.WasBranch } : s).Concat(first.Steps.Where(f => !steps.Exists(s => Same(f, s)))).ToList();
		}
		// (it came back after it had been switched off: this copy takes the place of the older one)
		List<AutoKept> have = All();
		List<string> old = have.Where(o => o.Item.Where == i.Where && o.Item.Id.Equals(i.Id, StringComparison.OrdinalIgnoreCase)).Select(o => o.File).ToList();
		string place = _disk.Where(k.Everyone, k.Mine);
		string Name() => place + k.When.ToString("yyyy-MM-dd HH.mm.ss.fff", CultureInfo.InvariantCulture) + End;
		while (have.Exists(o => o.File == Name()))
		{
			k.When = k.When.AddMilliseconds(1.0);   // (two changes in the same moment: the second copy does not take the place of the first)
		}
		k.File = Name();
		_disk.Write(k.File, Packed(k));
		string? bad = Do(steps) ?? (k.Binding != null ? _h.Bind(k.Binding, false) : null);
		Logger.Log("What starts: " + i.Name + (on ? ": on: " : ": off: ") + (bad ?? "done"));
		if (bad != null)
		{
			Forget(k.File);
			return new Answer(bad);
		}
		old.ForEach(Forget);
		return new Answer(null);
	}

	private static bool Same(RegStep a, RegStep b) => a.Act == b.Act && a.Path.Equals(b.Path, StringComparison.OrdinalIgnoreCase) && a.Name.Equals(b.Name, StringComparison.OrdinalIgnoreCase);

	private void Forget(string file)
	{
		if ((_disk.Spot(file) & AutoSpot.Closed) != 0)
		{
			return;   // (an administrator's window takes it away)
		}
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

	// Windows writes the registry to the disk when it has time. Until then the copy here is the only thing that a power cut does not take.
	private int Sure(AutoKept k)
	{
		foreach (string key in k.Steps.Select(s => s.Path).Distinct(StringComparer.OrdinalIgnoreCase))
		{
			if (_h.Flush(key) is int e && e != 0)
			{
				Logger.Log("What starts: " + key + " could not be written to the disk yet: " + RegKeys.Why(e));
				return e;
			}
		}
		return 0;
	}

	// Everything as it was, to the letter, unless somebody has put something else there since.
	private Answer PutBack(AutoKept k, bool anyway)
	{
		AutoSpot spot = _disk.Spot(k.File);
		if (k.Out && (spot & AutoSpot.Closed) != 0)
		{
			return new Answer(RegKeys.Why(RegKeys.Denied));   // (its copy would stay, and say for ever that it came back by itself)
		}
		string? note = null, sure = !anyway && k.Everyone && (spot & AutoSpot.Open) != 0 ? AutoWords.Would(k) : null;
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
					return new Answer(null, "Something else stands in its place now. " + (sure ?? "Put the old one there instead?"));
				}
			}
			back.Add(b);
		}
		if (sure != null)
		{
			return new Answer(null, sure);
		}
		string? bad = Do(back) ?? (k.Binding != null ? _h.Bind(k.Binding, true) : null);
		Logger.Log("What starts: " + k.Item.Name + ": as it was: " + (bad ?? "done"));
		if (bad == null)
		{
			if (!k.Out || k.Binding != null || Sure(k) == 0)
			{
				Forget(k.File);
			}
			else
			{
				k.Done = true;   // (the next reading looks whether the copy can go)
				_disk.Write(k.File, Packed(k));
			}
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
			if (k.Out && (_disk.Spot(k.File) & AutoSpot.Closed) != 0)
			{
				return RegKeys.Why(RegKeys.Denied);
			}
			try { _disk.Delete(k.File); }
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message.TrimEnd('.'); }
		}
		Logger.Log("What starts: " + what);
		return null;
	}

	// ---- the saved state

	private const string Saved = "saved.txt";

	// Admin: whether it was read with an administrator's rights; null: an older version has not written that down.
	internal sealed record State(DateTime When, Dictionary<string, (string Name, string Command)> All, bool? Admin, HashSet<AutoWhere> Unread);

	internal State? Last()
	{
		State? last = null;
		foreach ((string name, byte[] data) in _disk.All(Saved))
		{
			if (Path.GetFileName(name) == Saved && (_disk.Spot(name) & AutoSpot.Another) == 0 && Parse(data) is State s && (last == null || s.When > last.When))
			{
				last = s;
			}
		}
		return last;
	}

	private static State? Parse(byte[] data)
	{
		string[] lines = Encoding.UTF8.GetString(data).Split('\n');
		if (!DateTime.TryParse(lines[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime when))
		{
			return null;
		}
		Dictionary<string, (string, string)> all = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
		bool? admin = null;
		HashSet<AutoWhere> unread = new HashSet<AutoWhere>();
		foreach (string line in lines.Skip(1))
		{
			if (line.Split('\t') is { Length: 3 } p)
			{
				all[p[0]] = (p[1], p[2]);
			}
			else if (line.Split('\t') is { Length: 2 } fact)   // (an older version passes over these)
			{
				admin = fact[0] == "admin" ? fact[1] == "1" : admin;
				if (fact[0] == "unread" && Enum.TryParse(fact[1], out AutoWhere where))
				{
					unread.Add(where);
				}
			}
		}
		return new State(when, all, admin, unread);
	}

	// unread: the places of which something could not be read just now.
	internal State Save(IEnumerable<AutoItem> items, IEnumerable<AutoWhere>? unread = null)
	{
		static string One(string s) => s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
		DateTime now = DateTime.Now;
		IEnumerable<string> facts = (unread ?? Enumerable.Empty<AutoWhere>()).Select(w => "unread\t" + w).Prepend("admin\t" + (_h.Admin ? "1" : "0"));
		_disk.Write(_disk.Where(false, true) + Saved, Encoding.UTF8.GetBytes(now.ToString("s", CultureInfo.InvariantCulture) + "\n" + string.Join('\n', facts.Concat(items.Where(i => !i.Gone).Select(i => One(i.Key) + "\t" + One(i.Name) + "\t" + One(i.Command))))));
		return Last() ?? throw new IOException("the saved state could not be read again");
	}
}
