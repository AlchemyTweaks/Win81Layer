#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Win81Layer;

// The network, sound and notification symbols beside the clock as thin lines of one weight: Windows' own icon font, drawn
// on its own 16 pixel grid so the lines stay sharp. The Windows 8.1 pictures remain a setting (AppSettings.TraySymbols),
// and they are what the Classic look shows.
internal static partial class TraySymbols
{
	internal const string LineId = "Line";

	internal const string Win81Id = "Windows81";

	internal static readonly string[] Styles = { MacId, LineId, Win81Id };

	private static bool? _line;

	internal static bool Line => _line ??= Style(SettingsStore.FastSnapshot.TraySymbols) != Win81Id && (Mac || Family != null);

	// The bars call this before they lay out their tray, so a changed setting shows at once.
	internal static void Reload()
	{
		bool? was = _mac;
		_line = _mac = null;
		if (was is bool mac && mac != Mac)
		{
			ActionCenter.Renew();
		}
	}

	internal static string Style(string? setting)
	{
		return setting switch
		{
			LineId => LineId,
			MacId => MacId,
			Win81Id => Win81Id,
			_ => !Look.Premium ? Win81Id : ShellStyle.Mac ? MacId : LineId
		};
	}

	internal const double Behind = 0.32;

	private static readonly Dictionary<string, ImageSource> Cache = new Dictionary<string, ImageSource>(StringComparer.Ordinal);

	// The font comes with Windows 11; without it the pictures are used.
	private static readonly GlyphTypeface? Family = Load();

	private static GlyphTypeface? Load()
	{
		try
		{
			FontFamily f = new FontFamily("Segoe Fluent Icons");
			Typeface t = new Typeface(f, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
			return t.TryGetGlyphTypeface(out GlyphTypeface g) && g.CharacterToGlyphMap.ContainsKey(0xE839) && g.CharacterToGlyphMap.ContainsKey(0xE995) ? g : null;
		}
		catch
		{
			return null;
		}
	}

	// null: this state has no line symbol, the caller keeps its picture.
	internal static ImageSource? Network(NetState81 state, int px, bool day = false)
	{
		if (!Line)
		{
			return null;
		}
		NetworkIconState s = state.EffectiveIconState;
		bool error = s is NetworkIconState.NotConnected or NetworkIconState.CableUnplugged or NetworkIconState.NetworkError;
		bool warn = s is NetworkIconState.Limited or NetworkIconState.NoInternet or NetworkIconState.Unidentified or NetworkIconState.CaptivePortal or NetworkIconState.DataWarning;
		if (Mac && state.Kind == NetKind.Airplane)
		{
			return MacPlane(px, day);
		}
		if (Mac && (state.Kind is NetKind.Ethernet or NetKind.Wifi or NetKind.Offline))
		{
			return state.Kind == NetKind.Ethernet ? MacCable(error, warn, px, day) : MacWifi(state.Bars, error || state.Kind == NetKind.Offline, warn, px, day);
		}
		switch (state.Kind)
		{
			case NetKind.Ethernet:
				return Draw(px, day, error ? 0xEB55 : warn ? 0xEB56 : 0xE839);
			case NetKind.Wifi:
				if (error || warn)
				{
					return Draw(px, day, error ? 0xEB5E : 0xEB63);
				}
				return state.Bars switch
				{
					>= 4 => Draw(px, day, 0xE701),
					3 => Draw(px, day, 0xE874, 0xE701),
					2 => Draw(px, day, 0xE873, 0xE701),
					_ => Draw(px, day, 0xE872, 0xE701)
				};
			case NetKind.Airplane:
				return Draw(px, day, 0xE709);
			case NetKind.Offline:
				return Draw(px, day, 0xF384);
			default:
				return null;
		}
	}

	internal static ImageSource? Volume(int percent, bool muted, int px, bool day = false)
	{
		if (!Line)
		{
			return null;
		}
		if (Mac)
		{
			return MacSpeaker(percent <= 0 ? 0 : percent < 34 ? 1 : percent < 67 ? 2 : 3, muted, px, day);
		}
		return muted ? Draw(px, day, 0xE74F)
			: percent <= 0 ? Draw(px, day, 0xE992, 0xE995)
			: percent < 34 ? Draw(px, day, 0xE993, 0xE995)
			: percent < 67 ? Draw(px, day, 0xE994, 0xE995)
			: Draw(px, day, 0xE995);
	}

	// The sound goes to headphones.
	internal static ImageSource? Headphones(int px, bool day = false) => !Line ? null : Mac ? MacHeadphones(px, day) : Draw(px, day, 0xE7F6);

	internal static ImageSource? Notifications(int px, bool day = false) => Line ? Draw(px, day, 0xE91C) : null;

	// Two switches, one on and one off: the sign of a Mac's Control Center. Drawn here, the font has none like it.
	internal static ImageSource? Controls(int px, bool day = false)
	{
		if (!Line)
		{
			return null;
		}
		if (Mac)
		{
			return MacControls(px, day);
		}
		string key = px + ":controls:" + day;
		if (Cache.TryGetValue(key, out ImageSource? cached))
		{
			return cached;
		}
		Brush ink = day ? Daylight.Ink : Brushes.White;
		double u = px / 16.0, line = Math.Max(1.0, Math.Round(1.2 * u * 2.0) / 2.0), w = 14.0 * u, h = 6.0 * u, left = u, r = h / 2.0;
		Rect one = new Rect(left, u, w, h), two = new Rect(left, 9.0 * u, w, h);
		Pen pen = new Pen(ink, line);
		DrawingGroup g = new DrawingGroup();
		g.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0.0, 0.0, px, px))));
		// on: a full pill with the knob cut out of it at the right; off: an outline with a full knob at the left
		Geometry knob = new EllipseGeometry(new Point(one.Right - r, one.Top + r), r - line, r - line);
		g.Children.Add(new GeometryDrawing(ink, null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(one, r, r), knob)));
		Rect edge = new Rect(two.Left + line / 2.0, two.Top + line / 2.0, two.Width - line, two.Height - line);
		g.Children.Add(new GeometryDrawing(null, pen, new RectangleGeometry(edge, r - line / 2.0, r - line / 2.0)));
		g.Children.Add(new GeometryDrawing(ink, null, new EllipseGeometry(new Point(two.Left + r, two.Top + r), r - line * 0.5, r - line * 0.5)));
		DrawingImage image = new DrawingImage(g);
		image.Freeze();
		Cache[key] = image;
		return image;
	}

	// The font's em for a tray frame: always a multiple of 4, which is where its lines fall on whole pixels.
	internal static int Em(int px) => px switch
	{
		<= 16 => px,
		<= 20 => 16,
		<= 24 => 20,
		<= 32 => 24,
		<= 40 => 32,
		<= 48 => 40,
		_ => 48
	};

	// A picture of px by px device pixels: the symbol in the middle, on whole pixels; behind it, faint, the full symbol it is
	// a part of (the waves a lower volume or a weaker signal does not reach).
	private static ImageSource? Draw(int px, bool day, int symbol, int behind = 0)
	{
		string key = $"{px}:{symbol:X}:{behind:X}:{day}";
		if (Cache.TryGetValue(key, out ImageSource? cached))
		{
			return cached;
		}
		int em = Em(px);
		Geometry? front = Outline(symbol, em);
		if (front == null)
		{
			return null;
		}
		Brush ink = day ? Daylight.Ink : Brushes.White;
		int at = (px - em) / 2;
		DrawingGroup g = new DrawingGroup();
		g.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0.0, 0.0, px, px))));
		DrawingGroup lines = new DrawingGroup { Transform = new TranslateTransform(at, at) };
		if (behind != 0 && Outline(behind, em) is Geometry back)
		{
			DrawingGroup faint = new DrawingGroup { Opacity = Behind };
			faint.Children.Add(new GeometryDrawing(ink, null, back));
			lines.Children.Add(faint);
		}
		lines.Children.Add(new GeometryDrawing(ink, null, front));
		g.Children.Add(lines);
		DrawingImage image = new DrawingImage(g);
		image.Freeze();
		Cache[key] = image;
		return image;
	}

	private static Geometry? Outline(int symbol, int em)
	{
		try
		{
			if (Family == null || !Family.CharacterToGlyphMap.TryGetValue(symbol, out ushort glyph))
			{
				return null;
			}
			// (the em box from its top: the outline itself is measured from the baseline)
			Geometry g = Family.GetGlyphOutline(glyph, em, em).Clone();
			g.Transform = new TranslateTransform(0.0, Math.Round(Family.Baseline * em));
			g.Freeze();
			return g;
		}
		catch
		{
			return null;
		}
	}

	// QA (--looktest): every symbol exists in the font, sits inside its frame and has lines that are fully lit (a symbol
	// between two pixels would be grey all over).
	internal static (bool Ok, string Note) Qa(int px)
	{
		(bool? line, bool? mac) = (_line, _mac);
		try
		{
			(_line, _mac) = (Family != null, false);
			(bool thinOk, string thin) = QaOf(px);
			(_line, _mac) = (true, true);
			(bool fullOk, string full) = QaOf(px);
			return (thinOk && fullOk, thin + ", as on a Mac: " + full);
		}
		finally
		{
			(_line, _mac) = (line, mac);
		}
	}

	private static (bool Ok, string Note) QaOf(int px)
	{
		if (Family == null && !Mac)
		{
			return (true, "no line font on this PC, the pictures are used");
		}
		NetState81 Net(NetKind kind, int bars, NetworkIconState state) => new NetState81(kind, "", bars, true, state);
		(string Name, ImageSource? Image)[] all =
		{
			("ethernet", Network(Net(NetKind.Ethernet, 0, NetworkIconState.Connected), px)),
			("ethernet-off", Network(Net(NetKind.Ethernet, 0, NetworkIconState.CableUnplugged), px)),
			("ethernet-warn", Network(Net(NetKind.Ethernet, 0, NetworkIconState.NoInternet), px)),
			("wifi-1", Network(Net(NetKind.Wifi, 1, NetworkIconState.Connected), px)),
			("wifi-2", Network(Net(NetKind.Wifi, 2, NetworkIconState.Connected), px)),
			("wifi-3", Network(Net(NetKind.Wifi, 3, NetworkIconState.Connected), px)),
			("wifi-4", Network(Net(NetKind.Wifi, 4, NetworkIconState.Connected), px)),
			("wifi-warn", Network(Net(NetKind.Wifi, 4, NetworkIconState.NoInternet), px)),
			("airplane", Network(Net(NetKind.Airplane, 0, NetworkIconState.Airplane), px)),
			("offline", Network(Net(NetKind.Offline, 0, NetworkIconState.Offline), px)),
			("volume-off", Volume(50, true, px)),
			("volume-0", Volume(0, false, px)),
			("volume-1", Volume(20, false, px)),
			("volume-2", Volume(50, false, px)),
			("volume-3", Volume(100, false, px)),
			("notifications", Notifications(px)),
			("controls", Controls(px)),
			("battery", Mac ? Battery(60, false, false, px) : Notifications(px)),
			("battery-charging", Mac ? Battery(60, true, false, px) : Notifications(px)),
			("battery-low", Mac ? Battery(10, false, false, px) : Notifications(px))
		};
		List<string> bad = new List<string>();
		foreach ((string name, ImageSource? image) in all)
		{
			if (image is not DrawingImage { Drawing: DrawingGroup d } || image.Width != px || image.Height != px)
			{
				bad.Add(name + (image == null ? " missing" : $" {image.Width:0.##}x{image.Height:0.##}"));
				continue;
			}
			DrawingVisual v = new DrawingVisual();
			using (DrawingContext dc = v.RenderOpen())
			{
				dc.DrawImage(image, new Rect(0.0, 0.0, px, px));
			}
			System.Windows.Media.Imaging.RenderTargetBitmap rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(px, px, 96.0, 96.0, PixelFormats.Pbgra32);
			rtb.Render(v);
			byte[] bits = new byte[px * px * 4];
			rtb.CopyPixels(bits, px * 4, 0);
			int full = 0, some = 0;
			for (int i = 3; i < bits.Length; i += 4)
			{
				if (bits[i] >= 0xE0) full++;
				if (bits[i] >= 0x10) some++;
			}
			// (the waves of a weak signal are curves: only their dot is fully lit; a Mac's are faint where there is no signal)
			if (some < px || full < (name == "battery-low" || Mac && name.StartsWith("wifi", StringComparison.Ordinal) ? 0 : name.StartsWith("wifi", StringComparison.Ordinal) ? 4 : px / 2))
			{
				bad.Add($"{name} lit={full}/{some}");
			}
		}
		return (bad.Count == 0, bad.Count == 0 ? $"{all.Length} symbols at {px} px" : string.Join("; ", bad));
	}

	internal static ImageSource[] QaSheet(int px, bool mac)
	{
		(bool? line, bool? was) = (_line, _mac);
		(_line, _mac) = (mac || Family != null, mac);
		try { return Sheet(px).ToArray(); }
		finally { (_line, _mac) = (line, was); }
	}

	private static IEnumerable<ImageSource> Sheet(int px)
	{
		NetState81 Net(NetKind kind, int bars, NetworkIconState state) => new NetState81(kind, "", bars, true, state);
		return new[]
		{
			Network(Net(NetKind.Ethernet, 0, NetworkIconState.Connected), px), Network(Net(NetKind.Ethernet, 0, NetworkIconState.CableUnplugged), px),
			Network(Net(NetKind.Ethernet, 0, NetworkIconState.NoInternet), px), Network(Net(NetKind.Wifi, 4, NetworkIconState.NoInternet), px), Network(Net(NetKind.Wifi, 1, NetworkIconState.Connected), px),
			Network(Net(NetKind.Wifi, 2, NetworkIconState.Connected), px), Network(Net(NetKind.Wifi, 3, NetworkIconState.Connected), px),
			Network(Net(NetKind.Wifi, 4, NetworkIconState.Connected), px), Network(Net(NetKind.Airplane, 0, NetworkIconState.Airplane), px),
			Network(Net(NetKind.Offline, 0, NetworkIconState.Offline), px), Volume(50, true, px), Volume(0, false, px), Volume(20, false, px),
			Volume(50, false, px), Volume(100, false, px), Headphones(px), Notifications(px), Controls(px), Battery(100, false, false, px), Battery(55, false, false, px), Battery(55, true, false, px), Battery(12, false, false, px), Battery(40, false, true, px)
		}.Where(i => i != null)!;
	}
}
