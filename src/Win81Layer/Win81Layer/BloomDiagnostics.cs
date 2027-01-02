#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// --findtest movement <folder>: how panels and menus come and go, and what a picture of it costs.
internal static class BloomDiagnostics
{
	internal static int Run(string outDir)
	{
		List<string> report = new List<string>();
		int bad = 0;
		void Check(string name, bool ok, string detail)
		{
			report.Add($"{(ok ? "PASS" : "FAIL")} {name}  {detail}");
			bad += ok ? 0 : 1;
		}
		static void Rest(int ms)
		{
			DispatcherFrame f = new DispatcherFrame();
			DispatcherTimer t = new DispatcherTimer(TimeSpan.FromMilliseconds(ms), DispatcherPriority.Background, delegate { f.Continue = false; }, Dispatcher.CurrentDispatcher);
			t.Start();
			Dispatcher.PushFrame(f);
			t.Stop();
		}
		StackPanel rows = new StackPanel { Margin = new Thickness(14.0) };
		for (int i = 0; i < 14; i++)
		{
			rows.Children.Add(new TextBlock { Text = "A line of the panel, number " + i, Foreground = Brushes.White, FontSize = 14.0, Margin = new Thickness(6.0) });
		}
		RimBorder panel = new RimBorder { Width = 376.0, Height = 450.0, CornerRadius = Look.PanelRadius, Background = new SolidColorBrush(Color.FromArgb(0xB0, 0x1D, 0x19, 0x16)), Child = rows, BorderThickness = new Thickness(1.0), BorderBrush = Look.Rim };
		Window w = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowActivated = false, ShowInTaskbar = false, Left = -5000.0, Top = -5000.0, SizeToContent = SizeToContent.WidthAndHeight, Content = panel };
		w.Show();
		Rest(300);
		panel.SetGlass(FindDiagnostics.Behind(new System.Drawing.Rectangle(-4000, -4000, 376, 450)), default);
		Check("move-on", Bloom.On, $"{Motion.Mode}");
		Process me = Process.GetCurrentProcess();
		foreach (bool pictures in new[] { true, false, true, false })
		{
			Bloom.Pictures = pictures;
			int shown = 0;
			double longest = 0.0;
			Stopwatch clock = Stopwatch.StartNew();
			TimeSpan last = default;
			void Seen(object? o, EventArgs e)
			{
				TimeSpan now = ((RenderingEventArgs)e).RenderingTime;
				if (now != last)
				{
					longest = shown > 1 ? Math.Max(longest, (now - last).TotalMilliseconds) : longest;
					last = now;
					shown++;
				}
			}
			Rest(200);
			me.Refresh();
			double cpu = me.TotalProcessorTime.TotalMilliseconds;
			clock.Restart();
			CompositionTarget.Rendering += Seen;
			for (int i = 0; i < 6; i++)
			{
				Bloom.Rest(panel);
				Bloom.Open(panel, new Point(300.0, 470.0), 0.86);
				Rest(400);
				bool gone = false;
				Bloom.Close(panel, () => gone = true, 0.92);
				Rest(200);
				if (!gone)
				{
					Check("move-gone", false, "still there after 200 ms");
				}
			}
			CompositionTarget.Rendering -= Seen;
			double took = clock.Elapsed.TotalMilliseconds;
			me.Refresh();
			cpu = me.TotalProcessorTime.TotalMilliseconds - cpu;
			Check(pictures ? "move-cost-picture" : "move-cost-drawn", cpu / 12.0 < 120.0, $"{cpu / 12.0:0.0} ms of processor for one movement, {shown} pictures in {took:0} ms, longest wait {longest:0.0} ms");
		}
		Bloom.Pictures = true;
		// the way it goes, picture by picture
		Bloom.QaStill = true;
		Bloom.Rest(panel);
		Bloom.Open(panel, new Point(300.0, 470.0), 0.86);
		List<string> way = new List<string>();
		double most = 0.0, t = 0.0, half = 0.0, full = 0.0;
		for (int i = 0; i < 90; i++)
		{
			(double k, double see) = Bloom.QaStep(panel, 1.0 / 144.0);
			t += 1000.0 / 144.0;
			most = Math.Max(most, k);
			half = half == 0.0 && see > 0.5 ? t : half;
			full = full == 0.0 && k > 0.995 ? t : full;
			if (i % 6 == 0 && i < 48)
			{
				way.Add($"{t:0}:{k:0.000}/{see:0.00}");
			}
		}
		Check("move-way", most < 1.01 && half < (MacTokens.NewNow ? 80.0 : 45.0) && full < 260.0 && panel.CacheMode == null, $"half seen {half:0} ms, full size {full:0} ms, at most {most:0.0000}; {string.Join(" ", way)}");
		// closed while it opens: it turns round, nothing jumps
		Bloom.Rest(panel);
		Bloom.Open(panel, new Point(300.0, 470.0), 0.86);
		for (int i = 0; i < 6; i++)
		{
			Bloom.QaStep(panel, 1.0 / 144.0);
		}
		double before = panel.Opacity;
		bool done = false;
		Bloom.Close(panel, () => done = true);
		(double _, double after) = Bloom.QaStep(panel, 1.0 / 144.0);
		Bloom.Open(panel, new Point(300.0, 470.0), 0.86);
		(double _, double back) = Bloom.QaStep(panel, 1.0 / 144.0);
		for (int i = 0; i < 90; i++)
		{
			Bloom.QaStep(panel, 1.0 / 144.0);
		}
		Check("move-turns", Math.Abs(before - after) < 0.3 && Math.Abs(after - back) < 0.3 && !done && panel.Opacity == 1.0, $"{before:0.00} -> {after:0.00} -> {back:0.00}, told it was gone: {done}");
		Bloom.QaStill = false;
		w.Close();
		// a real menu: fades when it is let go, and is gone at once when a line was chosen
		System.Windows.Forms.Screen screen = System.Windows.Forms.Screen.AllScreens.Last();
		foreach (bool chosen in new[] { false, true })
		{
			ContextMenu menu = new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"], Placement = System.Windows.Controls.Primitives.PlacementMode.AbsolutePoint, HorizontalOffset = screen.Bounds.Right - 200, VerticalOffset = screen.Bounds.Bottom - 120, StaysOpen = true };
			TaskbarContextMenu.ApplyTheme(menu);
			menu.Items.Add(new MenuItem { Header = "A test of menus" });
			menu.IsOpen = true;
			Rest(330);
			nint h = (PresentationSource.FromVisual(menu) as System.Windows.Interop.HwndSource)?.Handle ?? 0;
			bool up = h != 0 && IsWindowVisible(h), whole = menu.Opacity == 1.0;
			Stopwatch gone = Stopwatch.StartNew();
			double told = -1.0;
			menu.Closed += delegate { told = gone.Elapsed.TotalMilliseconds; };
			if (chosen)
			{
				Bloom.AtOnce(menu);
			}
			menu.IsOpen = false;
			bool still = IsWindowVisible(h);
			while (IsWindowVisible(h) && gone.ElapsedMilliseconds < 1000)
			{
				Rest(5);
			}
			double ms = gone.Elapsed.TotalMilliseconds;
			Check(chosen ? "menu-chosen" : "menu-fades", up && whole && (chosen ? !still : still && ms is > 100.0 and < 320.0), $"open {up}, whole {whole}, seen after closing {still}, gone after {ms:0} ms, told after {told:0} ms");
			Rest(60);
			if (!chosen)
			{
				// asked for again while it still fades: the menus of the desktop are kept and shown again
				menu.IsOpen = true;
				Rest(200);
				menu.IsOpen = false;
				Rest(40);
				menu.IsOpen = true;
				Rest(330);
				nint again = (PresentationSource.FromVisual(menu) as System.Windows.Interop.HwndSource)?.Handle ?? 0;
				FrameworkElement top = menu;
				while (VisualTreeHelper.GetParent(top) is FrameworkElement up2)
				{
					top = up2;
				}
				Check("menu-again", again != 0 && IsWindowVisible(again) && menu.IsOpen && menu.Opacity == 1.0 && top.Opacity == 1.0 && menu.IsHitTestVisible, $"seen {IsWindowVisible(again)}, menu {menu.Opacity:0.00}, its window {top.Opacity:0.00}");
				menu.IsOpen = false;
				Rest(250);
			}
		}
		Windows(outDir, screen, Rest, Check);
		File.WriteAllLines(Path.Combine(outDir, "movement.txt"), report);
		return bad;
	}

	// What the screen shows while one of our windows opens and closes (Windows moves it).
	private static void Windows(string outDir, System.Windows.Forms.Screen screen, Action<int> rest, Action<string, bool, string> check)
	{
		WindowGlass.Qa = true;
		AboutWindow w = new AboutWindow { WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, Topmost = true };
		w.Left = screen.Bounds.Right - 420.0;
		w.Top = screen.Bounds.Bottom - 640.0;
		System.Drawing.Rectangle at = new System.Drawing.Rectangle(screen.Bounds.Right - 450, screen.Bounds.Bottom - 670, 440, 620);
		(List<(double, System.Drawing.Bitmap)> film, Action stop) Film()
		{
			List<(double, System.Drawing.Bitmap)> film = new List<(double, System.Drawing.Bitmap)>();
			bool on = true;
			Stopwatch t = Stopwatch.StartNew();
			System.Threading.Thread eye = new System.Threading.Thread(() =>
			{
				while (on && film.Count < 60)
				{
					System.Drawing.Bitmap b = new System.Drawing.Bitmap(at.Width, at.Height);
					double ms = t.Elapsed.TotalMilliseconds;
					using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(b))
					{
						g.CopyFromScreen(at.Location, default, at.Size);
					}
					film.Add((ms, b));
					System.Threading.Thread.Sleep(8);
				}
			});
			eye.Start();
			return (film, () => { on = false; eye.Join(); });
		}
		void Save(List<(double Ms, System.Drawing.Bitmap Picture)> film, string name)
		{
			int n = Math.Min(8, film.Count);
			using System.Drawing.Bitmap all = new System.Drawing.Bitmap(at.Width / 2 * n, at.Height / 2 + 20);
			using System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(all);
			for (int i = 0; i < n; i++)
			{
				(double ms, System.Drawing.Bitmap b) = film[i * (film.Count - 1) / Math.Max(1, n - 1)];
				g.DrawImage(b, at.Width / 2 * i, 20, at.Width / 2, at.Height / 2);
				g.DrawString($"{ms:0} ms", System.Drawing.SystemFonts.DefaultFont, System.Drawing.Brushes.White, at.Width / 2 * i, 2);
			}
			all.Save(Path.Combine(outDir, name + ".png"));
			film.ForEach(f => f.Picture.Dispose());
		}
		(var open, Action stop) = Film();
		w.Show();
		rest(420);
		stop();
		Save(open, "window-opens");
		rest(300);
		using (System.Drawing.Bitmap still = new System.Drawing.Bitmap(at.Width, at.Height))
		{
			using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(still))
			{
				g.CopyFromScreen(at.Location, default, at.Size);
			}
			still.Save(Path.Combine(outDir, "window-still.png"));
		}
		(var close, Action stop2) = Film();
		w.Close();
		rest(350);
		stop2();
		Save(close, "window-closes");
		WindowGlass.Qa = false;
		check("window-films", open.Count > 5 && close.Count > 5, $"{open.Count} and {close.Count} pictures");
	}

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	private static extern bool IsWindowVisible(nint window);
}
