#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// The lower part of the window, one page at a time: the value that is being changed, the search, the changes made here, what is
// different between two states, and what a file would bring.
internal sealed partial class RegWindow
{
	private string _page = "";

	private RowDefinition _gripRow = null!, _pageRow = null!;

	private Grid _pagePlace = null!;

	private void Panes()
	{
		_gripRow = new RowDefinition { Height = new GridLength(0.0) };
		_pageRow = new RowDefinition { Height = new GridLength(0.0) };
		Host.RowDefinitions.Add(new RowDefinition { MinHeight = 90.0 });
		Host.RowDefinitions.Add(_gripRow);
		Host.RowDefinitions.Add(_pageRow);
		RegGrip grip = new RegGrip(L, lying: true)
		{
			Now = () => PageHigh,
			To = h => { Keep("page." + Sort(_page), Math.Clamp(h, 120.0, Math.Max(120.0, Host.ActualHeight - 110.0)).ToString("0", CultureInfo.InvariantCulture)); _pageRow.Height = new GridLength(PageHigh); }
		};
		_pagePlace = new Grid();
		Grid.SetRow(grip, 1);
		Grid.SetRow(_pagePlace, 2);
		Grid.SetRowSpan(_hints, 3);
		foreach (UIElement e in new UIElement[] { _list, grip, _pagePlace, _hints })
		{
			Host.Children.Add(e);
		}
		Build();
	}

	// (a field for one number needs little room, a list much)
	private static string Sort(string page) => page is "edit" or "other" ? page : "list";

	private double PageHigh
	{
		get
		{
			double usual = _page switch
			{
				"edit" when _draft is { Key: true } => 168.0,
				"edit" => (_draft?.Now.Type ?? 0u) switch { RegVal.Dword => 176.0, RegVal.Sz or RegVal.Expand => 178.0, _ => 290.0 } + (_draft is { Old: null, Default: false } ? 62.0 : 0.0),
				"other" => 168.0,
				_ => double.TryParse(Kept("page.list"), out double had) ? had : 280.0
			};
			return Host.ActualHeight > 250.0 ? Math.Min(usual, Host.ActualHeight - 110.0) : usual;
		}
	}

	private void Toggle(string page)
	{
		Show(_page == page ? "" : page);
		if (_page.Length == 0)
		{
			_list.Keys.Focus();
		}
	}

	internal void Show(string page)
	{
		if (_page == "search" && page != "search")
		{
			_search?.Stop();
		}
		_page = page;
		if (page != "edit")
		{
			_draft = null;
		}
		Build();
		Marks();
		if (page.Length > 0)
		{
			Action? first = _first;
			Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate { first?.Invoke(); });
		}
	}

	private FilesButton Word(string word, Action act, bool main = false) => new FilesButton(L, 0, word, word, act) { Height = 28.0, Focusable = true, On = main, Margin = new Thickness(4.0, 0.0, 0.0, 0.0), VerticalAlignment = VerticalAlignment.Center };

	private FilesButton Chip(string word, Func<bool> on, Action act, string? name = null)
	{
		FilesButton b = null!;
		b = new FilesButton(L, 0, word, name ?? word, delegate { act(); b.On = on(); }) { Height = 28.0, Focusable = true, On = on(), Margin = new Thickness(2.0, 0.0, 0.0, 0.0), VerticalAlignment = VerticalAlignment.Center };
		return b;
	}

	private TextBlock _told = null!;

	private void Build()
	{
		_pagePlace.Children.Clear();
		_hex = null;
		_save = null;
		_first = null;
		bool on = _page.Length > 0;
		_gripRow.Height = new GridLength(on ? 8.0 : 0.0);
		_pageRow.Height = new GridLength(on ? PageHigh : 0.0);
		if (!on)
		{
			return;
		}
		double edge = Mac ? 16.0 : 14.0;
		DockPanel all = new DockPanel();
		DockPanel head = new DockPanel { Height = 36.0, Margin = new Thickness(edge, 0.0, 8.0, 0.0) };
		FilesButton close = new FilesButton(L, 0xE711, "", "Close (Esc)", delegate { Show(""); _list.Keys.Focus(); }) { Height = 28.0, SignSize = 11.0, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4.0, 0.0, 0.0, 0.0) };
		DockPanel.SetDock(close, Dock.Right);
		head.Children.Add(close);
		StackPanel tools = Row();
		DockPanel.SetDock(tools, Dock.Right);
		head.Children.Add(tools);
		TextBlock title = Text("", 13.0, L.Ink, strong: true);
		title.Margin = new Thickness(0.0, 0.0, 12.0, 0.0);
		DockPanel.SetDock(title, Dock.Left);
		head.Children.Add(title);
		_told = Text("", 12.0, L.Ink2);
		head.Children.Add(_told);
		DockPanel.SetDock(head, Dock.Top);
		all.Children.Add(head);
		DockPanel body = new DockPanel();
		all.Children.Add(body);
		_pagePlace.Children.Add(all);
		switch (_page)
		{
		case "edit":
			body.Margin = new Thickness(edge, 2.0, edge, 0.0);
			Draft d = _draft ??= new Draft { Path = _path, Key = true };
			title.Text = d.Key ? "New key" : d.Old == null && !d.Default ? "New value" : RegText.NameOf(d.Name);
			_told.Text = d.Path != _path ? RegKeys.Short(d.Path) : "";
			if (!d.Key)
			{
				tools.Children.Add(Typed());
			}
			EditPage(body);
			break;
		case "search":
			title.Text = "Search";
			SearchPage(head, title, tools, body, edge);
			break;
		case "changes":
			title.Text = "Changes made here";
			ChangesPage(body);
			break;
		case "compare":
			title.Text = "What is different";
			ComparePage(body);
			break;
		case "rights":
			title.Text = "Who may do what here";
			FilesButton rest = Word("Windows' own editor", RightsElsewhere);
			rest.Named("Open this key in Windows' own registry editor. There: Edit, Permissions");
			tools.Children.Add(rest);
			RightsPage(body);
			break;
		case "other":
			title.Text = "Compare with another key";
			body.Margin = new Thickness(edge, 2.0, edge, 0.0);
			OtherPage(body);
			break;
		case "import":
			title.Text = Path.GetFileName(_coming?.File ?? "");
			tools.Children.Add(Chip("The same ones too", () => _same, delegate { _same = !_same; ComingRows(); }));
			tools.Children.Add(Word("Cancel", delegate { _coming = null; Show(""); }));
			tools.Children.Add(Word("Import", Import, main: true));
			ImportPage(body);
			break;
		}
	}

	private FilesButton Typed()
	{
		FilesButton b = null!;
		b = new FilesButton(L, 0, RegText.TypeName(_draft!.Now.Type), "The type of the value", delegate { Below(TypeMenu(), b); }, menu: true) { Height = 28.0, VerticalAlignment = VerticalAlignment.Center };
		return b;
	}

	// ----- who may do what

	private enum R { Who, May, Where, From }

	private readonly ListSource<RegRights.Entry> _rights = new ListSource<RegRights.Entry>((e, c) => (R)c switch { R.Who => e.Who, R.May => e.May, R.Where => e.Where, _ => e.From }, e => e.Id) { Tones = (e, c) => e.No ? SheetTone.Bad : (R)c == R.Who || (R)c == R.May && e.Change ? SheetTone.Ink : SheetTone.Quiet };

	internal ListSource<RegRights.Entry> QaRights => _rights;

	private void RightsPage(DockPanel body)
	{
		RegSheet list = new RegSheet(L, _rights, new[] { new SheetColumn(R.Who, "Who", 260.0, stretch: true), new SheetColumn(R.May, "May", 190.0), new SheetColumn(R.Where, "Where", 130.0), new SheetColumn(R.From, "Given by", 130.0) }, "Who may do what") { InOrder = true };
		list.Copied = () => CopyText(list.Lines());
		body.Children.Add(list);
		_rights.Set(new List<RegRights.Entry>());
		string path = _path;
		TextBlock told = _told;
		Off(() => RegRights.Of(path), n =>
		{
			if (path != _path || _page != "rights")
			{
				return;
			}
			told.Text = (n.Change ? "You can read and change it" : n.Read ? "You can read it, not change it" : "You cannot even read it") + (n.Owner.Length > 0 ? "  ·  Owner: " + n.Owner : "") + (n.Alone ? "  ·  Takes nothing from the key above" : "");
			told.ToolTip = told.Text;
			list.Nothing = n.Error != null ? "This cannot be read: " + n.Error + "." : n.Open ? "Nobody is named: everyone may do everything." : "Nobody is named: nobody may do anything. The owner can change that.";
			_rights.Set(n.All);
			list.Refresh();
		});
	}

	// Giving rights and taking a key over is left to Windows' own editor: it opens with this key.
	private void RightsElsewhere()
	{
		string path = _path;
		if (AppsKept.Qa)
		{
			QaCopied = "regedit " + path;
			return;
		}
		Off(() =>
		{
			using Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Applets\Regedit");
			k.SetValue("LastKey", "Computer\\" + path);
			return true;
		}, _ => TaskbarContextMenu.LaunchWith(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "regedit.exe"), "-m"));
	}

	// ----- search

	private sealed class Query
	{
		internal string Text = "";

		internal RegHow How;

		internal bool Keys = true, Names = true, Data = true, Here;
	}

	private enum H { Key, Name, Data, Where }

	private readonly Query _query = new Query();

	private RegSearch? _search;

	private DispatcherTimer? _pulse;

	private ListSource<RegHit>? _hits;

	private RegSheet? _hitList;

	private FilesButton? _go;

	internal ListSource<RegHit> Hits => _hits ??= new ListSource<RegHit>((h, c) => (H)c switch { H.Key => RegKeys.Short(h.Path), H.Name => h.Name == null ? "" : RegText.NameOf(h.Name), H.Data => h.Data, _ => h.Where }, h => h.Key)
	{
		Pictures = h => h.Name == null ? RegArt.Folder(L) : RegArt.Tile(L, RegText.IsText(h.Type)),
		Tones = (_, c) => c == (int)H.Where ? SheetTone.Quiet : SheetTone.Ink
	};

	private void SearchPage(DockPanel head, TextBlock title, StackPanel tools, DockPanel body, double edge)
	{
		(Grid field, TextBox box) = Field("Words or a number", double.NaN);
		box.Text = _query.Text;
		box.TextChanged += delegate { _query.Text = box.Text; };
		box.KeyDown += delegate(object _, KeyEventArgs e)
		{
			if (e.Key == Key.Enter)
			{
				e.Handled = true;
				Search();
			}
		};
		_first = delegate { box.Focus(); box.SelectAll(); };
		_go = Word("Search", delegate { if (_search is { Over: false }) { _search.Stop(); } else { Search(); } }, main: true);
		DockPanel line = new DockPanel { Margin = new Thickness(edge, 0.0, 12.0, 6.0), Height = 32.0 };
		FilesButton how = null!;
		how = new FilesButton(L, 0, HowWord, "What has to be the same", delegate
		{
			Below(Menu(new[] { RegHow.Text, RegHow.Word, RegHow.Number }.Select(h => (object)TaskbarContextMenu.Check(HowOf(h), _query.How == h, _ => { _query.How = h; how.Shows(0, HowWord); })).ToArray()), how);
		}, menu: true) { Height = 28.0, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8.0, 0.0, 0.0, 0.0) };
		StackPanel chips = Row(how, Chip("Keys", () => _query.Keys, () => _query.Keys = !_query.Keys, "Look at the names of keys"), Chip("Names", () => _query.Names, () => _query.Names = !_query.Names, "Look at the names of values"), Chip("Data", () => _query.Data, () => _query.Data = !_query.Data, "Look at the data"),
			Chip("Only below the open key", () => _query.Here, () => _query.Here = !_query.Here), _go);
		DockPanel.SetDock(chips, Dock.Right);
		line.Children.Add(chips);
		line.Children.Add(field);
		DockPanel.SetDock(line, Dock.Top);
		body.Children.Add(line);
		_hitList = new RegSheet(L, Hits, new[] { new SheetColumn(H.Key, "Key", 260.0, stretch: true, group: RegSheet.Ways), new SheetColumn(H.Name, "Name", 170.0), new SheetColumn(H.Data, "Data", 210.0), new SheetColumn(H.Where, "Found in", 112.0) }, "What was found") { InOrder = true };
		_hitList.Chosen = delegate
		{
			if (_hitList.Focused is object k && Hits.One(k) is RegHit h)
			{
				Go(h.Path, h.Name);
			}
		};
		_hitList.Opened = delegate { _list.Keys.Focus(); };
		_hitList.Copied = () => CopyText(_hitList.Lines());
		_hitList.Menu = () => _hitList.Focused is object k && Hits.One(k) is RegHit h ? Menu(TaskbarContextMenu.Leaf("Copy the address", delegate { CopyText(h.Path); }), TaskbarContextMenu.Leaf("Copy the lines", delegate { CopyText(_hitList.Lines()); })) : null;
		body.Children.Add(_hitList);
		SearchTold();
	}

	private static string HowOf(RegHow h) => h switch { RegHow.Text => "Any part", RegHow.Word => "Whole words", _ => "A number" };

	private string HowWord => HowOf(_query.How);

	internal void Search(string? text = null, RegHow? how = null, bool? here = null)
	{
		(_query.Text, _query.How, _query.Here) = (text ?? _query.Text, how ?? _query.How, here ?? _query.Here);
		_search?.Stop();
		RegSearch s = new RegSearch(_query.Text, _query.How, _query.Keys, _query.Names, _query.Data);
		if (!s.Fine)
		{
			Say(_query.How == RegHow.Number ? "Write a number, as 12 or 0xc." : "Write what to look for.");
			return;
		}
		if (!_query.Keys && !_query.Names && !_query.Data)
		{
			Say("Choose where to look: keys, names or data.");
			return;
		}
		_search = s;
		if (text != null && _page == "search")
		{
			Build();
		}
		Hits.Set(new List<RegHit>());
		_hitList?.Top();
		_pulse ??= new DispatcherTimer(TimeSpan.FromMilliseconds(90.0), DispatcherPriority.Background, delegate { Drain(); }, Dispatcher);
		_pulse.Start();
		s.Begin(new[] { _query.Here ? _path : "" }).ContinueWith(delegate
		{
			Dispatcher.BeginInvoke((Action)delegate
			{
				if (_search == s && !IsOver)
				{
					Drain();
					_pulse.Stop();
					// (in the order of the tree, now that all of them are there)
					Hits.Set(Hits.Rows.OrderBy(h => h.Path, StringComparer.OrdinalIgnoreCase).ThenBy(h => h.Name, StringComparer.OrdinalIgnoreCase).ToList());
					_hitList?.Refresh();
					SearchTold();
				}
			});
		}, TaskScheduler.Default);
		SearchTold();
	}

	private void Drain()
	{
		if (_search is not RegSearch s)
		{
			return;
		}
		List<RegHit> all = Hits.Rows;
		int before = all.Count;
		while (s.Found.TryDequeue(out RegHit? h))
		{
			all.Add(h);
		}
		if (all.Count != before)
		{
			Hits.Set(all);
			_hitList?.Refresh();
		}
		SearchTold();
	}

	private void SearchTold()
	{
		if (_page != "search")
		{
			return;
		}
		_go?.Shows(0, _search is { Over: false } ? "Stop" : "Search");
		if (_search is not RegSearch s)
		{
			_told.Text = "";
			return;
		}
		string looked = RegText.Many(s.Looked, "key", "keys") + " looked at";
		_told.Text = !s.Over ? Hits.Count.ToString("N0") + " found so far, " + looked
			: (s.Full ? "The first " + RegSearch.Most.ToString("N0") + " found, then it stopped" : Hits.Count.ToString("N0") + " found") + (s.Stopped ? " until it was stopped" : "") + ", " + looked + " in " + s.Took.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s" + (s.Refused > 0L ? ", " + s.Refused.ToString("N0") + " cannot be read" : "");
		if (_hitList != null)
		{
			_hitList.Nothing = s.Over ? "Nothing was found." : "";
			_hitList.Refresh();
		}
	}

	internal bool Searching => _search is { Over: false };

	private void NextHit(int by)
	{
		if (Hits.Count == 0)
		{
			Show("search");
			return;
		}
		if (_page != "search")
		{
			Show("search");
		}
		int at = _hitList!.Focused == null ? -1 : Hits.IndexOf(_hitList.Focused);
		at = at < 0 ? by > 0 ? 0 : Hits.Count - 1 : (at + by + Hits.Count) % Hits.Count;
		_hitList.Select(Hits.Key(at), show: true);
	}

	// ----- what was changed here

	private enum C { When, What, Key, Before, After, Back }

	private sealed record Line(RegJournal.Change Change, int Step)   // Step -1: the change as a whole
	{
		internal string Id => Change.Id + ":" + Step;
	}

	private sealed class ChangeRows : SheetSource
	{
		internal List<Line> Rows = new List<Line>();

		internal readonly HashSet<long> Open = new HashSet<long>();

		internal RegWindow W = null!;

		internal void Set(List<RegJournal.Change> all)
		{
			Rows = new List<Line>();
			foreach (RegJournal.Change c in all)
			{
				Rows.Add(new Line(c, -1));
				if (Open.Contains(c.Id))
				{
					Rows.AddRange(Enumerable.Range(0, c.Steps.Count).Select(i => new Line(c, i)));
				}
			}
		}

		internal override int Count => Rows.Count;

		internal override object Key(int row) => Rows[row].Id;

		internal override int IndexOf(object key) => Rows.FindIndex(r => r.Id.Equals(key));

		internal override int Depth(int row) => Rows[row].Step < 0 ? 0 : 1;

		internal override int Branch(int row) => Rows[row].Step >= 0 || Rows[row].Change.Steps.Count < 2 ? 0 : Open.Contains(Rows[row].Change.Id) ? 2 : 1;

		internal override SheetTone Tone(int row, int column) => !Rows[row].Change.Done || Rows[row].Change.PutBack || column is (int)C.When or (int)C.Key ? SheetTone.Quiet : SheetTone.Ink;

		internal override string Text(int row, int column)
		{
			(RegJournal.Change c, int i) = Rows[row];
			RegStep? s = i >= 0 ? c.Steps[i] : c.Steps.Count == 1 ? c.Steps[0] : null;
			switch ((C)column)
			{
			case C.When: return i >= 0 ? "" : When(c.When);
			case C.What: return i >= 0 ? s!.Act == RegAct.Value ? RegText.NameOf(s.Name) : s.Act == RegAct.Rename ? "Name of the key" : "Key" : c.What + (c.Cut ? "  (cut off)" : !c.Done ? "  (undone)" : c.PutBack ? "  (put back)" : "");
			case C.Key: return s == null ? RegText.Many(c.Steps.Count, "place", "places") : RegKeys.Short(s.Path);
			case C.Before: return s == null ? "" : s.Act switch { RegAct.Value => s.Was == null ? "(not there)" : RegText.Show(s.Was, 120), RegAct.Rename => RegKeys.NameOf(s.Path), _ => s.HadKey ? RegText.Many(s.WasSize.Keys + 1, "key", "keys") + ", " + RegText.Many(s.WasSize.Values, "value", "values") : "(not there)" };
			case C.After: return s == null ? "" : s.Act switch { RegAct.Value => s.Is == null ? "(deleted)" : RegText.Show(s.Is, 120), RegAct.Rename => s.Name, _ => s.HasKey ? "(there)" : "(deleted)" };
			default: return i < 0 && c.Done && !c.PutBack ? "Put back" : "";
			}
		}
	}

	private readonly ChangeRows _changes = new ChangeRows();

	private List<RegJournal.Change> _made = new List<RegJournal.Change>();

	private RegSheet? _changeList;

	private static string When(DateTime t) => t.ToString(t.Date == DateTime.Today ? "'Today' HH:mm" : t.Year == DateTime.Today.Year ? "d MMM, HH:mm" : "d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);

	private void ChangesPage(DockPanel body)
	{
		_changes.W = this;
		_changeList = new RegSheet(L, _changes, new[] { new SheetColumn(C.When, "When", 142.0), new SheetColumn(C.What, "What", 190.0), new SheetColumn(C.Key, "Key", 160.0, stretch: true, group: RegSheet.Ways), new SheetColumn(C.Before, "Before", 130.0), new SheetColumn(C.After, "After", 130.0), new SheetColumn(C.Back, "", 94.0, group: RegSheet.Link) }, "Changes made here") { InOrder = true, Tree = true, Nothing = "Nothing has been changed here yet. Every change will stand in this list and can be put back." };
		_changeList.Branched = r =>
		{
			long id = _changes.Rows[r].Change.Id;
			if (!_changes.Open.Remove(id))
			{
				_changes.Open.Add(id);
			}
			_changes.Set(_made);
			_changeList.Refresh();
		};
		_changeList.Linked = r => PutBack(_changes.Rows[r].Change.Id);
		_changeList.Opened = r =>
		{
			(RegJournal.Change c, int i) = _changes.Rows[r];
			RegStep s = c.Steps[Math.Max(0, i)];
			Visit(s.Act == RegAct.Value && s.Name.Length > 0 ? s.Path + "\\" + s.Name : s.Act == RegAct.Rename && c.Done ? s.NewPath : s.Path);
		};
		_changeList.Menu = () => _changeList.Focused is object k && _changes.IndexOf(k) is int r && r >= 0 ? Menu(TaskbarContextMenu.Leaf("Go to the key", delegate { _changeList.Opened(r); }), TaskbarContextMenu.Leaf("Put back", delegate { PutBack(_changes.Rows[r].Change.Id); }, _changes.Rows[r].Change is { Done: true, PutBack: false })) : null;
		body.Children.Add(_changeList);
		ChangesAgain();
	}

	private void ChangesAgain()
	{
		if (_page == "changes")
		{
			Off(() => Journal.All, all =>
			{
				all.Reverse();
				_made = all;
				_changes.Set(all);
				_changeList?.Forget();
				_changeList?.Refresh();
				if (_page == "changes")
				{
					_told.Text = (all.Count == 0 ? "" : RegText.Many(all.Count, "change", "changes")) + (Journal.Broken > 0 ? ", " + Journal.Broken + " could not be read" : "");
				}
			});
		}
	}

	internal void PutBack(long id, bool anyway = false) => Long(g => Journal.PutBack(id, anyway, g), a => Answered(a, "Put back: ", () => PutBack(id, anyway: true)));

	// ----- comparing

	private enum D { What, Key, Name, Was, Is }

	private List<RegOther> _other = new List<RegOther>();

	private string _otherTold = "", _otherTop = "", _was = "Before", _is = "Now";

	private ListSource<RegOther> Others(List<RegOther> all, string top)
	{
		ListSource<RegOther> rows = new ListSource<RegOther>((o, c) => (D)c switch
		{
			D.What => o.What,
			D.Key => top.Length > 0 && o.Path.Length > top.Length && RegKeys.Below(o.Path, top) ? "…" + o.Path.Substring(top.Length) : top.Length > 0 && o.Path.Equals(top, StringComparison.OrdinalIgnoreCase) ? "(this key)" : RegKeys.Short(o.Path),
			D.Name => o.Name == null ? "" : RegText.NameOf(o.Name),
			D.Was => o.Name == null ? "" : RegText.Show(o.Was, 200),
			_ => o.Name == null ? "" : RegText.Show(o.Is, 200)
		}, o => o.Key)
		{
			Pictures = o => o.Name == null ? RegArt.Folder(L) : RegArt.Tile(L, RegText.IsText((o.Is ?? o.Was)?.Type ?? RegVal.Sz)),
			Tones = (o, c) => c != (int)D.What ? SheetTone.Ink : o.What == RegDiff.New ? SheetTone.Good : o.What == RegDiff.Gone ? SheetTone.Bad : o.What == RegDiff.Same ? SheetTone.Quiet : SheetTone.Ink
		};
		rows.Set(all);
		return rows;
	}

	private RegSheet OtherSheet(ListSource<RegOther> rows, string was, string now, string nothing)
	{
		RegSheet s = new RegSheet(L, rows, new[] { new SheetColumn(D.What, "What", 104.0), new SheetColumn(D.Key, "Key", 200.0, stretch: true, group: RegSheet.Ways), new SheetColumn(D.Name, "Name", 160.0), new SheetColumn(D.Was, was, 170.0), new SheetColumn(D.Is, now, 170.0) }, "What is different") { InOrder = true, Nothing = nothing };
		s.Opened = r => Visit(rows.Rows[r].Name is { Length: > 0 } n ? rows.Rows[r].Path + "\\" + n : rows.Rows[r].Path);
		s.Copied = () => CopyText(s.Lines());
		return s;
	}

	private void ComparePage(DockPanel body)
	{
		_told.Text = _otherTold;
		body.Children.Add(OtherSheet(Others(_other, _otherTop), _was, _is, "There is no difference."));
	}

	private void Compared(List<RegOther> all, string top, string told, string was, string now)
	{
		(_other, _otherTop, _was, _is) = (all, top, was, now);
		_otherTold = told + "  ·  " + Counted(all);
		Show("compare");
	}

	private static string Counted(List<RegOther> all)
	{
		string[] parts = new[] { (RegDiff.New, "new"), (RegDiff.Other, "changed"), (RegDiff.Gone, "gone"), (RegDiff.Same, "the same") }.Select(p => (N: all.Count(o => o.What == p.Item1), p.Item2)).Where(p => p.N > 0).Select(p => p.N.ToString("N0") + " " + p.Item2).ToArray();
		return parts.Length == 0 ? "no difference" : string.Join(", ", parts);
	}

	private static string RememberedFolder => Path.Combine(RegJournal.Folder, "remembered");

	// The states of this key that were remembered, the newest first. Only the head of each file is read.
	internal static List<(DateTime When, string File)> Remembered(string path)
	{
		List<(DateTime, string)> all = new List<(DateTime, string)>();
		try
		{
			if (Directory.Exists(RememberedFolder))
			{
				foreach (string f in Directory.EnumerateFiles(RememberedFolder, "*.branch").OrderByDescending(f => f, StringComparer.Ordinal))
				{
					using BinaryReader r = new BinaryReader(File.OpenRead(f));
					r.ReadUInt32();
					if (RegPack.Text(r).Equals(path, StringComparison.OrdinalIgnoreCase))
					{
						all.Add((File.GetLastWriteTime(f), f));
					}
				}
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
		{
			Logger.Log("Reg: remembered: " + ex.Message);
		}
		return all;
	}

	internal void Remember()
	{
		string path = _path;
		Off(() =>
		{
			List<string> unread = new List<string>();
			RegBranch? b = RegKeys.Branch(path, unread, out int e, link: false);
			if (b != null)
			{
				b.Name = path;
				RegPack.Save(Path.Combine(RememberedFolder, DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss.fff", CultureInfo.InvariantCulture) + " " + Safe(RegKeys.NameOf(path)) + ".branch"), b);
			}
			return (e, unread: unread.Count, size: b?.Size() ?? default);
		}, r => Say(r.e != 0 ? Sentence(RegKeys.Why(r.e)) + "." : "Remembered: " + RegText.Many(r.size.Keys + 1, "key", "keys") + " and " + RegText.Many(r.size.Values, "value", "values") + (r.unread > 0 ? ", " + r.unread + " keys could not be read" : "") + ". Compare it later from the menu of this key.", 6.0));
	}

	private CancellationTokenSource _comparing = new CancellationTokenSource();

	// One at a time: a new one ends the one before, and so does closing the window.
	private void Compare<T>(Func<CancellationToken, T> work, Action<T> then)
	{
		_comparing.Cancel();
		CancellationTokenSource stop = _comparing = new CancellationTokenSource();
		Off(() => work(stop.Token), r =>
		{
			if (!stop.IsCancellationRequested)
			{
				then(r);
			}
		});
	}

	internal void CompareWith(string file, DateTime when)
	{
		string path = _path;
		Compare(stop => RegDiff.Of(RegPack.Load(file), RegKeys.Branch(path, new List<string>(), out _, stop, link: false), path), all => Compared(all, path, RegKeys.NameOf(path) + " since " + When(when), "Then", "Now"));
	}

	internal void CompareWithKey(string other)
	{
		string path = _path;
		if (RegKeys.Parse(other) is not ({ Length: > 0 } to, _))
		{
			Say("This is not the address of a key.");
			return;
		}
		Compare(stop =>
		{
			RegBranch? a = RegKeys.Branch(path, new List<string>(), out _, stop, link: false), b = RegKeys.Branch(to, new List<string>(), out int e, stop, link: false);
			return (e, all: RegDiff.Of(a, b, path));
		}, r =>
		{
			if (r.e != 0)
			{
				Say(RegKeys.Short(to) + ": " + RegKeys.Why(r.e) + ".");
				return;
			}
			Compared(r.all, path, "With " + RegKeys.Short(to), "Here", "There");
		});
	}

	private void CompareWithFile()
	{
		Microsoft.Win32.OpenFileDialog f = new Microsoft.Win32.OpenFileDialog { Title = "Compare with a registry file", Filter = "Registry files (*.reg)|*.reg|All files|*.*", CheckFileExists = true };
		if (f.ShowDialog(this) == true)
		{
			CompareWithFile(f.FileName);
		}
	}

	// What the file holds against what is there now, in each of the places it names and nowhere else.
	internal void CompareWithFile(string file) => Compare(stop =>
	{
		RegFile.Read_ r = RegFile.Load(file);
		List<(string Path, RegBranch Is)> places = r.IsReg ? RegFile.Places(r) : new List<(string, RegBranch)>();
		return (tops: places.ConvertAll(p => p.Path), all: places.SelectMany(p => RegDiff.Of(p.Is, RegKeys.Branch(p.Path, new List<string>(), out _, stop, link: false), p.Path)).ToList());
	}, r =>
	{
		if (r.tops.Count == 0)
		{
			Say(Path.GetFileName(file) + " holds no keys.");
			return;
		}
		Go(r.tops[0]);
		Compared(r.all, r.tops.Count == 1 ? r.tops[0] : "", "Since " + Path.GetFileName(file), "In the file", "Now");
	});

	private void OtherPage(DockPanel body)
	{
		StackPanel keys = Row();
		keys.HorizontalAlignment = HorizontalAlignment.Right;
		keys.Margin = new Thickness(0.0, 10.0, 0.0, 12.0);
		(UIElement named, TextBox box) = Labelled("The address of the other key", 520.0);
		((FrameworkElement)named).HorizontalAlignment = HorizontalAlignment.Left;
		box.KeyDown += delegate(object _, KeyEventArgs e)
		{
			if (e.Key == Key.Enter)
			{
				e.Handled = true;
				CompareWithKey(box.Text);
			}
		};
		keys.Children.Add(Word("Cancel", delegate { Show(""); }));
		keys.Children.Add(Word("Compare", delegate { CompareWithKey(box.Text); }, main: true));
		DockPanel.SetDock(keys, Dock.Bottom);
		body.Children.Add(keys);
		body.Children.Add(named);
		_first = delegate { box.Focus(); };
	}

	// ----- what a file would bring

	private bool _same;

	private ListSource<RegOther>? _comingRows;

	private RegSheet? _comingList;

	private void ImportPage(DockPanel body)
	{
		if (_coming is not Coming c)
		{
			return;
		}
		_comingRows = Others(new List<RegOther>(), "");
		_comingList = OtherSheet(_comingRows, "Now", "Then", "All of it is in the registry already: nothing would change.");
		body.Children.Add(_comingList);
		_told.Text = Counted(c.Rows) + (c.Read.Odd.Count > 0 ? "  ·  " + RegText.Many(c.Read.Odd.Count, "line", "lines") + " not understood (" + c.Read.Odd[0] + ")" : "");
		ComingRows();
	}

	private void ComingRows()
	{
		if (_coming is Coming c && _comingRows != null)
		{
			_comingRows.Set(c.Rows.Where(o => _same || o.What != RegDiff.Same).ToList());
			_comingList?.Refresh();
		}
	}

	// ----- for the tests

	internal RegSheet QaList => _list;

	internal RegTree QaTree => _tree;

	internal List<string> QaFavourites => Enumerable.Range(0, _places.Count).Select(i => _places.Text(i, (int)F.Name)).ToList();

	internal void QaFavourite(string path, string name)
	{
		if (!_places.Rows.Contains(path))
		{
			Favourite(path);
		}
		Call(path, name);
	}

	internal string QaPath => _path;

	internal string QaPage => _page;

	internal ListSource<RegVal> QaValues => _values;

	internal RegHex? QaHex => _hex;

	internal List<RegOther> QaOther => _other;

	internal int QaComing => _coming?.Rows.Count(r => r.What != RegDiff.Same) ?? -1;

	internal string QaTold => _told?.Text ?? "";

	internal int QaHints => _hints.IsVisible ? _hintRows.Count : 0;

	internal bool QaLoaded => _list.Source.Count > 0 || _nothing.Length > 0;
}
