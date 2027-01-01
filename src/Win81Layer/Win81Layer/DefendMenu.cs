#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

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
		string?[] each = all.Select(Defend.By).ToArray();
		string[] by = each.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
		if (by.Length > 0 && !each.Contains(null))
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

	internal static string Question(string[] paths, bool rights) => "Microsoft Defender will no longer look at this:\n\n" + Names(paths) + "\n\nA harmful file there would not be found, now or later." + (Starts(paths, rights) ? " The launcher starts from there with administrator rights: a harmful program that gets in unseen would have them too." : "") + " You can take this back at any time: with a right click, or in PC settings under Privacy & security, Defender." + (rights ? "" : "\n\nWindows asks for administrator rights next.");

	// Where Windows asks before it gives administrator rights, the folder of the launcher is a way around that question: every program
	// can write into it, and its programs are started with them. Then it is said, and the answer that is ready is no.
	internal static bool Starts(string[] paths, bool rights) => !rights && paths.Any(p => DefendRules.In(PcSettingsWindow.LauncherPlace, p) || DefendRules.In(p, PcSettingsWindow.LauncherPlace));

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
		// (the real places: a link must not lead past the rules, and Defender wants them. Not on this thread: a disk may sleep)
		Dispatcher ui = Dispatcher.CurrentDispatcher;
		Task.Run(delegate
		{
			string? Why(string[] of, Func<string, bool>? mounted) => of.Select(p => (Path: p, Why: DefendRules.Why(p, DefendPlaces.Here, mounted: mounted))).FirstOrDefault(x => x.Why != null) is { Why: { } why } no ? (of.Length > 1 ? Name(no.Path) + ": " : "") + why : null;
			string? no = Why(picked, _ => false);
			string[] paths = no != null ? picked : picked.Select(DefendRules.Real).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
			no ??= Why(paths, null);
			ui.BeginInvoke((Action)(() => Out(paths, no, then)));
		});
	}

	private static void Out(string[] paths, string? no, Action? then)
	{
		if (no != null)
		{
			Tell("Defender goes on checking this", no);
			then?.Invoke();
			return;
		}
		bool rights = Defend.HasRights;
		bool yes = QaAsk?.Invoke(Title, Question(paths, rights)) ?? AskWindow.Ask(Title, Question(paths, rights), "Leave out", careful: Starts(paths, rights));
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

	// What was asked for in vain and is in the list all the same.
	private static string[] Stayed(bool add, string[] paths, DefendSaid said) => add && said.List is { } list ? New(paths, said).Where(p => list.Contains(p, StringComparer.OrdinalIgnoreCase)).ToArray() : Array.Empty<string>();

	// Of these what was not left out before already.
	private static string[] New(string[] paths, DefendSaid said) => paths.Where(p => said.Had?.Contains(p, StringComparer.OrdinalIgnoreCase) != true).ToArray();

	// What "Undo" takes back: only what came with this change. Nothing when nobody knows what there was before.
	internal static string[] Undo(string[] paths, DefendSaid said) => said.Heard ? New(paths, said) : Array.Empty<string>();

	internal static string Wrong(bool add, string[] paths, DefendSaid said) => said.Answer switch
	{
		DefendAnswer.NotWorking => "Microsoft Defender is not the antivirus that works on this PC now. Nothing was changed.",
		DefendAnswer.Refused => said.Why.Length > 0 ? said.Why : "This is a place that Defender has to go on checking.",
		DefendAnswer.NotAllowed when Stayed(add, paths, said) is { Length: > 0 } stayed => "Defender took only a part of it and did not let that go again. This is left out now:\n\n" + Names(stayed) + "\n\nYou can take it back in PC settings under Privacy & security, Defender.",
		DefendAnswer.NotAllowed => "Defender did not take it" + (said.List != null ? ": its list is as it was" : "") + ". Its tamper protection or the rules of an organisation do not allow such a change from a program." + (said.Why.Length > 0 ? "\n\nDefender says: " + said.Why : "") + "\n\nBy hand it may still work: Windows Security, Virus & threat protection, Manage settings, Exclusions.",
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
			Tell(add ? "Not left out" : "Not changed", Wrong(add, paths, said));
			return;
		}
		if (QaTell != null)
		{
			QaTell("done", add ? "out" : "again");
			return;
		}
		Card(add, paths, said).Present();
	}

	internal static AskCard Card(bool add, string[] paths, DefendSaid said, StyleKind? kind = null, bool? glass = null)
	{
		string[] undo = add ? Undo(paths, said) : Array.Empty<string>();
		bool before = add && said.Heard && undo.Length == 0;
		string[] named = undo.Length > 0 ? undo : paths;
		TextBlock sign = new TextBlock { Text = ((char)Sign).ToString(), FontFamily = PcSettingsWindow.Glyphs, FontSize = 17.0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		AskCard card = new AskCard(sign, before ? "It was left out already" : add ? "Left out of Defender's checks" : "Defender checks it again", (named.Length == 1 ? Name(named[0]) : named.Length + " items") + (add && !said.Heard ? "\nWhat was left out before could not be read. To take it back: PC settings, Defender." : ""), 6.0, kind, glass);
		if (undo.Length > 0)
		{
			card.Keys(("Undo", false, delegate
			{
				card.End();
				Again_(undo);
			}));
		}
		else
		{
			card.Keys();
		}
		return card;
	}
}
