#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Win81Layer;

// "Defender": what Microsoft Defender leaves out on this PC, and the launcher's own folder.
public partial class PcSettingsWindow
{
	private bool _defenderSeen;

	// The folder this launcher runs from, and nothing else.
	internal static string LauncherFolder => AppContext.BaseDirectory.TrimEnd('\\');

	private static string? _launcherPlace;

	// Where that really is, when a part of the way there is a link: Defender's list has this one.
	internal static string LauncherPlace => _launcherPlace ??= DefendRules.Real(LauncherFolder);

	private ScrollViewer DefenderPage()
	{
		Pg pg = new Pg(this, "privacy/defender");
		if (!_defenderSeen)
		{
			// (asked once for every visit of the window; the page is there at once and fills in)
			_defenderSeen = true;
			Defend.Look(DefenderAgain, anew: true);
		}
		if (!Defend.Asked)
		{
			pg.Header("Microsoft Defender");
			pg.Add(InfoRow("defender.state", "", "One moment: Defender is asked"));
			return pg.Done();
		}
		if (!Defend.Works)
		{
			pg.Header("Microsoft Defender");
			pg.Add(InfoRow("defender.state", "Not in use", "Another antivirus works on this PC, or Defender's guard is off"));
			pg.Header("The launcher");
			pg.Add(ButtonRow("defender.launcher", "Copy path", delegate { FileShell.CopyText(LauncherFolder); ShowNote("The path is on the clipboard"); }, "If your antivirus complains, allow this folder there",
				LauncherFolder + "\n\nA harmful file put into a folder that is allowed there would not be found."));
			// (Defender keeps its list while it rests, and goes by it again as soon as it works)
			string[] rest = Defend.Ours.Concat(Defend.Maybe).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
			if (rest.Length > 0)
			{
				pg.Header("Left out of its checks");
				foreach (string path in rest)
				{
					pg.Add(Item(path, "Counts again when Defender works again"));
				}
			}
			return pg.Done();
		}
		(string[] all, bool whole) = Defend.Known;
		(string[] ours, string[] maybe) = (Defend.Ours, Defend.Maybe);
		pg.Header("Microsoft Defender");
		pg.Add(InfoRow("defender.state", "Working", "It is the antivirus of this PC"));
		pg.Header("The launcher");
		string? by = DefendRules.By(LauncherFolder, all) ?? DefendRules.By(LauncherPlace, all);
		FrameworkElement? own = null;
		own = ToggleRow("defender.launcher", by != null, delegate(bool on)
		{
			own!.IsEnabled = false;
			if (on)
			{
				DefendMenu.Out(new[] { LauncherFolder }, DefenderAgain);
			}
			else
			{
				DefendMenu.Again_(new[] { by ?? LauncherFolder }, DefenderAgain);
			}
		}, LauncherFolder + "\n\nDefender then finds nothing wrong with the launcher by mistake. But a harmful file that something else puts into this folder would not be found either." + (Defend.HasRights ? "" : " The launcher starts from there with administrator rights, so a harmful program that gets in unseen would have them too."),
			secondary: by != null && !DefendRules.Same(by, LauncherFolder) && !DefendRules.Same(by, LauncherPlace) ? "Left out with the folder above it: " + by : "No false alarms, but a harmful file in it would not be found");
		pg.Add(own);
		pg.Header("Left out of its checks");
		bool atSetup = Defend.BySetup;
		string[] others = (whole ? all : all.Concat(maybe).Distinct(StringComparer.OrdinalIgnoreCase)).OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase).ToArray();
		foreach (string path in others)
		{
			pg.Add(Item(path, ours.Contains(path, StringComparer.OrdinalIgnoreCase) ? "Added here" : maybe.Contains(path, StringComparer.OrdinalIgnoreCase) ? "Perhaps added here: Defender gave no clear answer" : atSetup && DefendRules.Same(path, LauncherFolder) ? "Added at the installation" : "Added in Windows or by another program"));
		}
		if (others.Length == 0)
		{
			pg.Add(InfoRow("defender.none", "", whole ? "Defender checks everything" : "Nothing was added here", "Nothing"));
		}
		if (!whole || !Defend.HasRights)
		{
			pg.Add(ButtonRow("defender.all", whole ? "Read again" : "Show all", delegate
			{
				Defend.ReadAll(answer =>
				{
					if (answer is DefendAnswer.Unseen or DefendAnswer.Silent)
					{
						ShowNote(answer == DefendAnswer.Unseen ? "Defender does not show its list here" : "Defender gave no answer");
					}
					DefenderAgain();
				});
			}, "Windows shows the whole list only to an administrator"));
		}
		pg.Footnote("Files and folders are added with a right click on them. Every change is made by Defender itself and read back from it. Whatever is left out is not checked any more, so leave out only what you know.");
		return pg.Done();
	}

	private FrameworkElement Item(string path, string how) => ButtonRow("defender.item:" + path.ToLowerInvariant(), "Check again", delegate { DefendMenu.Again_(new[] { path }, DefenderAgain); }, how, path, Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path);

	private void DefenderAgain() => RefreshIfShowing("privacy/defender");
}
