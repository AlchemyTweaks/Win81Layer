#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace Win81Layer;

// QA (--looktest <folder> daylight): the bars in every style on dark and on light Windows and in Dark rest, with every kind
// of body, over a dark, a light and a mixed picture: how well each sign and word stands out from what lies behind it.
internal static partial class SeasonalDiagnostics
{
	private static int RunDaylight(string outDir)
	{
		List<string> lines = new List<string>();
		int bad = 0;
		void Check(string name, bool ok, string note = "")
		{
			lines.Add((ok ? "PASS " : "FAIL ") + name + "  " + note);
			bad += ok ? 0 : 1;
		}
		string P(string name) => Path.Combine(outDir, name + ".png");
		SavePng(Scene(window: false), P("mixed"));
		SavePng(Plain(Color.FromRgb(0x0B, 0x09, 0x08), Color.FromRgb(0x4A, 0x31, 0x18)), P("night"));
		SavePng(Plain(Color.FromRgb(0xF6, 0xF7, 0xF9), Color.FromRgb(0xD5, 0xDE, 0xE8)), P("snow"));
		string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
		string[] exes = new[] { "explorer.exe", "System32\\notepad.exe", "System32\\mspaint.exe", "System32\\cmd.exe", "regedit.exe", "System32\\Taskmgr.exe" }.Select(n => Path.Combine(win, n)).Where(File.Exists).ToArray();
		ImageSource white = Round(Colors.White), black = AppInventory.EnsureVisibleOnDark(Round(Colors.Black))!;

		// (the look is read once, so 8.1 and 7 have a run of their own: WIN81LAYER_LOOK=classic)
		foreach (string style in Look.Premium ? new[] { "mac", "eleven" } : new[] { "eight", "seven" })
		{
			AppSettings s = RestSettings(SettingsStore.Load());
			if (!Look.Premium)
			{
				s = ShellProfileManager.BuildDefaultsForTest(style == "eight" ? ShellProfileIds.Windows81 : ShellProfileIds.Windows7, s).ApplyTo(s);
			}
			(s.SeasonalActive, s.ShellLook, s.MenuBar, s.TaskbarSize, s.TaskbarAlignment, s.TaskbarColorMode, s.TaskbarTransparent) = ("", Look.Premium ? "Premium" : "Classic", style == "mac", "Large", "Center", "Wallpaper", false);
			(s.ShowSearch, s.ShowTaskView, s.SearchPlace, s.SearchShape, s.ClockShowDate, s.StartAccentColor) = (true, true, "Dock", style == "mac" ? "Sign" : "Field", true, "");
			(s.TaskbarBody, s.PanelGlass) = (GlassBack.GlassId, GlassBack.GlassId);
			SettingsStore.DiagnosticsOverride = s;
			SeasonalTheme.DiagnosticsOwnsWallpaper = false;
			ShellTheme.ForceForTest(true);
			ShellTheme.SyncRest();
			TaskbarTheme.DiagnosticsWallpaperPath = P("night");
			TaskbarTheme.Invalidate();
			GlassBack.Reload();
			List<TaskbarWindow> bars = new List<TaskbarWindow>();
			foreach (BarRole role in style == "mac" ? new[] { BarRole.Menu, BarRole.Dock } : new[] { BarRole.Whole })
			{
				TaskbarWindow b = new TaskbarWindow(role) { Left = -4000.0, Top = -4000.0, Width = 1920.0, Height = role == BarRole.Menu ? 28.0 : 70.0 };
				b.Show();
				b.QaLookStrip(1920.0, exes, out _, out _);
				b.QaFront("Notepad");
				if (role != BarRole.Menu)
				{
					b.QaAddApp("white shape", white);
					b.QaAddApp("black shape", black);
				}
				bars.Add(b);
			}
			foreach (string mode in new[] { "light", "dark", "rest", "light" })   // (light once more at the end: nothing of the dark may stay)
			{
				bool again = mode == "light" && lines.Any(l => l.Contains(style + " rest "));
				s.SeasonalActive = mode == "rest" ? RestSettings(new AppSettings()).SeasonalActive : "";
				DarkRest.Sync();
				ShellTheme.ForceForTest(mode != "light");   // the bars take it from its event, as they do when the user switches
				ShellTheme.SyncRest();
				foreach (string body in again || !Look.Premium ? new[] { GlassBack.GlassId } : new[] { GlassBack.GlassId, GlassBack.ClearId, GlassBack.SolidId, "None" })
				{
					foreach (string picture in new[] { "night", "snow", "mixed" })
					{
						s.TaskbarBody = body;
						TaskbarTheme.DiagnosticsWallpaperPath = P(picture);
						TaskbarTheme.Invalidate();
						BitmapSource desk = LoadPng(P(picture));
						string tag = $"{style} {mode} {body} {picture}{(again ? " again" : "")}";
						foreach (TaskbarWindow bar in bars)
						{
							bar.QaRedraw(1920.0, out _);
							BitmapSource first = bar.QaPicture(1920.0);
							bar.QaSurfaceAgain();
							BitmapSource second = bar.QaPicture(1920.0);
							int far = Farthest(first, second);
							int y = bar.BarEdge == "Top" ? 0 : 1080 - second.PixelHeight;
							byte[] lit = Over(desk, second, y);
							(string word, double least) = ("", 99.0);
							foreach ((string name, Rect at, bool text, bool app) in bar.QaSigns())
							{
								double c = Stands(lit, 1920, second.PixelHeight, at), want = app ? 1.6 : text ? 4.5 : 3.0;
								if (c / want < least)
								{
									(word, least) = ($"{name} {c:0.0}", c / want);
								}
							}
							string which = tag + " " + bar.QaRole;
							Check(which, far <= 2 && least >= 1.0, $"weakest {word}{(far > 2 ? $", another colour the second time ({far})" : "")}");
							if (body is GlassBack.GlassId or "None")
							{
								SavePng(BitmapSource.Create(1920, second.PixelHeight, 96.0, 96.0, PixelFormats.Bgra32, null, lit, 1920 * 4), P(which.Replace(' ', '-')));
							}
						}
					}
				}
				if (!again)
				{
					s.TaskbarBody = GlassBack.GlassId;
					TaskbarTheme.DiagnosticsWallpaperPath = P("night");
					TaskbarTheme.Invalidate();
					TaskbarWindow bar = bars[0];
					bar.QaRedraw(1920.0, out _);
					bar.QaRenderClockCalendar(P($"{style}-{mode}-clock"), FlyoutSample);
					bar.QaRenderSoundFlyout(P($"{style}-{mode}-volume"), probes: false);
					bar.QaRenderNetworkFlyout(P($"{style}-{mode}-network"), QaNetState, QaLocalNet, "203.0.113.42", 376.0, 444.0);
					// the windows of a program above its button (without their live pictures, which Windows itself draws)
					ThumbnailPreview preview = new ThumbnailPreview();
					FrameworkElement panel = preview.QaFill(new List<(nint, ImageSource?, string)> { (0, white, "First window"), (0, black, "Second window") }, under: 0);
					preview.Content = null;
					Border on = new Border { Background = preview.Background is SolidColorBrush tint ? new SolidColorBrush(Color.FromRgb(tint.Color.R, tint.Color.G, tint.Color.B)) : preview.Background, Child = panel, UseLayoutRounding = true };
					on.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
					on.Arrange(new Rect(on.DesiredSize));
					on.UpdateLayout();
					RenderTargetBitmap shown = new RenderTargetBitmap((int)Math.Ceiling(on.ActualWidth), (int)Math.Ceiling(on.ActualHeight), 96.0, 96.0, PixelFormats.Pbgra32);
					shown.Render(on);
					SavePng(shown, P($"{style}-{mode}-preview"));
					byte[] dots = new byte[shown.PixelWidth * shown.PixelHeight * 4];
					shown.CopyPixels(dots, shown.PixelWidth * 4, 0);
					double title = Stands(dots, shown.PixelWidth, shown.PixelHeight, new Rect(38.0, 10.0, 70.0, 20.0));
					Check($"preview {style} {mode}", title >= 4.5, $"title {title:0.0}");
					ActionCenter.QaMac = style == "mac";
					List<AudioDevice> outputs = new List<AudioDevice> { new AudioDevice { Id = "a", Name = "Speakers (one)", IsDefault = true }, new AudioDevice { Id = "b", Name = "Headphones (two)" } };
					ActionCenter.QaRenderMetro(P($"{style}-{mode}-actioncenter"), ActionCenterQaDevice.Laptop, currentTheme: true, outputs: outputs);
				}
			}
			foreach (TaskbarWindow b in bars)
			{
				b.Close();
			}
		}
		TaskbarTheme.DiagnosticsWallpaperPath = null;
		if (Look.Premium)
		{
			// the words, the links, the chosen day and the sliders of the light panels, with every kind of accent
			string worst = "";
			bool all = true;
			for (int hue = 0; hue < 360; hue += 15)
			{
				foreach ((double l, double c) in new[] { (0.35, 0.10), (0.62, 0.18), (0.85, 0.14), (0.95, 0.03) })
				{
					Color accent = ColorThemes.FromLch(l, c, hue);
					(double ink, double quiet, double link, double chosen, double fill) = TaskbarWindow.QaDayTones(ColorThemes.FromLch(0.3, c, hue), accent);
					if (ink < 7.0 || quiet < 4.5 || link < 4.5 || chosen < 4.5 || fill < 3.0)
					{
						all = false;
						worst = $"{accent}: ink {ink:0.0}, quiet {quiet:0.0}, link {link:0.0}, chosen {chosen:0.0}, fill {fill:0.0}";
					}
				}
			}
			Check("tones-of-light-panels", all, worst);
			// a switch that is on, on a dark panel: its sign reads and it stands out from one that is off
			double sign = 99.0, apart = 99.0;
			for (int hue = 0; hue < 360; hue += 15)
			{
				foreach ((double l, double c) in new[] { (0.15, 0.02), (0.35, 0.10), (0.62, 0.18), (0.95, 0.03), (0.33, 0.01) })
				{
					Color accent = ColorThemes.FromLch(l, c, hue), top = ActionCenter.NormalTones(accent, accent, false).BodyTop;
					Color card = Color.FromRgb((byte)(top.R + (255 - top.R) * 0.08), (byte)(top.G + (255 - top.G) * 0.08), (byte)(top.B + (255 - top.B) * 0.08));
					Color tone = ActionCenter.OnTone(accent, card, day: false, out bool bright);
					sign = Math.Min(sign, FlyoutPalette.Contrast(bright ? Daylight.InkColor : Colors.White, tone));
					apart = Math.Min(apart, FlyoutPalette.Contrast(tone, card));
				}
			}
			Check("switch-that-is-on", sign >= 4.5 && apart >= 1.9, $"sign {sign:0.0}, from its card {apart:0.0}");
			LightSides(P, Check);
		}
		SettingsStore.DiagnosticsOverride = null;
		File.WriteAllLines(Path.Combine(outDir, "daylight.txt"), lines);
		return bad == 0 ? 0 : 1;
	}

	// The three lights at the right and at the left: where they stand in each of our windows, wide and narrow, that nothing
	// lies under them, and that an open window follows when the other side is chosen.
	private static void LightSides(Func<string, string> P, Action<string, bool, string> check)
	{
		AppSettings s = SettingsStore.DiagnosticsOverride!;
		(s.ShellLook, s.MenuBar, s.SeasonalActive) = ("Premium", true, "");
		ShellStyle.ForTest = StyleKind.Mac;
		ShellTheme.ForceForTest(true);
		DarkRest.Sync();
		string folder = Path.GetDirectoryName(P("x"))!;
		try
		{
			check("sides-default", new AppSettings().MacButtons == "Right", "");
			foreach (string kind in new[] { "files", "activity", "settings", "plain" })
			{
				s.MacButtons = "Right";
				Window w = kind switch
				{
					"files" => new FilesWindow(folder, null, 0L, StyleKind.Mac, false),
					"activity" => new ActivityWindow("Programs"),
					"settings" => new PcSettingsWindow(null!),
					_ => new Win81Window { Title = "A plain window" }
				};
				(w.WindowStartupLocation, w.Left, w.Top, w.ShowActivated, w.ShowInTaskbar) = (WindowStartupLocation.Manual, -9000.0, -9000.0, false, false);
				(w.Width, w.Height) = (1040.0, 680.0);
				w.Show();
				try
				{
					foreach (string side in new[] { "Right", "Left", "Right" })
					{
						s.MacButtons = side;
						if (kind == "settings")
						{
							PcSettingsWindow.Redress();
						}
						else if (kind == "plain")
						{
							Win81Window.RefreshAllAccents();
						}
						else if (side == "Left" || w.Tag != null)
						{
							// (these two are made again; here without their own way of doing it, which would show a real one)
							Window next = kind == "files" ? new FilesWindow(folder, null, 0L, StyleKind.Mac, false) : new ActivityWindow("Programs");
							(next.WindowStartupLocation, next.Left, next.Top, next.ShowActivated, next.ShowInTaskbar, next.Width, next.Height, next.Tag) = (WindowStartupLocation.Manual, -9000.0, -9000.0, false, false, 1040.0, 680.0, side);
							w.Close();
							w = next;
							w.Show();
						}
						foreach (double wide in new[] { 1040.0, Math.Max(w.MinWidth, 620.0), Math.Max(w.MinWidth, 560.0) }.Distinct())
						{
							w.Width = wide;
							w.UpdateLayout();
							Settle(120.0);
							FrameworkElement root = (FrameworkElement)w.Content is { } inside && kind != "plain" ? inside : (FrameworkElement)VisualTreeHelper.GetChild(w, 0);
							List<FrameworkElement> all = new List<FrameworkElement>();
							Under(root, all);
							WindowButtons? lights = all.OfType<WindowButtons>().FirstOrDefault(b => b.IsVisible);
							if (lights == null)
							{
								check($"sides-{kind}-{side}-{wide:0}", false, "no lights");
								continue;
							}
							Rect at = Of(lights, root);
							double around = (WindowButtons.Size(null).Wide - WindowButtons.LightSize) / 2.0, above = (WindowButtons.Size(null).High - WindowButtons.LightSize) / 2.0;   // (from the light to the edge of the place a click counts in)
							double far = (side == "Left" ? at.Left : root.ActualWidth - at.Right) + around, high = at.Top + above;
							string[] on = all.Where(e => e is System.Windows.Controls.Primitives.ButtonBase or TextBox or TextBlock && e.IsVisible && e.ActualWidth > 1.0 && !lights.IsAncestorOf(e) && !e.IsAncestorOf(lights))
								.Where(e => { Rect r = Rect.Intersect(Of(e, root), at); return !r.IsEmpty && r.Width > 0.5 && r.Height > 0.5; }).Select(e => e.GetType().Name + " " + ((e as TextBlock)?.Text ?? System.Windows.Automation.AutomationProperties.GetName(e))).ToArray();
							string[] order = lights.Children.OfType<Button>().Where(b => b.IsVisible).Select(b => System.Windows.Automation.AutomationProperties.GetName(b)).ToArray();
							bool closeOut = order.Length > 0 && (side == "Left" ? order[0] : order[^1]) == "Close";
							check($"sides-{kind}-{side}-{wide:0}", far is >= 8.0 and <= 26.0 && high is >= 6.0 and <= 26.0 && Math.Abs(far - high) <= 2.0 && on.Length == 0 && closeOut, $"{far:0} from its edge, {high:0} from the top{(on.Length > 0 ? ", over " + string.Join(", ", on) : "")}");
							RenderTargetBitmap shot = new RenderTargetBitmap((int)root.ActualWidth, Math.Min(300, (int)root.ActualHeight), 96.0, 96.0, PixelFormats.Pbgra32);
							DrawingVisual back = new DrawingVisual();
							using (DrawingContext dc = back.RenderOpen())
							{
								dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x24, 0x20, 0x1D)), null, new Rect(0.0, 0.0, 2000.0, 2000.0));
							}
							shot.Render(back);
							shot.Render(root);
							SavePng(shot, P($"sides-{kind}-{side}-{wide:0}"));
						}
					}
				}
				finally
				{
					w.Close();
				}
			}
		}
		finally
		{
			ShellStyle.ForTest = null;
		}

		check("sides-quiet", !s_asked.Any(p => p.Value > 300 && p.Key.Contains("Win81Layer.TaskbarWindow")), "work asked for in the last waits: " + string.Join(", ", s_asked.OrderByDescending(p => p.Value).Take(6).Select(p => p.Key + " " + p.Value)));

		static Rect Of(FrameworkElement e, Visual root) => e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize));

		static void Under(DependencyObject d, List<FrameworkElement> all)
		{
			if (d is FrameworkElement e)
			{
				all.Add(e);
			}
			for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
			{
				Under(VisualTreeHelper.GetChild(d, i), all);
			}
		}
	}

	private static readonly Dictionary<string, int> s_asked = new Dictionary<string, int>();

	private static readonly System.Reflection.PropertyInfo? s_opName = typeof(System.Windows.Threading.DispatcherOperation).GetProperty("Name", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

	private static void Settle(double ms)
	{
		System.Windows.Threading.DispatcherFrame frame = new System.Windows.Threading.DispatcherFrame();
		System.Windows.Threading.DispatcherTimer end = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(ms) };
		end.Tick += delegate { end.Stop(); frame.Continue = false; };
		System.Windows.Threading.DispatcherHookEventHandler ask = (_, e) =>
		{
			string n = (s_opName?.GetValue(e.Operation) as string ?? "?") + "@" + e.Operation.Priority;
			s_asked[n] = s_asked.GetValueOrDefault(n) + 1;
		};
		end.Start();
		frame.Dispatcher.Hooks.OperationPosted += ask;
		System.Windows.Threading.Dispatcher.PushFrame(frame);
		frame.Dispatcher.Hooks.OperationPosted -= ask;
	}

	private static BitmapSource Plain(Color ground, Color spot)
	{
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			dc.DrawRectangle(new SolidColorBrush(ground), null, new Rect(0.0, 0.0, 1920.0, 1080.0));
			dc.DrawEllipse(new RadialGradientBrush(spot, Color.FromArgb(0, spot.R, spot.G, spot.B)), null, new Point(960.0, 540.0), 900.0, 560.0);
		}
		return Render(v, 1920, 1080);
	}

	private static BitmapSource Round(Color c)
	{
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			dc.DrawEllipse(null, new Pen(new SolidColorBrush(c), 6.0), new Point(24.0, 24.0), 17.0, 17.0);
		}
		return Render(v, 48, 48);
	}

	private static int Farthest(BitmapSource a, BitmapSource b)
	{
		byte[] x = new byte[a.PixelWidth * a.PixelHeight * 4], y = new byte[x.Length];
		a.CopyPixels(x, a.PixelWidth * 4, 0);
		b.CopyPixels(y, a.PixelWidth * 4, 0);
		int far = 0;
		for (int i = 0; i < x.Length; i++)
		{
			far = Math.Max(far, Math.Abs(x[i] - y[i]));
		}
		return far;
	}

	// The strip as it lies on the picture (premultiplied on opaque).
	private static byte[] Over(BitmapSource desk, BitmapSource strip, int y)
	{
		int w = strip.PixelWidth, h = strip.PixelHeight;
		byte[] under = new byte[w * h * 4], over = new byte[w * h * 4];
		new FormatConvertedBitmap(desk, PixelFormats.Bgra32, null, 0.0).CopyPixels(new Int32Rect(0, y, w, h), under, w * 4, 0);
		strip.CopyPixels(over, w * 4, 0);
		for (int i = 0; i < under.Length; i += 4)
		{
			int left = 255 - over[i + 3];
			for (int k = 0; k < 3; k++)
			{
				under[i + k] = (byte)Math.Min(255, over[i + k] + under[i + k] * left / 255);
			}
			under[i + 3] = 255;
		}
		return under;
	}

	// What most of the place is, against the strongest thing drawn in it.
	private static double Stands(byte[] c, int w, int h, Rect at)
	{
		List<double> light = new List<double>();
		for (int y = Math.Max(0, (int)at.Top - 1); y < Math.Min(h, (int)Math.Ceiling(at.Bottom) + 1); y++)
		{
			for (int x = Math.Max(0, (int)at.Left - 2); x < Math.Min(w, (int)Math.Ceiling(at.Right) + 2); x++)
			{
				int i = (y * w + x) * 4;
				light.Add(ColorMath.RelLuminance(Color.FromRgb(c[i + 2], c[i + 1], c[i])));
			}
		}
		if (light.Count < 9)
		{
			return 0.0;
		}
		light.Sort();
		double back = light[light.Count / 2] + 0.05;
		int edge = Math.Max(2, light.Count / 60);   // (a few single points do not make a sign)
		return Math.Max((light[light.Count - 1 - edge] + 0.05) / back, back / (light[edge] + 0.05));
	}
}

public partial class TaskbarWindow
{
	internal string QaRole => _role == BarRole.Whole ? "bar" : _role.ToString().ToLowerInvariant();

	internal void QaSurfaceAgain() => ApplyBarSurface();   // (as when the glass of the wallpaper is ready a moment later)

	internal void QaAddApp(string name, ImageSource icon) => _pinItems.Add(new PinnedTile { Name = name, LaunchPath = name, ExePath = name, Icon = icon });

	internal BitmapSource QaPicture(double width)
	{
		FrameworkElement root = (FrameworkElement)base.Content;
		root.UpdateLayout();
		RenderTargetBitmap rtb = new RenderTargetBitmap((int)width, (int)HeightPx, 96.0, 96.0, PixelFormats.Pbgra32);
		DrawingVisual under = new DrawingVisual();
		using (DrawingContext dc = under.RenderOpen())
		{
			dc.DrawRectangle(base.Background, null, new Rect(0.0, 0.0, width, HeightPx));   // (in the flat looks the window itself is the body)
		}
		rtb.Render(under);
		rtb.Render(root);
		return rtb;
	}

	// Every word and sign that can be seen on the bar now, where it is, whether it is text and whether it is a program's icon.
	internal IEnumerable<(string Name, Rect At, bool Text, bool App)> QaSigns()
	{
		FrameworkElement root = (FrameworkElement)base.Content;
		List<(string, Rect, bool, bool)> all = new List<(string, Rect, bool, bool)>();
		void Walk(DependencyObject d, string under)
		{
			if (d is UIElement { Visibility: not Visibility.Visible } or UIElement { Opacity: < 0.05 })
			{
				return;
			}
			string name = d is FrameworkElement { Name.Length: > 0 } n && n is not Border and not Grid ? n.Name : under;
			if (d is FrameworkElement e && e.ActualWidth >= 2.0 && e.ActualHeight >= 2.0)
			{
				bool word = d is TextBlock { Text.Length: > 0 }, shape = d is System.Windows.Shapes.Path or Ellipse or Rectangle, picture = d is Image { Source: not null };
				if (word || picture || (shape && d is Shape { Fill: not null } s && (s.Fill as SolidColorBrush)?.Color.A != 0 && e.ActualWidth < 60.0))
				{
					Rect at = e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize));
					string say = d is TextBlock t ? t.Text.Length > 0 && (t.Text[0] >= 0xE000 || t.Text == "\u00BB") ? name + " sign" : $"{name} \"{t.Text}\"" : name;
					bool sign = d is TextBlock { Text: var x } && x.Length > 0 && (x[0] >= 0xE000 || x == "\u00BB");
					all.Add((say, at, word && !sign, picture && e.DataContext is PinnedTile));
				}
			}
			for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
			{
				Walk(VisualTreeHelper.GetChild(d, i), name);
			}
		}
		Walk(root, "");
		return all;
	}
}
