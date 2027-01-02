#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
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

namespace Win81Layer;

// One thing that was found.
internal sealed class QuickItem
{
	internal string Title = "", Detail = "", Glyph = "", Verb = "Open";

	internal string? Path;      // a file or a folder

	internal string? Run;       // a command of Windows, started by its name as Run does (Path is then its file)

	internal bool Folder;

	internal AppEntry? App;

	internal SystemHit? Setting;

	internal Action? Do;        // an answer or a search in the web
}

// The search of the launcher: a round glass button that opens into a field, and the field into a list. Everything in it moves
// on springs (Springs.cs), can be used from the first moment, and turns round wherever it is when it is closed half way.
internal sealed partial class QuickSearchWindow : Window
{
	private const double Wide = 640.0, FieldTall = 58.0, StripTall = 40.0, RowTall = 46.0, Pad = 10.0, Full = FieldTall + StripTall + Rows * RowTall + Pad;

	// room around it for its shadow and for a spring that passes its target
	private const double Side = 60.0, Head = 44.0, Below = 60.0;

	private const int Rows = 8, Most = 100;

	private static readonly string[] Kinds = { "All", "Apps", "Files", "Folders", "Settings" };

	private static readonly FontFamily Signs = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

	private readonly HubPalette _pal = HubPalette.Compute();

	private readonly Brush _accent, _soft, _lit;

	private readonly TextBox _box;

	private readonly TextBlock _cue, _ghost, _count, _none, _sign, _tell;

	private readonly Border _clear, _glow, _kindGlow;

	private readonly Canvas _root, _inside, _strip, _list;

	private readonly Border _thumb;

	private readonly SearchGlass _pane;

	private readonly Row[] _rows = new Row[Rows];

	private readonly TextBlock[] _kindWords = new TextBlock[Kinds.Length];

	private readonly double[] _kindAt = new double[Kinds.Length], _kindWide = new double[Kinds.Length];

	private List<QuickItem> _items = new List<QuickItem>();

	private int _top, _at, _kind;

	private long _found;

	private bool _moved, _menu, _leaving;

	private string _say = "";

	private Point _mouse = new Point(-1.0, -1.0);

	private CancellationTokenSource _stop = new CancellationTokenSource();

	private readonly Icons _icons;

	// ----- what moves

	private readonly Spring _w = new Spring(Wide, 0.24, 0.84), _h = new Spring(FieldTall, 0.26, 0.90), _grow = new Spring(1.0, 0.22, 0.86, 0.002);

	private readonly Spring _x = new Spring(0.0, 0.24, 0.92), _y = new Spring(0.0, 0.24, 0.92), _up = new Spring(0.0, 0.28, 0.94);

	private readonly Spring _glowY = new Spring(0.0, 0.20, 0.86), _segX = new Spring(0.0, 0.28, 0.82), _segW = new Spring(0.0, 0.28, 0.82);

	private readonly Spring _shake = new Spring(0.0, 0.15, 0.24), _slide = new Spring(0.0, 0.26, 0.90);

	private double _seen = 1.0, _since = 10.0, _busyFor = -1.0, _look, _turn;

	private readonly ScaleTransform _scale = new ScaleTransform(1.0, 1.0, Side + Wide * 0.5, Head + FieldTall * 0.5);

	private readonly TranslateTransform _aside = new TranslateTransform(), _fieldAt = new TranslateTransform(), _endAt = new TranslateTransform(), _signAt = new TranslateTransform(), _listAt = new TranslateTransform(), _glowAt = new TranslateTransform(), _segAt = new TranslateTransform();

	private readonly RectangleGeometry _clip = new RectangleGeometry();

	private (int X, int Y) _home;

	private double _k = 1.0;

	private nint _before;

	internal QuickSearchWindow()
	{
		_wears = Wears(_pal);
		Title = "Quick Search";
		WindowStyle = WindowStyle.None;
		ResizeMode = ResizeMode.NoResize;
		AllowsTransparency = true;
		Background = Brushes.Transparent;
		ShowInTaskbar = false;
		Topmost = true;
		UseLayoutRounding = true;
		WindowStartupLocation = WindowStartupLocation.Manual;
		Width = Wide + 2.0 * Side;
		Height = Head + Full + Below;
		FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		Foreground = _pal.Ink;
		_accent = _pal.SelectedBar ?? _pal.ToggleOn;
		bool dark = _pal.Page is not SolidColorBrush { Color: Color page } || WindowGlass.IsDark(page);
		_soft = _pal.HighContrast ? _pal.Card : dark ? Look.Lift1 : Faint(0x0E);
		_lit = _pal.HighContrast ? _pal.RowHover : dark ? Look.Lift3 : Faint(0x18);
		_icons = new Icons(Dispatcher);
		_pane = new SearchGlass { Body = _pal.Page, Dark = dark, Radius = Look.Premium ? 29.0 : 0.0, IsHitTestVisible = false };

		_box = new TextBox { Width = Wide - 62.0 - 52.0, Height = FieldTall, Background = Brushes.Transparent, BorderThickness = default, Foreground = _pal.Ink, CaretBrush = _accent, SelectionBrush = _accent, FontSize = 20.0, VerticalContentAlignment = VerticalAlignment.Center, Padding = default, FocusVisualStyle = null, MaxLength = 300, Template = Plain() };
		AutomationProperties.SetName(_box, "Search");
		TextBlock Line(string text) => new TextBlock { Text = text, Width = Wide - 64.0 - 52.0, FontSize = 20.0, Foreground = _pal.Ink2, IsHitTestVisible = false, TextTrimming = TextTrimming.CharacterEllipsis };
		_cue = Line("Search apps, files and settings");
		_ghost = Line("");
		_sign = new TextBlock { Text = "\uE721", FontFamily = Signs, FontSize = 18.0, Foreground = _pal.Ink2, Width = FieldTall, TextAlignment = TextAlignment.Center, IsHitTestVisible = false, RenderTransform = _signAt };
		_clear = new Border { Width = 22.0, Height = 22.0, CornerRadius = new CornerRadius(11.0), Background = _lit, Cursor = Cursors.Hand, ToolTip = "Clear", Opacity = 0.0, IsHitTestVisible = false, RenderTransformOrigin = new Point(0.5, 0.5), Child = new TextBlock { Text = "\uE711", FontFamily = Signs, FontSize = 9.0, Foreground = _pal.Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
		_clear.RenderTransform = new TransformGroup { Children = { new ScaleTransform(0.5, 0.5), _endAt } };
		_clear.MouseLeftButtonUp += delegate { _box.Clear(); _box.Focus(); };
		Canvas words = new Canvas { RenderTransform = _fieldAt };
		Put(words, _cue, 64.0, Middle(_cue));
		Put(words, _ghost, 64.0, Middle(_cue));
		Put(words, _box, 62.0, -1.0);
		Put(words, _sign, 0.0, Middle(_sign));

		// the kinds: one track with a lighter piece of glass that slides to the one chosen
		_strip = new Canvas();
		Border track = new Border { Height = 28.0, CornerRadius = Look.Round(14.0), Background = _soft };
		_kindGlow = new Border { Height = 24.0, CornerRadius = Look.Round(12.0), Background = _lit, BorderBrush = Look.Premium && dark ? Look.RimSoft : null, BorderThickness = new Thickness(Look.Premium && dark ? 1.0 : 0.0), RenderTransform = _segAt };
		Put(_strip, track, 16.0, 1.0);
		Put(_strip, _kindGlow, 0.0, 3.0);
		double next = 18.0;
		for (int i = 0; i < Kinds.Length; i++)
		{
			int kind = i;
			TextBlock t = _kindWords[i] = new TextBlock { Text = Kinds[i], FontSize = 12.0, TextAlignment = TextAlignment.Center, IsHitTestVisible = false };
			t.Measure(new Size(200.0, 40.0));
			_kindAt[i] = next;
			_kindWide[i] = Math.Ceiling(t.DesiredSize.Width) + 24.0;
			t.Width = _kindWide[i];
			Border hit = new Border { Width = _kindWide[i], Height = 28.0, Background = Brushes.Transparent, Cursor = Cursors.Hand };
			AutomationProperties.SetName(hit, Kinds[i]);
			hit.MouseLeftButtonDown += (_, e) => { NextKind(kind - _kind); e.Handled = true; };
			Put(_strip, hit, next, 1.0);
			Put(_strip, t, next, 15.0 - Math.Round(t.DesiredSize.Height * 0.5) - 0.5);
			next += _kindWide[i];
		}
		track.Width = next + 2.0 - 16.0;
		_count = new TextBlock { FontSize = 12.0, Foreground = _pal.Ink2, Width = 260.0, TextAlignment = TextAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false };
		Put(_strip, _count, Wide - 20.0 - 260.0, 6.0);

		_list = new Canvas { Width = Wide, Height = Rows * RowTall, Background = Brushes.Transparent, RenderTransform = _listAt };
		_tell = new TextBlock { FontSize = 11.5, Foreground = _pal.Ink2, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0.0, 0.0, 14.0, 1.0) };
		_glow = new Border { Width = Wide - 20.0, Height = RowTall - 2.0, CornerRadius = Look.Round(13.0), Background = _lit, BorderBrush = _kindGlow.BorderBrush, BorderThickness = _kindGlow.BorderThickness, Child = _tell, IsHitTestVisible = false, RenderTransform = _glowAt };
		Put(_list, _glow, 10.0, 1.0);
		for (int i = 0; i < Rows; i++)
		{
			_rows[i] = new Row(this) { Width = Wide - 20.0, Height = RowTall - 2.0 };
			Put(_list, _rows[i], 10.0, i * RowTall + 1.0);
		}
		_none = new TextBlock { Text = "Nothing found", FontSize = 13.5, Foreground = _pal.Ink2, Width = Wide, TextAlignment = TextAlignment.Center, Visibility = Visibility.Collapsed };
		Put(_list, _none, 0.0, 12.0);
		_thumb = new Border { Width = 3.0, CornerRadius = new CornerRadius(1.5), Background = _pal.ScrollThumb, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
		Put(_list, _thumb, Wide - 6.0, 0.0);

		_inside = new Canvas { Width = Wide, Height = Full, Background = Brushes.Transparent, Clip = _clip };
		Put(_inside, words, 0.0, 0.0);
		Put(_inside, _clear, Wide - 18.0 - 22.0, (FieldTall - 22.0) * 0.5);
		Put(_inside, _strip, 0.0, FieldTall);
		Put(_inside, _list, 0.0, FieldTall + StripTall);
		_root = new Canvas { Width = Width, Height = Height, RenderTransform = new TransformGroup { Children = { _scale, _aside } } };
		_pane.Width = Width;
		_pane.Height = Height;
		_root.Children.Add(_pane);
		Put(_root, _inside, Side, Head);
		Content = _root;
		_segX.Jump(_kindAt[0]);
		_segW.Jump(_kindWide[0]);
		SetKind(0);
		Paint();

		_box.TextChanged += delegate
		{
			bool any = _box.Text.Length > 0;
			_cue.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
			ShowClear(any);
			_moved = false;
			Ghost();
			Refresh();
		};
		_box.SelectionChanged += delegate { Ghost(); };
		PreviewKeyDown += OnKey;
		PreviewKeyUp += delegate { Tell(); };
		_list.MouseWheel += (_, e) => Scroll(-Math.Sign(e.Delta) * 3);
		Deactivated += delegate
		{
			if (!_menu)
			{
				Leave();
			}
		};
		SourceInitialized += delegate
		{
			nint h = new WindowInteropHelper(this).Handle;
			SetWindowLongPtrW(h, -20, GetWindowLongPtrW(h, -20) | 0x80);   // (not among the windows of Alt+Tab)
		};

		static void Put(Canvas on, FrameworkElement what, double x, double y)
		{
			Canvas.SetLeft(what, x);
			Canvas.SetTop(what, y);
			on.Children.Add(what);
		}

		static double Middle(TextBlock t)
		{
			t.Measure(new Size(2000.0, 200.0));
			return Math.Round((FieldTall - t.DesiredSize.Height) * 0.5) - (t.FontFamily == Signs ? 0.0 : 1.0);
		}
	}

	private static Brush Faint(byte much)
	{
		SolidColorBrush b = new SolidColorBrush(Color.FromArgb(much, 0x00, 0x00, 0x00));
		b.Freeze();
		return b;
	}

	private static ControlTemplate Plain()
	{
		FrameworkElementFactory host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
		host.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
		return new ControlTemplate(typeof(TextBox)) { VisualTree = host };
	}

	// ----- coming and going

	internal bool Leaving => _leaving;

	// The colours it was made with: with others it is made anew.
	internal bool Fits => _wears == Wears(HubPalette.Compute());

	private readonly string _wears;

	private static string Wears(HubPalette p) => $"{Look.Premium}{p.HighContrast}{p.Rest}{p.Dark}{p.PageColor}{p.InkColor}{p.Ink2Color}{p.ToggleOnColor}{p.SelectedBar}";

	// from: the middle of what was clicked to open it (device pixels): it comes out of that.
	internal void Come(string? text, Point? from = null)
	{
		if (!IsVisible)
		{
			_before = GetForegroundWindow();
			System.Drawing.Rectangle screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).Bounds;
			nint h = new WindowInteropHelper(this).EnsureHandle();
			double s = MonitorDpi.ScaleFor(screen);
			_k = s <= 0.0 ? 1.0 : s;
			_home = HomeOn(screen);
			Enter(from);
			SetWindowPos(h, IntPtr.Zero, _home.X + (int)(_x.Value * _k), _home.Y + (int)(_y.Value * _k), 0, 0, 0x0015);   // (its size stays)
			Through(h, false);
			Show();
		}
		else if (_leaving)
		{
			_leaving = false;
			Through(new WindowInteropHelper(this).Handle, false);
			_box.Text = "";
			_up.Target = 0.0;
			Aim(Wide, FieldTall, 1.0);
		}
		WindowUtil.ForceForeground(this);
		_box.Focus();
		Keyboard.Focus(_box);
		if (text != null)
		{
			_box.Text = text;
		}
		_box.SelectAll();
		SystemSearchIndex.Ensure(synchronous: false, Dispatcher, delegate { if (IsVisible && !_leaving) { Refresh(); } });
	}

	// In the middle of the screen: the field while it is alone, and the whole pane once there are results (_up takes it there).
	private const double Rise = (Full - FieldTall) * 0.5;

	private (int X, int Y) HomeOn(System.Drawing.Rectangle screen) => (screen.Left + (int)((screen.Width - Width * _k) * 0.5), screen.Top + (int)Math.Round((screen.Height - FieldTall * _k) * 0.5 - Head * _k));

	// How it starts out: narrower, a little smaller, and a step towards the sign that was clicked.
	private void Enter(Point? from)
	{
		_leaving = false;
		_box.Text = "";
		_mouse = new Point(-1.0, -1.0);
		SetKind(0);
		_segX.Jump(_kindAt[0]);
		_segW.Jump(_kindWide[0]);
		_shake.Jump(0.0);
		_slide.Jump(0.0);
		_h.Jump(FieldTall);
		_pane.Take(new System.Drawing.Rectangle(_home.X + (int)Math.Round(Side * _k), _home.Y + (int)Math.Round((Head - Rise) * _k), (int)Math.Round(Wide * _k), (int)Math.Round((Full + Rise) * _k)), _pal.Page, _k);
		_x.Jump(0.0);
		_y.Jump(0.0);
		_up.Jump(0.0);
		Named();
		if (!Motion.AllowScale)
		{
			_w.Jump(Wide);
			_grow.Jump(1.0);
			_seen = Motion.Enabled ? 0.0 : 1.0;
		}
		else
		{
			_w.Jump(Wide * 0.62);
			_w.Target = Wide;
			_grow.Jump(0.92);
			_grow.Target = 1.0;
			_seen = 0.0;
			if (from is Point p)
			{
				Vector way = new Vector((p.X - _home.X) / _k - (Side + Wide * 0.5), (p.Y - _home.Y) / _k - (Head + FieldTall * 0.5));
				if (way.Length > 1.0)
				{
					way *= Math.Min(1.0, 48.0 / way.Length);
					(_x.Value, _y.Value) = (way.X, way.Y);
				}
			}
		}
		Paint();
		Move();
	}

	internal void Leave(bool toOpen = false)
	{
		if (_leaving || !IsVisible)
		{
			return;
		}
		_leaving = true;
		_stop.Cancel();
		_busyFor = -1.0;
		QuickSearch.Left();
		if (!Look.Premium || !(Motion.AllowScale || Motion.Still && Motion.Enabled))
		{
			Gone();
			return;
		}
		nint h = new WindowInteropHelper(this).Handle;
		Through(h, true);
		if (!toOpen && _before != 0 && GetForegroundWindow() == h)
		{
			SetForegroundWindow(_before);   // the keys go where they went before, at once
		}
		if (Motion.Still)
		{
			Move();   // (it only fades then)
			return;
		}
		Aim(FieldTall, FieldTall, 0.6);
	}

	// The new design of the macOS style has names for its springs: a button that grows for this field, and one for all that goes. (In
	// the others each has its own numbers, also after the style was changed: this window stays for the next time.)
	private void Named()
	{
		MacSprings s = MacSprings.Of27;
		(MacSpring wide, MacSpring high) = _leaving ? (s.Leave, s.Leave) : (s.GrowWide, s.GrowHigh);
		_w.Go(_w.Target, wide);
		_grow.Go(_grow.Target, wide);
		_x.Go(_x.Target, wide);
		_y.Go(_y.Target, wide);
		_h.Go(_h.Target, high);
		_up.Go(_up.Target, high);
		_segX.Go(_segX.Target, s.Control);
		_segW.Go(_segW.Target, s.Control);
		_slide.Go(_slide.Target, s.Move);
		_shake.Go(_shake.Target, s.Refuse);
	}

	private void Gone()
	{
		if (IsVisible)
		{
			Hide();
		}
		_box.Text = "";
		_items.Clear();
		_icons.Forget();
		_pane.Glass = null;
	}

	// While it goes, the mouse reaches what is behind it.
	private static void Through(nint h, bool on) => SetWindowLongPtrW(h, -20, on ? GetWindowLongPtrW(h, -20) | 0x20 : GetWindowLongPtrW(h, -20) & ~(nint)0x20);

	private void Aim(double w, double h, double grow)
	{
		(_w.Target, _h.Target, _grow.Target) = (w, h, grow);
		Named();
		if (!Motion.AllowScale)
		{
			_w.Jump(w);
			_h.Jump(h);
			_grow.Jump(grow);
			Paint();
		}
		Move();
	}

	internal static bool QaStill;

	private void Move()
	{
		if (!QaStill)
		{
			Frames.Run(Step);
		}
	}

	private bool Step(double seconds)
	{
		bool named = MacTokens.NewNow;
		double dt = named ? seconds : seconds / Math.Max(0.06, Motion.Factor);
		bool more = false;
		if (_leaving && !named)
		{
			dt *= 1.5;   // going is shorter than coming
		}
		_seen = Math.Clamp(_seen + (named ? (_leaving ? -dt / MacTokens.Now.Springs.FadeOut : dt / MacTokens.Now.Springs.FadeIn) / Spring.Pace : _leaving ? -dt / 0.16 : dt / 0.07), 0.0, 1.0);
		more |= _seen is > 0.0 and < 1.0;
		more |= _x.Step(dt) | _y.Step(dt) | _up.Step(dt);
		more |= _w.Step(dt) | _h.Step(dt) | _grow.Step(dt) | _glowY.Step(dt) | _segX.Step(dt) | _segW.Step(dt) | _shake.Step(dt) | _slide.Step(dt);
		if (_since < 0.2)
		{
			_since += dt;
			more = true;
		}
		// the glass looks around while names are still being looked for
		bool busy = !_leaving && (_busyFor >= 0.0 || _say.Length > 0);
		if (_busyFor >= 0.0)
		{
			_busyFor += seconds;
		}
		_look = Math.Clamp(_look + (busy && (_busyFor > 0.15 || _say.Length > 0) ? dt / 0.2 : -dt / 0.2), 0.0, 1.0);
		_turn = _look > 0.0 ? _turn + dt * 2.0 * Math.PI / 0.95 : 0.0;
		more |= busy || _look > 0.0;
		Paint();
		if (_leaving && _seen <= 0.0)
		{
			Gone();
			return false;
		}
		return more;
	}

	private int _atX = int.MinValue, _atY;

	private void Paint()
	{
		double w = Math.Max(FieldTall * 0.6, _w.Value), h = Math.Max(FieldTall * 0.6, _h.Value), left = (Wide - w) * 0.5;
		int x = _home.X + (int)Math.Round(_x.Value * _k), y = _home.Y + (int)Math.Round((_y.Value + _up.Value) * _k);
		_pane.GlassAt = new Rect(Side, Head - Rise - _up.Target, Wide, Full + Rise);   // (as it lies where the pane is going)
		_pane.Draw(new Rect(Side + left, Head, w, h), _k, _grow.Value == 1.0);
		// (the new design of the macOS style unfolds over what is there already: then only what lies at the foot is cut, each thing by itself.
		// One cut over all of it, moved in every picture, had every row and the glass under it drawn again each time.)
		bool named = MacTokens.NewNow, settled = _w.Resting && w == Wide && (!QaWhole || _h.Resting), foot = named && settled && !_h.Resting;
		double end = named ? (Math.Round(h * _k) - 2.0 * Math.Max(1.0, Math.Floor(_k + 0.25))) / _k : h;   // (what is in it ends before the two lines of its rim)
		if (settled != (_inside.Clip == null))
		{
			_inside.Clip = settled ? null : _clip;
		}
		if (!settled)
		{
			_clip.Rect = new Rect(left, 0.0, w, end);
			_clip.RadiusX = _clip.RadiusY = Math.Min(_pane.Radius, Math.Min(w, end) * 0.5);
		}
		_fieldAt.X = left;
		_endAt.X = -left;
		double open = Math.Clamp((w - FieldTall) / (Wide - FieldTall) * 1.7 - 0.6, 0.0, 1.0);
		_box.Opacity = _ghost.Opacity = open;
		_cue.Opacity = open * 0.85;
		_scale.ScaleX = _scale.ScaleY = _grow.Value;
		_aside.X = _shake.Value;
		_root.Opacity = _seen;
		(_signAt.X, _signAt.Y) = (Math.Cos(_turn) * 2.4 * _look, Math.Sin(_turn) * 2.4 * _look);

		// (the new design of the macOS style: the results are all there at once, and the pane unfolds over them)
		double below = named ? h > FieldTall + 0.5 ? 1.0 : 0.0 : Math.Clamp((h - FieldTall - 24.0) / 16.0, 0.0, 1.0);
		_strip.Opacity = below;
		_strip.Visibility = _list.Visibility = below > 0.0 ? Visibility.Visible : Visibility.Hidden;
		_segAt.X = _segX.Value;
		_kindGlow.Width = Math.Max(4.0, _segW.Value);
		_glowAt.Y = _glowY.Value;
		_listAt.X = _slide.Value;
		double seen = below * (1.0 - Math.Min(0.6, Math.Abs(_slide.Value) / 40.0));   // (each row by itself: one veil over all of them costs far more)
		for (int i = 0; i < Rows; i++)
		{
			// each comes as the pane reaches it
			double p = named ? !foot || ListTop + i * RowTall < end ? 1.0 : 0.0 : Math.Clamp((h - FieldTall - StripTall - (i + 1) * RowTall + 14.0) / 22.0, 0.0, 1.0), rest = (1.0 - p) * (1.0 - p);
			_rows[i].Come((1.0 - rest) * seen, named ? 0.0 : rest * 8.0);
			Cut(_rows[i], 10.0 + _slide.Value, ListTop + i * RowTall + 1.0, RowTall - 2.0, foot && p > 0.0, end);
		}
		Cut(_strip, 0.0, FieldTall, StripTall, foot, end);
		Cut(_glow, 10.0 + _slide.Value, ListTop + _glowY.Value + 1.0, RowTall - 2.0, foot, end);
		Cut(_none, _slide.Value, ListTop + 12.0, 24.0, foot, end);
		_glow.Opacity = named ? 1.0 : Math.Min(Math.Clamp(_since / 0.12, 0.0, 1.0), Math.Clamp((h - FieldTall - StripTall - _glowY.Value - 32.0) / 22.0, 0.0, 1.0));
		_thumb.Opacity = Math.Abs(_h.Value - _h.Target) < 4.0 ? 1.0 : 0.0;

		if (IsVisible && (x != _atX || y != _atY))
		{
			SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, x, y, 0, 0, 0x0015);
		}
		(_atX, _atY) = (x, y);
	}

	private const double ListTop = FieldTall + StripTall;

	// Something in the pane, (x, y) in from its corner and so tall, ends where the inside of the pane does, which is h tall just now.
	private void Cut(FrameworkElement of, double x, double y, double tall, bool on, double h)
	{
		double r = Math.Min(_pane.Radius, h * 0.5);
		if (!on || y + tall <= h - r)   // (above the round corners)
		{
			if (of.Clip != null)
			{
				of.Clip = null;
			}
			return;
		}
		if (of.Clip is not RectangleGeometry { IsFrozen: false } g)
		{
			of.Clip = g = new RectangleGeometry();
		}
		g.Rect = new Rect(-x, -y, Wide, h);
		g.RadiusX = g.RadiusY = r;
	}

	private void ShowClear(bool on)
	{
		if (_clear.IsHitTestVisible == on)
		{
			return;
		}
		_clear.IsHitTestVisible = on;
		if (MacTokens.NewNow)
		{
			Springs.Fade(_clear, on ? 1.0 : 0.0);
			return;
		}
		Duration d = new Duration(TimeSpan.FromMilliseconds(Motion.Enabled ? 140.0 * Motion.Factor : 1.0));
		ScaleTransform s = (ScaleTransform)((TransformGroup)_clear.RenderTransform).Children[0];
		(s.CenterX, s.CenterY) = (0.0, 0.0);
		_clear.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1.0 : 0.0, d));
		DoubleAnimation grow = new DoubleAnimation(on ? 1.0 : 0.5, d) { EasingFunction = Motion.Decelerate };
		s.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
		s.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
	}

	internal void Say(string what)
	{
		_say = what;
		Foot();
		Move();
	}

	internal void NamesCame()
	{
		if (IsVisible && !_leaving && _box.Text.Trim().Length > 1)
		{
			Refresh();
		}
	}

	private void SetKind(int kind)
	{
		_kind = kind;
		for (int i = 0; i < Kinds.Length; i++)
		{
			_kindWords[i].Foreground = i == kind ? _pal.Ink : _pal.Ink2;
		}
		(_segX.Target, _segW.Target) = (_kindAt[kind], _kindWide[kind]);
		if (!Motion.AllowScale)
		{
			_segX.Jump(_segX.Target);
			_segW.Jump(_segW.Target);
		}
	}

	private void NextKind(int by)
	{
		if (by == 0)
		{
			return;
		}
		int to = ((_kind + by) % Kinds.Length + Kinds.Length) % Kinds.Length;
		if (Motion.AllowScale)
		{
			_slide.Value = to > _kind ? 26.0 : -26.0;   // the list comes from the side the choice went to
		}
		SetKind(to);
		_moved = false;
		Refresh();
		Move();
	}

	private bool Unfolded => _h.Target > FieldTall + 1.0;

	// rows: -1 the field alone, 0 the field and the kinds
	private void Fold(int rows)
	{
		double tall = rows < 0 ? FieldTall : FieldTall + StripTall + rows * RowTall + (rows > 0 ? Pad : 2.0);
		if (tall == _h.Target)
		{
			return;
		}
		if (rows >= 0 && !Unfolded)
		{
			_since = Motion.AllowScale ? 0.0 : 10.0;
			_glowY.Jump(_glowY.Target);
		}
		_up.Target = rows < 0 ? 0.0 : -Rise;
		if (!Motion.AllowScale)
		{
			_up.Jump(_up.Target);
		}
		Aim(Wide, tall, 1.0);
	}

	// ----- finding

	private async void Refresh()
	{
		_stop.Cancel();
		CancellationTokenSource stop = _stop = new CancellationTokenSource();
		string text = _box.Text.Trim();
		if (text.Length == 0)
		{
			_items = new List<QuickItem>();
			_found = 0;
			_shown = "";
			_busyFor = -1.0;
			_wait = null;
			Fold(_kind == 0 ? -1 : 0);
			if (_kind != 0)
			{
				Draw();
				_none.Visibility = Visibility.Collapsed;
			}
			Ghost();
			Foot();
			return;
		}
		int kind = _kind;
		(List<QuickItem> before, List<QuickItem> after) = Quick(text);
		bool? folders = kind == 2 ? false : kind == 3 ? true : null;
		Task<FileNames.Found?> files = kind is 1 or 4 ? Task.FromResult<FileNames.Found?>(null) : Task.Run(() => QuickSearch.Find(text, folders, Most, stop.Token));
		Task<List<(SystemHit Hit, int Match)>> settings = kind is 0 or 4 && SystemSearchIndex.Current is SystemSearchIndex index
			? Task.Run(() => Ranked(index, text, kind))
			: Task.FromResult(new List<(SystemHit, int)>());
		// (both are there within a few ms: one picture with everything, not one after the other)
		Task all = Task.WhenAll(files, settings);
		await Task.WhenAny(all, Task.Delay(40));
		if (stop.IsCancellationRequested)
		{
			return;
		}
		if (!all.IsCompleted)
		{
			Put(whole: false);
			_busyFor = 0.0;
			Move();
			try { await all; } catch { }
			if (stop.IsCancellationRequested)
			{
				return;
			}
		}
		_busyFor = -1.0;
		Put(whole: true);
		void Put(bool whole)
		{
			(List<QuickItem> first, List<QuickItem> last) = (new List<QuickItem>(before), new List<QuickItem>(after));
			if (settings.IsCompletedSuccessfully)
			{
				Settings(settings.Result, kind, first, last);
			}
			Show(first, files.IsCompletedSuccessfully ? files.Result : null, last, text, whole);
		}
	}

	// Windows' own settings and the launcher's, the better name first and the launcher's first of two that fit as well.
	internal static List<(SystemHit Hit, int Match)> Ranked(SystemSearchIndex index, string text, int kind)
	{
		SearchQuery query = SearchQuery.Build(text, index.UiGreek);
		IEnumerable<(SystemHit Hit, int Match)> windows = index.Rank(query).OrderByDescending(h => h.Match + h.Hit.Prior).Take(kind == 4 ? 60 : 12);
		return HubCatalog.Find(query, PcSettingsWindow.LastCaps, kind == 4 ? 30 : 3).Concat(windows).OrderByDescending(h => h.Match / 10).ToList();
	}

	// Those that fit well come before the files, the others after the first of them.
	private static void Settings(List<(SystemHit Hit, int Match)> found, int kind, List<QuickItem> before, List<QuickItem> after)
	{
		int left = kind == 4 ? 60 : 4;
		HashSet<string> had = new HashSet<string>(before.Concat(after).Select(i => i.Title), StringComparer.CurrentCultureIgnoreCase);
		foreach ((SystemHit hit, int match) in found)
		{
			if (left == 0)
			{
				break;
			}
			if (had.Add(hit.Name))
			{
				left--;
				(match >= SystemSearchIndex.PrefixFloor || kind == 4 ? before : after).Add(new QuickItem { Title = hit.Name, Detail = string.IsNullOrEmpty(hit.Detail) ? Where(hit) : Where(hit) + "  \u00B7  " + hit.Detail, Setting = hit, Glyph = hit.Group == SearchGroup.Programs ? "\uE756" : "\uE713" });
			}
		}
	}

	// What can be said at once: an answer and programs.
	private (List<QuickItem> Before, List<QuickItem> After) Quick(string text)
	{
		List<QuickItem> before = new List<QuickItem>(), after = new List<QuickItem>();
		if (_kind == 0 && Answer(text) is EntityCard card)
		{
			before.Add(new QuickItem { Title = card.Name, Detail = card.TypeLabel, Verb = "Copy", Glyph = "\uE8EF", Do = () => { try { Clipboard.SetText(card.Name); } catch (ExternalException) { } } });
		}
		if (_kind is 0 or 1 && QuickSearch.Apps != null)
		{
			foreach (AppEntry a in QuickSearch.Apps(text, _kind == 1 ? 40 : 6))
			{
				(SearchScore.Name(a.Name, text.ToLowerInvariant()) >= SearchScore.WordStart || _kind == 1 ? before : after).Add(new QuickItem { Title = a.Name, Detail = "Application", App = a });
			}
		}
		if (_kind is 0 or 1 or 4 && RunKnown.Command(text) is (string run, string file, string name))
		{
			// the command itself, before any file that happens to have its name; only a program with exactly this name is before it
			QuickItem? app = before.Concat(after).FirstOrDefault(i => i.App != null && i.Title.Equals(name, StringComparison.OrdinalIgnoreCase));
			if (app != null)
			{
				before.Remove(app);
				after.Remove(app);
			}
			int at = before.FindLastIndex(i => i.App != null && i.Title.Equals(text.Trim(), StringComparison.OrdinalIgnoreCase)) + 1;
			before.Insert(at, app ?? new QuickItem { Title = name, Detail = System.IO.Path.GetFileName(file), Path = file, Run = run });
		}
		if (_kind is 0 or 4)
		{
			foreach ((string title, string detail, char glyph, Action act) in ModeMenu.Find(text))
			{
				before.Add(new QuickItem { Title = title, Detail = detail, Glyph = glyph.ToString(), Verb = title.StartsWith("Start", StringComparison.Ordinal) ? "Start" : "Do", Do = act });
			}
		}
		return (before, after);
	}

	private static string Where(SystemHit h) => h.Target.StartsWith(HubCatalog.Link, StringComparison.Ordinal) ? HubCatalog.PageOf(h) : h.Group switch { SearchGroup.Programs => "Tool", SearchGroup.ControlPanel => "Control Panel", _ => "Settings" };

	private static EntityCard? Answer(string text)
	{
		try { return CalcEngine.TryBuild(text) ?? (text.Contains(' ') ? UnitConvert.TryBuild(text) ?? BaseEngine.TryBuild(text) ?? (text.StartsWith("day", StringComparison.OrdinalIgnoreCase) ? DateEngine.TryBuild(text) : null) : null); }
		catch { return null; }
	}

	// whole: everything that was asked has answered. Until then Enter waits when only "search the web" and the like are there:
	// the file with that name comes a moment later.
	private void Show(List<QuickItem> before, FileNames.Found? files, List<QuickItem> after, string text, bool whole = true)
	{
		QuickItem? held = _moved && _at < _items.Count ? _items[_at] : null;
		List<QuickItem> list = new List<QuickItem>(before);
		List<QuickItem> named = files == null ? new List<QuickItem>() : files.Hits.Where(h => !before.Any(b => string.Equals(b.Path, h.Path, StringComparison.OrdinalIgnoreCase))).Select(h => new QuickItem { Title = h.Name, Detail = System.IO.Path.GetDirectoryName(h.Path) ?? h.Path, Path = h.Path, Folder = h.Folder }).ToList();
		list.AddRange(named.Take(3));
		list.AddRange(after);
		list.AddRange(named.Skip(3));
		if (_kind is 0 or 2 or 3 && (QuickSearch.NoNames || !SettingsStore.FastSnapshot.SearchFileNames))
		{
			list.Add(new QuickItem { Title = "Look for files named \u201C" + text + "\u201D", Detail = "Windows Search", Verb = "Look", Glyph = "\uE8B7", Do = () => CharmListPane.Launch("search-ms:query=" + Uri.EscapeDataString(text)) });
		}
		if (_kind == 0)
		{
			list.Add(new QuickItem { Title = "Search the web for \u201C" + text + "\u201D", Detail = SettingsStore.FastSnapshot.PlaceSearchEngine, Verb = "Search", Glyph = "\uE774", Do = () => WebOpen.Url(PlaceSearchService.BuildWebSearchUrl(text, SettingsStore.FastSnapshot.PlaceSearchEngine)) });
		}
		if (files != null && files.Count > files.Hits.Count)
		{
			list.Add(new QuickItem { Title = "All results in Find files", Detail = files.Count.ToString("N0") + " by this name, with size and date", Verb = "Show", Glyph = "\uE8FD", Do = () => SeekWindow.Open(_kind == 3 ? "folder: " + text : _kind == 2 ? "file: " + text : text) });
		}
		_found = (files?.Count ?? 0) + before.Count + after.Count;
		_items = list;
		_top = 0;
		_at = 0;
		if (held != null)
		{
			int again = list.FindIndex(i => i.Title == held.Title && i.Path == held.Path);
			_at = Math.Max(0, again);
			_top = Math.Clamp(_at - Rows + 1, 0, Math.Max(0, list.Count - Rows));
		}
		Draw();
		Fold(Math.Clamp(list.Count, 1, Rows));
		Foot();
		bool sure = whole || before.Count > 0 || held != null;
		(_shown, _answered) = (sure ? text : "", text);
		if (sure && _wait is ModifierKeys with)
		{
			_wait = null;
			if (list.Count > 0)
			{
				Open(list[_at], with);   // Enter was faster than the answer
			}
		}
	}

	private string _answered = "";   // whose answers are there, whole or not

	private string _shown = "", _rest = "", _restOf = "";

	private ModifierKeys? _wait;

	private void Foot() => _count.Text = _say.Length > 0 ? _say : _items.Count == 0 || _found == 0 ? "" : _found == 1 ? "1 result" : _found.ToString("N0") + " results";

	// The rest of the name of what is chosen, behind what was typed.
	private void Ghost()
	{
		string text = _box.Text, rest = "";
		if (text.Length is > 0 and < 40 && _box.SelectionLength == 0 && _box.CaretIndex == text.Length && _at < _items.Count && _items[_at] is { Do: null } i && i.Title.Length > text.Length && i.Title.StartsWith(text, StringComparison.OrdinalIgnoreCase))
		{
			rest = i.Title[text.Length..];
		}
		if (rest == _rest && text == _restOf)
		{
			return;
		}
		(_rest, _restOf) = (rest, text);
		_ghost.Inlines.Clear();
		if (rest.Length > 0)
		{
			_ghost.Inlines.Add(new System.Windows.Documents.Run(text) { Foreground = Brushes.Transparent });
			_ghost.Inlines.Add(new System.Windows.Documents.Run(rest));
		}
	}

	private string _told = "";

	// What Enter does with the line chosen, and with Ctrl or Ctrl+Shift held.
	private void Tell()
	{
		ModifierKeys with = Keyboard.Modifiers;
		bool ctrl = (with & ModifierKeys.Control) != 0, shift = (with & ModifierKeys.Shift) != 0;
		QuickItem? i = _at < _items.Count ? _items[_at] : null;
		string say = i == null ? "" : i.Do != null || FileOf(i) == null || !ctrl ? i.Verb : !shift ? "Show in folder" : i.Folder ? i.Verb : "Run as administrator";
		if (say == _told)
		{
			return;
		}
		_told = say;
		_tell.Inlines.Clear();
		if (say.Length > 0)
		{
			_tell.Inlines.Add(new System.Windows.Documents.Run(say + "   "));
			_tell.Inlines.Add(new System.Windows.Documents.Run("\uE751") { FontFamily = Signs, FontSize = 12.0, BaselineAlignment = BaselineAlignment.Center });
		}
	}

	private void Draw()
	{
		_glow.Visibility = _items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
		_none.Visibility = _items.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
		_glowY.Target = (_at - _top) * RowTall;
		if (!Motion.AllowScale || !Unfolded || MacTokens.NewNow)   // (there the mark is where it was asked to be, in the next picture)
		{
			_glowY.Jump(_glowY.Target);
		}
		Ghost();
		Tell();
		Move();
		for (int i = 0; i < Rows; i++)
		{
			int k = _top + i;
			_rows[i].Put(k < _items.Count ? _items[k] : null);
		}
		if (_items.Count > Rows)
		{
			double whole = Rows * RowTall - 8.0, tall = Math.Max(24.0, whole * Rows / _items.Count);
			_thumb.Height = tall;
			Canvas.SetTop(_thumb, 4.0 + (whole - tall) * _top / (_items.Count - Rows));
			_thumb.Visibility = Visibility.Visible;
		}
		else
		{
			_thumb.Visibility = Visibility.Collapsed;
		}
	}

	private void Scroll(int by)
	{
		int top = Math.Clamp(_top + by, 0, Math.Max(0, _items.Count - Rows));
		if (top != _top)
		{
			_top = top;
			_at = Math.Clamp(_at, _top, _top + Rows - 1);
			_moved = true;
			Draw();
		}
	}

	private void Go(int to)
	{
		if (_items.Count == 0)
		{
			return;
		}
		_at = Math.Clamp(to, 0, _items.Count - 1);
		_top = Math.Clamp(_top, Math.Max(0, _at - Rows + 1), _at);
		_moved = true;
		Draw();
	}

	// ----- keys

	private void OnKey(object sender, KeyEventArgs e)
	{
		ModifierKeys with = Keyboard.Modifiers;
		QuickItem? item = _at < _items.Count ? _items[_at] : null;
		switch (e.Key == Key.System ? e.SystemKey : e.Key)
		{
			case Key.Escape: Leave(); break;
			case Key.Down: Go(_at + 1 >= _items.Count ? 0 : _at + 1); break;
			case Key.Up: Go(_at == 0 ? _items.Count - 1 : _at - 1); break;
			case Key.PageDown: Go(_at + Rows - 1); break;
			case Key.PageUp: Go(_at - Rows + 1); break;
			case Key.Tab: NextKind(with == ModifierKeys.Shift ? -1 : 1); break;
			case Key.Enter when _box.Text.Trim() is { Length: > 0 } typed && typed != _shown && !(_moved && typed == _answered): _wait = with; break;
			case Key.Enter when item != null: Open(item, with); break;
			case Key.Enter:
				_shake.Speed = !Motion.AllowScale ? 0.0 : MacTokens.NewNow ? 6.0 * 2.0 * Math.PI / (MacTokens.Now.Springs.Refuse.Time * Spring.Pace) * 1.39 : 460.0;   // no: a shake of the head (there 6 to the side)
				Move();
				break;
			case Key.Right when _rest.Length > 0 && with == ModifierKeys.None:
				_box.Text = _items[_at].Title;
				_box.CaretIndex = _box.Text.Length;
				break;
			case Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift: Tell(); return;
			case Key.Apps when item != null: Menu(item, _rows[_at - _top], keyboard: true); break;
			case Key.F10 when with == ModifierKeys.Shift && item != null: Menu(item, _rows[_at - _top], keyboard: true); break;
			case Key.C when with == ModifierKeys.Control && _box.SelectionLength == 0 && item?.Path != null: FileShell.CopyPath(item.Path, quoted: false); break;
			default: return;
		}
		e.Handled = true;
	}

	private static string? FileOf(QuickItem i) => i.Path ?? (i.App?.LaunchPath is string p && System.IO.Path.IsPathRooted(p) ? p : null);

	internal Action<QuickItem>? QaOpened;

	// A found file whose name Windows' calls take for another one's: it is said, and nothing is done with it. (The names are those of the file
	// table; programs and commands have paths of their own.)
	private static bool Odd(QuickItem i)
	{
		if (i.Path == null || i.Run != null || FileShell.Odd(new[] { i.Path }) is not string odd)
		{
			return false;
		}
		FileShell.Tell("Quick Search", odd);
		return true;
	}

	private void Open(QuickItem i, ModifierKeys with)
	{
		if (QaOpened != null)
		{
			QaOpened(i);
			return;
		}
		Leave(toOpen: i.Verb != "Copy");
		if (Odd(i))
		{
			return;
		}
		try
		{
			string? file = FileOf(i);
			if ((with & ModifierKeys.Control) != 0 && (with & ModifierKeys.Shift) == 0 && file != null)
			{
				FileShell.RevealInExplorer(file);
			}
			else if ((with & ModifierKeys.Shift) != 0 && (with & ModifierKeys.Control) != 0 && file != null && !i.Folder)
			{
				FileShell.RunAsAdmin(file);
			}
			else if (i.App != null)
			{
				QuickSearch.Launch?.Invoke(i.App);
			}
			else if (i.Setting?.Target.StartsWith(HubCatalog.Link, StringComparison.Ordinal) == true)
			{
				PcSettingsWindow.SetPendingLink(i.Setting.Target);
				(Application.Current as App)?.OpenPcSettings(null);
			}
			else if (i.Run != null)
			{
				ShellLaunch.Run(delegate
				{
					if (RunKnown.Start(i.Run, asAdmin: false) is string why)
					{
						Logger.Log("Quick Search: " + why);
					}
				});
			}
			else if (i.Setting is { Group: SearchGroup.Programs, Args: null or "" } tool && !(tool.CanElevate && tool.Elevate) && OwnWindows.TryOwn(tool.Target, null, false))
			{
				// (ours, in the place of that tool)
			}
			else if (i.Setting != null)
			{
				SettingsLink.Run(i.Setting, i.Setting.CanElevate && i.Setting.Elevate);
			}
			else if (i.Path != null)
			{
				FileShell.Open(i.Path);
			}
			else
			{
				i.Do?.Invoke();
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Quick Search: " + ex.Message);
		}
	}

	private void Menu(QuickItem i, FrameworkElement at, bool keyboard)
	{
		if (FileOf(i) is not string file || Odd(i))
		{
			return;
		}
		ContextMenu menu = FileContextMenu.Build(file, i.Folder, i.App != null ? () => Open(i, ModifierKeys.None) : null);
		menu.PlacementTarget = at;
		menu.Placement = keyboard ? PlacementMode.Bottom : PlacementMode.MousePoint;
		RoutedEventHandler? shut = null;
		shut = delegate
		{
			menu.Closed -= shut;
			_menu = false;
			Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
			{
				if (!IsActive)
				{
					Leave();   // what was chosen there has opened something
				}
			}));
		};
		menu.Closed += shut;
		_menu = true;
		menu.IsOpen = true;
	}

	// ----- a line of the list; the eight of them are used again and again

	private sealed class Row : Border
	{
		private readonly QuickSearchWindow _of;

		private readonly TranslateTransform _low = new TranslateTransform();

		private readonly Image _icon = new Image { Width = 28.0, Height = 28.0, Stretch = Stretch.Uniform };

		private readonly TextBlock _sign = new TextBlock { FontFamily = Signs, FontSize = 19.0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

		private readonly TextBlock _title = new TextBlock { FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };

		private readonly TextBlock _detail = new TextBlock { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis };

		private QuickItem? _item;

		private Point? _down;

		internal Row(QuickSearchWindow of)
		{
			_of = of;
			RenderTransform = _low;
			Background = Brushes.Transparent;
			Cursor = Cursors.Hand;
			RenderOptions.SetBitmapScalingMode(_icon, BitmapScalingMode.HighQuality);
			_title.Foreground = of._pal.Ink;
			_detail.Foreground = of._pal.Ink2;
			_sign.Foreground = of._pal.Ink2;
			Grid g = new Grid();
			g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54.0) });
			g.ColumnDefinitions.Add(new ColumnDefinition());
			StackPanel words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0.0, 0.0, 130.0, 1.0) };
			words.Children.Add(_title);
			words.Children.Add(_detail);
			Grid.SetColumn(words, 1);
			g.Children.Add(_icon);
			g.Children.Add(_sign);
			g.Children.Add(words);
			Child = g;
			MouseMove += OnMove;
			MouseLeftButtonDown += (_, e) => { _down = e.GetPosition(this); CaptureMouse(); };
			MouseLeftButtonUp += (_, e) =>
			{
				bool here = _down != null && IsMouseOver;
				_down = null;
				ReleaseMouseCapture();
				if (here && _item != null)
				{
					_of.Open(_item, Keyboard.Modifiers);
				}
			};
			MouseRightButtonUp += delegate { if (_item != null) { _of.Menu(_item, this, keyboard: false); } };
		}

		private void OnMove(object sender, MouseEventArgs e)
		{
			Point p = e.GetPosition(_of);
			if (_down is Point from && e.LeftButton == MouseButtonState.Pressed)
			{
				Vector far = e.GetPosition(this) - from;
				if (_item?.Path is string path && (Math.Abs(far.X) > 6.0 || Math.Abs(far.Y) > 6.0))
				{
					_down = null;
					ReleaseMouseCapture();
					if (Odd(_item))
					{
						return;
					}
					_of._menu = true;   // (it stays while something is dragged out of it)
					try { DragDrop.DoDragDrop(this, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy | DragDropEffects.Link); }
					finally { _of._menu = false; }
					_of.Leave();
				}
				return;
			}
			if (p == _of._mouse)
			{
				return;   // the list moved under it, not the mouse
			}
			bool first = _of._mouse.X < 0.0;
			_of._mouse = p;
			int me = Array.IndexOf(_of._rows, this) + _of._top;
			if (!first && me != _of._at && me < _of._items.Count)
			{
				_of._at = me;
				_of._moved = true;
				_of.Draw();
			}
		}

		// How far it is on its way in.
		internal void Come(double seen, double low)
		{
			if (Opacity != seen || _low.Y != low)
			{
				Opacity = seen;
				_low.Y = low;
			}
		}

		private void Picture(QuickItem i, string path, string name) => _of._icons.Get(path, false, picture =>
		{
			if (ReferenceEquals(_item, i))
			{
				_icon.Source = DarkRest.Visuals && picture != null ? DarkRestIcons.Visible(picture) : picture;
			}
		}, name);

		internal void Put(QuickItem? i)
		{
			Visibility = i == null ? Visibility.Collapsed : Visibility.Visible;
			if (ReferenceEquals(i, _item))
			{
				return;
			}
			_item = i;
			System.Windows.Data.BindingOperations.ClearBinding(_icon, Image.SourceProperty);
			_icon.Source = null;
			_sign.Text = "";
			if (i == null)
			{
				return;
			}
			_title.Text = i.Title;
			_detail.Text = i.Detail;
			AutomationProperties.SetName(this, i.Title + ", " + i.Detail);
			if (i.App != null)
			{
				Picture(i, i.App.LaunchPath, i.App.Name);
			}
			else if (i.Setting != null)
			{
				// what Windows gives a tool or a page of the Control Panel, and the Settings app's own for its pages
				Picture(i, i.Setting.Icon ?? (i.Setting.Kind == SystemHitKind.Security ? Win7StartMenu.SecurityAppPath : Win7StartMenu.SettingsAppPath), i.Setting.Name);
			}
			else if (i.Path != null)
			{
				_of._icons.Get(i.Path, i.Folder, picture =>
				{
					if (ReferenceEquals(_item, i))
					{
						_icon.Source = picture;
					}
				});
			}
			else
			{
				_sign.Text = i.Glyph;
			}
		}
	}

	// ----- icons: one for each kind of file, the own one of programs and links, and the small picture Windows already has of a
	// picture. They are fetched one after the other on a thread of the pool and forgotten with the window.

	internal sealed class Icons
	{
		private readonly Dispatcher _ui;

		private readonly Dictionary<string, ImageSource?> _had = new Dictionary<string, ImageSource?>(StringComparer.OrdinalIgnoreCase);

		private readonly Stack<(string Key, string Path, bool Folder, Action<ImageSource?> To, string? Name)> _asked = new Stack<(string, string, bool, Action<ImageSource?>, string?)>();

		private bool _busy;

		private static readonly HashSet<string> Own = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".exe", ".lnk", ".ico", ".url", ".appref-ms", ".msc", ".scr", ".cpl" };

		private static readonly HashSet<string> Pictured = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp", ".tif", ".tiff", ".heic", ".mp4", ".mov", ".mkv", ".avi", ".webm", ".psd", ".pdf", ".svg" };

		internal Icons(Dispatcher ui) => _ui = ui;

		internal void Forget()
		{
			lock (_asked)
			{
				_asked.Clear();
			}
			_had.Clear();
		}

		// name: of a program or a setting, whose path need not be a file.
		internal void Get(string path, bool folder, Action<ImageSource?> to, string? name = null)
		{
			string ext = folder ? "<dir>" : System.IO.Path.GetExtension(path);
			bool own = name != null || !folder && (Own.Contains(ext) || Pictured.Contains(ext));
			string key = own ? path : ext;
			if (_had.TryGetValue(key, out ImageSource? had))
			{
				to(had);
				return;
			}
			if (own && name == null && _had.TryGetValue(ext, out ImageSource? plain))
			{
				to(plain);
			}
			lock (_asked)
			{
				_asked.Push((key, path, folder, to, name));   // (what is asked for last is what is seen now)
				if (_busy)
				{
					return;
				}
				_busy = true;
			}
			Task.Run(Work);
		}

		private void Work()
		{
			while (true)
			{
				(string Key, string Path, bool Folder, Action<ImageSource?> To, string? Name) a;
				lock (_asked)
				{
					if (!_asked.TryPop(out a))
					{
						_busy = false;
						return;
					}
				}
				ImageSource? picture = null;
				try { picture = a.Name != null ? OfProgram(a.Path, a.Name) : Load(a.Path, a.Folder); }
				catch (Exception ex) { Logger.Log("Quick Search icon: " + ex.Message); }
				_ui.BeginInvoke(DispatcherPriority.Render, (Action)(() =>
				{
					if (_had.Count > 400)
					{
						_had.Clear();
					}
					_had[a.Key] = picture;
					a.To(picture);
				}));
			}
		}

		// A set of the user's own first, then the program's, then the plain picture of a program.
		private static ImageSource OfProgram(string path, string name) =>
			AppIconOverrides.ForRow(path, name, 32) ?? AppInventory.LoadIcon(path, 32) ?? AppArt.Of("app", 32);

		private static ImageSource? Load(string path, bool folder)
		{
			string ext = System.IO.Path.GetExtension(path);
			if (!folder && Own.Contains(ext) && File.Exists(path) && (AppIconOverrides.ForRow(path, System.IO.Path.GetFileNameWithoutExtension(path), 32) ?? AppInventory.LoadIcon(path, 32)) is ImageSource own)
			{
				return own;
			}
			if (!folder && Pictured.Contains(ext) && AppInventory.KeptThumbnail(path, 32) is ImageSource small)
			{
				return small;
			}
			ShellInfo info = default;
			// the icon of the kind, 32 pixels: SHGFI_ICON | SHGFI_USEFILEATTRIBUTES
			SHGetFileInfoW(folder ? "folder" : "file" + ext, folder ? 0x10u : 0x80u, ref info, (uint)Marshal.SizeOf<ShellInfo>(), 0x110u);
			if (info.Icon == IntPtr.Zero)
			{
				return null;
			}
			try
			{
				BitmapSource b = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
				b.Freeze();
				return b;
			}
			finally
			{
				DestroyIcon(info.Icon);
			}
		}

		[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
		private struct ShellInfo
		{
			public nint Icon;
			public int Index;
			public uint Attributes;
			[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
			[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Kind;
		}

		[DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern nint SHGetFileInfoW(string path, uint attributes, ref ShellInfo info, uint size, uint flags);
		[DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
	}

	// ----- for the tests

	internal void QaType(string text, int kind = 0, int at = 0)
	{
		SetKind(kind);
		if (_box.Text == text)
		{
			Refresh();
		}
		_box.Text = text;
		_box.CaretIndex = text.Length;
		_at = Math.Min(at, Math.Max(0, _items.Count - 1));
		Draw();
	}

	internal IReadOnlyList<QuickItem> QaItems => _items;

	internal FrameworkElement QaView => _root;

	// One cut over all of it, to compare with.
	internal static bool QaWhole;

	internal void QaPaint() => Paint();

	internal bool QaUnfolding => _w.Resting && !_h.Resting;

	internal Size QaCard => new Size(_w.Value, _h.Value);

	internal void QaEnter(int x, int y, Point? from)
	{
		_home = (x, y);
		Enter(from);
	}

	internal bool QaStep(double seconds) => Step(seconds);

	internal (int X, int Y) QaHome(System.Drawing.Rectangle screen) => HomeOn(screen);

	internal bool QaThere => _seen >= 1.0 && Math.Abs(_w.Value - Wide) < 3.0 && Math.Abs(_x.Value) < 1.5 && Math.Abs(_y.Value) < 1.5;

	internal double QaUp => _up.Value;

	internal (double X, double Y) QaMiddle((int X, int Y) home) => (home.X + (Side + Wide * 0.5) * _k, home.Y + (Head + (_h.Target > FieldTall ? Full * 0.5 - Rise : FieldTall * 0.5)) * _k);

	internal string QaMoving => string.Join(" ", new[] { ("w", _w), ("h", _h), ("grow", _grow), ("x", _x), ("y", _y), ("up", _up), ("glow", _glowY), ("seg", _segX), ("segw", _segW), ("slide", _slide) }.Where(s => !s.Item2.Resting).Select(s => s.Item1)) + (_busyFor >= 0.0 ? " busy" : "") + (_since < 1.0 ? " since" : "");

	internal void QaSettle()
	{
		for (int i = 0; i < 400 && Step(0.01); i++)
		{
		}
	}

	internal void QaKey(Key key) => OnKey(this, new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this)!, 0, key) { RoutedEvent = PreviewKeyDownEvent });

	internal string QaText => _box.Text;

	internal (double Glow, double Shake, string Tell, string Ghost) QaMoves => (_glowY.Value, _shake.Value, _told, _rest);

	[DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
	[DllImport("user32.dll")] private static extern nint GetForegroundWindow();
	[DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
	[DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint window, int index);
	[DllImport("user32.dll")] private static extern nint SetWindowLongPtrW(nint window, int index, nint value);
}
