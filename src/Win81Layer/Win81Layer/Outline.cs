#nullable enable

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace Win81Layer;

// The outline of the bars, panels and large cards of the macOS style (specification 2.4): the edge does not go over into the
// round corner at once, it begins to bend 1.53 radii before it and bends more and more, as a hand would draw it. Body, clip, rim,
// the hole in the shadow and the lens of the glass all take it from here; if one of them kept the plain arc, a thin line would
// show between them. Rows and buttons are too small for it and keep their arcs, and so does a side too short for two such corners.
internal static class Outline
{
	internal const double Reach = 1.53;

	// One corner at (0, 0) with a radius of 1, from the left edge over to the top: three curves, each of two handles and an end.
	// It touches the arc's own line at 45 degrees to within a hundredth of the radius.
	private static readonly Point[] Bend =
	{
		new Point(0.0, Reach),
		new Point(0.0, 1.0885), new Point(0.0, 0.8684), new Point(0.0749, 0.6315),
		new Point(0.1691, 0.3728), new Point(0.3728, 0.1691), new Point(0.6315, 0.0749),
		new Point(0.8684, 0.0), new Point(1.0885, 0.0), new Point(Reach, 0.0)
	};

	internal static bool Fits(double w, double h, double r) => r > 0.0 && Math.Min(w, h) >= 2.0 * Reach * r;

	// The whole outline, frozen. Too short a side: an arc, and at the end half a circle.
	internal static Geometry Of(Rect at, double r)
	{
		r = Math.Min(r, Math.Min(at.Width, at.Height) * 0.5);
		if (!Fits(at.Width, at.Height, r))
		{
			RectangleGeometry plain = new RectangleGeometry(at, Math.Max(0.0, r), Math.Max(0.0, r));
			plain.Freeze();
			return plain;
		}
		StreamGeometry g = new StreamGeometry();
		using (StreamGeometryContext c = g.Open())
		{
			Point[] p = new Point[9];
			for (int corner = 0; corner < 4; corner++)
			{
				// top left, top right, bottom right, bottom left: on the second and the fourth the curve runs the other way round
				bool right = corner is 1 or 2, low = corner >= 2, back = corner is 1 or 3;
				Point On(int i)
				{
					Point b = Bend[back ? Bend.Length - 1 - i : i];
					return new Point(right ? at.Right - b.X * r : at.X + b.X * r, low ? at.Bottom - b.Y * r : at.Y + b.Y * r);
				}
				if (corner == 0)
				{
					c.BeginFigure(On(0), true, true);
				}
				else
				{
					c.LineTo(On(0), true, true);
				}
				for (int i = 0; i < 9; i++)
				{
					p[i] = On(i + 1);
				}
				c.PolyBezierTo(p, true, true);
			}
		}
		g.Freeze();
		return g;
	}

	// How far every pixel near a corner (the one at the top left; the others are its mirror) is from the edge, inside more than
	// nothing and outside less, and the way from the edge to it. In device pixels.
	internal sealed class Corner
	{
		internal readonly int Size;

		internal readonly float[] Away, X, Y;

		internal Corner(double r, int size, bool bent)
		{
			Size = size;
			(Away, X, Y) = (new float[size * size], new float[size * size], new float[size * size]);
			List<Point> line = new List<Point> { new Point(0.0, size + r + 8.0) };
			if (bent)
			{
				for (int i = 0; i < 9; i += 3)
				{
					for (int k = i == 0 ? 0 : 1; k <= 8; k++)
					{
						double t = k / 8.0, s = 1.0 - t;
						Vector v = s * s * s * (Vector)Bend[i] + 3.0 * s * s * t * (Vector)Bend[i + 1] + 3.0 * s * t * t * (Vector)Bend[i + 2] + t * t * t * (Vector)Bend[i + 3];
						line.Add((Point)(v * r));
					}
				}
			}
			else
			{
				for (int k = 0; k <= 16 && r > 0.0; k++)
				{
					double a = Math.PI * 0.5 * k / 16.0;
					line.Add(new Point(r - r * Math.Cos(a), r - r * Math.Sin(a)));
				}
				if (r <= 0.0)
				{
					line.Add(default);
				}
			}
			line.Add(new Point(size + r + 8.0, 0.0));
			Point[] q = line.ToArray();
			for (int y = 0; y < size; y++)
			{
				for (int x = 0; x <= y; x++)
				{
					double px = x + 0.5, py = y + 0.5, least = double.MaxValue, nx = 0.0, ny = 0.0;
					bool inside = true;
					for (int i = 1; i < q.Length; i++)
					{
						double ax = q[i - 1].X, ay = q[i - 1].Y, dx = q[i].X - ax, dy = q[i].Y - ay;
						double t = Math.Clamp(((px - ax) * dx + (py - ay) * dy) / (dx * dx + dy * dy), 0.0, 1.0);
						double ox = px - ax - dx * t, oy = py - ay - dy * t, far = ox * ox + oy * oy;
						if (far < least)
						{
							(least, nx, ny) = (far, ox, oy);
							inside = dx * (py - ay) - dy * (px - ax) >= 0.0;
						}
					}
					least = Math.Sqrt(least);
					double way = least > 1e-6 ? (inside ? 1.0 : -1.0) / least : 0.0;
					int at = y * size + x, over = x * size + y;
					Away[at] = Away[over] = (float)(inside ? least : -least);
					(X[at], Y[at]) = ((float)(nx * way), (float)(ny * way));
					(Y[over], X[over]) = (X[at], Y[at]);
				}
			}
		}
	}

	private static readonly Dictionary<(int, int, bool), Corner> Made = new Dictionary<(int, int, bool), Corner>();

	// deep: how far in from the edge it is asked for. A handful of sizes exist at a time (a few thousand numbers each).
	internal static Corner CornerOf(double r, double deep, double w, double h)
	{
		r = Math.Min(r, Math.Min(w, h) * 0.5);
		bool bent = Fits(w, h, r);
		int size = Math.Max(1, Math.Min((int)Math.Ceiling(r * (bent ? Reach : 1.0) + deep) + 1, (int)Math.Min(w, h) / 2));
		(int, int, bool) key = ((int)Math.Round(r * 8.0), size, bent);
		lock (Made)
		{
			if (!Made.TryGetValue(key, out Corner? c))
			{
				if (Made.Count >= 12)
				{
					Made.Clear();
				}
				Made[key] = c = new Corner(r, size, bent);
			}
			return c;
		}
	}
}
