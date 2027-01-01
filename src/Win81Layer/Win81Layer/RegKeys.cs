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

	internal static RegVal Of(string name, string s, uint type = Sz) => new RegVal(name, type, Encoding.Unicode.GetBytes(s + "\0"));

	internal static RegVal Of(string name, uint n) => new RegVal(name, Dword, BitConverter.GetBytes(n));

	internal static RegVal Of(string name, ulong n) => new RegVal(name, Qword, BitConverter.GetBytes(n));

	internal static RegVal Of(string name, IEnumerable<string> lines) => new RegVal(name, Multi, Encoding.Unicode.GetBytes(string.Concat(lines.Select(l => l + "\0")) + "\0"));
}

// A key with everything below it, held in memory.
internal sealed class RegBranch
{
	internal string Name;

	internal byte[]? Guard;   // who may do what with it, when that is its own and not simply what the key above hands down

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

	// The same keys, values and bytes, in whatever order Windows gives them.
	internal static bool Same(RegBranch? a, RegBranch? b)
	{
		if (a == null || b == null)
		{
			return a == b;
		}
		if (a.Values.Count != b.Values.Count || a.Subs.Count != b.Subs.Count)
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
		return a.Subs.All(s => subs.TryGetValue(s.Name, out RegBranch? other) && other.Name == s.Name && Same(s, other));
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

	internal const int Denied = 5, Gone = 2, NoMore = 259, MoreData = 234, DeletedKey = 1018, ChildVolatile = 1021;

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

	internal static int Open(string path, int rights, out nint key, bool link = false)
	{
		(nint root, string sub) = Split(path);
		key = 0;
		return root == 0 ? Gone : RegOpenKeyExW(root, sub, link ? 8 : 0, rights | 0x100, out key);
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
				return e == NoMore ? 0 : e;
			}
			names.Add(new string(name, 0, length));
		}
		return 0;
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

	internal static unsafe RegVal? Value(string path, string name, out int error)
	{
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
	internal static RegBranch? Branch(string path, List<string> unread, out int error, CancellationToken stop = default)
	{
		error = Open(path, 0x20009, out nint key, link: true);
		if (error == Denied)
		{
			error = Open(path, 9, out key, link: true);
		}
		if (error != 0)
		{
			return null;
		}
		RegBranch top = new RegBranch(NameOf(path));
		Branch(key, top, path, unread, stop);
		RegCloseKey(key);
		return top;
	}

	private static void Branch(nint key, RegBranch into, string path, List<string> unread, CancellationToken stop)
	{
		List<string> names = new List<string>();
		into.Guard = GuardOf(key);
		if ((Values(key, into.Values, stop) | Names(key, names, stop)) != 0)
		{
			unread.Add(path);
		}
		foreach (string name in names)
		{
			if (stop.IsCancellationRequested)
			{
				return;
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
			Branch(k, sub, path + "\\" + name, unread, stop);
			RegCloseKey(k);
		}
	}

	internal static bool HoldsLink(RegBranch b) => b.Values.Exists(v => v.Type == RegVal.Link) || b.Subs.Exists(HoldsLink);

	// ----- writing (only the journal calls these: everything that is changed has to be written down first)

	internal static int Set(string path, RegVal v)
	{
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
		int e = Open(path, 2, out nint key);
		if (e == 0)
		{
			e = RegDeleteValueW(key, name);
			RegCloseKey(key);
		}
		return e == Gone ? 0 : e;
	}

	internal static int Create(string path) => Create(path, out _);

	private static int Create(string path, out bool made)
	{
		made = false;
		(nint root, string sub) = Split(path);
		if (root == 0 || sub.Length == 0)
		{
			return root == 0 ? 87 : 0;
		}
		int e = RegCreateKeyExW(root, sub, 0, 0, 0, 0x20000 | 0x100, 0, out nint key, out int what);
		if (e == ChildVolatile)
		{
			e = RegCreateKeyExW(root, sub, 0, 0, 1, 0x20000 | 0x100, 0, out key, out what);
		}
		if (e == 0)
		{
			RegCloseKey(key);
			made = what == 1;
		}
		return e;
	}

	// The key and all below it. Stops at the first key that Windows does not let go.
	internal static int Delete(string path)
	{
		int e = Open(ParentOf(path), 9, out nint parent);
		if (e != 0)
		{
			return e;
		}
		e = Delete(parent, NameOf(path));
		RegCloseKey(parent);
		return e == Gone ? 0 : e;
	}

	private static int Delete(nint parent, string name)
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
			if (e == 0)
			{
				e = Delete(key, n);
			}
		}
		RegCloseKey(key);
		return e != 0 ? e : RegDeleteKeyExW(parent, name, 0x100, 0);
	}

	internal static int Rename(string path, string to)
	{
		int e = Open(ParentOf(path), 0x2001F, out nint parent);
		if (e != 0)
		{
			return e;
		}
		string from = NameOf(path);
		if (from.Equals(to, StringComparison.OrdinalIgnoreCase))
		{
			string between = to + " " + Guid.NewGuid().ToString("N").Substring(0, 8);   // (Windows does not change only the size of letters)
			e = RegRenameKey(parent, from, between);
			from = e == 0 ? between : from;
		}
		e = e != 0 ? e : RegRenameKey(parent, from, to);
		RegCloseKey(parent);
		return e;
	}

	// Makes the key and all below it as this branch is, touching only what is different.
	internal static int Become(string path, RegBranch wanted)
	{
		List<(string Path, byte[] Guard, bool Made)> guards = new List<(string, byte[], bool)>();
		int e = Become(path, wanted, guards);
		// (when all keys are there: rights that do not let us make keys would stand in the way before. The outer ones first, because they
		// hand theirs on, and what a key below has of its own comes after that)
		foreach ((string at, byte[] guard, bool made) in guards)
		{
			if (e == 0)
			{
				if (made)
				{
					HandOn(at, guard);
				}
				e = Protect(at, guard);
			}
		}
		return e;
	}

	private static int Become(string path, RegBranch wanted, List<(string, byte[], bool)> guards)
	{
		int e = Create(path, out bool made);
		if (e != 0)
		{
			return e;
		}
		if (wanted.Guard != null)
		{
			guards.Add((path, wanted.Guard, made));
		}
		List<RegVal> has = Values(path, out e);
		if (e != 0)
		{
			return e;
		}
		foreach (RegVal v in has)
		{
			RegVal? w = wanted.Value(v.Name);
			if ((w == null || w.Name != v.Name) && (e = Unset(path, v.Name)) != 0)
			{
				return e;
			}
		}
		foreach (RegVal v in wanted.Values)
		{
			RegVal? h = has.Find(x => x.Name == v.Name);
			if (!v.Same(h) && (e = Set(path, v)) != 0)
			{
				return e;
			}
		}
		foreach (string name in Names(path, out e))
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
			e = Become(path + "\\" + s.Name, s, guards);
		}
		return e;
	}

	// Owner and rights of a key, when they are its own: closed to what the key above hands down, or with an entry that did not come from there.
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

	private static int Guarded(nint key, out byte[] d, out int size)
	{
		size = 1024;
		d = new byte[size];
		int e = RegGetKeySecurity(key, 7, d, ref size);
		if (e == 122)
		{
			d = new byte[size];
			e = RegGetKeySecurity(key, 7, d, ref size);
		}
		return e;
	}

	private static byte[]? GuardOf(nint key)
	{
		if (Guarded(key, out byte[] d, out int size) != 0 || size < 20 || (d[2] & 4) == 0)
		{
			return null;
		}
		int at = BitConverter.ToInt32(d, 16);
		bool own = (d[3] & 0x10) != 0 || at == 0;
		if (!own && at + 8 <= size)
		{
			int count = BitConverter.ToUInt16(d, at + 4);
			at += 8;
			for (int i = 0; i < count && at + 4 <= size && !own; i++)
			{
				own = (d[at + 1] & 0x10) == 0;
				at += BitConverter.ToUInt16(d, at + 2);
			}
		}
		return own ? d.AsSpan(0, size).ToArray() : null;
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

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int RegCreateKeyExW(nint key, string sub, int zero, nint kind, int options, int rights, nint security, out nint opened, out int what);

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

	private static int RegRenameKey(nint key, string sub, string name) => 50;   // (the one of Windows stopped the whole PC with a blue screen on 2027-01-01: never again)

	[DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int StrCmpLogicalW(string a, string b);
}
