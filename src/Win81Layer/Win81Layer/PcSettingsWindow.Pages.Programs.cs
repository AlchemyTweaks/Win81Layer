#nullable enable

using System;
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
		pg.Add(ToggleRow("programs.calc", s.OwnCalc, delegate(bool v) { HubSettings.Update(x => x.OwnCalc = v); }, secondary: "Calculates while you type, with what you calculated before at the side"));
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
		pg.Header("Advanced");
		pg.Add(ToolRow("programs.reg", "reg", "regedit", () => RegWindow.Open(), "Search in seconds, favourites, comparing with a file, and every change can be put back"));
		pg.Add(ToolRow("programs.pol", "pol", "gpedit.msc", () => PolWindow.Open(), "All policies of Windows with a search, what each one writes, and a way back"));
		pg.Footnote("Switched on, they open in place of Windows' own from Run, search, Start and the desktop. Nothing of them runs while they are closed.");
		pg.Header("When it was not the launcher that was asked");
		FrameworkElement choose = ButtonRow("programs.kinds", "Choose...", OwnOutside.ChooseInWindows, "Notes, Photos and Player are then in Windows' own list, where you choose what opens a kind of file");
		choose.IsEnabled = s.OwnOutside;
		pg.Add(ToggleRow("programs.outside", s.OwnOutside, delegate(bool v)
		{
			HubSettings.Update(x => x.OwnOutside = v);
			OwnOutside.Follow();
			choose.IsEnabled = v;
		}, "Switched off, or when the launcher is closed, everything opens in Windows' own again. A program that starts notepad.exe by its name always gets Windows' own.",
			secondary: "\"Edit\" in the menus of Windows, the calculator key, and Windows' list of default programs"));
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
			b.Margin = new Thickness(0.0, 0.0, 12.0, 0.0);
			b.VerticalAlignment = VerticalAlignment.Center;
			// (its column stands before the one of the switch)
			g.ColumnDefinitions.Insert(1, new ColumnDefinition { Width = GridLength.Auto });
			foreach (UIElement e in g.Children)
			{
				if (Grid.GetColumn(e) > 0)
				{
					Grid.SetColumn(e, 2);
					(e as FrameworkElement)!.ToolTip = "In place of " + instead;
				}
			}
			Grid.SetColumn(b, 1);
			g.Children.Add(b);
		}
		return row;
	}

	private static readonly string[] Uses = { "Off", "In place of Windows' own", "For every file it can show" };

	// (what somebody chose for a kind of file, a player or an editor, keeps it unless the last one is chosen)
	private FrameworkElement UseRow(string id, OwnUse now, Action<AppSettings, OwnUse> set, string what) =>
		ChoiceRow(id, Uses, (int)now, delegate(int i) { HubSettings.Update(x => set(x, (OwnUse)i)); }, "In place of Windows' own: a program you have chosen yourself for a kind of file keeps it. This counts for what you open from the desktop, the launcher's file windows, search and Start.", secondary: "Opens " + what + " files", width: 220.0);
}
