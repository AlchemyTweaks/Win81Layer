#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// --appstest <folder> pace [light] [windows11] [names of surfaces]: how evenly each surface comes, turns round and goes. Each one
// stands on the main screen, where it is really drawn at the rate of that screen, but Windows keeps it from being seen (cloaked:
// nothing of it shows, the mouse does not meet it and it never takes the keyboard). A round is: open, close it while it opens,
// open it while it closes, and then close it. What is counted is the time between two pictures while something moves, and what
// a picture costs this program. A busy PC makes every number worse: only two builds measured in turns can be compared.
internal static class PaceDiagnostics
{
	internal sealed record Surface(string Name, Window Of, Action Open, Action Close, int Timed = 0);   // (Timed: moved by clocks of WPF for so many ms, and not by our springs)

	private const int Rounds = 5;

	internal static void Run(AppsDiagnostics.Test t)
	{
		App.ApplyProcessRenderMode(new AppSettings { ProcessSoftwareRender = true });
		bool dark = !t.More.Contains("light");
		Dress(t.More.Contains("windows11") ? ShellProfileIds.Windows11 : ShellProfileIds.MacOS, dark);
		System.Windows.Forms.Screen screen = System.Windows.Forms.Screen.PrimaryScreen!;
		int hz = Rate(screen.DeviceName);
		t.Note($"screen {screen.Bounds.Width}x{screen.Bounds.Height} at {hz} Hz, {(dark ? "dark" : "light")}, motion {Motion.Mode}, {Rounds} rounds, drawn by the processor={RenderOptions.ProcessRenderMode == RenderMode.SoftwareOnly}");
		t.Note($"{"surface",-14}{"a second",9}{"middle",8}{"95 %",8}{"99 %",8}{"longest",9}{">10 ms",8}{"pictures",10}{"first",8}   own work for a picture: window + drawing, desktop (ms)");
		List<string> table = new List<string> { "surface\thz\tpersecond\tmiddle\tp95\tp99\tlongest\tover10\tpictures\tfirst\twindow\tdrawing\tdesktop" };
		string[] known = { "actioncenter", "clock", "volume", "network", "start", "level", "mode", "switcher", "menu", "search" };
		try
		{
			foreach (string name in known.Where(n => !t.More.Intersect(known).Any() || t.More.Contains(n)))
			{
				try
				{
					Measure(t, Make(t, name, screen.Bounds), hz, table);
				}
				catch (Exception ex)
				{
					t.Check(name, false, ex.ToString());
				}
			}
		}
		finally
		{
			GlassBack.QaScreen = null;
		}
		File.WriteAllLines(Path.Combine(t.Out, "pace.tsv"), table);
	}

	// The shell of this test: a style with the settings it comes with, over a desktop that is none.
	internal static void Dress(string profile, bool dark, Action<AppSettings>? more = null)
	{
		AppSettings s = new AppSettings { ShellLook = Look.PremiumId, MotionMode = "Fast", AppCards = true };
		s = ShellProfileManager.BuildDefaultsForTest(profile, s).ApplyTo(s);
		s.MotionMode = "Fast";
		more?.Invoke(s);
		SettingsStore.DiagnosticsOverride = s;
		Motion.Mode = MotionMode.Fast;
		ShellTheme.ForceForTest(dark);
		ShellTheme.SyncRest();
		DarkRest.Sync();
		BitmapSource behind = Desk();
		GlassBack.QaScreen = r => new CroppedBitmap(behind, new Int32Rect(0, 0, Math.Min(r.Width, 1920), Math.Min(r.Height, 1080)));
		GlassBack.Reload();
		MenuMotion.Hook();
	}

	internal static void Measure(AppsDiagnostics.Test t, Surface s, int hz, List<string> table)
	{
		List<double> gaps = new List<double>();
		List<double> first = new List<double>();
		long last = 0L, asked = Stopwatch.GetTimestamp();
		bool was = false, fresh = false;
		TimeSpan picture = TimeSpan.MinValue;
		bool Moves() => s.Timed > 0 ? Stopwatch.GetElapsedTime(asked).TotalMilliseconds < s.Timed : Frames.QaMoving > 0;
		void Seen(object? _, EventArgs e)
		{
			TimeSpan now = ((RenderingEventArgs)e).RenderingTime;
			if (now == picture)
			{
				return;
			}
			picture = now;
			long at = Stopwatch.GetTimestamp();
			bool moves = Moves();
			if (moves && was && last != 0L)
			{
				gaps.Add(Stopwatch.GetElapsedTime(last, at).TotalMilliseconds);
			}
			if (fresh)
			{
				first.Add(Stopwatch.GetElapsedTime(asked, at).TotalMilliseconds);
				fresh = false;
			}
			(was, last) = (moves, at);
		}
		void Ask(Action what)
		{
			asked = Stopwatch.GetTimestamp();
			fresh = true;
			what();
		}
		// once without counting: everything is made and the letters are there
		s.Open();
		t.Rest(450);
		s.Close();
		t.Rest(450);
		CompositionTarget.Rendering += Seen;
		Dictionary<int, double> before = Threads();
		double desktop = Desktop();
		int shown = 0;
		for (int i = 0; i < Rounds; i++)
		{
			Ask(s.Open);
			t.Rest(70);
			Ask(s.Close);
			t.Rest(45);
			Ask(s.Open);
			t.Until(() => !Moves(), 1500);
			shown += s.Of.IsVisible ? 1 : 0;
			t.Rest(60);
			Ask(s.Close);
			t.Until(() => !Moves(), 1500);
			t.Rest(90);
		}
		desktop = Desktop() - desktop;
		Dictionary<int, double> after = Threads();
		CompositionTarget.Rendering -= Seen;
		s.Of.Close();
		t.Rest(60);
		double[] g = gaps.OrderBy(x => x).ToArray();
		t.Check(s.Name + " moved", g.Length > 12 && g.Sum() > 275.0 && shown == Rounds, $"{g.Length} pictures in {g.Sum():0} ms, there {shown} of {Rounds} times");   // (by the time: with the screens off Windows draws 57 pictures a second, not 144)
		if (g.Length == 0)
		{
			return;
		}
		int me = GetCurrentThreadId();
		double P(double part) => g[Math.Min(g.Length - 1, (int)(g.Length * part))];
		var used = after.Select(a => (a.Key, Ms: a.Value - before.GetValueOrDefault(a.Key))).ToArray();
		double window = used.FirstOrDefault(a => a.Key == me).Ms / g.Length, drawing = used.Where(a => a.Key != me).Select(a => a.Ms).DefaultIfEmpty().Max() / g.Length;
		double rate = g.Length / g.Sum() * 1000.0, one = first.Count > 0 ? first.OrderBy(x => x).ElementAt(first.Count / 2) : 0.0;
		t.Note($"{s.Name,-14}{rate,9:0.0}{P(0.5),8:0.0}{P(0.95),8:0.0}{P(0.99),8:0.0}{g[^1],9:0.0}{g.Count(x => x > 10.0),8}{g.Length,10}{one,8:0.0}   {window:0.00} + {drawing:0.00}, {desktop / g.Length:0.00}");
		table.Add(FormattableString.Invariant($"{s.Name}\t{hz}\t{rate:0.0}\t{P(0.5):0.00}\t{P(0.95):0.00}\t{P(0.99):0.00}\t{g[^1]:0.00}\t{g.Count(x => x > 10.0)}\t{g.Length}\t{one:0.0}\t{window:0.000}\t{drawing:0.000}\t{desktop / g.Length:0.000}"));
	}

	// ----- the surfaces, each with the movement it has in the shell itself

	internal static Surface Make(AppsDiagnostics.Test t, string name, System.Drawing.Rectangle screen)
	{
		List<SwitchPanel.App> apps = new[] { "explorer.exe", "System32\\notepad.exe", "System32\\mspaint.exe", "System32\\cmd.exe", "regedit.exe", "System32\\charmap.exe" }.Select((e, i) =>
		{
			SwitchPanel.App a = new SwitchPanel.App { Name = Path.GetFileNameWithoutExtension(e), Icon = AppInventory.LoadIcon(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), e)) };
			a.Windows.Add((i + 1, "Window"));
			return a;
		}).ToList();
		switch (name)
		{
			case "actioncenter":
			{
				(Window w, Action open, Action close) = ActionCenter.QaPace(w => Hide(w), new System.Drawing.Rectangle(screen.Right - 386, screen.Bottom - 640, 376, 560));
				return new Surface(name, w, open, close);
			}
			case "search":
			{
				QuickSearchWindow w = new QuickSearchWindow();
				Hide(w);
				(int x, int y) = w.QaHome(screen);
				return new Surface(name, w, () =>
				{
					w.QaEnter(x, y, new Point(screen.Left + screen.Width / 2 + 300, screen.Bottom - 40));
					w.Show();
				}, () => w.Leave());
			}
			case "level":
			{
				LevelCard c = new LevelCard();
				Hide(c);
				return new Surface(name, c, () => c.ShowVolume(62, false), c.QaLeave);
			}
			case "mode":
			{
				(Window w, Action open, Action close) = ModeCard.QaPace(new WorkModes.Word('\uEC32', "Take a break", "5 min, back at 10:30", End: true, Skip: true));
				Hide(w);
				return new Surface(name, w, open, close);
			}
			case "switcher":
			{
				(Window w, Action open, Action close) = SwitchPanel.QaPace(apps);
				Hide(w);
				return new Surface(name, w, open, close);
			}
			case "start":
			{
				List<AppEntry> all = Enumerable.Range(0, 24).Select(i => new AppEntry { Name = "Program " + i, LaunchPath = @"C:\none\" + i + ".exe", Icon = apps[i % apps.Count].Icon, TileBrush = Brushes.Transparent }).ToList();
				Win7StartMenu m = new Win7StartMenu(() => all, delegate { });
				Hide(m);
				m.QaPaceReady(screen.Left + screen.Width / 2 - 320, screen.Bottom - 800);
				return new Surface(name, m, m.QaPaceOpen, () => m.Dismiss("pace"), Timed: MacTokens.NewNow ? 0 : 230);
			}
			case "menu":
			{
				ContextMenu menu = new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"], Placement = System.Windows.Controls.Primitives.PlacementMode.AbsolutePoint, HorizontalOffset = screen.Right - 400, VerticalOffset = screen.Bottom - 500, StaysOpen = true };
				TaskbarContextMenu.ApplyTheme(menu);
				foreach (string line in new[] { "Open", "Open in new tab", "Copy", "Paste", "Rename", "Delete", "Properties", "Show more options" })
				{
					menu.Items.Add(TaskbarContextMenu.Leaf(line, delegate { }));
				}
				Window on = Stage(new Border { Width = 10.0, Height = 10.0 }, screen, 10.0, 10.0);
				on.Show();
				menu.Opened += delegate
				{
					// (told before its window has drawn anything)
					if (PresentationSource.FromVisual(menu) is HwndSource of)
					{
						Cloak(of.Handle);
					}
				};
				return new Surface(name, on, () => menu.IsOpen = true, () => menu.IsOpen = false);
			}
			default:
			{
				TaskbarWindow bar = new TaskbarWindow(ShellStyle.Mac ? BarRole.Menu : BarRole.Whole) { Left = -4000.0, Top = -4000.0, Width = 1920.0, Height = 40.0 };
				bar.Show();
				(FrameworkElement root, Action open, Action<Action> close) = bar.QaPace(name);
				Window w = Stage(root, screen, 376.0, 560.0);
				w.Resources = bar.Resources;
				w.Closed += delegate { bar.Close(); };
				return new Surface(name, w, () => { w.Show(); open(); }, () => close(w.Hide));
			}
		}
	}

	// A window without a body at the lower right of the main screen, for what usually hangs from a bar.
	internal static Window Stage(FrameworkElement root, System.Drawing.Rectangle screen, double width, double height)
	{
		Window w = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = Brushes.Transparent, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = screen.Right - width - 40.0, Top = screen.Bottom - height - 80.0, SizeToContent = SizeToContent.WidthAndHeight, Content = root };
		Hide(w);
		return w;
	}

	internal static void Hide(Window w)
	{
		w.ShowActivated = false;
		nint h = new WindowInteropHelper(w).EnsureHandle();
		SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000);   // (never the window that is used)
		Cloak(h);
	}

	internal static void Place(nint window, int x, int y) => SetWindowPos(window, 0, x, y, 0, 0, 0x0015);   // (size, order and activity stay)

	[DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);

	internal static void Cloak(nint window)
	{
		int on = 1;
		if (FilesDiagnostics.DwmSetWindowAttribute(window, 13, ref on, sizeof(int)) != 0)
		{
			throw new InvalidOperationException("Windows would show it: nothing is measured");
		}
	}

	private static BitmapSource Desk()
	{
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext d = v.RenderOpen())
		{
			d.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x2E, 0x5E, 0x9E), Color.FromRgb(0xF2, 0xB4, 0x7C), 70.0), null, new Rect(0.0, 0.0, 1920.0, 1080.0));
			for (int i = 0; i < 40; i++)
			{
				d.DrawRectangle(i % 3 == 0 ? Brushes.WhiteSmoke : Brushes.DimGray, null, new Rect(i * 53 % 900, i * 27.0, 260.0, 12.0));
			}
		}
		RenderTargetBitmap r = new RenderTargetBitmap(1920, 1080, 96.0, 96.0, PixelFormats.Pbgra32);
		r.Render(v);
		r.Freeze();
		return r;
	}

	private static double Desktop() => Process.GetProcessesByName("dwm").Sum(p => p.TotalProcessorTime.TotalMilliseconds);

	private static Dictionary<int, double> Threads()
	{
		using Process p = Process.GetCurrentProcess();
		Dictionary<int, double> all = new Dictionary<int, double>();
		foreach (ProcessThread t in p.Threads)
		{
			try { all[t.Id] = t.TotalProcessorTime.TotalMilliseconds; } catch (Exception) { }
		}
		return all;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct Mode
	{
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string Device;
		internal short Spec, Driver, Size, Extra;
		internal int Fields, X, Y, Turn, Fixed;
		internal short Color, Duplex, YRes, TrueType, Collate;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string Form;
		internal short LogPixels;
		internal int Bits, Wide, High, Flags, Hz, Icm, Intent, Media, Dither, R1, R2, PanWide, PanHigh;
	}

	internal static int Rate(string screen)
	{
		Mode m = new Mode { Size = (short)Marshal.SizeOf<Mode>() };
		return EnumDisplaySettings(screen, -1, ref m) ? m.Hz : 0;
	}

	[DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettings(string device, int which, ref Mode mode);

	[DllImport("kernel32.dll")] private static extern int GetCurrentThreadId();

	[DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint w, int what);

	[DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint w, int what, int value);
}

public sealed partial class ActionCenter
{
	// The panel as it is in the shell, with the readings of a test, and its own way to come and to go.
	internal static (Window Of, Action Open, Action Close) QaPace(Action<Window> hide, System.Drawing.Rectangle at)
	{
		ActionCenter p = new ActionCenter { ShowActivated = false, Topmost = false, _qaRendering = true };
		p.ApplyMetroTheme();
		p.ShowOutputs(null);
		double high = p.LayoutPanel(PanelWidthDip, double.PositiveInfinity);
		(p.Width, p.Height, p.Left, p.Top) = (PanelWidthDip, high, at.Left, at.Bottom - high);
		hide(p);
		return (p, () =>
		{
			p._dismissing = false;
			p._animationGeneration++;
			if (!p.IsVisible)
			{
				(p._frame as RimBorder)?.TakeGlass(at);
				p.Show();
			}
			p.Grow();
		}, () => p.DismissMetroPanel("pace"));
	}
}

public sealed partial class Win7StartMenu
{
	internal void QaPaceReady(double left, double top)
	{
		QaLook("main");
		_qaMotionOff = false;
		(Left, Top) = (left, top);
		HardHide(cleanFrame: false);
	}

	// (the glass of its place first, as the shell does it: without it the body would be one colour, and cheaper than it is)
	internal void QaPaceOpen()
	{
		if (!IsVisible)
		{
			RimBorder.QaNoneOpen();
			((RimBorder)_glassOuter).TakeGlass(new System.Drawing.Rectangle((int)Band, (int)Band, (int)_layout.Gw, (int)_layout.Gh));
		}
		ShowMenu("qa");
	}
}

public partial class TaskbarWindow
{
	// One of the panels beside the clock, out of its popup so that a test can put it into a window nobody sees.
	internal (FrameworkElement Root, Action Open, Action<Action> Close) QaPace(string name)
	{
		QaShot.Take = delegate { };
		try
		{
			switch (name)
			{
				case "clock": QaRenderClockCalendar("", new DateTime(2026, 8, 31, 17, 17, 6)); break;
				case "volume": QaRenderSoundFlyout("", probes: false); break;
				default: QaRenderNetworkFlyout("", new NetState81(NetKind.Wifi, "HomeNetwork", 5, Internet: true), new NetInfo.LocalNet("Wi-Fi", "192.168.1.9", "192.168.1.1", "1.1.1.1", "Adapter", "866 Mbps"), "203.0.113.42", 376.0, 444.0); break;
			}
		}
		finally
		{
			QaShot.Take = null;
		}
		(System.Windows.Controls.Primitives.Popup popup, FrameworkElement content, TranslateTransform slide) = name switch { "clock" => (ClockPopup, (FrameworkElement)ClockContent, ClockFlyoutSlide), "volume" => (VolumePopup, VolumeContent, VolumeFlyoutSlide), _ => (NetPopup, NetworkFlyoutRoot, NetworkFlyoutSlide) };
		FrameworkElement root = (FrameworkElement)popup.Child;
		popup.Child = null;
		root.DataContext = _tray;
		bool gone = true;
		return (root, () =>
		{
			if (gone)
			{
				FlyoutPrepare(content, slide);
			}
			gone = false;
			root.UpdateLayout();
			FlyoutEnter(content, slide, () => true, null);
		}, done => FlyoutExit(content, slide, () =>
		{
			gone = true;
			done();
		}));
	}
}
