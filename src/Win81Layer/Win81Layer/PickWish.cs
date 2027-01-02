#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;

namespace Win81Layer;

internal enum PickKind
{
	Open,
	Save,
	Folder
}

// What a program asks for when it opens a window for choosing a file: read from Windows' own dialog, shown by ours.
internal sealed class PickWish
{
	internal PickKind Kind;

	internal bool Several;

	internal string Title = "Open", Button = "Open", Name = "", Place = "", Program = "";

	internal string[] Types = Array.Empty<string>();

	internal int Type;

	internal Rect Over = Rect.Empty;   // the window that asks, in the pixels of the screen

	internal bool Known = true;        // false: only the kind is known yet, the rest comes a moment later

	// "Text documents (*.txt;*.log)": the patterns in the last brackets; null: every file, or the words do not say which.
	internal static string? MaskOf(string? type)
	{
		if (type == null)
		{
			return null;
		}
		int to = type.LastIndexOf(')'), from = to < 0 ? -1 : type.LastIndexOf('(', to);
		if (from < 0 || to < type.TrimEnd().Length - 1)
		{
			return null;
		}
		string[] all = type.Substring(from + 1, to - from - 1).Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (all.Length == 0 || all.Any(p => p is "*" or "*.*" || p.IndexOf('*') < 0 || p.IndexOfAny(new[] { '\\', '/', ':', '"', '<', '>', '|' }) >= 0))
		{
			return null;
		}
		return string.Join(';', all);
	}

	// What stands in a field for names: one name, or several in quotes.
	internal static string[] Names(string text)
	{
		string t = text.Trim();
		if (t.IndexOf('"') < 0)
		{
			return t.Length == 0 ? Array.Empty<string>() : new[] { t };
		}
		List<string> all = new List<string>();
		string[] parts = t.Split('"');
		for (int i = 1; i < parts.Length; i += 2)
		{
			if (parts[i].Trim().Length > 0)
			{
				all.Add(parts[i].Trim());
			}
		}
		return all.ToArray();
	}

	// %TEMP% is a place, but a file may also be called "%TEMP%.txt": what is there under just these signs comes first.
	internal static string Expanded(string name, string place = "")
	{
		if (name.IndexOf('%') < 0)
		{
			return name;
		}
		string full = Path.IsPathFullyQualified(name) || !Path.IsPathFullyQualified(place) ? name : Path.GetFullPath(name, place);
		return Path.IsPathFullyQualified(full) && (File.Exists(full) || Directory.Exists(full)) ? name : Environment.ExpandEnvironmentVariables(name);
	}

	// (throws for what can be no path) "C:name" and "\name" begin where the window is, never where this process happens to stand.
	internal static string FullOf(string name, string place)
	{
		string n = Expanded(name.Trim().Trim('"'), place);
		if (n.Length == 0 || n.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || n.IndexOfAny(new[] { '<', '>', '*', '?', '"' }) >= 0)
		{
			throw new ArgumentException("no name");
		}
		if (n.LastIndexOf(':') > 1 && !n.StartsWith(@"\\?\", StringComparison.Ordinal))
		{
			throw new ArgumentException("no name");   // (an address of the web, a part of a file)
		}
		return Path.IsPathFullyQualified(n) ? Path.GetFullPath(n) : Path.GetFullPath(n, place);
	}

	// What goes into the field of the real dialog.
	internal static string Written(IReadOnlyList<string> paths) => paths.Count == 1 ? paths[0] : string.Join(' ', paths.Select(p => "\"" + p + "\""));
}

// Full paths, and the kind of files that was chosen with them (-1: as it was).
internal sealed record PickAnswer(string[] Paths, int Type);
