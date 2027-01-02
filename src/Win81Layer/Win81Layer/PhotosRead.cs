#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// Reads pictures for one window, away from the UI thread: the one that is looked at first, then its sharp version, then the ones
// beside it. What is no longer wanted is stopped. Two threads at most, and none a moment after there is nothing to do.
internal sealed class PhotosReader
{
	internal enum Need { Now, Sharp, Ahead }

	internal sealed class Job
	{
		internal string Path = "";
		internal int Page = -1;
		internal int BoxW, BoxH;          // Now and Ahead: the room it is shown in
		internal int W, H;                // Sharp: the size of the whole
		internal Int32Rect? Part;
		internal Need For;
		internal bool Early;              // the camera's small picture will do until the real one is there
		internal readonly CancellationTokenSource Stop = new CancellationTokenSource();
		internal bool Working;
		internal long Asked = Stopwatch.GetTimestamp();

		internal bool Same(Job o) => (For == Need.Sharp) == (o.For == Need.Sharp) && Page == o.Page && BoxW == o.BoxW && BoxH == o.BoxH && W == o.W && H == o.H && Part == o.Part && Path.Equals(o.Path, StringComparison.OrdinalIgnoreCase);
	}

	private const int LingerMs = 2000;

	private readonly Dispatcher _ui;

	private readonly Action<Job, PhotosSheet?, string?> _came;   // UI thread: a picture or why there is none; an early one comes with Early still set

	private readonly List<Job> _wanted = new List<Job>();

	private int _threads, _idle;

	private bool _gone;

	internal PhotosReader(Dispatcher ui, Action<Job, PhotosSheet?, string?> came) => (_ui, _came) = (ui, came);

	// Everything that is wanted now, the most important first. What is being read and is still among it goes on.
	internal void Want(IEnumerable<Job> jobs)
	{
		lock (_wanted)
		{
			if (_gone)
			{
				return;
			}
			List<Job> next = new List<Job>();
			foreach (Job j in jobs)
			{
				Job? same = _wanted.Find(o => o.Same(j));
				if (same != null)
				{
					_wanted.Remove(same);
					same.For = j.For;
				}
				next.Add(same ?? j);
			}
			foreach (Job old in _wanted)
			{
				old.Stop.Cancel();
			}
			_wanted.Clear();
			_wanted.AddRange(next);
			int waiting = _wanted.Count(j => !j.Working);
			for (int i = 0; i < Math.Min(waiting, _idle); i++)
			{
				Monitor.Pulse(_wanted);
			}
			for (int more = Math.Min(waiting - _idle, 2 - _threads); more > 0; more--)
			{
				_threads++;
				Thread t = new Thread(Work) { IsBackground = true, Name = "Photos" };
				t.SetApartmentState(ApartmentState.MTA);
				t.Start();
			}
		}
	}

	internal void Close()
	{
		lock (_wanted)
		{
			_gone = true;
			foreach (Job j in _wanted)
			{
				j.Stop.Cancel();
			}
			_wanted.Clear();
			Monitor.PulseAll(_wanted);
		}
	}

	internal string QaState
	{
		get { lock (_wanted) { return $"{_threads} threads, {_idle} idle, {_done} read; " + string.Join(", ", _wanted.Select(j => $"{System.IO.Path.GetFileName(j.Path)} {j.For} {(j.Working ? "working" : "waiting")} {j.BoxW} x {j.BoxH}")); } }
	}

	private int _done;

	internal bool Busy
	{
		get { lock (_wanted) { return _wanted.Count > 0; } }
	}

	private Job? Next()
	{
		lock (_wanted)
		{
			while (true)
			{
				if (_gone)
				{
					_threads--;
					return null;
				}
				Job? j = _wanted.Find(o => !o.Working);
				if (j != null)
				{
					j.Working = true;
					return j;
				}
				_idle++;
				bool more = Monitor.Wait(_wanted, LingerMs);
				_idle--;
				if (!more && !_wanted.Exists(o => !o.Working))
				{
					_threads--;
					return null;
				}
			}
		}
	}

	private void Work()
	{
		PhotosWic? open = null;   // (the sharp version of a large picture is asked for again and again: the file stays open)
		try
		{
			while (Next() is Job j)
			{
				PhotosSheet? sheet = null;
				string? trouble = null;
				try
				{
					if (open != null && (j.For != Need.Sharp || open.Path != j.Path || (j.Page >= 0 && open.Page != j.Page)))
					{
						open.Dispose();
						open = null;
					}
					PhotosWic f = open ?? new PhotosWic(j.Path, j.Stop.Token, j.Page);
					try
					{
						if (j.For == Need.Sharp)
						{
							sheet = f.Make(j.W, j.H, j.Part, j.Stop.Token);
							if (j.Part != null)
							{
								open = f;
							}
						}
						else
						{
							if (j.Early && j.For == Need.Now && (long)f.W * f.H > 12_000_000L && f.Early() is PhotosSheet small)
							{
								Tell(j, small, null);
							}
							j.Early = false;
							(int w, int h) = PhotosWic.Fit(f.W, f.H, j.BoxW, j.BoxH);
							sheet = f.Make(w, h, null, j.Stop.Token);
						}
					}
					finally
					{
						if (!ReferenceEquals(f, open))
						{
							f.Dispose();
						}
					}
				}
				catch (OperationCanceledException)
				{
				}
				catch (Exception ex)
				{
					trouble = Words(ex);
					if (ex is not PhotosTrouble)
					{
						Logger.Log("Photos: " + ex.Message);
					}
				}
				bool tells = (sheet != null || trouble != null) && !j.Stop.IsCancellationRequested;
				lock (_wanted)
				{
					_done++;
					if (!tells)
					{
						_wanted.Remove(j);   // (one that is done stays until the window has it: asked for again on the way there, it would be read twice)
					}
				}
				if (tells)
				{
					Tell(j, sheet, trouble);
				}
			}
		}
		finally
		{
			open?.Dispose();
			Dispatcher.FromThread(Thread.CurrentThread)?.InvokeShutdown();   // (making a bitmap made one)
		}
	}

	private void Tell(Job j, PhotosSheet? sheet, string? trouble)
	{
		bool early = j.Early && trouble == null;   // (why there is none is the last word: kept as "being read", the file would never be read again when it is back)
		_ui.BeginInvoke(DispatcherPriority.Render, (Action)delegate
		{
			if (!early)
			{
				lock (_wanted)
				{
					_wanted.Remove(j);
				}
			}
			if (!_gone && !j.Stop.IsCancellationRequested)
			{
				Early = early;
				_came(j, sheet, trouble);
			}
		});
	}

	internal bool Early { get; private set; }   // (while _came runs)

	internal static string Words(Exception ex) => ex switch
	{
		PhotosTrouble t => t.Message,
		FileNotFoundException or DirectoryNotFoundException => "The file is not there any more.",
		UnauthorizedAccessException => "You are not allowed to read this file.",
		OutOfMemoryException => "There is not enough memory for this picture.",
		IOException io => "The file cannot be read: " + io.Message,
		_ => "The picture cannot be read."
	};
}

// A GIF that moves: one picture after the other laid over what was there, made a moment before it is due.
internal sealed class PhotosFilm : IDisposable
{
	private readonly record struct Step(int X, int Y, int W, int H, int Ms, int After);

	private readonly CancellationTokenSource _stop = new CancellationTokenSource();

	internal WriteableBitmap? Shown { get; private set; }

	internal bool Rests;      // the window is down on the bar

	internal int Turns { get; private set; }

	internal async void Begin(string path, Action<WriteableBitmap> first)
	{
		CancellationToken stop = _stop.Token;
		PhotosWic? f = null;
		try
		{
			f = await System.Threading.Tasks.Task.Run(() => new PhotosWic(path, stop, 0), stop);
			int w = f.Number("/logscrdesc/Width", f.W, whole: true), h = f.Number("/logscrdesc/Height", f.H, whole: true);
			if (w < 1 || h < 1 || (long)w * h > 32_000_000L || f.Pages < 2)
			{
				return;
			}
			uint[] now = new uint[w * h];
			uint[]? before = null;
			Step? last = null;
			int i = 0;
			long due = Environment.TickCount64;
			PhotosWic film = f;
			while (true)
			{
				int at = i;
				Step s = await System.Threading.Tasks.Task.Run(() => Lay(film, at, now, ref before, ref last, w, h, stop), stop);
				long wait = due - Environment.TickCount64;
				if (wait > 0L)
				{
					await System.Threading.Tasks.Task.Delay((int)wait, stop);
				}
				while (Rests)
				{
					await System.Threading.Tasks.Task.Delay(300, stop);
				}
				stop.ThrowIfCancellationRequested();
				bool begins = Shown == null;
				Shown ??= new WriteableBitmap(w, h, 96.0, 96.0, PixelFormats.Pbgra32, null);
				Shown.WritePixels(new Int32Rect(0, 0, w, h), now, w * 4, 0);
				if (begins)
				{
					first(Shown);
				}
				due = Math.Max(Environment.TickCount64 - 30L, due) + s.Ms;
				i = (i + 1) % film.Pages;
				Turns++;
			}
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception ex)
		{
			Logger.Log("Photos: a moving picture: " + ex.Message);   // (its first picture stays)
		}
		finally
		{
			f?.Dispose();
			_over = true;
			_stop.Dispose();
		}
	}

	// The next picture on what was there, after the last one went as it says itself: stays, is wiped, or what was under it comes back.
	private static Step Lay(PhotosWic f, int at, uint[] now, ref uint[]? before, ref Step? last, int w, int h, CancellationToken stop)
	{
		if (at == 0)
		{
			Array.Clear(now);
		}
		else if (last is { After: 2 } gone)
		{
			for (int y = Math.Max(0, gone.Y); y < Math.Min(h, gone.Y + gone.H); y++)
			{
				int from = Math.Clamp(gone.X, 0, w);
				Array.Clear(now, y * w + from, Math.Clamp(gone.X + gone.W, 0, w) - from);
			}
		}
		else if (last is { After: 3 } && before != null)
		{
			before.CopyTo(now, 0);
		}
		f.Turn(at);
		int ms = f.Number("/grctlext/Delay", 10) * 10;
		Step s = new Step(f.Number("/imgdesc/Left", 0), f.Number("/imgdesc/Top", 0), f.W, f.H, ms <= 10 ? 100 : ms, f.Number("/grctlext/Disposal", 0));   // (0 and 1 are played as browsers do)
		if (s.After == 3)
		{
			before ??= new uint[w * h];
			now.CopyTo(before, 0);
		}
		uint[] p = new uint[s.W * s.H];
		f.Make(s.W, s.H, null, stop, plain: true).Picture.CopyPixels(p, s.W * 4, 0);
		for (int y = Math.Max(0, -s.Y); y < s.H && y + s.Y < h; y++)
		{
			for (int x = Math.Max(0, -s.X); x < s.W && x + s.X < w; x++)
			{
				if (p[y * s.W + x] is uint v and not 0u)
				{
					now[(y + s.Y) * w + x + s.X] = v;
				}
			}
		}
		last = s;
		return s;
	}

	private bool _over;

	public void Dispose()
	{
		if (!_over)
		{
			_stop.Cancel();
		}
	}
}

// What the details at the side say about a picture.
internal static class PhotosFacts
{
	internal static List<(string Name, string Value)> Read(string path, int w, int h, CancellationToken stop)
	{
		List<(string, string)> all = new List<(string, string)>();
		CultureInfo c = CultureInfo.CurrentCulture;
		FileInfo info = new FileInfo(path);
		(byte[] Bytes, DateTime Changed)? made = PhotosWic.QaFiles?.Invoke(path);
		all.Add(("Name", info.Name));
		all.Add(("Size", QuickLookFile.Size(made?.Bytes.Length ?? info.Length)));
		if (w > 0)
		{
			double mega = (double)w * h / 1e6;
			all.Add(("Dimensions", $"{w} \u00d7 {h}" + (mega >= 1.0 ? " (" + mega.ToString(mega < 10.0 ? "0.0" : "0", c) + " MP)" : "")));
		}
		BitmapMetadata? m = null;
		using Stream s = made is { } m0 ? new MemoryStream(m0.Bytes) : new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536);
		try
		{
			m = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0].Metadata as BitmapMetadata;
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
		}
		stop.ThrowIfCancellationRequested();
		object? Ask(string what)
		{
			try
			{
				return m?.GetQuery(what);
			}
			catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException or IOException or COMException)
			{
				return null;
			}
		}
		if (Ask("System.Photo.DateTaken") is System.Runtime.InteropServices.ComTypes.FILETIME t && Time(t) is DateTime taken)
		{
			all.Add(("Taken", taken.ToString("d MMM yyyy, HH:mm", c)));
		}
		all.Add(("Changed", (made?.Changed.ToLocalTime() ?? info.LastWriteTime).ToString("d MMM yyyy, HH:mm", c)));
		string maker = (Ask("System.Photo.CameraManufacturer") as string ?? "").Trim('\0', ' '), model = (Ask("System.Photo.CameraModel") as string ?? "").Trim('\0', ' ');
		if (model.Length + maker.Length > 0)
		{
			all.Add(("Camera", model.StartsWith(maker, StringComparison.OrdinalIgnoreCase) ? model : (maker + " " + model).Trim()));
		}
		if (Ask("System.Photo.LensModel") is string lens && lens.Trim('\0', ' ') is { Length: > 0 } l)
		{
			all.Add(("Lens", l));
		}
		List<string> light = new List<string>();
		if (Real(Ask("System.Photo.ExposureTime")) is double e and > 0.0)
		{
			light.Add(e >= 0.3 ? e.ToString("0.#", c) + " s" : "1/" + Math.Round(1.0 / e).ToString("0", c) + " s");
		}
		if (Real(Ask("System.Photo.FNumber")) is double f and > 0.0)
		{
			light.Add("f/" + f.ToString("0.#", c));
		}
		object? iso = Ask("System.Photo.ISOSpeed");
		if (Real(iso is ushort[] { Length: > 0 } several ? several[0] : iso) is double i and > 0.0)
		{
			light.Add("ISO " + i.ToString("0", c));
		}
		if (light.Count > 0)
		{
			all.Add(("Exposure", string.Join(", ", light)));
		}
		if (Real(Ask("System.Photo.FocalLength")) is double mm and > 0.0)
		{
			all.Add(("Focal length", mm.ToString("0.#", c) + " mm" + (Real(Ask("System.Photo.FocalLengthInFilm")) is double film and > 0.0 && Math.Abs(film - mm) > 1.0 ? " (as " + film.ToString("0", c) + " mm)" : "")));
		}
		if (Degrees(Ask("System.GPS.Latitude") ?? Ask("/app1/ifd/gps/{ushort=2}")) is double lat && Degrees(Ask("System.GPS.Longitude") ?? Ask("/app1/ifd/gps/{ushort=4}")) is double lon)
		{
			string Ref(string what, string raw) => (Ask(what) as string ?? Ask(raw) as string ?? "").Trim('\0', ' ');
			lat = Ref("System.GPS.LatitudeRef", "/app1/ifd/gps/{ushort=1}") == "S" ? -lat : lat;
			lon = Ref("System.GPS.LongitudeRef", "/app1/ifd/gps/{ushort=3}") == "W" ? -lon : lon;
			all.Add(("Place", lat.ToString("0.00000", CultureInfo.InvariantCulture) + ", " + lon.ToString("0.00000", CultureInfo.InvariantCulture)));
		}
		all.Add(("Folder", System.IO.Path.GetDirectoryName(path) ?? ""));
		return all;
	}

	private static double? Real(object? o) => o switch { double d => d, float f => f, ushort u => u, uint u => u, int i => i, short s => s, byte b => b, _ => null };

	private static double? Degrees(object? o)
	{
		double[]? a = o switch { double[] d => d, ulong[] r => r.Select(v => (v >> 32) == 0uL ? 0.0 : (double)(uint)v / (v >> 32)).ToArray(), _ => null };
		return a is { Length: 3 } && !a.Any(double.IsNaN) ? a[0] + a[1] / 60.0 + a[2] / 3600.0 : null;
	}

	private static DateTime? Time(System.Runtime.InteropServices.ComTypes.FILETIME t)
	{
		long n = ((long)t.dwHighDateTime << 32) | (uint)t.dwLowDateTime;
		try
		{
			return n <= 0L ? null : DateTime.FromFileTime(n);
		}
		catch (ArgumentOutOfRangeException)
		{
			return null;
		}
	}
}
