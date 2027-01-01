#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Win81Layer;

// What one does with what was found.
internal sealed partial class SeekWindow
{
	private const int Much = 5000;   // more at once is a mistake: nothing opens, copies or deletes as many names

	// The tests: what would have been done, and to what. Nothing is touched then.
	internal Action<string, IReadOnlyList<string>>? QaDo;

	private List<string> Paths()
	{
		SeekBase? b = _list.V?.Base;
		return b == null ? new List<string>() : _list.Picked(Much + 1).Where(b.Alive).Select(r => b.Path(r)).Where(p => p != null).Select(p => p!).ToList();
	}

	// The paths of what is chosen, and nothing when they are too many, or when one of them would reach another file (bare: as text only, where
	// that does not matter).
	private bool Some(out List<string> paths, bool bare = false)
	{
		paths = Paths();
		if (paths.Count > Much)
		{
			Say("That is too many at once. Choose up to " + Much.ToString("N0", CultureInfo.CurrentCulture) + ", or export the list (Ctrl+E).");
			return false;
		}
		if (!bare && FileShell.Odd(paths) is string odd)
		{
			Say(odd, 6.0);
			return false;
		}
		return paths.Count > 0;
	}

	private void Do(string what, List<string> paths, Action act)
	{
		if (QaDo != null)
		{
			QaDo(what, paths);
			return;
		}
		act();
	}

	private Action? _wait;   // Enter was faster than the answer: what it is to do with the first row when that comes, and only for the same words

	// Enter in the field: with what is chosen, otherwise with the first row.
	private void Entered(Action act)
	{
		if (_list.Picks.Count > 0 && _settled)
		{
			act();
		}
		else
		{
			WithFirst(act);
		}
	}

	private void WithFirst(Action act)
	{
		if (!_settled && (_list.V == null || !_list.V.For.Same(Wish)))
		{
			_wait = act;
			return;
		}
		if (_list.Count > 0)
		{
			_list.Take(0, false, false);
			act();
		}
	}

	// The one of the chosen ones that was touched last, or the first of them; -1: none that can be seen.
	private int One => _list.Focus_ >= 0 && _list.Picks.Has(_list.Focus_) && _list.V?.RowOf(_list.Focus_) >= 0 ? _list.Focus_ : _list.Picked(1).FirstOrDefault(-1);

	private void OpenPicked()
	{
		if (!Some(out List<string> paths))
		{
			return;
		}
		void All() => Do("open", paths, () => paths.ForEach(FileShell.Open));
		if (paths.Count > 15)
		{
			Ask("Open " + paths.Count + " files at once?", ("Open all", All));
			return;
		}
		All();
	}

	private void ShowPicked()
	{
		if (Some(out List<string> paths))
		{
			Do("show", paths.Take(1).ToList(), () =>
			{
				if (!FileBrowser.TryShowLocation(paths[0]))
				{
					ShellLaunch.Run(delegate { FileShell.RevealInExplorer(paths[0]); });
				}
			});
		}
	}

	private void Peek()
	{
		if (_handle != 0 && QuickLook.LooksAt(_handle))
		{
			QuickLook.Close();
			return;
		}
		if (Some(out List<string> paths))
		{
			Do("look", paths, () => QuickLook.Look(paths, _handle));
		}
	}

	private void Copy(bool cut)
	{
		if (Some(out List<string> paths))
		{
			Do(cut ? "cut" : "copy", paths, () =>
			{
				if (cut) FileShell.Cut(paths); else FileShell.Copy(paths);
			});
		}
	}

	private void CopyPaths()
	{
		if (Some(out List<string> paths, bare: true))
		{
			Do("path", paths, () => FileShell.CopyPaths(paths, quoted: false));
			Say(paths.Count == 1 ? "The path is copied." : paths.Count + " paths are copied.", 2.0);
		}
	}

	// Results come from everywhere: more than one, or something of Windows or of a program, is asked about first.
	private void Delete(bool forever)
	{
		if (!Some(out List<string> paths))
		{
			return;
		}
		SeekBase b = _list.V!.Base;
		bool strange = _list.Picked(Much).Any(r => PlaceOf(b, r) is NamesFile.System or NamesFile.Programs or NamesFile.Deep) || paths.Any(Theirs);
		void All() => Do(forever ? "delete for good" : "recycle", paths, () =>
		{
			FileShell.Recycle(paths, forever);
			_engine.Soon();
		});
		if (forever || (paths.Count == 1 && !strange))
		{
			All();   // (for good: Windows asks)
			return;
		}
		string what = paths.Count == 1 ? "\u201C" + Path.GetFileName(paths[0]) + "\u201D" : paths.Count.ToString("N0", CultureInfo.CurrentCulture) + " files";
		Ask((strange ? paths.Count == 1 ? "It belongs to Windows or to a program. " : "Some belong to Windows or to programs. " : "") + "Move " + what + " to the Recycle Bin?", ("To the Recycle Bin", All));
	}

	// In a folder at the top of a drive that is not the user's. The mark of the file does not tell it always: a cache, or AppData, is marked
	// as that also inside Windows, and ProgramData as AppData is.
	private static bool Theirs(string path)
	{
		int end = path.IndexOf('\\', 3);
		return NamesFile.PlaceIn(NamesFile.Own, Encoding.UTF8.GetBytes(end < 0 ? path.Substring(3) : path.Substring(3, end - 3)), root: true) != NamesFile.Own;
	}

	private static unsafe byte PlaceOf(SeekBase b, int r) => r >= b.Total ? b.Items[r - b.Total].Place : b.DriveOf(r) is SeekBase.Drive d ? d.Names.Traits[r - d.Base].Place : (byte)0;

	private void Rename()
	{
		int n = One;
		if (n < 0 || _list.V!.Base.Path(n) is not string path)
		{
			return;
		}
		if (FileShell.Odd(new[] { path }) is string odd)
		{
			Say(odd, 6.0);
			return;
		}
		_list.Edit(n, name => Do("rename to " + name, new List<string> { path }, () => Task.Run(() => FileShell.TryRename(path, name)).ContinueWith(t => Dispatcher.BeginInvoke((Action)delegate
		{
			if (!IsOver)
			{
				if (t.Exception?.GetBaseException().Message is string wrong || (wrong = t.Result!) != null)
				{
					Say(wrong, 6.0);
				}
				_engine.Soon();
			}
		}), TaskScheduler.Default)));
	}

	private void Properties()
	{
		if (Some(out List<string> paths))
		{
			Do("properties", paths, () =>
			{
				if (paths.Count == 1)
				{
					FileShell.Properties(paths[0]);
				}
				else
				{
					System.Drawing.Point at = System.Windows.Forms.Cursor.Position;
					WindowsMenu.Show(paths, ground: false, at.X, at.Y, all: false, "properties");   // one window for all of them
				}
			});
		}
	}

	private void DragOut()
	{
		if (Some(out List<string> paths))
		{
			Do("drag", paths, () => _list.DragOut(paths.ToArray(), _list.Picked(3)));
			_engine.Soon();
		}
	}

	private ContextMenu? RowMenu()
	{
		if (!Some(out List<string> paths))
		{
			return null;
		}
		System.Drawing.Point at = System.Windows.Forms.Cursor.Position;
		int first = One;
		SeekBase b = _list.V!.Base;
		if (first < 0 || b.Path(first) is not string path)
		{
			return null;
		}
		bool folder = b.Folder(first);
		void Native() => WindowsMenu.Show(paths, ground: false, at.X, at.Y, System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Shift));
		return paths.Count > 1
			? FileContextMenu.Build(new DesktopPick(path, folder, paths), Native, Properties, delete: Delete)
			: FileContextMenu.Build(path, folder, OpenPicked, Native, new FileContextMenu.Here(Rename, null, null, null, () => FileBrowser.InWindows(Path.GetDirectoryName(path) ?? "", path), ShowPicked, Delete));
	}

	private ContextMenu MoreMenu() => Menu(
		TaskbarContextMenu.Leaf("Export the list\u2026", 0xEDE1, AskExport),
		TaskbarContextMenu.Leaf("Choose all", 0xE8B3, delegate { _list.PickAll(); _list.Keys.Focus(); }),
		TaskbarContextMenu.Sep(),
		TaskbarContextMenu.Sub("Sort by", 0xE8CB, new[] { (SeekSort.Best, "Best first"), (SeekSort.Name, "Name"), (SeekSort.Folder, "Folder"), (SeekSort.Size, "Size"), (SeekSort.Changed, "Changed"), (SeekSort.Kind, "Kind") }.Select(s => (object)TaskbarContextMenu.Choice(s.Item2, _list.Sort == s.Item1, delegate { _list.SortBy(s.Item1); })).ToArray()),
		TaskbarContextMenu.Leaf("Words for searching", 0xE897, Help));

	// ----- the list as a file

	private void AskExport()
	{
		if (_list.V is not { Count: > 0 })
		{
			return;
		}
		Microsoft.Win32.SaveFileDialog f = new Microsoft.Win32.SaveFileDialog { Title = "Export the list", FileName = "Files " + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".csv", Filter = "Table (*.csv)|*.csv|Paths only (*.txt)|*.txt", AddExtension = true };
		if (f.ShowDialog(this) == true)
		{
			Export(f.FileName);
		}
	}

	// The chosen ones when there are several, otherwise all.
	internal Task Export(string file, Stream? qa = null)
	{
		SeekEngine.View v = _list.V!.Hold();
		bool table = !file.EndsWith(".txt", StringComparison.OrdinalIgnoreCase), some = _list.Picks.Count > 1;
		List<int>? picked = some ? _list.Picked() : null;
		int all = picked?.Count ?? v.Count;
		string was = _state;
		(_state, string doing) = ("Writing the list\u2026", "");
		Tell();
		return Task.Run(() =>
		{
			long began = Environment.TickCount64;
			using StreamWriter w = qa != null ? new StreamWriter(qa, new UTF8Encoding(true), 1 << 16, leaveOpen: true) : new StreamWriter(file, false, new UTF8Encoding(true), 1 << 16);
			if (table)
			{
				w.WriteLine("Name,Folder,Size,Changed,Kind");
			}
			for (int i = 0; i < all && !IsOver; i++)
			{
				int r = picked != null ? picked[i] : v.At(i);
				if (r < 0 || v.Base.Way(v.Base.DriveOf(r), v.Base.Parent(r)) is not string way)
				{
					continue;
				}
				string name = v.Base.Name(r);
				if (!table)
				{
					w.WriteLine(way.Length == 3 ? way + name : way + "\\" + name);
					continue;
				}
				SeekVolume.Seen s = v.Base.Fact(r, out _);
				bool folder = v.Base.Folder(r);
				w.WriteLine(string.Join(',', Sheet.Csv(name), Sheet.Csv(way), folder ? "" : s.Size.ToString(CultureInfo.InvariantCulture), s.When == 0u ? "" : SeekVolume.Time(s.When).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), folder ? "Folder" : Sheet.Csv(SeekSearch.KindOf(SeekSearch.Ending(name)))));
			}
		}).ContinueWith(t => Dispatcher.BeginInvoke(DispatcherPriority.Normal, (Action)delegate
		{
			v.Dispose();
			if (!IsOver)
			{
				_state = was;
				Tell();
				Say(t.Exception?.GetBaseException() is Exception ex ? "The list could not be written: " + ex.Message : RegText.Many(all, "line", "lines") + " written to \u201C" + Path.GetFileName(file) + "\u201D.", 5.0);
			}
		}), TaskScheduler.Default);
	}
}
