#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Win81Layer;

// Windows' own player (its decoders, on the graphics card) for one window. Everything it says comes on threads of its own and is
// handed to the UI thread here; what belongs to a file that was left in the meantime is dropped.
internal sealed class PlayEngine : IDisposable
{
	internal sealed record Track(string Name, int Index);

	private static Task _gone = Task.CompletedTask;

	// One after the other: a player that is made while the last one is still being taken apart waits for more than a second.
	internal static async Task<PlayEngine> Make(Dispatcher ui)
	{
		await _gone.ConfigureAwait(false);
		return new PlayEngine(ui);
	}

	internal static bool Silent;   // the tests: no sound, and nothing in Windows' media panel

	private readonly Dispatcher _ui;

	private readonly MediaPlayer _p;

	private MediaSource? _source;

	private MediaPlaybackItem? _item;

	private int _turn;

	private bool _over;

	internal Action? Opened, Ended, Changed, Sought;

	internal Action<string>? Failed;

	internal Action<string, bool>? Cue;      // a line of an embedded subtitle comes or goes

	internal Action? Next, Previous;         // the keys of the keyboard and Windows' media panel

	internal MediaPlayer Player => _p;

	internal string Path { get; private set; } = "";

	internal bool Video { get; private set; }

	internal bool Ready { get; private set; }

	internal int W { get; private set; }

	internal int H { get; private set; }

	// Not on the UI thread: the first one takes Windows a moment.
	private PlayEngine(Dispatcher ui)
	{
		_ui = ui;
		_p = new MediaPlayer { AutoPlay = false, IsLoopingEnabled = false, AudioCategory = MediaPlayerAudioCategory.Media };
		if (Silent)
		{
			_p.IsMuted = true;
			_p.Volume = 0.0;
			_p.CommandManager.IsEnabled = false;
			_p.SystemMediaTransportControls.IsEnabled = false;
		}
		else
		{
			MediaPlaybackCommandManager c = _p.CommandManager;
			c.NextBehavior.EnablingRule = c.PreviousBehavior.EnablingRule = MediaCommandEnablingRule.Always;
			c.NextReceived += (_, e) =>
			{
				e.Handled = true;
				Tell(() => Next?.Invoke());
			};
			c.PreviousReceived += (_, e) =>
			{
				e.Handled = true;
				Tell(() => Previous?.Invoke());
			};
		}
		_p.MediaOpened += OnOpened;
		_p.MediaFailed += OnFailed;
		_p.MediaEnded += OnEnded;
		_p.PlaybackSession.PlaybackStateChanged += OnState;
		_p.PlaybackSession.SeekCompleted += OnSought;
		_p.PlaybackSession.NaturalVideoSizeChanged += OnSize;
	}

	private void Tell(Action act)
	{
		int turn = _turn;
		_ui.BeginInvoke(DispatcherPriority.Normal, (Action)delegate
		{
			if (!_over && turn == _turn)
			{
				act();
			}
		});
	}

	// ----- a file

	internal async Task Open(string path, bool play, TimeSpan at)
	{
		int turn = ++_turn;
		(Path, Ready, Video, W, H) = (path, false, false, 0, 0);
		(_going, _wanted) = (null, null);   // (a jump in the file before this one is no longer waited for)
		Let();
		try
		{
			(MediaSource s, MediaPlaybackItem i, string? why) = await Task.Run(async () =>
			{
				if (new FileInfo(path) is { Exists: true, Length: 0L })
				{
					return (null!, null!, "The file is empty.");
				}
				StorageFile f = await StorageFile.GetFileFromPathAsync(path);
				MediaSource source = MediaSource.CreateFromStorageFile(f);
				return (source, new MediaPlaybackItem(source), (string?)null);
			});
			if (_over || turn != _turn)
			{
				s?.Dispose();
				return;
			}
			if (why != null)
			{
				Failed?.Invoke(why);
				return;
			}
			(_source, _item, _begin, _at) = (s, i, play, at);
			i.TimedMetadataTracksChanged += OnTexts;
			_p.Source = i;
		}
		catch (Exception ex)
		{
			if (!_over && turn == _turn)
			{
				Logger.Log("Player: " + ex.Message);
				Failed?.Invoke(ex is FileNotFoundException or DirectoryNotFoundException ? "The file is not there any more." : ex is UnauthorizedAccessException ? "You are not allowed to read this file." : "The file cannot be read: " + ex.Message);
			}
		}
	}

	private bool _begin;

	private TimeSpan _at;

	// The file is given back.
	private void Let()
	{
		if (_item != null)
		{
			_item.TimedMetadataTracksChanged -= OnTexts;
			Shows(-1);
		}
		_p.Source = null;
		_source?.Dispose();
		(_source, _item) = (null, null);
	}

	private void OnOpened(MediaPlayer p, object e)
	{
		MediaPlaybackItem? item = _item;
		int w = (int)p.PlaybackSession.NaturalVideoWidth, h = (int)p.PlaybackSession.NaturalVideoHeight;
		Tell(delegate
		{
			if (item == null || !ReferenceEquals(item, _item))
			{
				return;
			}
			(Ready, Video, W, H) = (true, w > 0 && h > 0, w, h);
			if (Missing(item) is string missing && !Video)
			{
				Ready = false;
				Failed?.Invoke(missing);
				return;
			}
			if (_at > TimeSpan.Zero && _at < Duration)
			{
				p.PlaybackSession.Position = _at;
			}
			if (_begin)
			{
				p.Play();
			}
			Opened?.Invoke();
		});
	}

	// What is in the file and has no reader on this PC.
	private static string? Missing(MediaPlaybackItem item)
	{
		try
		{
			foreach (VideoTrack t in item.VideoTracks)
			{
				if (t.SupportInfo.DecoderStatus is not (MediaDecoderStatus.FullySupported or MediaDecoderStatus.Degraded))
				{
					return $"The picture is stored as {Codec(t.GetEncodingProperties().Subtype)}, and Windows has no decoder for that on this PC.";
				}
			}
			if (item.AudioTracks.Count > 0 && item.AudioTracks.All(t => t.SupportInfo.DecoderStatus is not (MediaDecoderStatus.FullySupported or MediaDecoderStatus.Degraded)))
			{
				return $"The sound is stored as {Codec(item.AudioTracks[0].GetEncodingProperties().Subtype)}, and Windows has no decoder for that on this PC.";
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Player: what the file needs: " + ex.Message);
		}
		return null;
	}

	internal string? Lacks => _item is { } i && Ready ? Missing(i) : null;

	// The names people know; Windows gives four letters, or a number for what it does not know.
	internal static string Codec(string subtype) => subtype.ToUpperInvariant() switch
	{
		"HEVC" or "HEVCES" or "HVC1" or "HEV1" or "H265" => "HEVC (H.265)",
		"H264" or "AVC1" or "H264ES" => "H.264",
		"AV01" or "AV1" => "AV1",
		"VP90" or "VP9" => "VP9",
		"VP80" or "VP8" => "VP8",
		"MPG2" or "MPEG2" => "MPEG-2",
		"DTS" or "{00002001-0000-0010-8000-00AA00389B71}" => "DTS",
		"AC3" or "DOLBYAC3" or "{00002000-0000-0010-8000-00AA00389B71}" => "Dolby Digital (AC-3)",
		"EAC3" or "DDPLUS" => "Dolby Digital Plus",
		"THEO" => "Theora",
		"VORBIS" => "Vorbis",
		"OPUS" => "Opus",
		"ALAC" => "Apple Lossless",
		"" => "something unknown",
		_ => subtype.StartsWith('{') ? "a kind Windows does not know" : subtype
	};

	private void OnFailed(MediaPlayer p, MediaPlayerFailedEventArgs e)
	{
		MediaPlayerError error = e.Error;
		int code = e.ExtendedErrorCode?.HResult ?? 0;
		MediaPlaybackItem? item = _item;
		Tell(delegate
		{
			if (item == null || !ReferenceEquals(item, _item))
			{
				return;
			}
			Ready = false;
			string ext = System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant();
			Logger.Log($"Player: failed: {error} 0x{code:X8}");
			Failed?.Invoke(Missing(item) ?? error switch
			{
				_ when PlayFacts.Songs.Contains(System.IO.Path.GetExtension(Path)) && waveOutGetNumDevs() == 0 => "This PC has no sound output now. Connect speakers or headphones, then open the file again.",   // (Windows then calls the file itself unsupported)
				MediaPlayerError.SourceNotSupported => ext.Length > 0 ? $"Windows cannot play this {ext} file: a codec for it is missing on this PC, or the file is damaged." : "Windows cannot play this file.",
				MediaPlayerError.DecodingError => "The file is damaged, or it is stored in a way Windows has no decoder for.",
				MediaPlayerError.NetworkError => "The file cannot be reached.",
				_ => "Windows could not play this file (0x" + code.ToString("X8") + ")."
			});
		});
	}

	[System.Runtime.InteropServices.DllImport("winmm.dll", ExactSpelling = true)]
	private static extern uint waveOutGetNumDevs();

	private void OnEnded(MediaPlayer p, object e)
	{
		MediaPlaybackItem? item = _item;
		Tell(delegate
		{
			if (item != null && ReferenceEquals(item, _item))
			{
				Ended?.Invoke();
			}
		});
	}

	private void OnState(MediaPlaybackSession s, object e) => Tell(() => Changed?.Invoke());

	private void OnSize(MediaPlaybackSession s, object e)
	{
		(int w, int h) = ((int)s.NaturalVideoWidth, (int)s.NaturalVideoHeight);
		Tell(delegate
		{
			if (w > 0 && h > 0 && (w != W || h != H) && Ready)
			{
				(W, H, Video) = (w, h, true);
				Changed?.Invoke();
			}
		});
	}

	// ----- time

	internal bool Plays => !_over && _p.PlaybackSession.PlaybackState is MediaPlaybackState.Playing or MediaPlaybackState.Buffering;

	internal TimeSpan Duration => _over ? TimeSpan.Zero : _p.PlaybackSession.NaturalDuration is var d && d > TimeSpan.Zero && d < TimeSpan.FromDays(30.0) ? d : TimeSpan.Zero;

	// Where it is, or where it is going.
	internal TimeSpan Position => _over ? TimeSpan.Zero : _wanted ?? _going ?? _p.PlaybackSession.Position;

	internal void Play()
	{
		if (!_over)
		{
			_p.Play();
		}
	}

	internal void Pause()
	{
		if (!_over)
		{
			_p.Pause();
		}
	}

	private TimeSpan? _going, _wanted;

	private long _asked;

	// One after the other: while Windows looks for a place only the last wish is kept, so a slider that is dragged never piles them up.
	internal void Seek(TimeSpan to)
	{
		if (_over || !Ready)
		{
			return;
		}
		to = to < TimeSpan.Zero ? TimeSpan.Zero : Duration > TimeSpan.Zero && to > Duration ? Duration : to;
		if (_going != null && Environment.TickCount64 - _asked < 1500L)
		{
			_wanted = to;
			return;
		}
		(_going, _wanted, _asked) = (to, null, Environment.TickCount64);
		_p.PlaybackSession.Position = to;
	}

	private void OnSought(MediaPlaybackSession s, object e) => Tell(delegate
	{
		_going = null;
		if (_wanted is TimeSpan more)
		{
			_wanted = null;
			Seek(more);
			return;
		}
		Sought?.Invoke();
	});

	internal bool Seeking => _going != null || _wanted != null;

	internal double Rate
	{
		get => _over ? 1.0 : _p.PlaybackSession.PlaybackRate;
		set
		{
			if (!_over)
			{
				_p.PlaybackSession.PlaybackRate = value;
			}
		}
	}

	// Of this player alone; Windows' own volume and its devices are never touched.
	internal double Volume
	{
		set
		{
			if (!_over && !Silent)
			{
				_p.Volume = Math.Clamp(value, 0.0, 1.0);
			}
		}
	}

	internal bool Muted
	{
		set
		{
			if (!_over)
			{
				_p.IsMuted = value || Silent;
			}
		}
	}

	// ----- tracks

	private static string Language(string tag)
	{
		if (tag.Length == 0 || tag.Equals("und", StringComparison.OrdinalIgnoreCase))
		{
			return "";
		}
		try
		{
			string name = CultureInfo.GetCultureInfo(tag).EnglishName;
			return name.StartsWith("Unknown", StringComparison.Ordinal) ? tag : name;
		}
		catch (CultureNotFoundException)
		{
			return tag;
		}
	}

	private static string Name(string label, string language, int i, string what)
	{
		string l = Language(language);
		return label.Length > 0 && l.Length > 0 && !label.Contains(l, StringComparison.OrdinalIgnoreCase) ? l + " (" + label + ")" : label.Length > 0 ? label : l.Length > 0 ? l : what + " " + (i + 1);
	}

	internal List<Track> Sounds => _item == null ? new List<Track>() : _item.AudioTracks.Select((t, i) => new Track(Name(t.Label ?? "", t.Language ?? "", i, "Track"), i)).ToList();

	internal int Sound
	{
		get => _item?.AudioTracks.SelectedIndex ?? -1;
		set
		{
			if (_item != null && value >= 0 && value < _item.AudioTracks.Count)
			{
				_item.AudioTracks.SelectedIndex = value;
			}
		}
	}

	private static bool IsText(TimedMetadataTrack t) => t.TimedMetadataKind is TimedMetadataKind.Subtitle or TimedMetadataKind.Caption;

	internal List<Track> Texts => _item == null ? new List<Track>() : _item.TimedMetadataTracks.Select((t, i) => (t, i)).Where(x => IsText(x.t)).Select(x => new Track(Name(x.t.Label ?? "", x.t.Language ?? "", x.i, "Subtitles"), x.i)).ToList();

	internal int Text { get; private set; } = -1;

	internal Action? TextsChanged;

	private void OnTexts(MediaPlaybackItem i, Windows.Foundation.Collections.IVectorChangedEventArgs e) => Tell(() => TextsChanged?.Invoke());

	private TimedMetadataTrack? _shown;

	// -1: none of those in the file
	internal void Shows(int index)
	{
		if (_shown != null)
		{
			_shown.CueEntered -= OnCue;
			_shown.CueExited -= OnCueGone;
			try
			{
				_item?.TimedMetadataTracks.SetPresentationMode((uint)Text, TimedMetadataTrackPresentationMode.Disabled);
			}
			catch (Exception ex)
			{
				Logger.Log("Player: subtitles: " + ex.Message);
			}
			_shown = null;
		}
		Text = -1;
		if (_item != null && index >= 0 && index < _item.TimedMetadataTracks.Count)
		{
			_shown = _item.TimedMetadataTracks[index];
			Text = index;
			_shown.CueEntered += OnCue;
			_shown.CueExited += OnCueGone;
			_item.TimedMetadataTracks.SetPresentationMode((uint)index, TimedMetadataTrackPresentationMode.ApplicationPresented);
		}
	}

	private static string Said(IMediaCue c) => c is TimedTextCue t ? string.Join("\n", t.Lines.Select(l => l.Text)) : "";

	private void OnCue(TimedMetadataTrack t, MediaCueEventArgs e)
	{
		string text = Said(e.Cue);
		Tell(() => Cue?.Invoke(text, true));
	}

	private void OnCueGone(TimedMetadataTrack t, MediaCueEventArgs e)
	{
		string text = Said(e.Cue);
		Tell(() => Cue?.Invoke(text, false));
	}

	// What Windows' media panel shows.
	internal void Names(string title, string artist, string album, byte[]? picture)
	{
		if (_item == null)
		{
			return;
		}
		try
		{
			MediaItemDisplayProperties d = _item.GetDisplayProperties();
			d.Type = Video ? MediaPlaybackType.Video : MediaPlaybackType.Music;
			if (Video)
			{
				d.VideoProperties.Title = title;
			}
			else
			{
				(d.MusicProperties.Title, d.MusicProperties.Artist, d.MusicProperties.AlbumTitle) = (title, artist, album);
			}
			if (picture != null)
			{
				InMemoryRandomAccessStream s = new InMemoryRandomAccessStream();
				Stream to = s.AsStreamForWrite();   // (closing it would close the one below it)
				to.Write(picture);
				to.Flush();
				s.Seek(0uL);
				d.Thumbnail = RandomAccessStreamReference.CreateFromStream(s);
			}
			_item.ApplyDisplayProperties(d);
		}
		catch (Exception ex)
		{
			Logger.Log("Player: the media panel: " + ex.Message);
		}
	}

	internal (string Title, string Artist) QaNames => _item?.GetDisplayProperties() is { } d ? d.Type == MediaPlaybackType.Video ? (d.VideoProperties.Title, "") : (d.MusicProperties.Title, d.MusicProperties.Artist) : ("", "");

	public void Dispose()
	{
		if (_over)
		{
			return;
		}
		_turn++;
		_p.MediaOpened -= OnOpened;
		_p.MediaFailed -= OnFailed;
		_p.MediaEnded -= OnEnded;
		_p.PlaybackSession.PlaybackStateChanged -= OnState;
		_p.PlaybackSession.SeekCompleted -= OnSought;
		_p.PlaybackSession.NaturalVideoSizeChanged -= OnSize;
		if (_item != null)
		{
			_item.TimedMetadataTracksChanged -= OnTexts;
			Shows(-1);
		}
		_over = true;
		(MediaSource? source, _source, _item) = (_source, null, null);
		_p.Pause();
		_gone = Task.Run(delegate
		{
			// (a film takes 0.15 s to be taken apart; nobody waits for it)
			try
			{
				_p.Source = null;
				source?.Dispose();
				_p.Dispose();
			}
			catch (Exception ex)
			{
				Logger.Log("Player: the end: " + ex.Message);
			}
		});
	}
}
