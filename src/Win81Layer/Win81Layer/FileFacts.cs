#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace Win81Layer;

// What a file says about itself, for the details: how large a picture is, how long a film or a song, who made a program. Windows
// reads it, in the words of the user's own language; only where the reader is one of Windows' own, so that nothing of another
// program is brought into the launcher.
internal static class FileFacts
{
	private static readonly (string Name, string Of)[] Pictures = { ("Dimensions", "System.Image.Dimensions"), ("Taken", "System.Photo.DateTaken"), ("Camera", "System.Photo.CameraModel") };

	private static readonly (string Name, string Of)[] Films = { ("Length", "System.Media.Duration"), ("Width", "System.Video.FrameWidth"), ("Height", "System.Video.FrameHeight"), ("Pictures a second", "System.Video.FrameRate") };

	private static readonly (string Name, string Of)[] Songs = { ("Title", "System.Title"), ("Artist", "System.Music.DisplayArtist"), ("Album", "System.Music.AlbumTitle"), ("Length", "System.Media.Duration"), ("Bit rate", "System.Audio.EncodingBitrate") };

	private static (string, string)[]? For(string ext) => ext.ToLowerInvariant() switch
	{
		".jpg" or ".jpeg" or ".jfif" or ".png" or ".gif" or ".bmp" or ".tif" or ".tiff" or ".webp" or ".heic" or ".avif" or ".cr2" or ".nef" or ".arw" or ".dng" => Pictures,
		".mp4" or ".m4v" or ".mov" or ".mkv" or ".avi" or ".wmv" or ".webm" or ".mts" => Films,
		".mp3" or ".m4a" or ".flac" or ".wav" or ".wma" or ".aac" or ".ogg" or ".opus" => Songs,
		_ => null
	};

	private static bool Program(string ext) => ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) || ext.Equals(".dll", StringComparison.OrdinalIgnoreCase);

	internal static bool Some(string ext) => Program(ext) || For(ext) != null;

	internal static (string, string)[] Of(string path)
	{
		string ext = System.IO.Path.GetExtension(path);
		List<(string, string)> facts = new List<(string, string)>();
		try
		{
			if (Program(ext))
			{
				FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
				facts.Add(("Is", (v.FileDescription ?? "").Trim()));
				facts.Add(("Version", (v.FileVersion ?? "").Trim()));
				facts.Add(("Made by", (v.CompanyName ?? "").Trim()));
			}
			else if (For(ext) is { } asked && Own(ext))
			{
				Guid iid = typeof(IPropertyStore).GUID;
				if (SHGetPropertyStoreFromParsingName(path, 0, 0x40, ref iid, out IPropertyStore store) < 0)   // GPS_BESTEFFORT
				{
					return Array.Empty<(string, string)>();
				}
				try
				{
					foreach ((string name, string of) in asked)
					{
						if (Read(store, of) is { Length: > 0 } s)
						{
							facts.Add((name, s));
						}
					}
				}
				finally
				{
					Marshal.ReleaseComObject(store);   // (it holds the file)
				}
				// the two sides of a film as one
				int w = facts.FindIndex(f => f.Item1 == "Width"), h = facts.FindIndex(f => f.Item1 == "Height");
				if (w >= 0 && h == w + 1)
				{
					facts[w] = ("Dimensions", facts[w].Item2 + " x " + facts[h].Item2);
					facts.RemoveAt(h);
				}
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Files: facts: " + ex.Message);
		}
		return facts.Where(f => f.Item2.Length > 0).ToArray();
	}

	private static string? Read(IPropertyStore store, string name)
	{
		if (PSGetPropertyKeyFromName(name, out PROPERTYKEY key) < 0)
		{
			return null;
		}
		PROPVARIANT v = default;
		try
		{
			if (store.GetValue(ref key, ref v) < 0 || v.vt == 0 || PSFormatForDisplayAlloc(ref key, ref v, 0, out nint text) < 0)
			{
				return null;
			}
			string? s = Marshal.PtrToStringUni(text);
			Marshal.FreeCoTaskMem(text);
			return s == null ? null : new string(s.Where(c => c is not ('\u200E' or '\u200F' or (>= '\u202A' and <= '\u202E'))).ToArray()).Trim();   // (marks for the way of writing)
		}
		finally
		{
			PropVariantClear(ref v);
		}
	}

	private static readonly Dictionary<string, bool> Owns = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

	// Whether what reads this kind of file is Windows' own.
	private static bool Own(string ext)
	{
		lock (Owns)
		{
			if (!Owns.TryGetValue(ext, out bool own))
			{
				using Microsoft.Win32.RegistryKey? k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\PropertySystem\PropertyHandlers\" + ext);
				using Microsoft.Win32.RegistryKey? s = k?.GetValue(null) is string id ? Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"CLSID\" + id + @"\InprocServer32") : null;
				string file = Environment.ExpandEnvironmentVariables(s?.GetValue(null) as string ?? "").Trim('"');
				Owns[ext] = own = file.StartsWith(Environment.SystemDirectory + "\\", StringComparison.OrdinalIgnoreCase) || (file.Length > 0 && !file.Contains('\\'));
			}
			return own;
		}
	}

	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	private struct PROPERTYKEY
	{
		public Guid Set;
		public uint Id;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct PROPVARIANT
	{
		public ushort vt, a, b, c;
		public nint p, q;
	}

	[ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IPropertyStore
	{
		[PreserveSig] int GetCount(out uint count);
		[PreserveSig] int GetAt(uint i, out PROPERTYKEY key);
		[PreserveSig] int GetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHGetPropertyStoreFromParsingName(string path, nint context, uint flags, ref Guid what, out IPropertyStore store);
	[DllImport("propsys.dll", CharSet = CharSet.Unicode)] private static extern int PSGetPropertyKeyFromName(string name, out PROPERTYKEY key);
	[DllImport("propsys.dll")] private static extern int PSFormatForDisplayAlloc(ref PROPERTYKEY key, ref PROPVARIANT value, uint flags, out nint text);
	[DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT v);
}
