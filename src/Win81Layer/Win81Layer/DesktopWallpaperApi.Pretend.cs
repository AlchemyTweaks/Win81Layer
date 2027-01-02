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

		internal bool TakesNothing, Slides;

		// Whether Windows takes a picture for a screen that is not connected.
		internal bool TakesAway = true;

		// The screens with a picture assigned to them alone: only these stay in Windows' list while they are not connected.
		private readonly HashSet<string> _alone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		// Windows' own copies: the name of a picture, and the file that holds what was made of it.
		internal readonly Dictionary<string, string> Cached = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

		private string[] Listed => On.Keys.Where(k => !Away.Contains(k) || _alone.Contains(k)).ToArray();

		private string[] Here => On.Keys.Where(k => !Away.Contains(k)).ToArray();

		internal string Said => string.Join(" ", On.Select(p => p.Key + "=" + (p.Value.Length == 0 ? "-" : Path.GetFileName(p.Value))));

		private string? _common;

		// A screen is connected again: it shows the picture assigned to it alone, or the one last set for all.
		internal void Back(string id)
		{
			Away.Remove(id);
			if (!_alone.Contains(id))
			{
				On[id] = _common ?? On[id];
			}
		}

		internal bool All(string path)
		{
			_alone.Clear();
			_common = path;
			foreach (string id in Here)
			{
				On[id] = path;
			}
			return true;
		}

		// Something that happens while a picture is being set.
		internal Action? Meanwhile;

		public void SetWallpaper(string? monitorId, string wallpaper)
		{
			Meanwhile?.Invoke();
			if (TakesNothing || (wallpaper.Length == 0 ? !TakesNone : !File.Exists(wallpaper)))
			{
				throw new FileNotFoundException("no such picture");
			}
			if (monitorId == null)
			{
				All(wallpaper);
				return;
			}
			if (Away.Contains(monitorId) && !TakesAway)
			{
				throw new ArgumentException("not connected");
			}
			On[monitorId] = wallpaper;
			_alone.Add(monitorId);
		}

		public string GetWallpaper(string? monitorId) => monitorId == null ? "" : On[monitorId];

		public string GetMonitorDevicePathAt(uint monitorIndex) => Listed[(int)monitorIndex];

		public uint GetMonitorDevicePathCount() => (uint)Listed.Length;

		RECT IDesktopWallpaper.GetMonitorRECT(string monitorId) => Away.Contains(monitorId) ? default : new RECT { Left = 1920 * Array.IndexOf(On.Keys.ToArray(), monitorId), Right = 1920 * (Array.IndexOf(On.Keys.ToArray(), monitorId) + 1), Bottom = 1080 };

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

		public int GetStatus() => Slides ? DssSlideshow : 0;

		public void Enable(bool enable)
		{
		}
	}
}
