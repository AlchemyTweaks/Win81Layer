#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// What one sees of the player. A film fills everything below the bar; its controls and its list are windows of glass that float over
// it, for the film is a window by itself and nothing of WPF's can lie above it in this one. Music has the picture of its album.
internal sealed partial class PlayWindow
{
	private const double Inset = 12.0, ListMost = 280.0, BarMost = 760.0, FullFoot = 36.0;

	private enum Sight { Nothing, Trouble, Film, Song }

	private Sight _sight;

	private Grid _filmAt = null!;

	private PlaySurface? _surface;

	private PlayBar? _bar, _overBar;

	private PlaySong? _song;

	private PhotosGround? _ground;

	private PhotosGlass _glass = null!, _black = null!;

	private Border? _barAt, _troubleCard, _emptyCard, _overCard, _waits;

	private TextBlock? _troubleText;

	private bool _dressed;

	private Point _lastMove;

	// What is for a window that floats: a capsule on a Mac, a pane in Windows 11. The other two have a bar from edge to edge.
	private bool Floats => Kind is StyleKind.Mac or StyleKind.Windows11;

	// with the edge of its pane
	private double BarHigh => PlayBar.HighOf(Kind) + (Floats || Kind == StyleKind.Windows7 ? 2.0 : 0.0);

	// Over the film lie the controls of all but Windows 7, whose player keeps them below it; in full screen those of all.
	private bool Over_ => _sight == Sight.Film && (Kind != StyleKind.Windows7 || _full.On);

	private IEnumerable<PlayBar> Both => new[] { _bar, _overBar }.OfType<PlayBar>();

	protected override void Fill()
	{
		if (_surface != null)
		{
			Loose(_surface);
		}
		ListOff();
		OverOff();
		_bar?.Off();
		(_glass, _black) = (new PhotosGlass(L), new PhotosGlass(L, dark: true));
		FilesButton open = Act(0xE8E5, "", "Open files (Ctrl O)", Choose), list = Act(0xEA37, "", "List (L)", List, null, () => _listed), small = Act(0xE8A7, "", "Small window on top (T)", Small, () => _engine is { Ready: true } && !_full.On, () => _small), more = ActMenu(0xE712, "", "More", More);
		if (Kind is StyleKind.Windows81 or StyleKind.Windows7)
		{
			Lead.Children.Add(open);
			Tools.Children.Add(list);
			Tools.Children.Add(small);
			Tools.Children.Add(more);
		}
		else
		{
			Tools.Children.Add(Group(open, list, small, more));
		}
		Host.RowDefinitions.Add(new RowDefinition());
		Host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

		_filmAt = new Grid { Background = Brushes.Transparent, ClipToBounds = true };
		_filmAt.Children.Add(_song = new PlaySong(L) { Visibility = Visibility.Collapsed });
		_filmAt.Children.Add(_emptyCard = Card(0xE8D6, "Play something", "Drop films or music here", 0, "Open files", "Open files (Ctrl O)", Choose, stands: true, out _));
		_filmAt.Children.Add(_troubleCard = Card(0xE8B2, "This cannot be played", "", 0xE7AC, "Open with another program", "Open with another program", OpenWith, stands: false, out _troubleText));
		double soft = Kind switch { StyleKind.Mac => 16.0, StyleKind.Windows11 => 8.0, StyleKind.Windows7 => 4.0, _ => 0.0 };
		_filmAt.Children.Add(_waits = new Border { BorderBrush = L.Accent, BorderThickness = new Thickness(2.0), CornerRadius = new CornerRadius(soft), Margin = new Thickness(Inset, Mac ? 2.0 : Inset, Inset, Inset), IsHitTestVisible = false, Visibility = Visibility.Collapsed });
		_filmAt.SizeChanged += delegate
		{
			Room(moves: false);
			Lie();
			_size.Stop();
			_size.Start();
		};
		_filmAt.MouseLeftButtonDown += (_, e) =>
		{
			_click.Stop();
			if (_rows is { Held: true } r)
			{
				r.Held = false;
			}
			if (_engine is not { Ready: true, Video: true })
			{
				return;
			}
			if (e.ClickCount == 2)
			{
				Full();
			}
			else if (e.ClickCount == 1)
			{
				_click.Start();   // (the second click of two takes it back)
			}
		};
		_filmAt.MouseWheel += (_, e) =>
		{
			e.Handled = true;
			SetVolume((_mute ? 0.0 : _volume) + (e.Delta > 0 ? 0.05 : -0.05));
			Wake();
		};
		_filmAt.MouseMove += (_, e) =>
		{
			Point p = e.GetPosition(_filmAt);
			if (p != _lastMove)
			{
				_lastMove = p;
				Wake();
			}
		};
		_filmAt.MouseRightButtonUp += (_, e) =>
		{
			e.Handled = true;
			ContextMenu m = More();
			m.PlacementTarget = _filmAt;
			m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
			m.Closed += delegate { Wake(); };
			m.IsOpen = true;
		};
		Host.Children.Add(_filmAt);

		_bar = new PlayBar(_glass, this, over: false, Rates.Select(Times_).ToArray());
		if (Floats)
		{
			_barAt = _glass.Pane(_bar, new Thickness(8.0, 0.0, 8.0, 0.0), 27.0);
			(_barAt.VerticalAlignment, _barAt.MaxWidth) = (VerticalAlignment.Bottom, BarMost);
		}
		else
		{
			_bar.Margin = new Thickness(Kind == StyleKind.Windows7 ? 4.0 : 8.0, 0.0, Kind == StyleKind.Windows7 ? 4.0 : 8.0, 0.0);
			_barAt = new Border { Child = _bar, BorderBrush = Kind == StyleKind.Windows7 ? L.FieldEdge : L.Line, BorderThickness = new Thickness(0.0, 1.0, 0.0, 0.0), Background = L.Glass && Kind == StyleKind.Windows7 ? _glass.Body : L.Bar };
			Grid.SetRow(_barAt, 1);
		}
		Host.Children.Add(_barAt);
		_ground = new PhotosGround(L.Dark, flat: Kind == StyleKind.Windows81, L.Pal.HighContrast || L.Pal.Rest ? 0.0 : (L.Dark ? 0.86 : 0.80) * (Kind == StyleKind.Windows7 ? 0.85 : 1.0));
		if (_surface != null)
		{
			_filmAt.Children.Insert(0, _surface);
		}
		_dressed = true;
		Named();
		Shows();
		Music();
		Tick();
	}

	protected override void OnContentChanged(object oldContent, object newContent)
	{
		base.OnContentChanged(oldContent, newContent);
		if (newContent is not Grid all || !_dressed)
		{
			return;
		}
		if (!Mac)
		{
			// the ground is that of the bar, or glass: one quiet area around the film or the picture of the album
			Brush ground = !L.Glass ? L.Kind == StyleKind.Windows7 ? L.Page : L.Bar : L.Kind == StyleKind.Windows11 ? L.Side : WindowGlass.Tint(L.Dark ? Color.FromRgb(0x24, 0x2C, 0x36) : Color.FromRgb(0xC4, 0xD8, 0xEE), L.Ink);
			foreach (Border b in all.Children.OfType<Border>())
			{
				if (Grid.GetRow(b) == 2 && b.Child == null && ReferenceEquals(b.Background, L.Page))
				{
					b.Background = ground;
				}
			}
		}
		if (_ground is { Parent: null } g)
		{
			// the colours of the album lie behind everything, on a Mac up to the upper edge
			int at = 0;
			while (at < all.Children.Count && !ReferenceEquals(all.Children[at], Host) && all.Children[at] is not Grid)
			{
				at++;
			}
			Grid.SetRow(g, Mac ? 0 : 2);
			Grid.SetRowSpan(g, Mac ? 4 : 1);
			Grid.SetColumnSpan(g, 2);
			all.Children.Insert(at, g);
		}
		_full.Cover(null, Host);   // (only when it fills the screen just now)
		if (IsVisible && _sight == Sight.Film)
		{
			Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)delegate
			{
				if (!IsOver)
				{
					Fitted(moves: false);   // (the film has its place only now)
					Wake();
					Words();
				}
			});
		}
	}

	// A tile with a sign, what it is about in large letters, a line below it and something to do.
	private Border Card(int sign, string title, string text, int actSign, string word, string name, Action act, bool stands, out TextBlock words)
	{
		TextBlock head = Text(title, 20.0, L.Ink, strong: true);
		head.TextAlignment = TextAlignment.Center;
		head.Margin = new Thickness(0.0, 18.0, 0.0, 0.0);
		words = Text(text, 14.0, L.Ink2);
		(words.TextWrapping, words.TextTrimming, words.TextAlignment, words.MaxWidth, words.LineHeight, words.Margin) = (TextWrapping.Wrap, TextTrimming.None, TextAlignment.Center, 380.0, 20.0, new Thickness(0.0, 5.0, 0.0, 0.0));
		FrameworkElement b;
		if (stands)
		{
			bool light = L.Accent is SolidColorBrush { Color: var c } && 0.3 * c.R + 0.59 * c.G + 0.11 * c.B > 150.0;
			b = new PhotosKey(_glass, 0, word, name, act, 34.0) { Fill = L.Accent, FillInk = light ? PhotosGlass.Solid(Color.FromRgb(0x1E, 0x1C, 0x1A)) : Brushes.White, MinWidth = 116.0 };
		}
		else
		{
			b = new FilesButton(L, actSign, word, name, act) { On = true };
		}
		(b.HorizontalAlignment, b.Margin) = (HorizontalAlignment.Center, new Thickness(0.0, 18.0, 0.0, 0.0));
		double round = Kind switch { StyleKind.Mac => 24.0, StyleKind.Windows11 => 12.0, StyleKind.Windows7 => 6.0, _ => 0.0 };
		Border tile = new Border { Width = 88.0, Height = 88.0, CornerRadius = new CornerRadius(round), Background = L.SidePicked, HorizontalAlignment = HorizontalAlignment.Center, Child = new TextBlock { Text = char.ConvertFromUtf32(sign), FontFamily = PcSettingsWindow.Glyphs, FontSize = 38.0, Foreground = L.Ink2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
		StackPanel all = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24.0, 8.0, 24.0, Mac ? 32.0 : 20.0) };   // (the middle one sees is a little higher)
		all.Children.Add(tile);
		all.Children.Add(head);
		all.Children.Add(words);
		all.Children.Add(b);
		Border card = new Border { Child = all, Visibility = Visibility.Collapsed };
		card.SizeChanged += delegate { tile.Visibility = card.ActualHeight < 250.0 ? Visibility.Collapsed : Visibility.Visible; };
		return card;
	}

	// A file is held over the window.
	internal void Waits(bool on)
	{
		if (_waits != null && (_waits.Visibility == Visibility.Visible) != on)
		{
			_waits.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
		}
	}

	private void Music()
	{
		if (_song == null || _facts == null)
		{
			return;   // (what was there stays until something is known of the next one)
		}
		_song.Takes(_facts.Shown, Name, _facts.Artist, _facts.Album);
		_ground?.Takes(_sight == Sight.Song ? _facts.Tones : null);
	}

	private new string Name => _facts is { Title.Length: > 0 } f && !PlayFacts.Films.Contains(Path.GetExtension(_path)) ? f.Title : Path.GetFileNameWithoutExtension(_path);

	private void Named()
	{
		Title = _path.Length > 0 ? Name : "Player";
		if (_dressed)
		{
			Heading.Text = Title;
		}
	}

	private void Told()
	{
		if (_engine is { Ready: true } e && _facts is { } f)
		{
			e.Names(Name, f.Artist, f.Album, f.Picture);
		}
	}

	// One of: nothing yet, a word of trouble, a film, music.
	private void Shows()
	{
		if (!_dressed)
		{
			return;
		}
		bool ready = _engine is { Ready: true };
		_sight = _trouble.Length > 0 ? Sight.Trouble : _path.Length == 0 ? Sight.Nothing : (ready ? _engine!.Video : PlayFacts.Films.Contains(Path.GetExtension(_path))) ? Sight.Film : Sight.Song;
		bool film = _sight == Sight.Film;
		if (film && _surface == null)
		{
			_surface = new PlaySurface();
			_surface.Loaded += delegate { Pictured(); };
			_filmAt.Children.Insert(0, _surface);
		}
		if (_surface != null)
		{
			_surface.Visibility = film ? Visibility.Visible : Visibility.Collapsed;
		}
		_filmAt.Background = film ? Brushes.Black : Brushes.Transparent;
		_song!.Visibility = _sight == Sight.Song ? Visibility.Visible : Visibility.Collapsed;
		_emptyCard!.Visibility = _sight == Sight.Nothing ? Visibility.Visible : Visibility.Collapsed;
		_troubleCard!.Visibility = _sight == Sight.Trouble ? Visibility.Visible : Visibility.Collapsed;
		_troubleText!.Text = _trouble;
		if (_sight != Sight.Song)
		{
			_ground?.Takes(null);
		}
		if (film)
		{
			Pictured();
		}
		else if (_full.On && (_sight == Sight.Trouble || _sight == Sight.Song && ready))
		{
			Full();
		}
		Fitted(moves: false);
		Bars();
	}

	// Which of the controls and lists there are just now, and where they stand.
	private void Fitted(bool moves)
	{
		if (!_dressed)
		{
			return;
		}
		bool bar = _sight == Sight.Song || _sight == Sight.Trouble && _all.Count > 1 || _sight == Sight.Film && !Over_ && !_full.On;
		_barAt!.Visibility = bar ? Visibility.Visible : Visibility.Collapsed;
		if (!Over_)
		{
			OverOff();
		}
		ListIs(moves);
		Room(moves);
		if (_words is { IsVisible: true })
		{
			Words();
		}
	}

	private void Pictured()
	{
		if (_surface is { Window: not 0 } s && _engine is { } e && !IsOver)
		{
			try
			{
				s.Show(e.Player);
				Fits();
			}
			catch (Exception ex)
			{
				Logger.Log("Player: the picture: " + ex.Message);
				Note("The film cannot be shown in this window: " + ex.Message);
			}
		}
	}

	private void Fits()
	{
		if (_surface != null && _engine is { Ready: true, Video: true } e)
		{
			_surface.Sized(e.Player, VisualTreeHelper.GetDpi(this).DpiScaleX, e.W, e.H);
		}
	}

	private void Trouble(string why)
	{
		(_trouble, _ended) = (why, false);
		Times(TimeSpan.Zero, TimeSpan.Zero);
		Ticks();
		Said("");
		Shows();
		Marks();
		QaCame?.Invoke("trouble");
	}

	// ----- what the bars say

	internal void Ticked() => Tick();

	internal void Woken() => Wake();

	private void Times(TimeSpan now, TimeSpan all)
	{
		foreach (PlayBar b in Both)
		{
			if (!b.IsVisible)
			{
				continue;
			}
			string n = PlayFacts.Time(now), w = PlayFacts.Time(all);
			if (b.Now.Text != n)
			{
				b.Now.Text = n;
			}
			if (b.Whole.Text != w)
			{
				b.Whole.Text = w;
			}
			b.Time.At = all > TimeSpan.Zero ? now / all : 0.0;
		}
	}

	private void Bars()
	{
		bool ready = _engine is { Ready: true }, plays = _engine is { Plays: true } || _dragged && _resume;   // (it goes on when the knob is let go)
		string loud = (_mute ? 0.0 : Math.Round(_volume * 100.0)).ToString("0", CultureInfo.CurrentCulture) + "%";
		foreach (PlayBar b in Both)
		{
			b.Runs(plays);
			b.Play.Named(plays ? "Pause (Space)" : "Play (Space)");
			b.Play.IsEnabled = ready || _path.Length == 0;
			b.Time.IsEnabled = ready && _engine!.Duration > TimeSpan.Zero;
			b.Back.IsEnabled = ready || _all.Count > 1;
			b.On.IsEnabled = _all.Count > 1;
			b.Speed.Shows(0, Times_(_rate));
			b.Speed.On = _rate != 1.0;
			if (Array.FindIndex(Rates, r => Math.Abs(r - _rate) < 0.01) is int i && i != b.Rates.Now)
			{
				b.Rates.Now = i;
			}
			b.Full.IsEnabled = ready && _engine!.Video;
			b.Loud.Shows(_mute || _volume == 0.0 ? 0xE74F : _volume < 0.34 ? 0xE993 : _volume < 0.67 ? 0xE994 : 0xE767, "");
			b.Loud.Named(_mute ? "Sound on (M)" : "Sound off (M)");
			b.Volume.At = _mute ? 0.0 : _volume;
			b.Percent.Text = loud;
		}
		_song?.Plays(plays || !ready);
		if (_list is { } l)
		{
			l.Rows.Plays(plays);
			l.Shuffle.On = _shuffle;
			l.Repeat.On = _repeat.Length > 0;
			l.Repeat.Shows(_repeat == "one" ? 0xE8ED : 0xE8EE, "");
			l.Repeat.Named(_repeat switch { "all" => "Repeats the list (R)", "one" => "Repeats this one (R)", _ => "Repeat (R)" });
		}
	}

	private void Repeats() => SetRepeat(_repeat switch { "" => "all", "all" => "one", _ => "" });

	// A word, perhaps with something to do about it, that does not take the keyboard away. In a window of its own, for the film
	// would hide anything that WPF draws in this one.
	private void Note(string text, string word = "", Action? act = null)
	{
		NoteOff();
		if (!IsVisible || WindowState == WindowState.Minimized)
		{
			return;
		}
		PhotosGlass g = _sight == Sight.Film ? _black : _glass;
		DockPanel d = new DockPanel();
		if (act != null)
		{
			PhotosKey b = new PhotosKey(g, 0, word, word, delegate
			{
				NoteOff();
				act();
			}, 28.0) { On = true, Margin = new Thickness(14.0, 0.0, 0.0, 0.0) };
			DockPanel.SetDock(b, Dock.Right);
			d.Children.Add(b);
		}
		TextBlock t = Text(text, 13.0, g.Ink);
		(t.TextWrapping, t.TextTrimming) = (TextWrapping.Wrap, TextTrimming.None);
		d.Children.Add(t);
		bool bar = Over_ || Floats && _barAt is { Visibility: Visibility.Visible };
		Border card = g.Pane(d, new Thickness(18.0, 5.0, act != null ? 6.0 : 18.0, 5.0), 20.0);
		(card.HorizontalAlignment, card.MaxWidth, card.MinHeight, card.Margin) = (HorizontalAlignment.Center, 560.0, 38.0, new Thickness(16.0, 4.0, 16.0 + (_take.Target > 0.0 ? _take.Target : 0.0), Inset + (bar ? BarHigh + (_full.On ? FullFoot : Inset) : 0.0)));
		_note = new PlayOver(this, FilmAt, new Grid { Children = { card } }, through: false, foot: true) { Topmost = Topmost };
		_note.Lie();
		_note.Show();
		new PhotosRise(card, 0.0, 10.0).Go(true);
		_noteOff ??= Later(7000.0, NoteOff);
		_noteOff.Stop();
		_noteOff.Start();
	}

	private PlayOver? _note;

	private DispatcherTimer? _noteOff;

	private void NoteOff()
	{
		_noteOff?.Stop();
		_note?.Close();
		_note = null;
	}

	internal PlayOver? QaNoted => _note;

	// ----- the list: a pane that slides in from the side. Over a film it is a window of its own.

	private sealed class ListPane
	{
		internal PlayRows Rows = null!;
		internal Border Pane = null!;
		internal PlayOver? Over;
		internal PhotosRise Rise = null!;
		internal PhotosKey Shuffle = null!, Repeat = null!;
		internal TextBlock Count = null!;
	}

	private ListPane? _list;

	private PlayRows? _rows => _list is { Rise.There: true } l ? l.Rows : null;

	private double ListEdge(bool over) => Kind == StyleKind.Windows81 || Kind == StyleKind.Windows7 && !over ? 0.0 : Inset;

	private double ListWide(bool over) => Math.Min(ListMost, Math.Max(120.0, _filmAt.ActualWidth - 2.0 * ListEdge(over)));

	// The controls do not fit beside the list: it ends above them.
	private bool Tight(bool over) => _filmAt.ActualWidth - ListWide(over) - 3.0 * ListEdge(over) < 380.0;

	private void ListIs(bool moves)
	{
		bool over = _sight == Sight.Film, want = _listed && !_small && !_full.On && _sight != Sight.Nothing && IsLoaded_;
		if (_list != null && _list.Over != null != over)
		{
			ListOff();
		}
		if (want && _list == null)
		{
			_list = ListMade(over);
			if (moves)
			{
				_list.Rise.Go(true);
			}
		}
		else if (_list != null && want != _list.Rise.There)
		{
			ListPane l = _list;
			if (moves || want)
			{
				l.Rise.Go(want, delegate
				{
					if (ReferenceEquals(_list, l))
					{
						ListOff();
					}
				});
			}
			else
			{
				ListOff();
			}
		}
	}

	// (a window over the film needs this one to be there)
	private bool IsLoaded_ => _sight != Sight.Film || IsVisible && !FilmAt().IsEmpty;

	private ListPane ListMade(bool over)
	{
		PhotosGlass g = over ? _black : _glass;
		double edge = ListEdge(over), wide = ListWide(over);
		ListPane l = new ListPane();
		l.Rows = new PlayRows(g, i =>
		{
			if (i == _at && _engine is { Ready: true })
			{
				PlayPause();
			}
			else
			{
				Start(i, play: true);
			}
		}, Out_);
		TextBlock name = PlayBar.Figures(g, 15.0, g.Ink);
		(name.Text, name.FontWeight) = ("List", FontWeights.SemiBold);
		l.Count = PlayBar.Figures(g, 12.5, g.Ink2);
		l.Count.Margin = new Thickness(8.0, 2.0, 0.0, 0.0);
		l.Shuffle = new PhotosKey(g, 0xE8B1, "", "Shuffle (S)", () => SetShuffle(!_shuffle), 30.0) { Size = 14.0, Margin = new Thickness(0.0, 0.0, 2.0, 0.0) };
		l.Repeat = new PhotosKey(g, 0xE8EE, "", "Repeat (R)", Repeats, 30.0) { Size = 14.0 };
		DockPanel head = new DockPanel { Height = 46.0, Margin = new Thickness(16.0, 0.0, 8.0, 0.0), LastChildFill = false };
		DockPanel.SetDock(l.Repeat, Dock.Right);
		DockPanel.SetDock(l.Shuffle, Dock.Right);
		head.Children.Add(name);
		head.Children.Add(l.Count);
		head.Children.Add(l.Repeat);
		head.Children.Add(l.Shuffle);
		DockPanel all = new DockPanel();
		DockPanel.SetDock(head, Dock.Top);
		all.Children.Add(head);
		all.Children.Add(l.Rows);
		l.Rows.Margin = new Thickness(0.0, 0.0, 0.0, edge > 0.0 ? 6.0 : 0.0);
		l.Pane = edge > 0.0 ? g.Pane(all, default) : new Border { Child = all, BorderBrush = over ? g.Edge.Brush : L.Line, BorderThickness = new Thickness(over ? 0.0 : 1.0, 0.0, 0.0, 0.0), Background = over ? g.Body : Kind == StyleKind.Windows7 && L.Glass ? PhotosGlass.Solid(L.Dark ? Color.FromArgb(0x90, 0x1C, 0x24, 0x2E) : Color.FromArgb(0xA0, 0xF2, 0xF7, 0xFD)) : L.Bar };
		(l.Pane.Width, l.Pane.HorizontalAlignment) = (wide, HorizontalAlignment.Right);
		l.Rise = new PhotosRise(l.Pane, wide + edge, 0.0, 0.34);
		if (over && Kind == StyleKind.Windows7 && !L.Pal.HighContrast)
		{
			l.Pane.Background = PhotosGlass.Solid(Color.FromArgb(0xDC, 0x26, 0x2E, 0x39));   // (the light on the glass is for what is low)
		}
		if (over)
		{
			l.Pane.Margin = new Thickness(0.0, edge, edge, edge);
			l.Over = new PlayOver(this, ListAt, new Grid { Children = { l.Pane } }, through: false, foot: false) { Topmost = Topmost };
			foreach (object key in Resources.Keys)
			{
				l.Over.Resources[key] = Resources[key];
			}
			l.Over.MouseWheel += (_, e) => e.Handled = true;
			Drops(l.Over);
		}
		else
		{
			l.Pane.Margin = new Thickness(0.0, edge == 0.0 ? 0.0 : Mac ? 2.0 : edge, edge, edge);
			Host.Children.Add(l.Pane);
		}
		_list = l;
		ListTakes();
		if (l.Over != null)
		{
			l.Over.Lie();
			l.Over.Show();
		}
		Bars();
		return l;
	}

	private void ListTakes()
	{
		if (_list is { } l)
		{
			l.Rows.Takes(Names, _at);
			l.Count.Text = _all.Count.ToString("N0", CultureInfo.CurrentCulture);
		}
	}

	private void ListOff()
	{
		if (_list is not { } l)
		{
			return;
		}
		_list = null;
		l.Rows.Plays(false);
		l.Over?.Close();
		Host.Children.Remove(l.Pane);
	}

	// Where the list lies over the film, on the screen, in pixels.
	private Rect ListAt()
	{
		Rect at = FilmAt();
		if (at.IsEmpty)
		{
			return at;
		}
		double k = VisualTreeHelper.GetDpi(this).DpiScaleX, edge = ListEdge(over: true), wide = (ListWide(over: true) + edge) * k, foot = Over_ && Tight(over: true) ? (BarHigh + edge) * k : 0.0;
		return new Rect(at.Right - wide, at.Y, wide, Math.Max(60.0, at.Height - foot));
	}

	internal void List()
	{
		_listed = !_listed;
		Keep("list", _listed ? "1" : null);
		Fitted(moves: true);
		Marks();
	}

	// Out of the list, not off the disk.
	private void Out_(int i)
	{
		if (i < 0 || i >= _all.Count || i == _at)
		{
			return;
		}
		_all.RemoveAt(i);
		_order = _order.Where(o => o != i).Select(o => o > i ? o - 1 : o).ToArray();
		_at = _at > i ? _at - 1 : _at;
		ListTakes();
		Bars();
	}

	// ----- what the list takes of the room of the others

	private readonly Spring _take = new Spring(0.0, 0.34, 1.0, 0.3);

	private void Room(bool moves)
	{
		if (!_dressed || _song == null)
		{
			return;
		}
		bool over = _sight == Sight.Film, there = _list is { Rise.There: true };
		double edge = ListEdge(over), wide = there ? ListWide(over) + edge : 0.0;
		if (there && _list!.Pane.Width != ListWide(over))
		{
			_list.Pane.Width = ListWide(over);
		}
		bool tight = there && Tight(over);
		if (there && !over)
		{
			Thickness m = new Thickness(0.0, edge == 0.0 ? 0.0 : Mac ? 2.0 : edge, edge, edge + (tight && Floats ? BarHigh + edge : 0.0));
			if (_list!.Pane.Margin != m)
			{
				_list.Pane.Margin = m;
			}
		}
		_take.Target = tight || !over && !Floats ? 0.0 : wide;
		if (moves && Motion.Enabled && IsVisible)
		{
			Frames.Run(Takes_);
		}
		else
		{
			_take.Jump(_take.Target);
			BarsAt();
		}
		// the album, or what there is to say, stands in the middle of what is left
		double foot = Floats ? BarHigh + Inset : 0.0, had = _song.Free.Right;
		_song.Free = new Thickness(0.0, 0.0, wide, foot);
		_song.Opacity = _filmAt.ActualWidth - wide < 180.0 ? 0.0 : 1.0;   // (a list in a very small window is all one sees)
		if (moves && had != wide)
		{
			_song.From((wide - had) / 2.0);
		}
		_troubleCard!.Margin = new Thickness(0.0, 0.0, wide, _barAt is { Visibility: Visibility.Visible } ? foot : 0.0);
		_troubleCard.Opacity = _song.Opacity;
	}

	private bool Takes_(double dt)
	{
		bool more = _take.Step(dt) && IsVisible;
		BarsAt();
		return more;
	}

	private void BarsAt()
	{
		double t = _take.Value;
		if (Floats)
		{
			_barAt!.Margin = new Thickness(Inset, 0.0, Inset + t, Inset);
		}
		if (_overCard != null)
		{
			double edge = Kind == StyleKind.Windows81 ? 0.0 : Inset;
			_overCard.Margin = _full.On && Kind != StyleKind.Windows81 ? new Thickness(24.0, 4.0, 24.0, FullFoot) : new Thickness(edge, 4.0, edge + t, edge);
		}
	}

	// ----- over the film: the words, the controls

	private void Words()
	{
		bool on = _saidNow.Length > 0 && _engine is { Ready: true, Video: true } && IsVisible && WindowState != WindowState.Minimized && _surface != null && !FilmAt().IsEmpty;
		if (!on)
		{
			if (_words is { IsVisible: true })
			{
				_words.Hide();
			}
			return;
		}
		if (_words == null)
		{
			_wordsDrawn = new PlayWords();
			_words = new PlayOver(this, FilmAt, _wordsDrawn, through: true, foot: true);
		}
		_wordsDrawn!.Says(_saidNow, _filmAt.ActualHeight, WordsFoot, WordsRight);
		_words.Topmost = Topmost;
		_words.Lie();
		if (!_words.IsVisible)
		{
			_words.Show();
		}
	}

	private double WordsFoot => _overRise is { There: true } && _over != null ? BarHigh + (_full.On ? FullFoot : Kind == StyleKind.Windows81 ? 0.0 : Inset) + 4.0 : 0.0;

	// (they stand in the middle of what the list leaves, if that is not too little)
	private double WordsRight => _list is { Over: not null, Rise.There: true } && _filmAt.ActualWidth - ListWide(over: true) - ListEdge(over: true) is > 200.0 ? ListWide(over: true) + ListEdge(over: true) : 0.0;

	// Where the film is on the screen, in pixels.
	private Rect FilmAt() => _filmAt is { IsVisible: true } f && PresentationSource.FromVisual(f) != null ? new Rect(f.PointToScreen(default), f.PointToScreen(new Point(f.ActualWidth, f.ActualHeight))) : Rect.Empty;

	private void Lie()
	{
		if (_words is { IsVisible: true })
		{
			_wordsDrawn!.Says(_saidNow, _filmAt.ActualHeight, WordsFoot, WordsRight);
			_words.Lie();
		}
		if (_over is { IsVisible: true })
		{
			_over.Lie();
		}
		_list?.Over?.Lie();
		_note?.Lie();
	}

	private PlayOver? _over;

	private PhotosRise? _overRise;

	private bool _overMaking;

	private void OverOff()
	{
		_rest.Stop();
		_overBar?.Off();
		_over?.Close();
		(_over, _overBar, _overCard, _overRise) = (null, null, null, null);
	}

	private void OverMade()
	{
		bool flat = Kind == StyleKind.Windows81;
		_overBar = new PlayBar(_black, this, over: true, Rates.Select(Times_).ToArray());
		_overCard = _black.Pane(_overBar, new Thickness(Kind == StyleKind.Windows7 ? 4.0 : 8.0, 0.0, Kind == StyleKind.Windows7 ? 4.0 : 8.0, 0.0), 27.0);
		if (flat)
		{
			_overCard.BorderThickness = default;   // (a fine line would let the film through)
		}
		else
		{
			_overCard.MaxWidth = BarMost;
		}
		_overCard.Visibility = Visibility.Collapsed;
		_overRise = new PhotosRise(_overCard, 0.0, flat ? 20.0 : 12.0);
		_over = new PlayOver(this, FilmAt, new Grid { Children = { _overCard } }, through: false, foot: true);
		_over.MouseLeave += delegate { Wake(); };
		_over.MouseWheel += (_, e) =>
		{
			e.Handled = true;
			SetVolume((_mute ? 0.0 : _volume) + (e.Delta > 0 ? 0.05 : -0.05));
		};
		Drops(_over);
		foreach (object key in Resources.Keys)
		{
			_over.Resources[key] = Resources[key];
		}
		BarsAt();
		Bars();
	}

	// The pointer moved, or a key: the controls come over the film, and go again after a while if it plays.
	private void Wake()
	{
		if (!Over_ || IsOver || !IsVisible || _engine is not { Ready: true } || FilmAt().IsEmpty)
		{
			return;
		}
		_filmAt.ClearValue(CursorProperty);
		if (_over == null)
		{
			if (!_overMaking)
			{
				_overMaking = true;
				Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate   // (the film comes first)
				{
					_overMaking = false;
					if (!IsOver && Over_ && _over == null)
					{
						OverMade();
						Wake();
					}
				});
			}
			return;
		}
		if (!_overRise!.There || !_over!.IsVisible)
		{
			_overCard!.Visibility = Visibility.Visible;   // (for its size)
			_over!.Topmost = Topmost;
			_over.Lie();
			if (!_over.IsVisible)
			{
				_overCard.Visibility = Visibility.Collapsed;
				_over.Show();
			}
			_overRise.Go(true);
			Words();
			Tick();
		}
		_rest.Stop();
		if (_full.On || _engine.Plays)
		{
			_rest.Start();
		}
	}

	private void Hide_()
	{
		if (_over is not { IsVisible: true } || _overRise is not { There: true })
		{
			return;
		}
		if (_over.IsMouseOver || _dragged || _overBar!.Busy || Mouse.Captured is ContextMenu)
		{
			if (Mouse.Captured is ContextMenu)
			{
				_rest.Start();   // (nobody says when a menu closes)
			}
			return;   // (when the pointer leaves it, the knob is let go or the pane closes, it is asked again)
		}
		PlayOver over = _over;
		_overRise.Go(false, delegate { over.Hide(); });
		if (_full.On)
		{
			_filmAt.Cursor = Cursors.None;
		}
		Words();
	}

	internal bool QaFull => _full.On;

	internal PlayOver? QaOver => _over;

	internal PlayOver? QaWords => _words;

	// ----- full screen, and a small window on top

	private readonly PhotosFull _full;

	private bool _small;

	private (double L, double T, double W, double H, WindowState State) _before;

	internal void Full()
	{
		_click.Stop();
		if (!_full.On)
		{
			if (_engine is not { Ready: true, Video: true })
			{
				return;
			}
			if (_small)
			{
				Small();
			}
			NoteOff();
			OverOff();
			_full.Begin(null, Host);
		}
		else
		{
			OverOff();
			_full.End();
			_filmAt.ClearValue(CursorProperty);
		}
		Fitted(moves: false);
		UpdateLayout();
		Wake();
		Marks();
		Bars();
		Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)delegate
		{
			if (!IsOver)
			{
				Fits();
				Words();
				Lie();
			}
		});
	}

	internal void Small()
	{
		if (_full.On)
		{
			Full();
		}
		_small = !_small;
		if (_small)
		{
			_before = (Left, Top, Width, Height, WindowState);
			if (WindowState == WindowState.Maximized)
			{
				WindowState = WindowState.Normal;
				_before = (Left, Top, Width, Height, WindowState.Maximized);
			}
			System.Drawing.Rectangle s = PhotosFull.QaScreen ?? System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
			double k = VisualTreeHelper.GetDpi(this).DpiScaleX, w = 400.0, shape = _engine is { Ready: true, Video: true } e ? Math.Clamp((double)e.H / e.W, 0.4, 1.4) : 0.6;
			double rest = ActualHeight - _filmAt.ActualHeight, h = Math.Min(Math.Round(w * shape + rest), s.Height / k - 32.0);
			ListOff();
			(Width, Height) = (w, Math.Max(MinHeight, h));
			(Left, Top) = (s.Right / k - Width - 16.0, s.Bottom / k - Height - 16.0);
			Topmost = true;
		}
		else
		{
			Topmost = false;
			(Left, Top, Width, Height) = (_before.L, _before.T, _before.W, _before.H);
			if (_before.State == WindowState.Maximized)
			{
				WindowState = WindowState.Maximized;
			}
		}
		if (_over != null)
		{
			_over.Topmost = Topmost;
		}
		Fitted(moves: false);
		Marks();
		Words();
		Wake();
	}

	// ----- for the tests: where everything stands, in this window

	internal Rect QaFilm => new Rect(_filmAt.TranslatePoint(default, (UIElement)Content), _filmAt.RenderSize);

	internal PlaySong? QaSong => _song;

	internal PhotosGround? QaGround => _ground;

	internal PlayBar? QaBar => Over_ ? _overBar : _bar;

	internal FrameworkElement? QaBarAt => Over_ ? _overCard : _barAt;

	internal FrameworkElement? QaListAt => _list?.Pane;

	internal PlayOver? QaListOver => _list?.Over;

	internal bool QaRest => _rest.IsEnabled;

	internal Rect QaFilmAt => FilmAt();   // on the screen, in pixels

	internal double QaVolume => _mute ? 0.0 : _volume;

	internal void QaState() => OnStateChanged(EventArgs.Empty);

	internal static double QaHides = 2400.0;   // how long the controls stay over a film

	// The windows over the film, the lowest first.
	internal IEnumerable<PlayOver> QaAbove => new[] { _list?.Over, _words, _over, _note }.OfType<PlayOver>().Where(static o => o.IsVisible);

	internal IEnumerable<(string Name, Rect At)> QaParts()
	{
		Point mine = PointToScreen(default);
		Rect Of(FrameworkElement e, UIElement content)
		{
			if (ReferenceEquals(content, Content))
			{
				return new Rect(e.TranslatePoint(default, content), e.RenderSize);
			}
			Point p = e.PointToScreen(default);
			return new Rect(new Point(p.X - mine.X, p.Y - mine.Y), e.RenderSize);
		}
		UIElement here = (UIElement)Content;
		if (_sight == Sight.Song && _song is { Opacity: > 0.0 } s)
		{
			Point o = s.TranslatePoint(default, here);
			yield return ("the picture", Rect.Offset(s.QaCover, o.X, o.Y));
			yield return ("the words", Rect.Offset(s.QaWords, o.X, o.Y));
		}
		if (_barAt is { IsVisible: true })
		{
			yield return ("the controls", Of(_barAt, here));
		}
		if (_over is { IsVisible: true } && _overCard is { IsVisible: true })
		{
			yield return ("the controls", Of(_overCard, (UIElement)_over.Content));
		}
		if (_list is { } l)
		{
			yield return ("the list", Of(l.Pane, l.Over != null ? (UIElement)l.Over.Content : here));
		}
		foreach (Panel bar in new Panel[] { Lead, Tools })
		{
			foreach (FrameworkElement e in bar.Children.OfType<FrameworkElement>().Where(static e => e.IsVisible))
			{
				yield return ("the bar's " + bar.Children.IndexOf(e), Of(e, here));
			}
		}
	}
}
