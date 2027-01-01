#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Win81Layer;

// What may be left out of Defender's checks, and what not.
internal static class DefendRules
{
	internal static string Plain(string path)
	{
		string p = path.Trim().Replace('/', '\\');
		if (p.StartsWith("\\\\?\\", StringComparison.Ordinal))
		{
			p = p.StartsWith("\\\\?\\UNC\\", StringComparison.OrdinalIgnoreCase) ? "\\\\" + p.Substring(8) : p.Substring(4);
		}
		return p.Length > 3 ? p.TrimEnd('\\') : p;
	}

	// Is "inside" this folder, or something in it?
	internal static bool In(string inside, string folder)
	{
		folder = folder.TrimEnd('\\');
		return folder.Length > 0 && inside.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && (inside.Length == folder.Length || inside[folder.Length] == '\\');
	}

	// Of the entries of a list the one that leaves this path out: itself first, then the nearest folder above it.
	internal static string? By(string path, IReadOnlyList<string> list)
	{
		if (list.Count == 0)
		{
			return null;
		}
		string p = Plain(path);
		string? best = null;
		foreach (string e in list)
		{
			// (entries with * or % are somebody's own patterns: what they mean is left to Defender)
			if (e.Contains('*') || e.Contains('?') || e.Contains('%') || !In(p, e))
			{
				continue;
			}
			if (best == null || e.TrimEnd('\\').Length > best.TrimEnd('\\').Length)
			{
				best = e;
			}
		}
		return best;
	}

	internal static bool Same(string a, string b) => string.Equals(Plain(a), Plain(b), StringComparison.OrdinalIgnoreCase);

	// Null: it may be left out. Otherwise the reason, in words for the user.
	internal static string? Why(string path, DefendPlaces places, Func<string, bool>? far = null)
	{
		string p = Plain(path);
		if (p.StartsWith("\\\\", StringComparison.Ordinal))
		{
			return "This is on the network. Defender's list is for places on this PC.";
		}
		if (p.Length < 3 || p[1] != ':' || p[2] != '\\' || !char.IsAsciiLetter(p[0]) || p.Substring(2).Contains(':') || p.Split('\\').Any(x => x is "." or "..") || p.Any(char.IsControl))
		{
			return "This is not a file or a folder on a drive.";
		}
		if (p.IndexOfAny(new[] { '%', '*', '?', '|' }) >= 0)
		{
			return "Its name has a % in it, which Defender reads as something else.";
		}
		if (p.Length == 3)
		{
			return $"{p} is a whole drive. Defender would find nothing on it any more. Choose a folder in it.";
		}
		if ((far ?? Far)(p))
		{
			return "This is on the network. Defender's list is for places on this PC.";
		}
		if (In(p, places.Windows))
		{
			return "This belongs to Windows itself. Defender has to go on checking it.";
		}
		if (In(places.Windows, p))
		{
			return "Windows itself is in it. Defender has to go on checking that.";
		}
		foreach ((string whole, string name) in places.Whole)
		{
			if (In(whole, p))
			{
				return Same(whole, p) ? $"{name} as a whole is where harmful files arrive or hide first. Choose a folder or a file in it." : $"{name} is in it, and that is where harmful files arrive or hide first. Choose a smaller folder.";
			}
		}
		// the other users of this PC: their folders are not ours to open either
		if (places.Profiles.Length > 3 && In(p, places.Profiles))
		{
			string[] parts = p.Substring(Plain(places.Profiles).Length).Split('\\', StringSplitOptions.RemoveEmptyEntries);
			if (parts.Length < 2)
			{
				return "This is the whole folder of a user. Choose a folder or a file in it.";
			}
			if (parts.Length == 2 && parts[1].ToLowerInvariant() is "downloads" or "desktop" or "documents" or "appdata")
			{
				return $"{parts[1]} as a whole is where harmful files arrive or hide first. Choose a folder or a file in it.";
			}
		}
		return null;
	}

	private static bool Far(string path)
	{
		try
		{
			return new DriveInfo(path.Substring(0, 3)).DriveType is DriveType.Network or DriveType.NoRootDirectory;
		}
		catch (Exception)
		{
			return true;
		}
	}

	// Where it really is: a link or a short name (C:\PROGRA~1) must not lead past the rules, and Defender wants the real place.
	// Only for places on this PC; what cannot be opened stays as it was given.
	internal static string Real(string path)
	{
		string p = Plain(path);
		if (p.StartsWith("\\\\", StringComparison.Ordinal) || p.Length < 3 || Far(p))
		{
			return p;
		}
		using Microsoft.Win32.SafeHandles.SafeFileHandle h = CreateFileW(p, 0u, 7u, 0, 3u, 0x02000000u, 0);   // (no right to read is asked for: only its name)
		if (h.IsInvalid)
		{
			return p;
		}
		StringBuilder b = new StringBuilder(2048);
		uint n = GetFinalPathNameByHandleW(h, b, (uint)b.Capacity, 0u);
		return n == 0 || n >= b.Capacity ? p : Plain(b.ToString());
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint how, uint flags, nint like);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern uint GetFinalPathNameByHandleW(Microsoft.Win32.SafeHandles.SafeFileHandle file, StringBuilder name, uint length, uint flags);
}
