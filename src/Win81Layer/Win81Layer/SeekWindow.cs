#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// Find files: every file of every drive by its name, as one types. All the work is done by SeekEngine on a thread of its own, which is
// there as long as this window is; the window only draws what came last.
internal sealed partial class SeekWindow : SmallApp
{
	internal static void Open(string? text = null)
	{
		long began = System.Diagnostics.Stopwatch.GetTimestamp();
		SeekWindow? w = All<SeekWindow>().FirstOrDefault(x => x.IsVisible);
		if (w == null)
		{
			new SeekWindow(text, began: began).Present();
			return;
		}
		w.Front();
		if (text != null)
		{
			w._find.Text = text;
			w._find.CaretIndex = text.Length;
		}
		w._find.Focus();
	}

	private readonly SeekEngine _engine;

	private string _words;

	private SeekList _list = null!;

	private SeekSide _side = null!;

	private TextBox _find = null!;

	private TextBlock _count = null!, _right = null!;

	private FrameworkElement? _help;

	private int _group;

	private char _drive;

	private SeekCounts? _counts;

	private char[] _of = Array.Empty<char>();

	private readonly char[] _letters;

	private IReadOnlyDictionary<char, string> _names = new Dictionary<char, string>();

	private string _state = "", _nothing = "";   // what the engine is at; why there is nothing to be found at all

	private string _unread = "";       // the drives that could not be read, and why

	private DateTime? _aged;           // the drives cannot be opened: the lists are from this time

	private FilesButton _offer = null!, _renew = null!;   // the names read with administrator rights, by the helper alone

	private string _size = "";

	private bool _settled;

	internal SeekWindow(string? text = null, StyleKind? kind = null, bool? glass = null, string? folder = null, char[]? letters = null, long began = 0) : base("seek", "Find files", "Find files.exe", 1120.0, 720.0, 640.0, 340.0, kind: kind, glass: glass, began: began)
	{
		_words = text ?? "";
		_letters = letters ?? FileNames.Letters();
		_engine = new SeekEngine(Dispatcher, folder ?? FileNames.Folder, _letters)
		{
			Shown = Came,
			Counted = (n, of) =>
			{
				(_counts, _of) = (n, of);
				_side.Counts(n, of);
			},
			Changed = n => _list.Changed(n),
			Known = () => _list.Known(),
			Said = (word, nothing) =>
			{
				_state = nothing ? "" : word;
				_nothing = nothing ? word : "";
				Tell();
			},
			Unread = said =>
			{
				_unread = said;
				Tell();
			},
			Aged = at =>
			{
				_aged = at;
				Tell();
			}
		};
		Dress();
		_engine.Find(Wish);
		_engine.Begin();
		Loaded += delegate
		{
			if (ShowActivated)
			{
				_find.Focus();
				_find.CaretIndex = _find.Text.Length;
			}
		};
		IsVisibleChanged += delegate { See(); };
		StateChanged += delegate { See(); };
		Activated += delegate { See(); };
		Deactivated += delegate { See(); };
		if (letters == null)
		{
			// (the names of the drives: a disk may have to wake up for it)
			Task.Run(() =>
			{
				Dictionary<char, string> names = new Dictionary<char, string>();
				foreach (char c in _letters)
				{
					try { names[c] = new DriveInfo(c.ToString()).VolumeLabel; }
					catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
				}
				return names;
			}).ContinueWith(t => Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				if (!IsOver && t.IsCompletedSuccessfully)
				{
					_names = t.Result;
					_side.Drives(_letters, _names);
				}
			}), TaskScheduler.Default);
		}
	}

	private void See() => _engine.See(IsVisible && WindowState != WindowState.Minimized, IsActive);

	private SeekEngine.Wish Wish => new SeekEngine.Wish(_words, _group, _drive, _list.Sort, _list.Down);

	protected override void Fill()
	{
		SeekList? old = _list;
		_list = new SeekList(L)
		{
			Chosen = Choose,
			Opened = OpenPicked,
			Up = delegate { _find.Focus(); },
			Menu = RowMenu,
			Unsure = some =>
			{
				if (_list.V is SeekEngine.View v)
				{
					_engine.Ask(v.Base, some);
				}
			},
			Dragged = DragOut,
			Sized = () => Keep("columns", _list.Layout),
			Sorted = delegate
			{
				Keep("sort", (_list.Down ? "-" : "") + _list.Sort);
				_list.Top();
				Go();
			}
		};
		_list.Layout = Kept("columns") ?? "";
		if (old != null)
		{
			_list.Follow(old);
			old.Close();
		}
		else if (Kept("sort") is { Length: > 0 } sort && Enum.TryParse(sort.TrimStart('-'), out SeekSort by))
		{
			(_list.Sort, _list.Down) = (by, sort[0] == '-');
		}
		string text = _words;
		bool had = _find is { IsKeyboardFocusWithin: true };
		(Grid field, _find) = Field("Type a part of a name", double.NaN);
		(field.MaxWidth, field.MinWidth) = (680.0, 40.0);
		field.HorizontalAlignment = HorizontalAlignment.Stretch;
		field.Margin = new Thickness(Mac ? 6.0 : Kind == StyleKind.Windows11 ? 190.0 : 4.0, 0.0, 10.0, 0.0);
		_find.Text = text;
		_find.ToolTip = null;
		_find.TextChanged += delegate
		{
			if (_find.Text != _words)
			{
				_words = _find.Text;
				Go();
			}
		};
		if (had)
		{
			Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate { _find.Focus(); });
		}
		if (Kind == StyleKind.Windows11)
		{
			// (the name of the window stands at the left of the field)
			StackPanel name = Row();
			name.HorizontalAlignment = HorizontalAlignment.Left;
			name.IsHitTestVisible = false;
			name.Children.Add(new Image { Source = Icon, Width = 16.0, Height = 16.0, Margin = new Thickness(6.0, 0.0, 9.0, 0.0) });
			name.Children.Add(Heading);
			Middle.Children.Add(name);
		}
		Middle.Children.Add(field);
		Tools.Children.Add(Group(
			Act(0xE838, "", "Show in its folder\nCtrl+Enter", ShowPicked, () => _list.Picks.Count > 0),
			Act(0xE8C8, "", "Copy the path\nCtrl+Shift+C", CopyPaths, () => _list.Picks.Count > 0),
			Act(0xE897, "", "Words for searching\nF1", Help, on: () => _help != null),
			ActMenu(0xE712, "", "More", MoreMenu)));
		_side = new SeekSide(L) { Group = _group, Drive = _drive };
		_side.Drives(_letters, _names);
		_side.Counts(_counts, _of);
		_side.Chosen = delegate
		{
			(_group, _drive) = (_side.Group, _side.Drive);
			Go();
		};
		Side(_side, 212.0, 150.0, 340.0);
		_help = null;
		Host.Margin = new Thickness(Mac ? 8.0 : 0.0, Mac ? 0.0 : 2.0, Mac ? 2.0 : 0.0, 0.0);
		Host.Children.Add(_list);
		_offer = new FilesButton(L, 0xEA18, "Read the names as administrator", "Read the names as administrator\nCtrl+R", RiseNow) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed, On = true };
		_list.SizeChanged += delegate { _offer.Margin = new Thickness(0.0, _list.BelowWords, 0.0, 0.0); };
		Host.Children.Add(_offer);
		_renew = new FilesButton(L, 0xEA18, "Read again", "Read the names again as administrator\nCtrl+R", RiseNow) { Height = 22.0, SignSize = 12.0, WordSize = 12.0, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8.0, 0.0, 0.0, 0.0), Visibility = Visibility.Collapsed };
		DockPanel.SetDock(_renew, Dock.Right);
		_right = Text("", 12.0, L.Ink2);
		_right.Margin = new Thickness(16.0, 0.0, 0.0, 0.0);
		_right.HorizontalAlignment = HorizontalAlignment.Right;
		_count = Text("", 12.0, L.Ink2);
		AutomationProperties.SetLiveSetting(_count, AutomationLiveSetting.Polite);
		Foot.Children.Add(_renew);
		Foot.Children.Add(_count);
		Foot.Children.Add(_right);   // (what is left for it: in a narrow window it is cut and not the number, and its tip has all of it)
		Tell();
	}

	private void Go()
	{
		_settled = false;
		_wait = null;
		DropAsk();
		_engine.Find(Wish);
	}

	// Only the helper gets the rights, for the seconds it takes: this window, and what is opened from it, stays as it is.
	private void RiseNow()
	{
		if (_offer.Visibility == Visibility.Visible || _renew.Visibility == Visibility.Visible)
		{
			_engine.Rise();
		}
	}

	// The engine has found something, or what it found has changed.
	private void Came(SeekEngine.View v)
	{
		SeekEngine.Wish? was = _list.V?.For;
		bool same = v.For.Same(was);
		if (!same)
		{
			_list.Picks.Clear();
			_list.PickNone();
			_list.Top();
			_size = "";
		}
		_settled = v.For.Equals(Wish) && v.First == null;
		_list.Show(v, same && (v.Live || v.First == null));
		if (_wait is { } act && v.For.Same(Wish))
		{
			_wait = null;
			if (v.Count > 0)
			{
				WithFirst(act);
			}
		}
		Tell();
		QaCame?.Invoke(v);
	}

	private string Nothing
	{
		get
		{
			if (_nothing.Length > 0)
			{
				return _nothing;
			}
			if (_list.V == null)
			{
				return "";
			}
			string said = _words.Trim();
			string where = (_group > 0 ? " in " + SeekGroups.List[_group].Name : "") + (_drive != 0 ? " on " + _drive + ":" : "");
			return (said.Length > 0 ? "Nothing found for \u201C" + said + "\u201D" + where : "Nothing" + where) + (where.Length > 0 ? "\nCtrl+0 looks everywhere" : "") + (_unread.Length > 0 ? "\n" + NotAll + _unread : "");
		}
	}

	private const string NotAll = "Not all files are here. ";

	private void Tell()
	{
		_list.Nothing = Nothing;
		SeekEngine.View? v = _list.V;
		if (v is not { Count: > 0 })
		{
			_list.Redraw();
		}
		int n = v?.Count ?? 0, picked = _list.Picks.Count;
		string left = v == null ? "" : RegText.Many(n, "file", "files").Replace("files", _group == SeekGroups.Folders ? "folders" : "files");
		left = _group == SeekGroups.Folders && n == 1 ? "1 folder" : left;
		_count.Text = left + (picked > 0 ? "   \u00B7   " + picked.ToString("N0", CultureInfo.CurrentCulture) + " chosen" + (_size.Length > 0 ? ", " + _size : "") : "");
		string trouble = v?.Trouble.FirstOrDefault() ?? "";
		_right.Text = trouble.Length > 0 ? trouble : _state.Length > 0 ? _state : _aged is DateTime at ? "Names as of " + (at.Date == DateTime.Today ? "" : at.ToString("d", CultureInfo.CurrentCulture) + " ") + at.ToString("t", CultureInfo.CurrentCulture) + (_unread.Length > 0 ? ". " + _unread : "") : _unread.Length > 0 ? NotAll + _unread : v is { HasFacts: false } && _nothing.Length == 0 ? "Sizes and dates are not there yet" : "";
		_right.Foreground = trouble.Length > 0 ? L.Ink : L.Ink2;
		_right.ToolTip = _right.Text.Length > 0 ? _right.Text : null;
		bool can = ToolRun.CanRise;
		_offer.Visibility = can && _nothing == SeekEngine.NoRights && n == 0 && _help == null ? Visibility.Visible : Visibility.Collapsed;
		_renew.Visibility = can && _aged != null && _state.Length == 0 && _nothing.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
		Marks();
	}

	private int _sums;

	// How much the chosen ones are together: for one at once, for many beside the work of the window.
	private void Choose()
	{
		int turn = ++_sums, n = _list.Picks.Count;
		_size = "";
		DropAsk();   // (it asked about what was chosen before)
		if (n > 0 && _list.V is SeekEngine.View v)
		{
			if (n <= 200)
			{
				Sum(_list.Picks.All());
			}
			else
			{
				SeekEngine.View held = v.Hold();
				ulong[] bits = _list.Picks.Copy();
				Task.Run(() =>
				{
					long sum = 0;
					for (int w = 0; w < bits.Length; w++)
					{
						for (ulong b = bits[w]; b != 0; b &= b - 1)
						{
							int r = (w << 6) + System.Numerics.BitOperations.TrailingZeroCount(b);
							sum += held.Base.Folder(r) ? 0L : held.Base.Fact(r, out _).Size;
						}
					}
					held.Dispose();
					Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
					{
						if (!IsOver && turn == _sums)
						{
							_size = QuickLookFile.Size(sum);
							Tell();
						}
					});
				});
			}
			void Sum(IEnumerable<int> all)
			{
				List<int> files = all.Where(r => !v.Base.Folder(r)).ToList();
				_size = files.Count == 0 || !v.HasFacts ? "" : QuickLookFile.Size(files.Sum(r => v.Base.Fact(r, out _).Size));
			}
		}
		Tell();
		if (_handle != 0 && QuickLook.LooksAt(_handle) && n is > 0 and <= 500 && Paths() is { } seen && FileShell.Odd(seen) == null)
		{
			QuickLook.Look(seen, _handle);
		}
	}

	private nint _handle => new System.Windows.Interop.WindowInteropHelper(this).Handle;

	// ----- the words of the search

	private void Help()
	{
		if (_help != null)
		{
			Host.Children.Remove(_help);
			_help = null;
			_list.Visibility = Visibility.Visible;
			Tell();
			_find.Focus();
			return;
		}
		SeekHelp words = new SeekHelp(L, (put, from, length) =>
		{
			Help();
			string before = _find.Text.TrimEnd();
			before = before.Length > 0 ? before + " " : "";
			_find.Text = before + put;
			_find.Focus();
			_find.Select(before.Length + from, length);
		});
		Border pane = Pane(words, new Thickness(Mac ? 0.0 : 8.0, Mac ? 0.0 : 8.0, 8.0, 8.0), L.Pal.HighContrast ? L.Page : Mac ? L.Glassy : L.Pal.Card);
		_help = pane;
		_list.Visibility = Visibility.Hidden;
		Host.Children.Add(pane);
		if (Motion.Enabled && IsVisible && !MacTokens.NewNow)
		{
			// (it comes up by a few points while it appears: two values of the picture, nothing is laid out again)
			TranslateTransform move = new TranslateTransform(0.0, 8.0);
			pane.RenderTransform = move;
			pane.Opacity = 0.0;
			Spring at = new Spring(8.0, 0.22, 1.0, 0.1) { Target = 0.0 };
			Frames.Run(dt =>
			{
				bool more = at.Step(dt);
				move.Y = at.Value;
				pane.Opacity = Math.Clamp(1.0 - at.Value / 8.0, 0.0, 1.0);
				return more;
			});
		}
		Tell();
		words.Focus();
	}

	protected override void BackToWork()
	{
		if (_list.Picks.Count > 0)
		{
			_list.Keys.Focus();
		}
		else
		{
			_find.Focus();
		}
	}

	// ----- keys

	protected override bool Pressed(Key key, bool ctrl, bool shift, bool alt)
	{
		if (_list.Editing)
		{
			return false;
		}
		bool rows = _list.HasKeys, some = _list.Picks.Count > 0;
		switch (key)
		{
		case Key.F1 when !ctrl && !alt: Help(); return true;
		case Key.Escape when _help != null: Help(); return true;
		case Key.Escape when rows: _find.Focus(); _find.SelectAll(); return true;
		case Key.Escape when _find.Text.Length > 0: _find.Text = ""; _find.Focus(); return true;
		case Key.F or Key.L when ctrl && !shift && !alt:
		case Key.F3 when !ctrl && !alt: _find.Focus(); _find.SelectAll(); return true;
		case Key.Down when _find.IsKeyboardFocused && !ctrl && !alt && _help == null: ToList(); return true;
		case Key.Enter when _find.IsKeyboardFocused && ctrl && _help == null: Entered(ShowPicked); return true;
		case Key.Enter when _find.IsKeyboardFocused && !alt && _help == null: Entered(OpenPicked); return true;
		case Key.Enter when rows && ctrl: ShowPicked(); return true;
		case Key.Enter when rows && alt: Properties(); return true;
		case Key.Enter when rows: OpenPicked(); return true;
		case Key.F2 when some && _help == null: Rename(); return true;
		case Key.Delete when rows && some: Delete(shift); return true;
		case Key.C when ctrl && shift && some: CopyPaths(); return true;
		case Key.C when ctrl && rows && some: Copy(cut: false); return true;
		case Key.X when ctrl && rows && some: Copy(cut: true); return true;
		case Key.Space when rows && some && !ctrl && !shift && (Mac || QuickLook.On): Peek(); return true;
		case Key.E when ctrl && !shift && !alt: AskExport(); return true;
		case Key.W when ctrl && !shift && !alt: Close(); return true;
		case Key.F5: _engine.Soon(); return true;
		case Key.R when ctrl && !shift && !alt: RiseNow(); return true;
		case >= Key.D0 and <= Key.D8 when ctrl && !alt && !shift: To(key - Key.D0); return true;
		case >= Key.NumPad0 and <= Key.NumPad8 when ctrl && !alt && !shift: To(key - Key.NumPad0); return true;
		default: return false;
		}
	}

	// Ctrl+1 to 8: the groups; Ctrl+0: everything, on all drives.
	private void To(int n) => _side.Pick(Math.Max(0, n - 1), n == 0 ? '\0' : _drive);

	private void ToList()
	{
		if (_list.Count > 0)
		{
			if (_list.Picks.Count == 0)
			{
				_list.Take(0, false, false);
				_list.Show(0);
			}
			_list.Keys.Focus();
		}
	}

	// Letters that are typed over the list belong to the field.
	protected override void OnPreviewTextInput(TextCompositionEventArgs e)
	{
		base.OnPreviewTextInput(e);
		if (!e.Handled && !_list.Editing && !_find.IsKeyboardFocused && _help == null && e.Text.Length > 0 && !char.IsControl(e.Text[0]) && e.Text != " ")
		{
			e.Handled = true;
			_find.Focus();
			_find.Select(_find.Text.Length, 0);
			_find.SelectedText = e.Text;
			_find.Select(_find.Text.Length, 0);
		}
	}

	protected override void Over()
	{
		if (_handle != 0 && QuickLook.LooksAt(_handle))
		{
			QuickLook.Close();
		}
		_engine.Close();
		_list.Close();
	}
}
