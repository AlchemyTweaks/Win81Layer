#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace Win81Layer;

internal enum PolPart : byte { Decimal, LongDecimal, Text, MultiText, Boolean, Enum, List }

internal enum PolFit : byte { Unknown, Yes, No }

// What a policy writes into one value: a number, a text, or that the value has to go.
internal sealed class PolWrite
{
	internal byte Kind;   // 0: away, 1: 32 bits, 2: 64 bits, 3: text

	internal ulong Number;

	internal string Text = "";

	// The value as the policy editor of Windows writes it. One that has to go is written as a mark with one space in it.
	internal RegVal Of(string name) => Kind switch { 0 => RegVal.Of(PolRules.Del + name, " "), 1 => RegVal.Of(name, (uint)Number), 2 => RegVal.Of(name, Number), _ => RegVal.Of(name, Text) };
}

internal sealed record PolSet(string Key, string Name, PolWrite Value);

internal sealed record PolItem(string Title, PolWrite Value, PolSet[] Also);

// One option of a policy, and how it is shown.
internal sealed class PolElement
{
	internal PolPart Kind;

	internal string Id = "", Key = "", Name = "";   // (Key is empty when it is that of the policy)

	internal bool Required, Expandable, Soft, AsText, Additive, Explicit;

	internal string? Prefix;   // lists: what the numbers of the values begin with; null: the data is the name too

	internal ulong Min, Max;

	internal int MaxLength;

	internal PolWrite? On, Off;

	internal PolSet[] OnList = Array.Empty<PolSet>(), OffList = Array.Empty<PolSet>();

	internal PolItem[] Items = Array.Empty<PolItem>();

	internal string Label = "", Default = "";

	internal bool HasDefault;
}

internal sealed class PolCategory
{
	internal string Id = "", Title = "", Parent = "";

	internal PolCategory? Up;

	internal readonly List<PolCategory> Kids = new List<PolCategory>();

	internal readonly List<Policy> Own = new List<Policy>();

	internal string Path => Up == null ? Title : Up.Path + "  ›  " + Title;
}

internal sealed class Policy
{
	internal string Id = "", Name = "", File = "", Title = "", Explain = "", Key = "", ValueName = "", Category = "", Supported = "", Extension = "";   // (Extension: parts of Windows that have to hear of it, with ; between)

	internal bool Machine, User;

	internal PolWrite? On, Off;

	internal PolSet[] OnList = Array.Empty<PolSet>(), OffList = Array.Empty<PolSet>();

	internal PolElement[] Elements = Array.Empty<PolElement>();

	internal string[] Shown = Array.Empty<string>();   // the page of options from top to bottom: "#" + number of an element, or a text

	internal PolCategory? In;

	internal PolFit Fit;
}

// All policies that the files of this PC describe.
internal sealed class PolBook
{
	internal readonly List<Policy> Policies = new List<Policy>();

	internal readonly Dictionary<string, PolCategory> Categories = new Dictionary<string, PolCategory>(StringComparer.OrdinalIgnoreCase);

	internal readonly List<PolCategory> Tops = new List<PolCategory>();

	internal readonly List<string> Skipped = new List<string>();   // files that could not be read, and why

	internal int Files;

	internal bool FromCache;

	internal double Took;   // ms

	private Dictionary<string, Policy>? _ids;

	internal Policy? Find(string id) => (_ids ??= Policies.GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase)).GetValueOrDefault(id);

	// Puts the policies into their categories and the categories into each other.
	private void Tie()
	{
		PolCategory? rest = null;
		foreach (PolCategory c in Categories.Values)
		{
			c.Up = c.Parent.Length > 0 && Categories.TryGetValue(c.Parent, out PolCategory? up) && up != c ? up : null;
		}
		foreach (PolCategory c in Categories.Values)
		{
			// (a ring of categories would never end: it is cut)
			HashSet<PolCategory> seen = new HashSet<PolCategory>();
			for (PolCategory? p = c; p != null; p = p.Up)
			{
				if (!seen.Add(p))
				{
					c.Up = null;
					break;
				}
			}
		}
		foreach (PolCategory c in Categories.Values)
		{
			(c.Up?.Kids ?? Tops).Add(c);
		}
		foreach (Policy p in Policies)
		{
			if (!Categories.TryGetValue(p.Category, out PolCategory? c))
			{
				if (rest == null)
				{
					Tops.Add(rest = new PolCategory { Title = "Without a category" });
				}
				c = rest;
			}
			c.Own.Add(p);
			p.In = c;
		}
		foreach (PolCategory c in Categories.Values)
		{
			c.Kids.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase));
		}
		Tops.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase));
	}

	// ----- reading

	internal static string Definitions => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "PolicyDefinitions");

	internal static string? QaFolder;

	internal static string Folder => QaFolder ?? (AppsKept.Qa ? throw new InvalidOperationException("a test needs a folder of its own") : Path.Combine(AppsKept.Folder, "policies"));

	private const int Format = 5;   // (another number when the code below writes something else)

	// The files of this language first, then those of the same language elsewhere, then English.
	private static List<string> Languages(string folder, string wanted)
	{
		List<string> has = Directory.EnumerateDirectories(folder).Select(d => Path.GetFileName(d)!).ToList(), all = new List<string>();
		string two = wanted.Split('-')[0];
		all.AddRange(has.Where(l => l.Equals(wanted, StringComparison.OrdinalIgnoreCase)));
		all.AddRange(has.Where(l => l.Split('-')[0].Equals(two, StringComparison.OrdinalIgnoreCase)));
		all.AddRange(has.Where(l => l.Equals("en-US", StringComparison.OrdinalIgnoreCase)));
		all.AddRange(has.Where(l => l.StartsWith("en", StringComparison.OrdinalIgnoreCase)));
		return all.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
	}

	internal static PolBook Load(string? folder = null, string? language = null, bool cache = true)
	{
		Stopwatch sw = Stopwatch.StartNew();
		folder ??= Definitions;
		PolBook b = new PolBook();
		if (!Directory.Exists(folder))
		{
			b.Skipped.Add("There is no folder " + folder);
			return b;
		}
		List<string> languages = Languages(folder, language ?? CultureInfo.CurrentUICulture.Name);
		List<FileInfo> files = new DirectoryInfo(folder).EnumerateFiles("*.admx").ToList();
		StringBuilder key = new StringBuilder("format " + Format + "|" + Build + "|" + Edition + "|" + folder + "|" + string.Join(",", languages));
		foreach (FileInfo f in files.Concat(languages.SelectMany(l => new DirectoryInfo(Path.Combine(folder, l)).EnumerateFiles("*.adml"))))
		{
			key.Append('|').Append(f.Name).Append(':').Append(f.Length).Append(':').Append(f.LastWriteTimeUtc.Ticks);
		}
		string kept = "", id = key.ToString();
		if (cache)
		{
			kept = Path.Combine(Folder, "definitions.bin");
			try
			{
				if (File.Exists(kept) && b.Read(kept, id))
				{
					(b.FromCache, b.Took) = (true, sw.Elapsed.TotalMilliseconds);
					return b;
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or OverflowException)
			{
				Logger.Log("Pol: the kept definitions are read again: " + ex.Message);
			}
			b = new PolBook();
		}
		Part[] parts = new Part[files.Count];
		Parallel.For(0, files.Count, i => parts[i] = Parse(files[i], folder, languages));
		b.Files = files.Count;
		Dictionary<string, string> supported = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (Part p in parts)
		{
			if (p.Error != null)
			{
				b.Skipped.Add(p.File + ": " + p.Error);
				continue;
			}
			foreach (PolCategory c in p.Categories)
			{
				b.Categories.TryAdd(c.Id, c);
			}
			foreach ((string name, string text) in p.Supported)
			{
				supported.TryAdd(name, text);
			}
			foreach (Policy one in p.Policies)
			{
				one.Id = ids.Add(one.Id) ? one.Id : one.Id + "@" + one.File;
				b.Policies.Add(one);
			}
		}
		foreach (Policy p in b.Policies)
		{
			p.Supported = supported.GetValueOrDefault(p.Supported, "");
			p.Fit = Fits(p.Supported, Build, Edition);
		}
		if (cache)
		{
			try
			{
				b.Write(kept, id);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				Logger.Log("Pol: the definitions could not be kept: " + ex.Message);
			}
		}
		b.Tie();
		b.Took = sw.Elapsed.TotalMilliseconds;
		return b;
	}

	private sealed class Part
	{
		internal string File = "";

		internal string? Error;

		internal readonly List<PolCategory> Categories = new List<PolCategory>();

		internal readonly List<(string, string)> Supported = new List<(string, string)>();

		internal readonly List<Policy> Policies = new List<Policy>();
	}

	private static readonly XmlReaderSettings Plain = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true };

	private static XElement Open(string file)
	{
		using XmlReader r = XmlReader.Create(file, Plain);
		return XElement.Load(r);
	}

	private static string A(XElement e, string name) => e.Attribute(name)?.Value ?? e.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value ?? "";

	private static IEnumerable<XElement> All(XElement? e, string name) => e?.Elements().Where(x => x.Name.LocalName == name) ?? Enumerable.Empty<XElement>();

	private static XElement? One(XElement? e, string name) => All(e, name).FirstOrDefault();

	private static bool Yes(XElement e, string name) => A(e, name) is "true" or "1";

	private static Part Parse(FileInfo file, string folder, List<string> languages)
	{
		Part part = new Part { File = Path.GetFileNameWithoutExtension(file.Name) };
		try
		{
			XElement root = Open(file.FullName);
			Dictionary<string, string> strings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			Dictionary<string, XElement> pages = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
			bool words = false;
			string? wrong = null;
			foreach (string l in languages)
			{
				string adml = Path.Combine(folder, l, part.File + ".adml");
				if (!File.Exists(adml))
				{
					continue;
				}
				try
				{
					XElement? resources = One(Open(adml), "resources");
					foreach (XElement s in All(One(resources, "stringTable"), "string"))
					{
						strings.TryAdd(A(s, "id"), s.Value);
					}
					foreach (XElement s in All(One(resources, "presentationTable"), "presentation"))
					{
						pages.TryAdd(A(s, "id"), s);
					}
					words = true;
					break;
				}
				catch (XmlException ex)
				{
					wrong = ex.Message;   // (the next language then)
				}
			}
			if (!words)
			{
				part.Error = wrong ?? "its texts are missing";
				return part;
			}
			XElement? spaces = One(root, "policyNamespaces");
			XElement? target = One(spaces, "target");
			string own = target == null ? part.File : A(target, "namespace");
			Dictionary<string, string> prefixes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			foreach (XElement u in spaces?.Elements() ?? Enumerable.Empty<XElement>())
			{
				prefixes[A(u, "prefix")] = A(u, "namespace");
			}
			string Ref(string r) => r.Length == 0 ? "" : r.IndexOf(':') is int c && c > 0 ? prefixes.GetValueOrDefault(r.Substring(0, c), r.Substring(0, c)) + ":" + r.Substring(c + 1) : own + ":" + r;
			string Words(string s) => s.StartsWith("$(string.", StringComparison.Ordinal) && s.EndsWith(')') ? strings.TryGetValue(s.Substring(9, s.Length - 10).Trim(), out string? t) ? t : s.Substring(9, s.Length - 10) : s;
			string Title(string s) => Words(s).Trim().Replace("\r", "").Replace('\n', ' ');

			foreach (XElement d in All(One(One(root, "supportedOn"), "definitions"), "definition"))
			{
				part.Supported.Add((own + ":" + A(d, "name"), Title(A(d, "displayName"))));
			}
			foreach (XElement c in All(One(root, "categories"), "category"))
			{
				part.Categories.Add(new PolCategory { Id = own + ":" + A(c, "name"), Title = Title(A(c, "displayName")), Parent = One(c, "parentCategory") is XElement up ? Ref(A(up, "ref")) : "" });
			}
			foreach (XElement p in All(One(root, "policies"), "policy"))
			{
				part.Policies.Add(Read(p, part.File, own, Ref, Words, Title, pages));
			}
		}
		catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException or FormatException or ArgumentException or NotSupportedException)
		{
			part.Error = ex.Message;
		}
		return part;
	}

	private static Policy Read(XElement e, string file, string own, Func<string, string> Ref, Func<string, string> Words, Func<string, string> Title, Dictionary<string, XElement> pages)
	{
		string side = A(e, "class");
		Policy p = new Policy
		{
			Id = own + ":" + A(e, "name"), Name = A(e, "name"), File = file, Title = Title(A(e, "displayName")), Explain = Paragraphs(Words(A(e, "explainText"))), Key = A(e, "key").Trim('\\'), ValueName = A(e, "valueName"), Extension = A(e, "clientExtension"),
			Machine = side is "Machine" or "Both", User = side is "User" or "Both", Category = One(e, "parentCategory") is XElement c ? Ref(A(c, "ref")) : "", Supported = One(e, "supportedOn") is XElement s ? Ref(A(s, "ref")) : "",
			On = Value(One(e, "enabledValue")), Off = Value(One(e, "disabledValue"))
		};
		p.OnList = List(One(e, "enabledList"), p.Key);
		p.OffList = List(One(e, "disabledList"), p.Key);
		List<PolElement> elements = new List<PolElement>();
		foreach (XElement x in One(e, "elements")?.Elements() ?? Enumerable.Empty<XElement>())
		{
			PolPart? kind = x.Name.LocalName switch { "decimal" => PolPart.Decimal, "longDecimal" => PolPart.LongDecimal, "text" => PolPart.Text, "multiText" => PolPart.MultiText, "boolean" => PolPart.Boolean, "enum" => PolPart.Enum, "list" => PolPart.List, _ => null };
			if (kind == null)
			{
				continue;
			}
			PolElement o = new PolElement
			{
				Kind = kind.Value, Id = A(x, "id"), Key = A(x, "key").Trim('\\'), Name = A(x, "valueName"), Required = Yes(x, "required"), Expandable = Yes(x, "expandable"), Soft = Yes(x, "soft"), AsText = Yes(x, "storeAsText"), Additive = Yes(x, "additive"), Explicit = Yes(x, "explicitValue"),
				Prefix = x.Attribute("valuePrefix")?.Value, Min = Number(A(x, "minValue"), 0UL), Max = Number(A(x, "maxValue"), 9999UL), MaxLength = (int)Number(A(x, "maxLength"), 0UL),
				On = Value(One(x, "trueValue")), Off = Value(One(x, "falseValue"))
			};
			string key = o.Key.Length > 0 ? o.Key : p.Key;
			o.OnList = List(One(x, "trueList"), key);
			o.OffList = List(One(x, "falseList"), key);
			o.Items = All(x, "item").Select(i => new PolItem(Title(A(i, "displayName")), Value(One(i, "value")) ?? new PolWrite(), List(One(i, "valueList"), key))).ToArray();
			elements.Add(o);
		}
		p.Elements = elements.ToArray();
		p.Extension = string.Join(';', (One(e, "elements")?.Elements().Select(x => A(x, "clientExtension")) ?? Enumerable.Empty<string>()).Prepend(p.Extension).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase));
		string page = A(e, "presentation");
		List<string> shown = new List<string>();
		if (page.StartsWith("$(presentation.", StringComparison.Ordinal) && pages.TryGetValue(page.Substring(15).TrimEnd(')').Trim(), out XElement? look))
		{
			foreach (XElement x in look.Elements())
			{
				string what = x.Name.LocalName;
				if (what == "text")
				{
					string t = Paragraphs(x.Value);
					if (t.Length > 0)
					{
						shown.Add(t);
					}
					continue;
				}
				int at = elements.FindIndex(o => o.Id.Equals(A(x, "refId"), StringComparison.OrdinalIgnoreCase));
				if (at < 0 || shown.Contains("#" + at))
				{
					continue;
				}
				PolElement o = elements[at];
				o.Label = Line(One(x, "label")?.Value ?? (x.HasElements ? "" : x.Value));
				XAttribute? had = x.Attributes().FirstOrDefault(a => a.Name.LocalName.ToLowerInvariant() is "defaultvalue" or "defaultitem" or "defaultchecked");
				string? given = had?.Value ?? One(x, "defaultValue")?.Value ?? One(x, "default")?.Value;
				(o.Default, o.HasDefault) = (given?.Trim() ?? "", given != null);
				shown.Add("#" + at);
			}
		}
		// (an option that the page forgets is shown all the same, or nobody would know what is written)
		shown.AddRange(Enumerable.Range(0, elements.Count).Select(i => "#" + i).Where(i => !shown.Contains(i)));
		p.Shown = shown.ToArray();
		return p;
	}

	private static string Line(string s) => Regex.Replace(s, @"\s+", " ").Trim();

	// Without the indentation of the file, and with one empty line at most between paragraphs.
	private static string Paragraphs(string s)
	{
		string[] lines = s.Replace("\r", "").Replace("\\n", "\n").Split('\n');
		StringBuilder b = new StringBuilder(s.Length);
		int empty = 1;
		foreach (string l in lines)
		{
			string t = l.Trim();
			if (t.Length == 0)
			{
				empty++;
				continue;
			}
			b.Append(b.Length == 0 ? "" : empty > 0 ? "\n\n" : "\n").Append(t);
			empty = 0;
		}
		return b.ToString();
	}

	private static ulong Number(string s, ulong other) => ulong.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong n) ? n : long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l) ? unchecked((uint)l) : other;

	private static PolWrite? Value(XElement? e)
	{
		if (e == null || e.Elements().FirstOrDefault() is not XElement x)
		{
			return null;
		}
		return x.Name.LocalName switch
		{
			"delete" => new PolWrite(),
			"decimal" => new PolWrite { Kind = 1, Number = Number(A(x, "value"), 0UL) },
			"longDecimal" => new PolWrite { Kind = 2, Number = Number(A(x, "value"), 0UL) },
			_ => new PolWrite { Kind = 3, Text = x.Value }
		};
	}

	private static PolSet[] List(XElement? e, string key)
	{
		if (e == null)
		{
			return Array.Empty<PolSet>();
		}
		string usual = A(e, "defaultKey") is { Length: > 0 } d ? d.Trim('\\') : key;
		return All(e, "item").Select(i => new PolSet(A(i, "key") is { Length: > 0 } k ? k.Trim('\\') : usual, A(i, "valueName"), Value(One(i, "value")) ?? new PolWrite())).ToArray();
	}

	// ----- which Windows it is for

	internal static int Build => Environment.OSVersion.Version.Build;

	private static string? _edition;

	internal static string Edition => _edition ??= RegKeys.Value(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "EditionID", out _) is RegVal v ? RegText.Str(v.Data) : "";

	private static readonly (string Name, int Ten, int Eleven)[] Versions =
	{
		("1507", 10240, 0), ("1511", 10586, 0), ("1607", 14393, 0), ("1703", 15063, 0), ("1709", 16299, 0), ("1803", 17134, 0), ("1809", 17763, 0), ("1903", 18362, 0), ("1909", 18363, 0), ("2004", 19041, 0), ("20h2", 19042, 0), ("21h1", 19043, 0),
		("21h2", 19044, 22000), ("22h2", 19045, 22621), ("23h2", 0, 22631), ("24h2", 0, 26100), ("25h2", 0, 26200)
	};

	// The sentence that Windows shows, read as far as it can be read. What is not certain stays unknown and is never hidden.
	internal static PolFit Fits(string text, int build, string edition)
	{
		string s = Line(text.Replace('\u00A0', ' ').Replace("\u200b", "")).ToLowerInvariant();
		if (s.Length == 0 || s.Contains("computers with") || s.Contains("installer") || s.Contains("media player") || s.Contains("netmeeting"))
		{
			return PolFit.Unknown;
		}
		if (s.Contains("not supported on windows 10"))
		{
			return PolFit.No;
		}
		if (s.Contains("internet explorer"))
		{
			return (s.StartsWith("only ", StringComparison.Ordinal) || Regex.IsMatch(s, @"^internet explorer \d+\.0 to ")) && !s.Contains("11") ? PolFit.No : PolFit.Unknown;
		}
		if (Regex.IsMatch(s, @"\b(enterprise|education)\b") && !Regex.IsMatch(s, @"\b(pro|professional|server)\b") && edition.Length > 0 && !Regex.IsMatch(edition, "Enterprise|Education", RegexOptions.IgnoreCase) && Regex.IsMatch(s, "windows 1[01]"))
		{
			return PolFit.No;
		}
		// the newest Windows that the sentence ends with, when it has an end
		Match end = Regex.Match(s, @"(?: through | up to )(.*)$");
		if (end.Success)
		{
			int last = Newest(end.Groups[1].Value, upper: true);
			return last == 0 ? PolFit.Unknown : build > last ? PolFit.No : PolFit.Unknown;
		}
		bool open = s.StartsWith("at least", StringComparison.Ordinal) || s.Contains("or later") || s.Contains("and later");
		int first = Oldest(s);
		if (open && !s.Contains(" only"))
		{
			return first == 0 ? PolFit.Unknown : build >= first ? PolFit.Yes : PolFit.No;
		}
		if (s.Contains("windows 11"))
		{
			return PolFit.Yes;
		}
		return s.Contains("windows 10") || first == 0 && !s.Contains("server") ? PolFit.Unknown : build >= 10240 ? PolFit.No : PolFit.Unknown;
	}

	private static IEnumerable<int> Named(string s, bool upper)
	{
		foreach (Match m in Regex.Matches(s, @"(?<!server )windows (11|10|8\.1|8|7|vista|xp|2000|rt)(?:,? ver[st]ion (\w+))?"))
		{
			string w = m.Groups[1].Value, v = m.Groups[2].Value;
			(string Name, int Ten, int Eleven) known = Versions.FirstOrDefault(x => x.Name == v);
			yield return w switch
			{
				"11" => known.Eleven > 0 ? known.Eleven : upper ? int.MaxValue : 22000,
				"10" => v.Length == 0 ? upper ? 19045 : 10240 : known.Ten > 0 ? known.Ten : 10240,
				"8.1" or "rt" => 9600,
				"8" => 9200,
				"7" => 7601,
				"vista" => 6002,
				"xp" => 2600,
				_ => 2195
			};
		}
	}

	private static int Oldest(string s) => Named(s, upper: false).DefaultIfEmpty(0).Min();

	private static int Newest(string s, bool upper) => Named(s, upper).DefaultIfEmpty(s.Contains("server 2008") || s.Contains("server 2003") ? 7601 : 0).Max();

	// ----- the kept file

	private void Write(string file, string id)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(file)!);
		using (FileStream f = new FileStream(file + ".part", FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
		{
			using BinaryWriter w = new BinaryWriter(f, Encoding.UTF8, leaveOpen: true);
			w.Write(id);
			w.Write(Files);
			Texts(w, Skipped.ToArray());
			w.Write(Categories.Count);
			foreach (PolCategory c in Categories.Values)
			{
				w.Write(c.Id);
				w.Write(c.Title);
				w.Write(c.Parent);
			}
			w.Write(Policies.Count);
			foreach (Policy p in Policies)
			{
				foreach (string s in new[] { p.Id, p.Name, p.File, p.Title, p.Explain, p.Key, p.ValueName, p.Category, p.Supported, p.Extension })
				{
					w.Write(s);
				}
				w.Write(p.Machine);
				w.Write(p.User);
				w.Write((byte)p.Fit);
				One(w, p.On);
				One(w, p.Off);
				Sets(w, p.OnList);
				Sets(w, p.OffList);
				Texts(w, p.Shown);
				w.Write((ushort)p.Elements.Length);
				foreach (PolElement e in p.Elements)
				{
					w.Write((byte)e.Kind);
					w.Write(e.Id);
					w.Write(e.Key);
					w.Write(e.Name);
					w.Write((byte)((e.Required ? 1 : 0) | (e.Expandable ? 2 : 0) | (e.Soft ? 4 : 0) | (e.AsText ? 8 : 0) | (e.Additive ? 16 : 0) | (e.Explicit ? 32 : 0) | (e.HasDefault ? 64 : 0) | (e.Prefix != null ? 128 : 0)));
					w.Write(e.Prefix ?? "");
					w.Write(e.Min);
					w.Write(e.Max);
					w.Write(e.MaxLength);
					One(w, e.On);
					One(w, e.Off);
					Sets(w, e.OnList);
					Sets(w, e.OffList);
					w.Write(e.Label);
					w.Write(e.Default);
					w.Write((ushort)e.Items.Length);
					foreach (PolItem i in e.Items)
					{
						w.Write(i.Title);
						One(w, i.Value);
						Sets(w, i.Also);
					}
				}
			}
			w.Write("end");
			w.Flush();
			f.Flush(true);
		}
		File.Move(file + ".part", file, true);
	}

	private bool Read(string file, string id)
	{
		using BinaryReader r = new BinaryReader(new MemoryStream(File.ReadAllBytes(file)), Encoding.UTF8);
		if (r.ReadString() != id)
		{
			return false;
		}
		Files = r.ReadInt32();
		Skipped.AddRange(Texts(r));
		for (int n = r.ReadInt32(); n > 0; n--)
		{
			PolCategory c = new PolCategory { Id = r.ReadString(), Title = r.ReadString(), Parent = r.ReadString() };
			Categories[c.Id] = c;
		}
		for (int n = r.ReadInt32(); n > 0; n--)
		{
			Policy p = new Policy { Id = r.ReadString(), Name = r.ReadString(), File = r.ReadString(), Title = r.ReadString(), Explain = r.ReadString(), Key = r.ReadString(), ValueName = r.ReadString(), Category = r.ReadString(), Supported = r.ReadString(), Extension = r.ReadString(), Machine = r.ReadBoolean(), User = r.ReadBoolean(), Fit = (PolFit)r.ReadByte(), On = One(r), Off = One(r), OnList = Sets(r), OffList = Sets(r), Shown = Texts(r) };
			p.Elements = new PolElement[r.ReadUInt16()];
			for (int i = 0; i < p.Elements.Length; i++)
			{
				PolElement e = p.Elements[i] = new PolElement { Kind = (PolPart)r.ReadByte(), Id = r.ReadString(), Key = r.ReadString(), Name = r.ReadString() };
				byte b = r.ReadByte();
				(e.Required, e.Expandable, e.Soft, e.AsText, e.Additive, e.Explicit, e.HasDefault) = ((b & 1) != 0, (b & 2) != 0, (b & 4) != 0, (b & 8) != 0, (b & 16) != 0, (b & 32) != 0, (b & 64) != 0);
				string prefix = r.ReadString();
				e.Prefix = (b & 128) != 0 ? prefix : null;
				(e.Min, e.Max, e.MaxLength) = (r.ReadUInt64(), r.ReadUInt64(), r.ReadInt32());
				(e.On, e.Off) = (One(r), One(r));
				(e.OnList, e.OffList) = (Sets(r), Sets(r));
				(e.Label, e.Default) = (r.ReadString(), r.ReadString());
				e.Items = new PolItem[r.ReadUInt16()];
				for (int k = 0; k < e.Items.Length; k++)
				{
					e.Items[k] = new PolItem(r.ReadString(), One(r)!, Sets(r));
				}
			}
			Policies.Add(p);
		}
		if (r.ReadString() != "end")
		{
			return false;
		}
		Tie();
		return true;
	}

	private static void Texts(BinaryWriter w, string[] all)
	{
		w.Write((ushort)all.Length);
		Array.ForEach(all, w.Write);
	}

	private static string[] Texts(BinaryReader r)
	{
		string[] all = new string[r.ReadUInt16()];
		for (int i = 0; i < all.Length; i++)
		{
			all[i] = r.ReadString();
		}
		return all;
	}

	private static void One(BinaryWriter w, PolWrite? v)
	{
		w.Write((byte)(v == null ? 9 : v.Kind));
		if (v is { Kind: 1 or 2 })
		{
			w.Write(v.Number);
		}
		else if (v is { Kind: 3 })
		{
			w.Write(v.Text);
		}
	}

	private static PolWrite? One(BinaryReader r) => r.ReadByte() switch { 9 => null, 0 => new PolWrite(), 1 => new PolWrite { Kind = 1, Number = r.ReadUInt64() }, 2 => new PolWrite { Kind = 2, Number = r.ReadUInt64() }, _ => new PolWrite { Kind = 3, Text = r.ReadString() } };

	private static void Sets(BinaryWriter w, PolSet[] all)
	{
		w.Write((ushort)all.Length);
		foreach (PolSet s in all)
		{
			w.Write(s.Key);
			w.Write(s.Name);
			One(w, s.Value);
		}
	}

	private static PolSet[] Sets(BinaryReader r)
	{
		int n = r.ReadUInt16();
		if (n == 0)
		{
			return Array.Empty<PolSet>();
		}
		PolSet[] all = new PolSet[n];
		for (int i = 0; i < n; i++)
		{
			all[i] = new PolSet(r.ReadString(), r.ReadString(), One(r)!);
		}
		return all;
	}
}
