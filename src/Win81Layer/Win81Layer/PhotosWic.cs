#nullable enable

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// A picture that cannot be shown, and why, in words for the window.
internal sealed class PhotosTrouble : Exception
{
	internal PhotosTrouble(string why) : base(why) { }
}

// What came out of a file: the picture, or a part of it, in some size.
internal sealed class PhotosSheet
{
	internal string Path = "";
	internal BitmapSource Picture = null!;
	internal int W, H;              // the whole picture as one sees it, in its own pixels
	internal Rect Part;             // what Picture shows of it, in those pixels
	internal int Way = 1;           // as the camera was held (1 to 8)
	internal int Pages = 1, Page;
	internal bool Jpeg, Film, Alpha, Cut;   // Cut: the file ends too soon
	internal double Light = -1.0;   // how light what is not see-through is, 0 to 1
	internal uint[]? Tones;         // its colours, for the ground behind it
	internal long Size;
	internal DateTime Changed;

	// What is in the file and would not be in one that is made anew from this picture.
	internal bool Noted, Print, Toned;   // notes; colours for print (CMYK); a profile for grey
	internal int Bits = 8;               // for each colour

	internal long Bytes => (long)Picture.PixelWidth * Picture.PixelHeight * 4L;

	// Picture elements per pixel of the file.
	internal double Scale => Picture.PixelWidth / Math.Max(1.0, Part.Width);
}

// One file opened with Windows' own readers (WIC), called directly: WPF's way to them cannot be stopped half way, keeps buffers
// until the next collection and asks for the file a second time. Used by one thread at a time.
internal sealed unsafe class PhotosWic : IDisposable
{
	private const long MostInMemory = 768L << 20;

	private static readonly Guid FactoryId = new Guid("cacaf262-9370-4615-a13b-9f5539da4c0a"), IFactory = new Guid("ec5ec8a9-c395-4314-9c77-54d7a935ff70");

	internal static readonly Guid JpegKind = new Guid("19e4a5aa-5662-4fc5-a0c0-1758028e1057"), GifKind = new Guid("1f8a5601-7d4d-4cbd-9c82-1bc8d4eeb9a5"), TiffKind = new Guid("163bcc30-e2e9-4f0b-961d-a3e9fdb788a3"), IcoKind = new Guid("a3a860c4-338f-4c17-919a-fba4b5628f21"), HeifKind = new Guid("e1e62521-6787-405b-a339-500715b5763f"), PngKind = new Guid("1b7cfaf4-713f-473c-bbcd-6137425faeaf");

	private static Guid Px(byte last) => new Guid(0x6fddc324, 0x4e03, 0x4bfe, 0xb1, 0x85, 0x3d, 0x77, 0x76, 0x8d, 0xc9, last);

	private static readonly Guid Bgr24 = Px(0x0c), Bgr32 = Px(0x0e), Bgra32 = Px(0x0f), Pbgra32 = Px(0x10), Cmyk32 = Px(0x1c), Cmyk64 = Px(0x1f), Gray8 = Px(0x08), Gray16 = Px(0x0b);

	// Kinds without see-through places; everything else is asked.
	private static bool Solid(Guid p) => p == Bgr24 || p == Bgr32 || p == Px(0x0d) || p == Cmyk32 || p == Cmyk64 || p == Gray8 || p == Gray16 || p == Px(0x05) || p == Px(0x06) || p == Px(0x07) || p == Px(0x09) || p == Px(0x0a) || p == Px(0x14) || p == Px(0x15);

	private static bool Grey(Guid p) => p == Gray8 || p == Gray16 || p == Px(0x05) || p == Px(0x06) || p == Px(0x07);

	private nint _factory, _stream, _decoder, _frame;

	private byte* _bytes;

	internal readonly string Path;

	internal readonly long Size;

	internal readonly DateTime Changed;

	internal Guid Kind { get; private set; }

	internal int Pages { get; private set; } = 1;

	internal int Page { get; private set; }

	internal int Way { get; private set; } = 1;

	private int _w, _h;   // as they lie in the file

	private Guid _px;

	internal int W => Way >= 5 ? _h : _w;

	internal int H => Way >= 5 ? _w : _h;

	// How many dots make an inch, across and down as one sees it.
	internal (double X, double Y) Dpi
	{
		get
		{
			double x, y;
			if (((delegate* unmanaged[Stdcall]<nint, double*, double*, int>)Slot(_frame, 5))(_frame, &x, &y) < 0)
			{
				return (96.0, 96.0);
			}
			(x, y) = (PhotosRules.Dense(x), PhotosRules.Dense(y));
			return Way >= 5 ? (y, x) : (x, y);
		}
	}

	// When a file was written, asked by its name.
	internal static DateTime TimeOf(string path)
	{
		try
		{
			return QaFiles?.Invoke(path)?.Changed ?? File.GetLastWriteTimeUtc(path);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return PhotosRules.Nowhere;
		}
	}

	// For the tests: files that are only in memory. (Hundreds of pictures written and deleted within seconds are what ransomware does.)
	internal static Func<string, (byte[] Bytes, DateTime Changed)?>? QaFiles;

	internal PhotosWic(string path, CancellationToken stop, int page = -1)
	{
		Path = path;
		try
		{
			if (QaFiles?.Invoke(path) is { } made_)
			{
				(Size, Changed) = (made_.Bytes.Length, made_.Changed);
				if (Size == 0L)
				{
					throw new PhotosTrouble("The file is empty.");
				}
				_bytes = (byte*)NativeMemory.Alloc((nuint)Size);
				made_.Bytes.CopyTo(new Span<byte>(_bytes, (int)Size));
			}
			else
			{
				using Microsoft.Win32.SafeHandles.SafeFileHandle f = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan);
				Size = RandomAccess.GetLength(f);
				Changed = File.GetLastWriteTimeUtc(f);
				if (Size == 0L)
				{
					throw new PhotosTrouble("The file is empty.");
				}
				if (Size <= MostInMemory)
				{
					_bytes = (byte*)NativeMemory.Alloc((nuint)Size);
					long at = 0L;
					while (at < Size)
					{
						stop.ThrowIfCancellationRequested();
						int n = RandomAccess.Read(f, new Span<byte>(_bytes + at, (int)Math.Min(Size - at, 2L << 20)), at);
						if (n <= 0)
						{
							break;
						}
						at += n;
					}
					Size = at;
				}
			}
			Guid id = FactoryId, face = IFactory;
			nint made;
			Good(CoCreateInstance(&id, 0, 1u, &face, &made));
			_factory = made;
			if (_bytes != null)
			{
				Good(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(_factory, 14))(_factory, &made));
				_stream = made;
				Good(((delegate* unmanaged[Stdcall]<nint, byte*, uint, int>)Slot(_stream, 16))(_stream, _bytes, (uint)Size));
				int hr = ((delegate* unmanaged[Stdcall]<nint, nint, Guid*, int, nint*, int>)Slot(_factory, 4))(_factory, _stream, null, 0, &made);
				Opened(hr);
			}
			else
			{
				fixed (char* name = path)
				{
					Opened(((delegate* unmanaged[Stdcall]<nint, char*, Guid*, uint, int, nint*, int>)Slot(_factory, 3))(_factory, name, null, 0x80000000u, 0, &made));
				}
			}
			_decoder = made;
			Guid kind;
			Good(((delegate* unmanaged[Stdcall]<nint, Guid*, int>)Slot(_decoder, 5))(_decoder, &kind));
			Kind = kind;
			uint count;
			Pages = ((delegate* unmanaged[Stdcall]<nint, uint*, int>)Slot(_decoder, 12))(_decoder, &count) >= 0 ? Math.Max(1, (int)count) : 1;
			Turn(page >= 0 ? Math.Min(page, Pages - 1) : Kind == IcoKind ? Largest() : 0);
		}
		catch
		{
			Dispose();
			throw;
		}
	}

	private void Opened(int hr)
	{
		if (hr is unchecked((int)0x88982F50) or unchecked((int)0x88982F8B) or unchecked((int)0x88982F07))   // no component for it
		{
			string ext = System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant();
			throw new PhotosTrouble(ext is "JPG" or "JPEG" or "PNG" or "GIF" or "BMP" or "TIF" or "TIFF" or "ICO" ? "The file is damaged, or it is not a picture." : ext.Length > 0 ? "Windows has no reader for this " + ext + " file, or it is not a picture." : "This is not a picture Windows can read.");
		}
		Good(hr);
	}

	// Another page of a TIFF, another size of an icon.
	internal void Turn(int page)
	{
		Free(ref _frame);
		nint made;
		Good(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(_decoder, 13))(_decoder, (uint)page, &made));
		_frame = made;
		Page = page;
		(_w, _h) = SizeOf(_frame);
		if (_w <= 0 || _h <= 0)
		{
			throw new PhotosTrouble("The file is damaged: it does not say how large the picture is.");
		}
		Guid px;
		Good(((delegate* unmanaged[Stdcall]<nint, Guid*, int>)Slot(_frame, 4))(_frame, &px));
		_px = px;
		// (the reader for HEIF has turned the picture already)
		Way = Kind == HeifKind ? 1 : Math.Clamp(Number("System.Photo.Orientation", 1), 1, 8);
	}

	private int Largest()
	{
		(int best, long most) = (0, 0L);
		for (int i = 0; i < Pages; i++)
		{
			nint f;
			if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(_decoder, 13))(_decoder, (uint)i, &f) >= 0)
			{
				(int w, int h) = SizeOf(f);
				if ((long)w * h >= most)
				{
					(best, most) = (i, (long)w * h);
				}
				Free(ref f);
			}
		}
		return best;
	}

	private static (int, int) SizeOf(nint source)
	{
		uint w, h;
		Good(((delegate* unmanaged[Stdcall]<nint, uint*, uint*, int>)Slot(source, 3))(source, &w, &h));
		return ((int)w, (int)h);
	}

	// A number among the notes of this picture, or of the whole file.
	internal int Number(string what, int other, bool whole = false)
	{
		nint q, of = whole ? _decoder : _frame;
		if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(of, 8))(of, &q) < 0 || q == 0)
		{
			return other;
		}
		byte* v = stackalloc byte[24];
		new Span<byte>(v, 24).Clear();
		int n = other;
		fixed (char* name = what)
		{
			if (((delegate* unmanaged[Stdcall]<nint, char*, byte*, int>)Slot(q, 5))(q, name, v) >= 0)
			{
				n = *(ushort*)v switch { 18 => *(ushort*)(v + 8), 2 => *(short*)(v + 8), 17 => v[8], 3 or 19 or 22 or 23 => *(int*)(v + 8), _ => other };
				PropVariantClear(v);
			}
		}
		Free(ref q);
		return n;
	}

	// Notes of somebody that this program does not write along. (From one JPEG to the next they go along.)
	private bool Notes()
	{
		if (Kind == JpegKind && PhotosKeep.Jpeg(Path) || Kind == GifKind || Kind == IcoKind)
		{
			return false;
		}
		if (Kind == PngKind && _bytes != null)
		{
			return PhotosRules.Noted(new ReadOnlySpan<byte>(_bytes, (int)Size));
		}
		nint q;
		if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(_frame, 8))(_frame, &q) < 0 || q == 0)
		{
			return false;
		}
		bool any = false;
		byte* v = stackalloc byte[24];
		foreach (string what in new[] { "System.Photo.DateTaken", "System.Photo.CameraModel", "System.Photo.CameraManufacturer", "System.Title", "System.Subject", "System.Author", "System.Comment", "System.Copyright", "System.Keywords", "/ifd/{ushort=270}", "/ifd/{ushort=306}", "/ifd/exif", "/ifd/gps" })
		{
			new Span<byte>(v, 24).Clear();
			fixed (char* name = what)
			{
				if (((delegate* unmanaged[Stdcall]<nint, char*, byte*, int>)Slot(q, 5))(q, name, v) >= 0)
				{
					any = *(ushort*)v != 0;
					PropVariantClear(v);
				}
			}
			if (any)
			{
				break;
			}
		}
		Free(ref q);
		return any;
	}

	private static readonly Guid IPixels = new Guid("e8eda601-3d48-431a-ab44-69059be88bbe");

	// How many bits each colour has: 8 in nearly everything, more in a scan or in what comes from a raw converter.
	private int Bits()
	{
		if (_px == Bgr24 || _px == Bgr32 || _px == Bgra32 || _px == Pbgra32 || _px == Gray8 || _px == Cmyk32)
		{
			return 8;
		}
		Guid px = _px, face = IPixels;
		nint about = 0, pixels = 0;
		int bits = 8;
		try
		{
			byte* mask = stackalloc byte[64];
			new Span<byte>(mask, 64).Clear();
			uint n;
			if (((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(_factory, 6))(_factory, &px, &about) >= 0 && about != 0
				&& ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(about, 0))(about, &face, &pixels) >= 0 && pixels != 0
				&& ((delegate* unmanaged[Stdcall]<nint, uint, uint, byte*, uint*, int>)Slot(pixels, 15))(pixels, 0u, 64u, mask, &n) >= 0 && n is > 0u and <= 64u)
			{
				bits = 0;
				for (int i = 0; i < n; i++)
				{
					bits += System.Numerics.BitOperations.PopCount(mask[i]);
				}
			}
		}
		finally
		{
			Free(ref pixels);
			Free(ref about);
		}
		return bits;
	}

	// A grey picture with a profile of its own, which does not fit a file with three colours.
	private bool Toned()
	{
		uint count;
		if (!Grey(_px) || ((delegate* unmanaged[Stdcall]<nint, uint, nint*, uint*, int>)Slot(_frame, 9))(_frame, 0u, null, &count) < 0 || count is 0u or > 8u)
		{
			return false;
		}
		nint* all = stackalloc nint[(int)count];
		new Span<nint>(all, (int)count).Clear();
		bool its = false;
		try
		{
			for (int i = 0; i < count; i++)
			{
				nint made;
				Good(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(_factory, 15))(_factory, &made));
				all[i] = made;
			}
			uint had;
			if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, uint*, int>)Slot(_frame, 9))(_frame, count, all, &had) >= 0)
			{
				for (int i = 0; i < Math.Min(had, count); i++)
				{
					int type;
					its |= ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(all[i], 6))(all[i], &type) >= 0 && type == 1;
				}
			}
		}
		finally
		{
			for (int i = 0; i < count; i++)
			{
				Free(ref all[i]);
			}
		}
		return its;
	}

	// The size it is shown in inside a box, never more than it has.
	internal static (int W, int H) Fit(int w, int h, int boxW, int boxH)
	{
		double k = Math.Min(1.0, Math.Min((double)boxW / w, (double)boxH / h));
		return (Math.Clamp((int)Math.Round(w * k), 1, w), Math.Clamp((int)Math.Round(h * k), 1, h));
	}

	// The whole picture, or what part covers of it (in its own pixels, the way one sees it), made w by h for the whole.
	internal PhotosSheet Make(int w, int h, Int32Rect? part, CancellationToken stop, bool plain = false, (double X, double Y)? dpi = null)
	{
		stop.ThrowIfCancellationRequested();
		bool across = Way >= 5;
		(int sw, int sh) = across ? (h, w) : (w, h);
		Int32Rect all = new Int32Rect(0, 0, w, h), seen = part ?? all;
		Int32Rect lies = Lies(seen, w, h, Way);
		nint at = _frame, scaler = 0, transform = 0, from = 0, to = 0, converter = 0;
		byte* buffer = null, turned = null;
		try
		{
			nint made;
			if (sw != _w || sh != _h)
			{
				Good(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(_factory, 11))(_factory, &made));
				scaler = made;
				Good(((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, int, int>)Slot(scaler, 8))(scaler, at, (uint)sw, (uint)sh, 3));   // the mean of what falls together
				at = scaler;
			}
			bool solid = Solid(_px);
			if (!plain && Profile(ref from))
			{
				Guid target = solid ? Bgr24 : Bgra32;
				Good(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(_factory, 15))(_factory, &made));
				to = made;
				Good(((delegate* unmanaged[Stdcall]<nint, uint, int>)Slot(to, 5))(to, 1u));   // sRGB
				Good(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(_factory, 16))(_factory, &made));
				transform = made;
				if (((delegate* unmanaged[Stdcall]<nint, nint, nint, nint, Guid*, int>)Slot(transform, 8))(transform, at, from, to, &target) >= 0)
				{
					at = transform;
				}
			}
			Guid want = solid ? Bgr32 : Pbgra32;
			Good(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(_factory, 10))(_factory, &made));
			converter = made;
			int fits = ((delegate* unmanaged[Stdcall]<nint, nint, Guid*, int, nint, double, int, int>)Slot(converter, 8))(converter, at, &want, 0, 0, 0.0, 0);
			if (fits < 0)
			{
				throw new PhotosTrouble("The picture is stored in a way Windows cannot show.");
			}
			int stride = lies.Width * 4;
			long bytes = (long)stride * lies.Height;
			if (bytes > int.MaxValue)
			{
				throw new PhotosTrouble("The picture is too large to be shown in one piece.");
			}
			buffer = (byte*)NativeMemory.AllocZeroed((nuint)bytes);
			bool cut = false;
			// (in strips, so that it can be stopped; each one goes on where the last one ended)
			int strip = Math.Max(64, lies.Height / 24);
			for (int y = 0; y < lies.Height; y += strip)
			{
				stop.ThrowIfCancellationRequested();
				Int32Rect r = new Int32Rect(lies.X, lies.Y + y, lies.Width, Math.Min(strip, lies.Height - y));
				int hr = ((delegate* unmanaged[Stdcall]<nint, Int32Rect*, uint, uint, byte*, int>)Slot(converter, 7))(converter, &r, (uint)stride, (uint)(stride * r.Height), buffer + (long)y * stride);
				if (hr < 0)
				{
					if (y == 0)
					{
						throw new PhotosTrouble("The file is damaged or not complete.");
					}
					cut = true;
					break;
				}
			}
			byte* shown = buffer;
			(int ow, int oh) = (lies.Width, lies.Height);
			if (Way > 1)
			{
				turned = (byte*)NativeMemory.Alloc((nuint)bytes);
				Turned((uint*)buffer, (uint*)turned, lies.Width, lies.Height, Way);
				NativeMemory.Free(buffer);
				buffer = null;
				shown = turned;
				(ow, oh) = across ? (oh, ow) : (ow, oh);
			}
			stop.ThrowIfCancellationRequested();
			(bool alpha, double light) = solid ? (false, -1.0) : Through((uint*)shown, (long)ow * oh);
			BitmapSource b = BitmapSource.Create(ow, oh, dpi?.X ?? 96.0, dpi?.Y ?? 96.0, alpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, (nint)shown, (int)bytes, ow * 4);
			b.Freeze();
			uint[]? tones = part == null && !alpha ? PhotosGround.Of((uint*)shown, ow, oh) : null;
			double kx = (double)W / w, ky = (double)H / h;
			bool all_ = part == null && !plain;   // (a picture that is looked at, not a piece of one or one step of a film)
			return new PhotosSheet { Noted = all_ && Notes(), Bits = all_ ? Bits() : 8, Print = _px == Cmyk32 || _px == Cmyk64, Toned = all_ && Toned(), Path = Path, Picture = b, W = W, H = H, Part = new Rect(seen.X * kx, seen.Y * ky, seen.Width * kx, seen.Height * ky), Way = Way, Pages = Kind == IcoKind ? 1 : Pages, Page = Page, Jpeg = Kind == JpegKind, Film = Kind == GifKind && Pages > 1, Alpha = alpha, Light = light, Tones = tones, Cut = cut || Short(), Size = Size, Changed = Changed };
		}
		finally
		{
			NativeMemory.Free(buffer);
			NativeMemory.Free(turned);
			Free(ref converter);
			Free(ref transform);
			Free(ref to);
			Free(ref from);
			Free(ref scaler);
		}
	}

	// The readers fill what is missing with grey and say nothing: a JPEG and a PNG have an end that can be looked for.
	private bool Short()
	{
		if (_bytes == null || Kind != JpegKind && Kind != PngKind)
		{
			return false;
		}
		int n = (int)Math.Min(Size, 65536L);
		ReadOnlySpan<byte> last = new ReadOnlySpan<byte>(_bytes + Size - n, n);
		return Kind == JpegKind ? last.LastIndexOf(stackalloc byte[] { 0xFF, 0xD9 }) < 0 : last.LastIndexOf("IEND"u8) < 0;
	}

	// Where a part of what one sees lies in the file.
	internal static Int32Rect Lies(Int32Rect r, int w, int h, int way)
	{
		int right = w - r.X - r.Width, below = h - r.Y - r.Height;
		return way switch
		{
			2 => new Int32Rect(right, r.Y, r.Width, r.Height),
			3 => new Int32Rect(right, below, r.Width, r.Height),
			4 => new Int32Rect(r.X, below, r.Width, r.Height),
			5 => new Int32Rect(r.Y, r.X, r.Height, r.Width),
			6 => new Int32Rect(r.Y, right, r.Height, r.Width),
			7 => new Int32Rect(below, right, r.Height, r.Width),
			8 => new Int32Rect(below, r.X, r.Height, r.Width),
			_ => r
		};
	}

	// As it was held: small squares, so that going down the columns does not leave the processor's memory at every step.
	internal static void Turned(uint* from, uint* to, int w, int h, int way)
	{
		bool across = way >= 5;
		int ow = across ? h : w;
		const int Square = 32;
		void Band(int band)
		{
			int y0 = band * Square, y1 = Math.Min(h, y0 + Square);
			for (int x0 = 0; x0 < w; x0 += Square)
			{
				int x1 = Math.Min(w, x0 + Square);
				for (int y = y0; y < y1; y++)
				{
					uint* s = from + (long)y * w;
					for (int x = x0; x < x1; x++)
					{
						(int ox, int oy) = way switch
						{
							2 => (w - 1 - x, y),
							3 => (w - 1 - x, h - 1 - y),
							4 => (x, h - 1 - y),
							5 => (y, x),
							6 => (h - 1 - y, x),
							7 => (h - 1 - y, w - 1 - x),
							8 => (y, w - 1 - x),
							_ => (x, y)
						};
						to[(long)oy * ow + ox] = s[x];
					}
				}
			}
		}
		int bands = (h + Square - 1) / Square;
		if ((long)w * h > 2_000_000L)
		{
			Parallel.For(0, bands, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 6) }, Band);
		}
		else
		{
			for (int i = 0; i < bands; i++)
			{
				Band(i);
			}
		}
	}

	// Is there a place one can see through, and how light is the rest.
	private static (bool, double) Through(uint* p, long n)
	{
		bool alpha = false;
		for (long i = 0; i < n; i++)
		{
			if (p[i] < 0xFF000000u)
			{
				alpha = true;
				break;
			}
		}
		if (!alpha)
		{
			return (false, -1.0);
		}
		double sum = 0.0;
		long solid = 0L;
		for (long i = 0, step = Math.Max(1L, n / 40000L); i < n; i += step)
		{
			uint c = p[i];
			if (c >> 24 > 0x80)
			{
				sum += (((c >> 16) & 0xFF) * 0.3 + ((c >> 8) & 0xFF) * 0.59 + (c & 0xFF) * 0.11) / (c >> 24);
				solid++;
			}
		}
		return (true, solid == 0L ? 0.5 : sum / solid);
	}

	// The colours the file was made for, when they are not the usual ones.
	private bool Profile(ref nint use)
	{
		if (Grey(_px))
		{
			return false;
		}
		uint count;
		if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, uint*, int>)Slot(_frame, 9))(_frame, 0u, null, &count) < 0 || count is 0u or > 8u)
		{
			return false;
		}
		nint* all = stackalloc nint[(int)count];
		for (int i = 0; i < count; i++)
		{
			nint made;
			Good(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(_factory, 15))(_factory, &made));
			all[i] = made;
		}
		uint had;
		bool cmyk = _px == Cmyk32 || _px == Cmyk64;
		if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, uint*, int>)Slot(_frame, 9))(_frame, count, all, &had) >= 0)
		{
			for (int pass = 1; pass <= 2 && use == 0; pass++)
			{
				for (int i = 0; i < had; i++)
				{
					int type;
					if (((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(all[i], 6))(all[i], &type) < 0 || type != pass)
					{
						continue;
					}
					if (pass == 1)
					{
						uint n;
						if (((delegate* unmanaged[Stdcall]<nint, uint, byte*, uint*, int>)Slot(all[i], 7))(all[i], 0u, null, &n) < 0 || n is < 132u or > 16u << 20)
						{
							continue;
						}
						byte[] bytes = new byte[n];
						fixed (byte* b = bytes)
						{
							if (((delegate* unmanaged[Stdcall]<nint, uint, byte*, uint*, int>)Slot(all[i], 7))(all[i], n, b, &n) < 0)
							{
								continue;
							}
						}
						bool its = bytes[16] == (byte)'C' && bytes[17] == (byte)'M';
						if (its != cmyk || Usual(bytes))
						{
							pass = 3;   // (said, and nothing to do)
							break;
						}
						(use, all[i]) = (all[i], 0);
						break;
					}
					uint space;
					if (!cmyk && ((delegate* unmanaged[Stdcall]<nint, uint*, int>)Slot(all[i], 8))(all[i], &space) >= 0 && space == 2u)   // Adobe RGB
					{
						(use, all[i]) = (all[i], 0);
						break;
					}
				}
			}
		}
		for (int i = 0; i < count; i++)
		{
			Free(ref all[i]);
		}
		return use != 0;
	}

	// sRGB says so in its description, in one letter per byte or in two.
	internal static bool Usual(byte[] profile)
	{
		int tags = Math.Min(Big(profile, 128), 64);
		for (int i = 0; i < tags && 132 + i * 12 + 12 <= profile.Length; i++)
		{
			int at = 132 + i * 12;
			if (Big(profile, at) != 0x64657363)   // 'desc'
			{
				continue;
			}
			int from = Big(profile, at + 4), size = Big(profile, at + 8);
			if (from < 0 || size < 0 || (long)from + size > profile.Length)
			{
				return false;
			}
			ReadOnlySpan<byte> d = profile.AsSpan(from, size);
			return d.IndexOf("sRGB"u8) >= 0 || d.IndexOf("\0s\0R\0G\0B"u8) >= 0;
		}
		return false;
	}

	private static int Big(byte[] b, int at) => at + 4 <= b.Length ? System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(at)) : 0;

	// The small picture a camera puts at the start of the file, if it has the shape of the large one.
	internal PhotosSheet? Early()
	{
		if (Kind != JpegKind)
		{
			return null;
		}
		nint t;
		if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(_frame, 10))(_frame, &t) < 0 || t == 0)
		{
			return null;
		}
		nint converter = 0;
		try
		{
			(int w, int h) = SizeOf(t);
			if (w < 100 || Math.Abs((double)w / h - (double)_w / _h) > 0.02)
			{
				return null;
			}
			nint made;
			Good(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(_factory, 10))(_factory, &made));
			converter = made;
			Guid want = Bgr32;
			if (((delegate* unmanaged[Stdcall]<nint, nint, Guid*, int, nint, double, int, int>)Slot(converter, 8))(converter, t, &want, 0, 0, 0.0, 0) < 0)
			{
				return null;
			}
			uint[] a = new uint[w * h], b = new uint[w * h];
			fixed (uint* pa = a, pb = b)
			{
				if (((delegate* unmanaged[Stdcall]<nint, Int32Rect*, uint, uint, byte*, int>)Slot(converter, 7))(converter, null, (uint)(w * 4), (uint)(w * h * 4), (byte*)pa) < 0)
				{
					return null;
				}
				Turned(pa, pb, w, h, Way);
			}
			(w, h) = Way >= 5 ? (h, w) : (w, h);
			BitmapSource s = BitmapSource.Create(w, h, 96.0, 96.0, PixelFormats.Bgr32, null, b, w * 4);
			s.Freeze();
			return new PhotosSheet { Path = Path, Picture = s, W = W, H = H, Part = new Rect(0.0, 0.0, W, H), Way = Way, Jpeg = true, Tones = PhotosGround.Of(s), Size = Size, Changed = Changed };
		}
		catch (Exception ex) when (ex is COMException or ArgumentException)
		{
			return null;
		}
		finally
		{
			Free(ref converter);
			Free(ref t);
		}
	}

	private static void* Slot(nint o, int n) => (*(void***)o)[n];

	private static void Free(ref nint o)
	{
		if (o != 0)
		{
			((delegate* unmanaged[Stdcall]<nint, uint>)Slot(o, 2))(o);
			o = 0;
		}
	}

	private static void Good(int hr)
	{
		if (hr >= 0)
		{
			return;
		}
		throw hr switch
		{
			unchecked((int)0x8007000E) => new PhotosTrouble("There is not enough memory for this picture."),
			unchecked((int)0x88982F50) => new PhotosTrouble("Windows has no reader for this picture."),
			_ when (hr & 0x7FFF0000) == 0x08980000 => new PhotosTrouble("The file is damaged or not complete."),
			_ => new COMException("The picture cannot be read (0x" + hr.ToString("X8") + ").", hr)
		};
	}

	public void Dispose()
	{
		Free(ref _frame);
		Free(ref _decoder);
		Free(ref _stream);
		Free(ref _factory);
		NativeMemory.Free(_bytes);
		_bytes = null;
	}

	[DllImport("ole32.dll")]
	private static extern int CoCreateInstance(Guid* what, nint outer, uint how, Guid* face, nint* made);

	[DllImport("ole32.dll")]
	private static extern int PropVariantClear(byte* v);
}
