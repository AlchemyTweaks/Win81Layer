#nullable enable

using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Win81Layer;

// "Files": whether folders open in the launcher's own windows, how those look, and how folders show in them.
public partial class PcSettingsWindow
{
	private static readonly (string? Id, string Name)[] FileBeginnings = { (null, "As Windows is set"), ("computer", "This PC"), ("desktop", "Desktop"), ("documents", "Documents"), ("downloads", "Downloads") };

	private static readonly (FileView? View, string Name)[] FileViews = { (null, "Not chosen"), (FileView.Details, "List with details"), (FileView.Icons, "Icons"), (FileView.Tiles, "Tiles"), (FileView.Columns, "Columns") };

	private ScrollViewer FilesPage()
	{
		Pg pg = new Pg(this, "files");
		AppSettings s = SettingsStore.FastSnapshot;
		void Dim(FrameworkElement row)
		{
			row.IsEnabled = s.OwnFiles;
			row.Opacity = s.OwnFiles ? 1.0 : 0.5;
			pg.Add(row);
		}
		pg.Header("Windows");
		pg.Add(ToggleRow("files.on", s.OwnFiles, delegate(bool v)
		{
			HubSettings.Update(x => x.OwnFiles = v);
			FilesOnly.Follow();
			RebuildCurrentPage();
		}, "Win+E, the File Explorer button, folders in Start and search, and Show in folder. File Explorer itself stays as it is: switch this off and everything opens there again.",
			secondary: s.OwnFiles ? "With tabs, instant search and a look inside with the space bar" : "Folders open in Windows' own File Explorer"));
		Dim(ToggleRow("files.only", s.FilesOnly, delegate(bool v)
		{
			HubSettings.Update(x => x.FilesOnly = v);
			FilesOnly.Follow();
			RebuildCurrentPage();
		}, "Windows is told, for this user only, which program opens a folder. It is taken back when this is switched off and whenever the launcher ends.",
			secondary: s.FilesOnly ? "A double click on a folder, This PC or the bin opens here too" : "They open in Windows' own File Explorer"));
		Dim(ToggleRow("files.pick", s.OwnPicker, delegate(bool v)
		{
			HubSettings.Update(x => x.OwnPicker = v);
			Picker.Follow();
			RebuildCurrentPage();
		}, "Windows' own dialog stays behind ours and does the work, it is only not seen. One that has more in it than files, or belongs to a program with more rights, is left as it is. A click on \u201CWindows' window\u201D brings it back at any time.",
			secondary: s.OwnPicker ? "When a program asks for a file, a folder or a name to save under" : "Programs show Windows' own Open and Save dialogs"));
		FrameworkElement leave = ButtonRow("files.pickleave", "Choose...", PickLeaveMenu, "For a program that should show Windows' own");
		Dim(leave);
		leave.IsEnabled = s.OwnFiles && s.OwnPicker;
		string[] ids = FilesLook.Choices.Select(c => c.Id).ToArray();
		Dim(ChoiceRow("files.style", FilesLook.Choices.Select(c => c.Name).ToArray(), Math.Max(0, Array.IndexOf(ids, s.FilesStyle ?? "")), delegate(int i)
		{
			HubSettings.Update(x => x.FilesStyle = ids[i]);
			FilesOnly.Follow();
			FilesWindow.Restyle();
			RebuildCurrentPage();
		}, secondary: s.OwnFiles && !FileBrowser.Wanted(s) ? "With the Native look Windows' own opens, until a style is chosen here" : "Now: " + FilesLook.Choices.First(c => c.Id == FilesLook.Wanted(s) switch { StyleKind.Mac => "mac", StyleKind.Windows81 => "windows81", StyleKind.Windows7 => "windows7", _ => "windows11" }).Name, width: 200.0));
		Dim(ChoiceRow("files.begin", FileBeginnings.Select(b => b.Name).ToArray(), Math.Max(0, Array.FindIndex(FileBeginnings, b => b.Id == FilesKept.Get("begin"))), delegate(int i) { FilesKept.Set("begin", FileBeginnings[i].Id); }, width: 200.0));
		bool always = FilesLook.Wanted(s) == StyleKind.Windows11;
		Dim(ChoiceRow("files.tabs", new[] { "Always there", "From the second one on" }, always || FilesKept.Get("tabs") != "0" ? 0 : 1, delegate(int i)
		{
			FilesKept.Set("tabs", i == 1 ? "0" : null);
			FilesWindow.Restyle();
			RebuildCurrentPage();
		}, secondary: always ? "The style of Windows 11 always shows it" : "The + or Ctrl+T opens a tab, Ctrl+N a window. A tab drawn out of its row becomes a window.", width: 200.0));
		Dim(ChoiceRow("files.elsewhere", new[] { "As a tab", "In a new window" }, FilesKept.Get("elsewhere") == "window" ? 1 : 0, delegate(int i) { FilesKept.Set("elsewhere", i == 1 ? "window" : null); },
			"A tab comes into the window that was used last. A folder that is open already is shown where it is.", width: 200.0));
		Dim(ToggleRow("files.way", FileWay.Plainly, delegate(bool v)
		{
			FilesKept.Set("way", v ? "text" : null);
			FilesWindow.Restyle();
		}, secondary: "C:\\Users\\... instead of names with arrows. Either way one click copies it."));
		Dim(SegmentedRow("files.signs", new[] { "Symbols", "Pictures" }, s.FilesSideSigns == "Pictures" ? 1 : 0, delegate(int i)
		{
			HubSettings.Update(x => x.FilesSideSigns = i == 1 ? "Pictures" : "Signs");
			FilesWindow.Restyle();
		}, "Symbols as in the Finder, or the small pictures of the folders and drives themselves."));
		Dim(ButtonRow("files.open", "Open", delegate { FilesWindow.Open(null); }));

		pg.Header("Folders");
		FileManner? all = FilesKept.Get("view") is string kept ? FileManner.Of(kept) : null;
		Dim(ChoiceRow("files.view", FileViews.Select(v => v.Name).ToArray(), Math.Max(0, Array.FindIndex(FileViews, v => v.View == all?.View)), delegate(int i)
		{
			if (FileViews[i].View is FileView view)
			{
				FilesKept.Everywhere((all ?? new FileManner(view, 64, FileSort.Name, false, FileGroup.None)) with { View = view });
			}
			else
			{
				FilesKept.Set("view", null);
			}
			FilesWindow.Remanner();
			RebuildCurrentPage();
		}, FilesKept.Each ? "By their kind: pictures and videos as large pictures, downloads with the newest first, everything else in the manner of the style." : "Choosing a view inside a window changes it here as well.", width: 200.0));
		Dim(ToggleRow("files.same", !FilesKept.Each, delegate(bool v)
		{
			FilesKept.Set("each", v ? null : "1");
			FilesWindow.Remanner();
			RebuildCurrentPage();
		}, secondary: FilesKept.Each ? "Each folder keeps the view it is given" : "A view that is chosen in one folder shows in all of them. The order stays with each folder."));
		Dim(ToggleRow("files.close", FilesKept.Get("close") == "1", delegate(bool v)
		{
			FilesKept.Set("close", v ? "1" : null);
			FilesWindow.Restyle();
		}));
		(bool hidden, _, bool ends) = FileReader.Windows();
		Dim(ToggleRow("files.first", FilesKept.Get("mixed") != "1", delegate(bool v) { FilesKept.Set("mixed", v ? null : "1"); FilesWindow.Remanner(); }));
		Dim(ToggleRow("files.ends", FilesKept.Get("ends") is string n ? n == "1" : !ends, delegate(bool v) { FilesKept.Set("ends", v ? "1" : "0"); FilesWindow.Remanner(); }, secondary: "The letters after the last dot, such as .txt and .jpg"));
		Dim(ToggleRow("files.hidden", FilesKept.Get("hidden") is string h ? h == "1" : hidden, delegate(bool v) { FilesKept.Set("hidden", v ? "1" : "0"); FilesWindow.Remanner(); }));
		int own = FilesKept.Folders;
		FrameworkElement forget = ButtonRow("files.forget", "Forget", delegate
		{
			FilesKept.Forget();
			FilesWindow.Remanner();
			RebuildCurrentPage();
		}, (own == 0 ? "No folder has" : own == 1 ? "One folder has" : own + " folders have") + (FilesKept.Each ? " a view of " : " an order of ") + (own > 1 ? "their own" : "its own"));
		Dim(forget);
		if (own == 0)
		{
			(forget.IsEnabled, forget.Opacity) = (false, 0.5);
		}

		pg.Header("Windows' File Explorer");
		pg.Add(ButtonRow("files.native", "Open", delegate { FileBrowser.InWindows(FilePlace.Computer, null); }, "It stays as it is, whatever is chosen above"));
		pg.Add(ButtonRow("files.options", "Open", delegate { TaskbarContextMenu.LaunchWith("control.exe", "folders"); }, "Endings of names, hidden files and what it opens to"));
		return pg.Done();
	}
}
