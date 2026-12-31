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

// The body of a card: rounded glass with a light edge and a soft shade under it. The glass is a part of one picture of the
// whole screen, so while the card is dragged only the part changes and the glass follows at no cost.
internal sealed class WidgetCard : Decorator
{
	// Room around the body for the shade.
	internal const double Shade = 10.0;

	internal static double Radius => Look.Premium ? 22.0 : 0.0;

	// A bar has fully round ends.
	internal static double RadiusFor(double high) => Look.Premium && high < 60.0 ? high / 2.0 : Radius;

	private WidgetTone _tone;

	private ImageSource? _glass;

	private Rect _part;

	internal WidgetCard(WidgetTone tone)
	{
		_tone = tone;
		SnapsToDevicePixels = true;
	}

	internal void Dress(WidgetTone tone)
	{
		_tone = tone;
		InvalidateVisual();
	}

	// The picture and the part of it behind this card, in the picture's own pixels.
	internal void SetGlass(ImageSource? glass, Rect part)
	{
		if (!ReferenceEquals(_glass, glass) || _part != part)
		{
			_glass = glass;
			_part = part;
			InvalidateVisual();
		}
	}

	protected override Size MeasureOverride(Size room)
	{
		Child?.Measure(new Size(Math.Max(0.0, room.Width - 2.0 * Shade), Math.Max(0.0, room.Height - 2.0 * Shade)));
		return room;
	}

	protected override Size ArrangeOverride(Size size)
	{
		if (Child is FrameworkElement c)
		{
			Rect body = new Rect(Shade, Shade, Math.Max(0.0, size.Width - 2.0 * Shade), Math.Max(0.0, size.Height - 2.0 * Shade));
			c.Arrange(body);
			RectangleGeometry clip = new RectangleGeometry(new Rect(-c.Margin.Left, -c.Margin.Top, body.Width, body.Height), RadiusFor(body.Height), RadiusFor(body.Height));   // counted from inside its margin
			clip.Freeze();
			c.Clip = clip;
		}
		return size;
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth - 2.0 * Shade, h = ActualHeight - 2.0 * Shade;
		if (w <= 4.0 || h <= 4.0)
		{
			return;
		}
		Rect body = new Rect(Shade, Shade, w, h);
		double r = RadiusFor(h);
		if (Look.Premium)
		{
			// a few faint rounded shapes, each a little larger: a soft shade without an effect
			for (int i = 8; i >= 1; i--)
			{
				double by = 8.0 * Math.Pow(i / 8.0, 1.7);   // close together at the body, further apart outwards: it fades out instead of ending
				dc.DrawRoundedRectangle(Shadow, null, new Rect(body.X - by, body.Y - by + 2.0, w + 2.0 * by, h + 2.0 * by), r + by, r + by);
			}
		}
		Brush fill = _tone.Fill;
		if (_glass != null && _part.Width > 0.0 && _part.Height > 0.0)
		{
			ImageBrush b = new ImageBrush(_glass) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = _part };
			b.Freeze();
			fill = b;
		}
		dc.DrawRoundedRectangle(fill, null, body, r, r);
		if (_glass != null)
		{
			Look.GlassEdge(dc, body, r, _tone.IsDark);
			return;
		}
		Pen rim = new Pen(_tone.IsDark ? Look.Rim : LightRim, 1.0);
		rim.Freeze();
		dc.DrawRoundedRectangle(null, rim, new Rect(body.X + 0.5, body.Y + 0.5, w - 1.0, h - 1.0), Math.Max(0.0, r - 0.5), Math.Max(0.0, r - 0.5));
	}

	private static readonly Brush Shadow = WidgetTone.B(Color.FromArgb(0x07, 0x00, 0x00, 0x00));

	private static readonly Brush LightRim = WidgetTone.B(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF));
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

	private readonly Button _close;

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
		AllowDrop = Kind.Id is "apps" or "photo";
		UseLayoutRounding = true;
		WindowStartupLocation = WindowStartupLocation.Manual;
		FontFamily = new FontFamily("Segoe UI");
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
		Card = new WidgetCard(tone);
		_close = CloseButton();
		View = Make();
		Content = Card;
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
		v.Tone = _tone;
		v.Owner = this;
		v.Changed = delegate { Widgets.Save(); };
		Grid g = new Grid { Background = Look.HitOnly };
		FrameworkElement body;
		try
		{
			body = v.Build();
			v.Refresh();
		}
		catch (Exception ex)
		{
			Logger.Log("Widgets: " + Kind.Id + ": " + ex.Message);
			body = new TextBlock();
		}
		g.Children.Add(body);
		(_close.Parent as Panel)?.Children.Remove(_close);
		_close.VerticalAlignment = v.CrossAt == null ? VerticalAlignment.Top : VerticalAlignment.Center;
		_close.Margin = v.CrossAt is double right ? new Thickness(0.0, 0.0, right, 0.0) : new Thickness(0.0, 8.0, 8.0, 0.0);
		g.Children.Add(_close);
		Card.Child = g;
		Due = v.Next(Environment.TickCount64);
		return v;
	}

	// Another size or other colours: the content is built again.
	internal void Rebuild(WidgetTone tone)
	{
		_tone = tone;
		View.Dispose();
		Card.Dress(tone);
		StyleClose();
		View = Make();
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

	// ----- place

	internal Rectangle Place => _at;

	private nint Handle => new WindowInteropHelper(this).EnsureHandle();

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
		if (_glass == null && GlassBack.On && !fresh)
		{
			_waits = true;   // it comes with its glass, not before
			Card.Opacity = 0.0;
			return;
		}
		FadeIn(fresh);
	}

	private void FadeIn(bool fresh)
	{
		Card.Opacity = 1.0;
		if (!Motion.Enabled)
		{
			return;
		}
		Card.BeginAnimation(OpacityProperty, Motion.Anim(0.0, 1.0, Motion.Tok.FadeOutLong));
		if (fresh && Motion.AllowPress)
		{
			Grow(0.86, 1.0, Motion.Tok.MoveShort, null);
		}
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
		Card.Opacity = 0.0;
		Card.BeginAnimation(OpacityProperty, Motion.Anim(1.0, 0.0, Motion.Tok.ExitMoveLong));
		Grow(1.0, 0.9, Motion.Tok.ExitMoveLong, Close);
	}

	// Glides to its place after it was let go.
	internal void Slide(Rectangle to)
	{
		if (!Motion.Enabled || to.Size != _at.Size)
		{
			Put(to);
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

	// ----- order

	private bool InFront => Widgets.Raised || (Item.Front && !Widgets.IsFull(Item));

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
		nint own = Handle;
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
			if (d == _close || d is TextBoxBase || d is Thumb)
			{
				return true;
			}
		}
		return false;
	}

	protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		if (!Widgets.Locked && !Inner(e.OriginalSource))
		{
			_down = SnapLayouts.Cursor();
			_from = _at;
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
					ShowClose(false);
				}
				if (_dragging)
				{
					System.Drawing.Point to = Widgets.Pull(new Rectangle(_from.X + now.X - down.X, _from.Y + now.Y - down.Y, _at.Width, _at.Height));
					Move(to.X, to.Y);
					e.Handled = true;
				}
			}
		}
		base.OnPreviewMouseMove(e);
	}

	protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		_down = null;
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
		ShowClose(!Widgets.Locked);
		base.OnMouseEnter(e);
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		ShowClose(false);
		base.OnMouseLeave(e);
	}

	protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
	{
		e.Handled = true;
		TaskbarWindow.OpenMenu(BuildMenu());
	}

	protected override void OnDragEnter(DragEventArgs e)
	{
		OnDragOver(e);
	}

	protected override void OnDragOver(DragEventArgs e)
	{
		e.Effects = View.Takes(e.Data) ? DragDropEffects.Link | (e.AllowedEffects & DragDropEffects.Copy) : DragDropEffects.None;
		e.Handled = true;
	}

	protected override void OnDrop(DragEventArgs e)
	{
		e.Handled = true;
		if (View.Takes(e.Data))
		{
			View.Take(e.Data);
		}
	}

	// ----- the small round button that closes the card

	private Button CloseButton()
	{
		Button b = new Button
		{
			Width = 22.0,
			Height = 22.0,
			Margin = new Thickness(0.0, 8.0, 8.0, 0.0),
			HorizontalAlignment = HorizontalAlignment.Right,
			VerticalAlignment = VerticalAlignment.Top,
			Focusable = false,
			Opacity = 0.0,
			IsHitTestVisible = false,
			ToolTip = "Remove",
			Cursor = Cursors.Arrow
		};
		AutomationProperties.SetName(b, "Remove " + Kind.Name + " widget");
		b.Click += delegate { Widgets.Remove(this); };
		_closeStyled = b;
		StyleClose();
		return b;
	}

	private Button? _closeStyled;

	private void StyleClose()
	{
		if (_closeStyled is not Button b)
		{
			return;
		}
		FrameworkElementFactory back = new FrameworkElementFactory(typeof(Border));
		back.Name = "back";
		back.SetValue(Border.CornerRadiusProperty, new CornerRadius(11.0));
		back.SetValue(Border.BackgroundProperty, _tone.IsDark ? WidgetTone.B(Color.FromArgb(0xE0, 0x3A, 0x33, 0x2D)) : WidgetTone.B(Color.FromArgb(0xF0, 0xE4, 0xDE, 0xD8)));
		FrameworkElementFactory cross = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
		cross.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M7,7 L15,15 M15,7 L7,15"));
		cross.SetValue(System.Windows.Shapes.Shape.StrokeProperty, _tone.Ink);
		cross.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, 1.4);
		cross.SetValue(System.Windows.Shapes.Shape.StrokeStartLineCapProperty, PenLineCap.Round);
		cross.SetValue(System.Windows.Shapes.Shape.StrokeEndLineCapProperty, PenLineCap.Round);
		back.AppendChild(cross);
		ControlTemplate t = new ControlTemplate(typeof(Button)) { VisualTree = back };
		Trigger over = new Trigger { Property = IsMouseOverProperty, Value = true };
		over.Setters.Add(new Setter(Border.BackgroundProperty, WidgetTone.B(Color.FromRgb(0xC4, 0x4B, 0x3C)), "back"));
		t.Triggers.Add(over);
		b.Template = t;
	}

	internal void CrossAgain() => ShowClose(IsMouseOver && !Widgets.Locked);

	private void ShowClose(bool on)
	{
		if (_dragging || !View.Closable)
		{
			on = false;
		}
		_close.IsHitTestVisible = on;
		double from = _close.Opacity, to = on ? 1.0 : 0.0;
		_close.Opacity = to;
		if (from != to && Motion.Enabled)
		{
			_close.BeginAnimation(OpacityProperty, Motion.Anim(from, to, Motion.Tok.FadeIn));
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
