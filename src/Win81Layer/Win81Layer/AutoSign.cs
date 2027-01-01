#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Win81Layer;

internal enum AutoState : byte { Unknown, Signed, Not, Wrong, Gone, None }

// Who signed a file and whether that still holds. Looked at once per file as long as it is the same one (path, time and length).
internal readonly record struct AutoSign(AutoState State, string Who, string Says)
{
	// By the signature, not by a name or a folder. ("… Hardware Compatibility Publisher" is what other makers' drivers carry.)
	internal bool OfWindows => State == AutoState.Signed && Who is "Microsoft Windows" or "Microsoft Windows Publisher" or "Microsoft Windows Component Publisher";

	internal static readonly AutoSign None = new AutoSign(AutoState.None, "", ""), Later = new AutoSign(AutoState.Unknown, "", "");   // there is no file; it has not been looked at yet

	internal static AutoSign Of(IAutoHost h, string file)
	{
		if (file.Length == 0)
		{
			return None;
		}
		if (!h.File(file).There)
		{
			return new AutoSign(AutoState.Gone, "", "The file is gone");
		}
		return Parse(h.Signer(file));
	}

	internal static AutoSign Parse(string said)
	{
		if (said.Length == 0)
		{
			return new AutoSign(AutoState.Unknown, "", "The signature could not be read");
		}
		if (said == "Not signed")
		{
			return new AutoSign(AutoState.Not, "", "Not signed");
		}
		int but = said.IndexOf(", but ", StringComparison.Ordinal);
		if (but >= 0 || said.StartsWith("the file ", StringComparison.Ordinal) || said.StartsWith("the sign", StringComparison.Ordinal))
		{
			string why = but >= 0 ? said.Substring(but + 6) : said;
			return new AutoSign(AutoState.Wrong, but >= 0 ? said.Substring(0, but) : "", TskWords.Cap(why));
		}
		return new AutoSign(AutoState.Signed, said == "Signed" ? "" : said, "Signed");
	}
}

// The facts of one row in words: nothing is advised that is not simply so.
internal static class AutoWords
{
	internal static string Day(DateTime t) => t == default ? "" : t.ToString(t.Year == DateTime.Now.Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture);

	// What a program of Windows is told to do: where that program itself lies says nothing.
	internal static string Told(AutoItem i)
	{
		int at = i.Host.Length > 0 ? i.Command.IndexOf(i.Host, StringComparison.OrdinalIgnoreCase) : -1;
		return at < 0 ? i.Command : i.Host + i.Command.Substring(at + i.Host.Length).Replace("\"", at > 0 && i.Command[0] == '"' ? "" : "\"");
	}

	internal static string Seconds(double s) => (s < 10.0 ? s.ToString("0.0", CultureInfo.InvariantCulture) : s.ToString("0", CultureInfo.InvariantCulture)) + " s";

	internal static List<string> Facts(AutoItem i, AutoSign sign)
	{
		List<string> all = new List<string>();
		if (i.Gone)
		{
			return all;
		}
		if (sign.State == AutoState.Gone)
		{
			all.Add(i.On ? "The file is gone. Windows looks for it all the same." : "The file is gone.");
		}
		else if (sign.State == AutoState.Not)
		{
			all.Add("Not signed: Windows cannot say who made it.");
		}
		else if (sign.State == AutoState.Wrong)
		{
			all.Add(sign.Says + ".");
		}
		if (i.Vague && i.Host == "svchost.exe")
		{
			all.Add("It runs inside svchost.exe of Windows. Which library it is there is not written down.");
		}
		else if (i.Vague)
		{
			all.Add(i.Host + " belongs to Windows and runs whatever it is told. What it is told here stands in the command line.");
		}
		else if (i.Host.Length > 0 && i.Host != "svchost.exe")
		{
			all.Add(i.Host + " of Windows runs it.");
		}
		if (i.Cost is AutoCost c)
		{
			all.Add("It took " + Seconds(c.Seconds) + " of the processor" + (c.Read > 1048576.0 ? " and read " + ActivityModel.Size(c.Read) : "") + " at the sign-in of " + Day(c.When) + ".");
		}
		if (i.Returned != default)
		{
			all.Add("It was switched off here on " + Day(i.Returned) + " and has come back by itself.");
		}
		if (i.Kept is { Out: true } k)
		{
			all.Add("It was switched off here on " + Day(k.When) + ". Its entry is kept here, and Windows does not know of it any more.");
		}
		else if (i.Kept is AutoKept flag)
		{
			all.Add("It was switched " + (i.On ? "on" : "off") + " here on " + Day(flag.When) + ".");
		}
		else if (i.Before)
		{
			all.Add("It was changed here.");
		}
		if (i.News)
		{
			all.Add("It is new since the saved state.");
		}
		if (i.Changed)
		{
			all.Add("Its command was another one in the saved state: " + (i.Was.Length > 0 ? i.Was : "nothing"));
		}
		return all;
	}

	// What stands in a file somebody keeps or sends.
	internal static readonly string[] Heads = { "Place", "On", "Name", "What it is", "Made by", "Signature", "File", "Command", "Starts", "For", "Where it is written", "Added or changed", "Seconds at sign-in" };

	internal static string[] Row(AutoItem i, AutoSign sign, AutoSays says) => new[]
	{
		AutoPlace.Of(i.Where).Name, i.Gone ? "gone" : i.On ? "yes" : "no", i.Name, What(i, says), sign.Who.Length > 0 ? sign.Who : says.Company, sign.Says, i.File, i.Command, i.Starts, i.Whom,
		i.Entry.Length > 0 ? i.Place + "  >  " + i.Entry : i.Place, i.When == default ? "" : i.When.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), i.Cost is AutoCost c ? c.Seconds.ToString("0.00", CultureInfo.InvariantCulture) : ""
	};

	internal static string What(AutoItem i, AutoSays says) => i.Where is AutoWhere.Tasks or AutoWhere.Services or AutoWhere.Wmi or AutoWhere.Instead && i.About.Length > 0 ? i.About : says.About.Length > 0 && !says.About.Equals(i.Name, StringComparison.OrdinalIgnoreCase) ? says.About : i.About.Length > 0 && !i.About.Equals(i.Name, StringComparison.OrdinalIgnoreCase) ? i.About : i.Starts;

	internal static string Table(IEnumerable<string[]> rows, bool csv)
	{
		string between = csv ? CultureInfo.CurrentCulture.TextInfo.ListSeparator : "\t";
		return string.Concat(new[] { Heads }.Concat(rows).Select(r => string.Join(between, r.Select(c => csv ? Sheet.Csv(c) : c.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' '))) + "\r\n"));
	}
}
