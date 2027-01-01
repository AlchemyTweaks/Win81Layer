#nullable enable

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// The light on the edge of a pane of glass, over what lies in it. It takes no clicks.
internal sealed class GlassRim : FrameworkElement
{
	private readonly bool _dark;

	private readonly double _round;

	internal GlassRim(bool dark, double round = 8.0)
	{
		(_dark, _round) = (dark, round);
		IsHitTestVisible = false;
		SnapsToDevicePixels = true;
	}

	protected override void OnRender(DrawingContext dc)
	{
		if (ActualWidth > 4.0 && ActualHeight > 4.0)
		{
			Look.GlassEdge(dc, new Rect(0.0, 0.0, ActualWidth, ActualHeight), _round, _dark);
		}
	}
}

// What closes a window from its preview over the bar, as each style has it: a Mac's red light, the cross of Windows 11, and the red
// one that Windows 8.1 and Windows 7 show only while the pointer is over that window.
internal sealed class PreviewClose : Button
{
	private readonly StyleKind _kind;

	private readonly bool _dark;

	private readonly Brush _ink;

	private bool _near;

	internal PreviewClose(StyleKind kind, bool dark, Brush ink)
	{
		(_kind, _dark, _ink) = (kind, dark, ink);
		OverridesDefaultStyle = true;
		Style = null;
		Focusable = false;
		MinWidth = MinHeight = 0.0;
		Width = kind == StyleKind.Mac ? WindowButtons.LightSize + 14.0 : 28.0;
		Height = kind == StyleKind.Mac ? 28.0 : 24.0;
		VerticalAlignment = VerticalAlignment.Center;
		Cursor = Cursors.Hand;
		System.Windows.Automation.AutomationProperties.SetName(this, "Close");
	}

	internal bool Near
	{
		set
		{
			_near = value;
			InvalidateVisual();
		}
	}

	protected override void OnMouseEnter(MouseEventArgs e)
	{
		base.OnMouseEnter(e);
		InvalidateVisual();
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		base.OnMouseLeave(e);
		InvalidateVisual();
	}

	private static Brush Of(byte a, byte r, byte g, byte b)
	{
		SolidColorBrush s = new SolidColorBrush(Color.FromArgb(a, r, g, b));
		s.Freeze();
		return s;
	}

	private static void Cross(DrawingContext dc, Point m, double half, Brush ink, double thick)
	{
		Pen p = new Pen(ink, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
		dc.DrawLine(p, new Point(m.X - half, m.Y - half), new Point(m.X + half, m.Y + half));
		dc.DrawLine(p, new Point(m.X + half, m.Y - half), new Point(m.X - half, m.Y + half));
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight;
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
		bool over = IsMouseOver;
		Point m = new Point(w / 2.0, h / 2.0);
		switch (_kind)
		{
		case StyleKind.Mac:
		{
			double light = WindowButtons.LightSize, r = light / 2.0 + (over ? 0.75 : 0.0);
			dc.DrawEllipse(!_near ? _dark ? Of(0x4C, 0xFF, 0xFF, 0xFF) : Of(0x30, 0, 0, 0) : IsPressed ? Of(0xFF, 0xC6, 0x4A, 0x44) : Of(0xFF, 0xFF, 0x5F, 0x57), null, m, r, r);
			if (_near)
			{
				Cross(dc, m, 2.4 * light / 12.0, Of(over ? (byte)0xB4 : (byte)0x80, 0x30, 0, 0), 1.2 * light / 12.0);
			}
			break;
		}
		case StyleKind.Windows11:
			if (over)
			{
				dc.DrawRoundedRectangle(IsPressed ? Of(0xFF, 0xA8, 0x25, 0x18) : Of(0xFF, 0xC4, 0x2B, 0x1C), null, new Rect(1.0, 1.0, w - 2.0, h - 2.0), 4.0, 4.0);
			}
			Cross(dc, m, 4.0, over ? Brushes.White : _ink, 1.0);
			break;
		case StyleKind.Windows81:
			if (_near)
			{
				dc.DrawRectangle(IsPressed ? Of(0xFF, 0x99, 0x3D, 0x3D) : over ? Of(0xFF, 0xE0, 0x43, 0x43) : Of(0xFF, 0xC7, 0x50, 0x50), null, new Rect(w - 24.0, m.Y - 9.0, 24.0, 18.0));
				Cross(dc, new Point(w - 12.0, m.Y), 3.5, Brushes.White, 1.5);
			}
			break;
		default:
			if (_near)
			{
				LinearGradientBrush red = new LinearGradientBrush { StartPoint = new Point(0.0, 0.0), EndPoint = new Point(0.0, 1.0) };
				(uint a, uint b, uint c, uint d) = IsPressed ? (0xC07A6CU, 0xA24A3AU, 0x8A2414U, 0xA6502EU) : over ? (0xF9B8A6U, 0xE8775FU, 0xD1311AU, 0xF07A45U) : (0xE8B0A4U, 0xD27968U, 0xBE4634U, 0xCC6A56U);
				red.GradientStops.Add(new GradientStop(Rgb(a), 0.0));
				red.GradientStops.Add(new GradientStop(Rgb(b), 0.46));
				red.GradientStops.Add(new GradientStop(Rgb(c), 0.5));
				red.GradientStops.Add(new GradientStop(Rgb(d), 1.0));
				red.Freeze();
				Rect at = new Rect(w - 24.5, m.Y - 8.5, 24.0, 17.0);
				dc.DrawRoundedRectangle(red, new Pen(Of(0xB0, 0x3A, 0x12, 0x0C), 1.0), at, 3.0, 3.0);
				dc.DrawRoundedRectangle(null, new Pen(Of(0x70, 0xFF, 0xFF, 0xFF), 1.0), new Rect(at.X + 1.0, at.Y + 1.0, at.Width - 2.0, at.Height - 2.0), 2.0, 2.0);
				Cross(dc, new Point(at.X + 12.0, m.Y), 3.2, Brushes.White, 1.9);
			}
			break;
		}

		static Color Rgb(uint c) => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);
	}
}
