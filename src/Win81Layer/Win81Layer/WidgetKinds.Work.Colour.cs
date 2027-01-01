#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// ===== colour picker: a click on the pipette takes one still picture of the screens, and a magnifier over it follows the pointer until
// a point is chosen. Nothing watches the mouse or the screen before or after that.

internal sealed class ColourView : WorkView
{
	private Border? _plate;

	private TextBlock? _hex;

	private FrameworkElement? _off, _here;

	private WrapPanel? _last;

	private readonly List<(TextBlock Text, Func<Color, string> As)> _forms = new List<(TextBlock, Func<Color, string>)>();

	internal override bool Titled => true;

	protected override double UndoFoot => 2.0;

	private static readonly (string Name, Func<Color, string> As)[] Forms =
	{
		("HEX", c => "#" + Hex(c)), ("RGB", c => $"{c.R}, {c.G}, {c.B}"), ("HSL", Hsl)
	};

	internal static string Hex(Color c) => $"{c.R:X2}{c.G:X2}{c.B:X2}";

	internal static string Hsl(Color c)
	{
		double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, most = Math.Max(r, Math.Max(g, b)), least = Math.Min(r, Math.Min(g, b)), l = (most + least) / 2.0, d = most - least;
		double s = d == 0.0 ? 0.0 : d / (1.0 - Math.Abs(2.0 * l - 1.0)), h = d == 0.0 ? 0.0 : most == r ? (g - b) / d % 6.0 : most == g ? (b - r) / d + 2.0 : (r - g) / d + 4.0;
		return string.Format(CultureInfo.InvariantCulture, "{0:0}, {1:0}%, {2:0}%", (h * 60.0 + 360.0) % 360.0, s * 100.0, l * 100.0);
	}

	private Color? Now_ => Book.Colours.Count > 0 ? WidgetTone.Hex(int.Parse(Book.Colours[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture)) : null;

	private double Round_(double side) => Tone.Tiles ? 0.0 : Tone.Mac ? Math.Min(14.0, side * 0.28) : Tone.Inner;

	protected override FrameworkElement Make()
	{
		_forms.Clear();
		_last = null;
		_off = Empty(0xEF3C, Size == "S" ? "No colour yet" : "No colours yet", Size == "L" ? "Take one from any point of the screen" : "", Size == "S" ? "Pick" : "Pick a colour", Pick);
		_here = Colours();
		return new Grid { Children = { _here, _off } };
	}

	private FrameworkElement Colours()
	{
		_hex = Even(Text("", Size == "L" ? 18.0 : 15.0, weight: Strong));
		double side = Size == "L" ? 76.0 : Size == "M" ? Math.Min(72.0, Room.Height) : 0.0;
		_plate = new Border { CornerRadius = new CornerRadius(Round_(Size == "S" ? 60.0 : side)), BorderThickness = new Thickness(1.0), BorderBrush = Tone.Line, Background = Tone.Lift };
		FrameworkElement plate = Press(_plate, "Copy this colour", delegate { Say(0); }, Round_(Size == "S" ? 60.0 : side));
		WorkKey pick = new WorkKey(Tone, 0xEF3C, "Pick a colour from the screen", Pick, Size == "S" ? 30.0 : 36.0, Size == "S" ? 13.0 : 15.0) { Plate = true };
		if (Size == "S")
		{
			return new DockPanel { Children = { To(new DockPanel { Margin = new Thickness(0.0, 7.0, 0.0, 0.0), Children = { To(pick, Dock.Right), Put(_hex, down: VerticalAlignment.Center) } }, Dock.Bottom), plate } };
		}
		(plate.Width, plate.Height) = (side, side);
		_last = new WrapPanel { ClipToBounds = true };
		if (Size == "M")
		{
			plate.VerticalAlignment = VerticalAlignment.Center;
			_last.Height = 28.0;
			TextBlock rgb = Even(Text("", Tone.Small, Tone.Ink2));
			_forms.Add((rgb, Forms[1].As));
			StackPanel words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _hex, rgb } };
			return new DockPanel { Children = { To(plate, Dock.Left), new DockPanel { Margin = new Thickness(14.0, 0.0, 0.0, 0.0), VerticalAlignment = VerticalAlignment.Center, Children = { To(new DockPanel { Children = { To(pick, Dock.Right), words } }, Dock.Top), Put(_last, 0.0, 8.0) } } } };
		}
		StackPanel all = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
		for (int i = 0; i < Forms.Length; i++)
		{
			int at = i;
			TextBlock value = Even(Text("", i == 0 ? 16.0 : Tone.Normal, weight: i == 0 ? Strong : null));
			_forms.Add((value, Forms[i].As));
			TextBlock name = Text(Forms[i].Name, Tone.Small, Tone.Ink2);
			name.Width = 32.0;
			name.VerticalAlignment = VerticalAlignment.Center;
			all.Children.Add(Press(new DockPanel { Margin = new Thickness(6.0, 2.0, 6.0, 3.0), Children = { To(name, Dock.Left), value } }, "Copy as " + Forms[i].Name, delegate { Say(at); }, Tone.Mac ? 8.0 : null));
		}
		FrameworkElement top = new DockPanel { Children = { To(plate, Dock.Left), To(Put(pick, 8.0, 0.0, 0.0, 0.0, VerticalAlignment.Center), Dock.Right), Put(all, 10.0) } };
		return new DockPanel { Children = { To(top, Dock.Top), Put(_last, 0.0, 18.0) } };
	}

	protected override void Fill()
	{
		Color? now = Now_;
		_plate!.Background = now is Color c ? Tone.Paint(c) : Tone.Lift;
		_hex!.Text = now is Color h ? "#" + Hex(h) : "";
		(_off!.Visibility, _here!.Visibility) = now == null ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
		foreach ((TextBlock text, Func<Color, string> how) in _forms)
		{
			text.Text = now is Color x ? how(x) : "";
		}
		if (_last == null)
		{
			return;
		}
		// (as many as fit, from edge to edge)
		double side = Size == "L" ? 30.0 : 22.0, least = Size == "L" ? 9.0 : 6.0, wide = Room.Width - (Size == "M" ? Math.Min(72.0, Room.Height) + 14.0 : 0.0);
		int across = (int)((wide + least) / (side + least)), rows = Size == "L" ? (int)((Room.Height - 94.0 + least) / (side + least)) : 1;
		double gap = Math.Floor((wide - across * side) / (across - 1) * 2.0) / 2.0;
		string[] had = Book.Colours.Skip(Size == "L" ? 0 : 1).Take(Math.Max(1, across * rows)).ToArray();
		_last.Children.Clear();
		for (int i = 0; i < had.Length; i++)
		{
			string hex = had[i];
			Border b = new Border { Width = side, Height = side, CornerRadius = new CornerRadius(Tone.Tiles ? 0.0 : Tone.Mac ? side / 2.0 : 4.0), Background = Tone.Paint(WidgetTone.Hex(int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture))), BorderBrush = Tone.Line, BorderThickness = new Thickness(1.0) };
			FrameworkElement key = Press(b, "#" + hex, delegate { Do(k => Put(k.Colours, hex)); Say(0); }, Tone.Mac ? side / 2.0 : null);
			key.Tag = hex;
			key.Margin = new Thickness(0.0, 0.0, i % across == across - 1 ? 0.0 : gap, Size == "L" ? least : 0.0);
			_last.Children.Add(key);
		}
	}

	// The newest first; one that was there comes forward.
	internal static void Put(List<string> colours, string hex)
	{
		colours.RemoveAll(c => c.Equals(hex, StringComparison.OrdinalIgnoreCase));
		colours.Insert(0, hex.ToUpperInvariant());
		if (colours.Count > 40)
		{
			colours.RemoveRange(40, colours.Count - 40);
		}
	}

	private void Say(int form)
	{
		if (Sample || Now_ is not Color c)
		{
			return;
		}
		FileShell.CopyText(Forms[form].As(c));
		Copied(Size == "L" ? _forms[form].Text : Size == "M" && form == 1 ? _forms[0].Text : _hex!, Fill);
	}

	private void Pick()
	{
		if (!Sample)
		{
			ColourPick.Start(c =>
			{
				Do(b => Put(b.Colours, Hex(c)));
				Say(0);
			});
		}
	}

	protected override void CardMenu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Leaf("Pick a colour from the screen", 0xEF3C, Pick));
		if (Now_ is Color c)
		{
			for (int i = 0; i < Forms.Length; i++)
			{
				int at = i;
				m.Items.Add(TaskbarContextMenu.Leaf("Copy " + Forms[i].As(c), 0xE8C8, delegate { Say(at); }));
			}
			string? over = _last?.Children.OfType<FrameworkElement>().FirstOrDefault(k => k.IsMouseOver)?.Tag as string;
			string gone = over ?? Book.Colours[0];
			m.Items.Add(TaskbarContextMenu.Leaf("Delete #" + gone, 0xE711, delegate { Delete(Book.Colours, x => x == gone, "#" + gone); }));
			m.Items.Add(TaskbarContextMenu.Leaf("Delete all colours", 0xE74D, delegate { Delete(Book.Colours, _ => true, "all colours"); }));
		}
	}
}

// The still picture of each screen with the magnifier over it. A click or Enter chooses, the arrow keys go one point further, Esc or the
// right button leaves.
internal static class ColourPick
{
	private static readonly List<Window> Open = new List<Window>();

	internal static void Start(Action<Color> picked)
	{
		if (Open.Count > 0 || SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		// (a tip or a menu that is still on the screen has gone by then)
		DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120.0) };
		t.Tick += delegate
		{
			t.Stop();
			try
			{
				Begin(picked);
			}
			catch (Exception ex)
			{
				Logger.Log("Colour: " + ex.GetType().Name);
				End();
			}
		};
		t.Start();
	}

	private static void Begin(Action<Color> picked)
	{
		List<(System.Drawing.Rectangle At, BitmapSource Still)> stills = System.Windows.Forms.Screen.AllScreens.Select(s => (s.Bounds, Still(s.Bounds))).ToList();
		foreach ((System.Drawing.Rectangle at, BitmapSource still) in stills)
		{
			ColourLens lens = new ColourLens(still);
			Window w = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true, Background = Brushes.Black, Content = lens, Title = "Pick a colour", Cursor = Cursors.None, WindowStartupLocation = WindowStartupLocation.Manual, UseLayoutRounding = true };
			nint h = new WindowInteropHelper(w).EnsureHandle();
			SetWindowPos(h, -1, at.X, at.Y, at.Width, at.Height, 0x10u);
			lens.Chosen = c =>
			{
				End();
				picked(c);
			};
			w.KeyDown += delegate(object sender, KeyEventArgs e)
			{
				e.Handled = true;
				Vector by = e.Key switch { Key.Left => new Vector(-1.0, 0.0), Key.Right => new Vector(1.0, 0.0), Key.Up => new Vector(0.0, -1.0), Key.Down => new Vector(0.0, 1.0), _ => default };
				if (by != default && GetCursorPos(out POINT p))
				{
					SetCursorPos(p.X + (int)by.X, p.Y + (int)by.Y);
				}
				else if (e.Key is Key.Return or Key.Space)
				{
					Open.Select(o => (ColourLens)o.Content).FirstOrDefault(l => l.Points)?.Choose();
				}
				else if (e.Key == Key.Escape)
				{
					End();
				}
			};
			w.MouseRightButtonUp += delegate { End(); };
			w.Closed += delegate { End(); };
			w.Deactivated += delegate { w.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				if (!Open.Any(o => o.IsActive))
				{
					End();   // (another program came in front)
				}
			}); };
			Open.Add(w);
			w.Show();
			SetWindowPos(h, -1, at.X, at.Y, at.Width, at.Height, 0x40u);   // (once more: a screen with another scale makes it another size)
		}
		// the magnifier is there at once, not only when the pointer moves
		GetCursorPos(out POINT now);
		int on = Math.Max(0, stills.FindIndex(s => s.At.Contains(now.X, now.Y)));
		Window first = Open[on];
		first.Activate();
		first.Focus();
		first.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)delegate
		{
			if (first.Content is ColourLens lens)
			{
				lens.Show(new Point((now.X - stills[on].At.X) * lens.ActualWidth / stills[on].At.Width, (now.Y - stills[on].At.Y) * lens.ActualHeight / stills[on].At.Height));
			}
		});
	}

	private static void End()
	{
		Window[] all = Open.ToArray();
		Open.Clear();
		foreach (Window w in all)
		{
			w.Content = null;
			w.Close();
		}
	}

	private static BitmapSource Still(System.Drawing.Rectangle at)
	{
		using System.Drawing.Bitmap b = new System.Drawing.Bitmap(at.Width, at.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
		using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(b))
		{
			g.CopyFromScreen(at.X, at.Y, 0, 0, at.Size, System.Drawing.CopyPixelOperation.SourceCopy);
		}
		System.Drawing.Imaging.BitmapData d = b.LockBits(new System.Drawing.Rectangle(0, 0, at.Width, at.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, b.PixelFormat);
		try
		{
			BitmapSource s = BitmapSource.Create(at.Width, at.Height, 96.0, 96.0, PixelFormats.Bgr32, null, d.Scan0, d.Stride * at.Height, d.Stride);
			s.Freeze();
			return s;
		}
		finally
		{
			b.UnlockBits(d);
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct POINT
	{
		public int X, Y;
	}

	[DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int cx, int cy, uint flags);

	[DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);

	[DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
}

// The picture, and the round magnifier that follows the pointer: each point of the screen as a small square, the one in the middle framed.
internal sealed class ColourLens : FrameworkElement
{
	private const int Across = 15;

	private const double Cell = 10.0, Ring = Across * Cell;

	private readonly BitmapSource _still;

	private readonly DrawingVisual _lens = new DrawingVisual();

	private readonly TranslateTransform _at = new TranslateTransform(-9999.0, -9999.0);

	private readonly ImageBrush _near;

	private (int X, int Y) _point = (-1, -1);

	internal Action<Color>? Chosen;

	internal bool Points => _point.X >= 0;

	internal ColourLens(BitmapSource still)
	{
		_still = still;
		_near = new ImageBrush(still) { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill };
		RenderOptions.SetBitmapScalingMode(_near, BitmapScalingMode.NearestNeighbor);
		RenderOptions.SetBitmapScalingMode(_lens, BitmapScalingMode.NearestNeighbor);
		RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
		_lens.Transform = _at;
		AddVisualChild(_lens);
	}

	protected override int VisualChildrenCount => 1;

	protected override Visual GetVisualChild(int index) => _lens;

	protected override void OnRender(DrawingContext dc) => dc.DrawImage(_still, new Rect(0.0, 0.0, ActualWidth, ActualHeight));

	internal Color Of(int x, int y)
	{
		byte[] p = new byte[4];
		_still.CopyPixels(new Int32Rect(Math.Clamp(x, 0, _still.PixelWidth - 1), Math.Clamp(y, 0, _still.PixelHeight - 1), 1, 1), p, 4, 0);
		return Color.FromRgb(p[2], p[1], p[0]);
	}

	protected override void OnMouseMove(MouseEventArgs e) => Show(e.GetPosition(this));

	protected override void OnMouseEnter(MouseEventArgs e) => Show(e.GetPosition(this));

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		_at.X = _at.Y = -9999.0;
		_point = (-1, -1);
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		e.Handled = true;
		Show(e.GetPosition(this));
		Choose();
	}

	internal void Choose()
	{
		if (_point.X >= 0)
		{
			Chosen?.Invoke(Of(_point.X, _point.Y));
		}
	}

	internal void Show(Point p)
	{
		double w = Math.Max(1.0, ActualWidth), h = Math.Max(1.0, ActualHeight);
		(int x, int y) = (Math.Clamp((int)(p.X / w * _still.PixelWidth), 0, _still.PixelWidth - 1), Math.Clamp((int)(p.Y / h * _still.PixelHeight), 0, _still.PixelHeight - 1));
		// the point itself is in the middle of the glass: the pointer is not drawn
		double foot = Ring / 2.0 + 44.0;
		_at.X = p.X;
		_at.Y = p.Y;
		bool below = p.Y + foot < h;
		if ((x, y) == _point)
		{
			return;
		}
		_point = (x, y);
		_near.Viewbox = new Rect(x - Across / 2, y - Across / 2, Across, Across);
		Color c = Of(x, y);
		using DrawingContext dc = _lens.RenderOpen();
		Point o = new Point(0.0, 0.0);
		double r = Ring / 2.0;
		for (int i = 4; i > 0; i--)
		{
			dc.DrawEllipse(Shade, null, new Point(0.0, 2.0), r + 4.0 + i * 1.6, r + 4.0 + i * 1.6);
		}
		dc.DrawEllipse(Brushes.Black, null, o, r + 4.0, r + 4.0);
		dc.DrawEllipse(_near, null, o, r, r);
		dc.PushClip(new EllipseGeometry(o, r, r));
		for (int i = 1; i < Across; i++)
		{
			dc.DrawRectangle(Thin, null, new Rect(-r + i * Cell - 0.5, -r, 1.0, Ring));
			dc.DrawRectangle(Thin, null, new Rect(-r, -r + i * Cell - 0.5, Ring, 1.0));
		}
		dc.Pop();
		dc.DrawEllipse(null, new Pen(WidgetTone.B(c), 5.0), o, r + 1.5, r + 1.5);
		dc.DrawEllipse(null, Edge, o, r + 4.5, r + 4.5);
		dc.DrawRectangle(null, new Pen(Brushes.Black, 3.0), new Rect(-Cell / 2.0 - 1.0, -Cell / 2.0 - 1.0, Cell + 2.0, Cell + 2.0));
		dc.DrawRectangle(null, new Pen(Brushes.White, 1.5), new Rect(-Cell / 2.0 - 1.0, -Cell / 2.0 - 1.0, Cell + 2.0, Cell + 2.0));
		FormattedText t = new FormattedText("#" + ColourView.Hex(c), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 13.0, Brushes.White, 1.25);
		double wide = t.Width + 42.0, top = below ? r + 14.0 : -r - 14.0 - 28.0;
		dc.DrawRoundedRectangle(Plate, Edge, new Rect(-wide / 2.0, top, wide, 28.0), 14.0, 14.0);
		dc.DrawEllipse(WidgetTone.B(c), Edge, new Point(-wide / 2.0 + 16.0, top + 14.0), 7.0, 7.0);
		dc.DrawText(t, new Point(-wide / 2.0 + 30.0, top + (28.0 - t.Height) / 2.0));
	}

	private static readonly Brush Shade = WidgetTone.B(Color.FromArgb(0x1E, 0, 0, 0)), Thin = WidgetTone.B(Color.FromArgb(0x24, 0x80, 0x80, 0x80)), Plate = WidgetTone.B(Color.FromRgb(0x24, 0x20, 0x1D));

	private static readonly Pen Edge = WidgetTone.Stroke(WidgetTone.B(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)), 1.0);
}
