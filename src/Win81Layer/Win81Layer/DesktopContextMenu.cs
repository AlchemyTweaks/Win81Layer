#nullable enable

using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Win81Layer;

internal static class DesktopContextMenu
{
	private static ContextMenu? _cachedMenu;

	// Whether the cached menu was built while Dark rest was on: its icons and glyph squares are made for that look, so a
	// change of look builds the menu again.
	private static bool _cachedRest;

	private static int _cachedMods;

	private static MenuItem? _large;

	private static MenuItem? _medium;

	private static MenuItem? _small;

	private static MenuItem? _name;

	private static MenuItem? _size;

	private static MenuItem? _type;

	private static MenuItem? _modified;

	private static MenuItem? _paste;

	private static MenuItem? _arrange;

	private static MenuItem? _grid;

	private static MenuItem? _icons;

	private static System.Action? _showNative;

	static DesktopContextMenu()
	{
		ShellNewItems.CacheReady += delegate
		{
			System.Windows.Threading.Dispatcher? dispatcher = Application.Current?.Dispatcher;
			if (dispatcher == null || dispatcher.HasShutdownStarted) return;
			dispatcher.BeginInvoke((System.Action)delegate
			{
				_cachedMenu = null;
				Warm();
			}, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
		};
	}

	internal static void Warm()
	{
		ContextMenu menu = Build();
		TaskbarContextMenu.PrepareForInstantOpen(menu);
	}

	// The user's own icon sets when the menu was made, and the rows to choose one.
	private static string[] _sets = Array.Empty<string>();

	private static (string Id, MenuItem Row)[] _iconChoices = Array.Empty<(string, MenuItem)>();

	private static (string Id, MenuItem Row)[] _styles = Array.Empty<(string, MenuItem)>();

	// showNative: opens Windows' own menu at the same place (null where there is no such place, as in the tests).
	internal static ContextMenu Build(System.Action? showNative = null)
	{
		_showNative = showNative;
		bool rest = DarkRest.Visuals;
		Mods.Menus();
		if (_cachedMenu != null && (_cachedRest != rest || _cachedMods != Mods.Version || !_sets.SequenceEqual(IconSets.Names())))
		{
			_cachedMenu = null;
		}
		if (_cachedMenu != null)
		{
			RefreshState(_cachedMenu);
			return _cachedMenu;
		}
		ResourceDictionary res = Application.Current.Resources;
		ContextMenu ctx = new ContextMenu
		{
			Style = (Style)res["Win81ContextMenu"]
		};
		TaskbarContextMenu.ApplyTheme(ctx);
		_large = TaskbarContextMenu.Choice("Large icons", false, delegate
		{
			DesktopView.SetIconSize(96);
		});
		_medium = TaskbarContextMenu.Choice("Medium icons", false, delegate
		{
			DesktopView.SetIconSize(48);
		});
		_small = TaskbarContextMenu.Choice("Small icons", false, delegate
		{
			DesktopView.SetIconSize(32);
		});
		_arrange = TaskbarContextMenu.Check("Auto arrange icons", false, on => DesktopView.SetFlag(DesktopView.FlagAutoArrange, on));
		_grid = TaskbarContextMenu.Check("Align icons to grid", false, on => DesktopView.SetFlag(DesktopView.FlagSnapToGrid, on));
		_icons = TaskbarContextMenu.Check("Show icons", true, on => DesktopView.SetFlag(DesktopView.FlagNoIcons, !on));
		ctx.Items.Add(TaskbarContextMenu.Sub("View", 0xE890, _large, _medium, _small, TaskbarContextMenu.Sep(), _arrange, _grid, _icons));
		_name = TaskbarContextMenu.Choice("Name", false, delegate
		{
			DesktopView.SortBy(DesktopView.PkName, ascending: true);
		});
		_size = TaskbarContextMenu.Choice("Size", false, delegate
		{
			DesktopView.SortBy(DesktopView.PkSize, ascending: true);
		});
		_type = TaskbarContextMenu.Choice("Item type", false, delegate
		{
			DesktopView.SortBy(DesktopView.PkType, ascending: true);
		});
		_modified = TaskbarContextMenu.Choice("Date modified", false, delegate
		{
			DesktopView.SortBy(DesktopView.PkDateModified, ascending: false);
		});
		ctx.Items.Add(TaskbarContextMenu.Sub("Sort by", 0xE8CB, _name, _size, _type, _modified));
		ctx.Items.Add(TaskbarContextMenu.Leaf("Refresh", 57673, DesktopShell.Refresh));
		ctx.Items.Add(TaskbarContextMenu.Sep());
		_paste = TaskbarContextMenu.Leaf("Paste", DesktopShell.Paste, enabled: false);
		_paste.Icon = TaskbarContextMenu.MenuGlyph(59263);
		ctx.Items.Add(_paste);
		System.Collections.Generic.List<object> newChildren = new System.Collections.Generic.List<object>
		{
			TaskbarContextMenu.LeafFolderIcon("Folder", 57736, DesktopShell.NewFolder),
			TaskbarContextMenu.LeafExtIcon("Shortcut", ".lnk", 59391, DesktopShell.NewShortcut),
			// Text Document is ALWAYS present (not gated on the ShellNew cache being warm), so "create a txt" never
			// vanishes when the menu is built before the async warm finishes.
			TaskbarContextMenu.LeafFileIcon("Text Document", ".txt", 59331, delegate
			{
				DesktopShell.NewFile(new ShellNewItem { Label = "Text Document", Ext = ".txt", Kind = ShellNewKind.NullFile });
			})
		};
		// Enumerate() (not EnumerateFast) so the first, cached menu build gets the full authentic New list even before
		// the background warm completes. .txt is added explicitly above, so skip its duplicate here.
		System.Collections.Generic.List<ShellNewItem> shellNew = ShellNewItems.Enumerate();
		System.Collections.Generic.List<object> extraNew = new System.Collections.Generic.List<object>();
		foreach (ShellNewItem sni in shellNew)
		{
			if (sni.Ext.Equals(".txt", System.StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			ShellNewItem item = sni;   // capture per iteration
			extraNew.Add(TaskbarContextMenu.LeafFileIcon(item.Label, item.Ext, 59331, delegate
			{
				DesktopShell.NewFile(item);
			}));
		}
		if (extraNew.Count > 0)
		{
			newChildren.Add(TaskbarContextMenu.Sep());
			newChildren.AddRange(extraNew);
		}
		ctx.Items.Add(TaskbarContextMenu.Sub("New", 57609, newChildren.ToArray()));
		ctx.Items.Add(TaskbarContextMenu.Sep());
		ctx.Items.Add(TaskbarContextMenu.Leaf("Open terminal here", 0xE756, DesktopShell.OpenTerminalHere));
		ctx.Items.Add(TaskbarContextMenu.Leaf("Task Manager", 0xE9D9, () => TaskbarContextMenu.Launch("taskmgr.exe")));
		ctx.Items.Add(TaskbarContextMenu.Leaf("Display settings", 0xE7F4, delegate
		{
			TaskbarContextMenu.OpenUri("ms-settings:display");
		}));
		ctx.Items.Add(TaskbarContextMenu.Leaf("Wallpaper and theme", 0xE771, delegate
		{
			TaskbarContextMenu.OpenUri("ms-settings:personalization");
		}));
		_styles = ShellProfileManager.Profiles.Append(ShellProfileManager.OwnSetup).Select(p => (p.Id, TaskbarContextMenu.Choice(p.Name, false, async () => await ShellProfileManager.ApplyAsync(p.Id)))).ToArray();
		ctx.Items.Add(TaskbarContextMenu.Sub("Style", 0xE790, _styles.Select(c => (object)c.Row).ToArray()));
		_sets = IconSets.Names();
		if (_sets.Length > 0)
		{
			_iconChoices = IconSets.Choices().Select(c => (c.Id, TaskbarContextMenu.Choice(c.Label, false, () => IconSets.Choose(c.Id)))).ToArray();
			ctx.Items.Add(TaskbarContextMenu.Sub("Icons", 0xE8B7, _iconChoices.Select(c => (object)c.Row).ToArray()));
		}
		ctx.Items.Add(TaskbarContextMenu.Leaf("Widgets", 0xE71D, () => WidgetGallery.Open(System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position))));
		ctx.Items.Add(TaskbarContextMenu.Leaf("Full Windows menu", 0xE8FD, () => _showNative?.Invoke()));
		Mods.ApplyTo(ctx, "desktop");
		_cachedMenu = ctx;
		_cachedMods = Mods.Version;
		_cachedRest = rest;
		RefreshState(ctx);
		return ctx;
	}

	private static void RefreshState(ContextMenu menu)
	{
		TaskbarContextMenu.ApplyTheme(menu);
		var (iconSize, sortPid, ok) = DesktopView.GetState();
		if (_large != null) _large.IsChecked = ok && iconSize >= 72;
		if (_medium != null) _medium.IsChecked = ok && iconSize >= 40 && iconSize < 72;
		if (_small != null) _small.IsChecked = ok && iconSize > 0 && iconSize < 40;
		if (_name != null) _name.IsChecked = ok && sortPid == 10;
		if (_size != null) _size.IsChecked = ok && sortPid == 12;
		if (_type != null) _type.IsChecked = ok && sortPid == 4;
		if (_modified != null) _modified.IsChecked = ok && sortPid == 14;
		uint flags = DesktopView.Flags;
		if (_arrange != null) _arrange.IsChecked = (flags & DesktopView.FlagAutoArrange) != 0;
		if (_grid != null) _grid.IsChecked = (flags & DesktopView.FlagSnapToGrid) != 0;
		if (_icons != null) _icons.IsChecked = (flags & DesktopView.FlagNoIcons) == 0;
		if (_paste != null) _paste.IsEnabled = DesktopShell.CanPaste();
		ShellProfileStatus style = ShellProfileManager.Known;
		foreach ((string id, MenuItem row) in _styles)
		{
			row.IsChecked = string.Equals(id, style.ActiveProfileId, StringComparison.OrdinalIgnoreCase);
			row.Visibility = id != ShellProfileIds.Custom || style.HasOwnSetup ? Visibility.Visible : Visibility.Collapsed;
		}
		string? icons = _sets.Length > 0 ? IconSets.Choice(SettingsStore.Current) : null;
		foreach ((string id, MenuItem row) in _sets.Length > 0 ? _iconChoices : Array.Empty<(string, MenuItem)>())
		{
			row.IsChecked = id == icons;
		}
	}
}
