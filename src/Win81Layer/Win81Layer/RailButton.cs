#nullable enable

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// A place of the task manager, at its left side: a sign and a word. A button like any other to the keyboard and to screen
// readers, that draws itself: twelve of them made of elements were 7 ms of the window's opening.
internal sealed class RailButton : Button
{
	private static readonly Typeface Face = new Typeface(ActivityWindow.Ui, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Signs = new Typeface(ActivityWindow.Glyphs, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

	private readonly HubPalette _pal;

	private readonly string _sign, _word;

	private OneLine? _signDrawn, _wordDrawn;

	private bool _on, _dot, _small;

	internal RailButton(HubPalette pal, string sign, string word)
	{
		(_pal, _sign, _word) = (pal, sign, word);
		OverridesDefaultStyle = true;
	}

	internal bool On { get => _on; set { if (_on != value) { _on = value; Again(); } } }

	internal bool Dot { set { if (_dot != value) { _dot = value; InvalidateVisual(); } } }

	internal bool Small { set { if (_small != value) { _small = value; InvalidateVisual(); } } }

	private void Again()
	{
		_signDrawn = _wordDrawn = null;
		InvalidateVisual();
	}

	protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
	{
		base.OnDpiChanged(oldDpi, newDpi);
		Again();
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

	protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
	{
		base.OnIsPressedChanged(e);
		InvalidateVisual();
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, round = Look.Premium ? 7.0 : 0.0, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		dc.DrawRoundedRectangle(_on || IsPressed ? _pal.Pressed : IsMouseOver ? _pal.RowHover : Brushes.Transparent, null, new Rect(0.0, 0.0, w, h), round, round);
		if (_on && (IsMouseOver && !IsPressed))
		{
			dc.DrawRoundedRectangle(_pal.RowHover, null, new Rect(0.0, 0.0, w, h), round, round);
		}
		_signDrawn ??= new OneLine(_sign, Signs, 15.0, _on ? _pal.Ink : _pal.Ink2, dpi);
		_signDrawn.Draw(dc, 9.0, Math.Round((h - _signDrawn.Height) / 2.0));
		if (!_small)
		{
			_wordDrawn ??= new OneLine(_word, Face, 13.5, _on ? _pal.Ink : _pal.Ink2, dpi, Math.Max(8.0, w - 44.0));
			_wordDrawn.Draw(dc, 38.0, Math.Round((h - 1.0 - _wordDrawn.Height) / 2.0));
		}
		if (_dot)
		{
			dc.DrawEllipse(_pal.Error, null, new Point(26.5, 10.5), 3.5, 3.5);
		}
	}
}
