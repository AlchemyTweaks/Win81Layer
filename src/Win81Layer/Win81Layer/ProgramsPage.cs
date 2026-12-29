#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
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

// The simple page: programs, each with all its processes together, what they take and a button to end them.
internal sealed class ProgramsPage : ActivityPage
{
	private readonly ActivityModel _model = new ActivityModel();

	private readonly ObservableCollection<ActivityRow> _rows = new ObservableCollection<ActivityRow>();

	private readonly HashSet<string> _open = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, (long Since, bool Now)> _ending = new Dictionary<string, (long, bool)>(StringComparer.OrdinalIgnoreCase);

	private readonly TextBlock[] _tileValues = new TextBlock[4];

	private readonly ActivityLine[] _tileLines = new ActivityLine[4];

	private readonly TextBlock[] _heads = new TextBlock[4];

	private ListBox _list = null!;

	private ActivityModel.Reading? _reading;

	private string _sort = "memory";

	private bool _up;

	private long _moved = long.MinValue / 2;

	private static readonly string[] Columns = { "name", "memory", "cpu", "io" };

	internal ProgramsPage(ActivityWindow w) : base(w)
	{
		RowDefinitions.Add(new RowDefinition { Height = new GridLength(96.0) });
		RowDefinitions.Add(new RowDefinition());
		UniformGrid tiles = new UniformGrid { Rows = 1, Margin = new Thickness(0.0, 0.0, 8.0, 8.0) };
		string[] names = { "Processor", "Memory", "Read and written", "Network" }, parts = { "cpu", "memory", "disk0", "net" };
		for (int i = 0; i < 4; i++)
		{
			string part = parts[i];
			(Border box, _tileValues[i], _tileLines[i]) = w.Tile(names[i], i < 2 ? 1.0 : 0.0);
			box.MouseLeftButtonUp += delegate { W.ShowPart(part); };
			box.ToolTip = "See more";
			tiles.Children.Add(box);
		}
		Children.Add(tiles);
		Grid running = Running();
		SetRow(running, 1);
		Children.Add(running);
	}

	internal override void Enter() => Tick();

	internal override void Tick()
	{
		bool first = _reading == null;
		Ask(() => _model.Read(first), Take);
	}

	internal override void End() => _model.Dispose();

	protected override void Searched() => Fill();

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
			_heads[i] = W.Text(names[i], 12.0, Pal.Ink2);
			Button b = W.Bare(_heads[i], "Sort by " + names[i], () => SortBy(column), Pal.PlainTemplate, double.NaN, 26.0);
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
		Resources["Act.Hover"] = Pal.RowHover;
		Resources["Act.Selected"] = Pal.Pressed;
		Resources["Act.Ink2"] = Pal.Ink2;
		Resources["Act.Ink"] = Pal.Ink;
		Resources["Act.Card"] = Pal.Card;
		Resources["Act.Edge"] = Pal.CardBorder;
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

	// ---- reading and showing

	internal void Take(ActivityModel.Reading r)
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
		if (first && W.IsVisible)
		{
			// what the processor does is known only from the second reading on
			W.Soon(Tick);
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
			_heads[i].Foreground = on ? Pal.Ink : Pal.Ink2;
		}
	}

	private void Fill()
	{
		if (_reading == null)
		{
			return;
		}
		string want = Wanted.Trim();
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
			row.Icon ??= W.IconOf(IconPath(a));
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
		W.TellFoot();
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

	private static readonly string Sys = Environment.SystemDirectory + "\\";

	private static string? IconPath(ActivityModel.App a) => a.Key == ActivityModel.WindowsKey ? Sys + "winver.exe" : a.Path ?? (a.Name == "Virtual machines" ? Sys + "vmcompute.exe" : null);

	internal override void IconsCame()
	{
		foreach (ActivityRow r in _rows.Where(r => r.Icon == null))
		{
			r.Icon = r.App is ActivityModel.App a ? W.IconOf(IconPath(a)) : null;
		}
	}

	internal override string Foot
	{
		get
		{
			if (_reading == null)
			{
				return "";
			}
			TimeSpan t = TimeSpan.FromMilliseconds(Environment.TickCount64);
			string eased = Slipstream.Playing ? "  ·  " + Slipstream.Name + " is on for " + Slipstream.Game : "";
			List<ActivityModel.App> idle = _reading.Apps.Where(a => a.NotUsedMs >= ActivityModel.SumAfterMs).ToList();
			long held = idle.Sum(a => a.Memory);
			string sits = held < 104857600L ? "" : "  ·  " + ActivityModel.Size(held) + " in " + (idle.Count == 1 ? "a program" : idle.Count + " programs") + " not used for over an hour";
			return _reading.Processes + " processes  ·  on for " + (t.TotalDays >= 1.0 ? $"{(int)t.TotalDays} d {t.Hours} h" : $"{t.Hours} h {t.Minutes} min") + eased + sits;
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
			if (_ending.TryGetValue(r.Key, out (long Since, bool Now) e) && now - e.Since < 700L)
			{
				return;   // the second half of a double click, not a second decision
			}
			_ending.Remove(r.Key);
			int ended = rows.Count(p => SlipstreamEase.End(p.Pid, p.Started));
			Logger.Log($"Activity: {r.Name} ended ({ended} of {rows.Count} processes)");
			if (ended == 0)
			{
				W.Say("Windows did not let " + r.Name + " be ended.");
			}
			Tick();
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
				ActivityWindow.GoTo(rows.Select(p => p.Pid));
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
		m.Items.Add(TaskbarContextMenu.Sep());
		m.Items.Add(TaskbarContextMenu.Leaf("Show in Processes", delegate { W.ShowProcess(rows.OrderBy(p => p.Started).First().Pid); }));
		if (path != null)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Open file location", 0xE838, delegate { ShellLaunch.Run(delegate { FileShell.RevealInExplorer(path); }); }));
		}
		m.IsOpen = true;
	}

	internal override bool OnKey(KeyEventArgs e)
	{
		if (W.Typing || !_list.IsKeyboardFocusWithin || Keyboard.FocusedElement is ButtonBase || _list.SelectedItem is not ActivityRow r)
		{
			return false;
		}
		if (e.Key == Key.Delete)
		{
			if (!e.IsRepeat)
			{
				EndClicked(r);
			}
			return true;
		}
		if (e.Key == Key.Enter || (e.Key is Key.Right or Key.Left && (e.Key == Key.Right) != r.Open))
		{
			Toggle(r);
			return true;
		}
		return false;
	}

	// ---- tests

	internal int QaRows => _rows.Count;

	internal string QaNames => string.Join(", ", _rows.Select(r => r.Name));

	internal void QaOpen(string key)
	{
		_open.Add(key);
		Fill();
	}
}

// What Windows starts together with the user.
internal sealed class SignInPage : ActivityPage
{
	private List<StartupItems.Item> _items = new List<StartupItems.Item>();

	private Dictionary<string, long> _uses = new Dictionary<string, long>();

	private readonly Dictionary<string, ImageSource?> _icons = new Dictionary<string, ImageSource?>(StringComparer.OrdinalIgnoreCase);

	internal SignInPage(ActivityWindow w) : base(w)
	{
	}

	internal override void Enter() => Ask(delegate
	{
		_uses = W.Uses();
		return StartupItems.Read();
	}, Put);

	internal void Put(List<StartupItems.Item> items)
	{
		_items = items;
		Searched();
		W.TellFoot();
	}

	protected override void Searched()
	{
		Children.Clear();
		Children.Add(SignIn(_items.Where(i => Wanted.Length == 0 || i.Name.Contains(Wanted, StringComparison.CurrentCultureIgnoreCase) || (i.Path ?? "").Contains(Wanted, StringComparison.OrdinalIgnoreCase)).ToList()));
	}

	internal override string Foot => "A program that is off here is still installed and opens as always. Windows only does not start it with you.";

	private ScrollViewer SignIn(List<StartupItems.Item> items)
	{
		StackPanel card = new StackPanel();
		foreach (StartupItems.Item item in items)
		{
			StartupItems.Item it = item;
			Grid row = new Grid { Height = 48.0, Margin = new Thickness(12.0, 0.0, 12.0, 0.0), Background = Brushes.Transparent };
			row.MouseRightButtonUp += delegate(object _, MouseButtonEventArgs e)
			{
				if (it.Path == null)
				{
					return;
				}
				e.Handled = true;
				ContextMenu m = MenuOf();
				m.Items.Add(TaskbarContextMenu.Leaf("Open file location", 0xE838, delegate { ShellLaunch.Run(delegate { FileShell.RevealInExplorer(it.Path); }); }));
				m.Items.Add(TaskbarContextMenu.Leaf("Search online", delegate { ActivityWindow.SearchOnline(it.Name + " " + System.IO.Path.GetFileName(it.Path)); }));
				m.IsOpen = true;
			};
			row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34.0) });
			row.ColumnDefinitions.Add(new ColumnDefinition());
			row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			Image icon = new Image { Width = 20.0, Height = 20.0, HorizontalAlignment = HorizontalAlignment.Left };
			RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
			row.Children.Add(icon);
			if (it.Path is string p)
			{
				if (_icons.TryGetValue(p, out ImageSource? had))
				{
					icon.Source = had;
				}
				else
				{
					Task.Run(delegate
					{
						ImageSource? i = AppInventory.LoadIcon(p, 32);
						Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate { icon.Source = _icons[p] = i; });
					});
				}
			}
			StackPanel text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
			text.Children.Add(W.Text(it.Name, 13.5, Pal.Ink));
			string who = it.Kind is StartupItems.Kind.AllRun or StartupItems.Kind.AllRun32 or StartupItems.Kind.AllFolder ? "For everyone on this PC" : "For you";
			text.Children.Add(W.Text(it.Path != null && _uses.TryGetValue(it.Path, out long mem) ? who + "  ·  uses " + ActivityModel.Size(mem) + " now" : who, 11.5, Pal.Ink2));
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
					W.Say("Windows asks for administrator rights to change " + it.Name + ". Its own Task Manager can do it.");
					return;
				}
				// (a search makes the rows again from the list)
				StartupItems.Item now = it with { Enabled = on };
				_items = _items.Select(x => x == it ? now : x).ToList();
				it = now;
			};
			Grid.SetColumn(t, 2);
			row.Children.Add(t);
			if (card.Children.Count > 0)
			{
				card.Children.Add(new Border { Height = 1.0, Background = Pal.Separator, Margin = new Thickness(46.0, 0.0, 12.0, 0.0) });
			}
			card.Children.Add(row);
		}
		if (items.Count == 0)
		{
			TextBlock none = W.Text(_items.Count == 0 ? "No program starts with Windows." : "No program here is called that.", 13.5, Pal.Ink2);
			none.Margin = new Thickness(12.0, 14.0, 12.0, 14.0);
			card.Children.Add(none);
		}
		return new ScrollViewer
		{
			Template = PcSettingsWindow.HubScrollViewerTemplate,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			Focusable = false,
			Content = new Border { Background = Pal.Card, BorderBrush = Pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = Look.CardRadius, Margin = new Thickness(8.0, 4.0, 14.0, 12.0), VerticalAlignment = VerticalAlignment.Top, Child = card }
		};
	}

}
