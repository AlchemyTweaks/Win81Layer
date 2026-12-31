#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Win81Layer;

// One thing that was found.
internal sealed class QuickItem
{
	internal string Title = "", Detail = "", Glyph = "";

	internal string? Path;      // a file or a folder

	internal bool Folder;

	internal AppEntry? App;

	internal SystemHit? Setting;

	internal Action? Do;        // an answer or a search in the web
}

internal sealed class QuickSearchWindow : Window
{
	private const double Wide = 640.0, FieldTall = 58.0, RowTall = 46.0, FootTall = 32.0;

	private const int Rows = 8, Most = 100;

	private static readonly string[] Kinds = { "All", "Apps", "Files", "Folders", "Settings" };

	private static readonly FontFamily Signs = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

	private readonly HubPalette _pal = HubPalette.Compute();

	private readonly Brush _accent;

	private readonly TextBox _box;

	private readonly TextBlock _cue, _kindText, _hints, _count;

	private readonly Border _foot, _line, _thumb;

	private readonly Canvas _list;

	private readonly Row[] _rows = new Row[Rows];

	private readonly Grid _all;

	private List<QuickItem> _items = new List<QuickItem>();

	private int _top, _at, _kind;

	private long _found;

	private bool _moved, _menu, _leaving;

	private string _say = "";

	private Point _mouse = new Point(-1.0, -1.0);

	private CancellationTokenSource _stop = new CancellationTokenSource();

	private readonly Icons _icons;

	internal QuickSearchWindow()
	{
		Title = "Quick Search";
		WindowStyle = WindowStyle.None;
		ResizeMode = ResizeMode.NoResize;
		ShowInTaskbar = false;
		Topmost = true;
		UseLayoutRounding = true;
		WindowStartupLocation = WindowStartupLocation.Manual;
		Width = Wide;
		Height = FieldTall;
		FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		bool glass = WindowGlass.On && !_pal.HighContrast;
		Background = glass ? WindowGlass.Tint(((SolidColorBrush)_pal.Page).Color, _pal.Ink2) : _pal.Page;
		Foreground = _pal.Ink;
		_accent = _pal.SelectedBar ?? _pal.ToggleOn;
		_icons = new Icons(Dispatcher);
		WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0.0, ResizeBorderThickness = default, GlassFrameThickness = WindowGlass.Frame(glass), CornerRadius = default, UseAeroCaptionButtons = false });

		_box = new TextBox { Background = Brushes.Transparent, BorderThickness = default, Foreground = _pal.Ink, CaretBrush = _pal.Ink, FontSize = 19.0, VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Padding = default, FocusVisualStyle = null, MaxLength = 300, Template = Plain() };
		AutomationProperties.SetName(_box, "Search");
		_cue = new TextBlock { Text = "Search apps, files and settings", FontSize = 19.0, Foreground = _pal.Ink2, Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Margin = new Thickness(2.0, 0.0, 0.0, 0.0) };
		_kindText = new TextBlock { FontSize = 12.0, Foreground = _pal.Ink2, VerticalAlignment = VerticalAlignment.Center };
		Border kind = new Border { Child = _kindText, Background = _pal.Card, BorderBrush = _pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = Look.PillRadius, Padding = new Thickness(11.0, 3.0, 11.0, 4.0), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, ToolTip = "What to look for (Tab)" };
		kind.MouseEnter += delegate { kind.Background = _pal.RowHover; };
		kind.MouseLeave += delegate { kind.Background = _pal.Card; };
		kind.MouseLeftButtonUp += delegate { NextKind(1); };
		Grid field = new Grid { Height = FieldTall, Margin = new Thickness(20.0, 0.0, 16.0, 0.0) };
		field.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34.0) });
		field.ColumnDefinitions.Add(new ColumnDefinition());
		field.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		field.Children.Add(new TextBlock { Text = "\uE721", FontFamily = Signs, FontSize = 17.0, Foreground = _pal.Ink2, VerticalAlignment = VerticalAlignment.Center });
		Grid.SetColumn(_box, 1);
		Grid.SetColumn(_cue, 1);
		Grid.SetColumn(kind, 2);
		field.Children.Add(_cue);
		field.Children.Add(_box);
		field.Children.Add(kind);

		_line = new Border { Height = 1.0, Background = _pal.Separator, Margin = new Thickness(16.0, 0.0, 16.0, 0.0) };
		_list = new Canvas { Height = Rows * RowTall, Background = Brushes.Transparent, ClipToBounds = true, Margin = new Thickness(0.0, 6.0, 0.0, 2.0) };
		for (int i = 0; i < Rows; i++)
		{
			_rows[i] = new Row(this) { Width = Wide - 16.0, Height = RowTall - 2.0 };
			Canvas.SetLeft(_rows[i], 8.0);
			Canvas.SetTop(_rows[i], i * RowTall + 1.0);
			_list.Children.Add(_rows[i]);
		}
		_thumb = new Border { Width = 3.0, CornerRadius = new CornerRadius(1.5), Background = _pal.ScrollThumb, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
		Canvas.SetLeft(_thumb, Wide - 6.0);
		_list.Children.Add(_thumb);
		_hints = new TextBlock { FontSize = 11.5, Foreground = _pal.Ink2, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
		_count = new TextBlock { FontSize = 11.5, Foreground = _pal.Ink2, VerticalAlignment = VerticalAlignment.Center };
		DockPanel foot = new DockPanel { Margin = new Thickness(20.0, 0.0, 20.0, 3.0) };
		DockPanel.SetDock(_count, Dock.Right);
		foot.Children.Add(_count);
		foot.Children.Add(_hints);
		_foot = new Border { Height = FootTall, Child = foot };
		StackPanel all = new StackPanel();
		all.Children.Add(field);
		all.Children.Add(_line);
		all.Children.Add(_list);
		all.Children.Add(_foot);
		_all = new Grid();
		_all.Children.Add(all);
		Content = _all;
		SetKind(0);

		_box.TextChanged += delegate
		{
			_cue.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
			_moved = false;
			Refresh();
		};
		PreviewKeyDown += OnKey;
		_list.MouseWheel += (_, e) => Scroll(-Math.Sign(e.Delta) * 3);
		Deactivated += delegate
		{
			if (!_menu)
			{
				Leave();
			}
		};
		SourceInitialized += delegate
		{
			nint h = new WindowInteropHelper(this).Handle;
			Look.RoundWindow(h);
			SetWindowLongPtrW(h, -20, GetWindowLongPtrW(h, -20) | 0x80);   // (not among the windows of Alt+Tab)
			if (glass)
			{
				WindowGlass.Put(h, _pal.Dark);
			}
		};
	}

	private static ControlTemplate Plain()
	{
		FrameworkElementFactory host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
		host.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
		return new ControlTemplate(typeof(TextBox)) { VisualTree = host };
	}

	// ----- coming and going

	internal void Come(string? text)
	{
		_leaving = false;
		System.Drawing.Rectangle screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).Bounds;
		if (!IsVisible)
		{
			_box.Text = "";
			_mouse = new Point(-1.0, -1.0);
			SetKind(0);
			Fold(open: false);
			nint h = new WindowInteropHelper(this).EnsureHandle();
			double s = MonitorDpi.ScaleFor(screen);
			s = s <= 0.0 ? 1.0 : s;
			SetWindowPos(h, IntPtr.Zero, screen.Left + (int)((screen.Width - Wide * s) / 2.0), screen.Top + (int)(screen.Height * 0.2), 0, 0, 0x0015);   // (its size stays)
			_all.BeginAnimation(OpacityProperty, !Motion.Enabled ? null : new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(90.0)));
			Show();
		}
		WindowUtil.ForceForeground(this);
		_box.Focus();
		Keyboard.Focus(_box);
		if (text != null)
		{
			_box.Text = text;
		}
		_box.SelectAll();
		SystemSearchIndex.Ensure(synchronous: false, Dispatcher, delegate { if (IsVisible) { Refresh(); } });
	}

	internal void Leave()
	{
		if (_leaving || !IsVisible)
		{
			return;
		}
		_leaving = true;
		_stop.Cancel();
		Hide();
		_box.Text = "";
		_items.Clear();
		_icons.Forget();
		QuickSearch.Left();
	}

	internal void Say(string what)
	{
		_say = what;
		Foot();
	}

	internal void NamesCame()
	{
		if (IsVisible && _box.Text.Trim().Length > 1)
		{
			Refresh();
		}
	}

	private void SetKind(int kind)
	{
		_kind = kind;
		_kindText.Text = Kinds[kind];
	}

	private void NextKind(int by)
	{
		SetKind((_kind + by + Kinds.Length) % Kinds.Length);
		_moved = false;
		Refresh();
	}

	private void Fold(bool open)
	{
		double tall = open ? FieldTall + 1.0 + 8.0 + Rows * RowTall + FootTall : FieldTall;
		_line.Visibility = _list.Visibility = _foot.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
		if (Math.Abs(Height - tall) > 0.5)
		{
			Height = tall;
		}
	}

	// ----- finding

	private async void Refresh()
	{
		_stop.Cancel();
		CancellationTokenSource stop = _stop = new CancellationTokenSource();
		string text = _box.Text.Trim();
		if (text.Length == 0)
		{
			_items = new List<QuickItem>();
			_found = 0;
			Fold(open: false);
			return;
		}
		int kind = _kind;
		(List<QuickItem> before, List<QuickItem> after) = Quick(text);
		bool? folders = kind == 2 ? false : kind == 3 ? true : null;
		Task<FileNames.Found?> files = kind is 1 or 4 ? Task.FromResult<FileNames.Found?>(null) : Task.Run(() => QuickSearch.Find(text, folders, Most, stop.Token));
		Task<List<(SystemHit Hit, int Match)>> settings = kind is 0 or 4 && SystemSearchIndex.Current is SystemSearchIndex index
			? Task.Run(() => index.Rank(SearchQuery.Build(text, index.UiGreek)).OrderByDescending(h => h.Match + h.Hit.Prior).Take(kind == 4 ? 60 : 12).ToList())
			: Task.FromResult(new List<(SystemHit, int)>());
		// (both are there within a few ms: one picture with everything, not one after the other)
		Task all = Task.WhenAll(files, settings);
		await Task.WhenAny(all, Task.Delay(40));
		if (stop.IsCancellationRequested)
		{
			return;
		}
		if (!all.IsCompleted)
		{
			Put();
			try { await all; } catch { }
			if (stop.IsCancellationRequested)
			{
				return;
			}
		}
		Put();
		void Put()
		{
			(List<QuickItem> first, List<QuickItem> last) = (new List<QuickItem>(before), new List<QuickItem>(after));
			if (settings.IsCompletedSuccessfully)
			{
				Settings(settings.Result, kind, first, last);
			}
			Show(first, files.IsCompletedSuccessfully ? files.Result : null, last, text);
		}
	}

	// Those that fit well come before the files, the others after the first of them.
	private static void Settings(List<(SystemHit Hit, int Match)> found, int kind, List<QuickItem> before, List<QuickItem> after)
	{
		int left = kind == 4 ? 60 : 4;
		HashSet<string> had = new HashSet<string>(before.Concat(after).Select(i => i.Title), StringComparer.CurrentCultureIgnoreCase);
		foreach ((SystemHit hit, int match) in found)
		{
			if (left == 0)
			{
				break;
			}
			if (had.Add(hit.Name))
			{
				left--;
				(match >= SystemSearchIndex.PrefixFloor || kind == 4 ? before : after).Add(new QuickItem { Title = hit.Name, Detail = string.IsNullOrEmpty(hit.Detail) ? Where(hit) : Where(hit) + "  \u00B7  " + hit.Detail, Setting = hit, Glyph = hit.Group == SearchGroup.Programs ? "\uE756" : "\uE713" });
			}
		}
	}

	// What can be said at once: an answer and programs.
	private (List<QuickItem> Before, List<QuickItem> After) Quick(string text)
	{
		List<QuickItem> before = new List<QuickItem>(), after = new List<QuickItem>();
		if (_kind == 0 && Answer(text) is EntityCard card)
		{
			before.Add(new QuickItem { Title = card.Name, Detail = card.TypeLabel + "   (Enter copies it)", Glyph = "\uE8EF", Do = () => { try { Clipboard.SetText(card.Name); } catch (ExternalException) { } } });
		}
		if (_kind is 0 or 1 && QuickSearch.Apps != null)
		{
			foreach (AppEntry a in QuickSearch.Apps(text, _kind == 1 ? 40 : 6))
			{
				(SearchScore.Name(a.Name, text.ToLowerInvariant()) >= SearchScore.WordStart || _kind == 1 ? before : after).Add(new QuickItem { Title = a.Name, Detail = "Application", App = a });
			}
		}
		return (before, after);
	}

	private static string Where(SystemHit h) => h.Group switch { SearchGroup.Programs => "Tool", SearchGroup.ControlPanel => "Control Panel", _ => "Settings" };

	private static EntityCard? Answer(string text)
	{
		try { return CalcEngine.TryBuild(text) ?? (text.Contains(' ') ? UnitConvert.TryBuild(text) ?? BaseEngine.TryBuild(text) ?? (text.StartsWith("day", StringComparison.OrdinalIgnoreCase) ? DateEngine.TryBuild(text) : null) : null); }
		catch { return null; }
	}

	private void Show(List<QuickItem> before, FileNames.Found? files, List<QuickItem> after, string text)
	{
		QuickItem? held = _moved && _at < _items.Count ? _items[_at] : null;
		List<QuickItem> list = new List<QuickItem>(before);
		List<QuickItem> named = files == null ? new List<QuickItem>() : files.Hits.Select(h => new QuickItem { Title = h.Name, Detail = System.IO.Path.GetDirectoryName(h.Path) ?? h.Path, Path = h.Path, Folder = h.Folder }).ToList();
		list.AddRange(named.Take(3));
		list.AddRange(after);
		list.AddRange(named.Skip(3));
		if (_kind is 0 or 2 or 3 && (QuickSearch.NoNames || !SettingsStore.FastSnapshot.SearchFileNames))
		{
			list.Add(new QuickItem { Title = "Look for files named \u201C" + text + "\u201D", Detail = "Windows Search", Glyph = "\uE8B7", Do = () => CharmListPane.Launch("search-ms:query=" + Uri.EscapeDataString(text)) });
		}
		if (_kind == 0)
		{
			list.Add(new QuickItem { Title = "Search the web for \u201C" + text + "\u201D", Detail = SettingsStore.FastSnapshot.PlaceSearchEngine, Glyph = "\uE774", Do = () => WebOpen.Url(PlaceSearchService.BuildWebSearchUrl(text, SettingsStore.FastSnapshot.PlaceSearchEngine)) });
		}
		_found = (files?.Count ?? 0) + before.Count + after.Count;
		_items = list;
		_top = 0;
		_at = 0;
		if (held != null)
		{
			int again = list.FindIndex(i => i.Title == held.Title && i.Path == held.Path);
			_at = Math.Max(0, again);
			_top = Math.Clamp(_at - Rows + 1, 0, Math.Max(0, list.Count - Rows));
		}
		Fold(open: true);
		Draw();
		Foot();
	}

	private void Foot()
	{
		bool reading = _say.Length > 0;
		_hints.Text = reading ? _say : "\u2191\u2193 select    \u21B5 open    Ctrl+\u21B5 folder    Right-click menu    Esc close";
		_count.Text = _items.Count == 0 ? "" : _found == 1 ? "1 result" : _found.ToString("N0") + " results";
	}

	private void Draw()
	{
		for (int i = 0; i < Rows; i++)
		{
			int k = _top + i;
			_rows[i].Put(k < _items.Count ? _items[k] : null, k == _at);
		}
		if (_items.Count > Rows)
		{
			double whole = Rows * RowTall - 8.0, tall = Math.Max(24.0, whole * Rows / _items.Count);
			_thumb.Height = tall;
			Canvas.SetTop(_thumb, 4.0 + (whole - tall) * _top / (_items.Count - Rows));
			_thumb.Visibility = Visibility.Visible;
		}
		else
		{
			_thumb.Visibility = Visibility.Collapsed;
		}
	}

	private void Scroll(int by)
	{
		int top = Math.Clamp(_top + by, 0, Math.Max(0, _items.Count - Rows));
		if (top != _top)
		{
			_top = top;
			_at = Math.Clamp(_at, _top, _top + Rows - 1);
			_moved = true;
			Draw();
		}
	}

	private void Go(int to)
	{
		if (_items.Count == 0)
		{
			return;
		}
		_at = Math.Clamp(to, 0, _items.Count - 1);
		_top = Math.Clamp(_top, Math.Max(0, _at - Rows + 1), _at);
		_moved = true;
		Draw();
	}

	// ----- keys

	private void OnKey(object sender, KeyEventArgs e)
	{
		ModifierKeys with = Keyboard.Modifiers;
		QuickItem? item = _at < _items.Count ? _items[_at] : null;
		switch (e.Key == Key.System ? e.SystemKey : e.Key)
		{
			case Key.Escape: Leave(); break;
			case Key.Down: Go(_at + 1 >= _items.Count ? 0 : _at + 1); break;
			case Key.Up: Go(_at == 0 ? _items.Count - 1 : _at - 1); break;
			case Key.PageDown: Go(_at + Rows - 1); break;
			case Key.PageUp: Go(_at - Rows + 1); break;
			case Key.Tab: NextKind(with == ModifierKeys.Shift ? -1 : 1); break;
			case Key.Enter when item != null: Open(item, with); break;
			case Key.Apps when item != null: Menu(item, _rows[_at - _top], keyboard: true); break;
			case Key.F10 when with == ModifierKeys.Shift && item != null: Menu(item, _rows[_at - _top], keyboard: true); break;
			case Key.C when with == ModifierKeys.Control && _box.SelectionLength == 0 && item?.Path != null: FileShell.CopyPath(item.Path, quoted: false); break;
			default: return;
		}
		e.Handled = true;
	}

	private static string? FileOf(QuickItem i) => i.Path ?? (i.App?.LaunchPath is string p && System.IO.Path.IsPathRooted(p) ? p : null);

	private void Open(QuickItem i, ModifierKeys with)
	{
		Leave();
		try
		{
			string? file = FileOf(i);
			if ((with & ModifierKeys.Control) != 0 && (with & ModifierKeys.Shift) == 0 && file != null)
			{
				FileShell.RevealInExplorer(file);
			}
			else if ((with & ModifierKeys.Shift) != 0 && (with & ModifierKeys.Control) != 0 && file != null && !i.Folder)
			{
				FileShell.RunAsAdmin(file);
			}
			else if (i.App != null)
			{
				QuickSearch.Launch?.Invoke(i.App);
			}
			else if (i.Setting != null)
			{
				SettingsLink.Run(i.Setting, i.Setting.CanElevate && i.Setting.Elevate);
			}
			else if (i.Path != null)
			{
				FileShell.Open(i.Path);
			}
			else
			{
				i.Do?.Invoke();
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Quick Search: " + ex.Message);
		}
	}

	private void Menu(QuickItem i, FrameworkElement at, bool keyboard)
	{
		if (FileOf(i) is not string file)
		{
			return;
		}
		ContextMenu menu = FileContextMenu.Build(file, i.Folder, i.App != null ? () => Open(i, ModifierKeys.None) : null);
		menu.PlacementTarget = at;
		menu.Placement = keyboard ? PlacementMode.Bottom : PlacementMode.MousePoint;
		RoutedEventHandler? shut = null;
		shut = delegate
		{
			menu.Closed -= shut;
			_menu = false;
			Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
			{
				if (!IsActive)
				{
					Leave();   // what was chosen there has opened something
				}
			}));
		};
		menu.Closed += shut;
		_menu = true;
		menu.IsOpen = true;
	}

	// ----- a line of the list; the eight of them are used again and again

	private sealed class Row : Border
	{
		private readonly QuickSearchWindow _of;

		private readonly Border _mark = new Border { Width = 3.0, Height = 18.0, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };

		private readonly Image _icon = new Image { Width = 28.0, Height = 28.0, Stretch = Stretch.Uniform };

		private readonly TextBlock _sign = new TextBlock { FontFamily = Signs, FontSize = 19.0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

		private readonly TextBlock _title = new TextBlock { FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };

		private readonly TextBlock _detail = new TextBlock { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis };

		private QuickItem? _item;

		private Point? _down;

		internal Row(QuickSearchWindow of)
		{
			_of = of;
			CornerRadius = Look.RowRadius;
			Background = Brushes.Transparent;
			Cursor = Cursors.Hand;
			RenderOptions.SetBitmapScalingMode(_icon, BitmapScalingMode.HighQuality);
			_mark.Background = of._accent;
			_title.Foreground = of._pal.Ink;
			_detail.Foreground = of._pal.Ink2;
			_sign.Foreground = of._pal.Ink2;
			Grid g = new Grid();
			g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54.0) });
			g.ColumnDefinitions.Add(new ColumnDefinition());
			StackPanel words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0.0, 0.0, 14.0, 1.0) };
			words.Children.Add(_title);
			words.Children.Add(_detail);
			Grid.SetColumn(words, 1);
			g.Children.Add(_mark);
			g.Children.Add(_icon);
			g.Children.Add(_sign);
			g.Children.Add(words);
			Child = g;
			MouseMove += OnMove;
			MouseLeftButtonDown += (_, e) => { _down = e.GetPosition(this); CaptureMouse(); };
			MouseLeftButtonUp += (_, e) =>
			{
				bool here = _down != null && IsMouseOver;
				_down = null;
				ReleaseMouseCapture();
				if (here && _item != null)
				{
					_of.Open(_item, Keyboard.Modifiers);
				}
			};
			MouseRightButtonUp += delegate { if (_item != null) { _of.Menu(_item, this, keyboard: false); } };
		}

		private void OnMove(object sender, MouseEventArgs e)
		{
			Point p = e.GetPosition(_of);
			if (_down is Point from && e.LeftButton == MouseButtonState.Pressed)
			{
				Vector far = e.GetPosition(this) - from;
				if (_item?.Path is string path && (Math.Abs(far.X) > 6.0 || Math.Abs(far.Y) > 6.0))
				{
					_down = null;
					ReleaseMouseCapture();
					_of._menu = true;   // (it stays while something is dragged out of it)
					try { DragDrop.DoDragDrop(this, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy | DragDropEffects.Link); }
					finally { _of._menu = false; }
					_of.Leave();
				}
				return;
			}
			if (p == _of._mouse)
			{
				return;   // the list moved under it, not the mouse
			}
			bool first = _of._mouse.X < 0.0;
			_of._mouse = p;
			int me = Array.IndexOf(_of._rows, this) + _of._top;
			if (!first && me != _of._at && me < _of._items.Count)
			{
				_of._at = me;
				_of._moved = true;
				_of.Draw();
			}
		}

		internal void Put(QuickItem? i, bool on)
		{
			Visibility = i == null ? Visibility.Collapsed : Visibility.Visible;
			Background = on ? _of._pal.RowHover : Brushes.Transparent;
			_mark.Visibility = on ? Visibility.Visible : Visibility.Hidden;
			if (ReferenceEquals(i, _item))
			{
				return;
			}
			_item = i;
			System.Windows.Data.BindingOperations.ClearBinding(_icon, Image.SourceProperty);
			_icon.Source = null;
			_sign.Text = "";
			if (i == null)
			{
				return;
			}
			_title.Text = i.Title;
			_detail.Text = i.Detail;
			AutomationProperties.SetName(this, i.Title + ", " + i.Detail);
			if (i.App != null)
			{
				SearchPane.BindAppIcon(_icon, i.App, 28.0);
			}
			else if (i.Path != null)
			{
				_of._icons.Get(i.Path, i.Folder, picture =>
				{
					if (ReferenceEquals(_item, i))
					{
						_icon.Source = picture;
					}
				});
			}
			else
			{
				_sign.Text = i.Glyph;
			}
		}
	}

	// ----- icons: one for each kind of file, the own one of programs and links, and the small picture Windows already has of a
	// picture. They are fetched one after the other on a thread of the pool and forgotten with the window.

	private sealed class Icons
	{
		private readonly Dispatcher _ui;

		private readonly Dictionary<string, ImageSource?> _had = new Dictionary<string, ImageSource?>(StringComparer.OrdinalIgnoreCase);

		private readonly Stack<(string Key, string Path, bool Folder, Action<ImageSource?> To)> _asked = new Stack<(string, string, bool, Action<ImageSource?>)>();

		private bool _busy;

		private static readonly HashSet<string> Own = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".exe", ".lnk", ".ico", ".url", ".appref-ms", ".msc", ".scr", ".cpl" };

		private static readonly HashSet<string> Pictured = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp", ".tif", ".tiff", ".heic", ".mp4", ".mov", ".mkv", ".avi", ".webm", ".psd", ".pdf", ".svg" };

		internal Icons(Dispatcher ui) => _ui = ui;

		internal void Forget()
		{
			lock (_asked)
			{
				_asked.Clear();
			}
			_had.Clear();
		}

		internal void Get(string path, bool folder, Action<ImageSource?> to)
		{
			string ext = folder ? "<dir>" : System.IO.Path.GetExtension(path);
			bool own = !folder && (Own.Contains(ext) || Pictured.Contains(ext));
			string key = own ? path : ext;
			if (_had.TryGetValue(key, out ImageSource? had))
			{
				to(had);
				return;
			}
			if (own && _had.TryGetValue(ext, out ImageSource? plain))
			{
				to(plain);
			}
			lock (_asked)
			{
				_asked.Push((key, path, folder, to));   // (what is asked for last is what is seen now)
				if (_busy)
				{
					return;
				}
				_busy = true;
			}
			Task.Run(Work);
		}

		private void Work()
		{
			while (true)
			{
				(string Key, string Path, bool Folder, Action<ImageSource?> To) a;
				lock (_asked)
				{
					if (!_asked.TryPop(out a))
					{
						_busy = false;
						return;
					}
				}
				ImageSource? picture = null;
				try { picture = Load(a.Path, a.Folder); }
				catch (Exception ex) { Logger.Log("Quick Search icon: " + ex.Message); }
				_ui.BeginInvoke(DispatcherPriority.Render, (Action)(() =>
				{
					if (_had.Count > 400)
					{
						_had.Clear();
					}
					_had[a.Key] = picture;
					a.To(picture);
				}));
			}
		}

		private static ImageSource? Load(string path, bool folder)
		{
			string ext = System.IO.Path.GetExtension(path);
			if (!folder && Own.Contains(ext) && File.Exists(path) && (AppIconOverrides.ForRow(path, System.IO.Path.GetFileNameWithoutExtension(path), 32) ?? AppInventory.LoadIcon(path, 32)) is ImageSource own)
			{
				return own;
			}
			if (!folder && Pictured.Contains(ext) && AppInventory.KeptThumbnail(path, 32) is ImageSource small)
			{
				return small;
			}
			ShellInfo info = default;
			// the icon of the kind, 32 pixels: SHGFI_ICON | SHGFI_USEFILEATTRIBUTES
			SHGetFileInfoW(folder ? "folder" : "file" + ext, folder ? 0x10u : 0x80u, ref info, (uint)Marshal.SizeOf<ShellInfo>(), 0x110u);
			if (info.Icon == IntPtr.Zero)
			{
				return null;
			}
			try
			{
				BitmapSource b = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
				b.Freeze();
				return b;
			}
			finally
			{
				DestroyIcon(info.Icon);
			}
		}

		[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
		private struct ShellInfo
		{
			public nint Icon;
			public int Index;
			public uint Attributes;
			[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
			[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Kind;
		}

		[DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern nint SHGetFileInfoW(string path, uint attributes, ref ShellInfo info, uint size, uint flags);
		[DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
	}

	// ----- for the tests

	internal void QaType(string text, int kind = 0, int at = 0)
	{
		SetKind(kind);
		if (_box.Text == text)
		{
			Refresh();
		}
		_box.Text = text;
		_at = Math.Min(at, Math.Max(0, _items.Count - 1));
		Draw();
	}

	internal IReadOnlyList<QuickItem> QaItems => _items;

	internal FrameworkElement QaView => _all;

	[DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
	[DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint window, int index);
	[DllImport("user32.dll")] private static extern nint SetWindowLongPtrW(nint window, int index, nint value);
}
