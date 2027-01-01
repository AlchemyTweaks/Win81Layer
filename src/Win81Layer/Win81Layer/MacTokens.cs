#nullable enable

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Win81Layer;

// The colours, letters, gaps, corners, glass, shadows and movements of the shell in one place. A surface asks once, each time
// it is opened or made, and keeps nothing for later:
//
//     MacSet t = MacTokens.Now;
//     card.Background = t.PanelBody;
//     card.BorderBrush = t.Rim;
//     card.CornerRadius = t.PanelCorner.Round;
//     title.Foreground = t.Ink;
//     t.TextTitle.On(title);
//
// What it gets is right for the style that is on, for light and dark Windows, Dark rest, a season, the user's own colours and
// high contrast: nothing of that has to be asked again. There are two sets. "27" is the new design of the macOS style, and no
// other style can get it. "Before" is what the shell looked like until now; every other style has it always, and the macOS
// style with "Design: before". t.New tells them apart where the way something is drawn differs and not a number. The sizes of
// "Before" are those of the style that is on. Its letters are not: today's places have about 25 sizes, so each keeps its own in
// the old branch and asks for letters only when t.New. The numbers of "27" are those of the design specification, part 2.
internal static class MacTokens
{
	internal const string NewId = "New", BeforeId = "Before";

	private readonly record struct Key(bool New, StyleKind Kind, bool Light, bool Dark, bool Rest, bool Contrast, Color Paper, Color Marked, string? OwnAccent, Color Accent);

	private sealed class Made
	{
		internal required Key For;

		internal MacSet? Set, Cards;   // (each made when it is first asked for)
	}

	private static volatile Made? _made;

	internal static MacSet Now
	{
		get
		{
			Made m = Read();
			return m.Set ??= m.For.New
				? MacSet.Of27(m.For.Light, m.For.Rest, m.For.Contrast, ColorThemes.Now, string.IsNullOrWhiteSpace(m.For.OwnAccent) ? null : StartAccent.FastColor())
				: MacSet.OfBefore(m.For.Light, m.For.Rest, m.For.Contrast);
		}
	}

	// For the cards that come by themselves over whatever is open (level, mode, switcher). Before, they were dark on light
	// Windows too.
	internal static MacSet Cards
	{
		get
		{
			Made m = Read();
			return m.For.New ? Now : m.Cards ??= MacSet.OfBefore(false, m.For.Rest, false);
		}
	}

	// The setting: new, unless the user went back.
	internal static bool IsNew(AppSettings s) => s.MacDesign != BeforeId && Look.Premium && ShellStyle.Now == StyleKind.Mac;

	internal static bool NewNow => IsNew(SettingsStore.Peek());

	// After the setting was changed: the bars and their panels turn at once, everything else asks when it opens.
	internal static void Follow() => TaskbarWindow.RaiseTaskbarColorChanged(invalidateWallpaper: false);

	// Made again only when one of these is another: a few comparisons, no work, and nothing to subscribe to.
	private static Made Read()
	{
		AppSettings s = SettingsStore.Peek();
		bool fresh = IsNew(s);
		bool contrast = SystemParameters.HighContrast;   // (one contrast theme can follow another: then only its colours tell)
		Key key = new Key(fresh, ShellStyle.Now, Daylight.On, ShellTheme.IsDark, DarkRest.Visuals, contrast, contrast ? SystemColors.WindowColor : default, contrast ? SystemColors.HighlightColor : default, s.StartAccentColor, fresh ? default : StartAccent.FastColor());
		Made? m = _made;
		if (m == null || m.For != key)
		{
			_made = m = new Made { For = key };
		}
		return m;
	}

	// The inner corner of something that stands a gap inside another: both have one centre, and it never falls under the least.
	internal static double Inner(double outer, double gap, double least) => outer <= 0.0 ? 0.0 : Math.Max(least, outer - gap);
}

internal sealed class MacSet
{
	// "27", and not what was before.
	internal bool New { get; private init; }

	// Dark signs on a light body.
	internal bool Light { get; private init; }

	internal bool Rest { get; private init; }

	// Windows' own colours: no glass, no shadow, and never a wash where a line or a fill is needed.
	internal bool Contrast { get; private init; }

	// ----- colours, all frozen

	internal SolidColorBrush Ground { get; private init; } = null!;    // under tabs, behind pages

	internal SolidColorBrush Window { get; private init; } = null!;    // windows, side panes, panels without glass

	internal SolidColorBrush Card { get; private init; } = null!;      // cards, menus without glass, a question

	internal SolidColorBrush Control { get; private init; } = null!;   // buttons, fields, the track of a switch that is off

	internal SolidColorBrush Raised { get; private init; } = null!;    // knobs at rest, what is being dragged

	internal SolidColorBrush Ink { get; private init; } = null!;

	internal SolidColorBrush Ink2 { get; private init; } = null!;      // the second line; what stands in an empty field

	internal SolidColorBrush Ink3 { get; private init; } = null!;      // captions and what is off; not on Control, and in the light not on Ground

	internal SolidColorBrush Wash1 { get; private init; } = null!;     // under the mouse

	internal SolidColorBrush Wash2 { get; private init; } = null!;     // chosen, without the keyboard

	internal SolidColorBrush Wash3 { get; private init; } = null!;     // pressed

	internal SolidColorBrush Line { get; private init; } = null!;      // separators

	internal SolidColorBrush AccentFill { get; private init; } = null!;   // the main button, the chosen row, a switch that is on

	internal SolidColorBrush OnAccent { get; private init; } = null!;     // letters and signs on it

	internal SolidColorBrush AccentInk { get; private init; } = null!;    // links, signs of a side pane, values; in the light not on Ground

	internal SolidColorBrush AccentLine { get; private init; } = null!;   // the ring of the keyboard, the dot of the app in front

	internal SolidColorBrush Danger { get; private init; } = null!;       // always with a word or a sign

	// The edge of a panel. On a pane of glass RimBorder draws its own.
	internal Brush Rim { get; private init; } = null!;

	// What a panel or a card is painted with; glass (RimBorder) takes its tone from it. Before, the cards' own, which follows the
	// skin of Windows 7.
	internal Brush PanelBody => _body ?? OsdWindow.CardBackground();

	private Brush? _body;

	// ----- letters, for the new design only

	private static readonly FontFamily Display = new FontFamily("Segoe UI Variable Display, Segoe UI"), Text = new FontFamily("Segoe UI Variable Text, Segoe UI"), Little = new FontFamily("Segoe UI Variable Small, Segoe UI");

	internal MacFont TextLarge { get; } = new MacFont(26.0, 34.0, Display, FontWeights.SemiBold);   // the clock in its panel, the head of a page

	internal MacFont TextFigure { get; } = new MacFont(22.0, 29.0, Display, FontWeights.SemiBold);   // the number of a card

	internal MacFont TextTitle { get; } = new MacFont(17.0, 23.0, Text, FontWeights.SemiBold);   // a panel's title, the search field

	internal MacFont TextSubtitle { get; } = new MacFont(15.0, 20.0, Text, FontWeights.SemiBold);   // a window's title

	internal MacFont TextBody { get; } = new MacFont(13.0, 18.0, Text, FontWeights.Normal);   // rows, menus, buttons, fields

	internal MacFont TextBodyStrong { get; } = new MacFont(13.0, 18.0, Text, FontWeights.SemiBold);   // the head of a group, a chosen row

	internal MacFont TextNote { get; } = new MacFont(12.0, 16.0, Text, FontWeights.Normal);   // the second line, hints

	internal MacFont TextSmall { get; } = new MacFont(11.0, 15.0, Little, FontWeights.Normal);   // captions

	internal MacFont TextSmallStrong { get; } = new MacFont(11.0, 15.0, Little, FontWeights.SemiBold);   // the heads of a side pane

	internal MacFont TextTiny { get; } = new MacFont(10.0, 14.0, Little, FontWeights.SemiBold);   // only on a badge

	// ----- gaps and sizes. Steps: 4, 8, 12, 16, 24.

	internal double PanelPadding { get; } = 8.0;     // flyouts

	internal double LargePadding { get; } = 12.0;    // Start, the Action Center; also the gap between tiles

	internal double TitleBarHeight => New ? 52.0 : Today(52.0, 48.0, 30.0, 30.0);

	internal double ToolButtonHeight => New ? 36.0 : 32.0;

	internal double ToolInset { get; } = 8.0;     // from the edge of the bar to its first button

	internal double ToolGap { get; } = 8.0;

	internal double SideRowHeight => New ? 32.0 : Today(30.0, 32.0, 24.0, 24.0);

	internal double SideRowInset { get; } = 10.0;

	internal double MenuRowHeight => New ? 26.0 : 32.0;

	internal double MenuRowTouchHeight { get; } = 32.0;

	internal double MenuSeparatorHeight => New ? 11.0 : 1.0 + Look.MenuSeparatorMargin.Top + Look.MenuSeparatorMargin.Bottom;   // the line with the air round it

	internal double SettingsRowHeight => New ? 44.0 : Today(40.0, 46.0, 44.0, 32.0);

	internal double SettingsRowTwoHeight => New ? 56.0 : Today(52.0, 56.0, 52.0, 46.0);

	internal double FileRowHeight => New ? 28.0 : Today(28.0, 30.0, 22.0, 22.0);

	internal double ProcessRowHeight { get; } = 26.0;

	internal double ControlHeight { get; } = 28.0;   // (never under 20)

	internal double GapToBar { get; } = 10.0;     // from a bar to a panel

	// Today's number in the style that is on.
	private double Today(double mac, double eleven, double metro, double seven) => _kind switch { StyleKind.Mac => mac, StyleKind.Windows11 => eleven, StyleKind.Windows81 => metro, _ => seven };

	private readonly StyleKind _kind = ShellStyle.Now;

	// ----- corners (square in the flat styles)

	internal double ControlCorner { get; } = Corner(7.0);

	internal MacCorner PopupCorner { get; } = new MacCorner(Corner(10.0), 4.0, 6.0);

	internal MacCorner MenuCorner { get; } = new MacCorner(Corner(12.0), 5.0, 6.0);

	internal MacCorner PanelCorner { get; } = new MacCorner(Corner(16.0), 8.0, 8.0);   // network, sound, calendar, level card

	internal MacCorner LargeCorner => New ? new MacCorner(Corner(24.0), 12.0, 8.0) : new MacCorner(Corner(16.0), 8.0, 10.0);   // Start, the Action Center, search, the switcher (search 29 and the switcher 24 before, too)

	internal MacCorner WindowCorner { get; } = new MacCorner(Corner(8.0), 10.0, 8.0);

	// high: of the bar that is seen, without the air round it. Before, its corner had three steps.
	internal MacCorner BarCorner(double high)
	{
		if (New)
		{
			return new MacCorner(high >= 48.0 && high < 50.0 ? 14.0 : Math.Round(0.28 * high), 4.0, 6.0);
		}
		double gap = high > 42.0 ? 4.0 : 3.0;
		return new MacCorner(Corner((high > 42.0 ? 15.0 : high >= 38.0 ? 13.0 : 11.0) + (_kind == StyleKind.Mac ? 4.0 : 0.0)), gap, 6.0);
	}

	internal CornerRadius Capsule(double high) => new CornerRadius(Corner(high / 2.0));

	private static double Corner(double r) => Look.Premium ? r : 0.0;

	// ----- glass and shadows

	internal MacGlass GlassRegular { get; private init; } = null!;

	internal MacGlass GlassClear { get; private init; } = null!;

	internal MacShadow ShadowFloat => New ? new MacShadow(6.0, 2.0, 0.10) : default;   // bars, tips, small cards

	internal MacShadow ShadowPanel => New ? new MacShadow(24.0, 10.0, 0.40) : new MacShadow(14.0, 12.0, 0.46);

	// ----- movement

	internal MacSprings Springs { get; private init; } = null!;

	// ----- the two sets

	// tone: the user's colour theme, null for the warm one; own: an accent of the user's own, or of a season.
	internal static MacSet Of27(bool light, bool rest, bool contrast, ColorThemes.Tone? tone, Color? own)
	{
		SolidColorBrush Surface(int rgb) => Solid(Toned(Hex(rgb), tone, light ? 1.0 : tone?.Depth ?? 1.0, 9.0));
		SolidColorBrush Letters(int rgb) => Solid(Toned(Hex(rgb), tone, 1.0, 1.2));
		SolidColorBrush Accent(int rgb, int on, bool darker) => Solid(Accented(Hex(rgb), Surface(on).Color, tone, own, darker));
		MacSet s = contrast ? Windows(true) : rest ? OfRest(true) : light ? new MacSet
		{
			New = true,
			Light = true,
			Ground = Surface(0xE6E2DD),
			Window = Surface(0xF4F1ED),
			Card = Surface(0xFFFFFF),
			Control = Surface(0xFFFFFF),   // (with a line round it)
			Raised = Surface(0xFFFFFF),
			Ink = Letters(0x1F1A16),
			Ink2 = Letters(0x5F5750),
			Ink3 = Letters(0x6E655D),
			Wash1 = Daylight.Low1,
			Wash2 = Daylight.Low2,
			Wash3 = Daylight.Low3,
			Line = Solid(Daylight.Shade(0x1A)),
			AccentFill = Solid(Accented(Hex(0x86634B), Colors.White, tone, own, darker: true)),
			OnAccent = Brushes.White,
			AccentInk = Accent(0x8A5A38, 0xF4F1ED, darker: true),
			AccentLine = Accent(0x86634B, 0xF4F1ED, darker: true),
			Danger = Solid(Hex(0xB3261E)),
			Rim = Daylight.Rim,
			Springs = MacSprings.Of27,
			GlassRegular = MacGlass.Regular27,
			GlassClear = MacGlass.Clear27
		} : new MacSet
		{
			New = true,
			Ground = Surface(0x1A1816),
			Window = Surface(0x211F1C),
			Card = Surface(0x2D2B28),
			Control = Surface(0x3C3A36),
			Raised = Surface(0x4A4843),
			Ink = Letters(0xF0E9E0),
			Ink2 = Letters(0xBCB2A7),
			Ink3 = Letters(0xA69C91),
			Wash1 = (SolidColorBrush)Look.Lift1,
			Wash2 = (SolidColorBrush)Look.Lift2,
			Wash3 = (SolidColorBrush)Look.Lift3,
			Line = Solid(Look.Wash(0x14)),
			AccentFill = Solid(Accented(Hex(0x86634B), Colors.White, tone, own, darker: true)),
			OnAccent = Brushes.White,
			AccentInk = Accent(0xE0B793, 0x2D2B28, darker: false),
			AccentLine = Accent(0xCF9C74, 0x211F1C, darker: false),
			Danger = Solid(Hex(0xFF8F85)),
			Rim = Look.Rim,
			Springs = MacSprings.Of27,
			GlassRegular = MacGlass.Regular27,
			GlassClear = MacGlass.Clear27
		};
		if (!rest || contrast)
		{
			s._body = s.Window;   // (Dark rest keeps the body its cards have)
		}
		return s;
	}

	// Today's numbers. The colours of the windows are those of the settings window in the style that is on.
	internal static MacSet OfBefore(bool light, bool rest, bool contrast)
	{
		if (contrast)
		{
			return Windows(false);
		}
		if (rest)
		{
			return OfRest(false);
		}
		HubPalette p = HubPalette.Compute();
		return new MacSet
		{
			Light = light,
			Ground = Solid(p.RailColor),
			Window = Solid(p.PageColor),
			Card = Solid(p.CardColor),
			Control = Solid(p.FieldColor),
			Raised = Solid(p.FieldColor),
			Ink = light ? Daylight.Ink : Brushes.White,
			Ink2 = light ? Daylight.Ink2 : Daylight.At(0xB8, false),
			Ink3 = Daylight.At(light ? (byte)0xB3 : (byte)0xAA, light),
			Wash1 = light ? Daylight.Low1 : (SolidColorBrush)Look.Lift1,
			Wash2 = light ? Daylight.Low2 : (SolidColorBrush)Look.Lift2,
			Wash3 = light ? Daylight.Low3 : (SolidColorBrush)Look.Lift3,
			Line = Daylight.At(0x24, light),
			AccentFill = Solid(p.ToggleOnColor),
			OnAccent = Brushes.White,
			AccentInk = Solid(p.LinkColor),
			AccentLine = Solid(p.ToggleOnColor),
			Danger = p.Error as SolidColorBrush ?? Brushes.Red,
			Rim = light ? Daylight.Rim : Look.Rim,
			Springs = MacSprings.Before,
			GlassRegular = ShellStyle.Mac ? MacGlass.RegularBefore : MacGlass.RegularOther,
			GlassClear = ShellStyle.Mac ? MacGlass.ClearBefore : MacGlass.ClearOther,
			_body = light ? Solid(Daylight.Body(TaskbarTheme.Fallback)) : null
		};
	}

	// Dark rest has a darker table of its own, in both sets.
	private static MacSet OfRest(bool now) => new MacSet
	{
		New = now,
		Rest = true,
		Ground = Solid(DarkRestPalette.CanvasColor),
		Window = Solid(DarkRestPalette.PanelColor),
		Card = Solid(DarkRestPalette.CardColor),
		Control = Solid(DarkRestPalette.FieldColor),
		Raised = Solid(DarkRestPalette.HoverColor),
		Ink = Solid(DarkRestPalette.InkColor),
		Ink2 = Solid(DarkRestPalette.Ink2Color),
		Ink3 = Solid(DarkRestPalette.HintColor),
		Wash1 = (SolidColorBrush)Look.Lift1,
		Wash2 = (SolidColorBrush)Look.Lift2,
		Wash3 = (SolidColorBrush)Look.Lift3,
		Line = Solid(DarkRestPalette.SeparatorColor),
		AccentFill = Solid(DarkRestPalette.AccentFillColor),
		OnAccent = Solid(DarkRestPalette.InkOnAccentColor),
		AccentInk = Solid(DarkRestPalette.AccentInkColor),
		AccentLine = Solid(DarkRestPalette.AccentLineColor),
		Danger = Solid(Hex(0xFF8F85)),
		Rim = Look.Rim,
		Springs = now ? MacSprings.Of27 : MacSprings.Before,
		GlassRegular = now ? MacGlass.Regular27 : MacGlass.RegularOther,   // (Dark rest never had the glass of a Mac)
		GlassClear = now ? MacGlass.Clear27 : MacGlass.ClearOther
	};

	private static MacSet Windows(bool now) => new MacSet
	{
		New = now,
		Contrast = true,
		Light = 0.3 * SystemColors.WindowColor.R + 0.59 * SystemColors.WindowColor.G + 0.11 * SystemColors.WindowColor.B > 128.0,
		Ground = Solid(SystemColors.WindowColor),
		Window = Solid(SystemColors.WindowColor),
		Card = Solid(SystemColors.WindowColor),
		Control = Solid(SystemColors.WindowColor),
		Raised = Solid(SystemColors.WindowTextColor),
		Ink = Solid(SystemColors.WindowTextColor),
		Ink2 = Solid(SystemColors.WindowTextColor),
		Ink3 = Solid(SystemColors.GrayTextColor),
		Wash1 = Part(SystemColors.HighlightColor, 0x40),
		Wash2 = Part(SystemColors.HighlightColor, 0x60),
		Wash3 = Part(SystemColors.HighlightColor, 0x80),
		Line = Solid(SystemColors.WindowTextColor),
		AccentFill = Solid(SystemColors.HighlightColor),
		OnAccent = Solid(SystemColors.HighlightTextColor),
		AccentInk = Solid(SystemColors.HotTrackColor),
		AccentLine = Solid(SystemColors.HighlightColor),
		Danger = Solid(SystemColors.WindowTextColor),
		Rim = Solid(SystemColors.WindowTextColor),
		Springs = now ? MacSprings.Of27 : MacSprings.Before,
		GlassRegular = now ? MacGlass.Regular27 : MacGlass.RegularBefore,
		GlassClear = now ? MacGlass.Clear27 : MacGlass.ClearBefore,
		_body = Solid(SystemColors.WindowColor)
	};

	// ----- the colours the user has chosen: another hue, the same steps of brightness

	private static Color Toned(Color c, ColorThemes.Tone? t, double depth, double most)
	{
		if (t == null)
		{
			return c;
		}
		(double l, double much, _) = ColorThemes.ToLch(c);
		return ColorThemes.FromLch(l * (depth + (1.0 - depth) * Math.Clamp((l - 0.14) / 0.30, 0.0, 1.0)), much * Math.Min(t.Tint, most), t.Hue);
	}

	// An accent of the user's own goes before the one of a colour theme. Both end where they can be read on what they stand on.
	private static Color Accented(Color c, Color on, ColorThemes.Tone? t, Color? own, bool darker)
	{
		(double l, double much, _) = ColorThemes.ToLch(c);
		if (own is Color o)
		{
			(_, double strong, double hue) = ColorThemes.ToLch(o);
			c = ColorThemes.FromLch(l, strong, hue);
		}
		else if (t != null)
		{
			c = ColorThemes.FromLch(l, much * t.Accent, t.AccentHue);
		}
		return HubPalette.UntilContrast(c, on, 4.5, darker);
	}

	private static Color Hex(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

	private static SolidColorBrush Part(Color c, byte alpha) => Solid(Color.FromArgb(alpha, c.R, c.G, c.B));

	private static SolidColorBrush Solid(Color c)
	{
		SolidColorBrush b = new SolidColorBrush(c);
		b.Freeze();
		return b;
	}
}

// A size of letters with its line. On(text) sets all of it at once.
internal sealed record MacFont(double Size, double Line, FontFamily Family, FontWeight Weight)
{
	// figures: a clock, a counter, a list of numbers: each digit as wide as the next, so nothing beside it moves.
	internal void On(TextBlock t, bool figures = false)
	{
		t.FontFamily = Family;
		t.FontSize = Size;
		t.FontWeight = Weight;
		t.LineHeight = Line;
		t.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
		if (figures)
		{
			Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
		}
	}
}

// The corner of a panel, how far in its content stands, and the corner of that content.
internal readonly record struct MacCorner(double Outer, double Gap, double Least)
{
	internal double Inner => MacTokens.Inner(Outer, Gap, Least);

	internal CornerRadius Round => new CornerRadius(Outer);

	internal CornerRadius RoundInner => new CornerRadius(Inner);
}

// Sigma: how soft; Down: how far below; Strength: of black, at its darkest.
internal readonly record struct MacShadow(double Sigma, double Down, double Strength);

// What glass does to the picture behind it. Shrink, Radius: of its blur; Veil: the light the pane holds in the dark; Read: the
// contrast letters keep at least; Light: how far the brightness behind is drawn towards that of the body, apart from the tint; Band: a darker line inside the edge; Lens: the edge that shows the sharp picture, bent
// inwards; Grain in steps of 255; the rim: a dark line outside, a light one inside it. Zero: not there.
internal sealed record MacGlass(int Shrink, int Radius, double Saturation, double Tint, double Veil, double Read, double BandWide = 0.0, double BandDark = 0.0, double LensWide = 0.0, double LensBend = 0.0, double LensMix = 0.0, double Grain = 0.0, double RimOuter = 0.18, double RimTop = 0.55, double RimFoot = 0.45, double RimSide = 0.19, double Under = 0.0, double Light = 0.0)
{
	internal static readonly MacGlass Regular27 = new MacGlass(8, 3, 1.8, 0.16, 0.05, 4.5, 6.0, 0.06, 10.0, 8.0, 0.5, 1.0, Light: 0.55);

	internal static readonly MacGlass Clear27 = new MacGlass(4, 3, 1.45, 0.08, 0.04, 4.5, 6.0, 0.06, 10.0, 8.0, 0.5, 1.0, Under: 0.35, Light: 0.40);

	internal static readonly MacGlass RegularBefore = new MacGlass(8, 3, 1.8, 0.16, 0.125, 4.5, RimOuter: 0.47, RimFoot: 0.27);

	internal static readonly MacGlass ClearBefore = new MacGlass(4, 3, 1.45, 0.08, 0.09, 3.7, RimOuter: 0.47, RimFoot: 0.27);

	internal static readonly MacGlass RegularOther = new MacGlass(8, 3, 1.7, 0.36, 0.0, 4.5, RimOuter: 0.47, RimTop: 0.40, RimFoot: 0.18, RimSide: 0.12);

	internal static readonly MacGlass ClearOther = new MacGlass(4, 3, 1.35, 0.22, 0.0, 3.7, RimOuter: 0.47, RimTop: 0.40, RimFoot: 0.18, RimSide: 0.12);
}

// Time: about how long it takes, in seconds, with the setting "Fast" (the one the style uses). Bounce: 0 arrives and stands, more
// passes the place a little first. Damping is what Spring and Bloom take.
internal readonly record struct MacSpring(double Time, double Bounce)
{
	internal double Damping => 1.0 - Bounce;
}

internal sealed record MacSprings(MacSpring Panel, MacSpring GrowWide, MacSpring GrowHigh, MacSpring Control, MacSpring Move, MacSpring Settle, MacSpring Large, MacSpring Leave, MacSpring Press, MacSpring Release, MacSpring Scroll, MacSpring Refuse, double FadeIn, double FadeOut, double HoverOut, double PressOut)
{
	internal static readonly MacSprings Of27 = new MacSprings(
		Panel: new MacSpring(0.24, 0.10),       // flyouts, the Action Center, Start, cards, the switcher
		GrowWide: new MacSpring(0.22, 0.15),    // glass that grows out of its own button, search
		GrowHigh: new MacSpring(0.17, 0.15),
		Control: new MacSpring(0.21, 0.21),     // a switch, a mark that glides, an icon of the dock
		Move: new MacSpring(0.28, 0.0),         // new places, pages, panes
		Settle: new MacSpring(0.30, 0.15),      // after a drag, with the speed of the hand
		Large: new MacSpring(0.32, 0.0),        // Quick Look, large sheets
		Leave: new MacSpring(0.20, 0.0),        // whatever closes
		Press: new MacSpring(0.15, 0.0),
		Release: new MacSpring(0.28, 0.25),
		Scroll: new MacSpring(0.17, 0.0),
		Refuse: new MacSpring(0.15, 0.76),      // a short shake for "no"
		FadeIn: 0.12, FadeOut: 0.10, HoverOut: 0.18, PressOut: 0.30);

	// What the surfaces have today (Bloom, the lists, the calculator, Quick Search). They still keep their numbers themselves and
	// take them from here as they move over.
	internal static readonly MacSprings Before = new MacSprings(
		Panel: new MacSpring(0.24, 0.20),
		GrowWide: new MacSpring(0.24, 0.16),
		GrowHigh: new MacSpring(0.26, 0.10),
		Control: new MacSpring(0.27, 0.20),
		Move: new MacSpring(0.26, 0.0),
		Settle: new MacSpring(0.30, 0.12),
		Large: new MacSpring(0.34, 0.0),
		Leave: new MacSpring(0.192, 0.0),
		Press: new MacSpring(0.16, 0.0),
		Release: new MacSpring(0.24, 0.48),
		Scroll: new MacSpring(0.17, 0.0),
		Refuse: new MacSpring(0.15, 0.76),
		FadeIn: 0.096, FadeOut: 0.12, HoverOut: 0.0, PressOut: 0.0);
}
