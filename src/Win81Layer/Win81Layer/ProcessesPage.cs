#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// Every process, as a tree of who started whom or as a list, with as many columns as wanted; below it, what is inside the
// one that is chosen.
internal sealed class ProcessesPage : ActivityPage
{
	internal enum C
	{
		Name, Pid, Cpu, Memory, Gpu, GpuMemory, Net, Io, Status, User, About, Priority, Threads, Handles, WorkingSet, Peak, Commit, CpuTime, Started, Parent, Session, Level, Elevated, Bits, Company, Version, Package, Guard, Command, Path, Services,
		TotalRead, TotalWritten, Reads, Writes, Faults, Users, Gdis, Eco, Cycles
	}

	internal static SheetColumn[] Columns() => new[]
	{
		new SheetColumn(C.Name, "Process", 236.0), new SheetColumn(C.Pid, "ID", 56.0, true), new SheetColumn(C.Cpu, "Processor", 76.0, true), new SheetColumn(C.Memory, "Memory", 74.0, true), new SheetColumn(C.Io, "Read/written", 92.0, true),
		new SheetColumn(C.Net, "Network", 74.0, true), new SheetColumn(C.Gpu, "Graphics", 70.0, true), new SheetColumn(C.About, "What it is", 150.0, stretch: true),
		new SheetColumn(C.User, "User", 100.0, first: false, group: "Rights"),
		new SheetColumn(C.Status, "Status", 96.0, first: false, group: "State"), new SheetColumn(C.Priority, "Priority", 90.0, first: false, group: "State"), new SheetColumn(C.Eco, "Efficiency mode", 104.0, first: false, group: "State"),
		new SheetColumn(C.Threads, "Threads", 66.0, true, false, group: "State"), new SheetColumn(C.Handles, "Handles", 72.0, true, false, group: "State"), new SheetColumn(C.Users, "Window things", 100.0, true, false, group: "State"), new SheetColumn(C.Gdis, "Drawing things", 104.0, true, false, group: "State"),
		new SheetColumn(C.Started, "Started", 124.0, first: false, group: "State"), new SheetColumn(C.CpuTime, "Processor time", 104.0, true, false, group: "State"), new SheetColumn(C.Cycles, "Processor cycles", 130.0, true, false, group: "State"),
		new SheetColumn(C.WorkingSet, "In memory, with shared", 140.0, true, false, group: "Memory and disk"), new SheetColumn(C.Peak, "Most in memory", 110.0, true, false, group: "Memory and disk"), new SheetColumn(C.Commit, "Promised memory", 116.0, true, false, group: "Memory and disk"),
		new SheetColumn(C.Faults, "Page faults", 90.0, true, false, group: "Memory and disk"), new SheetColumn(C.GpuMemory, "Graphics memory", 112.0, true, false, group: "Memory and disk"), new SheetColumn(C.TotalRead, "Read so far", 90.0, true, false, group: "Memory and disk"),
		new SheetColumn(C.TotalWritten, "Written so far", 96.0, true, false, group: "Memory and disk"), new SheetColumn(C.Reads, "Reads", 80.0, true, false, group: "Memory and disk"), new SheetColumn(C.Writes, "Writes", 80.0, true, false, group: "Memory and disk"),
		new SheetColumn(C.Company, "Company", 150.0, first: false, group: "Program"), new SheetColumn(C.Version, "Version", 100.0, first: false, group: "Program"), new SheetColumn(C.Path, "Where it lies", 300.0, first: false, group: "Program"), new SheetColumn(C.Command, "Command line", 340.0, first: false, group: "Program"),
		new SheetColumn(C.Package, "Package", 220.0, first: false, group: "Program"), new SheetColumn(C.Bits, "Kind", 56.0, first: false, group: "Program"), new SheetColumn(C.Services, "Services in it", 220.0, first: false, group: "Program"),
		new SheetColumn(C.Session, "Session", 66.0, true, false, group: "Rights"), new SheetColumn(C.Level, "Rights level", 90.0, first: false, group: "Rights"), new SheetColumn(C.Elevated, "Administrator", 96.0, first: false, group: "Rights"), new SheetColumn(C.Guard, "Protected", 110.0, first: false, group: "Rights"), new SheetColumn(C.Parent, "Started by", 130.0, first: false, group: "Rights")
	};

	private readonly struct Line
	{
		internal readonly Proc P;
		internal readonly int Depth, Branch;
		internal Line(Proc p, int depth, int branch) { P = p; Depth = depth; Branch = branch; }
	}

	private sealed class Source : SheetSource
	{
		internal readonly List<Line> Lines = new List<Line>();
		internal readonly Dictionary<object, int> Places = new Dictionary<object, int>();
		private readonly ProcessesPage _p;
		internal Source(ProcessesPage p) => _p = p;
		internal override int Count => Lines.Count;
		internal override string Text(int row, int column) => TextOf(Lines[row].P, (C)column, _p);
		internal override object Key(int row) => Lines[row].P.Key;
		internal override int IndexOf(object key) => Places.TryGetValue(key, out int i) ? i : -1;
		internal override bool Icons => true;
		internal override ImageSource? Icon(int row) => _p.W.IconOf(Lines[row].P.Facts.Path);
		internal override int Depth(int row) => Lines[row].Depth;
		internal override int Branch(int row) => Lines[row].Branch;
		internal override int Tint(int row) => Lines[row].P.Gone ? 2 : ProcessModel.Came(Lines[row].P, Environment.TickCount64) ? 1 : 0;
		internal override SheetTone Tone(int row, int column)
		{
			Proc p = Lines[row].P;
			return p.Row.Suspended ? SheetTone.Quiet : p.Hung && (C)column is C.Status or C.Name && p.Hung ? SheetTone.Bad : (C)column is C.Name or C.Cpu or C.Memory or C.Gpu or C.Io or C.Net or C.Status ? SheetTone.Ink : SheetTone.Quiet;
		}
		internal override double Heat(int row, int column)
		{
			Proc p = Lines[row].P;
			return p.Row.Pid == 0u ? 0.0 : (C)column switch { C.Cpu => p.Cpu, C.Gpu => p.Gpu, C.Memory => p.Row.Private / _p._allMemory * 3.0, C.Io => p.Io / 209715200.0, C.Net => p.Net / 52428800.0, _ => 0.0 };
		}
	}

	private readonly ProcessModel _model = new ProcessModel();

	private readonly Source _source;

	private readonly Sheet _sheet;

	private readonly ProcessPane _pane;

	private readonly RowDefinition _paneRow = new RowDefinition { Height = new GridLength(0.0) };

	private readonly GridSplitter _split;

	private readonly ToggleButton _tree, _mine, _inside;

	private readonly HashSet<(uint, long)> _closed = new HashSet<(uint, long)>();

	private readonly double _allMemory = Math.Max(1.0, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);

	private uint _show;   // the process somebody asked for, until it is found

	private int _showFor;

	private bool _asTree = true;

	internal ProcessModel Model => _model;

	internal ProcessesPage(ActivityWindow w) : base(w)
	{
		DockPanel d = Tools();
		_tree = Chip(d, "Tree", true, on => SetTree(on));
		_mine = Chip(d, "Mine", ActivityWindow.Kept("mine") == "1", delegate(bool on) { ActivityWindow.Keep("mine", on ? "1" : null); Fill(); });
		_mine.ToolTip = "Only what runs in your name";
		_inside = Chip(d, "Details below", false, OpenPane);
		Tool(d, 0xE8FD, "Columns", () => _sheet!.ColumnsMenu().IsOpen = true, right: true);
		Button aim = Tool(d, 0xE7B7, "Hold and let go over a window, to find its process", delegate { }, right: true);
		aim.PreviewMouseLeftButtonDown += Aim;
		Tool(d, 0xE721, "Who uses this file?", () => W.Open("Find"), right: true);

		_source = new Source(this);
		_sheet = new Sheet(Pal, _source, Columns(), "Processes") { Up = true, Tree = true };
		Keep(_sheet, "processes");
		_sheet.Sorted = delegate
		{
			// sorted by a number the tree has no meaning any more; sorted by name it comes back
			bool tree = _sheet.Sort == (int)C.Name && ActivityWindow.Kept("list") != "1";
			if (tree != _asTree)
			{
				_asTree = tree;
				_tree!.IsChecked = tree;
			}
			Fill();
		};
		_sheet.Margin = Edge;
		_sheet.Menu = Menu;
		_sheet.Branched = i => Branch(_source.Lines[i].P);
		_sheet.Opened = delegate { if (_inside.IsChecked != true) { _inside.IsChecked = true; OpenPane(true); } };
		_sheet.Chosen = delegate { _pane!.Of(One); W.TellFoot(); };
		_asTree = _sheet.Sort == (int)C.Name && ActivityWindow.Kept("list") != "1";
		_tree.IsChecked = _asTree;

		Grid two = new Grid();
		two.RowDefinitions.Add(new RowDefinition { MinHeight = 100.0 });
		two.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		two.RowDefinitions.Add(_paneRow);
		two.Children.Add(_sheet);
		_split = new GridSplitter { Height = 9.0, HorizontalAlignment = HorizontalAlignment.Stretch, ResizeDirection = GridResizeDirection.Rows, ResizeBehavior = GridResizeBehavior.PreviousAndNext, Background = Brushes.Transparent, Focusable = false, Visibility = Visibility.Collapsed, Template = SplitTemplate() };
		_split.DragCompleted += delegate { ActivityWindow.Keep("pane", Math.Round(_paneRow.ActualHeight).ToString()); };
		SetRow(_split, 1);
		two.Children.Add(_split);
		_pane = new ProcessPane(w, this) { Visibility = Visibility.Collapsed };
		SetRow(_pane, 2);
		two.Children.Add(_pane);
		SetRow(two, 1);
		Children.Add(two);
		if (ActivityWindow.Kept("inside") == "1")
		{
			_inside.IsChecked = true;
			OpenPane(true);
		}
	}

	private ControlTemplate SplitTemplate()
	{
		ControlTemplate t = new ControlTemplate(typeof(GridSplitter));
		FrameworkElementFactory g = new FrameworkElementFactory(typeof(Border));
		g.SetValue(Border.BackgroundProperty, Brushes.Transparent);
		FrameworkElementFactory line = new FrameworkElementFactory(typeof(Border));
		line.SetValue(Border.BackgroundProperty, Pal.Separator);
		line.SetValue(HeightProperty, 1.0);
		line.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
		g.AppendChild(line);
		t.VisualTree = g;
		t.Seal();
		return t;
	}

	private void OpenPane(bool on)
	{
		_paneRow.Height = new GridLength(on ? Math.Clamp(double.TryParse(ActivityWindow.Kept("pane"), out double h) ? h : 270.0, 120.0, 900.0) : 0.0);
		_paneRow.MinHeight = on ? 120.0 : 0.0;
		_split.Visibility = _pane.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
		ActivityWindow.Keep("inside", on ? "1" : null);
		_pane.Of(on ? One : null);
	}

	private void SetTree(bool on)
	{
		ActivityWindow.Keep("list", on ? null : "1");
		_asTree = on;
		if (on)
		{
			_sheet.Sort = (int)C.Name;
			_sheet.Up = true;
		}
		_sheet.Release();
		Fill();
	}

	private void Branch(Proc p)
	{
		if (!_closed.Remove(p.Key))
		{
			_closed.Add(p.Key);
		}
		Fill();
	}

	// ---- reading

	private Proc? One => _sheet.Focused is ValueTuple<uint, long> k && _model.All.TryGetValue(k, out Proc? p) ? p : null;

	internal List<Proc> Chosen => _sheet.Selected.OfType<(uint, long)>().Select(k => _model.All.GetValueOrDefault(k)).Where(p => p != null).Select(p => p!).ToList();

	internal override void Enter()
	{
		_sheet.Focusable.Focus();
		First();
	}

	protected override bool ReadsAhead => true;

	internal override void Leave() => _model.Net.Wanted = false;

	private bool Has(params C[] any) => any.Any(c => _sheet.Of((int)c)?.Shown == true);

	internal override void Tick()
	{
		bool gpu = Has(C.Gpu, C.GpuMemory) || _pane.IsVisible, net = Has(C.Net) && (!Slipstream.Playing || W.IsActive), objects = Has(C.Users, C.Gdis), eco = Has(C.Eco);
		_model.Net.Wanted = net;   // (it listens to every packet: not behind a game)
		Ask(() => _model.Read(gpu, net, objects, eco), Take);
	}

	internal void Take(ProcessModel.Sample s)
	{
		_model.Take(s);
		Fill();
		if (_show != 0u && !s.Unfinished && --_showFor <= 0)
		{
			W.Say("The process " + _show + " has ended.");
			_show = 0u;
		}
		_pane.Tick();
		W.TellFoot();
		if (s.Unfinished)
		{
			Tick();
		}
	}

	protected override void Searched() => Fill();

	private bool Fits(Proc p) => (_mine.IsChecked != true || p.Facts.User.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase))
		&& (Wanted.Length == 0 || Any(p.Name) || p.Row.Pid.ToString() == Wanted || Any(p.Facts.About) || Any(p.Facts.Company) || Any(p.Facts.Command) || Any(p.Services) || Any(p.Facts.User));

	private bool Any(string text) => text.Contains(Wanted, StringComparison.CurrentCultureIgnoreCase);

	private void Fill()
	{
		if (_model.All.Count == 0)
		{
			return;
		}
		if (_show != 0u && _model.All.Values.FirstOrDefault(p => p.Row.Pid == _show && !p.Gone) is Proc wanted)
		{
			if (!Fits(wanted) && Wanted.Length > 0 && IsVisible)
			{
				W.Search("");   // (it comes here again)
				return;
			}
			_show = 0u;
			Dictionary<uint, Proc> by = ByPid();
			for (Proc? up = _model.ParentOf(wanted, by); up != null; up = _model.ParentOf(up, by))
			{
				_closed.Remove(up.Key);
			}
			_sheet.Select(wanted.Key, false);
			Arrange();
			_sheet.Show(_source.IndexOf(wanted.Key));
			return;
		}
		Arrange();
	}

	private Dictionary<uint, Proc> ByPid()
	{
		Dictionary<uint, Proc> d = new Dictionary<uint, Proc>();
		foreach (Proc p in _model.All.Values)
		{
			if (!d.TryGetValue(p.Row.Pid, out Proc? had) || had.Gone)
			{
				d[p.Row.Pid] = p;
			}
		}
		return d;
	}

	private void Arrange()
	{
		C by = (C)_sheet.Sort;
		bool tree = _asTree && Wanted.Length == 0 && _mine.IsChecked != true;
		List<Proc> sorted = ActivityWindow.Ordered(_model.All.Values.Where(Fits), _sheet.Up, p => Value(p, by), p => p.Row.Pid.ToString("D10"));
		if (_sheet.Steady)
		{
			sorted = sorted.OrderBy(p => _source.IndexOf(p.Key) is int i && i >= 0 ? i : int.MaxValue).ToList();
		}
		_source.Lines.Clear();
		if (tree)
		{
			Dictionary<uint, Proc> pids = ByPid();
			Dictionary<(uint, long), List<Proc>> under = new Dictionary<(uint, long), List<Proc>>();
			List<Proc> roots = new List<Proc>();
			foreach (Proc p in sorted)
			{
				if (_model.ParentOf(p, pids) is Proc up)
				{
					(under.TryGetValue(up.Key, out List<Proc>? l) ? l : under[up.Key] = new List<Proc>()).Add(p);
				}
				else
				{
					roots.Add(p);
				}
			}
			void Put(Proc p, int depth)
			{
				bool has = under.TryGetValue(p.Key, out List<Proc>? l), open = !_closed.Contains(p.Key);
				_source.Lines.Add(new Line(p, depth, has ? open ? 2 : 1 : 0));
				if (has && open && depth < 40)
				{
					foreach (Proc c in l!)
					{
						Put(c, depth + 1);
					}
				}
			}
			foreach (Proc p in roots)
			{
				Put(p, 0);
			}
		}
		else
		{
			_source.Lines.AddRange(sorted.Select(p => new Line(p, 0, 0)));
		}
		_source.Places.Clear();
		for (int i = 0; i < _source.Lines.Count; i++)
		{
			_source.Places[_source.Lines[i].P.Key] = i;
		}
		_sheet.Tree = tree;
		_sheet.Forget(k => k is not ValueTuple<uint, long> key || !_source.Places.ContainsKey(key));   // (also those a search hides: nothing happens to what is not seen)
		_sheet.Refresh();
	}

	internal void ShowPid(uint pid)
	{
		_show = pid;
		_showFor = 2;
		if (_mine.IsChecked == true)
		{
			_mine.IsChecked = false;
		}
		Fill();
		Tick();
	}

	// ---- words

	private static IComparable Value(Proc p, C c) => c switch
	{
		C.Pid => p.Row.Pid, C.Cpu => p.Cpu, C.Memory => p.Row.Private, C.Gpu => p.Gpu, C.GpuMemory => p.GpuMemory, C.Net => p.Net, C.Io => p.Io, C.Priority => p.Row.BasePriority, C.Threads => p.Row.Threads, C.Handles => p.Row.Handles,
		C.WorkingSet => p.Row.WorkingSet, C.Peak => p.Row.PeakWorkingSet, C.Commit => p.Row.Commit, C.CpuTime => p.Row.CpuTime, C.Started => p.Row.Started, C.Session => p.Row.Session, C.TotalRead => p.Row.Read, C.TotalWritten => p.Row.Written,
		C.Reads => p.Row.Reads, C.Writes => p.Row.Writes, C.Faults => p.Row.Faults, C.Users => p.Users, C.Gdis => p.Gdis, C.Cycles => p.Row.Cycles, _ => TextOf(p, c, null)
	};

	private static string Share(double v) => v < 0.0005 ? "" : v < 0.0995 ? (v * 100.0).ToString("0.0") + " %" : (v * 100.0).ToString("0") + " %";

	private static string Speed(double v) => v < 102.4 ? "" : v < 1048576.0 ? (v / 1024.0).ToString(v < 10240.0 ? "0.0" : "0") + " KB/s" : (v / 1048576.0).ToString("0.0") + " MB/s";

	private static string Bytes(long v) => v == 0L ? "" : v < 1048576L ? (v / 1024.0).ToString("0") + " KB" : ActivityModel.Size(v);

	private static string Number(long v) => v == 0L ? "" : v.ToString("N0");

	internal static string TextOf(Proc p, C c, ProcessesPage? page) => c switch
	{
		C.Name => p.Name,
		C.Pid => p.Row.Pid.ToString(),
		C.Cpu => Share(p.Cpu),
		C.Memory => Bytes(p.Row.Private),
		C.Gpu => Share(p.Gpu),
		C.GpuMemory => Bytes(p.GpuMemory),
		C.Net => Speed(p.Net),
		C.Io => Speed(p.Io),
		C.Status => p.Gone ? "Ended" : p.Row.Suspended ? "Suspended" : p.Hung ? "Not responding" : "Running",
		C.User => p.Facts.User,
		C.About => p.Services.Length > 0 && p.Row.Name.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase) ? p.Services : p.Facts.About,
		C.Priority => p.Row.Pid == 0u ? "" : ProcessActs.PriorityName(p.Row.BasePriority),
		C.Threads => Number(p.Row.Threads),
		C.Handles => Number(p.Row.Handles),
		C.WorkingSet => Bytes(p.Row.WorkingSet),
		C.Peak => Bytes(p.Row.PeakWorkingSet),
		C.Commit => Bytes(p.Row.Commit),
		C.CpuTime => TimeSpan.FromTicks(p.Row.CpuTime) is TimeSpan t && t.TotalHours >= 1.0 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}.{t.Milliseconds / 100}",
		C.Started => p.Row.Started <= 0L ? "" : DateTime.FromFileTime(p.Row.Started) is DateTime d && d.Date == DateTime.Today ? d.ToString("HH:mm:ss") : d.ToString("d MMM HH:mm"),
		C.Parent => p.Row.Parent == 0u ? "" : page?._model.All.Values.FirstOrDefault(q => q.Row.Pid == p.Row.Parent && q.Row.Started <= p.Row.Started)?.Name is string n ? n + " (" + p.Row.Parent + ")" : p.Row.Parent.ToString(),
		C.Session => p.Row.Session.ToString(),
		C.Level => p.Facts.Level,
		C.Elevated => p.Facts.Elevated ? "Yes" : "",
		C.Bits => p.Facts.Bits,
		C.Company => p.Facts.Company,
		C.Version => p.Facts.Version,
		C.Package => p.Facts.Package,
		C.Guard => p.Facts.Guard,
		C.Command => p.Facts.Command,
		C.Path => p.Facts.Path ?? "",
		C.Services => p.Services,
		C.TotalRead => Bytes(p.Row.Read),
		C.TotalWritten => Bytes(p.Row.Written),
		C.Reads => Number(p.Row.Reads),
		C.Writes => Number(p.Row.Writes),
		C.Faults => Number(p.Row.Faults),
		C.Users => Number(p.Users),
		C.Gdis => Number(p.Gdis),
		C.Eco => p.Eco ? "On" : "",
		_ => Number(p.Row.Cycles)
	};

	internal override string Foot
	{
		get
		{
			List<Proc> live = _model.All.Values.Where(p => !p.Gone && p.Row.Pid != 0u).ToList(), some = Chosen;
			if (some.Count > 1)
			{
				return some.Count + " chosen  ·  " + ActivityModel.Size(some.Sum(p => p.Row.Private)) + "  ·  " + ActivityModel.Percent(some.Sum(p => p.Cpu));
			}
			return live.Count + " processes  ·  " + live.Sum(p => p.Row.Threads).ToString("N0") + " threads  ·  " + live.Sum(p => p.Row.Handles).ToString("N0") + " handles  ·  processor " + ActivityModel.Percent(Math.Clamp(1.0 - _model.Idle, 0.0, 1.0));
		}
	}

	// ---- acting

	internal override bool OnKey(KeyEventArgs e)
	{
		if (e.Key == Key.Delete && _sheet.HasKeys)
		{
			EndThem((Keyboard.Modifiers & ModifierKeys.Shift) != 0);
			return true;
		}
		return false;
	}

	// family: with everything they started.
	private void EndThem(bool family)
	{
		List<Proc> them = Chosen.Where(p => !p.Gone).ToList();
		if (them.Count == 0)
		{
			return;
		}
		if (family)
		{
			them = them.SelectMany(p => ProcessActs.Family(p, _model.All.Values)).Distinct().ToList();
		}
		List<Proc> never = them.Where(p => ProcessActs.CareOf(p) == ProcessActs.Care.Never).ToList(), windows = them.Where(p => ProcessActs.CareOf(p) == ProcessActs.Care.PartOfWindows).ToList();
		them = them.Except(never).ToList();
		if (them.Count == 0)
		{
			W.Say(never[0].Launcher ? "This is the launcher itself. It can be started again from the menu of its bar." : never[0].Name + " cannot be ended: Windows would stop with it.");
			return;
		}
		string who = them.Count == 1 ? them[0].Name : them.Count + " processes", names = Names(them);
		void Now()
		{
			int n = them.Count(ProcessActs.End);
			Logger.Log($"Activity: ended {n} of {them.Count}: {string.Join(", ", them.Take(12).Select(p => p.Name))}");
			W.Say(n == them.Count ? who + (them.Count == 1 ? " was ended." : " were ended.") : n == 0 ? "Windows did not let " + who + " be ended." : n + " of " + them.Count + " were ended.");
			Tick();
		}
		W.Confirm("End " + names + "? What is not saved there is lost." + (windows.Count > 0 ? " " + Names(windows) + (windows.Count == 1 ? " is" : " are") + " part of Windows: something may stop working until the next start." : ""), them.Count == 1 ? "End" : "End all " + them.Count, Now);
	}

	// "a.exe", "a.exe and b.exe", "a.exe, b.exe, c.exe and 4 more"
	internal static string Names(List<Proc> them) => Names(them.Select(p => p.Name));

	internal static string Names(IEnumerable<string> them)
	{
		List<(string Name, int Count)> l = them.GroupBy(p => p).Select(g => (g.Key, g.Count())).ToList();
		string One((string Name, int Count) x) => x.Count == 1 ? x.Name : x.Name + " (" + x.Count + ")";
		int left = l.Skip(3).Sum(x => x.Count);
		return l.Count == 1 ? One(l[0]) : left > 0 ? string.Join(", ", l.Take(3).Select(One)) + " and " + left + " more" : string.Join(", ", l.Take(l.Count - 1).Select(One)) + " and " + One(l[^1]);
	}

	// them: the ones the question or the menu was about, whatever has been chosen since. Not on the UI thread: a big program
	// takes a while to give memory back.
	private void Each(List<Proc> them, string done, Func<Proc, bool> act)
	{
		them = them.Where(p => !p.Gone).ToList();
		if (them.Count == 0)
		{
			W.Say("It has ended.");
			return;
		}
		Task.Run(delegate
		{
			int n = them.Count(act);
			Logger.Log("Activity: " + done + " (" + n + " of " + them.Count + ": " + string.Join(", ", them.Take(8).Select(p => p.Name)) + ")");
			W.Dispatcher.BeginInvoke((Action)delegate
			{
				W.Say(n == them.Count ? done : n == 0 ? "Windows did not allow it." : "Done for " + n + " of " + them.Count + ".");
				Tick();
			});
		});
	}

	internal ContextMenu? Menu()
	{
		List<Proc> them = Chosen;
		if (them.Count == 0)
		{
			return null;
		}
		Proc p = One ?? them[0];
		bool one = them.Count == 1, never = them.All(x => ProcessActs.CareOf(x) == ProcessActs.Care.Never), gone = p.Gone;
		ContextMenu m = MenuOf();
		if (one && p.Shown)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Go to its window", 0xE8A7, delegate { ActivityWindow.GoTo(new[] { p.Row.Pid }); }));
			m.Items.Add(TaskbarContextMenu.Leaf("Ask it to close", delegate { SlipstreamEase.AskToClose(new[] { p.Row.Pid }); }, !p.Launcher));
		}
		m.Items.Add(TaskbarContextMenu.Leaf(one ? "End" : "End all " + them.Count, 0xE711, delegate { EndThem(false); }));
		m.Items.Add(TaskbarContextMenu.Leaf("End with all it started", delegate { EndThem(true); }, !never));
		m.Items.Add(TaskbarContextMenu.Leaf("Restart", delegate { Again(p); }, one && !never && p.Facts.Path != null && !p.Facts.Windows && p.Facts.Package.Length == 0 && p.Services.Length == 0));
		bool still = them.All(x => x.Row.Suspended);
		m.Items.Add(TaskbarContextMenu.Leaf(still ? "Let it go on" : "Suspend", delegate { Hold(them, !still); }, still || !never));
		m.Items.Add(TaskbarContextMenu.Sep());
		uint now = ProcessActs.PriorityOf(p);
		m.Items.Add(TaskbarContextMenu.Sub("Priority", ProcessActs.Priorities.Select(x => (object)Checked(x.Name, one && now == x.Class, delegate { SetPriority(them, x.Name, x.Class); })).ToArray()));
		if (one)
		{
			MenuItem cores = TaskbarContextMenu.Sub("Processors", Cores(p));
			m.Items.Add(cores);
		}
		bool eco = them.Take(64).All(x => SlipstreamEase.StateOf(x.Row.Pid).Eco);
		m.Items.Add(Checked("Efficiency mode", eco, delegate { Each(them, eco ? "Efficiency mode is off." : "Efficiency mode is on.", x => { SlipstreamEase.SetCalm(x.Row.Pid, x.Row.Started, !eco); return SlipstreamEase.StateOf(x.Row.Pid).Eco != eco; }); }));
		m.Items.Add(TaskbarContextMenu.Leaf("Give back unused memory", delegate { Each(them, "It gave back the memory it was not using.", ProcessActs.Trim); }));
		m.Items.Add(TaskbarContextMenu.Sep());
		if (one)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("What is inside", delegate { _inside.IsChecked = true; OpenPane(true); }));
			m.Items.Add(TaskbarContextMenu.Leaf("Its live events", delegate { W.ShowEvents(p.Row.Pid, p.Name); }));
			if (p.Facts.Path is string path)
			{
				m.Items.Add(TaskbarContextMenu.Leaf("Open file location", 0xE838, delegate { ShellLaunch.Run(delegate { FileShell.RevealInExplorer(path); }); }));
				m.Items.Add(TaskbarContextMenu.Leaf("Properties", delegate { ShellLaunch.Run(delegate { FileShell.Properties(path); }); }));
			}
			m.Items.Add(TaskbarContextMenu.Sub("Copy", TaskbarContextMenu.Leaf("Name", delegate { CopyText(p.Name); }), TaskbarContextMenu.Leaf("ID", delegate { CopyText(p.Row.Pid.ToString()); }), TaskbarContextMenu.Leaf("Path", delegate { CopyText(p.Facts.Path ?? ""); }, p.Facts.Path != null), TaskbarContextMenu.Leaf("Command line", delegate { CopyText(p.Facts.Command); }, p.Facts.Command.Length > 0), TaskbarContextMenu.Leaf("The whole line", _sheet.Copy)));
			m.Items.Add(TaskbarContextMenu.Leaf("Search online", delegate { ActivityWindow.SearchOnline(p.Name + " " + p.Facts.About); }));
			m.Items.Add(TaskbarContextMenu.Sub("Memory in a file (dump)", TaskbarContextMenu.Leaf("Small", delegate { Dump(p, false); }), TaskbarContextMenu.Leaf("Everything", delegate { Dump(p, true); })));
		}
		else
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Copy the lines", _sheet.Copy));
		}
		if (gone)
		{
			foreach (MenuItem i in m.Items.OfType<MenuItem>())
			{
				i.IsEnabled = false;
			}
		}
		return m;
	}

	private void Hold(List<Proc> them, bool on)
	{
		void Now() => Each(them, on ? "Suspended: it stands still until you let it go on." : "It goes on.", x => ProcessActs.Suspend(x, on));
		Proc? part = on ? them.FirstOrDefault(x => ProcessActs.CareOf(x) != ProcessActs.Care.None) : null;
		if (part != null)
		{
			W.Confirm(part.Name + " is part of Windows. While it stands still, something may stop answering.", "Suspend", Now);
		}
		else
		{
			Now();
		}
	}

	private void SetPriority(List<Proc> them, string name, uint cls)
	{
		void Now() => Each(them, "Priority: " + name.ToLowerInvariant() + ".", x => ProcessActs.SetPriority(x, cls));
		if (cls == 0x100u)
		{
			W.Confirm("At realtime priority a busy program can leave nothing for the mouse and the keyboard. It is about " + Names(them) + ".", "Realtime", Now);
		}
		else
		{
			Now();
		}
	}

	private object[] Cores(Proc p)
	{
		(ulong mine, ulong all) = ProcessActs.Processors(p);
		List<object> items = new List<object>();
		ulong set = mine;
		items.Add(TaskbarContextMenu.Leaf("All", delegate { Each(new List<Proc> { p }, "It may use every processor.", x => ProcessActs.SetProcessors(x, all)); }, all != 0uL));
		items.Add(TaskbarContextMenu.Sep());
		for (int i = 0; i < 64; i++)
		{
			ulong bit = 1uL << i;
			if ((all & bit) == 0uL)
			{
				continue;
			}
			MenuItem c = null!;
			c = Checked("Processor " + i, (mine & bit) != 0uL, delegate
			{
				ulong next = set ^ bit;
				if (next != 0uL && ProcessActs.SetProcessors(p, next))
				{
					set = next;
				}
				c.IsChecked = (set & bit) != 0uL;
			});
			c.StaysOpenOnClick = true;
			items.Add(c);
		}
		return items.ToArray();
	}

	private void Again(Proc p)
	{
		string path = p.Facts.Path!, args = ProcessActs.ArgumentsOf(p.Facts.Command);
		W.Confirm("End " + p.Name + " and open it again? What is not saved there is lost.", "Restart", delegate
		{
			if (!ProcessActs.End(p))
			{
				W.Say("Windows did not let " + p.Name + " be ended.");
				return;
			}
			Logger.Log("Activity: restarted " + p.Name);
			ShellLaunch.Run(delegate
			{
				try
				{
					Process.Start(new ProcessStartInfo(path, args) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) ?? "" })?.Dispose();
				}
				catch (Exception ex)
				{
					Logger.Log("Activity: it did not open again: " + ex.Message);
					W.Dispatcher.BeginInvoke((Action)delegate { W.Say(p.Name + " was ended, but it did not open again: " + ex.Message); });
				}
			});
			Tick();
		});
	}

	private void Dump(Proc p, bool whole)
	{
		W.Say("Writing the memory of " + p.Name + "…");
		Task.Run(delegate
		{
			string? file = ProcessActs.Dump(p, whole, out string error);
			W.Dispatcher.BeginInvoke((Action)delegate
			{
				W.Say(file != null ? "Written: " + file : "It did not work: " + error);
				if (file != null)
				{
					ShellLaunch.Run(delegate { FileShell.RevealInExplorer(file); });
				}
			});
		});
	}

	// ---- the process of a window: hold, move, let go

	private void Aim(object sender, MouseButtonEventArgs e)
	{
		Button b = (Button)sender;
		uint found = 0u;
		void Move(object s, MouseEventArgs a)
		{
			GetCursorPos(out Spot at);
			GetWindowThreadProcessId(WindowFromPoint(at), out uint pid);
			if (pid != found)
			{
				found = pid;
				W.Say(pid == 0u ? "" : W.NameOf(pid, out _) + "  ·  " + pid);
			}
		}
		void Up(object s, MouseButtonEventArgs a)
		{
			a.Handled = true;
			b.ReleaseMouseCapture();
		}
		void Lost(object s, MouseEventArgs a)
		{
			b.PreviewMouseMove -= Move;
			b.PreviewMouseLeftButtonUp -= Up;
			b.LostMouseCapture -= Lost;
			b.Cursor = Cursors.Arrow;
			if (found != 0u && found != (uint)Environment.ProcessId)
			{
				ShowPid(found);
			}
		}
		b.PreviewMouseMove += Move;
		b.PreviewMouseLeftButtonUp += Up;
		b.LostMouseCapture += Lost;
		b.Cursor = Cursors.Cross;
		Mouse.Capture(b);
		e.Handled = true;
	}

	internal override void End()
	{
		_model.Dispose();
		_pane.Done();
	}

	// ---- tests

	internal bool QaWhole => _model.All.Count > 0 && _model.All.Values.All(p => p.Facts != Proc.Nothing || p.Gone);

	internal int QaLines => _source.Lines.Count;

	internal string QaText(uint pid, C c) => _model.All.Values.FirstOrDefault(p => p.Row.Pid == pid) is Proc p ? TextOf(p, c, this) : "?";

	internal int QaDepth(uint pid) => _source.Lines.FindIndex(l => l.P.Row.Pid == pid) is int i && i >= 0 ? _source.Lines[i].Depth : -1;

	internal ProcessPane QaPane { get { _inside.IsChecked = true; OpenPane(true); return _pane; } }

	private struct Spot { public int X, Y; }

	[DllImport("user32.dll")] private static extern bool GetCursorPos(out Spot p);
	[DllImport("user32.dll")] private static extern nint WindowFromPoint(Spot p);
	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint w, out uint pid);
}
