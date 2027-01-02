#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace Win81Layer;

// How long a card stays, and until when something is put off: numbers only, nothing here looks at a clock by itself.
internal static class NoticesTime
{
	// What Windows keeps for people who need longer (5 s as it comes, up to 5 minutes).
	internal static double Base
	{
		get
		{
			int s = 5;
			return SystemParametersInfo(0x2016 /* SPI_GETMESSAGEDURATION */, 0, ref s, 0) && s is >= 1 and <= 3600 ? s : 5.0;
		}
	}

	// In seconds. Longer texts stay longer, about as long as they take to read.
	internal static double Stay(Notice n, double b)
	{
		int letters = n.Hide ? 24 : n.Title.Length + n.Lines.Sum(static l => l.Length);
		double t = Math.Min(b + Math.Max(0, letters - 40) / 15.0, Math.Max(12.0, b));
		if (n.Answers && (n.Inputs.Count > 0 || n.Buttons.Count(static x => !x.InMenu) > 1) || n.Code.Length > 0)
		{
			t += 3.0;
		}
		return n.Long || n.Kind == NoticeKind.Shell ? Math.Max(t, 25.0) : n.Kind == NoticeKind.Summary ? Math.Max(t, 12.0) : t;
	}

	// The three moments "Remind me" offers; "This evening" only as long as it is still ahead.
	internal static IReadOnlyList<(string Words, DateTimeOffset At)> Later(DateTimeOffset now)
	{
		List<(string, DateTimeOffset)> all = new List<(string, DateTimeOffset)> { ("In an hour", now.AddHours(1.0)) };
		if (now.TimeOfDay < new TimeSpan(17, 30, 0))
		{
			all.Add(("This evening, " + Clock(At(now, 0, 19)), At(now, 0, 19)));
		}
		all.Add(("Tomorrow, " + Clock(At(now, 1, 9)), At(now, 1, 9)));
		return all;
	}

	// That hour of the clock on the wall, also over the night in which the clocks change.
	internal static DateTimeOffset At(DateTimeOffset now, int days, int hour) => new DateTimeOffset(DateTime.SpecifyKind(now.LocalDateTime.Date.AddDays(days).AddHours(hour), DateTimeKind.Local));

	internal static string Clock(DateTimeOffset at) => at.LocalDateTime.ToString("t", CultureInfo.CurrentCulture);

	// Beside a card of the list: the time today, before that the day.
	internal static string When(DateTimeOffset at, DateTimeOffset now)
	{
		int days = (now.LocalDateTime.Date - at.LocalDateTime.Date).Days;
		return days <= 0 ? (now - at).TotalSeconds < 60.0 ? "now" : Clock(at) : days == 1 ? "Yesterday " + Clock(at) : at.LocalDateTime.ToString("ddd ", CultureInfo.GetCultureInfo("en-GB")) + Clock(at);
	}

	// When somebody last touched mouse or keyboard, on the clock of Environment.TickCount64.
	internal static long LastTouch
	{
		get
		{
			if (QaTouch is long set)
			{
				return set;
			}
			LASTINPUTINFO i = new LASTINPUTINFO { Size = 8 };
			long now = Environment.TickCount64;
			return GetLastInputInfo(ref i) ? now - unchecked((uint)now - i.Time) : now;
		}
	}

	internal static long? QaTouch;

	[StructLayout(LayoutKind.Sequential)]
	private struct LASTINPUTINFO
	{
		public int Size;
		public uint Time;
	}

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

	[DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SystemParametersInfo(uint what, uint a, ref int value, uint how);
}

// The words of a notice as they may be drawn and said.
internal static class NoticesWords
{
	internal const string Hidden = "New notification";

	// A text can turn the direction of everything after it, pile hundreds of marks on one letter or hold signs without a width. What is
	// needed to write (the joiner inside an emoji, two marks on a letter) stays.
	internal static string Clean(string s)
	{
		bool plain = true;
		foreach (char c in s)
		{
			if (c > '\u02FF' && (c is '\u200B' or '\u200E' or '\u200F' or '\u2060' or '\uFEFF' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark) || c < ' ')
			{
				plain = false;
				break;
			}
		}
		if (plain)
		{
			return s.Trim();
		}
		StringBuilder b = new StringBuilder(s.Length);
		int marks = 0;
		foreach (char c in s)
		{
			if (c is '\u200B' or '\u200E' or '\u200F' or '\u2060' or '\uFEFF' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069'))
			{
				continue;
			}
			if (CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark)
			{
				if (++marks > 2)
				{
					continue;
				}
			}
			else
			{
				marks = 0;
			}
			b.Append(c < ' ' ? ' ' : c);
		}
		return b.ToString().Trim();
	}

	internal static string Title(Notice n) => n.Summary?.Title is { } own && n.Title.Length == 0 ? own : Clean(n.Title) is { Length: > 0 } t ? t : n.Name;

	internal static string[] Lines(Notice n)
	{
		string[] l = n.Lines.Select(Clean).Where(static x => x.Length > 0).ToArray();
		return l.Length == 0 && n.Summary != null ? new[] { n.Summary.Text } : l;
	}

	// What a click on the card does, for its menu and for the screen reader.
	internal static string Open(Notice n) => n.Kind == NoticeKind.Summary ? "Show" : n.Way == NoticeWay.Place ? "Open" : "Open " + Clean(n.Name);

	internal static string Answer(Notice n) => n.Inputs.Count > 0 || n.Buttons.Any(static b => !b.InMenu) ? "Open to answer" : "";

	// One sentence when it comes. The code itself is only read when the user goes to it.
	internal static string Say(Notice n)
	{
		string name = Clean(n.Name);
		if (n.Hide)
		{
			return End(name) + " " + Hidden + ".";
		}
		string title = Title(n), text = string.Join(" ", Lines(n));
		if (n.Code.Length > 0)
		{
			(title, text) = (title.Replace(n.Code, "...", StringComparison.Ordinal), text.Replace(n.Code, "...", StringComparison.Ordinal));
		}
		int buttons = n.Answers ? n.Buttons.Count(static b => !b.InMenu) : 0;
		return string.Join(" ", new[] { n.Kind is NoticeKind.Summary or NoticeKind.Shell || title == name ? "" : End(name), End(title), End(text), buttons == 0 ? "" : buttons == 1 ? "1 button." : buttons + " buttons.", n.Code.Length > 0 ? "One-time code." : "" }.Where(static x => x.Length > 0));
	}

	private static string End(string s) => s.Length == 0 || s[^1] is '.' or '!' or '?' or ':' or '\u2026' ? s : s + ".";

	internal static string Count(int n) => n > 99 ? "99+" : n.ToString(CultureInfo.InvariantCulture);
}

// One sound for a card, as the style has it. At most one in three seconds; one that rings goes on until it is stopped.
internal static class NoticesSounds
{
	private static long _last = long.MinValue / 2;

	private static readonly Dictionary<string, long> Chats = new Dictionary<string, long>();

	private static bool _rings;

	// Diagnostics: what would be heard.
	internal static readonly List<string> Qa = new List<string>();

	internal static void For(Notice n)
	{
		if (n.Silent)
		{
			return;
		}
		long now = Environment.TickCount64;
		if (!n.Rings)
		{
			if (_rings || now - _last < 3000)
			{
				return;
			}
			if (n.Chat.Length > 0)
			{
				string chat = n.Program + "|" + n.Chat;
				if (Chats.TryGetValue(chat, out long before) && now - before < 30000)
				{
					return;
				}
				foreach (string old in Chats.Where(c => now - c.Value >= 30000).Select(static c => c.Key).ToArray())
				{
					Chats.Remove(old);
				}
				Chats[chat] = now;
			}
		}
		_last = now;
		_rings |= n.Rings;
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			Qa.Add((n.Rings ? "ring " : "once ") + Event(n));
			return;
		}
		bool again = n.Rings;
		string file = n.SoundFile, evt = Event(n);
		Task.Run(delegate
		{
			try
			{
				string? wav = file.Length > 0 && Path.IsPathFullyQualified(file) && !file.StartsWith(@"\\", StringComparison.Ordinal) && file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) && File.Exists(file) ? file : Of(evt);
				if (wav != null && File.Exists(wav) && (!again || _rings))
				{
					PlaySoundW(wav, 0, 0x00020000 | 0x0001 | 0x0002 | (again ? 0x0008 : 0));   // (a file, in the background, silence when it is missing, again and again)
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Notices: sound: " + ex.GetType().Name);
			}
		});
	}

	// The card that rang is gone.
	internal static void Quiet()
	{
		if (!_rings)
		{
			return;
		}
		_rings = false;
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			Qa.Add("quiet");
			return;
		}
		Task.Run(static () => PlaySoundW(null, 0, 0));
	}

	internal static void QaForget()
	{
		(_last, _rings) = (long.MinValue / 2, false);
		Chats.Clear();
		Qa.Clear();
	}

	private static string Event(Notice n) => n.Sound switch
	{
		"IM" or "Mail" or "SMS" or "Reminder" => ".Default|Notification." + n.Sound,
		{ Length: > 8 } s when s.StartsWith("Looping.", StringComparison.Ordinal) => ".Default|Notification." + s,
		_ => ".Default|Notification.Default"
	};

	private static string? Of(string evt)
	{
		AppSettings s = SettingsStore.FastSnapshot;
		string choice = SoundSets.Choice(s);
		if (choice.Length == 0 && ShellStyle.Mac && SoundSets.ForMac() is { Length: > 0 } mac)
		{
			choice = SoundSets.Own + mac;
		}
		return SoundScheme.FileFor(choice, evt) ?? (evt.Contains("Looping", StringComparison.Ordinal) ? SoundScheme.FileFor(choice, ".Default|Notification.Default") : null);
	}

	[DllImport("winmm.dll", CharSet = CharSet.Unicode)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool PlaySoundW(string? file, nint module, int how);
}
