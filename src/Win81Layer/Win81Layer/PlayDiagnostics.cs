#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using IRandomAccessStream = Windows.Storage.Streams.IRandomAccessStream;
using InMemoryRandomAccessStream = Windows.Storage.Streams.InMemoryRandomAccessStream;

namespace Win81Layer;

// --appstest <folder> play [all]: films and sounds made here (the sounds are silence), played without any sound. PLAY_ONLY=text,film,... does a part.
// It makes a dozen files and no more (see PhotosDiagnostics); with "all", for a virtual machine, the long list is made of files too.
internal static class PlayDiagnostics
{
	private static AppsDiagnostics.Test T = null!;

	private static string Here = "";

	private static readonly uint[] Colours = { 0xFFD02020, 0xFF20B030, 0xFF2040D0, 0xFFD0C020, 0xFFB030B0, 0xFF20B0C0, 0xFFE08020, 0xFF909090 };

	internal static void Run(AppsDiagnostics.Test t)
	{
		Rules(t);
		PlayEngine.Silent = true;   // before anything else: no sound, and nothing in Windows' media panel
		FileShell.QaQuiet = true;
		PlayPop.Qa = true;
		Here = Path.Combine(t.Out, "made");
		if (Directory.Exists(Here))
		{
			Directory.Delete(Here, recursive: true);   // (left by a run that was stopped)
		}
		Directory.CreateDirectory(Here);
		string only = Environment.GetEnvironmentVariable("PLAY_ONLY") ?? "";
		foreach ((string name, Action what) in new (string, Action)[] { ("text", Texts), ("make", Make), ("sound", Sounds), ("film", Film), ("list", Lists), ("bad", Bad), ("places", Places), ("full", Fulls), ("layout", Layouts), ("move", Moves), ("speed", Speed), ("extra", Extra), ("pictures", Shots) })
		{
			if (only.Length == 0 || only.Split(',').Contains(name) || name == "make")
			{
				Stopwatch sw = Stopwatch.StartNew();
				try
				{
					what();
				}
				catch (Exception ex)
				{
					T.Check(name, false, ex.ToString());
				}
				foreach (PlayWindow w in SmallApp.All<PlayWindow>().ToArray())
				{
					w.Close();
				}
				T.Note($"     ({name}: {sw.Elapsed.TotalSeconds:0.0} s)");
			}
		}
		PhotosDiagnostics.Sheet(T);
		try
		{
			Directory.Delete(Here, recursive: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			T.Check("all files are free in the end", false, ex.Message);
		}
	}

	// ----- what is decided, with numbers only: no file, no window, no sound, so this part may run on any PC

	internal static void Rules(AppsDiagnostics.Test t)
	{
		T = t;
		T.Check("player: the screen stays on for a film that is seen, for nothing else", PlayWindow.Needs(true, true, false) == (true, true) && PlayWindow.Needs(true, true, true) == (false, false) && PlayWindow.Needs(true, false, false) == (true, false) && PlayWindow.Needs(false, true, false) == (false, false) && PlayWindow.Needs(true, false, true) == (false, false));

		// Two screens, one above the other, and the bar over a film with its foot a little above or below their border. Windows gives a window
		// the scaling of the screen that most of it is on, and makes it larger or smaller by as much from its upper edge on.
		int cases = 0, most = 0, again = 0;
		List<string> wrong = new List<string>();
		foreach ((double above, double below) in new[] { (1.0, 1.0), (1.0, 1.25), (1.0, 1.5), (1.0, 2.0), (1.25, 1.5), (1.5, 2.5), (1.5, 1.0), (2.0, 1.0) })
		{
			foreach (double high in new[] { 40.0, 70.0, 110.0 })
			{
				foreach (double first in new[] { above, below })
				{
					for (int foot = -30; foot < 330; foot++)
					{
						double k = first;
						int top = 0, tall = 1;
						void Put(int t)
						{
							(top, tall) = (foot - t, t);
							double on = Math.Min(0, top + tall) - Math.Min(0, top) > Math.Max(0, top + tall) - Math.Max(0, top) ? above : below;
							if (on != k)
							{
								(tall, k) = ((int)Math.Round(tall * on / k), on);
							}
						}
						int High(double at) => (int)Math.Round(high * at);
						int times = PlayOver.Settles(() => k, High, Put);
						(cases, most, again) = (cases + 1, Math.Max(most, times), again + (times > 2 ? 1 : 0));
						double rests = k;
						bool right = top + tall == foot && tall >= High(k);
						Put(tall);
						if (!right || k != rests)
						{
							wrong.Add($"{above} above {below}, {high} high, foot {foot}: {tall} high at {k}, foot {top + tall}");
						}
					}
				}
			}
		}
		T.Check("player: the bar over a film comes to rest between two screens, with its foot where it belongs", wrong.Count == 0 && most <= 4 && again > 0, $"{cases} places, laid {most} times at most, {again} of them more than twice; {string.Join("; ", wrong.Take(3))}");
	}

	// ----- subtitles

	private static void Texts()
	{
		static string Said(string text) => string.Join(" / ", PlayText.Parse(text).Select(l => $"{l.From.TotalSeconds:0.###}-{l.To.TotalSeconds:0.###} {l.Text.Replace("\n", "|")}"));
		string plain = "1\r\n00:00:01,000 --> 00:00:02,500\r\nHello\r\nthere\r\n\r\n2\r\n00:01:00,040 --> 00:01:01,000\r\n<i>Away</i> {\\an8}& on\r\n";
		T.Check("an ordinary file", Said(plain) == "1-2.5 Hello|there / 60.04-61 Away & on", Said(plain));
		string odd = "\n\n00:00:01.5-->00:00:02\nno number\n2\n0:0:3,2 --> 0:0:2,9\nends before it begins\n\n\n3\n00:00:09,000 --> 00:00:10,000\nfirst\n\nsecond after an empty line\n\n4\nnonsense --> 12\nlost\n\n5\n00:00:05,000 --> 00:00:06,000\n\n6\n00:07,250 --> 00:08,000 position:50%\nno hours\n99";
		T.Check("a broken one", Said(odd) == "1.5-2 no number / 3.2-5.2 ends before it begins / 7.25-8 no hours|99 / 9-10 first|second after an empty line", Said(odd));
		T.Check("nothing in it", PlayText.Parse("").Count == 0 && PlayText.Parse("words only\n\nno times").Count == 0);
		const string greek = "\u039a\u03b1\u03bb\u03b7\u03bc\u03ad\u03c1\u03b1 \u03ba\u03cc\u03c3\u03bc\u03b5, \u03c4\u03b9 \u03ba\u03ac\u03bd\u03b5\u03b9\u03c2;", russian = "\u0414\u043e\u0431\u0440\u043e\u0435 \u0443\u0442\u0440\u043e, \u043a\u0430\u043a \u0434\u0435\u043b\u0430 \u0443 \u0442\u0435\u0431\u044f", french = "D\u00e9j\u00e0 vu, \u00e7a va tr\u00e8s bien merci beaucoup";
		List<string> wrong = new List<string>();
		foreach ((string name, Encoding e, string text) in new[] { ("UTF-8", new UTF8Encoding(false), greek), ("UTF-8 with a mark", new UTF8Encoding(true), greek), ("UTF-16", new UnicodeEncoding(false, true), greek), ("UTF-16 the other way round", new UnicodeEncoding(true, true), greek), ("UTF-16 without a mark", new UnicodeEncoding(false, false), french), ("Greek", CodePagesEncodingProvider.Instance.GetEncoding(1253)!, greek), ("Cyrillic", CodePagesEncodingProvider.Instance.GetEncoding(1251)!, russian), ("Western", CodePagesEncodingProvider.Instance.GetEncoding(1252)!, french) })
		{
			string all = $"1\r\n00:00:01,000 --> 00:00:02,000\r\n{text}\r\n\r\n2\r\n00:00:03,000 --> 00:00:04,000\r\n{text}\r\n";
			List<PlayText.Line> l = PlayText.Parse(PlayText.Decode(e.GetPreamble().Concat(e.GetBytes(all)).ToArray()));
			if (l.Count != 2 || l[0].Text != text)
			{
				wrong.Add(name + ": " + (l.Count > 0 ? l[0].Text : "nothing"));
			}
		}
		T.Check("encodings", wrong.Count == 0, string.Join("; ", wrong));
		List<PlayText.Line> two = PlayText.Parse("1\n00:00:01,000 --> 00:00:04,000\na\n\n2\n00:00:02,000 --> 00:00:03,000\nb\n");
		TimeSpan S(double s) => TimeSpan.FromSeconds(s);
		T.Check("what is said when", PlayText.At(two, S(0.5)) == ("", S(1)) && PlayText.At(two, S(1)) == ("a", S(2)) && PlayText.At(two, S(2.5)) == ("a\nb", S(3)) && PlayText.At(two, S(3)) == ("a", S(4)) && PlayText.At(two, S(4)) == ("", null));
		List<PlayText.Line> many = Enumerable.Range(0, 20000).Select(i => new PlayText.Line(S(i), S(i + 0.5), "x")).ToList();
		Stopwatch sw = Stopwatch.StartNew();
		for (int i = 0; i < 1000; i++)
		{
			PlayText.At(many, S(i * 19.0));
		}
		T.Check("found quickly among 20000", sw.Elapsed.TotalMilliseconds < 50.0, $"{sw.Elapsed.TotalMilliseconds * 1000.0 / 1000.0:0.0} us each");
	}

	// ----- making files

	// Silence, written by hand.
	private static byte[] Wav(double seconds, int rate = 44100, int bytes = 2)
	{
		int n = (int)(seconds * rate) * bytes;
		byte[] b = new byte[44 + n];
		"RIFF"u8.CopyTo(b);
		BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), 36 + n);
		"WAVEfmt "u8.CopyTo(b.AsSpan(8));
		BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(16), 16);
		BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(20), 1);
		BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(22), 1);
		BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(24), rate);
		BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(28), rate * bytes);
		BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(32), (short)bytes);
		BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(34), (short)(bytes * 8));
		"data"u8.CopyTo(b.AsSpan(36));
		BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(40), n);
		if (bytes == 1)
		{
			b.AsSpan(44).Fill(128);
		}
		return b;
	}

	private static string _film = "", _wav = "", _mp3 = "";

	private static void Make()
	{
		_wav = Path.Combine(Here, "Silence.wav");
		File.WriteAllBytes(_wav, Wav(8.0));
		byte[] quiet = Array.Empty<byte>();
		string music = Path.Combine(Here, "music"), films = Path.Combine(Here, "films");
		Directory.CreateDirectory(music);
		Directory.CreateDirectory(films);
		_film = Path.Combine(films, "Colours 2.mp4");
		_mp3 = Path.Combine(music, "01 Quiet.mp3");
		Task made = Task.Run(async () =>
		{
			StorageFolder to = await StorageFolder.GetFolderFromPathAsync(films);
			MediaComposition c = new MediaComposition();
			foreach (uint k in Colours)
			{
				c.Clips.Add(MediaClip.CreateFromColor(Windows.UI.Color.FromArgb(255, (byte)(k >> 16), (byte)(k >> 8), (byte)k), TimeSpan.FromSeconds(1.0)));
			}
			c.BackgroundAudioTracks.Add(await BackgroundAudioTrack.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(_wav)));
			MediaEncodingProfile p = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p);
			(p.Video.Width, p.Video.Height, p.Video.Bitrate) = (640u, 360u, 800_000u);
			TranscodeFailureReason why = await c.RenderToFileAsync(await to.CreateFileAsync("Colours 2.mp4", CreationCollisionOption.ReplaceExisting), MediaTrimmingPreference.Precise, p);
			if (why != TranscodeFailureReason.None)
			{
				throw new InvalidOperationException("the film: " + why);
			}
			using IRandomAccessStream from = await (await StorageFile.GetFileFromPathAsync(_wav)).OpenReadAsync();
			using InMemoryRandomAccessStream m = new InMemoryRandomAccessStream();
			PrepareTranscodeResult r = await new MediaTranscoder().PrepareStreamTranscodeAsync(from, m, MediaEncodingProfile.CreateMp3(AudioEncodingQuality.Medium));
			if (!r.CanTranscode)
			{
				throw new InvalidOperationException("the music: " + r.FailureReason);
			}
			await r.TranscodeAsync();
			quiet = new byte[m.Size];
			await m.GetInputStreamAt(0).AsStreamForRead().ReadExactlyAsync(quiet);
		});
		T.Until(() => made.IsCompleted, 30000);
		if (made.IsCompletedSuccessfully)
		{
			File.WriteAllBytes(_mp3, Tagged(quiet));
			File.WriteAllText(Path.ChangeExtension(_film, ".el.srt"), "1\n00:00:02,000 --> 00:00:03,000\nThird second\n\n2\n00:00:05,000 --> 00:00:06,000\nSixth\n");
		}
		T.Check("a film and a piece of music were made", made.IsCompletedSuccessfully, made.Exception?.InnerException?.Message ?? $"{new FileInfo(_film).Length / 1024} KB, {new FileInfo(_mp3).Length / 1024} KB");
	}

	// The beginning of a film, and something that is none.
	private static string Half()
	{
		string at = Path.Combine(Here, "list", "Track 3.mkv");
		if (!File.Exists(at))
		{
			Directory.CreateDirectory(Path.GetDirectoryName(at)!);
			File.WriteAllBytes(at, File.ReadAllBytes(_film).Take(3000).ToArray());
		}
		return at;
	}

	private static string Noise()
	{
		string at = Path.Combine(Here, "Holiday.mp4");
		if (!File.Exists(at))
		{
			File.WriteAllBytes(at, Enumerable.Range(0, 60000).Select(i => (byte)(i * 31 + i / 7)).ToArray());
		}
		return at;
	}

	// Title, artist, album and a picture in front of the music (ID3 2.3).
	private static byte[] Tagged(byte[] mp3)
	{
		MemoryStream all = new MemoryStream();
		void Put(string id, byte[] data)
		{
			all.Write(Encoding.ASCII.GetBytes(id));
			byte[] n = new byte[6];
			BinaryPrimitives.WriteInt32BigEndian(n, data.Length);
			all.Write(n);
			all.Write(data);
		}
		byte[] Words(string s) => new byte[] { 1, 0xFF, 0xFE }.Concat(Encoding.Unicode.GetBytes(s)).ToArray();
		Put("TIT2", Words("Evening over the hills"));
		Put("TPE1", Words("The Quiet Ones"));
		Put("TALB", Words("Nothing to hear"));
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xE8, 0xA0, 0x58), Color.FromRgb(0x50, 0x30, 0x60), 70.0), null, new Rect(0.0, 0.0, 500.0, 500.0));
			dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xFF, 0xE0, 0xA8)), null, new Point(330.0, 190.0), 62.0, 62.0);
			dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x38, 0x24, 0x40)), null, new Point(160.0, 560.0), 340.0, 220.0);
		}
		RenderTargetBitmap b = new RenderTargetBitmap(500, 500, 96.0, 96.0, PixelFormats.Pbgra32);
		b.Render(v);
		JpegBitmapEncoder e = new JpegBitmapEncoder();
		e.Frames.Add(BitmapFrame.Create(b));
		MemoryStream pic = new MemoryStream();
		e.Save(pic);
		Put("APIC", new byte[] { 0 }.Concat(Encoding.ASCII.GetBytes("image/jpeg")).Concat(new byte[] { 0, 3, 0 }).Concat(pic.ToArray()).ToArray());
		int size = (int)all.Length, skip = mp3.Length > 10 && mp3[0] == 'I' && mp3[1] == 'D' && mp3[2] == '3' ? 10 + (mp3[6] << 21 | mp3[7] << 14 | mp3[8] << 7 | mp3[9]) : 0;
		return new byte[] { (byte)'I', (byte)'D', (byte)'3', 3, 0, 0, (byte)(size >> 21 & 127), (byte)(size >> 14 & 127), (byte)(size >> 7 & 127), (byte)(size & 127) }.Concat(all.ToArray()).Concat(mp3.Skip(skip)).ToArray();
	}

	// ----- helpers

	private static PlayWindow Opened(string[] paths, double w = 940.0, double h = 620.0, bool wait = true)
	{
		PlayWindow p = new PlayWindow(paths);
		T.Show(p, w, h);
		if (wait)
		{
			T.Until(() => p.QaEngine is { Ready: true } || p.QaTrouble.Length > 0, 10000);
			if (paths.Length == 1 && paths[0] == _film)
			{
				T.Until(() => p.QaEngine is not { Ready: true } or { Plays: true }, 800);   // (it starts by itself a moment later)
			}
		}
		return p;
	}

	// The window as Windows shows it, film and all.
	private static BitmapSource? Real(nint h)
	{
		GetClientRect(h, out Box b);
		if (b.Right < 2 || b.Bottom < 2)
		{
			return null;
		}
		nint screen = GetDC(0), dc = CreateCompatibleDC(screen), bmp = CreateCompatibleBitmap(screen, b.Right, b.Bottom), old = SelectObject(dc, bmp);
		try
		{
			if (!PrintWindow(h, dc, 3))   // what is inside, as the compositor has it
			{
				return null;
			}
			BitmapSource s = Imaging.CreateBitmapSourceFromHBitmap(bmp, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
			s.Freeze();
			return s;
		}
		finally
		{
			SelectObject(dc, old);
			DeleteObject(bmp);
			DeleteDC(dc);
			ReleaseDC(0, screen);
		}
	}

	private static BitmapSource? Real(Window w) => Real(new WindowInteropHelper(w).Handle);

	private static uint At(BitmapSource? b, double x, double y)
	{
		if (b == null)
		{
			return 0u;
		}
		uint[] one = new uint[1];
		new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0.0).CopyPixels(new Int32Rect(Math.Clamp((int)(x * b.PixelWidth), 0, b.PixelWidth - 1), Math.Clamp((int)(y * b.PixelHeight), 0, b.PixelHeight - 1), 1, 1), one, 4, 0);
		return one[0] | 0xFF000000u;
	}

	// Which second of the film is seen in the middle of it; -1: none of them
	private static int Second(PlayWindow w)
	{
		uint c = At(Real(w), 0.35, 0.45);
		for (int i = 0; i < Colours.Length; i++)
		{
			if (Enumerable.Range(0, 3).All(k => Math.Abs((int)(c >> k * 8 & 255) - (int)(Colours[i] >> k * 8 & 255)) < 26))
			{
				return i;
			}
		}
		return -1;
	}

	private static bool Free(string path)
	{
		try
		{
			using FileStream f = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
			return true;
		}
		catch (IOException)
		{
			return false;
		}
	}

	// What this thread and the whole program use while "what" goes on, in ms of one processor, and which threads it is.
	private static (double Mine, double All, string Who) Cpu(Action what)
	{
		static Dictionary<int, double> Each()
		{
			Dictionary<int, double> all = new Dictionary<int, double>();
			using Process me = Process.GetCurrentProcess();
			foreach (ProcessThread t in me.Threads)
			{
				try
				{
					all[t.Id] = t.TotalProcessorTime.TotalMilliseconds;
				}
				catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
				{
					// (it has ended meanwhile)
				}
			}
			return all;
		}
		static string Named(int id)
		{
			nint t = OpenThread(0x1000, false, id);
			if (t == 0)
			{
				return "ended";
			}
			string name = GetThreadDescription(t, out nint at) >= 0 && at != 0 ? Marshal.PtrToStringUni(at) ?? "" : "";
			LocalFree(at);
			CloseHandle(t);
			return name.Length > 0 ? name : "no name";
		}
		Dictionary<int, double> before = Each();
		QueryThreadCycleTime(-2, out ulong c0);
		what();
		QueryThreadCycleTime(-2, out ulong c1);
		List<(int Id, double Ms)> used = Each().Select(t => (t.Key, t.Value - before.GetValueOrDefault(t.Key))).Where(static t => t.Item2 > 0.0).OrderByDescending(static t => t.Item2).ToList();
		return ((c1 - c0) / (Mhz * 1000.0), used.Sum(static t => t.Ms), string.Join(", ", used.Take(4).Select(t => $"{t.Ms:0} ms {(t.Id == GetCurrentThreadId() ? "the window" : Named(t.Id))}")));
	}

	// The same much finer: in hundredths of one core, by what the processor itself counted.
	private static double Cycles(int ms)
	{
		QueryProcessCycleTime(-1, out ulong c0);
		long t0 = Stopwatch.GetTimestamp();
		T.Rest(ms);
		QueryProcessCycleTime(-1, out ulong c1);
		return (c1 - c0) / (Stopwatch.GetElapsedTime(t0).TotalSeconds * Mhz * 1e6) * 100.0;
	}

	private static double Mhz => Convert.ToDouble(Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", 3600), System.Globalization.CultureInfo.InvariantCulture);

	// ----- the checks

	private static void Sounds()
	{
		PlayWindow w = Opened(new[] { _mp3 }, wait: false);
		T.Until(() => w.QaEngine is { Ready: true } && w.QaFacts != null, 10000);
		PlayEngine e = w.QaEngine!;
		T.Check("no sound in the tests", e.Player.IsMuted && e.Player.Volume == 0.0 && !e.Player.CommandManager.IsEnabled);
		T.Check("music: length and what it is", Math.Abs(e.Duration.TotalSeconds - 8.0) < 0.2 && !e.Video && w.QaFacts is { Title: "Evening over the hills", Artist: "The Quiet Ones", Album: "Nothing to hear", Shown: not null } && w.Title == "Evening over the hills", $"{e.Duration.TotalSeconds:0.00} s; {w.QaFacts?.Title}, {w.QaFacts?.Artist}, {w.QaFacts?.Album}, picture {w.QaFacts?.Picture?.Length / 1024} KB");
		T.Check("for Windows' media panel", e.QaNames == ("Evening over the hills", "The Quiet Ones"), e.QaNames.ToString());
		T.Until(() => e.Position.TotalSeconds > 0.3, 4000);
		T.Check("it plays at once", e.Plays && e.Position.TotalSeconds > 0.3 && w.QaTicks, w.QaTime);
		w.QaPress(Key.Space);
		T.Until(() => !e.Plays);
		T.Rest(150);
		TimeSpan at = e.Position;
		T.Rest(400);
		T.Check("it stands still", e.Position == at && !w.QaTicks, e.Position.ToString());
		w.QaPress(Key.Right);
		T.Until(() => !e.Seeking);
		T.Check("five seconds on", Math.Abs((e.Position - at).TotalSeconds - 5.0) < 0.06, (e.Position - at).TotalSeconds.ToString("0.000"));
		for (int i = 0; i < 40; i++)
		{
			w.Drag(i / 50.0, still: true);
		}
		w.Drag(0.25, still: false);
		T.Until(() => !e.Seeking);
		T.Rest(100);
		T.Check("a knob that is pulled about ends where it was left", Math.Abs(e.Position.TotalSeconds - 2.0) < 0.08, e.Position.TotalSeconds.ToString("0.000"));
		w.SetVolume(0.4);
		T.Check("the volume is kept, and still no sound", AppsKept.Get("play.volume") == "0.4" && e.Player.IsMuted && e.Player.Volume == 0.0);
		// fast: the same stretch in half the time
		foreach (double rate in new[] { 2.0, 0.5 })
		{
			e.Seek(TimeSpan.FromSeconds(1.0));
			T.Until(() => !e.Seeking);
			w.SetRate(rate);
			e.Play();
			T.Until(() => e.Position.TotalSeconds > 1.3);
			(TimeSpan p0, long t0) = (e.Position, Stopwatch.GetTimestamp());
			T.Rest(1000);
			double real = (e.Position - p0).TotalSeconds / Stopwatch.GetElapsedTime(t0).TotalSeconds;
			T.Check("speed " + rate, Math.Abs(real - rate) < rate * 0.12, real.ToString("0.00"));
		}
		w.SetRate(1.0);
		e.Pause();
		w.Close();
		T.Until(() => Free(_mp3), 3000);
		T.Check("closed: the music is free", Free(_mp3));
	}

	private static void Film()
	{
		PlayWindow w = Opened(new[] { _film });
		PlayEngine e = w.QaEngine!;
		T.Check("a film", e.Video && (e.W, e.H) == (640, 360) && Math.Abs(e.Duration.TotalSeconds - 8.0) < 0.15, $"{e.W} x {e.H}, {e.Duration.TotalSeconds:0.00} s; {w.QaTrouble}");
		T.Check("its surface", w.QaSurface is { Window: not 0, Trouble: null }, w.QaSurface?.Trouble ?? "");
		T.Until(() => Second(w) >= 0, 4000);
		T.Check("it is seen", Second(w) >= 0, $"{At(Real(w), 0.35, 0.45):X8}");
		w.QaPress(Key.Space);
		T.Until(() => !e.Plays);
		List<string> wrong = new List<string>();
		double most = 0.0;
		foreach (double s in new[] { 2.5, 6.1, 0.2, 4.96, 5.04, 7.5, 3.3 })
		{
			long t0 = Stopwatch.GetTimestamp();
			e.Seek(TimeSpan.FromSeconds(s));
			T.Until(() => !e.Seeking, 3000);
			most = Math.Max(most, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
			T.Until(() => Second(w) == (int)s, 800);
			if (Second(w) != (int)s || Math.Abs(e.Position.TotalSeconds - s) > 0.045)
			{
				wrong.Add($"{s}: at {e.Position.TotalSeconds:0.000}, second {Second(w)} is seen");
			}
		}
		T.Check("seeking finds the exact place", wrong.Count == 0, string.Join("; ", wrong) + $" {most:0} ms at most");
		BitmapSource? whole = Real(w);
		Rect area = w.QaFilm;
		double fits = Math.Min(area.Width / 640.0, area.Height / 360.0), up = area.Y + (area.Height - 360.0 * fits) / 2.0;
		uint Dot(double y) => At(whole, 0.5, y / whole!.PixelHeight) & 0xFFFFFF;
		T.Check("from edge to edge below the bar, in proportion", area.X == 0.0 && area.Width == w.ActualWidth && area.Bottom == w.ActualHeight && (At(whole, 0.002, 0.45) & 0xFFFFFF) != 0u && (At(whole, 0.997, 0.45) & 0xFFFFFF) != 0u && Dot(up - 4.0) == 0u && Dot(up + 4.0) != 0u && Dot(up + 360.0 * fits - 4.0) != 0u && Dot(up + 360.0 * fits + 4.0) == 0u, $"{area}, the film from {up:0.#} to {up + 360.0 * fits:0.#}");
		// (not by what the whole program uses: the runtime makes its code faster and clears its memory on threads of its own, just when nothing
		// else is going on, and on a busy PC that falls into these 1.5 s)
		(double Pieces, string What) asks = default;
		(double mine, double whole_, string who) = Cpu(() => asks = QuietCount.During(100, 1400));
		T.Check("nothing is done while it stands still", asks.Pieces < 20.0 && mine < 40.0 && !w.QaTicks, $"{asks.Pieces:0} pieces of work a second ({asks.What}), {mine:0.0} ms of a processor in 1.5 s; the whole program {whole_:0} ms: {who}");

		// subtitles beside it
		e.Seek(TimeSpan.FromSeconds(2.4));
		T.Until(() => w.QaSaid == "Third second", 2000);
		T.Check("the subtitles beside it", w.QaSaid == "Third second" && w.QaWords is { IsVisible: true }, w.QaSaid);
		if (w.QaWords is { } words)
		{
			Rect at = new Rect(w.Left, w.Top, w.ActualWidth, w.ActualHeight);
			T.Check("they lie in the film and take no clicks", at.Contains(new Rect(words.Left, words.Top, words.ActualWidth, words.ActualHeight)) && !words.IsActive, $"{words.Left:0},{words.Top:0} {words.ActualWidth:0} x {words.ActualHeight:0}");
			double before = words.Left;
			w.Left += 40.0;
			T.Rest(50);
			T.Check("and go with the window", Math.Abs(words.Left - before - 40.0) < 1.0);
			T.Check("they lie where the film is, dot for dot", Lies(words, w), $"{At(words)} in {w.QaFilmAt}");
		}

		// the controls over it: how loud it is, also while the small pane is shut; and a click in them means the player
		T.Until(() => w.QaOver is { IsVisible: true });
		w.SetVolume(0.8);
		for (int i = 0; i < 3; i++)
		{
			w.QaPress(Key.Down);
		}
		double low = w.QaBar!.Volume.At;
		w.QaBar.Loud.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, 120) { RoutedEvent = Mouse.MouseWheelEvent });
		T.Check("its volume is shown in steps as well", Math.Abs(low - 0.65) < 0.001 && Math.Abs(w.QaBar.Volume.At - w.QaVolume) < 0.001 && w.QaVolume > 0.66, $"{low:0.00}, then {w.QaBar.Volume.At:0.00} of {w.QaVolume:0.00}");
		PlaySlider slider = new PlaySlider(new PhotosGlass(w.L), "Volume", static (_, _) => { }) { At = 0.8 };
		slider.At = 0.79;
		T.Check("a slider nobody has seen yet takes every value", slider.At == 0.79);
		if (w.QaOver is { } bars && !w.IsActive)
		{
			int front = 0;
			PlayOver.QaFront = () => front++;
			static void Press(PlayOver o) => ((UIElement)o.Content).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });
			Press(bars);
			int once = front;
			if (w.QaWords != null) { Press(w.QaWords); }
			PlayOver.QaFront = null;
			T.Check("a click in the controls brings the player to the front, the words do not", once == 1 && front == 1, $"{once} {front}");
			T.Check("the controls lie where the film is, dot for dot", Lies(bars, w), $"{At(bars)} in {w.QaFilmAt}");
		}
		if (Real(w) is BitmapSource real)
		{
			PhotosDiagnostics.Shot(T, real, "real");
		}
		e.Seek(TimeSpan.FromSeconds(3.5));
		T.Until(() => w.QaSaid.Length == 0, 2000);
		T.Check("and go when they are over", w.QaSaid.Length == 0 && w.QaWords is not { IsVisible: true });

		// another look while it plays
		e.Play();
		SmallApp.Restyle();
		T.Rest(300);
		T.Check("another look in the middle of a film", e.Plays && Second(w) >= 0, Second(w).ToString());
		if (T.More.Contains("all"))   // (a window that goes down and comes back takes the keyboard: only in a virtual machine)
		{
			bool on = StayOn.Now;
			w.WindowState = WindowState.Minimized;
			T.Rest(200);
			bool off = !StayOn.Now && e.Plays && !w.QaTicks;
			w.WindowState = WindowState.Normal;
			T.Rest(200);
			T.Check("down on the bar a film is only listened to: the screen may go off", on && off && StayOn.Now && e.Plays, $"{on} {off} {StayOn.Now}, plays {e.Plays}");
		}
		e.Pause();
		e.Seek(TimeSpan.FromSeconds(0.8));
		T.Until(() => e is { Plays: false, Seeking: false });
		SmallApp.Restyle();
		T.Rest(300);
		T.Until(() => w.QaOver is { IsVisible: true });
		T.Check("new controls know where a film stands", Math.Abs(w.QaBar!.Time.At - 0.1) < 0.01, w.QaBar.Time.At.ToString("0.000"));

		// a screen with another scaling (as far as one screen can show it: the window is told so, what lies over it is not)
		PlayBar old = w.QaBar;
		DpiScale was = VisualTreeHelper.GetDpi(w);
		VisualTreeHelper.SetRootDpi(w, new DpiScale(was.DpiScaleX * 1.5, was.DpiScaleY * 1.5));
		T.Rest(300);
		T.Until(() => w.QaOver is { IsVisible: true });
		w.QaOver?.Lie();
		bool there = w.QaOver is { } o2 && Lies(o2, w);
		T.Check("on a screen with another scaling: drawn anew, and the controls are where the film is", w.QaBar != old && there, $"{w.QaBar != old}, {(w.QaOver is { } o3 ? At(o3) : default)} in {w.QaFilmAt}");
		VisualTreeHelper.SetRootDpi(w, was);
		T.Rest(300);
		e.Play();
		T.Until(() => e.Plays);

		// to the end
		w.QaRepeat("");
		bool ended = false;
		w.QaCame = what => ended |= what == "ended";
		e.Seek(TimeSpan.FromSeconds(7.6));
		T.Until(() => ended, 5000);
		T.Rest(150);
		T.Check("at the end it stops", ended && !e.Plays && !w.QaTicks, w.QaTime);
		w.QaPress(Key.Space);
		T.Until(() => e.Plays && e.Position.TotalSeconds is > 0.05 and < 2.0, 3000);
		T.Check("and begins again", e.Plays && e.Position.TotalSeconds < 2.0, e.Position.ToString());
		ended = false;
		w.QaRepeat("one");
		e.Seek(TimeSpan.FromSeconds(7.6));
		T.Until(() => ended, 5000);
		T.Until(() => e.Plays && e.Position.TotalSeconds < 2.0, 3000);
		T.Check("over and over", e.Plays && e.Position.TotalSeconds < 2.0, e.Position.ToString());
		w.QaRepeat("");
		WeakReference held = new WeakReference(e);
		e = null!;
		double close = Ms(w.Close);
		T.Until(() => Free(_film), 3000);
		T.Check("closed: the film is free", Free(_film), $"closing took {close:0} ms");
	}

	private static Rect At(Window w)
	{
		GetWindowRect(new WindowInteropHelper(w).Handle, out Box b);
		return new Rect(b.Left, b.Top, b.Right - b.Left, b.Bottom - b.Top);
	}

	// As wide as the film and at its foot, in real pixels.
	private static bool Lies(PlayOver o, PlayWindow w)
	{
		(Rect at, Rect film) = (At(o), w.QaFilmAt);
		return Math.Abs(at.Left - film.Left) < 1.0 && Math.Abs(at.Right - film.Right) < 1.0 && Math.Abs(at.Bottom - film.Bottom) < 1.0 && at.Top > film.Top - 1.0 && at.Height > 20.0 && Math.Abs(o.ActualHeight * VisualTreeHelper.GetDpi(o).DpiScaleY - at.Height) < 1.5;
	}

	private static double Ms(Action act)
	{
		long t0 = Stopwatch.GetTimestamp();
		act();
		return Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
	}

	private static void Lists()
	{
		string dir = Path.Combine(Here, "list");
		Directory.CreateDirectory(dir);
		foreach (string n in new[] { "Track 10.wav", "Track 2.wav", "track 1.wav" })
		{
			File.WriteAllBytes(Path.Combine(dir, n), Wav(1.2, 8000, 1));
		}
		Half();
		File.WriteAllText(Path.Combine(dir, "notes.txt"), "x");
		PlayWindow w = Opened(new[] { Path.Combine(dir, "Track 2.wav") });
		T.Until(() => w.QaAll.Count > 1);
		T.Check("the others of its kind in its folder", string.Join("|", w.QaAll.Select(Path.GetFileName)) == "track 1.wav|Track 2.wav|Track 10.wav", string.Join("|", w.QaAll.Select(Path.GetFileName)));
		T.Until(() => w.QaPath.EndsWith("Track 10.wav") && w.QaEngine!.Plays, 6000);
		T.Check("the next one follows by itself", w.QaPath.EndsWith("Track 10.wav"), w.Title);
		T.Until(() => !w.QaEngine!.Plays && w.QaEngine.Position.TotalSeconds > 1.0, 6000);
		T.Check("after the last one it is quiet", w.QaPath.EndsWith("Track 10.wav") && !w.QaEngine!.Plays);
		w.QaPress(Key.PageDown);
		T.Until(() => w.QaPath.EndsWith("track 1.wav") && w.QaEngine!.Ready, 4000);
		T.Check("asked for: the first one again", w.QaPath.EndsWith("track 1.wav"));
		w.QaRepeat("all");
		w.QaPress(Key.PageUp);
		T.Until(() => w.QaPath.EndsWith("Track 10.wav") && w.QaEngine!.Ready, 4000);
		T.Until(() => w.QaPath.EndsWith("track 1.wav"), 6000);
		T.Check("the whole list over and over", w.QaPath.EndsWith("track 1.wav"), w.QaPath);
		w.QaRepeat("");
		w.QaEngine?.Pause();
		w.Take(new[] { dir });
		T.Until(() => w.QaAll.Count == 4, 4000);
		T.Check("a folder that is dropped", string.Join("|", w.QaAll.Select(Path.GetFileName)) == "track 1.wav|Track 2.wav|Track 3.mkv|Track 10.wav", string.Join("|", w.QaAll.Select(Path.GetFileName)));
		w.SetShuffle(true);
		T.Check("shuffled: each of them once, this one first", w.QaOrder.OrderBy(i => i).SequenceEqual(Enumerable.Range(0, 4)) && w.QaAll[w.QaOrder[0]] == w.QaPath, string.Join(",", w.QaOrder));
		w.SetShuffle(false);
		w.Take(new[] { Path.Combine(dir, "Track 10.wav"), Path.Combine(dir, "track 1.wav") });
		T.Until(() => w.QaAll.Count == 2, 4000);
		T.Check("several files: these, as they were given", w.QaPath.EndsWith("Track 10.wav") && w.QaAll[1].EndsWith("track 1.wav"));
		w.List();
		w.UpdateLayout();
		T.Check("the list", w.QaRows is { ActualHeight: > 100.0 });
		w.List();
		w.Close();
		T.Until(() => w.QaEngine == null);
		string many = Path.Combine(Here, "many");
		AppsKept.Set("play.list", "1");
		if (T.More.Contains("all"))
		{
			Directory.CreateDirectory(many);
			byte[] one = Wav(0.5, 8000, 1);
			for (int i = 1; i <= 800; i++)
			{
				File.WriteAllBytes(Path.Combine(many, $"Song {i}.wav"), one);
			}
			w = Opened(new[] { Path.Combine(many, "Song 400.wav") });
		}
		else
		{
			w = Opened(Enumerable.Range(1, 800).Select(i => i == 1 ? _wav : Path.Combine(many, $"Song {i}.wav")).ToArray());   // (the first one is there, and it is the one that plays)
		}
		w.QaEngine?.Pause();
		T.Until(() => w.QaAll.Count == 800);
		w.Rested();
		T.Check("800 in the list: only what is seen is drawn", w.QaRows is { QaDrawn: > 5 and < 40 }, w.QaRows?.QaDrawn.ToString() ?? "no list");
		AppsKept.Set("play.list", null);
		w.Close();
	}

	private static void Rested(this PlayWindow w)
	{
		w.UpdateLayout();
		T.Rest(120);
	}

	private static void Bad()
	{
		string empty = Path.Combine(Here, "empty.mp4"), noise = Noise(), half = Half();
		File.WriteAllBytes(empty, Array.Empty<byte>());
		List<string> said = new List<string>();
		foreach (string p in new[] { empty, noise, half, Path.Combine(Here, "not there.mp3") })
		{
			PlayWindow w = Opened(new[] { p }, 700.0, 480.0);
			said.Add(w.QaTrouble);
			if (p == empty)
			{
				T.Until(() => w.QaAll.Count == 2);
				T.Rest(60);
				T.Check("from one that cannot be played one can go on to the next", w.QaAll.Count == 2 && w.QaTrouble.Length > 0 && w.QaBarAt is { IsVisible: true } && w.QaBar!.On.IsEnabled, $"{w.QaAll.Count} {w.QaTrouble} {w.QaBarAt?.IsVisible} {w.QaBar?.On.IsEnabled}");
			}
			if (p == noise)
			{
				w.Take(new[] { _mp3 });
				T.Until(() => w.QaEngine is { Ready: true }, 6000);
				T.Check("after a broken one another one plays", w.QaTrouble.Length == 0 && w.QaEngine!.Ready);
			}
			w.Close();
		}
		T.Check("what cannot be played is told in words", said.All(s => s.Length > 10), string.Join(" / ", said));
		T.Check("names of codecs", PlayEngine.Codec("HEVC") == "HEVC (H.265)" && PlayEngine.Codec("{00002001-0000-0010-8000-00AA00389B71}") == "DTS" && PlayEngine.Codec("{12345678-0000-0010-8000-00AA00389B71}").StartsWith("a kind"));
		// closed before it was ready
		PlayWindow quick = new PlayWindow(new[] { _film });
		T.Show(quick, 700.0, 480.0);
		quick.Close();
		T.Until(() => Free(_film), 4000);
		T.Check("closed before it was ready", Free(_film));
	}

	private static void Places()
	{
		string dir = Path.Combine(Here, "long");
		Directory.CreateDirectory(dir);
		string talk = Path.Combine(dir, "Talk.wav");
		File.WriteAllBytes(talk, Wav(780.0, 8000, 1));
		PlayWindow w = Opened(new[] { talk });
		PlayEngine e = w.QaEngine!;
		e.Seek(TimeSpan.FromSeconds(300.0));
		T.Until(() => !e.Seeking);
		w.Close();
		T.Check("where one stopped is kept", w.QaPlaces.Contains("Talk.wav<300"), w.QaPlaces);
		w = Opened(new[] { talk });
		T.Until(() => w.QaEngine!.Position.TotalSeconds > 290.0 && w.QaNoted != null, 3000);
		if (w.QaNoted != null)
		{
			PhotosDiagnostics.Shot(T, T.Shot(w.QaNoted), "note");
		}
		T.Check("and it goes on there", w.QaEngine!.Position.TotalSeconds is > 299.0 and < 306.0, w.QaEngine.Position + (w.QaNoted != null ? ", and says so" : ", and says nothing"));
		w.QaEngine.Seek(TimeSpan.FromSeconds(770.0));
		T.Until(() => !w.QaEngine.Seeking);
		w.Close();
		T.Check("one that was heard to the end begins anew", w.QaPlaces.Length == 0, w.QaPlaces);
	}

	private static void Fulls()
	{
		PhotosFull.QaScreen = new System.Drawing.Rectangle(-9000, -7000, 1600, 900);
		try
		{
			PlayWindow w = Opened(new[] { _film });
			PlayEngine e = w.QaEngine!;
			w.QaPress(Key.Space);
			T.Until(() => !e.Plays);
			e.Seek(TimeSpan.FromSeconds(2.5));
			T.Until(() => w.QaSaid.Length > 0);
			(double W, double H) was = (w.ActualWidth, w.ActualHeight);
			w.QaPress(Key.F);
			T.Rest(250);
			nint h = new WindowInteropHelper(w).Handle;
			BitmapSource? b = Real(w);
			T.Check("full screen: the film and nothing else", w.QaFull && PhotosFull.Has(h) && b is { PixelWidth: 1600, PixelHeight: 900 } && Second(w) == 2 && At(b, 0.01, 0.01) == At(b, 0.99, 0.99) && (At(b, 0.01, 0.01) & 0xFF) > 150u, $"{b?.PixelWidth} x {b?.PixelHeight}, corners {At(b, 0.01, 0.01):X8} {At(b, 0.99, 0.99):X8}");
			T.Check("with its bar above it", w.QaOver is { IsVisible: true, Topmost: true, IsActive: false });
			if (b != null)
			{
				PhotosDiagnostics.Shot(T, b, "full");
			}
			if (w.QaOver != null)
			{
				PhotosDiagnostics.Shot(T, T.Shot(w.QaOver), "full-bar");
			}
			if (w.QaWords != null)
			{
				PhotosDiagnostics.Shot(T, T.Shot(w.QaWords), "full-words");
			}
			T.Until(() => w.QaOver is { IsVisible: false }, 4000);
			T.Check("the bar goes after a while", w.QaOver is { IsVisible: false });
			SmallApp.Restyle();
			T.Rest(200);
			T.Check("another look in full screen", w.QaFull && Second(w) == 2, Second(w).ToString());
			w.QaPress(Key.Escape);
			T.Rest(250);
			T.Check("and back", !w.QaFull && !w.Topmost && !PhotosFull.Has(h) && Math.Abs(w.ActualWidth - was.W) < 1.0 && Math.Abs(w.ActualHeight - was.H) < 1.0 && Second(w) == 2, $"{w.ActualWidth:0} x {w.ActualHeight:0}, second {Second(w)}");
			w.Small();
			T.Rest(200);
			T.Check("a small window on top", w.Topmost && Math.Abs(w.ActualWidth - 400.0) < 1.0 && Second(w) == 2, $"{w.ActualWidth:0} x {w.ActualHeight:0}");
			if (Real(w) is BitmapSource s)
			{
				PhotosDiagnostics.Shot(T, s, "small");
			}
			w.QaPress(Key.Escape);
			T.Rest(100);
			T.Check("and large again", !w.Topmost && Math.Abs(w.ActualWidth - was.W) < 1.0);
			w.Full();
			w.Close();
			T.Check("closed while it fills the screen", !PhotosFull.Has(h));
		}
		finally
		{
			PhotosFull.QaScreen = null;
		}
	}

	// Where everything stands, in every style and four sizes, with the list and without it: nothing lies on anything else, and what
	// floats has the same distance to the edges.
	private static void Layouts()
	{
		List<string> over = new List<string>(), gaps = new List<string>();
		MotionMode moved = Motion.Mode;
		Motion.Mode = MotionMode.Off;
		foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 })
		{
			ShellStyle.ForTest = FilesLook.ForTest = kind;
			try
			{
				foreach (string path in new[] { _mp3, _film })
				{
					PlayWindow w = new PlayWindow(new[] { path }, kind, false);
					T.Show(w, 940.0, 620.0);
					T.Until(() => w.QaEngine is { Ready: true } && w.QaFacts != null, 8000);
					w.QaEngine!.Pause();
					T.Until(() => !w.QaEngine.Plays);
					foreach ((double x, double y) in new[] { (400.0, 320.0), (520.0, 360.0), (940.0, 620.0), (1920.0, 1032.0) })
					{
						(w.Width, w.Height) = (x, y);
						foreach (bool list in new[] { false, true })
						{
							if (list != (w.QaRows != null)) { w.List(); }
							w.UpdateLayout();
							T.Rest(20);
							string what = $"{kind} {(path == _film ? "film" : "music")} {x:0}x{y:0}{(list ? " list" : "")}";
							List<(string Name, Rect At)> all = w.QaParts().ToList();
							foreach ((string Name, Rect At) one in all)
							{
								if (one.At.Left < -0.5 || one.At.Top < -0.5 || one.At.Right > w.ActualWidth + 0.5 || one.At.Bottom > w.ActualHeight + 0.5)
								{
									over.Add($"{what}: {one.Name} leaves the window ({one.At})");
								}
							}
							for (int i = 0; i < all.Count; i++)
							{
								for (int j = i + 1; j < all.Count; j++)
								{
									Rect both = Rect.Intersect(all[i].At, all[j].At);
									if (!both.IsEmpty && both.Width > 0.6 && both.Height > 0.6)
									{
										over.Add($"{what}: {all[i].Name} ({all[i].At}) on {all[j].Name} ({all[j].At})");
									}
								}
							}
							foreach (PlayPop pop in new[] { w.QaBar!.Speeds, w.QaBar.Louder })
							{
								if (pop == w.QaBar.Speeds && !w.QaBar.Speed.IsVisible) { continue; }
								pop.Show();
								Window inside = Window.GetWindow(w.QaBar);
								if (pop.QaAt(inside) is var at && (at.Left < 11.0 || at.Right > inside.ActualWidth - 11.0))
								{
									over.Add($"{what}: a small pane from {at.Left:0} to {at.Right:0} of {inside.ActualWidth:0}");
								}
							}
							Rect bar = all.FirstOrDefault(static p => p.Name == "the controls").At, rows = all.FirstOrDefault(static p => p.Name == "the list").At;
							if (bar.Width <= 0.0)
							{
								gaps.Add($"{what}: no controls");
							}
							else if (kind is StyleKind.Mac or StyleKind.Windows11)
							{
								double left = bar.Left, right = (rows.Width > 0.0 && rows.Top < bar.Bottom && rows.Bottom > bar.Top ? rows.Left : w.ActualWidth) - bar.Right, foot = w.ActualHeight - bar.Bottom;
								if (Math.Abs(left - right) > 1.0 || left < 11.5 || Math.Abs(foot - 12.0) > 0.5 || rows.Width > 0.0 && Math.Abs(w.ActualWidth - rows.Right - 12.0) > 0.5)
								{
									gaps.Add($"{what}: left {left:0.#}, right {right:0.#}, foot {foot:0.#}, list {w.ActualWidth - rows.Right:0.#}");
								}
							}
							if (path == _mp3 && all.FirstOrDefault(static p => p.Name == "the picture").At is { Width: > 0.0 } cover)
							{
								Rect text = all.First(static p => p.Name == "the words").At, two = Rect.Union(cover, text);
								double right = rows.Width > 0.0 ? rows.Left : w.ActualWidth;
								if (Math.Abs(two.Left - (right - two.Right)) > 2.0)
								{
									gaps.Add($"{what}: the album from {two.Left:0.#} to {two.Right:0.#} of {right:0.#}");
								}
							}
						}
					}
					w.Close();
				}
			}
			finally
			{
				(ShellStyle.ForTest, FilesLook.ForTest) = (null, null);
			}
		}
		Motion.Mode = moved;
		AppsKept.Set("play.list", null);
		T.Check("nothing lies on anything else, nothing leaves the window", over.Count == 0, string.Join("; ", over.Take(8)));
		T.Check("equal distances", gaps.Count == 0, string.Join("; ", gaps.Take(8)));
	}

	// The controls come with the pointer and go; the album grows and shrinks; the sign in the list costs next to nothing.
	private static void Moves()
	{
		MotionMode moved = Motion.UserMode;
		bool calm = Motion.CalmOverride;
		(Motion.Mode, Motion.CalmOverride, PlayWindow.QaHides) = (MotionMode.Authentic, false, 500.0);
		try
		{
			Moving();
		}
		finally
		{
			(Motion.Mode, Motion.CalmOverride, PlayWindow.QaHides) = (moved, calm, 2400.0);
		}
	}

	// What the sign in the list costs. (Other threads of the program have work now and then: then once more.)
	private static double Sign(PlayRows rows, int ms)
	{
		double least = 100.0;
		for (int i = 0; i < 3 && least >= 0.5; i++)
		{
			double none = Cycles(ms);
			rows.Plays(true);
			least = Math.Min(least, Cycles(ms) - none);
			rows.Plays(false);
		}
		return least;
	}

	private static void Moving()
	{
		PlayWindow w = Opened(new[] { _film });
		PlayEngine e = w.QaEngine!;
		T.Until(() => w.QaOver is { IsVisible: true }, 1500);
		bool came = w.QaOver is { IsVisible: true, IsActive: false } && e.Plays;
		T.Until(() => w.QaOver is { IsVisible: false }, 4500);
		bool went = w.QaOver is { IsVisible: false };
		// (Windows brings back all that belongs to a window together with it, what was hidden too)
		w.QaOver!.Show();
		w.QaState();
		bool waits = w.QaRest && e.Plays;
		T.Until(() => w.QaOver is { IsVisible: false }, 3000);
		T.Check("after the window was small on the taskbar the controls go again", waits && w.QaOver is { IsVisible: false }, $"{waits}");
		w.QaPress(Key.Space);
		T.Until(() => !e.Plays);
		T.Rest(60);
		bool back = w.QaOver is { IsVisible: true };
		T.Rest(700);
		T.Check("over a film: the controls come, go while it plays, and stay while it stands still", came && went && back && w.QaOver is { IsVisible: true } && !w.QaRest, $"{came} {went} {back}");
		w.List();
		T.Until(() => !Frames.Moves, 2000);
		T.Check("the list lies over the film, which keeps its place", w.QaListOver is { IsVisible: true, IsActive: false } && w.QaFilm.Width == w.ActualWidth && w.QaRows is { QaDrawn: > 0 });
		double over = Sign(w.QaRows!, 700);
		T.Check("the moving sign over a film", over < 0.5, $"{over:0.00} % of one core");
		w.List();
		w.List();
		w.List();
		T.Until(() => w.QaListOver == null && !Frames.Moves, 2000);
		T.Check("and goes, whenever one changes one's mind", w.QaListOver == null && w.QaListAt == null);
		(double quiet, string what) = QuietCount.During(200, 600);
		T.Check("quiet while a film stands still", quiet < 20.0, $"{quiet:0} a second: {what}");
		w.Close();

		w = Opened(new[] { _mp3 });
		e = w.QaEngine!;
		T.Until(() => w.QaFacts != null && w.QaSong!.QaRests, 3000);
		double playing = w.QaSong!.QaSize;
		w.QaPress(Key.Space);
		T.Until(() => !e.Plays);
		T.Until(() => (w.QaSong.QaSize < 0.95 || w.Kind == StyleKind.Windows81) && w.QaSong.QaRests, 3000);
		double still = w.QaSong.QaSize;
		w.QaPress(Key.Space);
		T.Until(() => e.Plays);
		double most = 0.0;
		T.Until(() => w.QaSong.QaSize > still, 1000);
		T.Until(() =>
		{
			most = Math.Max(most, w.QaSong.QaSize);
			return w.QaSong.QaRests;
		}, 3000);
		T.Check("the album is smaller while it is quiet and grows when it plays", w.Kind == StyleKind.Windows81 ? still == 1.0 : playing == 1.0 && still < 0.95 && w.QaSong.QaSize == 1.0 && most > 1.0, $"{playing} {still}, at most {most:0.000}");
		T.Check("the ground has its colours", w.QaGround is { QaTinted: true });
		w.List();
		T.Until(() => !Frames.Moves, 2000);
		T.Check("a sign moves at the one that plays", w.QaRows is { QaBeats: true });
		w.QaPress(Key.Space);
		T.Until(() => w.QaRows is { QaBeats: false }, 1500);
		T.Check("and stands while it is quiet", w.QaRows is { QaBeats: false });
		T.Until(() => w.QaSong.QaRests && !Frames.Moves, 2000);
		(quiet, what) = QuietCount.During(250, 600);
		T.Check("quiet while music stands still", quiet < 20.0, $"{quiet:0} a second: {what}");
		// (what it costs is measured with the player standing still: its own work is larger than that and not always the same)
		double sign = Sign(w.QaRows!, 900);
		T.Check("the moving sign costs next to nothing", sign < 0.5, $"{sign:0.00} % of one core");
		// what is known of it came before the player had opened it
		w.QaGround!.Takes(null);
		bool grey = w.QaGround.Tones == null;
		e.Opened!();
		T.Check("its colours come when it is opened last", grey && w.QaGround is { Tones: not null });
		w.Close();
	}

	// Files of other makers, when somebody put some there (PLAY_EXTRA: a folder; their sound has to be silence as well).
	private static void Extra()
	{
		if (Environment.GetEnvironmentVariable("PLAY_EXTRA") is not { Length: > 0 } dir || !Directory.Exists(dir))
		{
			return;
		}
		foreach (string f in Directory.GetFiles(dir).Where(PlayFacts.Known))
		{
			PlayWindow w = Opened(new[] { f });
			PlayEngine? e = w.QaEngine;
			T.Until(() => w.QaNoted != null || w.QaSaid.Length > 0, 1200);
			T.Note($"     {Path.GetFileName(f)}: {(w.QaTrouble.Length > 0 ? w.QaTrouble : $"{e!.W} x {e.H}, {e.Duration.TotalSeconds:0.0} s, sound: {string.Join(", ", e.Sounds.Select(t => t.Name))}; subtitles: {string.Join(", ", e.Texts.Select(t => t.Name))}; lacks: {e.Lacks}")}; said: {w.QaSaid}");
			if (e is { Ready: true } && e.Texts.Count > 1)
			{
				w.TextOf(e.Texts[1].Index);
				T.Until(() => w.QaSaid.Contains("English"), 1500);
				T.Check("the other subtitles of the film", w.QaSaid == "One in English", w.QaSaid);
				e.Sound = 1;
				T.Rest(200);
				T.Check("the other sound of the film", e.Sound == 1 && e.Plays);
			}
			w.Close();
		}
	}

	private static void Speed()
	{
		PlayWindow.Rehearse();
		T.Note($"     made and laid out without being shown, second time: {Ms(PlayWindow.Rehearse):0} ms");
		for (int i = 0; i < 4; i++)
		{
			string path = i % 2 == 0 ? _film : _mp3;
			long t0 = Stopwatch.GetTimestamp();
			PlayWindow w = new PlayWindow(new[] { path });
			double made = Stopwatch.GetElapsedTime(t0).TotalMilliseconds, opened = 0.0;
			w.QaCame = what => opened = opened == 0.0 && what == "opened" ? Stopwatch.GetElapsedTime(t0).TotalMilliseconds : opened;
			(w.WindowStartupLocation, w.Left, w.Top, w.ShowActivated, w.ShowInTaskbar) = (WindowStartupLocation.Manual, -6000.0, -6000.0, false, false);
			w.Show();
			double shown = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
			T.Until(() => opened > 0.0, 8000);
			if (path == _film)
			{
				T.Until(() => Second(w) >= 0, 3000);
			}
			double seen = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
			T.Check($"{(path == _film ? "a film" : "music")}, time {i / 2 + 1}", opened > 0.0 && opened < 2000.0, $"window made {made:0} ms, shown {shown:0} ms, opened {opened:0} ms" + (path == _film ? $", seen {seen:0} ms" : "") + $", closed in {Ms(w.Close):0} ms");
		}
		GC.Collect();
		GC.WaitForPendingFinalizers();
		GC.Collect();
		T.Rest(300);
		// (what the process holds goes up and down by some 15 MB from one round to the next, over forty films too; what is alive does not)
		List<long> mb = new List<long>();
		int times = int.TryParse(Environment.GetEnvironmentVariable("PLAY_TIMES"), out int asked) ? asked : 3;
		List<double> live = new List<double>();
		for (int round = 0; round < (int.TryParse(Environment.GetEnvironmentVariable("PLAY_ROUNDS"), out int rounds) ? rounds : 3); round++)
		{
			for (int i = 0; i < times; i++)
			{
				PlayWindow w = Opened(new[] { _film }, 800.0, 560.0);
				w.Close();
				T.Until(() => Free(_film), 2000);
				T.Rest(40);
			}
			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();
			T.Rest(400);
			mb.Add(Process.GetCurrentProcess().PrivateMemorySize64 >> 20);
			live.Add(GC.GetTotalMemory(false) / 1048576.0);
		}
		T.Check("opened and closed again and again: nothing stays", live[^1] < live[0] + 1.0 && mb[^1] < mb.Take(mb.Count - 1).Max() + 25, $"after {times}, {2 * times} and {3 * times} films: {string.Join(", ", mb)} MB, of it alive {string.Join(", ", live.Select(static l => l.ToString("0.0")))} MB; {Process.GetCurrentProcess().HandleCount} handles");
	}

	private static void Shots()
	{
		// (only the first one is there; the others are names for the list)
		string[] songs = new[] { _mp3 }.Concat(new[] { "02 A longer name that does not fit into the list at all.mp3", "03 Rain.mp3", "04 Late.mp3" }.Select(static n => Path.Combine(Path.GetDirectoryName(_mp3)!, n))).ToArray();
		void Still(Window w)
		{
			PlayWindow p = (PlayWindow)w;
			T.Until(() => p.QaEngine is { Ready: true } && p.QaFacts != null || p.QaTrouble.Length > 0, 8000);
			p.QaEngine?.Pause();
			if (p.QaEngine is { Ready: true })
			{
				p.Drag(0.3, still: false);
			}
			T.Until(() => p.QaEngine is null or { Plays: false, Seeking: false });
			T.Rest(60);
		}
		AppsKept.Set("play.list", null);
		string Kind_(Window w) => ((PlayWindow)w).Kind.ToString().ToLowerInvariant() + (((PlayWindow)w).L.Dark ? "-dark" : "-light");
		// what one really sees: the film as the compositor has it, and the windows over it
		void Seen(Window w, string tag)
		{
			PlayWindow p = (PlayWindow)w;
			T.Until(() => !Frames.Moves, 1500);
			p.UpdateLayout();
			if (Real(w) is not BitmapSource film)
			{
				return;
			}
			BitmapSource shot = T.Shot(w);
			DrawingVisual v = new DrawingVisual();
			using (DrawingContext dc = v.RenderOpen())
			{
				Rect at = p.QaFilm;
				dc.DrawImage(shot, new Rect(0.0, 0.0, w.ActualWidth, w.ActualHeight));
				dc.DrawImage(new CroppedBitmap(film, new Int32Rect((int)at.X, (int)at.Y, (int)Math.Min(at.Width, film.PixelWidth - at.X), (int)Math.Min(at.Height, film.PixelHeight - at.Y))), new Rect(at.X, at.Y, Math.Floor(at.Width), Math.Floor(at.Height)));
				foreach (PlayOver o in p.QaAbove)
				{
					o.UpdateLayout();
					RenderTargetBitmap b = new RenderTargetBitmap((int)o.ActualWidth, (int)o.ActualHeight, 96.0, 96.0, PixelFormats.Pbgra32);
					b.Render((Visual)o.Content);
					dc.DrawImage(b, new Rect(o.Left - w.Left, o.Top - w.Top, (int)o.ActualWidth, (int)o.ActualHeight));
				}
			}
			RenderTargetBitmap all = new RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96.0, 96.0, PixelFormats.Pbgra32);
			all.Render(v);
			PhotosDiagnostics.Shot(T, all, "seen-" + Kind_(w) + "-" + tag);
		}
		void Also(Window w, string tag) => PhotosDiagnostics.Shot(T, T.Shot(w), Kind_(w) + "-" + tag);
		PhotosDiagnostics.Pictures(T, (kind, glass) =>
		{
			AppsKept.Set("play.list", null);
			return new PlayWindow(songs, kind, glass);
		}, w =>
		{
			PlayWindow p = (PlayWindow)w;
			Still(w);
			T.Until(() => p.QaSong!.QaRests, 2500);
			(w.Width, w.Height) = (520.0, 360.0);
			T.Rest(20);
			Also(w, "small");
			(w.Width, w.Height) = (760.0, 480.0);
			p.List();
			T.Until(() => !Frames.Moves, 1500);
			Also(w, "list");
			(w.Width, w.Height) = (940.0, 620.0);
			p.QaEngine!.Play();
			T.Until(() => p.QaEngine!.Plays && p.QaSong!.QaRests, 2500);
			if (p.Kind == StyleKind.Mac)
			{
				(w.Width, w.Height) = (1920.0, 1032.0);
				Also(w, "large");
				(w.Width, w.Height) = (940.0, 620.0);
			}
			T.Rest(20);
		}, 940.0, 620.0, "music");
		AppsKept.Set("play.list", null);
		PhotosDiagnostics.Pictures(T, (kind, glass) => new PlayWindow(new[] { _film }, kind, glass), w =>
		{
			Still(w);
			PlayWindow p = (PlayWindow)w;
			T.Until(() => p.QaSaid.Length > 0, 1500);
			p.QaBar!.Time.QaTouch(0.7);
			Seen(w, "film");
			if (p.QaBar.Time.QaLabel is FrameworkElement l && p.Kind == StyleKind.Mac)
			{
				Save_(l, "pop-time-" + Kind_(w));
			}
			p.List();
			p.SetRate(1.5);
			p.QaBar.Speeds.Show();
			p.QaBar.Louder.Show();
			T.Until(() => !Frames.Moves, 1500);
			Save_(p.QaBar.Speeds.Pane, "pop-speed-" + Kind_(w));
			Save_(p.QaBar.Louder.Pane, "pop-loud-" + Kind_(w));
			p.QaBar.Off();
			Seen(w, "film-list");
			p.List();
			(w.Width, w.Height) = (520.0, 360.0);
			T.Rest(330);
			Seen(w, "film-small");
		}, 940.0, 620.0, "film");
		string bad = Noise();
		PhotosDiagnostics.Pictures(T, (kind, glass) => new PlayWindow(Array.Empty<string>(), kind, glass), w =>
		{
			Also(w, "empty");
			if (((PlayWindow)w).Kind == StyleKind.Mac)
			{
				((PlayWindow)w).Waits(true);
				Also(w, "drop");
				((PlayWindow)w).Waits(false);
			}
			(w.Width, w.Height) = (400.0, 330.0);
			((PlayWindow)w).Take(new[] { bad });
			T.Until(() => ((PlayWindow)w).QaTrouble.Length > 0, 8000);
		}, 620.0, 420.0, "trouble");
	}

	private static void Save_(FrameworkElement e, string name)
	{
		e.UpdateLayout();
		RenderTargetBitmap b = new RenderTargetBitmap((int)e.ActualWidth * 2 + 32, (int)e.ActualHeight * 2 + 32, 192.0, 192.0, PixelFormats.Pbgra32);
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x50, 0x70, 0x60)), null, new Rect(0.0, 0.0, e.ActualWidth + 16.0, e.ActualHeight + 16.0));
			dc.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None }, null, new Rect(8.0, 8.0, e.ActualWidth, e.ActualHeight));
		}
		b.Render(v);
		PhotosDiagnostics.Shot(T, b, name);
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Box { public int Left, Top, Right, Bottom; }

	[DllImport("kernel32.dll")]
	private static extern bool QueryProcessCycleTime(nint process, out ulong cycles);

	[DllImport("kernel32.dll")]
	private static extern bool QueryThreadCycleTime(nint thread, out ulong cycles);

	[DllImport("kernel32.dll")]
	private static extern int GetCurrentThreadId();

	[DllImport("kernel32.dll")]
	private static extern nint OpenThread(uint access, bool inherit, int id);

	[DllImport("kernel32.dll")]
	private static extern int GetThreadDescription(nint thread, out nint name);

	[DllImport("kernel32.dll")]
	private static extern nint LocalFree(nint what);

	[DllImport("kernel32.dll")]
	private static extern bool CloseHandle(nint what);

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint window, out Box at);

	[DllImport("user32.dll")]
	private static extern bool GetClientRect(nint window, out Box at);

	[DllImport("user32.dll")]
	private static extern bool PrintWindow(nint window, nint dc, uint how);

	[DllImport("user32.dll")]
	private static extern nint GetDC(nint window);

	[DllImport("user32.dll")]
	private static extern int ReleaseDC(nint window, nint dc);

	[DllImport("gdi32.dll")]
	private static extern nint CreateCompatibleDC(nint dc);

	[DllImport("gdi32.dll")]
	private static extern nint CreateCompatibleBitmap(nint dc, int w, int h);

	[DllImport("gdi32.dll")]
	private static extern nint SelectObject(nint dc, nint what);

	[DllImport("gdi32.dll")]
	private static extern bool DeleteObject(nint what);

	[DllImport("gdi32.dll")]
	private static extern bool DeleteDC(nint dc);
}
