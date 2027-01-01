#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Win81Layer;

// One difference between a list that was saved and how it is now.
internal sealed record SvcOther(string What, string Name, string Title, string Field, string Was, string Is)
{
	internal string Id => Name + "\0" + Field;
}

// The list as a file: for a table program, for somebody else to read, and to be held against how things are later.
internal static class SvcLists
{
	internal const string New = "New", Gone = "Gone", Changed = "Changed";

	internal static readonly string[] Heads = { "Name", "Title", "State", "Starts", "Made by", "Command", "What it does" };

	internal sealed record Entry(string Name, string Title, string State, string Starts, string Maker, string Command, string About)
	{
		internal string[] Cells => new[] { Name, Title, State, Starts, Maker, Command, About };
	}

	internal static List<Entry> Of(IEnumerable<ServiceTable.Service> all) => all.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Select(s => new Entry(s.Name, s.Title, s.StateName, s.Start, s.Company.Length > 0 ? s.Company : s.OfWindows ? "Microsoft" : "", s.Path, s.About)).ToList();

	// .csv: with the sign between two cells that table programs of this language expect. Anything else: columns one can read.
	internal static string Text(List<Entry> all, bool table)
	{
		StringBuilder b = new StringBuilder();
		if (table)
		{
			char cut = CultureInfo.CurrentCulture.TextInfo.ListSeparator is { Length: 1 } s ? s[0] : ',';
			string Cell(string c) => c.AsSpan().IndexOfAny("\"\r\n") >= 0 || c.Contains(cut) || c.StartsWith('=') || c.StartsWith('+') || c.StartsWith('-') || c.StartsWith('@') || c.StartsWith(' ') ? "\"" + c.Replace("\"", "\"\"") + "\"" : c;
			b.AppendJoin(cut, Heads.Select(Cell)).Append("\r\n");
			foreach (Entry e in all)
			{
				b.AppendJoin(cut, e.Cells.Select(Cell)).Append("\r\n");
			}
			return b.ToString();
		}
		int name = Math.Min(44, all.Select(e => e.Name.Length).DefaultIfEmpty(4).Max()), title = Math.Min(64, all.Select(e => e.Title.Length).DefaultIfEmpty(5).Max());
		b.Append(Heads[0].PadRight(name + 2)).Append(Heads[1].PadRight(title + 2)).Append("State".PadRight(12)).Append("Starts".PadRight(20)).Append("Command\r\n");
		foreach (Entry e in all)
		{
			b.Append(e.Name.PadRight(name + 2)).Append(e.Title.PadRight(title + 2)).Append(e.State.PadRight(12)).Append(e.Starts.PadRight(20)).Append(e.Command).Append("\r\n");
		}
		return b.ToString();
	}

	internal static void Save(string file, List<Entry> all) => File.WriteAllText(file, Text(all, file.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)), new UTF8Encoding(true));

	// Null: this is no such list.
	internal static List<Entry>? Load(string file) => Read(File.ReadAllText(file));

	internal static List<Entry>? Read(string text)
	{
		if (!text.StartsWith("Name", StringComparison.Ordinal) && !text.StartsWith("\"Name\"", StringComparison.Ordinal))
		{
			return null;
		}
		int at = text[0] == '"' ? 6 : 4;
		if (at >= text.Length || text[at] is not (',' or ';' or '\t' or '|'))
		{
			return null;
		}
		List<string[]> rows = Cells(text, text[at]);
		int[] from = Heads.Select(h => Array.IndexOf(rows[0], h)).ToArray();
		if (from[0] < 0 || from[3] < 0)
		{
			return null;
		}
		string Of(string[] r, int i) => from[i] >= 0 && from[i] < r.Length ? r[from[i]] : "";
		return rows.Skip(1).Where(r => r.Length > 1).Select(r => new Entry(Of(r, 0), Of(r, 1), Of(r, 2), Of(r, 3), Of(r, 4), Of(r, 5), Of(r, 6))).ToList();
	}

	private static List<string[]> Cells(string text, char cut)
	{
		List<string[]> rows = new List<string[]>();
		List<string> row = new List<string>();
		StringBuilder cell = new StringBuilder();
		bool quoted = false;
		for (int i = 0; i < text.Length; i++)
		{
			char c = text[i];
			if (quoted)
			{
				if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
				{
					cell.Append('"');
					i++;
				}
				else if (c == '"')
				{
					quoted = false;
				}
				else
				{
					cell.Append(c);
				}
			}
			else if (c == '"')
			{
				quoted = true;
			}
			else if (c == cut || c == '\n')
			{
				row.Add(cell.ToString());
				cell.Clear();
				if (c == '\n')
				{
					rows.Add(row.ToArray());
					row.Clear();
				}
			}
			else if (c != '\r')
			{
				cell.Append(c);
			}
		}
		if (cell.Length > 0 || row.Count > 0)
		{
			row.Add(cell.ToString());
			rows.Add(row.ToArray());
		}
		return rows;
	}

	// Windows makes some services anew for whoever signs in and hangs other letters on their name each time: CDPUserSvc_4f2a1.
	private static string Lasting(string name)
	{
		int cut = name.LastIndexOf('_');
		return cut > 0 && name.Length - cut is > 3 and < 10 && name.AsSpan(cut + 1).IndexOfAnyExceptInRange('0', 'f') < 0 && name.AsSpan(cut + 1).IndexOfAny("ABCDEFGHIJKLMNOPQRSTUVWXYZ:;<=>?@[\\]^_`") < 0 ? name.Substring(0, cut) + "_" : name;
	}

	internal static List<SvcOther> Compare(List<Entry> then, List<Entry> now)
	{
		List<SvcOther> all = new List<SvcOther>();
		Dictionary<string, Entry> was = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
		foreach (Entry e in then)
		{
			was[Lasting(e.Name)] = e;
		}
		foreach (Entry e in now)
		{
			if (!was.Remove(Lasting(e.Name), out Entry? old))
			{
				all.Add(new SvcOther(New, e.Name, e.Title, "Starts", "", e.Starts));
				continue;
			}
			foreach ((string field, string a, string b) in new[] { ("Starts", old.Starts, e.Starts), ("State", old.State, e.State), ("Command", old.Command, e.Command) })
			{
				if (!a.Equals(b, StringComparison.OrdinalIgnoreCase))
				{
					all.Add(new SvcOther(Changed, e.Name, e.Title, field, a, b));
				}
			}
		}
		all.AddRange(was.Values.Select(e => new SvcOther(Gone, e.Name, e.Title, "Starts", e.Starts, "")));
		return all.OrderBy(o => o.Field == "State" ? 1 : 0).ThenBy(o => o.What == New ? 0 : o.What == Gone ? 1 : 2).ThenBy(o => o.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
	}

	// ----- states that were remembered here

	internal static string? QaFolder;

	internal static string Folder => QaFolder ?? Path.Combine(AppsKept.Folder, "services");

	internal static string Remember(List<Entry> all, bool drivers)
	{
		Directory.CreateDirectory(Folder);
		string file = Path.Combine(Folder, (drivers ? "drivers " : "services ") + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture) + ".csv");
		Save(file, all);
		return file;
	}

	internal static List<(DateTime When, string File)> Remembered(bool drivers)
	{
		try
		{
			return Directory.Exists(Folder) ? Directory.GetFiles(Folder, (drivers ? "drivers " : "services ") + "*.csv").OrderByDescending(f => f, StringComparer.Ordinal).Select(f => (File.GetLastWriteTime(f), f)).ToList() : new List<(DateTime, string)>();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Logger.Log("Services: remembered: " + ex.Message);
			return new List<(DateTime, string)>();
		}
	}
}
