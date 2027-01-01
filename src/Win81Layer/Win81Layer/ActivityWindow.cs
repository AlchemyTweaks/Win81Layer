#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Win81Layer;

// A line of the last two minutes, small or large, with a thin second one if there is one.
internal sealed class ActivityLine : FrameworkElement
{
	private float[] _points = new float[60];

	private float[]? _second;

	private int _count;

	internal Pen? Line, Thin;

	internal Brush? Under, Lines;

	internal double Top = 1.0;   // the value at the upper edge; 0: a round one above the highest shown

	internal double Upper { get; private set; } = 1.0;

	internal void Add(double value)
	{
		Array.Copy(_points, 1, _points, 0, _points.Length - 1);
		_points[^1] = (float)value;
		Show(_points, Math.Min(_points.Length, _count + 1));
	}

	internal void Show(float[] points, int count, float[]? second = null)
	{
		_points = points;
		_second = second;
		_count = count;
		Upper = Top > 0.0 ? Top : Above(Math.Max(points.Max(), second?.Max() ?? 0f));
		InvalidateVisual();
	}

	// 1, 2 or 5 and noughts, counted in KB, MB or GB
	internal static double Above(double v)
	{
		double unit = 1024.0;
		while (v > unit * 1000.0)
		{
			unit *= 1024.0;
		}
		foreach (double step in new[] { 1.0, 2.0, 5.0, 10.0, 20.0, 50.0, 100.0, 200.0, 500.0, 1000.0 })
		{
			if (v <= unit * step)
			{
				return unit * step;
			}
		}
		return v;
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight;
		if (w < 8.0 || h < 4.0)
		{
			return;
		}
		if (Lines != null)
		{
			for (int i = 1; i < 4; i++)
			{
				dc.DrawRectangle(Lines, null, new Rect(0.0, Math.Round(h * i / 4.0), w, 1.0));
			}
		}
		if (_count < 2)
		{
			return;
		}
		Point At(float[] of, int i) => new Point(w - (of.Length - 1 - i) * w / (of.Length - 1), h - 1.0 - Math.Clamp(of[i] / Upper, 0.0, 1.0) * (h - 2.0));
		StreamGeometry Along(float[] of, bool filled)
		{
			StreamGeometry g = new StreamGeometry();
			using (StreamGeometryContext c = g.Open())
			{
				int first = of.Length - _count;
				c.BeginFigure(filled ? new Point(At(of, first).X, h) : At(of, first), filled, filled);
				for (int i = filled ? first : first + 1; i < of.Length; i++)
				{
					c.LineTo(At(of, i), !filled, true);
				}
				if (filled)
				{
					c.LineTo(new Point(w, h), false, false);
				}
			}
			g.Freeze();
			return g;
		}
		dc.DrawGeometry(Under, null, Along(_points, true));
		if (_second != null)
		{
			dc.DrawGeometry(null, Thin ?? Line, Along(_second, false));
		}
		dc.DrawGeometry(null, Line, Along(_points, false));
	}
}

// "Activity": what runs and what it takes, in place of Windows' Task Manager (which stays one click away). It lives in the
// launcher, so there is no program to start. The window is a list of pages at the left and the open one beside it; only that
// page reads, and nothing reads while the window is not on screen.
internal sealed class ActivityWindow : Window
{
	// Deep: only with "Advanced". The others stand in the same place either way.
	private sealed record PageKind(string Name, int Glyph, string About, Func<ActivityWindow, ActivityPage> Make, bool Deep = false);

	private static readonly PageKind[] Kinds =
	{
		new PageKind("Programs", 0xE71D, "What runs and what it takes", w => new ProgramsPage(w)),
		new PageKind("Performance", 0xE9D9, "Processor, memory, disks, network and graphics", w => new PerformancePage(w)),
		new PageKind("At sign-in", 0xE7E8, "What starts together with Windows", w => new SignInPage(w)),
		new PageKind("Processes", 0xE8FD, "Every process, who started it and what is inside", w => new ProcessesPage(w), true),
		new PageKind("Services", 0xE90F, "The programs and drivers behind the scenes", w => new ServicesPage(w), true),
		new PageKind(AutoPage.Title, 0xE7B5, "Everything Windows starts without being asked, with a switch for each", w => new AutoPage(w), true),
		new PageKind("Connections", 0xE774, "Who talks to whom", w => new ConnectionsPage(w), true),
		new PageKind("Live events", 0xE945, "What programs do with files, the registry and the network, as it happens", w => new LivePage(w), true),
		new PageKind("Users", 0xE716, "Who is signed in", w => new UsersPage(w), true),
		new PageKind("Find", 0xE8E5, "Which program uses a file, a folder, a DLL or a registry key", w => new FindPage(w), true)
	};

	private static ActivityWindow? _live;

	private readonly HubPalette _pal;

	private readonly ActivityPage?[] _pages = new ActivityPage?[Kinds.Length];

	private readonly RailButton[] _rail = new RailButton[Kinds.Length];

	private readonly DispatcherTimer _timer = new DispatcherTimer(DispatcherPriority.Background);

	private readonly Dictionary<string, ImageSource?> _icons = new Dictionary<string, ImageSource?>(StringComparer.OrdinalIgnoreCase);

	private readonly ProcessTable _table = new ProcessTable();

	private readonly Dictionary<uint, ProcessRow> _byPid = new Dictionary<uint, ProcessRow>();

	private readonly List<RailButton> _railAll = new List<RailButton>();

	private long _tableAt = long.MinValue / 2;

	private TextBox _search = null!;

	private TextBlock _cue = null!, _foot = null!;

	private Grid _host = null!;

	private Border _ask = null!;

	private ColumnDefinition _railColumn = null!;

	private WordSwitch _mode = null!;

	private RailButton _modeSmall = null!;

	private Border _between = null!;   // what everybody needs, and the rest

	private readonly bool _glass;   // (the side is Windows' live glass)


	private DispatcherTimer? _said, _asked;

	private int _on = -1, _skipped;

	private bool _iconsDue;

	internal static readonly FontFamily Ui = new FontFamily("Segoe UI"), Semi = new FontFamily("Segoe UI Semibold"), Glyphs = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

	internal HubPalette Palette => _pal;

	internal bool Over { get; private set; }

	internal static bool IsOpen => _live != null;

	internal bool Typing => _search.IsKeyboardFocused;

	private ActivityPage? Page => _on < 0 ? null : _pages[_on];

	// ---- opening

	// From a menu or Ctrl+Shift+Esc. Windows' own Task Manager opens instead when the user prefers it.
	internal static void OpenTaskManager()
	{
		if (!SettingsStore.FastSnapshot.OwnTaskManager)
		{
			TaskbarContextMenu.Launch("taskmgr.exe");
			return;
		}
		Show();
	}

	internal static void Show(string? page = null) => Show(page, null);

	// like: the window it takes the place of (its place, its state, and in front only if that one was).
	private static void Show(string? page, (Rect At, WindowState State, bool Active)? like)
	{
		try
		{
			long t0 = Stopwatch.GetTimestamp();
			if (_live == null)
			{
				ActivityWindow w = new ActivityWindow(page);
				_live = w;
				w.Closed += delegate { if (_live == w) { _live = null; } };
				System.Drawing.Rectangle s = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
				double k = MonitorDpi.ScaleFor(s);
				w.WindowStartupLocation = WindowStartupLocation.Manual;
				w.Width = Math.Min(w.Width, s.Width / k - 40.0);
				w.Height = Math.Min(w.Height, s.Height / k - 40.0);
				w.Left = s.Left / k + (s.Width / k - w.Width) / 2.0;
				w.Top = s.Top / k + (s.Height / k - w.Height) / 2.0;
				w.ContentRendered += delegate { Logger.Log($"Activity: open in {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms{(w.Page?.Listed == true ? ", with its list" : "")}"); };
				if (like is { } was)
				{
					w.ShowActivated = was.Active;
					if (was.At.Width > 0.0)
					{
						(w.Left, w.Top, w.Width, w.Height) = (was.At.Left, was.At.Top, was.At.Width, was.At.Height);
					}
				}
				w.Ahead();
				((Window)w).Show();
				if (like != null)
				{
					if (like.Value.Active)
					{
						w.Activate();
					}
					w.WindowState = like.Value.State;
					return;
				}
			}
			else if (page != null)
			{
				_live.Open(page);
			}
			if (_live.WindowState == WindowState.Minimized)
			{
				_live.WindowState = WindowState.Normal;
			}
			_live.Activate();
		}
		catch (Exception ex)
		{
			Logger.Log("Activity: " + ex.Message);
			TaskbarContextMenu.Launch("taskmgr.exe");
		}
	}

	internal static Action<string>? QaMark;   // the stages of an opening, for the test that times them

	private nint _window;

	internal ActivityWindow(string? page = null)
	{
		_pal = HubPalette.Compute();
		_glass = WindowGlass.On && !_pal.HighContrast;
		Title = "Activity";
		WindowStyle = WindowStyle.None;
		ResizeMode = ResizeMode.CanResize;
		string[] size = (Kept("size") ?? "").Split('x');
		Width = size.Length == 2 && double.TryParse(size[0], out double wide) && double.IsFinite(wide) ? Math.Clamp(wide, 640.0, 4000.0) : 1040.0;
		Height = size.Length == 2 && double.TryParse(size[1], out double high) && double.IsFinite(high) ? Math.Clamp(high, 420.0, 4000.0) : 700.0;
		MinWidth = 640.0;
		MinHeight = 420.0;
		UseLayoutRounding = true;
		FontFamily = Ui;
		FontSize = 13.5;
		Topmost = Kept("ontop") == "1";
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 48.0, ResizeBorderThickness = new Thickness(5.0), GlassFrameThickness = WindowGlass.Frame(_glass), CornerRadius = default, UseAeroCaptionButtons = false });
		Background = _glass ? Brushes.Transparent : _pal.Page;
		Foreground = _pal.Ink;
		Resources["Hub.ScrollThumb"] = _pal.ScrollThumb;
		Resources["Hub.ScrollThumbHover"] = _pal.ScrollThumbHover;
		Resources["MenuAccent"] = _pal.ToggleOn;
		Resources["Metro81.FocusBorder"] = _pal.ToggleOn;
		Resources["Metro81.TextSelection"] = _pal.ToggleOn;
		Resources["Act.Hover"] = _pal.RowHover;
		Resources["Act.Selected"] = _pal.Pressed;
		Resources["Act.Ink"] = _pal.Ink;
		Resources["Act.Ink2"] = _pal.Ink2;
		Resources["Act.Card"] = _pal.Card;
		Resources["Act.Edge"] = _pal.CardBorder;
		QaMark?.Invoke("frame");
		Content = Build();
		QaMark?.Invoke("rail");
		SourceInitialized += delegate
		{
			QaMark?.Invoke("handle");
			nint h = new WindowInteropHelper(this).Handle;
			RenderDevice.Follow(this);
			Look.RoundWindow(h);
			WindowGlass.Moves(h);
			if (_glass)
			{
				WindowGlass.Put(h, _pal.Dark);
			}
			OwnWindows.Put(_window = h, OwnWindows.TaskManager, "Activity");
			HwndSource.FromHwnd(h)?.AddHook(PcSettingsWindow.FillsTheRoom);
			HwndSource.FromHwnd(h)?.AddHook(WindowEdges.Hook);
		};
		PreviewKeyDown += OnKey;
		PreviewTextInput += delegate(object _, TextCompositionEventArgs e)
		{
			if (!Typing && e.Text.Length > 0 && !char.IsControl(e.Text[0]) && e.Text != " ")
			{
				_search.Focus();
			}
		};
		SizeChanged += delegate { Narrow(); };
		_timer.Tick += delegate
		{
			// during a game, behind it, a third as often
			if (!Slipstream.Playing || IsActive || ++_skipped % 3 == 0)
			{
				Page?.Tick();
			}
		};
		Pace();
		string first = page ?? Kept("page") ?? Kinds[0].Name;
		int at = Math.Max(0, Array.FindIndex(Kinds, k => k.Name == first));
		// (who was on a page of the advanced ones before there were two ways of seeing it keeps them all)
		_deep = Kept("all") is string all ? all == "1" : Kinds[at].Deep;
		Depth(_deep || Kinds[at].Deep, keep: false);
		Choose(at, enter: false);
		QaMark?.Invoke("page");
		Loaded += delegate { QaMark?.Invoke("loaded"); Awake(true); };
		StateChanged += delegate
		{
			Awake(WindowState != WindowState.Minimized);
		};
		ShellTheme.Changed += Recolour;
		Closed += delegate
		{
			if (WindowState == WindowState.Normal && ActualWidth > 0.0)
			{
				Keep("size", ActualWidth.ToString("0") + "x" + ActualHeight.ToString("0"));
			}
			Finish();
			SaveKept();
			AfterWindow.Closed();
		};
	}

	private void Finish()
	{
		if (!Over)
		{
			ShellTheme.Changed -= Recolour;
			Over = true;
			OwnWindows.Gone(_window);
			Awake(false);
			_said?.Stop();   // (a timer that runs holds the window)
			_asked?.Stop();
			foreach (ActivityPage? p in _pages)
			{
				if (p is { Reading: false })
				{
					p.End();   // one that is reading ends itself when it is done
				}
			}
			_table.Dispose();
		}
	}

	// The window made and laid out once without being shown, while nobody is at the PC: what the first opening after a start of
	// the shell has to load is then there.
	internal static void Rehearse()
	{
		if (_live != null)
		{
			return;
		}
		long t0 = Stopwatch.GetTimestamp();
		ActivityWindow w = new ActivityWindow("Programs");
		try
		{
			w.Ahead();
			FrameworkElement root = (FrameworkElement)w.Content;
			w.Content = null;
			foreach (object key in w.Resources.Keys)
			{
				root.Resources[key] = w.Resources[key];
			}
			root.Measure(new Size(1040.0, 700.0));
			root.Arrange(new Rect(0.0, 0.0, 1040.0, 700.0));
		}
		finally
		{
			w.Close();
		}
		Logger.Log($"Activity: made ready in {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms");
	}

	// Light or dark was switched: the window is made again in the new colours, at the same place and page. While it records,
	// it stays as it is: nobody wants to lose that for a colour.
	private void Recolour(object? sender, EventArgs e) => Remake(always: false);

	internal static void Restyle() => _live?.Remake(always: true);

	private void Remake(bool always) => Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
	{
		if (Over || _live != this || (!always && HubPalette.Compute().Dark == _pal.Dark) || _pages.OfType<LivePage>().Any(p => p.Running))
		{
			return;
		}
		(string page, Rect at, WindowState state, bool active) = (Kinds[_on].Name, WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds, WindowState, IsActive);
		// (the new one is there before the old one goes: otherwise Windows gives the front to another program in between, and
		// does not let the new window have it back)
		_live = null;
		Show(page, (at, state, active));
		Close();
	});

	internal static ActivityWindow? QaLive
	{
		get => _live;
		set
		{
			_live = value;
			if (value != null)
			{
				value.Closed += delegate { if (_live == value) { _live = null; } };
			}
		}
	}

	internal (string Page, bool Dark) QaNow => (Kinds[_on].Name, _pal.Dark);

	private bool _awake;

	internal bool Opening { get; private set; }

	internal void Ahead()
	{
		Opening = true;
		Page?.Ahead();
		Opening = false;
	}

	private void Awake(bool on)
	{
		on &= !Over;
		if (on == _awake)
		{
			return;
		}
		_awake = on;
		if (on)
		{
			Page?.Enter();
			Pace();
		}
		else
		{
			_timer.Stop();
			Page?.Leave();
		}
	}

	// ---- how often

	private void Pace()
	{
		double s = double.TryParse(Kept("speed"), out double v) && v is >= 0.0 and <= 60.0 ? v : 2.0;
		_timer.Stop();
		if (s > 0.0)
		{
			_timer.Interval = TimeSpan.FromSeconds(s);
			if (_awake)
			{
				_timer.Start();
			}
		}
	}

	internal void Soon(Action act)
	{
		DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
		t.Tick += delegate
		{
			t.Stop();
			if (!Over)
			{
				act();
			}
		};
		t.Start();
	}

	// ---- what is kept: the columns of the tables, the open page and the like, in one setting

	private static Dictionary<string, string>? _kept;

	private static DispatcherTimer? _keep;

	private static Dictionary<string, string> AllKept()
	{
		if (_kept == null)
		{
			_kept = new Dictionary<string, string>();
			foreach (string line in (SettingsStore.FastSnapshot.ActivityKept ?? "").Split('\n'))
			{
				int i = line.IndexOf('=');
				if (i > 0)
				{
					_kept[line.Substring(0, i)] = line.Substring(i + 1);
				}
			}
		}
		return _kept;
	}

	internal static string? Kept(string id) => AllKept().GetValueOrDefault(id);

	internal static void Keep(string id, string? value)
	{
		Dictionary<string, string> all = AllKept();
		if (value == null ? !all.Remove(id) : all.TryGetValue(id, out string? had) && had == value)
		{
			return;
		}
		if (value != null)
		{
			all[id] = value;
		}
		if (_keep == null)
		{
			_keep = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1.5) };
			_keep.Tick += delegate { SaveKept(); };
		}
		_keep.Stop();
		_keep.Start();
	}

	private static void SaveKept()
	{
		if (_keep is { IsEnabled: true })
		{
			_keep.Stop();
			string text = string.Join('\n', AllKept().OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + "=" + k.Value));
			HubSettings.Update(s => s.ActivityKept = text);
		}
	}

	// ---- the window

	internal TextBlock Text(string text, double size, Brush ink, FontFamily? font = null) => new TextBlock { Text = text, FontSize = size, Foreground = ink, FontFamily = font ?? Ui, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

	internal Button Bare(object content, string name, Action click, ControlTemplate template, double width, double height)
	{
		Button b = new Button { Content = content, Template = template, Width = width, Height = height, Foreground = _pal.Ink2, Focusable = true, Cursor = Cursors.Arrow };
		b.SetResourceReference(FocusVisualStyleProperty, "Metro81.Focus");
		AutomationProperties.SetName(b, name);
		WindowChrome.SetIsHitTestVisibleInChrome(b, true);
		b.Click += delegate { click(); };
		return b;
	}

	private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

	private static ControlTemplate? _softTemplate, _chipTemplate;

	private static bool _templatesRound;

	private static void Templates()
	{
		if (_softTemplate != null && _templatesRound == Look.Premium)
		{
			return;
		}
		_templatesRound = Look.Premium;
		string radius = Look.Premium ? "7" : "0", chip = Look.Premium ? "14" : "0";
		_softTemplate = (ControlTemplate)XamlReader.Parse("<ControlTemplate " + Ns + " TargetType=\"Button\"><Border Background=\"{TemplateBinding Background}\" CornerRadius=\"" + radius + "\"><Border x:Name=\"B\" Background=\"Transparent\" CornerRadius=\"" + radius + "\" Padding=\"{TemplateBinding Padding}\">"
			+ "<ContentPresenter x:Name=\"C\" HorizontalAlignment=\"{TemplateBinding HorizontalContentAlignment}\" VerticalAlignment=\"Stretch\" /></Border></Border><ControlTemplate.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"B\" Property=\"Background\" Value=\"{DynamicResource Act.Hover}\" /></Trigger>"
			+ "<Trigger Property=\"IsPressed\" Value=\"True\"><Setter TargetName=\"B\" Property=\"Background\" Value=\"{DynamicResource Act.Selected}\" /></Trigger><Trigger Property=\"IsEnabled\" Value=\"False\"><Setter TargetName=\"C\" Property=\"Opacity\" Value=\"0.4\" /></Trigger></ControlTemplate.Triggers></ControlTemplate>");
		_chipTemplate = (ControlTemplate)XamlReader.Parse("<ControlTemplate " + Ns + " TargetType=\"ToggleButton\"><Border x:Name=\"B\" Background=\"Transparent\" BorderBrush=\"{DynamicResource Act.Edge}\" BorderThickness=\"1\" CornerRadius=\"" + chip + "\" Padding=\"12,0,12,1\"><ContentPresenter VerticalAlignment=\"Center\" /></Border>"
			+ "<ControlTemplate.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"B\" Property=\"Background\" Value=\"{DynamicResource Act.Hover}\" /></Trigger><Trigger Property=\"IsChecked\" Value=\"True\"><Setter TargetName=\"B\" Property=\"Background\" Value=\"{DynamicResource Act.Selected}\" /><Setter Property=\"Foreground\" Value=\"{DynamicResource Act.Ink}\" /></Trigger></ControlTemplate.Triggers></ControlTemplate>");
	}

	// A button that is only its words or its sign until the mouse is over it.
	internal Button Soft(object content, string name, Action act, bool wide = false)
	{
		Templates();
		Button b = Bare(content, name, act, _softTemplate!, double.NaN, double.NaN);
		b.Background = Brushes.Transparent;
		b.Padding = wide ? default : new Thickness(content is TextBlock { FontFamily: FontFamily f } && f == Glyphs ? 0.0 : 10.0, 0.0, content is TextBlock { FontFamily: FontFamily f2 } && f2 == Glyphs ? 0.0 : 10.0, 0.0);
		b.HorizontalContentAlignment = wide ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
		return b;
	}

	// A word that is on or off. Only a click of the user calls set.
	internal ToggleButton Chip(string text, bool on, Action<bool> set)
	{
		Templates();
		ToggleButton b = new ToggleButton { Content = new TextBlock { Text = text, FontSize = 12.5, FontFamily = Ui }, Template = _chipTemplate, IsChecked = on, Height = 28.0, Margin = new Thickness(0.0, 0.0, 6.0, 0.0), VerticalAlignment = VerticalAlignment.Center };
		b.SetResourceReference(ForegroundProperty, "Act.Ink2");
		b.Style = ChipStyle();
		b.SetResourceReference(FocusVisualStyleProperty, "Metro81.Focus");
		AutomationProperties.SetName(b, text);
		b.Click += delegate { set(b.IsChecked == true); };
		return b;
	}

	private static Style? _chipStyle;

	private static Style ChipStyle() => _chipStyle ??= new Style(typeof(ToggleButton));   // none of the program's own

	internal ActivityLine Curve(double top)
	{
		Color c = (_pal.SliderFill as SolidColorBrush)?.Color ?? _pal.AccentColor;
		Pen pen = new Pen(new SolidColorBrush(c), 1.5) { LineJoin = PenLineJoin.Round }, thin = new Pen(new SolidColorBrush(Color.FromArgb(0x90, c.R, c.G, c.B)), 1.0) { LineJoin = PenLineJoin.Round };
		pen.Freeze();
		thin.Freeze();
		SolidColorBrush under = new SolidColorBrush(Color.FromArgb(0x22, c.R, c.G, c.B));
		under.Freeze();
		return new ActivityLine { Line = pen, Thin = thin, Under = under, Top = top };
	}

	internal (Border, TextBlock, ActivityLine) Tile(string name, double top)
	{
		Grid g = new Grid { Margin = new Thickness(12.0, 9.0, 12.0, 9.0) };
		g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		g.RowDefinitions.Add(new RowDefinition());
		g.Children.Add(Text(name, 12.0, _pal.Ink2));
		TextBlock value = Text("", 15.0, _pal.Ink, Semi);
		Grid.SetRow(value, 1);
		g.Children.Add(value);
		ActivityLine line = Curve(top);
		line.Margin = new Thickness(0.0, 5.0, 0.0, 0.0);
		Grid.SetRow(line, 2);
		g.Children.Add(line);
		return (new Border { Background = _pal.Sheet, BorderBrush = _pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = Look.CardRadius, Margin = new Thickness(4.0, 0.0, 4.0, 0.0), Child = g }, value, line);
	}

	private Grid Build()
	{
		Grid all = new Grid();
		all.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48.0) });
		all.RowDefinitions.Add(new RowDefinition());
		all.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		all.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34.0) });
		_railColumn = new ColumnDefinition { Width = new GridLength(184.0) };
		all.ColumnDefinitions.Add(_railColumn);
		all.ColumnDefinitions.Add(new ColumnDefinition());

		if (_glass)
		{
			// the side is glass, the rest a page with a hairline between them
			Border side = new Border { Background = WindowGlass.Tint(((SolidColorBrush)_pal.Page).Color, _pal.Ink2) };
			Border page = new Border { Background = WindowGlass.Whole ? WindowGlass.Tint(((SolidColorBrush)_pal.Page).Color, _pal.Ink2, page: true) : _pal.Page, BorderBrush = _pal.CardBorder, BorderThickness = new Thickness(1.0, 0.0, 0.0, 0.0) };
			Grid.SetColumn(page, 1);
			foreach (Border b in new[] { side, page })
			{
				Grid.SetRowSpan(b, 4);
				all.Children.Add(b);
			}
		}

		Grid top = new Grid();
		Grid.SetColumnSpan(top, 2);
		TextBlock title = Text("Activity", 16.0, _pal.Ink, Semi);
		title.Margin = new Thickness(20.0, 0.0, 0.0, 0.0);
		title.HorizontalAlignment = HorizontalAlignment.Left;
		title.IsHitTestVisible = false;
		top.Children.Add(title);
		Grid field = new Grid { Width = 300.0, Height = 30.0 };
		field.Children.Add(new Border { Background = _pal.Sheet, BorderBrush = _pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = Look.ControlRadius });
		TextBlock lens = Text("\uE721", 13.0, _pal.Ink2, Glyphs);
		lens.Margin = new Thickness(10.0, 0.0, 0.0, 0.0);
		lens.HorizontalAlignment = HorizontalAlignment.Left;
		lens.IsHitTestVisible = false;
		_cue = Text("Search", 13.5, _pal.Ink2);
		_cue.Margin = new Thickness(33.0, 0.0, 8.0, 1.0);
		_cue.IsHitTestVisible = false;
		_search = new TextBox { Background = Brushes.Transparent, BorderThickness = default, Foreground = _pal.Ink, CaretBrush = _pal.Ink, MinHeight = 0.0, Margin = new Thickness(29.0, 0.0, 8.0, 1.0), VerticalContentAlignment = VerticalAlignment.Center, FontSize = 13.5, Template = PcSettingsWindow.PlainTextBoxTemplate(), FocusVisualStyle = null };
		AutomationProperties.SetName(_search, "Search");
		_search.TextChanged += delegate
		{
			_cue.Visibility = _search.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
			Page?.Look4(_search.Text);
			TellFoot();
		};
		WindowChrome.SetIsHitTestVisibleInChrome(field, true);
		field.Children.Add(_search);
		field.Children.Add(lens);
		field.Children.Add(_cue);
		top.Children.Add(field);
		StyleKind kind = ShellStyle.Now;
		WindowButtons keys = new WindowButtons(this);
		keys.Dress(kind, _pal.Dark, _pal.Ink);
		if (kind == StyleKind.Mac)
		{
			keys.Stand(14.0, 14.0);
			if (keys.AtLeft)
			{
				title.Margin = new Thickness(WindowButtons.MacRoom + 18.0, 0.0, 0.0, 0.0);
			}
		}
		top.Children.Add(keys);
		all.Children.Add(top);

		DockPanel rail = new DockPanel { LastChildFill = false, Margin = new Thickness(10.0, 4.0, 10.0, 8.0) };
		Grid.SetRow(rail, 1);
		Grid.SetRowSpan(rail, 3);
		_mode = new WordSwitch(_pal, "Simple", "Advanced", on: false, "Advanced", on => Depth(on, keep: true)) { Margin = new Thickness(0.0, 0.0, 0.0, 10.0), ToolTip = "Advanced also shows every process, the services and drivers, connections and live events" };
		ToolTipService.SetInitialShowDelay(_mode, 700);
		DockPanel.SetDock(_mode, Dock.Top);
		rail.Children.Add(_mode);
		for (int i = 0; i < Kinds.Length; i++)
		{
			int which = i;
			if (Kinds[i].Deep && !Kinds[i - 1].Deep)
			{
				_between = new Border { Height = 1.0, Background = _pal.Separator, Margin = new Thickness(8.0, 5.0, 8.0, 7.0) };
				DockPanel.SetDock(_between, Dock.Top);
				rail.Children.Add(_between);
			}
			_rail[i] = RailItem(Kinds[i].Glyph, Kinds[i].Name, Kinds[i].About, () => Choose(which));
			DockPanel.SetDock(_rail[i], Dock.Top);
			rail.Children.Add(_rail[i]);
		}
		Button more = RailItem(0xE712, "Options", "How often it reads, always on top, Windows' own Task Manager", null);
		more.Click += delegate { Options(more); };
		Button run = RailItem(0xE710, "Run new task", "Opens a program by its name", TaskbarContextMenu.RunDialog);
		_modeSmall = RailItem(0xE9E9, "Advanced", "Every process, the services and drivers, connections and live events", delegate { Depth(!_deep, keep: true); });
		_modeSmall.Visibility = Visibility.Collapsed;
		foreach (Button b in new[] { more, run, _modeSmall })
		{
			DockPanel.SetDock(b, Dock.Bottom);
			rail.Children.Add(b);
		}
		all.Children.Add(rail);

		// (the same room at both sides of the page)
		_host = new Grid { Margin = new Thickness(12.0, 4.0, 12.0, 0.0) };
		Grid.SetRow(_host, 1);
		Grid.SetColumn(_host, 1);
		all.Children.Add(_host);
		_ask = new Border { Visibility = Visibility.Collapsed, Background = _pal.Card, BorderBrush = _pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = Look.CardRadius, Margin = new Thickness(16.0, 8.0, 16.0, 0.0), Padding = new Thickness(14.0, 8.0, 8.0, 8.0) };
		Grid.SetRow(_ask, 2);
		Grid.SetColumn(_ask, 1);
		all.Children.Add(_ask);
		_foot = Text("", 12.5, _pal.Ink2);
		_foot.Margin = new Thickness(24.0, 0.0, 24.0, 0.0);   // (under the words of the rows)
		Grid.SetRow(_foot, 3);
		Grid.SetColumn(_foot, 1);
		all.Children.Add(_foot);
		return all;
	}

	private RailButton RailItem(int glyph, string name, string about, Action? act)
	{
		RailButton b = new RailButton(_pal, char.ConvertFromUtf32(glyph), name) { Height = 34.0, Margin = new Thickness(0.0, 0.0, 0.0, 2.0), Cursor = Cursors.Arrow, ToolTip = about };
		b.SetResourceReference(FocusVisualStyleProperty, "Metro81.Focus");
		AutomationProperties.SetName(b, name);
		WindowChrome.SetIsHitTestVisibleInChrome(b, true);
		if (act != null)
		{
			b.Click += delegate { act(); };
		}
		ToolTipService.SetPlacement(b, PlacementMode.Right);
		ToolTipService.SetInitialShowDelay(b, 700);
		_railAll.Add(b);
		return b;
	}

	private void Narrow()
	{
		bool small = ActualWidth < 860.0;
		_railColumn.Width = new GridLength(small ? 56.0 : 184.0);
		_mode.Visibility = small ? Visibility.Collapsed : Visibility.Visible;
		_modeSmall.Visibility = small ? Visibility.Visible : Visibility.Collapsed;
		int rows = _railAll.Count(b => b.Visibility == Visibility.Visible);
		double room = ActualHeight - 48.0 - 12.0 - (small ? 0.0 : 40.0) - (_deep ? 13.0 : 0.0);
		double high = Math.Clamp(Math.Floor(room / Math.Max(1, rows)) - 2.0, 24.0, 34.0);   // (a low window has them all too)
		foreach (RailButton b in _railAll)
		{
			b.Small = small;
			b.Height = high;
		}
	}

	private bool _deep;

	internal bool Deep => _deep;

	// Simple or advanced: fewer pages and fewer words, or everything there is.
	private void Depth(bool deep, bool keep)
	{
		bool same = deep == _deep;
		_deep = deep;
		_mode.IsChecked = deep;
		_modeSmall.On = deep;
		for (int i = 0; i < Kinds.Length; i++)
		{
			_rail[i].Visibility = deep || !Kinds[i].Deep ? Visibility.Visible : Visibility.Collapsed;
		}
		_between.Visibility = deep ? Visibility.Visible : Visibility.Collapsed;
		if (ActualWidth > 0.0)
		{
			Narrow();
		}
		if (keep)
		{
			Keep("all", deep ? "1" : "0");
		}
		if (same || _on < 0)
		{
			return;
		}
		if (!deep && Kinds[_on].Deep)
		{
			Choose(0);
		}
		foreach (ActivityPage? p in _pages)
		{
			p?.DepthChanged();
		}
		TellFoot();
	}

	internal void MarkRail()
	{
		for (int i = 0; i < _rail.Length; i++)
		{
			_rail[i].On = i == _on;
			_rail[i].Dot = Kinds[i].Name == "Live events" && _pages.OfType<LivePage>().Any(p => p.Running);
		}
	}

	private void Options(Button at)
	{
		ContextMenu m = new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"], PlacementTarget = at };
		TaskbarContextMenu.ApplyTheme(m);
		string now = Kept("speed") ?? "2";
		foreach ((string name, string value) in new[] { ("Read every second", "1"), ("Every 2 seconds", "2"), ("Every 5 seconds", "5"), ("Only with F5", "0") })
		{
			MenuItem i = TaskbarContextMenu.Leaf(name, delegate { Keep("speed", value == "2" ? null : value); Pace(); });
			i.IsCheckable = true;
			i.IsChecked = now == value;
			m.Items.Add(i);
		}
		m.Items.Add(TaskbarContextMenu.Sep());
		MenuItem top = TaskbarContextMenu.Leaf("Always on top", delegate { Topmost = !Topmost; Keep("ontop", Topmost ? "1" : null); });
		top.IsCheckable = true;
		top.IsChecked = Topmost;
		m.Items.Add(top);
		m.Items.Add(TaskbarContextMenu.Sep());
		m.Items.Add(TaskbarContextMenu.Leaf("Windows' own Task Manager", 0xE8A7, delegate { TaskbarContextMenu.Launch("taskmgr.exe"); }));
		m.IsOpen = true;
	}

	// ---- the pages

	private void Choose(int which, bool enter = true)
	{
		if (which == _on)
		{
			return;
		}
		if (Page is ActivityPage old)
		{
			if (_awake)
			{
				old.Leave();
			}
			old.Visibility = Visibility.Collapsed;
		}
		CloseAsk();
		_on = which;
		if (Kinds[which].Deep && !_deep)
		{
			Depth(true, keep: _awake);   // (someone asked for what only the advanced ones show)
		}
		ActivityPage p = _pages[which] ??= Kinds[which].Make(this);
		if (p.Parent == null)
		{
			_host.Children.Add(p);
		}
		p.Visibility = Visibility.Visible;
		_cue.Text = p.Cue;
		_search.Text = p.Want;
		MarkRail();
		TellFoot();
		if (Kinds[which].Name != "Find")
		{
			Keep("page", which == 0 ? null : Kinds[which].Name);
		}
		if (enter && _awake)
		{
			p.Enter();
		}
	}

	internal ActivityPage Open(string name)
	{
		Choose(Math.Max(0, Array.FindIndex(Kinds, k => k.Name == name)));
		if (name == "Find")
		{
			_search.Focus();
		}
		return Page!;
	}

	internal void ShowProcess(uint pid) => ((ProcessesPage)Open("Processes")).ShowPid(pid);

	internal void ShowEvents(uint pid, string name) => ((LivePage)Open("Live events")).OnlyOf(pid, name);

	internal void ShowPart(string id) => ((PerformancePage)Open("Performance")).Choose(id);

	internal void FindFile(string path)
	{
		Open("Find");
		Search(path);
	}

	internal void Search(string text) => _search.Text = text;

	// ---- what the pages ask of it

	internal List<ProcessRow> Table()
	{
		if (Environment.TickCount64 - _tableAt > 1000L && !Over && _table.Refresh())
		{
			_tableAt = Environment.TickCount64;
			_byPid.Clear();
			foreach (ProcessRow r in _table.Rows)
			{
				_byPid[r.Pid] = r;
			}
		}
		return _table.Rows;
	}

	internal string NameOf(uint pid, out string? path)
	{
		path = null;
		Table();
		if (pid == 0u || !_byPid.TryGetValue(pid, out ProcessRow r))
		{
			return "(ended)";
		}
		path = ProcessPaths.Of(pid, r.Started);
		return r.Name;
	}

	// How much memory each program has, by where it lies. Not from the UI thread.
	internal Dictionary<string, long> Uses()
	{
		Dictionary<string, long> d = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
		using ProcessTable t = new ProcessTable();
		t.Refresh();
		foreach (ProcessRow r in t.Rows)
		{
			if (ProcessPaths.Of(r.Pid, r.Started) is string path)
			{
				d[path] = d.GetValueOrDefault(path) + r.Private;
			}
		}
		return d;
	}

	// The icon of a program, or none yet: it is read in the background, and the page is told when it is there.
	internal ImageSource? IconOf(string? path)
	{
		if (string.IsNullOrEmpty(path) || _icons.TryGetValue(path, out ImageSource? had) && had == null)
		{
			return null;
		}
		if (_icons.TryGetValue(path, out had))
		{
			return had;
		}
		_icons[path] = null;
		int px = (int)Math.Ceiling(20.0 * VisualTreeHelper.GetDpi(this).DpiScaleX);
		Task.Run(delegate
		{
			ImageSource? icon = AppInventory.LoadIcon(path, Math.Max(32, px));
			Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				_icons[path] = icon;
				if (icon != null && !_iconsDue && !Over)
				{
					// many come together: one drawing for all
					_iconsDue = true;
					Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, (Action)delegate
					{
						_iconsDue = false;
						if (!Over)
						{
							Page?.IconsCame();
						}
					});
				}
			});
		});
		return null;
	}

	internal static List<T> Ordered<T>(IEnumerable<T> q, bool up, Func<T, IComparable> by, Func<T, string> then)
	{
		(T Item, IComparable Key, string Then)[] all = q.Select(x => (x, by(x), then(x))).ToArray();
		StringComparer words = StringComparer.CurrentCultureIgnoreCase;
		Array.Sort(all, delegate((T Item, IComparable Key, string Then) a, (T Item, IComparable Key, string Then) b)
		{
			int c;
			if (a.Key is string s && b.Key is string t)
			{
				if (s.Length == 0 != (t.Length == 0))
				{
					return s.Length == 0 ? 1 : -1;   // what says nothing comes last either way
				}
				c = words.Compare(s, t);
			}
			else
			{
				c = a.Key.CompareTo(b.Key);
			}
			return c != 0 ? up ? c : -c : string.CompareOrdinal(a.Then, b.Then);
		});
		return all.Select(x => x.Item).ToList();
	}

	internal static void GoTo(IEnumerable<uint> pids)
	{
		nint w = ActivityModel.WindowOf(pids);
		if (w != 0)
		{
			SwitchToThisWindow(w, true);
		}
	}

	internal static void SearchOnline(string text)
	{
		if (SearchView.Target("\"" + text.Trim() + "\"", 0) is string link && !ToolRun.Testing)
		{
			Browsers.Open(Browsers.Default(), link);
		}
	}

	private static readonly string WindowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";

	// Taking a file or key away from a program that has it open: never from Windows itself, and asked first.
	internal void CloseHandleOf(uint pid, string program, string handle, string name, Action then)
	{
		Table();
		if (!_byPid.TryGetValue(pid, out ProcessRow r) || pid == (uint)Environment.ProcessId || ActivityModel.IsPartOfWindows(r.Name, ProcessPaths.Of(pid, r.Started), r.Session, WindowsDir))
		{
			Say("It belongs to " + (pid == (uint)Environment.ProcessId ? "the launcher itself" : "a part of Windows") + " and stays open.");
			return;
		}
		if (!long.TryParse(handle.Replace("0x", ""), System.Globalization.NumberStyles.HexNumber, null, out long h))
		{
			return;
		}
		Confirm(program + " does not expect to lose this. It may stop working or lose what is not saved.", "Close it", delegate
		{
			Task.Run(async delegate
			{
				List<string[]> l = await Inspector.Ask(8000, "close", pid.ToString(), h.ToString(), name);
				bool ok = l.Count > 0 && l[0][0] == "ok";
				Logger.Log($"Activity: handle {handle} of {program} closed: {ok}");
				await Dispatcher.BeginInvoke((Action)delegate
				{
					Say(ok ? "It is closed." : l.Count > 0 && l[0].Length > 1 ? l[0][1] : "Windows did not allow it.");
					then();
				});
			});
		});
	}

	// ---- the line at the bottom

	internal void TellFoot()
	{
		if (_said == null && _foot != null)
		{
			_foot.Foreground = _pal.Ink2;
			_foot.Text = Page?.Foot ?? "";
		}
	}

	// A few words, for a few seconds.
	internal void Say(string text)
	{
		_said?.Stop();
		_said = null;
		if (text.Length == 0 || Over)
		{
			TellFoot();
			return;
		}
		_foot.Foreground = _pal.Ink;
		_foot.Text = text;
		_said = new DispatcherTimer { Interval = TimeSpan.FromSeconds(7.0) };
		_said.Tick += delegate
		{
			_said?.Stop();
			_said = null;
			TellFoot();
		};
		_said.Start();
	}

	private IInputElement? _before;

	internal void Confirm(string text, string yes, Action act)
	{
		CloseAsk();
		_before = Keyboard.FocusedElement;
		DockPanel d = new DockPanel();
		Button no = Soft(Text("Cancel", 13.0, _pal.Ink), "Cancel", CloseAsk), go = Soft(Text(yes, 13.0, _pal.Ink, Semi), yes, delegate
		{
			CloseAsk();
			act();
		});
		no.Height = go.Height = 30.0;
		go.Background = _pal.Pressed;
		go.Margin = new Thickness(12.0, 0.0, 4.0, 0.0);
		DockPanel.SetDock(no, Dock.Right);
		DockPanel.SetDock(go, Dock.Right);
		d.Children.Add(no);
		d.Children.Add(go);
		TextBlock t = Text(text, 13.0, _pal.Ink);
		t.TextWrapping = TextWrapping.Wrap;
		d.Children.Add(t);
		_ask.Child = d;
		_ask.Visibility = Visibility.Visible;
		go.Focus();
		_asked = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20.0) };
		_asked.Tick += delegate { CloseAsk(); };
		_asked.Start();
	}

	private void CloseAsk()
	{
		_asked?.Stop();
		_asked = null;
		if (_ask.Child != null)
		{
			bool had = _ask.IsKeyboardFocusWithin;
			_ask.Child = null;
			_ask.Visibility = Visibility.Collapsed;
			if (had)
			{
				_before?.Focus();
			}
		}
	}

	// ---- keys

	private int Shown => _deep ? Kinds.Length : Kinds.Count(k => !k.Deep);

	private void OnKey(object sender, KeyEventArgs e)
	{
		bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
		if (e.Key == Key.Escape)
		{
			if (_ask.Child != null)
			{
				CloseAsk();
			}
			else if (_search.Text.Length > 0)
			{
				_search.Text = "";
			}
			else
			{
				Close();
			}
		}
		else if (e.Key == Key.F5)
		{
			Page?.Fresh();
		}
		else if (ctrl && e.Key == Key.F)
		{
			_search.Focus();
			_search.SelectAll();
		}
		else if (ctrl && e.Key >= Key.D1 && e.Key < Key.D1 + Math.Min(9, Shown))
		{
			Choose(e.Key - Key.D1);
		}
		else if (ctrl && e.Key == Key.D0 && Shown > 9)
		{
			Choose(9);
		}
		else if (ctrl && e.Key == Key.Tab)
		{
			Choose((_on + ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? Shown - 1 : 1)) % Shown);
		}
		else if (_ask.IsKeyboardFocusWithin || Page?.OnKey(e) != true)
		{
			return;
		}
		e.Handled = true;
	}

	// ---- tests

	internal static readonly string[] QaPages = Kinds.Select(k => k.Name).ToArray();

	internal void QaDepth(bool deep) => Depth(deep, keep: false);

	internal T QaPage<T>(string name) where T : ActivityPage => (T)Open(name);

	internal string QaFoot => _foot.Text;

	internal static void QaForget() => _kept = null;

	internal string QaAsked => (_ask.Child as DockPanel)?.Children.OfType<TextBlock>().FirstOrDefault()?.Text ?? "";

	internal bool QaAnswer(string with)
	{
		Button? b = (_ask.Child as DockPanel)?.Children.OfType<Button>().FirstOrDefault(x => (x.Content as TextBlock)?.Text == with);
		b?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, b));
		return b != null;
	}

	internal string QaSearch(string text)
	{
		_search.Text = text;
		return (Page as ProgramsPage)?.QaNames ?? "";
	}

	internal static FrameworkElement QaPicture(ActivityModel.Reading[] readings, List<StartupItems.Item>? items, string? open, double width, double height, out int rows, List<LastStart.One>? starts = null)
	{
		ActivityWindow w = new ActivityWindow(items == null ? "Programs" : "At sign-in");
		if (items == null)
		{
			w.Depth(open != null, keep: false);   // (with something opened: the advanced way)
			ProgramsPage p = (ProgramsPage)w.Page!;
			foreach (ActivityModel.Reading r in readings)
			{
				p.Take(r);
			}
			if (open != null)
			{
				p.QaOpen(open);
			}
			rows = p.QaRows;
		}
		else
		{
			((SignInPage)w.Page!).Put(items, starts ?? new List<LastStart.One>());
			rows = items.Count;
		}
		return w.QaTakeOut(width, height);
	}

	// What the window shows, without the window.
	internal FrameworkElement QaTakeOut(double width, double height)
	{
		FrameworkElement root = (FrameworkElement)Content;
		Content = null;
		foreach (object key in Resources.Keys)
		{
			root.Resources[key] = Resources[key];
		}
		TextOptions.SetTextFormattingMode(root, TextFormattingMode.Display);
		return new Border { Background = _pal.Page, Width = width, Height = height, Child = root };
	}

	[DllImport("user32.dll")] private static extern void SwitchToThisWindow(nint w, bool alt);
}
