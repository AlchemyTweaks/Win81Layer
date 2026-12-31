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

	private static readonly (FileView? View, string Name)[] FileViews = { (null, "By their kind"), (FileView.Details, "List with details"), (FileView.Icons, "Icons"), (FileView.Tiles, "Tiles"), (FileView.Columns, "Columns") };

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
			RebuildCurrentPage();
		}, "Win+E, the File Explorer button, folders in Start and search, and Show in folder. Folders that are opened from the desktop or from other programs stay with Windows, and so does File Explorer itself: nothing of it is changed.",
			secondary: s.OwnFiles ? "With tabs, instant search and a look inside with the space bar" : "Folders open in Windows' own File Explorer"));
		string[] ids = FilesLook.Choices.Select(c => c.Id).ToArray();
		Dim(ChoiceRow("files.style", FilesLook.Choices.Select(c => c.Name).ToArray(), Math.Max(0, Array.IndexOf(ids, s.FilesStyle ?? "")), delegate(int i)
		{
			HubSettings.Update(x => x.FilesStyle = ids[i]);
			FilesWindow.Restyle();
			RebuildCurrentPage();
		}, secondary: s.OwnFiles && !FileBrowser.Wanted(s) ? "With the Native look Windows' own opens, until a style is chosen here" : "Now: " + FilesLook.Choices.First(c => c.Id == FilesLook.Wanted(s) switch { StyleKind.Mac => "mac", StyleKind.Windows81 => "windows81", StyleKind.Windows7 => "windows7", _ => "windows11" }).Name, width: 200.0));
		Dim(ChoiceRow("files.begin", FileBeginnings.Select(b => b.Name).ToArray(), Math.Max(0, Array.FindIndex(FileBeginnings, b => b.Id == FilesKept.Get("begin"))), delegate(int i) { FilesKept.Set("begin", FileBeginnings[i].Id); }, width: 200.0));
		Dim(ButtonRow("files.open", "Open", delegate { FilesWindow.Open(null); }));

		pg.Header("Folders");
		FileManner? all = FilesKept.Get("view") is string kept ? FileManner.Of(kept) : null;
		Dim(ChoiceRow("files.view", FileViews.Select(v => v.Name).ToArray(), Math.Max(0, Array.FindIndex(FileViews, v => v.View == all?.View)), delegate(int i)
		{
			if (FileViews[i].View is FileView view)
			{
				FilesKept.Everywhere(new FileManner(view, 64, FileSort.Name, false, FileGroup.None));
			}
			else
			{
				FilesKept.Set("view", null);
			}
			FilesWindow.Remanner();
		}, "Pictures and videos as large pictures, downloads with the newest first, everything else in the manner of the style. Each folder keeps what is changed in it.", width: 200.0));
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
		}, own == 0 ? "No folder has a view of its own" : own == 1 ? "One folder has a view of its own" : own + " folders have a view of their own");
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
