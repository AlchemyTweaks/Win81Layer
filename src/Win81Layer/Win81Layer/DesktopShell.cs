using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;

namespace Win81Layer;

internal static class DesktopShell
{
	private const uint SHCNE_CREATE = 2u;

	private const uint SHCNE_MKDIR = 8u;

	private const uint SHCNE_UPDATEDIR = 4096u;

	private const uint SHCNF_PATHW = 5u;

	// Blocks until the shell has processed the event (~15 ms); only ever sent through NotifyFlushedAsync, so no caller waits.
	private const uint SHCNF_FLUSH = 4096u;

	// QA: a scratch folder that stands in for the desktop.
	internal static string? TestDir;

	internal static string DesktopDir => TestDir ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

	internal static bool IsDesktopFolder(string? folder)
	{
		return !string.IsNullOrEmpty(folder) && (string.Equals(folder, DesktopDir, StringComparison.OrdinalIgnoreCase)
			|| string.Equals(folder, Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), StringComparison.OrdinalIgnoreCase));
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern void SHChangeNotify(uint eventId, uint flags, string item1, nint item2);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool IsClipboardFormatAvailable(uint format);

	private static bool LooksLikeUrl(string s)
	{
		return Uri.TryCreate(s, UriKind.Absolute, out Uri? u) && u != null
			&& (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeFtp
				|| string.Equals(u.Scheme, "ftps", StringComparison.OrdinalIgnoreCase) || u.Scheme == Uri.UriSchemeMailto);
	}

	private static string DefaultShortcutName(string target, bool isUrl)
	{
		try
		{
			if (isUrl)
			{
				string host = new Uri(target).Host;
				if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) { host = host.Substring(4); }
				return string.IsNullOrWhiteSpace(host) ? "Shortcut" : host;
			}
			string trimmed = target.TrimEnd('\\', '/');
			string leaf = Path.GetFileName(trimmed);
			if (string.IsNullOrWhiteSpace(leaf)) { leaf = trimmed; }
			string noext = Path.GetFileNameWithoutExtension(leaf);
			return string.IsNullOrWhiteSpace(noext) ? (string.IsNullOrWhiteSpace(leaf) ? "Shortcut" : leaf) : noext;
		}
		catch
		{
			return "Shortcut";
		}
	}

	private static string SanitizeFileName(string name)
	{
		foreach (char c in Path.GetInvalidFileNameChars())
		{
			name = name.Replace(c, '_');
		}
		name = name.Trim().TrimEnd('.');
		return string.IsNullOrWhiteSpace(name) ? "Shortcut" : name;
	}

	// Writes the shortcut file directly: a .url internet shortcut for a web link, or a .lnk for a file,
	// folder or program. The old rundll32 appwiz.cpl,NewLinkHere wizard opened but created nothing on this Windows build.
	private static void CreateShortcutFile(string path, string target, bool isUrl)
	{
		if (isUrl)
		{
			File.WriteAllText(path, "[InternetShortcut]\r\nURL=" + target + "\r\n", new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			return;
		}
		ShellLinkFile.Create(path, target);
	}

	// Flushed notify (the shell applies it at once) handed to the thread pool, so a hung Explorer can never stall the
	// caller (a ShellLaunch worker, or RecycleBinWatcher while it holds its evaluation lock).
	private static void NotifyFlushedAsync(uint eventId, string path)
	{
		System.Threading.ThreadPool.UnsafeQueueUserWorkItem(delegate
		{
			try
			{
				SHChangeNotify(eventId, SHCNF_PATHW | SHCNF_FLUSH, path, IntPtr.Zero);
			}
			catch (Exception ex)
			{
				Logger.Log("Shell notify failed: " + ex.Message);
			}
		}, null);
	}

	internal static void Refresh()
	{
		try
		{
			NotifyFlushedAsync(SHCNE_UPDATEDIR, DesktopDir);
		}
		catch (Exception ex)
		{
			Logger.Log("Desktop refresh failed: " + ex.Message);
		}
	}

	internal static bool CanPaste()
	{
		try
		{
			// CF_HDROP can be tested without opening/OLE-marshalling the clipboard, so a busy clipboard cannot stall a menu.
			return IsClipboardFormatAvailable(15u);
		}
		catch
		{
			return false;
		}
	}

	internal static void Paste()
	{
		FileShell.PasteInto(DesktopDir);
	}

	// New folder and new file: the name first (Enter keeps the usual one), then the item, so nothing has to be renamed after.
	internal static void NewFolder()
	{
		if (TextPrompt.Show("Name", "New folder", "New folder") is { } name)
		{
			CreateFolder(name);
		}
	}

	internal static void CreateFolder(string name)
	{
		ShellLaunch.Run(delegate
		{
			try
			{
				string path = FileShell.UniquePath(DesktopDir, SanitizeFileName(string.IsNullOrWhiteSpace(name) ? "New folder" : name), "");
				Directory.CreateDirectory(path);
				// Without an explicit flushed notify the desktop waits on its own file-system poll (0.3-1.3 s).
				NotifyFlushedAsync(SHCNE_MKDIR, path);
			}
			catch (Exception ex)
			{
				Logger.Log("New folder failed: " + ex.Message);
			}
		});
	}

	// Create a new file on the desktop from a ShellNew template (authentic Windows "New >" behaviour).
	internal static void NewFile(ShellNewItem item)
	{
		if (TextPrompt.Show("Name", "New " + item.Label, "New " + item.Label) is { } name)
		{
			CreateFile(item, name);
		}
	}

	internal static void CreateFile(ShellNewItem item, string name, string? dir = null, Action<string>? made = null)
	{
		ShellLaunch.Run(delegate
		{
			try
			{
				string ext = (item.Ext.StartsWith('.') ? item.Ext : ("." + item.Ext));
				name = SanitizeFileName(string.IsNullOrWhiteSpace(name) ? ("New " + item.Label) : name);
				// A name typed with its own ending keeps it: "notes.md" from a text document is a Markdown file.
				string typed = Path.GetExtension(name);
				if (typed.Equals(ext, StringComparison.OrdinalIgnoreCase) || (ext == ".txt" && FileVerbs.IsText(name)))
				{
					ext = typed;
					name = Path.GetFileNameWithoutExtension(name);
				}
				string path = FileShell.UniquePath(dir ?? DesktopDir, name, ext);
				switch (item.Kind)
				{
				case ShellNewKind.FileName:
					if (item.Template == null || !File.Exists(item.Template))
					{
						return;
					}
					File.Copy(item.Template, path, overwrite: false);
					break;
				case ShellNewKind.Data:
					File.WriteAllBytes(path, item.Data ?? Array.Empty<byte>());
					break;
				default:
					using (File.Create(path))
					{
					}
					break;
				}
				// Announce just the new item; a whole-desktop UPDATEDIR re-enumerates every icon and flickers.
				NotifyFlushedAsync(SHCNE_CREATE, path);
				FileUndo.Made(path, false);
				made?.Invoke(path);
			}
			catch (Exception ex)
			{
				Logger.Log("New file (" + item.Ext + ") failed: " + ex.Message);
			}
		});
	}

	// Desktop "New > Shortcut": ask for a link or path and then a name with the launcher's own themed prompt, then write
	// the shortcut straight to the desktop (.url for a web link, .lnk via WScript.Shell for a file/folder/program) and
	// refresh so it shows at once. Replaces the old rundll32 appwiz.cpl,NewLinkHere wizard, which opened but created
	// nothing on this Windows build.
	internal static void NewShortcut()
	{
		// Type a link or a file path, then a name; the shortcut is written on the desktop and shown at once. The prompts run
		// on the UI thread (this is called from the desktop menu); the file write and shell notify run on a worker. This
		// replaces the rundll32 appwiz.cpl,NewLinkHere wizard, which opened but created nothing on this Windows build.
		string? target = TextPrompt.Show("Create shortcut: type a link or a file path", "", "New shortcut");
		if (string.IsNullOrWhiteSpace(target))
		{
			return;
		}
		target = target.Trim().Trim('"');
		bool url = LooksLikeUrl(target);
		string? name = TextPrompt.Show("Name the shortcut", DefaultShortcutName(target, url), "New shortcut");
		if (name == null)
		{
			return;
		}
		CreateShortcut(target, string.IsNullOrWhiteSpace(name) ? DefaultShortcutName(target, url) : name);
	}

	internal static void CreateShortcut(string target, string name)
	{
		bool url = LooksLikeUrl(target);
		ShellLaunch.Run(delegate
		{
			try
			{
				string path = FileShell.UniquePath(DesktopDir, SanitizeFileName(name), url ? ".url" : ".lnk");
				CreateShortcutFile(path, target, url);
				NotifyFlushedAsync(SHCNE_CREATE, path);
				Logger.Log("New shortcut created: " + path + (url ? " (url)" : ""));
			}
			catch (Exception ex)
			{
				Logger.Log("New shortcut failed: " + ex.Message);
			}
		});
	}

	// The system items that can sit on the desktop, as the shell names them.
	internal const string RecycleBinItem = "shell:::{645FF040-5081-101B-9F08-00AA002F954E}";

	internal const string ThisPcItem = "shell:::{20D04FE0-3AEA-1069-A2D8-08002B30309D}";

	private static readonly string[] SystemItems = new string[]
	{
		RecycleBinItem,
		ThisPcItem,
		"shell:::{59031A47-3F72-44A7-89C5-5595FE6B30EE}",   // the user's folder
		"shell:::{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}",   // Network
		"shell:::{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}"    // Control Panel
	};

	// The file, folder or system item whose desktop label is `name`. Labels are compared as the shell shows them (hidden
	// extensions, translated names). Two items with the same label (a.txt and a.docx with extensions hidden) are never
	// guessed at, because Delete and Rename act on the answer: the caller then lets Explorer show its own menu.
	internal static bool ResolveDesktopItem(string name, out string path, out bool isDir)
	{
		path = string.Empty;
		isDir = false;
		if (string.IsNullOrWhiteSpace(name))
		{
			return false;
		}
		int hits = 0;
		foreach (string dir in new string[]
		{
			Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
			Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
		})
		{
			if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
			{
				continue;
			}
			foreach (string entry in Directory.EnumerateFileSystemEntries(dir))
			{
				// cheap filter first: the label is the file name, whole or without its extension, except for translated names
				string file = Path.GetFileName(entry);
				if (file.StartsWith(name, StringComparison.CurrentCultureIgnoreCase) && string.Equals(LabelOf(entry), name, StringComparison.CurrentCultureIgnoreCase))
				{
					hits++;
					path = entry;
				}
			}
		}
		foreach (string item in SystemItems)
		{
			if (string.Equals(LabelOf(item), name, StringComparison.CurrentCultureIgnoreCase))
			{
				hits++;
				path = item;
			}
		}
		if (hits != 1)
		{
			path = string.Empty;
			return false;
		}
		isDir = Directory.Exists(path);
		return true;
	}

	internal static bool IsSystemItem(string path)
	{
		return path.StartsWith("shell:::", StringComparison.OrdinalIgnoreCase);
	}

	internal static string LabelOf(string pathOrItem)
	{
		nint pidl = IntPtr.Zero;
		nint text = IntPtr.Zero;
		try
		{
			string parse = IsSystemItem(pathOrItem) ? pathOrItem.Substring("shell:".Length) : pathOrItem;
			if (SHParseDisplayName(parse, IntPtr.Zero, out pidl, 0u, out _) == 0 && SHGetNameFromIDList(pidl, 0u, out text) == 0)
			{
				return Marshal.PtrToStringUni(text) ?? string.Empty;
			}
		}
		catch
		{
		}
		finally
		{
			if (text != IntPtr.Zero)
			{
				Marshal.FreeCoTaskMem(text);
			}
			if (pidl != IntPtr.Zero)
			{
				Marshal.FreeCoTaskMem(pidl);
			}
		}
		return string.Empty;
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern int SHParseDisplayName(string name, nint bindContext, out nint pidl, uint attributesIn, out uint attributesOut);

	[DllImport("shell32.dll")]
	private static extern int SHGetNameFromIDList(nint pidl, uint form, out nint name);

	internal static void OpenTerminalHere()
	{
		FileShell.TerminalHere(DesktopDir, powershell: true);
	}

}
