#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Win81Layer;

// The checks of --contextmenutest for the user's own changes (mods), the Open with choices and the usage suggestions.
// Everything is read from a folder made for the test; nothing is started.
internal static class ModsDiagnostics
{
	internal static List<string> Run(string directory)
	{
		List<string> lines = new List<string>();
		void Check(string name, bool ok, string detail = "") => lines.Add((ok ? "PASS " : "FAIL ") + name + (detail.Length > 0 ? " " + detail : string.Empty));
		string folder = Path.Combine(directory, "mods-test");
		string menus = Path.Combine(folder, "menus.json");
		int stamp = 0;
		void WriteMenus(string text)
		{
			File.WriteAllText(menus, text);
			File.SetLastWriteTimeUtc(menus, new DateTime(2026, 1, 1, 0, 0, ++stamp, DateTimeKind.Utc));
		}
		static List<string> Shown(ItemsControl menu) => menu.Items.OfType<MenuItem>().Where(m => m.Visibility == Visibility.Visible).Select(m => m.Header as string ?? string.Empty).ToList();
		static void Open(ContextMenu menu) => menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent, menu));
		try
		{
			if (Directory.Exists(folder))
			{
				Directory.Delete(folder, recursive: true);
			}
			Mods.WriteExamples(folder);
			Mods.TestFolder = folder;
			Check("mods-example-changes-nothing", Mods.Menus().Add.Count == 0 && Mods.Menus().Hide.Count == 0 && Mods.ReadColors(folder).Count == 0);
			File.Copy(Path.Combine(folder, "theme example.json"), Path.Combine(folder, "theme.json"));
			Check("mods-example-theme-is-the-normal-look", Mods.ReadColors(folder) is { Count: 16 } c && c["popup"] == DarkRestPalette.PopupColor && c["accent"] == DarkRestPalette.AccentColor && c["text"] == DarkRestPalette.InkColor);
			File.WriteAllText(Path.Combine(folder, "theme.json"), "{ \"accent\": \"#123456\", \"text\": \"nonsense\", \"panel\": 5 }");
			Check("mods-bad-colours-are-skipped", Mods.ReadColors(folder) is { Count: 1 } one && one["accent"] == System.Windows.Media.Color.FromRgb(0x12, 0x34, 0x56));

			WriteMenus("{ \"hide\": [\"refresh\", \"Sort by\", \"Name\"], \"add\": [ {\"menu\":\"desktop\",\"name\":\"My tool\",\"run\":\"notepad.exe\"}, {\"menu\":\"file\",\"name\":\"Text only\",\"run\":\"notepad.exe\",\"args\":\"\\\"{path}\\\"\",\"types\":[\"txt\"]} ] }");
			ContextMenu desktop = DesktopContextMenu.Build();
			List<string> rows = Shown(desktop);
			Check("mods-hide-and-add-desktop", !rows.Contains("Refresh") && !rows.Contains("Sort by") && rows.Last() == "My tool" && rows.Contains("View"), string.Join(", ", rows));
			ContextMenu text = FileContextMenu.Build("C:\\Folder\\a b.txt", isDir: false);
			Open(text);
			bool onText = Shown(text).Contains("Text only");
			ContextMenu picture = FileContextMenu.Build("C:\\Folder\\a.png", isDir: false);
			Open(picture);
			Check("mods-types-filter", onText && !Shown(picture).Contains("Text only"));
			ProcessStartInfo info = Mods.StartInfo(Mods.Menus().Add[1], "C:\\Folder\\a b.txt");
			Check("mods-path-is-filled-in", info.Arguments == "\"C:\\Folder\\a b.txt\"" && info.WorkingDirectory == "C:\\Folder" && info.FileName == "notepad.exe", info.Arguments);
			WriteMenus("{ this is not json");
			Check("mods-broken-file-means-no-changes", Shown(DesktopContextMenu.Build()).Contains("Refresh"));
			WriteMenus("{}");
			Check("mods-empty-file", !Shown(DesktopContextMenu.Build()).Contains("My tool"));

			Stopwatch watch = Stopwatch.StartNew();
			List<OpenWithMenu.Choice> choices = OpenWithMenu.Recommended(".txt");
			Check("open-with-has-choices", choices.Count > 0 && choices.Count <= 5 && choices.Select(x => x.Name).Distinct().Count() == choices.Count, string.Join(", ", choices.Select(x => x.Name)) + " in " + watch.ElapsedMilliseconds + " ms");

			int[] morning = new int[8] { 0, 0, 0, 10, 0, 0, 0, 0 };
			Check("suggest-time-of-day", UsageStore.Boost(morning, 3) > 1.7 && UsageStore.Boost(morning, 4) > 1.3 && UsageStore.Boost(morning, 7) == 1.0 && UsageStore.Boost(null!, 3) == 1.0);
			Check("suggest-few-starts-stay-near-one", UsageStore.Boost(new int[8] { 0, 0, 0, 1, 0, 0, 0, 0 }, 3) < 1.3);
		}
		catch (Exception ex)
		{
			lines.Add("FAIL mods: " + ex);
		}
		finally
		{
			Mods.TestFolder = null;
		}
		return lines;
	}
}
