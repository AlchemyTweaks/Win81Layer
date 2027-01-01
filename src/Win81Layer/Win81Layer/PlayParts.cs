#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Win81Layer;

// What is to be played, one under the other: a number, the name, and a small moving sign at the one that plays. Only the lines one
// sees are drawn.
internal sealed class PlayRows : FrameworkElement
{
	internal const double RowH = 36.0;

	private readonly PhotosGlass _g;

	private readonly Action<int> _play;

	private readonly Action<int> _out;

	private IReadOnlyList<string> _all = Array.Empty<string>();

	private int _now = -1, _over = -1, _picked = -1;

	private readonly Spring _at = new Spring(0.0, 0.26, 1.0, 0.3);

	private readonly Dictionary<string, OneLine> _drawn = new Dictionary<string, OneLine>();

	private readonly DrawingVisual _sign = new DrawingVisual();

	private readonly DispatcherTimer _beats;

	private bool _plays, _held;

	internal PlayRows(PhotosGlass g, Action<int> play, Action<int> outOf)
	{
		(_g, _play, _out) = (g, play, outOf);
		Focusable = true;
		FocusVisualStyle = null;
		ClipToBounds = true;
		AutomationProperties.SetName(this, "List");
		WindowChrome.SetIsHitTestVisibleInChrome(this, true);
		AddVisualChild(_sign);
		_beats = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(180.0) };
		_beats.Tick += delegate { Beat(); };
		IsVisibleChanged += delegate { Beats(); };
		Unloaded += delegate { _beats.Stop(); };
	}

	protected override int VisualChildrenCount => 1;

	protected override Visual GetVisualChild(int i) => _sign;

	// Over a film the list lies in a window that never gets the keyboard; the keys are given to it instead.
	internal bool Held
	{
		get => _held;
		set
		{
			_held = value;
			_picked = Math.Max(0, _now);
			InvalidateVisual();
		}
	}

	private bool Keys => _held || IsKeyboardFocused;

	internal void Takes(IReadOnlyList<string> all, int now)
	{
		_all = all;
		_drawn.Clear();
		_picked = Math.Min(_picked, all.Count - 1);
		_now = -2;
		Goes(now, atOnce: true);
	}

	internal void Goes(int now, bool atOnce = false)
	{
		if (now == _now)
		{
			return;
		}
		_now = now;
		_drawn.Clear();
		if (now >= 0)
		{
			Seen(now, atOnce);
		}
		InvalidateVisual();
	}

	// ----- the sign: three bars that go up and down while it plays, and are never drawn while nobody sees them

	internal void Plays(bool on)
	{
		if (_plays != on)
		{
			_plays = on;
			Beats();
			Beat();
		}
	}

	private bool NowSeen => _now >= 0 && (_now + 1) * RowH > _at.Value && _now * RowH < _at.Value + ActualHeight;

	private void Beats()
	{
		bool on = _plays && IsVisible && Motion.Enabled && NowSeen && Window.GetWindow(this) is { } w && (w.Owner ?? w).WindowState != WindowState.Minimized;
		if (on != _beats.IsEnabled)
		{
			_beats.IsEnabled = on;
		}
	}

	internal void Woken() => Beats();

	internal bool QaBeats => _beats.IsEnabled;

	private void Beat()
	{
		using DrawingContext dc = _sign.RenderOpen();
		if (!NowSeen)
		{
			return;
		}
		double y = Math.Round(_now * RowH - _at.Value + RowH / 2.0) + 6.0, t = Environment.TickCount64 / 1000.0;
		for (int i = 0; i < 3; i++)
		{
			double up = !_plays ? 0.22 : !Motion.Enabled ? 0.45 + 0.25 * (i % 2) : 0.58 + 0.24 * Math.Sin(t * (4.1 + 1.3 * i) + i * 2.1) + 0.18 * Math.Sin(t * (6.9 - 1.6 * i) + i);
			double high = Math.Max(2.0, 12.0 * Math.Clamp(up, 0.1, 1.0));
			double r = _g.Kind == StyleKind.Windows81 ? 0.0 : 1.25;
			dc.DrawRoundedRectangle(_g.Dark ? _g.Ink : _g.Accent, null, new Rect(Left + 16.0 + i * 4.0, y - high, 2.5, high), r, r);
		}
	}

	private const double Left = 6.0, NameAt = 44.0;

	private double Most => Math.Max(0.0, _all.Count * RowH - ActualHeight);

	private void Seen(int i, bool atOnce = false)
	{
		double top = i * RowH, t = _at.Target;
		To(top < t ? top - RowH : top + RowH > t + ActualHeight ? top + 2.0 * RowH - ActualHeight : t, atOnce);
	}

	private void To(double top, bool atOnce = false)
	{
		_at.Target = Math.Clamp(top, 0.0, Most);
		if (atOnce || !Motion.Enabled)
		{
			_at.Jump(_at.Target);
			InvalidateVisual();
		}
		else
		{
			Frames.Run(Moves);
		}
	}

	private bool Moves(double dt)
	{
		bool more = _at.Step(dt) && IsVisible;
		InvalidateVisual();
		return more;
	}

	protected override void OnRenderSizeChanged(SizeChangedInfo s)
	{
		base.OnRenderSizeChanged(s);
		_drawn.Clear();
		if (_now >= 0)
		{
			Seen(_now, atOnce: true);
		}
		To(_at.Target, atOnce: true);
	}

	// Another scaling (it came to another screen): letters are fitted to the dots of one.
	protected override void OnDpiChanged(DpiScale before, DpiScale now)
	{
		base.OnDpiChanged(before, now);
		_drawn.Clear();
		InvalidateVisual();
	}

	protected override void OnRender(DrawingContext dc)
	{
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
		double top = Math.Round(_at.Value), dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, edge = _g.Kind is StyleKind.Mac or StyleKind.Windows11 ? Left : 0.0, round = _g.Kind switch { StyleKind.Mac => 9.0, StyleKind.Windows11 => 4.0, StyleKind.Windows7 => 2.0, _ => 0.0 };
		if (_drawn.Count > 400)
		{
			_drawn.Clear();
		}
		OneLine Line(string key, string text, Typeface face, double size, Brush ink, double room = 0.0) => _drawn.TryGetValue(key, out OneLine? had) ? had : _drawn[key] = new OneLine(text, face, size, ink, dpi, room);
		bool keys = Keys;
		for (int i = Math.Max(0, (int)(top / RowH)); i < _all.Count && i * RowH < top + ActualHeight; i++)
		{
			Rect at = new Rect(edge, i * RowH - top + 1.0, Math.Max(0.0, ActualWidth - 2.0 * edge), RowH - 2.0);
			if (i == _now || i == _over || i == _picked && keys)
			{
				dc.DrawRoundedRectangle(i == _now ? _g.Down : _g.Hover, i == _picked && keys ? _g.Edge : null, at, round, round);
			}
			OneLine line = Line(i + _all[i], _all[i], i == _now ? _g.Strong : _g.Face, 13.0, _g.Ink, Math.Max(20.0, ActualWidth - NameAt - 18.0));
			line.Draw(dc, NameAt, Math.Round(at.Y + (at.Height - line.Height) / 2.0));
			if (i != _now)
			{
				OneLine n = i == _over ? Line("play", "\uE768", _g.Signs, 11.0, _g.Ink) : Line("n" + i, (i + 1).ToString(CultureInfo.CurrentCulture), _g.Face, 12.0, _g.Ink2);
				n.Draw(dc, i == _over ? Left + 16.0 : Math.Round(Left + 27.0 - n.Width), Math.Round(at.Y + (at.Height - n.Height) / 2.0) + (i == _over ? 0.0 : 1.0));   // (on the line of the name)
			}
		}
		if (Most > 0.0)
		{
			double h = Math.Max(24.0, ActualHeight * ActualHeight / (_all.Count * RowH));
			dc.DrawRoundedRectangle(_g.Track, null, new Rect(ActualWidth - 5.0, top / Most * (ActualHeight - h - 4.0) + 2.0, 3.0, h), 1.5, 1.5);
		}
		Beat();
		Beats();
	}

	private int At(Point p) => (int)Math.Floor((p.Y + Math.Round(_at.Value)) / RowH) is int i && i >= 0 && i < _all.Count && p.Y >= 0.0 ? i : -1;

	protected override void OnMouseWheel(MouseWheelEventArgs e)
	{
		base.OnMouseWheel(e);
		e.Handled = true;
		To(_at.Target - e.Delta / 120.0 * 3.0 * RowH);
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		if (At(e.GetPosition(this)) is int over && over != _over)
		{
			_over = over;
			ToolTip = over >= 0 && _drawn.TryGetValue(over + _all[over], out OneLine? l) && l.Cut ? _all[over] : null;
			InvalidateVisual();
		}
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		base.OnMouseLeave(e);
		_over = -1;
		InvalidateVisual();
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonUp(e);
		if (At(e.GetPosition(this)) is int i and >= 0)
		{
			e.Handled = true;
			_play(i);
		}
	}

	protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnGotKeyboardFocus(e); _picked = Math.Max(0, _now); InvalidateVisual(); }

	protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); InvalidateVisual(); }

	// Asked by the window before its own keys.
	internal bool Pressed(Key key)
	{
		if (!Keys || _all.Count == 0)
		{
			return false;
		}
		switch (key)
		{
		case Key.Up: _picked = Math.Max(0, _picked - 1); break;
		case Key.Down: _picked = Math.Min(_all.Count - 1, _picked + 1); break;
		case Key.Home: _picked = 0; break;
		case Key.End: _picked = _all.Count - 1; break;
		case Key.Enter: _play(_picked); return true;
		case Key.Delete: _out(_picked); return true;
		default: return false;
		}
		Seen(_picked);
		InvalidateVisual();
		return true;
	}

	internal int QaDrawn => _drawn.Count;
}

// A see-through window that lies over the film and goes with it: nothing of WPF's own can, for the film is a window by itself.
// It never takes the keyboard; the words of a film let the pointer through as well.
internal sealed class PlayOver : Window
{
	private readonly Window _of;

	private readonly Func<Rect> _where;    // of the film, on the screen, in pixels

	private readonly bool _through, _foot;

	internal PlayOver(Window of, Func<Rect> where, UIElement inside, bool through, bool foot)
	{
		(_of, _where, _through, _foot) = (of, where, through, foot);
		(WindowStyle, AllowsTransparency, Background) = (WindowStyle.None, true, Brushes.Transparent);
		(ShowInTaskbar, ShowActivated, Focusable, ResizeMode) = (false, false, false, ResizeMode.NoResize);
		(Title, UseLayoutRounding, WindowStartupLocation) = ("Player", true, WindowStartupLocation.Manual);
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		Content = inside;
		if (foot && inside is FrameworkElement e)
		{
			e.VerticalAlignment = VerticalAlignment.Bottom;   // (see Settles: it can be higher than what is in it)
		}
		Owner = of;
		if (!through)
		{
			// It never becomes the active window itself: whoever clicks in it means the player, and the keys should go there.
			PreviewMouseDown += delegate
			{
				if (!_of.IsActive)
				{
					(QaFront ?? (() => _of.Activate()))();
				}
			};
		}
		DpiChanged += delegate
		{
			// (after Windows has given it a size for the other scaling. Not when it comes from laying it, which looks at the scaling itself,
			// never two at once, and after the mouse and the keys: whatever two screens do to each other, the program goes on)
			if (!_lies && !_waits)
			{
				_waits = true;
				Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate
				{
					_waits = false;
					Lie();
				});
			}
		};
		SourceInitialized += delegate
		{
			nint h = new WindowInteropHelper(this).Handle;
			SetWindowLongPtrW(h, -20, GetWindowLongPtrW(h, -20) | 0x08000000 | 0x80 | (_through ? 0x20 : 0));   // never active, no button of its own, let through
			HwndSource.FromHwnd(h)?.AddHook(Hook);
		};
	}

	private static nint Hook(nint window, int what, nint w, nint l, ref bool handled)
	{
		if (what == 0x21)
		{
			handled = true;
			return 3;   // a click does not make it the active window
		}
		return 0;
	}

	internal static Action? QaFront;   // for the tests: no window comes to the front

	private bool _gone, _lies, _waits;

	protected override void OnClosed(EventArgs e)
	{
		_gone = true;
		base.OnClosed(e);
	}

	// As wide as the film; as high as what is in it, at its foot. In pixels: Left and Top are counted with the scaling this window has just
	// now, and with two screens that are scaled differently that can be another one than where the film is.
	internal void Lie()
	{
		Rect at = _where();
		if (_gone || _lies || at.IsEmpty || at.Width < 20.0)
		{
			return;
		}
		nint me = new WindowInteropHelper(this).EnsureHandle();
		int x = (int)Math.Round(at.X), foot = (int)Math.Round(at.Bottom), wide = (int)Math.Round(at.Right) - x;
		_lies = true;
		try
		{
			Settles(() => VisualTreeHelper.GetDpi(this).DpiScaleX, k =>
			{
				double h = at.Height / k;
				((UIElement)Content).Measure(new Size(wide / k, h));
				double high = _foot ? Math.Min(h, Math.Ceiling(((UIElement)Content).DesiredSize.Height)) : h;
				return Math.Max(1, (int)Math.Round(high * k));
			}, tall => SetWindowPos(me, 0, x, foot - tall, wide, tall, 0x0014));   // as high in the pile as it is, not active
		}
		finally
		{
			_lies = false;
		}
	}

	// Lays something whose height in pixels depends on the scaling of the screen it then is on. That can go round for ever: a little below
	// the border of two screens the low one belongs to the lower screen and has to be higher there, and the high one belongs to the upper
	// screen and has to be lower. So when it has changed twice it keeps the larger height, which is enough on both. Says how often it was laid.
	internal static int Settles(Func<double> scale, Func<double, int> tall, Action<int> put)
	{
		double k = scale();
		int had = 0;
		for (int i = 1; ; i++)
		{
			int t = tall(k);
			had = i < 3 ? t : Math.Max(t, had);
			put(had);
			double now = scale();
			if (now == k || i == 4)
			{
				return i;
			}
			k = now;
		}
	}

	[DllImport("user32.dll")]
	private static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint how);

	[DllImport("user32.dll")]
	private static extern nint GetWindowLongPtrW(nint window, int what);

	[DllImport("user32.dll")]
	private static extern nint SetWindowLongPtrW(nint window, int what, nint value);
}

// What is known about a file: from its own notes, and its picture.
internal sealed class PlayFacts
{
	internal string Title = "", Artist = "", Album = "";

	internal byte[]? Picture;

	internal uint[]? Tones;      // for the ground behind it

	internal ImageSource? Shown;

	internal static readonly HashSet<string> Films = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".mp4", ".m4v", ".mov", ".mkv", ".webm", ".avi", ".wmv", ".mpg", ".mpeg", ".m2ts", ".mts", ".ts", ".3gp", ".3g2", ".asf", ".flv", ".vob", ".ogv", ".divx" };

	internal static readonly HashSet<string> Songs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".mp3", ".m4a", ".aac", ".flac", ".wav", ".wma", ".ogg", ".oga", ".opus", ".aif", ".aiff", ".ac3", ".amr", ".mka", ".m4b" };

	internal static bool Known(string path) => Path.GetExtension(path) is string e && (Films.Contains(e) || Songs.Contains(e));

	internal static async System.Threading.Tasks.Task<PlayFacts> Read(string path)
	{
		PlayFacts f = new PlayFacts();
		try
		{
			Windows.Storage.StorageFile file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
			Windows.Storage.FileProperties.MusicProperties m = await file.Properties.GetMusicPropertiesAsync();
			(f.Title, f.Artist, f.Album) = (m.Title ?? "", m.Artist is { Length: > 0 } a ? a : m.AlbumArtist ?? "", m.Album ?? "");
			if (Songs.Contains(Path.GetExtension(path)))
			{
				using Windows.Storage.FileProperties.StorageItemThumbnail? t = await file.GetThumbnailAsync(Windows.Storage.FileProperties.ThumbnailMode.MusicView, 640, Windows.Storage.FileProperties.ThumbnailOptions.UseCurrentScale);
				if (t is { Type: Windows.Storage.FileProperties.ThumbnailType.Image, Size: > 0 and < 40_000_000 })
				{
					using Stream s = t.AsStreamForRead();
					MemoryStream all = new MemoryStream();
					s.CopyTo(all);
					f.Picture = all.ToArray();
				}
				f.Picture ??= Beside(path);
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Player: what the file says about itself: " + ex.Message);
		}
		if (f.Picture != null)
		{
			try
			{
				System.Windows.Media.Imaging.BitmapImage b = new System.Windows.Media.Imaging.BitmapImage();
				b.BeginInit();
				(b.CacheOption, b.DecodePixelWidth, b.StreamSource) = (System.Windows.Media.Imaging.BitmapCacheOption.OnLoad, 720, new MemoryStream(f.Picture));
				b.EndInit();
				b.Freeze();
				f.Shown = b;
				f.Tones = PhotosGround.Of(b);
			}
			catch (Exception ex)
			{
				Logger.Log("Player: the picture of the album: " + ex.Message);
				f.Picture = null;
			}
		}
		return f;
	}

	private static byte[]? Beside(string path)
	{
		foreach (string n in new[] { "cover.jpg", "folder.jpg", "front.jpg", "cover.png", "folder.png" })
		{
			FileInfo i = new FileInfo(Path.Combine(Path.GetDirectoryName(path)!, n));
			if (i.Exists && i.Length is > 0 and < 20_000_000)
			{
				return File.ReadAllBytes(i.FullName);
			}
		}
		return null;
	}

	internal static string Time(TimeSpan t) => t.TotalHours >= 1.0 ? ((int)t.TotalHours).ToString(CultureInfo.InvariantCulture) + t.ToString(@"\:mm\:ss", CultureInfo.InvariantCulture) : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);
}
