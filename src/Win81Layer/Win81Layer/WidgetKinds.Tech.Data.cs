#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Win81Layer;

// ===== latest errors of the event log

// Level as Windows counts: 1 critical, 2 error, 3 warning.
internal sealed record LogLine(string Log, string Source, int Id, int Level, DateTime At, long Number);

// All of one source in one log.
internal sealed record LogGroup(string Log, string Source, LogLine Last, int Count, int Worst, int[] Ids)
{
	// Most sources of Windows begin with the same two words.
	internal string Name => Short(Source);

	internal static string Short(string source) => source.StartsWith("Microsoft-Windows-", StringComparison.Ordinal) && source.Length > 18 ? source.Substring(18) : source;

	internal string What = "";   // what the last one says
}

// One event while it is open. What it says is asked of it then: to search for it again by its number Windows goes through the whole log.
internal sealed record LogEvent(LogLine Line, Func<string?> Says, Action Close);

internal static class LogBook
{
	internal static readonly string[] Logs = { "System", "Application" };

	internal static readonly (string Id, string Name, string Short, int Hours)[] Spans = { ("1", "Last 24 hours", "24 hours", 24), ("7", "Last 7 days", "7 days", 168), ("30", "Last 30 days", "30 days", 720) };

	// The same condition for reading and for Event Viewer: XPath as in "Consuming Events" (timediff counts milliseconds back from now).
	internal static string Which(int hours, bool warnings, string? source = null, long after = 0) =>
		"*[System[" + (source == null ? "" : "Provider[@Name='" + source + "'] and ") + "(Level=1 or Level=2" + (warnings ? " or Level=3" : "") + ") and TimeCreated[timediff(@SystemTime) <= " + (hours * 3600000L).ToString(CultureInfo.InvariantCulture) + "]" + (after > 0 ? " and EventRecordID > " + after.ToString(CultureInfo.InvariantCulture) : "") + "]]";

	// "/c and /f belong together" (eventvwr /?). A quote in a source would end the filter: the log alone is opened then.
	internal static string Viewer(string log, int hours, bool warnings, string? source) => source != null && source.IndexOfAny(new[] { '\'', '"' }) >= 0 ? "/c:" + log : "/c:" + log + " /f:\"" + Which(hours, warnings, source) + "\"";

	// (more than this in one log says nothing more)
	internal const int Most = 5000;

	// A log from its newest event back. Windows keeps no list of levels, times or numbers: with a condition it looks at every event down to
	// the oldest one, without one only at those that are taken. (The tests have a log of their own here.)
	internal static Func<string, string?, IEnumerable<LogEvent>> Newest = Real;

	private static IEnumerable<LogEvent> Real(string log, string? which)
	{
		using EventLogReader r = new EventLogReader(new EventLogQuery(log, PathType.LogName, which) { ReverseDirection = true }) { BatchSize = which == null ? 8 : 64 };
		while (r.ReadEvent() is { } e)
		{
			yield return new LogEvent(new LogLine(log, e.ProviderName ?? "", e.Id, e.Level ?? 0, e.TimeCreated ?? DateTime.MinValue, e.RecordId ?? 0L), e.FormatDescription, e.Dispose);
		}
	}

	// The errors of one log. last: the number of its newest event, of whatever level, up to which "had" is complete (0: nothing is known);
	// then only the few that came after it are looked at. open: the newest event of each source stays open, for what it says.
	internal static List<LogLine> Read(string log, int hours, bool warnings, ref long last, List<LogLine> had, Dictionary<(string, string), LogEvent> open)
	{
		void Keep(List<LogLine> l, LogEvent e)
		{
			l.Add(e.Line);
			if (!open.TryAdd((log, e.Line.Source), e))
			{
				e.Close();
			}
		}
		if (last > 0L)
		{
			List<LogLine> news = new List<LogLine>();
			long first = 0L;
			int looked = 0;
			foreach (LogEvent e in Newest(log, null))
			{
				long n = e.Line.Number;
				first = first == 0L ? n : first;
				if (n == last)
				{
					e.Close();
					last = first;
					return news.Concat(had).DistinctBy(x => x.Number).ToList();
				}
				if (n < last || ++looked > Most)
				{
					e.Close();
					break;
				}
				if (e.Line.Level is 1 or 2 || warnings && e.Line.Level == 3)
				{
					Keep(news, e);
				}
				else
				{
					e.Close();
				}
			}
			// (the one it knew is not there any more: the log was cleared, or so much was written that all of it is read again)
		}
		last = 0L;
		foreach (LogEvent e in Newest(log, null))
		{
			last = e.Line.Number;
			e.Close();
			break;
		}
		List<LogLine> l = new List<LogLine>();
		foreach (LogEvent e in Newest(log, Which(hours, warnings)))
		{
			Keep(l, e);
			if (l.Count == Most)
			{
				break;
			}
		}
		return l;
	}

	// The words of one event, in the language of Windows; "" when its source has left none.
	internal static string Words(LogLine l, LogEvent? open)
	{
		try
		{
			if (open != null)
			{
				return Plain(open.Says());
			}
			foreach (LogEvent e in Newest(l.Log, "*[System[EventRecordID=" + l.Number.ToString(CultureInfo.InvariantCulture) + "]]"))
			{
				try
				{
					return Plain(e.Says());
				}
				finally
				{
					e.Close();
				}
			}
		}
		catch (EventLogException)
		{
		}
		return "";

		static string Plain(string? s) => Regex.Replace(s ?? "", @"\s+", " ").Trim();
	}

	// Those a card shows, in either order, and what the last event of each says; what was said before is not asked again.
	internal static Dictionary<LogLine, string> Says(List<LogLine> all, IReadOnlyDictionary<LogLine, string> said, Dictionary<(string, string), LogEvent> open) =>
		Group(all, false).Take(8).Concat(Group(all, true).Take(8)).Select(g => g.Last).Distinct()
			.ToDictionary(x => x, x => said.TryGetValue(x, out string? had) ? had : Words(x, open.TryGetValue((x.Log, x.Source), out LogEvent? e) && e.Line == x ? e : null));

	internal static List<LogGroup> Group(IEnumerable<LogLine> all, bool latest) =>
		all.GroupBy(l => (l.Log, l.Source)).Select(g => new LogGroup(g.Key.Log, g.Key.Source, g.MaxBy(l => l.At)!, g.Count(), g.Min(l => l.Level == 0 ? 2 : l.Level), g.GroupBy(l => l.Id).OrderByDescending(i => i.Count()).Select(i => i.Key).ToArray()))
			.OrderBy(g => latest ? 0 : g.Worst == 1 ? 0 : 1).ThenByDescending(g => latest ? 0 : g.Count).ThenByDescending(g => g.Last.At).ToList();

	// How many in each part of the time: an hour each for a day, a day each for a week or a month.
	internal static int[] Bars(IEnumerable<LogLine> all, int hours, DateTime now)
	{
		int step = hours <= 24 ? 1 : 24, n = hours / step;
		int[] b = new int[n];
		foreach (LogLine l in all)
		{
			int i = n - 1 - (int)Math.Floor((now - l.At).TotalHours / step);
			if (i >= 0 && i < n)
			{
				b[i]++;
			}
		}
		return b;
	}

	internal static List<LogLine> MadeUp(string state)
	{
		List<LogLine> l = new List<LogLine>();
		void Add(string log, string source, int id, int level, params double[] hoursAgo)
		{
			foreach (double h in hoursAgo)
			{
				l.Add(new LogLine(log, source, id, level, TechView.MadeNow.AddHours(-h), 1000 + l.Count));
			}
		}
		if (state == "none")
		{
			return l;
		}
		Add("System", "Microsoft-Windows-DistributedCOM", 10010, 2, 0.4, 1.2, 1.3, 5.1, 9.6, 14.2, 20.8);
		Add("Application", "Application Error", 1000, 2, 2.6, 2.7, 11.3);
		Add("System", "Service Control Manager", 7031, 2, 6.2, 15.5);
		Add("System", "Microsoft-Windows-WindowsUpdateClient", 20, 2, 8.4);
		Add("Application", ".NET Runtime", 1026, 2, 2.6);
		if (state == "critical")
		{
			Add("System", "Microsoft-Windows-Kernel-Power", 41, 1, 4.1);
			Add("System", "Disk", 7, 2, 3.0, 3.1, 3.2, 3.3);
			Add("Application", "Windows Error Reporting", 1001, 2, 21.0);
		}
		return l;
	}
}

// Columns from the left, the oldest first; the last one is now.
internal sealed class TechColumns : WidgetPart
{
	internal int[] Of = Array.Empty<int>();

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight;
		if (Of.Length == 0 || w < 8.0 || h < 8.0)
		{
			return;
		}
		double step = w / Of.Length, wide = Math.Max(1.5, step - Math.Max(1.0, Math.Min(4.0, step * 0.3))), round = Tone.Tiles ? 0.0 : Math.Min(2.0, wide / 2.0);
		int most = Math.Max(1, Of.Max());
		for (int i = 0; i < Of.Length; i++)
		{
			double x = i * step + (step - wide) / 2.0, high = Of[i] == 0 ? 2.0 : Math.Max(4.0, Of[i] / (double)most * h);
			dc.DrawRoundedRectangle(Of[i] == 0 ? Tone.Track : Tone.Sign, null, new Rect(x, h - high, wide, high), round, round);
		}
	}
}

internal sealed class EventsView : TechView
{
	private sealed class Known
	{
		internal string Of = "";

		internal List<LogLine>? All;

		internal Dictionary<LogLine, string> Words = new Dictionary<LogLine, string>();   // what the last ones say

		internal Dictionary<string, long> Last = new Dictionary<string, long>();   // the number of the newest event of each log

		internal long Whole, Asked;

		internal string Trouble = "";
	}

	private (string Id, string Name, string Short, int Hours) Span_ => LogBook.Spans.FirstOrDefault(s => s.Id == Item.Get("span"), LogBook.Spans[0]);

	private bool Warnings => Item.Get("warnings") == "1";

	private bool Latest => Item.Get("order") == "latest";

	private string Of => Span_.Id + (Warnings ? "w" : "");

	protected override void Show()
	{
		Known k = State<Known>();
		string trouble = Made ? Pretend == "error" ? "The log could not be read" : "" : k.Trouble;
		List<LogLine>? all = Made ? LogBook.MadeUp(Pretend) : k.Of == Of ? k.All : null;
		if (trouble.Length > 0)
		{
			Beside("");
			Fill("!" + trouble, () => Empty(0xE7BA, trouble, Size == "S" ? "" : "Windows may not allow it to this account."));
			return;
		}
		if (all == null)
		{
			return;
		}
		DateTime from = Now.AddHours(-Span_.Hours);
		List<LogLine> l = all.Where(x => x.At >= from).ToList();
		Beside(Size == "S" || l.Count == 0 ? "" : l.Count + " in " + Span_.Short);
		// (the hours go on though nothing new came)
		Fill(Of + Latest + "|" + l.Count + "|" + l.FirstOrDefault()?.Number + "|" + Now.ToString("ddHH", CultureInfo.InvariantCulture) + "|" + k.Words.Count, () => l.Count == 0 ? Empty(0xE73E, Warnings ? "No errors and warnings" : "No errors", Size == "S" ? "" : "Nothing in System and Application in the last " + Span_.Short + ".") : Size == "S" ? Small(l) : Lines(l));
	}

	protected override void Ask()
	{
		Known k = State<Known>();
		string of = Of;
		long now = Environment.TickCount64;
		if (k.Of == of && k.All != null && now - k.Asked < 20000)
		{
			return;
		}
		// Only what is new; all of it again every half hour, because a log can be cleared.
		bool whole = k.Of != of || k.All == null || now - k.Whole > 1800000;
		List<LogLine> had = whole ? new List<LogLine>() : k.All!;
		int hours = Span_.Hours;
		bool warnings = Warnings;
		Dictionary<string, long> last = whole ? new Dictionary<string, long>() : new Dictionary<string, long>(k.Last);
		Dictionary<LogLine, string> said = k.Words;
		Read<(List<LogLine> All, Dictionary<LogLine, string> Words, string Trouble)>(delegate
		{
			List<LogLine> l = new List<LogLine>();
			Dictionary<(string, string), LogEvent> open = new Dictionary<(string, string), LogEvent>();
			try
			{
				foreach (string log in LogBook.Logs)
				{
					long at = last.GetValueOrDefault(log);
					l.AddRange(LogBook.Read(log, hours, warnings, ref at, had.Where(x => x.Log == log).ToList(), open));
					last[log] = at;
				}
				DateTime from = DateTime.Now.AddHours(-hours);
				l = l.Where(x => x.At >= from).OrderByDescending(x => x.At).ToList();
				return (l, LogBook.Says(l, said, open), "");
			}
			catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException)
			{
				Logger.Log("Widgets: event log: " + ex.Message);
				last.Clear();   // (all of it again the next time)
				return (had, said, "The log could not be read");
			}
			finally
			{
				foreach (LogEvent e in open.Values)
				{
					e.Close();
				}
			}
		}, delegate((List<LogLine> All, Dictionary<LogLine, string> Words, string Trouble) r)
		{
			(k.All, k.Words, k.Last, k.Of, k.Trouble, k.Asked) = (r.All, r.Words, last, of, r.Trouble, Environment.TickCount64);
			if (whole)
			{
				k.Whole = k.Asked;
			}
			Show();
			if (of != Of)
			{
				Owner?.Soon();   // (another span was chosen meanwhile)
			}
		});
	}

	protected override long Again(long now) => now + (State<Known>().Of == Of ? 60000 : 1500);

	private void Viewer(LogGroup? g)
	{
		if (!Made)
		{
			Open("eventvwr.exe", LogBook.Viewer(g?.Log ?? "System", Span_.Hours, Warnings, g?.Source));
		}
	}

	private string Many(int n) => n == 1 ? Warnings ? "error or warning" : "error" : Warnings ? "errors and warnings" : "errors";

	private FrameworkElement Small(List<LogLine> l)
	{
		List<LogGroup> g = LogBook.Group(l, false);
		int critical = l.Count(x => x.Level == 1);
		StackPanel s = new StackPanel { VerticalAlignment = Tone.Tiles ? VerticalAlignment.Top : VerticalAlignment.Center };
		s.Children.Add(Figure(l.Count >= LogBook.Most ? LogBook.Most + "+" : l.Count.ToString(CultureInfo.InvariantCulture), 40.0));
		s.Children.Add(Text((Warnings ? "entries in " : Many(l.Count) + " in ") + Span_.Short, Tone.Small + 1.0));
		s.Children.Add(Put(critical > 0 ? Said(false, critical + " critical") : Text(g[0].Name, Tone.Small, Tone.Ink2), 0.0, 5.0));
		FrameworkElement p = Press(Put(s, 6.0, 0.0, 6.0), "Open Event Viewer", delegate { Viewer(critical > 0 ? g[0] : null); }, tip: false);
		p.ToolTip = string.Join("\n", g.Take(10).Select(x => x.Count + "  " + x.Name + " (" + x.Log + ")")) + "\nClick to open Event Viewer.";
		return Put(p, -6.0, 0.0, -6.0);
	}

	private FrameworkElement Lines(List<LogLine> l)
	{
		bool large = Size == "L";
		List<LogGroup> g = LogBook.Group(l, Latest);
		int room = large ? Math.Clamp(g.Count, 5, 7) : 4;
		System.Windows.Controls.Primitives.UniformGrid rows = new System.Windows.Controls.Primitives.UniformGrid { Columns = 1, Rows = room };
		foreach (LogGroup x in g.Take(room))
		{
			rows.Children.Add(Line(x));
		}
		if (!large)
		{
			return rows;
		}
		DockPanel d = new DockPanel();
		int[] bars = LogBook.Bars(l, Span_.Hours, Now);
		TechColumns c = new TechColumns { Tone = Tone, Of = bars, Height = 42.0, ToolTip = bars.Length == 24 ? "Each column is an hour; the last one is the hour until now.\nMost in one hour: " + bars.Max() : "Each column is a day; the last one is the 24 hours until now.\nMost in one day: " + bars.Max() };
		d.Children.Add(To(Put(c, 0.0, 2.0, 0.0, 10.0), Dock.Top));
		d.Children.Add(rows);
		return d;
	}

	private FrameworkElement Line(LogGroup g)
	{
		DockPanel d = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
		bool today = Now.Date == g.Last.At.Date;
		d.Children.Add(To(Put(Glyph(g.Worst == 1 ? 0xEB90 : g.Worst == 2 ? 0xE783 : 0xE7BA, 13.0, g.Worst == 3 ? Tone.Ink2 : Tone.Hot), 0.0, 0.0, 9.0, down: VerticalAlignment.Center), Dock.Left));
		d.Children.Add(To(new Grid { MinWidth = 26.0, Children = { Put(Even(Text(g.Count.ToString(CultureInfo.InvariantCulture), Tone.Normal, weight: Strong, at: HorizontalAlignment.Right)), down: VerticalAlignment.Center) } }, Dock.Right));
		d.Children.Add(To(Put(Even(Text(g.Last.At.ToString(today ? "HH:mm" : "d MMM", CultureInfo.InvariantCulture), Tone.Small, Tone.Ink2)), 10.0, down: VerticalAlignment.Center), Dock.Right));
		d.Children.Add(Text(g.Name, Tone.Normal, weight: g.Worst == 1 ? Strong : null));
		FrameworkElement p = Press(Put(d, 6.0, 0.0, 6.0), g.Name + ": " + g.Count + " in " + g.Log + ". Open it in Event Viewer", delegate { Viewer(g); }, tip: false);
		string says = Made ? "" : State<Known>().Words.GetValueOrDefault(g.Last, "");
		p.ToolTip = g.Source + " in " + g.Log + "\n" + g.Count + (g.Worst == 1 ? ", at least one of them critical" : "") + ", event " + string.Join(", ", g.Ids.Take(5)) + (g.Ids.Length > 5 ? "\u2026" : "") + "\nLast: " + Long(g.Last.At) + ", event " + g.Last.Id + (says.Length > 0 ? "\n" + Wrapped(says.Length > 300 ? says.Substring(0, 300) + "\u2026" : says) : "") + "\nClick to open it in Event Viewer.";
		return Put(p, -6.0, 0.0, -6.0);
	}

	// (a hint does not break its lines by itself)
	internal static string Wrapped(string s, int most = 78)
	{
		StringBuilder b = new StringBuilder();
		int line = 0;
		foreach (string w in s.Split(' '))
		{
			if (line > 0 && line + 1 + w.Length > most)
			{
				b.Append('\n');
				line = 0;
			}
			else if (line > 0)
			{
				b.Append(' ');
				line++;
			}
			b.Append(w);
			line += w.Length;
		}
		return b.ToString();
	}

	private void Keep(string name, string? value)
	{
		Item.Set.Remove(name);
		if (value != null)
		{
			Item.Set[name] = value;
		}
		State<Known>().Asked = 0;
		Chosen();
	}

	internal override void Menu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Sub("Time", 0xE823, LogBook.Spans.Select(s => (object)TaskbarContextMenu.Choice(s.Name, s.Id == Span_.Id, delegate { Keep("span", s.Id == "1" ? null : s.Id); })).ToArray()));
		m.Items.Add(TaskbarContextMenu.Check("Warnings too", Warnings, on => Keep("warnings", on ? "1" : null)));
		m.Items.Add(TaskbarContextMenu.Check("Latest first", Latest, on => Keep("order", on ? "latest" : null)));
		m.Items.Add(TaskbarContextMenu.Leaf("Event Viewer", 0xE7BA, delegate { Open("eventvwr.msc"); }));
		m.Items.Add(TaskbarContextMenu.Leaf("Reliability history", 0xE9D9, delegate { Open("perfmon.exe", "/rel"); }));
	}
}

// ===== hash of a file

internal sealed record HashJob(string Path, string Kind)
{
	internal long Size, Done, Took;   // bytes; milliseconds

	internal DateTime Changed;

	internal string Hex = "", Trouble = "";

	internal bool? Same;   // as the one in the clipboard; null: none was there

	internal int Others;   // so many of its length are in the clipboard, and it is none of them

	internal string ClipKind = "";   // the clipboard holds one of another kind

	internal bool Looks;   // the clipboard has not answered yet

	internal bool Open;   // another program still has the file open for writing

	// (what may not be finished is not called another one. The same is the same, whoever has it open.)
	internal void Take(HashClip c) => (Same, Others, ClipKind, Looks) = (Open && c.Same == false ? null : c.Same, c.Others, c.Kind, false);

	internal readonly CancellationTokenSource Stop = new CancellationTokenSource();

	internal string Name => System.IO.Path.GetFileName(Path);

	internal bool Busy => Hex.Length == 0 && Trouble.Length == 0;
}

// What the clipboard says about a hash.
internal sealed record HashClip(bool? Same, int Others, string Kind);

internal static class Hashes
{
	// (MD5 and SHA-1 only to compare with what somebody has published: both can be forged)
	internal static readonly (string Name, int Length, HashAlgorithmName Id)[] All = { ("SHA-256", 64, HashAlgorithmName.SHA256), ("SHA-512", 128, HashAlgorithmName.SHA512), ("SHA-384", 96, HashAlgorithmName.SHA384), ("SHA-1", 40, HashAlgorithmName.SHA1), ("MD5", 32, HashAlgorithmName.MD5) };

	// Read as it is, also while others write to it. What that means for the hash is in j. looks: for the tests, before and after the reading.
	internal static void Read(HashJob j, Action? looks = null)
	{
		using FileStream s = new FileStream(j.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
		Run(j, s, delegate
		{
			looks?.Invoke();
			j.Open |= Written(j.Path);
			return Facts(s);
		});
	}

	// From the open file and not by its name: a link has a length and a time of its own, and the file may have another name by the end.
	internal static (long Size, DateTime Changed) Facts(FileStream s) => (RandomAccess.GetLength(s.SafeFileHandle), File.GetLastWriteTime(s.SafeFileHandle));

	// Whether another program has it open for writing: then Windows does not open it for somebody who wants nobody to write to it. Some
	// downloads have their full length from the start, and their time may change only when the program closes them.
	// (Opened for a moment only, before and after: nobody who wants to write is kept waiting while it is read.)
	internal static bool Written(string path)
	{
		try
		{
			File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete).Dispose();
			return false;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return (ex.HResult & 0xFFFF) == 32;
		}
	}

	// facts: how long the file is and when it was written to, asked before and after. One that somebody still writes has no hash yet.
	internal static void Run(HashJob j, Stream from, Func<(long Size, DateTime Changed)>? facts = null)
	{
		if (facts != null)
		{
			(j.Size, j.Changed) = facts();
		}
		using IncrementalHash h = IncrementalHash.CreateHash(All.First(a => a.Name == j.Kind).Id);
		byte[] b = new byte[1 << 20];
		long t0 = Stopwatch.GetTimestamp();
		int n;
		while ((n = from.Read(b, 0, b.Length)) > 0)
		{
			j.Stop.Token.ThrowIfCancellationRequested();
			h.AppendData(b, 0, n);
			Interlocked.Add(ref j.Done, n);
		}
		j.Took = (long)Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
		if (facts != null && (facts() != (j.Size, j.Changed) || j.Done != j.Size))
		{
			j.Trouble = "The file changed while it was read";
			return;
		}
		j.Hex = Convert.ToHexStringLower(h.GetHashAndReset());
	}

	// (a longer text is searched up to here only, but for the hash itself to its end)
	internal const int Most = 200000;

	// All different hashes of one length in a text, whatever stands around them: "SHA256: 9F86...", a whole list of them, or the one with
	// blanks between its pairs that certutil once wrote.
	internal static List<string> In(string text, int length)
	{
		List<string> found = Regex.Matches(text, "(?<![0-9A-Fa-f])[0-9A-Fa-f]{" + length + "}(?![0-9A-Fa-f])").Select(m => m.Value.ToLowerInvariant()).Distinct().ToList();
		if (found.Count == 0 && text.Length <= 20000 && Regex.Replace(text, @"[\s:\-]", "") is string tight && tight.Length == length && tight.All(Uri.IsHexDigit))
		{
			found.Add(tight.ToLowerInvariant());
		}
		return found;
	}

	private static bool Holds(string text, string hex)
	{
		for (int i = 0; (i = text.IndexOf(hex, i, StringComparison.OrdinalIgnoreCase)) >= 0; i++)
		{
			if ((i == 0 || !Uri.IsHexDigit(text[i - 1])) && (i + hex.Length == text.Length || !Uri.IsHexDigit(text[i + hex.Length])))
			{
				return true;
			}
		}
		return false;
	}

	// One of them is it: the same. There are some and none is it: another one, which is what the card is there to say. None at all: perhaps
	// one of another kind.
	internal static HashClip Against(string hex, string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return new HashClip(null, 0, "");
		}
		if (Holds(text, hex))
		{
			return new HashClip(true, 0, "");
		}
		text = text.Length > Most ? text.Substring(0, Most) : text;
		List<string> all = In(text, hex.Length);
		return all.Contains(hex) ? new HashClip(true, 0, "") : all.Count > 0 ? new HashClip(false, all.Count, "") : new HashClip(null, 0, All.FirstOrDefault(a => a.Length != hex.Length && In(text, a.Length).Count > 0).Name ?? "");
	}
}

internal sealed class HashView : TechView
{
	private sealed class Known
	{
		internal HashJob? Job;

		// Shows it on the card that stands there now: a card is built again in another size while a large file is read.
		internal Action? Show;
	}

	private static readonly FontFamily Mono = new FontFamily("Cascadia Mono, Consolas");

	private WidgetBar? _bar;

	private TextBlock? _share;

	private string Kind => Hashes.All.Any(a => a.Name == Item.Get("kind")) ? Item.Get("kind")! : "SHA-256";

	internal override bool Drops => true;

	internal override bool Takes(IDataObject data) => data.GetDataPresent(DataFormats.FileDrop);

	internal override void Take(IDataObject data)
	{
		if (data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
		{
			Begin(files[0]);
		}
	}

	private HashJob? Job
	{
		get
		{
			if (!Made)
			{
				return State<Known>().Job;
			}
			HashJob j = new HashJob(@"C:\Downloads\Contoso-24.2.iso", "SHA-256") { Size = 6114656256L, Done = 2568155627L, Took = 4210, Changed = new DateTime(2026, 11, 3, 14, 22, 0) };
			switch (Pretend)
			{
			case "none": return null;
			case "busy": return j;
			case "error": j.Trouble = "Another program holds the file"; return j;
			case "other": (j.Same, j.Others) = (false, 1); break;
			case "list": (j.Same, j.Others) = (false, 12); break;
			case "looks": j.Looks = true; break;
			case "open": j.Open = true; break;
			case "plain": break;
			case "sha1": j.ClipKind = "SHA-1"; break;
			default: j.Same = true; break;
			}
			j.Hex = "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08";
			return j;
		}
	}

	protected override void Show()
	{
		HashJob? j = Job;
		if (j is { Busy: true } && _bar != null)
		{
			double share = j.Size > 0 ? Math.Clamp(j.Done / (double)j.Size, 0.0, 1.0) : 0.0;
			_bar.To = share;
			_bar.InvalidateVisual();
			_share!.Text = N(share * 100.0, "0") + " %";
			return;
		}
		Beside(j == null || Size == "S" ? "" : j.Kind);
		Fill(j == null ? "none" : j.Path + j.Kind + j.Hex + j.Trouble + j.Same + j.Others + j.ClipKind + j.Looks + j.Open, delegate
		{
			_bar = null;
			return j == null ? Empty(0xE8A5, Size == "S" ? "Drop a file here" : "Drop a file here for its " + Kind, "", "Choose a file", Choose)
				: j.Trouble.Length > 0 ? Wrong(j) : j.Busy ? Busy(j) : Done(j);
		});
	}

	protected override void Ask()
	{
	}

	// (the share of a large file, four times a second while the card can be seen)
	protected override long Again(long now) => Job is { Busy: true } ? now + 250 : long.MaxValue;

	private void Choose()
	{
		if (Made)
		{
			return;
		}
		OpenFileDialog ask = new OpenFileDialog { Title = "A file to take the hash of", CheckFileExists = true };
		if (ask.ShowDialog() == true)
		{
			Begin(ask.FileName);
		}
	}

	private void Begin(string path)
	{
		Known k = State<Known>();
		k.Job?.Stop.Cancel();
		HashJob j = k.Job = new HashJob(path, Kind) { Looks = true };
		_bar = null;
		System.Windows.Threading.Dispatcher ui = Dispatcher_;
		Task.Run(async delegate
		{
			try
			{
				if (Directory.Exists(path))
				{
					j.Trouble = "A folder has no hash";
				}
				else
				{
					Hashes.Read(j);
				}
			}
			catch (OperationCanceledException)
			{
				return;
			}
			catch (Exception ex)
			{
				j.Trouble = ex is FileNotFoundException or DirectoryNotFoundException ? "The file is not there any more" : ex is UnauthorizedAccessException ? "Windows does not let you read it" : ex is IOException && (ex.HResult & 0xFFFF) is 32 or 33 ? "Another program holds the file" : "The file could not be read";
				Logger.Log("Widgets: hash: " + ex.GetType().Name + " 0x" + ex.HResult.ToString("X8", CultureInfo.InvariantCulture));   // (its words hold the whole path)
			}
			if (j.Hex.Length > 0)
			{
				await Compared(k, j, ui).ConfigureAwait(false);
			}
			else
			{
				_ = ui.BeginInvoke((Action)delegate { Shown(k, j); });
			}
		});
		Anew();
	}

	private static void Shown(Known k, HashJob j)
	{
		if (k.Job == j)
		{
			k.Show?.Invoke();
		}
	}

	// Mostly the clipboard answers at once, and the card changes once. The program that holds the text may need long to hand it over: then
	// the hash is shown meanwhile, and nothing waits.
	private static async Task Compared(Known k, HashJob j, System.Windows.Threading.Dispatcher ui)
	{
		Task<HashClip> look = Look(j.Hex);
		if (await Task.WhenAny(look, Task.Delay(300)).ConfigureAwait(false) != look)
		{
			_ = ui.BeginInvoke((Action)delegate
			{
				j.Looks = true;
				Shown(k, j);
			});
		}
		HashClip says = await look.ConfigureAwait(false);
		await ui.InvokeAsync(delegate
		{
			j.Take(says);
			Shown(k, j);
		});
	}

	private static System.Windows.Threading.Dispatcher Dispatcher_ => System.Windows.Threading.Dispatcher.CurrentDispatcher;

	private void Anew()
	{
		_bar = null;
		Show();
		Owner?.Soon();
	}

	internal override FrameworkElement Build()
	{
		_bar = null;
		State<Known>().Show = Anew;
		return base.Build();
	}

	internal override void Dispose()
	{
		base.Dispose();
		Known k = State<Known>();
		Action? mine = k.Show;
		if (k.Job is { Busy: true })
		{
			// (the card was taken away, and not only built again)
			Task.Delay(3000).ContinueWith(delegate
			{
				if (k.Show == mine)
				{
					k.Job?.Stop.Cancel();
				}
			});
		}
	}

	// In place of the clipboard, for the tests.
	internal static Func<string?>? Clip;

	private static readonly Queue<(string Hex, TaskCompletionSource<HashClip> Says)> Looks = new Queue<(string, TaskCompletionSource<HashClip>)>();

	private static bool _looks;

	// The clipboard is read and searched on a thread of its own, which ends when nothing waits any more. One at a time: one that hangs in
	// another program is not joined by a second.
	private static Task<HashClip> Look(string hex)
	{
		TaskCompletionSource<HashClip> says = new TaskCompletionSource<HashClip>(TaskCreationOptions.RunContinuationsAsynchronously);
		lock (Looks)
		{
			Looks.Enqueue((hex, says));
			if (_looks)
			{
				return says.Task;
			}
			_looks = true;
		}
		Thread t = new Thread((ThreadStart)delegate
		{
			while (true)
			{
				(string Hex, TaskCompletionSource<HashClip> Says) one;
				lock (Looks)
				{
					if (!Looks.TryDequeue(out one))
					{
						_looks = false;
						return;
					}
				}
				HashClip got = new HashClip(null, 0, "");
				try
				{
					got = Hashes.Against(one.Hex, Clip != null ? Clip() : Clipboard.ContainsText() ? Clipboard.GetText() : null);
				}
				catch (Exception ex)   // (another program holds the clipboard, or has nothing to hand over after all)
				{
					Logger.Log("Widgets: hash: the clipboard: " + ex.GetType().Name);
				}
				one.Says.SetResult(got);
			}
		}) { IsBackground = true, Name = "Win81HashClip" };
		t.SetApartmentState(ApartmentState.STA);
		t.Start();
		return says.Task;
	}

	internal static string SizeWord(long n)
	{
		string[] units = { "bytes", "KB", "MB", "GB", "TB" };
		double v = n;
		int u = 0;
		while (v >= 1024.0 && u < 4)
		{
			v /= 1024.0;
			u++;
		}
		return u == 0 ? n + " bytes" : N(v, v >= 100.0 ? "0" : v >= 10.0 ? "0.0" : "0.00") + " " + units[u];
	}

	private TextBlock Title(HashJob j)
	{
		TextBlock t = Text(j.Name, Tone.Normal, weight: Strong);
		t.ToolTip = j.Path;
		return t;
	}

	private FrameworkElement Wrong(HashJob j) => Empty(0xE7BA, j.Trouble, Size == "S" ? "" : j.Name, "Another file", Choose);

	private FrameworkElement Busy(HashJob j)
	{
		double share = j.Size > 0 ? j.Done / (double)j.Size : 0.0;
		_bar = new WidgetBar { Tone = Tone, To = share, Height = 6.0 };
		_share = Even(Text(N(share * 100.0, "0") + " %", Tone.Small, Tone.Ink2));
		StackPanel s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
		s.Children.Add(Title(j));
		if (j.Size > 0 && Size != "S")
		{
			s.Children.Add(Put(Text(SizeWord(j.Size), Tone.Small, Tone.Ink2), 0.0, 1.0));
		}
		s.Children.Add(Put(_bar, 0.0, 10.0));
		DockPanel d = new DockPanel();
		FrameworkElement no = Press(Put(Text("Cancel", Tone.Small + 1.0, Tone.Tiles ? Tone.Ink : Tone.Accent), 6.0, 2.0, 6.0, 2.0), "Cancel", delegate
		{
			if (!Made)
			{
				State<Known>().Job?.Stop.Cancel();
				State<Known>().Job = null;
				Anew();
			}
		}, tip: false);
		d.Children.Add(To(Put(no, 0.0, 0.0, -6.0), Dock.Right));
		d.Children.Add(Put(_share, down: VerticalAlignment.Center));
		s.Children.Add(Put(d, 0.0, 6.0));
		return s;
	}

	private FrameworkElement Verdict(HashJob j)
	{
		if (!j.Open || j.Same == true || j.Looks)
		{
			return Compares(j);
		}
		FrameworkElement open = Said(false, Size == "S" ? "Open for writing" : "Still open for writing elsewhere");
		open.ToolTip = Size == "S" ? null : StillOpen;   // (a small card has one hint for all of it)
		return open;
	}

	private const string StillOpen = "Another program still has the file open for writing. It may not be finished,\nand this is the hash of what stood in it when it was read.";

	private FrameworkElement Compares(HashJob j) => j.Same switch
	{
		true => Said(true, Size == "S" ? "Same as clipboard" : "The same as in the clipboard"),
		false => Said(false, j.Others < 2 ? Size == "S" ? "Not the clipboard's" : "Not the one in the clipboard" : Size == "S" ? "None of the list" : "None of the " + (j.Others < 100 ? j.Others + " " : "many ") + "in the clipboard"),
		_ => Said(null, j.Looks ? "Comparing\u2026" : j.ClipKind.Length > 0 ? Size == "S" ? "Clipboard: " + j.ClipKind : "The clipboard holds a " + j.ClipKind : Size == "S" ? "Nothing to compare" : "No hash in the clipboard")
	};

	private async void Against()
	{
		Known k = State<Known>();
		if (Made || k.Job is not { Hex.Length: > 0, Looks: false } j)
		{
			return;
		}
		await Compared(k, j, Dispatcher_);
		if (k.Job == j && !Gone)
		{
			Say(j.Same != null ? "Compared" : j.Open ? "No verdict yet" : "No hash there");
		}
	}

	private FrameworkElement Done(HashJob j)
	{
		if (Size == "S")
		{
			StackPanel s = new StackPanel { VerticalAlignment = Tone.Tiles ? VerticalAlignment.Top : VerticalAlignment.Center };
			s.Children.Add(Title(j));
			TextBlock code = Text(j.Hex.Substring(0, 8) + "\u2026" + j.Hex.Substring(j.Hex.Length - 4), 12.0, Tone.Ink2);
			code.FontFamily = Mono;
			s.Children.Add(Put(code, 0.0, 4.0));
			s.Children.Add(Put(Verdict(j), 0.0, 8.0));
			FrameworkElement p = Press(Put(s, 6.0, 0.0, 6.0), "Copy the " + j.Kind, delegate { Copy(j.Hex); }, tip: false);
			p.ToolTip = Long(j) + "\nClick to copy. Drop another file on the card for its hash.";
			return Put(p, -6.0, 0.0, -6.0);
		}
		bool large = Size == "L";
		// (in equal lines, in groups of eight, so that two of them can be compared by eye)
		int each = large ? j.Hex.Length <= 64 ? 16 : 32 : j.Hex.Length <= 64 ? 32 : j.Hex.Length / 2;
		double font = large ? each == 16 ? 24.0 : 14.0 : each == 32 ? 12.5 : j.Hex.Length == 96 ? 9.5 : 7.5;
		StackPanel lines = new StackPanel();
		for (int i = 0; i < j.Hex.Length; i += each)
		{
			string part = j.Hex.Substring(i, Math.Min(each, j.Hex.Length - i));
			TextBlock t = Text(large || each == 32 ? string.Join(" ", Enumerable.Range(0, (part.Length + 7) / 8).Select(g => part.Substring(g * 8, Math.Min(8, part.Length - g * 8)))) : part, font);
			t.FontFamily = Mono;
			lines.Children.Add(Put(t, 0.0, i == 0 ? 0.0 : large ? 3.0 : 1.0));
		}
		FrameworkElement hash = Press(Put(lines, 6.0, 2.0, 6.0, 2.0), "Copy the " + j.Kind, delegate { Copy(j.Hex); }, tip: false);
		hash.ToolTip = Long(j) + "\nClick to copy.";
		hash = Put(hash, -6.0, 0.0, -6.0);
		if (!large)
		{
			DockPanel foot = new DockPanel { Height = 28.0 };
			StackPanel keys = new StackPanel { Orientation = Orientation.Horizontal, Children = { Round(0xE8C8, 28.0, "Copy the " + j.Kind, delegate { Copy(j.Hex); }, 12.0), Put(Round(0xE8AB, 28.0, "Compare with the clipboard", Against, 12.0), 6.0), Put(Round(0xE8E5, 28.0, "Another file", Choose, 12.0), 6.0) } };
			foot.Children.Add(To(keys, Dock.Right));
			foot.Children.Add(Put(Verdict(j), down: VerticalAlignment.Center));
			DockPanel d = new DockPanel();
			d.Children.Add(To(foot, Dock.Bottom));
			d.Children.Add(To(Title(j), Dock.Top));
			d.Children.Add(Put(hash, -6.0, 0.0, -6.0, down: VerticalAlignment.Center));
			return d;
		}
		DockPanel all = new DockPanel();
		System.Windows.Controls.Primitives.UniformGrid chips = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Height = 30.0 };
		chips.Children.Add(Put(Chip(0xE8C8, "Copy", "Copy the " + j.Kind, delegate { Copy(j.Hex); }), 0.0, 0.0, 4.0));
		chips.Children.Add(Put(Chip(0xE8AB, "Compare", "Compare with the clipboard", Against), 4.0, 0.0, 4.0));
		chips.Children.Add(Put(Chip(0xE8E5, "Another", "Another file", Choose), 4.0));
		all.Children.Add(To(Put(chips, 0.0, 8.0), Dock.Bottom));
		all.Children.Add(To(Title(j), Dock.Top));
		all.Children.Add(To(Put(Text(SizeWord(j.Size) + Mid + "changed " + Exact(j.Changed), Tone.Small, Tone.Ink2), 0.0, 1.0), Dock.Top));
		all.Children.Add(To(Put(Verdict(j), 0.0, 4.0, 0.0, 2.0), Dock.Bottom));
		all.Children.Add(Put(hash, -6.0, 0.0, -6.0, down: VerticalAlignment.Center));
		return all;
	}

	private static string Long(HashJob j) => j.Path + "\n" + j.Kind + " of " + j.Size.ToString("N0", CultureInfo.InvariantCulture) + " bytes" + (j.Took >= 100 ? ", read in " + N(j.Took / 1000.0) + " s" : "") + (j.Open ? "\n" + StillOpen : "");

	internal override void Menu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Leaf("Choose a file\u2026", 0xE8E5, Choose));
		m.Items.Add(TaskbarContextMenu.Sub("Kind of hash", 0xE8EF, Hashes.All.Select(a => (object)TaskbarContextMenu.Choice(a.Name, a.Name == Kind, delegate
		{
			Item.Set.Remove("kind");
			if (a.Name != "SHA-256")
			{
				Item.Set["kind"] = a.Name;
			}
			Changed?.Invoke();
			if (!Made && State<Known>().Job is HashJob j)
			{
				Begin(j.Path);
			}
			else
			{
				Chosen();
			}
		})).ToArray()));
		if (Job is { Hex.Length: > 0 } had)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Copy", 0xE8C8, delegate { Copy(had.Hex); }));
			m.Items.Add(TaskbarContextMenu.Leaf("Copy with the name", 0xE8C8, delegate { Copy(had.Hex + " *" + had.Name); }));   // (as sha256sum writes it)
			m.Items.Add(TaskbarContextMenu.Leaf("Compare with the clipboard", 0xE8AB, Against));
			m.Items.Add(TaskbarContextMenu.Leaf("Clear", 0xE711, delegate
			{
				State<Known>().Job = null;
				Anew();
			}));
		}
	}
}

// ===== health of the disks, as Windows itself reports it

// Null: Windows or the disk does not say.
internal sealed record DiskFact(int Number, string Name, long Size, int Health, int Medium, int Bus)
{
	internal int? Warm, Warmest, Wear, Hours, Starts;

	internal long? ReadErrors, WriteErrors;

	internal string Firmware = "";

	internal int? Turns;

	internal string Letters = "";

	internal bool Counted;   // the counters of the disk could be read

	// HealthStatus and the others: as in Microsoft's pages on MSFT_PhysicalDisk and MSFT_StorageReliabilityCounter.
	internal string HealthWord => Health switch { 0 => "Healthy", 1 => "Warning", 2 => "Unhealthy", _ => "Not known" };

	internal bool? Good => Health switch { 0 => true, 1 or 2 => false, _ => null };

	internal string MediumWord => Medium switch { 3 => "HDD", 4 => "SSD", 5 => "SCM", _ => "Disk" };

	internal string BusWord => Bus switch { 1 => "SCSI", 2 => "ATAPI", 3 => "ATA", 4 => "1394", 5 => "SSA", 6 => "Fibre Channel", 7 => "USB", 8 => "RAID", 9 => "iSCSI", 10 => "SAS", 11 => "SATA", 12 => "SD", 13 => "MMC", 15 => "virtual", 16 => "Storage Spaces", 17 => "NVMe", _ => "" };

	// Counted in thousands, as disks are sold.
	internal string SizeWord => Size >= 1000000000000L ? TechView.N(Size / 1e12, "0.##") + " TB" : TechView.N(Math.Round(Size / 1e9), "0") + " GB";

	internal string Kind => (BusWord + " " + MediumWord).Trim();

	internal string WarmWord => Warm is int t ? t + " \u00B0C" : "";

	internal string Long => Name + (Letters.Length > 0 ? " (" + Letters + ")" : "") + "\nDisk " + Number + ", " + Kind + (Turns is int r ? ", " + r + " turns a minute" : "") + ", " + Size.ToString("N0", CultureInfo.InvariantCulture) + " bytes (" + TechView.N(Size / 1073741824.0) + " GiB)" + (Firmware.Length > 0 ? "\nFirmware " + Firmware : "")
		+ "\nHealth: " + HealthWord + (!Counted ? "\nTemperature, wear and hours: not known. Windows tells them only to an administrator, and not for every disk."
			: "\nTemperature: " + (Warm is int w ? w + " \u00B0C" + (Warmest is int x ? ", its limit is " + x + " \u00B0C" : "") : "not known")
			+ (Medium == 4 ? "\nWear: " + (Wear is int u ? u + " % of its life used, as the disk says" : "not known") : "")
			+ "\nOn for: " + (Hours is int h ? h.ToString("N0", CultureInfo.InvariantCulture) + " hours" : "not known") + (Starts is int s ? "\nStarts and stops: " + s.ToString("N0", CultureInfo.InvariantCulture) : "")
			+ (ReadErrors is long re ? "\nRead errors not corrected: " + re : "") + (WriteErrors is long we ? "\nWrite errors not corrected: " + we : ""));

	// ----- reading

	private static object? Get(object of, string name)
	{
		try
		{
			object? v = of.GetType().InvokeMember(name, BindingFlags.GetProperty, null, of, null);
			return v is DBNull ? null : v;
		}
		catch (Exception ex) when (ex is TargetInvocationException or COMException or MissingMemberException)
		{
			return null;   // (an older Windows does not know it)
		}
	}

	private static long? Number_(object of, string name) => Get(of, name) is { } v && long.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long n) ? n : null;

	private static object Call(object on, string what, params object[] with) => on.GetType().InvokeMember(what, BindingFlags.InvokeMethod, null, on, with)!;

	private static void Each(object found, Action<object> one)
	{
		try
		{
			foreach (object o in (IEnumerable)found)
			{
				try
				{
					one(o);
				}
				finally
				{
					Marshal.FinalReleaseComObject(o);
				}
			}
		}
		finally
		{
			Marshal.FinalReleaseComObject(found);
		}
	}

	// The storage classes of Windows (root\Microsoft\Windows\Storage), the same Get-PhysicalDisk and Get-StorageReliabilityCounter
	// show. The counters come only by way of their disk.
	internal static List<DiskFact> Read()
	{
		List<DiskFact> all = new List<DiskFact>();
		object locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator") ?? throw new InvalidOperationException("no WMI here"))!, service;
		try
		{
			// (128, wbemConnectFlagUseMaxWait: it gives up after two minutes. What is asked later has no such limit, so the card has its own.)
			service = Call(locator, "ConnectServer", ".", @"root\Microsoft\Windows\Storage", "", "", "", "", 128);
		}
		finally
		{
			Marshal.FinalReleaseComObject(locator);
		}
		try
		{
			Each(Call(service, "ExecQuery", "SELECT * FROM MSFT_PhysicalDisk"), delegate(object d)
			{
				int.TryParse(Get(d, "DeviceId") as string, NumberStyles.None, CultureInfo.InvariantCulture, out int number);
				DiskFact f = new DiskFact(number, (Get(d, "FriendlyName") as string ?? "").Trim(), Number_(d, "Size") ?? 0L, (int)(Number_(d, "HealthStatus") ?? 5), (int)(Number_(d, "MediaType") ?? 0), (int)(Number_(d, "BusType") ?? 0)) { Firmware = (Get(d, "FirmwareVersion") as string ?? "").Trim() };
				// (0: it does not turn. All ones: not known.)
				f.Turns = Number_(d, "SpindleSpeed") is long r and > 0 and < 100000 ? (int)r : null;
				try
				{
					Each(Call(d, "Associators_", "MSFT_PhysicalDiskToStorageReliabilityCounter", "MSFT_StorageReliabilityCounter"), delegate(object c)
					{
						f.Counted = true;
						int? Above(string name) => Number_(c, name) is long v and > 0 ? (int)v : null;   // (a zero stands for a value the disk does not give)
						(f.Warm, f.Warmest, f.Hours, f.Starts) = (Above("Temperature"), Above("TemperatureMax"), Above("PowerOnHours"), Above("StartStopCycleCount"));
						(f.Wear, f.ReadErrors, f.WriteErrors) = (f.Medium == 4 ? (int?)Number_(c, "Wear") : null, Number_(c, "ReadErrorsUncorrected"), Number_(c, "WriteErrorsUncorrected"));
					});
				}
				catch (Exception ex) when (ex is TargetInvocationException or COMException)
				{
					// (not for this account)
				}
				all.Add(f);
			});
			Dictionary<int, SortedSet<char>> letters = new Dictionary<int, SortedSet<char>>();
			Each(Call(service, "ExecQuery", "SELECT DiskNumber, DriveLetter FROM MSFT_Partition"), delegate(object p)
			{
				if (Number_(p, "DriveLetter") is long c and >= 'A' and <= 'Z' && Number_(p, "DiskNumber") is long n)
				{
					(letters.TryGetValue((int)n, out SortedSet<char>? s) ? s : letters[(int)n] = new SortedSet<char>()).Add((char)c);
				}
			});
			foreach (DiskFact f in all)
			{
				f.Letters = letters.TryGetValue(f.Number, out SortedSet<char>? s) ? string.Join(" ", s.Select(c => c + ":")) : "";
			}
		}
		finally
		{
			Marshal.FinalReleaseComObject(service);
		}
		return all.OrderBy(f => f.Number).ToList();
	}

	internal static List<DiskFact> MadeUp(string state)
	{
		List<DiskFact> l = new List<DiskFact>
		{
			new DiskFact(0, "Contoso NVMe Pro 1TB", 1000204886016L, 0, 4, 17) { Counted = state != "limited", Warm = 43, Warmest = 82, Wear = 3, Hours = 6120, Letters = "C:", Firmware = "5B2QGXA7" },
			new DiskFact(1, "Contoso SSD 240GB", 240057409536L, state == "error" ? 1 : 0, 4, 11) { Counted = state != "limited", Warm = 34, Wear = state == "error" ? 97 : 21, Hours = 14472, Letters = "D: E:", Firmware = "M6CR013", ReadErrors = state == "error" ? 12 : 0 },
			new DiskFact(2, "Contoso HDD 4TB", 4000787030016L, 0, 3, 11) { Counted = state != "limited", Warm = 29, Hours = 15111, Starts = 5837, Turns = 7200, Letters = "F:", Firmware = "CC43", ReadErrors = 0 }
		};
		if (state == "limited")
		{
			foreach (DiskFact f in l)
			{
				(f.Warm, f.Warmest, f.Wear, f.Hours, f.Starts, f.ReadErrors) = (null, null, null, null, null, null);
			}
		}
		return state == "none" ? new List<DiskFact>() : l;
	}
}

internal sealed class DisksView : TechView
{
	// (the same for every card; the storage service of Windows needs seconds to wake up, and the values hardly change)
	private static List<DiskFact>? _disks;

	private static long _asked;

	private static string _trouble = "";

	private const int Every = 1800000;

	// Since when Windows is asked; 0: it is not. A dying disk or a broken WMI can hold the answer back for good, and nothing can call such a
	// question back: so there is one for all cards, and no second one until it has returned.
	private static long _began;

	private static event Action? News;

	// For the tests: in place of Windows, and how long an answer is waited for.
	internal static Func<List<DiskFact>>? Fake;

	internal static int Patience = 60000;

	internal static void Forget() => (_disks, _asked, _trouble) = (null, 0, "");

	protected override void Show()
	{
		List<DiskFact>? l = Made ? DiskFact.MadeUp(Pretend) : _disks;
		if (l == null)
		{
			if (_trouble.Length > 0)
			{
				Fill(_trouble, () => Empty(0xE7BA, _trouble));
			}
			else
			{
				Beside("Reading\u2026");
			}
			return;
		}
		int bad = l.Count(d => d.Good == false);
		Beside(Size == "S" || l.Count == 0 ? "" : !Made && _trouble.Length > 0 ? "Not up to date" : bad == 0 ? l.All(d => d.Good == true) ? "All healthy" : "" : bad == 1 ? "1 needs care" : bad + " need care");
		Fill(_trouble + "|" + string.Join("|", l.Select(d => d.Number + d.Name + d.Health + d.WarmWord + d.Wear + d.Letters + d.Hours)), () => l.Count == 0 ? Empty(0xEDA2, "Windows reports no disks") : Size == "S" ? Small(l) : Lines(l));
	}

	protected override void Ask()
	{
		long now = Environment.TickCount64;
		if (_began != 0)
		{
			if (now - _began > Patience && _trouble.Length == 0)
			{
				_trouble = NoAnswer;
				News?.Invoke();
			}
			return;
		}
		if (_disks != null && now - _asked < Every - 1000 || _asked != 0 && now - _asked < 20000)
		{
			return;
		}
		(_asked, _began) = (now, now);
		System.Windows.Threading.Dispatcher ui = Host.Dispatcher;
		new Thread((ThreadStart)delegate
		{
			List<DiskFact>? l = null;
			try
			{
				l = Fake != null ? Fake() : DiskFact.Read();
			}
			catch (Exception ex)
			{
				Logger.Log("Widgets: disks: " + (ex.InnerException ?? ex).Message);
			}
			ui.BeginInvoke((Action)delegate
			{
				(_began, _trouble, _disks) = (0, l == null ? NoAnswer : "", l ?? _disks);
				News?.Invoke();
			});
		}) { IsBackground = true, Name = "Win81Disks" }.Start();
	}

	private const string NoAnswer = "Windows' storage service does not answer";

	internal override FrameworkElement Build()
	{
		if (!Made)
		{
			News -= Told;
			News += Told;
		}
		return base.Build();
	}

	internal override void Dispose()
	{
		News -= Told;
		base.Dispose();
	}

	private void Told()
	{
		Show();
		Owner?.Soon();   // (the moment of the next turn is another one now)
	}

	// (while Windows is asked: the moment at which that has taken too long, and nothing before it. The answer itself comes by News.)
	protected override long Again(long now) => _began != 0 ? _trouble.Length > 0 ? now + Every : Math.Max(now + 50, _began + Patience + 50) : now + (_disks != null ? Every : _trouble.Length > 0 ? 30000 : 3000);

	// For the tests: time that goes by.
	internal static void Pass(int ms) => _asked -= ms;

	private FrameworkElement Small(List<DiskFact> l)
	{
		DiskFact? bad = l.FirstOrDefault(d => d.Good == false), hot = l.Where(d => d.Warm != null).MaxBy(d => d.Warm);
		int well = l.Count(d => d.Good == true);
		StackPanel s = new StackPanel { VerticalAlignment = Tone.Tiles ? VerticalAlignment.Top : VerticalAlignment.Center };
		s.Children.Add(Figure(hot != null ? hot.Warm + "\u00B0" : l.Count.ToString(CultureInfo.InvariantCulture), 40.0));
		s.Children.Add(Text(hot != null ? "warmest disk" + (hot.Letters.Length > 0 ? ", " + hot.Letters.Split(' ')[0] : "") : l.Count == 1 ? "disk" : "disks", Tone.Small + 1.0));
		s.Children.Add(Put(bad != null ? Said(false, (bad.Letters.Length > 0 ? bad.Letters.Split(' ')[0] + " " : "") + bad.HealthWord.ToLowerInvariant()) : !Made && _trouble.Length > 0 ? Said(null, "Not up to date") : Said(well == l.Count ? true : null, well == l.Count ? "All healthy" : well + " of " + l.Count + " healthy"), 0.0, 6.0));
		FrameworkElement p = Press(Put(s, 6.0, 0.0, 6.0), "Copy the facts of the disks", delegate { CopyAll(); }, tip: false);
		p.ToolTip = string.Join("\n", l.Select(d => d.Name + "  " + d.HealthWord + (d.Warm != null ? ", " + d.WarmWord : ""))) + "\nClick to copy all as text.";
		return Put(p, -6.0, 0.0, -6.0);
	}

	private FrameworkElement Lines(List<DiskFact> l)
	{
		bool large = Size == "L";
		int room = large ? Math.Clamp(l.Count, 3, 6) : Math.Clamp(l.Count, 2, 4);
		bool two = large || room <= 3;
		return Rows(l.OrderBy(d => l.Count > room && d.Good != false ? 1 : 0).Take(room).Select(d =>
		{
			DockPanel p = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
			p.Children.Add(To(Put(Mark(d.Good), 0.0, 0.0, 9.0, down: VerticalAlignment.Center), Dock.Left));
			string warm = d.Warm != null ? d.WarmWord : "";
			StackPanel end = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
			if (warm.Length > 0)
			{
				end.Children.Add(Even(Text(warm, Tone.Normal, at: HorizontalAlignment.Right)));
			}
			if (two && (d.Good != true || large))
			{
				end.Children.Add(Text(d.HealthWord, Tone.Small, d.Good == false ? Tone.Hot : Tone.Ink2, at: HorizontalAlignment.Right));
			}
			p.Children.Add(To(Put(end, 10.0, down: VerticalAlignment.Center), Dock.Right));
			StackPanel words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Text(d.Name, Tone.Normal, weight: Strong) } };
			if (two)
			{
				// (what the disk is, and what it has behind it: on a line of its own where there is room)
				string worn = d.Wear is int w ? w + " % worn" : "", on = d.Hours is int h ? "on for " + h.ToString("N0", CultureInfo.InvariantCulture) + " hours" : "";
				bool three = large && room <= 4;
				words.Children.Add(Put(Text(string.Join(Mid, new[] { d.Letters, d.Kind, d.SizeWord, three ? "" : worn }.Where(x => x.Length > 0)), Tone.Small, Tone.Ink2), 0.0, 1.0));
				if (three && (worn.Length > 0 || on.Length > 0))
				{
					words.Children.Add(Put(Text(string.Join(Mid, new[] { worn, on }.Where(x => x.Length > 0)), Tone.Small, Tone.Ink2), 0.0, 1.0));
				}
			}
			p.Children.Add(words);
			FrameworkElement b = Press(Put(p, 6.0, 0.0, 6.0), "Copy the facts of " + d.Name, delegate { Copy(d.Long); }, tip: false);
			b.ToolTip = d.Long + "\nClick to copy.";
			return (UIElement)Put(b, -6.0, 0.0, -6.0);
		}), room);
	}

	private void CopyAll()
	{
		if (!Made && _disks != null)
		{
			Copy(string.Join("\n\n", _disks.Select(d => d.Long)).Replace("\n", Environment.NewLine));
		}
	}

	internal override void Menu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Leaf("Read again", 0xE72C, delegate
		{
			if (!Made)
			{
				if (_began != 0)   // (one that hangs is not followed by a second)
				{
					Say("Still asking\u2026");
					return;
				}
				Forget();
				Show();
				Ask();
				Owner?.Soon();
			}
		}));
		m.Items.Add(TaskbarContextMenu.Leaf("Copy all as text", 0xE8C8, CopyAll));
		m.Items.Add(TaskbarContextMenu.Leaf("Disk Management", 0xEDA2, delegate { Open("diskmgmt.msc"); }));
	}
}

// ===== power plan and timer

internal sealed record PowerFacts(string Plan)
{
	internal int? Mode, Boost, Idle, Link, Parked;

	internal (int Least, int Most)? State, StateFast;   // StateFast: of the fast cores, where there are two kinds

	internal bool OnBattery;

	internal long Counter;                // ticks a second of QueryPerformanceCounter

	internal (uint Coarse, uint Fine, uint Now)? Timer;   // in units of 100 ns

	internal bool? SteadyTick;            // the boot option disabledynamictick

	// EFFECTIVE_POWER_MODE (powersetting.h)
	internal string ModeWord => Mode switch { 0 => "Battery saver", 1 => "Better battery", 2 => "Balanced", 3 => "High performance", 4 => "Max performance", 5 => "Game mode", 6 => "Mixed reality", _ => "Not known" };

	// "Processor performance boost mode" (PERFBOOSTMODE)
	internal string BoostWord => Boost switch { 0 => "Off", 1 => "On", 2 => "Aggressive", 3 => "Efficient", 4 => "Efficient aggressive", 5 => "Aggressive, guaranteed", 6 => "Efficient aggr., guar.", _ => "Not known" };

	internal string LinkWord => Link switch { 0 => "Off", 1 => "Moderate", 2 => "Maximum", _ => "Not known" };

	internal static string Ms(uint hundreds) => TechView.N(hundreds / 10000.0, "0.####") + " ms";

	internal string TimerWord => Timer is { } t ? Ms(t.Now) : "Not known";

	internal string CounterWord => Counter <= 0 ? "Not known" : TechView.N(Counter / 1e6, "0.######") + " MHz";

	internal static string Range((int Least, int Most)? s) => s is { } r ? r.Least == r.Most ? r.Most + " %" : r.Least + "\u2013" + r.Most + " %" : "Not known";

	internal string StateWord => Range(StateFast ?? State);

	internal string ParkedWord => Parked switch { null => "Not known", >= 100 => "None parked", int p => "At least " + p + " % awake" };

	internal string Text()
	{
		StringBuilder b = new StringBuilder();
		void Add(string n, string v) => b.Append(n).Append(": ").AppendLine(v);
		Add("Power plan", Plan.Length > 0 ? Plan : "not known");
		Add("Effective power mode", ModeWord);
		Add("Values for", OnBattery ? "battery" : "mains");
		if (StateFast != null)
		{
			Add("Processor state, fast cores", Range(StateFast));
			Add("Processor state, efficient cores", Range(State));
		}
		else
		{
			Add("Processor state", Range(State));
		}
		Add("Boost mode", BoostWord);
		Add("Core parking", ParkedWord);
		Add("Processor idle states", Idle switch { 0 => "on", 1 => "off", _ => "not known" });
		Add("PCI Express link saving", LinkWord);
		Add("Timer resolution", TimerWord + (Timer is { } t ? " (finest " + Ms(t.Fine) + ", coarsest " + Ms(t.Coarse) + ")" : ""));
		Add("Performance counter", CounterWord);
		Add("Dynamic tick", SteadyTick switch { true => "off (boot option)", false => "on", _ => "not known" });
		return b.ToString().TrimEnd();
	}

	// ----- reading

	private static readonly Guid Processor = new Guid("54533251-82be-4824-96c1-47b60b740d00"), Most_ = new Guid("bc5038f7-23e0-4960-96da-33abaf5935ec"), Least_ = new Guid("893dee8e-2bef-41e0-89c6-b55d0929964c"), MostFast = new Guid("bc5038f7-23e0-4960-96da-33abaf5935ed"), LeastFast = new Guid("893dee8e-2bef-41e0-89c6-b55d0929964d"),
		BoostMode = new Guid("be337238-0d82-4146-a960-4f3749d470c7"), Awake = new Guid("0cc5b647-c1df-4637-891a-dec35c318583"), AwakeFast = new Guid("0cc5b647-c1df-4637-891a-dec35c318584"), IdleOff = new Guid("5d76a2ca-e8c0-402f-a133-2158492d58ad"), Pci = new Guid("501a4d13-42af-4429-9fd1-a8218c268e20"), LinkSaving = new Guid("ee12f906-d277-404b-b6da-e5fa1a576df5");

	// The plan and its values: PowerGetActiveScheme, PowerReadFriendlyName, PowerReadACValueIndex or ...DCValueIndex (the identifiers
	// are in winnt.h). The mode: PowerRegisterForEffectivePowerModeNotifications, which tells the present one at once. The timer:
	// NtQueryTimerResolution, which only reads; it is not documented by Microsoft, Sysinternals' ClockRes uses the same. The tick:
	// the options Windows was started with (SystemStartOptions).
	internal static unsafe PowerFacts Read()
	{
		string plan = "";
		Guid scheme = default;
		bool known = false;
		if (PowerGetActiveScheme(0, out nint g) == 0 && g != 0)
		{
			scheme = Marshal.PtrToStructure<Guid>(g);
			LocalFree(g);
			known = true;
			char* name = stackalloc char[512];
			uint size = 1024u;
			Guid of = scheme;
			plan = PowerReadFriendlyName(0, &of, null, null, (byte*)name, ref size) == 0 ? new string(name).Trim() : "";
		}
		bool battery = GetSystemPowerStatus(out SYSTEM_POWER_STATUS s) && s.Line == 0;
		int? Value(Guid group, Guid which)
		{
			uint v = 0u;
			Guid of = scheme;
			return known && (battery ? PowerReadDCValueIndex(0, &of, &group, &which, out v) : PowerReadACValueIndex(0, &of, &group, &which, out v)) == 0 ? (int)v : null;
		}
		(int, int)? Both(Guid least, Guid most) => Value(Processor, least) is int a && Value(Processor, most) is int b ? (a, b) : null;
		bool two = TwoKinds();
		QueryPerformanceFrequency(out long counter);
		PowerFacts f = new PowerFacts(plan)
		{
			OnBattery = battery, State = Both(Least_, Most_), StateFast = two ? Both(LeastFast, MostFast) : null, Boost = Value(Processor, BoostMode), Parked = (two ? Value(Processor, AwakeFast) : null) ?? Value(Processor, Awake), Idle = Value(Processor, IdleOff), Link = Value(Pci, LinkSaving),
			Counter = counter, Timer = NtQueryTimerResolution(out uint coarse, out uint fine, out uint now) == 0 ? (coarse, fine, now) : null, Mode = ModeNow()
		};
		try
		{
			using RegistryKey? k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control");
			f.SteadyTick = k?.GetValue("SystemStartOptions") is string o ? o.Contains("DISABLEDYNAMICTICK", StringComparison.OrdinalIgnoreCase) : null;
		}
		catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
		{
		}
		return f;
	}

	private static int? ModeNow()
	{
		int mode = -1;
		using ManualResetEventSlim said = new ManualResetEventSlim();
		ModeCall call = delegate(int m, nint _)
		{
			Volatile.Write(ref mode, m);
			said.Set();
		};
		try
		{
			if (PowerRegisterForEffectivePowerModeNotifications(2u, call, 0, out nint h) != 0)
			{
				return null;
			}
			said.Wait(500);
			PowerUnregisterFromEffectivePowerModeNotifications(h);   // (waits for a call that is under way)
			return Volatile.Read(ref mode) is int m and >= 0 ? m : null;
		}
		catch (EntryPointNotFoundException)
		{
			return null;
		}
		finally
		{
			GC.KeepAlive(call);
		}
	}

	// Cores of more than one efficiency class: the plan has values of its own for the fast ones.
	private static unsafe bool TwoKinds()
	{
		uint size = 0u;
		GetLogicalProcessorInformationEx(0, null, ref size);
		if (size == 0u)
		{
			return false;
		}
		byte[] b = new byte[size];
		fixed (byte* p = b)
		{
			if (!GetLogicalProcessorInformationEx(0, p, ref size))
			{
				return false;
			}
			for (uint at = 0u; at + 10u <= size;)
			{
				if (p[at + 9u] != 0)   // PROCESSOR_RELATIONSHIP.EfficiencyClass
				{
					return true;
				}
				uint next = *(uint*)(p + at + 4u);
				if (next == 0u)
				{
					break;
				}
				at += next;
			}
		}
		return false;
	}

	private delegate void ModeCall(int mode, nint context);

	[StructLayout(LayoutKind.Sequential)]
	private struct SYSTEM_POWER_STATUS
	{
		internal byte Line, Flag, Percent, Saver;

		internal int Left, Full;
	}

	[DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(nint root, out nint scheme);

	[DllImport("powrprof.dll")] private static extern unsafe uint PowerReadFriendlyName(nint root, Guid* scheme, Guid* group, Guid* setting, byte* name, ref uint size);

	[DllImport("powrprof.dll")] private static extern unsafe uint PowerReadACValueIndex(nint root, Guid* scheme, Guid* group, Guid* setting, out uint value);

	[DllImport("powrprof.dll")] private static extern unsafe uint PowerReadDCValueIndex(nint root, Guid* scheme, Guid* group, Guid* setting, out uint value);

	[DllImport("powrprof.dll")] private static extern int PowerRegisterForEffectivePowerModeNotifications(uint version, ModeCall call, nint context, out nint handle);

	[DllImport("powrprof.dll")] private static extern int PowerUnregisterFromEffectivePowerModeNotifications(nint handle);

	[DllImport("ntdll.dll")] private static extern int NtQueryTimerResolution(out uint coarsest, out uint finest, out uint now);

	[DllImport("kernel32.dll")] private static extern nint LocalFree(nint p);

	[DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool QueryPerformanceFrequency(out long f);

	[DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);

	[DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern unsafe bool GetLogicalProcessorInformationEx(int relation, byte* buffer, ref uint size);

	internal static PowerFacts MadeUp(string state) => state == "none"
		? new PowerFacts("")
		: new PowerFacts(state == "battery" ? "Balanced" : "High performance")
		{
			Mode = state == "battery" ? 1 : 3, OnBattery = state == "battery", State = state == "battery" ? (5, 80) : (100, 100), StateFast = state == "battery" ? (5, 100) : null, Boost = state == "battery" ? 3 : 2, Parked = state == "battery" ? 10 : 100, Idle = 0, Link = state == "battery" ? 2 : 0,
			Counter = 10000000L, Timer = (156250u, 5000u, state == "battery" ? 156250u : 10000u), SteadyTick = state == "battery" ? false : true
		};
}

internal sealed class PowerView : TechView
{
	private static PowerFacts? _facts;

	private static long _asked;

	protected override void Show()
	{
		PowerFacts? f = Made ? PowerFacts.MadeUp(Pretend) : _facts;
		if (f == null)
		{
			return;
		}
		Beside(Size != "S" && f.OnBattery ? "On battery" : "");
		Fill(f.ToString() + f.Text(), () => Size == "S" ? Small(f) : Lines(f));
	}

	protected override void Ask()
	{
		if (_facts != null && Environment.TickCount64 - _asked < 4000)
		{
			return;
		}
		_asked = Environment.TickCount64;
		Read(PowerFacts.Read, delegate(PowerFacts f)
		{
			_facts = f;
			Show();
		});
	}

	// (the timer changes with what runs)
	protected override long Again(long now) => now + (_facts == null ? 1000 : 5000);

	private string TimerLong(PowerFacts f) => "How often Windows' clock interrupts just now." + (f.Timer is { } t ? "\nFinest " + PowerFacts.Ms(t.Fine) + ", coarsest " + PowerFacts.Ms(t.Coarse) + "." : "") + "\nSince Windows 10 2004 a program that asks for a finer one gets it for itself only.";

	private FrameworkElement Small(PowerFacts f)
	{
		StackPanel top = new StackPanel { Children = { Text(f.Plan.Length > 0 ? f.Plan : "Plan not known", Tone.Normal, weight: Strong), Put(Text(f.OnBattery ? "On battery" : "Mode: " + f.ModeWord, Tone.Small, Tone.Ink2), 0.0, 1.0) } };
		StackPanel foot = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Children = { Even(Text("Timer " + (f.Timer == null ? "not known" : f.TimerWord), Tone.Small + 1.0)), Put(Even(Text("Processor " + f.StateWord, Tone.Small + 1.0)), 0.0, 4.0) } };
		FrameworkElement p = Press(Put(new Grid { Children = { top, foot } }, 6.0, 3.0, 6.0, 3.0), "Copy the facts of power and timer", delegate { Copy(f.Text()); }, tip: false);
		p.ToolTip = f.Text() + "\n\nClick to copy.";
		return Put(p, -6.0, -3.0, -6.0, -3.0);
	}

	private FrameworkElement Lines(PowerFacts f)
	{
		bool large = Size == "L";
		string where = f.OnBattery ? "on battery" : "on mains";
		List<UIElement> l = new List<UIElement>
		{
			Line("Plan", f.Plan.Length > 0 ? f.Plan : "Not known", first: true),
			Line("Mode now", f.ModeWord, tip: "The effective power mode: what Windows makes of the plan, the power mode of Settings, battery saver and game mode together."),
			Line("Timer", f.TimerWord, tip: TimerLong(f)),
			Line("Processor", f.StateWord, tip: f.StateFast != null ? "Least and most processor state " + where + ".\nFast cores: " + PowerFacts.Range(f.StateFast) + "\nEfficient cores: " + PowerFacts.Range(f.State) : "Least and most processor state of the plan, " + where + ".")
		};
		if (!large)
		{
			return Rows(l, 4);
		}
		l.Add(Line("Boost", f.BoostWord, tip: "Processor performance boost mode of the plan, " + where + "."));
		l.Add(Line("Core parking", f.ParkedWord, tip: "How many cores the plan always keeps awake" + (f.Parked is int p ? ": at least " + p + " %." : ".")));
		l.Add(Line("Idle states", f.Idle switch { 0 => "On", 1 => "Off", _ => "Not known" }, tip: "Whether the plan lets the processor rest between two tasks. Off costs power and heat."));
		l.Add(Line("PCI Express saving", f.LinkWord, tip: "Link state power management of the plan, " + where + "."));
		l.Add(Line("Dynamic tick", f.SteadyTick switch { true => "Off", false => "On", _ => "Not known" }, tip: "Off when Windows was started with the boot option disabledynamictick."));
		l.Add(Line("Counter", f.CounterWord, tip: "What QueryPerformanceCounter counts a second. 10 MHz is usual since Windows 10 1809."));
		return Rows(l, 10);
	}

	internal override void Menu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Leaf("Power options", 0xE945, delegate { Open("powercfg.cpl"); }));
		m.Items.Add(TaskbarContextMenu.Leaf("Copy all as text", 0xE8C8, delegate { if (_facts != null) { Copy(_facts.Text()); } }));
	}
}
