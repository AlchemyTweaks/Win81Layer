#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// The bar's pinned icons at the start, from a small file: boot\pin-icons.bin next to the exe (like the golden seed, and the
// stub reads it ahead). Extracting 15 icons takes 300 ms warm and up to 800 ms cold on the UI thread, and shell COM may not
// know the AppsFolder pins yet at a cold boot, which is what the +180 s re-resolve is for. So the first paint uses the pixels
// of the last session, at most 48 px on the long side (a bar icon is 24 DIP, 32 at Large): good up to 150-200% and enough
// until the AppLoader thread has the real icons and swaps them in (PinItem.Icon notifies). An entry counts only for the same
// pin (name and paths), the same source file (time and size), the same build and the same app icon setting; anything else
// means no hit and today's extraction for that pin. Letter tiles are never kept. Any failure means no cache, never an error.
// Layout: magic, version, header string, entry count, then key, stamp, width, height, Pbgra32 pixels per entry.
internal static class PinIconCache
{
	internal const int MaxPixels = 48;

	internal const string FileName = "pin-icons.bin";

	private const uint Magic = 0x31434950u;   // "PIC1"

	private const int Version = 1;

	private const int MaxEntries = 256;

	private const long MaxFileBytes = 8L * 1024L * 1024L;

	internal sealed class Entry
	{
		internal string Stamp = "";

		internal int Width;

		internal int Height;

		internal byte[] Pixels = Array.Empty<byte>();
	}

	private static readonly object Gate = new object();

	private static readonly Dictionary<string, BitmapSource> RealIcons = new Dictionary<string, BitmapSource>(StringComparer.Ordinal);

	private static volatile Dictionary<string, Entry>? _disk;

	private static bool _read;

	private static volatile bool _retired;

	internal static int Hits;

	internal static int Misses;

	internal static string FilePath => Path.Combine(BootCover.AssetDir, FileName);

	internal static string KeyOf(PinnedApp p)
	{
		return p.Name + "|" + p.IconPath + "|" + p.ExePath + "|" + p.LaunchPath;
	}

	// UI thread, first use only: a pin's picture from the last session, or null. After the bars are up (Retire) a pin that needs
	// an icon gets a real one: this is a start-up shortcut, not a second icon store.
	internal static ImageSource? TryGet(PinnedApp p)
	{
		if (_retired)
		{
			return null;
		}
		try
		{
			if (!_read)
			{
				_read = true;
				_disk = ReadFile(FilePath, Header());
			}
			if (_disk == null || !_disk.TryGetValue(KeyOf(p), out Entry? e) || !string.Equals(e.Stamp, SourceStamp(p), StringComparison.Ordinal))
			{
				Misses++;
				return null;
			}
			BitmapSource icon = BitmapSource.Create(e.Width, e.Height, 96.0, 96.0, PixelFormats.Pbgra32, null, e.Pixels, e.Width * 4);
			icon.Freeze();
			Hits++;
			return icon;
		}
		catch (Exception ex)
		{
			Logger.Log("[pin-icons] read failed: " + ex.Message);
			_disk = null;
			return null;
		}
	}

	// UI thread, when the first Activate is done.
	internal static void Retire()
	{
		_retired = true;
	}

	// A real icon this session (extracted, not from the file): what the next write keeps. Letter tiles do not come here.
	internal static void NoteReal(PinnedApp p, ImageSource icon)
	{
		if (icon is BitmapSource { IsFrozen: true } bitmap)
		{
			lock (Gate)
			{
				RealIcons[KeyOf(p)] = bitmap;
			}
		}
	}

	// On a worker. Writes the file when its content would change, atomically; pins with no real icon this session keep their
	// old entry while its source file is unchanged. True when it wrote.
	internal static bool WriteIfChanged(IReadOnlyList<PinnedApp> pins)
	{
		if (SettingsStore.ReadOnlyDiagnostics && BootCover.TestAssetDir == null)
		{
			return false;
		}
		if (BootCover.TestAssetDir == null)
		{
			SettingsGuard.ThrowIfReadOnly("pin icon cache");
		}
		Dictionary<string, Entry>? known = _disk;
		Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
		foreach (PinnedApp p in pins.Take(MaxEntries))
		{
			string key = KeyOf(p);
			BitmapSource? real;
			lock (Gate)
			{
				RealIcons.TryGetValue(key, out real);
			}
			Entry? entry = null;
			string stamp = SourceStamp(p);
			if (real != null)
			{
				entry = Encode(real, stamp);
			}
			else if (known != null && known.TryGetValue(key, out Entry? old) && string.Equals(old.Stamp, stamp, StringComparison.Ordinal))
			{
				entry = old;
			}
			if (entry != null)
			{
				entries[key] = entry;
			}
		}
		byte[] content = Serialize(Header(), entries);
		// What was just encoded is the known state now; the 256 px sources need not be kept for this any longer.
		_disk = entries;
		lock (Gate)
		{
			RealIcons.Clear();
		}
		string path = FilePath;
		if (File.Exists(path) && new FileInfo(path).Length == content.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(content))
		{
			return false;
		}
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllBytes(path + ".tmp", content);
		File.Move(path + ".tmp", path, overwrite: true);
		Logger.Log($"[pin-icons] {entries.Count} of {pins.Count} pins written, {content.Length} bytes");
		return true;
	}

	internal static Entry? Encode(BitmapSource source, string stamp)
	{
		int w = source.PixelWidth;
		int h = source.PixelHeight;
		if (w <= 0 || h <= 0)
		{
			return null;
		}
		BitmapSource scaled = source;
		if (Math.Max(w, h) > MaxPixels)
		{
			double f = (double)MaxPixels / Math.Max(w, h);
			scaled = new TransformedBitmap(source, new ScaleTransform(f, f));
		}
		BitmapSource converted = scaled.Format == PixelFormats.Pbgra32 ? scaled : new FormatConvertedBitmap(scaled, PixelFormats.Pbgra32, null, 0.0);
		w = converted.PixelWidth;
		h = converted.PixelHeight;
		byte[] pixels = new byte[w * h * 4];
		converted.CopyPixels(pixels, w * 4, 0);
		return new Entry { Stamp = stamp, Width = w, Height = h, Pixels = pixels };
	}

	// The build and the setting that decide what an icon looks like.
	internal static string Header()
	{
		string dll = Path.Combine(AppContext.BaseDirectory, "Win81Layer.dll");
		string build = "";
		try
		{
			FileInfo f = new FileInfo(dll);
			build = f.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture) + "-" + f.Length.ToString(CultureInfo.InvariantCulture);
		}
		catch
		{
		}
		return build + "|" + SettingsStore.FastSnapshot.Replace81AppIcons + IconSets.Stamp(SettingsStore.FastSnapshot);
	}

	// The file the picture came from, by time and size. Empty for a pin with no such file (an AppsFolder app): name and paths
	// alone then decide, and the swap to the real icon after the start corrects it.
	internal static string SourceStamp(PinnedApp p)
	{
		foreach (string? candidate in new[] { p.IconPath, p.ExePath, p.LaunchPath })
		{
			if (string.IsNullOrWhiteSpace(candidate))
			{
				continue;
			}
			try
			{
				string path = Environment.ExpandEnvironmentVariables(candidate.Trim());
				int comma = path.LastIndexOf(',');
				if (comma > 2)
				{
					path = path.Substring(0, comma);
				}
				path = path.Trim('"');
				if (path.StartsWith("\\\\", StringComparison.Ordinal) || path.IndexOf(':') != 1)
				{
					continue;   // a network path must not stall the UI thread; shell: names are not files
				}
				FileInfo f = new FileInfo(path);
				if (f.Exists)
				{
					return path + "@" + f.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture) + "-" + f.Length.ToString(CultureInfo.InvariantCulture);
				}
			}
			catch
			{
			}
		}
		return "";
	}

	internal static byte[] Serialize(string header, IReadOnlyDictionary<string, Entry> entries)
	{
		using MemoryStream ms = new MemoryStream(64 * 1024);
		using BinaryWriter w = new BinaryWriter(ms, Encoding.UTF8);
		w.Write(Magic);
		w.Write(Version);
		w.Write(header);
		w.Write(entries.Count);
		foreach (KeyValuePair<string, Entry> kv in entries.OrderBy(k => k.Key, StringComparer.Ordinal))
		{
			w.Write(kv.Key);
			w.Write(kv.Value.Stamp);
			w.Write(kv.Value.Width);
			w.Write(kv.Value.Height);
			w.Write(kv.Value.Pixels);
		}
		w.Flush();
		return ms.ToArray();
	}

	// Null for anything that is not exactly what this build writes.
	internal static Dictionary<string, Entry>? ReadFile(string path, string header)
	{
		try
		{
			FileInfo info = new FileInfo(path);
			if (!info.Exists || info.Length > MaxFileBytes)
			{
				return null;
			}
			using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			using BinaryReader r = new BinaryReader(fs, Encoding.UTF8);
			if (r.ReadUInt32() != Magic || r.ReadInt32() != Version || !string.Equals(r.ReadString(), header, StringComparison.Ordinal))
			{
				return null;
			}
			int count = r.ReadInt32();
			if (count < 0 || count > MaxEntries)
			{
				return null;
			}
			Dictionary<string, Entry> entries = new Dictionary<string, Entry>(count, StringComparer.Ordinal);
			for (int i = 0; i < count; i++)
			{
				string key = r.ReadString();
				string stamp = r.ReadString();
				int w = r.ReadInt32();
				int h = r.ReadInt32();
				if (w <= 0 || h <= 0 || w > MaxPixels || h > MaxPixels)
				{
					return null;
				}
				byte[] pixels = r.ReadBytes(w * h * 4);
				if (pixels.Length != w * h * 4)
				{
					return null;
				}
				entries[key] = new Entry { Stamp = stamp, Width = w, Height = h, Pixels = pixels };
			}
			return entries;
		}
		catch
		{
			return null;
		}
	}

	// QA only: as at process start.
	internal static void QaReset()
	{
		lock (Gate)
		{
			RealIcons.Clear();
		}
		_disk = null;
		_read = false;
		_retired = false;
		Hits = 0;
		Misses = 0;
	}
}
