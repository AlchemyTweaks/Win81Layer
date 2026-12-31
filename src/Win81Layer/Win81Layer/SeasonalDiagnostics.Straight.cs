#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace Win81Layer;

// QA (--looktest <folder> straight): whether things stand straight, measured on what is really drawn. Every button with only a
// sign: the sign is in its middle. The programs on the bar: equal steps, one line, the row in the middle of its body. Menus: one
// column of signs, one of words, rows of one height, the same room at both sides. Panels and pages: the same room left and right.
internal static partial class SeasonalDiagnostics
{
	private static int RunStraight(string outDir)
	{
		List<string> lines = new List<string>();
		int bad = 0;
		void Check(string name, bool ok, string note)
		{
			lines.Add((ok ? "PASS " : "FAIL ") + name + "  " + note);
			bad += ok ? 0 : 1;
		}
		string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
		string[] exes = new[] { "explorer.exe", "System32\\notepad.exe", "System32\\mspaint.exe", "System32\\cmd.exe", "regedit.exe", "System32\\Taskmgr.exe" }.Select(n => Path.Combine(win, n)).Where(File.Exists).ToArray();
		string folder = Path.Combine(outDir, "folder");
		Directory.CreateDirectory(Path.Combine(folder, "One"));
		File.WriteAllText(Path.Combine(folder, "two.txt"), "2");
		foreach (string style in Look.Premium ? new[] { "mac", "eleven" } : new[] { "eight", "seven" })
		{
			StyleKind kind = style switch { "mac" => StyleKind.Mac, "eleven" => StyleKind.Windows11, "eight" => StyleKind.Windows81, _ => StyleKind.Windows7 };
			AppSettings s = RestSettings(new AppSettings());
			s = ShellProfileManager.BuildDefaultsForTest(style switch { "mac" => ShellProfileIds.MacOS, "eleven" => ShellProfileIds.Windows11, "eight" => ShellProfileIds.Windows81, _ => ShellProfileIds.Windows7 }, s).ApplyTo(s);
			(s.SeasonalActive, s.ShellLook, s.MenuBar, s.TaskbarSize, s.TaskbarAlignment) = ("", Look.Premium ? "Premium" : "Classic", style == "mac", "Large", "Center");
			(s.ShowSearch, s.ShowTaskView, s.SearchPlace, s.SearchShape, s.ClockShowDate) = (true, true, "Dock", "Sign", true);
			SettingsStore.DiagnosticsOverride = s;
			SeasonalTheme.DiagnosticsOwnsWallpaper = false;
			ShellStyle.ForTest = kind;
			ShellTheme.ForceForTest(true);
			ShellTheme.SyncRest();
			DarkRest.Sync();
			TaskbarContextMenu.InvalidateTheme();
			TaskbarTheme.Invalidate();
			GlassBack.Reload();

			// ----- the bars
			foreach (BarRole role in style == "mac" ? new[] { BarRole.Menu, BarRole.Dock } : new[] { BarRole.Whole })
			{
				string n = style + "-" + role.ToString().ToLowerInvariant();
				TaskbarWindow bar = new TaskbarWindow(role) { Left = -4000.0, Top = -4000.0, Width = 1920.0, Height = role == BarRole.Menu ? 28.0 : 70.0 };
				bar.Show();
				bar.QaLookStrip(1920.0, exes, out _, out _);
				bar.QaFront("Notepad");
				bar.QaRedraw(1920.0, out _);
				FrameworkElement root = (FrameworkElement)bar.Content;
				Image[] apps = Everything(root).OfType<Image>().Where(i => i.IsVisible && i.Source != null && i.DataContext is PinnedTile && i.ActualWidth >= 16.0).ToArray();
				if (role != BarRole.Menu)
				{
					Rect[] at = apps.Select(a => Placed(a, root)).OrderBy(r => r.X).ToArray();
					double[] steps = at.Zip(at.Skip(1), (a, b) => b.X + b.Width / 2.0 - a.X - a.Width / 2.0).ToArray();
					Check(n + "-steps", at.Length >= 5 && steps.Max() - steps.Min() <= 1.0, $"{at.Length} programs, steps {string.Join(" ", steps.Select(x => x.ToString("0.#")))}");
					Check(n + "-one-line", at.Length > 0 && at.Max(r => r.Y + r.Height / 2.0) - at.Min(r => r.Y + r.Height / 2.0) <= 0.5, string.Join(" ", at.Select(r => (r.Y + r.Height / 2.0).ToString("0.#"))));
					(Rect app, Rect tray, bool shown) = bar.QaIslands();
					if (shown && app.Width > 10.0)
					{
						// what stands at the two ends of the row, with the room it keeps to the end of the body
						Rect[] ends = Everything(root).OfType<ButtonBase>().Where(b => b.IsVisible && b.ActualWidth > 12.0).Select(b => Placed(b, root)).Where(r => app.Contains(new Point(r.X + r.Width / 2.0, r.Y + r.Height / 2.0))).OrderBy(r => r.X).ToArray();
						Check(n + "-ends", ends.Length > 2 && Math.Abs((ends[0].Left - app.Left) - (app.Right - ends[^1].Right)) <= 1.0, ends.Length > 2 ? $"{ends[0].Left - app.Left:0.#} left, {app.Right - ends[^1].Right:0.#} right" : "no ends");
						Check(n + "-middle", Math.Abs((app.Left + app.Right) / 2.0 - 960.0) <= 1.0 || style != "mac", $"{(app.Left + app.Right) / 2.0:0.#}");
						double up = at.Average(r => r.Y + r.Height / 2.0) - (app.Top + app.Height / 2.0);
						Check(n + "-height", Math.Abs(up) <= 2.5, $"the row is {up:0.#} from the middle of its body");
					}
				}
				Signs(root, n, Check, role == BarRole.Dock);
				// the signs at the end of the bar: one line, and even steps from one to the next
				(string Name, Rect Ink)[] end = Everything(root).OfType<ButtonBase>().Where(b => b.IsVisible && b.ActualWidth is > 12.0 and < 60.0 && Placed(b, root).X > 1200.0 && bar.QaTrayRoot.IsAncestorOf(b)).Select(b => (b.Name.Length > 0 ? b.Name : b.GetType().Name, Ink(b) is { IsEmpty: false } i ? b.TransformToAncestor(root).TransformBounds(i) : Rect.Empty)).Where(x => !x.Item2.IsEmpty).OrderBy(x => x.Item2.X).ToArray();
				if (end.Length > 1)
				{
					double[] mid = end.Select(x => x.Ink.Y + x.Ink.Height / 2.0).ToArray(), room = end.Zip(end.Skip(1), (l, r) => r.Ink.X - l.Ink.Right).ToArray();
					Check(n + "-tray-line", mid.Max() - mid.Min() <= 1.25, string.Join(", ", end.Select((x, i) => $"{x.Name} {mid[i]:0.0}{(i < room.Length ? $" ({room[i]:0.0})" : "")}")));
				}

				// ----- the panels of the bar
				if (role != BarRole.Dock)
				{
					bar.QaRenderClockCalendar(Path.Combine(outDir, n + "-clock.png"), FlyoutSample);
					bar.QaRenderSoundFlyout(Path.Combine(outDir, n + "-volume.png"), probes: false);
					bar.QaRenderNetworkFlyout(Path.Combine(outDir, n + "-network.png"), QaNetState, QaLocalNet, "203.0.113.42", 376.0, 444.0);
					foreach (string panel in new[] { "ClockFlyoutRoot", "VolumeFlyoutRoot", "NetworkFlyoutRoot" })
					{
						if (bar.FindName(panel) is FrameworkElement p && p.ActualWidth > 50.0)
						{
							Signs(p, style + "-" + panel.Replace("FlyoutRoot", "").ToLowerInvariant(), Check);
							Sides(p, style + "-" + panel.Replace("FlyoutRoot", "").ToLowerInvariant(), Check);
						}
					}
				}
				bar.Close();
			}
			ActionCenter.QaMac = style == "mac";
			ActionCenter.QaRenderMetro(Path.Combine(outDir, style + "-actioncenter.png"), ActionCenterQaDevice.Laptop, currentTheme: true, outputs: new List<AudioDevice> { new AudioDevice { Id = "a", Name = "Speakers (one)", IsDefault = true } }, then: a =>
			{
				Signs((FrameworkElement)a.Content, style + "-actioncenter", Check);
				Sides((FrameworkElement)a.Content, style + "-actioncenter", Check);
			});

			// ----- the menus
			string sys = Environment.SystemDirectory;
			List<(string Name, ContextMenu Menu)> menus = new List<(string, ContextMenu)>
			{
				("bar", TaskbarContextMenu.Build(null!)), ("desktop", DesktopContextMenu.Build()),
				("file", FileContextMenu.Build(Path.Combine(folder, "two.txt"), false, null, delegate { })), ("folder", FileContextMenu.Build(Path.Combine(folder, "One"), true, null, delegate { })),
				("program", FileContextMenu.Build(Path.Combine(sys, "notepad.exe"), false, null, delegate { })), ("bin", FileContextMenu.Build(DesktopShell.RecycleBinItem, false, null, delegate { })),
				("several", FileContextMenu.Build(new DesktopPick("C:\\a.txt", false, new[] { "C:\\a.txt", "C:\\b.txt" }), delegate { }, delegate { }, delegate { }))
			};
			FilesWindow files = new FilesWindow(folder, null, 0L, kind, false) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -9000.0, Top = -9000.0, Width = 1100.0, Height = 700.0, ShowActivated = false, ShowInTaskbar = false };
			files.Show();
			Settle(250.0);
			files.QaList.Pick("two.txt", show: true);
			files.QaNewTab(FilePlace.Computer);
			Settle(200.0);
			files.QaCloseTab(1);
			Settle(200.0);
			foreach (string which in new[] { "ground", "search", "file" })
			{
				menus.Add(("files-" + which, files.QaMenu(which)));
			}
			foreach ((string name, ContextMenu menu) in menus)
			{
				Rows(menu, style + "-menu-" + name, Check);
			}

			// ----- the windows
			Signs((FrameworkElement)files.Content, style + "-files", Check);
			files.Close();
			ActivityWindow activity = new ActivityWindow("Programs") { WindowStartupLocation = WindowStartupLocation.Manual, Left = -9000.0, Top = -9000.0, Width = 1100.0, Height = 700.0, ShowActivated = false, ShowInTaskbar = false };
			((Window)activity).Show();
			Settle(400.0);
			Signs((FrameworkElement)activity.Content, style + "-activity", Check);
			activity.Close();
			PcSettingsWindow hub = new PcSettingsWindow(null!) { Left = -9000.0, Top = -9000.0, ShowActivated = false, ShowInTaskbar = false };
			foreach (string page in new[] { "home", "sound", "displays", "taskbar", "files", "modes", "appearance", "launcher" })
			{
				hub.QaRender(Path.Combine(outDir, style + "-settings-" + page + ".png"), page, 1100.0, 760.0);
				if (page == "sound")
				{
					// the fields with a sign at their end, as they are while someone writes in them
					TextBox[] fields = Everything((FrameworkElement)hub.Content).OfType<TextBox>().ToArray();
					foreach (TextBox f in fields)
					{
						f.Text = f.Text.Length > 0 ? f.Text : "Music";
						if (f.Template?.FindName("Clear", f) is ButtonBase clear)
						{
							(clear.Visibility, clear.Opacity) = (Visibility.Visible, 1.0);
						}
					}
					((FrameworkElement)hub.Content).UpdateLayout();
					foreach (TextBox f in fields.Where(x => x.Template?.FindName("Clear", x) is ButtonBase))
					{
						ButtonBase clear = (ButtonBase)f.Template.FindName("Clear", f);
						Rect c = Placed(clear, f);
						Check(style + "-field-sign", Math.Abs(c.Top - (f.ActualHeight - c.Bottom)) <= 1.0 && f.ActualWidth - c.Right <= 2.0, $"{f.ActualWidth:0}x{f.ActualHeight:0}, the sign's button {c.X:0.#},{c.Y:0.#} {c.Width:0.#}x{c.Height:0.#}");
					}
					RenderTargetBitmap shot = new RenderTargetBitmap(1100, 760, 96.0, 96.0, PixelFormats.Pbgra32);
					shot.Render((FrameworkElement)hub.Content);
					SavePng(shot, Path.Combine(outDir, style + "-fields.png"));
				}
				Signs((FrameworkElement)hub.Content, style + "-settings-" + page, Check);
				// what one changes in a row stands under what one changes in the row above it
				(string Name, double At)[] ends = Everything((FrameworkElement)hub.Content).Where(e => e is ComboBox || e is ToggleButton && e.TemplatedParent == null && e is not RadioButton && Math.Abs(e.Height - 28.0) < 0.1 && e.Width is 40.0 or 16.0)
					.Select(e => (AutomationProperties.GetName(e), Placed(e, (FrameworkElement)hub.Content) is Rect r && kind == StyleKind.Windows7 && e is ToggleButton ? r.Left : r.Right)).ToArray();
				string[] columns = ends.Select(e => Math.Round(e.At).ToString()).Distinct().ToArray();
				Check(style + "-settings-" + page + "-ends", columns.Length <= (kind == StyleKind.Windows7 ? 2 : 1), $"{ends.Length} at {string.Join(", ", columns)}{(columns.Length > 1 ? ": " + string.Join("; ", ends.Select(e => e.Name + " " + e.At.ToString("0.#"))) : "")}");
			}
			hub.Close();
		}
		ShellStyle.ForTest = null;
		SettingsStore.DiagnosticsOverride = null;
		File.WriteAllLines(Path.Combine(outDir, "straight.txt"), lines);
		return bad == 0 ? 0 : 1;
	}

	// ----- measuring

	private static List<FrameworkElement> Everything(DependencyObject root)
	{
		List<FrameworkElement> all = new List<FrameworkElement>();
		void Walk(DependencyObject d)
		{
			if (d is UIElement { Visibility: not Visibility.Visible } or UIElement { Opacity: < 0.05 })
			{
				return;
			}
			if (d is FrameworkElement e)
			{
				all.Add(e);
			}
			for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
			{
				Walk(VisualTreeHelper.GetChild(d, i));
			}
		}
		Walk(root);
		return all;
	}

	private static bool Within<T>(DependencyObject? d, DependencyObject root) where T : class
	{
		for (; d != null && d != root; d = VisualTreeHelper.GetParent(d))
		{
			if (d is T)
			{
				return true;
			}
		}
		return false;
	}

	private static Rect Placed(FrameworkElement e, Visual root) => e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize));

	// What is drawn of it, in its own measure; nothing when it is empty.
	private static Rect Ink(FrameworkElement e, double scale = 4.0)
	{
		int w = (int)Math.Ceiling(e.ActualWidth * scale), h = (int)Math.Ceiling(e.ActualHeight * scale);
		if (w < 2 || h < 2 || w > 6000 || h > 6000)
		{
			return Rect.Empty;
		}
		Vector from = VisualTreeHelper.GetOffset(e);   // a brush of an element draws it where it stands in its parent
		DrawingVisual v = new DrawingVisual();
		using (DrawingContext dc = v.RenderOpen())
		{
			dc.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(from.X, from.Y, e.ActualWidth, e.ActualHeight) }, null, new Rect(0.0, 0.0, e.ActualWidth, e.ActualHeight));
		}
		RenderTargetBitmap b = new RenderTargetBitmap(w, h, 96.0 * scale, 96.0 * scale, PixelFormats.Pbgra32);
		b.Render(v);
		byte[] dots = new byte[w * h * 4];
		b.CopyPixels(dots, w * 4, 0);
		(int x0, int y0, int x1, int y1) = (w, h, -1, -1);
		for (int y = 0; y < h; y++)
		{
			for (int x = 0; x < w; x++)
			{
				if (dots[(y * w + x) * 4 + 3] > 70)
				{
					(x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x), Math.Max(y1, y));
				}
			}
		}
		return x1 < 0 ? Rect.Empty : new Rect(x0 / scale, y0 / scale, (x1 - x0 + 1) / scale, (y1 - y0 + 1) / scale);
	}

	private static bool IsSign(string t) => t.Length > 0 && t.Length <= 2 && t[0] >= 0xE000 && t[0] <= 0xF8FF;

	// Every button that shows only a sign: it stands in the middle of the button.
	// (dock: the marks of the open programs stand under them, so all of them stand higher, but all by the same)
	private static void Signs(FrameworkElement root, string name, Action<string, bool, string> check, bool dock = false)
	{
		List<string> off = new List<string>();
		double? line = dock ? null : 0.0;
		int seen = 0;
		foreach (ButtonBase b in Everything(root).OfType<ButtonBase>())
		{
			if (b.ActualWidth is < 12.0 or > 90.0 || b.ActualHeight is < 12.0 or > 90.0)
			{
				continue;
			}
			FrameworkElement what = b;
			if (b is FilesButton f)
			{
				if (!f.QaOnlySign)
				{
					continue;
				}
			}
			else
			{
				FrameworkElement[] inside = Everything(b).Where(e => e != b).ToArray();
				if (inside.OfType<TextBlock>().Any(t => t.Text.Length > 0 && !IsSign(t.Text)))
				{
					continue;
				}
				FrameworkElement[] drawn = inside.Where(e => e is TextBlock { Text.Length: > 0 } or Shape or Image { Source: not null } || e.GetType().Name == "MetroDirectionalArrow").Where(e => e.ActualWidth >= 3.0 && e.ActualHeight >= 3.0 && e.ActualWidth < b.ActualWidth - 1.0).ToArray();
				if (drawn.Length != 1)
				{
					continue;
				}
				what = drawn[0];
			}
			Rect ink = Ink(what);
			if (ink.IsEmpty)
			{
				continue;
			}
			seen++;
			Rect at = what == b ? ink : what.TransformToAncestor(b).TransformBounds(ink);
			double x = at.X + at.Width / 2.0 - b.ActualWidth / 2.0, y = at.Y + at.Height / 2.0 - b.ActualHeight / 2.0;
			line ??= Math.Abs(y) <= 4.0 ? y : 0.0;
			if (Math.Abs(x) > 1.0 || Math.Abs(y - line.Value) > (dock ? 0.75 : 1.25))
			{
				string say = AutomationProperties.GetName(b);
				off.Add($"{(say.Length > 0 ? say : b.Name.Length > 0 ? b.Name : b.GetType().Name)} ({(what as TextBlock is { } t && t.Text.Length > 0 ? ((int)t.Text[0]).ToString("X4") : what.GetType().Name)}) {x:+0.0;-0.0;0},{y:+0.0;-0.0;0} in {b.ActualWidth:0}x{b.ActualHeight:0}");
			}
		}
		check(name + "-signs", off.Count == 0, $"{seen} seen{(off.Count > 0 ? ": " + string.Join("; ", off.Distinct()) : "")}");
	}

	// What goes nearly from side to side keeps the same room at both.
	private static void Sides(FrameworkElement root, string name, Action<string, bool, string> check)
	{
		List<string> off = new List<string>();
		int seen = 0;
		foreach (FrameworkElement e in Everything(root))
		{
			Brush? ground = e switch { Border b => b.Background, Panel p => p.Background, _ => null };
			if (Within<Slider>(e, root) || ground is null or SolidColorBrush { Color.A: < 8 } || e.ActualWidth < root.ActualWidth * 0.6 || e.ActualHeight < 2.0)
			{
				continue;
			}
			Rect r = Placed(e, root);
			seen++;
			if (Math.Abs(r.Left - (root.ActualWidth - r.Right)) > 1.0)
			{
				off.Add($"{(e.Name.Length > 0 ? e.Name : e.GetType().Name)} {r.Left:0.#} left, {root.ActualWidth - r.Right:0.#} right at {r.Top:0}");
			}
		}
		check(name + "-sides", off.Count == 0, $"{seen} seen{(off.Count > 0 ? ": " + string.Join("; ", off.Distinct()) : "")}");
	}

	// A menu: signs under signs, words under words, rows of one height, the same room above and below.
	private static void Rows(ContextMenu menu, string name, Action<string, bool, string> check)
	{
		TaskbarContextMenu.PrepareForInstantOpen(menu);
		MenuItem[] rows = Everything(menu).OfType<MenuItem>().ToArray();
		if (rows.Length == 0)
		{
			check(name, false, "no rows");
			return;
		}
		List<double> signs = new List<double>(), words = new List<double>(), heights = new List<double>(), up = new List<double>(), ends = new List<double>();
		List<string> off = new List<string>();
		foreach (MenuItem m in rows)
		{
			Rect row = Placed(m, menu);
			heights.Add(row.Height);
			foreach (FrameworkElement e in Everything(m))
			{
				if (e is ContentPresenter { Name: "IconHost" } host && host.ActualWidth > 4.0)
				{
					FrameworkElement? sign = Everything(host).FirstOrDefault(x => x is TextBlock or Image or Shape);
					Rect ink = sign == null ? Rect.Empty : Ink(sign);
					if (!ink.IsEmpty)
					{
						Rect at = sign!.TransformToAncestor(menu).TransformBounds(ink);
						signs.Add(at.X + at.Width / 2.0);
						double y = at.Y + at.Height / 2.0 - row.Y - row.Height / 2.0;
						up.Add(y);
						if (Math.Abs(y) > 1.5)
						{
							off.Add($"{m.Header}: sign {y:+0.0;-0.0}");
						}
					}
				}
				else if (e is TextBlock { Text.Length: > 0 } t && !IsSign(t.Text) && t.FontSize > 12.5 && t.Text == (m.Header as string)?.Replace("__", "_"))
				{
					words.Add(Placed(t, menu).X);
				}
				else if (e is System.Windows.Shapes.Path { Name: "Arrow" } a)
				{
					ends.Add(Placed(a, menu).Right);
				}
			}
		}
		// (the middle of the ink differs by what is drawn: the sign for a file is not as wide as that for a folder)
		double middle = signs.Count == 0 ? 0.0 : signs.OrderBy(x => x).ElementAt(signs.Count / 2);
		Rect first = Placed(rows[0], menu), last = Placed(rows[^1], menu);
		bool ok = off.Count == 0 && signs.All(x => Math.Abs(x - middle) <= 1.25) && (words.Count == 0 || words.Max() - words.Min() <= 0.5) && heights.Where(h => h > 29.0).Distinct().Count() <= 1 && (ends.Count == 0 || ends.Max() - ends.Min() <= 0.5)
			&& Math.Abs(first.Top - (menu.ActualHeight - last.Bottom)) <= 1.0 && Math.Abs(first.Left - (menu.ActualWidth - first.Right)) <= 1.0;
		check(name, ok, $"{rows.Length} rows of {string.Join("/", heights.Distinct().Select(h => h.ToString("0.#")))}, signs {(signs.Count == 0 ? "none" : $"{signs.Min():0.0}-{signs.Max():0.0}")}, words {(words.Count == 0 ? "none" : $"{words.Min():0.0}-{words.Max():0.0}")}, room {first.Top:0.#} above {menu.ActualHeight - last.Bottom:0.#} below, {first.Left:0.#} left {menu.ActualWidth - first.Right:0.#} right{(off.Count > 0 ? "; " + string.Join(", ", off) : "")}");
	}
}
