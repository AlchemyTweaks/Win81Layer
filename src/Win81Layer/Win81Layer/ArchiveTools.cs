#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace Win81Layer;

// 7-Zip integration for the file context menu. All operations launch the 7-Zip GUI (7zG.exe), which shows its own
// progress window with a bar and a completion state, so the user always knows when a compression or extraction finishes
// (the reported pain). We deliberately launch the tool's exe rather than loading its in-process shell extension, so a
// slow or crashy handler can never take down the daily-driver shell.
internal static class ArchiveTools
{
	// Extensions 7-Zip can open/extract. Used to decide whether to offer Extract (archive) or Compress (anything else).
	private static readonly string[] ArchiveExts = new string[]
	{
		".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".tbz", ".xz", ".txz", ".zipx", ".cab", ".iso",
		".wim", ".lzh", ".lha", ".arj", ".z", ".lzma", ".cpio", ".rpm", ".deb", ".gzip", ".001"
	};

	private static string? _gui;   // 7zG.exe - GUI compress/extract with a progress window
	private static string? _fm;    // 7zFM.exe - the 7-Zip File Manager
	private static bool _probed;
	private static readonly object Gate = new object();

	private static void Probe()
	{
		if (_probed)
		{
			return;
		}
		lock (Gate)
		{
			if (_probed)
			{
				return;
			}
			try
			{
				string? dir = null;
				foreach (string key in new string[] { "SOFTWARE\\7-Zip", "SOFTWARE\\WOW6432Node\\7-Zip" })
				{
					try
					{
						using RegistryKey? k = Registry.LocalMachine.OpenSubKey(key);
						string? p = (k?.GetValue("Path") as string) ?? (k?.GetValue("Path64") as string);
						if (!string.IsNullOrEmpty(p) && Directory.Exists(p))
						{
							dir = p;
							break;
						}
					}
					catch
					{
					}
				}
				if (dir == null)
				{
					foreach (string c in new string[]
					{
						Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "7-Zip"),
						Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "7-Zip")
					})
					{
						if (Directory.Exists(c))
						{
							dir = c;
							break;
						}
					}
				}
				if (dir != null)
				{
					string g = Path.Combine(dir, "7zG.exe");
					string f = Path.Combine(dir, "7zFM.exe");
					if (File.Exists(g))
					{
						_gui = g;
					}
					if (File.Exists(f))
					{
						_fm = f;
					}
				}
			}
			catch (Exception ex)
			{
				Logger.Log("ArchiveTools probe: " + ex.Message);
			}
			_probed = true;
		}
	}

	// True once 7-Zip's GUI exe is found; the menu only shows the 7-Zip entries when this holds.
	internal static bool Available
	{
		get
		{
			Probe();
			return _gui != null;
		}
	}

	internal static bool IsArchive(string path)
	{
		if (string.IsNullOrEmpty(path))
		{
			return false;
		}
		string ext = Path.GetExtension(path);
		foreach (string a in ArchiveExts)
		{
			if (string.Equals(ext, a, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	// Compress the items into one new archive next to the first, named after it (an existing archive is never added to).
	// 7zG shows a progress window; fmt is "7z" or "zip".
	internal static void CompressTo(System.Collections.Generic.IReadOnlyList<string> paths, string fmt)
	{
		Probe();
		if (_gui == null || paths.Count == 0)
		{
			return;
		}
		string gui = _gui;
		ShellLaunch.Run(delegate
		{
			try
			{
				string first = paths[0].TrimEnd('\\');
				string dir = Path.GetDirectoryName(first) ?? string.Empty;
				string stem = Directory.Exists(first) ? Path.GetFileName(first) : Path.GetFileNameWithoutExtension(first);
				string archive = FileShell.UniquePath(dir, string.IsNullOrEmpty(stem) ? Path.GetFileName(first) : stem, "." + fmt);
				string names = "\"" + string.Join("\" \"", paths) + "\"";
				if (names.Length > 8000)
				{
					// too long for a command line: 7-Zip reads the names from a file
					string list = Path.Combine(Path.GetTempPath(), "win81-zip-" + Guid.NewGuid().ToString("N") + ".txt");
					File.WriteAllLines(list, paths);
					names = "-scsUTF-8 @\"" + list + "\"";
				}
				Start(gui, "a \"" + archive + "\" " + names);
			}
			catch (Exception ex)
			{
				Logger.Log("7-Zip compress failed: " + ex.Message);
			}
		});
	}

	internal static void ExtractHere(string path)
	{
		Extract(path, toSubfolder: false);
	}

	internal static void ExtractToFolder(string path)
	{
		Extract(path, toSubfolder: true);
	}

	private static void Extract(string path, bool toSubfolder)
	{
		Probe();
		if (_gui == null || string.IsNullOrEmpty(path))
		{
			return;
		}
		string gui = _gui;
		ShellLaunch.Run(delegate
		{
			try
			{
				string dir = Path.GetDirectoryName(path) ?? string.Empty;
				string outDir = toSubfolder ? Path.Combine(dir, StripArchiveExt(Path.GetFileName(path))) : dir;
				// x = extract with full paths; -o"dir" sets the output folder. No -y, so 7-Zip asks before overwriting.
				Start(gui, "x \"" + path + "\" -o\"" + outDir + "\"");
			}
			catch (Exception ex)
			{
				Logger.Log("7-Zip extract failed: " + ex.Message);
			}
		});
	}

	// Open an archive in the 7-Zip File Manager (falls back to the GUI exe if the FM is missing).
	internal static void Open(string path)
	{
		Probe();
		string? exe = _fm ?? _gui;
		if (exe == null || string.IsNullOrEmpty(path))
		{
			return;
		}
		string target = exe;
		ShellLaunch.Run(delegate
		{
			try
			{
				Start(target, "\"" + path + "\"");
			}
			catch (Exception ex)
			{
				Logger.Log("7-Zip open failed: " + ex.Message);
			}
		});
	}

	// "photos.tar.gz" -> "photos"; "report.zip" -> "report".
	private static string StripArchiveExt(string name)
	{
		string n = name;
		string e = Path.GetExtension(n);
		if (!string.IsNullOrEmpty(e))
		{
			n = n.Substring(0, n.Length - e.Length);
		}
		if (n.EndsWith(".tar", StringComparison.OrdinalIgnoreCase))
		{
			n = n.Substring(0, n.Length - 4);
		}
		return string.IsNullOrEmpty(n) ? name : n;
	}

	private static void Start(string exe, string args)
	{
		ProcessStartInfo psi = new ProcessStartInfo(exe, args)
		{
			UseShellExecute = false
		};
		string? wd = Path.GetDirectoryName(exe);
		if (!string.IsNullOrEmpty(wd))
		{
			psi.WorkingDirectory = wd;
		}
		Process.Start(psi);
	}
}
