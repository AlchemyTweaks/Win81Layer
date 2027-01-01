#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Win81Layer;

// A line with a knob: where in the film one is, or how loud it is.
internal sealed class PlaySlider : FrameworkElement
{
	private readonly FilesLook _look;

	private readonly Action<double, bool> _to;      // a place from 0 to 1; true while it is still being dragged

	private readonly Func<double, string>? _says;   // what the small label above the pointer says

	private readonly Spring _thick = new Spring(0.0, 0.22, 1.0, 0.01);

	private double _at;

	private bool _drags;

	private Popup? _label;

	private TextBlock? _words;

	internal double Step = 0.02;

	internal PlaySlider(FilesLook look, string name, Action<double, bool> to, Func<double, string>? says = null)
	{
		(_look, _to, _says) = (look, to, says);
		Height = 28.0;
		Focusable = false;
		System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(this, true);
		AutomationProperties.SetName(this, name);
		IsEnabledChanged += delegate { InvalidateVisual(); };
		Unloaded += delegate { Label(null); };
	}

	internal bool Drags => _drags;

	// (what comes from the player is not shown while the user holds the knob)
	internal double At
	{
		get => _at;
		set
		{
			value = Math.Clamp(double.IsFinite(value) ? value : 0.0, 0.0, 1.0);
			if (!_drags && Math.Abs(value - _at) * Math.Max(1.0, ActualWidth) >= 0.25 | value is 0.0 or 1.0 && value != _at)
			{
				_at = value;
				InvalidateVisual();
			}
		}
	}

	private const double Edge = 7.0;

	private double Long => Math.Max(1.0, ActualWidth - 2.0 * Edge);

	protected override void OnRender(DrawingContext dc)
	{
		double mid = Math.Round(ActualHeight / 2.0), t = _thick.Value, high = (_look.Kind == StyleKind.Windows81 ? 4.0 : 3.0) + 2.0 * t, x = Edge + Long * _at, r = _look.Kind == StyleKind.Windows81 ? 0.0 : high / 2.0;
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
		dc.PushOpacity(IsEnabled ? 1.0 : 0.4);
		dc.DrawRoundedRectangle(_look.Dark ? DarkLine : LightLine, null, new Rect(Edge, mid - high / 2.0, Long, high), r, r);
		if (x > Edge)
		{
			dc.DrawRoundedRectangle(_look.Accent, null, new Rect(Edge, mid - high / 2.0, x - Edge, high), r, r);
		}
		if (IsEnabled)
		{
			if (_look.Kind == StyleKind.Windows81)
			{
				dc.DrawRectangle(_look.Ink, null, new Rect(Math.Round(x - 4.0), mid - 7.0, 8.0, 14.0));
			}
			else
			{
				double knob = 5.0 + 1.5 * t;
				dc.DrawEllipse(_look.Dark ? Brushes.White : _look.Kind == StyleKind.Mac ? Brushes.White : _look.Accent, _look.Dark ? null : KnobEdge, new Point(x, mid), knob, knob);
			}
		}
		dc.Pop();
	}

	private static readonly Brush DarkLine = Frozen(0x40FFFFFF), LightLine = Frozen(0x30000000);

	private static readonly Pen KnobEdge = FrozenPen();

	private static Brush Frozen(uint c)
	{
		SolidColorBrush b = new SolidColorBrush(Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c));
		b.Freeze();
		return b;
	}

	private static Pen FrozenPen()
	{
		Pen p = new Pen(Frozen(0x50000000), 1.0);
		p.Freeze();
		return p;
	}

	private double Place(MouseEventArgs e) => Math.Clamp((e.GetPosition(this).X - Edge) / Long, 0.0, 1.0);

	private void Thick(bool on)
	{
		_thick.Target = on ? 1.0 : 0.0;
		if (!Motion.Enabled)
		{
			_thick.Jump(_thick.Target);
			InvalidateVisual();
			return;
		}
		Frames.Run(Moves);
	}

	private bool Moves(double dt)
	{
		bool more = _thick.Step(dt) && IsVisible;
		InvalidateVisual();
		return more;
	}

	protected override void OnMouseEnter(MouseEventArgs e)
	{
		base.OnMouseEnter(e);
		Thick(true);
	}

	protected override void OnMouseLeave(MouseEventArgs e)
	{
		base.OnMouseLeave(e);
		if (!_drags)
		{
			Thick(false);
			Label(null);
		}
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		double p = Place(e);
		if (_drags && p != _at)
		{
			_at = p;
			InvalidateVisual();
			_to(p, true);
		}
		Label(p);
	}

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonDown(e);
		e.Handled = true;
		if (CaptureMouse())
		{
			_drags = true;
			_at = Place(e);
			InvalidateVisual();
			_to(_at, true);
		}
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonUp(e);
		if (_drags)
		{
			e.Handled = true;
			ReleaseMouseCapture();
		}
	}

	protected override void OnLostMouseCapture(MouseEventArgs e)
	{
		base.OnLostMouseCapture(e);
		if (_drags)
		{
			_drags = false;
			_to(_at, false);
			if (!IsMouseOver)
			{
				Thick(false);
				Label(null);
			}
		}
	}

	protected override void OnMouseWheel(MouseWheelEventArgs e)
	{
		base.OnMouseWheel(e);
		e.Handled = true;
		Set(_at + (e.Delta > 0 ? Step : -Step));
	}

	internal void Set(double to)
	{
		if (IsEnabled)
		{
			_at = Math.Clamp(to, 0.0, 1.0);
			InvalidateVisual();
			_to(_at, false);
		}
	}

	private void Label(double? at)
	{
		if (_says == null || at == null || !IsEnabled)
		{
			if (_label != null)
			{
				_label.IsOpen = false;
			}
			return;
		}
		if (_label == null)
		{
			_words = new TextBlock { FontFamily = _look.Face.FontFamily, FontSize = 12.0, Foreground = _look.Ink };
			TextOptions.SetTextFormattingMode(_words, TextFormattingMode.Display);
			_label = new Popup { PlacementTarget = this, Placement = PlacementMode.Relative, AllowsTransparency = true, IsHitTestVisible = false, Focusable = false, Child = new Border { Background = _look.Pal.Card, BorderBrush = _look.Pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = new CornerRadius(_look.Kind switch { StyleKind.Mac => 7.0, StyleKind.Windows11 => 4.0, StyleKind.Windows7 => 2.0, _ => 0.0 }), Padding = new Thickness(8.0, 3.0, 8.0, 4.0), Child = _words } };
		}
		_words!.Text = _says(at.Value);
		_label.Child.Measure(new Size(300.0, 100.0));
		(_label.HorizontalOffset, _label.VerticalOffset) = (Edge + Long * at.Value - _label.Child.DesiredSize.Width / 2.0, -_label.Child.DesiredSize.Height - 4.0);
		_label.IsOpen = true;
	}

	protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

	private sealed class Peer : FrameworkElementAutomationPeer, IRangeValueProvider
	{
		private readonly PlaySlider _s;

		internal Peer(PlaySlider s) : base(s) => _s = s;

		protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

		public override object? GetPattern(PatternInterface p) => p == PatternInterface.RangeValue ? this : base.GetPattern(p);

		public bool IsReadOnly => !_s.IsEnabled;

		public double LargeChange => 10.0;

		public double SmallChange => 1.0;

		public double Maximum => 100.0;

		public double Minimum => 0.0;

		public double Value => _s._at * 100.0;

		public void SetValue(double value) => _s.Set(value / 100.0);
	}
}

// The thin bar with what one needs while something plays. There are two: one in the window and one over a film that fills the screen.
internal sealed class PlayBar : Grid
{
	internal const double High = 52.0;

	internal readonly FilesButton Back, Play, On, Speed, Loud, Full;

	internal readonly PlaySlider Time, Volume;

	internal readonly TextBlock Now, Whole;

	internal PlayBar(FilesLook l, PlayWindow w, bool over)
	{
		Height = High;
		FilesButton Act(int sign, string word, string name, Action act, bool menu = false) => new FilesButton(l, sign, word, name, act, menu) { Height = 32.0, VerticalAlignment = VerticalAlignment.Center };
		TextBlock Text(string name)
		{
			TextBlock t = new TextBlock { FontFamily = l.Face.FontFamily, FontSize = 12.5, Foreground = l.Ink2, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, MinWidth = 42.0 };
			AutomationProperties.SetName(t, name);
			return t;
		}
		Back = Act(0xE892, "", "Previous (Page Up)", () => w.Go(-1, asked: true));
		Play = Act(0xE768, "", "Play (Space)", w.PlayPause);
		On = Act(0xE893, "", "Next (Page Down)", () => w.Go(1, asked: true));
		Play.SignSize = 20.0;
		Play.Width = 40.0;
		Play.Height = 36.0;
		Now = Text("Time");
		Whole = Text("Length");
		Time = new PlaySlider(l, "Place", w.Drag, w.Says);
		Speed = Act(0, "1\u00d7", "Speed", delegate { w.Speeds(Speed!); });
		Speed.Width = 46.0;
		Loud = Act(0xE767, "", "Sound off (M)", w.Mute);
		Volume = new PlaySlider(l, "Volume", (v, _) => w.SetVolume(v)) { Width = 92.0, Step = 0.05 };
		Full = over ? Act(0xE73F, "", "Leave full screen (Esc)", w.Full) : Act(0xE740, "", "Full screen (F)", w.Full);
		UIElement[] all = { Back, Play, On, Now, Time, Whole, Speed, Loud, Volume, Full };
		Time.Margin = new Thickness(4.0, 0.0, 4.0, 0.0);
		Now.Margin = new Thickness(8.0, 0.0, 0.0, 1.0);
		Whole.Margin = new Thickness(0.0, 0.0, 8.0, 1.0);
		for (int i = 0; i < all.Length; i++)
		{
			ColumnDefinitions.Add(new ColumnDefinition { Width = i == 4 ? new GridLength(1.0, GridUnitType.Star) : GridLength.Auto });
			SetColumn(all[i], i);
			Children.Add(all[i]);
		}
	}

	// In a narrow window what matters least goes first.
	protected override Size MeasureOverride(Size room)
	{
		double w = room.Width;
		Volume.Visibility = w > 560.0 ? Visibility.Visible : Visibility.Collapsed;
		Speed.Visibility = w > 460.0 ? Visibility.Visible : Visibility.Collapsed;
		Whole.Visibility = w > 380.0 ? Visibility.Visible : Visibility.Collapsed;
		return base.MeasureOverride(room);
	}
}

// What is to be played, one under the other. Only the lines one sees are drawn.
internal sealed class PlayRows : FrameworkElement
{
	internal const double RowH = 34.0;

	private readonly FilesLook _look;

	private readonly Action<int> _play;

	private readonly Action<int> _out;

	private IReadOnlyList<string> _all = Array.Empty<string>();

	private int _now = -1, _over = -1, _picked = -1;

	private readonly Spring _at = new Spring(0.0, 0.26, 1.0, 0.3);

	private readonly Dictionary<string, OneLine> _drawn = new Dictionary<string, OneLine>();

	internal PlayRows(FilesLook look, Action<int> play, Action<int> outOf)
	{
		(_look, _play, _out) = (look, play, outOf);
		Focusable = true;
		FocusVisualStyle = null;
		ClipToBounds = true;
		AutomationProperties.SetName(this, "List");
	}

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

	protected override void OnRender(DrawingContext dc)
	{
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
		double top = Math.Round(_at.Value), dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, edge = _look.Kind == StyleKind.Mac ? 6.0 : _look.Kind == StyleKind.Windows11 ? 4.0 : 0.0, round = _look.Kind switch { StyleKind.Mac => 7.0, StyleKind.Windows11 => 4.0, StyleKind.Windows7 => 2.0, _ => 0.0 };
		if (_drawn.Count > 400)
		{
			_drawn.Clear();
		}
		for (int i = Math.Max(0, (int)(top / RowH)); i < _all.Count && i * RowH < top + ActualHeight; i++)
		{
			Rect at = new Rect(edge, i * RowH - top + 1.0, Math.Max(0.0, ActualWidth - 2.0 * edge), RowH - 2.0);
			if (i == _now || i == _over || i == _picked && IsKeyboardFocused)
			{
				dc.DrawRoundedRectangle(i == _now ? _look.Picked : _look.Row, null, at, round, round);
			}
			string name = _all[i];
			Brush ink = i == _now ? _look.PickedInk : _look.Ink;
			if (!_drawn.TryGetValue(i + name, out OneLine? line))
			{
				_drawn[i + name] = line = new OneLine(name, _look.Face, 13.0, ink, dpi, Math.Max(20.0, ActualWidth - 28.0));
			}
			line.Draw(dc, 14.0, Math.Round(at.Y + (at.Height - line.Height) / 2.0));
		}
		if (Most > 0.0)
		{
			double h = Math.Max(24.0, ActualHeight * ActualHeight / (_all.Count * RowH));
			dc.DrawRoundedRectangle(_look.Pal.ScrollThumb, null, new Rect(ActualWidth - 5.0, top / Most * (ActualHeight - h - 4.0) + 2.0, 3.0, h), 1.5, 1.5);
		}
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
		if (!IsKeyboardFocused || _all.Count == 0)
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
		Owner = of;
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

	// As wide as the film; as high as what is in it, at its foot.
	internal void Lie()
	{
		Rect at = _where();
		if (at.IsEmpty || at.Width < 20.0)
		{
			return;
		}
		double k = VisualTreeHelper.GetDpi(_of).DpiScaleX;
		(double w, double h) = (at.Width / k, at.Height / k);
		((UIElement)Content).Measure(new Size(w, h));
		double high = _foot ? Math.Min(h, Math.Ceiling(((UIElement)Content).DesiredSize.Height)) : h;
		(Left, Top, Width, Height) = (at.X / k, at.Y / k + h - high, w, Math.Max(1.0, high));
	}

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
