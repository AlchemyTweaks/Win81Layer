#nullable enable

using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// How our notifications look in one of the four styles: measures, colours, body, edge and shadow of a card. Made with the first card
// or with the list, and gone with it. Everything a card draws comes from here, so that banner and list cannot drift apart.
internal sealed class NoticesLook
{
	internal readonly StyleKind Kind;

	internal readonly bool Dark, Glass, High, List;

	// A banner of 8.1 is a tile in the colour of its program, with white words.
	internal bool Tiled => Metro && !List && !High;

	internal readonly FilesLook Base;

	// Width of a card, its corner, the free space between two, and the corner of what lies in it.
	internal readonly double Wide, Round, Gap, Inner;

	internal readonly double TitleSize, TitleLine, TextSize, TextLine, SmallSize = 11.0, SmallLine = 15.0;

	internal readonly Color BodyColor;

	internal readonly Brush Body, Ink, Ink2, TitleInk, Main, MainInk, Danger, DangerPlate, Plate, PlateOver, PlateDown, Line, Field, FieldEdge, Track, Fill, CountBack, CountInk;

	internal readonly Typeface Face, Strong, Light;

	internal static bool QaHigh;   // (pictures of high contrast without switching it on)

	internal bool Mac => Kind == StyleKind.Mac;

	internal bool Metro => Kind == StyleKind.Windows81;

	internal bool Aero => Kind == StyleKind.Windows7;

	internal bool Eleven => Kind == StyleKind.Windows11;

	// Only a Mac hides buttons until they are asked for: there the card grows away from the hand.
	internal bool Folds => Mac;

	// list: for the cards in the list, which lie on a panel (not on a Mac: there they lie free, as the banners do).
	internal NoticesLook(StyleKind kind, bool glass, bool list = false)
	{
		(Kind, List) = (kind, list);
		Base = new FilesLook(kind, glass);
		HubPalette pal = Base.Pal;
		(Dark, High) = (pal.Dark, pal.HighContrast || QaHigh);
		Glass = glass && !High && (kind is StyleKind.Mac or StyleKind.Windows11);
		(Face, Strong, Light) = (Base.Face, Base.Strong, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Light, FontStretches.Normal));
		(Wide, Round, Gap, Inner) = kind switch { StyleKind.Mac => (344.0, 20.0, 8.0, 12.0), StyleKind.Windows11 => (364.0, 8.0, 8.0, 4.0), StyleKind.Windows81 => (390.0, 0.0, 10.0, 0.0), _ => (320.0, 6.0, 6.0, 3.0) };
		(TitleSize, TitleLine, TextSize, TextLine) = kind switch { StyleKind.Windows11 => (14.0, 20.0, 14.0, 20.0), StyleKind.Windows81 => (15.0, 20.0, 13.0, 18.0), StyleKind.Windows7 => (13.0, 18.0, 12.0, 16.0), _ => (13.0, 18.0, 13.0, 18.0) };
		if (High)
		{
			BodyColor = SystemColors.WindowColor;
			Body = SystemColors.WindowBrush;
			Ink = Ink2 = TitleInk = Danger = Line = FieldEdge = Fill = SystemColors.WindowTextBrush;
			(Main, MainInk, Plate) = (SystemColors.HighlightBrush, SystemColors.HighlightTextBrush, SystemColors.ControlBrush);
			PlateOver = PlateDown = SystemColors.HighlightBrush;
			DangerPlate = Plate;
			(Field, Track, CountBack, CountInk) = (SystemColors.WindowBrush, SystemColors.ControlBrush, SystemColors.HighlightBrush, SystemColors.HighlightTextBrush);
			return;
		}
		Color ink = pal.Rest ? DarkRestPalette.InkColor : Hex(Dark ? 0xF0E9E0 : 0x1F1A16), ink2 = pal.Rest ? DarkRestPalette.Ink2Color : Hex(Dark ? 0xBCB2A7 : 0x5F5750);
		BodyColor = pal.Rest && !Glass && !Aero ? DarkRestPalette.PopupColor : Hex(kind switch { StyleKind.Mac => Dark ? 0x2D2B28 : 0xFFFFFF, StyleKind.Windows11 => Dark ? 0x2B2927 : 0xFBF9F7, StyleKind.Windows7 => Dark ? 0x1E1C1B : 0xEDE9E4, _ => list ? Dark ? 0x1E1C1B : 0xF7F4F1 : 0x86634B });
		if (Glass && Dark)
		{
			ink2 = Hex(0xC9C0B6);   // (small words on glass: what shines through takes some of their contrast)
		}
		if (Tiled)
		{
			(ink, ink2) = (Colors.White, Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF));
		}
		(Body, Ink, Ink2) = (Solid(BodyColor), Solid(ink), Solid(ink2));
		TitleInk = Aero ? Solid(Hex(Dark ? 0x9CC3F0 : 0x003399)) : Ink;
		Color main = HubPalette.UntilContrast(pal.ToggleOnColor, Colors.White, 4.6, darker: true);
		(Main, MainInk) = (Solid(main), pal.Rest ? DarkRestPalette.InkOnAccent : Brushes.White);
		Danger = Solid(Tiled ? Colors.White : Hex(!Dark ? 0xB3261E : Glass ? 0xFFBDB5 : 0xFF9C93));
		Brush Wash(byte a) => Solid(Color.FromArgb(a, ink.R, ink.G, ink.B));
		(Plate, PlateOver, PlateDown) = Tiled ? (Brushes.Transparent, Wash(0x1E), Wash(0x34)) : Dark ? (Wash(0x1E), Wash(Glass ? (byte)0x2C : (byte)0x30), Wash(0x18)) : (Wash(0x12), Wash(0x1E), Wash(0x0C));
		// (red words on a light plate on glass cannot be read, whatever the red: in the dark their plate is red too)
		DangerPlate = Dark && !Tiled ? Solid(Color.FromArgb(0x60, 0x7A, 0x1F, 0x18)) : Plate;
		Line = Tiled ? Wash(0x3C) : Wash(Dark ? (byte)0x1E : (byte)0x1A);
		Field = Tiled ? Brushes.White : Dark ? Solid(Color.FromArgb(0x38, 0, 0, 0)) : Solid(Color.FromArgb(Glass ? (byte)0x8C : (byte)0xFF, 0xFF, 0xFF, 0xFF));
		FieldEdge = Wash(Dark ? (byte)0x2C : (byte)0x30);
		Track = Tiled ? Wash(0x4C) : Wash(Dark ? (byte)0x24 : (byte)0x1C);
		Fill = Tiled ? Brushes.White : Aero ? Fall(Hex(0x8FE08A), Hex(0x2FA63A)) : Solid(HubPalette.UntilContrast(pal.Rest ? DarkRestPalette.AccentLineColor : pal.ToggleOnColor, BodyColor, 3.0, darker: !Dark));
		(CountBack, CountInk) = Tiled ? (Brushes.White, Solid(Hex(0x1F1A16))) : (Main, MainInk);
		_down = kind == StyleKind.Mac ? 2.0 : 3.0;
		_shade = Pens(kind switch { StyleKind.Mac => (6.0, Dark ? 0.38 : 0.23), StyleKind.Windows11 => (7.0, Dark ? 0.46 : 0.28), StyleKind.Windows7 => (6.0, 0.50), _ => (0.0, 0.0) }, _down);
	}

	// --- shadow --------------------------------------------------------------------------------------------------------------

	internal const double Far = 12.0;   // where the shadow ends, and with it what a click beside a card meets

	private readonly Pen[] _shade = Array.Empty<Pen>();

	private readonly double _down;

	// One ring for each step away from the card: no effect, no picture to keep, and exactly nothing from "Far" on. All of them lie lower by the
	// same, so that each one touches the next at every scale; the first ones lie under the card, or a bright line would be left along its foot.
	private static Pen[] Pens((double Sigma, double Strong) s, double down)
	{
		if (s.Sigma <= 0.0)
		{
			return Array.Empty<Pen>();
		}
		Pen[] p = new Pen[(int)Far];
		for (int i = 0; i < p.Length; i++)
		{
			double d = Math.Max(0.5, i + 0.5 - down), a = s.Strong * 0.5 * Math.Exp(-d * d / (2.0 * s.Sigma * s.Sigma)) * Math.Max(0.0, 1.0 - (d + down) / Far);
			p[i] = new Pen(Solid(Color.FromArgb((byte)Math.Round(255.0 * a), 0, 0, 0)), 1.0);
			p[i].Freeze();
		}
		return p;
	}

	private void Shade(DrawingContext dc, Rect at, double r)
	{
		for (int i = 0; i < _shade.Length; i++)
		{
			double d = i + 0.5 - _down, round = Math.Max(0.0, r + d);
			dc.DrawRoundedRectangle(null, _shade[i], new Rect(at.X - d, at.Y - d + _down, Math.Max(0.0, at.Width + 2.0 * d), Math.Max(0.0, at.Height + 2.0 * d)), round, round);
		}
	}

	// --- body ----------------------------------------------------------------------------------------------------------------

	// The body of one card. glass: the piece of the screen behind it, null: plain. tile: the colour of its program (8.1). under: how many
	// edges of older ones look out below it. fresh: a newer picture of the same, as far as it has come.
	internal void Back(DrawingContext dc, Rect at, Brush? glass, Brush? tile, int under, bool inPanel, double round = -1.0, Brush? fresh = null, double share = 1.0)
	{
		Brush body = High ? Body : Tiled ? tile ?? Body : glass ?? (inPanel && !Mac ? Lifted : Body);
		double r = High ? 0.0 : round >= 0.0 ? round : inPanel && Eleven ? 4.0 : Round;
		if (under > 0)
		{
			// only what looks out below: a body that lets light through would show the edges behind its words
			dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(at.X - 1.0, at.Y, at.Width + 2.0, at.Height + under * Edge + 1.0)), new RectangleGeometry(at, r, r)));
		}
		for (int i = under; i > 0; i--)
		{
			Rect edge = new Rect(at.X + i * 10.0, at.Y + Math.Min(at.Height * 0.5, 24.0), Math.Max(8.0, at.Width - i * 20.0), at.Height - Math.Min(at.Height * 0.5, 24.0) + i * Edge);
			dc.PushOpacity(High ? 1.0 : i == 1 ? 0.78 : 0.5);
			dc.DrawRoundedRectangle(body, High ? _high : null, edge, r, r);
			Rim(dc, edge, r, inPanel);
			dc.Pop();
			if (!High && !Metro)
			{
				dc.DrawRoundedRectangle(_dim, null, edge, r, r);   // (it lies in the shade of the one above it)
			}
		}
		if (under > 0)
		{
			dc.Pop();
		}
		if (!inPanel)
		{
			Shade(dc, at, r);
		}
		if (Aero && !High)
		{
			Frame(dc, at, r);
			return;
		}
		dc.DrawRoundedRectangle(body, null, at, r, r);
		if (fresh != null && glass != null && !High)
		{
			dc.PushOpacity(share);
			dc.DrawRoundedRectangle(fresh, null, at, r, r);
			dc.Pop();
		}
		if (glass != null)
		{
			dc.DrawRoundedRectangle(Dark ? _lightDark : _lightLight, null, new Rect(at.X, at.Y, at.Width, Math.Min(at.Height, 40.0)), r, r);
		}
		Rim(dc, at, r, inPanel);
	}

	internal const double Edge = 6.0;

	private void Rim(DrawingContext dc, Rect at, double r, bool inPanel)
	{
		if (High)
		{
			dc.DrawRectangle(null, _high, new Rect(at.X + 1.0, at.Y + 1.0, Math.Max(0.0, at.Width - 2.0), Math.Max(0.0, at.Height - 2.0)));
		}
		else if (Mac)
		{
			Look.GlassEdge(dc, at, r, Dark);
		}
		else if (!Metro)
		{
			dc.DrawRoundedRectangle(null, inPanel ? _hairSoft : _hair, new Rect(at.X + 0.5, at.Y + 0.5, Math.Max(0.0, at.Width - 1.0), Math.Max(0.0, at.Height - 1.0)), Math.Max(0.0, r - 0.5), Math.Max(0.0, r - 0.5));
			if (Eleven && Glass && !inPanel)
			{
				dc.DrawRoundedRectangle(null, _dark, new Rect(at.X - 0.5, at.Y - 0.5, at.Width + 1.0, at.Height + 1.0), r + 0.5, r + 0.5);
			}
		}
	}

	// A pane of Aero with a plate in it, painted: in this style there is no real glass for our own panels.
	internal void Frame(DrawingContext dc, Rect at, double r)
	{
		dc.DrawRoundedRectangle(Dark ? _aeroDark : _aeroLight, null, at, r, r);
		Rect top = new Rect(at.X + 1.0, at.Y + 1.0, at.Width - 2.0, Math.Min(13.0, at.Height * 0.4));
		dc.DrawRoundedRectangle(Dark ? _aeroTopDark : _aeroTopLight, null, top, r - 1.0, r - 1.0);
		dc.DrawRoundedRectangle(null, _aeroOut, new Rect(at.X + 0.5, at.Y + 0.5, at.Width - 1.0, at.Height - 1.0), r - 0.5, r - 0.5);
		dc.DrawRoundedRectangle(null, Dark ? _aeroInDark : _aeroIn, new Rect(at.X + 1.5, at.Y + 1.5, at.Width - 3.0, at.Height - 3.0), r - 1.5, r - 1.5);
		Rect plate = new Rect(at.X + 5.0, at.Y + 5.0, Math.Max(0.0, at.Width - 10.0), Math.Max(0.0, at.Height - 10.0));
		dc.DrawRoundedRectangle(Body, Dark ? _plateDark : _plateLight, new Rect(plate.X + 0.5, plate.Y + 0.5, Math.Max(0.0, plate.Width - 1.0), Math.Max(0.0, plate.Height - 1.0)), 2.5, 2.5);
	}

	// What lies on a panel: a little lighter than it.
	internal Brush Lifted => High ? Body : Dark ? Glass ? _liftGlass : _liftDark : _liftLight;

	private static readonly Brush _liftDark = Solid(Color.FromArgb(0x14, 0xFF, 0xF4, 0xE8)), _liftGlass = Solid(Color.FromArgb(0x0D, 0xFF, 0xF4, 0xE8)), _liftLight = Solid(Color.FromArgb(0xB4, 0xFF, 0xFF, 0xFF)), _dim = Solid(Color.FromArgb(0x24, 0, 0, 0));

	private static readonly Brush _lightDark = Fall(Color.FromArgb(0x0C, 0xFF, 0xFA, 0xF4), Color.FromArgb(0x00, 0xFF, 0xFA, 0xF4)), _lightLight = Fall(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF));

	private readonly Pen _high = new Pen(SystemColors.WindowTextBrush, 2.0);

	private Pen _hair => Dark ? _hairDark : _hairLight;

	private Pen _hairSoft => Dark ? _softDark : _softLight;

	private static readonly Pen _hairDark = Of(Color.FromArgb(0x26, 0xFF, 0xFA, 0xF4)), _hairLight = Of(Color.FromArgb(0x1E, 0, 0, 0)), _softDark = Of(Color.FromArgb(0x10, 0xFF, 0xFA, 0xF4)), _softLight = Of(Color.FromArgb(0x12, 0, 0, 0)), _dark = Of(Color.FromArgb(0x50, 0, 0, 0));

	private static readonly Brush _aeroDark = Fall(Hex(0x323B47), Hex(0x222932)), _aeroLight = Fall(Hex(0xCBDCEF), Hex(0xB4CBE6)), _aeroTopDark = Fall(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF)), _aeroTopLight = Fall(Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));

	private static readonly Pen _aeroOut = Of(Color.FromArgb(0x90, 0, 0, 0)), _aeroIn = Of(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)), _aeroInDark = Of(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF)), _plateDark = Of(Color.FromArgb(0x90, 0, 0, 0)), _plateLight = Of(Color.FromArgb(0x50, 0x1C, 0x3A, 0x5C));

	// --- the colour of a program, as its tile has it ---------------------------------------------------------------------------

	internal Brush Tile(ImageSource? icon)
	{
		if (High || icon == null)
		{
			return Body;
		}
		Color c;
		try
		{
			BitmapSource? flat = icon as BitmapSource;
			if (flat == null)
			{
				// (a drawn icon: a small picture of it is enough to find its colour)
				DrawingVisual v = new DrawingVisual();
				using (DrawingContext dc = v.RenderOpen())
				{
					dc.DrawImage(icon, new Rect(0.0, 0.0, 24.0, 24.0));
				}
				RenderTargetBitmap b = new RenderTargetBitmap(24, 24, 96.0, 96.0, PixelFormats.Pbgra32);
				b.Render(v);
				flat = b;
			}
			if (AppInventory.DominantColor(flat) is not Color found)
			{
				return Body;
			}
			c = found;
		}
		catch (Exception ex)
		{
			Logger.Log("Notices: tile: " + ex.GetType().Name);
			return Body;
		}
		if (Dark)
		{
			c = Color.FromRgb((byte)(c.R * 0.84), (byte)(c.G * 0.84), (byte)(c.B * 0.84));
		}
		return Solid(HubPalette.UntilContrast(c, Colors.White, 5.2, darker: true));   // (5.2: small words are white at 0.9)
	}

	// --- small parts -----------------------------------------------------------------------------------------------------------

	internal static SolidColorBrush Solid(Color c)
	{
		SolidColorBrush b = new SolidColorBrush(c);
		b.Freeze();
		return b;
	}

	internal static Color Hex(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

	internal static Brush Fall(Color a, Color b)
	{
		LinearGradientBrush g = new LinearGradientBrush(a, b, 90.0);
		g.Freeze();
		return g;
	}

	private static Pen Of(Color c, double w = 1.0)
	{
		Pen p = new Pen(Solid(c), w);
		p.Freeze();
		return p;
	}
}

// The signs on cards and list, drawn with one line width: a font's sit at other heights in every size.
internal enum NoticesSign { None, Close, More, Down, Up, Send, Moon, Bell, Gear, Copy }

internal static class NoticesSigns
{
	internal static void Draw(DrawingContext dc, NoticesSign sign, Point mid, Brush ink, double size = 1.0)
	{
		Pen p = new Pen(ink, 1.3 * size) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
		p.Freeze();
		double s = size;
		void Path(Brush? fill, Pen? pen, bool closed, params (double X, double Y)[] at)
		{
			StreamGeometry g = new StreamGeometry();
			using (StreamGeometryContext c = g.Open())
			{
				c.BeginFigure(new Point(mid.X + at[0].X * s, mid.Y + at[0].Y * s), fill != null, closed);
				for (int i = 1; i < at.Length; i++)
				{
					c.LineTo(new Point(mid.X + at[i].X * s, mid.Y + at[i].Y * s), pen != null, true);
				}
			}
			g.Freeze();
			dc.DrawGeometry(fill, pen, g);
		}
		switch (sign)
		{
		case NoticesSign.Close:
			Path(null, p, false, (-3.5, -3.5), (3.5, 3.5));
			Path(null, p, false, (3.5, -3.5), (-3.5, 3.5));
			break;
		case NoticesSign.More:
			for (int i = -1; i <= 1; i++)
			{
				dc.DrawEllipse(ink, null, new Point(mid.X + i * 4.5 * s, mid.Y), 1.25 * s, 1.25 * s);
			}
			break;
		case NoticesSign.Down:
			Path(null, p, false, (-3.5, -1.75), (0.0, 1.75), (3.5, -1.75));
			break;
		case NoticesSign.Up:
			Path(null, p, false, (-3.5, 1.75), (0.0, -1.75), (3.5, 1.75));
			break;
		case NoticesSign.Send:
			Path(null, p, false, (0.0, 4.5), (0.0, -4.5));
			Path(null, p, false, (-3.75, -0.75), (0.0, -4.5), (3.75, -0.75));
			break;
		case NoticesSign.Moon:
		{
			Geometry full = new EllipseGeometry(mid, 6.0 * s, 6.0 * s), bite = new EllipseGeometry(new Point(mid.X + 3.6 * s, mid.Y - 2.6 * s), 5.2 * s, 5.2 * s);
			CombinedGeometry g = new CombinedGeometry(GeometryCombineMode.Exclude, full, bite);
			g.Freeze();
			dc.DrawGeometry(ink, null, g);
			break;
		}
		case NoticesSign.Bell:
		{
			StreamGeometry g = new StreamGeometry();
			using (StreamGeometryContext c = g.Open())
			{
				Point At(double x, double y) => new Point(mid.X + x * s, mid.Y + y * s);
				c.BeginFigure(At(-5.75, 3.0), false, true);
				c.BezierTo(At(-4.25, 1.5), At(-4.25, 0.5), At(-4.25, -1.5), true, true);
				c.ArcTo(At(4.25, -1.5), new Size(4.25 * s, 4.5 * s), 0.0, false, SweepDirection.Clockwise, true, true);
				c.BezierTo(At(4.25, 0.5), At(4.25, 1.5), At(5.75, 3.0), true, true);
				c.BeginFigure(At(-1.75, 5.25), false, false);
				c.ArcTo(At(1.75, 5.25), new Size(1.9 * s, 1.6 * s), 0.0, false, SweepDirection.Counterclockwise, true, true);
			}
			g.Freeze();
			dc.DrawGeometry(null, p, g);
			break;
		}
		case NoticesSign.Copy:
			dc.DrawRoundedRectangle(null, p, new Rect(mid.X - 4.5 * s, mid.Y - 1.75 * s, 6.25 * s, 6.25 * s), 1.5 * s, 1.5 * s);
			Path(null, p, false, (-1.75, -4.5), (4.5, -4.5), (4.5, 1.75));
			break;
		}
	}
}
