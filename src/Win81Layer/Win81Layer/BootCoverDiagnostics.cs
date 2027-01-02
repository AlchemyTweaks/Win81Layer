#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;

namespace Win81Layer;

// --bootcovertest <outDir> [--stub <path>]
//
// Offscreen QA of the boot cover. Read-only by construction: App sets ReadOnlyDiagnostics before this runs (settings and state
// writes throw, the logger is silent), the assets go to outDir\boot only (BootCover.TestAssetDir), the real ready event is never
// opened and the scheduled task is checked as text (schtasks is refused). The only processes it starts are Win81Boot.exe with
// its test flags: its own folder and event, a dry run or a rect far off every monitor (the stub refuses anything else), each
// one with its own deadline and ended by its pid. The bar it renders is an offscreen TaskbarWindow like the other suites'
// (no manager, no Activate, no native bar touched). Results: report.txt, result.json and cover-composite-N.png in outDir.
// Exits by itself: 0 pass, 1 fail, 2 bad arguments, 3 deadline.
internal static partial class BootCoverDiagnostics
{
	private const int HardDeadlineMs = 180000;

	private const string TestRect = "-30000,-30000,320,180";

	private const string BarTestClass = "Win81BootTestBar";

	private static readonly List<(string Name, bool Pass, string Detail)> Checks = new List<(string, bool, string)>();

	private static readonly List<string> Notes = new List<string>();

	private static readonly List<Process> Children = new List<Process>();

	private static string _outDir = "";

	private static string _stub = "";

	private static int _eventSerial;

	public static void Begin(System.Windows.Application app, string[] args)
	{
		app.ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;
		string? dir = ArgAfter(args, "--bootcovertest");
		if (string.IsNullOrEmpty(dir))
		{
			Environment.Exit(2);
			return;
		}
		_outDir = dir;
		Directory.CreateDirectory(_outDir);
		_stub = ArgAfter(args, "--stub") ?? FindStub() ?? "";
		BootCover.TestAssetDir = Path.Combine(_outDir, "boot");
		Thread deadline = new Thread(delegate ()
		{
			Thread.Sleep(HardDeadlineMs);
			Check("harness.deadline", false, "hard deadline reached");
			KillChildren();
			try { WriteResults(); } catch { }
			Environment.Exit(3);
		})
		{
			IsBackground = true,
			Name = "BootCoverTest.Deadline"
		};
		deadline.Start();
		app.Dispatcher.BeginInvoke((Action)delegate
		{
			Thread runner = new Thread(delegate ()
			{
				int code = 1;
				try
				{
					Run(app);
					code = Checks.Count > 0 && Checks.All(c => c.Pass) ? 0 : 1;
				}
				catch (Exception ex)
				{
					Check("harness.no-exception", false, ex.ToString());
				}
				finally
				{
					KillChildren();
					try { WriteResults(); } catch { }
				}
				app.Dispatcher.BeginInvoke((Action)(() => app.Shutdown(code)));
			})
			{
				IsBackground = true,
				Name = "BootCoverTest"
			};
			runner.Start();
		}, DispatcherPriority.Loaded);
	}

	private static string? ArgAfter(string[] args, string name)
	{
		int i = Array.IndexOf(args, name);
		return i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[i + 1] : null;
	}

	// Next to the exe, or the stub's own bin folder for the test copy (walk up to src\).
	private static string? FindStub()
	{
		string next = Path.Combine(AppContext.BaseDirectory, BootCover.StubFileName);
		if (File.Exists(next))
		{
			return next;
		}
		DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory);
		while (d != null)
		{
			string candidate = Path.Combine(d.FullName, "Win81Boot", "bin", BootCover.StubFileName);
			if (File.Exists(candidate))
			{
				return candidate;
			}
			d = d.Parent;
		}
		return null;
	}

	private static void Check(string name, bool pass, string detail = "")
	{
		lock (Checks)
		{
			Checks.Add((name, pass, detail));
		}
	}

	private static void Note(string line)
	{
		lock (Notes)
		{
			Notes.Add(line);
		}
	}

	private static void Run(System.Windows.Application app)
	{
		string[] state = StateFiles();
		string before = HashFiles(state);
		bool stubPresent = File.Exists(_stub);
		long stubBytes = stubPresent ? new FileInfo(_stub).Length : 0L;
		Check("stub-present", stubPresent, _stub);
		Note(FormattableString.Invariant($"stub {_stub}: {stubBytes} bytes ({stubBytes / 1024.0:0.0} KB)"));

		GateChecks();
		SignalChecks();
		ScheduleChecks();
		BmpChecks();
		PrintWindowCheck();
		TaskChecks();
		LogonRowChecks();
		TickChecks(app);
		Check("click-through-layer-is-not-fullscreen", TaskbarWindow.IsClickThrough(0x08280028) && !TaskbarWindow.IsClickThrough(0x00080008) && !TaskbarWindow.IsClickThrough(0x00000028) && !TaskbarWindow.IsClickThrough(0));
		Check("fullscreen-class", TaskbarWindow.NeverFullscreenClass(BootCover.CoverWindowClass) && TaskbarWindow.NeverFullscreenClass("Progman") && TaskbarWindow.NeverFullscreenClass("Windows.UI.Core.CoreWindow") && !TaskbarWindow.NeverFullscreenClass("Chrome_WidgetWin_1"), "the bar's class filter holds the cover class and not an ordinary app");
		PreloadTextCheck();
		WarmChecks();
		if (stubPresent)
		{
			StubChecks();
		}
		CompositeAndRoundTrip(app, stubPresent);
		StartChecks(app);

		string after = HashFiles(state);
		string realBoot = Path.Combine(AppContext.BaseDirectory, "boot");
		string stubBoot = stubPresent ? Path.Combine(Path.GetDirectoryName(_stub)!, "boot") : realBoot;
		Check("no-side-effects", !Directory.Exists(realBoot) && !Directory.Exists(stubBoot) && string.Equals(before, after, StringComparison.Ordinal) && RealSettingsWorld.WriteCount == 0, $"no boot folder next to the exe or the stub; {state.Length} state files unchanged={before == after}; real writes={RealSettingsWorld.WriteCount}");
		Check("no-stub-left", ChildrenAlive() == 0, "every stub this test started has exited");
	}

	// ---- BootReadyGate ------------------------------------------------------------------------------------------------

	private static void GateChecks()
	{
		BootReadyGate up = new BootReadyGate(2);
		bool waits = up.Evaluate(true, true, true, 100L) == null;
		up.BarRendered(0);
		up.BarRendered(0);
		bool oneIsNotTwo = up.Evaluate(true, true, true, 100L) == null;
		up.BarRendered(1);
		string? go = up.Evaluate(true, true, true, 150L);
		bool once = up.Evaluate(true, true, true, 200L) == null && up.Done;
		Check("gate-all-up", waits && oneIsNotTwo && go == "bars up" && once, $"waits={waits}, one bar twice is not two={oneIsNotTwo}, reason={go}, signals once={once}");

		BootReadyGate bars = new BootReadyGate(2);
		bars.BarRendered(0);
		bool barsWait = bars.Evaluate(true, true, true, 1999L) == null;
		string? barsGo = bars.Evaluate(true, true, true, 2000L);
		Check("gate-bars-timeout", barsWait && barsGo == "bars-timeout", $"1999 ms waits={barsWait}, 2000 ms={barsGo}");

		BootReadyGate native = new BootReadyGate(1);
		native.BarRendered(0);
		bool nativeWait = native.Evaluate(true, false, true, 100L) == null && native.Evaluate(true, false, true, 2999L) == null;
		string? nativeGo = native.Evaluate(true, false, true, 3000L);
		Check("gate-native-timeout", nativeWait && nativeGo == "native-not-confirmed", $"Explorer's bar still visible: 2999 ms waits={nativeWait}, 3000 ms={nativeGo}");

		BootReadyGate noExplorer = new BootReadyGate(1);
		noExplorer.BarRendered(0);
		bool notHidden = noExplorer.Evaluate(false, true, false, 100L) == null;
		bool stillWaits = noExplorer.Evaluate(false, false, false, 5999L) == null;
		string? noExplorerGo = noExplorer.Evaluate(false, false, false, 6000L);
		Check("gate-no-explorer", notHidden && stillWaits && noExplorerGo == "native-not-confirmed", $"no Explorer yet is not hidden={notHidden}, 5999 ms waits={stillWaits}, 6000 ms={noExplorerGo}");

		string? none = new BootReadyGate(0).Evaluate(false, false, false, 0L);
		Check("gate-no-bars", none == "no bars", $"reason={none}");

		// A bar Explorer has created and not shown yet looks hidden too.
		BootReadyGate unshown = new BootReadyGate(1);
		unshown.BarRendered(0);
		bool unshownWaits = unshown.Evaluate(true, true, false, 100L) == null && unshown.Evaluate(true, true, false, 1599L) == null;
		string? unshownGo = unshown.Evaluate(true, true, false, 1600L);
		Check("gate-unshown-bar-waits", unshownWaits && unshownGo == "bars up", $"found at 100 ms, never seen visible: 1599 ms waits={unshownWaits}, 1600 ms={unshownGo}");

		BootReadyGate shown = new BootReadyGate(1);
		shown.BarRendered(0);
		string? shownGo = shown.Evaluate(true, true, true, 100L);
		Check("gate-shown-bar-at-once", shownGo == "bars up", $"seen visible and now hidden: the first look={shownGo}");

		// A tray found late still has its first show waited out: the settle counts from when it was found, not from the first look.
		BootReadyGate lateFound = new BootReadyGate(1);
		lateFound.BarRendered(0);
		bool lateWaits = lateFound.Evaluate(true, true, false, 3100L) == null && lateFound.Evaluate(true, true, false, 4599L) == null;
		string? lateGo = lateFound.Evaluate(true, true, false, 4600L);
		Check("gate-late-tray-settles", lateWaits && lateGo == "bars up", $"found at 3100 ms, never seen visible: 4599 ms waits={lateWaits}, 4600 ms={lateGo}");

		// Two monitors: the primary seen visible says nothing about a secondary bar Explorer has not created or shown yet.
		BootReadyGate second = new BootReadyGate(2, 1);
		second.BarRendered(0);
		second.BarRendered(1);
		bool secondMissing = second.Evaluate(true, true, true, 100L, 0) == null;
		bool secondJustFound = second.Evaluate(true, true, false, 500L, 1) == null && second.Evaluate(true, true, false, 1999L, 1) == null;
		string? secondGo = second.Evaluate(true, true, false, 2000L, 1);
		Check("gate-secondary-waits", secondMissing && secondJustFound && secondGo == "bars up", $"primary seen, no secondary yet waits={secondMissing}; secondary found at 500 ms and unshown waits to 1999 ms={secondJustFound}, 2000 ms={secondGo}");

		BootReadyGate bothSeen = new BootReadyGate(2, 1);
		bothSeen.BarRendered(0);
		bothSeen.BarRendered(1);
		string? bothGo = bothSeen.Evaluate(true, true, true, 100L, 1);
		Check("gate-both-seen-at-once", bothGo == "bars up", $"both already up before the shell and now hidden: the first look={bothGo}");

		BootReadyGate neverComes = new BootReadyGate(2, 1);
		neverComes.BarRendered(0);
		neverComes.BarRendered(1);
		bool neverWaits = neverComes.Evaluate(true, true, true, 100L, 0) == null && neverComes.Evaluate(true, true, true, 2999L, 0) == null;
		string? neverGo = neverComes.Evaluate(true, true, true, 3000L, 0);
		Check("gate-secondary-never-comes", neverWaits && neverGo == "native-not-confirmed", $"expected secondary never created: 2999 ms waits={neverWaits}, 3000 ms={neverGo}");
	}

	// ---- SignalReady --------------------------------------------------------------------------------------------------

	private static void SignalChecks()
	{
		BootCover.ReadyEventNameOverride = null;
		BootCover.SignalReady("test");
		bool noop = !BootCover.Signalled;
		Check("signal-guard", noop, "with no test event the call is a no-op under read-only: the real event is never opened");

		string name = NewEventName();
		using (EventWaitHandle own = new EventWaitHandle(false, EventResetMode.ManualReset, name))
		{
			BootCover.ReadyEventNameOverride = name;
			BootCover.SignalReady("test");
			BootCover.SignalReady("twice");
			bool set = own.WaitOne(0);
			Check("signal-test-event", set && BootCover.Signalled, $"its own event signalled={set}, second call harmless");
			BootCover.QaResetSignal();
			own.Reset();
			BootCover.IdleFallback();
			bool fallback = own.WaitOne(0);
			Check("signal-idle-fallback", fallback, $"with no gate running the idle fallback signals={fallback}");
			BootCover.QaResetSignal();
			own.Reset();
			// A shell has come up: the stub's count goes, off the UI thread and only in the test's own folder.
			string keepDir = BootCover.TestAssetDir ?? "";
			string strikes = Path.Combine(_outDir, "signal-timeouts");
			Directory.CreateDirectory(strikes);
			string timeouts = Path.Combine(strikes, BootCover.TimeoutsFileName);
			File.WriteAllText(timeouts, "1");
			BootCover.TestAssetDir = strikes;
			BootCover.SignalReady("test");
			Stopwatch cleared = Stopwatch.StartNew();
			while (File.Exists(timeouts) && cleared.ElapsedMilliseconds < 3000L)
			{
				Thread.Sleep(10);
			}
			Check("signal-clears-count", !File.Exists(timeouts), $"the timeouts file gone {cleared.ElapsedMilliseconds} ms after the signal");
			// The supervisor's stand-down ends the cover because no shell is coming: the count stays.
			BootCover.QaResetSignal();
			own.Reset();
			// (The signals above clear on threads of their own, on a busy PC maybe only now: not before the last one is through.)
			for (int i = 0; i < 10; i++)
			{
				File.WriteAllText(timeouts, "1");
				Thread.Sleep(300);
				if (File.Exists(timeouts))
				{
					break;
				}
			}
			BootCover.SignalReady("test stand-down", shellUp: false);
			bool standDownSet = own.WaitOne(0);
			Thread.Sleep(300);
			bool countKept = File.Exists(timeouts);
			Check("signal-stand-down-keeps-count", standDownSet && countKept, $"event signalled={standDownSet}, the timeouts file kept={countKept}");
			try
			{
				File.Delete(timeouts);
			}
			catch
			{
			}
			BootCover.TestAssetDir = keepDir.Length > 0 ? keepDir : null;
			BootCover.QaResetSignal();
			BootCover.ReadyEventNameOverride = null;
		}
		bool hidden = AppBar.NativeBarsHidden(out bool primary);
		Note($"AppBar.NativeBarsHidden (read-only) now: hidden={hidden}, Explorer's bar found={primary}");
	}

	// ---- BootAssetSchedule --------------------------------------------------------------------------------------------

	private static void ScheduleChecks()
	{
		BootAssetSchedule s = new BootAssetSchedule();
		const long t0 = 1000L;
		bool first = !s.StampDue(t0) && !s.StampDue(t0 + 24999L) && s.StampDue(t0 + 25000L);
		long t = t0 + 25000L;
		bool settle1 = !s.ShouldPass(t, "a", "m");
		bool settle2 = !s.StampDue(t + 4999L) && s.StampDue(t + 5000L);
		bool go = s.ShouldPass(t + 5000L, "a", "m");
		s.PassDone(t + 5000L, "a", "m", complete: true);
		Check("schedule-first", first && settle1 && settle2 && go, $"first look at 25 s={first}; a change must hold 5 s={settle1 && settle2}; then a pass={go}");

		long next = t + 5000L + BootAssetSchedule.StampEveryMs;
		bool quiet = s.StampDue(next) && !s.ShouldPass(next, "a", "m");
		bool changed = !s.ShouldPass(next + 30000L, "b", "m");
		bool gapHolds = !s.ShouldPass(next + 35000L, "b", "m");
		bool afterGap = s.ShouldPass(t + 5000L + BootAssetSchedule.RewriteGapMs, "b", "m");
		Check("schedule-rate", quiet && changed && gapHolds && afterGap, $"unchanged does nothing={quiet}; a change waits for the 5 minute gap={changed && gapHolds}; then passes={afterGap}");

		BootAssetSchedule m = new BootAssetSchedule();
		m.PassDone(0L, "a", "m1", complete: true);
		bool seen = !m.ShouldPass(1000L, "b", "m2");
		bool monitors = m.ShouldPass(6000L, "b", "m2");
		Check("schedule-monitors", seen && monitors, $"changed monitors skip the 5 minute gap after the 5 s hold={seen && monitors}");

		BootAssetSchedule r = new BootAssetSchedule();
		r.PassDone(0L, "a", "m", complete: false);
		bool noRetryYet = !r.ShouldPass(BootAssetSchedule.CaptureRetryMs - 1L, "a", "m");
		bool retry = r.ShouldPass(BootAssetSchedule.CaptureRetryMs, "a", "m");
		Check("schedule-retry", noRetryYet && retry, $"a failed capture tries again in 10 minutes={noRetryYet && retry}");

		BootAssetSchedule d = new BootAssetSchedule();
		d.SetDoneStamp("a");
		bool skipped = !d.ShouldPass(0L, "a", "m");
		Check("schedule-disk-stamp", skipped, $"what boot.cfg already shows is not rewritten after a restart={skipped}");
	}

	// ---- BMP and composite on a fixture -------------------------------------------------------------------------------

	private static unsafe void BmpChecks()
	{
		string dir = Path.Combine(_outDir, "fixture");
		Directory.CreateDirectory(dir);
		// A desktop of (10,20,30), image at (1000,100), and a 64x8 bar along its bottom: left half opaque, right half 50% glass.
		const int w = 64, h = 32;
		Rectangle image = new Rectangle(1000, 100, w, h);
		byte[] desktop = new byte[w * h * 4];
		for (int i = 0; i < desktop.Length; i += 4)
		{
			desktop[i] = 10;
			desktop[i + 1] = 20;
			desktop[i + 2] = 30;
			desktop[i + 3] = 0;
		}
		byte[] bar = new byte[w * 8 * 4];
		for (int y = 0; y < 8; y++)
		{
			for (int x = 0; x < w; x++)
			{
				int i = (y * w + x) * 4;
				if (x < 32)
				{
					bar[i] = 200;
					bar[i + 1] = 100;
					bar[i + 2] = 50;
					bar[i + 3] = 255;
				}
				else
				{
					bar[i] = 60;
					bar[i + 1] = 50;
					bar[i + 2] = 40;
					bar[i + 3] = 128;
				}
			}
		}
		// The "clock": bright pixels at x 12..20, y 2..6, in the opaque half; blanking must take the background from x = 11.
		for (int y = 2; y < 6; y++)
		{
			for (int x = 12; x < 20; x++)
			{
				int i = (y * w + x) * 4;
				bar[i] = bar[i + 1] = bar[i + 2] = 255;
			}
		}
		BootCover.BlankRect(bar, w, 8, new Rectangle(12, 2, 8, 4), vertical: false);
		bool blanked = true;
		for (int y = 2; y < 6; y++)
		{
			for (int x = 12; x < 20; x++)
			{
				int i = (y * w + x) * 4;
				blanked &= bar[i] == 200 && bar[i + 1] == 100 && bar[i + 2] == 50 && bar[i + 3] == 255;
			}
		}
		Check("bmp-clock-blanked", blanked, "the clock rect holds the bar's own background and no stale digit");

		string path = Path.Combine(dir, "cover-fixture.bmp");
		string average;
		fixed (byte* px = desktop)
		{
			BootCover.DrawBarOver(px, w * 4, image, new BootCover.BarPixels(new Rectangle(1000, 100 + h - 8, w, 8), bar));
			// the bottom-right pixel: 60 + 10 * 127 / 255 = 64, 50 + 20 * 127 / 255 = 59, 40 + 30 * 127 / 255 = 54
			int glass = ((h - 1) * w + w - 1) * 4;
			int solid = ((h - 1) * w) * 4;
			int above = ((h - 9) * w + w - 1) * 4;
			bool composite = px[glass] == 64 && px[glass + 1] == 59 && px[glass + 2] == 54 && px[solid] == 200 && px[solid + 1] == 100 && px[solid + 2] == 50 && px[above] == 10 && px[above + 1] == 20 && px[above + 2] == 30;
			Check("bmp-composite", composite, $"glass pixel {px[glass]},{px[glass + 1]},{px[glass + 2]} (64,59,54); opaque {px[solid]},{px[solid + 1]},{px[solid + 2]}; desktop above the bar untouched");
			average = BootCover.WriteCoverBmp(path, px, w * 4, image, image);
			string crop = Path.Combine(dir, "cover-crop.bmp");
			BootCover.WriteCoverBmp(crop, px, w * 4, image, new Rectangle(1016, 100, 32, 32));
			byte[] c = File.ReadAllBytes(crop);
			Check("bmp-crop", c.Length == BootCover.BmpBytes(32, 32) && BitConverter.ToInt32(c, 18) == 32 && BitConverter.ToInt32(c, 22) == -32, $"a monitor's crop of the virtual-screen capture: {c.Length} bytes");
		}
		byte[] file = File.ReadAllBytes(path);
		bool magic = file.Length > 54 && file[0] == (byte)'B' && file[1] == (byte)'M' && BitConverter.ToUInt32(file, 10) == 54u && BitConverter.ToInt32(file, 14) == 40;
		bool size = file.Length == BootCover.BmpBytes(w, h) && BitConverter.ToUInt32(file, 2) == (uint)file.Length;
		bool shape = BitConverter.ToInt32(file, 18) == w && BitConverter.ToInt32(file, 22) == -h && BitConverter.ToInt16(file, 28) == 32 && BitConverter.ToInt32(file, 30) == 0;
		bool alpha = true;
		for (int i = 54 + 3; i < file.Length; i += 4)
		{
			alpha &= file[i] == 255;
		}
		bool noTmp = !File.Exists(path + ".tmp");
		bool averageOk = average.Length == 6 && average.All(Uri.IsHexDigit);
		Check("bmp-writer", magic && size && shape && alpha && noTmp && averageOk, $"magic+offset={magic}, exact bytes={size}, top-down 32 bpp={shape}, alpha 255 everywhere={alpha}, written atomically={noTmp}, average {average}");
	}

	// ---- PrintWindow, read-only ---------------------------------------------------------------------------------------

	private static void PrintWindowCheck()
	{
		nint progman = FindWindowW("Progman", null);
		GetWindowRect(progman, out RECT r);
		using BootCover.DesktopCapture? shot = BootCover.DesktopCapture.Take(out string why);
		bool ok = shot != null && shot.Rect.Width == r.Right - r.Left && shot.Rect.Height == r.Bottom - r.Top;
		Check("printwindow", ok, shot != null ? FormattableString.Invariant($"{shot.Rect.Width}x{shot.Rect.Height} in {shot.CaptureMs} ms, non-black") : "no picture: " + why);
		if (shot != null)
		{
			Note(FormattableString.Invariant($"PrintWindow(Progman): {shot.CaptureMs} ms"));
		}
	}

	// ---- The scheduled task, as text ----------------------------------------------------------------------------------

	private static void TaskChecks()
	{
		string xml = BootCoverTask.BuildXml("PC\\A&B", "C:\\Launcher Folder");
		bool parsed = false;
		string detail = "";
		try
		{
			XDocument doc = XDocument.Parse(xml);
			string? V(string local) => doc.Descendants().FirstOrDefault(e => e.Name.LocalName == local)?.Value;
			bool has(string local) => doc.Descendants().Any(e => e.Name.LocalName == local);
			parsed = has("LogonTrigger") && !has("BootTrigger") && !has("Delay") && !has("Arguments")
				&& V("RunLevel") == "LeastPrivilege" && V("LogonType") == "InteractiveToken" && V("Priority") == "2" && V("ExecutionTimeLimit") == "PT2M"
				&& V("StartWhenAvailable") == "false" && V("MultipleInstancesPolicy") == "IgnoreNew" && V("DisallowStartIfOnBatteries") == "false"
				&& V("Command") == "C:\\Launcher Folder\\Win81Boot.exe" && V("WorkingDirectory") == "C:\\Launcher Folder" && V("UserId") == "PC\\A&B"
				&& V("Description")!.Contains(BootCoverTask.TaskSchemaMarker, StringComparison.Ordinal);
			detail = $"logon trigger only, LeastPrivilege, InteractiveToken, priority 2, PT2M, command {V("Command")}";
		}
		catch (Exception ex)
		{
			detail = ex.Message;
		}
		Check("task-xml", parsed, detail);
		bool canonical = BootCoverTask.IsCanonicalXml(xml, "C:\\Launcher Folder\\Win81Boot.exe");
		bool notBoot = !BootCoverTask.IsCanonicalXml(xml.Replace("<LogonTrigger>", "<BootTrigger><Enabled>true</Enabled></BootTrigger><LogonTrigger>", StringComparison.Ordinal), "C:\\Launcher Folder\\Win81Boot.exe");
		bool notElevated = !BootCoverTask.IsCanonicalXml(xml.Replace("LeastPrivilege", "HighestAvailable", StringComparison.Ordinal), "C:\\Launcher Folder\\Win81Boot.exe");
		Check("task-canonical", canonical && notBoot && notElevated, $"its own XML is canonical={canonical}; one with a boot trigger is not={notBoot}; an elevated one is not={notElevated}");

		bool syncThrows = false, worldThrows = false;
		int refusals0 = SettingsGuard.Refusals;
		try
		{
			BootCoverTask.Sync();
		}
		catch (InvalidOperationException)
		{
			syncThrows = true;
		}
		try
		{
			RealSettingsWorld.Instance.SetBootCover(true);
		}
		catch (InvalidOperationException)
		{
			worldThrows = true;
		}
		bool counted = SettingsGuard.Refusals == refusals0 + 2;
		Check("task-guard", syncThrows && worldThrows && counted && RealSettingsWorld.WriteCount == 0, $"BootCoverTask.Sync refused={syncThrows}; the real world's setter refused={worldThrows}; refusals rose by 2={counted}; schtasks never started");
	}

	// ---- "Start at sign-in": with the logon task gone no shell comes, so the cover goes in the same step -------------------

	private static void LogonRowChecks()
	{
		string? keep = BootCover.TestAssetDir;
		AppSettings? keepOver = SettingsStore.DiagnosticsOverride;
		string dir = Path.Combine(_outDir, "boot-logon");
		Directory.CreateDirectory(dir);
		string cfg = Path.Combine(dir, "boot.cfg");
		File.WriteAllText(cfg, BaseCfg, new UTF8Encoding(false));
		AppSettings settings = new AppSettings
		{
			BootCover = true,
			TaskbarEnabled = true,
			RunFirstTask = false
		};
		BootCover.TestAssetDir = dir;
		SettingsStore.DiagnosticsOverride = settings;
		try
		{
			BootCover.CoverFollowsSettings();
			bool off = File.ReadAllText(cfg).Contains("enabled=0", StringComparison.Ordinal);
			int code = -1;
			bool saw = false;
			if (off && File.Exists(_stub))
			{
				code = RunNoWindow(StartStub(dir, NewEventName(), "--test-rect", TestRect), 5000, out saw);
			}
			Check("logon-off-disarms", off && (code == 10 || !File.Exists(_stub)) && !saw, $"boot.cfg says enabled=0 at once={off}; the stub then: exit {code}, window seen={saw}; the task's refusal under read-only does not stop it");
			settings.RunFirstTask = true;
			BootCover.CoverFollowsSettings();
			bool on = File.ReadAllText(cfg).Contains("enabled=1", StringComparison.Ordinal);
			Check("logon-on-arms", on, $"turned on again: enabled=1={on}");
			File.WriteAllText(cfg, BaseCfg, new UTF8Encoding(false));
		}
		finally
		{
			BootCover.TestAssetDir = keep;
			SettingsStore.DiagnosticsOverride = keepOver;
		}
	}

	// ---- The maintenance tick, with a fake clock and settings: when a pass runs, and what a disabled cover leaves ------------

	private static void TickChecks(System.Windows.Application app)
	{
		string? keep = BootCover.TestAssetDir;
		AppSettings? keepOver = SettingsStore.DiagnosticsOverride;
		string dir = Path.Combine(_outDir, "boot-tick");
		BootCover.TestAssetDir = dir;
		AppSettings settings = new AppSettings
		{
			BootCover = true,
			TaskbarEnabled = true,
			RunFirstTask = true
		};
		SettingsStore.DiagnosticsOverride = settings;
		try
		{
			void Tick(long now, long idle = 5000L, bool asleep = false, bool surface = false)
			{
				app.Dispatcher.Invoke(() => BootCover.Tick(now, idle, asleep, () => surface, null));
			}
			void WaitPass()
			{
				Stopwatch sw = Stopwatch.StartNew();
				while (BootCover.QaPassRunning && sw.ElapsedMilliseconds < 10000L)
				{
					Thread.Sleep(20);
				}
			}
			string cfgPath = Path.Combine(dir, "boot.cfg");
			const long t0 = 1000L;
			Tick(t0);
			Tick(t0 + 24000L);
			bool tooEarly = !File.Exists(cfgPath) && !BootCover.QaPassRunning;
			Tick(t0 + 25000L);    // reads the stamp on disk, off this thread
			Stopwatch known = Stopwatch.StartNew();
			while (!BootCover.QaDiskStampKnown && known.ElapsedMilliseconds < 3000L)
			{
				Thread.Sleep(10);
			}
			Tick(t0 + 25000L, idle: 500L);
			Tick(t0 + 25000L, surface: true);
			Tick(t0 + 25000L, asleep: true);
			bool held = !BootCover.QaPassRunning && !File.Exists(cfgPath);
			Tick(t0 + 25000L);    // the stamp is new: it must hold for 5 s
			Tick(t0 + 30000L);
			bool started = BootCover.QaPassRunning;
			WaitPass();
			string cfg = File.Exists(cfgPath) ? File.ReadAllText(cfgPath) : "";
			bool wrote = started && cfg.Contains("enabled=1", StringComparison.Ordinal) && Directory.GetFiles(dir, "cover-*.bmp").Length > 0 && File.Exists(Path.Combine(dir, "preload.txt"));
			DateTime written = File.Exists(cfgPath) ? File.GetLastWriteTimeUtc(cfgPath) : default;
			Tick(t0 + 60000L);
			WaitPass();
			bool unchanged = File.Exists(cfgPath) && File.GetLastWriteTimeUtc(cfgPath) == written;
			Check("tick-pass", tooEarly && held && wrote && unchanged, $"nothing before 25 s={tooEarly}; waits for idle input, no surface, awake={held}; the pass writes cfg, pictures and list={wrote}; unchanged stamp does nothing={unchanged}");

			settings.BootCover = false;
			long later = t0 + 30000L + BootAssetSchedule.RewriteGapMs;
			Tick(later);
			Tick(later + 30000L);
			Tick(later + 60000L);
			WaitPass();
			string off = File.Exists(cfgPath) ? File.ReadAllText(cfgPath) : "";
			bool disabled = off.Contains("enabled=0", StringComparison.Ordinal) && Directory.GetFiles(dir, "cover-*").Length == 0;
			Check("tick-disabled", disabled, $"setting off: boot.cfg says enabled=0 and no picture of the desktop stays behind={disabled}");
		}
		finally
		{
			BootCover.TestAssetDir = keep;
			SettingsStore.DiagnosticsOverride = keepOver;
		}
	}

	// ---- preload.txt --------------------------------------------------------------------------------------------------

	private static void PreloadTextCheck()
	{
		string text = BootCover.BuildPreloadText("# 1-2", "C:\\missing folder\\", new[] { "C:\\missing folder\\a.dll" }, new[] { "C:\\Windows\\System32\\b.dll" });
		string[] lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
		bool order = lines[0] == "# 1-2" && Array.IndexOf(lines, "i|C:\\missing folder\\a.dll") > 0 && Array.IndexOf(lines, "i|C:\\missing folder\\a.dll") < Array.IndexOf(lines, "i|C:\\Windows\\System32\\b.dll");
		Check("preload-text", order, $"{lines.Length} lines; header first, launcher folder before System32");
	}

	// ---- The files read while Windows starts ---------------------------------------------------------------------------

	private static void WarmChecks()
	{
		string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
		string[] extra = BootCover.WarmLines(windows, new[] { windows + "WinSxS\\x\\c.dll" }).Split('\n', StringSplitOptions.RemoveEmptyEntries);
		bool own = extra[0] == "wi|" + windows + "WinSxS\\x\\c.dll" && extra.Skip(1).All(l => (l.StartsWith("wf|", StringComparison.Ordinal) || l.StartsWith("wi|", StringComparison.Ordinal)) && File.Exists(l.Substring(3)));
		Check("warm-lines", own && extra.Length > 10, $"{extra.Length} lines only the early reader takes (the stub knows i| and f| alone); every data file exists");

		string dir = Path.Combine(_outDir, "warm", "boot");
		Directory.CreateDirectory(dir);
		string log = Path.Combine(dir, WarmStart.LogName);
		File.Delete(log);
		string list = Path.Combine(dir, "preload.txt");
		File.Delete(list);
		int none = WarmStart.Run(dir);
		string here = AppContext.BaseDirectory;
		File.WriteAllText(list, "# 1\ni|" + here + "Win81Layer.dll\nf|" + here + "Win81Layer.deps.json\nwi|" + here + "Win81Layer.dll\nwf|" + windows + "Fonts\\segoeui.ttf\nwi|" + here + "no such file.dll\nx|" + here + "hostfxr.dll\n", new UTF8Encoding(false));
		File.WriteAllText(Path.Combine(dir, "cover-0.bmp"), "picture");
		Stopwatch sw = Stopwatch.StartNew();
		int done = WarmStart.Run(dir);
		string[] said = File.Exists(log) ? File.ReadAllLines(log) : Array.Empty<string>();
		// Win81Layer.dll once, deps.json, the font, the missing one, preload.txt and the picture; the unknown kind of line is not taken.
		bool counted = said.Length > 1 && said[1].StartsWith("5 of 6 files", StringComparison.Ordinal);
		Check("warm-reads", none == WarmStart.NoList && done == WarmStart.Done && counted, $"no list gives {none}; with one: exit {done} in {sw.ElapsedMilliseconds} ms, \"{(said.Length > 1 ? said[1] : "no log")}\"");
		bool unlocked = true;
		try
		{
			using FileStream f = new FileStream(list, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
		}
		catch (IOException)
		{
			unlocked = false;
		}
		Check("warm-lets-go", unlocked, "nothing stays open behind it");
		WarmPartsChecks(windows);

		string xml = WarmTask.BuildXml("PC\\A&B", "C:\\Launcher Folder\\Win81Layer.exe");
		XDocument doc = XDocument.Parse(xml);
		string? V(string local) => doc.Descendants().FirstOrDefault(e => e.Name.LocalName == local)?.Value;
		bool has(string local) => doc.Descendants().Any(e => e.Name.LocalName == local);
		bool shape = has("BootTrigger") && !has("LogonTrigger") && V("LogonType") == "S4U" && V("RunLevel") == "LeastPrivilege" && V("ExecutionTimeLimit") == "PT1M" && V("Priority") == "4"
			&& V("Command") == "C:\\Launcher Folder\\Win81Layer.exe" && V("Arguments") == "--warm --bootcovertest" && V("UserId") == "PC\\A&B";
		bool canonical = WarmTask.IsCanonicalXml(xml, "C:\\Launcher Folder\\Win81Layer.exe");
		bool elevated = WarmTask.IsCanonicalXml(xml.Replace("LeastPrivilege", "HighestAvailable", StringComparison.Ordinal), "C:\\Launcher Folder\\Win81Layer.exe");
		bool elsewhere = WarmTask.IsCanonicalXml(xml, "C:\\Other\\Win81Layer.exe");
		Check("warm-task-xml", shape && canonical && !elevated && !elsewhere, $"boot trigger, S4U, least rights, one minute; canonical={canonical}, elevated={elevated}, another folder={elsewhere}");
		// What an older build makes of the task's arguments: its test switch with no folder, which exits with 2 before anything else.
		bool harmless = ArgAfter(WarmTask.Arguments.Split(' '), "--bootcovertest") == null;
		bool refused = false;
		try
		{
			WarmTask.Sync(true);
		}
		catch (InvalidOperationException)
		{
			refused = true;
		}
		Check("warm-task-guard", harmless && refused, $"an older build exits at once={harmless}; registering refused in a test={refused}");
	}

	// Of a program file both kinds of contents, of a folder's large file only the start, no logs, and a subfolder only when asked.
	private static void WarmPartsChecks(string windows)
	{
		string dir = Path.Combine(_outDir, "warm", "parts"), own = Path.Combine(_outDir, "warm", "own"), deep = Path.Combine(own, "deeper");
		Directory.CreateDirectory(dir);
		Directory.CreateDirectory(deep);
		File.WriteAllBytes(Path.Combine(own, "large.png"), new byte[3 * 1024 * 1024]);
		File.WriteAllText(Path.Combine(own, "small.json"), new string('a', 5 * 1024));
		File.WriteAllText(Path.Combine(own, "log.txt"), "no");
		File.WriteAllText(Path.Combine(own, "some.log"), "no");
		File.WriteAllText(Path.Combine(deep, "below.txt"), new string('b', 2 * 1024));
		string log = Path.Combine(dir, WarmStart.LogName);
		string Said(string lines)
		{
			File.Delete(log);
			File.WriteAllText(Path.Combine(dir, "preload.txt"), lines, new UTF8Encoding(false));
			WarmStart.Run(dir);
			return string.Join(" ", File.ReadAllLines(log).Skip(1).Select(l => l.Trim()));
		}
		string font = "wf|" + windows + "Fonts\\segoeui.ttf\n";   // the list needs one plain line
		string flat = Said(font + "wo|" + own + "\nwo|" + own + "\\not there\n"), tree = Said(font + "wd|" + own + "\n");
		// The font, preload.txt itself, and the folder's two (or three).
		bool folders = flat.StartsWith("4 of 4 files", StringComparison.Ordinal) && flat.Contains("large.png 64 KB", StringComparison.Ordinal) && flat.Contains("small.json 5 KB", StringComparison.Ordinal)
			&& tree.StartsWith("5 of 5 files", StringComparison.Ordinal) && tree.Contains("below.txt 2 KB", StringComparison.Ordinal) && !tree.Contains(".log", StringComparison.Ordinal);
		Check("warm-folders", folders, flat + " | " + tree);
		string dll = AppContext.BaseDirectory + "Win81Layer.dll";
		long image = ImageBytes(dll), file = new FileInfo(dll).Length;
		string both = Said("i|" + dll + "\n");
		long want = (image + (file > 1024 * 1024 ? 64 * 1024 + 512 * 1024 : file)) / 1024L;
		Check("warm-both-kinds", both.Contains("Win81Layer.dll " + want + " KB", StringComparison.Ordinal), $"as mapped {image / 1024L} KB and as plain contents, {want} KB in all: {both}");
		string[] lines = BootCover.WarmFolders(AppContext.BaseDirectory, own, windows).Split('\n', StringSplitOptions.RemoveEmptyEntries);
		bool there = lines.Length > 2 && lines[0] == "wo|" + own && lines.All(l => l[0] == 'w' && l[2] == '|' && (Directory.Exists(l.Substring(3)) || File.Exists(l.Substring(3))));
		Check("warm-folder-lines", there, $"{lines.Length} lines, every one exists and none is for the stub");

		// The file that follows what was asked last.
		string asked = Path.Combine(own, "asked.txt");
		File.WriteAllText(asked, "old");
		string failed = "";
		AskedFile a = new AskedFile(asked, what => failed = what);
		bool reads = a.Text() == "old";
		for (int i = 0; i < 200; i++)
		{
			a.Set(i % 2 == 0 ? null : "n" + i, wait: false);
		}
		a.Set("last", wait: false);
		bool atOnce = a.Text() == "last";
		bool landed = SpinWait.SpinUntil(() => File.Exists(asked) && Same(asked, "last"), 3000);
		a.Set("again", wait: false);
		a.Set(null, wait: true);
		bool gone = !File.Exists(asked) && a.Text() == null;
		Thread.Sleep(120);
		bool stays = !File.Exists(asked) && !File.Exists(asked + ".tmp");
		// Somebody holds the file while it is to be replaced, and lets go a little later.
		File.WriteAllText(asked, "held");
		bool held;
		using (new FileStream(asked, FileMode.Open, FileAccess.Read, FileShare.Read))
		{
			a.Set("after", wait: false);
			Thread.Sleep(100);
			held = Same(asked, "held");
		}
		bool after = SpinWait.SpinUntil(() => { Thread.Sleep(15); return Same(asked, "after"); }, 3000);
		Check("asked-file-held", held && after && failed.Length == 0, $"untouched while held={held}, replaced afterwards={after}{(failed.Length > 0 ? ", " + failed : "")}");
		Check("asked-file", reads && atOnce && landed && gone && stays && failed.Length == 0, $"read={reads}, told at once={atOnce}, the last one is written={landed}, taken away before it returns={gone}, and stays away={stays}{(failed.Length > 0 ? ", " + failed : "")}");
	}

	private static bool Same(string path, string text)
	{
		try
		{
			return File.ReadAllText(path) == text;
		}
		catch (IOException)
		{
			return false;   // being replaced just now
		}
	}

	// SizeOfImage from the file's own header.
	private static long ImageBytes(string path)
	{
		using BinaryReader r = new BinaryReader(File.OpenRead(path));
		r.BaseStream.Position = 0x3C;
		int header = r.ReadInt32();
		r.BaseStream.Position = header + 0x50;
		return r.ReadUInt32();
	}

	// ---- The real stub, off-screen only -------------------------------------------------------------------------------

	private static string CaseDir(string name, string? cfg, string? preload = null)
	{
		string dir = Path.Combine(_outDir, "stub", name);
		if (Directory.Exists(dir))
		{
			Directory.Delete(dir, recursive: true);
		}
		Directory.CreateDirectory(dir);
		if (cfg != null)
		{
			File.WriteAllText(Path.Combine(dir, "boot.cfg"), cfg, new UTF8Encoding(false));
		}
		if (preload != null)
		{
			File.WriteAllText(Path.Combine(dir, "preload.txt"), preload, new UTF8Encoding(false));
		}
		return dir;
	}

	private static string NewEventName() => "Local\\Win81Layer.ShellReady.test." + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + "." + Interlocked.Increment(ref _eventSerial).ToString(CultureInfo.InvariantCulture);

	private static Process StartStub(string dir, string eventName, params string[] flags)
	{
		ProcessStartInfo psi = new ProcessStartInfo(_stub)
		{
			UseShellExecute = false,
			CreateNoWindow = true
		};
		psi.ArgumentList.Add("--cfg-dir");
		psi.ArgumentList.Add(dir);
		psi.ArgumentList.Add("--ready-event-name");
		psi.ArgumentList.Add(eventName);
		foreach (string f in flags)
		{
			psi.ArgumentList.Add(f);
		}
		Process p = Process.Start(psi)!;
		lock (Children)
		{
			Children.Add(p);
		}
		return p;
	}

	private static int WaitExit(Process p, int ms)
	{
		if (p.WaitForExit(ms))
		{
			return p.ExitCode;
		}
		try
		{
			p.Kill();
			p.WaitForExit(2000);
		}
		catch
		{
		}
		return -1;
	}

	private static string Log(string dir)
	{
		string path = Path.Combine(dir, "boot.log");
		return File.Exists(path) ? File.ReadAllText(path) : "";
	}

	private static string Tail(string log)
	{
		log = log.Trim();
		int i = log.LastIndexOf('\n');
		return i >= 0 ? log.Substring(i + 1).Trim() : log;
	}

	private static List<nint> FindCovers(int pid)
	{
		List<nint> found = new List<nint>();
		nint h = IntPtr.Zero;
		while ((h = FindWindowExW(IntPtr.Zero, h, BootCover.CoverWindowClass, null)) != IntPtr.Zero)
		{
			GetWindowThreadProcessId(h, out uint owner);
			if (owner == (uint)pid)
			{
				found.Add(h);
			}
		}
		return found;
	}

	private static bool WaitCover(Process p, out nint hwnd, int ms = 2000)
	{
		Stopwatch sw = Stopwatch.StartNew();
		while (sw.ElapsedMilliseconds < ms && !p.HasExited)
		{
			List<nint> c = FindCovers(p.Id);
			if (c.Count > 0)
			{
				hwnd = c[0];
				return true;
			}
			Thread.Sleep(5);
		}
		hwnd = IntPtr.Zero;
		return false;
	}

	// Runs until it exits; true when no cover window of it was ever seen.
	private static int RunNoWindow(Process p, int ms, out bool sawWindow)
	{
		sawWindow = false;
		Stopwatch sw = Stopwatch.StartNew();
		while (!p.HasExited && sw.ElapsedMilliseconds < ms)
		{
			sawWindow |= FindCovers(p.Id).Count > 0;
			Thread.Sleep(2);
		}
		return WaitExit(p, 500);
	}

	private const string BaseCfg = "version=1\nenabled=1\nsolid=204060\nstamp=test\n";

	private static void StubChecks()
	{
		// Nothing to show: exits at once and never a window.
		{
			string dir = CaseDir("no-cfg", null);
			Stopwatch sw = Stopwatch.StartNew();
			int code = RunNoWindow(StartStub(dir, NewEventName(), "--test-rect", TestRect), 5000, out bool saw);
			Check("stub-no-cfg", code == 10 && !saw, $"exit {code}, window seen={saw}, {sw.ElapsedMilliseconds} ms");
		}
		{
			string dir = CaseDir("disabled", "version=1\nenabled=0\n");
			int code = RunNoWindow(StartStub(dir, NewEventName(), "--test-rect", TestRect), 5000, out bool saw);
			Check("stub-disabled", code == 10 && !saw, $"exit {code}, window seen={saw}");
		}
		{
			string dir = CaseDir("garbage", "this is not a config\n\0\0\n=\n");
			int code = RunNoWindow(StartStub(dir, NewEventName(), "--test-rect", TestRect), 5000, out bool saw);
			string dirB = CaseDir("noversion", "enabled=1\n");
			int codeB = RunNoWindow(StartStub(dirB, NewEventName(), "--test-rect", TestRect), 5000, out bool sawB);
			Check("stub-garbage-cfg", code == 10 && !saw && codeB == 10 && !sawB, $"garbage: exit {code}; no version line: exit {codeB}; no window");
		}
		{
			string dir = CaseDir("already", BaseCfg);
			string name = NewEventName();
			using EventWaitHandle ready = new EventWaitHandle(true, EventResetMode.ManualReset, name);
			int code = RunNoWindow(StartStub(dir, name, "--test-rect", TestRect), 5000, out bool saw);
			Check("stub-already-ready", code == 11 && !saw && Log(dir).Contains("exit 11", StringComparison.Ordinal), $"exit {code}, window seen={saw}");
		}

		// The whole run: window, ready, fade, log.
		{
			string dir = CaseDir("ready", BaseCfg + "mon=-30000,-30000,320,180,96,cover-0.bmp,230454,102030\n", "i|" + _stub + "\n");
			WriteFixtureBmp(Path.Combine(dir, "cover-0.bmp"), 320, 180, 0x40, 0x80, 0xC0);
			string name = NewEventName();
			using EventWaitHandle ready = new EventWaitHandle(false, EventResetMode.ManualReset, name);
			Stopwatch sw = Stopwatch.StartNew();
			Process p = StartStub(dir, name, "--test-rect", TestRect);
			bool up = WaitCover(p, out nint hwnd);
			bool focus = up && !StubHasForeground(p.Id);
			int ex = up ? GetWindowLong(hwnd, -20) : 0;
			const int NoActivate = 0x08000000, Tool = 0x80, Layered = 0x80000, Topmost = 0x8;
			bool styles = (ex & NoActivate) != 0 && (ex & Tool) != 0 && (ex & Layered) != 0 && (ex & Topmost) == 0;
			GetWindowRect(hwnd, out RECT r);
			bool rect = r.Left == -30000 && r.Top == -30000 && r.Right - r.Left == 320 && r.Bottom - r.Top == 180;
			bool untitled = GetWindowTextLengthW(hwnd) == 0;
			bool visible = IsWindowVisible(hwnd);
			Thread.Sleep(Math.Max(0, 500 - (int)sw.ElapsedMilliseconds));
			bool stillUp = !p.HasExited;
			focus &= !StubHasForeground(p.Id);
			ready.Set();
			int code = WaitExit(p, 5000);
			long total = sw.ElapsedMilliseconds;
			string log = Log(dir);
			bool gone = FindCovers(p.Id).Count == 0;
			bool fields = log.Contains("created-to-entry", StringComparison.Ordinal) && log.Contains("cover up at +", StringComparison.Ordinal) && log.Contains("images 1 of 1", StringComparison.Ordinal) && log.Contains("preload:", StringComparison.Ordinal) && log.Contains("ready at +", StringComparison.Ordinal) && (log.Contains("fade 1", StringComparison.Ordinal) || log.Contains("fade 2", StringComparison.Ordinal)) && log.Contains("exit 0", StringComparison.Ordinal);
			Check("stub-ready", up && visible && stillUp && code == 0 && gone && fields && total < 1500L, $"window up={up}, exit {code}, gone={gone}, log fields={fields}, {total} ms: {Tail(log)}");
			Check("stub-window", styles && rect && untitled && focus, $"tool+noactivate+layered, not topmost={styles}; rect as asked={rect}; no title={untitled}; never the foreground window={focus}");
			Check("stub-ready-no-count", Strikes(dir) == 0, "a cover that ended with the shell up counts nothing");
			Note("stub-ready log:\r\n" + log.TrimEnd());
		}

		// The order of a real boot: the stub creates the event, the shell's SignalReady opens and signals it.
		{
			string dir = CaseDir("shell-signals", BaseCfg);
			string name = NewEventName();
			Process p = StartStub(dir, name, "--test-rect", TestRect);
			bool up = WaitCover(p, out _);
			BootCover.ReadyEventNameOverride = name;
			BootCover.SignalReady("test");
			BootCover.ReadyEventNameOverride = null;
			int code = WaitExit(p, 5000);
			BootCover.QaResetSignal();
			string log = Log(dir);
			Check("stub-shell-signals", up && code == 0 && log.Contains("ready event created", StringComparison.Ordinal) && log.Contains("ready at +", StringComparison.Ordinal), $"stub first, then BootCover.SignalReady: exit {code}; {FirstLineWith(log, "ready event")}");
		}

		// No signal: the deadline ends it. UI thread stuck: the watchdog does.
		{
			string dir = CaseDir("deadline", BaseCfg);
			Stopwatch sw = Stopwatch.StartNew();
			Process p = StartStub(dir, NewEventName(), "--test-rect", TestRect, "--deadline-ms", "1500");
			bool up = WaitCover(p, out _);
			int code = WaitExit(p, 6000);
			long ms = sw.ElapsedMilliseconds;
			string log = Log(dir);
			Check("stub-deadline", up && code == 1 && ms >= 1500L && ms <= 1900L && log.Contains("timeout at +", StringComparison.Ordinal) && FindCovers(p.Id).Count == 0, $"exit {code} at {ms} ms (1500 +400): {Tail(log)}");
			Check("stub-deadline-counts", Strikes(dir) == 1, $"the timeouts file says {Strikes(dir)}");
		}
		{
			string dir = CaseDir("watchdog", BaseCfg);
			Stopwatch sw = Stopwatch.StartNew();
			Process p = StartStub(dir, NewEventName(), "--test-rect", TestRect, "--deadline-ms", "1500", "--test-hang-ui");
			bool up = WaitCover(p, out _);
			int code = WaitExit(p, 6000);
			long ms = sw.ElapsedMilliseconds;
			bool noIo = !File.Exists(Path.Combine(dir, "boot.log"));
			// The stub counts in system ticks of about 16 ms, so it can end one tick early on this stopwatch.
			Check("stub-watchdog", up && code == 3 && ms >= 2500L - 16L && ms <= 3000L && noIo && FindCovers(p.Id).Count == 0, $"UI thread stuck: exit {code} at {ms} ms (2500 +500), no log written={noIo}, window gone");
			Check("stub-watchdog-counts", Strikes(dir) == 1, $"the timeouts file says {Strikes(dir)}");
		}

		StrikeChecks();
		LateStartChecks();
		BadBmpChecks();
		PartialCfgCheck();
		MonitorChangeCheck();
		ClickChecks();

		// A rect on a monitor: refused before any window exists. Bad flags: refused.
		{
			Rectangle primary = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
			string dir = CaseDir("onmonitor", BaseCfg);
			int code = RunNoWindow(StartStub(dir, NewEventName(), "--test-rect", FormattableString.Invariant($"{primary.X + 10},{primary.Y + 10},100,100"), "--deadline-ms", "500"), 3000, out bool saw);
			Check("stub-rect-on-monitor", code == 5 && !saw, $"exit {code}, window seen={saw}");
		}
		BadFlagChecks();
		ZOrderCheck();
		PreloadChecks();
		TimingCheck();
		BareRunCheck();
	}

	private static void WriteFixtureBmp(string path, int w, int h, byte b, byte g, byte r)
	{
		byte[] pixels = new byte[w * h * 4];
		for (int i = 0; i < pixels.Length; i += 4)
		{
			pixels[i] = b;
			pixels[i + 1] = g;
			pixels[i + 2] = r;
			pixels[i + 3] = 255;
		}
		unsafe
		{
			fixed (byte* px = pixels)
			{
				Rectangle whole = new Rectangle(0, 0, w, h);
				BootCover.WriteCoverBmp(path, px, w * 4, whole, whole);
			}
		}
	}

	private static int Strikes(string dir)
	{
		string path = Path.Combine(dir, BootCover.TimeoutsFileName);
		return File.Exists(path) && int.TryParse(File.ReadAllText(path), out int n) ? n : 0;
	}

	// Two covers in a row with no shell, and the third sign-in shows nothing, until a shell has come up.
	private static void StrikeChecks()
	{
		string dir = CaseDir("strikes", BaseCfg);
		Stopwatch sw = Stopwatch.StartNew();
		int first = WaitExit(StartStub(dir, NewEventName(), "--test-rect", TestRect, "--deadline-ms", "600"), 4000);
		int one = Strikes(dir);
		int second = WaitExit(StartStub(dir, NewEventName(), "--test-rect", TestRect, "--deadline-ms", "600"), 4000);
		int two = Strikes(dir);
		bool told = Log(dir).Contains("2 covers in a row with no shell: no cover at the next sign-in", StringComparison.Ordinal);
		int third = RunNoWindow(StartStub(dir, NewEventName(), "--test-rect", TestRect, "--deadline-ms", "600"), 3000, out bool saw);
		bool explained = Log(dir).Contains("2 covers in a row with no shell: no cover until a shell has come up; exit 10", StringComparison.Ordinal);
		Check("stub-strikes-stop-the-cover", first == 1 && one == 1 && second == 1 && two == 2 && told && third == 10 && !saw && explained && Strikes(dir) == 2, $"exits {first}, {second} with counts {one}, {two}; third sign-in: exit {third}, window seen={saw}, log says why={explained}; {sw.ElapsedMilliseconds} ms");

		string dry = FirstLineWith(RunDry(dir), "(limit 2)");
		Check("stub-strikes-dry-run", dry.Contains("covers in a row with no shell: 2 (limit 2)", StringComparison.Ordinal), dry);

		// What the shell's signal does: the file goes, and the cover is back.
		File.Delete(Path.Combine(dir, BootCover.TimeoutsFileName));
		string log = RunShort(dir, "--test-rect", TestRect);
		Check("stub-strikes-cleared-by-a-shell", Tail(log).Contains("exit 0", StringComparison.Ordinal) && Strikes(dir) == 0, Tail(log));

		// A garbage file is 0, never a reason to stop.
		string garbage = CaseDir("strikes-garbage", BaseCfg);
		File.WriteAllText(Path.Combine(garbage, BootCover.TimeoutsFileName), "not a number");
		string logGarbage = RunShort(garbage, "--test-rect", TestRect);
		Check("stub-strikes-garbage", Tail(logGarbage).Contains("exit 0", StringComparison.Ordinal), Tail(logGarbage));

		// A cover clicked away with no shell counts too: that user is looking at the native desktop as well.
		string clicked = CaseDir("strikes-click", BaseCfg + "click_ms=3000\n");
		Process p = StartStub(clicked, NewEventName(), "--test-rect", TestRect, "--deadline-ms", "9000", "--test-late-ms", "2900");
		WaitCover(p, out nint hwnd);
		Thread.Sleep(300);
		Press(hwnd);
		int code = WaitExit(p, 3000);
		Check("stub-strikes-click", code == 2 && Strikes(clicked) == 1, $"exit {code}, the timeouts file says {Strikes(clicked)}");
	}

	// A stub the system held back: every time counts from the creation of the process, and past the limit nothing is shown.
	private static void LateStartChecks()
	{
		{
			// 1000 ms of a 2500 ms deadline are gone at the first instruction.
			string dir = CaseDir("late-deadline", BaseCfg);
			Stopwatch sw = Stopwatch.StartNew();
			Process p = StartStub(dir, NewEventName(), "--test-rect", TestRect, "--deadline-ms", "2500", "--test-late-ms", "1000");
			bool up = WaitCover(p, out _);
			int code = WaitExit(p, 5000);
			long ms = sw.ElapsedMilliseconds;
			Check("stub-deadline-from-creation", up && code == 1 && ms >= 1500L && ms <= 1950L, $"exit {code} at {ms} ms (2500 - 1000, +450): {Tail(Log(dir))}");
		}
		{
			string dir = CaseDir("late-watchdog", BaseCfg);
			Stopwatch sw = Stopwatch.StartNew();
			Process p = StartStub(dir, NewEventName(), "--test-rect", TestRect, "--deadline-ms", "2500", "--test-hang-ui", "--test-late-ms", "1000");
			bool up = WaitCover(p, out _);
			int code = WaitExit(p, 6000);
			long ms = sw.ElapsedMilliseconds;
			Check("stub-watchdog-from-creation", up && code == 3 && ms >= 2500L - 16L && ms <= 3000L, $"exit {code} at {ms} ms (2500 - 1000 + 1000, +500)");
		}
		{
			// click_ms 3000, 2900 ms gone: one press ends it at once.
			string dir = CaseDir("late-click", BaseCfg + "click_ms=3000\n");
			Process p = StartStub(dir, NewEventName(), "--test-rect", TestRect, "--deadline-ms", "9000", "--test-late-ms", "2900");
			WaitCover(p, out nint hwnd);
			Thread.Sleep(300);
			bool alive = !p.HasExited;
			Press(hwnd);
			int code = WaitExit(p, 3000);
			Check("stub-click-from-creation", alive && code == 2, $"click_ms 3000 with 2900 ms gone, one press 300 ms after the window: exit {code}");
		}
		{
			// Just under the limit: still a cover.
			string dir = CaseDir("late-under", BaseCfg);
			Process p = StartStub(dir, NewEventName(), "--test-rect", TestRect, "--deadline-ms", "8000", "--test-late-ms", "7000");
			bool up = WaitCover(p, out _);
			int code = WaitExit(p, 4000);
			Check("stub-late-under-the-limit", up && code == 1, $"7000 ms after creation: window={up}, exit {code}");
		}
		{
			// Past the limit: no window, and the files are still read ahead. The list ends quickly, so it ends with the list.
			string list = "i|" + _stub + "\nf|" + Path.Combine(_outDir, "stub", "no-such-file") + "\n";
			string dir = CaseDir("late-over", BaseCfg + "preload_workers=2\n", list);
			int code = RunNoWindow(StartStub(dir, NewEventName(), "--test-rect", TestRect, "--deadline-ms", "20000", "--test-late-ms", "9000"), 8000, out bool saw);
			string log = Log(dir);
			bool told = log.Contains("no cover, preload only", StringComparison.Ordinal);
			string line = FirstLineWith(log, "preload:");
			bool preloaded = line.Contains("2 of 2 files", StringComparison.Ordinal);
			Check("stub-late-no-cover", code == 12 && !saw && told && preloaded && Strikes(dir) == 0, $"9000 ms after creation: exit {code}, window seen={saw}, log says so={told}; {line}");
		}
		{
			// Past the limit with nothing to read: it does not stay around for the rest of its deadline.
			string dir = CaseDir("late-nothing", BaseCfg + "preload_workers=0\n");
			int code = RunNoWindow(StartStub(dir, NewEventName(), "--test-rect", TestRect, "--deadline-ms", "20000", "--test-late-ms", "9000"), 4000, out bool saw);
			Check("stub-late-ends-on-its-own", code == 12 && !saw, $"nothing to read: exit {code} at once, window seen={saw}: {Tail(Log(dir))}");
		}
		{
			string dir = CaseDir("late-dry", BaseCfg);
			string dry = FirstLineWith(RunDry(dir, "--test-late-ms", "9000"), "late start");
			Check("stub-late-dry-run", dry.Contains("would show no cover", StringComparison.Ordinal), dry);
		}
	}

	private static string RunDry(string dir, params string[] extra)
	{
		string[] flags = new[] { "--dry-run" }.Concat(extra).ToArray();
		int code = RunNoWindow(StartStub(dir, NewEventName(), flags), 5000, out bool saw);
		Note($"dry run in {Path.GetFileName(dir)}: exit {code}, window seen={saw}");
		return Log(dir);
	}

	private static string RunShort(string dir, params string[] flags)
	{
		string name = NewEventName();
		using EventWaitHandle ready = new EventWaitHandle(false, EventResetMode.ManualReset, name);
		Process p = StartStub(dir, name, flags);
		WaitCover(p, out _);
		Thread.Sleep(150);
		ready.Set();
		WaitExit(p, 5000);
		return Log(dir);
	}

	private static void BadBmpChecks()
	{
		const string Line = "mon=-30000,-30000,320,180,96,cover-0.bmp,230454,102030\n";
		string[] flags = { "--test-rect", TestRect };
		{
			string dir = CaseDir("bmp-good", BaseCfg + Line);
			WriteFixtureBmp(Path.Combine(dir, "cover-0.bmp"), 320, 180, 1, 2, 3);
			string log = RunShort(dir, flags);
			Check("stub-bmp-good", log.Contains("images 1 of 1", StringComparison.Ordinal), FirstLineWith(log, "monitors"));
		}
		{
			string dir = CaseDir("bmp-truncated", BaseCfg + Line);
			WriteFixtureBmp(Path.Combine(dir, "cover-0.bmp"), 320, 180, 1, 2, 3);
			using (FileStream f = new FileStream(Path.Combine(dir, "cover-0.bmp"), FileMode.Open, FileAccess.Write))
			{
				f.SetLength(10000L);
			}
			string log = RunShort(dir, flags);
			Check("stub-bmp-truncated", log.Contains("images 0 of 1", StringComparison.Ordinal) && log.Contains("solid: truncated", StringComparison.Ordinal), FirstLineWith(log, "monitors"));
		}
		{
			string dir = CaseDir("bmp-header", BaseCfg + Line);
			WriteFixtureBmp(Path.Combine(dir, "cover-0.bmp"), 320, 180, 1, 2, 3);
			byte[] b = File.ReadAllBytes(Path.Combine(dir, "cover-0.bmp"));
			b[28] = 24;
			File.WriteAllBytes(Path.Combine(dir, "cover-0.bmp"), b);
			string log = RunShort(dir, flags);
			Check("stub-bmp-header", log.Contains("solid: bad header", StringComparison.Ordinal), FirstLineWith(log, "monitors"));
		}
		{
			string dir = CaseDir("bmp-missing", BaseCfg + Line);
			string log = RunShort(dir, flags);
			Check("stub-bmp-missing", log.Contains("solid: missing", StringComparison.Ordinal), FirstLineWith(log, "monitors"));
		}
		{
			string dir = CaseDir("bmp-wrongsize", BaseCfg + "mon=-30000,-30000,320,180,96,cover-0.bmp,5000,102030\n");
			WriteFixtureBmp(Path.Combine(dir, "cover-0.bmp"), 320, 180, 1, 2, 3);
			string log = RunShort(dir, flags);
			Check("stub-bmp-wrong-bytes", log.Contains("solid: wrong size", StringComparison.Ordinal), FirstLineWith(log, "monitors"));
		}
		{
			string dir = CaseDir("bmp-path", BaseCfg + "mon=-30000,-30000,320,180,96,..\\cover-0.bmp,230454,102030\n");
			string log = RunShort(dir, flags);
			Check("stub-bmp-path", log.Contains("solid: bad file name", StringComparison.Ordinal), FirstLineWith(log, "monitors"));
		}
	}

	private static string FirstLineWith(string log, string needle)
	{
		foreach (string line in log.Split('\n'))
		{
			if (line.Contains(needle, StringComparison.Ordinal))
			{
				return line.Trim();
			}
		}
		return "(no line with '" + needle + "')";
	}

	private static void PartialCfgCheck()
	{
		string dir = CaseDir("partial", "version=1\nenabled=1\nunknown_key=5\nmon=broken\ndeadline_ms=nonsense\n");
		string log = RunShort(dir, "--test-rect", TestRect);
		Check("stub-partial-cfg", log.Contains("solid: no mon line", StringComparison.Ordinal) && log.Contains("exit 0", StringComparison.Ordinal), "unknown keys and broken lines ignored, no mon line: solid; " + Tail(log));
	}

	private static void MonitorChangeCheck()
	{
		string dir = CaseDir("monchange", BaseCfg);
		string name = NewEventName();
		using EventWaitHandle ready = new EventWaitHandle(false, EventResetMode.ManualReset, name);
		Process p = StartStub(dir, name, "--test-rect", TestRect, "--test-monitor-change");
		bool up = WaitCover(p, out nint first);
		bool neverEmpty = up;
		bool replaced = false;
		Stopwatch sw = Stopwatch.StartNew();
		while (sw.ElapsedMilliseconds < 1500L && !p.HasExited)
		{
			List<nint> covers = FindCovers(p.Id);
			neverEmpty &= covers.Count > 0;
			replaced |= covers.Count > 0 && !covers.Contains(first);
			Thread.Sleep(5);
		}
		bool alive = !p.HasExited;
		ready.Set();
		int code = WaitExit(p, 5000);
		string log = Log(dir);
		Check("stub-monitor-change", up && replaced && neverEmpty && alive && code == 0 && log.Contains("rebuilt 1", StringComparison.Ordinal), $"new window replaced the old={replaced}, never nothing up={neverEmpty}, still running={alive}, exit {code}");
	}

	private static void Press(nint hwnd)
	{
		PostMessageW(hwnd, 0x0201u, (nint)1, IntPtr.Zero);
	}

	private static void ClickChecks()
	{
		// Before click_ms: a stray press or two never drop the cover; three within 1.5 s do.
		{
			string dir = CaseDir("clicks", BaseCfg);
			Process p = StartStub(dir, NewEventName(), "--test-rect", TestRect, "--deadline-ms", "9000");
			WaitCover(p, out nint hwnd);
			Press(hwnd);
			Thread.Sleep(400);
			bool oneIgnored = !p.HasExited;
			Press(hwnd);
			Thread.Sleep(1700);
			Press(hwnd);
			Thread.Sleep(200);
			bool spreadIgnored = !p.HasExited;
			Press(hwnd);
			Press(hwnd);
			int code = WaitExit(p, 3000);
			string log = Log(dir);
			Check("stub-clicks-before", oneIgnored && spreadIgnored && code == 2 && log.Contains("click at +", StringComparison.Ordinal), $"one press ignored={oneIgnored}; three spread over 2 s ignored={spreadIgnored}; three within 1.5 s: exit {code}; {Tail(log)}");
		}
		// From click_ms: any press.
		{
			string dir = CaseDir("clicks-late", BaseCfg + "click_ms=3000\n");
			Process p = StartStub(dir, NewEventName(), "--test-rect", TestRect, "--deadline-ms", "8000");
			WaitCover(p, out nint hwnd);
			Thread.Sleep(3100);
			bool alive = !p.HasExited;
			Press(hwnd);
			int code = WaitExit(p, 3000);
			Check("stub-clicks-after", alive && code == 2, $"after click_ms one press: exit {code}");
		}
	}

	private static void BadFlagChecks()
	{
		string dir = CaseDir("flags", BaseCfg);
		string name = NewEventName();
		string[][] bad =
		{
			new[] { "--cfg-dir", dir, "--ready-event-name", name, "--test-rect", TestRect, "--bogus" },
			new[] { "--dry-run" },
			new[] { "--test-rect", TestRect },
			new[] { "--cfg-dir", dir, "--ready-event-name", name },
			new[] { "--cfg-dir", dir, "--test-rect", TestRect },
			new[] { "--ready-event-name", name, "--test-rect", TestRect },
			new[] { "--cfg-dir", dir, "--ready-event-name", BootCover.ReadyEventName, "--dry-run" },
			new[] { "--cfg-dir", dir, "--ready-event-name", name, "--dry-run", "--test-topmost" },
			new[] { "--cfg-dir", dir, "--ready-event-name", name, "--dry-run", "--test-hang-ui" },
			new[] { "--cfg-dir", dir, "--ready-event-name", name, "--test-rect", TestRect, "--deadline-ms", "10" },
			new[] { "--cfg-dir", dir, "--ready-event-name", name, "--test-rect", TestRect, "--test-late-ms", "soon" },
			new[] { "--test-late-ms", "9000" },
			new[] { "--cfg-dir", dir, "--ready-event-name", name, "--test-rect", "1,2,3" }
		};
		int ok = 0;
		StringBuilder wrong = new StringBuilder();
		foreach (string[] flags in bad)
		{
			ProcessStartInfo psi = new ProcessStartInfo(_stub)
			{
				UseShellExecute = false,
				CreateNoWindow = true
			};
			foreach (string f in flags)
			{
				psi.ArgumentList.Add(f);
			}
			Process p = Process.Start(psi)!;
			lock (Children)
			{
				Children.Add(p);
			}
			int code = RunNoWindow(p, 3000, out bool saw);
			if (code == 9 && !saw)
			{
				ok++;
			}
			else
			{
				wrong.Append(string.Join(' ', flags)).Append(" -> ").Append(code).Append("; ");
			}
		}
		Check("stub-bad-flags", ok == bad.Length, $"{ok} of {bad.Length} refused with exit 9 and no window. {wrong}");
	}

	// The test's own off-screen topmost window of a watched class shows above the cover: the cover must come back above it,
	// quickly, without taking the foreground. Its class and thread live only here.
	private static void ZOrderCheck()
	{
		string dir = CaseDir("zorder", BaseCfg);
		string name = NewEventName();
		using EventWaitHandle ready = new EventWaitHandle(false, EventResetMode.ManualReset, name);
		Process p = StartStub(dir, name, "--test-rect", TestRect, "--test-topmost", "--watch-class", BarTestClass);
		bool up = WaitCover(p, out nint cover);
		int ex = up ? GetWindowLong(cover, -20) : 0;
		bool topmost = (ex & 0x8) != 0;
		ManualResetEventSlim created = new ManualResetEventSlim(false);
		nint bar = IntPtr.Zero;
		uint threadId = 0;
		Thread t = new Thread(delegate ()
		{
			threadId = GetCurrentThreadId();
			WndProcDelegate proc = DefWindowProcW;
			WNDCLASSEXW wc = new WNDCLASSEXW
			{
				cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
				lpfnWndProc = Marshal.GetFunctionPointerForDelegate(proc),
				hInstance = GetModuleHandleW(null),
				lpszClassName = BarTestClass
			};
			RegisterClassExW(ref wc);
			bar = CreateWindowExW(0x08000000 | 0x80 | 0x8, BarTestClass, "", unchecked((int)0x80000000), -30000, -30000, 320, 180, IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
			ShowWindow(bar, 4);
			created.Set();
			while (GetMessageW(out MSG msg, IntPtr.Zero, 0u, 0u) > 0)
			{
				DispatchMessageW(ref msg);
			}
			if (bar != IntPtr.Zero)
			{
				DestroyWindow(bar);
			}
			GC.KeepAlive(proc);
		})
		{
			IsBackground = true,
			Name = "BootCoverTest.Bar"
		};
		t.SetApartmentState(ApartmentState.STA);
		t.Start();
		created.Wait(2000);
		Stopwatch sw = Stopwatch.StartNew();
		bool above = false;
		while (sw.ElapsedMilliseconds < 500L && !above)
		{
			above = CoverAbove(cover, bar);
			if (!above)
			{
				Thread.Sleep(2);
			}
		}
		long raisedMs = sw.ElapsedMilliseconds;
		Thread.Sleep(100);
		bool focus = !StubHasForeground(p.Id);
		PostThreadMessageW(threadId, 0x0012u, IntPtr.Zero, IntPtr.Zero);
		t.Join(2000);
		ready.Set();
		int code = WaitExit(p, 5000);
		string log = Log(dir);
		bool counted = !log.Contains("native bar raised over: 0", StringComparison.Ordinal);
		Check("stub-zorder", up && topmost && above && raisedMs <= 100L && focus && counted && code == 0, $"topmost={topmost}; cover back above the bar in {raisedMs} ms (limit 100)={above}; never the foreground window={focus}; {FirstLineWith(log, "raised over")}");
	}

	// What the cover promises: it never takes focus. "The foreground did not change" would not say that on a PC in use; the user
	// may switch windows at any moment of a run.
	private static bool StubHasForeground(int stubPid)
	{
		nint fg = GetForegroundWindow();
		if (fg == IntPtr.Zero)
		{
			return false;
		}
		GetWindowThreadProcessId(fg, out uint owner);
		return owner == (uint)stubPid;
	}

	private static bool CoverAbove(nint cover, nint other)
	{
		// walks up from the other window: the cover must be found above it
		nint h = other;
		for (int i = 0; i < 1024; i++)
		{
			h = GetWindow(h, 3u);
			if (h == IntPtr.Zero)
			{
				return false;
			}
			if (h == cover)
			{
				return true;
			}
		}
		return false;
	}

	private static void PreloadChecks()
	{
		string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
		string data = Path.Combine(_outDir, "stub", "preload-data.bin");
		Directory.CreateDirectory(Path.GetDirectoryName(data)!);
		File.WriteAllBytes(data, new byte[200 * 1024]);
		string list = "# header line\n"
			+ "i|" + _stub + "\n"
			+ "i|" + Path.Combine(system, "kernel32.dll") + "\n"
			+ "f|" + data + "\n"
			+ "i|" + Path.Combine(_outDir, "stub", "no-such-file.dll") + "\n"
			+ "i|" + data + "\n";
		{
			string dir = CaseDir("preload", BaseCfg + "preload_workers=2\n", list);
			string name = NewEventName();
			using EventWaitHandle ready = new EventWaitHandle(false, EventResetMode.ManualReset, name);
			Process p = StartStub(dir, name, "--test-rect", TestRect);
			WaitCover(p, out _);
			Thread.Sleep(600);
			ready.Set();
			int code = WaitExit(p, 5000);
			string log = Log(dir);
			string line = FirstLineWith(log, "preload:");
			bool counts = line.Contains("2 workers, 5 of 5 files", StringComparison.Ordinal) && line.Contains("stopped by list end", StringComparison.Ordinal) && line.Contains("failures 1", StringComparison.Ordinal);
			bool perFile = log.Contains("kernel32.dll", StringComparison.Ordinal) && log.Contains("no-such-file.dll FAILED", StringComparison.Ordinal) && log.Contains("preload-data.bin", StringComparison.Ordinal) && log.Contains(" plain", StringComparison.Ordinal);
			Check("stub-preload", code == 0 && counts && perFile, $"{line}; slowest list names each file, a missing one FAILED, a non-image in an image line read plain={perFile}");
			Note("stub-preload log:\r\n" + log.TrimEnd());
		}
		{
			string dir = CaseDir("preload-bytes", BaseCfg + "preload_mb=0\n", list);
			string log = RunShort(dir, "--test-rect", TestRect);
			Check("stub-preload-byte-cap", FirstLineWith(log, "preload:").Contains("stopped by byte cap", StringComparison.Ordinal), FirstLineWith(log, "preload:"));
		}
		{
			string dir = CaseDir("preload-time", BaseCfg + "preload_ms=0\n", list);
			string log = RunShort(dir, "--test-rect", TestRect);
			Check("stub-preload-time-cap", FirstLineWith(log, "preload:").Contains("stopped by time cap", StringComparison.Ordinal), FirstLineWith(log, "preload:"));
		}
		{
			string dir = CaseDir("preload-off", BaseCfg + "preload_workers=0\n", list);
			string log = RunShort(dir, "--test-rect", TestRect);
			Check("stub-preload-off", log.Contains("preload: off", StringComparison.Ordinal), FirstLineWith(log, "preload"));
		}
		{
			string dir = CaseDir("preload-nolist", BaseCfg);
			string log = RunShort(dir, "--test-rect", TestRect);
			Check("stub-preload-no-list", log.Contains("preload: no list", StringComparison.Ordinal), FirstLineWith(log, "preload"));
		}
	}

	// Two 1920x1080 pictures on two windows, as on this PC's two monitors, far off-screen. Warm: the first run may pay a cold read.
	private static void TimingCheck()
	{
		string cfg = BaseCfg
			+ "mon=-30000,-30000,1920,1080,96,cover-0.bmp," + BootCover.BmpBytes(1920, 1080).ToString(CultureInfo.InvariantCulture) + ",102030\n"
			+ "mon=-27000,-30000,1920,1080,96,cover-1.bmp," + BootCover.BmpBytes(1920, 1080).ToString(CultureInfo.InvariantCulture) + ",102030\n";
		string dir = CaseDir("timing", cfg);
		WriteFixtureBmp(Path.Combine(dir, "cover-0.bmp"), 1920, 1080, 10, 20, 30);
		WriteFixtureBmp(Path.Combine(dir, "cover-1.bmp"), 1920, 1080, 30, 20, 10);
		List<int> covers = new List<int>();
		string lines = "";
		for (int i = 0; i < 4; i++)
		{
			string log = "";
			try
			{
				File.Delete(Path.Combine(dir, "boot.log"));
			}
			catch
			{
			}
			log = RunShort(dir, "--test-rect", "-30000,-30000,1920,1080", "--test-rect", "-27000,-30000,1920,1080");
			string line = FirstLineWith(log, "cover up at +");
			lines += line + " | " + FirstLineWith(log, "created-to-entry") + " | " + FirstLineWith(log, "monitors") + "\r\n";
			int plus = line.IndexOf('+');
			if (plus >= 0 && int.TryParse(line.AsSpan(plus + 1).ToString().Split(' ')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms) && log.Contains("images 2 of 2", StringComparison.Ordinal))
			{
				covers.Add(ms);
			}
		}
		Note("two-monitor timing:\r\n" + lines.TrimEnd());
		int warm = covers.Count > 1 ? covers.Skip(1).Max() : -1;
		Check("stub-cover-timing", warm >= 0 && warm <= 60, $"cover up on two 1080p windows with pictures: {string.Join(", ", covers)} ms (warm runs at most 60)");
	}

	// Real mode needs no flags and finds no boot\ next to a test build: exit 10, nothing shown.
	private static void BareRunCheck()
	{
		string stubDir = Path.GetDirectoryName(_stub)!;
		if (File.Exists(Path.Combine(stubDir, "boot", "boot.cfg")) || _stub.Contains("Win81Metro-Ready", StringComparison.OrdinalIgnoreCase))
		{
			Check("stub-bare-run", false, "refused to run: a boot folder is next to this stub");
			return;
		}
		Process p = Process.Start(new ProcessStartInfo(_stub) { UseShellExecute = false, CreateNoWindow = true })!;
		lock (Children)
		{
			Children.Add(p);
		}
		int code = RunNoWindow(p, 3000, out bool saw);
		Check("stub-bare-run", code == 10 && !saw, $"no flags, no boot folder: exit {code}, window seen={saw}");
	}

	// ---- The real pieces together: real capture, real bar pixels, real writers, then the stub's dry run -------------------

	private static void CompositeAndRoundTrip(System.Windows.Application app, bool stubPresent)
	{
		List<BootCover.MonitorRect> monitors = BootCover.ReadMonitors();
		List<TaskbarWindow> windows = new List<TaskbarWindow>();
		List<BootCover.BarPixels> bars = new List<BootCover.BarPixels>();
		const int BarDip = 48;
		long renderMs = 0L;
		bool clockFlat = true;
		app.Dispatcher.Invoke(delegate
		{
			foreach (BootCover.MonitorRect m in monitors)
			{
				double scale = m.Dpi / 96.0;
				TaskbarWindow bar = new TaskbarWindow
				{
					Left = -4000.0,
					Top = -4000.0,
					Width = m.Bounds.Width / scale,
					Height = BarDip
				};
				bar.Show();
				windows.Add(bar);
			}
		});
		// Let the bars finish their first layout and pin icons.
		Thread.Sleep(1200);
		app.Dispatcher.Invoke(delegate
		{
			for (int i = 0; i < windows.Count; i++)
			{
				BootCover.MonitorRect m = monitors[i];
				double dipScale = System.Windows.Media.VisualTreeHelper.GetDpi(windows[i]).DpiScaleX;
				// A bar hides itself under a fullscreen foreground window; this one is only here to be rendered.
				windows[i].Visibility = System.Windows.Visibility.Visible;
				windows[i].UpdateLayout();
				int thick = (int)Math.Round(BarDip * dipScale);
				int wide = (int)Math.Round(m.Bounds.Width / (m.Dpi / 96.0) * dipScale);
				Stopwatch sw = Stopwatch.StartNew();
				BootCover.BarPixels pixels = windows[i].RenderBarPixels(new Rectangle(0, 0, wide, thick));
				renderMs = Math.Max(renderMs, sw.ElapsedMilliseconds);
				Rectangle clock = windows[i].ClockPixelRect(wide, thick);
				clockFlat &= !clock.IsEmpty && IsFlat(pixels.Pbgra, wide, clock);
				Note(FormattableString.Invariant($"bar {i}: visibility {windows[i].Visibility}, {windows[i].ActualWidth}x{windows[i].ActualHeight} DIP, render {wide}x{thick}, clock {clock}, {pixels.Pbgra.Count(b => b != 0)} non-zero bytes"));
				SavePbgraPng(pixels.Pbgra, wide, thick, Path.Combine(_outDir, "bar-pixels-" + i.ToString(CultureInfo.InvariantCulture) + ".png"));
				Rectangle at = new Rectangle(m.Bounds.Left, m.Bounds.Bottom - thick, wide, thick);
				bars.Add(new BootCover.BarPixels(at, pixels.Pbgra));
			}
			foreach (TaskbarWindow w in windows)
			{
				try
				{
					w.Close();
				}
				catch
				{
				}
			}
		}, DispatcherPriority.Background);
		Note($"bar pixels: at most {renderMs} ms per bar");
		Check("bar-clock-blanked", clockFlat && bars.Count == monitors.Count, $"the clock's rect in {bars.Count} real bar(s) is one flat colour; at most {renderMs} ms per bar");
		string stamp = BootCover.StableHash("bootcovertest");
		bool complete = BootCover.WriteAssets(stamp, true, monitors, bars);
		BootCover.WritePreloadList();
		string boot = BootCover.AssetDir;
		string cfg = File.Exists(Path.Combine(boot, "boot.cfg")) ? File.ReadAllText(Path.Combine(boot, "boot.cfg")) : "";
		int monLines = cfg.Split('\n').Count(l => l.StartsWith("mon=", StringComparison.Ordinal));
		bool cfgOk = complete && monLines == monitors.Count && cfg.Contains("version=1", StringComparison.Ordinal) && cfg.Contains("enabled=1", StringComparison.Ordinal) && cfg.Contains("stamp=" + stamp, StringComparison.Ordinal);
		Check("assets-written", cfgOk, $"complete={complete}, {monLines} mon lines for {monitors.Count} monitor(s)");
		Note("boot.cfg:\r\n" + cfg.TrimEnd().Replace("\n", "\r\n"));

		for (int i = 0; i < monitors.Count; i++)
		{
			string bmp = Path.Combine(boot, "cover-" + i.ToString(CultureInfo.InvariantCulture) + ".bmp");
			string png = Path.Combine(_outDir, "cover-composite-" + i.ToString(CultureInfo.InvariantCulture) + ".png");
			bool made = File.Exists(bmp) && WritePng(bmp, png);
			Check("composite-png-" + i.ToString(CultureInfo.InvariantCulture), made, png);
		}

		string preload = Path.Combine(boot, "preload.txt");
		string[] list = File.Exists(preload) ? File.ReadAllLines(preload) : Array.Empty<string>();
		int entries = list.Count(l => l.StartsWith("i|", StringComparison.Ordinal) || l.StartsWith("f|", StringComparison.Ordinal));
		int images = list.Count(l => l.StartsWith("i|", StringComparison.Ordinal));
		bool headerOk = list.Length > 0 && list[0].StartsWith("# ", StringComparison.Ordinal);
		bool onlyOurs = list.Where(l => l.StartsWith("i|", StringComparison.Ordinal)).All(l => l.Substring(2).StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase) || l.Substring(2).StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.System), StringComparison.OrdinalIgnoreCase));
		Check("preload-list", headerOk && images > 20 && onlyOurs, $"{entries} entries, {images} images, launcher folder and System32 only={onlyOurs}");
		DateTime stampBefore = File.GetLastWriteTimeUtc(preload);
		BootCover.WritePreloadList();
		Check("preload-once-per-build", File.GetLastWriteTimeUtc(preload) == stampBefore, "not rewritten while the build is the same");

		if (!stubPresent)
		{
			return;
		}
		ProcessStartInfo psi = new ProcessStartInfo(_stub)
		{
			UseShellExecute = false,
			CreateNoWindow = true
		};
		foreach (string a in new[] { "--cfg-dir", boot, "--ready-event-name", NewEventName(), "--dry-run" })
		{
			psi.ArgumentList.Add(a);
		}
		Process p = Process.Start(psi)!;
		lock (Children)
		{
			Children.Add(p);
		}
		int code = RunNoWindow(p, 8000, out bool saw);
		string log = Log(boot);
		bool counts = log.Contains(FormattableString.Invariant($"mon lines {monitors.Count}; monitors {monitors.Count}; images {monitors.Count}"), StringComparison.Ordinal) && log.Contains(FormattableString.Invariant($"preload list {entries} entries"), StringComparison.Ordinal) && log.Contains("stamp=" + stamp, StringComparison.Ordinal);
		Check("cfg-roundtrip", code == 0 && !saw && counts, $"the stub's dry run reads what the shell wrote: exit {code}; {FirstLineWith(log, "mon lines")}; {FirstLineWith(log, "preload list")}");
		Note("dry run log:\r\n" + log.TrimEnd());

		BootCover.RewriteEnabled(false);
		ProcessStartInfo psiOff = new ProcessStartInfo(_stub)
		{
			UseShellExecute = false,
			CreateNoWindow = true
		};
		foreach (string a in new[] { "--cfg-dir", boot, "--ready-event-name", NewEventName(), "--test-rect", TestRect })
		{
			psiOff.ArgumentList.Add(a);
		}
		Process pOff = Process.Start(psiOff)!;
		lock (Children)
		{
			Children.Add(pOff);
		}
		int codeOff = RunNoWindow(pOff, 3000, out bool sawOff);
		BootCover.RewriteEnabled(true);
		bool backOn = File.ReadAllText(Path.Combine(boot, "boot.cfg")).Contains("enabled=1", StringComparison.Ordinal);
		Check("setting-rewrites-cfg", codeOff == 10 && !sawOff && backOn, $"enabled=0 in boot.cfg: exit {codeOff}, no window; back on={backOn}");
	}

	private static void SavePbgraPng(byte[] pbgra, int w, int h, string path)
	{
		BitmapSource source = BitmapSource.Create(w, h, 96.0, 96.0, PixelFormats.Pbgra32, null, pbgra, w * 4);
		PngBitmapEncoder png = new PngBitmapEncoder();
		png.Frames.Add(BitmapFrame.Create(source));
		using FileStream fs = File.Create(path);
		png.Save(fs);
	}

	private static bool IsFlat(byte[] pbgra, int width, Rectangle rect)
	{
		int first = (rect.Top * width + rect.Left) * 4;
		for (int y = rect.Top; y < rect.Bottom; y++)
		{
			for (int x = rect.Left; x < rect.Right; x++)
			{
				int i = (y * width + x) * 4;
				if (pbgra[i] != pbgra[first] || pbgra[i + 1] != pbgra[first + 1] || pbgra[i + 2] != pbgra[first + 2] || pbgra[i + 3] != pbgra[first + 3])
				{
					return false;
				}
			}
		}
		return true;
	}

	private static bool WritePng(string bmpPath, string pngPath)
	{
		byte[] file = File.ReadAllBytes(bmpPath);
		int w = BitConverter.ToInt32(file, 18);
		int h = -BitConverter.ToInt32(file, 22);
		if (w <= 0 || h <= 0 || file.Length != BootCover.BmpBytes(w, h))
		{
			return false;
		}
		byte[] pixels = new byte[file.Length - 54];
		Buffer.BlockCopy(file, 54, pixels, 0, pixels.Length);
		BitmapSource source = BitmapSource.Create(w, h, 96.0, 96.0, PixelFormats.Bgra32, null, pixels, w * 4);
		PngBitmapEncoder png = new PngBitmapEncoder();
		png.Frames.Add(BitmapFrame.Create(source));
		using FileStream fs = File.Create(pngPath);
		png.Save(fs);
		return true;
	}

	// ---- Results ------------------------------------------------------------------------------------------------------

	private static string[] StateFiles()
	{
		string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer");
		return new[] { SettingsStore.SettingsPath, Profile.ProfilePath, TaskbarPins.PinsPath, Path.Combine(root, "shell-profile-state.json") };
	}

	private static string HashFiles(string[] files)
	{
		StringBuilder sb = new StringBuilder();
		foreach (string f in files)
		{
			try
			{
				sb.Append(File.Exists(f) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))) : "absent").Append(';');
			}
			catch (IOException)
			{
				sb.Append("locked;");
			}
		}
		return sb.ToString();
	}

	private static int ChildrenAlive()
	{
		lock (Children)
		{
			int alive = 0;
			foreach (Process p in Children)
			{
				try
				{
					if (!p.HasExited)
					{
						alive++;
					}
				}
				catch
				{
				}
			}
			return alive;
		}
	}

	private static void KillChildren()
	{
		lock (Children)
		{
			foreach (Process p in Children)
			{
				try
				{
					if (!p.HasExited)
					{
						p.Kill();
					}
				}
				catch
				{
				}
			}
		}
	}

	private static void WriteResults()
	{
		List<(string Name, bool Pass, string Detail)> checks;
		lock (Checks)
		{
			checks = Checks.ToList();
		}
		int pass = checks.Count(c => c.Pass);
		int fail = checks.Count - pass;
		StringBuilder sb = new StringBuilder();
		foreach (var c in checks)
		{
			sb.Append(c.Pass ? "PASS " : "FAIL ").Append(c.Name);
			if (c.Detail.Length > 0)
			{
				sb.Append("  (").Append(c.Detail.Replace("\r", " ").Replace("\n", " ")).Append(')');
			}
			sb.Append("\r\n");
		}
		sb.Append(FormattableString.Invariant($"SUMMARY pass={pass} fail={fail}\r\n\r\n"));
		lock (Notes)
		{
			foreach (string n in Notes)
			{
				sb.Append(n).Append("\r\n");
			}
		}
		File.WriteAllText(Path.Combine(_outDir, "report.txt"), sb.ToString());
		Dictionary<string, object> report = new Dictionary<string, object>
		{
			["pass"] = pass,
			["fail"] = fail,
			["checks"] = checks.Select(c => new Dictionary<string, object> { ["name"] = c.Name, ["pass"] = c.Pass, ["detail"] = c.Detail }).ToList()
		};
		File.WriteAllText(Path.Combine(_outDir, "result.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
	}

	// ---- Win32 --------------------------------------------------------------------------------------------------------

	[StructLayout(LayoutKind.Sequential)]
	private struct RECT
	{
		public int Left;

		public int Top;

		public int Right;

		public int Bottom;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct MSG
	{
		public nint hwnd;

		public uint message;

		public nint wParam;

		public nint lParam;

		public uint time;

		public int ptX;

		public int ptY;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct WNDCLASSEXW
	{
		public uint cbSize;

		public uint style;

		public nint lpfnWndProc;

		public int cbClsExtra;

		public int cbWndExtra;

		public nint hInstance;

		public nint hIcon;

		public nint hCursor;

		public nint hbrBackground;

		public string? lpszMenuName;

		public string lpszClassName;

		public nint hIconSm;
	}

	private delegate nint WndProcDelegate(nint hwnd, uint msg, nint wParam, nint lParam);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint FindWindowW(string? cls, string? title);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint FindWindowExW(nint parent, nint after, string? cls, string? title);

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint hwnd, out RECT rect);

	[DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
	private static extern int GetWindowLong(nint hwnd, int index);

	[DllImport("user32.dll")]
	private static extern int GetWindowTextLengthW(nint hwnd);

	[DllImport("user32.dll")]
	private static extern bool IsWindowVisible(nint hwnd);

	[DllImport("user32.dll")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")]
	private static extern nint GetWindow(nint hwnd, uint cmd);

	[DllImport("user32.dll")]
	private static extern bool PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);

	[DllImport("user32.dll")]
	private static extern bool PostThreadMessageW(uint thread, uint msg, nint wParam, nint lParam);

	[DllImport("kernel32.dll")]
	private static extern uint GetCurrentThreadId();

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
	private static extern nint GetModuleHandleW(string? name);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern ushort RegisterClassExW(ref WNDCLASSEXW wc);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint CreateWindowExW(int exStyle, string cls, string title, int style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);

	[DllImport("user32.dll")]
	private static extern nint DefWindowProcW(nint hwnd, uint msg, nint wParam, nint lParam);

	[DllImport("user32.dll")]
	private static extern bool ShowWindow(nint hwnd, int cmd);

	[DllImport("user32.dll")]
	private static extern bool DestroyWindow(nint hwnd);

	[DllImport("user32.dll")]
	private static extern int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);

	[DllImport("user32.dll")]
	private static extern nint DispatchMessageW(ref MSG msg);
}
