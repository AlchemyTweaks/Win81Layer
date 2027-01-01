#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// The sign on the Start button, and everywhere else the launcher shows it. The user can choose another one: a few simple
// shapes are built in, and any one-colour picture (png, or an svg made of paths) put into the folder mods\logos is offered
// by its name. Only its shape is used; the colour is always the launcher's own for that place.
internal static class StartLogo
{
	internal const string Own = "", Squares = "squares", Dots = "dots";

	internal static string FolderPath => Path.Combine(Mods.TestFolder ?? Mods.Folder, "logos");

	internal static event Action? Changed;

	private static string? _shown;

	private static ImageSource? _shape;

	private static readonly List<WeakReference<ImageBrush>> Brushes = new List<WeakReference<ImageBrush>>();

	private static string Chosen => (SettingsStore.FastSnapshot.StartLogo ?? Own).Trim();

	// What there is to choose from: (what is saved, what is shown).
	internal static (string Id, string Label)[] Choices()
	{
		List<(string, string)> list = new List<(string, string)> { (Own, "Windows"), (Squares, "Four squares"), (Dots, "App grid") };
		try
		{
			if (Directory.Exists(FolderPath))
			{
				list.AddRange(Directory.EnumerateFiles(FolderPath).Where(f => f.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
					.Select(Path.GetFileName).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).Take(24).Select(f => (f!, Path.GetFileNameWithoutExtension(f!))));
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Start logo: " + ex.Message);
		}
		return list.ToArray();
	}

	// For the macOS style profile: the apple the user has put into the folder, otherwise the grid of apps.
	internal static string ForMac() => Choices().Where(c => c.Label.StartsWith("Apple", StringComparison.OrdinalIgnoreCase)).Select(c => c.Id).FirstOrDefault() ?? Dots;

	// The user chose another one, or a profile brought its own: everything that shows it follows at once.
	internal static void Apply()
	{
		string? had = _shown;
		ImageSource? shape = _shape;
		Shape();
		if (had == _shown && (shape == null) == (_shape == null))
		{
			return;
		}
		foreach (WeakReference<ImageBrush> w in Brushes.ToArray())
		{
			if (w.TryGetTarget(out ImageBrush? b))
			{
				b.ImageSource = Mask(32);
			}
			else
			{
				Brushes.Remove(w);
			}
		}
		try { Changed?.Invoke(); } catch (Exception ex) { Logger.Log("Start logo: " + ex.Message); }
	}

	internal static bool IsOwn => Shape() == null;

	// The round button of Windows 7 in place of a sign of one colour.
	internal static bool IsRound => ShellStyle.Now == StyleKind.Windows7 && Chosen == Own;

	internal static readonly ImageSource Whole = Boxed(new RectangleGeometry(new Rect(0.0, 0.0, 8.0, 8.0)), 0.0);

	// The shape for an opacity mask at a size in device pixels.
	internal static ImageSource Mask(int px)
	{
		if (Shape() is ImageSource s)
		{
			return s;
		}
		return FromPack(PackSize(px));
	}

	private static int PackSize(int px) => new[] { 16, 20, 24, 32, 40, 48, 64 }.FirstOrDefault(x => x >= px, 64);

	private static readonly Dictionary<int, ImageSource> Packed = new Dictionary<int, ImageSource>();

	private static ImageSource FromPack(int size)
	{
		if (!Packed.TryGetValue(size, out ImageSource? i))
		{
			BitmapImage bmp = new BitmapImage();
			bmp.BeginInit();
			bmp.UriSource = new Uri($"pack://application:,,,/Assets/start81_{size}.png", UriKind.Absolute);
			bmp.CacheOption = BitmapCacheOption.OnLoad;
			bmp.EndInit();
			bmp.Freeze();
			Packed[size] = i = bmp;
		}
		return i;
	}

	// A mask that follows the choice for as long as it is used.
	internal static ImageBrush Brush(int px)
	{
		ImageBrush b = new ImageBrush(Mask(px)) { Stretch = Stretch.Uniform };
		Brushes.Add(new WeakReference<ImageBrush>(b));
		return b;
	}

	// The shape in one colour, as a picture.
	internal static ImageSource Tinted(Color ink, int px) => Tinted(Mask(px), ink, px);

	private static ImageSource Tinted(ImageSource shape, Color ink, int px) => Drawn(px, delegate(DrawingContext dc)
	{
		dc.PushOpacityMask(new ImageBrush(shape) { Stretch = Stretch.Uniform });
		dc.DrawRectangle(new SolidColorBrush(ink), null, new Rect(0.0, 0.0, px, px));
		dc.Pop();
	});

	private static ImageSource Drawn(int px, Action<DrawingContext> what)
	{
		DrawingVisual v = new DrawingVisual();
		RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
		using (DrawingContext dc = v.RenderOpen())
		{
			what(dc);
		}
		RenderTargetBitmap b = new RenderTargetBitmap(px, px, 96.0, 96.0, PixelFormats.Pbgra32);
		b.Render(v);
		b.Freeze();
		return b;
	}

	// The launcher's own sign beside the clock goes with the style: what the user chose for the Start button, otherwise the sign of
	// the style itself, as its own system has it: plain as the signs around it on a Mac, white on Windows 8.1, blue squares on
	// Windows 11, the round button on Windows 7.
	internal static ImageSource TraySign(int px, bool day)
	{
		StyleKind style = ShellStyle.Now;
		ImageSource? shape = Chosen != Own ? Shape() : null;
		(StyleKind, string, int, bool, Color, ImageSource?) key = (style, Chosen, px, day, style == StyleKind.Windows11 && shape != null ? ThemeInk(day) : default, shape);
		if (_sign is ImageSource last && key.Equals(_signOf))
		{
			return last;
		}
		ImageSource made = style switch
		{
			StyleKind.Mac => Tinted(shape ?? MacShape(), day ? Daylight.InkColor : Colors.White, px),
			StyleKind.Windows11 when shape == null => Drawn(px, dc => BlueSquares(dc, px, day)),
			StyleKind.Windows11 => Tinted(shape, key.Item5, px),
			StyleKind.Windows7 when shape == null => RoundSign(px),
			_ => Tinted(shape ?? FromPack(PackSize(px)), day ? Daylight.InkColor : Colors.White, px)
		};
		(_sign, _signOf) = (made, key);
		return made;
	}

	private static ImageSource? _sign;

	private static object? _signOf;

	private static ImageSource MacShape()
	{
		try
		{
			string id = ForMac();
			if (id != Dots && FromFile(id) is ImageSource file)
			{
				return file;
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Sign beside the clock: " + ex.Message);
		}
		return Boxed(AppGrid(), 0.05);
	}

	// The round button of Windows 7. Where the user has put the original into the folder (mods\logos\original\windows7.png) it is that
	// one; it belongs to Microsoft and never comes with the program. Otherwise one drawn after it.
	internal static ImageSource RoundSign(int px)
	{
		ImageSource? original = null;
		try
		{
			original = FromFile(Path.Combine("original", "windows7.png"));
		}
		catch (Exception ex)
		{
			Logger.Log("Sign beside the clock: " + ex.Message);
		}
		return Drawn(px, dc =>
		{
			if (original != null)
			{
				dc.DrawImage(original, new Rect(0.0, 0.0, px, px));
				return;
			}
			RoundButton(dc, px);
		});
	}

	private static Color Rgb(int c, byte a = 255) => Color.FromArgb(a, (byte)(c >> 16), (byte)(c >> 8), (byte)c);

	private static GradientStopCollection Stops(params (double At, int C, byte A)[] all) => new GradientStopCollection(all.Select(s => new GradientStop(Rgb(s.C, s.A), s.At)));

	// A ball of blue glass, lit from below, with the light of the room on its upper half and the four coloured panes waving in it.
	// (drawn on a field of 792)
	private static void RoundButton(DrawingContext dc, int px)
	{
		dc.PushTransform(new ScaleTransform(px / 792.0, px / 792.0));
		Point middle = new Point(396.0, 396.0);
		dc.DrawEllipse(null, new Pen(new SolidColorBrush(Rgb(0xC9CDD2, 0x58)), 12.0), middle, 388.0, 388.0);
		dc.DrawEllipse(new RadialGradientBrush(Stops((0.0, 0x00EAFF, 255), (0.20, 0x0BBDEE, 255), (0.45, 0x0F7FC2, 255), (0.72, 0x06508A, 255), (1.0, 0x043961, 255)))
		{
			MappingMode = BrushMappingMode.Absolute, Center = new Point(396.0, 745.0), GradientOrigin = new Point(396.0, 760.0), RadiusX = 520.0, RadiusY = 470.0
		}, new Pen(new SolidColorBrush(Rgb(0x0A4A86)), 18.0), middle, 373.0, 373.0);
		dc.DrawEllipse(null, new Pen(new LinearGradientBrush(Stops((0.5, 0x1C86D6, 0), (0.8, 0x1F9BEA, 0xD0), (1.0, 0x35E6FF, 255)), 90.0), 9.0), middle, 357.0, 357.0);
		// the light of the room
		dc.DrawGeometry(new LinearGradientBrush(Stops((0.0, 0xF1F5F8, 0xF4), (0.22, 0xB4C4D2, 0xE6), (0.55, 0x7F9DB6, 0xC0), (1.0, 0x6E93B0, 0x8C)), 90.0), null, Geometry.Parse("M 44,372 A 352,352 0 0 1 748,372 C 660,352 530,346 396,346 C 262,346 132,352 44,372 Z"));
		dc.DrawEllipse(null, new Pen(new LinearGradientBrush(Stops((0.0, 0xFFFFFF, 0xF0), (0.38, 0xE8F0F6, 0xB0), (0.5, 0xDCE8F0, 0)), 90.0), 9.0), middle, 348.0, 348.0);
		(string Shape, Point From, int[] C)[] panes =
		{
			("M 243,158 C 300,125 370,125 436,165 L 388,342 C 330,305 260,308 190,335 Z", new Point(0.82, 1.0), new[] { 0xF8DC2E, 0xEA8A2C, 0xC42E1B }),
			("M 458,183 C 520,225 590,228 663,200 L 612,380 C 540,410 470,402 406,362 Z", new Point(0.05, 0.9), new[] { 0xDCE8AE, 0x93C243, 0x1F7F35 }),
			("M 182,362 C 250,325 320,330 380,375 L 335,548 C 270,505 200,508 135,542 Z", new Point(0.95, 0.1), new[] { 0xD2E8F8, 0x56A7E0, 0x0B62B4 }),
			("M 398,390 C 465,425 535,425 604,405 L 554,580 C 480,615 410,605 345,562 Z", new Point(0.1, 0.1), new[] { 0xF9EDC0, 0xFDCD31, 0xEF8D1D })
		};
		Geometry[] shapes = panes.Select(p => Geometry.Parse(p.Shape)).ToArray();
		Pen shade = new Pen(new SolidColorBrush(Rgb(0x06335C, 0x5C)), 26.0) { LineJoin = PenLineJoin.Round };
		foreach (Geometry g in shapes)
		{
			dc.DrawGeometry(null, shade, g);
		}
		for (int i = 0; i < panes.Length; i++)
		{
			(_, Point from, int[] c) = panes[i];
			dc.DrawGeometry(new RadialGradientBrush(Stops((0.0, c[0], 255), (0.5, c[1], 255), (1.0, c[2], 255))) { Center = from, GradientOrigin = from, RadiusX = 1.1, RadiusY = 1.1 }, null, shapes[i]);
		}
		dc.Pop();
	}

	// The four squares of Windows 11, with the light that Windows gives them on its own dark bar (measured there, 24 pixels); on a
	// light ground in the one blue of Windows' sign.
	private static void BlueSquares(DrawingContext dc, int px, bool day)
	{
		int gap = Math.Max(1, (int)Math.Round(px / 24.0));
		gap += (px - gap) % 2;   // (whole pixels on both sides of it)
		double side = (px - gap) / 2;
		(int From, int To)[] light = { (0x79F5FF, 0x50D3FF), (0x77F2FF, 0x4BCFFF), (0x75F1FF, 0x4BCFFF), (0x3BC4FF, 0x0A9BFF) };
		for (int i = 0; i < 4; i++)
		{
			Rect r = new Rect(i % 2 * (side + gap), i / 2 * (side + gap), side, side);
			Brush b = day ? new SolidColorBrush(Rgb(0x0078D4)) : new LinearGradientBrush(Rgb(light[i].From), Rgb(light[i].To), new Point(0.0, 0.0), new Point(1.0, 1.0));
			// (only the outer corner of each is round)
			double o = px / 24.0;
			bool right = i % 2 == 1, low = i / 2 == 1;
			StreamGeometry g = new StreamGeometry();
			using (StreamGeometryContext s = g.Open())
			{
				Size round = new Size(o, o);
				Point Corner(bool rightOne, bool lowOne) => new Point(rightOne ? r.Right : r.Left, lowOne ? r.Bottom : r.Top);
				Point c = Corner(right, low);
				double dx = right ? -o : o, dy = low ? -o : o;
				s.BeginFigure(new Point(c.X + dx, c.Y), isFilled: true, isClosed: true);
				s.ArcTo(new Point(c.X, c.Y + dy), round, 0.0, false, right == low ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, isStroked: false, isSmoothJoin: false);
				s.LineTo(Corner(right, !low), false, false);
				s.LineTo(Corner(!right, !low), false, false);
				s.LineTo(Corner(!right, low), false, false);
			}
			dc.DrawGeometry(b, null, g);
		}
	}

	// The colour of the theme, as bright or as dark as it takes to be seen on the bar.
	private static Color ThemeInk(bool day)
	{
		Color c = HubPalette.Compute().ToggleOnColor;
		Color ground = day ? Color.FromRgb(0xF2, 0xF2, 0xF4) : Color.FromRgb(0x24, 0x24, 0x27), to = day ? Colors.Black : Colors.White;
		for (int i = 0; i < 12 && Win7Palette.Contrast(c, ground) < 4.0; i++)
		{
			c = Color.FromRgb((byte)(c.R + (to.R - c.R) * 0.12), (byte)(c.G + (to.G - c.G) * 0.12), (byte)(c.B + (to.B - c.B) * 0.12));
		}
		return c;
	}

	// The same for a bar that is not ours.
	internal static System.Drawing.Icon TrayIcon(int px)
	{
		FormatConvertedBitmap from = new FormatConvertedBitmap((BitmapSource)TraySign(px, ShellTheme.IsLight), PixelFormats.Bgra32, null, 0.0);
		byte[] all = new byte[px * px * 4];
		from.CopyPixels(all, px * 4, 0);
		return TrayIconFactory.FromPixels(all, px);
	}

	// ----- shapes

	private static ImageSource? Shape()
	{
		string id = Chosen;
		bool flat = Look.Premium && ShellStyle.Now == StyleKind.Windows11, eleven = id == Own && flat;
		if (_shown == (eleven ? Squares : id))
		{
			return _shape;
		}
		_shape = null;
		_shown = eleven ? Squares : id;
		try
		{
			_shape = (eleven ? Squares : id) switch
			{
				Own => null,
				Squares => Boxed(FourSquares(), 0.0),
				Dots => Boxed(AppGrid(), 0.0),
				_ => FromFile(id)
			};
		}
		catch (Exception ex)
		{
			Logger.Log("Start logo '" + id + "': " + ex.Message);
		}
		if (_shape == null && flat)
		{
			_shape = Boxed(FourSquares(), 0.0);   // (a picture that cannot be read: the sign of this style)
		}
		return _shape;
	}

	private static Geometry FourSquares()
	{
		GeometryGroup g = new GeometryGroup();
		foreach ((double x, double y) in new[] { (1.0, 1.0), (12.75, 1.0), (1.0, 12.75), (12.75, 12.75) })
		{
			g.Children.Add(new RectangleGeometry(new Rect(x, y, 10.25, 10.25), 1.2, 1.2));
		}
		return g;
	}

	private static Geometry AppGrid()
	{
		GeometryGroup g = new GeometryGroup();
		for (int i = 0; i < 9; i++)
		{
			g.Children.Add(new RectangleGeometry(new Rect(1.5 + i % 3 * 7.75, 1.5 + i / 3 * 7.75, 5.5, 5.5), 1.7, 1.7));
		}
		return g;
	}

	// The name comes from the settings: only a file that lies in the folder itself is read.
	private static ImageSource? FromFile(string name)
	{
		if ((name != Path.GetFileName(name) && name != Path.Combine("original", "windows7.png")) || (SettingsStore.ReadOnlyDiagnostics && Mods.TestFolder == null))
		{
			return null;
		}
		string path = Path.Combine(FolderPath, name);
		FileInfo f = new FileInfo(path);
		if (!f.Exists || f.Length > 4 << 20)
		{
			return null;
		}
		if (name.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
		{
			return Boxed(ParseSvg(File.ReadAllText(path)), 0.02);
		}
		using FileStream s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
		BitmapImage b = new BitmapImage();
		b.BeginInit();
		b.CacheOption = BitmapCacheOption.OnLoad;
		b.DecodePixelWidth = 128;
		b.StreamSource = s;
		b.EndInit();
		b.Freeze();
		return b;
	}

	// The paths of an svg, all together. Styles, strokes and transforms are left out: a sign is one filled shape.
	internal static Geometry ParseSvg(string svg)
	{
		GeometryGroup g = new GeometryGroup { FillRule = FillRule.Nonzero };
		foreach (Match m in Regex.Matches(svg, "<path\\b[^>]*?\\sd\\s*=\\s*(\"(?<d>[^\"]+)\"|'(?<d>[^']+)')", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1.0)))
		{
			PathGeometry p = PathGeometry.CreateFromGeometry(Geometry.Parse(ArcFlags(m.Groups["d"].Value)));
			p.FillRule = FillRule.Nonzero;
			g.Children.Add(p);
		}
		if (g.Children.Count == 0 || g.Bounds.IsEmpty)
		{
			throw new FormatException("no path in it");
		}
		return g;
	}

	// Many files write the two flags of an arc without a space after them ("a2 2 0 012-2"), which WPF does not read.
	internal static string ArcFlags(string d)
	{
		return Regex.Replace(d, "([aA])([^a-zA-Z]*)", delegate(Match m)
		{
			List<string> n = new List<string>();
			string s = m.Groups[2].Value;
			int at = 0;
			while (at < s.Length)
			{
				if (s[at] == ',' || char.IsWhiteSpace(s[at]))
				{
					at++;
					continue;
				}
				if (n.Count % 7 is 3 or 4)
				{
					n.Add(s[at++].ToString());
					continue;
				}
				Match v = Regex.Match(s.Substring(at), "^[+-]?(\\d+\\.?\\d*|\\.\\d+)([eE][+-]?\\d+)?", RegexOptions.CultureInvariant);
				if (!v.Success)
				{
					throw new FormatException("arc '" + s + "'");
				}
				n.Add(v.Value);
				at += v.Length;
			}
			return m.Groups[1].Value + string.Join(" ", n) + " ";
		}, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1.0));
	}

	// In the middle of a square, with a little room around it.
	private static DrawingImage Boxed(Geometry g, double room)
	{
		Rect r = g.Bounds;
		double side = Math.Max(r.Width, r.Height) * (1.0 + 2.0 * room);
		DrawingGroup d = new DrawingGroup();
		d.Children.Add(new GeometryDrawing(System.Windows.Media.Brushes.Transparent, null, new RectangleGeometry(new Rect(r.X + r.Width / 2.0 - side / 2.0, r.Y + r.Height / 2.0 - side / 2.0, side, side))));
		d.Children.Add(new GeometryDrawing(System.Windows.Media.Brushes.White, null, g));
		DrawingImage i = new DrawingImage(d);
		i.Freeze();
		return i;
	}

	// Opens the folder where a sign of the user's own goes.
	internal static void OpenFolder()
	{
		string folder = FolderPath;
		ShellLaunch.Run(delegate
		{
			try
			{
				Directory.CreateDirectory(folder);
				System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
			}
			catch (Exception ex)
			{
				Logger.Log("Start logo: folder: " + ex.Message);
			}
		});
	}
}
