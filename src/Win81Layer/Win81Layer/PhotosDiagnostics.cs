#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// --appstest <folder> photos [all]: pictures made here and looked at off the screen. PHOTOS_ONLY=read,turn,window,... does a part of it.
// The pictures are only in memory, but for about ten small ones: a program that makes and deletes hundreds of pictures within seconds is taken
// for ransomware, and rightly so. With "all" every one of them is a file; that is for a virtual machine.
internal static class PhotosDiagnostics
{
	private static AppsDiagnostics.Test T = null!;

	private static string Here = "";

	private static bool Disk;   // "all"

	private static readonly ConcurrentDictionary<string, (byte[] Bytes, DateTime Changed)> Kept = new ConcurrentDictionary<string, (byte[], DateTime)>(StringComparer.OrdinalIgnoreCase);

	private static readonly Dictionary<string, BitmapSource> Small = new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);

	private static volatile Action<string>? _reads;   // called before a picture is read, on the thread that reads it

	private static IReadOnlyList<(string, long, DateTime)>? FolderOf(string dir)
	{
		List<(string, long, DateTime)> all = Kept.Where(f => dir.Equals(Path.GetDirectoryName(f.Key), StringComparison.OrdinalIgnoreCase)).Select(static f => (Path.GetFileName(f.Key), (long)f.Value.Bytes.Length, f.Value.Changed)).ToList();
		return all.Count > 0 ? all : null;
	}

	internal static void Run(AppsDiagnostics.Test t)
	{
		Rules(t);
		Here = Path.Combine(t.Out, "made");
		if (Directory.Exists(Here))
		{
			Directory.Delete(Here, recursive: true);   // (left by a run that was stopped)
		}
		Directory.CreateDirectory(Here);
		FileShell.QaQuiet = true;
		Disk = t.More.Contains("all");
		PhotosWic.QaFiles = static path =>
		{
			_reads?.Invoke(path);
			return Kept.TryGetValue(path, out (byte[], DateTime) f) ? f : null;
		};
		PhotosWindow.QaFolder = FolderOf;
		PhotosStrip.QaSmall = static path => Small.GetValueOrDefault(path);
		string only = Environment.GetEnvironmentVariable("PHOTOS_ONLY") ?? "";
		foreach ((string name, Action what) in new (string, Action)[] { ("read", Reads), ("turn", Turns), ("bad", Bad), ("film", Films), ("window", Windows_), ("speed", Speed), ("many", Many), ("edit", Edits), ("found", Found), ("second", Second), ("full", Fulls), ("layout", Layouts), ("move", Moves), ("pictures", Shots) })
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
		Sheet(T);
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

	private static byte[] Jpeg(BitmapSource b, int quality = 92, BitmapMetadata? notes = null)
	{
		JpegBitmapEncoder e = new JpegBitmapEncoder { QualityLevel = quality };
		e.Frames.Add(BitmapFrame.Create(b, null, notes, null));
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

	// A picture to look at: in memory, or a file with "all".
	private static string Put(string name, byte[] bytes)
	{
		if (Disk)
		{
			return Write(name, bytes);
		}
		string at = Path.Combine(Here, name);
		Kept[at] = (bytes, DateTime.UtcNow);
		return at;
	}

	private static byte[] BytesOf(string path) => Kept.TryGetValue(path, out (byte[] Bytes, DateTime) f) ? f.Bytes : File.ReadAllBytes(path);

	private static void Drop(string dir)
	{
		foreach (string p in Kept.Keys.Where(p => p.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)).ToList())
		{
			Kept.TryRemove(p, out _);
			Small.Remove(p);
		}
		if (Directory.Exists(dir))
		{
			Directory.Delete(dir, recursive: true);
		}
	}

	private static string Put(string name, BitmapEncoder e, params BitmapSource[] frames)
	{
		foreach (BitmapSource f in frames)
		{
			e.Frames.Add(BitmapFrame.Create(f));
		}
		MemoryStream s = new MemoryStream();
		e.Save(s);
		return Put(name, s.ToArray());
	}

	// What the colour profile inside a JPEG is for (newer versions of Windows put one for the usual colours into each one they write).
	private static string Profile(string path)
	{
		byte[] all = File.ReadAllBytes(path);
		int at = all.AsSpan().IndexOf("ICC_PROFILE\0"u8);
		return at < 0 || at + 14 + 20 > all.Length ? "none" : System.Text.Encoding.ASCII.GetString(all, at + 14 + 12, 8).Trim();
	}

	// How many pieces of a colour profile the file has.
	private static int Profiles(string path)
	{
		byte[] all = File.ReadAllBytes(path);
		int n = 0, at = 0;
		while (all.AsSpan(at).IndexOf("ICC_PROFILE\0"u8) is int i and >= 0)
		{
			(n, at) = (n + 1, at + i + 12);
		}
		return n;
	}

	private static BitmapMetadata Told()
	{
		BitmapMetadata m = new BitmapMetadata("jpg") { CameraManufacturer = "Maker", Title = "By the sea" };
		m.SetQuery("/xmp/dc:source", "a test");
		return m;
	}

	// The colours a picture is meant in, put into the file as a camera does it: in a piece of its own after the first one.
	private static byte[] Coloured(byte[] jpeg, byte[] profile)
	{
		int at = jpeg[2] == 0xFF && jpeg[3] == 0xE0 ? 4 + (jpeg[4] << 8 | jpeg[5]) : 2, n = profile.Length + 16;
		byte[] head = new byte[] { 0xFF, 0xE2, (byte)(n >> 8), (byte)n }.Concat("ICC_PROFILE\0"u8.ToArray()).Concat(new byte[] { 1, 1 }).ToArray();
		return jpeg[..at].Concat(head).Concat(profile).Concat(jpeg[at..]).ToArray();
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
			string at = Put("way" + way + ".jpg", Marked(way, 320, 200));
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
			if (Disk && way is 1 or 3 or 6 or 8 && FilePictures.Photo(at, 200) is BitmapSource other && !Straight(other))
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
			bool ok = Straight(Read(Put(name, e, marked)).Picture);
			kinds.Add(name[2..] + (ok ? " ok" : " WRONG"));
		}
		T.Check("kinds of files", !kinds.Any(k => k.Contains("WRONG")), string.Join(", ", kinds));
		string pages = Put("pages.tif", new TiffBitmapEncoder(), marked, Scene(90, 60), marked);
		T.Check("pages of a TIFF", Read(pages) is { Pages: 3 } && Read(pages, page: 1).W == 90 && Straight(Read(pages, page: 2).Picture));

		FormatConvertedBitmap cmyk = new FormatConvertedBitmap(marked, PixelFormats.Cmyk32, null, 0.0), grey = new FormatConvertedBitmap(marked, PixelFormats.Gray8, null, 0.0);
		uint c = At(Read(Put("cmyk.jpg", Jpeg(cmyk, 96))).Picture, 0.1, 0.1), g = At(Read(Put("grey.jpg", Jpeg(grey, 96))).Picture, 0.9, 0.9);
		T.Check("CMYK and grey JPEG", (c >> 16 & 255) > 150 && (c & 255) < 90 && Near(g, 0xFFFFFF), $"red of CMYK {c:X8}, white of grey {g:X8}");

		if (Environment.GetEnvironmentVariable("PHOTOS_EXTRA") is { Length: > 0 } dir && Directory.Exists(dir))
		{
			foreach (string f in Directory.GetFiles(dir).Where(f => Path.GetExtension(f) is ".webp" or ".avif" or ".heic"))
			{
				T.Note($"     {Path.GetFileName(f)}: {(Fails(f) is { Length: > 0 } why ? why : Read(f) is { } p ? $"{p.W} x {p.H}, {At(p.Picture, 0.5, 0.5):X8}" : "")}");
			}
		}

		// colours of a wider space
		uint[] flat = Enumerable.Repeat(0xFF64C864u, 64 * 64).ToArray();
		string wide = Put("wide.jpg", Coloured(Jpeg(Of(flat, 64, 64), 100), Wide()));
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
		PhotosSheet through = Read(Put("ink.png", new PngBitmapEncoder(), Of(ink, 100, 100, PixelFormats.Pbgra32)));
		T.Check("dark ink on nothing is noticed", through.Alpha && through.Light is > 0.0 and < 0.2, through.Light.ToString("0.00"));
	}

	// A small colour profile with the colours of Adobe RGB (1998).
	private static byte[] Wide() => Named("Wide test colours");

	private static byte[] Named(string name, bool grey = false)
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
		if (grey)
		{
			tags.Add(("kTRC", curve));
		}
		else
		{
			tags.Add(("rXYZ", Xyz(0.60974, 0.31111, 0.01947)));
			tags.Add(("gXYZ", Xyz(0.20528, 0.62567, 0.06087)));
			tags.Add(("bXYZ", Xyz(0.14919, 0.06322, 0.74457)));
			tags.Add(("rTRC", curve));
			tags.Add(("gTRC", curve));
			tags.Add(("bTRC", curve));
		}
		int start = 128 + 4 + tags.Count * 12, size = start + tags.Sum(t => (t.Data.Length + 3) & ~3);
		byte[] all = new byte[size];
		BinaryPrimitives.WriteInt32BigEndian(all, size);
		BinaryPrimitives.WriteInt32BigEndian(all.AsSpan(8), 0x02100000);
		(grey ? "mntrGRAYXYZ "u8 : "mntrRGB XYZ "u8).CopyTo(all.AsSpan(12));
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
			string at = Put("turn.jpg", bytes);
			void Turn()
			{
				if (Disk)
				{
					PhotosKeep.Save(at, 1, File.GetLastWriteTimeUtc(at));
				}
				else
				{
					Put("turn.jpg", PhotosKeep.WithWay(BytesOf(at), PhotosKeep.Turned(Read(at).Way, 1)));   // (what is written, without writing it; "window" does)
				}
			}
			uint[] before = Dots(new PngLike(at).Stored);
			List<(string, string)> facts = PhotosFacts.Read(at, 1, 1, CancellationToken.None).Where(f => f.Name is not ("Changed" or "Size")).ToList();
			PhotosSheet was = Read(at);
			Turn();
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
				Turn();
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
		string changed = Put("changed.jpg", noted);
		if (Disk)
		{
			File.SetAttributes(changed, FileAttributes.ReadOnly);
			bool kept = false;
			try { PhotosKeep.Save(changed, 1, File.GetLastWriteTimeUtc(changed)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { kept = true; }
			File.SetAttributes(changed, FileAttributes.Normal);
			T.Check("a read-only file is left alone", kept && File.ReadAllBytes(changed).AsSpan().SequenceEqual(noted) && !File.Exists(changed + ".part"));
		}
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
			using MemoryStream s = new MemoryStream(BytesOf(path));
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
		string empty = Fails(Put("empty.jpg", Array.Empty<byte>())), noise = Fails(Put("noise.jpg", Enumerable.Range(0, 5000).Select(i => (byte)(i * 31 + i / 7)).ToArray())), missing = Fails(Path.Combine(Here, "not there.jpg"));
		T.Check("what cannot be read is told in words", empty.Length > 0 && noise.Length > 0 && missing.Length > 0, $"{empty} / {noise} / {missing}");
		string half = Put("half.jpg", good[..(good.Length / 2)]);
		string said;
		try { PhotosSheet s = Read(half, 600, 600); said = s.Cut ? "shown, cut" : ""; } catch (Exception ex) { said = PhotosReader.Words(ex); }
		T.Check("half a JPEG is shown as far as it goes, and it is noticed", said.Length > 0, said);
		byte[] png = BytesOf(Put("x.png", new PngBitmapEncoder(), Scene(500, 400)));
		string halfPng = Put("half.png", png[..(png.Length / 2)]);
		try { PhotosSheet s = Read(halfPng); said = s.Cut ? "shown, cut" : ""; } catch (Exception ex) { said = PhotosReader.Words(ex); }
		T.Check("half a PNG too", said.Length > 0 && !Read(Path.Combine(Here, "x.png")).Cut, said);
		if (!Disk)
		{
			return;
		}
		string free = Write("free.jpg", good);
		Read(free);
		File.Move(free, free + "2");
		File.Delete(free + "2");
		T.Check("a file that was shown can be renamed and deleted", !File.Exists(free));
	}

	private static byte[] Gif(int w = 80, int h = 60)
	{
		// three pictures: all red, a green square laid on it, a blue one where the green one was taken away
		GifBitmapEncoder e = new GifBitmapEncoder();
		foreach (uint c in new[] { 0xFFFF0000u, 0xFF00FF00u, 0xFF0000FFu })
		{
			BitmapMetadata m = new BitmapMetadata("gif");
			m.SetQuery("/grctlext/Delay", (ushort)5);
			m.SetQuery("/grctlext/Disposal", (byte)1);
			e.Frames.Add(BitmapFrame.Create(Of(Enumerable.Repeat(c, w * h).ToArray(), w, h), null, m, null));
		}
		MemoryStream s = new MemoryStream();
		e.Save(s);
		return s.ToArray();
	}

	private static void Films()
	{
		string at = Put("film\\moves.gif", Gif());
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
		Drop(Path.Combine(Here, "film"));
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
		byte[][] some = Enumerable.Range(0, Math.Min(n, 4)).Select(i => Jpeg(Scene(w, h, i + 1), 88)).ToArray();
		for (int i = 1; i <= n; i++)
		{
			Put(name + "\\IMG " + i + ".jpg", some[i % some.Length]);
		}
		return Path.Combine(Here, name);
	}

	private static void Windows_()
	{
		// (real files, and few of them: this part saves, deletes and brings back)
		int[] numbers = Disk ? Enumerable.Range(1, 12).ToArray() : new[] { 1, 2, 3, 10 };
		string dir = Path.Combine(Here, "walk"), next = $"IMG {numbers[3]}.jpg";
		byte[] one = Jpeg(Scene(1500, 1000, 1), 88), other = Jpeg(Scene(1500, 1000, 2), 88);
		foreach (int i in numbers)
		{
			Write($"walk\\IMG {i}.jpg", i % 2 == 0 ? one : other);
		}
		Write("walk\\IMG 3b.jpg", "no picture"u8.ToArray());
		Write("walk\\words.txt", "no picture"u8.ToArray());
		bool refused = false;
		try { PhotosKeep.Save(Path.Combine(dir, "IMG 1.jpg"), 1, DateTime.UtcNow.AddDays(-1.0)); } catch (PhotosTrouble) { refused = true; }
		T.Check("a file somebody else changed is left alone", refused && File.ReadAllBytes(Path.Combine(dir, "IMG 1.jpg")).AsSpan().SequenceEqual(other));
		PhotosWindow w = Opened(Path.Combine(dir, "IMG 2.jpg"));
		T.Until(() => w.Count > 0);
		T.Check("the folder in Explorer's order", string.Join("|", w.QaNames) == string.Join("|", new[] { "IMG 1.jpg", "IMG 2.jpg", "IMG 3.jpg", "IMG 3b.jpg" }.Concat(numbers.Skip(3).Select(i => $"IMG {i}.jpg"))), string.Join("|", w.QaNames));
		w.QaPress(Key.Right);
		T.Until(() => w.Stage.Sheet?.Path.EndsWith("IMG 3.jpg") == true);
		T.Check("the next picture", w.Shown.EndsWith("IMG 3.jpg") && w.Stage.Sheet?.Path == w.Shown, w.Title);
		w.QaPress(Key.Right);
		T.Until(() => w.QaTrouble.Length > 0);
		T.Check("a broken one says so and the next goes on", w.QaTrouble.Length > 0, w.QaTrouble);
		w.QaPress(Key.Right);
		T.Until(() => w.Stage.Sheet?.Path == w.Shown);
		T.Check("after a broken one", w.QaTrouble.Length == 0 && w.Shown.EndsWith(next));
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
		double most = 0.0, small = 0.0;
		for (int i = 0; i < 60; i++)
		{
			st.QaStep(1.0 / 60.0);
			// (until it is larger than the window it stays in the middle of the room it has, and the point under the pointer gives way a little)
			double off = (Of(at) - under).Length;
			if (st.Lies.Width > st.ActualWidth + 49.0 && st.Lies.Height > st.ActualHeight + 49.0)
			{
				most = Math.Max(most, off);
			}
			else
			{
				small = Math.Max(small, off);
			}
		}
		T.Check("closer at the pointer", most < 1.5 && small < 40.0 && (Of(at) - under).Length < 1.5 && Math.Abs(st.Percent - 160.0) < 0.1, $"moved {most:0.00} pixels under the pointer, {small:0.00} before it was larger than the window, {st.Percent:0}%");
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
		T.Check("deleted to the Recycle Bin, the next one is shown", !File.Exists(gone) && w.Shown.EndsWith("IMG 2.jpg") && w.Count == numbers.Length, w.Shown + ", " + w.Count);
		FileUndo.Said = null;
		w.QaPress(Key.Z, ctrl: true);
		T.Until(() => File.Exists(gone) && w.Count == numbers.Length + 1, 8000);
		T.Check("and brought back", File.Exists(gone) && w.Count == numbers.Length + 1, w.Count.ToString());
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
		byte[] a = Jpeg(Scene(6000, 4000, 1), 90), b = Jpeg(Scene(6000, 4000, 2), 90);
		string[] large = Enumerable.Range(1, 5).Select(i => Put($"large\\L{i}.jpg", i % 2 == 1 ? a : b)).ToArray();
		T.Note($"     24 MP JPEG of {a.Length / 1048576.0:0.0} MB");
		List<double> whole = new List<double>(), scaled = new List<double>();
		for (int i = 0; i < 3; i++)
		{
			scaled.Add(Ms(() => Read(large[0], 1016, 664)));
			whole.Add(Ms(() => Read(large[0], 6000, 4000)));
		}
		T.Note($"     read for the window: {string.Join(", ", scaled.Select(m => m.ToString("0")))} ms; all its pixels: {string.Join(", ", whole.Select(m => m.ToString("0")))} ms");
		for (int round = 0; round < (int.TryParse(Environment.GetEnvironmentVariable("PHOTOS_ROUNDS"), out int rounds) ? rounds : 2); round++)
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
		string huge = Put("large\\H.jpg", Jpeg(Scene(12000, 8333, 3), 85));
		T.Note($"     100 MP JPEG of {BytesOf(huge).Length / 1048576.0:0.0} MB: read for the window in {Ms(() => Read(huge, 1016, 664)):0} ms");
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
		Drop(dir);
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
		Drop(dir);
	}

	private static void Edits()
	{
		string dir = Path.Combine(Here, "edit");
		string at = Write("edit\\mark.jpg", PhotosKeep.WithWay(Jpeg(Read(Put("m1.jpg", Marked(1, 400, 240))).Picture, 96, Notes()), 1));   // (a real file: it is written over in the end)
		PhotosWindow w = Opened(at);
		T.Check("one in the folder", T.Until(() => w.Count == 1), $"{string.Join("|", w.QaNames)}; {w.QaState}");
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
		if (Disk)
		{
			// the file is held for a moment while the new one takes its place
			string busy = Write("edit\\busy.jpg", original), half = busy + ".part";
			File.WriteAllBytes(half, new byte[] { 1, 2, 3 });
			FileStream held = new FileStream(busy, FileMode.Open, FileAccess.Read, FileShare.None);
			_ = System.Threading.Tasks.Task.Delay(120).ContinueWith(_ => held.Dispose());
			PhotosKeep.Instead(half, busy);
			T.Check("a file that is held for a moment is waited for", File.ReadAllBytes(busy).Length == 3 && !File.Exists(half));
		}
		object one = new object(), two = new object();
		StayOn.Ask(one, true);
		StayOn.Ask(two, true);
		StayOn.Ask(one, false);
		bool still = StayOn.Now;
		StayOn.Ask(two, false);
		T.Check("the screen stays on while one of them still asks", still && !StayOn.Now);
		DataObject data = PhotosWindow.Packed(Path.Combine(dir, "turned.png"), -1, 1);
		T.Check("for the clipboard", data.GetImage() is BitmapSource { PixelWidth: 200, PixelHeight: 120 });

		// the question while a piece is being cut: Enter is for the answer that is chosen, and the one that is chosen can be another
		T.Until(() => w.Stage.Sheet?.Path == w.Shown && !w.QaBusy);
		w.Crop();
		w.CopyTo(at, null, 50, 30);
		bool asked = w.QaCard.Length > 0;
		Below<FilesButton>(w).First(static b => System.Windows.Automation.AutomationProperties.GetName(b) == "Cancel").Focus();
		Hit(w, Key.Enter);
		T.Check("Enter on Cancel: the question goes, the piece stays, nothing is written", asked && w.QaCard.Length == 0 && w.QaCrop != null && !w.QaFull && File.ReadAllBytes(at).AsSpan().SequenceEqual(original), $"{asked} {w.QaCard} {w.QaCrop != null}");
		w.CopyTo(at, null, 50, 30);
		w.QaCrop!.Focus();   // (the user clicks on the picture while it is asked)
		Hit(w, Key.Enter);
		bool goesBack = w.QaCard.Length > 0 && FocusManager.GetFocusedElement(w) is FilesButton && File.ReadAllBytes(at).AsSpan().SequenceEqual(original);
		done = false;
		Hit(w, Key.Enter);
		T.Until(() => done, 6000);
		T.Check("from elsewhere Enter goes to the question first, then it answers", goesBack && done && Read(at) is { W: 50, H: 30 }, $"{goesBack} {done} {Read(at).W} x {Read(at).H}");
		T.Until(() => !w.QaBusy);
		w.Close();
	}

	// A key as the window gets it, without the keyboard.
	private static void Hit(Window w, Key key)
	{
		UIElement at = FocusManager.GetFocusedElement(w) as UIElement ?? w;
		foreach (RoutedEvent what in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.KeyDownEvent })
		{
			KeyEventArgs e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!, 0, key) { RoutedEvent = what };
			at.RaiseEvent(e);
			if (e.Handled)
			{
				return;
			}
		}
	}

	internal static IEnumerable<T1> Below<T1>(DependencyObject of) where T1 : DependencyObject
	{
		for (int i = 0; i < VisualTreeHelper.GetChildrenCount(of); i++)
		{
			DependencyObject c = VisualTreeHelper.GetChild(of, i);
			if (c is T1 one)
			{
				yield return one;
			}
			foreach (T1 deeper in Below<T1>(c))
			{
				yield return deeper;
			}
		}
	}

	internal static bool Has(object of, string field) => of.GetType().GetField(field, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(of) switch { null => false, System.Collections.ICollection c => c.Cast<object?>().Any(static o => o != null), _ => true };

	// ----- what is decided, with numbers, words and bytes in memory: no file and no window, so this part may run on any PC

	internal static void Rules(AppsDiagnostics.Test t)
	{
		T = t;
		T.Check("photos: turned again while it was saved, the rest of it is left", Enumerable.Range(0, 4).All(static now => Enumerable.Range(0, 4).All(w => (w + PhotosRules.Left(now, w)) % 4 == now && PhotosRules.Left(now, w) is >= 0 and < 4)) && PhotosRules.Left(2, 1) == 1 && PhotosRules.Left(0, 1) == 3 && PhotosRules.Left(0, -1) == 1);

		DateTime a = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);
		List<(string Path, DateTime)> old = PhotosRules.Old(new[] { ("same", a), ("written since", a), ("an older one put back", a), ("drive away", a) }, p => p switch { "same" => a, "written since" => a.AddTicks(1L), "an older one put back" => a.AddYears(-1), _ => PhotosRules.Nowhere });
		T.Check("photos: every picture of another time than its file is old, one that cannot be asked is not", string.Join("|", old.Select(static o => o.Path)) == "written since|an older one put back", string.Join("|", old.Select(static o => o.Path)));

		bool full = false;
		try { PhotosRules.Part("x.jpg", static _ => true); } catch (PhotosTrouble) { full = true; }
		T.Check("photos: the half written file takes a name nobody has", PhotosRules.Part("x.jpg", static _ => false) == "x.jpg.part" && PhotosRules.Part("x.jpg", static n => n is "x.jpg.part" or "x.jpg.2.part") == "x.jpg.3.part" && full);

		T.Check("photos: only a profile for red, green and blue goes along", PhotosRules.Coloured(Named("a")) && !PhotosRules.Coloured(Named("a", grey: true)) && !PhotosRules.Coloured(default) && !PhotosRules.Coloured(Named("a").AsSpan(0, 19)));
		T.Check("photos: dots to the inch that can be meant", PhotosRules.Dense(300.0) == 300.0 && PhotosRules.Dense(0.0) == 96.0 && PhotosRules.Dense(double.NaN) == 96.0 && PhotosRules.Dense(double.PositiveInfinity) == 96.0);

		string[] lost = { PhotosRules.Lost(false, 8, false, false), PhotosRules.Lost(true, 8, false, false), PhotosRules.Lost(false, 16, false, false), PhotosRules.Lost(true, 16, false, false), PhotosRules.Lost(false, 8, true, false), PhotosRules.Lost(true, 16, false, true) };
		T.Check("photos: the question says what is lost besides", lost.SequenceEqual(new[] { "", " Its notes (date, camera) are lost too.", " Its 16 bit depth is lost too.", " Its notes (date, camera) and its 16 bit depth are lost too.", " Its colours for print (CMYK) are lost too.", " Its notes (date, camera), its 16 bit depth and its colour profile are lost too." }), string.Join(" /", lost));

		static byte[] Piece(string kind, string data)
		{
			byte[] b = new byte[12 + data.Length];
			BinaryPrimitives.WriteInt32BigEndian(b, data.Length);
			System.Text.Encoding.Latin1.GetBytes(kind + data).CopyTo(b, 4);
			return b;
		}
		byte[] Made(params byte[][] pieces) => new byte[8].Concat(pieces.SelectMany(static p => p)).Concat(Piece("IEND", "")).ToArray();
		byte[] size = Piece("IHDR", new string('\0', 13)), noted = Made(size, Piece("pHYs", "123456789"), Piece("iTXt", "XML:com.adobe.xmp\0"));
		bool reads = true;
		for (int i = 0; i < noted.Length - 12; i++)
		{
			reads &= !PhotosRules.Noted(noted.AsSpan(0, i));   // (cut anywhere: no harm, and nothing that is not whole)
		}
		T.Check("photos: notes in a PNG", PhotosRules.Noted(noted) && PhotosRules.Noted(Made(size, Piece("eXIf", "II"))) && PhotosRules.Noted(Made(size, Piece("tEXt", "Software\0x"), Piece("tEXt", "Author\0x"))) && !PhotosRules.Noted(Made(size, Piece("tEXt", "Software\0x"), Piece("gAMA", "1234"))) && !PhotosRules.Noted(Made(size)) && reads);

		// the slide show: goes on, down, up; stopped by the user, down, up; waits for a picture, down, down again (its timer came once more), up
		(bool Screen, bool Starts, bool Rests) d1 = PhotosRules.Show(true, true, false), u1 = PhotosRules.Show(false, false, d1.Rests), d2 = PhotosRules.Show(true, false, false), u2 = PhotosRules.Show(false, false, d2.Rests), d3 = PhotosRules.Show(true, false, PhotosRules.Show(true, true, false).Rests), u3 = PhotosRules.Show(false, false, d3.Rests), same = PhotosRules.Show(false, true, false);
		T.Check("photos: a slide show that nobody sees rests and lets the screen go off", d1 == (false, false, true) && u1 == (true, true, false) && d2 == (false, false, false) && u2 == (true, false, false) && d3.Rests && u3 == (true, true, false) && same == (true, false, false));

		// what the reader finds in files that are only in memory
		PhotosWic.QaFiles = static path => Kept.TryGetValue(path, out (byte[], DateTime) f) ? f : null;
		try
		{
			PhotosSheet Seen(string name, byte[] bytes, out (double X, double Y) dpi)
			{
				string at = "Z:\\none\\" + name;
				Kept[at] = (bytes, a);
				using PhotosWic f = new PhotosWic(at, CancellationToken.None);
				dpi = f.Dpi;
				return f.Make(f.W, f.H, null, CancellationToken.None);
			}
			ushort[] many = Enumerable.Range(0, 40 * 30 * 3).Select(static i => (ushort)(i * 18)).ToArray();
			BitmapSource deep = BitmapSource.Create(40, 30, 300.0, 300.0, PixelFormats.Rgb48, null, many, 240), scan = BitmapSource.Create(40, 30, 600.0, 300.0, PixelFormats.Gray16, null, many, 80), plain = Scene(40, 30), grey = new FormatConvertedBitmap(plain, PixelFormats.Gray8, null, 0.0);
			BitmapMetadata png = new BitmapMetadata("png"), tif = new BitmapMetadata("tiff");
			png.SetQuery("/tEXt/{str=Author}", "A test");
			tif.SetQuery("/ifd/{ushort=306}", "2026:05:17 18:04:09");
			List<string> wrong = new List<string>();
			void Is(string what, PhotosSheet s, (double X, double Y) dpi, bool notes, int bits, bool print, bool toned, double x, double y)
			{
				if (s.Noted != notes || s.Bits != bits || s.Print != print || s.Toned != toned || Math.Abs(dpi.X - x) > 0.1 || Math.Abs(dpi.Y - y) > 0.1)
				{
					wrong.Add($"{what}: notes {s.Noted}, {s.Bits} bits, print {s.Print}, toned {s.Toned}, {dpi.X:0.#} x {dpi.Y:0.#}");
				}
			}
			(double X, double Y) d;
			Is("16 bit PNG", Seen("deep.png", Encoded(new PngBitmapEncoder(), deep, png), out d), d, true, 16, false, false, 300.0, 300.0);
			Is("PNG", Seen("plain.png", Encoded(new PngBitmapEncoder(), plain), out d), d, false, 8, false, false, 96.0, 96.0);
			Is("16 bit TIFF", Seen("scan.tif", Encoded(new TiffBitmapEncoder(), scan, tif), out d), d, true, 16, false, false, 600.0, 300.0);
			Is("TIFF", Seen("plain.tif", Encoded(new TiffBitmapEncoder(), plain), out d), d, false, 8, false, false, 96.0, 96.0);
			Is("grey JPEG with a grey profile", Seen("toned.jpg", Coloured(Jpeg(grey), Named("Grey test", grey: true)), out d), d, false, 8, false, true, 96.0, 96.0);
			Is("grey JPEG", Seen("grey.jpg", Jpeg(grey), out d), d, false, 8, false, false, 96.0, 96.0);
			Is("CMYK JPEG", Seen("print.jpg", Jpeg(new FormatConvertedBitmap(plain, PixelFormats.Cmyk32, null, 0.0)), out d), d, false, 8, true, false, 96.0, 96.0);
			Is("JPEG with notes, held upright", Seen("noted.jpg", PhotosKeep.WithWay(Jpeg(PhotosKeep.Dense(plain, 300.0, 150.0), 92, Notes()), 6), out d), d, false, 8, false, false, 150.0, 300.0);
			Is("JPEG with notes that is named PNG", Seen("noted.png", Jpeg(plain, 92, Notes()), out d), d, true, 8, false, false, 96.0, 96.0);
			T.Check("photos: what would be lost is seen in the file", wrong.Count == 0, string.Join("; ", wrong));
			BitmapSource dense = PhotosKeep.Dense(plain, 300.0, 150.0);
			T.Check("photos: the same dots, so many to an inch", dense.DpiX == 300.0 && dense.DpiY == 150.0 && Dots(dense).AsSpan().SequenceEqual(Dots(plain)) && ReferenceEquals(PhotosKeep.Dense(dense, 300.0, 150.0), dense));
			// (notes of one JPEG in the next, whose dots to the inch are others: turned by a quarter)
			BitmapDecoder from = BitmapDecoder.Create(new MemoryStream(Jpeg(dense, 92, Notes())), BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
			byte[] next = Jpeg(PhotosKeep.Dense(new TransformedBitmap(dense, new RotateTransform(90.0)), 150.0, 300.0), 93, PhotosKeep.Notes(from));
			BitmapFrame made = BitmapDecoder.Create(new MemoryStream(next), BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
			object? maker = (made.Metadata as BitmapMetadata)?.GetQuery("/app1/ifd/{ushort=271}");
			Seen("next.jpg", next, out d);
			T.Check("photos: the notes go along, the dots to the inch are the new ones", made.PixelWidth == 30 && Math.Abs(made.DpiX - 150.0) < 0.1 && Math.Abs(made.DpiY - 300.0) < 0.1 && Math.Abs(d.X - 150.0) < 0.1 && maker is "Testmaker", $"{made.PixelWidth} wide, {made.DpiX:0.#} x {made.DpiY:0.#}, {maker}");
		}
		finally
		{
			PhotosWic.QaFiles = null;
			Kept.Clear();
		}
	}

	private static byte[] Encoded(BitmapEncoder e, BitmapSource b, BitmapMetadata? notes = null)
	{
		e.Frames.Add(BitmapFrame.Create(b, null, notes, null));
		MemoryStream s = new MemoryStream();
		e.Save(s);
		return s.ToArray();
	}

	private static BitmapFrame Frame(string path)
	{
		using MemoryStream s = new MemoryStream(File.ReadAllBytes(path));
		return BitmapDecoder.Create(s, BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
	}

	// What a second review found. Real files that another program writes over, a folder that goes away, windows that go down to the bar:
	// only with "all", and that is only for a virtual machine.
	private static void Second()
	{
		if (!Disk)
		{
			return;
		}
		byte[] one = Jpeg(Scene(1500, 1000, 1), 88), two = Jpeg(Scene(1500, 1000, 2), 88), tall = Jpeg(Scene(900, 1400, 3), 88);
		DateTime later = DateTime.UtcNow.AddMinutes(1.0);
		void Other(string path, byte[] bytes)   // another program writes it
		{
			File.WriteAllBytes(path, bytes);
			File.SetLastWriteTimeUtc(path, later = later.AddSeconds(5.0));
		}
		static bool Holds(string path, byte[] bytes) => File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes);
		string[] p = Enumerable.Range(1, 6).Select(i => Write($"second\\P {i}.jpg", i % 2 == 0 ? one : two)).ToArray();
		string dir = Path.GetDirectoryName(p[0])!;
		PhotosWindow w = Opened(p[0]);
		PhotosStage st = w.Stage;
		List<string> came = new List<string>();
		w.QaCame = came.Add;
		bool Quiet() => T.Until(() => st.Sheet?.Path == w.Shown && !w.QaBusy && !st.Moving, 6000);
		bool Ends(string how) => T.Until(() => came.Contains(how), 8000);
		void Goes(string to) { w.Look(to); Quiet(); T.Rest(60); Quiet(); }
		Int32Rect piece = new Int32Rect(10, 10, 300, 200);

		// never over a file that is another one than the picture on the screen
		T.Until(() => w.Count == 6 && w.QaHas(p[1]) && w.QaHas(p[2]) && !w.QaBusy);
		Other(p[1], tall);
		w.QaPress(Key.Right);
		bool stale = st.Sheet is { W: 1500 } && w.Shown == p[1];
		w.CopyTo(p[1], piece, 0, 0);
		w.QaAnswer("Replace");
		bool refused = Ends("refused");
		T.Check("replace: a neighbour that was written after it was read ahead is left alone", stale && refused && !came.Contains("copied") && Holds(p[1], tall) && w.QaCard.Contains("changed"), $"{stale} {refused} {w.QaCard}");
		T.Check("... and then the new one is shown", T.Until(() => st.Sheet is { H: 1400 } && w.QaTime(p[1]) == File.GetLastWriteTimeUtc(p[1]), 6000), $"{st.Sheet?.W} x {st.Sheet?.H}");
		Quiet();
		came.Clear();
		w.CopyTo(p[1], piece, 0, 0);
		bool asks = w.QaCard.StartsWith("This replaces");
		Other(p[1], one);
		w.QaAnswer("Replace");
		T.Check("replace: a file that is written while it is asked is left alone", asks && Ends("refused") && Holds(p[1], one), w.QaCard);
		T.Until(() => st.Sheet is { W: 1500 });
		Quiet();
		T.Until(() => w.QaHas(p[2]) && !w.QaBusy);
		Other(p[2], tall);
		w.QaFresh();
		T.Check("coming back to the window: the pictures beside it are asked too", T.Until(() => w.QaTime(p[2]) == File.GetLastWriteTimeUtc(p[2]), 6000) && w.Shown == p[1], $"{w.QaTime(p[2]):HH:mm:ss} and {File.GetLastWriteTimeUtc(p[2]):HH:mm:ss}");

		// turned once more while it is being saved: nothing else runs on this thread between these three keys
		Goes(p[3]);
		w.QaPress(Key.R);
		w.QaPress(Key.S, ctrl: true);
		w.QaPress(Key.R);
		T.Until(() => st.Sheet is { Way: 6 } && !w.QaBusy, 8000);
		T.Rest(100);
		T.Check("turned once more while it is saved: one turn is in the file, the other is left", Read(p[3]).Way == 6 && w.QaCanSave && (st.Quarters % 4 + 4) % 4 == 1, $"way {Read(p[3]).Way}, {st.Quarters} left");

		// a file of the user that has the name of the half written one
		byte[] his = "a download that is to go on"u8.ToArray();
		File.WriteAllBytes(p[4] + ".part", his);
		Goes(p[4]);
		w.QaPress(Key.R);
		w.QaPress(Key.S, ctrl: true);
		bool saved = T.Until(() => st.Sheet is { Way: 6 } && !w.QaBusy, 8000);
		came.Clear();
		w.CopyTo(p[4], null, 200, 300);
		w.QaAnswer("Replace");
		saved &= Ends("copied");
		T.Check("another file that ends with .part is not touched", saved && Holds(p[4] + ".part", his) && Directory.GetFiles(dir, "*.part").Length == 1 && Read(p[4]) is { W: 200, H: 300 }, string.Join(", ", Directory.GetFiles(dir, "*.part").Select(Path.GetFileName)));
		File.Delete(p[4] + ".part");

		// a drive that is away for a moment
		T.Until(() => !w.QaBusy);
		Goes(p[0]);
		T.Until(() => w.QaHas(p[1]) && w.QaHas(p[2]) && !w.QaBusy);
		string far = p.First(x => !w.QaHas(x));
		Directory.Move(dir, dir + " away");
		w.QaFresh();
		bool told = T.Until(() => w.QaCard.Contains("cannot be reached"), 6000), kept = w.Count == 6 && w.Shown == p[0] && w.QaTrouble.Length == 0 && st.Sheet?.Path == p[0];
		w.Look(far);
		bool lost = T.Until(() => w.QaTrouble.Length > 0, 6000);
		Directory.Move(dir + " away", dir);
		w.QaFresh();
		bool back = T.Until(() => st.Sheet?.Path == far && w.QaTrouble.Length == 0, 6000);
		string how = back ? "" : $"; {Path.GetFileName(far)} there {File.Exists(far)}, on the stage {Path.GetFileName(st.Sheet?.Path)}, {w.QaReader}";
		if (!back)
		{
			w.QaFresh();
			how += $"; asked once more: {T.Until(() => st.Sheet?.Path == far && w.QaTrouble.Length == 0, 3000)}";
		}
		T.Check("a folder that is away for a moment: nothing is forgotten, and it comes back", told && kept && lost && back, $"said {told}, kept {kept}, not there {lost}, back {back}; {w.QaCard}; {w.QaTrouble}{how}");
		Goes(p[1]);
		Other(p[2], "no picture"u8.ToArray());
		w.QaFresh();
		T.Rest(200);
		w.Look(p[2]);
		bool broken = T.Until(() => w.QaTrouble.Length > 0, 6000);
		T.Until(() => !w.QaBusy);
		Other(p[2], one);
		w.QaPress(Key.Left);
		Quiet();
		w.QaPress(Key.Right);
		T.Check("a broken picture is read once more when one comes back to it", broken && T.Until(() => st.Sheet?.Path == p[2] && w.QaTrouble.Length == 0, 6000), w.QaTrouble);

		// nobody sees it
		double seconds = PhotosWindow.ShowSeconds;
		PhotosWindow.ShowSeconds = 0.5;
		PhotosFull.QaScreen = new System.Drawing.Rectangle(-9000, -7000, 1600, 900);
		try
		{
			Quiet();
			w.QaPress(Key.F5);
			T.Rest(100);
			bool on = w.Shows && StayOn.Now;
			w.WindowState = WindowState.Minimized;
			T.Rest(150);
			string at = w.Shown;
			T.Rest(1600);
			bool rests = w.Shown == at && !StayOn.Now;
			w.WindowState = WindowState.Normal;
			bool goes = T.Until(() => w.Shown != at, 5000) && StayOn.Now;
			w.QaPress(Key.Space);
			T.Rest(100);
			at = w.Shown;
			w.WindowState = WindowState.Minimized;
			T.Rest(200);
			w.WindowState = WindowState.Normal;
			T.Rest(1600);
			bool stays = w.Shown == at && w.Shows;
			w.QaPress(Key.Escape);
			T.Check("a slide show down on the bar rests and lets the screen go off; one that was stopped stays so", on && rests && goes && stays && !StayOn.Now, $"on {on}, rests {rests}, goes on {goes}, stays stopped {stays}, screen {StayOn.Now}");
		}
		finally
		{
			PhotosFull.QaScreen = null;
			PhotosWindow.ShowSeconds = seconds;
		}
		w.Close();

		// a moving picture: another look, and down on the bar
		string gif = Write("second\\moves.gif", Gif()), other = Write("second\\moves 2.gif", Gif());
		w = Opened(gif);
		st = w.Stage;
		T.Until(() => st.QaFilm != null && !w.QaBusy);
		ImageSource? film = st.QaFilm;
		SmallApp.Restyle();
		int turns = w.QaFilmTurns;
		T.Check("another look: a moving picture goes on", film != null && ReferenceEquals(st.QaFilm, film) && T.Until(() => w.QaFilmTurns > turns + 2), $"{ReferenceEquals(st.QaFilm, film)}, {w.QaFilmTurns - turns} steps");
		w.WindowState = WindowState.Minimized;
		w.Look(other);
		T.Until(() => st.Sheet?.Path == other);
		T.Rest(700);
		turns = w.QaFilmTurns;
		w.WindowState = WindowState.Normal;
		T.Check("one that comes while nobody sees it waits", turns == 0 && T.Until(() => w.QaFilmTurns > 2), $"{turns} steps, then {w.QaFilmTurns}");
		w.Close();

		// a screen with another scaling; another look while one is close
		w = Opened(Write("second\\large.jpg", Jpeg(Scene(3600, 2400, 1), 88)));
		st = w.Stage;
		T.Until(() => st.Sheet?.Path == w.Shown && !w.QaBusy && !st.Moving);
		DpiScale was = VisualTreeHelper.GetDpi(w);
		int wide = st.Sheet!.Picture.PixelWidth;
		VisualTreeHelper.SetRootDpi(w, new DpiScale(was.DpiScaleX * 1.5, was.DpiScaleY * 1.5));
		bool now = Math.Abs(st.Dpi - was.PixelsPerDip * 1.5) < 0.01, more = T.Until(() => st.Sheet?.Picture.PixelWidth > wide * 1.4, 6000);
		VisualTreeHelper.SetRootDpi(w, was);
		T.Check("on a screen with another scaling the picture is read for its dots", now && more && T.Until(() => st.Sheet?.Picture.PixelWidth == wide, 6000), $"{now}, {wide} and {st.Sheet?.Picture.PixelWidth} wide");
		T.Until(() => !w.QaBusy);
		st.Near(1.0 / st.Dpi, new Point(st.ActualWidth / 2.0, st.ActualHeight / 2.0), atOnce: true);
		bool sharp = T.Until(() => st.Sharp != null, 6000);
		SmallApp.Restyle();
		T.Check("another look: its own pixels come again", sharp && T.Until(() => st.Sharp != null, 6000));
		w.Close();

		// what a picture that is written over loses, and what it keeps
		ushort[] many = new ushort[400 * 300 * 3];
		for (int i = 0; i < many.Length; i++)
		{
			many[i] = (ushort)(i * 7);
		}
		BitmapMetadata png = new BitmapMetadata("png");
		png.SetQuery("/tEXt/{str=Author}", "A test");
		string deep = Write("loses\\deep.png", Encoded(new PngBitmapEncoder(), BitmapSource.Create(400, 300, 300.0, 300.0, PixelFormats.Rgb48, null, many, 2400), png));
		(string Said, bool Done) Over(string path, string how = "copied")
		{
			w = Opened(path);
			T.Until(() => !w.QaBusy);
			came.Clear();
			w.QaCame = came.Add;
			w.CopyTo(path, new Int32Rect(0, 0, 200, 100), 0, 0);
			string said = w.QaCard;
			w.QaAnswer("Replace");
			return (said, Ends(how));
		}
		(string Said, bool Done) r = Over(deep);
		BitmapFrame f = Frame(deep);
		T.Check("a scan: the question says what is lost, and it stays as large on paper", r.Done && r.Said.EndsWith(" Its notes (date, camera) and its 16 bit depth are lost too.") && f.PixelWidth == 200 && Math.Abs(f.DpiX - 300.0) < 0.1 && Math.Abs(f.DpiY - 300.0) < 0.1, $"{r.Said} {f.PixelWidth} wide, {f.DpiX:0.#} x {f.DpiY:0.#}");
		w.Close();
		byte[] photo = Jpeg(PhotosKeep.Dense(Scene(400, 300), 300.0, 150.0), 92, Notes());
		string noted = Write("loses\\noted.jpg", photo);
		w = Opened(noted);
		T.Until(() => !w.QaBusy);
		w.QaPress(Key.R);
		T.Rest(300);
		T.Until(() => !w.QaBusy);
		came.Clear();
		w.QaCame = came.Add;
		w.CopyTo(noted, null, 0, 0);
		r.Said = w.QaCard;
		w.QaAnswer("Replace");
		r.Done = Ends("copied");
		f = Frame(noted);
		T.Check("a photo that is turned and written over: its notes go along, its dots to the inch turn with it", r.Done && !r.Said.Contains("lost too") && f.PixelHeight == 400 && Math.Abs(f.DpiX - 150.0) < 0.1 && Math.Abs(f.DpiY - 300.0) < 0.1 && PhotosFacts.Read(noted, 1, 1, CancellationToken.None).Any(static x => x.Value.Contains("1/250")), $"{r.Said} {f.PixelWidth} x {f.PixelHeight}, {f.DpiX:0.#} x {f.DpiY:0.#}");
		w.Close();
		Other(noted, photo);
		PhotosKeep.QaNoNotes = true;
		try
		{
			r = Over(noted, "refused");
			bool left = Holds(noted, photo) && w.QaCard.Contains("another name");
			string said = w.QaCard, without = Path.Combine(Here, "loses", "without.jpg");
			came.Clear();
			w.CopyTo(without, null, 0, 0);
			T.Check("notes that cannot be written again: the original stays, a copy can be made", r.Done && left && Ends("copied") && File.Exists(without) && Directory.GetFiles(Path.Combine(Here, "loses"), "*.part").Length == 0, said);
		}
		finally
		{
			PhotosKeep.QaNoNotes = false;
		}
		w.Close();
		string tinted = Write("loses\\wide.jpg", Coloured(Jpeg(PhotosKeep.Dense(Scene(400, 300), 96.0, 96.0), 92, Told()), Wide()));
		PhotosKeep.Copy(tinted, 0, Path.Combine(Here, "loses", "wide small.jpg"), 0, null, 200, 150, CancellationToken.None);
		BitmapFrame went = Frame(Path.Combine(Here, "loses", "wide small.jpg"));
		T.Check("a colour profile goes along once, and so do the notes and the words of the picture", Profiles(tinted) == 1 && Profiles(Path.Combine(Here, "loses", "wide small.jpg")) == 1 && (went.Metadata as BitmapMetadata) is { } words && words.CameraManufacturer == "Maker" && words.Title == "By the sea" && words.ContainsQuery("/xmp"), $"{Profiles(tinted)} before, {Profiles(Path.Combine(Here, "loses", "wide small.jpg"))} after; {(went.Metadata as BitmapMetadata)?.CameraManufacturer}, {(went.Metadata as BitmapMetadata)?.Title}: {string.Join(" ", went.Metadata as BitmapMetadata ?? Enumerable.Empty<string>())}");
		string toned = Write("loses\\toned.jpg", Coloured(Jpeg(new FormatConvertedBitmap(Scene(400, 300), PixelFormats.Gray8, null, 0.0), 96), Named("Grey test", grey: true)));
		r = Over(toned);
		T.Check("a grey profile is not put on a picture with three colours, and it is said", r.Done && r.Said.EndsWith(" Its colour profile is lost too.") && !Profile(toned).Contains("GRAY"), $"done {r.Done}; {r.Said} [{Profile(toned)}]");
		w.Close();
		T.Rest(100);
		Drop(dir);
		Drop(Path.Combine(Here, "loses"));
	}

	// What a review found: each of these was wrong once.
	private static void Found()
	{
		byte[] scene = Jpeg(Scene(1500, 1000, 1), 88);
		byte[] Heavy(int i) => Jpeg(Scene(1500, 1000, i), 88).Concat(new byte[1_200_000]).ToArray();   // (more than 1 MB: its small picture goes ahead)
		BitmapSource Flat(uint c) => Of(Enumerable.Repeat(c, 96 * 96).ToArray(), 96, 96);

		AppsKept.Set("photos.strip", null);   // (an earlier part may have left them on)
		AppsKept.Set("photos.details", null);

		// quick paging past pictures that are not read yet
		string[] quick = Enumerable.Range(1, 5).Select(i => Put($"quick\\P {i}.jpg", Heavy(i))).ToArray();
		(Small[quick[1]], Small[quick[2]]) = (Flat(0xFF20A040u), Flat(0xFFA04020u));
		using ManualResetEventSlim go = new ManualResetEventSlim(false);
		_reads = path =>
		{
			if (path != quick[0])
			{
				go.Wait(9000);
			}
		};
		PhotosWindow w = Opened(quick[0]);
		PhotosStage st = w.Stage;
		T.Until(() => w.Count == 5 && !st.Moving);
		w.Strips();
		T.Rest(200);
		w.QaPress(Key.Right);
		string? first = st.StandsFor;
		T.Rest(160);
		w.QaPress(Key.Right);
		string? second = st.StandsFor;
		T.Rest(400);
		bool keeps = st.StandsFor == quick[2];
		w.QaPress(Key.Right);   // (nobody gave this one a small picture; Windows may have made one by now)
		long since = Environment.TickCount64;
		bool gone = T.Until(() => st.Empty && (!st.Stands || st.StandsFor == quick[3]), 2500);
		since = Environment.TickCount64 - since;
		go.Set();
		T.Until(() => st.Sheet?.Path == w.Shown && !st.Moving);
		T.Check("a small picture stands only for its own file", first == quick[1] && second == quick[2] && keeps && gone && st.Sheet?.Path == quick[3] && st.QaOthers == 0, $"{Path.GetFileName(first)}, {Path.GetFileName(second)}, {keeps}, cleared {gone} after {since} ms, then {Path.GetFileName(st.Sheet?.Path)}");
		_reads = null;
		w.Strips();
		AppsKept.Set("photos.strip", null);

		// two fingers in one quick flick
		T.Until(() => !w.QaBusy && !st.Moving);
		string from = w.Shown;
		foreach (int d in new[] { 40, 40, 240, 300, 120, 30 })
		{
			st.Sideways(d);
			T.Rest(12);
		}
		string on = w.Shown;
		T.Rest(350);
		T.Until(() => !st.Moving);
		bool once = from == quick[3] && on == quick[4] && w.Shown == quick[4];
		st.Sideways(-120);
		st.Sideways(-120);
		T.Check("one quick flick is one picture, a wheel that tips one each time", once && w.Shown == quick[2], $"{Path.GetFileName(from)}, {Path.GetFileName(on)}, {Path.GetFileName(w.Shown)}");
		T.Until(() => !w.QaBusy && !st.Moving);
		w.Close();
		Drop(Path.GetDirectoryName(quick[0])!);

		// the same picture read again
		string at = Put("same\\a.jpg", scene);
		w = Opened(at);
		st = w.Stage;
		int reads = 0;
		bool slid = false;
		w.QaCame = what => reads += what == "picture" ? 1 : 0;
		bool Again()
		{
			slid |= st.QaOthers > 0 || st.QaSlide != 0.0;
			return reads > 0 && !w.QaBusy && !st.Moving;
		}
		T.Until(() => !w.QaBusy && !st.Moving);
		(reads, slid) = (0, false);
		w.QaPress(Key.R, shift: true);
		bool left = T.Until(Again) && !slid && st.Quarters == -1;
		reads = 0;
		for (int i = 0; i < 5; i++)
		{
			w.QaPress(Key.R);
		}
		bool round = T.Until(Again) && !slid && st.Quarters == 4;
		(reads, st) = (0, w.Stage);
		Put("same\\a.jpg", scene);   // (written again by another program)
		if (Disk)
		{
			File.SetLastWriteTimeUtc(at, DateTime.UtcNow.AddMinutes(1.0));
		}
		w.QaAgain();
		bool written = T.Until(Again) && !slid;
		T.Check("turned to the left, four times to the right, or written again: it stays where it is", left && round && written, $"{left} {round} {written}, slid {slid}");

		// ... while a piece of it is being cut
		w.QaPress(Key.R);
		T.Rest(250);
		T.Until(() => !w.QaBusy && !st.Moving);
		w.Crop();
		w.QaLean(5.0);
		T.Until(() => !st.Moving);
		(Int32Rect? Part, int W, int H)? cut = w.Cut();
		(string, string) size = w.QaCropSize;
		reads = 0;
		Put("same\\a.jpg", scene);
		if (Disk)
		{
			File.SetLastWriteTimeUtc(at, DateTime.UtcNow.AddMinutes(2.0));
		}
		w.QaAgain();
		T.Until(Again);
		T.Check("read again while it is cut: as straight as the scale says", st.Lean == 5.0 && cut is { Part: not null, W: 0, H: 0 } && cut.Equals(w.Cut()) && size == w.QaCropSize, $"{st.Lean}, {cut} and {w.Cut()}, {size} and {w.QaCropSize}");

		// the strip and the details asked for while the bar for cutting is there
		w.QaPress(Key.T);
		w.QaPress(Key.I);
		T.Rest(300);
		bool hidden = w.QaStripAt is { IsVisible: false } && w.QaDetailsAt is { IsVisible: false };
		w.Crop();
		T.Rest(50);
		bool there = w.QaStripAt is { IsVisible: true, Opacity: 1.0 } && w.QaDetailsAt is { IsVisible: true, Opacity: 1.0 };
		w.Crop();
		w.QaPress(Key.T);
		w.QaPress(Key.I);
		bool off = T.Until(() => w.QaStripAt == null && w.QaDetailsAt == null, 2000);
		w.Crop();
		T.Check("the strip and the details wait until the cutting is over", hidden && there && off && w.QaStripAt == null, $"{hidden} {there} {off}");
		w.Close();
		Drop(Path.GetDirectoryName(at)!);

		// a large picture that moves, read again for another size
		string gif = Put("gif\\large.gif", Gif(1400, 900));
		w = Opened(gif);
		st = w.Stage;
		T.Until(() => st.QaFilm != null && !w.QaBusy);
		ImageSource? film = st.QaFilm;
		int wide = st.Sheet?.Picture.PixelWidth ?? 0;
		(w.Width, w.Height) = (700.0, 500.0);
		T.Rest(100);
		reads = 0;
		w.QaCame = what => reads += what == "picture" ? 1 : 0;
		w.QaAgain();
		T.Until(() => reads > 0);
		int turns = w.QaFilmTurns;
		T.Until(() => w.QaFilmTurns > turns + 2);
		T.Check("a moving picture goes on when it was read for another size", film != null && ReferenceEquals(st.QaFilm, film) && w.QaFilmTurns > turns + 2 && st.Sheet?.Picture.PixelWidth is int less && less < wide, $"{wide} and {st.Sheet?.Picture.PixelWidth} wide, {w.QaFilmTurns - turns} steps");
		Put("gif\\large.gif", Gif(1400, 900));
		if (Disk)
		{
			File.SetLastWriteTimeUtc(gif, DateTime.UtcNow.AddMinutes(1.0));
		}
		w.QaAgain();
		T.Until(() => st.QaFilm != null && !ReferenceEquals(st.QaFilm, film));
		T.Check("and begins anew when its file is another one", st.QaFilm != null && !ReferenceEquals(st.QaFilm, film));
		w.Close();
		Drop(Path.GetDirectoryName(gif)!);

		// the colours of high contrast, made up here
		FilesLook look = new FilesLook(StyleKind.Mac, false);
		look.Pal.HighContrast = true;
		string dir = Path.Combine(Here, "plain");
		(string Name, long, DateTime)[] three = Enumerable.Range(1, 3).Select(static i => ($"S {i}.jpg", 1L, DateTime.UnixEpoch)).ToArray();
		foreach ((string name, _, _) in three)
		{
			Small[Path.Combine(dir, name)] = Flat(0xFF20A040u);
		}
		PhotosStrip strip = new PhotosStrip(look, static _ => { });
		strip.Takes(dir, three, 0);
		strip.QaOver(1);
		uint under = At(Drawn(strip, 300.0, PhotosStrip.High), strip.QaLies(1).X / 300.0 + 0.07, 0.5);
		strip.Close();
		T.Check("high contrast: the picture under the pointer is still seen", Near(under, 0x20A040, 4), $"{under:X8}");
		PhotosGlass glass = new PhotosGlass(look);
		BitmapSource none = Drawn(new PhotosChoice(glass, "Shape", new[] { "One", "Two", "Three" }, -1, static _ => { }), 200.0, 28.0, Brushes.White), two = Drawn(new PhotosChoice(glass, "Shape", new[] { "One", "Two", "Three" }, 1, static _ => { }), 200.0, 28.0, Brushes.White);
		int clear = Dots(none).Zip(Dots(two)).Take(200 * 4).Count(static p => !Near(p.First, p.Second, 90));   // (the upper edge only: no word reaches up there)
		T.Check("high contrast: the chosen word has an edge", clear > 15, $"{clear} dots");

		// another scaling: nothing keeps letters that were made for the other one
		PhotosKey key = new PhotosKey(glass, 0xE8C8, "", "Copy", null);
		PhotosChoice choice = new PhotosChoice(glass, "Shape", new[] { "One", "Two" }, 0, static _ => { });
		StackPanel both = new StackPanel { Children = { key, choice } };
		Drawn(both, 200.0, 80.0);
		bool had = Has(key, "_drawn") && Has(choice, "_drawn");
		VisualTreeHelper.SetRootDpi(both, new DpiScale(1.5, 1.5));
		T.Check("letters are made anew for another scaling", had && !Has(key, "_drawn") && !Has(choice, "_drawn"), $"{had} {Has(key, "_drawn")} {Has(choice, "_drawn")}");
	}

	private static BitmapSource Drawn(FrameworkElement e, double w, double h, Brush? under = null)
	{
		e.Measure(new Size(w, h));
		e.Arrange(new Rect(0.0, 0.0, w, h));
		e.UpdateLayout();
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			dc.DrawRectangle(under ?? Brushes.Black, null, new Rect(0.0, 0.0, w, h));
		}
		RenderTargetBitmap b = new RenderTargetBitmap((int)w, (int)h, 96.0, 96.0, PixelFormats.Pbgra32);
		b.Render(v);
		b.Render(e);
		b.Freeze();
		return b;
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
			Shot(T, T.Shot(w), "full");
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

	// Where everything stands, in every style and three sizes: the same gap on both sides of the picture, measured on what is drawn;
	// nothing lies on anything else.
	private static void Layouts()
	{
		string dir = Path.Combine(Here, "gaps");
		uint[] green = Enumerable.Repeat(0xFF00C800u, 3000 * 900).ToArray();
		Put("gaps\\a wide.png", Png(Of(green, 3000, 900)));
		Put("gaps\\b tall.png", Png(Of(green, 900, 3000)));
		Put("gaps\\c other.png", Png(Of(green, 1500, 1000)));
		List<string> gaps = new List<string>(), over = new List<string>(), said = new List<string>();
		MotionMode moved = Motion.Mode;
		Motion.Mode = MotionMode.Off;   // (only where things stand is asked here)
		foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 })
		{
			ShellStyle.ForTest = FilesLook.ForTest = kind;
			try
			{
				PhotosWindow w = new PhotosWindow(Path.Combine(dir, "a wide.png"), kind, false);
				T.Show(w, 1040.0, 740.0);
				T.Until(() => w.Stage.Sheet != null && w.Count == 3);
				foreach ((double x, double y) in new[] { (520.0, 360.0), (1040.0, 740.0), (1920.0, 1032.0) })
				{
					(w.Width, w.Height) = (x, y);
					foreach (string with in x > 1500.0 ? new[] { "", "strip details" } : new[] { "", "strip", "strip details", "details" })
					{
						if (with.Contains("strip") != (w.QaStrip != null)) { w.Strips(); }
						w.UpdateLayout();
						if (w.QaStrip is { } strip && strip.QaLies(w.QaNow) is var chosen && (chosen.Left < 0.0 || chosen.Right > strip.ActualWidth))
						{
							over.Add($"{kind} {x:0} {with}: the chosen one is not seen whole in the strip");
						}
						if (with.Contains("details") != (w.QaFacts > 0)) { w.Details(); T.Until(() => with.Contains("details") == (w.QaFacts > 0), 1500); }
						T.Until(() => !w.Stage.Moving, 1500);
						foreach (bool tall in new[] { false, true })
						{
							w.Look(Path.Combine(dir, tall ? "b tall.png" : "a wide.png"));
							T.Until(() => w.Stage.Sheet?.Path == w.Shown && !w.Stage.Moving && !w.QaBusy, 3000);
							w.UpdateLayout();
							string what = $"{kind} {x:0}x{y:0} {with}{(tall ? " tall" : " wide")}";
							Rect free = w.QaFree, lies = w.QaLies;
							if (Math.Abs(w.ActualWidth - x) < 1.0)
							{
								(double l, double r, double t, double b) = Green(w);
								double first = tall ? t - free.Top : l - free.Left, second = tall ? free.Bottom - b : free.Right - r;
								if (Math.Abs(first - second) > 1.0 || Math.Abs(first - 12.0) > 1.0)
								{
									gaps.Add($"{what}: {first:0.#} and {second:0.#}");
								}
								else if (with.Length == 0)
								{
									said.Add($"{kind} {x:0} {(tall ? "above and below" : "at the sides")} {first:0.#}/{second:0.#}");
								}
							}
							w.QaFlips();
							w.UpdateLayout();
							(Rect back, Rect on) = w.QaFlipsAt;
							w.QaUnseen();
							if (Math.Abs(back.Left - free.Left - (free.Right - on.Right)) > 1.0 || back.Left < lies.Left - 0.5 && back.Right > lies.Left + 0.5 || back.Right > on.Left)
							{
								over.Add($"{what}: the arrows {back.Left:0}..{back.Right:0} and {on.Left:0}..{on.Right:0} at a picture from {lies.Left:0} to {lies.Right:0}");
							}
							foreach ((string A, string B) in Crossed(w))
							{
								over.Add($"{what}: {A} on {B}");
							}
						}
					}
					if (w.QaFacts > 0) { w.Details(); }
					T.Rest(20);
					w.Crop();
					T.Until(() => !w.Stage.Moving, 1500);
					w.UpdateLayout();
					Rect bar = w.Of(w.QaCropBar!), picture = w.QaLies;
					if (w.QaFootSeen || bar.Left < 0.0 || bar.Right > w.ActualWidth || picture.IntersectsWith(bar) || picture.Height < 60.0)
					{
						over.Add($"{kind} {x:0}x{y:0} crop: {bar} and {picture}");
					}
					w.Crop();
					T.Until(() => !w.Stage.Moving, 1500);
				}
				w.Close();
			}
			finally
			{
				(ShellStyle.ForTest, FilesLook.ForTest) = (null, null);
			}
		}
		Motion.Mode = moved;
		T.Check("the same gap on both sides, on what is drawn", gaps.Count == 0, gaps.Count == 0 ? string.Join(", ", said) : string.Join("; ", gaps.Take(12)));
		T.Check("nothing lies on anything else", over.Count == 0, string.Join("; ", over.Distinct().Take(12)));
	}

	private static byte[] Png(BitmapSource b)
	{
		PngBitmapEncoder e = new PngBitmapEncoder();
		e.Frames.Add(BitmapFrame.Create(b));
		MemoryStream s = new MemoryStream();
		e.Save(s);
		return s.ToArray();
	}

	// The edges of what is green in the window, through the middle of the picture.
	private static (double Left, double Right, double Top, double Bottom) Green(PhotosWindow w)
	{
		BitmapSource shot = T.Shot(w);
		uint[] p = Dots(shot);
		int sw = shot.PixelWidth, sh = shot.PixelHeight, mx = (int)(w.QaLies.X + w.QaLies.Width / 2.0), my = (int)(w.QaLies.Y + w.QaLies.Height * 0.25);
		bool Is(int x, int y) => p[y * sw + x] is uint c && (c >> 8 & 255u) > 150u && (c >> 16 & 255u) < 70u && (c & 255u) < 70u;
		// (from its middle outwards: its small picture in the strip is green too)
		int l = mx, r = mx, t = my, b = my;
		while (l > 0 && Is(l - 1, my)) { l--; }
		while (r < sw - 1 && Is(r + 1, my)) { r++; }
		while (t > 0 && Is(mx, t - 1)) { t--; }
		while (b < sh - 1 && Is(mx, b + 1)) { b++; }
		return (l, r + 1, t, b + 1);
	}

	private static IEnumerable<(string, string)> Crossed(PhotosWindow w)
	{
		List<(string Name, Rect At)> all = w.QaParts().ToList();
		for (int i = 0; i < all.Count; i++)
		{
			Rect a = all[i].At;
			if (a.Left < -0.5 || a.Top < -0.5 || a.Right > w.ActualWidth + 0.5 || a.Bottom > w.ActualHeight + 0.5)
			{
				yield return (all[i].Name, $"the edge of the window ({a})");
			}
			for (int j = i + 1; j < all.Count; j++)
			{
				Rect both = Rect.Intersect(a, all[j].At);
				if (!both.IsEmpty && both.Width > 0.6 && both.Height > 0.6)
				{
					yield return (all[i].Name, all[j].Name);
				}
			}
		}
	}

	// Going to the next one by key and by hand, turned round half way; the give at the ends; and all of it at once without movement.
	private static void Moves()
	{
		string dir = Folder("moves", 5, 1500, 1000);
		PhotosWindow w = Opened(Path.Combine(dir, "IMG 1.jpg"));
		PhotosStage st = w.Stage;
		T.Until(() => w.Count == 5 && !w.QaBusy && !st.Moving);
		T.Rest(200);
		double wide = st.ActualWidth;
		w.QaPress(Key.Right);
		double began = st.QaSlide;
		st.QaStep(0.1);
		double on = st.QaSlide;
		bool two = st.QaOthers == 1;
		T.Rest(140);
		w.QaPress(Key.Left);   // (turned round before it was there)
		double turned = st.QaSlide;
		st.QaStep(1.2);
		T.Check("the next one slides in, and can be turned round half way", began > wide * 0.9 && on < began && on > 0.0 && two && turned < 0.0 && turned > -wide && st.QaSlide == 0.0 && st.QaOthers == 0 && w.Shown.EndsWith("IMG 1.jpg"), $"{began:0}, after 0.1 s {on:0}, turned round at {turned:0}");
		T.Until(() => !w.QaBusy);

		// with the hand
		st.BeginSwipe(new Point(500.0, 300.0));
		st.Swipe(-80.0);
		bool looks = st.QaOthers == 2;
		st.EndSwipe(0.0);
		st.QaStep(1.0);
		bool back = w.Shown.EndsWith("IMG 1.jpg") && st.QaSlide == 0.0;
		st.BeginSwipe(new Point(500.0, 300.0));
		st.Swipe(-wide * 0.45);
		st.EndSwipe(-900.0);
		double at = st.QaSlide;
		st.QaStep(1.2);
		T.Check("with the hand: a little goes back, far enough goes on from where the hand was", looks && back && Math.Abs(at - wide * 0.55) < 2.0 && w.Shown.EndsWith("IMG 2.jpg") && st.QaSlide == 0.0 && st.QaOthers == 0, $"{looks} {back} goes on at {at:0} of {wide:0}, {w.Shown[^9..]}");

		// the ends of its size
		T.Until(() => !w.QaBusy);
		double fit = st.Now;
		st.By(0.8, new Point(300.0, 300.0));
		double least = fit;
		for (int i = 0; i < 90; i++)
		{
			st.QaStep(1.0 / 120.0);
			least = Math.Min(least, st.Now);
		}
		T.Check("smaller than the whole gives a little and comes back", least < fit * 0.985 && least > fit * 0.9 && Math.Abs(st.Now - fit) < fit * 0.001 && st.Fits, $"down to {least / fit:0.000} of it");

		// quick keys: each one simply stands there
		for (int i = 0; i < 6; i++)
		{
			T.Until(() => w.QaHas(Path.Combine(dir, $"IMG {(i + 2) % 5 + 1}.jpg")), 2000);
			w.QaPress(Key.Right);
		}
		T.Check("keys in a hurry do not slide", st.QaOthers <= 1 && w.Stage.Sheet?.Path == w.Shown, $"{st.QaOthers} on their way");
		T.Until(() => !w.QaBusy && !st.Moving);

		// turned, leant, cut: what is saved is what one saw
		w.Crop();
		w.QaLean(5.0);
		st.QaStep(1.0);
		Rect lies = st.Lies;
		(Int32Rect? part, int cw, int ch) = w.Cut()!.Value;
		(int lw, int lh) = PhotosKeep.Left(1500, 1000, 5.0);
		T.Check("straightened: as much as is left without empty corners", part is { } q && (q.Width, q.Height) == (lw, lh) && lw is > 1250 and < 1400 && cw == 0 && ch == 0 && Math.Abs(lies.Width / lies.Height - 1.5) < 0.01, $"{lw} x {lh}");
		w.Crop();
		T.Check("and straight again when it is left", st.Lean == 0.0);

		// the arrows come with the pointer and go when it rests
		w.QaPoint(new Point(40.0, 400.0));
		bool came = w.QaFlipsSeen;
		T.Until(() => !w.QaFlipsSeen, 3500);
		T.Check("the arrows come with the pointer and go when it rests", came && !w.QaFlipsSeen);
		T.Until(() => !st.Moving && !w.QaBusy);
		(double n, string what) = QuietCount.During(600, 800);
		T.Check("quiet when it rests", n < 20.0 && !Frames.Moves, $"{n:0} a second: {what}");

		MotionMode was = Motion.Mode;
		Motion.Mode = MotionMode.Off;
		try
		{
			w.QaPress(Key.Right);
			bool stands = st.QaSlide == 0.0 && !st.Moving;
			w.QaPress(Key.D1);
			stands &= Math.Abs(st.Now * st.Dpi - 1.0) < 0.001 && !st.Moving;
			w.QaPress(Key.D0);
			w.Strips();
			w.Details();
			stands &= !st.Moving;
			T.Check("without movement everything is where it goes at once", stands, st.QaRest);
			w.Strips();
			w.Details();
		}
		finally
		{
			Motion.Mode = was;
		}
		w.Close();

		// what is saved straightened is the picture turned around its middle
		BitmapSource marked = Read(Put("lean.jpg", Marked(1, 900, 600))).Picture;
		BitmapSource leant = PhotosKeep.Leaned(marked, 7.0, null, CancellationToken.None);
		double a = 7.0 * Math.PI / 180.0;
		uint Seen(double u, double v) => At(marked, 0.5 + (Math.Cos(a) * u + Math.Sin(a) * v) / 900.0, 0.5 + (-Math.Sin(a) * u + Math.Cos(a) * v) / 600.0);
		int wrong = 0;
		foreach ((double u, double v) in new[] { (-300.0, -190.0), (300.0, -190.0), (-300.0, 190.0), (300.0, 190.0), (0.0, 0.0), (120.0, -60.0) })
		{
			wrong += Near(At(leant, 0.5 + u / leant.PixelWidth, 0.5 + v / leant.PixelHeight), Seen(u, v), 30) ? 0 : 1;
		}
		T.Check("straightened dot by dot", wrong == 0, $"{wrong} wrong, {leant.PixelWidth} x {leant.PixelHeight}, 24 MP in {Ms(() => PhotosKeep.Leaned(Scene(6000, 4000), 3.0, null, CancellationToken.None)):0} ms with making it");
	}

	// ----- pictures to look at: all of them in one file, with "all" each in its own

	private static readonly List<(string Name, BitmapSource What)> Shots_ = new List<(string, BitmapSource)>();

	internal static void Shot(AppsDiagnostics.Test t, BitmapSource b, string name)
	{
		if (t.More.Contains("all"))
		{
			t.Save(b, name);
		}
		else
		{
			Shots_.Add((name, b));
		}
	}

	// "pictures.png"; where each one is in it is told in the notes.
	internal static void Sheet(AppsDiagnostics.Test t)
	{
		const int Wide = 5300, Gap = 20;
		if (Shots_.Count == 0)
		{
			return;
		}
		List<(int X, int Y)> where = new List<(int, int)>();
		int x = 0, y = 0, high = 0;
		foreach ((_, BitmapSource b) in Shots_)
		{
			if (x > 0 && x + b.PixelWidth > Wide)
			{
				(x, y, high) = (0, y + high + Gap, 0);
			}
			where.Add((x, y));
			(x, high) = (x + b.PixelWidth + Gap, Math.Max(high, b.PixelHeight));
		}
		WriteableBitmap all = new WriteableBitmap(Wide, y + high, 96.0, 96.0, PixelFormats.Bgr32, null);
		for (int i = 0; i < Shots_.Count; i++)
		{
			BitmapSource b = Shots_[i].What;
			uint[] p = new uint[b.PixelWidth * b.PixelHeight];
			new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0.0).CopyPixels(p, b.PixelWidth * 4, 0);
			all.WritePixels(new Int32Rect(where[i].X, where[i].Y, b.PixelWidth, b.PixelHeight), p, b.PixelWidth * 4, 0);
			t.Note($"     picture {Shots_[i].Name}: {where[i].X},{where[i].Y} {b.PixelWidth}x{b.PixelHeight}");
		}
		Shots_.Clear();
		t.Save(all, "pictures");
	}

	// The program in each of the four styles in the dark, on a Mac in the light too (PICTURES_ALL=1: all in both).
	internal static void Pictures(AppsDiagnostics.Test t, Func<StyleKind, bool, Window> make, Action<Window>? then, double width, double height, string tag = "")
	{
		Stopwatch sw = Stopwatch.StartNew();
		MotionMode moved = Motion.UserMode;
		Motion.Mode = MotionMode.Off;   // (everything is at its end at once: nothing to wait for)
		foreach (bool dark in new[] { true, false })
		{
			ShellTheme.ForceForTest(dark);
			foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 })
			{
				if (!dark && kind != StyleKind.Mac && Environment.GetEnvironmentVariable("PICTURES_ALL") != "1")
				{
					continue;
				}
				(WindowGlass.Qa, ShellStyle.ForTest, FilesLook.ForTest) = (kind == StyleKind.Mac, kind, kind);
				try
				{
					Window w = t.Show(make(kind, kind != StyleKind.Windows81), width, height);
					then?.Invoke(w);
					t.Rest(40);
					Shot(t, t.Shot(w), kind.ToString().ToLowerInvariant() + (dark ? "-dark" : "-light") + (tag.Length > 0 ? "-" + tag : ""));
					w.Close();
				}
				finally
				{
					(WindowGlass.Qa, ShellStyle.ForTest, FilesLook.ForTest) = (false, null, null);
				}
			}
		}
		ShellTheme.ForceForTest(true);
		Motion.Mode = moved;
		t.Note($"     ({tag}: {sw.Elapsed.TotalSeconds:0.0} s)");
	}

	private static void Shots()
	{
		string dir = Path.Combine(Here, "Summer 2026");
		BitmapSource[] scenes = Enumerable.Range(1, 5).Select(i => Scene(i == 5 ? 800 : 1200, i == 5 ? 1100 : 800, i)).ToArray();
		byte[][] some = scenes.Select(static s => Jpeg(s, 90)).ToArray();
		for (int i = 1; i <= 24; i++)
		{
			BitmapSource seen = i == 7 ? Scene(1200, 800, 7) : scenes[(i - 1) % 5];
			string at = Put($"Summer 2026\\Evening {i}.jpg", i == 7 ? Jpeg(seen, 90, Notes()) : some[(i - 1) % 5]);
			if (!Disk)
			{
				double k = 96.0 / Math.Min(seen.PixelWidth, seen.PixelHeight);
				BitmapSource small = new FormatConvertedBitmap(new TransformedBitmap(seen, new ScaleTransform(k, k)), PixelFormats.Bgr32, null, 0.0);
				small.Freeze();
				Small[at] = small;
			}
		}
		string one = Path.Combine(dir, "Evening 7.jpg");
		AppsKept.Set("photos.strip", null);   // (an earlier part may have left it on)
		void Ready(Window w)
		{
			PhotosWindow p = (PhotosWindow)w;
			T.Until(() => p.Stage.Sheet?.Path == one && p.Count == 24 && !p.QaBusy, 6000);
		}
		Pictures(T, (kind, glass) => new PhotosWindow(one, kind, glass), w =>
		{
			Ready(w);
			((PhotosWindow)w).QaFlips();
		}, 1040.0, 740.0);
		AppsKept.Set("photos.strip", "1");
		AppsKept.Set("photos.details", "1");
		Pictures(T, (kind, glass) => new PhotosWindow(one, kind, glass), w =>
		{
			PhotosWindow p = (PhotosWindow)w;
			Ready(w);
			T.Until(() => p.QaFacts > 5 && p.QaStrip is { QaWaiting: 0 });
			p.QaPress(Key.R);
			if (!T.Until(() => !p.Stage.Moving && !p.QaBusy, 3000))
			{
				T.Check("it comes to rest", false, $"moving {p.Stage.Moving} ({p.Stage.QaRest}), reading {p.QaBusy} {p.QaState}");
			}
			p.QaNote("Deleted Evening 6.jpg");
			T.Rest(40);
		}, 1040.0, 740.0, "details");
		AppsKept.Set("photos.strip", null);
		AppsKept.Set("photos.details", null);
		Pictures(T, (kind, glass) => new PhotosWindow(one, kind, glass), w =>
		{
			Ready(w);
			PhotosWindow p = (PhotosWindow)w;
			p.Crop();
			w.UpdateLayout();
			p.QaShape(3);
			p.QaLean(2.5);
			T.Until(() => !p.Stage.Moving && !Frames.Moves, 1500);
			p.QaCrop!.Set(new Rect(0.2, 0.1, 0.6222, 0.7));
			p.QaCrop.Lines(true);
			T.Until(() => !Frames.Moves, 1500);
		}, 1040.0, 740.0, "crop");
		Pictures(T, (kind, glass) => new PhotosWindow(one, kind, glass), w =>
		{
			Ready(w);
			PhotosWindow p = (PhotosWindow)w;
			p.Strips();
			p.Crop();
			p.Crop();
			T.Until(() => !p.Stage.Moving && !Frames.Moves, 1500);
			p.QaFlips();
			p.QaPress(Key.T);
			p.QaPress(Key.T);
			p.Stage.Near(0.9, new Point(p.Stage.ActualWidth * 0.5, p.Stage.ActualHeight * 0.4), atOnce: true);
			T.Until(() => !p.Stage.Moving && !Frames.Moves, 1500);
			AppsKept.Set("photos.strip", null);
		}, 520.0, 360.0, "small");
		PhotosFull.QaScreen = new System.Drawing.Rectangle(-9000, -7000, 1280, 720);
		Pictures(T, (kind, glass) => new PhotosWindow(one, kind, glass), w =>
		{
			Ready(w);
			PhotosWindow p = (PhotosWindow)w;
			p.Full();
			p.QaPoint(new Point(40.0, 300.0));
			p.QaFlips();
			T.Until(() => !p.Stage.Moving && !Frames.Moves && !p.QaBusy, 1500);
		}, 1040.0, 740.0, "full");
		PhotosFull.QaScreen = null;
		string broken = Put("broken\\Holiday.jpg", "no picture at all"u8.ToArray());
		Pictures(T, (kind, glass) => new PhotosWindow(broken, kind, glass), w => T.Until(() => ((PhotosWindow)w).QaTrouble.Length > 0), 820.0, 560.0, "trouble");
	}
}
