#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Win81Layer;

// What a kind of file can do beyond open, copy and delete: the extra rows Windows 11 shows for text, pictures, scripts and
// disc images, plus Print and Share.
internal static class FileVerbs
{
	private static readonly HashSet<string> Text = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		".txt", ".log", ".md", ".ini", ".cfg", ".conf", ".json", ".xml", ".yml", ".yaml", ".toml", ".csv", ".srt", ".reg", ".inf",
		".bat", ".cmd", ".ps1", ".vbs", ".js", ".ts", ".css", ".html", ".htm", ".py", ".cs", ".cpp", ".c", ".h", ".sql", ".sh"
	};

	private static readonly HashSet<string> Pictures = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".bmp", ".dib", ".gif", ".tif", ".tiff"
	};

	private static readonly Dictionary<string, bool> Printable = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

	internal static bool IsText(string path) => Text.Contains(Path.GetExtension(path));

	internal static bool IsPicture(string path) => Pictures.Contains(Path.GetExtension(path));

	internal static bool IsBatch(string path) => Is(path, ".bat") || Is(path, ".cmd");

	internal static bool IsPowerShell(string path) => Is(path, ".ps1");

	internal static bool IsDiscImage(string path) => Is(path, ".iso") || Is(path, ".img");

	private static bool Is(string path, string ext) => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase);

	// With the print service switched off (Start = 4) Windows can only answer with an error, so Print is not offered.
	internal static readonly bool PrintingWorks = !(Microsoft.Win32.Registry.GetValue("HKEY_LOCAL_MACHINE\\SYSTEM\\CurrentControlSet\\Services\\Spooler", "Start", null) is 4);

	// Asked once per file type (a registry lookup), so the menu does not pay for it again.
	internal static bool CanPrint(string path)
	{
		string ext = Path.GetExtension(path);
		if (!PrintingWorks || ext.Length == 0)
		{
			return false;
		}
		if (!Printable.TryGetValue(ext, out bool can))
		{
			uint length = 0u;
			can = Pictures.Contains(ext) || (AssocQueryString(0u, 1 /* command */, ext, "print", null, ref length) >= 0 && length > 1);
			Printable[ext] = can;
		}
		return can;
	}

	// (ours, unless Windows' own was chosen)
	internal static bool EditsInNotes => SettingsStore.FastSnapshot.OwnNotes != OwnUse.Off;

	internal static void EditInNotepad(string path)
	{
		if (EditsInNotes && System.Windows.Application.Current is { } app)
		{
			app.Dispatcher.BeginInvoke((Action)delegate { NotesWindow.Open(path); });
			return;
		}
		Run(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe"), "\"" + path + "\"", path);
	}

	internal static void RunPowerShell(string path)
	{
		Run("powershell.exe", "-NoExit -ExecutionPolicy Bypass -File \"" + path + "\"", path);
	}

	private static void Run(string exe, string arguments, string path)
	{
		ShellLaunch.Run(delegate
		{
			try
			{
				Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) ?? "" })?.Dispose();
			}
			catch (Exception ex)
			{
				Logger.Log(exe + " for " + path + ": " + ex.Message);
			}
		});
	}

	internal static void Print(string path)
	{
		FileShell.Verb(path, "print", null);
	}

	// Windows' own mounting, also when another program (PowerISO, 7-Zip) opens disc images by default.
	internal static void Mount(string path)
	{
		FileShell.Verb(path, "mount", "Windows.IsoFile");
	}

	internal static void SetWallpaper(string path)
	{
		ShellLaunch.Run(delegate
		{
			try
			{
				DesktopWallpaperApi.SetPicture(path);
			}
			catch (Exception ex)
			{
				Logger.Log("wallpaper " + path + ": " + ex.Message);
			}
		});
	}

	// Windows' share window. It belongs to a window, so an invisible one stands in for it until the sharing ends.
	internal static Window? Share(IReadOnlyList<string> paths)
	{
		Window host = new Window
		{
			WindowStyle = WindowStyle.None,
			ResizeMode = ResizeMode.NoResize,
			ShowInTaskbar = false,
			AllowsTransparency = true,
			Background = System.Windows.Media.Brushes.Transparent,
			Width = 1.0,
			Height = 1.0,
			WindowStartupLocation = WindowStartupLocation.CenterScreen
		};
		try
		{
			host.Show();
			host.Activate();
			nint handle = new WindowInteropHelper(host).Handle;
			DataTransferManager manager = DataTransferManagerInterop.GetForWindow(handle);
			void Done() => host.Dispatcher.BeginInvoke((Action)host.Close);
			manager.DataRequested += async delegate(DataTransferManager _, DataRequestedEventArgs e)
			{
				DataRequestDeferral wait = e.Request.GetDeferral();
				try
				{
					List<IStorageItem> items = new List<IStorageItem>();
					foreach (string path in paths)
					{
						items.Add(Directory.Exists(path) ? await StorageFolder.GetFolderFromPathAsync(path) : await StorageFile.GetFileFromPathAsync(path));
					}
					e.Request.Data.Properties.Title = paths.Count == 1 ? Path.GetFileName(paths[0]) : paths.Count + " files";
					e.Request.Data.SetStorageItems(items);
					e.Request.Data.ShareCompleted += delegate { Done(); };
					e.Request.Data.ShareCanceled += delegate { Done(); };
				}
				catch (Exception ex)
				{
					Logger.Log("share: " + ex.Message);
					e.Request.FailWithDisplayText("This file cannot be shared.");
				}
				finally
				{
					wait.Complete();
				}
			};
			DataTransferManagerInterop.ShowShareUIForWindow(handle);
			return host;
		}
		catch (Exception ex)
		{
			Logger.Log("share: " + ex.Message);
			host.Close();
			return null;
		}
	}

	[DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
	private static extern int AssocQueryString(uint flags, int what, string ext, string? verb, System.Text.StringBuilder? text, ref uint length);
}
