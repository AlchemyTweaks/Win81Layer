#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Win81Layer;

// One page of the Activity window. It is made when it is first opened and reads only while it is on screen.
internal abstract class ActivityPage : Grid
{
	protected readonly ActivityWindow W;

	protected readonly HubPalette Pal;

	// A table or list: its rows end where the tiles and cards do, its scroll bar stands in the room beside them.
	internal static readonly Thickness Edge = new Thickness(4.0, 0.0, -8.0, 0.0);

	protected string Wanted = "";   // what the search field says

	protected ActivityPage(ActivityWindow w)
	{
		W = w;
		Pal = w.Palette;
	}

	internal virtual void Enter() { }

	internal virtual void Leave() { }

	// Simple became advanced, or the other way round.
	internal virtual void DepthChanged() { }

	internal virtual void Tick() { }

	// F5: also what is otherwise read only once.
	internal virtual void Fresh() => Tick();

	internal virtual string Foot => "";

	internal virtual bool OnKey(KeyEventArgs e) => false;

	internal virtual void End() { }

	internal virtual string Cue => "Search";

	// An icon that was asked for has been read.
	internal virtual void IconsCame()
	{
		foreach (Sheet s in Sheets(this))
		{
			s.Refresh();
		}
	}

	private static IEnumerable<Sheet> Sheets(DependencyObject under)
	{
		for (int i = 0; i < VisualTreeHelper.GetChildrenCount(under); i++)
		{
			DependencyObject c = VisualTreeHelper.GetChild(under, i);
			if (c is Sheet { Source.Icons: true } s)
			{
				yield return s;
			}
			else if (c is not Sheet)
			{
				foreach (Sheet more in Sheets(c))
				{
					yield return more;
				}
			}
		}
	}

	internal string Want => Wanted;

	internal void Look4(string text)
	{
		if (Wanted != text)
		{
			Wanted = text;
			Searched();
		}
	}

	protected virtual void Searched() { }

	private bool _reading, _ahead;

	private Task? _work;

	private Action? _came;

	// The window is about to be shown: what this page shows first is read now, so that it is there with the first drawing.
	protected virtual bool ReadsAhead => false;

	internal void Ahead()
	{
		if (ReadsAhead)
		{
			_ahead = true;
			Tick();
			if (_work?.Wait(10) == true)   // (3 ms; one that takes longer comes when it comes)
			{
				Came();
			}
		}
	}

	// The reading a page begins with, unless it was begun ahead.
	protected void First()
	{
		if (!_ahead)
		{
			Tick();
		}
		_ahead = false;
	}

	private void Came()
	{
		if (Interlocked.Exchange(ref _came, null) is Action show)
		{
			show();
			Listed = true;
		}
	}

	// What was read is on the page.
	internal bool Listed { get; private set; }

	// Off the UI thread, one at a time; what comes back is given to take on the UI thread, if the page is still there.
	protected void Ask<T>(Func<T?> read, Action<T> take) where T : class
	{
		if (_reading || W.Over)
		{
			return;
		}
		_reading = true;
		_work = Task.Run(delegate
		{
			T? r = null;
			ActivityWindow.QaMark?.Invoke("ask");
			try { r = read(); }
			catch (Exception ex) { Logger.Log("Activity: " + GetType().Name + ": " + ex.Message); }
			ActivityWindow.QaMark?.Invoke("came");
			Volatile.Write(ref _came, delegate
			{
				_reading = false;
				if (W.Over)
				{
					End();
				}
				else if (r != null)
				{
					take(r);
				}
			});
			W.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)Came);
		});
	}

	internal bool Reading => _reading;

	// ---- small things the pages are made of

	protected DockPanel Tools()
	{
		DockPanel d = new DockPanel { Height = 40.0, Margin = new Thickness(4.0, 0.0, 4.0, 4.0), LastChildFill = false };
		RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		RowDefinitions.Add(new RowDefinition());
		Children.Add(d);
		return d;
	}

	protected Button Tool(DockPanel d, int glyph, string name, Action act, bool right = false)
	{
		TextBlock g = W.Text(char.ConvertFromUtf32(glyph), 14.0, Pal.Ink, ActivityWindow.Glyphs);
		g.HorizontalAlignment = HorizontalAlignment.Center;
		Button b = W.Soft(g, name, act);
		b.Width = 34.0;
		b.Height = 30.0;
		b.ToolTip = name;
		DockPanel.SetDock(b, right ? Dock.Right : Dock.Left);
		d.Children.Add(b);
		return b;
	}

	protected Button Word(DockPanel d, string text, Action act, bool right = false)
	{
		Button b = W.Soft(W.Text(text, 13.0, Pal.Ink), text, act);
		b.Height = 30.0;
		b.MinWidth = 60.0;
		b.Margin = new Thickness(0.0, 0.0, 4.0, 0.0);
		DockPanel.SetDock(b, right ? Dock.Right : Dock.Left);
		d.Children.Add(b);
		return b;
	}

	protected static void SetWord(Button b, string text)
	{
		((TextBlock)b.Content).Text = text;
		AutomationProperties.SetName(b, text);
	}

	// A word that is on or off.
	protected ToggleButton Chip(DockPanel d, string text, bool on, Action<bool> set)
	{
		ToggleButton b = W.Chip(text, on, set);
		DockPanel.SetDock(b, Dock.Left);
		d.Children.Add(b);
		return b;
	}

	protected ContextMenu MenuOf()
	{
		ContextMenu m = new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"], PlacementTarget = this };
		TaskbarContextMenu.ApplyTheme(m);
		return m;
	}

	protected static MenuItem Checked(string text, bool on, Action act)
	{
		MenuItem i = TaskbarContextMenu.Leaf(text, act);
		i.IsCheckable = true;
		i.IsChecked = on;
		return i;
	}

	protected static void CopyText(string text)
	{
		try { Clipboard.SetDataObject(text, true); } catch { }
	}

	// The columns, their order and sorting are kept.
	protected void Keep(Sheet s, string id)
	{
		s.Layout = ActivityWindow.Kept(id) ?? s.Layout;
		s.Changed = delegate { ActivityWindow.Keep(id, s.Layout); };
	}
}

// Rows that are all there, already sorted.
internal class ListSource<T> : SheetSource where T : class
{
	internal List<T> Rows = new List<T>();

	private readonly Func<T, int, string> _text;

	private readonly Func<T, object> _key;

	private Dictionary<object, int> _places = new Dictionary<object, int>();

	internal Func<T, int, SheetTone>? Tones;

	internal Func<T, ImageSource?>? Pictures;

	internal Func<T, int>? Tints;

	internal Func<T, int, double>? Heats;

	internal ListSource(Func<T, int, string> text, Func<T, object> key)
	{
		_text = text;
		_key = key;
	}

	internal void Set(List<T> rows)
	{
		Rows = rows;
		_places = new Dictionary<object, int>(rows.Count);
		for (int i = 0; i < rows.Count; i++)
		{
			_places[_key(rows[i])] = i;
		}
	}

	internal override int Count => Rows.Count;

	internal override string Text(int row, int column) => _text(Rows[row], column);

	internal override object Key(int row) => _key(Rows[row]);

	internal override int IndexOf(object key) => _places.TryGetValue(key, out int i) ? i : -1;

	internal override bool Icons => Pictures != null;

	internal override ImageSource? Icon(int row) => Pictures?.Invoke(Rows[row]);

	internal override SheetTone Tone(int row, int column) => Tones?.Invoke(Rows[row], column) ?? SheetTone.Ink;

	internal override int Tint(int row) => Tints?.Invoke(Rows[row]) ?? 0;

	internal override double Heat(int row, int column) => Heats?.Invoke(Rows[row], column) ?? 0.0;

	// The same rows as they stood, the new ones at the end: nothing changes places under the mouse.
	internal List<T> AsItWas(List<T> rows) => rows.OrderBy(r => IndexOf(_key(r)) is int i && i >= 0 ? i : int.MaxValue).ToList();

	internal T? One(object? key) => key != null && IndexOf(key) is int i && i >= 0 ? Rows[i] : null;
}

// ---- who talks to whom

internal sealed class ConnectionsPage : ActivityPage
{
	private enum C { Program, Pid, Protocol, Local, LocalPort, Remote, RemotePort, State }

	private sealed record Row(NetTable.Line L, string Program, string? Path);

	private readonly ListSource<Row> _rows;

	private readonly Sheet _sheet;

	private List<Row> _all = new List<Row>();

	private bool _listening, _udp;

	internal ConnectionsPage(ActivityWindow w) : base(w)
	{
		DockPanel d = Tools();
		Chip(d, "Waiting and closed too", false, on => { _listening = on; Fill(); });
		Chip(d, "UDP too", false, on => { _udp = on; Fill(); });
		_rows = new ListSource<Row>(Cell, r => r.L.Key) { Pictures = r => W.IconOf(r.Path), Tones = (r, c) => c is (int)C.Pid or (int)C.Protocol || (c == (int)C.State && r.L.State != "Connected") ? SheetTone.Quiet : SheetTone.Ink };
		_sheet = new Sheet(Pal, _rows, new[]
		{
			new SheetColumn(C.Program, "Program", 160.0, stretch: true), new SheetColumn(C.Pid, "ID", 56.0, true), new SheetColumn(C.Protocol, "Protocol", 70.0), new SheetColumn(C.Local, "This PC", 118.0),
			new SheetColumn(C.LocalPort, "Port", 56.0, true), new SheetColumn(C.Remote, "Other side", 176.0), new SheetColumn(C.RemotePort, "Port there", 78.0, true), new SheetColumn(C.State, "State", 100.0)
		}, "Connections") { Up = true };
		Keep(_sheet, "connections");
		_sheet.Sorted = delegate { _sheet.Release(); Fill(); };
		_sheet.Menu = Menu;
		_sheet.Margin = Edge;
		_sheet.Opened = delegate { if (Chosen() is Row r) { W.ShowProcess(r.L.Pid); } };
		SetRow(_sheet, 1);
		Children.Add(_sheet);
	}

	private static string Cell(Row r, int c) => (C)c switch
	{
		C.Program => r.Program, C.Pid => r.L.Pid.ToString(), C.Protocol => r.L.Protocol, C.Local => r.L.Local, C.LocalPort => r.L.LocalPort.ToString(),
		C.Remote => r.L.Remote, C.RemotePort => r.L.RemotePort == 0 ? "" : r.L.RemotePort.ToString(), _ => r.L.State
	};

	private Row? Chosen() => _rows.One(_sheet.Focused);

	internal override void Enter() => First();

	protected override bool ReadsAhead => true;

	internal override void Tick() => Ask(NetTable.Read, delegate(List<NetTable.Line> lines)
	{
		// (one program can hold the same address several times: one line says it)
		_all = lines.DistinctBy(l => l.Key).Select(l => new Row(l, W.NameOf(l.Pid, out string? path), path)).ToList();
		Fill();
		W.TellFoot();
	});

	protected override void Searched() => Fill();

	private void Fill()
	{
		IEnumerable<Row> q = _all.Where(r => (_listening || (r.L.State != "Listening" && r.L.Pid != 0u)) && (_udp || !r.L.Protocol.StartsWith("UDP", StringComparison.Ordinal)));
		if (Wanted.Length > 0)
		{
			q = q.Where(r => r.Program.Contains(Wanted, StringComparison.CurrentCultureIgnoreCase) || r.L.Remote.Contains(Wanted) || r.L.Local.Contains(Wanted) || r.L.Pid.ToString() == Wanted || r.L.LocalPort.ToString() == Wanted || r.L.RemotePort.ToString() == Wanted);
		}
		List<Row> l = ActivityWindow.Ordered(q, _sheet.Up, r => (C)_sheet.Sort switch { C.Pid => r.L.Pid, C.LocalPort => r.L.LocalPort, C.RemotePort => r.L.RemotePort, _ => (IComparable)Cell(r, _sheet.Sort) }, r => r.L.Key);
		_rows.Set(_sheet.Steady ? _rows.AsItWas(l) : l);
		_sheet.Forget(k => _rows.IndexOf(k) < 0);
		_sheet.Refresh();
	}

	private ContextMenu? Menu()
	{
		if (Chosen() is not Row r)
		{
			return null;
		}
		ContextMenu m = MenuOf();
		m.Items.Add(TaskbarContextMenu.Leaf("Go to the process", 0xE8A7, delegate { W.ShowProcess(r.L.Pid); }));
		if (r.L.Protocol == "TCP" && r.L.State == "Connected")
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Close the connection", 0xE711, delegate
			{
				W.Confirm("Close the connection of " + r.Program + " with " + r.L.Remote + ", port " + r.L.RemotePort + "? What it is sending or receiving stops.", "Close it", delegate
				{
					uint e = NetTable.Close(r.L);
					W.Say(e == 0u ? "The connection of " + r.Program + " was closed." : e is 5u or 317u ? "Windows asks for administrator rights to close a connection." : "Windows did not close it (" + e + ").");
					Tick();
				});
			}));
		}
		m.Items.Add(TaskbarContextMenu.Sep());
		if (r.L.Remote.Length > 0)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Copy the address", delegate { CopyText(r.L.Remote); }));
		}
		m.Items.Add(TaskbarContextMenu.Leaf("Copy the line", _sheet.Copy));
		return m;
	}

	internal override string Foot => _all.Count(r => r.L.State == "Connected") + " connections  ·  " + _all.Count(r => r.L.State == "Listening") + " waiting for one";
}

// ---- services

internal sealed class ServicesPage : ActivityPage
{
	private enum C { Name, Title, State, Pid, Start, Group, About, Path, Company }

	private readonly ListSource<ServiceTable.Service> _rows;

	private readonly Sheet _sheet;

	private readonly Button _start, _stop, _again, _how;

	private readonly ToggleButton _mine;

	private bool _drivers, _onlyMine;

	private Dictionary<string, ServiceTable.Starts> _before = new Dictionary<string, ServiceTable.Starts>();

	private List<ServiceTable.Service> _all = new List<ServiceTable.Service>();

	private bool _onlyOthers;

	internal ServicesPage(ActivityWindow w) : base(w)
	{
		DockPanel d = Tools();
		WordSwitch which = new WordSwitch(Pal, "Services", "Drivers", on: false, "Drivers", delegate(bool on)
		{
			_drivers = on;
			_all = new List<ServiceTable.Service>();
			_sheet!.Select(null, false);
			Fill();
			Fresh();
		}) { Width = 168.0, Margin = new Thickness(0.0, 0.0, 10.0, 0.0), VerticalAlignment = VerticalAlignment.Center };
		DockPanel.SetDock(which, Dock.Left);
		d.Children.Add(which);
		_start = Tool(d, 0xE768, "Start", () => Do(true, false));
		_stop = Tool(d, 0xE71A, "Stop", () => Do(false, false));
		_again = Tool(d, 0xE72C, "Restart", () => Do(false, true));
		_how = Word(d, "How it starts", HowMenu);
		Chip(d, "Not of Windows", false, on => { _onlyOthers = on; Fill(); });
		_mine = Chip(d, "Changed here", false, on => { _onlyMine = on; Fill(); });
		_mine.Visibility = Visibility.Collapsed;   // (until there is one)
		Tool(d, 0xE8A7, "Windows' own list", () => TaskbarContextMenu.Launch("services.msc"), right: true);
		_rows = new ListSource<ServiceTable.Service>(Cell, s => s.Name) { Tones = (s, c) => c == (int)C.State ? (s.State == 4 ? SheetTone.Good : SheetTone.Quiet) : c is (int)C.Title or (int)C.Name && s.State == 4 ? SheetTone.Ink : SheetTone.Quiet };
		_sheet = new Sheet(Pal, _rows, new[]
		{
			new SheetColumn(C.Title, "Service", 236.0), new SheetColumn(C.Name, "Short name", 130.0), new SheetColumn(C.State, "State", 76.0), new SheetColumn(C.Pid, "ID", 56.0, true), new SheetColumn(C.Start, "Starts", 110.0),
			new SheetColumn(C.About, "What it does", 200.0, stretch: true), new SheetColumn(C.Group, "Group", 160.0, first: false), new SheetColumn(C.Path, "Command", 300.0, first: false), new SheetColumn(C.Company, "Made by", 160.0, first: false)
		}, "Services") { Sort = (int)C.Title, Up = true };
		Keep(_sheet, "services");
		_sheet.Sorted = delegate { _sheet.Release(); Fill(); };
		_sheet.Chosen = Mark;
		_sheet.Menu = Menu;
		_sheet.Margin = Edge;
		_sheet.Opened = delegate { if (Chosen()?.Pid is uint p and > 0u) { W.ShowProcess(p); } };
		SetRow(_sheet, 1);
		Children.Add(_sheet);
		Mark();
	}

	private static string Cell(ServiceTable.Service s, int c) => (C)c switch { C.Name => s.Name, C.Title => s.Title, C.State => s.StateName, C.Pid => s.Pid == 0u ? "" : s.Pid.ToString(), C.Start => s.Start, C.Group => s.Group, C.Company => s.Company, C.About => s.About, _ => s.Path };

	private ServiceTable.Service? Chosen() => _rows.One(_sheet.Focused);

	internal override void Enter() => Fresh();

	// How a service starts can have been changed somewhere else.
	internal override void Fresh()
	{
		ServiceTable.Forget();
		Tick();
	}

	internal override void Tick()
	{
		bool drivers = _drivers;
		Ask(() => Tuple.Create(ServiceTable.Read(drivers), ServiceTable.Before()), r => Take(r.Item1, r.Item2, drivers));
	}

	private void Take(List<ServiceTable.Service> l, Dictionary<string, ServiceTable.Starts> before, bool drivers)
	{
		if (drivers != _drivers)
		{
			Tick();   // (the other ones were asked for in the meantime)
			return;
		}
		if (before.Count != _before.Count)
		{
			_before = before;
			_mine.Visibility = before.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
			if (before.Count == 0 && _onlyMine)
			{
				_mine.IsChecked = _onlyMine = false;
				Fill();
			}
		}
		if (_all.SequenceEqual(l))
		{
			return;   // as almost always: nothing to sort and draw again
		}
		_all = l;
		Fill();
		Mark();
		W.TellFoot();
	}

	protected override void Searched() => Fill();

	private void Fill()
	{
		IEnumerable<ServiceTable.Service> q = _all;
		if (_onlyOthers)
		{
			q = q.Where(s => !s.OfWindows);
		}
		if (_onlyMine)
		{
			q = q.Where(s => _before.ContainsKey(s.Book));
		}
		if (Wanted.Length > 0)
		{
			q = q.Where(s => s.Title.Contains(Wanted, StringComparison.CurrentCultureIgnoreCase) || s.Name.Contains(Wanted, StringComparison.OrdinalIgnoreCase) || s.About.Contains(Wanted, StringComparison.CurrentCultureIgnoreCase) || s.Pid.ToString() == Wanted);
		}
		List<ServiceTable.Service> l = ActivityWindow.Ordered(q, _sheet.Up, s => (C)_sheet.Sort == C.Pid ? s.Pid : (IComparable)Cell(s, _sheet.Sort), s => s.Name);
		_rows.Set(_sheet.Steady ? _rows.AsItWas(l) : l);
		_sheet.Forget(k => _rows.IndexOf(k) < 0);
		_sheet.Refresh();
	}

	private void Mark()
	{
		ServiceTable.Service? s = Chosen();
		_start.IsEnabled = s is { CanStart: true };
		_stop.IsEnabled = _again.IsEnabled = s is { State: 4 } && (s.Accepts & 1) != 0;
		_how.IsEnabled = s != null;
	}

	// The ways it can start, with the one it has marked; what it was before it was changed here is always one click away.
	private void HowMenu()
	{
		if (Chosen() is not ServiceTable.Service s)
		{
			return;
		}
		ContextMenu m = MenuOf();
		m.PlacementTarget = _how;
		m.Placement = PlacementMode.Bottom;
		How(s, m.Items);
		m.IsOpen = true;
	}

	private void How(ServiceTable.Service s, ItemCollection into)
	{
		if (ServiceTable.Fixed(s) is string why)
		{
			into.Add(TaskbarContextMenu.Leaf(why, delegate { }, false));
			return;
		}
		for (int i = 0; i < ServiceTable.StartWords.Length; i++)
		{
			ServiceTable.Starts to = (ServiceTable.Starts)i;
			if (s.Driver && to == ServiceTable.Starts.Later)
			{
				continue;
			}
			into.Add(Checked(ServiceTable.StartWords[i], s.Start == ServiceTable.StartWords[i], () => Change(s, to)));
		}
		if (_before.TryGetValue(s.Book, out ServiceTable.Starts was))
		{
			into.Add(TaskbarContextMenu.Sep());
			into.Add(TaskbarContextMenu.Leaf("Put back: " + ServiceTable.StartWords[(int)was], 0xE7A7, () => Change(s, was)));
		}
	}

	private void Change(ServiceTable.Service s, ServiceTable.Starts to)
	{
		void Now()
		{
			Task.Run(delegate
			{
				string? wrong = ServiceTable.SetStart(s, to);
				W.Dispatcher.BeginInvoke((Action)delegate
				{
					if (Refused(wrong))
					{
						return;
					}
					W.Say(wrong ?? s.Title + ": " + (to == ServiceTable.Starts.Off ? s.Template.Length > 0 ? "off from the next sign-in on." : "off from the next start of Windows on, or once it is stopped." : "starts " + ServiceTable.StartWords[(int)to].ToLowerInvariant() + (s.Template.Length > 0 ? ", from the next sign-in on." : ".")));
					Fresh();
				});
			});
		}
		bool back = _before.TryGetValue(s.Book, out ServiceTable.Starts was) && was == to;
		bool same = s.Start == ServiceTable.StartWords[(int)to];   // (as the list shows it: then it is asked for again, without a question)
		if (!back && !same && (s.OfWindows || s.Driver) && to is ServiceTable.Starts.Off or ServiceTable.Starts.ByHand)
		{
			bool air = ServiceTable.Wireless(s);
			W.Confirm(s.Title + (air ? " is a driver. " + SvcCare.Keyboard() : s.Driver ? " is a driver. The device it belongs to may stop working." : " is part of Windows. Something you use may need it.") + (air ? " Once you are signed in, you can put it back here." : " You can put it back here at any time."), to == ServiceTable.Starts.Off ? "Turn it off" : "By hand", Now);
		}
		else
		{
			Now();
		}
	}

	// Where Windows asks before it gives administrator rights, the launcher does not have them: the window can be opened with them.
	private bool Refused(string? wrong)
	{
		if (wrong == null || !ToolRun.CanRise || wrong != new System.ComponentModel.Win32Exception(5).Message)
		{
			return false;
		}
		W.Confirm("Windows lets only administrators change this. Open the window again as administrator?", "As administrator", delegate
		{
			if (ToolRun.Rise(ToolRun.Services))
			{
				W.Close();
			}
		});
		return true;
	}

	// Stopping a service of Windows can take something away the user needs: it is asked first.
	private void Do(bool start, bool again)
	{
		if (Chosen() is not ServiceTable.Service s)
		{
			return;
		}
		void Now()
		{
			W.Say((start ? "Starting " : again ? "Restarting " : "Stopping ") + s.Title + "…");
			Task.Run(async delegate
			{
				string? wrong = ToolRun.Testing ? "tests change nothing" : ServiceTable.Do(s, start);
				bool open = !again;
				for (int i = 0; !open && wrong == null; i++)
				{
					if (i == 100)
					{
						wrong = s.Title + " did not stop in time, so it was not started again. Look at its state.";
						break;
					}
					await Task.Delay(150);
					if (ServiceTable.Read(s.Driver).Find(x => x.Name == s.Name)?.State == 1)
					{
						wrong = ServiceTable.Do(s, true);
						open = true;
					}
				}
				Logger.Log($"Activity: service {s.Name}: {(start ? "start" : again ? "restart" : "stop")}: {wrong ?? "done"}");
				await W.Dispatcher.BeginInvoke((Action)delegate
				{
					if (Refused(wrong))
					{
						return;
					}
					W.Say(wrong ?? s.Title + (start ? " was started." : again ? " was restarted." : " was stopped."));
					Tick();
				});
			});
		}
		if (!start && (s.Driver || s.OfWindows))
		{
			W.Confirm(s.Title + (s.Driver ? " is a driver. The device it belongs to stops working until it is started again." : (s.Path.Length == 0 ? " may be" : " is") + " part of Windows. Something you use may need it."), again ? "Restart it" : "Stop it", Now);
		}
		else
		{
			Now();
		}
	}

	private ContextMenu? Menu()
	{
		if (Chosen() is not ServiceTable.Service s)
		{
			return null;
		}
		ContextMenu m = MenuOf();
		m.Items.Add(TaskbarContextMenu.Leaf("Start", () => Do(true, false), _start.IsEnabled));
		m.Items.Add(TaskbarContextMenu.Leaf("Stop", () => Do(false, false), _stop.IsEnabled));
		m.Items.Add(TaskbarContextMenu.Leaf("Restart", () => Do(false, true), _again.IsEnabled));
		m.Items.Add(TaskbarContextMenu.Sep());
		MenuItem how = new MenuItem { Header = "How it starts" };
		How(s, how.Items);
		m.Items.Add(how);
		m.Items.Add(TaskbarContextMenu.Sep());
		m.Items.Add(TaskbarContextMenu.Leaf("Go to the process", () => W.ShowProcess(s.Pid), s.Pid != 0u));
		MenuItem place = TaskbarContextMenu.Leaf("Open file location", 0xE838, delegate { ShellLaunch.Run(delegate { FileShell.RevealInExplorer(s.File); }); });
		place.IsEnabled = s.File.Length > 0;
		m.Items.Add(place);
		m.Items.Add(TaskbarContextMenu.Leaf("Open its registry key", delegate { RegWindow.Open(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\" + s.Name); }));
		m.Items.Add(TaskbarContextMenu.Leaf("Search online", delegate { ActivityWindow.SearchOnline(s.Title + " " + System.IO.Path.GetFileName(s.File)); }));
		m.Items.Add(TaskbarContextMenu.Leaf("Copy the line", _sheet.Copy));
		return m;
	}

	internal override string Foot => _all.Count + (_drivers ? " drivers  ·  " : " services  ·  ") + _all.Count(s => s.State == 4) + " running" + (_before.Count > 0 ? "  ·  " + _before.Count + (_before.Count == 1 ? " starts" : " start") + " differently since you changed it here" : "");
}

// ---- who is signed in

internal sealed class UsersPage : ActivityPage
{
	private enum C { Name, State, Session, Processes, Cpu, Memory }

	private sealed record Row(UserSessions.Session S, int Processes, double Cpu, long Memory);

	private readonly ListSource<Row> _rows;

	private readonly Sheet _sheet;

	private readonly ProcessTable _table = new ProcessTable();

	private Dictionary<(uint, long), long> _last = new Dictionary<(uint, long), long>();

	private long _at;

	internal UsersPage(ActivityWindow w) : base(w)
	{
		_rows = new ListSource<Row>((r, c) => (C)c switch
		{
			C.Name => r.S.User, C.State => r.S.StateName, C.Session => r.S.Id.ToString(), C.Processes => r.Processes.ToString(), C.Cpu => ActivityModel.Percent(r.Cpu), _ => ActivityModel.Size(r.Memory)
		}, r => r.S.Id) { Heats = (r, c) => c == (int)C.Cpu ? r.Cpu : 0.0 };
		_sheet = new Sheet(Pal, _rows, new[]
		{
			new SheetColumn(C.Name, "User", 240.0, stretch: true), new SheetColumn(C.State, "State", 130.0), new SheetColumn(C.Session, "Session", 80.0, true), new SheetColumn(C.Processes, "Processes", 90.0, true), new SheetColumn(C.Cpu, "Processor", 90.0, true), new SheetColumn(C.Memory, "Memory", 90.0, true)
		}, "Users") { Up = true };
		_sheet.Menu = Menu;
		_sheet.Margin = Edge;
		Children.Add(_sheet);
	}

	internal override void Enter() => Tick();

	internal override void Tick() => Ask(delegate
	{
		if (!_table.Refresh())
		{
			return null;
		}
		long now = Environment.TickCount64;
		double span = _at == 0L ? 0.0 : Math.Max(1.0, now - _at) * 10000.0 * Environment.ProcessorCount;
		_at = now;
		Dictionary<(uint, long), long> next = new Dictionary<(uint, long), long>();
		Dictionary<uint, double> cpu = new Dictionary<uint, double>();
		foreach (ProcessRow r in _table.Rows.Where(r => r.Pid != 0u))
		{
			next[(r.Pid, r.Started)] = r.CpuTime;
			if (span > 0.0 && _last.TryGetValue((r.Pid, r.Started), out long was))
			{
				cpu[r.Session] = cpu.GetValueOrDefault(r.Session) + (r.CpuTime - was) / span;
			}
		}
		_last = next;
		return UserSessions.Read().Select(s => new Row(s, _table.Rows.Count(r => r.Session == s.Id && r.Pid != 0u), cpu.GetValueOrDefault(s.Id), _table.Rows.Where(r => r.Session == s.Id).Sum(r => r.Private))).ToList();
	}, delegate(List<Row> l)
	{
		_rows.Set(l);
		_sheet.Refresh();
		W.TellFoot();
	});

	private ContextMenu? Menu()
	{
		if (_rows.One(_sheet.Focused) is not Row r)
		{
			return null;
		}
		ContextMenu m = MenuOf();
		bool me = r.S.Id == UserSessions.Mine;
		if (me)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Lock", 0xE72E, delegate { UserSessions.Lock(); }));
		}
		m.Items.Add(TaskbarContextMenu.Leaf("Disconnect", delegate { W.Confirm("The programs of " + r.S.User + " keep running; the screen goes back to the sign-in.", "Disconnect", () => Leave(r, false)); }));
		m.Items.Add(TaskbarContextMenu.Leaf("Sign out", delegate { W.Confirm("Everything " + r.S.User + " has open is closed. What is not saved is lost.", "Sign out", () => Leave(r, true)); }));
		return m;
	}

	private void Leave(Row r, bool signOut)
	{
		if (!UserSessions.Leave(r.S.Id, signOut))
		{
			W.Say("Windows did not allow it for " + r.S.User + ".");
		}
	}

	internal override void End() => _table.Dispose();

	internal override string Foot => _rows.Count == 1 ? "1 user is signed in" : _rows.Count + " users are signed in";
}
