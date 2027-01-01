#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace Win81Layer;

// When one of the launcher's small programs opens: never, in place of Windows' own, or for every file it can show.
public enum OwnUse { Off, Instead, Always }

// The launcher's small programs and what of Windows each stands for. A program somebody has chosen for a kind of file (VLC,
// Photoshop, an editor) keeps it: ours only takes what would have opened in the program that comes with Windows.
internal static class OwnApps
{
	internal sealed record App(string Id, Func<AppSettings, OwnUse> Use, string[] Names, string[] Packages, Action? Open, Func<string, bool>? Shows = null, Action<string>? File = null, string[]? Handlers = null);

	internal static readonly App[] All =
	{
		new App("notes", s => s.OwnNotes, new[] { "notepad" }, new[] { "Microsoft.WindowsNotepad_" }, () => NotesWindow.Open(), Texts, p => NotesWindow.Open(p), new[] { @"\notepad.exe", "Microsoft.WindowsNotepad_" }),
		new App("calc", s => s.OwnCalc ? OwnUse.Instead : OwnUse.Off, new[] { "calc", "calculator" }, new[] { "Microsoft.WindowsCalculator_" }, CalcWindow.Open),
		// (the programs "Photos" and "Media Player" themselves, opened without a file, stay Windows' own: they show a collection)
		new App("photos", s => s.OwnPhotos, Array.Empty<string>(), Array.Empty<string>(), null, PhotosWindow.CanShow, PhotosWindow.Open, new[] { "Microsoft.Windows.Photos_", "PhotoViewer.dll" }),
		new App("play", s => s.OwnPlayer, Array.Empty<string>(), Array.Empty<string>(), null, PlayFacts.Known, p => PlayWindow.Open(p), new[] { "Microsoft.ZuneMusic_", "Microsoft.ZuneVideo_", "wmplayer.exe" }),
		new App("reg", s => Tool(s, "reg"), new[] { "regedit" }, Array.Empty<string>(), () => RegWindow.Open()),
		new App("pol", s => Tool(s, "pol"), new[] { "gpedit.msc" }, Array.Empty<string>(), () => PolWindow.Open()),
		new App("svc", s => Tool(s, "svc"), new[] { "services.msc" }, Array.Empty<string>(), () => SvcWindow.Open()),
		new App("tsk", s => Tool(s, "tsk"), new[] { "taskschd.msc" }, Array.Empty<string>(), () => TskWindow.Open()),
		new App("seek", s => s.OwnSeek && SeekEngine.Ready() ? OwnUse.Instead : OwnUse.Off, new[] { "everything.exe" }, Array.Empty<string>(), () => SeekWindow.Open()),
	};

	internal static readonly string[] Tools = { "reg", "pol", "svc", "tsk" };

	internal static bool ToolOn(AppSettings s, string id) => id == "seek" ? s.OwnSeek : s.OwnTools is { } some ? some.Split(';').Contains(id) : s.OwnAdvanced;

	private static OwnUse Tool(AppSettings s, string id) => ToolOn(s, id) ? OwnUse.Instead : OwnUse.Off;

	internal static void SetTool(AppSettings s, string id, bool on)
	{
		if (id == "seek")
		{
			s.OwnSeek = on;
			return;
		}
		s.OwnTools = string.Join(';', Tools.Where(t => t == id ? on : ToolOn(s, t)));
		s.OwnAdvanced = s.OwnTools.Length > 0;
	}

	// These do something when they are opened; they are never only shown.
	private static readonly HashSet<string> Doers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".exe", ".com", ".bat", ".cmd", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".msi", ".msc", ".reg", ".scr", ".lnk", ".url", ".cpl", ".hta", ".inf", ".pif", ".appref-ms", ".html", ".htm", ".xhtml", ".svg" };

	private static readonly HashSet<string> Plain = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".txt", ".log", ".ini", ".cfg", ".conf", ".csv", ".tsv", ".yaml", ".yml", ".toml", ".env", ".gitignore", ".gitattributes", ".editorconfig", ".nfo", ".srt", ".diz", ".me" };

	private static bool Texts(string path) => Plain.Contains(Path.GetExtension(path)) || NotesColours.NameFor(path).Length > 0;

	private static OwnUse Now(App a) => a.Use(SettingsStore.FastSnapshot);

	// ----- a program of Windows by its name, its path or its entry in Start

	internal static App? ByName(string launchPath)
	{
		string path = launchPath.Trim().Trim('"');
		foreach (App a in All)
		{
			if (a.Names.Any(n => n.Contains('.') ? Path.GetFileName(path).Equals(n, StringComparison.OrdinalIgnoreCase) : OwnWindows.Named(path, n)) || path.IndexOf('!') > 0 && a.Packages.Any(p => path[(path.LastIndexOf('\\') + 1)..].StartsWith(p, StringComparison.OrdinalIgnoreCase)))
			{
				return a;
			}
		}
		return null;
	}

	// notepad.exe with a file behind it opens that file; anything else behind a name is Windows' own business.
	internal static bool TryProgram(string launchPath, string? arguments, bool asAdmin)
	{
		if (asAdmin || ByName(launchPath) is not { } a || Now(a) == OwnUse.Off || Application.Current is not { } app)
		{
			return false;
		}
		string file = (arguments ?? "").Trim();
		if (file.Length == 0)
		{
			if (a.Open == null)
			{
				return false;
			}
			app.Dispatcher.BeginInvoke(a.Open);
			return true;
		}
		file = file.Trim('"');
		if (a.File == null || file.StartsWith('/') || !Path.IsPathRooted(file) || !File.Exists(file))
		{
			return false;
		}
		app.Dispatcher.BeginInvoke(a.File, file);
		return true;
	}

	// ----- a file

	// handler: what Windows would open it with (looked up when it is needed; the tests say it).
	internal static App? ForFile(string path, Func<string, string>? handler = null, AppSettings? settings = null)
	{
		string kind = Path.GetExtension(path);
		if (kind.Length == 0 || Doers.Contains(kind))
		{
			return null;
		}
		AppSettings s = settings ?? SettingsStore.FastSnapshot;
		App[] on = All.Where(a => a.File != null && a.Use(s) != OwnUse.Off).ToArray();
		if (on.Length == 0)
		{
			return null;
		}
		if (on.FirstOrDefault(a => a.Use(s) == OwnUse.Always && a.Shows!(path)) is { } always)
		{
			return always;
		}
		string with = (handler ?? Handler)(kind);
		foreach (App a in on)
		{
			// (a picture that an old registration gives to the notepad is still opened by what can show it)
			if (with.Length == 0 ? a.Shows!(path) : a.Handlers!.Any(h => with.Contains(h, StringComparison.OrdinalIgnoreCase)) && (a.Id == "notes" || a.Shows!(path)))
			{
				return a;
			}
		}
		return null;
	}

	// Any thread. False: Windows opens it.
	internal static bool TryFile(string path)
	{
		try
		{
			if (Application.Current is not { } app || !Path.IsPathRooted(path) || ForFile(path) is not { } a || !File.Exists(path))
			{
				return false;
			}
			app.Dispatcher.BeginInvoke(a.File!, path);
			return true;
		}
		catch (Exception ex)
		{
			Logger.Log("Apps: " + ex.Message);
			return false;
		}
	}

	// The program Windows opens a kind of file with, by every name it has: package, file, command. Empty: none was ever chosen.
	internal static string Handler(string kind)
	{
		StringBuilder all = new StringBuilder();
		foreach (int what in new[] { 21, 2, 1 })   // ASSOCSTR_APPID, _EXECUTABLE, _COMMAND
		{
			uint size = 1024;
			StringBuilder one = new StringBuilder((int)size);
			if (AssocQueryString(0x400, what, kind, null, one, ref size) == 0 && one.Length > 0)   // ASSOCF_INIT_IGNOREUNKNOWN
			{
				all.Append(one).Append('\n');
			}
		}
		string found = all.ToString();
		return found.Contains("OpenWith.exe", StringComparison.OrdinalIgnoreCase) ? "" : found;
	}

	[DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
	private static extern int AssocQueryString(uint flags, int what, string kind, string? extra, StringBuilder? answer, ref uint size);

	// ----- made ready beforehand, only those that are used (a program nobody opens takes no memory)

	internal static void Used(string id) => AppsKept.Set(id + ".used", DateTime.UtcNow.ToString("yyyy-MM-dd"));

	internal static bool UsedLately(string id) => DateTime.TryParse(AppsKept.Get(id + ".used"), System.Globalization.CultureInfo.InvariantCulture, out DateTime t) && (DateTime.UtcNow - t).TotalDays <= 14.0;
}
