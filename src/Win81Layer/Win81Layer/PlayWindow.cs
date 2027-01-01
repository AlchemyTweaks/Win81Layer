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
internal sealed partial class PlayWindow : SmallApp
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
		_rest = Later(QaHides, Hide_);
		_click = Later(220.0, PlayPause);
		_size = Later(140.0, () => Fits());
		Drops(this);
		StateChanged += delegate
		{
			Ticks();
			Words();
			NoteOff();
			_list?.Rows.Woken();
			if (WindowState != WindowState.Minimized)
			{
				Wake();   // (what lay over the film comes back with the window, and has to go again)
			}
		};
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

	// Files can be dropped here, and on what floats over a film.
	private void Drops(UIElement at)
	{
		at.AllowDrop = true;
		at.DragLeave += delegate { Waits(false); };
		at.DragOver += (_, e) =>
		{
			Waits(e.Data.GetDataPresent(DataFormats.FileDrop));
			e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
			e.Handled = true;
		};
		at.Drop += (_, e) =>
		{
			Waits(false);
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
	}

	// Another scaling (the window came to another screen): all lines are drawn for it anew.
	protected override void OnDpiChanged(DpiScale before, DpiScale now)
	{
		base.OnDpiChanged(before, now);
		Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)delegate
		{
			if (!IsOver)
			{
				Dress();
			}
		});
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
			ListTakes();
			Fitted(moves: false);   // (with others in the list there is something to go on to, even from one that cannot be played)
			Bars();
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
		Music();   // (what is known of it can have come before it was clear that it is music)
		Embedded();
		Told();
		Tick();
		Ticks();
		Wake();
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
		Wake();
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

	internal void RateOf(int i) => SetRate(Rates[i]);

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

	// The clock goes while something plays and is seen; the screen stays on for a film that is seen. Down on the bar one only listens.
	internal static (bool Clock, bool Screen) Needs(bool plays, bool video, bool away) => (plays && !away, plays && video && !away);

	private void Ticks()
	{
		(bool on, bool film) = Needs(_engine is { Plays: true }, _engine is { Video: true }, WindowState == WindowState.Minimized || IsOver);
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
		Bars();
	}

	internal void SetShuffle(bool on)
	{
		_shuffle = on;
		Keep("shuffle", on ? "1" : null);
		Ordered(Math.Max(0, _at));
		Bars();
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
		case Key.S when !ctrl: SetShuffle(!_shuffle); return true;
		case Key.R when !ctrl: Repeats(); return true;
		case Key.Tab when _list is { Over: not null, Rise.There: true } l: l.Rows.Held = !l.Rows.Held; return true;   // (the keys go to the list, and back)
		case Key.Escape when Both.Any(static b => b.Speeds.Open || b.Louder.Open):
			foreach (PlayBar b in Both)
			{
				b.Speeds.Close();
				b.Louder.Close();
			}
			return true;
		case Key.Escape when _rows is { Held: true } r: r.Held = false; return true;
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
		OverOff();
		ListOff();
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

	internal string QaTime => _engine is { } e ? PlayFacts.Time(e.Position) + " of " + PlayFacts.Time(e.Duration) : "";

	internal PlayRows? QaRows => _rows;

	internal string QaPlaces => Kept("places") ?? "";

	internal void QaRepeat(string how) => SetRepeat(how);

	internal bool QaPress(Key key, bool ctrl = false, bool shift = false) => Pressed(key, ctrl, shift, alt: false);
}

// The words of a film: white with a dark line around each letter, readable on any picture.
internal sealed class PlayWords : FrameworkElement
{
	private string _text = "";

	private double _size = 24.0, _foot, _right;

	private static readonly Typeface Face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

	internal void Says(string text, double filmHigh, double foot, double right = 0.0)
	{
		(_text, _size, _foot, _right) = (text, Math.Clamp(filmHigh * 0.052, 15.0, 52.0), foot, right);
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
		return new Size(w, Math.Min(room.Height, Words(w - _right).Height + _size * 1.2 + _foot));
	}

	protected override void OnRender(DrawingContext dc)
	{
		if (_text.Length == 0 || ActualWidth - _right < 60.0)
		{
			return;
		}
		FormattedText t = Words(ActualWidth - _right);
		Geometry g = t.BuildGeometry(new Point((ActualWidth - _right) * 0.07, ActualHeight - _foot - _size * 0.7 - t.Height));
		dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(0xD8, 0, 0, 0)), Math.Max(2.5, _size * 0.16)) { LineJoin = PenLineJoin.Round }, g);
		dc.DrawGeometry(Brushes.White, null, g);
	}
}
