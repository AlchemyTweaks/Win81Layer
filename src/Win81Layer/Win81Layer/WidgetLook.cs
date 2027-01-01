#nullable enable

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace Win81Layer;

// THE LOOK OF THE CARDS, in one place. A card never draws for one style: it asks its tone.
//
//   WidgetTone   colours, letters and measures of one style, dark or light. Widgets.Tone is the one for all cards; tone.For(kind)
//                is the one a single card gets (in Windows 8.1 every kind has a tile of its own colour, in Windows 7 an object of
//                its own, on a Mac a colour of its own for its signs).
//   WidgetHue    the colour a kind has for its signs on a Mac. Its tile in 8.1 is given as a number (WidgetKind.Tile).
//   WidgetShape  what the body is: a pane, a flat tile, and the objects of Windows 7.
//
// To add a kind: one line in WidgetKind.All (group, hue, tile) and a WidgetView; see the head of WidgetParts.cs for the pieces.
internal enum WidgetHue { Accent, Red, Orange, Yellow, Green, Blue, Indigo, Purple, Pink, Brown, Grey }

// Pane: a card of glass or of the style's own surface. Tile: flat, 8.1. The rest are the objects of Windows 7: a round dial, a page
// of a calendar, two gauges on nothing, a picture in a frame, a yellow note.
internal enum WidgetShape { Pane, Tile, Dial, Page, Gauges, Frame, Note }

internal sealed class WidgetTone
{
	internal readonly StyleKind Style;

	internal readonly bool IsDark, Contrast;

	// What the text is read on. (The glass is made for it.)
	internal readonly Color Body;

	// Accent: what is chosen, what can be pressed. Sign: signs, titles and the filled part of rings and bars. OnAccent: text on a
	// patch of Sign. Lift, Lift2: a faint plate, and the same under the pointer. Track: the empty part of a ring. Line: hairlines.
	internal readonly Brush Fill, Ink, Ink2, Accent, Sign, OnSign, Lift, Lift2, Track, Line, Hot, Good;

	internal readonly WidgetShape Shape;

	// Sizes of text, and nothing between them: under a title, body, title of a card, a short line that stands alone.
	internal readonly double Small, Normal, Head, Large;

	// From the edge of the card to its content, and the corners of the card and of plates and pictures inside it.
	internal readonly double Edge, Corner, Inner;

	internal readonly FontFamily Words, Figures, Symbols;

	private readonly WidgetTone? _base;

	// The colours of this card that can go quiet, each once.
	private readonly Dictionary<Color, SolidColorBrush> _live = new Dictionary<Color, SolidColorBrush>();

	private double _quiet;

	private readonly string _key;

	internal static WidgetTone Dark => Of(ShellStyle.Now, true);

	internal static WidgetTone Light => Of(ShellStyle.Now, false);

	internal static WidgetTone Now() => Of(ShellStyle.Now, DarkRest.Visuals || ShellTheme.IsDark);

	internal static WidgetTone Of(StyleKind style, bool dark) => new WidgetTone(style, dark, SystemParameters.HighContrast || QaContrast, null, "S", null);

	internal static bool QaContrast;

	// Nothing that can be seen is different.
	internal bool Same(WidgetTone other) => _key == other._key;

	// The tone of one card. A card of one line is a field and not a tile.
	internal WidgetTone For(WidgetKind kind, string size) => new WidgetTone(Style, IsDark, Contrast, kind, size, _base ?? this);

	// The body is made from a picture of what is behind it.
	internal bool Glassy => (Mac || Eleven) && !Contrast;

	internal bool Mac => Style == StyleKind.Mac;

	internal bool Tiles => Style == StyleKind.Windows81;

	internal bool Seven => Style == StyleKind.Windows7;

	internal bool Eleven => Style == StyleKind.Windows11;

	private static readonly FontFamily Text = new FontFamily("Segoe UI"), Display = new FontFamily("Segoe UI Variable Display, Segoe UI"), Variable = new FontFamily("Segoe UI Variable Text, Segoe UI"), Thin = new FontFamily("Segoe UI Light"), Hand = new FontFamily("Segoe Print, Segoe UI"), Mdl2 = new FontFamily("Segoe MDL2 Assets"), Fluent = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

	private WidgetTone(StyleKind style, bool dark, bool contrast, WidgetKind? kind, string size, WidgetTone? from)
	{
		bool bar = kind is { Bar: true } && size == "S";
		(Style, IsDark, Contrast, _base) = (style, dark, contrast, from);
		bool rest = dark && DarkRest.Visuals;
		Color own = Own(dark, rest), body, ink, ink2, sign, accent;
		(Small, Normal, Head, Large) = style switch { StyleKind.Mac => (11.0, 13.0, 13.0, 17.0), StyleKind.Windows11 => (12.0, 13.0, 12.0, 16.0), StyleKind.Windows81 => (11.0, 13.0, 12.0, 20.0), _ => (11.0, 12.0, 12.0, 16.0) };
		(Edge, Corner, Inner) = style switch { StyleKind.Mac => (16.0, 22.0, 8.0), StyleKind.Windows11 => (14.0, 8.0, 4.0), StyleKind.Windows81 => (12.0, 0.0, 0.0), _ => (13.0, 7.0, 3.0) };
		Words = style is StyleKind.Mac or StyleKind.Windows11 ? Variable : Text;
		Figures = style switch { StyleKind.Windows81 => Thin, StyleKind.Windows7 => Text, _ => Display };
		Symbols = style is StyleKind.Mac or StyleKind.Windows11 ? Fluent : Mdl2;
		body = dark ? DarkRestPalette.PopupColor : Hex(0xFBF9F7);
		ink = dark ? DarkRestPalette.InkColor : Hex(0x1F1A16);
		ink2 = dark ? DarkRestPalette.Ink2Color : Hex(0x5F5750);
		if (style == StyleKind.Windows11 && dark && !rest)
		{
			body = Hex(0x2B2927);
		}
		sign = accent = own;
		Shape = WidgetShape.Pane;
		string face = "";
		if (contrast)
		{
			body = SystemColors.WindowColor;
			ink = ink2 = SystemColors.WindowTextColor;
			sign = accent = SystemColors.HighlightColor;
			Shape = style == StyleKind.Windows81 ? WidgetShape.Tile : WidgetShape.Pane;
		}
		else if (kind != null && style == StyleKind.Mac && kind.Hue != WidgetHue.Accent)
		{
			sign = HubPalette.UntilContrast(Hue(kind.Hue, dark), body, 4.5, darker: !dark);
		}
		else if (kind != null && style == StyleKind.Windows81)
		{
			Shape = WidgetShape.Tile;
			Color tile = Hex(kind.Tile);
			tile = rest ? DarkRestPalette.MuteTile(tile) : dark ? Mix(tile, Colors.Black, 0.16) : tile;
			tile = HubPalette.UntilContrast(tile, Colors.White, 4.5, darker: true);
			if (bar)
			{
				// a field as on the Start screen: its text on paper, its sign on a patch of the kind's colour
				(body, ink, ink2, sign) = dark ? (rest ? Hex(0x141312) : Hex(0x262524), ink, ink2, tile) : (Colors.White, Hex(0x1A1A1A), Hex(0x5E5E5E), tile);
				accent = own;
			}
			else
			{
				(body, ink, ink2, sign, accent) = (tile, Colors.White, Flat(Color.FromArgb(0xD8, 0xFF, 0xFF, 0xFF), tile), Colors.White, Colors.White);
			}
		}
		else if (kind != null && style == StyleKind.Windows7 && !bar)
		{
			Shape = kind.ObjectIn.Contains(size, StringComparison.Ordinal) ? kind.Object : WidgetShape.Pane;
			if (Shape == WidgetShape.Page)
			{
				(body, ink, ink2, sign) = dark ? (Hex(0xE8E1D5), Hex(0x2A241E), Hex(0x6A6056), Hex(0xA8341F)) : (Hex(0xFFFEFB), Hex(0x26211C), Hex(0x6B635B), Hex(0xB93A22));
				face = "paper";
			}
			else if (Shape == WidgetShape.Note)
			{
				(body, ink, ink2, sign) = dark ? (Hex(0xE6D58A), Hex(0x352C10), Hex(0x6B5C26), Hex(0x7A5A0C)) : (Hex(0xFFF3A6), Hex(0x3A3114), Hex(0x6F6230), Hex(0x8A6508));
				face = "paper";
				Words = Hand;
			}
			else if (Shape == WidgetShape.Dial && !dark)
			{
				(body, ink, ink2) = (Hex(0xFCFBF9), Hex(0x26211C), Hex(0x6B635B));
			}
			accent = face == "paper" ? sign : accent;
		}
		if (style == StyleKind.Windows7 && Shape is WidgetShape.Pane or WidgetShape.Frame or WidgetShape.Gauges && !contrast)
		{
			(body, ink, ink2) = dark ? (Hex(rest ? 0x12100F : 0x1E1C1B), Hex(0xF6F1EA), Hex(0xCBC3B9)) : (Hex(0xEDE9E4), Hex(0x1F1A16), Hex(0x554D46));
			sign = accent = HubPalette.UntilContrast(own, body, 4.5, darker: !dark);
		}
		Body = body;
		bool light = Brightness(ink) > 0.5;   // (light ink: what is lifted is made lighter, otherwise darker)
		Color lift = light ? Shape == WidgetShape.Tile ? Colors.White : Look.Wash(255) : Hex(0x2A1C10);
		bool tile2 = Shape == WidgetShape.Tile;
		Fill = B(Color.FromArgb((byte)(style == StyleKind.Mac ? 0xF6 : 0xFF), body.R, body.G, body.B));
		Ink = B(ink);
		Ink2 = B(ink2);
		Accent = Paint(accent);
		Sign = Paint(sign);
		OnSign = B(FlyoutPalette.Contrast(sign, Colors.White) >= 3.6 ? Colors.White : tile2 ? body : Hex(0x1C140E));
		Lift = B(A(lift, contrast ? 0x00 : tile2 ? 0x22 : light ? 0x14 : 0x0C));
		Lift2 = B(A(lift, contrast ? 0x40 : tile2 ? 0x3C : light ? 0x26 : 0x18));
		Track = B(A(lift, contrast ? 0x60 : tile2 ? 0x46 : light ? 0x26 : 0x1E));
		Line = B(A(lift, contrast ? 0xFF : tile2 ? 0x38 : light ? 0x1C : 0x16));
		Hot = Paint(tile2 || contrast ? sign : HubPalette.UntilContrast(Hue(WidgetHue.Red, light), body, 3.0, darker: !light));
		Good = Paint(tile2 || contrast ? sign : HubPalette.UntilContrast(Hue(WidgetHue.Green, light), body, 3.0, darker: !light));
		_key = string.Join("|", style, dark, rest, contrast, Look.Premium, body, ink, ink2, own, kind?.Id, bar, Shape);
	}

	// A colour of a card's own (a label, a sun): it goes quiet with the rest of the card. On a tile of 8.1 everything is white.
	internal Brush Paint(Color c)
	{
		if (!Mac || Contrast || _base == null)
		{
			return B(c);
		}
		if (!_live.TryGetValue(c, out SolidColorBrush? b))
		{
			_live[c] = b = new SolidColorBrush(Calmed(c));
		}
		return b;
	}

	// A Mac's cards lose most of their colour while the user works in a window. 0: as they are, 1: quiet. Only these few brushes
	// change, nothing is built again, and nothing is left to do afterwards.
	internal void Quiet(double share)
	{
		_quiet = share;
		foreach ((Color c, SolidColorBrush b) in _live)
		{
			b.Color = Calmed(c);
		}
	}

	private Color Calmed(Color c)
	{
		if (_quiet <= 0.0)
		{
			return c;
		}
		byte grey = (byte)Math.Round(0.299 * c.R + 0.587 * c.G + 0.114 * c.B);
		return Mix(c, Color.FromRgb(grey, grey, grey), 0.8 * _quiet);
	}

	// The colour the user has chosen, readable on a card; without a choice the launcher's own.
	private static Color Own(bool dark, bool rest)
	{
		if (!rest && !string.IsNullOrEmpty(SettingsStore.FastSnapshot.StartAccentColor))
		{
			return HubPalette.UntilContrast(StartAccent.Color(), dark ? DarkRestPalette.PopupColor : Hex(0xFBF9F7), 4.5, darker: !dark);
		}
		return dark ? DarkRestPalette.AccentInkColor : Hex(0xA85524);
	}

	// Our own colours, made to go together and with the warm glass. No cyan.
	internal static Color Hue(WidgetHue hue, bool dark) => Hex(hue switch
	{
		WidgetHue.Red => dark ? 0xFF6F61 : 0xC4372B,
		WidgetHue.Orange => dark ? 0xFF9F4A : 0xB2570C,
		WidgetHue.Yellow => dark ? 0xF6C850 : 0x8A6306,
		WidgetHue.Green => dark ? 0x6BCB77 : 0x24793B,
		WidgetHue.Blue => dark ? 0x7FB0FF : 0x2A5FC0,
		WidgetHue.Indigo => dark ? 0xA39BFF : 0x5048BC,
		WidgetHue.Purple => dark ? 0xC997FF : 0x8540BE,
		WidgetHue.Pink => dark ? 0xFF86AB : 0xB82A60,
		WidgetHue.Brown => dark ? 0xD9AE82 : 0x7F5B34,
		_ => dark ? 0xC2BAB1 : 0x5F5851
	});

	private static double Brightness(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;

	private static Color A(Color c, int alpha) => Color.FromArgb((byte)alpha, c.R, c.G, c.B);

	internal static Color Hex(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

	internal static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

	private static Color Flat(Color over, Color ground) => Mix(ground, Color.FromRgb(over.R, over.G, over.B), over.A / 255.0);

	internal static Brush B(Color c)
	{
		SolidColorBrush b = new SolidColorBrush(c);
		b.Freeze();
		return b;
	}

	// Light from above: a fall of colours from the top to the foot, for the objects of Windows 7.
	internal static Brush Fall(params (int Argb, double At)[] stops)
	{
		LinearGradientBrush b = new LinearGradientBrush { StartPoint = new Point(0.0, 0.0), EndPoint = new Point(0.0, 1.0) };
		foreach ((int argb, double at) in stops)
		{
			b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb), at));
		}
		b.Freeze();
		return b;
	}

	internal static Pen Stroke(Brush b, double wide, bool round = false)
	{
		Pen p = new Pen(b, wide);
		if (round)
		{
			p.StartLineCap = p.EndLineCap = PenLineCap.Round;
			p.LineJoin = PenLineJoin.Round;
		}
		if (b.IsFrozen)
		{
			p.Freeze();
		}
		return p;
	}
}
