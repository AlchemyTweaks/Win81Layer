#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// --perfprobe <outDir> firstbar [--bars-first] [--pin-cache-dir <dir>]: how long a start takes to the first bar and to the first turn on which a
// bar can take a click. It runs inside OnStartup and in the same shape as the real start: the same constructors and pins, a
// primary bar in hardware and a second one as settings say, with the bars built before or after Start and the panes. The bars
// stay far off-screen and StartOn stays refused, so the things only the real shell does are not in these numbers: the app
// bar, the work area, the native bar, the tray host and the hooks. The BootTimeline block goes to firstbar-timeline.txt. The
// state folder is hashed after the measured part: at the start the hash would warm the disk and block the turn being timed.
// With --pin-cache-dir the pins come from that folder's pin-icons.bin when it fits this build, and a run without a fitting
// file writes one for the next run.
internal static partial class PerfProbeDiagnostics
{
	private static readonly List<TaskbarWindow> FirstBarBars = new List<TaskbarWindow>();

	private static int _firstBarRendered;

	private static StartScreen? _firstBarStart;

	private static void FirstBarSync(string[] args)
	{
		bool barsFirst = args.Contains("--bars-first");
		Report["barsFirst"] = barsFirst;
		int pinDir = Array.IndexOf(args, "--pin-cache-dir");
		if (pinDir >= 0 && pinDir + 1 < args.Length)
		{
			BootCover.TestAssetDir = args[pinDir + 1];
		}
		else
		{
			PinIconCache.Retire();
		}
		AppSettings s = UserLikeSettings(SettingsStore.Load());
		s.ProcessSoftwareRender = args.Contains("--software-render");
		SettingsStore.DiagnosticsOverride = s;
		App.ApplyProcessRenderMode(s);
		TaskbarWindow.ExternalClock = true;
		BootTimeline.Mark("probe sequence");
		if (barsFirst)
		{
			FirstBarMakeBars(s);
			FirstBarMakePanes();
		}
		else
		{
			FirstBarMakePanes();
			FirstBarMakeBars(s);
		}
		BootTimeline.Mark("OnStartup exit");
	}

	private static void FirstBarMakePanes()
	{
		StartScreen start = new StartScreen();
		_firstBarStart = start;
		BootTimeline.Mark("StartScreen ctor");
		SettingsPane settings = new SettingsPane();
		BootTimeline.Mark("SettingsPane ctor");
		SearchPane search = new SearchPane(() => start.Apps, delegate { }, () => start.WorkspaceNames(), delegate { });
		BootTimeline.Mark("SearchPane ctor");
		CharmListPane devices = new CharmListPane("Devices", "Desktop", () => new List<CharmListPane.Row>());
		CharmListPane share = new CharmListPane("Share", "Desktop", () => new List<CharmListPane.Row>());
		BootTimeline.Mark("CharmListPanes ctor");
		CharmsBar charms = new CharmsBar();
		BootTimeline.Mark("CharmsBar ctor");
		AppSwitcher switcher = new AppSwitcher();
		BootTimeline.Mark("AppSwitcher ctor");
		GC.KeepAlive(settings);
		GC.KeepAlive(search);
		GC.KeepAlive(devices);
		GC.KeepAlive(share);
		GC.KeepAlive(charms);
		GC.KeepAlive(switcher);
	}

	private static void FirstBarMakeBars(AppSettings s)
	{
		BootTimeline.Mark("Activate enter");
		for (int i = 0; i < 2; i++)
		{
			TaskbarWindow bar = new TaskbarWindow
			{
				Left = -4000.0 - i * 2200.0,
				Top = -4000.0,
				Width = 1920.0,
				Height = 48.0
			};
			NoActivate(bar);
			if (i > 0 && s.SecondaryMonitorSoftwareRender)
			{
				HwndTarget? target = HwndSource.FromHwnd(new WindowInteropHelper(bar).EnsureHandle())?.CompositionTarget;
				if (target != null)
				{
					target.RenderMode = RenderMode.SoftwareOnly;
				}
			}
			EventHandler? rendered = null;
			rendered = delegate
			{
				bar.ContentRendered -= rendered;
				BootTimeline.Mark("bar ContentRendered");
				_firstBarRendered++;
			};
			bar.ContentRendered += rendered;
			bar.Show();
			BootTimeline.Mark("bar after Show");
			FirstBarBars.Add(bar);
		}
		PinIconCache.Retire();
		BootTimeline.Mark("Activate exit", PinIconCache.Hits, PinIconCache.Misses);
	}

	// The primary bar as it stands, so the picture from the pin file and the real icons that replace it can be looked at.
	private static void FirstBarSavePicture(string name)
	{
		try
		{
			if (FirstBarBars.Count == 0)
			{
				return;
			}
			BootCover.BarPixels bar = FirstBarBars[0].RenderBarPixels(new System.Drawing.Rectangle(0, 0, 1920, 48));
			BitmapSource source = BitmapSource.Create(1920, 48, 96.0, 96.0, PixelFormats.Pbgra32, null, bar.Pbgra, 1920 * 4);
			PngBitmapEncoder png = new PngBitmapEncoder();
			png.Frames.Add(BitmapFrame.Create(source));
			using FileStream file = File.Create(Path.Combine(_outDir, name));
			png.Save(file);
		}
		catch (Exception ex)
		{
			Note("bar picture: " + ex.Message);
		}
	}

	private static async Task RunFirstBar()
	{
		Stopwatch wait = Stopwatch.StartNew();
		while (_firstBarRendered < FirstBarBars.Count && wait.ElapsedMilliseconds < 20000L)
		{
			await Delay(10);
		}
		long interactive = BootTimeline.UptimeMs;
		BootTimeline.Mark("interactive", _firstBarRendered);
		FirstBarSavePicture("firstbar-bar-at-first-click.png");
		// What the shell's bar does on the UI thread and this offscreen bar leaves out in a diagnostics mode: read only, warm.
		long audioStart = Stopwatch.GetTimestamp();
		IDisposable? audio = null;
		try
		{
			audio = AudioEndpointService.Shared.Subscribe(delegate { });
			BootTimeline.Mark("probe: audio subscribe", (long)Stopwatch.GetElapsedTime(audioStart).TotalMilliseconds);
			audioStart = Stopwatch.GetTimestamp();
			AudioEndpointService.Shared.GetVolume();
			BootTimeline.Mark("probe: audio first read", (long)Stopwatch.GetElapsedTime(audioStart).TotalMilliseconds);
		}
		catch (Exception ex)
		{
			Note("audio probe: " + ex.Message);
		}
		audio?.Dispose();
		bool loaded = false;
		StartScreen.AppsReloaded += delegate
		{
			loaded = true;
		};
		while (!loaded && (_firstBarStart?.AllApps?.Count ?? 0) == 0 && wait.ElapsedMilliseconds < 25000L)
		{
			await Delay(50);
		}
		await Delay(4000);
		BootTimeline.Mark("probe end");
		FirstBarSavePicture("firstbar-bar-at-end.png");
		Report["pinCacheHits"] = PinIconCache.Hits;
		Report["pinCacheMisses"] = PinIconCache.Misses;
		Report["pinIconSwaps"] = TaskbarWindow.QaPinIconSwaps;
		if (BootCover.TestAssetDir != null)
		{
			System.Threading.Thread writer = new System.Threading.Thread(delegate ()
			{
				try
				{
					PinIconCache.WriteIfChanged(TaskbarPins.Load());
				}
				catch (Exception ex)
				{
					Note("pin cache write: " + ex.Message);
				}
			});
			writer.Start();
			writer.Join(5000);
		}
		StringBuilder timeline = new StringBuilder();
		BootTimeline.TestSink = (string block) => timeline.Append(block);
		BootTimeline.SetRole("firstbar probe");
		BootTimeline.Flush(Report.TryGetValue("barsFirst", out object? v) && v is true ? "bars first" : "panes first");
		File.WriteAllText(Path.Combine(_outDir, "firstbar-timeline.txt"), timeline.ToString());
		Report["interactiveUptimeMs"] = interactive;
		Report["samples"] = new[] { Sample("end") };
		foreach (TaskbarWindow bar in FirstBarBars)
		{
			try
			{
				bar.Close();
			}
			catch
			{
			}
		}
		_stateBefore = HashState();
	}
}
