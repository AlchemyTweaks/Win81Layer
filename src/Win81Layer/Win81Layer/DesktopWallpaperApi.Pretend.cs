#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Win81Layer;

// A desktop that is only thought of, for the tests: screens with names, a picture on each, and the manners of Windows' own (a
// file that is not there is refused). While it is set nothing of the real desktop is read or changed.
internal static partial class DesktopWallpaperApi
{
	private static PretendDesk? s_pretend;

	internal static IDisposable Pretend(out PretendDesk desk)
	{
		desk = s_pretend = new PretendDesk();
		return new Ending();
	}

	// No picture on any screen (for the tests in a virtual machine).
	internal static void SetPlain()
	{
		GuardWrites();
		Everywhere("");
	}

	private sealed class Ending : IDisposable
	{
		public void Dispose() => s_pretend = null;
	}

	internal sealed class PretendDesk : IDesktopWallpaper
	{
		internal readonly Dictionary<string, string> On = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

		internal readonly HashSet<string> Away = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		internal uint Colour;

		internal int Place = PositionFill;

		internal bool TakesNone;

		private string[] Here => On.Keys.Where(k => !Away.Contains(k)).ToArray();

		internal string Said => string.Join(" ", On.Select(p => p.Key + "=" + (p.Value.Length == 0 ? "-" : Path.GetFileName(p.Value))));

		internal bool All(string path)
		{
			foreach (string id in Here)
			{
				On[id] = path;
			}
			return true;
		}

		public void SetWallpaper(string? monitorId, string wallpaper)
		{
			if (wallpaper.Length == 0 ? !TakesNone : !File.Exists(wallpaper))
			{
				throw new FileNotFoundException("no such picture");
			}
			if (monitorId == null)
			{
				All(wallpaper);
				return;
			}
			On[monitorId] = wallpaper;
		}

		public string GetWallpaper(string? monitorId) => monitorId == null ? "" : On[monitorId];

		public string GetMonitorDevicePathAt(uint monitorIndex) => On.Keys.ElementAt((int)monitorIndex);

		public uint GetMonitorDevicePathCount() => (uint)On.Count;

		RECT IDesktopWallpaper.GetMonitorRECT(string monitorId) => Away.Contains(monitorId) ? throw new InvalidOperationException("not connected") : new RECT { Left = 1920 * Array.IndexOf(On.Keys.ToArray(), monitorId), Right = 1920 * (Array.IndexOf(On.Keys.ToArray(), monitorId) + 1), Bottom = 1080 };

		public void SetBackgroundColor(uint color) => Colour = color;

		public uint GetBackgroundColor() => Colour;

		public void SetPosition(int position) => Place = position;

		public int GetPosition() => Place;

		public void SetSlideshow(IntPtr items)
		{
		}

		public IntPtr GetSlideshow() => IntPtr.Zero;

		public void SetSlideshowOptions(int options, uint slideshowTick)
		{
		}

		public void GetSlideshowOptions(out int options, out uint slideshowTick) => (options, slideshowTick) = (0, 0u);

		public void AdvanceSlideshow(string? monitorId, int direction)
		{
		}

		public int GetStatus() => 0;

		public void Enable(bool enable)
		{
		}
	}
}
