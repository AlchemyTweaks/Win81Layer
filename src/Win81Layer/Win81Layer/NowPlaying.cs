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
