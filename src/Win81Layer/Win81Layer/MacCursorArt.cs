#nullable enable

using System;
using System.Collections.Generic;

namespace Win81Layer;

// Pointers in the manner of macOS: solid black with a white edge and a soft shade, the pointing hand white with a black
// line, and a spinning wheel of colours for "busy". All 17 roles are drawn here, from shapes of our own on a 32-unit grid.
internal static partial class AlchemyCursorArt
{
	private const double Edge = 1.05;   // the white edge

	private const uint Black = 0x0B0B0Bu, White = 0xFFFFFFu;

	private const double TipX = 7.0, TipY = 4.0;   // where the arrow points

	internal static bool IsMac(AlchemyPalette p) => p.Id == AlchemyPalettes.Mac;

	// The click point of each role in a palette's own drawing.
	public static (int X, int Y) Hotspot(CursorRole role, int size, AlchemyPalette p)
	{
		if (!IsMac(p))
		{
			return Hotspot(role, size);
		}
		double u = size / 32.0;
		(double x, double y) = role switch
		{
			CursorRole.Arrow or CursorRole.Help or CursorRole.AppStarting or CursorRole.Person => (TipX, TipY),
			CursorRole.Hand => (13.0, 5.0),
			CursorRole.NWPen => (5.0, 5.0),
			CursorRole.UpArrow => (16.0, 4.0),
			CursorRole.Pin => (16.0, 27.0),
			_ => (16.0, 16.0)
		};
		return ((int)Math.Floor(x * u), (int)Math.Floor(y * u));
	}

	private static void DrawMac(Canvas c, CursorRole role, int frame)
	{
		double u = c.U;
		switch (role)
		{
		case CursorRole.Arrow:
			Solid(c, MacArrow(u));
			return;
		case CursorRole.Help:
			Solid(c, MacArrow(u));
			Solid(c, Union(Arc(23.0 * u, 16.4 * u, 2.9 * u, 1.9 * u, 180.0, 270.0), Capsule(23.0 * u, 19.3 * u, 23.0 * u, 20.8 * u, 1.9 * u), Disc(23.0 * u, 24.2 * u, 1.25 * u)), shade: false);
			return;
		case CursorRole.Person:
			Solid(c, MacArrow(u));
			Solid(c, Union(Disc(23.0 * u, 16.0 * u, 2.5 * u), Shape(u, 0.6, (18.9, 24.6), (18.9, 22.6), (20.6, 20.4), (25.4, 20.4), (27.1, 22.6), (27.1, 24.6))), shade: false);
			return;
		case CursorRole.AppStarting:
			Solid(c, MacArrow(u));
			Wheel(c, 23.2 * u, 20.8 * u, 5.4 * u, frame);
			return;
		case CursorRole.Wait:
			Wheel(c, 16.0 * u, 16.0 * u, 9.0 * u, frame);
			return;
		case CursorRole.Hand:
			MacHand(c);
			return;
		case CursorRole.IBeam:
		{
			double w = Math.Max(1.0, Math.Round(1.35 * u, MidpointRounding.AwayFromZero)), x = Mid(16.0 * u, w), h = 7.6 * u, y = 16.0 * u;
			// a stem that opens in two small curves at each end
			Solid(c, Union(Capsule(x, y - h + 1.4 * u, x, y + h - 1.4 * u, w), Arc(x - 2.7 * u, y - h + 1.4 * u, 2.7 * u, w, 270.0, 90.0), Arc(x + 2.7 * u, y - h + 1.4 * u, 2.7 * u, w, 180.0, 90.0), Arc(x - 2.7 * u, y + h - 1.4 * u, 2.7 * u, w, 0.0, 90.0), Arc(x + 2.7 * u, y + h - 1.4 * u, 2.7 * u, w, 90.0, 90.0)), shade: false);
			return;
		}
		case CursorRole.Crosshair:
		{
			double w = Math.Max(1.0, Math.Round(1.35 * u, MidpointRounding.AwayFromZero)), m = Mid(16.0 * u, w);
			Solid(c, Union(Capsule(m, m - 8.5 * u, m, m + 8.5 * u, w), Capsule(m - 8.5 * u, m, m + 8.5 * u, m, w)), shade: false);
			return;
		}
		case CursorRole.SizeNS:
			Solid(c, TwoHeads(u, 0.0, 1.0));
			return;
		case CursorRole.SizeWE:
			Solid(c, TwoHeads(u, 1.0, 0.0));
			return;
		case CursorRole.SizeNWSE:
			Solid(c, TwoHeads(u, 0.7071067811865476, 0.7071067811865476));
			return;
		case CursorRole.SizeNESW:
			Solid(c, TwoHeads(u, 0.7071067811865476, -0.7071067811865476));
			return;
		case CursorRole.SizeAll:
			Solid(c, Union(TwoHeads(u, 0.0, 1.0, 10.6, 3.5), TwoHeads(u, 1.0, 0.0, 10.6, 3.5)));
			return;
		case CursorRole.No:
		{
			double k = 0.7071067811865476 * 6.6 * u, m = 16.0 * u;
			Solid(c, Union(Annulus(m, m, 5.8 * u, 8.1 * u), Capsule(m - k, m - k, m + k, m + k, 2.3 * u)));
			return;
		}
		case CursorRole.UpArrow:
			Solid(c, Shape(u, 0.35, (16.0, 4.6), (22.0, 12.2), (18.0, 12.2), (18.0, 25.4), (14.0, 25.4), (14.0, 12.2), (10.0, 12.2)));
			return;
		case CursorRole.NWPen:
		{
			// a pen lying towards the upper left, its nib on the point
			Sdf pen = Shape(u, 0.4, (5.6, 5.6), (11.4, 7.6), (25.6, 21.8), (21.8, 25.6), (7.6, 11.4));
			Solid(c, pen);
			c.Paint(Capsule(11.6 * u, 8.2 * u, 8.2 * u, 11.6 * u, 0.9 * u), White, 0.95);
			return;
		}
		case CursorRole.Pin:
		{
			double x = 16.0 * u, y = 12.0 * u, r = 7.2 * u;
			double tip = 26.8 * u, a = Math.Acos(r / (tip - y)), b = Math.PI / 2.0;
			Sdf cone = Polygon(new (double, double)[4] { (x, tip), (x + r * Math.Cos(b + a), y + r * Math.Sin(b + a)), (x, y - 0.5 * r), (x + r * Math.Cos(b - a), y + r * Math.Sin(b - a)) }, 0.0);
			Solid(c, Union(Disc(x, y, r), cone));
			c.Paint(Disc(x, y, 2.7 * u), White, 1.0);
			return;
		}
		}
	}

	// A line of an odd number of pixels has its middle on the middle of one.
	private static double Mid(double at, double w) => Math.Floor(at) + ((int)w % 2 == 1 ? 0.5 : 0.0);

	private static Sdf MacArrow(double u)
	{
		(double, double) P(double x, double y) => (TipX + 0.45 + x, TipY + 0.95 + y);
		return Shape(u, 0.3, P(0.0, 0.0), P(0.0, 14.6), P(3.35, 11.45), P(5.55, 16.6), P(8.05, 15.55), P(5.85, 10.45), P(10.45, 10.45));
	}

	private static Sdf TwoHeads(double u, double dx, double dy, double reach = 10.4, double half = 4.2)
	{
		double length = half + 0.5, px = -dy, py = dx, thick = half * 0.27;
		(double, double) P(double along, double across) => (16.0 + dx * along + px * across, 16.0 + dy * along + py * across);
		return Shape(u, 0.3, P(reach, 0.0), P(reach - length, half), P(reach - length, thick), P(length - reach, thick), P(length - reach, half), P(-reach, 0.0), P(length - reach, -half), P(length - reach, -thick), P(reach - length, -thick), P(reach - length, -half));
	}

	private static void MacHand(Canvas c)
	{
		double u = c.U;
		Sdf Finger(double x, double top, double bottom, double w) => Capsule(x * u, (top + w / 2.0) * u, x * u, bottom * u, w * u);
		Sdf hand = Union(
			Finger(13.0, 5.6, 18.0, 3.5),
			Finger(16.5, 11.6, 19.0, 3.7),
			Finger(20.0, 12.5, 19.0, 3.6),
			Finger(23.2, 13.8, 20.0, 3.2),
			Capsule(8.3 * u, 16.7 * u, 12.6 * u, 21.6 * u, 3.5 * u),
			Shape(u, 1.4, (12.7, 17.4), (23.4, 17.4), (23.4, 21.0), (21.6, 24.0), (21.6, 25.4), (14.6, 25.4), (14.6, 24.0), (11.8, 20.6)));
		Shade(c, Grow(hand, 1.1 * u));
		c.Paint(Grow(hand, Math.Max(1.0, 1.15 * u)), Black, 1.0);
		c.Paint(hand, White, 1.0);
		double line = Math.Max(0.9, 0.95 * u);
		c.Paint(Union(Capsule(14.75 * u, 14.2 * u, 14.75 * u, 17.6 * u, line), Capsule(18.3 * u, 14.9 * u, 18.3 * u, 18.0 * u, line), Capsule(21.75 * u, 15.6 * u, 21.75 * u, 18.4 * u, line)), Black, 1.0);
	}

	// Black, a white edge around it, a soft shade under both.
	private static void Solid(Canvas c, Sdf s, bool shade = true)
	{
		double edge = Math.Max(1.0, Edge * c.U);
		Sdf outside = Grow(s, edge);
		if (shade)
		{
			Shade(c, outside);
		}
		else
		{
			// thin signs get a hairline instead, so they stay findable on white
			c.Paint(Grow(outside, 0.5 * c.U), 0x000000u, 0.16);
		}
		c.Paint(outside, White, 1.0);
		c.Paint(s, Black, 1.0);
	}

	private static void Shade(Canvas c, Sdf s)
	{
		double u = c.U;
		c.PaintCoverage(delegate(double x, double y)
		{
			double d = s(x, y - 0.9 * u);
			return 0.34 * (1.0 - SmoothStep(-0.6 * u, 2.3 * u, d));
		}, 0x000000u);
	}

	private static readonly (double R, double G, double B)[] Colours = new (double, double, double)[6]
	{
		(0.93, 0.26, 0.21), (0.98, 0.62, 0.13), (0.96, 0.84, 0.20), (0.33, 0.75, 0.31), (0.20, 0.52, 0.92), (0.62, 0.30, 0.80)
	};

	// A ball of six colours whose blades bend towards the rim, turning once in a run of frames.
	private static void Wheel(Canvas c, double cx, double cy, double r, int frame)
	{
		Shade(c, Disc(cx, cy, r));
		double turn = 2.0 * Math.PI * frame / AnimFrames;
		c.PaintPremultiplied(delegate(double x, double y, out double pr, out double pg, out double pb, out double pa)
		{
			double dx = x - cx, dy = y - cy, d = Math.Sqrt(dx * dx + dy * dy);
			pa = Cov(d - r);
			double at = Mod(Math.Atan2(dy, dx) - turn + 0.9 * d / r, 2.0 * Math.PI) / (2.0 * Math.PI) * 6.0;
			int i = (int)at % 6;
			// the seam between two colours is as wide as a pixel is there
			double wide = Math.Min(0.5, 3.0 / Math.PI / Math.Max(1.0, d)), part = at - Math.Floor(at), mix = part > 1.0 - wide ? (part - 1.0 + wide) / wide : 0.0;
			(double r0, double g0, double b0) = Colours[i];
			(double r1, double g1, double b1) = Colours[(i + 1) % 6];
			double light = 0.20 * SmoothStep(0.2, -1.0, dy / r) - 0.14 * SmoothStep(0.55, 1.0, d / r);
			double Tone(double a, double b)
			{
				double v = a + (b - a) * mix;
				return Math.Clamp(light > 0.0 ? v + (1.0 - v) * light : v * (1.0 + light), 0.0, 1.0);
			}
			pr = Tone(r0, r1) * pa;
			pg = Tone(g0, g1) * pa;
			pb = Tone(b0, b1) * pa;
		});
	}

	// Exact distance to any simple polygon on the 32-unit grid, grown by round so its corners are round.
	private static Sdf Shape(double u, double round, params (double X, double Y)[] points)
	{
		int n = points.Length;
		(double X, double Y)[] p = new (double, double)[n];
		for (int i = 0; i < n; i++)
		{
			p[i] = (points[i].X * u, points[i].Y * u);
		}
		double r = round * u;
		return delegate(double x, double y)
		{
			double least = double.PositiveInfinity;
			bool inside = false;
			for (int i = 0, j = n - 1; i < n; j = i++)
			{
				double ex = p[j].X - p[i].X, ey = p[j].Y - p[i].Y, wx = x - p[i].X, wy = y - p[i].Y;
				double t = Math.Clamp((wx * ex + wy * ey) / (ex * ex + ey * ey), 0.0, 1.0);
				double qx = wx - ex * t, qy = wy - ey * t;
				least = Math.Min(least, qx * qx + qy * qy);
				if (p[i].Y > y != p[j].Y > y && x < (p[j].X - p[i].X) * (y - p[i].Y) / (p[j].Y - p[i].Y) + p[i].X)
				{
					inside = !inside;
				}
			}
			return (inside ? -Math.Sqrt(least) : Math.Sqrt(least)) - r;
		};
	}
}
