#nullable enable

using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// The signs that are drawn and not written: they stand in the exact middle of their key, whatever the font does.
internal enum CalcMark { None, Plus, Minus, Times, Over, Equals }

// A key of the calculator, drawn by itself: round on a Mac (a capsule when it is much wider than high), otherwise as the style has it.
// It is as large as the pad it lies on makes it, and its word grows with it in whole steps.
internal sealed class CalcKey : Button
{
	private readonly CalcPaint _paint;

	private readonly CalcPart _part;

	private readonly CalcMark _mark;

	private readonly bool _sign;   // a picture of the sign font

	private string _word;

	private OneLine? _drawn;

	private double _drawnW, _drawnH;

	private bool _on;

	private Spring? _give, _lit;

	private ScaleTransform? _scale;

	private double _hold;   // how much longer a key that was pressed on the keyboard stays down

	private double _seen;   // the light it was last drawn with

	internal string Gives = "";   // what it writes

	internal CalcKey(CalcPaint paint, CalcPart part, string word, string name, Action act, CalcMark mark = CalcMark.None, bool sign = false)
	{
		(_paint, _part, _word, _mark, _sign) = (paint, part, word, mark, sign);
		OverridesDefaultStyle = true;
		Style = null;
		Focusable = false;
		SnapsToDevicePixels = true;
		Named(name);
		Click += delegate { act(); };
	}

	internal void Named(string name)
	{
		AutomationProperties.SetName(this, name);
		ToolTip = name == _word ? null : name;
		ToolTipService.SetInitialShowDelay(this, 900);
	}

	internal bool On
	{
		get => _on;
		set
		{
			if (_on != value)
			{
				(_on, _drawn) = (value, null);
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

	internal CalcPart Part => _part;

	// ----- pressed: bright at once, and it gives; let go: both come back softly

	// Pressed on the keyboard: seen here too, as if the finger had been on it.
	internal void Flash()
	{
		if (!Motion.Enabled || !IsVisible || IsPressed)
		{
			return;
		}
		_hold = 0.075;
		Press(true);
	}

	protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
	{
		base.OnIsPressedChanged(e);
		_hold = 0.0;
		Press(IsPressed);
	}

	private void Press(bool down)
	{
		_lit ??= new Spring(0.0, 0.42, 1.0, 0.01);
		if (down || !Motion.Enabled)
		{
			_lit.Jump(down ? 1.0 : 0.0);
		}
		_lit.Target = down ? 1.0 : 0.0;
		bool fresh = MacTokens.NewNow;
		if (fresh && !down && Motion.Enabled)
		{
			_lit.Fade(0.0, Motion.Still ? MacSprings.Of27.FadeOut : MacSprings.Of27.PressOut);
		}
		InvalidateVisual();
		if (!Motion.Enabled)
		{
			return;
		}
		if (_part != CalcPart.Quiet && Motion.AllowPress && _paint.Kind is not StyleKind.Windows11)
		{
			if (_scale == null)
			{
				RenderTransformOrigin = new Point(0.5, 0.5);
				RenderTransform = _scale = new ScaleTransform();
			}
			// (a Mac's key springs back a little past its size, the flat tile of Windows 8.1 and the button of Windows 7 only sink)
			_give ??= _paint.Mac ? new Spring(1.0, 0.26, 0.50, 0.001) : new Spring(1.0, 0.16, 1.0, 0.001);
			_give.Go(!down || Motion.Still ? 1.0 : fresh ? 0.96 : _paint.Mac ? 0.92 : 0.975, down ? MacSprings.Of27.Press : MacSprings.Of27.Release);
		}
		Frames.Run(Moves);
	}

	private bool Moves(double dt)
	{
		if (_hold > 0.0 && (_hold -= dt) <= 0.0 && !IsPressed)
		{
			_hold = 0.0;
			Press(false);
		}
		bool lights = _lit!.Step(dt), gives = _give?.Step(dt) ?? false;
		if (!IsVisible)
		{
			_lit.Jump(0.0);
			_give?.Jump(1.0);
			lights = gives = false;
			_hold = 0.0;
		}
		if (_lit.Value != _seen)
		{
			InvalidateVisual();
		}
		if (_scale != null && _give != null && _scale.ScaleX != _give.Value)
		{
			_scale.ScaleX = _scale.ScaleY = _give.Value;
		}
		return lights || gives || _hold > 0.0;
	}

	internal void QaPressed(bool down) => Press(down);

	internal (double Lit, double Size) QaPress => (_lit?.Value ?? 0.0, _scale?.ScaleX ?? 1.0);

	// ----- size

	protected override Size MeasureOverride(Size room) => new Size(double.IsInfinity(room.Width) ? 40.0 : room.Width, double.IsInfinity(room.Height) ? 40.0 : room.Height);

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

	// ----- the picture

	private bool Strong => _part == CalcPart.Equal || (_paint.Mac && _part == CalcPart.Sign) || (_part != CalcPart.Quiet && _on);

	private double WordSize(double h)
	{
		bool mac = _paint.Mac;
		if (_sign)
		{
			return Math.Round(Math.Clamp(h * 0.29, 14.0, 34.0));
		}
		(double share, double least, double most) = _part switch
		{
			CalcPart.Digit => mac ? (h < 50.0 ? 0.43 : 0.40, 15.0, 52.0) : (0.36, 14.0, 34.0),
			CalcPart.Act => mac ? (0.33, 13.0, 40.0) : (0.31, 13.0, 26.0),
			CalcPart.Quiet => (0.43, 11.0, 15.0),
			_ => mac ? (0.25, 11.0, 26.0) : (0.29, 11.0, 22.0)
		};
		return Math.Round(Math.Clamp(h * share, least, most));
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		if (w < 4.0 || h < 4.0)
		{
			return;
		}
		bool strong = Strong, on = IsEnabled;
		_seen = _lit?.Value ?? 0.0;
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
		if (!on)
		{
			dc.PushOpacity(_part == CalcPart.Quiet ? 0.36 : 0.42);
		}
		_paint.Key(dc, _part, strong, w, h, on && IsMouseOver ? 1.0 : 0.0, on ? _lit?.Value ?? 0.0 : 0.0);
		Brush ink = strong ? _paint.OnAccent : _part == CalcPart.Quiet ? _paint.L.Ink2 : _paint.L.Ink;
		if (_mark != CalcMark.None)
		{
			Mark(dc, w, h, dpi, ink);
		}
		else
		{
			if (_drawn == null || _drawnW != w || _drawnH != h)
			{
				_drawn = CalcPaint.Fit(_word, _sign ? _paint.L.Signs : _part == CalcPart.Digit ? _paint.Digit : _paint.Word, WordSize(h), ink, dpi, w - (_paint.Mac ? Math.Min(12.0, w * 0.22) : 6.0));
				(_drawnW, _drawnH) = (w, h);
			}
			_drawn.Draw(dc, Math.Round((w - _drawn.Width) / 2.0 * dpi) / dpi, Math.Round((h - _drawn.Height) / 2.0 * dpi) / dpi);
		}
		if (!on)
		{
			dc.Pop();
		}
	}

	private void Mark(DrawingContext dc, double w, double h, double dpi, Brush ink)
	{
		bool mac = _paint.Mac, soft = mac || _paint.Kind == StyleKind.Windows11;
		double size = Math.Min(h, w * 1.1), arm = Math.Round(size * (mac ? 0.135 : 0.115) * dpi) / dpi, thick = Math.Max(mac ? 1.6 : 1.3, size * (mac ? 0.036 : 0.024));
		thick = thick > 1.75 ? Math.Round(thick * dpi) / dpi : thick;
		double x = w / 2.0, y = h / 2.0, r = soft ? thick / 2.0 : 0.0;
		// (the middle on a pixel or between two, so that the lines are sharp)
		double odd = Math.Round(thick * dpi) % 2.0 == 1.0 ? 0.5 / dpi : 0.0;
		(x, y) = (Math.Floor(x * dpi) / dpi + odd, Math.Floor(y * dpi) / dpi + odd);
		void Across(double at, double half) => dc.DrawRoundedRectangle(ink, null, new Rect(x - half, at - thick / 2.0, 2.0 * half, thick), r, r);
		void Upright(double half) => dc.DrawRoundedRectangle(ink, null, new Rect(x - thick / 2.0, y - half, thick, 2.0 * half), r, r);
		switch (_mark)
		{
		case CalcMark.Plus:
			Across(y, arm);
			dc.DrawRoundedRectangle(ink, null, new Rect(x - thick / 2.0, y - arm, thick, arm - thick / 2.0), r, r);
			dc.DrawRoundedRectangle(ink, null, new Rect(x - thick / 2.0, y + thick / 2.0, thick, arm - thick / 2.0), r, r);
			dc.DrawRectangle(ink, null, new Rect(x - thick / 2.0, y - thick, thick, 2.0 * thick));
			break;
		case CalcMark.Minus:
			Across(y, arm);
			break;
		case CalcMark.Times:
			dc.PushTransform(new RotateTransform(45.0, x, y));
			Across(y, arm * 1.08);
			Upright(arm * 1.08);
			dc.Pop();
			break;
		case CalcMark.Over:
			double dot = Math.Max(1.1, thick * 0.78), off = Math.Round(arm * 0.78 * dpi) / dpi;
			Across(y, arm);
			if (soft)
			{
				dc.DrawEllipse(ink, null, new Point(x, y - off), dot, dot);
				dc.DrawEllipse(ink, null, new Point(x, y + off), dot, dot);
			}
			else
			{
				dc.DrawRectangle(ink, null, new Rect(x - dot, y - off - dot, 2.0 * dot, 2.0 * dot));
				dc.DrawRectangle(ink, null, new Rect(x - dot, y + off - dot, 2.0 * dot, 2.0 * dot));
			}
			break;
		default:
			double apart = Math.Round(Math.Max(thick * 1.35, arm * 0.44) * dpi) / dpi;
			Across(y - apart, arm);
			Across(y + apart, arm);
			break;
		}
	}
}

// Keys in rows, all of one size, with the same gap between them in both directions.
internal sealed class CalcPad : Panel
{
	internal readonly int Columns;

	private double _w = 40.0, _h = 40.0, _gap = 4.0;

	internal CalcPad(int columns, params CalcKey[] keys)
	{
		Columns = columns;
		foreach (CalcKey k in keys)
		{
			Children.Add(k);
		}
	}

	internal void Cells(double w, double h, double gap)
	{
		if ((w, h, gap) != (_w, _h, _gap))
		{
			(_w, _h, _gap) = (w, h, gap);
			InvalidateMeasure();
			InvalidateArrange();
		}
	}

	internal int Rows => (Children.Count + Columns - 1) / Columns;

	protected override Size MeasureOverride(Size room)
	{
		Size one = new Size(_w, _h);
		foreach (UIElement k in Children)
		{
			k.Measure(one);
		}
		return new Size(Columns * (_w + _gap) - _gap, Rows * (_h + _gap) - _gap);
	}

	protected override Size ArrangeOverride(Size size)
	{
		for (int i = 0; i < Children.Count; i++)
		{
			Children[i].Arrange(new Rect(i % Columns * (_w + _gap), i / Columns * (_h + _gap), _w, _h));
		}
		return size;
	}
}
