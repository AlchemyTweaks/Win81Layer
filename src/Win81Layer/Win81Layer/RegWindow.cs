#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Principal;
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

// The registry: keys at the left, the values of the open one at the right, and below them, when it is wanted, the value that is being
// changed, what a search has found, the list of changes, or what is different. The registry is never read on the thread of the window.
internal sealed partial class RegWindow : SmallApp
{
	private enum V { Name, Type, Data }

	private enum F { Name, Where }

	internal static void Open(string? path = null)
	{
		RegWindow? w = All<RegWindow>().FirstOrDefault(x => x.IsVisible);
		if (path != null && ToolRun.For is { } who && !All<SmallApp>().Any())
		{
			path = Theirs(path, who.Value, RegKeys.Exists);   // (the first window of this process: the address comes from the one that could not do it)
		}
		if (w == null)
		{
			w = new RegWindow(path);
			w.Present();
			return;
		}
		w.Front();
		if (path != null)
		{
			w.Visit(path);
		}
	}

	private static readonly RegVal Unset = new RegVal("", uint.MaxValue, Array.Empty<byte>());   // the default value of a key that has none

	private readonly RegTree _tree;

	private readonly ListSource<RegVal> _values;

	private readonly ListSource<string> _places;

	private RegSheet _keys = null!, _favs = null!, _list = null!;

	private TextBox _address = null!;

	private FrameworkElement _addressField = null!;

	private TextBlock _count = null!, _written = null!, _warn = null!, _warnSign = null!;

	private string _path = "", _nothing = "";

	private readonly List<string> _back = new List<string>(), _forward = new List<string>();

	private CancellationTokenSource _stop = new CancellationTokenSource();

	private readonly CancellationTokenSource _closed = new CancellationTokenSource();   // (_stop ends whenever another key is opened)

	private RegWatch? _watch;

	private (int Subs, int Values, DateTime Written) _info;

	private readonly Dictionary<string, long> _fresh = new Dictionary<string, long>();

	private (string? Undo, string? Redo) _next;

	internal RegWindow(string? path = null, StyleKind? kind = null, bool? glass = null) : base("reg", "Registry", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "regedit.exe"), 1080.0, 700.0, 720.0, 460.0, kind: kind, glass: glass)
	{
		_tree = new RegTree(Dispatcher);
		_values = new ListSource<RegVal>(Cell, v => v.Name)
		{
			Pictures = v => RegArt.Tile(L, v == Unset || RegText.IsText(v.Type)),
			Tones = (v, c) => v == Unset || c == (int)V.Type ? SheetTone.Quiet : SheetTone.Ink,
			Tints = v => _fresh.ContainsKey(v.Name) ? 1 : 0
		};
		_places = new ListSource<string>((p, c) => c == (int)F.Name ? _names.GetValueOrDefault(p) ?? RegKeys.NameOf(p) : RegKeys.Short(p).Split('\\')[0], p => p);
		foreach (string[] n in (Kept("favourites.names") ?? "").Split(Between, StringSplitOptions.RemoveEmptyEntries).Select(n => n.Split(Is)).Where(n => n.Length == 2))
		{
			_names[n[0]] = n[1];
		}
		_places.Set((Kept("favourites") ?? string.Join(Between, Usual)).Split(Between, StringSplitOptions.RemoveEmptyEntries).ToList());
		_places.Pictures = _ => RegArt.Folder(L);
		_places.Tones = (_, c) => c == (int)F.Where ? SheetTone.Quiet : SheetTone.Ink;
		AllowDrop = true;
		Dress();
		Journal.Changed += Happened;
		Off(() => Journal.Next, n => { _next = n; Marks(); });
		Off(() => Journal.Cut, m =>
		{
			if (m != null)
			{
				AskCut(m);
			}
		});
		if (path != null)
		{
			Visit(path);
		}
		else
		{
			Go(Kept("at") ?? "HKEY_CURRENT_USER");
		}
	}

	private static RegJournal Journal => RegJournal.Now;

	private const char Between = '\u001F';   // (no key has this in its name)

	private const char Is = '\u001E';

	private readonly Dictionary<string, string> _names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // favourites that were given a name of their own

	private static readonly string[] Usual =
	{
		@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
		@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies", @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services"
	};

	// Work that may wait for the disk or for the registry, and what comes of it back in the window. late: what is done with it when the
	// window is closed by then.
	private void Off<T>(Func<T> work, Action<T> then, Action<T>? late = null) => Task.Run(work).ContinueWith(t => Dispatcher.BeginInvoke((Action)delegate
	{
		if (IsOver)
		{
			if (t.IsCompletedSuccessfully)
			{
				late?.Invoke(t.Result);
			}
			return;
		}
		if (t.Exception?.GetBaseException() is Exception ex)
		{
			Logger.Log("Reg: " + ex);
			Say("That did not work: " + ex.Message, 7.0);
		}
		else
		{
			then(t.Result);
		}
	}), TaskScheduler.Default);

	// ----- work that can take long

	private readonly List<RegGoing> _goings = new List<RegGoing>();

	private bool _unread;   // something went wrong, or there is a question, since the window was to be closed

	private DispatcherTimer? _goingPulse;

	private Border? _goingCard;

	private TextBlock _goingText = null!;

	private FilesButton _goingStop = null!;

	// As Off, for what changes something. When it gives a key another name and that takes longer than a moment, a card says how far it is and
	// has a button to cancel it. A large key is asked about first: then the work has done nothing, and is begun again when the answer is yes.
	private void Long<T>(Func<RegGoing, T> work, Action<T> then, bool agreed = false)
	{
		RegGoing g = new RegGoing { Agreed = agreed };
		_goings.Add(g);
		_goingPulse ??= new DispatcherTimer(TimeSpan.FromMilliseconds(150.0), DispatcherPriority.Background, delegate { GoingShown(); }, Dispatcher);
		_goingPulse.Start();
		Off(() =>
		{
			try
			{
				return (Result: work(g), Wrong: (Exception?)null);
			}
			catch (Exception ex)
			{
				return (Result: default(T)!, Wrong: ex);
			}
		}, r =>
		{
			bool unread = _unread;
			_goings.Remove(g);
			GoingShown();
			if (r.Wrong != null)
			{
				Logger.Log("Reg: " + r.Wrong);
				Say("That did not work: " + r.Wrong.Message, 7.0);
				_unread = true;
			}
			else if (g.Large is (int keys, long bytes))
			{
				Ask("It holds " + RegText.Many(keys, "key", "keys") + " with " + RegText.Size(bytes) + ". The new name is given by making a copy and taking the old key away: programs that have it open do not follow to the new name, and the time of its last change is new. Go on?", ("Rename it", () => Long(work, then, agreed: true)));
				_unread = true;
			}
			else
			{
				then(r.Result);
			}
			if (g.Stopped)
			{
				_unread = unread;   // (that it was cancelled needs no reader)
			}
			if (_leaving && _goings.Count == 0)
			{
				if (_unread)
				{
					(_leaving, _unread) = (false, false);   // (what went wrong is read first. Closing it again closes it)
					return;
				}
				Close();
			}
		});
	}

	private void GoingShown()
	{
		RegGoing? now = _goings.Find(x => x.Word.Length > 0);
		if (_goings.Count == 0)
		{
			_goingPulse!.Stop();
		}
		if (now == null)
		{
			Host.Children.Remove(_goingCard);
			_goingCard = null;
		}
		else if (Environment.TickCount64 - now.Since >= 400L)
		{
			if (_goingCard == null || !Host.Children.Contains(_goingCard))   // (the window may have been dressed anew meanwhile)
			{
				_goingText = Text("", 13.0, L.Ink);
				_goingText.Width = 300.0;
				_goingStop = new FilesButton(L, 0, "Cancel", "Cancel the new name", delegate { _goings.ForEach(x => x.Cancel()); }) { Focusable = true, Margin = new Thickness(14.0, 0.0, 0.0, 0.0) };
				StackPanel both = new StackPanel { Orientation = Orientation.Horizontal };
				both.Children.Add(_goingText);
				both.Children.Add(_goingStop);
				_goingCard = new Border { VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(16.0), Padding = new Thickness(Mac ? 20.0 : 16.0, 8.0, Mac ? 11.0 : 12.0, 8.0), Background = L.Pal.Card, BorderBrush = Mac && !L.Pal.HighContrast ? L.Rim : L.Pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = new CornerRadius(Mac ? 22.0 : Kind == StyleKind.Windows11 ? 8.0 : Kind == StyleKind.Windows7 ? 3.0 : 0.0), Child = both };
				Grid.SetRowSpan(_goingCard, 3);
				Panel.SetZIndex(_goingCard, 45);
				Host.Children.Add(_goingCard);
			}
			_goingText.Text = now.Word + (now.Of > 0 ? ": " + Math.Min(now.Done, now.Of).ToString("N0") + " of " + RegText.Many(now.Of, "key", "keys") : now.Done > 0 ? ": " + RegText.Many(now.Done, "key", "keys") : "");
			_goingStop.IsEnabled = !now.Late && !now.Stopped;
		}
	}

	internal string QaGoing => _goingCard == null ? "" : _goingText.Text;

	internal void QaCancel() => _goingStop.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

	private bool Naming => _goings.Exists(g => g.Word.Length > 0);

	// A key was getting another name when the program or the PC stopped, or something kept it from being finished. Both keys may be there.
	private void AskCut(RegJournal.Moving m, string first = "")
	{
		RegMove one = m.Moves[0];
		(string, Action) back = ("Put it back", () => Settle(m.Id, back: true)), on = ("Finish it", () => Settle(m.Id, back: false));
		Ask((first.Length > 0 ? Sentence(first) + " " : "") + "Giving the key \"" + RegKeys.NameOf(one.From) + "\" the name \"" + RegKeys.NameOf(one.To) + "\" was cut off half way, in " + RegKeys.Short(RegKeys.ParentOf(one.From)) + ". Nothing is lost." + (m.OnlyBack ? " Put it back?" : " Finish it or put it back?"), m.OnlyBack ? new[] { back } : new[] { on, back });
	}

	private void Settle(long id, bool back, bool anyway = false) => Long(g => Journal.Settle(id, back, anyway, g), a => Answered(a, back ? "Put back: " : "Finished: ", () => Settle(id, back, anyway: true)));

	private string Cell(RegVal v, int c) => (V)c switch
	{
		V.Name => RegText.NameOf(v.Name),
		V.Type => v == Unset ? "REG_SZ" : RegText.TypeName(v.Type),
		_ => v == Unset ? "(not set)" : RegText.Show(v)
	};

	// ----- the parts

	protected override void Fill()
	{
		_tree.Folder = RegArt.Folder(L);
		_keys = new RegSheet(L, _tree, new[] { new SheetColumn(V.Name, "Key", 200.0, stretch: true) }, "Keys", heads: false, side: true) { Tree = true, Drawn = _tree.Seen, Menu = KeyMenu, Copied = () => CopyText(_path), Hint = (row, _) => About(_tree.At(row).Path, _tree.At(row).Written) };
		_keys.Branched = r => _tree.Toggle(_tree.At(r));
		_keys.Opened = _keys.Branched;
		_keys.Chosen = delegate
		{
			if (_keys.Focused is RegTree.Node n && n.Path != _path)
			{
				Go(n.Path);
			}
		};
		_tree.Changed = _keys.Refresh;
		_favs = new RegSheet(L, _places, new[] { new SheetColumn(F.Name, "Name", 120.0, stretch: true), new SheetColumn(F.Where, "Where", 62.0, right: true) }, "Favourites", heads: false, side: true) { Menu = FavouriteMenu, Hint = (row, _) => About(_places.Rows[row], default) is string t ? _places.Rows[row] + "\n" + t : _places.Rows[row] };
		_favs.Chosen = delegate
		{
			if (_favs.Focused is string p && p != _path)
			{
				Visit(p);
			}
		};
		Grid side = new Grid();
		for (int i = 0; i < 4; i++)
		{
			side.RowDefinitions.Add(new RowDefinition { Height = i == 3 ? new GridLength(1.0, GridUnitType.Star) : GridLength.Auto });
		}
		UIElement[] parts = { SideHead("Favourites"), _favs, SideHead("Keys"), _keys };
		for (int i = 0; i < 4; i++)
		{
			Grid.SetRow(parts[i], i);
			side.Children.Add(parts[i]);
		}
		FavouritesFit();
		Side(side, 270.0, 180.0, 620.0);

		_list = new RegSheet(L, _values, new[] { new SheetColumn(V.Name, "Name", 240.0), new SheetColumn(V.Type, "Type", 140.0), new SheetColumn(V.Data, "Data", 200.0, stretch: true) }, "Values")
		{
			Sorted = Arrange, Menu = ValueMenu, Opened = delegate { EditValue(); }, Copied = () => CopyText(_list.Lines())
		};
		if (Kept("columns") is string had)
		{
			_list.Layout = had;
		}
		_list.Changed = () => Keep("columns", _list.Layout);
		_list.Nothing = _nothing;

		Lead.Children.Add(Group(Act(0xE72B, "", "Back (Alt+Left)", () => Step(_back, _forward), () => _back.Count > 0), Act(0xE72A, "", "Forward (Alt+Right)", () => Step(_forward, _back), () => _forward.Count > 0), Act(0xE74A, "", "Up (Alt+Up)", GoUp, () => _path.Contains('\\'))));
		(Grid field, _address) = Field("Address of a key", double.NaN, lens: false);
		(field.Margin, _addressField) = (new Thickness(Mac ? 6.0 : 8.0, 0.0, Mac ? 6.0 : 8.0, 0.0), field);
		_address.Text = Spelled;
		Middle.Children.Add(field);
		AddressWorks();
		Tools.Children.Add(Group(ActMenu(0xE710, "", "New", () => Menu(NewItems())), Act(0xE7A7, "", "Undo (Ctrl+Z)", () => Undo(back: true), () => _next.Undo != null), Act(0xE7A6, "", "Redo (Ctrl+Y)", () => Undo(back: false), () => _next.Redo != null)));
		Tools.Children.Add(Group(Act(0xE721, "", "Search (Ctrl+F)", () => Toggle("search"), on: () => _page == "search"), Act(0xE81C, "", "Changes", () => Toggle("changes"), on: () => _page == "changes"), ActMenu(0xE712, "", "More", MoreMenu)));

		_count = Text("", 12.0, L.Ink2);
		_written = Text("", 12.0, L.Ink2);
		_warn = Text("", 12.0, L.Ink);
		_warnSign = new TextBlock { Text = "\uE7BA", FontFamily = PcSettingsWindow.Glyphs, FontSize = 12.0, Foreground = Amber, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18.0, 0.0, 7.0, 0.0) };
		DockPanel.SetDock(_written, Dock.Right);
		DockPanel.SetDock(_count, Dock.Left);
		DockPanel.SetDock(_warnSign, Dock.Left);
		_written.Margin = new Thickness(16.0, 0.0, 0.0, 0.0);
		foreach (UIElement e in new UIElement[] { _written, _count, _warnSign, _warn })
		{
			Foot.Children.Add(e);
		}
		Panes();
		Tell();
		Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)delegate
		{
			if (!IsOver)
			{
				_keys.Select(_tree.Find(_path), show: true, tell: false);
			}
		});
	}

	private Brush Amber => new SolidColorBrush(L.Dark ? Color.FromRgb(0xF0, 0xB2, 0x4A) : Color.FromRgb(0xB8, 0x6A, 0x00));

	private UIElement SideHead(string word)
	{
		TextBlock t = Text(word, Mac ? 11.0 : 12.0, L.SideInk2, strong: Mac);
		t.Margin = new Thickness(Mac ? 15.0 : Kind == StyleKind.Windows11 ? 14.0 : 11.0, word == "Keys" ? 10.0 : Mac ? 0.0 : 8.0, 8.0, 4.0);
		return t;
	}

	private void FavouritesFit()
	{
		_favs.Height = Math.Min(6, Math.Max(1, _places.Count)) * RegSheet.RowH + 4.0;
		_favs.Nothing = "";
		_favs.Refresh();
	}

	// What is known of a key without opening it. Null: nothing.
	private static string? About(string path, DateTime written)
	{
		string what = string.Join("\n", new[] { RegKnown.Of(path), written == default ? null : "Last changed " + When(written) }.Where(s => s != null));
		return what.Length > 0 ? what : null;
	}

	private void Tell()
	{
		_count.Text = _nothing.Length > 0 ? "" : RegText.Many(_info.Values, "value", "values") + "  ·  " + RegText.Many(_info.Subs, "key", "keys");
		_written.Text = _info.Written == default ? "" : "Written " + _info.Written.ToString("d MMMM yyyy, HH:mm", System.Globalization.CultureInfo.InvariantCulture);
		string? warning = RegKeys.Warning(_path), known = RegKnown.Of(_path), whose = Whose(_path);
		bool care = warning != null || whose != null;
		_warn.Text = string.Join(" ", new[] { whose, known, warning }.Where(x => x != null));
		_warn.ToolTip = _warn.Text.Length > 0 ? _warn.Text : null;
		_warn.Foreground = care ? L.Ink : L.Ink2;
		_warn.Margin = new Thickness(care ? 0.0 : 18.0, 0.0, 0.0, 0.0);
		_warnSign.Visibility = care ? Visibility.Visible : Visibility.Collapsed;
	}

	// ----- whose settings

	internal static SecurityIdentifier? QaFor;

	private static (SecurityIdentifier Who, string Mine, string Theirs)? _people;   // (Windows may have to ask for a name elsewhere, so once)

	internal string QaWarn => _warn.Text;

	// When this window runs in another account than that of the person at the screen: whose settings these are. Null: it is plain.
	private static string? Whose(string path)
	{
		if ((QaFor ?? ToolRun.For) is not { } who || !RegKeys.Below(path, Mine) && !RegKeys.Below(path, Hives + who.Value))
		{
			return null;
		}
		if (_people?.Who != who)
		{
			// (without the name of the PC, unless it makes the difference: the line is short)
			string me = Environment.UserDomainName + "\\" + Environment.UserName, other = ToolRun.NameOf(who), mePlain = RegKeys.NameOf(me), otherPlain = RegKeys.NameOf(other);
			_people = mePlain.Equals(otherPlain, StringComparison.OrdinalIgnoreCase) ? (who, me, other) : (who, mePlain, otherPlain);
		}
		(_, string mine, string theirs) = _people!.Value;
		return RegKeys.Below(path, Mine) ? "These are the settings of " + mine + ", not of " + theirs + "." : "These are the settings of " + theirs + ".";
	}

	private const string Mine = "HKEY_CURRENT_USER", Hives = "HKEY_USERS\\", Merged = "HKEY_CLASSES_ROOT\\";

	// The address that a window in another account was given, for that person's own settings: what is called HKEY_CURRENT_USER there is another
	// one here.
	internal static string Theirs(string text, string sid, Func<string, bool> there)
	{
		if (RegKeys.Parse(text) is not (string path, var value))
		{
			return text;
		}
		if (RegKeys.Below(path, Mine))
		{
			path = Hives + sid + path.Substring(Mine.Length);
		}
		else if (path.StartsWith(Merged, StringComparison.Ordinal) && Hives + sid + "\\Software\\Classes\\" + path.Substring(Merged.Length) is string own && there(own))
		{
			path = own;   // (what that person has of their own is seen there before what everybody has)
		}
		return Address(path, value);
	}

	// A key and a value in it, in a form that Visit takes however odd the name is.
	private static string Address(string path, string? value) => value is { Length: > 0 } && !value.Contains('"') ? "reg query \"" + path + "\" /v \"" + value + "\"" : path;

	// ----- where we are

	internal string At => _path;

	private string Spelled => _path;

	// A key in any spelling, or a key and a value, as somebody types it. What is not there leads to the nearest key above it.
	internal void Visit(string text)
	{
		if (RegKeys.Parse(text) is not (string path, var value))
		{
			Say("This is not the address of a key: " + (text.Length > 120 ? text.Substring(0, 120) + "…" : text));
			return;
		}
		if (path.Length == 0)
		{
			path = "HKEY_LOCAL_MACHINE";
		}
		Off(() =>
		{
			string p = path;
			while (p.Contains('\\') && !RegKeys.Exists(p))
			{
				p = RegKeys.ParentOf(p);
			}
			string rest = p.Length < path.Length ? path.Substring(p.Length + 1) : value ?? "";
			bool isValue = rest.Length > 0 && (RegKeys.Value(p, rest, out _) != null || rest is "(Default)" or "@");
			return (p, isValue ? rest is "(Default)" or "@" ? "" : rest : null, missing: p.Length < path.Length && !isValue);
		}, r =>
		{
			Go(r.p, r.Item2);
			if (r.missing)
			{
				Say("There is no key " + RegKeys.Short(path) + ". This is the nearest one above it.", 6.0);
			}
		});
	}

	// The open key, when it went away a moment ago. It may only have another name: when the disk is busy Windows tells of the old one that is
	// gone before the journal tells of the new one.
	private string? _lost;

	private long _lostAt;

	internal void Go(string path, string? value = null, bool remember = true)
	{
		_lost = null;
		if (path != _path)
		{
			if (remember && _path.Length > 0)
			{
				_back.Add(_path);
				_forward.Clear();
			}
			_path = path;
			_fresh.Clear();
			Keep("at", path);
			_values.Set(new List<RegVal>());
			_list.Nothing = _nothing = "";
			_list.Top();
		}
		_address.Text = Spelled;
		HideHints();
		_want = value;
		Load(again: false);
		if (_page == "rights")
		{
			Build();
		}
		_favs.Select(_places.Rows.Contains(path) ? path : null, show: false, tell: false);
		if ((_keys.Focused as RegTree.Node)?.Path != path || _keys.Source.IndexOf(_keys.Focused!) < 0)
		{
			_tree.Reach(path, n =>
			{
				if (_path == path && !IsOver)
				{
					_keys.Select(n, show: false, tell: false);
					_keys.Show(n == null ? -1 : _tree.IndexOf(n), middle: true);
				}
			});
		}
		Marks();
	}

	private string? _want;   // the value to be marked when they are there

	private void Step(List<string> from, List<string> to)
	{
		if (from.Count > 0)
		{
			to.Add(_path);
			string p = from[^1];
			from.RemoveAt(from.Count - 1);
			Go(p, remember: false);
		}
	}

	private void GoUp()
	{
		if (_path.Contains('\\'))
		{
			Go(RegKeys.ParentOf(_path));
		}
	}

	private void Load(bool again)
	{
		_stop.Cancel();
		CancellationTokenSource stop = _stop = new CancellationTokenSource();
		string path = _path;
		if (!again)
		{
			_watch?.Dispose();
			_watch = null;
		}
		Off(() =>
		{
			RegWatch? watch = again ? null : RegWatch.Of(path, Rang);   // (first, so that nothing is missed between)
			List<RegVal> all = RegKeys.Values(path, out int error, stop.Token);
			return (watch, all, error, info: RegKeys.Info(path));
		}, r =>
		{
			if (stop.IsCancellationRequested || path != _path)
			{
				r.watch?.Dispose();
				return;
			}
			_watch = r.watch ?? _watch;
			if (r.error is RegKeys.Gone or RegKeys.DeletedKey && path.Contains('\\'))
			{
				string lost = _lost ?? path;
				_path = "";
				Go(RegKeys.ParentOf(path), remember: false);
				(_lost, _lostAt) = (lost, Environment.TickCount64);
				return;
			}
			_nothing = r.error == 0 ? "" : "Windows does not let you read this key with your rights.";
			_info = (r.info.Subs, r.all.Count, r.info.Written);
			Shown(r.all, again);
		}, late: r => r.watch?.Dispose());
	}

	private DispatcherTimer? _fade;

	private void Shown(List<RegVal> all, bool again)
	{
		if (again)
		{
			// what has just changed is marked for a moment
			foreach (RegVal v in all)
			{
				if (_values.One(v.Name) is not RegVal old || old == Unset || !old.Same(v))
				{
					_fresh[v.Name] = Environment.TickCount64;
				}
			}
			if (_fresh.Count > 0)
			{
				_fade ??= new DispatcherTimer(TimeSpan.FromSeconds(4.0), DispatcherPriority.Background, delegate
				{
					_fade!.Stop();
					_fresh.Clear();
					_list.Refresh();
				}, Dispatcher);
				_fade.Stop();
				_fade.Start();
			}
		}
		if (_nothing.Length == 0 && !all.Exists(v => v.Name.Length == 0))
		{
			all.Add(Unset);
		}
		_list.Nothing = _nothing;
		_values.Set(all);
		Arrange();
		if (_want != null && _values.IndexOf(_want) >= 0)
		{
			_list.Select(_values.Key(_values.IndexOf(_want)), show: true);
			_want = null;
		}
		Tell();
	}

	// The default value first, the others as the head of the list says.
	private void Arrange()
	{
		IEnumerable<RegVal> q = (V)_list.Sort switch
		{
			V.Type => _values.Rows.OrderBy(v => RegText.TypeName(v.Type), StringComparer.Ordinal).ThenBy(v => v.Name, Logical.It),
			V.Data => _values.Rows.OrderBy(v => RegText.Show(v, 80), Logical.It),
			_ => _values.Rows.OrderBy(v => v.Name, Logical.It)
		};
		q = _list.Up ? q : q.Reverse();
		_values.Set(q.OrderBy(v => v.Name.Length == 0 ? 0 : 1).ToList());
		_list.Forget();
		_list.Refresh();
	}

	private sealed class Logical : IComparer<string>
	{
		internal static readonly Logical It = new Logical();

		public int Compare(string? a, string? b) => RegKeys.Order(a ?? "", b ?? "");
	}

	private int _rung;

	// Windows says that something in the open key has changed. Programs that write all the time are looked at a few times a second.
	private void Rang()
	{
		if (Interlocked.Exchange(ref _rung, 1) == 0)
		{
			Task.Delay(140).ContinueWith(delegate
			{
				_rung = 0;
				Dispatcher.BeginInvoke((Action)delegate
				{
					if (!IsOver)
					{
						Load(again: true);
						_tree.Again(_path);
					}
				});
			});
		}
	}

	// Something was changed here, in this window or another one, or undone.
	private void Happened(RegJournal.Change c) => Dispatcher.BeginInvoke((Action)delegate
	{
		if (IsOver)
		{
			return;
		}
		string? to = null;
		string here = _lost != null && (Naming || Environment.TickCount64 - _lostAt < 3000L) ? _lost : _path;
		foreach (RegStep s in c.Steps.Where(s => s.Act != RegAct.Value))
		{
			(string from, string now) = s.Act == RegAct.Rename ? c.Done ? (s.Path, s.NewPath) : (s.NewPath, s.Path) : ("", "");
			// (the same key stands below HKEY_CLASSES_ROOT too, and may be looked at there)
			foreach (Func<string, string?> seen in new Func<string, string?>[] { p => p, RegKeys.Merged })
			{
				if (seen(s.Path) is not string path)
				{
					continue;
				}
				_tree.Again(RegKeys.ParentOf(path), () => _keys.Select(_tree.Find(_path), show: false, tell: false));
				to = from.Length > 0 && seen(from) is string was && seen(now) is string it && RegKeys.Below(here, was) ? it + here.Substring(was.Length) : to;
			}
		}
		if (to != null)
		{
			_path = "";
			Go(to, remember: false);
		}
		else
		{
			Load(again: true);
		}
		Off(() => Journal.Next, n => { _next = n; Marks(); });
		ChangesAgain();
	});

	private string? _unsaved;   // the address of what stands in the value page, while it is being said that it could not be saved

	// (that page can be open for another key than the one that is looked at, and anything else that is refused is about this one)
	protected override (string Tool, string? Where)? AsAdmin => (ToolRun.Registry, QaOffered = _unsaved ?? _path);

	protected override bool HasWork => _draft is { Typed: true };

	internal string? QaOffered;

	internal (string? Where, bool Work) QaAsAdmin => (AsAdmin?.Where, HasWork);

	internal void QaUndo() => Undo(back: true);

	private void Undo(bool back, bool anyway = false) => Long(g => back ? Journal.Undo(anyway, g) : Journal.Redo(anyway, g), a =>
	{
		if (a is { Error: string wrong, Done: RegJournal.Change c } && (a.Lost || a.Away))
		{
			_unread = true;
			Ask(Sentence(wrong) + " So \"" + c.What + "\" cannot be " + (back ? "undone" : "done again") + (a.Away ? " now" : " any more") + ". Leave it out? "
				+ (back ? (a.Away ? "It can be put back later from the list of changes. " : "") + "Undo goes on with the change before it, when there is one." : "Redo goes on with the next one, when there is one."),
				("Leave it out", () => Off(() => { Journal.Skip(c.Id, back); return true; }, delegate { })));
			return;
		}
		Answered(a, back ? "Undone: " : "Done again: ", () => Undo(back, anyway: true));
	});

	private void Answered(RegJournal.Answer a, string word, Action anyway)
	{
		_unread |= a.Cut != null || a.Error != null || a.Conflict != null;
		if (a.Cut != null)
		{
			AskCut(a.Cut, a.Error ?? "");
		}
		else if (a.Error != null)
		{
			Say(Sentence(a.Error), 8.0);
		}
		else if (a.Conflict != null)
		{
			Ask("Something else has changed this since (" + a.Conflict + "). Put the earlier state there anyway? What is there now can be put back again.", ("Put it there", anyway));
		}
		else if (a.Done != null)
		{
			Say(word + a.Done.What);
		}
	}

	private static string Sentence(string s) => s.Length == 0 ? s : char.ToUpper(s[0]) + s.Substring(1);

	// Every change goes this way: written down first, done afterwards, told when it did not work.
	// of: what stands in the value page, when that is what is to be saved.
	private void Do(string what, Func<IEnumerable<RegStep>> steps, Action? then = null, Draft? of = null) => Long(g => Journal.Do(what, steps(), g) is string e ? (Wrong: e, Cut: g.Word.Length > 0 && Journal.Cut is RegJournal.Moving m && m.Change?.What == what ? m : null, g.Half) : (Wrong: (string?)null, Cut: (RegJournal.Moving?)null, Half: false), r =>
	{
		_unread |= r.Wrong != null;
		if (r.Cut != null)
		{
			AskCut(r.Cut, r.Wrong!);
		}
		else if (r.Wrong != null)
		{
			_unsaved = of == null ? null : Address(of.Path, of.Old?.Name);
			Say((r.Half ? "" : "Nothing was changed. ") + Sentence(r.Wrong), r.Half ? 14.0 : 8.0);
			_unsaved = null;
		}
		else
		{
			then?.Invoke();
		}
	});

	// ----- the address and what it offers

	private Border _hints = null!;

	private RegSheet _hintList = null!;

	private ListSource<string> _hintRows = null!;

	private CancellationTokenSource _hintStop = new CancellationTokenSource();

	private bool _typing;

	private void AddressWorks()
	{
		_hintRows = new ListSource<string>((s, _) => s, s => s) { Pictures = _ => RegArt.Folder(L) };
		_hintList = new RegSheet(L, _hintRows, new[] { new SheetColumn(V.Name, "Key", 200.0, stretch: true) }, "Keys to choose from", heads: false);
		_hints = new Border { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Background = L.Dark ? new SolidColorBrush(Color.FromRgb(0x2B, 0x2B, 0x2B)) : Brushes.White, BorderBrush = L.Pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = new CornerRadius(Mac ? 10.0 : Kind == StyleKind.Windows11 ? 7.0 : 0.0), Padding = new Thickness(0.0, 4.0, 0.0, 4.0), Child = _hintList, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18.0, ShadowDepth = 4.0, Opacity = 0.28, Direction = 270.0 } };
		Panel.SetZIndex(_hints, 40);
		_hintList.Chosen = delegate
		{
			if (_hintList.Focused is string s && _hintList.HasKeys)
			{
				Take(s);
			}
		};
		_address.GotKeyboardFocus += delegate { Faded(); Dispatcher.BeginInvoke((Action)_address.SelectAll); };
		_address.LostKeyboardFocus += delegate { _address.ScrollToHome(); Faded(); };
		_address.SizeChanged += delegate { Faded(); };
		_address.TextChanged += delegate { Faded(); };
		_address.LostKeyboardFocus += delegate
		{
			if (!_hintList.IsKeyboardFocusWithin && !_hintList.IsMouseOver)
			{
				HideHints();
			}
		};
		_address.TextChanged += delegate
		{
			if (_address.IsKeyboardFocused && !_typing)
			{
				Offer(_address.Text);
			}
		};
		_address.PreviewKeyDown += delegate(object _, KeyEventArgs e)
		{
			if (e.Key == Key.Enter)
			{
				e.Handled = true;
				string text = _hints.IsVisible && _hintList.Focused is string s ? Whole(s) : _address.Text;
				HideHints();
				Visit(text);
				_list.Keys.Focus();
			}
			else if (e.Key is Key.Down or Key.Up && _hints.IsVisible && _hintRows.Count > 0)
			{
				e.Handled = true;
				int at = _hintList.Focused == null ? -1 : _hintRows.IndexOf(_hintList.Focused);
				_hintList.Select(_hintRows.Key(Math.Clamp(at + (e.Key == Key.Down ? 1 : -1), 0, _hintRows.Count - 1)), show: true, tell: false);
			}
			else if (e.Key == Key.Tab && _hints.IsVisible && _hintRows.Count > 0 && Keyboard.Modifiers == ModifierKeys.None)
			{
				e.Handled = true;
				Take(_hintList.Focused as string ?? _hintRows.Rows[0]);
			}
		};
	}

	private static readonly Brush Fading = Fade();

	private static Brush Fade()
	{
		LinearGradientBrush b = new LinearGradientBrush { StartPoint = new Point(0.0, 0.0), EndPoint = new Point(1.0, 0.0), GradientStops = { new GradientStop(Colors.Black, 0.88), new GradientStop(Colors.Transparent, 1.0) } };
		b.Freeze();
		return b;
	}

	// An address that is longer than its field runs out softly at the right, as long as nobody writes in it.
	private void Faded()
	{
		bool on = !_address.IsKeyboardFocused && _address.ActualWidth > 40.0 && new OneLine(_address.Text, L.Face, 13.0, L.Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip).Width > _address.ActualWidth - 6.0;
		if (on != (_address.OpacityMask != null))
		{
			_address.OpacityMask = on ? Fading : null;
			_address.ToolTip = on ? _address.Text : null;
		}
		else if (on)
		{
			_address.ToolTip = _address.Text;
		}
	}

	private string Whole(string name) => _address.Text.LastIndexOf('\\') is int cut && cut >= 0 ? _address.Text.Substring(0, cut + 1) + name : name;

	// The name is written into the field and the keys below it are offered next.
	private void Take(string name)
	{
		_typing = true;
		_address.Text = Whole(name) + "\\";
		_address.CaretIndex = _address.Text.Length;
		_typing = false;
		_address.Focus();
		Offer(_address.Text);
	}

	// The keys that go on from what has been typed: first those that begin so, then those that have it somewhere.
	internal static List<string> Next(string typed, CancellationToken stop = default)
	{
		int cut = typed.LastIndexOf('\\');
		string begun = cut < 0 ? typed : typed.Substring(cut + 1);
		string? above = cut < 0 ? "" : RegKeys.Parse(typed.Substring(0, cut))?.Path;
		if (above == null)
		{
			return new List<string>();
		}
		List<string> names = above.Length == 0 ? RegKeys.Roots.ToList() : RegKeys.Names(above, out _, stop);
		if (above.Length == 0)
		{
			string root = begun;
			return names.Where(n => n.Contains(root, StringComparison.OrdinalIgnoreCase) || RegKeys.Short(n).StartsWith(root, StringComparison.OrdinalIgnoreCase)).ToList();
		}
		return names.Where(n => n.StartsWith(begun, StringComparison.OrdinalIgnoreCase)).Concat(names.Where(n => begun.Length > 0 && n.Length > begun.Length && !n.StartsWith(begun, StringComparison.OrdinalIgnoreCase) && n.Contains(begun, StringComparison.OrdinalIgnoreCase))).Take(500).ToList();
	}

	internal void Offer(string typed)
	{
		_hintStop.Cancel();
		CancellationTokenSource stop = _hintStop = new CancellationTokenSource();
		Off(() => Next(typed, stop.Token), names =>
		{
			if (stop.IsCancellationRequested)
			{
				return;
			}
			if (names.Count == 0)
			{
				HideHints();
				return;
			}
			_hintRows.Set(names);
			_hintList.Select(null, show: false, tell: false);
			double x = _addressField.TranslatePoint(new Point(0.0, 0.0), Host).X, from = Math.Max(8.0, x);
			_hints.Margin = new Thickness(from, 2.0, 0.0, 0.0);
			_hints.Width = Math.Max(240.0, Math.Min(_addressField.ActualWidth + Math.Min(0.0, x - 8.0), Host.ActualWidth - from - 8.0));
			_hints.Height = Math.Min(10, names.Count) * RegSheet.RowH + 14.0;
			_hints.Visibility = Visibility.Visible;
			_hintList.Top();
			_hintList.Refresh();
		});
	}

	private void HideHints()
	{
		_hintStop.Cancel();
		_hints.Visibility = Visibility.Collapsed;
	}

	// ----- keys

	protected override bool Pressed(Key key, bool ctrl, bool shift, bool alt)
	{
		bool typing = Keyboard.FocusedElement is TextBoxBase || _hex != null && _hex.IsKeyboardFocusWithin;
		switch (key)
		{
		case Key.F5: Load(again: false); _tree.Again(_path); return true;
		case Key.F3: NextHit(shift ? -1 : 1); return true;
		case Key.F when ctrl: Show("search"); return true;
		case Key.L when ctrl: case Key.D when alt: case Key.F4 when !alt: _address.Focus(); return true;
		case Key.Left when alt: Step(_back, _forward); Marks(); return true;
		case Key.Right when alt: Step(_forward, _back); Marks(); return true;
		case Key.Up when alt: GoUp(); return true;
		case Key.S when ctrl && _page == "edit": Save(); return true;
		case Key.Escape when _hints.IsVisible: HideHints(); return true;
		case Key.Escape when _address.IsKeyboardFocused: _address.Text = Spelled; _list.Keys.Focus(); return true;
		case Key.Escape when _list.QaEdit is { IsKeyboardFocused: true } || _keys.QaEdit is { IsKeyboardFocused: true } || _favs.QaEdit is { IsKeyboardFocused: true }: return false;
		case Key.Escape when _page.Length > 0: Show(""); _list.Keys.Focus(); return true;
		}
		if (typing)
		{
			return false;
		}
		switch (key)
		{
		case Key.Z when ctrl && !shift: Undo(back: true); return true;
		case Key.Y when ctrl: case Key.Z when ctrl && shift: Undo(back: false); return true;
		case Key.Delete: if (_keys.HasKeys) { DeleteKey(); } else if (_list.HasKeys) { DeleteValues(); } return true;
		case Key.F2: if (_keys.HasKeys) { RenameKey(); } else if (_list.HasKeys) { RenameValue(); } return true;
		case Key.C when ctrl && shift: CopyText(_path); return true;
		case Key.D when ctrl: Favourite(_path); return true;
		case Key.E when ctrl: if (_list.HasKeys && Picked().Count > 1) { ExportValues(); } else { ExportKey(); } return true;
		case Key.N when ctrl: NewWindow(); return true;
		case Key.Back: GoUp(); return true;
		}
		return false;
	}

	protected override void BackToWork() => _list.Keys.Focus();

	protected override void OnPreviewDragOver(DragEventArgs e)
	{
		base.OnPreviewDragOver(e);
		if (Dropped(e) != null)
		{
			(e.Effects, e.Handled) = (DragDropEffects.Copy, true);
		}
	}

	protected override void OnPreviewDrop(DragEventArgs e)
	{
		base.OnPreviewDrop(e);
		if (Dropped(e) is string file)
		{
			e.Handled = true;
			ShowImport(file);
		}
	}

	private static string? Dropped(DragEventArgs e) => e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } f && f[0].EndsWith(".reg", StringComparison.OrdinalIgnoreCase) ? f[0] : null;

	protected override void Over()
	{
		Journal.Changed -= Happened;
		_stop.Cancel();
		_hintStop.Cancel();
		_comparing.Cancel();
		_closed.Cancel();
		_watch?.Dispose();
		_watch = null;
		_fade?.Stop();
		_search?.Stop();
		_pulse?.Stop();
		_goingPulse?.Stop();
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
}
