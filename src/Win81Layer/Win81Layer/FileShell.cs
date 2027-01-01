using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace Win81Layer;

internal static class FileShell
{
	private const uint SHCNE_RENAMEITEM = 1u;

	private const uint SHCNE_CREATE = 2u;

	private const uint SHCNE_MKDIR = 8u;

	private const uint SHCNE_RENAMEFOLDER = 0x20000u;

	private const uint SHCNF_PATHW = 5u;

	private const uint SHCNF_FLUSH = 4096u;

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern void SHChangeNotify(uint eventId, uint flags, string item1, string? item2);

	// Tell the shell a file was created or renamed so the desktop shows it at once (it otherwise waits for its own poll,
	// 0.3-1.3 s). Flushed, on the thread pool, so a busy Explorer can never stall the caller.
	private static void Notify(uint what, string path, string? newPath = null)
	{
		System.Threading.ThreadPool.UnsafeQueueUserWorkItem(delegate
		{
			try
			{
				SHChangeNotify(what, SHCNF_PATHW | SHCNF_FLUSH, path, newPath);
			}
			catch (Exception ex)
			{
				Logger.Log("Shell notify failed: " + ex.Message);
			}
		}, null);
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct SHFILEOPSTRUCT
	{
		public nint hwnd;

		public uint wFunc;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string pFrom;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string? pTo;

		public ushort fFlags;

		[MarshalAs(UnmanagedType.Bool)]
		public bool fAnyOperationsAborted;

		public nint hNameMappings;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string? lpszProgressTitle;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	internal struct SHELLEXECUTEINFO
	{
		public int cbSize;

		public uint fMask;

		public nint hwnd;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string? lpVerb;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string? lpFile;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string? lpParameters;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string? lpDirectory;

		public int nShow;

		public nint hInstApp;

		public nint lpIDList;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string? lpClass;

		public nint hkeyClass;

		public uint dwHotKey;

		public nint hIcon;

		public nint hProcess;
	}

	private const uint FO_MOVE = 1u;

	private const uint FO_COPY = 2u;

	private const uint FO_DELETE = 3u;

	private const ushort FOF_RENAMEONCOLLISION = 8;

	private const ushort FOF_ALLOWUNDO = 64;

	private const ushort FOF_NOCONFIRMMKDIR = 512;

	private const ushort FOF_WANTNUKEWARNING = 16384;

	private const uint SEE_MASK_CLASSNAME = 1u;

	private const uint SEE_MASK_INVOKEIDLIST = 12u;

	private const int SW_SHOW = 5;

	private const uint SEE_MASK_NOASYNC = 256u;

	private const uint SEE_MASK_FLAG_NO_UI = 1024u;

	private const int SW_SHOWNORMAL = 1;

	internal static void Open(string path)
	{
		Start(path);
	}

	private static void Start(string path)
	{
		ShellLaunch.Run(delegate
		{
			if (FileBrowser.TryOpenFolder(path) || OwnWindows.TryControlPanel(path) || OwnApps.TryFile(path))
			{
				return;
			}
			try
			{
				// As a double-click does: the program starts in its own folder, and when Windows cannot open the file it says why.
				Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = FolderOf(path), ErrorDialog = true })?.Dispose();
			}
			catch (Exception ex)
			{
				Logger.Log("open " + path + ": " + ex.Message);
			}
		});
	}

	private static string FolderOf(string path)
	{
		return Path.IsPathRooted(path) && Path.GetDirectoryName(path) is { Length: > 0 } folder && Directory.Exists(folder) ? folder : string.Empty;
	}

	// Copying, deleting and zipping can take minutes. Each gets a thread of its own, so the two launch workers stay free and
	// opening an app never waits behind a big copy.
	internal static void Work(string what, Action action)
	{
		ShellLaunch.AllowForeground();
		System.Threading.Thread thread = new System.Threading.Thread((System.Threading.ThreadStart)delegate
		{
			try
			{
				action();
			}
			catch (Exception ex)
			{
				Logger.Log(what + ": " + ex.Message);
			}
		})
		{
			IsBackground = true,
			Name = "File operation"
		};
		thread.SetApartmentState(System.Threading.ApartmentState.STA);
		thread.Start();
	}

	// For a shortcut: where the program or file it opens is, as in Windows.
	internal static void OpenLocation(string path)
	{
		try
		{
			string target = ShellLinkFile.Target(path);
			if (target.Length > 0 && (File.Exists(target) || Directory.Exists(target)))
			{
				path = target;
			}
			if (FileBrowser.TryShowLocation(path))
			{
				return;
			}
			if (File.Exists(path) || Directory.Exists(path))
			{
				ShellLaunch.Run(delegate
				{
					RevealInExplorer(path);
				});
			}
		}
		catch (Exception ex)
		{
			Logger.Log("reveal " + path + ": " + ex.Message);
		}
	}

	// Run on a ShellLaunch (STA) worker. The running Explorer opens the parent folder and selects the item, so no
	// explorer.exe process is created; "explorer.exe /select," stays as the fallback.
	internal static void RevealInExplorer(string path)
	{
		if (!FileBrowser.TryShowLocation(path))
		{
			RevealInWindows(path);
		}
	}

	internal static void RevealInWindows(string path)
	{
		if (System.Threading.Thread.CurrentThread.GetApartmentState() == System.Threading.ApartmentState.STA)
		{
			nint pidl = IntPtr.Zero;
			try
			{
				int hr = SHParseDisplayName(path, IntPtr.Zero, out pidl, 0u, out _);
				if (hr >= 0)
				{
					hr = SHOpenFolderAndSelectItems(pidl, 0u, IntPtr.Zero, 0u);
					if (hr >= 0)
					{
						return;
					}
				}
				Logger.Log($"reveal {path}: HRESULT 0x{hr:X8}; spawning explorer.exe /select");
			}
			catch (Exception ex)
			{
				Logger.Log("reveal " + path + ": " + ex.Message + "; spawning explorer.exe /select");
			}
			finally
			{
				if (pidl != IntPtr.Zero)
				{
					Marshal.FreeCoTaskMem(pidl);
				}
			}
		}
		Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true })?.Dispose();
	}

	// Run on a ShellLaunch (STA) worker. Opens a new File Explorer window through the running Explorer instead of
	// spawning explorer.exe. Only the fixed-folder "Open File Explorer to" choices are mirrored (LaunchTo 1 = This PC,
	// 3 = Downloads); for Home or an unset value it returns false and the caller keeps its explorer.exe spawn.
	internal static bool TryOpenExplorerWindow()
	{
		if (System.Threading.Thread.CurrentThread.GetApartmentState() != System.Threading.ApartmentState.STA)
		{
			return false;
		}
		int launchTo = 0;
		try
		{
			// Read per call (microseconds, off the UI thread) so a Folder Options change applies without a restart.
			using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced");
			if (key?.GetValue("LaunchTo") is int value)
			{
				launchTo = value;
			}
		}
		catch
		{
		}
		string? folder = launchTo switch
		{
			1 => "shell:MyComputerFolder",
			3 => "shell:Downloads",
			_ => null
		};
		if (folder == null)
		{
			Logger.Log($"File Explorer: LaunchTo={launchTo} has no fixed folder; spawning explorer.exe");
			return false;
		}
		try
		{
			SHELLEXECUTEINFO info = new SHELLEXECUTEINFO
			{
				cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(),
				fMask = SEE_MASK_NOASYNC | SEE_MASK_FLAG_NO_UI,
				lpVerb = "opennewwindow",   // like spawning explorer.exe: always a new window, never just activate one
				lpFile = folder,
				nShow = SW_SHOWNORMAL
			};
			if (ShellExecuteEx(ref info))
			{
				return true;
			}
			Logger.Log($"File Explorer: ShellExecuteEx {folder} failed (Win32 {Marshal.GetLastWin32Error()}); spawning explorer.exe");
		}
		catch (Exception ex)
		{
			Logger.Log("File Explorer: " + ex.Message + "; spawning explorer.exe");
		}
		return false;
	}

	internal static void OpenWith(string path)
	{
		ShellLaunch.Run(delegate
		{
			try
			{
				Process.Start(new ProcessStartInfo("rundll32.exe", "shell32.dll,OpenAs_RunDLL " + path) { UseShellExecute = true });
			}
			catch (Exception ex)
			{
				Logger.Log("openwith " + path + ": " + ex.Message);
			}
		});
	}

	internal static void RunAsAdmin(string path)
	{
		ShellLaunch.Run(delegate
		{
			try
			{
				Process.Start(new ProcessStartInfo(path)
				{
					UseShellExecute = true,
					Verb = "runas",
					WorkingDirectory = (Path.GetDirectoryName(path) ?? "")
				});
			}
			catch (Exception ex)
			{
				Logger.Log("runas " + path + " (or cancelled): " + ex.Message);
			}
		});
	}

	// Windows Terminal with the user's own default shell when it is installed, as "Open in Terminal" does; the command
	// prompt only when asked for by name.
	internal static void TerminalHere(string folder, bool powershell)
	{
		ShellLaunch.Run(delegate
		{
			try
			{
				bool terminal = powershell && File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft\\WindowsApps\\wt.exe"));
				ProcessStartInfo info = new ProcessStartInfo(terminal ? "wt.exe" : (powershell ? "powershell.exe" : "cmd.exe"))
				{
					UseShellExecute = true,
					WorkingDirectory = folder
				};
				if (terminal)
				{
					info.Arguments = "-d \"" + (folder.EndsWith('\\') ? folder + "." : folder) + "\"";   // a last backslash would escape the quote
				}
				Process.Start(info)?.Dispose();
			}
			catch (Exception ex)
			{
				Logger.Log("terminal here " + folder + ": " + ex.Message);
			}
		});
	}

	internal static void CopyPath(string path, bool quoted)
	{
		CopyPaths(new string[] { path }, quoted);
	}

	internal static void CopyPaths(System.Collections.Generic.IReadOnlyList<string> paths, bool quoted)
	{
		string text = string.Join(Environment.NewLine, System.Linq.Enumerable.Select(paths, p => quoted ? ("\"" + p + "\"") : p));
		Work("copy path", delegate { Clipboard.SetDataObject(text, copy: true); });
	}

	internal static void CopyText(string text) => Work("copy text", delegate { Clipboard.SetDataObject(text, copy: true); });

	// Into a folder that is chosen in Windows' own window for that.
	internal static void BringTo(System.Collections.Generic.IReadOnlyList<string> paths, bool move)
	{
		Microsoft.Win32.OpenFolderDialog ask = new Microsoft.Win32.OpenFolderDialog { Title = move ? "Move to" : "Copy to" };
		if (Path.GetDirectoryName(paths[0].TrimEnd('\\')) is string dir && Directory.Exists(dir))
		{
			ask.InitialDirectory = dir;
		}
		if (ask.ShowDialog() == true && ask.FolderName is { Length: > 0 } into)
		{
			Work(move ? "move to" : "copy to", delegate { Bring(System.Linq.Enumerable.ToArray(paths), into, move); });
		}
	}

	internal static void Copy(string path)
	{
		Copy(new string[] { path });
	}

	internal static void Copy(System.Collections.Generic.IReadOnlyList<string> paths)
	{
		SetClipboardFiles(paths, move: false);
	}

	internal static void Cut(string path)
	{
		Cut(new string[] { path });
	}

	internal static void Cut(System.Collections.Generic.IReadOnlyList<string> paths)
	{
		SetClipboardFiles(paths, move: true);
	}

	// Off the UI thread: another program can hold the clipboard, and waiting for it would freeze the bar.
	private static void SetClipboardFiles(System.Collections.Generic.IReadOnlyList<string> paths, bool move)
	{
		if (paths.Count == 0)
		{
			return;
		}
		paths = move ? Topmost(paths) : paths;
		int turn = System.Threading.Interlocked.Increment(ref _clipboardTurn);
		System.Threading.Interlocked.Increment(ref _clipboardWrites);   // counted here already, so a paste right after it waits
		Work("clipboard", delegate
		{
			bool done;
			try
			{
				done = WriteClipboardFiles(paths, move, turn);
			}
			finally
			{
				System.Threading.Interlocked.Decrement(ref _clipboardWrites);
			}
			if (!done)
			{
				Logger.Log("clipboard: busy, nothing was " + (move ? "cut" : "copied"));
				Tell(move ? "Cut" : "Copy", "Another program is using the clipboard, so nothing was " + (move ? "cut" : "copied") + ". Try again in a moment.");
			}
		});
	}

	internal static void Recycle(string path)
	{
		Recycle(new string[] { path });
	}

	// forever: past the Recycle Bin (Shift + Delete); Windows asks first.
	internal static void Recycle(System.Collections.Generic.IReadOnlyList<string> paths, bool forever = false)
	{
		if (!Stay(paths))
		{
			Work("recycle", delegate { RecycleNow(paths, forever); });
		}
	}

	// Tells the user about a folder that stays where it is; true: there is one, and nothing is done.
	private static bool Stay(System.Collections.Generic.IReadOnlyList<string> paths)
	{
		if (FileKnown.Stays(paths) is not string which)
		{
			return false;
		}
		Tell("It stays where it is", which + " is a place Windows and other programs look for, so it is not deleted, moved or renamed from here.");
		return true;
	}

	// Names that another system wrote to the disk and that Windows' calls do not take as they stand: a dot or a space at the end is cut off,
	// * and ? mean any letters, and what follows a colon is a part of a file. The call then does its work on another file, so such a path is
	// not given to one. What to tell the user about the first of them, or null.
	internal static string? Odd(System.Collections.Generic.IReadOnlyList<string> paths)
	{
		foreach (string path in paths)
		{
			bool drive = path.Length > 2 && path[1] == ':';
			for (int at = drive ? 3 : 0; at < path.Length;)
			{
				int end = path.IndexOf('\\', at);
				end = end < 0 ? path.Length : end;
				string name = path.Substring(at, end - at);
				at = end + 1;
				if (name.Length == 0)
				{
					continue;
				}
				int sign = name.IndexOfAny(OddSigns);
				string? what = sign >= 0 && (drive || name[sign] != ':') ? "has a " + name[sign] + " in it" : name[^1] == '.' ? "ends with a dot" : name[^1] == ' ' ? "ends with a space" : null;
				if (what != null)
				{
					return "The name \u201C" + name + "\u201D " + what + ". Windows would take another file for it, so nothing was done.";
				}
			}
		}
		return null;
	}

	private static readonly char[] OddSigns = { '*', '?', '<', '>', '|', '"', ':' };

	// Without what lies inside another one of them: it goes with that one, and is then not there any more when its own turn comes.
	internal static string[] Topmost(System.Collections.Generic.IReadOnlyList<string> paths)
	{
		System.Collections.Generic.HashSet<string> all = new System.Collections.Generic.HashSet<string>(System.Linq.Enumerable.Select(paths, p => p.TrimEnd('\\')), StringComparer.OrdinalIgnoreCase);
		bool Inside(string p)
		{
			for (int i = p.TrimEnd('\\').LastIndexOf('\\'); i > 0; i = p.LastIndexOf('\\', i - 1))
			{
				if (all.Contains(p.Substring(0, i)))
				{
					return true;
				}
			}
			return false;
		}
		return System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Where(paths, p => !Inside(p)));
	}

	private const int Longest = 260;   // (with the 0 at the end: one longer path and SHFileOperation does nothing at all with any of them)

	internal static (string[] Short, string[] Long) ByLength(System.Collections.Generic.IReadOnlyList<string> paths) => (System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Where(paths, p => p.Length < Longest)), System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Where(paths, p => p.Length >= Longest)));

	// Paths too long for the Recycle Bin: only for good, and only after a clear question.
	private static void DeleteLong(string[] paths)
	{
		if (QaQuiet)
		{
			return;
		}
		string what = paths.Length == 1 ? "\u201C" + Path.GetFileName(paths[0]) + "\u201D has a path" : paths.Length + " items have paths";
		// (asked on the thread of the windows: this may be one of the threads for work on files)
		if (Application.Current?.Dispatcher.Invoke(() => AskWindow.Ask("Delete for good?", what + " too long for the Recycle Bin. Delete " + (paths.Length == 1 ? "it" : "them") + " for good? This cannot be undone.", "Delete for good")) != true)
		{
			return;
		}
		int failed = 0;
		string why = "";
		FileWatch.Without(paths, delegate
		{
			foreach (string p in paths)
			{
				try
				{
					if (Directory.Exists(p))
					{
						Directory.Delete(p, recursive: true);
					}
					else
					{
						File.Delete(p);
					}
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
				{
					(failed, why) = (failed + 1, ex.Message);
				}
			}
		});
		Logger.Log($"delete: {paths.Length} long path(s), {failed} failed");
		if (failed > 0)
		{
			Tell("Delete", (failed == 1 ? "One item" : failed + " items") + " could not be deleted. " + why);
		}
	}

	internal static void RecycleNow(System.Collections.Generic.IReadOnlyList<string> paths, bool forever)
	{
		if (Odd(paths) is string odd)
		{
			Tell("Delete", odd);
			return;
		}
		(paths, string[] far) = ByLength(Topmost(paths));
		if (far.Length > 0)
		{
			DeleteLong(far);
		}
		if (paths.Count == 0)
		{
			return;
		}
		Stopwatch watch = Stopwatch.StartNew();
		SHFILEOPSTRUCT op = new SHFILEOPSTRUCT
		{
			wFunc = FO_DELETE,
			pFrom = string.Join('\0', paths) + "\0\0",
			fFlags = forever ? (ushort)0 : (ushort)(FOF_ALLOWUNDO | FOF_WANTNUKEWARNING | (QaQuiet ? FOF_QUIET : 0))
		};
		int rc = 0;
		FileWatch.Without(paths, () => rc = SHFileOperation(ref op));
		Logger.Log($"recycle: {paths.Count} item(s) in {watch.ElapsedMilliseconds} ms, rc={rc}{(op.fAnyOperationsAborted ? ", cancelled" : "")}");
		if (!forever)
		{
			FileUndo.Recycled(System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Where(paths, p => !FileUndo.There(p))));
		}
	}

	internal static bool QaQuiet;   // the tests show no window

	private const int FOF_QUIET = 0x4 | 0x10 | 0x400;   // no progress, no questions, no errors

	// Each to a place of its own, as it was before (the way back of a move).
	internal static void MoveEach((string From, string To)[] each)
	{
		if (each.Length == 0)
		{
			return;
		}
		SHFILEOPSTRUCT op = new SHFILEOPSTRUCT
		{
			wFunc = FO_MOVE,
			pFrom = string.Join('\0', System.Linq.Enumerable.Select(each, e => e.From)) + "\0\0",
			pTo = string.Join('\0', System.Linq.Enumerable.Select(each, e => e.To)) + "\0\0",
			fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMMKDIR | 0x1 | (QaQuiet ? FOF_QUIET : 0))   // FOF_MULTIDESTFILES
		};
		int rc = 0;
		FileWatch.Without(System.Linq.Enumerable.Select(each, e => e.From), () => rc = SHFileOperation(ref op));
		Logger.Log($"move back: {each.Length} item(s), rc={rc}");
	}

	// Files copied or moved into a folder: Windows does it and shows how far it is, asks when a name is taken, and so on.
	internal static (int Rc, bool Stopped) Bring(string[] from, string destDir, bool move)
	{
		if ((Odd(from) ?? Odd(new[] { destDir })) is string odd)
		{
			Tell(move ? "Move" : "Copy", odd);
			return (3, false);
		}
		from = move ? Topmost(from) : from;
		bool samePlace = Array.TrueForAll(from, f => string.Equals(Path.GetDirectoryName(f.TrimEnd('\\')), destDir.Length > 3 ? destDir.TrimEnd('\\') : destDir, StringComparison.OrdinalIgnoreCase));
		if (move && (samePlace || Stay(from)))
		{
			return (0, false);
		}
		if (!Directory.Exists(destDir))
		{
			// (Windows would take the path for the new name of the file)
			Logger.Log("bring: the folder is not there: " + destDir);
			Tell(move ? "Move" : "Copy", "The folder \u201C" + Path.GetFileName(destDir.TrimEnd('\\')) + "\u201D is not there any more, so nothing was " + (move ? "moved." : "copied."));
			return (3, false);
		}
		(string From, string To)[] plan = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(from, f => (f, Path.Combine(destDir, Path.GetFileName(f.TrimEnd('\\'))))));
		bool[] free = Array.ConvertAll(plan, p => !FileUndo.There(p.To));
		System.Collections.Generic.HashSet<string>? before = null;
		if (samePlace)
		{
			try { before = new System.Collections.Generic.HashSet<string>(Directory.EnumerateFileSystemEntries(destDir), StringComparer.OrdinalIgnoreCase); }
			catch { }
		}
		Twins? twins = samePlace ? null : Twins.Of(plan);
		SHFILEOPSTRUCT op = new SHFILEOPSTRUCT
		{
			wFunc = move ? FO_MOVE : FO_COPY,
			pFrom = string.Join('\0', from) + "\0\0",
			pTo = destDir + "\0\0",
			// Pasting next to the original makes "name - Copy"; without this flag Windows refuses.
			fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMMKDIR | (samePlace ? FOF_RENAMEONCOLLISION : 0) | (QaQuiet ? FOF_QUIET : 0))
		};
		int rc = 0;
		FileWatch.Without(move ? from : Array.Empty<string>(), () => rc = SHFileOperation(ref op));
		// For Ctrl+Z: what came to a place that was free, and is there now
		if (samePlace && before != null)
		{
			try
			{
				// ("name - Copy.txt": nothing else that came in the meantime)
				FileUndo.Copied(System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Take(System.Linq.Enumerable.Where(Directory.EnumerateFileSystemEntries(destDir), p => !before.Contains(p) && Array.Exists(from, f => CopyOf(f, p))), from.Length)));
			}
			catch { }
		}
		else if (!samePlace)
		{
			System.Collections.Generic.List<(string, string)> did = twins?.Did(move, whole: rc == 0 && !op.fAnyOperationsAborted) ?? new System.Collections.Generic.List<(string, string)>();
			for (int i = 0; i < plan.Length; i++)
			{
				if (free[i] && twins?.Has(plan[i].To) != true && FileUndo.There(plan[i].To) && (!move || !FileUndo.There(plan[i].From)))
				{
					did.Add(plan[i]);
				}
			}
			if (move)
			{
				FileUndo.Moved(did, twins?.Joined);
			}
			else
			{
				FileUndo.Copied(did.ConvertAll(d => d.Item2), twins?.Joined);
			}
		}
		return (rc, op.fAnyOperationsAborted);
	}

	// Files of one name from several folders, brought into one: by the user's answer Windows gives the later ones a number ("a (2).txt"), puts
	// them in the place of the first, or leaves them. Which new file is which one is told by its size and date, which go along with it.
	// Of folders with one name Windows makes one folder, and what was in which of them is not known afterwards.
	internal sealed class Twins
	{
		internal readonly record struct Mark(long Size, DateTime When);

		internal static Func<string, Mark?> Look = path =>
		{
			try
			{
				FileInfo f = new FileInfo(path);
				return f.Exists ? new Mark(f.Length, f.LastWriteTimeUtc) : null;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				return null;
			}
		};

		// The names a file has now that came as this one: the name itself, then those with a number, in the order they were given.
		internal static Func<string, System.Collections.Generic.List<string>> Names = to =>
		{
			System.Collections.Generic.List<(int, string)> all = new System.Collections.Generic.List<(int, string)>();
			string stem = Path.GetFileNameWithoutExtension(to) + " (", end = ")" + Path.GetExtension(to);
			try
			{
				foreach (string f in Directory.EnumerateFiles(Path.GetDirectoryName(to)!, stem + "*" + end))
				{
					string name = Path.GetFileName(f);
					if (int.TryParse(name.AsSpan(stem.Length, name.Length - stem.Length - end.Length), System.Globalization.NumberStyles.None, null, out int n))
					{
						all.Add((n, f));
					}
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
			all.Sort();
			System.Collections.Generic.List<string> names = all.ConvertAll(a => a.Item2);
			if (File.Exists(to))
			{
				names.Insert(0, to);
			}
			return names;
		};

		internal static Func<string, bool> Folder = Directory.Exists;

		// Whether something came into this folder, or went out of it, since then: Windows gives a folder the time of that. Looked at only
		// where a folder stayed behind, or one was there before, and only the folders in it.
		internal static Func<string, DateTime, bool> Touched = (path, since) =>
		{
			try
			{
				if (Directory.GetLastWriteTimeUtc(path) >= since)
				{
					return true;
				}
				foreach (string d in Directory.EnumerateDirectories(path, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
				{
					if (Directory.GetLastWriteTimeUtc(d) >= since)   // (asked for each: the time in the list of a folder comes late)
					{
						return true;
					}
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
			return false;
		};

		private sealed record Group(System.Collections.Generic.List<(string From, Mark? Was)> From, System.Collections.Generic.List<string> Before, string[] Folders, bool Free);

		private readonly System.Collections.Generic.Dictionary<string, Group> _all = new(StringComparer.OrdinalIgnoreCase);

		private readonly DateTime _began = DateTime.UtcNow.AddMilliseconds(-100.0);   // (the clock of a disk is a little coarser than this one)

		// Names of which several folders were put together by what was done: that cannot be taken apart.
		internal readonly System.Collections.Generic.List<string> Joined = new System.Collections.Generic.List<string>();

		// null: every name is there once, as nearly always, and nothing is looked at.
		internal static Twins? Of((string From, string To)[] plan)
		{
			if (plan.Length < 2)
			{
				return null;
			}
			Twins t = new Twins();
			foreach (System.Linq.IGrouping<string, (string From, string To)> g in System.Linq.Enumerable.GroupBy(plan, p => p.To, StringComparer.OrdinalIgnoreCase))
			{
				if (System.Linq.Enumerable.Count(g) > 1)
				{
					t._all[g.Key] = new Group(System.Linq.Enumerable.ToList(System.Linq.Enumerable.Select(g, p => (p.From, Look(p.From)))), Names(g.Key), System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Where(System.Linq.Enumerable.Select(g, p => p.From), Folder)), !Folder(g.Key));
				}
			}
			return t._all.Count > 0 ? t : null;
		}

		internal bool Has(string to) => _all.ContainsKey(to);

		// Each with the name it got. The last one first: in one and the same place the later one is what lies there now.
		// whole: Windows did all of it, without an error and without a no of the user's.
		internal System.Collections.Generic.List<(string, string)> Did(bool move, bool whole = true)
		{
			System.Collections.Generic.List<(string, string)> did = new System.Collections.Generic.List<(string, string)>();
			foreach ((string to, (System.Collections.Generic.List<(string From, Mark? Was)> from, System.Collections.Generic.List<string> before, string[] folders, bool free)) in _all)
			{
				if (folders.Length > 0 && Folder(to))
				{
					OfFolders(to, folders, free, move, whole, did);
				}
				System.Collections.Generic.List<string> came = Names(to);
				came.RemoveAll(n => before.Exists(b => b.Equals(n, StringComparison.OrdinalIgnoreCase)));
				for (int i = from.Count - 1; i >= 0; i--)
				{
					// (a folder has no mark)
					if (from[i].Was is not Mark was || (move && Look(from[i].From) != null))
					{
						continue;
					}
					int at = came.FindLastIndex(n => Look(n) is Mark now && now.Size == was.Size && Math.Abs((now.When - was.When).TotalSeconds) <= 2.0);   // (2 s: as fine as the dates on a memory stick are)
					if (at >= 0)
					{
						did.Add((from[i].From, came[at]));
						came.RemoveAt(at);
					}
				}
			}
			return did;
		}

		private void OfFolders(string to, string[] folders, bool free, bool move, bool whole, System.Collections.Generic.List<(string, string)> did)
		{
			if (!move)
			{
				if (free)
				{
					did.Add((folders[0], to));   // all that is in it was made just now: it goes as one
				}
				else if (whole || Touched(to, _began))
				{
					Joined.Add(Path.GetFileName(to));
				}
				return;
			}
			string[] gone = Array.FindAll(folders, f => !Folder(f));
			// (one that stayed may have given a part of what it had)
			int parts = gone.Length + System.Linq.Enumerable.Count(folders, f => Folder(f) && Touched(f, _began));
			if (parts + (free ? 0 : 1) > 1)
			{
				Joined.Add(Path.GetFileName(to));
			}
			else if (gone.Length == 1)
			{
				did.Add((gone[0], to));
			}
		}
	}

	private static bool CopyOf(string of, string made)
	{
		string name = Path.GetFileName(of.TrimEnd('\\')), other = Path.GetFileName(made);
		return Directory.Exists(made) ? other.StartsWith(name + " - ", StringComparison.OrdinalIgnoreCase)
			: other.StartsWith(Path.GetFileNameWithoutExtension(name) + " - ", StringComparison.OrdinalIgnoreCase) && Path.GetExtension(other).Equals(Path.GetExtension(name), StringComparison.OrdinalIgnoreCase);
	}

	internal static void Appeared(string path, bool folder) => Notify(folder ? SHCNE_MKDIR : SHCNE_CREATE, path);

	internal static void LinksIn(string[] targets, string dir)
	{
		if ((Odd(targets) ?? Odd(new[] { dir })) is string odd)
		{
			Tell("Shortcut", odd);
			return;
		}
		foreach (string t in targets)
		{
			WriteShortcut(dir, StemOf(t) + " - Shortcut", t);
		}
	}

	// The ending Explorer does not show in the name (always for shortcuts; for the rest when "File name extensions" is off).
	// It is kept out of the rename box, so it can neither be lost nor doubled.
	internal static string HiddenExtension(string path)
	{
		if (Directory.Exists(path))
		{
			return string.Empty;
		}
		string ext = Path.GetExtension(path);
		if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || ext.Equals(".url", StringComparison.OrdinalIgnoreCase))
		{
			return ext;
		}
		try
		{
			using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced");
			return key?.GetValue("HideFileExt") is int hide && hide == 0 ? string.Empty : ext;
		}
		catch
		{
			return string.Empty;
		}
	}

	// Asks for the new name; a name that cannot be used is asked for again, with the reason.
	internal static void AskRename(string path)
	{
		string hidden = HiddenExtension(path);
		string shown = Path.GetFileName(path);
		shown = shown.Substring(0, shown.Length - hidden.Length);
		string offer = shown;
		string? problem = null;
		while (true)
		{
			int stem = Directory.Exists(path) ? offer.Length : Path.GetFileNameWithoutExtension(offer).Length;
			string? text = TextPrompt.Show(problem ?? "New name", offer, "Rename", hidden.Length > 0 ? offer.Length : stem);
			if (string.IsNullOrWhiteSpace(text) || text == shown)
			{
				return;
			}
			problem = TryRename(path, text.Trim() + hidden);
			if (problem == null)
			{
				return;
			}
			offer = text;
		}
	}

	internal static bool Rename(string path, string newName)
	{
		return TryRename(path, newName) == null;
	}

	// null = renamed; otherwise what to tell the user.
	internal static string? TryRename(string path, string newName)
	{
		try
		{
			newName = newName.Trim().TrimEnd('.');
			if (newName.Length == 0 || newName != Path.GetFileName(newName) || Path.IsPathRooted(newName) || newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
			{
				return "A name cannot be empty or contain \\ / : * ? \" < > |";
			}
			if (Odd(new[] { path }) is string odd)
			{
				return odd;
			}
			string? dir = Path.GetDirectoryName(path);
			if (dir == null)
			{
				return "This item cannot be renamed.";
			}
			bool folder = Directory.Exists(path);
			if (!folder && !File.Exists(path))
			{
				return "This item is no longer there.";
			}
			if (folder && FileKnown.Stays(new[] { path }) != null)
			{
				return "Windows and other programs look for this folder by its name, so it keeps it.";
			}
			string dest = Path.Combine(dir, newName);
			bool sameFile = string.Equals(dest, path, StringComparison.OrdinalIgnoreCase);   // only capitals change
			if (!sameFile && (File.Exists(dest) || Directory.Exists(dest)))
			{
				return "\"" + newName + "\" already exists here. Choose another name.";
			}
			if (folder)
			{
				FileWatch.Without(new[] { path }, () => Directory.Move(path, dest));
			}
			else
			{
				File.Move(path, dest);
			}
			Notify(folder ? SHCNE_RENAMEFOLDER : SHCNE_RENAMEITEM, path, dest);
			FileUndo.Renamed(path, dest);
			return null;
		}
		catch (Exception ex)
		{
			Logger.Log("rename " + path + ": " + ex.Message);
			return ex is UnauthorizedAccessException ? "Windows does not allow renaming this item." : "It could not be renamed: a program may be using it.";
		}
	}

	// The files on the clipboard and whether they were cut, read in one go while nobody else can touch it. A cut mark that is
	// announced but cannot be read is no answer: taking the files without it would turn the cut into a copy.
	private static bool ReadClipboardFiles(out string[] files, out bool move, out uint stamp, out bool busy)
	{
		files = Array.Empty<string>();
		move = busy = false;
		stamp = 0u;
		Stopwatch watch = Stopwatch.StartNew();
		while (System.Threading.Volatile.Read(ref _clipboardWrites) > 0 && watch.ElapsedMilliseconds < ClipboardPatienceMs)
		{
			System.Threading.Thread.Sleep(5);   // our own cut or copy is still on its way there
		}
		using ClipboardWindow window = new ClipboardWindow();
		while (OpenPatiently(window.Handle, watch))
		{
			try
			{
				if (!IsClipboardFormatAvailable(CF_HDROP))
				{
					return false;
				}
				bool marked = IsClipboardFormatAvailable(DropEffectFormat);
				files = PathsIn(GetClipboardData(CF_HDROP));
				byte[] effect = marked ? BytesIn(GetClipboardData(DropEffectFormat)) : Array.Empty<byte>();
				if (files.Length > 0 && (!marked || effect.Length >= 4))
				{
					move = marked && (BitConverter.ToInt32(effect, 0) & 2) != 0;
					stamp = GetClipboardSequenceNumber();
					return true;
				}
			}
			finally
			{
				CloseClipboard();
			}
			System.Threading.Thread.Sleep(25);
		}
		busy = true;
		return false;
	}

	// Two programs that open the clipboard without a window do not keep each other out, so it is always opened with one.
	internal sealed class ClipboardWindow : System.Windows.Forms.NativeWindow, IDisposable
	{
		internal ClipboardWindow()
		{
			CreateHandle(new System.Windows.Forms.CreateParams { Caption = "Win81Layer clipboard", Parent = -3 });   // never shown
		}

		public void Dispose()
		{
			DestroyHandle();
		}
	}

	// Another program may hold the clipboard, mostly for some milliseconds.
	private static bool OpenPatiently(nint owner, Stopwatch watch)
	{
		do
		{
			if (OpenClipboard(owner))
			{
				return true;
			}
			System.Threading.Thread.Sleep(5);
		}
		while (watch.ElapsedMilliseconds < ClipboardPatienceMs);
		return false;
	}

	private const int ClipboardPatienceMs = 3000;

	private static int _clipboardWrites, _clipboardTurn;

	// Files and cut mark in one step: nobody can find the one without the other.
	private static bool WriteClipboardFiles(System.Collections.Generic.IReadOnlyList<string> paths, bool move, int turn)
	{
		using ClipboardWindow window = new ClipboardWindow();
		if (!OpenPatiently(window.Handle, Stopwatch.StartNew()))
		{
			return false;
		}
		try
		{
			if (turn != System.Threading.Volatile.Read(ref _clipboardTurn))
			{
				return true;   // something newer was cut or copied meanwhile
			}
			byte[] list = Encoding.Unicode.GetBytes(string.Join('\0', paths) + "\0\0");
			byte[] drop = new byte[20 + list.Length];   // DROPFILES: where the list starts, and that it is Unicode
			drop[0] = 20;
			drop[16] = 1;
			list.CopyTo(drop, 20);
			EmptyClipboard();
			if (Put(DropEffectFormat, BitConverter.GetBytes(move ? 2 : 5)) && Put(CF_HDROP, drop))   // move, or copy + link as Explorer says it
			{
				Put(RegisterClipboardFormat("FileNameW"), Encoding.Unicode.GetBytes(paths[0] + "\0"));
				return true;
			}
			EmptyClipboard();
			return false;
		}
		finally
		{
			CloseClipboard();
		}
	}

	private static bool Put(uint format, byte[] bytes)
	{
		nint memory = GlobalAlloc(2u, (nuint)bytes.Length);   // GMEM_MOVEABLE
		nint at = memory == 0 ? 0 : GlobalLock(memory);
		if (at == 0)
		{
			return false;
		}
		Marshal.Copy(bytes, 0, at, bytes.Length);
		GlobalUnlock(memory);
		if (SetClipboardData(format, memory) != 0)
		{
			return true;   // Windows owns the memory now
		}
		GlobalFree(memory);
		return false;
	}

	private static byte[] BytesIn(nint memory)
	{
		nint at = memory == 0 ? 0 : GlobalLock(memory);
		if (at == 0)
		{
			return Array.Empty<byte>();
		}
		byte[] bytes = new byte[(int)GlobalSize(memory)];
		Marshal.Copy(at, bytes, 0, bytes.Length);
		GlobalUnlock(memory);
		return bytes;
	}

	private static string[] PathsIn(nint drop)
	{
		if (drop == 0)
		{
			return Array.Empty<string>();
		}
		string[] paths = new string[DragQueryFile(drop, uint.MaxValue, null, 0u)];
		for (uint i = 0u; i < paths.Length; i++)
		{
			char[] name = new char[DragQueryFile(drop, i, null, 0u) + 1];
			paths[i] = new string(name, 0, (int)DragQueryFile(drop, i, name, (uint)name.Length));
		}
		return paths;
	}

	// Said, not only logged: a paste that does nothing without a word looks like a lost file. The tests listen instead.
	internal static Action<string, string> Tell = (title, text) => AskWindow.Tell(title, text);

	// What the last paste did (the log line; the tests read it).
	internal static volatile string LastPaste = "";

	internal static void PasteInto(string destDir)
	{
		Work("paste into " + destDir, delegate
		{
			if (!ReadClipboardFiles(out string[] from, out bool move, out uint clipboard, out bool busy))
			{
				LastPaste = busy ? "the clipboard stayed busy" : "no files on the clipboard";
				Logger.Log("paste: " + LastPaste);
				if (busy)
				{
					Tell("Paste", "Another program is using the clipboard, so nothing was pasted. Your files are where they were. Try again in a moment.");
				}
				return;
			}
			bool samePlace = Array.TrueForAll(from, f => string.Equals(Path.GetDirectoryName(f.TrimEnd('\\')), destDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
			if (move && samePlace)
			{
				return;
			}
			(int rc, bool stopped) = Bring(from, destDir, move);
			LastPaste = $"{from.Length} item(s) {(move ? "moved" : "copied")}, rc={rc}{(stopped ? ", cancelled" : "")}";
			Logger.Log("paste: " + LastPaste);
			// The cut files are gone from their old place. Something copied in the meantime is not ours to clear.
			if (move && rc == 0 && !stopped)
			{
				ClearClipboardIfStill(clipboard);
			}
		});
	}

	// Looks and clears while holding the clipboard, so nothing new can land between the two.
	private static void ClearClipboardIfStill(uint stamp)
	{
		using ClipboardWindow window = new ClipboardWindow();
		if (GetClipboardSequenceNumber() != stamp || !OpenPatiently(window.Handle, Stopwatch.StartNew()))
		{
			return;
		}
		try
		{
			if (GetClipboardSequenceNumber() == stamp)
			{
				EmptyClipboard();
			}
		}
		finally
		{
			CloseClipboard();
		}
	}

	// The shell's own verbs (print, mount). className names the file type to ask when another program owns the extension.
	internal static void Verb(string path, string verb, string? className)
	{
		ShellLaunch.Run(delegate
		{
			SHELLEXECUTEINFO info = new SHELLEXECUTEINFO
			{
				cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(),
				fMask = SEE_MASK_NOASYNC | (className != null ? SEE_MASK_CLASSNAME : 0u),
				lpVerb = verb,
				lpFile = path,
				lpClass = className,
				lpDirectory = Path.GetDirectoryName(path),
				nShow = SW_SHOWNORMAL
			};
			if (!ShellExecuteEx(ref info))
			{
				Logger.Log($"{verb} {path}: win32 {Marshal.GetLastWin32Error()}");
			}
		});
	}

	internal static string UniquePath(string dir, string stem, string ext)
	{
		string path = Path.Combine(dir, stem + ext);
		for (int n = 2; File.Exists(path) || Directory.Exists(path); n++)
		{
			path = Path.Combine(dir, $"{stem} ({n}){ext}");
		}
		return path;
	}


	private static string StemOf(string path)
	{
		return Directory.Exists(path) ? Path.GetFileName(path.TrimEnd('\\')) : Path.GetFileNameWithoutExtension(path);
	}

	internal static void CreateShortcut(string targetPath)
	{
		string? dir = Path.GetDirectoryName(targetPath);
		if (dir == null)
		{
			Logger.Log("create shortcut skipped (no parent, e.g. drive root): " + targetPath);
			return;
		}
		WriteShortcut(dir, StemOf(targetPath) + " - Shortcut", targetPath);
	}

	private static void WriteShortcut(string dir, string stem, string target)
	{
		Work("create shortcut", delegate
		{
			string lnk = UniquePath(dir, stem, ".lnk");
			ShellLinkFile.Create(lnk, target);
			Notify(SHCNE_CREATE, lnk);
		});
	}

	// The user's shell:sendto folder, real .lnk entries only (skips the .DeskLink/.MAPIMail/.ZFSendToTarget COM handlers,
	// which a plain ShellExecute-with-arg only half-drives — the two common ones are provided natively below instead).
	internal static System.Collections.Generic.List<(string Name, string LnkPath)> SendToLnks()
	{
		System.Collections.Generic.List<(string, string)> list = new System.Collections.Generic.List<(string, string)>();
		try
		{
			string dir = Environment.GetFolderPath(Environment.SpecialFolder.SendTo);
			if (Directory.Exists(dir))
			{
				foreach (string f in Directory.GetFiles(dir, "*.lnk"))
				{
					list.Add((Path.GetFileNameWithoutExtension(f), f));
				}
			}
		}
		catch (Exception ex)
		{
			Logger.Log("SendTo enumerate: " + ex.Message);
		}
		return list;
	}

	// Invoke a SendTo .lnk with the target file as its argument (the shell resolves the .lnk and passes the path).
	internal static void SendToLnk(string lnkPath, string filePath)
	{
		ShellLaunch.Run(delegate
		{
			try
			{
				Process.Start(new ProcessStartInfo(lnkPath)
				{
					UseShellExecute = true,
					Arguments = "\"" + filePath + "\""
				});
			}
			catch (Exception ex)
			{
				Logger.Log("SendTo lnk " + lnkPath + ": " + ex.Message);
			}
		});
	}

	// "Send to -> Desktop (create shortcut)" — native equivalent of the .DeskLink handler.
	internal static void SendToDesktopShortcut(string targetPath)
	{
		WriteShortcut(DesktopShell.DesktopDir, StemOf(targetPath), targetPath);
	}

	// A ZIP next to the file, made by the launcher itself: what "Compress" does when 7-Zip is not installed.
	internal static void SendToZip(string path)
	{
		Work("zip", delegate
		{
			string? dir = Path.GetDirectoryName(path);
			if (dir == null)
			{
				return;
			}
			string zip = UniquePath(dir, StemOf(path), ".zip");
			try
			{
				if (Directory.Exists(path))
				{
					System.IO.Compression.ZipFile.CreateFromDirectory(path, zip, System.IO.Compression.CompressionLevel.Optimal, includeBaseDirectory: true);
				}
				else
				{
					using System.IO.Compression.ZipArchive archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create);
					System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(archive, path, Path.GetFileName(path));
				}
				Notify(SHCNE_CREATE, zip);
			}
			catch
			{
				try { File.Delete(zip); } catch { }   // never leave half a ZIP behind
				throw;
			}
		});
	}

	internal static string? NewFolder(string parentDir, string name)
	{
		try
		{
			if (name != Path.GetFileName(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
			{
				Logger.Log("new folder rejected (bad name): " + name);
				return null;
			}
			if (!Directory.Exists(parentDir))
			{
				Logger.Log("new folder: the place is not there: " + parentDir);   // (it would be made anew with it)
				return null;
			}
			string dest = Path.Combine(parentDir, name);
			int n = 2;
			while (Directory.Exists(dest) || File.Exists(dest))
			{
				dest = Path.Combine(parentDir, $"{name} ({n})");
				n++;
			}
			Directory.CreateDirectory(dest);
			return dest;
		}
		catch (Exception ex)
		{
			Logger.Log($"new folder {parentDir}\\{name}: {ex.Message}");
			return null;
		}
	}

	internal static void Properties(string path)
	{
		ShellLaunch.Run(delegate
		{
			try
			{
				SHELLEXECUTEINFO info = new SHELLEXECUTEINFO
				{
					cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(),
					fMask = 12u,
					lpVerb = "properties",
					lpFile = path,
					nShow = 5
				};
				if (!ShellExecuteEx(ref info))
				{
					Logger.Log($"properties {path}: win32 {Marshal.GetLastWin32Error()}");
				}
			}
			catch (Exception ex)
			{
				Logger.Log("properties " + path + ": " + ex.Message);
			}
		});
	}

	[DllImport("user32.dll")]
	private static extern uint GetClipboardSequenceNumber();

	private const uint CF_HDROP = 15u;

	private static readonly uint DropEffectFormat = RegisterClipboardFormat("Preferred DropEffect");

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern uint RegisterClipboardFormat(string name);

	[DllImport("user32.dll")]
	private static extern nint GetClipboardData(uint format);

	[DllImport("user32.dll")]
	private static extern nint SetClipboardData(uint format, nint memory);

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern uint DragQueryFile(nint drop, uint index, [Out] char[]? name, uint size);

	[DllImport("kernel32.dll")]
	private static extern nint GlobalAlloc(uint flags, nuint size);

	[DllImport("kernel32.dll")]
	private static extern nint GlobalLock(nint memory);

	[DllImport("kernel32.dll")]
	private static extern bool GlobalUnlock(nint memory);

	[DllImport("kernel32.dll")]
	private static extern nint GlobalFree(nint memory);

	[DllImport("kernel32.dll")]
	private static extern nuint GlobalSize(nint memory);

	[DllImport("user32.dll")]
	private static extern bool IsClipboardFormatAvailable(uint format);

	[DllImport("user32.dll")]
	private static extern bool OpenClipboard(nint owner);

	[DllImport("user32.dll")]
	private static extern bool EmptyClipboard();

	[DllImport("user32.dll")]
	private static extern bool CloseClipboard();

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

	[DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	internal static extern bool ShellExecuteEx(ref SHELLEXECUTEINFO lpExecInfo);

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern int SHParseDisplayName(string pszName, nint pbc, out nint ppidl, uint sfgaoIn, out uint psfgaoOut);

	[DllImport("shell32.dll")]
	private static extern int SHOpenFolderAndSelectItems(nint pidlFolder, uint cidl, nint apidl, uint dwFlags);
}
