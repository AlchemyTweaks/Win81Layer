#nullable enable

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace Win81Layer;

// The small pictures of the services and the tasks. The colour says how one stands, the shape whether Windows needs it: a shield is
// one that is asked about before it is touched.
internal static class SvcArt
{
	internal enum Mood { Off, Rest, Runs, Half, Bad }   // switched off, at rest, running, between two states or paused, failed

	private static readonly Dictionary<(string, StyleKind, bool), ImageSource> Made = new Dictionary<(string, StyleKind, bool), ImageSource>();

	private static Brush Solid(uint c)
	{
		SolidColorBrush b = new SolidColorBrush(Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c));
		b.Freeze();
		return b;
	}

	private static ImageSource Make(string what, FilesLook l, Action<DrawingContext> draw)
	{
		if (!Made.TryGetValue((what, l.Kind, l.Dark), out ImageSource? have))
		{
			DrawingGroup g = new DrawingGroup();
			using (DrawingContext dc = g.Open())
			{
				dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, 16.0, 16.0));
				draw(dc);
			}
			DrawingImage image = new DrawingImage(g);
			image.Freeze();
			Made[(what, l.Kind, l.Dark)] = have = image;
		}
		return have;
	}

	internal static Brush Tone(FilesLook l, Mood m) => m switch
	{
		Mood.Runs => Solid(l.Dark ? 0x5DB45Au : 0x3F9C3Bu),
		Mood.Half => Solid(l.Dark ? 0xE0A63Eu : 0xB87400u),
		Mood.Bad => Solid(l.Dark ? 0xDB6356u : 0xBE4335u),
		_ => l.Ink2
	};

	private const string Shield = "M8,1.6 L13.6,3.6 V7.6 C13.6,11 11.2,13.4 8,14.6 C4.8,13.4 2.4,11 2.4,7.6 V3.6 Z";

	internal static ImageSource State(FilesLook l, Mood m, bool needed) => Make("state" + (int)m + (needed ? "s" : ""), l, dc =>
	{
		Brush b = Tone(l, m);
		bool full = m is Mood.Runs or Mood.Bad or Mood.Half;
		Pen line = new Pen(b, 1.2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
		if (needed)
		{
			dc.DrawGeometry(full ? b : null, full ? null : line, Geometry.Parse(Shield));
		}
		else
		{
			double r = full ? 4.5 : 4.0;
			dc.DrawEllipse(full ? b : null, full ? null : line, new Point(8.0, 8.0), r, r);
		}
		if (m == Mood.Off)
		{
			dc.DrawLine(line, new Point(5.4, 10.6), new Point(10.6, 5.4));
		}
		else if (m == Mood.Bad)
		{
			Pen w = new Pen(Brushes.White, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
			dc.DrawLine(w, new Point(8.0, 5.6), new Point(8.0, 8.2));
			dc.DrawLine(w, new Point(8.0, 10.4), new Point(8.0, 10.4));
		}
	});

	// One of Windows' own signs as a picture for a row.
	internal static ImageSource Sign(FilesLook l, int sign) => Make("sign" + sign, l, dc =>
	{
		FormattedText t = new FormattedText(char.ConvertFromUtf32(sign), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, l.Signs, 14.0, l.SideInk, 1.0);
		dc.DrawText(t, new Point((16.0 - t.Width) / 2.0, (16.0 - t.Height) / 2.0));
	});
}
