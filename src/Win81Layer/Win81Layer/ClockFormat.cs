#nullable enable

using System;
using System.Globalization;

namespace Win81Layer;

// The time as Windows is set to write it, 12 or 24 hours. (The culture's data is read again when that setting changes: IntlWatch.)
internal static class ClockFormat
{
	// "16:44" or "4:44 PM": bars and flyouts.
	internal static string Short(DateTime at) => at.ToString(CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern, CultureInfo.CurrentCulture);

	// Where the time stands large and alone, the day's half is left out.
	internal static string Large(DateTime at) => at.ToString(Bare(CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern), CultureInfo.CurrentCulture);

	// The half of the day, where the format has one.
	internal static string Half(DateTime at) => CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('t') ? at.ToString("tt", CultureInfo.CurrentCulture) : "";

	internal static string Bare(string pattern)
	{
		string bare = pattern.Replace("t", "", StringComparison.Ordinal).Trim(' ', '\u00A0', '\u202F');
		return bare.Length < 2 ? "HH:mm" : bare;   // (one letter alone would be a standard format)
	}
}
