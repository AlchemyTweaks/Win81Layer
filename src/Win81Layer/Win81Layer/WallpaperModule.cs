#nullable enable

using System.IO;

namespace Win81Layer;

// The desktop picture of Windows 8.1, where this PC has it. What was there is noted and put back by OwnArt, as with our own pictures.
public static class WallpaperModule
{
	public static bool AssetAvailable => File.Exists(OwnArt.EightPicture);

	public static bool Apply()
	{
		if (!AssetAvailable)
		{
			Logger.Log("Win8.1 wallpaper: the picture is missing");
			return false;
		}
		return Told("applied", OwnArt.SetFile(OwnArt.EightPicture));
	}

	// (the user's own picture may be on a network drive that does not answer: not on the thread of a window)
	public static bool Revert() => !OwnArt.CanPutBack || Told("taken back", OwnArt.PutBack());

	private static bool Told(string what, string no)
	{
		Logger.Log("Win8.1 wallpaper " + (no.Length == 0 ? what : "not " + what + ": " + no));
		return no.Length == 0;
	}
}
