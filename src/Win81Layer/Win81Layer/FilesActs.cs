#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Win81Layer;

// What the launcher last did with files, and the way back: Ctrl+Z in a window of files. Only what can be put back exactly as it
// was is remembered: when a file took the place of another one, Windows has let go of the old one, and nothing is promised.
internal static class FileUndo
{
	internal sealed record Step(string What, Func<string?> Back);

	private static readonly LinkedList<Step> Steps = new LinkedList<Step>();

	private static bool _backwards;

	internal static string? Next
	{
		get { lock (Steps) { return Steps.Last?.Value.What; } }
	}

	internal static Action<string>? Said;   // the window in front hears what came of it

	private static void Add(string what, Func<string?> back)
	{
		if (_backwards)
		{
			return;
		}
		lock (Steps)
		{
			Steps.AddLast(new Step(what, back));
			if (Steps.Count > 30)
			{
				Steps.RemoveFirst();
			}
		}
	}

	internal static void Renamed(string from, string to) => Add("rename", () => FileShell.TryRename(to, Path.GetFileName(from)));

	internal static void Made(string path, bool folder) => Add(folder ? "new folder" : "new file", () =>
	{
		if (There(path))
		{
			FileShell.RecycleNow(new[] { path }, false);
		}
		return null;
	});

	internal static void Copied(IReadOnlyList<string> made)
	{
		if (made.Count > 0)
		{
			Add(made.Count == 1 ? "copy" : "copy of " + made.Count + " items", () =>
			{
				FileShell.RecycleNow(made.Where(There).ToArray(), false);
				return null;
			});
		}
	}

	internal static void Moved(IReadOnlyList<(string From, string To)> moved)
	{
		if (moved.Count > 0)
		{
			Add(moved.Count == 1 ? "move" : "move of " + moved.Count + " items", () =>
			{
				(string From, string To)[] can = moved.Where(m => There(m.To) && !There(m.From)).ToArray();
				foreach (string dir in can.Select(m => Path.GetDirectoryName(m.From)!).Distinct(StringComparer.OrdinalIgnoreCase))
				{
					Directory.CreateDirectory(dir);
				}
				FileShell.MoveEach(can.Select(m => (m.To, m.From)).ToArray());
				return can.Length < moved.Count ? (moved.Count - can.Length) + " could not go back: something else is in their place, or they are gone." : null;
			});
		}
	}

	internal static void Recycled(IReadOnlyList<string> paths)
	{
		if (paths.Count > 0)
		{
			Add(paths.Count == 1 ? "delete" : "delete of " + paths.Count + " items", () =>
			{
				int left = paths.Count(p => !PutBack(FileBin.Kept(p), p));
				return left > 0 ? left + " could not come back: no longer in the Recycle Bin, or something else is in their place." : null;
			});
		}
	}

	internal static bool There(string path) => File.Exists(path) || Directory.Exists(path);

	// Out of the Recycle Bin, to where it was.
	internal static bool PutBack(string? kept, string was)
	{
		if (kept == null || There(was))
		{
			return false;
		}
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(was)!);
			bool folder = Directory.Exists(kept);
			if (folder)
			{
				Directory.Move(kept, was);
			}
			else
			{
				File.Move(kept, was);
			}
			FileBin.Forget(kept);
			FileShell.Appeared(was, folder);
			return true;
		}
		catch (Exception ex)
		{
			Logger.Log("Files: put back: " + ex.Message);
			return false;
		}
	}

	internal static void Back()
	{
		Step? s;
		lock (Steps)
		{
			s = Steps.Last?.Value;
			if (s != null)
			{
				Steps.RemoveLast();
			}
		}
		if (s == null)
		{
			Said?.Invoke("Nothing to undo");
			return;
		}
		FileShell.Work("undo " + s.What, delegate
		{
			string? trouble;
			_backwards = true;
			try { trouble = s.Back(); }
			finally { _backwards = false; }
			Application.Current?.Dispatcher.BeginInvoke((Action)(() => Said?.Invoke(trouble ?? "Undone: " + s.What)));
		});
	}

	internal static string? QaBack()
	{
		Step? s;
		lock (Steps)
		{
			s = Steps.Last?.Value;
			if (s != null)
			{
				Steps.RemoveLast();
			}
		}
		_backwards = true;
		try { return s == null ? "nothing" : s.Back(); }
		finally { _backwards = false; }
	}

	internal static void QaClear()
	{
		lock (Steps) { Steps.Clear(); }
	}
}

// Files dragged out of a window of ours and into it.
internal static class FilesDrag
{
	internal static bool Going { get; private set; }

	internal static void Begin(FrameworkElement from, FileList list)
	{
		IReadOnlyList<FileEntry> picked = list.Picked;
		string[] paths = picked.Where(e => e.Was == null).Select(e => e.Path).ToArray();
		if (paths.Length == 0 || picked.Any(e => e.Drive))
		{
			return;
		}
		DataObject data = new DataObject();
		data.SetData(DataFormats.FileDrop, paths);
		data.SetData(DataFormats.UnicodeText, string.Join("\r\n", paths));
		Ghost ghost = new Ghost(list, picked);
		GiveFeedbackEventHandler follow = delegate { ghost.Follow(); };
		QueryContinueDragEventHandler more = delegate { ghost.Follow(); };
		from.GiveFeedback += follow;
		from.QueryContinueDrag += more;
		Going = true;
		try
		{
			ghost.Show();
			ghost.Follow();
			DragDrop.DoDragDrop(from, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
		}
		catch (Exception ex)
		{
			Logger.Log("Files: drag: " + ex.Message);
		}
		finally
		{
			Going = false;
			from.GiveFeedback -= follow;
			from.QueryContinueDrag -= more;
			ghost.Close();
		}
	}

	internal static string[] PathsOf(IDataObject data)
	{
		try
		{
			return data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] f ? f : Array.Empty<string>();
		}
		catch
		{
			return Array.Empty<string>();
		}
	}

	internal static DragDropEffects Effect(DragEventArgs e, string[] files, string? target) => Effect(e.KeyStates, e.AllowedEffects, files, target);

	// Within a drive files move, to another one they are copied; Ctrl copies, Shift moves, Alt makes a shortcut.
	internal static DragDropEffects Effect(DragDropKeyStates keys, DragDropEffects allowed, string[] files, string? target)
	{
		if (target == null || files.Length == 0 || target == FilePlace.Computer)
		{
			return DragDropEffects.None;
		}
		if (target == FilePlace.Bin)
		{
			return files.All(f => f.Length > 3) && allowed.HasFlag(DragDropEffects.Move) ? DragDropEffects.Move : DragDropEffects.None;
		}
		string into = target.TrimEnd('\\') + "\\";
		if (files.Any(f => into.StartsWith(f.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)))
		{
			return DragDropEffects.None;   // a folder into itself
		}
		bool ctrl = keys.HasFlag(DragDropKeyStates.ControlKey), shift = keys.HasFlag(DragDropKeyStates.ShiftKey), alt = keys.HasFlag(DragDropKeyStates.AltKey);
		bool here = files.All(f => string.Equals(Path.GetDirectoryName(f.TrimEnd('\\')), target.Length > 3 ? target.TrimEnd('\\') : target, StringComparison.OrdinalIgnoreCase));
		DragDropEffects want = alt || (ctrl && shift) ? DragDropEffects.Link : ctrl ? DragDropEffects.Copy : shift ? DragDropEffects.Move
			: files.All(f => string.Equals(Path.GetPathRoot(f), Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase)) ? DragDropEffects.Move : DragDropEffects.Copy;
		if (here && want == DragDropEffects.Move)
		{
			return DragDropEffects.None;
		}
		return allowed.HasFlag(want) ? want : allowed.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy : allowed.HasFlag(DragDropEffects.Move) && !here ? DragDropEffects.Move : DragDropEffects.None;
	}

	internal static void Drop(string[] files, string target, DragDropEffects how)
	{
		if (target == FilePlace.Bin)
		{
			FileShell.Recycle(files);
		}
		else if (how == DragDropEffects.Link)
		{
			FileShell.Work("shortcuts", delegate { FileShell.LinksIn(files, target); });
		}
		else
		{
			FileShell.Work("drop into " + target, delegate { FileShell.Bring(files, target, how == DragDropEffects.Move); });
		}
	}

	// What is being dragged, beside the pointer.
	private sealed class Ghost : Window
	{
		private nint _h;

		internal Ghost(FileList list, IReadOnlyList<FileEntry> files)
		{
			WindowStyle = WindowStyle.None;
			AllowsTransparency = true;
			Background = Brushes.Transparent;
			ShowInTaskbar = false;
			ShowActivated = false;
			Topmost = true;
			IsHitTestVisible = false;
			ResizeMode = ResizeMode.NoResize;
			SizeToContent = SizeToContent.WidthAndHeight;
			Left = Top = -4000.0;
			FilesLook k = list.Look;
			Grid all = new Grid { Opacity = 0.92 };
			for (int i = Math.Min(files.Count, 3) - 1; i >= 0; i--)
			{
				all.Children.Add(new Image { Source = list.Pictures.Of(files[i], 48) ?? files[i].Picture, Width = 48.0, Height = 48.0, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(i * 5.0, i * 5.0, 0.0, 0.0) });
			}
			if (files.Count > 1)
			{
				all.Children.Add(new Border { Background = k.Accent, CornerRadius = new CornerRadius(9.0), Height = 18.0, MinWidth = 18.0, Padding = new Thickness(5.0, 0.0, 5.0, 0.0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
					Child = new TextBlock { Text = files.Count.ToString(), FontFamily = k.Face.FontFamily, FontSize = 11.5, Foreground = k.Pal.SelectedInk ?? Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
			}
			all.Width = all.Height = 64.0;
			Content = all;
			SourceInitialized += delegate
			{
				_h = new WindowInteropHelper(this).Handle;
				SetWindowLong(_h, -20, GetWindowLong(_h, -20) | 0x20 | 0x80 | 0x08000000);   // seen through by the pointer, on no list, never active
			};
		}

		internal void Follow()
		{
			if (_h != 0 && GetCursorPos(out POINT p))
			{
				SetWindowPos(_h, -1, p.X + 14, p.Y + 10, 0, 0, 0x0011);
			}
		}

		private struct POINT { public int X, Y; }

		[DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
		[DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint h, int i);
		[DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint h, int i, int v);
		[DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int hh, uint flags);
	}
}

// The folders the user has pinned in Windows ("Quick access"), read from the file Explorer keeps them in. Only read.
internal static class QuickAccess
{
	internal static List<string> Pinned()
	{
		List<(int At, string Path)> found = new List<(int, string)>();
		try
		{
			string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Recent), "AutomaticDestinations", "f01b4d95cf55d32a.automaticDestinations-ms");
			if (!File.Exists(file))
			{
				return new List<string>();
			}
			byte[] all;
			using (FileStream s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
			{
				all = new byte[Math.Min(s.Length, 16L << 20)];
				s.ReadExactly(all);
			}
			found = Read(CompoundFile.Load(all).ReadStream("DestList"));
		}
		catch (Exception ex)
		{
			Logger.Log("Files: Quick access: " + ex.Message);
		}
		return found.OrderBy(f => f.At).Select(f => f.Path).Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
	}

	// (a head of 32 bytes; then for each: 130 bytes with the place among the pinned ones at 108 (-1: not pinned) and the length
	// of the path at 128, the path, and from the third version on a further block with its length before it)
	internal static List<(int, string)> Read(byte[] b)
	{
		List<(int, string)> found = new List<(int, string)>();
		int version = b.Length < 32 ? 0 : BitConverter.ToInt32(b, 0);
		for (int at = 32; at + 130 <= b.Length && found.Count < 200;)
		{
			int pin = BitConverter.ToInt32(b, at + 108), letters = BitConverter.ToUInt16(b, at + 128), from = at + 130, to = from + letters * 2;
			if (letters == 0 || to > b.Length)
			{
				break;
			}
			string path = System.Text.Encoding.Unicode.GetString(b, from, letters * 2);
			at = to;
			if (version >= 3)
			{
				if (at + 4 > b.Length)
				{
					break;
				}
				at += 4 + Math.Max(0, BitConverter.ToInt32(b, at));
			}
			if (pin >= 0)
			{
				if (path.StartsWith("knownfolder:", StringComparison.OrdinalIgnoreCase) && Guid.TryParse(path.AsSpan(12), out Guid id))
				{
					path = FileKnown.ById(id) ?? "";
				}
				if (path.Length > 2 && path[1] == ':')
				{
					found.Add((pin, path));
				}
			}
		}
		return found;
	}
}
