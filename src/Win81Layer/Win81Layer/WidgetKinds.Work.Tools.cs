#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// Numbers as the small cards show them: short, with the thousands apart, in the way of this language.
internal static class WorkSums
{
	internal static string Show(CalcNumber n, int most = 10)
	{
		double d = n.Double, size = Math.Abs(d);
		if (!double.IsFinite(d) || size == 0.0 || size >= 1e-6 && size < Math.Pow(10.0, Math.Max(most, 9)))
		{
			return n.Short(most).Text(CultureInfo.CurrentCulture, groups: true);
		}
		// very large and very small: 1.606938 x 10 to the 60
		int ten = (int)Math.Floor(Math.Log10(size)), after = Math.Clamp(most - 3, 2, 6);
		double first = Math.Round(d / Math.Pow(10.0, ten), after);
		if (Math.Abs(first) >= 10.0)
		{
			(first, ten) = (first / 10.0, ten + 1);
		}
		return first.ToString("0." + new string('#', after), CultureInfo.CurrentCulture).Replace('-', '\u2212') + " \u00D7 10" + string.Concat(ten.ToString(CultureInfo.InvariantCulture).Select(c => c == '-' ? '\u207B' : "\u2070\u00B9\u00B2\u00B3\u2074\u2075\u2076\u2077\u2078\u2079"[c - '0']));
	}

	// As it can be typed and pasted.
	internal static string Plain(CalcNumber n) => n.Short(15).Text(CultureInfo.CurrentCulture, groups: false, minus: "-");

	// null: not a sum, or not one yet.
	internal static CalcNumber? Read(string text, bool unfinished)
	{
		try
		{
			return string.IsNullOrWhiteSpace(text) ? null : new CalcReader().Read(text, unfinished);
		}
		catch (Exception ex) when (ex is CalcTrouble or FormatException or ArithmeticException or ArgumentException)
		{
			return null;
		}
	}
}

// ===== converter: units with the engine of our calculator, and the time in other cities. "5 km" may be typed with its unit; a sum too.

internal sealed class ConvertView : WorkView
{
	private WorkField? _field;

	private TextBlock? _result, _unit1, _unit2, _day;

	private FrameworkElement? _press1, _press2, _copy;

	private string? _plain;   // what a click on the result copies; null: there is no result

	internal override bool Titled => true;

	internal override bool OnlyWhenSeen => true;

	private bool Zones => Item.Get("kind") == "zones" || Sample && WorkSample.State == "empty";   // (the pictures of the tests show both)

	private CalcKindOf Kind => CalcKindOf.All.FirstOrDefault(k => k.Id == Item.Get("kind")) ?? CalcKindOf.All.First(k => k.Id == "length");

	private CalcUnit From => Kind.Units.FirstOrDefault(u => u.Id == Item.Get("from")) ?? Kind.From;

	private CalcUnit To_ => Kind.Units.FirstOrDefault(u => u.Id == Item.Get("to")) ?? Kind.To;

	private const string Here = "Here";

	private string City(string key, string usual) => Item.Get(key) is string c && (c == Here || WorldView.Cities.Any(k => k.City == c)) ? c : usual;

	private string FromCity => City("zfrom", Here);

	private string ToCity => City("zto", "New York");

	protected override FrameworkElement Make()
	{
		double high = Size == "S" ? 32.0 : 36.0;
		(_unit1, _unit2) = (Text("", Tone.Normal, Tone.Tiles && !Tone.Contrast ? WidgetTone.B(Tone.Body) : Tone.Accent, Strong), Text("", Tone.Normal, Tone.Tiles ? Tone.Ink : Tone.Accent, Strong));
		_press1 = Press(Put(_unit1, 8.0, 3.0, 8.0, 4.0), "Another unit", delegate { ChooseUnit(true); }, Tone.Mac ? 12.0 : null);
		_press2 = Press(Put(_unit2, 8.0, 3.0, 8.0, 4.0), "Another unit", delegate { ChooseUnit(false); }, Tone.Mac ? 12.0 : null);
		_field = Field(high, Zones ? "now" : "1", 0, Enter, Put(_press1, 0.0, 0.0, 4.0));
		if (Item.Get("value") is { Length: > 0 } had && !Sample)
		{
			_field.Text = had;
		}
		_field.Typed = text =>
		{
			Item.Set["value"] = text;
			Show();
		};
		// (heard by the field: its text box may be made later, with the first click)
		_field.AddHandler(Keyboard.LostKeyboardFocusEvent, (KeyboardFocusChangedEventHandler)delegate
		{
			Taken();
			Changed?.Invoke();
		}, handledEventsToo: true);
		_result = Figure("", Size == "S" ? 20.0 : 26.0);
		_result.VerticalAlignment = VerticalAlignment.Center;
		_day = Text("", Tone.Small, Tone.Ink2);
		_day.VerticalAlignment = VerticalAlignment.Center;
		_copy = Press(new StackPanel { Orientation = Orientation.Horizontal, Children = { Put(_result, Tone.Mac ? 13.0 : 9.0), Put(_day, 8.0, 4.0) } }, "Copy the result", Copy, Tone.Mac ? high / 2.0 : null, tip: false);
		_copy.ToolTip = "Click copies the result";
		DockPanel below = new DockPanel { Height = high, Children = { To(Put(_press2, 4.0, 0.0, 5.0, 0.0, VerticalAlignment.Center), Dock.Right), _copy } };
		StackPanel two = new StackPanel { Children = { _field, Put(below, 0.0, Size == "S" ? 4.0 : 6.0) } };
		if (Size == "S")
		{
			two.VerticalAlignment = VerticalAlignment.Center;
			return two;
		}
		WorkKey turn = new WorkKey(Tone, 0xE8CB, "The other way round", Turn, 32.0, 13.0) { Plate = true };
		DockPanel top = new DockPanel { Children = { To(Put(turn, 10.0), Dock.Right), two } };
		if (Size == "M")
		{
			top.VerticalAlignment = VerticalAlignment.Center;
			return top;
		}
		List = new WorkList(Tone);
		return new DockPanel { Children = { To(top, Dock.Top), Put(List, -6.0, 10.0, -6.0) } };
	}

	protected override void Fill() => Show();

	private string Value => Sample ? WorkSample.State == "full" ? "123456789.5" : Zones ? "18:00" : "12" : _field?.Text ?? "";

	// What stands in the field: the number (or the sum), and the units it is asked in. Those written behind it count more than the chosen
	// ones: "5 km" is five kilometers whatever is chosen. Known: there is no word in it that is not understood.
	private readonly record struct Asked(string Number, CalcUnit From, CalcUnit To, bool Known)
	{
		internal CalcNumber? Value => !Known ? null : Number.Length == 0 ? CalcNumber.Of(1) : WorkSums.Read(Number, true);
	}

	private Asked Typed()
	{
		string text = Value.Trim();
		(CalcUnit from, CalcUnit to) = (From, To_);
		if (WorkSums.Read(text, true) != null || Tail.Match(text) is not { Success: true } tail)
		{
			return new Asked(text, from, to, true);
		}
		string number = text.Substring(0, tail.Index), word = tail.Value.Trim(), begun = Begun.Replace(word, "");
		CalcUnit? own = Find(word, from) ?? (begun != word ? Find(begun, from) : null), other = null;
		if (own == null && Both.Match(word) is { Success: true } both)
		{
			// "5 km in mi", "5 in mi"
			own = both.Groups["from"].Success ? Find(both.Groups["from"].Value, from) : from;
			other = own == null ? null : Find(both.Groups["to"].Value, own.Kind == to.Kind ? to : own.Kind.To, only: true);
			own = other == null ? null : own;
		}
		if (own == null)
		{
			return new Asked(number, from, to, false);
		}
		return new Asked(number, own, other ?? (own.Kind == to.Kind && own != to ? to : own.Kind.To != own ? own.Kind.To : own.Kind.From), true);
	}

	private void Show()
	{
		if (_field == null || _result == null)
		{
			return;
		}
		Name(Zones ? "Time zones" : Kind.Name);
		if (Zones)
		{
			ShowZones();
			return;
		}
		// (a unit of another kind is taken over with Enter, or when the field is left; until then there is no result, and not that of another unit)
		Asked asked = Typed();
		bool here = asked.Known && asked.From.Kind == Kind;
		(CalcUnit from, CalcUnit to) = here ? (asked.From, asked.To) : (From, To_);
		(_unit1!.Text, _unit2!.Text) = (from.Sign, to.Sign);
		_press1!.ToolTip = from.Name + ". Click for another unit";
		_press2!.ToolTip = to.Name + ". Click for another unit";
		if (Sample)
		{
			_field.Pretend(Value);
		}
		_field.Hint = Sample ? Value : "1";
		_day!.Text = "";
		CalcNumber? x = here ? asked.Value : null, result = CalcUnit.Try(x, from, to);
		_result.Text = result is CalcNumber n ? WorkSums.Show(n, Size == "S" ? 6 : 7) : "\u2013";
		_plain = result is CalcNumber p ? WorkSums.Plain(p) : null;
		Fit();
		Aside(Size != "S" && CalcUnit.Try(CalcNumber.Of(1), from, to) is CalcNumber one ? "1 " + from.Sign + " = " + WorkSums.Show(one, 5) + " " + to.Sign : "");
		AutomationProperties.SetName(_copy!, _plain == null ? "No result" : (asked.Number.Length > 0 ? asked.Number : "1") + " " + from.Name + " is " + _result.Text + " " + to.Name);
		List?.Set(Kind.Units.Where(u => u != from && u != to).Select(u => new WorkLine(u.Id, "", 27.0, () =>
		{
			WorkRow r = Entry(u.Id, 27.0, null, u.Name, end: " ");
			r.Title!.Foreground = Tone.Ink2;
			r.End!.Foreground = Tone.Ink;
			r.End.FontSize = Tone.Normal;
			r.End.Visibility = Visibility.Visible;
			r.Click = delegate { Unit("to", u); };
			r.ToolTip = "Show it in " + u.Name.ToLowerInvariant();
			return r;
		}, r => r.End!.Text = CalcUnit.Try(x, from, u) is CalcNumber v ? WorkSums.Show(v, 7) + " " + u.Sign : "\u2013")));
	}

	// The whole number is always there: the longer, the smaller.
	private void Fit() => _result!.FontSize = (Size == "S", _result.Text.Length) switch { (true, <= 6) => 20.0, (true, <= 8) => 17.0, (true, _) => 14.0, (_, <= 12) => 26.0, _ => 20.0 };

	// ----- the time elsewhere

	private static DateTime InZone(DateTime utc, string city) => city == Here ? utc.ToLocalTime() : WorldView.There(utc, WorldView.Cities.First(c => c.City == city).Zone);

	private static TimeZoneInfo ZoneOf(string city)
	{
		try
		{
			return city == Here ? TimeZoneInfo.Local : TimeZoneInfo.FindSystemTimeZoneById(WorldView.Cities.First(c => c.City == city).Zone);
		}
		catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or System.Security.SecurityException)
		{
			return TimeZoneInfo.Utc;   // (as WorldView.There does)
		}
	}

	// A time of today in one city, as the moment it is. Reckoned from what the clocks there show at that time, not from now: between the two
	// they may be changed. (A time that is left out on that day gets the offset before the change, and so is later by as much.)
	internal static DateTime Moment(DateTime utcNow, string city, int? minutes)
	{
		if (minutes is not int m)
		{
			return utcNow;
		}
		DateTime wall = DateTime.SpecifyKind(InZone(utcNow, city).Date.AddMinutes(m), DateTimeKind.Unspecified);
		return DateTime.SpecifyKind(wall - ZoneOf(city).GetUtcOffset(wall), DateTimeKind.Utc);
	}

	private const DateTimeStyles Loose = DateTimeStyles.NoCurrentDateDefault | DateTimeStyles.AllowWhiteSpaces;

	// "18:30", "18.30", "1830", "6", "6 pm", and as this language writes it. null: it is no time.
	internal static int? TimeOf(string typed, DateTime now)
	{
		typed = typed.Trim();
		string plain = Regex.Replace(typed, "^(\\d{1,2}) ?[.,hH:]? ?(\\d{2})(?!\\d)", "$1:$2");
		// (a word that is left over was not understood, and it may be the one for the afternoon)
		return WorkWords.Task("x " + Regex.Replace(plain, "^(\\d{1,2}) ?[:hH.]?$", "$1:00"), now) is { Text: "x", At: int at } ? at
			: (DateTime.TryParseExact(typed, "t", CultureInfo.CurrentCulture, Loose, out DateTime t) || DateTime.TryParse(typed, CultureInfo.CurrentCulture, Loose, out t) && t.Date == DateTime.MinValue ? (int)t.TimeOfDay.TotalMinutes : null);
	}

	private void ShowZones()
	{
		DateTime utc = Now.ToUniversalTime();
		string typed = Value.Trim();
		int? at = typed.Length == 0 ? null : TimeOf(typed, Now);
		bool known = typed.Length == 0 || at != null;   // (what is no time has no answer either: not the time that is now)
		DateTime moment = Moment(utc, FromCity, at), from = InZone(moment, FromCity), to = InZone(moment, ToCity);
		(_unit1!.Text, _unit2!.Text) = (Size == "S" ? Few(FromCity) : FromCity, Size == "S" ? Few(ToCity) : ToCity);
		_press1!.ToolTip = FromCity + ". Click for another city";
		_press2!.ToolTip = ToCity + ". Click for another city";
		if (Sample)
		{
			_field!.Pretend(Value);
		}
		_field!.Hint = Sample ? Value : WorkWords.Clock((int)InZone(utc, FromCity).TimeOfDay.TotalMinutes);
		_result!.Text = known ? WorkWords.Clock((int)to.TimeOfDay.TotalMinutes) : "\u2013";
		_plain = known ? _result.Text : null;
		Fit();
		string day = !known ? "not a time" : to.Date > from.Date ? "next day" : to.Date < from.Date ? "day before" : "";
		_day!.Text = Size == "S" ? "" : day;
		Aside(Size == "S" ? "" : WorldView.Apart(from, to).Replace("Tomorrow, ", "").Replace("Yesterday, ", ""));
		AutomationProperties.SetName(_copy!, !known ? "No result, this is not a time" : _result.Text + " in " + ToCity + (day.Length > 0 ? ", the " + day : ""));
		List?.Set(WorldView.Cities.Select(c => c.City).Where(c => c != FromCity && c != ToCity).OrderBy(c => InZone(moment, c)).Select(c => new WorkLine(c, "", 27.0, () =>
		{
			WorkRow r = Entry(c, 27.0, null, c, end: " ");
			r.Title!.Foreground = Tone.Ink2;
			r.End!.Foreground = Tone.Ink;
			r.End.FontSize = Tone.Normal;
			r.Click = delegate { Put("zto", c); };
			return r;
		}, r =>
		{
			DateTime t = InZone(moment, c);
			r.End!.Text = !known ? "\u2013" : (t.Date > from.Date ? "+1  " : t.Date < from.Date ? "\u22121  " : "") + WorkWords.Clock((int)t.TimeOfDay.TotalMinutes);
			r.End.Visibility = Visibility.Visible;
		})));
	}

	private static string Few(string city) => city.Length <= 6 ? city : string.Concat(city.Split(' ').Select(w => w.Substring(0, 1))) is { Length: > 1 } two ? two : city.Substring(0, 3);

	// (the time that is now goes on, minute by minute)
	protected override long Later(long now) => Zones && !Sample && Value.Trim().Length == 0 ? NextMinute(now) : long.MaxValue;

	// ----- choices

	private void Put(string key, string? value)
	{
		if (!Sample)
		{
			Keep(key, value);
			Show();
		}
	}

	private void Unit(string key, CalcUnit u)
	{
		Taken();
		Item.Set["kind"] = u.Kind.Id;   // (what was typed may have brought another kind since this unit was offered)
		// (the same unit on both sides says nothing: they change places)
		if (key == "to" && u == From)
		{
			Item.Set["from"] = To_.Id;
		}
		else if (key == "from" && u == To_)
		{
			Item.Set["to"] = From.Id;
		}
		Put(key, u.Id);
	}

	private void Turn()
	{
		if (Zones)
		{
			(string a, string b) = (FromCity, ToCity);
			Item.Set["zfrom"] = b;
			Put("zto", a);
			return;
		}
		Taken();
		(CalcUnit from, CalcUnit to) = (From, To_);
		Item.Set["from"] = to.Id;
		Put("to", from.Id);
	}

	private void Into(string kind)
	{
		Taken();
		Item.Set.Remove("from");
		Item.Set.Remove("to");
		if ((kind == "zones") != Zones && _field?.Box != null)
		{
			_field.Text = "";
		}
		Put("kind", kind);
		Owner?.Soon();
	}

	private IEnumerable<object> Kinds()
	{
		foreach (CalcKindOf k in CalcKindOf.All)
		{
			yield return TaskbarContextMenu.Choice(k.Name, !Zones && k == Kind, delegate { Into(k.Id); });
		}
		yield return TaskbarContextMenu.Choice("Time zones", Zones, delegate { Into("zones"); });
	}

	private List<object> UnitsOf(bool first)
	{
		List<object> rows = new List<object>();
		if (Zones)
		{
			string now = first ? FromCity : ToCity;
			rows.AddRange(WorldView.Cities.Select(c => c.City).OrderBy(c => c, StringComparer.Ordinal).Prepend(Here).Select(c => (object)TaskbarContextMenu.Choice(c, c == now, delegate { Put(first ? "zfrom" : "zto", c); })));
		}
		else
		{
			rows.AddRange(Kind.Units.Select(u => (object)TaskbarContextMenu.Choice(u.Name + "  (" + u.Sign + ")", u == (first ? From : To_), delegate { Unit(first ? "from" : "to", u); })));
		}
		return rows;
	}

	private void ChooseUnit(bool first)
	{
		List<object> rows = UnitsOf(first);
		rows.Add(TaskbarContextMenu.Sep());
		rows.Add(TaskbarContextMenu.Sub("Something else", 0xE8AB, Kinds().ToArray()));
		Ask(first ? "From" : "To", rows);
	}

	protected override void CardMenu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Sub("Convert", 0xE8AB, Kinds().ToArray()));
		m.Items.Add(TaskbarContextMenu.Sub("From", UnitsOf(true).ToArray()));
		m.Items.Add(TaskbarContextMenu.Sub("To", UnitsOf(false).ToArray()));
		m.Items.Add(TaskbarContextMenu.Leaf("The other way round", 0xE8CB, Turn));
		m.Items.Add(TaskbarContextMenu.Leaf("Copy the result", 0xE8C8, Copy));
	}

	// The unit behind a number. (Not the power of ten of "1.5e3 m", and not the "/2" of "1/2 cup": that is the number.)
	private static readonly Regex Tail = new Regex(@"(?<=[\d)%!])\s*(?![eE][+\-]?\d)(\p{L}|[°µ$€²³])[\p{L}°/²³\d .]*$", RegexOptions.CultureInvariant),
		Both = new Regex(@"^(?:(?<from>.+?)\s+)?(?:in|to|as|σε)\s+(?<to>.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
		Begun = new Regex(@"\s+(?:i|in|t|to|a|as|σ|σε)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);   // ("5 km in" on the way to "5 km in mi")

	// "5 km", "5 km in miles": the units that were written with it are the chosen ones from now on, and the number stands alone.
	private bool Taken()
	{
		if (Sample || Zones || _field?.Box == null || Typed() is not { Known: true } asked || asked.Number == Value.Trim())
		{
			return false;
		}
		(Item.Set["kind"], Item.Set["from"], Item.Set["to"]) = (asked.From.Kind.Id, asked.From.Id, asked.To.Id);
		_field.Text = asked.Number.TrimEnd();
		return true;
	}

	private void Enter(string text)
	{
		bool taken = Taken();
		Changed?.Invoke();
		if (taken)
		{
			_field!.Box!.SelectAll();
		}
	}

	// "20°", "20 degrees": of which kind is not said. "20 ° C", "72 deg F": the mark and its letter, a little apart.
	private static readonly Regex Degrees = new Regex(@"^(?:\u00B0|deg(?:rees?)?\.?)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), Apart = new Regex(@"^(?:\u00B0|deg\.?)\s+(?=\p{L}$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	// A unit by its sign, its name or another name of it. Everything the kind of the chosen one has goes before all others: "20 c" is twenty
	// degrees on the card for temperatures, and not twenty times the speed of light.
	internal static CalcUnit? Find(string word, CalcUnit chosen, bool only = false)
	{
		word = word.Trim().Replace('\u03BC', '\u00B5').Replace('\u00BA', '\u00B0').Replace("metre", "meter", StringComparison.OrdinalIgnoreCase).Replace("litre", "liter", StringComparison.OrdinalIgnoreCase);
		word = Apart.Replace(word, "\u00B0");
		if (word.Length == 0)
		{
			return null;
		}
		CalcUnit[] first = chosen.Kind.Units;
		if (Degrees.IsMatch(word) && first.FirstOrDefault(Marked) is CalcUnit usual)
		{
			return Marked(chosen) ? chosen : usual;
		}
		CalcUnit[] others = only ? Array.Empty<CalcUnit>() : CalcKindOf.All.Where(k => k != chosen.Kind).SelectMany(k => k.Units).ToArray();
		return Among(first) ?? Among(others) ?? (word.Length > 2 ? first.Concat(others).Where(u => u.Matches(word)).OrderBy(u => u.Rank(word)).FirstOrDefault(u => u.Rank(word) <= 3) : null);

		// (a name goes before another name: on the card for data "gigabytes" are those of 1000)
		CalcUnit? Among(CalcUnit[] all) => all.FirstOrDefault(u => u.Sign == word) ?? all.FirstOrDefault(u => Letter(u) == word) ?? all.FirstOrDefault(u => Same(u.Sign, word) || Same(Letter(u), word))
			?? all.FirstOrDefault(u => u.Named(word)) ?? all.FirstOrDefault(u => u.Begins(word)) ?? all.FirstOrDefault(u => u.Called(word));

		static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

		static string Letter(CalcUnit u) => u.Sign.TrimStart('\u00B0');

		static bool Marked(CalcUnit u) => u.Sign.Length > 1 && u.Sign[0] == '\u00B0';   // (a temperature in degrees)
	}

	private void Copy()
	{
		if (!Sample && _result != null && _plain != null)
		{
			FileShell.CopyText(_plain);
			Copied(_result, Show);
		}
	}
}

// ===== a calculator as one line: the answer stands at its end while you type. Enter keeps the sum and goes on with its answer.

internal sealed class SumView : WorkView
{
	private WorkField? _field;

	private TextBlock? _answer;

	private FrameworkElement? _press, _none;

	internal override bool Titled => Size != "S";

	internal override double? CrossAt => Size == "S" ? 10.0 : null;

	internal override bool Closable => Size != "S" || string.IsNullOrEmpty(_field?.Text);

	protected override double UndoFoot => Size == "S" ? 8.0 : 2.0;

	protected override FrameworkElement Make()
	{
		_none = null;
		bool line = Size == "S";
		_answer = Even(Text("", line ? 17.0 : 15.0, Tone.Tiles && !line && !Tone.Contrast ? WidgetTone.B(Tone.Body) : Tone.Accent, Strong));
		_press = Press(Put(_answer, 10.0, 3.0, 10.0, 4.0), "Copy the answer", Copy, Tone.Mac ? 13.0 : null);
		_press.MaxWidth = line ? 190.0 : 170.0;
		_press.Visibility = Visibility.Collapsed;
		_field = line ? new WorkField(this, 52.0, "12 \u00D7 3 + 10%", 0xE8EF, Enter, Put(_press, 0.0, 0.0, 10.0), 16.0, whole: true) : Field(36.0, "12 \u00D7 3 + 10%", 0xE8EF, Enter, Put(_press, 0.0, 0.0, 4.0));
		_field.Typed = _ =>
		{
			Answer();
			Owner?.CrossAgain();
		};
		if (line)
		{
			return _field;
		}
		List = new WorkList(Tone);
		_none = Sentence("The sums you finish with Enter stay here", Tone.Small + 1.0);
		_none.VerticalAlignment = VerticalAlignment.Center;
		return new DockPanel { Children = { To(_field, Dock.Top), new Grid { Margin = new Thickness(0.0, 6.0, 0.0, 0.0), Children = { Put(List, -6.0, 0.0, -6.0), _none } } } };
	}

	private CalcNumber? _is;

	private void Answer()
	{
		string text = _field!.Text;
		_is = WorkSums.Read(text, true);
		// (a number alone needs no answer)
		bool any = _is != null && !Regex.IsMatch(text.Trim(), @"^[-\u2212]?[\d.,]+$");
		_answer!.Text = any ? "= " + WorkSums.Show(_is!.Value, 12) : "";
		_press!.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
		AutomationProperties.SetName(_press, any ? "Copy " + _answer.Text.Substring(2) : "");
	}

	// "typed|answer"
	internal static (string Typed, string Is) Split(string s) => s.LastIndexOf('|') is > 0 and int at ? (s.Substring(0, at), s.Substring(at + 1)) : (s, "");

	private static string Shown(string answer) => WorkSums.Read(answer.Replace('.', CalcNumber.Point(CultureInfo.CurrentCulture)[0]), false) is CalcNumber n ? WorkSums.Show(n, 12) : answer;

	protected override void Fill()
	{
		if (Sample && Size == "S")
		{
			string sum = WorkSample.State == "empty" ? "" : WorkSample.State == "full" ? "123456789 \u00D7 987654321" : "1250 \u00D7 1.24";
			if (sum.Length > 0)
			{
				_field!.Pretend(sum);
				_answer!.Text = "= " + WorkSums.Show(WorkSums.Read(sum, false)!.Value, 12);
				_press!.Visibility = Visibility.Visible;
			}
		}
		if (List == null)
		{
			return;
		}
		List<string> sums = Book.Sums;
		_none!.Visibility = sums.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
		List.Set(Enumerable.Range(0, sums.Count).Reverse().Select(i => new WorkLine("s" + i + sums[i], "", 22.0, () =>
		{
			(string typed, string answer) = Split(sums[i]);
			WorkRow r = Entry("s" + i + sums[i], 22.0, null, typed.Replace('*', '\u00D7').Replace('/', '\u00F7'), end: "= " + Shown(answer));
			r.Title!.Foreground = Tone.Ink2;
			r.End!.Foreground = Tone.Ink;
			r.End.FontSize = Tone.Normal;
			r.End.MaxWidth = Room.Width * 0.6;
			r.Click = delegate { Again(answer); };
			r.ToolTip = "Go on with this answer";
			r.Tools = new (int, string, Action)[] { (0xE8C8, "Copy the answer", delegate { FileShell.CopyText(answer.Replace('.', CalcNumber.Point(CultureInfo.CurrentCulture)[0])); }), (0xE711, "Delete", delegate { Delete(Book.Sums, x => x == sums[i], typed); }) };
			return r;
		})));
	}

	// The answer comes into the line, after what stands there if that waits for a number.
	private void Again(string answer)
	{
		if (Sample)
		{
			return;
		}
		string had = _field!.Text.TrimEnd();
		_field.Text = (had.Length > 0 && "+-*/(\u00D7\u00F7\u2212^".Contains(had[^1]) ? had + " " : "") + answer.Replace('.', CalcNumber.Point(CultureInfo.CurrentCulture)[0]);
		_field.Write();
		_field.Box!.CaretIndex = _field.Text.Length;
	}

	private void Enter(string text)
	{
		if (WorkSums.Read(text, true) is not CalcNumber n)
		{
			_answer!.Text = Trouble(text);
			_press!.Visibility = Visibility.Visible;
			return;
		}
		string is_ = n.Short(15).Text(CultureInfo.InvariantCulture, groups: false, minus: "-");
		if (!Regex.IsMatch(text, @"^[-\u2212]?[\d.,]+$"))
		{
			Do(b =>
			{
				b.Sums.Remove(text + "|" + is_);
				b.Sums.Add(text + "|" + is_);
				if (b.Sums.Count > 30)
				{
					b.Sums.RemoveAt(0);
				}
			});
		}
		_field!.Text = WorkSums.Plain(n);
		_field.Box!.CaretIndex = _field.Text.Length;
	}

	private static string Trouble(string text)
	{
		try
		{
			new CalcReader().Read(text);
			return "";
		}
		catch (CalcTrouble ex)
		{
			return ex.Words;
		}
		catch (Exception)
		{
			return "Not a sum";
		}
	}

	private void Copy()
	{
		if (!Sample && _is is CalcNumber n)
		{
			FileShell.CopyText(WorkSums.Plain(n));
			Copied(_answer!, Answer);
		}
	}

	protected override void CardMenu(ContextMenu m)
	{
		List<string> last = Book.Sums.AsEnumerable().Reverse().Take(6).ToList();
		if (Size == "S" && last.Count > 0)
		{
			m.Items.Add(TaskbarContextMenu.Sub("Last sums", 0xE81C, last.Select(s => (object)TaskbarContextMenu.Leaf(Short(Split(s).Typed) + " = " + Shown(Split(s).Is), delegate { Again(Split(s).Is); })).ToArray()));
		}
		if (last.Count > 0)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Delete the last sums", 0xE74D, delegate { Delete(Book.Sums, _ => true, "the last sums"); }));
		}
		m.Items.Add(TaskbarContextMenu.Leaf("Open the calculator", 0xE8EF, delegate { FileShell.Open("calc.exe"); }));
	}
}

// ===== rest reminder: every 20 minutes 20 seconds into the distance, or every hour five minutes away from the desk. When it is time the
// card comes quietly in front of the windows for as long as the rest lasts, and goes back by itself. No sound unless asked for.

internal sealed class RestView : WorkView
{
	private WidgetRing? _ring;

	private TextBlock? _says, _under;

	private WorkKey? _go, _now;

	private bool _front;

	internal static Func<long> Idle = ShellClock.InputIdleMs;

	internal override bool Titled => true;

	// A rest that begins or ends is shown also under a window: the card itself has to come forward then, and to go back.
	internal override bool OnlyWhenSeen => !_front && (Sample || Book.RestFrom == 0L || Book.RestStay);

	internal override bool Forward => _front;

	internal static int Every(WorkBook b) => b.RestEvery is >= 5 and <= 240 ? b.RestEvery : 20;

	internal static int Seconds(WorkBook b) => Every(b) <= 30 ? 20 : 300;

	// It is time: the rest begins, and the next one is set. Who has not touched the PC for that long is resting already.
	internal static void Due(WorkBook b, DateTime now, List<(string Title, string Text)> says)
	{
		if (b.RestFrom > 0L && b.RestAt <= now.Ticks && b.RestFrom + Seconds(b) * 10000000L <= now.Ticks + 5000000L)
		{
			End(b, now);   // the rest itself is over
			return;
		}
		if (Idle() >= Math.Max(60, Seconds(b)) * 1000L || now.Ticks - b.RestAt > 1200000000L)   // (or the PC slept)
		{
			b.RestAt = now.AddMinutes(Every(b)).Ticks;
			return;
		}
		Begin(b, now);
		if (b.RestSound)
		{
			says.Add(Seconds(b) < 60 ? ("Rest your eyes", "Look at something far away for 20 seconds") : ("Time for a rest", "Stand up and walk for five minutes"));
		}
	}

	private static void Begin(WorkBook b, DateTime now) => (b.RestFrom, b.RestAt) = (now.Ticks, now.AddSeconds(Seconds(b)).Ticks);

	private static void End(WorkBook b, DateTime now) => (b.RestFrom, b.RestAt) = (0L, now.AddMinutes(Every(b)).Ticks);

	protected override FrameworkElement Make()
	{
		(_says, _under, _go, _now) = (null, null, null, null);
		_ring = new WidgetRing { Tone = Tone, Calm = true };
		if (Size == "S")
		{
			if (!Tone.Tiles)
			{
				_ring.Width = _ring.Height = Math.Min(Room.Width, Room.Height);
			}
			return Press(_ring, "Rest now", Click, Tone.Mac ? 12.0 : null);
		}
		_ring.Width = _ring.Height = Room.Height;
		_says = Text("", Tone.Mac ? 16.0 : 15.0, weight: Strong);
		_says.TextWrapping = TextWrapping.Wrap;
		_under = Text("", Tone.Small, Tone.Ink2);
		_go = new WorkKey(Tone, 0xE769, "Pause", Pause, 34.0, 13.0) { Plate = true };
		_now = new WorkKey(Tone, 0xE7B3, "Rest now", Click, 34.0, 13.0) { Plate = true };
		return new DockPanel { Children = { To(_ring, Dock.Left), new StackPanel { Margin = new Thickness(18.0, 0.0, 0.0, 0.0), VerticalAlignment = VerticalAlignment.Center, Children = { _says, _under, new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0.0, 10.0, 0.0, 0.0), Children = { _go, Put(_now, 8.0) } } } } } };
	}

	protected override void Fill()
	{
		WorkBook b = Sample ? new WorkBook { RestAt = Now.ToUniversalTime().AddMinutes(13.0).Ticks, RestOff = WorkSample.State == "empty", RestFrom = WorkSample.State == "full" ? Now.ToUniversalTime().AddSeconds(-7.0).Ticks : 0L } : Book;
		DateTime now = Now.ToUniversalTime();
		if (!Sample && !b.RestOff && b.RestAt == 0L)
		{
			End(b, now);   // (it counts from when the card was put here)
			WorkDesk.Save();
			WorkClock.Plan();
		}
		bool rests = b.RestFrom > 0L && !b.RestOff;
		int every = Every(b), length = Seconds(b);
		if (rests)
		{
			int left = (int)Math.Clamp(length - (now.Ticks - b.RestFrom) / 10000000L, 0L, length);
			(_ring!.InMiddle, _ring.Label, _ring.Share, _ring.Colour) = (left >= 60 ? WorkWords.Left(left) : left.ToString(Local), Size == "S" ? length < 60 ? "look away" : "rest" : left < 60 ? "sec" : "", 1.0 - (double)left / length, Tone.Good);
		}
		else if (b.RestOff)
		{
			(_ring!.InMiddle, _ring.Label, _ring.Share, _ring.Colour) = ("Off", "", 0.0, Tone.Ink2);
		}
		else
		{
			double left = Math.Max(0.0, (b.RestAt - now.Ticks) / 600000000.0);
			(_ring!.InMiddle, _ring.Label, _ring.Share, _ring.Colour) = (Math.Ceiling(left).ToString("0", Local), Size == "S" ? "min to rest" : "min", 1.0 - left / every, null);
		}
		_ring.InvalidateVisual();
		string tip = b.RestOff ? "Remind me again" : rests ? "Enough" : "Rest now";
		if (_says != null)
		{
			_says.Text = b.RestOff ? "No reminders" : rests ? length < 60 ? "Look at something far away" : "Stand up and walk a little" : length < 60 ? "Eyes rest in a while" : "A rest in a while";
			_under!.Text = b.RestOff ? "Start it when you work again" : rests ? length < 60 ? "20 seconds, 6 metres or more" : "Five minutes" : "At " + WorkWords.Clock((int)new DateTime(b.RestAt, DateTimeKind.Utc).ToLocalTime().TimeOfDay.TotalMinutes) + ", every " + (every == 60 ? "hour" : every + " min");
			_go!.Glyph = b.RestOff ? 0xE768 : 0xE769;
			_go.Called(b.RestOff ? "Start" : "Pause");
			_now!.Glyph = rests ? 0xE73E : 0xE7B3;
			_now.Called(tip);
			_now.Visibility = b.RestOff ? Visibility.Collapsed : Visibility.Visible;
		}
		else if (_ring.Parent is FrameworkElement press)
		{
			press.ToolTip = tip;
			AutomationProperties.SetName(press, tip);
		}
		// in front of the windows while it is time, then back under them
		bool front = rests && !b.RestStay && !Sample;
		if (front != _front)
		{
			_front = front;
			Owner?.Order();
			if (front && Motion.Enabled)
			{
				_ring.BeginAnimation(UIElement.OpacityProperty, Motion.Anim(0.2, 1.0, Motion.Tok.FadeIn));
			}
		}
	}

	// Once a minute while it can be seen; each second only during the rest itself, and not under a game, a film or another window.
	protected override long Later(long now)
	{
		if (Sample || Book.RestOff || Book.RestAt == 0L)
		{
			return long.MaxValue;
		}
		long utc = WorkDesk.Utc.Ticks;
		if (Book.RestFrom > 0L && Owner?.Seen() == false)
		{
			Owner.Late = true;   // (it goes on as soon as it is seen again)
			return now + Math.Max(50L, (Book.RestAt - utc) / 10000L + 20L);
		}
		return Book.RestFrom > 0L ? now + 1000L - (utc - Book.RestFrom) / 10000L % 1000L + 10L : now + Math.Max(50L, (Book.RestAt - utc) / 10000L % 60000L + 20L);
	}

	private void Click() => Do(b =>
	{
		DateTime now = WorkDesk.Utc;
		if (b.RestOff || b.RestFrom > 0L)
		{
			b.RestOff = false;
			End(b, now);
		}
		else
		{
			Begin(b, now);
		}
	});

	private void Pause() => Do(b =>
	{
		b.RestOff = !b.RestOff;
		(b.RestFrom, b.RestAt) = (0L, b.RestOff ? 0L : WorkDesk.Utc.AddMinutes(Every(b)).Ticks);
	});

	protected override void CardMenu(ContextMenu m)
	{
		foreach ((string says, int every) in new[] { ("Every 20 minutes, 20 seconds", 20), ("Every 30 minutes, 20 seconds", 30), ("Every hour, 5 minutes", 60), ("Every 90 minutes, 5 minutes", 90) })
		{
			m.Items.Add(TaskbarContextMenu.Choice(says, Every(Book) == every, delegate { Do(b => { (b.RestEvery, b.RestOff) = (every, false); End(b, WorkDesk.Utc); }); }));
		}
		m.Items.Add(TaskbarContextMenu.Sep());
		m.Items.Add(TaskbarContextMenu.Check("Come in front when it is time", !Book.RestStay, on => Do(b => b.RestStay = !on)));
		m.Items.Add(TaskbarContextMenu.Check("With a sound", Book.RestSound, on => Do(b => b.RestSound = on)));
		m.Items.Add(TaskbarContextMenu.Leaf(Book.RestOff ? "Remind me again" : "Pause", Book.RestOff ? 0xE768 : 0xE769, Pause));
	}
}
