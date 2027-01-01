#nullable enable

using System;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// A small sign for each assistant, drawn by us in one colour: that of the words beside it, so it follows a menu's light, dark and
// pale rows by itself.
internal sealed class AskSign : FrameworkElement
{
	private readonly string _id;

	private readonly double _size;

	private readonly Brush? _ink;

	internal AskSign(string id, double size = 16.0, Brush? ink = null)
	{
		(_id, _size, _ink, Width, Height, IsHitTestVisible, SnapsToDevicePixels) = (id, size, ink, size, size, false, false);
		(HorizontalAlignment, VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
	}

	// The accent, light enough to be seen on a dark ground.
	internal static Brush Tone(FilesLook l)
	{
		if (l.Pal.HighContrast || l.Accent is not SolidColorBrush accent)
		{
			return l.Ink;
		}
		Brush b = l.Dark ? new SolidColorBrush(ColorMath.Lighten(accent.Color, 0.38)) : accent;
		b.Freeze();
		return b;
	}

	protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
	{
		base.OnPropertyChanged(e);
		if (e.Property == TextElement.ForegroundProperty)
		{
			InvalidateVisual();
		}
	}

	protected override void OnRender(DrawingContext dc)
	{
		dc.PushTransform(new ScaleTransform(_size / 16.0, _size / 16.0));
		Draw(dc, _id, _ink ?? TextElement.GetForeground(this));
		dc.Pop();
	}

	private static Pen Line(Brush ink, double wide)
	{
		Pen p = new Pen(ink, wide) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
		p.Freeze();
		return p;
	}

	private static Geometry Shape(string path)
	{
		Geometry g = Geometry.Parse(path);
		g.Freeze();
		return g;
	}

	private static readonly Geometry Star = Shape("M8,0.9 C8.5,4.9 11.1,7.5 15.1,8 C11.1,8.5 8.5,11.1 8,15.1 C7.5,11.1 4.9,8.5 0.9,8 C4.9,7.5 7.5,4.9 8,0.9 Z");

	private static readonly Geometry Book = Shape("M8,1 L8,15 M3.4,1.6 L8,5.9 L12.6,1.6 L12.6,5.9 M3.4,1.6 L3.4,5.9 M3.4,10.4 L1.7,10.4 L1.7,5.9 L14.3,5.9 L14.3,10.4 L12.6,10.4 M8,5.9 L3.4,10 L3.4,14.4 L8,10.2 L12.6,14.4 L12.6,10 Z");

	private static readonly Geometry Bands = Shape("M5.9,2.4 L9.6,2.4 C10.6,2.4 11.2,3 11.5,4 L12,5.7 C12.2,6.3 12.6,6.6 13.2,6.6 C14.6,6.6 15.2,7.5 14.8,8.9 L13.9,12 C13.5,13.1 12.7,13.6 11.6,13.6 L6.4,13.6 C5.4,13.6 4.8,13 4.5,12 L4,10.3 C3.8,9.7 3.4,9.4 2.8,9.4 C1.4,9.4 0.8,8.5 1.2,7.1 L2.1,4 C2.5,2.9 3.3,2.4 4.4,2.4 Z M6.3,10.2 L8.1,4.2 C8.4,3 9,2.4 9.9,2.4 M9.7,5.8 L7.9,11.8 C7.6,13 7,13.6 6.1,13.6");

	// On a board of 16 by 16.
	internal static void Draw(DrawingContext dc, string id, Brush ink)
	{
		switch (id)
		{
		case "claude":
			Pen ray = Line(ink, 1.45);
			for (int i = 0; i < 12; i++)
			{
				// (rays of two lengths: a burst, and not a wheel)
				double a = (i * 30.0 - 90.0) * Math.PI / 180.0, far = i % 2 == 0 ? 6.9 : 5.8;
				dc.DrawLine(ray, new Point(8.0 + 1.7 * Math.Cos(a), 8.0 + 1.7 * Math.Sin(a)), new Point(8.0 + far * Math.Cos(a), 8.0 + far * Math.Sin(a)));
			}
			break;
		case "chatgpt":
			Pen knot = Line(ink, 1.15);
			for (int i = 0; i < 3; i++)
			{
				dc.PushTransform(new RotateTransform(i * 60.0, 8.0, 8.0));
				dc.DrawRoundedRectangle(null, knot, new Rect(4.9, 1.2, 6.2, 13.6), 3.1, 3.1);
				dc.Pop();
			}
			break;
		case "gemini":
			dc.DrawGeometry(ink, null, Star);
			break;
		case "perplexity":
			dc.DrawGeometry(null, Line(ink, 1.1), Book);
			break;
		case "copilot":
			dc.DrawGeometry(null, Line(ink, 1.2), Bands);
			break;
		default:
			dc.DrawRoundedRectangle(null, Line(ink, 1.2), new Rect(1.6, 2.6, 12.8, 9.2), 3.0, 3.0);
			dc.DrawLine(Line(ink, 1.2), new Point(5.0, 11.8), new Point(5.0, 14.2));
			break;
		}
	}

	// For the window's picture in the list of windows.
	internal static ImageSource Picture(string id, int size, Brush ink)
	{
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			dc.PushTransform(new ScaleTransform(size / 16.0, size / 16.0));
			Draw(dc, id, ink);
			dc.Pop();
		}
		RenderTargetBitmap b = new RenderTargetBitmap(size, size, 96.0, 96.0, PixelFormats.Pbgra32);
		b.Render(v);
		b.Freeze();
		return b;
	}
}
