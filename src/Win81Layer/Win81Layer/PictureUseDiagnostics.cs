#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// --appstest <folder> use: a picture as wallpaper and lock screen, and the colour of the frame on the desktop. The desktop, the lock screen
// and Windows' colours are made up here; three small pictures are written into the folder of the test.
internal static class PictureUseDiagnostics
{
	private sealed class Colours : DesktopFrame.IColours
	{
		internal string Now = "0 120 212;0 102 204";

		internal int Sets;

		internal bool Breaks;

		internal Action? Before;

		public string Kept => Now;

		public string Shown => Now;

		public void Set(string pair)
		{
			Before?.Invoke();
			if (Breaks)
			{
				throw new InvalidOperationException("made up");
			}
			(Now, Sets) = (pair, Sets + 1);
		}
	}

	private sealed class Paper : DesktopFrame.INote
	{
		public string Text { get; set; } = "";
	}

	internal static void Run(AppsDiagnostics.Test t)
	{
		Frame(t);
		Pictures(t);
	}

	private static void Frame(AppsDiagnostics.Test t)
	{
		const string windows = "0 120 212;0 102 204";
		string warm = DesktopFrame.Pair(DesktopFrame.Of(Color.FromRgb(0xE0, 0x8A, 0x4A))), red = DesktopFrame.Pair(DesktopFrame.Of(Color.FromRgb(0xB0, 0x20, 0x20)));
		(Colours w, Paper n) = (new Colours(), new Paper());
		t.Check("never asked for: nothing is touched", !DesktopFrame.Bring(w, n, null) && w.Sets == 0);
		t.Check("on", DesktopFrame.Bring(w, n, warm) && w.Now == warm && n.Text == windows + "|" + warm, n.Text);
		t.Check("once more: nothing to do", !DesktopFrame.Bring(w, n, warm) && w.Sets == 1);
		t.Check("another style: the way back is still Windows' own", DesktopFrame.Bring(w, n, red) && w.Now == red && n.Text == windows + "|" + red, n.Text);
		t.Check("off: exactly as it was", DesktopFrame.Bring(w, n, null) && w.Now == windows && n.Text.Length == 0, w.Now);
		DesktopFrame.Bring(w, n, warm);
		w.Now = "1 2 3;4 5 6";
		t.Check("a theme of the user's came meanwhile: off leaves it alone", !DesktopFrame.Bring(w, n, null) && w.Now == "1 2 3;4 5 6" && n.Text.Length == 0);
		DesktopFrame.Bring(w, n, warm);
		w.Now = "7 8 9;4 5 6";
		DesktopFrame.Bring(w, n, warm);
		t.Check("and on again takes the newer one as the way back", DesktopFrame.Bring(w, n, null) && w.Now == "7 8 9;4 5 6", w.Now);
		(w, n) = (new Colours { Breaks = true }, new Paper());
		try
		{
			DesktopFrame.Bring(w, n, warm);
		}
		catch (InvalidOperationException)
		{
		}
		t.Check("it breaks half way: the note is there, and back does no harm", n.Text.Length > 0 && !DesktopFrame.Bring(w, n, null) && w.Now == windows);
		(w, n) = (new Colours(), new Paper());
		DesktopFrame.Bring(w, n, warm);
		w.Breaks = true;
		try
		{
			DesktopFrame.Bring(w, n, red);
		}
		catch (InvalidOperationException)
		{
		}
		w.Breaks = false;
		t.Check("it breaks on the way from one style to the next: the way back is still Windows' own", DesktopFrame.Bring(w, n, null) && w.Now == windows && n.Text.Length == 0, w.Now);
		DesktopFrame.Bring(w, n, warm);
		w.Breaks = true;
		try
		{
			DesktopFrame.Bring(w, n, red);
		}
		catch (InvalidOperationException)
		{
		}
		w.Breaks = false;
		t.Check("and the next style after that finds it too", DesktopFrame.Bring(w, n, red) && n.Text == windows + "|" + red && DesktopFrame.Bring(w, n, null) && w.Now == windows, n.Text + " " + w.Now);
		bool first = false;
		w.Before = () => first = n.Text.EndsWith("|" + warm, StringComparison.Ordinal);
		DesktopFrame.Bring(w, n, warm);
		t.Check("the note is there before a colour changes", first);
		w.Before = null;
		w.Now = "1 2 3;" + warm.Split(';')[1];
		t.Check("one of the two was changed by somebody: that one stays, ours goes", DesktopFrame.Bring(w, n, null) && w.Now == "1 2 3;" + windows.Split(';')[1], w.Now);
		(w, n) = (new Colours(), new Paper());
		DesktopFrame.Bring(w, n, warm);
		w.Now = "0 0 0;0 0 0";
		t.Check("switched off while high contrast is on: nothing is touched", !DesktopFrame.Bring(w, n, null, contrast: true) && n.Text.Length > 0 && w.Now == "0 0 0;0 0 0");
		w.Now = warm;
		t.Check("and when it ends, Windows' own come back", DesktopFrame.Bring(w, n, null) && w.Now == windows && n.Text.Length == 0, w.Now);
		(w, n) = (new Colours { Now = warm }, new Paper());
		t.Check("ours are there without a note: one is made, and off gives Windows' own", !DesktopFrame.Bring(w, n, warm) && n.Text.Length > 0 && DesktopFrame.Bring(w, n, null) && w.Now == windows, w.Now);
		(w, n) = (new Colours { Now = ";" }, new Paper());
		DesktopFrame.Bring(w, n, warm);
		t.Check("no such values before: none after", DesktopFrame.Bring(w, n, null) && w.Now == ";", w.Now);
		bool dark = ShellTheme.IsDark;
		try
		{
			foreach (bool d in new[] { true, false })
			{
				ShellTheme.ForceForTest(d);
				foreach (StyleKind kind in Enum.GetValues<StyleKind>())
				{
					Color c = DesktopFrame.Of(kind);
					double on = FlyoutPalette.Contrast(c, Colors.White);
					t.Check($"{kind} {(d ? "dark" : "light")}: letters can be read on it", on >= 4.5, $"{c} {on:0.0}");
				}
			}
			foreach (Color odd in new[] { Colors.White, Colors.Black, Colors.Yellow, Colors.Gray })
			{
				t.Check("also with " + odd, FlyoutPalette.Contrast(DesktopFrame.Of(odd), Colors.White) >= 4.5, DesktopFrame.Of(odd).ToString());
			}
		}
		finally
		{
			ShellTheme.ForceForTest(dark);
		}
	}

	private static void Pictures(AppsDiagnostics.Test t)
	{
		string home = Path.Combine(t.Out, "in use"), plain = Path.Combine(t.Out, "plain.png"), held = Path.Combine(t.Out, "held.jpg"), old = Path.Combine(t.Out, "old.png");
		BitmapSource wide = Flat(64, 40);
		using (FileStream o = File.Create(plain))
		{
			PngBitmapEncoder e = new PngBitmapEncoder();
			e.Frames.Add(BitmapFrame.Create(wide));
			e.Save(o);
		}
		File.Copy(plain, old);
		using (FileStream o = File.Create(held))
		{
			BitmapMetadata m = new BitmapMetadata("jpg");
			m.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);   // (held upright: one sees it turned)
			JpegBitmapEncoder e = new JpegBitmapEncoder();
			e.Frames.Add(BitmapFrame.Create(wide, null, m, null));
			e.Save(o);
		}
		t.Check("a plain picture goes as it is", PictureUse.Ready(plain, -1, 0, "wallpaper", home) == plain && !Directory.Exists(home));
		string turned = PictureUse.Ready(plain, -1, 1, "wallpaper", home), upright = PictureUse.Ready(held, -1, 0, "lock screen", home);
		t.Check("turned and not saved: a copy of what one sees", turned != plain && Size(turned) == (40, 64) && Size(plain) == (64, 40), Size(turned).ToString());
		t.Check("held upright by the camera: a copy of what one sees", upright != held && Size(upright) == (40, 64), Size(upright).ToString());
		using (DesktopWallpaperApi.Pretend(out DesktopWallpaperApi.PretendDesk desk))
		{
			(desk.On["A"], desk.On["B"]) = (old, old);
			string? wrong = "not told";
			Action? back = null;
			bool told = false;
			PictureUse.Wallpaper(plain, told: (x, _, y) => (wrong, back, told) = (x, y, true), home: home);
			t.Check("set on both screens, and it is said", t.Until(() => told) && wrong == null && back != null && desk.On["A"] == plain && desk.On["B"] == plain, desk.Said + " " + wrong);
			(told, back) = (false, null);
			PictureUse.Wallpaper(plain, told: (x, _, y) => (wrong, back, told) = (x, y, true), home: home);
			t.Check("the same once more: nothing is set, and the way back still goes to the one from before", t.Until(() => told) && wrong == null && back != null);
			back?.Invoke();
			t.Check("taken back", t.Until(() => desk.On["A"] == old && desk.On["B"] == old), desk.Said);
			told = false;
			PictureUse.Wallpaper(Path.Combine(t.Out, "not there.png"), told: (x, _, y) => (wrong, back, told) = (x, y, true), home: home);
			t.Check("a file that is gone: it is said, and nothing changes", t.Until(() => told) && wrong?.Length > 0 && back == null && desk.On["A"] == old, wrong ?? "");

			// several one after the other: the copies that a screen or a way back needs stay, whatever their age
			Action? Turned(int quarters)
			{
				(told, back) = (false, null);
				PictureUse.Wallpaper(plain, -1, quarters, (x, _, y) => (wrong, back, told) = (x, y, true), home);
				t.Until(() => told);
				return back;
			}
			Turned(1);
			string one = desk.On["A"];
			Action? toOne = Turned(2);
			string two = desk.On["A"];
			toOne?.Invoke();
			t.Check("back to a turned one", one != two && t.Until(() => desk.On["A"] == one) && File.Exists(one), desk.Said);
			Action? again = Turned(3);
			t.Check("then another one: the copy the way back goes to is still there, the one nobody needs is gone", File.Exists(one) && !File.Exists(two) && File.Exists(desk.On["A"]), string.Join(" ", Directory.GetFiles(home).Select(Path.GetFileName)));
			again?.Invoke();
			t.Check("and it goes back", t.Until(() => desk.On["A"] == one), desk.Said);

			// a turned one lies on another desktop of Windows, and one waits below Dark rest: nobody clears them away
			Turned(1);
			one = desk.On["A"];
			OwnArt.DesktopsForTest = new[] { one };
			Turned(2);
			two = desk.On["A"];
			SeasonalTheme.DiagnosticsOriginal = new SeasonalOriginal { Wallpaper = new DesktopWallpaperSnapshot { Monitors = { new MonitorWallpaper { MonitorId = "A", Path = two } } } };
			PictureUse.QaForget();
			(desk.On["A"], desk.On["B"]) = (old, old);
			Turned(3);
			t.Check("the one of another desktop stays", File.Exists(one));
			t.Check("and the one Dark rest will bring back", File.Exists(two));
			OwnArt.DesktopsForTest = null;
			SeasonalTheme.DiagnosticsOriginal = null;
			PictureUse.QaForget();
			(desk.On["A"], desk.On["B"]) = (old, old);
			Turned(1);
			t.Check("and go when nobody needs them any more", !File.Exists(one) && !File.Exists(two));

			// Windows does not take the old one now: it can be tried again
			Action? later = back;
			desk.TakesNothing = true;
			(told, back, wrong) = (false, null, null);
			later?.Invoke();
			t.Check("a way back that fails can be tried again", t.Until(() => told) && wrong?.Length > 0 && back != null, wrong ?? "");
			desk.TakesNothing = false;
			back?.Invoke();
			t.Check("and then it works", t.Until(() => desk.On["A"] == old && desk.On["B"] == old), desk.Said);

			// a picture chosen elsewhere meanwhile
			told = false;
			PictureUse.QaLock = static _ => { };
			int after = 0;
			PictureUse.Wallpaper(plain, -1, 1, (_, _, _) => after++, home);
			PictureUse.Overtaken();
			PictureUse.LockScreen(plain, told: (_, _, _) => told = true, home: home);
			t.Check("one that was overtaken by another choice is not set", t.Until(() => told) && after == 0 && desk.On["A"] == old, desk.Said);

			// the picture of the user's whose file is gone: only Windows' own copy is left, and Windows writes over that one
			string gone = Path.Combine(t.Out, "gone.png"), cached = Path.Combine(t.Out, "TranscodedWallpaper");
			File.Copy(old, cached, overwrite: true);
			(desk.On["A"], desk.On["B"]) = (gone, gone);
			desk.Cached[gone] = cached;
			(told, back) = (false, null);
			PictureUse.Wallpaper(plain, told: (x, _, y) => (wrong, back, told) = (x, y, true), home: home);
			t.Until(() => told);
			File.Delete(cached);
			back?.Invoke();
			t.Check("one whose file is gone comes back too, from a copy", back != null && t.Until(() => desk.On["A"] != plain && desk.On["A"] != gone && File.Exists(desk.On["A"])), desk.Said);
			(desk.On["A"], desk.On["B"]) = (gone, gone);
			desk.Cached.Clear();
			string also = "";
			(told, back) = (false, null);
			PictureUse.Wallpaper(plain, told: (x, a, y) => (wrong, also, back, told) = (x, a, y, true), home: home);
			t.Check("one that nobody has any more: no way back is offered, and it is said", t.Until(() => told) && wrong == null && back == null && also.Length > 0, also);

			// two clicks: the later one counts, also when the earlier one is the slower
			(desk.On["A"], desk.On["B"]) = (old, old);
			int said = 0;
			told = false;
			PictureUse.Wallpaper(held, -1, 1, (_, _, _) => said++, home);
			PictureUse.Wallpaper(plain, told: (_, _, _) => told = true, home: home);
			t.Check("the last click counts", t.Until(() => told) && desk.On["A"] == plain && desk.On["B"] == plain, desk.Said + " " + said);
			desk.Slides = true;
			also = "";
			(told, back) = (false, null);
			PictureUse.Wallpaper(held, told: (x, a, y) => (wrong, also, back, told) = (x, a, y, true), home: home);
			t.Check("a slideshow ends: it is said, and no way back is offered", t.Until(() => told) && wrong == null && back == null && also.Contains("slideshow", StringComparison.Ordinal), also);
			desk.Slides = false;
			desk.TakesNothing = true;
			int copies = Directory.GetFiles(home).Length;
			told = false;
			PictureUse.Wallpaper(plain, -1, 1, (x, _, _) => (wrong, told) = (x, true), home);
			t.Check("Windows takes none: it is said, and no copy is left", t.Until(() => told) && wrong?.Length > 0 && Directory.GetFiles(home).Length == copies, wrong ?? "");
		}
		string locked = "";
		PictureUse.QaLock = x => locked = x;
		try
		{
			bool told = false;
			PictureUse.LockScreen(plain, told: (_, _, _) => told = true, home: home);
			t.Check("the lock screen gets the same file", t.Until(() => told) && locked == plain, Path.GetFileName(locked));
			PictureUse.QaLock = _ => throw new UnauthorizedAccessException("made up");
			string? wrong = null;
			PictureUse.LockScreen(plain, told: (x, _, _) => wrong = x, home: home);
			t.Check("Windows says no: it is said", t.Until(() => wrong != null), wrong ?? "");
		}
		finally
		{
			PictureUse.QaLock = null;
		}
		Directory.Delete(home, recursive: true);
	}

	private static (int W, int H) Size(string file)
	{
		using FileStream f = File.OpenRead(file);
		BitmapFrame b = BitmapFrame.Create(f, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
		return (b.PixelWidth, b.PixelHeight);
	}

	private static BitmapSource Flat(int w, int h)
	{
		byte[] p = new byte[w * h * 4];
		for (int i = 0; i < p.Length; i += 4)
		{
			(p[i], p[i + 1], p[i + 2], p[i + 3]) = (0x30, 0x60, (byte)(i / 4 % w * 3), 0xFF);
		}
		return BitmapSource.Create(w, h, 96.0, 96.0, PixelFormats.Bgr32, null, p, w * 4);
	}
}
