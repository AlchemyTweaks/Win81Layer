#nullable enable

using System;

namespace Win81Layer;

// The first opening of the task manager, of a file window and of PC settings after a start of the shell took three to four times as long as any
// other: code, styles and fonts that had not been needed yet. Each is made once beforehand, without being shown, when nobody
// is at the PC; what they took is then given back like after any closing (AfterWindow).
internal static class FirstOpenings
{
	internal const long AfterStartMs = 25000L;

	internal const long PauseMs = 4000L;

	internal const int Steps = 3;

	private static int _step;

	// spare: neither on battery nor a small PC, where the memory is worth more than the moment.
	internal static bool Due(int step, long upMs, long inputIdleMs, bool busy, bool spare) => step < Steps && spare && !busy && upMs >= AfterStartMs && inputIdleMs >= PauseMs;

	// Shell upkeep, UI thread: at most one of them each time.
	internal static void Tick(long inputIdleMs, Func<bool> surfaceOpen, StartScreen? start)
	{
		if (_step >= Steps || SettingsStore.ReadOnlyDiagnostics || PerfProbe.Active || !Due(_step, BootTimeline.UptimeMs, inputIdleMs, surfaceOpen() || Slipstream.Playing || ActivityWindow.IsOpen || PcSettingsWindow.IsOpen || FilesWindow.IsOpen, !Lite.On))
		{
			return;
		}
		switch (_step++)
		{
		case 0:
			ActivityWindow.Rehearse();
			break;
		case 1:
			if (FileBrowser.On)
			{
				FilesWindow.Rehearse();
			}
			break;
		default:
			PcSettingsWindow.Rehearse(start);
			break;
		}
	}
}
