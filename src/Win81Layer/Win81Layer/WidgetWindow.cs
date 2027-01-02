#nullable enable

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Rectangle = System.Drawing.Rectangle;

namespace Win81Layer;

// The body of a card, as its tone wants it: glass with a light edge and a soft shade under it, a flat tile, or one of the objects of
// Windows 7. The glass is a part of one picture of the whole screen that all cards share, so while a card is dragged only the part
// changes and the glass follows at no cost.
internal sealed class WidgetCard : Decorator
{
	// Room around the body for the shade.
	internal const double Shade = 10.0;

	// The border of a photo in Windows 7.
	internal const double FrameWide = 13.0;

	// Windows 7 keeps its small column of buttons beside the object: this much of the card's width is left free for it.
	internal static double SpareFor(WidgetTone t) => t.Seven ? 8.0 : 0.0;

	// The coloured band of a page of a calendar.
	internal static double BandOf(string size) => size == "L" ? 46.0 : 34.0;

	// A bar has fully round ends on a Mac.
	internal static double RadiusFor(WidgetTone t, double high) => t.Contrast ? 0.0 : t.Mac && high < 60.0 ? high / 2.0 : t.Corner;

	internal WidgetTone Tone { get; private set; }

	private ImageSource? _glass;

	private Rect _part;

	private bool _over;

	internal WidgetCard(WidgetTone tone)
	{
		Tone = tone;
		SnapsToDevicePixels = true;
	}

	internal void Dress(WidgetTone tone)
	{
		Tone = tone;
		InvalidateArrange();
		InvalidateVisual();
	}

	// The picture and the part of it behind this card, in the picture's own pixels.
	internal void SetGlass(ImageSource? glass, Rect part)
	{
		if (!ReferenceEquals(_glass, glass) || _part != part)
		{
			_glass = glass;
			_part = part;
			if (Tone.Mac || Tone.Eleven)
			{
				InvalidateVisual();
			}
		}
	}

	// A tile of 8.1 is outlined under the pointer.
	internal void Over(bool on)
	{
		if (_over != on)
		{
			_over = on;
			if (Tone.Tiles)
			{
				InvalidateVisual();
			}
		}
	}

	private Rect Body(Size size) => new Rect(Shade, Shade, Math.Max(0.0, size.Width - 2.0 * Shade - SpareFor(Tone)), Math.Max(0.0, size.Height - 2.0 * Shade));

	protected override Size MeasureOverride(Size room)
	{
		Child?.Measure(Body(room).Size);
		return room;
	}

	protected override Size ArrangeOverride(Size size)
	{
		if (Child is FrameworkElement c)
		{
			Rect body = Body(size);
			c.Arrange(body);
			double r = RadiusFor(Tone, body.Height);
			RectangleGeometry? clip = Tone.Shape is WidgetShape.Dial or WidgetShape.Gauges ? null : new RectangleGeometry(new Rect(0.0, 0.0, body.Width, body.Height), r, r);
			clip?.Freeze();
			c.Clip = clip;
		}
		return size;
	}

	protected override void OnRender(DrawingContext dc)
	{
		Rect body = Body(RenderSize);
		if (body.Width <= 4.0 || body.Height <= 4.0)
		{
			return;
		}
		double r = RadiusFor(Tone, body.Height);
		if (Tone.Contrast)
		{
			dc.DrawRectangle(Tone.Fill, WidgetTone.Stroke(Tone.Ink, 2.0), Rect.Inflate(body, -1.0, -1.0));
		}
		else if (Tone.Tiles)
		{
			dc.DrawRectangle(Tone.Fill, null, body);
			if (_over)
			{
				dc.DrawRectangle(null, TileOver, Rect.Inflate(body, -1.5, -1.5));
			}
		}
		else if (Tone.Seven)
		{
			Object(dc, body, r);
		}
		else
		{
			Pane(dc, body, r);
		}
	}

	private void Pane(DrawingContext dc, Rect body, double r)
	{
		// a few faint rounded shapes, each a little larger: a soft shade without an effect
		double wide = Tone.Mac ? 8.0 : 5.0;
		for (int i = Tone.Mac ? 8 : 4; i >= 1; i--)
		{
			double by = wide * Math.Pow(i / (Tone.Mac ? 8.0 : 4.0), 1.7);   // close together at the body, further apart outwards: it fades out instead of ending
			dc.DrawRoundedRectangle(Shadow, null, new Rect(body.X - by, body.Y - by + 2.0, body.Width + 2.0 * by, body.Height + 2.0 * by), r + by, r + by);
		}
		Brush fill = Tone.Fill;
		if (_glass != null && _part.Width > 0.0 && _part.Height > 0.0)
		{
			ImageBrush b = new ImageBrush(_glass) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = _part };
			b.Freeze();
			fill = b;
		}
		dc.DrawRoundedRectangle(fill, null, body, r, r);
		if (Tone.Mac && _glass != null)
		{
			Look.GlassEdge(dc, body, r, Tone.IsDark);
			return;
		}
		Rect line = Rect.Inflate(body, -0.5, -0.5);
		if (Tone.Eleven)
		{
			// one thin line, and in the dark a second of light at the top
			dc.DrawRoundedRectangle(null, Tone.IsDark ? LineDark : LineLight, line, r - 0.5, r - 0.5);
			dc.DrawRoundedRectangle(null, Tone.IsDark ? TopDark : TopLight, Rect.Inflate(body, -1.5, -1.5), r - 1.5, r - 1.5);
			return;
		}
		dc.DrawRoundedRectangle(null, WidgetTone.Stroke(Tone.IsDark ? Look.Rim : LightRim, 1.0), line, Math.Max(0.0, r - 0.5), Math.Max(0.0, r - 0.5));
	}

	// ----- the objects of Windows 7

	private void Object(DrawingContext dc, Rect body, double r)
	{
		if (Tone.Shape is WidgetShape.Dial or WidgetShape.Gauges)
		{
			return;   // they stand on nothing
		}
		for (int i = 4; i >= 1; i--)
		{
			dc.DrawRoundedRectangle(Shadow2, null, new Rect(body.X - i * 1.2, body.Y - i * 1.2 + 2.0, body.Width + i * 2.4, body.Height + i * 2.4), r + i, r + i);
		}
		switch (Tone.Shape)
		{
		case WidgetShape.Page: Page(dc, body); break;
		case WidgetShape.Note: Note(dc, body); break;
		case WidgetShape.Frame: Frame(dc, body); break;
		default: WidgetPlate.Draw(dc, body, r, Tone); break;
		}
	}

	// A block of days: the sheets that are still to come, the one of today with its coloured band, two rings that hold it.
	private void Page(DrawingContext dc, Rect b)
	{
		Color paper = Tone.Body, sign = ((SolidColorBrush)Tone.Sign).Color;
		Brush under = WidgetTone.B(WidgetTone.Mix(paper, Colors.Black, 0.10));
		for (int i = 2; i >= 1; i--)
		{
			dc.DrawRoundedRectangle(under, Thin, new Rect(b.X + 1.5, b.Y + 10.5, b.Width - 3.0, b.Height - 15.0 + i * 2.0), 3.0, 3.0);
		}
		Rect sheet = new Rect(b.X + 0.5, b.Y + 3.5, b.Width - 1.0, b.Height - 8.0);
		dc.DrawRoundedRectangle(Fall(WidgetTone.Mix(paper, Colors.White, 0.5), WidgetTone.Mix(paper, Colors.Black, 0.045)), Edge, sheet, 4.0, 4.0);
		double band = BandOf(Height(b) > 200.0 ? "L" : "S");
		dc.PushClip(new RectangleGeometry(new Rect(b.X, b.Y, b.Width, band)));
		dc.DrawRoundedRectangle(Fall(WidgetTone.Mix(sign, Colors.White, 0.26), WidgetTone.Mix(sign, Colors.Black, 0.14)), Edge, sheet, 4.0, 4.0);
		dc.DrawRectangle(WidgetTone.Fall((0x50FFFFFF, 0.0), (0x0CFFFFFF, 1.0)), null, new Rect(sheet.X + 1.0, sheet.Y + 1.0, sheet.Width - 2.0, band * 0.42));
		dc.Pop();
		dc.DrawLine(Thin, new Point(b.X + 1.0, b.Y + band), new Point(b.Right - 1.0, b.Y + band));
		foreach (double x in new[] { b.X + Math.Min(30.0, b.Width * 0.18), b.Right - Math.Min(30.0, b.Width * 0.18) })
		{
			dc.DrawEllipse(Hole, null, new Point(x, b.Y + 11.0), 3.4, 3.0);
			dc.DrawRoundedRectangle(Ring, Edge, new Rect(x - 2.0, b.Y - 2.5, 4.0, 13.0), 2.0, 2.0);
		}
		Corner(dc, new Point(sheet.Right, sheet.Bottom), Height(b) > 200.0 ? 26.0 : 17.0, paper);
	}

	// A yellow note: a little darker where it sticks, one corner coming up.
	private void Note(DrawingContext dc, Rect b)
	{
		Color paper = Tone.Body;
		dc.DrawRectangle(Fall(WidgetTone.Mix(paper, Colors.White, 0.18), WidgetTone.Mix(paper, Colors.Black, 0.035)), Soft, Rect.Inflate(b, -0.5, -0.5));
		dc.DrawRectangle(WidgetTone.Fall((0x1A5A4300, 0.0), (0x0C5A4300, 1.0)), null, new Rect(b.X + 1.0, b.Y + 1.0, b.Width - 2.0, 15.0));
		Corner(dc, new Point(b.Right - 0.5, b.Bottom - 0.5), 20.0, paper);
	}

	// A corner of paper that is folded up: what is under it, and the back of the sheet.
	private static void Corner(DrawingContext dc, Point at, double side, Color paper)
	{
		StreamGeometry gone = new StreamGeometry(), back = new StreamGeometry();
		using (StreamGeometryContext g = gone.Open(), f = back.Open())
		{
			g.BeginFigure(new Point(at.X + 0.5, at.Y - side), true, true);
			g.LineTo(new Point(at.X + 0.5, at.Y + 0.5), false, false);
			g.LineTo(new Point(at.X - side, at.Y + 0.5), false, false);
			f.BeginFigure(new Point(at.X, at.Y - side), true, true);
			f.QuadraticBezierTo(new Point(at.X - side * 0.62, at.Y - side * 0.86), new Point(at.X - side * 0.80, at.Y - side * 0.80), false, true);
			f.QuadraticBezierTo(new Point(at.X - side * 0.86, at.Y - side * 0.62), new Point(at.X - side, at.Y), false, true);
		}
		gone.Freeze();
		back.Freeze();
		dc.DrawGeometry(WidgetTone.B(WidgetTone.Mix(paper, Colors.Black, 0.22)), null, gone);
		LinearGradientBrush b = new LinearGradientBrush(WidgetTone.Mix(paper, Colors.White, 0.55), WidgetTone.Mix(paper, Colors.Black, 0.16), new Point(0.1, 0.1), new Point(0.75, 0.75));
		b.Freeze();
		dc.DrawGeometry(b, Thin, back);
	}

	// A frame of wood in the dark and of white wood in the light, with a bevel; the picture lies in it.
	private void Frame(DrawingContext dc, Rect b)
	{
		bool dark = Tone.IsDark;
		dc.DrawRoundedRectangle(dark ? Wood : White, Edge, Rect.Inflate(b, -0.5, -0.5), 3.0, 3.0);
		dc.DrawRoundedRectangle(null, dark ? BevelDark : BevelLight, Rect.Inflate(b, -1.5, -1.5), 2.0, 2.0);
		Rect hole = Rect.Inflate(b, -FrameWide + 1.0, -FrameWide + 1.0);
		dc.DrawRectangle(Hole, null, hole);
		dc.DrawLine(dark ? BevelDark : Thin, new Point(hole.X, hole.Bottom + 0.5), new Point(hole.Right, hole.Bottom + 0.5));
	}

	private static double Height(Rect r) => r.Height;

	private static Brush Fall(Color top, Color foot)
	{
		LinearGradientBrush b = new LinearGradientBrush(top, foot, 90.0);
		b.Freeze();
		return b;
	}

	// ----- the answer to a press: the card gives way a little under the finger, a tile of 8.1 also leans to it

	private Spring? _give;

	private MatrixTransform? _lean;

	private Point _at;

	internal void Press(Point? at)
	{
		if (Tone.Seven || !Motion.Enabled || !Motion.AllowPress || (at == null && _give == null))
		{
			return;
		}
		_give ??= new Spring(0.0, 0.24, 0.82, 0.003);
		if (at is Point p)
		{
			_at = new Point(Math.Clamp(p.X / Math.Max(1.0, ActualWidth) * 2.0 - 1.0, -1.0, 1.0), Math.Clamp(p.Y / Math.Max(1.0, ActualHeight) * 2.0 - 1.0, -1.0, 1.0));
			RenderTransform = _lean ??= new MatrixTransform();
			RenderTransformOrigin = new Point(0.5, 0.5);
		}
		_give.Go(at == null ? 0.0 : 1.0, at == null ? MacSprings.Of27.Release : MacSprings.Of27.Press);
		Frames.Run(Give);
	}

	private bool Give(double dt)
	{
		if (_give == null || _lean == null)
		{
			return false;
		}
		bool more = _give.Step(dt);
		_lean.Matrix = Lean(_give.Value, _at, Tone.Tiles, ActualHeight > 0.0 ? ActualWidth / ActualHeight : 1.0);
		if (!more && _give.Value == 0.0)
		{
			RenderTransform = null;   // at rest nothing is left of it
			(_lean, _give) = (null, null);
		}
		return more;
	}

	internal static Matrix Lean(double much, Point at, bool tile, double wide)
	{
		double s = 1.0 - much * (tile ? 0.035 : 0.014), a = tile ? much * 0.030 * at.X * at.Y : 0.0;
		return new Matrix(s, a / Math.Max(1.0, wide), a * Math.Min(1.0, wide), s, tile ? much * 1.6 * at.X : 0.0, tile ? much * 1.6 * at.Y : 0.0);
	}

	// ----- brushes and pens all cards share

	private static readonly Brush Shadow = WidgetTone.B(Color.FromArgb(0x07, 0x00, 0x00, 0x00)), Shadow2 = WidgetTone.B(Color.FromArgb(0x12, 0x00, 0x00, 0x00)), LightRim = WidgetTone.B(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)),
		Hole = WidgetTone.B(Color.FromArgb(0xC0, 0x14, 0x10, 0x0D)), Ring = WidgetTone.Fall((unchecked((int)0xFFF4F1ED), 0.0), (unchecked((int)0xFF8C857E), 1.0)),
		Wood = WidgetTone.Fall((unchecked((int)0xFF6B4A30), 0.0), (unchecked((int)0xFF3B2517), 0.5), (unchecked((int)0xFF4C321F), 1.0)), White = WidgetTone.Fall((unchecked((int)0xFFFFFFFF), 0.0), (unchecked((int)0xFFE6E0D8), 1.0));

	private static readonly Pen TileOver = WidgetTone.Stroke(WidgetTone.B(Color.FromArgb(0x58, 0xFF, 0xFF, 0xFF)), 3.0),
		LineDark = WidgetTone.Stroke(WidgetTone.B(Color.FromArgb(0x66, 0x00, 0x00, 0x00)), 1.0), LineLight = WidgetTone.Stroke(WidgetTone.B(Color.FromArgb(0x22, 0x00, 0x00, 0x00)), 1.0),
		TopDark = WidgetTone.Stroke(WidgetTone.Fall((0x26FFFAF4, 0.0), (0x12FFFAF4, 1.0)), 1.0), TopLight = WidgetTone.Stroke(WidgetTone.Fall((unchecked((int)0xA0FFFFFF), 0.0), (0x50FFFFFF, 1.0)), 1.0),
		Edge = WidgetTone.Stroke(WidgetTone.B(Color.FromArgb(0x96, 0x1E, 0x17, 0x12)), 1.0), Thin = WidgetTone.Stroke(WidgetTone.B(Color.FromArgb(0x46, 0x1E, 0x17, 0x12)), 1.0), Soft = WidgetTone.Stroke(WidgetTone.B(Color.FromArgb(0x50, 0x5A, 0x43, 0x00)), 1.0),
		BevelDark = WidgetTone.Stroke(WidgetTone.B(Color.FromArgb(0x50, 0xFF, 0xE8, 0xCC)), 1.0), BevelLight = WidgetTone.Stroke(WidgetTone.B(Colors.White), 1.0);
}

// One card's window: under every other window, not in the taskbar or Alt+Tab, never taking the focus (but for a note that
// is being written).
internal sealed class WidgetWindow : Window
{
	internal WidgetItem Item { get; }

	internal WidgetKind Kind { get; }

	internal WidgetView View { get; private set; }

	internal WidgetCard Card { get; }

	// When this card has something new to show (Environment.TickCount64); never: long.MaxValue.
	internal long Due = long.MaxValue;

	// Skipped a refresh while the screen was off.
	internal bool Late;

	// What comes over the mouse: a small button that takes the card away, or the column of Windows 7.
	private FrameworkElement? _tools;

	private readonly Grid _all = new Grid();

	// The tone of all cards, and this card's own (Card.Tone).
	private WidgetTone _tone;

	private Rectangle _at;

	private double _scale = 1.0;

	private BitmapSource? _glass;

	private bool _waits;

	internal WidgetWindow(WidgetItem item, WidgetTone tone)
	{
		Item = item;
		Kind = WidgetKind.Find(item.Kind)!;
		_tone = tone;
		Title = "Widget: " + Kind.Name;
		AutomationProperties.SetName(this, Kind.Name + " widget");
		WindowStyle = WindowStyle.None;
		ResizeMode = ResizeMode.NoResize;
		AllowsTransparency = true;
		Background = null;
		ShowInTaskbar = false;
		ShowActivated = false;
		Focusable = false;
		UseLayoutRounding = true;
		WindowStartupLocation = WindowStartupLocation.Manual;
		FontFamily = new FontFamily("Segoe UI");
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
		Card = new WidgetCard(tone.For(Kind, item.Size));
		_all.Children.Add(Card);
		View = Make();
		AllowDrop = View.Drops;
		Content = _all;
		SourceInitialized += delegate
		{
			HwndSource src = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!;
			SetWindowLong(src.Handle, -20, GetWindowLong(src.Handle, -20) | 0x08000080);   // TOOLWINDOW, NOACTIVATE
			int yes = 1;
			DwmSetWindowAttribute(src.Handle, 12, ref yes, sizeof(int));   // stays while the user peeks at the desktop
			src.AddHook(Messages);
			// still pictures: the graphics card would only cost memory, and 80 ms for each new card
			src.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
		};
	}

	private WidgetView Make()
	{
		WidgetView v = Kind.Make();
		v.Item = Item;
		v.Tone = Card.Tone;
		v.Owner = this;
		v.Changed = delegate { Widgets.Save(); };
		FrameworkElement body;
		try
		{
			body = WidgetFrame.Around(v, Kind);
		}
		catch (Exception ex)
		{
			Logger.Log("Widgets: " + Kind.Id + ": " + ex.Message);
			body = new TextBlock();
		}
		Card.Child = new Grid { Background = Look.HitOnly, Children = { body } };
		View = v;
		MakeTools();
		Calm(_calm);
		Due = v.Next(Environment.TickCount64);
		return v;
	}

	// Another size, another style or other colours: the content is built again, its place and what it knows stay.
	internal void Rebuild(WidgetTone tone)
	{
		_tone = tone;
		View.Dispose();
		Card.Dress(tone.For(Kind, Item.Size));
		View = Make();
		if (_waits && !Card.Tone.Glassy)
		{
			_waits = false;
			FadeIn(false);
		}
	}

	// The card's own buttons changed when it has something new to show.
	internal void Soon()
	{
		Due = View.Next(Environment.TickCount64);
		Widgets.Plan();
	}

	internal void Refresh(long now, bool idle)
	{
		try
		{
			// a card that only shows readings is not asked for them while something covers it
			if (!View.OnlyWhenSeen || Seen())
			{
				View.Refresh();
				Late = false;
				(_far, _looks) = (0L, 0);
			}
			else
			{
				Due = Covered(now, View.Next(now), !Late);
				Late = true;
				return;
			}
			Due = View.Next(now);
			if (idle && Due != long.MaxValue && Due - now < 10000)
			{
				Due = now + 10000;
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Widgets: " + Kind.Id + ": " + ex.Message);
			Due = now + 60000;
		}
	}

	// When a covered card is looked at next, and how many looks soon after each other are left.
	private long _far;

	private int _looks;

	// A covered card shows nothing, so it is not woken for what it would show: twice a minute at most. Before that time it is only asked
	// (Widgets.Uncovered) when a window has just gone or got smaller; it may still lie there while it fades, so two more looks follow soon.
	private long Covered(long now, long next, bool asked)
	{
		_looks = _looks > 0 ? _looks - 1 : asked && now + 50 < _far ? 2 : 0;
		return _looks > 0 ? now + (_looks == 2 ? 700 : 2000) : _far = next == long.MaxValue ? next : Math.Max(next, now + 30000);
	}

	// ----- place

	internal Rectangle Place => _at;

	internal nint Handle => new WindowInteropHelper(this).EnsureHandle();

	internal void Put(Rectangle px)
	{
		_scale = MonitorDpi.ScaleFor(px);
		_at = px;
		int room = (int)Math.Round(WidgetCard.Shade * _scale);
		Width = (px.Width + 2 * room) / _scale;
		Height = (px.Height + 2 * room) / _scale;
		SetWindowPos(Handle, 1, px.X - room, px.Y - room, px.Width + 2 * room, px.Height + 2 * room, 0x10u);
		PlaceGlass();
	}

	private void Move(int x, int y)
	{
		_at.X = x;
		_at.Y = y;
		int room = (int)Math.Round(WidgetCard.Shade * _scale);
		SetWindowPos(Handle, 0, x - room, y - room, 0, 0, 0x15u);   // NOSIZE, NOZORDER, NOACTIVATE
		PlaceGlass();
	}

	internal void Glass(BitmapSource? glass)
	{
		_glass = glass;
		PlaceGlass();
		if (_waits)
		{
			_waits = false;
			FadeIn(false);
			if (Late)
			{
				// (what it shows was not asked for while it stood there unseen: now it is, and twice more should it not be drawn yet)
				_looks = 3;
				Due = Environment.TickCount64 + 60;
				Widgets.Plan();
			}
		}
	}

	private void PlaceGlass()
	{
		if (_glass == null)
		{
			Card.SetGlass(null, default);
			return;
		}
		Rectangle s = System.Windows.Forms.Screen.FromRectangle(_at).Bounds;
		double kx = (double)_glass.PixelWidth / s.Width, ky = (double)_glass.PixelHeight / s.Height;
		double w = _at.Width * kx, h = _at.Height * ky;
		Card.SetGlass(_glass, new Rect(Math.Clamp((_at.X - s.X) * kx, 0.0, Math.Max(0.0, _glass.PixelWidth - w)), Math.Clamp((_at.Y - s.Y) * ky, 0.0, Math.Max(0.0, _glass.PixelHeight - h)), w, h));
	}

	// ----- coming and going

	internal void Appear(bool fresh)
	{
		Show();
		Order();
		if (Widgets.Back)
		{
			Visibility = Visibility.Hidden;
		}
		if (WaitsFor(Card.Tone, _glass != null, GlassBack.On) && !fresh)
		{
			_waits = true;   // it comes with its glass, not before
			Card.Opacity = 0.0;
			return;
		}
		FadeIn(fresh);
	}

	// A flat tile and the objects of Windows 7 have no glass to wait for.
	internal static bool WaitsFor(WidgetTone tone, bool has, bool glassOn) => !has && glassOn && tone.Glassy;

	// It stands there unseen until its glass is made.
	internal bool Waits => _waits;

	private void FadeIn(bool fresh)
	{
		Card.Opacity = 1.0;
		if (!Motion.Enabled)
		{
			return;
		}
		if (MacTokens.NewNow)
		{
			Springs.Fade(Card, 1.0, from: 0.0);
			if (fresh)
			{
				Springs.Size(Middle(), 1.0, MacSprings.Of27.Panel, from: 0.90);
			}
			return;
		}
		Card.BeginAnimation(OpacityProperty, Motion.Anim(0.0, 1.0, Motion.Tok.FadeOutLong));
		if (fresh && Motion.AllowPress)
		{
			Grow(0.86, 1.0, Motion.Tok.MoveShort, null);
		}
	}

	// It grows and shrinks about its middle, and from the size it has just then.
	private ScaleTransform Middle()
	{
		Card.RenderTransformOrigin = new Point(0.5, 0.5);
		if (Card.RenderTransform is not ScaleTransform { IsFrozen: false } s)
		{
			Card.RenderTransform = s = new ScaleTransform();
		}
		return s;
	}

	private void Grow(double from, double to, Motion.Tok t, Action? then)
	{
		ScaleTransform s = new ScaleTransform(to, to);
		Card.RenderTransformOrigin = new Point(0.5, 0.5);
		Card.RenderTransform = s;
		DoubleAnimation a = Motion.Anim(from, to, t);
		if (then != null)
		{
			a.Completed += delegate { then(); };
		}
		s.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.Anim(from, to, t));
		s.BeginAnimation(ScaleTransform.ScaleYProperty, a);
	}

	internal void Leave(bool show)
	{
		View.Dispose();
		Due = long.MaxValue;
		if (!show || !Motion.Enabled)
		{
			Close();
			return;
		}
		IsHitTestVisible = false;
		if (MacTokens.NewNow)
		{
			if (!Motion.Still)   // (with less motion it only fades)
			{
				Springs.Size(Middle(), 0.90, MacSprings.Of27.Leave);
			}
			Springs.Fade(Card, 0.0, Close);
			return;
		}
		Card.Opacity = 0.0;
		Card.BeginAnimation(OpacityProperty, Motion.Anim(1.0, 0.0, Motion.Tok.ExitMoveLong));
		Grow(1.0, 0.9, Motion.Tok.ExitMoveLong, Close);
	}

	// Glides to its place after it was let go.
	internal void Slide(Rectangle to)
	{
		if (!Motion.Enabled || to.Size != _at.Size || Motion.Still)
		{
			Put(to);
			return;
		}
		if (MacTokens.NewNow)
		{
			_x.Jump(_at.X);
			_y.Jump(_at.Y);
			_x.To(to.X, MacSprings.Of27.Settle);
			_y.To(to.Y, MacSprings.Of27.Settle);
			(_x.Speed, _y.Speed) = (_handX.Speed, _handY.Speed);
			(_goal, _here) = (to, _at);
			Frames.Run(Settles);
			return;
		}
		Point from = new Point(_at.X, _at.Y);
		long start = Stopwatch.GetTimestamp();
		double ms = Math.Max(1.0, Motion.Time(Motion.Tok.MoveMicro).TotalMilliseconds);
		void Step(object? sender, EventArgs e)
		{
			double t = Math.Min(1.0, Stopwatch.GetElapsedTime(start).TotalMilliseconds / ms), eased = 1.0 - Math.Pow(1.0 - t, 3.0);
			if (_dragging || t >= 1.0)
			{
				CompositionTarget.Rendering -= Step;
				if (!_dragging)
				{
					Put(to);
				}
				return;
			}
			Move((int)Math.Round(from.X + (to.X - from.X) * eased), (int)Math.Round(from.Y + (to.Y - from.Y) * eased));
		}
		CompositionTarget.Rendering += Step;
	}

	// The new design: it goes on as fast as the hand that let it go, and settles in its place.
	private readonly Spring _x = new Spring(0.0, MacSprings.Of27.Settle, 0.5), _y = new Spring(0.0, MacSprings.Of27.Settle, 0.5);

	private readonly Hand _handX = new Hand(), _handY = new Hand();

	private Rectangle _goal, _here;

	private bool Settles(double dt)
	{
		if (_dragging || _at != _here)
		{
			return false;   // (taken again on the way, or it got another place from somewhere else)
		}
		bool more = _x.Step(dt) | _y.Step(dt);
		if (!more)
		{
			Put(_goal);
			return false;
		}
		Move((int)Math.Round(_x.Value), (int)Math.Round(_y.Value));
		_here = _at;
		return true;
	}

	internal void QaThrow(double x, double y)   // (tests: as if a hand had moved it so fast)
	{
		_handX.Forget();
		_handY.Forget();
		_handX.At(0.0);
		_handY.At(0.0);
		long t0 = Stopwatch.GetTimestamp();
		System.Threading.Thread.Sleep(20);
		double s = Stopwatch.GetElapsedTime(t0).TotalSeconds;
		_handX.At(x * s);
		_handY.At(y * s);
	}

	internal Rectangle QaAt => _at;

	internal (double X, double Y, double Fast) QaOnWay => (_x.Value, _y.Value, _x.Speed);

	// ----- order

	internal bool InFront => Widgets.Raised || ((Item.Front || View.Forward) && !Widgets.IsFull(Item));

	internal void Order()
	{
		SetWindowPos(Handle, InFront ? -1 : 1, 0, 0, 0, 0, 0x13u);
	}

	private nint Messages(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
	{
		if (msg == 0x46 && lParam != 0)   // WM_WINDOWPOSCHANGING: whoever asks, it stays under the other windows
		{
			WINDOWPOS p = Marshal.PtrToStructure<WINDOWPOS>(lParam);
			p.After = InFront ? -1 : 1;
			p.Flags &= ~4u;
			Marshal.StructureToPtr(p, lParam, false);
		}
		else if (msg == 0x21 && !_writes)   // WM_MOUSEACTIVATE
		{
			handled = true;
			return 3;
		}
		return 0;
	}

	// Whether any of it can be seen: the middle and near the corners.
	internal bool Seen()
	{
		// (asked while the card is still being built: it is about to come. Handle would make the window here, before it
		// knows that it never takes the focus and draws without the graphics card)
		nint own = new WindowInteropHelper(this).Handle;
		if (own == 0)
		{
			return true;
		}
		int dx = _at.Width / 5, dy = _at.Height / 5;
		return Hit(_at.X + _at.Width / 2, _at.Y + _at.Height / 2) || Hit(_at.X + dx, _at.Y + dy) || Hit(_at.Right - dx, _at.Y + dy) || Hit(_at.X + dx, _at.Bottom - dy) || Hit(_at.Right - dx, _at.Bottom - dy);

		bool Hit(int x, int y) => WindowFromPoint(new POINT { X = x, Y = y }) == own;
	}

	// ----- the mouse

	private System.Drawing.Point? _down;

	private Rectangle _from;

	private bool _dragging;

	private bool Inner(object source)
	{
		for (DependencyObject? d = source as DependencyObject; d != null && d != this; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
		{
			if (d == _tools && !Card.Tone.Seven || d is TextBoxBase or Thumb or ButtonBase)
			{
				return true;
			}
		}
		return false;
	}

	protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		bool inner = Inner(e.OriginalSource);
		if (!Widgets.Locked && !inner)
		{
			_down = SnapLayouts.Cursor();
			_from = _at;
		}
		if (!inner)
		{
			Card.Press(e.GetPosition(Card));
		}
		if (_writes && !Inner(e.OriginalSource))
		{
			EndWriting();
		}
		base.OnPreviewMouseLeftButtonDown(e);
	}

	protected override void OnPreviewMouseMove(MouseEventArgs e)
	{
		if (_down is System.Drawing.Point down)
		{
			if (e.LeftButton != MouseButtonState.Pressed)
			{
				_down = null;
			}
			else
			{
				System.Drawing.Point now = SnapLayouts.Cursor();
				if (!_dragging && Math.Abs(now.X - down.X) + Math.Abs(now.Y - down.Y) > 6 * _scale)
				{
					_dragging = Mouse.Capture(this, CaptureMode.Element);
					_handX.Forget();
					_handY.Forget();
					if (MacTokens.NewNow)
					{
						_from = new Rectangle(_at.X - now.X + down.X, _at.Y - now.Y + down.Y, _at.Width, _at.Height);   // (it may have been on its way: it is held where it is)
					}
					ShowTools(false);
					Card.Press(null);
				}
				if (_dragging)
				{
					System.Drawing.Point to = Widgets.Pull(new Rectangle(_from.X + now.X - down.X, _from.Y + now.Y - down.Y, _at.Width, _at.Height));
					Move(to.X, to.Y);
					_handX.At(to.X);
					_handY.At(to.Y);
					e.Handled = true;
				}
			}
		}
		base.OnPreviewMouseMove(e);
	}

	protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		_down = null;
		Card.Press(null);
		if (_dragging)
		{
			e.Handled = true;
			ReleaseMouseCapture();
		}
		base.OnPreviewMouseLeftButtonUp(e);
	}

	protected override void OnLostMouseCapture(MouseEventArgs e)
	{
		if (_dragging && Mouse.Captured != this)
		{
			_dragging = false;
			_down = null;
			Widgets.Dropped(this, _at);
		}
		base.OnLostMouseCapture(e);
	}

	protected override void OnMouseEnter(MouseEventArgs e)
	{
		ShowTools(!Widgets.Locked);
		Card.Over(true);
		Calm(false);
		if (Late)
		{
			Due = 0;   // it was covered when it had something new
			Widgets.Plan();
		}
		base.OnMouseEnter(e);
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		ShowTools(false);
		Card.Over(false);
		Card.Press(null);
		Calm(Widgets.Calm);
		base.OnMouseLeave(e);
	}

	protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
	{
		e.Handled = true;
		OpenMenu();
	}

	internal void OpenMenu() => TaskbarWindow.OpenMenu(BuildMenu());

	protected override void OnDragEnter(DragEventArgs e)
	{
		OnDragOver(e);
	}

	protected override void OnDragOver(DragEventArgs e)
	{
		e.Effects = Answer(View.Takes(e.Data), e.AllowedEffects);
		e.Handled = true;
	}

	protected override void OnDrop(DragEventArgs e)
	{
		// (said before anything else: what is not said counts as everything the source allows, and after "moved" it may delete its own)
		e.Effects = Answer(View.Takes(e.Data), e.AllowedEffects);
		e.Handled = true;
		if (e.Effects != DragDropEffects.None)
		{
			View.Take(e.Data);
		}
	}

	// What a card says to something that is dropped on it. It only remembers where the thing is: nothing is ever moved here.
	internal static DragDropEffects Answer(bool takes, DragDropEffects allowed) => !takes ? DragDropEffects.None : (allowed & DragDropEffects.Link) != 0 ? DragDropEffects.Link : allowed & DragDropEffects.Copy;

	// ----- what comes over the mouse

	private static readonly Geometry Cross = Geometry.Parse("M7,7 L15,15 M15,7 L7,15"), Minus = Geometry.Parse("M6.5,11 L15.5,11"), More = Geometry.Parse("M6,11 L6.1,11 M11,11 L11.1,11 M16,11 L16.1,11"), Grow2 = Geometry.Parse("M7,15 L15,7 M10.5,7 L15,7 L15,11.5");

	private void MakeTools()
	{
		if (_tools != null)
		{
			_all.Children.Remove(_tools);
			_tools = null;
		}
		WidgetTone t = Card.Tone;
		double edge = WidgetCard.Shade;
		if (t.Seven)
		{
			_tools = Column(t);
		}
		else if (View.CrossAt is double right)
		{
			_tools = Tool(t, Cross, "Remove", 22.0, delegate { Widgets.Remove(this); });
			(_tools.VerticalAlignment, _tools.Margin) = (VerticalAlignment.Center, new Thickness(0.0, 0.0, edge + right, 0.0));
		}
		else if (t.Mac)
		{
			// half over the corner, where it covers nothing
			_tools = Tool(t, Minus, "Remove", 22.0, delegate { Widgets.Remove(this); });
			_tools.Margin = new Thickness(0.0, edge - 5.0, edge - 5.0, 0.0);
		}
		else if (t.Tiles)
		{
			_tools = Tool(t, Cross, "Remove", 22.0, delegate { Widgets.Remove(this); });
			_tools.Margin = new Thickness(0.0, edge, edge, 0.0);
		}
		if (_tools == null)
		{
			return;   // (Windows 11 has "..." in the title row)
		}
		_tools.Opacity = 0.0;
		_tools.IsHitTestVisible = false;
		_tools.HorizontalAlignment = HorizontalAlignment.Right;
		if (View.CrossAt == null || t.Seven)
		{
			_tools.VerticalAlignment = VerticalAlignment.Top;
		}
		_all.Children.Add(_tools);
		if (IsMouseOver)
		{
			ShowTools(!Widgets.Locked);
		}
	}

	private Button Tool(WidgetTone t, Geometry sign, string name, double side, Action click)
	{
		FrameworkElementFactory back = new FrameworkElementFactory(typeof(Border)) { Name = "back" };
		bool dark = t.Seven || t.Tiles || t.IsDark;
		back.SetValue(Border.CornerRadiusProperty, new CornerRadius(t.Tiles ? 0.0 : t.Seven ? 2.0 : t.Eleven ? 4.0 : side / 2.0));
		back.SetValue(Border.BackgroundProperty, t.Seven ? Column7 : t.Tiles ? WidgetTone.B(Color.FromArgb(0x66, 0x00, 0x00, 0x00)) : dark ? WidgetTone.B(Color.FromRgb(0x5A, 0x53, 0x4C)) : WidgetTone.B(Color.FromRgb(0xE2, 0xDC, 0xD6)));
		if (t.Seven || t.Mac)
		{
			back.SetValue(Border.BorderThicknessProperty, new Thickness(1.0));
			back.SetValue(Border.BorderBrushProperty, t.Seven ? WidgetTone.B(Color.FromArgb(0xC0, 0x0A, 0x08, 0x07)) : WidgetTone.B(Color.FromArgb(0x40, 0x00, 0x00, 0x00)));
		}
		FrameworkElementFactory line = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path)) { Name = "line" };
		line.SetValue(System.Windows.Shapes.Path.DataProperty, sign);
		line.SetValue(System.Windows.Shapes.Shape.StrokeProperty, dark ? WidgetTone.B(Color.FromRgb(0xF6, 0xF1, 0xEA)) : WidgetTone.B(Color.FromRgb(0x2A, 0x24, 0x1E)));
		line.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, sign == More ? 2.2 : t.Mac ? 1.8 : 1.4);
		line.SetValue(System.Windows.Shapes.Shape.StrokeStartLineCapProperty, PenLineCap.Round);
		line.SetValue(System.Windows.Shapes.Shape.StrokeEndLineCapProperty, PenLineCap.Round);
		line.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
		line.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
		line.SetValue(WidthProperty, 22.0);
		line.SetValue(HeightProperty, 22.0);
		line.SetValue(MarginProperty, new Thickness((side - 22.0) / 2.0 - (t.Seven || t.Mac ? 1.0 : 0.0)));
		back.AppendChild(line);
		ControlTemplate p = new ControlTemplate(typeof(Button)) { VisualTree = back };
		Trigger over = new Trigger { Property = IsMouseOverProperty, Value = true };
		over.Setters.Add(new Setter(Border.BackgroundProperty, sign == Cross || sign == Minus ? WidgetTone.B(Color.FromRgb(0xC4, 0x4B, 0x3C)) : WidgetTone.B(Color.FromRgb(0x6E, 0x66, 0x5E)), "back"));
		p.Triggers.Add(over);
		Trigger down = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
		down.Setters.Add(new Setter(OpacityProperty, 0.6, "line"));
		p.Triggers.Add(down);
		Button b = new Button { Width = side, Height = side, Focusable = false, ToolTip = name, Cursor = Cursors.Arrow, Template = p };
		AutomationProperties.SetName(b, name + ": " + Kind.Name);
		b.Click += delegate { click(); };
		return b;
	}

	private static readonly Brush Column7 = WidgetTone.Fall((unchecked((int)0xE6655F59), 0.0), (unchecked((int)0xE6302C29), 0.5), (unchecked((int)0xE61C1917), 1.0));

	// Beside an object of Windows 7: close, the next size, its menu, and dots to take it by.
	private FrameworkElement Column(WidgetTone t)
	{
		StackPanel s = new StackPanel { Width = 17.0, Margin = new Thickness(0.0, WidgetCard.Shade, 1.0, 0.0), Background = Look.HitOnly };
		s.Children.Add(Tool(t, Cross, "Close", 17.0, delegate { Widgets.Remove(this); }));
		bool low = Kind.Bar && Item.Size == "S";
		if (Kind.Sizes.Length > 1 && !low)
		{
			string next = Kind.Sizes[(Kind.Sizes.IndexOf(Item.Size, StringComparison.Ordinal) + 1) % Kind.Sizes.Length].ToString();
			s.Children.Add(Tool(t, Grow2, next switch { "S" => "Small size", "M" => "Medium size", _ => "Large size" }, 17.0, delegate { Widgets.Resize(this, next); }));
		}
		s.Children.Add(Tool(t, More, "Options", 17.0, OpenMenu));
		System.Windows.Shapes.Path dots = new System.Windows.Shapes.Path { Data = Dots, Fill = WidgetTone.B(Color.FromRgb(0xD8, 0xD1, 0xC8)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		s.Children.Add(new Border { Height = low ? 18.0 : 26.0, Background = Column7, BorderBrush = WidgetTone.B(Color.FromArgb(0xC0, 0x0A, 0x08, 0x07)), BorderThickness = new Thickness(1.0), CornerRadius = new CornerRadius(2.0), Cursor = Cursors.SizeAll, Child = dots, ToolTip = "Drag to move" });
		return s;
	}

	private static readonly Geometry Dots = Grip();

	private static Geometry Grip()
	{
		GeometryGroup g = new GeometryGroup();
		for (int i = 0; i < 8; i++)
		{
			g.Children.Add(new RectangleGeometry(new Rect(i % 2 * 4.0, i / 2 * 4.0, 2.0, 2.0)));
		}
		g.Freeze();
		return g;
	}

	internal void QaOver()
	{
		Card.Over(true);
		if (_tools != null)
		{
			_tools.Opacity = 1.0;
		}
	}

	internal void CrossAgain() => ShowTools(IsMouseOver && !Widgets.Locked);

	private void ShowTools(bool on)
	{
		if (_tools == null)
		{
			return;
		}
		if (_dragging || !View.Closable)
		{
			on = false;
		}
		_tools.IsHitTestVisible = on;
		double from = _tools.Opacity, to = on ? 1.0 : 0.0;
		if (MacTokens.NewNow)
		{
			Springs.Fade(_tools, to);
			return;
		}
		_tools.Opacity = to;
		if (from != to && Motion.Enabled)
		{
			_tools.BeginAnimation(OpacityProperty, Motion.Anim(from, to, Motion.Tok.FadeIn));
		}
	}

	// ----- a Mac's cards are quiet while the user works in a window: less colour and a little less weight

	private bool _calm;

	private double _quiet;

	internal void Calm(bool on)
	{
		if (!Card.Tone.Mac || Card.Tone.Contrast || Widgets.Choosing || (on && IsMouseOver))
		{
			on = false;
		}
		_calm = on;
		if (!Motion.Enabled || !IsVisible)
		{
			_quiet = on ? 1.0 : 0.0;
			ShowCalm();
		}
		else if (_quiet != (on ? 1.0 : 0.0))
		{
			Frames.Run(Calmer);
		}
		else
		{
			ShowCalm();
		}
	}

	private bool Calmer(double dt)
	{
		double to = _calm ? 1.0 : 0.0, by = dt / (_calm ? 0.35 : 0.16);
		_quiet = Math.Abs(to - _quiet) <= by ? to : _quiet + Math.Sign(to - _quiet) * by;
		ShowCalm();
		return _quiet != to;
	}

	private void ShowCalm() => Quiet(Card, _quiet);

	internal static void Quiet(WidgetCard card, double share)
	{
		card.Tone.Quiet(share);
		if (card.Child != null)
		{
			card.Child.Opacity = 1.0 - 0.20 * share;
		}
	}

	// ----- the menu

	internal ContextMenu BuildMenu()
	{
		ContextMenu m = new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"], Placement = PlacementMode.MousePoint, PlacementTarget = this };
		TaskbarContextMenu.ApplyTheme(m);
		m.Items.Add(TaskbarContextMenu.Caption(Kind.Name));
		foreach ((string id, string name) in new[] { ("S", "Small"), ("M", "Medium"), ("L", "Large") })
		{
			if (Kind.Sizes.Contains(id, StringComparison.Ordinal))
			{
				m.Items.Add(TaskbarContextMenu.Choice(name, Item.Size == id, delegate { Widgets.Resize(this, id); }));
			}
		}
		int before = m.Items.Count;
		m.Items.Add(TaskbarContextMenu.Sep());
		View.Menu(m);
		if (m.Items.Count > before + 1)
		{
			m.Items.Add(TaskbarContextMenu.Sep());
		}
		m.Items.Add(TaskbarContextMenu.Check("Keep in front of windows", Item.Front, delegate(bool on)
		{
			Item.Front = on;
			Widgets.Save();
			Order();
		}));
		m.Items.Add(TaskbarContextMenu.Check("Lock all in place", Widgets.Locked, Widgets.Lock));
		m.Items.Add(TaskbarContextMenu.Sep());
		m.Items.Add(TaskbarContextMenu.Leaf("Add widgets", 0xE710, delegate { WidgetGallery.Open(System.Windows.Forms.Screen.FromRectangle(_at)); }));
		m.Items.Add(TaskbarContextMenu.Leaf("Remove", 0xE711, delegate { Widgets.Remove(this); }));
		return m;
	}

	// ----- writing (notes): only then does the card take the keyboard

	private bool _writes;

	internal void StartWriting()
	{
		if (_writes)
		{
			return;
		}
		_writes = true;
		nint h = Handle;
		SetWindowLong(h, -20, GetWindowLong(h, -20) & ~0x08000000);
		WindowUtil.ForceForeground(this);
	}

	internal void EndWriting()
	{
		if (!_writes)
		{
			return;
		}
		_writes = false;
		Keyboard.ClearFocus();
		nint h = Handle;
		SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000);
	}

	protected override void OnDeactivated(EventArgs e)
	{
		EndWriting();
		base.OnDeactivated(e);
	}

	// Alt+F4 and the like only while a note is written; the card is closed by its own button.
	protected override void OnPreviewKeyDown(KeyEventArgs e)
	{
		if (e.Key == Key.Escape && _writes)
		{
			EndWriting();
			e.Handled = true;
		}
		base.OnPreviewKeyDown(e);
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct WINDOWPOS
	{
		public nint Hwnd, After;

		public int X, Y, W, H;

		public uint Flags;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct POINT
	{
		public int X, Y;
	}

	[DllImport("user32.dll")] private static extern int GetWindowLong(nint h, int i);

	[DllImport("user32.dll")] private static extern int SetWindowLong(nint h, int i, int v);

	[DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int cx, int cy, uint flags);

	[DllImport("user32.dll")] private static extern nint WindowFromPoint(POINT p);

	[DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
}
