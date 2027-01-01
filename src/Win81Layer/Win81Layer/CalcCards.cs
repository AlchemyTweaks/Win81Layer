#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// One side of the converter: its unit, which opens the list, and its number, which can be typed in.
internal sealed class CalcCard : Panel
{
	internal readonly TextBox Box;

	internal readonly FilesButton Unit;

	private readonly CalcPaint _paint;

	private string _sign = "";

	private OneLine? _signDrawn;

	private bool _on;

	internal CalcCard(CalcPaint paint, TextBox box, FilesButton unit)
	{
		(_paint, Box, Unit) = (paint, box, unit);
		SnapsToDevicePixels = true;
		Children.Add(unit);
		Children.Add(box);
		box.TextChanged += delegate { Fits(); };
		box.GotKeyboardFocus += delegate { BoxTaken?.Invoke(); };
	}

	internal Action? BoxTaken;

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

	internal string Sign
	{
		set
		{
			if (_sign != value)
			{
				(_sign, _signDrawn) = (value, null);
				InvalidateVisual();
			}
		}
	}

	private bool Twice => ActualHeight >= 70.0;

	private double _roomW;

	private double Largest(double h) => Math.Round(Math.Clamp(h >= 70.0 ? (h - 30.0) * 0.66 : h * 0.44, 18.0, 56.0));

	// The number as large as it goes into the card.
	private void Fits()
	{
		if (_roomW < 20.0)
		{
			return;
		}
		double size = Largest(ActualHeight), dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		for (int i = 0; i < 12 && size > 12.0; i++)
		{
			double wide = new OneLine(Box.Text, _paint.Number, size, _paint.L.Ink, dpi).Width;
			if (wide <= _roomW - 6.0)
			{
				break;
			}
			size = Math.Max(12.0, Math.Min(size - 1.0, Math.Floor(size * (_roomW - 6.0) / wide)));
		}
		if (Box.FontSize != size)
		{
			Box.FontSize = size;
		}
	}

	protected override Size MeasureOverride(Size room)
	{
		Unit.Measure(new Size(room.Width, 32.0));
		Box.Measure(room);
		return room;
	}

	protected override Size ArrangeOverride(Size size)
	{
		double w = size.Width, h = size.Height, side = _paint.Mac ? 7.0 : 5.0, high = Unit.DesiredSize.Height;
		double wide = Math.Min(Unit.DesiredSize.Width, w * (h >= 70.0 ? 0.80 : 0.58));
		if (h >= 70.0)
		{
			Unit.Arrange(new Rect(side, 6.0, wide, high));
			_roomW = w - 28.0;
			Box.Arrange(new Rect(14.0, 6.0 + high - 2.0, Math.Max(0.0, _roomW), Math.Max(0.0, h - high - 8.0)));
		}
		else
		{
			Unit.Arrange(new Rect(side, Math.Round((h - high) / 2.0), wide, high));
			_roomW = w - side - wide - 20.0;
			Box.Arrange(new Rect(side + wide + 6.0, 2.0, Math.Max(0.0, _roomW), Math.Max(0.0, h - 4.0)));
		}
		Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, (Action)Fits);
		return size;
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonUp(e);
		Box.Focus();
	}

	protected override void OnRender(DrawingContext dc)
	{
		Rect all = new Rect(RenderSize);
		_paint.Box(dc, all, _paint.Corner, _on ? _paint.PanelOn : _paint.Panel, _on ? _paint.PanelOnEdge ?? _paint.PanelEdge : _paint.PanelEdge);
		if (Twice && _sign.Length > 0)
		{
			_signDrawn ??= new OneLine(_sign, _paint.Word, 13.0, _paint.L.Ink2, VisualTreeHelper.GetDpi(this).PixelsPerDip, 110.0);
			_signDrawn.Draw(dc, Math.Round(all.Width - 16.0 - _signDrawn.Width), Math.Round(6.0 + (Unit.DesiredSize.Height - _signDrawn.Height) / 2.0));
		}
	}
}

// A line of a list: words at the left, something quieter at the right.
internal sealed class CalcRow : Button
{
	private readonly CalcPaint _paint;

	private readonly string _left;

	private readonly bool _numbers;   // the right one is what counts

	private string _right;

	private OneLine? _a, _b;

	private double _made;

	private bool _on, _aimed, _turned;

	internal CalcRow(CalcPaint paint, string left, string right, bool numbers, Action act)
	{
		(_paint, _left, _right, _numbers) = (paint, left, right, numbers);
		OverridesDefaultStyle = true;
		Style = null;
		Focusable = false;
		SnapsToDevicePixels = true;
		Named();
		Click += delegate { act(); };
	}

	private void Named() => AutomationProperties.SetName(this, _right.Length > 0 ? _left + ", " + _right : _left);

	internal string Right
	{
		get => _right;
		set
		{
			if (_right != value)
			{
				(_right, _b) = (value, null);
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
			_on = value;
			InvalidateVisual();
		}
	}

	internal bool Aimed   // by the arrow keys
	{
		get => _aimed;
		set
		{
			if (_aimed != value)
			{
				_aimed = value;
				InvalidateVisual();
			}
		}
	}

	internal void Press() => OnClick();

	internal bool Large;   // on a large window

	private bool Wide => Large || (_numbers && ActualWidth >= 250.0);

	protected override Size MeasureOverride(Size room)
	{
		bool tall = _paint.Kind is StyleKind.Mac or StyleKind.Windows11;
		return new Size(0.0, _numbers ? room.Width >= 250.0 ? 56.0 : 46.0 : Large ? tall ? 38.0 : 34.0 : tall ? 32.0 : 28.0);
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

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, r = _paint.Kind switch { StyleKind.Mac => 8.0, StyleKind.Windows11 => 4.0, StyleKind.Windows7 => 3.0, _ => 0.0 };
		dc.DrawRoundedRectangle(_on ? _paint.L.SidePicked : IsPressed ? _paint.L.SidePicked : IsMouseOver || _aimed ? _paint.L.SideHover : Brushes.Transparent, _aimed && _paint.Plain ? _paint.PanelOnEdge : null, new Rect(0.0, 1.0, w, h - 2.0), r, r);
		if (_on && _paint.Kind != StyleKind.Mac)
		{
			double half = _paint.Kind == StyleKind.Windows11 ? 1.5 : 0.0;
			dc.DrawRoundedRectangle(_paint.L.Accent, null, new Rect(0.0, Math.Round(h / 2.0) - 8.0, 3.0, 16.0), half, half);
		}
		bool turned = _paint.Plain && (_on || IsPressed);   // (on the colour of what is chosen, in high contrast)
		if (_made != w || _turned != turned)
		{
			(_a, _b, _made, _turned) = (null, null, w, turned);
		}
		Brush ink = turned ? _paint.L.SidePickedInk : _paint.L.Ink, ink2 = turned ? _paint.L.SidePickedInk : _paint.L.Ink2;
		if (_numbers)
		{
			_a ??= new OneLine(_left, _paint.Word, Wide ? 13.0 : 12.0, ink2, dpi, w - 20.0);
			_b ??= CalcPaint.Fit(_right, _paint.L.Strong, Wide ? 18.0 : 15.0, ink, dpi, w - 20.0, 11.0);
			_a.Draw(dc, Math.Round(w - 10.0 - _a.Width), Wide ? 7.0 : 5.0);
			_b.Draw(dc, Math.Round(w - 10.0 - _b.Width), Wide ? 25.0 : 21.0);
			return;
		}
		_b ??= new OneLine(_right, _paint.Word, 12.0, ink2, dpi, 130.0);
		_a ??= new OneLine(_left, _paint.Word, Wide ? 14.0 : 13.0, ink, dpi, Math.Max(20.0, w - 30.0 - _b.Width));
		_a.Draw(dc, 12.0, Math.Round((h - _a.Height) / 2.0));
		_b.Draw(dc, Math.Round(w - 12.0 - _b.Width), Math.Round((h - _b.Height) / 2.0));
	}
}

// The list of units that comes up over the keys: typed letters make it shorter, over all kinds of units if none of this one fits.
internal sealed class CalcPick : Grid
{
	private readonly CalcPaint _paint;

	private readonly StackPanel _list = new StackPanel { Margin = new Thickness(0.0, 0.0, 10.0, 0.0) };

	private readonly ScrollViewer _scroll;

	private readonly TextBlock _none;

	internal readonly TextBox Box;

	private readonly Func<string, IEnumerable<CalcUnit>> _find;

	private readonly Action<CalcUnit> _taken;

	private readonly CalcUnit _now;

	private int _aim;

	private readonly Spring _come = new Spring(1.0, 0.24, 0.92, 0.003);

	private readonly TranslateTransform _move = new TranslateTransform();

	internal CalcPick(CalcPaint paint, (Grid Field, TextBox Box) field, CalcUnit now, TextBlock none, Func<string, IEnumerable<CalcUnit>> find, Action<CalcUnit> taken, Action away)
	{
		(_paint, Box, _now, _find, _taken, _none) = (paint, field.Box, now, find, taken, none);
		SnapsToDevicePixels = true;
		RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		RowDefinitions.Add(new RowDefinition());
		DockPanel top = new DockPanel { Margin = new Thickness(8.0, 8.0, 8.0, 6.0) };
		FilesButton close = new FilesButton(paint.L, 0xE711, "", "Close the list (Esc)", away) { SignSize = 11.0, Margin = new Thickness(4.0, 0.0, 0.0, 0.0), VerticalAlignment = VerticalAlignment.Center };
		DockPanel.SetDock(close, Dock.Right);
		top.Children.Add(close);
		field.Field.Width = double.NaN;
		top.Children.Add(field.Field);
		_scroll = new ScrollViewer { Content = _list, Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, OverridesDefaultStyle = true, Template = NotesEditor.View, Margin = new Thickness(8.0, 0.0, 8.0, 8.0) };
		SetRow(_scroll, 1);
		SetRow(none, 1);
		none.Visibility = Visibility.Collapsed;
		Children.Add(top);
		Children.Add(_scroll);
		Children.Add(none);
		Box.TextChanged += delegate { List(); };
		List();
		if (Motion.Enabled)
		{
			RenderTransform = _move;
			_come.Go(0.0, MacSprings.Of27.Move);
			Comes(0.0);
			Frames.Run(Comes);
		}
	}

	private bool Comes(double dt)
	{
		bool more = _come.Step(dt) && (IsVisible || dt == 0.0 || _come.Value > 0.9);
		if (!more && dt > 0.0)
		{
			_come.Jump(0.0);
		}
		_move.Y = _come.Value * 22.0;
		Opacity = Math.Clamp(1.0 - _come.Value, 0.0, 1.0);
		return more;
	}

	private void List()
	{
		_list.Children.Clear();
		CalcUnit[] found = _find(Box.Text.Trim()).ToArray();
		bool mixed = found.Any(u => u.Kind != _now.Kind);
		foreach (CalcUnit u in found)
		{
			_list.Children.Add(new CalcRow(_paint, u.Name, mixed ? u.Kind.Name + "  " + u.Sign : u.Sign, false, delegate { _taken(u); }) { On = ReferenceEquals(u, _now), Tag = u });
		}
		_none.Visibility = found.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
		_aim = Box.Text.Trim().Length > 0 ? 0 : Math.Max(0, Array.IndexOf(found, _now));
		Aim(0);
	}

	internal void Aim(int by)
	{
		int n = _list.Children.Count;
		if (n == 0)
		{
			return;
		}
		_aim = Math.Clamp(_aim + by, 0, n - 1);
		for (int i = 0; i < n; i++)
		{
			((CalcRow)_list.Children[i]).Aimed = i == _aim && (by != 0 || Box.Text.Length > 0);
		}
				Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, (Action)delegate
		{
			double high = _list.Children.Count > _aim ? ((CalcRow)_list.Children[_aim]).ActualHeight : 0.0, y = _aim * high;
			if (y < _scroll.VerticalOffset || y + high > _scroll.VerticalOffset + _scroll.ViewportHeight)
			{
				_scroll.ScrollToVerticalOffset(y - _scroll.ViewportHeight / 2.0 + high / 2.0);
			}
		});
	}

	internal void Take()
	{
		if (_aim < _list.Children.Count)
		{
			_taken((CalcUnit)((CalcRow)_list.Children[_aim]).Tag);
		}
	}

	internal string[] QaNames => _list.Children.Cast<CalcRow>().Select(r => ((CalcUnit)r.Tag).Name).ToArray();

	protected override void OnRender(DrawingContext dc) => _paint.Box(dc, new Rect(RenderSize), _paint.Corner, _paint.Plate, _paint.PlateEdge);
}
