#nullable enable

using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

internal enum CalcPart { Digit, Act, Sign, Equal, Science, Quiet }

// A key of the calculator, drawn by itself: round on a Mac, otherwise as the style has it.
internal sealed class CalcKey : Button
{
	private readonly FilesLook _look;

	private readonly CalcPart _part;

	private string _word;

	private readonly bool _sign;   // a picture of the sign font

	private OneLine? _drawn;

	private bool _on, _drawnActive = true;

	private Spring? _give, _lit;

	internal string Gives = "";   // what it writes

	internal CalcKey(FilesLook look, CalcPart part, string word, string name, Action act, bool sign = false)
	{
		(_look, _part, _word, _sign) = (look, part, word, sign);
		OverridesDefaultStyle = true;
		Style = null;
		Focusable = false;
		SnapsToDevicePixels = true;
		AutomationProperties.SetName(this, name);
		if (name != word)
		{
			ToolTip = name;
			ToolTipService.SetInitialShowDelay(this, 700);
		}
		Click += delegate { act(); };
	}

	internal bool On
	{
		get => _on;
		set
		{
			if (_on != value)
			{
				_on = value;
				_drawn = null;
				InvalidateVisual();
			}
		}
	}

	internal string Word
	{
		get => _word;
		set
		{
			if (_word != value)
			{
				(_word, _drawn) = (value, null);
				InvalidateVisual();
			}
		}
	}

	// Pressed on the keyboard: seen here too.
	internal void Flash()
	{
		if (!Motion.Enabled || !IsVisible)
		{
			return;
		}
		_lit ??= new Spring(0.0, 0.30, 1.0, 0.01);
		_lit.Jump(1.0);
		_lit.Target = 0.0;
		Frames.Run(Fades);
		InvalidateVisual();
	}

	private bool Fades(double dt)
	{
		bool more = _lit!.Step(dt) && IsVisible;
		if (!more)
		{
			_lit.Jump(0.0);
		}
		InvalidateVisual();
		return more;
	}

	protected override Size MeasureOverride(Size available) => new Size(double.IsNaN(Width) ? 40.0 : Width, double.IsNaN(Height) ? 40.0 : Height);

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

	protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
	{
		base.OnPropertyChanged(e);
		if (e.Property == IsEnabledProperty)
		{
			InvalidateVisual();
		}
	}

	protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
	{
		base.OnIsPressedChanged(e);
		InvalidateVisual();
		if (_look.Mac && _part != CalcPart.Quiet && Motion.AllowPress)
		{
			_give ??= new Spring(1.0, 0.24, 0.52, 0.002);
			_give.Target = IsPressed ? 0.93 : 1.0;
			RenderTransformOrigin = new Point(0.5, 0.5);
			Frames.Run(Moves);
		}
	}

	private bool Moves(double dt)
	{
		bool more = _give!.Step(dt) && IsVisible;
		RenderTransform = _give.Value == 1.0 || (!more && !IsPressed) ? null : new ScaleTransform(_give.Value, _give.Value);
		return more;
	}

	private Color Ink => ((SolidColorBrush)_look.Ink).Color;

	private Brush Wash(double a) => new SolidColorBrush(Color.FromArgb((byte)(a * 255.0), Ink.R, Ink.G, Ink.B));

	// White or black, whichever is read better on the accent.
	private Brush OnAccent
	{
		get
		{
			Color a = ((SolidColorBrush)_look.Accent).Color;
			return FlyoutPalette.Contrast(Colors.White, a) >= 3.0 || FlyoutPalette.Contrast(Colors.White, a) > FlyoutPalette.Contrast(Colors.Black, a) ? Brushes.White : Brushes.Black;
		}
	}

	private bool Strong => _part == CalcPart.Equal || (_look.Mac && _part == CalcPart.Sign) || (_part != CalcPart.Quiet && _on);

	private (Brush? Body, Pen? Edge) Body()
	{
		if (Strong)
		{
			return _look.Kind == StyleKind.Windows7 ? (_look.Accent, _look.PickedEdge) : (_look.Accent, null);
		}
		if (_part == CalcPart.Quiet)
		{
			return (null, null);
		}
		bool dark = _look.Dark;
		switch (_look.Kind)
		{
		case StyleKind.Mac:
			return _part switch
			{
				CalcPart.Digit => (_look.Lifted, dark ? null : new Pen(_look.Rim, 1.0)),
				CalcPart.Act => (Wash(dark ? 0.32 : 0.16), null),
				_ => (Wash(dark ? 0.085 : 0.065), null)
			};
		case StyleKind.Windows11:
			return _part == CalcPart.Digit ? (dark ? Wash(0.10) : _look.Field, new Pen(_look.FieldEdge, 1.0)) : (dark ? Wash(0.055) : Wash(0.03), new Pen(_look.FieldEdge, 1.0));
		case StyleKind.Windows81:
			return (Wash(_part == CalcPart.Digit ? dark ? 0.14 : 0.10 : dark ? 0.07 : 0.05), null);
		default:
			return (_part == CalcPart.Digit ? _look.PickedFar : _look.Bar, _look.FarEdge);
		}
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		double r = _look.Kind switch { StyleKind.Mac => Math.Min(w, h) / 2.0, StyleKind.Windows11 => 4.0, StyleKind.Windows7 => 3.0, _ => 0.0 };
		Rect all = new Rect(0.0, 0.0, w, h);
		dc.DrawRectangle(Brushes.Transparent, null, all);
		(Brush? body, Pen? edge) = Body();
		if (edge != null)
		{
			all = new Rect(0.5, 0.5, w - 1.0, h - 1.0);
		}
		if (body != null)
		{
			dc.DrawRoundedRectangle(body, edge, all, r, r);
		}
		double lit = Math.Max(IsPressed ? 1.0 : 0.0, _lit?.Value ?? 0.0), over = IsEnabled ? Math.Max(IsMouseOver ? 0.45 : 0.0, lit) : 0.0;
		if (over > 0.0)
		{
			Color c = Strong ? _look.Dark ? Colors.White : Colors.Black : Ink;
			dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)(over * (Strong ? 0x38 : 0x26)), c.R, c.G, c.B)), null, all, r, r);
		}
		if (_drawnActive != IsEnabled)
		{
			(_drawnActive, _drawn) = (IsEnabled, null);
		}
		if (_drawn == null)
		{
			double size = _sign ? 18.0 : _part switch { CalcPart.Digit => _look.Mac ? 25.0 : 18.0, CalcPart.Act => _look.Mac ? 21.0 : 16.0, CalcPart.Sign or CalcPart.Equal => _look.Mac ? 28.0 : 21.0, CalcPart.Science => _look.Mac ? 16.0 : 15.0, _ => 12.0 };
			Brush ink = Strong ? OnAccent : _part == CalcPart.Quiet ? _look.Ink2 : _look.Ink;
			_drawn = new OneLine(_word, _sign ? _look.Signs : _part is CalcPart.Digit && !_look.Mac ? _look.Strong : _look.Face, size, ink, dpi, w - 4.0);
		}
		if (!IsEnabled)
		{
			dc.PushOpacity(0.36);
		}
		_drawn.Draw(dc, Math.Round((w - _drawn.Width) / 2.0), Math.Round((h - _drawn.Height) / 2.0) - (_part is CalcPart.Sign or CalcPart.Equal && !_sign ? 1.0 : 0.0));
		if (!IsEnabled)
		{
			dc.Pop();
		}
	}
}

// The large number: as large as it fits, and words when there is none.
internal sealed class CalcFigure : FrameworkElement
{
	private readonly FilesLook _look;

	private string _text = "0";

	private bool _words, _done = true;

	internal CalcFigure(FilesLook look)
	{
		_look = look;
		SnapsToDevicePixels = true;
	}

	internal string Text => _text;

	internal bool Words => _words;

	internal double QaSize { get; private set; }

	internal void Show(string text, bool words, bool done)
	{
		if ((text, words, done) != (_text, _words, _done))
		{
			(_text, _words, _done) = (text, words, done);
			AutomationProperties.SetName(this, text);
			InvalidateVisual();
		}
	}

	protected override Size MeasureOverride(Size available) => new Size(0.0, 56.0);

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
		if (w < 10.0)
		{
			return;
		}
		Typeface face = new Typeface(new FontFamily(_look.Mac ? "Segoe UI Light" : "Segoe UI Semibold"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
		double size = _words ? 18.0 : _look.Mac ? 48.0 : 40.0;
		Brush ink = _words ? _look.Ink2 : _look.Ink;
		OneLine line = new OneLine(_text, _words ? _look.Face : face, size, ink, dpi);
		while (line.Width > w && size > 11.0)
		{
			size = Math.Max(11.0, Math.Min(size - 1.0, Math.Floor(size * w / line.Width)));
			line = new OneLine(_text, _words || size < 18.0 ? _look.Face : face, size, ink, dpi);
		}
		if (line.Width > w)
		{
			line = new OneLine(_text, _look.Face, size, ink, dpi, w);
		}
		QaSize = size;
		if (!_done && !_words)
		{
			dc.PushOpacity(0.72);   // (still being typed)
		}
		line.Draw(dc, Math.Max(0.0, Math.Round(w - line.Width)), Math.Round((h - line.Height) / 2.0));
		if (!_done && !_words)
		{
			dc.Pop();
		}
	}
}

// One line of the history: what was typed, and what came out.
internal sealed class CalcLine : Button
{
	private readonly FilesLook _look;

	private readonly string _typed, _result;

	private OneLine? _a, _b;

	private double _made;

	internal CalcLine(FilesLook look, string typed, string result, Action act)
	{
		(_look, _typed, _result) = (look, typed, result);
		OverridesDefaultStyle = true;
		Style = null;
		Focusable = false;
		Height = 50.0;
		AutomationProperties.SetName(this, typed + " = " + result);
		ToolTip = typed + " =\n" + result;
		ToolTipService.SetInitialShowDelay(this, 900);
		Click += delegate { act(); };
	}

	protected override Size MeasureOverride(Size available) => new Size(0.0, 50.0);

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

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, r = _look.Kind switch { StyleKind.Mac => 8.0, StyleKind.Windows11 => 4.0, StyleKind.Windows7 => 3.0, _ => 0.0 }, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		Rect all = new Rect(0.0, 1.0, w, 48.0);
		dc.DrawRoundedRectangle(IsPressed ? _look.SidePicked : IsMouseOver ? _look.SideHover : Brushes.Transparent, null, all, r, r);
		if (_a == null || _made != w)
		{
			_a = new OneLine(_typed, _look.Face, 12.0, _look.Ink2, dpi, w - 20.0);
			_b = new OneLine(_result, _look.Strong, 15.0, _look.Ink, dpi, w - 20.0);
			_made = w;
		}
		_a.Draw(dc, Math.Round(w - 10.0 - _a.Width), 7.0);
		_b!.Draw(dc, Math.Round(w - 10.0 - _b.Width), 23.0);
	}
}
