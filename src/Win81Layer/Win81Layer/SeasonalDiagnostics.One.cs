#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Path = System.IO.Path;

namespace Win81Layer;

// QA (--looktest <folder> one): the bar that is all on one island, at the four edges, on dark and light Windows, over a dark, a
// light and a mixed picture. It lies in the middle of its edge, what stands on it goes in even steps on one line, everything can
// be read, and what opens at it opens beside it.
internal static partial class SeasonalDiagnostics
{
	private static int RunOne(string outDir)
	{
		List<string> lines = new List<string>();
		int bad = 0;
		void Check(string name, bool ok, string note)
		{
			lines.Add((ok ? "PASS " : "FAIL ") + name + "  " + note);
			bad += ok ? 0 : 1;
		}
		string P(string n) => Path.Combine(outDir, n + ".png");
		SavePng(Scene(window: false), P("mixed"));
		SavePng(Plain(Color.FromRgb(0x0B, 0x09, 0x08), Color.FromRgb(0x4A, 0x31, 0x18)), P("night"));
		SavePng(Plain(Color.FromRgb(0xF6, 0xF7, 0xF9), Color.FromRgb(0xD5, 0xDE, 0xE8)), P("snow"));
		string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
		string[] exes = new[] { "explorer.exe", "System32\\notepad.exe", "System32\\mspaint.exe", "System32\\cmd.exe", "regedit.exe", "System32\\Taskmgr.exe" }.Select(n => Path.Combine(win, n)).Where(File.Exists).ToArray();
		AppSettings s = RestSettings(new AppSettings());
		s = ShellProfileManager.BuildDefaultsForTest(ShellProfileIds.MacOS, s).ApplyTo(s);
		(s.SeasonalActive, s.ShellLook, s.MenuBar, s.BarsJoined, s.TaskbarEnabled, s.TaskbarSize, s.TaskbarColorMode, s.TaskbarTransparent) = ("", "Premium", true, true, true, "Large", "Wallpaper", false);
		(s.ShowSearch, s.ShowTaskView, s.SearchPlace, s.SearchShape, s.ClockShowDate, s.TaskbarBody, s.PanelGlass, s.StartAccentColor) = (true, false, "Dock", "Sign", true, GlassBack.GlassId, GlassBack.GlassId, "");
		SettingsStore.DiagnosticsOverride = s;
		SeasonalTheme.DiagnosticsOwnsWallpaper = false;
		ShellStyle.ForTest = StyleKind.Mac;

		// ----- which bars there are
		string Roles() => string.Join("+", TaskbarWindow.RolesFor(s));
		string joined = Roles();
		s.BarsJoined = false;
		string two = Roles();
		(s.MenuBar, s.BarsJoined) = (false, true);
		string whole = Roles();
		s.MenuBar = true;
		Check("roles", (joined, two, whole) == ("One", "Menu+Dock", "Whole"), $"joined {joined}, apart {two}, without the menu bar {whole}");

		string Rules(string edge, bool hides, bool under)
		{
			AppSettings r = new AppSettings { MenuBar = true, BarsJoined = true, TaskbarEnabled = true, BarsMakeRoom = true, MenuBarStays = true, TaskbarPosition = edge, TaskbarAutoHide = hides, DockFloats = under };
			return (TaskbarWindow.KeepsStrip(BarRole.One, r) ? "strip" : "none") + (TaskbarWindow.MakesRoom(BarRole.One, r) ? " aside" : "") + (TaskbarWindow.Floats(BarRole.One, r) ? " under" : "");
		}
		string rules = string.Join("; ", new[] { "Bottom", "Top", "Left", "Right" }.Select(e => $"{e} {Rules(e, false, true)}/{Rules(e, false, false)}/{Rules(e, true, true)}"));
		Check("rules", rules == "Bottom none under/strip aside/none under; Top strip aside/strip aside/none aside; Left strip aside/strip aside/none aside; Right strip aside/strip aside/none aside", rules);

		foreach (string size in new[] { "Large", "Small" })
		{
			foreach (string edge in new[] { "Bottom", "Top", "Left", "Right" })
			{
				(s.TaskbarPosition, s.TaskbarSize) = (edge, size);
				bool side = edge is "Left" or "Right";
				foreach (string mode in size == "Large" ? new[] { "dark", "light" } : new[] { "dark" })
				{
					ShellTheme.ForceForTest(mode == "dark");
					ShellTheme.SyncRest();
					DarkRest.Sync();
					TaskbarContextMenu.InvalidateTheme();
					TaskbarTheme.DiagnosticsWallpaperPath = P("night");
					TaskbarTheme.Invalidate();
					GlassBack.Reload();
					TaskbarWindow bar = new TaskbarWindow(BarRole.One) { Left = -4000.0, Top = -4000.0 };
					bar.Show();
					bar.QaLookStrip(1920.0, exes, out _, out _);
					string n = $"{edge.ToLowerInvariant()}-{mode}{(size == "Large" ? "" : "-small")}";
					foreach (string picture in size == "Large" ? new[] { "night", "snow", "mixed" } : new[] { "mixed" })
					{
						TaskbarTheme.DiagnosticsWallpaperPath = P(picture);
						TaskbarTheme.Invalidate();
						double length = side ? 1080.0 : 1920.0;
						BitmapSource body = bar.QaOne(length);
						(int x, int y) = edge switch { "Top" or "Left" => (0, 0), "Right" => (1920 - body.PixelWidth, 0), _ => (0, 1080 - body.PixelHeight) };
						byte[] lit = OverAt(LoadPng(P(picture)), body, x, y);
						SavePng(BitmapSource.Create(body.PixelWidth, body.PixelHeight, 96.0, 96.0, PixelFormats.Bgra32, null, lit, body.PixelWidth * 4), P(n + "-" + picture));
						(string word, double least) = ("", 99.0);
						foreach ((string name, Rect at, bool text, bool app) in bar.QaSigns())
						{
							double c = Stands(lit, body.PixelWidth, body.PixelHeight, at), want = app ? 1.6 : text ? 4.5 : 3.0;
							if (c / want < least)
							{
								(word, least) = ($"{name} {c:0.0}", c / want);
							}
						}
						Check($"{n}-{picture}-reads", least >= 1.0, "weakest " + word);
					}

					// ----- its place and its order
					FrameworkElement root = (FrameworkElement)bar.Content;
					double all = side ? 1080.0 : 1920.0;
					(Rect island, _, bool shown) = bar.QaIslands();
					(double a, double b) = side ? (island.Top, island.Bottom) : (island.Left, island.Right);
					string arrow = edge switch { "Top" => "\uE70D", "Left" => "\uE76C", "Right" => "\uE76B", _ => "\uE70E" };
					Check(n + "-arrow", bar.OverflowChevron.Content as string == arrow && bar.TaskOverflowButton.Content as string == arrow, "points away from the edge");
					Check(n + "-middle", shown && Math.Abs((a + b) / 2.0 - all / 2.0) <= 1.0 && b - a > 300.0, $"{a:0.#} to {b:0.#} of {all:0}, {(side ? island.Width : island.Height):0.#} thick, the window {bar.QaThick:0.#}");
					(double Lo, double Hi, double Mid) Along(FrameworkElement e)
					{
						Rect r = Placed(e, root);
						return side ? (r.Top, r.Bottom, r.X + r.Width / 2.0) : (r.Left, r.Right, r.Y + r.Height / 2.0);
					}
					Image[] apps = Everything(root).OfType<Image>().Where(i => i.IsVisible && i.Source != null && i.DataContext is PinnedTile && i.ActualWidth >= 16.0).ToArray();
					(double Lo, double Hi, double Mid)[] at1 = apps.Select(Along).OrderBy(r => r.Lo).ToArray();
					double[] steps = at1.Zip(at1.Skip(1), (l, r) => (r.Lo + r.Hi - l.Lo - l.Hi) / 2.0).ToArray();
					Check(n + "-steps", at1.Length >= 5 && steps.Max() - steps.Min() <= 1.0, $"{at1.Length} programs, steps {string.Join(" ", steps.Select(v => v.ToString("0.#")))}");
					FrameworkElement[] buttons = Everything(root).OfType<FrameworkElement>().Where(e => (e is ButtonBase || e.Name == "ClockPanel") && e.IsVisible && e.ActualWidth > 12.0).ToArray();
					(double Lo, double Hi, double Mid)[] ends = buttons.Select(Along).OrderBy(r => r.Lo).ToArray();
					Check(n + "-ends", ends.Length > 5 && Math.Abs(ends[0].Lo - a - (b - ends.Max(e => e.Hi))) <= 1.0, $"{ends[0].Lo - a:0.#} before, {b - ends.Max(e => e.Hi):0.#} after");
					(string Name, Rect Ink)[] signs = buttons.OfType<ButtonBase>().Where(e => e.ActualWidth < 90.0).Select(e => (e.Name.Length > 0 ? e.Name : e.GetType().Name, Rect: Placed(e, root), Ink: Ink(e))).Where(e => !e.Ink.IsEmpty)
						.Select(e => (e.Item1, new Rect(e.Rect.X + e.Ink.X, e.Rect.Y + e.Ink.Y, e.Ink.Width, e.Ink.Height))).ToArray();
					string outside = string.Join(", ", signs.Where(e => !Rect.Inflate(island, 0.5, 0.5).Contains(e.Ink)).Select(e => $"{e.Name} {e.Ink.X:0},{e.Ink.Y:0} {e.Ink.Width:0}x{e.Ink.Height:0}"));
					Check(n + "-inside", outside.Length == 0, outside.Length == 0 ? $"{signs.Length} buttons, all on the island" : outside);
					// the row of the signs: what stands on the line of the programs' icons
					double line = at1.Length > 0 ? at1.Average(r => r.Mid) : 0.0;
					Dictionary<string, double> off = new Dictionary<string, double>();
					foreach (ButtonBase e in buttons.OfType<ButtonBase>().Where(e => e.Name is "StartButton" or "SearchBtn" or "NetworkBtn" or "VolumeBtn" or "ActionCenterBtn" or "OverflowBtn"))
					{
						Rect ink = Ink(e), r = Placed(e, root);
						if (!ink.IsEmpty)
						{
							off[e.Name] = (side ? r.X + ink.X + ink.Width / 2.0 : r.Y + ink.Y + ink.Height / 2.0) - line;
						}
					}
					Check(n + "-one-line", at1.Max(r => r.Mid) - at1.Min(r => r.Mid) <= 0.5 && off.Values.All(v => Math.Abs(v) <= 1.5), string.Join(", ", off.Select(e => $"{e.Key} {e.Value:+0.0;-0.0;0}")));
					double thick = side ? (island.Left + island.Right) / 2.0 : (island.Top + island.Bottom) / 2.0;
					Check(n + "-height", Math.Abs(line - thick) <= 2.5, $"the row is {line - thick:0.#} from the middle of the island");

					// ----- what opens at it
					if (mode == "dark" && size == "Large")
					{
						(double each, string what) = QuietCount.During(600, 700);
						Check(n + "-quiet", each < 60.0, $"{each:0} pieces of work a second at rest: {what}");
						System.Drawing.Rectangle screen = new System.Drawing.Rectangle(0, 0, 1920, 1080);
						System.Drawing.Rectangle px = edge switch
						{
							"Top" => new System.Drawing.Rectangle((int)island.X, (int)island.Y, (int)island.Width, (int)island.Height),
							"Left" => new System.Drawing.Rectangle((int)island.X, (int)island.Y, (int)island.Width, (int)island.Height),
							"Right" => new System.Drawing.Rectangle((int)(1920.0 - bar.QaThick + island.X), (int)island.Y, (int)island.Width, (int)island.Height),
							_ => new System.Drawing.Rectangle((int)island.X, (int)(1080.0 - bar.QaThick + island.Y), (int)island.Width, (int)island.Height)
						};
						ActionCenterPlacement panel = ActionCenter.PlacePanel(screen, px, edge, 1.0, 376.0, 560.0, screen);
						System.Drawing.Rectangle p = panel.Px;
						bool ending = side ? p.Bottom == px.Bottom || p.Bottom < px.Bottom : p.Right == px.Right;
						Check(n + "-panel", screen.Contains(p) && !p.IntersectsWith(px) && ending, $"the island {px}, the panel {p}");
						System.Drawing.Rectangle sign = edge switch
						{
							"Right" => new System.Drawing.Rectangle(1920 - (int)bar.QaThick, px.Y, (int)bar.QaThick, 48),
							"Left" => new System.Drawing.Rectangle(0, px.Y, (int)bar.QaThick, 48),
							"Top" => new System.Drawing.Rectangle(px.X, 0, 48, (int)bar.QaThick),
							_ => new System.Drawing.Rectangle(px.X, 1080 - (int)bar.QaThick, 48, (int)bar.QaThick)
						};
						(int sx, int sy) = Win7StartMenu.PremiumPlace(Win7StartMenu.Beside(screen, sign, edge, 1.0), screen, edge, true, sign, 1.0, 640.0, 720.0);
						int band = (int)Math.Round(Win7StartMenu.QaBand);
						System.Drawing.Rectangle start = new System.Drawing.Rectangle(sx + band, sy + band, 640 - 2 * band, 720 - 2 * band);
						Check(n + "-start", screen.Contains(start) && !start.IntersectsWith(px), $"Start {start}");
						ContextMenu menu = TaskbarContextMenu.Build(bar);
						string[] words = menu.Items.OfType<MenuItem>().Select(m => m.Header as string ?? "").ToArray();
						Check(n + "-menu", words.Contains("One bar for everything") && words.Contains("Place on the screen"), string.Join(" | ", words));
					}
					bar.Close();
				}
			}
		}

		// ----- the panels that open from it, with its signs
		(s.TaskbarPosition, s.TaskbarSize) = ("Bottom", "Large");
		foreach (bool dark in new[] { true, false })
		{
			ShellTheme.ForceForTest(dark);
			ShellTheme.SyncRest();
			DarkRest.Sync();
			TaskbarContextMenu.InvalidateTheme();
			TaskbarTheme.DiagnosticsWallpaperPath = P(dark ? "night" : "snow");
			TaskbarTheme.Invalidate();
			GlassBack.Reload();
			TraySymbols.Reload();
			string n = dark ? "dark" : "light";
			ActionCenter.QaRenderMetro(P("panel-" + n), ActionCenterQaDevice.Laptop, currentTheme: true);
			TaskbarWindow one = new TaskbarWindow(BarRole.One) { Left = -4000.0, Top = -4000.0 };
			one.Show();
			one.QaLookStrip(1920.0, exes, out _, out _);
			(bool square, string places) = one.QaBehindArrow(P((dark ? "dark" : "light") + "-behind-arrow"));
			Check((dark ? "dark" : "light") + "-behind-arrow", square, places);
			one.QaRedraw(1920.0, out _);
			one.QaRenderSoundFlyout(P("volume-" + n), probes: false);
			one.QaRenderNetworkFlyout(P("network-" + n), QaNetState, QaLocalNet, "203.0.113.42", 376.0, 444.0);
			// the public address is not asked for by itself: a word to click stands there
			one.QaRenderNetworkFlyout(P("network-ask-" + n), QaNetState, QaLocalNet, null, 376.0, 444.0);
			Check((dark ? "dark" : "light") + "-public-address-on-a-click", one.NetPublicIp.Text == "Show" && one.NetPublicIp.Cursor == System.Windows.Input.Cursors.Hand && one.NetPublicIp.TextDecorations?.Count > 0, one.NetPublicIp.Text);
			one.Close();
			Check("panel-signs-" + n, TraySymbols.Mac && File.Exists(P("panel-" + n)), "the signs of a Mac");
		}

		// ----- more than fits, on a small screen
		foreach (string edge in new[] { "Bottom", "Left" })
		{
			(s.TaskbarPosition, s.TaskbarSize) = (edge, "Large");
			ShellTheme.ForceForTest(true);
			TaskbarTheme.DiagnosticsWallpaperPath = P("mixed");
			TaskbarTheme.Invalidate();
			TaskbarWindow bar = new TaskbarWindow(BarRole.One) { Left = -4000.0, Top = -4000.0 };
			bar.Show();
			bar.QaLookStrip(1366.0, Enumerable.Range(0, 5).SelectMany(_ => exes).ToArray(), out _, out _);
			double length = edge == "Left" ? 768.0 : 1366.0;
			SavePng(bar.QaOne(length), P("crowded-" + edge.ToLowerInvariant()));
			(Rect island, _, _) = bar.QaIslands();
			(double a, double b) = edge == "Left" ? (island.Top, island.Bottom) : (island.Left, island.Right);
			Check("crowded-" + edge.ToLowerInvariant(), a >= 0.0 && b <= length && Math.Abs(a - (length - b)) <= 1.0 && bar.QaMore, $"{a:0.#} to {b:0.#} of {length:0}, the rest behind the arrow={bar.QaMore}");
			bar.Close();
		}
		ShellStyle.ForTest = null;
		SettingsStore.DiagnosticsOverride = null;
		File.WriteAllLines(Path.Combine(outDir, "one.txt"), lines);
		return bad == 0 ? 0 : 1;
	}

	// (like Over, for a strip that may stand upright)
	private static byte[] OverAt(BitmapSource desk, BitmapSource strip, int x, int y)
	{
		CroppedBitmap part = new CroppedBitmap(new FormatConvertedBitmap(desk, PixelFormats.Bgra32, null, 0.0), new Int32Rect(x, y, strip.PixelWidth, strip.PixelHeight));
		return Over(part, strip, 0);
	}
}

public partial class TaskbarWindow
{
	internal double QaThick => HeightPx;

	internal bool QaMore => TaskOverflowButton.Visibility == Visibility.Visible;

	// What lies behind the arrow: this program's own sign and two more, the mouse over the first and the second pressed.
	internal (bool Ok, string Note) QaBehindArrow(string png)
	{
		AppSettings s = SettingsStore.DiagnosticsOverride!;
		(string habit, List<string> shown, List<string> hidden) = (s.TrayAppIcons, s.TrayForceShown, s.TrayForceHidden);
		(s.TrayAppIcons, s.TrayForceShown, s.TrayForceHidden) = ("Hidden", new List<string>(), new List<string>());
		try
		{
			ApplyTaskbarSize();
			ApplyTaskbarColor();
			string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
			QaTrayIcons(Environment.ProcessPath!, win + "\\regedit.exe", win + "\\System32\\charmap.exe");
			foreach (TrayAppIcon own in _overflowIcons.Take(1))
			{
				own.IsOwn = true;
			}
			ShowOwnSign();
			RimBorder panel = (RimBorder)OverflowPopup.Child;
			panel.Background = new SolidColorBrush(Daylight.On ? Color.FromRgb(0xEE, 0xEA, 0xE6) : Color.FromRgb(0x2B, 0x29, 0x27));
			for (int pass = 0; pass < 2; pass++)
			{
				panel.Measure(new Size(400.0, 200.0));
				panel.Arrange(new Rect(panel.DesiredSize));
				panel.UpdateLayout();
				Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
			}
			List<Border> lit = new List<Border>();
			for (int i = 0; i < OverflowHost.Items.Count; i++)
			{
				Button b = (Button)VisualTreeHelper.GetChild(OverflowHost.ItemContainerGenerator.ContainerFromIndex(i), 0);
				lit.Add((Border)b.Template.FindName("Bd", b));
			}
			lit[0].Background = (Brush)panel.FindResource("TB.GlyphHover");
			lit[1].Background = (Brush)panel.FindResource("TB.GlyphPressed");
			panel.UpdateLayout();
			if (QaShot.Taken(panel, panel.ActualWidth, panel.ActualHeight))
			{
				return (true, "");
			}
			DrawingVisual v = new DrawingVisual();
			using (DrawingContext d = v.RenderOpen())
			{
				d.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x14)), null, new Rect(0.0, 0.0, panel.ActualWidth + 24.0, panel.ActualHeight + 24.0));
				d.DrawRectangle(new VisualBrush(panel) { Stretch = Stretch.None }, null, new Rect(12.0, 12.0, panel.ActualWidth, panel.ActualHeight));
			}
			RenderTargetBitmap r = new RenderTargetBitmap((int)((panel.ActualWidth + 24.0) * 4.0), (int)((panel.ActualHeight + 24.0) * 4.0), 384.0, 384.0, PixelFormats.Pbgra32);
			r.Render(v);
			PngBitmapEncoder file = new PngBitmapEncoder();
			file.Frames.Add(BitmapFrame.Create(r));
			using (FileStream to = File.Create(png))
			{
				file.Save(to);
			}
			bool ok = lit.All(b => Math.Abs(b.ActualWidth - b.ActualHeight) < 0.1 && b.ActualWidth >= 28.0 && b.CornerRadius.TopLeft <= b.ActualHeight * 0.34) && _overflowIcons[0].Image is BitmapSource sign && sign.PixelWidth == _trayAppPx;
			return (ok, string.Join(" ", lit.Select(b => $"{b.ActualWidth:0.#}x{b.ActualHeight:0.#} r{b.CornerRadius.TopLeft:0.#}")) + $" panel {panel.ActualWidth:0.#}x{panel.ActualHeight:0.#}");
		}
		finally
		{
			(s.TrayAppIcons, s.TrayForceShown, s.TrayForceHidden) = (habit, shown, hidden);
			QaTrayIcons();
		}
	}

	// This bar laid out at a length along its edge, on nothing.
	internal BitmapSource QaOne(double length)
	{
		ApplyBarButtons();
		ApplyTaskbarSize();
		ApplyTaskbarColor();
		(double w, double h) = IsVertical ? (HeightPx, length) : (length, HeightPx);
		(base.Width, base.Height) = (w, h);
		FrameworkElement root = (FrameworkElement)base.Content;
		for (int pass = 0; pass < 4; pass++)
		{
			root.Measure(new Size(w, h));
			root.Arrange(new Rect(0.0, 0.0, w, h));
			root.UpdateLayout();
			ReflowAppStrip();
		}
		root.UpdateLayout();
		ApplyBarSurface();
		RenderTargetBitmap rtb = new RenderTargetBitmap((int)w, (int)h, 96.0, 96.0, PixelFormats.Pbgra32);
		rtb.Render(root);
		return rtb;
	}
}
