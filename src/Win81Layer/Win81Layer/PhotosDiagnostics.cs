#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// --appstest <folder> photos: pictures made here and looked at off the screen. PHOTOS_ONLY=read,turn,window,... does a part of it.
internal static class PhotosDiagnostics
{
	private static AppsDiagnostics.Test T = null!;

	private static string Here = "";

	internal static void Run(AppsDiagnostics.Test t)
	{
		T = t;
		Here = Path.Combine(t.Out, "made");
		if (Directory.Exists(Here))
		{
			Directory.Delete(Here, recursive: true);   // (left by a run that was stopped)
		}
		Directory.CreateDirectory(Here);
		FileShell.QaQuiet = true;
		string only = Environment.GetEnvironmentVariable("PHOTOS_ONLY") ?? "";
		foreach ((string name, Action what) in new (string, Action)[] { ("read", Reads), ("turn", Turns), ("bad", Bad), ("film", Films), ("window", Windows_), ("speed", Speed), ("many", Many), ("edit", Edits), ("full", Fulls), ("pictures", Shots) })
		{
			if (only.Length == 0 || only.Split(',').Contains(name))
			{
				Stopwatch sw = Stopwatch.StartNew();
				try
				{
					what();
				}
				catch (Exception ex)
				{
					T.Check(name, false, ex.ToString());
				}
				T.Note($"     ({name}: {sw.Elapsed.TotalSeconds:0.0} s)");
			}
		}
		try
		{
			Directory.Delete(Here, recursive: true);
		}
		catch (IOException)
		{
		}
	}

	// ----- making pictures

	// What one is to see: red upper left, green upper right, blue lower left, white lower right, grey between.
	private static uint Corner(int x, int y, int w, int h)
	{
		bool l = x < w / 4, r = x >= w - w / 4, t = y < h / 4, b = y >= h - h / 4;
		return l && t ? 0xFFE01010u : r && t ? 0xFF10C010u : l && b ? 0xFF1010E0u : r && b ? 0xFFFFFFFFu : 0xFF707070u;
	}

	private static byte[] Jpeg(BitmapSource b, int quality = 92, BitmapMetadata? notes = null, ColorContext? colours = null)
	{
		JpegBitmapEncoder e = new JpegBitmapEncoder { QualityLevel = quality };
		e.Frames.Add(BitmapFrame.Create(b, null, notes, colours == null ? null : new System.Collections.ObjectModel.ReadOnlyCollection<ColorContext>(new[] { colours })));
		MemoryStream s = new MemoryStream();
		e.Save(s);
		return s.ToArray();
	}

	private static BitmapSource Of(uint[] p, int w, int h, PixelFormat? f = null)
	{
		BitmapSource b = BitmapSource.Create(w, h, 96.0, 96.0, f ?? PixelFormats.Bgr32, null, p, w * 4);
		b.Freeze();
		return b;
	}

	// The marked picture as a camera held that way stores it.
	private static byte[] Marked(int way, int w, int h)
	{
		(int sw, int sh) = way >= 5 ? (h, w) : (w, h);
		uint[] p = new uint[w * h];
		for (int y = 0; y < h; y++)
		{
			for (int x = 0; x < w; x++)
			{
				Int32Rect at = PhotosWic.Lies(new Int32Rect(x, y, 1, 1), w, h, way);
				p[at.Y * sw + at.X] = Corner(x, y, w, h);
			}
		}
		byte[] plain = Jpeg(Of(p, sw, sh), 96);
		return way == 1 ? plain : PhotosKeep.WithWay(plain, way);
	}

	// Something like a photograph: soft shapes with grain on them.
	private static BitmapSource Scene(int w, int h, int seed = 1)
	{
		uint[] p = new uint[(long)w * h];
		Parallel.For(0, h, y =>
		{
			uint n = (uint)(y * 7919 + seed * 104729) | 1u;
			double v = (double)y / h;
			for (int x = 0; x < w; x++)
			{
				n ^= n << 13; n ^= n >> 17; n ^= n << 5;
				double u = (double)x / w, s = 0.5 + 0.5 * Math.Sin(u * 9.0 + seed) * Math.Cos(v * 7.0 + u * 3.0);
				int grain = (int)(n & 15) - 7;
				int r = (int)(210 * s + 30 * v) + grain, g = (int)(150 * s + 70 * (1.0 - v)) + grain, b = (int)(90 * (1.0 - s) + 130 * v) + grain;
				if (v > 0.62 + 0.05 * Math.Sin(u * 12.0 + seed))
				{
					(r, g, b) = (40 + (int)(50 * s) + grain, 70 + (int)(40 * s) + grain, 52 + grain);
				}
				p[(long)y * w + x] = 0xFF000000u | (uint)Math.Clamp(r, 0, 255) << 16 | (uint)Math.Clamp(g, 0, 255) << 8 | (uint)Math.Clamp(b, 0, 255);
			}
		});
		return Of(p, w, h);
	}

	private static string Write(string name, byte[] bytes)
	{
		string at = Path.Combine(Here, name);
		Directory.CreateDirectory(Path.GetDirectoryName(at)!);
		File.WriteAllBytes(at, bytes);
		return at;
	}

	private static string Write(string name, BitmapEncoder e, params BitmapSource[] frames)
	{
		foreach (BitmapSource f in frames)
		{
			e.Frames.Add(BitmapFrame.Create(f));
		}
		MemoryStream s = new MemoryStream();
		e.Save(s);
		return Write(name, s.ToArray());
	}

	private static PhotosSheet Read(string path, int boxW = 4000, int boxH = 4000, int page = -1)
	{
		using PhotosWic f = new PhotosWic(path, CancellationToken.None, page);
		(int w, int h) = PhotosWic.Fit(f.W, f.H, boxW, boxH);
		return f.Make(w, h, null, CancellationToken.None);
	}

	private static uint At(BitmapSource b, double x, double y)
	{
		uint[] one = new uint[1];
		new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0.0).CopyPixels(new Int32Rect(Math.Clamp((int)(x * b.PixelWidth), 0, b.PixelWidth - 1), Math.Clamp((int)(y * b.PixelHeight), 0, b.PixelHeight - 1), 1, 1), one, 4, 0);
		return one[0];
	}

	private static bool Near(uint a, uint b, int by = 24) => Math.Abs((int)(a >> 16 & 255) - (int)(b >> 16 & 255)) <= by && Math.Abs((int)(a >> 8 & 255) - (int)(b >> 8 & 255)) <= by && Math.Abs((int)(a & 255) - (int)(b & 255)) <= by;

	private static bool Straight(BitmapSource b) => Near(At(b, 0.1, 0.1), 0xE01010) && Near(At(b, 0.9, 0.1), 0x10C010) && Near(At(b, 0.1, 0.9), 0x1010E0) && Near(At(b, 0.9, 0.9), 0xFFFFFF);

	private static uint[] Dots(BitmapSource b)
	{
		uint[] p = new uint[b.PixelWidth * b.PixelHeight];
		new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0.0).CopyPixels(p, b.PixelWidth * 4, 0);
		return p;
	}

	// ----- the checks

	private static void Reads()
	{
		// all ways a camera can be held, whole, small, and a part of it; and the launcher's other reader says the same
		List<string> wrong = new List<string>();
		for (int way = 1; way <= 8; way++)
		{
			string at = Write("way" + way + ".jpg", Marked(way, 320, 200));
			PhotosSheet all = Read(at), small = Read(at, 100, 100);
			if (all.Way != way || (all.W, all.H) != (320, 200) || !Straight(all.Picture) || !Straight(small.Picture) || (small.Picture.PixelWidth, small.Picture.PixelHeight) != (100, 62))
			{
				wrong.Add("way " + way);
			}
			using (PhotosWic f = new PhotosWic(at, CancellationToken.None))
			{
				PhotosSheet part = f.Make(320, 200, new Int32Rect(0, 100, 160, 100), CancellationToken.None);
				if (!Near(At(part.Picture, 0.1, 0.9), 0x1010E0) || !Near(At(part.Picture, 0.9, 0.1), 0x707070) || (part.Picture.PixelWidth, part.Picture.PixelHeight) != (160, 100))
				{
					wrong.Add("part of way " + way);
				}
			}
			if (way is 1 or 3 or 6 or 8 && FilePictures.Photo(at, 200) is BitmapSource other && !Straight(other))
			{
				wrong.Add("other reader, way " + way);
			}
		}
		T.Check("eight ways to hold a camera", wrong.Count == 0, string.Join(", ", wrong));

		int[] quarters = { 1, 6, 3, 8 };
		T.Check("quarter turns follow each other", Enumerable.Range(0, 4).All(q => PhotosKeep.Turned(1, q) == quarters[q]) && Enumerable.Range(1, 8).All(w => PhotosKeep.Turned(w, 4) == w && PhotosKeep.Turned(PhotosKeep.Turned(w, 1), -1) == w));

		// kinds
		BitmapSource marked = Read(Path.Combine(Here, "way1.jpg")).Picture;
		List<string> kinds = new List<string>();
		foreach ((string name, BitmapEncoder e) in new (string, BitmapEncoder)[] { ("a.png", new PngBitmapEncoder()), ("a.bmp", new BmpBitmapEncoder()), ("a.gif", new GifBitmapEncoder()), ("a.tif", new TiffBitmapEncoder()), ("a.jxr", new WmpBitmapEncoder()) })
		{
			bool ok = Straight(Read(Write(name, e, marked)).Picture);
			kinds.Add(name[2..] + (ok ? " ok" : " WRONG"));
		}
		T.Check("kinds of files", !kinds.Any(k => k.Contains("WRONG")), string.Join(", ", kinds));
		string pages = Write("pages.tif", new TiffBitmapEncoder(), marked, Scene(90, 60), marked);
		T.Check("pages of a TIFF", Read(pages) is { Pages: 3 } && Read(pages, page: 1).W == 90 && Straight(Read(pages, page: 2).Picture));

		FormatConvertedBitmap cmyk = new FormatConvertedBitmap(marked, PixelFormats.Cmyk32, null, 0.0), grey = new FormatConvertedBitmap(marked, PixelFormats.Gray8, null, 0.0);
		uint c = At(Read(Write("cmyk.jpg", Jpeg(cmyk, 96))).Picture, 0.1, 0.1), g = At(Read(Write("grey.jpg", Jpeg(grey, 96))).Picture, 0.9, 0.9);
		T.Check("CMYK and grey JPEG", (c >> 16 & 255) > 150 && (c & 255) < 90 && Near(g, 0xFFFFFF), $"red of CMYK {c:X8}, white of grey {g:X8}");

		if (Environment.GetEnvironmentVariable("PHOTOS_EXTRA") is { Length: > 0 } dir && Directory.Exists(dir))
		{
			foreach (string f in Directory.GetFiles(dir).Where(f => Path.GetExtension(f) is ".webp" or ".avif" or ".heic"))
			{
				T.Note($"     {Path.GetFileName(f)}: {(Fails(f) is { Length: > 0 } why ? why : Read(f) is { } p ? $"{p.W} x {p.H}, {At(p.Picture, 0.5, 0.5):X8}" : "")}");
			}
		}

		// colours of a wider space
		string icc = Write("wide.icc", Wide());
		uint[] flat = Enumerable.Repeat(0xFF64C864u, 64 * 64).ToArray();
		string wide = Write("wide.jpg", Jpeg(Of(flat, 64, 64), 100, null, new ColorContext(new Uri(icc))));
		uint seen = At(Read(wide).Picture, 0.5, 0.5);
		// (Adobe RGB 100, 200, 100 is less than 0, 202, 93 in sRGB, worked out by hand)
		T.Check("Adobe RGB is converted", Near(seen, 0x00CA5D, 3), $"{seen & 0xFFFFFF:X6}");
		T.Check("sRGB is known by its name", PhotosWic.Usual(Named("sRGB IEC61966-2.1")) && !PhotosWic.Usual(Wide()));

		// order and what can be seen through
		string[] names = { "b 10.jpg", "b 2.jpg", "B 1.jpg", "a_2.jpg", "a 1.jpg" };
		Array.Sort(names, FileReader.Names);
		T.Check("order as in Explorer", string.Join("|", names) is string o && o.IndexOf("B 1") < o.IndexOf("b 2") && o.IndexOf("b 2") < o.IndexOf("b 10"), string.Join(", ", names));
		uint[] ink = new uint[100 * 100];
		for (int i = 0; i < ink.Length; i++)
		{
			ink[i] = i % 100 < 50 ? 0xFF101010u : 0u;
		}
		PhotosSheet through = Read(Write("ink.png", new PngBitmapEncoder(), Of(ink, 100, 100, PixelFormats.Pbgra32)));
		T.Check("dark ink on nothing is noticed", through.Alpha && through.Light is > 0.0 and < 0.2, through.Light.ToString("0.00"));
	}

	// A small colour profile with the colours of Adobe RGB (1998).
	private static byte[] Wide() => Named("Wide test colours");

	private static byte[] Named(string name)
	{
		List<(string Tag, byte[] Data)> tags = new List<(string, byte[])>();
		byte[] Xyz(double x, double y, double z)
		{
			byte[] b = new byte[20];
			"XYZ "u8.CopyTo(b);
			foreach ((int at, double v) in new[] { (8, x), (12, y), (16, z) })
			{
				BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(at), (int)Math.Round(v * 65536.0));
			}
			return b;
		}
		byte[] desc = new byte[12 + name.Length + 1 + 4 + 4 + 2 + 1 + 67];
		"desc"u8.CopyTo(desc);
		BinaryPrimitives.WriteInt32BigEndian(desc.AsSpan(8), name.Length + 1);
		System.Text.Encoding.ASCII.GetBytes(name).CopyTo(desc, 12);
		byte[] curve = new byte[16];
		"curv"u8.CopyTo(curve);
		BinaryPrimitives.WriteInt32BigEndian(curve.AsSpan(8), 1);
		BinaryPrimitives.WriteUInt16BigEndian(curve.AsSpan(12), 0x0233);
		byte[] text = new byte[12];
		"text"u8.CopyTo(text);
		"no"u8.CopyTo(text.AsSpan(8));
		tags.Add(("desc", desc));
		tags.Add(("cprt", text));
		tags.Add(("wtpt", Xyz(0.9642, 1.0, 0.8249)));
		tags.Add(("rXYZ", Xyz(0.60974, 0.31111, 0.01947)));
		tags.Add(("gXYZ", Xyz(0.20528, 0.62567, 0.06087)));
		tags.Add(("bXYZ", Xyz(0.14919, 0.06322, 0.74457)));
		tags.Add(("rTRC", curve));
		tags.Add(("gTRC", curve));
		tags.Add(("bTRC", curve));
		int start = 128 + 4 + tags.Count * 12, size = start + tags.Sum(t => (t.Data.Length + 3) & ~3);
		byte[] all = new byte[size];
		BinaryPrimitives.WriteInt32BigEndian(all, size);
		BinaryPrimitives.WriteInt32BigEndian(all.AsSpan(8), 0x02100000);
		"mntrRGB XYZ "u8.CopyTo(all.AsSpan(12));
		"acsp"u8.CopyTo(all.AsSpan(36));
		Xyz(0.9642, 1.0, 0.8249).AsSpan(8).CopyTo(all.AsSpan(68));
		BinaryPrimitives.WriteInt32BigEndian(all.AsSpan(128), tags.Count);
		int put = start;
		for (int i = 0; i < tags.Count; i++)
		{
			System.Text.Encoding.ASCII.GetBytes(tags[i].Tag).CopyTo(all, 132 + i * 12);
			BinaryPrimitives.WriteInt32BigEndian(all.AsSpan(136 + i * 12), put);
			BinaryPrimitives.WriteInt32BigEndian(all.AsSpan(140 + i * 12), tags[i].Data.Length);
			tags[i].Data.CopyTo(all, put);
			put += (tags[i].Data.Length + 3) & ~3;
		}
		return all;
	}

	private static BitmapMetadata Notes()
	{
		BitmapMetadata m = new BitmapMetadata("jpg");
		m.SetQuery("/app1/ifd/{ushort=271}", "Testmaker");
		m.SetQuery("/app1/ifd/{ushort=272}", "Testmaker T1");
		m.SetQuery("/app1/ifd/exif/{ushort=36867}", "2026:05:17 18:04:09");
		m.SetQuery("/app1/ifd/exif/{ushort=33434}", 1UL | 250UL << 32);
		m.SetQuery("/app1/ifd/exif/{ushort=33437}", 28UL | 10UL << 32);
		m.SetQuery("/app1/ifd/exif/{ushort=34855}", (ushort)200);
		m.SetQuery("/app1/ifd/exif/{ushort=37386}", 35UL | 1UL << 32);
		m.SetQuery("/app1/ifd/exif/{ushort=42036}", "Test 35 mm f/2.8");
		m.SetQuery("/app1/ifd/gps/{ushort=1}", "N");
		m.SetQuery("/app1/ifd/gps/{ushort=2}", new ulong[] { 37UL | 1UL << 32, 58UL | 1UL << 32, 1800UL | 100UL << 32 });
		m.SetQuery("/app1/ifd/gps/{ushort=3}", "W");
		m.SetQuery("/app1/ifd/gps/{ushort=4}", new ulong[] { 23UL | 1UL << 32, 43UL | 1UL << 32, 0UL | 1UL << 32 });
		return m;
	}

	private static void Turns()
	{
		BitmapSource b = Scene(801, 533);
		byte[] noted = Jpeg(b, 90, Notes()), bare = Jpeg(b, 90);
		List<string> wrong = new List<string>();
		foreach ((string name, byte[] bytes) in new[] { ("with notes", noted), ("without", bare), ("with a way already", PhotosKeep.WithWay(noted, 3)) })
		{
			string at = Write("turn.jpg", bytes);
			uint[] before = Dots(new PngLike(at).Stored);
			List<(string, string)> facts = PhotosFacts.Read(at, 1, 1, CancellationToken.None).Where(f => f.Name is not ("Changed" or "Size")).ToList();
			PhotosSheet was = Read(at);
			PhotosKeep.Save(at, 1, File.GetLastWriteTimeUtc(at));
			PhotosSheet now = Read(at);
			TransformedBitmap turned = new TransformedBitmap(was.Picture, new RotateTransform(90.0));
			if (!Dots(now.Picture).AsSpan().SequenceEqual(Dots(turned)))
			{
				wrong.Add(name + ": does not look turned");
			}
			if (!Dots(new PngLike(at).Stored).AsSpan().SequenceEqual(before))
			{
				wrong.Add(name + ": its pixels changed");
			}
			if (!PhotosFacts.Read(at, 1, 1, CancellationToken.None).Where(f => f.Name is not ("Changed" or "Size")).SequenceEqual(facts))
			{
				wrong.Add(name + ": its notes changed");
			}
			for (int i = 0; i < 3; i++)
			{
				PhotosKeep.Save(at, 1, File.GetLastWriteTimeUtc(at));
			}
			if (!Dots(Read(at).Picture).AsSpan().SequenceEqual(Dots(was.Picture)))
			{
				wrong.Add(name + ": four turns are not a whole one");
			}
			if (File.Exists(at + ".part"))
			{
				wrong.Add(name + ": something was left");
			}
		}
		T.Check("turned without a loss", wrong.Count == 0, string.Join("; ", wrong));
		string both = System.Text.Encoding.Latin1.GetString(bare);
		byte[] text = "http://ns.adobe.com/xap/1.0/\0<x:xmpmeta tiff:Orientation=\"1\"/>"u8.ToArray();
		byte[] withText = new byte[] { 0xFF, 0xD8, 0xFF, 0xE1, 0, (byte)(text.Length + 2) }.Concat(text).Concat(bare.Skip(2)).ToArray();
		T.Check("the same number in the text", System.Text.Encoding.Latin1.GetString(PhotosKeep.WithWay(withText, 8)).Contains("tiff:Orientation=\"8\""));
		string changed = Write("changed.jpg", noted);
		bool refused = false;
		try { PhotosKeep.Save(changed, 1, DateTime.UtcNow.AddDays(-1.0)); } catch (PhotosTrouble) { refused = true; }
		File.SetAttributes(changed, FileAttributes.ReadOnly);
		bool kept = false;
		try { PhotosKeep.Save(changed, 1, File.GetLastWriteTimeUtc(changed)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { kept = true; }
		File.SetAttributes(changed, FileAttributes.Normal);
		T.Check("a file somebody else changed, or a read-only one, is left alone", refused && kept && File.ReadAllBytes(changed).AsSpan().SequenceEqual(noted) && !File.Exists(changed + ".part"), $"{refused} {kept}");
		List<(string Name, string Value)> all = PhotosFacts.Read(changed, 801, 533, CancellationToken.None);
		string said = string.Join("; ", all.Where(f => f.Name is not ("Folder" or "Changed" or "Size")).Select(f => f.Name + " " + f.Value));
		T.Check("details", new[] { "Testmaker T1", "1/250 s", "f/2", "ISO 200", "35 mm", "37.97167, -23.71667" }.All(said.Contains), said);
	}

	// The pixels as they are stored, whatever the notes say about them.
	private sealed class PngLike
	{
		internal readonly BitmapSource Stored;

		internal PngLike(string path)
		{
			using MemoryStream s = new MemoryStream(File.ReadAllBytes(path));
			Stored = BitmapDecoder.Create(s, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
		}
	}

	private static string Fails(string path)
	{
		try
		{
			Read(path);
			return "";
		}
		catch (Exception ex)
		{
			return PhotosReader.Words(ex);
		}
	}

	private static void Bad()
	{
		byte[] good = Jpeg(Scene(1200, 800));
		string empty = Fails(Write("empty.jpg", Array.Empty<byte>())), noise = Fails(Write("noise.jpg", Enumerable.Range(0, 5000).Select(i => (byte)(i * 31 + i / 7)).ToArray())), missing = Fails(Path.Combine(Here, "not there.jpg"));
		T.Check("what cannot be read is told in words", empty.Length > 0 && noise.Length > 0 && missing.Length > 0, $"{empty} / {noise} / {missing}");
		string half = Write("half.jpg", good[..(good.Length / 2)]);
		string said;
		try { PhotosSheet s = Read(half, 600, 600); said = s.Cut ? "shown, cut" : ""; } catch (Exception ex) { said = PhotosReader.Words(ex); }
		T.Check("half a JPEG is shown as far as it goes, and it is noticed", said.Length > 0, said);
		byte[] png = File.ReadAllBytes(Write("x.png", new PngBitmapEncoder(), Scene(500, 400)));
		string halfPng = Write("half.png", png[..(png.Length / 2)]);
		try { PhotosSheet s = Read(halfPng); said = s.Cut ? "shown, cut" : ""; } catch (Exception ex) { said = PhotosReader.Words(ex); }
		T.Check("half a PNG too", said.Length > 0 && !Read(Path.Combine(Here, "x.png")).Cut, said);
		string free = Write("free.jpg", good);
		Read(free);
		File.Move(free, free + "2");
		File.Delete(free + "2");
		T.Check("a file that was shown can be renamed and deleted", !File.Exists(free));
	}

	private static byte[] Gif()
	{
		// three pictures: all red, a green square laid on it, a blue one where the green one was taken away
		GifBitmapEncoder e = new GifBitmapEncoder();
		foreach (uint c in new[] { 0xFFFF0000u, 0xFF00FF00u, 0xFF0000FFu })
		{
			BitmapMetadata m = new BitmapMetadata("gif");
			m.SetQuery("/grctlext/Delay", (ushort)5);
			m.SetQuery("/grctlext/Disposal", (byte)1);
			e.Frames.Add(BitmapFrame.Create(Of(Enumerable.Repeat(c, 80 * 60).ToArray(), 80, 60), null, m, null));
		}
		MemoryStream s = new MemoryStream();
		e.Save(s);
		return s.ToArray();
	}

	private static void Films()
	{
		string at = Write("film\\moves.gif", Gif());
		PhotosSheet s = Read(at);
		T.Check("a GIF that moves is known", s.Film && s.Pages == 3);
		PhotosFilm film = new PhotosFilm();
		WriteableBitmap? shown = null;
		film.Begin(at, b => shown = b);
		HashSet<uint> seen = new HashSet<uint>();
		T.Until(() =>
		{
			if (shown != null)
			{
				seen.Add(At(shown, 0.5, 0.5) & 0xF0F0F0u);
			}
			return seen.Count >= 3 && film.Turns >= 6;
		});
		film.Dispose();
		int turns = film.Turns;
		T.Rest(200);
		T.Check("it moves, and stops when it is let go", seen.Count == 3 && film.Turns <= turns + 1, string.Join(" ", seen.Select(c => c.ToString("X6"))) + $", {turns} steps");
		File.Delete(at);
		T.Check("its file is free", !File.Exists(at));
	}

	private static PhotosWindow Opened(string path, double w = 1040.0, double h = 740.0, StyleKind? kind = null)
	{
		PhotosWindow win = new PhotosWindow(path, kind);
		T.Show(win, w, h);
		T.Until(() => win.Stage.Sheet?.Path == path || win.QaTrouble.Length > 0, 8000);
		return win;
	}

	private static string Folder(string name, int n, int w, int h)
	{
		string dir = Path.Combine(Here, name);
		Directory.CreateDirectory(dir);
		byte[][] some = Enumerable.Range(0, Math.Min(n, 4)).Select(i => Jpeg(Scene(w, h, i + 1), 88)).ToArray();
		for (int i = 1; i <= n; i++)
		{
			File.WriteAllBytes(Path.Combine(dir, "IMG " + i + ".jpg"), some[i % some.Length]);
		}
		return dir;
	}

	private static void Windows_()
	{
		string dir = Folder("walk", 12, 1500, 1000);
		File.WriteAllText(Path.Combine(dir, "IMG 3b.jpg"), "no picture");
		File.WriteAllText(Path.Combine(dir, "words.txt"), "no picture");
		PhotosWindow w = Opened(Path.Combine(dir, "IMG 2.jpg"));
		T.Until(() => w.Count > 0);
		T.Check("the folder in Explorer's order", string.Join("|", w.QaNames) == string.Join("|", new[] { "IMG 1.jpg", "IMG 2.jpg", "IMG 3.jpg", "IMG 3b.jpg" }.Concat(Enumerable.Range(4, 9).Select(i => $"IMG {i}.jpg"))), string.Join("|", w.QaNames));
		w.QaPress(Key.Right);
		T.Until(() => w.Stage.Sheet?.Path.EndsWith("IMG 3.jpg") == true);
		T.Check("the next picture", w.Shown.EndsWith("IMG 3.jpg") && w.Stage.Sheet?.Path == w.Shown, w.Title);
		w.QaPress(Key.Right);
		T.Until(() => w.QaTrouble.Length > 0);
		T.Check("a broken one says so and the next goes on", w.QaTrouble.Length > 0, w.QaTrouble);
		w.QaPress(Key.Right);
		T.Until(() => w.Stage.Sheet?.Path == w.Shown);
		T.Check("after a broken one", w.QaTrouble.Length == 0 && w.Shown.EndsWith("IMG 4.jpg"));
		w.QaPress(Key.End);
		T.Until(() => w.Stage.Sheet?.Path == w.Shown);
		w.QaPress(Key.Right);
		T.Until(() => w.Stage.Sheet?.Path == w.Shown);
		T.Check("after the last comes the first", w.Shown.EndsWith("IMG 1.jpg"), w.Shown);

		// size on the screen
		PhotosStage st = w.Stage;
		T.Until(() => !w.QaBusy);
		PhotosSheet s = st.Sheet!;
		double fit = Math.Min(st.Room.Width / s.W, st.Room.Height / s.H);
		T.Check("the whole picture, dot for dot", Math.Abs(st.Lies.Width - s.Picture.PixelWidth / st.Dpi) < 0.01 && Math.Abs(st.Lies.X * st.Dpi - Math.Round(st.Lies.X * st.Dpi)) < 0.001 && Math.Abs(st.Now - fit) < 0.01, $"{st.Lies} of {s.Picture.PixelWidth} x {s.Picture.PixelHeight}");
		Point at = new Point(st.ActualWidth * 0.3, st.ActualHeight * 0.4);
		Point Of(Point p)
		{
			Matrix m = st.QaPlace;
			m.Invert();
			return m.Transform(p);
		}
		Point under = Of(at);
		st.Near(1.6 / st.Dpi, at);
		double most = 0.0;
		for (int i = 0; i < 60; i++)
		{
			st.QaStep(1.0 / 60.0);
			most = Math.Max(most, (Of(at) - under).Length);
		}
		T.Check("closer at the pointer", most < 1.5 && Math.Abs(st.Percent - 160.0) < 0.1, $"moved {most:0.00} pixels under the pointer, {st.Percent:0}%");
		T.Until(() => st.Sharp != null);
		T.Check("its own pixels come when one is that close", st.Sharp is { } sharp && sharp.Picture.PixelWidth == s.W, st.Sharp?.Picture.PixelWidth + " of " + s.W);
		T.Check("soft until 300%", st.QaMode == BitmapScalingMode.Linear);
		st.Near(4.0 / st.Dpi, at, atOnce: true);
		T.Check("squares above 300%", st.QaMode == BitmapScalingMode.NearestNeighbor);
		st.Pan(new Vector(-100000.0, 0.0));
		Rect seen = st.Seen;
		T.Check("no further than its edge", seen.Right >= s.W - 0.5 && seen.Width > st.ActualWidth / 4.0 * st.Dpi - 30.0, seen.ToString());
		st.Pan(new Vector(200.0, 0.0));
		Matrix before = st.QaPlace;
		st.Glide(new Vector(1500.0, 0.0));
		st.QaStep(1.5);
		T.Check("it glides on a little", st.QaPlace.OffsetX - before.OffsetX is > 150.0 and < 400.0 && !st.Moving, $"{st.QaPlace.OffsetX - before.OffsetX:0} points");
		w.QaPress(Key.D0, ctrl: true);
		st.QaStep(1.0);
		T.Until(() => st.Sharp == null);
		T.Check("back to the whole, and the large one is let go", st.Fits && st.Sharp == null && st.Lies.Width <= st.ActualWidth);

		// turned by what one sees
		w.QaPress(Key.R);
		st.QaStep(1.0);
		T.Until(() => !w.QaBusy);
		T.Rest(120);
		T.Until(() => !w.QaBusy);
		T.Check("turned", st.Lies.Height > st.Lies.Width && st.Lies.Height <= st.ActualHeight && w.QaCanSave, st.Lies.ToString());
		w.QaPress(Key.S, ctrl: true);
		T.Until(() => !w.QaCanSave && st.Sheet?.Way == 6, 5000);
		T.Check("saved into the file", st.Sheet?.Way == 6 && st.Sheet.H == 1500 && st.Quarters == 0, $"way {st.Sheet?.Way}, {st.Sheet?.W} x {st.Sheet?.H}");
		T.Check("the other reader sees it so too", FilePictures.Photo(w.Shown, 200) is BitmapSource o && o.PixelHeight > o.PixelWidth);

		// deleted and brought back
		string gone = w.Shown;
		FileUndo.QaClear();
		w.QaPress(Key.Delete);
		T.Until(() => !File.Exists(gone) && w.Shown != gone, 8000);
		T.Check("deleted to the Recycle Bin, the next one is shown", !File.Exists(gone) && w.Shown.EndsWith("IMG 2.jpg") && w.Count == 12, w.Shown + ", " + w.Count);
		FileUndo.Said = null;
		w.QaPress(Key.Z, ctrl: true);
		T.Until(() => File.Exists(gone) && w.Count == 13, 8000);
		T.Check("and brought back", File.Exists(gone) && w.Count == 13, w.Count.ToString());
		WeakReference sheet = Hold(w);
		w.Close();
		T.Rest(200);
		Collect();
		T.Check("closed: the picture is let go", !sheet.IsAlive);
		Directory.Delete(dir, recursive: true);
		T.Check("closed: the files are free", !Directory.Exists(dir));
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
	private static WeakReference Hold(PhotosWindow w) => new WeakReference(w.Stage.Sheet!.Picture);

	private static void Collect()
	{
		for (int i = 0; i < 3; i++)
		{
			GC.Collect(2, GCCollectionMode.Forced, blocking: true);
			GC.WaitForPendingFinalizers();
			T.Rest(30);
		}
	}

	private static double Ms(Action act)
	{
		long t0 = Stopwatch.GetTimestamp();
		act();
		return Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
	}

	private static void Speed()
	{
		PhotosWindow.Rehearse();
		double rehearsed = Ms(PhotosWindow.Rehearse);
		T.Note($"     made and laid out without being shown, second time: {rehearsed:0} ms");
		string dir = Path.Combine(Here, "large");
		Directory.CreateDirectory(dir);
		string[] large = Enumerable.Range(1, 5).Select(i => Path.Combine(dir, $"L{i}.jpg")).ToArray();
		byte[] a = Jpeg(Scene(6000, 4000, 1), 90), b = Jpeg(Scene(6000, 4000, 2), 90);
		for (int i = 0; i < large.Length; i++)
		{
			File.WriteAllBytes(large[i], i % 2 == 0 ? a : b);
		}
		T.Note($"     24 MP JPEG of {a.Length / 1048576.0:0.0} MB");
		List<double> whole = new List<double>(), scaled = new List<double>();
		for (int i = 0; i < 3; i++)
		{
			scaled.Add(Ms(() => Read(large[0], 1016, 664)));
			whole.Add(Ms(() => Read(large[0], 6000, 4000)));
		}
		T.Note($"     read for the window: {string.Join(", ", scaled.Select(m => m.ToString("0")))} ms; all its pixels: {string.Join(", ", whole.Select(m => m.ToString("0")))} ms");
		for (int round = 0; round < 2; round++)
		{
			long t0 = Stopwatch.GetTimestamp();
			PhotosWindow w = new PhotosWindow(large[0]);
			double made = Stopwatch.GetElapsedTime(t0).TotalMilliseconds, pictured = 0.0, early = 0.0;
			int reads = 0;
			w.QaCame = what =>
			{
				double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
				if (what == "early") { early = ms; }
				if (what == "picture") { reads++; if (pictured == 0.0) { pictured = ms; } }
			};
			(w.WindowStartupLocation, w.Left, w.Top, w.ShowActivated, w.ShowInTaskbar) = (WindowStartupLocation.Manual, -6000.0, -6000.0, false, false);
			w.Show();
			double shown = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
			T.Until(() => pictured > 0.0 && w.Count == 5, 8000);
			T.Until(() => !w.QaBusy, 8000);
			T.Check("24 MP, time " + (round + 1), pictured < (round == 0 ? 1500.0 : 400.0) && reads == 1, $"window made {made:0} ms, shown {shown:0} ms, first picture {(early > 0.0 ? early.ToString("0") + " ms (the camera's small one), " : "")}{pictured:0} ms, read {reads} time(s)");
			if (round == 1)
			{
				List<double> warm = new List<double>();
				for (int i = 0; i < 4; i++)
				{
					T.Until(() => w.QaHas(large[(i + 1) % 5]), 5000);
					warm.Add(Ms(() => { w.QaPress(Key.Right); w.UpdateLayout(); }));
					if (w.Stage.Sheet?.Path != w.Shown)
					{
						warm.Add(9999.0);
					}
				}
				T.Check("the next one is there at once", warm.Max() < 50.0, string.Join(", ", warm.Select(m => m.ToString("0.0"))) + " ms");
				T.Until(() => !w.QaBusy, 5000);
				// flipping fast: what is passed is not read
				long began = Stopwatch.GetTimestamp();
				for (int i = 0; i < 12; i++)
				{
					w.QaPress(Key.Left);
					T.Rest(25);
				}
				T.Until(() => w.Stage.Sheet?.Path == w.Shown, 5000);
				T.Note($"     12 pictures of 24 MP in a hurry: the last one {Stopwatch.GetElapsedTime(began).TotalMilliseconds - 300.0:0} ms after the last key at most");
			}
			w.Close();
		}
		string huge = Path.Combine(dir, "H.jpg");
		File.WriteAllBytes(huge, Jpeg(Scene(12000, 8333, 3), 85));
		T.Note($"     100 MP JPEG of {new FileInfo(huge).Length / 1048576.0:0.0} MB: read for the window in {Ms(() => Read(huge, 1016, 664)):0} ms");
		using (PhotosWic f = new PhotosWic(huge, CancellationToken.None))
		{
			T.Note($"     a part of 3000 x 2000 of it, upper: {Ms(() => f.Make(f.W, f.H, new Int32Rect(1000, 500, 3000, 2000), CancellationToken.None)):0} ms, lower: {Ms(() => f.Make(f.W, f.H, new Int32Rect(7000, 6000, 3000, 2000), CancellationToken.None)):0} ms");
			CancellationTokenSource stop = new CancellationTokenSource();
			long asked = 0L;
			Task late = Task.Delay(60).ContinueWith(_ => { asked = Stopwatch.GetTimestamp(); stop.Cancel(); });
			try { f.Make(f.W, f.H, null, stop.Token); } catch (OperationCanceledException) { }
			T.Note($"     stopped half way after {Stopwatch.GetElapsedTime(asked).TotalMilliseconds:0} ms");
		}
		Collect();
		long idle = Process.GetCurrentProcess().PrivateMemorySize64 >> 20;
		PhotosWindow big = Opened(huge);
		T.Until(() => !big.QaBusy, 9000);
		long fit = Process.GetCurrentProcess().PrivateMemorySize64 >> 20;
		big.Stage.Near(1.0 / big.Stage.Dpi, new Point(700.0, 500.0), atOnce: true);
		T.Until(() => big.Stage.Sharp != null, 9000);
		long close = Process.GetCurrentProcess().PrivateMemorySize64 >> 20;
		PhotosSheet? part = big.Stage.Sharp;
		T.Check("of 100 MP only the part around the window", part != null && part.Picture.PixelWidth < 6000 && Math.Abs(part.Scale - 1.0) < 0.01 && part.Part.Contains(big.Stage.Seen), $"{part?.Picture.PixelWidth} x {part?.Picture.PixelHeight}; private MB: before {idle}, whole picture {fit}, close {close}");
		part = null;
		double pan = Enumerable.Range(0, 200).Select(i => Ms(() => big.Stage.Pan(new Vector(-7.0, -3.0)))).Max();
		T.Note($"     200 steps of moving it: the slowest {pan:0.00} ms");
		T.Until(() => !big.QaBusy && big.Stage.Sharp is { } q && q.Part.Contains(big.Stage.Seen), 9000);
		T.Check("moved on, the sharp part follows", big.Stage.Sharp is { } moved && moved.Part.Contains(big.Stage.Seen));
		big.Stage.Near(big.Stage.FitNow, atOnce: true);
		T.Until(() => big.Stage.Sharp == null);
		big.Close();
		Collect();
		T.Rest(300);
		long after = Process.GetCurrentProcess().PrivateMemorySize64 >> 20;
		T.Check("100 MP let go again", after < idle + 60, $"{after} MB, before {idle}");
		Directory.Delete(dir, recursive: true);
	}

	private static void Many()
	{
		string dir = Folder("many", 300, 1800, 1200);
		Collect();
		Process me = Process.GetCurrentProcess();
		long before = me.PrivateMemorySize64 >> 20, most = before;
		PhotosWindow w = Opened(Path.Combine(dir, "IMG 1.jpg"));
		T.Until(() => w.Count == 300);
		w.Strips();
		Stopwatch sw = Stopwatch.StartNew();
		int late = 0;
		List<double> keys = new List<double>();
		for (int i = 0; i < 299; i++)
		{
			keys.Add(Ms(() => w.QaPress(Key.Right)));
			if (w.Stage.Sheet?.Path != w.Shown)
			{
				late++;
				T.Until(() => w.Stage.Sheet?.Path == w.Shown, 3000);
			}
			T.Rest(1);
			if (i % 20 == 0)
			{
				me.Refresh();
				most = Math.Max(most, me.PrivateMemorySize64 >> 20);
			}
		}
		double each = sw.Elapsed.TotalMilliseconds / 299.0;
		keys.Sort();
		T.Check("300 pictures one after the other", w.Shown.EndsWith("IMG 300.jpg") && w.QaKept <= 4, $"{each:0} ms each, a key at most {keys[^1]:0.0} ms (half below {keys[150]:0.0}), {late} had to be waited for");
		w.Close();
		T.Rest(200);
		Collect();
		me.Refresh();
		long after = me.PrivateMemorySize64 >> 20;
		T.Check("memory after 300 pictures", after < before + 90 && most < before + 420, $"before {before} MB, most {most} MB, after closing {after} MB (the small pictures of the strip stay 90 s, 16 MB at most)");
		Directory.Delete(dir, recursive: true);
	}

	private static void Edits()
	{
		string dir = Path.Combine(Here, "edit");
		string at = Write("edit\\mark.jpg", PhotosKeep.WithWay(Jpeg(Read(Write("edit\\m1.jpg", Marked(1, 400, 240))).Picture, 96, Notes()), 1));
		PhotosWindow w = Opened(at);
		T.Check("two in the folder", T.Until(() => w.Count == 2), $"{string.Join("|", w.QaNames)}; {w.QaState}");
		w.Crop();
		w.UpdateLayout();
		T.Check("the frame begins around all of it", w.QaCropSize == ("400", "240") && w.Cut() is { Part: null, W: 0 }, w.QaCropSize.ToString());
		w.QaCrop!.Shapes(1.0);
		T.Check("a square", w.QaCropSize == ("240", "240"), w.QaCropSize.ToString());
		w.QaCrop.Pull(8, -0.2, 0.0, w.QaCrop.Part);
		Int32Rect p = w.QaCrop.Pixels;
		T.Check("the shape is kept while a corner is pulled", Math.Abs(p.Width - p.Height) <= 1 && p.Width < 200, p.ToString());
		w.QaCrop.Shapes(0.0);
		w.QaCrop.Set(new Rect(0.0, 0.0, 0.5, 0.5));
		w.QaCropSize = ("100", "");
		T.Check("another size follows the shape", w.QaCropSize == ("100", "60"), w.QaCropSize.ToString());
		bool done = false;
		w.QaCame = what => done |= what == "copied";
		string to = Path.Combine(dir, "cut.jpg");
		(Int32Rect? part, int cw, int ch) = w.Cut()!.Value;
		w.CopyTo(to, part, cw, ch);
		T.Until(() => done, 6000);
		PhotosSheet cut = Read(to);
		T.Check("cut out and made smaller", (cut.W, cut.H) == (100, 60) && Near(At(cut.Picture, 0.2, 0.2), 0xE01010) && Near(At(cut.Picture, 0.9, 0.9), 0x707070) && w.QaCrop == null, $"{cut.W} x {cut.H}");
		T.Check("the camera's notes go with the copy", PhotosFacts.Read(to, 1, 1, CancellationToken.None).Any(f => f.Value.Contains("1/250")));

		// turned first, then cut: what one sees is what is saved
		T.Check("read, and quiet", T.Until(() => w.Stage.Sheet?.Path == w.Shown && !w.QaBusy), $"{w.Stage.Sheet?.Path} of {w.Shown}; {w.QaState}");
		w.QaPress(Key.R);
		T.Rest(400);
		w.Crop();
		T.Check("turned: its size as one sees it", w.QaCropSize == ("240", "400"), w.QaCropSize.ToString());
		w.QaCrop!.Set(new Rect(0.5, 0.0, 0.5, 0.5));   // upper right of what one sees: red
		(part, cw, ch) = w.Cut()!.Value;
		done = false;
		w.CopyTo(Path.Combine(dir, "turned.png"), part, cw, ch);
		T.Until(() => done, 6000);
		PhotosSheet turned = Read(Path.Combine(dir, "turned.png"));
		T.Check("turned and cut", (turned.W, turned.H) == (120, 200) && Near(At(turned.Picture, 0.8, 0.1), 0xE01010, 30) && Near(At(turned.Picture, 0.1, 0.9), 0x707070, 30), $"{turned.W} x {turned.H}, {At(turned.Picture, 0.8, 0.1):X8}");
		byte[] original = File.ReadAllBytes(at);
		w.CopyTo(at, null, 50, 30);
		T.Check("never over the original without a question", w.QaCard.Length > 0 && File.ReadAllBytes(at).AsSpan().SequenceEqual(original), w.QaCard);
		w.QaAnswer("Cancel");
		w.CopyTo(Path.Combine(dir, "other.webp"), null, 50, 30);
		T.Rest(200);
		T.Check("no kind that cannot be written", !File.Exists(Path.Combine(dir, "other.webp")));
		// the file is held for a moment while the new one takes its place
		string busy = Write("edit\\busy.jpg", original), half = busy + ".part";
		File.WriteAllBytes(half, new byte[] { 1, 2, 3 });
		FileStream held = new FileStream(busy, FileMode.Open, FileAccess.Read, FileShare.None);
		_ = System.Threading.Tasks.Task.Delay(120).ContinueWith(_ => held.Dispose());
		PhotosKeep.Instead(half, busy);
		T.Check("a file that is held for a moment is waited for", File.ReadAllBytes(busy).Length == 3 && !File.Exists(half));
		object one = new object(), two = new object();
		StayOn.Ask(one, true);
		StayOn.Ask(two, true);
		StayOn.Ask(one, false);
		bool still = StayOn.Now;
		StayOn.Ask(two, false);
		T.Check("the screen stays on while one of them still asks", still && !StayOn.Now);
		DataObject data = PhotosWindow.Packed(Path.Combine(dir, "turned.png"), -1, 1);
		T.Check("for the clipboard", data.GetImage() is BitmapSource { PixelWidth: 200, PixelHeight: 120 });
		w.Close();
	}

	private static void Fulls()
	{
		string dir = Folder("full", 3, 1500, 1000);
		double seconds = PhotosWindow.ShowSeconds;
		PhotosWindow.ShowSeconds = 1.2;
		PhotosFull.QaScreen = new System.Drawing.Rectangle(-9000, -7000, 1600, 900);
		try
		{
			PhotosWindow w = Opened(Path.Combine(dir, "IMG 1.jpg"));
			T.Until(() => w.Count == 3 && !w.QaBusy);
			Size was = new Size(w.ActualWidth, w.ActualHeight);
			w.QaPress(Key.F5);
			T.Rest(150);
			T.Until(() => !w.QaBusy);
			nint h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
			T.Check("full screen", w.QaFull && w.Shows && Math.Abs(w.Stage.ActualWidth * w.Stage.Dpi - 1600.0) < 2.0 && PhotosFull.Has(h), $"{w.Stage.ActualWidth * w.Stage.Dpi:0} x {w.Stage.ActualHeight * w.Stage.Dpi:0}");
			string first = w.Shown;
			T.Until(() => w.Shown != first, (int)(PhotosWindow.ShowSeconds * 1000.0) + 1500);
			T.Check("the slide show goes on by itself", w.Shown != first);
			T.Rest(200);
			T.Save(T.Shot(w), "full");
			w.QaPress(Key.Escape);
			T.Rest(100);
			T.Check("and ends with Esc", !w.QaFull && !w.Shows && Math.Abs(w.ActualWidth - was.Width) < 1.0 && Math.Abs(w.ActualHeight - was.Height) < 1.0 && !w.Topmost && !PhotosFull.Has(h), $"{w.ActualWidth:0} x {w.ActualHeight:0}");
			w.Full();
			w.Close();
			T.Check("closed while it fills the screen", !PhotosFull.Has(h));
		}
		finally
		{
			PhotosFull.QaScreen = null;
			PhotosWindow.ShowSeconds = seconds;
		}
	}

	private static void Shots()
	{
		string dir = Path.Combine(Here, "Summer 2026");
		Directory.CreateDirectory(dir);
		for (int i = 1; i <= 24; i++)
		{
			File.WriteAllBytes(Path.Combine(dir, $"Evening {i}.jpg"), Jpeg(Scene(i % 5 == 0 ? 800 : 1200, i % 5 == 0 ? 1100 : 800, i), 90, i == 7 ? Notes() : null));
		}
		string one = Path.Combine(dir, "Evening 7.jpg");
		AppsKept.Set("photos.strip", null);   // (an earlier part may have left it on)
		void Ready(Window w)
		{
			PhotosWindow p = (PhotosWindow)w;
			T.Until(() => p.Stage.Sheet?.Path == one && p.Count == 24 && !p.QaBusy, 6000);
		}
		T.Pictures((kind, glass) => new PhotosWindow(one, kind, glass), w =>
		{
			Ready(w);
			((PhotosWindow)w).QaFlips();
		}, 1040.0, 740.0);
		AppsKept.Set("photos.strip", "1");
		AppsKept.Set("photos.details", "1");
		T.Pictures((kind, glass) => new PhotosWindow(one, kind, glass), w =>
		{
			PhotosWindow p = (PhotosWindow)w;
			Ready(w);
			T.Until(() => p.QaFacts > 10);
			p.QaPress(Key.R);
			if (!T.Until(() => !p.Stage.Moving && !p.QaBusy, 3000))
			{
				T.Check("it comes to rest", false, $"moving {p.Stage.Moving} ({p.Stage.QaRest}), reading {p.QaBusy} {p.QaState}");
			}
			p.QaNote("Deleted Evening 6.jpg");
			T.Rest(200);
		}, 1040.0, 740.0, "details");
		AppsKept.Set("photos.strip", null);
		AppsKept.Set("photos.details", null);
		T.Pictures((kind, glass) => new PhotosWindow(one, kind, glass), w =>
		{
			Ready(w);
			((PhotosWindow)w).Crop();
			w.UpdateLayout();
			((PhotosWindow)w).QaCrop!.Set(new Rect(0.2, 0.15, 0.6, 0.6));
		}, 820.0, 560.0, "crop");
		string broken = Path.Combine(Here, "broken", "Holiday.jpg");
		Directory.CreateDirectory(Path.GetDirectoryName(broken)!);
		File.WriteAllText(broken, "no picture at all");
		T.Pictures((kind, glass) => new PhotosWindow(broken, kind, glass), w => T.Until(() => ((PhotosWindow)w).QaTrouble.Length > 0), 820.0, 560.0, "trouble");
	}
}
