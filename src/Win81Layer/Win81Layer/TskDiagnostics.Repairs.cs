#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace Win81Layer;

// What a review of the finished program found. Each of these went wrong before it was repaired.
internal static partial class TskDiagnostics
{
	private static string Task_(string triggers, bool makesUp = true) => "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n<Task version=\"1.4\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><Triggers>" + triggers + "</Triggers><Principals><Principal id=\"A\">" + Fake.Mine + "</Principal></Principals><Settings><StartWhenAvailable>" + (makesUp ? "true" : "false") + "</StartWhenAvailable></Settings><Actions Context=\"A\">" + Fake.Exec(@"C:\Program Files\Fabrikam\backup.exe", "a  b &amp; c") + "</Actions></Task>";

	private static string From(string start, string after = "", string before = "", string kind = "CalendarTrigger") => "<" + kind + ">" + before + "<StartBoundary>" + start + "</StartBoundary>" + after + "</" + kind + ">";

	private static string By(string what, string inside) => "<Enabled>true</Enabled><Schedule" + what + ">" + inside + "</Schedule" + what + ">";

	// A start that is over by now is not made up for when a task is put back or taken in.
	private static void Ahead(AppsDiagnostics.Test t)
	{
		DateTime now = new DateTime(2026, 12, 30, 18, 0, 0);   // a Wednesday
		const string day = "<DaysInterval>1</DaysInterval>", three = "<DaysInterval>3</DaysInterval>", hours = "<Repetition><Interval>PT1H</Interval><Duration>PT2H</Duration></Repetition>", all = "<Repetition><Interval>PT1H</Interval><Duration>P1D</Duration></Repetition>", ever = "<Repetition><Interval>PT1H</Interval></Repetition>";
		static string Week(int n, string days) => By("ByWeek", "<WeeksInterval>" + n + "</WeeksInterval><DaysOfWeek>" + days + "</DaysOfWeek>");
		// (what it is, the next start: "" when it stays as it is, "off" when there is none)
		(string, string)[] starts =
		{
			(From("2026-01-01T09:00:00", By("ByDay", day)), "2026-12-31T09:00:00"), (From("2026-01-01T20:00:00", By("ByDay", day)), "2026-12-30T20:00:00"), (From("2026-12-28T09:00:00", By("ByDay", three)), "2026-12-31T09:00:00"), (From("2026-12-30T09:00:00", By("ByDay", three)), "2027-01-02T09:00:00"),
			(From("2026-12-01T09:00:00.5", Week(1, "<Monday/><Friday/>")), "2027-01-01T09:00:00.5"), (From("2026-12-23T09:00:00", Week(2, "<Wednesday/>")), "2027-01-06T09:00:00"), (From("2026-01-01T09:00:00Z", By("ByDay", day)), "2026-12-31T09:00:00Z"),
			(From("2026-01-01T01:00:00", By("ByMonth", "<DaysOfMonth><Day>1</Day><Day>15</Day></DaysOfMonth><Months><January/><July/></Months>")), "2027-01-01T01:00:00"), (From("2026-01-01T01:00:00", By("ByMonth", "<DaysOfMonth><Day>Last</Day></DaysOfMonth>")), "2026-12-31T01:00:00"),
			(From("2026-01-01T01:00:00", By("ByMonth", "<DaysOfMonth><Day>29</Day></DaysOfMonth><Months><February/></Months>")), "2028-02-29T01:00:00"), (From("2026-01-01T01:00:00", By("ByMonthDayOfWeek", "<Weeks><Week>1</Week></Weeks><DaysOfWeek><Monday/></DaysOfWeek>")), "2027-01-04T01:00:00"),
			(From("2026-01-01T01:00:00", By("ByMonthDayOfWeek", "<Weeks><Week>Last</Week></Weeks><DaysOfWeek><Thursday/></DaysOfWeek>")), "2026-12-31T01:00:00"), (From("2027-02-01T09:00:00", By("ByDay", day)), ""),
			(From("2026-01-01T12:30:00", By("ByDay", day), all), ""), (From("2026-01-01T09:00:00", By("ByDay", day), hours), "2026-12-31T09:00:00"), (From("2026-01-01T17:00:00", By("ByDay", day), hours), ""), (From("2026-01-01T09:00:00", By("ByDay", day), ever), ""),
			(From("2026-01-01T09:00:00", "<EndBoundary>2026-06-01T00:00:00</EndBoundary>" + By("ByDay", day)), ""), (From("2026-01-01T09:00:00", "<EndBoundary>2026-12-30T23:00:00</EndBoundary>" + By("ByDay", day)), "off"),
			(From("2026-12-30T09:00:00", "<Enabled>true</Enabled>", kind: "TimeTrigger"), "off"), (From("2026-12-30T09:00:00", kind: "TimeTrigger"), "off"), (From("2026-12-30T19:00:00", kind: "TimeTrigger"), ""), (From("2026-12-30T09:00:00", "", ever, "TimeTrigger"), ""), (From("2026-12-30T09:00:00", "<Enabled>false</Enabled>", kind: "TimeTrigger"), "")
		};
		List<string> bad = new List<string>();
		foreach ((string start, string next) in starts)
		{
			string xml = Task_("<LogonTrigger><Enabled>true</Enabled></LogonTrigger>" + start), to = TskAhead.Of(xml, now, out bool over), from = start.Substring(start.IndexOf("<StartBoundary>", StringComparison.Ordinal) + 15).Split('<')[0];
			string want = next == "" ? xml : next != "off" ? xml.Replace(from, next) : start.Contains("<Enabled>") ? xml.Replace(start, start.Replace("<Enabled>true", "<Enabled>false")) : xml.Replace(start, start.Replace("</StartBoundary>", "</StartBoundary><Enabled>false</Enabled>"));
			if (to.Replace(" />", "/>") != want || over != (next == "off") || next != "" && TskAhead.Of(Task_(start, makesUp: false), now, out _) != Task_(start, makesUp: false))
			{
				bad.Add(from + " -> " + to.Substring(to.IndexOf("<Triggers>", StringComparison.Ordinal)));
			}
		}
		t.Check("a start that is over moves to the next time it comes", bad.Count == 0, starts.Length + " tried " + string.Join("; ", bad));

		// deleted, and put back days later in the evening
		TskBook.QaKept!.Clear();
		Fake f = new Fake();
		const string daily = @"\Fabrikam\Every morning", single = @"\Fabrikam\One time";
		f.Add(daily, 3, Task_(From("2026-01-01T09:00:00", By("ByDay", day))));
		f.Add(single, 3, Task_(From("2026-01-01T09:00:00", "<Enabled>true</Enabled>", kind: "TimeTrigger")));
		TskBook.Delete(f, f.All[daily]);
		TskBook.Delete(f, f.All[single]);
		string? no = TskBook.PutBack(f, TskBook.All().First(d => d.Path == daily), out _, out bool late);
		DateTime at = no == null ? DateTime.Parse(System.Xml.Linq.XElement.Parse(f.All[daily].Xml).Descendants(TskWords.N + "StartBoundary").First().Value, System.Globalization.CultureInfo.InvariantCulture) : default;
		t.Check("a daily one that is put back does not run at once", no == null && !late && at > DateTime.Now && at <= DateTime.Now.AddDays(1.0) && at.TimeOfDay == TimeSpan.FromHours(9.0) && f.All[daily].When[0] == "Every day at 09:00", no + " " + at.ToString("s"));

		TskWindow w = t.Show(new TskWindow(host: f), 1100.0, 760.0);
		w.Live(false);
		t.Until(() => w.QaNames.Count > 0);
		w.To(TskWindow.G.Gone);
		w.Restore(new List<TskWindow.Tsk> { w.QaOf(single) });
		bool told = t.Until(() => w.QaCard.Contains("is off now"));
		t.Check("nor does one that had a single time, and that is said", told && f.All[single].When[0].EndsWith("(off)", StringComparison.Ordinal), w.QaCard);

		string file = Path.Combine(t.Out, "An old start.xml");
		File.WriteAllText(file, Task_(From("2026-01-01T09:00:00", "<Enabled>true</Enabled>", kind: "TimeTrigger") + From("2026-01-01T09:00:00", By("ByDay", day))), Encoding.Unicode);
		w.Import(file);
		t.Until(() => w.QaCover.Contains("A task from a file"));
		bool says = w.QaCover.Any(s => s.Contains("comes in switched off"));
		_shots.Add(w, "an old start");
		Press(w.QaPart<FilesButton>("Take it in"));
		bool there = t.Until(() => f.All.ContainsKey(@"\An old start") && w.QaCard.Contains("taken in"));
		t.Check("nor one that comes from a file", says && there && f.All[@"\An old start"].When is [var one, "Every day at 09:00"] && one.EndsWith("(off)", StringComparison.Ordinal) && !f.All[@"\An old start"].Xml.Contains("2026-01-01T09:00:00</StartBoundary><Enabled>true</Enabled><Sch"), w.QaCard);
		w.Close();
		t.Rest(50);
	}

	// A standard account was asked for the password of an administrator: the window runs in that one's account.
	private static void Persons(AppsDiagnostics.Test t)
	{
		const string me = @"PC\Admin", who = @"PC\Maria";
		static string Of(string xml, string what) => System.Xml.Linq.XElement.Parse(xml).Descendants(TskWords.N + what).FirstOrDefault()?.Value ?? "";
		static string Runs(string xml) => System.Xml.Linq.XElement.Parse(xml).Descendants(TskWords.N + "Principal").First().Element(TskWords.N + "UserId")!.Value;
		TskNew New(int when, bool highest = false, string? person = who) => new TskNew { Name = "x", File = "x.exe", When = when, Highest = highest, For = person };
		string sign = New(TskNew.SignIn).Xml(me), start = New(TskNew.Start).Xml(me), high = New(TskNew.SignIn, true).Xml(me), plain = New(TskNew.SignIn, true, null).Xml(me);
		string SignsIn(string xml) => System.Xml.Linq.XElement.Parse(xml).Descendants(TskWords.N + "LogonTrigger").First().Element(TskWords.N + "UserId")!.Value;
		t.Check("a new task starts and runs for the person at the screen", SignsIn(sign) == who && Runs(sign) == who && Of(sign, "Author") == who && Of(sign, "LogonType") == "InteractiveToken" && New(TskNew.SignIn).Logon == 3, sign);
		t.Check("where that one's rights are not enough it runs in the other account, without anybody signed in there", Runs(start) == me && Of(start, "LogonType") == "S4U" && New(TskNew.Start).Logon == 2 && SignsIn(high) == who && Runs(high) == me && Of(high, "LogonType") == "S4U" && New(TskNew.SignIn, true).Logon == 2, high);
		t.Check("with one account everything is as before", SignsIn(plain) == me && Runs(plain) == me && Of(plain, "LogonType") == "InteractiveToken" && New(TskNew.SignIn, true, null).Logon == 3 && New(TskNew.SignIn, true, null).Runs(me) == "");
		TskBook.QaKept!.Clear();
		try
		{
			TskWindow.QaFor = new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null);
			string name = ToolRun.NameOf(TskWindow.QaFor), mine = Environment.UserDomainName + "\\" + Environment.UserName;
			Fake f = new Fake();
			TskWindow w = t.Show(new TskWindow(host: f), 1100.0, 760.0);
			w.Live(false);
			t.Until(() => w.QaNames.Count > 0);
			w.NewOne(new TskNew { Name = "For somebody", File = "x.exe" });
			string Says() => w.QaCover.LastOrDefault(s => s.Contains("account")) ?? "";
			string a = Says();
			w.QaPart<RegTick>("With administrator rights, without being asked each time").IsChecked = true;
			string b = Says();
			t.Rest(60);
			_shots.Add(w, "in another account");
			w.QaPart<RegTick>("With administrator rights, without being asked each time").IsChecked = false;
			w.QaPart<RegTick>("When this PC starts").IsChecked = true;
			string c = Says();
			t.Check("the form names the account it will run in", a.Contains(name) && !a.Contains(mine) && b.Contains("account of " + mine) && b.Contains(name) && c.Contains("account of " + mine) && !c.Contains(name), a + " / " + b + " / " + c);
			w.QaPart<RegTick>("When you sign in").IsChecked = true;
			w.Make();
			t.Check("and it is made so", t.Until(() => f.All.ContainsKey(@"\For somebody")) && Runs(f.All[@"\For somebody"].Xml) == name && f.Last.Logon == 3, w.QaCard);
			w.Close();
		}
		finally
		{
			TskWindow.QaFor = null;
		}
		_shots.Save("repaired", 2);
		t.Rest(50);
	}
}
