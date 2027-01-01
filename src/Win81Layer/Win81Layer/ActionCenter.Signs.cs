#nullable enable

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Win81Layer;

// The signs of the panels in the Mac style: full shapes of one weight, like those on the bar (TraySymbols.Mac). Grid of 24, white,
// inked by the panel that shows them.
public partial class ActionCenter
{
	// null: the other styles' sign is the same there.
	private static FrameworkElement? MacSign(string id, double size)
	{
		if (!TraySymbols.Mac)
		{
			return null;
		}
		Canvas c = new Canvas { Width = 24.0, Height = 24.0, SnapsToDevicePixels = true };
		void fill(string data) => c.Children.Add(CreateFillPath(data));
		void stroke(string data, double thickness) => c.Children.Add(CreateStrokePath(data, thickness));
		void shape(Geometry g, double opacity = 1.0) => c.Children.Add(new Path { Data = g, Fill = Brushes.White, Opacity = opacity });
		switch (id)
		{
		case "bluetooth":
			stroke("M 9.5,2.6 L 15.6,8 L 11.2,12 L 15.6,16 L 9.5,21.4 L 9.5,2.6 M 9.5,12 L 5,7.7 M 9.5,12 L 5,16.3", 2.0);
			break;
		case "brightness":
			shape(new EllipseGeometry(new Point(12.0, 12.0), 4.6, 4.6));
			stroke("M 12,2.3 L 12,4.1 M 12,19.9 L 12,21.7 M 2.3,12 L 4.1,12 M 19.9,12 L 21.7,12 M 5.1,5.1 L 6.4,6.4 M 17.6,17.6 L 18.9,18.9 M 18.9,5.1 L 17.6,6.4 M 6.4,17.6 L 5.1,18.9", 2.0);
			break;
		case "notifications":
			fill("M 12,2.6 C 8.2,2.6 5.9,5.4 5.9,9.2 C 5.9,13.4 4.6,14.8 3.6,16 C 3.1,16.7 3.5,17.6 4.4,17.6 L 19.6,17.6 C 20.5,17.6 20.9,16.7 20.4,16 C 19.4,14.8 18.1,13.4 18.1,9.2 C 18.1,5.4 15.8,2.6 12,2.6 Z");
			fill("M 9.2,19.1 L 14.8,19.1 A 2.8,2.8 0 0 1 9.2,19.1 Z");
			break;
		case "theme":
			// half light, half dark
			c.Children.Add(new Path { Data = new EllipseGeometry(new Point(12.0, 12.0), 8.6, 8.6), Stroke = Brushes.White, StrokeThickness = 1.9 });
			fill("M 12,3.4 A 8.6,8.6 0 0 0 12,20.6 Z");
			break;
		case "project":
			// one screen upon another
			Geometry front = new RectangleGeometry(new Rect(8.2, 9.4, 13.2, 10.0), 2.4, 2.4);
			shape(TraySymbols.Cut(TraySymbols.Edge(new RectangleGeometry(new Rect(2.7, 4.2, 13.2, 10.0), 2.4, 2.4), 1.8), TraySymbols.Grown(front, 4.4)));
			shape(TraySymbols.Edge(front, 1.8));
			break;
		case "battery":
			Geometry body = new RectangleGeometry(new Rect(1.6, 6.6, 18.4, 10.8), 3.3, 3.3);
			shape(new CombinedGeometry(GeometryCombineMode.Union, body, Geometry.Parse("M 21.1,10 A 2.2,2.2 0 0 1 21.1,14 Z")), 0.36);
			shape(new CombinedGeometry(GeometryCombineMode.Intersect, body, new RectangleGeometry(new Rect(1.6, 6.6, 9.2, 10.8))));
			break;
		case "focus":
			fill("M 20.7,14.9 A 9.2,9.2 0 1 1 9.1,3.3 A 7.4,7.4 0 0 0 20.7,14.9 Z");
			break;
		case "nightlight":
			fill("M 6.9,16.4 A 5.1,5.1 0 0 1 17.1,16.4 Z");
			stroke("M 2.9,19.6 L 21.1,19.6 M 12,5.4 L 12,7.4 M 5,8.3 L 6.4,9.7 M 19,8.3 L 17.6,9.7 M 2.6,15.4 L 3.9,15.4 M 20.1,15.4 L 21.4,15.4", 1.9);
			break;
		default:
			return null;
		}
		return Framed(c, size);
	}

	private static FrameworkElement MacSpeaker(int waves, bool muted, double size)
	{
		(Geometry full, Geometry? faint) = TraySymbols.Speaker(waves, muted);
		Canvas c = new Canvas { Width = 18.0, Height = 18.0, SnapsToDevicePixels = true };
		foreach ((Geometry? g, double opacity) in new[] { (faint, TraySymbols.Behind), (full, 1.0) })
		{
			if (g != null)
			{
				Path p = new Path { Data = g, Fill = Brushes.White, Opacity = opacity };
				Canvas.SetLeft(p, -1.0);
				Canvas.SetTop(p, -1.0);
				c.Children.Add(p);
			}
		}
		return Framed(c, size);
	}

	private static Viewbox Framed(Canvas c, double size) => new Viewbox { Width = size, Height = size, Stretch = Stretch.Uniform, SnapsToDevicePixels = true, UseLayoutRounding = true, Child = c };
}
