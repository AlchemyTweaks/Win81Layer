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

	private static readonly Regex TimeShape = new Regex("^(\\d{1,2}):(\\d{2})(am|pm|πμ|μμ)?$", RegexOptions.CultureInvariant), HourShape = new Regex("^(\\d{1,2})(am|pm|πμ|μμ)$", RegexOptions.CultureInvariant), DateShape = new Regex("^(\\d{1,2})/(\\d{1,2})(?:/(\\d{2}|\\d{4}))?$", RegexOptions.CultureInvariant);

	internal readonly record struct Due(string Text, DateTime? Day, int? At);

	// The day and the time in a task, and the task without them.
	internal static Due Task(string typed, DateTime now)
	{
		List<string> words = typed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
		string all = string.Join(" ", words);
		DateTime? day = null;
		int? at = null;
		// from the end: one day and one time, in any order
		for (int round = 0; round < 2 && words.Count > 0; round++)
		{
			int took = 0;
			if (at == null && TimeAt(words, fromEnd: true, out took) is int t)
			{
				at = t;
			}
			else if (day == null && DayAt(words, fromEnd: true, now.Date, out took) is DateTime d)
			{
				day = d;
			}
			else
			{
				break;
			}
			words.RemoveRange(words.Count - took, took);
			while (words.Count > 1 && Before.Contains(Plain(words[^1])))
			{
				words.RemoveAt(words.Count - 1);
			}
		}
		// "tomorrow 18:00 call the bank"
		for (int round = 0; round < 2 && words.Count > 1; round++)
		{
			int skip = Before.Contains(Plain(words[0])) ? 1 : 0, took = 0;
			List<string> rest = words.GetRange(skip, words.Count - skip);
			if (day == null && DayAt(rest, fromEnd: false, now.Date, out took) is DateTime d)
			{
				day = d;
			}
			else if (at == null && TimeAt(rest, fromEnd: false, out took) is int t)
			{
				at = t;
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
			day = now.Date.AddMinutes(m) > now ? now.Date : now.Date.AddDays(1.0);
		}
		return new Due(text, day, at);
	}

	private static int? TimeAt(List<string> words, bool fromEnd, out int took)
	{
		took = 0;
		if (words.Count == 0)
		{
			return null;
		}
		string last = Plain(words[fromEnd ? words.Count - 1 : 0]).TrimEnd('.', ','), prior = fromEnd && words.Count > 1 ? Plain(words[^2]) : "", next = !fromEnd && words.Count > 1 ? Plain(words[1]) : "";
		if (Shape(last) is int t)
		{
			took = 1;
			return t;
		}
		// "at 6", "στις 6", "6 pm"
		if (fromEnd && last is "am" or "pm" or "πμ" or "μμ" && Shape(prior + last) is int apart)
		{
			took = 2;
			return apart;
		}
		if (!fromEnd && next is "am" or "pm" or "πμ" or "μμ" && Shape(last + next) is int apart2)
		{
			took = 2;
			return apart2;
		}
		if (fromEnd && prior is "at" or "στισ" or "@" && int.TryParse(last, NumberStyles.None, CultureInfo.InvariantCulture, out int hour) && hour is >= 0 and <= 23)
		{
			took = 2;
			return hour * 60;
		}
		return null;

		static int? Shape(string w)
		{
			Match m = TimeShape.Match(w);
			if (!m.Success)
			{
				m = HourShape.Match(w);
				if (!m.Success)
				{
					return null;
				}
			}
			bool clock = m.Groups.Count > 3;
			int h = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), min = clock ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
			string half = m.Groups[clock ? 3 : 2].Value;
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
				took = fromEnd && two is "next" or "επομενη" or "επομενο" ? 2 : 1;
				int away = (d - (int)today.DayOfWeek + 7) % 7;
				return today.AddDays(away == 0 ? 7 : away);
			}
		}
		if (DateShape.Match(one) is { Success: true } m)
		{
			int x = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), y = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
			if (CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern.StartsWith('M'))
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

	// ----- and back into words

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

	// "10 tea", "tea 4 min", "1h 20m report", "1:30 egg" (as a timer shows it), "call at 18:30" (until then). Seconds and a name.
	internal static (int Seconds, string Name)? Timer(string typed, DateTime now)
	{
		List<string> words = typed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
		if (words.Count == 0)
		{
			return null;
		}
		double seconds = 0.0;
		int from = -1, to = -1;
		for (int i = 0; i < words.Count; i++)
		{
			string w = Plain(words[i]);
			if (i > 0 && Plain(words[i - 1]) is "at" or "στισ" or "@" or "until" or "μεχρι" && Time(w.Length == 4 ? "0" + w : w) is int clock)
			{
				DateTime end = now.Date.AddMinutes(clock);
				seconds = Math.Ceiling(((end > now ? end : end.AddDays(1.0)) - now).TotalSeconds);
				(from, to) = (i - 1, i + 1);
				break;
			}
			if (Count.Match(w) is { Success: true } c)
			{
				int a = int.Parse(c.Groups[1].Value, CultureInfo.InvariantCulture), b = int.Parse(c.Groups[2].Value, CultureInfo.InvariantCulture);
				seconds = c.Groups[3].Success ? a * 3600 + b * 60 + int.Parse(c.Groups[3].Value, CultureInfo.InvariantCulture) : a * 60 + b;
				(from, to) = (i, i + 1);
				break;
			}
			if (Part.Match(w) is { Success: true } p)
			{
				string unit = p.Groups[2].Value;
				int took = 1;
				if (unit.Length == 0 && i + 1 < words.Count && Units.ContainsKey(Plain(words[i + 1]).TrimEnd('.')))
				{
					unit = Plain(words[i + 1]).TrimEnd('.');
					took = 2;
				}
				if (unit.Length > 0 && Units.TryGetValue(unit, out int each))
				{
					if (from >= 0 && to != i)
					{
						break;
					}
					seconds += double.Parse(p.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture) * each;
					from = from < 0 ? i : from;
					to = i + took;
					i += took - 1;
				}
			}
			else if (from >= 0)
			{
				break;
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
		if (from > 0 && Plain(words[from - 1]) is "for" or "in" or "για" or "σε")
		{
			from--;
		}
		words.RemoveRange(from, to - from);
		string name = Cap(string.Join(" ", words).Trim(' ', ',', ':', '-'));
		int whole = (int)Math.Round(seconds);
		return (whole, name.Length > 0 ? name : Length(whole));
	}

	private static readonly Regex Hour = new Regex("^\\d{1,2}:\\d{2}$", RegexOptions.CultureInvariant);

	private static readonly Regex Range = new Regex("^(\\d{1,2})(?::(\\d{2}))?[-\u2013](\\d{1,2})(?::(\\d{2}))?$", RegexOptions.CultureInvariant);

	// "Report 9-11", "Lunch 13:00", "gym 18:00 1h 30m": a block of the day. What is not said stays empty.
	internal static (string Name, int? From, int? To) Block(string typed)
	{
		// (the two hours of a range belong together however they were typed)
		List<string> words = Regex.Replace(typed, "(?<=\\d)\\s*([-\u2013])\\s*(?=\\d)", "$1").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
		foreach (int i in new[] { words.Count - 1, 0 })
		{
			if (i >= 0 && i < words.Count && Range.Match(words[i]) is { Success: true } m)
			{
				int Read(int h, int n) => int.Parse(m.Groups[h].Value, CultureInfo.InvariantCulture) * 60 + (m.Groups[n].Success ? int.Parse(m.Groups[n].Value, CultureInfo.InvariantCulture) : 0);
				(int from, int to) = (Read(1, 2), Read(3, 4));
				if (to <= from && to <= 720 && from < 720)
				{
					to += 720;   // (11-1)
				}
				if (from < to && to <= 1440)
				{
					words.RemoveAt(i);
					string rest = Cap(string.Join(" ", words).Trim(' ', ',', ':', '-'));
					return (rest.Length > 0 ? rest : "Block", from, to);
				}
			}
		}
		string left = typed;
		int? wide = null;
		// (18:00 is an hour of the day here, not 18 minutes)
		string[] clocks = words.Where(w => Hour.IsMatch(w)).ToArray();
		if (words.Count > 1 && Regex.IsMatch(Plain(typed), "\\d\\s*\\p{L}+\\s*$") && Timer(string.Join(" ", words.Where(w => !Hour.IsMatch(w))), DateTime.Today) is { } t && t.Seconds >= 300)
		{
			(wide, left) = (t.Seconds / 60, t.Name + " " + string.Join(" ", clocks));
		}
		Due d = Task(left, DateTime.Today.AddMilliseconds(-1.0));
		return (Cap(d.Text), d.At, d.At is int at && wide is int w ? Math.Min(1440, at + w) : null);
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

	private static readonly Regex Amount = new Regex("^([^\\d\\p{L}]?)(\\d[\\d.,]*)(\\D*)$", RegexOptions.CultureInvariant);

	// "read 300 pages", "12/300 pages read", "save 1.500 €"; without a number it is a share of a hundred.
	internal static (string Name, double Done, double Whole, string Unit)? Goal(string typed)
	{
		List<string> words = typed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
		if (words.Count == 0)
		{
			return null;
		}
		for (int i = 0; i < words.Count; i++)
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
			if (unit.Length == 0 && i + 1 < words.Count)
			{
				unit = words[i + 1];
				took = 2;
			}
			words.RemoveRange(i, took);
			string name = Cap(string.Join(" ", words).Trim(' ', ',', ':', '-'));
			return (name.Length > 0 ? name : Cap(unit.Length > 0 ? unit : "Goal"), Math.Min(done, whole), whole, unit);
		}
		return (Cap(string.Join(" ", words)), 0.0, 100.0, "%");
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

	internal static string Number(double d) => d.ToString(Math.Abs(d) < 1000.0 ? "0.##" : "#,0.#", CultureInfo.CurrentCulture);
}
