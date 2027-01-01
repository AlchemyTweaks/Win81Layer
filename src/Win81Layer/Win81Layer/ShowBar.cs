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

// The glass everything stands on that floats over the picture. What is seen through it is the soft picture of the screen, which is
// there anyway: nothing is blurred while it moves.
internal sealed class ShowGlass
{
	internal readonly PhotosGlass G;

	internal readonly FilesLook Look;

	internal readonly Brush OnAccent;      // what is written on the accent colour

	internal ImageSource? Soft;            // null: a board, which has one colour

	internal Brush Flat = Brushes.Black;

	internal Matrix View = Matrix.Identity;

	internal Size Whole;

	internal StyleKind Kind => G.Kind;

	internal bool Mac => G.Mac;

	internal double Key => Kind switch { StyleKind.Windows81 => 36.0, StyleKind.Windows7 => 30.0, _ => 32.0 };

	internal double Pad => Kind switch { StyleKind.Mac => 5.0, StyleKind.Windows81 => 0.0, _ => 4.0 };

	internal double Gap => Kind == StyleKind.Windows81 ? 0.0 : 2.0;

	internal ShowGlass(FilesLook look, bool? dark = null)
	{
		(Look, G) = (look, new PhotosGlass(look, dark));
		Color a = (look.Accent as SolidColorBrush)?.Color ?? Colors.Gray;
		OnAccent = G.Plain ? SystemColors.HighlightTextBrush : 0.299 * a.R + 0.587 * a.G + 0.114 * a.B > 158.0 ? PhotosGlass.Solid(Color.FromRgb(0x1E, 0x1A, 0x16)) : Brushes.White;
		byte Up(byte x) => (byte)(x + (255 - x) * 0.42);
		Mark = G.Dark && 0.299 * a.R + 0.587 * a.G + 0.114 * a.B < 140.0 ? PhotosGlass.Solid(Color.FromRgb(Up(a.R), Up(a.G), Up(a.B))) : Accent;
	}

	internal Brush Accent => G.Plain ? SystemColors.HighlightBrush : Look.Accent;

	internal readonly Brush Mark;          // the accent as a thin line: lighter where a dark one would not be seen

	private static readonly Brush[] Shade = new[] { (byte)0x05, (byte)0x07, (byte)0x09, (byte)0x0B, (byte)0x0E }.Select(a => (Brush)PhotosGlass.Solid(Color.FromArgb(a, 0x00, 0x00, 0x00))).ToArray();

	// A pane of it. at: where the element that draws lies in the window.
	internal void Pane(DrawingContext dc, Rect r, double round, Vector at)
	{
		if (!G.Plain && Kind != StyleKind.Windows81)
		{
			for (int i = 0; i < Shade.Length; i++)
			{
				double far = 11.0 - 2.4 * i;
				Rect s = new Rect(r.X - far, r.Y - far + 5.0, r.Width + 2.0 * far, r.Height + 2.0 * far);
				dc.DrawRoundedRectangle(Shade[i], null, s, round + far, round + far);
			}
		}
		if (!G.Plain)
		{
			if (Soft != null)
			{
				Rect all = Rect.Transform(new Rect(Whole), View);
				all.Offset(-at);
				ImageBrush b = new ImageBrush(Soft) { ViewportUnits = BrushMappingMode.Absolute, Viewport = all, Stretch = Stretch.Fill };
				b.Freeze();
				dc.DrawRoundedRectangle(b, null, r, round, round);
			}
			else
			{
				dc.DrawRoundedRectangle(Flat, null, r, round, round);
			}
		}
		dc.DrawRoundedRectangle(G.Body, null, r, round, round);
		double in_ = G.Edge.Thickness / 2.0;
		dc.DrawRoundedRectangle(null, G.Edge, new Rect(r.X + in_, r.Y + in_, r.Width - 2.0 * in_, r.Height - 2.0 * in_), Math.Max(0.0, round - in_), Math.Max(0.0, round - in_));
		if (Kind == StyleKind.Windows7 && !G.Plain)
		{
			dc.DrawRoundedRectangle(null, Inner(G.Dark), new Rect(r.X + 1.5, r.Y + 1.5, r.Width - 3.0, r.Height - 3.0), Math.Max(0.0, round - 1.5), Math.Max(0.0, round - 1.5));
		}
	}

	private static readonly Pen InnerDark = Thin(0x38), InnerLight = Thin(0xB0);

	private static Pen Inner(bool dark) => dark ? InnerDark : InnerLight;

	private static Pen Thin(byte a)
	{
		Pen p = new Pen(PhotosGlass.Solid(Color.FromArgb(a, 0xFF, 0xFF, 0xFF)), 1.0);
		p.Freeze();
		return p;
	}
}

// One key of the bar. It draws itself: a sign of the font or a drawing, or a colour, and gives a little when it is pressed.
internal sealed class ShowKey : Button
{
	private readonly ShowGlass _g;

	private int _sign;

	private readonly Action<DrawingContext, Brush>? _art;   // in a square of 16

	private readonly Color? _colour;

	private bool _on;

	private OneLine? _drawn;

	internal readonly int Group;

	internal ShowKey(ShowGlass g, int group, int sign, string name, Action act, Action<DrawingContext, Brush>? art = null, Color? colour = null)
	{
		(_g, Group, _sign, _art, _colour) = (g, group, sign, art, colour);
		OverridesDefaultStyle = true;
		Style = null;
		Focusable = false;          // (the keys go to the picture: everything here has one of its own)
		(Width, Height) = (colour != null && g.Kind != StyleKind.Windows81 ? g.Key - 4.0 : g.Key, g.Key);
		Named(name);
		Click += delegate { act(); };
	}

	// name: what it does, and its key after a line break.
	internal void Named(string name)
	{
		AutomationProperties.SetName(this, name.Split('\n')[0]);
		ToolTip = name;
		ToolTipService.SetInitialShowDelay(this, 600);
	}

	internal void Shows(int sign)
	{
		if (sign != _sign)
		{
			(_sign, _drawn) = (sign, null);
			InvalidateVisual();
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
				AutomationProperties.SetItemStatus(this, value ? "Chosen" : "");
				InvalidateVisual();
			}
		}
	}

	protected override Size MeasureOverride(Size room) => new Size(Width, Height);

	protected override Size ArrangeOverride(Size size) => size;

	protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); InvalidateVisual(); }

	protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); InvalidateVisual(); }

	protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
	{
		base.OnPropertyChanged(e);
		if (e.Property == IsEnabledProperty)
		{
			InvalidateVisual();
		}
	}

	protected override void OnDpiChanged(DpiScale before, DpiScale now)
	{
		base.OnDpiChanged(before, now);
		_drawn = null;
		InvalidateVisual();
	}

	private Spring? _give;

	private ScaleTransform? _size;

	protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
	{
		base.OnIsPressedChanged(e);
		InvalidateVisual();
		if (_g.Mac && Motion.AllowPress)
		{
			_give ??= new Spring(1.0, 0.24, 0.52, 0.002);
			_give.Target = IsPressed ? 0.88 : 1.0;
			RenderTransformOrigin = new Point(0.5, 0.5);
			Frames.Run(Gives);
		}
	}

	private bool Gives(double dt)
	{
		bool more = _give!.Step(dt) && IsVisible;
		if (_give.Value == 1.0 || !more && !IsPressed)
		{
			RenderTransform = null;
			return more;
		}
		_size ??= new ScaleTransform();
		_size.ScaleX = _size.ScaleY = _give.Value;
		if (!ReferenceEquals(RenderTransform, _size))
		{
			RenderTransform = _size;
		}
		return more;
	}

	private static readonly Brush Gloss = PhotosGlass.Solid(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF));

	internal static Pen Stroke(Brush b, double w = 1.35)
	{
		Pen p = new Pen(b, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
		p.Freeze();
		return p;
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight;
		Rect all = new Rect(0.0, 0.0, w, h);
		dc.DrawRectangle(Brushes.Transparent, null, all);
		if (_colour is Color c)
		{
			Dot(dc, c, w / 2.0, h / 2.0);
		}
		else
		{
			PhotosGlass p = _g.G;
			double r = _g.Kind switch { StyleKind.Mac => h / 2.0, StyleKind.Windows11 => 4.0, StyleKind.Windows7 => 3.0, _ => 0.0 };
			bool over = IsEnabled && (IsMouseOver || IsPressed), full = _on && (p.Plain || _g.Kind is StyleKind.Mac or StyleKind.Windows81);
			Brush ink = IsEnabled ? p.Ink : Faint(p.Ink, 0.34);
			if (full)
			{
				dc.DrawRoundedRectangle(_g.Accent, null, all, r, r);
				ink = _g.OnAccent;
				if (over && !p.Plain)
				{
					dc.DrawRoundedRectangle(p.Hover, null, all, r, r);
				}
			}
			else if (_on && _g.Kind == StyleKind.Windows7)
			{
				Rect in_ = new Rect(0.5, 0.5, w - 1.0, h - 1.0);
				dc.DrawRoundedRectangle(p.Down, p.Edge, in_, r, r);
				dc.DrawRoundedRectangle(Gloss, null, new Rect(1.5, 1.5, w - 3.0, Math.Floor(h / 2.0) - 1.5), r - 1.0, r - 1.0);
				dc.DrawRoundedRectangle(_g.Mark, null, new Rect(5.0, h - 4.0, w - 10.0, 2.0), 1.0, 1.0);
			}
			else if (_on || over)
			{
				dc.DrawRoundedRectangle(IsPressed || _on && !over ? p.Down : p.Hover, null, all, r, r);
				if (_on)
				{
					dc.DrawRoundedRectangle(_g.Mark, null, new Rect(Math.Round(w / 2.0 - 8.0), h - 3.0, 16.0, 3.0), 1.5, 1.5);
				}
			}
			if (_art != null)
			{
				dc.PushTransform(new TranslateTransform(Math.Round((w - 16.0) / 2.0), Math.Round((h - 16.0) / 2.0)));
				_art(dc, ink);
				dc.Pop();
			}
			else
			{
				if (_drawn == null || !ReferenceEquals(ink, _ink))
				{
					_ink = ink;
					_drawn = new OneLine(char.ConvertFromUtf32(_sign), p.Signs, 15.0, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
				}
				_drawn.Draw(dc, Math.Round((w - _drawn.Width) / 2.0), Math.Round((h - _drawn.Height) / 2.0));
			}
		}
	}

	private Brush? _ink;

	private static readonly Dictionary<(Color, double), Brush> Faints = new Dictionary<(Color, double), Brush>();

	// A lighter ink and not PushOpacity: that one paints a layer as large as the screen each time when the processor paints, and the
	// bar took 140 ms with it.
	private static Brush Faint(Brush ink, double seen)
	{
		Color c = (ink as SolidColorBrush)?.Color ?? Colors.Gray;
		if (!Faints.TryGetValue((c, seen), out Brush? b))
		{
			Faints[(c, seen)] = b = PhotosGlass.Solid(Color.FromArgb((byte)Math.Round(c.A * seen), c.R, c.G, c.B));
		}
		return b;
	}

	private void Dot(DrawingContext dc, Color c, double x, double y)
	{
		SolidColorBrush b = PhotosGlass.Solid(c);
		bool over = IsEnabled && (IsMouseOver || IsPressed);
		if (_g.Kind == StyleKind.Windows81)
		{
			double s = _on ? 24.0 : 18.0;
			dc.DrawRectangle(b, null, new Rect(x - s / 2.0, y - s / 2.0, s, s));
			if (_on || over)
			{
				dc.DrawRectangle(null, Stroke(_g.G.Ink, _on ? 2.0 : 1.0), new Rect(x - s / 2.0 - (_on ? 3.0 : 2.5), y - s / 2.0 - (_on ? 3.0 : 2.5), s + (_on ? 6.0 : 5.0), s + (_on ? 6.0 : 5.0)));
			}
			return;
		}
		dc.DrawEllipse(b, _on ? null : Hair, new Point(x, y), _on ? 6.5 : 8.0, _on ? 6.5 : 8.0);
		if (_on)
		{
			dc.DrawEllipse(null, Stroke(b, 2.0), new Point(x, y), 10.0, 10.0);
		}
		else if (over)
		{
			dc.DrawEllipse(null, Stroke(_g.G.Ink2, 1.25), new Point(x, y), 10.5, 10.5);
		}
	}

	private static readonly Pen Hair = Stroke(PhotosGlass.Solid(Color.FromArgb(0x30, 0x00, 0x00, 0x00)), 1.0);

	// ----- the drawings

	internal static void Line(DrawingContext dc, Brush ink) => dc.DrawLine(Stroke(ink, 1.6), new Point(2.8, 13.2), new Point(13.2, 2.8));

	internal static void Arrow(DrawingContext dc, Brush ink)
	{
		Pen p = Stroke(ink, 1.6);
		dc.DrawLine(p, new Point(2.8, 13.2), new Point(13.0, 3.0));
		dc.DrawLine(p, new Point(6.6, 2.8), new Point(13.2, 2.8));
		dc.DrawLine(p, new Point(13.2, 2.8), new Point(13.2, 9.4));
	}

	internal static void Box(DrawingContext dc, Brush ink) => dc.DrawRoundedRectangle(null, Stroke(ink, 1.5), new Rect(1.75, 3.25, 12.5, 9.5), 2.0, 2.0);

	internal static void Ellipse(DrawingContext dc, Brush ink) => dc.DrawEllipse(null, Stroke(ink, 1.5), new Point(8.0, 8.0), 6.5, 5.5);

	// Small squares that fade away.
	internal static void Blur(DrawingContext dc, Brush ink)
	{
		double[] seen = { 1.0, 0.62, 0.34, 0.62, 0.34, 0.62, 0.34, 0.62, 1.0 };
		for (int i = 0; i < 9; i++)
		{
			dc.DrawRoundedRectangle(Faint(ink, seen[i]), null, new Rect(1.5 + i % 3 * 4.5, 1.5 + i / 3 * 4.5, 4.0, 4.0), 1.0, 1.0);
		}
	}

	internal static Action<DrawingContext, Brush> Board(bool white) => (dc, ink) =>
	{
		dc.DrawRoundedRectangle(white ? ShowStage.White : ShowStage.Black, Stroke(ink, 1.5), new Rect(1.75, 2.75, 12.5, 8.5), 1.5, 1.5);
		dc.DrawLine(Stroke(ink, 1.5), new Point(8.0, 11.5), new Point(8.0, 13.6));
		dc.DrawLine(Stroke(ink, 1.5), new Point(5.0, 14.0), new Point(11.0, 14.0));
	};
}

// The width, as the dot the pen would make.
internal sealed class ShowWidth
{
	internal double Now = 4.0;

	internal Color Color = Colors.Red;

	internal bool Light, Letters;

	internal void Draw(DrawingContext dc, Brush ink)
	{
		if (Letters)
		{
			double s = Math.Clamp(9.0 + Now / 9.0, 10.0, 22.0);
			Geometry a = ShowPaint.Written("A", s, default);
			Rect b = a.Bounds;
			dc.PushTransform(new TranslateTransform(8.0 - b.X - b.Width / 2.0, 8.0 - b.Y - b.Height / 2.0));
			dc.DrawGeometry(PhotosGlass.Solid(Color), null, a);
			dc.Pop();
			return;
		}
		double r = Math.Clamp(Now / 2.0, 1.0, 11.0);
		dc.DrawEllipse(PhotosGlass.Solid(Light ? Color.FromArgb(0x8C, Color.R, Color.G, Color.B) : Color), null, new Point(8.0, 8.0), r, r);
	}
}

// The small quiet bar below the picture: what one draws with, the colours, what can be done. On a Mac each group is a capsule of
// its own; elsewhere they stand on one pane. It breaks into two rows where the screen is narrow.
internal sealed class ShowBar : Panel
{
	private readonly ShowGlass _g;

	private readonly List<(Rect At, double[] Lines)> _panes = new List<(Rect, double[])>();

	private const double Between = 8.0, Within = 17.0;

	internal const double Room = 14.0;     // for the shadow, on every side

	internal ShowBar(ShowGlass g)
	{
		_g = g;
		HorizontalAlignment = HorizontalAlignment.Center;
		VerticalAlignment = VerticalAlignment.Bottom;
		AutomationProperties.SetName(this, "Drawing tools");
	}

	internal IEnumerable<ShowKey> Keys => InternalChildren.OfType<ShowKey>();

	private List<List<List<ShowKey>>> Rows(double room)
	{
		List<List<List<ShowKey>>> rows = new List<List<List<ShowKey>>> { new List<List<ShowKey>>() };
		double x = 0.0;
		foreach (List<ShowKey> group in Keys.GroupBy(k => k.Group).Select(g => g.ToList()))
		{
			double w = Wide(group) + 2.0 * _g.Pad + Between;
			if (x > 0.0 && x + w > room)
			{
				rows.Add(new List<List<ShowKey>>());
				x = 0.0;
			}
			rows[^1].Add(group);
			x += w;
		}
		return rows;
	}

	private double Wide(List<ShowKey> keys) => keys.Sum(k => k.Width) + (keys.Count - 1) * _g.Gap;

	protected override Size MeasureOverride(Size room)
	{
		foreach (ShowKey k in Keys)
		{
			k.Measure(new Size(k.Width, k.Height));
		}
		_panes.Clear();
		double y = Room, most = 0.0, high = _g.Key + 2.0 * _g.Pad;
		List<(List<(ShowKey Key, double X)> Keys, double Y, double Wide, List<(double X, double W, double[] Lines)> Panes)> rows = new List<(List<(ShowKey, double)>, double, double, List<(double, double, double[])>)>();
		foreach (List<List<ShowKey>> row in Rows(Math.Max(120.0, (double.IsInfinity(room.Width) ? 4000.0 : room.Width) - 2.0 * Room)))
		{
			List<(ShowKey, double)> keys = new List<(ShowKey, double)>();
			List<(double, double, double[])> panes = new List<(double, double, double[])>();
			List<double> lines = new List<double>();
			double x = 0.0, begins = 0.0;
			for (int i = 0; i < row.Count; i++)
			{
				if (i == 0 || _g.Mac)
				{
					begins = x;
					x += _g.Pad;
				}
				foreach (ShowKey k in row[i])
				{
					keys.Add((k, x));
					x += k.Width + _g.Gap;
				}
				x -= _g.Gap;
				if (_g.Mac)
				{
					x += _g.Pad;
					panes.Add((begins, x - begins, Array.Empty<double>()));
					x += Between;
				}
				else if (i < row.Count - 1)
				{
					lines.Add(x + Math.Floor(Within / 2.0) - begins);
					x += Within;
				}
				else
				{
					x += _g.Pad;
					panes.Add((begins, x - begins, lines.ToArray()));
				}
			}
			double wide = _g.Mac ? x - Between : x;
			rows.Add((keys, y, wide, panes));
			most = Math.Max(most, wide);
			y += high + Between;
		}
		_places.Clear();
		foreach (var row in rows)
		{
			double left = Room + Math.Round((most - row.Wide) / 2.0);
			foreach ((ShowKey k, double x) in row.Keys)
			{
				_places[k] = new Rect(left + x, row.Y + _g.Pad, k.Width, k.Height);
			}
			foreach ((double x, double w, double[] lines) in row.Panes)
			{
				_panes.Add((new Rect(left + x, row.Y, w, high), lines));
			}
		}
		return new Size(most + 2.0 * Room, y - Between + Room);
	}

	private readonly Dictionary<ShowKey, Rect> _places = new Dictionary<ShowKey, Rect>();

	protected override Size ArrangeOverride(Size size)
	{
		foreach (ShowKey k in Keys)
		{
			k.Arrange(_places[k]);
		}
		return size;
	}

	internal IReadOnlyList<(Rect At, double[] Lines)> Panes => _panes;

	// Where its glass is, in the window.
	internal Rect Place
	{
		get
		{
			Rect all = Rect.Empty;
			foreach ((Rect at, double[] _) in _panes)
			{
				all.Union(at);
			}
			if (!all.IsEmpty)
			{
				all.Offset(VisualTreeHelper.GetOffset(this));
			}
			return all;
		}
	}

	protected override void OnRender(DrawingContext dc)
	{
		Vector at = VisualTreeHelper.GetOffset(this);
		foreach ((Rect r, double[] lines) in _panes)
		{
			_g.Pane(dc, r, _g.Mac ? r.Height / 2.0 : _g.G.Round, at);
			foreach (double x in lines)
			{
				dc.DrawRectangle(_g.G.Track, null, new Rect(r.X + x, r.Y + 9.0, 1.0, r.Height - 18.0));
			}
		}
	}

	protected override HitTestResult? HitTestCore(PointHitTestParameters p) => _panes.Exists(a => a.At.Contains(p.HitPoint)) ? new PointHitTestResult(this, p.HitPoint) : null;
}

// A word at the top that goes away by itself: how large, what was copied, where it was saved.
internal sealed class ShowNote : FrameworkElement
{
	private readonly ShowGlass _g;

	private OneLine? _line;

	private string _text = "";

	internal ShowNote(ShowGlass g)
	{
		_g = g;
		IsHitTestVisible = false;
		HorizontalAlignment = HorizontalAlignment.Center;
		VerticalAlignment = VerticalAlignment.Top;
		Margin = new Thickness(0.0, 32.0 - ShowBar.Room, 0.0, 0.0);
		Opacity = 0.0;
		AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
	}

	internal string Text => _text;

	internal void Shows(string text)
	{
		if (text != _text)
		{
			_text = text;
			_line = null;
			AutomationProperties.SetName(this, text);
			InvalidateMeasure();
			InvalidateVisual();
		}
	}

	private OneLine Line => _line ??= new OneLine(_text, _g.G.Strong, 13.0, _g.G.Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);

	private double High => _g.Kind == StyleKind.Windows81 ? 36.0 : 34.0;

	protected override Size MeasureOverride(Size room) => _text.Length == 0 ? default : new Size(Math.Max(64.0, Math.Ceiling(Line.Width) + 32.0) + 2.0 * ShowBar.Room, High + 2.0 * ShowBar.Room);

	protected override void OnRender(DrawingContext dc)
	{
		if (_text.Length == 0)
		{
			return;
		}
		Rect r = new Rect(ShowBar.Room, ShowBar.Room, ActualWidth - 2.0 * ShowBar.Room, High);
		_g.Pane(dc, r, _g.Mac ? High / 2.0 : _g.G.Round, VisualTreeHelper.GetOffset(this));
		Line.Draw(dc, Math.Round(r.X + (r.Width - Line.Width) / 2.0), Math.Round(r.Y + (High - Line.Height) / 2.0) - (_g.Kind == StyleKind.Windows11 ? 1.0 : 0.0));
	}
}

// All keys on one pane, asked for with F1.
internal sealed class ShowHelp : FrameworkElement
{
	private readonly ShowGlass _g;

	private readonly (string Keys, string Does)[][] _columns;

	private readonly string[] _heads;

	private const double RowH = 27.0, Head = 52.0, KeysW = 158.0, WordsW = 190.0, Side = 28.0, Foot = 20.0;

	internal static readonly (string, string)[] Zoom =
	{
		("Wheel, Up, Down", "Size"), ("Mouse, Shift + arrows", "Another part"), ("Click or D", "Draw on it"), ("L", "Light around the mouse"), ("Ctrl + C, Ctrl + S", "Copy, save in Pictures"), ("Right click, Esc", "Leave"),
		("", ""), ("", "Break timer"), ("Wheel, 0 to 9", "Minutes"), ("Space", "Hold"), ("Esc", "End it")
	};

	internal static readonly (string, string)[] Draw =
	{
		("1 to 8", "The tools, from the left"), ("Shift, Ctrl, Tab", "Line, box, ellipse"), ("Ctrl + Shift", "Arrow"), ("H, T, X", "Marker, text, blur"), ("R O Y G B P", "Colours by their letter"), ("Wheel, Up, Down", "Width"), ("Ctrl + wheel", "Size of the picture"), ("Ctrl + Z, Ctrl + Y", "Undo, and again"), ("E", "Clear"), ("W, K", "White or black board"), ("Space", "Hide or show the bar")
	};

	internal ShowHelp(ShowGlass g, bool zoom)
	{
		_g = g;
		IsHitTestVisible = false;
		HorizontalAlignment = HorizontalAlignment.Center;
		VerticalAlignment = VerticalAlignment.Center;
		(_columns, _heads) = zoom ? (new[] { Zoom, Draw }, new[] { "Zoom", "Draw" }) : (new[] { Draw.Take(6).ToArray(), Draw.Skip(6).Append(("Ctrl + C, Ctrl + S", "Copy, save in Pictures")).Append(("Right click, Esc", "Leave")).ToArray() }, new[] { "Draw", "" });
		AutomationProperties.SetName(this, "Keys: " + string.Join("; ", _columns.SelectMany(c => c).Where(c => c.Keys.Length > 0).Select(c => c.Keys + ": " + c.Does)));
	}

	private Size Wanted => new Size(2.0 * Side + _columns.Length * (KeysW + WordsW) + (_columns.Length - 1) * Side, Head + _columns.Max(c => c.Length) * RowH + Foot);

	protected override Size MeasureOverride(Size room)
	{
		Size w = Wanted;
		// (smaller where it would not fit: nothing of it is to be lost)
		_k = Math.Min(1.0, Math.Min((room.Width - 2.0 * ShowBar.Room) / w.Width, (room.Height - 2.0 * ShowBar.Room) / w.Height));
		return new Size(w.Width * _k + 2.0 * ShowBar.Room, w.Height * _k + 2.0 * ShowBar.Room);
	}

	private double _k = 1.0;

	protected override void OnRender(DrawingContext dc)
	{
		double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		Size w = Wanted;
		PhotosGlass p = _g.G;
		_g.Pane(dc, new Rect(ShowBar.Room, ShowBar.Room, w.Width * _k, w.Height * _k), p.Round, VisualTreeHelper.GetOffset(this));
		dc.PushTransform(new MatrixTransform(_k, 0.0, 0.0, _k, ShowBar.Room, ShowBar.Room));
		for (int c = 0; c < _columns.Length; c++)
		{
			double x = Side + c * (KeysW + WordsW + Side);
			if (_heads[c].Length > 0)
			{
				new OneLine(_heads[c], p.Kind == StyleKind.Windows81 ? p.Face : p.Strong, p.Kind == StyleKind.Windows81 ? 19.0 : 15.0, p.Ink, dpi).Draw(dc, x, p.Kind == StyleKind.Windows81 ? 14.0 : 19.0);
			}
			for (int i = 0; i < _columns[c].Length; i++)
			{
				(string keys, string does) = _columns[c][i];
				double y = Head + i * RowH;
				if (keys.Length == 0)
				{
					// (the name of what comes next, in the same place a head has above its rows)
					new OneLine(does, p.Kind == StyleKind.Windows81 ? p.Face : p.Strong, p.Kind == StyleKind.Windows81 ? 19.0 : 15.0, p.Ink, dpi).Draw(dc, x, y - (p.Kind == StyleKind.Windows81 ? 11.0 : 6.0));
					continue;
				}
				OneLine k = new OneLine(keys, p.Strong, 12.5, p.Ink, dpi, KeysW - 10.0), d = new OneLine(does, p.Face, 12.5, p.Ink2, dpi, WordsW);
				k.Draw(dc, x, Math.Round(y + (RowH - k.Height) / 2.0));
				d.Draw(dc, x + KeysW, Math.Round(y + (RowH - d.Height) / 2.0));
			}
		}
		dc.Pop();
	}
}
