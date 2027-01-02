#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Win81Layer;

internal static class FileContextMenu
{
	// What went wrong is said, and what ended with it; what went well is seen.
	private static PictureUse.Told Tell(string title) => (wrong, also, _) =>
	{
		if (wrong != null || also.Length > 0)
		{
			FileShell.Tell(title, wrong ?? also);
		}
	};

	// What the menu acts on. All holds every selected item (one, when nothing else is selected); Shift is read at the click.
	private sealed record MenuTarget(string Path, IReadOnlyList<string> All, Action? OpenOverride, Action? ShowNative, bool Shift = false, Here? Here = null);

	// In one of the launcher's own windows of files: what the window does itself. (Delete: it asks first; true: for good)
	internal sealed record Here(Action Rename, Action? Beside, Action? Apart, Action? Keep, Action InWindows, Action? ToFolder, Action<bool>? Delete = null);

	// A menu kept for its kind of item, with the rows that only some files of that kind show.
	private sealed record CachedMenu(ContextMenu Menu, List<(MenuItem Row, Func<MenuTarget, bool> Fits)> Sometimes);

	private const int OpenAtOnce = 15;

	private static readonly Dictionary<int, CachedMenu> CachedMenus = new Dictionary<int, CachedMenu>();

	private static int _modsVersion;

	// The icons are made for the look they were built in.
	private static bool _cachedRest;

	// (path, app id): the app id is the window's or pin's AppUserModelID when the caller knows it (null otherwise), so
	// an app whose app-list id is not a path (Chrome, Discord) is still found for the Windows 7 menu.
	internal static Action<string, string?>? PinToStart;

	internal static Action<string>? PinToTaskbar;

	internal const int Kinds = 4;

	internal static void WarmKind(int kind)
	{
		string system = Environment.SystemDirectory;
		ContextMenu menu = kind switch
		{
			0 => Build("C:\\shortcut.lnk", isDir: false),   // most of what lies on a desktop
			1 => Build(system, isDir: true),
			2 => Build(Path.Combine(system, "notepad.exe"), isDir: false),
			_ => Build(Path.Combine(system, "desktop.ini"), isDir: false)
		};
		TaskbarContextMenu.PrepareForInstantOpen(menu);
	}

	// target: the menu itself or a "More" submenu. "Open with..." is left out for a program (.exe), which opens itself.
	internal static void AppendExtras(ItemsControl menu, string path, string? appId = null)
	{
		if (string.IsNullOrEmpty(path))
		{
			return;
		}
		if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
		{
			menu.Items.Add(TaskbarContextMenu.Leaf("Open with…", 59308, delegate
			{
				FileShell.OpenWith(path);
			}));
		}
		if (PinToStart != null)
		{
			menu.Items.Add(TaskbarContextMenu.Leaf("Pin to Start", 57665, delegate
			{
				PinToStart(path, appId);
			}));
		}
		menu.Items.Add(TaskbarContextMenu.Leaf("Properties", 59718, delegate
		{
			FileShell.Properties(path);
		}));
	}

	// For the desktop: one icon or all the selected ones. showNative opens Windows' own menu at the same place.
	internal static ContextMenu Build(DesktopPick pick, Action? showNative, Action? properties = null, Action? rename = null, Action<bool>? delete = null)
	{
		return pick.All.Count > 1 ? BuildMany(new MenuTarget(pick.Path, pick.All, null, showNative), properties, rename, delete) : Build(pick.Path, pick.IsDir, null, showNative);
	}

	internal static ContextMenu Build(string path, bool isDir, Action? openOverride = null, Action? showNative = null, Here? here = null)
	{
		if (DesktopShell.IsSystemItem(path))
		{
			return BuildSystemItem(path, showNative);
		}
		bool isExe = !isDir && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
		// A shortcut to a program pins like the program (the launcher resolves its target, args and "Start in").
		bool isLnk = !isDir && path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
		bool isArchive = !isDir && ArchiveTools.IsArchive(path);
		int key = (isDir ? 1 : 0)
			| (isExe ? 2 : 0)
			| (PinToStart != null ? 4 : 0)
			| (PinToTaskbar != null ? 8 : 0)
			| (isLnk ? 16 : 0)
			| (isArchive ? 32 : 0)
			| (FileVerbs.EditsInNotes ? 64 : 0);
		Mods.Menus();
		if (_modsVersion != Mods.Version || _cachedRest != DarkRest.Visuals)
		{
			_modsVersion = Mods.Version;
			_cachedRest = DarkRest.Visuals;
			CachedMenus.Clear();
		}
		if (!CachedMenus.TryGetValue(key, out CachedMenu? cached) || cached.Menu.IsOpen)
		{
			cached = CreateMenu(isDir, isExe, isLnk, PinToStart != null, PinToTaskbar != null, isArchive);
			CachedMenus[key] = cached;
		}
		MenuTarget target = new MenuTarget(path, new string[] { path }, openOverride, showNative, Here: here);
		cached.Menu.Tag = target;
		foreach ((MenuItem row, Func<MenuTarget, bool> fits) in cached.Sometimes)
		{
			row.Visibility = fits(target) ? Visibility.Visible : Visibility.Collapsed;
		}
		TaskbarContextMenu.ApplyTheme(cached.Menu);
		return cached.Menu;
	}

	// "Send to": a desktop shortcut plus the user's own entries in shell:sendto, read at build time (they change rarely).
	private static MenuItem BuildSendToSub(Func<MenuTarget> capture)
	{
		MenuItem sub = TaskbarContextMenu.Sub("Send to", 0xE724);
		sub.Items.Add(TaskbarContextMenu.LeafCaptured("Desktop (shortcut)", 59163, capture, delegate(MenuTarget target)
		{
			FileShell.SendToDesktopShortcut(target.Path);
		}));
		System.Collections.Generic.List<(string Name, string LnkPath)> lnks = FileShell.SendToLnks();
		if (lnks.Count > 0)
		{
			sub.Items.Add(TaskbarContextMenu.Sep());
			foreach ((string Name, string LnkPath) entry in lnks)
			{
				string p = entry.LnkPath;
				sub.Items.Add(TaskbarContextMenu.LeafCaptured(entry.Name, 59391, capture, delegate(MenuTarget target)
				{
					FileShell.SendToLnk(p, target.Path);
				}));
			}
		}
		return sub;
	}

	private static CachedMenu CreateMenu(bool isDir, bool isExe, bool isLnk, bool hasPinToStart, bool hasPinToTaskbar, bool isArchive)
	{
		ResourceDictionary res = Application.Current.Resources;
		ContextMenu menu = new ContextMenu
		{
			Style = (Style)res["Win81ContextMenu"]
		};
		Func<MenuTarget> capture = delegate
		{
			return menu.Tag is MenuTarget target
				? target with { Shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) }
				: throw new InvalidOperationException("File context menu target is missing.");
		};
		List<(MenuItem Row, Func<MenuTarget, bool> Fits)> sometimes = new List<(MenuItem, Func<MenuTarget, bool>)>();
		MenuItem Row(string header, int icon, Action<MenuTarget> act)
		{
			return TaskbarContextMenu.LeafCaptured(header, icon, capture, act);
		}
		MenuItem Only(Func<MenuTarget, bool> fits, MenuItem row)
		{
			sometimes.Add((row, fits));
			return row;
		}
		MenuItem open = Row("Open", isDir ? 0xE838 : 0xE8A7, delegate(MenuTarget target)
		{
			if (target.OpenOverride != null)
			{
				target.OpenOverride();
			}
			else
			{
				FileShell.Open(target.Path);
			}
		});
		open.FontWeight = FontWeights.SemiBold;   // what a double-click does
		menu.Items.Add(open);
		if (isDir)
		{
			menu.Items.Add(Only(t => t.Here?.Beside != null, Row("Open in a new tab", 0xE710, t => t.Here!.Beside!())));
			menu.Items.Add(Only(t => t.Here?.Apart != null, Row("Open in a new window", 0xE78B, t => t.Here!.Apart!())));
		}
		menu.Items.Add(Only(t => t.Here?.ToFolder != null, Row("Show it in its folder", 0xE838, t => t.Here!.ToFolder!())));
		if (isExe || isLnk)
		{
			menu.Items.Add(Row("Run as administrator", 0xEA18, t => FileShell.RunAsAdmin(t.Path)));
		}
		else if (!isDir)
		{
			MenuItem with = TaskbarContextMenu.Sub("Open with", 0xE7AC, Row("Another app...", 0xE712, t => FileShell.OpenWith(t.Path)));
			menu.Items.Add(with);
			menu.Opened += delegate { OpenWithMenu.Fill(with, capture().Path); };
			menu.Items.Add(Only(t => FileVerbs.IsBatch(t.Path), Row("Run as administrator", 0xEA18, t => FileShell.RunAsAdmin(t.Path))));
			menu.Items.Add(Only(t => FileVerbs.IsPowerShell(t.Path), Row("Run with PowerShell", 0xE756, t => FileVerbs.RunPowerShell(t.Path))));
			menu.Items.Add(Only(t => FileVerbs.IsText(t.Path), Row(FileVerbs.EditsInNotes ? "Edit in Notes" : "Edit in Notepad", 0xE70F, t => FileVerbs.EditInNotepad(t.Path))));
			menu.Items.Add(Only(t => FileVerbs.IsPicture(t.Path), Row("Set as wallpaper", 0xE91B, t => PictureUse.Wallpaper(t.Path, told: Tell("Set as wallpaper")))));
			menu.Items.Add(Only(t => FileVerbs.IsPicture(t.Path), Row("Set as lock screen", 0xE72E, t => PictureUse.LockScreen(t.Path, told: Tell("Set as lock screen")))));
			menu.Items.Add(Only(t => FileVerbs.IsDiscImage(t.Path), Row("Mount as a drive", 0xE958, t => FileVerbs.Mount(t.Path))));
		}
		if (ArchiveTools.Available && isArchive)
		{
			menu.Items.Add(Row("Extract here", 0xE8B7, t => ArchiveTools.ExtractHere(t.Path)));
			menu.Items.Add(Row("Extract to a new folder", 0xE8F4, t => ArchiveTools.ExtractToFolder(t.Path)));
			menu.Items.Add(Row("Look inside (7-Zip)", 0xF012, t => ArchiveTools.Open(t.Path)));
		}
		else if (ArchiveTools.Available && !isLnk)
		{
			menu.Items.Add(TaskbarContextMenu.Sub("Compress", 0xF012,
				Row("ZIP file", 0xF012, t => ArchiveTools.CompressTo(t.All, "zip")),
				Row("7z file (smaller)", 0xF012, t => ArchiveTools.CompressTo(t.All, "7z"))));
		}
		else if (!isLnk && !isArchive)
		{
			menu.Items.Add(Row("Compress to ZIP", 0xF012, t => FileShell.SendToZip(t.Path)));
		}
		if (!isDir && !isLnk && !isExe)
		{
			MenuItem ask = Row(AskMenu.Word, 0xE8BD, t => AskSend.Files(t.All));
			menu.Items.Add(Only(t => AskMenu.Dress(ask, t.All), ask));
		}
		menu.Items.Add(TaskbarContextMenu.Sep());
		menu.Items.Add(Row("Cut", 0xE8C6, t => FileShell.Cut(t.Path)));
		menu.Items.Add(Row("Copy", 0xE8C8, t => FileShell.Copy(t.Path)));
		menu.Items.Add(Row("Copy path", 0xF0E3, t => FileShell.CopyPath(t.Path, quoted: false)));
		if (isDir)
		{
			// Paste INTO the folder. Enabled per open, since the menu is cached; it does nothing when the clipboard has no files.
			MenuItem pasteItem = Row("Paste into folder", 0xE77F, t => FileShell.PasteInto(t.Path));
			menu.Items.Add(pasteItem);
			menu.Opened += delegate
			{
				try { pasteItem.IsEnabled = DesktopShell.CanPaste(); }
				catch { pasteItem.IsEnabled = true; }
			};
		}
		menu.Items.Add(Row("Rename", 0xE8AC, t =>
		{
			if (t.Here != null)
			{
				t.Here.Rename();
			}
			else
			{
				FileShell.AskRename(t.Path);
			}
		}));
		menu.Items.Add(Row("Delete", 0xE74D, t =>
		{
			if (t.Here?.Delete != null)
			{
				t.Here.Delete(t.Shift);
			}
			else
			{
				FileShell.Recycle(t.All, forever: t.Shift);
			}
		}));
		menu.Items.Add(TaskbarContextMenu.Sep());
		if ((isDir || isExe || isLnk) && hasPinToStart)
		{
			menu.Items.Add(Row("Pin to Start", 0xE718, t => PinToStart?.Invoke(t.Path, null)));
		}
		if ((isExe || isLnk) && hasPinToTaskbar)
		{
			menu.Items.Add(Row("Pin to taskbar", 0xE840, t => PinToTaskbar?.Invoke(t.Path)));
		}
		MenuItem more = TaskbarContextMenu.Sub("More", 0xE712,
			Only(t => t.Here == null || isLnk, Row(isLnk ? "Show what it opens" : "Open file location", 0xE838, t => FileShell.OpenLocation(t.Path))),
			Only(t => t.Here?.Keep != null, Row("Keep it at the side", 0xE718, t => t.Here!.Keep!())),
			Only(t => t.Here != null, Row("Show in Windows' File Explorer", 0xEC50, t => t.Here!.InWindows())),
			Row("Copy path in quotes", 0xE9B1, t => FileShell.CopyPath(t.Path, quoted: true)),
			Row("Copy name", 0xE8D2, t => FileShell.CopyText(Path.GetFileName(t.Path))),
			Row("Copy to\u2026", 0xF413, t => FileShell.BringTo(t.All, move: false)),
			Row("Move to\u2026", 0xE8DE, t => FileShell.BringTo(t.All, move: true)),
			Row("Create shortcut", 0xE71B, t => FileShell.CreateShortcut(t.Path)));
		if (!isDir)
		{
			more.Items.Add(Row("Share", 0xE72D, t => FileVerbs.Share(t.All)));
			more.Items.Add(Only(t => FileVerbs.CanPrint(t.Path), Row("Print", 0xE749, t => FileVerbs.Print(t.Path))));
		}
		else
		{
			more.Items.Add(Row("Open terminal here", 0xE756, t => FileShell.TerminalHere(t.Path, powershell: true)));
		}
		more.Items.Add(BuildSendToSub(capture));
		menu.Items.Add(more);
		if (!isLnk)
		{
			MenuItem guard = Row(DefendMenu.Leave, DefendMenu.Sign, t => DefendMenu.Clicked(t.Path));
			menu.Items.Add(Only(t => DefendMenu.Dress(guard, t.Path), guard));
		}
		menu.Items.Add(Only(t => t.ShowNative != null, Row("Full Windows menu", 0xE8FD, t => t.ShowNative?.Invoke())));
		menu.Items.Add(Row("Properties", 0xE946, t => FileShell.Properties(t.Path)));
		Mods.ApplyTo(menu, isDir ? "folder" : "file", () => (menu.Tag as MenuTarget)?.Path);
		sometimes.RemoveAll(s => s.Row.Visibility != Visibility.Visible);   // hidden by the user's own menus.json: stays hidden
		return new CachedMenu(menu, sometimes);
	}

	// Several icons selected: every row acts on all of them, and says so.
	private static ContextMenu BuildMany(MenuTarget target, Action? properties, Action? rename, Action<bool>? delete)
	{
		IReadOnlyList<string> all = target.All;
		string count = " " + all.Count + " items";
		ContextMenu menu = new ContextMenu
		{
			Style = (Style)Application.Current.Resources["Win81ContextMenu"]
		};
		MenuItem open = TaskbarContextMenu.Leaf("Open" + count, 0xE8A7, delegate
		{
			foreach (string path in all)
			{
				FileShell.Open(path);
			}
		});
		open.IsEnabled = all.Count <= OpenAtOnce;
		menu.Items.Add(open);
		if (ArchiveTools.Available)
		{
			menu.Items.Add(TaskbarContextMenu.Sub("Compress" + count, 0xF012,
				TaskbarContextMenu.Leaf("ZIP file", 0xF012, () => ArchiveTools.CompressTo(all, "zip")),
				TaskbarContextMenu.Leaf("7z file (smaller)", 0xF012, () => ArchiveTools.CompressTo(all, "7z"))));
		}
		if (AskMenu.Files(all) is { } ask)
		{
			menu.Items.Add(ask);
		}
		menu.Items.Add(TaskbarContextMenu.Sep());
		menu.Items.Add(TaskbarContextMenu.Leaf("Cut" + count, 0xE8C6, () => FileShell.Cut(all)));
		menu.Items.Add(TaskbarContextMenu.Leaf("Copy" + count, 0xE8C8, () => FileShell.Copy(all)));
		if (rename != null)
		{
			menu.Items.Add(TaskbarContextMenu.Leaf("Rename" + count, 0xE8AC, rename));
		}
		menu.Items.Add(TaskbarContextMenu.LeafCaptured("Delete" + count, 0xE74D, () => Keyboard.Modifiers.HasFlag(ModifierKeys.Shift), delete ?? (shift => FileShell.Recycle(all, forever: shift))));
		menu.Items.Add(TaskbarContextMenu.Sep());
		menu.Items.Add(TaskbarContextMenu.Leaf("Copy paths", 0xF0E3, () => FileShell.CopyPaths(all, quoted: false)));
		menu.Items.Add(TaskbarContextMenu.Leaf("Copy to\u2026", 0xF413, () => FileShell.BringTo(all, move: false)));
		menu.Items.Add(TaskbarContextMenu.Leaf("Move to\u2026", 0xE8DE, () => FileShell.BringTo(all, move: true)));
		menu.Items.Add(TaskbarContextMenu.Leaf("Share", 0xE72D, () => FileVerbs.Share(all)));
		if (DefendMenu.Many(all) is { } guard)
		{
			menu.Items.Add(guard);
		}
		if (target.ShowNative != null)
		{
			menu.Items.Add(TaskbarContextMenu.Leaf("Full Windows menu", 0xE8FD, target.ShowNative));
		}
		if (properties != null)
		{
			menu.Items.Add(TaskbarContextMenu.Leaf("Properties", 0xE946, properties));
		}
		TaskbarContextMenu.ApplyTheme(menu);
		return menu;
	}

	// Recycle Bin, This PC and the other system items on the desktop: they are not files, so only what applies to them.
	private static ContextMenu BuildSystemItem(string item, Action? showNative)
	{
		ContextMenu menu = new ContextMenu
		{
			Style = (Style)Application.Current.Resources["Win81ContextMenu"]
		};
		bool bin = item == DesktopShell.RecycleBinItem;
		MenuItem open = TaskbarContextMenu.Leaf("Open", 0xE838, delegate { FileShell.Open(item); });
		open.FontWeight = FontWeights.SemiBold;
		menu.Items.Add(open);
		if (bin)
		{
			menu.Items.Add(TaskbarContextMenu.EmptyBinRow());
		}
		if (item == DesktopShell.ThisPcItem)
		{
			menu.Items.Add(TaskbarContextMenu.Leaf("Disk Management", 0xEDA2, delegate { TaskbarContextMenu.Launch("diskmgmt.msc"); }));
			menu.Items.Add(TaskbarContextMenu.Leaf("Device Manager", 0xE772, delegate { TaskbarContextMenu.Launch("devmgmt.msc"); }));
		}
		menu.Items.Add(TaskbarContextMenu.Sep());
		menu.Items.Add(TaskbarContextMenu.Leaf("Properties", 0xE946, delegate
		{
			if (item == DesktopShell.ThisPcItem)
			{
				TaskbarContextMenu.OpenUri("ms-settings:about");
			}
			else
			{
				FileShell.Properties(item.Substring("shell:".Length));
			}
		}));
		if (showNative != null)
		{
			menu.Items.Insert(menu.Items.Count - 1, TaskbarContextMenu.Leaf("Full Windows menu", 0xE8FD, showNative));
		}
		TaskbarContextMenu.ApplyTheme(menu);
		return menu;
	}
}
