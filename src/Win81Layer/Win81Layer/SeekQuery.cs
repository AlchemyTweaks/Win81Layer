#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Win81Layer;

// One file, as a test looks at it.
internal unsafe struct SeekEntry
{
	internal SeekBase In;
	internal SeekBase.Drive Drive;
	internal SeekBase.Item? Item;
	internal int At, Number;   // At: its place in the list of its drive, -1 for an item
	internal byte* Text;
	internal int Length;
	internal byte Kind;
	internal uint Parent;

	internal readonly bool Folder => (Kind & NamesFile.Dir) != 0;

	// The name as it is on the disk, in UTF-8.
	internal readonly byte* Raw(out int length)
	{
		if (Item != null)
		{
			length = Item.RawLength;
			return Item.Raw;
		}
		NamesFile f = Drive.Names;
		length = (int)(f.At[At + 1] - f.At[At]) - 1;
		return f.Names + f.At[At];
	}

	internal readonly SeekVolume.Seen Fact => Item != null ? new SeekVolume.Seen { Size = Item.Size, When = Item.When } : SeekBase.Fact(Drive, At, out _);

	internal static SeekEntry Of(SeekBase b, int r)
	{
		SeekEntry e = new SeekEntry { In = b, Number = r };
		if (r >= b.Total)
		{
			SeekBase.Item i = b.Items[r - b.Total];
			(e.Item, e.Drive, e.At, e.Length, e.Kind, e.Parent) = (i, i.In, -1, i.Length, i.Kind, i.Parent);
			e.Text = i.Text;
			return e;
		}
		SeekBase.Drive d = b.DriveOf(r);
		int at = r - d.Base;
		(e.Drive, e.At, e.Kind, e.Parent) = (d, at, d.Names.Traits[at].Kind, d.Names.Parent[at]);
		e.Text = SeekFacts.Text(d.Names, at, out e.Length);
		return e;
	}
}

internal abstract class SeekTest : IDisposable
{
	internal abstract bool Is(ref SeekEntry e);

	internal virtual int Cost => 2;

	// Something it needs of all files before the first one is looked at.
	internal virtual void Begin(SeekBase b) { }

	internal virtual IEnumerable<SeekTest> Parts => Array.Empty<SeekTest>();

	public virtual void Dispose() { }
}

// What was typed, as a tree of tests. Words next to each other have all to fit; | is for one or the other and binds first, so
// "report jpg|png" is a report that is one of the two; ! turns the next one round; < > hold several together.
internal sealed class SeekQuery : IDisposable
{
	internal string Said = "";        // what was typed

	internal SeekTest? Root;          // null: every file

	internal readonly List<string> Trouble = new List<string>();   // what could not be understood, in words

	internal readonly List<byte[]> Marks = new List<byte[]>();     // the words that are found in names, for showing where

	internal byte[][]? Leads;         // one of these pieces has to be in the name: they are looked for first, and only what has one is tested

	internal byte[]? First;           // the first word: how well a name fits is judged by it

	internal bool Facts;              // size or date are asked for

	internal bool Dupe;               // only names that are there more than once

	internal bool Ways;               // it depends on the folders above

	internal bool Others;             // it depends on other files than the one that is looked at

	internal bool Empty => Root == null && !Dupe;

	public void Dispose()
	{
		void Go(SeekTest? t)
		{
			if (t != null)
			{
				t.Dispose();
				foreach (SeekTest p in t.Parts)
				{
					Go(p);
				}
			}
		}
		Go(Root);
	}

	internal void Begin(SeekBase b)
	{
		void Go(SeekTest? t)
		{
			if (t != null)
			{
				t.Begin(b);
				foreach (SeekTest p in t.Parts)
				{
					Go(p);
				}
			}
		}
		Go(Root);
	}

	// After a search: patterns that took too long with too many names, said once.
	internal void Tell()
	{
		void Go(SeekTest? t)
		{
			if (t is Rule { Gave: true } && !Trouble.Contains(TooLong))
			{
				Trouble.Insert(0, TooLong);
			}
			foreach (SeekTest p in t?.Parts ?? Array.Empty<SeekTest>())
			{
				Go(p);
			}
		}
		Go(Root);
	}

	internal const string TooLong = "This pattern takes too long, so not all names were looked at";

	// Beside what was typed: a group and a drive chosen at the side.
	internal void Also(SeekTest t)
	{
		Root = Root == null ? t : new All(new[] { Root, t });
	}

	// ----- reading it

	internal static DateTime? QaNow;

	internal static bool QaUsual;   // the tests: patterns as they were before, to compare how long they take

	internal static SeekQuery Of(string text)
	{
		SeekQuery q = new SeekQuery { Said = text };
		Reader r = new Reader(q, Cut(text));
		q.Root = r.Whole();
		q.Leads = Best(q.Root);
		return q;
	}

	// Pieces, parted by spaces outside of quotes. A bar, a point of exclamation at the beginning and < > that hold something together
	// are pieces of their own.
	private static List<string> Cut(string text)
	{
		List<string> all = new List<string>();
		StringBuilder b = new StringBuilder();
		bool quoted = false;
		int deep = 0;
		void End()
		{
			if (b.Length == 0)
			{
				return;
			}
			string s = b.ToString();
			b.Clear();
			int closing = 0;
			while (deep > 0 && s.Length > 1 && s[^1] == '>')
			{
				s = s.Substring(0, s.Length - 1);
				closing++;
				deep--;
			}
			all.Add(s);
			for (; closing > 0; closing--)
			{
				all.Add(">");
			}
		}
		foreach (char c in text)
		{
			if (c is '"' or '\u201C' or '\u201D')
			{
				quoted = !quoted;
				b.Append('"');
			}
			else if (quoted)
			{
				b.Append(c);
			}
			else if (char.IsWhiteSpace(c))
			{
				End();
			}
			else if (c == '|' && !Opens(b, "regex:"))
			{
				End();
				all.Add("|");
			}
			else if (b.Length == 0 && c is '!' or '<' && b.Length == 0)
			{
				deep += c == '<' ? 1 : 0;
				all.Add(c.ToString());
			}
			else if (b.Length == 0 && c == '>' && deep > 0)
			{
				deep--;
				all.Add(">");
			}
			else
			{
				b.Append(c);
			}
		}
		End();
		return all;
	}

	private static bool Opens(StringBuilder b, string word) => b.Length >= word.Length && b.ToString(0, word.Length).Equals(word, StringComparison.OrdinalIgnoreCase);

	private sealed class Reader(SeekQuery q, List<string> all)
	{
		private int _at;

		private bool _not;

		internal SeekTest? Whole()
		{
			List<SeekTest> both = new List<SeekTest>();
			while (_at < all.Count)
			{
				if (Next() is SeekTest t)
				{
					both.Add(t);
				}
			}
			return both.Count switch { 0 => null, 1 => both[0], _ => new All(both) };
		}

		// One, or several with bars between them.
		private SeekTest? Next()
		{
			List<SeekTest> any = new List<SeekTest>();
			bool open = false;
			while (_at < all.Count)
			{
				if (all[_at] == "|")
				{
					_at++;
					open = true;
					continue;
				}
				if (any.Count > 0 && !open)
				{
					break;
				}
				if (all[_at] == ">")
				{
					if (any.Count == 0)
					{
						_at++;   // (closes nothing)
					}
					break;
				}
				open = false;
				if (One() is SeekTest t)
				{
					any.Add(t);
				}
				else if (_at >= all.Count || all[_at] != "|")
				{
					break;
				}
			}
			return any.Count switch { 0 => null, 1 => any[0], _ => new Any(any) };
		}

		private SeekTest? One()
		{
			string s = all[_at++];
			if (s == "!")
			{
				if (_at >= all.Count || all[_at] is "|" or ">")
				{
					return null;
				}
				_not = !_not;
				SeekTest? t = One();
				_not = !_not;
				return t == null ? null : new Not(t);
			}
			if (s == "<")
			{
				List<SeekTest> both = new List<SeekTest>();
				while (_at < all.Count && all[_at] != ">")
				{
					if (Next() is SeekTest t)
					{
						both.Add(t);
					}
				}
				_at++;
				return both.Count switch { 0 => null, 1 => both[0], _ => new All(both) };
			}
			return Term(s);
		}

		private static string Bare(string s) => s.Replace("\"", "");

		private SeekTest? Term(string s)
		{
			int colon = s.IndexOf(':');
			string word = colon > 0 && s.IndexOf('"') is int quote && (quote < 0 || quote > colon) ? s.Substring(0, colon).ToLowerInvariant() : "", value = word.Length > 0 ? s.Substring(colon + 1) : s;
			switch (word)
			{
			case "":
				return Word(Bare(s), s.Contains('"'));
			case "file" or "files":
				return With(new Is_(false), value);
			case "folder" or "folders":
				return With(new Is_(true), value);
			case "case":
				return Bare(value).Length == 0 ? Missing("case: needs a word, like case:README") : Case(Bare(value));
			case "path":
				return Bare(value).Length == 0 ? Missing("path: needs a part of a path, like path:work\\2026") : Way(Bare(value).Contains('\\') || Bare(value).Contains('/') ? Bare(value) : "*" + Bare(value) + "*", whole: true);
			case "regex":
				return Pattern(Bare(value));
			case "ext":
				return Endings(Bare(value));
			case "size":
				return Size(Bare(value));
			case "empty":
				q.Facts = q.Others = true;
				return With(new Nothing_(), value);
			case "changed" or "date" or "modified" or "datemodified" or "dm":
				return Date(Bare(value), word);
			case "in":
				return In(Bare(value));
			case "kind" or "type":
				int g = SeekGroups.Named(Bare(value).ToLowerInvariant());
				return g < 0 ? Missing("kind: is one of " + string.Join(", ", SeekGroups.List.Skip(1).Select(x => x.Word))) : g == 0 ? null : new SeekGroup(g);
			case "hidden":
				return With(new Hidden_(), value);
			case "dupe" or "double" or "duplicates":
				q.Dupe = q.Others = true;
				return value.Length > 0 ? Word(Bare(value), false) : null;
			}
			if (word.Length == 1 && char.IsAsciiLetter(word[0]))
			{
				string rest = Bare(value).Replace('/', '\\').TrimStart('\\');
				return rest.Length == 0 ? new On(char.ToUpperInvariant(word[0])) : Word(Bare(s), false);
			}
			q.Trouble.Add(word + ": is no word this search knows");
			return Word(Bare(s), false);
		}

		private SeekTest? Missing(string why)
		{
			q.Trouble.Add(why);
			return null;
		}

		private SeekTest? With(SeekTest t, string value) => Bare(value).Length == 0 ? t : Word(Bare(value), value.Contains('"')) is SeekTest w ? new All(new[] { t, w }) : t;

		// A word of the name. With a backslash it is a part of the path, with * or ? the whole name.
		private SeekTest? Word(string s, bool quoted)
		{
			s = s.Replace('/', '\\');
			if (s.Length == 0 || s.Trim('*').Length == 0)
			{
				return null;
			}
			if (s.Contains('\\'))
			{
				return s.Trim('\\', ' ').Length == 0 ? null : Way(s);
			}
			byte[] w = Encoding.UTF8.GetBytes(NameQuery.Fold(s));
			if (!quoted && s.AsSpan().IndexOfAny('*', '?') >= 0)
			{
				foreach (string p in s.Split('*', '?'))
				{
					Mark(p);
				}
				return new Like(w, false);
			}
			Mark(s);
			if (!_not)
			{
				q.First ??= w;
			}
			return new Has(w);
		}

		private void Mark(string s)
		{
			if (!_not && s.Length > 0 && q.Marks.Count < 16)
			{
				q.Marks.Add(Encoding.UTF8.GetBytes(NameQuery.Fold(s)));
			}
		}

		private SeekTest Case(string s)
		{
			Mark(s);
			return s.AsSpan().IndexOfAny('*', '?') >= 0 ? new Like(Encoding.UTF8.GetBytes(s), true) : new HasExact(s);
		}

		private SeekTest? Pattern(string s)
		{
			if (s.Length == 0)
			{
				return Missing("regex: needs a pattern, like regex:^img_\\d+");
			}
			try
			{
				return new Rule(s, Made(s));
			}
			catch (ArgumentException ex)
			{
				return Missing("This pattern has a mistake" + (ex is RegexParseException at ? " near place " + (at.Offset + 1) : "") + ": " + s);
			}
		}

		// One that takes each letter of a name once, so that no pattern can keep it busy for ever. Looking ahead, looking back and \1 are not
		// possible with it: those get the usual kind, with a limit for each name.
		private static Regex Made(string s)
		{
			const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
			if (!QaUsual)
			{
				try { return new Regex(s, Plain | RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(50.0)); }
				catch (NotSupportedException) { }
			}
			return new Regex(s, Plain, TimeSpan.FromMilliseconds(50.0));
		}

		private SeekTest? Endings(string s)
		{
			string[] all = s.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(e => e.TrimStart('*').TrimStart('.')).Where(e => e.Length > 0).ToArray();
			return all.Length == 0 && s.Length > 0 ? null : new Ending(all);   // (ext: alone: those without one)
		}

		private SeekTest? Size(string s)
		{
			q.Facts = true;
			(long From, long To)? span = s.ToLowerInvariant() switch
			{
				"empty" => (0L, 1L),
				"tiny" => (1L, 10L << 10),
				"small" => (10L << 10, 100L << 10),
				"medium" => (100L << 10, 1L << 20),
				"large" => (1L << 20, 16L << 20),
				"huge" => (16L << 20, 128L << 20),
				"gigantic" => (128L << 20, long.MaxValue),
				string t => Span(t, Bytes)
			};
			return span == null ? Missing("size: needs a number, like size:>10mb or size:1mb..5mb") : new Large(span.Value.From, span.Value.To);
		}

		// What a number says and how far it goes: 10kb is all that is shown as 10 KB.
		private static (long, long)? Bytes(string s)
		{
			int n = 0;
			while (n < s.Length && (char.IsAsciiDigit(s[n]) || s[n] is '.' or ','))
			{
				n++;
			}
			if (n == 0 || !double.TryParse(s.Substring(0, n).Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || v > 1e15)
			{
				return null;
			}
			long unit = s.Substring(n).Trim() switch { "" or "b" or "byte" or "bytes" => 1L, "k" or "kb" => 1L << 10, "m" or "mb" => 1L << 20, "g" or "gb" => 1L << 30, "t" or "tb" => 1L << 40, _ => 0L };
			return unit == 0L ? null : ((long)(v * unit), unit == 1L ? (long)v + 1L : (long)((v + Math.Pow(10.0, -Dots(s.Substring(0, n)))) * unit));
		}

		private static int Dots(string s) => s.IndexOfAny(new[] { '.', ',' }) is int i && i >= 0 ? s.Length - i - 1 : 0;

		// >a, >=a, <a, <=a, =a, a..b, a.. and ..b
		private static (long From, long To)? Span(string s, Func<string, (long From, long To)?> one)
		{
			int dots = s.IndexOf("..", StringComparison.Ordinal);
			if (dots >= 0)
			{
				string a = s.Substring(0, dots), b = s.Substring(dots + 2);
				(long From, long To)? x = a.Length == 0 ? (0L, 0L) : one(a), y = b.Length == 0 ? (0L, long.MaxValue) : one(b);
				return x == null || y == null || (a.Length == 0 && b.Length == 0) ? null : x.Value.From < y.Value.To ? (x.Value.From, y.Value.To) : (y.Value.From, x.Value.To);
			}
			string sign = s.StartsWith(">=", StringComparison.Ordinal) || s.StartsWith("<=", StringComparison.Ordinal) ? s.Substring(0, 2) : s.Length > 0 && s[0] is '>' or '<' or '=' ? s.Substring(0, 1) : "";
			if (one(s.Substring(sign.Length)) is not (long from, long to))
			{
				return null;
			}
			return sign switch { ">" => (from == to - 1L || one == (Func<string, (long, long)?>)Bytes ? from + 1L : to, long.MaxValue), ">=" => (from, long.MaxValue), "<" => (0L, from), "<=" => (0L, to), _ => (from, to) };
		}

		private SeekTest? Date(string s, string word)
		{
			q.Facts = true;
			return Span(s.ToLowerInvariant(), Days) is (long from, long to) ? new When(Edge(from), Edge(to)) : Missing(word + ": needs a day, like " + word + ":today, " + word + ":week, " + word + ":2026-12 or " + word + ":>2026-12-01");
		}

		private static uint Edge(long ticks) => ticks <= 0L ? 0u : ticks >= DateTime.MaxValue.Ticks ? uint.MaxValue : SeekVolume.Seconds(new DateTime(ticks, DateTimeKind.Local));

		private static (long, long)? Days(string s)
		{
			DateTime now = QaNow ?? DateTime.Now, today = now.Date;
			int into = ((int)today.DayOfWeek - (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek + 7) % 7;
			(DateTime, DateTime)? d = s switch
			{
				"today" => (today, today.AddDays(1.0)),
				"yesterday" => (today.AddDays(-1.0), today),
				"week" => (today.AddDays(-6.0), today.AddDays(1.0)),
				"month" => (today.AddDays(-29.0), today.AddDays(1.0)),
				"year" => (today.AddDays(-364.0), today.AddDays(1.0)),
				"hour" => (now.AddHours(-1.0), now.AddMinutes(5.0)),
				"thisweek" => (today.AddDays(-into), today.AddDays(7.0 - into)),
				"lastweek" => (today.AddDays(-into - 7.0), today.AddDays(-into)),
				"thismonth" => (today.AddDays(1.0 - today.Day), today.AddDays(1.0 - today.Day).AddMonths(1)),
				"lastmonth" => (today.AddDays(1.0 - today.Day).AddMonths(-1), today.AddDays(1.0 - today.Day)),
				"thisyear" => (new DateTime(today.Year, 1, 1), new DateTime(today.Year + 1, 1, 1)),
				"lastyear" => (new DateTime(today.Year - 1, 1, 1), new DateTime(today.Year, 1, 1)),
				_ => null
			};
			if (d == null)
			{
				string[] p = s.Split('-', '/', '.');
				int y = 0, m = 1, a = 1;
				bool fits = p.Length is >= 1 and <= 3 && p.All(x => x.Length is > 0 and <= 4 && x.All(char.IsAsciiDigit));
				if (fits && p[0].Length == 4)
				{
					(y, m, a) = (int.Parse(p[0]), p.Length > 1 ? int.Parse(p[1]) : 1, p.Length > 2 ? int.Parse(p[2]) : 1);
				}
				else if (fits && p.Length == 3 && p[2].Length == 4 && DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.None, out DateTime here))
				{
					(y, m, a) = (here.Year, here.Month, here.Day);   // (as it is written in this country)
				}
				if (y is < 1980 or > 2110 || m is < 1 or > 12 || a < 1 || a > DateTime.DaysInMonth(y, m))
				{
					return null;
				}
				DateTime from = new DateTime(y, m, a);
				d = (from, p.Length == 1 ? from.AddYears(1) : p.Length == 2 && p[0].Length == 4 ? from.AddMonths(1) : from.AddDays(1.0));
			}
			return (d.Value.Item1.Ticks, d.Value.Item2.Ticks);
		}

		private SeekTest? In(string s)
		{
			s = s.Replace('/', '\\').Trim().TrimEnd('\\');
			if (s.Length == 0)
			{
				return Missing("in: needs a folder, like in:\"C:\\My folder\"");
			}
			if (s.Length == 2 && s[1] == ':')
			{
				return new On(char.ToUpperInvariant(s[0]));
			}
			return s.Length > 3 && s[1] == ':' ? Way(s, under: true) : Way("\\" + s.Trim('\\') + "\\");
		}

		private SeekPath Way(string s, bool under = false, bool whole = false)
		{
			q.Ways = true;
			return new SeekPath(s, under, whole);
		}
	}

	// The longest piece that every hit has to have in its name; or several, when one of them is enough.
	private static byte[][]? Best(SeekTest? t) => t switch
	{
		Has h => new[] { h.Word },
		HasExact h => new[] { h.Simple },
		Like { Longest: { } l } => new[] { l },
		Ending { Singles: { } ends } => ends,
		Rule { Piece: { } p } => new[] { p },
		All a => a.Parts.Select(Best).Where(w => w != null).OrderBy(w => w!.Length).ThenByDescending(w => w!.Min(x => x.Length)).FirstOrDefault(),
		Any a when a.Parts.Select(Best).ToList() is var all && all.All(w => w != null) && all.Sum(w => w!.Length) <= 8 => all.SelectMany(w => w!).ToArray(),
		_ => null
	};

	// ----- how well a name fits

	// 0 to 4095. The whole name, its beginning, the beginning of a word in it, then anywhere; the user's own files before those of programs and
	// of Windows; what is new, what is short and folders a little more. (The same judgement as in Quick Search.)
	internal unsafe int Score(ref SeekEntry e)
	{
		int best = 0;
		byte* t = e.Text;
		int n = e.Length;
		if (First is { } w)
		{
			best = -200;
			byte one = w[0];
			for (int at = 0, last = n - w.Length; at <= last && best < 600; at++)
			{
				if (SeekText.Low(t[at]) != one || (w.Length > 1 && !SeekText.Begins(t + at, w.Length, w)))
				{
					continue;
				}
				int after = at + w.Length;
				bool whole = after == n || !SeekText.Letter(t[after]);
				int fit;
				if (at == 0)
				{
					fit = after == n ? 1000 : t[after] == '.' && new ReadOnlySpan<byte>(t + after + 1, n - after - 1).IndexOf((byte)'.') < 0 ? 960 : whole ? 840 : 800;
				}
				else
				{
					bool begins = !SeekText.Letter(t[at - 1]) || (t[at] is >= (byte)'A' and <= (byte)'Z' && t[at - 1] is >= (byte)'a' and <= (byte)'z');
					fit = begins ? whole ? 640 : 600 : 400;
				}
				best = Math.Max(best, fit);
			}
		}
		byte place = e.Item?.Place ?? e.Drive.Names.Traits[e.At].Place;
		int late = e.Item != null ? 80 : e.Drive.Names.Traits[e.At].Late * 80 / 65535;
		best -= place switch { NamesFile.Own => 0, NamesFile.Programs => 90, NamesFile.System => 170, NamesFile.Data => 210, _ => 420 };
		best += (e.Kind & NamesFile.Hidden) != 0 ? -60 : 0;
		best += e.Folder ? 30 : n > 4 && *(uint*)(t + n - 4) is uint end && (end | 0x20202000u) is 0x6578652Eu or 0x6B6E6C2Eu ? 25 : 0;   // .exe .lnk
		return Math.Clamp(best + late - Math.Min(n, 80) / 2 + 1500, 0, 4095);
	}

	// ----- the tests

	internal sealed class All : SeekTest
	{
		private readonly SeekTest[] _all;

		internal All(IEnumerable<SeekTest> all) => _all = all.OrderBy(t => t.Cost).ToArray();

		internal override int Cost => _all.Sum(t => t.Cost);

		internal override IEnumerable<SeekTest> Parts => _all;

		internal override bool Is(ref SeekEntry e)
		{
			foreach (SeekTest t in _all)
			{
				if (!t.Is(ref e))
				{
					return false;
				}
			}
			return true;
		}
	}

	internal sealed class Any(List<SeekTest> all) : SeekTest
	{
		internal override int Cost => all.Sum(t => t.Cost);

		internal override IEnumerable<SeekTest> Parts => all;

		internal override bool Is(ref SeekEntry e)
		{
			foreach (SeekTest t in all)
			{
				if (t.Is(ref e))
				{
					return true;
				}
			}
			return false;
		}
	}

	private sealed class Not(SeekTest t) : SeekTest
	{
		internal override int Cost => t.Cost;

		internal override IEnumerable<SeekTest> Parts => new[] { t };

		internal override bool Is(ref SeekEntry e) => !t.Is(ref e);
	}

	internal sealed class Has(byte[] word) : SeekTest
	{
		internal byte[] Word => word;

		internal override int Cost => 4;

		internal override unsafe bool Is(ref SeekEntry e) => NameQuery.Next(e.Text, 0, e.Length, word) >= 0;
	}

	private sealed class HasExact : SeekTest
	{
		private readonly byte[] _word;

		internal readonly byte[] Simple;

		internal HasExact(string s) => (_word, Simple) = (Encoding.UTF8.GetBytes(s), Encoding.UTF8.GetBytes(NameQuery.Fold(s)));

		internal override int Cost => 5;

		internal override unsafe bool Is(ref SeekEntry e)
		{
			byte* t = e.Raw(out int n);
			return new ReadOnlySpan<byte>(t, n).IndexOf(_word) >= 0;
		}
	}

	private sealed class Like(byte[] pattern, bool exact) : SeekTest
	{
		// (an ending alone is the usual case)
		private readonly byte[]? _ends = !exact && pattern.Length > 1 && pattern[0] == '*' && pattern.AsSpan(1).IndexOfAny((byte)'*', (byte)'?') < 0 ? pattern.AsSpan(1).ToArray() : null;

		internal byte[]? Longest
		{
			get
			{
				string s = Encoding.UTF8.GetString(pattern);
				string best = s.Split('*', '?').OrderByDescending(p => p.Length).First();
				return best.Length == 0 ? null : Encoding.UTF8.GetBytes(NameQuery.Fold(best));
			}
		}

		internal override int Cost => 6;

		internal override unsafe bool Is(ref SeekEntry e)
		{
			if (_ends != null)
			{
				return SeekText.Ends(e.Text, e.Length, _ends);
			}
			int n = e.Length;
			byte* t = exact ? e.Raw(out n) : e.Text;
			return SeekText.Glob(t, n, pattern, exact);
		}
	}

	private sealed class Rule : SeekTest
	{
		private readonly Regex _rule;

		internal readonly byte[]? Piece;

		internal Rule(string pattern, Regex rule) => (_rule, Piece) = (rule, Plain(pattern));

		private const int Enough = 20;   // so many names that it did not come to an end with, and it is given up

		private int _late;

		internal bool Gave => System.Threading.Volatile.Read(ref _late) >= Enough;

		internal override int Cost => 200;

		// The longest run of plain letters that the pattern cannot do without. null when that is not plain to see.
		private static byte[]? Plain(string p)
		{
			if (p.AsSpan().IndexOfAny('|', '(', '[') >= 0)
			{
				return null;
			}
			string best = "", run = "";
			for (int i = 0; i <= p.Length; i++)
			{
				char c = i < p.Length ? p[i] : '\0', next = i + 1 < p.Length ? p[i + 1] : '\0';
				bool plain = char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or ' ';
				if (c == '\\' && next != '\0' && !char.IsLetterOrDigit(next))
				{
					(c, plain) = (next, true);   // (\. is a dot)
					i++;
					next = i + 1 < p.Length ? p[i + 1] : '\0';
				}
				else if (c == '\\')
				{
					if (next is 'x' or 'u' or 'c' or 'p' or 'P' or 'k' || char.IsAsciiDigit(next))
					{
						return null;
					}
					i++;
				}
				else if (c == '{')
				{
					i = Math.Max(i, p.IndexOf('}', i));
				}
				bool sure = plain && next is not ('?' or '*' or '{');
				run = sure ? run + c : "";
				best = run.Length > best.Length ? run : best;
				if (sure && next == '+')
				{
					run = "";
				}
			}
			return best.Length < 2 ? null : Encoding.UTF8.GetBytes(best.ToLowerInvariant());
		}

		[SkipLocalsInit]
		internal override unsafe bool Is(ref SeekEntry e)
		{
			if (_late >= Enough)
			{
				return false;
			}
			byte* t = e.Raw(out int n);
			char* c = stackalloc char[1024];
			int m = Encoding.UTF8.GetChars(t, Math.Min(n, 1000), c, 1024);
			try
			{
				return _rule.IsMatch(new ReadOnlySpan<char>(c, m));
			}
			catch (RegexMatchTimeoutException)
			{
				System.Threading.Interlocked.Increment(ref _late);
				return false;   // (a pattern that never comes to an end with this name)
			}
		}
	}

	internal sealed class Ending : SeekTest
	{
		private readonly HashSet<ulong> _all;

		private readonly ulong _one;

		internal byte[][]? Singles { get; }

		internal Ending(string[] all)
		{
			_all = all.Length == 0 ? new HashSet<ulong> { 0uL } : all.Select(SeekText.End).ToHashSet();
			_one = _all.Count == 1 ? _all.First() : 0uL;
			Singles = all.Length is > 0 and <= 4 ? all.Select(e => Encoding.UTF8.GetBytes("." + NameQuery.Fold(e))).ToArray() : null;
		}

		internal override unsafe bool Is(ref SeekEntry e)
		{
			if (e.Folder)
			{
				return false;
			}
			ulong end = SeekText.End(e.Text, e.Length);
			return _all.Count == 1 ? end == _one : _all.Contains(end);
		}
	}

	private sealed class Large(long from, long to) : SeekTest
	{
		// (without size and date: they are not known, which is not the same as nothing in it)
		internal override bool Is(ref SeekEntry e) => !e.Folder && e.Fact is var f && (f.Size != 0L || f.When != 0u) && f.Size >= from && f.Size < to;
	}

	private sealed class When(uint from, uint to) : SeekTest
	{
		internal override bool Is(ref SeekEntry e) => e.Fact.When is uint w && w != 0u && w >= from && w < to;
	}

	private sealed class Is_(bool folder) : SeekTest
	{
		internal override int Cost => 1;

		internal override bool Is(ref SeekEntry e) => e.Folder == folder;
	}

	private sealed class Hidden_ : SeekTest
	{
		internal override int Cost => 1;

		internal override bool Is(ref SeekEntry e) => (e.Kind & NamesFile.Hidden) != 0;
	}

	internal sealed class On(char letter) : SeekTest
	{
		internal char Letter => letter;

		internal override int Cost => 1;

		internal override bool Is(ref SeekEntry e) => e.Drive.Letter == letter;
	}

	// A file without anything in it, a folder without anything in it.
	private sealed unsafe class Nothing_ : SeekTest
	{
		private SeekRoom[] _has = Array.Empty<SeekRoom>();

		private HashSet<(int, uint)> _items = new HashSet<(int, uint)>();

		internal override void Begin(SeekBase b)
		{
			Dispose();
			_has = b.Drives.Select(d => new SeekRoom(d.Count, zero: true)).ToArray();
			foreach (SeekBase.Drive d in b.Drives)
			{
				byte* has = (byte*)_has[d.No].P;
				nint at = (nint)has;
				Parallel.For(0, (d.Count + 65535) / 65536, SeekOrder.Wide, part =>
				{
					for (int i = part * 65536, end = Math.Min(d.Count, i + 65536); i < end; i++)
					{
						if (!SeekBase.Drive.Is(d.Dead, i) && d.Find(d.Names.Parent[i]) is int p and >= 0)
						{
							((byte*)at)[p] = 1;
						}
					}
				});
			}
			_items = new HashSet<(int, uint)>();
			for (int i = 0; i < b.ItemCount; i++)
			{
				if (!b.Items[i].Gone)
				{
					_items.Add((b.Items[i].In.No, b.Items[i].Parent));
				}
			}
		}

		internal override bool Is(ref SeekEntry e)
		{
			if (!e.Folder)
			{
				return e.Fact is { Size: 0L, When: not 0u };   // (no date: it is not known)
			}
			return (e.At < 0 || ((byte*)_has[e.Drive.No].P)[e.At] == 0) && !_items.Contains((e.Drive.No, e.Item?.Rec ?? e.Drive.Names.Rec[e.At]));
		}

		public override void Dispose()
		{
			foreach (SeekRoom r in _has)
			{
				r.Dispose();
			}
			_has = Array.Empty<SeekRoom>();
		}
	}
}

internal sealed class SeekGroup(int group) : SeekTest
{
	internal int Group => group;

	internal override unsafe bool Is(ref SeekEntry e) => SeekGroups.Of(e.Text, e.Length, e.Kind) == group;
}

// A part of a path: "work\2026" is anything with "work" at the end of one folder's name and "2026" at the beginning of what is in it, and
// everything below. What is found out about a folder is kept for all that lies in it, so a path costs hardly more than a name.
internal sealed unsafe class SeekPath : SeekTest
{
	private readonly byte[][] _parts;

	private readonly bool _under, _whole, _below;

	private SeekRoom[] _known = Array.Empty<SeekRoom>();   // of every place in a list: 0 not asked yet, 1 no, 2 yes

	private SeekBase _in = null!;

	internal override int Cost => 20;

	// under: the path from the drive on, and only what is in that folder. whole: a pattern for any one part of the path.
	internal SeekPath(string path, bool under = false, bool whole = false)
	{
		string s = NameQuery.Fold(path.Replace('/', '\\'));
		_under = under;
		_whole = whole && !s.Contains('\\');
		List<byte[]> parts = s.Split('\\').Select(Encoding.UTF8.GetBytes).ToList();
		if (!under && !_whole)
		{
			// (a backslash at the beginning or at the end is the edge of a folder's name; at the end: what is in it)
			bool edge = parts[0].Length == 0;
			_below = parts[^1].Length == 0;
			parts.RemoveAll(p => p.Length == 0);
			if (!edge)
			{
				parts[0] = Star(parts[0], before: true);
			}
			if (!_below)
			{
				parts[^1] = Star(parts[^1], before: false);
			}
		}
		_parts = parts.ToArray();
	}

	private static byte[] Star(byte[] p, bool before) => before ? p.Prepend((byte)'*').ToArray() : p.Append((byte)'*').ToArray();

	internal override void Begin(SeekBase b)
	{
		Dispose();
		_in = b;
		_known = b.Drives.Select(d => new SeekRoom(d.Count, zero: true)).ToArray();
	}

	internal override bool Is(ref SeekEntry e) => Above(e.Drive, e.Parent, 0) || (!_under && !_below && Here(e.Drive, e.Text, e.Length, e.Parent));

	// A folder or something above it fits.
	private bool Above(SeekBase.Drive d, uint rec, int deep)
	{
		if (rec == Volume.Root || deep > 200)
		{
			return false;
		}
		int i = d.Find(rec);
		if (i >= 0 && !SeekBase.Drive.Is(d.Dead, i))
		{
			byte* known = (byte*)_known[d.No].P;
			if (known[i] == 0)
			{
				byte* t = SeekFacts.Text(d.Names, i, out int n);
				uint parent = d.Names.Parent[i];
				known[i] = Here(d, t, n, parent) || Above(d, parent, deep + 1) ? (byte)2 : (byte)1;
			}
			return known[i] == 2;
		}
		if (d.Fresh.TryGetValue(rec, out int f) && _in.Items[f] is { Gone: false } item)
		{
			return Here(d, item.Text, item.Length, item.Parent) || Above(d, item.Parent, deep + 1);
		}
		return false;
	}

	// The last part fits this name, and the ones before it the folders above.
	private bool Here(SeekBase.Drive d, byte* text, int length, uint parent)
	{
		int k = _parts.Length - 1;
		if (!One(_parts[k], text, length))
		{
			return false;
		}
		if (_whole)
		{
			return true;
		}
		byte* root = stackalloc byte[2];
		while (--k >= 0)
		{
			if (parent == Volume.Root)
			{
				(root[0], root[1]) = ((byte)(d.Letter | 0x20), (byte)':');
				return k == 0 && One(_parts[0], root, 2);
			}
			int r = _in.Number(d, parent);
			if (r < 0)
			{
				return false;
			}
			byte* t = _in.Text(r, out int n);
			if (!One(_parts[k], t, n))
			{
				return false;
			}
			parent = _in.Parent(r);
		}
		return !_under;
	}

	private static bool One(byte[] part, byte* t, int n) => part.AsSpan().IndexOfAny((byte)'*', (byte)'?') < 0 ? SeekText.Equal(t, n, part) : SeekText.Glob(t, n, part);

	public override void Dispose()
	{
		foreach (SeekRoom r in _known)
		{
			r.Dispose();
		}
		_known = Array.Empty<SeekRoom>();
	}
}
