#nullable enable

using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// The bits of the number, each of which can be turned with a click (or several by drawing over them). Those the word does not have
// are only hinted at, so that nothing moves when its length changes.
internal sealed class CalcBits : FrameworkElement
{
	private readonly CalcPaint _paint;

	private readonly Action<int> _turn;

	private ulong _raw, _was;

	private int _bits = 64, _rows = 2, _over = -1, _drawnTo = -1;

	private bool _sets;

	private Spring? _mix;

	internal CalcBits(CalcPaint paint, Action<int> turn)
	{
		(_paint, _turn) = (paint, turn);
		SnapsToDevicePixels = true;
		AutomationProperties.SetName(this, "Bits");
		ToolTipService.SetInitialShowDelay(this, 700);
	}

	protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

	internal void Show(ulong raw, int bits)
	{
		if ((raw, bits) == (_raw, _bits))
		{
			return;
		}
		if (Motion.Enabled && IsVisible)
		{
			_was = _raw;
			_mix ??= new Spring(1.0, 0.20, 1.0, 0.01);
			_mix.Jump(0.0);
			_mix.Target = 1.0;
			Frames.Run(Mixes);
		}
		(_raw, _bits) = (raw, bits);
		AutomationProperties.SetHelpText(this, Convert.ToString(unchecked((long)raw), 2));
		InvalidateVisual();
	}

	private bool Mixes(double dt)
	{
		bool more = _mix!.Step(dt) && IsVisible;
		if (!more)
		{
			_mix.Jump(1.0);
		}
		InvalidateVisual();
		return more;
	}

	internal int Rows
	{
		set
		{
			if (_rows != value)
			{
				_rows = value;
				InvalidateVisual();
			}
		}
	}

	protected override Size MeasureOverride(Size room) => room;

	// The place of a bit: groups of four with a gap, two of them with a larger one.
	internal Rect At(int bit)
	{
		int each = 64 / _rows, row = _rows - 1 - bit / each, n = each - 1 - bit % each;
		double w = ActualWidth, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, high = (ActualHeight + 2.0) / _rows;
		double small = Math.Max(1.0, Math.Round(w / each / 12.0)), four = Math.Round(w / each * 0.34), eight = Math.Round(w / each * 0.68);
		double gaps = (each - each / 4) * small + (each / 8) * four + (each / 8 - 1) * eight, cell = Math.Floor((w - gaps) / each * dpi) / dpi;
		// (what whole pixels leave over goes into the gaps between the groups, so that both ends are where the keys end)
		double left = w - each * cell - gaps, more = Math.Floor(left / (each / 8 + 2.0 * (each / 8 - 1)) * dpi) / dpi;
		four += more;
		eight += 2.0 * more;
		left = w - each * cell - (each - each / 4) * small - (each / 8) * four - (each / 8 - 1) * eight;
		eight += Math.Floor(left / (each / 8 - 1) * dpi) / dpi;
		double x = n * cell + (n - n / 4) * small + (n / 8 + (n % 8 >= 4 ? 1 : 0)) * four + n / 8 * eight, all = each * cell + (each - each / 4) * small + (each / 8) * four + (each / 8 - 1) * eight;
		return new Rect(Math.Round((w - all) * dpi) / dpi + x, Math.Round(row * high * dpi) / dpi, cell, Math.Round(high - 14.0));
	}

	private int Hit(Point p)
	{
		for (int i = 0; i < 64; i++)
		{
			Rect r = At(i);
			r.Inflate(1.5, 2.0);
			if (r.Contains(p))
			{
				return i;
			}
		}
		return -1;
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		int at = Hit(e.GetPosition(this));
		if (at != _over)
		{
			_over = at;
			ToolTip = at >= 0 && at < _bits ? $"Bit {at}" : null;
			InvalidateVisual();
		}
		if (IsMouseCaptured && at >= 0 && at < _bits && at != _drawnTo)
		{
			_drawnTo = at;
			if (((_raw >> at) & 1) == 1 != _sets)
			{
				_turn(at);
			}
		}
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		base.OnMouseLeave(e);
		_over = -1;
		InvalidateVisual();
	}

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonDown(e);
		e.Handled = true;
		Press(Hit(e.GetPosition(this)));
		CaptureMouse();
	}

	internal void Press(int at)
	{
		if (at < 0 || at >= _bits)
		{
			return;
		}
		(_drawnTo, _sets) = (at, ((_raw >> at) & 1) == 0);
		_turn(at);
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonUp(e);
		e.Handled = true;
		ReleaseMouseCapture();
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, mix = _mix?.Value ?? 1.0;
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
		if (w < 60.0 || h < 20.0)
		{
			return;
		}
		Rect one = At(0);
		double size = Math.Round(Math.Clamp(Math.Min(one.Width * 1.05, one.Height * 0.62), 8.0, 15.0)), round = _paint.Kind switch { StyleKind.Mac => Math.Min(5.0, one.Width * 0.32), StyleKind.Windows11 => 2.5, StyleKind.Windows7 => 2.0, _ => 0.0 };
		OneLine zero = new OneLine("0", _paint.Word, size, _paint.L.Ink2, dpi), lit = new OneLine("1", _paint.Digit, size, _paint.OnAccent, dpi);
		for (int i = 0; i < 64; i++)
		{
			Rect r = At(i);
			bool has = i < _bits, on = has && ((_raw >> i) & 1) == 1;
			double share = has && mix < 1.0 && ((_was >> i) & 1) == 1 != on ? on ? mix : 1.0 - mix : on ? 1.0 : 0.0;
			dc.PushOpacity(has ? 1.0 : 0.38);
			dc.DrawRoundedRectangle(_paint.Panel, _paint.Plain || _paint.Kind == StyleKind.Windows7 ? _paint.PanelEdge : null, _paint.Plain || _paint.Kind == StyleKind.Windows7 ? new Rect(r.X + 0.5, r.Y + 0.5, r.Width - 1.0, r.Height - 1.0) : r, round, round);
			dc.Pop();
			if (share > 0.0)
			{
				dc.PushOpacity(Math.Clamp(share, 0.0, 1.0));
				_paint.Bit(dc, r, round);
				dc.Pop();
			}
			if (i == _over && has)
			{
				dc.DrawRoundedRectangle(_paint.Soft, null, r, round, round);
			}
			if (has)
			{
				OneLine l = on ? lit : zero;
				l.Draw(dc, Math.Round((r.X + (r.Width - l.Width) / 2.0) * dpi) / dpi, Math.Round((r.Y + (r.Height - l.Height) / 2.0) * dpi) / dpi);
			}
			if (i % 8 == 0 || i % (64 / _rows) == 64 / _rows - 1)
			{
				// (which one it is, under every eighth and under the first of a row)
				OneLine n = new OneLine(i.ToString(), _paint.Word, one.Width > 15.0 ? 10.0 : 9.0, _paint.L.Ink2, dpi);
				dc.PushOpacity(has ? 0.80 : 0.35);
				n.Draw(dc, Math.Round((i % 8 == 0 ? r.Right - n.Width : r.X) * dpi) / dpi, r.Bottom + 1.0);
				dc.Pop();
			}
		}
	}
}

// One of the four forms of the number: a click makes its base the one that is typed, the small sign before it copies it.
internal sealed class CalcForm : Button
{
	internal readonly int Base;

	private readonly CalcPaint _paint;

	private readonly string _name;

	private readonly Action _copy;

	private string _text = "0";

	private bool _on, _two, _overCopy;

	private double _sign = -100.0;   // where the small sign to copy stands

	internal CalcForm(CalcPaint paint, int of, string name, string key, Action choose, Action copy)
	{
		(_paint, Base, _name, _copy) = (paint, of, name, copy);
		OverridesDefaultStyle = true;
		Style = null;
		Focusable = false;
		SnapsToDevicePixels = true;
		ToolTip = $"Type in {name.ToLowerInvariant()} ({key})";
		ToolTipService.SetInitialShowDelay(this, 900);
		Click += delegate
		{
			if (_overCopy && IsMouseOver)
			{
				_copy();
			}
			else
			{
				choose();
			}
		};
		Named();
	}

	private void Named() => AutomationProperties.SetName(this, _name + " " + _text);

	internal string Text
	{
		get => _text;
		set
		{
			if (_text != value)
			{
				_text = value;
				Named();
				InvalidateVisual();
			}
		}
	}

	internal bool On
	{
		get => _on;
		set
		{
			if (_on != value)
			{
				_on = value;
				AutomationProperties.SetItemStatus(this, value ? "selected" : "");
				InvalidateVisual();
			}
		}
	}

	internal bool TwoLines
	{
		set
		{
			if (_two != value)
			{
				_two = value;
				InvalidateVisual();
			}
		}
	}

	protected override Size MeasureOverride(Size room) => room;

	protected override Size ArrangeOverride(Size size) => size;

	protected override void OnMouseEnter(MouseEventArgs e)
	{
		base.OnMouseEnter(e);
		InvalidateVisual();
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		bool over = Math.Abs(e.GetPosition(this).X - _sign) < 13.0;
		if (over != _overCopy)
		{
			_overCopy = over;
			InvalidateVisual();
		}
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		base.OnMouseLeave(e);
		_overCopy = false;
		InvalidateVisual();
	}

	protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
	{
		base.OnIsPressedChanged(e);
		InvalidateVisual();
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		if (w < 40.0 || h < 8.0)
		{
			return;
		}
		double r = _paint.Kind switch { StyleKind.Mac => Math.Min(8.0, h / 2.0), StyleKind.Windows11 => 4.0, StyleKind.Windows7 => 3.0, _ => 0.0 };
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
		if (IsMouseOver || _on)
		{
			dc.PushOpacity(_on ? 1.0 : IsPressed ? 1.0 : 0.6);
			dc.DrawRoundedRectangle(_paint.Plain ? null : _paint.Soft, null, new Rect(0.0, 0.5, w, h - 1.0), r, r);
			dc.Pop();
		}
		double size = Math.Round(Math.Clamp((_two ? h / 1.62 : h) * 0.50, 11.0, 17.0)), left = 52.0;
		if (_on)
		{
			double tall = Math.Min(16.0, (_two ? h / 1.62 : h) * 0.58), y = Math.Round((h - tall) / 2.0);
			dc.DrawRoundedRectangle(_paint.L.Accent, null, new Rect(3.0, y, 3.0, tall), _paint.Kind is StyleKind.Mac or StyleKind.Windows11 ? 1.5 : 0.0, _paint.Kind is StyleKind.Mac or StyleKind.Windows11 ? 1.5 : 0.0);
		}
		OneLine label = new OneLine(Base switch { 16 => "HEX", 10 => "DEC", 8 => "OCT", _ => "BIN" }, _on ? _paint.L.Strong : _paint.Word, 11.0, _on ? _paint.L.Ink : _paint.L.Ink2, dpi);
		label.Draw(dc, 13.0, Math.Round((h - label.Height) / 2.0));
		const double right = 8.0;
		double room = w - left - right - 26.0, wide;
		Brush ink = _on ? _paint.L.Ink : _paint.L.Ink2;
		if (_two && _text.Length > 40)
		{
			// (the upper half of the bits above the lower one)
			int cut = _text.Length - 39;
			OneLine a = CalcPaint.Fit(_text.Substring(0, cut).Trim(), _paint.Code, size - 1.0, ink, dpi, room), b = CalcPaint.Fit(_text.Substring(cut).Trim(), _paint.Code, size - 1.0, ink, dpi, room);
			double top = Math.Round((h - a.Height - b.Height) / 2.0);
			a.Draw(dc, w - right - a.Width, top);
			b.Draw(dc, w - right - b.Width, top + Math.Round(a.Height));
			wide = Math.Max(a.Width, b.Width);
		}
		else
		{
			OneLine l = CalcPaint.Fit(_text, _paint.Code, size, ink, dpi, room);
			l.Draw(dc, Math.Round((w - right - l.Width) * dpi) / dpi, Math.Round((h - l.Height) / 2.0));
			wide = l.Width;
		}
		_sign = Math.Round(w - right - wide - 17.0);
		if (IsMouseOver)
		{
			OneLine copy = new OneLine("\uE8C8", _paint.L.Signs, 12.0, _overCopy ? _paint.L.Ink : _paint.L.Ink2, dpi);
			copy.Draw(dc, Math.Round(_sign - copy.Width / 2.0), Math.Round((h - copy.Height) / 2.0));
		}
	}
}
