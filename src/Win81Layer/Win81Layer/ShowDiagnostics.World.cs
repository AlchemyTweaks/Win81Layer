#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Rectangle = System.Drawing.Rectangle;

namespace Win81Layer;

// The tools opened by the way their keys open them, on screens that do not exist: over a talk that fills one, with somebody in front,
// and while screens come and go. The windows are real ones, far off the real screens, below everything and without the keyboard.
internal static partial class ShowDiagnostics
{
	private static readonly ShowScreen Hall = new ShowScreen(new Rectangle(-9000, -7000, 1280, 720), 1.0, "hall"), Desk2 = new ShowScreen(new Rectangle(-7000, -7000, 1280, 720), 1.0, "desk");

	private static void World(Action run)
	{
		BitmapSource picture = Desk(1280, 720);
		(ShowScreen.Qa, ShowScreen.QaMouse, ShowScreen.QaFront, ShowScreen.QaPicture) = (new List<ShowScreen> { Hall, Desk2 }, new System.Drawing.Point(-8400, -6700), 0, () => ShowShot.Of(picture, 1.0));
		ShellStyle.ForTest = StyleKind.Mac;
		string? zoomed = AppsKept.Get("show.zoomed"), drawn = AppsKept.Get("show.drawn");   // (how often it has said how it is used)
		try
		{
			run();
		}
		finally
		{
			ShowWindow.Now?.Leave(atOnce: true);
			ShowBreak.End();
			ShowLive.End(atOnce: true);
			foreach (ShowGround on in Enum.GetValues<ShowGround>())
			{
				ShowKept.Take(on, new Size(1.0, 1.0));
			}
			(ShowScreen.Qa, ShowScreen.QaFront, ShowScreen.QaAway, ShowScreen.QaPicture, ShellStyle.ForTest) = (null, 0, null, null, null);
			(ShowBreak.QaNow, ShowBreak.QaRing, ShowWord.QaSay) = (null, null, null);
			AppsKept.Set("show.sound", null);
			AppsKept.Set("show.zoomed", zoomed);
			AppsKept.Set("show.drawn", drawn);
		}
	}

	// A window of somebody else, on one of these screens.
	private static (Window W, nint H) Other(ShowScreen on)
	{
		Window w = new Window { Left = on.Px.X + 200.0, Top = on.Px.Y + 150.0, Width = 400.0, Height = 260.0, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
		w.Show();
		return (w, new WindowInteropHelper(w).Handle);
	}

	private static string Tried(Action what)
	{
		try
		{
			what();
			return "";
		}
		catch (Exception ex)
		{
			return ex.GetType().Name + " ";
		}
	}

	private static ShowWindow? Opened(ShowAct act, out string error)
	{
		error = Tried(() => ShowWindow.Begin(act));
		T.Rest(120);
		return ShowWindow.Now;
	}

	// ----- over something that fills the screen: a talk, a film, a browser with F11

	private static void OverATalk() => World(delegate
	{
		(Window other, nint presenter) = Other(Desk2);
		try
		{
			// (two screens: the talk fills the one the mouse is on, and who has the keyboard is the window with the notes on the other one)
			ShowScreen.QaAway = px => px == Hall.Px;
			foreach (nint front in new nint[] { 0, presenter })
			{
				ShowScreen.QaFront = front;
				foreach (ShowAct act in new[] { ShowAct.Draw, ShowAct.Zoom, ShowAct.Board })
				{
					ShowWindow? w = Opened(act, out string error);
					nint h = w?.QaHandle ?? 0;
					bool there = w is { QaGone: false, IsVisible: true, IsActive: false } && ShowScreen.Lies(h, Hall.Px) && w.QaAll.Children.Cast<UIElement>().All(c => c.Visibility != Visibility.Collapsed), away = h != 0 && PhotosFull.Has(h);
					w?.Press(Key.Escape, ModifierKeys.None);
					bool ended = T.Until(() => ShowWindow.Now == null, 3000);
					T.Check($"over a talk: {act} comes whole, the bars stay away, and Esc ends it{(front != 0 ? ", with the keyboard on the other screen" : "")}", there && away && ended && !PhotosFull.Has(h), $"{error}there {there}, bars away {away}, ended {ended}");
				}
				string wrong = Tried(ShowBreak.Toggle);
				T.Rest(60);
				ShowBreak? b = ShowBreak.QaThere;
				nint bh = b?.QaHandle ?? 0;
				bool seen = b is { IsVisible: true, IsActive: false } && b.QaFace.Visibility == Visibility.Visible && b.QaFace.QaShown.Length > 0 && ShowScreen.Lies(bh, Hall.Px), stay = bh != 0 && PhotosFull.Has(bh);
				b?.Press(Key.Escape);
				T.Check($"over a talk: the break too{(front != 0 ? ", with the keyboard on the other screen" : "")}", seen && stay && ShowBreak.QaThere == null && !ShowBreak.Runs && !PhotosFull.Has(bh), $"{wrong}there {seen}, bars away {stay}");
			}
			ShowScreen.QaAway = px => px == Desk2.Px;
			ShowWindow? plain = Opened(ShowAct.Draw, out _);
			T.Check("over a talk: where the bars are to be seen they are left as they are", plain != null && !PhotosFull.Has(plain.QaHandle));
			plain?.Leave(atOnce: true);

			// one that ran and was put away is not lost when it cannot come back
			long now = 1000000L;
			ShowBreak.QaNow = () => now;
			ShowBreak.Toggle();
			string whole = ShowBreak.LeftWords ?? "";
			ShowBreak.Toggle();
			now += 61000L;
			Func<ShowShot?>? picture = ShowScreen.QaPicture;
			ShowScreen.QaPicture = () => throw new InvalidOperationException();
			string failed = Tried(ShowBreak.Toggle);
			bool goesOn = failed.Length > 0 && ShowBreak.QaThere == null && ShowBreak.Runs;
			ShowScreen.QaPicture = picture;
			ShowBreak.Toggle();
			T.Check("over a talk: a break that runs unseen goes on when it cannot be shown", goesOn && ShowBreak.QaThere?.QaFace.QaShown == ShowCount.Words(ShowBreak.Minutes * 60 - 61), $"{failed}{whole}, then {ShowBreak.QaThere?.QaFace.QaShown}");
			ShowBreak.End();

			FakeLens lens = new FakeLens();
			(ShowLive.QaLens, ShowLive.QaMouse) = (lens, () => ShowScreen.QaMouse);
			ShowLive.Toggle();
			for (int i = 0; i < 90; i++)
			{
				ShowLive.QaStep(1.0 / 144.0);
			}
			bool large = lens.Last.Size > 1.9f;
			ShowBreak.Toggle();
			T.Check("break: it ends live zoom, or only a piece of it would be seen", large && !ShowLive.On && lens.Last == (1.0f, 0, 0) && ShowBreak.QaThere != null, $"{lens.Last}");
		}
		finally
		{
			other.Close();
		}
	});

	// What the bars themselves answer, by one that is never shown.
	private static void Bar()
	{
		TaskbarWindow bar = new TaskbarWindow(BarRole.Whole) { Left = -4000.0, Top = -4000.0 };
		Rectangle own = System.Windows.Forms.Screen.PrimaryScreen!.Bounds, next = own with { X = own.X + own.Width };
		bool before = bar.AwayOn(own);
		bar.QaHides(true);
		bool hidden = bar.AwayOn(own), other = bar.AwayOn(next);
		bar.QaHides(false);
		T.Check("bar: it says that it is away while it is, and for its own screen only", !before && hidden && !other && !bar.AwayOn(own) && !bar.IsVisible, $"before {before}, hidden {hidden}, for the next screen {other}");
	}

	// ----- screens come and go

	private static void Screens() => World(delegate
	{
		void Become(params ShowScreen[] now)
		{
			ShowScreen.Qa = now.ToList();
			ShowTools.ScreensChanged();
			T.Rest(60);
		}
		ShowScreen small = Hall with { Px = new Rectangle(-9000, -7000, 1024, 576) };

		ShowWindow w = Opened(ShowAct.Draw, out _)!;
		Stroke(w, ModifierKeys.None, false, Wave(200.0, 300.0, 400.0, 40.0));
		ShowScreen.Lay(w.QaHandle, new Rectangle(-8000, -6900, 700, 500), quiet: true);   // (as Windows moves windows about then)
		Become(Hall);
		T.Check("screens: another one goes, and the drawing stays where it is, with the bars below it", ReferenceEquals(ShowWindow.Now, w) && !w.QaGone && w.QaMarks.Length == 1 && ShowScreen.Lies(w.QaHandle, Hall.Px) && PhotosFull.Has(w.QaHandle));
		w.Down(new Point(700.0, 400.0), ModifierKeys.None, false);
		w.Moves(new Point(760.0, 440.0), ModifierKeys.None);
		Become(small, Desk2);
		bool went = w.QaGone && ShowWindow.Now == null;
		w = Opened(ShowAct.Draw, out _)!;
		bool clean = w.QaMarks.Length == 0 && w.QaNote.Text.StartsWith("Ctrl+Z", StringComparison.Ordinal);
		w.Press(Key.Z, ModifierKeys.Control);
		Point? first = w.QaMarks.Length > 0 ? w.QaMarks[0].A : null;
		T.Check("screens: its own has another size, it ends, and what was drawn is one step back in the next one", went && clean && w.QaMarks.Length == 2 && first is Point f && Math.Abs(f.X - 200.0 * 0.8) < 0.01 && Math.Abs(f.Y - 300.0 * 0.8) < 0.01, $"ended {went}, clean {clean}, {w.QaMarks.Length} marks, {first}");
		w.Press(Key.Escape, ModifierKeys.None);

		w = Opened(ShowAct.Board, out _)!;
		Stroke(w, ModifierKeys.None, false, Wave(200.0, 300.0, 400.0, 40.0));
		Become(Desk2);
		went = w.QaGone;
		ShowScreen.QaMouse = new System.Drawing.Point(-6500, -6600);
		w = Opened(ShowAct.Board, out _)!;
		T.Check("screens: a board whose screen has gone is found again on the next one", went && w.QaMarks.Length == 1 && w.QaGround == ShowGround.White && ShowScreen.Lies(w.QaHandle, Desk2.Px), $"ended {went}, {w.QaMarks.Length} marks");
		w.Press(Key.Escape, ModifierKeys.None);
		w = Opened(ShowAct.Board, out _)!;
		T.Check("screens: what somebody leaves with Esc is not kept", w.QaMarks.Length == 0 && ShowKept.QaCount == 0);
		w.Press(Key.Escape, ModifierKeys.None);

		// the break
		ShowScreen.QaMouse = new System.Drawing.Point(-8400, -6700);
		Become(Hall, Desk2);
		long now = 1000000L;
		ShowBreak.QaNow = () => now;
		ShowBreak.Toggle();
		T.Rest(60);
		ShowBreak b = ShowBreak.QaThere!;
		Become(small, Desk2);
		b.QaArrive(bar: true);
		bool fits = !b.QaGone && ShowScreen.Lies(b.QaHandle, small.Px) && Math.Abs(b.QaFace.ActualWidth - 1024.0) < 0.5 && Math.Abs(b.QaFace.ActualHeight - 576.0) < 0.5 && PhotosFull.Has(b.QaHandle);
		ShowBreak like = ShowBreak.ForTest(StyleKind.Mac, new ShowCount(ShowBreak.Minutes, () => now), b.QaFace.Behind, 1024.0, 576.0);
		like.ShowActivated = false;
		like.Show();
		T.Rest(60);
		like.QaArrive(bar: true);
		int other = Dots(Picture(b)).Zip(Dots(Picture(like)), (x, y) => x != y ? 1 : 0).Sum();
		like.Close();
		T.Check("screens: the break fits its screen again, dot for dot as one that began there", fits && other == 0, $"fits {fits}, {other} other dots");
		(Window next, nint front) = Other(small);
		ShowScreen.QaFront = front;
		b.QaElsewhere();
		T.Check("screens: and still gives way to who works there", T.Until(() => b.QaGone, 1500) && ShowBreak.Runs);
		next.Close();
		ShowScreen.QaFront = 0;
		ShowBreak.Toggle();
		b = ShowBreak.QaThere!;
		Become(Desk2);
		T.Check("screens: without its screen the break is put away, and its time goes on", b.QaGone && ShowBreak.QaThere == null && ShowBreak.Runs);
	});

	// Whether the first of two windows lies over the second.
	private static bool Over(nint window, nint other)
	{
		for (nint h = GetWindow(other, 3u); h != 0; h = GetWindow(h, 3u))
		{
			if (h == window)
			{
				return true;
			}
		}
		return false;
	}

	[DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint which);

	// ----- who is in front

	private static void InFront() => World(delegate
	{
		(Window here, nint hereH) = Other(Hall);
		(Window there, nint thereH) = Other(Desk2);
		try
		{
			ShowWindow w = Opened(ShowAct.Board, out _)!;
			Stroke(w, ModifierKeys.None, false, Wave(200.0, 300.0, 400.0, 40.0));
			w.Press(Key.T, ModifierKeys.None);
			w.Down(new Point(300.0, 420.0), ModifierKeys.None, false);
			w.Types("Questions");
			ShowBreak.Toggle();
			T.Rest(40);
			ShowScreen.QaFront = ShowBreak.QaThere!.QaHandle;
			w.QaElsewhere();
			T.Rest(450);
			bool under = Over(w.QaHandle, ShowBreak.QaThere.QaHandle);
			foreach (nint h in new[] { w.QaHandle, ShowBreak.QaThere.QaHandle })
			{
				ShowScreen.Back(h, new Rectangle(-8000, -6900, 700, 500));
			}
			ShowTools.ScreensChanged();
			T.Check("in front: moved by Windows both are put back, and the one goes on lying over the other", ShowScreen.Lies(w.QaHandle, Hall.Px) && ShowScreen.Lies(ShowBreak.QaThere.QaHandle, Hall.Px) && Over(w.QaHandle, ShowBreak.QaThere.QaHandle) == under);
			T.Check("in front: a break lies over the board, and nothing looks at it meanwhile", !w.QaGone && !w.QaLooks && ShowBreak.QaThere != null);
			ShowBreak.Toggle();
			ShowScreen.QaFront = w.QaHandle;
			T.Rest(450);
			T.Check("in front: after the break the board is there as it was", !w.QaGone && w.QaMarks.Length == 1 && w.QaNew?.Text == "Questions");
			ShowScreen.QaFront = thereH;
			T.Rest(450);
			bool stays = !w.QaGone;
			ShowScreen.QaFront = hereH;
			bool goes = T.Until(() => w.QaGone, 1500) && ShowWindow.Now == null;
			w = Opened(ShowAct.Board, out _)!;
			T.Check("in front: it stays for a window on the other screen, goes for one on its own, and comes back with all that was on it", stays && goes && w.QaMarks.Length == 2 && w.QaMarks[1].Text == "Questions" && w.QaNote.Text.StartsWith("As you left it", StringComparison.Ordinal), $"stays {stays}, goes {goes}, {w.QaMarks.Length} marks, {w.QaNote.Text}");
			w.Press(Key.Escape, ModifierKeys.None);

			// the break began over the board, and then somebody works in a window there: both go, and nothing is lost
			w = Opened(ShowAct.Board, out _)!;
			Stroke(w, ModifierKeys.None, false, Wave(200.0, 300.0, 400.0, 40.0));
			ShowBreak.Toggle();
			ShowBreak b = ShowBreak.QaThere!;
			ShowScreen.QaFront = b.QaHandle;
			w.QaElsewhere();
			T.Rest(120);
			ShowScreen.QaFront = hereH;
			b.QaElsewhere();
			T.Check("in front: a window comes over the break, and the board below it goes too", T.Until(() => b.QaGone && w.QaGone, 2000) && ShowBreak.Runs && ShowKept.QaCount == 1);
		}
		finally
		{
			here.Close();
			there.Close();
		}
	});

	// The keys of the tools are heard in front of a break too. What lies below it is not seen then, so nothing may happen to it.
	private static void KeyOverBreak() => World(delegate
	{
		long now = 1000000L;
		ShowBreak.QaNow = () => now;
		foreach (string what in new[] { "a board", "a drawing", "a black board over a drawing" })
		{
			ShowWindow w = Opened(what == "a board" ? ShowAct.Board : ShowAct.Draw, out _)!;
			if (what.StartsWith("a black", StringComparison.Ordinal))
			{
				w.Press(Key.K, ModifierKeys.None);
			}
			Stroke(w, ModifierKeys.None, false, Wave(200.0, 300.0, 400.0, 40.0));
			w.Press(Key.T, ModifierKeys.None);
			w.Down(new Point(300.0, 420.0), ModifierKeys.None, false);
			w.Types("Ques");
			ShowGround ground = w.QaGround;
			foreach (ShowAct act in new[] { ShowAct.Board, ShowAct.Draw, ShowAct.Zoom })
			{
				ShowBreak.End();
				ShowBreak.Toggle();
				T.Rest(40);
				ShowScreen.QaFront = ShowBreak.QaThere!.QaHandle;
				w.QaElsewhere();
				T.Rest(120);
				ShowTools.Do(act);
				ShowScreen.QaFront = w.QaHandle;
				T.Rest(120);
				bool same = ReferenceEquals(ShowWindow.Now, w) && !w.QaGone && w.IsVisible, whole = same && w.QaDraws && w.QaGround == ground && w.QaMarks.Length == 1 && w.QaWrites && w.QaNew?.Text == "Ques", away = ShowBreak.QaThere == null && ShowBreak.Runs;
				now += 61000L;
				ShowBreak.Toggle();
				T.Rest(30);
				string? left = ShowBreak.QaThere?.QaFace.QaShown;
				T.Check($"over the break: the key for {act} puts it away, and {what} below is there as it was", same && whole && away && left == ShowCount.Words(ShowBreak.Minutes * 60 - 61), $"there {same}, whole {whole}, the break away {away}, and later {left}");
				if (!same)
				{
					break;
				}
			}
			ShowBreak.End();
			ShowWindow.Now?.Leave(atOnce: true);
		}

		// a zoom nobody draws in yet: no key changes it unseen, and the next press of its own ends it
		ShowWindow z = Opened(ShowAct.Zoom, out _)!;
		bool still = true;
		foreach (ShowAct act in new[] { ShowAct.Draw, ShowAct.Board, ShowAct.Zoom })
		{
			ShowBreak.Toggle();
			T.Rest(40);
			ShowScreen.QaFront = ShowBreak.QaThere!.QaHandle;
			ShowTools.Do(act);
			ShowScreen.QaFront = z.QaHandle;
			still &= !z.QaGone && !z.QaDraws && z.QaGround == ShowGround.Screen && ShowBreak.QaThere == null;
		}
		ShowTools.Do(ShowAct.Zoom);
		T.Check("over the break: a zoom is left as it is, and the next press of its key ends it", still && T.Until(() => z.QaGone, 3000), $"still {still}, gone {z.QaGone}");
		ShowBreak.End();

		// a break on the other screen covers nothing here
		ShowWindow b = Opened(ShowAct.Board, out _)!;
		Stroke(b, ModifierKeys.None, false, Wave(200.0, 300.0, 400.0, 40.0));
		ShowScreen.QaMouse = new System.Drawing.Point(-6500, -6600);
		ShowBreak.Toggle();
		T.Rest(40);
		ShowScreen.QaFront = ShowBreak.QaThere!.QaHandle;
		ShowTools.Do(ShowAct.Board);
		bool closed = b.QaGone && ShowBreak.QaThere != null && ShowScreen.Lies(ShowBreak.QaThere.QaHandle, Desk2.Px);
		ShowBreak.End();
		ShowScreen.QaMouse = new System.Drawing.Point(-8400, -6700);
		b = Opened(ShowAct.Board, out _)!;
		T.Check("over the break: on the other screen it covers nothing, the key closes the board, and as nobody worked in it then it is kept", closed && b.QaMarks.Length == 1, $"closed {closed}, {b.QaMarks.Length} marks");
		b.Press(Key.Escape, ModifierKeys.None);
	});

	// Which of the two boards comes back: the one that was seen last, or the one that has something on it.
	private static void WhichBoard() => World(delegate
	{
		(Window here, nint hereH) = Other(Hall);
		try
		{
			ShowWindow Next(ShowAct act)
			{
				AppsKept.Set("show.left", null);
				ShowScreen.QaFront = 0;
				return Opened(act, out _)!;
			}
			bool Goes(ShowWindow w)
			{
				ShowScreen.QaFront = hereH;
				w.QaElsewhere();
				return T.Until(() => w.QaGone, 1500);
			}
			string Is(ShowWindow w) => $"{w.QaGround}, {w.QaMarks.Length} marks, {w.QaNote.Text}";
			bool Back(ShowWindow w, ShowGround on, int marks) => w.QaGround == on && w.QaMarks.Length == marks && w.QaDraws && w.QaNote.Text.StartsWith("As you left it", StringComparison.Ordinal);

			ShowWindow w = Next(ShowAct.Board);
			w.Press(Key.K, ModifierKeys.None);
			Stroke(w, ModifierKeys.None, false, Wave(200.0, 300.0, 400.0, 40.0));
			bool went = Goes(w);
			w = Next(ShowAct.Board);
			T.Check("boards: the black one had to go, and its key brings it back with the word", went && Back(w, ShowGround.Black, 1), Is(w));

			// both have something on them; the black one is in front
			w.Press(Key.W, ModifierKeys.None);
			Stroke(w, ModifierKeys.None, false, new Point(200.0, 200.0), new Point(300.0, 260.0));
			Stroke(w, ModifierKeys.None, false, new Point(200.0, 300.0), new Point(300.0, 360.0));
			w.Press(Key.K, ModifierKeys.None);
			went = Goes(w);
			w = Next(ShowAct.Board);
			bool black = Back(w, ShowGround.Black, 1);
			string first = Is(w);
			w.Press(Key.W, ModifierKeys.None);
			T.Check("boards: of two the one that was in front, and the other behind it", went && black && w.QaGround == ShowGround.White && w.QaMarks.Length == 2, first + "; then " + Is(w));
			went = Goes(w);
			w = Next(ShowAct.Board);
			T.Check("boards: and the white one when that was in front", went && Back(w, ShowGround.White, 2), Is(w));
			w.Press(Key.Escape, ModifierKeys.None);
			w = Next(ShowAct.Board);
			w.Press(Key.Escape, ModifierKeys.None);

			// an empty white page in front of a black one with something on it; and the same over a drawing on the screen
			w = Next(ShowAct.Board);
			w.Press(Key.Escape, ModifierKeys.None);
			T.Check("boards: with nothing kept it is the white one, and empty", ShowKept.QaCount == 0 && w.QaGround == ShowGround.White, $"{ShowKept.QaCount} kept, {w.QaGround}");
			w = Next(ShowAct.Board);
			w.Press(Key.K, ModifierKeys.None);
			Stroke(w, ModifierKeys.None, false, Wave(200.0, 300.0, 400.0, 40.0));
			w.Press(Key.W, ModifierKeys.None);
			went = Goes(w);
			w = Next(ShowAct.Draw);
			ShowTools.Do(ShowAct.Board);
			T.Check("boards: from a drawing on the screen the key leads to the one with something on it", went && Back(w, ShowGround.Black, 1), Is(w));
			ShowTools.Do(ShowAct.Board);
			bool screen = w.QaGround == ShowGround.Screen;
			ShowTools.Do(ShowAct.Board);
			T.Check("boards: back to the screen, and to the same board again", screen && w.QaGround == ShowGround.Black && w.QaMarks.Length == 1, Is(w));
			ShowTools.Do(ShowAct.Board);
			went = Goes(w);
			w = Next(ShowAct.Board);
			T.Check("boards: the last one is known too when the screen was in front", went && Back(w, ShowGround.Black, 1), Is(w));
			w.Press(Key.Escape, ModifierKeys.None);
			w = Next(ShowAct.Board);
			T.Check("boards: left with Esc it is gone, and the next one is white and empty", w.QaGround == ShowGround.White && w.QaMarks.Length == 0 && ShowKept.QaCount == 0, Is(w));
			w.Press(Key.Escape, ModifierKeys.None);
		}
		finally
		{
			here.Close();
		}
	});

	// ----- live zoom with two screens

	private static void LiveTwo()
	{
		FakeLens lens = new FakeLens();
		ShowScreen left = new ShowScreen(new Rectangle(0, 0, 1920, 1080), 1.0, "left"), right = new ShowScreen(new Rectangle(1920, 0, 1920, 1080), 1.0, "right");
		System.Drawing.Point? mouse = new System.Drawing.Point(1930, 500);
		(ShowLive.QaLens, ShowLive.QaMouse, ShowScreen.Qa) = (lens, () => mouse, new List<ShowScreen> { left, right });
		FakeKeys keys = new FakeKeys();
		ShowTools.QaKeys = keys;
		ShowTools.Switch(true);
		try
		{
			void Steps(int n = 90)
			{
				for (int i = 0; i < n; i++)
				{
					ShowLive.QaStep(1.0 / 144.0);
				}
			}
			double Seen(double p) => (p - lens.Last.X) * lens.Last.Size;
			ShowLive.Toggle();
			Steps();
			int edge = lens.Last.X;
			mouse = new System.Drawing.Point(1910, 500);
			Steps(3);
			T.Check("live: over to the other screen without a jump", Math.Abs(lens.Last.X - edge) <= 1 && ShowLive.QaView!.At == left.Px, $"{edge}, then {lens.Last.X}");
			bool seen = true;
			foreach (int x in new[] { 1500, 900, 500, 120, 0 })
			{
				mouse = new System.Drawing.Point(x, 500);
				Steps(3);
				seen &= Seen(x) is >= 0.0 and < 1920.0;
			}
			T.Check("live: the pointer is seen everywhere on it, to its far edge", seen && Seen(0.0) is > -1.0 and < 1.0, $"{lens.Last}, the edge at {Seen(0.0):0}");
			mouse = new System.Drawing.Point(1500, 900);
			Steps(3);
			(float, int, int) was = lens.Last;
			mouse = null;
			Steps(3);
			T.Check("live: nobody says where the mouse is (the lock screen), and it stays where it was", lens.Last == was && was.Item2 > 100 && was.Item3 > 100, $"{was}, then {lens.Last}");
			mouse = new System.Drawing.Point(1500, 900);

			int told = lens.Set_;
			ShowScreen.Qa = new List<ShowScreen> { left };
			ShowTools.ScreensChanged();
			T.Check("live: another screen goes, and it goes on", ShowLive.On && lens.Set_ == told + 1 && lens.Last == was);
			ShowScreen.Qa = new List<ShowScreen> { left with { Px = new Rectangle(0, 0, 1366, 768) } };
			ShowTools.ScreensChanged();
			T.Check("live: its own screen has another size, and everything is as it was", !ShowLive.On && lens.Last == (1.0f, 0, 0) && lens.Ended == 1 && keys.Has.Count == 5, $"{lens.Last}, {keys.Has.Count} keys");
			int all = lens.Set_;
			ShowTools.ScreensChanged();
			T.Check("live: while it is off nothing is asked of Windows", lens.Set_ == all && lens.Begun == 1);
		}
		finally
		{
			ShowLive.End(atOnce: true);
			ShowTools.Switch(false);
			ShowScreen.Qa = null;
		}
	}

	// ----- an input method for Japanese, Chinese or Korean

	private static void Words()
	{
		ShowWindow w = Made(ShowAct.Draw);
		bool Method() => InputMethod.GetIsInputMethodEnabled(w.QaStage);
		bool off = !Method() && !InputMethod.GetIsInputMethodEnabled(w);
		w.Press(Key.T, ModifierKeys.None);
		w.Down(new Point(500.0, 400.0), ModifierKeys.None, false);
		w.Types("ab");
		double wide = w.LineWidth;
		bool on = Method();
		bool[] taken = new[] { Key.Enter, Key.Back, Key.Up, Key.Down, Key.Escape }.Select(k => RunDiagnostics.Takes(w, w.QaStage, k, ime: true)).ToArray();
		T.Check("words: while an input method puts a word together every key is its own", taken.All(t => !t) && w.QaWrites && w.QaNew!.Text == "ab" && w.LineWidth == wide, string.Join(" ", taken) + " " + w.QaNew?.Text.Replace("\n", "|"));
		bool mine = RunDiagnostics.Takes(w, w.QaStage, Key.Enter, ime: false) && w.QaNew!.Text == "ab\n" && RunDiagnostics.Takes(w, w.QaStage, Key.Escape, ime: false) && !w.QaWrites;
		T.Check("words: it is switched on only while one writes", off && on && mine && !Method(), $"before {off}, while {on}, after {!Method()}");
		w.Leave(atOnce: true);
		ShowBreak b = ShowBreak.ForTest(StyleKind.Mac, new ShowCount(10), null, 1280.0, 720.0);
		b.ShowActivated = false;
		b.Show();
		T.Rest(30);
		bool space = RunDiagnostics.Takes(b, b, Key.Space, ime: true) && b.QaFace.QaBelow == "Held";
		T.Check("words: the keys of the break are never letters", space && !InputMethod.GetIsInputMethodEnabled(b), b.QaFace.QaBelow);
		b.Ends();
	}

	// ----- a touchpad, which says the wheel in small pieces

	private static void Touchpad()
	{
		long now = 1000000L;
		ShowBreak b = ShowBreak.ForTest(StyleKind.Mac, new ShowCount(10, () => now), null, 1280.0, 720.0);
		b.ShowActivated = false;
		b.Show();
		T.Rest(30);
		void Wheel(int delta, int times = 1)
		{
			for (int i = 0; i < times; i++)
			{
				b.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = UIElement.MouseWheelEvent });
			}
		}
		Wheel(12, 9);
		string nine = b.QaFace.QaShown;
		Wheel(12);
		string ten = b.QaFace.QaShown;
		Wheel(40, 2);
		Wheel(-40, 2);
		string back = b.QaFace.QaShown;
		Wheel(-40);
		string down = b.QaFace.QaShown;
		Wheel(240);
		T.Check("touchpad: many small pieces are one minute, and a turn back begins anew", nine == "10:00" && ten == "11:00" && back == "11:00" && down == "10:00" && b.QaFace.QaShown == "12:00", $"{nine} {ten} {back} {down} {b.QaFace.QaShown}");
		b.Ends();
		ShowWindow w = Made(ShowAct.Draw);
		double wide = w.LineWidth;
		for (int i = 0; i < 20; i++)
		{
			w.Wheels(12.0 / 120.0, ModifierKeys.None, new Point(600.0, 400.0));
		}
		T.Check("touchpad: the pen grows by whole steps too", w.LineWidth == wide + 2.0, $"{wide} and then {w.LineWidth}");
		w.Leave(atOnce: true);
	}

	// ----- the next break of the day

	private static void NextBreak() => World(delegate
	{
		long now = 1000000L;
		int rang = 0;
		List<(string Text, Action? Act)> said = new List<(string, Action?)>();
		(ShowBreak.QaNow, ShowBreak.QaRing, ShowWord.QaSay) = (() => now, () => rang++, (text, act) => said.Add((text, act)));
		AppsKept.Set("show.sound", "1");
		string whole = ShowCount.Words(ShowBreak.Minutes * 60);
		long all = ShowBreak.Minutes * 60000L;
		(Window here, nint hereH) = Other(Hall);
		try
		{
			ShowBreak.Toggle();
			now += all + 5000L;
			ShowBreak.QaThere!.QaTick();
			bool over = ShowBreak.LeftWords == "over" && rang == 1;
			ShowScreen.QaFront = hereH;
			ShowBreak.QaThere.QaElsewhere();
			bool gone = T.Until(() => ShowBreak.QaThere == null, 1500);
			bool quiet = ShowBreak.LeftWords == null && ShowCard.Left == null;
			ShowScreen.QaFront = 0;
			now += 3600000L;
			ShowBreak.Toggle();
			T.Rest(30);
			T.Check("next break: after one that is over and gone a new one begins, without a sound", over && gone && quiet && ShowBreak.QaThere!.QaFace.QaShown == whole && rang == 1, $"over {over}, gone {gone}, nothing said meanwhile {quiet}, then {ShowBreak.QaThere?.QaFace.QaShown}, rang {rang}");

			// put away, and its end is told
			now += all - 100L;
			ShowBreak.Toggle();
			bool told = T.Until(() => said.Count == 1, 2000) && said[0].Text == "The break is over" && rang == 2;
			T.Check("next break: the end of one that was put away is told once, and then it is over for the card too", told && ShowBreak.LeftWords == null, $"{said.Count} words, rang {rang}, {ShowBreak.LeftWords}");
			now += 7100L;
			said[0].Act!();
			T.Rest(30);
			T.Check("next break: a click on that word shows for how long it has been over", ShowBreak.QaThere?.QaFace.QaShown == "+0:07" && ShowBreak.QaThere.QaFace.QaBelow == "The break is over" && rang == 2, $"{ShowBreak.QaThere?.QaFace.QaShown}, rang {rang}");
			ShowBreak.Toggle();
			ShowBreak.Toggle();
			T.Rest(30);
			T.Check("next break: and its key begins a new one", ShowBreak.QaThere!.QaFace.QaShown == whole, ShowBreak.QaThere.QaFace.QaShown);
			now += 60000L;
			ShowBreak.Toggle();
			ShowBreak.Toggle();
			T.Rest(30);
			T.Check("next break: one that is not over goes on", ShowBreak.QaThere!.QaFace.QaShown == ShowCount.Words(ShowBreak.Minutes * 60 - 60), ShowBreak.QaThere.QaFace.QaShown);
		}
		finally
		{
			here.Close();
		}
	});

	// What had to go comes back: a board as it was, and on the screen one step back.
	private static ShowWindow CameBack(StyleKind kind, BitmapSource desk)
	{
		bool board = kind is StyleKind.Mac or StyleKind.Windows81;
		ShowGround ground = kind == StyleKind.Mac ? ShowGround.White : board ? ShowGround.Black : ShowGround.Screen;
		AppsKept.Set("show.left", null);
		AppsKept.Set("show.back", null);
		ShowPage p = new ShowPage();
		ShowMark line = new ShowMark { Tool = ShowTool.Pen, Color = ShowInks.All[0].Color, Width = 6.0 };
		line.Points.AddRange(Wave(300.0, 420.0, 900.0, 60.0, 120));
		p.Add(line);
		p.Add(new ShowMark { Tool = ShowTool.Arrow, Color = ShowInks.All[4].Color, Width = 6.0, Points = { new Point(1500.0, 300.0), new Point(1250.0, 420.0) } });
		p.Add(new ShowMark { Tool = ShowTool.Text, Color = ShowInks.All[3].Color, Width = 54.0, Text = "Questions", Points = { new Point(1240.0, 220.0) } });
		ShowKept.Keep(new Dictionary<ShowGround, ShowPage> { [ground] = p }, board ? ground : null, new Size(1920.0, 1080.0));
		ShowWindow w = Made(board ? ShowAct.Board : ShowAct.Draw, kind, 1280.0, 720.0, on: desk);
		if (kind == StyleKind.Windows7)
		{
			w.Press(Key.Z, ModifierKeys.Control);
		}
		w.QaArrive();
		return w;
	}
}

public partial class TaskbarWindow
{
	internal void QaHides(bool away) => _hiddenForFullscreen = away;
}
