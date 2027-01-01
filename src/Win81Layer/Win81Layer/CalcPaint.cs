#nullable enable

using System;
using System.Windows;
using System.Windows.Media;

namespace Win81Layer;

internal enum CalcPart { Digit, Act, Sign, Equal, Science, Quiet }

// What the calculator is painted with in one look: made once and shared by all its keys, so that a key allocates nothing when it is
// drawn again. On a Mac a key is a piece of glass: a body that lets light through, light that lies inside its upper edge, and a rim
// that catches it at the top and gives a little back at the foot.
internal sealed class CalcPaint
{
	internal readonly FilesLook L;

	internal readonly Brush OnAccent, AccentInk, White = Brushes.White, Lit, LitStrong, Ground, Soft;

	internal readonly Typeface Number, Digit, Word, Code;

	internal readonly double NumberFoot;   // where the line of the large number stands, as a share of its size

	private readonly Brush _digit, _act, _science, _strong, _inner, _innerStrong;

	private readonly Pen? _ring, _ringSoft, _ringStrong, _edge, _edgeStrong, _shade;

	private readonly Brush? _gloss, _glossStrong;

	internal readonly Brush Track, Thumb, Panel, PanelOn, Plate;

	internal readonly Pen? TrackEdge, ThumbEdge, PanelEdge, PanelOnEdge, PlateEdge;

	internal bool Mac => L.Mac;

	internal bool Plain => L.Pal.HighContrast;

	internal StyleKind Kind => L.Kind;

	private static Color A(Color c, double a) => Color.FromArgb((byte)Math.Round(Math.Clamp(a, 0.0, 1.0) * 255.0), c.R, c.G, c.B);

	internal static Color Mix(Color a, Color b, double share) => Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * share), (byte)Math.Round(a.G + (b.G - a.G) * share), (byte)Math.Round(a.B + (b.B - a.B) * share));

	private static Brush Solid(Color c)
	{
		SolidColorBrush b = new SolidColorBrush(c);
		b.Freeze();
		return b;
	}

	private static Brush Down(params (double At, Color C)[] stops)
	{
		LinearGradientBrush g = new LinearGradientBrush { StartPoint = new Point(0.0, 0.0), EndPoint = new Point(0.0, 1.0) };
		foreach ((double at, Color c) in stops)
		{
			g.GradientStops.Add(new GradientStop(c, at));
		}
		g.Freeze();
		return g;
	}

	private static Pen Of(Brush b, double w = 1.0)
	{
		Pen p = new Pen(b, w);
		p.Freeze();
		return p;
	}

	private static Typeface Face(string families, FontWeight weight) => new Typeface(new FontFamily(families), FontStyles.Normal, weight, FontStretches.Normal);

	internal CalcPaint(FilesLook look)
	{
		L = look;
		Color ink = (look.Ink as SolidColorBrush)?.Color ?? Colors.White, accent = (look.Accent as SolidColorBrush)?.Color ?? Colors.SteelBlue, white = Colors.White, black = Colors.Black;
		bool dark = look.Dark, rest = look.Pal.Rest;
		// (white or black, whichever is read better on the accent)
		OnAccent = Plain ? SystemColors.HighlightTextBrush : FlyoutPalette.Contrast(Colors.White, accent) >= 3.0 || FlyoutPalette.Contrast(Colors.White, accent) > FlyoutPalette.Contrast(Colors.Black, accent) ? Brushes.White : Brushes.Black;
		// (the accent as a letter: as light or dark as it must be to be read)
		AccentInk = Plain ? look.Ink : Solid(HubPalette.UntilContrast(accent, dark ? Color.FromRgb(0x2E, 0x2E, 0x2E) : Color.FromRgb(0xF4, 0xF4, 0xF4), 4.6, darker: !dark));
		Lit = Solid(dark ? A(white, 0.30) : A(ink, 0.15));
		LitStrong = Solid(A(white, 0.34));
		Soft = Solid(A(ink, 0.08));
		Ground = Brushes.Transparent;
		_inner = _innerStrong = Brushes.Transparent;
		Word = look.Face;
		Code = Face("Cascadia Mono, Consolas", FontWeights.Normal);
		string large;
		FontWeight heavy;
		switch (look.Kind)
		{
		case StyleKind.Mac:
			(large, heavy) = ("Segoe UI Variable Display Light, Segoe UI Light, Segoe UI", FontWeights.Light);
			Digit = Face("Segoe UI Variable Display, Segoe UI", FontWeights.Normal);
			break;
		case StyleKind.Windows11:
			(large, heavy) = ("Segoe UI Variable Display Semibold, Segoe UI Semibold, Segoe UI", FontWeights.SemiBold);
			Digit = Face("Segoe UI Variable Text Semibold, Segoe UI Semibold, Segoe UI", FontWeights.SemiBold);
			break;
		case StyleKind.Windows81:
			(large, heavy) = ("Segoe UI Light, Segoe UI", FontWeights.Light);
			Digit = Face("Segoe UI Semilight, Segoe UI", FontWeights.Normal);
			break;
		default:
			(large, heavy) = ("Segoe UI", FontWeights.Normal);
			Digit = Face("Segoe UI", FontWeights.Normal);
			break;
		}
		Number = Face(large, heavy);
		NumberFoot = Number.FontFamily.Baseline is > 0.5 and < 1.6 and double foot ? foot : 1.08;

		if (Plain)
		{
			_digit = _act = _science = SystemColors.WindowBrush;
			_strong = SystemColors.HighlightBrush;
			_edge = _edgeStrong = Of(SystemColors.WindowTextBrush);
			(Track, Thumb, Panel, PanelOn, Plate) = (Brushes.Transparent, SystemColors.HighlightBrush, Brushes.Transparent, Brushes.Transparent, SystemColors.WindowBrush);
			(TrackEdge, PanelEdge, PlateEdge) = (_edge, _edge, _edge);
			PanelOnEdge = Of(SystemColors.HighlightBrush, 2.0);
			Lit = LitStrong = Solid(A(ink, 0.35));
			return;
		}
		switch (look.Kind)
		{
		case StyleKind.Mac:
			double k = rest ? 0.45 : 1.0;   // (the dark for the eyes has little light of its own)
			Color up = Mix(accent, white, dark ? 0.10 * k : 0.09), down = Mix(accent, black, 0.06);
			_strong = Down((0.0, up), (0.55, accent), (1.0, down));
			_innerStrong = Down((0.0, A(white, 0.17 * k)), (0.12, A(white, 0.095 * k)), (0.42, A(white, 0.0)));
			_ringStrong = Of(Down((0.0, A(white, 0.72 * k)), (0.16, A(white, 0.26 * k)), (0.55, A(white, 0.05)), (0.86, A(white, 0.10 * k)), (1.0, A(white, 0.28 * k))));
			if (dark)
			{
				_digit = Down((0.0, A(white, 0.185 * k)), (1.0, A(white, 0.135 * k)));
				_act = Down((0.0, A(white, 0.375 * k)), (1.0, A(white, 0.305 * k)));
				_science = Down((0.0, A(white, 0.105 * k)), (1.0, A(white, 0.055 * k)));
				_inner = Down((0.0, A(white, 0.115 * k)), (0.12, A(white, 0.060 * k)), (0.42, A(white, 0.0)));
				_ring = Of(Down((0.0, A(white, 0.55 * k)), (0.16, A(white, 0.19 * k)), (0.55, A(white, 0.05)), (0.86, A(white, 0.08 * k)), (1.0, A(white, 0.20 * k))));
				_ringSoft = Of(Down((0.0, A(white, 0.30 * k)), (0.20, A(white, 0.11 * k)), (0.55, A(white, 0.04)), (1.0, A(white, 0.10 * k))));
				_shade = Of(Solid(A(black, 0.20)));
				(Track, Panel, PanelOn) = (look.Glassy, Solid(A(white, 0.055 * k)), Solid(A(white, 0.11 * k)));
				Thumb = Down((0.0, A(white, 0.27 * k)), (1.0, A(white, 0.17 * k)));
				ThumbEdge = Of(Down((0.0, A(white, 0.50 * k)), (0.35, A(white, 0.14 * k)), (1.0, A(white, 0.16 * k))));
				Plate = Solid(rest ? Color.FromRgb(0x08, 0x08, 0x08) : Color.FromRgb(0x2B, 0x2A, 0x2B));
			}
			else
			{
				_digit = Down((0.0, A(white, 1.0)), (1.0, A(white, 0.80)));
				_act = Down((0.0, A(black, 0.095)), (1.0, A(black, 0.165)));
				_science = Down((0.0, A(white, 0.62)), (1.0, A(white, 0.36)));
				_inner = Down((0.0, A(white, 0.55)), (0.45, A(white, 0.0)));
				_ring = Of(Down((0.0, A(white, 0.95)), (0.22, A(white, 0.50)), (0.60, A(white, 0.06)), (1.0, A(white, 0.22))));
				_ringSoft = _ring;
				_shade = Of(Down((0.0, A(black, 0.07)), (0.6, A(black, 0.11)), (1.0, A(black, 0.21))));
				(Track, Panel, PanelOn) = (Solid(A(black, 0.055)), Solid(A(white, 0.50)), Solid(A(white, 0.90)));
				Thumb = Solid(A(white, 0.96));
				ThumbEdge = Of(Down((0.0, A(black, 0.05)), (1.0, A(black, 0.17))));
				Plate = Solid(Color.FromRgb(0xFB, 0xFA, 0xF9));
			}
			TrackEdge = Of(look.Rim);
			PanelEdge = Of(look.Rim);
			PanelOnEdge = Of(Solid(A(accent, 0.95)), 1.5);
			PlateEdge = Of(look.Rim);
			break;

		case StyleKind.Windows11:
			Ground = look.Bar;
			_digit = Solid(dark ? A(white, 0.075) : A(white, 0.95));
			_act = Solid(dark ? A(white, 0.040) : A(white, 0.48));
			_science = _act;
			_strong = look.Accent;
			_edge = Of(dark ? Down((0.0, A(white, 0.10)), (0.12, A(white, 0.055)), (1.0, A(white, 0.045))) : Down((0.0, A(black, 0.055)), (0.90, A(black, 0.06)), (1.0, A(black, 0.17))));
			_edgeStrong = Of(Down((0.0, A(white, 0.14)), (0.90, A(white, 0.05)), (1.0, A(black, 0.28))));
			(Track, Thumb, Panel, PanelOn) = (Solid(dark ? A(white, 0.045) : A(black, 0.035)), Solid(dark ? A(white, 0.095) : A(white, 1.0)), Solid(dark ? A(white, 0.050) : A(white, 0.72)), Solid(dark ? A(white, 0.085) : A(white, 1.0)));
			TrackEdge = Of(Solid(dark ? A(white, 0.05) : A(black, 0.045)));
			ThumbEdge = PanelEdge = _edge;
			PanelOnEdge = Of(look.Accent, 1.5);
			Plate = Solid(dark ? Color.FromRgb(0x2C, 0x2C, 0x2C) : Color.FromRgb(0xF9, 0xF9, 0xF9));
			PlateEdge = Of(Solid(dark ? A(black, 0.35) : A(black, 0.10)));
			Lit = Solid(dark ? A(white, 0.11) : A(black, 0.075));
			LitStrong = Solid(dark ? A(black, 0.20) : A(white, 0.24));
			break;

		case StyleKind.Windows81:
			_digit = Solid(A(ink, dark ? 0.155 : 0.105));
			_act = Solid(A(ink, dark ? 0.085 : 0.055));
			_science = _act;
			_strong = look.Accent;
			(Track, Thumb, Panel, PanelOn) = (Brushes.Transparent, look.Picked, Solid(A(ink, dark ? 0.07 : 0.05)), Solid(A(ink, dark ? 0.12 : 0.03)));
			ThumbEdge = look.PickedEdge;
			PanelOnEdge = Of(look.Accent, 2.0);
			Plate = Solid(dark ? Color.FromRgb(0x26, 0x26, 0x26) : Colors.White);
			PlateEdge = Of(Solid(A(ink, 0.30)));
			Lit = Solid(A(ink, 0.40));
			LitStrong = Solid(A(white, 0.34));
			break;

		default:
			// Aero: an upper half with more light on it than the lower one, a white line inside a dark one
			Color body = dark ? Color.FromRgb(0x3B, 0x41, 0x4A) : Color.FromRgb(0xF3, 0xF6, 0xFA), foot2 = dark ? Color.FromRgb(0x23, 0x27, 0x2D) : Color.FromRgb(0xD3, 0xDC, 0xE8);
			_digit = Down((0.0, Mix(body, white, dark ? 0.07 : 0.85)), (0.49, body), (0.50, Mix(body, foot2, 0.55)), (1.0, Mix(body, foot2, dark ? 0.9 : 0.60)));
			Color act = dark ? Color.FromRgb(0x2F, 0x39, 0x46) : Color.FromRgb(0xE4, 0xEE, 0xFA), actFoot = dark ? Color.FromRgb(0x1B, 0x22, 0x2C) : Color.FromRgb(0xBF, 0xD3, 0xEA);
			_act = Down((0.0, Mix(act, white, dark ? 0.08 : 0.65)), (0.49, act), (0.50, Mix(act, actFoot, 0.55)), (1.0, Mix(act, actFoot, dark ? 0.9 : 0.75)));
			_science = _act;
			_strong = Down((0.0, Mix(accent, white, 0.24)), (0.49, Mix(accent, white, 0.05)), (0.50, Mix(accent, black, 0.10)), (1.0, Mix(accent, white, 0.10)));
			_edge = Of(Solid(dark ? Color.FromRgb(0x12, 0x15, 0x19) : Color.FromRgb(0x8E, 0x9F, 0xB4)));
			_edgeStrong = Of(Solid(Mix(accent, black, 0.45)));
			_ring = Of(Solid(A(white, dark ? 0.13 : 0.80)));
			_ringStrong = Of(Solid(A(white, 0.34)));
			_gloss = look.Row;
			_glossStrong = Solid(A(white, 0.20));
			(Track, Thumb, Panel, PanelOn) = (Brushes.Transparent, look.Picked, Down((0.0, dark ? Color.FromRgb(0x1D, 0x21, 0x27) : Color.FromRgb(0xFF, 0xFF, 0xFF)), (1.0, dark ? Color.FromRgb(0x25, 0x2B, 0x33) : Color.FromRgb(0xE9, 0xF1, 0xFA))), Down((0.0, dark ? Color.FromRgb(0x20, 0x26, 0x2E) : Color.FromRgb(0xFF, 0xFF, 0xFF)), (1.0, dark ? Color.FromRgb(0x2C, 0x35, 0x40) : Color.FromRgb(0xF6, 0xFA, 0xFF))));
			ThumbEdge = look.PickedEdge;
			PanelEdge = Of(Solid(dark ? Color.FromRgb(0x4A, 0x54, 0x62) : Color.FromRgb(0x9D, 0xB0, 0xC8)));
			PanelOnEdge = Of(look.Accent, 1.5);
			Plate = Solid(dark ? Color.FromRgb(0x25, 0x2A, 0x31) : Color.FromRgb(0xFA, 0xFC, 0xFE));
			PlateEdge = PanelEdge;
			Lit = Solid(dark ? A(black, 0.34) : A(accent, 0.30));
			LitStrong = Solid(A(black, 0.24));
			break;
		}
	}

	internal double Round(double w, double h) => Kind switch { StyleKind.Mac => Math.Min(w, h) / 2.0, StyleKind.Windows11 => h > 70.0 ? 6.0 : h > 26.0 ? 4.0 : 3.0, StyleKind.Windows7 => h > 26.0 ? 3.0 : 2.0, _ => 0.0 };

	// A card on the window (a field of the converter, the list of units): its corner.
	internal double Corner => Kind switch { StyleKind.Mac => 14.0, StyleKind.Windows11 => 7.0, StyleKind.Windows7 => 3.0, _ => 0.0 };

	// The body of a key. over, lit: 0 to 1.
	internal void Key(DrawingContext dc, CalcPart part, bool strong, double w, double h, double over, double lit)
	{
		double r = Round(w, h);
		Rect all = new Rect(0.0, 0.0, w, h);
		Brush body = strong ? _strong : part switch { CalcPart.Digit => _digit, CalcPart.Act or CalcPart.Sign => _act, _ => _science };
		if (part == CalcPart.Quiet && !strong)
		{
			if (over + lit > 0.0)
			{
				dc.PushOpacity(Math.Min(1.0, 0.6 * over + lit));
				dc.DrawRoundedRectangle(Plain ? _strong : Soft, null, all, r, r);
				dc.Pop();
			}
			return;
		}
		if (Mac && !Plain)
		{
			if (_shade != null)
			{
				dc.DrawRoundedRectangle(null, _shade, new Rect(-0.5, -0.5, w + 1.0, h + 1.0), r + 0.5, r + 0.5);
			}
			dc.DrawRoundedRectangle(body, null, all, r, r);
			dc.DrawRoundedRectangle(strong ? _innerStrong : _inner, null, new Rect(1.0, 1.0, Math.Max(0.0, w - 2.0), Math.Max(0.0, h - 2.0)), r - 1.0, r - 1.0);
			Light(all, r);
			dc.DrawRoundedRectangle(null, strong ? _ringStrong : part == CalcPart.Science ? _ringSoft : _ring, new Rect(0.5, 0.5, w - 1.0, h - 1.0), r - 0.5, r - 0.5);
			return;
		}
		Pen? edge = strong ? _edgeStrong : _edge;
		Rect at = edge == null ? all : new Rect(0.5, 0.5, w - 1.0, h - 1.0);
		dc.DrawRoundedRectangle(body, edge, at, r, r);
		if (Kind == StyleKind.Windows7 && !Plain)
		{
			if (over > 0.0)
			{
				dc.PushOpacity(Math.Min(1.0, over * 1.6));
				dc.DrawRoundedRectangle(strong ? _glossStrong : _gloss, edge, at, r, r);
				dc.Pop();
			}
			dc.DrawRoundedRectangle(null, strong ? _ringStrong : _ring, new Rect(1.5, 1.5, Math.Max(0.0, w - 3.0), Math.Max(0.0, h - 3.0)), r - 1.0, r - 1.0);
			over = 0.0;
		}
		Light(at, r);

		void Light(Rect where, double round)
		{
			double much = Math.Min(1.0, 0.34 * over + lit);
			if (much > 0.004)
			{
				dc.PushOpacity(much);
				dc.DrawRoundedRectangle(strong ? LitStrong : Lit, null, where, round, round);
				dc.Pop();
			}
		}
	}

	// A bit that is on: a small lamp of the accent, lit like the keys.
	internal void Bit(DrawingContext dc, Rect r, double round)
	{
		dc.DrawRoundedRectangle(_strong, null, r, round, round);
		if (Mac && !Plain)
		{
			dc.DrawRoundedRectangle(null, _ringStrong, new Rect(r.X + 0.5, r.Y + 0.5, r.Width - 1.0, r.Height - 1.0), Math.Max(0.0, round - 0.5), Math.Max(0.0, round - 0.5));
		}
	}

	internal void Box(DrawingContext dc, Rect r, double round, Brush? body, Pen? edge)
	{
		double half = (edge?.Thickness ?? 0.0) / 2.0;
		if (r.Width > 2.0 * half && r.Height > 2.0 * half)
		{
			dc.DrawRoundedRectangle(body, edge, new Rect(r.X + half, r.Y + half, r.Width - 2.0 * half, r.Height - 2.0 * half), Math.Max(0.0, round - half), Math.Max(0.0, round - half));
		}
	}

	// A word that has to go into this room: smaller when it must, never cut.
	internal static OneLine Fit(string word, Typeface face, double size, Brush ink, double dpi, double room, double least = 8.0)
	{
		OneLine l = new OneLine(word, face, size, ink, dpi);
		while (l.Width > room && size > least)
		{
			size = Math.Max(least, Math.Min(size - 1.0, Math.Floor(size * room / l.Width)));
			l = new OneLine(word, face, size, ink, dpi);
		}
		return l.Width > room ? new OneLine(word, face, size, ink, dpi, room) : l;
	}
}
