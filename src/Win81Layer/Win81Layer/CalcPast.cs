#nullable enable

using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// One line of the history: what was typed, and what came out.
internal sealed class CalcLine : Button
{
	private readonly CalcPaint _paint;

	private readonly string _typed, _result;

	private OneLine? _a, _b;

	private double _made;

	private bool _turned;   // pressed in high contrast: on the colour of what is chosen

	private Spring? _come;

	private TranslateTransform? _move;

	internal CalcLine(CalcPaint paint, string typed, string result, Action act)
	{
		(_paint, _typed, _result) = (paint, typed, result);
		OverridesDefaultStyle = true;
		Style = null;
		Focusable = false;
		SnapsToDevicePixels = true;
		AutomationProperties.SetName(this, typed + " = " + result);
		ToolTip = typed + " =\n" + result;
		ToolTipService.SetInitialShowDelay(this, 900);
		Click += delegate { act(); };
	}

	// It has just been added: it comes down from the number.
	internal void Come()
	{
		if (!Motion.Enabled)
		{
			return;
		}
		_come = new Spring(1.0, 0.26, 0.9, 0.004);
		_come.Go(0.0, MacSprings.Of27.Move);
		RenderTransform = _move = new TranslateTransform(0.0, -14.0);
		Opacity = 0.0;
		Frames.Run(Comes);
	}

	private bool Comes(double dt)
	{
		bool more = _come!.Step(dt);
		_move!.Y = -14.0 * _come.Value;
		Opacity = Math.Clamp(1.0 - _come.Value, 0.0, 1.0);
		return more;
	}

	protected override Size MeasureOverride(Size room) => new Size(0.0, room.Width >= 250.0 ? 60.0 : 50.0);   // (larger beside a large calculator)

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
		double w = ActualWidth, r = _paint.Kind switch { StyleKind.Mac => 8.0, StyleKind.Windows11 => 4.0, StyleKind.Windows7 => 3.0, _ => 0.0 }, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		bool large = w >= 250.0;
		Rect all = new Rect(0.0, 1.0, w, ActualHeight - 2.0);
		dc.DrawRoundedRectangle(IsPressed ? _paint.L.SidePicked : IsMouseOver ? _paint.L.SideHover : Brushes.Transparent, null, all, r, r);
		bool turned = _paint.Plain && IsPressed;
		if (_a == null || _made != w || _turned != turned)
		{
			_turned = turned;
			_a = new OneLine(_typed, _paint.Word, large ? 14.0 : 12.0, turned ? _paint.L.SidePickedInk : _paint.L.Ink2, dpi, w - 20.0);
			_b = CalcPaint.Fit(_result, _paint.L.Strong, large ? 18.0 : 15.0, turned ? _paint.L.SidePickedInk : _paint.L.Ink, dpi, w - 20.0, 11.0);
			_made = w;
		}
		_a.Draw(dc, Math.Round(w - 10.0 - _a.Width), large ? 8.0 : 7.0);
		_b!.Draw(dc, Math.Round(w - 10.0 - _b.Width), large ? 27.0 : 23.0);
	}
}
