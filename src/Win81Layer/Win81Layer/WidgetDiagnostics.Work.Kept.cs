#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Win81Layer;

// The work cards, what has to stay: the day of a task whose words are corrected, an alarm that gets another name, a goal that is only
// looked at, a book nobody can read, two weeks of screen time on a PC with a wrong clock. And cards that are covered cost nothing.
// Typed lines are tried in Greek and English, and in the formats of the United States (the month first), Britain and Greece.
internal static partial class WorkDiagnostics
{
	private static readonly string[] Formats = { "el-GR", "en-US", "en-GB" };

	private static void Kept(Action<string, bool, string> check)
	{
		DateTime now = new DateTime(2027, 1, 1, 10, 24, 0);   // a Friday
		CultureInfo was = CultureInfo.CurrentCulture;
		(Func<DateTime> clock, Func<string, bool> on, Func<long> count) = (WorkDesk.Clock, WorkClock.On, WorkClock.Count);
		WorkDesk.Clock = () => now;
		WorkBell.ForTest = (_, _) => { };
		try
		{
			foreach (string format in Formats)
			{
				// (as the language writes it, not as it may have been set on this PC)
				CultureInfo.CurrentCulture = new CultureInfo(format, useUserOverride: false);
				KeptTasks(now, format, check);
				KeptTimers(now, format, check);
				KeptPlan(now, format, check);
				Weekdays(now, format, check);
			}
			KeptGoals(check);
			CultureInfo.CurrentCulture = new CultureInfo("el-GR", useUserOverride: false);
			Covered(check, () => now, s => now = now.AddSeconds(s));
			now = new DateTime(2027, 1, 1, 10, 24, 0);
			FrontGetsSmaller(check, () => now, s => now = now.AddSeconds(s));
			now = new DateTime(2027, 1, 1, 10, 24, 0);
			Noted(check, now);
			now = new DateTime(2027, 1, 1, 10, 24, 0);
			ClockIsSet(check, () => now, s => now = now.AddSeconds(s));
			now = new DateTime(2027, 1, 1, 10, 24, 0);
			Unread(check);
			Pauses(check);
			WrongClock(check, () => now, d => now = now.AddDays(d));
		}
		finally
		{
			CultureInfo.CurrentCulture = was;
			(WorkDesk.Clock, WorkClock.On, WorkClock.Count, WorkClock.Mark, WorkBell.ForTest) = (clock, on, count, null, null);
			WorkDesk.Use(new WorkBook());
		}
	}

	private static string Said(WorkTask t) => t.Text + "|" + t.Day + "|" + t.At + "|" + (t.Told ? "told" : "");

	// ----- a task is written anew: only what was typed is another

	private static void KeptTasks(DateTime now, string format, Action<string, bool, string> check)
	{
		List<string> wrong = new List<string>();
		// one letter is corrected: in time, late by a day and by a year, a day and a month that can be taken for each other, and one that cannot
		foreach (string day in new[] { "2026-12-31", "2026-12-30", "2025-03-04", "2027-01-01", "2027-01-05", "2027-02-14", "2027-12-31", "2028-02-29", "2028-06-07" })
		{
			foreach ((string had, string has) in new[] { ("Dentst", "Dentist"), ("Τηλέφωνο στη τράπεζα", "Τηλέφωνο στην τράπεζα"), ("Call the bank friday", "Call the bank by friday") })
			{
				WorkTask t = new WorkTask { Text = had, Day = day, At = "09:15", Told = true };
				string line = TasksView.Written(t, now);
				TasksView.Rewrite(t, line.Replace(had, has, StringComparison.Ordinal), now);
				if (Said(t) != has + "|" + day + "|09:15|told")
				{
					wrong.Add(line + " -> " + Said(t));
				}
				// something is written behind the day
				TasksView.Rewrite(t, TasksView.Written(t, now) + " ok", now);
				if (Said(t) != has + " ok|" + day + "|09:15|told")
				{
					wrong.Add(line + " ok -> " + Said(t));
				}
			}
		}
		check("work-kept-day " + format, wrong.Count == 0, string.Join(" ; ", wrong.Take(6)));
		wrong.Clear();
		// the line that is offered is read back as the same day, whatever day it is; then another hour in it is another hour and no other day
		for (int i = -800; i < 1600; i += 7)
		{
			WorkTask t = new WorkTask { Text = "Γιατρός", Day = WorkDesk.Key(now.Date.AddDays(i)), At = "18:45" };
			string line = TasksView.Written(t, now), says = Said(t);
			WorkWords.Due d = WorkWords.Task(line, now);
			TasksView.Rewrite(t, line.Replace("18:45", "19:00", StringComparison.Ordinal), now);
			if (d.Text != "Γιατρός" || d.Day is not DateTime x || WorkDesk.Key(x) != t.Day || d.At != 1125 || Said(t) != says.Replace("18:45", "19:00", StringComparison.Ordinal))
			{
				wrong.Add(line + " -> " + d.Day + " " + Said(t));
			}
		}
		check("work-kept-line " + format, wrong.Count == 0, string.Join(" ; ", wrong.Take(6)));
		wrong.Clear();
		// a time alone leaves the day; a day that is over, or none, takes the next one
		foreach ((string day, string at, string typed, string says) in new[]
		{
			("2027-01-08", "", "Dentist 9:15", "Dentist|2027-01-08|09:15|"), ("2027-01-08", "", "Οδοντίατρος στις 9:15", "Οδοντίατρος|2027-01-08|09:15|"), ("2027-01-08", "", "Dentist at 6 pm", "Dentist|2027-01-08|18:00|"), ("2027-01-08", "", "Οδοντίατρος στις 6 μ.μ.", "Οδοντίατρος|2027-01-08|18:00|"),
			("2027-01-01", "", "Dentist 9:15", "Dentist|2027-01-01|09:15|"), ("2026-12-30", "", "Dentist 9:15", "Dentist|2027-01-02|09:15|"), ("", "", "Dentist 9:15", "Dentist|2027-01-02|09:15|"), ("", "", "Οδοντίατρος 11:00", "Οδοντίατρος|2027-01-01|11:00|"),
			("2027-01-08", "", "Dentist tomorrow 9:15", "Dentist|2027-01-02|09:15|"), ("2027-01-08", "", "Οδοντίατρος μεθαύριο", "Οδοντίατρος|2027-01-03||"), ("2027-01-08", "", "Dentist in town", "Dentist in town|2027-01-08||"), ("2027-01-08", "", "Friday dinner 20:00", "Friday dinner|2027-01-08|20:00|"), ("2027-01-06", "", "Friday dinner 20:00", "Friday dinner|2027-01-06|20:00|"),
			("2027-01-08", "08:00", "Dentist 9:15", "Dentist|2027-01-08|09:15|")
		})
		{
			WorkTask t = new WorkTask { Text = "Dentist", Day = day.Length > 0 ? day : null, At = at.Length > 0 ? at : null };
			TasksView.Rewrite(t, typed, now);
			if (Said(t) != says)
			{
				wrong.Add(day + " " + at + " " + typed + " -> " + Said(t));
			}
		}
		// "Another day or a time"
		foreach ((string day, string at, string typed, string says) in new[]
		{
			("2027-01-08", "", "18:00", "x|2027-01-08|18:00|"), ("2027-01-08", "", "στις 6 μμ", "x|2027-01-08|18:00|"), ("2026-12-30", "", "18:00", "x|2027-01-01|18:00|"), ("2027-01-08", "09:15", "αύριο", "x|2027-01-02|09:15|"), ("2027-01-08", "09:15", "monday", "x|2027-01-04|09:15|"), ("2027-01-08", "09:15", "tomorrow 18:00", "x|2027-01-02|18:00|"), ("2027-01-08", "09:15", "whenever", "x|2027-01-08|09:15|")
		})
		{
			WorkTask t = new WorkTask { Text = "x", Day = day, At = at.Length > 0 ? at : null };
			if (TasksView.Answer(t, typed, now) != (typed != "whenever") || Said(t) != says)
			{
				wrong.Add(day + " " + at + " answer " + typed + " -> " + Said(t));
			}
		}
		check("work-kept-time " + format, wrong.Count == 0, string.Join(" ; ", wrong.Take(6)));
	}

	// ----- a timer gets another name; an hour of the clock is an hour

	private static void KeptTimers(DateTime now, string format, Action<string, bool, string> check)
	{
		List<string> wrong = new List<string>();
		long utc = now.ToUniversalTime().Ticks;
		foreach ((int length, string had, string typed, string name) in new[]
		{
			(16550, "Cal", "4 h 35 min Call", "Call"), (16550, "Τηλ", "4 h 35 min Τηλέφωνο", "Τηλέφωνο"), (16550, "4 h 35 min", "4 h 35 min call the bank", "Call the bank"), (16550, "Cal", "Call 4h 35m", "Call"), (16550, "Cal", "4 h 35 min", "4 h 35 min"), (5400, "Tea", "1 h 30 min Green tea", "Green tea"), (90, "Egg", "1 min 30 s Two eggs", "Two eggs"), (600, "20 min run", "10 min 20 min walk", "20 min walk"), (600, "Tea", "Green tea", "Green tea"), (600, "Look at 3 emails", "10 min Look at 3 mails", "Look at 3 mails"), (600, "Απάντηση στις 30", "10 min Απάντηση στις 30 ερωτήσεις", "Απάντηση στις 30 ερωτήσεις")
		})
		{
			WorkTimer runs = new WorkTimer { Name = had, Length = length, Until = utc + 36000000000L, Fixed = true }, held = new WorkTimer { Name = had, Length = length, Left = 77 }, over = new WorkTimer { Name = had, Length = length, Ended = 5L };
			foreach (WorkTimer t in new[] { runs, held, over })
			{
				TimersView.Rewrite(t, typed, now);
			}
			if (runs.Name != name || held.Name != name || runs.Length != length || runs.Until != utc + 36000000000L || !runs.Fixed || held.Left != 77 || held.Length != length || over.Ended != 5L)
			{
				wrong.Add(typed + " -> " + runs.Name + " " + runs.Length + " " + (runs.Until - utc) / 10000000L + " left " + held.Left);
			}
		}
		// another length, or another hour, is one
		WorkTimer other = new WorkTimer { Name = "Call", Length = 16550, Until = utc + 36000000000L, Fixed = true };
		TimersView.Rewrite(other, "5 h Call", now);
		bool longer = other is { Length: 18000, Fixed: false } && other.Until == utc + 180000000000L;
		TimersView.Rewrite(other, "4 h 35 min 30 s Call", now);
		bool more = other.Length == 16530;
		TimersView.Rewrite(other, "Call στις 12", now);
		bool hour = other is { Length: 5760, Fixed: true, Name: "Call" } && other.Until == utc + 57600000000L;
		check("work-kept-alarm " + format, wrong.Count == 0 && longer && more && hour, string.Join(" ; ", wrong.Take(6)) + $" longer {longer}, more {more}, hour {hour}");
		wrong.Clear();
		foreach ((string typed, int seconds, string name) in new[]
		{
			("call at 11", 2160, "Call"), ("call at 11:00", 2160, "Call"), ("τηλέφωνο στις 11", 2160, "Τηλέφωνο"), ("στις 18.30 ψωμί", 29160, "Ψωμί"), ("until 6 pm", 27360, "7 h 36 min"), ("until 6pm report", 27360, "Report"), ("μέχρι τις 12", 5760, "1 h 36 min"), ("μέχρι 12 ανάγνωση", 5760, "Ανάγνωση"), ("ξύπνημα στις 6 μ.μ.", 27360, "Ξύπνημα"), ("call at 6", 70560, "Call"), ("στη 1 φαγητό", 52560, "Φαγητό"), ("call @ 11.30", 3960, "Call"),
			("call at 25", 0, ""), ("call at 11.75", 0, ""), ("στις 24", 0, ""), ("call at 13 pm", 0, ""), ("at home 10", 600, "At home"), ("10 at the gym", 600, "At the gym"), ("11 tea", 660, "Tea"), ("tea 11", 660, "Tea"), ("wait until 5 min", 300, "Wait until"), ("τσάι για 4 λεπτά", 240, "Τσάι"),
			// a number after such a word is only an hour when the line has no length of its own
			("look at 3 emails 10 min", 600, "Look at 3 emails"), ("look at 30 photos 10 min", 600, "Look at 30 photos"), ("look at 3 emails for 1h 20m", 4800, "Look at 3 emails"), ("απάντηση στις 3 ερωτήσεις 10 λεπτά", 600, "Απάντηση στις 3 ερωτήσεις"), ("απάντηση στις 30 ερωτήσεις για 10 λεπτά", 600, "Απάντηση στις 30 ερωτήσεις"), ("10 λεπτά ματιά στις 3 φωτογραφίες", 600, "Ματιά στις 3 φωτογραφίες"),
			("call at 11:00 30 min", 2160, "Call 30 min"), ("call at 11.30 10 min", 3960, "Call 10 min"), ("call at 6 pm 10 min", 27360, "Call 10 min"), ("τηλέφωνο στις 6 μ.μ. 10 λεπτά", 27360, "Τηλέφωνο 10 λεπτά"), ("call at 11 room 5", 2160, "Call room 5"), ("look at 30 photos", 0, "")
		})
		{
			(int Seconds, string Name)? t = WorkWords.Timer(typed, now);
			if ((t?.Seconds ?? 0) != seconds || (t?.Name ?? "") != name)
			{
				wrong.Add(typed + " -> " + t);
			}
		}
		string shows = TimersView.Meant("call at 11", now), minutes = TimersView.Meant("11 call", now);
		check("work-timer-hours " + format, wrong.Count == 0 && shows == "until " + new DateTime(2027, 1, 1, 11, 0, 0).ToString("t", CultureInfo.CurrentCulture) && minutes == "11:00", string.Join(" ; ", wrong.Take(8)) + " shows " + shows + " / " + minutes);
	}

	// ----- a block of the day stands on the day that was typed, for as long as was typed

	private static void KeptPlan(DateTime now, string format, Action<string, bool, string> check)
	{
		List<string> wrong = new List<string>();
		bool us = format == "en-US";
		DateTime today = now.Date, tomorrow = today.AddDays(1.0);
		List<WorkBlock> none = new List<WorkBlock>(), some = new List<WorkBlock> { new WorkBlock { Text = "a", Day = "2027-01-01", From = 630, To = 700 } };
		foreach ((string typed, DateTime shown, (int, int)? over, List<WorkBlock> had, string says) in new (string, DateTime, (int, int)?, List<WorkBlock>, string)[]
		{
			("Dentist tomorrow 10:00", today, null, none, "Dentist|2027-01-02|600-660"), ("Οδοντίατρος αύριο στις 10", today, null, none, "Οδοντίατρος|2027-01-02|600-660"), ("Dentist Saturday 10:00", today, null, none, "Dentist|2027-01-02|600-660"), (us ? "Dentist 1/2 10:00" : "Dentist 2/1 10:00", today, null, none, "Dentist|2027-01-02|600-660"),
			("Gym Monday 18:00", today, null, none, "Gym Monday|2027-01-01|1080-1140"), ("Γυμναστήριο την Τρίτη στις 18:00", today, null, none, "Γυμναστήριο την Τρίτη|2027-01-01|1080-1140"), (us ? "Dentist 2/14 10:00" : "Dentist 14/2 10:00", today, null, none, us ? "Dentist 2/14|2027-01-01|600-660" : "Dentist 14/2|2027-01-01|600-660"), ("Friday dinner 20:00", today, null, none, "Friday dinner|2027-01-01|1200-1260"),
			("Report 90 min", today, null, none, "Report|2027-01-01|630-720"), ("Αναφορά 2 ώρες", today, null, none, "Αναφορά|2027-01-01|630-750"), ("Report 90 min", today, null, some, "Report|2027-01-01|700-790"), ("Report for 90 min", tomorrow, null, some, "Report|2027-01-02|540-630"), ("90 min report 14:00", today, null, none, "Report|2027-01-01|840-930"), ("Report 1h 30m tomorrow", today, null, none, "Report|2027-01-02|540-630"),
			("Answer 10 emails", today, null, none, "Answer 10 emails|2027-01-01|630-690"), ("Απάντηση σε 10 μηνύματα", today, null, none, "Απάντηση σε 10 μηνύματα|2027-01-01|630-690"), ("Read 300 pages", today, null, none, "Read 300 pages|2027-01-01|630-690"),
			("Report 9-11 tomorrow", today, null, none, "Report|2027-01-02|540-660"), ("tomorrow 9-11 report", today, null, none, "Report|2027-01-02|540-660"), ("Lunch today 13:00", tomorrow, null, none, "Lunch|2027-01-01|780-840"), ("Lunch 13:00", tomorrow, null, none, "Lunch|2027-01-02|780-840"), ("tomorrow 9-11", today, null, none, "Block|2027-01-02|540-660"), ("18:00 1h", today, null, none, "Block|2027-01-01|1080-1140"),
			("Report 30 min", today, (600, 720), none, "Report|2027-01-01|600-630"), ("Report", today, (600, 720), none, "Report|2027-01-01|600-720"), ("Ύπνος 10 ώρες 22:00", today, null, none, "Ύπνος|2027-01-01|1320-1440"),
			("tomorrow at 10 dentist", today, null, none, "Dentist|2027-01-02|600-660"), ("αύριο στις 10 οδοντίατρος 90 λεπτά", today, null, none, "Οδοντίατρος|2027-01-02|600-690"), ("Friday at 6 dentist", today, null, none, "Friday dentist|2027-01-01|360-420"), ("Τρίτη στις 10 οδοντίατρος", today, null, none, "Τρίτη οδοντίατρος|2027-01-01|600-660"), ("look at 3 emails 20 min", today, null, none, "Look at 3 emails|2027-01-01|630-650")
		})
		{
			WorkBlock b = PlanView.New(typed, over, shown, now, had);
			string got = b.Text + "|" + b.Day + "|" + b.From + "-" + b.To;
			if (got != says)
			{
				wrong.Add(typed + " -> " + got);
			}
		}
		check("work-plan-typed " + format, wrong.Count == 0, string.Join(" ; ", wrong.Take(8)));
	}

	// ----- "Τρίτη δόση" is the third instalment

	private static void Weekdays(DateTime now, string format, Action<string, bool, string> check)
	{
		List<string> wrong = new List<string>();
		string fifth = format == "en-US" ? "1/5" : "5/1";
		foreach ((string typed, string text, string day, string at) in new[]
		{
			("Τρίτη δόση ΕΝΦΙΑ", "Τρίτη δόση ΕΝΦΙΑ", "", ""), ("Τέταρτη δόση εφορίας", "Τέταρτη δόση εφορίας", "", ""), ("πέμπτη δόση εφορίας", "πέμπτη δόση εφορίας", "", ""), ("Για τρίτη φορά τηλέφωνο", "Για τρίτη φορά τηλέφωνο", "", ""), ("Friday report", "Friday report", "", ""), ("sunday paper for dad", "sunday paper for dad", "", ""), ("Τέταρτη, δόση", "Τέταρτη, δόση", "", ""), ("πληρωμή δόση τέταρτη", "πληρωμή δόση τέταρτη", "", ""),
			("Τρίτη: γιατρός", "γιατρός", "2027-01-05", ""), ("Τετάρτη, γιατρός", "γιατρός", "2027-01-06", ""), ("Τρίτη - γιατρός", "γιατρός", "2027-01-05", ""), ("Τρίτη 18:00 γιατρός", "γιατρός", "2027-01-05", "18:00"), ("την Τρίτη γιατρός", "γιατρός", "2027-01-05", ""), ("το Σάββατο σινεμά", "σινεμά", "2027-01-02", ""), ("on Monday call the bank", "call the bank", "2027-01-04", ""), ("by monday taxes", "taxes", "2027-01-04", ""), ("Friday at 18:00 dinner", "dinner", "2027-01-08", "18:00"), ("18:00 Monday dinner", "dinner", "2027-01-04", "18:00"), ("Τρίτη " + fifth + " γιατρός", "γιατρός", "2027-01-05", ""),
			("Monday dinner 20:00", "Monday dinner", "2027-01-04", "20:00"), ("Τρίτη γιατρός στις 18.30", "Τρίτη γιατρός", "2027-01-05", "18:30"), ("πληρωμή την Τετάρτη", "πληρωμή", "2027-01-06", ""), ("dentist friday", "dentist", "2027-01-08", ""), ("tomorrow dentist", "dentist", "2027-01-02", ""), ("version 2.10", "version 2.10", "", ""),
			// an hour beside the day, as one says it
			("Friday at 6 dentist", "dentist", "2027-01-08", "06:00"), ("Τρίτη στις 10 οδοντίατρος", "οδοντίατρος", "2027-01-05", "10:00"), ("Friday at 6 pm dentist", "dentist", "2027-01-08", "18:00"), ("Τρίτη στις 6 μ.μ. γιατρός", "γιατρός", "2027-01-05", "18:00"), ("Friday @ 18.30 dinner", "dinner", "2027-01-08", "18:30"), ("Τρίτη στις 18.30 δείπνο", "δείπνο", "2027-01-05", "18:30"), ("Τρίτη στη 1 γιατρός", "γιατρός", "2027-01-05", "01:00"), ("Τρίτη " + fifth + " στις 10 γιατρός", "γιατρός", "2027-01-05", "10:00"),
			("tomorrow at 10 dentist", "dentist", "2027-01-02", "10:00"), ("αύριο στις 10 οδοντίατρος", "οδοντίατρος", "2027-01-02", "10:00"), ("την Τρίτη στις 10 γιατρός", "γιατρός", "2027-01-05", "10:00"), ("Friday: at 9 report", "report", "2027-01-08", "09:00"), ("γιατρός την Τρίτη στη 1", "γιατρός", "2027-01-05", "01:00"),
			("Friday at 25 dentist", "Friday at 25 dentist", "", ""), ("Friday at home", "Friday at home", "", ""), ("Πέμπτη στη σειρά ταινία", "Πέμπτη στη σειρά ταινία", "", ""), ("πέμπτη στη 4 θέση", "πέμπτη στη 4 θέση", "", ""), ("at 6 dentist", "at 6 dentist", "", ""), ("look at 3 emails tomorrow", "look at 3 emails", "2027-01-02", ""), ("κλειδιά στη 4", "κλειδιά στη 4", "", "")
		})
		{
			WorkWords.Due d = WorkWords.Task(typed, now);
			string got = d.Text + "|" + (d.Day is DateTime x ? WorkDesk.Key(x) : "") + "|" + (d.At is int m ? WorkWords.TimeKey(m) : "");
			if (got != text + "|" + day + "|" + at)
			{
				wrong.Add(typed + " -> " + got);
			}
		}
		// a task that has such words in its name already, and is only corrected, gets no day from them
		foreach ((string had, string has) in new[] { ("Friday at 6 dentst", "Friday at 6 dentist"), ("Τρίτη στις 10 οδοντιατρος", "Τρίτη στις 10 οδοντίατρος") })
		{
			foreach ((string? on, string? at) in new[] { (null, null), ("2027-02-14", "09:15"), ("2027-02-14", (string?)null) })
			{
				WorkTask t = new WorkTask { Text = had, Day = on, At = at, Told = true };
				TasksView.Rewrite(t, TasksView.Written(t, now).Replace(had, has, StringComparison.Ordinal), now);
				if (Said(t) != has + "|" + on + "|" + at + "|told")
				{
					wrong.Add(had + " -> " + Said(t));
				}
			}
		}
		// an hour is put beside a weekday that was a word of the task: the day it has stays; without one, or with one that is over, it is the day
		foreach ((string had, string? on, string typed, string says) in new[]
		{
			("Friday dentist", "2027-02-14", "Friday at 6 dentist", "Friday dentist|2027-02-14|06:00|"), ("Τρίτη δόση", "2027-02-14", "Τρίτη στις 10 δόση", "Τρίτη δόση|2027-02-14|10:00|"), ("Friday dentist", "2027-02-14", "Friday 18:00 dentist", "Friday dentist|2027-02-14|18:00|"),
			("Friday dentist", null, "Friday at 6 dentist", "dentist|2027-01-08|06:00|"), ("Τρίτη γιατρός", "2026-12-30", "Τρίτη στις 10 γιατρός", "γιατρός|2027-01-05|10:00|"), ("dentist", "2027-02-14", "Friday at 6 dentist", "dentist|2027-01-08|06:00|"), ("Friday dentist", "2027-02-14", "Friday: dentist", "dentist|2027-01-08||")
		})
		{
			WorkTask t = new WorkTask { Text = had, Day = on };
			TasksView.Rewrite(t, typed, now);
			if (Said(t) != says)
			{
				wrong.Add(had + " of " + on + ", " + typed + " -> " + Said(t));
			}
		}
		check("work-weekday-words " + format, wrong.Count == 0, string.Join(" ; ", wrong.Take(8)));
	}

	// ----- a goal that is only looked at, or gets another name, in languages that write 1500 in many ways

	private static void KeptGoals(Action<string, bool, string> check)
	{
		List<string> wrong = new List<string>();
		foreach (string format in new[] { "el-GR", "en-US", "en-GB", "fr-FR", "pl-PL", "ru-RU", "sv-SE", "hu-HU", "pt-PT", "de-CH" })
		{
			CultureInfo.CurrentCulture = new CultureInfo(format, useUserOverride: false);
			foreach ((string name, double whole, string unit, double done) in new[] { ("Save", 1500.0, "€", 1200.0), ("Read in 2027", 12.0, "books", 3.0), ("Διάβασμα το 2027", 20.0, "βιβλία", 5.0), ("Learn Greek", 100.0, "%", 40.0), ("Run", 42.2, "km", 7.5), ("Goal", 12.0, "", 3.0), ("Marathon 2027", 42.0, "", 1.0), ("Ταξίδι", 1250000.0, "$", 1000000.0) })
			{
				WorkGoal g = new WorkGoal { Name = name, Whole = whole, Unit = unit, Done = done };
				string Said() => g.Name + "|" + g.Whole.ToString(CultureInfo.InvariantCulture) + "|" + g.Unit + "|" + g.Done.ToString(CultureInfo.InvariantCulture);
				string rest = "|" + whole.ToString(CultureInfo.InvariantCulture) + "|" + unit + "|" + done.ToString(CultureInfo.InvariantCulture), line = GoalsView.Written(g);
				GoalsView.Rewrite(g, line);
				bool same = Said() == name + rest;
				GoalsView.Rewrite(g, line.Replace(name, name + " now", StringComparison.Ordinal));
				bool named = Said() == name + " now" + rest;
				GoalsView.Rewrite(g, "Another name");
				bool bare = Said() == "Another name" + rest;
				// as the card writes the number, with the signs between the thousands, before and behind the name
				bool read = unit.Length == 0 || (WorkWords.Goal(name + " " + WorkWords.Number(whole) + " " + unit) == (name, 0.0, whole, unit) && WorkWords.Goal(WorkWords.Number(whole) + " " + unit + " " + name) == (name, 0.0, whole, unit));
				GoalsView.Rewrite(g, "Another name " + WorkWords.Number(2000.0) + " " + unit);
				bool other = Said() == "Another name|2000|" + unit + "|" + Math.Min(done, 2000.0).ToString(CultureInfo.InvariantCulture);
				if (!same || !named || !bare || !read || !other)
				{
					wrong.Add(format + " " + line + $" same {same}, named {named}, bare {bare}, read {read}, other {other}: {Said()}");
				}
			}
		}
		check("work-kept-goal", wrong.Count == 0, string.Join(" ; ", wrong.Take(5)));
	}

	// ----- a covered card is not woken for what nobody sees

	private static void Covered(Action<string, bool, string> check, Func<DateTime> now, Action<double> pass)
	{
		foreach (string kind in new[] { "timers", "plan" })
		{
			WorkBook b = new WorkBook { Timers = { new WorkTimer { Name = "Film", Length = 7200, Until = now().ToUniversalTime().Ticks + 72000000000L }, new WorkTimer { Name = "Tea", Length = 60 } }, Watch = new WorkWatch { Since = now().ToUniversalTime().Ticks }, Blocks = { new WorkBlock { Text = "Report", Day = WorkDesk.Key(now()), From = 660, To = 720 } } };
			WorkDesk.Use(b);
			WidgetWindow w = Open(kind, "M", WidgetTone.Of(StyleKind.Mac, true));
			if (kind == "timers")
			{
				WorkDesk.Remove("timers", b.Timers, t => t.Name == "Tea", "Tea");
			}
			else
			{
				WorkDesk.Remove("plan", b.Blocks, _ => true, "Report");
			}
			bool Offers() => Inside(w.Card).OfType<TextBlock>().Any(t => t.Text == "Undo");
			w.Refresh(Environment.TickCount64, false);
			bool offered = Offers() && w.Seen();
			pass(2.0);
			long soon = w.View.Next(1000L) - 1000L;   // (the button goes after ten seconds: until then that is a reason to wake)
			HwndSource over = new HwndSource(new HwndSourceParameters("Win81Layer.Test") { WindowStyle = unchecked((int)0x90000000), ExtendedWindowStyle = 0x08000080, PositionX = -9050, PositionY = -9050, Width = w.Place.Width + 100, Height = w.Place.Height + 100 });
			bool hidden = !w.Seen();
			pass(11.0);
			long own = w.View.Next(1000L) - 1000L;
			// five minutes under the window, as Widgets.Tick does it
			long t = 1000000L, end = t + 300000L;
			int looks = 0;
			w.Due = t;
			while (w.Due <= end && looks < 2000)
			{
				(t, w.Late) = (w.Due, false);
				pass(1.0);
				w.Refresh(t, false);
				looks++;
			}
			// the window goes, and for a moment it still lies there
			List<long> after = new List<long>();
			(t, w.Due) = (t + 300L, t + 300L);
			for (int i = 0; i < 4; i++)
			{
				(t, w.Late) = (w.Due, false);
				w.Refresh(t, false);
				after.Add(w.Due - t);
			}
			over.Dispose();
			InSight(w);
			(t, w.Late) = (w.Due, false);
			w.Refresh(t, false);
			bool back = !w.Late && !Offers() && (kind != "timers" || w.Due - t < 1100L);
			w.Leave(false);
			check("work-covered " + kind, offered && soon is > 7000L and < 9000L or < 1100L && hidden && own > (kind == "timers" ? 0L : 1000L) && looks <= 11 && after[0] == 700L && after[1] == 2000L && after[2] >= 30000L && after[3] >= 30000L && back, $"offered {offered}, in {soon} ms, hidden {hidden}, the card itself after {own} ms, {looks} looks in five minutes, then {string.Join(" ", after)}, back {back}");
		}
	}

	// ----- the window in front stays in front and covers less: the card under it is told, and by nothing else

	private static void FrontGetsSmaller(Action<string, bool, string> check, Func<DateTime> now, Action<double> pass)
	{
		WorkDesk.Use(new WorkBook { Timers = { new WorkTimer { Name = "Film", Length = 7200, Until = now().ToUniversalTime().Ticks + 72000000000L } } });
		WidgetWindow w = Open("timers", "M", WidgetTone.Of(StyleKind.Mac, true));
		List<WidgetWindow> cards = (List<WidgetWindow>)Widgets.Windows;
		cards.Add(w);
		HwndSource Window(int x, int y, int wide, int high) => new HwndSource(new HwndSourceParameters("Win81Layer.Test") { WindowStyle = unchecked((int)0x90000000), ExtendedWindowStyle = 0x08000080, PositionX = x, PositionY = y, Width = wide, Height = high });
		int wide = w.Place.Width + 100, high = w.Place.Height + 100;
		using HwndSource front = Window(-9050, -9050, wide, high), other = Window(-9050, -8000, 50, 50);
		List<string> says = new List<string>(), must = new List<string>();
		try
		{
			// in how many ms the card is looked at after the bars' tick has said where the window in front is
			void Tick(string what, nint window, bool told)
			{
				Widgets.FrontAt(window);
				long ms = w.Due - Environment.TickCount64;
				says.Add(what + " " + (ms is > 100L and <= 300L ? "told" : ms > 29000L ? "left alone" : ms + " ms"));
				must.Add(what + (told ? " told" : " left alone"));
			}
			void Put(int x, int y, int cx, int cy) => MoveWindow(front.Handle, x, y, cx, cy, false);
			void Covers()
			{
				Put(-9050, -9050, wide, high);
				for (int i = 0; i < 4 && (i == 0 || w.Due < Environment.TickCount64 + 29000L); i++)
				{
					w.Refresh(Environment.TickCount64, false);   // (until the looks that follow each other soon are over)
				}
			}
			Covers();
			bool hidden = w.Late && !w.Seen();
			Tick("first", front.Handle, false);
			Tick("the same", front.Handle, false);
			Put(-9060, -9060, wide + 20, high + 20);
			Tick("larger", front.Handle, false);
			Put(-9050, -9050, wide, high);
			Tick("a little smaller", front.Handle, true);
			Covers();
			Tick("again", front.Handle, false);
			Tick("another one", other.Handle, false);
			Put(-9050, -8000, wide, high);
			Tick("back elsewhere", front.Handle, false);   // (the notice of the new front window tells the cards then)
			Covers();
			Tick("covered", front.Handle, true);           // (it came from elsewhere: one look too many)
			Covers();
			Put(-8700, -9050, wide, high);
			pass(5.0);
			Tick("dragged away", front.Handle, true);
			InSight(w);
			long t = w.Due;
			w.Late = false;
			w.Refresh(t, false);                            // as Widgets.Tick does it then
			bool fresh = !w.Late && w.Due - t < 1100L && w.Seen();
			long due = w.Due;
			Put(-8600, -9050, wide, high);
			Widgets.FrontAt(front.Handle);
			bool still = w.Due == due;                      // a card in sight has its own time
			check("work-uncovered", hidden && says.SequenceEqual(must) && fresh && still, $"hidden {hidden}, {string.Join(", ", says)}, fresh {fresh}, still {still}");
		}
		finally
		{
			cards.Remove(w);
			w.Leave(false);
		}
	}

	[System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool MoveWindow(nint h, int x, int y, int cx, int cy, bool paint);

	// ----- a block went to the other day: that is said for six seconds, and a pointer that lies on another block meanwhile keeps nothing awake

	private static void Noted(Action<string, bool, string> check, DateTime now)
	{
		foreach (string size in new[] { "M", "L" })
		{
			WorkBook b = new WorkBook { Blocks = { new WorkBlock { Id = "r", Text = "Report", Day = WorkDesk.Key(now), From = 660, To = 720 } } };
			WorkDesk.Use(b);
			WidgetWindow w = Open("plan", size, WidgetTone.Of(StyleKind.Mac, true));
			WorkDay day = Inside(w.Card).OfType<WorkDay>().Single();
			WorkField f = Inside(w.Card).OfType<WorkField>().Single();
			bool Says(string what) => Inside(w.Card).OfType<TextBlock>().Any(t => t.Text == what);
			long t0 = Environment.TickCount64;
			long Wakes() => w.View.Next(t0) - t0;
			void Point(bool on)
			{
				typeof(WorkDay).GetProperty("Over", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(day, on ? day.Pieces.Single() : null);
				day.Pointed!();
			}
			long rest = Wakes();
			f.Text = "Dentist tomorrow 10:00";
			Press(f, Key.Return);
			bool said = Says("Dentist") && b.Blocks.Count == 2;
			long first = Wakes();
			Point(true);
			bool other = Says("Report") && !Says("Dentist");
			long over = Wakes();
			((PlanView)w.View).QaLater(7000);
			long late = Wakes();   // (asked before anything was drawn again)
			w.Refresh(t0, false);
			long after = w.Due - t0;
			Point(false);
			bool gone = !Says("Dentist");
			// the note may also end while the pointer is there and come back for what is left of it
			f.Text = "Gym tomorrow 18:00";
			Press(f, Key.Return);
			Point(true);
			Point(false);
			bool again = Says("Gym") && Wakes() is > 5000L and < 7000L;
			w.Leave(false);
			check("work-plan-note " + size, rest > 50000L && said && first is > 5000L and < 7000L && other && over is > 5000L and < 7000L && late > 50000L && after > 50000L && gone && again, $"at rest {rest} ms, said {said} for {first}, over a block {other} {over}, seven seconds later {late} and {after}, gone {gone}, again {again}");
		}
	}

	// ----- the clock is set, summer begins, another time zone

	private static void ClockIsSet(Action<string, bool, string> check, Func<DateTime> now, Action<double> pass)
	{
		long count = 5000000L;
		WorkClock.Count = () => count;
		WorkClock.On = k => k is "timers" or "rest";
		long utc = now().ToUniversalTime().Ticks;
		const long Second = 10000000L;
		WorkTimer ten = new WorkTimer { Name = "Tea", Length = 600, Until = utc + 600L * Second }, call = new WorkTimer { Name = "Call", Length = 9360, Until = utc + 9360L * Second, Fixed = true }, held = new WorkTimer { Name = "Held", Length = 600, Left = 77 };
		WorkBook b = new WorkBook { Timers = { ten, call, held }, Watch = new WorkWatch { Since = utc - 300L * Second }, RestAt = utc + 1200L * Second };
		WorkDesk.Use(b);
		WorkClock.Mark = (utc, count);
		string Left() => (ten.Until - now().ToUniversalTime().Ticks) / Second + " " + (b.RestAt - now().ToUniversalTime().Ticks) / Second + " " + b.Watch.At(now().ToUniversalTime()) / 1000L + " " + (call.Until - utc) / Second + " " + held.Left;
		pass(60.0);
		count += 60000L;
		WorkClock.Look();
		string goes = Left();
		pass(3600.0);   // the clock is set an hour ahead
		WorkClock.Look();
		string ahead = Left();
		pass(-7200.0);   // and two hours back, a second later
		count += 1000L;
		pass(1.0);
		WorkClock.Look();
		string back = Left();
		pass(3.0);   // a small correction is none
		WorkClock.Look();
		string small = Left();
		WorkClock.Mark = null;
		pass(3600.0);
		WorkClock.Look();
		check("work-clock-set", goes == "540 1140 360 9360 77" && ahead == goes && back == "539 1139 361 9360 77" && small == "536 1136 364 9360 77" && ten.Ended > 0L, goes + " / " + ahead + " / " + back + " / " + small + " ended " + ten.Ended);

		// an alarm that is typed waits for the hour, a pause makes it a length
		WorkDesk.Use(b = new WorkBook());
		WidgetWindow w = Open("timers", "M", WidgetTone.Of(StyleKind.Mac, true));
		WorkField f = Inside(w.Card).OfType<WorkField>().First();
		foreach (string typed in new[] { "call at 18", "10 tea" })
		{
			f.Text = typed;
			Press(f, Key.Return);
		}
		bool marked = b.Timers.Count == 2 && b.Timers[0] is { Fixed: true } && b.Timers[0].Until == now().Date.AddHours(18.0).ToUniversalTime().Ticks && !b.Timers[1].Fixed;
		w.Leave(false);

		// the night the clocks change, in Athens
		TimeZoneInfo athens = TimeZoneInfo.FindSystemTimeZoneById("GTB Standard Time");
		int[] night = new[] { (new DateTime(2027, 3, 27, 22, 0, 0), "wake at 8:00"), (new DateTime(2027, 10, 30, 22, 0, 0), "ξύπνημα στις 8"), (new DateTime(2027, 5, 1, 22, 0, 0), "wake at 8:00"), (new DateTime(2027, 3, 27, 22, 0, 0), "at 3:30") }.Select(x => WorkWords.Counted(x.Item2, x.Item1, athens)?.Seconds ?? 0).ToArray();
		check("work-clock-summer", marked && night.SequenceEqual(new[] { 9 * 3600, 11 * 3600, 10 * 3600, 19800 }), $"marked {marked}, " + string.Join(" ", night));

		// .NET keeps the zone it has read until it is told
		TimeZoneInfo zone = TimeZoneInfo.Local;
		bool same = ReferenceEquals(zone, TimeZoneInfo.Local);
		ClockWatch.Told(null, EventArgs.Empty);
		check("work-zone", same && !ReferenceEquals(zone, TimeZoneInfo.Local), TimeZoneInfo.Local.Id);
	}

	// ----- a book that cannot be read is never taken for an empty one

	private static void Unread(Action<string, bool, string> check)
	{
		string good = WorkDesk.Write(new WorkBook { Tasks = { new WorkTask { Text = "γάλα" } } });
		const string Odd = "{\"Version\":2,\"Tasks\":{\"list\":[\"γάλα\"]}}", Newer = "{\"Version\":7,\"Tasks\":[{\"Text\":\"γάλα\"}],\"Lists\":[1]}";
		List<string> says = new List<string>();
		// for how many tries another program holds the file; what is in it
		foreach ((int held, string? text, bool full) in new (int, string?, bool)[] { (0, null, false), (0, good, false), (5, good, false), (99, good, false), (0, Odd, false), (3, Odd, false), (0, Newer, false), (0, Odd, true), (0, "", false) })
		{
			int tries = 0, told = 0;
			List<string> aside = new List<string>();
			List<int> waits = new List<int>();
			bool Holds() => tries <= held;
			(bool known, WorkBook? book) = WorkDesk.Fetch(() => { tries++; return Holds() || text == null || WorkDesk.Read(text) == null ? null : text; },
				path => path != WorkDesk.FilePath || text == null ? null : Holds() ? throw new IOException() : text,
				path => { if (full) { throw new IOException(); } aside.Add(Path.GetFileName(path)); },
				ms => { waits.Add(ms); return Task.CompletedTask; }, () => told++).GetAwaiter().GetResult();
			says.Add((known ? "known" : "not known") + " " + (book == null ? "-" : book.Tasks.Count + "v" + book.Version) + " after " + waits.Count + " told " + told + " aside " + string.Join(",", aside));
		}
		string[] must = { "known - after 0 told 0 aside ", "known 1v1 after 0 told 0 aside ", "known 1v1 after 5 told 1 aside ", "not known - after 9 told 1 aside ", "known - after 0 told 0 aside work.json", "known - after 3 told 1 aside work.json", "known 1v1 after 0 told 0 aside work.json", "not known - after 9 told 1 aside ", "known - after 0 told 0 aside " };
		check("work-book-held", says.SequenceEqual(must) && WorkDesk.Patience.Sum() is > 100000 and < 180000, string.Join(" ; ", says.Where((s, i) => s != must[i])));

		// until then nothing that is typed is lost, and nothing is written
		WorkBook b = new WorkBook();
		WorkDesk.Use(b);
		WidgetWindow w = Open("tasks", "L", WidgetTone.Of(StyleKind.Mac, true));
		WorkDesk.Hold();
		w.Refresh(Environment.TickCount64, false);
		WorkField f = Inside(w.Card).OfType<WorkField>().Single();
		bool Says() => Inside(w.Card).OfType<TextBlock>().Any(t => t.Text == "Not read yet");
		f.Text = "milk";
		Press(f, Key.Return);
		bool stays = f.Text == "milk" && b.Tasks.Count == 0 && Says() && !WorkDesk.Ready;
		WorkDesk.Use(b = new WorkBook { Tasks = { new WorkTask { Text = "γάλα" } } });
		w.Refresh(Environment.TickCount64, false);
		bool gone = !Says();
		Press(f, Key.Return);
		check("work-book-waits", stays && gone && f.Text.Length == 0 && b.Tasks.Count == 2, $"stays {stays}, gone {gone}, {b.Tasks.Count} tasks");
		w.Leave(false);
		WorkDesk.Use(new WorkBook());
	}

	// ----- screen time: what is a pause, and what is not

	private static void Pauses(Action<string, bool, string> check)
	{
		const ShellClock.Mode Active = ShellClock.Mode.Active, Idle = ShellClock.Mode.Idle, Asleep = ShellClock.Mode.Asleep, Playing = ShellClock.Mode.Playing;
		DateTime noon = new DateTime(2027, 1, 1, 12, 0, 0);
		List<string> wrong = new List<string>();
		void Must(string what, Dictionary<string, double> got, double a, double b = 0.0)
		{
			if (Math.Abs(got.GetValueOrDefault("a") - a) > 0.01 || Math.Abs(got.GetValueOrDefault("b") - b) > 0.01)
			{
				wrong.Add(what + ": " + string.Join(" ", got.Select(g => g.Key + " " + g.Value)));
			}
		}
		// on a battery the clock calls it a pause after 15 seconds; somebody reads and scrolls every 20
		Must("reading on a battery", Habits.QaCounted(noon, (turn, away) =>
		{
			turn("a", 0);
			for (int s = 20; s <= 600; s += 20)
			{
				away(true, s - 5, 15, Idle);
				away(false, s, 0, Active);
			}
			turn("b", 600);
		}), 600.0);
		// fifty seconds of work, then nobody for five minutes
		Must("a pause on a battery", Habits.QaCounted(noon, (turn, away) => { turn("a", 0); away(true, 65, 15, Idle); away(false, 365, 0, Active); turn("b", 375); }), 60.0);
		Must("a pause on the mains", Habits.QaCounted(noon, (turn, away) => { turn("a", 0); away(true, 110, 60, Idle); away(false, 365, 0, Active); turn("b", 375); }), 60.0);
		// locked while working: nothing is taken off, and the time it was locked is none
		Must("locked", Habits.QaCounted(noon, (turn, away) => { turn("a", 0); away(true, 50, 2, Asleep); away(false, 80, 0, Active); turn("b", 90); }), 58.0);
		Must("locked after a pause", Habits.QaCounted(noon, (turn, away) => { turn("a", 0); away(true, 50, 15, Idle); away(true, 55, 20, Asleep); away(false, 70, 0, Active); turn("b", 80); }), 45.0);
		// a program comes to the front while nobody touches anything; then somebody is back, in time and not
		Must("another window in a short pause", Habits.QaCounted(noon, (turn, away) => { turn("a", 0); away(true, 50, 15, Idle); turn("b", 60); away(false, 70, 0, Active); turn("a", 100); }), 60.0, 40.0);
		Must("another window in a long pause", Habits.QaCounted(noon, (turn, away) => { turn("a", 0); away(true, 50, 15, Idle); turn("b", 60); away(false, 300, 0, Active); turn("a", 310); }), 35.0, 10.0);
		// a game: it begins without anything being lost, and it is played without keys and mouse
		Must("a game", Habits.QaCounted(noon, (turn, away) => { turn("a", 0); away(false, 30, 0, Playing); away(true, 630, 600, Idle); away(false, 900, 0, Active); turn("b", 910); }), 640.0);
		// over midnight: each day gets its own
		Must("midnight", Habits.QaCounted(new DateTime(2027, 1, 1, 23, 59, 50), (turn, away) => { turn("a", 0); away(true, 35, 15, Idle); away(false, 40, 0, Active); turn("b", 60); }), 60.0);
		(bool learns, string note) = Habits.Qa();
		check("work-screen-pauses", wrong.Count == 0 && learns, string.Join(" ; ", wrong) + (learns ? "" : " " + note));
	}

	// ----- a PC that starts with any date throws nothing away

	private static void WrongClock(Action<string, bool, string> check, Func<DateTime> now, Action<double> pass)
	{
		int today = Habits.DayOf(now());
		Dictionary<int, Dictionary<string, double>> Weeks() => Enumerable.Range(0, 14).ToDictionary(i => today - i, _ => new Dictionary<string, double> { ["a"] = 60.0 });
		List<string> wrong = new List<string>();
		foreach (int off in new[] { -4000, -20, 20, 400, 4000 })
		{
			Dictionary<int, Dictionary<string, double>> s = Weeks();
			Habits.Trim(s, today + off);
			bool all = Enumerable.Range(0, 14).All(i => s.ContainsKey(today - i));
			s[today + off] = new Dictionary<string, double> { ["a"] = 1.0 };
			Habits.Trim(s, today + 1);   // the clock is right again, and a day later
			if (!all || s.Count > 14 || s.ContainsKey(today + off) || Enumerable.Range(0, 13).Any(i => !s.ContainsKey(today - i)))
			{
				wrong.Add(off + ": all " + all + ", then " + string.Join(" ", s.Keys.Select(k => k - today)));
			}
		}
		check("work-screen-wrong-clock", wrong.Count == 0, string.Join(" ; ", wrong));

		WorkBook Made() => new WorkBook
		{
			Blocks = { new WorkBlock { Text = "old", Day = WorkDesk.Key(now().AddDays(-1.0)), From = 600, To = 660 }, new WorkBlock { Text = "today", Day = WorkDesk.Key(now()), From = 600, To = 660 }, new WorkBlock { Text = "tomorrow", Day = WorkDesk.Key(now().AddDays(1.0)), From = 600, To = 660 } },
			Tasks = { new WorkTask { Text = "done", Done = now().ToUniversalTime().AddHours(-1.0).Ticks }, new WorkTask { Text = "done long ago", Done = now().ToUniversalTime().AddDays(-9.0).Ticks } },
			Habits = { new WorkHabit { Name = "Walk", Days = { WorkDesk.Key(now()) } } }
		};
		string Left() => string.Join(",", WorkDesk.Book.Blocks.Select(x => x.Text).Concat(WorkDesk.Book.Tasks.Select(x => x.Text))) + " " + WorkDesk.Book.Habits[0].Days.Count;
		WorkBook b = Made();
		DateTime written = now().ToUniversalTime().AddHours(-2.0);
		pass(700.0);   // the PC starts two years ahead
		WorkDesk.Use(b, written);
		WorkDesk.ClockSet();
		string wild = Left();
		pass(-700.0);   // and the clock is set
		WorkDesk.ClockSet();
		string right = Left();
		WorkDesk.Use(Made(), written);
		check("work-book-wrong-clock", wild == "old,today,tomorrow,done,done long ago 1" && right == "today,tomorrow,done 1" && Left() == right, wild + " / " + right + " / " + Left());
	}
}
