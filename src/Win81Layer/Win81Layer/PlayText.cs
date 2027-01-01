#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Win81Layer;

// Subtitles in a file of their own (.srt, .vtt), as people really have them: any encoding, numbers missing, lines broken.
internal static class PlayText
{
	internal readonly record struct Line(TimeSpan From, TimeSpan To, string Text);

	private static readonly Regex Time = new Regex(@"(?:(\d{1,3})\s*:\s*)?(\d{1,2})\s*:\s*(\d{1,2})(?:\s*[,.:]\s*(\d{1,3}))?\s*-+\s*>\s*(?:(\d{1,3})\s*:\s*)?(\d{1,2})\s*:\s*(\d{1,2})(?:\s*[,.:]\s*(\d{1,3}))?", RegexOptions.CultureInvariant), Marks = new Regex(@"</?[a-zA-Z][^>]{0,120}>|\{\\[^}]{0,120}\}", RegexOptions.CultureInvariant);

	// Beside the film: "film.srt", "film.el.srt", "film.English.vtt".
	internal static List<(string Name, string Path)> Beside(string film)
	{
		List<(string, string)> all = new List<(string, string)>();
		try
		{
			string stem = Path.GetFileNameWithoutExtension(film), dir = Path.GetDirectoryName(film)!;
			foreach (string f in Directory.EnumerateFiles(dir).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".srt" or ".vtt" && Path.GetFileName(f).StartsWith(stem, StringComparison.OrdinalIgnoreCase)))
			{
				string rest = Path.GetFileNameWithoutExtension(f)[stem.Length..].Trim('.', ' ', '-', '_');
				if (rest.Length > 0 && char.IsLetterOrDigit(Path.GetFileName(f)[stem.Length]))
				{
					continue;   // ("film2.srt" belongs to another film)
				}
				all.Add((rest.Length == 0 ? "Beside the film" : Named(rest), f));
			}
			all.Sort((a, b) => FileReader.Names(a.Item2, b.Item2));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
		{
			Logger.Log("Player: subtitles beside the file: " + ex.Message);
		}
		return all;
	}

	private static string Named(string tag)
	{
		if (tag.Length is 2 or 3)
		{
			try
			{
				string name = CultureInfo.GetCultureInfo(tag.ToLowerInvariant() is "gr" or "gre" ? "el" : tag).EnglishName;
				return name.StartsWith("Unknown", StringComparison.Ordinal) ? tag : name;
			}
			catch (CultureNotFoundException)
			{
			}
		}
		return tag;
	}

	internal static string Decode(byte[] b)
	{
		if (b.Length >= 2 && (b[0] == 0xFF && b[1] == 0xFE || b[0] == 0xFE && b[1] == 0xFF))
		{
			return (b[0] == 0xFF ? Encoding.Unicode : Encoding.BigEndianUnicode).GetString(b, 2, b.Length - 2);
		}
		int from = b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF ? 3 : 0;
		// two bytes per letter without a mark in front: every other byte of numbers and breaks is 0
		int even = 0, odd = 0, look = Math.Min(b.Length, 4000);
		for (int i = 0; i < look; i++)
		{
			if (b[i] == 0)
			{
				_ = (i & 1) == 0 ? even++ : odd++;
			}
		}
		if (even + odd > look / 8)
		{
			return (odd > even ? Encoding.Unicode : Encoding.BigEndianUnicode).GetString(b);
		}
		try
		{
			return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(b, from, b.Length - from);
		}
		catch (DecoderFallbackException)
		{
		}
		// One byte per letter: which letters? Whole words of them are Greek or Cyrillic, single ones between others are Western.
		int plain = 0, high = 0, a = 0;
		foreach (byte c in b)
		{
			if (c >= 0xB8)
			{
				high++;
				a += c == 0xE0 ? 1 : 0;   // the letter "a" in Cyrillic, hardly ever used in Greek
			}
			else if (c is >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z')
			{
				plain++;
			}
		}
		int page = high * 2 > plain ? a * 50 > high ? 1251 : 1253 : high * 10 > plain * 10 ? 1253 : 1252;
		return (CodePagesEncodingProvider.Instance.GetEncoding(page) ?? Encoding.Latin1).GetString(b);
	}

	internal static List<Line> Parse(string text)
	{
		List<Line> all = new List<Line>();
		string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
		for (int i = 0; i < lines.Length; i++)
		{
			if (!lines[i].Contains("->", StringComparison.Ordinal) || Time.Match(lines[i]) is not { Success: true } m)
			{
				continue;
			}
			TimeSpan from = At(m, 1), to = At(m, 5);
			StringBuilder said = new StringBuilder();
			int j = i + 1;
			for (; j < lines.Length; j++)
			{
				string l = lines[j];
				if (l.Contains("->", StringComparison.Ordinal) && Time.IsMatch(l))
				{
					break;
				}
				if (l.Trim().Length == 0)
				{
					// an empty line ends it, unless what follows is neither a number nor a time (somebody left a line empty in the middle)
					int k = j + 1;
					while (k < lines.Length && lines[k].Trim().Length == 0)
					{
						k++;
					}
					if (k >= lines.Length || lines[k].Trim().All(char.IsAsciiDigit) || Time.IsMatch(lines[k]))
					{
						break;
					}
					continue;
				}
				// (the number of the next one, when the empty line before it is missing)
				if (l.Trim().All(char.IsAsciiDigit) && j + 1 < lines.Length && Time.IsMatch(lines[j + 1]))
				{
					break;
				}
				said.Append(said.Length > 0 ? "\n" : "").Append(l.Trim());
			}
			i = j - 1;
			string words = System.Net.WebUtility.HtmlDecode(Marks.Replace(said.ToString(), "")).Replace("\\N", "\n").Trim();
			if (words.Length > 0)
			{
				all.Add(new Line(from, to > from ? to : from + TimeSpan.FromSeconds(2.0), words));
			}
		}
		return all.OrderBy(l => l.From).ToList();

		static TimeSpan At(Match m, int g)
		{
			int N(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture) : 0;
			string ms = m.Groups[g + 3].Value.PadRight(3, '0');
			return new TimeSpan(0, N(g), N(g + 1), N(g + 2), int.Parse(ms, NumberStyles.None, CultureInfo.InvariantCulture));
		}
	}

	// What is said at this time, and when that changes next (null: not any more).
	internal static (string Text, TimeSpan? Next) At(List<Line> all, TimeSpan now)
	{
		StringBuilder said = new StringBuilder();
		TimeSpan? next = null;
		// (lines last some seconds; the first that can still be on is found by halving)
		int lo = 0, hi = all.Count;
		TimeSpan early = now - TimeSpan.FromSeconds(60.0);
		while (lo < hi)
		{
			int mid = (lo + hi) / 2;
			if (all[mid].From < early) { lo = mid + 1; } else { hi = mid; }
		}
		for (int i = lo; i < all.Count; i++)
		{
			Line l = all[i];
			if (l.From > now)
			{
				next = next is TimeSpan n && n < l.From ? n : l.From;
				break;
			}
			if (l.To > now)
			{
				said.Append(said.Length > 0 ? "\n" : "").Append(l.Text);
				next = next is TimeSpan n && n < l.To ? n : l.To;
			}
		}
		return (said.ToString(), next);
	}
}
