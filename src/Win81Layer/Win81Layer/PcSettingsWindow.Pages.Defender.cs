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
			return pg.Done();
		}
		(string[] all, bool whole) = Defend.Known;
		string[] ours = Defend.Ours;
		pg.Header("Microsoft Defender");
		pg.Add(InfoRow("defender.state", "Working", "It is the antivirus of this PC"));
		pg.Header("The launcher");
		string? by = DefendRules.By(LauncherFolder, all);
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
		}, LauncherFolder + "\n\nDefender then finds nothing wrong with the launcher by mistake. But a harmful file that something else puts into this folder would not be found either.",
			secondary: by != null && !DefendRules.Same(by, LauncherFolder) ? "Left out with the folder above it: " + by : "No false alarms, but a harmful file in it would not be found");
		pg.Add(own);
		pg.Header("Left out of its checks");
		bool atSetup = Defend.BySetup;
		string[] others = all.OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase).ToArray();
		foreach (string path in others)
		{
			string place = path;
			bool mine = ours.Contains(path, StringComparer.OrdinalIgnoreCase);
			pg.Add(ButtonRow("defender.item:" + path.ToLowerInvariant(), "Check again", delegate { DefendMenu.Again_(new[] { place }, DefenderAgain); }, mine ? "Added here" : atSetup && DefendRules.Same(path, LauncherFolder) ? "Added at the installation" : "Added in Windows or by another program", path, Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path));
		}
		if (others.Length == 0)
		{
			pg.Add(InfoRow("defender.none", "", whole ? "Defender checks everything" : "Nothing was added here", "Nothing"));
		}
		if (!whole)
		{
			pg.Add(ButtonRow("defender.all", "Show all", delegate
			{
				Defend.ReadAll(answer =>
				{
					if (answer == DefendAnswer.Unseen)
					{
						ShowNote("Defender does not show its list here");
					}
					DefenderAgain();
				});
			}, "Windows shows the whole list only to an administrator"));
		}
		pg.Footnote("Files and folders are added with a right click on them. Every change is made by Defender itself and read back from it. Whatever is left out is not checked any more, so leave out only what you know.");
		return pg.Done();
	}

	private void DefenderAgain() => RefreshIfShowing("privacy/defender");
}
