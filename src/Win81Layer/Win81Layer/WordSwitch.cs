#nullable enable

using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// Two words in one track, with what is chosen under a knob that glides from one to the other. A click anywhere takes the
// other one, like the arrow keys do. For screen readers it is a switch that is on with the second word.
internal sealed class WordSwitch : ToggleButton
{
	private static readonly Typeface Face = new Typeface(ActivityWindow.Ui, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

	private readonly HubPalette _pal;

	private readonly string _first, _second;

	private readonly Spring _knob = new Spring(0.0, 0.26, 0.92, 0.002);

	private readonly Func<double, bool> _step;

	internal WordSwitch(HubPalette pal, string first, string second, bool on, string name, Action<bool> set)
	{
		(_pal, _first, _second) = (pal, first, second);
		OverridesDefaultStyle = true;
		Height = 30.0;
		IsChecked = on;
		_knob.Jump(on ? 1.0 : 0.0);
		_step = Step;
		SetResourceReference(FocusVisualStyleProperty, "Metro81.Focus");
		AutomationProperties.SetName(this, name);
		Click += delegate { set(IsChecked == true); };
		Checked += delegate { Glide(); };
		Unchecked += delegate { Glide(); };
		Unloaded += delegate { Frames.Stop(_step); };
	}

	private void Glide()
	{
		_knob.Target = IsChecked == true ? 1.0 : 0.0;
		if (MacTokens.NewNow)
		{
			_knob.To(_knob.Target, MacTokens.Now.Springs.Control);
		}
		if (!IsLoaded || Motion.Mode is not (MotionMode.Authentic or MotionMode.Fast))
		{
			_knob.Jump(_knob.Target);
			InvalidateVisual();
			return;
		}
		Frames.Run(_step);
	}

	private bool Step(double dt)
	{
		_knob.Step(dt);
		InvalidateVisual();
		return !_knob.Resting;
	}

	internal double QaKnob => _knob.Value;

	private bool _mouse;

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		_mouse = true;
		base.OnMouseLeftButtonUp(e);
		_mouse = false;
	}

	// A click on the word that is already chosen changes nothing.
	protected override void OnToggle()
	{
		if (!_mouse || Mouse.GetPosition(this).X > ActualWidth / 2.0 != (IsChecked == true))
		{
			base.OnToggle();
		}
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		if (e.Key is Key.Left or Key.Right)
		{
			if (e.Key == Key.Right != (IsChecked == true))
			{
				IsChecked = e.Key == Key.Right;
				RaiseEvent(new RoutedEventArgs(ClickEvent, this));
			}
			e.Handled = true;
			return;
		}
		base.OnKeyDown(e);
	}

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

	protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
	{
		base.OnDpiChanged(oldDpi, newDpi);
		InvalidateVisual();
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, round = Look.Premium ? 8.0 : 0.0, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		dc.DrawRoundedRectangle(_pal.SegmentTrack ?? _pal.Field, _pal.SegmentTrack != null ? null : new Pen(_pal.CardBorder, 1.0), new Rect(0.5, 0.5, Math.Max(0.0, w - 1.0), Math.Max(0.0, h - 1.0)), round, round);
		const double inset = 2.0;
		double half = (w - inset * 2.0) / 2.0;
		Rect knob = new Rect(inset + half * _knob.Value, inset, Math.Max(0.0, half), Math.Max(0.0, h - inset * 2.0));
		dc.DrawRoundedRectangle(_pal.SegmentOn ?? _pal.ToggleOn, null, knob, Math.Max(0.0, round - 2.0), Math.Max(0.0, round - 2.0));
		for (int i = 0; i < 2; i++)
		{
			bool on = (IsChecked == true) == (i == 1);
			Brush ink = on ? _pal.SegmentInk ?? (_pal.Rest ? DarkRestPalette.InkOnAccent : Brushes.White) : IsMouseOver ? _pal.Ink : _pal.Ink2;
			OneLine word = new OneLine(i == 0 ? _first : _second, Face, 12.5, ink, dpi, Math.Max(8.0, half - 8.0));
			word.Draw(dc, Math.Round(inset + half * i + (half - word.Width) / 2.0), Math.Round((h - 1.0 - word.Height) / 2.0));
		}
	}
}
