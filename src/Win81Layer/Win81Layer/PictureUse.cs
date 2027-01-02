#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Win81Layer;

// "Set as wallpaper" and "Set as lock screen", from the menu of a file and from Photos. Windows gets the file itself wherever it shows it
// as we do; a picture that is turned, a page of several, or a kind that Windows' settings do not take is given as a copy of what one sees.
internal static class PictureUse
{
	private static readonly HashSet<string> AsTheyAre = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".bmp", ".dib" };

	private const int Most = 7680;   // (the longest side of a copy: no screen shows more)

	// (where the copies of the user's own pictures lie: the uninstaller leaves that folder alone)
	private static string Home => OwnArt.UserFolder;

	internal static Action<string>? QaLock;

	// The file for Windows. page: -1 the one that is shown by itself; quarters: how far it is turned on top of what the camera says.
	internal static string Ready(string path, int page, int quarters, string use, string home)
	{
		using PhotosWic f = new PhotosWic(path, CancellationToken.None, page);
		quarters = (quarters % 4 + 4) % 4;
		if (quarters == 0 && f.Way == 1 && f.Pages == 1 && AsTheyAre.Contains(Path.GetExtension(path)))
		{
			return path;
		}
		(int w, int h) = PhotosWic.Fit(f.W, f.H, Most, Most);
		PhotosSheet s = f.Make(w, h, null, CancellationToken.None);
		BitmapSource b = quarters == 0 ? s.Picture : new TransformedBitmap(s.Picture, new RotateTransform(quarters * 90.0));
		BitmapEncoder e = s.Alpha ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 95 };
		e.Frames.Add(BitmapFrame.Create(b));
		Directory.CreateDirectory(home);
		string to = FileShell.UniquePath(home, use + " " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss"), s.Alpha ? ".png" : ".jpg");
		using (FileStream o = new FileStream(to, FileMode.CreateNew))
		{
			e.Save(o);
		}
		return to;
	}

	// What is told at the end, on the thread it was asked from: what went wrong, or null; more that is to be known, or nothing; the way back, if there is one.
	internal delegate void Told(string? wrong, string also, Action? back);

	private static readonly object Turn = new object();

	private static int _papers, _locks;   // (how often it was asked for: the last one counts)

	// What was set last: asked for once more, it keeps its way back to the picture from before it.
	private static (string Path, int Page, int Quarters, DateTime Written, string File, string Also, DesktopWallpaperSnapshot? Was)? _last;

	// The files a way back of ours still goes to.
	internal static IEnumerable<string> Counted => OwnArt.Files(_last?.Was);

	internal static void QaForget() => _last = null;

	// Another picture was chosen elsewhere: one that is still being made for an earlier click comes too late.
	internal static void Overtaken() => Interlocked.Increment(ref _papers);

	// The copies made before that nobody needs: not the one that is set, none that a screen shows or a way back goes to.
	private static void Tidy(string use, string home, string file, params DesktopWallpaperSnapshot?[] shown)
	{
		try
		{
			HashSet<string> needed = OwnArt.Needed(out bool sure);
			if (!sure || !Directory.Exists(home))
			{
				return;
			}
			needed.UnionWith(shown.SelectMany(OwnArt.Files).Append(file));
			foreach (string old in Directory.GetFiles(home, use + " *").Where(f => !needed.Contains(f)))
			{
				File.Delete(old);
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}

	// On every screen, as Windows does.
	internal static void Wallpaper(string path, int page = -1, int quarters = 0, Told? told = null, string? home = null)
	{
		int mine = Interlocked.Increment(ref _papers);
		bool Late() => mine != Volatile.Read(ref _papers);
		Do("wallpaper", told, Late, delegate
		{
			Guard(home, "the desktop picture");
			string at = home ?? Home;
			DateTime written = File.GetLastWriteTimeUtc(path);
			if (_last is { } l && (l.Path, l.Page, l.Quarters, l.Written) == (path, page, quarters, written) && Here(out _) is { Monitors.Count: > 0 } there && there.Monitors.All(m => Same(m.Path, l.File))
				&& (l.Was == null || l.Was.Monitors.TrueForAll(DesktopWallpaperApi.WillLast)))
			{
				return (l.Also, Undo(l.Was, l.File, told));
			}
			string file = Ready(path, page, quarters, "wallpaper", at);
			lock (OwnArt.Turn)
			{
				try
				{
					if (Late())
					{
						Drop(file, path);
						return ("", null);
					}
					if (SeasonalTheme.IsBusy)
					{
						throw new PhotosTrouble("The look is changing just now. Try again in a moment.");
					}
					DesktopWallpaperSnapshot? now = Here(out string? skip), was = skip == null ? now?.Clone() : null;
					string also = skip == null ? "" : "Your " + skip + " has ended. You can choose it again in Windows' settings.";
					foreach (MonitorWallpaper m in was?.Monitors ?? new List<MonitorWallpaper>())
					{
						m.From = m.Path;
						m.Path = DesktopWallpaperApi.Lasting(m.Path, at);   // (Windows writes over its own copy of a picture whose file is gone)
					}
					if (was != null && !was.Monitors.TrueForAll(DesktopWallpaperApi.WillLast))
					{
						(was, also) = (null, "The picture from before could not be kept.");
					}
					DesktopWallpaperApi.SetPicture(file);
					_last = (path, page, quarters, written, file, also, was);
					if (now != null)
					{
						Tidy("wallpaper", at, file, now, was);
					}
					return (also, Undo(was, file, told));
				}
				catch
				{
					Drop(file, path);
					throw;
				}
			}
		});
	}

	private static Action? Undo(DesktopWallpaperSnapshot? was, string file, Told? told) => was == null ? null : () => Back(was, file, told);

	// (when it fails it can be tried again: a drive may only be away)
	private static void Back(DesktopWallpaperSnapshot was, string file, Told? told)
	{
		int mine = Interlocked.Increment(ref _papers);
		Do("wallpaper back", told == null ? null : (wrong, _, _) =>
		{
			if (wrong != null)
			{
				told(wrong, "", Undo(was, file, told));
			}
		}, () => mine != Volatile.Read(ref _papers), delegate
		{
			lock (OwnArt.Turn)
			{
				if (DesktopWallpaperApi.RestoreIfOurs(was, p => Same(p, file)).StartsWith("failed", StringComparison.Ordinal))
				{
					throw new PhotosTrouble("Windows did not take the picture from before.");
				}
				_last = null;
				return ("", null);
			}
		});
	}

	internal static void LockScreen(string path, int page = -1, int quarters = 0, Told? told = null, string? home = null)
	{
		int mine = Interlocked.Increment(ref _locks);
		bool Late() => mine != Volatile.Read(ref _locks);
		Do("lock screen picture", told, Late, delegate
		{
			Guard(home, "the lock screen");
			string file = Ready(path, page, quarters, "lock screen", home ?? Home);
			try
			{
				if (Late())
				{
					Drop(file, path);
				}
				else if (QaLock != null)
				{
					QaLock(file);
				}
				else
				{
					SettingsWorld.Current.SetLockScreenAsync(file).GetAwaiter().GetResult();   // (Windows keeps a copy of its own)
				}
			}
			catch
			{
				Drop(file, path);
				throw;
			}
			Tidy("lock screen", home ?? Home, file);
			return ("", null);
		});
	}

	// What is there now; null when Windows does not say. skip: it is no picture, and cannot be put back.
	private static DesktopWallpaperSnapshot? Here(out string? skip)
	{
		try
		{
			return DesktopWallpaperApi.Capture(out skip);
		}
		catch (Exception ex)
		{
			Logger.Log("wallpaper before: " + ex.Message);
			skip = null;
			return null;
		}
	}

	private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

	// (a test that says where the copies go has a made-up desktop too)
	private static void Guard(string? home, string what)
	{
		if (home == null)
		{
			SettingsGuard.ThrowIfReadOnly(what);
		}
	}

	// A copy that was not taken.
	private static void Drop(string file, string of)
	{
		if (file != of)
		{
			try
			{
				File.Delete(file);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
			}
		}
	}

	// One after the other, in the order they get here; one that a newer one has overtaken does nothing and says nothing.
	private static void Do(string what, Told? told, Func<bool> late, Func<(string Also, Action? Back)> act)
	{
		Dispatcher? asked = told == null ? null : Dispatcher.CurrentDispatcher;
		FileShell.Work(what, delegate
		{
			string? wrong = null;
			(string Also, Action? Back) done = ("", null);
			lock (Turn)
			{
				if (late())
				{
					return;
				}
				try
				{
					done = act();
				}
				catch (Exception ex)
				{
					Logger.Log(what + ": " + ex.GetType().Name + " " + ex.Message);
					wrong = ex is PhotosTrouble ? ex.Message : "Windows did not take this picture.";
				}
				if (late())
				{
					return;
				}
			}
			asked?.BeginInvoke((Action)(() => told!(wrong, done.Also, done.Back)));
		});
	}
}
