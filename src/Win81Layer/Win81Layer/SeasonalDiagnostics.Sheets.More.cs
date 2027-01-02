#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Path = System.IO.Path;

namespace Win81Layer;

// --appstest <folder> styles more: the second half of the surfaces, on sheets of their own. What opens from the surfaces of the
// first half (the lists of a right click, Start's own menus, an open volume panel), a bar at the side, Quick Search, the
// controls one by one with their states, and the windows that share the frame, the colours and the controls.
internal static partial class SeasonalDiagnostics
{
	// How a surface gets on the sheet: At names the next ones, Put lays one out by itself, Show shows a window off the screen.
	private sealed record Laying(Action<string, Action> As, Action<string[]> At, Action<string, FrameworkElement, double, double> Put, Action<string, Window, Action?> Show);

	private static void SheetMore(AppsDiagnostics.Test t, Laying on, string[] exes)
	{
		AppSettings s = SettingsStore.DiagnosticsOverride!;
		StyleKind kind = ShellStyle.Now;
		const double Free = double.NaN;

		// Whether a window off the screen gets active depends on what the user does just then, and its frame shows it. So it is
		// told that it is, or is not, which changes nothing for the windows on the screen; and no cursor blinks in it.
		static void Front(Window w, bool front)
		{
			SendMessageW(new System.Windows.Interop.WindowInteropHelper(w).Handle, 0x6, front ? 1 : 0, 0);
			System.Windows.Input.Keyboard.ClearFocus();
		}
		void Shown(string what, Window w, Action? then, bool front = true) => on.Show(what, w, () =>
		{
			then?.Invoke();
			Front(w, front);
		});

		// Icons and small pictures come when they are read: nothing is taken before the window has looked the same for a while.
		void Still(FrameworkElement e)
		{
			byte[] last = Array.Empty<byte>();
			for (int i = 0, same = 0; i < 40 && same < 8; i++)
			{
				t.Rest(150);
				e.UpdateLayout();
				int w = Math.Max(1, (int)e.ActualWidth), h = Math.Max(1, (int)e.ActualHeight);
				RenderTargetBitmap r = new RenderTargetBitmap(w, h, 96.0, 96.0, PixelFormats.Pbgra32);
				r.Render(e);
				byte[] now = new byte[w * h * 4];
				r.CopyPixels(now, w * 4, 0);
				same = now.AsSpan().SequenceEqual(last) ? same + 1 : 0;
				last = now;
			}
		}
		string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows), photo = Path.Combine(win, "Web", "Screen", "img102.jpg");

		// ----- what opens from the bar
		TaskbarWindow bar = new TaskbarWindow(ShellStyle.Mac ? BarRole.Menu : BarRole.Whole) { Left = -4000.0, Top = -4000.0, Width = 1920.0, Height = 40.0 };
		bar.Show();
		bar.QaLookStrip(1920.0, exes, out _, out _);   // (it gets its colours with that, as when the shell makes one)
		on.As("network-menu", () =>
		{
			on.At(new[] { "", "network-menu" });
			bar.QaRenderNetworkFlyout("", new NetState81(NetKind.Ethernet, "Ethernet", 0, Internet: true), QaLocalNet, "", 376.0, 444.0, commandScreenshotPath: "menu");
		});
		on.As("volume-open", () =>
		{
			on.At(new[] { "volume-open", "volume-menu" });
			bar.QaRenderSoundFlyout("", expandInputs: true, expandApps: true, qaSessionIcon: GlyphIcon(Colors.White), probes: false, manyDevices: true, commandScreenshotPath: "menu");
		});
		bar.Close();
		on.As("bar-left", () =>
		{
			(string was, bool joined) = (s.TaskbarPosition, s.BarsJoined);
			(s.TaskbarPosition, s.BarsJoined) = ("Left", ShellStyle.Mac);
			try
			{
				TaskbarWindow b = new TaskbarWindow(ShellStyle.Mac ? BarRole.One : BarRole.Whole) { Left = -4000.0, Top = -4000.0, Width = 70.0, Height = 900.0 };
				b.Show();
				b.QaLookStrip(900.0, exes, out _, out _);
				b.QaFront("Notepad");
				FrameworkElement root = (FrameworkElement)b.Content;
				b.UpdateLayout();
				on.At(new[] { "bar-left" });
				QaShot.Take!(root, root.ActualWidth, root.ActualHeight);
				b.Close();
			}
			finally
			{
				(s.TaskbarPosition, s.BarsJoined) = (was, joined);
			}
		});

		// ----- menus
		void Menu(string what, ContextMenu menu)
		{
			TaskbarContextMenu.PrepareForInstantOpen(menu);
			on.At(new[] { what });
			QaShot.Take!(menu, menu.ActualWidth, menu.ActualHeight);
		}
		AppEntry one = new AppEntry { Name = "Notepad", LaunchPath = exes[1], Icon = AppInventory.LoadIcon(exes[1], 48), TileBrush = Brushes.Transparent };
		if (kind != StyleKind.Windows81)
		{
			on.As("start-menus", () =>
			{
				Win7StartMenu start = new Win7StartMenu(() => new List<AppEntry> { one }, delegate { });
				start.QaLook("main");
				foreach ((string name, ContextMenu menu) in start.QaMenus(one))
				{
					Menu("start-menu-" + name, menu);
				}
			});
		}
		on.As("field-menu", () =>
		{
			ContextMenu menu = new ContextMenu { Style = (Style)Application.Current.FindResource("Metro81.ContextMenu") };
			foreach ((string word, string key, bool can) in new[] { ("Undo", "Ctrl+Z", false), ("", "", false), ("Cut", "Ctrl+X", true), ("Copy", "Ctrl+C", true), ("Paste", "Ctrl+V", true), ("", "", false), ("Select all", "Ctrl+A", true) })
			{
				menu.Items.Add(word.Length == 0 ? new Separator() : Worded(word == "Copy" ? new QaHighlightedItem() : new MenuItem(), word, key, can));
			}
			Menu("field-menu", menu);

			static MenuItem Worded(MenuItem row, string word, string key, bool can)
			{
				(row.Header, row.InputGestureText, row.IsEnabled, row.Style) = (word, key, can, (Style)Application.Current.FindResource("Metro81.MenuItem"));
				return row;
			}
		});

		// ----- the controls
		on.As("controls", () => on.Put("controls", SheetControls(), 620.0, Free));
		on.As("tip", () => on.Put("tip", new ToolTip { Style = (Style)Application.Current.FindResource("Metro81.ToolTip"), Content = "Notepad" }, Free, Free));

		// ----- Quick Search
		if (Look.Premium)
		{
			on.As("search", () =>
			{
				string D(int i) => i % 3 == 0 ? $@"D:\Work\Clients\Word {i}" : i % 3 == 1 ? $@"C:\Work\Word notes {i}.docx" : $@"C:\Windows\word{i}.dll";
				QuickSearch.Apps = (q, most) => q.StartsWith("word", StringComparison.OrdinalIgnoreCase) ? new[] { "Word", "WordPad" }.Select((n, i) => new AppEntry { Name = n, LaunchPath = exes[i + 1], TileBrush = Brushes.Transparent }).Take(most).ToList() : new List<AppEntry>();
				QuickSearch.QaFind = q => new FileNames.Found(Enumerable.Range(1, 12).Select(i => new FileNames.Hit(D(i), Path.GetFileName(D(i)), i % 3 == 0, 900 - i)).ToList(), 2439, 5.0);
				QuickSearchWindow.QaStill = true;
				QuickSearchWindow w = new QuickSearchWindow { Left = -4000.0, Top = -4000.0, ShowActivated = false };
				try
				{
					w.QaEnter(-4000, -4000, null);
					w.Show();
					foreach ((string name, string text) in new[] { ("search-empty", ""), ("search-words", "word") })
					{
						w.QaType(text);
						t.Rest(120);
						w.QaSettle();
						Still((FrameworkElement)w.QaView);
						w.QaSettle();   // (its sign goes round as long as it looks)
						w.UpdateLayout();
						on.At(new[] { name });
						QaShot.Take!(w.QaView, w.ActualWidth, w.ActualHeight);
					}
				}
				finally
				{
					w.Close();
					QuickSearchWindow.QaStill = false;
					(QuickSearch.Apps, QuickSearch.QaFind) = (null, null);
				}
			});
		}

		// ----- windows
		on.As("settings-appearance", () =>
		{
			PcSettingsWindow hub = new PcSettingsWindow(null!) { Left = -6000.0, Top = -6000.0, ShowActivated = false, ShowInTaskbar = false };
			on.At(new[] { "settings-appearance" });
			hub.QaRender("", "appearance", 1100.0, 760.0);
			hub.Close();
		});
		bool glass = kind is StyleKind.Mac or StyleKind.Windows11 or StyleKind.Windows7;
		FilesLook.ForTest = kind;
		WindowGlass.Qa = kind == StyleKind.Mac;
		try
		{
			on.As("notes", () =>
			{
				NotesWindow w = NotesWindow.ForTest(kind, glass, restore: false);
				(w.Width, w.Height) = (760.0, 420.0);
				Shown("notes", w, null);
				w = NotesWindow.ForTest(kind, glass, restore: false);
				(w.Width, w.Height) = (760.0, 200.0);
				Shown("notes-behind", w, null, front: false);
			});
			on.As("run", () =>
			{
				string was = RunPast.Key;
				RunPast.Key = @"Software\Alchemy\none";   // (nobody's own commands on a picture; the key is not there and is not made)
				try
				{
					RunWindow w = new RunWindow(kind, glass);
					Shown("run", w, () => Still((FrameworkElement)w.Content));
				}
				finally
				{
					RunPast.Key = was;
				}
			});
			on.As("find-files", () =>
			{
				SeekWindow w = new SeekWindow("report", kind, glass, Path.Combine(t.Out, "none"), Array.Empty<char>()) { Width = 900.0, Height = 420.0 };
				Shown("find-files", w, () => Still((FrameworkElement)w.Content));
			});
			on.As("photos", () =>
			{
				PhotosWindow w = new PhotosWindow(photo, kind, glass) { Width = 760.0, Height = 480.0 };
				Shown("photos", w, () => Still((FrameworkElement)w.Content));
			});
			on.As("player", () => Shown("player", new PlayWindow(Array.Empty<string>(), kind, glass, engine: false) { Width = 760.0, Height = 440.0 }, null));
		}
		finally
		{
			WindowGlass.Qa = false;
			FilesLook.ForTest = null;
		}
		on.As("activity", () =>
		{
			FrameworkElement list = ActivityWindow.QaPicture(MadeUp(), null, @"C:\Apps\Browser.exe", 900.0, 520.0, out _);
			foreach (TextBlock foot in Below<TextBlock>(list).Where(b => b.Text.Contains("  on for ", StringComparison.Ordinal)))
			{
				foot.Text = System.Text.RegularExpressions.Regex.Replace(foot.Text, "on for [^·]*", "on for 3 h 20 min  ");   // (how long this PC is on)
			}
			on.Put("activity", list, 900.0, 520.0);
			on.Put("activity-signin", ActivityWindow.QaPicture(MadeUp(), MadeUpStarts(), null, 760.0, 440.0, out _, MadeUpLastStarts()), 760.0, 440.0);
		});
		on.As("about", () =>
		{
			AboutWindow w = new AboutWindow();
			w.Put(new[] { ("Processor", "Intel Core i7-14700K"), ("Graphics", "GeForce RTX 4070"), ("Memory", "32 GB"), ("Startup disk", "Windows (C:), 412 GB free of 931 GB"), ("Displays", "2560 \u00d7 1440, 165 Hz"), ("Windows", "25H2 \u00b7 build 26200") });
			foreach (TextBlock name in Below<TextBlock>(w).Where(b => b.Text == SystemInfo.PcName))
			{
				name.Text = "Studio PC";
			}
			Shown("about", w, null);
		});
		on.As("quick-look", () =>
		{
			foreach ((string name, string file) in new[] { ("quick-look-picture", photo), ("quick-look-folder", Path.GetDirectoryName(photo)!) })
			{
				QuickLookWindow w = new QuickLookWindow();
				w.Put(QuickLookFile.Read(file, CancellationToken.None), new Rect(0.0, 0.0, 900.0, 600.0));
				FrameworkElement inside = (FrameworkElement)w.Content;
				Brush? body = w.Background;
				w.Content = null;
				(double wide, double high) = (w.Width, w.Height);
				System.Windows.Documents.TextElement.SetFontFamily(inside, w.FontFamily);
				System.Windows.Documents.TextElement.SetForeground(inside, w.Foreground);
				on.Put(name, new Border { Background = body, Child = inside }, wide, high);
				w.Close();
			}
		});
		on.As("widget-gallery", () =>
		{
			WidgetGallery g = new WidgetGallery(System.Windows.Forms.Screen.PrimaryScreen!);
			g.Pick(WidgetKind.Find("calendar")!);
			FrameworkElement inside = (FrameworkElement)g.Content;
			Brush? body = g.Background;
			g.Content = null;
			on.Put("widget-gallery", new Border { Background = body, Child = inside }, WidgetGallery.WideDip, WidgetGallery.HighDip);
			g.Close();
		});
		on.As("snap", () =>
		{
			System.Drawing.Rectangle area = new System.Drawing.Rectangle(0, 0, 1920, 1040);
			Brush body = new SolidColorBrush(TaskbarTheme.ChromeColor());
			SnapStrip strip = new SnapStrip(SnapPlaces.For(area, 1.0)) { Hot = (3, 1) };
			on.Put("snap-bar", new Border { Background = body, Padding = new Thickness(14.0), Child = strip }, SnapBar.WidthFor(strip.Layouts.Count), SnapBar.HeightDip);
			List<(nint, string)> some = new List<(nint, string)> { (0, "Inbox - Mail"), (0, "Quarterly plan - Editor"), (0, "Music") };
			SnapPicker picker = new SnapPicker(new SnapLayouts(), area, 1.0, SnapPlaces.For(area, 1.0)[0], 0, 0, some);
			on.Put("snap-picker", new Border { Background = body, Child = picker.Build(some, 700.0, 400.0) }, 700.0, 400.0);
			picker.Close();
		});
		on.As("old-dialog", () =>
		{
			// (the frame of the older dialogs is a template round their content, so the whole window is taken)
			OldDialog w = new OldDialog();
			t.Show(w);
			Front(w, true);
			FrameworkElement all = (FrameworkElement)VisualTreeHelper.GetChild(w, 0);
			w.UpdateLayout();
			on.At(new[] { "old-dialog" });
			QaShot.Take!(all, w.ActualWidth, w.ActualHeight);
			w.Close();
		});
	}

	// The frame of the older dialogs with the body of one of them, which asks nobody for anything.
	private sealed class OldDialog : Win81Window
	{
		internal OldDialog()
		{
			(Title, Width, Height, MinWidth, MinHeight) = ("Places", 900.0, 520.0, 420.0, 400.0);
			SetBody(new MetroPlaceSearchView(PlaceSearchService.Shared, _ => false, Color.FromRgb(166, 45, 20), useSettingsAppearance: true));
		}
	}

	// Every control of Metro81.Controls.xaml: at rest, under the mouse, off, on.
	private static FrameworkElement SheetControls()
	{
		Style Of(string name) => (Style)Application.Current.FindResource("Metro81." + name);
		StackPanel rows = new StackPanel();
		void Row(params FrameworkElement[] parts)
		{
			WrapPanel row = new WrapPanel { Margin = new Thickness(0.0, 0.0, 0.0, 10.0) };
			foreach (FrameworkElement e in parts)
			{
				e.Margin = new Thickness(0.0, 0.0, 12.0, 0.0);
				e.VerticalAlignment = VerticalAlignment.Center;
				row.Children.Add(e);
			}
			rows.Children.Add(row);
		}
		FrameworkElement[] States(Func<Control> make) => new[] { "", "over", "off" }.Select(state =>
		{
			Control c = make();
			c.IsEnabled = state != "off";
			if (state == "over")
			{
				TaskbarWindow.PretendMouseOver(c);
			}
			return (FrameworkElement)c;
		}).ToArray();
		foreach (string b in new[] { "Button", "AccentButton", "LinkButton", "NavButton", "FieldButton" })
		{
			Row(States(() => new Button { Style = Of(b), Content = b is "NavButton" ? new TextBlock { Text = "\uE112", FontFamily = new FontFamily("Segoe UI Symbol") } : b is "FieldButton" ? new TextBlock { Text = "\uE10A", FontFamily = new FontFamily("Segoe UI Symbol") } : "Choose" }));
		}
		Row(States(() => new CheckBox { Style = Of("CheckBox"), Content = "Bold", IsChecked = true }).Concat(States(() => new CheckBox { Style = Of("CheckBox"), Content = "Bold" })).ToArray());
		Row(States(() => new RadioButton { Style = Of("RadioButton"), Content = "Left", IsChecked = true }).Concat(States(() => new RadioButton { Style = Of("RadioButton"), Content = "Right" })).ToArray());
		foreach (string b in new[] { "ToggleSwitch", "ToggleSwitch.Mac", "ToggleSwitch.Compact", "CheckBox.Aero" })
		{
			Row(States(() => new ToggleButton { Style = Of(b), IsChecked = true }).Concat(States(() => new ToggleButton { Style = Of(b) })).ToArray());
		}
		Row(States(() => new TextBox { Style = Of("TextBox"), Text = "Some words", Width = 160.0 }));
		Row(States(() => new PasswordBox { Style = Of("PasswordBox"), Password = "secret", Width = 160.0 }));
		Row(States(() =>
		{
			ComboBox c = new ComboBox { Style = Of("ComboBox"), Width = 160.0 };
			c.Items.Add(new ComboBoxItem { Content = "Bottom" });
			c.SelectedIndex = 0;
			return c;
		}));
		Row(States(() => new Slider { Style = Of("Slider"), Width = 160.0, Maximum = 100.0, Value = 40.0 }));
		Row(States(() => new ProgressBar { Style = Of("ProgressBar"), Width = 160.0, Maximum = 100.0, Value = 40.0 }).Take(1).ToArray());
		Row(new ScrollBar { Style = Of("ScrollBar"), Height = 120.0, Orientation = Orientation.Vertical, Maximum = 100.0, ViewportSize = 40.0, Value = 30.0 }, Listed());
		Border body = new Border { Padding = new Thickness(16.0, 16.0, 4.0, 6.0), Child = rows };
		body.SetResourceReference(Border.BackgroundProperty, "Metro81.Surface");
		return body;

		FrameworkElement Listed()
		{
			StackPanel list = new StackPanel { Width = 200.0 };
			foreach ((string word, bool on) in new[] { ("Bottom", false), ("Top", true) })
			{
				list.Children.Add(new ComboBoxItem { Content = word, Style = Of("ComboBoxItem"), IsSelected = on });
				list.Children.Add(new ListBoxItem { Content = word, Style = Of("ListBoxItem"), IsSelected = on });
			}
			list.Children.Add(new QaHighlightedComboItem { Content = "Left", Style = Of("ComboBoxItem") });
			list.SetResourceReference(Panel.BackgroundProperty, "Metro81.Surface");
			return list;
		}
	}
}

public sealed partial class Win7StartMenu
{
	// Start's own menus, as they are when they open.
	internal IEnumerable<(string Name, ContextMenu Menu)> QaMenus(AppEntry a)
	{
		foreach ((string name, ContextMenu menu) in new[] { ("power", BuildPowerMenu()), ("program", BuildItemMenu(a, isRecent: false)), ("empty", BuildEmptyAreaMenu()), ("search", BuildEditMenu()) })
		{
			PrepareChildMenu(menu);
			yield return (name, menu);
		}
	}
}
