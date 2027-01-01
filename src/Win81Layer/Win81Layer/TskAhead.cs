#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Win81Layer;

// The description of a task that is made again from its copy, or comes from a file. When Windows is to make up for a start that was missed, it
// would do so with one that is long over, as soon as the task is there, at an hour nobody asked for. So the task begins with the next time
// that it would come anyway, and keeps its rhythm.
internal static class TskAhead
{
	private const int Most = 3000;   // days to look ahead (the 29th of February can be eight years away)

	// over: a start that has no next time is switched off.
	internal static string Of(string xml, DateTime now, out bool over)
	{
		over = false;
		XElement top;
		try { top = XElement.Parse(xml, LoadOptions.PreserveWhitespace); } catch (XmlException) { return xml; }   // (the scheduler says what it does not understand)
		if (!TskWords.Yes(top.Element(TskWords.N + "Settings"), "StartWhenAvailable", false))
		{
			return xml;
		}
		bool changed = false;
		foreach (XElement t in top.Element(TskWords.N + "Triggers")?.Elements().ToList() ?? new List<XElement>())
		{
			Match m = Regex.Match(TskWords.V(t, "StartBoundary"), @"^(\d{4}-\d\d-\d\d)T(\d\d:\d\d:\d\d(\.\d+)?)(Z|[+-]\d\d:\d\d)?$");
			if (t.Name.LocalName is not ("CalendarTrigger" or "TimeTrigger") || !TskWords.Yes(t, "Enabled", true) || !m.Success
				|| !DateTime.TryParse(m.Groups[1].Value + "T" + m.Groups[2].Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime start))
			{
				continue;
			}
			// (the boundary may be told by the clock of another place)
			DateTime here = m.Groups[4].Value switch { "" => now, "Z" => now.ToUniversalTime(), var far => now.ToUniversalTime() + TimeSpan.Parse(far.TrimStart('+'), CultureInfo.InvariantCulture) };
			Func<DateTime, bool>? comes = t.Name.LocalName == "TimeTrigger" ? d => d == start.Date : Days(t, start);
			bool ends = DateTime.TryParse(TskWords.V(t, "EndBoundary"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime end);
			end = end.Kind == DateTimeKind.Utc ? end.ToLocalTime() : end;
			if (start > here || comes == null || ends && end <= now || Going(t, comes, start, here))
			{
				continue;
			}
			DateTime? next = t.Name.LocalName == "TimeTrigger" ? null : Enumerable.Range(0, Most).Select(i => here.Date.AddDays(i)).Where(d => d + start.TimeOfDay > here && comes(d)).Select(d => (DateTime?)(d + start.TimeOfDay)).FirstOrDefault();
			if (next is DateTime at && !(ends && now + (at - here) > end))
			{
				t.Element(TskWords.N + "StartBoundary")!.Value = at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T" + m.Groups[2].Value + m.Groups[4].Value;
			}
			else
			{
				Off(t);
				over = true;
			}
			changed = true;
		}
		// (the line before it says how the text is written, and the scheduler reads that)
		int head = xml.StartsWith("<?xml", StringComparison.Ordinal) ? xml.IndexOf("?>", StringComparison.Ordinal) + 2 : 0;
		return changed ? xml.Substring(0, head) + (head > 0 ? "\r\n" : "") + top.ToString(SaveOptions.DisableFormatting) : xml;
	}

	private static void Off(XElement t)
	{
		if (t.Element(TskWords.N + "Enabled") is XElement on)
		{
			on.Value = "false";
			return;
		}
		// (the order is given: after what every kind of start has)
		t.Elements().Last(e => e.Name.LocalName is "Repetition" or "StartBoundary" or "EndBoundary" or "ExecutionTimeLimit").AddAfterSelf(new XElement(TskWords.N + "Enabled", "false"));
	}

	// It started before now and repeats itself until after now: its next time is part of that, and moving it would leave a gap.
	private static bool Going(XElement t, Func<DateTime, bool> comes, DateTime start, DateTime here)
	{
		XElement? again = t.Element(TskWords.N + "Repetition");
		if (TskWords.V(again, "Interval").Length == 0)
		{
			return false;
		}
		TimeSpan lasts;
		try { lasts = XmlConvert.ToTimeSpan(TskWords.V(again, "Duration")); } catch (Exception ex) when (ex is FormatException or OverflowException) { return true; }   // (none: without an end)
		for (DateTime d = here.Date; d >= start.Date && here - (d + start.TimeOfDay) < lasts; d = d.AddDays(-1.0))
		{
			if (d + start.TimeOfDay <= here && comes(d))
			{
				return true;
			}
		}
		return false;
	}

	// On which days it comes, null: nobody here knows.
	private static Func<DateTime, bool>? Days(XElement t, DateTime first)
	{
		static int Every(XElement e, string what) => int.TryParse(TskWords.V(e, what), NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0 ? n : 1;
		static bool In(XElement e, string what, string name, bool usual) => e.Element(TskWords.N + what) is { HasElements: true } all ? all.Element(TskWords.N + name) != null : usual;
		static HashSet<string> Words(XElement e, string what) => e.Element(TskWords.N + what)?.Elements().Select(x => x.Value.Trim()).ToHashSet() ?? new HashSet<string>();
		static bool Month(XElement e, DateTime d) => In(e, "Months", d.ToString("MMMM", CultureInfo.InvariantCulture), true);
		static bool Ends(DateTime d, int days) => d.AddDays(days).Month != d.Month;
		if (t.Element(TskWords.N + "ScheduleByDay") is XElement day)
		{
			int n = Every(day, "DaysInterval");
			return d => (d - first.Date).Days % n == 0;
		}
		if (t.Element(TskWords.N + "ScheduleByWeek") is XElement week)
		{
			int n = Every(week, "WeeksInterval");
			DateTime sunday = first.Date.AddDays(-(int)first.DayOfWeek);
			return d => In(week, "DaysOfWeek", d.DayOfWeek.ToString(), false) && (d - sunday).Days / 7 % n == 0;
		}
		if (t.Element(TskWords.N + "ScheduleByMonth") is XElement month)
		{
			HashSet<string> on = Words(month, "DaysOfMonth");
			return d => Month(month, d) && (on.Contains(d.Day.ToString(CultureInfo.InvariantCulture)) || on.Contains("Last") && Ends(d, 1));
		}
		if (t.Element(TskWords.N + "ScheduleByMonthDayOfWeek") is XElement some)
		{
			HashSet<string> on = Words(some, "Weeks");
			return d => Month(some, d) && In(some, "DaysOfWeek", d.DayOfWeek.ToString(), false) && (on.Contains(((d.Day - 1) / 7 + 1).ToString(CultureInfo.InvariantCulture)) || on.Contains("Last") && Ends(d, 7));
		}
		return null;
	}
}
