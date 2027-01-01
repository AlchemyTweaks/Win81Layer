#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// The scheduled tasks of this PC: groups and folders at the left, the list in the middle, and at the right in plain words what the
// chosen one does, when, as whom, and how it went the last time. What is switched off or deleted here can be put back here.
internal sealed partial class TskWindow : SvcTool
{
	private enum C { Title, State, Last, Result, Next, When, Does, Maker, Folder, Count }

	internal enum G { All, Running, Begin, Off, Failed, Others, Changed, Gone }

	internal sealed class Tsk
	{
		internal TskTask T = null!;

		internal TskBook.Deleted? Gone;   // deleted here: only its copy is left

		internal string? Doing;

		internal string? Care;

		internal object Id => Gone != null ? Gone.File : T.Path;

		private string? _find, _first;

		internal string Find => _find ??= PolIndex.Fold(string.Join('\n', T.Path, T.About, T.Maker, T.Account, string.Join('\n', T.When), string.Join('\n', T.Acts.Select(a => a.What + " " + a.File + " " + a.Arguments))));

		internal string First => _first ??= PolIndex.Fold(T.Name);

		internal string State => Doing ?? (Gone != null ? "Deleted" : T.Failed && T.State != TskTask.Off ? "Failed" : T.StateName);

		internal SvcArt.Mood Mood => Doing != null ? SvcArt.Mood.Half : Gone != null || T.State == TskTask.Off ? SvcArt.Mood.Off : T.State == TskTask.Running ? SvcArt.Mood.Runs : T.State == TskTask.Queued ? SvcArt.Mood.Half : T.Failed ? SvcArt.Mood.Bad : SvcArt.Mood.Rest;

		internal bool Begins => T.When.Any(w => w.Contains(" sign", StringComparison.Ordinal) || w.StartsWith("When this PC starts", StringComparison.Ordinal));
	}

	// A path that is given is shown.
	internal static void Open(string? name = null)
	{
		TskWindow? w = All<TskWindow>().FirstOrDefault(x => x.IsVisible);
		if (w == null)
		{
			new TskWindow(name).Present();
			return;
		}
		w.Front();
		if (name != null)
		{
			w.Reveal(name);
		}
	}

	private readonly ITskHost _host;

	private List<Tsk> _all = new List<Tsk>();

	private bool _have, _reading;

	private G _group;

	private string _folder = "";   // "": all of them

	private string _words = "";

	private string? _wanted;

	private Dictionary<string, bool> _before = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

	private HashSet<string> _running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private readonly ListSource<Tsk> _rows;

	private sealed class Part
	{
		internal G Is;

		internal string Word = "";

		internal int Count;
	}

	private readonly ListSource<Part> _parts;

	private readonly TskFolders _folders = new TskFolders();

	private RegSheet _list = null!, _side = null!, _tree = null!;

	private TextBox _find = null!;

	private TextBlock _count = null!, _right = null!;

	private readonly DispatcherTimer _tick;

	private long _readAt;

	internal TskWindow(string? name = null, StyleKind? kind = null, bool? glass = null, ITskHost? host = null) : base("tsk", "Scheduled tasks", 1320.0, 800.0, kind, glass)
	{
		_host = host ?? new TskReal();
		_wanted = name;
		_group = Enum.TryParse(Kept("group"), out G g) && name == null && g != G.Gone ? g : G.All;
		_rows = new ListSource<Tsk>((r, c) => Cell(r, (C)c), r => r.Id)
		{
			Pictures = r => SvcArt.State(L, r.Mood, r.Care != null),
			Tones = (r, c) => (C)c switch
			{
				C.Title => SheetTone.Ink,
				C.State => r.Doing != null ? SheetTone.Quiet : r.State == "Failed" ? SheetTone.Bad : r.T.State == TskTask.Running ? SheetTone.Ink : SheetTone.Quiet,
				C.Result => r.T.Failed ? SheetTone.Bad : SheetTone.Quiet,
				_ => SheetTone.Quiet
			}
		};
		_parts = new ListSource<Part>((p, c) => (C)c == C.Count ? p.Count.ToString(CultureInfo.CurrentCulture) : p.Word, p => p.Is)
		{
			Pictures = p => p.Is switch
			{
				G.Running => SvcArt.State(L, SvcArt.Mood.Runs, false), G.Begin => SvcArt.Sign(L, 0xE7E8), G.Off => SvcArt.State(L, SvcArt.Mood.Off, false), G.Failed => SvcArt.State(L, SvcArt.Mood.Bad, false),
				G.Others => SvcArt.Sign(L, 0xE77B), G.Changed => SvcArt.Sign(L, 0xE70F), G.Gone => SvcArt.Sign(L, 0xE74D), _ => SvcArt.Sign(L, 0xE8FD)
			},
			Tones = (_, c) => (C)c == C.Count ? SheetTone.Quiet : SheetTone.Ink
		};
		_tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3.0) };
		_tick.Tick += delegate { Peek(); };
		Activated += delegate { Live(true); };
		Deactivated += delegate { Live(false); };
		StateChanged += delegate { Live(WindowState != WindowState.Minimized && IsActive); };
		Dress();
		Look();
	}

	// While it is in front it is asked which ones run, which costs next to nothing. All of them are read again only when the window comes back after a while.
	internal void Live(bool on)
	{
		if (on == _tick.IsEnabled || IsOver)
		{
			return;
		}
		_tick.IsEnabled = on;
		if (on && _have && Environment.TickCount64 - _readAt > 20000L)
		{
			Look();
		}
	}

	protected override void Over() => _tick.Stop();

	// (below a form the list may stand on any task: that one is not what was meant)
	protected override (string Tool, string? Where)? AsAdmin => (ToolRun.Tsk, Covered ? null : _list.Focused as string);

	protected override bool HasWork => Covered;

	internal (string? Where, bool Work) QaAsAdmin => (AsAdmin?.Where, HasWork);

	private static string Cell(Tsk r, C c) => c switch
	{
		C.Title => r.T.Name,
		C.State => r.State,
		C.Last => r.Gone != null ? "" : When(r.T.Last),
		C.Result => r.Gone != null || r.T.Last == default && r.T.Result == TskWords.Never ? "" : TskWords.Result(r.T.Result),
		C.Next => r.Gone != null || r.T.State == TskTask.Off ? "" : When(r.T.Next),
		C.When => r.T.When.Length == 0 ? "Only by hand or by a program" : r.T.When.Length == 1 ? r.T.When[0] : r.T.When[0] + ", and " + (r.T.When.Length - 1) + " more",
		C.Does => r.T.Acts.Length == 0 ? "" : r.T.Acts[0].What + (r.T.Acts.Length > 1 ? ", and " + (r.T.Acts.Length - 1) + " more" : ""),
		C.Maker => r.T.Maker,
		C.Folder => r.T.Folder == "\\" ? "" : r.T.Folder.Substring(1),
		_ => ""
	};

	// ----- reading

	internal double QaRead;

	private static Tsk Row(TskTask t) => new Tsk { T = t, Care = TskCare.Of(t) };

	private static Tsk Row(TskBook.Deleted d)
	{
		TskTask t = new TskTask { Path = d.Path, Name = d.Path.Substring(d.Path.LastIndexOf('\\') + 1), Result = TskWords.Never };
		try { t.Xml = TskBook.Text(d.File); } catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException) { Logger.Log("Tasks: " + ex.Message); }
		TskWords.Fill(t);
		return new Tsk { T = t, Gone = d };
	}

	private int _looks, _orders;   // (how often it was read; how often an order was given or carried out)

	internal bool QaReading => _reading;

	internal void Look(Action? then = null)
	{
		if (_reading && then == null)
		{
			return;
		}
		_reading = true;
		int mine = ++_looks, orders = _orders;
		Off(() =>
		{
			long t = System.Diagnostics.Stopwatch.GetTimestamp();
			List<Tsk> all = _host.Read(true).ConvertAll(Row);
			all.AddRange(TskBook.All().Select(Row));
			Dictionary<string, bool> before = TskBook.Before();
			QaRead = System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds;
			return (all, before);
		}, seen =>
		{
			if (mine != _looks && then == null)
			{
				return;   // a later one is on its way
			}
			_reading = false;
			if (orders != _orders)
			{
				Look(then);   // what was seen is from before an order
				return;
			}
			_readAt = Environment.TickCount64;
			Dictionary<object, string> doing = _all.Where(r => r.Doing != null).ToDictionary(r => r.Id, r => r.Doing!);
			(_all, _before, _have) = (seen.all, seen.before, true);
			foreach (Tsk r in _all)
			{
				r.Doing = doing.GetValueOrDefault(r.Id);
			}
			_running = _all.Where(r => r.T.State == TskTask.Running).Select(r => r.T.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
			_folders.Set(_all.Where(r => r.Gone == null).Select(r => r.T.Folder));
			if (_folder.Length > 0 && !_folders.Has(_folder))
			{
				_folder = "";
			}
			Filter();
			if (_wanted is string name)
			{
				_wanted = null;
				Reveal(name);
			}
			Follow();
			then?.Invoke();
		}, () => _reading = false);
	}

	private bool _peeking;

	internal int QaPeeks;

	// Which ones run now; those that began or ended since the last time are read again.
	internal void Peek()
	{
		if (!_have || _reading || _peeking)
		{
			return;
		}
		_peeking = true;
		int orders = _orders;
		HashSet<string> was = _running;
		Off(() =>
		{
			try
			{
				HashSet<string> now = _host.Running();
				return (now, moved: now.Except(was, StringComparer.OrdinalIgnoreCase).Concat(was.Except(now, StringComparer.OrdinalIgnoreCase)).Select(_host.One).Where(t => t != null).Select(t => t!).ToList());
			}
			catch (Exception ex)
			{
				Logger.Log("Tasks: " + ex);   // (nobody asked for it: it is tried again in a moment)
				return (was, new List<TskTask>());
			}
		}, seen =>
		{
			_peeking = false;
			QaPeeks++;
			if (orders != _orders)
			{
				return;   // (from before an order; the next one is in a moment)
			}
			_running = seen.Item1;
			if (seen.Item2.Count > 0)
			{
				Fresh(seen.Item2);
			}
		});
	}

	// Some of them as they are now.
	private void Fresh(List<TskTask> now)
	{
		_running = new HashSet<string>(_running, StringComparer.OrdinalIgnoreCase);
		foreach (TskTask t in now)
		{
			_ = t.State == TskTask.Running ? _running.Add(t.Path) : _running.Remove(t.Path);
			int at = _all.FindIndex(r => r.Gone == null && r.T.Path.Equals(t.Path, StringComparison.OrdinalIgnoreCase));
			if (at >= 0)
			{
				Tsk row = Row(t);
				row.Doing = _all[at].Doing;
				_all[at] = row;
			}
		}
		Filter();
		Follow();
	}

	// ----- what is shown

	private bool In(Tsk r, G g) => g == G.Gone ? r.Gone != null : r.Gone == null && g switch
	{
		G.Running => r.T.State == TskTask.Running, G.Begin => r.Begins && r.T.State != TskTask.Off, G.Off => r.T.State == TskTask.Off, G.Failed => r.T.Failed && r.T.State != TskTask.Off, G.Others => !r.T.OfWindows, G.Changed => _before.ContainsKey(r.T.Path), _ => true
	};

	private bool Under(Tsk r) => _folder.Length == 0 || r.T.Folder.Equals(_folder, StringComparison.OrdinalIgnoreCase) || _folder != "\\" && r.T.Folder.StartsWith(_folder + "\\", StringComparison.OrdinalIgnoreCase);

	private static string WordOf(G g) => g switch { G.Running => "Running", G.Begin => "With the PC or you", G.Off => "Off", G.Failed => "Failed", G.Others => "Not of Windows", G.Changed => "Changed here", G.Gone => "Deleted here", _ => "All" };

	private static string TipOf(G g) => g switch
	{
		G.Begin => "They run when this PC starts or when somebody signs in", G.Failed => "Their last run ended with an error", G.Others => "They came with other programs or were made by somebody", G.Changed => "Switched on or off in this window; each can be put back", G.Gone => "Deleted in this window. A copy of each is kept, and it can be put back", _ => ""
	};

	private string Nothing => !_have ? "Reading the tasks…" : _words.Trim().Length > 0 ? "Nothing found for \"" + _words.Trim() + "\"" + (_group != G.All || _folder.Length > 0 ? " here" : "") : _group switch { G.Failed => "None has failed.", G.Changed => "Nothing was changed here.", G.Gone => "Nothing was deleted here.", G.Running => "None runs just now.", _ => "Nothing here." };

	private void Filter()
	{
		string[] words = PolIndex.Fold(_words).Split(' ', StringSplitOptions.RemoveEmptyEntries);
		List<Tsk> found = words.Length == 0 ? _all : _all.Where(r => words.All(w => r.Find.Contains(w, StringComparison.Ordinal))).ToList();
		List<Tsk> here = _folder.Length == 0 ? found : found.Where(Under).ToList();
		_parts.Set(Enum.GetValues<G>().Select(g => new Part { Is = g, Word = WordOf(g), Count = here.Count(r => In(r, g)) }).ToList());
		_folders.Counts(found.Where(r => r.Gone == null).Select(r => r.T.Folder));
		IEnumerable<Tsk> shown = here.Where(r => In(r, _group));
		bool up = _list.Up;
		C by = (C)_list.Sort;
		IOrderedEnumerable<Tsk> Order<T>(Func<Tsk, T> key, IComparer<T>? how = null)
		{
			IOrderedEnumerable<Tsk> first = shown.OrderBy(r => words.Length > 0 && !words.All(w => r.First.Contains(w, StringComparison.Ordinal)));
			return up ? first.ThenBy(key, how) : first.ThenByDescending(key, how);
		}
		// (what has no time comes last, whichever way round)
		IOrderedEnumerable<Tsk> o = by switch
		{
			C.Last => Order(r => r.T.Last == default ? up ? DateTime.MaxValue : DateTime.MinValue : r.T.Last), C.Next => Order(r => r.T.Next == default || r.T.State == TskTask.Off ? up ? DateTime.MaxValue : DateTime.MinValue : r.T.Next),
			C.State => Order(r => r.T.State == TskTask.Running ? 0 : r.State == "Failed" ? 1 : r.T.State == TskTask.Queued ? 2 : r.T.State == TskTask.Ready ? 3 : 4), _ => Order(r => Cell(r, by), StringComparer.CurrentCultureIgnoreCase)
		};
		_rows.Set(o.ThenBy(r => r.T.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.T.Path, StringComparer.OrdinalIgnoreCase).ToList());
		_list.Nothing = Nothing;
		_list.Forget();
		_list.Refresh();
		_side.Select(_group, show: false, tell: false);
		_side.Refresh();
		_tree.Select(_folders.Of(_folder), show: false, tell: false);
		_tree.Refresh();
		Tell();
	}

	private void Tell()
	{
		int n = _rows.Count, all = _all.Count(r => r.Gone == null), picked = _list.Picked.Count;
		_count.Text = !_have ? "" : (n == all || _group == G.Gone ? RegText.Many(n, "task", "tasks") : n.ToString(CultureInfo.CurrentCulture) + " of " + RegText.Many(all, "task", "tasks")) + (picked > 1 ? "  ·  " + picked + " chosen" : "");
		_right.Text = !_have ? "" : _all.Count(r => In(r, G.Running)).ToString(CultureInfo.CurrentCulture) + " running";
		Marks();
	}

	private List<Tsk> Picked() => _list.Picked.Select(k => _rows.One(k)).Where(r => r != null).Select(r => r!).OrderBy(r => _rows.IndexOf(r.Id)).ToList();

	internal void Reveal(string path)
	{
		if (!_have)
		{
			_wanted = path;
			return;
		}
		Tsk? r = _all.FirstOrDefault(x => x.Gone == null && x.T.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) ?? _all.FirstOrDefault(x => x.Gone == null && x.T.Name.Equals(path.TrimStart('\\'), StringComparison.OrdinalIgnoreCase))
			?? _all.FirstOrDefault(x => x.Gone != null && x.Gone.File.Equals(path, StringComparison.OrdinalIgnoreCase));   // (a deleted one goes by its copy)
		if (r == null)
		{
			Say("There is no task called \"" + path + "\".");
			return;
		}
		Cover("", null);
		if (_rows.IndexOf(r.Id) < 0)
		{
			(_group, _folder, _words) = (r.Gone != null ? G.Gone : G.All, "", "");
			_find.Text = "";
			Filter();
		}
		_list.Select(r.Id, show: false, tell: false);
		_list.Show(_rows.IndexOf(r.Id), middle: true);
		Choose();
		_list.Keys.Focus();
	}

	internal void To(G g)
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

	internal void Into(string folder)
	{
		Cover("", null);
		if (folder != _folder)
		{
			_folder = folder;
			Filter();
			_list.Top();
			_list.Refresh();
		}
	}

	// ----- the parts of the window

	private static readonly (C Is, string Word, double Wide, bool First)[] Cols =
	{
		(C.Title, "Name", 220.0, true), (C.State, "State", 72.0, true), (C.Last, "Last run", 124.0, true), (C.Result, "How it went", 134.0, true), (C.Next, "Next run", 124.0, true),
		(C.When, "What starts it", 220.0, false), (C.Does, "What it does", 180.0, false), (C.Maker, "Made by", 120.0, false), (C.Folder, "Folder", 220.0, false)
	};

	private HashSet<C> Shown => Kept("columns") is string s ? s.Split(',').Select(p => Enum.TryParse(p, out C c) ? c : C.Title).Append(C.Title).ToHashSet() : Cols.Where(c => c.First).Select(c => c.Is).ToHashSet();

	private RegSheet List()
	{
		HashSet<C> shown = Shown;
		RegSheet s = new RegSheet(L, _rows, Cols.Where(c => shown.Contains(c.Is)).Select(c => new SheetColumn(c.Is, c.Word, c.Wide, stretch: c.Is == C.Title)), "Tasks") { Nothing = Nothing };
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
		s.Hint = (row, kind) => (C)kind == C.Title && _rows.Rows[row].T.Folder != "\\" ? "In " + _rows.Rows[row].T.Folder : (C)kind == C.Result && _rows.Rows[row].T.Failed ? "Error " + TskWords.Code(_rows.Rows[row].T.Result) : null;
		return s;
	}

	protected override void Fill()
	{
		_side = new RegSheet(L, _parts, new[] { new SheetColumn(C.Title, "Group", 120.0, stretch: true), new SheetColumn(C.Count, "How many", 46.0, right: true) }, "Groups", heads: false, side: true) { Hint = (row, _) => TipOf(_parts.Rows[row].Is) is { Length: > 0 } t ? t : null };
		_side.Chosen = delegate { if (_side.Focused is G g) { To(g); } };
		_side.Height = RegSheet.RowH * Enum.GetValues<G>().Length + 8.0;
		_folders.Folder = RegArt.Folder(L);
		_tree = new RegSheet(L, _folders, new[] { new SheetColumn(C.Title, "Folder", 120.0, stretch: true), new SheetColumn(C.Count, "How many", 46.0, right: true) }, "Folders", heads: false, side: true) { Tree = true };
		_tree.Branched = r => { _folders.Toggle(r); _tree.Refresh(); };
		_tree.Opened = _tree.Branched;
		_tree.Chosen = delegate { if (_tree.Focused is TskFolders.Node n) { Into(n.Path); } };
		FilesButton[] kinds =
		{
			new FilesButton(L, 0, "Services", "The services (Ctrl+1)", delegate { SvcWindow.OpenPart(false); }) { Height = 28.0, Focusable = true },
			new FilesButton(L, 0, "Drivers", "The drivers (Ctrl+2)", delegate { SvcWindow.OpenPart(true); }) { Height = 28.0, Focusable = true, Margin = new Thickness(2.0, 0.0, 0.0, 0.0) },
			new FilesButton(L, 0, "Tasks", "The scheduled tasks", delegate { }) { Height = 28.0, Focusable = true, On = true, Margin = new Thickness(2.0, 0.0, 0.0, 0.0) }
		};
		StackPanel top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(Mac ? 8.0 : 6.0, Mac ? 0.0 : 8.0, 6.0, 8.0) };
		foreach (FilesButton b in kinds)
		{
			top.Children.Add(b);
		}
		TextBlock word = Text("Folders", 12.0, L.Ink2);
		word.Margin = new Thickness(Mac ? 16.0 : 14.0, 12.0, 0.0, 5.0);
		DockPanel side = new DockPanel();
		foreach (UIElement e in new UIElement[] { top, _side, word })
		{
			DockPanel.SetDock(e, Dock.Top);
			side.Children.Add(e);
		}
		side.Children.Add(_tree);
		Side(side, 232.0, 200.0, 400.0);

		_list = List();
		(Grid field, _find) = Field("Search by name, purpose, program or maker", double.NaN);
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
		Tools.Children.Add(Group(Act(0xE710, "New", "A new task (Ctrl+N)", () => NewOne()), ActMenu(0xE712, "", "More", MoreMenu)));
		_count = Text("", 12.0, L.Ink2);
		_right = Text("", 12.0, L.Ink2);
		DockPanel.SetDock(_right, Dock.Right);
		_right.Margin = new Thickness(16.0, 0.0, 0.0, 0.0);
		Foot.Children.Add(_right);
		Foot.Children.Add(_count);
		Layout(_list);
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
			case Key.F5 when !ctrl && !alt: Look(); return true;
			case Key.Escape when Covered:
				Cover("", null);
				_list.Keys.Focus();
				return true;
			case Key.Escape when _find.Text.Length > 0:
				_find.Text = "";
				_list.Keys.Focus();
				return true;
			case Key.D1 or Key.NumPad1 when ctrl: SvcWindow.OpenPart(false); return true;
			case Key.D2 or Key.NumPad2 when ctrl: SvcWindow.OpenPart(true); return true;
			case Key.N when ctrl: NewOne(); return true;
			case Key.E when ctrl: AskExport(); return true;
			case Key.S when ctrl && shift: Run(); return true;
			case Key.X when ctrl && shift: Halt(); return true;
			case Key.D when ctrl && shift: Turn(!Picked().Any(r => r.Gone == null && r.T.State != TskTask.Off)); return true;
			case Key.Delete when _list.HasKeys: Delete(); return true;
			default: return false;
		}
	}

	private ContextMenu? RowMenu()
	{
		List<Tsk> all = Picked();
		if (all.Count == 0)
		{
			return null;
		}
		if (all.All(r => r.Gone != null))
		{
			return Menu(TaskbarContextMenu.Leaf("Put back", 0xE7A7, delegate { Restore(all); }), TaskbarContextMenu.Sep(), Signed("Export…", 0xEDE1, AskExport, all.Count == 1 && all[0].T.Xml.Length > 0), TaskbarContextMenu.Leaf("Copy the name", delegate { CopyText(string.Join("\r\n", all.Select(r => r.T.Path))); }));
		}
		bool single = all.Count == 1;
		Tsk one = all[0];
		List<object> rows = new List<object>
		{
			Signed("Run now", 0xE768, Run, all.Any(CanRun)), Signed("Stop", 0xE71A, Halt, all.Any(CanHalt)), TaskbarContextMenu.Sep(),
			TaskbarContextMenu.Leaf("Switch on", delegate { Turn(true); }, all.Any(r => r.T.State == TskTask.Off)), TaskbarContextMenu.Leaf("Switch off", delegate { Turn(false); }, all.Any(r => r.T.State != TskTask.Off)),
			TaskbarContextMenu.Leaf("Put back as it was", delegate { PutBack(all); }, all.Any(r => In(r, G.Changed))), TaskbarContextMenu.Sep()
		};
		if (single)
		{
			rows.Add(Signed("Show its file", 0xE838, delegate { ToFile(one.T.File); }, one.T.File.Length > 0));
			rows.Add(TaskbarContextMenu.Leaf("Export…", 0xEDE1, AskExport));
			rows.Add(TaskbarContextMenu.Leaf("Search online", 0xE774, delegate { ActivityWindow.SearchOnline(one.T.Name + " scheduled task"); }));
		}
		rows.Add(TaskbarContextMenu.Sub("Copy", TaskbarContextMenu.Leaf("Name", delegate { CopyText(string.Join("\r\n", all.Select(r => r.T.Name))); }), TaskbarContextMenu.Leaf("Path", delegate { CopyText(string.Join("\r\n", all.Select(r => r.T.Path))); }), TaskbarContextMenu.Leaf("Command", delegate { CopyText(string.Join("\r\n", all.Select(r => CommandOf(r.T)))); }), TaskbarContextMenu.Leaf("Its description (XML)", delegate { CopyText(string.Join("\r\n", all.Select(r => r.T.Xml))); }), TaskbarContextMenu.Leaf(single ? "This line" : "These lines", delegate { CopyText(_list.Lines()); })));
		rows.Add(TaskbarContextMenu.Sep());
		rows.Add(TaskbarContextMenu.Leaf("Delete…", 0xE74D, Delete));
		return Menu(rows.ToArray());
	}

	private static MenuItem Signed(string word, int sign, Action act, bool can)
	{
		MenuItem m = (MenuItem)TaskbarContextMenu.Leaf(word, sign, act);
		m.IsEnabled = can;
		return m;
	}

	private static string CommandOf(TskTask t) => string.Join(" & ", t.Acts.Select(a => (a.File.Contains(' ') ? "\"" + a.File + "\"" : a.File) + (a.Arguments.Length > 0 ? " " + a.Arguments : "")));

	private ContextMenu MoreMenu()
	{
		HashSet<C> shown = Shown;
		return Menu(TaskbarContextMenu.Leaf("Refresh", 0xE72C, delegate { Look(); }),
			TaskbarContextMenu.Sub("Columns", Cols.Where(c => c.Is != C.Title).Select(c => (object)TaskbarContextMenu.Check(c.Word, shown.Contains(c.Is), on => Column(c.Is, on))).ToArray()),
			TaskbarContextMenu.Sep(), TaskbarContextMenu.Leaf("Bring in a task from a file…", 0xE8B5, AskImport), TaskbarContextMenu.Leaf("Put everything changed here back…", PutAllBack, _all.Any(r => In(r, G.Changed))), TaskbarContextMenu.Sep(),
			TaskbarContextMenu.Leaf("Services", delegate { SvcWindow.Open(); }), TaskbarContextMenu.Leaf("Windows' own list", delegate { Go("taskschd", delegate { TaskbarContextMenu.LaunchWith("mmc.exe", "taskschd.msc"); }); }));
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

// The folders the tasks lie in, as a tree.
internal sealed class TskFolders : SheetSource
{
	internal sealed class Node
	{
		internal string Name = "", Path = "";

		internal int Depth, Count;

		internal bool Open;

		internal readonly List<Node> Kids = new List<Node>();
	}

	private readonly Node _all = new Node { Name = "All folders", Open = true };

	private readonly Dictionary<string, Node> _by = new Dictionary<string, Node>(StringComparer.OrdinalIgnoreCase);

	private readonly List<Node> _rows = new List<Node>();

	internal ImageSource? Folder;

	internal TskFolders() => Lay();

	internal override int Count => _rows.Count;

	internal override string Text(int row, int column) => column == 0 ? _rows[row].Name : _rows[row].Count.ToString(CultureInfo.CurrentCulture);

	internal override object Key(int row) => _rows[row];

	internal override int IndexOf(object key) => key is Node n ? _rows.IndexOf(n) : -1;

	internal override bool Icons => Folder != null;

	internal override ImageSource? Icon(int row) => Folder;

	internal override int Depth(int row) => _rows[row].Depth;

	internal override int Branch(int row) => _rows[row].Kids.Count == 0 || _rows[row] == _all ? 0 : _rows[row].Open ? 2 : 1;

	internal override SheetTone Tone(int row, int column) => column == 0 ? SheetTone.Ink : SheetTone.Quiet;

	internal bool Has(string path) => path.Length == 0 || _by.ContainsKey(path);

	internal Node Of(string path) => path.Length == 0 ? _all : _by.GetValueOrDefault(path) ?? _all;

	// The folders as they are now; what was open stays open.
	internal void Set(IEnumerable<string> folders)
	{
		HashSet<string> open = _by.Where(p => p.Value.Open).Select(p => p.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
		_by.Clear();
		_all.Kids.Clear();
		Node Made(string path)
		{
			if (_by.TryGetValue(path, out Node? n))
			{
				return n;
			}
			int cut = path.LastIndexOf('\\');
			Node up = cut > 0 ? Made(path.Substring(0, cut)) : _all;
			n = new Node { Path = path, Name = path == "\\" ? "Not in a folder" : path.Substring(cut + 1), Depth = up.Depth + 1, Open = open.Contains(path) };
			up.Kids.Add(n);
			return _by[path] = n;
		}
		foreach (string f in folders.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase))
		{
			Made(f);
		}
		Lay();
	}

	// How many of what is found lie in each, with those below it.
	internal void Counts(IEnumerable<string> folders)
	{
		_all.Count = 0;
		foreach (Node n in _by.Values)
		{
			n.Count = 0;
		}
		foreach (IGrouping<string, string> g in folders.GroupBy(f => f, StringComparer.OrdinalIgnoreCase))
		{
			int n = g.Count();
			_all.Count += n;
			for (string path = g.Key; _by.TryGetValue(path, out Node? f);)
			{
				f.Count += n;
				int cut = path.LastIndexOf('\\');
				if (cut <= 0)
				{
					break;
				}
				path = path.Substring(0, cut);
			}
		}
	}

	internal void Toggle(int row)
	{
		if (_rows[row].Kids.Count > 0 && _rows[row] != _all)
		{
			_rows[row].Open = !_rows[row].Open;
			Lay();
		}
	}

	private void Lay()
	{
		_rows.Clear();
		void Put(Node n)
		{
			_rows.Add(n);
			if (n.Open)
			{
				n.Kids.ForEach(Put);
			}
		}
		Put(_all);
	}
}
