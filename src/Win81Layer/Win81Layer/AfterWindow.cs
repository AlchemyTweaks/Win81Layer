#nullable enable

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Win81Layer;

// The task manager or PC settings was closed, or a window that stays open gave the graphics card back. The shell allocates too
// little afterwards for a collection to come by itself, so what the window took would stay for as long as the shell runs. It is
// given back once, at the first short pause of the mouse and the keyboard: the collection stops every managed thread for about
// 20 ms, the one with the mouse hook too.
internal static class AfterWindow
{
	internal const long PauseMs = 1500L;

	internal const int Tries = 60;

	private const long InUseMs = 10000L;

	private static DispatcherTimer? _wait;

	private static int _tried;

	// UI thread
	internal static void Closed()
	{
		if (SettingsStore.ReadOnlyDiagnostics || PerfProbe.Active)
		{
			return;
		}
		_tried = 0;
		if (_wait == null)
		{
			_wait = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1.0) };
			_wait.Tick += delegate
			{
				// A window that is only open does not stand in the way: a file window often stays open all day, and until it closed
				// nothing came back. One that somebody works in does.
				bool open = ActivityWindow.IsOpen || PcSettingsWindow.IsOpen || FilesWindow.IsOpen;
				Next next = Slipstream.Playing ? Next.Later : Decide(open && RenderDevice.InUse(InUseMs), IdleMaintenance.Live?.Busy ?? false, ShellClock.InputIdleMs(), ++_tried);   // (a gamepad is no input for Windows: a game looks like a pause)
				if (next == Next.Wait)
				{
					return;
				}
				_wait.Stop();
				if (next == Next.Now)
				{
					LetIndexGo();
					_ = GiveBack(pages: !open);   // (the pages of an open window would only have to come back one by one)
				}
				else if (next == Next.Later || open)
				{
					IdleMaintenance.Live?.NoteFreed();
				}
			};
		}
		_wait.Stop();
		_wait.Start();
	}

	// PC settings asks for the index only when it opens: taken away under it, its search would wait for ever.
	internal static bool LetIndexGo() => SystemSearchIndex.MaybeRelease(Environment.TickCount64 + SystemSearchIndex.ReleaseAfterMs, inUse: PcSettingsWindow.IsOpen);   // (back from its file in 50 ms, off this thread)

	internal enum Next
	{
		Wait,
		Now,
		Later,   // no pause in a minute: with the usual upkeep, once nobody is at the PC
		Never    // it is open again, and will be closed again (with the usual upkeep, should that take long)
	}

	internal static Next Decide(bool open, bool busy, long inputIdleMs, int tried) => open ? Next.Never : !busy && inputIdleMs >= PauseMs ? Next.Now : tried >= Tries ? Next.Later : Next.Wait;

	// UI thread. In this order: the collection finds the closed window, the next drawing passes let go of its picture, and only
	// then are there free pages in the heaps.
	internal static async Task GiveBack(bool test = false, bool pages = true)
	{
		try
		{
			long before = Environment.WorkingSet, held = Private();
			await Task.Run(delegate
			{
				GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
				GC.WaitForPendingFinalizers();
			});
			for (int i = 0; i < 3; i++)
			{
				Application.Current.Windows.Cast<Window>().Where(w => w.IsVisible && w.ActualWidth > 0.0).MinBy(w => w.ActualWidth * w.ActualHeight)?.InvalidateVisual();
				await Task.Delay(150);
			}
			await Task.Run(delegate
			{
				if (test || ShellClock.InputIdleMs() >= PauseMs)
				{
					GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);   // what the finalizers have let go of
				}
				NativeShell.TrimSelf(pages);
			});
			IdleMaintenance.Live?.NoteCompacted();
			Logger.Log($"[idle] a window was closed: private {held / 1048576} -> {Private() / 1048576} MB, in memory {before / 1048576} -> {Environment.WorkingSet / 1048576} MB");
		}
		catch (Exception ex)
		{
			Logger.Log("[idle] after a window: " + ex.Message);
		}
	}

	internal static long Private()
	{
		using System.Diagnostics.Process own = System.Diagnostics.Process.GetCurrentProcess();
		return own.PrivateMemorySize64;
	}
}
