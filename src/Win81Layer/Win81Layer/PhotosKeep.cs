#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// Writing pictures. A JPEG is turned by the number in it that says how the camera was held: not a pixel is made anew and everything
// else in the file stays as it is, byte for byte.
internal static class PhotosKeep
{
	// How it is held after so many quarter turns to the right of what one sees.
	internal static int Turned(int way, int quarters)
	{
		int[] right = { 0, 6, 7, 8, 5, 2, 3, 4, 1 };   // what one sees of 1 turned to the right is 6, and so on
		for (int i = 0; i < ((quarters % 4) + 4) % 4; i++)
		{
			way = right[way];
		}
		return way;
	}

	// The same file with another number for how it was held. Throws PhotosTrouble when the file is not built as it should be.
	internal static byte[] WithWay(byte[] jpeg, int way)
	{
		if (jpeg.Length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8)
		{
			throw new PhotosTrouble("This is not a JPEG file.");
		}
		int at = 2, after = 2;
		byte[]? made = null;
		byte[] all = (byte[])jpeg.Clone();
		while (at + 4 <= all.Length && all[at] == 0xFF)
		{
			byte mark = all[at + 1];
			if (mark == 0xFF)
			{
				at++;   // (filling)
				continue;
			}
			if (mark is 0xDA or 0xD9)
			{
				break;
			}
			int size = BinaryPrimitives.ReadUInt16BigEndian(all.AsSpan(at + 2));
			if (size < 2 || at + 2 + size > all.Length)
			{
				throw new PhotosTrouble("The file is damaged, so it was left as it is.");
			}
			Span<byte> body = all.AsSpan(at + 4, size - 2);
			if (mark == 0xE0 && at == 2)
			{
				after = at + 2 + size;   // (the JFIF head stays the first)
			}
			if (mark == 0xE1 && made == null && body.StartsWith("Exif\0\0"u8))
			{
				if (!InPlace(body[6..], way))
				{
					byte[] longer = Longer(body[6..].ToArray(), way);
					int whole = 2 + 6 + longer.Length;
					if (whole > 0xFFFF)
					{
						throw new PhotosTrouble("There is no room left in the file for this. Save a copy instead.");
					}
					byte[] part = new byte[2 + whole];
					(part[0], part[1]) = (0xFF, 0xE1);
					BinaryPrimitives.WriteUInt16BigEndian(part.AsSpan(2), (ushort)whole);
					"Exif\0\0"u8.CopyTo(part.AsSpan(4));
					longer.CopyTo(part, 10);
					all = all.AsSpan(0, at).ToArray().Concat(part).Concat(all.AsSpan(at + 2 + size).ToArray()).ToArray();
					size = whole;
				}
				made = all;
			}
			else if (mark == 0xE1 && body.StartsWith("http://ns.adobe.com/xap/1.0/\0"u8))
			{
				Said(body, way);
			}
			at += 2 + size;
		}
		if (made != null)
		{
			return all;
		}
		// it had nothing of the kind: a small one of its own
		byte[] own = new byte[4 + 6 + 26];
		(own[0], own[1]) = (0xFF, 0xE1);
		BinaryPrimitives.WriteUInt16BigEndian(own.AsSpan(2), (ushort)(own.Length - 2));
		"Exif\0\0"u8.CopyTo(own.AsSpan(4));
		"MM\0*"u8.CopyTo(own.AsSpan(10));
		BinaryPrimitives.WriteUInt32BigEndian(own.AsSpan(14), 8u);
		BinaryPrimitives.WriteUInt16BigEndian(own.AsSpan(18), 1);
		Entry(own.AsSpan(20), way, big: true);
		return all.AsSpan(0, after).ToArray().Concat(own).Concat(all.AsSpan(after).ToArray()).ToArray();
	}

	private static void Entry(Span<byte> e, int way, bool big)
	{
		e[..12].Clear();
		if (big)
		{
			BinaryPrimitives.WriteUInt16BigEndian(e, 0x0112);
			BinaryPrimitives.WriteUInt16BigEndian(e[2..], 3);
			BinaryPrimitives.WriteUInt32BigEndian(e[4..], 1u);
			BinaryPrimitives.WriteUInt16BigEndian(e[8..], (ushort)way);
		}
		else
		{
			BinaryPrimitives.WriteUInt16LittleEndian(e, 0x0112);
			BinaryPrimitives.WriteUInt16LittleEndian(e[2..], 3);
			BinaryPrimitives.WriteUInt32LittleEndian(e[4..], 1u);
			BinaryPrimitives.WriteUInt16LittleEndian(e[8..], (ushort)way);
		}
	}

	private static (bool Big, int First, int Count) Head(ReadOnlySpan<byte> t)
	{
		bool big = t.Length >= 8 && t[0] == (byte)'M' && t[1] == (byte)'M', small = t.Length >= 8 && t[0] == (byte)'I' && t[1] == (byte)'I';
		if (!big && !small)
		{
			throw new PhotosTrouble("The camera's notes in the file are damaged, so it was left as it is. Save a copy instead.");
		}
		uint at = big ? BinaryPrimitives.ReadUInt32BigEndian(t[4..]) : BinaryPrimitives.ReadUInt32LittleEndian(t[4..]);
		if (at < 8u || at + 2L > t.Length)
		{
			throw new PhotosTrouble("The camera's notes in the file are damaged, so it was left as it is. Save a copy instead.");
		}
		int n = big ? BinaryPrimitives.ReadUInt16BigEndian(t[(int)at..]) : BinaryPrimitives.ReadUInt16LittleEndian(t[(int)at..]);
		if (at + 2L + n * 12L + 4L > t.Length)
		{
			throw new PhotosTrouble("The camera's notes in the file are damaged, so it was left as it is. Save a copy instead.");
		}
		return (big, (int)at, n);
	}

	private static bool InPlace(Span<byte> t, int way)
	{
		(bool big, int first, int n) = Head(t);
		for (int i = 0; i < n; i++)
		{
			Span<byte> e = t.Slice(first + 2 + i * 12, 12);
			if ((big ? BinaryPrimitives.ReadUInt16BigEndian(e) : BinaryPrimitives.ReadUInt16LittleEndian(e)) == 0x0112)
			{
				Entry(e, way, big);
				return true;
			}
		}
		return false;
	}

	// The list of notes written once more at the end with one more in it: everything else keeps its place.
	private static byte[] Longer(byte[] t, int way)
	{
		(bool big, int first, int n) = Head(t);
		int start = (t.Length + 1) & ~1, size = 2 + (n + 1) * 12 + 4;
		byte[] to = new byte[start + size];
		t.CopyTo(to, 0);
		Span<byte> list = to.AsSpan(start);
		if (big)
		{
			BinaryPrimitives.WriteUInt32BigEndian(to.AsSpan(4), (uint)start);
			BinaryPrimitives.WriteUInt16BigEndian(list, (ushort)(n + 1));
		}
		else
		{
			BinaryPrimitives.WriteUInt32LittleEndian(to.AsSpan(4), (uint)start);
			BinaryPrimitives.WriteUInt16LittleEndian(list, (ushort)(n + 1));
		}
		int put = 2;
		bool done = false;
		for (int i = 0; i < n; i++)
		{
			ReadOnlySpan<byte> e = t.AsSpan(first + 2 + i * 12, 12);
			if (!done && (big ? BinaryPrimitives.ReadUInt16BigEndian(e) : BinaryPrimitives.ReadUInt16LittleEndian(e)) > 0x0112)
			{
				Entry(list[put..], way, big);
				put += 12;
				done = true;
			}
			e.CopyTo(list[put..]);
			put += 12;
		}
		if (!done)
		{
			Entry(list[put..], way, big);
			put += 12;
		}
		t.AsSpan(first + 2 + n * 12, 4).CopyTo(list[put..]);
		return to;
	}

	// Some programs write it a second time, as text.
	private static void Said(Span<byte> text, int way)
	{
		foreach (byte[] what in new[] { "tiff:Orientation=\""u8.ToArray(), "tiff:Orientation='"u8.ToArray(), "<tiff:Orientation>"u8.ToArray() })
		{
			int i = text.IndexOf(what);
			if (i >= 0 && i + what.Length + 1 < text.Length && text[i + what.Length] is >= (byte)'1' and <= (byte)'8' && text[i + what.Length + 1] is (byte)'"' or (byte)'\'' or (byte)'<')
			{
				text[i + what.Length] = (byte)('0' + way);
			}
		}
	}

	// Into the file, all or nothing. changed: when it was read; somebody else may have written it since.
	internal static void Save(string path, int quarters, DateTime changed)
	{
		if (File.GetLastWriteTimeUtc(path) != changed)
		{
			throw new PhotosTrouble("Another program has changed the file since it was opened. Open it again first.");
		}
		byte[] old = File.ReadAllBytes(path);
		int way;
		(int W, int H) before;
		using (PhotosWic f = new PhotosWic(path, CancellationToken.None))
		{
			if (f.Kind != PhotosWic.JpegKind)
			{
				throw new PhotosTrouble("Only a JPEG can be turned without making it anew. Save a copy instead.");
			}
			way = Turned(f.Way, quarters);
			before = quarters % 2 == 0 ? (f.W, f.H) : (f.H, f.W);
		}
		byte[] made = WithWay(old, way);
		string part = path + ".part";
		try
		{
			Write(part, s => s.Write(made));
			using (PhotosWic f = new PhotosWic(part, CancellationToken.None))   // (read again before the old one goes)
			{
				if (f.Way != way || (f.W, f.H) != before)
				{
					throw new PhotosTrouble("The turned picture could not be read again, so the file was left as it is.");
				}
			}
			Instead(part, path);
		}
		catch
		{
			if (File.Exists(path))
			{
				Away(part);   // (else it is the only one there is)
			}
			throw;
		}
	}

	// The new file in the place of the old one. Windows may take the old one away and then not be able to give the new one its
	// name, because a scanner is just reading it: then it is tried again.
	internal static void Instead(string part, string path)
	{
		for (int i = 0; ; i++)
		{
			try
			{
				if (File.Exists(path))
				{
					File.Replace(part, path, null, ignoreMetadataErrors: true);
				}
				else
				{
					File.Move(part, path);
				}
				return;
			}
			catch (Exception ex) when (i < 6 && ex is (IOException or UnauthorizedAccessException) && File.Exists(part))
			{
				Thread.Sleep(50);
			}
		}
	}

	private static void Write(string to, Action<Stream> write)
	{
		using FileStream s = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
		write(s);
		s.Flush(flushToDisk: true);
	}

	private static void Away(string part)
	{
		try
		{
			File.Delete(part);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}

	internal static readonly (string Ext, string Name)[] Kinds = { (".jpg", "JPEG picture"), (".png", "PNG picture"), (".tif", "TIFF picture"), (".bmp", "Bitmap") };

	internal static bool Writes(string path) => Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".jpe" or ".jfif" or ".png" or ".tif" or ".tiff" or ".bmp";

	// A picture of its own: turned, cut out (what one sees, in the pixels of the file, before the quarter turns) and made smaller or larger.
	// lean: turned by so many degrees more to straighten it; the part is then one of what is left of it, after the quarter turns.
	internal static void Copy(string from, int page, string to, int quarters, Int32Rect? part, int w, int h, CancellationToken stop, double lean = 0.0)
	{
		using FileStream s = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20);
		BitmapDecoder d = BitmapDecoder.Create(s, BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
		BitmapSource seen;
		System.Collections.ObjectModel.ReadOnlyCollection<ColorContext>? colours = null;
		using (PhotosWic f = new PhotosWic(from, stop, page))
		{
			// (the colours stay in the space they are in when it can be written along; else they are made the usual ones)
			if (!to.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase))
			{
				try
				{
					BitmapFrame one = d.Frames[Math.Min(f.Page, d.Frames.Count - 1)];
					colours = one.ColorContexts is { Count: > 0 } had && one.Format != PixelFormats.Cmyk32 ? had : null;
				}
				catch (Exception ex) when (ex is not OutOfMemoryException)
				{
				}
			}
			seen = f.Make(f.W, f.H, lean == 0.0 ? part : null, stop, plain: colours != null).Picture;
		}
		stop.ThrowIfCancellationRequested();
		if (quarters != 0)
		{
			seen = new TransformedBitmap(seen, new RotateTransform(quarters * 90.0));
		}
		if (lean != 0.0)
		{
			seen = Leaned(seen, lean, part, stop);
		}
		if (w > 0 && h > 0 && (w != seen.PixelWidth || h != seen.PixelHeight))
		{
			seen = Sized(seen, w, h);
		}
		string ext = Path.GetExtension(to).ToLowerInvariant();
		BitmapEncoder e = ext switch { ".png" => new PngBitmapEncoder(), ".bmp" => new BmpBitmapEncoder(), ".tif" or ".tiff" => new TiffBitmapEncoder { Compression = TiffCompressOption.Lzw }, _ => new JpegBitmapEncoder { QualityLevel = 93 } };
		if (e is JpegBitmapEncoder && seen.Format != PixelFormats.Bgr32)
		{
			seen = OnWhite(seen);
		}
		BitmapMetadata? notes = null;
		if (e is JpegBitmapEncoder && d is JpegBitmapDecoder)
		{
			try
			{
				notes = (d.Frames[0].Metadata as BitmapMetadata)?.Clone();
				if (notes != null)
				{
					notes.SetQuery("/app1/ifd/{ushort=274}", (ushort)1);
					foreach (string gone in new[] { "/app1/thumb", "/xmp/tiff:Orientation" })
					{
						if (notes.ContainsQuery(gone))
						{
							notes.RemoveQuery(gone);
						}
					}
				}
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
				Logger.Log("Photos: the camera's notes: " + ex.Message);
				notes = null;
			}
		}
		e.Frames.Add(BitmapFrame.Create(seen, null, notes, colours));
		string half = to + ".part";
		bool was = File.Exists(to);
		try
		{
			try
			{
				Write(half, e.Save);
			}
			catch (Exception ex) when (notes != null && ex is not (IOException or UnauthorizedAccessException))
			{
				// (notes that cannot be written again: the picture goes before them)
				Logger.Log("Photos: a copy with the camera's notes: " + ex.Message);
				JpegBitmapEncoder plain = new JpegBitmapEncoder { QualityLevel = 93 };
				plain.Frames.Add(BitmapFrame.Create(seen, null, null, colours));
				Write(half, plain.Save);
			}
			stop.ThrowIfCancellationRequested();
			Instead(half, to);
		}
		catch
		{
			if (!was || File.Exists(to))
			{
				Away(half);
			}
			throw;
		}
	}

	// How large what is left of a picture is when it has been straightened: the largest piece of its own shape without empty corners.
	internal static (int W, int H) Left(int w, int h, double lean)
	{
		double k = PhotosStage.Cover(w, h, lean);
		return (Math.Max(1, (int)(w / k + 1e-6)), Math.Max(1, (int)(h / k + 1e-6)));
	}

	// Turned by a few degrees around its middle, each dot made from the sixteen around the place it comes from.
	internal static BitmapSource Leaned(BitmapSource b, double lean, Int32Rect? part, CancellationToken stop)
	{
		int w = b.PixelWidth, h = b.PixelHeight;
		(int lw, int lh) = Left(w, h, lean);
		Int32Rect r = part ?? new Int32Rect(0, 0, lw, lh);
		bool through = b.Format != PixelFormats.Bgr32;
		uint[] from = new uint[checked(w * h)], to = new uint[checked(r.Width * r.Height)];
		(through ? new FormatConvertedBitmap(b, PixelFormats.Pbgra32, null, 0.0) : b).CopyPixels(from, w * 4, 0);
		double a = lean * Math.PI / 180.0, c = Math.Cos(a), s = Math.Sin(a);
		System.Threading.Tasks.Parallel.For(0, r.Height, new System.Threading.Tasks.ParallelOptions { CancellationToken = stop, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, y =>
		{
			Span<float> kx = stackalloc float[4], ky = stackalloc float[4];
			for (int x = 0; x < r.Width; x++)
			{
				double u = r.X + x + 0.5 - lw / 2.0, v = r.Y + y + 0.5 - lh / 2.0;
				double px = w / 2.0 + c * u + s * v - 0.5, py = h / 2.0 - s * u + c * v - 0.5;
				int ix = (int)Math.Floor(px), iy = (int)Math.Floor(py);
				Weights(kx, (float)(px - ix));
				Weights(ky, (float)(py - iy));
				float cb = 0f, cg = 0f, cr = 0f, ca = 0f;
				for (int j = 0; j < 4; j++)
				{
					int row = Math.Clamp(iy + j - 1, 0, h - 1) * w;
					for (int i = 0; i < 4; i++)
					{
						uint p = from[row + Math.Clamp(ix + i - 1, 0, w - 1)];
						float k = kx[i] * ky[j];
						cb += k * (p & 255u);
						cg += k * (p >> 8 & 255u);
						cr += k * (p >> 16 & 255u);
						ca += k * (p >> 24);
					}
				}
				uint al = through ? (uint)Math.Clamp(ca + 0.5f, 0f, 255f) : 255u;
				to[y * r.Width + x] = al << 24 | (uint)Math.Clamp(cr + 0.5f, 0f, al) << 16 | (uint)Math.Clamp(cg + 0.5f, 0f, al) << 8 | (uint)Math.Clamp(cb + 0.5f, 0f, al);
			}
		});
		BitmapSource made = BitmapSource.Create(r.Width, r.Height, 96.0, 96.0, through ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, to, r.Width * 4);
		made.Freeze();
		return made;

		static void Weights(Span<float> k, float t)
		{
			k[0] = ((-0.5f * t + 1.0f) * t - 0.5f) * t;
			k[1] = (1.5f * t - 2.5f) * t * t + 1.0f;
			k[2] = ((-1.5f * t + 2.0f) * t + 0.5f) * t;
			k[3] = (0.5f * t - 0.5f) * t * t;
		}
	}

	internal static BitmapSource Sized(BitmapSource b, int w, int h)
	{
		BitmapSource s = new TransformedBitmap(b, new ScaleTransform((w + 0.01) / b.PixelWidth, (h + 0.01) / b.PixelHeight));
		return s;
	}

	private static BitmapSource OnWhite(BitmapSource b)
	{
		int w = b.PixelWidth, h = b.PixelHeight;
		uint[] p = new uint[w * h];
		new FormatConvertedBitmap(b, PixelFormats.Pbgra32, null, 0.0).CopyPixels(p, w * 4, 0);
		for (int i = 0; i < p.Length; i++)
		{
			uint c = p[i], left = 255u - (c >> 24);
			p[i] = 0xFF000000u | ((((c >> 16) & 0xFF) + left) << 16) | ((((c >> 8) & 0xFF) + left) << 8) | ((c & 0xFF) + left);
		}
		return BitmapSource.Create(w, h, 96.0, 96.0, PixelFormats.Bgr32, null, p, w * 4);
	}

	// A free name beside the picture: "name (cropped).jpg".
	internal static string FreeName(string path, string what)
	{
		string ext = Path.GetExtension(path).ToLowerInvariant();
		return FileShell.UniquePath(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + " (" + what + ")", Kinds.Any(k => k.Ext == ext) ? ext : ext is ".jpeg" or ".jfif" or ".heic" or ".heif" ? ".jpg" : ".png");
	}
}
