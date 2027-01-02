#nullable enable

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// A row of small pictures of arrangements; the place under the pointer is lit. Drawn in one element: the drag bar at the
// top edge, Win+Z and the foot of the window picker all use it.
internal sealed class SnapStrip : FrameworkElement
{
	internal const double CellW = 76.0, CellH = 48.0, Gap = 12.0, Inner = 3.0;

	internal IReadOnlyList<SnapPlaces.Place[]> Layouts { get; }

	internal Action<int, int>? Chosen;

	private readonly double _size;

	private readonly bool _tall;   // one under the other, for the sides of the screen

	private (int Layout, int Place) _hot = (-1, -1);

	private static readonly Brush Rest = Frozen(0x2E), RestNear = Frozen(0x46);

	internal SnapStrip(IReadOnlyList<SnapPlaces.Place[]> layouts, double size = 1.0, bool tall = false)
	{
		_tall = tall;
		Layouts = layouts;
		_size = size;
		Width = tall ? CellW * size : WidthOf(layouts.Count, size);
		Height = tall ? HeightOf(layouts.Count, size) : CellH * size;
		HorizontalAlignment = HorizontalAlignment.Center;
		SnapsToDevicePixels = true;
	}

	internal static double WidthOf(int count, double size) => count == 0 ? 0.0 : (count * CellW + (count - 1) * Gap) * size;

	internal static double HeightOf(int count, double size) => count == 0 ? 0.0 : (count * CellH + (count - 1) * Gap) * size;

	private static Brush Frozen(byte a)
	{
		SolidColorBrush b = new SolidColorBrush(Look.Wash(a));
		b.Freeze();
		return b;
	}

	internal (int Layout, int Place) Hot
	{
		get => _hot;
		set
		{
			if (_hot != value)
			{
				_hot = value;
				InvalidateVisual();
			}
		}
	}

	private Rect Cell(int layout, SnapPlaces.Place p)
	{
		double x = _tall ? 0.0 : layout * (CellW + Gap) * _size, y = _tall ? layout * (CellH + Gap) * _size : 0.0, w = CellW * _size, h = CellH * _size, g = Inner * _size / 2.0;
		return new Rect(new Point(x + w * p.X / 12.0 + (p.X > 0 ? g : 0.0), y + h * p.Y / 12.0 + (p.Y > 0 ? g : 0.0)),
			new Point(x + w * (p.X + p.W) / 12.0 - (p.X + p.W < 12 ? g : 0.0), y + h * (p.Y + p.H) / 12.0 - (p.Y + p.H < 12 ? g : 0.0)));
	}

	// The gaps belong to the nearest place, so nothing goes dark between two of them.
	// holds: the lit one stays lit until the pointer is clearly past its edge, so a hand that trembles on a border does not make the
	// large preview behind it come and go.
	internal (int Layout, int Place) HitAt(Point at, bool holds)
	{
		(int Layout, int Place) at1 = HitAt(at);
		if (!holds || at1 == _hot || _hot.Layout < 0 || _hot.Layout >= Layouts.Count || _hot.Place >= Layouts[_hot.Layout].Length)
		{
			return at1;
		}
		Rect r = Cell(_hot.Layout, Layouts[_hot.Layout][_hot.Place]);
		if (at1.Layout >= 0)
		{
			// (in the margin beside the pictures the nearest place counts, so how far out the pointer is does not)
			at = _tall ? new Point(Math.Clamp(at.X, 0.0, CellW * _size), at.Y) : new Point(at.X, Math.Clamp(at.Y, 0.0, CellH * _size));
		}
		double away = Math.Max(Math.Max(r.Left - at.X, at.X - r.Right), Math.Max(r.Top - at.Y, at.Y - r.Bottom));
		return away <= (at1.Layout < 0 ? Gap + 8.0 : at1.Layout != _hot.Layout ? Gap * _size / 2.0 + 3.0 : Inner * _size / 2.0 + 3.0) ? _hot : at1;
	}

	internal (int Layout, int Place) HitAt(Point at)
	{
		double cross = _tall ? at.X : at.Y, along = _tall ? at.Y : at.X, thick = (_tall ? CellW : CellH) * _size, step = _tall ? CellH : CellW;
		if (cross < -Gap || cross > thick + Gap)
		{
			return (-1, -1);
		}
		for (int i = 0; i < Layouts.Count; i++)
		{
			double from = i * (step + Gap) * _size;
			if (along < from - Gap * _size / 2.0 || along >= from + (step + Gap / 2.0) * _size)
			{
				continue;
			}
			double u = Math.Clamp((at.X - (_tall ? 0.0 : from)) / (CellW * _size), 0.0, 0.999) * 12.0, v = Math.Clamp((at.Y - (_tall ? from : 0.0)) / (CellH * _size), 0.0, 0.999) * 12.0;
			for (int k = 0; k < Layouts[i].Length; k++)
			{
				SnapPlaces.Place p = Layouts[i][k];
				if (u >= p.X && u < p.X + p.W && v >= p.Y && v < p.Y + p.H)
				{
					return (i, k);
				}
			}
		}
		return (-1, -1);
	}

	internal Point CentreOf(int layout, int place)
	{
		Rect r = Cell(layout, Layouts[layout][place]);
		return new Point(r.X + r.Width / 2.0, r.Y + r.Height / 2.0);
	}

	// The arrow keys: every place in reading order.
	internal void Step(int by)
	{
		List<(int, int)> all = new List<(int, int)>();
		for (int i = 0; i < Layouts.Count; i++)
		{
			for (int k = 0; k < Layouts[i].Length; k++)
			{
				all.Add((i, k));
			}
		}
		int at = all.IndexOf(_hot);
		Hot = all[at < 0 ? 0 : (at + by + all.Count) % all.Count];
	}

	protected override void OnRender(DrawingContext dc)
	{
		dc.DrawRectangle(Look.HitOnly, null, new Rect(0.0, 0.0, Width, Height));
		Color accent = ColorMath.Lighten(StartAccent.Color(), 0.12);
		Brush lit = new SolidColorBrush(accent);
		lit.Freeze();
		double round = Look.Premium ? 4.0 * _size : 0.0;
		for (int i = 0; i < Layouts.Count; i++)
		{
			for (int k = 0; k < Layouts[i].Length; k++)
			{
				dc.DrawRoundedRectangle(_hot == (i, k) ? lit : _hot.Layout == i ? RestNear : Rest, null, Cell(i, Layouts[i][k]), round, round);
			}
		}
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		if (Chosen != null)
		{
			Hot = HitAt(e.GetPosition(this));
		}
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		if (Chosen != null)
		{
			Hot = (-1, -1);
		}
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		(int l, int p) = HitAt(e.GetPosition(this));
		if (l >= 0 && Chosen != null)
		{
			e.Handled = true;
			Chosen(l, p);
		}
	}
}
