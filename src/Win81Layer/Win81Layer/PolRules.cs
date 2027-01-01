#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Win81Layer;

internal enum PolState : byte { NotConfigured, Enabled, Disabled }

// What somebody has chosen for a policy. An option is a number (ulong), a text, lines (string[]), a tick (bool), the number of an
// item (int) or pairs of name and value; one that has no choice is missing.
internal sealed class PolChoice
{
	internal PolState State;

	internal readonly Dictionary<string, object> Options = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

	internal PolChoice Copy()
	{
		PolChoice c = new PolChoice { State = State };
		foreach ((string k, object v) in Options)
		{
			c.Options[k] = v;
		}
		return c;
	}

	internal bool Same(PolChoice o) => State == o.State && (State != PolState.Enabled || Options.Count == o.Options.Count && Options.All(p => o.Options.TryGetValue(p.Key, out object? v) && Alike(p.Value, v)));

	private static bool Alike(object a, object b) => a is string[] x && b is string[] y ? x.SequenceEqual(y) : a is List<(string, string)> p && b is List<(string, string)> q ? p.SequenceEqual(q) : a.Equals(b);
}

// One value of a key below HKLM or HKCU as a policy object holds it. A name that begins with ** is a mark for Windows.
internal readonly record struct PolEntry(string Key, RegVal Value);

// One value before and after. Null: not there.
internal sealed record PolPatch(bool Machine, string Key, string Name, RegVal? Was, RegVal? Is);

// Where the values of policies are looked up.
internal abstract class PolView
{
	internal abstract RegVal? Get(string key, string name);

	internal abstract IReadOnlyList<RegVal> All(string key);

	internal abstract bool Marks { get; }   // whether marks for deleting are there to be seen (not in the registry itself)
}

// Values in memory: those of a policy file, or those of a test.
internal sealed class PolTable : PolView
{
	internal readonly Dictionary<string, List<RegVal>> Keys = new Dictionary<string, List<RegVal>>(StringComparer.OrdinalIgnoreCase);

	internal bool Plain;   // stands for a registry, which holds no marks

	internal override bool Marks => !Plain;

	internal override RegVal? Get(string key, string name) => Keys.TryGetValue(key, out List<RegVal>? all) ? all.Find(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) : null;

	internal override IReadOnlyList<RegVal> All(string key) => Keys.TryGetValue(key, out List<RegVal>? all) ? all : Array.Empty<RegVal>();

	internal void Put(string key, string name, RegVal? v)
	{
		if (!Keys.TryGetValue(key, out List<RegVal>? all))
		{
			if (v == null)
			{
				return;
			}
			Keys[key] = all = new List<RegVal>();
		}
		int at = all.FindIndex(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
		if (v == null)
		{
			if (at >= 0)
			{
				all.RemoveAt(at);
			}
			if (all.Count == 0)
			{
				Keys.Remove(key);
			}
		}
		else if (at >= 0)
		{
			all[at] = v;
		}
		else
		{
			all.Add(v);
		}
	}

	internal int Count => Keys.Values.Sum(k => k.Count);
}

// The registry itself. Each key is read once.
internal sealed class PolRegistry : PolView
{
	private readonly string _root;

	private readonly Dictionary<string, List<RegVal>> _read = new Dictionary<string, List<RegVal>>(StringComparer.OrdinalIgnoreCase);

	internal PolRegistry(bool machine) => _root = Root(machine);

	internal static string Root(bool machine) => machine ? "HKEY_LOCAL_MACHINE\\" : "HKEY_CURRENT_USER\\";

	internal override bool Marks => false;

	internal override IReadOnlyList<RegVal> All(string key)
	{
		if (!_read.TryGetValue(key, out List<RegVal>? all))
		{
			_read[key] = all = RegKeys.Values(_root + key, out _);
		}
		return all;
	}

	internal override RegVal? Get(string key, string name) => ((List<RegVal>)All(key)).Find(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}

// How a policy turns into values and back, as the policy editor of Windows does it.
internal static class PolRules
{
	internal const string Del = "**del.", AllGone = "**delvals.", Softly = "**soft.";

	private static string KeyOf(Policy p, PolElement e) => e.Key.Length > 0 ? e.Key : p.Key;

	// ----- writing

	// The values that stand for this choice. Not configured: none.
	internal static List<PolEntry> Wanted(Policy p, PolChoice c)
	{
		List<PolEntry> all = new List<PolEntry>();
		void Put(string key, RegVal v)
		{
			if (key.Length == 0)
			{
				return;
			}
			// (a value and the mark that deletes it never stand side by side: the last one counts)
			string plain = Plain(v.Name);
			if (v.Name != AllGone)
			{
				all.RemoveAll(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase) && x.Value.Name != AllGone && Plain(x.Value.Name).Equals(plain, StringComparison.OrdinalIgnoreCase));
			}
			else if (all.Exists(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase) && x.Value.Name == AllGone))
			{
				return;
			}
			all.Add(new PolEntry(key, v));
		}
		void Sets(PolSet[] list) => Array.ForEach(list, s => Put(s.Key, s.Value.Of(s.Name)));
		if (c.State == PolState.NotConfigured)
		{
			return all;
		}
		bool on = c.State == PolState.Enabled;
		if (on)
		{
			if (p.ValueName.Length > 0)
			{
				Put(p.Key, p.On?.Of(p.ValueName) ?? RegVal.Of(p.ValueName, 1u));
			}
			Sets(p.OnList);
		}
		else
		{
			if (p.ValueName.Length > 0)
			{
				Put(p.Key, (p.Off ?? new PolWrite()).Of(p.ValueName));
			}
			Sets(p.OffList);
		}
		foreach (PolElement e in p.Elements)
		{
			string key = KeyOf(p, e), name = e.Soft && on ? Softly + e.Name : e.Name;
			object? o = c.Options.GetValueOrDefault(e.Id);
			if (!on)
			{
				if (e.Kind == PolPart.List)
				{
					Put(key, RegVal.Of(AllGone, " "));
				}
				else if (e.Kind == PolPart.Boolean && (e.Off != null || e.OffList.Length > 0))
				{
					if (e.Off != null)
					{
						Put(key, e.Off.Of(e.Name));
					}
					Sets(e.OffList);
				}
				else if (!(e.Name.Equals(p.ValueName, StringComparison.OrdinalIgnoreCase) && key.Equals(p.Key, StringComparison.OrdinalIgnoreCase) && p.Off != null))
				{
					Put(key, RegVal.Of(Del + e.Name, " "));
				}
				continue;
			}
			switch (e.Kind)
			{
			case PolPart.Decimal when o is ulong n: Put(key, e.AsText ? RegVal.Of(name, n.ToString(CultureInfo.InvariantCulture)) : RegVal.Of(name, (uint)n)); break;
			case PolPart.LongDecimal when o is ulong n: Put(key, e.AsText ? RegVal.Of(name, n.ToString(CultureInfo.InvariantCulture)) : RegVal.Of(name, n)); break;
			case PolPart.Text when o is string s: Put(key, RegVal.Of(name, s, e.Expandable ? RegVal.Expand : RegVal.Sz)); break;
			case PolPart.MultiText when o is string[] lines: Put(key, RegVal.Of(name, lines)); break;
			case PolPart.Boolean when o is bool tick:
				if (tick)
				{
					if (e.On != null || e.OnList.Length == 0)
					{
						Put(key, e.On?.Of(e.Name) ?? RegVal.Of(e.Name, 1u));
					}
					Sets(e.OnList);
				}
				else
				{
					if (e.Off != null || e.OffList.Length == 0)
					{
						Put(key, (e.Off ?? new PolWrite()).Of(e.Name));
					}
					Sets(e.OffList);
				}
				break;
			case PolPart.Enum when o is int i && i >= 0 && i < e.Items.Length:
				Put(key, e.Items[i].Value.Of(e.Name));
				Sets(e.Items[i].Also);
				break;
			case PolPart.List:
				if (!e.Additive)
				{
					Put(key, RegVal.Of(AllGone, " "));
				}
				uint type = e.Expandable ? RegVal.Expand : RegVal.Sz;
				if (o is List<(string Name, string Value)> pairs)
				{
					pairs.ForEach(x => Put(key, RegVal.Of(x.Name, x.Value, type)));
				}
				else if (o is string[] rows)
				{
					for (int k = 0; k < rows.Length; k++)
					{
						Put(key, RegVal.Of(e.Prefix != null ? e.Prefix + (k + 1) : rows[k], rows[k], type));
					}
				}
				break;
			}
		}
		return all;
	}

	internal static string Plain(string name) => name.StartsWith(Del, StringComparison.OrdinalIgnoreCase) ? name.Substring(Del.Length) : name.StartsWith(Softly, StringComparison.OrdinalIgnoreCase) ? name.Substring(Softly.Length) : name;

	// Names of single values that belong to a policy, with their keys.
	internal static IEnumerable<(string Key, string Name)> Names(Policy p)
	{
		if (p.ValueName.Length > 0)
		{
			yield return (p.Key, p.ValueName);
		}
		foreach (PolSet s in p.OnList.Concat(p.OffList))
		{
			yield return (s.Key, s.Name);
		}
		foreach (PolElement e in p.Elements)
		{
			if (e.Kind != PolPart.List)
			{
				yield return (KeyOf(p, e), e.Name);
			}
			foreach (PolSet s in e.OnList.Concat(e.OffList).Concat(e.Items.SelectMany(i => i.Also)))
			{
				yield return (s.Key, s.Name);
			}
		}
	}

	// The values of this policy that are there now. Others: single names of other policies in the same keys, which a list must not take along.
	internal static List<PolEntry> Owned(Policy p, PolView view, Func<string, string, bool>? others = null)
	{
		List<PolEntry> all = new List<PolEntry>();
		HashSet<(string, string)> seen = new HashSet<(string, string)>();
		void Take(string key, RegVal? v)
		{
			if (v != null && seen.Add((key.ToUpperInvariant(), v.Name.ToUpperInvariant())))
			{
				all.Add(new PolEntry(key, v));
			}
		}
		foreach ((string key, string name) in Names(p))
		{
			Take(key, view.Get(key, name));
			if (view.Marks)
			{
				Take(key, view.Get(key, Del + name));
				Take(key, view.Get(key, Softly + name));
			}
		}
		foreach (PolElement e in p.Elements.Where(e => e.Kind == PolPart.List))
		{
			string key = KeyOf(p, e);
			foreach (RegVal v in Listed(p, e, view, others))
			{
				Take(key, v);
			}
			if (view.Marks)
			{
				Take(key, view.Get(key, AllGone));
			}
		}
		return all;
	}

	// What stands in a list, in its order.
	private static List<RegVal> Listed(Policy p, PolElement e, PolView view, Func<string, string, bool>? others)
	{
		string key = KeyOf(p, e);
		List<RegVal> all = view.All(key).Where(v => v.Name.Length > 0 && !v.Name.StartsWith("**", StringComparison.Ordinal) && RegText.IsText(v.Type)).ToList();
		if (e.Prefix != null)
		{
			return all.Where(v => v.Name.Length > e.Prefix.Length && v.Name.StartsWith(e.Prefix, StringComparison.OrdinalIgnoreCase) && v.Name.AsSpan(e.Prefix.Length).IndexOfAnyExceptInRange('0', '9') < 0).OrderBy(v => v.Name.Length).ThenBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToList();
		}
		HashSet<string> own = Names(p).Where(n => n.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Select(n => n.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
		return all.Where(v => !own.Contains(v.Name) && others?.Invoke(key, v.Name) != true).ToList();
	}

	// What has to be changed in this view so that it stands for the choice.
	internal static List<PolPatch> Patches(Policy p, bool machine, PolChoice c, PolView view, Func<string, string, bool>? others = null)
	{
		List<PolEntry> wanted = Wanted(p, c);
		List<PolPatch> all = new List<PolPatch>();
		foreach (PolEntry had in Owned(p, view, others))
		{
			if (!wanted.Exists(w => w.Key.Equals(had.Key, StringComparison.OrdinalIgnoreCase) && w.Value.Name.Equals(had.Value.Name, StringComparison.OrdinalIgnoreCase)))
			{
				all.Add(new PolPatch(machine, had.Key, had.Value.Name, had.Value, null));
			}
		}
		foreach (PolEntry w in wanted)
		{
			RegVal? had = view.Get(w.Key, w.Value.Name);
			if (had == null || !had.Same(w.Value))
			{
				all.Add(new PolPatch(machine, w.Key, w.Value.Name, had, w.Value));
			}
		}
		return all;
	}

	// ----- reading

	private static bool Is(PolView v, string key, string name, PolWrite w) => w.Kind == 0 ? v.Marks && v.Get(key, Del + name) != null : v.Get(key, name) is RegVal had && Equal(had, w);

	private static bool Equal(RegVal had, PolWrite w) => w.Kind == 3 ? RegText.IsText(had.Type) && RegText.Str(had.Data).Equals(w.Text, StringComparison.OrdinalIgnoreCase) : RegText.Number(had) is ulong n && n == w.Number;

	private static bool AllThere(PolView v, PolSet[] list)
	{
		int seen = 0;
		foreach (PolSet s in list)
		{
			if (s.Value.Kind == 0 && !v.Marks)
			{
				if (v.Get(s.Key, s.Name) != null)
				{
					return false;
				}
				continue;
			}
			if (!Is(v, s.Key, s.Name, s.Value))
			{
				return false;
			}
			seen++;
		}
		return seen > 0;
	}

	// How a policy stands in this view. Registry values of another program can be a mixture; the value of the policy itself counts most.
	internal static PolState State(Policy p, PolView view, Func<string, string, bool>? others = null)
	{
		PolWrite one = new PolWrite { Kind = 1, Number = 1UL };
		bool own = p.ValueName.Length > 0, on = own && Is(view, p.Key, p.ValueName, p.On ?? one), off = own && Is(view, p.Key, p.ValueName, p.Off ?? new PolWrite());
		if (on != off)
		{
			return on ? PolState.Enabled : PolState.Disabled;
		}
		bool listOn = AllThere(view, p.OnList), listOff = AllThere(view, p.OffList);
		if (listOn != listOff)
		{
			return listOn ? PolState.Enabled : PolState.Disabled;
		}
		int chosen = 0, gone = 0, unticked = 0;
		foreach (PolElement e in p.Elements)
		{
			string key = KeyOf(p, e);
			if (e.Kind == PolPart.List)
			{
				if (Listed(p, e, view, others).Count > 0)
				{
					chosen++;
				}
				else if (view.Marks && view.Get(key, AllGone) != null)
				{
					gone++;
				}
				continue;
			}
			RegVal? v = view.Get(key, e.Name) ?? (view.Marks ? view.Get(key, Softly + e.Name) : null);
			if (v == null)
			{
				gone += view.Marks && view.Get(key, Del + e.Name) != null ? 1 : 0;
			}
			else if (e.Kind == PolPart.Boolean && !(e.On != null ? Equal(v, e.On) : RegText.Number(v) is > 0UL))
			{
				unticked++;
			}
			else if (!(own && e.Name.Equals(p.ValueName, StringComparison.OrdinalIgnoreCase) && key.Equals(p.Key, StringComparison.OrdinalIgnoreCase) && p.Off != null && Equal(v, p.Off)))
			{
				chosen++;
			}
		}
		return chosen > 0 ? PolState.Enabled : gone + unticked > 0 ? PolState.Disabled : on ? PolState.Enabled : PolState.NotConfigured;
	}

	internal static PolChoice Read(Policy p, PolView view, Func<string, string, bool>? others = null)
	{
		PolChoice c = new PolChoice { State = State(p, view, others) };
		if (c.State != PolState.Enabled)
		{
			return c;
		}
		foreach (PolElement e in p.Elements)
		{
			string key = KeyOf(p, e);
			RegVal? v = e.Kind == PolPart.List ? null : view.Get(key, e.Name) ?? (view.Marks ? view.Get(key, Softly + e.Name) : null);
			switch (e.Kind)
			{
			case PolPart.Decimal or PolPart.LongDecimal:
				if (v != null && (RegText.Number(v) ?? (RegText.IsText(v.Type) && ulong.TryParse(RegText.Str(v.Data), out ulong t) ? t : null)) is ulong n)
				{
					c.Options[e.Id] = n;
				}
				break;
			case PolPart.Text when v != null: c.Options[e.Id] = RegText.IsText(v.Type) ? RegText.Str(v.Data) : RegText.Number(v)?.ToString() ?? ""; break;
			case PolPart.MultiText when v != null: c.Options[e.Id] = RegText.Lines(v.Data).ToArray(); break;
			case PolPart.Boolean:
				if (v != null)
				{
					c.Options[e.Id] = e.On != null ? Equal(v, e.On) : RegText.Number(v) is > 0UL;
				}
				else if (AllThere(view, e.OnList))
				{
					c.Options[e.Id] = true;
				}
				else if (!view.Marks || view.Get(key, Del + e.Name) != null || AllThere(view, e.OffList))
				{
					c.Options[e.Id] = false;
				}
				break;
			case PolPart.Enum:
				List<int> fits = Enumerable.Range(0, e.Items.Length).Where(i => Is(view, key, e.Name, e.Items[i].Value)).ToList();
				if (fits.Count > 0)
				{
					// (of several items with the same value the one whose other values are there as well)
					c.Options[e.Id] = fits.Where(i => e.Items[i].Also.Length > 0 && AllThere(view, e.Items[i].Also)).DefaultIfEmpty(fits[0]).First();
				}
				break;
			case PolPart.List:
				List<RegVal> rows = Listed(p, e, view, others);
				if (rows.Count > 0 || view.Marks && view.Get(key, AllGone) != null)
				{
					c.Options[e.Id] = e.Explicit ? rows.ConvertAll(r => (r.Name, RegText.Str(r.Data))) : rows.Select(r => RegText.Str(r.Data)).ToArray();
				}
				break;
			}
		}
		return c;
	}

	// The choice with which the page of options opens for the first time.
	internal static PolChoice Usual(Policy p)
	{
		PolChoice c = new PolChoice { State = PolState.Enabled };
		foreach (PolElement e in p.Elements)
		{
			object? o = e.Kind switch
			{
				PolPart.Decimal or PolPart.LongDecimal => Math.Clamp(ulong.TryParse(e.Default, out ulong n) ? n : 0UL, e.Min, Math.Max(e.Min, e.Max)),
				PolPart.Text => e.Default,
				PolPart.MultiText => e.Default.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
				PolPart.Boolean => e.Default is "true" or "1",
				PolPart.Enum => int.TryParse(e.Default, out int i) && i >= 0 && i < e.Items.Length ? i : e.Required && e.Items.Length > 0 && e.HasDefault ? 0 : null,
				_ => e.Explicit ? new List<(string, string)>() : Array.Empty<string>()
			};
			if (o != null)
			{
				c.Options[e.Id] = o;
			}
		}
		return c;
	}

	// Why this choice cannot be written yet, in words, or null.
	internal static string? Wrong(Policy p, PolChoice c)
	{
		if (c.State != PolState.Enabled)
		{
			return null;
		}
		foreach (PolElement e in p.Elements)
		{
			object? o = c.Options.GetValueOrDefault(e.Id);
			string what = e.Label.Length > 0 ? "\"" + e.Label.TrimEnd(':', ' ') + "\"" : "An option";
			switch (e.Kind)
			{
			case PolPart.Decimal or PolPart.LongDecimal:
				if (o is not ulong n)
				{
					return what + " needs a number.";
				}
				if (n < e.Min || n > e.Max)
				{
					return what + " has to be between " + e.Min.ToString("N0") + " and " + e.Max.ToString("N0") + ".";
				}
				break;
			case PolPart.Text:
				if (e.Required && (o as string ?? "").Trim().Length == 0)
				{
					return what + " needs a text.";
				}
				if (e.MaxLength > 0 && (o as string)?.Length > e.MaxLength)
				{
					return what + " can have " + e.MaxLength + " letters at most.";
				}
				break;
			case PolPart.MultiText when e.Required && o is not string[] { Length: > 0 }: return what + " needs a line at least.";
			case PolPart.Enum when o == null && e.Required && e.Items.Length > 0: return what + " needs a choice.";
			case PolPart.List when o is List<(string Name, string Value)> pairs:
				if (pairs.Exists(x => x.Name.Length == 0))
				{
					return what + " has a line without a name.";
				}
				if (pairs.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
				{
					return what + " has the same name twice.";
				}
				break;
			}
		}
		return null;
	}
}
