#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win81Layer;

public partial class PcSettingsWindow
{
	// ===== Safety =====

	private ScrollViewer SafetyPage()
	{
		AppSettings s = SettingsStore.Load();
		Pg pg = new Pg(this, "launcher/safety");
		pg.Header("When the screen shows nothing useful");
		pg.Add(ButtonRow("safety.rescue", "Open", delegate { Rescue.Open(); }, Rescue.Keys + " opens it any time, also with a black screen",
			"A page of its own on every screen, with seven ways out: the graphics driver, a safe resolution, the launcher, Windows' own desktop, Task Manager, a restart, and Windows recovery. It works with the number keys and says every choice aloud, so it can be used without seeing anything."));
		pg.Add(ToggleRow("safety.watch", s.RescueWatch, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.RescueWatch = on; });
		}, "After the start, after sleep and after a change of screens or driver the launcher looks once at the picture. Black on every screen, although the wallpaper is not black: the page opens by itself, and if nobody answers it starts the graphics driver again.", secondary: "Opens the page by itself"));
		pg.Add(ToggleRow("safety.voice", s.RescueVoice, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.RescueVoice = on; });
		}, "With the voice of Windows, on the page above. M turns it off and on there."));
		pg.Add(ToggleRow("safety.key", s.RescueKey, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.RescueKey = on; });
			Task.Run(() => OnSta(() => Rescue.KeepShortcut(on)));
		}, "A shortcut \"Alchemy Rescue\" in the Start menu. Windows itself opens it with the same keys, so they work also when the launcher hangs or is not there.", secondary: "A shortcut in the Start menu"));
		pg.Header("Before something changes");
		string? recovery = RecoveryState();
		if (recovery != null)
		{
			pg.Add(InfoRow("safety.recovery", recovery, recovery == "Ready" ? null : "Without it a PC that does not start has no repair menu"));
		}
		TextBlock? said = null;
		FrameworkElement point = ButtonRow("safety.point", "Make one now", delegate { MakePoint(t => { if (said != null) { said.Text = t; } }); }, "Before a driver or a larger change",
			"A restore point of Windows itself. Windows recovery can go back to it also when the PC does not start any more. Windows makes at most one a day.");
		said = point is Grid g ? FindSecondary(g) : null;
		pg.Add(point);
		pg.Add(ActionRow("safety.back", delegate { SettingsLink.Command("rstrui.exe", ""); }, "Windows' own list of restore points"));
		pg.Footnote("Already there without a choice: the launcher is looked after and started again when it stops, it starts with the bars and Start only after repeated trouble, and Ctrl+Alt+Shift+Backspace gives the desktop back to Windows at once.");
		return pg.Done();
	}

	// Windows keeps the state of its repair menu in a file that everybody may read.
	internal static string? RecoveryState()
	{
		try
		{
			string text = File.ReadAllText(Path.Combine(Environment.SystemDirectory, "Recovery", "ReAgent.xml"));
			Match m = Regex.Match(text, "<InstallState\\s+state=\"(\\d+)\"");
			return m.Success ? m.Groups[1].Value == "1" ? "Ready" : "Off" : null;
		}
		catch
		{
			return null;
		}
	}

	private static void OnSta(Action act)
	{
		System.Threading.Thread t = new System.Threading.Thread(() => act()) { IsBackground = true };
		t.SetApartmentState(System.Threading.ApartmentState.STA);
		t.Start();
	}

	// Windows' own command with administrator rights; 3 means that Windows kept the one of today.
	private void MakePoint(Action<string> say)
	{
		say("Windows is making it. This can take a minute.");
		Task.Run(delegate
		{
			string how;
			try
			{
				const string script = "$n=@(Get-ComputerRestorePoint -EA SilentlyContinue).Count; Checkpoint-Computer -Description 'Made with Alchemy Launcher' -RestorePointType MODIFY_SETTINGS -EA Stop -WA SilentlyContinue; if(@(Get-ComputerRestorePoint).Count -gt $n){exit 0}; exit 3";
				using Process? p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -NonInteractive -WindowStyle Hidden -Command \"" + script + "\"") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
				how = p == null ? "Windows did not start it." : !p.WaitForExit(240000) ? "Windows is still working on it." : p.ExitCode switch { 0 => "Done. It is in Windows' list.", 3 => "Windows already has one from the last 24 hours.", _ => "Not made. System Protection is probably off for this PC." };
			}
			catch (Exception ex)
			{
				how = ex is System.ComponentModel.Win32Exception { NativeErrorCode: 1223 } ? "Not made: Windows needs your permission for it." : ex.Message;
			}
			Logger.Log("Restore point: " + how);
			Dispatcher.BeginInvoke((Action)(() => say(how)));
		});
	}

	// ===== Desktop pictures =====

	private ScrollViewer PicturesPage()
	{
		Pg pg = new Pg(this, "appearance/pictures");
		pg.Header("Made for this screen");
		StackPanel host = new StackPanel();
		TextBlock said = new TextBlock { FontFamily = SegoeUi, FontSize = 12.0, Foreground = _pal.Ink2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0.0, 0.0, 0.0, 10.0), Text = "Nothing changes until you choose one, and your own picture can be put back." };
		AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);
		host.Children.Add(said);
		WrapPanel tiles = new WrapPanel { Margin = new Thickness(0.0, 0.0, -12.0, 0.0) };   // (the last of a row ends where the card does)
		List<Border> grounds = new List<Border>();
		host.SizeChanged += (_, e) =>
		{
			if (!e.WidthChanged)
			{
				return;
			}
			double room = e.NewSize.Width + 12.0;
			int across = Math.Max(1, (int)(room / 184.0));
			double wide = Math.Floor(room / across) - 18.0;
			foreach (Border b in grounds)
			{
				(b.Width, b.Height) = (wide, Math.Round(wide * 9.0 / 16.0));
			}
		};
		host.Children.Add(tiles);
		string now = SettingsStore.ReadOnlyDiagnostics ? "" : DesktopWallpaperApi.PathAt(System.Windows.Forms.Screen.PrimaryScreen!.Bounds) ?? "";
		Button back = null!;
		back = HubButton("Put my picture back", delegate { Work(OwnArt.PutBack); });
		back.Visibility = OwnArt.CanPutBack ? Visibility.Visible : Visibility.Collapsed;
		back.HorizontalAlignment = HorizontalAlignment.Left;
		void Work(Func<string> what)
		{
			tiles.IsEnabled = back.IsEnabled = false;
			said.Text = "One moment";
			Task.Run(delegate
			{
				string how;
				try
				{
					how = what();
				}
				catch (Exception ex)
				{
					how = ex.Message;
				}
				Dispatcher.BeginInvoke((Action)delegate
				{
					TaskbarWindow.RaiseTaskbarColorChanged();
					if (how.Length == 0)
					{
						RebuildCurrentPage();
					}
					else
					{
						tiles.IsEnabled = back.IsEnabled = true;
						said.Text = how;
					}
				});
			});
		}
		int px = DevicePixels(200.0), py = px * 9 / 16;
		foreach (OwnArt.Art art in OwnArt.All)
		{
			Border ground = new Border { Width = 166.0, Height = 166.0 * 9.0 / 16.0, CornerRadius = new CornerRadius(Look.Premium ? 7.0 : 0.0), Background = _pal.Field };
			grounds.Add(ground);
			Button tile = PictureTile(ground, art.Name, "Set as the desktop picture", OwnArt.IsOurs(now) && Path.GetFileName(now).StartsWith(art.Id + "-", StringComparison.OrdinalIgnoreCase));
			tile.Margin = new Thickness(0.0, 0.0, 12.0, 12.0);
			tile.Click += delegate { Work(() => OwnArt.Set(art)); };
			tiles.Children.Add(tile);
			ReadAsync(() => OwnArt.Picture(art, px, py), delegate(BitmapSource b) { ground.Background = new ImageBrush(b); });
		}
		host.Children.Add(back);
		pg.Add(CustomRow("appearance.pictures.all", host));
		pg.Footnote("Each picture is worked out for the size of your screen in a moment, so it is as sharp on any monitor and takes no space until you choose it.");
		return pg.Done();
	}
}
