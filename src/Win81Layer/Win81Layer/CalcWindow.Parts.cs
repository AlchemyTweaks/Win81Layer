#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// What the calculator is made of: the switch of its modes, its menus, its keys, and the movement when one mode goes and another comes.
internal sealed partial class CalcWindow
{
	private CalcPaint _paint = null!;

	private CalcDesk _desk = null!;

	private CalcSwitch _switch = null!;

	private UIElement _tools = null!;

	private FilesButton _pastButton = null!, _leave = null!;

	private CalcSaid? _copied;

	private readonly Dictionary<string, CalcKey> _keys = new Dictionary<string, CalcKey>();

	private readonly List<CalcKey> _needMemory = new List<CalcKey>();

	private static readonly (string Word, int Sign, string Name)[] Modes = { ("Basic", 0xE8EF, "Basic (Alt+1)"), ("Scientific", 0xF196, "Scientific (Alt+2)"), ("Programmer", 0xE943, "Programmer (Alt+3)"), ("Convert", 0xE8AB, "Convert units (Alt+4)") };

	protected override void Fill()
	{
		KeepSize();
		if (_desk != null)
		{
			if (_mode == CalcMode.Programmer)
			{
				_wordWas = (_box.Text, _done, _value);
			}
			else if (_mode != CalcMode.Convert)
			{
				_calcWas = (_box.Text, _done, _now);
			}
		}
		_paint = new CalcPaint(L);
		_switch = new CalcSwitch(_paint, "Mode", Modes, (int)_mode, i => Go((CalcMode)i)) { Others = ModeMenu, Hang = Below, HorizontalAlignment = HorizontalAlignment.Left };
		_pastButton = Act(0xE81C, "", "History (Ctrl+H)", () => ShowPast(!Remembers), on: () => Remembers);
		_leave = Act(0xE73F, "", "Leave full screen (F11)", Full);
		_leave.SignSize = 14.0;
		FilesButton more = null!;
		more = Act(0xE712, "", "More", () => Below(More(), more));   // (without the small arrow: there is no room to give away)
		_tools = Group(_pastButton, more, _leave);
		_desk = new CalcDesk(_paint) { Planner = Plan, Planned = Planned, Light = Mac && L.Glass ? WindowGlass.Light(L.Dark, 110.0) : null };
		PutBar();
		Parts();
		Host.Children.Add(_desk);
		if (IsVisible)
		{
			Fits();   // (another style has other measures)
		}
	}

	// What the bar leaves out in a very small window: under Windows 11 the button of the history (it is in the menu too), under
	// Windows 8.1 the room that is kept free at the left of the name.
	private void Narrow(double wide)
	{
		if (_pastButton == null)
		{
			return;
		}
		_pastButton.Visibility = Kind == StyleKind.Windows11 && wide < 292.0 && !_full.On ? Visibility.Collapsed : Visibility.Visible;
		if (Kind == StyleKind.Windows81)
		{
			Heading.Margin = wide < 310.0 ? new Thickness(30.0, 0.0, 102.0, 1.0) : new Thickness(118.0, 0.0, 118.0, 1.0);
		}
	}

	protected override void OnRenderSizeChanged(SizeChangedInfo e)
	{
		base.OnRenderSizeChanged(e);
		Narrow(e.NewSize.Width);
	}

	private CalcPlan Plan(Size size, double dpi) => CalcPlan.Make(new CalcPlan.Wish(_mode, Kind, size.Width, size.Height, dpi, Remembers, _full.On, _bits));

	// The switch and the buttons stand in the window's bar, and in full screen in one of their own.
	private Grid? _bar;

	private void PutBar()
	{
		Loose(_switch);
		Loose(_tools);
		if (_bar != null)
		{
			_desk.Take(_bar);
			_bar = null;
		}
		_leave.Visibility = _full.On ? Visibility.Visible : Visibility.Collapsed;
		Narrow(IsVisible ? ActualWidth : Width);
		// (in full screen nothing of it moves the window, and its edges do not resize it)
		System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_desk, _full.On);
		_switch.Margin = _full.On ? default : new Thickness(0.0, 0.0, 4.0, 0.0);
		if (_full.On)
		{
			_switch.HorizontalAlignment = HorizontalAlignment.Center;
			_bar = new Grid { Children = { _switch, _tools } };
			((FrameworkElement)_tools).HorizontalAlignment = HorizontalAlignment.Right;
			_desk.Light = Mac && L.Glass ? WindowGlass.Light(L.Dark, 110.0) : null;
			_desk.Put(_bar, p => p.Bar);
		}
		else
		{
			_switch.HorizontalAlignment = HorizontalAlignment.Left;
			((FrameworkElement)_tools).HorizontalAlignment = HorizontalAlignment.Stretch;
			_desk.Light = null;
			Middle.Children.Add(_switch);
			Tools.Children.Add(_tools);
		}
	}

	// The parts of the mode that is on.
	private void Parts()
	{
		_desk.Empty();
		_keys.Clear();
		_needMemory.Clear();
		_coming.Clear();
		_copied?.Stop();
		(_figure, _copied, _forms, _bitsAt, _from, _to, _history, _kinds, _ratio) = (null, null, null, null, null, null, null, null, null);
		if (_bar != null)
		{
			_desk.Put(_bar, p => p.Bar);
		}
		switch (_mode)
		{
		case CalcMode.Programmer:
			Line(_wordWas.Text);
			WordParts();
			Forward(WordKeys(), p => p.Left);
			Forward(new CalcPad(4, WordDigits()), p => p.Right);
			break;
		case CalcMode.Convert:
			UnitParts();
			Forward(new CalcPad(4, Digits()), p => p.Right);
			break;
		default:
			Line(_calcWas.Text);
			CalcPad memory = new CalcPad(4, MemoryKeys());
			Forward(memory, p => p.Memory);
			if (_mode == CalcMode.Science)
			{
				Forward(new CalcPad(4, ScienceKeys()), p => p.Left);
			}
			Forward(new CalcPad(4, Digits()), p => p.Right);
			if (_mode == CalcMode.Science)
			{
				SecondNow();
			}
			break;
		}
		PutPast();
		if (_mode == CalcMode.Convert)
		{
			Across();
		}
		else
		{
			// (a result that stood there stands there again as it was)
			if (_mode == CalcMode.Programmer && _wordWas is { Done: true, Value: { } word })
			{
				StaysWord(word);
			}
			else if (_mode != CalcMode.Programmer && _calcWas is { Done: true, Value: { } n })
			{
				(_now, _done) = (n, true);
				_figure!.Show(n.Text(Culture, groups: true), words: false, done: true);
				Fewer();
			}
			else
			{
				Changed();
			}
			_box.CaretIndex = _box.Text.Length;
		}
		_pastButton.Shows(_mode == CalcMode.Convert ? 0xEA37 : 0xE81C, "");
		_pastButton.Named(_mode == CalcMode.Convert ? "In all units (Ctrl+H)" : "History (Ctrl+H)");
		Marks();
	}

	private readonly List<UIElement> _coming = new List<UIElement>();

	private void Forward(UIElement e, Func<CalcPlan, Rect> at)
	{
		_desk.Put(e, at);
		_coming.Add(e);
	}

	// The plan is made: sizes that are no places.
	private void Planned(CalcPlan p)
	{
		foreach (UIElement e in _desk.Children)
		{
			if (e is CalcPad pad)
			{
				if (pad.Children.Count > 0 && ((CalcKey)pad.Children[0]).Part == CalcPart.Quiet)
				{
					pad.Cells(p.KeyW, Math.Max(20.0, p.MemoryH), p.Gap);
				}
				else
				{
					pad.Cells(p.KeyW, p.KeyH, p.Gap);
				}
			}
		}
		if (!p.Typed.IsEmpty)
		{
			double size = Math.Round(Math.Clamp(p.Typed.Height * 0.57, 13.0, 23.0));
			if (_box.FontSize != size)
			{
				_box.FontSize = size;
			}
		}
		if (_bitsAt != null)
		{
			_bitsAt.Rows = p.BitRows;
		}
		if (_ratio != null)
		{
			double size = Math.Round(Math.Clamp(p.Ratio.Height * 0.58, 12.0, 17.0));
			if (_ratio.FontSize != size)
			{
				_ratio.FontSize = size;
			}
		}
		if (_forms != null)
		{
			foreach (CalcForm f in _forms.Children)
			{
				f.Height = f.Base == 2 ? Math.Max(0.0, p.Forms.Height - 3.0 * p.FormH) : p.FormH;
				f.TwoLines = f.Base == 2 && p.TwoLines;
			}
		}
	}

	// ----- the display

	private TextBox Field(string name, string had)
	{
		TextBox box = new TextBox
		{
			Text = had,
			Background = Brushes.Transparent,
			BorderThickness = default,
			Foreground = L.Ink2,
			CaretBrush = L.Ink,
			SelectionBrush = L.Accent,
			FontSize = 16.0,
			MinHeight = 0.0,
			Padding = default,
			TextAlignment = TextAlignment.Right,
			VerticalContentAlignment = VerticalAlignment.Center,
			ContextMenu = null,
			MaxLength = 2000,
			IsUndoEnabled = true
		};
		AutomationProperties.SetName(box, name);
		box.PreviewTextInput += delegate(object _, TextCompositionEventArgs e)
		{
			e.Handled = true;
			foreach (char c in e.Text)
			{
				Typed(c);
			}
		};
		box.TextChanged += delegate { Changed(); };
		// (a click into the finished line is there to put it right, as the arrow keys do. One that only brings the window to the front or
		// the other field of the converter into use is not: this comes before the keyboard goes there.)
		box.PreviewMouseLeftButtonDown += delegate
		{
			if (QaHolds ?? box.IsKeyboardFocused)
			{
				_done = false;
			}
		};
		box.ContextMenuOpening += delegate(object _, ContextMenuEventArgs e) { e.Handled = true; };
		DataObject.AddPastingHandler(box, delegate(object _, DataObjectPastingEventArgs e)
		{
			e.CancelCommand();
			Paste(e.SourceDataObject.GetData(DataFormats.UnicodeText) as string);
		});
		box.MouseRightButtonUp += MenuHere;
		return box;
	}

	private void MenuHere(object _, MouseButtonEventArgs e)
	{
		e.Handled = true;
		DisplayMenu().IsOpen = true;
	}

	// What is typed, and the number below it.
	private void Line(string had)
	{
		_own = true;
		_box = Field("What to work out", had);
		_own = false;
		_box.RenderTransform = _riseBy;
		_figure = new CalcFigure(_paint) { ToolTip = "Copy (Ctrl+C)", Cursor = Cursors.Hand };
		ToolTipService.SetInitialShowDelay(_figure, 1200);
		_figure.MouseLeftButtonUp += delegate
		{
			CopyResult();
			BackToWork();
		};
		_figure.MouseRightButtonUp += MenuHere;
		_copied = new CalcSaid(_paint, _box, "Copied");
		_desk.Put(_box, p => p.Typed);
		_desk.Put(_copied, p => p.Typed);
		_desk.Put(_figure, p => p.Figure);
		_coming.Add(_figure);
	}

	// The typed line goes up to its place when the result comes.
	private readonly TranslateTransform _riseBy = new TranslateTransform();

	private readonly Spring _rise = new Spring(0.0, 0.30, 0.82, 0.1);

	private void Rise()
	{
		if (!Motion.Enabled || !IsVisible)
		{
			return;
		}
		_rise.Jump(Math.Round(_box.ActualHeight * 0.46));
		_rise.Go(0.0, MacSprings.Of27.Move);
		_riseBy.Y = _rise.Value;
		Frames.Run(Rises);
	}

	private bool Rises(double dt)
	{
		bool more = _rise.Step(dt) && IsVisible;
		if (!more)
		{
			_rise.Jump(0.0);
		}
		_riseBy.Y = _rise.Value;
		return more;
	}

	// ----- one mode goes, another comes from its side

	private readonly Spring _come = new Spring(0.0, 0.26, 1.0, 0.004);

	private readonly TranslateTransform _comeBy = new TranslateTransform();

	private int _comeWay = 1;

	private void Come(int way)
	{
		if (!Motion.Enabled || !IsVisible)
		{
			return;
		}
		if (MacTokens.NewNow && !_come.Resting && !Motion.Still)
		{
			// (the last one is still coming: this one goes on from where that is, and as fast, also when it comes from the other side)
			(_come.Value, _come.Speed) = (_come.Value * _comeWay * way, _come.Speed * _comeWay * way);
		}
		else
		{
			_come.Jump(1.0);
		}
		_comeWay = way;
		_come.Go(0.0, MacSprings.Of27.Move);
		if (Motion.Still)
		{
			_come.Fade(0.0, MacSprings.Of27.FadeIn);
		}
		foreach (UIElement e in _coming)
		{
			e.RenderTransform = _comeBy;
		}
		Comes(0.0);
		Frames.Run(Comes);
	}

	private bool Comes(double dt)
	{
		bool more = _come.Step(dt) && IsVisible;
		if (!more && dt > 0.0)
		{
			_come.Jump(0.0);
		}
		_comeBy.X = Motion.Still ? 0.0 : Math.Round(_come.Value * 26.0 * _comeWay);
		foreach (UIElement e in _coming)
		{
			e.Opacity = 1.0 - 0.85 * Math.Abs(_come.Value);
		}
		return more;
	}

	internal double QaCome => Motion.Still ? 0.0 : _come.Value * 26.0 * _comeWay;

	internal double QaSeen => _figure!.Opacity;

	internal bool QaRests => _come.Resting && _rise.Resting && _figure is not { QaMoves: true } && !_switch.QaMoves;

	// ----- keys

	private CalcKey Key(CalcPart part, string word, string name, Action act, CalcMark mark = CalcMark.None, bool sign = false, string? id = null)
	{
		CalcKey k = new CalcKey(_paint, part, word, name, delegate
		{
			act();
			BackToWork();
		}, mark, sign);
		_keys[id ?? word] = k;
		return k;
	}

	private CalcKey Write(CalcPart part, string word, string? name = null, string? gives = null, CalcMark mark = CalcMark.None, string? id = null)
	{
		CalcKey k = null!;
		k = Key(part, word, name ?? word, () => Insert(k.Gives), mark, id: id);
		k.Gives = gives ?? word;
		return k;
	}

	private CalcKey Function(string word, string name) => Write(CalcPart.Science, word, name, name + "(");

	private CalcKey Number(string digit) => Write(CalcPart.Digit, digit);

	private CalcKey Divided => Write(CalcPart.Sign, "\u00F7", "Divided by (/)", mark: CalcMark.Over);

	private CalcKey Times => Write(CalcPart.Sign, "\u00D7", "Times (*)", mark: CalcMark.Times);

	private CalcKey Minus => Write(CalcPart.Sign, "\u2212", "Minus (-)", mark: CalcMark.Minus);

	private CalcKey Plus => Write(CalcPart.Sign, "+", "Plus (+)", mark: CalcMark.Plus);

	private CalcKey EqualKey => Key(CalcPart.Equal, "=", "Result (Enter)", () => Equal(), CalcMark.Equals);

	private CalcKey BackKey => Key(CalcPart.Digit, "\uE750", "Delete the last one (Backspace)", Back, sign: true);

	private CalcKey ClearKey => Key(CalcPart.Act, "AC", "Clear (Esc)", Clear);

	private CalcKey BracketKey => Key(CalcPart.Act, "( )", "Brackets", Brackets);

	private CalcKey[] Digits() => new[]
	{
		ClearKey, BracketKey, Write(CalcPart.Act, "%", "Percent (%)"), Divided,
		Number("7"), Number("8"), Number("9"), Times,
		Number("4"), Number("5"), Number("6"), Minus,
		Number("1"), Number("2"), Number("3"), Plus,
		Number("0"), Write(CalcPart.Digit, Point, "Decimal sign (. or ,)"), BackKey, EqualKey
	};

	private CalcKey[] ScienceKeys() => new[]
	{
		Key(CalcPart.Science, "2nd", "The other functions of these keys", Second), Key(CalcPart.Science, _reader.Degrees ? "Deg" : "Rad", "Degrees or radians", Angle, id: "angle"), Write(CalcPart.Science, "\u03C0", "Pi (type pi)", "\u03C0"), Write(CalcPart.Science, "e", "Euler's number"),
		Function("sin", "sin"), Function("cos", "cos"), Function("tan", "tan"), Write(CalcPart.Science, "x!", "Factorial (!)", "!"),
		Function("ln", "ln"), Function("log", "log"), Function("log\u2082", "log\u2082"), Write(CalcPart.Science, "Ans", "The last answer", "ans"),
		Write(CalcPart.Science, "x\u00B2", "Squared", "\u00B2"), Write(CalcPart.Science, "x\u02B8", "To the power of (^)", "^"), Write(CalcPart.Science, "\u221A", "Square root"), Write(CalcPart.Science, "\u00B3\u221A", "Cube root", "\u221B", id: "\u221B"),
		Write(CalcPart.Science, "1/x", "One divided by it", "\u207B\u00B9"), Write(CalcPart.Science, "10\u02E3", "Ten to the power of", "10^"), Write(CalcPart.Science, "e\u02E3", "e to the power of", "e^"), Write(CalcPart.Science, "mod", "Rest of a division", " mod ")
	};

	private CalcKey[] MemoryKeys()
	{
		List<CalcKey> all = new List<CalcKey>();
		foreach ((string word, string name, Action act) in new (string, string, Action)[] { ("MC", "Clear the memory (Ctrl+L)", () => Memory(null)), ("MR", "Put the memory in (Ctrl+R)", Recall), ("M+", "Add to the memory (Ctrl+P)", () => Memory(1)), ("M\u2212", "Take from the memory (Ctrl+Q)", () => Memory(-1)) })
		{
			CalcKey k = Key(CalcPart.Quiet, word, name, act);
			all.Add(k);
			if (word is "MC" or "MR")
			{
				_needMemory.Add(k);
			}
		}
		return all.ToArray();
	}

	// ----- menus

	private static MenuItem Keyed(MenuItem i, string keys, bool can = true)
	{
		(i.InputGestureText, i.IsEnabled) = (keys, can);
		return i;
	}

	private ContextMenu ModeMenu() => Menu(Modes.Select((m, i) => (object)Keyed(TaskbarContextMenu.Choice(m.Word, (int)_mode == i, () => Go((CalcMode)i)), "Alt+" + (i + 1))).ToArray());

	private ContextMenu More()
	{
		List<object> rows = new List<object>
		{
			Keyed(TaskbarContextMenu.Check(_mode == CalcMode.Convert ? "In all units" : "History", Remembers, ShowPast), "Ctrl+H"),
			Keyed(TaskbarContextMenu.Check("Always on top", OnTop, StayOnTop), "Ctrl+T"),
			Keyed(TaskbarContextMenu.Leaf(_full.On ? "Leave full screen" : "Full screen", _full.On ? 0xE73F : 0xE740, Full), "F11")
		};
		if (_mode == CalcMode.Programmer)
		{
			rows.Add(TaskbarContextMenu.Check("Copy with 0x or 0b in front", Fronted, on => Keep("front", on ? "1" : null)));
		}
		rows.Add(TaskbarContextMenu.Sep());
		rows.Add(Keyed(TaskbarContextMenu.Leaf("Copy the result", 0xE8C8, CopyResult), "Ctrl+C", Result != null));
		rows.Add(Keyed(TaskbarContextMenu.Leaf("Paste", 0xE77F, PasteNow), "Ctrl+V"));
		if (_mode != CalcMode.Convert)
		{
			rows.Add(TaskbarContextMenu.Sep());
			rows.Add(Keyed(TaskbarContextMenu.Leaf("Clear the history", 0xE74D, ClearPast), "", Shown.Any()));
		}
		return Menu(rows.ToArray());
	}

	private ContextMenu DisplayMenu() => Menu(
		Keyed(TaskbarContextMenu.Leaf("Copy the result", CopyResult), "Ctrl+C", Result != null),
		Keyed(TaskbarContextMenu.Leaf("Copy what was typed", () => Copy(_box.Text)), "", _box.Text.Length > 0),
		Keyed(TaskbarContextMenu.Leaf("Paste", PasteNow), "Ctrl+V"),
		TaskbarContextMenu.Sep(),
		Keyed(TaskbarContextMenu.Leaf("Clear", Clear), "Esc", _box.Text.Length > 0));
}
