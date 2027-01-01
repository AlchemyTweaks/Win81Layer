#nullable enable

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Win81Layer;

internal enum CalcMode { Basic, Science, Programmer, Convert }

// Where everything lies for one size of the window. One number decides it all, the height of a key: the largest one is taken with
// which the keys, their gaps and what stands above them fit, in whole pixels, so that all keys are equal and all lines sharp.
internal sealed class CalcPlan
{
	internal readonly record struct Wish(CalcMode Mode, StyleKind Kind, double W, double H, double Dpi, bool Past, bool Full, int Bits);

	internal Rect Bar = Rect.Empty, Typed = Rect.Empty, Figure = Rect.Empty, Frame = Rect.Empty, Memory = Rect.Empty, Left = Rect.Empty, Right = Rect.Empty, Past = Rect.Empty;

	internal Rect Forms = Rect.Empty, Bits = Rect.Empty, Widths = Rect.Empty, Signs = Rect.Empty;

	internal Rect Kind = Rect.Empty, Kinds = Rect.Empty, From = Rect.Empty, To = Rect.Empty, Swap = Rect.Empty, Ratio = Rect.Empty, Pick = Rect.Empty;

	internal double KeyW, KeyH, Gap, Edge, MemoryH, FormH;

	internal int BitRows = 2;

	internal bool TwoLines;   // the binary form on two lines

	internal const double PastWide = 236.0;

	private static bool Mac(StyleKind k) => k == StyleKind.Mac;

	internal static int ColumnsOf(CalcMode m) => m switch { CalcMode.Science => 8, CalcMode.Programmer => 7, _ => 4 };

	internal static double GapOf(StyleKind k, double u, double dpi)
	{
		double g = k switch { StyleKind.Mac => Math.Clamp(u * 0.156, 5.0, 18.0), StyleKind.Windows7 => u < 60.0 ? 5.0 : u < 74.0 ? 6.0 : 8.0, _ => u < 64.0 ? 4.0 : u < 80.0 ? 5.0 : 6.0 };
		return Math.Max(1.0, Math.Round(g * dpi)) / dpi;
	}

	private static double EdgeOf(StyleKind k, double w) => Mac(k) ? w < 290.0 ? 10.0 : w < 900.0 ? 14.0 : 20.0 : k == StyleKind.Windows11 ? w < 900.0 ? 8.0 : 16.0 : w < 900.0 ? 10.0 : 20.0;

	internal static double BarsOf(StyleKind k) => k switch { StyleKind.Mac => 52.0, StyleKind.Windows11 => 48.0, StyleKind.Windows81 => 66.0, _ => 64.0 };

	// The window as it is when nobody has changed its size (without the history), and the smallest one.
	internal static Size Usual(StyleKind k, CalcMode m)
	{
		double u = m switch { CalcMode.Programmer => Mac(k) ? 52.0 : 42.0, CalcMode.Convert => Mac(k) ? 64.0 : 48.0, _ => k switch { StyleKind.Mac => 64.0, StyleKind.Windows11 => 54.0, _ => 48.0 } };
		double w = Mac(k) ? u : m == CalcMode.Programmer ? 62.0 : k == StyleKind.Windows11 && m != CalcMode.Science ? 82.0 : 74.0, g = GapOf(k, u, 1.0), pad = ColumnsOf(m) * (w + g) - g;
		CalcPlan p = new CalcPlan();
		return new Size(pad + 2.0 * EdgeOf(k, 400.0), BarsOf(k) + p.Lay(new Wish(m, k, 400.0, 0.0, 1.0, false, false, 64), u, pad, g, true, 0.0, 0.0, 0.0, null) + EdgeOf(k, 400.0));
	}

	internal static Size Least(CalcMode m) => m switch { CalcMode.Science => new Size(404.0, 360.0), CalcMode.Programmer => new Size(384.0, 556.0), CalcMode.Convert => new Size(252.0, 456.0), _ => new Size(232.0, 360.0) };

	internal static CalcPlan Make(in Wish q)
	{
		CalcPlan p = new CalcPlan();
		double dpi = q.Dpi, px = 1.0 / dpi, w = q.W, h = q.H, top = 0.0, left = 0.0, right = 0.0;
		double S(double x) => Math.Floor(x * dpi + 0.01) / dpi;
		double R(double x) => Math.Round(x * dpi) / dpi;
		bool mac = Mac(q.Kind), wide = w >= 900.0;
		double edge = p.Edge = R(EdgeOf(q.Kind, w));
		if (q.Full)
		{
			p.Bar = new Rect(24.0, 18.0, Math.Max(0.0, w - 48.0), 40.0);
			top = R(70.0);
		}
		if (q.Past)
		{
			right = wide ? R(Math.Clamp(w * 0.19, 250.0, 380.0)) : PastWide;
			p.Past = mac ? new Rect(w - right, top, Math.Max(0.0, right - edge), Math.Max(0.0, h - top - edge)) : new Rect(w - right, q.Full ? top : 0.0, right, Math.Max(0.0, h - (q.Full ? top : 0.0)));
		}
		if (q.Mode == CalcMode.Convert && wide && h > 480.0)
		{
			left = R(Math.Clamp(w * 0.14, 200.0, 260.0)) + (mac ? edge : 0.0);
			p.Kinds = mac ? new Rect(edge, top, left - edge, h - top - edge) : new Rect(0.0, q.Full ? top : 0.0, left, h - (q.Full ? top : 0.0));
		}
		double main = Math.Max(60.0, w - left - right);
		int columns = ColumnsOf(q.Mode);
		// the largest key that still looks like one, how much wider than high it may be, and from where on it is a capsule and no circle
		double screen = h * 0.103;
		(double most, double wider, double round) = q.Kind switch { StyleKind.Mac => (Math.Clamp(screen, 92.0, 132.0), 1.62, 1.20), StyleKind.Windows11 => (Math.Clamp(screen * 0.94, 84.0, 120.0), 1.95, 0.0), StyleKind.Windows81 => (Math.Clamp(screen * 0.94, 84.0, 120.0), 1.80, 0.0), _ => (Math.Clamp(screen * 0.80, 72.0, 104.0), 1.95, 0.0) };
		most = S(most);
		double room = S(h - top - edge), u = 0.0, kw = 0.0, g = 0.0;
		bool memory = true, atMost = false;
		foreach (bool with in new[] { true, false })
		{
			for (double t = most; t >= 22.0; t -= px)
			{
				double gap = GapOf(q.Kind, t, dpi), fit = S((main - 2.0 * edge - (columns - 1) * gap) / columns);
				if (fit < (mac ? t : t * 0.92))
				{
					continue;
				}
				double one = mac && fit < t * round ? t : Math.Min(fit, R(t * wider)), pad = columns * (one + gap) - gap;
				if (p.Lay(q, t, pad, gap, with, 0.0, 0.0, 0.0, null) > room)
				{
					continue;
				}
				// (the row of the memory goes when the keys would become small because of it)
				if (with ? t >= 44.0 : u == 0.0 || t > u * 1.06)
				{
					(u, kw, g, memory, atMost) = (t, one, gap, with, t >= most - px);
				}
				break;
			}
			if (u > 0.0)
			{
				break;
			}
		}
		if (u == 0.0)
		{
			(u, g, memory) = (R(22.0), GapOf(q.Kind, 22.0, dpi), false);
			kw = Math.Max(16.0, S((main - 2.0 * edge - (columns - 1) * g) / columns));
		}
		double all = columns * (kw + g) - g, need = p.Lay(q, u, all, g, memory, 0.0, 0.0, 0.0, null), free = Math.Max(0.0, room - need), grow = R(Math.Min(free * 0.6, u * 0.55));
		free -= grow;
		// what is left over: above the keys and the number while the keys could still grow, around it all when they cannot
		double y = top + (atMost ? S(free * 0.46) : S(free)), x = left + S((main - all) / 2.0);
		p.Lay(q, u, all, g, memory, x, y, grow, p);
		(p.KeyW, p.KeyH, p.Gap) = (kw, u, g);
		return p;
	}

	// From above to the foot of the keys; answers with how high it is. into: where the places are written, or null to only measure.
	private double Lay(in Wish q, double u, double pad, double g, bool memory, double x, double top, double grow, CalcPlan? into)
	{
		double dpi = q.Dpi, y = top;
		double R(double v) => Math.Round(v * dpi) / dpi;
		bool mac = Mac(q.Kind), seven = q.Kind == StyleKind.Windows7;
		double inside = seven ? 10.0 : 4.0, typed = R(Math.Clamp(u * 0.44, 24.0, 42.0)), figure = R(Math.Clamp(u * 0.88, 40.0, 104.0)), keys = R(5.0 * u + 4.0 * g);
		y += R(mac ? 2.0 : 8.0);
		switch (q.Mode)
		{
		case CalcMode.Programmer:
		{
			figure = R(Math.Clamp(u * 0.84, 38.0, 100.0));
			bool beside = pad >= 860.0;
			double part = beside ? R(pad * 0.47) : pad, form = R(Math.Clamp(u * 0.47, 22.0, 36.0));
			bool two = q.Bits == 64 && part < 590.0;
			double forms = 3.0 * form + (two ? R(form * 1.62) : form), from = y;
			int rows = pad >= 1000.0 ? 1 : pad >= 330.0 ? 2 : 4;
			double cell = R(Math.Clamp(u * 0.46, 18.0, 34.0)), bits = rows * (cell + 14.0) - 2.0, tall = R(mac || q.Kind == StyleKind.Windows11 ? 32.0 : 26.0);
			if (beside)
			{
				double high = Math.Max(typed + figure + grow, forms);
				if (into != null)
				{
					into.Typed = new Rect(x + part + 20.0, y + high - figure - grow - typed, pad - part - 20.0 - inside, typed);
					into.Figure = new Rect(x + part + 20.0, y + high - figure - grow, pad - part - 20.0 - inside, figure + grow);
					into.Forms = new Rect(x + (seven ? 6.0 : 0.0), y + high - forms, part, forms);
				}
				y += R(high + (seven ? 6.0 : 0.0));
			}
			else
			{
				if (into != null)
				{
					into.Typed = new Rect(x + inside, y, pad - 2.0 * inside, typed);
					into.Figure = new Rect(x + inside, y + typed, pad - 2.0 * inside, figure + grow);
					into.Forms = new Rect(x + (seven ? 4.0 : 0.0), y + typed + figure + grow + R(4.0), pad - (seven ? 8.0 : 0.0), forms);
				}
				y += R(4.0) + R(typed + figure + grow + forms + (seven ? 4.0 : 0.0));
			}
			if (into != null)
			{
				into.Frame = new Rect(x, from - 4.0, pad, y - from + 4.0);
				(into.FormH, into.TwoLines, into.BitRows) = (form, two, rows);
			}
			y += R(Math.Clamp(u * 0.16, 7.0, 16.0));
			if (into != null)
			{
				into.Bits = new Rect(x, y, pad, bits);
			}
			y += R(bits) + R(Math.Clamp(u * 0.13, 5.0, 14.0));
			if (into != null)
			{
				double one = Math.Min(R((pad - 8.0) / 2.0), 280.0);
				into.Widths = new Rect(x, y, one, tall);
				into.Signs = new Rect(x + pad - one, y, one, tall);
			}
			y += R(tall + Math.Max(g, 6.0));
			break;
		}
		case CalcMode.Convert:
		{
			bool kinds = into != null ? !into.Kinds.IsEmpty : q.W >= 900.0 && q.H > 480.0, beside = pad >= 560.0;
			double card = R(Math.Clamp(u * 1.28, 54.0, 128.0)), line = R(Math.Clamp(u * 0.42, 20.0, 32.0)), head = mac || q.Kind == StyleKind.Windows11 ? 32.0 : 26.0;
			double more = beside ? R(Math.Min(grow, u * 0.5)) : R(grow / 2.0);
			if (!kinds || !beside)
			{
				if (into != null)
				{
					into.Kind = kinds ? Rect.Empty : new Rect(x, y, Math.Min(pad - 44.0, 240.0), head);
					into.Swap = beside ? Rect.Empty : new Rect(x + pad - head, y, head, head);
				}
				y += R(head + 8.0);
			}
			if (beside)
			{
				double between = R(Math.Clamp(u * 0.62, 44.0, 64.0)), half = R((pad - between) / 2.0), round = R(Math.Min(44.0, between - 8.0));
				if (into != null)
				{
					into.From = new Rect(x, y, half, card + more);
					into.To = new Rect(x + pad - half, y, half, card + more);
					into.Swap = new Rect(x + R((pad - round) / 2.0), y + R((card + more - round) / 2.0), round, round);
				}
				y += R(card + (into != null ? more : 0.0));
			}
			else
			{
				if (into != null)
				{
					into.From = new Rect(x, y, pad, card + more);
					into.To = new Rect(x, y + card + more + 8.0, pad, card + more);
				}
				y += R(2.0 * card + 8.0 + (into != null ? 2.0 * more : 0.0));
			}
			if (into != null)
			{
				into.Ratio = new Rect(x + 4.0, y + 2.0, pad - 8.0, line);
				into.Pick = new Rect(x, y + 6.0, pad, line + keys + Math.Max(g, 6.0) - 4.0);
			}
			y += R(2.0 + line + Math.Max(g, 6.0) - 4.0);
			if (into != null && beside)
			{
				y += grow - more;
			}
			break;
		}
		default:
		{
			double row = R(Math.Clamp(u * 0.44, 26.0, 40.0));
			if (into != null)
			{
				into.Typed = new Rect(x + inside, y, pad - 2.0 * inside, typed);
				into.Figure = new Rect(x + inside, y + typed, pad - 2.0 * inside, figure + grow);
				into.Frame = new Rect(x, y - 4.0, pad, typed + figure + grow + 6.0);
			}
			y += R(typed + figure + (into != null ? grow : 0.0) + (seven ? 6.0 : 4.0));
			if (memory)
			{
				if (into != null)
				{
					double digits = R(4.0 * ((pad + g) / ColumnsOf(q.Mode)) - g);
					into.Memory = new Rect(x + pad - digits, y, digits, row);
					into.MemoryH = row;
				}
				y += row;
			}
			y += R(Math.Max(4.0, g * 0.6));
			break;
		}
		}
		if (into != null)
		{
			double one = (pad + g) / ColumnsOf(q.Mode), digits = R(4.0 * one - g);
			into.Right = new Rect(x + pad - digits, y, digits, keys);
			into.Left = ColumnsOf(q.Mode) > 4 ? new Rect(x, y, R((ColumnsOf(q.Mode) - 4) * one - g), keys) : Rect.Empty;
		}
		return y + keys - top;
	}
}

// What the parts of the calculator lie on. It asks the plan for the size it has, tells the parts about it, and puts each in its place.
internal sealed class CalcDesk : Panel
{
	private readonly CalcPaint _paint;

	private readonly List<(UIElement E, Func<CalcPlan, Rect> At)> _all = new List<(UIElement, Func<CalcPlan, Rect>)>();

	internal CalcPlan Plan { get; private set; } = new CalcPlan();

	internal Func<Size, double, CalcPlan> Planner = null!;

	internal Action<CalcPlan>? Planned;

	internal Brush? Light;   // from above, in full screen, where the window's own bar is not there to have it

	internal int QaPlans;

	internal CalcDesk(CalcPaint paint)
	{
		_paint = paint;
		SnapsToDevicePixels = true;
	}

	internal void Put(UIElement e, Func<CalcPlan, Rect> at, int above = 0)
	{
		_all.Add((e, at));
		if (above != 0)
		{
			SetZIndex(e, above);
		}
		Children.Add(e);
	}

	internal void Take(UIElement e)
	{
		_all.RemoveAll(x => ReferenceEquals(x.E, e));
		Children.Remove(e);
	}

	internal void Empty()
	{
		_all.Clear();
		Children.Clear();
	}

	// Another mode, the history came or went: a new plan for the same size.
	internal void Again()
	{
		InvalidateMeasure();
		InvalidateArrange();
		InvalidateVisual();
	}

	protected override Size MeasureOverride(Size room)
	{
		Size size = new Size(double.IsInfinity(room.Width) ? 320.0 : room.Width, double.IsInfinity(room.Height) ? 480.0 : room.Height);
		QaPlans++;
		CalcPlan p = Plan = Planner(size, VisualTreeHelper.GetDpi(this).PixelsPerDip);
		Planned?.Invoke(p);
		foreach ((UIElement e, Func<CalcPlan, Rect> at) in _all.ToArray())
		{
			Rect r = at(p);
			Visibility v = r.IsEmpty || r.Width < 1.0 || r.Height < 1.0 ? Visibility.Collapsed : Visibility.Visible;
			if (e.Visibility != v)
			{
				e.Visibility = v;
			}
			e.Measure(v == Visibility.Visible ? r.Size : default);
		}
		return size;
	}

	protected override Size ArrangeOverride(Size size)
	{
		foreach ((UIElement e, Func<CalcPlan, Rect> at) in _all)
		{
			Rect r = at(Plan);
			if (!r.IsEmpty)
			{
				e.Arrange(r);
			}
		}
		return size;
	}

	protected override void OnRender(DrawingContext dc)
	{
		Rect all = new Rect(RenderSize);
		dc.DrawRectangle(_paint.Ground, null, all);
		if (Light != null)
		{
			dc.DrawRectangle(Light, null, new Rect(0.0, 0.0, all.Width, Math.Min(all.Height, 110.0)));
		}
		if (_paint.Kind == StyleKind.Windows7 && !Plan.Frame.IsEmpty)
		{
			_paint.Box(dc, Plan.Frame, 3.0, _paint.Panel, _paint.PanelEdge);
		}
	}
}
