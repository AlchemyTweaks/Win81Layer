#nullable enable

using System;
using System.Windows;
using System.Windows.Media;

namespace Win81Layer;

// The launcher's one design language. Every surface takes its corners, its gaps and its light edge from here, so the
// taskbar, the menus, Start and the flyouts read as one piece. AppSettings.ShellLook picks it: "Premium" (the default) or
// "Classic", the flat square look of Windows 8.1. Read once at start, like theme.json, so a change needs a restart.
// Nothing here costs anything while the launcher is idle: only frozen brushes and rounded borders. The frosted glass of the
// panels (GlassBack) is a still picture made once when a panel opens.
public static class Look
{
	internal const string ClassicId = "Classic";

	internal const string PremiumId = "Premium";

	// Diagnostics choose the look with this variable; the live launcher never reads it.
	internal const string TestVariable = "WIN81LAYER_LOOK";

	private static bool? _premium;

	internal static bool Premium => _premium ??= Decide();

	private static bool Decide()
	{
		try
		{
			string? id = SettingsStore.ReadOnlyDiagnostics ? Environment.GetEnvironmentVariable(TestVariable) : null;
			if (string.IsNullOrEmpty(id))
			{
				id = SettingsStore.FastSnapshot.ShellLook;
			}
			return !string.Equals(id, ClassicId, StringComparison.OrdinalIgnoreCase);
		}
		catch
		{
			return true;
		}
	}

	// ----- shapes. Nested corners share a centre: the inner radius is the outer one less the gap between them.

	public static CornerRadius PanelRadius => Round(16.0);

	public static CornerRadius PanelTopRadius => Premium ? new CornerRadius(15.0, 15.0, 0.0, 0.0) : default;

	public static CornerRadius PanelBottomRadius => Premium ? new CornerRadius(0.0, 0.0, 15.0, 15.0) : default;

	public static CornerRadius CardRadius => Round(10.0);

	public static CornerRadius RowRadius => Round(8.0);

	public static CornerRadius SmallRadius => Round(6.0);

	// (half the height of the chips: a border with a larger radius draws an ellipse, not a pill)
	public static CornerRadius PillRadius => Round(13.0);

	public static CornerRadius MenuRadius => Round(12.0);

	public static CornerRadius MenuRowRadius => Round(7.0);

	public static Thickness MenuPadding => Premium ? new Thickness(5.0) : new Thickness(0.0, 3.0, 0.0, 3.0);

	public static Thickness MenuSeparatorMargin => Premium ? new Thickness(9.0, 4.0, 9.0, 4.0) : new Thickness(8.0, 3.0, 8.0, 3.0);

	// The tray's right-click panels: rows inside the panel's padding instead of full-width bands with lines between them.
	public static Thickness CommandListMargin => Premium ? new Thickness(6.0) : default;

	public static Thickness CommandDivider => Premium ? default : new Thickness(0.0, 0.0, 0.0, 1.0);

	public static double CommandHeight => Premium ? 44.0 : 56.0;

	public static CornerRadius SmallThumbRadius => Premium ? new CornerRadius(4.0) : default;

	public static Thickness KnobMargin => Premium ? new Thickness(2.0, 2.0, 2.0, 2.0) : new Thickness(2.0);

	// The wash behind a full-width row of a flyout, held off the panel's edges.
	public static Thickness RowInset => Premium ? new Thickness(5.0, 1.0, 5.0, 1.0) : default;

	// The slider: a thin pill with a round thumb instead of a flat band with a bar.
	public static double SliderTrackHeight => Premium ? 6.0 : 8.0;

	public static CornerRadius SliderTrackRadius => Round(3.0);

	public static double SliderThumbWidth => Premium ? 18.0 : 10.0;

	public static double SliderThumbHeight => Premium ? 18.0 : 24.0;

	public static double SliderThumbRadius => Premium ? 9.0 : 0.0;

	public static CornerRadius SliderKnobRadius => Round(9.0);

	// The volume and brightness bars of the Action Center and of the sound flyout: a thick bar with the knob inside it, so
	// there is something to take hold of. The knob sits BarKnobGap in from the bar's end.
	public static double BarHeight => Premium ? 18.0 : 8.0;

	public static CornerRadius BarRadius => Round(9.0);

	public static double BarThumbWidth => Premium ? 18.0 : 10.0;

	public static double BarKnobWidth => Premium ? 14.0 : 10.0;

	public static double BarKnobHeight => Premium ? 14.0 : 24.0;

	public static double BarKnobRadius => Premium ? 7.0 : 0.0;

	// Inside the thin ring a knob has on light Windows.
	public static double BarKnobInner => Premium ? 12.0 : 0.0;

	// A press on the bar brings the knob there instead of taking a step towards it.
	public static bool BarPress => Premium;

	// The filled part runs on under the knob.
	public static Thickness BarFillMargin => Premium ? new Thickness(0.0, 0.0, -18.0, 0.0) : default;

	// ----- controls (Themes/Metro81.Controls.xaml): buttons, fields, switches, scroll bars, tooltips

	public static CornerRadius ControlRadius => Round(7.0);

	public static CornerRadius CheckRadius => Round(5.0);

	public static CornerRadius PopupRadius => Round(10.0);

	public static CornerRadius PopupRowRadius => Round(6.0);

	public static Thickness PopupPadding => Premium ? new Thickness(4.0) : default;

	// The time and the month stand over the signs of the row below them.
	public static Thickness ClockHead => Premium ? new Thickness(19.0, 12.0, 19.0, 0.0) : new Thickness(11.0, 12.0, 11.0, 0.0);

	public static Thickness ClockMonth => Premium ? new Thickness(19.0, 8.0, 11.0, 0.0) : new Thickness(11.0, 8.0, 11.0, 0.0);

	public static Thickness MenuListPadding => Premium ? new Thickness(4.0) : new Thickness(0.0, 3.0, 0.0, 3.0);

	public static Thickness FieldEdge => new Thickness(Premium ? 1.0 : 2.0);

	// The button at the end of a field ("clear", "reveal"): what lights up under the pointer stays inside the field's round corner.
	public static Thickness FieldChipMargin => Premium ? new Thickness(4.0, 3.0, 3.0, 3.0) : default;

	public static CornerRadius FieldChipRadius => Round(5.0);

	public static bool FieldQuiet => Premium;   // (seen from the styles, which cannot reach what is internal)

	public static double FieldCross => Premium ? 1.5 : 2.5;

	public static Thickness TipEdge => new Thickness(Premium ? 1.0 : 2.0);

	// The ring around what has the keyboard: in the premium look a line in the accent with a faint light one inside it, which is what
	// is seen on something that is filled with the accent; in the classic look the white and the dotted black line of Windows 8.1.
	public static double FocusRadius => Premium ? 8.0 : 0.0;

	public static Thickness FocusMargin => new Thickness(Premium ? 0.0 : 2.0);

	public static Visibility FocusOne => Premium ? Visibility.Visible : Visibility.Collapsed;

	public static Visibility FocusPair => Premium ? Visibility.Collapsed : Visibility.Visible;

	// The black line of the classic ring is dotted.
	public static DoubleCollection? FocusDash { get; } = Dash();

	// The switch: a pill with a round knob instead of a square track with a bar.
	public static CornerRadius SwitchRadius => Round(11.0);

	public static CornerRadius SwitchFillRadius => Round(9.0);

	public static Thickness SwitchPadding => Premium ? default : new Thickness(2.0);

	public static double SwitchKnobWidth => Premium ? 12.0 : 13.0;

	public static double SwitchKnobHeight => Premium ? 12.0 : double.NaN;

	public static Thickness SwitchKnobMargin => Premium ? new Thickness(5.0, 0.0, 5.0, 0.0) : default;

	public static CornerRadius SwitchKnobRadius => Round(6.0);

	// The settings rows' small switch (40 x 20), and how far its knob travels.
	public static CornerRadius SmallSwitchRadius => Round(10.0);

	public static double SmallKnobWidth => Premium ? 12.0 : 10.0;

	public static double SmallKnobHeight => Premium ? 12.0 : double.NaN;

	public static Thickness SmallKnobMargin => Premium ? new Thickness(4.0, 0.0, 4.0, 0.0) : default;

	internal static double SmallKnobTravel => 40.0 - SmallKnobWidth - SmallKnobMargin.Left - SmallKnobMargin.Right;

	// Scroll bars: a slim rounded thumb on nothing, without the arrow buttons.
	public static double ScrollWidth => Premium ? 12.0 : 18.0;

	public static GridLength ScrollArrow => new GridLength(Premium ? 0.0 : 18.0);

	public static double ScrollTrackOpacity => Premium ? 0.0 : 1.0;

	public static Thickness ScrollThumbMargin => Premium ? new Thickness(3.0) : default;

	public static double SliderBlockWidth => Premium ? 18.0 : 12.0;

	private static DoubleCollection? Dash()
	{
		if (Premium)
		{
			return null;
		}
		DoubleCollection d = new DoubleCollection { 1.0, 1.0 };
		d.Freeze();
		return d;
	}

	// Rounds the corners of a window that is not layered (the window manager does it, so it costs nothing here).
	internal static void RoundWindow(nint hwnd, bool round = true)
	{
		if (!Premium || hwnd == 0)
		{
			return;
		}
		try
		{
			int corner = round ? 2 : 1;   // DWMWCP_ROUND, DWMWCP_DONOTROUND
			DwmSetWindowAttribute(hwnd, 33, ref corner, sizeof(int));
		}
		catch
		{
			// Windows 10 has no rounded windows.
		}
	}

	[System.Runtime.InteropServices.DllImport("dwmapi.dll")]
	private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

	// The window is there and is drawn, only Windows does not put it on the screen yet. For one that is shown before its place
	// is known: it would stand somewhere in the middle for a moment.
	internal static void Cloak(nint window, bool on)
	{
		int value = on ? 1 : 0;
		_ = DwmSetWindowAttribute(window, 13, ref value, sizeof(int));
	}

	// Space between the taskbar and a flyout (physical pixels at 100%).
	internal static double FlyoutGap(double classic) => Premium ? 10.0 : classic;

	internal static CornerRadius Round(double r) => Premium ? new CornerRadius(r) : default;

	// ----- light

	private static Color Light(byte alpha, byte r, byte g, byte b) => ColorThemes.Light(alpha, Color.FromRgb(r, g, b));

	// What lifts a dark surface: light in the tone of the chosen colours.
	internal static Color Wash(byte alpha) => Light(alpha, 0xFF, 0xF1, 0xE2);

	// A panel's edge: a thin rim that catches light at the top and fades towards the bottom.
	public static readonly Brush Rim = Vertical(Light(0x34, 0xFF, 0xF4, 0xE8), Light(0x14, 0xFF, 0xF4, 0xE8));

	// A dark hairline outside, light caught just inside it, most of it above: what tells a pane of glass from a painted one.
	internal static void GlassEdge(DrawingContext dc, Rect at, double r, bool dark)
	{
		dc.DrawRoundedRectangle(null, dark ? HairDark : HairLight, new Rect(at.X + 0.5, at.Y + 0.5, Math.Max(0.0, at.Width - 1.0), Math.Max(0.0, at.Height - 1.0)), Math.Max(0.0, r - 0.5), Math.Max(0.0, r - 0.5));
		dc.DrawRoundedRectangle(null, dark ? ShellStyle.Mac ? ShineMac : ShineDark : ShineLight, new Rect(at.X + 1.5, at.Y + 1.5, Math.Max(0.0, at.Width - 3.0), Math.Max(0.0, at.Height - 3.0)), Math.Max(0.0, r - 1.5), Math.Max(0.0, r - 1.5));
	}

	// The same with the light in measures of its own, not of the pane's height, for one that is drawn in pieces.
	internal static void GlassEdge(DrawingContext dc, Rect at, double r, bool dark, bool top, bool foot)
	{
		dc.DrawRoundedRectangle(null, dark ? HairDark : HairLight, new Rect(at.X + 0.5, at.Y + 0.5, Math.Max(0.0, at.Width - 1.0), Math.Max(0.0, at.Height - 1.0)), Math.Max(0.0, r - 0.5), Math.Max(0.0, r - 0.5));
		(byte up, byte side, byte down) = dark ? ((byte)0x66, (byte)0x1E, (byte)0x2E) : ((byte)0xD0, (byte)0x80, (byte)0x60);
		LinearGradientBrush b = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0.0, at.Y), EndPoint = new Point(0.0, at.Y + Math.Max(40.0, at.Height)) };
		double all = Math.Max(40.0, at.Height);
		b.GradientStops.Add(new GradientStop(Light(top ? up : side, 0xFF, 0xFA, 0xF4), 0.0));
		b.GradientStops.Add(new GradientStop(Light(side, 0xFF, 0xFA, 0xF4), 20.0 / all));
		b.GradientStops.Add(new GradientStop(Light(side, 0xFF, 0xFA, 0xF4), 1.0 - 12.0 / all));
		b.GradientStops.Add(new GradientStop(Light(foot ? down : side, 0xFF, 0xFA, 0xF4), 1.0));
		b.Freeze();
		dc.DrawRoundedRectangle(null, Line(b), new Rect(at.X + 1.5, at.Y + 1.5, Math.Max(0.0, at.Width - 3.0), Math.Max(0.0, at.Height - 3.0)), Math.Max(0.0, r - 1.5), Math.Max(0.0, r - 1.5));
	}

	private static readonly Pen HairDark = Line(Solid(Color.FromArgb(0x78, 0x00, 0x00, 0x00))), HairLight = Line(Solid(Color.FromArgb(0x30, 0x00, 0x00, 0x00)));

	private static readonly Pen ShineDark = Line(Lit(0x66, 0x1E, 0x2E)), ShineLight = Line(Lit(0xD0, 0x80, 0x60)), ShineMac = Line(Lit(0x8C, 0x30, 0x46));

	private static Pen Line(Brush b)
	{
		Pen p = new Pen(b, 1.0);
		p.Freeze();
		return p;
	}

	// strong at the top, soft along the sides, a little again at the foot
	private static Brush Lit(byte top, byte side, byte foot)
	{
		LinearGradientBrush b = new LinearGradientBrush { StartPoint = new Point(0.0, 0.0), EndPoint = new Point(0.0, 1.0) };
		b.GradientStops.Add(new GradientStop(Light(top, 0xFF, 0xFA, 0xF4), 0.0));
		b.GradientStops.Add(new GradientStop(Light(side, 0xFF, 0xFA, 0xF4), 0.35));
		b.GradientStops.Add(new GradientStop(Light(side, 0xFF, 0xFA, 0xF4), 0.8));
		b.GradientStops.Add(new GradientStop(Light(foot, 0xFF, 0xFA, 0xF4), 1.0));
		b.Freeze();
		return b;
	}

	// The strip at a glass panel's foot: a little darker than the glass.
	internal static readonly Brush Dim = Solid(Color.FromArgb(0x26, 0x00, 0x00, 0x00));

	internal static readonly Brush RimSoft = Vertical(Light(0x26, 0xFF, 0xF4, 0xE8), Light(0x0E, 0xFF, 0xF4, 0xE8));

	// Fills over any dark surface, by how strongly they lift it.
	internal static readonly Brush Lift1 = Solid(Wash(0x12));

	internal static readonly Brush Lift2 = Solid(Wash(0x1E));

	internal static readonly Brush Lift3 = Solid(Wash(0x30));

	// Nearly nothing, but not nothing: a layered window passes clicks through pixels with no colour at all.
	internal static readonly Brush HitOnly = Solid(Color.FromArgb(0x01, 0x00, 0x00, 0x00));

	// A dark panel's body: a very slight fall from top to bottom, so a large surface does not look like a flat fill.
	internal static Brush Body(Color c, byte alpha)
	{
		return Vertical(Color.FromArgb(alpha, Up(c.R), Up(c.G), Up(c.B)), Color.FromArgb(alpha, c.R, c.G, c.B));

		static byte Up(byte v) => (byte)Math.Min(255, v + 5);
	}

	// A neutral grey with the launcher's tone in it; a colour that already has a hue is left as it is.
	internal static Color Warm(Color c)
	{
		if (!Premium || c.R != c.G || c.G != c.B || c.R == 0 || c.R == 255)
		{
			return c;
		}
		if (ColorThemes.Now is ColorThemes.Tone tone)
		{
			return ColorThemes.Tinted(c, tone);
		}
		return Color.FromArgb(c.A, Mul(c.R, 1.07), Mul(c.G, 1.0), Mul(c.B, 0.92));

		static byte Mul(byte v, double k) => (byte)Math.Clamp(Math.Round(v * k), 0.0, 255.0);
	}

	private static Brush Solid(Color c)
	{
		SolidColorBrush b = new SolidColorBrush(c);
		b.Freeze();
		return b;
	}

	private static Brush Vertical(Color top, Color bottom)
	{
		LinearGradientBrush b = new LinearGradientBrush(top, bottom, 90.0);
		b.Freeze();
		return b;
	}

	// ----- clipping: a Border does not clip what is inside it to its own corners, so a panel with bands or full-width rows
	// sets this on its content.

	public static readonly DependencyProperty ClipRadiusProperty = DependencyProperty.RegisterAttached("ClipRadius", typeof(double), typeof(Look), new PropertyMetadata(0.0, OnClipRadius));

	public static double GetClipRadius(DependencyObject d) => (double)d.GetValue(ClipRadiusProperty);

	public static void SetClipRadius(DependencyObject d, double value) => d.SetValue(ClipRadiusProperty, value);

	private static void OnClipRadius(DependencyObject d, DependencyPropertyChangedEventArgs e)
	{
		if (Premium && d is FrameworkElement el)
		{
			el.SizeChanged -= ReClip;
			el.SizeChanged += ReClip;
		}
	}

	private static void ReClip(object sender, SizeChangedEventArgs e)
	{
		FrameworkElement el = (FrameworkElement)sender;
		double r = GetClipRadius(el);
		if (r >= 12.0 && MacTokens.Now.New)
		{
			el.Clip = Outline.Of(new Rect(e.NewSize), r);   // (a panel's content ends where the panel ends)
			return;
		}
		RectangleGeometry g = new RectangleGeometry(new Rect(e.NewSize), r, r);
		g.Freeze();
		el.Clip = g;
	}
}
