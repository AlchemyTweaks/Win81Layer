#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// Icon sets of the user's own. A folder with .png or .ico files, put into the folder mods\icons, is offered in
// "Icons" by its name: folders, This PC, the Recycle Bin and Windows' own apps. What a set has no file for keeps its
// original icon, and so does every other app. The files the shell needs are made in the launcher's own data folder.
internal static class IconSets
{
	private const long MostBytes = 4L << 20;

	internal static string FolderPath => Path.Combine(Mods.TestFolder ?? Mods.Folder, "icons");

	private static string MadeFolder => Mods.TestFolder is string test ? Path.Combine(test, "made") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "icons", "sets");

	// What a file may be called, without the ending. The first name that is there wins.
	private static readonly Dictionary<string, string[]> Known = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
	{
		["folder"] = new[] { "folder", "folder-closed" },
		["folder-open"] = new[] { "folder-open", "folder" },
		["documents"] = new[] { "documents", "folder-documents" },
		["downloads"] = new[] { "downloads", "folder-downloads", "folder-download" },
		["music"] = new[] { "music", "folder-music" },
		["pictures"] = new[] { "pictures", "folder-pictures" },
		["videos"] = new[] { "videos", "folder-videos" },
		["this-pc"] = new[] { "this-pc", "computer" },
		["bin-empty"] = new[] { "bin-empty", "trash-empty", "user-trash" },
		["bin-full"] = new[] { "bin-full", "trash-full", "user-trash-full" },
		["network"] = new[] { "network", "network-workgroup" },
		["user-folder"] = new[] { "user-folder", "user-home", "home" },
		["control-panel"] = new[] { "control-panel", "settings", "preferences-system" },
		["explorer"] = new[] { "explorer", "finder", "file-manager" },
		["settings"] = new[] { "settings", "preferences-system" },
		["store"] = new[] { "store", "app-store", "softwarecenter" },
		["photos"] = new[] { "photos" },
		["calculator"] = new[] { "calculator", "calc" },
		["mail"] = new[] { "mail", "internet-mail" },
		["calendar"] = new[] { "calendar" },
		["weather"] = new[] { "weather" },
		["clock"] = new[] { "clock" },
		["notepad"] = new[] { "notepad", "textedit", "accessories-text-editor" },
		["terminal"] = new[] { "terminal" },
		["task-manager"] = new[] { "task-manager", "activity-monitor", "system-monitor" },
		["remote-desktop"] = new[] { "remote-desktop" },
		["paint"] = new[] { "paint" },
		["drive"] = new[] { "drive", "drive-harddisk" },
		["drive-system"] = new[] { "drive-system", "drive-harddisk-root", "drive", "drive-harddisk" },
		["drive-usb"] = new[] { "drive-usb", "drive-removable-media-usb", "drive-removable-media" },
		["drive-optical"] = new[] { "drive-optical" },
		["drive-network"] = new[] { "drive-network", "folder-remote" }
	};

	// Programs. A file called like the program (its .exe, or its name with - for spaces) stands for it, whatever program
	// that is; these are the ones that go by more than one name.
	private static readonly Dictionary<string, string[]> Programs = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
	{
		["chrome"] = new[] { "chrome", "google-chrome" },
		["vscode"] = new[] { "vscode", "visual-studio-code", "code" },
		["visual-studio"] = new[] { "visual-studio", "devenv" },
		["obs"] = new[] { "obs", "obs-studio", "obs64", "obs32" },
		["steam"] = new[] { "steam", "steamwebhelper" },
		["spotify"] = new[] { "spotify", "spotify-client" },
		["zoom"] = new[] { "zoom", "zoom-workplace" },
		["whatsapp"] = new[] { "whatsapp", "whatsapp.root" },
		["github"] = new[] { "github", "github-desktop", "githubdesktop" },
		["google-drive"] = new[] { "google-drive", "googledrivefs" },
		["word"] = new[] { "word", "ms-word", "winword" },
		["excel"] = new[] { "excel", "ms-excel" },
		["powerpoint"] = new[] { "powerpoint", "ms-powerpoint", "powerpnt" },
		["onenote"] = new[] { "onenote", "ms-onenote" },
		["outlook"] = new[] { "outlook", "ms-outlook", "olk", "outlook-(classic)" },
		["access"] = new[] { "access", "ms-access", "msaccess" },
		["onedrive"] = new[] { "onedrive" },
		["pgadmin"] = new[] { "pgadmin", "pgadmin4", "pgadmin-4" },
		["skype"] = new[] { "skype", "skype-for-business", "lync" },
		["mendeley"] = new[] { "mendeley", "mendeley-reference-manager" },
		["edge"] = new[] { "edge", "msedge", "microsoft-edge" },
		["python"] = new[] { "python", "pythonw" }
	};

	private static readonly Dictionary<string, string> ProgramOf = Programs.SelectMany(p => p.Value.Select(n => (Name: n, Role: p.Key))).ToDictionary(p => p.Name, p => p.Role, StringComparer.OrdinalIgnoreCase);

	// The names that mean a part of Windows: no other program takes such a picture because it happens to be called so.
	private static readonly HashSet<string> Taken = Known.Values.SelectMany(n => n).ToHashSet(StringComparer.OrdinalIgnoreCase);

	private static string[] NamesOf(string role) => Known.TryGetValue(role, out string[]? a) || Programs.TryGetValue(role, out a) ? a : new[] { role };

	// The Windows 8.1 file or picture each of these stands in for.
	private static readonly Dictionary<string, string> RoleOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		["thispc81b.ico"] = "this-pc", ["recyclebin-empty81a.ico"] = "bin-empty", ["recyclebin-full81a.ico"] = "bin-full",
		["network81.ico"] = "network", ["controlpanel81.ico"] = "control-panel", ["usersfiles81.ico"] = "user-folder",
		["folder81b.ico"] = "folder", ["folder-open81b.ico"] = "folder-open", ["documents81.ico"] = "documents",
		["downloads81.ico"] = "downloads", ["music81.ico"] = "music", ["pictures81.ico"] = "pictures", ["videos81.ico"] = "videos",
		["Explorer_81"] = "explorer", ["Photos_Windows_8.1"] = "photos", ["Calculator_Windows_8.1"] = "calculator",
		["Microsoft_Store_Windows_8.1"] = "store", ["PC_Settings_Windows_8.1"] = "settings", ["Mail_Windows_8.1"] = "mail",
		["Calendar_Windows_8.1"] = "calendar", ["Weather_Windows_8.1"] = "weather", ["Clock_81"] = "clock", ["Notepad_81"] = "notepad",
		["ControlPanel_81"] = "control-panel", ["Cmd_81"] = "terminal", ["PowerShell_81"] = "terminal", ["Terminal_81"] = "terminal",
		["TaskManager_81"] = "task-manager", ["RemoteDesktop_81"] = "remote-desktop", ["Paint_81"] = "paint",
		["Word_2013"] = "word", ["Excel_2013"] = "excel", ["PowerPoint_2013"] = "powerpoint", ["OneNote_2013"] = "onenote", ["Access_2013"] = "access",
		["OneDrive_Windows_8.1"] = "onedrive", ["Firefox"] = "firefox", ["VSCode"] = "vscode", ["VisualStudio"] = "visual-studio", ["Claude"] = "claude", ["Registry_81"] = "regedit",
		["Outlook"] = "outlook", ["drive"] = "drive", ["drive-system"] = "drive-system", ["drive-usb"] = "drive-usb", ["drive-optical"] = "drive-optical", ["drive-network"] = "drive-network",
		["Folder81"] = "folder", ["Documents_81"] = "documents", ["Pictures_81"] = "pictures", ["Videos_81"] = "videos", ["Computer_81"] = "this-pc"
	};

	private static readonly ConcurrentDictionary<string, ImageSource?> Pictures = new ConcurrentDictionary<string, ImageSource?>(StringComparer.OrdinalIgnoreCase);

	private static bool IsName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 60 && name == name.Trim() && !name.EndsWith('.') && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

	// The chosen set, or null: also when its folder is gone.
	internal static string? Active(AppSettings s) => IsName(s.IconSet) && Directory.Exists(Path.Combine(FolderPath, s.IconSet)) ? s.IconSet : null;

	internal static string[] Names()
	{
		try
		{
			return Directory.Exists(FolderPath)
				? Directory.EnumerateDirectories(FolderPath).Select(d => Path.GetFileName(d)).Where(n => IsName(n) && Known.Keys.Any(role => FileOf(n, role) != null))
					.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).Take(12).ToArray()
				: Array.Empty<string>();
		}
		catch (Exception ex)
		{
			Logger.Log("Icon sets: " + ex.Message);
			return Array.Empty<string>();
		}
	}

	// ----- the choice: "" the original icons, "81" the Windows 8.1 ones, or a set

	internal const string Win81 = "81", Own = "set-";

	// Null when only one of the two Windows 8.1 switches is on.
	internal static string? Choice(AppSettings s) => Active(s) is string set ? Own + set : s.ReplaceSystemIcons != s.Replace81AppIcons ? null : s.ReplaceSystemIcons ? Win81 : "";

	internal static (string Id, string Label)[] Choices() => new[] { ("", "Original"), (Win81, "Windows 8.1") }.Concat(Names().Select(n => (Own + n, n))).ToArray();

	// One click there and one back: the shell's icons and those of the launcher change together.
	internal static void Choose(string id)
	{
		Save(id);
		Show();
	}

	private static void Save(string id) => SettingsStore.Update(delegate(AppSettings x)
	{
		x.IconSet = id.StartsWith(Own, StringComparison.Ordinal) ? id.Substring(Own.Length) : "";
		x.ReplaceSystemIcons = x.Replace81AppIcons = id == Win81;
	});

	// The icons as the settings say, in Explorer and in the launcher.
	internal static void Show()
	{
		SettingsWorld.Current.ApplyShellIcons();
		AppIconOverrides.RefreshAllSurfaces();
	}

	// The id for a name as it is typed: "original", "81" or a set there is. Null: there is none of that name.
	internal static string? IdOf(string? name) => string.Equals(name, "original", StringComparison.OrdinalIgnoreCase) ? "" : name == Win81 ? Win81
		: Names().FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) is string set ? Own + set : null;

	// --icon-set <name> [--desktop-folders on|off]: from another process; the running shell is told and shows it.
	internal static void ChooseFromOutside(string? name, string? desktopFolders = null)
	{
		Save(IdOf(name) ?? throw new ArgumentException("--icon-set requires original, 81 or one of: " + string.Join(", ", Names())));
		if (desktopFolders is "on" or "off")
		{
			SettingsStore.Update(delegate(AppSettings x) { x.IconDesktopFolders = desktopFolders == "on"; });
		}
		ShellProfileChangeSignal.Set();
		Logger.Log("Icons: " + name + ", chosen by command.");
	}

	// For the macOS style profile: the user's own Mac set when there is one, otherwise the original icons.
	internal static string ForMac() => Names().FirstOrDefault(IsMac) ?? "";

	private static string? FileOf(string set, string role) => NamesOf(role).SelectMany(n => new[] { ".png", ".ico" }.Select(e => Path.Combine(FolderPath, set, n + e))).FirstOrDefault(File.Exists);

	// The icon file for the shell in place of a Windows 8.1 one; null when the set has none. Its name changes with its
	// content: the shell shows an old picture as long as the path is the same.
	internal static string? IcoFor(string set, string file81)
	{
		if (!RoleOf.TryGetValue(file81, out string? role) || FileOf(set, role) is not string source)
		{
			return null;
		}
		try
		{
			byte[] b = ReadLimited(source);
			string made = Path.Combine(MadeFolder, role + "-" + Convert.ToHexString(SHA256.HashData(b), 0, 6).ToLowerInvariant() + ".ico");
			if (!File.Exists(made))
			{
				byte[] ico = source.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) ? b : MakeIco(b);
				Directory.CreateDirectory(MadeFolder);
				string part = made + "." + Environment.ProcessId + ".part";
				File.WriteAllBytes(part, ico);
				File.Move(part, made, overwrite: true);
			}
			return made;
		}
		catch (Exception ex)
		{
			Logger.Log($"Icon sets: {set}, {role}: {ex.Message}");
			return null;
		}
	}

	// The picture for a Start tile or a button of the bar in place of a Windows 8.1 one.
	internal static ImageSource? PictureFor(string set, string asset81, bool small) => RoleOf.TryGetValue(asset81, out string? role) && FileOf(set, role) is string source ? Picture(set, role, source, small) : null;

	// The picture for a program by the name of its .exe or its own name.
	internal static ImageSource? PictureOf(string set, string program, bool small)
	{
		string name = program.Trim().Replace(' ', '-');
		if (!IsName(name) || Taken.Contains(name))
		{
			return null;
		}
		string role = ProgramOf.GetValueOrDefault(name) ?? name.ToLowerInvariant();
		return FileOf(set, role) is string source ? Picture(set, role, source, small) : null;
	}

	private static ImageSource? Picture(string set, string role, string source, bool small)
	{
		return Pictures.GetOrAdd(source + "|" + File.GetLastWriteTimeUtc(source).Ticks + (small ? "|s" : "|l"), delegate
		{
			try
			{
				using MemoryStream m = new MemoryStream(ReadLimited(source));
				BitmapSource best = BitmapDecoder.Create(m, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames.OrderByDescending(f => f.PixelWidth).First();
				return Sized(best, Math.Min(best.PixelWidth, small ? 96 : 256));
			}
			catch (Exception ex)
			{
				Logger.Log($"Icon sets: {set}, {role}: {ex.Message}");
				return null;
			}
		});
	}

	// Whether the programs the set has no picture of stand on a tile of the same shape: unless it was said otherwise, with
	// a set of Mac icons only.
	internal static bool Shapes(AppSettings s) => Active(s) is string set && (s.IconSetShape ?? IsMac(set));

	private static bool IsMac(string set) => set.StartsWith("Mac", StringComparison.OrdinalIgnoreCase) || set.StartsWith("Apple", StringComparison.OrdinalIgnoreCase);

	// Changes with the choice and the files behind it.
	internal static string Stamp(AppSettings s)
	{
		if (Active(s) is not string set)
		{
			return "";
		}
		try
		{
			return set + (Shapes(s) ? "+" + IconShape.Version : "") + ":" + new DirectoryInfo(Path.Combine(FolderPath, set)).EnumerateFiles().Select(f => f.LastWriteTimeUtc.Ticks ^ f.Length).Aggregate(17L, (a, b) => unchecked(a * 31L + b)).ToString("x");
		}
		catch
		{
			return set;
		}
	}

	private static byte[] ReadLimited(string path) => new FileInfo(path).Length <= MostBytes ? File.ReadAllBytes(path) : throw new InvalidDataException("the file is too large");

	internal static BitmapSource Sized(BitmapSource from, int px)
	{
		BitmapSource s = new FormatConvertedBitmap(from, PixelFormats.Pbgra32, null, 0.0);   // (scaled so, no edge gets a light seam)
		if (s.PixelWidth != px)
		{
			s = new TransformedBitmap(s, new ScaleTransform((double)px / s.PixelWidth, (double)px / s.PixelHeight));
		}
		s = new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0.0);
		// One dot is one unit: a picture may say it is meant for 576 dots per inch, and where icons are drawn 1:1 it would be a speck.
		byte[] dots = new byte[s.PixelWidth * s.PixelHeight * 4];
		s.CopyPixels(dots, s.PixelWidth * 4, 0);
		BitmapSource done = BitmapSource.Create(s.PixelWidth, s.PixelHeight, 96.0, 96.0, PixelFormats.Bgra32, null, dots, s.PixelWidth * 4);
		done.Freeze();
		return done;
	}

	// One picture as an icon file with the sizes the shell asks for.
	internal static byte[] MakeIco(byte[] png)
	{
		using MemoryStream m = new MemoryStream(png);
		BitmapSource from = BitmapFrame.Create(m, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
		if (from.PixelWidth != from.PixelHeight || from.PixelWidth < 32)
		{
			throw new InvalidDataException("the picture is not square or too small");
		}
		List<(int Px, byte[] Data)> all = new List<(int, byte[])>();
		foreach (int px in new[] { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 })
		{
			PngBitmapEncoder e = new PngBitmapEncoder();
			e.Frames.Add(BitmapFrame.Create(Sized(from, px)));
			using MemoryStream o = new MemoryStream();
			e.Save(o);
			all.Add((px, o.ToArray()));
		}
		using MemoryStream file = new MemoryStream();
		using BinaryWriter w = new BinaryWriter(file, Encoding.ASCII, leaveOpen: true);
		w.Write((short)0);
		w.Write((short)1);
		w.Write((short)all.Count);
		int at = 6 + 16 * all.Count;
		foreach ((int px, byte[] data) in all)
		{
			w.Write((byte)(px & 0xFF));
			w.Write((byte)(px & 0xFF));
			w.Write((short)0);
			w.Write((short)1);
			w.Write((short)32);
			w.Write(data.Length);
			w.Write(at);
			at += data.Length;
		}
		foreach ((int _, byte[] data) in all)
		{
			w.Write(data);
		}
		w.Flush();
		return file.ToArray();
	}

	internal static void OpenFolder()
	{
		try
		{
			Directory.CreateDirectory(FolderPath);
			System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(FolderPath) { UseShellExecute = true })?.Dispose();
		}
		catch (Exception ex)
		{
			Logger.Log("Icon sets: " + ex.Message);
		}
	}
}
