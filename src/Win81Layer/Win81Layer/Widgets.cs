#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Rectangle = System.Drawing.Rectangle;
using Screen = System.Windows.Forms.Screen;

namespace Win81Layer;

// One card on the desktop, as it is kept in widgets.json. X and Y: from the top left of its screen, at 100%.
internal sealed class WidgetItem
{
	public string Id { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 8);

	public string Kind { get; set; } = "";

	public string Size { get; set; } = "S";

	public string Screen { get; set; } = "";

	public double X { get; set; }

	public double Y { get; set; }

	public bool Front { get; set; }

	// The kind's own choices: a city, a picture, the text of a note.
	public Dictionary<string, string> Set { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

	internal string? Get(string key) => Set.TryGetValue(key, out string? v) && !string.IsNullOrWhiteSpace(v) ? v : null;

	internal WidgetItem Copy() => new WidgetItem { Id = Id, Kind = Kind, Size = Size, Screen = Screen, X = X, Y = Y, Front = Front, Set = new Dictionary<string, string>(Set, StringComparer.Ordinal) };
}

internal sealed class WidgetBook
{
	public int Version { get; set; } = 1;

	public bool Locked { get; set; }

	public List<WidgetItem> Items { get; set; } = new List<WidgetItem>();
}

// Cards on the desktop: the user picks which, how large and where, and closes the ones not needed. Each is a small window
// that stays under every other window. Nothing exists while there are none: no window, no timer, no hook. The glass is one
// small still picture of the wallpaper for each screen, shared by all its cards. A card that is covered is not redrawn,
// and nothing is redrawn while the screen is off.
internal static class Widgets
{
	// The grid: a small card is two units, a medium one four by two, a large one four by four. Cards snap to half units,
	// counted from the right edge of the screen, where the desktop has no icons.
	internal const double Unit = 88.0, Gap = 12.0, Margin = 16.0, Half = Unit / 2.0;

	internal static (double W, double H) SizeOf(string size, WidgetKind? kind = null) => size switch
	{
		"S" when kind is { Bar: true } => (4.0 * Unit - Gap, 52.0),
		"L" => (4.0 * Unit - Gap, 4.0 * Unit - Gap),
		"M" => (4.0 * Unit - Gap, 2.0 * Unit - Gap),
		_ => (2.0 * Unit - Gap, 2.0 * Unit - Gap)
	};

	private static (double W, double H) SizeOf(WidgetItem i) => SizeOf(i.Size, WidgetKind.Find(i.Kind));

	private const string StateName = "widgets";

	internal static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win81Layer", "widgets.json");

	// A set of cards laid beside the launcher's program files is taken over once, then the file is renamed. A card in it
	// with a place below zero gets the next free one, past the desktop's icons.
	private static string ImportPath => Path.Combine(AppContext.BaseDirectory, "golden", "widgets.json");

	private static readonly JsonSerializerOptions Json = new JsonSerializerOptions { WriteIndented = true, PropertyNameCaseInsensitive = true };

	private static WidgetBook _book = new WidgetBook();

	private static bool _loaded;

	private static readonly List<WidgetWindow> Open = new List<WidgetWindow>();

	internal static IReadOnlyList<WidgetWindow> Windows => Open;

	internal static IReadOnlyList<WidgetItem> Items => _book.Items;

	internal static bool Locked => _book.Locked;

	private static Dispatcher? _ui;

	private static bool Shown => SettingsStore.ReadOnlyDiagnostics || SettingsStore.FastSnapshot.DesktopWidgets;

	// ----- the file

	internal static WidgetBook? Read(string json)
	{
		try
		{
			WidgetBook? b = JsonSerializer.Deserialize<WidgetBook>(json, Json);
			if (b?.Items == null)
			{
				return null;
			}
			b.Items.RemoveAll(i => i == null || WidgetKind.Find(i.Kind) == null || !double.IsFinite(i.X) || !double.IsFinite(i.Y));
			foreach (WidgetItem i in b.Items)
			{
				i.Set ??= new Dictionary<string, string>(StringComparer.Ordinal);
				i.Screen ??= "";
				i.Size = WidgetKind.Find(i.Kind)!.Fit(i.Size);
			}
			return b;
		}
		catch
		{
			return null;
		}
	}

	internal static string Write(WidgetBook b) => JsonSerializer.Serialize(b, Json);

	internal static void Save()
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		try
		{
			DurableStateStore.CommitSoon(StateName, FilePath, Write(_book), j => Read(j) != null);
		}
		catch (Exception ex)
		{
			Logger.Log("Widgets: not saved: " + ex.Message);
		}
	}

	// ----- start and stop

	// Once the shell is up: the file is read in the background and the cards come one after the other, so signing in is not
	// a moment slower for them.
	internal static void Start(Dispatcher ui)
	{
		_ui = ui;
		if (!SettingsStore.FastSnapshot.DesktopWidgets)
		{
			return;
		}
		Task.Run(delegate
		{
			WidgetBook? book = null;
			try
			{
				string? json = DurableStateStore.Read(StateName, FilePath, null, j => Read(j) != null, 4).Json;
				book = json == null ? null : Read(json);
				if (File.Exists(ImportPath) && Read(File.ReadAllText(ImportPath)) is WidgetBook brought)
				{
					File.Move(ImportPath, ImportPath + ".used", overwrite: true);
					if (book == null || book.Items.Count == 0)
					{
						book = brought;
						DurableStateStore.CommitSoon(StateName, FilePath, Write(brought), j => Read(j) != null);
					}
					else
					{
						// the user's cards stay as they are; what comes is a kind not there yet, or the same card by its id
						book.Items.RemoveAll(i => brought.Items.Any(b => b.Id == i.Id));
						book.Items.AddRange(brought.Items.Where(b => book.Items.All(i => i.Kind != b.Kind)));
						DurableStateStore.CommitSoon(StateName, FilePath, Write(book), j => Read(j) != null);
					}
				}
			}
			catch (Exception ex)
			{
				Logger.Log("Widgets: not read: " + ex.Message);
			}
			ui.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action)delegate
			{
				_book = book ?? new WidgetBook();
				_loaded = true;
				if (_book.Items.All(i => i.X >= 0.0))
				{
					ShowAll();
					return;
				}
				DesktopView.IconPlaces(list => ui.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action)delegate
				{
					_icons = list;
					PlaceNew();
					ShowAll();
				}));
			});
		});
	}

	internal static void PlaceNew()
	{
		foreach (WidgetItem i in _book.Items.Where(i => i.X < 0.0).ToArray())
		{
			(i.X, i.Y) = FreePlace(i, ScreenOf(i), _icons);
		}
		Save();
	}

	private static void ShowAll()
	{
		if (Open.Count > 0)
		{
			LooksChanged();   // the style may be another one: the open cards change too
		}
		else
		{
			Tone = WidgetTone.Now();
		}
		foreach (WidgetItem i in _book.Items.ToArray())
		{
			_ui?.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				if (Shown && _book.Items.Contains(i) && Open.All(w => w.Item != i))
				{
					OpenOne(i, fresh: false);
				}
			});
		}
	}

	private static WidgetWindow? OpenOne(WidgetItem i, bool fresh)
	{
		try
		{
			WidgetWindow w = new WidgetWindow(i, Tone);
			Open.Add(w);
			Watch(true);
			w.Put(PixelsOf(i));
			w.Glass(GlassFor(ScreenOf(i)));
			w.Calm(Calm);
			w.Appear(fresh);
			MakeGlass();
			Plan();
			return w;
		}
		catch (Exception ex)
		{
			Logger.Log("Widgets: " + i.Kind + ": " + ex.Message);
			return null;
		}
	}

	// The setting was changed, or the launcher closes.
	internal static void Apply(bool on)
	{
		_ui ??= Application.Current?.Dispatcher;
		if (!on)
		{
			foreach (WidgetWindow w in Open.ToArray())
			{
				w.Leave(false);
			}
			Open.Clear();
			Watch(false);
			Plan();
		}
		else if (_loaded)
		{
			ShowAll();
		}
		else if (_ui != null)
		{
			Start(_ui);
		}
	}

	private static bool _back;

	// A mode that wants nothing on the desktop: the cards go out of sight and come back as they were.
	internal static void StepBack(bool on)
	{
		if (_back == on)
		{
			return;
		}
		_back = on;
		foreach (WidgetWindow w in Open)
		{
			w.Visibility = on ? Visibility.Hidden : Visibility.Visible;
			if (!on)
			{
				w.Order();
			}
		}
		Plan();
	}

	internal static bool Back => _back;

	// ----- what the user does

	internal static WidgetItem? Add(string kind, string size, Screen? on = null)
	{
		WidgetKind? k = WidgetKind.Find(kind);
		if (k == null)
		{
			return null;
		}
		if (!SettingsStore.ReadOnlyDiagnostics && !SettingsStore.FastSnapshot.DesktopWidgets)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.DesktopWidgets = true; });
			Apply(true);
		}
		_loaded = true;
		Screen s = on ?? Screen.PrimaryScreen ?? Screen.AllScreens[0];
		WidgetItem i = new WidgetItem { Kind = kind, Size = k.Fit(size), Screen = s.DeviceName };
		(i.X, i.Y) = FreePlace(i, s, _icons);
		_book.Items.Add(i);
		Save();
		OpenOne(i, fresh: true);
		return i;
	}

	internal static void Remove(WidgetWindow w)
	{
		Open.Remove(w);
		_book.Items.Remove(w.Item);
		Save();
		w.Leave(true);
		if (Open.Count == 0)
		{
			Watch(false);
		}
		Plan();
	}

	internal static void RemoveAll()
	{
		foreach (WidgetWindow w in Open.ToArray())
		{
			Remove(w);
		}
		_book.Items.Clear();
		Save();
	}

	internal static void Resize(WidgetWindow w, string size)
	{
		Screen s = ScreenOf(w.Item);
		Rect area = AreaOf(s, MonitorDpi.ScaleFor(s.Bounds));
		double middle = area.Left + area.Width / 2.0, old = SizeOf(w.Item).W;
		w.Item.Size = w.Kind.Fit(size);
		// what stood in the middle of the screen stays in the middle
		double x = Math.Abs(w.Item.X + old / 2.0 - middle) < 2.0 ? middle - SizeOf(w.Item).W / 2.0 : w.Item.X;
		(w.Item.X, w.Item.Y) = NearestPlace(w.Item, s, x, w.Item.Y);
		w.Rebuild(Tone);
		w.Put(PixelsOf(w.Item));
		Save();
		Plan();
	}

	internal static void Lock(bool on)
	{
		_book.Locked = on;
		Save();
	}

	// Let go here (device pixels): the nearest free place of the grid on that screen.
	internal static void Dropped(WidgetWindow w, Rectangle at)
	{
		Screen s = Screen.FromRectangle(at);
		double k = MonitorDpi.ScaleFor(s.Bounds);
		bool other = s.DeviceName != ScreenOf(w.Item).DeviceName;
		w.Item.Screen = s.DeviceName;
		(w.Item.X, w.Item.Y) = NearestPlace(w.Item, s, (at.X - Origin(s).X) / k, (at.Y - Origin(s).Y) / k);
		Save();
		w.Slide(PixelsOf(w.Item));
		if (other)
		{
			w.Glass(GlassFor(s));
			MakeGlass();
		}
	}

	// ----- places

	internal static Screen ScreenOf(WidgetItem i) => Screen.AllScreens.FirstOrDefault(s => s.DeviceName == i.Screen) ?? Screen.PrimaryScreen ?? Screen.AllScreens[0];

	// The card's place in device pixels, kept inside the free part of its screen.
	internal static Rectangle PixelsOf(WidgetItem i)
	{
		Screen s = ScreenOf(i);
		double k = MonitorDpi.ScaleFor(s.Bounds);
		(double w, double h) = SizeOf(i);
		Rect area = AreaOf(s, k);
		double x = Math.Clamp(i.X, area.Left, Math.Max(area.Left, area.Right - w)), y = Math.Clamp(i.Y, area.Top, Math.Max(area.Top, area.Bottom - h));
		return new Rectangle(Origin(s).X + (int)Math.Round(x * k), Origin(s).Y + (int)Math.Round(y * k), (int)Math.Round(w * k), (int)Math.Round(h * k));
	}

	// The free part of a screen, without the bars. Places are kept from its top left corner, so the cards step aside for a
	// bar at the top or the left and come back when it is gone.
	private static Rectangle FreeOf(Screen s)
	{
		Rectangle now = TaskbarWorkArea.Current(s);
		return now.IsEmpty ? s.WorkingArea : now;
	}

	private static System.Drawing.Point Origin(Screen s) => FreeOf(s).Location;

	// Where cards may lie on a screen, at 100%.
	private static Rect AreaOf(Screen s, double k)
	{
		Rectangle a = FreeOf(s);
		return new Rect(Margin, Margin, Math.Max(1.0, a.Width / k - 2.0 * Margin), Math.Max(1.0, a.Height / k - 2.0 * Margin));
	}

	internal static (double X, double Y) NearestPlace(WidgetItem i, Screen s, double x, double y)
	{
		(double w, double h) = SizeOf(i);
		return Nearest(AreaOf(s, MonitorDpi.ScaleFor(s.Bounds)), w, h, x, y, Taken(i, s));
	}

	private static List<Rect> Taken(WidgetItem but, Screen s) => _book.Items.Where(o => o != but && o.X >= 0.0 && ScreenOf(o).DeviceName == s.DeviceName).Select(o =>
	{
		(double w, double h) = SizeOf(o);
		return new Rect(o.X, o.Y, w, h);
	}).ToList();

	// While it is dragged, a card holds on to the middle of the screen when it comes near; there also to half the height.
	internal static System.Drawing.Point Pull(Rectangle at)
	{
		Screen s = Screen.FromRectangle(at);
		Rectangle free = FreeOf(s);
		double near = 14.0 * MonitorDpi.ScaleFor(s.Bounds);
		int x = free.X + (free.Width - at.Width) / 2, y = free.Y + (free.Height - at.Height) / 2;
		return Math.Abs(at.X - x) > near ? at.Location : new System.Drawing.Point(x, Math.Abs(at.Y - y) > near ? at.Y : y);
	}

	internal static (double X, double Y) Nearest(Rect area, double w, double h, double x, double y, List<Rect> taken)
	{
		(double X, double Y) best = (area.Right - w, area.Top);
		double least = double.MaxValue;
		List<double> across = new List<double>(), down = new List<double>();
		// the middle of the screen is a place too, though the grid rarely meets it
		double middle = area.Left + (area.Width - w) / 2.0, half = area.Top + (area.Height - h) / 2.0;
		if (middle >= area.Left && Math.Abs(x - middle) <= 24.0)
		{
			across.Add(x = middle);
			if (half >= area.Top && Math.Abs(y - half) <= 24.0)
			{
				down.Add(y = half);
			}
		}
		for (double px = area.Right - w; px >= area.Left - 0.5; px -= Half)
		{
			across.Add(px);
		}
		for (double py = area.Top; py + h <= area.Bottom + 0.5; py += Half)
		{
			down.Add(py);
		}
		foreach (double px in across)
		{
			foreach (double py in down)
			{
				double far = (px - x) * (px - x) + (py - y) * (py - y);
				if (far < least && Free(new Rect(px, py, w, h), taken))
				{
					least = far;
					best = (px, py);
				}
			}
		}
		return best;
	}

	// From the top right downwards, column after column, past other cards and past desktop icons.
	internal static (double X, double Y) FreePlace(WidgetItem i, Screen s, IReadOnlyList<Rectangle> icons)
	{
		double k = MonitorDpi.ScaleFor(s.Bounds);
		(double w, double h) = SizeOf(i);
		List<Rect> cards = Taken(i, s);
		List<Rect> all = cards.Concat(icons.Select(r => new Rect((r.X - Origin(s).X) / k, (r.Y - Origin(s).Y) / k, r.Width / k, r.Height / k))).ToList();
		return First(AreaOf(s, k), w, h, all) ?? First(AreaOf(s, k), w, h, cards) ?? NearestPlace(i, s, double.MaxValue / 4.0, 0.0);
	}

	internal static (double X, double Y)? First(Rect area, double w, double h, List<Rect> taken)
	{
		// columns as wide as a medium card, filled from the right: small cards go two by two inside one
		double column = 4.0 * Unit;
		for (double right = area.Right; right - w >= area.Left - 0.5; right -= column)
		{
			for (double py = area.Top; py + h <= area.Bottom + 0.5; py += Unit)
			{
				for (double px = Math.Max(area.Left, right - column + Gap); px + w <= right + 0.5; px += Unit)
				{
					if (Free(new Rect(px, py, w, h), taken))
					{
						return (px, py);
					}
				}
			}
		}
		return null;
	}

	private static bool Free(Rect r, List<Rect> taken)
	{
		foreach (Rect t in taken)
		{
			if (r.Left < t.Right + Gap - 1.0 && t.Left < r.Right + Gap - 1.0 && r.Top < t.Bottom + Gap - 1.0 && t.Top < r.Bottom + Gap - 1.0)
			{
				return false;
			}
		}
		return true;
	}

	private static IReadOnlyList<Rectangle> _icons = Array.Empty<Rectangle>();

	// Asked when the gallery opens: where the desktop's icons lie.
	internal static void LookForIcons() => DesktopView.IconPlaces(list => _icons = list);

	// ----- colours and glass

	internal static WidgetTone Tone { get; private set; } = WidgetTone.Dark;

	private static readonly Dictionary<string, (string Key, BitmapSource? Image)> Glasses = new Dictionary<string, (string, BitmapSource?)>(StringComparer.Ordinal);

	private static bool _making, _again;

	internal static BitmapSource? GlassFor(Screen s) => Glasses.TryGetValue(s.DeviceName, out (string Key, BitmapSource? Image) g) ? g.Image : null;

	// Wallpaper, colours or the kind of glass may have changed: UI thread, cheap when nothing did.
	internal static void LooksChanged()
	{
		if (Open.Count == 0)
		{
			return;
		}
		WidgetTone tone = WidgetTone.Now();
		if (!tone.Same(Tone))
		{
			Tone = tone;
			foreach (WidgetWindow w in Open)
			{
				w.Rebuild(tone);
			}
		}
		MakeGlass();
	}

	private static void MakeGlass()
	{
		if (_ui == null || SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		if (_making)
		{
			_again = true;   // the colours changed while the picture was being made
			return;
		}
		WidgetTone tone = Tone;
		if (!tone.Glassy)
		{
			// tiles and the objects of Windows 7 need no picture of what is behind them
			if (Glasses.Count > 0)
			{
				Glasses.Clear();
				foreach (WidgetWindow w in Open)
				{
					w.Glass(null);
				}
			}
			return;
		}
		_making = true;
		string kind = GlassBack.Kind;
		(string Name, Rectangle Bounds)[] on = Open.Select(w => ScreenOf(w.Item)).DistinctBy(s => s.DeviceName).Select(s => (s.DeviceName, s.Bounds)).ToArray();
		Dictionary<string, string> have = Glasses.ToDictionary(g => g.Key, g => g.Value.Key);
		Task.Run(delegate
		{
			List<(string, string, BitmapSource?)> made = new List<(string, string, BitmapSource?)>();
			foreach ((string name, Rectangle bounds) in on)
			{
				try
				{
					string key = GlassBack.DesktopKey(bounds, tone.Body, kind);
					if (!have.TryGetValue(name, out string? old) || old != key)
					{
						made.Add((name, key, GlassBack.ForDesktop(bounds, tone.Body, kind)));
					}
				}
				catch (Exception ex)
				{
					Logger.Log("Widgets: glass: " + ex.Message);
				}
			}
			_ui.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				_making = false;
				foreach ((string name, string key, BitmapSource? image) in made)
				{
					Glasses[name] = (key, image);
				}
				foreach (WidgetWindow w in Open)
				{
					// (one that still waits comes now, even when there is no picture for it)
					if ((made.Count > 0 && Tone.Glassy) || w.Waits)
					{
						w.Glass(Tone.Glassy ? GlassFor(ScreenOf(w.Item)) : null);
					}
				}
				if (_again)
				{
					_again = false;
					MakeGlass();
				}
			});
		});
	}

	// ----- time: one timer for all cards, set to the next moment one of them has something new

	private static DispatcherTimer? _timer;

	internal static void Plan()
	{
		if (SettingsStore.ReadOnlyDiagnostics)
		{
			return;
		}
		long now = Environment.TickCount64, next = long.MaxValue;
		foreach (WidgetWindow w in Open)
		{
			next = Math.Min(next, w.Due);
		}
		if (next == long.MaxValue)
		{
			_timer?.Stop();
			return;
		}
		if (_timer == null)
		{
			_timer = new DispatcherTimer(DispatcherPriority.Background);
			_timer.Tick += delegate { Tick(); };
		}
		_timer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(next - now, 30, 3600000));
		_timer.Start();
	}

	private static void Tick()
	{
		long now = Environment.TickCount64;
		ShellClock.Mode mode = ShellClock.Current?.CurrentMode ?? ShellClock.Mode.Active;
		foreach (WidgetWindow w in Open.ToArray())
		{
			if (w.Due > now + 15)
			{
				continue;
			}
			if (mode == ShellClock.Mode.Asleep || IsFull(w.Item))   // nobody sees it
			{
				w.Due = now + 5000;
				w.Late = true;
				continue;
			}
			w.Late = false;
			w.Refresh(now, mode != ShellClock.Mode.Active || Lite.On);
		}
		Plan();
	}

	// Something a kind of card shows has changed outside its own time (music, open programs, the weather).
	internal static void Refresh(string kind)
	{
		foreach (WidgetWindow w in Open)
		{
			if (w.Item.Kind == kind)
			{
				w.Refresh(Environment.TickCount64, false);
			}
		}
	}

	internal static bool Any(string kind) => Open.Any(w => w.Item.Kind == kind);

	// ----- order: under every window, and in front while the desktop is shown (Win+D raises the desktop over everything
	// that is not topmost) or while the user chooses cards

	private static bool _desktopShown;

	internal static bool Choosing { get; private set; }

	internal static void Choose(bool on)
	{
		Choosing = on;
		Order();
		foreach (WidgetWindow w in Open)
		{
			w.Calm(Calm);
		}
	}

	// The user works in a window: on a Mac the cards are quiet then.
	internal static bool Calm { get; private set; }

	private static void InFront(nint hwnd)
	{
		bool on;
		if (IsDesktop(hwnd) || Open.Any(w => w.Handle == hwnd))
		{
			on = false;
		}
		else
		{
			GetWindowThreadProcessId(hwnd, out int pid);
			if (pid == Environment.ProcessId && !OwnWindows.Has(hwnd) || !IsWindowVisible(hwnd))
			{
				return;   // a bar, a menu, Start: what is under it has not changed
			}
			on = true;
		}
		if (Calm != on)
		{
			Calm = on;
			foreach (WidgetWindow w in Open)
			{
				w.Calm(on);
			}
		}
	}

	// A window has moved, gone or come: cards that had something new while they were covered look again, once it has settled.
	internal static void Uncovered()
	{
		bool any = false;
		foreach (WidgetWindow w in Open)
		{
			if (w.Late && !IsFull(w.Item))
			{
				w.Due = Math.Min(w.Due, Environment.TickCount64 + 300);
				any = true;
			}
		}
		if (any)
		{
			Plan();
		}
	}

	private static (nint Window, Rectangle At) _front;

	// The window in front became smaller or went elsewhere and stayed in front: its restore button, Win+Down, half of the screen, a drag.
	// That brings no other window to the front, so the tick of the bars says where it is now (once a second while somebody is at the PC);
	// only when it left a place that it had are the covered cards told.
	internal static void FrontAt(nint hwnd)
	{
		if (Open.Count == 0 || !GetWindowRect(hwnd, out EDGES r))
		{
			return;
		}
		Rectangle at = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
		(nint had, Rectangle was) = _front;
		_front = (hwnd, at);
		if (had == hwnd && at != was && !at.Contains(was))
		{
			Uncovered();
		}
	}

	internal static bool Raised => _desktopShown || Choosing;

	private static readonly HashSet<string> FullScreens = new HashSet<string>(StringComparer.Ordinal);

	// The same for other threads.
	internal static volatile string[] FullOn = Array.Empty<string>();

	// A game or a film fills this screen, or has left it: a card kept in front steps back for as long.
	internal static void Fullscreen(string screen, bool on)
	{
		if (!(on ? FullScreens.Add(screen) : FullScreens.Remove(screen)))
		{
			return;
		}
		FullOn = FullScreens.ToArray();
		if (Open.Count == 0)
		{
			return;
		}
		if (Open.Any(w => w.Item.Front || w.View.Forward))
		{
			Order();
		}
		if (!on)
		{
			foreach (WidgetWindow w in Open)
			{
				if (w.Late && !IsFull(w.Item))
				{
					w.Due = 0;   // what it missed under the game or the film
				}
			}
			Plan();
		}
	}

	internal static bool IsFull(WidgetItem i) => FullScreens.Count > 0 && FullScreens.Contains(ScreenOf(i).DeviceName);

	private static void Order()
	{
		foreach (WidgetWindow w in Open)
		{
			w.Order();
		}
	}

	private static HwndSource? _marker;

	private static nint _hook;

	private static WinEventProc? _hooked;

	private static DispatcherTimer? _look;

	// While there are cards: a window of no size that only marks where the bottom of the order is, and a notice from
	// Windows when another window comes to the front. If the desktop then lies over the mark, it is being shown.
	private static void Watch(bool on)
	{
		if (SettingsStore.ReadOnlyDiagnostics || on == (_marker != null))
		{
			return;
		}
		if (on)
		{
			_marker = new HwndSource(new HwndSourceParameters("Win81Layer.Widgets") { WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x08000080, Width = 0, Height = 0 });
			SetWindowPos(_marker.Handle, 1, 0, 0, 0, 0, 0x13u);
			_hooked = OnFront;
			_hook = SetWinEventHook(3u, 3u, 0, _hooked, 0u, 0u, 0u);
			_look ??= Looker();
			nint now = GetForegroundWindow();
			if (now != 0)
			{
				InFront(now);
			}
		}
		else
		{
			if (_hook != 0)
			{
				UnhookWinEvent(_hook);
				_hook = 0;
			}
			_look?.Stop();
			_marker?.Dispose();
			_marker = null;
			_desktopShown = Calm = false;
		}
	}

	private static DispatcherTimer Looker()
	{
		DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(60) };
		int looks = 0;
		t.Tick += delegate
		{
			bool shown = DesktopOverMark();
			if (shown != _desktopShown)
			{
				_desktopShown = shown;
				Order();
			}
			if (++looks >= 4)   // the desktop comes up a moment after the notice
			{
				looks = 0;
				t.Stop();
			}
		};
		return t;
	}

	private static void OnFront(nint hook, uint ev, nint hwnd, int idObject, int idChild, uint thread, uint time)
	{
		if (idObject != 0 || _look == null)
		{
			return;
		}
		if (hwnd != 0)
		{
			InFront(hwnd);
		}
		Uncovered();
		// only the desktop itself coming forward, or anything while it is shown, can change the answer
		if (_desktopShown || IsDesktop(hwnd))
		{
			_look.Stop();
			_look.Start();
		}
	}

	private static bool IsDesktop(nint hwnd)
	{
		char[] name = new char[32];
		int n = GetClassName(hwnd, name, name.Length);
		return n > 0 && (new string(name, 0, n) is "Progman" || (new string(name, 0, n) == "WorkerW" && FindWindowEx(hwnd, 0, "SHELLDLL_DefView", null) != 0));
	}

	private static bool DesktopOverMark()
	{
		if (_marker == null)
		{
			return false;
		}
		nint h = _marker.Handle;
		for (int i = 0; i < 2000 && (h = GetWindow(h, 3u)) != 0; i++)   // upwards
		{
			if (IsWindowVisible(h) && IsDesktop(h))
			{
				return true;
			}
		}
		return false;
	}

	// Screens were added, removed or turned: every card back to its own place, or the nearest there is.
	internal static void ScreensChanged()
	{
		if (Open.Count == 0)
		{
			return;
		}
		foreach (WidgetWindow w in Open)
		{
			w.Put(PixelsOf(w.Item));
			w.Glass(GlassFor(ScreenOf(w.Item)));
		}
		MakeGlass();
	}

	internal static void QaUse(WidgetBook book, WidgetTone tone)
	{
		_book = book;
		_loaded = true;
		Tone = tone;
	}

	// For the tests: a card they opened by themselves counts as one of the desktop, until it is taken out again.
	internal static void QaOpen(WidgetWindow w, bool on)
	{
		Open.Remove(w);
		if (on)
		{
			Open.Add(w);
		}
	}

	private delegate void WinEventProc(nint hook, uint ev, nint hwnd, int idObject, int idChild, uint thread, uint time);

	[DllImport("user32.dll")] private static extern nint SetWinEventHook(uint min, uint max, nint mod, WinEventProc cb, uint pid, uint thread, uint flags);

	[DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint h);

	[DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int cx, int cy, uint flags);

	[DllImport("user32.dll")] private static extern nint GetWindow(nint h, uint cmd);

	[DllImport("user32.dll")] private static extern bool IsWindowVisible(nint h);

	[DllImport("user32.dll")] private static extern nint GetForegroundWindow();

	[StructLayout(LayoutKind.Sequential)] private struct EDGES { public int Left, Top, Right, Bottom; }

	[DllImport("user32.dll")] private static extern bool GetWindowRect(nint h, out EDGES r);

	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint h, out int pid);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string? cls, string? name);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint h, char[] name, int max);
}
