#nullable enable

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Win81Layer;

// What a user finds who never had the launcher: the Windows 11 style, started with Windows, and the places of their own
// region. The defaults written in AppSettings are what older setups were made with, and stay as they are for them.
internal static class FirstUse
{
	internal static AppSettings Settings()
	{
		AppSettings s = new AppSettings
		{
			// nothing of an older setup is left to repair
			BootToStartMigratedV2 = true,
			ProcessSoftwareRenderDefaultV1 = true,
			LeanDefaultsV1 = true,
			WallpaperStaysV1 = true,
			FreeGridDefaultV1 = true,
			ProcessSoftwareRender = true,
			RunFirstTask = true,
			FullShutDown = false,   // Windows' own way of shutting down is the user's to choose
			MotionMode = "Fast"
		};
		s = ShellProfileManager.Definition(ShellProfileIds.Windows11, s).ApplyTo(s);
		try
		{
			RegionInfo here = Country();
			s.WeatherUnits = here.IsMetric ? "C" : "F";
			s.WeatherCity = CityOf(TimeZoneInfo.Local.Id, here.TwoLetterISORegionName) ?? s.WeatherCity;
			s.NewsFeedUrl = here.TwoLetterISORegionName is "GR" or "CY" ? NewsFeedService.GreekUrl : NewsFeedService.WorldUrl;
		}
		catch (Exception ex)
		{
			Logger.Log("First use: the region could not be read: " + ex.Message);
		}
		return s;
	}

	// Nothing of a user's own there: only then may settings be written that nobody asked for. A settings file that cannot be
	// seen for a moment (Windows is busy at sign-in) must never be taken for a new user, and the others beside it tell.
	internal static bool NothingKept(string folder)
	{
		try
		{
			return !Directory.Exists(folder) ? Directory.Exists(Path.GetDirectoryName(folder)) : !Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any(f => Path.GetFileName(f) is string n && Kept.Any(k => n.StartsWith(k, StringComparison.OrdinalIgnoreCase)));
		}
		catch
		{
			return false;
		}
	}

	// (with their copies: "settings.json.bak", "settings.lastgood.json")
	private static readonly string[] Kept = { "settings.", "profile.", "taskbar-pins.", "widgets.", "shell-profile-state.", "usage.", "habits.", "seasonal-state." };

	// The country set in Windows; the language of the dates may be another country's.
	private static RegionInfo Country()
	{
		using RegistryKey? geo = Registry.CurrentUser.OpenSubKey(@"Control Panel\International\Geo");
		return geo?.GetValue("Name") is string { Length: 2 } name ? new RegionInfo(name) : RegionInfo.CurrentRegion;
	}

	private static string? _home;

	// Where no city was ever chosen.
	internal static string HomeCity
	{
		get
		{
			if (_home == null)
			{
				try { _home = CityOf(TimeZoneInfo.Local.Id, Country().TwoLetterISORegionName) ?? "London"; }
				catch (Exception ex) { Logger.Log("First use: the region could not be read: " + ex.Message); _home = "London"; }
			}
			return _home;
		}
	}

	// The city a time zone is named after, in the user's own country where the zone has one there.
	internal static string? CityOf(string zone, string region)
	{
		if (!zone.Contains('/') && !(TimeZoneInfo.TryConvertWindowsIdToIanaId(zone, region, out string? iana) && (zone = iana!).Length > 0))
		{
			return null;
		}
		int at = zone.LastIndexOf('/');
		return at < 0 || zone.StartsWith("Etc/", StringComparison.Ordinal) ? null : zone[(at + 1)..].Replace('_', ' ');
	}
}
