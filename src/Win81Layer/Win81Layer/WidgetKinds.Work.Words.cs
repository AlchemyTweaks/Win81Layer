#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Win81Layer;

// What is meant by a line that was typed: "call the bank tomorrow 18:00", "tea 4 min", "read 300 pages". English and Greek words, with or
// without accents. Only words at the beginning or the end of a line are taken for a day or a time, so "buy the Sunday paper" stays as
// it is; the card shows what it understood while one types.
internal static class WorkWords
{
	// Without accents, small: so that a word is found however it was typed.
	internal static string Plain(string s)
	{
		StringBuilder b = new StringBuilder(s.Length);
		foreach (char c in s.Normalize(NormalizationForm.FormD))
		{
			if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
			{
				char l = char.ToLowerInvariant(c);
				b.Append(l == 'ς' ? 'σ' : l);
			}
		}
		return b.ToString();
	}

	private static readonly string[][] Weekdays =
	{
		new[] { "sunday", "κυριακη" }, new[] { "monday", "δευτερα" }, new[] { "tuesday", "τριτη" }, new[] { "wednesday", "τεταρτη" }, new[] { "thursday", "πεμπτη" }, new[] { "friday", "παρασκευη" }, new[] { "saturday", "σαββατο" }
	};

	private static readonly string[][] Months =
	{
		new[] { "january", "jan", "ιανουαριου", "ιανουαριοσ", "ιαν" }, new[] { "february", "feb", "φεβρουαριου", "φεβρουαριοσ", "φεβ" }, new[] { "march", "mar", "μαρτιου", "μαρτιοσ", "μαρ" }, new[] { "april", "apr", "απριλιου", "απριλιοσ", "απρ" },
		new[] { "may", "μαιου", "μαιοσ", "μαι" }, new[] { "june", "jun", "ιουνιου", "ιουνιοσ", "ιουν" }, new[] { "july", "jul", "ιουλιου", "ιουλιοσ", "ιουλ" }, new[] { "august", "aug", "αυγουστου", "αυγουστοσ", "αυγ" },
		new[] { "september", "sep", "sept", "σεπτεμβριου", "σεπτεμβριοσ", "σεπ" }, new[] { "october", "oct", "οκτωβριου", "οκτωβριοσ", "οκτ" }, new[] { "november", "nov", "νοεμβριου", "νοεμβριοσ", "νοε" }, new[] { "december", "dec", "δεκεμβριου", "δεκεμβριοσ", "δεκ" }
	};

	private static readonly HashSet<string> Before = new HashSet<string>(StringComparer.Ordinal) { "on", "at", "by", "for", "until", "due", "την", "τη", "το", "στισ", "στη", "στην", "στο", "μεχρι", "εωσ", "για", "@" };

	// A weekday at the beginning of a line is the day when one of these stands before it. ("στην πέμπτη δόση", "για τρίτη φορά" are no days.)
	private static readonly HashSet<string> Firm = new HashSet<string>(StringComparer.Ordinal) { "on", "by", "until", "due", "την", "τη", "το", "μεχρι", "εωσ" };

	// After one of these a number is an hour in the line of a timer.
	private static readonly HashSet<string> Until = new HashSet<string>(StringComparer.Ordinal) { "at", "by", "until", "till", "στισ", "στη", "μεχρι", "εωσ", "ωσ", "@" };

	private static readonly Regex TimeShape = new Regex("^(\\d{1,2})(?:([:.])(\\d{2}))?(am|pm|πμ|μμ)?$", RegexOptions.CultureInvariant), Figures = new Regex("^\\d[\\d.:,]*$", RegexOptions.CultureInvariant), DateShape = new Regex("^(\\d{1,2})/(\\d{1,2})(?:/(\\d{2}|\\d{4}))?$", RegexOptions.CultureInvariant);

	// Assumed: the day was not said, it is only the next one with this time, or one that may as well be a word of the task.
	// Whole: the task with the words of its day still in it. Ahead: those of them that stood before it.
	internal readonly record struct Due(string Text, DateTime? Day, int? At, bool Assumed = false, string Whole = "", string Ahead = "");

	// The day and the time in a task, and the task without them.
	internal static Due Task(string typed, DateTime now)
	{
		List<string> words = typed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
		string all = string.Join(" ", words), ahead = "", behind = "";
		DateTime? day = null;
		int? at = null;
		bool assumed = false;
		// from the end: one day and one time, in any order
		for (int round = 0; round < 2 && words.Count > 0; round++)
		{
			int took = 0;
			bool dated = false;
			if (at == null && TimeAt(words, fromEnd: true, out took) is int t)
			{
				at = t;
			}
			else if (day == null && DayAt(words, fromEnd: true, now.Date, out took) is DateTime d)
			{
				(day, dated) = (d, true);
			}
			else
			{
				break;
			}
			int keep = words.Count - took;
			while (keep > 1 && Before.Contains(Plain(words[keep - 1])))
			{
				keep--;
			}
			behind = dated ? " " + string.Join(" ", words.Skip(keep)) : behind;
			words.RemoveRange(keep, words.Count - keep);
		}
		// "tomorrow 18:00 call the bank"
		bool timed = false;
		for (int round = 0; round < 2 && words.Count > 1; round++)
		{
			int skip = Before.Contains(Plain(words[0])) ? 1 : 0, took = 0;
			List<string> rest = words.GetRange(skip, words.Count - skip);
			if (day == null && DayAt(rest, fromEnd: false, now.Date, out took) is DateTime d)
			{
				if (IsWeekday(rest[0]) && rest.Count > 1 && char.IsAsciiDigit(rest[1][0]) && DayAt(rest.Skip(1).ToList(), fromEnd: false, now.Date, out int more) is DateTime date)
				{
					(d, took) = (date, took + more);   // "Tuesday 5/1 dentist"
				}
				else if (IsWeekday(rest[0]) && !(timed || (skip == 1 && Firm.Contains(Plain(words[0]))) || Apart(rest)))
				{
					// "Friday report", "Τρίτη δόση" (the third instalment): it may be a word of the task, so it stays where it is
					(day, assumed) = at == null ? (day, false) : (d, true);
					break;
				}
				day = d;
				ahead = string.Join(" ", words.Take(skip + took)) + " ";
			}
			else if (at == null && TimeAt(rest, fromEnd: false, out took) is int t)
			{
				at = t;
				timed = true;
			}
			else if (at == null && ahead.Length > 0 && HourAfter(words[0], words[1]) is int hour)
			{
				(at, took) = (hour, 1);   // "Friday at 6 dentist": beside its day it is the hour ("at 6 dentist" alone stays as it is)
			}
			else
			{
				break;
			}
			words.RemoveRange(0, skip + took);
		}
		string text = string.Join(" ", words).Trim(' ', ',', ':', '-');
		if (text.Length == 0)
		{
			return new Due(all, null, null);   // nothing but a day: it is the task itself
		}
		if (at is int m && day == null)
		{
			(day, assumed) = (now.Date.AddMinutes(m) > now ? now.Date : now.Date.AddDays(1.0), true);
		}
		return new Due(text, day, at, assumed, ahead + text + behind, ahead);
	}

	private static bool IsWeekday(string word)
	{
		string w = Plain(word).TrimEnd('.', ',', ':');
		return Array.Exists(Weekdays, d => d.Contains(w));
	}

	// Set apart from what follows, as a day is: "Friday: ...", "Friday, ...", "Friday - ...", "Friday 18:00 ...", "Friday at 6 ...".
	private static bool Apart(List<string> words)
	{
		if (words[0][^1] is ':' or ',' || (words.Count > 1 && words[1] is "-" or "\u2013" or ":"))
		{
			return true;
		}
		List<string> next = words.Skip(words.Count > 2 && Before.Contains(Plain(words[1])) ? 2 : 1).ToList();
		return TimeAt(next, fromEnd: false, out _) != null || (words.Count > 2 && HourAfter(words[1], words[2]) != null);
	}

	// Without accents and without the dots of "p.m." and "μ.μ."
	private static string Tight(string word) => Plain(word).TrimEnd('.', ',').Replace("a.m", "am").Replace("p.m", "pm").Replace("π.μ", "πμ").Replace("μ.μ", "μμ");

	// An hour of the day in minutes: 18:30, 6pm, 6.30pm. Bare: a word before it says that it is an hour, so 18 and 18.30 are too.
	private static int? HourOf(string w, bool bare = false)
	{
		Match m = TimeShape.Match(w);
		string half = m.Groups[4].Value;
		if (!m.Success || (!bare && half.Length == 0 && m.Groups[2].Value != ":"))
		{
			return null;
		}
		int h = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), min = m.Groups[3].Success ? int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : 0;
		if (half.Length > 0)
		{
			if (h is < 1 or > 12)
			{
				return null;
			}
			h = h % 12 + (half is "pm" or "μμ" ? 12 : 0);
		}
		return h <= 23 && min <= 59 ? h * 60 + min : null;
	}

	// "at 6", "@ 18.30", "στις 6", "στη 1": the word before a number says that it is an hour. (Only one o'clock has στη: "στη 4" is a place.)
	private static int? HourAfter(string lead, string word) => Plain(lead) is var l && l is "at" or "@" or "στισ" or "στη" && HourOf(Tight(word), bare: true) is int m && (l != "στη" || m / 60 == 1) ? m : null;

	private static int? TimeAt(List<string> words, bool fromEnd, out int took)
	{
		took = 0;
		if (words.Count == 0)
		{
			return null;
		}
		string last = Tight(words[fromEnd ? words.Count - 1 : 0]), prior = fromEnd && words.Count > 1 ? Plain(words[^2]) : "", next = !fromEnd && words.Count > 1 ? Tight(words[1]) : "";
		if (HourOf(last) is int t)
		{
			took = 1;
			return t;
		}
		// "at 6", "στις 6", "6 pm"
		if (fromEnd && last is "am" or "pm" or "πμ" or "μμ" && HourOf(prior + last) is int apart)
		{
			took = 2;
			return apart;
		}
		if (!fromEnd && next is "am" or "pm" or "πμ" or "μμ" && HourOf(last + next) is int apart2)
		{
			took = 2;
			return apart2;
		}
		if (fromEnd && HourAfter(prior, last) is int hour)
		{
			took = 2;
			return hour;
		}
		return null;
	}

	private static DateTime? DayAt(List<string> words, bool fromEnd, DateTime today, out int took)
	{
		took = 0;
		if (words.Count == 0)
		{
			return null;
		}
		string At(int i) => i < words.Count ? Plain(words[fromEnd ? words.Count - 1 - i : i]).TrimEnd('.', ',', ':') : "";
		string one = At(0), two = At(1), three = At(2);
		int days = one switch { "today" or "σημερα" => 0, "tomorrow" or "αυριο" => 1, "μεθαυριο" => 2, _ => -1 };
		if (days >= 0)
		{
			took = 1;
			return today.AddDays(days);
		}
		// "next week", "in 3 days", "σε 3 μέρες"
		(string a, string b, string c) = fromEnd ? (three, two, one) : (one, two, three);
		(string p, string q) = fromEnd ? (two, one) : (one, two);
		if ((p == "next" && q == "week") || (p == "επομενη" && q == "εβδομαδα"))
		{
			took = 2;
			return today.AddDays(((int)DayOfWeek.Monday - (int)today.DayOfWeek + 6) % 7 + 1);
		}
		if (a is "in" or "σε" && int.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n is > 0 and < 1000)
		{
			int by = c switch { "day" or "days" or "μερα" or "μερεσ" or "ημερεσ" => 1, "week" or "weeks" or "εβδομαδα" or "εβδομαδεσ" => 7, _ => 0 };
			if (by > 0)
			{
				took = 3;
				return today.AddDays(n * by);
			}
		}
		for (int d = 0; d < 7; d++)
		{
			if (Weekdays[d].Contains(one))
			{
				if (d == 3 && words[fromEnd ? words.Count - 1 : 0].Normalize(NormalizationForm.FormC).StartsWith("τέ", StringComparison.OrdinalIgnoreCase))
				{
					break;   // Τέταρτη is the fourth, Τετάρτη is Wednesday
				}
				took = fromEnd && two is "next" or "επομενη" or "επομενο" ? 2 : 1;
				int away = (d - (int)today.DayOfWeek + 7) % 7;
				return today.AddDays(away == 0 ? 7 : away);
			}
		}
		if (DateShape.Match(one) is { Success: true } m)
		{
			int x = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), y = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
			if (MonthFirst)
			{
				(x, y) = (y, x);
			}
			int? year = m.Groups[3].Success ? int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : null;
			if (Make(x, y, year < 100 ? 2000 + year : year, today) is DateTime date)
			{
				took = 1;
				return date;
			}
		}
		// "12 January", "January 12"
		int month = Array.FindIndex(Months, k => k.Contains(q)) + 1, number;
		if (month > 0 && int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out number) && Make(number, month, null, today) is DateTime e)
		{
			took = 2;
			return e;
		}
		month = Array.FindIndex(Months, k => k.Contains(p)) + 1;
		if (month > 0 && int.TryParse(q, NumberStyles.None, CultureInfo.InvariantCulture, out number) && Make(number, month, null, today) is DateTime f)
		{
			took = 2;
			return f;
		}
		return null;
	}

	// The next time there is such a day, if no year was said.
	private static DateTime? Make(int day, int month, int? year, DateTime today)
	{
		if (month is < 1 or > 12 || day < 1 || year is < 2000 or > 2200)
		{
			return null;
		}
		for (int y = year ?? today.Year; y <= (year ?? today.Year + 4); y++)
		{
			if (day <= DateTime.DaysInMonth(y, month) && (year != null || new DateTime(y, month, day) >= today))
			{
				return new DateTime(y, month, day);
			}
		}
		return null;
	}

	private static bool MonthFirst => CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern.StartsWith('M');

	// ----- and back into words

	// A date as it is read above: in the order of this language, and with the year when it would be taken for another one without it.
	internal static string Date(DateTime day, DateTime today) => (MonthFirst ? day.Month + "/" + day.Day : day.Day + "/" + day.Month) + (Make(day.Day, day.Month, null, today) == day.Date ? "" : "/" + day.Year);

	// "HH:mm" as minutes
	internal static int? Time(string? at) => at is { Length: 5 } && at[2] == ':' && int.TryParse(at.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int h) && int.TryParse(at.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out int m) && h < 24 && m < 60 ? h * 60 + m : null;

	internal static string TimeKey(int minutes) => (minutes / 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (minutes % 60).ToString("00", CultureInfo.InvariantCulture);

	// As the user's clock shows it. (24:00 is the end of the day.)
	internal static string Clock(int minutes) => DateTime.MinValue.AddMinutes(minutes % 1440).ToString("t", CultureInfo.CurrentCulture);

	internal static string Day(DateTime day, DateTime today)
	{
		int away = (int)(day.Date - today.Date).TotalDays;
		return away switch
		{
			0 => "Today",
			1 => "Tomorrow",
			-1 => "Yesterday",
			> 1 and < 7 => Cap(day.ToString("dddd", CultureInfo.CurrentCulture)),
			< -1 and > -7 => -away + " days ago",
			_ => day.ToString(day.Year == today.Year || Math.Abs(away) < 200 ? "d MMM" : "d MMM yyyy", CultureInfo.CurrentCulture)
		};
	}

	internal static string Cap(string s) => s.Length == 0 ? s : char.ToUpper(s[0], CultureInfo.CurrentCulture) + s.Substring(1);

	// ----- lengths of time

	private static readonly Dictionary<string, int> Units = new Dictionary<string, int>(StringComparer.Ordinal)
	{
		["h"] = 3600, ["hr"] = 3600, ["hrs"] = 3600, ["hour"] = 3600, ["hours"] = 3600, ["ω"] = 3600, ["ωρα"] = 3600, ["ωρεσ"] = 3600,
		["m"] = 60, ["min"] = 60, ["mins"] = 60, ["minute"] = 60, ["minutes"] = 60, ["λ"] = 60, ["λεπτο"] = 60, ["λεπτα"] = 60,
		["s"] = 1, ["sec"] = 1, ["secs"] = 1, ["second"] = 1, ["seconds"] = 1, ["δ"] = 1, ["δευτ"] = 1, ["δευτερολεπτα"] = 1
	};

	private static readonly Regex Part = new Regex("^(\\d{1,4}(?:[.,]\\d{1,2})?)([\\p{L}]*)$", RegexOptions.CultureInvariant), Count = new Regex("^(\\d{1,3}):(\\d{2})(?::(\\d{2}))?$", RegexOptions.CultureInvariant);

	internal const int Longest = 99 * 3600;

	// A timer as it was typed. End: it was an hour of the clock and not a length; that moment, UTC.
	internal readonly record struct Run(int Seconds, string Name, DateTime? End);

	// "10 tea", "tea 4 min", "1h 20m report", "1:30 egg" (as a timer shows it), "call at 18:30" (until then). Seconds and a name.
	internal static (int Seconds, string Name)? Timer(string typed, DateTime now) => Counted(typed, now) is { } t ? (t.Seconds, t.Name) : null;

	internal static Run? Counted(string typed, DateTime now, TimeZoneInfo? zone = null)
	{
		List<string> words = typed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
		if (words.Count == 0)
		{
			return null;
		}
		double seconds = 0.0;
		int from = -1, to = -1;
		DateTime? until = null;
		for (int i = 0; i < words.Count && from < 0; i++)
		{
			string w = Tight(words[i]);
			if (Lengths(words, i, out to) is > 0.0 and double length)
			{
				(from, seconds) = (i, length);
			}
			// "call at 11", "until 18:30", "μέχρι τις 6 μ.μ.": an hour of the day, never eleven minutes
			else if (i > 0 && Figures.IsMatch(w.TrimEnd('a', 'p', 'm', 'π', 'μ')) && Lead(i) is int lead and >= 0)
			{
				bool half = i + 1 < words.Count && Tight(words[i + 1]) is "am" or "pm" or "πμ" or "μμ";
				// "look at 3 emails 10 min": a number with nothing that makes it an hour is none when the line says how long
				if (!half && w.All(char.IsAsciiDigit) && Enumerable.Range(i + 1, words.Count - i - 1).FirstOrDefault(n => Lengths(words, n, out _) > 0.0) is int said and > 0)
				{
					i = said - 1;
					continue;
				}
				if (HourOf(half ? w + Tight(words[i + 1]) : w, bare: true) is not int hour)
				{
					return null;   // (there is no such hour)
				}
				DateTime end = now.Date.AddMinutes(hour);
				until = Utc(end > now ? end : end.AddDays(1.0), zone);
				seconds = Math.Ceiling((until.Value - Utc(now, zone)).TotalSeconds);
				(from, to) = (lead, i + (half ? 2 : 1));
			}
			else if (Count.Match(w) is { Success: true } c)
			{
				int a = int.Parse(c.Groups[1].Value, CultureInfo.InvariantCulture), b = int.Parse(c.Groups[2].Value, CultureInfo.InvariantCulture);
				seconds = c.Groups[3].Success ? a * 3600 + b * 60 + int.Parse(c.Groups[3].Value, CultureInfo.InvariantCulture) : a * 60 + b;
				(from, to) = (i, i + 1);
			}
		}
		if (from < 0)
		{
			// a number alone is minutes: at the beginning or at the end
			foreach (int i in new[] { 0, words.Count - 1 })
			{
				if (double.TryParse(words[i].Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double m) && m > 0.0)
				{
					seconds = m * 60.0;
					(from, to) = (i, i + 1);
					break;
				}
			}
		}
		if (from < 0 || seconds < 1.0 || seconds > Longest)
		{
			return null;
		}
		string name = Without(words, from, to);
		int whole = (int)Math.Round(seconds);
		return new Run(whole, name.Length > 0 ? name : Length(whole), until);

		// where the words begin that say that an hour follows; -1: none do
		int Lead(int i)
		{
			string one = Plain(words[i - 1]), two = i > 1 ? Plain(words[i - 2]) : "";
			return one == "τισ" && two is "μεχρι" or "εωσ" or "ωσ" or "για" ? i - 2 : Until.Contains(one) ? i - 1 : -1;
		}
	}

	// A moment of the clock here as UTC. (An hour that the clocks leave out in spring is taken as the one after it.)
	private static DateTime Utc(DateTime local, TimeZoneInfo? zone) => zone == null && local.Kind == DateTimeKind.Local ? local.ToUniversalTime() : DateTime.SpecifyKind(local - (zone ?? TimeZoneInfo.Local).GetUtcOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified)), DateTimeKind.Utc);

	// A length with its unit that begins at this word, in seconds: "4 min", "1h 20m". 0: none does. to: the word behind it.
	private static double Lengths(List<string> words, int i, out int to)
	{
		double all = 0.0;
		for (to = i; to < words.Count;)
		{
			if (Part.Match(Plain(words[to])) is not { Success: true } p)
			{
				break;
			}
			string unit = p.Groups[2].Value;
			int took = 1;
			if (unit.Length == 0 && to + 1 < words.Count)
			{
				unit = Plain(words[to + 1]).TrimEnd('.');
				took = 2;
			}
			if (!Units.TryGetValue(unit, out int each))
			{
				break;
			}
			all += double.Parse(p.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture) * each;
			to += took;
		}
		return all;
	}

	internal static bool IsLong(string s) => Lengths(s.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList(), 0, out _) > 0.0;

	// What is left as a name when these words are taken out: "pizza for 12 minutes".
	private static string Without(List<string> words, int from, int to)
	{
		if (from > 0 && Plain(words[from - 1]) is "for" or "in" or "για" or "σε")
		{
			from--;
		}
		return Cap(string.Join(" ", words.Where((_, i) => i < from || i >= to)).Trim(' ', ',', ':', '-'));
	}

	private static readonly Regex Range = new Regex("^(\\d{1,2})(?::(\\d{2}))?[-\u2013](\\d{1,2})(?::(\\d{2}))?$", RegexOptions.CultureInvariant);

	// A block of the day as it was typed; what was not said stays empty. Long: how many minutes. Day: only today or tomorrow, the two days
	// the plan has; another day stays in the name.
	internal readonly record struct Slot(string Name, int? From, int? To, int? Long = null, DateTime? Day = null);

	// "Report 9-11", "Lunch 13:00", "gym 18:00 1h 30m", "Dentist tomorrow 10:00", "Report 90 min".
	internal static Slot Block(string typed, DateTime today)
	{
		// (the two hours of a range belong together however they were typed)
		List<string> words = Regex.Replace(typed, "(?<=\\d)\\s*([-\u2013])\\s*(?=\\d)", "$1").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
		for (int i = words.Count - 1; i >= 0; i--)
		{
			if (Range.Match(words[i]) is not { Success: true } m || !Outside(i, i + 1))
			{
				continue;
			}
			int Read(int h, int n) => int.Parse(m.Groups[h].Value, CultureInfo.InvariantCulture) * 60 + (m.Groups[n].Success ? int.Parse(m.Groups[n].Value, CultureInfo.InvariantCulture) : 0);
			(int from, int to) = (Read(1, 2), Read(3, 4));
			if (to <= from && to <= 720 && from < 720)
			{
				to += 720;   // (11-1)
			}
			if (from < to && to <= 1440)
			{
				words.RemoveAt(i);
				string rest = string.Join(" ", words).Trim(' ', ',', ':', '-');
				Due r = Rest(rest);
				return Of(r.At == null ? r : new Due(rest, null, null)) with { From = from, To = to };
			}
		}
		int? wide = null;
		// (only a number with a unit is a length here: 18:00 is an hour of the day, and "10 emails" are ten emails)
		for (int i = 0; i < words.Count; i++)
		{
			if (Lengths(words, i, out int end) is >= 300.0 and <= 86400.0 and double seconds && Outside(i, end) && (i == 0 || Plain(words[i - 1]) is not ("in" or "σε")))
			{
				wide = (int)(seconds / 60.0);
				i -= i > 0 && Plain(words[i - 1]) is "for" or "για" ? 1 : 0;
				words.RemoveRange(i, end - i);
				break;
			}
		}
		Due d = wide == null ? Task(string.Join(" ", words), today) : Rest(string.Join(" ", words));
		return Of(d) with { From = d.At, To = d.At is int at && wide is int w ? Math.Min(1440, at + w) : null, Long = wide };

		// without its hours or its length; only a day or an hour may be left, then it has no name
		Due Rest(string s) => s.Length == 0 ? new Due("Block", null, null) : Task("x " + s, today) is { Text: "x" } bare ? bare with { Text = "Block", Whole = "Block" + bare.Whole.Substring(1) } : Task(s, today);

		Slot Of(Due x) => !x.Assumed && x.Day is DateTime day && (day == today || day == today.AddDays(1.0)) ? new Slot(Cap(x.Text), null, null, null, day) : new Slot(Cap(x.Whole.Length > 0 ? x.Whole : x.Text), null, null);

		// at one end of the line, or with only a day or an hour between it and the end
		bool Outside(int from, int to) => Only(words.Take(from)) || Only(words.Skip(to));

		bool Only(IEnumerable<string> some) => string.Join(" ", some) is var s && (s.Length == 0 || Task("x " + s, today).Text == "x");
	}

	// "4:00", "1:20:00"
	internal static string Left(int seconds) => seconds >= 3600
		? seconds / 3600 + ":" + (seconds / 60 % 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (seconds % 60).ToString("00", CultureInfo.InvariantCulture)
		: seconds / 60 + ":" + (seconds % 60).ToString("00", CultureInfo.InvariantCulture);

	// "4 min", "1 h 20 min", "90 s"
	internal static string Length(int seconds)
	{
		if (seconds < 60)
		{
			return seconds + " s";
		}
		int h = seconds / 3600, m = seconds / 60 % 60, s = seconds % 60;
		return string.Join(" ", new[] { h > 0 ? h + " h" : "", m > 0 ? m + " min" : "", s > 0 && h == 0 ? s + " s" : "" }.Where(x => x.Length > 0));
	}

	// ----- numbers

	// (some languages part the thousands with a narrow space or an apostrophe)
	private static readonly Regex Amount = new Regex("^([^\\d\\p{L}]?)(\\d(?:[\\d.,]|[\u00A0\u202F\u2009\u2019'](?=\\d))*)(\\D*)$", RegexOptions.CultureInvariant);

	// "read 300 pages", "12/300 pages read", "save 1.500 €"; without a number it is a share of a hundred.
	internal static (string Name, double Done, double Whole, string Unit)? Goal(string typed) => Goal(typed, out _);

	internal static (string Name, double Done, double Whole, string Unit)? Goal(string typed, out bool counted)
	{
		counted = false;
		List<string> words = typed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
		if (words.Count == 0)
		{
			return null;
		}
		// the number that has a unit first: in "read in 2027 12 books" the year is no goal
		foreach (int i in Enumerable.Range(0, words.Count).OrderBy(i => Amount.Match(words[i]) is { Success: true } a && a.Groups[1].Length + a.Groups[3].Length == 0 && (i + 1 == words.Count || Counts(words[i + 1]))))
		{
			string w = words[i];
			double done = 0.0;
			if (w.IndexOf('/') is > 0 and int over && Number(w.Substring(0, over)) is double had)
			{
				done = had;
				w = w.Substring(over + 1);
			}
			if (Amount.Match(w) is not { Success: true } m || Number(m.Groups[2].Value.TrimEnd('.', ',')) is not double whole || whole <= 0.0)
			{
				continue;
			}
			string unit = m.Groups[3].Value.Trim() + m.Groups[1].Value;
			int took = 1;
			if (unit.Length == 0 && i + 1 < words.Count && !Counts(words[i + 1]))
			{
				unit = words[i + 1];
				took = 2;
			}
			counted = true;
			words.RemoveRange(i, took);
			string name = Cap(string.Join(" ", words).Trim(' ', ',', ':', '-'));
			return (name.Length > 0 ? name : Cap(unit.Length > 0 ? unit : "Goal"), Math.Min(done, whole), whole, unit);
		}
		return (Cap(string.Join(" ", words)), 0.0, 100.0, "%");

		static bool Counts(string w) => Amount.IsMatch(w.Substring(w.IndexOf('/') + 1));
	}

	private static readonly Regex Thousands = new Regex("^[1-9]\\d{0,2}(?:\\.\\d{3})+$|^[1-9]\\d{0,2}(?:,\\d{3})+$", RegexOptions.CultureInvariant);

	// As a person writes it: 1.500 and 1,500 are thousands, 1,5 and 1.5 are not.
	internal static double? Number(string s)
	{
		try
		{
			double d = CalcReader.Number(Thousands.IsMatch(s) ? s.Replace(".", "").Replace(",", "") : s).Double;
			return double.Parse(d.ToString("G14", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);   // (42.2 and not 42.199999999999996)
		}
		catch (Exception ex) when (ex is CalcTrouble or FormatException or ArgumentException)
		{
			return null;
		}
	}

	// One letter for a weekday, as the calendar of this language has it.
	internal static string Letter(DateTime day) => CultureInfo.CurrentCulture.DateTimeFormat.GetShortestDayName(day.DayOfWeek) is { Length: > 0 } n ? n.Substring(0, 1).ToUpper(CultureInfo.CurrentCulture) : "";

	// The same to be written on: without signs between the thousands.
	internal static string Bare(double d) => d.ToString("0.##", CultureInfo.CurrentCulture);

	internal static string Number(double d) => d.ToString(Math.Abs(d) < 1000.0 ? "0.##" : "#,0.#", CultureInfo.CurrentCulture);
}
