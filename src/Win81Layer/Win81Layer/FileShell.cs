using System;
using System.Collections.Specialized;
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
		Work("clipboard", delegate
		{
			StringCollection files = new StringCollection();
			foreach (string path in paths)
			{
				files.Add(path);
			}
			DataObject data = new DataObject();
			data.SetFileDropList(files);
			data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(move ? 2 : 5)));   // move, or copy + link as Explorer says it
			Clipboard.SetDataObject(data, copy: true);
		});
	}

	internal static void Recycle(string path)
	{
		Recycle(new string[] { path });
	}

	// forever: past the Recycle Bin (Shift + Delete); Windows asks first.
	internal static void Recycle(System.Collections.Generic.IReadOnlyList<string> paths, bool forever = false)
	{
		Work("recycle", delegate
		{
			Stopwatch watch = Stopwatch.StartNew();
			SHFILEOPSTRUCT op = new SHFILEOPSTRUCT
			{
				wFunc = FO_DELETE,
				pFrom = string.Join('\0', paths) + "\0\0",
				fFlags = forever ? (ushort)0 : (ushort)(FOF_ALLOWUNDO | FOF_WANTNUKEWARNING)
			};
			int rc = SHFileOperation(ref op);
			Logger.Log($"recycle: {paths.Count} item(s) in {watch.ElapsedMilliseconds} ms, rc={rc}{(op.fAnyOperationsAborted ? ", cancelled" : "")}");
		});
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
			string dest = Path.Combine(dir, newName);
			bool sameFile = string.Equals(dest, path, StringComparison.OrdinalIgnoreCase);   // only capitals change
			if (!sameFile && (File.Exists(dest) || Directory.Exists(dest)))
			{
				return "\"" + newName + "\" already exists here. Choose another name.";
			}
			if (folder)
			{
				Directory.Move(path, dest);
			}
			else
			{
				File.Move(path, dest);
			}
			Notify(folder ? SHCNE_RENAMEFOLDER : SHCNE_RENAMEITEM, path, dest);
			return null;
		}
		catch (Exception ex)
		{
			Logger.Log("rename " + path + ": " + ex.Message);
			return ex is UnauthorizedAccessException ? "Windows does not allow renaming this item." : "It could not be renamed: a program may be using it.";
		}
	}

	// The files on the clipboard and whether they were cut. Whoever put them there may still be writing (Windows completes the
	// clipboard in two steps) or another program may hold it for a moment: read again until two looks agree, half a second at most.
	private static bool ReadClipboardFiles(out string[] files, out bool move, out uint stamp)
	{
		files = Array.Empty<string>();
		move = false;
		stamp = 0u;
		for (int attempt = 0; attempt < 20; attempt++)
		{
			stamp = GetClipboardSequenceNumber();
			try
			{
				IDataObject? data = Clipboard.GetDataObject();
				files = data?.GetData(DataFormats.FileDrop) as string[] ?? Array.Empty<string>();
				move = false;
				bool marked = false;
				if (data?.GetData("Preferred DropEffect") is MemoryStream effect && effect.Length >= 4)
				{
					marked = true;
					byte[] value = new byte[4];
					effect.Position = 0L;
					effect.ReadExactly(value, 0, 4);
					move = (BitConverter.ToInt32(value, 0) & 2) != 0;
				}
				// Another program holding the clipboard makes a read come back empty with no error. When files, or the
				// cut mark, are announced but did not arrive, the read is not an answer yet.
				bool missing = (files.Length == 0 && IsClipboardFormatAvailable(CF_HDROP)) || (!marked && IsClipboardFormatAvailable(DropEffectFormat));
				if (stamp == GetClipboardSequenceNumber() && !missing)
				{
					return files.Length > 0;
				}
			}
			catch (Exception ex) when (ex is COMException || ex is IOException)
			{
			}
			System.Threading.Thread.Sleep(25);
		}
		LastPaste = "the clipboard stayed busy";
		Logger.Log("paste: " + LastPaste);
		return files.Length > 0;
	}

	// What the last paste did (the log line; the tests read it).
	internal static volatile string LastPaste = "";

	internal static void PasteInto(string destDir)
	{
		Work("paste into " + destDir, delegate
		{
			if (!ReadClipboardFiles(out string[] from, out bool move, out uint clipboard))
			{
				return;
			}
			bool samePlace = Array.TrueForAll(from, f => string.Equals(Path.GetDirectoryName(f.TrimEnd('\\')), destDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
			if (move && samePlace)
			{
				return;
			}
			SHFILEOPSTRUCT op = new SHFILEOPSTRUCT
			{
				wFunc = move ? FO_MOVE : FO_COPY,
				pFrom = string.Join('\0', from) + "\0\0",
				pTo = destDir + "\0\0",
				// Pasting next to the original makes "name - Copy"; without this flag Windows refuses.
				fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMMKDIR | (samePlace ? FOF_RENAMEONCOLLISION : 0))
			};
			int rc = SHFileOperation(ref op);
			LastPaste = $"{from.Length} item(s) {(move ? "moved" : "copied")}, rc={rc}{(op.fAnyOperationsAborted ? ", cancelled" : "")}";
			Logger.Log("paste: " + LastPaste);
			// The cut files are gone from their old place. Something copied in the meantime is not ours to clear.
			if (move && rc == 0 && !op.fAnyOperationsAborted)
			{
				ClearClipboardIfStill(clipboard);
			}
		});
	}

	// Looks and clears while holding the clipboard, so nothing new can land between the two.
	private static void ClearClipboardIfStill(uint stamp)
	{
		for (int attempt = 0; attempt < 20 && GetClipboardSequenceNumber() == stamp; attempt++)
		{
			if (OpenClipboard(nint.Zero))
			{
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
				return;
			}
			System.Threading.Thread.Sleep(25);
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
