#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// What a window of files does: its keys, its menus, and the view by columns.
internal sealed partial class FilesWindow
{
	private FileList _front;   // the list that has the keys: the only one, or one of the columns

	private readonly List<FileList> _columns = new List<FileList>();

	private readonly List<FileWatch> _columnWatches = new List<FileWatch>();

	private ScrollViewer? _columnRoom;

	private StackPanel? _columnRow;

	private Grid? _columnArea;

	private ScrollBar? _columnBar;

	private bool _columnBarSet;

	private string[] Paths => _front.Picked.Where(e => !e.Drive && e.Was == null).Select(e => e.Path).ToArray();

	// ----- acts

	private void Cut()
	{
		string[] p = Paths;
		if (p.Length > 0)
		{
			FileShell.Cut(p);
			foreach (FileList l in _columns.Append(_list))
			{
				l.Cut.Clear();
				l.Cut.UnionWith(p);
				l.Again();
			}
			_cutAt = Environment.TickCount64;
		}
	}

	private long _cutAt;

	// What was cut looks faint until it is pasted, or something else is copied.
	private void CutStill()
	{
		if (_list.Cut.Count > 0 && Environment.TickCount64 - _cutAt > 1500L)
		{
			bool still = false;
			try { still = Clipboard.ContainsFileDropList() && Clipboard.GetFileDropList() is { Count: > 0 } f && _list.Cut.Contains(f[0] ?? ""); }
			catch { still = true; }
			if (!still)
			{
				NoCut();
			}
		}
	}

	private void NoCut()
	{
		foreach (FileList l in _columns.Append(_list))
		{
			if (l.Cut.Count > 0)
			{
				l.Cut.Clear();
				l.Again();
			}
		}
	}

	private void Copy()
	{
		string[] p = Paths;
		if (p.Length > 0)
		{
			NoCut();
			FileShell.Copy(p);
			Say(p.Length == 1 ? "Copied" : p.Length.ToString("N0") + " items copied");
		}
	}

	private void Paste()
	{
		if (Real && DesktopShell.CanPaste())
		{
			Expect();
			FileShell.PasteInto(_tab.Place);
		}
	}

	private (HashSet<string> Had, long Until)? _expect;

	// What comes into this folder in the next moments is what was asked for: it is chosen when it is there.
	private void Expect() => _expect = (new HashSet<string>(_list.Data.All.Select(FileList.KeyOf), StringComparer.OrdinalIgnoreCase), Environment.TickCount64 + 4000L);

	private void Rename()
	{
		FileEntry[] p = _front.Picked.Where(e => !e.Drive && e.Role == null && e.Was == null).ToArray();
		if (p.Length > 0)
		{
			_together = p.Length > 1 ? p : null;
			_front.Rename(_front.Focused is FileEntry f && Array.IndexOf(p, f) >= 0 ? f : p[0]);
			if (p.Length > 1)
			{
				Say("One name for all " + p.Length.ToString("N0") + ": each gets a number behind it");
			}
		}
	}

	private FileEntry[]? _together;   // several that get one name

	private HashSet<string>? _many;   // names that are chosen as soon as the folder shows them

	// "Trip.jpg" for three of them: "Trip (1).jpg", "Trip (2).png", "Trip (3).jpg", as Windows does it.
	private string? RenamedAll(FileEntry first, string name, FileEntry[] all)
	{
		string stem = first.Folder ? name : Path.GetFileNameWithoutExtension(name);
		if (name != Path.GetFileName(name) || stem.Trim().Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
		{
			Say("A name cannot be empty or contain \\ / : * ? \" < > |");
			return "";
		}
		FileEntry[] order = all.Where(e => e != first).Prepend(first).ToArray();
		int left = 0;
		List<string> now = new List<string>();
		FileUndo.Group("rename of " + all.Length + " items", delegate
		{
			int n = 1;
			foreach (FileEntry e in order)
			{
				string dir = Path.GetDirectoryName(e.Path)!, to;
				do
				{
					to = stem + " (" + n++ + ")" + (e.Folder ? "" : Path.GetExtension(e.Name));
				}
				while (!to.Equals(e.Name, StringComparison.OrdinalIgnoreCase) && FileUndo.There(Path.Combine(dir, to)));
				if (to == e.Name || FileShell.TryRename(e.Path, to) == null)
				{
					now.Add(to);
				}
				else
				{
					left++;
				}
			}
		});
		Say(left == 0 ? all.Length.ToString("N0") + " items renamed. Ctrl+Z puts it back." : left + " could not be renamed: a program may be using them");
		if (Finding)
		{
			Find();
		}
		else if (_front == _list)
		{
			_many = new HashSet<string>(now, StringComparer.OrdinalIgnoreCase);
			Read(true, 0.0, now.FirstOrDefault());
		}
		else
		{
			ReadColumn(_front, Path.GetDirectoryName(first.Path)!, now.FirstOrDefault());
		}
		return null;
	}

	private string? Renamed(FileEntry e, string name)
	{
		FileEntry[]? all = _together;
		_together = null;
		if (all != null && _front.PickedCount == all.Length && Array.IndexOf(all, e) >= 0)
		{
			if (RenamedAll(e, name, all) is not string wrong)
			{
				return null;
			}
			_together = all;
			return wrong;
		}
		string? trouble = FileShell.TryRename(e.Path, name);
		if (trouble != null)
		{
			Say(trouble);
			return trouble;
		}
		if (!e.Folder && !Path.GetExtension(name).Equals(e.Ext, StringComparison.OrdinalIgnoreCase))
		{
			Say("The ending of the name changed, so another program may open it. Ctrl+Z puts it back.");
		}
		string to = Path.Combine(Path.GetDirectoryName(e.Path)!, name);
		if (Finding)
		{
			Find();
		}
		else if (_front != _list && Path.GetDirectoryName(e.Path) is string dir)
		{
			ReadColumn(_front, dir, Path.GetFileName(to));
		}
		else
		{
			Read(true, 0.0, Path.GetFileName(to));
		}
		return null;
	}

	private void Delete(bool forever)
	{
		FileEntry[] gone = _front.Picked.ToArray();
		if (gone.Length == 0 || gone.Any(e => e.Drive))
		{
			return;
		}
		if (_tab.Place == FilePlace.Bin)
		{
			Ask(gone.Length == 1 ? "Delete \u201C" + gone[0].Shown + "\u201D for good? It cannot be brought back." : "Delete these " + gone.Length.ToString("N0") + " items for good? They cannot be brought back.", "Delete", delegate { Burn(gone.Select(e => e.Path).ToArray()); });
			return;
		}
		FileShell.Recycle(Paths, forever);
	}

	// Out of the bin for good, each with its note.
	private void Burn(string[] kept)
	{
		FileShell.Work("delete from the bin", delegate
		{
			int left = 0;
			foreach (string p in kept)
			{
				if (!FileBin.Burn(p))
				{
					left++;
				}
			}
			Dispatcher.BeginInvoke((Action)delegate
			{
				if (left > 0)
				{
					Say(left + " could not be deleted: a program is using them");
				}
				Reload();
			});
		});
	}

	private void PutBack()
	{
		(string Kept, string Was)[] back = _front.Picked.Where(e => e.Was != null).Select(e => (e.Path, Path.Combine(e.Was!, e.Name))).ToArray();
		FileShell.Work("put back", delegate
		{
			string[] did = back.Where(b => FileUndo.PutBack(b.Kept, b.Was)).Select(b => b.Was).ToArray();
			FileUndo.Returned(did);
			int left = back.Length - did.Length;
			Dispatcher.BeginInvoke((Action)delegate
			{
				Say(left == 0 ? back.Length == 1 ? "Back in " + Path.GetDirectoryName(back[0].Was) : back.Length + " items are back where they were" : left + " could not go back: something with the same name is there");
				Reload();
			});
		});
	}

	private void NewFolder()
	{
		if (!Real)
		{
			return;
		}
		if (FileShell.NewFolder(_tab.Place, Kind == StyleKind.Mac ? "untitled folder" : "New folder") is string made)
		{
			FileShell.Appeared(made, true);
			FileUndo.Made(made, true);
			Named(made);
		}
		else
		{
			Say("Windows does not allow a new folder here");
		}
	}

	private void NewFile(ShellNewItem item) => DesktopShell.CreateFile(item, "New " + item.Label, _tab.Place, made => Dispatcher.BeginInvoke((Action)(() => Named(made))));

	private void Named(string made)
	{
		if (_manner.View == FileView.Columns && _columns.Count > 0)
		{
			FileList l = _columns.LastOrDefault(c => string.Equals(c.Data.Place, _tab.Place, StringComparison.OrdinalIgnoreCase)) ?? _front;
			ReadColumn(l, l.Data.Place, Path.GetFileName(made), rename: true);
			return;
		}
		_rename = made;
		Read(true);
	}

	private void Share() => FileVerbs.Share(Paths);

	private void Properties()
	{
		if (_front.PickedCount > 1 && Paths.Length == _front.PickedCount)
		{
			System.Drawing.Point at = System.Windows.Forms.Cursor.Position;
			WindowsMenu.Show(Paths, ground: false, at.X, at.Y, all: false, "properties");   // one window for all of them
			return;
		}
		PropertiesOfOne();
	}

	private void PropertiesOfOne() => FileShell.Properties(_front.PickedCount > 0 ? _front.Picked[0].Path : FilePlace.IsMade(_tab.Place) ? _tab.Place == FilePlace.Bin ? "::{645FF040-5081-101B-9F08-00AA002F954E}" : "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}" : _tab.Place);

	private void CopyPath()
	{
		string[] p = _front.PickedCount > 0 ? _front.Picked.Select(e => e.Path).ToArray() : FilePlace.IsMade(_tab.Place) ? Array.Empty<string>() : new[] { _tab.Place };
		if (p.Length > 0)
		{
			FileShell.CopyPaths(p, quoted: false);
			Say(p.Length == 1 ? "Path copied" : "Paths copied");
		}
	}

	// A path, or a line of the details, onto the clipboard.
	private void CopyThis(string text)
	{
		FileShell.CopyPath(text, quoted: false);
		Say(Path.IsPathFullyQualified(text) ? "Path copied" : "Copied");
	}

	private void WayMenu(string path, UIElement at)
	{
		if (Choosing)
		{
			_way.Type();
			return;
		}
		bool made = FilePlace.IsMade(path), file = !made && File.Exists(path);
		string? kept = null;
		try { kept = Clipboard.ContainsText() ? Clipboard.GetText().Trim().Trim('"') : null; }
		catch { }
		string? to = kept is { Length: > 2 and < 1000 } && Path.IsPathRooted(kept) ? kept : null;
		ContextMenu m = Menu(
			made ? null : Leaf("Copy path", 0xF0E3, () => CopyThis(path)),
			made ? null : Leaf("Copy path in quotes", 0xE9B1, () => FileShell.CopyPath(path, quoted: true)),
			Leaf("Type a path (Ctrl+L)", 0xE70F, () => Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)(() => _way.Type()))),
			to != null ? Leaf("Paste and go there", 0xE77F, () => GoTyped(to)) : null,
			TaskbarContextMenu.Sep(),
			file ? null : Leaf("Open in a new tab", 0xE710, () => NewTab(path)),
			made ? null : Leaf("Open terminal here", 0xE756, () => FileShell.TerminalHere(file ? Path.GetDirectoryName(path)! : path, powershell: true)),
			TaskbarContextMenu.Sep(),
			TaskbarContextMenu.Check("Show the path as text (C:\\\u2026)", FileWay.Plainly, on =>
			{
				FilesKept.Set("way", on ? "text" : null);
				foreach (FilesWindow w in Open_)
				{
					w._way.Again();
				}
			}));
		m.PlacementTarget = at;
		m.Placement = PlacementMode.MousePoint;
		m.IsOpen = true;
	}

	// What narrows a search: written into the field as words, so it can be changed there as well.
	private ContextMenu SearchMenu()
	{
		string now = _search.Text;
		object Row(string key, string word, string name) => TaskbarContextMenu.Choice(name, now.Contains(key + ":" + word, StringComparison.OrdinalIgnoreCase), () => Narrow(key, word));
		return Menu(
			TaskbarContextMenu.Sub("Kind", 0xE8FD, FileWish.Kinds.Select(k => Row("kind", k.Word, k.Name)).ToArray()),
			TaskbarContextMenu.Sub("Size", 0xE9A6, FileWish.Sizes.Select(s => Row("size", s.Word, s.Name)).ToArray()),
			TaskbarContextMenu.Sub("Changed", 0xE787, FileWish.Dates.Select(d => Row("date", d.Word, d.Name)).ToArray()),
			TaskbarContextMenu.Sep(),
			Leaf("Clear", 0xE894, delegate
			{
				_search.Text = "";
				_search.Focus();
			}, now.Length > 0));
	}

	private void Narrow(string key, string word)
	{
		List<string> words = _search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
		bool had = words.RemoveAll(w => w.Equals(key + ":" + word, StringComparison.OrdinalIgnoreCase)) > 0;
		words.RemoveAll(w => w.StartsWith(key + ":", StringComparison.OrdinalIgnoreCase));
		if (!had)
		{
			words.Add(key + ":" + word);
		}
		_search.Text = string.Join(' ', words) + (words.Count > 0 ? " " : "");
		_search.CaretIndex = _search.Text.Length;
		Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)(() => _search.Focus()));
	}

	// Windows' own menu for what is chosen, or for the folder.
	private void NativeMenu(bool all, bool ground = false)
	{
		string[] p = ground ? Array.Empty<string>() : _front.Picked.Where(e => e.Was == null).Select(e => e.Path).ToArray();
		System.Drawing.Point at = System.Windows.Forms.Cursor.Position;
		if (p.Length > 0)
		{
			WindowsMenu.Show(p, ground: false, at.X, at.Y, all);
		}
		else if (_tab.Place != FilePlace.Bin)
		{
			WindowsMenu.Show(new[] { _tab.Place == FilePlace.Computer ? "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}" : _tab.Place }, ground: true, at.X, at.Y, all);
		}
	}

	// Dropped with the right button: what is to happen is asked.
	private void Drop(string[] files, string target, DragDropEffects how)
	{
		if (Choosing)
		{
			return;   // (TakesDrops)
		}
		if (!FilesDrag.Right || target == FilePlace.Bin)
		{
			FilesDrag.Drop(files, target, how);
			return;
		}
		ContextMenu m = Menu(
			Leaf("Copy here", 0xE8C8, () => FilesDrag.Drop(files, target, DragDropEffects.Copy)),
			Leaf("Move here", 0xE8DE, () => FilesDrag.Drop(files, target, DragDropEffects.Move)),
			Leaf("Make shortcuts here", 0xE71B, () => FilesDrag.Drop(files, target, DragDropEffects.Link)),
			TaskbarContextMenu.Sep(),
			Leaf("Cancel", 0xE711, delegate { }));
		m.Placement = PlacementMode.MousePoint;
		Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate { m.IsOpen = true; });   // (the drop itself has to end first)
	}

	private void Peek()
	{
		if (QuickLook.LooksAt(_handle))
		{
			QuickLook.Close();
			return;
		}
		List<string> p = _front.Picked.Where(e => e.Was == null).Select(e => e.Path).ToList();
		if (p.Count > 0)
		{
			QuickLook.Look(p, _handle);
		}
	}

	private void GoTyped(string text)
	{
		string t = text.Trim();
		if (FilePlace.Of(t, out string? pick) is string place)
		{
			Go(place, pick);
			return;
		}
		// a name in this folder
		if (!FilePlace.IsMade(_tab.Place) && t.Length > 0 && !Path.IsPathRooted(t) && FilePlace.Of(Path.Combine(_tab.Place, t), out pick) is string inside)
		{
			Go(inside, pick);
			return;
		}
		if (Uri.TryCreate(t, UriKind.Absolute, out Uri? u) && u.Scheme is "http" or "https" or "ms-settings")
		{
			FileShell.Open(t);
			return;
		}
		// places only Windows can show: a computer of the network with its shares, and those of the shell itself
		if (t.StartsWith(@"\\", StringComparison.Ordinal) || t.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || t.StartsWith("::{", StringComparison.Ordinal))
		{
			FileBrowser.InWindows(t, null);
			return;
		}
		Say("There is no \u201C" + t + "\u201D");
	}

	private void InWindows()
	{
		string place = _tab.Place;
		string? pick = _front.PickedCount == 1 ? _front.Picked[0].Path : null;
		FileBrowser.InWindows(place, pick);
	}

	// ----- keys

	private void OnKey(object sender, KeyEventArgs e)
	{
		Key k = e.Key == Key.System ? e.SystemKey : e.Key;
		ModifierKeys m = Keyboard.Modifiers;
		bool ctrl = m.HasFlag(ModifierKeys.Control), shift = m.HasFlag(ModifierKeys.Shift), alt = m.HasFlag(ModifierKeys.Alt);
		if (_askBox.Visibility == Visibility.Visible)
		{
			if (k == Key.Escape)
			{
				EndAsk();
				e.Handled = true;
			}
			return;
		}
		if (OnPickKey(k, ctrl, shift, alt) || OnAnyKey(k, ctrl, shift, alt))
		{
			e.Handled = true;
			return;
		}
		if (Typing)
		{
			return;
		}
		if (OnFileKey(k, ctrl, shift, alt, e))
		{
			e.Handled = true;
		}
	}

	// Those that work while something is typed as well.
	private bool OnAnyKey(Key k, bool ctrl, bool shift, bool alt)
	{
		if (ctrl && !alt)
		{
			switch (k)
			{
			case Key.T when shift:
				TabBack();
				return true;
			case Key.T:
				NewTab(_tab.Place);
				return true;
			case Key.W:
				CloseTab(_tabs.IndexOf(_tab));
				return true;
			case Key.N when !shift:
				Open(_tab.Place);
				return true;
			case Key.L:
				_way.Type();
				return true;
			case Key.F or Key.E:
				_search.Focus();
				_search.SelectAll();
				return true;
			case Key.Tab:
				ToTab(_tabs[(_tabs.IndexOf(_tab) + (shift ? _tabs.Count - 1 : 1)) % _tabs.Count]);
				return true;
			case Key.R:
				Reload();
				return true;
			}
		}
		if (alt && !ctrl)
		{
			switch (k)
			{
			case Key.Left:
				Back();
				return true;
			case Key.Right:
				Ahead();
				return true;
			case Key.Up:
				Up();
				return true;
			case Key.D:
				_way.Type();
				return true;
			case Key.P:
				DetailsSwitch();
				return true;
			case Key.Enter:
				Properties();
				return true;
			}
		}
		switch (k)
		{
		case Key.F5:
			Reload();
			return true;
		case Key.F4 when !alt && !ctrl:
			_way.Type();
			return true;
		case Key.F3:
			_search.Focus();
			_search.SelectAll();
			return true;
		case Key.F11:
			WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
			return true;
		case Key.BrowserBack:
			Back();
			return true;
		case Key.BrowserForward:
			Ahead();
			return true;
		}
		return false;
	}

	private bool OnFileKey(Key k, bool ctrl, bool shift, bool alt, KeyEventArgs e)
	{
		if (alt)
		{
			return false;
		}
		if (ctrl)
		{
			switch (k)
			{
			case Key.A when !shift:
				_front.PickAll();
				return true;
			case Key.C when !shift:
				Copy();
				return true;
			case Key.C:
				CopyPath();
				return true;
			case Key.X:
				Cut();
				return true;
			case Key.V:
				Paste();
				return true;
			case Key.Z when !shift:
				FileUndo.Said = Say;
				FileUndo.Back();
				return true;
			case Key.Z or Key.Y:
				FileUndo.Said = Say;
				FileUndo.Again();
				return true;
			case Key.D when !shift:
				Delete(false);
				return true;
			case Key.N:
				NewFolder();
				return true;
			case Key.H:
				Hidden();
				return true;
			case Key.Enter:
				OpenPicked(beside: true);
				return true;
			case Key.D1 or Key.NumPad1:
				ViewAs(FileView.Icons);
				return true;
			case Key.D2 or Key.NumPad2:
				ViewAs(FileView.Details);
				return true;
			case Key.D3 or Key.NumPad3 when !FilePlace.IsMade(_tab.Place):
				ViewAs(FileView.Columns);
				return true;
			case Key.D4 or Key.NumPad4:
				ViewAs(FileView.Tiles);
				return true;
			case Key.OemPlus or Key.Add:
				Zoom(1);
				return true;
			case Key.OemMinus or Key.Subtract:
				Zoom(-1);
				return true;
			case Key.Up when _look.Mac:
				Up();
				return true;
			case Key.Down when _look.Mac:
				OpenPicked();
				return true;
			}
		}
		switch (k)
		{
		case Key.Enter:
			OpenPicked();
			return true;
		case Key.Back:
			Back();
			return true;
		case Key.F2:
			Rename();
			return true;
		case Key.Delete:
			Delete(shift);
			return true;
		case Key.Escape:
			if (QuickLook.LooksAt(_handle))
			{
				QuickLook.Close();
			}
			else if (_list.Cut.Count > 0)
			{
				NoCut();
			}
			else if (Finding)
			{
				_search.Text = "";
			}
			else
			{
				_front.PickNone();
			}
			return true;
		case Key.Space when !ctrl && !shift && !_front.Typing && (Kind == StyleKind.Mac || QuickLook.On):
			Peek();
			return true;
		case Key.Apps:
		case Key.F10 when shift:
			FileMenu(_front, _front.PickedCount > 0 ? _front.Focused ?? _front.Picked[0] : null, keys: true);
			return true;
		case Key.Left when _columns.Count > 0:
			StepColumn(-1);
			return true;
		case Key.Right when _columns.Count > 0:
			StepColumn(1);
			return true;
		}
		return _front.OnKey(e);
	}

	private void Hidden()
	{
		_hidden = !_hidden;
		FilesKept.Set("hidden", _hidden ? "1" : "0");
		Say(_hidden ? "Hidden files show" : "Hidden files are hidden");
		Reload();
	}

	private void Ends()
	{
		_ends = !_ends;
		FilesKept.Set("ends", _ends ? "0" : "1");
		Reload();
	}

	// ----- menus

	private static ContextMenu Fresh() => new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"] };

	private static ContextMenu Menu(params object?[] rows)
	{
		ContextMenu m = Fresh();
		foreach (object? r in rows)
		{
			if (r is Separator && (m.Items.Count == 0 || m.Items[^1] is Separator))
			{
				continue;
			}
			if (r != null)
			{
				m.Items.Add(r);
			}
		}
		if (m.Items.Count > 0 && m.Items[^1] is Separator)
		{
			m.Items.RemoveAt(m.Items.Count - 1);
		}
		TaskbarContextMenu.ApplyTheme(m);
		return m;
	}

	private static MenuItem Leaf(string text, int sign, Action act, bool can = true)
	{
		MenuItem i = TaskbarContextMenu.Leaf(text, sign, act);
		i.IsEnabled = can;
		return i;
	}

	private static MenuItem Keyed(string text, int sign, string keys, Action act, bool can = true)
	{
		MenuItem i = Leaf(text, sign, act, can);
		i.InputGestureText = keys;
		return i;
	}

	private object[] NewRows()
	{
		List<object> rows = new List<object>
		{
			TaskbarContextMenu.LeafFolderIcon("Folder", 0xE8F4, NewFolder),
			TaskbarContextMenu.LeafFileIcon("Text Document", ".txt", 0xE8A5, () => NewFile(new ShellNewItem { Label = "Text Document", Ext = ".txt", Kind = ShellNewKind.NullFile }))
		};
		ShellNewItem[] more = ShellNewItems.EnumerateFast().Where(i => !i.Ext.Equals(".txt", StringComparison.OrdinalIgnoreCase)).ToArray();
		if (more.Length > 0)
		{
			rows.Add(TaskbarContextMenu.Sep());
			rows.AddRange(more.Select(i => TaskbarContextMenu.LeafFileIcon(i.Label, i.Ext, 0xE8A5, () => NewFile(i))));
		}
		return rows.ToArray();
	}

	private ContextMenu NewMenu() => Menu(NewRows());

	private object[] SortRows()
	{
		bool bin = _tab.Place == FilePlace.Bin && !Finding;
		(FileSort by, bool down) = Finding ? _foundBy ?? ((FileSort)(-1), false) : (_manner.Sort, _manner.Down);
		object Sort(FileSort s, string name) => TaskbarContextMenu.Choice(name, by == s, () => SortBy(s, s is FileSort.Changed or FileSort.Size or FileSort.Made));
		object Way(bool d, string name) => TaskbarContextMenu.Choice(name, down == d, delegate
		{
			if (Finding)
			{
				_foundBy = (by, d);
				ShowFound(true);
			}
			else
			{
				Manner(_manner with { Down = d });
			}
		});
		object Group(FileGroup g, string name) => TaskbarContextMenu.Choice(name, _manner.Group == g, () => Manner(_manner with { Group = g }));
		List<object> rows = new List<object> { Sort(FileSort.Name, "Name"), Sort(FileSort.Changed, bin ? "Date deleted" : "Date modified"), Sort(FileSort.Kind, "Type"), Sort(FileSort.Size, "Size") };
		if (!bin)
		{
			rows.Add(Sort(FileSort.Made, "Date created"));
		}
		if (bin || Finding)
		{
			rows.Add(Sort(FileSort.Where, "Folder"));
		}
		rows.AddRange(new[] { TaskbarContextMenu.Sep(), Way(false, "Ascending"), Way(true, "Descending") });
		if (!Finding && _manner.View != FileView.Columns)
		{
			rows.Add(TaskbarContextMenu.Sep());
			rows.Add(TaskbarContextMenu.Sub("Group by", 0xF168, Group(FileGroup.None, "Nothing"), Group(FileGroup.Changed, "Date"), Group(FileGroup.Kind, "Type")));
		}
		if (!Finding && !FilesKept.Each && !FilePlace.IsMade(_tab.Place) && FilesKept.OwnOrder(_tab.Place, Kind))
		{
			rows.Add(TaskbarContextMenu.Sep());
			rows.Add(Leaf("Order every folder like this", 0xE8B3, delegate
			{
				FilesKept.OrderAll(_manner, Kind);
				Say("Every folder has this order now");
			}));
		}
		return rows.ToArray();
	}

	private ContextMenu SortMenu() => Menu(SortRows());

	private object[] ViewRows()
	{
		object View(FileView v, string name, int? px = null) => TaskbarContextMenu.Choice(name, _manner.View == v && (px == null || FileZoom.Near(_manner.Icon) == FileZoom.Near(px.Value)), () => ViewAs(v, px));
		List<object> rows = new List<object> { View(FileView.Icons, "Very large icons", 192), View(FileView.Icons, "Large icons", 96), View(FileView.Icons, "Medium icons", 64), View(FileView.Icons, "Small icons", 32), View(FileView.Details, "List with details"), View(FileView.Tiles, "Tiles") };
		if (!FilePlace.IsMade(_tab.Place))
		{
			rows.Add(View(FileView.Columns, "Columns"));
		}
		rows.Add(TaskbarContextMenu.Sep());
		rows.Add(TaskbarContextMenu.Check("Places at the side", _sideOn, _ => SideSwitch()));
		rows.Add(TaskbarContextMenu.Check("Details", _detailsOn, _ => DetailsSwitch()));
		rows.Add(TaskbarContextMenu.Check("Hidden files", _hidden, _ => Hidden()));
		rows.Add(TaskbarContextMenu.Check("Endings of names (.txt, .jpg)", !_ends, _ => Ends()));
		rows.Add(TaskbarContextMenu.Check("Rows closer together", FilesKept.Get("close") == "1", on =>
		{
			FilesKept.Set("close", on ? "1" : null);
			Restyle();
		}));
		rows.Add(TaskbarContextMenu.Check("Folders first", FilesKept.Get("mixed") != "1", on =>
		{
			FilesKept.Set("mixed", on ? null : "1");
			Reload();
		}));
		rows.Add(TaskbarContextMenu.Sep());
		rows.Add(TaskbarContextMenu.Check("The same view in every folder", !FilesKept.Each, on =>
		{
			FilesKept.Together(on, _tab.Place, _manner, Kind);
			Say(on ? "Every folder shows in this view" : "Each folder keeps the view it is given");
		}));
		if (FilesKept.Each)
		{
			rows.Add(Leaf("Show all folders like this", 0xE8B3, delegate
			{
				FilesKept.Everywhere(_manner);
				FilesKept.Manner(_tab.Place, _manner, Kind);
				Say("Folders without a view of their own kind look like this now");
			}, !FilePlace.IsMade(_tab.Place)));
		}
		return rows.ToArray();
	}

	private ContextMenu ViewMenu() => Menu(ViewRows());

	// How these windows look, and the way back to Windows' own.
	private MenuItem StyleSub()
	{
		string now = SettingsStore.FastSnapshot.FilesStyle ?? "";
		List<object> rows = FilesLook.Choices.Select(c => (object)TaskbarContextMenu.Choice(c.Name, now == c.Id, delegate
		{
			SettingsStore.Update(s => s.FilesStyle = c.Id);
			FilesOnly.Follow();
			Restyle();
		})).ToList();
		rows.Add(TaskbarContextMenu.Sep());
		rows.Add(Leaf("Use Windows' File Explorer instead", 0xEC50, delegate
		{
			Ask("Folders will open in Windows' own File Explorer. These windows come back in PC settings, under Files.", "Use it", delegate
			{
				SettingsStore.Update(s => s.OwnFiles = false);
				FilesOnly.Follow();
				InWindows();
				foreach (FilesWindow w in Open_.ToArray())
				{
					w.Close();
				}
			});
		}));
		return TaskbarContextMenu.Sub("Style of this window", 0xE771, rows.ToArray());
	}

	private ContextMenu MoreMenu()
	{
		if (Choosing)
		{
			return PickMenu(null);
		}
		string? undo = FileUndo.Next;
		bool made = FilePlace.IsMade(_tab.Place);
		return Menu(
			Keyed("New tab", 0xE710, "Ctrl+T", () => NewTab(_tab.Place)),
			Keyed("New window", 0xE78B, "Ctrl+N", () => Open(_tab.Place)),
			TaskbarContextMenu.Sep(),
			Kind == StyleKind.Mac ? TaskbarContextMenu.Sub("New", 0xE8F4, Real ? NewRows() : new object[] { TaskbarContextMenu.Disabled("Nothing can be made here") }) : null,
			undo != null ? Leaf("Undo " + undo, 0xE7A7, delegate { FileUndo.Said = Say; FileUndo.Back(); }) : null,
			FileUndo.NextAgain is string again ? Leaf("Redo " + again, 0xE7A6, delegate { FileUndo.Said = Say; FileUndo.Again(); }) : null,
			TaskbarContextMenu.Sep(),
			Kind == StyleKind.Mac ? Leaf("Cut", 0xE8C6, Cut, Any) : null,
			Kind == StyleKind.Mac ? Leaf("Copy", 0xE8C8, Copy, Any) : null,
			Kind == StyleKind.Mac ? Leaf("Paste", 0xE77F, Paste, Real && DesktopShell.CanPaste()) : null,
			Kind == StyleKind.Mac ? TaskbarContextMenu.Sep() : null,
			Leaf("Select all", 0xE8B3, _front.PickAll, _front.Count > 0),
			Leaf("Select the others", 0xE8E6, _front.PickOthers, _front.Count > 0),
			TaskbarContextMenu.Sep(),
			Leaf("Keep this folder at the side", 0xE718, () => _side.Put(new[] { _tab.Place }, 999), !made && !FilesKept.Favourites().Contains(_tab.Place, StringComparer.OrdinalIgnoreCase)),
			Leaf("Copy path", 0xF0E3, CopyPath, !made || Any),
			Leaf("Open terminal here", 0xE756, () => FileShell.TerminalHere(_tab.Place, powershell: true), !made),
			_tab.Place == FilePlace.Bin ? TaskbarContextMenu.EmptyBinRow() : null,
			TaskbarContextMenu.Sep(),
			TaskbarContextMenu.Sub("View", 0xE80A, ViewRows()),
			StyleSub(),
			Leaf("Show in Windows' File Explorer", 0xEC50, InWindows),
			TaskbarContextMenu.Sep(),
			Leaf("Properties", 0xE946, Properties));
	}

	private ContextMenu OrganizeMenu() => Menu(
		Keyed("New tab", 0xE710, "Ctrl+T", () => NewTab(_tab.Place)), Keyed("New window", 0xE78B, "Ctrl+N", () => Open(_tab.Place)),
		TaskbarContextMenu.Sep(),
		Leaf("Cut", 0xE8C6, Cut, Any), Leaf("Copy", 0xE8C8, Copy, Any), Leaf("Paste", 0xE77F, Paste, Real && DesktopShell.CanPaste()),
		FileUndo.Next is string undo ? Leaf("Undo " + undo, 0xE7A7, delegate { FileUndo.Said = Say; FileUndo.Back(); }) : null,
		TaskbarContextMenu.Sep(),
		Leaf("Select all", 0xE8B3, _front.PickAll, _front.Count > 0),
		TaskbarContextMenu.Sep(),
		Leaf("Delete", 0xE74D, () => Delete(false), Any), Leaf("Rename", 0xE8AC, Rename, Any),
		TaskbarContextMenu.Sep(),
		TaskbarContextMenu.Sub("New", 0xE710, Real ? NewRows() : new object[] { TaskbarContextMenu.Disabled("Nothing can be made here") }),
		TaskbarContextMenu.Sub("Sort by", 0xE8CB, SortRows()),
		StyleSub(),
		Leaf("Show in Windows' File Explorer", 0xEC50, InWindows),
		TaskbarContextMenu.Sep(),
		Leaf("Properties", 0xE946, Properties), Leaf("Close", 0xE8BB, Close));

	private ContextMenu FileMenu81() => Menu(
		Keyed("New tab", 0xE710, "Ctrl+T", () => NewTab(_tab.Place)), Keyed("New window", 0xE78B, "Ctrl+N", () => Open(_tab.Place)),
		Leaf("Open terminal here", 0xE756, () => FileShell.TerminalHere(_tab.Place, powershell: true), !FilePlace.IsMade(_tab.Place)),
		TaskbarContextMenu.Sep(), StyleSub(), Leaf("Show in Windows' File Explorer", 0xEC50, InWindows),
		TaskbarContextMenu.Sep(), Leaf("Close", 0xE8BB, Close));

	private ContextMenu HomeMenu81() => Menu(
		Leaf("Copy", 0xE8C8, Copy, Any), Leaf("Cut", 0xE8C6, Cut, Any), Leaf("Paste", 0xE77F, Paste, Real && DesktopShell.CanPaste()), Leaf("Copy path", 0xF0E3, CopyPath),
		TaskbarContextMenu.Sep(),
		Leaf("Delete", 0xE74D, () => Delete(false), Any), Leaf("Rename", 0xE8AC, Rename, Any),
		TaskbarContextMenu.Sub("New item", 0xE710, Real ? NewRows() : new object[] { TaskbarContextMenu.Disabled("Nothing can be made here") }),
		FileUndo.Next is string undo ? Leaf("Undo " + undo, 0xE7A7, delegate { FileUndo.Said = Say; FileUndo.Back(); }) : null,
		TaskbarContextMenu.Sep(),
		Leaf("Select all", 0xE8B3, _front.PickAll, _front.Count > 0), Leaf("Select none", 0xE8E6, _front.PickNone, _front.PickedCount > 0), Leaf("Invert selection", 0xE8E6, _front.PickOthers, _front.Count > 0),
		TaskbarContextMenu.Sep(), Leaf("Properties", 0xE946, Properties));

	private ContextMenu ShareMenu81() => Menu(
		Leaf("Share", 0xE72D, Share, Any && _front.Picked.All(e => !e.Folder)),
		Leaf("Compress to ZIP", 0xF012, () => ArchiveTools.CompressTo(Paths, "zip"), Any && ArchiveTools.Available));

	private void HeadMenu(UIElement at)
	{
		ContextMenu m = Menu(_list.Columns.Skip(1).Where(c => c.Kind != FileSort.Where).Select(c => (object?)TaskbarContextMenu.Check(c.Title, c.Shown, on =>
		{
			c.Shown = on;
			KeepColumns();
			_list.View = _list.View;
		})).ToArray());
		m.PlacementTarget = at;
		m.Placement = PlacementMode.MousePoint;
		m.IsOpen = true;
	}

	// i: the tab it was asked for on; below nought: the row itself, or its plus.
	private void TabMenu(int i)
	{
		Tab? t = i >= 0 && i < _tabs.Count ? _tabs[i] : null;
		ContextMenu m = TabMenuOf(t);
		m.PlacementTarget = _strip;
		m.Placement = PlacementMode.MousePoint;
		m.IsOpen = true;
	}

	private ContextMenu TabMenuOf(Tab? t) => Menu(
		Keyed("New tab", 0xE710, "Ctrl+T", () => NewTab((t ?? _tab).Place)),
		Keyed("New window", 0xE78B, "Ctrl+N", () => Open((t ?? _tab).Place)),
		_gone.Count > 0 ? Keyed("Open the closed tab again", 0xE7A7, "Ctrl+Shift+T", TabBack) : null,
		TaskbarContextMenu.Sep(),
		t != null ? Leaf("Move it to a window of its own", 0xE8A7, delegate
		{
			Release(t);
			OpenTab(t, null);
		}, _tabs.Count > 1) : null,
		t != null && !FilePlace.IsMade(t.Place) ? Leaf("Copy path", 0xF0E3, () => CopyThis(t.Place)) : null,
		TaskbarContextMenu.Sep(),
		t != null ? Keyed("Close", 0xE8BB, "Ctrl+W", () => CloseTab(_tabs.IndexOf(t))) : null,
		t != null ? Leaf("Close the others", 0xE8BB, delegate
		{
			_gone.AddRange(_tabs.Where(x => x != t).Select(x => (x, _tabs.IndexOf(x))));
			_tabs.RemoveAll(x => x != t);
			ToTab(t);
			Titles();
		}, _tabs.Count > 1) : null,
		t == null && Kind != StyleKind.Windows11 ? TaskbarContextMenu.Check("Always show the row of tabs", FilesKept.Get("tabs") != "0", on =>
		{
			FilesKept.Set("tabs", on ? null : "0");
			foreach (FilesWindow w in Open_)
			{
				w.Titles();
			}
		}) : null);

	private void SideMenu(string place, bool own)
	{
		if (Choosing)
		{
			return;
		}
		bool made = FilePlace.IsMade(place);
		ContextMenu m = Menu(
			Leaf("Open", 0xE838, () => Go(place)),
			Leaf("Open in a new tab", 0xE710, () => NewTab(place)),
			Leaf("Open in a new window", 0xE78B, () => Open(place)),
			TaskbarContextMenu.Sep(),
			own ? Leaf("Remove from the side", 0xE77A, () => _side.Remove(place)) : null,
			place == FilePlace.Bin ? TaskbarContextMenu.EmptyBinRow() : null,
			!made ? Leaf("Copy path", 0xF0E3, () => FileShell.CopyPath(place, quoted: false)) : null,
			!made ? Leaf("Open terminal here", 0xE756, () => FileShell.TerminalHere(place, powershell: true)) : null,
			place.Length == 3 && Array.Find(FileDrives.Last, d => d.Path == place) is { Type: DriveType.Removable } ? Leaf("Eject", 0xF847, () => FileShell.Verb(place, "eject", null)) : null,
			!made ? TaskbarContextMenu.Sep() : null,
			!made ? Leaf("Properties", 0xE946, () => FileShell.Properties(place)) : null);
		m.PlacementTarget = _side;
		m.Placement = PlacementMode.MousePoint;
		m.IsOpen = true;
	}

	// The folders in a folder, below its arrow in the path.
	private void InsideMenu(string place, UIElement at, double x)
	{
		Task.Run(delegate
		{
			(string Name, string Path)[] all;
			if (place == FilePlace.Computer)
			{
				all = FileDrives.Read().Select(d => (FileDrives.NameOf(d.Path), d.Path)).ToArray();
			}
			else
			{
				try { all = new DirectoryInfo(place).EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = _hidden ? 0 : FileAttributes.Hidden }).Select(d => (d.Name, d.FullName)).OrderBy(d => d.Name, Comparer<string>.Create(FileReader.Names)).ToArray(); }
				catch { all = Array.Empty<(string, string)>(); }
			}
			Dispatcher.BeginInvoke((Action)delegate
			{
				if (all.Length == 0)
				{
					Say("No folders in it");
					return;
				}
				ContextMenu m = Menu(all.Take(60).Select(f => (object?)TaskbarContextMenu.LeafFolderIcon(f.Name.Replace("_", "__"), 0xE8B7, () => Go(f.Path))).ToArray());
				if (all.Length > 60)
				{
					m.Items.Add(Leaf("All " + all.Length.ToString("N0") + "\u2026", 0xE838, () => Go(place)));
				}
				m.PlacementTarget = at;
				m.Placement = PlacementMode.RelativePoint;
				(m.HorizontalOffset, m.VerticalOffset) = (x, ((FrameworkElement)at).ActualHeight + 2.0);
				m.IsOpen = true;
			});
		});
	}

	private void FileMenu(FileList l, FileEntry? e) => FileMenu(l, e, false);

	private void FileMenu(FileList l, FileEntry? e, bool keys)
	{
		Front(l);
		if (!Choosing && !keys && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && e?.Was == null && _tab.Place != FilePlace.Bin)
		{
			NativeMenu(all: true, ground: e == null);   // Shift and the right button: Windows' own at once
			return;
		}
		ContextMenu m = MenuFor(l, e);
		m.PlacementTarget = l;
		if (keys && e != null && l.PlaceOf(e) is Rect at)
		{
			m.Placement = PlacementMode.RelativePoint;
			(m.HorizontalOffset, m.VerticalOffset) = (at.X + Math.Min(40.0, at.Width / 2.0), at.Y + at.Height * 0.7);
		}
		else
		{
			m.Placement = PlacementMode.MousePoint;
			(m.HorizontalOffset, m.VerticalOffset) = (0.0, 0.0);
		}
		m.IsOpen = true;
	}

	private ContextMenu MenuFor(FileList l, FileEntry? e)
	{
		if (Choosing)
		{
			return PickMenu(e);
		}
		Action native = () => NativeMenu(all: false);
		ContextMenu m;
		IReadOnlyList<FileEntry> picked = l.Picked;
		if (e == null)
		{
			m = GroundMenu();
		}
		else if (e.Was != null)
		{
			m = Menu(Leaf("Put back", 0xE7A7, PutBack), TaskbarContextMenu.Sep(), Leaf("Delete for good", 0xE74D, () => Delete(true)), TaskbarContextMenu.EmptyBinRow());
		}
		else if (e.Drive)
		{
			string place = e.Path;
			m = Menu(Leaf("Open", 0xE838, () => Go(place)), Leaf("Open in a new tab", 0xE710, () => NewTab(place)), TaskbarContextMenu.Sep(),
				Leaf("Copy path", 0xF0E3, () => CopyThis(place)), Leaf("Keep it at the side", 0xE718, () => _side.Put(new[] { place }, 999)), Leaf("Open terminal here", 0xE756, () => FileShell.TerminalHere(place, powershell: true)),
				Array.Find(FileDrives.Last, d => d.Path == place) is { Type: DriveType.Removable } ? Leaf("Eject", 0xF847, () => FileShell.Verb(place, "eject", null)) : null,
				Leaf("Full Windows menu", 0xE8FD, native),
				TaskbarContextMenu.Sep(), Leaf("Properties", 0xE946, () => FileShell.Properties(place)));
		}
		else if (picked.Count > 1)
		{
			m = FileContextMenu.Build(new DesktopPick(e.Path, e.Folder, picked.Select(p => p.Path).ToArray()), native, Properties, Rename);
		}
		else
		{
			m = FileContextMenu.Build(e.Path, e.Folder, () => OpenOne(e, false), native, new FileContextMenu.Here(() => l.Rename(e), e.Folder ? () => NewTab(e.Path) : null, e.Folder ? () => Open(e.Path) : null, e.Folder ? () => _side.Put(new[] { e.Path }, 999) : null, () => FileBrowser.InWindows(Path.GetDirectoryName(e.Path) ?? "", e.Path), Finding ? () => Go(e.In, e.Name) : null));
		}
		return m;
	}

	private ContextMenu GroundMenu()
	{
		if (_tab.Place == FilePlace.Bin)
		{
			return Menu(TaskbarContextMenu.EmptyBinRow(), TaskbarContextMenu.Sep(), TaskbarContextMenu.Sub("Sort by", 0xE8CB, SortRows()), TaskbarContextMenu.Sub("View", 0xE80A, ViewRows()), Leaf("Refresh", 0xE72C, () => Reload()), TaskbarContextMenu.Sep(), Leaf("Properties", 0xE946, Properties));
		}
		return Menu(
			TaskbarContextMenu.Sub("View", 0xE80A, ViewRows()), TaskbarContextMenu.Sub("Sort by", 0xE8CB, SortRows()), Leaf("Refresh", 0xE72C, () => Reload()),
			TaskbarContextMenu.Sep(),
			Leaf("Paste", 0xE77F, Paste, Real && DesktopShell.CanPaste()),
			Real && DesktopShell.CanPaste() ? Leaf("Paste as shortcuts", 0xE71B, PasteLinks) : null,
			FileUndo.Next is string undo ? Leaf("Undo " + undo, 0xE7A7, delegate { FileUndo.Said = Say; FileUndo.Back(); }) : null,
			FileUndo.NextAgain is string again ? Leaf("Redo " + again, 0xE7A6, delegate { FileUndo.Said = Say; FileUndo.Again(); }) : null,
			Real ? TaskbarContextMenu.Sub("New", 0xE710, NewRows()) : null,
			TaskbarContextMenu.Sep(),
			Real ? Leaf("Copy path", 0xF0E3, () => CopyThis(_tab.Place)) : null,
			Real ? Leaf("Keep this folder at the side", 0xE718, () => _side.Put(new[] { _tab.Place }, 999)) : null,
			Real ? Leaf("Open terminal here", 0xE756, () => FileShell.TerminalHere(_tab.Place, powershell: true)) : null,
			_tab.Place == FilePlace.Computer ? Leaf("Connect a network drive\u2026", 0xE8CE, () => TaskbarContextMenu.LaunchWith("rundll32.exe", "shell32.dll,SHHelpShortcuts_RunDLL Connect")) : null,
			_tab.Place == FilePlace.Computer ? Leaf("Disk Management", 0xEDA2, () => TaskbarContextMenu.Launch("diskmgmt.msc")) : null,
			Leaf("Show in Windows' File Explorer", 0xEC50, InWindows),
			Leaf("Full Windows menu", 0xE8FD, () => NativeMenu(all: false, ground: true)),
			TaskbarContextMenu.Sep(),
			Leaf("Properties", 0xE946, Properties));
	}

	private void PasteLinks()
	{
		string[] files;
		try { files = Clipboard.ContainsFileDropList() ? Clipboard.GetFileDropList().Cast<string>().ToArray() : Array.Empty<string>(); }
		catch { files = Array.Empty<string>(); }
		if (files.Length > 0)
		{
			Expect();
			FilesDrag.Drop(files, _tab.Place, DragDropEffects.Link);
		}
	}

	// ----- the view by columns: each folder opens beside the one it is in

	private void NoColumns()
	{
		if (_columns.Count == 0 && _columnRoom == null)
		{
			return;
		}
		foreach (FileWatch w in _columnWatches)
		{
			w.Dispose();
		}
		_columnWatches.Clear();
		_columns.Clear();
		if (_columnRoom != null)
		{
			_host.Children.Remove(_columnArea);
			(_columnArea, _columnRoom, _columnRow, _columnBar) = (null, null, null, null);
		}
		_list.Visibility = Visibility.Visible;
		_front = _list;
	}

	private void Front(FileList l)
	{
		if (_front != l)
		{
			_front = l;
			foreach (FileList c in _columns)
			{
				c.Again();
			}
			Status();
		}
	}

	private void ShowColumns(string place, string? pick, bool again)
	{
		_zoom.Visibility = Visibility.Hidden;
		_watch?.Dispose();
		_watch = null;
		if (_columnRoom == null)
		{
			ColumnRoom();
			_host.Children.Add(_columnArea!);
			_list.Visibility = Visibility.Collapsed;
		}
		// it begins at the folder of the side that this one is in, or at the drive
		List<string> way = FilePlace.Way(place).Where(p => !FilePlace.IsMade(p)).ToList();
		List<string> own = FilesKept.Favourites();
		int begin = _columns.Count > 0 && way.FindIndex(p => Same(p, _columns[0].Data.Place)) is >= 0 and int had ? had : Math.Max(0, way.FindLastIndex(p => own.Contains(p, StringComparer.OrdinalIgnoreCase)));
		way = way.Skip(begin).ToList();
		int same = 0;
		while (same < way.Count && same < _columns.Count && Same(_columns[same].Data.Place, way[same]))
		{
			same++;
		}
		Cut(same);
		for (int i = 0; i < way.Count; i++)
		{
			string? on = i + 1 < way.Count ? Path.GetFileName(way[i + 1]) : pick;
			if (i < same)
			{
				if (again)
				{
					ReadColumn(_columns[i], way[i], on != null && i + 1 < way.Count ? null : on);
				}
				else if (on != null && _columns[i].Focused?.Name != on)
				{
					_quiet = true;
					_columns[i].Pick(on, show: true);
					_quiet = false;
				}
			}
			else
			{
				AddColumn(way[i], on);
			}
		}
		if (_columns.Count > 0 && (!again || !_columns.Contains(_front)))
		{
			_front = _columns[^1];
		}
		if (!again && IsActive && !Typing)
		{
			_front.TakeKeys();
		}
		Status();
	}

	// The row of columns, and below it the bar that moves it sideways when there are more than fit.
	private void ColumnRoom()
	{
		_columnRow = new StackPanel { Orientation = Orientation.Horizontal };
		ScrollViewer room = _columnRoom = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _columnRow, Focusable = false, CanContentScroll = false, Template = PcSettingsWindow.HubScrollViewerTemplate };
		ScrollBar bar = _columnBar = Sheet.Bar(false);
		(bar.Height, bar.VerticalAlignment, bar.Visibility) = (16.0, VerticalAlignment.Stretch, Visibility.Visible);
		System.Windows.Automation.AutomationProperties.SetName(bar, "Move between the columns");
		FilesButton all = new FilesButton(_look, 0xE9A6, "", "Show all columns side by side", ColumnsSideBySide) { SignSize = 12.0, Width = 26.0, Height = 20.0, Margin = new Thickness(4.0, 0.0, 2.0, 0.0), VerticalAlignment = VerticalAlignment.Bottom };
		DockPanel foot = new DockPanel { Height = 22.0, Visibility = Visibility.Collapsed, Background = Brushes.Transparent };
		DockPanel.SetDock(all, Dock.Right);
		foot.Children.Add(all);
		foot.Children.Add(bar);
		room.ScrollChanged += (_, e) =>
		{
			if (!ReferenceEquals(e.OriginalSource, room))
			{
				return;
			}
			_columnBarSet = true;
			(bar.Maximum, bar.ViewportSize, bar.LargeChange, bar.SmallChange, bar.Value) = (room.ScrollableWidth, room.ViewportWidth, Math.Max(80.0, room.ViewportWidth * 0.7), 60.0, room.HorizontalOffset);
			_columnBarSet = false;
			foot.Visibility = room.ScrollableWidth > 0.5 ? Visibility.Visible : Visibility.Collapsed;
		};
		bar.ValueChanged += delegate
		{
			if (!_columnBarSet)
			{
				Frames.Stop(ColumnsGlide);
				_columnsAt.Jump(bar.Value);
				room.ScrollToHorizontalOffset(Math.Round(bar.Value));
			}
		};
		// what the keys reach comes into view in the same manner as a new column
		_columnRow.RequestBringIntoView += (_, e) =>
		{
			e.Handled = true;
			if (e.TargetObject is DependencyObject to && _columnRow?.Children.OfType<Grid>().FirstOrDefault(c => c.IsAncestorOf(to)) is Grid column)
			{
				double left = column.TransformToAncestor(_columnRow).Transform(default).X, right = left + column.ActualWidth, at = _columnsAt.Resting ? room.HorizontalOffset : _columnsAt.Target;
				ColumnsTo(left < at ? left : right > at + room.ViewportWidth ? right - room.ViewportWidth : at);
			}
		};
		_columnArea = new Grid();
		_columnArea.RowDefinitions.Add(new RowDefinition());
		_columnArea.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		_columnArea.Children.Add(room);
		_columnArea.Children.Add(foot);
		Grid.SetRow(foot, 1);
		// over the bar the wheel moves the row, with Shift everywhere
		_columnArea.MouseWheel += (_, e) =>
		{
			e.Handled = true;
			ColumnsBy(-e.Delta);
		};
	}

	private void ColumnsBy(double by)
	{
		if (_columnRoom is { } room)
		{
			ColumnsTo((_columnsAt.Resting ? room.HorizontalOffset : _columnsAt.Target) + by);
		}
	}

	// Every column narrow enough to be seen at the same time.
	private void ColumnsSideBySide()
	{
		if (_columnRoom is { } room && _columns.Count > 0)
		{
			double each = Math.Max(120.0, Math.Floor(room.ViewportWidth / _columns.Count));
			foreach (Grid c in _columnRow!.Children.OfType<Grid>())
			{
				c.Width = each;
			}
		}
	}

	internal (double At, double Most, bool Bar) QaColumnsAt => (_columnRoom!.HorizontalOffset, _columnRoom.ScrollableWidth, _columnBar!.IsVisible);

	internal double QaColumnsRoom => _columnRoom!.ViewportWidth;

	internal void QaColumnsBar(double to) => _columnBar!.Value = to;

	internal void QaColumnsBy(double by) => ColumnsBy(by);

	internal void QaColumnsAll() => ColumnsSideBySide();

	private bool _quiet;

	private static bool Same(string a, string b) => string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

	private void Cut(int keep)
	{
		while (_columns.Count > keep)
		{
			_columnRow!.Children.RemoveAt(_columnRow.Children.Count - 1);
			_columns.RemoveAt(_columns.Count - 1);
			_columnWatches[^1].Dispose();
			_columnWatches.RemoveAt(_columnWatches.Count - 1);
		}
	}

	private double _columnWidth;

	private double ColumnWidth
	{
		get => _columnWidth > 0.0 ? _columnWidth : _columnWidth = double.TryParse(FilesKept.Get("column width"), out double w) ? Math.Clamp(w, 120.0, 900.0) : 226.0;
		set => _columnWidth = value;
	}

	internal double QaColumnWidth(int i, double? to = null)
	{
		Grid c = (Grid)_columnRow!.Children[i];
		Grip g = c.Children.OfType<Grip>().First();
		if (to is double w)
		{
			g.To(w, false);
			g.Kept!();
		}
		return c.Width;
	}

	internal double QaColumnFits(int i)
	{
		Grid c = (Grid)_columnRow!.Children[i];
		c.Children.OfType<Grip>().First().Twice!();
		return c.Width;
	}

	private FileList AddColumn(string place, string? pick)
	{
		FileList l = NewList();
		l.Chevrons = true;
		l.View = FileView.Details;
		l.Data = new FileReader.Listing(place, Array.Empty<FileEntry>(), Array.Empty<FileReader.Group>(), null, 0.0);
		l.Empty = "";
		// each column is as wide as its right edge is drawn; the next one begins with the width that was given last
		Grid b = new Grid { Width = ColumnWidth };
		l.Margin = new Thickness(0.0, 0.0, 1.0, 0.0);
		b.Children.Add(l);
		b.Children.Add(new Grip(this, _look.Line, _look.Ink2)
		{
			HorizontalAlignment = HorizontalAlignment.Right,
			Margin = new Thickness(0.0, 0.0, -4.0, 0.0),
			Line = 3.0,
			ToolTip = "Drag to change the width, with Shift for all columns. Two clicks fit it to the names.",
			Now = () => b.Width,
			To = (w, all) =>
			{
				ColumnWidth = w = Math.Clamp(w, 120.0, 900.0);
				foreach (Grid c in all ? _columnRow!.Children.OfType<Grid>() : new[] { b })
				{
					c.Width = w;
				}
			},
			Kept = () => FilesKept.Set("column width", ColumnWidth.ToString("0")),
			Twice = () => b.Width = Math.Clamp(Math.Ceiling(l.Wants()), 120.0, 640.0)
		});
		System.Windows.Controls.Panel.SetZIndex(b, 1000 - _columns.Count);   // (the edge reaches a little over the next column)
		_columns.Add(l);
		_columnRow!.Children.Add(b);
		_columnWatches.Add(new FileWatch(place, Dispatcher, () => 300.0, delegate { ReadColumn(l, place, null); }));
		ReadColumn(l, place, pick);
		Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)ColumnsToEnd);
		return l;
	}

	// The newest column comes into view: gliding, from where the row stands.
	private readonly Spring _columnsAt = new Spring(0.0, 0.2, 1.0, 0.4);

	private void ColumnsToEnd()
	{
		if (_columnRoom is not { } room)
		{
			return;
		}
		if (_columns.Count < 2)
		{
			room.ScrollToRightEnd();
			return;
		}
		ColumnsTo(room.ScrollableWidth);
	}

	private void ColumnsTo(double to)
	{
		if (_columnRoom is not { } room)
		{
			return;
		}
		to = Math.Clamp(to, 0.0, room.ScrollableWidth);
		if (!Motion.Enabled || !IsVisible)
		{
			_columnsAt.Jump(to);
			room.ScrollToHorizontalOffset(to);
			return;
		}
		if (_columnsAt.Resting)
		{
			_columnsAt.Jump(room.HorizontalOffset);
		}
		_columnsAt.Go(to, MacSprings.Of27.Move);
		Frames.Run(ColumnsGlide);
	}

	private bool ColumnsGlide(double dt)
	{
		if (_columnRoom is not { } room || _over)
		{
			_columnsAt.Jump(0.0);
			return false;
		}
		bool more = _columnsAt.Step(dt);
		room.ScrollToHorizontalOffset(Math.Round(_columnsAt.Value));
		return more;
	}

	private void ReadColumn(FileList l, string place, string? pick, bool rename = false)
	{
		FileReader.Wish wish = WishNow();
		bool again = l.Count > 0;
		Task.Run(() => FileReader.Read(place, wish, CancellationToken.None)).ContinueWith(t => Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate
		{
			if (t.IsCompletedSuccessfully && !_over && _columns.Contains(l))
			{
				_quiet = true;
				l.Show(t.Result, again, 0.0, pick);
				_quiet = false;
				if (_columns.IndexOf(l) is int i && i + 1 < _columns.Count && !Array.Exists(t.Result.All, e => e.Folder && Same(e.Path, _columns[i + 1].Data.Place)))
				{
					Gone(l, _columns[i + 1]);
				}
				if (rename && l.Focused is FileEntry e)
				{
					l.Rename(e);
				}
				Status();
			}
		}));
	}

	// The folder that was open beside a column is not among its names now. When it is not on the disk either (deleted, renamed),
	// its column goes: what is pasted or made next belongs to the folder that is left.
	private void Gone(FileList l, FileList beside)
	{
		string place = beside.Data.Place;
		Task.Run(() => Directory.Exists(place)).ContinueWith(t => Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate
		{
			int i = _columns.IndexOf(l);
			if (_over || !t.IsCompletedSuccessfully || t.Result || i < 0 || i + 1 >= _columns.Count || _columns[i + 1] != beside)
			{
				return;
			}
			ColumnPicked(l);
			if (!_columns.Contains(_front))
			{
				Front(l);
			}
		}));
	}

	// A folder chosen in a column shows beside it; a file ends the row.
	private void ColumnPicked(FileList l)
	{
		int i = _columns.IndexOf(l);
		if (_quiet || i < 0)
		{
			return;
		}
		FileEntry? one = l.PickedCount == 1 ? l.Picked[0] : null;
		if (one is { Folder: true } && i + 1 < _columns.Count && Same(_columns[i + 1].Data.Place, one.Path))
		{
			return;
		}
		Cut(i + 1);
		if (one is { Folder: true })
		{
			AddColumn(one.Path, null);
		}
		_tab.Place = one is { Folder: true } ? one.Path : l.Data.Place;
		Titles();
	}

	private void StepColumn(int way)
	{
		int i = _columns.IndexOf(_front) + way;
		if (i < 0 || i >= _columns.Count)
		{
			return;
		}
		FileList l = _columns[i];
		if (way < 0)
		{
			// the folder one comes from stays chosen, and what was beside it goes
			Cut(i + 2);
			_columns[i + 1].PickNone();
		}
		l.TakeKeys();
		Front(l);
		if (l.PickedCount == 0)
		{
			l.Move(1);
		}
	}
}
