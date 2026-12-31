#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Win81Layer;

// --pchubtest <folder> styles: PC settings and the launcher's other windows as each style draws them. The rounded styles in a
// plain run, Windows 8.1 and 7 in one started with WIN81LAYER_LOOK=classic. Offscreen, nothing is written.
internal static partial class PcHubDiagnostics
{
	private static void StyleChecks()
	{
		StyleKind[] kinds = Look.Premium ? new[] { StyleKind.Mac, StyleKind.Windows11 } : new[] { StyleKind.Windows81, StyleKind.Windows7 };
		string[] pages = { "home", "appearance", "taskbar", "start", "launcher", "modes", "displays/evening" };
		foreach (StyleKind kind in kinds)
		{
			foreach (bool dark in new[] { true, false })
			{
				string name = kind + (dark ? "-dark" : "-light");
				AppSettings s = NormalSettings();
				(s.MenuBar, s.TaskbarEnabled) = (kind == StyleKind.Mac, true);
				s.Win7StartMenuEnabled = kind != StyleKind.Windows81;
				(s.HotCornersEnabled, s.EdgeCharms, s.SwitcherEdgeReveal, s.PcSettingsFullScreen, s.Win81Wallpaper) = (kind == StyleKind.Windows81, kind == StyleKind.Windows81, false, false, false);
				s.DesktopCompositionMode = kind == StyleKind.Windows7 ? "windows7-aero" : kind == StyleKind.Windows81 ? "windows81" : "native";
				SettingsStore.DiagnosticsOverride = s;
				ShellTheme.ForceForTest(dark);
				ShellStyle.ForTest = null;
				Check("style-" + name, ShellStyle.Now == kind, $"the settings say {ShellStyle.Now}");
				ShellStyle.ForTest = kind;
				PcSettingsWindow w = NewWindow();
				try
				{
					Show(w);
					foreach (string page in dark ? pages : new[] { "home", "mouse", "appearance", "taskbar" })
					{
						w.QaRender(Path.Combine(_out, name + "-" + page.Replace('/', '-') + ".png"), page, 980.0, 760.0);
						if (dark)
						{
							w.QaRenderTall(Path.Combine(_out, name + "-" + page.Replace('/', '-') + "-tall.png"), page, 748.0);
						}
					}
					if (dark)
					{
						Rows(w, kind, s);
					}
				}
				finally
				{
					w.Close();
				}
				Others(name);
			}
		}
		ShellStyle.ForTest = null;
	}

	// What each style leaves out of the pages, that a search still leads there, and the words for the bar.
	private static void Rows(PcSettingsWindow w, StyleKind kind, AppSettings s)
	{
		string[] only81 = { "taskbar.hotcorners", "taskbar.edgecharms", "taskbar.switcheredge", "taskbar.screenshot", "appearance.wallpaper81", "frames.caption" };
		bool all = only81.All(id => ShellStyle.Fits(id, s) == (kind == StyleKind.Windows81));
		bool tiles = ShellStyle.Fits("start.tiles", s) == (kind == StyleKind.Windows81), dock = ShellStyle.Fits("taskbar.lock", s) == (kind != StyleKind.Mac) && ShellStyle.Fits("taskbar.menubarstays", s) == (kind == StyleKind.Mac);
		Check("rows-" + kind, all && tiles && dock, $"edges={all} tiles={tiles} bar={dock}");
		w.Navigate("taskbar", null, push: false);
		w.QaSettle();
		bool shown = w.QaRowElement("taskbar.hotcorners") != null;
		w.Navigate("taskbar", "taskbar.hotcorners", push: false);
		w.QaSettle();
		bool found = w.QaRowElement("taskbar.hotcorners") != null;
		Check("rows-reached-" + kind, shown == (kind == StyleKind.Windows81) && found, $"on the page={shown}, when asked for={found}");
		string title = HubCatalog.Title("taskbar.autohide"), windows = HubCatalog.Title("taskbar.windows");
		Check("words-" + kind, title.Contains("dock", StringComparison.OrdinalIgnoreCase) == (kind == StyleKind.Mac) && !windows.Contains("dock", StringComparison.OrdinalIgnoreCase), title + " / " + windows);
	}

	// The other windows with a bar of their own, the lock screen and the icon of the settings.
	private static void Others(string name)
	{
		List<string> bad = new List<string>();
		void Shot(string what, Func<(FrameworkElement Root, double W, double H, Action Done)> make)
		{
			try
			{
				(FrameworkElement root, double wide, double high, Action done) = make();
				root.Measure(new Size(wide, high));
				root.Arrange(new Rect(0.0, 0.0, wide, high));
				root.UpdateLayout();
				PcSettingsWindow.SavePng(root, (int)wide, (int)high, Path.Combine(_out, name + "-" + what + ".png"));
				done();
			}
			catch (Exception ex)
			{
				bad.Add(what + ": " + ex.Message);
			}
		}
		Shot("news", () =>
		{
			NewsWindow n = new NewsWindow(diagnostics: true) { Left = -6000.0, Top = -6000.0, ShowActivated = false, ShowInTaskbar = false };
			n.Show();
			Pump();
			return ((FrameworkElement)n.Content, 640.0, 420.0, n.Close);
		});
		Shot("lock", () =>
		{
			LockWindow l = new LockWindow(primary: true);
			l.UpdateClock();
			return ((FrameworkElement)l.Content, 1280.0, 720.0, l.Close);
		});
		Shot("gear", () => (new Image { Source = PcSettingsWindow.BuildGearIcon(), Width = 64.0, Height = 64.0 }, 64.0, 64.0, delegate { }));
		Check("windows-" + name, bad.Count == 0, bad.Count == 0 ? "news, lock screen, icon" : string.Join("; ", bad));
	}
}
