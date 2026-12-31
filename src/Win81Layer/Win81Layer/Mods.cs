#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Win81Layer;

// The user's own changes, in plain files under %LOCALAPPDATA%\Win81Layer\mods. No code is loaded from there:
//   theme.json  the Dark rest colours by name, read once at start
//   menus.json  rows to hide and rows to add in the launcher's menus, read again when the file changes
// A missing or broken file means "no changes", so a mistake can never keep the launcher from starting.
internal static class Mods
{
	internal sealed class MenuAction
	{
		public string Name { get; set; } = string.Empty;

		// desktop, taskbar, file or folder
		public string Menu { get; set; } = "desktop";

		public string Run { get; set; } = string.Empty;

		// {path} is the clicked file or folder, {folder} the folder it is in
		public string Args { get; set; } = string.Empty;

		// file menu only: ".png", ".jpg"; empty means every file
		public List<string> Types { get; set; } = new List<string>();

		public bool Admin { get; set; }

		// a Segoe Fluent Icons code such as "E8A5"
		public string Icon { get; set; } = string.Empty;

		public bool Enabled { get; set; } = true;
	}

	internal sealed class MenuFile
	{
		public List<string> Hide { get; set; } = new List<string>();

		public List<MenuAction> Add { get; set; } = new List<MenuAction>();
	}

	private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
	{
		PropertyNameCaseInsensitive = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true
	};

	internal static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "mods");

	// Tests point this at their own folder; other diagnostics see no mods, so their pictures never depend on the user's.
	internal static string? TestFolder;

	private static string? ActiveFolder => TestFolder ?? (SettingsStore.ReadOnlyDiagnostics ? null : Folder);

	// ----- colours

	private static readonly (string Name, string Hex)[] Defaults = new (string, string)[16]
	{
		("canvas", "#000000"), ("panel", "#0A0A0A"), ("popup", "#0F0F0F"), ("card", "#121212"), ("field", "#141414"),
		("hover", "#1F1F1F"), ("pressed", "#2A2A2A"), ("menuHover", "#262626"), ("separator", "#262626"), ("outline", "#4D4D4D"),
		("text", "#E3DCD3"), ("text2", "#AAAAAA"),
		("accent", "#705948"), ("accentFill", "#7C6350"), ("accentLine", "#A48670"), ("accentText", "#C0AB9B")
	};

	// The same colours in the Premium look: warm instead of neutral, and each step up is a little lighter than the one below.
	private static readonly (string Name, string Hex)[] PremiumDefaults = new (string, string)[16]
	{
		("canvas", "#0C0B0A"), ("panel", "#141210"), ("popup", "#191614"), ("card", "#1E1A18"), ("field", "#221E1B"),
		("hover", "#2A2521"), ("pressed", "#362F2A"), ("menuHover", "#2F2925"), ("separator", "#2B2622"), ("outline", "#3B342E"),
		("text", "#F0E9E0"), ("text2", "#BCB2A7"),
		("accent", "#7D5E49"), ("accentFill", "#86634B"), ("accentLine", "#CF9C74"), ("accentText", "#E0B793")
	};

	internal static IReadOnlyList<(string Name, string Hex)> PremiumTable => PremiumDefaults;

	private static Dictionary<string, Color>? _colors;

	internal static Color ThemeColor(string name)
	{
		_colors ??= ReadColors(ActiveFolder);
		return _colors.TryGetValue(name, out Color c) ? c : ColorThemes.Named(name) ?? Parse((Look.Premium ? PremiumDefaults : Defaults).First(d => d.Name == name).Hex);
	}

	// A colour written as text in one of the Dark rest tables: when it is one of the named colours, the user's version of it.
	internal static Color Themed(string hex)
	{
		foreach ((string name, string normal) in Look.Premium ? Defaults.Concat(PremiumDefaults) : Defaults)
		{
			if (hex.EndsWith(normal.Substring(1), StringComparison.OrdinalIgnoreCase) && (hex.Length == 7 || hex.StartsWith("#FF", StringComparison.OrdinalIgnoreCase)))
			{
				return ThemeColor(name);
			}
		}
		return Look.Warm(Parse(hex));
	}

	private static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);

	internal static Dictionary<string, Color> ReadColors(string? folder)
	{
		Dictionary<string, Color> colors = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);
		try
		{
			string file = Path.Combine(folder ?? string.Empty, "theme.json");
			if (folder == null || !File.Exists(file))
			{
				return colors;
			}
			foreach (KeyValuePair<string, JsonElement> pair in JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(file), Options) ?? new Dictionary<string, JsonElement>())
			{
				try
				{
					if (pair.Value.ValueKind == JsonValueKind.String && ColorConverter.ConvertFromString(pair.Value.GetString()) is Color c)
					{
						c.A = 255;   // the surfaces add their own transparency
						colors[pair.Key] = c;
					}
				}
				catch (FormatException)
				{
					Logger.Log("mods: theme.json: '" + pair.Key + "' is not a colour");
				}
			}
			Logger.Log($"mods: theme.json: {colors.Count} colours");
		}
		catch (Exception ex)
		{
			Logger.Log("mods: theme.json skipped: " + ex.Message);
		}
		return colors;
	}

	// ----- menus

	private static MenuFile _menus = new MenuFile();

	private static DateTime _menusStamp;

	// Goes up every time menus.json was read again: a cached menu built for an older number is built again.
	internal static int Version { get; private set; }

	internal static MenuFile Menus()
	{
		string? folder = ActiveFolder;
		if (folder == null)
		{
			return _menus;
		}
		try
		{
			string file = Path.Combine(folder, "menus.json");
			DateTime stamp = File.GetLastWriteTimeUtc(file);   // the year 1601 when there is no file
			if (stamp == _menusStamp)
			{
				return _menus;
			}
			_menusStamp = stamp;
			Version++;
			_menus = File.Exists(file) ? JsonSerializer.Deserialize<MenuFile>(File.ReadAllText(file), Options) ?? new MenuFile() : new MenuFile();
			_menus.Hide ??= new List<string>();
			_menus.Add = (_menus.Add ?? new List<MenuAction>()).Where(a => a is { Enabled: true } && !string.IsNullOrWhiteSpace(a.Name) && !string.IsNullOrWhiteSpace(a.Run)).ToList();
			Logger.Log($"mods: menus.json: {_menus.Add.Count} added, {_menus.Hide.Count} hidden");
		}
		catch (Exception ex)
		{
			_menus = new MenuFile();
			Logger.Log("mods: menus.json skipped: " + ex.Message);
		}
		return _menus;
	}

	// Called once on a menu that was just built. target: the clicked file or folder, read when a row is clicked.
	internal static void ApplyTo(ItemsControl menu, string kind, Func<string?>? target = null)
	{
		MenuFile file = Menus();
		if (file.Hide.Count > 0)
		{
			HideRows(menu, file.Hide);
		}
		List<MenuAction> mine = file.Add.Where(a => string.Equals(a.Menu, kind, StringComparison.OrdinalIgnoreCase)).ToList();
		if (mine.Count == 0)
		{
			return;
		}
		Separator line = TaskbarContextMenu.Sep();
		menu.Items.Add(line);
		List<(MenuItem Row, MenuAction Action)> rows = new List<(MenuItem, MenuAction)>();
		foreach (MenuAction action in mine)
		{
			MenuItem row = TaskbarContextMenu.LeafCaptured(action.Name, Glyph(action.Icon), () => target?.Invoke() ?? string.Empty, p => Start(action, p));
			rows.Add((row, action));
			menu.Items.Add(row);
		}
		if (target != null && menu is ContextMenu context)
		{
			context.Opened += delegate
			{
				string ext = Path.GetExtension(target() ?? string.Empty);
				bool any = false;
				foreach ((MenuItem row, MenuAction action) in rows)
				{
					bool fits = Fits(action, ext);
					any |= fits;
					row.Visibility = fits ? Visibility.Visible : Visibility.Collapsed;
				}
				line.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
			};
		}
	}

	internal static bool Fits(MenuAction action, string ext)
	{
		return action.Types == null || action.Types.Count == 0
			|| action.Types.Any(t => string.Equals("." + t.TrimStart('.', '*'), ext, StringComparison.OrdinalIgnoreCase));
	}

	internal static int Glyph(string? code)
	{
		return int.TryParse(code, System.Globalization.NumberStyles.HexNumber, null, out int glyph) && glyph is >= 0xE000 and <= 0xF8FF ? glyph : 0xE768;
	}

	private static void HideRows(ItemsControl menu, List<string> names)
	{
		foreach (object item in menu.Items)
		{
			if (item is not MenuItem row)
			{
				continue;
			}
			if (row.Header is string header && names.Any(n => string.Equals(n.TrimEnd('.', ' '), header.TrimEnd('.', ' '), StringComparison.OrdinalIgnoreCase)))
			{
				row.Visibility = Visibility.Collapsed;
			}
			else if (row.HasItems)
			{
				HideRows(row, names);
			}
		}
		TidySeparators(menu);
	}

	// No separator first, last or next to another one once rows are hidden.
	private static void TidySeparators(ItemsControl menu)
	{
		Separator? pending = null;
		bool seen = false;
		foreach (object item in menu.Items)
		{
			if (item is Separator s)
			{
				s.Visibility = Visibility.Collapsed;
				if (seen)
				{
					pending ??= s;
				}
			}
			else if (item is UIElement { Visibility: Visibility.Visible })
			{
				if (pending != null)
				{
					pending.Visibility = Visibility.Visible;
					pending = null;
				}
				seen = true;
			}
		}
	}

	internal static ProcessStartInfo StartInfo(MenuAction action, string path)
	{
		string folder = path.Length == 0 ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) : Path.GetDirectoryName(path) ?? path;
		string Fill(string text) => Environment.ExpandEnvironmentVariables(text).Replace("{path}", path).Replace("{folder}", folder);
		ProcessStartInfo info = new ProcessStartInfo(Fill(action.Run), Fill(action.Args ?? string.Empty)) { UseShellExecute = true, WorkingDirectory = folder };
		if (action.Admin)
		{
			info.Verb = "runas";
		}
		return info;
	}

	private static void Start(MenuAction action, string path)
	{
		ShellLaunch.Run(delegate
		{
			try
			{
				Process.Start(StartInfo(action, path))?.Dispose();
			}
			catch (Exception ex)
			{
				Logger.Log("mods: '" + action.Name + "' did not start: " + ex.Message);
			}
		});
	}

	// ----- the folder

	// Opens the folder; the first time it is filled with examples that change nothing until they are edited.
	internal static void OpenFolder()
	{
		ShellLaunch.Run(delegate
		{
			try
			{
				WriteExamples(Folder);
				Process.Start(new ProcessStartInfo(Folder) { UseShellExecute = true })?.Dispose();
			}
			catch (Exception ex)
			{
				Logger.Log("mods: folder: " + ex.Message);
			}
		});
	}

	internal static void WriteExamples(string folder)
	{
		Directory.CreateDirectory(folder);
		WriteNew(Path.Combine(folder, "menus.json"), MenusExample);
		WriteNew(Path.Combine(folder, "theme example.json"), ThemeExampleNow());
	}

	private static void WriteNew(string file, string text)
	{
		if (!File.Exists(file))
		{
			File.WriteAllText(file, text);
		}
	}

	private const string MenusExample = """
{
  // Rows you do not want, by their name in the menu. Example: [ "Compress", "Sort by" ]
  "hide": [],

  // Your own rows. Save the file and right-click again: no restart needed.
  //   menu   desktop, taskbar, file or folder
  //   run    a program, a script, a folder or a web address
  //   args   {path} is what you clicked, {folder} is the folder it is in
  //   types  only for these files, for example [ ".png", ".jpg" ]
  //   icon   a code from https://learn.microsoft.com/windows/apps/design/style/segoe-fluent-icons-font
  "add": [
    { "enabled": false, "menu": "file", "name": "Edit in Notepad", "run": "notepad.exe", "args": "\"{path}\"", "types": [ ".txt", ".json", ".log" ], "icon": "E70F" },
    { "enabled": false, "menu": "desktop", "name": "Downloads", "run": "shell:Downloads", "icon": "E896" },
    { "enabled": false, "menu": "taskbar", "name": "Services", "run": "services.msc", "admin": true, "icon": "E912" }
  ]
}
""";

	// The example lists the colours of the look that is on.
	private static string ThemeExampleNow()
	{
		string text = ThemeExample;
		if (Look.Premium)
		{
			foreach ((string name, string hex) in PremiumDefaults)
			{
				text = System.Text.RegularExpressions.Regex.Replace(text, "(\"" + name + "\":\\s+)\"#[0-9A-F]{6}\"", "$1\"" + hex + "\"");
			}
		}
		return text;
	}

	private const string ThemeExample = """
{
  // Rename this file to theme.json and restart the launcher. These are the colours of the Dark rest look.
  // Leave a line out to keep its normal colour.
  "canvas":     "#000000",
  "panel":      "#0A0A0A",
  "popup":      "#0F0F0F",
  "card":       "#121212",
  "field":      "#141414",
  "hover":      "#1F1F1F",
  "pressed":    "#2A2A2A",
  "menuHover":  "#262626",
  "separator":  "#262626",
  "outline":    "#4D4D4D",
  "text":       "#E3DCD3",
  "text2":      "#AAAAAA",
  "accent":     "#705948",
  "accentFill": "#7C6350",
  "accentLine": "#A48670",
  "accentText": "#C0AB9B"
}
""";
}
