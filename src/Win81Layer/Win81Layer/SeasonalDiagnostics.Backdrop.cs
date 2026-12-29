#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Win81Layer;

// --activitytest <dir> backdrop <0-4>: what Windows' own glass looks like behind a window of ours, and what it costs
internal static partial class SeasonalDiagnostics
{
	private static int RunBackdrop(string outDir, int kind)
	{
		Notes n = new Notes(Path.Combine(outDir, "backdrop.txt"));
		SettingsStore.DiagnosticsOverride = SettingsStore.Load();
		App.ApplyProcessRenderMode(new AppSettings { ProcessSoftwareRender = true });
		Rect work = SystemParameters.WorkArea;
		if (kind >= 5)
		{
			return OnGlass(outDir, kind, work, n, Wait);
		}
		Grid g = new Grid();
		g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200.0) });
		g.ColumnDefinitions.Add(new ColumnDefinition());
		Border side = new Border { Background = new SolidColorBrush(Color.FromArgb(0x50, 0x14, 0x12, 0x11)), Child = new TextBlock { Text = "Side bar\nBackdrop " + kind, Foreground = Brushes.White, Margin = new Thickness(16.0), FontSize = 14.0 } };
		Border page = new Border { Background = new SolidColorBrush(Color.FromRgb(0x14, 0x12, 0x11)), Child = new TextBlock { Text = "Page", Foreground = Brushes.White, Margin = new Thickness(16.0), FontSize = 14.0 } };
		Grid.SetColumn(page, 1);
		g.Children.Add(side);
		g.Children.Add(page);
		Window w = new Window { Width = 420.0, Height = 260.0, Left = work.Right - 440.0, Top = work.Bottom - 280.0, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Background = Brushes.Transparent, Content = g };
		WindowChrome.SetWindowChrome(w, new WindowChrome { CaptionHeight = 0.0, GlassFrameThickness = new Thickness(-1.0), ResizeBorderThickness = default, UseAeroCaptionButtons = false });
		w.SourceInitialized += delegate
		{
			nint h = new WindowInteropHelper(w).Handle;
			HwndSource.FromHwnd(h)!.CompositionTarget.BackgroundColor = Colors.Transparent;
			Look.RoundWindow(h);
			int dark = 1, back = kind;
			n.Say($"dark {DwmSet(h, 20, ref dark, 4)}, backdrop {DwmSet(h, 38, ref back, 4)}");
		};
		double Dwm() => Process.GetProcessesByName("dwm").Sum(p => { try { return p.TotalProcessorTime.TotalMilliseconds; } catch { return 0.0; } });
		double before = Dwm();
		Wait(2000);
		double rest = Dwm() - before;
		w.Show();
		SendMessageW(new WindowInteropHelper(w).Handle, 0x86, 1, -1);   // (drawn as the one in front, without being it)
		Wait(700);
		before = Dwm();
		Wait(2000);
		n.Say($"dwm {rest / 2.0:0} ms/s without it, {(Dwm() - before) / 2.0:0} ms/s with it, active {w.IsActive}");
		using (System.Drawing.Bitmap b = new System.Drawing.Bitmap(440, 280))
		{
			using (System.Drawing.Graphics gr = System.Drawing.Graphics.FromImage(b))
			{
				gr.CopyFromScreen((int)w.Left - 10, (int)w.Top - 10, 0, 0, b.Size);
			}
			b.Save(Path.Combine(outDir, "backdrop.png"));
		}
		w.Close();
		return 0;

		static void Wait(int ms)
		{   // (the window goes on drawing meanwhile)
			DispatcherFrame f = new DispatcherFrame();
			DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
			t.Tick += delegate { t.Stop(); f.Continue = false; };
			t.Start();
			Dispatcher.PushFrame(f);
		}
	}

	// 5 dark, 6 light: our own windows with the live glass, at the bottom right without the focus, and a menu's shadow. How bright
	// the glass is at its brightest and whether the soft text can be read on it is measured from the screen.
	private static int OnGlass(string outDir, int kind, Rect work, Notes n, Action<int> wait)
	{
		WindowGlass.Qa = PanelShadow.Qa = true;
		ShellTheme.ForceForTest(kind == 5);
		PcSettingsWindow settings = new PcSettingsWindow(null!);
		Window[] all = { new ActivityWindow("Programs"), new AboutWindow(), settings };
		bool ok = true;
		Window behind = new Window { Width = 860.0, Height = 600.0, Left = work.Right - 870.0, Top = work.Bottom - 610.0, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true };
		behind.Background = kind == 5 ? Brushes.White : Brushes.Black;
		behind.Show();
		foreach (Window w in all)
		{
			w.WindowStartupLocation = WindowStartupLocation.Manual;
			w.ShowActivated = false;
			w.ShowInTaskbar = false;
			w.Topmost = true;
			if (w is not AboutWindow)
			{
				(w.Width, w.Height) = (820.0, 560.0);
			}
			if (w == settings)
			{
				settings.OpenCategory("sound");
			}
			(w.Left, w.Top) = (work.Right - 850.0, work.Bottom - 590.0);
			w.Show();
			nint handle = new WindowInteropHelper(w).Handle;
			WindowGlass.LooksActive(handle);
			foreach ((Brush b, string name) in new[] { (behind.Background, "worst"), (Stripes(), "stripes") })
			{
				behind.Background = b;
				WindowGlass.LooksActive(new WindowInteropHelper(w).Handle);
				wait(700);
				int x = (int)w.Left, y = (int)w.Top, wide = (int)w.ActualWidth, high = (int)w.ActualHeight;
				using System.Drawing.Bitmap shot = new System.Drawing.Bitmap(wide + 20, high + 20);
				using (System.Drawing.Graphics gr = System.Drawing.Graphics.FromImage(shot))
				{
					gr.CopyFromScreen(x - 10, y - 10, 0, 0, shot.Size);
				}
				string file = $"{(kind == 5 ? "dark" : "light")} {w.GetType().Name} {name}";
				shot.Save(Path.Combine(outDir, file + ".png"));
				if (name == "worst")
				{
					System.Drawing.Color c = shot.GetPixel(10 + 4, 10 + high / 2);   // (nothing is written there in any of them)
					HubPalette pal = HubPalette.Compute();
					Color text = ((SolidColorBrush)(w == settings ? pal.RailInk : pal.Ink2)).Color;
					double back = GlassBack.Light(c.R, c.G, c.B), ink = GlassBack.Light(text.R, text.G, text.B);
					double read = (Math.Max(back, ink) + 0.05) / (Math.Min(back, ink) + 0.05);
					ok &= read >= 4.5;
					n.Say($"{file}: glass {c.R},{c.G},{c.B}, soft text {read:0.0}:1{(read >= 4.5 ? "" : "  FAIL")}");
				}
			}
			w.Close();
			behind.Background = kind == 5 ? Brushes.White : Brushes.Black;
		}
		// a menu's panel over a white and a striped window
		RimBorder panel = new RimBorder { Width = 260.0, Height = 330.0, CornerRadius = Look.MenuRadius, BorderThickness = new Thickness(1.0), BorderBrush = Look.Rim, Background = HubPalette.Compute().Card, Child = new TextBlock { Text = "Open\nCut\nCopy", Margin = new Thickness(18.0), FontSize = 14.0, LineHeight = 30.0, Foreground = HubPalette.Compute().Ink } };
		System.Windows.Controls.Primitives.Popup pop = new System.Windows.Controls.Primitives.Popup { Child = panel, AllowsTransparency = true, Placement = System.Windows.Controls.Primitives.PlacementMode.AbsolutePoint, HorizontalOffset = work.Right - 600.0, VerticalOffset = work.Bottom - 470.0 };
		foreach ((Brush b, string name) in new[] { (Brushes.White, "white"), (Stripes(), "stripes") })
		{
			behind.Background = b;
			wait(200);
			string asked = "";
			GlassBack.QaScreen = r => { asked += $" {r.X},{r.Y} {r.Width}x{r.Height}"; return Copy(r); };
			panel.Glass = true;
			pop.IsOpen = true;
			wait(400);
			using System.Drawing.Bitmap shot = new System.Drawing.Bitmap(400, 460);
			using (System.Drawing.Graphics gr = System.Drawing.Graphics.FromImage(shot))
			{
				gr.CopyFromScreen((int)work.Right - 670, (int)work.Bottom - 520, 0, 0, shot.Size);
			}
			shot.Save(Path.Combine(outDir, $"{(kind == 5 ? "dark" : "light")} menu {name}.png"));
			pop.IsOpen = false;
			wait(200);
			n.Say($"menu over {name}: glass {GlassBack.LastMs:0.0} ms, shadow drawn in {PanelShadow.LastMs:0.0} ms, gone with its panel {PanelShadow.QaUp == 0}; asked for{asked}; wanted {work.Right - 600.0:0},{work.Bottom - 470.0:0}; shadow {PanelShadow.QaAt}");
			ok &= PanelShadow.QaUp == 0;
		}
		// the shell's own menu, opened as everywhere
		MenuMotion.Hook();   // (with their entrance, as in the shell)
		foreach (bool under in new[] { false, true })
		{
			string asked = "";
			GlassBack.QaScreen = r => { asked += $" {r.X},{r.Y} {r.Width}x{r.Height}"; return Copy(r); };
			ContextMenu menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.AbsolutePoint, HorizontalOffset = work.Right - 600.0, VerticalOffset = work.Bottom - 470.0 };
			MenuItem more = new MenuItem { Header = "New" };
			foreach (string t in new[] { "Folder", "Shortcut", "Text Document" })
			{
				more.Items.Add(new MenuItem { Header = t });
			}
			foreach (object o in new object[] { new MenuItem { Header = "View" }, new MenuItem { Header = "Sort by" }, new Separator(), more, new MenuItem { Header = "Personalise" } })
			{
				menu.Items.Add(o);
			}
			menu.IsOpen = true;
			wait(350);
			if (under)
			{
				more.IsSubmenuOpen = true;
				wait(150);
				more.IsSubmenuOpen = false;   // and at once again
				more.IsSubmenuOpen = true;
			}
			wait(450);
			bool open = more.IsSubmenuOpen;   // (the mouse may lie over the menu and choose a row by itself)
			using System.Drawing.Bitmap shot = new System.Drawing.Bitmap(560, 400);
			using (System.Drawing.Graphics gr = System.Drawing.Graphics.FromImage(shot))
			{
				gr.CopyFromScreen((int)work.Right - 670, (int)work.Bottom - 520, 0, 0, shot.Size);
			}
			shot.Save(Path.Combine(outDir, $"{(kind == 5 ? "dark" : "light")} real menu{(under ? " and one under it" : "")}.png"));
			int up = PanelShadow.QaUp;
			menu.IsOpen = false;
			wait(250);
			n.Say($"real menu{(under ? " with one under it" : "")}: asked for{asked}; {(open ? "with its submenu" : "alone")}, shadows {up}, left {PanelShadow.QaUp}");
			ok &= up == (open ? 2 : 1) && PanelShadow.QaUp == 0;
		}
		GlassBack.QaScreen = null;
		behind.Close();
		n.Say(ok ? "PASS" : "FAIL");
		return ok ? 0 : 1;

		static System.Windows.Media.Imaging.BitmapSource Copy(System.Drawing.Rectangle r)
		{
			using System.Drawing.Bitmap b = new System.Drawing.Bitmap(r.Width, r.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
			using (System.Drawing.Graphics gr = System.Drawing.Graphics.FromImage(b))
			{
				gr.CopyFromScreen(r.X, r.Y, 0, 0, b.Size);
			}
			System.Drawing.Imaging.BitmapData d = b.LockBits(new System.Drawing.Rectangle(0, 0, r.Width, r.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, b.PixelFormat);
			try
			{
				return System.Windows.Media.Imaging.BitmapSource.Create(r.Width, r.Height, 96.0, 96.0, PixelFormats.Bgr32, null, d.Scan0, d.Stride * r.Height, d.Stride);
			}
			finally
			{
				b.UnlockBits(d);
			}
		}

		static Brush Stripes()
		{
			LinearGradientBrush g = new LinearGradientBrush { EndPoint = new Point(1.0, 0.6) };
			Color[] c = { Color.FromRgb(0xF2, 0x8A, 0x3C), Color.FromRgb(0x2B, 0x6C, 0xD4), Color.FromRgb(0xF7, 0xF3, 0xEC), Color.FromRgb(0x1D, 0x1A, 0x18), Color.FromRgb(0x3F, 0xA3, 0x5A) };
			for (int i = 0; i < c.Length; i++)
			{
				g.GradientStops.Add(new GradientStop(c[i], i / 5.0));
				g.GradientStops.Add(new GradientStop(c[i], (i + 1) / 5.0));
			}
			return g;
		}
	}

	[DllImport("user32.dll")]
	private static extern nint SendMessageW(nint hwnd, uint message, nint w, nint l);

	[DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
	private static extern int DwmSet(nint hwnd, int attribute, ref int value, int size);
}
