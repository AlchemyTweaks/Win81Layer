#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Win81Layer;

// Alt+Tab as on a Mac: the open apps in a row in the middle of the screen, the last used first, and the name of the chosen
// one. Only icons the bars have loaded already, no live pictures of windows. A short press just goes back to the last app.
internal sealed class SwitchPanel : Window
{
	internal sealed class App
	{
		internal string Name = "";
		internal ImageSource? Icon;
		internal readonly List<(nint Window, string Title)> Windows = new List<(nint, string)>();
		internal int At;
	}

	// On by itself with the menu bar (the macOS style); the choice in PC settings goes before that.
	internal static bool On => SettingsStore.Peek() is AppSettings s && (s.AppCards ?? TaskbarWindow.WantsMenuBar(s));

	// Whether it answers now: over a game Windows' own is left alone. A film over a whole screen is no reason to: Windows' own
	// would come up instead, and on the other screen.
	internal static bool May() => On && !Slipstream.Resting;

	internal static readonly SwitchKeys Keys = new SwitchKeys();

	private const double HoldMs = 70.0, Cell = 104.0, IconSize = 76.0, Edge = 18.0;

	private static SwitchPanel? _panel;

	private static long _pressed;

	private static int _notes;

	private readonly Canvas _row = new Canvas { HorizontalAlignment = HorizontalAlignment.Left };

	private readonly Border _mark = new Border { CornerRadius = Look.Round(16.0) };

	private readonly TranslateTransform _markAt = new TranslateTransform();

	private readonly TranslateTransform _nameAt = new TranslateTransform();

	private readonly Spring _run = new Spring(0.0, 0.22, 0.86);

	private readonly Func<double, bool> _runs;

	private readonly TextBlock _name = new TextBlock { FontSize = 14.0, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };

	private readonly RimBorder _card;

	private readonly DispatcherTimer _wait = new DispatcherTimer(DispatcherPriority.Input), _watch = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(60.0) };

	private List<App> _apps = new List<App>();

	private int _at;

	private double _cell = Cell;

	private bool _up;

	private Point? _mouse;

	private SwitchPanel()
	{
		_runs = dt =>
		{
			bool more = _run.Step(dt);
			_markAt.X = _run.Value;
			Under();
			return more;
		};
		Title = "Apps";
		WindowStyle = WindowStyle.None;
		ResizeMode = ResizeMode.NoResize;
		ShowInTaskbar = false;
		ShowActivated = false;
		Topmost = true;
		AllowsTransparency = true;
		Background = Brushes.Transparent;
		Focusable = false;
		SizeToContent = SizeToContent.WidthAndHeight;
		UseLayoutRounding = true;
		FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
		_mark.RenderTransform = _markAt;
		_name.RenderTransform = _nameAt;
		StackPanel all = new StackPanel();
		all.Children.Add(_row);
		all.Children.Add(_name);
		_name.Margin = new Thickness(0.0, 8.0, 0.0, 0.0);
		_card = new RimBorder { CornerRadius = Look.Round(24.0), BorderBrush = Look.Rim, BorderThickness = new Thickness(1.0), Padding = new Thickness(Edge, Edge, Edge, 14.0), Child = all };
		Content = _card;
		_wait.Tick += delegate { Come(); };
		_watch.Tick += delegate
		{
			if ((GetAsyncKeyState(18) & 0x8000) == 0)
			{
				Keys.Lost();
				Step(SwitchStep.Go, 0);
			}
		};
		SourceInitialized += delegate
		{
			nint h = new WindowInteropHelper(this).Handle;
			SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000 | 0x80);
		};
		MouseMove += (_, e) => Point(e.GetPosition(_row));
		MouseLeftButtonUp += (_, e) =>
		{
			if (At(e.GetPosition(_row)) is int i and >= 0)
			{
				Choose(i, moved: false);
				Keys.Lost();
				Step(SwitchStep.Go, 0);
			}
		};
	}

	// The hook's thread.
	internal static void Ask(SwitchStep step, int alt)
	{
		if (step is SwitchStep.Open or SwitchStep.OpenBack)
		{
			_pressed = System.Diagnostics.Stopwatch.GetTimestamp();
		}
		Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Send, (Action)(() =>
		{
			if (alt != 0)
			{
				WinKeyHook.LetGo((ushort)alt);
			}
			(_panel ??= new SwitchPanel()).Step(step, alt);
		}));
	}

	// At idle after the start, so that the first press does not wait for the window to be made.
	internal static void Prewarm()
	{
		if (On && _panel == null)
		{
			_panel = new SwitchPanel();
			_panel.Fill(new List<App> { new App { Name = " " } }, 1.0);
			WindowUtil.Rehearse(_panel);
		}
	}

	private void Step(SwitchStep step, int alt)
	{
		switch (step)
		{
		case SwitchStep.Open:
		case SwitchStep.OpenBack:
			_apps = Read(TaskbarWindow.OpenApps());
			if (_apps.Count == 0)
			{
				return;
			}
			bool first = _apps[0].Windows.Any(w => w.Window == GetForegroundWindow());   // (else the desktop is in front, or nothing)
			_at = step == SwitchStep.OpenBack ? _apps.Count - 1 : first && _apps.Count > 1 ? 1 : 0;
			_up = true;
			_wait.Interval = TimeSpan.FromMilliseconds(Math.Max(1.0, HoldMs - System.Diagnostics.Stopwatch.GetElapsedTime(_pressed).TotalMilliseconds));
			_wait.Start();
			_watch.Start();
			break;
		case SwitchStep.Next:
		case SwitchStep.Back:
			if (_up && _apps.Count > 0)
			{
				Choose((_at + (step == SwitchStep.Next ? 1 : _apps.Count - 1)) % _apps.Count, moved: true);
			}
			break;
		case SwitchStep.NextWindow:
		case SwitchStep.BackWindow:
			if (_up && _apps.Count > 0 && _apps[_at] is { Windows.Count: > 1 } app)
			{
				app.At = (app.At + (step == SwitchStep.NextWindow ? 1 : app.Windows.Count - 1)) % app.Windows.Count;
				Say();
			}
			break;
		case SwitchStep.Go:
		case SwitchStep.Leave:
			if (!_up)
			{
				return;
			}
			_up = false;
			_wait.Stop();
			_watch.Stop();
			nint to = step == SwitchStep.Go && _at < _apps.Count ? _apps[_at].Windows[_apps[_at].At].Window : IntPtr.Zero;
			if (to != IntPtr.Zero)
			{
				WindowList.Activate(to);
			}
			_apps = new List<App>();
			Go();
			break;
		}
	}

	// ----- what is open

	// In the order the windows were used in; the windows of one app stand together at the place of the last used one.
	internal static List<App> Read(IEnumerable<(nint Window, string Title, object Of, string Name, ImageSource? Icon)> open)
	{
		List<App> apps = new List<App>();
		Dictionary<object, App> of = new Dictionary<object, App>();
		foreach ((nint window, string title, object key, string name, ImageSource? icon) in open)
		{
			if (!of.TryGetValue(key, out App? app))
			{
				of[key] = app = new App { Name = name, Icon = icon };
				apps.Add(app);
			}
			app.Windows.Add((window, title));
		}
		return apps;
	}

	// ----- the panel

	private void Fill(List<App> apps, double room)
	{
		_cell = Math.Min(Cell, Math.Floor(Math.Max(300.0, room) / Math.Max(1, apps.Count)));
		double icon = Math.Round(_cell * IconSize / Cell);
		MacSet t = MacTokens.Cards;
		Brush ink = t.Ink;
		_card.Background = t.PanelBody;
		_card.BorderBrush = t.Rim;
		_name.Foreground = ink;
		_row.Children.Clear();
		_row.Width = _cell * apps.Count;
		_row.Height = _cell;
		_mark.Width = _mark.Height = _cell;
		_mark.Background = t.Wash3;
		_row.Children.Add(_mark);
		for (int i = 0; i < apps.Count; i++)
		{
			FrameworkElement picture = apps[i].Icon is ImageSource source
				? new Image { Source = t.New && t.Light ? Daylight.Visible(source) : source, Width = icon, Height = icon, Stretch = Stretch.Uniform }
				: new TextBlock { Text = apps[i].Name.Length > 0 ? apps[i].Name.Substring(0, 1).ToUpperInvariant() : "?", Width = icon, FontSize = icon * 0.6, TextAlignment = TextAlignment.Center, Foreground = ink };
			RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
			Canvas.SetLeft(picture, Math.Round(i * _cell + (_cell - icon) / 2.0));
			Canvas.SetTop(picture, Math.Round((_cell - icon) / 2.0));
			_row.Children.Add(picture);
			for (int d = 0; d < Math.Min(5, apps[i].Windows.Count) && apps[i].Windows.Count > 1; d++)
			{
				Ellipse dot = new Ellipse { Width = 4.0, Height = 4.0, Fill = ink, Opacity = 0.6 };
				Canvas.SetLeft(dot, Math.Round(i * _cell + _cell / 2.0 - (Math.Min(5, apps[i].Windows.Count) * 7.0 - 3.0) / 2.0 + d * 7.0));
				Canvas.SetTop(dot, _cell - 8.0);
				_row.Children.Add(dot);
			}
		}
	}

	private void Say()
	{
		App a = _apps[_at];
		_name.Text = a.Windows.Count > 1 && a.At > 0 ? a.Windows[a.At].Title : a.Name;
		_name.MaxWidth = Math.Max(300.0, _row.Width);
	}

	// The name stands under the icon it belongs to, as far as the panel is wide enough for it.
	private void Under()
	{
		_name.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
		double wide = Math.Min(_name.DesiredSize.Width, _name.MaxWidth), room = Math.Max(0.0, (Math.Max(_row.Width, wide) - wide) / 2.0);
		_nameAt.X = Math.Round(Math.Clamp(_run.Value + _cell / 2.0 - _row.Width / 2.0, -room, room));
	}

	private void Choose(int i, bool moved)
	{
		_at = i;
		Say();
		double to = i * _cell;
		if (moved && IsVisible && Bloom.On)
		{
			// (one piece of glass that runs to the next icon and keeps its speed when the key comes again)
			_run.Target = to;
			if (MacTokens.NewNow)
			{
				_run.To(to, MacTokens.Now.Springs.Control);
			}
			Frames.Run(_runs);
		}
		else if (moved && IsVisible && Motion.Enabled)
		{
			_markAt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(110.0)) { EasingFunction = Motion.Decelerate }, HandoffBehavior.SnapshotAndReplace);
		}
		else
		{
			_markAt.BeginAnimation(TranslateTransform.XProperty, null);
			_markAt.X = to;
			_run.Jump(to);
			Under();
		}
	}

	private void Come()
	{
		_wait.Stop();
		if (!_up)
		{
			return;
		}
		System.Drawing.Rectangle screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).Bounds;
		nint handle = new WindowInteropHelper(this).EnsureHandle();
		Matrix m = HwndSource.FromHwnd(handle)?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
		Fill(_apps, screen.Width / m.M11 * 0.9 - 2.0 * Edge);
		Choose(_at, moved: false);
		_mouse = null;
		BeginAnimation(OpacityProperty, null);
		Opacity = 0.0;
		Show();
		UpdateLayout();
		Left = Math.Round((screen.Left + screen.Width / 2.0) / m.M11 - ActualWidth / 2.0);
		Top = Math.Round((screen.Top + screen.Height / 2.0) / m.M22 - ActualHeight / 2.0);
		_card.TakeGlass(new System.Drawing.Rectangle((int)Math.Round(Left * m.M11), (int)Math.Round(Top * m.M22), (int)Math.Round(_card.ActualWidth * m.M11), (int)Math.Round(_card.ActualHeight * m.M22)));
		if (Bloom.On)
		{
			Opacity = 1.0;
			Bloom.Open(_card, new Point(_card.ActualWidth * 0.5, _card.ActualHeight * 0.5), 0.94, 0.2, 0.86, now: 0.97);
		}
		else
		{
			BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(Motion.Enabled ? 60.0 : 1.0)));
		}
		if (_notes < 12 && !SettingsStore.ReadOnlyDiagnostics)
		{
			_notes++;
			Logger.Log($"[apps] {_apps.Count} apps, up {System.Diagnostics.Stopwatch.GetElapsedTime(_pressed).TotalMilliseconds:0} ms after the key");
		}
	}

	private void Go()
	{
		if (!IsVisible)
		{
			return;
		}
		if (Bloom.On)
		{
			Bloom.Close(_card, delegate
			{
				if (!_up)
				{
					Hide();
					_card.SetGlass(null, default);
					_row.Children.Clear();
				}
			}, 0.96, now: 0.97);
			return;
		}
		DoubleAnimation away = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(Motion.Enabled ? 90.0 : 1.0));
		away.Completed += delegate
		{
			if (!_up)
			{
				Hide();
				_card.SetGlass(null, default);
				_row.Children.Clear();   // (the icons belong to the bars)
			}
		};
		BeginAnimation(OpacityProperty, away);
	}

	private int At(Point p) => p.Y < 0.0 || p.Y > _cell || p.X < 0.0 || (int)(p.X / _cell) is int i && i >= _apps.Count ? -1 : (int)(p.X / _cell);

	// The mouse chooses once it moves; where it happens to rest when the panel comes says nothing.
	private void Point(Point p)
	{
		if (_mouse is not Point was)
		{
			_mouse = p;
			return;
		}
		if ((p - was).Length >= 3.0 && At(p) is int i and >= 0 && i != _at)
		{
			_mouse = p;
			Choose(i, moved: true);
		}
	}

	// ----- tests

	internal static (Window Of, Action Open, Action Close) QaPace(List<App> apps)
	{
		SwitchPanel p = new SwitchPanel();
		return (p, () =>
		{
			(p._apps, p._at, p._up) = (apps, 1, true);
			p.Come();
		}, () =>
		{
			p._up = false;
			p.Go();
		});
	}

	internal static FrameworkElement QaCard(List<App> apps, int at, double room)
	{
		SwitchPanel p = new SwitchPanel { _apps = apps };
		p.Fill(apps, room);
		p.Choose(at, moved: false);
		p.Content = null;
		System.Windows.Documents.TextElement.SetFontFamily(p._card, p.FontFamily);
		return p._card;
	}

	[DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
	[DllImport("user32.dll")] private static extern nint GetForegroundWindow();
	[DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint h, int i);
	[DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint h, int i, int v);
}
