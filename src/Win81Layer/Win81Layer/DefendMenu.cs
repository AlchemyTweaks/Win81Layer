#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Win81Layer;

// The row of the file menus, its question, and what is said afterwards. It is only there while Microsoft Defender is the antivirus
// that works on this PC.
internal static class DefendMenu
{
	internal const string Leave = "Leave out of Defender's checks", Again = "Let Defender check it again";

	internal const int Sign = 0xE83D;

	private static string Name(string path) => Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path;

	private static string Quoted(string path) => "\"" + Name(path) + "\"";

	// For a menu that is kept: what the row says for this file or folder. False: no row.
	internal static bool Dress(MenuItem row, string path)
	{
		if (!Defend.Works)
		{
			return false;
		}
		string? by = Defend.By(path);
		string word = by == null ? Leave : DefendRules.Same(by, path) ? Again : "Let Defender check " + Short(by) + " again";
		if (row.Header as string != word)
		{
			row.Header = word;
		}
		return true;
	}

	// (a long name of a folder must not make the whole menu wide)
	private static string Short(string path)
	{
		string n = Name(path);
		return "\"" + (n.Length > 28 ? n.Substring(0, 26) + "\u2026" : n) + "\"";
	}

	internal static void Clicked(string path)
	{
		if (Defend.By(path) is { } by)
		{
			Again_(new[] { by });
		}
		else
		{
			Out(new[] { path });
		}
	}

	// Several at once: these, or the folder they lie in.
	internal static MenuItem? Many(IReadOnlyList<string> all)
	{
		if (!Defend.Works)
		{
			return null;
		}
		string[] by = all.Select(Defend.By).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
		if (by.Length > 0 && all.All(p => Defend.By(p) != null))
		{
			return by.Length == 1 && !all.Contains(by[0], StringComparer.OrdinalIgnoreCase)
				? TaskbarContextMenu.Leaf("Let Defender check " + Short(by[0]) + " again", Sign, () => Again_(by))
				: TaskbarContextMenu.Leaf("Let Defender check them again", Sign, () => Again_(by));
		}
		MenuItem sub = TaskbarContextMenu.Sub(Leave, Sign, TaskbarContextMenu.Leaf("These " + all.Count + " items", () => Out(all.ToArray())));
		string[] folders = all.Select(p => Path.GetDirectoryName(p.TrimEnd('\\')) ?? "").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
		if (folders.Length == 1 && folders[0].Length > 0)
		{
			sub.Items.Add(TaskbarContextMenu.Leaf("The whole folder " + Short(folders[0]), () => Out(new[] { folders[0] })));
		}
		return sub;
	}

	// ----- what happens

	internal static string Names(string[] paths)
	{
		const int most = 6;
		IEnumerable<string> names = paths.Take(paths.Length == most + 1 ? most + 1 : most).Select(p => "    " + Name(p) + (Directory.Exists(p) ? " and everything in it" : ""));
		return string.Join("\n", names) + (paths.Length > most + 1 ? "\n    and " + (paths.Length - most) + " more" : "");
	}

	internal static string Question(string[] paths, bool rights) => "Microsoft Defender will no longer look at this:\n\n" + Names(paths) + "\n\nA harmful file there would not be found, now or later. You can take this back at any time: with a right click, or in PC settings under Privacy & security, Defender." + (rights ? "" : "\n\nWindows asks for administrator rights next.");

	// (short enough for the narrow title of every style)
	internal const string Title = "Leave this unchecked?";

	// The tests answer in the place of the user.
	internal static Func<string, string, bool>? QaAsk;

	internal static Action<string, string>? QaTell;

	internal static void Tell(string title, string text)
	{
		if (QaTell != null)
		{
			QaTell(title, text);
			return;
		}
		AskWindow.Tell(title, text);
	}

	internal static void Out(string[] picked, Action? then = null)
	{
		// (the real places: a link must not lead past the rules, and Defender wants them)
		string[] paths = picked.Select(DefendRules.Real).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
		if (paths.Select(p => (Path: p, Why: DefendRules.Why(p, DefendPlaces.Here))).FirstOrDefault(x => x.Why != null) is { Why: { } why } no)
		{
			Tell("Defender goes on checking this", (paths.Length > 1 ? Name(no.Path) + ": " : "") + why);
			return;
		}
		bool yes = QaAsk?.Invoke(Title, Question(paths, Defend.HasRights)) ?? AskWindow.Ask(Title, Question(paths, Defend.HasRights), "Leave out");
		if (!yes)
		{
			then?.Invoke();
			return;
		}
		Defend.Change(add: true, paths, said =>
		{
			Said(add: true, paths, said);
			then?.Invoke();
		});
	}

	// Back to what is safer: no question before that.
	internal static void Again_(string[] paths, Action? then = null) => Defend.Change(add: false, paths, said =>
	{
		Said(add: false, paths, said);
		then?.Invoke();
	});

	internal static string Wrong(bool add, DefendSaid said) => said.Answer switch
	{
		DefendAnswer.NotWorking => "Microsoft Defender is not the antivirus that works on this PC now. Nothing was changed.",
		DefendAnswer.Refused => said.Why,
		DefendAnswer.NotAllowed => "Defender did not take it: its list is as it was. Its tamper protection or the rules of an organisation do not allow such a change from a program." + (said.Why.Length > 0 ? "\n\nDefender says: " + said.Why : "") + "\n\nBy hand it may still work: Windows Security, Virus & threat protection, Manage settings, Exclusions.",
		DefendAnswer.Unseen => "Defender does not show its list here, so nobody can say whether it took the change. Look in Windows Security, Virus & threat protection, Manage settings, Exclusions.",
		_ => "Defender gave no answer. Whether it took the change shows in Windows Security, Virus & threat protection, Manage settings, Exclusions." + (said.Why.Length > 0 ? "\n\n" + said.Why : "")
	};

	private static void Said(bool add, string[] paths, DefendSaid said)
	{
		if (said.Answer == DefendAnswer.Cancelled)
		{
			return;   // (the user has just said so to Windows)
		}
		if (said.Answer != DefendAnswer.Done)
		{
			Tell(add ? "Not left out" : "Not changed", Wrong(add, said));
			return;
		}
		if (QaTell != null)
		{
			QaTell("done", add ? "out" : "again");
			return;
		}
		Card(add, paths).Present();
	}

	internal static AskCard Card(bool add, string[] paths, StyleKind? kind = null, bool? glass = null)
	{
		TextBlock sign = new TextBlock { Text = ((char)Sign).ToString(), FontFamily = PcSettingsWindow.Glyphs, FontSize = 17.0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		AskCard card = new AskCard(sign, add ? "Left out of Defender's checks" : "Defender checks it again", paths.Length == 1 ? Name(paths[0]) : paths.Length + " items", 6.0, kind, glass);
		if (add)
		{
			card.Keys(("Undo", false, delegate
			{
				card.End();
				Again_(paths);
			}));
		}
		else
		{
			card.Keys();
		}
		return card;
	}
}
