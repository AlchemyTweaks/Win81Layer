#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

namespace Win81Layer;

// Why a program is left to Windows, once it has shown it: it rings, its bar moves, it asks something we cannot hand on.
internal enum NoticeTrait { Rings, Live, Answer }

// What is known about programs by their name: who always stays with Windows, whose very place a link opens.
internal static class NoticesKnown
{
	// Security, signing in, calls and alarms: a mistake of ours would cost too much. (* at the end: whatever follows.)
	private static readonly string[] Fixed =
	{
		"Windows.Defender*", "Windows.SystemToast.SecurityAndMaintenance", "Windows.SystemToast.SecurityCenter", "Windows.SystemToast.BdeUnlock", "Windows.SystemToast.BitLocker*",
		"Windows.SystemToast.HelloFace", "Windows.SystemToast.Calling*", "Windows.SystemToast.NfpDevicePairing", "Windows.ActionCenter.UrgentNotification",
		"Microsoft.BioEnrollment_*", "Microsoft.CredDialogHost_*", "Microsoft.SecHealthUI_*", "Microsoft.Windows.SecHealthUI_*", "Symantec.*",
		"Microsoft.WindowsAlarms_*", "Microsoft.YourPhone_*", "MSTeams_*", "MicrosoftTeams_*", "Microsoft.Teams*", "com.squirrel.Teams*", "zoom.us*", "ZoomVideo*", "5319275A.WhatsApp*", "com.squirrel.WhatsApp*"
	};

	internal static bool IsFixed(string program) => Fixed.Any(f => f.EndsWith('*') ? program.StartsWith(f[..^1], StringComparison.OrdinalIgnoreCase) : program.Equals(f, StringComparison.OrdinalIgnoreCase));

	// Windows makes these names up for the message of a tray icon.
	private const string Tray = "NotifyIconGeneratedAumid_";

	internal static string? TrayNumber(string program) => program.StartsWith(Tray, StringComparison.OrdinalIgnoreCase) && program.Length > Tray.Length ? program[Tray.Length..] : null;

	internal static string TrayName(string number) => Tray + number;

	internal static bool IsPackaged(string program) => program.IndexOf('!') > 0 && program.IndexOf('_') is > 0 and int at && at < program.IndexOf('!');

	internal static string Family(string program) => program.Split('!')[0];

	// The address of the very place, made only from what fits its pattern letter for letter. Null: there is none we know.
	internal static string? Link(string program, string group)
	{
		const string session = "session-local_";
		if (program.StartsWith("Claude_", StringComparison.OrdinalIgnoreCase) && IsPackaged(program) && group.StartsWith(session, StringComparison.Ordinal))
		{
			string id = group[session.Length..];
			if (id.Length == 36 && Guid.TryParseExact(id, "D", out _))
			{
				return "claude://code/continue?session=local_" + id;
			}
		}
		return null;
	}

	// An address in a notification that may be opened by a click: of a kind this PC has a program for, and none that is a file, a script or
	// a tool of Windows that takes orders.
	private static readonly HashSet<string> Never = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"file", "javascript", "vbscript", "jscript", "livescript", "data", "blob", "about", "res", "mk", "ms-its", "its", "mhtml", "shell", "search", "search-ms", "ms-msdt", "ms-officecmd", "ms-appinstaller", "ms-cxh", "ms-cxh-full", "ldap", "ldaps", "jar", "view-source", "local", "telnet", "tn3270", "rlogin", "ms-excel", "ms-word", "ms-powerpoint"
	};

	internal static bool MayOpen(string address, Func<string, bool> registered) => address.Length is > 3 and <= 8192 && !address.Any(static c => char.IsControl(c)) && address.IndexOf(':') is > 1 and int colon
		&& address[..colon] is string kind && char.IsAsciiLetter(kind[0]) && kind.All(static c => char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '.') && !Never.Contains(kind)
		&& Uri.TryCreate(address, UriKind.Absolute, out Uri? u) && !u.IsFile && !u.IsUnc && !Never.Contains(u.Scheme) && registered(kind);

	// --- what was learned about programs ("id=rings", one to a line) ---

	internal static Dictionary<string, NoticeTrait> Traits(string kept)
	{
		Dictionary<string, NoticeTrait> all = new Dictionary<string, NoticeTrait>(StringComparer.OrdinalIgnoreCase);
		foreach (string line in kept.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			int at = line.LastIndexOf('=');
			if (at > 0 && Enum.TryParse(line[(at + 1)..], ignoreCase: true, out NoticeTrait t) && Enum.IsDefined(t) && !char.IsAsciiDigit(line[^1]))
			{
				all[line[..at]] = t;
			}
		}
		return all;
	}

	internal static string Traits(IEnumerable<KeyValuePair<string, NoticeTrait>> all) => string.Join("\n", all.OrderBy(static t => t.Key, StringComparer.OrdinalIgnoreCase).Select(static t => t.Key + "=" + t.Value.ToString().ToLowerInvariant()));

	// What this one shows about its program. Live: a value of it is filled in from outside, so it will move.
	internal static NoticeTrait? Trait(Notice n, bool live)
	{
		if (n.Scenario is NoticeScenario.Call or NoticeScenario.Alarm || n.Rings)
		{
			return NoticeTrait.Rings;
		}
		if (live && n.Progress != null)
		{
			return NoticeTrait.Live;
		}
		return n.Kind == NoticeKind.Program && !n.Answers && (n.Buttons.Any(static b => b.Act is NoticeAct.Program or NoticeAct.Background) || n.Inputs.Count > 0) ? NoticeTrait.Answer : null;
	}
}
