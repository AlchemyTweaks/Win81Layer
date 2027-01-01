#nullable enable

using System;
using System.Collections.Generic;

namespace Win81Layer;

// Comparing names as they lie in the lists: UTF-8, where small and large plain letters are the same.
internal static unsafe class SeekText
{
	internal static byte Low(byte b) => (uint)(b - 'A') <= 25u ? (byte)(b | 0x20) : b;

	internal static bool Letter(byte b) => b >= 0x80 || (uint)(b - '0') <= 9u || (uint)((b | 0x20) - 'a') <= 25u;

	internal static bool Equal(byte* t, int n, byte[] word) => n == word.Length && Begins(t, n, word);

	internal static bool Begins(byte* t, int n, byte[] word)
	{
		if (n < word.Length)
		{
			return false;
		}
		for (int i = 0; i < word.Length; i++)
		{
			if (Low(t[i]) != word[i])
			{
				return false;
			}
		}
		return true;
	}

	internal static bool Ends(byte* t, int n, byte[] word) => n >= word.Length && Begins(t + n - word.Length, word.Length, word);

	// A name against a pattern with * and ?, which cannot be in a name themselves. exact: large and small letters are told apart.
	internal static bool Glob(byte* t, int n, byte[] pattern, bool exact = false)
	{
		int i = 0, p = 0, star = -1, back = 0;
		while (i < n)
		{
			byte c = exact ? t[i] : Low(t[i]);
			if (p < pattern.Length && pattern[p] == '?')
			{
				i++;
				while (i < n && (t[i] & 0xC0) == 0x80) i++;   // (one letter, however many bytes it has)
				p++;
			}
			else if (p < pattern.Length && pattern[p] == '*')
			{
				star = p++;
				back = i;
			}
			else if (p < pattern.Length && pattern[p] == c)
			{
				i++;
				p++;
			}
			else if (star >= 0)
			{
				p = star + 1;
				i = ++back;
			}
			else
			{
				return false;
			}
		}
		while (p < pattern.Length && pattern[p] == '*') p++;
		return p == pattern.Length;
	}

	// The ending of a name as one number; 0: it has none.
	internal static ulong End(byte* t, int n)
	{
		int i = n - 1, least = Math.Max(0, n - 40);
		while (i >= least && t[i] != '.') i--;
		if (i < least || i == n - 1)
		{
			return 0uL;
		}
		ulong h = 14695981039346656037uL;
		for (i++; i < n; i++)
		{
			h = (h ^ Low(t[i])) * 1099511628211uL;
		}
		return h;
	}

	internal static ulong End(string ending)
	{
		byte[] b = System.Text.Encoding.UTF8.GetBytes("." + NameQuery.Fold(ending.TrimStart('.', '*')));
		fixed (byte* p = b)
		{
			return End(p, b.Length);
		}
	}

	internal static ulong Hash(byte* t, int n)
	{
		ulong h = 14695981039346656037uL ^ (ulong)n;
		for (int i = 0; i < n; i++)
		{
			h = (h ^ Low(t[i])) * 1099511628211uL;
		}
		return h ^ h >> 29;
	}
}

// The groups at the side.
internal static class SeekGroups
{
	internal const int All = 0, Folders = 1, Documents = 2, Pictures = 3, Music = 4, Films = 5, Programs = 6, Archives = 7, Count = 8;

	internal static readonly (string Word, string Name, string Ends)[] List =
	{
		("everything", "Everything", ""),
		("folders", "Folders", ""),
		("documents", "Documents", "pdf doc docx docm dot dotx rtf odt txt md log tex epub mobi djvu xls xlsx xlsm xlsb csv tsv ods ppt pptx pptm pps ppsx odp pages numbers key one vsd vsdx xps json xml yaml yml ini htm html mht"),
		("pictures", "Pictures", "jpg jpeg jpe jfif png webp gif bmp dib heic heif avif jxl tif tiff svg svgz psd psb ai eps ico cur tga dds exr hdr raw cr2 cr3 nef arw dng orf rw2 raf pef srw xcf kra"),
		("music", "Music", "mp3 flac wav m4a m4b aac ogg oga opus wma aif aiff alac ape mid midi mka ac3 dts wv amr cda"),
		("films", "Films", "mp4 m4v mov mkv avi webm wmv mts m2ts ts mpg mpeg mpe vob flv f4v 3gp 3g2 ogv asf rm rmvb divx mxf braw"),
		("programs", "Programs", "exe msi msix msixbundle appx appxbundle bat cmd com ps1 vbs scr jar lnk appref-ms apk msc cpl"),
		("archives", "Archives", "zip 7z rar tar gz tgz bz2 tbz2 xz txz zst lz lzma cab iso img vhd vhdx wim esd arj lzh z ace")
	};

	private static readonly Dictionary<ulong, byte> Ends = Make();

	private static Dictionary<ulong, byte> Make()
	{
		Dictionary<ulong, byte> all = new Dictionary<ulong, byte>();
		for (byte g = 2; g < Count; g++)
		{
			foreach (string e in List[g].Ends.Split(' '))
			{
				all.TryAdd(SeekText.End(e), g);
			}
		}
		return all;
	}

	// 0: none of them.
	internal static unsafe int Of(byte* text, int length, byte kind)
	{
		if ((kind & NamesFile.Dir) != 0)
		{
			return Folders;
		}
		ulong e = SeekText.End(text, length);
		return e != 0uL && Ends.TryGetValue(e, out byte g) ? g : 0;
	}

	// pictures, picture, pic, pics ...
	internal static int Named(string word) => word switch
	{
		"" => -1,
		"all" or "any" => All,
		"dir" or "dirs" => Folders,
		"text" or "office" => Documents,
		"photo" or "photos" or "image" or "images" or "img" => Pictures,
		"audio" or "sound" or "sounds" or "song" or "songs" => Music,
		"video" or "videos" or "movie" or "movies" => Films,
		"app" or "apps" or "exe" => Programs,
		"zip" or "zips" => Archives,
		_ => word.Length < 3 ? -1 : Array.FindIndex(List, g => g.Word.StartsWith(word, StringComparison.Ordinal) || word == g.Word.TrimEnd('s') + "s")
	};
}
