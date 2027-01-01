#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// The services and drivers of this PC: groups at the left, the list with what each one takes in the middle, and at the right all
// that is known of the chosen one, with its orders. Nothing that Windows or another one needs is stopped without a question.
internal sealed partial class SvcWindow : SvcTool
{
	private enum C { Title, State, Starts, Cpu, Memory, Pid, Name, About, Group, Maker, Command, Count, Was, Is, What }

	internal enum G { All, Running, Stopped, Waiting, Failed, Others, Changed }

	internal sealed class Svc
	{
		internal ServiceTable.Service S = null!;

		internal uint Exit;

		internal bool Called;            // something that happens starts it

		internal double Cpu = -1.0;

		internal long Memory, Since;

		internal string? Doing;          // "Stopping…" while an order of this window is on its way

		internal bool Needed;            // it is asked about before anything is done to it

		private string? _find;

		internal string Find => _find ??= PolIndex.Fold(string.Join('\n', S.Title, S.Name, S.About, S.Path, S.File, S.Company, S.Group));

		internal string First => _first ??= PolIndex.Fold(S.Title + "\n" + S.Name);

		private string? _first;

		internal void Is(ServiceTable.Service s)
		{
			if (S == null || s.Title != S.Title || s.Path != S.Path || s.About != S.About || s.Company != S.Company)
			{
				_find = _first = null;
			}
			S = s;
			Needed = ServiceTable.Fixed(s) != null;
		}

		internal bool Failed => SvcFacts.Failed(S.State, Exit);

		internal bool Automatic => S.Start == ServiceTable.StartWords[0] || S.Start == ServiceTable.StartWords[1] || S.Start == "With Windows";

		// It starts by itself, nothing has to happen for it, and yet it does not run.
		internal bool Waiting => Automatic && !Called && S.State == SvcFacts.Stopped;

		internal string State => Doing ?? (Failed ? "Failed" : S.StateName);

		internal string Starts => S.Start + (Called && S.Start != ServiceTable.StartWords[3] ? ", when needed" : "");

		internal SvcArt.Mood Mood => Doing != null ? SvcArt.Mood.Half : Failed ? SvcArt.Mood.Bad : S.State == SvcFacts.Running ? SvcArt.Mood.Runs : S.State != SvcFacts.Stopped ? SvcArt.Mood.Half : S.Start == ServiceTable.StartWords[3] ? SvcArt.Mood.Off : SvcArt.Mood.Rest;
	}

	// A name that is given is shown, and looked for under the drivers when no service has it.
	internal static void Open(string? name = null)
	{
		SvcWindow? w = All<SvcWindow>().FirstOrDefault(x => x.IsVisible);
		if (w == null)
		{
			new SvcWindow(name).Present();
			return;
		}
		w.Front();
		if (name != null)
		{
			w.Reveal(name);
		}
	}

	// From the window of the tasks, whose tabs are the same three.
	internal static void OpenPart(bool drivers)
	{
		Open();
		All<SvcWindow>().FirstOrDefault(x => x.IsVisible)?.Show(drivers);
	}

	private readonly ISvcHost _host;

	private readonly Dictionary<string, Svc>[] _all = { new Dictionary<string, Svc>(StringComparer.OrdinalIgnoreCase), new Dictionary<string, Svc>(StringComparer.OrdinalIgnoreCase) };

	private readonly bool[] _have = new bool[2];

	private bool _drivers;

	private G _group;

	private string _words = "";

	private string? _wanted;             // to be shown once the list is there

	private Dictionary<string, ServiceTable.Starts> _before = new Dictionary<string, ServiceTable.Starts>(StringComparer.OrdinalIgnoreCase);

	private Dictionary<string, SvcRecovery> _beforeFail = new Dictionary<string, SvcRecovery>(StringComparer.OrdinalIgnoreCase);

	private readonly ListSource<Svc> _rows;

	private sealed class Part
	{
		internal G Is;

		internal string Word = "";

		internal int Count;
	}

	private readonly ListSource<Part> _parts;

	private RegSheet _list = null!, _side = null!;

	private TextBox _find = null!;

	private TextBlock _count = null!, _right = null!;

	private readonly SvcLoad _load = new SvcLoad();

	private readonly DispatcherTimer _tick;

	private bool _reading;

	internal SvcWindow(string? name = null, StyleKind? kind = null, bool? glass = null, ISvcHost? host = null) : base("svc", "Services", 1320.0, 800.0, kind, glass)
	{
		_host = host ?? new SvcReal();
		_wanted = name;
		_drivers = name == null && Kept("drivers") == "1";
		_group = Enum.TryParse(Kept("group"), out G g) && name == null ? g : G.All;
		_rows = new ListSource<Svc>((r, c) => Cell(r, (C)c), r => r.S.Name)
		{
			Pictures = r => SvcArt.State(L, r.Mood, r.Needed),
			Tones = (r, c) => (C)c switch
			{
				C.State => r.Doing != null ? SheetTone.Quiet : r.Failed ? SheetTone.Bad : r.S.State == SvcFacts.Running ? SheetTone.Ink : SheetTone.Quiet,
				C.Title => SheetTone.Ink,
				_ => SheetTone.Quiet
			}
		};
		_parts = new ListSource<Part>((p, c) => (C)c == C.Count ? p.Count.ToString(CultureInfo.CurrentCulture) : p.Word, p => p.Is)
		{
			Pictures = p => p.Is switch
			{
				G.Running => SvcArt.State(L, SvcArt.Mood.Runs, false), G.Stopped => SvcArt.State(L, SvcArt.Mood.Rest, false), G.Waiting => SvcArt.Sign(L, 0xE823), G.Failed => SvcArt.State(L, SvcArt.Mood.Bad, false),
				G.Others => SvcArt.Sign(L, 0xE77B), G.Changed => SvcArt.Sign(L, 0xE70F), _ => SvcArt.Sign(L, 0xE8FD)
			},
			Tones = (_, c) => (C)c == C.Count ? SheetTone.Quiet : SheetTone.Ink
		};
		_tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2.0) };
		_tick.Tick += delegate { Look(anew: false); };
		Activated += delegate { Live(true); };
		Deactivated += delegate { Live(false); };
		StateChanged += delegate { Live(WindowState != WindowState.Minimized && IsActive); };
		Dress();
		Look(anew: true);
	}

	// The numbers live while the window is the one in front. Otherwise nothing is asked and nothing is drawn.
	internal void Live(bool on)
	{
		if (on == _tick.IsEnabled || IsOver)
		{
			return;
		}
		_tick.IsEnabled = on;
		if (on && _have[_drivers ? 1 : 0])
		{
			Look(anew: true);   // (somewhere else something may have been changed meanwhile)
		}
	}

	protected override void Over()
	{
		_tick.Stop();
		Task.Run(_load.Dispose);
	}

	protected override (string Tool, string? Where)? AsAdmin => (ToolRun.Svc, _list.Focused as string);

	private static string Cell(Svc r, C c) => c switch
	{
		C.Title => r.S.Title,
		C.State => r.State,
		C.Starts => r.Starts,
		C.Cpu => r.Cpu < 0.0005 ? "" : ActivityModel.Percent(r.Cpu),
		C.Memory => r.Memory > 0L ? ActivityModel.Size(r.Memory) : "",
		C.Pid => r.S.Pid != 0u ? r.S.Pid.ToString(CultureInfo.InvariantCulture) : "",
		C.Name => r.S.Name,
		C.About => r.S.About,
		C.Group => r.S.Group,
		C.Maker => Maker(r.S),
		C.Command => r.S.Path,
		_ => ""
	};

	private static string Maker(ServiceTable.Service s) => s.Company.Length > 0 ? s.Company : s.OfWindows ? "Microsoft" : "";

	// ----- reading

	private sealed record Seen(bool Drivers, List<ServiceTable.Service> All, Dictionary<string, uint> Exits, HashSet<string>? Called, Dictionary<uint, SvcLoad.Use> Load, Dictionary<string, ServiceTable.Starts> Before, Dictionary<string, SvcRecovery> BeforeFail);

	internal double QaRead;   // ms of the last look, off the window's thread

	// Everything, or (not anew) only what changes by itself: states, processes and what they take.
	internal void Look(bool anew, Action? then = null)
	{
		if (_reading && then == null)
		{
			return;
		}
		_reading = true;
		bool drivers = _drivers;
		Off(() =>
		{
			long t = System.Diagnostics.Stopwatch.GetTimestamp();
			List<ServiceTable.Service> all = _host.Read(drivers, anew);
			Dictionary<string, uint> exits = _host.Exits(drivers);
			HashSet<string>? called = anew ? _host.WhenNeeded(all.Select(s => s.Name)) : null;
			HashSet<uint> pids = all.Where(s => s.Pid != 0u).Select(s => s.Pid).ToHashSet();
			Seen seen = new Seen(drivers, all, exits, called, pids.Count > 0 ? _load.Look(pids) : new Dictionary<uint, SvcLoad.Use>(), _host.Before(), SvcBook.Before());
			QaRead = System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds;
			return seen;
		}, seen =>
		{
			_reading = false;
			Take(seen);
			then?.Invoke();
		}, () => _reading = false);
	}

	private void Take(Seen seen)
	{
		int which = seen.Drivers ? 1 : 0;
		Dictionary<string, Svc> mine = _all[which];
		bool others = !_have[which], numbers = false, listed = others || seen.Called != null;
		_have[which] = true;
		HashSet<string> there = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (ServiceTable.Service s in seen.All)
		{
			there.Add(s.Name);
			if (!mine.TryGetValue(s.Name, out Svc? r))
			{
				mine[s.Name] = r = new Svc();
				listed = true;
			}
			uint exit = seen.Exits.GetValueOrDefault(s.Name);
			listed |= r.S == null || r.S.State != s.State || r.S.Start != s.Start || r.Exit != exit;
			numbers |= r.S != null && r.S.Pid != s.Pid;
			if (r.S != s)
			{
				r.Is(s);
			}
			r.Exit = exit;
			r.Called = seen.Called?.Contains(s.Name) ?? r.Called;
			SvcLoad.Use use = s.Pid != 0u ? seen.Load.GetValueOrDefault(s.Pid) : default;
			string was = Cell(r, C.Cpu) + Cell(r, C.Memory);
			(r.Cpu, r.Memory, r.Since) = (use.Started == 0L ? -1.0 : use.Cpu, use.Memory, use.Started);
			numbers |= was != Cell(r, C.Cpu) + Cell(r, C.Memory);
		}
		foreach (string gone in mine.Keys.Where(n => !there.Contains(n)).ToList())
		{
			mine.Remove(gone);
			listed = true;
		}
		listed |= _before.Count != seen.Before.Count || _beforeFail.Count != seen.BeforeFail.Count;
		(_before, _beforeFail) = (seen.Before, seen.BeforeFail);
		if (seen.Drivers != _drivers)
		{
			return;
		}
		if (listed || numbers && (C)_list.Sort is C.Cpu or C.Memory)
		{
			Filter();
		}
		else if (numbers)
		{
			_list.Refresh();
		}
		if (_wanted is string name)
		{
			_wanted = null;
			Reveal(name);
		}
		Follow();
	}

	// ----- what is shown

	private IEnumerable<Svc> Mine => _all[_drivers ? 1 : 0].Values;

	private bool In(Svc r, G g) => g switch
	{
		G.Running => r.S.State == SvcFacts.Running, G.Stopped => r.S.State == SvcFacts.Stopped, G.Waiting => r.Waiting, G.Failed => r.Failed, G.Others => !r.S.OfWindows,
		G.Changed => _before.ContainsKey(r.S.Name) || _beforeFail.ContainsKey(r.S.Name), _ => true
	};

	private static string WordOf(G g) => g switch { G.Running => "Running", G.Stopped => "Stopped", G.Waiting => "Should be running", G.Failed => "Failed", G.Others => "Not of Windows", G.Changed => "Changed here", _ => "All" };

	private static string TipOf(G g) => g switch
	{
		G.Waiting => "They start by themselves, nothing has to happen for it, and they are stopped all the same.\nSome have simply done their work and gone.", G.Failed => "They ended with an error", G.Others => "They came with other programs", G.Changed => "Changed in this window or in Activity; each can be put back", _ => ""
	};

	private string Nothing => !_have[_drivers ? 1 : 0] ? "Reading the " + (_drivers ? "drivers" : "services") + "…" : _words.Trim().Length > 0 ? "Nothing found for \"" + _words.Trim() + "\"" + (_group != G.All ? " under \"" + WordOf(_group) + "\"" : "") : _group switch
	{
		G.Failed => "None has failed.", G.Changed => "Nothing was changed here.", G.Waiting => "All that should run do.", G.Others => "All of them belong to Windows.", _ => "Nothing here."
	};

	private void Filter()
	{
		List<Svc> all = Mine.ToList();
		string[] words = PolIndex.Fold(_words).Split(' ', StringSplitOptions.RemoveEmptyEntries);
		bool Fits(Svc r) => words.All(w => r.Find.Contains(w, StringComparison.Ordinal)) || words.Length == 1 && r.S.Pid != 0u && r.S.Pid.ToString(CultureInfo.InvariantCulture) == words[0];
		List<Svc> found = words.Length == 0 ? all : all.Where(Fits).ToList();
		_parts.Set(Enum.GetValues<G>().Select(g => new Part { Is = g, Word = WordOf(g), Count = found.Count(r => In(r, g)) }).ToList());
		IEnumerable<Svc> shown = found.Where(r => In(r, _group));
		bool up = _list.Up;
		C by = (C)_list.Sort;
		IOrderedEnumerable<Svc> Order<T>(Func<Svc, T> key, IComparer<T>? how = null)
		{
			// (what has the words in its name comes before what only tells of them)
			IOrderedEnumerable<Svc> first = shown.OrderBy(r => words.Length > 0 && !words.All(w => r.First.Contains(w, StringComparison.Ordinal)));
			return up ? first.ThenBy(key, how) : first.ThenByDescending(key, how);
		}
		IOrderedEnumerable<Svc> o = by switch
		{
			C.Cpu => Order(r => Math.Round(r.Cpu, 3)), C.Memory => Order(r => r.Memory), C.Pid => Order(r => r.S.Pid), C.State => Order(r => r.Failed ? 0 : r.S.State switch { SvcFacts.Running => 2, SvcFacts.Stopped => 3, _ => 1 }),
			C.Starts => Order(r => r.S.Start switch { "With Windows" => 0, "Automatic" => 1, "Automatic (later)" => 2, "By hand" => 3, _ => 4 }), _ => Order(r => Cell(r, by), StringComparer.CurrentCultureIgnoreCase)
		};
		_rows.Set(o.ThenBy(r => r.S.Title, StringComparer.CurrentCultureIgnoreCase).ToList());
		_list.Nothing = Nothing;
		_list.Forget();
		_list.Refresh();
		_side.Select(_group, show: false, tell: false);
		_side.Refresh();
		Tell();
	}

	private void Tell()
	{
		bool have = _have[_drivers ? 1 : 0];
		int n = _rows.Count, all = Mine.Count(), picked = _list.Picked.Count;
		string what = _drivers ? "driver" : "service";
		_count.Text = !have ? "" : (n == all ? RegText.Many(n, what, what + "s") : n.ToString(CultureInfo.CurrentCulture) + " of " + RegText.Many(all, what, what + "s")) + (picked > 1 ? "  ·  " + picked + " chosen" : "");
		_right.Text = !have ? "" : Mine.Count(r => r.S.State == SvcFacts.Running).ToString(CultureInfo.CurrentCulture) + " running";
		Marks();
	}

	private List<Svc> Picked() => _list.Picked.Select(k => _rows.One(k)).Where(r => r != null).Select(r => r!).OrderBy(r => _rows.IndexOf(r.S.Name)).ToList();

	internal void Reveal(string name)
	{
		int which = _drivers ? 1 : 0;
		if (!_have[which])
		{
			_wanted = name;
			return;
		}
		Svc? r = _all[which].GetValueOrDefault(name) ?? _all[which].Values.FirstOrDefault(x => x.S.Name.StartsWith(name + "_", StringComparison.OrdinalIgnoreCase));
		if (r == null)
		{
			if (!_drivers && !_have[1])
			{
				(_drivers, _wanted) = (true, name);
				Look(anew: true, then: Kinds);
			}
			else if (_all[1 - which].ContainsKey(name))
			{
				_drivers = !_drivers;
				Kinds();
				Filter();
				Reveal(name);
			}
			else
			{
				Say("There is no service or driver called \"" + name + "\".");
			}
			return;
		}
		Cover("", null);
		if (_rows.IndexOf(r.S.Name) < 0)
		{
			_group = G.All;
			_words = "";
			_find.Text = "";
			Filter();
		}
		_list.Select(r.S.Name, show: false, tell: false);
		_list.Show(_rows.IndexOf(r.S.Name), middle: true);
		Choose();
		_list.Keys.Focus();
	}

	private void To(G g)
	{
		Cover("", null);
		if (g != _group)
		{
			_group = g;
			Keep("group", g.ToString());
			Filter();
			_list.Top();
			_list.Refresh();
		}
	}

	private FilesButton[] _kinds = Array.Empty<FilesButton>();

	private void Kinds()
	{
		if (_kinds.Length > 1)
		{
			(_kinds[0].On, _kinds[1].On) = (!_drivers, _drivers);
		}
	}

	internal void Show(bool drivers)
	{
		Cover("", null);
		if (_drivers == drivers)
		{
			return;
		}
		_drivers = drivers;
		Keep("drivers", drivers ? "1" : null);
		Kinds();
		_list.Select(null, show: false, tell: false);
		Filter();
		_list.Top();
		Choose();
		Look(anew: true, then: static delegate { });   // (also when another one is on its way: that one reads the other list)
	}

	// ----- the parts of the window

	private static readonly (C Is, string Word, double Wide, bool Right, bool First)[] Cols =
	{
		(C.Title, "Name", 240.0, false, true), (C.State, "State", 74.0, false, true), (C.Starts, "Starts", 164.0, false, true), (C.Cpu, "Processor", 76.0, true, true), (C.Memory, "Memory", 72.0, true, true),
		(C.Pid, "ID", 64.0, true, false), (C.Name, "Short name", 150.0, false, false), (C.About, "What it does", 260.0, false, false), (C.Maker, "Made by", 150.0, false, false), (C.Group, "Group", 120.0, false, false), (C.Command, "Command", 260.0, false, false)
	};

	private HashSet<C> Shown => Kept("columns") is string s ? s.Split(',').Select(p => Enum.TryParse(p, out C c) ? c : C.Title).Append(C.Title).ToHashSet() : Cols.Where(c => c.First).Select(c => c.Is).ToHashSet();

	private RegSheet List()
	{
		HashSet<C> shown = Shown;
		RegSheet s = new RegSheet(L, _rows, Cols.Where(c => shown.Contains(c.Is)).Select(c => new SheetColumn(c.Is, c.Word, c.Wide, right: c.Right, stretch: c.Is == C.Title, group: c.Is == C.Command ? RegSheet.Ways : "")), "Services") { Nothing = Nothing };
		if (Kept("layout") is string kept)
		{
			s.Layout = kept;
		}
		s.Sorted = delegate { Filter(); };
		s.Changed = delegate { Keep("layout", s.Layout); };
		s.Chosen = delegate { Choose(); Tell(); };
		s.Opened = delegate { FirstKey(); };
		s.Copied = () => CopyText(s.Lines());
		s.Menu = RowMenu;
		return s;
	}

	protected override void Fill()
	{
		_side = new RegSheet(L, _parts, new[] { new SheetColumn(C.Title, "Group", 120.0, stretch: true), new SheetColumn(C.Count, "How many", 46.0, right: true) }, "Groups", heads: false, side: true) { Hint = (row, _) => TipOf(_parts.Rows[row].Is) is { Length: > 0 } t ? t : null };
		_side.Chosen = delegate { if (_side.Focused is G g) { To(g); } };
		DockPanel side = new DockPanel();
		_kinds = new[]
		{
			new FilesButton(L, 0, "Services", "The services (Ctrl+1)", delegate { Show(false); }) { Height = 28.0, Focusable = true },
			new FilesButton(L, 0, "Drivers", "The drivers (Ctrl+2)", delegate { Show(true); }) { Height = 28.0, Focusable = true, Margin = new Thickness(2.0, 0.0, 0.0, 0.0) },
			new FilesButton(L, 0, "Tasks", "The scheduled tasks, in a window of their own (Ctrl+3)", delegate { TskWindow.Open(); }) { Height = 28.0, Focusable = true, Margin = new Thickness(2.0, 0.0, 0.0, 0.0) }
		};
		StackPanel kinds = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(Mac ? 8.0 : 6.0, Mac ? 0.0 : 8.0, 6.0, 8.0) };
		foreach (FilesButton b in _kinds)
		{
			kinds.Children.Add(b);
		}
		Kinds();
		DockPanel.SetDock(kinds, Dock.Top);
		side.Children.Add(kinds);
		side.Children.Add(_side);
		Side(side, 212.0, 200.0, 360.0);

		_list = List();
		(Grid field, _find) = Field("Search by name, purpose, maker or file", double.NaN);
		field.Margin = new Thickness(Mac ? 6.0 : 8.0, 0.0, Mac ? 6.0 : 8.0, 0.0);
		_find.Text = _words;
		_find.TextChanged += delegate
		{
			_words = _find.Text;
			if (_words.Length > 0)
			{
				Cover("", null);
			}
			Filter();
			_list.Top();
			_list.Refresh();
		};
		_find.PreviewKeyDown += delegate(object _, KeyEventArgs e)
		{
			if (e.Key is Key.Down or Key.Enter && _rows.Count > 0)
			{
				e.Handled = true;
				_list.Select(_list.Focused is object f && _rows.IndexOf(f) >= 0 ? f : _rows.Key(0), show: true);
				_list.Keys.Focus();
			}
		};
		Middle.Children.Add(field);
		Tools.Children.Add(Group(ActMenu(0xE8AB, "Compare", "What is different from before, or from another PC", CompareMenu), ActMenu(0xE712, "", "More", MoreMenu)));
		_count = Text("", 12.0, L.Ink2);
		_right = Text("", 12.0, L.Ink2);
		DockPanel.SetDock(_right, Dock.Right);
		_right.Margin = new Thickness(16.0, 0.0, 0.0, 0.0);
		Foot.Children.Add(_right);
		Foot.Children.Add(_count);
		Layout(_list);
		_compared = null;
		_page = null;
		Filter();
		Choose();
	}

	protected override void BackToWork() => _list.Keys.Focus();

	protected override bool Pressed(Key key, bool ctrl, bool shift, bool alt)
	{
		switch (key)
		{
			case Key.F when ctrl && !shift && !alt:
				_find.Focus();
				_find.SelectAll();
				return true;
			case Key.F5 when !ctrl && !alt:
				Look(anew: true, then: static delegate { });
				Forgotten();
				return true;
			case Key.Escape when Covered:
				Cover("", null);
				_compared = null;
				_list.Keys.Focus();
				return true;
			case Key.Escape when _find.Text.Length > 0:
				_find.Text = "";
				_list.Keys.Focus();
				return true;
			case Key.D1 or Key.NumPad1 when ctrl: Show(false); return true;
			case Key.D2 or Key.NumPad2 when ctrl: Show(true); return true;
			case Key.D3 or Key.NumPad3 when ctrl: TskWindow.Open(); return true;
			case Key.E when ctrl && !shift: AskExport(); return true;
			case Key.S when ctrl && shift: Orders(SvcOrder.Start); return true;
			case Key.X when ctrl && shift: Orders(SvcOrder.Stop); return true;
			case Key.R when ctrl && shift: Orders(SvcOrder.Restart); return true;
			default: return false;
		}
	}

	private ContextMenu? RowMenu()
	{
		List<Svc> all = Picked();
		if (all.Count == 0)
		{
			return null;
		}
		Svc one = all[0];
		bool single = all.Count == 1;
		List<object> rows = new List<object>
		{
			TaskbarContextMenu.Leaf("Start", 0xE768, delegate { Orders(SvcOrder.Start); }), TaskbarContextMenu.Leaf("Stop", 0xE71A, delegate { Orders(SvcOrder.Stop); }), TaskbarContextMenu.Leaf("Restart", 0xE72C, delegate { Orders(SvcOrder.Restart); }), TaskbarContextMenu.Sep(),
			TaskbarContextMenu.Sub("How it starts", Enum.GetValues<ServiceTable.Starts>().Where(s => !_drivers || s != ServiceTable.Starts.Later).Select(s => (object)TaskbarContextMenu.Check(ServiceTable.StartWords[(int)s], single && one.S.Start == ServiceTable.StartWords[(int)s], delegate { Starts(all, s); })).ToArray()),
			TaskbarContextMenu.Leaf("Put back as it was", delegate { PutBack(all); }, all.Any(r => In(r, G.Changed))), TaskbarContextMenu.Sep()
		};
		((MenuItem)rows[0]).IsEnabled = all.Any(CanStart);
		((MenuItem)rows[1]).IsEnabled = ((MenuItem)rows[2]).IsEnabled = all.Any(CanStop);
		if (single)
		{
			rows.Add(TaskbarContextMenu.Leaf("Show its process", delegate { ToProcess(one); }, one.S.Pid != 0u));
			rows.Add(TaskbarContextMenu.Leaf("Show its file", 0xE838, delegate { ToFile(_more?.Mine is { Length: > 0 } f && _shownFor == one.S.Name ? f : one.S.File); }));
			rows.Add(TaskbarContextMenu.Leaf("Open its key in Registry", 0xE8A7, delegate { ToKey(one); }));
			rows.Add(TaskbarContextMenu.Leaf("Search online", 0xE774, delegate { ActivityWindow.SearchOnline(one.S.Title + " " + one.S.Name + " service"); }));
			rows.Add(TaskbarContextMenu.Sep());
		}
		rows.Add(TaskbarContextMenu.Sub("Copy", TaskbarContextMenu.Leaf("Name", delegate { CopyText(string.Join("\r\n", all.Select(r => r.S.Title))); }), TaskbarContextMenu.Leaf("Short name", delegate { CopyText(string.Join("\r\n", all.Select(r => r.S.Name))); }), TaskbarContextMenu.Leaf("Command", delegate { CopyText(string.Join("\r\n", all.Select(r => r.S.Path))); }), TaskbarContextMenu.Leaf(single ? "This line" : "These lines", delegate { CopyText(_list.Lines()); })));
		return Menu(rows.ToArray());
	}

	private ContextMenu MoreMenu()
	{
		HashSet<C> shown = Shown;
		return Menu(TaskbarContextMenu.Leaf("Refresh", 0xE72C, delegate { Look(anew: true, then: static delegate { }); Forgotten(); }),
			TaskbarContextMenu.Sub("Columns", Cols.Where(c => c.Is != C.Title).Select(c => (object)TaskbarContextMenu.Check(c.Word, shown.Contains(c.Is), on => Column(c.Is, on))).ToArray()),
			TaskbarContextMenu.Leaf("Export the list…", 0xEDE1, AskExport), TaskbarContextMenu.Sep(),
			TaskbarContextMenu.Leaf("Put everything changed here back…", PutAllBack, Mine.Any(r => In(r, G.Changed))), TaskbarContextMenu.Sep(),
			TaskbarContextMenu.Leaf("Scheduled tasks", delegate { TskWindow.Open(); }), TaskbarContextMenu.Leaf("Activity", delegate { ActivityWindow.Show("Services"); }), TaskbarContextMenu.Leaf("Windows' own list", delegate { TaskbarContextMenu.LaunchWith("mmc.exe", "services.msc"); }));
	}

	private void Column(C c, bool on)
	{
		HashSet<C> shown = Shown;
		_ = on ? shown.Add(c) : shown.Remove(c);
		Keep("columns", string.Join(",", Cols.Where(x => shown.Contains(x.Is)).Select(x => x.Is)));
		object? focus = _list.Focused;
		_list = List();
		Replace(_list);
		Filter();
		if (focus != null)
		{
			_list.Select(focus, show: true, tell: false);
		}
	}
}
