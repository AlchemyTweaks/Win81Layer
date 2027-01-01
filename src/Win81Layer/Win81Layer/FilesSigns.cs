#nullable enable

using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace Win81Layer;

// The signs of the places at the side in the macOS style: drawn here, line by line, on a field of 18 by 18, in the manner of the
// ones a Mac has there. A sign is an outline and, where it needs one, a part that is filled.
internal static class FilesSigns
{
	internal const double Size = 18.0;

	private const string Box = "M3.5,3.5 H14.5 A2,2 0 0 1 16.5,5.5 V12.5 A2,2 0 0 1 14.5,14.5 H3.5 A2,2 0 0 1 1.5,12.5 V5.5 A2,2 0 0 1 3.5,3.5 Z ";

	private const string Disc = "M9,1.5 A7.5,7.5 0 0 1 9,16.5 A7.5,7.5 0 0 1 9,1.5 Z ";

	private const string Drive = "M3.5,9.5 H14.5 A2,2 0 0 1 16.5,11.5 V12.5 A2,2 0 0 1 14.5,14.5 H3.5 A2,2 0 0 1 1.5,12.5 V11.5 A2,2 0 0 1 3.5,9.5 Z M1.9,10.3 L4.2,4.8 A2,2 0 0 1 6,3.5 H12 A2,2 0 0 1 13.8,4.8 L16.1,10.3 ";

	private static string Dot(double x, double y, double r) => Said($"M{x - r},{y} A{r},{r} 0 0 1 {x + r},{y} A{r},{r} 0 0 1 {x - r},{y} Z ");

	private static string Said(System.FormattableString s) => s.ToString(System.Globalization.CultureInfo.InvariantCulture);

	private static (string Line, string Fill) Of(string role) => role switch
	{
		"desktop" => (Box + "M1.5,6.5 H16.5", "M5.6,10.7 H12.4 A0.9,0.9 0 0 1 12.4,12.5 H5.6 A0.9,0.9 0 0 1 5.6,10.7 Z"),
		"documents" => ("M5.5,1.5 H9.8 L14.5,6.2 V14.5 A2,2 0 0 1 12.5,16.5 H5.5 A2,2 0 0 1 3.5,14.5 V3.5 A2,2 0 0 1 5.5,1.5 Z M9.5,1.8 V5 A1.5,1.5 0 0 0 11,6.5 H14.2", ""),
		"downloads" => (Disc + "M9,5 V12.2 M6,9.5 L9,12.5 L12,9.5", ""),
		"pictures" => (Box + "M1.8,12.7 L5.2,9.8 Q6,9.2 6.8,9.8 L9,11.8 L11.6,8.8 Q12.4,8 13.2,8.8 L16.2,11.8", Dot(5.7, 6.8, 1.3)),
		"music" => ("M8.9,13 V3.6", "M8.3,3 L13.1,1.8 A0.6,0.6 0 0 1 13.9,2.4 V4.8 A0.9,0.9 0 0 1 13.2,5.6 L8.3,6.8 Z M4.1,13.7 A2.8,2.2 0 0 1 9.55,13.1 A2.8,2.2 0 0 1 4.1,13.7 Z"),
		"videos" => (Box + "M4.5,3.5 V14.5 M13.5,3.5 V14.5 M1.5,7.2 H4.5 M1.5,10.8 H4.5 M13.5,7.2 H16.5 M13.5,10.8 H16.5 M4.5,9 H13.5", ""),
		"home" => ("M1.7,9 L8,3 A1.45,1.45 0 0 1 10,3 L16.3,9 M3.5,7.6 V13.5 A2,2 0 0 0 5.5,15.5 H12.5 A2,2 0 0 0 14.5,13.5 V7.6 M7.3,15.5 V11.3 A0.8,0.8 0 0 1 8.1,10.5 H9.9 A0.8,0.8 0 0 1 10.7,11.3 V15.5", ""),
		"computer" => ("M3.3,2.5 H14.7 A1.8,1.8 0 0 1 16.5,4.3 V10.7 A1.8,1.8 0 0 1 14.7,12.5 H3.3 A1.8,1.8 0 0 1 1.5,10.7 V4.3 A1.8,1.8 0 0 1 3.3,2.5 Z M1.5,9.8 H16.5 M7.4,12.5 L7,15.5 M10.6,12.5 L11,15.5 M5.4,15.5 H12.6", ""),
		"drive" or "drive-system" => (Drive, Dot(13.4, 12.0, 0.95)),
		"drive-usb" => ("M4,6.5 H14 A2.5,2.5 0 0 1 16.5,9 V10 A2.5,2.5 0 0 1 14,12.5 H4 A2.5,2.5 0 0 1 1.5,10 V9 A2.5,2.5 0 0 1 4,6.5 Z M9,3 V6.5 M7,15.5 H11 M9,12.5 V15.5", Dot(13.2, 9.5, 0.95)),
		"drive-cd" => (Disc + "M9,6.3 A2.7,2.7 0 0 1 9,11.7 A2.7,2.7 0 0 1 9,6.3 Z", Dot(9.0, 9.0, 0.8)),
		"network" or "drive-network" => (Disc + "M9,1.5 A3.6,7.5 0 0 1 9,16.5 A3.6,7.5 0 0 1 9,1.5 Z M1.5,9 H16.5 M2.6,5.4 H15.4 M2.6,12.6 H15.4", ""),
		"bin" or "bin-full" => ("M2.8,4.5 H15.2 M6.5,4.3 V3.5 A1.5,1.5 0 0 1 8,2 H10 A1.5,1.5 0 0 1 11.5,3.5 V4.3 M4.2,4.7 L4.9,14.6 A2,2 0 0 0 6.9,16.5 H11.1 A2,2 0 0 0 13.1,14.6 L13.8,4.7 M7.1,7.3 L7.35,13.4 M10.9,7.3 L10.65,13.4", ""),
		_ => ("M3.5,3.5 H6.2 A2,2 0 0 1 7.5,4 L8.3,4.7 A2,2 0 0 0 9.6,5.2 H14.5 A2,2 0 0 1 16.5,7.2 V12.8 A2,2 0 0 1 14.5,14.8 H3.5 A2,2 0 0 1 1.5,12.8 V5.5 A2,2 0 0 1 3.5,3.5 Z M1.6,7.9 H16.4", "")
	};

	private static readonly Dictionary<string, (Geometry Line, Geometry? Fill)> Made = new Dictionary<string, (Geometry, Geometry?)>();

	internal static Pen PenOf(Brush ink)
	{
		Pen p = new Pen(ink, 1.3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
		p.Freeze();
		return p;
	}

	internal static void Draw(DrawingContext dc, string? role, Point at, Brush ink, Pen pen)
	{
		string key = role ?? "folder";
		if (!Made.TryGetValue(key, out (Geometry Line, Geometry? Fill) sign))
		{
			(string line, string fill) = Of(key);
			Made[key] = sign = (Geometry.Parse(line), fill.Length > 0 ? Geometry.Parse(fill) : null);
		}
		dc.PushTransform(new TranslateTransform(at.X, at.Y));
		dc.DrawGeometry(null, pen, sign.Line);
		if (sign.Fill != null)
		{
			dc.DrawGeometry(ink, null, sign.Fill);
		}
		dc.Pop();
	}
}
