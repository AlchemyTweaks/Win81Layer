#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Threading;

namespace Win81Layer;

// The shell's side of the boot cover. Win81Boot.exe (src\Win81Boot, its own scheduled task) puts a picture of the desktop
// and our taskbar over every monitor from the first moment of the sign-in, and waits here: this class tells it when the
// bars are really up and Explorer's taskbar is gone (the named ready event), on every startup path, so the cover never
// waits for its deadline when it does not have to. BootCover.Assets.cs writes what the stub shows and reads.
internal static partial class BootCover
{
	internal const string CoverWindowClass = "Win81BootCover";

	internal const string ReadyEventName = "Local\\Win81Layer.ShellReady";

	internal const string StubFileName = "Win81Boot.exe";

	// Only --bootcovertest sets these two: the folder it may write to and the event it may signal. Under read-only
	// diagnostics nothing else is ever touched, so no test can end a real cover or rewrite the real files.
	internal static string? TestAssetDir;

	internal static string? ReadyEventNameOverride;

	// Next to the exe, like the golden seed: %LOCALAPPDATA%\Win81Layer can be locked by the antivirus during the boot storm.
	internal static string AssetDir => TestAssetDir ?? Path.Combine(AppContext.BaseDirectory, "boot");

	internal static string StubPath => Path.Combine(AppContext.BaseDirectory, StubFileName);

	private static int _signalled;

	private static EventWaitHandle? _readyEvent;

	private static BootReadyGate? _gate;

	internal static bool Signalled => Volatile.Read(ref _signalled) != 0;

	// Idempotent, any thread, never throws. The handle stays open for the life of the process: a stub started later (a
	// second sign-in task, by hand) then finds the event signalled and exits at once. shellUp: false for the supervisor's
	// stand-down, which ends the cover because no shell is coming, so the stub's count of such sign-ins stays.
	internal static void SignalReady(string reason, bool shellUp = true)
	{
		try
		{
			string? name = ReadyEventNameOverride;
			if (SettingsStore.ReadOnlyDiagnostics && name == null)
			{
				return;
			}
			if (Interlocked.Exchange(ref _signalled, 1) != 0)
			{
				return;
			}
			BootTimeline.Mark("ready signalled");
			BootTimeline.ScheduleShellFlushes();
			EventWaitHandle ready = new EventWaitHandle(false, EventResetMode.ManualReset, name ?? ReadyEventName);
			ready.Set();
			_readyEvent = ready;
			Logger.Log("[boot-cover] ready signalled: " + reason);
			if (shellUp)
			{
				LastStart.Ready();
				TrayHostService.BarsUp();
				ThreadPool.QueueUserWorkItem(delegate { CaptureReadyModules(); ClearTimeouts(); });
			}
		}
		catch (Exception ex)
		{
			Logger.Log("[boot-cover] ready signal failed: " + ex.Message);
		}
	}

	internal const string TimeoutsFileName = "timeouts";

	// The stub's count of covers that ended with no shell: a shell has come up, so the next cover is welcome. Off the UI thread,
	// the antivirus can hold any file at sign-in. A test's signal only ever reaches its own folder.
	private static void ClearTimeouts()
	{
		try
		{
			if (!SettingsStore.ReadOnlyDiagnostics || TestAssetDir != null)
			{
				File.Delete(Path.Combine(AssetDir, TimeoutsFileName));
			}
		}
		catch (Exception ex)
		{
			Logger.Log("[boot-cover] timeouts file not deleted: " + ex.Message);
		}
	}

	// QA only: lets a test signal its own event again.
	internal static void QaResetSignal()
	{
		Interlocked.Exchange(ref _signalled, 0);
		try
		{
			_readyEvent?.Dispose();
		}
		catch
		{
		}
		_readyEvent = null;
	}

	// UI thread, right after the taskbar's Activate returned. ContentRendered is posted at Input priority, so it cannot
	// have fired yet (the first frames are rendered synchronously and nothing pumps until the UI thread returns), and it
	// lands on the first turn on which the bars can take a click: the cover's duration is the time to interactive.
	internal static void OnBarsCreated(TaskbarManager manager)
	{
		try
		{
			IReadOnlyList<TaskbarWindow> bars = manager.Bars;
			BootReadyGate gate = new BootReadyGate(bars.Count, AppBar.NativeSecondariesExpected());
			_gate = gate;
			// The bounds count from the first turn after OnStartup, which the bars are now built inside: its length says nothing
			// about Explorer. Once the timer has fired at all, every earlier Input turn (so ContentRendered) has been served.
			Stopwatch elapsed = new Stopwatch();
			DispatcherTimer poll = new DispatcherTimer(DispatcherPriority.Background)
			{
				Interval = TimeSpan.FromMilliseconds(50L)
			};
			void Look()
			{
				try
				{
					if (gate.Done)
					{
						return;
					}
					elapsed.Start();
					bool hidden = AppBar.NativeBarsHidden(out bool primaryFound, out int secondaries);
					if (!hidden && primaryFound)
					{
						// Explorer may have just shown it, or not have got to the first hide yet. Quietly: this runs every 50 ms.
						AppBar.HideNativeTaskbar();
					}
					string? reason = gate.Evaluate(primaryFound, hidden, AppBar.NativeAllSeenVisible(), elapsed.ElapsedMilliseconds, secondaries);
					if (reason != null)
					{
						poll.Stop();
						SignalReady(reason);
					}
				}
				catch (Exception ex)
				{
					poll.Stop();
					SignalReady("gate failed: " + ex.Message);
				}
			}
			for (int i = 0; i < bars.Count; i++)
			{
				int index = i;
				TaskbarWindow bar = bars[i];
				EventHandler? rendered = null;
				rendered = delegate
				{
					bar.ContentRendered -= rendered;
					BootTimeline.Mark("bar ContentRendered", index);
					gate.BarRendered(index);
					Look();   // the turn the bars can take a click, ahead of the Background work queued at the start
				};
				bar.ContentRendered += rendered;
			}
			poll.Tick += delegate
			{
				Look();
			};
			poll.Start();
		}
		catch (Exception ex)
		{
			SignalReady("gate not started: " + ex.Message);
		}
	}

	// Queued at the lowest priority on every startup path. It serves the paths without bars (TaskbarEnabled off, an Activate
	// that never ran); once a gate runs the gate decides, and it has its own time bounds.
	internal static void IdleFallback()
	{
		if (_gate == null)
		{
			SignalReady("idle fallback");
		}
	}
}

// When the cover may go. Pure: inputs only, no clock and no Win32, so --bootcovertest drives every case.
internal sealed class BootReadyGate
{
	internal const long BarsBoundMs = 2000L;

	internal const long NativeBoundMs = 3000L;

	internal const long NoExplorerBoundMs = 6000L;

	internal const long NativeSettleMs = 1500L;

	private readonly bool[] _rendered;

	private int _renderedCount;

	private bool _done;

	private readonly int _secondariesExpected;

	private int _nativeFound;

	private long _foundAtMs = -1L;

	internal BootReadyGate(int barsExpected, int secondariesExpected = 0)
	{
		_rendered = new bool[Math.Max(barsExpected, 0)];
		_secondariesExpected = Math.Max(secondariesExpected, 0);
	}

	internal bool Done => _done;

	internal void BarRendered(int index)
	{
		if (index >= 0 && index < _rendered.Length && !_rendered[index])
		{
			_rendered[index] = true;
			_renderedCount++;
		}
	}

	// The reason to signal, once; null while it waits. "Hidden" is only true with Explorer's taskbar found: before Explorer
	// is up there is nothing to have hidden yet, and a bar that shows after the cover has gone is what this is here to stop. For
	// the same reason a bar Explorer has created and not shown yet does not count: it looks hidden too. So hidden is believed
	// once all of Explorer's bars are there and each has been seen visible (its first show is behind it), or the newest of them
	// has been there for NativeSettleMs. seenVisible: every bar there is now was seen visible. The settle counts from the newest
	// bar found, so a tray found late still gets its first show waited out; a machine that never gets the secondaries it was
	// expected to have ends on the bound.
	internal string? Evaluate(bool primaryFound, bool nativeHidden, bool seenVisible, long elapsedMs, int secondariesFound = 0)
	{
		if (_done)
		{
			return null;
		}
		int found = primaryFound ? 1 + Math.Max(secondariesFound, 0) : 0;
		if (found > _nativeFound)
		{
			_nativeFound = found;
			_foundAtMs = elapsedMs;
		}
		bool settled = primaryFound && elapsedMs - _foundAtMs >= NativeSettleMs;
		bool allThere = primaryFound && secondariesFound >= _secondariesExpected;
		string? reason = null;
		if (_rendered.Length == 0)
		{
			reason = "no bars";
		}
		else if (_renderedCount < _rendered.Length)
		{
			if (elapsedMs >= BarsBoundMs)
			{
				reason = "bars-timeout";
			}
		}
		else if (allThere && nativeHidden && (seenVisible || settled))
		{
			reason = "bars up";
		}
		else if (primaryFound ? settled && elapsedMs >= NativeBoundMs : elapsedMs >= NoExplorerBoundMs)
		{
			reason = "native-not-confirmed";
		}
		_done = reason != null;
		return reason;
	}
}
