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
		int size = new[] { 16, 20, 24, 32, 40, 48, 64 }.FirstOrDefault(x => x >= px, 64);
		return FromPack(size);
	}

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
	internal static ImageSource Tinted(Color ink, int px)
	{
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			ImageBrush mask = new ImageBrush(Mask(px)) { Stretch = Stretch.Uniform };
			dc.PushOpacityMask(mask);
			dc.DrawRectangle(new SolidColorBrush(ink), null, new Rect(0.0, 0.0, px, px));
			dc.Pop();
		}
		RenderTargetBitmap b = new RenderTargetBitmap(px, px, 96.0, 96.0, PixelFormats.Pbgra32);
		b.Render(v);
		b.Freeze();
		return b;
	}

	// The launcher's own icon beside the clock: the sign of the Start button in the colour of the theme, as bright as it takes to be
	// seen on the bar.
	internal static System.Drawing.Color TrayInk()
	{
		if (!Look.Premium)
		{
			return TrayMetro.Accent();
		}
		Color c = HubPalette.Compute().ToggleOnColor;
		Color ground = ShellTheme.IsDark ? Color.FromRgb(0x24, 0x24, 0x27) : Color.FromRgb(0xF2, 0xF2, 0xF4), to = ShellTheme.IsDark ? Colors.White : Colors.Black;
		for (int i = 0; i < 12 && Win7Palette.Contrast(c, ground) < 4.0; i++)
		{
			c = Color.FromRgb((byte)(c.R + (to.R - c.R) * 0.12), (byte)(c.G + (to.G - c.G) * 0.12), (byte)(c.B + (to.B - c.B) * 0.12));
		}
		return System.Drawing.Color.FromArgb(c.R, c.G, c.B);
	}

	internal static System.Drawing.Icon TrayIcon(int px, System.Drawing.Color ink)
	{
		if (IsOwn)
		{
			return TrayIconFactory.Win81Flag(px, ink);
		}
		FormatConvertedBitmap from = new FormatConvertedBitmap((BitmapSource)Tinted(Color.FromRgb(ink.R, ink.G, ink.B), px), PixelFormats.Bgra32, null, 0.0);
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
