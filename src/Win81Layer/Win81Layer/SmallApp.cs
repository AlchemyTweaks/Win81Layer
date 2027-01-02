#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Win81Layer;

// The window of one of the launcher's small programs. Everything around the program itself is here and is the same for all of them:
// the frame, the title bar and its buttons as the chosen style has them, the glass, the size that is kept, the graphics card while the
// window stands there, a question or a word at the foot. The program puts its parts into Lead, Middle, Tools, Host and Foot in Fill,
// which is called again when the style or light and dark change: what it is working on has to live outside of Fill.
internal abstract class SmallApp : Window
{
	private static readonly List<SmallApp> Open_ = new List<SmallApp>();

	// ----- what the program uses

	internal FilesLook L { get; private set; } = null!;

	internal StyleKind Kind => L.Kind;

	internal bool Mac => L.Kind == StyleKind.Mac;

	// Where its parts go. Lead: tools at the left of the bar, Middle: what stands in its middle, Tools: at its right; Host: the page;
	// Foot: a line of small words below it (left out while it is empty).
	protected StackPanel Lead { get; private set; } = null!;

	protected StackPanel Tools { get; private set; } = null!;

	protected Grid Middle { get; private set; } = null!;

	protected Grid Host { get; private set; } = null!;

	protected DockPanel Foot { get; private set; } = null!;

	protected TextBlock Heading { get; private set; } = null!;

	// The program's parts, made anew for the look L.
	protected abstract void Fill();

	// A key, before anything in the window gets it. True: it was for the program.
	protected virtual bool Pressed(Key key, bool ctrl, bool shift, bool alt) => false;

	// Something would be lost: false keeps the window open (ask with Ask, and call Close again).
	protected virtual bool MayClose() => true;

	// The window has closed for good: stop timers and work.
	protected virtual void Over() { }

	internal bool IsOver { get; private set; }

	internal readonly string Id;

	private readonly bool? _glass;

	private readonly StyleKind? _kind;

	private readonly long _began;

	private nint _handle;

	private WindowButtons _keys = null!;

	private FrameworkElement? _side;

	private double _sideWidth;

	private (UIElement Inside, double Usual, double Least, double Most)? _sideWanted;

	protected readonly bool CanEnlarge;

	protected virtual bool CanShrink => true;

	// It shows something that moves without anybody touching it: it keeps the graphics card (RenderDevice).
	protected virtual bool MovesByItself => false;

	// id: short name for what it keeps and for the log; taken: the program of Windows whose button on the taskbar it shares.
	protected SmallApp(string id, string title, string taken, double width, double height, double leastWidth, double leastHeight, bool canEnlarge = true, StyleKind? kind = null, bool? glass = null, long began = 0)
	{
		(Id, _kind, _glass, CanEnlarge) = (id, kind, glass, canEnlarge);
		_began = began == 0 ? Stopwatch.GetTimestamp() : began;
		Title = title;
		WindowStyle = WindowStyle.None;
		ResizeMode = canEnlarge ? ResizeMode.CanResize : ResizeMode.CanMinimize;
		string[] size = (Kept("size") ?? "").Split('x');
		bool had = canEnlarge && size.Length == 2;
		Width = had && double.TryParse(size[0], out double wide) && double.IsFinite(wide) ? Math.Clamp(wide, leastWidth, 4000.0) : width;
		Height = had && double.TryParse(size[1], out double high) && double.IsFinite(high) ? Math.Clamp(high, leastHeight, 4000.0) : height;
		(MinWidth, MinHeight) = (leastWidth, leastHeight);
		UseLayoutRounding = true;
		FontSize = 13.0;
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
		Icon = AppArt.Of(id, 32);
		SourceInitialized += delegate
		{
			_handle = new WindowInteropHelper(this).Handle;
			RenderDevice.Follow(this, () => MovesByItself);
			Look.RoundWindow(_handle);
			WindowGlass.Moves(_handle);
			if (L.Glass)
			{
				WindowGlass.Put(_handle, L.Dark);
			}
			HwndSource? source = HwndSource.FromHwnd(_handle);
			source?.AddHook(PcSettingsWindow.FillsTheRoom);
			if (canEnlarge)
			{
				source?.AddHook(WindowEdges.Hook);
			}
			if (taken.Length > 0)   // (a question has no button on the taskbar)
			{
				OwnWindows.Put(_handle, taken, title);
			}
		};
		PreviewKeyDown += delegate(object _, KeyEventArgs e)
		{
			// (a word that is still being put together, in Japanese, Chinese or Korean: its Enter, Esc and arrows belong to the input method)
			if (e.Key == Key.ImeProcessed && (e.OriginalSource is System.Windows.Controls.Primitives.TextBoxBase || InEditor(e.OriginalSource)))
			{
				return;
			}
			Key key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
			ModifierKeys m = Keyboard.Modifiers;
			if (key == Key.Escape && _card is { IsVisible: true })
			{
				EndAsk();
				e.Handled = true;
			}
			else if (Pressed(key, m.HasFlag(ModifierKeys.Control), m.HasFlag(ModifierKeys.Shift), m.HasFlag(ModifierKeys.Alt)))
			{
				e.Handled = true;
			}
		};
		Closing += delegate(object? _, System.ComponentModel.CancelEventArgs e)
		{
			if (!e.Cancel && !MayClose())
			{
				e.Cancel = true;
			}
		};
		Closed += delegate
		{
			if (CanEnlarge && WindowState == WindowState.Normal && ActualWidth > 0.0)
			{
				Keep("size", ActualWidth.ToString("0") + "x" + ActualHeight.ToString("0"));
			}
			IsOver = true;
			_said?.Stop();
			ShellTheme.Changed -= Recolour;
			Open_.Remove(this);
			OwnWindows.Gone(_handle);
			Over();
			AfterWindow.Closed();
		};
		ContentRendered += delegate { Logger.Log($"Apps: {Id} open in {Stopwatch.GetElapsedTime(_began).TotalMilliseconds:0} ms"); };
		ShellTheme.Changed += Recolour;
		Open_.Add(this);
	}

	// The page of the notepad. (By itself, so that the other programs do not load its engine for a key.)
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
	private static bool InEditor(object on) => on is ICSharpCode.AvalonEdit.Editing.TextArea;

	// The last line of every program's constructor: the frame and Fill. (Not done by the constructor above, which runs before the
	// program's own fields are there.)
	protected void Dress()
	{
		L = new FilesLook(_kind ?? ShellStyle.Now, _glass ?? WindowGlass.On);
		FontFamily = L.Face.FontFamily;
		Foreground = L.Ink;
		Background = L.Glass ? Brushes.Transparent : L.Page;
		Resources["Hub.ScrollThumb"] = L.Pal.ScrollThumb;
		Resources["Hub.ScrollThumbHover"] = L.Pal.ScrollThumbHover;
		Resources["MenuAccent"] = L.Accent;
		Resources["Metro81.TextSelection"] = L.Accent;
		double caption = Kind switch { StyleKind.Mac => 52.0, StyleKind.Windows11 => 48.0, _ => 30.0 };
		WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = caption, ResizeBorderThickness = new Thickness(CanEnlarge ? 6.0 : 0.0), GlassFrameThickness = WindowGlass.Frame(L.Glass), CornerRadius = default, UseAeroCaptionButtons = false });
		if (_handle != 0)
		{
			WindowGlass.Put(_handle, L.Dark, L.Glass);
		}
		_ables.Clear();
		_marks.Clear();
		_sideWanted = null;
		Lead = Row();
		Tools = Row();
		(Middle, Host, Foot) = (new Grid(), new Grid(), new DockPanel { LastChildFill = true });
		Heading = Text(Title, Kind switch { StyleKind.Mac => 14.5, StyleKind.Windows11 => 13.0, StyleKind.Windows81 => 14.5, _ => 12.5 }, L.Ink, strong: Kind == StyleKind.Mac);
		Heading.IsHitTestVisible = false;
		_card = new Border { Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(16.0), Padding = new Thickness(Mac ? 20.0 : 16.0, 11.0, Mac ? 11.0 : 12.0, 11.0), MaxWidth = 640.0, Background = L.Pal.Card, BorderBrush = Mac && !L.Pal.HighContrast ? L.Rim : L.Pal.CardBorder, BorderThickness = new Thickness(1.0), CornerRadius = new CornerRadius(Mac ? 26.0 : Kind == StyleKind.Windows11 ? 8.0 : Kind == StyleKind.Windows7 ? 3.0 : 0.0) };
		Panel.SetZIndex(_card, 50);
		_keys = new WindowButtons(this, canMinimize: CanShrink, canEnlarge: CanEnlarge);
		_keys.Dress(Kind, L.Dark, L.Ink);
		Fill();
		Content = Frame();
		Marks();
	}

	private void Recolour(object? sender, EventArgs e) => Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
	{
		if (!IsOver)
		{
			Dress();
		}
	});

	// Another style, other colours, glass on or off: every open window of a small program follows.
	internal static void Restyle()
	{
		foreach (SmallApp w in Open_.ToArray())
		{
			w.Dress();
		}
	}

	// Made and laid out once without being shown, so that the first real opening is as quick as the next ones.
	internal static void Ready(SmallApp w)
	{
		long t0 = Stopwatch.GetTimestamp();
		try
		{
			FrameworkElement root = (FrameworkElement)w.Content;
			w.Content = null;
			foreach (object key in w.Resources.Keys)
			{
				root.Resources[key] = w.Resources[key];
			}
			Size size = new Size(w.Width, w.Height);
			root.Measure(size);
			root.Arrange(new Rect(size));
		}
		finally
		{
			w.Close();
			if (!w.IsOver)   // (a window that was never shown does not say that it is closed)
			{
				w.IsOver = true;
				ShellTheme.Changed -= w.Recolour;
				Open_.Remove(w);
				w.Over();
			}
		}
		Logger.Log($"Apps: {w.Id} made ready in {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms");
	}

	internal static IEnumerable<T> All<T>() where T : SmallApp => Open_.OfType<T>();

	protected string? Kept(string name) => AppsKept.Get(Id + "." + name);

	protected void Keep(string name, string? value) => AppsKept.Set(Id + "." + name, value);

	// In the middle of the screen the pointer is on, a little further for each one that is open already; then to the front.
	internal void Present(bool activate = true)
	{
		(System.Drawing.Rectangle s, double k) = UnderPointer;
		WindowStartupLocation = WindowStartupLocation.Manual;
		(Width, Height) = (Math.Min(Width, s.Width / k - 40.0), Math.Min(Height, s.Height / k - 40.0));
		int before = Open_.Count(w => w != this && w.Id == Id && w.IsVisible) % 6;
		Left = s.Left / k + Math.Round((s.Width / k - Width) / 2.0) + before * 26.0;
		Top = s.Top / k + Math.Round((s.Height / k - Height) / 2.0) + before * 26.0;
		ShowActivated = activate;
		ShowAt(this, k);
		OwnApps.Used(Id);
		if (activate)
		{
			Activate();
		}
	}

	internal static (System.Drawing.Rectangle Work, double Scale)? QaScreen;   // the tests: a screen that is made up

	// The screen the pointer is on, without the bars, and its scaling.
	internal static (System.Drawing.Rectangle Work, double Scale) UnderPointer
	{
		get
		{
			if (QaScreen is { } made)
			{
				return made;
			}
			System.Drawing.Rectangle s = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
			return (s, MonitorDpi.ScaleFor(s));
		}
	}

	// Shows a window whose Left and Top were counted with the scaling k. WPF takes the two for the first screen they fit into, and where the
	// screens have different scaling that can be another one than was meant. So the place is compared in pixels when the window has its
	// handle and is not seen yet, and once more when it stands (Windows gives it a new size on a screen of another scaling). Where all have
	// the same scaling it is right from the beginning, and nothing is done.
	internal static void ShowAt(Window w, double k)
	{
		int x = (int)Math.Round(w.Left * k), y = (int)Math.Round(w.Top * k);
		void Right()
		{
			nint h = new WindowInteropHelper(w).Handle;
			if (h != 0 && w.WindowState == WindowState.Normal && GetWindowRect(h, out Box at) && (Math.Abs(at.Left - x) > 1 || Math.Abs(at.Top - y) > 1))
			{
				SetWindowPos(h, 0, x, y, 0, 0, 0x0015);   // (its size, its place among the windows and the keyboard stay as they are)
			}
		}
		w.SourceInitialized += delegate { Right(); };
		w.Show();
		Right();
	}

	[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
	private struct Box { public int Left, Top, Right, Bottom; }

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint window, out Box at);

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

	internal void Front()
	{
		if (WindowState == WindowState.Minimized)
		{
			WindowState = WindowState.Normal;
		}
		Activate();
	}

	// ----- pieces

	protected TextBlock Text(string s, double size, Brush ink, bool strong = false) => new TextBlock { Text = s, FontFamily = L.Face.FontFamily, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, FontSize = size, Foreground = ink, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

	protected static StackPanel Row(params UIElement?[] parts)
	{
		StackPanel p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
		foreach (UIElement? e in parts)
		{
			if (e != null)
			{
				p.Children.Add(e);
			}
		}
		return p;
	}

	// Buttons that belong together: on a Mac in one capsule of glass, elsewhere side by side.
	protected UIElement Group(params UIElement[] parts)
	{
		StackPanel row = Row(parts);
		if (!Mac)
		{
			return row;
		}
		return new Border { Height = 32.0, CornerRadius = new CornerRadius(16.0), Background = L.Glassy, BorderBrush = L.Rim, BorderThickness = new Thickness(1.0), Padding = new Thickness(1.0), Margin = new Thickness(4.0, 0.0, 4.0, 0.0), VerticalAlignment = VerticalAlignment.Center, Child = row };
	}

	// A card or a pane on the page.
	protected Border Pane(UIElement? inside, Thickness margin, Brush? body = null) => new Border
	{
		Margin = margin,
		Background = body ?? (Mac ? L.Glassy : L.Pal.Card),
		BorderBrush = Mac ? L.Rim : L.Pal.CardBorder,
		BorderThickness = new Thickness(1.0),
		CornerRadius = new CornerRadius(Kind switch { StyleKind.Mac => 12.0, StyleKind.Windows11 => 7.0, StyleKind.Windows7 => 3.0, _ => 0.0 }),
		Child = inside
	};

	private readonly List<(FilesButton B, Func<bool> Can)> _ables = new List<(FilesButton, Func<bool>)>();

	private readonly List<(FilesButton B, Func<bool> On)> _marks = new List<(FilesButton, Func<bool>)>();

	// A button of the bar: a sign (a code point of Segoe Fluent Icons, 0: none), a word ("": none), its name for the hint and for
	// screen readers. can and on are asked again by Marks().
	protected FilesButton Act(int sign, string word, string name, Action act, Func<bool>? can = null, Func<bool>? on = null)
	{
		FilesButton b = new FilesButton(L, sign, word, name, act) { Margin = new Thickness(Mac ? 0.0 : 1.0, 0.0, Mac ? 0.0 : 1.0, 0.0), VerticalAlignment = VerticalAlignment.Center };
		if (can != null)
		{
			_ables.Add((b, can));
		}
		if (on != null)
		{
			_marks.Add((b, on));
		}
		return b;
	}

	// The same with a menu that hangs from it.
	protected FilesButton ActMenu(int sign, string word, string name, Func<ContextMenu> menu)
	{
		FilesButton b = null!;
		b = new FilesButton(L, sign, word, name, delegate { Below(menu(), b); }, menu: true) { Margin = new Thickness(Mac ? 0.0 : 1.0, 0.0, Mac ? 0.0 : 1.0, 0.0), VerticalAlignment = VerticalAlignment.Center };
		return b;
	}

	protected void Marks()
	{
		foreach ((FilesButton b, Func<bool> can) in _ables)
		{
			b.IsEnabled = can();
		}
		foreach ((FilesButton b, Func<bool> on) in _marks)
		{
			b.On = on();
		}
	}

	// A menu in the launcher's own style. Rows: TaskbarContextMenu.Leaf(text, act) or Leaf(text, sign, act), lines: TaskbarContextMenu.Sep().
	protected static ContextMenu Menu(params object[] rows)
	{
		ContextMenu m = new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"] };
		TaskbarContextMenu.ApplyTheme(m);
		foreach (object r in rows)
		{
			m.Items.Add(r);
		}
		return m;
	}

	private long _hung;

	private UIElement? _hungFrom;

	// A menu hangs from its button; a second click on the button closes it.
	protected void Below(ContextMenu m, UIElement under)
	{
		if (ReferenceEquals(_hungFrom, under) && Environment.TickCount64 - _hung < 250L)
		{
			_hungFrom = null;
			return;
		}
		m.PlacementTarget = under;
		m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
		m.VerticalOffset = 2.0;
		m.Closed += delegate { (_hung, _hungFrom) = (Environment.TickCount64, under); };
		MenuMotion.SetFrom(m, under as FilesButton);   // (the new design: it grows out of its button)
		m.IsOpen = true;
	}

	// A field to type in, with a lens and a grey word while it is empty.
	protected (Grid Field, TextBox Box) Field(string cue, double width, bool lens = true)
	{
		double high = Kind switch { StyleKind.Mac => 30.0, StyleKind.Windows11 => 32.0, _ => 25.0 };
		Grid field = new Grid { Width = width, Height = high, VerticalAlignment = VerticalAlignment.Center };
		field.Children.Add(new Border { Background = L.Field, BorderBrush = L.FieldEdge, BorderThickness = new Thickness(1.0), CornerRadius = new CornerRadius(Kind switch { StyleKind.Mac => high / 2.0, StyleKind.Windows11 => 5.0, StyleKind.Windows7 => 2.0, _ => 0.0 }) });
		double at = lens ? 30.0 : Mac ? 12.0 : 9.0;
		if (lens)
		{
			TextBlock sign = new TextBlock { Text = "\uE721", FontFamily = PcSettingsWindow.Glyphs, FontSize = 12.5, Foreground = L.Ink2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Mac ? 12.0 : 9.0, 0.0, 0.0, 0.0), IsHitTestVisible = false };
			field.Children.Add(sign);
		}
		TextBlock word = Text(cue, 13.0, L.Ink2);
		(word.Margin, word.IsHitTestVisible) = (new Thickness(at + 2.0, 0.0, 10.0, 1.0), false);
		TextBox box = new TextBox { Background = Brushes.Transparent, BorderThickness = default, Foreground = L.Ink, CaretBrush = L.Ink, SelectionBrush = L.Accent, MinHeight = 0.0, FontSize = 13.0, Padding = default, Margin = new Thickness(at, 0.0, 10.0, 1.0), VerticalContentAlignment = VerticalAlignment.Center };
		AutomationProperties.SetName(box, cue);
		box.TextChanged += delegate { word.Visibility = box.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible; };
		field.Children.Add(box);
		field.Children.Add(word);
		WindowChrome.SetIsHitTestVisibleInChrome(field, true);
		return (field, box);
	}

	// A pane at the left (a tree, a list) whose edge can be dragged; its width is kept. On a Mac it is a pane of glass of its own from
	// top to bottom. Called from Fill.
	protected void Side(UIElement inside, double width, double least = 140.0, double most = 520.0) => _sideWanted = (inside, width, least, most);

	// ----- a question, or a word that goes by itself

	private Border? _card;

	private bool _asks;   // it holds a question, not only a word

	private DispatcherTimer? _said;

	protected void Ask(string text, params (string Word, Action Act)[] answers)
	{
		_said?.Stop();
		DockPanel d = new DockPanel();
		List<FilesButton> all = new List<FilesButton>();
		foreach ((string word, Action act) in answers.Append(("Cancel", delegate { })))
		{
			FilesButton b = new FilesButton(L, 0, word, word, delegate
			{
				EndAsk();
				act();
			}) { Focusable = true, Margin = new Thickness(all.Count == 0 ? 16.0 : 4.0, 0.0, 0.0, 0.0), On = all.Count == 0 };
			all.Add(b);
		}
		for (int i = all.Count - 1; i >= 0; i--)
		{
			DockPanel.SetDock(all[i], Dock.Right);
			d.Children.Add(all[i]);
		}
		TextBlock t = Text(text, 13.0, L.Ink);
		(t.TextWrapping, t.TextTrimming) = (TextWrapping.Wrap, TextTrimming.None);
		d.Children.Add(t);
		_card!.Child = d;
		_card.Visibility = Visibility.Visible;
		_asks = true;
		all[0].Focus();
	}

	// What it asked about is not there any more: the question goes, and nothing is done.
	protected void DropAsk()
	{
		if (_asks && _card != null)
		{
			bool keys = _card.IsKeyboardFocusWithin;
			Gone(null, EventArgs.Empty);
			if (keys)
			{
				BackToWork();
			}
		}
	}

	protected void EndAsk()
	{
		_asks = false;
		if (_card != null)
		{
			_card.Child = null;
			_card.Visibility = Visibility.Collapsed;
		}
		_said?.Stop();
		BackToWork();
	}

	// After a question: where the keyboard goes again.
	protected virtual void BackToWork() { }

	// What this window is called on the command line of a process with administrator rights, and what it should show there.
	protected virtual (string Tool, string? Where)? AsAdmin => null;

	// Something has been begun here that the new window would not have: then this one stays.
	protected virtual bool HasWork => false;

	protected void Say(string text, double seconds = 4.0)
	{
		if (IsOver || _card == null)
		{
			return;
		}
		if (ToolRun.CanRise && AsAdmin is (string tool, var where) && (text.Contains(RegKeys.Why(RegKeys.Denied), StringComparison.OrdinalIgnoreCase) || text.Contains(PolLocal.Refused, StringComparison.Ordinal)))
		{
			Ask(text.TrimEnd() + " Open this window again as administrator?", ("As administrator", delegate
			{
				if (!ToolRun.Rise(tool, where))
				{
					return;
				}
				if (HasWork)
				{
					Say("This window stays open too: what you have begun is still here.");
					return;
				}
				Close();
			}));
			return;
		}
		TextBlock t = Text(text, 13.0, L.Ink);
		(t.TextWrapping, t.TextTrimming) = (TextWrapping.Wrap, TextTrimming.None);
		_card.Child = t;
		_card.Visibility = Visibility.Visible;
		_asks = false;
		_said ??= new DispatcherTimer(DispatcherPriority.Background);
		_said.Stop();
		_said.Interval = TimeSpan.FromSeconds(seconds);
		_said.Tick -= Gone;
		_said.Tick += Gone;
		_said.Start();
	}

	private void Gone(object? sender, EventArgs e)
	{
		_asks = false;
		_said?.Stop();
		if (_card != null)
		{
			_card.Child = null;
			_card.Visibility = Visibility.Collapsed;
		}
	}

	internal void QaSay(string text) => Say(text);

	internal string QaCard => _card is { IsVisible: true, Child: { } c } ? c is TextBlock t ? t.Text : (c as DockPanel)?.Children.OfType<TextBlock>().FirstOrDefault()?.Text ?? "" : "";

	internal void QaAnswer(string word) => (_card?.Child as DockPanel)?.Children.OfType<FilesButton>().First(b => AutomationProperties.GetName(b) == word).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

	// ----- the four frames

	private static T At<T>(T e, int row, int column = 0, int columns = 1, int rows = 1) where T : UIElement
	{
		Grid.SetRow(e, row);
		Grid.SetColumn(e, column);
		if (columns > 1)
		{
			Grid.SetColumnSpan(e, columns);
		}
		if (rows > 1)
		{
			Grid.SetRowSpan(e, rows);
		}
		return e;
	}

	private const double PaneEdge = 8.0;

	private ColumnDefinition? _sideColumn;

	private FilesWindow.Ground? _ground;

	private double SideNow => _side == null ? 0.0 : _sideWidth + (Mac ? PaneEdge : 0.0);

	private UIElement Frame()
	{
		bool mac = Mac, eleven = Kind == StyleKind.Windows11, left = _keys.AtLeft;
		Grid all = new Grid();
		_sideColumn = new ColumnDefinition { Width = new GridLength(0.0) };
		all.ColumnDefinitions.Add(_sideColumn);
		all.ColumnDefinitions.Add(new ColumnDefinition());
		bool tools = Lead.Children.Count + Tools.Children.Count + Middle.Children.Count > 0;
		double first = mac ? 52.0 : eleven ? 48.0 : 30.0, second = mac || eleven || !tools ? 0.0 : Kind == StyleKind.Windows81 ? 36.0 : 34.0;
		all.RowDefinitions.Add(new RowDefinition { Height = new GridLength(first) });
		all.RowDefinitions.Add(new RowDefinition { Height = new GridLength(second) });
		all.RowDefinitions.Add(new RowDefinition());
		all.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

		_side = null;
		if (_sideWanted is { } s)
		{
			_sideWidth = double.TryParse(Kept("side"), out double w) ? Math.Clamp(w, s.Least, s.Most) : s.Usual;
			Grid side = new Grid { ClipToBounds = true };
			Loose(s.Inside);
			if (mac)
			{
				Grid inside = new Grid();
				inside.RowDefinitions.Add(new RowDefinition { Height = new GridLength(left ? 42.0 : 8.0) });
				inside.RowDefinitions.Add(new RowDefinition());
				inside.Children.Add(At(s.Inside, 1));
				WindowChrome.SetIsHitTestVisibleInChrome(s.Inside, !left);
				side.Children.Add(Pane(inside, new Thickness(PaneEdge, PaneEdge, 0.0, PaneEdge), L.Side));
			}
			else
			{
				side.Children.Add(s.Inside);
				side.Children.Add(new Border { BorderBrush = L.Line, BorderThickness = new Thickness(0.0, 0.0, 1.0, 0.0), IsHitTestVisible = false });
			}
			side.Children.Add(new FilesWindow.Grip(this, Brushes.Transparent, mac ? L.Lifted : L.Ink2)
			{
				HorizontalAlignment = HorizontalAlignment.Right,
				Now = () => _sideWidth,
				To = (to, _) =>
				{
					_sideWidth = Math.Clamp(to, s.Least, Math.Min(s.Most, Math.Max(s.Least, ActualWidth - 260.0)));
					SideFits();
				},
				Kept = () => Keep("side", _sideWidth.ToString("0")),
				Twice = delegate
				{
					_sideWidth = s.Usual;
					Keep("side", null);
					SideFits();
				}
			});
			_side = side;
		}

		// what lies behind it all
		if (mac)
		{
			_ground = new FilesWindow.Ground(L.Page, () => SideNow, L.Glass ? WindowGlass.Light(L.Dark, 92.0) : null, L.Glass ? new Pen(L.Rim, 1.0) : null);
			all.Children.Add(At(_ground, 0, 0, 2, 4));
			StateChanged -= Ground;
			StateChanged += Ground;
		}
		else
		{
			_ground = null;
			Brush top = Kind switch
			{
				StyleKind.Windows11 => L.Glass ? L.Side : L.Bar,
				StyleKind.Windows81 => L.Bar,
				_ => L.Glass ? WindowGlass.Tint(L.Dark ? Color.FromRgb(0x24, 0x2C, 0x36) : Color.FromRgb(0xC4, 0xD8, 0xEE), L.Ink) : L.Strip
			};
			all.Children.Add(At(new Border { Background = top }, 0, 0, 2));
			if (second > 0.0)
			{
				all.Children.Add(At(new Border { Background = L.Bar, BorderBrush = Kind == StyleKind.Windows7 ? L.FieldEdge : L.Line, BorderThickness = new Thickness(0.0, Kind == StyleKind.Windows7 ? 1.0 : 0.0, 0.0, 1.0) }, 1, 0, 2));
			}
			all.Children.Add(At(new Border { Background = L.Page }, 2, 0, 2));
			all.Children.Add(At(new Border { Background = eleven || Kind == StyleKind.Windows7 ? L.Bar : L.Page }, 3, 0, 2));
		}

		// the bar: in one line with the title on a Mac and in Windows 11, below it in the other two
		Grid bar = new Grid();
		bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		bar.ColumnDefinitions.Add(new ColumnDefinition());
		bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		bar.Children.Add(Lead);
		bar.Children.Add(At(Middle, 0, 1));
		bar.Children.Add(At(Tools, 0, 2));
		if (mac || eleven)
		{
			double room = mac ? WindowButtons.MacRoom + 12.0 : CanEnlarge ? 142.0 : CanShrink ? 96.0 : 50.0;
			bar.Margin = mac ? new Thickness(left && _side == null ? room + 4.0 : 12.0, 0.0, left ? 10.0 : room, 0.0) : new Thickness(10.0, 0.0, room, 0.0);
			if (Middle.Children.Count == 0)
			{
				StackPanel name = Row();
				if (eleven)
				{
					name.Children.Add(new Image { Source = Icon, Width = 16.0, Height = 16.0, Margin = new Thickness(6.0, 0.0, 9.0, 0.0), IsHitTestVisible = false });
				}
				Heading.Margin = new Thickness(mac ? 8.0 : 0.0, 0.0, 8.0, 1.0);
				bar.Children.Add(eleven ? At(Dock_(name, Heading), 0, 1) : At(Heading, 0, 1));
			}
			all.Children.Add(mac ? At(bar, 0, 1) : At(bar, 0, 0, 2));
		}
		else
		{
			Grid title = new Grid();
			Image picture = new Image { Source = Icon, Width = 16.0, Height = 16.0, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8.0, 0.0, 0.0, 0.0), IsHitTestVisible = false };
			bool eight = Kind == StyleKind.Windows81;
			Heading.HorizontalAlignment = eight ? HorizontalAlignment.Center : HorizontalAlignment.Left;
			Heading.Margin = eight ? new Thickness(118.0, 0.0, 118.0, 1.0) : new Thickness(30.0, 0.0, 120.0, 1.0);
			title.Children.Add(picture);
			title.Children.Add(Heading);
			all.Children.Add(At(title, 0, 0, 2));
			if (second > 0.0)
			{
				bar.Margin = new Thickness(6.0, 0.0, 6.0, 0.0);
				all.Children.Add(At(bar, 1, 0, 2));
			}
		}

		all.Children.Add(At(Host, 2, 1));
		if (Foot.Children.Count > 0)
		{
			Foot.Height = Kind switch { StyleKind.Mac => 32.0, StyleKind.Windows11 => 30.0, _ => 24.0 };
			Foot.Margin = new Thickness(mac ? 14.0 : 12.0, 0.0, mac ? 14.0 : 12.0, mac ? 2.0 : 0.0);
			all.Children.Add(At(Foot, 3, 1));
		}
		all.Children.Add(At(_card!, 2, 1));
		if (_side != null)
		{
			all.Children.Add(mac ? At(_side, 0, 0, 1, 4) : At(_side, 2, 0, 1, 2));
			SideFits();
		}
		if (mac)
		{
			double edge = left && _side != null ? 20.0 : 16.0;   // in the pane, or on the line of the tools
			_keys.Stand(edge, edge);
		}
		all.Children.Add(At(_keys, 0, 0, 2));
		return all;

		static FrameworkElement Dock_(FrameworkElement picture, FrameworkElement name)
		{
			DockPanel d = new DockPanel();
			d.Children.Add(picture);
			d.Children.Add(name);
			return d;
		}
	}

	// (a program may keep a part of its own and give the same one again)
	protected static void Loose(UIElement e)
	{
		switch ((e as FrameworkElement)?.Parent)
		{
		case Panel p: p.Children.Remove(e); break;
		case Decorator d: d.Child = null; break;
		case ContentControl c: c.Content = null; break;
		}
	}

	private void Ground(object? sender, EventArgs e) => _ground?.InvalidateVisual();

	private void SideFits()
	{
		if (_sideColumn != null)
		{
			_sideColumn.Width = new GridLength(SideNow);
			_ground?.InvalidateVisual();
		}
	}
}
