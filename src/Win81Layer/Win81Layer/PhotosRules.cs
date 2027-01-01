#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Win81Layer;

// What the viewer decides, without the files and the windows it is about: so it can be checked with nothing but numbers and words.
internal static class PhotosRules
{
	// What Windows says of a file that is not there, or of a drive that is away, instead of an error.
	internal static readonly DateTime Nowhere = DateTime.FromFileTimeUtc(0L);

	// The quarter turns that are left when so many of them have been written into the file: another one may have been made meanwhile.
	internal static int Left(int now, int written) => ((now - written) % 4 + 4) % 4;

	// Which of the pictures that were read came from an older file than the one that is there now. One that cannot be asked is not old.
	internal static List<(string Path, DateTime Changed)> Old(IEnumerable<(string Path, DateTime Changed)> read, Func<string, DateTime> now)
	{
		return read.Where(r => now(r.Path) is DateTime t && t != Nowhere && t != r.Changed).ToList();
	}

	// A name for a file that is only half written, which nobody else has: "photo.jpg.part" may be a download that is to go on.
	internal static string Part(string to, Func<string, bool> there)
	{
		for (int i = 1; i < 100; i++)
		{
			string name = to + (i == 1 ? ".part" : "." + i + ".part");
			if (!there(name))
			{
				return name;
			}
		}
		throw new PhotosTrouble("There are too many files that end with .part beside the picture.");
	}

	// Is this the head of a colour profile for red, green and blue. One for grey or for print does not fit what is written here.
	internal static bool Coloured(ReadOnlySpan<byte> profile) => profile.Length >= 20 && profile.Slice(16, 4).SequenceEqual("RGB "u8);

	// How many dots make an inch, if it says something that can be meant.
	internal static double Dense(double dpi) => dpi is >= 1.0 and <= 20000.0 ? dpi : 96.0;

	// What is lost besides its dots when a picture is written over, as one more sentence; nothing when nothing is.
	internal static string Lost(bool notes, int bits, bool print, bool toned)
	{
		List<string> all = new List<string>();
		if (notes) { all.Add("its notes (date, camera)"); }
		if (bits > 8) { all.Add("its " + bits + " bit depth"); }
		if (print) { all.Add("its colours for print (CMYK)"); }
		if (toned) { all.Add("its colour profile"); }
		if (all.Count == 0)
		{
			return "";
		}
		string said = all.Count == 1 ? all[0] : string.Join(", ", all.Take(all.Count - 1)) + " and " + all[^1];
		return " I" + said[1..] + (all.Count > 1 || notes || print ? " are" : " is") + " lost too.";
	}

	// Does a PNG have notes of somebody: a text, or what a camera writes. The name of the program that made it is none.
	internal static bool Noted(ReadOnlySpan<byte> png)
	{
		int at = 8;
		while (at + 12 <= png.Length)
		{
			uint n = BinaryPrimitives.ReadUInt32BigEndian(png[at..]);
			ReadOnlySpan<byte> kind = png.Slice(at + 4, 4);
			if (n > png.Length - at - 12)
			{
				return false;
			}
			if (kind.SequenceEqual("eXIf"u8) || (kind.SequenceEqual("tEXt"u8) || kind.SequenceEqual("zTXt"u8) || kind.SequenceEqual("iTXt"u8)) && !png.Slice(at + 8, (int)n).StartsWith("Software\0"u8))
			{
				return true;
			}
			at += 12 + (int)n;
		}
		return false;
	}

	// The slide show when its window goes down to the bar or comes back. runs: it goes on by itself just now; rests: it did when it went down.
	internal static (bool Screen, bool Starts, bool Rests) Show(bool down, bool runs, bool rests) => down ? (false, false, runs || rests) : (true, rests, false);
}
