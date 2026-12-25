using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

#nullable enable annotations

namespace Win81Layer;

// A Border whose rounded edge is one piece. WPF's own Border draws the edge line and the body side by side; around a corner
// both are half covered along the seam, the desktop shows through there, and a thin line breaks into dots. Here the body goes
// all the way out and the line is drawn on top of it. The classic look keeps WPF's drawing.
public class RimBorder : Border
{
	protected override void OnRender(DrawingContext dc)
	{
		Thickness t = BorderThickness;
		CornerRadius c = CornerRadius;
		double w = ActualWidth;
		double h = ActualHeight;
		bool even = t.Left == t.Top && t.Top == t.Right && t.Right == t.Bottom && c.TopLeft == c.TopRight && c.TopRight == c.BottomRight && c.BottomRight == c.BottomLeft;
		if (!Look.Premium || !even || c.TopLeft <= 0.0 || w <= 2.0 * t.Left || h <= 2.0 * t.Left)
		{
			base.OnRender(dc);
			return;
		}
		double r = Math.Min(c.TopLeft, Math.Min(w, h) * 0.5);
		if (Background is Brush body)
		{
			dc.DrawRoundedRectangle(body, null, new Rect(0.0, 0.0, w, h), r, r);
		}
		if (t.Left > 0.0 && BorderBrush is Brush edge)
		{
			double half = t.Left * 0.5;
			Pen pen = new Pen(edge, t.Left);
			if (pen.CanFreeze)
			{
				pen.Freeze();
			}
			double inner = Math.Max(0.0, r - half);
			dc.DrawRoundedRectangle(null, pen, new Rect(half, half, w - t.Left, h - t.Left), inner, inner);
		}
	}
}
