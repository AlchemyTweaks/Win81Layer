#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Win81Layer;

internal sealed class MonitorWallpaper
{
	public string MonitorId { get; set; } = "";

	public string Path { get; set; } = "";

	// A copy to fall back on, should that file be gone by then.
	public string? Spare { get; set; }

	// The name Windows gave for it then (the file above may be a copy of that one).
	public string? From { get; set; }

	// The screen was away when another picture of the user's own was chosen: this one may be out of date, so it is only used when the
	// screen is here and shows ours.
	public bool Older { get; set; }

	internal string Usable => Spare != null && !File.Exists(Path) && File.Exists(Spare) ? Spare : Path;

	internal MonitorWallpaper Copy() => (MonitorWallpaper)MemberwiseClone();
}

// The user's desktop wallpaper exactly as it was, per monitor, so it can be put back later.
internal sealed class DesktopWallpaperSnapshot
{
	public string Api { get; set; } = "com";

	public List<MonitorWallpaper> Monitors { get; set; } = new List<MonitorWallpaper>();

	public int Position { get; set; }

	public uint BackgroundColor { get; set; }

	public string? RegWallPaper { get; set; }

	public string? RegWallpaperStyle { get; set; }

	public string? RegTileWallpaper { get; set; }

	public List<string?> History { get; set; } = new List<string?>();

	public string AppliedPath { get; set; } = "";

	public DesktopWallpaperSnapshot Clone()
	{
		DesktopWallpaperSnapshot c = (DesktopWallpaperSnapshot)MemberwiseClone();
		c.Monitors = Monitors.Select(m => m.Copy()).ToList();
		c.History = new List<string?>(History);
		return c;
	}
}

// Desktop wallpaper through the documented IDesktopWallpaper COM interface (per-monitor), with a
// SystemParametersInfo fallback. Reads are always safe. Every setter refuses to run in read-only diagnostics.
internal static partial class DesktopWallpaperApi
{
	public const int PositionFill = 4;

	private const int DssSlideshow = 0x2;

	private const uint SPI_GETDESKWALLPAPER = 0x0073;

	private const uint SPI_SETDESKWALLPAPER = 0x0014;

	private const uint SPIF_UPDATEINIFILE = 0x01;

	private const uint SPIF_SENDCHANGE = 0x02;

	private const string DesktopKey = "Control Panel\\Desktop";

	private const string HistoryKey = "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Wallpapers";

	[StructLayout(LayoutKind.Sequential)]
	private struct RECT
	{
		public int Left;

		public int Top;

		public int Right;

		public int Bottom;
	}

	// Vtable order matters: it must match shobjidl_core.h exactly.
	[ComImport]
	[Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IDesktopWallpaper
	{
		void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorId, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);

		[return: MarshalAs(UnmanagedType.LPWStr)]
		string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorId);

		[return: MarshalAs(UnmanagedType.LPWStr)]
		string GetMonitorDevicePathAt(uint monitorIndex);

		uint GetMonitorDevicePathCount();

		RECT GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorId);

		void SetBackgroundColor(uint color);

		uint GetBackgroundColor();

		void SetPosition(int position);

		int GetPosition();

		void SetSlideshow(IntPtr items);

		IntPtr GetSlideshow();

		void SetSlideshowOptions(int options, uint slideshowTick);

		void GetSlideshowOptions(out int options, out uint slideshowTick);

		void AdvanceSlideshow([MarshalAs(UnmanagedType.LPWStr)] string? monitorId, int direction);

		int GetStatus();

		void Enable([MarshalAs(UnmanagedType.Bool)] bool enable);
	}

	private static readonly Guid DesktopWallpaperClsid = new Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD");

	[DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SystemParametersInfoW")]
	private static extern bool SystemParametersInfoGet(uint action, uint uParam, StringBuilder pvParam, uint fWinIni);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SystemParametersInfoW")]
	private static extern bool SystemParametersInfoSet(uint action, uint uParam, string pvParam, uint fWinIni);

	private static bool Everywhere(string path) => s_pretend != null ? s_pretend.All(path) : SystemParametersInfoSet(SPI_SETDESKWALLPAPER, 0u, path, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);

	// "Set as wallpaper": the picture on every monitor, as Windows does.
	internal static void SetPicture(string path)
	{
		IDesktopWallpaper dw = Create();
		try
		{
			dw.SetWallpaper(null, path);
		}
		finally
		{
			Marshal.FinalReleaseComObject(dw);
		}
	}

	// How the picture sits on the screen (DESKTOP_WALLPAPER_POSITION: 0 centre, 1 tile, 2 stretch, 3 fit, 4 fill, 5 span);
	// -1 when Windows does not say.
	internal static int Position()
	{
		IDesktopWallpaper? dw = null;
		try
		{
			dw = Create();
			return dw.GetPosition();
		}
		catch
		{
			return -1;
		}
		finally
		{
			Release(dw);
		}
	}

	// The picture on the monitor with these bounds; null when Windows does not say.
	// "there": only a file that can be reached (the question waits long for a network drive that does not answer).
	internal static string? PathAt(System.Drawing.Rectangle monitor, bool there = true)
	{
		IDesktopWallpaper? dw = null;
		try
		{
			dw = Create();
			foreach (string id in AttachedMonitors(dw))
			{
				RECT r = dw.GetMonitorRECT(id);
				if (r.Right > r.Left && r.Left == monitor.Left && r.Top == monitor.Top)   // (one that is not connected has no place at all)
				{
					string? path = dw.GetWallpaper(id);
					return !there || System.IO.File.Exists(path) ? path : null;
				}
			}
		}
		catch
		{
		}
		finally
		{
			Release(dw);
		}
		return null;
	}

	// Windows' own name of the monitor with these bounds.
	internal static string? IdAt(System.Drawing.Rectangle monitor)
	{
		IDesktopWallpaper? dw = null;
		try
		{
			dw = Create();
			foreach (string id in AttachedMonitors(dw))
			{
				RECT r = dw.GetMonitorRECT(id);
				if (r.Right > r.Left && r.Left == monitor.Left && r.Top == monitor.Top)   // (one that is not connected has no place at all)
				{
					return id;
				}
			}
		}
		catch
		{
		}
		finally
		{
			Release(dw);
		}
		return null;
	}

	internal static bool SetPosition(int position)
	{
		GuardWrites();
		IDesktopWallpaper? dw = null;
		try
		{
			dw = Create();
			dw.SetPosition(position);
			return dw.GetPosition() == position;
		}
		catch (Exception ex)
		{
			Logger.Log("Wallpaper position: " + ex.Message);
			return false;
		}
		finally
		{
			Release(dw);
		}
	}

	private static IDesktopWallpaper Create()
	{
		if (s_pretend != null)
		{
			return s_pretend;
		}
		Type type = Type.GetTypeFromCLSID(DesktopWallpaperClsid, throwOnError: true)!;
		return (IDesktopWallpaper)Activator.CreateInstance(type)!;
	}

	private static void Release(object? com)
	{
		try
		{
			if (com != null && Marshal.IsComObject(com))
			{
				Marshal.ReleaseComObject(com);
			}
		}
		catch
		{
		}
	}

	// The screens Windows lists: those connected, and one that is not but has a picture of its own assigned (its place is empty then).
	// (a screen with a picture of its own stays in Windows' list while it is not connected; then it has no place)
	private static bool Connected(IDesktopWallpaper dw, string id)
	{
		try
		{
			RECT r = dw.GetMonitorRECT(id);
			return r.Right > r.Left;
		}
		catch
		{
			return false;
		}
	}

	private static List<string> AttachedMonitors(IDesktopWallpaper dw)
	{
		List<string> ids = new List<string>();
		uint count = dw.GetMonitorDevicePathCount();
		for (uint i = 0; i < count; i++)
		{
			try
			{
				string id = dw.GetMonitorDevicePathAt(i);
				if (string.IsNullOrEmpty(id))
				{
					continue;
				}
				dw.GetMonitorRECT(id);
				ids.Add(id);
			}
			catch
			{
			}
		}
		return ids;
	}

	// Read-only snapshot of the current desktop wallpaper. skip is set when the desktop uses something that cannot be
	// restored exactly (a slideshow or Windows Spotlight); the snapshot is still returned for logging.
	public static DesktopWallpaperSnapshot Capture(out string? skip)
	{
		skip = null;
		DesktopWallpaperSnapshot snap = new DesktopWallpaperSnapshot();
		int backgroundType = -1;
		try
		{
			using RegistryKey? desk = Registry.CurrentUser.OpenSubKey(DesktopKey);
			snap.RegWallPaper = desk?.GetValue("WallPaper") as string;
			snap.RegWallpaperStyle = desk?.GetValue("WallpaperStyle") as string;
			snap.RegTileWallpaper = desk?.GetValue("TileWallpaper") as string;
		}
		catch
		{
		}
		try
		{
			using RegistryKey? hist = s_pretend != null ? null : Registry.CurrentUser.OpenSubKey(HistoryKey);
			if (hist?.GetValue("BackgroundType") is int bt)
			{
				backgroundType = bt;
			}
			for (int i = 0; i < 5; i++)
			{
				snap.History.Add(hist?.GetValue("BackgroundHistoryPath" + i) as string);
			}
		}
		catch
		{
		}
		int status = 0;
		IDesktopWallpaper? dw = null;
		try
		{
			dw = Create();
			foreach (string id in AttachedMonitors(dw))
			{
				string path = "";
				try
				{
					path = dw.GetWallpaper(id) ?? "";
				}
				catch
				{
				}
				snap.Monitors.Add(new MonitorWallpaper { MonitorId = id, Path = path });
			}
			snap.Position = dw.GetPosition();
			snap.BackgroundColor = dw.GetBackgroundColor();
			try
			{
				status = dw.GetStatus();
			}
			catch
			{
			}
			snap.Api = "com";
		}
		catch (Exception ex)
		{
			Logger.Log("Seasonal: desktop wallpaper COM read failed, using SPI: " + ex.Message);
			snap.Api = "spi";
			snap.Monitors.Clear();
			snap.Monitors.Add(new MonitorWallpaper { MonitorId = "", Path = SpiWallpaper() });
			snap.Position = StyleToPosition(snap.RegWallpaperStyle, snap.RegTileWallpaper);
		}
		finally
		{
			Release(dw);
		}
		// Spotlight and slideshow markers are heuristics; the raw values are logged so they can be checked on a real machine.
		if ((status & DssSlideshow) != 0 || backgroundType == 2)
		{
			skip = "slideshow";
		}
		else if (backgroundType == 3 || snap.Monitors.Any(m => m.Path.IndexOf("\\IrisService\\", StringComparison.OrdinalIgnoreCase) >= 0))
		{
			skip = "Windows Spotlight";
		}
		Logger.Log($"Seasonal: wallpaper probe api={snap.Api} monitors={snap.Monitors.Count} position={snap.Position} status=0x{status:X} backgroundType={backgroundType} skip={skip ?? "none"}");
		return snap;
	}

	public static string CurrentPathOn(DesktopWallpaperSnapshot probe, string monitorId)
	{
		return probe.Monitors.FirstOrDefault(m => string.Equals(m.MonitorId, monitorId, StringComparison.OrdinalIgnoreCase))?.Path ?? "";
	}

	// Sets path on every monitor with the Fill position, then verifies every attached monitor shows it.
	public static bool SetAll(string path)
	{
		GuardWrites();
		// Read first, so a failed attempt can put back the picture position it changed on the way.
		(string? oldStyle, string? oldTile) = ReadStyleValues();
		int? oldPosition = null;
		IDesktopWallpaper? dw = null;
		try
		{
			dw = Create();
			try
			{
				oldPosition = dw.GetPosition();
			}
			catch
			{
			}
			dw.SetWallpaper(null, path);
			dw.SetPosition(PositionFill);
			List<string> ids = AttachedMonitors(dw);
			bool verified = ids.Count > 0;
			foreach (string id in ids)
			{
				string now = "";
				try
				{
					now = dw.GetWallpaper(id) ?? "";
				}
				catch
				{
				}
				if (!SamePath(now, path))
				{
					verified = false;
				}
			}
			if (verified)
			{
				return true;
			}
			Logger.Log("Seasonal: wallpaper set through COM did not verify; falling back to SPI.");
		}
		catch (Exception ex)
		{
			Logger.Log("Seasonal: wallpaper COM set failed, falling back to SPI: " + ex.Message);
		}
		finally
		{
			Release(dw);
		}
		bool ok = false;
		try
		{
			using (RegistryKey? desk = Registry.CurrentUser.OpenSubKey(DesktopKey, writable: true))
			{
				desk?.SetValue("WallpaperStyle", "10");
				desk?.SetValue("TileWallpaper", "0");
			}
			ok = Everywhere(path) && SamePath(SpiWallpaper(), path);
		}
		catch (Exception ex)
		{
			Logger.Log("Seasonal: wallpaper SPI set failed: " + ex.Message);
		}
		if (!ok)
		{
			// Nothing was set: put back the position and style values the attempt changed, so a user with Fit, Center
			// or Tile does not end up with Fill. A display that did get the picture is restored by the rollback.
			RestorePositionAndStyle(oldPosition, oldStyle, oldTile);
		}
		return ok;
	}

	// Sets path on the given monitors only (COM), leaving the others and the picture position as they are, then verifies
	// those monitors show it. There is no SPI fallback, since SPI can only set every display.
	public static bool SetOn(IReadOnlyCollection<string> monitorIds, string path)
	{
		GuardWrites();
		if (monitorIds.Count == 0)
		{
			return false;
		}
		IDesktopWallpaper? dw = null;
		try
		{
			dw = Create();
			foreach (string id in monitorIds)
			{
				dw.SetWallpaper(id, path);
			}
			bool verified = true;
			foreach (string id in monitorIds)
			{
				string now = "";
				try
				{
					now = dw.GetWallpaper(id) ?? "";
				}
				catch
				{
				}
				if (!SamePath(now, path))
				{
					verified = false;
				}
			}
			if (!verified)
			{
				Logger.Log("Seasonal: wallpaper set on some displays did not verify.");
			}
			return verified;
		}
		catch (Exception ex)
		{
			Logger.Log("Seasonal: wallpaper set on some displays failed: " + ex.Message);
			return false;
		}
		finally
		{
			Release(dw);
		}
	}

	private static (string? Style, string? Tile) ReadStyleValues()
	{
		try
		{
			using RegistryKey? desk = Registry.CurrentUser.OpenSubKey(DesktopKey);
			return (desk?.GetValue("WallpaperStyle") as string, desk?.GetValue("TileWallpaper") as string);
		}
		catch
		{
			return (null, null);
		}
	}

	private static void RestorePositionAndStyle(int? position, string? style, string? tile)
	{
		if (position.HasValue)
		{
			IDesktopWallpaper? dw = null;
			try
			{
				dw = Create();
				dw.SetPosition(position.Value);
			}
			catch (Exception ex)
			{
				Logger.Log("Seasonal: wallpaper position restore skipped: " + ex.Message);
			}
			finally
			{
				Release(dw);
			}
		}
		try
		{
			using RegistryKey? desk = Registry.CurrentUser.OpenSubKey(DesktopKey, writable: true);
			if (desk == null)
			{
				return;
			}
			if (style == null)
			{
				desk.DeleteValue("WallpaperStyle", throwOnMissingValue: false);
			}
			else
			{
				desk.SetValue("WallpaperStyle", style);
			}
			if (tile == null)
			{
				desk.DeleteValue("TileWallpaper", throwOnMissingValue: false);
			}
			else
			{
				desk.SetValue("TileWallpaper", tile);
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Seasonal: wallpaper style restore skipped: " + ex.Message);
		}
	}

	// Puts back the snapshot, but only on monitors that still show a file isOurs recognises: a wallpaper the user
	// picked outside the launcher in the meantime is kept. Returns restored | kept-user | partial | failed:reason.
	public static string RestoreIfOurs(DesktopWallpaperSnapshot snap, Func<string?, bool> isOurs) => RestoreIfOurs(snap, isOurs, out _);

	// "waiting": the screens that are not connected and still wait for their picture, because Windows did not take it now or because
	// they will come back with one of ours.
	internal static string RestoreIfOurs(DesktopWallpaperSnapshot snap, Func<string?, bool> isOurs, out List<string> waiting)
	{
		GuardWrites();
		List<string> wait = waiting = new List<string>();
		int restored = 0;
		int kept = 0;
		bool others = false;          // another screen shows a picture of the user's own: nothing may go to every screen
		string? failed = null;
		bool allSolid = snap.Monitors.Count > 0 && snap.Monitors.All(m => string.IsNullOrEmpty(m.Path));
		List<string> files = snap.Monitors.Select(m => m.Usable).Where(p => !string.IsNullOrEmpty(p)).ToList();
		string firstPath = files.FirstOrDefault(File.Exists) ?? files.FirstOrDefault() ?? "";
		bool allSame = snap.Monitors.Count > 0 && snap.Monitors.All(m => string.Equals(m.Path, snap.Monitors[0].Path, StringComparison.OrdinalIgnoreCase));
		try
		{
			if (snap.Api == "com")
			{
				IDesktopWallpaper? dw = null;
				bool anyOurs = false;
				List<string> ours = new List<string>();
				try
				{
					dw = Create();
					List<string> attached = AttachedMonitors(dw);
					// With ours on every screen the first picture goes to all of them: a screen that is not here and has none of its own shows
					// the common one when it comes back, and that would still be ours. Then each gets its own where that is another.
					bool common = false;
					Dictionary<string, string> had = attached.ToDictionary(id => id, id => SafeGet(dw, id), StringComparer.OrdinalIgnoreCase);
					// One that is not connected now: Windows keeps a picture for it too and shows it when it comes back.
					List<MonitorWallpaper> away = snap.Monitors.Where(m => !m.Older && !attached.Contains(m.MonitorId, StringComparer.OrdinalIgnoreCase)).ToList();
					bool Away(MonitorWallpaper m)
					{
						try
						{
							dw.SetWallpaper(m.MonitorId, string.IsNullOrEmpty(m.Path) ? OneColour(snap.BackgroundColor) : m.Usable);
							return true;
						}
						catch (Exception ex)
						{
							Logger.Log("Desktop picture: Windows takes none for a screen that is not connected: " + ex.Message);
							return false;
						}
					}
					// (first they: if one of them does not get its own, the picture for all would cover ours on it, and with that the sign that it still waits)
					if (!allSolid && File.Exists(firstPath) && attached.Count > 0 && had.Values.All(isOurs)
						&& away.Concat(snap.Monitors.Where(m => attached.Contains(m.MonitorId, StringComparer.OrdinalIgnoreCase) && !Connected(dw, m.MonitorId))).ToList().TrueForAll(m => Away(m)))
					{
						ours.AddRange(attached);
						try
						{
							dw.SetWallpaper(null, firstPath);
							common = true;
						}
						catch (Exception ex)
						{
							Logger.Log("Desktop picture: not for all screens at once: " + ex.Message);
						}
					}
					foreach (string id in attached)
					{
						string now = SafeGet(dw, id);
						MonitorWallpaper? saved = snap.Monitors.FirstOrDefault(m => string.Equals(m.MonitorId, id, StringComparison.OrdinalIgnoreCase));
						if (!isOurs(now) && !ours.Contains(id))
						{
							if (saved != null)
							{
								kept++;
							}
							others |= now.Length > 0;
							continue;
						}
						anyOurs = true;
						if (allSolid)
						{
							ours.Add(id);
							continue;
						}
						// A monitor connected after the snapshot gets the snapshot's first picture rather than keeping the seasonal one.
						string target = saved == null ? firstPath : saved.Usable;
						if (common && string.Equals(target, firstPath, StringComparison.OrdinalIgnoreCase))
						{
							restored++;
						}
						else if (saved != null || target.Length > 0)
						{
							try
							{
								if (target.Length == 0)
								{
									Plain(dw, id, snap.BackgroundColor);
								}
								else
								{
									dw.SetWallpaper(id, target);
								}
								restored++;
							}
							catch (Exception ex)
							{
								// (a picture that is gone: the other screens still get theirs, and this one shows ours again, so that the next try finds it)
								if (Connected(dw, id))
								{
									failed = ex.Message;
								}
								else
								{
									wait.Add(id);
								}
								if (common)
								{
									try
									{
										dw.SetWallpaper(id, had[id]);
									}
									catch (Exception again)
									{
										Logger.Log("Desktop picture: nor does it show ours again: " + again.Message);
									}
								}
							}
						}
					}
					if (anyOurs && !allSolid)
					{
						wait.AddRange(away.Where(m => !Away(m)).Select(m => m.MonitorId));
						// (one whose picture may be out of date shows the common one when it comes back; where there is none it shows ours)
						if (!common)
						{
							wait.AddRange(snap.Monitors.Where(m => m.Older && !attached.Contains(m.MonitorId, StringComparer.OrdinalIgnoreCase)).Select(m => m.MonitorId));
						}
					}
					if (restored > 0 || (allSolid && anyOurs))
					{
						dw.SetPosition(snap.Position);
						dw.SetBackgroundColor(snap.BackgroundColor);
					}
					if (allSolid && anyOurs && others)
					{
						foreach (string id in ours)
						{
							Plain(dw, id, snap.BackgroundColor);
							restored++;
						}
					}
				}
				finally
				{
					Release(dw);
				}
				if (allSolid && anyOurs && !others)
				{
					// The user had a solid colour: clear the picture (the colour was put back above).
					Everywhere("");
					restored++;
				}
			}
			else
			{
				string now = SpiWallpaper();
				if (isOurs(now))
				{
					Everywhere(firstPath);
					restored++;
				}
				else
				{
					kept++;
				}
			}
			if (restored > 0)
			{
				RestoreStyle(snap, allSame && !others ? firstPath : null);
				RestoreHistory(snap, isOurs);
			}
			if (failed != null)
			{
				Logger.Log("Seasonal: a screen did not get its picture back: " + failed);
				return "failed:" + failed;
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Seasonal: wallpaper restore failed: " + ex.Message);
			return "failed:" + ex.Message;
		}
		if (restored == 0)
		{
			return "kept-user";
		}
		return kept > 0 ? "partial" : "restored";
	}

	// One screen without a picture, while another shows one: Windows clears only all of them at once, so where it does not take
	// an empty name the screen gets a small picture of the one colour.
	private static void Plain(IDesktopWallpaper dw, string id, uint colour)
	{
		try
		{
			dw.SetWallpaper(id, "");
			if (SafeGet(dw, id).Length == 0)
			{
				return;
			}
		}
		catch
		{
		}
		dw.SetWallpaper(id, OneColour(colour));
	}

	private static string OneColour(uint colour)
	{
		Directory.CreateDirectory(OwnArt.UserFolder);
		string file = Path.Combine(OwnArt.UserFolder, $"colour-{colour & 0xFFFFFF:X6}.png");
		if (!File.Exists(file))
		{
			byte[] all = new byte[64 * 64 * 4];
			for (int i = 0; i < all.Length; i += 4)
			{
				(all[i], all[i + 1], all[i + 2], all[i + 3]) = ((byte)(colour >> 16), (byte)(colour >> 8), (byte)colour, 255);
			}
			System.Windows.Media.Imaging.PngBitmapEncoder png = new System.Windows.Media.Imaging.PngBitmapEncoder();
			png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(64, 64, 96.0, 96.0, System.Windows.Media.PixelFormats.Bgr32, null, all, 256)));
			using FileStream to = File.Create(file);
			png.Save(to);
		}
		return file;
	}

	private static string Themes => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Themes");

	// Whether this picture can be put back after another was set: its file stays, or there is a copy.
	internal static bool WillLast(MonitorWallpaper m)
	{
		bool In(string place) => Path.GetFullPath(m.Path).StartsWith(place + "\\", StringComparison.OrdinalIgnoreCase);
		try
		{
			return string.IsNullOrEmpty(m.Path) || File.Exists(m.Spare) || File.Exists(m.Path) && !In(Themes) && !In(OwnArt.SeasonalCopies);
		}
		catch
		{
			return false;
		}
	}

	// The name of a file that will still hold this picture after another was set: its own, or a copy in "folder" when Windows
	// writes over it (its Themes folder), when Dark rest would clear it away, or when it is gone and only Windows' own copy is left.
	internal static string Lasting(string path, string folder, string? themes = null)
	{
		bool In(string place) => Path.GetFullPath(path).StartsWith(place + "\\", StringComparison.OrdinalIgnoreCase);
		if (string.IsNullOrEmpty(path))
		{
			return path;
		}
		try
		{
			themes ??= Themes;
			bool there = File.Exists(path);
			if (there && !In(themes) && !In(OwnArt.SeasonalCopies))
			{
				return path;
			}
			string? from = there ? path : WindowsCopyOf(path, themes);
			if (from == null)
			{
				return path;
			}
			Directory.CreateDirectory(folder);
			string copy = Path.Combine(folder, $"{Guid.NewGuid():N}{ExtensionOf(from, path)}");
			File.Copy(from, copy);
			return copy;
		}
		catch (Exception ex)
		{
			Logger.Log("Desktop picture: no copy of the user's own could be kept: " + ex.Message);
			return path;
		}
	}

	// The copy Windows made of a picture that has a file of its own: should that file be gone one day, the picture is not. Null: none.
	internal static string? Spare(string path, string folder, string? themes = null)
	{
		try
		{
			if (string.IsNullOrEmpty(path) || !File.Exists(path) || path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", StringComparison.OrdinalIgnoreCase)
				|| path.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase)
				|| WindowsCopyOf(path, themes ?? Themes) is not string from)
			{
				return null;
			}
			Directory.CreateDirectory(folder);
			string copy = Path.Combine(folder, $"{Guid.NewGuid():N}{ExtensionOf(from, path)}");
			File.Copy(from, copy);
			return copy;
		}
		catch (Exception ex)
		{
			Logger.Log("Desktop picture: no spare copy: " + ex.Message);
			return null;
		}
	}

	// Windows keeps what it shows: one file for every screen, or one for each, and the name it came from in the registry.
	private static string? WindowsCopyOf(string path, string themes)
	{
		if (s_pretend != null)
		{
			return s_pretend.Cached.GetValueOrDefault(path);
		}
		using RegistryKey? desk = Registry.CurrentUser.OpenSubKey(DesktopKey);
		foreach (string name in desk?.GetValueNames() ?? Array.Empty<string>())
		{
			if (name.StartsWith("TranscodedImageCache", StringComparison.OrdinalIgnoreCase) && SamePath(NameIn(desk!.GetValue(name) as byte[]), path))
			{
				string file = Path.Combine(themes, name.Length > 20 ? "Transcoded" + name[20..] : "TranscodedWallpaper");
				if (File.Exists(file))
				{
					return file;
				}
			}
		}
		return null;
	}

	internal static string NameIn(byte[]? cache)
	{
		if (cache == null || cache.Length < 26)
		{
			return "";
		}
		string all = System.Text.Encoding.Unicode.GetString(cache, 24, (cache.Length - 24) & ~1);
		int end = all.IndexOf('\0');
		return end < 0 ? all : all[..end];
	}

	// Windows' copies have no ending; the first bytes say what they are.
	internal static string ExtensionOf(string file, string named)
	{
		byte[] head = new byte[4];
		using (FileStream fs = File.OpenRead(file))
		{
			if (fs.ReadAtLeast(head, 4, throwOnEndOfStream: false) < 4)
			{
				return Path.GetExtension(named);
			}
		}
		return head[0] == 0x89 && head[1] == 0x50 ? ".png" : head[0] == 0xFF && head[1] == 0xD8 ? ".jpg" : head[0] == 0x42 && head[1] == 0x4D ? ".bmp" : Path.GetExtension(named) is { Length: > 0 } e ? e : ".jpg";
	}

	private static string SafeGet(IDesktopWallpaper dw, string id)
	{
		try
		{
			return dw.GetWallpaper(id) ?? "";
		}
		catch
		{
			return "";
		}
	}

	// Style values written by SetPosition can differ in detail from the snapshot (for example TileWallpaper). When
	// every monitor shared one picture, write the exact snapshot values back and re-issue the change.
	private static void RestoreStyle(DesktopWallpaperSnapshot snap, string? samePath)
	{
		if (s_pretend != null)
		{
			return;
		}
		try
		{
			using RegistryKey? desk = Registry.CurrentUser.OpenSubKey(DesktopKey, writable: true);
			if (desk == null)
			{
				return;
			}
			string? style = desk.GetValue("WallpaperStyle") as string;
			string? tile = desk.GetValue("TileWallpaper") as string;
			bool differs = (snap.RegWallpaperStyle != null && !string.Equals(style, snap.RegWallpaperStyle, StringComparison.Ordinal))
				|| (snap.RegTileWallpaper != null && !string.Equals(tile, snap.RegTileWallpaper, StringComparison.Ordinal));
			if (!differs || samePath == null)
			{
				return;
			}
			if (snap.RegWallpaperStyle != null)
			{
				desk.SetValue("WallpaperStyle", snap.RegWallpaperStyle);
			}
			if (snap.RegTileWallpaper != null)
			{
				desk.SetValue("TileWallpaper", snap.RegTileWallpaper);
			}
			Everywhere(samePath);
		}
		catch (Exception ex)
		{
			Logger.Log("Seasonal: wallpaper style restore skipped: " + ex.Message);
		}
	}

	// Cosmetic: the Settings app's recent-pictures row. Only touched when it now lists a seasonal file.
	private static void RestoreHistory(DesktopWallpaperSnapshot snap, Func<string?, bool> isOurs)
	{
		if (s_pretend != null)
		{
			return;
		}
		try
		{
			using RegistryKey? hist = Registry.CurrentUser.OpenSubKey(HistoryKey, writable: true);
			if (hist == null || snap.History.Count != 5)
			{
				return;
			}
			bool touched = false;
			for (int i = 0; i < 5; i++)
			{
				if (isOurs(hist.GetValue("BackgroundHistoryPath" + i) as string))
				{
					touched = true;
				}
			}
			if (!touched)
			{
				return;
			}
			for (int i = 0; i < 5; i++)
			{
				string name = "BackgroundHistoryPath" + i;
				if (snap.History[i] == null)
				{
					hist.DeleteValue(name, throwOnMissingValue: false);
				}
				else
				{
					hist.SetValue(name, snap.History[i]!);
				}
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Seasonal: wallpaper history restore skipped: " + ex.Message);
		}
	}

	private static string SpiWallpaper()
	{
		try
		{
			StringBuilder sb = new StringBuilder(1024);
			if (SystemParametersInfoGet(SPI_GETDESKWALLPAPER, (uint)sb.Capacity, sb, 0u))
			{
				return sb.ToString();
			}
		}
		catch
		{
		}
		return "";
	}

	internal static int StyleToPosition(string? style, string? tile)
	{
		if (tile == "1")
		{
			return 1;
		}
		return style switch
		{
			"0" => 0,
			"2" => 2,
			"6" => 3,
			"10" => 4,
			"22" => 5,
			_ => 4,
		};
	}

	private static bool SamePath(string? a, string? b)
	{
		if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
		{
			return string.IsNullOrEmpty(a) && string.IsNullOrEmpty(b);
		}
		try
		{
			return string.Equals(System.IO.Path.GetFullPath(a), System.IO.Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
		}
		catch
		{
			return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
		}
	}

	private static void GuardWrites()
	{
		if (SettingsStore.ReadOnlyDiagnostics && s_pretend == null)
		{
			throw new InvalidOperationException("Desktop wallpaper changes are disabled in read-only diagnostics mode.");
		}
	}
}
