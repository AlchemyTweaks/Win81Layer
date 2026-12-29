using System;

namespace Win81Layer;

public static class OsdService
{
	private static OsdWindow? _osd;

	private static LevelCard? _card;

	// With the menu bar the card stands below its right end, as on a Mac; else in the middle of the screen.
	private static LevelCard? Card => Look.Premium && TaskbarWindow.WantsMenuBar(SettingsStore.FastSnapshot) ? _card ??= new LevelCard() : null;

	private static OsdWindow Instance => _osd ?? (_osd = new OsdWindow());

	public static void ShowVolume(int pct, bool muted)
	{
		try
		{
			if (Card is LevelCard card)
			{
				card.ShowVolume(pct, muted);
				return;
			}
			Instance.ShowVolume(pct, muted);
		}
		catch (Exception ex)
		{
			Logger.Log("OSD volume: " + ex.Message);
		}
	}

	public static void ShowBrightness(int pct)
	{
		try
		{
			if (Card is LevelCard card)
			{
				card.ShowBrightness(pct);
				return;
			}
			Instance.ShowBrightness(pct);
		}
		catch (Exception ex)
		{
			Logger.Log("OSD brightness: " + ex.Message);
		}
	}
}
