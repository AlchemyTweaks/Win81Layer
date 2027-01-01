#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Win81Layer;

// The drawn parts of the cards. Each has a Tone and looks as its style wants; each is drawn once and then only when it changes.
internal abstract class WidgetPart : FrameworkElement
{
	internal WidgetTone Tone = WidgetTone.Dark;

	protected static FormattedText Write(string text, FontFamily family, double size, FontWeight weight, Brush ink) => new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal), size, ink, 1.25);

	// A number that changes while one looks at it (a timer): every digit has the same room, so nothing jumps. x: its middle, y: its top.
	protected static void Count(DrawingContext dc, string text, FontFamily family, double size, FontWeight weight, Brush ink, double x, double y)
	{
		double cell = Write("0", family, size, weight, ink).WidthIncludingTrailingWhitespace, all = 0.0;
		FormattedText[] signs = text.Select(c => Write(c.ToString(), family, size, weight, ink)).ToArray();
		double Room(int i) => char.IsAsciiDigit(text[i]) ? cell : signs[i].WidthIncludingTrailingWhitespace;
		for (int i = 0; i < signs.Length; i++)
		{
			all += Room(i);
		}
		x -= all / 2.0;
		for (int i = 0; i < signs.Length; i++)
		{
			double wide = Room(i);
			dc.DrawText(signs[i], new Point(x + (wide - signs[i].WidthIncludingTrailingWhitespace) / 2.0, y));
			x += wide;
		}
	}

	protected static void Middle(DrawingContext dc, FormattedText t, double x, double y) => dc.DrawText(t, new Point(x - t.Width / 2.0, y - t.Height / 2.0));

	// A piece of a ring, clockwise from "from" (0: at the top), both in turns.
	protected static Geometry Arc(Point c, double r, double from, double turns)
	{
		double a = from * 2.0 * Math.PI, b = (from + Math.Min(turns, 0.9999)) * 2.0 * Math.PI;
		StreamGeometry g = new StreamGeometry();
		using (StreamGeometryContext s = g.Open())
		{
			s.BeginFigure(new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a)), false, false);
			s.ArcTo(new Point(c.X + r * Math.Sin(b), c.Y - r * Math.Cos(b)), new Size(r, r), 0.0, turns > 0.5, SweepDirection.Clockwise, true, true);
		}
		g.Freeze();
		return g;
	}

	protected static Vector Turned(double turns) => new Vector(Math.Sin(turns * 2.0 * Math.PI), -Math.Cos(turns * 2.0 * Math.PI));

	// ----- the round things of Windows 7: a shade, a ring of metal and the face inside it. Returns the radius of the face.

	protected static double Metal(DrawingContext dc, Point c, double r, bool darkFace)
	{
		for (int i = 4; i >= 1; i--)
		{
			dc.DrawEllipse(Shadow, null, new Point(c.X, c.Y + 1.5), r - 4.0 + i * 1.2, r - 4.0 + i * 1.2);
		}
		r -= 3.0;
		double ring = Math.Max(4.5, r * 0.085);
		dc.DrawEllipse(Chrome, Outline, c, r, r);
		dc.DrawEllipse(ChromeIn, null, c, r - ring * 0.55, r - ring * 0.55);
		r -= ring;
		dc.DrawEllipse(darkFace ? FaceDark : FaceLight, Outline, c, r, r);
		return r;
	}

	// The light on the glass over the face.
	protected static void Glass(DrawingContext dc, Point c, double r)
	{
		StreamGeometry g = new StreamGeometry();
		using (StreamGeometryContext s = g.Open())
		{
			s.BeginFigure(new Point(c.X - r * 0.93, c.Y - r * 0.12), true, true);
			s.ArcTo(new Point(c.X + r * 0.93, c.Y - r * 0.12), new Size(r * 0.95, r * 0.95), 0.0, false, SweepDirection.Clockwise, false, true);
			s.QuadraticBezierTo(new Point(c.X, c.Y + r * 0.22), new Point(c.X - r * 0.93, c.Y - r * 0.12), false, true);
		}
		g.Freeze();
		dc.DrawGeometry(Shine, null, g);
	}

	private static readonly Brush Shadow = WidgetTone.B(Color.FromArgb(0x1A, 0x00, 0x00, 0x00)), Shine = WidgetTone.Fall((0x52FFFFFF, 0.0), (0x0CFFFFFF, 1.0)),
		Chrome = WidgetTone.Fall((unchecked((int)0xFFF7F5F2), 0.0), (unchecked((int)0xFFB9B3AC), 0.42), (unchecked((int)0xFF6E6863), 0.56), (unchecked((int)0xFFD6D0C9), 1.0)),
		ChromeIn = WidgetTone.Fall((unchecked((int)0xFF55504B), 0.0), (unchecked((int)0xFFAAA49D), 0.6), (unchecked((int)0xFFEFECE7), 1.0)),
		FaceDark = Ball(0x3B3735, 0x161413), FaceLight = Ball(0xFFFFFF, 0xE3DED7);

	private static readonly Pen Outline = WidgetTone.Stroke(WidgetTone.B(Color.FromArgb(0xB0, 0x14, 0x10, 0x0D)), 1.0);

	private static Brush Ball(int middle, int edge)
	{
		RadialGradientBrush b = new RadialGradientBrush(WidgetTone.Hex(middle), WidgetTone.Hex(edge)) { GradientOrigin = new Point(0.5, 0.32), Center = new Point(0.5, 0.5), RadiusX = 0.56, RadiusY = 0.56 };
		b.Freeze();
		return b;
	}
}

// A loose piece of Windows 7's glass: the body of its cards, and what lies behind a round clock.
internal sealed class WidgetPlate : WidgetPart
{
	protected override void OnRender(DrawingContext dc) => Draw(dc, new Rect(0.0, 0.0, ActualWidth, ActualHeight), Tone.Corner, Tone);

	internal static void Draw(DrawingContext dc, Rect at, double r, WidgetTone tone)
	{
		if (at.Width < 8.0 || at.Height < 8.0)
		{
			return;
		}
		bool dark = tone.Body.R * 0.3 + tone.Body.G * 0.59 + tone.Body.B * 0.11 < 128.0;
		Color c = tone.Body;
		if (tone.Contrast)
		{
			dc.DrawRectangle(tone.Fill, WidgetTone.Stroke(tone.Ink, 2.0), at);
			return;
		}
		Rect line = new Rect(at.X + 0.5, at.Y + 0.5, at.Width - 1.0, at.Height - 1.0), inside = new Rect(at.X + 1.5, at.Y + 1.5, at.Width - 3.0, at.Height - 3.0);
		dc.DrawRoundedRectangle(WidgetTone.B(Color.FromArgb((byte)(dark ? 0xC8 : 0xD4), c.R, c.G, c.B)), dark ? EdgeDark : EdgeLight, line, r, r);
		dc.DrawRoundedRectangle(null, dark ? RimDark : RimLight, inside, r - 1.0, r - 1.0);
		// the light on its upper part ends in a soft bow
		double top = at.Y + 2.0, deep = Math.Min(at.Height * 0.42, 76.0);
		StreamGeometry g = new StreamGeometry();
		using (StreamGeometryContext s = g.Open())
		{
			s.BeginFigure(new Point(at.X + 2.0, top + r), true, true);
			s.ArcTo(new Point(at.X + 2.0 + r, top), new Size(r, r), 0.0, false, SweepDirection.Clockwise, false, false);
			s.LineTo(new Point(at.Right - 2.0 - r, top), false, false);
			s.ArcTo(new Point(at.Right - 2.0, top + r), new Size(r, r), 0.0, false, SweepDirection.Clockwise, false, false);
			s.LineTo(new Point(at.Right - 2.0, top + deep * 0.78), false, false);
			s.QuadraticBezierTo(new Point(at.X + at.Width / 2.0, top + deep * 1.16), new Point(at.X + 2.0, top + deep * 0.78), false, false);
		}
		g.Freeze();
		dc.DrawGeometry(dark ? GlossDark : GlossLight, null, g);
	}

	private static readonly Pen EdgeDark = WidgetTone.Stroke(WidgetTone.B(Color.FromArgb(0xE0, 0x0A, 0x08, 0x07)), 1.0), EdgeLight = WidgetTone.Stroke(WidgetTone.B(Color.FromArgb(0x96, 0x2A, 0x24, 0x1F)), 1.0),
		RimDark = WidgetTone.Stroke(WidgetTone.Fall((0x66FFFAF4, 0.0), (0x1EFFFAF4, 0.5), (0x34FFFAF4, 1.0)), 1.0), RimLight = WidgetTone.Stroke(WidgetTone.Fall((unchecked((int)0xF0FFFFFF), 0.0), (unchecked((int)0x8CFFFFFF), 1.0)), 1.0);

	private static readonly Brush GlossDark = WidgetTone.Fall((0x3CFFFFFF, 0.0), (0x0AFFFFFF, 1.0)), GlossLight = WidgetTone.Fall((unchecked((int)0xB4FFFFFF), 0.0), (0x28FFFFFF, 1.0));
}

// The light edge of a Mac's card over something that fills it (a picture, a map).
internal sealed class WidgetRim : WidgetPart
{
	internal WidgetRim(WidgetTone tone) => (Tone, IsHitTestVisible) = (tone, false);

	protected override void OnRender(DrawingContext dc) => Look.GlassEdge(dc, new Rect(0.0, 0.0, ActualWidth, ActualHeight), WidgetCard.RadiusFor(Tone, ActualHeight), Tone.IsDark);
}

// A clock with hands.
internal sealed class WidgetDial : WidgetPart
{
	internal DateTime Time;

	// Written on the face: a city, a date.
	internal string Says = "";

	// The face is light by day and dark by night there, whatever the card is.
	internal bool Night;

	protected override void OnRender(DrawingContext dc)
	{
		double r = Math.Min(ActualWidth, ActualHeight) / 2.0;
		if (r < 10.0)
		{
			return;
		}
		Point c = new Point(ActualWidth / 2.0, ActualHeight / 2.0);
		double min = Time.Minute / 60.0, hour = (Time.Hour % 12 + min) / 12.0;
		if (Tone.Seven && !Tone.Contrast)
		{
			bool dark = Night ? Time.Hour is < 6 or >= 18 : Tone.IsDark;
			double f = Metal(dc, c, r, dark);
			Brush ink = dark ? Pale : Black, soft = dark ? PaleSoft : BlackSoft;
			Marks(dc, c, f, ink, soft, 0.95, true, FontWeights.SemiBold, 0.74, 0.20);
			Name(dc, c, f, soft);
			Blade(dc, c, hour, f * 0.52, f * 0.085, ink);
			Blade(dc, c, min, f * 0.80, f * 0.065, ink);
			dc.DrawEllipse(Cap, null, c, f * 0.075, f * 0.075);
			Glass(dc, c, f);
			return;
		}
		Brush own = Tone.Ink, face = Tone.Fill;
		if (Tone.Mac)
		{
			bool dark = Night ? Time.Hour is < 6 or >= 18 : Tone.IsDark;
			if (!Tone.Contrast)
			{
				(own, face) = dark ? (Pale, Night && !Tone.IsDark ? MacNight : MacDark) : (Black, MacLight);
			}
			dc.DrawEllipse(face, Tone.Contrast ? WidgetTone.Stroke(Tone.Ink, 1.0) : null, c, r, r);
			Marks(dc, c, r, own, Tone.Contrast ? own : dark ? PaleSoft : BlackSoft, 0.955, true, FontWeights.SemiBold, 0.755, r < 30.0 ? 0.0 : 0.225);
		}
		else if (Tone.Tiles)
		{
			dc.DrawEllipse(null, WidgetTone.Stroke(Tone.Ink, Math.Max(2.0, r * 0.035)), c, r - 2.0, r - 2.0);
			for (int i = 0; i < 12; i++)
			{
				Vector d = Turned(i / 12.0);
				dc.DrawLine(WidgetTone.Stroke(Tone.Ink, i % 3 == 0 ? Math.Max(2.0, r * 0.035) : 1.0), c + d * r * 0.90, c + d * r * (i % 3 == 0 ? 0.76 : 0.82));
			}
		}
		else
		{
			dc.DrawEllipse(Tone.Lift, WidgetTone.Stroke(Tone.Line, 1.0), c, r - 0.5, r - 0.5);
			Marks(dc, c, r, Tone.Ink, Tone.Ink2, 0.93, false, FontWeights.SemiBold, 0.0, 0.0);
		}
		Name(dc, c, r, Tone.Ink2);
		if (Tone.Tiles)
		{
			dc.DrawLine(WidgetTone.Stroke(Tone.Ink, Math.Max(3.0, r * 0.06)), c, c + Turned(hour) * r * 0.48);
			dc.DrawLine(WidgetTone.Stroke(Tone.Ink, Math.Max(2.0, r * 0.04)), c, c + Turned(min) * r * 0.72);
			return;
		}
		Hand(dc, c, hour, r, 0.52, r * (Tone.Mac ? 0.078 : 0.055), own);
		Hand(dc, c, min, r, 0.82, r * (Tone.Mac ? 0.058 : 0.04), Tone.Eleven ? Tone.Accent : own);
		dc.DrawEllipse(Tone.Mac ? Tone.Sign : Tone.Ink, null, c, r * 0.058, r * 0.058);
		if (Tone.Mac)
		{
			dc.DrawEllipse(own == Pale ? MacNight : MacLight, null, c, r * 0.022, r * 0.022);
		}
	}

	private void Name(DrawingContext dc, Point c, double r, Brush ink)
	{
		if (Says.Length > 0)
		{
			FormattedText t = Write(Says, Tone.Words, Math.Max(10.0, r * 0.115), FontWeights.Normal, ink);
			t.MaxTextWidth = r * 1.1;
			t.MaxLineCount = 1;
			t.Trimming = TextTrimming.CharacterEllipsis;
			dc.DrawText(t, new Point(c.X - t.WidthIncludingTrailingWhitespace / 2.0, c.Y + r * 0.30));
		}
	}

	private void Marks(DrawingContext dc, Point c, double r, Brush ink, Brush soft, double at, bool numbers, FontWeight weight, double where, double size)
	{
		Pen hour = WidgetTone.Stroke(ink, Math.Max(1.4, r * 0.022), true), minute = WidgetTone.Stroke(soft, Math.Max(0.8, r * 0.010));
		for (int i = 1; i <= 60; i++)
		{
			bool five = i % 5 == 0;
			Vector d = Turned(i / 60.0);
			if (five || r > 40.0)
			{
				dc.DrawLine(five ? hour : minute, c + d * r * at, c + d * r * (at - (five ? 0.055 : 0.035)));
			}
			if (five && numbers && size > 0.0)
			{
				Point p = c + d * r * where;
				Middle(dc, Write((i / 5).ToString(CultureInfo.InvariantCulture), Tone.Words, r * size, weight, ink), p.X, p.Y);
			}
		}
	}

	private static void Hand(DrawingContext dc, Point c, double turn, double r, double length, double thick, Brush ink)
	{
		Vector d = Turned(turn);
		dc.DrawLine(WidgetTone.Stroke(ink, thick * 0.45), c, c + d * r * 0.18);
		dc.DrawLine(WidgetTone.Stroke(ink, thick, true), c + d * r * 0.19, c + d * r * length);
	}

	// A hand that gets narrower towards its end.
	private static void Blade(DrawingContext dc, Point c, double turn, double length, double thick, Brush ink)
	{
		Vector d = Turned(turn), side = new Vector(-d.Y, d.X) * thick * 0.5;
		StreamGeometry g = new StreamGeometry();
		using (StreamGeometryContext s = g.Open())
		{
			s.BeginFigure(c - d * length * 0.16 + side * 0.8, true, true);
			s.LineTo(c + d * length * 0.72 + side, true, false);
			s.LineTo(c + d * length, true, false);
			s.LineTo(c + d * length * 0.72 - side, true, false);
			s.LineTo(c - d * length * 0.16 - side * 0.8, true, false);
		}
		g.Freeze();
		dc.DrawGeometry(ink, null, g);
	}

	private static readonly Brush MacLight = WidgetTone.B(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)), MacDark = WidgetTone.B(Color.FromArgb(0x6E, 0x00, 0x00, 0x00)), MacNight = WidgetTone.B(WidgetTone.Hex(0x2B2724)), Pale = WidgetTone.B(WidgetTone.Hex(0xF4EFE8)), PaleSoft = WidgetTone.B(WidgetTone.Hex(0xB9B0A6)),
		Black = WidgetTone.B(WidgetTone.Hex(0x231F1B)), BlackSoft = WidgetTone.B(WidgetTone.Hex(0x716961)), Cap = WidgetTone.B(WidgetTone.Hex(0xB8442C));
}

// How much of something: a ring that fills (Mac, Windows 11), a large number over a bar (8.1), a round gauge with a needle (7).
internal sealed class WidgetRing : WidgetPart
{
	internal string Label = "";

	// In the middle instead of the share in percent.
	internal string? InMiddle;

	// A sign in the middle instead of a number (not in 8.1 and 7, which show the number).
	internal int Sign;

	// The number stands this much higher: room for a button under it, inside the ring (not in 8.1 and 7).
	internal double Raise;

	// Nearly full is nothing to worry about; and a colour of its own.
	internal bool Calm;

	internal Brush? Colour;

	private double _share;

	internal double Share
	{
		get => _share;
		set
		{
			double v = double.IsFinite(value) ? Math.Clamp(value, 0.0, 1.0) : 0.0;
			if (Math.Abs(v - _share) >= 0.004)
			{
				_share = v;
				InvalidateVisual();
			}
		}
	}

	private string Number => InMiddle ?? Math.Round(_share * 100.0).ToString("0", CultureInfo.InvariantCulture) + "%";

	protected override void OnRender(DrawingContext dc)
	{
		double side = Math.Min(ActualWidth, ActualHeight);
		if (side < 16.0)
		{
			return;
		}
		Brush ink = _share >= 0.9 && !Calm ? Tone.Hot : Colour ?? Tone.Sign;
		if (Tone.Tiles)
		{
			Tile(dc);
			return;
		}
		Point c = new Point(ActualWidth / 2.0, ActualHeight / 2.0);
		if (Tone.Seven && !Tone.Contrast)
		{
			Gauge(dc, c, side / 2.0);
			return;
		}
		double thick = Tone.Mac ? Math.Clamp(side * 0.105, 5.0, 14.0) : Math.Clamp(side * 0.055, 3.0, 9.0), r = side / 2.0 - thick / 2.0;
		dc.DrawEllipse(null, WidgetTone.Stroke(Tone.Track, thick), c, r, r);
		if (_share > 0.001)
		{
			dc.DrawGeometry(null, WidgetTone.Stroke(ink, thick, _share < 0.999), Arc(c, r, 0.0, _share));
		}
		if (Sign != 0)
		{
			Middle(dc, Write(((char)Sign).ToString(), Tone.Symbols, side * 0.34, FontWeights.Normal, Tone.Ink), c.X, c.Y);
			return;
		}
		double size = side * (Number.Length > 4 ? 0.20 : 0.24);
		FormattedText n = Write(Number, Tone.Figures, size, FontWeights.SemiBold, Tone.Ink);
		if (Label.Length == 0 || side < 54.0)
		{
			Count(dc, Number, Tone.Figures, size, FontWeights.SemiBold, Tone.Ink, c.X, c.Y - Raise - n.Height / 2.0);
			return;
		}
		FormattedText l = Write(Label, Tone.Words, Math.Clamp(side * 0.13, 10.0, 15.0), FontWeights.Normal, Tone.Ink2);
		(l.MaxTextWidth, l.MaxLineCount, l.Trimming) = (side * 0.66, 1, TextTrimming.CharacterEllipsis);   // (a long word stays inside the ring)
		double all = n.Height + l.Height - Math.Min(5.0, side * 0.05);
		Count(dc, Number, Tone.Figures, size, FontWeights.SemiBold, Tone.Ink, c.X, c.Y - all / 2.0);
		dc.DrawText(l, new Point(c.X - l.Width / 2.0, c.Y + all / 2.0 - l.Height));
	}

	// The number in thin letters, what it is under it, and a flat bar at the foot.
	private void Tile(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, bar = Math.Clamp(h * 0.05, 4.0, 8.0);
		double size = Math.Min(h * 0.46, w * (Number.Length > 4 ? 0.34 : 0.46));
		FormattedText n = Write(Number, Tone.Figures, size, FontWeights.Normal, Tone.Ink), l = Write(Label, Tone.Words, Math.Clamp(h * 0.12, 11.0, 15.0), FontWeights.Normal, Tone.Ink2);
		l.MaxTextWidth = Math.Max(10.0, w);
		l.MaxLineCount = 1;
		l.Trimming = TextTrimming.CharacterEllipsis;
		double foot = h - bar;
		dc.DrawRectangle(Tone.Track, null, new Rect(0.0, foot, w, bar));
		dc.DrawRectangle(Tone.Ink, null, new Rect(0.0, foot, w * _share, bar));
		dc.DrawText(l, new Point(0.0, foot - 5.0 - l.Height));
		dc.DrawText(n, new Point(-size * 0.05, foot - 5.0 - l.Height - n.Height + size * 0.14));
	}

	private void Gauge(DrawingContext dc, Point c, double r)
	{
		double f = Metal(dc, c, r, true);
		const double From = 0.625, Whole = 0.75;   // from the lower left over the top to the lower right
		Pen thin = WidgetTone.Stroke(Mark, Math.Max(1.0, f * 0.02)), strong = WidgetTone.Stroke(Mark, Math.Max(1.6, f * 0.04));
		if (!Calm)
		{
			dc.DrawGeometry(null, WidgetTone.Stroke(Red, f * 0.09), Arc(c, f * 0.86, From + Whole * 0.85, Whole * 0.15));
		}
		for (int i = 0; i <= 20; i++)
		{
			Vector d = Turned(From + Whole * i / 20.0);
			bool ten = i % 4 == 0;
			if (ten || f > 34.0)
			{
				dc.DrawLine(ten ? strong : thin, c + d * f * 0.91, c + d * f * (ten ? 0.76 : 0.82));
			}
		}
		// the number, and under it what it is: below the middle, where the needle never goes
		bool named = Label.Length > 0 && f > 26.0;
		FormattedText n = Write(Number, Tone.Words, Math.Max(10.0, f * (Number.Length > 4 ? 0.29 : 0.32)), FontWeights.SemiBold, White);
		dc.DrawText(n, new Point(c.X - n.Width / 2.0, c.Y + f * (named ? 0.20 : 0.34)));
		if (named)
		{
			FormattedText l = Write(Label, Tone.Words, Math.Max(9.0, f * 0.18), FontWeights.Normal, Mark);
			(l.MaxTextWidth, l.MaxLineCount, l.Trimming) = (f * 1.14, 1, TextTrimming.CharacterEllipsis);
			dc.DrawText(l, new Point(c.X - l.Width / 2.0, c.Y + f * 0.20 + n.Height * 0.90));
		}
		Vector to = Turned(From + Whole * _share), side = new Vector(-to.Y, to.X) * f * 0.055;
		StreamGeometry g = new StreamGeometry();
		using (StreamGeometryContext s = g.Open())
		{
			s.BeginFigure(c - to * f * 0.16 + side, true, true);
			s.LineTo(c + to * f * 0.78, true, false);
			s.LineTo(c - to * f * 0.16 - side, true, false);
		}
		g.Freeze();
		dc.DrawGeometry(Needle, null, g);
		dc.DrawEllipse(Hub, null, c, f * 0.115, f * 0.115);
		Glass(dc, c, f);
	}

	private static readonly Brush Mark = WidgetTone.B(WidgetTone.Hex(0xC9C1B7)), White = WidgetTone.B(WidgetTone.Hex(0xF8F4EE)), Red = WidgetTone.B(WidgetTone.Hex(0xC8432E)), Needle = WidgetTone.B(WidgetTone.Hex(0xF0A04B)), Hub = WidgetTone.Fall((unchecked((int)0xFFD9D4CD), 0.0), (unchecked((int)0xFF6B655F), 1.0));
}

// The last readings as a line, the newest at the right. Add does nothing but keep a number and ask for one drawing.
internal sealed class WidgetGraph : WidgetPart
{
	private readonly double[] _last;

	private int _count;

	// Up to this is the full height; 0: up to the largest there is.
	internal double Most = 1.0;

	internal Brush? Colour;

	internal WidgetGraph(int readings = 60) => _last = new double[Math.Max(2, readings)];

	internal void Add(double v)
	{
		Array.Copy(_last, 1, _last, 0, _last.Length - 1);
		_last[^1] = double.IsFinite(v) ? Math.Max(0.0, v) : 0.0;
		_count = Math.Min(_last.Length, _count + 1);
		InvalidateVisual();
	}

	internal void Set(IEnumerable<double> values)
	{
		foreach (double v in values)
		{
			Add(v);
		}
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight;
		if (w < 8.0 || h < 8.0)
		{
			return;
		}
		Brush ink = Colour ?? Tone.Sign;
		double round = Tone.Tiles ? 0.0 : Tone.Inner;
		dc.DrawRoundedRectangle(Tone.Lift, Tone.Seven || Tone.Eleven || Tone.Contrast ? WidgetTone.Stroke(Tone.Line, 1.0) : null, new Rect(0.5, 0.5, w - 1.0, h - 1.0), round, round);
		if (_count < 2)
		{
			return;
		}
		double most = Most > 0.0 ? Most : Math.Max(1e-9, _last.Max()), step = w / (_last.Length - 1);
		Point At(int i) => new Point(i * step, h - 3.0 - Math.Clamp(_last[i] / most, 0.0, 1.0) * (h - 7.0));
		int first = _last.Length - _count;
		StreamGeometry line = new StreamGeometry(), under = new StreamGeometry();
		using (StreamGeometryContext s = line.Open(), u = under.Open())
		{
			s.BeginFigure(At(first), false, false);
			u.BeginFigure(new Point(first * step, h), true, true);
			u.LineTo(At(first), false, false);
			for (int i = first + 1; i < _last.Length; i++)
			{
				s.LineTo(At(i), true, true);
				u.LineTo(At(i), false, false);
			}
			u.LineTo(new Point(w, h), false, false);
		}
		line.Freeze();
		under.Freeze();
		dc.PushClip(new RectangleGeometry(new Rect(0.0, 0.0, w, h), round, round));
		dc.PushOpacity(0.18);
		dc.DrawGeometry(ink, null, under);
		dc.Pop();
		dc.DrawGeometry(null, WidgetTone.Stroke(ink, 1.6, true), line);
		dc.Pop();
	}
}

internal sealed class WidgetMonth : WidgetPart
{
	internal DateTime Month = DateTime.Today;

	internal DateTime Today = DateTime.Today;

	internal double Font = 11.0;

	// The six weeks a month can touch, from the first day of the week it starts in.
	internal static DateTime FirstShown(DateTime month, DayOfWeek first)
	{
		DateTime d = new DateTime(month.Year, month.Month, 1);
		return d.AddDays(-(((int)d.DayOfWeek - (int)first + 7) % 7));
	}

	internal static int Weeks(DateTime month, DayOfWeek first)
	{
		DateTime start = FirstShown(month, first), end = new DateTime(month.Year, month.Month, DateTime.DaysInMonth(month.Year, month.Month));
		return ((end - start).Days + 7) / 7;
	}

	protected override void OnRender(DrawingContext dc)
	{
		CultureInfo c = CultureInfo.CurrentCulture;
		DayOfWeek first = c.DateTimeFormat.FirstDayOfWeek;
		int weeks = Weeks(Month, first);
		double w = ActualWidth / 7.0, h = ActualHeight / (weeks + 1);
		FontWeight usual = Tone.Mac ? FontWeights.Medium : FontWeights.Normal;
		DateTime d = FirstShown(Month, first);
		for (int i = 0; i < 7; i++)
		{
			string name = c.DateTimeFormat.GetShortestDayName((DayOfWeek)(((int)first + i) % 7));
			Put(name.Length > 1 ? name.Substring(0, 1).ToUpper(c) : name, i, 0, Tone.Ink2, FontWeights.SemiBold, Font * 0.9);
		}
		for (int k = 0; k < weeks * 7; k++, d = d.AddDays(1.0))
		{
			if (d.Month != Month.Month)
			{
				continue;
			}
			int col = k % 7, row = k / 7 + 1;
			bool today = d == Today;
			if (today)
			{
				double r = Math.Min(Math.Min(w, h) * 0.5, Font * 1.02);
				Point at = new Point((col + 0.5) * w, (row + 0.5) * h);
				if (Tone.Tiles)
				{
					dc.DrawRectangle(Tone.Sign, null, new Rect(at.X - r, at.Y - r, 2.0 * r, 2.0 * r));
				}
				else if (Tone.Seven)
				{
					// ringed with a pen, as on paper
					dc.DrawEllipse(null, WidgetTone.Stroke(Tone.Sign, Math.Max(1.6, Font * 0.14)), at, r * 1.05, r * 0.94);
				}
				else
				{
					dc.DrawEllipse(Tone.Eleven ? Tone.Accent : Tone.Sign, null, at, r, r);
				}
			}
			bool rest = d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
			Put(d.Day.ToString(CultureInfo.InvariantCulture), col, row, today ? Tone.Seven ? Tone.Sign : Tone.OnSign : rest ? Tone.Ink2 : Tone.Ink, today ? FontWeights.SemiBold : usual, Font);
		}

		void Put(string text, int col, int row, Brush ink, FontWeight weight, double size) => Middle(dc, Write(text, Tone.Words, size, weight, ink), (col + 0.5) * w, (row + 0.5) * h);
	}
}

// Weather signs drawn in a few shapes: sun or moon, cloud, drops, flakes, a bolt, mist. White on a tile of 8.1.
internal sealed class WidgetSky : WidgetPart
{
	private string _key = "clear";

	private bool _night;

	private Brush? _sun, _moon, _rain, _bolt, _cloud;

	internal void Show(string? key, bool night)
	{
		if (_key != (key ?? "clear") || _night != night)
		{
			_key = key ?? "clear";
			_night = night;
			InvalidateVisual();
		}
	}

	protected override void OnRender(DrawingContext dc)
	{
		double s = Math.Min(ActualWidth, ActualHeight) / 24.0;
		if (s <= 0.0)
		{
			return;
		}
		if (_sun == null)
		{
			bool plain = Tone.Tiles || Tone.Contrast;
			_sun = plain ? Tone.Ink : Tone.Paint(WidgetTone.Hex(0xF6B94A));
			_moon = plain ? Tone.Ink : Tone.Paint(WidgetTone.Hex(Tone.IsDark ? 0xE9DCB8 : 0xB59A55));
			_rain = plain ? Tone.Ink : Tone.Paint(WidgetTone.Hex(Tone.IsDark ? 0x8FA9C4 : 0x5A7BA6));
			_bolt = plain ? Tone.Ink : Tone.Paint(WidgetTone.Hex(0xF2A43A));
			_cloud = plain ? Tone.Ink : WidgetTone.B(WidgetTone.Hex(Tone.IsDark ? 0xD9D2CA : 0x8E8882));
		}
		dc.PushTransform(new MatrixTransform(s, 0.0, 0.0, s, (ActualWidth - 24.0 * s) / 2.0, (ActualHeight - 24.0 * s) / 2.0));
		switch (_key)
		{
			case "clear":
				Light(new Point(12.0, 12.0), 5.0);
				break;
			case "partly":
				if (Tone.Tiles)
				{
					// white on white: the sun keeps a distance from the cloud
					dc.PushClip(Apart);
					Light(new Point(8.5, 8.0), 3.6);
					dc.Pop();
				}
				else
				{
					Light(new Point(9.0, 8.5), 3.9);
				}
				Cloud(0.0, 1.5);
				break;
			case "rain":
				Cloud(0.0, -2.5);
				Pen drop = WidgetTone.Stroke(_rain!, 1.6, true);
				for (int i = 0; i < 3; i++)
				{
					dc.DrawLine(drop, new Point(8.6 + i * 4.0, 18.2), new Point(7.4 + i * 4.0, 21.6));
				}
				break;
			case "snow":
				Cloud(0.0, -2.5);
				for (int i = 0; i < 3; i++)
				{
					dc.DrawEllipse(_moon, null, new Point(8.0 + i * 4.2, 19.0 + (i % 2) * 2.2), 1.15, 1.15);
				}
				break;
			case "thunder":
				Cloud(0.0, -2.5);
				dc.DrawGeometry(_bolt, null, Flash);
				break;
			case "fog":
				Cloud(0.0, -3.5);
				Pen mist = WidgetTone.Stroke(_cloud!, 1.5, true);
				dc.DrawLine(mist, new Point(5.0, 18.0), new Point(19.0, 18.0));
				dc.DrawLine(mist, new Point(7.5, 21.0), new Point(16.5, 21.0));
				break;
			default:
				Cloud(0.0, 0.0);
				break;
		}
		dc.Pop();

		void Light(Point c, double r)
		{
			if (_night)
			{
				Geometry full = new EllipseGeometry(c, r + 1.0, r + 1.0), bite = new EllipseGeometry(new Point(c.X + r * 0.62, c.Y - r * 0.45), r * 0.95, r * 0.95);
				dc.DrawGeometry(_moon, null, Geometry.Combine(full, bite, GeometryCombineMode.Exclude, null));
				return;
			}
			dc.DrawEllipse(_sun, null, c, r, r);
			Pen ray = WidgetTone.Stroke(_sun!, 1.6, true);
			for (int i = 0; i < 8; i++)
			{
				Vector d = new Vector(Math.Cos(i * Math.PI / 4.0), Math.Sin(i * Math.PI / 4.0));
				dc.DrawLine(ray, c + d * (r + 2.4), c + d * (r + 4.2));
			}
		}

		void Cloud(double x, double y)
		{
			dc.PushTransform(new TranslateTransform(x, y));
			dc.DrawGeometry(_cloud, null, Puff);
			dc.Pop();
		}
	}

	private static readonly Geometry Puff = Frozen("M7,19 A4.2,4.2 0 0 1 6.3,10.7 A6,6 0 0 1 17.6,9.6 A4.8,4.8 0 0 1 17.8,19 Z"), Flash = Frozen("M12.8,14.8 L8.8,19.6 L11.6,19.6 L10.4,23.4 L15,18.2 L12.2,18.2 Z"), Apart = Cut();

	// Everything but the cloud and a little around it.
	private static Geometry Cut()
	{
		Geometry cloud = Puff.Clone();
		cloud.Transform = new TranslateTransform(0.0, 1.5);
		Geometry wide = cloud.GetWidenedPathGeometry(new Pen(Brushes.Black, 2.6) { LineJoin = PenLineJoin.Round });
		Geometry g = Geometry.Combine(Geometry.Combine(new RectangleGeometry(new Rect(-4.0, -4.0, 32.0, 32.0)), cloud, GeometryCombineMode.Exclude, null), wide, GeometryCombineMode.Exclude, null);
		g.Freeze();
		return g;
	}

	private static Geometry Frozen(string path)
	{
		Geometry g = Geometry.Parse(path);
		g.Freeze();
		return g;
	}
}

// A thin bar that fills with a share, or from one place to another.
internal sealed class WidgetBar : WidgetPart
{
	internal double From, To;

	internal Brush? Ink;

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, r = Tone.Tiles ? 0.0 : h / 2.0;
		double a = Math.Clamp(From, 0.0, 1.0) * w, b = Math.Clamp(To, 0.0, 1.0) * w;
		Rect part = new Rect(Math.Min(a, w - h), 0.0, Math.Max(h, b - a), h);
		if (Tone.Seven && !Tone.Contrast && h >= 5.0)
		{
			// a groove, and glossy stuff in it
			dc.DrawRoundedRectangle(((SolidColorBrush)Tone.Ink).Color.R > 128 ? Groove : GrooveLight, GrooveEdge, new Rect(0.5, 0.5, w - 1.0, h - 1.0), 2.0, 2.0);
			if (b > a)
			{
				part.Inflate(-1.5, -1.5);
				dc.DrawRoundedRectangle(Ink ?? Tone.Sign, null, part, 1.0, 1.0);
				dc.DrawRoundedRectangle(Gloss, null, new Rect(part.X, part.Y, part.Width, part.Height * 0.5), 1.0, 1.0);
			}
			return;
		}
		dc.DrawRoundedRectangle(Tone.Track, null, new Rect(0.0, 0.0, w, h), r, r);
		if (b > a)
		{
			dc.DrawRoundedRectangle(Ink ?? Tone.Sign, null, part, r, r);
		}
	}

	private static readonly Brush Groove = WidgetTone.B(Color.FromArgb(0x50, 0x00, 0x00, 0x00)), GrooveLight = WidgetTone.B(Color.FromArgb(0x16, 0x00, 0x00, 0x00)), Gloss = WidgetTone.B(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF));

	private static readonly Pen GrooveEdge = WidgetTone.Stroke(WidgetTone.B(Color.FromArgb(0x60, 0x00, 0x00, 0x00)), 1.0);
}
