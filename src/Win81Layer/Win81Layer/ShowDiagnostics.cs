#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Rectangle = System.Drawing.Rectangle;

namespace Win81Layer;

// --appstest <folder> show: the tools for presentations. On a made-up picture of a screen and on windows far off the real ones; no key
// is taken, nothing is magnified, and the pictures it makes are copied and saved only into the test itself.
internal static partial class ShowDiagnostics
{
	private static AppsDiagnostics.Test T = null!;

	internal static void Run(AppsDiagnostics.Test t)
	{
		T = t;
		App.ApplyProcessRenderMode(new AppSettings { ProcessSoftwareRender = true });   // as the shell itself draws
		List<BitmapSource> copied = new List<BitmapSource>();
		ShowWindow.QaCopy = copied.Add;
		ShowWindow.QaSave = (b, name) => { copied.Add(b); return name.EndsWith(".png", StringComparison.Ordinal); };
		try
		{
			Part("over a talk", OverATalk);
			Part("screens", Screens);
			Part("in front", InFront);
			Part("over the break", KeyOverBreak);
			Part("boards", WhichBoard);
			Part("live, two screens", LiveTwo);
			Part("next break", NextBreak);
			Part("words", Words);
			Part("touchpad", Touchpad);
			Part("keys", Keys);
			Part("view", View);
			Part("marks", Marks);
			Part("window", () => Uses(copied));
			Part("live", Live);
			Part("count", Count);
			Part("break", Break);
			Part("card", Card);
			Part("small", Small);
			Part("contrast", Contrast);
			Part("times", Times);
			Part("painter", Painter);
			Part("movement", Movement);
			Part("memory", Memory);
			Part("pictures", Pictures);
			Part("settings", Settings);
			Part("bar", Bar);
		}
		finally
		{
			(ShowWindow.QaCopy, ShowWindow.QaSave, ShowTools.QaKeys, ShowTools.QaTypes, ShowTools.QaDo) = (null, null, null, null, null);
			(ShowLive.QaLens, ShowLive.QaMouse, ShowBreak.QaRing) = (null, null, null);
		}
	}

	private static void Part(string name, Action part)
	{
		Stopwatch sw = Stopwatch.StartNew();
		try
		{
			part();
		}
		catch (Exception ex)
		{
			T.Check(name, false, ex.ToString());
		}
		T.Note($"     {name}: {sw.Elapsed.TotalSeconds:0.0} s");
	}

	// ----- a screen that never was

	private static BitmapSource? _screen;

	private static BitmapSource Screen => _screen ??= Desk(1920, 1080);

	internal static BitmapSource Desk(int w, int h)
	{
		DrawingVisual v = new DrawingVisual();
		Typeface face = new Typeface("Segoe UI"), bold = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
		void Word(DrawingContext dc, string s, double size, Color c, double x, double y, bool strong = false) => dc.DrawText(new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, strong ? bold : face, size, new SolidColorBrush(c), 1.0), new Point(x, y));
		using (DrawingContext dc = v.RenderOpen())
		{
			dc.PushTransform(new ScaleTransform(w / 1920.0, h / 1080.0));
			dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x2B, 0x45, 0x63), Color.FromRgb(0xC9, 0x7B, 0x4A), 60.0), null, new Rect(0.0, 0.0, 1920.0, 1080.0));
			dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xD9, 0xA0)), null, new Point(1500.0, 300.0), 240.0, 240.0);
			dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x1D)), null, new Rect(0.0, 0.0, 1920.0, 30.0));
			Word(dc, "Presentation    File    View    Help", 13.0, Colors.White, 20.0, 5.0);
			Word(dc, "Fri 1 Jan   15:46", 13.0, Colors.White, 1780.0, 5.0);
			dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0xFB, 0xFA, 0xF8)), null, new Rect(150.0, 110.0, 1060.0, 760.0), 10.0, 10.0);
			Word(dc, "Results of the third quarter", 44.0, Color.FromRgb(0x22, 0x20, 0x1E), 210.0, 160.0, strong: true);
			Word(dc, "Orders, by region and month", 22.0, Color.FromRgb(0x77, 0x72, 0x6C), 212.0, 222.0);
			double[] bars = { 180.0, 240.0, 210.0, 320.0, 290.0, 380.0 };
			for (int i = 0; i < bars.Length; i++)
			{
				dc.DrawRoundedRectangle(new SolidColorBrush(i == 5 ? Color.FromRgb(0xD9, 0x6F, 0x2E) : Color.FromRgb(0x8F, 0xA6, 0xBF)), null, new Rect(230.0 + i * 150.0, 790.0 - bars[i], 96.0, bars[i]), 6.0, 6.0);
				Word(dc, new[] { "April", "May", "June", "July", "August", "September" }[i], 16.0, Color.FromRgb(0x55, 0x50, 0x4A), 236.0 + i * 150.0, 800.0);
			}
			dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x26, 0x28, 0x2C)), null, new Rect(1270.0, 420.0, 520.0, 450.0), 10.0, 10.0);
			for (int i = 0; i < 15; i++)
			{
				Word(dc, $"{i + 1,2}   customer {1000 + i * 37}   paid {240 + i * 13}.00   card 4111 {2200 + i * 91}", 14.0, Color.FromRgb(0xC8, 0xCC, 0xD2), 1290.0, 440.0 + i * 27.0);
			}
			dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xB0, 0x20, 0x20, 0x22)), null, new Rect(660.0, 990.0, 600.0, 70.0), 20.0, 20.0);
			for (int i = 0; i < 8; i++)
			{
				dc.DrawRoundedRectangle(new SolidColorBrush(new[] { Colors.Coral, Colors.SteelBlue, Colors.SeaGreen, Colors.Goldenrod, Colors.SlateGray, Colors.IndianRed, Colors.CadetBlue, Colors.Peru }[i]), null, new Rect(680.0 + i * 72.0, 1000.0, 50.0, 50.0), 12.0, 12.0);
			}
			dc.Pop();
		}
		RenderTargetBitmap r = new RenderTargetBitmap(w, h, 96.0, 96.0, PixelFormats.Pbgra32);
		r.Render(v);
		FormatConvertedBitmap flat = new FormatConvertedBitmap(r, PixelFormats.Bgr32, null, 0.0);
		BitmapSource made = new WriteableBitmap(flat);
		made.Freeze();
		return made;
	}

	private static uint[] Dots(BitmapSource b)
	{
		BitmapSource s = b.Format == PixelFormats.Bgr32 || b.Format == PixelFormats.Pbgra32 ? b : new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0.0);
		uint[] p = new uint[s.PixelWidth * s.PixelHeight];
		s.CopyPixels(p, s.PixelWidth * 4, 0);
		return p;
	}

	private static bool Near(uint a, Color c, int by = 10) => Math.Abs((int)(a >> 16 & 255) - c.R) <= by && Math.Abs((int)(a >> 8 & 255) - c.G) <= by && Math.Abs((int)(a & 255) - c.B) <= by;

	private static BitmapSource Picture(Window w, double scale = 1.0)
	{
		w.UpdateLayout();
		RenderTargetBitmap r = new RenderTargetBitmap((int)Math.Round(w.Width * scale), (int)Math.Round(w.Height * scale), 96.0 * scale, 96.0 * scale, PixelFormats.Pbgra32);
		r.Render((Visual)w.Content);
		r.Freeze();
		return r;
	}

	private static ShowWindow Made(ShowAct act, StyleKind kind = StyleKind.Mac, double w = 1920.0, double h = 1080.0, Point? mouse = null, BitmapSource? on = null)
	{
		BitmapSource p = on ?? (w == 1920.0 && h == 1080.0 ? Screen : Desk((int)w, (int)h));
		ShowWindow s = ShowWindow.ForTest(act, kind, act == ShowAct.Board ? null : ShowShot.Of(p, 1.0), w, h, mouse ?? new Point(w / 2.0, h / 2.0));
		s.ShowActivated = false;
		s.Show();
		T.Rest(30);
		return s;
	}

	// ----- the keys

	private sealed class FakeKeys : IShowKeys
	{
		internal readonly Dictionary<int, (uint Mods, uint Key)> Has = new Dictionary<int, (uint, uint)>();

		internal readonly HashSet<(uint, uint)> Others = new HashSet<(uint, uint)>();

		internal int Asked, Closed;

		public bool Take(int id, uint mods, uint key)
		{
			Asked++;
			if (Others.Contains((mods, key)) || Has.ContainsValue((mods, key)))
			{
				return false;
			}
			Has[id] = (mods, key);
			return true;
		}

		public void Free(int id) => Has.Remove(id);

		public void Close()
		{
			Closed++;
			Has.Clear();
		}
	}

	private static void Keys()
	{
		string[] good = { "Ctrl+Alt+1", "Ctrl+Shift+F5", "F13", "Ctrl+Alt+Shift+Page Up", "Alt+Num 5", "Ctrl+Alt+Minus", "Ctrl+9", "Ctrl+Alt+Num Plus", "Ctrl+Shift+A" };
		T.Check("keys: read and written the same way", good.All(k => ShowChord.Parse(k).ToString() == k && ShowChord.Parse(k).Refused() == null), string.Join(", ", good.Where(k => ShowChord.Parse(k).ToString() != k || ShowChord.Parse(k).Refused() != null)));
		string[] bad = { "A", "1", "Shift+A", "F5", "Alt+F4", "Alt+Tab", "Ctrl+C", "Ctrl+Z", "Ctrl+Left", "Alt+F", "Ctrl+Alt+Delete", "Ctrl+Alt+Shift+Backspace", "Ctrl+Alt+Shift+R", "Ctrl+Esc", "Alt+Space", "Ctrl+Space", "Ctrl+Shift+Esc" };
		T.Check("keys: what Windows and every program need is refused, with words", bad.All(k => ShowChord.Parse(k) is { Is: true } c && c.Refused() is { Length: > 5 }), string.Join(", ", bad.Where(k => !ShowChord.Parse(k).Is || ShowChord.Parse(k).Refused() == null)));
		T.Check("keys: nothing is no key", !ShowChord.Parse("none").Is && !ShowChord.Parse(null).Is && !ShowChord.Parse("Ctrl+").Is);

		FakeKeys keys = new FakeKeys();
		ShowTools.QaKeys = keys;
		ShowTools.Follow();
		T.Check("keys: off until they are switched on, and not one is asked for", !ShowTools.On && keys.Asked == 0 && ShowTools.Menu() == null);
		keys.Others.Add((3u, 0x33u));
		ShowTools.Switch(true);
		T.Check("keys: on, and one belongs to another program", keys.Has.Count == 4 && ShowTools.IsTaken(ShowAct.Timer) && !ShowTools.IsHeld(ShowAct.Timer) && ShowTools.IsHeld(ShowAct.Zoom), $"{keys.Has.Count} taken, {keys.Asked} asked for");
		int asked = keys.Asked;
		ShowTools.Follow();
		T.Check("keys: asked again only for the missing one", keys.Asked == asked + 1 && keys.Has.Count == 4);
		T.Check("keys: another one for it", ShowTools.SetKey(ShowAct.Timer, ShowChord.Parse("Ctrl+Alt+9")) == null && !ShowTools.IsTaken(ShowAct.Timer) && keys.Has[3] == (3u, 0x39u));
		T.Check("keys: one of ours twice is refused", ShowTools.SetKey(ShowAct.Timer, ShowChord.Parse("Ctrl+Alt+1")) is { } why && why.Contains("Zoom") && keys.Has[3] == (3u, 0x39u));
		T.Check("keys: none at all for one of them", ShowTools.SetKey(ShowAct.Board, default) == null && !keys.Has.ContainsKey(5) && !ShowTools.KeyOf(ShowAct.Board).Is);
		MenuItem? menu = ShowTools.Menu();
		string rows = menu == null ? "" : string.Join("|", menu.Items.OfType<MenuItem>().Select(m => m.Header + " " + m.InputGestureText));
		T.Check("menu: the tools with their keys", rows == "Zoom Ctrl+Alt+1|Draw on the screen Ctrl+Alt+2|Break timer Ctrl+Alt+9|Live zoom Ctrl+Alt+4|Board ", rows);
		List<ShowAct> did = new List<ShowAct>();
		ShowTools.QaDo = did.Add;
		ShowTools.Heard(1);
		ShowTools.Heard(5);
		ShowTools.Heard(77);
		T.Check("keys: each starts its tool", did.SequenceEqual(new[] { ShowAct.Zoom, ShowAct.Board }));
		ShowTools.QaDo = null;
		ShowTools.Rest();
		T.Check("keys: free while one is chosen", keys.Has.Count == 0);
		ShowTools.Follow();
		ShowTools.Switch(false);
		T.Check("keys: switched off, all are free", keys.Has.Count == 0 && keys.Closed >= 2 && !ShowTools.IsHeld(ShowAct.Zoom) && ShowTools.Menu() == null);
		ShowTools.SetKey(ShowAct.Timer, ShowChord.Parse("Ctrl+Alt+3"));
		ShowTools.SetKey(ShowAct.Board, ShowChord.Parse("Ctrl+Alt+5"));
		T.Check("keys: chosen while it is off, and still none asked for", keys.Has.Count == 0 && ShowTools.KeyOf(ShowAct.Board).ToString() == "Ctrl+Alt+5");
	}

	// ----- what is seen of the picture

	private static void View()
	{
		ShowView v = new ShowView();
		v.Fits(1920.0, 1080.0);
		v.Begin(new Point(300.0, 200.0));
		v.To(2.0, new Point(300.0, 200.0));
		double was = 1.0;
		bool grows = true, filled = true, under = true;
		int steps = 0;
		while (v.Step(1.0 / 144.0) && steps++ < 400)
		{
			grows &= v.Size >= was - 1e-9;
			was = v.Size;
			Point c = v.Corner;
			filled &= c.X <= 0.0 && c.Y <= 0.0 && c.X + 1920.0 * v.Size >= 1919.99 && c.Y + 1080.0 * v.Size >= 1079.99;
			under &= (v.InPicture(new Point(300.0, 200.0)) - new Point(300.0, 200.0)).Length < 0.01;
		}
		T.Check("view: it grows around the mouse, and the picture always fills the screen", grows && filled && under && Math.Abs(v.Size - 2.0) < 1e-9, $"{steps} pictures at 144 a second");
		v.Follow(new Point(1920.0, 1080.0));
		while (v.Step(0.01)) { }
		T.Check("view: the corner of the screen shows the corner of the picture", (v.InPicture(new Point(1920.0, 1080.0)) - new Point(1920.0, 1080.0)).Length < 0.1);
		v.By(40.0, new Point(900.0, 500.0));
		v.Follow(new Point(900.0, 500.0));
		while (v.Step(0.01)) { }
		T.Check("view: never more than 16 times", v.Size == 16.0);
		v.By(-90.0, new Point(900.0, 500.0));
		while (v.Step(0.01)) { }
		T.Check("view: never less than once", v.Size == 1.0 && v.Corner == default);

		v.To(3.0, new Point(700.0, 400.0));
		while (v.Step(0.01)) { }
		v.Follow(new Point(700.0, 400.0));
		while (v.Step(0.01)) { }
		Matrix before = v.Now;
		v.Hold();
		v.Follow(new Point(1700.0, 900.0));
		v.Step(0.01);
		T.Check("view: while one draws it stands still", (v.Now.OffsetX - before.OffsetX) is > -0.01 and < 0.01 && (v.Now.OffsetY - before.OffsetY) is > -0.01 and < 0.01);
		Point at = new Point(1200.0, 300.0), there = v.InPicture(at);
		v.By(3.0, at);
		bool stays = true;
		while (v.Step(0.01))
		{
			stays &= (v.InPicture(at) - there).Length < 0.01;
		}
		T.Check("view: and it grows around the mouse there too", stays && v.Size > 5.8, $"{v.Size:0.00}");
		v.Pan(1.0, 0.0);
		T.Check("view: an eighth further with the keys", Math.Abs(v.InPicture(at).X - there.X - 1920.0 / 8.0 / v.Size) < 0.01);
		Matrix held = v.Now;
		v.Free(at);
		T.Check("view: following again without a jump", Math.Abs(v.Now.OffsetX - held.OffsetX) < 0.5 && Math.Abs(v.Now.OffsetY - held.OffsetY) < 0.5, $"{v.Now.OffsetX - held.OffsetX:0.00}, {v.Now.OffsetY - held.OffsetY:0.00}");
	}

	// ----- what is drawn

	private static void Marks()
	{
		ShowPage p = new ShowPage();
		ShowMark One(ShowTool t) => new ShowMark { Tool = t, Color = Colors.Red, Width = 4.0, Points = { new Point(10.0, 10.0), new Point(60.0, 50.0) } };
		T.Check("page: empty", !p.CanUndo && !p.CanRedo && !p.Undo() && !p.Redo() && !p.Clear());
		p.Add(One(ShowTool.Line));
		p.Add(One(ShowTool.Box));
		p.Clear();
		T.Check("page: clear can be undone", p.Marks.Length == 0 && p.Undo() && p.Marks.Length == 2 && p.Undo() && p.Marks.Length == 1 && p.Redo() && p.Marks.Length == 2);
		p.Undo();
		p.Add(One(ShowTool.Arrow));
		T.Check("page: after undo and something new there is no way forward", !p.CanRedo && p.Marks.Length == 2 && p.Marks[1].Tool == ShowTool.Arrow);

		Point a = new Point(100.0, 100.0);
		T.Check("shapes: Shift makes them regular", ShowPaint.Straight(ShowTool.Box, a, new Point(160.0, 120.0)) == new Point(160.0, 160.0) && ShowPaint.Straight(ShowTool.Ellipse, a, new Point(60.0, 90.0)) == new Point(60.0, 60.0) && (ShowPaint.Straight(ShowTool.Line, a, new Point(190.0, 108.0)) - new Point(190.0, 100.0)).Length < 0.01);

		// each of them on a grey page, and a look at the dots
		ShowShot shot = ShowShot.Of(Screen, 1.0);
		uint[] Of(ShowMark m)
		{
			DrawingVisual v = new DrawingVisual();
			using (DrawingContext dc = v.RenderOpen())
			{
				dc.DrawRectangle(Brushes.Gray, null, new Rect(0.0, 0.0, 200.0, 200.0));
				ShowPaint.Draw(dc, m, shot, new Size(1920.0, 1080.0));
			}
			RenderTargetBitmap r = new RenderTargetBitmap(200, 200, 96.0, 96.0, PixelFormats.Pbgra32);
			r.Render(v);
			return Dots(r);
		}
		bool On(uint[] d, double x, double y, Color c) => Near(d[(int)y * 200 + (int)x], c);
		ShowMark M(ShowTool t, bool light = false, double w = 6.0) => new ShowMark { Tool = t, Light = light, Color = Colors.Red, Width = w, Points = { new Point(40.0, 60.0), new Point(160.0, 140.0) }, Text = t == ShowTool.Text ? "Here" : "" };
		uint[] line = Of(M(ShowTool.Line)), box = Of(M(ShowTool.Box)), full = Of(M(ShowTool.Box, light: true)), round = Of(M(ShowTool.Ellipse)), arrow = Of(M(ShowTool.Arrow)), pen = Of(M(ShowTool.Pen)), text = Of(M(ShowTool.Text, w: 40.0)), marker = Of(M(ShowTool.Marker, light: true, w: 20.0));
		T.Check("shapes: each is where it was drawn", On(line, 100.0, 100.0, Colors.Red) && On(pen, 100.0, 100.0, Colors.Red) && On(box, 100.0, 60.0, Colors.Red) && On(box, 100.0, 100.0, Colors.Gray) && On(round, 100.0, 60.0, Colors.Red) && On(round, 42.0, 62.0, Colors.Gray) && On(arrow, 152.0, 134.0, Colors.Red) && text.Count(d => Near(d, Colors.Red)) > 200);
		T.Check("shapes: the marker lets through what is below", !On(marker, 100.0, 100.0, Colors.Red) && !On(marker, 100.0, 100.0, Colors.Gray) && !On(full, 100.0, 100.0, Colors.Gray) && marker[100 * 200 + 100] == full[100 * 200 + 100], $"{marker[100 * 200 + 100]:X8}");

		// the blurred part of a table with numbers: no edge of a letter is left in it
		DrawingVisual bv = new DrawingVisual();
		ShowMark blur = new ShowMark { Tool = ShowTool.Blur, Points = { new Point(1280.0, 430.0), new Point(1700.0, 850.0) } };
		using (DrawingContext dc = bv.RenderOpen())
		{
			dc.DrawImage(shot.Picture, new Rect(0.0, 0.0, 1920.0, 1080.0));
			ShowPaint.Draw(dc, blur, shot, new Size(1920.0, 1080.0));
		}
		RenderTargetBitmap br = new RenderTargetBitmap(1920, 1080, 96.0, 96.0, PixelFormats.Pbgra32);
		br.Render(bv);
		uint[] was = Dots(Screen), now = Dots(br);
		double Sharp(uint[] d)
		{
			int most = 0;
			for (int y = 450; y < 830; y++)
			{
				for (int x = 1310; x < 1670; x++)
				{
					most = Math.Max(most, Math.Abs((int)(d[y * 1920 + x] >> 8 & 255) - (int)(d[y * 1920 + x + 1] >> 8 & 255)));
				}
			}
			return most;
		}
		T.Check("blur: what it covers cannot be read", Sharp(was) > 80.0 && Sharp(now) <= 4.0 && now[100 * 1920 + 100] == (was[100 * 1920 + 100] | 0xFF000000u), $"the sharpest edge {Sharp(was)} before, {Sharp(now)} after");
	}

	private static void Stroke(ShowWindow w, ModifierKeys m, bool tab, params Point[] way)
	{
		w.Down(way[0], m, tab);
		foreach (Point p in way.Skip(1))
		{
			w.Moves(p, m);
		}
		w.Up(way[^1], m);
	}

	private static Point[] Wave(double x, double y, double wide, double high, int n = 60) => Enumerable.Range(0, n).Select(i => new Point(x + wide * i / (n - 1), y + high * Math.Sin(i / 6.0))).ToArray();

	private static void Uses(List<BitmapSource> copied)
	{
		ShowWindow w = Made(ShowAct.Zoom);
		T.Check("window: never in front and never with the keyboard in a test", !w.Topmost && !w.IsActive && w.Left < -5000.0);
		BitmapSource first = Picture(w);
		uint[] seen = Dots(first), real = Dots(Screen);
		int other = 0, high = 0;
		for (int i = 0; i < seen.Length; i++)
		{
			if ((seen[i] & 0xFFFFFF) != (real[i] & 0xFFFFFF))
			{
				other++;
				high = Math.Max(high, i / 1920);
			}
		}
		T.Check("zoom: the first picture is the screen itself, dot for dot, with the word at the top", other > 500 && high < 90 && w.QaNote.Opacity == 1.0, $"{other} other dots, none below line {high}");
		w.QaStarts(ShowAct.Zoom);
		w.QaArrive();
		T.Check("zoom: twice as large, around the mouse", Math.Abs(w.QaView.Size - 2.0) < 0.001 && (w.QaView.InPicture(new Point(960.0, 540.0)) - new Point(960.0, 540.0)).Length < 0.5 && !w.QaDraws && w.QaBar == null);
		T.Check("zoom: says once how it is used", w.QaNote.Text.Contains("click to draw", StringComparison.Ordinal));
		w.Wheels(1.0, ModifierKeys.None, new Point(960.0, 540.0));
		w.Press(Key.Up, ModifierKeys.None);
		w.Press(Key.Down, ModifierKeys.None);
		w.QaArrive();
		T.Check("zoom: the wheel and the keys change the size", Math.Abs(w.QaView.Size - 2.5) < 0.01 && w.QaNote.Text.StartsWith("2", StringComparison.Ordinal), w.QaNote.Text);
		w.Moves(new Point(200.0, 200.0), ModifierKeys.None);
		w.QaArrive();
		T.Check("zoom: goes along with the mouse", (w.QaView.InPicture(new Point(200.0, 200.0)) - new Point(200.0, 200.0)).Length < 0.5);

		// a click begins to draw, and leaves no dot
		Stroke(w, ModifierKeys.None, false, new Point(500.0, 400.0), new Point(501.0, 400.0));
		T.Check("draw: a click in the zoomed picture begins it and leaves no dot", w.QaDraws && w.QaMarks.Length == 0 && w.QaBar != null);
		Stroke(w, ModifierKeys.None, false, Wave(400.0, 500.0, 500.0, 60.0));
		T.Check("draw: the pen", w.QaMarks is [{ Tool: ShowTool.Pen, Light: false }] && Math.Abs(w.QaMarks[0].Width - 4.0 / 2.5) < 0.01 && w.QaMarks[0].Points.Count > 40, $"{w.QaMarks.Length} marks");
		Stroke(w, ModifierKeys.Shift, false, new Point(300.0, 300.0), new Point(600.0, 340.0));
		Stroke(w, ModifierKeys.Control, false, new Point(300.0, 300.0), new Point(600.0, 440.0));
		Stroke(w, ModifierKeys.Control | ModifierKeys.Shift, false, new Point(300.0, 300.0), new Point(600.0, 440.0));
		Stroke(w, ModifierKeys.None, true, new Point(300.0, 300.0), new Point(600.0, 440.0));
		T.Check("draw: Shift a line, Ctrl a box, both an arrow, Tab an ellipse", w.QaMarks.Skip(1).Select(m => m.Tool).SequenceEqual(new[] { ShowTool.Line, ShowTool.Box, ShowTool.Arrow, ShowTool.Ellipse }), string.Join(" ", w.QaMarks.Select(m => m.Tool)));
		T.Check("draw: a mark lies where the mouse was in the picture", (w.QaMarks[1].A - w.QaView.InPicture(new Point(300.0, 300.0))).Length < 0.01);
		w.Press(Key.Z, ModifierKeys.Control);
		w.Press(Key.Z, ModifierKeys.Control);
		w.Press(Key.Y, ModifierKeys.Control);
		T.Check("draw: undo and again", w.QaMarks.Length == 4 && w.QaMarks[3].Tool == ShowTool.Arrow);

		string inks = "";
		foreach (Key k in new[] { Key.G, Key.B, Key.Y, Key.O, Key.P, Key.R })
		{
			w.Press(k, ModifierKeys.None);
			inks += w.QaInk[0];
		}
		T.Check("draw: the colours by their first letters", inks == "GBYOPR", inks);
		w.Wheels(1.0, ModifierKeys.None, new Point(700.0, 400.0));
		w.Wheels(1.0, ModifierKeys.None, new Point(700.0, 400.0));
		w.Press(Key.Down, ModifierKeys.None);
		T.Check("draw: the wheel and the arrows change the width", w.LineWidth == 5.0 && w.QaNote.Text == "Width 5", w.QaNote.Text);
		double size = w.QaView.Wanted;
		w.Wheels(1.0, ModifierKeys.Control, new Point(700.0, 400.0));
		w.QaArrive();
		T.Check("draw: with Ctrl the size of the picture, and what is drawn goes along", w.QaView.Size > size && w.QaStage.Seen.M11 == w.QaView.Size);

		// writing
		w.Press(Key.T, ModifierKeys.None);
		w.Down(new Point(800.0, 300.0), ModifierKeys.None, false);
		w.Up(new Point(800.0, 300.0), ModifierKeys.None);
		bool free = !w.Press(Key.R, ModifierKeys.None) && !w.Press(Key.Space, ModifierKeys.None);
		w.Types("\u0391\u03CD\u03BE\u03B7\u03C3\u03B7 up");
		w.Press(Key.Back, ModifierKeys.None);
		w.Press(Key.Enter, ModifierKeys.None);
		w.Types("2");
		T.Check("text: letters are letters while one writes", free && w.QaWrites && w.QaNew!.Text == "\u0391\u03CD\u03BE\u03B7\u03C3\u03B7 u\n2" && w.QaInk == "Red", w.QaNew?.Text.Replace("\n", "|") ?? "");
		w.Press(Key.Escape, ModifierKeys.None);
		T.Check("text: Esc ends the text and nothing else", !w.QaWrites && !w.QaGone && w.QaMarks[^1].Tool == ShowTool.Text);
		w.Down(new Point(900.0, 300.0), ModifierKeys.None, false);
		w.Press(Key.Escape, ModifierKeys.None);
		T.Check("text: an empty one leaves nothing", w.QaMarks.Count(m => m.Tool == ShowTool.Text) == 1);
		w.Press(Key.X, ModifierKeys.None);
		Stroke(w, ModifierKeys.None, false, new Point(1000.0, 600.0), new Point(1300.0, 800.0));
		T.Check("draw: blur", w.QaMarks[^1].Tool == ShowTool.Blur);

		// copy and save
		copied.Clear();
		w.Press(Key.C, ModifierKeys.Control);
		w.Press(Key.S, ModifierKeys.Control);
		bool both = T.Until(() => copied.Count == 2 && w.QaNote.Text.StartsWith("Saved", StringComparison.Ordinal), 3000);
		T.Check("picture: copied and saved as large as the screen, without the bar", both && copied.All(b => b.PixelWidth == 1920 && b.PixelHeight == 1080 && b.IsFrozen), $"{copied.Count}, {w.QaNote.Text}");

		// boards
		w.Press(Key.W, ModifierKeys.None);
		bool clean = w.QaGround == ShowGround.White && w.QaMarks.Length == 0;
		w.Press(Key.D1, ModifierKeys.None);
		Stroke(w, ModifierKeys.None, false, Wave(400.0, 500.0, 500.0, 60.0));
		w.Press(Key.K, ModifierKeys.None);
		bool black = w.QaGround == ShowGround.Black && w.QaMarks.Length == 0;
		w.Press(Key.W, ModifierKeys.None);
		bool kept = w.QaMarks.Length == 1;
		w.Press(Key.W, ModifierKeys.None);
		T.Check("boards: each keeps what is on it, the same key leads back to the screen", clean && black && kept && w.QaGround == ShowGround.Screen && w.QaMarks.Length > 4);
		w.Press(Key.E, ModifierKeys.None);
		T.Check("draw: clear", w.QaMarks.Length == 0);
		w.Press(Key.Space, ModifierKeys.None);
		bool hidden = w.QaBarSeen == 0.0;
		w.Press(Key.Space, ModifierKeys.None);
		T.Check("bar: Space hides it and brings it back", hidden && w.QaBarSeen == 1.0);
		w.QaArrive();
		Rect bar = w.QaBar!.Place;
		w.Down(new Point(bar.X - 200.0, bar.Y - 120.0), ModifierKeys.None, false);
		double far = w.QaBarSeen;
		w.Moves(new Point(bar.X + 40.0, bar.Y - 10.0), ModifierKeys.None);
		double close = w.QaBarSeen;
		w.Up(new Point(bar.X + 40.0, bar.Y - 10.0), ModifierKeys.None);
		T.Check("bar: makes room for the hand that draws close to it", far == 1.0 && close < 0.2 && w.QaBarSeen == 1.0);

		// light, help, and the way back
		w.Press(Key.L, ModifierKeys.None);
		bool lit = w.QaSpot == 1.0;
		w.Press(Key.L, ModifierKeys.None);
		w.Press(Key.F1, ModifierKeys.None);
		bool help = w.QaHelps;
		w.Press(Key.Escape, ModifierKeys.None);
		T.Check("light and help, each with its key and back", lit && w.QaSpot == 0.0 && help && !w.QaHelps && !w.QaGone);
		w.QaBack();
		T.Check("right click: back to zoom first", !w.QaDraws && !w.QaGone);
		w.Again(ShowAct.Draw);
		bool drew = w.QaDraws;
		w.Again(ShowAct.Board);
		bool board = w.QaGround == ShowGround.White;
		w.Again(ShowAct.Zoom);
		T.Check("keys: each again while it is open", drew && board && !w.QaDraws && w.QaGround == ShowGround.Screen);
		w.Press(Key.Escape, ModifierKeys.None);
		T.Check("Esc: it goes back to the screen and closes", T.Until(() => w.QaGone && !w.IsVisible, 2000));

		ShowWindow d = Made(ShowAct.Draw);
		Stroke(d, ModifierKeys.None, false, new Point(500.0, 400.0));
		T.Check("draw: with its own key a click is a dot, and it draws at once", d.QaDraws && d.QaMarks.Length == 1 && d.QaView.Size == 1.0);
		d.Down(new Point(100.0, 100.0), ModifierKeys.None, false);
		for (int i = 0; i < 400; i++)
		{
			d.Moves(new Point(100.0 + i * 2.0, 100.0 + 50.0 * Math.Sin(i / 9.0)), ModifierKeys.None);
			if (i % 40 == 0)
			{
				d.QaStage.Draws(d.QaNew, new Size(1920.0, 1080.0));
			}
		}
		T.Check("draw: a long line is made in pieces", d.QaStage.QaPieces >= 8, $"{d.QaStage.QaPieces} pieces");
		BitmapSource before = Picture(d);
		d.Up(new Point(898.0, 100.0 + 50.0 * Math.Sin(399 / 9.0)), ModifierKeys.None);
		d.QaPointer = true;
		d.Inked(2);
		T.Check("draw: the pointer is a dot of its own", d.QaCursor != null && d.QaCursor != Cursors.Arrow && d.QaCursor != Cursors.Cross);
		d.Takes(ShowTool.Text);
		T.Check("draw: and a letter's bar for a text", d.QaCursor == Cursors.IBeam);
		d.Press(Key.Escape, ModifierKeys.None);
		T.Check("draw: Esc leaves at once when nothing is zoomed", d.QaGone);

		ShowWindow b2 = Made(ShowAct.Board);
		T.Check("board: with its own key a white page, and no picture of the screen is taken", b2.QaGround == ShowGround.White && b2.QaDraws && b2.QaStage.Shot == null);
		b2.Press(Key.X, ModifierKeys.None);
		Stroke(b2, ModifierKeys.None, false, new Point(500.0, 400.0), new Point(600.0, 500.0));
		T.Check("board: there is nothing to blur", b2.QaMarks.Length == 0 && b2.QaNote.Text.Contains("nothing to blur", StringComparison.Ordinal));
		b2.Press(Key.W, ModifierKeys.None);
		T.Check("board: the same key does not lead to a screen that is not there", b2.QaGround == ShowGround.White && !b2.QaGone);
		b2.Again(ShowAct.Board);
		T.Check("board: its key closes it", b2.QaGone);
	}

	// ----- live zoom, without Windows' part of it

	private sealed class FakeLens : IShowLens
	{
		internal float Is = 1.0f;

		internal (float Size, int X, int Y) Last = (1.0f, 0, 0);

		internal int Set_, Begun, Ended;

		public bool Begin() { Begun++; return true; }

		public bool Set(float size, int x, int y) { (Last, Is) = ((size, x, y), size); Set_++; return true; }

		public float Now() => Is;

		public void End() => Ended++;
	}

	private static void Live()
	{
		FakeLens lens = new FakeLens();
		System.Drawing.Point mouse = new System.Drawing.Point(1920 + 400, 300);
		(ShowLive.QaLens, ShowLive.QaMouse, ShowScreen.Qa) = (lens, () => mouse, new List<ShowScreen> { new ShowScreen(new Rectangle(1920, 0, 2560, 1440), 1.25, "") });
		FakeKeys keys = new FakeKeys();
		ShowTools.QaKeys = keys;
		ShowTools.Switch(true);
		try
		{
			ShowLive.Toggle();
			T.Check("live: on, with two more keys for its size", ShowLive.On && lens.Begun == 1 && keys.Has.Count == 7 && keys.Has[11] == (3u, 0x26u) && keys.Has[12] == (3u, 0x28u));
			bool inside = true, still = true;
			double Seen(double p, double off) => (p - off) * lens.Last.Size;
			double at = 0.0;
			for (int i = 0; i < 90; i++)
			{
				ShowLive.QaStep(1.0 / 144.0);
				ShowLens v = ShowLive.QaView!;
				inside &= v.X >= 1920.0 - 0.01 && v.Y >= -0.01 && v.X + v.Wide <= 4480.01 && v.Y + v.High <= 1440.01;
				// (on its own screen: what Windows is told must show exactly this part there)
				double left = lens.Last.X + 1920.0 / lens.Last.Size;
				still &= Math.Abs(left - v.X) < 1.1;
				at = Seen(mouse.X, lens.Last.X) - 1920.0;
			}
			T.Check("live: twice as large, and only its own screen's part is seen", inside && still && Math.Abs(lens.Last.Size - 2.0f) < 0.001f, $"{lens.Last}");
			T.Check("live: what the mouse is on stays where it is", Math.Abs(at - 400.0) < 30.0, $"{at:0} for 400");
			(float, int, int) rest = lens.Last;
			mouse = new System.Drawing.Point(1920 + 500, 320);
			ShowLive.QaStep(0.007);
			T.Check("live: the mouse moves freely in the middle", lens.Last == rest);
			mouse = new System.Drawing.Point(4479, 1439);
			ShowLive.QaStep(0.007);
			ShowLens w = ShowLive.QaView!;
			T.Check("live: and takes the picture along at an edge", Math.Abs(w.X + w.Wide - 4480.0) < 1.0 && Math.Abs(w.Y + w.High - 1440.0) < 1.0);
			int set = lens.Set_;
			for (int i = 0; i < 100; i++)
			{
				ShowLive.QaStep(0.007);
			}
			T.Check("live: a mouse that rests asks nothing of Windows", lens.Set_ == set && ShowLive.QaLooks);
			ShowTools.Heard(11);
			for (int i = 0; i < 90; i++)
			{
				ShowLive.QaStep(0.007);
			}
			T.Check("live: its size with the keys", Math.Abs(lens.Last.Size - 2.5f) < 0.001f);
			(double Size, Point Corner)? view = ShowLive.ViewOn(new Rectangle(1920, 0, 2560, 1440), 1.25);
			ShowWindow still2 = ShowWindow.ForTest(ShowAct.Draw, StyleKind.Mac, ShowShot.Of(Desk(2048, 1152), 1.0), 2048.0, 1152.0, new Point(1000.0, 500.0));
			still2.QaView.Continue(view!.Value.Size, view.Value.Corner);
			Point corner = still2.QaView.InPicture(new Point(2048.0, 1152.0));
			T.Check("live: a still picture can take its place as it is", Math.Abs(corner.X - 2048.0) < 0.5 && Math.Abs(corner.Y - 1152.0) < 0.5 && ShowLive.ViewOn(new Rectangle(0, 0, 1920, 1080), 1.0) == null, $"{corner}");
			still2.Close();
			ShowLive.Toggle();
			for (int i = 0; i < 120 && ShowLive.On; i++)
			{
				ShowLive.QaStep(0.007);
			}
			T.Check("live: off, everything as it was and its keys free", !ShowLive.On && lens.Last == (1.0f, 0, 0) && lens.Ended == 1 && keys.Has.Count == 5 && !ShowLive.QaLooks);
			lens.Is = 3.0f;
			ShowLive.Toggle();
			T.Check("live: not together with another magnifier", !ShowLive.On && ShowLive.QaSaid == "The screen is magnified already" && lens.Ended == 2);
			lens.Is = 1.0f;
			ShowLive.Toggle();
			ShowLive.QaStep(0.05);
			ShowLive.End(atOnce: true);
			T.Check("live: ended at once, as when the launcher closes", lens.Last == (1.0f, 0, 0) && !ShowLive.On);
			ShowLive.Toggle();
			ShowLive.QaStep(0.05);
			ShowTools.Switch(false);
			for (int i = 0; i < 120 && ShowLive.On; i++)
			{
				ShowLive.QaStep(0.007);
			}
			T.Check("live: the tools are switched off, and it does not stay without a key", !ShowLive.On && lens.Last == (1.0f, 0, 0) && keys.Has.Count == 0);
			ShowLive.Toggle();
			T.Check("live: started while they are off it takes no key", ShowLive.On && keys.Has.Count == 0);
			ShowLive.End(atOnce: true);
		}
		finally
		{
			ShowTools.Switch(false);
			ShowScreen.Qa = null;
		}
	}

	// ----- the break

	private static void Count()
	{
		long now = 5000000L;
		ShowCount c = new ShowCount(10, () => now);
		T.Check("count: begins whole", c.Shown == 600 && ShowCount.Words(c.Shown) == "10:00");
		now += 400L;
		T.Check("count: the next number comes when it is due", c.Shown == 600 && c.NextMs is > 595 and < 605, $"{c.NextMs}");
		now += 600L;
		T.Check("count: and then it is there", c.Shown == 599 && ShowCount.Words(c.Shown) == "9:59");
		c.By(1);
		T.Check("count: a minute more, to the whole minute", c.Shown == 660 && c.Whole == 660.0, $"{c.Shown}");
		c.By(-1);
		c.By(-1);
		T.Check("count: and less", c.Shown == 540 && c.Whole == 540.0, $"{c.Shown} of {c.Whole}");
		now += 130000L;
		c.By(-1);
		T.Check("count: later a minute less is a piece of the ring", c.Shown == 360 && c.Whole == 540.0, $"{c.Shown} of {c.Whole}");
		c.Hold();
		now += 99000L;
		T.Check("count: held", c.Shown == 360 && c.Held);
		c.By(1);
		T.Check("count: changed while it is held", c.Shown == 420 && c.Held, $"{c.Shown} {c.Held}");
		c.Hold();
		now += 1000L;
		T.Check("count: and on", c.Shown == 419 && !c.Held);
		c.Digit(1);
		now += 300L;
		c.Digit(5);
		T.Check("count: 1 and 5 are fifteen minutes", c.Shown == 900, $"{c.Shown}");
		now += 300L;
		c.Digit(9);
		bool long_ = c.Shown == 159 * 60;
		now += 300L;
		c.Digit(9);
		T.Check("count: up to three hours, and more than that is a new number", long_ && c.Shown == 540, $"{c.Shown}");
		now += 3000L;
		c.Digit(0);
		c.Digit(5);
		T.Check("count: a nought first is nothing", c.Shown == 300, $"{c.Shown}");
		now += 259000L;
		c.By(-1);
		T.Check("count: a minute less in its last minute does not make it longer", c.Shown == 41 && c.Whole == 300.0, $"{c.Shown} of {c.Whole}");
		now -= 30000L;
		c.By(-3);
		T.Check("count: and before that it leaves the last one", c.Shown == 60, $"{c.Shown}");
		now += 61000L;
		c.By(-1);
		T.Check("count: nothing is taken from one that is over", c.Over && c.Shown == -1, $"{c.Shown}");
		c.By(5);
		now += 3600000L;
		T.Check("count: a PC that slept finds the right time", c.Over && ShowCount.Words(c.Shown) == "+55:00", ShowCount.Words(c.Shown));
		T.Check("count: the words of an hour", ShowCount.Words(3900) == "1:05:00" && ShowCount.Words(0) == "0:00" && ShowCount.Words(61) == "1:01");
	}

	private static void Break()
	{
		long now = 1000000L;
		int rang = 0;
		ShowBreak.QaRing = () => rang++;
		ShowBreak b = ShowBreak.ForTest(StyleKind.Mac, new ShowCount(1, () => now), null, 1280.0, 720.0);
		b.ShowActivated = false;
		b.Show();
		T.Rest(60);
		T.Check("break: never in front in a test", !b.Topmost && !b.IsActive && b.QaFace.QaShown == "1:00" && b.QaFace.QaBelow.StartsWith("Back at ", StringComparison.Ordinal), b.QaFace.QaShown + ", " + b.QaFace.QaBelow);
		b.Press(Key.Up);
		b.By(1);
		T.Check("break: the wheel and the arrows", b.QaFace.QaShown == "3:00");
		b.Press(Key.D2);
		b.Press(Key.D0);
		T.Check("break: the minutes typed, and kept for the next one", b.QaFace.QaShown == "20:00" && ShowBreak.Minutes == 20, b.QaFace.QaShown);
		now += 1020000L;
		b.By(1);
		T.Check("break: a minute more near its end is for this one only", b.QaFace.QaShown == "4:00" && ShowBreak.Minutes == 20, b.QaFace.QaShown + ", the next " + ShowBreak.Minutes);
		b.Press(Key.D2);
		b.Press(Key.D0);
		b.Press(Key.Space);
		T.Check("break: held, and nothing runs", b.QaFace.QaBelow == "Held" && !b.QaTicks);
		b.Press(Key.Space);
		now += 1201000L;
		b.QaTick();
		T.Check("break: over, without a sound", b.QaFace.QaShown == "+0:01" && b.QaFace.QaBelow == "The break is over" && rang == 0, b.QaFace.QaShown);
		b.Press(Key.S);
		b.Press(Key.D1);
		now += 61000L;
		b.QaTick();
		b.QaTick();
		T.Check("break: with a sound when it is wished, and once", rang == 1);
		b.Press(Key.S);
		b.Press(Key.Escape);
		T.Check("break: Esc ends it", b.QaGone && !b.QaTicks);

		ShowBreak q = ShowBreak.ForTest(StyleKind.Mac, new ShowCount(10), null, 1280.0, 720.0);
		q.ShowActivated = false;
		q.Show();
		q.QaArrive(bar: false);
		T.Rest(300);
		q.QaArrive(bar: false);
		(double n, string what) = QuietCount.During(400, 2000);
		T.Check("break: a few pieces of work a second, and no more", n < 20.0, $"{n:0} a second: {what}");
		q.Close();
		(n, what) = QuietCount.During(200, 500);
		T.Check("break: and none after it", n < 10.0 && Frames.QaMoving == 0, $"{n:0} a second: {what}");
	}

	private static void Card()
	{
		List<ShowAct> did = new List<ShowAct>();
		ShowTools.QaDo = did.Add;
		foreach (ShowCard.Act a in ShowCard.Acts)
		{
			a.Do();
		}
		ShowTools.QaDo = null;
		T.Check("card: four buttons, each does its thing", did.SequenceEqual(new[] { ShowAct.Zoom, ShowAct.Draw, ShowAct.Timer, ShowAct.Board }) && ShowCard.Acts.All(a => a.Name.Length is > 2 and < 7 && ShowCard.HintOf(a).Length > 10) && ShowCard.Left == null, string.Join(", ", ShowCard.Acts.Select(a => a.Name)));
	}

	// ----- narrow and large-scaled screens

	private static void Small()
	{
		string wrong = "";
		foreach (StyleKind kind in Enum.GetValues<StyleKind>())
		{
			foreach ((double w, double h) in new[] { (853.0, 480.0), (1097.0, 617.0), (640.0, 480.0), (1920.0, 1080.0) })
			{
				ShowWindow s = Made(ShowAct.Draw, kind, w, h);
				s.QaArrive();
				Rect all = new Rect(0.0, 0.0, w, h);
				List<Rect> keys = s.QaBar!.Keys.Select(k => k.TransformToAncestor(s.QaAll).TransformBounds(new Rect(k.RenderSize))).ToList();
				if (keys.Exists(k => !all.Contains(k)) || keys.Any(k => keys.Any(o => o != k && Rect.Intersect(k, o) is { IsEmpty: false, Width: > 0.5, Height: > 0.5 })) || !s.QaBar.Panes.All(p => Math.Abs(p.At.X - Math.Round(p.At.X)) < 0.01))
				{
					wrong += $"{kind} {w}x{h}; ";
				}
				s.Press(Key.F1, ModifierKeys.None);
				s.QaArrive();
				ShowHelp? help = s.QaAll.Children.OfType<ShowHelp>().FirstOrDefault();
				if (help == null || help.ActualWidth > w || help.ActualHeight > h)
				{
					wrong += $"help {kind} {w}x{h}; ";
				}
				s.Close();
			}
		}
		T.Check("small: the bar and the help fit on every screen", wrong.Length == 0, wrong);
	}

	private static void Contrast()
	{
		_ = SystemParameters.HighContrast;
		System.Reflection.FieldInfo? on = typeof(SystemParameters).GetField("_highContrast", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
		if (on == null)
		{
			T.Note("     high contrast could not be looked at");
			return;
		}
		on.SetValue(null, true);
		try
		{
			ShowWindow w = Made(ShowAct.Draw, StyleKind.Mac, 1280.0, 720.0);
			w.QaArrive();
			Rect r = w.QaBar!.Panes[0].At;
			Vector at = VisualTreeHelper.GetOffset(w.QaBar);
			uint[] d = Dots(Picture(w));
			uint body = d[((int)(r.Y + at.Y) + 3) * 1280 + (int)(r.X + at.X + r.Width / 2.0)];
			T.Check("contrast: the bar has the colours of the user's theme", Near(body, SystemColors.WindowColor, 2), $"{body:X8}");
			w.Close();
			ShowBreak b = ShowBreak.ForTest(StyleKind.Windows11, new ShowCount(10), null, 1280.0, 720.0);
			b.ShowActivated = false;
			b.Show();
			T.Rest(40);
			d = Dots(Picture(b));
			T.Check("contrast: the break too", Near(d[20 * 1280 + 20], SystemColors.WindowColor, 2) && d.Count(x => Near(x, SystemColors.WindowTextColor, 6)) > 2000);
			b.Ends();
		}
		finally
		{
			on.SetValue(null, false);
		}
	}

	// ----- times and memory

	private static long Bytes()
	{
		for (int i = 0; i < 3; i++)
		{
			GC.Collect(2, GCCollectionMode.Forced, blocking: true);
			GC.WaitForPendingFinalizers();
		}
		using Process p = Process.GetCurrentProcess();
		return p.PrivateMemorySize64;
	}

	private static void Times()
	{
		BitmapSource screen = Screen;
		ShowWindow.QaCopy = null;
		List<double> zoom = new List<double>(), draw = new List<double>(), calls = new List<double>();
		for (int i = 0; i < 12; i++)
		{
			ShowAct act = i % 2 == 0 ? ShowAct.Zoom : ShowAct.Draw;
			Stopwatch sw = Stopwatch.StartNew();
			// (as in earnest: the picture is made on another thread meanwhile. Only the copy from the real screen is missing here.)
			Task<ShowShot> shot = Task.Run(() => ShowShot.Of(screen, 1.0));
			ShowWindow w = null!;
			double ready = 0.0;
			int seen = 0;
			w = ShowWindow.ForTest(act, StyleKind.Mac, shot.GetAwaiter().GetResult(), 1920.0, 1080.0, new Point(900.0, 500.0));
			w.ShowActivated = false;
			void Next(object? s, EventArgs e)
			{
				if (++seen == 2)
				{
					ready = sw.Elapsed.TotalMilliseconds;
					CompositionTarget.Rendering -= Next;
				}
			}
			CompositionTarget.Rendering += Next;
			w.Show();
			calls.Add(sw.Elapsed.TotalMilliseconds);
			T.Until(() => ready > 0.0, 2000);
			(act == ShowAct.Zoom ? zoom : draw).Add(ready);
			w.Leave(atOnce: true);
			w = null!;
			T.Rest(60);
		}
		string Say(List<double> l) => $"first {l[0]:0} ms, then {string.Join(" ", l.Skip(1).Select(x => x.ToString("0", CultureInfo.InvariantCulture)))}";
		// (the fastest two: other work on the PC makes one slower, never faster. What is painted for it is measured in Painter, as Windows
		// paints nothing of a window that lies off the screen.)
		T.Check("times: zoom is made in less than 50 ms, without the painting", zoom.Order().ElementAt(1) < 50.0, Say(zoom));
		T.Check("times: draw too, with its bar", draw.Order().ElementAt(1) < 50.0, Say(draw));
		WeakReference gone = Left();
		T.Rest(50);
		Bytes();
		T.Check("memory: nothing holds the window", !gone.IsAlive);
		(double n, string what) = QuietCount.During(600, 600);
		T.Check("quiet: after they are closed nothing of them runs", n < 10.0 && Frames.QaMoving == 0, $"{n:0} a second: {what}");
		ShowWindow q = Made(ShowAct.Draw);
		q.Press(Key.F1, ModifierKeys.None);
		T.Until(() => Frames.QaMoving == 0, 8000);   // (on a busy PC the bar needs longer to come up)
		(n, what) = QuietCount.During(300, 900);
		T.Check("quiet: open and not touched, nothing runs either", n < 10.0 && Frames.QaMoving == 0, $"{n:0} a second: {what}");
		q.Close();
		Stopwatch ss = Stopwatch.StartNew();
		ShowShot again = ShowShot.Of(screen, 1.0);
		T.Note($"     the soft picture and the copy of the large one: {ss.Elapsed.TotalMilliseconds:0} ms, {again.Soft.PixelWidth} x {again.Soft.PixelHeight}");
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
	private static WeakReference Left()
	{
		ShowWindow w = Made(ShowAct.Draw);
		Stroke(w, ModifierKeys.None, false, Wave(400.0, 500.0, 500.0, 60.0));
		w.Says("x");
		w.Leave(atOnce: true);
		return new WeakReference(w);
	}

	// Opened again and again: what is lost would be lost in every round. (The driver of the graphics card alone takes and gives back
	// 16 MB as it likes, so one difference says nothing, and six rounds said too little: the lowest of the last six rounds
	// is held against the lowest of the first six.)
	private static void Memory()
	{
		List<long> after = new List<long>();
		for (int round = 0; round < 12; round++)
		{
			for (int i = 0; i < 5; i++)
			{
				ShowWindow w = Made(i % 2 == 0 ? ShowAct.Zoom : ShowAct.Draw);
				w.QaStarts(i % 2 == 0 ? ShowAct.Zoom : ShowAct.Draw);
				T.Rest(120);
				if (i % 2 == 1)
				{
					Stroke(w, ModifierKeys.None, false, Wave(400.0, 500.0, 500.0, 60.0));
				}
				w.Leave(atOnce: true);
				T.Rest(40);
			}
			T.Rest(700);
			after.Add(Bytes());
		}
		double[] more = after.Zip(after.Skip(1), (a, b) => (b - a) / 1048576.0).ToArray();
		T.Check("memory: the pictures are given back", more.Skip(1).Order().ElementAt(4) < 2.0 && (after.Skip(6).Min() - after.Take(6).Min()) / 1048576.0 < 6.0, $"{after[0] / 1048576.0:0} MB after the first five, then with five more each time {string.Join(" ", more.Select(m => m.ToString("+0.0;-0.0", CultureInfo.InvariantCulture)))} MB (one picture of the screen is 8 MB)");
	}

	// What the processor needs to paint the first picture of each, as it does before the graphics card has the window. On a bitmap, as
	// nothing is painted of a window off the screen. The machine may be busy, so what is checked is one thing against another.
	private static void Painter()
	{
		RenderTargetBitmap to = new RenderTargetBitmap(1920, 1080, 96.0, 96.0, PixelFormats.Pbgra32);
		double Cost(Visual v)
		{
			List<double> l = new List<double>();
			for (int i = 0; i < 9; i++)
			{
				Stopwatch sw = Stopwatch.StartNew();
				to.Render(v);
				l.Add(sw.Elapsed.TotalMilliseconds);
			}
			return l.Order().ElementAt(1);
		}
		foreach (StyleKind kind in Kinds)
		{
			ShowWindow w = Made(ShowAct.Draw, kind);
			w.QaArrive();
			w.UpdateLayout();
			double screen = Cost(w.QaStage);
			w.Close();
			ShowWindow board = Made(ShowAct.Board, kind);
			board.QaArrive();
			board.UpdateLayout();
			double empty = Cost((Visual)board.Content);
			board.Close();
			ShowBreak b = ShowBreak.ForTest(kind, new ShowCount(10), ShowShot.Calm(ShowShot.Of(Screen, 1.0).Soft), 1920.0, 1080.0);
			b.ShowActivated = false;
			b.Show();
			T.Rest(30);
			b.QaArrive(bar: true);
			b.UpdateLayout();
			double rest = Cost((Visual)b.Content);
			b.Ends();
			T.Check($"painter: nothing costs more than the picture of the screen does, {kind}", empty < screen * 0.5 && rest < screen * 1.7, $"the screen {screen:0} ms, a board with the bar {empty:0}, the break {rest:0}");
		}
	}

	// How zoom begins: from a cold graphics card and with its real order of things.
	private static void Movement()
	{
		List<double> stalls = new List<double>(), waits = new List<double>();
		for (int i = 0; i < 6; i++)
		{
			T.Rest(900);
			ShowWindow w = ShowWindow.ForTest(ShowAct.Zoom, StyleKind.Mac, ShowShot.Of(Screen, 1.0), 1920.0, 1080.0, new Point(900.0, 500.0));
			w.ShowActivated = false;
			Stopwatch sw = Stopwatch.StartNew();
			double seen = 0.0, begun = 0.0;
			int n = 0;
			List<double> at = new List<double>();
			void Next(object? s, EventArgs e)
			{
				double now = sw.Elapsed.TotalMilliseconds;
				if (++n == 2)
				{
					seen = now;
					w.QaStarts(ShowAct.Zoom);
				}
				if (w.QaView.Size > 1.0 && begun == 0.0)
				{
					begun = now;
				}
				if (begun > 0.0)
				{
					at.Add(now);
				}
			}
			CompositionTarget.Rendering += Next;
			w.Show();
			T.Until(() => begun > 0.0, 8000);
			T.Rest(500);
			double end = sw.Elapsed.TotalMilliseconds;
			CompositionTarget.Rendering -= Next;
			double worst = at.Append(end).Zip(at.Append(end).Skip(1), (a, b) => b - a).DefaultIfEmpty(9999.0).Max();
			stalls.Add(worst);
			waits.Add(begun - seen);
			if (i == 0)
			{
				T.Check("movement: zoom is done by the graphics card", w.QaCard && RenderDevice.OnCard(w));
			}
			w.Leave(atOnce: true);
		}
		string Say(List<double> l) => string.Join(" ", l.Select(x => x.ToString("0", CultureInfo.InvariantCulture)));
		T.Check("movement: it does not stop once it has begun", stalls.Order().ElementAt(2) < 60.0, $"the longest time between two pictures {Say(stalls)} ms; the card came after {Say(waits)} ms");
		ShowWindow d = Made(ShowAct.Draw);
		T.Rest(300);
		bool none = !RenderDevice.OnCard(d) && !d.QaCard;
		d.Wheels(1.0, ModifierKeys.Control, new Point(900.0, 500.0));
		T.Check("movement: drawing does without the card until it is zoomed", none && T.Until(() => d.QaView.Size > 1.2, 8000) && RenderDevice.OnCard(d));
		d.Leave(atOnce: true);
	}

	// ----- pictures, a sheet for each mode: the four styles below each other, dark at the left and light at the right

	private static readonly StyleKind[] Kinds = { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 };

	private static void Sheet(string name, double w, double h, Int32Rect part, Func<StyleKind, bool, Window> make)
	{
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			dc.DrawRectangle(Brushes.Magenta, null, new Rect(0.0, 0.0, part.Width * 2 + 8, (part.Height + 8) * 4));
			foreach (bool dark in new[] { true, false })
			{
				ShellTheme.ForceForTest(dark);
				for (int i = 0; i < Kinds.Length; i++)
				{
					ShellStyle.ForTest = Kinds[i];
					FilesLook.ForTest = Kinds[i];
					Window s = make(Kinds[i], dark);
					BitmapSource b = Picture(s);
					Int32Rect of = new Int32Rect(part.X, part.Y, Math.Min(part.Width, b.PixelWidth - part.X), Math.Min(part.Height, b.PixelHeight - part.Y));
					dc.DrawImage(new CroppedBitmap(b, of), new Rect(dark ? 0.0 : part.Width + 8, i * (part.Height + 8), of.Width, of.Height));
					s.Close();
				}
			}
		}
		(ShellStyle.ForTest, FilesLook.ForTest) = (null, null);
		ShellTheme.ForceForTest(true);
		RenderTargetBitmap r = new RenderTargetBitmap(part.Width * 2 + 8, (part.Height + 8) * 4 - 8, 96.0, 96.0, PixelFormats.Pbgra32);
		r.Render(v);
		r.Freeze();
		T.Save(r, name);
	}

	private static void Pictures()
	{
		BitmapSource desk = Desk(1280, 720);
		Int32Rect all = new Int32Rect(0, 0, 1280, 720);
		Sheet("draw", 1280.0, 720.0, all, (kind, dark) =>
		{
			ShowWindow w = Made(ShowAct.Draw, kind, 1280.0, 720.0, on: desk);
			w.Inked(0);
			Stroke(w, ModifierKeys.None, false, Wave(140.0, 190.0, 300.0, 14.0));
			Stroke(w, ModifierKeys.Control | ModifierKeys.Shift, false, new Point(520.0, 190.0), new Point(690.0, 290.0));
			w.Inked(3);
			Stroke(w, ModifierKeys.Control, false, new Point(640.0, 262.0), new Point(745.0, 556.0));
			w.Inked(4);
			Stroke(w, ModifierKeys.None, true, new Point(330.0, 300.0), new Point(440.0, 370.0));
			w.Press(Key.D8, ModifierKeys.None);
			Stroke(w, ModifierKeys.None, false, new Point(855.0, 350.0), new Point(1185.0, 470.0));
			w.Press(Key.H, ModifierKeys.None);
			w.Inked(2);
			Stroke(w, ModifierKeys.None, false, new Point(142.0, 126.0), new Point(560.0, 128.0));
			w.Press(Key.T, ModifierKeys.None);
			w.Inked(5);
			w.Down(new Point(450.0, 420.0), ModifierKeys.None, false);
			w.Types("Look here");
			w.Press(Key.Escape, ModifierKeys.None);
			w.Inked(0);
			w.Press(Key.D3, ModifierKeys.None);
			w.Says("Width 4");
			w.QaArrive();
			return w;
		});
		Sheet("zoom", 1280.0, 720.0, all, (kind, dark) =>
		{
			ShowWindow w = Made(kind is StyleKind.Mac or StyleKind.Windows81 ? ShowAct.Zoom : ShowAct.Board, kind, 1280.0, 720.0, new Point(420.0, 380.0), desk);
			w.QaStarts(ShowAct.Zoom);
			if (kind == StyleKind.Windows81)
			{
				w.Press(Key.L, ModifierKeys.None);
			}
			else if (kind is StyleKind.Windows11 or StyleKind.Windows7)
			{
				w.Press(Key.D1, ModifierKeys.None);
				if (kind == StyleKind.Windows7)
				{
					w.Press(Key.K, ModifierKeys.None);
				}
				Stroke(w, ModifierKeys.None, false, Wave(200.0, 300.0, 700.0, 70.0, 120));
				w.Says("Saved in Pictures, Screenshots");
			}
			else
			{
				w.Says("2.5\u00D7");
			}
			w.QaArrive();
			return w;
		});
		// (the keys; a narrow screen, where the bar has two rows; the keys on a narrow screen; and a board with text and the light)
		BitmapSource narrow = Desk(853, 480);
		Sheet("help", 880.0, 480.0, new Int32Rect(0, 0, 880, 480), (kind, dark) =>
		{
			ShowWindow w = kind is StyleKind.Mac or StyleKind.Windows7 ? Made(ShowAct.Zoom, kind, 880.0, 480.0) : Made(ShowAct.Draw, kind, 853.0, 480.0, on: narrow);
			if (kind is StyleKind.Mac or StyleKind.Windows7)
			{
				w.Press(Key.F1, ModifierKeys.None);
			}
			else
			{
				w.Press(Key.H, ModifierKeys.None);
				w.Inked(3);
				Stroke(w, ModifierKeys.None, false, new Point(100.0, 90.0), new Point(360.0, 90.0));
				w.Says(ShowTools.Of(ShowAct.Draw).Name);
			}
			w.QaArrive();
			return w;
		});
		Sheet("back", 1280.0, 720.0, all, (kind, dark) => CameBack(kind, desk));
		ImageSource calm = ShowShot.Calm(ShowShot.Of(desk, 1.0).Soft);
		long now = 1000000L;
		Sheet("break", 1280.0, 720.0, all, (kind, dark) =>
		{
			ShowCount c = new ShowCount(15, () => now);
			ShowBreak b = ShowBreak.ForTest(kind, c, kind is StyleKind.Mac or StyleKind.Windows11 ? calm : null, 1280.0, 720.0);
			b.ShowActivated = false;
			b.Show();
			T.Rest(30);
			now += 268000L;
			b.QaTick();
			b.QaArrive(bar: true);
			b.UpdateLayout();
			return b;
		});
	}

	private static void Settings()
	{
		FakeKeys keys = new FakeKeys();
		keys.Others.Add((3u, 0x34u));
		ShowTools.QaKeys = keys;
		ShowTools.QaTypes = key => key == 0x32 ? "\u00B2 in Greek" : null;
		ShowTools.Switch(true);
		ShellStyle.ForTest = StyleKind.Mac;
		try
		{
			PcSettingsWindow hub = new PcSettingsWindow(null!) { Left = -6000.0, Top = -6000.0, ShowActivated = false, ShowInTaskbar = false };
			bool kept = hub.ShowPressed(ShowAct.Zoom, Key.LeftCtrl, ModifierKeys.Control) == "Ctrl+" && hub.ShowPressed(ShowAct.Zoom, Key.LeftAlt, ModifierKeys.Control | ModifierKeys.Alt) == "Ctrl+Alt+" && hub.ShowPressed(ShowAct.Zoom, Key.F8, ModifierKeys.Control | ModifierKeys.Alt) == null;
			T.Check("settings: a new key by pressing it", kept && ShowTools.KeyOf(ShowAct.Zoom).ToString() == "Ctrl+Alt+F8" && keys.Has[1] == (3u, 0x77u));
			hub.ShowPressed(ShowAct.Zoom, Key.Escape, ModifierKeys.None);
			hub.ShowPressed(ShowAct.Board, Key.Back, ModifierKeys.None);
			hub.ShowPressed(ShowAct.Board, Key.Q, ModifierKeys.None);
			T.Check("settings: none with Backspace, and a letter alone is refused", ShowTools.KeyOf(ShowAct.Zoom).ToString() == "Ctrl+Alt+F8" && !ShowTools.KeyOf(ShowAct.Board).Is);
						hub.QaRender(Path.Combine(T.Out, "settings.png"), "programs/show", 1100.0, 900.0);
			string[] known = HubCatalog.Rows.Select(r => r.Id).Where(i => i.StartsWith("show.", StringComparison.Ordinal)).ToArray(), lost = known.Where(i => hub.QaRowElement(i) == null).ToArray();
			T.Check("settings: every row the search knows is on the page", known.Length == 9 && lost.Length == 0 && HubCatalog.Row("show.on")?.Page == "programs/show" && HubCatalog.Row("programs.show")?.Page == "programs", known.Length + " rows" + string.Concat(lost.Select(i => ", without " + i)));
			hub.Close();
		}
		finally
		{
			ShellStyle.ForTest = null;
			ShowTools.Switch(false);
		}
	}
}
