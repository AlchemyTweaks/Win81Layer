#nullable enable

using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Win81Layer;

// "Built-in programs": the launcher's own small programs, each with a switch. Off means that Windows' own opens again, as if
// ours were not there.
public partial class PcSettingsWindow
{
	private ScrollViewer ProgramsPage()
	{
		Pg pg = new Pg(this, "programs");
		AppSettings s = SettingsStore.FastSnapshot;
		pg.Header("For every day");
		pg.Add(UseRow("programs.notes", s.OwnNotes, (x, v) => x.OwnNotes = v, "text"));
		pg.Add(UseRow("programs.photos", s.OwnPhotos, (x, v) => x.OwnPhotos = v, "picture"));
		pg.Add(UseRow("programs.play", s.OwnPlayer, (x, v) => x.OwnPlayer = v, "music and film"));
		pg.Add(ToggleRow("programs.calc", s.OwnCalc, delegate(bool v) { HubSettings.Update(x => x.OwnCalc = v); OwnOutside.Follow(); }, secondary: "Calculates while you type, with what you calculated before at the side"));
		pg.Header("For the PC");
		pg.Add(ToggleRow("programs.run", s.OwnRun, delegate(bool v)
		{
			HubSettings.Update(x => x.OwnRun = v);
			(Application.Current as App)?.ApplyRunKeys();
			RebuildCurrentPage();
		}, "Knows programs, folders, addresses, settings pages and the small tools of Windows, and shows what fits while you type. If the launcher does not answer, Windows' own opens.",
			secondary: s.OwnRun ? "Win+R, search and the menus open ours" : "Win+R opens Windows' own"));
		pg.Add(ToggleRow("programs.about", s.OwnAbout, delegate(bool v)
		{
			HubSettings.Update(x => x.OwnAbout = v);
			RebuildCurrentPage();
		}, secondary: "What winver shows, in the look of the launcher. Windows' own is one click away in it"));
		pg.Add(ButtonRow("programs.activity", "Open", delegate { ActivityWindow.Show(); }, "Simple or advanced: what runs and what it takes, services, drivers, connections"));
		pg.Add(ToolRow("programs.seek", "seek", "Everything", () => SeekWindow.Open(), "Every file of this PC by its name, while you type. Switched on, it also opens in place of Everything"));
		pg.Header("Ask an assistant");
		AskView.Service? who = AskWho.Of(s.AskWho);
		pg.Add(ChoiceRow("programs.ask", AskWho.All.Select(a => a.Name).Prepend("Nobody").ToArray(), who == null ? 0 : Array.IndexOf(AskWho.All, who) + 1, delegate(int i)
		{
			HubSettings.Update(x => x.AskWho = i <= 0 ? "" : AskWho.All[i - 1].Id);
			RebuildCurrentPage();
		}, "One row in the menu of a file, a picture or picked words. You see what goes along and can type a question; then a new chat opens, or it waits on the clipboard for Ctrl+V. The launcher sends nothing by itself and needs no account or key.",
			secondary: who == null ? "Adds one row to the right click" : "\"Ask " + who.Name + "\" on the right click"));
		if (who != null && AskDesk.Here.HasApp(who))
		{
			pg.Add(ToggleRow("programs.askapp", s.AskInApp, delegate(bool v) { HubSettings.Update(x => x.AskInApp = v); }, secondary: "Otherwise the chat opens in your browser"));
		}
		pg.Add(ShowDrill());
		pg.Header("Advanced");
		pg.Add(ToolRow("programs.reg", "reg", "regedit", () => RegWindow.Open(), "Search in seconds, favourites, comparing with a file, and every change can be put back"));
		pg.Add(ToolRow("programs.pol", "pol", "gpedit.msc", () => PolWindow.Open(), "All policies of Windows with a search, what each one writes, and a way back"));
		pg.Add(ToolRow("programs.svc", "svc", "services.msc", () => SvcWindow.Open(), "What each service does, what needs it, and how it starts, with a way back"));
		pg.Add(ToolRow("programs.tsk", "tsk", "taskschd.msc", () => TskWindow.Open(), "What Windows and programs start by themselves, when and why, in one list"));
		pg.Footnote("Switched on, they open in place of Windows' own from Run, search, Start and the desktop. Nothing of them runs while they are closed.");
		pg.Header("Outside the launcher");
		FrameworkElement choose = ButtonRow("programs.kinds", "Choose...", OwnOutside.ChooseInWindows, "Puts Notes, Photos and Player in Windows' list and opens it", "You choose there, for each kind of file. With a new name in its list, Windows also asks once when a file of such a kind is opened the next time.");
		choose.IsEnabled = s.OwnOutside;
		pg.Add(ToggleRow("programs.outside", s.OwnOutside, delegate(bool v)
		{
			HubSettings.Update(x => x.OwnOutside = v);
			OwnOutside.Follow();
			choose.IsEnabled = v;
		}, "Switched off, or when the launcher is closed, texts open in Notepad again, pictures and films in another program of this PC.",
			secondary: "\"Edit\" in the menus of Windows, and the calculator key"));
		FrameworkElement? every = null;
		every = ToggleRow("programs.notepad", s.OwnNotepad && OwnNotepad.IsSet, delegate(bool v)
		{
			every!.IsEnabled = false;
			OwnNotepad.Set(v, good =>
			{
				OwnOutside.Follow();
				RebuildCurrentPage();
				if (!good && v && OwnNotepad.Stands() != null)
				{
					Logger.Log("In the place of Notepad stands another editor: " + OwnNotepad.Stands());
				}
			});
		}, "One entry for the whole PC, written once; switched off, it is gone again. Without the launcher, Windows' own Notepad opens. Switch it off before the folder of the launcher is deleted by hand.",
			secondary: OwnNotepad.Stands() is string line && !OwnNotepad.IsSet ? "Another editor stands there: " + System.IO.Path.GetFileName(line.Split('"') is { Length: > 1 } q ? q[1] : line) : "A program that starts notepad.exe gets Notes");
		every.IsEnabled = s.OwnNotes != OwnUse.Off && (OwnNotepad.Stands() == null || OwnNotepad.IsSet);
		pg.Add(every);
		pg.Add(choose);
		return pg.Done();
	}

	// A tool for the PC: opened here, and whether it stands in for the one of Windows.
	private FrameworkElement ToolRow(string id, string tool, string instead, Action open, string what)
	{
		FrameworkElement row = ToggleRow(id, OwnApps.ToolOn(SettingsStore.FastSnapshot, tool), delegate(bool v) { HubSettings.Update(x => OwnApps.SetTool(x, tool, v)); }, secondary: what);
		if (row is Grid g)
		{
			Button b = HubButton("Open", open);
			AutomationProperties.SetName(b, "Open " + HubCatalog.Title(id));
			b.VerticalAlignment = VerticalAlignment.Center;
			StackPanel both = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
			both.Children.Add(b);
			Grid.SetColumn(both, 1);
			// (Windows 7 has its box before the words; there the button stands alone)
			if (g.Children.OfType<FrameworkElement>().FirstOrDefault(e => Grid.GetColumn(e) == 1) is { } on)
			{
				g.Children.Remove(on);
				on.ToolTip = "In place of " + instead;
				b.Margin = new Thickness(0.0, 0.0, 12.0, 0.0);
				both.Children.Add(on);
			}
			g.Children.Add(both);
		}
		return row;
	}

	private static readonly string[] Uses = { "Off", "In place of Windows' own", "For every file it can show" };

	// (what somebody chose for a kind of file, a player or an editor, keeps it unless the last one is chosen)
	private FrameworkElement UseRow(string id, OwnUse now, Action<AppSettings, OwnUse> set, string what) =>
		ChoiceRow(id, Uses, (int)now, delegate(int i) { HubSettings.Update(x => set(x, (OwnUse)i)); OwnOutside.Follow(); }, "In place of Windows' own: a program you have chosen yourself for a kind of file keeps it. This counts for what you open from the desktop, the launcher's file windows, search and Start.", secondary: "Opens " + what + " files", width: 220.0);
}
