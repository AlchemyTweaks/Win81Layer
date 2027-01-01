#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Win81Layer;

// One value as it is stored: the type is any number, the data exactly the bytes that are there.
internal sealed record RegVal(string Name, uint Type, byte[] Data)
{
	internal const uint None = 0u, Sz = 1u, Expand = 2u, Binary = 3u, Dword = 4u, DwordBig = 5u, Link = 6u, Multi = 7u, Qword = 11u;

	internal bool Same(RegVal? o) => o != null && Type == o.Type && Data.AsSpan().SequenceEqual(o.Data);

	internal static bool Same(RegVal? a, RegVal? b) => a == null ? b == null : a.Same(b);

	internal static RegVal Of(string name, string s, uint type = Sz) => new RegVal(name, type, Units(s + "\0"));

	internal static RegVal Of(string name, uint n) => new RegVal(name, Dword, BitConverter.GetBytes(n));

	internal static RegVal Of(string name, ulong n) => new RegVal(name, Qword, BitConverter.GetBytes(n));

	internal static RegVal Of(string name, IEnumerable<string> lines) => new RegVal(name, Multi, Units(string.Concat(lines.Select(l => l + "\0")) + "\0"));

	// (the letters as they are: an encoding would make something else of half a pair)
	internal static byte[] Units(string s) => MemoryMarshal.AsBytes(s.AsSpan()).ToArray();
}

// A key with everything below it, held in memory.
internal sealed class RegBranch
{
	internal string Name;

	internal byte[]? Guard;   // who may do what with it, when that is its own and not simply what the key above hands down

	internal string Class = "";   // a word kept with the key itself: nobody sees it, and Windows has a few that it cannot do without

	internal bool Volatile;       // it goes when Windows ends

	internal readonly List<RegVal> Values = new List<RegVal>();

	internal readonly List<RegBranch> Subs = new List<RegBranch>();

	internal RegBranch(string name) => Name = name;

	internal RegBranch? Sub(string name) => Subs.Find(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

	internal RegVal? Value(string name) => Values.Find(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

	internal void Put(RegVal v)
	{
		int at = Values.FindIndex(x => x.Name.Equals(v.Name, StringComparison.OrdinalIgnoreCase));
		if (at >= 0)
		{
			Values[at] = v;
		}
		else
		{
			Values.Add(v);
		}
	}

	internal (int Keys, int Values, long Bytes) Size()
	{
		(int keys, int values, long bytes) = (0, Values.Count, Name.Length * 2L);
		foreach (RegVal v in Values)
		{
			bytes += v.Name.Length * 2L + v.Data.Length;
		}
		foreach (RegBranch s in Subs)
		{
			(int k, int n, long b) = s.Size();
			(keys, values, bytes) = (keys + k + 1, values + n, bytes + b);
		}
		return (keys, values, bytes);
	}

	// The same keys, values and bytes, in whatever order Windows gives them. all: a is also in its classes, in whether it goes when Windows
	// ends, and in the rights that b has of its own, as b is.
	internal static bool Same(RegBranch? a, RegBranch? b, bool all = false)
	{
		if (a == null || b == null)
		{
			return a == b;
		}
		if (a.Values.Count != b.Values.Count || a.Subs.Count != b.Subs.Count || all && (a.Class != b.Class || a.Volatile != b.Volatile || !RegKeys.SameRights(a.Guard, b.Guard)))
		{
			return false;
		}
		Dictionary<string, RegVal> values = new Dictionary<string, RegVal>(StringComparer.OrdinalIgnoreCase);
		foreach (RegVal v in b.Values)
		{
			values[v.Name] = v;
		}
		foreach (RegVal v in a.Values)
		{
			if (!values.TryGetValue(v.Name, out RegVal? other) || other.Name != v.Name || !v.Same(other))
			{
				return false;
			}
		}
		Dictionary<string, RegBranch> subs = new Dictionary<string, RegBranch>(StringComparer.OrdinalIgnoreCase);
		foreach (RegBranch s in b.Subs)
		{
			subs[s.Name] = s;
		}
		return a.Subs.All(s => subs.TryGetValue(s.Name, out RegBranch? other) && other.Name == s.Name && Same(s, other, all));
	}
}

// The registry as Windows gives it, without the help of .NET, which changes odd types and strings without an end on their way.
// A key is named by its whole path: HKEY_CURRENT_USER\Software\Example. Errors are Windows' own numbers; Why says them in words.
internal static class RegKeys
{
	internal static readonly string[] Roots = { "HKEY_CLASSES_ROOT", "HKEY_CURRENT_USER", "HKEY_LOCAL_MACHINE", "HKEY_USERS", "HKEY_CURRENT_CONFIG" };

	private static readonly (string Short, string Long, int Handle)[] Known =
	{
		("HKCR", "HKEY_CLASSES_ROOT", unchecked((int)0x80000000)), ("HKCU", "HKEY_CURRENT_USER", unchecked((int)0x80000001)), ("HKLM", "HKEY_LOCAL_MACHINE", unchecked((int)0x80000002)),
		("HKU", "HKEY_USERS", unchecked((int)0x80000003)), ("HKCC", "HKEY_CURRENT_CONFIG", unchecked((int)0x80000005)), ("HKPD", "HKEY_PERFORMANCE_DATA", unchecked((int)0x80000004))
	};

	internal const int Denied = 5, Gone = 2, NoMore = 259, MoreData = 234, DeletedKey = 1018, ChildVolatile = 1021, Already = 183, Cancelled = 1223;

	internal static string Why(int error) => error switch
	{
		0 => "",
		Denied => "Windows does not allow this with your rights",
		Gone or 3 or DeletedKey => "it is not there any more",
		6 => "the key was closed",
		87 => "Windows does not take this name or data",
		1016 or 1017 => "the registry could not be read from the disk",
		ChildVolatile => "only keys that go at the next start can be made here",
		_ => new Win32Exception(error).Message.TrimEnd('.', ' ') + " (" + error + ")"
	};

	// ----- paths

	internal static string NameOf(string path) => path.Substring(path.LastIndexOf('\\') + 1);

	internal static string ParentOf(string path) => path.LastIndexOf('\\') is int i && i > 0 ? path.Substring(0, i) : "";

	internal static string Short(string path)
	{
		foreach ((string brief, string full, _) in Known)
		{
			if (path.StartsWith(full, StringComparison.OrdinalIgnoreCase) && (path.Length == full.Length || path[full.Length] == '\\'))
			{
				return brief + path.Substring(full.Length);
			}
		}
		return path;
	}

	// The place below HKEY_CLASSES_ROOT where a key of either of its two hives is seen too, or null.
	internal static string? Merged(string path)
	{
		foreach (string hive in new[] { @"HKEY_CURRENT_USER\Software\Classes", @"HKEY_LOCAL_MACHINE\SOFTWARE\Classes" })
		{
			if (path.Length > hive.Length && Below(path, hive))
			{
				return "HKEY_CLASSES_ROOT" + path.Substring(hive.Length);
			}
		}
		return null;
	}

	internal static bool Below(string path, string top) => path.Length >= top.Length && path.StartsWith(top, StringComparison.OrdinalIgnoreCase) && (path.Length == top.Length || path[top.Length] == '\\');

	private static (nint Root, string Sub) Split(string path)
	{
		int cut = path.IndexOf('\\');
		string root = cut < 0 ? path : path.Substring(0, cut);
		foreach ((string brief, string full, int handle) in Known)
		{
			if (root.Equals(full, StringComparison.OrdinalIgnoreCase) || root.Equals(brief, StringComparison.OrdinalIgnoreCase))
			{
				return (handle, cut < 0 ? "" : path.Substring(cut + 1));
			}
		}
		return (0, "");
	}

	// Every usual spelling of a key: HKLM\.., HKLM:\.., HKEY_.., Computer\HKEY_.. in any language, Registry::.., \Registry\Machine\..,
	// a line of a .reg file in its brackets, a line for reg.exe (then with its value), in quotation marks or not. "": the computer,
	// null: this is no key.
	internal static (string Path, string? Value)? Parse(string text)
	{
		string s = text.Trim();
		string? value = null;
		Match reg = Regex.Match(s, "^reg(\\.exe)?\\s+(add|query|delete|export|save)\\s+(\"(?<k>[^\"]+)\"|(?<k>\\S+))(?<rest>.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
		if (reg.Success)
		{
			s = reg.Groups["k"].Value;
			Match v = Regex.Match(reg.Groups["rest"].Value, "/v\\s+(\"(?<v>[^\"]*)\"|(?<v>\\S+))|(?<e>/ve)\\b", RegexOptions.IgnoreCase);
			value = v.Success ? v.Groups["v"].Value : null;
		}
		s = s.Trim('"', '\'', '\u201C', '\u201D', ' ', '\t');
		if (s.StartsWith('[') && s.LastIndexOf(']') is int close && close > 0)
		{
			s = s.Substring(1, close - 1).TrimStart('-');
		}
		int drive = s.LastIndexOf("Registry::", StringComparison.OrdinalIgnoreCase);
		if (drive >= 0)
		{
			s = s.Substring(drive + 10);
		}
		s = Regex.Replace(s, "^(HKLM|HKCU|HKCR|HKU|HKCC):[\\\\/]?", "$1\\", RegexOptions.IgnoreCase);
		if (!s.Contains('\\') && Regex.IsMatch(s, "^[^/]+/", RegexOptions.None))
		{
			s = s.Replace('/', '\\');   // (a stroke may belong to the name of a key, so only when there is no other separator)
		}
		s = Regex.Replace(s, "^\\\\?REGISTRY\\\\MACHINE(?=\\\\|$)", "HKEY_LOCAL_MACHINE", RegexOptions.IgnoreCase);
		s = Regex.Replace(s, "^\\\\?REGISTRY\\\\USER(?=\\\\|$)", "HKEY_USERS", RegexOptions.IgnoreCase);
		string[] parts = s.Split('\\', StringSplitOptions.RemoveEmptyEntries);
		if (parts.Length > 1 && RootOf(parts[0]) == null && RootOf(parts[1]) != null)
		{
			parts = parts.Skip(1).ToArray();   // (Computer\.., however the language calls it)
		}
		if (parts.Length == 0 || parts.Length == 1 && parts[0].Equals("Computer", StringComparison.OrdinalIgnoreCase))
		{
			return ("", null);
		}
		return RootOf(parts[0]) is string root ? (string.Join('\\', parts.Skip(1).Prepend(root)), value) : null;
	}

	private static string? RootOf(string word) => Known.Where(k => word.Equals(k.Short, StringComparison.OrdinalIgnoreCase) || word.Equals(k.Long, StringComparison.OrdinalIgnoreCase)).Select(k => k.Long).FirstOrDefault();

	// Keys that Windows cannot do without: never deleted or renamed here.
	internal static bool Fixed(string path)
	{
		string s = Short(path);
		string[] parts = s.Split('\\');
		if (parts.Length == 1 || parts[0] is "HKLM" or "HKU" or "HKCC" && parts.Length == 2)
		{
			return true;
		}
		return Regex.IsMatch(s, @"^(HKCU\\(Software|Control Panel|Environment)|HKU\\[^\\]+\\(Software|Control Panel|Environment)|(HKCU|HKU\\[^\\]+)\\Software\\(Microsoft|Classes|Policies)|HKCR\\(CLSID|Interface|TypeLib|\*)|HKLM\\SOFTWARE\\(Microsoft|Classes|Policies|WOW6432Node)|(HKCU|HKLM|HKU\\[^\\]+)\\SOFTWARE\\Microsoft\\Windows( NT)?(\\CurrentVersion)?|HKLM\\SYSTEM\\(CurrentControlSet|ControlSet\d+|Select|Setup|MountedDevices|DriverDatabase)(\\(Control|Services|Enum|Hardware Profiles))?)$", RegexOptions.IgnoreCase);
	}

	// A word of warning where a mistake can keep Windows from starting; null elsewhere.
	internal static string? Warning(string path)
	{
		string s = Short(path) + "\\";
		return s.StartsWith("HKLM\\SYSTEM\\", StringComparison.OrdinalIgnoreCase) ? "Windows starts from these settings: a wrong one can keep it from starting."
			: s.StartsWith("HKLM\\SAM\\", StringComparison.OrdinalIgnoreCase) || s.StartsWith("HKLM\\SECURITY\\", StringComparison.OrdinalIgnoreCase) ? "The accounts of this PC are kept here: a wrong value can lock everyone out."
			: s.StartsWith("HKLM\\BCD00000000\\", StringComparison.OrdinalIgnoreCase) ? "The start menu of Windows itself is kept here. Better changed with bcdedit." : null;
	}

	// ----- opening

	internal const int Read_ = 0x20019, Write_ = 0x2001F, Delete_ = 0x10000, Notify_ = 0x10;

	// A name can have a zero in it. Every call here ends at that and would take another key or value for it, the one with the shorter name.
	private const int NoName = 87;

	internal static int Open(string path, int rights, out nint key, bool link = false)
	{
		(nint root, string sub) = Split(path);
		key = 0;
		return path.Contains('\0') ? NoName : root == 0 ? Gone : RegOpenKeyExW(root, sub, link ? 8 : 0, rights | 0x100, out key);
	}

	internal static bool Exists(string path)
	{
		if (path.Length == 0)
		{
			return true;
		}
		int e = Open(path, 0x20000, out nint k);   // (only to be asked for its rights: that is allowed nearly everywhere)
		if (e == 0)
		{
			RegCloseKey(k);
		}
		return e is 0 or Denied;
	}

	internal static void Close(nint key) => RegCloseKey(key);

	// ----- reading

	internal static List<string> Names(string path, out int error, CancellationToken stop = default, bool sorted = true)
	{
		List<string> names = new List<string>();
		error = 0;
		if (path.Length == 0)
		{
			names.AddRange(Roots);
			return names;
		}
		error = Open(path, 8, out nint key);
		if (error == 0)
		{
			error = Names(key, names, stop);
			RegCloseKey(key);
			if (sorted)
			{
				names.Sort(Order);
			}
		}
		return names;
	}

	// The name of a key as it is stored, null: there is no such key.
	internal static string? Spelled(string path) => Names(ParentOf(path), out _, sorted: false).Find(n => n.Equals(NameOf(path), StringComparison.OrdinalIgnoreCase));

	// 2 before 10, and no difference between large and small letters.
	internal static int Order(string a, string b) => StrCmpLogicalW(a, b) is int c && c != 0 ? c : string.CompareOrdinal(a, b);

	private static unsafe int Names(nint key, List<string> names, CancellationToken stop)
	{
		char* name = stackalloc char[260];
		for (int i = 0; !stop.IsCancellationRequested; i++)
		{
			int length = 260, e = RegEnumKeyExW(key, i, name, ref length, 0, 0, 0, 0);
			if (e != 0)
			{
				QaNames?.Invoke(names);
				return e == NoMore ? 0 : e;
			}
			Add(names, new string(name, 0, length));
		}
		return 0;
	}

	internal static Action<List<string>>? QaNames;   // what Windows might have said instead

	// (they come in their order: when another program makes a key before this place meanwhile, the last one comes once more)
	internal static void Add(List<string> names, string name)
	{
		if (names.Count == 0 || names[^1] != name)
		{
			names.Add(name);
		}
	}

	internal static bool HasSubs(string path)
	{
		if (Open(path, 9, out nint key) != 0)
		{
			return false;
		}
		int e = RegQueryInfoKeyW(key, 0, 0, 0, out int subs, out _, 0, out _, out _, out _, 0, out _);
		RegCloseKey(key);
		return e == 0 && subs > 0;
	}

	internal static (int Subs, int Values, DateTime Written) Info(string path)
	{
		if (path.Length == 0 || Open(path, 1, out nint key) != 0)
		{
			return (0, 0, default);
		}
		int e = RegQueryInfoKeyW(key, 0, 0, 0, out int subs, out _, 0, out int values, out _, out _, 0, out long written);
		RegCloseKey(key);
		return e == 0 ? (subs, values, written > 0L ? DateTime.FromFileTime(written) : default) : (0, 0, default);
	}

	internal static List<RegVal> Values(string path, out int error, CancellationToken stop = default)
	{
		List<RegVal> all = new List<RegVal>();
		error = 0;
		if (path.Length == 0)
		{
			return all;
		}
		error = Open(path, 1, out nint key);
		if (error == 0)
		{
			error = Values(key, all, stop);
			RegCloseKey(key);
		}
		return all;
	}

	internal static unsafe int Values(nint key, List<RegVal> all, CancellationToken stop)
	{
		char[] name = new char[16384];
		byte[] data = new byte[4096];
		for (int i = 0; !stop.IsCancellationRequested;)
		{
			int length = name.Length, size = data.Length, e;
			uint type;
			fixed (char* n = name)
			fixed (byte* d = data)
			{
				e = RegEnumValueW(key, i, n, ref length, 0, out type, d, ref size);
			}
			if (e == MoreData)
			{
				data = new byte[Math.Max(size, data.Length * 2)];
				continue;
			}
			if (e != 0)
			{
				return e == NoMore ? 0 : e;
			}
			RegVal v = new RegVal(new string(name, 0, length), type, data.AsSpan(0, size).ToArray());
			all.Add((size & 1) != 0 && RegText.IsText(type) ? Exact(key, v) : v);
			i++;
		}
		return 0;
	}

	// Windows ends a text by itself when there is room behind it, and in a text of an odd length it puts that end over the last byte.
	// Without any room it gives back what is stored.
	private static unsafe RegVal Exact(nint key, RegVal v)
	{
		byte[] data = new byte[v.Data.Length];
		int size = data.Length;
		fixed (byte* d = data)
		{
			return RegQueryValueExW(key, v.Name, 0, out uint type, d, ref size) == 0 && size == data.Length && type == v.Type ? v with { Data = data } : v;
		}
	}

	// The name of a value as it is stored. Windows finds it whether the letters are large or small.
	internal static unsafe string Stored(string path, string name)
	{
		if (Open(path, 1, out nint key) != 0)
		{
			return name;
		}
		char[] all = new char[16384];
		string? stored = null;
		for (int i = 0; stored == null; i++)
		{
			int length = all.Length, size = 0, e;
			fixed (char* n = all)
			{
				e = RegEnumValueW(key, i, n, ref length, 0, out _, null, ref size);
			}
			if (e is not 0 and not MoreData)
			{
				break;
			}
			stored = all.AsSpan(0, length).Equals(name, StringComparison.OrdinalIgnoreCase) ? new string(all, 0, length) : null;
		}
		RegCloseKey(key);
		return stored ?? name;
	}

	internal static unsafe RegVal? Value(string path, string name, out int error)
	{
		error = name.Contains('\0') ? NoName : 0;
		if (error != 0)
		{
			return null;
		}
		error = Open(path, 1, out nint key);
		if (error != 0)
		{
			return null;
		}
		try
		{
			byte[] data = new byte[512];
			while (true)
			{
				int size = data.Length;
				uint type;
				fixed (byte* d = data)
				{
					error = RegQueryValueExW(key, name, 0, out type, d, ref size);
				}
				if (error == MoreData)
				{
					data = new byte[Math.Max(size, data.Length * 2)];
					continue;
				}
				if (error != 0)
				{
					return null;
				}
				RegVal v = new RegVal(name, type, data.AsSpan(0, size).ToArray());
				return (size & 1) != 0 && RegText.IsText(type) ? Exact(key, v) : v;
			}
		}
		finally
		{
			RegCloseKey(key);
		}
	}

	// A key with all below it. Links to other keys are kept as links and never followed. What could not be read is named.
	// link: the key itself too is taken as the link that it may be, as it has to be where something is changed. Whoever only wants to see
	// what is in it says false. hidden: the keys whose rights or class Windows does not tell.
	internal static RegBranch? Branch(string path, List<string> unread, out int error, CancellationToken stop = default, bool link = true, List<string>? hidden = null, RegGoing? going = null)
	{
		error = Open(path, 0x20009, out nint key, link);
		if (error == Denied)
		{
			error = Open(path, 9, out key, link);
		}
		if (error != 0)
		{
			return null;
		}
		RegBranch top = new RegBranch(NameOf(path));
		Branch(key, top, path, unread, stop, hidden, going);
		RegCloseKey(key);
		return top;
	}

	private static void Branch(nint key, RegBranch into, string path, List<string> unread, CancellationToken stop, List<string>? hidden, RegGoing? going)
	{
		List<string> names = new List<string>();
		going?.Tick();
		into.Guard = GuardOf(key, out bool told);
		(into.Class, into.Volatile, bool known) = KindOf(key);
		if (!told || !known)
		{
			hidden?.Add(path);
		}
		if ((Values(key, into.Values, stop) | Names(key, names, stop)) != 0 || into.Values.Exists(v => v.Name.Contains('\0')))
		{
			unread.Add(path);
		}
		foreach (string name in names)
		{
			if (stop.IsCancellationRequested)
			{
				return;
			}
			if (name.Contains('\0'))
			{
				unread.Add(path + "\\" + name.Replace('\0', '\u2400'));
				continue;
			}
			RegBranch sub = new RegBranch(name);
			into.Subs.Add(sub);
			int e = RegOpenKeyExW(key, name, 8, 0x20009 | 0x100, out nint k);
			if (e == Denied)
			{
				e = RegOpenKeyExW(key, name, 8, 9 | 0x100, out k);
			}
			if (e != 0)
			{
				if (e != Gone)
				{
					unread.Add(path + "\\" + name);
				}
				continue;
			}
			Branch(k, sub, path + "\\" + name, unread, stop, hidden, going);
			RegCloseKey(k);
		}
	}

	private static unsafe (string Class, bool Volatile, bool Known) KindOf(nint key)
	{
		char* few = stackalloc char[128];
		int length = 128;
		string kind = "";
		int e = RegQueryInfoKeyW(key, (nint)few, (nint)(&length), 0, out _, out _, 0, out _, out _, out _, 0, out _);
		if (e == 0)
		{
			kind = new string(few, 0, length);
		}
		else if (e == MoreData)
		{
			char[] many = new char[32767];   // (one more, and its size in bytes is 0 for Windows)
			length = many.Length;
			fixed (char* m = many)
			{
				e = RegQueryInfoKeyW(key, (nint)m, (nint)(&length), 0, out _, out _, 0, out _, out _, out _, 0, out _);
				kind = e == 0 ? new string(m, 0, length) : "";
			}
		}
		int* flags = stackalloc int[3];
		bool asked = NtQueryKey(key, 5, flags, 12, out _) == 0;
		return (kind, asked && (flags[1] & 1) != 0, asked && e == 0);
	}

	internal static bool HoldsLink(RegBranch b) => b.Values.Exists(v => v.Type == RegVal.Link) || b.Subs.Exists(HoldsLink);

	// ----- writing (only the journal calls these: everything that is changed has to be written down first)

	internal static int Set(string path, RegVal v)
	{
		if (v.Name.Contains('\0'))
		{
			return NoName;
		}
		int e = Open(path, 2, out nint key);
		if (e == 0)
		{
			// (Windows looks behind a text that has no end and takes what it finds there for one: there must be something else)
			byte[] data = new byte[v.Data.Length + 4];
			v.Data.CopyTo(data, 0);
			data.AsSpan(v.Data.Length).Fill(0xFF);
			e = RegSetValueExW(key, v.Name, 0, v.Type, data, v.Data.Length);
			RegCloseKey(key);
		}
		return e;
	}

	internal static int Unset(string path, string name)
	{
		if (name.Contains('\0'))
		{
			return NoName;
		}
		int e = Open(path, 2, out nint key);
		if (e == 0)
		{
			e = RegDeleteValueW(key, name);
			RegCloseKey(key);
		}
		return e == Gone ? 0 : e;
	}

	internal static int Create(string path, string kind = "", bool passing = false) => Create(path, kind, passing, out _);

	// kind and passing count only when it is made: its class, and whether it goes when Windows ends.
	internal static int Create(string path, string kind, bool passing, out bool made)
	{
		made = false;
		(nint root, string sub) = Split(path);
		if (root == 0 || sub.Length == 0 || path.Contains('\0'))
		{
			return root == 0 || sub.Length > 0 ? NoName : 0;
		}
		string? word = kind.Length == 0 ? null : kind;
		int e = RegCreateKeyExW(root, sub, 0, word, passing ? 1 : 0, 0x20000 | 0x100, 0, out nint key, out int what);
		if (e == ChildVolatile)
		{
			e = RegCreateKeyExW(root, sub, 0, word, 1, 0x20000 | 0x100, 0, out key, out what);
		}
		if (e == 0)
		{
			RegCloseKey(key);
			made = what == 1;
		}
		return e;
	}

	// The key and all below it. Stops at the first key that Windows does not let go.
	internal static int Delete(string path, RegGoing? going = null)
	{
		if (path.Contains('\0'))
		{
			return NoName;
		}
		int e = Open(ParentOf(path), 9, out nint parent);
		if (e != 0)
		{
			return e;
		}
		e = Delete(parent, NameOf(path), going);
		RegCloseKey(parent);
		return e == Gone ? 0 : e;
	}

	private static int Delete(nint parent, string name, RegGoing? going)
	{
		int e = RegOpenKeyExW(parent, name, 8, 9 | 0x100, out nint key);
		if (e != 0)
		{
			return e;
		}
		List<string> names = new List<string>();
		e = Names(key, names, default);
		foreach (string n in names)
		{
			if (e == 0 && !n.Contains('\0'))
			{
				e = Delete(key, n, going);
				e = e == Gone ? 0 : e;   // (somebody else was quicker. What is left all the same keeps Windows from letting this key go)
			}
		}
		RegCloseKey(key);
		if (e != 0)
		{
			return e;
		}
		going?.Tick();
		return RegDeleteKeyExW(parent, name, 0x100, 0);
	}

	// The first key of these that Windows would not let go, null: none.
	internal static string? Held(string path, RegBranch b, CancellationToken stop)
	{
		int e = Open(path, Delete_, out nint key, link: true);
		if (e == 0)
		{
			RegCloseKey(key);
		}
		if (e != 0 && e != Gone)
		{
			return path;
		}
		foreach (RegBranch s in b.Subs)
		{
			if (!stop.IsCancellationRequested && Held(path + "\\" + s.Name, s, stop) is string held)
			{
				return held;
			}
		}
		return null;
	}

	// 0, or what Windows says when these rights are asked for. Nothing is done with them.
	internal static int Asked(string path, int rights)
	{
		int e = Open(path, rights, out nint key);
		if (e == 0)
		{
			RegCloseKey(key);
		}
		return e;
	}

	private static bool Shut(string path, int rights) => Asked(path, rights) is not 0 and not Gone;

	// The first key at which Windows would refuse what has to be done when this key with all below it, as it is now (was; null: it is not there),
	// becomes another one (will; null: all of it goes). To be asked before anything is begun: keys go from the inside out, so those that may go
	// would be gone by the time that one of them is refused, and who may take a key away may not always make it again.
	internal static string? Refused(string path, RegBranch? was, RegBranch? will)
	{
		if (was == null)
		{
			if (will == null)
			{
				return null;
			}
			string up = ParentOf(path);
			while (!Exists(up))
			{
				up = ParentOf(up);
			}
			return Shut(up, 4) ? path : null;
		}
		if (will == null)
		{
			return Shut(ParentOf(path), 9) ? path : Held(path, was, default);
		}
		int same = was.Values.Count(v => will.Value(v.Name) is RegVal w && w.Name == v.Name && v.Same(w));
		bool write = same < was.Values.Count || same < will.Values.Count, make = will.Subs.Exists(w => was.Sub(w.Name)?.Name != w.Name);
		if (Shut(path, 0x20009 | (write ? 2 : 0) | (make ? 4 : 0) | (will.Guard == null ? 0 : ForGuard(path, will.Guard))))
		{
			return path;
		}
		foreach (RegBranch s in was.Subs)
		{
			// (one with other large and small letters goes as well, and is made again)
			if (Refused(path + "\\" + s.Name, s, will.Sub(s.Name) is RegBranch w && w.Name == s.Name ? w : null) is string no)
			{
				return no;
			}
		}
		return null;
	}

	internal enum Fill { All, New, Missing }

	// Makes the key and all below it as this branch is, touching only what is different. Fill.New: only when there is no such key yet.
	// Fill.Missing: only what is missing is put there, and what somebody has written there since stays.
	internal static int Become(string path, RegBranch wanted, Fill how = Fill.All, RegGoing? going = null) => Become(path, wanted, how, going, out _);

	internal static int Become(string path, RegBranch wanted, Fill how, RegGoing? going, out bool made_)
	{
		List<(string Path, byte[] Guard, bool Made)> guards = new List<(string, byte[], bool)>();
		int e = Become(path, wanted, guards, how, going, out made_);
		// (when all keys are there: rights that do not let us make keys would stand in the way before. The outer ones first, because they
		// hand theirs on, and what a key below has of its own comes after that. All of them, also after an error: what was made anew until
		// then must not stay open to more people than before)
		foreach ((string at, byte[] guard, bool made) in guards)
		{
			if (!made && (how == Fill.Missing || ForGuard(at, guard) == 0))
			{
				continue;   // (nobody has touched its rights, and who may change a key may not always give rights)
			}
			Own own = OwnOf(guard);
			if (made && own.Entries)
			{
				HandOn(at, guard);
			}
			int p = own.Entries || own.Maker ? Protect(at, guard) : 0, q = own.Mark == null ? 0 : Mark(at, guard, own.Mark);
			e = e != 0 ? e : p != 0 ? p : q;
		}
		return e;
	}

	private static int Become(string path, RegBranch wanted, List<(string, byte[], bool)> guards, Fill how, RegGoing? going, out bool made)
	{
		made = false;
		going?.Tick();
		if (going is { Stopped: true })
		{
			return Cancelled;
		}
		int e = Create(path, wanted.Class, wanted.Volatile, out made);
		if (e != 0 || how == Fill.New && !made)
		{
			return e != 0 ? e : Already;
		}
		if (wanted.Guard != null)
		{
			guards.Add((path, wanted.Guard, made));
			if (made && OwnOf(wanted.Guard).Mark is byte[] mark)
			{
				Mark(path, wanted.Guard, mark);   // (at once: the keys below take it over when they are made, and not later. Whether it worked is asked at the end)
			}
		}
		List<RegVal> has = Values(path, out e);
		if (e != 0)
		{
			return e;
		}
		bool missing = how == Fill.Missing;
		foreach (RegVal v in has)
		{
			RegVal? w = missing ? v : wanted.Value(v.Name);
			if ((w == null || w.Name != v.Name) && (e = Unset(path, v.Name)) != 0)
			{
				return e;
			}
		}
		foreach (RegVal v in wanted.Values)
		{
			RegVal? h = has.Find(x => missing ? x.Name.Equals(v.Name, StringComparison.OrdinalIgnoreCase) : x.Name == v.Name);
			if (!(missing && h != null || v.Same(h)) && (e = Set(path, v)) != 0)
			{
				return e;
			}
		}
		foreach (string name in missing ? new List<string>() : Names(path, out e))
		{
			RegBranch? w = wanted.Sub(name);
			if ((w == null || w.Name != name) && (e = Delete(path + "\\" + name)) != 0)
			{
				return e;
			}
		}
		foreach (RegBranch s in wanted.Subs)
		{
			if (e != 0)
			{
				return e;
			}
			e = Become(path + "\\" + s.Name, s, guards, how, going, out _);
		}
		return e;
	}

	// What of the rights of a key is its own, and not simply what the key above it hands down.
	private struct Own
	{
		internal bool Entries;   // it is closed to what comes from above, or has an entry that did not come from there

		internal bool Maker;     // an entry came from above for whoever makes the key, and names that one by now: another maker would stand there instead

		internal byte[]? Mark;   // how far Windows has to trust a program that may write into it (programs of little trust may write into few keys)
	}

	private static readonly byte[] WhoeverMakesIt = { 1, 1, 0, 0, 0, 0, 0, 3, 0, 0, 0, 0 };

	// The administrators, Windows itself and its installer. (Keys that they made are made again by one of them, and nobody misses anything)
	private static readonly byte[][] Usual =
	{
		new byte[] { 1, 2, 0, 0, 0, 0, 0, 5, 32, 0, 0, 0, 32, 2, 0, 0 }, new byte[] { 1, 1, 0, 0, 0, 0, 0, 5, 18, 0, 0, 0 },
		new byte[] { 1, 6, 0, 0, 0, 0, 0, 5, 80, 0, 0, 0, 181, 137, 251, 56, 25, 132, 194, 203, 92, 108, 35, 109, 87, 0, 119, 110, 192, 2, 100, 135 }
	};

	// Whose: where at is the place in the head of the rights that says where it stands.
	private static ReadOnlySpan<byte> SidAt(byte[] d, int at) => BitConverter.ToInt32(d, at) is int from && from > 0 ? Sid(d, from) : default;

	private static ReadOnlySpan<byte> Sid(byte[] d, int from) => from + 8 <= d.Length && from + 8 + 4 * d[from + 1] is int to && to <= d.Length ? d.AsSpan(from, to - from) : default;

	// How many entries the list has to which this place in the head points, and where they begin.
	private static int Count(byte[] d, int list, out int at)
	{
		at = BitConverter.ToInt32(d, list) + 8;
		return at > 8 && at <= d.Length ? BitConverter.ToUInt16(d, at - 4) : 0;
	}

	private static Own OwnOf(byte[] d)
	{
		Own own = default;
		bool maker = false, named = false;
		if ((d[2] & 4) != 0)
		{
			own.Entries = (d[3] & 0x10) != 0 || BitConverter.ToInt32(d, 16) == 0;
			for (int i = Count(d, 16, out int at); i > 0 && at + 4 <= d.Length; i--, at += Math.Max((int)BitConverter.ToUInt16(d, at + 2), 4))
			{
				if ((d[at + 1] & 0x10) == 0)
				{
					own.Entries = true;
					continue;
				}
				ReadOnlySpan<byte> who = Sid(d, at + 8);
				maker |= who.SequenceEqual(WhoeverMakesIt);
				// (made for this key alone. What is handed on to the keys below as well says so, and is the same for every maker)
				named |= d[at + 1] == 0x10 && !who.SequenceEqual(Usual[0]) && !who.SequenceEqual(Usual[1]) && !who.SequenceEqual(Usual[2]);
			}
		}
		own.Maker = maker && named;
		if ((d[2] & 0x10) != 0)
		{
			for (int i = Count(d, 12, out int at); i > 0 && at + 4 <= d.Length; i--, at += Math.Max((int)BitConverter.ToUInt16(d, at + 2), 4))
			{
				if (d[at] == 0x11 && (d[at + 1] & 0x10) == 0)
				{
					own.Mark = d.AsSpan(at, Math.Min((int)BitConverter.ToUInt16(d, at + 2), d.Length - at)).ToArray();
				}
			}
		}
		return own;
	}

	// Whether a key has these rights: the same entries in the same order, and the same mark when there is one. null: none of its own, then it
	// has what the key above hands down, however Windows has marked that (a key that was just made does not carry the mark). Who owns it is
	// not asked: Protect gives it back where that is allowed, and who may take a key away and make it again is not held back by that.
	internal static bool SameRights(byte[]? now, byte[]? wanted)
	{
		static (string Entries, bool Closed) Of(byte[] d)
		{
			StringBuilder all = new StringBuilder(BitConverter.ToInt32(d, 16) > 0 ? "" : "none");
			for (int i = Count(d, 16, out int p); i > 0 && p + 4 <= d.Length; i--)
			{
				int size = BitConverter.ToUInt16(d, p + 2);
				all.Append(Convert.ToHexString(d, p, Math.Min(size, d.Length - p))).Append(' ');
				p += Math.Max(size, 4);
			}
			return (all.ToString(), (d[3] & 0x10) != 0);
		}
		if (wanted == null || now == null)
		{
			return wanted == null;
		}
		Own own = OwnOf(wanted);
		return (!own.Entries && !own.Maker || Of(now) == Of(wanted)) && (own.Mark == null || OwnOf(now).Mark is byte[] mark && mark.AsSpan().SequenceEqual(own.Mark));
	}

	// What has to be allowed so that a key that is there can be given these rights. 0: it has them.
	private static int ForGuard(string path, byte[] guard)
	{
		byte[]? now = Guarded(path, out _);
		if (now != null && SidAt(now, 4).SequenceEqual(SidAt(guard, 4)) && SameRights(now, guard))
		{
			return 0;
		}
		Own own = OwnOf(guard);
		return (own.Entries || own.Maker ? 0x40000 : 0) | (own.Mark == null || now != null && OwnOf(now).Mark is byte[] had && had.AsSpan().SequenceEqual(own.Mark) ? 0 : 0x80000);
	}

	// Who owns a key and who may do what with it, as Windows keeps it.
	internal static byte[]? Guarded(string path, out int error)
	{
		error = Open(path, 0x20000, out nint key);
		if (error != 0)
		{
			return null;
		}
		error = Guarded(key, out byte[] d, out int size);
		RegCloseKey(key);
		return error == 0 ? d.AsSpan(0, size).ToArray() : null;
	}

	// (7: its owner, its group and the entries; 16: the mark, which Windows keeps apart from them)
	private static int Guarded(nint key, out byte[] d, out int size)
	{
		size = 1024;
		d = new byte[size];
		int e = RegGetKeySecurity(key, 7 | 16, d, ref size);
		if (e == 122)
		{
			d = new byte[size];
			e = RegGetKeySecurity(key, 7 | 16, d, ref size);
		}
		return e;
	}

	// Owner and rights of a key, when something in them is its own.
	private static byte[]? GuardOf(nint key, out bool told)
	{
		told = Guarded(key, out byte[] d, out int size) == 0;
		if (!told || size < 20)
		{
			return null;
		}
		Own own = OwnOf(d);
		return own.Entries || own.Maker || own.Mark != null ? d.AsSpan(0, size).ToArray() : null;
	}

	private static int Mark(string path, byte[] guard, byte[] mark)
	{
		if (Guarded(path, out _) is byte[] now && OwnOf(now).Mark is byte[] had && had.AsSpan().SequenceEqual(mark))
		{
			return 0;
		}
		int e = Open(path, 0x80000, out nint key);
		if (e == 0)
		{
			e = RegSetKeySecurity(key, 16, guard);
			RegCloseKey(key);
		}
		return e;
	}

	// The keys below a key that was made anew were made before it had its rights again, and have those of the key above it. This gives them
	// what it hands down; RegSetKeySecurity does that for no key that is there already.
	private static unsafe void HandOn(string path, byte[] guard)
	{
		int e = Open(path, 0x60000 | 9, out nint key), at = BitConverter.ToInt32(guard, 16);
		if (e == 0)
		{
			fixed (byte* g = guard)
			{
				e = SetSecurityInfo(key, 4, 4u | ((guard[3] & 0x10) != 0 ? 0x80000000u : 0x20000000u), 0, 0, at == 0 ? 0 : (nint)(g + at), 0);
			}
			RegCloseKey(key);
		}
		if (e != 0)
		{
			Logger.Log("Reg: " + path + ": its rights were not handed on: " + e);
		}
	}

	private static int Protect(string path, byte[] guard)
	{
		if ((guard[3] & 4) != 0)
		{
			guard = (byte[])guard.Clone();
			guard[3] |= 1;   // (that part of it was handed down from above is only kept when it is asked for)
		}
		int e = Open(path, 0x40000 | 0x80000, out nint key);   // (the owner too, where that is allowed)
		if (e == 0)
		{
			e = RegSetKeySecurity(key, 5, guard);
			RegCloseKey(key);
		}
		if (e != 0 && (e = Open(path, 0x40000, out key)) == 0)
		{
			e = RegSetKeySecurity(key, 4, guard);
			RegCloseKey(key);
		}
		return e;
	}

	// ----- Windows

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int RegOpenKeyExW(nint key, string sub, int options, int rights, out nint opened);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int RegCreateKeyExW(nint key, string sub, int zero, string? kind, int options, int rights, nint security, out nint opened, out int what);

	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern int RegCloseKey(nint key);

	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern int RegGetKeySecurity(nint key, int what, byte[] to, ref int size);

	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern int RegSetKeySecurity(nint key, int what, byte[] to);

	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern int SetSecurityInfo(nint handle, int kind, uint what, nint owner, nint group, nint list, nint audit);

	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern unsafe int RegEnumKeyExW(nint key, int i, char* name, ref int length, nint zero, nint kind, nint kindLength, nint written);

	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern unsafe int RegEnumValueW(nint key, int i, char* name, ref int length, nint zero, out uint type, byte* data, ref int size);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern unsafe int RegQueryValueExW(nint key, string name, nint zero, out uint type, byte* data, ref int size);

	[DllImport("advapi32.dll", ExactSpelling = true)] private static extern int RegQueryInfoKeyW(nint key, nint kind, nint kindLength, nint zero, out int subs, out int longestSub, nint longestKind, out int values, out int longestName, out int longestData, nint security, out long written);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int RegSetValueExW(nint key, string name, int zero, uint type, byte[] data, int size);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int RegDeleteValueW(nint key, string name);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int RegDeleteKeyExW(nint key, string sub, int rights, int zero);

	[DllImport("ntdll.dll", ExactSpelling = true)] private static extern unsafe int NtQueryKey(nint key, int what, int* to, int size, out int needs);

	[DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int StrCmpLogicalW(string a, string b);
}
