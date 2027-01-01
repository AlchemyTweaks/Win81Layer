#nullable enable

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Win81Layer;

// Where something was found. At is in order; Length has one entry for each, or a single one when all are alike.
internal sealed class NotesHits
{
	internal static readonly NotesHits None = new NotesHits(Array.Empty<int>(), Array.Empty<int>(), false);

	internal readonly int[] At;

	private readonly int[] _length;

	internal readonly bool More;   // there are more than are marked

	internal NotesHits(int[] at, int[] length, bool more) => (At, _length, More) = (at, length, more);

	internal int Count => At.Length;

	internal int Length(int i) => _length.Length == 1 ? _length[0] : _length[i];

	// The first one that begins at this place or after it; Count when there is none.
	internal int From(int offset)
	{
		int i = Array.BinarySearch(At, offset);
		return i >= 0 ? i : ~i;
	}

	// After a change in the text: those before it stay, those after it move, those it touches go. (Until they are looked for again.)
	internal NotesHits Moved(int at, int removed, int added)
	{
		int first = From(at), last = first;
		while (first > 0 && At[first - 1] + Length(first - 1) > at)
		{
			first--;
		}
		while (last < Count && At[last] < at + removed)
		{
			last++;
		}
		if (first == last && removed == added)
		{
			return this;
		}
		int[] to = new int[Count - (last - first)];
		int[] length = _length.Length == 1 ? _length : new int[to.Length];
		Array.Copy(At, to, first);
		for (int i = last; i < Count; i++)
		{
			to[first + i - last] = At[i] + added - removed;
		}
		if (_length.Length != 1)
		{
			Array.Copy(_length, length, first);
			Array.Copy(_length, last, length, first, Count - last);
		}
		return new NotesHits(to, length, More);
	}
}

// What is looked for. Works on any text it can ask for pieces of, off the UI thread.
internal sealed class NotesQuery
{
	internal const int Most = 500_000;

	internal readonly string What;

	internal readonly bool SameCase, Word, Pattern;

	internal string? Wrong { get; }   // the pattern cannot be read

	private readonly Regex? _regex;

	internal NotesQuery(string what, bool sameCase, bool word, bool pattern)
	{
		(What, SameCase, Word, Pattern) = (what, sameCase, word, pattern);
		if (!pattern || what.Length == 0)
		{
			return;
		}
		try
		{
			string p = Meant(what);
			_regex = new Regex(word ? @"(?<!\w)(?:" + p + @")(?!\w)" : p, RegexOptions.Multiline | (sameCase ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(8.0));
		}
		catch (ArgumentException)
		{
			Wrong = "Not a complete pattern";
		}
	}

	internal bool Same(NotesQuery? other) => other != null && What == other.What && SameCase == other.SameCase && Word == other.Word && Pattern == other.Pattern;

	// .NET knows only \n as the end of a line. Here a line may end in any of the three ways, and ^ $ . \n mean what one expects.
	internal static string Meant(string pattern)
	{
		StringBuilder b = new StringBuilder(pattern.Length + 16);
		bool group = false;
		for (int i = 0; i < pattern.Length; i++)
		{
			char c = pattern[i];
			if (c == '\\' && i + 1 < pattern.Length)
			{
				char next = pattern[++i];
				if (next == 'n' && !group && !(b.Length >= 2 && b[^1] == 'r' && b[^2] == '\\'))
				{
					b.Append(@"(?:\r\n|\n|\r)");
				}
				else
				{
					b.Append(c).Append(next);
				}
			}
			else if (group)
			{
				group = c != ']';
				b.Append(c);
			}
			else if (c == '[')
			{
				group = true;
				b.Append(c);
				if (i + 1 < pattern.Length && pattern[i + 1] == '^')
				{
					b.Append(pattern[++i]);
				}
				if (i + 1 < pattern.Length && pattern[i + 1] == ']')
				{
					b.Append(pattern[++i]);
				}
			}
			else
			{
				b.Append(c switch { '^' => @"(?<=\A|\n|\r(?!\n))", '$' => @"(?=[\r\n]|\z)(?<!\r(?=\n))", '.' => @"[^\r\n]", _ => c.ToString() });
			}
		}
		return b.ToString();
	}

	private static bool Letter(char c) => char.IsLetterOrDigit(c) || c == '_';

	// get(offset, length): a piece of the text.
	internal NotesHits All(int total, Func<int, int, string> get, CancellationToken stop)
	{
		if (What.Length == 0 || Wrong != null || total == 0)
		{
			return NotesHits.None;
		}
		List<int> at = new List<int>();
		if (_regex != null)
		{
			List<int> length = new List<int>();
			const int whole = 1 << 26;
			for (int from = 0; from < total;)
			{
				// (a very large text in parts that end with a line: a pattern over several lines is not found across such an end)
				string text = get(from, Math.Min(whole, total - from));
				if (from + text.Length < total)
				{
					int cut = text.LastIndexOf('\n');
					text = cut > whole / 2 ? text.Substring(0, cut + 1) : text;
				}
				for (Match m = _regex.Match(text); m.Success; m = m.NextMatch())
				{
					stop.ThrowIfCancellationRequested();
					at.Add(from + m.Index);
					length.Add(m.Length);
					if (at.Count >= Most)
					{
						return new NotesHits(at.ToArray(), length.ToArray(), true);
					}
				}
				from += text.Length;
			}
			return new NotesHits(at.ToArray(), length.Count == 1 ? length.ToArray() : length.ToArray(), false);
		}
		StringComparison how = SameCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
		const int step = 1 << 20;
		int next = 0;
		for (int from = 0; from < total; from += step)
		{
			stop.ThrowIfCancellationRequested();
			int before = from > 0 ? 1 : 0;
			string text = get(from - before, Math.Min(total - from, step + What.Length) + before);
			ReadOnlySpan<char> all = text;
			int i = Math.Max(before, next - from + before);
			while (i < text.Length)
			{
				int hit = all.Slice(i).IndexOf(What, how);
				if (hit < 0)
				{
					break;
				}
				hit += i;
				if (hit - before >= step)
				{
					break;   // (the next piece finds it)
				}
				if (Word && ((Letter(What[0]) && hit > 0 && Letter(text[hit - 1])) || (Letter(What[^1]) && hit + What.Length < text.Length && Letter(text[hit + What.Length]))))
				{
					i = hit + 1;
					continue;
				}
				at.Add(from - before + hit);
				if (at.Count >= Most)
				{
					return new NotesHits(at.ToArray(), new[] { What.Length }, true);
				}
				i = hit + What.Length;
				next = from - before + i;
			}
		}
		return new NotesHits(at.ToArray(), new[] { What.Length }, false);
	}

	internal readonly record struct Edit(int At, int Length, string New);

	// What replacing would change, in order. ending: what \n in the new text stands for.
	internal List<Edit> Edits(string text, string to, string ending, CancellationToken stop, int only = -1)
	{
		List<Edit> all = new List<Edit>();
		if (What.Length == 0 || Wrong != null)
		{
			return all;
		}
		if (_regex != null)
		{
			string made = Written(to, ending);
			for (Match m = only >= 0 ? _regex.Match(text, only) : _regex.Match(text); m.Success; m = m.NextMatch())
			{
				stop.ThrowIfCancellationRequested();
				if (only >= 0 && m.Index != only)
				{
					break;
				}
				all.Add(new Edit(m.Index, m.Length, m.Result(made)));
				if (only >= 0)
				{
					break;
				}
			}
			return all;
		}
		StringComparison how = SameCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
		for (int i = Math.Max(0, only); i < text.Length;)
		{
			int hit = text.AsSpan(i).IndexOf(What, how);
			if (hit < 0)
			{
				break;
			}
			hit += i;
			if (only >= 0 && hit != only)
			{
				break;
			}
			if (Word && ((Letter(What[0]) && hit > 0 && Letter(text[hit - 1])) || (Letter(What[^1]) && hit + What.Length < text.Length && Letter(text[hit + What.Length]))))
			{
				i = hit + 1;
				continue;
			}
			all.Add(new Edit(hit, What.Length, to));
			if (only >= 0)
			{
				break;
			}
			if ((all.Count & 0xFFF) == 0)
			{
				stop.ThrowIfCancellationRequested();
			}
			i = hit + What.Length;
		}
		return all;
	}

	private static string Written(string to, string ending)
	{
		if (to.IndexOf('\\') < 0)
		{
			return to;
		}
		StringBuilder b = new StringBuilder();
		for (int i = 0; i < to.Length; i++)
		{
			if (to[i] == '\\' && i + 1 < to.Length)
			{
				char c = to[++i];
				b.Append(c switch { 'n' => ending, 'r' => "\r", 't' => "\t", '\\' => "\\", _ => "\\" + c });
			}
			else
			{
				b.Append(to[i]);
			}
		}
		return b.ToString();
	}

	// All edits as one piece: what stands from the first to the last of them afterwards.
	internal static (int At, int Length, string New) Joined(string text, List<Edit> edits)
	{
		int from = edits[0].At, to = edits[^1].At + edits[^1].Length, at = from;
		StringBuilder b = new StringBuilder(to - from + 64);
		foreach (Edit e in edits)
		{
			b.Append(text, at, e.At - at).Append(e.New);
			at = e.At + e.Length;
		}
		return (from, to - from, b.ToString());
	}
}
