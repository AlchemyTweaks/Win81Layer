#nullable enable

using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;

namespace Win81Layer;

// What any app is playing, from Windows' own media controls. Windows says when something changes, so nothing is polled;
// nothing is asked at all while no card shows it.
internal static class NowPlaying
{
	internal sealed record State(string Title, string Artist, bool Playing, bool Back, bool Forward, BitmapSource? Art);

	internal static State? Current { get; private set; }

	internal static event Action? Changed;

	private static int _users;

	private static Dispatcher? _ui;

	private static GlobalSystemMediaTransportControlsSessionManager? _manager;

	private static GlobalSystemMediaTransportControlsSession? _session;

	private static DispatcherTimer? _soon;

	private static int _reading;

	private static bool _again;

	internal static void Use()
	{
		if (++_users == 1)
		{
			_ui = Dispatcher.CurrentDispatcher;
			Begin();
		}
	}

	internal static void Leave()
	{
		if (--_users == 0)
		{
			Follow(null);
			if (_manager != null)
			{
				_manager.CurrentSessionChanged -= OnSession;
				_manager = null;
			}
			_soon?.Stop();
			Current = null;
		}
	}

	private static async void Begin()
	{
		try
		{
			GlobalSystemMediaTransportControlsSessionManager m = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
			if (_users == 0)
			{
				return;
			}
			_manager = m;
			m.CurrentSessionChanged += OnSession;
			Follow(m.GetCurrentSession());
			Soon();
		}
		catch (Exception ex)
		{
			Logger.Log("Now playing: " + ex.Message);
		}
	}

	private static void OnSession(GlobalSystemMediaTransportControlsSessionManager m, CurrentSessionChangedEventArgs e)
	{
		_ui?.BeginInvoke(DispatcherPriority.Background, (Action)delegate
		{
			if (_manager != null)
			{
				try
				{
					Follow(_manager.GetCurrentSession());
				}
				catch
				{
					Follow(null);
				}
				Soon();
			}
		});
	}

	private static void Follow(GlobalSystemMediaTransportControlsSession? s)
	{
		if (_session != null)
		{
			_session.MediaPropertiesChanged -= OnMedia;
			_session.PlaybackInfoChanged -= OnPlayback;
		}
		_session = s;
		if (s != null)
		{
			s.MediaPropertiesChanged += OnMedia;
			s.PlaybackInfoChanged += OnPlayback;
		}
	}

	private static void OnMedia(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) => _ui?.BeginInvoke(DispatcherPriority.Background, (Action)Soon);

	private static void OnPlayback(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e) => _ui?.BeginInvoke(DispatcherPriority.Background, (Action)Soon);

	// Players announce one song in several steps: read once, a moment after the last of them.
	private static void Soon()
	{
		if (_soon == null)
		{
			_soon = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(180) };
			_soon.Tick += delegate
			{
				_soon.Stop();
				Read();
			};
		}
		_soon.Stop();
		_soon.Start();
	}

	private static async void Read()
	{
		if (_reading != 0)
		{
			_again = true;
			return;
		}
		_reading = 1;
		try
		{
			GlobalSystemMediaTransportControlsSession? s = _session;
			State? now = s == null ? null : await Task.Run(() => Ask(s));
			if (_users > 0)
			{
				Current = now;
				Changed?.Invoke();
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Now playing: " + ex.Message);
		}
		finally
		{
			_reading = 0;
			if (_again)
			{
				_again = false;
				Soon();
			}
		}
	}

	private static async Task<State?> Ask(GlobalSystemMediaTransportControlsSession s)
	{
		GlobalSystemMediaTransportControlsSessionMediaProperties p = await s.TryGetMediaPropertiesAsync();
		GlobalSystemMediaTransportControlsSessionPlaybackInfo i = s.GetPlaybackInfo();
		if (p == null || string.IsNullOrWhiteSpace(p.Title))
		{
			return null;
		}
		BitmapSource? art = null;
		try
		{
			if (p.Thumbnail != null)
			{
				using Windows.Storage.Streams.IRandomAccessStreamWithContentType from = await p.Thumbnail.OpenReadAsync();
				using MemoryStream m = new MemoryStream();
				await from.AsStreamForRead().CopyToAsync(m);
				m.Position = 0;
				BitmapImage b = new BitmapImage();
				b.BeginInit();
				b.CacheOption = BitmapCacheOption.OnLoad;
				b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
				b.DecodePixelWidth = 340;
				b.StreamSource = m;
				b.EndInit();
				b.Freeze();
				art = b;
			}
		}
		catch
		{
			// a song without a picture is still a song
		}
		return new State(p.Title.Trim(), (p.Artist ?? "").Trim(), i?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing, i?.Controls?.IsPreviousEnabled == true, i?.Controls?.IsNextEnabled == true, art);
	}

	internal static void Press(int way)
	{
		GlobalSystemMediaTransportControlsSession? s = _session;
		if (s == null)
		{
			return;
		}
		Task.Run(async delegate
		{
			try
			{
				await (way < 0 ? s.TrySkipPreviousAsync() : way > 0 ? s.TrySkipNextAsync() : s.TryTogglePlayPauseAsync());
			}
			catch (Exception ex)
			{
				Logger.Log("Now playing: " + ex.Message);
			}
		});
	}
}

internal sealed class MusicView : WidgetView
{
	private Border? _art;

	private TextBlock? _title, _by;

	private Button? _back, _play, _next;

	private bool _uses;

	internal override FrameworkElement Build()
	{
		if (!Sample && !_uses)
		{
			_uses = true;
			NowPlaying.Changed += Refresh;
			NowPlaying.Use();
		}
		double side = Size == "S" ? 62.0 : Size == "M" ? 132.0 : 196.0;
		_art = new Border { Width = side, Height = side, CornerRadius = new CornerRadius(Look.Premium ? (Size == "S" ? 10.0 : 14.0) : 0.0), Background = Tone.Lift };
		_title = Text("", Size == "S" ? 13.0 : 15.0, weight: FontWeights.SemiBold);
		_by = Text("", Size == "S" ? 12.0 : 13.0, Tone.Ink2);
		_play = Round(0xE768, Size == "S" ? 34.0 : 40.0, "Play or pause", () => NowPlaying.Press(0), Size == "S" ? 13.0 : 15.0);
		if (Size == "S")
		{
			Grid s = new Grid { Margin = new Thickness(15.0, 15.0, 13.0, 12.0) };
			_art.HorizontalAlignment = HorizontalAlignment.Left;
			_art.VerticalAlignment = VerticalAlignment.Top;
			_play.HorizontalAlignment = HorizontalAlignment.Right;
			_play.VerticalAlignment = VerticalAlignment.Top;
			_play.Margin = new Thickness(0.0, 24.0, 0.0, 0.0);
			StackPanel low = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
			_title.TextWrapping = TextWrapping.NoWrap;
			low.Children.Add(_title);
			low.Children.Add(_by);
			s.Children.Add(_art);
			s.Children.Add(_play);
			s.Children.Add(low);
			_back = _next = null;
			return s;
		}
		_back = Round(0xE892, 34.0, "Previous", () => NowPlaying.Press(-1), 13.0, plain: true);
		_next = Round(0xE893, 34.0, "Next", () => NowPlaying.Press(1), 13.0, plain: true);
		StackPanel keys = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = Size == "L" ? HorizontalAlignment.Center : HorizontalAlignment.Left };
		_play.Margin = new Thickness(8.0, 0.0, 8.0, 0.0);
		keys.Children.Add(_back);
		keys.Children.Add(_play);
		keys.Children.Add(_next);
		if (Size == "M")
		{
			DockPanel d = new DockPanel { Margin = new Thickness(16.0, 16.0, 16.0, 16.0) };
			_art.VerticalAlignment = VerticalAlignment.Center;
			_art.Margin = new Thickness(0.0, 0.0, 16.0, 0.0);
			d.Children.Add(_art);
			Grid right = new Grid();
			StackPanel top = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0.0, 10.0, 0.0, 0.0) };
			_title.TextWrapping = TextWrapping.Wrap;
			_title.MaxHeight = 42.0;
			_by.Margin = new Thickness(0.0, 2.0, 0.0, 0.0);
			top.Children.Add(_title);
			top.Children.Add(_by);
			keys.VerticalAlignment = VerticalAlignment.Bottom;
			keys.Margin = new Thickness(-8.0, 0.0, 0.0, 2.0);
			right.Children.Add(top);
			right.Children.Add(keys);
			d.Children.Add(right);
			return d;
		}
		StackPanel l = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20.0, 0.0, 20.0, 0.0) };
		_title.HorizontalAlignment = _by.HorizontalAlignment = HorizontalAlignment.Center;
		_title.Margin = new Thickness(0.0, 12.0, 0.0, 1.0);
		keys.Margin = new Thickness(0.0, 10.0, 0.0, 0.0);
		l.Children.Add(_art);
		l.Children.Add(_title);
		l.Children.Add(_by);
		l.Children.Add(keys);
		return l;
	}

	private static BitmapSource? _pretended;

	private static BitmapSource Pretended()
	{
		if (_pretended == null)
		{
			DrawingVisual v = new DrawingVisual();
			using (DrawingContext dc = v.RenderOpen())
			{
				dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xB3, 0x5A, 0x3A), Color.FromRgb(0x3A, 0x22, 0x3E), 60.0), null, new Rect(0.0, 0.0, 200.0, 200.0));
				dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0xD0, 0xF6, 0xC9, 0x8A)), null, new Point(130.0, 78.0), 42.0, 42.0);
			}
			RenderTargetBitmap b = new RenderTargetBitmap(200, 200, 96.0, 96.0, PixelFormats.Pbgra32);
			b.Render(v);
			b.Freeze();
			_pretended = b;
		}
		return _pretended;
	}

	internal override void Refresh()
	{
		if (_art == null)
		{
			return;
		}
		NowPlaying.State? s = Sample ? new NowPlaying.State("Evening Light", "The Harbour Band", true, true, true, Pretended()) : NowPlaying.Current;
		_title!.Text = s?.Title ?? "Nothing playing";
		_by!.Text = s?.Artist ?? "";
		Glyph(_play!, s?.Playing == true ? 0xE769 : 0xE768);
		_play!.IsEnabled = s != null;
		_play.Opacity = s != null ? 1.0 : 0.45;
		if (_back != null)
		{
			_back.IsEnabled = s?.Back == true;
			_next!.IsEnabled = s?.Forward == true;
			_back.Opacity = _back.IsEnabled ? 1.0 : 0.35;
			_next.Opacity = _next.IsEnabled ? 1.0 : 0.35;
		}
		if (s?.Art != null)
		{
			_art.Background = new ImageBrush(s.Art) { Stretch = Stretch.UniformToFill };
			_art.Child = null;
		}
		else
		{
			_art.Background = Tone.Lift;
			_art.Child = new TextBlock { Text = ((char)0xE8D6).ToString(), FontFamily = Symbols, FontSize = _art.Width * 0.36, Foreground = Tone.Ink2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		}
	}

	internal override void Dispose()
	{
		if (_uses)
		{
			_uses = false;
			NowPlaying.Changed -= Refresh;
			NowPlaying.Leave();
		}
	}
}
