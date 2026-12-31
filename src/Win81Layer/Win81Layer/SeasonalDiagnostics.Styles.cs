#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Win81Layer;

// Part of --mactest: the sounds, the icons of programs and drives, and the change from one style to another. Everything
// happens in the test's own folder and in keys of its own, which are deleted again.
internal static partial class SeasonalDiagnostics
{
	private static void SoundChecks(string outDir, Action<string, bool, string> check)
	{
		string mods = Path.Combine(outDir, "soundmods"), set = Path.Combine(mods, "sounds", "Apple test"), old81 = Path.Combine(mods, "sounds81"), key = "Software\\Win81Layer-soundtest-" + Guid.NewGuid().ToString("N");
		string media = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");
		string? before = Mods.TestFolder;
		foreach (string f in new[] { Path.Combine(set, "tink.wav"), Path.Combine(set, "basso.wav"), Path.Combine(set, "empty_trash.wav"), Path.Combine(mods, "sounds", "Empty", "note.txt"),
			Path.Combine(old81, "Windows Background.wav"), Path.Combine(old81, "Windows Foreground.wav"), Path.Combine(old81, "Windows Unlock.wav") })
		{
			Directory.CreateDirectory(Path.GetDirectoryName(f)!);
			File.WriteAllText(f, "x");
		}
		void Set(string path, string value)
		{
			using RegistryKey k = Registry.CurrentUser.CreateSubKey(key + "\\Schemes" + path);
			k.SetValue("", value, value.Contains('%') ? RegistryValueKind.ExpandString : RegistryValueKind.String);
		}
		string Get(string path)
		{
			using RegistryKey? k = Registry.CurrentUser.OpenSubKey(key + "\\Schemes" + path);
			return k?.GetValue("", "", RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "";
		}
		string Dump(string? path = null)
		{
			using RegistryKey? k = Registry.CurrentUser.OpenSubKey(path ?? key);
			return k == null ? "" : string.Join("\n", k.GetValueNames().Select(n => path + "|" + n + "=" + k.GetValue(n, "", RegistryValueOptions.DoNotExpandEnvironmentNames) + "/" + k.GetValueKind(n)).Concat(k.GetSubKeyNames().Select(n => Dump((path ?? key) + "\\" + n))));
		}
		try
		{
			Mods.TestFolder = mods;
			SoundScheme.TestKey = key;
			const string beep = "\\Apps\\.Default\\.Default\\", hand = "\\Apps\\.Default\\SystemHand\\", quiet = "\\Apps\\.Default\\SystemAsterisk\\", mine = "\\Apps\\.Default\\SystemQuestion\\", bin = "\\Apps\\Explorer\\EmptyRecycleBin\\";
			Set("", ".Default");
			Set("\\Names\\.Default", "Windows Default");
			Set("\\Names\\.None", "No Sounds");
			// as an earlier version left it: the 8.1 files in Windows' own scheme, and no note of what was there
			foreach (string s in new[] { ".Current", ".Default" })
			{
				Set(beep + s, Path.Combine(old81, "Windows Background.wav"));
				Set(hand + s, Path.Combine(old81, "Windows Foreground.wav"));
				Set(bin + s, "");
			}
			Set(quiet + ".Current", "");
			Set(quiet + ".Default", "%SystemRoot%\\media\\Windows Background.wav");
			Set(mine + ".Current", "D:\\mine.wav");
			AppSettings none = new AppSettings { UseWin81Sounds = false, SoundSet = "" }, own = new AppSettings { UseWin81Sounds = false, SoundSet = "Apple test" }, win81 = new AppSettings { UseWin81Sounds = true, SoundSet = "" };
			check("sounds-choices", string.Join("|", SoundSets.Choices().Select(c => c.Id)) == "|81|set-Apple test" && SoundSets.ForMac() == "Apple test" && SoundSets.Choice(new AppSettings { SoundSet = "..", UseWin81Sounds = false }) == ""
				&& SoundSets.Choice(own) == "set-Apple test" && SoundSets.IdOf("APPLE test") == "set-Apple test" && SoundSets.IdOf("Empty") == null, string.Join("|", SoundSets.Choices().Select(c => c.Id)));
			SoundScheme.Sync(none);
			string first = Dump();
			check("sounds-mended", Get(beep + ".Default") == "%SystemRoot%\\media\\Windows Background.wav" && Get(beep + ".Current") == Path.Combine(media, "Windows Background.wav") && Get(hand + ".Current") == Path.Combine(media, "Windows Foreground.wav")
				&& Get(quiet + ".Current") == "" && Get(mine + ".Current") == "D:\\mine.wav" && SoundScheme.Matches(none) && !SoundScheme.Matches(own), Get(beep + ".Current"));
			SoundScheme.Sync(own);
			check("sounds-set", Get("") == "Win81Layer.Set" && Get("\\Names\\Win81Layer.Set") == "Apple test" && Get(beep + ".Current") == Path.Combine(set, "tink.wav") && Get(hand + ".Current") == Path.Combine(set, "basso.wav")
				&& Get(bin + ".Current") == Path.Combine(set, "empty_trash.wav") && Get(beep + ".Default") == "%SystemRoot%\\media\\Windows Background.wav" && SoundScheme.Matches(own), Get("") + " " + Get(beep + ".Current"));
			int writes = SoundScheme.Writes;
			SoundScheme.Sync(own);
			check("sounds-quiet", SoundScheme.Writes == writes, $"{SoundScheme.Writes - writes} written again");
			SoundScheme.Sync(win81);
			check("sounds-81", Get("") == "Win81Layer.81" && Get(beep + ".Current") == Path.Combine(old81, "Windows Background.wav") && Get(bin + ".Current") == "" && !Dump().Contains("Win81Layer.Set", StringComparison.Ordinal), Get("") + " " + Get(beep + ".Current"));
			SoundScheme.Sync(none);
			check("sounds-original", Dump() == first && !File.Exists(Path.Combine(mods, "sound-before.json")), "");
			// a scheme of the user's own, here the silent one, comes back as it was, also when the set's folder is gone
			foreach (string e in new[] { beep, hand, quiet, mine, bin })
			{
				Set(e + ".Current", "");
			}
			Set("", ".None");
			string silent = Dump();
			SoundScheme.Sync(own);
			bool heard = Get(beep + ".Current").EndsWith("tink.wav", StringComparison.Ordinal);
			Directory.Delete(set, true);
			SoundScheme.Sync(own);
			check("sounds-user-scheme", heard && Dump() == silent && SoundSets.ForMac() == "", Get(""));
		}
		finally
		{
			SoundScheme.TestKey = null;
			Mods.TestFolder = before;
			Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
		}
	}

	private static byte[] PngOf(int px, Action<DrawingContext> draw)
	{
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			draw(dc);
		}
		RenderTargetBitmap r = new RenderTargetBitmap(px, px, 96.0, 96.0, PixelFormats.Pbgra32);
		r.Render(v);
		PngBitmapEncoder e = new PngBitmapEncoder();
		e.Frames.Add(BitmapFrame.Create(r));
		using MemoryStream o = new MemoryStream();
		e.Save(o);
		return o.ToArray();
	}

	private static BitmapSource Read(byte[] png) => BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

	private static Color At(ImageSource? of, double x, double y)
	{
		if (of is not BitmapSource b)
		{
			return default;
		}
		byte[] p = new byte[4];
		new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0.0).CopyPixels(new Int32Rect((int)(x * b.PixelWidth), (int)(y * b.PixelHeight), 1, 1), p, 4, 0);
		return Color.FromArgb(p[3], p[2], p[1], p[0]);
	}

	private static bool Like(Color a, Color b, int off = 12) => Math.Abs(a.A - b.A) <= off && Math.Abs(a.R - b.R) <= off && Math.Abs(a.G - b.G) <= off && Math.Abs(a.B - b.B) <= off;

	private static void ProgramIconChecks(string outDir, AppSettings real, Action<string, bool, string> check)
	{
		string mods = Path.Combine(outDir, "progmods"), folder = Path.Combine(mods, "icons", "Mac sample"), key = "Software\\Win81Layer-drivetest-" + Guid.NewGuid().ToString("N");
		string? before = Mods.TestFolder;
		AppSettings? kept = SettingsStore.DiagnosticsOverride;
		Color blue = Color.FromRgb(0x30, 0x60, 0xE0), red = Color.FromRgb(0xE0, 0x30, 0x30);
		byte[] Full(Color c) => PngOf(256, dc => dc.DrawRoundedRectangle(new SolidColorBrush(c), null, new Rect(8.0, 8.0, 240.0, 240.0), 50.0, 50.0));
		Directory.CreateDirectory(folder);
		File.WriteAllBytes(Path.Combine(folder, "discord.png"), Full(blue));
		File.WriteAllBytes(Path.Combine(folder, "google-chrome.png"), Full(red));
		File.WriteAllBytes(Path.Combine(folder, "mail.png"), Full(red));
		File.WriteAllBytes(Path.Combine(folder, "drive.png"), Full(blue));
		try
		{
			Mods.TestFolder = mods;
			DriveIcons.TestRoot = key;
			AppSettings on = new AppSettings { IconSet = "Mac sample", ReplaceSystemIcons = false, Replace81AppIcons = false }, off = new AppSettings { ReplaceSystemIcons = false, Replace81AppIcons = false };
			SettingsStore.DiagnosticsOverride = on;
			PinnedApp Pin(string name, string exe, string? aumid = null) => new PinnedApp { Name = name, ExePath = exe, LaunchPath = exe, Aumid = aumid };
			ImageSource? discord = AppIconOverrides.Resolve(Pin("Discord", @"C:\x\Update.exe", "com.squirrel.Discord.Discord")), chrome = AppIconOverrides.Resolve(Pin("Google Chrome", @"C:\x\chrome.exe", "Chrome"));
			check("programs-pins", Like(At(discord, 0.5, 0.5), blue) && Like(At(chrome, 0.5, 0.5), red) && AppIconOverrides.Resolve(Pin("A web app", @"C:\x\chrome_proxy.exe", "Chrome._crx_abcdefgh")) == null
				&& AppIconOverrides.Resolve(Pin("Mail", @"C:\other\mail.exe")) == null && AppIconOverrides.Resolve(Pin("a:b", @"C:\x\..exe")) == null, "");
			bool window = AppIconOverrides.ResolveWindow("Chrome", @"C:\x\chrome.exe", out bool ofSet) != null && ofSet && AppIconOverrides.ResolveWindow("Chrome._crx_abcdefgh", @"C:\x\chrome.exe", out bool web) == null && !web && AppIconOverrides.ResolveWindow(null, @"C:\y\Discord.exe", out _) != null;
			AppEntry entry = new AppEntry { Name = "Discord", LaunchPath = "shell:AppsFolder\\com.squirrel.Discord.Discord", TileBrush = Brushes.Transparent };
			ImageSource? row = AppIconOverrides.ForRow(entry.LaunchPath, entry.Name, 32), tool = AppIconOverrides.ForRow(@"C:\Windows\System32\imageres.dll,-5", "x", 32) ?? AppIconOverrides.ForRow("shell:AppsFolder\\{A}\\x\\NEWS.txt", "Release Notes", 32);
			check("programs-lists", window && AppIconOverrides.Has(entry) && Like(At(AppIconOverrides.TryGet(entry), 0.5, 0.5), blue) && row is BitmapSource { PixelWidth: 32, PixelHeight: 32 } && tool == null, $"{window}");

			// lists draw an icon dot for dot: a picture made for 576 dots per inch must not come out as a speck
			byte[] red4 = Enumerable.Range(0, 96 * 96).SelectMany(_ => new byte[] { 0x20, 0x20, 0xE0, 0xFF }).ToArray();
			BitmapSource dense = BitmapSource.Create(96, 96, 576.0, 576.0, PixelFormats.Bgra32, null, red4, 96 * 4);
			BitmapSource same = IconSets.Sized(dense, 96), third = IconSets.Sized(dense, 32);
			check("programs-size", dense.Width < 20.0 && Math.Abs(same.Width - 96.0) < 0.01 && Math.Abs(third.Width - 32.0) < 0.01 && Math.Abs(third.Height - 32.0) < 0.01 && third.IsFrozen && row is BitmapSource { Width: > 31.9 and < 32.1 } && AppIconOverrides.TryGet(entry) is BitmapSource { DpiX: > 95.9 and < 96.1 }, $"{same.Width:0.#} {third.Width:0.#}");

			// the shape: a tile fills it, a logo stands on a light ground, a light logo on a dark one, a disc on a light one
			BitmapSource tile = Read(PngOf(256, dc => dc.DrawRectangle(new SolidColorBrush(red), null, new Rect(0.0, 0.0, 256.0, 256.0)))), logo = Read(PngOf(256, dc => dc.DrawGeometry(new SolidColorBrush(blue), null, Geometry.Parse("M128,20 L236,230 L20,230 Z")))),
				lightLogo = Read(PngOf(256, dc => dc.DrawGeometry(Brushes.White, null, Geometry.Parse("M128,20 L236,230 L20,230 Z")))), disc = Read(PngOf(48, dc => dc.DrawEllipse(new SolidColorBrush(blue), null, new Point(24.0, 24.0), 22.0, 22.0)));
			ImageSource? t = IconShape.Of(tile, 96), l = IconShape.Of(logo, 96), w = IconShape.Of(lightLogo, 96), d = IconShape.Of(disc, 96), tiny = IconShape.Of(disc, 16);
			bool cut = new[] { t, l, w, d }.All(i => i is BitmapSource { PixelWidth: 96, PixelHeight: 96, IsFrozen: true } && At(i, 0.02, 0.02).A == 0 && At(i, 0.09, 0.09).A < 100 && At(i, 0.5, 0.09).A == 255);
			check("shape", cut && Like(At(t, 0.5, 0.09), red) && Like(At(t, 0.5, 0.5), red) && At(l, 0.5, 0.09).R > 230 && Like(At(l, 0.5, 0.6), blue) && At(w, 0.5, 0.09).R < 90 && At(w, 0.5, 0.6).R > 250 && At(d, 0.5, 0.09).R > 230 && Like(At(d, 0.5, 0.5), blue) && tiny is BitmapSource { PixelWidth: 16 },
				$"{At(t, 0.5, 0.5)} {At(l, 0.5, 0.09)} {At(w, 0.5, 0.09)} {At(d, 0.5, 0.5)} {At(l, 0.09, 0.09)}");
			// a small icon that Windows hands out in the middle of a large empty square with a faint frame
			ImageSource? small = IconShape.Of(Read(PngOf(192, dc =>
			{
				dc.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(0x50, 0x80, 0x80, 0x80)), 2.0), new Rect(2.0, 2.0, 188.0, 188.0));
				dc.DrawRectangle(new SolidColorBrush(red), null, new Rect(76.0, 80.0, 40.0, 32.0));
			})), 96);
			check("shape-small", Like(At(small, 0.24, 0.5), red) && At(small, 0.15, 0.5).G > 200, $"{At(small, 0.24, 0.5)}");
			ImageSource empty = Read(PngOf(64, _ => { }));
			bool plain = ReferenceEquals(IconShape.Of(empty, 96), empty) && IconShape.Of(null, 96) == null;
			AppSettings flat = on.Clone();
			flat.IconSetShape = false;
			SettingsStore.DiagnosticsOverride = flat;
			bool own = ReferenceEquals(AppIconOverrides.Own(tile), tile) && AppIconOverrides.SourcePx(48) == 48;
			SettingsStore.DiagnosticsOverride = off;
			own &= ReferenceEquals(AppIconOverrides.Own(tile), tile) && AppIconOverrides.Resolve(Pin("Discord", @"C:\x\Discord.exe")) == null && AppIconOverrides.ForRow(entry.LaunchPath, entry.Name, 32) == null && !AppIconOverrides.Has(entry);
			SettingsStore.DiagnosticsOverride = on;
			check("shape-choice", plain && own && IconSets.Shapes(on) && !IconSets.Shapes(flat) && !IconSets.Shapes(off) && AppIconOverrides.SourcePx(48) == 192 && IconSets.Stamp(on) != IconSets.Stamp(flat), $"{plain} {own}");

			// drives: ours come and go, one that has an icon from someone else keeps it
			string letter = Path.GetPathRoot(Environment.SystemDirectory)!.Substring(0, 1);
			string? Drive(string of)
			{
				using RegistryKey? k = Registry.CurrentUser.OpenSubKey(key + "\\" + of + "\\DefaultIcon");
				return k?.GetValue("") as string;
			}
			bool put = DriveIcons.Show("Mac sample"), again = DriveIcons.Show("Mac sample");
			string? given = Drive(letter);
			using (RegistryKey k = Registry.CurrentUser.CreateSubKey(key + "\\" + letter + "\\DefaultIcon"))
			{
				k.SetValue("", "C:\\someone\\else.ico");
			}
			using (RegistryKey k = Registry.CurrentUser.CreateSubKey(key + "\\Q\\DefaultIcon"))
			{
				k.SetValue("", given ?? "");
			}
			DriveIcons.Show("Mac sample");
			bool theirs = Drive(letter) == "C:\\someone\\else.ico" && Drive("Q") == null;
			using (RegistryKey k = Registry.CurrentUser.CreateSubKey(key + "\\" + letter + "\\DefaultIcon"))
			{
				k.SetValue("", given ?? "");
			}
			bool gone = DriveIcons.Show(null) && Drive(letter) == null;
			using (RegistryKey? k = Registry.CurrentUser.OpenSubKey(key))
			{
				gone &= k == null || k.SubKeyCount == 0;
			}
			check("drives", put && !again && given != null && Path.GetFileName(given).StartsWith("drive-system-", StringComparison.Ordinal) && theirs && gone && !Directory.Exists(Path.Combine(mods, "Win81Layer")), $"{put} {again} {given} {theirs} {gone}");
		}
		finally
		{
			Mods.TestFolder = null;
			DriveIcons.TestRoot = null;
			Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
		}
		try
		{
			// how the programs of this PC look with the Mac icons there are here: the bar's size, then Start's
			AppSettings here = real.Clone();
			here.IconSet = IconSets.ForMac();
			SettingsStore.DiagnosticsOverride = here;
			if (here.IconSet.Length > 0)
			{
				SavePng(ProgramSheet(), Path.Combine(outDir, "programs.png"));
			}
		}
		finally
		{
			Mods.TestFolder = before;
			SettingsStore.DiagnosticsOverride = kept;
		}
	}

	private static BitmapSource ProgramSheet()
	{
		List<(string Name, string Path)> apps = AppInventory.EnumerateAppsFolderStable().Where(a => a.Item1 != null && !a.Item1.LaunchPath.Contains("http", StringComparison.OrdinalIgnoreCase)).Select(a => (a.Item1.Name, a.Item1.LaunchPath)).OrderBy(a => a.Name).Take(140).ToList();
		const int Cols = 10, W = 176, H = 92;
		int rows = (apps.Count + Cols - 1) / Cols;
		DrawingVisual v = new DrawingVisual();
		RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
		using (DrawingContext dc = v.RenderOpen())
		{
			dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x1C, 0x1A)), null, new Rect(0.0, 0.0, Cols * W, rows * H));
			for (int i = 0; i < apps.Count; i++)
			{
				double x = i % Cols * W + 6.0, y = i / Cols * H + 6.0;
				foreach ((int px, double at) in new[] { (96, 0.0), (32, 66.0), (16, 106.0) })
				{
					if (AppIconOverrides.ForRow(apps[i].Path, apps[i].Name, px) is BitmapSource icon)
					{
						double side = px == 96 ? 56.0 : px;
						dc.DrawImage(icon, new Rect(x + at, y + (px == 96 ? 0.0 : 12.0), side, side));
					}
				}
				FormattedText t = new FormattedText(apps[i].Name, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11.0, Brushes.White, 1.0) { MaxTextWidth = W - 10.0, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
				dc.DrawText(t, new Point(x, y + 62.0));
			}
		}
		RenderTargetBitmap r = new RenderTargetBitmap(Cols * W, rows * H, 96.0, 96.0, PixelFormats.Pbgra32);
		r.Render(v);
		return r;
	}

	private static void StyleChecks(string outDir, AppSettings real, Action<string, bool, string> check)
	{
		string mods = Path.Combine(outDir, "stylemods");
		string? before = Mods.TestFolder;
		foreach (string f in new[] { "icons\\Mac\\folder.png", "sounds\\Apple\\tink.wav", "logos\\Apple.svg" })
		{
			string path = Path.Combine(mods, f);
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			File.WriteAllBytes(path, f.EndsWith("svg", StringComparison.Ordinal) ? System.Text.Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 10 10\"><path d=\"M0 0H10V10H0z\"/></svg>") : PngOf(64, dc => dc.DrawRectangle(Brushes.Blue, null, new Rect(0.0, 0.0, 64.0, 64.0))));
		}
		try
		{
			Mods.TestFolder = mods;
			ShellProfileOwnedSettings Of(string id, AppSettings now) => ShellProfileManager.BuildDefaultsForTest(id, now);
			ShellProfileOwnedSettings mac = Of(ShellProfileIds.MacOS, real);
			AppSettings onMac = mac.ApplyTo(real);
			ShellProfileOwnedSettings native = Of(ShellProfileIds.Native, onMac), w81 = Of(ShellProfileIds.Windows81, onMac), w7 = Of(ShellProfileIds.Windows7, onMac);
			check("style-mac", mac.SoundSet == "Apple" && mac.IconSet == "Mac" && mac.StartLogo == "Apple.svg" && mac.MenuBar && mac.ShellLook == "Premium" && !ShellProfileManager.StandsBack(onMac), $"{mac.SoundSet} {mac.IconSet} {mac.StartLogo} {mac.ShellLook}");
			check("style-native", native.SoundSet == "" && native.IconSet == "" && native.StartLogo == "" && !native.MenuBar && !native.TaskbarEnabled && !native.UseWin81Sounds && !native.UseWin81Cursors && native.AlchemyCursors == "" && !native.ReplaceSystemIcons
				&& ShellProfileManager.StandsBack(native.ApplyTo(onMac)) && ShellProfileManager.OwnedEqualForTest(ShellProfileManager.AsThatStyle(ShellProfileIds.Native, mac, native), native), "");
			// what was left under another style's name is brought back without the pieces of the Mac
			ShellProfileOwnedSettings as81 = ShellProfileManager.AsThatStyle(ShellProfileIds.Windows81, mac, w81), as7 = ShellProfileManager.AsThatStyle(ShellProfileIds.Windows7, mac, w7), asMac = ShellProfileManager.AsThatStyle(ShellProfileIds.MacOS, w81, mac);
			check("style-81", !as81.MenuBar && as81.SoundSet == "" && as81.UseWin81Sounds && as81.IconSet == "" && as81.ReplaceSystemIcons && as81.StartLogo == "" && as81.UseWin81Cursors && !as81.Win7StartMenuEnabled && as81.TaskbarEnabled && w81.ShellLook == "Classic",
				$"menu={as81.MenuBar} sounds={as81.SoundSet}/{as81.UseWin81Sounds} icons={as81.IconSet}/{as81.ReplaceSystemIcons} logo={as81.StartLogo} cursors={as81.UseWin81Cursors} look={w81.ShellLook}");
			check("style-7", !as7.MenuBar && as7.SoundSet == "" && as7.IconSet == "" && as7.StartLogo == "" && as7.Win7StartMenuEnabled && as7.TaskbarEnabled, "");
			check("style-back", asMac.SoundSet == "Apple" && !asMac.UseWin81Sounds && asMac.IconSet == "Mac" && !asMac.ReplaceSystemIcons && !asMac.UseWin81Cursors && asMac.TaskbarEnabled, "");
			// the Windows 11 style, and the user who never had the launcher
			ShellProfileOwnedSettings w11 = Of(ShellProfileIds.Windows11, onMac), as11 = ShellProfileManager.AsThatStyle(ShellProfileIds.Windows11, mac, w11);
			check("style-11", !as11.MenuBar && as11.SoundSet == "" && as11.IconSet == "" && as11.StartLogo == "" && as11.AlchemyCursors == "" && as11.Win7StartMenuEnabled && as11.TaskbarEnabled && as11.ShellLook == "Premium" && !as11.TaskbarMagnify && w11.TaskbarAlignment == "Center" && w11.ShowSearch, "");
			AppSettings first = FirstUse.Settings();
			check("style-first-use", ShellProfileManager.NameOf(first) == ShellProfileIds.Windows11 && first.TaskbarEnabled && first.RunFirstTask && !first.FullShutDown && new AppSettings().FullShutDown && !first.ReplaceSystemIcons && !first.UseWin81Cursors && !first.OwnFiles
				&& ShellStyle.Of(first) == StyleKind.Windows11 && ShellProfileManager.NameOf(new AppSettings()) == ShellProfileIds.Custom && ShellProfileManager.NameOf(onMac) == ShellProfileIds.MacOS,
				$"{ShellProfileManager.NameOf(first)} {ShellStyle.Of(first)} {first.WeatherCity} {first.WeatherUnits} {first.NewsFeedUrl}");
			string kept = Path.Combine(mods, "kept");
			bool none = FirstUse.NothingKept(kept);
			Directory.CreateDirectory(kept);
			File.WriteAllText(Path.Combine(kept, "log.txt"), "a");
			bool onlyLog = FirstUse.NothingKept(kept);
			File.WriteAllText(Path.Combine(kept, "taskbar-pins.json"), "[]");
			check("style-first-only-when-nothing-kept", none && onlyLog && !FirstUse.NothingKept(kept) && !FirstUse.NothingKept(Path.Combine(kept, "no", "such")), "");
			check("style-first-city", FirstUse.CityOf("GTB Standard Time", "GR") == "Athens" && FirstUse.CityOf("Eastern Standard Time", "US") == "New York" && FirstUse.CityOf("America/Los_Angeles", "US") == "Los Angeles" && FirstUse.CityOf("UTC", "US") == null && FirstUse.CityOf("no such zone", "US") == null,
				$"{FirstUse.CityOf("GTB Standard Time", "GR")}, {FirstUse.CityOf("Eastern Standard Time", "US")}, {FirstUse.CityOf("UTC", "US")}");
			ShellProfileOwnedSettings choice = ShellProfileOwnedSettings.Capture(onMac);
			(choice.AlchemyCursors, choice.TaskbarSize, choice.SoundSet) = (AlchemyPalettes.Mac, "Large", "");
			check("style-own-choices", ShellProfileManager.OwnedEqualForTest(ShellProfileManager.AsThatStyle(ShellProfileIds.MacOS, choice, mac), choice), "");
			// a slot that holds something else than its name says
			DateTime day = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
			ShellProfileOwnedSettings mixed = ShellProfileOwnedSettings.Capture(onMac);
			(mixed.MenuBar, mixed.Win7StartMenuEnabled, mixed.StartLogo) = (false, true, "");
			ShellProfileState state = new ShellProfileState { ActiveProfileId = ShellProfileIds.MacOS };
			state.Slots[ShellProfileIds.MacOS] = new ShellProfileSlot { ProfileId = ShellProfileIds.MacOS, Settings = mac, CapturedUtc = day };
			state.Slots[ShellProfileIds.Windows81] = new ShellProfileSlot { ProfileId = ShellProfileIds.Windows81, Settings = mixed, CapturedUtc = day.AddDays(2) };
			state.Slots[ShellProfileIds.Windows7] = new ShellProfileSlot { ProfileId = ShellProfileIds.Windows7, Settings = w7, CapturedUtc = day.AddDays(3) };
			state.Slots[ShellProfileIds.Custom] = new ShellProfileSlot { ProfileId = ShellProfileIds.Custom, Settings = w81, CapturedUtc = day.AddDays(1) };
			ShellProfileManager.SortOut(state, onMac);
			string sorted = string.Join(",", state.Slots.Keys.OrderBy(k => k, StringComparer.Ordinal));
			check("style-slots", sorted == "custom,custom-before,macos,windows7" && ReferenceEquals(state.Slots[ShellProfileIds.Custom].Settings, mixed) && ReferenceEquals(state.Slots["custom-before"].Settings, w81) && state.SlotsSorted, sorted);
		}
		finally
		{
			Mods.TestFolder = before;
		}
	}
}
