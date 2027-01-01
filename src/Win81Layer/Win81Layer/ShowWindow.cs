#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Brushes = System.Windows.Media.Brushes;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace Win81Layer;

// Zoom, draw and board: one window over one screen, with a still picture of it (or an empty page). It comes as the screen is, so that
// nothing jumps, and everything else happens in it. When it closes nothing is left of it, the picture first of all.
internal sealed class ShowWindow : Window
{
	internal static ShowWindow? Now { get; private set; }

	private readonly Grid _all = new Grid();

	private readonly ShowStage _stage = new ShowStage();

	private readonly ShowGlass _g;

	private readonly ShowNote _note;

	private readonly ShowView _view = new ShowView();

	private readonly Dictionary<ShowGround, ShowPage> _pages = new Dictionary<ShowGround, ShowPage>();

	private readonly Rectangle _px;

	private readonly double _scale;

	private readonly bool _quiet;       // a test: never in front, never in the way

	private ShowBar? _bar;

	private ShowHelp? _help;

	private ShowShot? _shot;

	private ShowGround _ground;

	private bool _drawing, _fromZoom, _leaving, _gone;

	private nint _h, _before;

	private PhotosFull? _full;

	private Point _mouse;

	private ShowPage Page => _pages.TryGetValue(_ground, out ShowPage? p) ? p : _pages[_ground] = Found() ?? new ShowPage();

	private bool _found;

	private ShowGround? _board;     // the board that was seen last

	// What had to go without being asked to. (Not for zoom, where nobody asks for what was drawn on the screen.)
	private ShowPage? Found()
	{
		ShowPage? p = _ground == ShowGround.Screen && _fromZoom ? null : ShowKept.Take(_ground, Whole);
		_found |= p != null;
		return p;
	}

	private Size Whole => new Size(_view.W, _view.H);

	private ShowWindow(ShowAct act, Rectangle px, double scale, StyleKind kind, bool quiet)
	{
		(_px, _scale, _quiet) = (px, scale, quiet);
		_g = new ShowGlass(new FilesLook(kind, kind != StyleKind.Windows81));
		(WindowStyle, ResizeMode, ShowInTaskbar, Background) = (WindowStyle.None, ResizeMode.NoResize, false, Brushes.Black);
		(UseLayoutRounding, SnapsToDevicePixels, WindowStartupLocation) = (true, true, WindowStartupLocation.Manual);
		(Left, Top, Width, Height) = (px.Left / scale, px.Top / scale, px.Width / scale, px.Height / scale);
		(Topmost, ShowActivated) = (!quiet, !quiet);
		Title = act == ShowAct.Zoom ? "Zoom" : act == ShowAct.Board ? "Board" : "Draw on the screen";
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		_note = new ShowNote(_g);
		_all.Children.Add(_stage);
		_all.Children.Add(_note);
		Content = _all;
		AutomationProperties.SetName(_stage, Title);
		_view.Fits(px.Width / scale, px.Height / scale);
		_ink = ShowInks.Of(AppsKept.Get("show.colour"));
		_ground = act == ShowAct.Board ? ShowKept.Board : ShowGround.Screen;
		_fromZoom = act == ShowAct.Zoom;
		SourceInitialized += delegate
		{
			_h = new WindowInteropHelper(this).Handle;
			int off = 1;
			_ = DwmSetWindowAttribute(_h, 3, ref off, 4);   // (Windows would let it grow out of its middle)
			Look.RoundWindow(_h, round: false);
			if (!_quiet)
			{
				Look.Cloak(_h, true);
			}
			if (act == ShowAct.Zoom)
			{
				RenderDevice.Follow(this);
			}
			else if (HwndSource.FromHwnd(_h)?.CompositionTarget is { } target)
			{
				RenderDevice.Small(target);   // (see Card)
			}
		};
		// (the letters here are keys for colours and tools: an input method for Japanese, Chinese or Korean gets them only while one writes)
		InputMethod.SetIsInputMethodEnabled(this, false);
		InputMethod.SetIsInputMethodEnabled(_stage, false);
		PreviewKeyDown += OnKey;
		PreviewTextInput += (_, e) => { e.Handled = Types(e.Text); };
		MouseWheel += (_, e) => Wheels(e.Delta / 120.0, Keyboard.Modifiers, e.GetPosition(_stage));
		_stage.MouseMove += (_, e) => Moves(e.GetPosition(_stage), Keyboard.Modifiers);
		_stage.MouseLeftButtonDown += delegate(object _, MouseButtonEventArgs e)
		{
			_stage.Focus();
			_stage.CaptureMouse();
			Down(e.GetPosition(_stage), Keyboard.Modifiers, Keyboard.IsKeyDown(Key.Tab));
		};
		_stage.MouseLeftButtonUp += delegate(object _, MouseButtonEventArgs e)
		{
			Up(e.GetPosition(_stage), Keyboard.Modifiers);
			_stage.ReleaseMouseCapture();
		};
		// (the release and not the press: otherwise what lies below would get the release, and open its menu)
		MouseRightButtonUp += delegate { Back(); };
		Deactivated += delegate { Elsewhere(); };
	}

	// ----- how it comes

	internal static void Begin(ShowAct act)
	{
		if (Now is { } there)
		{
			if (!there.Uncovers())
			{
				there.Again(act);
			}
			return;
		}
		Stopwatch sw = Stopwatch.StartNew();
		(Rectangle at, double scale, _) = ShowScreen.OfMouse();
		// (the picture is taken while the window is being made)
		long took = 0L;
		Task<ShowShot?>? shot = act == ShowAct.Board ? null : Task.Run(delegate
		{
			ShowShot? s = ShowScreen.Fake ? ShowScreen.QaPicture?.Invoke() : ShowShot.Take(at, scale);
			took = sw.ElapsedMilliseconds;
			return s;
		});
		ShowWindow w = new ShowWindow(act, at, scale, ShellStyle.Now, quiet: ShowScreen.Fake);
		Now = w;
		try
		{
			w.Opens(act, shot, delegate { Logger.Log($"For presentations: {act} on {at.Width} x {at.Height} at {scale * 100.0:0} %: there after {sw.ElapsedMilliseconds} ms (the picture after {took})"); });
		}
		catch
		{
			w.GivesWay();   // (never a window over everything that nobody sees; what it had found goes on waiting)
			throw;
		}
	}

	private void Opens(ShowAct act, Task<ShowShot?>? shot, Action seen)
	{
		_before = ShowScreen.Front();
		bool away = ShowScreen.BarsAway(_px);   // (asked before this window is one of those that lie there)
		nint h = new WindowInteropHelper(this).EnsureHandle();
		ShowScreen.Lay(h, _px, _quiet);
		if (away)
		{
			Fills();
		}
		System.Windows.Point p = Here();
		ShowShot? picture = shot?.GetAwaiter().GetResult();
		if (shot != null && picture == null)
		{
			Logger.Log("For presentations: Windows gave no picture of the screen");
			Finish();
			return;
		}
		(double Size, Point Corner)? live = ShowLive.ViewOn(_px, _scale);
		Takes(picture, act, p, live);
		int pictures = 0;
		void Seen(object? sender, EventArgs e)
		{
			// (the second time: the first picture of it has been handed to Windows)
			if (++pictures == 2)
			{
				CompositionTarget.Rendering -= Seen;
				if (!_gone)
				{
					Look.Cloak(h, false);
					ShowLive.End(atOnce: true);
					seen();
					Starts(act, live != null);
				}
			}
		}
		CompositionTarget.Rendering += Seen;
		Show();
		ShowScreen.Lay(h, _px, _quiet);
		ToFront(_before);
	}

	private void ToFront(nint front)
	{
		if (_quiet)
		{
			return;
		}
		if (!Activate() || GetForegroundWindow() != _h)
		{
			uint thread = GetWindowThreadProcessId(front, out _);
			ForegroundBroker.Run(thread, front, delegate { SetForegroundWindow(_h); }, ForegroundBroker.TimeoutMs, () => !_gone);
		}
		_stage.Focus();
	}

	// A break lies over it, and nobody would see what a key does to it. So the first press only brings it back, as it was.
	private bool Uncovers()
	{
		if (_gone || _leaving || IsActive || !ShowBreak.Covers(_h))
		{
			return false;
		}
		ToFront(ShowScreen.Front());   // (first: a break that is in front gives the keyboard to whoever had it before)
		ShowBreak.GivesWay();
		return true;
	}

	// The bars are away for a talk or a film that fills the screen: they stay away for this window over it.
	private void Fills()
	{
		_full ??= new PhotosFull(this);
		_full.Known();
	}

	internal static ShowWindow ForTest(ShowAct act, StyleKind kind, ShowShot? shot, double w, double h, Point mouse)
	{
		ShowWindow s = new ShowWindow(act, new Rectangle(-6000, -6000, (int)w, (int)h), 1.0, kind, quiet: true);
		s.Takes(shot, act, mouse, null);
		return s;
	}

	private void Takes(ShowShot? shot, ShowAct act, Point p, (double Size, Point Corner)? live)
	{
		(_shot, _mouse) = (shot, p);
		_g.Whole = Whole;
		Ground(_ground);
		_view.Begin(p);
		if (live is { } l)
		{
			_view.Continue(l.Size, l.Corner);
			_view.Free(p);
		}
		if (act != ShowAct.Zoom)
		{
			Draws(true);
		}
		_stage.Look(_g.View = _view.Now);
		// The answer to the key is in the very first picture: until the graphics card is there nothing else is painted (see Card).
		if (!_found && !Hint() && act == ShowAct.Zoom && live == null)
		{
			Says(Words(FirstSize), 1100);
		}
		_noteSeen.Jump(_noteSeen.Target);
		_note.Opacity = _noteSeen.Value;
	}

	// What happens once it is seen.
	private void Starts(ShowAct act, bool asItIs)
	{
		if (act == ShowAct.Zoom && !asItIs)
		{
			_view.To(FirstSize, _mouse);
			Move();
		}
	}

	internal static double FirstSize => double.TryParse(AppsKept.Get("show.level"), NumberStyles.Float, CultureInfo.InvariantCulture, out double z) ? Math.Clamp(z, 1.25, 8.0) : 2.0;

	// The first times it says how it is used, and then no more.
	private bool Hint()
	{
		if (Times(_drawing ? "show.drawn" : "show.zoomed"))
		{
			Says(_drawing ? "Draw with the mouse. Space hides the bar, F1 shows all keys, Esc leaves" : "Wheel for the size, click to draw, F1 shows all keys, Esc leaves", 4200);
			return true;
		}
		return false;
	}

	private static bool Times(string name)
	{
		int times = int.TryParse(AppsKept.Get(name), out int n) ? n : 0;
		if (times < 3)
		{
			AppsKept.Set(name, (times + 1).ToString(CultureInfo.InvariantCulture));
		}
		return times < 3;
	}

	private Point Here()
	{
		System.Drawing.Point c = ShowScreen.Fake ? ShowScreen.QaMouse : System.Windows.Forms.Cursor.Position;
		return new Point((c.X - _px.X) / _scale, (c.Y - _px.Y) / _scale);
	}

	// The key that opens one of them, while this is open.
	internal void Again(ShowAct act)
	{
		switch (act)
		{
		case ShowAct.Zoom when !_drawing || _shot == null:
			Leaves();
			break;
		case ShowAct.Zoom:
			Draws(false);
			if (_view.Wanted < 1.02)
			{
				_view.To(FirstSize, _mouse);
			}
			Move();
			break;
		case ShowAct.Draw when !_drawing:
			Draws(true);
			break;
		case ShowAct.Draw when _ground != ShowGround.Screen && _shot != null:
			Ground(ShowGround.Screen);
			break;
		case ShowAct.Board when _ground == ShowGround.Screen:
			Draws(true);
			Ground(_board ?? ShowKept.Board);
			break;
		case ShowAct.Board when _shot != null:
			Ground(ShowGround.Screen);
			break;
		default:
			Leaves();
			break;
		}
	}

	// (the keyboard is in another window, on another screen perhaps: then the key may have been meant to lead back here)
	private void Leaves()
	{
		if (!IsActive && !_leaving)
		{
			Keeps();
		}
		Leave();
	}

	// ----- what is seen

	private void Ground(ShowGround to)
	{
		EndText();
		(_ground, _found) = (to, false);
		_board = to == ShowGround.Screen ? _board : to;
		_stage.Takes(_shot, to, Whole);
		_stage.Shows(Page.Marks, Whole);
		(_g.Soft, _g.Flat) = (to == ShowGround.Screen ? _shot?.Soft : null, to == ShowGround.Black ? ShowStage.Black : ShowStage.White);
		Glass();
		Tells();
		if (_found && Times(to == ShowGround.Screen ? "show.back" : "show.left"))
		{
			Says(to == ShowGround.Screen ? "Ctrl+Z brings back what was drawn before" : "As you left it. E clears it", 3200);
		}
	}

	// What floats shows what lies below it: again when that has changed.
	private void Glass()
	{
		_g.View = _view.Now;
		_bar?.InvalidateVisual();
		if (_note.Opacity > 0.0)
		{
			_note.InvalidateVisual();
		}
		_help?.InvalidateVisual();
	}

	// The whole picture painted again takes the processor 50 ms on a full HD screen, so what moves all of it is done by the graphics
	// card. Windows needs a moment to bring it, 0.1 s and a multiple of that on a busy PC, and nothing of ours is painted meanwhile.
	// So nothing begins to move before it is there. Drawing on the plain screen or on a board paints small parts and does without it.
	private int _card;      // 1: on its way, 2: there, or there is none

	private int _cards;

	private long _asked;

	private bool Card()
	{
		if (_card == 2 || _leaving)
		{
			return true;
		}
		if (_card == 0)
		{
			_card = 1;
			_asked = Stopwatch.GetTimestamp();
			if (!_fromZoom)
			{
				RenderDevice.Follow(this);
				OnContentRendered(EventArgs.Empty);   // (it waits for the first picture, and that one was long ago)
			}
			CompositionTarget.Rendering += Comes;
		}
		return false;
	}

	private void Comes(object? sender, EventArgs e)
	{
		Frames.LetOthers();
		_cards += !_gone && RenderDevice.OnCard(this) ? 1 : 0;
		// (the third picture after the change: the first two are the ones it is waited for)
		if (_gone || _cards >= 3 || _cards == 0 && Stopwatch.GetElapsedTime(_asked).TotalMilliseconds > 150.0)
		{
			CompositionTarget.Rendering -= Comes;
			_card = 2;
			if (!_gone)
			{
				if (!_quiet)
				{
					Logger.Log($"For presentations: {(_cards > 0 ? "the graphics card was there" : "no graphics card, begun")} after {Stopwatch.GetElapsedTime(_asked).TotalMilliseconds:0} ms");
				}
				Move();
				Frames.Run(Lights);
			}
		}
	}

	internal bool QaCard => _card == 2;

	private void Move()
	{
		if (!Motion.Enabled)
		{
			_view.Arrive();
			Placed();
			if (_leaving)
			{
				Finish();
			}
			return;
		}
		if (Card())
		{
			Frames.Run(Moving);
		}
	}

	private bool Moving(double dt)
	{
		if (_gone)
		{
			return false;
		}
		bool more = _view.Step(dt);
		Placed();
		if (!more && _leaving)
		{
			Finish();
		}
		return more;
	}

	private void Placed()
	{
		_stage.Look(_view.Now);
		Glass();
		if (_drawing)
		{
			Points();
		}
	}

	private string Level => Words(_view.Wanted);

	private static string Words(double size) => size.ToString(size < 10.0 ? "0.#" : "0", CultureInfo.CurrentCulture) + "\u00D7";

	// ----- drawing

	private ShowTool _tool = ShowTool.Pen;

	private int _ink;

	private double _pen = 4.0, _marker = 22.0, _letters = 32.0;

	private ShowMark? _new;          // what is being drawn or written now

	private bool _writes, _first;    // first: the press that began the drawing, which leaves no dot

	private Point _downAt;

	internal double LineWidth
	{
		get => _tool switch { ShowTool.Marker => _marker, ShowTool.Text => _letters, _ => _pen };
		set
		{
			switch (_tool)
			{
			case ShowTool.Marker:
				_marker = Math.Clamp(value, 8.0, 80.0);
				break;
			case ShowTool.Text:
				_letters = Math.Clamp(value, 12.0, 160.0);
				break;
			default:
				_pen = Math.Clamp(value, 1.0, 40.0);
				break;
			}
		}
	}

	private void Draws(bool on)
	{
		if (on == _drawing)
		{
			return;
		}
		EndText();
		_drawing = on;
		if (on)
		{
			_view.Hold();
			if (_bar == null)
			{
				MakeBar();
			}
			Tells();
		}
		else
		{
			_new = null;
			_stage.Draws(null, Whole);
			if (_ground != ShowGround.Screen)
			{
				Ground(ShowGround.Screen);
			}
			_view.Free(_mouse);
			Move();
		}
		Points();
		BarSeen();
	}

	// What is held down while one begins chooses the shape, as long as the pen or the marker is in the hand.
	private ShowTool Which(ModifierKeys m, bool tab)
	{
		if (_tool is not (ShowTool.Pen or ShowTool.Marker))
		{
			return _tool;
		}
		bool ctrl = (m & ModifierKeys.Control) != 0, shift = (m & ModifierKeys.Shift) != 0;
		return tab ? ShowTool.Ellipse : ctrl && shift ? ShowTool.Arrow : ctrl ? ShowTool.Box : shift ? ShowTool.Line : _tool;
	}

	internal void Down(Point p, ModifierKeys m, bool tab)
	{
		_mouse = p;
		if (Unhelp())
		{
			return;
		}
		_first = false;
		if (!_drawing)
		{
			Draws(true);
			_first = true;
		}
		bool wrote = _writes;
		EndText();
		ShowTool tool = Which(m, tab);
		Point at = _view.InPicture(p);
		_downAt = p;
		if (tool == ShowTool.Text && _first)
		{
			return;
		}
		if (tool == ShowTool.Blur && _ground != ShowGround.Screen)
		{
			Says("There is nothing to blur on a board");
			return;
		}
		double z = _view.Size;
		bool light = _tool == ShowTool.Marker;
		_new = new ShowMark { Tool = tool, Light = light, Color = ShowInks.All[_ink].Color, Width = (light && tool is ShowTool.Line or ShowTool.Arrow && light ? _marker : light && tool != ShowTool.Marker ? _pen : LineWidth) / z };
		_new.Points.Add(at);
		if (tool == ShowTool.Text)
		{
			// (the letters stand where the mouse is, and not below it)
			_new.Points[0] = new Point(at.X, at.Y - _new.Width * 0.66);
			_writes = true;
			InputMethod.SetIsInputMethodEnabled(_stage, true);
			_stage.Draws(_new, Whole, caret: true);
			if (!wrote && Hinted("show.wrote"))
			{
				Says("Type. Enter for a new line, the wheel for the size, Esc when it is done", 3600);
			}
			return;
		}
		if (!_first)
		{
			_stage.Draws(_new, Whole);
		}
		Aside(p);
	}

	private static bool Hinted(string name)
	{
		bool first = AppsKept.Get(name) == null;
		AppsKept.Set(name, "1");
		return first;
	}

	internal void Moves(Point p, ModifierKeys m)
	{
		_mouse = p;
		if (_spot.Target > 0.0)
		{
			_stage.Spot(p, _spotSize, _spot.Value);
		}
		if (!_drawing)
		{
			_view.Follow(p);
			if (_view.Wanted > 1.0 || _view.Size > 1.0)
			{
				Move();
			}
			return;
		}
		if (_new == null || _writes)
		{
			return;
		}
		Point at = _view.InPicture(p);
		if (_new.Tool is ShowTool.Pen or ShowTool.Marker)
		{
			if ((_new.B - at).Length * _view.Size >= 1.2)
			{
				_new.Points.Add(at);
			}
		}
		else
		{
			// (Shift keeps a shape regular when it was not Shift that chose it)
			if ((m & ModifierKeys.Shift) != 0 && _tool == _new.Tool && _new.Tool != ShowTool.Blur)
			{
				at = ShowPaint.Straight(_new.Tool, _new.A, at);
			}
			if (_new.Points.Count == 1)
			{
				_new.Points.Add(at);
			}
			else
			{
				_new.Points[1] = at;
			}
		}
		Aside(p);
		_moved = true;
		Frames.Run(Inks);
	}

	private bool _moved;

	// Once for a picture of the screen, however often the mouse speaks.
	private bool Inks(double dt)
	{
		if (!_moved || _new == null || _gone)
		{
			return false;
		}
		_moved = false;
		_stage.Draws(_new, Whole);
		return true;
	}

	internal void Up(Point p, ModifierKeys m)
	{
		if (_new == null || _writes)
		{
			return;
		}
		Moves(p, m);
		ShowMark done = _new;
		(_new, _moved) = (null, false);
		_stage.Draws(null, Whole);
		Aside(null);
		if (done.Empty || _first && (p - _downAt).Length < 4.0)
		{
			return;
		}
		Page.Add(done);
		Showed();
	}

	private void Showed()
	{
		_stage.Shows(Page.Marks, Whole);
		Tells();
	}

	// ----- writing

	internal bool Types(string text)
	{
		if (!_writes || _new == null)
		{
			return false;
		}
		string good = new string(text.Where(c => !char.IsControl(c)).ToArray());
		if (good.Length > 0)
		{
			_new.Text += good;
			_stage.Draws(_new, Whole, caret: true);
		}
		return true;
	}

	private void EndText()
	{
		if (!_writes)
		{
			return;
		}
		InputMethod.SetIsInputMethodEnabled(_stage, false);   // (first: a word that is being put together is given out by it)
		ShowMark done = _new!;
		(_new, _writes) = (null, false);
		_stage.Draws(null, Whole);
		if (!done.Empty)
		{
			Page.Add(done);
			Showed();
		}
	}

	// ----- the wheel and the keys

	internal void Wheels(double by, ModifierKeys m, Point p)
	{
		_mouse = p;
		if ((m & ModifierKeys.Shift) != 0 && _spot.Target > 0.0)
		{
			_spotSize = Math.Clamp(_spotSize * Math.Pow(1.15, by), 50.0, 700.0);
			_stage.Spot(p, _spotSize, _spot.Value);
		}
		else if (!_drawing || (m & ModifierKeys.Control) != 0)
		{
			Sizes(by);
		}
		else
		{
			int notches = _notches.Take((int)Math.Round(by * 120.0));
			if (notches != 0)
			{
				Widens(notches);
			}
		}
	}

	private ShowNotches _notches;

	private void Sizes(double by)
	{
		if (_leaving)
		{
			return;
		}
		_view.By(by, _mouse);
		Says(Level, 900);
		Move();
	}

	// (in steps that are as large as the line is wide: one dot for a thin one, more for a thick one)
	private void Widens(int by)
	{
		double now = LineWidth, step = _tool == ShowTool.Text ? 4.0 : _tool == ShowTool.Marker ? 2.0 : now + (by < 0 ? -0.01 : 0.0) < 10.0 ? 1.0 : 2.0;
		LineWidth = now + by * step;
		if (_writes && _new != null)
		{
			_new.Width = _letters / _view.Size;
			_stage.Draws(_new, Whole, caret: true);
		}
		Says((_tool == ShowTool.Text ? "Letters " : "Width ") + LineWidth.ToString("0", CultureInfo.CurrentCulture), 900);
		Tells();
	}

	private void OnKey(object sender, KeyEventArgs e)
	{
		if (_writes && e.Key == Key.ImeProcessed)
		{
			return;   // (it belongs to the word the input method is putting together: Enter, Esc, the arrows and all)
		}
		Key key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
		ModifierKeys m = Keyboard.Modifiers;
		if (key == Key.F4 && (m & ModifierKeys.Alt) != 0)
		{
			return;   // (Windows closes it)
		}
		e.Handled = Press(key, m, e.IsRepeat);
	}

	// True: it was for this window.
	internal bool Press(Key key, ModifierKeys m, bool again = false)
	{
		if (key == Key.Tab)
		{
			return true;   // (held down for an ellipse)
		}
		if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt)
		{
			return false;
		}
		if (key == Key.F1)
		{
			if (!Unhelp())
			{
				Help();
			}
			return true;
		}
		bool ctrl = (m & ModifierKeys.Control) != 0 && (m & ModifierKeys.Alt) == 0, shift = (m & ModifierKeys.Shift) != 0;
		if (Unhelp() && key == Key.Escape)
		{
			return true;
		}
		if (_writes)
		{
			switch (key)
			{
			case Key.Escape:
				EndText();
				return true;
			case Key.Enter:
				_new!.Text += "\n";
				_stage.Draws(_new, Whole, caret: true);
				return true;
			case Key.Back:
				if (_new!.Text.Length > 0)
				{
					int[] starts = StringInfo.ParseCombiningCharacters(_new.Text);
					_new.Text = _new.Text.Substring(0, starts[^1]);
					_stage.Draws(_new, Whole, caret: true);
				}
				return true;
			case Key.Up or Key.Down:
				Widens(key == Key.Up ? 1 : -1);
				return true;
			case Key.Z when ctrl:
				InputMethod.SetIsInputMethodEnabled(_stage, false);
				(_new, _writes) = (null, false);
				_stage.Draws(null, Whole);
				return true;
			}
			if (!ctrl)
			{
				return false;   // a letter
			}
		}
		if (ctrl)
		{
			switch (key)
			{
			case Key.C:
				Copy();
				return true;
			case Key.S:
				Save();
				return true;
			case Key.Z when shift:
			case Key.Y:
				if (_drawing && Page.Redo())
				{
					Showed();
				}
				return true;
			case Key.Z:
				if (_drawing && Page.Undo())
				{
					Showed();
				}
				return true;
			case Key.OemPlus or Key.Add or Key.OemMinus or Key.Subtract:
				Sizes(key is Key.OemPlus or Key.Add ? 1.0 : -1.0);
				return true;
			}
			return false;
		}
		if ((m & ModifierKeys.Alt) != 0)
		{
			return false;
		}
		switch (key)
		{
		case Key.Escape:
			Leave();
			return true;
		case Key.L when !again:
			Light();
			return true;
		case Key.PageUp or Key.PageDown or Key.OemPlus or Key.Add or Key.OemMinus or Key.Subtract:
			Sizes(key is Key.PageUp or Key.OemPlus or Key.Add ? 1.0 : -1.0);
			return true;
		case Key.Left or Key.Right when shift || !_drawing:
		case Key.Up or Key.Down when shift:
			_view.Pan(key == Key.Left ? -1.0 : key == Key.Right ? 1.0 : 0.0, key == Key.Up ? -1.0 : key == Key.Down ? 1.0 : 0.0);
			Move();
			if (_drawing)
			{
				Placed();
			}
			return true;
		case Key.Up or Key.Down when !_drawing:
			Sizes(key == Key.Up ? 1.0 : -1.0);
			return true;
		case Key.Up or Key.Down:
			Widens(key == Key.Up ? 1 : -1);
			return true;
		case Key.D when !_drawing:
			Draws(true);
			Hint();
			return true;
		}
		int colour = Array.FindIndex(ShowInks.All, c => c.Key == key), tool = key is >= Key.D1 and <= Key.D8 ? key - Key.D0 : key is >= Key.NumPad1 and <= Key.NumPad8 ? key - Key.NumPad0 : key switch { Key.H => (int)ShowTool.Marker, Key.T => (int)ShowTool.Text, Key.X => (int)ShowTool.Blur, _ => 0 };
		bool board = key is Key.W or Key.K;
		if (colour < 0 && tool == 0 && !board && !(_drawing && key is Key.E or Key.Space && _drawing))
		{
			return false;
		}
		Draws(true);
		if (colour >= 0)
		{
			Inked(colour);
		}
		else if (tool > 0)
		{
			Takes((ShowTool)tool);
		}
		else if (board && !again)
		{
			Board(key == Key.W ? ShowGround.White : ShowGround.Black);
		}
		else if (key == Key.E)
		{
			Clear();
		}
		else if (key == Key.Space && !again)
		{
			HideBar(_barOn);
		}
		return true;
	}

	internal void Inked(int colour)
	{
		_ink = colour;
		AppsKept.Set("show.colour", ShowInks.All[colour].Name);
		if (_writes && _new != null)
		{
			_new.Color = ShowInks.All[colour].Color;
			_stage.Draws(_new, Whole, caret: true);
		}
		Tells();
		Points();
	}

	internal void Takes(ShowTool tool)
	{
		if (tool != _tool)
		{
			EndText();
			_tool = tool;
			Tells();
			Points();
		}
	}

	// The same one again leads back to the screen, if there is one behind it.
	internal void Board(ShowGround ground) => Ground(_ground == ground && _shot != null ? ShowGround.Screen : ground);

	private void Clear()
	{
		EndText();
		if (Page.Clear())
		{
			Showed();
		}
	}

	private void Back()
	{
		if (Unhelp())
		{
			return;
		}
		if (_writes)
		{
			EndText();
		}
		else if (_drawing && _fromZoom)
		{
			Draws(false);
		}
		else
		{
			Leave();
		}
	}

	// ----- light around the mouse

	private readonly Spring _spot = new Spring(0.0, 0.22, 1.0, 0.004);

	private double _spotSize = 150.0;

	private void Light()
	{
		_spot.Target = _spot.Target > 0.0 ? 0.0 : 1.0;
		if (!Motion.Enabled)
		{
			_spot.Jump(_spot.Target);
			_stage.Spot(_mouse, _spotSize, _spot.Value);
			return;
		}
		if (Card())
		{
			Frames.Run(Lights);
		}
	}

	private bool Lights(double dt)
	{
		bool more = _spot.Step(dt) && !_gone;
		_stage.Spot(_mouse, _spotSize, _spot.Value);
		return more;
	}

	// ----- the bar

	private bool _barOn = AppsKept.Get("show.bar") != "0";

	private readonly Spring _barSeen = new Spring(0.0, 0.24, 1.0, 0.004);

	private readonly TranslateTransform _barAt = new TranslateTransform();

	private ShowKey[] _tools = Array.Empty<ShowKey>(), _inks = Array.Empty<ShowKey>();

	private ShowKey? _wide, _undo, _clear, _white, _black;

	private readonly ShowWidth _dot = new ShowWidth();

	private void MakeBar()
	{
		ShowBar b = new ShowBar(_g) { Margin = new Thickness(0.0, 0.0, 0.0, _g.Kind == StyleKind.Windows81 ? 0.0 : 24.0 - ShowBar.Room), Opacity = 0.0, RenderTransform = _barAt, Cursor = Cursors.Arrow };
		ShowKey Key(int group, int sign, string name, Action act, Action<DrawingContext, System.Windows.Media.Brush>? art = null, System.Windows.Media.Color? colour = null)
		{
			ShowKey k = new ShowKey(_g, group, sign, name, act, art, colour);
			b.Children.Add(k);
			return k;
		}
		_tools = new[]
		{
			Key(0, 0xE70F, "Pen\n1", () => Takes(ShowTool.Pen)),
			Key(0, 0, "Line\n2, or hold Shift", () => Takes(ShowTool.Line), ShowKey.Line),
			Key(0, 0, "Arrow\n3, or hold Ctrl and Shift", () => Takes(ShowTool.Arrow), ShowKey.Arrow),
			Key(0, 0, "Box\n4, or hold Ctrl", () => Takes(ShowTool.Box), ShowKey.Box),
			Key(0, 0, "Ellipse\n5, or hold Tab", () => Takes(ShowTool.Ellipse), ShowKey.Ellipse),
			Key(0, 0xE7E6, "Marker\n6 or H", () => Takes(ShowTool.Marker)),
			Key(0, 0xE8D2, "Text\n7 or T", () => Takes(ShowTool.Text)),
			Key(0, 0, "Blur a part\n8 or X", () => Takes(ShowTool.Blur), ShowKey.Blur)
		};
		_inks = ShowInks.All.Select((c, i) => Key(1, 0, c.Name + "\n" + c.Key, () => Inked(i), colour: c.Color)).ToArray();
		_wide = Key(1, 0, "Width\nWheel, Up and Down", NextWidth, _dot.Draw);
		_undo = Key(2, 0xE7A7, "Undo\nCtrl+Z", delegate { Press(System.Windows.Input.Key.Z, ModifierKeys.Control); });
		_clear = Key(2, 0xE74D, "Clear\nE", Clear);
		_white = Key(2, 0, "White board\nW", () => Board(ShowGround.White), ShowKey.Board(white: true));
		_black = Key(2, 0, "Black board\nK", () => Board(ShowGround.Black), ShowKey.Board(white: false));
		Key(2, 0xE8C8, "Copy the picture\nCtrl+C", Copy);
		Key(2, 0xE74E, "Save in Pictures\nCtrl+S", Save);
		Key(2, 0xE70D, "Hide the bar\nSpace", () => HideBar(true));
		Key(2, 0xE711, "Leave\nEsc", () => Leave());
		b.SizeChanged += delegate { b.InvalidateVisual(); };   // (where it lies is known only now, and its glass shows that part)
		_bar = b;
		_all.Children.Insert(1, b);
	}

	private void NextWidth()
	{
		double[] steps = _tool switch { ShowTool.Marker => new[] { 14.0, 22.0, 34.0, 50.0 }, ShowTool.Text => new[] { 20.0, 32.0, 48.0, 72.0 }, _ => new[] { 2.0, 4.0, 8.0, 14.0 } };
		double now = LineWidth;
		LineWidth = steps.FirstOrDefault(s => s > now + 0.1, steps[0]);
		Widens(0);
	}

	// The bar shows what is chosen and what can be done.
	private void Tells()
	{
		if (_bar == null)
		{
			return;
		}
		for (int i = 0; i < _tools.Length; i++)
		{
			_tools[i].On = (int)_tool == i + 1;
		}
		for (int i = 0; i < _inks.Length; i++)
		{
			_inks[i].On = i == _ink;
		}
		(_dot.Now, _dot.Color, _dot.Light, _dot.Letters) = (LineWidth, ShowInks.All[_ink].Color, _tool == ShowTool.Marker, _tool == ShowTool.Text);
		_wide!.InvalidateVisual();
		_wide.IsEnabled = _tool != ShowTool.Blur;
		_tools[7].IsEnabled = _ground == ShowGround.Screen;
		_undo!.IsEnabled = Page.CanUndo;
		_clear!.IsEnabled = Page.Marks.Length > 0;
		(_white!.On, _black!.On) = (_ground == ShowGround.White, _ground == ShowGround.Black);
	}

	private void HideBar(bool hide)
	{
		_barOn = !hide;
		AppsKept.Set("show.bar", hide ? "0" : null);
		if (hide && Hinted("show.hid"))
		{
			Says("Space brings the bar back");
		}
		BarSeen();
	}

	private bool _aside, _rises;

	// It makes room for the hand that draws close to it.
	private void Aside(Point? p)
	{
		bool aside = false;
		if (p is Point at && _bar != null && _new != null)
		{
			Rect r = _bar.Place;
			if (!r.IsEmpty)
			{
				r.Inflate(28.0, 28.0);
				aside = r.Contains(at);
			}
		}
		if (aside != _aside)
		{
			_aside = aside;
			BarSeen();
		}
	}

	private void BarSeen()
	{
		if (_bar == null)
		{
			return;
		}
		_barSeen.Target = !_drawing || !_barOn || _leaving ? 0.0 : _aside ? 0.14 : 1.0;
		_bar.IsHitTestVisible = _barSeen.Target == 1.0;
		// (it comes up from below and goes back there; aside it only becomes faint)
		_rises = Motion.AllowScale && (_barSeen.Target == 0.0 || _barSeen.Value < 0.01 || _rises && !_aside);
		if (!Motion.Enabled)
		{
			_barSeen.Jump(_barSeen.Target);
			BarPlaced();
			return;
		}
		Frames.Run(BarMoves);
	}

	private bool BarMoves(double dt)
	{
		bool more = _barSeen.Step(dt) && !_gone;
		BarPlaced();
		return more;
	}

	private void BarPlaced()
	{
		double t = _barSeen.Value;
		_bar!.Opacity = Math.Clamp(t, 0.0, 1.0);
		_bar.Visibility = t <= 0.0 ? Visibility.Hidden : Visibility.Visible;
		_barAt.Y = _rises ? Math.Round((1.0 - Math.Clamp(t, 0.0, 1.0)) * (_g.Kind == StyleKind.Windows81 ? 36.0 : 14.0)) : 0.0;
	}

	// ----- what it says

	private readonly Spring _noteSeen = new Spring(0.0, 0.20, 1.0, 0.004);

	private DispatcherTimer? _noteEnds;

	internal void Says(string what, int ms = 1700)
	{
		_note.Shows(what);
		_noteSeen.Target = 1.0;
		if (_noteEnds == null)
		{
			_noteEnds = new DispatcherTimer(DispatcherPriority.Input);
			_noteEnds.Tick += delegate
			{
				_noteEnds!.Stop();
				_noteSeen.Target = 0.0;
				Note();
			};
		}
		_noteEnds.Stop();
		_noteEnds.Interval = TimeSpan.FromMilliseconds(ms);
		_noteEnds.Start();
		Note();
		_note.InvalidateVisual();
	}

	private void Note()
	{
		if (!Motion.Enabled)
		{
			_noteSeen.Jump(_noteSeen.Target);
			_note.Opacity = _noteSeen.Value;
			return;
		}
		Frames.Run(Notes);
	}

	private bool Notes(double dt)
	{
		bool before = _note.Opacity > 0.0, more = _noteSeen.Step(dt) && !_gone;
		_note.Opacity = Math.Clamp(_noteSeen.Value, 0.0, 1.0);
		if (!before)
		{
			_note.InvalidateVisual();
		}
		return more;
	}

	private void Help()
	{
		_help = new ShowHelp(_g, zoom: !_drawing);
		_help.SizeChanged += delegate { _help?.InvalidateVisual(); };
		_all.Children.Add(_help);
	}

	private bool Unhelp()
	{
		if (_help == null)
		{
			return false;
		}
		_all.Children.Remove(_help);
		_help = null;
		return true;
	}

	// ----- the pointer

	private (double Size, int Ink, ShowTool Tool, bool Draws) _pointer;

	private void Points()
	{
		double wide = _tool is ShowTool.Pen or ShowTool.Marker ? LineWidth * _scale : 0.0;
		var now = (wide, _ink, _tool, _drawing);
		if (now == _pointer || _quiet && !QaPointer)
		{
			return;
		}
		_pointer = now;
		Cursor? old = _stage.Cursor;
		_stage.Cursor = !_drawing ? Cursors.Arrow : _tool == ShowTool.Text ? Cursors.IBeam : ShowCursor.Of(wide, ShowInks.All[_ink].Color, _tool == ShowTool.Marker, _scale);
		if (old != null && old != Cursors.Arrow && old != Cursors.IBeam && old != Cursors.Cross)
		{
			old.Dispose();
		}
	}

	internal bool QaPointer;

	// ----- the picture as a picture

	internal static Action<BitmapSource>? QaCopy;

	internal static Func<BitmapSource, string, bool>? QaSave;

	private BitmapSource Made()
	{
		EndText();
		return _stage.Made(_px.Width, _px.Height);
	}

	internal void Copy()
	{
		try
		{
			BitmapSource b = Made();
			if (QaCopy != null)
			{
				QaCopy(b);
			}
			else
			{
				Clipboard.SetImage(b);
			}
			Says("Copied");
		}
		catch (Exception ex) when (ex is COMException or ExternalException or OutOfMemoryException)
		{
			Logger.Log("For presentations: copy: " + ex.Message);
			Says("The clipboard is busy. Try again");
		}
	}

	internal void Save()
	{
		BitmapSource b = Made();
		string name = "Drawing " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture) + ".png";
		Task.Run(() => QaSave != null ? QaSave(b, name) : Written(b, name)).ContinueWith(delegate(Task<bool> t)
		{
			if (!_gone)
			{
				Says(t.IsCompletedSuccessfully && t.Result ? "Saved in Pictures, Screenshots" : "It could not be saved");
			}
		}, TaskScheduler.FromCurrentSynchronizationContext());
	}

	private static bool Written(BitmapSource b, string name)
	{
		try
		{
			string folder = NativePinSync.KnownFolderPath(new Guid("b7bede81-df94-4682-a7d8-57a52620b86f")) ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
			Directory.CreateDirectory(folder);
			PngBitmapEncoder png = new PngBitmapEncoder();
			png.Frames.Add(BitmapFrame.Create(b));
			using FileStream to = new FileStream(Path.Combine(folder, name), FileMode.CreateNew, FileAccess.Write);
			png.Save(to);
			return true;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ExternalException)
		{
			Logger.Log("For presentations: save: " + ex.Message);
			return false;
		}
	}

	// ----- how it goes

	// Somebody works in another window now. On another screen: the picture stays, for the people who look at it. On this one: it goes.
	private DispatcherTimer? _other;

	private void Elsewhere()
	{
		if (_quiet && !ShowScreen.Fake || _leaving || _gone)
		{
			return;
		}
		_other ??= new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
		_other.Interval = TimeSpan.FromMilliseconds(70);
		_other.Tick -= Looks;
		_other.Tick += Looks;
		_other.Start();
	}

	private void Looks(object? sender, EventArgs e)
	{
		// (only while another window is in front: nobody tells when that one goes to another screen or another one comes)
		_other!.Interval = TimeSpan.FromMilliseconds(300);
		if (_gone || IsActive)
		{
			_other.Stop();
			return;
		}
		nint front = ShowScreen.Front();
		if (front == 0 || front == _h || !ShowScreen.Same(front, _h))
		{
			return;
		}
		if (ShowBreak.Is(front))
		{
			_other.Stop();   // (the break only lies over it, and says when it goes)
			return;
		}
		GetWindowThreadProcessId(front, out uint process);
		if (!(process == (uint)Environment.ProcessId && !GetWindowRect(front, out _)))
		{
			_other.Stop();
			_before = 0;   // (the keyboard is where it is wanted)
			GivesWay();
		}
	}

	// A break that lay over it has gone. What is in front now?
	internal static void Uncovered()
	{
		if (Now is { IsActive: false } w)
		{
			w.Elsewhere();
		}
	}

	// It has to go and nobody asked for it: what is drawn is kept for the next one.
	private void GivesWay()
	{
		if (!_leaving && !_gone)
		{
			Keeps();
		}
		Leave(atOnce: true);
	}

	private void Keeps()
	{
		EndText();
		if (!_first && _new is { Empty: false } half)
		{
			Page.Add(half);   // (a line that was just being drawn)
		}
		ShowKept.Keep(_pages, _board, Whole);
	}

	internal static void ScreensChanged() => Now?.Fits();

	// Its own screen is as it was: it stays, on its place and over the bars, which are made again in a moment. Otherwise the picture is
	// one of a screen that is not there any more.
	private void Fits()
	{
		if (_gone)
		{
			return;
		}
		if (!ShowScreen.Stands(_px, _scale))
		{
			GivesWay();
			return;
		}
		if (!ShowScreen.Lies(_h, _px))
		{
			ShowScreen.Back(_h, _px);
		}
		Fills();
	}

	internal void Leave(bool atOnce = false)
	{
		if (_gone)
		{
			return;
		}
		if (_leaving || atOnce)
		{
			Finish();
			return;
		}
		EndText();
		_leaving = true;
		Unhelp();
		BarSeen();
		_noteSeen.Target = 0.0;
		Note();
		_spot.Target = 0.0;
		Frames.Run(Lights);
		if (_view.Size < 1.02 || !Motion.Enabled)
		{
			Finish();
			return;
		}
		if (_drawing)
		{
			_view.Free(_mouse);
		}
		_view.To(1.0, _mouse);
		Move();
	}

	private void Finish()
	{
		if (!_gone)
		{
			_gone = true;
			if (!_quiet && _before != 0 && GetForegroundWindow() == _h)
			{
				SetForegroundWindow(_before);   // the keys go where they went before
			}
			Close();
		}
	}

	protected override void OnClosed(EventArgs e)
	{
		_gone = true;
		base.OnClosed(e);
		if (ReferenceEquals(Now, this))
		{
			Now = null;
		}
		_noteEnds?.Stop();
		_other?.Stop();
		_full?.Forget();
		if (_stage.Cursor is { } c && c != Cursors.Arrow && c != Cursors.IBeam && c != Cursors.Cross)
		{
			_stage.Cursor = null;
			c.Dispose();
		}
		// The pictures are the large things here: they go back now and not when the next work of the launcher asks for room.
		_stage.Forget();
		(_shot, _g.Soft) = (null, null);
		_pages.Clear();
		Content = null;
		Task.Delay(400).ContinueWith(delegate { GC.Collect(2, GCCollectionMode.Forced, blocking: false); }, TaskScheduler.Default);
	}

	// ----- for the tests

	internal ShowStage QaStage => _stage;

	internal ShowBar? QaBar => _bar;

	internal ShowNote QaNote => _note;

	internal ShowView QaView => _view;

	internal ShowMark[] QaMarks => Page.Marks;

	internal ShowMark? QaNew => _new;

	internal bool QaWrites => _writes;

	internal bool QaDraws => _drawing;

	internal bool QaGone => _gone;

	internal bool QaHelps => _help != null;

	internal double QaBarSeen => _barSeen.Target;

	internal ShowTool QaTool => _tool;

	internal string QaInk => ShowInks.All[_ink].Name;

	internal ShowGround QaGround => _ground;

	internal double QaSpot => _spot.Target;

	internal Cursor? QaCursor => _stage.Cursor;

	internal Grid QaAll => _all;

	internal nint QaHandle => _h;

	internal bool QaLooks => _other?.IsEnabled == true;

	internal void QaElsewhere() => Elsewhere();

	internal void QaStarts(ShowAct act) => Starts(act, false);

	internal void QaBack() => Back();

	// Everything that is on its way arrives.
	internal void QaArrive()
	{
		_view.Arrive();
		_barSeen.Jump(_barSeen.Target);
		_noteSeen.Jump(_noteSeen.Target);
		_spot.Jump(_spot.Target);
		_note.Opacity = _noteSeen.Value;
		_stage.Spot(_mouse, _spotSize, _spot.Value);
		if (_bar != null)
		{
			BarPlaced();
		}
		UpdateLayout();
		Placed();
		UpdateLayout();
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Box { public int Left, Top, Right, Bottom; }

	[DllImport("user32.dll")] private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);

	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);

	[DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Box at);

	[DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int what, ref int value, int size);
}
