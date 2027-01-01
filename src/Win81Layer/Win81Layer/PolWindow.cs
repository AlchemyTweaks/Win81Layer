#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// The policies of Windows: categories at the left, policies with their state in the middle, and at the right what one of them does,
// its options and what exactly it writes. Nothing is written before Apply is pressed.
internal sealed partial class PolWindow : SmallApp
{
	private enum C { Title, State, Side }

	internal static void Open(string? search = null)
	{
		PolWindow? w = All<PolWindow>().FirstOrDefault(x => x.IsVisible);
		if (w == null)
		{
			w = new PolWindow(search);
			w.Present();
			return;
		}
		w.Front();
		if (search != null)
		{
			w.Search(search);
		}
	}

	// One policy for the computer or for the user.
	internal sealed class Row
	{
		internal Policy P = null!;

		internal bool Machine;

		internal PolState State;     // in the policy object

		internal PolState Real;      // in the registry

		internal string Id => (Machine ? "M" : "U") + P.Id;

		internal bool Outside => State == PolState.NotConfigured && Real != PolState.NotConfigured;
	}

	// The definitions are read once and shared by all windows.
	private static Task<(PolBook Book, PolIndex Index, Dictionary<string, HashSet<string>> Names)>? _shared;

	private readonly IPolicyStore _store;

	private PolBook? _book;

	private PolIndex? _index;

	private Dictionary<string, HashSet<string>> _names = new Dictionary<string, HashSet<string>>();

	private readonly Dictionary<string, Row> _rows = new Dictionary<string, Row>(StringComparer.Ordinal);

	private readonly Categories _tree = new Categories();

	private readonly ListSource<Row> _shown;

	private RegSheet _cats = null!, _list = null!;

	private TextBox _find = null!;

	private TextBlock _count = null!, _right = null!;

	private string _words = "", _nothing = "";

	private int _side;              // 0 both, 1 computer, 2 user

	private bool _onlySet, _onlyFit;

	private PolCategory? _in;       // null: all

	private List<Policy>? _found;   // the answer of the search in its order, null without one

	private PolChanges? _changes;

	internal static string? QaFolder;

	private PolChanges Changes => _changes ??= new PolChanges(QaFolder ?? PolBook.Folder);

	internal PolWindow(string? search = null, StyleKind? kind = null, bool? glass = null, IPolicyStore? store = null) : base("pol", "Policies", Path.Combine(Environment.SystemDirectory, "mmc.exe"), 1180.0, 740.0, 860.0, 480.0, kind: kind, glass: glass)
	{
		_store = store ?? PolStores.Make();
		_shown = new ListSource<Row>((r, c) => (C)c switch { C.Title => r.P.Title, C.State => StateWord(r), _ => r.Machine ? "Computer" : "User" }, r => r.Id)
		{
			Pictures = r => RegArt.State(L, (int)(r.Outside ? r.Real : r.State)),
			Tones = (r, c) => c == (int)C.Side || c == (int)C.State && r.State == PolState.NotConfigured ? SheetTone.Quiet : SheetTone.Ink
		};
		_words = search ?? "";
		_side = int.TryParse(Kept("side"), out int s) ? Math.Clamp(s, 0, 2) : 0;
		Dress();
		Load();
	}

	protected override (string Tool, string? Where)? AsAdmin => (ToolRun.Policy, _words);

	internal static string WordOf(PolState s) => s switch { PolState.Enabled => "Enabled", PolState.Disabled => "Disabled", _ => "Not configured" };

	private static string StateWord(Row r) => r.Outside ? WordOf(r.Real) + " elsewhere" : WordOf(r.State);

	private void Off<T>(Func<T> work, Action<T> then) => Task.Run(work).ContinueWith(t => Dispatcher.BeginInvoke((Action)delegate
	{
		if (IsOver)
		{
			return;
		}
		if (t.Exception?.GetBaseException() is Exception ex)
		{
			Logger.Log("Pol: " + ex);
			if (_book == null)
			{
				_list.Nothing = _nothing = "The policies of this PC could not be read.";
				_list.Refresh();
			}
			Say("That did not work: " + ex.Message, 7.0);
		}
		else
		{
			then(t.Result);
		}
	}), TaskScheduler.Default);

	// ----- reading

	internal static (PolBook, PolIndex, Dictionary<string, HashSet<string>>) Prepare(PolBook b)
	{
		PolIndex i = new PolIndex(b);
		Dictionary<string, HashSet<string>> names = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
		foreach ((string key, string name) in b.Policies.SelectMany(PolRules.Names))
		{
			(names.TryGetValue(key, out HashSet<string>? all) ? all : names[key] = new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Add(name);
		}
		return (b, i, names);
	}

	private void Load()
	{
		_nothing = "Reading the policies of this PC…";
		_list.Nothing = _nothing;
		if (_shared is { IsFaulted: true })
		{
			_shared = null;
		}
		_shared ??= Task.Run(() => Prepare(PolBook.Load()));
		Task<(PolBook Book, PolIndex Index, Dictionary<string, HashSet<string>> Names)> t = _shared;
		Off(() => (t.Result, now: States(t.Result.Book, t.Result.Names)), r =>
		{
			(_book, _index, _names) = r.Item1;
			Take(r.now);
			_tree.Book = _book;
			_nothing = "";
			Fitted();
			if (_words.Length > 0)
			{
				Search(_words);
			}
			else
			{
				Refilter();
			}
		});
	}

	private bool Others(string key, string name) => _names.TryGetValue(key, out HashSet<string>? all) && all.Contains(name);

	private static bool Policies(string key) => key.StartsWith(@"Software\Policies\", StringComparison.OrdinalIgnoreCase) || key.StartsWith(@"Software\Microsoft\Windows\CurrentVersion\Policies", StringComparison.OrdinalIgnoreCase);

	private sealed record Now(List<(string Id, Policy P, bool Machine, PolState State, PolState Real)> All, string? Error);

	// How everything stands, in the policy object and in the registry.
	private Now States(PolBook b, Dictionary<string, HashSet<string>> names)
	{
		List<(string, Policy, bool, PolState, PolState)> all = new List<(string, Policy, bool, PolState, PolState)>(b.Policies.Count * 2);
		string? error = null;
		bool Other(string key, string name) => names.TryGetValue(key, out HashSet<string>? n) && n.Contains(name);
		foreach (bool machine in new[] { true, false })
		{
			PolView view;
			try
			{
				view = _store.View(machine);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
			{
				(view, error) = (new PolTable(), ex.Message);
			}
			PolView real = AppsKept.Qa ? QaReal?.Invoke(machine) ?? new PolTable() : new PolRegistry(machine);
			foreach (Policy p in b.Policies.Where(p => machine ? p.Machine : p.User))
			{
				PolState s = PolRules.State(p, view, Other);
				all.Add(((machine ? "M" : "U") + p.Id, p, machine, s, view.Marks ? Policies(p.Key) ? PolRules.State(p, real, Other) : PolState.NotConfigured : s));
			}
		}
		return new Now(all, error);
	}

	internal static Func<bool, PolView>? QaReal;

	private void Take(Now now)
	{
		foreach ((string id, Policy p, bool machine, PolState state, PolState real) in now.All)
		{
			if (!_rows.TryGetValue(id, out Row? r))
			{
				_rows[id] = r = new Row { P = p, Machine = machine };
			}
			(r.State, r.Real) = (state, real);
		}
		if (now.Error != null)
		{
			Say(now.Error, 9.0);
		}
	}

	private void Again(Action? then = null)
	{
		if (_book is PolBook b)
		{
			Off(() => States(b, _names), now =>
			{
				Take(now);
				Fitted();
				Refilter();
				then?.Invoke();
			});
		}
	}

	// ----- the parts

	protected override void Fill()
	{
		_cats = new RegSheet(L, _tree, new[] { new SheetColumn(C.Title, "Category", 200.0, stretch: true) }, "Categories", heads: false, side: true) { Tree = true };
		_tree.Art = RegArt.Folder(L);
		_cats.Branched = r => { _tree.Toggle(r); _cats.Refresh(); };
		_cats.Opened = _cats.Branched;
		_cats.Chosen = delegate
		{
			PolCategory? to = (_cats.Focused as Categories.Node)?.Category;
			if (to != _in)
			{
				_in = to;
				if (_words.Length > 0)
				{
					_find.Text = "";   // (a category is another way of looking: the words go)
				}
				Refilter();
				_list.Top();
			}
		};
		DockPanel side = new DockPanel();
		StackPanel sides = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(Mac ? 8.0 : 6.0, Mac ? 0.0 : 8.0, 6.0, 8.0) };
		FilesButton[] three = new FilesButton[3];
		for (int i = 0; i < 3; i++)
		{
			int k = i;
			three[i] = new FilesButton(L, 0, new[] { "Both", "Computer", "User" }[i], new[] { "Policies for the computer and the user", "Policies for the computer", "Policies for the user" }[i], delegate
			{
				_side = k;
				Keep("side", k.ToString());
				for (int j = 0; j < 3; j++)
				{
					three[j].On = j == k;
				}
				Fitted();
				Refilter();
			}) { Height = 28.0, Focusable = true, On = _side == i, Margin = new Thickness(i == 0 ? 0.0 : 2.0, 0.0, 0.0, 0.0) };
			sides.Children.Add(three[i]);
		}
		DockPanel.SetDock(sides, Dock.Top);
		side.Children.Add(sides);
		side.Children.Add(_cats);
		Side(side, 240.0, 180.0, 480.0);

		_list = new RegSheet(L, _shown, new[] { new SheetColumn(C.Title, "Policy", 240.0, stretch: true), new SheetColumn(C.State, "State", 126.0), new SheetColumn(C.Side, "For", 76.0) }, "Policies") { Nothing = _nothing };
		_list.Sorted = delegate { Refilter(); };
		_list.Chosen = delegate { Choose(_list.Focused is object k ? _shown.One(k) : null); };
		_list.Opened = delegate { _firstOption?.Invoke(); };
		_list.Copied = () => CopyText(_list.Lines());
		_list.Menu = () => _list.Focused is object k && _shown.One(k) is Row r ? Menu(
			TaskbarContextMenu.Leaf("Not configured", () => On(r, PolState.NotConfigured), r.State != PolState.NotConfigured), TaskbarContextMenu.Leaf("Enable…", () => On(r, PolState.Enabled), r.State != PolState.Enabled), TaskbarContextMenu.Leaf("Disable…", () => On(r, PolState.Disabled), r.State != PolState.Disabled), TaskbarContextMenu.Sep(),
			TaskbarContextMenu.Leaf("Open in Registry", 0xE8A7, delegate { OpenInRegistry(r); }), TaskbarContextMenu.Leaf("Copy the title", delegate { CopyText(r.P.Title); }), TaskbarContextMenu.Leaf("Show its category", delegate { Reveal(r.P); })) : null;

		(Grid field, _find) = Field("Search all policies", double.NaN);
		field.Margin = new Thickness(Mac ? 6.0 : 8.0, 0.0, Mac ? 6.0 : 8.0, 0.0);
		_find.Text = _words;
		_find.TextChanged += delegate { Search(_find.Text); };
		_find.PreviewKeyDown += delegate(object _, KeyEventArgs e)
		{
			if (e.Key is Key.Down or Key.Enter && _shown.Count > 0)
			{
				e.Handled = true;
				_list.Select(_list.Focused is object f && _shown.IndexOf(f) >= 0 ? f : _shown.Key(0), show: true);
				_list.Keys.Focus();
			}
		};
		Middle.Children.Add(field);
		Tools.Children.Add(Group(Act(0xE71C, "Only set", "Only policies that are set", () => { _onlySet = !_onlySet; Fitted(); Refilter(); }, on: () => _onlySet), Act(0xE7F8, "For this PC", "Without policies that are for other versions of Windows", () => { _onlyFit = !_onlyFit; Fitted(); Refilter(); }, on: () => _onlyFit)));
		Tools.Children.Add(Group(Act(0xE81C, "My changes", "What was changed here", () => Page(!_mine), on: () => _mine), ActMenu(0xE712, "", "More", () => Menu(TaskbarContextMenu.Leaf("Refresh", 0xE72C, delegate { Again(); }), TaskbarContextMenu.Leaf("Files that were left out…", Skipped, _book?.Skipped.Count > 0), TaskbarContextMenu.Sep(), TaskbarContextMenu.Leaf("Put all my changes back…", PutAllBack)))));
		_count = Text("", 12.0, L.Ink2);
		_right = Text("", 12.0, L.Ink2);
		DockPanel.SetDock(_right, Dock.Right);
		DockPanel.SetDock(_count, Dock.Left);
		_right.Margin = new Thickness(16.0, 0.0, 0.0, 0.0);
		Foot.Children.Add(_right);
		Foot.Children.Add(_count);
		Layout();
		Tell();
	}

	private ColumnDefinition _wide = null!;

	private Grid _details = null!;

	private double Wide => double.TryParse(Kept("details"), NumberStyles.Float, CultureInfo.InvariantCulture, out double w) ? w : 428.0;

	private void Layout()
	{
		_wide = new ColumnDefinition { Width = new GridLength(Wide), MinWidth = 300.0 };
		Host.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 220.0 });
		Host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8.0) });
		Host.ColumnDefinitions.Add(_wide);
		RegGrip grip = new RegGrip(L, lying: false)
		{
			Now = () => _wide.ActualWidth,
			To = w => { Keep("details", Math.Clamp(w, 300.0, Math.Max(300.0, Host.ActualWidth - 230.0)).ToString("0", CultureInfo.InvariantCulture)); _wide.Width = new GridLength(Wide); }
		};
		_details = new Grid();
		Grid.SetColumn(grip, 1);
		Grid.SetColumn(_details, 2);
		Host.Children.Add(_list);
		Host.Children.Add(grip);
		Host.Children.Add(_details);
		_mineList = null;
		if (_mine)
		{
			Page(true);
		}
		else
		{
			Details();
		}
	}

	// The categories as rows: all of them at the top, then the tree.
	internal sealed class Categories : SheetSource
	{
		internal sealed class Node
		{
			internal PolCategory? Category;

			internal string Title = "";

			internal int Depth;

			internal List<Node> Kids = new List<Node>();

			internal bool Open, Seen = true;
		}

		private readonly Dictionary<PolCategory, Node> _nodes = new Dictionary<PolCategory, Node>();

		private readonly Node _all = new Node { Title = "All policies" };

		private List<Node> _tops = new List<Node>(), _rows;

		internal ImageSource? Art;

		internal Categories() => _rows = new List<Node> { _all };

		internal PolBook Book
		{
			set
			{
				_nodes.Clear();
				_tops = value.Tops.ConvertAll(c => Make(c, 0));
				Lay();
			}
		}

		private Node Make(PolCategory c, int depth)
		{
			Node n = new Node { Category = c, Title = c.Title, Depth = depth };
			_nodes[c] = n;
			n.Kids = c.Kids.ConvertAll(k => Make(k, depth + 1));
			return n;
		}

		// Only categories that hold something of this kind.
		internal void Filter(Func<Policy, bool> wanted)
		{
			bool Look(Node n)
			{
				bool any = n.Category!.Own.Exists(p => wanted(p));
				foreach (Node k in n.Kids)
				{
					any |= Look(k);
				}
				return n.Seen = any;
			}
			_tops.ForEach(n => Look(n));
			Lay();
		}

		private void Lay()
		{
			_rows = new List<Node> { _all };
			void Add(Node n)
			{
				if (n.Seen)
				{
					_rows.Add(n);
					if (n.Open)
					{
						n.Kids.ForEach(Add);
					}
				}
			}
			_tops.ForEach(Add);
		}

		internal void Toggle(int row)
		{
			_rows[row].Open = !_rows[row].Open && _rows[row].Kids.Exists(k => k.Seen);
			Lay();
		}

		internal Node? Reach(PolCategory? c)
		{
			for (PolCategory? up = c?.Up; up != null; up = up.Up)
			{
				_nodes[up].Open = true;
			}
			Lay();
			return c == null ? _all : _nodes.GetValueOrDefault(c);
		}

		internal override int Count => _rows.Count;

		internal override string Text(int row, int column) => _rows[row].Title;

		internal override object Key(int row) => _rows[row];

		internal override int IndexOf(object key) => key is Node n ? _rows.IndexOf(n) : -1;

		internal override bool Icons => true;

		internal override ImageSource? Icon(int row) => Art;

		internal override int Depth(int row) => _rows[row].Depth;

		internal override int Branch(int row) => !_rows[row].Kids.Exists(k => k.Seen) ? 0 : _rows[row].Open ? 2 : 1;
	}

	// ----- what is listed

	private bool Wanted(Row r) => (_side == 0 || r.Machine == (_side == 1)) && (!_onlySet || r.State != PolState.NotConfigured || r.Outside) && (!_onlyFit || r.P.Fit != PolFit.No);

	private IEnumerable<Row> RowsOf(Policy p)
	{
		if (_rows.TryGetValue("M" + p.Id, out Row? m))
		{
			yield return m;
		}
		if (_rows.TryGetValue("U" + p.Id, out Row? u))
		{
			yield return u;
		}
	}

	private void Fitted()
	{
		if (_book != null)
		{
			_tree.Filter(p => RowsOf(p).Any(Wanted));
			_cats.Refresh();
			_cats.Select(_tree.Reach(_in), show: false, tell: false);
		}
	}

	private static IEnumerable<Policy> Below(PolCategory c) => c.Own.Concat(c.Kids.SelectMany(Below));

	private void Refilter()
	{
		if (_book == null)
		{
			return;
		}
		IEnumerable<Row> q = (_found ?? (_in != null ? Below(_in) : _book.Policies)).SelectMany(RowsOf).Where(Wanted);
		_list.InOrder = _found != null;   // (what was searched for stands in the order of the search)
		if (_found == null)
		{
			q = (C)_list.Sort switch
			{
				C.State => q.OrderBy(r => StateWord(r), StringComparer.Ordinal).ThenBy(r => r.P.Title, StringComparer.CurrentCultureIgnoreCase),
				C.Side => q.OrderBy(r => r.Machine ? 0 : 1).ThenBy(r => r.P.Title, StringComparer.CurrentCultureIgnoreCase),
				_ => q.OrderBy(r => r.P.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Machine ? 0 : 1)
			};
			q = _list.Up ? q : q.Reverse();
		}
		List<Row> rows = q.ToList();
		_shown.Set(rows);
		_list.Nothing = _found != null ? "No policy has all of these words." : _onlySet ? "Nothing is set here." : "";
		_list.Refresh();
		Tell();
	}

	private CancellationTokenSource _stop = new CancellationTokenSource();

	internal void Search(string text)
	{
		if (_find.Text != text)
		{
			_find.Text = text;   // (comes back here)
			return;
		}
		_words = text;
		_stop.Cancel();
		CancellationTokenSource stop = _stop = new CancellationTokenSource();
		if (_index is not PolIndex index)
		{
			return;
		}
		if (_mine && text.Length > 0)
		{
			Page(false);
		}
		if (text.Trim().Length == 0)
		{
			_found = null;
			Refilter();
			return;
		}
		Off(() => index.Find(text, stop.Token), found =>
		{
			if (stop.IsCancellationRequested)
			{
				return;
			}
			_found = found;
			Refilter();
			_list.Top();
		});
	}

	private void Reveal(Policy p)
	{
		_find.Text = "";
		_in = p.In;
		Fitted();
		_cats.Select(_tree.Reach(p.In), show: true, tell: false);
		Refilter();
		if (_row != null)
		{
			_list.Select(_row.Id, show: true, tell: false);
		}
	}

	private void Tell()
	{
		if (_book is not PolBook b)
		{
			_count.Text = "";
			return;
		}
		int set = _shown.Rows.Count(r => r.State != PolState.NotConfigured), outside = _shown.Rows.Count(r => r.Outside);
		_count.Text = RegText.Many(_shown.Count, "policy", "policies") + (set > 0 ? "  ·  " + set.ToString("N0") + " set" : "") + (outside > 0 ? "  ·  " + outside.ToString("N0") + " set elsewhere" : "");
		_right.Text = _store.Note != null ? "Written directly into the registry" : "";
	}

	private void Skipped() => Say(RegText.Many(_book!.Skipped.Count, "file", "files") + " could not be read: " + string.Join("; ", _book.Skipped.Take(3)) + (_book.Skipped.Count > 3 ? " and others" : ""), 12.0);

	// ----- keys

	protected override bool Pressed(Key key, bool ctrl, bool shift, bool alt)
	{
		switch (key)
		{
		case Key.F when ctrl: case Key.L when ctrl: _find.Focus(); _find.SelectAll(); return true;
		case Key.F5: Again(); return true;
		case Key.S when ctrl: Apply(); return true;
		case Key.Escape when _mine: Page(false); _list.Keys.Focus(); return true;
		case Key.Escape when _find.IsKeyboardFocused && _find.Text.Length > 0: _find.Text = ""; return true;
		case Key.Escape when Dirty: Revert(); _list.Keys.Focus(); return true;
		}
		if (Keyboard.FocusedElement is TextBoxBase)
		{
			return false;
		}
		if (key == Key.C && ctrl && _list.HasKeys && _row != null)
		{
			CopyText(_row.P.Title);
			return true;
		}
		return false;
	}

	protected override void BackToWork() => _list.Keys.Focus();

	protected override bool MayClose()
	{
		if (!Dirty)
		{
			return true;
		}
		Ask("\"" + _row!.P.Title + "\" was changed but not applied.", ("Apply", delegate { Apply(Close); }), ("Close without it", delegate { Revert(); Close(); }));
		return false;
	}

	private long _seen;

	protected override void OnActivated(EventArgs e)
	{
		base.OnActivated(e);
		// gpedit.msc or a refresh may have changed something while one was elsewhere
		if (_book != null && !AppsKept.Qa && Environment.TickCount64 - _seen > 3000)
		{
			_seen = Environment.TickCount64;
			if (!Dirty)
			{
				Again(() => Anew(onlyNew: true));
			}
		}
	}

	protected override void Over()
	{
		_stop.Cancel();
		// (some megabytes of texts: they go with the last window and are back in a moment from the kept file)
		if (!All<PolWindow>().Any(w => w != this && w.IsVisible))
		{
			_shared = null;
		}
	}

	internal string? QaCopied;

	private void CopyText(string text)
	{
		if (AppsKept.Qa)
		{
			QaCopied = text;
			return;
		}
		try
		{
			Clipboard.SetDataObject(text, true);
		}
		catch (Exception ex)
		{
			Say("Another program holds the clipboard: " + ex.Message);
		}
	}

	// ----- for the tests

	internal static (PolBook, PolIndex, Dictionary<string, HashSet<string>>) QaBook { set => _shared = Task.FromResult(value); }

	internal bool QaReady => _book != null && _shown.Count > 0;

	internal ListSource<Row> QaRows => _shown;

	internal string QaCount => _count.Text;
}
