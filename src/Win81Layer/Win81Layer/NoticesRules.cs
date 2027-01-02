#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Win81Layer;

// What the user has set, read once from the settings and again only when one of them is another.
internal sealed class NoticesChoices
{
	internal readonly bool On, Sound, AutoQuiet, Together, Codes, Missed;

	internal readonly string Hide;

	internal readonly Dictionary<string, NoticeRule> Rules;

	internal readonly Dictionary<string, NoticeTrait> Traits;

	internal readonly HashSet<string> Through;

	internal readonly (TimeSpan From, TimeSpan To)? Hours;

	// Do not disturb: null is off, MaxValue is until it is switched off.
	internal readonly DateTimeOffset? Quiet;

	internal readonly string Salt;

	internal readonly Dictionary<string, DateTimeOffset?> Muted;

	private readonly string _of;

	private NoticesChoices(AppSettings s, string of)
	{
		_of = of;
		(On, Sound, AutoQuiet, Together, Codes, Missed, Hide) = (s.OwnNotices, s.NoticesSound, s.NoticesAutoQuiet, s.NoticesTogether, s.NoticesCodes, s.NoticesMissed, s.NoticesHide);
		Rules = NoticesRules.Rules(s.NoticesPrograms);
		Traits = NoticesKnown.Traits(s.NoticesTraits);
		Through = new HashSet<string>(s.NoticesThrough.Split('|', StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
		Hours = NoticesRules.Hours(s.NoticesHours);
		Quiet = s.NoticesQuietUntil.Length == 0 ? null : s.NoticesQuietUntil == "on" ? DateTimeOffset.MaxValue : DateTimeOffset.TryParse(s.NoticesQuietUntil, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset until) ? until : null;
		(Salt, Muted) = NoticesRules.Muted(s.NoticesMuted);
	}

	internal static NoticesChoices Of(AppSettings s, NoticesChoices? had)
	{
		string of = string.Join("\u001F", s.OwnNotices, s.NoticesSound, s.NoticesAutoQuiet, s.NoticesTogether, s.NoticesCodes, s.NoticesMissed, s.NoticesHide, s.NoticesPrograms, s.NoticesTraits, s.NoticesThrough, s.NoticesHours, s.NoticesQuietUntil, s.NoticesMuted);
		return had?._of == of ? had : new NoticesChoices(s, of);
	}

	internal NoticeRule Rule(string program) => Rules.GetValueOrDefault(program) ?? NoticesRules.Plain;
}

// Whose a notification is that has just come: Windows has shown it, or has not, or has to be looked at.
internal enum NoticeWhose { Ours, Windows, Look }

// Everything that is decided about a notification, from what is given and nothing else: no clock, no window, no file.
internal static class NoticesRules
{
	internal static readonly NoticeRule Plain = new NoticeRule();

	// --- who shows a program ---

	// What the user says about a program in Windows or on our page comes before what we have learned about it.
	internal static NoticeWho Who(string program, in NoticeKey key, NoticesChoices c)
	{
		if (NoticesKnown.IsFixed(program))
		{
			return new NoticeWho(NoticeOwner.Windows, NoticeWhy.Fixed);
		}
		if (key.Odd)
		{
			return new NoticeWho(NoticeOwner.Windows, NoticeWhy.Unclear);
		}
		if (key.Enabled == 0u)
		{
			return new NoticeWho(NoticeOwner.Nobody, NoticeWhy.OffInWindows);
		}
		NoticeOwner? by = c.Rule(program).By;
		if (by == NoticeOwner.Windows)
		{
			return new NoticeWho(NoticeOwner.Windows, NoticeWhy.Chosen);
		}
		if (key.Banner == 0u && !key.Ours && by == null)
		{
			return new NoticeWho(NoticeOwner.Nobody, NoticeWhy.QuietInWindows);
		}
		if (by == NoticeOwner.Ours)
		{
			return new NoticeWho(NoticeOwner.Ours, NoticeWhy.Chosen);
		}
		return c.Traits.TryGetValue(program, out NoticeTrait t)
			? new NoticeWho(NoticeOwner.Windows, t switch { NoticeTrait.Rings => NoticeWhy.Rings, NoticeTrait.Live => NoticeWhy.Live, _ => NoticeWhy.NeedsAnswer })
			: new NoticeWho(NoticeOwner.Ours);
	}

	// Windows looks at the switch of a program it knows some time between 45 ms after the notification came and the moment it tells us of it
	// (60 of 60 and 0 of 22). All times are those of the notification itself, never when we got round to it.
	private const long ReadsAfter = 40 * TimeSpan.TicksPerMillisecond;

	internal static NoticeWhose Whose(long from, long to, long arrival, long told)
	{
		long last = Math.Max(told, arrival + ReadsAfter);
		return from <= arrival + ReadsAfter && to > last ? NoticeWhose.Ours : from > last || to <= arrival + ReadsAfter ? NoticeWhose.Windows : NoticeWhose.Look;
	}

	// --- shown, kept for later, or only in the list ---

	internal static NoticeRuling Verdict(NoticeNow now, NoticeWho who, NoticeRule rule, bool through, bool muted, NoticesChoices c)
	{
		if (who.By == NoticeOwner.Windows || who.Why == NoticeWhy.OffInWindows || rule.Place == NoticePlace.Off)
		{
			return new NoticeRuling(NoticeVerdict.Nothing);
		}
		bool sound = c.Sound && rule.Sound && now.Recording == false;
		bool hide = rule.Hide || c.Hide == "Always" || (c.Hide != "Never" && (now.Duplicated || now.Presenting));
		NoticeRuling Say(NoticeVerdict v, NoticeHold why) => new NoticeRuling(v, why, sound, hide);
		if (c.AutoQuiet)
		{
			if (now.Game)
			{
				return Say(NoticeVerdict.Hold, NoticeHold.Game);
			}
			if (now.Full)
			{
				return Say(NoticeVerdict.Hold, NoticeHold.Full);
			}
			if (now.Presenting)
			{
				return Say(NoticeVerdict.Hold, NoticeHold.Presenting);
			}
			if (now.Recording == true)
			{
				return Say(NoticeVerdict.Hold, NoticeHold.Recording);
			}
		}
		if (!through)
		{
			if (now.Quiet)
			{
				return Say(NoticeVerdict.ListOnly, NoticeHold.Quiet);
			}
			if (now.Hours)
			{
				return Say(NoticeVerdict.ListOnly, NoticeHold.Hours);
			}
			if (now.Mode.Length > 0)
			{
				return Say(NoticeVerdict.Hold, NoticeHold.Mode);
			}
		}
		if (now.WindowsQuiet && !(through && now.Mode.Length > 0))   // (a mode can have switched Windows' own on as well, and there the program is let through)
		{
			return Say(NoticeVerdict.Hold, NoticeHold.WindowsQuiet);
		}
		if (muted)
		{
			return Say(NoticeVerdict.ListOnly, NoticeHold.Muted);
		}
		if (rule.Place == NoticePlace.ListOnly || who.Why == NoticeWhy.QuietInWindows)
		{
			return Say(NoticeVerdict.ListOnly, NoticeHold.ByProgram);
		}
		return now.Locked ? Say(NoticeVerdict.Hold, NoticeHold.Locked) : Say(NoticeVerdict.Show, NoticeHold.None);   // (locked: Windows has shown it there)
	}

	// What was held, as one card: those let through first, then the newest. Many: only their number.
	internal static NoticeSummary Summary(NoticeHold why, IReadOnlyList<(string Program, string Name, long When, bool Through)> all)
	{
		NoticeShare[] by = all.Count > 20 && why is NoticeHold.Away or NoticeHold.Locked ? Array.Empty<NoticeShare>()
			: all.GroupBy(static a => a.Program, StringComparer.OrdinalIgnoreCase).OrderByDescending(static g => g.Any(static a => a.Through)).ThenByDescending(static g => g.Max(static a => a.When)).Select(static g => new NoticeShare(g.Key, g.First().Name, g.Count())).ToArray();
		return new NoticeSummary(why, all.Count, by);
	}

	// --- which chat ---

	// The same one only where two notices say so themselves. A title alone is no chat, unless the program writes as people do.
	internal static string Chat(NoticeHeader? header, string group, string tag, string title, bool pairCameBefore, bool people) => header is { Id.Length: > 0 } ? "h:" + header.Id
		: (group.Length > 0 || tag.Length > 0) && pairCameBefore ? "g:" + group + "\u001F" + tag : people && title.Length > 0 ? "t:" + title : "";

	// --- what stands in the settings ---

	internal static (TimeSpan From, TimeSpan To)? Hours(string said)
	{
		string[] p = said.Split('-');
		return p.Length == 2 && TimeSpan.TryParseExact(p[0].Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out TimeSpan a) && TimeSpan.TryParseExact(p[1].Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out TimeSpan b) && a != b && a.TotalDays < 1.0 && b.TotalDays < 1.0 ? (a, b) : null;
	}

	internal static bool Within((TimeSpan From, TimeSpan To)? hours, TimeSpan now) => hours is (TimeSpan a, TimeSpan b) && (a < b ? now >= a && now < b : now >= a || now < b);

	// The next time of day at which the hours begin or end.
	internal static DateTimeOffset? Border((TimeSpan From, TimeSpan To)? hours, DateTimeOffset now)
	{
		if (hours is not (TimeSpan a, TimeSpan b))
		{
			return null;
		}
		DateTimeOffset Next(TimeSpan t)
		{
			DateTime day = now.LocalDateTime.Date + t;
			return new DateTimeOffset(day > now.LocalDateTime ? day : day.AddDays(1.0));
		}
		return new[] { Next(a), Next(b) }.Min();
	}

	// "id=place;who;sound;hide", one program to a line. An id can have "=" in it, so the last one counts.
	internal static Dictionary<string, NoticeRule> Rules(string kept)
	{
		Dictionary<string, NoticeRule> all = new Dictionary<string, NoticeRule>(StringComparer.OrdinalIgnoreCase);
		foreach (string line in kept.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			int at = line.LastIndexOf('=');
			if (at <= 0)
			{
				continue;
			}
			string[] p = line[(at + 1)..].Split(';');
			string Part(int i) => i < p.Length ? p[i].Trim() : "";
			all[line[..at]] = new NoticeRule(
				Part(0) switch { "stay" => NoticePlace.BannerStays, "list" => NoticePlace.ListOnly, "off" => NoticePlace.Off, _ => NoticePlace.Banner },
				Part(1) switch { "ours" => NoticeOwner.Ours, "windows" => NoticeOwner.Windows, _ => null },
				p.Length < 3 || Part(2) == "sound",
				Part(3) == "hide");
		}
		return all;
	}

	internal static string Rules(IEnumerable<KeyValuePair<string, NoticeRule>> all) => string.Join("\n", all.Where(static r => r.Value != Plain).OrderBy(static r => r.Key, StringComparer.OrdinalIgnoreCase).Select(static r => r.Key + "="
		+ r.Value.Place switch { NoticePlace.BannerStays => "stay", NoticePlace.ListOnly => "list", NoticePlace.Off => "off", _ => "banner" } + ";"
		+ r.Value.By switch { NoticeOwner.Ours => "ours", NoticeOwner.Windows => "windows", _ => "" } + ";" + (r.Value.Sound ? "sound" : "") + ";" + (r.Value.Hide ? "hide" : "")));

	internal static (string Salt, Dictionary<string, DateTimeOffset?> All) Muted(string kept)
	{
		Dictionary<string, DateTimeOffset?> all = new Dictionary<string, DateTimeOffset?>(StringComparer.Ordinal);
		string[] p = kept.Split('|', StringSplitOptions.RemoveEmptyEntries);
		foreach (string one in p.Skip(1))
		{
			int at = one.IndexOf('=');
			if (at > 0 && (one[(at + 1)..] == "on" || DateTimeOffset.TryParse(one[(at + 1)..], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _)))
			{
				all[one[..at]] = one[(at + 1)..] == "on" ? null : DateTimeOffset.Parse(one[(at + 1)..], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
			}
		}
		return (p.Length > 0 ? p[0] : "", all);
	}

	internal static string Muted(string salt, IEnumerable<KeyValuePair<string, DateTimeOffset?>> all) => string.Join("|", all.Select(static m => m.Key + "=" + (m.Value?.ToString("o", CultureInfo.InvariantCulture) ?? "on")).Prepend(salt));

	// The name of a chat is nobody's business: on the disk it is a number nobody can turn back.
	internal static string MuteKey(string salt, string program, string chat) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(salt + "\n" + program.ToLowerInvariant() + "\n" + chat)));

	internal static UInt128 Same(string program, string title, IEnumerable<string> lines)
	{
		byte[] h = SHA256.HashData(Encoding.UTF8.GetBytes(program.ToLowerInvariant() + "\u001F" + title + "\u001F" + string.Join("\u001F", lines)));
		return new UInt128(BitConverter.ToUInt64(h, 0), BitConverter.ToUInt64(h, 8));
	}

	// --- the one-time code ---

	private static readonly string[] CodeWords =
	{
		"code", "one-time", "one time", "otp", "verification", "verify", "passcode", "security code", "sign-in code", "2fa", "pin",
		"κωδικοσ", "κωδικο", "κωδ.", "επαληθευση", "επιβεβαιωση", "μιασ χρησησ"
	};

	// Codes of another kind, and numbers that stand beside such words every day. One of them anywhere: no button. A missed code is a small thing,
	// a wrong one is not.
	private static readonly string[] OtherCodes =
	{
		"discount", "coupon", "promo", "promotion", "voucher", "gift", "offer", "sale", "off", "error", "exit code", "status code", "stop code", "error code", "zip", "postal", "postcode", "area code", "country code", "dialling", "dialing",
		"checkout", "customer code", "booking code", "reservation code", "product code", "order code", "reference code", "item code", "payment code", "transaction code", "referral code", "invite code", "invitation code", "member code", "membership code", "store code", "shop code", "model code", "serial code", "tax code", "dress code", "code of",
		"qr", "barcode", "source code", "code review", "pull request", "commit", "build", "version", "tracking", "invoice", "flight", "gate", "pin board", "pinned", "pin to",
		"εκπτωση", "εκπτωσησ", "εκπτωτικοσ", "εκπτωτικο", "κουπονι", "προσφορα", "δωρο", "δωροκαρτα", "σφαλμα", "σφαλματοσ", "ταχυδρομικοσ", "τιμολογιο", "αποστολησ", "παρακολουθησησ", "πτηση", "πυλη",
		"κωδικοσ πελατη", "κωδικο πελατη", "κωδικοσ προιοντοσ", "κωδικο προιοντοσ", "κωδικοσ κρατησησ", "κωδικο κρατησησ", "κωδικοσ πληρωμησ", "κωδικο πληρωμησ", "κωδικοσ παραγγελιασ", "κωδικο παραγγελιασ", "κωδικοσ συναλλαγησ", "κωδικο συναλλαγησ", "κωδικοσ αναφορασ", "κωδικο αναφορασ", "κωδικοσ περιοχησ", "κωδικοσ δωρου", "κωδικοσ μελουσ", "κωδικοσ καταστηματοσ"
	};

	// Words just before a number that say what it is, and it is no code.
	private static readonly HashSet<string> Before = new HashSet<string>(StringComparer.Ordinal)
	{
		"order", "ticket", "issue", "case", "reference", "ref", "account", "acct", "card", "ending", "ends", "ending in", "number", "no", "nr", "room", "street", "st", "avenue", "phone", "call", "tel", "sms to", "id", "from", "user", "customer", "v", "port", "page", "box", "bus", "line", "about", "over", "than", "nearly",
		"παραγγελια", "παραγγελιασ", "αιτημα", "λογαριασμο", "λογαριασμοσ", "λογαριασμου", "καρτα", "καρτασ", "ληγει", "αριθμοσ", "αριθμο", "αρ", "οδοσ", "οδο", "τηλ", "τηλεφωνο", "τκ", "τ.κ", "πελατησ", "πελατη", "απο", "δωματιο", "στο", "στον"
	};

	private static readonly HashSet<string> Money = new HashSet<string>(StringComparer.Ordinal) { "eur", "euro", "usd", "gbp", "chf", "ευρω", "$", "€", "£", "¥", "+", "#", "%" };

	// ... and just after it.
	private static readonly HashSet<string> After = new HashSet<string>(StringComparer.Ordinal)
	{
		"of", "out", "απο",
		"eur", "euro", "euros", "usd", "gbp", "chf", "dollars", "pounds", "ευρω", "%", "percent", "€", "$", "£", "¥", "points", "steps", "km", "m", "kg", "g", "mb", "gb", "kb", "tb", "mbps", "fps", "hz", "users", "people", "items", "files", "photos", "messages", "emails", "members", "views", "likes", "followers", "times", "words", "pages", "days", "hours", "minutes", "seconds", "weeks", "years", "accounts", "street", "st", "avenue", "av",
		"am", "pm", "january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december",
		"ποντοι", "ποντουσ", "βηματα", "χλμ", "χιλιομετρα", "αρχεια", "μηνυματα", "μερεσ", "ημερεσ", "ωρεσ", "λεπτα", "δευτερολεπτα", "ατομα", "φωτογραφιεσ", "φορεσ"
	};

	// Small letters without accents, as long as the text was.
	internal static string Fold(string text) => string.Create(text.Length, text, static (to, from) =>
	{
		for (int i = 0; i < to.Length; i++)
		{
			char c = char.ToLowerInvariant(from[i]);
			to[i] = c switch { 'ά' or 'ὰ' => 'α', 'έ' => 'ε', 'ή' => 'η', 'ί' or 'ϊ' or 'ΐ' => 'ι', 'ό' => 'ο', 'ύ' or 'ϋ' or 'ΰ' => 'υ', 'ώ' => 'ω', 'ς' => 'σ', '\u2010' or '\u2011' or '\u2012' or '\u2013' => '-', '\u00A0' or '\u202F' or '\t' or '\n' or '\r' => ' ', _ => c };
		}
	});

	private static IEnumerable<(int At, int End)> Places(string folded, string word)
	{
		for (int at = folded.IndexOf(word, StringComparison.Ordinal); at >= 0; at = folded.IndexOf(word, at + 1, StringComparison.Ordinal))
		{
			int end = at + word.Length;
			if ((at == 0 || !char.IsLetterOrDigit(folded[at - 1])) && (end == folded.Length || !char.IsLetterOrDigit(folded[end]) || word[^1] == '.'))
			{
				yield return (at, end);
			}
		}
	}

	private readonly record struct Run(int At, int End, bool Digits, bool Fits);

	// The one code in these texts as it stands there ("481 920", "G-481920"), or "". The rules are in the plan of this, with a table of 60 texts.
	internal static string Code(string title, IEnumerable<string> lines)
	{
		string all = title + "\n" + string.Join("\n", lines);
		if (all.Length > 1200)
		{
			return "";   // (a letter, and no message with a code)
		}
		string f = Fold(all);
		(int At, int End)[] words = CodeWords.SelectMany(w => Places(f, w)).ToArray();
		if (words.Length == 0 || OtherCodes.Any(w => Places(f, w).Any()))
		{
			return "";
		}
		string? found = null;
		foreach (Run r in Runs(all, f))
		{
			string text = all[r.At..r.End];
			if (!r.Fits || !words.Any(w => r.At - w.End <= 60 && w.At - r.End <= 60))
			{
				continue;
			}
			if (found != null && found != text)
			{
				return "";   // two of them: which one is meant is not for us to say
			}
			found = text;
		}
		return found ?? "";
	}

	// The pieces of the text with a number in them. Digits that follow each other with one space between them belong together.
	private static List<Run> Runs(string all, string f)
	{
		List<(int At, int End, bool Joined)> pieces = new List<(int, int, bool)>();   // joined: one space after the piece before
		for (int i = 0, last = -2; i < f.Length;)
		{
			if (f[i] == ' ')
			{
				i++;
				continue;
			}
			int end = i;
			while (end < f.Length && f[end] != ' ')
			{
				end++;
			}
			pieces.Add((i, end, i == last + 1 && all[last] != '\n'));
			last = end;
			i = end + 1;
		}
		List<Run> runs = new List<Run>();
		string Bare(int at, int end) => f[at..end].Trim('(', ')', '[', ']', '"', '\'', '«', '»', '“', '”', '‘', '’', '.', ',', ';', ':', '!', '?');
		for (int i = 0; i < pieces.Count; i++)
		{
			(int a, int b, _) = pieces[i];
			while (a < b && f[a] is '(' or '[' or '"' or '\'' or '«' or '“' or '‘')
			{
				a++;
			}
			bool ended = false;   // a full stop or a bracket behind it: what comes next is something else
			while (b > a && f[b - 1] is ')' or ']' or '"' or '\'' or '»' or '”' or '’' or '.' or ',' or ';' or ':' or '!' or '?')
			{
				b--;
				ended = true;
			}
			// ("code:481920": what stands before the colon is a word)
			if (f.LastIndexOf(':', b - 1, b - a) is int colon && colon > a && f[a..colon].All(char.IsLetter))
			{
				a = colon + 1;
			}
			if (a >= b || !f.AsSpan(a, b - a).ContainsAnyInRange('0', '9'))
			{
				continue;
			}
			int first = i;
			bool digits = f[a..b].All(char.IsAsciiDigit);
			List<int> parts = new List<int> { b - a };
			while (digits && !ended && i + 1 < pieces.Count && pieces[i + 1] is var (na, nb, joined) && joined)
			{
				int e = nb;
				while (e > na && f[e - 1] is ')' or ']' or '"' or '\'' or '»' or '.' or ',' or ';' or ':' or '!' or '?')
				{
					e--;
				}
				if (e == na || !f[na..e].All(char.IsAsciiDigit))
				{
					break;
				}
				parts.Add(e - na);
				(b, ended) = (e, e < nb);
				i++;
			}
			bool fits = digits ? parts is [>= 4 and <= 8] or [3, 3] or [4, 4] : Shape(all[a..b]);
			if (fits)
			{
				string before = first > 0 ? Bare(pieces[first - 1].At, pieces[first - 1].End) : "", next = i + 1 < pieces.Count ? Bare(pieces[i + 1].At, pieces[i + 1].End) : "", plain = f[a..b];
				fits = !Before.Contains(before) && !Money.Contains(before) && !(digits && (After.Contains(next) || Raw(next))) && !before.Contains('*') && !before.Contains('•') && !(a > 0 && all[a - 1] is '+' or '#' or '@')
					&& !(digits && first > 1 && before is "in" && Bare(pieces[first - 2].At, pieces[first - 2].End) is "ending" or "ends")
					&& !(plain.Length == 4 && digits && int.Parse(plain, CultureInfo.InvariantCulture) is >= 1990 and <= 2039)
					&& !(plain.Length == 8 && digits && DateTime.TryParseExact(plain, new[] { "yyyyMMdd", "ddMMyyyy", "MMddyyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime day) && day.Year is >= 1990 and <= 2039);
			}
			runs.Add(new Run(a, b, digits, fits));
		}
		return runs;
		// (a sign of money or a percent alone, or with a number of its own)
		static bool Raw(string next) => next.Length > 0 && next[0] is '€' or '$' or '£' or '%';
	}

	// "123-456", "1234-5678", "G-481920", "K7M2Q9".
	private static bool Shape(string t)
	{
		int dash = t.IndexOfAny(new[] { '-', '\u2011' });
		if (dash > 0)
		{
			string a = t[..dash], b = t[(dash + 1)..];
			return b.All(char.IsAsciiDigit) && (a.All(char.IsAsciiDigit) ? (a.Length, b.Length) is (3, 3) or (4, 4) : a.Length <= 3 && a.All(char.IsAsciiLetterUpper) && b.Length is >= 5 and <= 8);
		}
		// (a number only behind the letters is a word of somebody who sells: "SAVE20")
		return t.Length is >= 5 and <= 8 && t.All(static c => char.IsAsciiDigit(c) || char.IsAsciiLetterUpper(c)) && t.Count(char.IsAsciiDigit) >= 2 && t.AsSpan().TrimEnd("0123456789").ContainsAnyInRange('0', '9');
	}
}
