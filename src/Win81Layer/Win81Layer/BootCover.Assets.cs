#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Win81Layer;

// What the stub shows and reads, in BootCover.AssetDir: boot.cfg (written last, so it never names files that are not there
// yet), one cover-N.bmp per monitor (the desktop as Explorer draws it with our taskbar on top and the clock blanked), and
// preload.txt (the shell's modules, once per build). A pass runs at an idle moment about 25 s after the start and again when
// something the picture shows changed. The UI thread only renders the bars; all the rest is on a worker. Any failure means
// no picture and a solid colour at the next sign-in, never an error.
internal static partial class BootCover
{
	internal sealed class BarPixels
	{
		internal readonly Rectangle Rect;

		internal readonly byte[] Pbgra;

		internal BarPixels(Rectangle rect, byte[] pbgra)
		{
			Rect = rect;
			Pbgra = pbgra;
		}
	}

	internal readonly record struct MonitorRect(Rectangle Bounds, int Dpi, bool Primary);

	private const int HeaderBytes = 54;

	private const string DefaultSolid = "202020";

	private static readonly BootAssetSchedule Schedule = new BootAssetSchedule();

	private static volatile bool _passRunning;

	private static int _diskStampState;    // 0 not read, 1 reading, 2 known

	internal static bool QaPassRunning => _passRunning;

	internal static bool QaDiskStampKnown => Volatile.Read(ref _diskStampState) == 2;

	private static int _firstLookDone;

	// ---- Scheduling (UI thread, from OnShellMaintenance) --------------------------------------------------------------

	internal static void Tick(long now, long inputIdleMs, bool asleep, Func<bool> surfaceOpen, TaskbarManager? taskbar)
	{
		if (_passRunning || App.SafeMode || !WritesAllowed || !Schedule.StampDue(now))
		{
			return;
		}
		if (Volatile.Read(ref _diskStampState) != 2)
		{
			if (Interlocked.CompareExchange(ref _diskStampState, 1, 0) == 0)
			{
				Task.Run(delegate
				{
					Schedule.SetDoneStamp(ReadStampOnDisk());
					Volatile.Write(ref _diskStampState, 2);
				});
			}
			return;
		}
		if (asleep || inputIdleMs < 2000L || surfaceOpen())
		{
			return;
		}
		AppSettings s = SettingsStore.Load();
		bool enabled = WantCover(s);
		// Once per start, off this thread: the task follows the setting and the stub's presence (spawns schtasks.exe), the pin
		// icons follow the pins, and a new build gets its preload list even when the picture has not changed or cannot be
		// taken now (with a maximized window the bars stay hidden for hours, and the list has nothing to do with them). A thread of its
		// own: encoding the icons makes WPF objects, and a pool thread would keep the dispatcher that comes with them.
		if (Interlocked.Exchange(ref _firstLookDone, 1) == 0)
		{
			Thread firstLook = new Thread(delegate ()
			{
				try
				{
					BootCoverTask.Sync();
				}
				catch (Exception ex)
				{
					Logger.Log("[boot-cover] task sync failed: " + ex.Message);
				}
				WritePinIcons();
				try
				{
					if (enabled || (s.RunFirstTask && s.TaskbarEnabled))
					{
						WritePreloadList();
					}
				}
				catch (Exception ex)
				{
					Logger.Log("[boot-cover] preload list failed: " + ex.Message);
				}
			})
			{
				IsBackground = true,
				Priority = ThreadPriority.BelowNormal,
				Name = "BootCoverFirstLook"
			};
			firstLook.Start();
		}
		IReadOnlyList<TaskbarWindow> bars = taskbar?.Bars ?? Array.Empty<TaskbarWindow>();
		if (enabled && !s.TaskbarAutoHide && bars.Any((TaskbarWindow b) => !b.CanBePictured))
		{
			return;    // a bar is hidden for a fullscreen app: a later tick
		}
		List<MonitorRect> monitors = ReadMonitors();
		string monitorKey = MonitorKey(monitors);
		string stamp = ComputeStamp(s, monitorKey, enabled);
		if (!Schedule.ShouldPass(now, stamp, monitorKey))
		{
			return;
		}
		BeginPass(stamp, monitorKey, enabled, monitors, s.TaskbarAutoHide ? Array.Empty<TaskbarWindow>() : bars, now);
	}

	private static bool WritesAllowed => !SettingsStore.ReadOnlyDiagnostics || TestAssetDir != null;

	// With the stub gone (quarantined, or never deployed) nothing would read the files: no picture of the desktop is kept.
	private static bool WantCover(AppSettings s) => s.BootCover && s.TaskbarEnabled && s.RunFirstTask && (TestAssetDir != null || File.Exists(StubPath));

	internal static List<MonitorRect> ReadMonitors()
	{
		List<MonitorRect> list = new List<MonitorRect>();
		foreach (System.Windows.Forms.Screen screen in System.Windows.Forms.Screen.AllScreens)
		{
			Rectangle b = screen.Bounds;
			list.Add(new MonitorRect(b, (int)Math.Round(96.0 * MonitorDpi.ScaleFor(b)), screen.Primary));
		}
		return list;
	}

	internal static string MonitorKey(IEnumerable<MonitorRect> monitors)
	{
		return string.Join(";", monitors.Select((MonitorRect m) => FormattableString.Invariant($"{m.Bounds.X},{m.Bounds.Y},{m.Bounds.Width},{m.Bounds.Height},{m.Dpi}")));
	}

	// Everything the picture shows, as a stable hash (it is compared with the one in boot.cfg after a restart). Pins by their
	// content: TaskbarPins.Revision only counts within one process.
	private static string ComputeStamp(AppSettings s, string monitorKey, bool enabled)
	{
		StringBuilder sb = new StringBuilder(512);
		sb.Append(monitorKey).Append('|').Append(enabled).Append('|').Append(TaskbarWindow.ThemeSignature(s));
		sb.Append('|').Append(FileStamp(TaskbarTheme.WallpaperPath()));
		sb.Append('|').Append(DarkRest.IsOn);
		sb.Append('|').Append(s.TaskbarSize).Append('|').Append(s.TaskbarAlignment).Append('|').Append(s.TaskbarPosition).Append('|').Append(s.TaskbarAutoHide).Append('|').Append(s.MenuBar).Append('|').Append(s.BarsJoined).Append('|').Append(s.StartLogo);
		foreach (PinnedApp pin in TaskbarPins.Load())
		{
			sb.Append('|').Append(pin.LaunchPath);
		}
		sb.Append('|').Append(FileStamp(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)));
		return StableHash(sb.ToString());
	}

	// A wallpaper on a network share must not stall the UI thread: only local paths are looked at.
	private static string FileStamp(string? path)
	{
		try
		{
			return string.IsNullOrEmpty(path) || path.StartsWith("\\\\", StringComparison.Ordinal) ? "" : (path + "@" + File.GetLastWriteTimeUtc(path).Ticks.ToString(CultureInfo.InvariantCulture));
		}
		catch
		{
			return "";
		}
	}

	internal static string StableHash(string text)
	{
		ulong h = 14695981039346656037UL;
		foreach (char c in text)
		{
			h = (h ^ c) * 1099511628211UL;
		}
		return h.ToString("x16", CultureInfo.InvariantCulture);
	}

	private static readonly object PinIconsGate = new object();

	private static void WritePinIcons()
	{
		try
		{
			lock (PinIconsGate)
			{
				PinIconCache.WriteIfChanged(TaskbarPins.Load());
			}
		}
		catch (Exception ex)
		{
			Logger.Log("[boot-cover] pin icons failed: " + ex.Message);
		}
	}

	// ---- The pass -----------------------------------------------------------------------------------------------------

	private static void BeginPass(string stamp, string monitorKey, bool enabled, List<MonitorRect> monitors, IReadOnlyList<TaskbarWindow> bars, long now)
	{
		_passRunning = true;
		TaskbarWindow[] snapshot = bars.ToArray();    // a display change can rebuild the bars before this runs
		Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action)delegate
		{
			List<BarPixels> pixels = new List<BarPixels>();
			if (enabled)
			{
				foreach (TaskbarWindow bar in snapshot)
				{
					try
					{
						BarPixels? one = bar.RenderForBootCover();
						if (one != null)
						{
							pixels.Add(one);
						}
					}
					catch (Exception ex)
					{
						Logger.Log("[boot-cover] bar render failed: " + ex.Message);
					}
				}
			}
			Thread worker = new Thread(delegate ()
			{
				bool images = false;
				try
				{
					images = WriteAssets(stamp, enabled, monitors, pixels);
				}
				catch (Exception ex)
				{
					Logger.Log("[boot-cover] assets pass failed: " + ex.Message);
				}
				WritePinIcons();
				try
				{
					WritePreloadList();
				}
				catch (Exception ex)
				{
					Logger.Log("[boot-cover] preload list failed: " + ex.Message);
				}
				Schedule.PassDone(now, stamp, monitorKey, images || !enabled);
				_passRunning = false;
			})
			{
				IsBackground = true,
				Priority = ThreadPriority.BelowNormal,
				Name = "BootCoverAssets"
			};
			worker.Start();
		});
	}

	// Worker thread. True when every monitor got its picture.
	internal static bool WriteAssets(string stamp, bool enabled, IReadOnlyList<MonitorRect> monitors, IReadOnlyList<BarPixels> bars)
	{
		if (!WritesAllowed)
		{
			return false;
		}
		string dir = AssetDir;
		if (TestAssetDir == null)
		{
			SettingsGuard.ThrowIfReadOnly("boot assets");
		}
		Directory.CreateDirectory(dir);
		string solid = DefaultSolid;
		string?[] files = new string?[monitors.Count];
		long[] sizes = new long[monitors.Count];
		string[] averages = new string[monitors.Count];
		bool complete = false;
		if (enabled)
		{
			Stopwatch sw = Stopwatch.StartNew();
			using DesktopCapture? capture = DesktopCapture.Take(out string why);
			if (capture == null)
			{
				Logger.Log("[boot-cover] no desktop picture this pass: " + why);
				if (why.StartsWith("dark", StringComparison.Ordinal))
				{
					solid = "000000";
				}
			}
			else
			{
				foreach (BarPixels bar in bars)
				{
					capture.DrawBar(bar);
				}
				complete = monitors.Count > 0;
				for (int i = 0; i < monitors.Count; i++)
				{
					string name = "cover-" + i.ToString(CultureInfo.InvariantCulture) + ".bmp";
					if (!capture.WriteMonitor(Path.Combine(dir, name), monitors[i].Bounds, out string average))
					{
						complete = false;
						continue;
					}
					files[i] = name;
					sizes[i] = BmpBytes(monitors[i].Bounds.Width, monitors[i].Bounds.Height);
					averages[i] = average;
					if (monitors[i].Primary)
					{
						solid = average;
					}
				}
			}
			Logger.Log(FormattableString.Invariant($"[boot-cover] assets pass: {monitors.Count} monitor(s), {bars.Count} bar(s), complete={complete}, {sw.ElapsedMilliseconds} ms"));
		}
		DeleteStaleCovers(dir, files);
		StringBuilder cfg = new StringBuilder(512);
		BuildCfg(cfg, stamp, enabled, solid);
		for (int i = 0; i < monitors.Count; i++)
		{
			Rectangle b = monitors[i].Bounds;
			cfg.Append(FormattableString.Invariant($"mon={b.X},{b.Y},{b.Width},{b.Height},{monitors[i].Dpi},{files[i] ?? ""},{sizes[i]},{averages[i] ?? solid}\n"));
		}
		WriteAtomically(Path.Combine(dir, "boot.cfg"), Encoding.UTF8.GetBytes(cfg.ToString()));
		return complete;
	}

	private static void BuildCfg(StringBuilder cfg, string stamp, bool enabled, string solid)
	{
		cfg.Append("version=1\n");
		cfg.Append(enabled ? "enabled=1\n" : "enabled=0\n");
		cfg.Append("deadline_ms=45000\n");
		cfg.Append("click_ms=15000\n");
		cfg.Append("fade_ms=150\n");
		cfg.Append("solid=").Append(solid).Append('\n');
		cfg.Append("preload_workers=4\n");
		cfg.Append("preload_ms=30000\n");
		cfg.Append("preload_mb=450\n");
		cfg.Append("stamp=").Append(stamp).Append('\n');
	}

	private static void DeleteStaleCovers(string dir, string?[] files)
	{
		foreach (string path in Directory.GetFiles(dir, "cover-*"))
		{
			string name = Path.GetFileName(path);
			if (!files.Contains(name, StringComparer.OrdinalIgnoreCase))
			{
				try
				{
					File.Delete(path);
				}
				catch
				{
				}
			}
		}
	}

	private static void WriteAtomically(string path, byte[] bytes)
	{
		string tmp = path + ".tmp";
		File.WriteAllBytes(tmp, bytes);
		File.Move(tmp, path, overwrite: true);
	}

	private static string ReadStampOnDisk()
	{
		try
		{
			string path = Path.Combine(AssetDir, "boot.cfg");
			if (!File.Exists(path))
			{
				return "";
			}
			foreach (string line in File.ReadLines(path))
			{
				if (line.StartsWith("stamp=", StringComparison.Ordinal))
				{
					return line.Substring(6).Trim();
				}
			}
		}
		catch
		{
		}
		return "";
	}

	// The toggle: boot.cfg says so at once (the next sign-in may be the next thing that happens), the task follows. The
	// picture goes at the next pass, when the changed stamp is seen.
	internal static void ApplySetting(bool on)
	{
		bool enabled = false;
		try
		{
			enabled = on && WantCover(SettingsStore.Load());
			RewriteEnabled(enabled);
		}
		catch (Exception ex)
		{
			Logger.Log("[boot-cover] boot.cfg not rewritten: " + ex.Message);
		}
		try
		{
			BootCoverTask.Sync();
		}
		catch (Exception ex)
		{
			Logger.Log("[boot-cover] task sync failed: " + ex.Message);
		}
	}

	// "Start at sign-in" changed. With the logon task gone no shell comes at the next sign-in and nothing would ever end a cover
	// early, so the cover goes in the same step, before the row settles: the next sign-in may be the next thing that happens.
	// RunFirstTask is written here because what follows reads it and the row writes it only when this has returned. Each step
	// has its own guard: a locked boot.cfg must not keep the task, and the stub's own count stops what is left anyway.
	internal static void ApplyLogonTask(bool on)
	{
		SettingsStore.Update(delegate(AppSettings x) { x.RunFirstTask = on; });
		CoverFollowsSettings();
	}

	internal static void CoverFollowsSettings()
	{
		try
		{
			RewriteEnabled(WantCover(SettingsStore.Load()));
		}
		catch (Exception ex)
		{
			Logger.Log("[boot-cover] boot.cfg not rewritten: " + ex.Message);
		}
		try
		{
			BootCoverTask.Sync();
		}
		catch (Exception ex)
		{
			Logger.Log("[boot-cover] task sync failed: " + ex.Message);
		}
	}

	internal static void RewriteEnabled(bool enabled)
	{
		if (!WritesAllowed)
		{
			return;
		}
		string path = Path.Combine(AssetDir, "boot.cfg");
		if (!File.Exists(path))
		{
			return;
		}
		string[] lines = File.ReadAllLines(path);
		for (int i = 0; i < lines.Length; i++)
		{
			if (lines[i].StartsWith("enabled=", StringComparison.Ordinal))
			{
				lines[i] = enabled ? "enabled=1" : "enabled=0";
			}
		}
		WriteAtomically(path, Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n"));
	}

	// ---- preload.txt, once per build ----------------------------------------------------------------------------------

	// What the process had loaded when the bars came up. Only these are worth reading ahead at the next sign-in: the list used
	// to be taken half a minute later and made the stub read 382 MB (the display driver and Windows' XAML among them) while the
	// shell was waiting for the same disk.
	private static string[]? _readyModules;

	internal static void CaptureReadyModules()
	{
		try
		{
			using Process self = Process.GetCurrentProcess();
			_readyModules = self.Modules.Cast<ProcessModule>().Select(m => m.FileName ?? string.Empty).ToArray();
		}
		catch (Exception ex)
		{
			Logger.Log("[boot-cover] module list: " + ex.Message);
		}
	}

	internal static void WritePreloadList()
	{
		if (!WritesAllowed)
		{
			return;
		}
		string dir = AssetDir;
		if (TestAssetDir == null)
		{
			SettingsGuard.ThrowIfReadOnly("boot preload list");
		}
		string dll = Path.Combine(AppContext.BaseDirectory, "Win81Layer.dll");
		string header = "# " + BuildStamp(dll);
		string target = Path.Combine(dir, "preload.txt");
		if (File.Exists(target) && string.Equals(File.ReadLines(target).FirstOrDefault(), header, StringComparison.Ordinal))
		{
			return;
		}
		Directory.CreateDirectory(dir);
		string launcher = AppContext.BaseDirectory.TrimEnd('\\') + "\\";
		string system = Environment.GetFolderPath(Environment.SpecialFolder.System).TrimEnd('\\') + "\\";
		List<string> ours = new List<string>();
		List<string> windows = new List<string>();
		List<string> elsewhere = new List<string>();
		string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
		using (Process self = Process.GetCurrentProcess())
		{
			foreach (string? file in _readyModules ?? self.Modules.Cast<ProcessModule>().Select(m => m.FileName ?? string.Empty).ToArray())
			{
				if (string.IsNullOrEmpty(file))
				{
					continue;
				}
				if (file.StartsWith(launcher, StringComparison.OrdinalIgnoreCase))
				{
					ours.Add(file);
				}
				else if (file.StartsWith(system, StringComparison.OrdinalIgnoreCase))
				{
					windows.Add(file);
				}
				else if (file.StartsWith(windowsDir, StringComparison.OrdinalIgnoreCase))
				{
					elsewhere.Add(file);
				}
			}
		}
		File.WriteAllText(target + ".tmp", BuildPreloadText(header, launcher, ours, windows) + WarmLines(windowsDir, elsewhere) + WarmFolders(launcher, Path.GetDirectoryName(SettingsStore.SettingsPath)!, windowsDir), new UTF8Encoding(false));
		File.Move(target + ".tmp", target, overwrite: true);
		Logger.Log($"[boot-cover] preload list written: {ours.Count} + {windows.Count} modules");
	}

	internal static string BuildPreloadText(string header, string launcher, IEnumerable<string> ours, IEnumerable<string> windows)
	{
		StringBuilder list = new StringBuilder(32768);
		list.Append(header).Append('\n');
		foreach (string name in new[] { "Win81Layer.deps.json", "Win81Layer.runtimeconfig.json" })
		{
			string p = launcher + name;
			if (File.Exists(p))
			{
				list.Append("f|").Append(p).Append('\n');
			}
		}
		// The few very large Windows files last: Windows keeps most of them in memory anyway, and the reading stops when the bars
		// are up, so they no longer hold back what the shell is waiting for.
		foreach (string file in ours.Concat(windows.OrderBy(IsLarge)))
		{
			list.Append("i|").Append(file).Append('\n');
		}
		foreach (string file in new[] { SettingsStore.SettingsPath, Profile.ProfilePath, TaskbarPins.PinsPath, PinIconCache.FilePath })
		{
			if (File.Exists(file))
			{
				list.Append("f|").Append(file).Append('\n');
			}
		}
		return list.ToString();
	}

	// What only WarmStart reads, on lines the stub passes over: there is time for it before a sign-in and none after. The parts of
	// Windows outside System32 that the shell had loaded, and the data its first bar needs: the fonts, the tables behind dates,
	// sorting and names, and the pictures of the common icons.
	internal static string WarmLines(string windowsDir, IEnumerable<string> programs)
	{
		StringBuilder list = new StringBuilder(4096);
		foreach (string file in programs)
		{
			list.Append("wi|").Append(file).Append('\n');
		}
		foreach (string name in WarmPrograms)
		{
			if (File.Exists(windowsDir + "System32\\" + name))
			{
				list.Append("wi|").Append(windowsDir).Append("System32\\").Append(name).Append('\n');
			}
		}
		// The texts of two of Windows' own files in the languages it may ask for, and what its font service keeps for this user
		// (only an administrator can read that; for anyone else File.Exists says no).
		List<string> data = new List<string>(WarmData);
		foreach (string language in new[] { CultureInfo.CurrentUICulture.Name, "en-US" }.Distinct(StringComparer.OrdinalIgnoreCase))
		{
			data.Add("System32\\" + language + "\\KernelBase.dll.mui");
			data.Add("System32\\" + language + "\\mpr.dll.mui");
		}
		using (System.Security.Principal.WindowsIdentity me = System.Security.Principal.WindowsIdentity.GetCurrent())
		{
			data.Add("ServiceProfiles\\LocalService\\AppData\\Local\\FontCache\\~FontCache-" + me.User?.Value + ".dat");
			data.Add("ServiceProfiles\\LocalService\\AppData\\Local\\FontCache\\~FontCache-FontFace.dat");
		}
		foreach (string name in data)
		{
			if (File.Exists(windowsDir + name))
			{
				list.Append("wf|").Append(windowsDir).Append(name).Append('\n');
			}
		}
		return list.ToString();
	}

	// The shell's own small files, by folder, so that one made after this list is read too: its settings and what they fall back
	// on, icons, pointers, pictures. Of the test results' folder only the few files a start asks for.
	internal static string WarmFolders(string launcher, string data, string windowsDir)
	{
		StringBuilder list = new StringBuilder(1024);
		void Folder(string kind, string path)
		{
			if (Directory.Exists(path))
			{
				list.Append(kind).Append('|').Append(path).Append('\n');
			}
		}
		Folder("wo", data);
		foreach (string name in new[] { "state", "mods", "seasonal", "assets", "icons", "cursors" })
		{
			Folder("wd", Path.Combine(data, name));
		}
		foreach (string name in new[] { "assets", "seasonal", "golden" })
		{
			Folder("wd", launcher + name);
		}
		Folder("wo", windowsDir + "Cursors");
		Folder("wo", windowsDir + "Cursors\\Windows 8.1");
		string results = Path.Combine(data, "qa");
		if (Directory.Exists(results))
		{
			foreach (string file in Directory.GetFiles(results, "*.marker"))
			{
				list.Append("wf|").Append(file).Append('\n');
			}
		}
		return list.ToString();
	}

	// Loaded for a moment while the bars come up and let go again, so the list of loaded files does not have them.
	private static readonly string[] WarmPrograms =
	{
		"Windows.Networking.Connectivity.dll", "npmproxy.dll", "dusmapi.dll", "p9np.dll", "drprov.dll", "ntlanman.dll", "davclnt.dll", "wkscli.dll", "cscapi.dll",
		"AppXDeploymentClient.dll", "imagehlp.dll"
	};

	private static readonly string[] WarmData =
	{
		"Fonts\\segoeui.ttf", "Fonts\\seguisb.ttf", "Fonts\\segoeuib.ttf", "Fonts\\segoeuisl.ttf", "Fonts\\segoeuil.ttf", "Fonts\\SegUIVar.ttf",
		"Fonts\\SegoeIcons.ttf", "Fonts\\segmdl2.ttf", "Fonts\\seguisym.ttf", "Fonts\\StaticCache.dat",
		"Globalization\\Sorting\\SortDefault.nls", "Globalization\\ICU\\icudtl.dat", "Globalization\\ICU\\zoneinfo64.res",
		"Globalization\\ICU\\timezoneTypes.res", "Globalization\\ICU\\windowsZones.res",
		"Resources\\Themes\\aero\\aero.msstyles", "SystemResources\\imageres.dll.mun", "SystemResources\\shell32.dll.mun"
	};

	private static bool IsLarge(string file)
	{
		try
		{
			return new FileInfo(file).Length > 10L * 1024 * 1024;
		}
		catch
		{
			return false;
		}
	}

	private static string BuildStamp(string dll)
	{
		try
		{
			FileInfo info = new FileInfo(dll);
			return info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture) + "-" + info.Length.ToString(CultureInfo.InvariantCulture);
		}
		catch
		{
			return "unknown";
		}
	}

	// ---- Pixels -------------------------------------------------------------------------------------------------------

	internal static long BmpBytes(int w, int h) => HeaderBytes + (long)w * h * 4L;

	// Fills the clock's rect with the bar's own background, so the picture never shows a stale time. A horizontal bar has its
	// background just left of the panel (the panel's margin), a vertical one just above it.
	internal static void BlankRect(byte[] pbgra, int width, int height, Rectangle rect, bool vertical)
	{
		Rectangle r = Rectangle.Intersect(new Rectangle(0, 0, width, height), rect);
		if (r.IsEmpty)
		{
			return;
		}
		int sx = vertical ? r.Left + r.Width / 2 : Math.Max(r.Left - 1, 0);
		int sy = vertical ? Math.Max(r.Top - 1, 0) : r.Top + r.Height / 2;
		int s = (sy * width + sx) * 4;
		byte b = pbgra[s], g = pbgra[s + 1], red = pbgra[s + 2], a = pbgra[s + 3];
		for (int y = r.Top; y < r.Bottom; y++)
		{
			int i = (y * width + r.Left) * 4;
			for (int x = 0; x < r.Width; x++, i += 4)
			{
				pbgra[i] = b;
				pbgra[i + 1] = g;
				pbgra[i + 2] = red;
				pbgra[i + 3] = a;
			}
		}
	}

	// dst = src + dst * (255 - a) / 255, source premultiplied; the image is 32 bpp top-down at imageRect.
	internal static unsafe void DrawBarOver(byte* image, int stride, Rectangle imageRect, BarPixels bar)
	{
		Rectangle r = Rectangle.Intersect(imageRect, bar.Rect);
		if (r.IsEmpty || bar.Pbgra.Length < (long)bar.Rect.Width * bar.Rect.Height * 4L)
		{
			return;
		}
		fixed (byte* source = bar.Pbgra)
		{
			for (int y = r.Top; y < r.Bottom; y++)
			{
				byte* s = source + ((long)(y - bar.Rect.Top) * bar.Rect.Width + (r.Left - bar.Rect.Left)) * 4L;
				byte* d = image + (long)(y - imageRect.Top) * stride + (long)(r.Left - imageRect.Left) * 4L;
				for (int x = 0; x < r.Width; x++, s += 4, d += 4)
				{
					int a = s[3];
					int rest = 255 - a;
					d[0] = (byte)(s[0] + d[0] * rest / 255);
					d[1] = (byte)(s[1] + d[1] * rest / 255);
					d[2] = (byte)(s[2] + d[2] * rest / 255);
				}
			}
		}
	}

	// Writes one monitor's crop as a top-down 32 bpp BMP (alpha 255 everywhere, which also goes into the image), to a
	// temporary name first. Returns its average colour RRGGBB. The crop must lie inside the image.
	internal static unsafe string WriteCoverBmp(string path, byte* image, int stride, Rectangle imageRect, Rectangle monitor)
	{
		int w = monitor.Width, h = monitor.Height;
		byte* first = image + (long)(monitor.Top - imageRect.Top) * stride + (long)(monitor.Left - imageRect.Left) * 4L;
		long sumB = 0L, sumG = 0L, sumR = 0L, samples = 0L;
		for (int y = 0; y < h; y++)
		{
			byte* row = first + (long)y * stride;
			for (int x = 0; x < w; x++)
			{
				row[(x * 4) + 3] = 255;
			}
			if (y % 16 == 0)
			{
				for (int x = 0; x < w; x += 16)
				{
					sumB += row[x * 4];
					sumG += row[(x * 4) + 1];
					sumR += row[(x * 4) + 2];
					samples++;
				}
			}
		}
		string tmp = path + ".tmp";
		using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 65536, FileOptions.SequentialScan))
		{
			Span<byte> header = stackalloc byte[HeaderBytes];
			header.Clear();
			header[0] = (byte)'B';
			header[1] = (byte)'M';
			BitConverter.TryWriteBytes(header.Slice(2), (uint)BmpBytes(w, h));
			BitConverter.TryWriteBytes(header.Slice(10), (uint)HeaderBytes);
			BitConverter.TryWriteBytes(header.Slice(14), 40u);
			BitConverter.TryWriteBytes(header.Slice(18), w);
			BitConverter.TryWriteBytes(header.Slice(22), -h);
			BitConverter.TryWriteBytes(header.Slice(26), (ushort)1);
			BitConverter.TryWriteBytes(header.Slice(28), (ushort)32);
			BitConverter.TryWriteBytes(header.Slice(34), (uint)((long)w * h * 4L));
			fs.Write(header);
			for (int y = 0; y < h; y++)
			{
				fs.Write(new ReadOnlySpan<byte>(first + (long)y * stride, w * 4));
			}
		}
		File.Move(tmp, path, overwrite: true);
		samples = Math.Max(samples, 1L);
		return ((sumR / samples) << 16 | (sumG / samples) << 8 | (sumB / samples)).ToString("X6", CultureInfo.InvariantCulture);
	}

	// The desktop as Explorer draws it: PrintWindow of Progman with PW_RENDERFULLCONTENT gives the wallpaper and the icons and
	// no foreground window (the plain flags give black). Native memory, freed at once; it waits on Explorer's thread, so it
	// runs on a thread of its own with a bound.
	internal sealed unsafe class DesktopCapture : IDisposable
	{
		private const uint PwRenderFullContent = 2u;

		private const int CaptureBoundMs = 3000;

		private const int NonBlackPercent = 5;

		private readonly nint _dib;

		private readonly byte* _bits;

		internal readonly Rectangle Rect;

		internal int Stride => Rect.Width * 4;

		internal byte* Bits => _bits;

		internal long CaptureMs { get; private set; }

		private DesktopCapture(nint dib, byte* bits, Rectangle rect, long ms)
		{
			_dib = dib;
			_bits = bits;
			Rect = rect;
			CaptureMs = ms;
		}

		// null with the reason when there is no usable picture; "dark..." when it worked and shows next to nothing.
		internal static DesktopCapture? Take(out string why)
		{
			DesktopCapture? result = null;
			string failure = "capture timeout";
			int abandoned = 0;
			Thread t = new Thread(delegate ()
			{
				string reason;
				DesktopCapture? shot = TakeCore(out reason);
				failure = reason;
				if (Volatile.Read(ref abandoned) != 0)
				{
					shot?.Dispose();
				}
				else
				{
					result = shot;
				}
			})
			{
				IsBackground = true,
				Name = "BootCoverCapture"
			};
			t.Start();
			if (!t.Join(CaptureBoundMs))
			{
				Volatile.Write(ref abandoned, 1);
				why = "capture timeout";
				return null;
			}
			why = failure;
			return result;
		}

		private static DesktopCapture? TakeCore(out string why)
		{
			Stopwatch sw = Stopwatch.StartNew();
			nint progman = FindWindowW("Progman", null);
			if (progman == IntPtr.Zero || !GetWindowRect(progman, out RECT r) || r.Right <= r.Left || r.Bottom <= r.Top)
			{
				why = "no desktop window";
				return null;
			}
			int w = r.Right - r.Left, h = r.Bottom - r.Top;
			BITMAPINFOHEADER info = new BITMAPINFOHEADER
			{
				biSize = 40,
				biWidth = w,
				biHeight = -h,
				biPlanes = 1,
				biBitCount = 32
			};
			nint screen = GetDC(IntPtr.Zero);
			nint mem = CreateCompatibleDC(screen);
			nint dib = CreateDIBSection(mem, ref info, 0u, out byte* bits, IntPtr.Zero, 0u);
			DesktopCapture? shot = null;
			try
			{
				if (dib == IntPtr.Zero || bits == null)
				{
					why = "no memory";
					return null;
				}
				nint old = SelectObject(mem, dib);
				bool ok = PrintWindow(progman, mem, PwRenderFullContent);
				SelectObject(mem, old);
				shot = new DesktopCapture(dib, bits, new Rectangle(r.Left, r.Top, w, h), sw.ElapsedMilliseconds);
				if (!ok)
				{
					why = "PrintWindow failed";
					return null;
				}
				int lit = 0, seen = 0;
				for (int y = 0; y < h; y += 32)
				{
					byte* row = bits + (long)y * w * 4L;
					for (int x = 0; x < w; x += 32)
					{
						seen++;
						if ((row[x * 4] | row[(x * 4) + 1] | row[(x * 4) + 2]) > 8)
						{
							lit++;
						}
					}
				}
				if (seen == 0 || lit * 100 < seen * NonBlackPercent)
				{
					why = FormattableString.Invariant($"dark: {lit} of {seen} samples");
					return null;
				}
				why = "";
				DesktopCapture done = shot;
				shot = null;
				return done;
			}
			finally
			{
				shot?.Dispose();
				if (shot == null && dib != IntPtr.Zero && bits == null)
				{
					DeleteObject(dib);
				}
				DeleteDC(mem);
				ReleaseDC(IntPtr.Zero, screen);
			}
		}

		internal void DrawBar(BarPixels bar) => DrawBarOver(_bits, Stride, Rect, bar);

		// false when the monitor is not inside the captured rect.
		internal bool WriteMonitor(string path, Rectangle monitor, out string average)
		{
			average = DefaultSolid;
			if (!Rect.Contains(monitor))
			{
				return false;
			}
			average = WriteCoverBmp(path, _bits, Stride, Rect, monitor);
			return true;
		}

		public void Dispose()
		{
			if (_dib != IntPtr.Zero)
			{
				DeleteObject(_dib);
			}
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct RECT
	{
		public int Left;

		public int Top;

		public int Right;

		public int Bottom;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct BITMAPINFOHEADER
	{
		public int biSize;

		public int biWidth;

		public int biHeight;

		public short biPlanes;

		public short biBitCount;

		public int biCompression;

		public int biSizeImage;

		public int biXPelsPerMeter;

		public int biYPelsPerMeter;

		public int biClrUsed;

		public int biClrImportant;
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint FindWindowW(string? cls, string? title);

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint hwnd, out RECT rect);

	[DllImport("user32.dll")]
	private static extern bool PrintWindow(nint hwnd, nint hdc, uint flags);

	[DllImport("user32.dll")]
	private static extern nint GetDC(nint hwnd);

	[DllImport("user32.dll")]
	private static extern int ReleaseDC(nint hwnd, nint hdc);

	[DllImport("gdi32.dll")]
	private static extern nint CreateCompatibleDC(nint hdc);

	[DllImport("gdi32.dll")]
	private static extern bool DeleteDC(nint hdc);

	[DllImport("gdi32.dll")]
	private static extern unsafe nint CreateDIBSection(nint hdc, ref BITMAPINFOHEADER info, uint usage, out byte* bits, nint section, uint offset);

	[DllImport("gdi32.dll")]
	private static extern nint SelectObject(nint hdc, nint obj);

	[DllImport("gdi32.dll")]
	private static extern bool DeleteObject(nint obj);
}

// When a pass runs. Pure, driven with the shell clock's milliseconds. The first look comes 25 s after the start, then one
// every 30 s. A change must hold for 5 s, and at most one rewrite per 5 minutes unless the monitors changed. When the desktop
// could not be captured it tries again in 10 minutes.
internal sealed class BootAssetSchedule
{
	internal const long FirstPassMs = 25000L;

	internal const long StampEveryMs = 30000L;

	internal const long SettleMs = 5000L;

	internal const long RewriteGapMs = 300000L;

	internal const long CaptureRetryMs = 600000L;

	private long _start = -1L;

	private long _nextLook;

	private string? _doneStamp;

	private string? _doneMonitors;

	private string? _candidate;

	private long _candidateAt;

	private long _lastPass = long.MinValue / 2;

	private long _retryAt = long.MaxValue;

	internal bool StampDue(long now)
	{
		if (_start < 0L)
		{
			_start = now;
			_nextLook = now + FirstPassMs;
		}
		return now >= _nextLook;
	}

	// What the files on disk already show (stamp from boot.cfg, "" when there are none).
	internal void SetDoneStamp(string stamp)
	{
		_doneStamp = stamp.Length > 0 ? stamp : null;
	}

	internal bool ShouldPass(long now, string stamp, string monitors)
	{
		_nextLook = now + StampEveryMs;
		if (stamp == _doneStamp && now < _retryAt)
		{
			_candidate = null;
			return false;
		}
		if (stamp == _doneStamp)
		{
			return true;    // the retry after a failed capture
		}
		if (stamp != _candidate)
		{
			_candidate = stamp;
			_candidateAt = now;
			_nextLook = now + SettleMs;
			return false;
		}
		if (now - _candidateAt < SettleMs)
		{
			_nextLook = _candidateAt + SettleMs;
			return false;
		}
		if (monitors != _doneMonitors && _doneMonitors != null)
		{
			return true;
		}
		if (now - _lastPass < RewriteGapMs)
		{
			_nextLook = _lastPass + RewriteGapMs;
			return false;
		}
		return true;
	}

	internal void PassDone(long now, string stamp, string monitors, bool complete)
	{
		_doneStamp = stamp;
		_doneMonitors = monitors;
		_candidate = null;
		_lastPass = now;
		_retryAt = complete ? long.MaxValue : now + CaptureRetryMs;
		_nextLook = now + StampEveryMs;
	}
}
