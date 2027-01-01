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
	// the style itself. On a Mac it is as plain as the signs around it, Windows 8.1 has white ones, Windows 11 takes the colour of
	// the theme, and Windows 7 its round button.
	internal static ImageSource TraySign(int px, bool day)
	{
		StyleKind style = ShellStyle.Now;
		ImageSource? shape = Chosen != Own ? Shape() : null;
		(StyleKind, string, int, bool, Color, ImageSource?) key = (style, Chosen, px, day, style == StyleKind.Windows11 || shape != null ? ThemeInk(day) : default, shape);
		if (_sign is ImageSource last && key.Equals(_signOf))
		{
			return last;
		}
		ImageSource made = style switch
		{
			StyleKind.Mac => Tinted(shape ?? MacShape(), day ? Daylight.InkColor : Colors.White, px),
			StyleKind.Windows11 => Tinted(shape ?? Boxed(FourSquares(), 0.0), key.Item5, px),
			StyleKind.Windows7 when shape == null => Drawn(px, dc => RoundButton(dc, px)),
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

	// A ball of dark glass with a four-part window that waves a little.
	private static void RoundButton(DrawingContext dc, int px)
	{
		dc.PushTransform(new ScaleTransform(px / 32.0, px / 32.0));
		Point middle = new Point(16.0, 16.0);
		dc.DrawEllipse(new RadialGradientBrush(new GradientStopCollection { new GradientStop(Color.FromRgb(0x5A, 0x97, 0xC4), 0.0), new GradientStop(Color.FromRgb(0x27, 0x55, 0x82), 0.55), new GradientStop(Color.FromRgb(0x12, 0x2C, 0x4A), 1.0) })
		{
			Center = new Point(0.5, 0.82), GradientOrigin = new Point(0.5, 0.95), RadiusX = 0.72, RadiusY = 0.78
		}, new Pen(new SolidColorBrush(Color.FromArgb(0xC0, 0xB8, 0xD2, 0xE8)), 1.0), middle, 15.0, 15.0);
		static Point At(double u, double v) => new Point(6.9 + 17.4 * u + 1.5 * (1.0 - v), 7.6 + 16.6 * v - 1.9 * Math.Sin(Math.PI * (u * 1.15 - 0.05)) + 0.9 * u);
		(double U, double V, Color C)[] parts = { (0.0, 0.0, Color.FromRgb(0xF2, 0x6B, 0x3A)), (0.54, 0.0, Color.FromRgb(0x8F, 0xC6, 0x45)), (0.0, 0.54, Color.FromRgb(0x4F, 0xA3, 0xE3)), (0.54, 0.54, Color.FromRgb(0xFB, 0xC9, 0x3A)) };
		foreach ((double u, double v, Color c) in parts)
		{
			const double size = 0.46;
			StreamGeometry g = new StreamGeometry();
			using (StreamGeometryContext s = g.Open())
			{
				s.BeginFigure(At(u, v), isFilled: true, isClosed: true);
				for (int i = 1; i <= 8; i++)
				{
					s.LineTo(At(u + size * i / 8.0, v), isStroked: false, isSmoothJoin: true);
				}
				for (int i = 8; i >= 0; i--)
				{
					s.LineTo(At(u + size * i / 8.0, v + size), isStroked: false, isSmoothJoin: true);
				}
			}
			dc.DrawGeometry(new SolidColorBrush(c), null, g);
		}
		// the light from above
		dc.DrawEllipse(new LinearGradientBrush(Color.FromArgb(0x78, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF), 90.0), null, new Point(16.0, 9.6), 11.6, 7.6);
		dc.Pop();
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
		if (name != Path.GetFileName(name) || (SettingsStore.ReadOnlyDiagnostics && Mods.TestFolder == null))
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
