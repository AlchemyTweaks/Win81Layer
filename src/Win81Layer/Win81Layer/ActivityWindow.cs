#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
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
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Win81Layer;

// One line of the list: a program with all its processes, or one process of an opened program.
internal sealed class ActivityRow : INotifyPropertyChanged
{
	public event PropertyChangedEventHandler? PropertyChanged;

	internal string Key = "";

	internal ActivityModel.App? App;

	internal ProcessRow One;   // of a single process

	internal bool Child;

	internal long Memory;

	internal double CpuShare, IoRate;

	private string _name = "", _note = "", _cpu = "", _mem = "", _io = "", _end = "End";

	private ImageSource? _icon;

	private bool _open, _canEnd;

	public string Name { get => _name; set => Set(ref _name, value, nameof(Name)); }

	public string Note { get => _note; set { if (Set(ref _note, value, nameof(Note))) { Tell(nameof(NoteShown)); } } }

	public Visibility NoteShown => _note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

	public string Cpu { get => _cpu; set => Set(ref _cpu, value, nameof(Cpu)); }

	public string Mem { get => _mem; set => Set(ref _mem, value, nameof(Mem)); }

	public string Io { get => _io; set => Set(ref _io, value, nameof(Io)); }

	public string End { get => _end; set => Set(ref _end, value, nameof(End)); }

	public ImageSource? Icon { get => _icon; set => Set(ref _icon, value, nameof(Icon)); }

	public bool Open { get => _open; set { if (Set(ref _open, value, nameof(Open))) { Tell(nameof(Turn)); } } }

	public double Turn => _open ? 90.0 : 0.0;

	public bool CanEnd { get => _canEnd; set => Set(ref _canEnd, value, nameof(CanEnd)); }

	public Visibility Many => App != null && App.Rows.Count > 1 ? Visibility.Visible : Visibility.Hidden;

	public Thickness Inset => new Thickness(Child ? 26.0 : 0.0, 0.0, 0.0, 0.0);

	public double Height => Child ? 28.0 : 40.0;

	internal void Tell(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

	private bool Set<T>(ref T field, T value, string name)
	{
		if (EqualityComparer<T>.Default.Equals(field, value))
		{
			return false;
		}
		field = value;
		Tell(name);
		return true;
	}

	public override string ToString() => Name + ", " + Mem + ", " + Cpu;
}

// A small line of the last two minutes.
internal sealed class ActivityLine : FrameworkElement
{
	private readonly double[] _points = new double[60];

	private int _count;

	internal Pen? Line;

	internal Brush? Under;

	internal double Top = 1.0;   // the value at the upper edge; 0: the highest one shown

	internal void Add(double value)
	{
		Array.Copy(_points, 1, _points, 0, _points.Length - 1);
		_points[_points.Length - 1] = value;
		_count = Math.Min(_points.Length, _count + 1);
		InvalidateVisual();
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth, h = ActualHeight;
		if (_count < 2 || w < 8.0 || h < 4.0)
		{
			return;
		}
		double top = Top > 0.0 ? Top : Math.Max(1.0, _points.Max());
		StreamGeometry line = new StreamGeometry(), under = new StreamGeometry();
		using (StreamGeometryContext a = line.Open())
		using (StreamGeometryContext b = under.Open())
		{
			Point At(int i) => new Point(w - (_points.Length - 1 - i) * w / (_points.Length - 1), h - 1.0 - Math.Clamp(_points[i] / top, 0.0, 1.0) * (h - 2.0));
			int first = _points.Length - _count;
			a.BeginFigure(At(first), false, false);
			b.BeginFigure(new Point(At(first).X, h), true, true);
			b.LineTo(At(first), false, false);
			for (int i = first + 1; i < _points.Length; i++)
			{
				a.LineTo(At(i), true, true);
				b.LineTo(At(i), false, false);
			}
			b.LineTo(new Point(w, h), false, false);
		}
		line.Freeze();
		under.Freeze();
		dc.DrawGeometry(Under, null, under);
		dc.DrawGeometry(null, Line, line);
	}
}

// "Activity": what runs and what it takes, in place of Windows' Task Manager (which stays one click away). It lives in the
// launcher, so there is no program to start; it reads every two seconds while it is on screen and not at all otherwise.
internal sealed class ActivityWindow : Window
{
	private static ActivityWindow? _live;

	private HubPalette _pal;

	private readonly ActivityModel _model = new ActivityModel();

	private readonly DispatcherTimer _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2.0) };

	private readonly ObservableCollection<ActivityRow> _rows = new ObservableCollection<ActivityRow>();

	private readonly HashSet<string> _open = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, (long Since, bool Now)> _ending = new Dictionary<string, (long, bool)>(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, ImageSource?> _icons = new Dictionary<string, ImageSource?>(StringComparer.OrdinalIgnoreCase);

	private readonly TextBlock[] _tileValues = new TextBlock[4];

	private readonly ActivityLine[] _tileLines = new ActivityLine[4];

	private readonly TextBlock[] _heads = new TextBlock[4];

	private ListBox _list = null!;

	private TextBox _search = null!;

	private TextBlock _cue = null!, _foot = null!;

	private Grid _body = null!, _running = null!;

	private FrameworkElement? _signIn;

	private readonly Button[] _tabs = new Button[2];

	private ActivityModel.Reading? _reading;

	private string _sort = "memory";

	private bool _up, _busy, _closed;

	private long _moved = long.MinValue / 2;

	private static readonly FontFamily Ui = new FontFamily("Segoe UI"), Semi = new FontFamily("Segoe UI Semibold"), Glyphs = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

	private static readonly string[] Columns = { "name", "memory", "cpu", "io" };

	// ---- opening

	// From a menu or Ctrl+Shift+Esc. Windows' own Task Manager opens instead when the user prefers it.
	internal static void OpenTaskManager()
	{
		if (!SettingsStore.FastSnapshot.OwnTaskManager)
		{
			TaskbarContextMenu.Launch("taskmgr.exe");
			return;
		}
		Show(signIn: false);
	}

	internal static void Show(bool signIn)
	{
		try
		{
			long t0 = Stopwatch.GetTimestamp();
			if (_live == null)
			{
				ActivityWindow w = new ActivityWindow();
				_live = w;
				w.Closed += delegate { _live = null; };
				System.Drawing.Rectangle s = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
				double k = MonitorDpi.ScaleFor(s);
				w.WindowStartupLocation = WindowStartupLocation.Manual;
				w.Height = Math.Min(w.Height, s.Height / k - 40.0);
				w.Left = s.Left / k + (s.Width / k - w.Width) / 2.0;
				w.Top = s.Top / k + (s.Height / k - w.Height) / 2.0;
				w.ContentRendered += delegate { Logger.Log($"Activity: open in {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms"); };
				((Window)w).Show();
			}
			if (_live.WindowState == WindowState.Minimized)
			{
				_live.WindowState = WindowState.Normal;
			}
			_live.Activate();
			if (signIn)
			{
				_live.Choose(1);
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Activity: " + ex.Message);
			TaskbarContextMenu.Launch("taskmgr.exe");
		}
	}

	internal ActivityWindow()
	{
		_pal = HubPalette.Compute();
		Title = "Activity";
		WindowStyle = WindowStyle.None;
		ResizeMode = ResizeMode.CanResize;
		Width = 760.0;
		Height = 640.0;
		MinWidth = 600.0;
		MinHeight = 400.0;
		UseLayoutRounding = true;
		FontFamily = Ui;
		FontSize = 13.5;
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 48.0, ResizeBorderThickness = new Thickness(5.0), GlassFrameThickness = new Thickness(0.0, 0.0, 0.0, Look.Premium ? 1.0 : 0.0), CornerRadius = default, UseAeroCaptionButtons = false });
		Background = _pal.Page;
		Foreground = _pal.Ink;
		Resources["Hub.ScrollThumb"] = _pal.ScrollThumb;
		Resources["Hub.ScrollThumbHover"] = _pal.ScrollThumbHover;
		Resources["MenuAccent"] = _pal.ToggleOn;
		Resources["Metro81.TextSelection"] = _pal.ToggleOn;
		Content = Build();
		SourceInitialized += delegate { Look.RoundWindow(new WindowInteropHelper(this).Handle); };
		PreviewKeyDown += OnKey;
		PreviewTextInput += delegate(object _, TextCompositionEventArgs e)
		{
			if (!_search.IsKeyboardFocused && _running.IsVisible && e.Text.Length > 0 && !char.IsControl(e.Text[0]) && e.Text != " ")
			{
				_search.Focus();
			}
		};
		_timer.Tick += delegate { Read(); };
		Loaded += delegate
		{
			Read();
			_timer.Start();
		};
		StateChanged += delegate
		{
			if (WindowState == WindowState.Minimized)
			{
				_timer.Stop();
			}
			else if (!_timer.IsEnabled && !_closed)
			{
				Read();
				_timer.Start();
			}
		};
		Closed += delegate
		{
			_closed = true;
			_timer.Stop();
			if (!_busy)
			{
				_model.Dispose();
			}
		};
	}

	// ---- the window

	private TextBlock Text(string text, double size, Brush ink, FontFamily? font = null) => new TextBlock { Text = text, FontSize = size, Foreground = ink, FontFamily = font ?? Ui, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

	private Button Bare(object content, string name, Action click, ControlTemplate template, double width, double height)
	{
		Button b = new Button { Content = content, Template = template, Width = width, Height = height, Foreground = _pal.Ink2, Focusable = true, Cursor = Cursors.Arrow };
		b.SetResourceReference(FocusVisualStyleProperty, "Metro81.Focus");
		AutomationProperties.SetName(b, name);
		WindowChrome.SetIsHitTestVisibleInChrome(b, true);
		b.Click += delegate { click(); };
		return b;
	}

	private Grid Build()
	{
		Grid all = new Grid();
		foreach (double h in new[] { 48.0, 92.0, 44.0 })
		{
			all.RowDefinitions.Add(new RowDefinition { Height = new GridLength(h) });
		}
		all.RowDefinitions.Add(new RowDefinition());
		all.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40.0) });

		Grid top = new Grid();
		TextBlock title = Text("Activity", 16.0, _pal.Ink, Semi);
		title.Margin = new Thickness(20.0, 0.0, 0.0, 0.0);
		title.HorizontalAlignment = HorizontalAlignment.Left;
		title.IsHitTestVisible = false;
		top.Children.Add(title);
		Grid field = new Grid { Width = 240.0, Height = 30.0 };
		field.Children.Add(new Border { Background = _pal.Card, BorderBrush = _pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = Look.ControlRadius });
		TextBlock lens = Text("\uE721", 13.0, _pal.Ink2, Glyphs);
		lens.Margin = new Thickness(10.0, 0.0, 0.0, 0.0);
		lens.HorizontalAlignment = HorizontalAlignment.Left;
		lens.IsHitTestVisible = false;
		_cue = Text("Search", 13.5, _pal.Ink2);
		_cue.Margin = new Thickness(33.0, 0.0, 0.0, 1.0);
		_cue.IsHitTestVisible = false;
		_search = new TextBox { Background = Brushes.Transparent, BorderThickness = default, Foreground = _pal.Ink, CaretBrush = _pal.Ink, MinHeight = 0.0, Margin = new Thickness(29.0, 0.0, 8.0, 1.0), VerticalContentAlignment = VerticalAlignment.Center, FontSize = 13.5, Template = PcSettingsWindow.PlainTextBoxTemplate(), FocusVisualStyle = null };
		AutomationProperties.SetName(_search, "Search");
		_search.TextChanged += delegate
		{
			_cue.Visibility = _search.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
			Fill();
		};
		WindowChrome.SetIsHitTestVisibleInChrome(field, true);
		field.Children.Add(_search);
		field.Children.Add(lens);
		field.Children.Add(_cue);
		top.Children.Add(field);
		StackPanel caption = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
		foreach ((string glyph, string name, Action act) in new (string, string, Action)[] { ("\uE921", "Minimize", () => WindowState = WindowState.Minimized), ("\uE8BB", "Close", Close) })
		{
			TextBlock g = Text(glyph, 10.0, _pal.Ink, Glyphs);
			g.HorizontalAlignment = HorizontalAlignment.Center;
			caption.Children.Add(Bare(g, name, act, _pal.CaptionTemplate(name == "Close"), 46.0, 32.0));
		}
		top.Children.Add(caption);
		all.Children.Add(top);

		UniformGrid tiles = new UniformGrid { Rows = 1, Margin = new Thickness(16.0, 4.0, 16.0, 0.0) };
		string[] names = { "Processor", "Memory", "Read and written", "Network" };
		for (int i = 0; i < 4; i++)
		{
			tiles.Children.Add(Tile(i, names[i]));
		}
		Grid.SetRow(tiles, 1);
		all.Children.Add(tiles);

		DockPanel bar = new DockPanel { Margin = new Thickness(20.0, 8.0, 20.0, 0.0), LastChildFill = false };
		for (int i = 0; i < 2; i++)
		{
			int which = i;
			_tabs[i] = Bare(Text(i == 0 ? "Running" : "At sign-in", 14.0, _pal.Ink, Semi), i == 0 ? "Running" : "At sign-in", () => Choose(which), _pal.PlainTemplate, double.NaN, 32.0);
			_tabs[i].Margin = new Thickness(0.0, 0.0, 18.0, 0.0);
			_tabs[i].Cursor = Cursors.Hand;
			DockPanel.SetDock(_tabs[i], Dock.Left);
			bar.Children.Add(_tabs[i]);
		}
		Button native = Bare(Text("Windows' Task Manager", 13.0, _pal.Link), "Windows' Task Manager", delegate { TaskbarContextMenu.Launch("taskmgr.exe"); }, _pal.PlainTemplate, double.NaN, 32.0);
		native.Cursor = Cursors.Hand;
		DockPanel.SetDock(native, Dock.Right);
		bar.Children.Add(native);
		Grid.SetRow(bar, 2);
		all.Children.Add(bar);

		_body = new Grid { Margin = new Thickness(12.0, 0.0, 12.0, 0.0) };
		_running = Running();
		_body.Children.Add(_running);
		Grid.SetRow(_body, 3);
		all.Children.Add(_body);

		_foot = Text("", 12.5, _pal.Ink2);
		_foot.Margin = new Thickness(20.0, 0.0, 20.0, 0.0);
		Grid.SetRow(_foot, 4);
		all.Children.Add(_foot);
		MarkTabs(0);
		return all;
	}

	private Border Tile(int i, string name)
	{
		Grid g = new Grid { Margin = new Thickness(12.0, 9.0, 12.0, 9.0) };
		g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		g.RowDefinitions.Add(new RowDefinition());
		g.Children.Add(Text(name, 12.0, _pal.Ink2));
		_tileValues[i] = Text("", 15.0, _pal.Ink, Semi);
		Grid.SetRow(_tileValues[i], 1);
		g.Children.Add(_tileValues[i]);
		Color c = (_pal.SliderFill as SolidColorBrush)?.Color ?? _pal.AccentColor;
		Pen pen = new Pen(new SolidColorBrush(c), 1.5) { LineJoin = PenLineJoin.Round };
		pen.Freeze();
		SolidColorBrush under = new SolidColorBrush(Color.FromArgb(0x22, c.R, c.G, c.B));
		under.Freeze();
		_tileLines[i] = new ActivityLine { Line = pen, Under = under, Top = i < 2 ? 1.0 : 0.0, Margin = new Thickness(0.0, 5.0, 0.0, 0.0) };
		Grid.SetRow(_tileLines[i], 2);
		g.Children.Add(_tileLines[i]);
		return new Border { Background = _pal.Card, BorderBrush = _pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = Look.CardRadius, Margin = new Thickness(4.0, 0.0, 4.0, 0.0), Child = g };
	}

	private Grid Running()
	{
		Grid g = new Grid();
		g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26.0) });
		g.RowDefinitions.Add(new RowDefinition());
		Grid head = new Grid { Margin = new Thickness(8.0, 0.0, 16.0, 0.0) };
		string[] names = { "Program", "Memory", "Processor", "Read/written" };
		double[] widths = { 0.0, 84.0, 80.0, 92.0, 78.0 };
		for (int i = 0; i < 5; i++)
		{
			head.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 0 ? new GridLength(1.0, GridUnitType.Star) : new GridLength(widths[i]) });
		}
		for (int i = 0; i < 4; i++)
		{
			string column = Columns[i];
			_heads[i] = Text(names[i], 12.0, _pal.Ink2);
			Button b = Bare(_heads[i], "Sort by " + names[i], () => SortBy(column), _pal.PlainTemplate, double.NaN, 26.0);
			b.HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
			b.Margin = new Thickness(i == 0 ? 52.0 : 0.0, 0.0, 0.0, 0.0);
			Grid.SetColumn(b, i);
			head.Children.Add(b);
		}
		g.Children.Add(head);
		_list = new ListBox
		{
			ItemsSource = _rows,
			Template = ListTemplate,
			ItemTemplate = RowTemplate(),
			ItemContainerStyle = ContainerStyle(),
			Background = Brushes.Transparent,
			BorderThickness = default,
			HorizontalContentAlignment = HorizontalAlignment.Stretch
		};
		VirtualizingPanel.SetIsVirtualizing(_list, true);
		VirtualizingPanel.SetVirtualizationMode(_list, VirtualizationMode.Recycling);
		VirtualizingPanel.SetScrollUnit(_list, ScrollUnit.Pixel);
		AutomationProperties.SetName(_list, "Running programs");
		_list.PreviewMouseMove += delegate { _moved = Environment.TickCount64; };
		_list.MouseDoubleClick += delegate { Toggle(_list.SelectedItem as ActivityRow); };
		_list.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(delegate(object _, RoutedEventArgs e)
		{
			if (e.OriginalSource is Button { DataContext: ActivityRow r } b)
			{
				if (b.Name == "Arrow")
				{
					Toggle(r);
				}
				else
				{
					EndClicked(r);
				}
			}
		}));
		_list.PreviewMouseRightButtonUp += delegate(object _, MouseButtonEventArgs e)
		{
			if ((e.OriginalSource as FrameworkElement)?.DataContext is ActivityRow r)
			{
				_list.SelectedItem = r;
				MenuFor(r);
				e.Handled = true;
			}
		};
		Grid.SetRow(_list, 1);
		g.Children.Add(_list);
		MarkHeads();
		return g;
	}

	private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

	private static ControlTemplate? _listTemplate;

	private static ControlTemplate ListTemplate
	{
		get
		{
			if (_listTemplate == null)
			{
				ControlTemplate t = new ControlTemplate(typeof(ListBox));
				FrameworkElementFactory sv = new FrameworkElementFactory(typeof(ScrollViewer), "ScrollHost");
				sv.SetValue(Control.TemplateProperty, PcSettingsWindow.HubScrollViewerTemplate);
				sv.SetValue(ScrollViewer.CanContentScrollProperty, true);
				sv.SetValue(UIElement.FocusableProperty, false);
				sv.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
				sv.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
				sv.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
				t.VisualTree = sv;
				t.Seal();
				_listTemplate = t;
			}
			return _listTemplate;
		}
	}

	private Style ContainerStyle()
	{
		Resources["Act.Hover"] = _pal.RowHover;
		Resources["Act.Selected"] = _pal.Pressed;
		Resources["Act.Ink2"] = _pal.Ink2;
		Resources["Act.Ink"] = _pal.Ink;
		Resources["Act.Card"] = _pal.Card;
		Resources["Act.Edge"] = _pal.CardBorder;
		string radius = Look.Premium ? "8" : "0";
		return (Style)XamlReader.Parse("<Style " + Ns + " TargetType=\"ListBoxItem\"><Setter Property=\"FocusVisualStyle\" Value=\"{x:Null}\" /><Setter Property=\"HorizontalContentAlignment\" Value=\"Stretch\" /><Setter Property=\"Template\"><Setter.Value><ControlTemplate TargetType=\"ListBoxItem\">"
			+ "<Border x:Name=\"Bd\" Background=\"Transparent\" CornerRadius=\"" + radius + "\" Margin=\"0,0,12,0\"><ContentPresenter /></Border>"
			+ "<ControlTemplate.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"Bd\" Property=\"Background\" Value=\"{DynamicResource Act.Hover}\" /></Trigger>"
			+ "<Trigger Property=\"IsSelected\" Value=\"True\"><Setter TargetName=\"Bd\" Property=\"Background\" Value=\"{DynamicResource Act.Selected}\" /></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>");
	}

	private static DataTemplate RowTemplate()
	{
		string radius = Look.Premium ? "6" : "0";
		string flat = "<Button.Template><ControlTemplate TargetType=\"Button\"><Border x:Name=\"B\" Background=\"{TemplateBinding Background}\" BorderBrush=\"{TemplateBinding BorderBrush}\" BorderThickness=\"{TemplateBinding BorderThickness}\" CornerRadius=\"" + radius + "\"><ContentPresenter HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\" /></Border>"
			+ "<ControlTemplate.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"B\" Property=\"Background\" Value=\"{DynamicResource Act.Selected}\" /></Trigger></ControlTemplate.Triggers></ControlTemplate></Button.Template>";
		string number(string path, int column) => "<TextBlock Grid.Column=\"" + column + "\" Text=\"{Binding " + path + "}\" HorizontalAlignment=\"Right\" VerticalAlignment=\"Center\" Foreground=\"{DynamicResource Act.Ink}\" />";
		return (DataTemplate)XamlReader.Parse("<DataTemplate " + Ns + "><Grid Height=\"{Binding Height}\" Margin=\"8,0,4,0\" Background=\"Transparent\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"*\" /><ColumnDefinition Width=\"84\" /><ColumnDefinition Width=\"80\" /><ColumnDefinition Width=\"92\" /><ColumnDefinition Width=\"78\" /></Grid.ColumnDefinitions>"
			+ "<DockPanel Margin=\"{Binding Inset}\"><Button x:Name=\"Arrow\" Visibility=\"{Binding Many}\" Width=\"18\" Height=\"24\" Focusable=\"False\" Background=\"Transparent\" BorderThickness=\"0\" AutomationProperties.Name=\"Show its processes\">" + flat
			+ "<TextBlock Text=\"&#xE76C;\" FontFamily=\"Segoe Fluent Icons, Segoe MDL2 Assets\" FontSize=\"9\" Foreground=\"{DynamicResource Act.Ink2}\" RenderTransformOrigin=\"0.5,0.5\"><TextBlock.RenderTransform><RotateTransform Angle=\"{Binding Turn}\" /></TextBlock.RenderTransform></TextBlock></Button>"
			+ "<Image Source=\"{Binding Icon}\" Width=\"20\" Height=\"20\" Margin=\"4,0,10,0\" RenderOptions.BitmapScalingMode=\"HighQuality\" />"
			+ "<StackPanel VerticalAlignment=\"Center\"><TextBlock Text=\"{Binding Name}\" Foreground=\"{DynamicResource Act.Ink}\" TextTrimming=\"CharacterEllipsis\" /><TextBlock Text=\"{Binding Note}\" Visibility=\"{Binding NoteShown}\" FontSize=\"11.5\" Foreground=\"{DynamicResource Act.Ink2}\" TextTrimming=\"CharacterEllipsis\" /></StackPanel></DockPanel>"
			+ number("Mem", 1) + number("Cpu", 2) + number("Io", 3)
			+ "<Button x:Name=\"EndIt\" Grid.Column=\"4\" Content=\"{Binding End}\" Focusable=\"False\" Height=\"24\" Width=\"66\" HorizontalAlignment=\"Right\" FontSize=\"12\" Visibility=\"Hidden\" Foreground=\"{DynamicResource Act.Ink}\" Background=\"{DynamicResource Act.Card}\" BorderBrush=\"{DynamicResource Act.Edge}\" BorderThickness=\"1\">" + flat + "</Button></Grid>"
			+ "<DataTemplate.Triggers><MultiDataTrigger><MultiDataTrigger.Conditions><Condition Binding=\"{Binding IsMouseOver, RelativeSource={RelativeSource AncestorType=ListBoxItem}}\" Value=\"True\" /><Condition Binding=\"{Binding CanEnd}\" Value=\"True\" /></MultiDataTrigger.Conditions><Setter TargetName=\"EndIt\" Property=\"Visibility\" Value=\"Visible\" /></MultiDataTrigger>"
			+ "<MultiDataTrigger><MultiDataTrigger.Conditions><Condition Binding=\"{Binding IsSelected, RelativeSource={RelativeSource AncestorType=ListBoxItem}}\" Value=\"True\" /><Condition Binding=\"{Binding CanEnd}\" Value=\"True\" /></MultiDataTrigger.Conditions><Setter TargetName=\"EndIt\" Property=\"Visibility\" Value=\"Visible\" /></MultiDataTrigger></DataTemplate.Triggers></DataTemplate>");
	}

	private void MarkTabs(int on)
	{
		for (int i = 0; i < 2; i++)
		{
			((TextBlock)_tabs[i].Content).Foreground = i == on ? _pal.Ink : _pal.Ink2;
			_tabs[i].Opacity = i == on ? 1.0 : 0.8;
		}
	}

	private void Choose(int which)
	{
		MarkTabs(which);
		_running.Visibility = which == 0 ? Visibility.Visible : Visibility.Collapsed;
		if (_signIn != null)
		{
			_body.Children.Remove(_signIn);
			_signIn = null;
		}
		if (which == 1)
		{
			_signIn = SignIn(StartupItems.Read());
			_body.Children.Add(_signIn);
		}
		Foot();
	}

	// ---- reading and showing

	private void Read()
	{
		if (_busy || _closed)
		{
			return;
		}
		_busy = true;
		Task.Run(delegate
		{
			ActivityModel.Reading? r = null;
			try { r = _model.Read(); }
			catch (Exception ex) { Logger.Log("Activity: " + ex.Message); }
			Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				_busy = false;
				if (_closed)
				{
					_model.Dispose();
				}
				else if (r != null)
				{
					Take(r);
				}
			});
		});
	}

	private void Take(ActivityModel.Reading r)
	{
		bool first = _reading == null;
		_reading = r;
		_tileValues[0].Text = first ? "" : (r.Cpu * 100.0).ToString("0") + " %";
		_tileValues[1].Text = (r.MemoryUsed / 1073741824.0).ToString("0.0") + " of " + (r.MemoryAll / 1073741824.0).ToString("0.0") + " GB";
		_tileValues[2].Text = first ? "" : PerfMonitor.Rate(r.Io);
		_tileValues[3].Text = first ? "" : "↓ " + PerfMonitor.Rate(r.Down) + "  ↑ " + PerfMonitor.Rate(r.Up);
		if (!first)
		{
			_tileLines[0].Add(r.Cpu);
			_tileLines[2].Add(r.Io);
			_tileLines[3].Add(r.Down + r.Up);
		}
		_tileLines[1].Add((double)r.MemoryUsed / Math.Max(1L, r.MemoryAll));
		Fill();
		if (first && _timer.IsEnabled)
		{
			// what the processor does is known only from the second reading on
			DispatcherTimer soon = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
			soon.Tick += delegate { soon.Stop(); Read(); };
			soon.Start();
		}
	}

	private static double Sorted(ActivityModel.App a, string by) => by switch { "cpu" => a.Cpu, "io" => a.Io, _ => a.Memory };

	private void SortBy(string column)
	{
		_up = _sort == column ? !_up : column == "name";
		_sort = column;
		_moved = long.MinValue / 2;
		MarkHeads();
		Fill();
	}

	private void MarkHeads()
	{
		string[] names = { "Program", "Memory", "Processor", "Read/written" };
		for (int i = 0; i < 4; i++)
		{
			bool on = Columns[i] == _sort;
			_heads[i].Text = on ? names[i] + (_up ? " ↑" : " ↓") : names[i];
			_heads[i].Foreground = on ? _pal.Ink : _pal.Ink2;
		}
	}

	private void Fill()
	{
		if (_reading == null)
		{
			return;
		}
		string want = _search.Text.Trim();
		IEnumerable<ActivityModel.App> apps = _reading.Apps.Where(a => want.Length == 0 || a.Name.Contains(want, StringComparison.CurrentCultureIgnoreCase) || a.Rows.Any(r => r.Name.Contains(want, StringComparison.OrdinalIgnoreCase)));
		apps = _sort == "name" ? (_up ? apps.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase) : apps.OrderByDescending(a => a.Name, StringComparer.CurrentCultureIgnoreCase)) : _up ? apps.OrderBy(a => Sorted(a, _sort)) : apps.OrderByDescending(a => Sorted(a, _sort));
		List<ActivityModel.App> list = apps.ToList();
		if (_list.IsMouseOver && Environment.TickCount64 - _moved < 4000)
		{
			// nothing changes places under the mouse
			Dictionary<string, int> place = _rows.Where(r => !r.Child).Select((r, i) => (r.Key, i)).ToDictionary(x => x.Key, x => x.i, StringComparer.OrdinalIgnoreCase);
			list = list.OrderBy(a => place.TryGetValue(a.Key, out int i) ? i : int.MaxValue).ToList();
		}
		long now = Environment.TickCount64;
		int at = 0;
		foreach (ActivityModel.App a in list)
		{
			ActivityRow row = Put(a.Key, at++, a);
			bool open = _open.Contains(a.Key) && a.Rows.Count > 1;
			row.Open = open;
			row.Name = a.Name;
			string rests = ActivityModel.NotUsed(a.NotUsedMs), many = a.Rows.Count > 1 ? a.Rows.Count + " processes" : "";
			row.Note = a.Hung ? "Not responding" : many.Length > 0 && rests.Length > 0 ? many + "  ·  " + rests : many + rests;
			row.CanEnd = !a.Guarded;
			Numbers(row, a.Memory, a.Cpu, a.Io);
			row.End = EndText(a.Key, now);
			if (row.Icon == null)
			{
				Picture(row, a);
			}
			if (open)
			{
				foreach ((ProcessRow p, double share) in a.Rows.Zip(a.Shares).OrderByDescending(x => x.First.Private))
				{
					string key = "pid:" + p.Pid + ":" + p.Started;
					ActivityRow one = Put(key, at++, null);
					one.Child = true;
					one.One = p;
					one.Name = p.Name + "  ·  " + p.Pid;
					one.CanEnd = !a.Guarded;
					one.End = EndText(key, now);
					Numbers(one, p.Private, share, 0.0);
				}
			}
		}
		while (_rows.Count > at)
		{
			_rows.RemoveAt(_rows.Count - 1);
		}
		Foot();
	}

	private static void Numbers(ActivityRow row, long memory, double cpu, double io)
	{
		row.Memory = memory;
		row.CpuShare = cpu;
		row.IoRate = io;
		row.Mem = ActivityModel.Size(memory);
		row.Cpu = ActivityModel.Percent(cpu);
		row.Io = ActivityModel.Rate(io);
	}

	// The row of this key at this place: moved there, or new.
	private ActivityRow Put(string key, int at, ActivityModel.App? app)
	{
		for (int i = at; i < _rows.Count; i++)
		{
			if (string.Equals(_rows[i].Key, key, StringComparison.OrdinalIgnoreCase))
			{
				if (i != at)
				{
					_rows.Move(i, at);
				}
				ActivityRow had = _rows[at];
				bool many = had.App?.Rows.Count > 1;
				had.App = app;
				if (many != (app?.Rows.Count > 1))
				{
					had.Tell(nameof(ActivityRow.Many));
				}
				return had;
			}
		}
		ActivityRow row = new ActivityRow { Key = key, App = app, Child = app == null };
		_rows.Insert(at, row);
		return row;
	}

	private void Picture(ActivityRow row, ActivityModel.App a)
	{
		if (a.Path == null)
		{
			return;
		}
		if (_icons.TryGetValue(a.Path, out ImageSource? had))
		{
			row.Icon = had;
			return;
		}
		_icons[a.Path] = null;
		string path = a.Path;
		int px = (int)Math.Ceiling(20.0 * VisualTreeHelper.GetDpi(this).DpiScaleX);
		Task.Run(delegate
		{
			ImageSource? icon = AppInventory.LoadIcon(path, Math.Max(32, px));
			Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				_icons[path] = icon;
				foreach (ActivityRow r in _rows)
				{
					if (r.App?.Path == path)
					{
						r.Icon = icon;
					}
				}
			});
		});
	}

	private void Foot()
	{
		if (_signIn != null)
		{
			_foot.Text = "A program that is off here is still installed and opens as always. Windows only does not start it with you.";
			return;
		}
		if (_reading != null)
		{
			TimeSpan t = TimeSpan.FromMilliseconds(Environment.TickCount64);
			string eased = Slipstream.Playing ? "  ·  " + Slipstream.Name + " is on for " + Slipstream.Game : "";
			List<ActivityModel.App> idle = _reading.Apps.Where(a => a.NotUsedMs >= ActivityModel.SumAfterMs).ToList();
			long held = idle.Sum(a => a.Memory);
			string sits = held < 104857600L ? "" : "  ·  " + ActivityModel.Size(held) + " in " + (idle.Count == 1 ? "a program" : idle.Count + " programs") + " not used for over an hour";
			_foot.Text = _reading.Processes + " processes  ·  on for " + (t.TotalDays >= 1.0 ? $"{(int)t.TotalDays} d {t.Hours} h" : $"{t.Hours} h {t.Minutes} min") + eased + sits;
		}
	}

	// ---- acting

	private void Toggle(ActivityRow? r)
	{
		if (r?.App != null && r.App.Rows.Count > 1)
		{
			if (!_open.Remove(r.Key))
			{
				_open.Add(r.Key);
			}
			_moved = Environment.TickCount64;
			Fill();
		}
	}

	private string EndText(string key, long now)
	{
		if (!_ending.TryGetValue(key, out (long Since, bool Now) e))
		{
			return "End";
		}
		if (now - e.Since > 12000L)
		{
			_ending.Remove(key);
			return "End";
		}
		return e.Now || now - e.Since > 3500L ? "End now" : "Closing…";
	}

	// The first click asks the program to close, as its own X does; one without a window, or one that stays, is ended by a
	// second click.
	private void EndClicked(ActivityRow r)
	{
		if (!r.CanEnd)
		{
			return;
		}
		List<ProcessRow> rows = r.App?.Rows ?? new List<ProcessRow> { r.One };
		long now = Environment.TickCount64;
		if (r.End == "End now")
		{
			_ending.Remove(r.Key);
			int ended = rows.Count(p => SlipstreamEase.End(p.Pid, p.Started));
			Logger.Log($"Activity: {r.Name} ended ({ended} of {rows.Count} processes)");
			if (ended == 0)
			{
				_foot.Text = "Windows did not let " + r.Name + " be ended.";
			}
			Read();
			return;
		}
		bool asked = r.App != null && SlipstreamEase.AskToClose(rows.Select(p => p.Pid));
		_ending[r.Key] = (now, !asked);
		r.End = EndText(r.Key, now);
	}

	private void MenuFor(ActivityRow r)
	{
		ContextMenu m = new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"], PlacementTarget = _list };
		TaskbarContextMenu.ApplyTheme(m);
		List<ProcessRow> rows = r.App?.Rows ?? new List<ProcessRow> { r.One };
		string? path = r.App?.Path ?? ProcessPaths.Of(r.One.Pid, r.One.Started);
		if (r.App is { Window: true, Guarded: false })
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Go to it", 0xE8A7, delegate
			{
				nint w = ActivityModel.WindowOf(rows.Select(p => p.Pid));
				if (w != 0)
				{
					SwitchToThisWindow(w, true);
				}
			}));
		}
		if (r.CanEnd)
		{
			m.Items.Add(TaskbarContextMenu.Leaf(r.End == "End now" ? "End now" : "End", 0xE711, delegate { EndClicked(r); }));
			bool eco = rows.All(p => SlipstreamEase.StateOf(p.Pid).Eco);
			MenuItem calm = TaskbarContextMenu.Leaf("Efficiency mode", delegate
			{
				foreach (ProcessRow p in rows)
				{
					SlipstreamEase.SetCalm(p.Pid, p.Started, !eco);
				}
			});
			calm.IsCheckable = true;
			calm.IsChecked = eco;
			m.Items.Add(calm);
		}
		if (r.App is { Guarded: false } && path != null)
		{
			AppSettings s = SettingsStore.FastSnapshot;
			m.Items.Add(TaskbarContextMenu.Sep());
			bool closes = Slipstream.ListOf(s.SlipClose).Contains(path, StringComparer.OrdinalIgnoreCase), game = Slipstream.ListOf(s.SlipGames).Contains(path, StringComparer.OrdinalIgnoreCase);
			MenuItem close = TaskbarContextMenu.Leaf("Close it when a game starts", delegate { HubSettings.Update(x => x.SlipClose = Slipstream.WithPath(x.SlipClose, path, !closes)); });
			close.IsCheckable = true;
			close.IsChecked = closes;
			m.Items.Add(close);
			MenuItem play = TaskbarContextMenu.Leaf("This is a game", delegate
			{
				HubSettings.Update(delegate(AppSettings x)
				{
					x.SlipGames = Slipstream.WithPath(x.SlipGames, path, !game);
					x.SlipNotGames = Slipstream.WithPath(x.SlipNotGames, path, false);
				});
				Slipstream.Forget();
			});
			play.IsCheckable = true;
			play.IsChecked = game;
			m.Items.Add(play);
		}
		if (path != null)
		{
			m.Items.Add(TaskbarContextMenu.Sep());
			m.Items.Add(TaskbarContextMenu.Leaf("Open file location", 0xE838, delegate { ShellLaunch.Run(delegate { FileShell.RevealInExplorer(path); }); }));
		}
		if (m.Items.Count > 0)
		{
			m.IsOpen = true;
		}
	}

	private void OnKey(object sender, KeyEventArgs e)
	{
		if (e.Key == Key.Escape)
		{
			if (_search.Text.Length > 0)
			{
				_search.Text = "";
			}
			else
			{
				Close();
			}
			e.Handled = true;
		}
		else if (e.Key == Key.F5)
		{
			Read();
			e.Handled = true;
		}
		else if (!_search.IsKeyboardFocused && _list.SelectedItem is ActivityRow r)
		{
			if (e.Key == Key.Delete)
			{
				EndClicked(r);
				e.Handled = true;
			}
			else if (e.Key is Key.Enter or Key.Right or Key.Left && (e.Key == Key.Enter || (e.Key == Key.Right) != r.Open))
			{
				Toggle(r);
				e.Handled = true;
			}
		}
	}

	// ---- at sign-in

	private ScrollViewer SignIn(List<StartupItems.Item> items)
	{
		StackPanel card = new StackPanel();
		Dictionary<string, long> uses = _reading?.Apps.Where(a => a.Path != null).GroupBy(a => a.Path!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Sum(a => a.Memory), StringComparer.OrdinalIgnoreCase) ?? new Dictionary<string, long>();
		foreach (StartupItems.Item item in items)
		{
			StartupItems.Item it = item;
			Grid row = new Grid { Height = 48.0, Margin = new Thickness(12.0, 0.0, 12.0, 0.0) };
			row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34.0) });
			row.ColumnDefinitions.Add(new ColumnDefinition());
			row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			Image icon = new Image { Width = 20.0, Height = 20.0, HorizontalAlignment = HorizontalAlignment.Left };
			RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
			row.Children.Add(icon);
			if (it.Path is string p)
			{
				Task.Run(delegate
				{
					ImageSource? i = AppInventory.LoadIcon(p, 32);
					Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate { icon.Source = i; });
				});
			}
			StackPanel text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
			text.Children.Add(Text(it.Name, 13.5, _pal.Ink));
			string who = it.Kind is StartupItems.Kind.AllRun or StartupItems.Kind.AllRun32 or StartupItems.Kind.AllFolder ? "For everyone on this PC" : "For you";
			text.Children.Add(Text(it.Path != null && uses.TryGetValue(it.Path, out long mem) ? who + "  ·  uses " + ActivityModel.Size(mem) + " now" : who, 11.5, _pal.Ink2));
			Grid.SetColumn(text, 1);
			row.Children.Add(text);
			ToggleButton t = new ToggleButton { IsChecked = it.Enabled, Width = 40.0, Height = 28.0, VerticalAlignment = VerticalAlignment.Center };
			t.SetResourceReference(StyleProperty, "Metro81.ToggleSwitch.Compact");
			AutomationProperties.SetName(t, it.Name);
			t.Click += delegate
			{
				bool on = t.IsChecked == true;
				if (!StartupItems.Set(it, on))
				{
					t.IsChecked = !on;
					_foot.Text = "Windows asks for administrator rights to change " + it.Name + ". Its own Task Manager can do it.";
				}
			};
			Grid.SetColumn(t, 2);
			row.Children.Add(t);
			if (card.Children.Count > 0)
			{
				card.Children.Add(new Border { Height = 1.0, Background = _pal.Separator, Margin = new Thickness(46.0, 0.0, 12.0, 0.0) });
			}
			card.Children.Add(row);
		}
		if (items.Count == 0)
		{
			TextBlock none = Text("No program starts with Windows.", 13.5, _pal.Ink2);
			none.Margin = new Thickness(12.0, 14.0, 12.0, 14.0);
			card.Children.Add(none);
		}
		return new ScrollViewer
		{
			Template = PcSettingsWindow.HubScrollViewerTemplate,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			Focusable = false,
			Content = new Border { Background = _pal.Card, BorderBrush = _pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = Look.CardRadius, Margin = new Thickness(8.0, 4.0, 14.0, 12.0), VerticalAlignment = VerticalAlignment.Top, Child = card }
		};
	}

	// ---- tests

	internal int QaRows => _rows.Count;

	internal string QaSearch(string text)
	{
		_search.Text = text;
		return string.Join(", ", _rows.Select(r => r.Name));
	}

	internal static FrameworkElement QaPicture(ActivityModel.Reading[] readings, List<StartupItems.Item>? items, string? open, out int rows)
	{
		ActivityWindow w = new ActivityWindow();
		foreach (ActivityModel.Reading r in readings)
		{
			w.Take(r);
		}
		if (open != null)
		{
			w._open.Add(open);
			w.Fill();
		}
		if (items != null)
		{
			w.MarkTabs(1);
			w._running.Visibility = Visibility.Collapsed;
			w._signIn = w.SignIn(items);
			w._body.Children.Add(w._signIn);
			w.Foot();
		}
		rows = w._rows.Count;
		FrameworkElement root = (FrameworkElement)w.Content;
		w.Content = null;
		foreach (object key in w.Resources.Keys)
		{
			root.Resources[key] = w.Resources[key];
		}
		return new Border { Background = w._pal.Page, Width = 760.0, Height = 640.0, Child = root };
	}

	[DllImport("user32.dll")] private static extern void SwitchToThisWindow(nint w, bool alt);
}
