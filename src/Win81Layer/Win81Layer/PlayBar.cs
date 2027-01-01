#nullable enable

using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Win81Layer;

// A line: where in the film one is, or how loud it is. It grows when the pointer touches it. On a Mac it has no knob.
internal sealed class PlaySlider : FrameworkElement
{
	private readonly PhotosGlass _g;

	private readonly Action<double, bool> _to;      // a place from 0 to 1; true while it is still being dragged

	private readonly Func<double, string>? _says;   // what the small label above the pointer says

	private readonly Brush _fill;

	private readonly Spring _thick = new Spring(0.0, 0.24, 1.0, 0.01);

	private double _at, _over = -1.0;

	private bool _drags;

	private Popup? _label;

	private TextBlock? _words;

	internal double Step = 0.02;

	internal PlaySlider(PhotosGlass g, string name, Action<double, bool> to, Func<double, string>? says = null)
	{
		(_g, _to, _says) = (g, to, says);
		_fill = g.Mac ? g.Ink : g.Accent;
		Height = 28.0;
		Focusable = false;
		WindowChrome.SetIsHitTestVisibleInChrome(this, true);
		AutomationProperties.SetName(this, name);
		IsEnabledChanged += delegate { InvalidateVisual(); };
		Unloaded += delegate { Label(null); };
		IsVisibleChanged += delegate
		{
			if (!IsVisible)
			{
				_thick.Jump(0.0);
				Label(null);
			}
		};
	}

	internal bool Drags => _drags;

	// (what comes from the player is not shown while the user holds the knob)
	internal double At
	{
		get => _at;
		set
		{
			value = Math.Clamp(double.IsFinite(value) ? value : 0.0, 0.0, 1.0);
			// (less than a quarter of a dot is not worth drawing; while it has no width yet everything counts)
			if (!_drags && value != _at && (ActualWidth <= 0.0 || Math.Abs(value - _at) * ActualWidth >= 0.25 || value is 0.0 or 1.0))
			{
				_at = value;
				InvalidateVisual();
			}
		}
	}

	private double Edge => _g.Mac ? 3.0 : 7.0;

	private double Long => Math.Max(1.0, ActualWidth - 2.0 * Edge);

	protected override void OnRender(DrawingContext dc)
	{
		(double thin, double more) = _g.Kind switch { StyleKind.Mac => (4.0, 4.0), StyleKind.Windows11 => (4.0, 2.0), StyleKind.Windows7 => (5.0, 2.0), _ => (4.0, 2.0) };
		double t = _thick.Value, high = thin + more * t, top = ActualHeight / 2.0 - high / 2.0, x = Edge + Long * _at, r = _g.Kind == StyleKind.Windows81 ? 0.0 : high / 2.0;
		if (_thick.Resting)
		{
			top = Math.Round(top);
		}
		Rect line = new Rect(Edge, top, Long, high);
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
		if (!IsEnabled)
		{
			dc.PushOpacity(0.5);
		}
		dc.PushClip(new RectangleGeometry(line, r, r));
		dc.DrawRectangle(_g.Track, null, line);
		if (_over >= 0.0 && !_drags && Edge + Long * _over > x)
		{
			dc.DrawRectangle(_g.Track, null, new Rect(x, top, Edge + Long * _over - x, high));
		}
		if (x > Edge)
		{
			dc.DrawRectangle(_fill, null, new Rect(Edge, top, x - Edge, high));
		}
		dc.Pop();
		if (IsEnabled && !_g.Mac)
		{
			double mid = top + high / 2.0;
			switch (_g.Kind)
			{
			case StyleKind.Windows81:
				dc.DrawRectangle(_g.Ink, null, new Rect(Math.Round(x - 4.0), Math.Round(mid - 8.0), 8.0, 16.0));
				break;
			case StyleKind.Windows11:
				dc.DrawEllipse(Brushes.White, _g.Dark ? null : Ring, new Point(x, mid), 8.0, 8.0);
				dc.DrawEllipse(_g.Accent, null, new Point(x, mid), 4.5 + 1.2 * t, 4.5 + 1.2 * t);
				break;
			default:
				dc.DrawEllipse(Brushes.White, _g.Edge, new Point(x, mid), 6.5, 6.5);
				dc.DrawEllipse(_g.Body, null, new Point(x, mid), 5.0, 5.0);
				break;
			}
		}
		if (!IsEnabled)
		{
			dc.Pop();
		}
	}

	private static readonly Pen Ring = FrozenPen();

	private static Pen FrozenPen()
	{
		Pen p = new Pen(PhotosGlass.Solid(Color.FromArgb(0x38, 0, 0, 0)), 1.0);
		p.Freeze();
		return p;
	}

	private double Place(MouseEventArgs e) => Math.Clamp((e.GetPosition(this).X - Edge) / Long, 0.0, 1.0);

	private void Thick(bool on)
	{
		_thick.Target = on && IsEnabled ? 1.0 : 0.0;
		if (!Motion.Enabled)
		{
			_thick.Jump(_thick.Target);
			InvalidateVisual();
			return;
		}
		Frames.Run(Moves);
	}

	private bool Moves(double dt)
	{
		bool more = _thick.Step(dt) && IsVisible;
		InvalidateVisual();
		return more;
	}

	protected override void OnMouseEnter(MouseEventArgs e)
	{
		base.OnMouseEnter(e);
		Thick(true);
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		base.OnMouseLeave(e);
		if (!_drags)
		{
			Left();
		}
	}

	private void Left()
	{
		_over = -1.0;
		Thick(false);
		Label(null);
		InvalidateVisual();
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		double p = Place(e);
		if (_drags && p != _at)
		{
			_at = p;
			_to(p, true);
		}
		if (p != _over)
		{
			_over = p;
			InvalidateVisual();
		}
		Label(p);
	}

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonDown(e);
		e.Handled = true;
		if (CaptureMouse())
		{
			_drags = true;
			_at = Place(e);
			InvalidateVisual();
			_to(_at, true);
		}
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonUp(e);
		if (_drags)
		{
			e.Handled = true;
			ReleaseMouseCapture();
		}
	}

	protected override void OnLostMouseCapture(MouseEventArgs e)
	{
		base.OnLostMouseCapture(e);
		if (_drags)
		{
			_drags = false;
			_to(_at, false);
			if (!IsMouseOver)
			{
				Left();
			}
		}
	}

	protected override void OnMouseWheel(MouseWheelEventArgs e)
	{
		base.OnMouseWheel(e);
		e.Handled = true;
		Set(_at + (e.Delta > 0 ? Step : -Step));
	}

	internal void Set(double to)
	{
		if (IsEnabled)
		{
			_at = Math.Clamp(to, 0.0, 1.0);
			InvalidateVisual();
			_to(_at, false);
		}
	}

	internal void QaTouch(double at)
	{
		_over = at;
		_thick.Jump(1.0);
		InvalidateVisual();
		Label(at);
	}

	internal UIElement? QaLabel => _label is { } l && (l.IsOpen || PlayPop.Qa) ? l.Child : null;

	private void Label(double? at)
	{
		if (_says == null || at == null || !IsEnabled)
		{
			if (_label != null)
			{
				_label.IsOpen = false;
			}
			return;
		}
		if (_label == null)
		{
			_words = PlayBar.Figures(_g, 12.5, _g.Ink);
			Border pill = _g.Pane(_words, new Thickness(10.0, 3.0, 10.0, 4.0), 13.0);
			_label = new Popup { PlacementTarget = this, Placement = PlacementMode.Relative, AllowsTransparency = true, IsHitTestVisible = false, Focusable = false, Child = pill };
		}
		_words!.Text = _says(at.Value);
		_label.Child.Measure(new Size(300.0, 100.0));
		(_label.HorizontalOffset, _label.VerticalOffset) = (Math.Round(Edge + Long * at.Value - _label.Child.DesiredSize.Width / 2.0), -_label.Child.DesiredSize.Height - 2.0);
		if (PlayPop.Qa)
		{
			PlayPop.QaLays(_label.Child);
			return;
		}
		_label.IsOpen = true;
	}

	protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

	private sealed class Peer : FrameworkElementAutomationPeer, IRangeValueProvider
	{
		private readonly PlaySlider _s;

		internal Peer(PlaySlider s) : base(s) => _s = s;

		protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

		public override object? GetPattern(PatternInterface p) => p == PatternInterface.RangeValue ? this : base.GetPattern(p);

		public bool IsReadOnly => !_s.IsEnabled;

		public double LargeChange => 10.0;

		public double SmallChange => 1.0;

		public double Maximum => 100.0;

		public double Minimum => 0.0;

		public double Value => _s._at * 100.0;

		public void SetValue(double value) => _s.Set(value / 100.0);
	}
}

// A small pane of glass above a button. It stays as long as the pointer is on one of the two.
internal sealed class PlayPop
{
	private readonly Popup _p;

	private readonly FrameworkElement _under;

	private readonly Border _pane;

	private readonly PhotosRise _rise;

	private readonly DispatcherTimer _off, _on;

	internal Action? Closed;

	internal bool Open => _p.IsOpen && _rise.There;

	internal FrameworkElement Pane => _pane;

	// In the tests nothing is opened: Windows moves every popup onto the nearest screen, which is the user's.
	internal static bool Qa;

	internal static void QaLays(UIElement e)
	{
		e.Measure(new Size(600.0, 200.0));
		e.Arrange(new Rect(e.DesiredSize));
	}

	// Where it stands, in the window of its button.
	internal Rect QaAt(Window w) => new Rect(_under.TranslatePoint(new Point(_p.HorizontalOffset, _p.VerticalOffset), w), _p.Child.DesiredSize);

	// byPointer: it comes when the pointer stays on the button for a moment
	internal PlayPop(PhotosGlass g, FrameworkElement under, UIElement inside, Thickness padding, bool byPointer)
	{
		_under = under;
		_pane = g.Pane(inside, padding, 20.0);
		_p = new Popup { PlacementTarget = under, Placement = PlacementMode.Relative, AllowsTransparency = true, Focusable = false, Child = new Grid { Children = { _pane } } };
		_rise = new PhotosRise(_pane, 0.0, 8.0, 0.24);
		_off = new DispatcherTimer(DispatcherPriority.Input, under.Dispatcher) { Interval = TimeSpan.FromMilliseconds(320.0) };
		_off.Tick += delegate
		{
			_off!.Stop();
			if (!_pane.IsMouseOver && !_under.IsMouseOver && !(Mouse.Captured is DependencyObject c && _pane.IsAncestorOf(c)))
			{
				Close();
			}
		};
		_on = new DispatcherTimer(DispatcherPriority.Input, under.Dispatcher) { Interval = TimeSpan.FromMilliseconds(140.0) };
		_on.Tick += delegate
		{
			_on!.Stop();
			if (_under.IsMouseOver)
			{
				Show();
			}
		};
		under.MouseEnter += delegate
		{
			_off.Stop();
			if (byPointer && !_p.IsOpen)
			{
				_on.Start();
			}
		};
		under.MouseLeave += delegate { Soon(); };
		_pane.MouseEnter += delegate { _off.Stop(); };
		_pane.MouseLeave += delegate { Soon(); };
		_pane.LostMouseCapture += delegate { Soon(); };
		under.IsVisibleChanged += delegate
		{
			if (!_under.IsVisible)
			{
				Off();
			}
		};
	}

	private void Soon()
	{
		_on.Stop();
		_off.Stop();
		if (_p.IsOpen)
		{
			_off.Start();
		}
	}

	internal void Show()
	{
		UIElement all = _p.Child;
		_pane.Visibility = Visibility.Visible;
		all.Measure(new Size(600.0, 200.0));
		double x = (_under.ActualWidth - all.DesiredSize.Width) / 2.0;
		if (Window.GetWindow(_under) is { } w && w.IsAncestorOf(_under))
		{
			// (not over the side of the window)
			double at = _under.TranslatePoint(default, w).X;
			x = Math.Max(12.0 - at, Math.Min(x, w.ActualWidth - 12.0 - all.DesiredSize.Width - at));
		}
		(_p.HorizontalOffset, _p.VerticalOffset) = (Math.Round(x), -all.DesiredSize.Height - 14.0);
		if (Qa)
		{
			QaLays(all);
		}
		else if (!_p.IsOpen)
		{
			_pane.Visibility = Visibility.Collapsed;
			_p.IsOpen = true;
		}
		_rise.Go(true);
	}

	internal void Close()
	{
		if (_p.IsOpen)
		{
			_rise.Go(false, Off);
		}
	}

	internal void Off()
	{
		_on.Stop();
		_off.Stop();
		if (_p.IsOpen)
		{
			_p.IsOpen = false;
			Closed?.Invoke();
		}
	}
}

// What one needs while something plays, in one line: a capsule of glass on a Mac, a pane in Windows 11, a flat bar in 8.1. Windows 7
// has the glass balls of its own player, with the time line above them. There is one in the window and one that floats over a film.
internal sealed class PlayBar : Grid
{
	internal static double HighOf(StyleKind k) => k == StyleKind.Windows7 ? 78.0 : 52.0;

	internal readonly PhotosKey Back, Play, On, Speed, Loud, Full;

	internal readonly PlaySlider Time, Volume;

	internal readonly TextBlock Now, Whole, Percent;

	internal readonly PlayPop Speeds, Louder;

	internal readonly PhotosChoice Rates;

	private readonly bool _seven, _solid;

	// Solid signs on a Mac and on the balls of Windows 7, fine ones in the other two.
	internal void Runs(bool plays) => Play.Turns(plays ? _solid ? 0xF8AE : 0xE769 : _solid ? 0xF5B0 : 0xE768);

	internal static TextBlock Figures(PhotosGlass g, double size, Brush ink)
	{
		TextBlock t = new TextBlock { FontFamily = g.Face.FontFamily, FontSize = size, Foreground = ink, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
		TextOptions.SetTextFormattingMode(t, TextFormattingMode.Display);
		Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
		return t;
	}

	internal PlayBar(PhotosGlass g, PlayWindow w, bool over, string[] rates)
	{
		(_seven, _solid) = (g.Kind == StyleKind.Windows7, g.Kind is StyleKind.Mac or StyleKind.Windows7);
		Height = HighOf(g.Kind);
		double key = g.Mac ? 36.0 : 34.0;
		Back = new PhotosKey(g, _solid ? 0xF8AC : 0xE892, "", "Previous (Page Up)", () => w.Go(-1, asked: true), _seven ? 30.0 : key) { Size = _seven ? 12.0 : 15.0, Ball = _seven };
		Play = new PhotosKey(g, _solid ? 0xF5B0 : 0xE768, "", "Play (Space)", w.PlayPause, _seven ? 44.0 : 40.0) { Size = _seven ? 17.0 : 20.0, Ball = _seven };
		On = new PhotosKey(g, _solid ? 0xF8AD : 0xE893, "", "Next (Page Down)", () => w.Go(1, asked: true), _seven ? 30.0 : key) { Size = _seven ? 12.0 : 15.0, Ball = _seven };
		Now = Figures(g, 12.5, g.Ink);
		Whole = Figures(g, 12.5, over ? g.Ink : g.Ink2);
		Whole.Opacity = over ? 0.8 : 1.0;   // (a film can be bright)
		Now.MinWidth = Whole.MinWidth = 42.0;
		Now.Text = Whole.Text = PlayFacts.Time(TimeSpan.Zero);
		AutomationProperties.SetName(Now, "Time");
		AutomationProperties.SetName(Whole, "Length");
		Time = new PlaySlider(g, "Place", w.Drag, w.Says) { ToolTip = null };
		Speed = new PhotosKey(g, 0, "1\u00d7", "Speed (+ and -)", null, 28.0) { Width = 46.0, Margin = new Thickness(0.0, 0.0, 4.0, 0.0) };
		Loud = new PhotosKey(g, 0xE767, "", "Sound off (M)", w.Mute, key) { Size = 16.0 };
		Volume = new PlaySlider(g, "Volume", (v, _) => w.SetVolume(v)) { Width = 130.0, Step = 0.05 };
		Percent = Figures(g, 12.5, g.Ink2);
		(Percent.Width, Percent.TextAlignment) = (40.0, TextAlignment.Right);
		Percent.Margin = new Thickness(0.0, 0.0, 0.0, 2.0);
		StackPanel loud = new StackPanel { Orientation = Orientation.Horizontal };
		loud.Children.Add(Volume);
		loud.Children.Add(Percent);
		Louder = new PlayPop(g, Loud, loud, new Thickness(10.0, 5.0, 12.0, 5.0), byPointer: true);
		Loud.MouseWheel += (_, e) =>
		{
			e.Handled = true;
			Volume.Set(Volume.At + (e.Delta > 0 ? 0.05 : -0.05));
		};
		Rates = new PhotosChoice(g, "Speed", rates, 2, w.RateOf);
		Speeds = new PlayPop(g, Speed, Rates, new Thickness(6.0), byPointer: false);
		Speed.Click += delegate
		{
			if (Speeds.Open)
			{
				Speeds.Close();
			}
			else
			{
				Louder.Off();
				Speeds.Show();
			}
		};
		Louder.Closed = Speeds.Closed = w.Woken;
		Full = new PhotosKey(g, over && w.QaFull ? 0xE73F : 0xE740, "", over && w.QaFull ? "Leave full screen (Esc)" : "Full screen (F)", w.Full, key);
		if (_seven)
		{
			RowDefinitions.Add(new RowDefinition { Height = new GridLength(26.0) });
			RowDefinitions.Add(new RowDefinition());
			DockPanel line = new DockPanel { Margin = new Thickness(8.0, 2.0, 8.0, 0.0) };
			DockPanel.SetDock(Whole, Dock.Right);
			line.Children.Add(Now);
			line.Children.Add(Whole);
			line.Children.Add(Time);
			Children.Add(line);
			StackPanel keys = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
			foreach (PhotosKey k in new[] { Back, Play, On })
			{
				k.Margin = new Thickness(4.0, 0.0, 4.0, 4.0);
				keys.Children.Add(k);
			}
			StackPanel rest = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0.0, 0.0, 8.0, 4.0) };
			rest.Children.Add(Speed);
			rest.Children.Add(Loud);
			rest.Children.Add(Full);
			SetRow(keys, 1);
			SetRow(rest, 1);
			Children.Add(keys);
			Children.Add(rest);
		}
		else
		{
			Now.Margin = new Thickness(6.0, 0.0, 6.0, 1.0);
			Whole.Margin = new Thickness(6.0, 0.0, 6.0, 1.0);
			UIElement[] all = { Back, Play, On, Now, Time, Whole, Speed, Loud, Full };
			for (int i = 0; i < all.Length; i++)
			{
				ColumnDefinitions.Add(new ColumnDefinition { Width = i == 4 ? new GridLength(1.0, GridUnitType.Star) : GridLength.Auto });
				SetColumn(all[i], i);
				Children.Add(all[i]);
			}
		}
		IsVisibleChanged += delegate
		{
			if (IsVisible)
			{
				w.Ticked();   // (it is not kept up to date while nobody sees it)
			}
		};
	}

	internal void Off()
	{
		Speeds.Off();
		Louder.Off();
	}

	internal bool Busy => Speeds.Open || Louder.Open || Time.Drags;

	// In a narrow window what matters least goes first.
	protected override Size MeasureOverride(Size room)
	{
		double w = room.Width;
		if (!_seven)
		{
			Speed.Visibility = w > 410.0 ? Visibility.Visible : Visibility.Collapsed;
			Whole.Visibility = w > 340.0 ? Visibility.Visible : Visibility.Collapsed;
		}
		else
		{
			Speed.Visibility = w > 400.0 ? Visibility.Visible : Visibility.Collapsed;
		}
		return base.MeasureOverride(room);
	}
}
