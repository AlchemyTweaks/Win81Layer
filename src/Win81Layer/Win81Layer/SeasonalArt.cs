#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// Dark rest's artwork, drawn entirely in code: its Start pattern and its desktop picture. Nothing is shipped or
// downloaded. Unit geometries are built once and frozen, so they can be shared with worker threads.
internal static class SeasonalArt
{
	public const int WallpaperVersion = 1;

	// Dark rest's drawn scene has its own version (its file name changes when the scene is redrawn).
	public const int RestWallpaperVersion = 3;

	// Dark rest's fitted copy of the user's picture is decoded without the picture's colour profile (an embedded sRGB
	// profile run through the imaging codec turns the darkest levels to black). Its file name carries this version, so
	// a copy fitted the earlier way is fitted again.
	public const int RestPictureVersion = 3;

	public static readonly string SeasonalDir = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
		"Win81Layer",
		"seasonal");

	// Dark rest: its desktop scene and its Start pattern. Neither "nightgrid" nor the earlier "dusk" is one of the
	// Personalize designs; "dusk" is still recognised so the look of an earlier version is brought up to date.
	public const string RestArt = "rest";

	public const string RestPattern = "nightgrid";

	public const string LegacyRestPattern = "dusk";

	// The Dark rest pattern of this version or of the earlier one.
	public static bool IsRestPattern(string? pattern)
	{
		return pattern == RestPattern || pattern == LegacyRestPattern;
	}

	// The Start designs of the Halloween and Christmas looks of earlier versions: nothing draws them any more, a stored one is
	// only recognised as a look's own when that look is left.
	private static readonly string[] Retired = { "pumpkins", "bats", "webs", "ornaments", "snowflakes", "holly" };

	public static bool IsRetiredPattern(string? pattern)
	{
		return pattern != null && Array.IndexOf(Retired, pattern) >= 0;
	}

	// A pattern that a look has written, not the user.
	public static bool IsPresetPattern(string? pattern)
	{
		return IsRetiredPattern(pattern) || IsRestPattern(pattern);
	}

	// The side of the Dark rest tile, in DIU.
	public const double TileSize = 40.0;

	// ===================================================================== pattern tiles

	// Draws the Dark rest tile into g (the base rectangle is already there).
	public static void DrawPatternTile(DrawingGroup g, Color accent)
	{
		using DrawingContext dc = g.Append();
		DrawNightGridTile(dc, accent);
	}

	// 40 DIU Dark rest tile: a faint square grid with a line every 10 DIU (1 DIU wide, at 5, 15, 25 and 35), in the accent
	// at a low alpha, so on black it is barely lighter than the base. The lines sit 5 DIU in from each edge, so the repeat
	// is seamless. Start shows the picture or the drawn scene instead; this tile is used when they are not (High Contrast).
	private static readonly Geometry NightGridLines = BuildNightGridLines();

	private static void DrawNightGridTile(DrawingContext dc, Color accent)
	{
		dc.DrawGeometry(Solid(Color.FromArgb(0x30, accent.R, accent.G, accent.B)), null, NightGridLines);
	}

	// One filled shape (nonzero fill), so the crossings are not drawn twice.
	private static Geometry BuildNightGridLines()
	{
		GeometryGroup g = new GeometryGroup { FillRule = FillRule.Nonzero };
		foreach (double p in new double[4] { 5.0, 15.0, 25.0, 35.0 })
		{
			g.Children.Add(new RectangleGeometry(new Rect(p, 0.0, 1.0, 40.0)));
			g.Children.Add(new RectangleGeometry(new Rect(0.0, p, 40.0, 1.0)));
		}
		g.Freeze();
		return g;
	}

	// ===================================================================== wallpapers

	public static (int Width, int Height) TargetWallpaperSize()
	{
		int w = 0;
		int h = 0;
		try
		{
			foreach (System.Windows.Forms.Screen screen in System.Windows.Forms.Screen.AllScreens)
			{
				if ((long)screen.Bounds.Width * screen.Bounds.Height > (long)w * h)
				{
					w = screen.Bounds.Width;
					h = screen.Bounds.Height;
				}
			}
		}
		catch
		{
		}
		if (w <= 0 || h <= 0)
		{
			w = 1920;
			h = 1080;
		}
		return (Math.Clamp(w, 1280, 7680), Math.Clamp(h, 720, 4320));
	}

	// A season can show the user's own desktop picture instead of the drawn scene. First match wins:
	// <launcher data>\seasonal\custom\<art>.* (chosen in PC Settings) and <launcher folder>\seasonal\<art>.* (a
	// picture dropped in by hand). The picture itself is never set as the wallpaper: it is cropped to the screen into
	// SeasonalDir, so the restore logic handles it exactly like the drawn wallpaper.
	public static readonly string CustomDir = Path.Combine(SeasonalDir, "custom");

	private static readonly string[] PictureExtensions = new string[4] { ".jpg", ".jpeg", ".png", ".bmp" };

	// QA hook, honoured only in read-only diagnostics: the only folder pictures are looked up in.
	internal static string? DiagnosticsPictureDir { get; set; }

	private static IEnumerable<string> PictureDirs()
	{
		if (SettingsStore.ReadOnlyDiagnostics && DiagnosticsPictureDir != null)
		{
			yield return DiagnosticsPictureDir;
			yield break;
		}
		yield return CustomDir;
		yield return Path.Combine(AppContext.BaseDirectory, "seasonal");
	}

	public static string? CustomPictureFor(string art)
	{
		foreach (string dir in PictureDirs())
		{
			foreach (string ext in PictureExtensions)
			{
				string path = Path.Combine(dir, art + ext);
				try
				{
					if (File.Exists(path) && new FileInfo(path).Length > 1024)
					{
						return path;
					}
				}
				catch
				{
				}
			}
		}
		return null;
	}

	// Copies the chosen picture in as the season's picture (replacing an earlier one in any format).
	public static void SetCustomPicture(string art, string source)
	{
		string ext = Path.GetExtension(source).ToLowerInvariant();
		if (Array.IndexOf(PictureExtensions, ext) < 0)
		{
			throw new InvalidOperationException("Choose a JPG, PNG or BMP picture.");
		}
		Directory.CreateDirectory(CustomDir);
		string target = Path.Combine(CustomDir, art + ext);
		string tmp = target + ".tmp-" + Environment.ProcessId;
		File.Copy(source, tmp, overwrite: true);
		foreach (string other in PictureExtensions)
		{
			string old = Path.Combine(CustomDir, art + other);
			if (!string.Equals(old, target, StringComparison.OrdinalIgnoreCase) && File.Exists(old))
			{
				File.Delete(old);
			}
		}
		File.Move(tmp, target, overwrite: true);
	}

	// Back to the drawn scene: removes the season's picture from both places.
	public static void ClearCustomPicture(string art)
	{
		foreach (string dir in PictureDirs())
		{
			foreach (string ext in PictureExtensions)
			{
				string path = Path.Combine(dir, art + ext);
				if (File.Exists(path))
				{
					File.Delete(path);
				}
			}
		}
	}

	// File name of the screen-sized copy of a custom picture. The stamp changes when the picture changes, so a new picture
	// is never mistaken for the old copy.
	public static string CustomWallpaperFileName(string art, string source, int width, int height)
	{
		uint hash = 2166136261u;
		try
		{
			FileInfo fi = new FileInfo(source);
			string key = fi.FullName.ToLowerInvariant() + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
			foreach (char c in key)
			{
				hash = unchecked((hash ^ c) * 16777619u);
			}
		}
		catch
		{
		}
		return art == RestArt ? $"{art}-picture-v{RestPictureVersion}-{hash:x8}-{width}x{height}.png" : $"{art}-picture-{hash:x8}-{width}x{height}.png";
	}

	// The season's picture fitted to the screen and written as PNG. Dark rest's goes through LoadPictureFilled, the very
	// decode Start shows, so the desktop and Start carry the same pixels; the seasons keep RenderPicturePng below.
	public static void RenderPicturePng(string art, string source, int width, int height, string path)
	{
		if (art == RestArt)
		{
			WritePngAtomic(LoadPictureFilled(source, width, height), path);
			return;
		}
		RenderPicturePng(source, width, height, path);
	}

	// Crops the picture to fill width x height (centred) and writes it as PNG. Must run on an STA thread.
	public static void RenderPicturePng(string source, int width, int height, string path)
	{
		BitmapImage img = new BitmapImage();
		img.BeginInit();
		img.CacheOption = BitmapCacheOption.OnLoad;   // read fully now, so the source file is not kept open
		img.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
		img.UriSource = new Uri(source, UriKind.Absolute);
		img.EndInit();
		img.Freeze();
		DrawingVisual dv = new DrawingVisual();
		RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
		using (DrawingContext dc = dv.RenderOpen())
		{
			ImageBrush fill = new ImageBrush(img)
			{
				Stretch = Stretch.UniformToFill,
				AlignmentX = AlignmentX.Center,
				AlignmentY = AlignmentY.Center
			};
			dc.DrawRectangle(fill, null, new Rect(0.0, 0.0, width, height));
		}
		RenderTargetBitmap rtb = new RenderTargetBitmap(width, height, 96.0, 96.0, PixelFormats.Pbgra32);
		rtb.Render(dv);
		rtb.Freeze();
		WritePngAtomic(rtb, path);
	}

	// File name of the season's wallpaper as it would be prepared now: the user's picture when the season has one,
	// otherwise the drawn scene, both at the size of the largest screen.
	public static string ExpectedWallpaperName(string art)
	{
		(int w, int h) = TargetWallpaperSize();
		string? picture = CustomPictureFor(art);
		return picture != null ? CustomWallpaperFileName(art, picture, w, h) : WallpaperFileName(art, w, h);
	}

	public static string WallpaperFileName(string art, int width, int height)
	{
		return $"{art}-v{(art == RestArt ? RestWallpaperVersion : WallpaperVersion)}-{width}x{height}.png";
	}

	public static bool IsSeasonalFile(string? path)
	{
		if (string.IsNullOrWhiteSpace(path))
		{
			return false;
		}
		try
		{
			string full = Path.GetFullPath(path);
			string dir = Path.GetFullPath(SeasonalDir).TrimEnd('\\') + "\\";
			return full.StartsWith(dir, StringComparison.OrdinalIgnoreCase);
		}
		catch
		{
			return false;
		}
	}

	// Renders the drawn Dark rest scene to path. The file is written to a temporary name first and then moved into place, so a crash never leaves a half-written wallpaper.
	public static void RenderWallpaperPng(int width, int height, string path)
	{
		WritePngAtomic(RenderWallpaper(width, height), path);
	}

	private static void WritePngAtomic(BitmapSource bmp, string path)
	{
		string dir = Path.GetDirectoryName(path) ?? SeasonalDir;
		Directory.CreateDirectory(dir);
		string tmp = path + ".tmp-" + Environment.ProcessId;
		try
		{
			using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 65536, FileOptions.WriteThrough))
			{
				PngBitmapEncoder enc = new PngBitmapEncoder();
				enc.Frames.Add(BitmapFrame.Create(bmp));
				enc.Save(fs);
				fs.Flush(flushToDisk: true);
			}
			File.Move(tmp, path, overwrite: true);
		}
		finally
		{
			try
			{
				if (File.Exists(tmp))
				{
					File.Delete(tmp);
				}
			}
			catch
			{
			}
		}
	}

	// Renders the drawn Dark rest scene for a desktop of width x height.
	public static BitmapSource RenderWallpaper(int width, int height)
	{
		return RenderRestScene(width, height, width / 2.0);
	}

	// ----- Dark rest "Black grid"

	// True black with a very faint, warm square grid (a line every 10 px at 1080 lines) and a soft glow at the top
	// centre, after the Dark rest picture. Most of the screen is pure black; the brightest line pixel is about #1B1815 and
	// the corners fade to #030303. The glow spans only a few colour levels across the screen, which 8-bit drawing shows
	// as steps, so every pixel is computed in floating point and then ordered-dithered with a fixed 8 x 8 Bayer matrix:
	// smooth, and exactly the same every time (no randomness). Pure computation: safe on any thread.
	private static readonly byte[] Bayer8 = new byte[64]
	{
		0, 32, 8, 40, 2, 34, 10, 42, 48, 16, 56, 24, 50, 18, 58, 26, 12, 44, 4, 36, 14, 46, 6, 38, 60, 28, 52, 20, 62, 30, 54, 22,
		3, 35, 11, 43, 1, 33, 9, 41, 51, 19, 59, 27, 49, 17, 57, 25, 15, 47, 7, 39, 13, 45, 5, 37, 63, 31, 55, 23, 61, 29, 53, 21
	};

	// glowCentreX: the glow's horizontal centre in pixels (the middle of the screen for the desktop).
	public static BitmapSource RenderRestScene(int width, int height, double glowCentreX)
	{
		width = Math.Max(1, width);
		height = Math.Max(1, height);
		int unit = Math.Max(1, (int)Math.Round(height / 1080.0));
		int spacing = 10 * unit;
		int lineWidth = unit;
		// a vertical line through the horizontal centre
		int originX = (width / 2) % spacing;
		double sx = 0.35 * width;
		double sy = 0.55 * height;
		// the glow is separable: one factor per column and one per row
		double[] gx = new double[width];
		bool[] lineColumn = new bool[width];
		for (int x = 0; x < width; x++)
		{
			double dx = x + 0.5 - glowCentreX;
			gx[x] = Math.Exp(-(dx * dx) / (2.0 * sx * sx));
			lineColumn[x] = ((x - originX) % spacing + spacing) % spacing < lineWidth;
		}
		int stride = width * 4;
		byte[] px = new byte[stride * height];
		for (int y = 0; y < height; y++)
		{
			double dy = y + 0.5;
			double gy = Math.Exp(-(dy * dy) / (2.0 * sy * sy));
			bool lineRow = y % spacing < lineWidth;
			int row = y * stride;
			int by = (y & 7) * 8;
			for (int x = 0; x < width; x++)
			{
				double g = gx[x] * gy;
				double r;
				double gg;
				double b;
				if (lineRow || lineColumn[x])
				{
					double v = 3.0 + 23.0 * g;
					r = 1.02 * v;
					gg = 0.92 * v;
					b = 0.82 * v;
				}
				else
				{
					r = 2.4 * g;
					gg = 1.6 * g;
					b = 1.0 * g;
				}
				double dither = (Bayer8[by + (x & 7)] + 0.5) / 64.0;
				int i = row + x * 4;
				px[i] = Quantize(b, dither);
				px[i + 1] = Quantize(gg, dither);
				px[i + 2] = Quantize(r, dither);
				px[i + 3] = 255;
			}
		}
		BitmapSource bmp = BitmapSource.Create(width, height, 96.0, 96.0, PixelFormats.Bgr32, null, px, stride);
		bmp.Freeze();
		return bmp;
	}

	private static byte Quantize(double v, double dither)
	{
		return (byte)Math.Clamp((int)Math.Floor(v + dither), 0, 255);
	}

	// The picture decoded to exactly width x height pixels, scaled to fill and cropped in the middle (the same fit as
	// RenderPicturePng), as one frozen Bgr32 bitmap. Decoding and scaling happen in the imaging codec, so this is safe on
	// a worker thread. The picture's colour profile is ignored: the Dark rest pictures are near-black sRGB images, and the
	// codec's colour transform crushes their darkest levels (1 to 3 of 255) to black, which wipes out the faint grid.
	// Throws when the picture cannot be read.
	public static BitmapSource LoadPictureFilled(string path, int width, int height)
	{
		Uri uri = new Uri(path, UriKind.Absolute);
		int pw;
		int ph;
		using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
		{
			BitmapDecoder probe = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreImageCache | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
			pw = probe.Frames[0].PixelWidth;
			ph = probe.Frames[0].PixelHeight;
		}
		if (pw <= 0 || ph <= 0)
		{
			throw new InvalidOperationException("The picture has no pixels.");
		}
		double scale = Math.Max(width / (double)pw, height / (double)ph);
		int dw = Math.Max(width, (int)Math.Ceiling(pw * scale - 1e-6));
		int dh = Math.Max(height, (int)Math.Ceiling(ph * scale - 1e-6));
		BitmapImage img = new BitmapImage();
		img.BeginInit();
		img.UriSource = uri;
		img.DecodePixelWidth = dw;
		img.DecodePixelHeight = dh;
		img.CacheOption = BitmapCacheOption.OnLoad;
		img.CreateOptions = BitmapCreateOptions.IgnoreImageCache | BitmapCreateOptions.IgnoreColorProfile;
		img.EndInit();
		img.Freeze();
		int ox = Math.Max(0, (img.PixelWidth - width) / 2);
		int oy = Math.Max(0, (img.PixelHeight - height) / 2);
		int cw = Math.Min(width, img.PixelWidth - ox);
		int ch = Math.Min(height, img.PixelHeight - oy);
		FormatConvertedBitmap bgr = new FormatConvertedBitmap(new CroppedBitmap(img, new Int32Rect(ox, oy, cw, ch)), PixelFormats.Bgr32, null, 0.0);
		int stride = width * 4;
		byte[] px = new byte[stride * height];
		bgr.CopyPixels(new Int32Rect(0, 0, cw, ch), px, stride, 0);
		WarmNearBlack(px);
		BitmapSource result = BitmapSource.Create(width, height, 96.0, 96.0, PixelFormats.Bgr32, null, px, stride);
		result.Freeze();
		return result;
	}

	// A near-black picture with a cold cast (blue above red) is shown warm: blue and red change places. The file itself is
	// not touched, and a brighter picture, or one that is already warm, keeps its own colours.
	private static void WarmNearBlack(byte[] bgr32)
	{
		long blue = 0;
		long red = 0;
		long sum = 0;
		for (int i = 0; i + 3 < bgr32.Length; i += 4)
		{
			blue += bgr32[i];
			red += bgr32[i + 2];
			sum += bgr32[i] + bgr32[i + 1] + bgr32[i + 2];
		}
		if (blue <= red || sum > 12L * 3 * (bgr32.Length / 4))
		{
			return;
		}
		for (int i = 0; i + 3 < bgr32.Length; i += 4)
		{
			(bgr32[i], bgr32[i + 2]) = (bgr32[i + 2], bgr32[i]);
		}
	}

	// ===================================================================== small helpers

	internal static Color Hex(string hex)
	{
		return (Color)ColorConverter.ConvertFromString(hex);
	}

	private static SolidColorBrush Solid(Color c)
	{
		SolidColorBrush b = new SolidColorBrush(c);
		b.Freeze();
		return b;
	}
}
