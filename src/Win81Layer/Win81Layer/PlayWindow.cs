#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Win81Layer;

// Films and music. Windows' own decoders do the work (PlayEngine), the picture goes straight to the compositor (PlaySurface).
internal sealed class PlayWindow : SmallApp
{
	internal static string Taken => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Media Player", "wmplayer.exe");

	private static readonly double[] Rates = { 0.5, 0.75, 1.0, 1.25, 1.5, 1.75, 2.0 };

	// One window: what is opened while it is there is played in it.
	internal static void Open(params string[] paths)
	{
		if (Application.Current is { } app && !app.Dispatcher.CheckAccess())
		{
			app.Dispatcher.BeginInvoke((Action)delegate { Open(paths); });
			return;
		}
		if (All<PlayWindow>().FirstOrDefault() is PlayWindow w)
		{
			w.Take(paths);
			w.Front();
			return;
		}
		new PlayWindow(paths).Present();
	}

	// Made once and thrown away while nobody waits, so that the first real one is as quick as the second.
	internal static void Rehearse()
	{
		if (All<PlayWindow>().Any())
		{
			return;
		}
		Ready(new PlayWindow(Array.Empty<string>(), engine: false));
	}

	// ----- what is played

	private List<string> _all = new List<string>();

	private int[] _order = Array.Empty<int>();      // the way through the list: as it stands, or shuffled

	private int _at = -1;

	private string _path = "";

	private PlayFacts? _facts;

	private PlayEngine? _engine;

	private readonly Task<PlayEngine>? _making;

	private int _turn;

	private string _repeat, _trouble = "";

	private bool _shuffle, _listed, _mute, _resume, _ended, _dragged;

	private double _volume, _rate = 1.0;

	internal PlayWindow(string[] paths, StyleKind? kind = null, bool? glass = null, bool engine = true) : base("play", "Player", Taken, 940.0, 620.0, 380.0, 300.0, kind: kind, glass: glass)
	{
		_full = new PhotosFull(this);
		_repeat = Kept("repeat") ?? "";
		_shuffle = Kept("shuffle") == "1";
		_listed = Kept("list") == "1";
		_volume = double.TryParse(Kept("volume"), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? Math.Clamp(v, 0.0, 1.0) : 0.8;
		_tick = Later(250.0, Tick, again: true);
		_rest = Later(2500.0, Hide_);
		_click = Later(220.0, PlayPause);
		_size = Later(140.0, () => Fits());
		AllowDrop = true;
		DragOver += (_, e) =>
		{
			e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
			e.Handled = true;
		};
		Drop += (_, e) =>
		{
			if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
			{
				e.Handled = true;
				if (files.Length == 1 && Path.GetExtension(files[0]).ToLowerInvariant() is ".srt" or ".vtt")
				{
					TextFile(files[0]);
				}
				else
				{
					Take(files);
				}
			}
		};
		StateChanged += delegate { Ticks(); Words(); NoteOff(); };
		LocationChanged += delegate { Lie(); };
		SizeChanged += delegate { Lie(); };
		if (engine)
		{
			Dispatcher ui = Dispatcher;
			_making = Task.Run(() => PlayEngine.Make(ui));
		}
		Dress();
		if (paths.Length > 0)
		{
			Take(paths);
		}
	}

	private DispatcherTimer Later(double ms, Action act, bool again = false)
	{
		DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = TimeSpan.FromMilliseconds(ms) };
		t.Tick += delegate
		{
			if (!again)
			{
				t.Stop();
			}
			if (!IsOver)
			{
				act();
			}
		};
		return t;
	}

	// A file: it, and the others of its kind in its folder. Several files, or folders: these.
	internal void Take(string[] paths)
	{
		if (paths.Length == 0)
		{
			return;
		}
		bool one = paths.Length == 1 && !Directory.Exists(paths[0]);
		int turn = ++_taken;
		if (one)
		{
			_all = new List<string> { paths[0] };
			Ordered(0);
			Start(0, play: true);
		}
		Task.Run(() => Listed(paths, one)).ContinueWith(t => Dispatcher.BeginInvoke((Action)delegate
		{
			if (IsOver || turn != _taken)
			{
				return;
			}
			if (!t.IsCompletedSuccessfully || t.Result.Count == 0)
			{
				if (!one)
				{
					Note(t.IsFaulted ? "The folder cannot be read." : "There is nothing in it that can be played.");
				}
				return;
			}
			_all = t.Result;
			int now = one ? Math.Max(0, _all.FindIndex(p => string.Equals(p, _path, StringComparison.OrdinalIgnoreCase))) : 0;
			Ordered(now);
			if (one)
			{
				_at = now;
			}
			else
			{
				Start(_shuffle ? _order[0] : 0, play: true);
			}
			_rows?.Takes(Names, _at);
			Marks();
		}));
	}

	private int _taken;

	private static List<string> Listed(string[] paths, bool one)
	{
		List<string> all = new List<string>();
		if (one)
		{
			string ext = Path.GetExtension(paths[0]), dir = Path.GetDirectoryName(Path.GetFullPath(paths[0]))!;
			HashSet<string>? kin = PlayFacts.Films.Contains(ext) ? PlayFacts.Films : PlayFacts.Songs.Contains(ext) ? PlayFacts.Songs : null;
			if (kin != null)
			{
				try
				{
					all.AddRange(Of(dir).Where(f => kin.Contains(Path.GetExtension(f))));
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
				{
				}
			}
			if (!all.Contains(paths[0], StringComparer.OrdinalIgnoreCase))
			{
				all.Insert(0, paths[0]);
			}
			return all;
		}
		foreach (string p in paths)
		{
			if (Directory.Exists(p))
			{
				all.AddRange(Of(p).Where(PlayFacts.Known));
			}
			else if (paths.Length == 1 || PlayFacts.Known(p))
			{
				all.Add(p);
			}
		}
		return all;

		static IEnumerable<string> Of(string dir)
		{
			List<string> names = new DirectoryInfo(dir).EnumerateFiles().Where(f => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0).Select(f => f.FullName).ToList();
			names.Sort((a, b) => FileReader.Names(Path.GetFileName(a), Path.GetFileName(b)));
			return names;
		}
	}

	private List<string> Names => _all.Select(p => Path.GetFileNameWithoutExtension(p) is { Length: > 0 } n ? n : Path.GetFileName(p)).ToList();

	private void Ordered(int now)
	{
		_order = Enumerable.Range(0, _all.Count).ToArray();
		if (_shuffle)
		{
			Random.Shared.Shuffle(_order);
			int at = Array.IndexOf(_order, now);
			if (at > 0)
			{
				(_order[0], _order[at]) = (_order[at], _order[0]);
			}
		}
	}

	private async void Start(int i, bool play, TimeSpan? from = null)
	{
		Left_();
		int turn = ++_turn;
		(_at, _path, _facts, _ended, _dragged) = (i, _all[i], null, false, false);
		_trouble = "";
		_heard.Clear();
		_lines = null;
		_lineFile = "";
		Named();
		Shows();
		_rows?.Goes(_at);
		Said("");
		string path = _path;
		Task<(PlayFacts, List<(string Name, string Path)>)> known = Task.Run(async () => (await PlayFacts.Read(path), PlayText.Beside(path)));
		PlayEngine e;
		try
		{
			e = await Engine();
		}
		catch (Exception ex)
		{
			if (IsOver || turn != _turn)
			{
				return;
			}
			Trouble("Windows' player could not be started: " + ex.Message);
			return;
		}
		if (IsOver || turn != _turn)
		{
			return;
		}
		TimeSpan at = from ?? Place(path);
		_cameBack = from == null && at > TimeSpan.Zero;
		await e.Open(path, play, at);
		(PlayFacts facts, _beside) = await known;
		if (IsOver || turn != _turn)
		{
			return;
		}
		_facts = facts;
		Named();
		Music();
		Told();
		if (_wantsText && _beside.Count > 0)
		{
			TextFile(_beside[0].Path, chosen: false);
		}
	}

	private bool _cameBack;

	private async Task<PlayEngine> Engine()
	{
		if (_engine != null)
		{
			return _engine;
		}
		PlayEngine e = await _making!;
		if (IsOver)
		{
			e.Dispose();
			throw new OperationCanceledException();
		}
		if (_engine == null)
		{
			_engine = e;
			(e.Opened, e.Ended, e.Changed, e.Failed, e.Sought) = (Came, Ended, Changed, Trouble, Tick);
			(e.Next, e.Previous) = (() => Go(1, asked: true), () => Go(-1, asked: true));
			e.Cue = Heard;
			e.TextsChanged = Embedded;
			Louder();
		}
		return _engine;
	}

	private void Came()
	{
		PlayEngine e = _engine!;
		e.Rate = _rate;
		_trouble = "";
		Shows();
		Embedded();
		Told();
		Tick();
		Ticks();
		Marks();
		if (e.Lacks is string lacks)
		{
			Note(lacks);   // (the sound plays and the picture cannot, or the other way round)
		}
		else if (_cameBack)
		{
			_cameBack = false;
			Note("Goes on at " + PlayFacts.Time(e.Position), "From the beginning", () => _engine?.Seek(TimeSpan.Zero));
		}
		QaCame?.Invoke("opened");
	}

	internal Action<string>? QaCame;

	private void Changed()
	{
		Ticks();
		Bars();
		if (_engine is { Plays: false } && !_dragged)
		{
			Left_();
		}
	}

	private void Ended()
	{
		_ended = true;
		Forget(_path);
		QaCame?.Invoke("ended");
		if (_repeat == "one")
		{
			Again();
		}
		else if (!Go(1))
		{
			Tick();
			Bars();
			Ticks();
		}
	}

	private void Again()
	{
		_ended = false;
		_engine?.Seek(TimeSpan.Zero);
		_engine?.Play();
	}

	internal bool Go(int step, bool asked = false)
	{
		if (_all.Count == 0 || _at < 0)
		{
			return false;
		}
		if (asked && step < 0 && _engine is { Ready: true } e && (e.Position.TotalSeconds > 3.0 || _all.Count == 1))
		{
			e.Seek(TimeSpan.Zero);
			return true;
		}
		int at = Array.IndexOf(_order, _at) + step;
		if (at < 0 || at >= _order.Length)
		{
			if (!asked && _repeat != "all" || _order.Length < 2 && _repeat != "all")
			{
				return false;
			}
			at = (at + _order.Length) % _order.Length;
		}
		if (_order[at] == _at && _engine is { Ready: true })
		{
			Again();   // (the only one)
			return true;
		}
		Start(_order[at], play: true);
		return true;
	}

	internal void PlayPause()
	{
		if (_engine is not { Ready: true } e)
		{
			if (_path.Length == 0)
			{
				Choose();
			}
			return;
		}
		if (e.Plays)
		{
			e.Pause();
		}
		else if (_ended || e.Duration > TimeSpan.Zero && e.Position >= e.Duration - TimeSpan.FromMilliseconds(60.0))
		{
			Again();
		}
		else
		{
			e.Play();
		}
	}

	private void By(double seconds)
	{
		if (_engine is { Ready: true } e)
		{
			_ended = false;
			e.Seek(e.Position + TimeSpan.FromSeconds(seconds));
			Tick();
			Wake();
		}
	}

	internal string Says(double place) => _engine is { Ready: true } e ? PlayFacts.Time(e.Duration * place) : "";

	// The knob is being moved: the film stands still and follows it, and goes on afterwards if it was going.
	internal void Drag(double place, bool still)
	{
		if (_engine is not { Ready: true } e)
		{
			return;
		}
		if (still && !_dragged)
		{
			_dragged = true;
			_resume = e.Plays;
			e.Pause();
		}
		_ended = false;
		e.Seek(e.Duration * place);
		Times(e.Duration * place, e.Duration);
		if (!still && _dragged)
		{
			_dragged = false;
			if (_resume)
			{
				e.Play();
			}
		}
		Wake();
	}

	internal void SetVolume(double v)
	{
		_volume = Math.Clamp(v, 0.0, 1.0);
		_mute = false;
		Keep("volume", _volume.ToString("0.##", CultureInfo.InvariantCulture));
		Louder();
	}

	internal void Mute()
	{
		_mute = !_mute;
		Louder();
	}

	private void Louder()
	{
		if (_engine is { } e)
		{
			e.Volume = _volume * _volume;   // (as loud as it looks: an ear does not hear in a straight line)
			e.Muted = _mute;
		}
		Bars();
	}

	internal void SetRate(double r)
	{
		_rate = r;
		if (_engine is { Ready: true } e)
		{
			e.Rate = r;
		}
		Bars();
	}

	private ContextMenu SpeedMenu() => Menu(Rates.Select(r => (object)TaskbarContextMenu.Choice(Times_(r), Math.Abs(r - _rate) < 0.01, () => SetRate(r))).ToArray());

	internal void Speeds(UIElement under) => Below(SpeedMenu(), under);

	private static string Times_(double r) => r.ToString("0.##", CultureInfo.CurrentCulture) + "\u00d7";

	// ----- where one stopped in a long one

	private const double Long = 600.0;

	// "path<seconds", the newest first; neither sign can be in a path.
	private List<(string Path, double At)> Places => (Kept("places") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('<')).Where(p => p.Length == 2 && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out _)).Select(p => (p[0], double.Parse(p[1], CultureInfo.InvariantCulture))).ToList();

	private TimeSpan Place(string path) => Places.FirstOrDefault(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase)) is { Path: not null } p ? TimeSpan.FromSeconds(p.At) : TimeSpan.Zero;

	private void Left_()
	{
		if (_engine is not { Ready: true } e || _ended || !string.Equals(e.Path, _path, StringComparison.OrdinalIgnoreCase) || e.Duration.TotalSeconds < Long)
		{
			return;
		}
		double at = e.Position.TotalSeconds;
		Forget(_path, at < 20.0 || at > e.Duration.TotalSeconds - Math.Min(90.0, e.Duration.TotalSeconds * 0.04) ? null : at);
	}

	private void Forget(string path, double? now = null)
	{
		List<(string Path, double At)> all = Places;
		int had = all.RemoveAll(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase));
		if (now is double at)
		{
			all.Insert(0, (path, at));
		}
		else if (had == 0)
		{
			return;
		}
		Keep("places", all.Count == 0 ? null : string.Join("|", all.Take(60).Select(p => p.Path + "<" + p.At.ToString("0.0", CultureInfo.InvariantCulture))));
	}

	// ----- the clock: only while something plays and is seen

	private readonly DispatcherTimer _tick, _rest, _click, _size;

	private long _leftAt;

	private void Ticks()
	{
		bool film = _engine is { Plays: true, Video: true }, on = _engine is { Plays: true } && WindowState != WindowState.Minimized && !IsOver;
		if (on != _tick.IsEnabled)
		{
			if (on)
			{
				_tick.Start();
			}
			else
			{
				_tick.Stop();
			}
		}
		if (film != _awake)
		{
			_awake = film;
			StayOn.Ask(this, film);
		}
	}

	private bool _awake;

	internal bool QaTicks => _tick.IsEnabled;

	private void Tick()
	{
		if (_engine is not { Ready: true } e)
		{
			return;
		}
		TimeSpan now = e.Position, all = e.Duration;
		if (!_dragged)
		{
			Times(_ended ? all : now, all);
		}
		double next = 250.0;
		if (_lines != null)
		{
			(string text, TimeSpan? change) = PlayText.At(_lines, now);
			Said(text);
			next = change is TimeSpan c ? Math.Clamp((c - now).TotalMilliseconds / _rate, 15.0, 250.0) : 250.0;
		}
		if (Math.Abs(_tick.Interval.TotalMilliseconds - next) > 1.0)
		{
			_tick.Interval = TimeSpan.FromMilliseconds(next);
		}
		if (Environment.TickCount64 - _leftAt > 60_000L)
		{
			_leftAt = Environment.TickCount64;
			Left_();   // (so that little is forgotten if the PC goes out)
		}
	}

	private void Times(TimeSpan now, TimeSpan all)
	{
		foreach (PlayBar b in new[] { _bar, _overBar }.OfType<PlayBar>())
		{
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
		bool ready = _engine is { Ready: true }, plays = _engine is { Plays: true };
		foreach (PlayBar b in new[] { _bar, _overBar }.OfType<PlayBar>())
		{
			b.Play.Shows(plays ? 0xE769 : 0xE768, "");
			b.Play.Named(plays ? "Pause (Space)" : "Play (Space)");
			b.Play.IsEnabled = ready || _path.Length == 0;
			b.Time.IsEnabled = ready && _engine!.Duration > TimeSpan.Zero;
			b.Back.IsEnabled = ready || _all.Count > 1;
			b.On.IsEnabled = _all.Count > 1;
			b.Speed.Shows(0, Times_(_rate));
			b.Speed.On = _rate != 1.0;
			b.Full.IsEnabled = ready && _engine!.Video;
			b.Loud.Shows(_mute || _volume == 0.0 ? 0xE74F : _volume < 0.34 ? 0xE993 : _volume < 0.67 ? 0xE994 : 0xE767, "");
			b.Loud.Named(_mute ? "Sound on (M)" : "Sound off (M)");
			b.Volume.At = _mute ? 0.0 : _volume;
		}
	}

	// ----- what one sees

	private Grid _filmAt = null!;

	private PlaySurface? _surface;

	private PlayBar? _bar, _overBar;

	private PlayRows? _rows;

	private Grid? _song;

	private Border? _listAt, _barAt, _troubleCard, _emptyCard;

	private TextBlock? _troubleText, _songTitle, _songBy;

	private Border? _songPicture;

	protected override void Fill()
	{
		if (_surface != null)
		{
			Loose(_surface);
		}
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
		Host.ColumnDefinitions.Add(new ColumnDefinition());
		Host.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		Host.RowDefinitions.Add(new RowDefinition());
		Host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

		_filmAt = new Grid { Background = Brushes.Transparent, ClipToBounds = true };
		_filmAt.Children.Add(_song = Song());
		_filmAt.Children.Add(_emptyCard = Card(0xE8B2, "Drop films or music here", 0xE8E5, "Open files", Choose, out _));
		_filmAt.Children.Add(_troubleCard = Card(0xE8B2, "", 0xE7AC, "Open with another program", OpenWith, out _troubleText));
		_filmAt.SizeChanged += delegate
		{
			Cover();
			Lie();
			_size.Stop();
			_size.Start();
		};
		_filmAt.MouseLeftButtonDown += (_, e) =>
		{
			_click.Stop();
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
			m.IsOpen = true;
		};
		Host.Children.Add(_filmAt);

		_bar = new PlayBar(L, this, over: false) { Margin = new Thickness(Mac ? 6.0 : 8.0, 0.0, Mac ? 6.0 : 8.0, 0.0) };
		_barAt = Mac ? Pane(_bar, new Thickness(8.0)) : new Border { Child = _bar, BorderBrush = L.Line, BorderThickness = new Thickness(0.0, 1.0, 0.0, 0.0), Background = L.Glass ? Brushes.Transparent : L.Bar };
		Grid.SetRow(_barAt, 1);
		Grid.SetColumnSpan(_barAt, 2);
		Host.Children.Add(_barAt);
		_rows = null;
		if (_listed)
		{
			PutList();
		}
		if (_over != null)
		{
			_over.Close();
			(_over, _overBar) = (null, null);
		}
		if (_full.On)
		{
			_barAt.Visibility = Visibility.Collapsed;
		}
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

	private bool _dressed;

	private Point _lastMove;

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
		_full.Cover(null, Host);   // (only when it fills the screen just now)
	}

	private Border Card(int sign, string text, int actSign, string word, Action act, out TextBlock words)
	{
		words = Text(text, 13.0, L.Ink);
		(words.TextWrapping, words.TextTrimming, words.TextAlignment, words.MaxWidth) = (TextWrapping.Wrap, TextTrimming.None, TextAlignment.Center, 400.0);
		FilesButton b = Act(actSign, word, word, act);
		(b.HorizontalAlignment, b.Margin, b.On) = (HorizontalAlignment.Center, new Thickness(0.0, 16.0, 0.0, 0.0), true);
		StackPanel all = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24.0, 8.0, 24.0, 8.0) };
		all.Children.Add(new TextBlock { Text = char.ConvertFromUtf32(sign), FontFamily = PcSettingsWindow.Glyphs, FontSize = 40.0, Foreground = L.Ink2, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0.0, 0.0, 0.0, 14.0) });
		all.Children.Add(words);
		all.Children.Add(b);
		return new Border { Child = all, Visibility = Visibility.Collapsed };
	}

	// Music: the picture of the album, and what it is.
	private Grid Song()
	{
		Grid g = new Grid { Visibility = Visibility.Collapsed };
		_songPicture = new Border { HorizontalAlignment = HorizontalAlignment.Center, CornerRadius = new CornerRadius(Kind switch { StyleKind.Mac => 14.0, StyleKind.Windows11 => 8.0, StyleKind.Windows7 => 4.0, _ => 0.0 }) };
		_songTitle = Text("", 20.0, L.Ink, strong: true);
		_songBy = Text("", 14.0, L.Ink2);
		(_songTitle.TextAlignment, _songBy.TextAlignment) = (TextAlignment.Center, TextAlignment.Center);
		_songTitle.Margin = new Thickness(0.0, 22.0, 0.0, 0.0);
		_songBy.Margin = new Thickness(0.0, 5.0, 0.0, 0.0);
		StackPanel all = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(28.0, 12.0, 28.0, 16.0) };
		all.Children.Add(_songPicture);
		all.Children.Add(_songTitle);
		all.Children.Add(_songBy);
		g.Children.Add(all);
		return g;
	}

	private void Cover()
	{
		if (_songPicture != null)
		{
			double side = Math.Floor(Math.Clamp(Math.Min(_filmAt.ActualWidth - 56.0, _filmAt.ActualHeight - 118.0), 48.0, 380.0));
			(_songPicture.Width, _songPicture.Height) = (side, side);
			if (_songPicture.Child is TextBlock t)
			{
				t.FontSize = Math.Round(side * 0.34);
			}
		}
	}

	private void Music()
	{
		if (_songPicture == null)
		{
			return;
		}
		if (_facts?.Shown is ImageSource s)
		{
			ImageBrush b = new ImageBrush(s) { Stretch = Stretch.UniformToFill };
			RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.HighQuality);
			(_songPicture.Background, _songPicture.BorderThickness, _songPicture.Child) = (b, default, null);
		}
		else
		{
			_songPicture.Background = L.Row;
			_songPicture.BorderBrush = L.Line;
			_songPicture.BorderThickness = new Thickness(1.0);
			_songPicture.Child = new TextBlock { Text = "\uE8D6", FontFamily = PcSettingsWindow.Glyphs, Foreground = L.Ink2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		}
		_songTitle!.Text = Name;
		_songBy!.Text = string.Join("  \u00b7  ", new[] { _facts?.Artist ?? "", _facts?.Album ?? "" }.Where(x => x.Length > 0));
		_songBy.Visibility = _songBy.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		Cover();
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
		bool trouble = _trouble.Length > 0, none = _path.Length == 0 && !trouble, ready = _engine is { Ready: true };
		bool film = !trouble && !none && (ready ? _engine!.Video : PlayFacts.Films.Contains(Path.GetExtension(_path))), song = !trouble && !none && !film;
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
		_song!.Visibility = song ? Visibility.Visible : Visibility.Collapsed;
		_emptyCard!.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
		_troubleCard!.Visibility = trouble ? Visibility.Visible : Visibility.Collapsed;
		_troubleText!.Text = _trouble;
		if (film)
		{
			Pictured();
		}
		else if (_full.On && (trouble || song && ready))
		{
			Full();
		}
		Bars();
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
		Ticks();
		Said("");
		Shows();
		Marks();
		QaCame?.Invoke("trouble");
	}

	// A word, perhaps with something to do about it, that does not take the keyboard away. In a window of its own, for the film
	// would hide anything that WPF draws in this one.
	private void Note(string text, string word = "", Action? act = null)
	{
		NoteOff();
		if (!IsVisible || WindowState == WindowState.Minimized)
		{
			return;
		}
		DockPanel d = new DockPanel();
		if (act != null)
		{
			FilesButton b = new FilesButton(L, 0, word, word, delegate
			{
				NoteOff();
				act();
			}) { On = true, Margin = new Thickness(14.0, 0.0, 0.0, 0.0) };
			DockPanel.SetDock(b, Dock.Right);
			d.Children.Add(b);
		}
		TextBlock t = Text(text, 13.0, L.Ink);
		(t.TextWrapping, t.TextTrimming) = (TextWrapping.Wrap, TextTrimming.None);
		d.Children.Add(t);
		Border card = new Border { Child = d, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 560.0, Margin = new Thickness(16.0, 4.0, 16.0, _full.On ? PlayBar.High + 48.0 : 16.0), Padding = new Thickness(16.0, 7.0, act != null ? 8.0 : 16.0, 7.0), Background = L.Pal.Card, BorderBrush = L.Pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = new CornerRadius(Kind switch { StyleKind.Mac => 12.0, StyleKind.Windows11 => 8.0, StyleKind.Windows7 => 3.0, _ => 0.0 }) };
		_note = new PlayOver(this, FilmAt, new Grid { Children = { card } }, through: false, foot: true) { Topmost = Topmost };
		_note.Lie();
		_note.Show();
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

	// ----- the list

	private void PutList()
	{
		_rows = new PlayRows(L, i =>
		{
			if (i == _at && _engine is { Ready: true })
			{
				PlayPause();
			}
			else
			{
				Start(i, play: true);
			}
		}, Out_) { Margin = new Thickness(0.0, Mac ? 6.0 : 4.0, 0.0, Mac ? 6.0 : 4.0) };
		_listAt = Mac ? Pane(_rows, new Thickness(8.0, 0.0, 8.0, 0.0)) : new Border { Child = _rows, BorderBrush = L.Line, BorderThickness = new Thickness(1.0, 0.0, 0.0, 0.0), Background = L.Glass ? Brushes.Transparent : L.Bar };
		_listAt.Width = Mac ? 252.0 : 260.0;
		_listAt.Visibility = _full.On || _small ? Visibility.Collapsed : Visibility.Visible;
		Grid.SetColumn(_listAt, 1);
		Host.Children.Add(_listAt);
		_rows.Takes(Names, _at);
	}

	internal void List()
	{
		_listed = !_listed;
		Keep("list", _listed ? "1" : null);
		if (_listed)
		{
			PutList();
		}
		else if (_listAt != null)
		{
			Host.Children.Remove(_listAt);
			(_listAt, _rows) = (null, null);
		}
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
		_rows?.Takes(Names, _at);
		Bars();
	}

	// ----- subtitles

	private List<PlayText.Line>? _lines;      // of a file of their own

	private string _lineFile = "";

	private List<(string Name, string Path)> _beside = new List<(string, string)>();

	private readonly List<string> _heard = new List<string>();   // of the film itself, just now

	private bool _wantsText = true;

	private PlayOver? _words;

	private PlayWords? _wordsDrawn;

	private void Embedded()
	{
		// those of the film are shown when it has some and there is no file beside it; the first one that is made for the whole film
		if (_wantsText && _lines == null && _beside.Count == 0 && _engine is { Ready: true, Text: < 0 } e && e.Texts is { Count: > 0 } t)
		{
			e.Shows(t[0].Index);
		}
	}

	private void Heard(string text, bool begins)
	{
		if (begins)
		{
			_heard.Add(text);
		}
		else
		{
			_heard.Remove(text);
		}
		if (_lines == null)
		{
			Said(string.Join("\n", _heard.Where(h => h.Length > 0)));
		}
	}

	private void TextFile(string path, bool chosen = true)
	{
		int turn = _turn;
		Task.Run(() =>
		{
			FileInfo f = new FileInfo(path);
			return f.Length > 20_000_000L ? throw new InvalidDataException("The file is too large for subtitles.") : PlayText.Parse(PlayText.Decode(File.ReadAllBytes(path)));
		}).ContinueWith(t => Dispatcher.BeginInvoke((Action)delegate
		{
			if (IsOver || turn != _turn)
			{
				return;
			}
			if (!t.IsCompletedSuccessfully || t.Result.Count == 0)
			{
				if (chosen)
				{
					Note(t.Exception?.InnerException?.Message ?? "There are no subtitles in this file.");
				}
				return;
			}
			_engine?.Shows(-1);
			_heard.Clear();
			(_lines, _lineFile, _wantsText) = (t.Result, path, true);
			if (!_beside.Any(b => string.Equals(b.Path, path, StringComparison.OrdinalIgnoreCase)))
			{
				_beside.Add((Path.GetFileName(path), path));
			}
			Tick();
		}));
	}

	// One of those in the film itself.
	internal void TextOf(int index)
	{
		NoText();
		_wantsText = true;
		_engine?.Shows(index);
	}

	private void NoText()
	{
		(_lines, _lineFile, _wantsText) = (null, "", false);
		_engine?.Shows(-1);
		_heard.Clear();
		Said("");
	}

	private string _saidNow = "";

	private void Said(string text)
	{
		if (text != _saidNow)
		{
			_saidNow = text;
			Words();
		}
	}

	internal string QaSaid => _saidNow;

	private void Words()
	{
		bool on = _saidNow.Length > 0 && _engine is { Ready: true, Video: true } && IsVisible && WindowState != WindowState.Minimized && _surface != null;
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
		_wordsDrawn!.Says(_saidNow, _filmAt.ActualHeight, _over is { IsVisible: true } ? PlayBar.High + 44.0 : 0.0);
		_words.Topmost = Topmost;
		_words.Lie();
		if (!_words.IsVisible)
		{
			_words.Show();
		}
	}

	// Where the film is on the screen, in pixels.
	private Rect FilmAt() => _filmAt is { IsVisible: true } f && PresentationSource.FromVisual(f) != null ? new Rect(f.PointToScreen(default), f.PointToScreen(new Point(f.ActualWidth, f.ActualHeight))) : Rect.Empty;

	private void Lie()
	{
		if (_words is { IsVisible: true })
		{
			_wordsDrawn!.Says(_saidNow, _filmAt.ActualHeight, _over is { IsVisible: true } ? PlayBar.High + 44.0 : 0.0);
			_words.Lie();
		}
		if (_over is { IsVisible: true })
		{
			_over.Lie();
		}
		_note?.Lie();
	}

	// ----- full screen, and a small window on top

	private readonly PhotosFull _full;

	private PlayOver? _over;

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
			_barAt!.Visibility = Visibility.Collapsed;
			if (_listAt != null)
			{
				_listAt.Visibility = Visibility.Collapsed;
			}
			_full.Begin(null, Host);
			Wake();
		}
		else
		{
			_rest.Stop();
			_over?.Hide();
			_full.End();
			_barAt!.Visibility = Visibility.Visible;
			if (_listAt != null)
			{
				_listAt.Visibility = Visibility.Visible;
			}
			_filmAt.ClearValue(CursorProperty);
		}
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

	// The pointer moved: the bar comes over the film and goes again after a while.
	private void Wake()
	{
		if (!_full.On || IsOver)
		{
			return;
		}
		_filmAt.ClearValue(CursorProperty);
		if (_over == null)
		{
			_overBar = new PlayBar(L, this, over: true) { Margin = new Thickness(Mac ? 10.0 : 8.0, 0.0, Mac ? 10.0 : 8.0, 0.0) };
			Border card = new Border { Child = _overBar, MaxWidth = 860.0, Margin = new Thickness(24.0, 8.0, 24.0, 28.0), Background = L.Pal.Card, BorderBrush = L.Pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = new CornerRadius(Kind switch { StyleKind.Mac => 16.0, StyleKind.Windows11 => 8.0, StyleKind.Windows7 => 4.0, _ => 0.0 }) };
			_over = new PlayOver(this, FilmAt, new Grid { Children = { card } }, through: false, foot: true);
			foreach (object key in Resources.Keys)
			{
				_over.Resources[key] = Resources[key];
			}
			Bars();
			Tick();
		}
		if (!_over.IsVisible)
		{
			_over.Topmost = Topmost;
			_over.Lie();
			_over.Show();
			Words();
		}
		_rest.Stop();
		_rest.Start();
	}

	private void Hide_()
	{
		if (!_full.On)
		{
			return;
		}
		if (_over is { IsMouseOver: true } || _dragged || Mouse.Captured is ContextMenu)
		{
			_rest.Start();
			return;
		}
		_over?.Hide();
		_filmAt.Cursor = Cursors.None;
		Words();
	}

	internal bool QaFull => _full.On;

	internal PlayOver? QaOver => _over;

	internal PlayOver? QaWords => _words;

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
			if (_listAt != null)
			{
				_listAt.Visibility = Visibility.Collapsed;
			}
			(Width, Height) = (w, Math.Max(MinHeight, h));
			(Left, Top) = (s.Right / k - Width - 16.0, s.Bottom / k - Height - 16.0);
			Topmost = true;
		}
		else
		{
			Topmost = false;
			(Left, Top, Width, Height) = (_before.L, _before.T, _before.W, _before.H);
			if (_listAt != null)
			{
				_listAt.Visibility = Visibility.Visible;
			}
			if (_before.State == WindowState.Maximized)
			{
				WindowState = WindowState.Maximized;
			}
		}
		Marks();
		Words();
	}

	// ----- the menu and the keys

	private void Choose()
	{
		Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { Multiselect = true, CheckFileExists = true, Title = "Open files", Filter = "Films and music|" + string.Join(";", PlayFacts.Films.Concat(PlayFacts.Songs).Select(e => "*" + e)) + "|All files|*.*" };
		if (d.ShowDialog(this) == true && d.FileNames.Length > 0)
		{
			Take(d.FileNames);
		}
	}

	private void ChooseText()
	{
		Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { CheckFileExists = true, Title = "Open subtitles", Filter = "Subtitles|*.srt;*.vtt", InitialDirectory = Path.GetDirectoryName(_path) ?? "" };
		if (d.ShowDialog(this) == true)
		{
			TextFile(d.FileName);
		}
	}

	private void OpenWith()
	{
		if (_path.Length > 0)
		{
			_engine?.Pause();
			FileShell.OpenWith(_path);
		}
	}

	private void SetRepeat(string how)
	{
		_repeat = how;
		Keep("repeat", how.Length > 0 ? how : null);
	}

	internal void SetShuffle(bool on)
	{
		_shuffle = on;
		Keep("shuffle", on ? "1" : null);
		Ordered(Math.Max(0, _at));
	}

	private ContextMenu More()
	{
		bool has = _path.Length > 0, ready = _engine is { Ready: true };
		List<object> rows = new List<object>();
		MenuItem Leaf(string word, int sign, Action act, bool can = true)
		{
			MenuItem m = TaskbarContextMenu.Leaf(word, sign, act);
			m.IsEnabled = can;
			return m;
		}
		rows.Add(Leaf("Open files\u2026", 0xE8E5, Choose));
		rows.Add(TaskbarContextMenu.Sep());
		if (ready && _engine!.Video)
		{
			List<object> t = new List<object> { TaskbarContextMenu.Choice("None", _lines == null && _engine.Text < 0, NoText) };
			t.AddRange(_beside.Select(b => (object)TaskbarContextMenu.Choice(b.Name, _lines != null && _lineFile == b.Path, () => TextFile(b.Path))));
			t.AddRange(_engine.Texts.Select(x => (object)TaskbarContextMenu.Choice(x.Name, _lines == null && _engine.Text == x.Index, () => TextOf(x.Index))));
			t.Add(TaskbarContextMenu.Sep());
			t.Add(Leaf("Open a file\u2026", 0xE8E5, ChooseText));
			rows.Add(TaskbarContextMenu.Sub("Subtitles", 0xE7F0, t.ToArray()));
		}
		if (ready && _engine!.Sounds is { Count: > 1 } sounds)
		{
			rows.Add(TaskbarContextMenu.Sub("Sound", 0xE8D6, sounds.Select(s => (object)TaskbarContextMenu.Choice(s.Name, _engine.Sound == s.Index, () => _engine.Sound = s.Index)).ToArray()));
		}
		rows.Add(TaskbarContextMenu.Sub("Speed", 0xEC57, Rates.Select(r => (object)TaskbarContextMenu.Choice(Times_(r), Math.Abs(r - _rate) < 0.01, () => SetRate(r))).ToArray()));
		rows.Add(TaskbarContextMenu.Sub("Repeat", 0xE8EE, TaskbarContextMenu.Choice("Off", _repeat.Length == 0, () => SetRepeat("")), TaskbarContextMenu.Choice("The list", _repeat == "all", () => SetRepeat("all")), TaskbarContextMenu.Choice("This one", _repeat == "one", () => SetRepeat("one"))));
		rows.Add(TaskbarContextMenu.Check("Shuffle", _shuffle, SetShuffle));
		rows.Add(TaskbarContextMenu.Sep());
		rows.Add(Leaf(_full.On ? "Leave full screen" : "Full screen", _full.On ? 0xE73F : 0xE740, Full, ready && _engine!.Video));
		if (!_full.On)
		{
			rows.Add(TaskbarContextMenu.Check("Small window on top", _small, delegate { Small(); }));
			rows.Add(TaskbarContextMenu.Check("List", _listed, delegate { List(); }));
		}
		rows.Add(TaskbarContextMenu.Sep());
		rows.Add(Leaf("Show in folder", 0xE838, () => FileShell.OpenLocation(_path), has));
		rows.Add(Leaf("Open with\u2026", 0xE7AC, OpenWith, has));
		return Menu(rows.ToArray());
	}

	protected override bool Pressed(Key key, bool ctrl, bool shift, bool alt)
	{
		if (alt)
		{
			return false;
		}
		if (!ctrl && _rows?.Pressed(key) == true)
		{
			return true;
		}
		switch (key)
		{
		case Key.O when ctrl: Choose(); return true;
		case Key.Space:
		case Key.K when !ctrl: PlayPause(); Wake(); return true;
		case Key.Left: By(shift || ctrl ? -10.0 : -5.0); return true;
		case Key.Right: By(shift || ctrl ? 10.0 : 5.0); return true;
		case Key.Home: By(-1e7); return true;
		case Key.Up: SetVolume((_mute ? 0.0 : _volume) + 0.05); Wake(); return true;
		case Key.Down: SetVolume((_mute ? 0.0 : _volume) - 0.05); Wake(); return true;
		case Key.PageDown: Go(1, asked: true); return true;
		case Key.PageUp: Go(-1, asked: true); return true;
		case Key.OemPlus or Key.Add when !ctrl: Faster(1); return true;
		case Key.OemMinus or Key.Subtract when !ctrl: Faster(-1); return true;
		case Key.F11:
		case Key.F when !ctrl: Full(); return true;
		case Key.M when !ctrl: Mute(); return true;
		case Key.L when !ctrl && !_full.On: List(); return true;
		case Key.T when !ctrl:
			if (_engine is { Ready: true })
			{
				Small();
			}
			return true;
		case Key.Escape when _full.On: Full(); return true;
		case Key.Escape when _small: Small(); return true;
		}
		return false;
	}

	private void Faster(int step)
	{
		int i = Array.FindIndex(Rates, r => Math.Abs(r - _rate) < 0.01);
		SetRate(Rates[Math.Clamp((i < 0 ? 2 : i) + step, 0, Rates.Length - 1)]);
		Wake();
	}

	// ----- the end

	protected override bool MayClose()
	{
		if (_full.On)
		{
			Full();   // (the size that is kept is that of the window)
		}
		return true;
	}

	protected override void Over()
	{
		Left_();
		if (_small)
		{
			Keep("size", _before.W.ToString("0") + "x" + _before.H.ToString("0"));
		}
		foreach (DispatcherTimer? t in new[] { _tick, _rest, _click, _size, _noteOff })
		{
			t?.Stop();
		}
		if (_awake)
		{
			StayOn.Ask(this, false);
		}
		_full.Forget();
		_turn++;
		NoteOff();
		_words?.Close();
		_over?.Close();
		_surface?.Dispose();
		_surface = null;
		if (_engine != null)
		{
			_engine.Dispose();
			_engine = null;
		}
		else
		{
			_making?.ContinueWith(t =>
			{
				if (t.IsCompletedSuccessfully)
				{
					t.Result.Dispose();   // (closed before it was ready)
				}
			});
		}
	}

	// ----- for the tests

	internal PlayEngine? QaEngine => _engine;

	internal PlaySurface? QaSurface => _surface;

	internal string QaTrouble => _trouble;

	internal string QaPath => _path;

	internal IReadOnlyList<string> QaAll => _all;

	internal int[] QaOrder => _order;

	internal PlayFacts? QaFacts => _facts;

	internal string QaTime => _bar!.Now.Text + " of " + _bar.Whole.Text;

	internal PlayRows? QaRows => _rows;

	internal string QaPlaces => Kept("places") ?? "";

	internal void QaRepeat(string how) => SetRepeat(how);

	internal bool QaPress(Key key, bool ctrl = false, bool shift = false) => Pressed(key, ctrl, shift, alt: false);
}

// The words of a film: white with a dark line around each letter, readable on any picture.
internal sealed class PlayWords : FrameworkElement
{
	private string _text = "";

	private double _size = 24.0, _foot;

	private static readonly Typeface Face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

	internal void Says(string text, double filmHigh, double foot)
	{
		(_text, _size, _foot) = (text, Math.Clamp(filmHigh * 0.052, 15.0, 52.0), foot);
		InvalidateMeasure();
		InvalidateVisual();
	}

	private FormattedText Words(double wide)
	{
#pragma warning disable CS0618
		FormattedText t = new FormattedText(_text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, _size, Brushes.White);
#pragma warning restore CS0618
		(t.TextAlignment, t.MaxTextWidth) = (TextAlignment.Center, Math.Max(60.0, wide * 0.86));
		return t;
	}

	protected override Size MeasureOverride(Size room)
	{
		double w = double.IsInfinity(room.Width) ? 800.0 : room.Width;
		return new Size(w, Math.Min(room.Height, Words(w).Height + _size * 1.2 + _foot));
	}

	protected override void OnRender(DrawingContext dc)
	{
		if (_text.Length == 0 || ActualWidth < 60.0)
		{
			return;
		}
		FormattedText t = Words(ActualWidth);
		Geometry g = t.BuildGeometry(new Point(ActualWidth * 0.07, ActualHeight - _foot - _size * 0.7 - t.Height));
		dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(0xD8, 0, 0, 0)), Math.Max(2.5, _size * 0.16)) { LineJoin = PenLineJoin.Round }, g);
		dc.DrawGeometry(Brushes.White, null, g);
	}
}
