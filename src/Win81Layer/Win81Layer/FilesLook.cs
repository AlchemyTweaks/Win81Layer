#nullable enable

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Win81Layer;

// How a window of files looks in one of the four manners: colours, corners, heights.
internal sealed class FilesLook
{
	internal readonly StyleKind Kind;

	internal readonly HubPalette Pal;

	internal readonly bool Dark, Glass;

	internal readonly Brush Page, Plain, Strip, Ink, Ink2, Row, Picked, PickedInk, PickedInk2, PickedFar, Line, Stripe, Accent, Bar, Side, SideInk, SideInk2, SideHover, SidePicked, SidePickedInk, Field, FieldEdge, Drop;

	// The pieces of glass that lie on a Mac's window: their body, their rim (light from above), and the one that is chosen.
	internal readonly Brush Glassy = Brushes.Transparent, Rim = Brushes.Transparent, Lifted = Brushes.Transparent, Sunk = Brushes.Transparent;

	internal readonly Pen? RowEdge, PickedEdge, FarEdge;

	internal readonly Pen Hair, DropEdge;

	internal readonly double Round, RowH, SideRowH, HeadH;

	internal readonly Typeface Face, Strong, Signs;

	internal bool Mac => Kind == StyleKind.Mac;

	// The manner the user wants for files: that of the whole shell, or one of its own.
	internal static StyleKind? ForTest;

	internal static StyleKind Now => ForTest ?? Wanted(SettingsStore.FastSnapshot);

	internal static StyleKind Wanted(AppSettings s) => ForTest ?? s.FilesStyle switch
	{
		"mac" => StyleKind.Mac,
		"windows11" => StyleKind.Windows11,
		"windows81" => StyleKind.Windows81,
		"windows7" => StyleKind.Windows7,
		_ => ShellStyle.Of(s)
	};

	internal static readonly (string Id, string Name)[] Choices = { ("", "The style of the shell"), ("mac", "Mac"), ("windows11", "Windows 11"), ("windows81", "Windows 8.1"), ("windows7", "Windows 7") };

	private static SolidColorBrush Solid(Color c)
	{
		SolidColorBrush b = new SolidColorBrush(c);
		b.Freeze();
		return b;
	}

	// Rows closer together, as the user wants them.
	private static double Close => FilesKept.Get("close") == "1" ? 4.0 : 0.0;

	private static Color Hex(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

	private static Pen Of(Brush b, double w = 1.0)
	{
		Pen p = new Pen(b, w);
		p.Freeze();
		return p;
	}

	private static Brush Fall(Color a, Color b)
	{
		LinearGradientBrush g = new LinearGradientBrush(a, b, 90.0);
		g.Freeze();
		return g;
	}

	internal FilesLook(StyleKind kind, bool glass)
	{
		Kind = kind;
		StyleKind? before = ShellStyle.ForTest;
		try
		{
			ShellStyle.ForTest = kind;   // (the palette of this manner, whatever the rest of the shell wears)
			Pal = HubPalette.Compute();
		}
		finally
		{
			ShellStyle.ForTest = before;
		}
		Dark = Pal.Dark;
		Color ink = Pal.InkColor, tone = Pal.ToggleOnColor;
		Brush Wash(byte a) => Solid(Color.FromArgb(a, ink.R, ink.G, ink.B));
		Brush Tone(byte a) => Solid(Color.FromArgb(a, tone.R, tone.G, tone.B));
		Glass = glass && !Pal.HighContrast && kind != StyleKind.Windows81;
		(Ink, Ink2) = (Pal.Ink, Pal.Ink2);
		// The files themselves lie on the plainest surface there is
		Page = Pal.HighContrast ? Pal.Page : Pal.Rest ? Pal.Page : Dark ? Solid(kind == StyleKind.Mac ? Hex(0x1E1E1E) : Pal.PageColor) : Brushes.White;
		Plain = Page;
		if (kind == StyleKind.Mac && Glass && WindowGlass.Whole && Page is SolidColorBrush flat)
		{
			Page = WindowGlass.Tint(flat.Color, Pal.Ink2);
		}
		Strip = Pal.HighContrast || Pal.Rest ? Pal.Page : Solid(kind == StyleKind.Windows7 ? Dark ? Hex(0x2A323D) : Hex(0xC3D6EC) : Dark ? Hex(0x181818) : Hex(0xE4E4E4));
		Accent = Pal.ToggleOn;
		Line = Pal.Separator;
		Hair = Of(Line);
		Stripe = kind == StyleKind.Mac && !Pal.HighContrast ? Wash(0x07) : Brushes.Transparent;
		Face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
		Strong = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
		Signs = new Typeface(PcSettingsWindow.Glyphs, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
		(PickedInk, PickedInk2) = (Ink, Ink2);
		Row = Wash(0x0D);
		(Side, SideInk, SideInk2) = (Pal.Page, Ink, Ink2);
		(SideHover, SidePicked, SidePickedInk) = (Wash(0x0D), Wash(0x18), Ink);
		(Field, FieldEdge) = (Pal.Field, Pal.CardBorder);
		Drop = Tone(0x30);
		DropEdge = Of(Tone(0xFF), 1.5);
		if (Pal.HighContrast)
		{
			(Picked, PickedInk, PickedInk2, PickedFar, Bar) = (SystemColors.HighlightBrush, SystemColors.HighlightTextBrush, SystemColors.HighlightTextBrush, SystemColors.HighlightBrush, Pal.Page);
			(SidePicked, SidePickedInk) = (SystemColors.HighlightBrush, SystemColors.HighlightTextBrush);
			(Round, RowH, SideRowH, HeadH) = (0.0, 26.0 - Close, 28.0 - Close, 26.0);
			return;
		}
		switch (kind)
		{
		case StyleKind.Mac:
			Picked = Pal.Selected;
			PickedInk = Pal.SelectedInk ?? Brushes.White;
			PickedInk2 = PickedInk;
			PickedFar = Wash(0x1E);
			Bar = Pal.Rest ? Pal.Page : Solid(Dark ? Hex(0x2A2A2A) : Hex(0xF6F6F6));
			Side = Glass ? WindowGlass.Tint(Pal.RailColor, Pal.RailInk2) : Pal.Rail;
			(SideInk, SideInk2) = (Pal.RailInk, Pal.RailInk2);
			SidePicked = Wash(0x20);
			Glassy = Solid(Dark ? Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x96, 0xFF, 0xFF, 0xFF));
			Lifted = Solid(Dark ? Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF));
			Rim = Pal.Rest ? Line : Fall(Dark ? Color.FromArgb(0x3C, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x16, 0x00, 0x00, 0x00), Dark ? Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x2C, 0x00, 0x00, 0x00));
			Sunk = Dark ? Glassy : Solid(Color.FromArgb(0x10, 0x00, 0x00, 0x00));
			Field = Glassy;
			FieldEdge = Rim;
			(Round, RowH, SideRowH, HeadH) = (7.0, 28.0 - Close, 30.0 - Close, 28.0);
			break;
		case StyleKind.Windows11:
			Picked = Tone(Dark ? (byte)0x3C : (byte)0x2E);
			PickedFar = Wash(0x14);
			Bar = Pal.Rest ? Pal.Page : Solid(Dark ? Hex(0x202020) : Hex(0xF3F3F3));
			Side = Glass ? WindowGlass.Tint(Dark ? Hex(0x202020) : Hex(0xF3F3F3), Ink2) : Bar;
			Field = Pal.Rest ? Pal.Field : Solid(Dark ? Hex(0x2D2D2D) : Colors.White);
			FieldEdge = Wash(0x16);
			(Round, RowH, SideRowH, HeadH) = (4.0, 30.0 - Close, 32.0 - Close, 30.0);
			break;
		case StyleKind.Windows81:
			Picked = Tone(Dark ? (byte)0x48 : (byte)0x38);
			PickedEdge = Of(Tone(0xA8));
			PickedFar = Wash(0x14);
			FarEdge = Of(Wash(0x20));
			Row = Tone(0x1C);
			RowEdge = Of(Tone(0x58));
			Bar = Pal.Rest ? Pal.Page : Solid(Dark ? Hex(0x232323) : Hex(0xF5F6F7));
			Side = Page;
			SideHover = Row;
			SidePicked = Tone(0x38);
			Field = Page;
			FieldEdge = Wash(0x34);
			(Round, RowH, SideRowH, HeadH) = (0.0, 22.0 - Close, 24.0 - Close, 25.0);
			break;
		default:
			Picked = Fall(Mix(tone, Dark, 0.10), Mix(tone, Dark, 0.30));
			PickedEdge = Of(Tone(0xB0));
			PickedFar = Fall(Mix(ink, Dark, 0.03), Mix(ink, Dark, 0.10));
			FarEdge = Of(Wash(0x38));
			Row = Fall(Mix(tone, Dark, 0.02), Mix(tone, Dark, 0.12));
			RowEdge = Of(Tone(0x60));
			Bar = Pal.Rest ? Pal.Page : Dark ? Fall(Hex(0x2C323B), Hex(0x222830)) : Fall(Hex(0xFAFCFE), Hex(0xDCE7F5));
			Side = Page;
			SideHover = Row;
			SidePicked = Picked;
			Field = Page;
			FieldEdge = Wash(0x3C);
			(Round, RowH, SideRowH, HeadH) = (3.0, 22.0 - Close, 24.0 - Close, 25.0);
			break;
		}
	}

	private static Color Mix(Color c, bool dark, double share)
	{
		Color p = dark ? Color.FromRgb(0x18, 0x18, 0x18) : Colors.White;
		share = dark ? share * 1.8 : share;
		return Color.FromRgb((byte)(p.R + (c.R - p.R) * share), (byte)(p.G + (c.G - p.G) * share), (byte)(p.B + (c.B - p.B) * share));
	}
}

// A button of the bars above a list of files: a sign, a word, or both, with a small arrow when it opens a menu. It draws itself.
internal sealed class FilesButton : Button
{
	private readonly FilesLook _look;

	private readonly bool _menu;

	private string _sign, _word;

	private OneLine? _signDrawn, _wordDrawn, _arrow;

	private bool _on, _drawnOn, _drawnActive = true;

	internal double SignSize = 16.0, WordSize = 13.0;

	internal bool Round;      // the round ones of Windows 7

	internal bool Filled;     // "File" in Windows 8.1

	internal FilesButton(FilesLook look, int sign, string word, string name, Action? click, bool menu = false)
	{
		(_look, _sign, _word, _menu) = (look, sign == 0 ? "" : char.ConvertFromUtf32(sign), word, menu);
		OverridesDefaultStyle = true;
		Style = null;
		Focusable = false;
		MinWidth = MinHeight = 0.0;
		Height = look.Kind switch { StyleKind.Mac => 28.0, StyleKind.Windows11 => 32.0, _ => 24.0 };
		SnapsToDevicePixels = true;
		System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(this, true);
		Named(name);
		if (click != null)
		{
			Click += delegate { click(); };
		}
	}

	internal void Named(string name)
	{
		System.Windows.Automation.AutomationProperties.SetName(this, name.Split('\n')[0]);
		ToolTip = name;
		ToolTipService.SetInitialShowDelay(this, 600);
	}

	internal bool On
	{
		get => _on;
		set
		{
			if (_on != value)
			{
				_on = value;
				InvalidateVisual();
			}
		}
	}

	internal void Shows(int sign, string word)
	{
		string s = sign == 0 ? "" : char.ConvertFromUtf32(sign);
		if (s != _sign || word != _word)
		{
			(_sign, _word) = (s, word);
			_signDrawn = _wordDrawn = null;
			InvalidateMeasure();
			InvalidateVisual();
		}
	}

	private void Make()
	{
		double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		Brush ink = Filled ? Brushes.White : _on && _look.Mac ? _look.Ink : _look.Ink;
		if (_drawnOn != _on || _drawnActive != IsEnabled)
		{
			(_drawnOn, _drawnActive) = (_on, IsEnabled);
			_signDrawn = _wordDrawn = _arrow = null;
		}
		if (_sign.Length > 0)
		{
			_signDrawn ??= new OneLine(_sign, _look.Signs, SignSize, ink, dpi);
		}
		if (_word.Length > 0)
		{
			_wordDrawn ??= new OneLine(_word, _look.Face, WordSize, ink, dpi);
		}
		if (_menu)
		{
			_arrow ??= new OneLine("\uE70D", _look.Signs, 8.0, Filled ? Brushes.White : _look.Ink2, dpi);
		}
	}

	internal bool QaOnlySign => _word.Length == 0 && _sign.Length > 0 && !_menu;

	private double Side => _word.Length > 0 ? 9.0 : 6.0;

	protected override Size MeasureOverride(Size available)
	{
		Make();
		double w = 2.0 * Side;
		w += _signDrawn != null ? 18.0 : 0.0;
		w += _wordDrawn != null ? Math.Ceiling(_wordDrawn.Width) + (_signDrawn != null ? 7.0 : 0.0) : 0.0;
		w += _arrow != null && !Filled ? 13.0 : 0.0;
		return new Size(double.IsNaN(Width) ? w : Width, double.IsNaN(Height) ? 28.0 : Height);
	}

	protected override Size ArrangeOverride(Size size) => size;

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

	protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
	{
		base.OnIsPressedChanged(e);
		InvalidateVisual();
	}

	protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
	{
		base.OnPropertyChanged(e);
		if (e.Property == IsEnabledProperty)
		{
			InvalidateVisual();
		}
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, r = Round || _look.Kind == StyleKind.Mac ? h / 2.0 : _look.Kind == StyleKind.Windows11 ? 4.0 : _look.Round;
		Rect all = new Rect(0.0, 0.0, w, h);
		dc.DrawRectangle(Brushes.Transparent, null, all);
		Make();
		bool over = IsMouseOver && IsEnabled;
		if (Filled)
		{
			dc.DrawRectangle(_look.Accent, null, all);
			if (over)
			{
				dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(IsPressed ? (byte)0x30 : (byte)0x20, 0, 0, 0)), null, all);
			}
		}
		else if (Round)
		{
			// the glass balls of Windows 7
			dc.DrawEllipse(IsEnabled ? _look.Picked : _look.PickedFar, IsEnabled ? _look.PickedEdge : _look.FarEdge, new Point(w / 2.0, h / 2.0), w / 2.0 - 0.75, h / 2.0 - 0.75);
			if (over)
			{
				dc.DrawEllipse(_look.Drop, null, new Point(w / 2.0, h / 2.0), w / 2.0 - 1.5, h / 2.0 - 1.5);
			}
		}
		else if (over || _on)
		{
			Pen? edge = _look.Kind is StyleKind.Windows81 or StyleKind.Windows7 ? _on ? _look.PickedEdge : _look.RowEdge : null;
			Rect at = edge == null ? all : new Rect(0.5, 0.5, w - 1.0, h - 1.0);
			dc.DrawRoundedRectangle(_on ? _look.Mac || _look.Kind == StyleKind.Windows11 ? _look.SidePicked : _look.Picked : _look.SideHover, edge, at, r, r);
			if (IsPressed || (over && _on))
			{
				dc.DrawRoundedRectangle(_look.SideHover, null, at, r, r);
			}
		}
		if (!IsEnabled)
		{
			dc.PushOpacity(0.36);
		}
		double x = Side, part = (_signDrawn != null ? 18.0 : 0.0) + (_wordDrawn != null ? _wordDrawn.Width + (_signDrawn != null ? 7.0 : 0.0) : 0.0) + (_arrow != null && !Filled ? 13.0 : 0.0);
		x = Math.Max(x, Math.Round((w - part) / 2.0));
		if (_signDrawn != null)
		{
			_signDrawn.Draw(dc, Math.Round(x + (18.0 - _signDrawn.Width) / 2.0), Math.Round((h - _signDrawn.Height) / 2.0));
			x += 18.0 + (_wordDrawn != null ? 7.0 : 0.0);
		}
		if (_wordDrawn != null)
		{
			_wordDrawn.Draw(dc, x, Math.Round((h - _wordDrawn.Height) / 2.0) - (_look.Kind == StyleKind.Windows11 ? 1.0 : 0.0));
			x += _wordDrawn.Width;
		}
		if (_arrow != null && !Filled)
		{
			_arrow.Draw(dc, Math.Round(x + 5.0), Math.Round((h - _arrow.Height) / 2.0) + 1.0);
		}
		if (!IsEnabled)
		{
			dc.Pop();
		}
	}
}
