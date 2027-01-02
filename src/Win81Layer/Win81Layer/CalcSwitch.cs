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

// A row of choices of which one is taken; what marks it slides from one to the other. It shows words where they fit, signs where they
// do not, and only the chosen one, with the others in a menu, where even those would be too much.
internal sealed class CalcSwitch : Panel
{
	internal enum Form { Words, Signs, One }

	private readonly CalcPaint _paint;

	private readonly List<Part> _parts = new List<Part>();

	private readonly Action<int> _chosen;

	private int _on;

	private Spring? _x, _w;

	private Rect[] _at = Array.Empty<Rect>();

	internal Form Shape { get; private set; }

	internal Func<ContextMenu>? Others;   // for the form with only one: the menu with all of them

	internal Action<ContextMenu, UIElement>? Hang;

	internal double Tall;

	internal double WordSize = 13.0;

	// parts: a word, a code point of the sign font (0: none), and the whole name for the hint and for screen readers.
	internal CalcSwitch(CalcPaint paint, string name, (string Word, int Sign, string Name)[] parts, int on, Action<int> chosen)
	{
		(_paint, _on, _chosen) = (paint, on, chosen);
		Tall = paint.Kind switch { StyleKind.Mac => 32.0, StyleKind.Windows11 => 32.0, _ => 26.0 };
		SnapsToDevicePixels = true;
		VerticalAlignment = VerticalAlignment.Center;
		AutomationProperties.SetName(this, name);
		for (int i = 0; i < parts.Length; i++)
		{
			int n = i;
			Part p = new Part(this, parts[i].Word, parts[i].Sign, parts[i].Name, delegate { Take(n); });
			_parts.Add(p);
			Children.Add(p);
		}
		Named();
	}

	private void Take(int i)
	{
		if (Shape == Form.One && Others != null)
		{
			Hang?.Invoke(Others(), _parts[_on]);
			return;
		}
		_chosen(i);
	}

	internal int On
	{
		get => _on;
		set
		{
			if (_on == value)
			{
				return;
			}
			_on = value;
			Named();
			if (Shape == Form.One)
			{
				InvalidateMeasure();
			}
			foreach (Part p in _parts)
			{
				p.InvalidateVisual();
			}
			if (_at.Length > 0 && Motion.Enabled && IsVisible && Shape != Form.One)
			{
				(double x, double w) = (_x?.Value ?? _at[_on].X, _w?.Value ?? _at[_on].Width);
				_x ??= new Spring(x, 0.27, 0.80, 0.15);
				_w ??= new Spring(w, 0.27, 0.95, 0.15);
				_x.Go(_at[_on].X, MacSprings.Of27.Control);
				_w.Go(_at[_on].Width, MacSprings.Of27.Control);
				Frames.Run(Slides);
			}
			else
			{
				Rests();
			}
		}
	}

	private void Named()
	{
		for (int i = 0; i < _parts.Count; i++)
		{
			AutomationProperties.SetItemStatus(_parts[i], i == _on ? "selected" : "");
		}
	}

	private bool Slides(double dt)
	{
		bool more = _x!.Step(dt) | _w!.Step(dt) && IsVisible;
		if (!more)
		{
			Rests();
		}
		InvalidateVisual();
		return more;
	}

	private void Rests()
	{
		if (_at.Length > _on)
		{
			_x ??= new Spring(0.0, 0.27, 0.80, 0.15);
			_w ??= new Spring(0.0, 0.27, 0.95, 0.15);
			_x.Jump(_at[_on].X);
			_w.Jump(_at[_on].Width);
		}
		InvalidateVisual();
	}

	internal (double X, double W) QaThumb => (_x?.Value ?? 0.0, _w?.Value ?? 0.0);

	internal bool QaMoves => _x is { Resting: false };

	internal void QaTake(int i) => _parts[i].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

	internal IEnumerable<Button> QaParts => _parts;

	// ----- size

	private double Pad => _paint.Mac ? 2.0 : _paint.Kind == StyleKind.Windows11 ? 2.0 : 0.0;

	private double Apart => _paint.Kind is StyleKind.Windows81 or StyleKind.Windows7 ? 2.0 : 0.0;

	private double SignWide => _paint.Mac ? 31.0 : _paint.Kind == StyleKind.Windows11 ? 31.0 : 30.0;

	// What it would like to have in each form.
	internal double Wants(Form form)
	{
		double all = 2.0 * Pad + Apart * (_parts.Count - 1);
		return form switch
		{
			Form.Words => all + _parts.Sum(p => p.WordWide),
			Form.Signs => _parts[0].HasSign ? all + _parts.Count * SignWide : double.PositiveInfinity,
			_ => 2.0 * Pad + SignWide + 13.0
		};
	}

	protected override Size MeasureOverride(Size room)
	{
		Shape = Wants(Form.Words) <= room.Width || !_parts[0].HasSign ? Form.Words : Wants(Form.Signs) <= room.Width ? Form.Signs : Form.One;
		foreach (Part p in _parts)
		{
			p.Measure(new Size(double.PositiveInfinity, Tall));
		}
		double w = Wants(Shape);
		return new Size(double.IsInfinity(w) ? 0.0 : Math.Min(w, room.Width), Tall);
	}

	protected override Size ArrangeOverride(Size size)
	{
		double x = Pad, high = Math.Max(0.0, Math.Min(size.Height, Tall) - 2.0 * Pad), y = Math.Round((size.Height - high) / 2.0), share = Shape == Form.Words ? Math.Max(0.0, (size.Width - Wants(Form.Words)) / _parts.Count) : 0.0;
		_at = new Rect[_parts.Count];
		for (int i = 0; i < _parts.Count; i++)
		{
			double w = Shape switch { Form.Words => Math.Floor(_parts[i].WordWide + share), Form.Signs => SignWide, _ => i == _on ? SignWide + 13.0 : 0.0 };
			_at[i] = new Rect(x, y, w, high);
			_parts[i].Arrange(_at[i]);
			_parts[i].InvalidateVisual();
			x += w + (w > 0.0 ? Apart : 0.0);
		}
		if (!QaMoves)
		{
			Rests();
		}
		else
		{
			(_x!.Target, _w!.Target) = (_at[_on].X, _at[_on].Width);
		}
		return size;
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = Math.Min(ActualHeight, Tall), y = Math.Round((ActualHeight - h) / 2.0);
		if (w < 4.0 || _at.Length == 0)
		{
			return;
		}
		double r = _paint.Mac ? h / 2.0 : _paint.Kind == StyleKind.Windows11 ? 5.0 : 0.0;
		_paint.Box(dc, new Rect(0.0, y, w, h), r, _paint.Track, _paint.TrackEdge);
		if (Shape == Form.One && !_parts[_on].IsMouseOver)
		{
			return;
		}
		Rect at = new Rect(_x?.Value ?? _at[_on].X, _at[_on].Y, Math.Max(2.0, _w?.Value ?? _at[_on].Width), _at[_on].Height);
		double round = _paint.Mac ? at.Height / 2.0 : _paint.Kind switch { StyleKind.Windows11 => 4.0, StyleKind.Windows7 => 3.0, _ => 0.0 };
		_paint.Box(dc, at, round, _paint.Thumb, _paint.ThumbEdge);
		if (_paint.Kind == StyleKind.Windows11)
		{
			// (the short line of Windows 11 under what is chosen)
			double wide = Math.Min(16.0, at.Width * 0.5);
			dc.DrawRoundedRectangle(_paint.L.Accent, null, new Rect(at.X + (at.Width - wide) / 2.0, at.Bottom - 3.0, wide, 3.0), 1.5, 1.5);
		}
	}

	// One choice: its word or its sign.
	private sealed class Part : Button
	{
		private readonly CalcSwitch _of;

		private readonly string _word, _sign;

		private OneLine? _wordOn, _wordOff, _signOn, _signOff, _arrow;

		internal Part(CalcSwitch of, string word, int sign, string name, Action act)
		{
			(_of, _word, _sign) = (of, word, sign == 0 ? "" : char.ConvertFromUtf32(sign));
			OverridesDefaultStyle = true;
			Style = null;
			Focusable = false;
			MinWidth = MinHeight = 0.0;
			SnapsToDevicePixels = true;
			System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(this, true);
			AutomationProperties.SetName(this, name.Split('(')[0].Trim());
			ToolTip = name;
			ToolTipService.SetInitialShowDelay(this, 700);
			Click += delegate { act(); };
		}

		internal bool HasSign => _sign.Length > 0;

		private bool On => _of._parts[_of._on] == this;

		private Brush Ink(bool on) => on && _of._paint.Plain ? _of._paint.OnAccent : on || !_of._paint.Mac ? _of._paint.L.Ink : _of._paint.L.Ink2;

		private OneLine Word(bool on)
		{
			ref OneLine? l = ref (on ? ref _wordOn : ref _wordOff);
			return l ??= new OneLine(_word, _of._paint.Word, _of.WordSize, Ink(on), VisualTreeHelper.GetDpi(this).PixelsPerDip);
		}

		private OneLine Sign(bool on)
		{
			ref OneLine? l = ref (on ? ref _signOn : ref _signOff);
			return l ??= new OneLine(_sign, _of._paint.L.Signs, 15.0, Ink(on), VisualTreeHelper.GetDpi(this).PixelsPerDip);
		}

		internal double WordWide => Math.Ceiling(Word(true).Width) + (_of._paint.Mac ? 26.0 : _of._paint.Kind == StyleKind.Windows11 ? 24.0 : 18.0);

		protected override Size MeasureOverride(Size room) => new Size(0.0, 0.0);

		protected override Size ArrangeOverride(Size size) => size;

		protected override void OnMouseEnter(MouseEventArgs e)
		{
			base.OnMouseEnter(e);
			InvalidateVisual();
			_of.InvalidateVisual();
		}

		protected override void OnMouseLeave(MouseEventArgs e)
		{
			base.OnMouseLeave(e);
			InvalidateVisual();
			_of.InvalidateVisual();
		}

		protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
		{
			base.OnIsPressedChanged(e);
			InvalidateVisual();
		}

		protected override void OnRender(DrawingContext dc)
		{
			double w = ActualWidth, h = ActualHeight, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
			if (w < 4.0)
			{
				return;
			}
			bool on = On, one = _of.Shape == Form.One;
			dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
			if (IsMouseOver && (!on || IsPressed))
			{
				double r = _of._paint.Mac ? h / 2.0 : _of._paint.Kind switch { StyleKind.Windows11 => 4.0, StyleKind.Windows7 => 3.0, _ => 0.0 };
				if (IsPressed)
				{
					dc.DrawRoundedRectangle(_of._paint.Soft, null, new Rect(0.0, 0.0, w, h), r, r);
				}
				dc.DrawRoundedRectangle(_of._paint.L.SideHover, null, new Rect(0.0, 0.0, w, h), r, r);
			}
			// (in high contrast the sign of the chosen one has the colour for the thumb; alone it has one only under the pointer)
			OneLine l = _of.Shape == Form.Words ? Word(on) : Sign(on && !(one && _of._paint.Plain && !IsMouseOver));
			double room = one ? w - 11.0 : w;
			l.Draw(dc, Math.Round((room - l.Width) / 2.0 * dpi) / dpi, Math.Round((h - l.Height) / 2.0 * dpi) / dpi - (_of._paint.Kind == StyleKind.Windows11 ? 1.0 : 0.0));
			if (one)
			{
				_arrow ??= new OneLine("\uE70D", _of._paint.L.Signs, 8.0, _of._paint.L.Ink2, dpi);
				_arrow.Draw(dc, w - 16.0, Math.Round((h - _arrow.Height) / 2.0) + 1.0);
			}
		}
	}
}
