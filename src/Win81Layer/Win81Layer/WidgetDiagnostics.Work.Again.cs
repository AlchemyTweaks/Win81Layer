#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// What went wrong once with the work cards: under another window, with a drop, a drive that is away, a unit or a time that is typed, and a day
// on which the clocks are changed. Files, drives and other PCs are made up here; nothing is opened and nothing is written.
internal static partial class WorkDiagnostics
{
	private static void Again(string outDir, Action<BitmapSource, string> save, Action<string, bool, string> check)
	{
		DateTime now = new DateTime(2027, 1, 1, 10, 24, 0);
		(Func<DateTime> clock, Func<string, bool> on, Func<long> idle) = (WorkDesk.Clock, WorkClock.On, RestView.Idle);
		(Func<string, WorkReach> shelf, Func<string, bool> far, Func<string, WorkReach> there, Action<string> start, Action<string> sign) = (ShelfView.There, WorkOpen.Far, WorkOpen.There, WorkOpen.Start, WorkOpen.Sign);
		(Func<string, FileAttributes> is_, Func<string, int, ImageSource?> photo, Func<string, int, ImageSource?> icon) = (WorkPictures.Is, WorkPictures.Photo, WorkPictures.Icon);
		Func<DependencyObject, object, DragDropEffects, DragDropEffects> drag = ShelfView.Drag;
		CultureInfo was = CultureInfo.CurrentCulture;
		CultureInfo.CurrentCulture = new CultureInfo("en-US");
		WorkDesk.Clock = () => now;
		WidgetTone mac = WidgetTone.Of(StyleKind.Mac, true);
		try
		{
			(ShelfView.There, WorkOpen.Far, WorkOpen.There, WorkOpen.Start, WorkOpen.Sign) = (_ => WorkReach.Here, _ => false, _ => WorkReach.Here, _ => { }, _ => { });
			(WorkPictures.Is, WorkPictures.Photo, WorkPictures.Icon) = (_ => FileAttributes.Normal, (_, _) => null, (_, _) => null);
			Try("work-rest-covered", () => RestCovered(mac, () => now, t => now = t));
			Try("work-rest-full-screen", () => RestFull(mac));
			Try("work-drop-never-moves", () => Dropped(mac));
			Try("work-dragged-out", () => DraggedOut(mac));
			Try("work-clipboard-covered", () => ClipboardCovered(mac));
			Try("work-open-far", () => OpenFar(mac));
			Try("work-open-shut", () => OpenShut(mac));
			Try("work-folders-cloud", Cloud);
			Try("work-pictures-cloud", CloudPictures);
			Try("work-shelf-looks-again", () => LooksAgain(mac));
			Try("work-units-typed", () => Units(mac));
			Try("work-unit-names", Names);
			Try("work-fuel-zero", () => Fuel(mac));
			Try("work-times-typed", () => Times(mac));
			Try("work-clock-change", ClockChange);
			Try("work-kinds-filled", () =>
			{
				string[] left = WidgetKind.All.Where(k => k.Make() is WorkView && !WorkDesk.Kinds.Contains(k.Id)).Select(k => k.Id).ToArray();
				return (left.Length == 0, left.Length == 0 ? "all" : "not once the book is read: " + string.Join(" ", left));
			});
			AgainShown(save, Path.Combine(outDir, "work-again.png"));
		}
		finally
		{
			CultureInfo.CurrentCulture = was;
			(WorkDesk.Clock, WorkClock.On, RestView.Idle) = (clock, on, idle);
			(ShelfView.There, WorkOpen.Far, WorkOpen.There, WorkOpen.Start, WorkOpen.Sign) = (shelf, far, there, start, sign);
			(WorkPictures.Is, WorkPictures.Photo, WorkPictures.Icon, ShelfView.Drag) = (is_, photo, icon, drag);
			WorkDesk.Use(new WorkBook());
		}

		void Try(string name, Func<(bool, string)> what)
		{
			(bool ok, string says) result;
			try
			{
				result = what();
			}
			catch (Exception ex)
			{
				result = (false, ex.GetType().Name + ": " + ex.Message);
			}
			check(name, result.ok, result.says);
		}
	}

	// ----- a window over the cards, as far off the screen as they are

	private sealed class Cover : IDisposable
	{
		private readonly HwndSource _over;

		internal Cover(bool topmost = false)
		{
			_over = new HwndSource(new HwndSourceParameters("Over the cards") { WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x08000080, PositionX = -9100, PositionY = -9100, Width = 1000, Height = 1000 });   // POPUP; NOACTIVATE, TOOLWINDOW
			_over.RootVisual = new Border { Background = Brushes.DimGray };
			SetWindowPos(_over.Handle, topmost ? -1 : 0, 0, 0, 0, 0, 0x53u);   // NOSIZE, NOMOVE, NOACTIVATE, SHOWWINDOW
		}

		public void Dispose() => _over.Dispose();
	}

	private static bool Topmost(WidgetWindow w) => (GetWindowLong(w.Handle, -20) & 8) != 0;

	private static (bool, string) RestCovered(WidgetTone tone, Func<DateTime> now, Action<DateTime> set)
	{
		WorkBook b = new WorkBook();
		WorkDesk.Use(b);
		RestView.Idle = () => 0L;
		WorkClock.On = k => k == "rest";
		WidgetWindow w = Open("rest", "M", tone);
		Widgets.QaOpen(w, true);
		try
		{
			using Cover over = new Cover();
			bool covered = !w.Seen() && !Topmost(w);
			set(now().AddMinutes(20.0));
			WorkClock.Look();
			InSight(w);
			bool comes = b.RestFrom > 0L && w.InFront && Topmost(w) && w.Seen();
			w.Refresh(Environment.TickCount64, false);
			long step = w.Due - Environment.TickCount64;
			bool counts = step <= 1100L;
			bool rests, back, stays;
			using (new Cover(topmost: true))
			{
				// (something lies over it now: it does not count the seconds for nobody, and at the end it goes back all the same)
				w.Refresh(Environment.TickCount64, false);
				rests = !w.Seen() && w.Due - Environment.TickCount64 > 15000L && w.Late;
				set(now().AddSeconds(20.0));
				WorkClock.Look();
				back = b.RestFrom == 0L && !w.InFront && !Topmost(w);
			}
			b.RestStay = true;
			set(now().AddMinutes(20.0));
			WorkClock.Look();
			w.Refresh(Environment.TickCount64, false);
			stays = b.RestFrom > 0L && !w.InFront && !Topmost(w) && w.Due - Environment.TickCount64 > 15000L;
			return (covered && comes && counts && rests && back && stays, $"covered {covered}, comes {comes}, each second {counts} ({step} ms), not for nobody {rests}, goes back {back}, stays behind if wanted {stays}");
		}
		finally
		{
			Widgets.QaOpen(w, false);
			w.Leave(false);
		}
	}

	private static (bool, string) RestFull(WidgetTone tone)
	{
		WorkDesk.Use(new WorkBook { RestFrom = WorkDesk.Utc.Ticks, RestAt = WorkDesk.Utc.AddSeconds(20.0).Ticks });
		WidgetWindow w = Open("rest", "M", tone);
		Widgets.QaOpen(w, true);
		string screen = Widgets.ScreenOf(w.Item).DeviceName;
		try
		{
			bool front = Topmost(w);
			Widgets.Fullscreen(screen, true);
			bool away = !Topmost(w);
			Widgets.Fullscreen(screen, false);
			bool again = Topmost(w);
			return (front && away && again, $"in front {front}, under the film {away}, in front again {again}");
		}
		finally
		{
			Widgets.Fullscreen(screen, false);
			Widgets.QaOpen(w, false);
			w.Leave(false);
		}
	}

	// ----- dropping and dragging out

	private static DragDropEffects Raise(WidgetWindow w, RoutedEvent what, IDataObject data, DragDropEffects allowed)
	{
		DragEventArgs e = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, new object[] { data, DragDropKeyStates.None, allowed, w, new Point(20.0, 20.0) }, null)!;
		e.RoutedEvent = what;
		w.RaiseEvent(e);
		return e.Effects;
	}

	private static (bool, string) Dropped(WidgetTone tone)
	{
		WorkBook b = new WorkBook();
		WorkDesk.Use(b);
		WidgetWindow w = Open("shelf", "M", tone);
		DataObject link = new DataObject(DataFormats.UnicodeText, "https://www.wikipedia.org/"), file = new DataObject(DataFormats.FileDrop, new[] { "D:\\Work\\Offer.docx" }), words = new DataObject(DataFormats.UnicodeText, "only words");
		const DragDropEffects C = DragDropEffects.Copy, M = DragDropEffects.Move, L = DragDropEffects.Link;
		List<string> wrong = new List<string>();
		foreach ((string name, DataObject data, DragDropEffects allowed, DragDropEffects answer) in new[] { ("link", link, C | M | L, L), ("link", link, C | M, C), ("link", link, M, DragDropEffects.None), ("file", file, C | M | L, L), ("file", file, C | M, C), ("file", file, M, DragDropEffects.None), ("words", words, C | M | L, DragDropEffects.None) })
		{
			b.Shelf.Clear();
			DragDropEffects over = Raise(w, DragDrop.DragOverEvent, data, allowed), drop = Raise(w, DragDrop.DropEvent, data, allowed);
			if (over != answer || drop != answer || b.Shelf.Count != (answer == DragDropEffects.None ? 0 : 1))
			{
				wrong.Add($"{name}, {allowed} allowed: over {over}, dropped {drop}, {b.Shelf.Count} on the shelf");
			}
		}
		w.Leave(false);
		return (wrong.Count == 0, wrong.Count == 0 ? "a link or a copy, never moved" : string.Join(" | ", wrong));
	}

	private static (bool, string) DraggedOut(WidgetTone tone)
	{
		const string Link = "https://www.wikipedia.org/";
		WorkBook b = new WorkBook();
		WorkDesk.Use(b);
		WidgetWindow one = Open("shelf", "M", tone, i => i.Set["leave"] = "1"), two = Open("shelf", "M", tone);
		DataObject link = new DataObject(DataFormats.UnicodeText, Link);
		DragDropEffects allowed = DragDropEffects.None;
		one.View.Take(link);
		one.View.Take(link);
		// taken out to somewhere else: it goes, the first time as well
		ShelfView.Drag = (_, _, may) =>
		{
			allowed = may;
			return DragDropEffects.Copy;
		};
		((ShelfView)one.View).Pull(new Border(), new[] { Link });
		bool left = b.Shelf.Count == 0 && (allowed & DragDropEffects.Move) == 0;
		// put down on the other shelf card, or on this one: it is still on the shelf
		one.View.Take(link);
		bool stays = true;
		foreach (WidgetWindow to in new[] { two, one })
		{
			ShelfView.Drag = (_, data, _) =>
			{
				to.View.Take((IDataObject)data);
				return DragDropEffects.Link;
			};
			((ShelfView)one.View).Pull(new Border(), new[] { Link });
			stays &= b.Shelf.Count == 1;
		}
		one.Leave(false);
		two.Leave(false);
		return (left && stays, $"left the first time {left}, stays from shelf to shelf {stays}");
	}

	// ----- clipboard

	private static (bool, string) ClipboardCovered(WidgetTone tone)
	{
		WidgetWindow w = Open("clipboard", "M", tone);
		Widgets.QaOpen(w, true);
		try
		{
			ClipboardView v = (ClipboardView)w.View;
			ClipboardView.Kept secret = new ClipboardView.Kept("1", "not for everybody", null, null), other = new ClipboardView.Kept("2", "something else", null, null);
			v.Came(ClipboardView.State.Here, new List<ClipboardView.Kept> { secret, other });
			bool first = Says(w).Contains("not for everybody", StringComparison.Ordinal);
			bool covered;
			using (new Cover())
			{
				covered = !w.Seen();
				v.Came(ClipboardView.State.Here, new List<ClipboardView.Kept> { other });
			}
			InSight(w);
			Widgets.Uncovered();
			bool asked = w.Due - Environment.TickCount64 < 1000L;
			if (asked)
			{
				w.Refresh(Environment.TickCount64, false);
			}
			string now = Says(w);
			return (first && covered && asked && !now.Contains("not for everybody", StringComparison.Ordinal) && now.Contains("something else", StringComparison.Ordinal), $"shown {first}, covered {covered}, looks again {asked}: {now}");
		}
		finally
		{
			Widgets.QaOpen(w, false);
			w.Leave(false);
		}
	}

	private static string Says(WidgetWindow w)
	{
		w.Card.UpdateLayout();
		return string.Join(" / ", Inside(w.Card).OfType<WorkRow>().Select(r => r.Title?.Text));
	}

	// ----- files that are far, gone or in the cloud

	private static (bool, string) OpenFar(WidgetTone tone)
	{
		const string Far = "\\\\made-up\\share\\Plan.docx", Near = "D:\\Work\\Offer.docx";
		WorkDesk.Use(new WorkBook { Shelf = { Far, Near }, Folders = { "\\\\made-up\\share\\Site" } });
		using ManualResetEventSlim gate = new ManualResetEventSlim();
		List<string> started = new List<string>();
		int asked = 0;
		bool answer = false;
		WorkOpen.Far = p => p.StartsWith("\\\\", StringComparison.Ordinal);
		WorkOpen.There = _ =>
		{
			Interlocked.Increment(ref asked);
			gate.Wait(5000);
			return Volatile.Read(ref answer) ? WorkReach.Here : WorkReach.Gone;
		};
		WorkOpen.Start = p =>
		{
			lock (started)
			{
				started.Add(p);
			}
		};
		WidgetWindow w = Open("shelf", "M", tone), g = Open("folders", "M", tone);
		WorkRow Row(WidgetWindow of, string id) => Inside(of.Card).OfType<WorkRow>().First(r => r.Id == id);
		Row(w, Far).Click!();
		Row(w, Far).Click!();
		Row(g, "\\\\made-up\\share\\Site").Click!();
		Row(g, "\\\\made-up\\share\\Site").Click!();
		Rest(150);
		Row(w, Far).Click!();
		Row(w, Near).Click!();
		Rest(150);
		bool waits = asked == 2 && started.SequenceEqual(new[] { Near }) && Row(w, Far).Middle.Opacity < 0.9 && Row(w, Near).Middle.Opacity == 1.0;
		gate.Set();
		Rest(200);
		w.Card.UpdateLayout();
		bool gone = started.Count == 1 && Row(w, Far).Middle.Opacity == 1.0 && AutomationProperties.GetName(Row(w, Far)).Contains("Not there", StringComparison.Ordinal) && AutomationProperties.GetName(Row(g, "\\\\made-up\\share\\Site")).Contains("Not there", StringComparison.Ordinal);
		Volatile.Write(ref answer, true);
		Row(w, Far).Click!();
		Rest(200);
		bool opens = started.SequenceEqual(new[] { Near, Far }) && !AutomationProperties.GetName(Row(w, Far)).Contains("Not there", StringComparison.Ordinal);
		w.Leave(false);
		g.Leave(false);
		return (waits && gone && opens, $"asked {asked} times, a near one opens meanwhile {waits}, said to be gone {gone}, opens when it is there {opens}");
	}

	// A PC that answers and wants a sign-in first: Windows is asked to open it, on the thread of the card's own, and nothing is called gone.
	private static (bool, string) OpenShut(WidgetTone tone)
	{
		const string File = "\\\\made-up\\share\\Plan.docx", Site = "\\\\made-up\\office\\Site";
		IOException Said(int code) => new IOException("made up", unchecked((int)0x80070000) | code);
		// what Windows says when the file, the share, the PC or the network is not there; and what it says when it does not let us in
		int[] away = { 2, 3, 15, 21, 53, 64, 67, 121, 1231, 1232 }, shut = { 5, 86, 1219, 1272, 1312, 1326, 1327, 1330, 1331, 1909 };
		string wrong = string.Join(" ", away.Where(c => WorkOpen.Of(Said(c)) != WorkReach.Gone).Concat(shut.Where(c => WorkOpen.Of(Said(c)) != WorkReach.Shut)));
		bool kinds = WorkOpen.Of(new FileNotFoundException()) == WorkReach.Gone && WorkOpen.Of(new DirectoryNotFoundException()) == WorkReach.Gone && WorkOpen.Of(new UnauthorizedAccessException()) == WorkReach.Shut;
		string exe = Path.Combine(AppContext.BaseDirectory, "Win81Layer.exe");
		bool real = WorkOpen.Ask(exe) == WorkReach.Here && WorkOpen.Ask(AppContext.BaseDirectory) == WorkReach.Here && WorkOpen.Ask(exe + ".none") == WorkReach.Gone && WorkOpen.Ask(Path.Combine(AppContext.BaseDirectory, "none", "none.txt")) == WorkReach.Gone;

		WorkDesk.Use(new WorkBook { Shelf = { File }, Folders = { Site } });
		List<string> started = new List<string>(), asked = new List<string>();
		bool signed = false;
		WorkOpen.Far = _ => true;
		WorkOpen.There = _ => Volatile.Read(ref signed) ? WorkReach.Here : WorkReach.Shut;
		ShelfView.There = _ => WorkReach.Shut;
		void Note(List<string> to, string path)
		{
			lock (to)
			{
				to.Add(path);
			}
		}
		WorkOpen.Start = p => Note(started, p);
		WorkOpen.Sign = p => Note(asked, p);
		WidgetWindow w = Open("shelf", "L", tone), g = Open("folders", "L", tone);
		WorkRow Row(WidgetWindow of, string id)
		{
			of.Card.UpdateLayout();
			return Inside(of.Card).OfType<WorkRow>().First(r => r.Id == id);
		}
		Rest(150);
		string says = Row(w, File).Under!.Text;
		Row(w, File).Click!();
		Row(g, Site).Click!();
		Rest(200);
		// (asked by Windows, and it was sent away: so it can be asked again)
		bool windows = started.Count == 0 && asked.OrderBy(a => a, StringComparer.Ordinal).SequenceEqual(new[] { Site, File }) && says == "No access now" && Row(w, File).Under!.Text == says && Row(w, File).Middle.Opacity == 1.0 && !AutomationProperties.GetName(Row(g, Site)).Contains("Not there", StringComparison.Ordinal);
		asked.Clear();
		WorkOpen.Open(File, WorkOpen.Show, delegate { }, _ => { });
		Rest(150);
		bool folder = asked.SequenceEqual(new[] { "\\\\made-up\\share" });
		asked.Clear();
		WorkOpen.Sign = p =>
		{
			Note(asked, p);
			Volatile.Write(ref signed, true);
		};
		Row(w, File).Click!();
		Rest(150);
		bool open = asked.Count == 1 && started.Count == 0 && Row(w, File).Under!.Text == "\\\\made-up\\share";
		Row(w, File).Click!();
		Rest(150);
		bool after = asked.Count == 1 && started.SequenceEqual(new[] { File });
		w.Leave(false);
		g.Leave(false);
		(ShelfView.There, WorkOpen.Far, WorkOpen.There, WorkOpen.Start, WorkOpen.Sign) = (_ => WorkReach.Here, _ => false, _ => WorkReach.Here, _ => { }, _ => { });
		return (wrong.Length == 0 && kinds && real && windows && folder && open && after, $"wrong codes [{wrong}], kinds {kinds}, real files {real}, Windows is asked {windows} ({says}), for its folder {folder}, open once signed in {open}, and then as always {after}");
	}

	private static (bool, string) Cloud()
	{
		const FileAttributes Marked = FileAttributes.Directory | FileAttributes.ReparsePoint;
		bool rule = FoldersView.Enters(Marked, () => null) && !FoldersView.Enters(Marked, () => "D:\\Elsewhere") && FoldersView.Enters(FileAttributes.Directory, () => throw new InvalidOperationException());
		// (Windows' own names for packaged programs carry the same mark as what OneDrive keeps: only their names and times are read)
		string marked = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps");
		if (!Directory.Exists(marked) || !new DirectoryInfo(marked).EnumerateFiles().Any(f => (f.Attributes & FileAttributes.ReparsePoint) != 0))
		{
			return (rule, "links are passed by; no marked file on this PC to look for");
		}
		FoldersView.Newest n = FoldersView.Find(marked, 1500);
		return (rule && n.File != null, $"links are passed by {rule}, a marked file is found {n.File != null}");
	}

	private static (bool, string) CloudPictures()
	{
		List<string> read = new List<string>(), icons = new List<string>();
		Dictionary<string, FileAttributes> files = new Dictionary<string, FileAttributes> { ["D:\\here.png"] = FileAttributes.Archive, ["D:\\cloud.png"] = FileAttributes.Archive | (FileAttributes)0x400000, ["D:\\cloud2.jpg"] = FileAttributes.Offline, ["D:\\cloud.exe"] = (FileAttributes)0x440000, ["D:\\here.exe"] = FileAttributes.Archive, ["D:\\folder.png"] = FileAttributes.Directory };
		WorkPictures.Is = p => files[p];
		WorkPictures.Photo = (p, _) =>
		{
			read.Add(Path.GetFileName(p));
			return null;
		};
		WorkPictures.Icon = (p, _) =>
		{
			icons.Add(Path.GetFileName(p));
			return null;
		};
		string[] sheets = files.Keys.Where(p => WorkPictures.Make(p, 42).Sheet).Select(p => Path.GetFileName(p)).ToArray();
		(WorkPictures.Is, WorkPictures.Photo, WorkPictures.Icon) = (_ => FileAttributes.Normal, (_, _) => null, (_, _) => null);
		return (read.SequenceEqual(new[] { "here.png", "here.exe" }) && sheets.SequenceEqual(new[] { "cloud.exe" }) && icons.SequenceEqual(new[] { "here.png", "cloud.png", "cloud2.jpg", "here.exe", "folder.png" }), "looked into " + string.Join(" ", read) + "; icon of " + string.Join(" ", icons) + "; a sheet for " + string.Join(" ", sheets));
	}

	private static (bool, string) LooksAgain(WidgetTone tone)
	{
		const string Far = "\\\\made-up\\share\\Plan.docx", Near = "D:\\Work\\Offer.docx", Stick = "E:\\Notes.txt";
		WorkDesk.Use(new WorkBook { Shelf = { Far, Near, Stick } });
		using ManualResetEventSlim gate = new ManualResetEventSlim();
		HashSet<string> here = new HashSet<string> { Near, Far };
		int drawn = 0;
		ShelfView.There = p =>
		{
			if (p == Far)
			{
				gate.Wait(5000);
			}
			lock (here)
			{
				return here.Contains(p) ? WorkReach.Here : WorkReach.Gone;
			}
		};
		WorkPictures.Icon = (p, _) =>
		{
			if (p == Stick)
			{
				Interlocked.Increment(ref drawn);
			}
			return null;
		};
		WidgetWindow w = Open("shelf", "M", tone);
		ShelfView v = (ShelfView)w.View;
		bool Gone(string id) => AutomationProperties.GetName(Inside(w.Card).OfType<WorkRow>().Last(r => r.Id == id)).Contains("Not there", StringComparison.Ordinal);
		Rest(150);
		bool known = Gone(Stick) && !Gone(Near);   // (the other PC has not answered yet)
		gate.Set();
		lock (here)
		{
			here.Remove(Near);
			here.Add(Stick);
		}
		v.Pointed();
		Rest(150);
		bool calm = Gone(Stick) && !Gone(Near);   // (looked at just now: not again with every move of the pointer)
		int before = drawn;
		v.Looked = Environment.TickCount64 - 31000L;
		v.Pointed();
		Rest(150);
		w.Card.UpdateLayout();
		bool back = !Gone(Stick) && Gone(Near) && drawn > before;
		w.Leave(false);
		(ShelfView.There, WorkPictures.Icon) = (_ => WorkReach.Here, (_, _) => null);
		return (known && calm && back, $"one drive does not hold up another {known}, not with each move {calm}, back and gone are seen with a new picture {back}");
	}

	// ----- the converter

	private static string Answer(WidgetWindow w) => Inside(w.Card).OfType<FrameworkElement>().Select(AutomationProperties.GetName).FirstOrDefault(n => n.StartsWith("No result", StringComparison.Ordinal) || Inner(n, " is ") || Inner(n, " in ") && n.Length > 4 && (char.IsDigit(n[0]) || n[0] == '\u2013')) ?? "?";

	private static bool Inner(string text, string part) => text.IndexOf(part, StringComparison.Ordinal) > 0;

	private static void Left(WorkField f) => f.Box!.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, f.Box, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });

	private static (bool, string) Units(WidgetTone tone)
	{
		List<string> wrong = new List<string>();
		// the kind and its two units; what is typed; what stands there while it is typed; and then, once the field is left: what is kept
		foreach ((string set, string typed, string live, string kept) in new[]
		{
			("length cm in", "5 km", "5 Kilometers is 196850.4 Inches", "length km in 5"), ("length cm in", "5 km in mi", "5 Kilometers is 3.106856 Miles", "length km mi 5"),
			("length cm in", "5 in mi", "5 Centimeters is ", "length cm mi 5"), ("length cm in", "5 km in", "5 Kilometers is 196850.4 Inches", "length km in 5"),
			("length cm in", "5 in", "5 Inches is 12.7 Centimeters", "length in cm 5"), ("length cm in", "5 nonsense", "No result", "length cm in 5 nonsense"),
			("length cm in", "5 kg", "No result", "weight kg lb 5"), ("length cm in", "5 metres", "5 Meters is 196.8504 Inches", "length m in 5"), ("length cm in", "2*3", "2*3 Centimeters is 2.362205 Inches", "length cm in 2*3"),
			("length cm in", "", "1 Centimeters is 0.3937008 Inches", "length cm in "), ("length cm in", "1.5e3 m", "1.5e3 Meters is 59055.12 Inches", "length m in 1.5e3"),
			("temperature c f", "20 C", "20 Degrees Celsius is 68 Degrees Fahrenheit", "temperature c f 20"), ("temperature c f", "20 c", "20 Degrees Celsius is 68 Degrees Fahrenheit", "temperature c f 20"),
			("temperature c f", "72 f", "72 Degrees Fahrenheit is 22.22222 Degrees Celsius", "temperature f c 72"), ("temperature c f", "20 \u00B0C", "20 Degrees Celsius is 68 Degrees Fahrenheit", "temperature c f 20"),
			("volume l galus", "1/2 cup", "1/2 Cups (US) is 0.03125 Gallons (US)", "volume cup galus 1/2"),
			// a name that another unit only leads to, or has as a part of its own
			("data gb gib", "500 gigabytes", "500 Gigabytes (1000) is 465.6613 Gibibytes (1024)", "data gb gib 500"), ("data gb gib", "500 gigabyte", "500 Gigabytes (1000) is 465.6613 Gibibytes (1024)", "data gb gib 500"), ("data gb gib", "5 megabytes", "5 Megabytes (1000) is 0.004656613 Gibibytes (1024)", "data mb gib 5"),
			("weight kg lb", "5 tons", "5 Tons (US) is 10000 Pounds", "weight tonus lb 5"), ("weight kg lb", "5 ton", "5 Tons (US) is 10000 Pounds", "weight tonus lb 5"), ("weight kg lb", "5 metric tons", "5 Tonnes is 11023.11 Pounds", "weight t lb 5"), ("weight kg lb", "5 metric ton", "5 Tonnes is 11023.11 Pounds", "weight t lb 5"),
			("length cm in", "5 years", "No result", "time y min 5"), ("length cm in", "5 year", "No result", "time y min 5"), ("length cm in", "5 light years", "5 Light-years is ", "length ly in 5"), ("energy kcal kj", "5 hours", "No result", "time h min 5"), ("volume l galus", "5 centimeters", "No result", "length cm in 5"), ("area m2 sqft", "5 foot", "No result", "length ft in 5"),
			// degrees in every way they are written; those of which kind is not said are the chosen ones
			("temperature c f", "20 \u00B0c", "20 Degrees Celsius is 68 Degrees Fahrenheit", "temperature c f 20"), ("temperature c f", "72 \u00B0f", "72 Degrees Fahrenheit is 22.22222 Degrees Celsius", "temperature f c 72"), ("temperature c f", "20\u00B0", "20 Degrees Celsius is 68 Degrees Fahrenheit", "temperature c f 20"), ("temperature f c", "72\u00B0", "72 Degrees Fahrenheit is 22.22222 Degrees Celsius", "temperature f c 72"),
			("temperature f c", "72 degrees", "72 Degrees Fahrenheit is 22.22222 Degrees Celsius", "temperature f c 72"), ("temperature c f", "20 degree", "20 Degrees Celsius is 68 Degrees Fahrenheit", "temperature c f 20"), ("temperature k f", "20\u00B0", "20 Degrees Celsius is 68 Degrees Fahrenheit", "temperature c f 20"), ("temperature k c", "72 \u00B0 f", "72 Degrees Fahrenheit is 22.22222 Degrees Celsius", "temperature f c 72"),
			("temperature c f", "72 deg f", "72 Degrees Fahrenheit is 22.22222 Degrees Celsius", "temperature f c 72"), ("temperature c k", "20\u00B0 in f", "20 Degrees Celsius is 68 Degrees Fahrenheit", "temperature c f 20"), ("temperature f c", "20 degrees celsius", "20 Degrees Celsius is 68 Degrees Fahrenheit", "temperature c f 20"), ("angle rad deg", "20\u00B0", "20 Degrees is 0.3490659 Radians", "angle deg rad 20")
		})
		{
			string[] s = set.Split(' ');
			WidgetWindow w = Open("convert", "L", tone, i => (i.Set["kind"], i.Set["from"], i.Set["to"]) = (s[0], s[1], s[2]));
			WorkField f = Inside(w.Card).OfType<WorkField>().Single();
			f.Text = " ";
			f.Text = typed;
			string now = Answer(w).Replace(",", "");
			Left(f);
			string then = w.Item.Get("kind") + " " + w.Item.Get("from") + " " + w.Item.Get("to") + " " + f.Text;
			if (!now.StartsWith(live, StringComparison.Ordinal) || then != kept)
			{
				wrong.Add($"\"{typed}\" ({set}): {now}; then {then}");
			}
			w.Leave(false);
		}
		return (wrong.Count == 0, wrong.Count == 0 ? "as typed, and kept when the field is left" : string.Join(" | ", wrong));
	}

	// Every name of every unit, on the card of every kind: it gives that unit, or one of the kind that is shown whose name begins with it ("miles"
	// for miles per hour). For one and for several the same. And in the list of the calculator all are found with the words they were found with.
	private static (bool, string) Names()
	{
		List<string> wrong = new List<string>();
		CalcUnit[] every = CalcKindOf.Every.ToArray();
		static string Plain(CalcUnit u) => u.Name.Split('(', ',')[0].Trim();
		int asked = 0;
		foreach (CalcUnit u in every)
		{
			string name = Plain(u);
			foreach (string word in new[] { u.Sign, name, name.ToUpperInvariant() })
			{
				if (ConvertView.Find(word, u) is not CalcUnit own || (word == u.Sign ? own != u : own.Kind != u.Kind || Plain(own) != name))
				{
					wrong.Add(word + " on " + u.Kind.Name + ": " + ConvertView.Find(word, u)?.Name);
				}
			}
			foreach (CalcKindOf k in CalcKindOf.All)
			{
				CalcUnit? found = ConvertView.Find(name, k.From);
				asked++;
				if (found == null || Plain(found) != name && !(found.Kind == k && found.Begins(name)))
				{
					wrong.Add(name + " on " + k.Name + ": " + found?.Name);
				}
				if (name.EndsWith('s') && !name.Contains(' ') && name != "Inches" && ConvertView.Find(name.Substring(0, name.Length - 1), k.From) != found)
				{
					wrong.Add(name + " on " + k.Name + ", only one: " + ConvertView.Find(name.Substring(0, name.Length - 1), k.From)?.Name);
				}
			}
		}
		foreach ((string word, string id) in new[] { ("sea", "nmi kn"), ("light years", "ly"), ("star", "ly"), ("kilobytes", "kb kib"), ("gigabytes", "gb gib"), ("short", "tonus"), ("long", "tonuk"), ("imperial", "flozuk ptuk galuk tonuk mpguk"), ("gold", "ozt"), ("food", "kcal"), ("tyres", "bar psi"), ("car", "ct l100 kml mpgus mpguk"), ("cc", "ml"), ("air conditioning", "btuh"), ("metric tons", "t"), ("watt hours", "wh kwh") })
		{
			string got = string.Join(" ", every.Where(u => u.Matches(word)).Select(u => u.Id));
			if (got != id)
			{
				wrong.Add("the list for " + word + ": " + got);
			}
		}
		return (wrong.Count == 0, wrong.Count == 0 ? $"{every.Length} units, {asked} times asked" : wrong.Count + ": " + string.Join(" | ", wrong.Take(14)));
	}

	private static (bool, string) Fuel(WidgetTone tone)
	{
		void Kind(WidgetItem i) => (i.Set["kind"], i.Set["from"], i.Set["to"]) = ("fuel", "l100", "kml");
		WidgetWindow w = Open("convert", "L", tone, Kind);
		WorkField f = Inside(w.Card).OfType<WorkField>().Single();
		f.Text = "8";
		string eight = Answer(w);
		f.Text = "0";
		string zero = Answer(w);
		f.Text = "0.5";
		string half = Answer(w);
		w.Leave(false);
		// (and after the next start, with the 0 that was kept)
		w = Open("convert", "L", tone, i =>
		{
			Kind(i);
			i.Set["value"] = "0";
		});
		bool whole = Inside(w.Card).OfType<WorkField>().Any() && Answer(w).StartsWith("No result", StringComparison.Ordinal);
		w.Leave(false);
		return (eight.Contains("12.5", StringComparison.Ordinal) && zero.StartsWith("No result", StringComparison.Ordinal) && half.Contains("200", StringComparison.Ordinal) && whole, eight + " / " + zero + " / " + half + " / whole after a start " + whole);
	}

	private static (bool, string) Times(WidgetTone tone)
	{
		DateTime now = WorkDesk.Now;
		List<string> wrong = new List<string>();
		foreach ((string typed, int? at) in new (string, int?)[] { ("18:30", 1110), ("18.30", 1110), ("1830", 1110), ("18h30", 1110), ("930", 570), ("6", 360), ("18:", 1080), ("6 pm", 1080), ("6:30 pm", 1110), ("6.30 pm", 1110), ("0", 0), ("25", null), ("25:00", null), ("18.75", null), ("12345", null), ("soon", null), ("6:30 or so", null), ("1.1.2027", null), ("5 km", null) })
		{
			if (ConvertView.TimeOf(typed, now) != at)
			{
				wrong.Add(typed + " = " + ConvertView.TimeOf(typed, now));
			}
		}
		// what the card itself writes is understood, whatever the language
		CultureInfo was = CultureInfo.CurrentCulture;
		foreach (string name in new[] { "en-US", "en-GB", "el-GR", "de-DE", "fi-FI", "da-DK", "id-ID", "ko-KR", "ja-JP", "zh-TW", "es-MX", "sq-AL" })
		{
			CultureInfo.CurrentCulture = new CultureInfo(name);
			if (ConvertView.TimeOf(WorkWords.Clock(1110), now) != 1110)
			{
				wrong.Add(name + ": " + WorkWords.Clock(1110));
			}
		}
		CultureInfo.CurrentCulture = was;
		WidgetWindow w = Open("convert", "L", tone, i => (i.Set["kind"], i.Set["zfrom"], i.Set["zto"]) = ("zones", "London", "New York"));
		WorkField f = Inside(w.Card).OfType<WorkField>().Single();
		f.Text = "18.30";
		string right = Answer(w);
		f.Text = "25";
		string odd = Answer(w);
		bool dashes = Inside(w.Card).OfType<WorkRow>().Any() && Inside(w.Card).OfType<WorkRow>().All(r => r.End!.Text == "\u2013");
		f.Text = "";
		string present = Answer(w);
		w.Leave(false);
		bool card = right == WorkWords.Clock(810) + " in New York" && odd.StartsWith("No result", StringComparison.Ordinal) && dashes && present.EndsWith(" in New York", StringComparison.Ordinal);
		return (wrong.Count == 0 && card, (wrong.Count == 0 ? "all understood" : string.Join(" | ", wrong)) + $"; {right} / {odd} / {present}, dashes in the list {dashes}");
	}

	// The last Sunday of March at one in the night, and the one of October: in Athens the clocks are changed at four.
	private static (bool, string) ClockChange()
	{
		DateTime U(int month, int day, int hour, int minute = 0) => new DateTime(2027, month, day, hour, minute, 0, DateTimeKind.Utc);
		DateTime spring = ConvertView.Moment(U(3, 27, 23), "Athens", 18 * 60), autumn = ConvertView.Moment(U(10, 30, 22), "Athens", 18 * 60), before = ConvertView.Moment(U(3, 27, 23), "Athens", 2 * 60), none = ConvertView.Moment(U(3, 27, 23), "Athens", 3 * 60 + 30);
		return (spring == U(3, 28, 15) && autumn == U(10, 31, 16) && before == U(3, 28, 0) && none == U(3, 28, 1, 30) && spring.Kind == DateTimeKind.Utc, $"{spring:s} {autumn:s} {before:s} {none:s}");
	}

	// ----- seen: no time, no unit, no answer, and a line that waits for another PC; in each style

	private static void AgainShown(Action<BitmapSource, string> save, string file)
	{
		const string Far = "\\\\made-up\\share\\Plan for the spring.docx";
		using ManualResetEventSlim gate = new ManualResetEventSlim();
		(WorkOpen.Far, WorkOpen.There, ShelfView.There) = (p => p == Far, _ => gate.Wait(8000) ? WorkReach.Here : WorkReach.Gone, p => p.EndsWith(".xlsx", StringComparison.Ordinal) ? WorkReach.Shut : p.EndsWith(".pdf", StringComparison.Ordinal) ? WorkReach.Gone : WorkReach.Here);
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x5A, 0x6B, 0x7C)), null, new Rect(0.0, 0.0, 2000.0, 1560.0));
			double y = 0.0;
			foreach (StyleKind style in Enum.GetValues<StyleKind>())
			{
				double x = 0.0;
				foreach ((string kind, string size, string set, string typed) in new[] { ("convert", "S", "zones", "25"), ("convert", "M", "zones", "25"), ("convert", "L", "zones", "25"), ("convert", "M", "length", "5 kg"), ("convert", "L", "fuel", "0"), ("shelf", "L", "", "") })
				{
					WorkDesk.Use(new WorkBook { Shelf = { Far, "D:\\Work\\Offer.docx", "\\\\made-up\\office\\Budget.xlsx", "E:\\Old plan.pdf" } });
					WidgetWindow w = Open(kind, size, WidgetTone.Of(style, style is StyleKind.Mac or StyleKind.Windows81), i =>
					{
						i.Set["kind"] = set;
						i.Set["value"] = typed;
					});
					if (kind == "shelf")
					{
						Inside(w.Card).OfType<WorkRow>().First(r => r.Id == Far).Click!();
					}
					Rest(450);   // (until it has come)
					w.Card.UpdateLayout();
					Size of = w.Card.RenderSize;
					dc.DrawImage(Of(w.Card, of), new Rect(x, y, of.Width, of.Height));
					x += of.Width - 8.0;
					w.Leave(false);
				}
				gate.Set();
				Rest(80);
				gate.Reset();
				y += 385.0;
			}
		}
		gate.Set();
		RenderTargetBitmap shot = new RenderTargetBitmap(2000, 1560, 96.0, 96.0, PixelFormats.Pbgra32);
		shot.Render(v);
		shot.Freeze();
		save(shot, file);

		static BitmapSource Of(FrameworkElement e, Size of)
		{
			DrawingVisual one = new DrawingVisual();
			using (DrawingContext dc = one.RenderOpen())
			{
				dc.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None }, null, new Rect(of));
			}
			RenderTargetBitmap b = new RenderTargetBitmap((int)Math.Ceiling(of.Width), (int)Math.Ceiling(of.Height), 96.0, 96.0, PixelFormats.Pbgra32);
			b.Render(one);
			b.Freeze();
			return b;
		}
	}

	[DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int cx, int cy, uint flags);

	[DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint h, int index);
}
