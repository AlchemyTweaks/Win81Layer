#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Win81Layer;

// Where policies are kept: in the local group policy object, in the registry itself on editions that have none, or in memory for tests.
internal interface IPolicyStore
{
	string Place { get; }   // for the user: "the local group policy"

	string? Note { get; }   // what one has to know before changing something, or null

	PolView View(bool machine);

	// The same wishes in the way this place can hold them.
	List<PolPatch> Fitting(List<PolPatch> wishes);

	// Writes all of it, or tells in words why not. Extensions: the parts of Windows that have to hear of it besides the registry.
	string? Write(IReadOnlyList<PolPatch> patches, IReadOnlyCollection<Guid> extensions);
}

// For tests: two tables in memory.
internal sealed class PolMemory : IPolicyStore
{
	internal readonly PolTable Machine = new PolTable(), User = new PolTable();

	private readonly bool _plain;

	// Plain: without marks, like the registry of an edition that has no local group policy.
	internal PolMemory(bool plain = false) => _plain = Machine.Plain = User.Plain = plain;

	internal int Writes;

	internal string? Refuse;   // what the next write answers

	public string Place => "the local group policy";

	public string? Note => null;

	public PolView View(bool machine) => machine ? Machine : User;

	public List<PolPatch> Fitting(List<PolPatch> wishes) => _plain ? PolDirect.Plainly(wishes, View) : wishes;

	public string? Write(IReadOnlyList<PolPatch> patches, IReadOnlyCollection<Guid> extensions)
	{
		if (Refuse != null)
		{
			return Refuse;
		}
		Writes++;
		foreach (PolPatch p in patches)
		{
			(p.Machine ? Machine : User).Put(p.Key, p.Name, p.Is);
		}
		return null;
	}
}

internal static class PolStores
{
	private static readonly Guid Class = new Guid("EA502722-A23D-11d1-A7D3-0000F87571E3");

	// The group policy object is there where its class is: on Pro, Enterprise and Education, not on Home.
	internal static IPolicyStore Make() => RegKeys.Exists(@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\CLSID\{" + Class + @"}\InprocServer32") ? new PolLocal() : new PolDirect();
}

// The local group policy object, as gpedit.msc uses it. It is read from its two files; it is changed only through its own interface.
internal sealed class PolLocal : IPolicyStore
{
	public string Place => "the local group policy";

	public string? Note => null;

	private static string Files => Path.Combine(Environment.SystemDirectory, "GroupPolicy");

	internal static string FileOf(bool machine) => Path.Combine(Files, machine ? "Machine" : "User", "Registry.pol");

	public PolView View(bool machine)
	{
		try
		{
			string f = FileOf(machine);
			return File.Exists(f) ? Parse(ReadShared(f)) : new PolTable();
		}
		catch (DirectoryNotFoundException)
		{
			return new PolTable();
		}
	}

	private static byte[] ReadShared(string file)
	{
		using FileStream f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
		byte[] all = new byte[f.Length];
		f.ReadExactly(all);
		return all;
	}

	// PReg, version 1, then [key;value;type;size;data] in UTF-16.
	internal static PolTable Parse(byte[] d)
	{
		PolTable t = new PolTable();
		if (d.Length == 0)
		{
			return t;
		}
		if (d.Length < 8 || BitConverter.ToUInt32(d, 0) != 0x67655250u || BitConverter.ToUInt32(d, 4) != 1u)
		{
			throw new InvalidDataException("The file of the local policy is not in the form that is known here.");
		}
		int at = 8;
		char Next()
		{
			if (at + 2 > d.Length)
			{
				throw new InvalidDataException("The file of the local policy ends too early.");
			}
			at += 2;
			return (char)(d[at - 2] | d[at - 1] << 8);
		}
		void Is(char c)
		{
			if (Next() != c)
			{
				throw new InvalidDataException("The file of the local policy is damaged.");
			}
		}
		string Word()
		{
			StringBuilder b = new StringBuilder();
			for (char c = Next(); c != '\0'; c = Next())
			{
				b.Append(c);
			}
			return b.ToString();
		}
		uint Whole() => (uint)(Next() | Next() << 16);
		while (at < d.Length)
		{
			Is('[');
			string key = Word();
			Is(';');
			string name = Word();
			Is(';');
			uint type = Whole();
			Is(';');
			uint size = Whole();
			Is(';');
			if (size > d.Length - at)
			{
				throw new InvalidDataException("The file of the local policy ends too early.");
			}
			byte[] data = d.AsSpan(at, (int)size).ToArray();
			at += (int)size;
			Is(']');
			// (a key by itself, without a value, says nothing)
			if (name.Length > 0 || type != 0u || size > 0u)
			{
				t.Put(key, name, new RegVal(name, type, data));
			}
		}
		return t;
	}

	public List<PolPatch> Fitting(List<PolPatch> wishes) => wishes;

	// ----- the object itself

	internal const int LoadRegistry = 1, ReadOnly = 2;

	internal const string Refused = "Windows lets only administrators change policies.";

	private static readonly Guid RegistryExtension = new Guid("35378EAC-683F-11D2-A89A-00C04FBBCFA2"), SnapMachine = new Guid("D02B1F72-3407-48AE-BA88-E8213C6761F1"), SnapUser = new Guid("D02B1F73-3407-48AE-BA88-E8213C6761F1");

	public string? Write(IReadOnlyList<PolPatch> patches, IReadOnlyCollection<Guid> extensions)
	{
		if (AppsKept.Qa && !VmDiagnostics.Running)
		{
			throw new InvalidOperationException("A test never writes a policy.");
		}
		string? answer = null;
		// (the object wants a thread of its own kind, and its registry hive goes with it)
		Thread th = new Thread(() =>
		{
			for (int i = 0; ; i++)
			{
				try
				{
					answer = Written(patches, extensions);
				}
				catch (Exception ex)
				{
					Logger.Log("Pol: write: " + ex);
					answer = ex is COMException or UnauthorizedAccessException ? Words(ex.HResult) : ex.Message;
				}
				if (answer != Busy || i == 12)
				{
					return;
				}
				Thread.Sleep(250);   // (Windows itself still reads what was written a moment ago)
			}
		}) { IsBackground = true, Name = "Policies" };
		th.SetApartmentState(ApartmentState.STA);
		th.Start();
		th.Join();
		return answer;
	}

	private const string Busy = "Another program is using the local policy just now. Try again in a moment.";

	private static string Words(int hr) => unchecked((uint)hr) switch
	{
		0x80070005u => Refused,
		0x80070020u or 0x80070021u => Busy,
		0x80040154u => "This edition of Windows has no local group policy.",
		_ => "Windows answered: " + (Marshal.GetExceptionForHR(hr)?.Message ?? "error 0x" + hr.ToString("x8"))
	};

	private static string? Written(IReadOnlyList<PolPatch> patches, IReadOnlyCollection<Guid> extensions)
	{
		IGroupPolicyObject gpo = (IGroupPolicyObject)new GroupPolicyObject();
		try
		{
			int hr = gpo.OpenLocalMachineGPO(LoadRegistry);
			if (hr < 0)
			{
				return Words(hr);
			}
			foreach (bool machine in new[] { true, false })
			{
				// Windows reads the file from its beginning, and "everything in this key goes" takes what stands before it: so first what
				// is taken away, then these marks, then the values.
				List<PolPatch> mine = patches.Where(p => p.Machine == machine).OrderBy(Turn_).ToList();
				if (mine.Count == 0)
				{
					continue;
				}
				hr = gpo.GetRegistryKey(machine ? 2 : 1, out nint root);
				if (hr < 0)
				{
					return Words(hr);
				}
				int e = 0;
				try
				{
					foreach (PolPatch p in mine)
					{
						if ((e = Put(root, p)) != 0)
						{
							break;
						}
					}
				}
				finally
				{
					RegCloseKey(root);
				}
				if (e != 0)
				{
					return RegKeys.Why(e) + ". Nothing was saved.";   // (without Save the file stays as it was)
				}
			}
			foreach (bool machine in new[] { true, false })
			{
				if (!patches.Any(p => p.Machine == machine))
				{
					continue;
				}
				foreach (Guid part in extensions.Where(x => x != RegistryExtension).Prepend(RegistryExtension))
				{
					hr = gpo.Save(machine, true, part, machine ? SnapMachine : SnapUser);
					if (hr < 0)
					{
						return Words(hr);
					}
				}
				// Windows takes it into the registry at once and not only at the next refresh.
				RefreshPolicyEx(machine, 0);
			}
			return null;
		}
		finally
		{
			Marshal.FinalReleaseComObject(gpo);
		}
	}

	internal static int Turn_(PolPatch p) => p.Is == null ? 0 : p.Name.Equals(PolRules.AllGone, StringComparison.OrdinalIgnoreCase) ? 1 : 2;

	internal static int Put(nint root, PolPatch p)
	{
		if (p.Is != null)
		{
			int made = RegCreateKeyExW(root, p.Key, 0, 0, 0, 0x2001F, 0, out nint key, out _);
			if (made != 0)
			{
				return made;
			}
			if (Turn_(p) == 1)
			{
				made = Behind(key, p.Is with { Name = p.Name });
				RegCloseKey(key);
				return made;
			}
			int e = Put(key, p.Is with { Name = p.Name });
			RegCloseKey(key);
			return e;
		}
		int open = RegOpenKeyExW(root, p.Key, 0, 0x2001F, out nint had);
		if (open != 0)
		{
			return open == RegKeys.Gone ? 0 : open;
		}
		int gone = RegDeleteValueW(had, p.Name);
		RegCloseKey(had);
		if (gone is not 0 and not RegKeys.Gone)
		{
			return gone;
		}
		// a key that holds nothing any more goes too, or it would stay in the file for ever
		for (string k = p.Key; k.Length > 0; k = k.LastIndexOf('\\') is int c && c > 0 ? k.Substring(0, c) : "")
		{
			if (RegOpenKeyExW(root, k, 0, 1, out nint look) != 0)
			{
				break;
			}
			int e = RegQueryInfoKeyW(look, 0, 0, 0, out int subs, 0, 0, out int values, 0, 0, 0, 0);
			RegCloseKey(look);
			if (e != 0 || subs > 0 || values > 0 || RegDeleteKeyExW(root, k, 0, 0) != 0)
			{
				break;
			}
		}
		return 0;
	}

	// The mark that empties a key, in front of what somebody else has put there.
	private static int Behind(nint key, RegVal mark)
	{
		List<RegVal> has = new List<RegVal>();
		int e = RegKeys.Values(key, has, default);
		if (e != 0 || has.Exists(v => v.Name.Equals(mark.Name, StringComparison.OrdinalIgnoreCase)))
		{
			return e != 0 ? e : Put(key, mark);
		}
		foreach (RegVal v in has)
		{
			if (e == 0)
			{
				e = RegDeleteValueW(key, v.Name);
			}
		}
		foreach (RegVal v in has.Prepend(mark))
		{
			if (e == 0)
			{
				e = Put(key, v);
			}
		}
		return e;
	}

	private static int Put(nint key, RegVal v)
	{
		byte[] data = new byte[v.Data.Length + 4];   // (as in RegKeys.Set: something that is no end stands behind it)
		v.Data.CopyTo(data, 0);
		data.AsSpan(v.Data.Length).Fill(0xFF);
		return RegSetValueExW(key, v.Name, 0, v.Type, data, v.Data.Length);
	}

	// For the test: opens the object without the right to change it and asks where it lies. Nothing is loaded and nothing written.
	internal static (int Error, string Machine, string User, string Name) Look()
	{
		(int, string, string, string) answer = (-1, "", "", "");
		Thread th = new Thread(() =>
		{
			IGroupPolicyObject? gpo = null;
			try
			{
				gpo = (IGroupPolicyObject)new GroupPolicyObject();
				int hr = gpo.OpenLocalMachineGPO(ReadOnly);
				if (hr < 0)
				{
					answer = (hr, "", "", "");
					return;
				}
				StringBuilder m = new StringBuilder(400), u = new StringBuilder(400), n = new StringBuilder(400);
				hr = Math.Min(gpo.GetFileSysPath(2, m, m.Capacity), Math.Min(gpo.GetFileSysPath(1, u, u.Capacity), gpo.GetName(n, n.Capacity)));
				answer = (hr, m.ToString(), u.ToString(), n.ToString());
			}
			catch (Exception ex)
			{
				answer = (ex.HResult, ex.Message, "", "");
			}
			finally
			{
				if (gpo != null)
				{
					Marshal.FinalReleaseComObject(gpo);
				}
			}
		}) { IsBackground = true };
		th.SetApartmentState(ApartmentState.STA);
		th.Start();
		th.Join(20000);
		return answer;
	}

	[ComImport, Guid("EA502722-A23D-11d1-A7D3-0000F87571E3")]
	private class GroupPolicyObject
	{
	}

	[ComImport, Guid("EA502723-A23D-11d1-A7D3-0000F87571E3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IGroupPolicyObject
	{
		[PreserveSig] int New([MarshalAs(UnmanagedType.LPWStr)] string domain, [MarshalAs(UnmanagedType.LPWStr)] string name, int flags);

		[PreserveSig] int OpenDSGPO([MarshalAs(UnmanagedType.LPWStr)] string path, int flags);

		[PreserveSig] int OpenLocalMachineGPO(int flags);

		[PreserveSig] int OpenRemoteMachineGPO([MarshalAs(UnmanagedType.LPWStr)] string computer, int flags);

		[PreserveSig] int Save([MarshalAs(UnmanagedType.Bool)] bool machine, [MarshalAs(UnmanagedType.Bool)] bool add, in Guid extension, in Guid app);

		[PreserveSig] int Delete();

		[PreserveSig] int GetName([MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int most);

		[PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int most);

		[PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name);

		[PreserveSig] int GetPath([MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int most);

		[PreserveSig] int GetDSPath(int section, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int most);

		[PreserveSig] int GetFileSysPath(int section, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int most);

		[PreserveSig] int GetRegistryKey(int section, out nint key);

		[PreserveSig] int GetOptions(out int options);

		[PreserveSig] int SetOptions(int options, int mask);

		[PreserveSig] int GetType(out int type);

		[PreserveSig] int GetMachineName([MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int most);

		[PreserveSig] int GetPropertySheetPages(out nint pages, out int count);
	}

	[DllImport("userenv.dll", ExactSpelling = true, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool RefreshPolicyEx([MarshalAs(UnmanagedType.Bool)] bool machine, int options);

	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern int RegCloseKey(nint key);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int RegCreateKeyExW(nint key, string sub, int zero, nint kind, int options, int rights, nint security, out nint made, out int how);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int RegOpenKeyExW(nint key, string sub, int options, int rights, out nint opened);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int RegSetValueExW(nint key, string name, int zero, uint type, byte[] data, int size);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int RegDeleteValueW(nint key, string name);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int RegDeleteKeyExW(nint key, string sub, int rights, int zero);

	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern int RegQueryInfoKeyW(nint key, nint kind, nint kindLength, nint zero, out int subs, nint longestSub, nint longestKind, out int values, nint longestName, nint longestData, nint security, nint written);
}

// The registry itself, for editions of Windows that have no local group policy (Home).
internal sealed class PolDirect : IPolicyStore
{
	public string Place => "the registry";

	public string? Note => "This edition of Windows has no local group policy. Policies are written directly into the registry here. Windows follows most of them, but not all.";

	public PolView View(bool machine) => new PolRegistry(machine);

	public List<PolPatch> Fitting(List<PolPatch> wishes) => Plainly(wishes, View);

	// The registry holds no marks: what they ask for is done at once.
	internal static List<PolPatch> Plainly(List<PolPatch> wishes, Func<bool, PolView> view)
	{
		List<PolPatch> all = new List<PolPatch>();
		void Add(PolPatch p)
		{
			all.RemoveAll(x => x.Machine == p.Machine && x.Key.Equals(p.Key, StringComparison.OrdinalIgnoreCase) && x.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase));
			if (p.Was != null || p.Is != null)
			{
				all.Add(p);
			}
		}
		Dictionary<bool, PolView> views = new Dictionary<bool, PolView> { [true] = view(true), [false] = view(false) };
		foreach (PolPatch p in wishes)
		{
			PolView v = views[p.Machine];
			if (p.Name.Equals(PolRules.AllGone, StringComparison.OrdinalIgnoreCase))
			{
				if (p.Is != null)
				{
					foreach (RegVal had in v.All(p.Key).Where(h => h.Name.Length > 0))
					{
						Add(new PolPatch(p.Machine, p.Key, had.Name, had, null));
					}
				}
				continue;
			}
			string plain = PolRules.Plain(p.Name);
			RegVal? now = v.Get(p.Key, plain);
			if (p.Name.StartsWith(PolRules.Del, StringComparison.OrdinalIgnoreCase))
			{
				if (p.Is != null)
				{
					Add(new PolPatch(p.Machine, p.Key, plain, now, null));
				}
				continue;
			}
			RegVal? to = p.Is == null ? null : p.Is with { Name = plain };
			Add(now != null && to != null && now.Same(to) ? new PolPatch(p.Machine, p.Key, plain, null, null) : new PolPatch(p.Machine, p.Key, plain, now, to));
		}
		return all;
	}

	public string? Write(IReadOnlyList<PolPatch> patches, IReadOnlyCollection<Guid> extensions)
	{
		if (AppsKept.Qa && !VmDiagnostics.Running)
		{
			throw new InvalidOperationException("A test never writes a policy.");
		}
		for (int i = 0; i < patches.Count; i++)
		{
			int e = Put(patches[i], patches[i].Is);
			if (e != 0)
			{
				// all of it or nothing
				for (int k = i - 1; k >= 0; k--)
				{
					Put(patches[k], patches[k].Was);
				}
				return e == RegKeys.Denied ? PolLocal.Refused : RegKeys.Why(e) + ".";
			}
		}
		return null;
	}

	private int Put(PolPatch p, RegVal? v)
	{
		string path = PolRegistry.Root(p.Machine) + p.Key;
		if (v == null)
		{
			int gone = RegKeys.Unset(path, p.Name);
			return gone == RegKeys.Gone ? 0 : gone;
		}
		int e = RegKeys.Create(path);
		return e != 0 ? e : RegKeys.Set(path, v with { Name = p.Name });
	}
}

// What was changed here, with the state before, in policies\changes.log. Each change can be taken back, and all of them together.
internal sealed class PolChanges
{
	internal sealed class Change
	{
		internal long Id;

		internal DateTime When;

		internal string Policy = "", Title = "";

		internal bool Machine;

		internal PolState From, To;

		internal List<PolPatch> Patches = new List<PolPatch>();

		internal bool Undone;
	}

	private readonly RegLog _log;

	private List<Change>? _all;

	private long _next = 1L;

	internal int Broken { get; private set; }

	internal PolChanges(string folder) => _log = new RegLog(Path.Combine(folder, "changes.log"));

	internal List<Change> All
	{
		get
		{
			lock (this)
			{
				return Read().ToList();
			}
		}
	}

	private List<Change> Read()
	{
		if (_all != null && _log.Known)
		{
			return _all;
		}
		List<Change> all = new List<Change>();
		List<byte[]> records = _log.All(out int broken);   // (when this fails nothing is taken for read, and nothing is changed)
		foreach (byte[] one in records)
		{
			try
			{
				using BinaryReader r = new BinaryReader(new MemoryStream(one), Encoding.Unicode);
				byte kind = r.ReadByte();   // 1: a change, 2: taken back, 3: it did not work, 4: done again
				long id = r.ReadInt64(), when = r.ReadInt64();
				_next = Math.Max(_next, id + 1L);
				if (kind != 1)
				{
					if (kind == 3)
					{
						all.RemoveAll(c => c.Id == id);
					}
					else if (all.Find(c => c.Id == id) is Change had)
					{
						had.Undone = kind == 2;
					}
					continue;
				}
				Change c = new Change { Id = id, When = new DateTime(when, DateTimeKind.Utc).ToLocalTime(), Policy = RegPack.Text(r), Title = RegPack.Text(r), Machine = r.ReadBoolean(), From = (PolState)r.ReadByte(), To = (PolState)r.ReadByte() };
				for (int n = r.ReadInt32(); n > 0; n--)
				{
					c.Patches.Add(new PolPatch(r.ReadBoolean(), RegPack.Text(r), RegPack.Text(r), RegPack.Value(r), RegPack.Value(r)));
				}
				all.Add(c);
			}
			catch (Exception ex) when (ex is EndOfStreamException or ArgumentException or OverflowException or IOException)
			{
				broken++;
			}
		}
		Broken = broken;
		return _all = all;
	}

	private void Note(byte kind, long id) => _log.Add(RegPack.Bytes(w =>
	{
		w.Write(kind);
		w.Write(id);
		w.Write(DateTime.UtcNow.Ticks);
	}));

	// Writes a choice into the store. Null: done; otherwise why not, in words, and nothing is changed.
	internal string? Apply(Policy p, bool machine, PolChoice to, IPolicyStore store, Func<string, string, bool>? others)
	{
		lock (this)
		{
			try
			{
				Read();
				PolView now = store.View(machine);
				List<PolPatch> patches = store.Fitting(PolRules.Patches(p, machine, to, now, others));
				if (patches.Count == 0)
				{
					return null;
				}
				Change c = new Change { Id = Math.Max(_next, DateTime.UtcNow.Ticks), When = DateTime.Now, Policy = p.Id, Title = p.Title, Machine = machine, From = PolRules.State(p, now, others), To = to.State, Patches = patches };
				_next = c.Id + 1L;
				_log.Add(RegPack.Bytes(w =>
				{
					w.Write((byte)1);
					w.Write(c.Id);
					w.Write(c.When.ToUniversalTime().Ticks);
					RegPack.Text(w, c.Policy);
					RegPack.Text(w, c.Title);
					w.Write(c.Machine);
					w.Write((byte)c.From);
					w.Write((byte)c.To);
					w.Write(c.Patches.Count);
					foreach (PolPatch x in c.Patches)
					{
						w.Write(x.Machine);
						RegPack.Text(w, x.Key);
						RegPack.Text(w, x.Name);
						RegPack.Put(w, x.Was);
						RegPack.Put(w, x.Is);
					}
				}));
				string? error = Try(store, patches, Extensions(p));
				if (error != null)
				{
					Note(3, c.Id);
					return error;
				}
				_all!.Add(c);
				return null;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
			{
				return ex.Message;
			}
		}
	}

	private static string? Try(IPolicyStore store, List<PolPatch> patches, IReadOnlyCollection<Guid> extensions)
	{
		try
		{
			return store.Write(patches, extensions);
		}
		catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or InvalidCastException)
		{
			return ex.Message;
		}
	}

	internal static List<Guid> Extensions(params Policy?[] all) => all.Where(p => p != null).SelectMany(p => p!.Extension.Split(';', StringSplitOptions.RemoveEmptyEntries)).Select(s => Guid.TryParse(s, out Guid g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Distinct().ToList();

	internal sealed record Answer(string? Error, string? Conflict, bool Later = false);   // Later: by changes made here after it

	// Takes one change back (or does it again). When something else has changed the same since, that is told and nothing is done.
	internal Answer Turn(long id, IPolicyStore store, Func<string, Policy?> find, bool anyway = false)
	{
		lock (this)
		{
			try
			{
				if (Read().Find(x => x.Id == id) is not Change c)
				{
					return new Answer("This change is not in the list any more.", null);
				}
				bool back = !c.Undone;
				// the same policy was changed here again since: back to before this one means that those go back with it
				List<Change> all = back ? Read().SkipWhile(x => x != c).Where(x => x == c || !x.Undone && x.Policy == c.Policy && x.Machine == c.Machine).ToList() : new List<Change> { c };
				if (all.Count > 1)
				{
					return anyway ? Go(all, Sum(all), store, find, anyway, back) : new Answer(null, c.Title, Later: true);
				}
				List<PolPatch> steps = c.Patches.ConvertAll(x => back ? new PolPatch(x.Machine, x.Key, x.Name, x.Is, x.Was) : x);
				return Go(all, steps, store, find, anyway, back);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
			{
				return new Answer(ex.Message, null);
			}
		}
	}

	// Everything that was changed here and still stands goes back to what was before the first of these changes, in one step.
	internal Answer AllBack(IPolicyStore store, Func<string, Policy?> find, bool anyway = false)
	{
		lock (this)
		{
			try
			{
				List<Change> mine = Read().Where(c => !c.Undone).ToList();
				if (mine.Count == 0)
				{
					return new Answer(null, null);
				}
				return Go(mine, Sum(mine), store, find, anyway, back: true);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
			{
				return new Answer(ex.Message, null);
			}
		}
	}

	// What takes all of these back at once: from what the last one left to what the first one found.
	private static List<PolPatch> Sum(List<Change> changes)
	{
		Dictionary<(bool, string, string), PolPatch> sum = new Dictionary<(bool, string, string), PolPatch>();
		foreach (PolPatch x in changes.SelectMany(c => c.Patches))
		{
			(bool, string, string) at = (x.Machine, x.Key.ToUpperInvariant(), x.Name.ToUpperInvariant());
			sum[at] = new PolPatch(x.Machine, x.Key, x.Name, x.Is, sum.TryGetValue(at, out PolPatch? first) ? first.Is : x.Was);
		}
		return sum.Values.Where(x => !RegVal.Same(x.Was, x.Is)).ToList();
	}

	private Answer Go(List<Change> changes, List<PolPatch> steps, IPolicyStore store, Func<string, Policy?> find, bool anyway, bool back)
	{
		Dictionary<bool, PolView> views = new Dictionary<bool, PolView> { [true] = store.View(true), [false] = store.View(false) };
		PolPatch? other = steps.Find(x => !RegVal.Same(views[x.Machine].Get(x.Key, x.Name), x.Was));
		if (other != null && !anyway)
		{
			return new Answer(null, PolRules.Plain(other.Name));
		}
		if (steps.Count > 0 && Try(store, steps, Extensions(changes.Select(c => find(c.Policy)).ToArray())) is string error)
		{
			return new Answer(error, null);
		}
		foreach (Change c in changes)
		{
			Note((byte)(back ? 2 : 4), c.Id);
			c.Undone = back;
		}
		return new Answer(null, null);
	}
}

// Words in any order over everything that is known of a policy.
internal sealed class PolIndex
{
	private sealed record Line(Policy P, string Title, string Names, string Category, string Explain);

	private readonly Line[] _all;

	internal PolIndex(PolBook b) => _all = b.Policies.AsParallel().AsOrdered().Select(p => new Line(p, Fold(p.Title), Fold(string.Join(' ', PolRules.Names(p).SelectMany(n => new[] { n.Key, n.Name }).Append(p.Key).Append(p.Name).Distinct())), Fold(p.In?.Path ?? ""), Fold(p.Explain))).ToArray();

	// Small letters without accents.
	internal static string Fold(string s)
	{
		string t = s.ToLowerInvariant();
		if (t.AsSpan().IndexOfAnyExceptInRange('\0', '\u007F') < 0)
		{
			return t;
		}
		StringBuilder b = new StringBuilder(t.Length);
		foreach (char c in t.Normalize(NormalizationForm.FormD))
		{
			if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
			{
				b.Append(c == 'ς' ? 'σ' : c);
			}
		}
		return b.ToString();
	}

	internal List<Policy> Find(string text, CancellationToken stop = default)
	{
		string whole = Fold(text).Trim();
		string[] words = whole.Split(new[] { ' ', '"' }, StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
		if (words.Length == 0)
		{
			return _all.Select(l => l.P).ToList();
		}
		List<(Policy P, int Score)> found = new List<(Policy, int)>();
		foreach (Line l in _all)
		{
			if (stop.IsCancellationRequested)
			{
				break;
			}
			int sum = 0;
			foreach (string w in words)
			{
				int s = Score(l, w);
				if (s == 0)
				{
					sum = 0;
					break;
				}
				sum += s;
			}
			if (sum > 0)
			{
				sum += words.Length > 1 && l.Title.Contains(whole, StringComparison.Ordinal) ? 150 : 0;
				sum += l.Title == whole ? 400 : l.Title.StartsWith(whole, StringComparison.Ordinal) ? 60 : 0;
				found.Add((l.P, sum * 1000 - Math.Min(999, l.Title.Length)));
			}
		}
		return found.OrderByDescending(f => f.Score).ThenBy(f => f.P.Title, StringComparer.CurrentCultureIgnoreCase).Select(f => f.P).ToList();
	}

	private static int Score(Line l, string w)
	{
		int at = Word(l.Title, w, out bool whole);
		if (at >= 0)
		{
			return whole ? 130 : 100;
		}
		if (l.Title.Contains(w, StringComparison.Ordinal))
		{
			return 80;
		}
		if (l.Names.Contains(w, StringComparison.Ordinal))
		{
			return l.P.ValueName.Equals(w, StringComparison.OrdinalIgnoreCase) ? 140 : Word(l.Names.Replace('\\', ' '), w, out bool n) >= 0 && n ? 75 : 50;
		}
		return l.Category.Contains(w, StringComparison.Ordinal) ? 30 : l.Explain.Contains(w, StringComparison.Ordinal) ? Word(l.Explain, w, out _) >= 0 ? 15 : 8 : 0;
	}

	// Where a word begins with this.
	private static int Word(string s, string w, out bool whole)
	{
		for (int i = s.IndexOf(w, StringComparison.Ordinal); i >= 0; i = s.IndexOf(w, i + 1, StringComparison.Ordinal))
		{
			if (i == 0 || !char.IsLetterOrDigit(s[i - 1]))
			{
				whole = i + w.Length == s.Length || !char.IsLetterOrDigit(s[i + w.Length]);
				return i;
			}
		}
		whole = false;
		return -1;
	}
}
