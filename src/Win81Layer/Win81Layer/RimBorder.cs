#nullable enable

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Win81Layer;

// A Border whose rounded edge is one piece. WPF's own Border draws the edge line and the body side by side; around a corner
// both are half covered along the seam, the desktop shows through there, and a thin line breaks into dots. Here the body goes
// all the way out and the line is drawn on top of it. The classic look keeps WPF's drawing.
// With Glass set, the body is frosted glass (GlassBack): made from what is on the screen where the panel opens, each time
// it opens. The plain Background stays underneath as the colour of the glass and as what is shown when glass is off.
public class RimBorder : Border
{
	public static readonly DependencyProperty GlassProperty = DependencyProperty.Register("Glass", typeof(bool), typeof(RimBorder), new PropertyMetadata(false, OnGlass));

	public bool Glass
	{
		get => (bool)GetValue(GlassProperty);
		set => SetValue(GlassProperty, value);
	}

	// A bar, a panel or a large card: in the new design of the macOS style its edge is the continuous one (Outline), with glass or
	// without. Every other border keeps its arcs.
	internal bool Panel
	{
		set
		{
			if (_panel != value)
			{
				_panel = value;
				InvalidateVisual();
			}
		}
	}

	private bool _panel;

	// Shows more of what is behind it: a card with a few large letters.
	internal bool Clear { get; set; }

	private ImageSource? _glass;

	// The size the glass picture covers when it is more than this element (the bar's strip under an island), else empty.
	private Size _whole;

	private static void OnGlass(DependencyObject d, DependencyPropertyChangedEventArgs e)
	{
		if (Look.Premium && d is RimBorder b)
		{
			b.Loaded -= OnOpened;
			b.Unloaded -= OnClosed;
			b._panel |= (bool)e.NewValue;
			if ((bool)e.NewValue)
			{
				b.Loaded += OnOpened;
				b.Unloaded += OnClosed;
			}
		}
	}

	// Loaded comes before the popup's first frame, so the screen still shows what is behind it. It can also come before the popup
	// got its place: then this waits until the call that opens it is through, which is still before that frame.
	private static void OnOpened(object sender, RoutedEventArgs e)
	{
		RimBorder b = (RimBorder)sender;
		if (PresentationSource.FromVisual(b) is System.Windows.Interop.HwndSource source && !IsWindowVisible(source.Handle))
		{
			b.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, (Action)delegate { if (b.IsLoaded) { Placed(b); } });
			return;
		}
		Placed(b);
	}

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	private static extern bool IsWindowVisible(nint window);

	private static void Placed(RimBorder b)
	{
		if (!(GlassBack.On || PanelShadow.On) || PresentationSource.FromVisual(b)?.CompositionTarget is not CompositionTarget target)
		{
			b.SetGlass(null, default);
			return;
		}
		Matrix m = target.TransformToDevice;
		Point at = b.Resting(m);
		b.TakeGlass(new System.Drawing.Rectangle((int)Math.Round(at.X), (int)Math.Round(at.Y), (int)Math.Round(b.ActualWidth * m.M11), (int)Math.Round(b.ActualHeight * m.M22)));
	}

	private static void OnClosed(object sender, RoutedEventArgs e)
	{
		if (sender is RimBorder { IsVisible: false } b)
		{
			b.SetGlass(null, default);
		}
	}

	// Where it is on the screen once its entrance (a few pixels of sliding) is over.
	private Point Resting(Matrix m)
	{
		Point at = PointToScreen(default);
		for (DependencyObject? d = this; d != null; d = VisualTreeHelper.GetParent(d))
		{
			if (d is UIElement { RenderTransform: Transform t })
			{
				Vector aside = Bloom.Aside(t);
				at.Offset(-aside.X * m.M11, -aside.Y * m.M22);
			}
		}
		return at;
	}

	// For the windows that stay alive between openings (Start, the Action Center): called just before they show, with the
	// panel's place in device pixels.
	internal void TakeGlass(System.Drawing.Rectangle place)
	{
		_panel = _took = true;
		if (MacTokens.IsNew(SettingsStore.Peek()))
		{
			_place = place;
			SetPane(OnAnother(place) ? null : GlassBack.PaneBehind(place, Background, CornerRadius.TopLeft, Scale, Clear), part: false);
			Lift(place);
			return;
		}
		SetGlass(GlassBack.Behind(place, Background), default);
		Lift(place);
	}

	// ----- the shadow under it

	private PanelShadow? _shadow;

	private bool _watched;

	// The shadow of a menu that begins to fade away goes with it.
	internal static void Sink(DependencyObject of)
	{
		if (of is RimBorder b)
		{
			b._shadow?.Hide(fades: true);
			Up.Remove(b);
			return;
		}
		if (VisualTreeHelper.GetChildrenCount(of) > 0)
		{
			Sink(VisualTreeHelper.GetChild(of, 0));
		}
	}

	// After its window was put above all others, or back among them.
	internal void ShadowFollows()
	{
		if (_shadow is { Shown: true } && PresentationSource.FromVisual(this) is System.Windows.Interop.HwndSource source)
		{
			_shadow.Follow(source.Handle);
		}
	}

	private void Lift(System.Drawing.Rectangle? place)
	{
		if (!PanelShadow.On)
		{
			_shadow?.Hide();
			return;
		}
		if (!_watched)
		{
			_watched = true;
			IsVisibleChanged += delegate
			{
				if (!IsVisible)
				{
					_shadow?.Hide();
				}
				else if (Glass)
				{
					Lift(null);   // (a menu closed and opened again at once is not Loaded again)
				}
			};
			Unloaded += delegate { if (!IsVisible) { _shadow?.Hide(); } };   // (a menu opened again at once is told of its closing afterwards)
			SizeChanged += delegate { if (_shadow is { Shown: true }) { Lift(null); } };
		}
		// after the panel's own first picture
		Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, (Action)delegate
		{
			if (!IsVisible || ActualWidth <= 0.0 || PresentationSource.FromVisual(this) is not System.Windows.Interop.HwndSource { CompositionTarget: { } target } source)
			{
				return;
			}
			Matrix m = target.TransformToDevice;
			if (place == null)
			{
				Point at = Resting(m);
				place = new System.Drawing.Rectangle((int)Math.Round(at.X), (int)Math.Round(at.Y), (int)Math.Round(ActualWidth * m.M11), (int)Math.Round(ActualHeight * m.M22));
			}
			(_shadow ??= new PanelShadow()).Show(source.Handle, place.Value, m.M11, CornerRadius.TopLeft, this);
		});
	}

	internal void SetGlass(ImageSource? glass, Size whole)
	{
		if (_pane != null)
		{
			DropPane();
			InvalidateVisual();
		}
		if (!ReferenceEquals(_glass, glass) || _whole != whole)
		{
			_glass = glass;
			_whole = whole;
			InvalidateVisual();
		}
	}

	internal bool HasGlass => _glass != null || _pane != null;

	protected override void OnRender(DrawingContext dc)
	{
		Thickness t = BorderThickness;
		CornerRadius c = CornerRadius;
		double w = ActualWidth;
		double h = ActualHeight;
		if (_panel && MacTokens.Now.New && w > 2.0 && h > 2.0)
		{
			_drawn ??= new DrawingGroup();
			Compose(w, h);
			dc.DrawDrawing(_drawn);
			return;
		}
		bool even = t.Left == t.Top && t.Top == t.Right && t.Right == t.Bottom && c.TopLeft == c.TopRight && c.TopRight == c.BottomRight && c.BottomRight == c.BottomLeft;
		if (!Look.Premium || !even || (c.TopLeft <= 0.0 && _glass == null) || w <= 2.0 * t.Left || h <= 2.0 * t.Left)
		{
			base.OnRender(dc);
			return;
		}
		if (_glass == null && Glass && GlassBack.QaScreen != null)
		{
			_glass = GlassBack.Behind(new System.Drawing.Rectangle(0, 0, (int)w, (int)h), Background);
		}
		double r = Math.Min(c.TopLeft, Math.Min(w, h) * 0.5);
		if ((_glass != null ? GlassBrush(w, h) : Background) is Brush body)
		{
			dc.DrawRoundedRectangle(body, null, new Rect(0.0, 0.0, w, h), r, r);
		}
		if (t.Left > 0.0 && _glass != null && w > 8.0 && h > 8.0)
		{
			Look.GlassEdge(dc, new Rect(0.0, 0.0, w, h), r, GlassBack.Tone(Background) is not Color { R: >= 0x80 });
		}
		else if (t.Left > 0.0 && BorderBrush is Brush edge)
		{
			double half = t.Left * 0.5;
			Pen pen = new Pen(edge, t.Left);
			if (pen.CanFreeze)
			{
				pen.Freeze();
			}
			double inner = Math.Max(0.0, r - half);
			dc.DrawRoundedRectangle(null, pen, new Rect(half, half, w - t.Left, h - t.Left), inner, inner);
		}
	}

	private Brush GlassBrush(double w, double h)
	{
		double px = _glass!.Width, py = _glass.Height;
		Rect view = new Rect(0.5, 0.5, Math.Max(0.5, px - 1.0), Math.Max(0.5, py - 1.0));
		if (_whole.Width > 0.0 && _whole.Height > 0.0 && Window.GetWindow(this) is Window window)
		{
			Point at = TranslatePoint(default, window);
			double kx = px / _whole.Width, ky = py / _whole.Height;
			view.Intersect(new Rect(Math.Max(0.0, at.X * kx), Math.Max(0.0, at.Y * ky), w * kx, h * ky));
			if (view.IsEmpty || view.Width <= 0.0 || view.Height <= 0.0)
			{
				return Background ?? Brushes.Transparent;
			}
		}
		ImageBrush b = new ImageBrush(_glass) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = view };
		b.Freeze();
		return b;
	}

	// ----- the glass since 27 (GlassPane). Its picture is as large as the panel, so it stands in a drawing of its own that can be emptied
	// the moment the panel is gone: what WPF has drawn of a hidden panel would keep it until the panel opens again.

	internal static double QaScale;   // (a test draws a screen of another scale)

	private double Scale => QaScale > 0.0 ? QaScale : VisualTreeHelper.GetDpi(this).DpiScaleX;

	private GlassPane? _pane;

	private DrawingGroup? _drawn;

	private System.Windows.Media.Imaging.BitmapSource? _cut, _was;

	private long _wasAt;

	private GlassPane.Spot _cutFor;

	// The pane lies under the whole strip of a bar, and this is an island of it: it stays when the bar is hidden.
	private bool _part, _seen27;

	internal bool HasPane => _pane != null;

	internal bool QaFading => _was != null;

	internal bool QaDrawnEmpty => _drawn == null || !Pictured(_drawn);

	internal bool QaBody => _drawn is { Children.Count: > 0 };

	private static bool Pictured(DrawingGroup of)
	{
		foreach (Drawing d in of.Children)
		{
			if (d is GeometryDrawing { Brush: ImageBrush } or ImageDrawing || d is DrawingGroup g && Pictured(g))
			{
				return true;
			}
		}
		return false;
	}

	// What it asks its pane for now.
	internal (System.Drawing.Rectangle At, double Round, bool Edge) Place => (OnStrip(Scale), Math.Min(CornerRadius.TopLeft, Math.Min(ActualWidth, ActualHeight) * 0.5), BorderThickness.Left > 0.0);

	// first: its picture for this place, made already. fade: the one before it stays under it for a moment.
	internal void SetPane(GlassPane? pane, bool part, GlassPane.Piece? first = null, bool fade = false)
	{
		if (_glass != null)
		{
			(_glass, _whole) = (null, default);
		}
		if (ReferenceEquals(_pane, pane) && pane != null)
		{
			return;
		}
		(_pane, _part, _was, _wasAt) = (pane, part, fade && Motion.Enabled ? _cut : null, System.Diagnostics.Stopwatch.GetTimestamp());
		first ??= pane?.First;
		(_cut, _cutFor) = (first?.Picture, first?.For ?? default);
		if (pane != null)
		{
			pane.First = null;
			if (!part && !Up.Contains(this))
			{
				Up.Add(this);
			}
		}
		if (!_seen27 && !part)
		{
			_seen27 = true;
			IsVisibleChanged += delegate
			{
				if (!IsVisible && !_part)
				{
					DropPane();
					InvalidateVisual();   // (it may open without glass the next time, and nobody would tell it then: it had no body at all)
				}
				else if (IsVisible && Glass && _pane == null && IsLoaded)
				{
					OnOpened(this, null!);   // (closed and opened again at once: it is not Loaded again)
				}
			};
		}
		InvalidateVisual();
	}

	private void DropPane()
	{
		(_pane, _cut, _was, _cutFor, _brush) = (null, null, null, default, null);
		Up.Remove(this);
		if (_drawn != null)
		{
			using (_drawn.Open())
			{
			}
		}
	}

	// The panes that are open now.
	private static readonly List<RimBorder> Up = new List<RimBorder>();

	// (a test that never closes what it has drawn)
	internal static void QaNoneOpen() => Up.Clear();

	private System.Drawing.Rectangle _place;

	private bool _took;

	// A panel that is plain for once: sharp letters that shine through it are not glass.
	private static Brush Opaque(Brush b)
	{
		if (b is SolidColorBrush { Color: { A: >= 0xC0 and < 0xFF } c })
		{
			b = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
			b.Freeze();
		}
		else if (b is GradientBrush g && System.Linq.Enumerable.All(g.GradientStops, s => s.Color.A >= 0xC0) && System.Linq.Enumerable.Any(g.GradientStops, s => s.Color.A < 0xFF))
		{
			g = g.Clone();
			foreach (GradientStop s in g.GradientStops)
			{
				s.Color = Color.FromRgb(s.Color.R, s.Color.G, s.Color.B);
			}
			g.Freeze();
			return g;
		}
		return b;
	}

	// Glass does not lie on glass: what opens over a panel, and not beside it, is plain. (Not when that panel is on its way out.)
	private bool OnAnother(System.Drawing.Rectangle place)
	{
		foreach (RimBorder b in Up)
		{
			System.Drawing.Rectangle both = System.Drawing.Rectangle.Intersect(b._place, place);
			if (b != this && b.IsVisible && !Bloom.Leaving(b) && PresentationSource.FromVisual(b) is System.Windows.Interop.HwndSource source && IsWindowVisible(source.Handle) && 2L * both.Width * both.Height > (long)place.Width * place.Height)
			{
				return true;
			}
		}
		return false;
	}

	// Where this island lies on its bar's strip, in pixels of the screen; the bar may be sliding.
	internal System.Drawing.Rectangle OnStrip(double scale)
	{
		Point at = _part && Window.GetWindow(this)?.Content is UIElement root ? TranslatePoint(default, root) : default;
		return new System.Drawing.Rectangle((int)Math.Round(at.X * scale), (int)Math.Round(at.Y * scale), (int)Math.Round(ActualWidth * scale), (int)Math.Round(ActualHeight * scale));
	}

	// While its panel comes and goes (Bloom) the body is cut out of glass that stays where it is, smaller than it will be and with less
	// light: nothing is made smaller, and nothing is laid over the whole.
	private Rect? _grown;

	private double _light = 1.0;

	private ImageBrush? _brush;

	internal Rect? QaGrown => _grown;

	internal void Grow(double wide, double high, Point from, double light)
	{
		double w = ActualWidth, h = ActualHeight;
		Rect? now = wide == 1.0 && high == 1.0 && light >= 1.0 || w <= 2.0 || h <= 2.0 ? null : new Rect(from.X * (1.0 - wide), from.Y * (1.0 - high), w * wide, h * high);
		if (now == _grown && light == _light)
		{
			return;
		}
		(_grown, _light) = (now, now == null ? 1.0 : light);
		if (_drawn != null && _panel && MacTokens.Now.New)
		{
			Compose(w, h);
		}
		else
		{
			InvalidateVisual();
		}
	}

	private Brush Lit(Brush b)
	{
		if (_light < 1.0)
		{
			b = b.CloneCurrentValue();
			b.Opacity *= _light;
			b.Freeze();
		}
		return b;
	}

	private void Compose(double w, double h)
	{
		double r = Math.Min(CornerRadius.TopLeft, Math.Min(w, h) * 0.5), scale = Scale, line = BorderThickness.Left;
		if (_pane == null && Glass && GlassBack.QaScreen != null)
		{
			_pane = GlassBack.PaneBehind(new System.Drawing.Rectangle(0, 0, (int)Math.Round(w * scale), (int)Math.Round(h * scale)), Background, r, scale, Clear);
			(_cut, _cutFor) = (_pane?.First?.Picture, _pane?.First?.For ?? default);
		}
		Rect whole = new Rect(0.0, 0.0, w, h), all = _grown is Rect part ? Rect.Intersect(part, whole) : whole;   // (there is no glass outside the place it was made for)
		Geometry body = Outline.Of(all.IsEmpty ? all = whole : all, r);
		using DrawingContext dc = _drawn!.Open();
		if (_pane == null)
		{
			if (Background is Brush plain)
			{
				dc.DrawGeometry(Lit(Glass || _took ? Opaque(plain) : plain), null, body);
			}
			if (line > 0.0 && BorderBrush is Brush edge)
			{
				Pen pen = new Pen(Lit(edge), line);
				if (pen.CanFreeze)
				{
					pen.Freeze();
				}
				dc.DrawGeometry(null, pen, Outline.Of(new Rect(all.X + line * 0.5, all.Y + line * 0.5, Math.Max(0.0, all.Width - line), Math.Max(0.0, all.Height - line)), Math.Max(0.0, r - line * 0.5)));
			}
			return;
		}
		System.Drawing.Rectangle at = OnStrip(scale);
		if (_cut == null || at.X != _cutFor.X || at.Y != _cutFor.Y || Math.Abs(at.Width - _cutFor.W) > 1 || Math.Abs(at.Height - _cutFor.H) > 1 || r != _cutFor.Round || scale != _cutFor.Scale)
		{
			// (a panel that has changed its size: the soft picture is stretched as far as it has to be, and the lens rests until it opens again)
			_cut = _part ? _pane.Cut(at.X, at.Y, at.Width, at.Height, r, scale, line > 0.0) : _pane.Resized(at.Width, at.Height, r, scale);
			_cutFor = new GlassPane.Spot(at.X, at.Y, at.Width, at.Height, r, scale);
			_was = null;
		}
		if (_was != null && _grown == null)
		{
			// (the new one comes over the old one, which is gone afterwards)
			dc.DrawGeometry(Picture(_was), null, body);
			DrawingGroup over = new DrawingGroup();
			using (DrawingContext c = over.Open())
			{
				c.DrawGeometry(Picture(_cut), null, body);
			}
			// (drawn once more on the way, for another reason: it goes on from where it is)
			double gone = Math.Clamp((System.Diagnostics.Stopwatch.GetElapsedTime(_wasAt).TotalMilliseconds - 16.0) / 90.0, 0.0, 1.0);
			System.Windows.Media.Animation.DoubleAnimation a = new System.Windows.Media.Animation.DoubleAnimation(gone, 1.0, TimeSpan.FromMilliseconds(90.0 * (1.0 - gone)));
			System.Windows.Media.Imaging.BitmapSource was = _was;
			a.Completed += delegate
			{
				if (ReferenceEquals(_was, was))
				{
					_was = null;
					InvalidateVisual();
				}
			};
			over.BeginAnimation(DrawingGroup.OpacityProperty, a);
			dc.DrawDrawing(over);
		}
		else
		{
			dc.DrawGeometry(Picture(_cut), null, body);
		}
		if (line > 0.0)
		{
			GlassPane.Edge(dc, all, r, _pane.Dark, scale, _light >= 1.0 ? _pane.Glass : _pane.Glass with { RimOuter = _pane.Glass.RimOuter * _light }, light: _light);
		}

		Brush Picture(ImageSource of)
		{
			if (_grown == null)
			{
				_brush = null;
				ImageBrush b = new ImageBrush(of) { Stretch = Stretch.Fill };
				b.Freeze();
				return b;
			}
			if (_brush == null || !ReferenceEquals(_brush.ImageSource, of) || _brush.Viewport != whole)
			{
				// (Tile: nothing repeats, the body is never larger than the picture, but a picture that ends somewhere is drawn in twice the time)
				_brush = new ImageBrush(of) { Stretch = Stretch.Fill, TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = whole };
			}
			_brush.Opacity = _light;
			return _brush;
		}
	}
}
