#nullable enable

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Win81Layer;

// A Border whose rounded edge is one piece. WPF's own Border draws the edge line and the body side by side; around a corner
// both are half covered along the seam, the desktop shows through there, and a thin line breaks into dots. Here the body goes
// all the way out and the line is drawn on top of it. The classic look keeps WPF's drawing.
// With Glass set, the body is frosted glass (GlassBack): made from what is on the screen where the panel opens, each time
// it opens. The plain Background stays underneath as the colour of the glass and as what is shown when glass is off.
public class RimBorder : Border
{
	public static readonly DependencyProperty GlassProperty = DependencyProperty.Register("Glass", typeof(bool), typeof(RimBorder), new PropertyMetadata(false, OnGlass));

	public bool Glass
	{
		get => (bool)GetValue(GlassProperty);
		set => SetValue(GlassProperty, value);
	}

	private ImageSource? _glass;

	// The size the glass picture covers when it is more than this element (the bar's strip under an island), else empty.
	private Size _whole;

	private static void OnGlass(DependencyObject d, DependencyPropertyChangedEventArgs e)
	{
		if (Look.Premium && d is RimBorder b)
		{
			b.Loaded -= OnOpened;
			b.Unloaded -= OnClosed;
			if ((bool)e.NewValue)
			{
				b.Loaded += OnOpened;
				b.Unloaded += OnClosed;
			}
		}
	}

	// Loaded comes after the popup got its place and before its first frame, so the screen still shows what is behind it.
	private static void OnOpened(object sender, RoutedEventArgs e)
	{
		RimBorder b = (RimBorder)sender;
		if (!GlassBack.On || PresentationSource.FromVisual(b)?.CompositionTarget is not CompositionTarget target)
		{
			b.SetGlass(null, default);
			return;
		}
		Matrix m = target.TransformToDevice;
		Point at = b.PointToScreen(default);
		b.TakeGlass(new System.Drawing.Rectangle((int)Math.Round(at.X), (int)Math.Round(at.Y), (int)Math.Round(b.ActualWidth * m.M11), (int)Math.Round(b.ActualHeight * m.M22)));
	}

	private static void OnClosed(object sender, RoutedEventArgs e) => ((RimBorder)sender).SetGlass(null, default);

	// For the windows that stay alive between openings (Start, the Action Center): called just before they show, with the
	// panel's place in device pixels.
	internal void TakeGlass(System.Drawing.Rectangle place) => SetGlass(GlassBack.Behind(place, Background), default);

	internal void SetGlass(ImageSource? glass, Size whole)
	{
		if (!ReferenceEquals(_glass, glass) || _whole != whole)
		{
			_glass = glass;
			_whole = whole;
			InvalidateVisual();
		}
	}

	internal bool HasGlass => _glass != null;

	protected override void OnRender(DrawingContext dc)
	{
		Thickness t = BorderThickness;
		CornerRadius c = CornerRadius;
		double w = ActualWidth;
		double h = ActualHeight;
		bool even = t.Left == t.Top && t.Top == t.Right && t.Right == t.Bottom && c.TopLeft == c.TopRight && c.TopRight == c.BottomRight && c.BottomRight == c.BottomLeft;
		if (!Look.Premium || !even || (c.TopLeft <= 0.0 && _glass == null) || w <= 2.0 * t.Left || h <= 2.0 * t.Left)
		{
			base.OnRender(dc);
			return;
		}
		if (_glass == null && Glass && GlassBack.QaScreen != null)
		{
			_glass = GlassBack.Behind(new System.Drawing.Rectangle(0, 0, (int)w, (int)h), Background);
		}
		double r = Math.Min(c.TopLeft, Math.Min(w, h) * 0.5);
		if ((_glass != null ? GlassBrush(w, h) : Background) is Brush body)
		{
			dc.DrawRoundedRectangle(body, null, new Rect(0.0, 0.0, w, h), r, r);
		}
		if (t.Left > 0.0 && BorderBrush is Brush edge)
		{
			double half = t.Left * 0.5;
			Pen pen = new Pen(_glass != null && GlassBack.Tone(Background) is Color { R: < 0x80 } ? Look.GlassRim : edge, t.Left);
			if (pen.CanFreeze)
			{
				pen.Freeze();
			}
			double inner = Math.Max(0.0, r - half);
			dc.DrawRoundedRectangle(null, pen, new Rect(half, half, w - t.Left, h - t.Left), inner, inner);
		}
	}

	private Brush GlassBrush(double w, double h)
	{
		double px = _glass!.Width, py = _glass.Height;
		Rect view = new Rect(0.5, 0.5, Math.Max(0.5, px - 1.0), Math.Max(0.5, py - 1.0));
		if (_whole.Width > 0.0 && _whole.Height > 0.0 && Window.GetWindow(this) is Window window)
		{
			Point at = TranslatePoint(default, window);
			double kx = px / _whole.Width, ky = py / _whole.Height;
			view.Intersect(new Rect(Math.Max(0.0, at.X * kx), Math.Max(0.0, at.Y * ky), w * kx, h * ky));
			if (view.IsEmpty || view.Width <= 0.0 || view.Height <= 0.0)
			{
				return Background ?? Brushes.Transparent;
			}
		}
		ImageBrush b = new ImageBrush(_glass) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = view };
		b.Freeze();
		return b;
	}
}
