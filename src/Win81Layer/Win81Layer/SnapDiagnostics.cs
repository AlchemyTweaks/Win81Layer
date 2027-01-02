#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;

namespace Win81Layer;

// Checks of the window arranging and of the learning (--looktest). Every window used here is the test's own and stands
// left of all screens; the mouse is not touched.
internal static class SnapDiagnostics
{
	private static readonly Rectangle Area = new Rectangle(-5000, 200, 1920, 1016);

	internal static void Pump(int ms)
	{
		DispatcherFrame frame = new DispatcherFrame();
		DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(ms) };
		t.Tick += delegate
		{
			t.Stop();
			frame.Continue = false;
		};
		t.Start();
		Dispatcher.PushFrame(frame);
	}

	internal static (bool Ok, string Note) Places()
	{
		List<string> bad = new List<string>();
		foreach ((Rectangle area, double scale, int layouts) in new[] { (Area, 1.0, 5), (new Rectangle(0, 0, 1366, 720), 1.0, 4), (new Rectangle(7, 3, 3440, 1392), 1.0, 6), (new Rectangle(0, 0, 1080, 1864), 1.0, 5), (new Rectangle(0, 0, 3840, 2080), 2.0, 5) })
		{
			List<SnapPlaces.Place[]> all = SnapPlaces.For(area, scale);
			if (all.Count != layouts)
			{
				bad.Add(area.Size + ": " + all.Count + " layouts");
			}
			foreach (SnapPlaces.Place[] l in all)
			{
				Rectangle[] r = l.Select(p => SnapPlaces.On(area, p)).ToArray();
				bool covers = r.Sum(x => (long)x.Width * x.Height) == (long)area.Width * area.Height && r.All(area.Contains) && !r.Any(a => r.Any(b => a != b && a.IntersectsWith(b)));
				if (!covers)
				{
					bad.Add(area.Size + " not covered by " + string.Join(" ", r));
				}
			}
			SnapStrip strip = new SnapStrip(all);
			for (int i = 0; i < all.Count; i++)
			{
				for (int k = 0; k < all[i].Length; k++)
				{
					if (strip.HitAt(strip.CentreOf(i, k)) != (i, k))
					{
						bad.Add("picture " + i + "/" + k);
					}
				}
			}
			// a pointer that trembles on the border of two places, and on the lower edge of the bar: the lit one changes once at most
			foreach (System.Windows.Point on in new[] { new System.Windows.Point(SnapStrip.CellW / 2.0, 20.0), new System.Windows.Point(SnapStrip.CellW + SnapStrip.Gap / 2.0, 20.0), new System.Windows.Point(20.0, SnapStrip.CellH + SnapStrip.Gap), new System.Windows.Point(SnapStrip.CellW / 2.0, SnapStrip.CellH + 6.0) })
			{
				strip.Hot = (-1, -1);
				int changes = -1;
				for (int i = 0; i < 12; i++)
				{
					(int, int) was = strip.Hot;
					strip.Hot = strip.HitAt(new System.Windows.Point(on.X + (i % 2 == 0 ? -1.0 : 1.0), on.Y + (i % 2 == 0 ? -1.0 : 1.0)), holds: true);
					changes += strip.Hot == was ? 0 : 1;
				}
				if (changes > 1 || strip.Hot.Layout < 0)
				{
					bad.Add("trembles at " + on + ": " + (changes + 1));
				}
			}
			strip.Hot = (0, 0);
			if (strip.HitAt(strip.CentreOf(1, 0), holds: true) != (1, 0) || strip.HitAt(new System.Windows.Point(20.0, 200.0), holds: true).Layout >= 0)
			{
				bad.Add("it holds too long");
			}
		}
		(SnapPlaces.Place[] Layout, int Index)? left = SnapPlaces.Begun(SnapPlaces.On(Area, SnapPlaces.LeftHalf), Area), corner = SnapPlaces.Begun(new Rectangle(Area.Left + 961, Area.Top + 507, 958, 509), Area);
		if (left is not { Index: 0, Layout.Length: 2 } || corner is not { Index: 0, Layout.Length: 3 } || corner.Value.Layout[1] != new SnapPlaces.Place(6, 0, 6, 6) || corner.Value.Layout[2] != SnapPlaces.LeftHalf
			|| SnapPlaces.Begun(new Rectangle(Area.Left + 40, Area.Top, 960, 1016), Area) != null || SnapPlaces.Begun(Area, Area) != null)
		{
			bad.Add("edges and corners");
		}
		// beside a neighbour of 60 %, and a program that cannot be as small as a quarter
		(SnapPlaces.Place[] Layout, int Index)? wide = SnapPlaces.Begun(new Rectangle(Area.Left, Area.Top, 1152, 1016), Area), narrow = SnapPlaces.Begun(new Rectangle(Area.Right - 768, Area.Top, 768, 1016), Area);
		Rectangle big = new Rectangle(Area.Left, Area.Bottom - 600, 1000, 600);
		(SnapPlaces.Place[] Layout, int Index)? odd = SnapPlaces.Begun(big, Area, atSide: true);
		if (wide is not { Index: 0, Layout.Length: 2 } || wide.Value.Layout[1] != new SnapPlaces.Place(7, 0, 5, 12) || narrow is not { Index: 1, Layout.Length: 2 } || narrow.Value.Layout[0] != new SnapPlaces.Place(0, 0, 7, 12)
			|| odd is not { Index: 0, Layout.Length: 3 } || odd.Value.Layout[1] != new SnapPlaces.Place(0, 0, 6, 5) || SnapPlaces.Begun(big, Area) != null)
		{
			bad.Add("uneven sides");
		}
		foreach (int n in new[] { 1, 2, 5, 12 })
		{
			(int c, int r, double w, double h) = SnapPicker.Fit(n, 900.0, 860.0);
			(int c2, int r2, double w2, double h2) = SnapPicker.Fit(n, 420.0, 370.0);
			if (c * r < n || c * (w + 12.0) > 901.0 || r * (h + 12.0) > 861.0 || c2 * r2 < Math.Min(n, 2) || c2 * (w2 + 12.0) > 421.0 || r2 * (h2 + 12.0) > 371.0)
			{
				bad.Add("cards for " + n + $": {c}x{r} {w:0}x{h:0}, {c2}x{r2} {w2:0}x{h2:0}");
			}
		}
		return (bad.Count == 0, bad.Count == 0 ? "places meet, pictures hit, edges known, cards fit" : string.Join(" | ", bad));
	}

	// Windows' own bar at the top: off with ours, and back exactly as it was, on a key and a note of the test's own.
	internal static (bool Ok, string Note) Native()
	{
		const string name = "EnableSnapBar";
		string key = "Software\\AlchemySnapTest" + Environment.ProcessId, note = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "alchemy snap test " + Environment.ProcessId + ".was");
		(string where, string? qa) = (SnapNative.Where, SnapNative.QaNote);
		List<string> bad = new List<string>();
		try
		{
			using Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(key);
			(SnapNative.Where, SnapNative.QaNote) = (key, note);
			void Say(string what, bool ok)
			{
				if (!ok)
				{
					bad.Add(what + $": {k.GetValue(name) ?? "not there"}, note {(System.IO.File.Exists(note) ? System.IO.File.ReadAllText(note) : "none")}");
				}
			}
			Say("nothing of ours to put back", !SnapNative.Follow(false) && k.GetValue(name) == null);
			foreach (int? was in new int?[] { null, 1, 2 })
			{
				if (was is int v) { k.SetValue(name, v, Microsoft.Win32.RegistryValueKind.DWord); } else { k.DeleteValue(name, false); }
				Say("off with ours, was " + was, SnapNative.Follow(true) && k.GetValue(name) is 0 && SnapNative.Changed);
				Say("a second start keeps the first note, was " + was, !SnapNative.Follow(true) && System.IO.File.ReadAllText(note) == (was?.ToString() ?? "none"));
				Say("back as it was, was " + was, SnapNative.Follow(false) && k.GetValue(name) as int? == was && !SnapNative.Changed);
			}
			k.SetValue(name, 0, Microsoft.Win32.RegistryValueKind.DWord);
			Say("the user's own off stays off", !SnapNative.Follow(true) && !SnapNative.Follow(false) && k.GetValue(name) is 0 && !SnapNative.Changed);
			k.DeleteValue(name);
			SnapNative.Follow(true);
			k.SetValue(name, 1, Microsoft.Win32.RegistryValueKind.DWord);
			Say("switched on in Windows meanwhile: left so", SnapNative.Follow(false) && k.GetValue(name) is 1 && !SnapNative.Changed);
			Say("and off again at the next start", SnapNative.Follow(true) && k.GetValue(name) is 0 && SnapNative.Follow(false) && k.GetValue(name) is 1);
		}
		finally
		{
			(SnapNative.Where, SnapNative.QaNote) = (where, qa);
			Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
			try { System.IO.File.Delete(note); } catch (System.IO.IOException) { }
		}
		return (bad.Count == 0, bad.Count == 0 ? "off with ours, back as it was, the user's own choice kept" : string.Join(" | ", bad));
	}

	// Real windows: placed to the pixel, the bar over the drag, the picker filling the rest, the old size given back.
	internal static (bool Ok, string Note) Windows()
	{
		List<string> bad = new List<string>();
		List<string> note = new List<string>();
		SnapLayouts snap = new SnapLayouts { QaArea = Area };
		Window[] own = Enumerable.Range(0, 3).Select(i => new Window { Title = "Snap test " + i, Left = -5000 + i * 60, Top = 260 + i * 40, Width = 700, Height = 420, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Background = Brushes.DimGray }).ToArray();
		try
		{
			foreach (Window w in own)
			{
				w.Show();
			}
			Pump(120);
			nint[] h = own.Select(w => new WindowInteropHelper(w).Handle).ToArray();
			Rectangle half = SnapPlaces.On(Area, SnapPlaces.LeftHalf);
			SnapLayouts.FrameOf(h[0], out Rectangle first);
			snap.Put(h[0], half);
			Pump(350);
			SnapLayouts.FrameOf(h[0], out Rectangle f);
			note.Add("frame " + f);
			if (f != half)
			{
				bad.Add("placed at " + f + " instead of " + half);
			}
			// moved or pulled by an edge: told by the window itself (taken at 300,200 with 800 x 600)
			Rectangle was = new Rectangle(300, 200, 800, 600);
			(string What, Rectangle Now, bool? Moves)[] told =
			{
				("nothing yet", was, null), ("a pixel of a rounding", was with { Width = 801 }, null), ("up", was with { Y = 180 }, true), ("to the side", was with { X = 250 }, true),
				("out of a half, with its own size again", new Rectangle(300, 260, 500, 400), true), ("the top edge up", new Rectangle(300, 180, 800, 620), false),
				("the left edge", new Rectangle(280, 200, 820, 600), false), ("the lower right corner", new Rectangle(300, 200, 840, 640), false), ("the upper left corner", new Rectangle(280, 180, 820, 620), false)
			};
			bad.AddRange(told.Where(x => SnapLayouts.Moves(was, x.Now) != x.Moves).Select(x => "moved or pulled: " + x.What));
			// a drag: far away nothing, near the top the bar, on a picture the sheet over its place, away again nothing
			Point top = new Point(Area.Left + Area.Width / 2, Area.Top + 60);
			snap.QaBegin(h[1]);
			snap.Track(new Point(top.X, Area.Top + 500));
			bool quiet = !snap.QaBarUp;
			long start = System.Diagnostics.Stopwatch.GetTimestamp();
			for (int i = 0; i < 100; i++)
			{
				snap.Track(new Point(top.X + i, Area.Top + 500));
			}
			double step = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds / 100.0;
			start = System.Diagnostics.Stopwatch.GetTimestamp();
			snap.Track(top);
			note.Add($"a step of a drag {step:0.000} ms, the bar opens in {System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms");
			if (step > 2.0)
			{
				bad.Add($"a step of a drag takes {step:0.00} ms");
			}
			bool up = snap.QaBarUp;
			Rectangle right = SnapPlaces.On(Area, SnapPlaces.RightHalf);
			Point pic = snap.QaPicture(0, 1);
			for (int i = 0; i < 30; i++)
			{
				snap.Track(pic);
			}
			Rectangle sheet = snap.QaGhost;
			snap.Track(new Point(pic.X, Area.Top + 1));
			bool noneAtTop = snap.QaGhost.IsEmpty && snap.QaBarUp;
			snap.Track(pic);
			snap.QaDrop();
			Pump(350);
			SnapLayouts.FrameOf(h[1], out Rectangle g);
			if (!quiet || !up || sheet != right || !noneAtTop || g != right || snap.QaBarUp)
			{
				bad.Add($"drag: quiet={quiet} bar={up} sheet={sheet} top={noneAtTop} placed={g} bar after={snap.QaBarUp}");
			}
			// the sides: the bar beside the edge, a half at the edge, a quarter near its ends, nothing in the middle again
			Rectangle At(SnapPlaces.Place p) => SnapPlaces.On(Area, p);
			SnapPlaces.Place quarter = new SnapPlaces.Place(0, 0, 6, 6), lower = new SnapPlaces.Place(6, 6, 6, 6);
			int mid = Area.Top + 420;
			foreach (bool outline in new[] { false, true })
			{
				snap.QaBegin(h[1], outline);
				List<string> seen = new List<string>();
				void Step(string name, Point at, Rectangle want)
				{
					for (int i = 0; i < 30; i++)
					{
						snap.Track(at);
					}
					if (snap.QaGhost != want || snap.QaBarUp != (want != Rectangle.Empty))
					{
						seen.Add($"{name}: {snap.QaGhost} instead of {want}, bar={snap.QaBarUp}");
					}
				}
				Step("beside the left edge", new Point(Area.Left + 34, mid), half);
				Step("at the left edge", new Point(Area.Left, mid), half);
				Step("top left corner", new Point(Area.Left + 1, Area.Top + 8), At(quarter));
				Step("back in the middle", new Point(Area.Left + 900, mid), Rectangle.Empty);
				Step("at the right edge", new Point(Area.Right - 1, mid), right);
				Step("bottom right corner", new Point(Area.Right - 1, Area.Bottom - 5), At(lower));
				Step("away", new Point(Area.Left + 900, mid), Rectangle.Empty);
				Step("low at the right", new Point(Area.Right - 30, Area.Bottom - 200), right);
				Step("a picture", snap.QaPicture(0, 3), At(lower));   // low on the screen the list stands on its head
				// the sheet is under the dragged window, or over it when only an outline moves
				List<nint> order = new List<nint>();
				for (nint w = GetWindow(h[1], 0u); w != IntPtr.Zero; w = GetWindow(w, 2u))
				{
					order.Add(w);
				}
				int bar = order.IndexOf(snap.QaBarWindow), sheetAt = order.IndexOf(snap.QaGhostWindow), window = order.IndexOf(h[1]);
				if (bar < 0 || sheetAt < bar || outline != sheetAt < window)
				{
					seen.Add($"order: bar {bar}, sheet {sheetAt}, window {window}");
				}
				snap.QaDrop();
				Pump(350);
				SnapLayouts.FrameOf(h[1], out Rectangle put);
				if (put != At(lower) || snap.QaBarUp || !snap.QaGhost.IsEmpty)
				{
					seen.Add("let go: " + put);
				}
				bad.AddRange(seen.Select(x => (outline ? "outline, " : "") + x));
			}
			note.Add("the sides hold");
			// thrown there and let go at once: no step of the drag saw the pointer at the edge
			void Throw(string name, Point at, Rectangle want, uint age = 0u, bool resized = false)
			{
				Rectangle free = new Rectangle(Area.Left + 400, Area.Top + 200, 700, 420);
				snap.Put(h[1], free);
				Pump(220);
				snap.QaBegin(h[1]);
				snap.Track(new Point(Area.Left + 900, mid));
				if (resized)
				{
					SetWindowPos(h[1], IntPtr.Zero, free.Left, free.Top, 900, 420, 0x14u);
				}
				SnapLayouts.FrameOf(h[1], out Rectangle before);
				snap.QaPointer = at;
				snap.QaDrop(age);
				snap.QaPointer = null;
				Pump(260);
				SnapLayouts.FrameOf(h[1], out Rectangle put);
				if (put != (want == Rectangle.Empty ? before : want))
				{
					bad.Add($"thrown, {name}: {put} instead of {(want == Rectangle.Empty ? before : want)}");
				}
			}
			Throw("left", new Point(Area.Left, mid), half);
			Throw("right", new Point(Area.Right - 1, mid), right);
			Throw("corner", new Point(Area.Right - 1, Area.Bottom - 3), At(lower));
			Throw("not quite at the edge", new Point(Area.Left + 30, mid), Rectangle.Empty);
			Throw("news of it late", new Point(Area.Left, mid), Rectangle.Empty, age: 200u);
			Throw("resized up to the edge", new Point(Area.Right - 1, mid), Rectangle.Empty, resized: true);
			note.Add("thrown counts");
			// dragged away: the size from before
			snap.QaGiveBack(h[0], first.Size);
			Pump(350);
			SnapLayouts.FrameOf(h[0], out Rectangle back);
			if (back.Size != first.Size)
			{
				bad.Add("size given back " + back.Size + " instead of " + first.Size);
			}
		}
		finally
		{
			snap.Dispose();
			foreach (Window w in own)
			{
				w.Close();
			}
		}
		return (bad.Count == 0, string.Join(" | ", bad.Count == 0 ? note : bad));
	}

	// The chooser itself, with the focus: it stays when the placed window takes the focus back, fills one place after the
	// other, brings a maximized window to its place, and goes away when another window is really chosen. Takes the focus for
	// about three seconds, so it only runs when asked for.
	internal static (bool Ok, string Note) Chooser()
	{
		List<string> bad = new List<string>();
		List<string> note = new List<string>();
		nint user = GetForegroundWindow();
		SnapLayouts snap = new SnapLayouts { QaArea = Area };
		Window[] own = Enumerable.Range(0, 4).Select(i => new Window { Title = "Snap test " + i, Left = -5000 + i * 60, Top = 260 + i * 40, Width = 700, Height = 420, ShowInTaskbar = true, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Background = new[] { Brushes.DimGray, Brushes.SteelBlue, Brushes.IndianRed, Brushes.SeaGreen }[i] }).ToArray();
		try
		{
			foreach (Window w in own)
			{
				w.Show();
			}
			Pump(150);
			nint[] h = own.Select(w => new WindowInteropHelper(w).Handle).ToArray();
			snap.QaWindows = h;
			WindowUtil.ForceForeground(own[0]);
			Point top = new Point(Area.Left + Area.Width / 2, Area.Top + 60);
			void DropOn(int layout, int place)
			{
				snap.QaBegin(h[0]);
				snap.Track(top);
				snap.Track(snap.QaPicture(layout, place));
				snap.QaDrop();
			}
			DropOn(3, 0);   // left half, two quarters right
			for (int i = 0; i < 3; i++)
			{
				Pump(70);
				WindowUtil.ForceForeground(own[0]);   // the window that was let go takes the focus back
			}
			Pump(350);
			SnapPicker? p = snap.QaPicker;
			note.Add($"after the focus went back three times: up={p?.IsVisible} active={p?.IsActive} pictures={p?.QaLive}");
			if (p is not { IsVisible: true, IsActive: true } || p.QaLive != 3)
			{
				bad.Add(note[^1]);
				return (false, string.Join(" | ", bad));
			}
			Rectangle up = SnapPlaces.On(Area, new SnapPlaces.Place(6, 0, 6, 6)), low = SnapPlaces.On(Area, new SnapPlaces.Place(6, 6, 6, 6));
			bool listed = p.QaChoose(h[1]);
			Pump(450);
			SnapLayouts.FrameOf(h[1], out Rectangle a);
			bool second = p.IsVisible;
			bool listed2 = p.QaChoose(h[2]);
			Pump(450);
			SnapLayouts.FrameOf(h[2], out Rectangle b);
			note.Add($"filled {a} and {b}");
			if (!listed || !listed2 || !second || a != up || b != low || snap.QaPicker != null)
			{
				bad.Add($"filling: listed={listed},{listed2} stays={second} {a} instead of {up}, {b} instead of {low}, closed={snap.QaPicker == null}");
			}
			// the way Windows tells it: a drag begins, the window is put against the side, the drag ends
			snap.Start();
			NotifyWinEvent(10u, h[0], 0, 0);
			Pump(120);
			Rectangle side = SnapPlaces.On(Area, SnapPlaces.LeftHalf);
			snap.Track(new Point(Area.Left + 700, Area.Top + 600));   // away and back to the side it came from
			SetWindowPos(h[0], IntPtr.Zero, side.Left - 7, side.Top, side.Width + 14, side.Height + 7, 0x14u);
			NotifyWinEvent(11u, h[0], 0, 0);
			WindowUtil.ForceForeground(own[0]);
			Pump(1200);
			SnapLayouts.FrameOf(h[0], out Rectangle c);
			note.Add($"let go at the side at {c}: up={snap.QaPicker?.IsVisible}");
			p = snap.QaPicker;
			bool there = p?.IsVisible == true;
			WindowUtil.ForceForeground(own[3]);
			Pump(300);
			bool gone = snap.QaPicker == null;
			// thrown against the right side, told by Windows' own events: their time counts too
			Rectangle rightHalf = SnapPlaces.On(Area, SnapPlaces.RightHalf);
			NotifyWinEvent(10u, h[0], 0, 0);
			Pump(60);
			snap.Track(new Point(Area.Left + 700, Area.Top + 600));
			snap.QaPointer = new Point(Area.Right - 1, Area.Top + 500);
			NotifyWinEvent(11u, h[0], 0, 0);
			Pump(500);
			snap.QaPointer = null;
			SnapLayouts.FrameOf(h[0], out Rectangle threw);
			note.Add($"thrown right at {threw}: up={snap.QaPicker?.IsVisible}");
			if (threw != rightHalf || snap.QaPicker?.IsVisible != true)
			{
				bad.Add(note[^1]);
			}
			WindowUtil.ForceForeground(own[3]);
			Pump(300);
			// a mere click on the title bar of a window that stands at the side offers nothing
			NotifyWinEvent(10u, h[0], 0, 0);
			Pump(40);
			NotifyWinEvent(11u, h[0], 0, 0);
			Pump(500);
			if (!there || !gone || snap.QaPicker != null)
			{
				bad.Add($"let go at the side: up={there}, closed when another window is chosen={gone}, after a click up={snap.QaPicker != null}");
			}
		}
		finally
		{
			snap.Dispose();
			foreach (Window w in own)
			{
				w.Close();
			}
			if (user != IntPtr.Zero)
			{
				SetForegroundWindow(user);
			}
		}
		return (bad.Count == 0, string.Join(" | ", bad.Count == 0 ? note : bad));
	}

	[System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetWindow(nint h, uint what);

	[System.Runtime.InteropServices.DllImport("user32.dll")] private static extern void NotifyWinEvent(uint ev, nint h, int obj, int child);

	[System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int cx, int cy, uint flags);

	[System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetForegroundWindow();

	[System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint h);

	internal static void Pictures(string outDir)
	{
		Brush body = new SolidColorBrush(TaskbarTheme.ChromeColor());
		SnapStrip strip = new SnapStrip(SnapPlaces.For(Area, 1.0)) { Hot = (3, 1) };
		Save(SnapSurface.Picture(new Border { Padding = new Thickness(14.0), Child = strip }, body, SnapBar.WidthFor(strip.Layouts.Count), SnapBar.HeightDip), Path.Combine(outDir, "snap-bar.png"));
		SnapStrip tall = new SnapStrip(SnapPlaces.For(Area, 1.0), 1.0, tall: true) { Hot = (0, 0) };
		double high = SnapStrip.HeightOf(tall.Layouts.Count, 1.0) + 28.0;
		Save(SnapSurface.Picture(new Border { Padding = new Thickness(14.0), Child = tall }, body, SnapBar.SideWidthDip, high), Path.Combine(outDir, "snap-bar-side.png"));
		SnapLayouts snap = new SnapLayouts();
		(nint, string)[] some = { (0, "Inbox - Mail"), (0, "Quarterly plan - Editor"), (0, "Music"), (0, "general - Chat"), (0, "Pictures"), (0, "Calculator") };
		SnapPicker picker = new SnapPicker(snap, Area, 1.0, SnapPlaces.For(Area, 1.0)[0], 0, 0, some.ToList());
		Save(SnapSurface.Picture(picker.Build(some.ToList(), 940.0, 996.0), body, 940.0, 996.0), Path.Combine(outDir, "snap-picker.png"));
		Save(SnapSurface.Picture(picker.Build(some.Take(3).ToList(), 940.0, 488.0), body, 940.0, 488.0), Path.Combine(outDir, "snap-picker-quarter.png"));
		picker.Close();
	}

	private static void Save(BitmapSource s, string path)
	{
		PngBitmapEncoder png = new PngBitmapEncoder();
		png.Frames.Add(BitmapFrame.Create(s));
		using FileStream f = File.Create(path);
		png.Save(f);
	}

	// ----- learning

	private static readonly string[] Names = { "Browser", "Chat", "Mail", "Editor", "Music", "Old Tool", "Notes", "Calculator", "Uninstall Editor", "Paint" };

	private static AppEntry Prog(string name) => new AppEntry { Name = name, LaunchPath = @"C:\Programs\" + name.Replace(" ", "") + ".exe", TileBrush = Brushes.Transparent };

	private static string Key(string name) => "exe:" + name.Replace(" ", "").ToLowerInvariant() + ".exe";

	private static PinnedApp Pin(string name) => new PinnedApp { Name = name, LaunchPath = Prog(name).LaunchPath, ExePath = Prog(name).LaunchPath };

	// Thirty days with a habit: browser and chat every day, mail and editor on most, music now and then; the old tool never.
	internal static HabitAdvice.Facts Sample(AppEntry[]? apps = null)
	{
		apps ??= Names.Select(Prog).ToArray();
		Habits.Book b = new Habits.Book { Seen = 30, Used = 20.0 };
		for (int i = 3; i < 8; i++)
		{
			b.Days[i] = 14.0;
			b.Days[i + 8] = 6.0;
		}
		void Uses(string key, string name, double days, double turns, params int[] parts)
		{
			Habits.Entry e = new Habits.Entry { Name = name, Used = days, Turns = turns, Minutes = turns * 4.0, At = 30 };
			foreach (int p in parts)
			{
				e.Days[p] = days * 0.7;
				e.Days[p + 8] = days * 0.3;
			}
			b.Apps[key] = e;
		}
		Uses(Key("Browser"), "Browser", 19.0, 420.0, 3, 4, 5, 6, 7);
		Uses(Key("Chat"), "Chat", 18.0, 300.0, 4, 5, 6, 7);
		Uses(Key("Mail"), "Mail", 14.0, 120.0, 3, 4);
		Uses(Key("Editor"), "Editor", 13.0, 160.0, 4, 5, 6);
		Uses(Key("Music"), "Music", 6.0, 30.0, 6, 7);
		Dictionary<string, int> starts = new Dictionary<string, int> { ["Notes"] = 20, ["Calculator"] = 12, ["Uninstall Editor"] = 30, ["Browser"] = 20 };
		long now = DateTime.UtcNow.Ticks;
		return new HabitAdvice.Facts(b, Habits.Sort(apps, _ => null), new[] { "Old Tool", "Music", "Chat", "Browser", "Mail" }.Select(Pin).ToList(),
			new List<string> { Prog("Paint").LaunchPath, Prog("Chat").LaunchPath, "win81:pcsettings" }, p => starts.TryGetValue(Path.GetFileNameWithoutExtension(p).Replace("UninstallEditor", "Uninstall Editor"), out int n) ? (n, now) : (0, 0L), DateTime.Now);
	}

	internal static (bool Ok, string Note) Advice()
	{
		HabitAdvice.Facts f = Sample();
		HabitAdvice.Plan plan = HabitAdvice.Arrange(f);
		string bar = string.Join(",", plan.Bar.Select(p => p.Name)), start = string.Join(",", plan.Start.Select(p => Path.GetFileNameWithoutExtension(p.Replace("win81:", ""))));
		List<HabitAdvice.Change> one = HabitAdvice.Suggest(f);
		string ones = string.Join(",", one.Select(c => c.Move + " " + c.Name));
		// carrying the single changes out leaves nothing to propose
		foreach (HabitAdvice.Change c in one)
		{
			HabitAdvice.Edit(c, f.Bar, f.Start, f.Shelf);
		}
		int left = HabitAdvice.Suggest(f).Count;
		HabitAdvice.Settle(f.Book, plan);
		HabitAdvice.Facts done = f with { Bar = plan.Bar, Start = plan.Start };
		bool settled = !HabitAdvice.Arrange(done).Any;
		HabitAdvice.Facts early = Sample();
		early.Book.Seen = 3;
		HabitAdvice.Facts bare = Sample() with { Shelf = new Habits.Shelf() };   // learning just switched on, the programs not listed yet
		bool ok = bar == "Browser,Chat,Editor,Mail,Music" && start == "Notes,Calculator,OldTool,pcsettings" && ones == "ToBar Editor,OffBar Old Tool,ToStart Notes,ToStart Calculator" && left == 0 && settled
			&& !HabitAdvice.Arrange(early).Any && HabitAdvice.Suggest(early).Count == 0 && !HabitAdvice.Arrange(bare).Any && HabitAdvice.Suggest(bare).Count == 0;
		return (ok, $"taskbar {bar} | start {start} | one by one {ones} | left {left} settled {settled}");
	}

	// The result these letters meant goes first, but not past an exact name.
	internal static (bool Ok, string Note) Search()
	{
		(bool ok, string order) Run(string id, int topMatch)
		{
			AppEntry a = Prog("Paint"), b = Prog("Browser");
			SystemHit? none = null;
			Dictionary<SearchGroup, List<Win7StartMenu.SearchResult>> g = new Dictionary<SearchGroup, List<Win7StartMenu.SearchResult>>
			{
				[SearchGroup.Programs] = new List<Win7StartMenu.SearchResult> { new Win7StartMenu.SearchResult(a, none, topMatch, topMatch, a.Name), new Win7StartMenu.SearchResult(b, none, 200, 200, b.Name) }
			};
			List<SearchGroup> order = Win7StartMenu.OrderGroups(g);
			bool moved = Win7StartMenu.PutFirst(g, order, id);
			return (moved, string.Join(",", g[SearchGroup.Programs].Select(r => r.Name)));
		}
		(bool m1, string o1) = Run(Prog("Browser").LaunchPath, 500);
		(bool m2, string o2) = Run(Prog("Browser").LaunchPath, SearchScore.Exact);
		(bool m3, string o3) = Run("gone", 500);
		return (m1 && o1 == "Browser,Paint" && !m2 && o2 == "Paint,Browser" && !m3 && o3 == "Paint,Browser", o1 + " | exact: " + o2 + " | unknown: " + o3);
	}

	// A folder with habits.json, taskbar-pins.json, settings.json and usage.json: says what the arrangement would be.
	internal static void Try(string dir, string outFile)
	{
		List<AppEntry> apps = AppInventory.EnumerateAppsFolderStable().Select(t => t.Item1).ToList();
		Habits.Shelf shelf = Habits.Sort(apps.ToArray(), Win81Layer.App.StartMenuShortcutTarget);
		using JsonDocument usage = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "usage.json")).TrimStart('\uFEFF'));
		using JsonDocument settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "settings.json")).TrimStart('\uFEFF'));
		Dictionary<string, (int, long)> starts = usage.RootElement.GetProperty("Apps").EnumerateObject().ToDictionary(p => p.Name, p => (p.Value.GetProperty("Count").GetInt32(), p.Value.GetProperty("LastUsedTicks").GetInt64()), StringComparer.OrdinalIgnoreCase);
		HabitAdvice.Facts f = new HabitAdvice.Facts(Habits.Read(File.ReadAllText(Path.Combine(dir, "habits.json")))!, shelf, JsonSerializer.Deserialize<List<PinnedApp>>(File.ReadAllText(Path.Combine(dir, "taskbar-pins.json")).TrimStart('\uFEFF'))!,
			settings.RootElement.GetProperty("Win7StartMenuPins").EnumerateArray().Select(e => e.GetString()!).ToList(), p => starts.TryGetValue(p, out (int, long) s) ? s : (0, 0L), DateTime.Now);
		HabitAdvice.Plan plan = HabitAdvice.Arrange(f);
		List<string> lines = new List<string> { apps.Count + " programs", "taskbar: " + string.Join(", ", plan.Bar.Select(b => b.Name + " <" + Habits.KeyFor(b) + ">")), "start: " + string.Join(", ", plan.Start.Select(p => apps.FirstOrDefault(a => a.LaunchPath == p)?.Name ?? p)) };
		lines.AddRange(plan.Changes.Select(c => c.Move + " " + c.Name + ": " + c.Why));
		lines.Add("one by one: " + string.Join(", ", HabitAdvice.Suggest(f).Select(c => c.Move + " " + c.Name)));
		foreach (int hour in new[] { 10, 13, 16, 19, 22 })
		{
			DateTime at = DateTime.Today.AddHours(hour);
			lines.Add(hour + ":00  " + string.Join(", ", f.Book.Apps.Select(a => (a.Value.Name, C: Habits.Chance(f.Book, a.Key, Habits.PartOf(at)))).OrderByDescending(a => a.C).Take(7).Select(a => $"{a.Name} {a.C:0.00}")));
		}
		lines.AddRange(f.Book.Apps.Keys.Where(k => !shelf.ByKey.ContainsKey(k)).Select(k => "not in the list of programs: " + k));
		File.WriteAllLines(outFile, lines);
	}
}
