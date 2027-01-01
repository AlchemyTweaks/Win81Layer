#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Win81Layer;

// What is inside one process: who made it and started it, its curves, threads, loaded files, open handles, connections and
// surroundings. The deep looks are taken by a helper (Inspector), once, when they are asked for.
internal sealed class ProcessPane : Grid
{
	internal enum Tab { Overview, Graphs, Threads, Modules, Handles, Connections, Environment }

	private enum T { Id, Cpu, Name, Start, State, Switches, Time }

	private enum M { Name, About, Company, Version, Size, At, Path }

	private enum H { Type, Name, Handle, Access }

	private enum N { Protocol, Local, Remote, State }

	private enum V { Name, Value }

	private sealed class ThreadRow
	{
		internal uint Id;
		internal double Cpu, Switches;
		internal string Name = "", Start = "", State = "";
		internal long Time;
	}

	private static readonly string[] Names = { "Overview", "Graphs", "Threads", "Loaded files", "Handles", "Connections", "Environment" };

	private readonly ActivityWindow _w;

	private readonly ProcessesPage _page;

	private readonly HubPalette _pal;

	private readonly Button[] _tabs = new Button[7];

	private readonly Border _body = new Border();

	private readonly TextBlock _who;

	private readonly ToggleButton _nameless;

	private readonly Button _again;

	private Proc? _p;

	private Tab _tab;

	private int _turn;   // answers to an older question are thrown away

	private Sheet? _sheet;

	private Action<string>? _filter;

	private ListSource<ThreadRow>? _threads;

	private readonly Dictionary<uint, (string Name, string Start)> _threadFacts = new Dictionary<uint, (string, string)>();

	private Dictionary<uint, (long Time, uint Switches)> _threadLast = new Dictionary<uint, (long, uint)>();

	private long _threadsAt;

	private readonly SystemProcessSnapshot _snap = new SystemProcessSnapshot();

	private bool _snapBusy, _done;

	private System.Threading.CancellationTokenSource? _asking;   // the helper at work for what is shown

	private long _askedAt = long.MinValue / 2;

	private readonly ActivityLine[] _lines = new ActivityLine[4];

	private readonly TextBlock[] _values = new TextBlock[4];

	internal ProcessPane(ActivityWindow w, ProcessesPage page)
	{
		_w = w;
		_page = page;
		_pal = w.Palette;
		RowDefinitions.Add(new RowDefinition { Height = new GridLength(34.0) });
		RowDefinitions.Add(new RowDefinition());
		DockPanel d = new DockPanel { LastChildFill = true, Margin = new Thickness(4.0, 0.0, 4.0, 0.0) };
		for (int i = 0; i < Names.Length; i++)
		{
			Tab t = (Tab)i;
			_tabs[i] = w.Soft(w.Text(Names[i], 12.5, _pal.Ink2), Names[i], () => Choose(t));
			_tabs[i].Height = 28.0;
			_tabs[i].MinWidth = 0.0;
			DockPanel.SetDock(_tabs[i], Dock.Left);
			d.Children.Add(_tabs[i]);
		}
		TextBlock g = w.Text("\uE72C", 12.0, _pal.Ink2, ActivityWindow.Glyphs);
		_again = w.Soft(g, "Read it again", Fill);
		_again.ToolTip = "Read it again";
		_again.Width = 30.0;
		_again.Height = 28.0;
		DockPanel.SetDock(_again, Dock.Right);
		d.Children.Add(_again);
		_nameless = w.Chip("Without a name too", false, delegate { Fill(); });
		DockPanel.SetDock(_nameless, Dock.Right);
		d.Children.Add(_nameless);
		_who = w.Text("", 12.5, _pal.Ink2);
		_who.HorizontalAlignment = HorizontalAlignment.Right;
		_who.Margin = new Thickness(12.0, 0.0, 8.0, 0.0);
		d.Children.Add(_who);
		Children.Add(d);
		_body.Margin = ActivityPage.Edge;
		SetRow(_body, 1);
		Children.Add(_body);
		Mark();
	}

	private void Mark()
	{
		for (int i = 0; i < _tabs.Length; i++)
		{
			((TextBlock)_tabs[i].Content).Foreground = i == (int)_tab ? _pal.Ink : _pal.Ink2;
			_tabs[i].Background = i == (int)_tab ? _pal.Pressed : Brushes.Transparent;
		}
		_nameless.Visibility = _tab == Tab.Handles ? Visibility.Visible : Visibility.Collapsed;
		_again.Visibility = _tab is Tab.Modules or Tab.Handles or Tab.Environment ? Visibility.Visible : Visibility.Collapsed;
	}

	internal void Choose(Tab t)
	{
		_tab = t;
		Mark();
		Fill();
	}

	internal void Of(Proc? p)
	{
		if (p == _p && p != null)
		{
			return;
		}
		_p = p;
		_threadFacts.Clear();
		_threadLast.Clear();
		_threadsAt = 0L;
		Fill();
	}

	private void Fill()
	{
		int turn = ++_turn;
		_asking?.Cancel();
		_asking = null;
		_sheet = null;
		_threads = null;
		_filter = null;
		_body.Child = null;
		_who.Text = _p == null ? "" : _p.Name + "  ·  " + _p.Row.Pid;
		if (_p == null || Visibility != Visibility.Visible)
		{
			_body.Child = Hint("Choose a process above.");
			return;
		}
		Proc p = _p;
		switch (_tab)
		{
			case Tab.Overview: Overview(p, turn); break;
			case Tab.Graphs: Graphs(p); break;
			case Tab.Threads: Threads(p, turn); break;
			case Tab.Modules: Modules(p, turn); break;
			case Tab.Handles: Handles(p, turn); break;
			case Tab.Connections: Connections(p); break;
			default: Surroundings(p, turn); break;
		}
	}

	internal void Tick()
	{
		if (_p == null || !IsVisible || _p.Gone)
		{
			return;
		}
		if (_tab == Tab.Graphs)
		{
			Curves(_p);
		}
		else if (_tab == Tab.Threads)
		{
			ReadThreads(_p, _turn);
		}
		else if (_tab == Tab.Connections)
		{
			Connections(_p);
		}
	}

	private TextBlock Hint(string text)
	{
		TextBlock t = _w.Text(text, 13.0, _pal.Ink2);
		t.HorizontalAlignment = HorizontalAlignment.Center;
		return t;
	}

	private Sheet Put(SheetSource source, SheetColumn[] columns, string name, string keep)
	{
		Sheet s = new Sheet(_pal, source, columns, name) { Up = true };
		s.Layout = ActivityWindow.Kept(keep) ?? s.Layout;
		s.Changed = delegate { ActivityWindow.Keep(keep, s.Layout); };
		_sheet = s;
		_body.Child = s;
		return s;
	}

	private ContextMenu MenuOf()
	{
		ContextMenu m = new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"], PlacementTarget = this };
		TaskbarContextMenu.ApplyTheme(m);
		return m;
	}

	// ---- overview

	private void Overview(Proc p, int turn)
	{
		Grid g = new Grid { Margin = new Thickness(12.0, 4.0, 16.0, 10.0) };
		g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		g.ColumnDefinitions.Add(new ColumnDefinition());
		TextBox? Row(string name, string text)
		{
			if (text.Length == 0)
			{
				return null;
			}
			g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			TextBlock n = _w.Text(name, 12.5, _pal.Ink2);
			n.Margin = new Thickness(0.0, 3.0, 18.0, 3.0);
			n.VerticalAlignment = VerticalAlignment.Top;
			SetRow(n, g.RowDefinitions.Count - 1);
			g.Children.Add(n);
			TextBox v = new TextBox { Text = text, IsReadOnly = true, IsReadOnlyCaretVisible = false, Background = Brushes.Transparent, BorderThickness = default, Foreground = _pal.Ink, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, MinHeight = 0.0, Padding = default, Margin = new Thickness(0.0, 3.0, 0.0, 3.0), Template = PcSettingsWindow.PlainTextBoxTemplate(), FocusVisualStyle = null, IsTabStop = false };
			SetRow(v, g.RowDefinitions.Count - 1);
			SetColumn(v, 1);
			g.Children.Add(v);
			return v;
		}
		ProcFacts f = p.Facts;
		Row("What it is", string.Join("  ·  ", new[] { f.About, f.Version }.Where(s => s.Length > 0)));
		TextBox? made = Row("Made by", f.Company.Length > 0 ? f.Company : f.Path != null ? "It does not say" : "");
		Row("Where it lies", f.Path ?? "");
		Row("Command line", f.Command);
		Row("Started", p.Row.Started <= 0L ? "" : DateTime.FromFileTime(p.Row.Started).ToString("d MMMM, HH:mm:ss") + "  ·  " + Ago(DateTime.UtcNow - DateTime.FromFileTimeUtc(p.Row.Started)));
		Row("By", ProcessesPage.TextOf(p, ProcessesPage.C.Parent, _page));
		Row("Runs as", string.Join("  ·  ", new[] { f.User, f.Elevated ? "administrator" : "", f.Level.Length > 0 ? "level " + f.Level.ToLowerInvariant() : "", f.Guard, f.Bits }.Where(s => s.Length > 0)));
		Row("Services in it", p.Services);
		Row("Package", f.Package);
		_body.Child = new ScrollViewer { Template = PcSettingsWindow.HubScrollViewerTemplate, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = g };
		if (f.Path is string path && made != null)
		{
			Task.Run(async delegate
			{
				await Task.Delay(350);   // (it reads the whole file: not for a row that is only passed)
				if (turn != _turn)
				{
					return;
				}
				string who = Signer.Of(path);
				_ = Dispatcher.BeginInvoke((Action)delegate
				{
					if (turn == _turn && who.Length > 0)
					{
						made.Text += who == "Not signed" ? "  ·  not signed" : "  ·  signed: " + who;
					}
				});
			});
		}
	}

	internal static string Ago(TimeSpan t) => t.TotalMinutes < 1.0 ? "just now" : t.TotalHours < 1.0 ? (int)t.TotalMinutes + " min ago" : t.TotalDays < 1.0 ? (int)t.TotalHours + " h " + t.Minutes + " min ago" : (int)t.TotalDays + " d " + t.Hours + " h ago";

	// ---- curves

	private void Graphs(Proc p)
	{
		UniformGrid u = new UniformGrid { Rows = 1, Margin = new Thickness(0.0, 2.0, 8.0, 8.0) };
		string[] names = { "Processor", "Memory", "Read and written", "Graphics" };
		for (int i = 0; i < 4; i++)
		{
			(Border box, _values[i], _lines[i]) = _w.Tile(names[i], 0.0);
			u.Children.Add(box);
		}
		_body.Child = u;
		Curves(p);
	}

	private void Curves(Proc p)
	{
		_values[0].Text = ActivityModel.Percent(p.Cpu);
		_values[1].Text = ActivityModel.Size(p.Row.Private);
		_values[2].Text = PerfMonitor.Rate(p.Io);
		_values[3].Text = ActivityModel.Percent(p.Gpu) + (p.GpuMemory > 0L ? "  ·  " + ActivityModel.Size(p.GpuMemory) : "");
		_lines[0].Show(p.PastCpu, p.PastCount);
		_lines[1].Show(p.PastMemory, p.PastCount);
		_lines[2].Show(p.PastIo, p.PastCount);
		_lines[3].Show(p.PastGpu, p.PastCount);
	}

	// ---- threads

	private void Threads(Proc p, int turn)
	{
		_threads = new ListSource<ThreadRow>((r, c) => (T)c switch
		{
			T.Id => r.Id.ToString(), T.Cpu => r.Cpu < 0.0005 ? "" : (r.Cpu * 100.0).ToString("0.0") + " %", T.Name => r.Name, T.Start => r.Start, T.State => r.State, T.Switches => r.Switches < 0.5 ? "" : r.Switches.ToString("N0"),
			_ => TimeSpan.FromTicks(r.Time).ToString(@"h\:mm\:ss\.f")
		}, r => r.Id) { Heats = (r, c) => c == (int)T.Cpu ? r.Cpu * Environment.ProcessorCount : 0.0, Tones = (r, c) => c is (int)T.Cpu or (int)T.Start or (int)T.Name ? SheetTone.Ink : SheetTone.Quiet };
		Sheet s = Put(_threads, new[]
		{
			new SheetColumn(T.Id, "Thread", 62.0, true), new SheetColumn(T.Cpu, "Processor", 90.0, true), new SheetColumn(T.Start, "Begins in", 190.0, stretch: true), new SheetColumn(T.Name, "Name", 148.0),
			new SheetColumn(T.State, "State", 136.0), new SheetColumn(T.Switches, "Turns/s", 78.0, true), new SheetColumn(T.Time, "Time used", 92.0, true)
		}, "Threads", "threads");
		if (ActivityWindow.Kept("threads") == null)
		{
			s.Sort = (int)T.Cpu;
			s.Up = false;
		}
		s.Sorted = delegate { ArrangeThreads(_threads!.Rows); };
		s.Menu = delegate
		{
			ThreadRow? r = _threads!.One(s.Focused);
			if (r == null)
			{
				return null;
			}
			ContextMenu m = MenuOf();
			bool may = ProcessActs.CareOf(p) == ProcessActs.Care.None;
			m.Items.Add(TaskbarContextMenu.Leaf("Suspend this thread", delegate { Hold(p, r.Id, true); }, may && r.State != "Suspended"));
			m.Items.Add(TaskbarContextMenu.Leaf("Let it go on", delegate { Hold(p, r.Id, false); }, r.State == "Suspended"));
			m.Items.Add(TaskbarContextMenu.Sep());
			m.Items.Add(TaskbarContextMenu.Leaf("Copy the line", s.Copy));
			return m;
		};
		ReadThreads(p, turn);
		Deep(p, turn, "threads", delegate(List<string[]> lines)
		{
			foreach (string[] l in lines.Where(l => l.Length >= 3 && uint.TryParse(l[0], out _)))
			{
				_threadFacts[uint.Parse(l[0])] = (l[1], l[2]);
			}
			ReadThreads(p, turn);
		}, quiet: true);
	}

	private void Hold(Proc p, uint tid, bool on)
	{
		nint h = OpenThread(0x0802u, false, tid);   // suspend, and ask whose it is
		bool ok = h != 0 && GetProcessIdOfThread(h) == p.Row.Pid && (on ? SuspendThread(h) : ResumeThread(h)) != uint.MaxValue;
		if (h != 0)
		{
			CloseHandle(h);
		}
		Logger.Log($"Activity: thread {tid} of {p.Name} {(on ? "suspended" : "resumed")}: {ok}");
		_w.Say(ok ? on ? "The thread stands still." : "The thread goes on." : "Windows did not allow it.");
		ReadThreads(p, _turn);
	}

	private void ReadThreads(Proc p, int turn)
	{
		if (_snapBusy)
		{
			return;
		}
		_snapBusy = true;
		Task.Run(delegate
		{
			List<SystemProcessSnapshot.ThreadInfo> l = new List<SystemProcessSnapshot.ThreadInfo>();
			bool ok = false;
			try { ok = _snap.Refresh() && _snap.ThreadsOf(p.Row.Pid, l); }
			catch (Exception ex) { Logger.Log("Activity: threads: " + ex.Message); }
			Dispatcher.BeginInvoke((Action)delegate
			{
				_snapBusy = false;
				if (_done)
				{
					_snap.Dispose();   // the window was closed while it was being filled
					return;
				}
				if (!ok || turn != _turn || _threads == null)
				{
					return;
				}
				long now = Environment.TickCount64;
				double span = _threadsAt == 0L ? 0.0 : Math.Max(1.0, now - _threadsAt);
				_threadsAt = now;
				Dictionary<uint, (long, uint)> next = new Dictionary<uint, (long, uint)>();
				List<ThreadRow> rows = new List<ThreadRow>();
				foreach (SystemProcessSnapshot.ThreadInfo t in l)
				{
					long time = t.KernelTime100ns + t.UserTime100ns;
					next[t.Tid] = (time, t.ContextSwitches);
					bool had = _threadLast.TryGetValue(t.Tid, out (long Time, uint Switches) was) && span > 0.0;
					(string name, string start) = _threadFacts.GetValueOrDefault(t.Tid, ("", ""));
					rows.Add(new ThreadRow { Id = t.Tid, Time = time, Cpu = had ? Math.Max(0.0, (time - was.Time) / (span * 10000.0) / Environment.ProcessorCount) : 0.0, Switches = had ? unchecked(t.ContextSwitches - was.Switches) * 1000.0 / span : 0.0, Name = name, Start = start, State = StateOf(t.State, t.WaitReason) });
				}
				_threadLast = next;
				ArrangeThreads(rows);
			});
		});
	}

	private void ArrangeThreads(List<ThreadRow> rows)
	{
		if (_sheet == null || _threads == null)
		{
			return;
		}
		int by = _sheet.Sort;
		ListSource<ThreadRow> src = _threads;
		List<ThreadRow> l = ActivityWindow.Ordered(rows, _sheet.Up, r => (T)by switch { T.Id => r.Id, T.Cpu => r.Cpu, T.Switches => r.Switches, T.Time => r.Time, T.Name => r.Name, T.Start => r.Start, _ => r.State }, r => r.Id.ToString("D10"));
		if (_sheet.Steady)
		{
			l = l.OrderBy(r => src.IndexOf(r.Id) is int i && i >= 0 ? i : int.MaxValue).ToList();
		}
		src.Set(l);
		_sheet.Refresh();
	}

	private static readonly string[] Waits = { "", "a free page", "a page from the disk", "memory", "a delay", "", "the user", "", "a free page", "a page from the disk", "memory", "a delay", "", "the user", "an event pair", "the queue", "a message", "an answer", "virtual memory", "a page to be written" };

	internal static string StateOf(int state, int wait) => state switch { 0 => "New", 1 => "Ready", 2 => "Runs", 3 => "Runs next", 4 => "Ended", 5 => wait == 5 || wait == 12 ? "Suspended" : wait >= 0 && wait < Waits.Length && Waits[wait].Length > 0 ? "Waits for " + Waits[wait] : "Waits", 6 => "Ready", _ => "Waits" };

	// ---- the helper's answers

	private void Deep(Proc p, int turn, string what, Action<List<string[]>> take, bool quiet = false)
	{
		if (!quiet)
		{
			_body.Child = Hint("Reading…");
		}
		// going through the list with the arrow keys: only the row where it stops is looked into
		System.Threading.CancellationTokenSource asking = _asking = new System.Threading.CancellationTokenSource();
		bool passing = Environment.TickCount64 - _askedAt < 500L;
		_askedAt = Environment.TickCount64;
		Task.Run(async delegate
		{
			if (passing)
			{
				try { await Task.Delay(280, asking.Token); }
				catch (OperationCanceledException) { return; }
			}
			List<string[]> lines = await Inspector.Ask(10000, asking.Token, what, p.Row.Pid.ToString());
			await Dispatcher.BeginInvoke((Action)delegate
			{
				if (turn != _turn || _w.Over)
				{
					return;
				}
				if (!quiet && (lines.Count == 0 || lines[0][0] == "!"))
				{
					_body.Child = Hint(p.Facts.Guard.Length > 0 ? "Windows protects this process: nobody can look inside." : lines.Count > 0 && lines[0].Length > 1 ? lines[0][1] : "Windows did not let it be read.");
					return;
				}
				take(lines);
			});
		});
	}

	private void Listed(List<string[]> lines, SheetColumn[] columns, string name, string keep, Func<string[], int, IComparable> value, Func<string[], int, SheetTone>? tones, Func<string[], ContextMenu> menu)
	{
		int n = 0;
		Dictionary<string[], string> keys = lines.ToDictionary(l => l, l => l[0] + "\t" + n++);
		ListSource<string[]> src = new ListSource<string[]>((l, c) => value(l, c) is string s ? s : Shown(l, c), l => keys[l]) { Tones = tones };
		string Shown(string[] l, int c) => c == (int)M.Size && name == "Loaded files" ? ActivityModel.Size((long)value(l, c)) : value(l, c).ToString() ?? "";
		Sheet s = Put(src, columns, name, keep);
		string want = "";
		void Arrange()
		{
			IEnumerable<string[]> q = want.Length == 0 ? lines : lines.Where(l => l.Any(x => x.Contains(want, StringComparison.CurrentCultureIgnoreCase)));
			src.Set(ActivityWindow.Ordered(q, s.Up, l => value(l, s.Sort), l => keys[l]));
			s.Refresh();
		}
		s.Sorted = Arrange;
		s.Menu = () => src.One(s.Focused) is string[] l ? menu(l) : null;
		_filter = delegate(string text) { want = text; Arrange(); };
		Arrange();
		_who.Text = _p?.Name + "  ·  " + lines.Count.ToString("N0") + " " + name.ToLowerInvariant();
	}

	private static string At(string[] l, int i) => i < l.Length ? l[i] : "";

	private void Modules(Proc p, int turn) => Deep(p, turn, "modules", delegate(List<string[]> lines)
	{
		Listed(lines, new[]
		{
			new SheetColumn(M.Name, "File", 190.0), new SheetColumn(M.About, "What it is", 240.0, stretch: true), new SheetColumn(M.Company, "Company", 170.0), new SheetColumn(M.Version, "Version", 120.0), new SheetColumn(M.Size, "Size", 72.0, true),
			new SheetColumn(M.At, "At", 126.0, true, false), new SheetColumn(M.Path, "Where it lies", 300.0, first: false)
		}, "Loaded files", "modules", (l, c) => (M)c == M.Size ? long.TryParse(At(l, 4), out long v) ? v : 0L : At(l, c), (l, c) => c == (int)M.Name ? SheetTone.Ink : SheetTone.Quiet, delegate(string[] l)
		{
			ContextMenu m = MenuOf();
			string path = At(l, 6);
			m.Items.Add(TaskbarContextMenu.Leaf("Open file location", 0xE838, delegate { ShellLaunch.Run(delegate { FileShell.RevealInExplorer(path); }); }));
			m.Items.Add(TaskbarContextMenu.Leaf("Who else uses it", delegate { _w.FindFile(path); }));
			m.Items.Add(TaskbarContextMenu.Leaf("Who signed it", delegate
			{
				_w.Say("Reading the signature…");
				Task.Run(delegate { string who = Signer.Of(path); Dispatcher.BeginInvoke((Action)delegate { _w.Say(At(l, 0) + ": " + who); }); });
			}));
			m.Items.Add(TaskbarContextMenu.Leaf("Search online", delegate { ActivityWindow.SearchOnline(At(l, 0)); }));
			m.Items.Add(TaskbarContextMenu.Sep());
			m.Items.Add(TaskbarContextMenu.Leaf("Copy the path", delegate { try { Clipboard.SetDataObject(path, true); } catch { } }));
			return m;
		});
	});

	private void Handles(Proc p, int turn) => Deep(p, turn, "handles", delegate(List<string[]> lines)
	{
		List<string[]> shown = _nameless.IsChecked == true ? lines : lines.Where(l => At(l, 2).Length > 0).ToList();
		Listed(shown, new[] { new SheetColumn(H.Type, "Kind", 110.0), new SheetColumn(H.Name, "Name", 420.0, stretch: true), new SheetColumn(H.Handle, "Handle", 80.0, true), new SheetColumn(H.Access, "Rights", 90.0, true) }, "Handles", "handles",
			(l, c) => (H)c switch { H.Type => At(l, 0), H.Name => At(l, 2), H.Handle => At(l, 1), _ => At(l, 3) }, (l, c) => c == (int)H.Name ? SheetTone.Ink : SheetTone.Quiet, delegate(string[] l)
		{
			ContextMenu m = MenuOf();
			string name = At(l, 2);
			bool file = At(l, 0) == "File" && name.Length > 3 && name[1] == ':';
			if (file)
			{
				m.Items.Add(TaskbarContextMenu.Leaf("Open file location", 0xE838, delegate { ShellLaunch.Run(delegate { FileShell.RevealInExplorer(name); }); }));
				m.Items.Add(TaskbarContextMenu.Leaf("Who else uses it", delegate { _w.FindFile(name); }));
			}
			m.Items.Add(TaskbarContextMenu.Leaf("Close this handle", delegate { CloseIt(p, l); }, name.Length > 0 && ProcessActs.CareOf(p) == ProcessActs.Care.None));
			m.Items.Add(TaskbarContextMenu.Sep());
			m.Items.Add(TaskbarContextMenu.Leaf("Copy the name", delegate { try { Clipboard.SetDataObject(name, true); } catch { } }));
			return m;
		});
	});

	private void CloseIt(Proc p, string[] l) => _w.CloseHandleOf(p.Row.Pid, p.Name, At(l, 1), At(l, 2), Fill);

	private void Surroundings(Proc p, int turn) => Deep(p, turn, "environment", delegate(List<string[]> lines)
	{
		List<string[]> l = lines.Select(x => x[0] == "dir" ? new[] { "(its folder)", At(x, 1) } : new[] { At(x, 1), At(x, 2) }).ToList();
		Listed(l, new[] { new SheetColumn(V.Name, "Name", 220.0), new SheetColumn(V.Value, "Value", 460.0, stretch: true) }, "Variables", "environment", (x, c) => At(x, c), (_, c) => c == 0 ? SheetTone.Ink : SheetTone.Quiet, delegate(string[] x)
		{
			ContextMenu m = MenuOf();
			m.Items.Add(TaskbarContextMenu.Leaf("Copy the value", delegate { try { Clipboard.SetDataObject(At(x, 1), true); } catch { } }));
			return m;
		});
	});

	// ---- connections

	private void Connections(Proc p)
	{
		int turn = _turn;
		Task.Run(delegate
		{
			List<NetTable.Line> all = NetTable.Read().Where(l => l.Pid == p.Row.Pid).DistinctBy(l => l.Key).ToList();
			Dispatcher.BeginInvoke((Action)delegate
			{
				if (turn != _turn || _tab != Tab.Connections)
				{
					return;
				}
				if (_sheet?.Source is ListSource<NetTable.Line> had)
				{
					had.Set(ActivityWindow.Ordered(all, _sheet.Up, l => Of(l, _sheet.Sort), l => l.Key));
					_sheet.Refresh();
				}
				else if (all.Count == 0)
				{
					_body.Child = Hint("It has no connections.");
				}
				else
				{
					ListSource<NetTable.Line> src = new ListSource<NetTable.Line>(Of, l => l.Key) { Tones = (l, c) => c == (int)N.State && l.State != "Connected" ? SheetTone.Quiet : SheetTone.Ink };
					Sheet s = Put(src, new[] { new SheetColumn(N.Protocol, "Protocol", 80.0), new SheetColumn(N.Local, "This PC", 220.0), new SheetColumn(N.Remote, "Other side", 260.0, stretch: true), new SheetColumn(N.State, "State", 130.0) }, "Connections", "itsconnections");
					s.Sorted = delegate { src.Set(ActivityWindow.Ordered(src.Rows, s.Up, l => Of(l, s.Sort), l => l.Key)); s.Refresh(); };
					src.Set(ActivityWindow.Ordered(all, s.Up, l => Of(l, s.Sort), l => l.Key));
					s.Refresh();
				}
			});
		});
		static string Of(NetTable.Line l, int c) => (N)c switch { N.Protocol => l.Protocol, N.Local => l.Local + "  :  " + l.LocalPort, N.Remote => l.Remote.Length == 0 ? "" : l.Remote + "  :  " + l.RemotePort, _ => l.State };
	}

	// ---- tests

	internal string QaRead(int most)
	{
		if (_sheet == null)
		{
			return _body.Child is TextBlock t ? t.Text : _body.Child is ScrollViewer { Content: Grid g } ? string.Join("\n", g.Children.OfType<TextBox>().Select(b => b.Text)) : "";
		}
		return _sheet.TextOf(Enumerable.Range(0, Math.Min(most, _sheet.Source.Count)), '\t', false);
	}

	internal int QaRows => _sheet?.Source.Count ?? 0;

	internal void Done()
	{
		_done = true;
		_turn++;
		_asking?.Cancel();
		if (!_snapBusy)
		{
			_snap.Dispose();
		}
	}

	[DllImport("kernel32.dll")] private static extern nint OpenThread(uint access, bool inherit, uint tid);
	[DllImport("kernel32.dll")] private static extern uint GetProcessIdOfThread(nint h);
	[DllImport("kernel32.dll")] private static extern uint SuspendThread(nint h);
	[DllImport("kernel32.dll")] private static extern uint ResumeThread(nint h);
	[DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);
}
