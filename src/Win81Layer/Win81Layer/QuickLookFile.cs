#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// What a file has to show, read away from the UI thread: a picture, the pages of a PDF, the beginning of a text, or its
// icon and the facts. A file that lies only in the cloud is not fetched for this, and no other program's code is loaded.
internal sealed class QuickLookFile
{
	internal const int TextLines = 400;

	internal const int TextBytes = 64 * 1024;

	internal const int MostPages = 8;

	internal string Path = "", Name = "", Kind = "", Opens = "", Note = "";

	internal readonly List<string> Facts = new List<string>();

	internal ImageSource? Icon, Picture;

	internal string? Text;

	internal bool Mono;

	internal bool Pdf;

	private static readonly HashSet<string> Pictures = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".jpe", ".jfif", ".bmp", ".dib", ".gif", ".tif", ".tiff", ".webp", ".ico", ".heic", ".heif", ".avif", ".jxr" };

	private static readonly HashSet<string> Prose = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".txt", ".md", ".srt" };

	// Files that begin like a text and are none to read.
	private static readonly HashSet<string> NoText = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".pdf", ".rtf", ".eps", ".ps", ".lnk" };

	internal static QuickLookFile Read(string path, CancellationToken stop)
	{
		QuickLookFile f = new QuickLookFile { Path = path, Name = System.IO.Path.GetFileName(path.TrimEnd('\\')) };
		if (f.Name.Length == 0)
		{
			f.Name = path;
		}
		try
		{
			FileAttributes a = File.GetAttributes(path);
			bool folder = (a & FileAttributes.Directory) != 0;
			string ext = folder ? "" : System.IO.Path.GetExtension(path);
			f.Icon = Try(() => AppInventory.LoadIconExact(path, 256));
			if (folder)
			{
				f.Folder(stop);
				return f;
			}
			FileInfo info = new FileInfo(path);
			f.Kind = Association(3, ext) ?? (ext.Length > 1 ? ext[1..].ToUpperInvariant() + " file" : "File");
			f.Opens = Association(4, ext) ?? "";
			f.Facts.Add(Size(info.Length));
			f.Facts.Add(When(info.LastWriteTime));
			if (((int)a & (0x1000 | 0x40000 | 0x400000)) != 0)
			{
				f.Note = "This file is only in the cloud. Open it to fetch it.";
				return f;
			}
			if (stop.IsCancellationRequested)
			{
				return f;
			}
			if (Pictures.Contains(ext))
			{
				f.ReadPicture();
			}
			else if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
			{
				f.Pdf = info.Length > 0;
			}
			else if (ext.Equals(".zip", StringComparison.OrdinalIgnoreCase))
			{
				f.ReadZip();
			}
			else if (!NoText.Contains(ext) && info.Length > 0)
			{
				f.ReadText(ext);
			}
			if (f.Picture == null && f.Text == null && !f.Pdf)
			{
				f.Picture = Try(() => AppInventory.KeptThumbnail(path, 1024));   // (only one that Windows has made already)
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
		{
			f.Note = ex is FileNotFoundException or DirectoryNotFoundException ? "It is not there any more." : "It cannot be read: " + ex.Message;
		}
		return f;
	}

	private static T? Try<T>(Func<T?> read) where T : class
	{
		try
		{
			return read();
		}
		catch
		{
			return null;
		}
	}

	private void Folder(CancellationToken stop)
	{
		Kind = System.IO.Path.GetPathRoot(Path) == Path ? "Drive" : "Folder";
		int folders = 0, files = 0;
		foreach (FileSystemInfo one in new DirectoryInfo(Path).EnumerateFileSystemInfos())
		{
			if ((one.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0)
			{
				continue;
			}
			if ((one.Attributes & FileAttributes.Directory) != 0) folders++; else files++;
			if (folders + files >= 20000 || stop.IsCancellationRequested)
			{
				break;
			}
		}
		string more = folders + files >= 20000 ? "more than " : "";
		Facts.Add(folders + files == 0 ? "Empty" : more + string.Join(", ", new[] { Count(folders, "folder"), Count(files, "file") }.Where(t => t.Length > 0)));
		Facts.Add(When(Directory.GetLastWriteTime(Path)));
	}

	private static string Count(int n, string what) => n == 0 ? "" : n.ToString("N0", CultureInfo.CurrentCulture) + " " + what + (n == 1 ? "" : "s");

	// At most twice what a window shows, turned the way it was taken.
	private void ReadPicture()
	{
		try
		{
			using FileStream file = Open(Path);
			BitmapFrame head = BitmapFrame.Create(file, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
			int w = head.PixelWidth, h = head.PixelHeight, turn = Turn(head);
			if (file.Length > 0 && w > 0 && h > 0 && Kind.Length > 0)
			{
				double small = Math.Min(1.0, Math.Min(1920.0 / w, 1200.0 / h));
				file.Position = 0;
				BitmapImage image = new BitmapImage();
				image.BeginInit();
				image.CacheOption = BitmapCacheOption.OnLoad;
				image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
				if (small < 1.0)
				{
					image.DecodePixelWidth = Math.Max(1, (int)Math.Round(w * small));
				}
				image.StreamSource = file;
				image.EndInit();
				BitmapSource made = image;
				if (turn != 0)
				{
					made = new CachedBitmap(new TransformedBitmap(image, new RotateTransform(turn)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
				}
				made.Freeze();
				Picture = made;
				Facts.Insert(0, turn is 90 or 270 ? $"{h} \u00d7 {w}" : $"{w} \u00d7 {h}");
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			Note = "";   // (no reader for it on this PC: the icon and the facts)
		}
	}

	private static int Turn(BitmapFrame head)
	{
		try
		{
			return head.Metadata is BitmapMetadata m && m.GetQuery("System.Photo.Orientation") is ushort o ? o switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 } : 0;
		}
		catch
		{
			return 0;
		}
	}

	private void ReadText(string ext)
	{
		byte[] bytes = new byte[TextBytes];
		int n;
		using (FileStream file = Open(Path))
		{
			n = file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
		}
		string? text = Decode(bytes.AsSpan(0, n), whole: n < bytes.Length);
		if (text == null)
		{
			return;
		}
		Text = Cut(text, out bool cut);
		Mono = !Prose.Contains(ext);
		if (cut || n == bytes.Length)
		{
			Note = "The beginning of the file";
		}
	}

	private static string Cut(string text, out bool cut)
	{
		string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
		cut = lines.Length > TextLines;
		return string.Join("\n", lines.Take(TextLines).Select(l => l.Length > 1000 ? l[..1000] + "\u2026" : l)).Replace("\t", "    ");
	}

	// Null: not a text.
	internal static string? Decode(ReadOnlySpan<byte> b, bool whole)
	{
		if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE)
		{
			return Encoding.Unicode.GetString(b[2..]);
		}
		if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF)
		{
			return Encoding.BigEndianUnicode.GetString(b[2..]);
		}
		if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF)
		{
			b = b[3..];
		}
		int odd = 0;
		foreach (byte one in b)
		{
			if (one == 0)
			{
				return null;
			}
			if (one < 32 && one is not (9 or 10 or 12 or 13 or 27))
			{
				odd++;
			}
		}
		if (odd > b.Length / 100)
		{
			return null;
		}
		for (int cut = 0; cut <= (whole ? 0 : 3); cut++)   // (the last letter may have been cut in two)
		{
			try
			{
				return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(b[..Math.Max(0, b.Length - cut)]);
			}
			catch (DecoderFallbackException)
			{
			}
		}
		return (CodePagesEncodingProvider.Instance.GetEncoding((int)GetACP()) ?? Encoding.Latin1).GetString(b);
	}

	private void ReadZip()
	{
		try
		{
			using FileStream file = Open(Path);
			using ZipArchive zip = new ZipArchive(file, ZipArchiveMode.Read);
			long all = 0L;
			int files = 0;
			StringBuilder list = new StringBuilder();
			foreach (ZipArchiveEntry e in zip.Entries)
			{
				if (e.FullName.EndsWith('/'))
				{
					continue;
				}
				all += e.Length;
				if (files++ < TextLines)
				{
					list.Append(e.FullName).Append("   ").Append(Size(e.Length)).Append('\n');
				}
			}
			Facts.Insert(0, Count(files, "file") + ", " + Size(all) + " unpacked");
			if (files > 0)
			{
				Text = list.ToString().TrimEnd('\n');
				Note = files > TextLines ? "The first " + TextLines + " files" : "";
			}
		}
		catch (InvalidDataException)
		{
			Note = "The archive is damaged or not complete.";
		}
	}

	// The pages of a PDF, one after the other as they are ready; the number of all pages.
	internal static async Task<int> Pages(string path, int width, Action<BitmapSource, int> page, CancellationToken stop)
	{
		using FileStream file = Open(path);
		Windows.Data.Pdf.PdfDocument pdf = await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(file.AsRandomAccessStream());
		int all = (int)pdf.PageCount;
		for (int i = 0; i < Math.Min(all, MostPages) && !stop.IsCancellationRequested; i++)
		{
			using Windows.Data.Pdf.PdfPage one = pdf.GetPage((uint)i);
			using Windows.Storage.Streams.InMemoryRandomAccessStream drawn = new Windows.Storage.Streams.InMemoryRandomAccessStream();
			await one.RenderToStreamAsync(drawn, new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = (uint)width });
			drawn.Seek(0uL);
			BitmapImage image = new BitmapImage();
			image.BeginInit();
			image.CacheOption = BitmapCacheOption.OnLoad;
			image.StreamSource = drawn.AsStreamForRead();
			image.EndInit();
			image.Freeze();
			page(image, i);
		}
		return all;
	}

	// (others may go on writing, renaming and deleting the file)
	private static FileStream Open(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.SequentialScan);

	internal static string Size(long bytes)
	{
		if (bytes < 1024L)
		{
			return bytes + (bytes == 1L ? " byte" : " bytes");
		}
		double n = bytes;
		int unit = -1;
		do
		{
			n /= 1024.0;
			unit++;
		}
		while (n >= 1000.0 && unit < 3);
		return n.ToString(n < 10.0 && unit > 0 ? "0.#" : "0", CultureInfo.CurrentCulture) + " " + new[] { "KB", "MB", "GB", "TB" }[unit];
	}

	private static string When(DateTime at) => at.ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture);

	// 3: the name of the kind of file, 4: the name of the program that opens it.
	private static string? Association(int what, string ext)
	{
		if (ext.Length < 2)
		{
			return null;
		}
		uint n = 260u;
		StringBuilder text = new StringBuilder((int)n);
		return AssocQueryStringW(0x440u, what, ext, null, text, ref n) == 0 && text.Length > 0 ? text.ToString() : null;   // (verified, no question to the user)
	}

	[DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
	private static extern int AssocQueryStringW(uint flags, int what, string about, string? extra, StringBuilder text, ref uint length);

	[DllImport("kernel32.dll")]
	private static extern uint GetACP();
}
