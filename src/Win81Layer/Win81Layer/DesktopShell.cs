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
	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct SHFILEOPSTRUCT
	{
		public nint hwnd;

		public uint wFunc;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string pFrom;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string pTo;

		public ushort fFlags;

		[MarshalAs(UnmanagedType.Bool)]
		public bool fAnyOperationsAborted;

		public nint hNameMappings;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string lpszProgressTitle;
	}

	private const uint SHCNE_CREATE = 2u;

	private const uint SHCNE_MKDIR = 8u;

	private const uint SHCNE_UPDATEDIR = 4096u;

	private const uint SHCNF_PATHW = 5u;

	// Blocks until the shell has processed the event (~15 ms); only ever sent through NotifyFlushedAsync, so no caller waits.
	private const uint SHCNF_FLUSH = 4096u;

	private const uint FO_MOVE = 1u;

	private const uint FO_COPY = 2u;

	private const ushort FOF_ALLOWUNDO = 64;

	private const ushort FOF_NOCONFIRMMKDIR = 512;

	private static string DesktopDir => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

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

	private static string UniquePath(string dir, string name, string ext)
	{
		string path = Path.Combine(dir, name + ext);
		int n = 2;
		while (File.Exists(path))
		{
			path = Path.Combine(dir, name + " (" + n + ")" + ext);
			n++;
		}
		return path;
	}

	// Writes the shortcut file directly: a .url internet shortcut for a web link, or a .lnk through WScript.Shell for a file,
	// folder or program. The old rundll32 appwiz.cpl,NewLinkHere wizard opened but created nothing on this Windows build.
	private static void CreateShortcutFile(string path, string target, bool isUrl)
	{
		if (isUrl)
		{
			File.WriteAllText(path, "[InternetShortcut]\r\nURL=" + target + "\r\n", new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			return;
		}
		Type shellType = Type.GetTypeFromProgID("WScript.Shell");
		if ((object)shellType == null)
		{
			return;
		}
		dynamic shell = Activator.CreateInstance(shellType);
		if ((object)shell == null)
		{
			return;
		}
		dynamic sc = null;
		try
		{
			sc = shell.CreateShortcut(path);
			sc.TargetPath = target;
			try
			{
				string? dir = Path.GetDirectoryName(target);
				if (Directory.Exists(target)) { sc.WorkingDirectory = target; }
				else if (!string.IsNullOrEmpty(dir)) { sc.WorkingDirectory = dir; }
			}
			catch
			{
			}
			sc.Save();
		}
		finally
		{
			try { if (sc != null) { Marshal.FinalReleaseComObject(sc); } } catch { }
			try { Marshal.FinalReleaseComObject(shell); } catch { }
		}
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
		ShellLaunch.Run(delegate
		{
			try
			{
				if (!Clipboard.ContainsFileDropList())
				{
					return;
				}
				StringCollection files = Clipboard.GetFileDropList();
				if (files.Count == 0)
				{
					return;
				}
				bool move = false;
				try
				{
					if (Clipboard.GetData("Preferred DropEffect") is MemoryStream ms && ms.Length >= 4)
					{
						byte[] buf = new byte[4];
						ms.ReadExactly(buf, 0, 4);
						int effect = BitConverter.ToInt32(buf, 0);
						move = (effect & 2) != 0;
					}
				}
				catch
				{
				}
				string from = string.Join('\0', files.Cast<string>()) + "\0\0";
				string to = DesktopDir + "\0\0";
				SHFILEOPSTRUCT op = new SHFILEOPSTRUCT
				{
					wFunc = (move ? 1u : 2u),
					pFrom = from,
					pTo = to,
					fFlags = 576
				};
				SHFileOperation(ref op);
			}
			catch (Exception ex)
			{
				Logger.Log("Desktop paste failed: " + ex.Message);
			}
		});
	}

	internal static void NewFolder()
	{
		ShellLaunch.Run(delegate
		{
			try
			{
				string baseName = "New folder";
				string path = Path.Combine(DesktopDir, baseName);
				int i = 2;
				while (Directory.Exists(path) || File.Exists(path))
				{
					path = Path.Combine(DesktopDir, $"{baseName} ({i})");
					i++;
				}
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
		ShellLaunch.Run(delegate
		{
			try
			{
				string ext = (item.Ext.StartsWith('.') ? item.Ext : ("." + item.Ext));
				string baseName = "New " + item.Label;
				string path = Path.Combine(DesktopDir, baseName + ext);
				int i = 2;
				while (File.Exists(path) || Directory.Exists(path))
				{
					path = Path.Combine(DesktopDir, $"{baseName} ({i}){ext}");
					i++;
				}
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
		string finalName = SanitizeFileName(string.IsNullOrWhiteSpace(name) ? DefaultShortcutName(target, url) : name);
		string finalTarget = target;
		ShellLaunch.Run(delegate
		{
			try
			{
				string path = UniquePath(DesktopDir, finalName, url ? ".url" : ".lnk");
				CreateShortcutFile(path, finalTarget, url);
				NotifyFlushedAsync(SHCNE_CREATE, path);
				Logger.Log("New shortcut created: " + path + (url ? " (url)" : ""));
			}
			catch (Exception ex)
			{
				Logger.Log("New shortcut failed: " + ex.Message);
			}
		});
	}

	// Resolve a desktop icon's label (read via MSAA) to a real file or folder on the user or public Desktop, so the shell
	// can show its OWN file context menu for it. Returns false for special items (Recycle Bin, This PC) that are not files.
	internal static bool ResolveDesktopItem(string name, out string path, out bool isDir)
	{
		path = string.Empty;
		isDir = false;
		if (string.IsNullOrWhiteSpace(name))
		{
			return false;
		}
		string[] roots = new string[]
		{
			Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
			Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
		};
		foreach (string dir in roots)
		{
			if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
			{
				continue;
			}
			foreach (string ext in new string[] { ".lnk", ".url", ".exe", "" })
			{
				string cand = Path.Combine(dir, name + ext);
				if (File.Exists(cand))
				{
					path = cand;
					isDir = false;
					return true;
				}
			}
			string folder = Path.Combine(dir, name);
			if (Directory.Exists(folder))
			{
				path = folder;
				isDir = true;
				return true;
			}
			// The icon label can differ from the file name only by a hidden extension; match on the stem as a fallback.
			try
			{
				foreach (string entry in Directory.EnumerateFileSystemEntries(dir))
				{
					if (string.Equals(Path.GetFileNameWithoutExtension(entry), name, StringComparison.OrdinalIgnoreCase))
					{
						path = entry;
						isDir = Directory.Exists(entry);
						return true;
					}
				}
			}
			catch
			{
			}
		}
		return false;
	}

	internal static void OpenTerminalHere()
	{
		string dir = DesktopDir;
		ShellLaunch.Run(delegate
		{
			try
			{
				Process.Start(new ProcessStartInfo("cmd.exe")
				{
					UseShellExecute = true,
					WorkingDirectory = dir
				});
			}
			catch (Exception ex)
			{
				Logger.Log("Open command prompt here failed: " + ex.Message);
			}
		});
	}

	internal static void OpenPowerShellHere()
	{
		string dir = DesktopDir;
		ShellLaunch.Run(delegate
		{
			try
			{
				Process.Start(new ProcessStartInfo("powershell.exe")
				{
					UseShellExecute = true,
					WorkingDirectory = dir
				});
			}
			catch (Exception ex)
			{
				Logger.Log("Open PowerShell here failed: " + ex.Message);
			}
		});
	}

	// Elevated PowerShell in the Desktop folder (UAC prompt via the "runas" verb). A cancelled UAC prompt throws
	// Win32Exception 1223 which is swallowed here — never breaks the shell.
	internal static void OpenPowerShellHereAdmin()
	{
		string dir = DesktopDir;
		ShellLaunch.Run(delegate
		{
			try
			{
				Process.Start(new ProcessStartInfo("powershell.exe")
				{
					UseShellExecute = true,
					Verb = "runas",
					WorkingDirectory = dir
				});
			}
			catch (Exception ex)
			{
				Logger.Log("Open PowerShell here (admin) failed/cancelled: " + ex.Message);
			}
		});
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);
}
