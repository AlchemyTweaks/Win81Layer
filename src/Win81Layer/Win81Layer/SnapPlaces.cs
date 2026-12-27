#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Rectangle = System.Drawing.Rectangle;

namespace Win81Layer;

// The arrangements a screen can be divided into. A place is a part of the working area in twelfths, so neighbours share
// their edge exactly whatever the size of the screen.
internal static class SnapPlaces
{
	internal readonly record struct Place(int X, int Y, int W, int H);

	internal static readonly Place LeftHalf = new Place(0, 0, 6, 12), RightHalf = new Place(6, 0, 6, 12);

	private static readonly Place[][] Wide =
	{
		new[] { LeftHalf, RightHalf },
		new[] { new Place(0, 0, 8, 12), new Place(8, 0, 4, 12) },
		new[] { new Place(0, 0, 4, 12), new Place(4, 0, 4, 12), new Place(8, 0, 4, 12) },
		new[] { LeftHalf, new Place(6, 0, 6, 6), new Place(6, 6, 6, 6) },
		new[] { new Place(0, 0, 6, 6), new Place(6, 0, 6, 6), new Place(0, 6, 6, 6), new Place(6, 6, 6, 6) }
	};

	private static readonly Place[] CentreWide = { new Place(0, 0, 3, 12), new Place(3, 0, 6, 12), new Place(9, 0, 3, 12) };

	// Thirds only where a third is still a usable window; a standing screen gets the same ones, turned.
	internal static List<Place[]> For(Rectangle area, double scale)
	{
		double w = area.Width / scale, h = area.Height / scale;
		if (h > w)
		{
			return Wide.Where((_, i) => i != 2 || h >= 1500.0).Select(l => l.Select(p => new Place(p.Y, p.X, p.H, p.W)).ToArray()).ToList();
		}
		List<Place[]> list = Wide.Where((_, i) => i != 2 || w >= 1500.0).ToList();
		if (w / h >= 2.1)
		{
			list.Insert(Math.Min(3, list.Count), CentreWide);
		}
		return list;
	}

	internal static Rectangle On(Rectangle area, Place p)
	{
		int X(int t) => area.Left + (int)Math.Round(area.Width * t / 12.0);
		int Y(int t) => area.Top + (int)Math.Round(area.Height * t / 12.0);
		return Rectangle.FromLTRB(X(p.X), Y(p.Y), X(p.X + p.W), Y(p.Y + p.H));
	}

	// The arrangement a window that Windows itself put against an edge or a corner has begun, and which place it holds.
	internal static (Place[] Layout, int Index)? Begun(Rectangle window, Rectangle area)
	{
		const int near = 12;
		bool At(Place p)
		{
			Rectangle r = On(area, p);
			return Math.Abs(r.Left - window.Left) <= near && Math.Abs(r.Top - window.Top) <= near && Math.Abs(r.Right - window.Right) <= near && Math.Abs(r.Bottom - window.Bottom) <= near;
		}
		foreach (Place[] l in new[] { Wide[0], Wide[4] })
		{
			for (int i = 0; i < l.Length; i++)
			{
				if (!At(l[i]))
				{
					continue;
				}
				if (l.Length == 2)
				{
					return (l, i);
				}
				// a corner: the other corner of its side, then the whole other side
				int x = l[i].X, y = l[i].Y;
				return (new[] { l[i], new Place(x, 6 - y, 6, 6), new Place(6 - x, 0, 6, 12) }, 0);
			}
		}
		return null;
	}

	// The outer rectangle that puts the visible frame on the place: windows carry an invisible border left, right and below.
	internal static Rectangle Outer(Rectangle place, (int L, int T, int R, int B) rim)
	{
		return Rectangle.FromLTRB(place.Left - rim.L, place.Top - rim.T, place.Right + rim.R, place.Bottom + rim.B);
	}
}
