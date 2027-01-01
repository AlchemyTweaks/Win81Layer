#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

namespace Win81Layer;

// A unit: how many of the first unit of its kind one of them is (Times), what is added before that (temperatures), or that it counts
// the other way round (litres for a distance). The numbers are those of the definitions, as exact fractions.
// Also: other names of it, with commas between them, and after a semicolon what only leads to it in a search ("kilobytes" to the kibibyte,
// which is none).
internal sealed class CalcUnit
{
	internal readonly string Id, Name, Sign, Also;

	internal readonly CalcNumber Times, Plus;

	internal readonly bool Turned;

	internal CalcKindOf Kind = null!;

	internal CalcUnit(string id, string name, string sign, CalcNumber times, CalcNumber? plus = null, bool turned = false, string also = "")
	{
		(Id, Name, Sign, Times, Plus, Turned, Also) = (id, name, sign, times, plus ?? CalcNumber.Of(0), turned, also);
	}

	private CalcNumber In(CalcNumber x) => Turned ? Times / x : (x + Plus) * Times;

	private CalcNumber Out(CalcNumber x) => Turned ? Times / x : x / Times - Plus;

	internal static CalcNumber From(CalcNumber x, CalcUnit from, CalcUnit to) => ReferenceEquals(from, to) ? x : to.Out(from.In(x));

	// The same, where there may be no answer: 0 liters per 100 kilometers are no kilometers per liter.
	internal static CalcNumber? Try(CalcNumber? x, CalcUnit from, CalcUnit to)
	{
		try
		{
			return x is CalcNumber n ? From(n, from, to) : null;
		}
		catch (Exception ex) when (ex is CalcTrouble or ArithmeticException)
		{
			return null;
		}
	}

	// Whether this is its name, of one or of several: "gigabyte" and "gigabytes" are "Gigabytes (1000)".
	internal bool Named(string word)
	{
		int end = Name.AsSpan().IndexOfAny('(', ',');
		return Same(end < 0 ? Name : Name.AsSpan(0, end).TrimEnd(), word);
	}

	// Whether its name begins with this word: "miles" for "Miles per hour".
	internal bool Begins(string word) => Name.StartsWith(word, StringComparison.OrdinalIgnoreCase) && Name.AsSpan(word.Length) is var rest && (rest.StartsWith(" ", StringComparison.Ordinal) || rest.StartsWith("s ", StringComparison.OrdinalIgnoreCase));

	// Whether it is another name of it.
	internal bool Called(string word)
	{
		int end = Also.IndexOf(';');
		foreach (string name in (end < 0 ? Also : Also.Substring(0, end)).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
		{
			if (Same(name, word))
			{
				return true;
			}
		}
		return false;
	}

	private static bool Same(ReadOnlySpan<char> name, string word) => name.StartsWith(word, StringComparison.OrdinalIgnoreCase) && (name.Length == word.Length || name.Length == word.Length + 1 && name[^1] == 's');

	internal bool Matches(string asked)
	{
		foreach (string word in asked.Split(' ', StringSplitOptions.RemoveEmptyEntries))
		{
			// (metre and meter, litre and liter are the same word)
			string w = word.ToLowerInvariant().Replace("metre", "meter").Replace("litre", "liter");
			if (!Name.Contains(w, StringComparison.OrdinalIgnoreCase) && !Sign.Contains(word, StringComparison.OrdinalIgnoreCase) && !Also.Contains(w, StringComparison.OrdinalIgnoreCase) && !Kind.Name.Contains(w, StringComparison.OrdinalIgnoreCase))
			{
				return false;
			}
		}
		return true;
	}

	// The better the match, the smaller: its sign, the beginning of its name, anything else.
	internal int Rank(string asked) => Sign == asked ? 0 : Sign.Equals(asked, StringComparison.OrdinalIgnoreCase) ? 1 : Name.StartsWith(asked, StringComparison.OrdinalIgnoreCase) ? 2 : Name.Contains(" " + asked, StringComparison.OrdinalIgnoreCase) ? 3 : 4;
}

internal sealed class CalcKindOf
{
	internal readonly string Id, Name;

	internal readonly CalcUnit[] Units;

	internal readonly CalcUnit From, To;   // what it begins with

	private CalcKindOf(string id, string name, string from, string to, params CalcUnit[] units)
	{
		(Id, Name, Units) = (id, name, units);
		foreach (CalcUnit u in units)
		{
			u.Kind = this;
		}
		(From, To) = (units.First(u => u.Id == from), units.First(u => u.Id == to));
	}

	private static CalcNumber N(string s)
	{
		int over = s.IndexOf('/');
		return over < 0 ? CalcReader.Number(s) : CalcReader.Number(s.Substring(0, over)) / CalcReader.Number(s.Substring(over + 1));
	}

	private static CalcUnit U(string id, string name, string sign, string times, string also = "") => new CalcUnit(id, name, sign, N(times), also: also);

	private static CalcKindOf[]? _all;

	internal static CalcKindOf[] All => _all ??= Make();

	internal static IEnumerable<CalcUnit> Every => All.SelectMany(k => k.Units);

	// (worked out when the converter is opened for the first time, and not before)
	private static CalcKindOf[] Make()
	{
		const string pound = "0.45359237", foot = "0.3048", heat = "1055.05585262";
		CalcNumber psi = N("4.4482216152605") / N("0.00064516"), mile = N("1.609344");
		return new[]
		{
			new CalcKindOf("length", "Length", "cm", "in",
				U("nm", "Nanometers", "nm", "0.000000001"), U("um", "Micrometers", "\u00B5m", "0.000001", "microns, um"), U("mm", "Millimeters", "mm", "0.001"), U("cm", "Centimeters", "cm", "0.01"), U("m", "Meters", "m", "1"), U("km", "Kilometers", "km", "1000"),
				U("in", "Inches", "in", "0.0254", "inch, \""), U("ft", "Feet", "ft", foot, "foot, '"), U("yd", "Yards", "yd", "0.9144"), U("mi", "Miles", "mi", "1609.344"), U("nmi", "Nautical miles", "nmi", "1852", "; sea"), U("au", "Astronomical units", "au", "149597870700", "; sun"), U("ly", "Light-years", "ly", "9460730472580800", "light years; star")),
			new CalcKindOf("area", "Area", "m2", "sqft",
				U("mm2", "Square millimeters", "mm\u00B2", "0.000001", "mm2"), U("cm2", "Square centimeters", "cm\u00B2", "0.0001", "cm2"), U("m2", "Square meters", "m\u00B2", "1", "m2, sqm"), U("str", "Stremmas", "str", "1000", "stremma"), U("ha", "Hectares", "ha", "10000"), U("km2", "Square kilometers", "km\u00B2", "1000000", "km2"),
				U("sqin", "Square inches", "in\u00B2", "0.00064516", "in2; inch"), U("sqft", "Square feet", "ft\u00B2", "0.09290304", "ft2; foot"), U("sqyd", "Square yards", "yd\u00B2", "0.83612736", "yd2"), U("ac", "Acres", "ac", "4046.8564224"), U("sqmi", "Square miles", "mi\u00B2", "2589988.110336", "mi2")),
			new CalcKindOf("volume", "Volume", "l", "galus",
				U("ml", "Milliliters", "mL", "0.001", "cubic centimeters, cm3, cc"), U("cl", "Centiliters", "cL", "0.01"), U("l", "Liters", "L", "1", "cubic decimeters"), U("m3", "Cubic meters", "m\u00B3", "1000", "m3"),
				U("tsp", "Teaspoons (US)", "tsp", "0.00492892159375"), U("tbsp", "Tablespoons (US)", "tbsp", "0.01478676478125"), U("flozus", "Fluid ounces (US)", "fl oz", "0.0295735295625"), U("cup", "Cups (US)", "cup", "0.2365882365"), U("ptus", "Pints (US)", "pt", "0.473176473"), U("qt", "Quarts (US)", "qt", "0.946352946"), U("galus", "Gallons (US)", "gal", "3.785411784"),
				U("flozuk", "Fluid ounces (UK)", "fl oz UK", "0.0284130625", "; imperial"), U("ptuk", "Pints (UK)", "pt UK", "0.56826125", "; imperial"), U("galuk", "Gallons (UK)", "gal UK", "4.54609", "; imperial"), U("cuin", "Cubic inches", "in\u00B3", "0.016387064", "in3"), U("cuft", "Cubic feet", "ft\u00B3", "28.316846592", "ft3; foot"), U("bbl", "Barrels of oil", "bbl", "158.987294928")),
			new CalcKindOf("weight", "Weight", "kg", "lb",
				U("ug", "Micrograms", "\u00B5g", "0.000000001", "ug"), U("mg", "Milligrams", "mg", "0.000001"), U("g", "Grams", "g", "0.001"), U("kg", "Kilograms", "kg", "1", "kilos; mass"), U("t", "Tonnes", "t", "1000", "metric tons"),
				U("oz", "Ounces", "oz", "0.028349523125"), U("lb", "Pounds", "lb", pound, "lbs"), U("st", "Stones", "st", "6.35029318"), U("tonus", "Tons (US)", "ton", "907.18474", "short tons"), U("tonuk", "Tons (UK)", "ton UK", "1016.0469088", "long tons; imperial"), U("ct", "Carats", "ct", "0.0002", "; gems"), U("ozt", "Troy ounces", "oz t", "0.0311034768", "; gold silver")),
			new CalcKindOf("temperature", "Temperature", "c", "f",
				new CalcUnit("c", "Degrees Celsius", "\u00B0C", N("1"), N("273.15"), also: "centigrade, c"), new CalcUnit("f", "Degrees Fahrenheit", "\u00B0F", N("5/9"), N("459.67"), also: "f"), new CalcUnit("k", "Kelvin", "K", N("1")), new CalcUnit("r", "Degrees Rankine", "\u00B0R", N("5/9"), also: "r")),
			new CalcKindOf("speed", "Speed", "kmh", "mph",
				U("ms", "Meters per second", "m/s", "1"), U("kmh", "Kilometers per hour", "km/h", "5/18", "kmh, kph"), U("mph", "Miles per hour", "mph", "0.44704"), U("fts", "Feet per second", "ft/s", foot, "fps; foot"), U("kn", "Knots", "kn", "1852/3600", "kt; sea"), U("light", "Speed of light", "c", "299792458")),
			new CalcKindOf("time", "Time", "h", "min",
				U("us", "Microseconds", "\u00B5s", "0.000001", "us"), U("ms", "Milliseconds", "ms", "0.001"), U("s", "Seconds", "s", "1"), U("min", "Minutes", "min", "60"), U("h", "Hours", "h", "3600"), U("d", "Days", "d", "86400"), U("wk", "Weeks", "wk", "604800"), U("mo", "Months, on average", "mo", "2629746"), U("y", "Years, on average", "y", "31556952")),
			new CalcKindOf("data", "Data", "gb", "gib",
				U("bit", "Bits", "bit", "1/8"), U("b", "Bytes", "B", "1"),
				U("kb", "Kilobytes (1000)", "kB", "1000"), U("kib", "Kibibytes (1024)", "KiB", "1024", "; kilobytes"), U("mb", "Megabytes (1000)", "MB", "1000000"), U("mib", "Mebibytes (1024)", "MiB", "1048576", "; megabytes"), U("gb", "Gigabytes (1000)", "GB", "1000000000"), U("gib", "Gibibytes (1024)", "GiB", "1073741824", "; gigabytes"),
				U("tb", "Terabytes (1000)", "TB", "1000000000000"), U("tib", "Tebibytes (1024)", "TiB", "1099511627776", "; terabytes"), U("pb", "Petabytes (1000)", "PB", "1000000000000000"), U("pib", "Pebibytes (1024)", "PiB", "1125899906842624", "; petabytes"),
				U("kbit", "Kilobits", "kbit", "125"), U("mbit", "Megabits", "Mbit", "125000"), U("gbit", "Gigabits", "Gbit", "125000000")),
			new CalcKindOf("energy", "Energy", "kcal", "kj",
				U("j", "Joules", "J", "1"), U("kj", "Kilojoules", "kJ", "1000"), U("cal", "Calories", "cal", "4.184"), U("kcal", "Kilocalories", "kcal", "4184", "; food"), U("wh", "Watt-hours", "Wh", "3600", "watt hours"), U("kwh", "Kilowatt-hours", "kWh", "3600000", "kilowatt hours; electricity"), U("btu", "British thermal units", "BTU", heat), U("ftlb", "Foot-pounds", "ft\u00B7lb", "1.3558179483314004", "foot pounds"), U("ev", "Electronvolts", "eV", "0.0000000000000000001602176634", "electron volts")),
			new CalcKindOf("power", "Power", "kw", "ps",
				U("w", "Watts", "W", "1"), U("kw", "Kilowatts", "kW", "1000"), U("mw", "Megawatts", "MW", "1000000"), U("ps", "Horsepower (metric)", "PS", "735.49875", "; hp"), U("hp", "Horsepower (US, UK)", "hp", "745.69987158227022", "; mechanical"), U("btuh", "BTU per hour", "BTU/h", heat + "/3600", "; air conditioning")),
			new CalcKindOf("pressure", "Pressure", "bar", "psi",
				U("pa", "Pascals", "Pa", "1"), U("hpa", "Hectopascals", "hPa", "100", "; weather"), U("kpa", "Kilopascals", "kPa", "1000"), U("mpa", "Megapascals", "MPa", "1000000"), U("mbar", "Millibars", "mbar", "100", "; weather"), U("bar", "Bars", "bar", "100000", "; tyres tires"), U("atm", "Atmospheres", "atm", "101325"), U("torr", "Torr", "Torr", "101325/760"), U("mmhg", "Millimeters of mercury", "mmHg", "133.322387415", "; blood"), new CalcUnit("psi", "Pounds per square inch", "psi", psi, also: "; tyres tires")),
			new CalcKindOf("angle", "Angle", "deg", "rad",
				U("deg", "Degrees", "\u00B0", "1"), new CalcUnit("rad", "Radians", "rad", CalcNumber.Of(180.0 / Math.PI)), U("grad", "Gradians", "gon", "0.9", "gon"), U("arcmin", "Minutes of arc", "\u2032", "1/60", "arcminutes"), U("arcsec", "Seconds of arc", "\u2033", "1/3600", "arcseconds"), U("turn", "Turns", "turn", "360", "revolutions; circle")),
			new CalcKindOf("fuel", "Fuel", "l100", "mpgus",
				new CalcUnit("l100", "Liters per 100 kilometers", "L/100 km", N("100"), turned: true, also: "l/100km; car"), U("kml", "Kilometers per liter", "km/L", "1", "; car"), new CalcUnit("mpgus", "Miles per gallon (US)", "mpg", mile / N("3.785411784"), also: "; car"), new CalcUnit("mpguk", "Miles per gallon (UK)", "mpg UK", mile / N("4.54609"), also: "; imperial car"))
		};
	}
}
