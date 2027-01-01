using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

#nullable enable annotations

namespace Win81Layer;

// The launcher's own pages: Launcher (startup, shell takeover, performance, recovery, profiles), Desktop & taskbar,
// Start & search, and the Experiments and Diagnostics drill-ins. Every row persists through SettingsStore.Update and
// applies live through the same static side effects and App.ApplyXxx hooks as the tray menu and the taskbar menu.
public sealed partial class PcSettingsWindow
{
	private TextBlock? _shellProfileStatus;

	private ScrollViewer LauncherPage()
	{
		AppSettings s = SettingsStore.Load();
		Pg pg = new Pg(this, "launcher");
		pg.Header("Style");
		pg.Add(ProfileTilesRow());
		ISettingsWorld world = SettingsWorld.Current;
		pg.Header("Startup");
		ToggleButton? logonToggle = null;
		FrameworkElement logon = ToggleRow("launcher.logon", false, delegate(bool on)
		{
			_logonTaskCached = on;
			Task.Run(delegate
			{
				try
				{
					if (world.SetLogonTask(on))
					{
						SettingsStore.Update(delegate(AppSettings x) { x.RunFirstTask = on; });
					}
					else
					{
						_logonTaskCached = null;
					}
				}
				catch (Exception ex)
				{
					Logger.Log("PC settings: logon task: " + ex.Message);
				}
			});
		}, Brand.Name + " starts by itself when you sign in: a task of your account, which also starts it again if it ever stops.");
		logonToggle = Descendants<ToggleButton>(logon).FirstOrDefault();
		if (logonToggle != null)
		{
			logonToggle.IsEnabled = false;
			ToggleButton t = logonToggle;
			// schtasks takes up to seconds: read once per window, off the UI thread
			if (_logonTaskCached.HasValue)
			{
				SetQuiet(t, _logonTaskCached.Value);
				t.IsEnabled = true;
			}
			else
			{
				ReadAsync(world.ReadLogonTask, delegate(bool on)
				{
					_logonTaskCached = on;
					SetQuiet(t, on);
					t.IsEnabled = true;
				});
			}
		}
		pg.Add(logon);
		bool bootStub = world.ReadBootStub();
		FrameworkElement bootCover = ToggleRow("launcher.bootcover", s.BootCover && bootStub, delegate(bool on)
		{
			HubSettings.Update(delegate(AppSettings x) { x.BootCover = on; });
			Task.Run(delegate
			{
				try
				{
					world.SetBootCover(on);
				}
				catch (Exception ex)
				{
					Logger.Log("PC settings: boot cover: " + ex.Message);
				}
			});
		}, "From the moment you sign in, shows a picture of your desktop and taskbar until the launcher is ready, and reads its files ahead of time. If the launcher does not come up, the normal Windows desktop appears after 45 seconds at most.", secondary: bootStub ? "Takes effect at the next sign-in" : "Win81Boot.exe is not next to the launcher");
		if (!bootStub && Descendants<ToggleButton>(bootCover).FirstOrDefault() is ToggleButton bootToggle)
		{
			bootToggle.IsEnabled = false;
		}
		pg.Add(bootCover);
		pg.Add(ToggleRow("launcher.runkey", world.ReadRunKey(), delegate(bool on)
		{
			Task.Run(delegate
			{
				try
				{
					world.SetRunKey(on);
				}
				catch (Exception ex)
				{
					Logger.Log("PC settings: Run key: " + ex.Message);
				}
			});
		}, "Legacy fallback autostart through the HKCU Run key. Normally not needed when Start at sign-in is on."));
		pg.Add(InfoRow("launcher.safemode", App.SafeMode ? "On (core surfaces only)" : "Off", help: "After repeated crashes the launcher starts with the taskbar and Start only, and clears this by itself once it runs healthy."));
		pg.Header("Shell");
		pg.Add(ToggleRow("launcher.dominant", s.DominantMode, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x)
			{
				x.DominantMode = on;
				x.SuspendNativeStart = on;
				x.TaskbarEnabled = on;
			});
			HostApp?.ApplyDominantMode(on);
		}, "The launcher's Start, taskbar and search (Win+S) stand in for Windows' own. Those come back when it is closed."));
		pg.Add(ToggleRow("launcher.taskbar", s.TaskbarEnabled, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.TaskbarEnabled = on; });
			HostApp?.ApplyTaskbarEnabled(on);
		}, "The launcher's taskbar instead of Windows' own."));
		pg.Add(ToggleRow("launcher.suspend", s.SuspendNativeStart, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.SuspendNativeStart = on; });
			HostApp?.ApplySuspendNativeStart(on);
		}, "Windows' own Start rests while the launcher runs. It always wakes up again when the launcher is closed."));
		pg.Add(ToggleRow("launcher.replacestart", s.ReplaceStartMenu, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.ReplaceStartMenu = on; });
			HostApp?.ApplyReplaceStartButton(on);
		}, "Route the taskbar Start button and the Windows key to the launcher's Start."));
		pg.Header("Performance");
		pg.Add(ToggleRow("launcher.lightrender", s.SecondaryMonitorSoftwareRender, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.SecondaryMonitorSoftwareRender = on; });
		}, "Draw the taskbar and its menus on secondary monitors without the graphics card, saving about 50-100 MB of memory. Turn off if anything on a second monitor looks wrong.", secondary: "Applies after the launcher restarts"));
		pg.Add(LighterRenderingRow(s));
		pg.Add(ToggleRow("launcher.windowscard", s.WindowsOnCard, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.WindowsOnCard = on; });
			RenderDevice.See();
		}, "Files, settings and the task manager use the graphics card while they are open, so scrolling and movements keep up with a fast screen. The memory it takes comes back about half a minute after the last one is closed, and at once when a game starts.", secondary: "Uses the graphics card while a window is open"));
		pg.Header("PC settings window");
		pg.Add(ToggleRow("launcher.fullscreen", s.PcSettingsFullScreen, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.PcSettingsFullScreen = on; });
		}, "Off: a compact window you can place next to the app you are tuning (it remembers where you left it on each monitor). On: it fills the screen, as in Windows 8.1.", secondary: "Takes effect the next time PC settings opens"));
		pg.Add(ToggleRow("launcher.allsettingshub", s.AllSettingsOpensHub, delegate(bool on)
		{
			HubSettings.Update(delegate(AppSettings x) { x.AllSettingsOpensHub = on; });
		}, "All settings at the bottom of the Action Center opens this window; Shift+click opens Windows Settings. Off: it always opens Windows Settings.", secondary: "Shift+click opens Windows Settings"));
		pg.Header("Recovery");
		pg.Add(DrillRow("launcher.safety", null, delegate { Navigate("launcher/safety", null, push: true); }, "A way out of a black screen, restore points"));
		pg.Add(ToggleRow("launcher.autorecover", s.AutoRecoverShell, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.AutoRecoverShell = on; });
		}, "Keep re-hiding any native taskbar that reappears, and restart Explorer if it dies."));
		pg.Add(ToggleRow("launcher.forcereboot", s.ForceRebootOnShellFailure, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.ForceRebootOnShellFailure = on; });
		}, "Last resort: reboot (cancellable) if Explorer will not come back. Requires Auto-recover."));
		pg.Header("Profiles");
		pg.Add(ButtonRow("launcher.export", "Export…", ExportProfileDialog, "Start layout, tiles, workspaces and settings in one file", title: "Portable profile"));
		pg.Add(ButtonRow("launcher.import", "Import…", ImportProfileDialog, "Backs up your setup first; applies after a restart", title: "Import a portable profile"));
		pg.Header("Advanced");
		pg.Add(ButtonRow("launcher.mods", "Open folder", Mods.OpenFolder, "Your own menu rows and dark colours, in text files with examples"));
		pg.Add(DrillRow("launcher.experiments", null, delegate { Navigate("launcher/experiments", null, push: true); }));
		pg.Add(DrillRow("launcher.diagnostics", null, delegate { Navigate("launcher/diagnostics", null, push: true); }));
		pg.Add(ButtonRow("launcher.restart", "Restart", delegate { HostApp?.RestartShell("asked in PC settings"); }, "The bars go for a moment and come back"));
		return pg.Done();
	}

	// The logon task's state, read once per window (schtasks takes up to seconds).
	private bool? _logonTaskCached;

	// Lighter rendering (software, no Direct3D device unless Metro Start shows): read once at start, so a change shows an
	// inline "Restart now" until the running launcher matches it again.
	private FrameworkElement LighterRenderingRow(AppSettings s)
	{
		StackPanel host = new StackPanel();
		FrameworkElement? restart = null;
		TextBlock? line = null;
		void Follow(bool wanted)
		{
			bool pending = wanted != App.ProcessSoftwareRendering;
			if (restart != null)
			{
				restart.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
			}
			if (line != null)
			{
				line.Text = pending ? "Restart the launcher to apply" : wanted ? "On: uses less memory" : "Uses less memory, needs a restart";
			}
		}
		FrameworkElement toggle = ToggleRow("launcher.softwarerender", s.ProcessSoftwareRender, delegate(bool on)
		{
			HubSettings.Update(delegate(AppSettings x) { x.ProcessSoftwareRender = on; });
			Follow(on);
		}, "The launcher is drawn without the graphics card, except the Start screen of tiles while it shows: about 60-90 MB less memory, plus the graphics memory the launcher holds. Recommended with the Start menu. Animations take about twice the processor time and can draw fewer frames, so check that they still look smooth to you.", secondary: "Uses less memory, needs a restart");
		line = toggle is Grid g ? FindSecondary(g) : null;
		host.Children.Add(toggle);
		Button now = HubButton("Restart now", delegate { HostApp?.RestartShell("asked in PC settings"); });
		Grid prompt = RowShell("Restart the launcher", "The new rendering starts with it", null, now, out _);
		AutomationProperties.SetName(now, "Restart the launcher now");
		StackPanel ask = new StackPanel();
		ask.Children.Add(Separator());
		ask.Children.Add(prompt);
		restart = ask;
		host.Children.Add(ask);
		Follow(s.ProcessSoftwareRender);
		return host;
	}

	private bool _styleChanging;

	// The styles, one click each, and what can be done with the one that is on.
	private FrameworkElement ProfileTilesRow()
	{
		StackPanel host = new StackPanel();
		TextBlock Line(string text, double size, Brush ink, double below) => new TextBlock
		{
			Text = text,
			FontFamily = SegoeUi,
			FontSize = size,
			Foreground = ink,
			TextWrapping = TextWrapping.Wrap,
			Margin = new Thickness(0.0, 0.0, 0.0, below)
		};
		ShellProfileStatus status = ShellProfileManager.Describe();
		ShellProfileDescriptor[] offered = ShellProfileManager.Offered(status);
		ShellProfileDescriptor? on = offered.FirstOrDefault(p => string.Equals(p.Id, status.ActiveProfileId, StringComparison.OrdinalIgnoreCase));
		host.Children.Add(Line(HubCatalog.Title("launcher.profile"), 13.5, _pal.Ink, 2.0));
		host.Children.Add(Line("One click changes the bars, Start, icons, sounds and pointers together, and each style comes back the way you left it. Your wallpaper, pins and dark mode stay.", 12.0, _pal.Ink2, 10.0));
		WrapPanel tiles = new WrapPanel();
		TextBlock about = Line("", 12.0, _pal.Ink2, 0.0);
		void Say(string text) => about.Text = text;
		foreach (ShellProfileDescriptor p in offered)
		{
			Button tile = StyleTile(p, p == on, delegate
			{
				if (p != on)
				{
					ChangeStyle(p, original: false, Say);
				}
			});
			tile.MouseEnter += delegate { if (!_styleChanging) { Say(p.Summary); } };
			tiles.Children.Add(tile);
		}
		tiles.MouseLeave += delegate { if (!_styleChanging) { Say(on?.Summary ?? ""); } };
		Say(on?.Summary ?? "");
		host.Children.Add(tiles);
		host.Children.Add(about);
		WrapPanel actions = new WrapPanel { Margin = new Thickness(0.0, 10.0, 0.0, 0.0) };
		void Add(string text, string tip, Action act)
		{
			Button b = HubButton(text, act);
			b.ToolTip = tip;
			b.Margin = new Thickness(0.0, 0.0, 8.0, 6.0);
			actions.Children.Add(b);
		}
		ShellProfileDescriptor? before = offered.FirstOrDefault(p => p != on && string.Equals(p.Id, status.PreviousProfileId, StringComparison.OrdinalIgnoreCase));
		if (before != null)
		{
			Add("Back to " + before.Name, "The style that was on before this one", delegate { ChangeStyle(before, original: false, Say); });
		}
		if (on != null && on.Id != ShellProfileIds.Custom && status.IsCustomized)
		{
			Add("Undo my changes to " + on.Name, "This style as it first was. Your pins and Start layout stay.", delegate { ChangeStyle(on, original: true, Say); });
		}
		Add("Keep as my own setup", "Keeps everything as it is now, to come back to from here", async delegate
		{
			bool kept = await Task.Run(ShellProfileManager.KeepAsOwn);
			RebuildCurrentPage();
			if (!kept)
			{
				Say("Your setup could not be kept.");
			}
		});
		host.Children.Add(actions);
		return CustomRow("launcher.profile", host);
	}

	private async void ChangeStyle(ShellProfileDescriptor to, bool original, Action<string> say)
	{
		if (_styleChanging)
		{
			return;
		}
		_styleChanging = true;
		say("Changing to " + to.Name + "…");
		string? problem = null;
		try
		{
			ShellProfileApplyResult result = await ShellProfileManager.ApplyAsync(to.Id, original);
			problem = result.Success ? null : result.Message;
		}
		catch (Exception ex)
		{
			problem = ex.Message;
		}
		_styleChanging = false;
		if (problem == null)
		{
			RebuildCurrentPage();
			return;
		}
		Logger.Log("PC settings: style " + to.Id + ": " + problem);
		say(to.Name + " could not be put on, so everything is as before. " + problem);
	}

	private static string ShellProfileStatusText()
	{
		ShellProfileStatus status = ShellProfileManager.Describe();
		string text = $"Active: {status.ActiveProfileName}{(status.IsCustomized ? " (customized)" : string.Empty)} | Saved slots: {status.SavedSlots} | Last result: {status.LastResult}";
		if (status.RecoveryPending)
		{
			text += " | Recovery pending";
		}
		if (!string.IsNullOrWhiteSpace(status.LastError))
		{
			text += " | " + status.LastError;
		}
		return text;
	}

	private void ExportProfileDialog()
	{
		try
		{
			Microsoft.Win32.SaveFileDialog dlg = new Microsoft.Win32.SaveFileDialog
			{
				Title = "Export launcher profile",
				FileName = "launcher-profile.json",
				Filter = "Launcher profile (*.json)|*.json|All files (*.*)|*.*",
				AddExtension = true,
				DefaultExt = ".json"
			};
			if (dlg.ShowDialog(this) == true)
			{
				bool ok = LauncherProfile.Export(dlg.FileName, out string? err);
				AskWindow.Tell("Export profile", ok ? "Profile exported." : "Export failed:\n" + err, this);
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Export profile dialog: " + ex.Message);
		}
	}

	private void ImportProfileDialog()
	{
		try
		{
			Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog
			{
				Title = "Import launcher profile",
				Filter = "Launcher profile (*.json)|*.json|All files (*.*)|*.*",
				CheckFileExists = true
			};
			if (dlg.ShowDialog(this) != true)
			{
				return;
			}
			if (!AskWindow.Ask("Import profile", "Your current layout and settings are backed up first and then replaced. The changes apply after the launcher restarts.", "Import", owner: this))
			{
				return;
			}
			bool ok = LauncherProfile.Import(dlg.FileName, out string? err);
			AskWindow.Tell("Import profile", ok ? "Profile imported. Restart the launcher to apply it." : "This file was not taken; your setup stays as it was:\n" + err, this);
		}
		catch (Exception ex)
		{
			Logger.Log("Import profile dialog: " + ex.Message);
		}
	}

	// ===== Experiments (drill-in) =====

	private ScrollViewer ExperimentsPage()
	{
		ExperimentAuditReport audit = ExperimentRegistry.Audit(persist: false);
		AppSettings settings = SettingsStore.Load();
		Pg pg = new Pg(this, "launcher/experiments");
		pg.Header("Experiments");
		pg.Add(InfoRow("experiments.build", audit.BuildFingerprint + (string.IsNullOrWhiteSpace(audit.DisplayVersion) ? "" : " (" + audit.DisplayVersion + ")"), title: "Windows build"));
		pg.Add(InfoRow("experiments.policy", audit.MutationPolicy, title: "Mutation policy"));
		pg.Add(ToggleRow("experiments.enable", settings.EnableExperimentalFeatures, delegate(bool enabled)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.EnableExperimentalFeatures = enabled; });
		}, "Permits only experiments with build gates and a tested capture, apply, verify and undo path."));
		pg.Header("Capabilities");
		foreach (ExperimentCapability capability in audit.Capabilities)
		{
			pg.Add(InfoRow(null!, capability.Status, capability.Detail, capability.Name));
		}
		pg.Header("Diagnostics");
		pg.Add(ActionRow("experiments.audit", delegate
		{
			string path = ExperimentRegistry.WriteAuditReport();
			SettingsLink.Command("explorer.exe", "/select,\"" + path + "\"");
		}, "Write the current OS, API and power-policy snapshot"));
		pg.Add(ActionRow("experiments.journal", delegate
		{
			Directory.CreateDirectory(ExperimentRegistry.JournalPath);
			SettingsLink.Shell(ExperimentRegistry.JournalPath);
		}, "Versioned experiment transactions and rollback records"));
		return pg.Done();
	}

	// ===== Diagnostics (drill-in) =====

	private ScrollViewer DiagnosticsPage()
	{
		AppSettings s = SettingsStore.Load();
		Pg pg = new Pg(this, "launcher/diagnostics");
		pg.Header("Diagnostics");
		pg.Add(ToggleRow("diag.dwm", s.EnableDwmTimingTelemetry, delegate(bool v)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.EnableDwmTimingTelemetry = v; });
		}, "On-demand frame-timing capture: the tray item or the button below writes a bounded report of about 5 s to %LocalAppData%\\Win81Layer\\dwm-diag. It samples from the live shell and never runs a background loop."));
		pg.Add(ButtonRow("diag.capture", "Capture", delegate
		{
			if (!SettingsStore.Load().EnableDwmTimingTelemetry || SettingsStore.ReadOnlyDiagnostics)
			{
				return;
			}
			nint h = HostApp?.ShellHwndForDiagnostics() ?? 0;
			Task.Run(delegate
			{
				try
				{
					DwmDiagnostics.FrameTimingBurst(h, 300, 16);
				}
				catch
				{
				}
			});
		}, "About 5 seconds, needs the telemetry option"));
		pg.Header("Status");
		_compStatus = new StackPanel();
		_compStatusSignature = "";
		pg.Add(CustomRow("diag.status", _compStatus));
		RefreshCompStatus();
		StartCompStatusTimer();
		_shellProfileStatus = new TextBlock
		{
			Foreground = _pal.Ink2,
			FontFamily = SegoeUi,
			FontSize = 12.0,
			TextWrapping = TextWrapping.Wrap,
			Text = ShellProfileStatusText()
		};
		pg.Add(CustomRow("diag.profile", _shellProfileStatus));
		return pg.Done();
	}

	// ===== Desktop & taskbar =====

	private ScrollViewer TaskbarPage()
	{
		AppSettings s = SettingsStore.Load();
		Pg pg = new Pg(this, "taskbar");
		pg.Header("Taskbar");
		string[] posOpts = new string[4] { "Bottom", "Top", "Left", "Right" };
		pg.Add(ChoiceRow("taskbar.position", posOpts, Math.Max(0, Array.IndexOf(posOpts, s.TaskbarPosition)), delegate(int i)
		{
			string v = posOpts[i];
			SettingsStore.Update(delegate(AppSettings x) { x.TaskbarPosition = v; });
			TaskbarWindow.RaiseTaskbarPositionChanged();
		}));
		string[] sizeOpts = new string[3] { "Small", "Medium", "Large" };
		int sizeIdx = s.TaskbarSize == "Small" ? 0 : (s.TaskbarSize == "Large" ? 2 : 1);
		pg.Add(ChoiceRow("taskbar.size", sizeOpts, sizeIdx, delegate(int i)
		{
			string v = sizeOpts[i];
			SettingsStore.Update(delegate(AppSettings x) { x.TaskbarSize = v; });
			TaskbarWindow.RaiseTaskbarSizeChanged();
		}));
		pg.Add(ToggleRow("taskbar.menubar", s.MenuBar, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.MenuBar = on; });
			HostApp?.ApplyMenuBar();
		}, "Two bars instead of one, as on a Mac: a slim line at the top with Start, the name of the app in front, the icons and the clock, and a dock below with your apps. The choices on this page then go for the dock.", secondary: "Start and the clock at the top, the apps below"));
		if (Look.Premium)
		{
			pg.Add(ToggleRow("taskbar.joined", s.BarsJoined, TaskbarWindow.Join, "The menu bar and the dock become one island: Start and search, your apps, then the icons and the clock. It lies in the middle of the edge you choose under Taskbar position.", secondary: "Start, apps, icons and clock together, on the edge you choose"));
		}
		pg.Add(ToggleRow("taskbar.makeroom", s.BarsMakeRoom, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.BarsMakeRoom = on; });
			TaskbarWindow.RaiseAutoHideChanged();
		}, "With the menu bar and the dock. They come back when the mouse rests on the top or the bottom edge of the screen, when Start opens, and when no window is maximized any more.", secondary: "The menu bar and the dock step aside for them"));
		if (!TaskbarWindow.Joined(s))
		{
			pg.Add(ToggleRow("taskbar.menubarstays", s.MenuBarStays, TaskbarWindow.KeepMenuBar, "Maximized windows begin below the menu bar, and only the dock steps aside for them. A video or a game in fullscreen still gets the whole screen.", secondary: "Only a fullscreen window covers it"));
		}
		if (Look.Premium)
		{
			pg.Add(ToggleRow("taskbar.magnify", s.TaskbarMagnify, delegate(bool on)
			{
				SettingsStore.Update(delegate(AppSettings x) { x.TaskbarMagnify = on; });
				TaskbarWindow.RaiseTaskbarColorChanged(invalidateWallpaper: false);
			}));
			pg.Add(ToggleRow("taskbar.hop", s.DockHop, delegate(bool on)
			{
				SettingsStore.Update(delegate(AppSettings x) { x.DockHop = on; });
			}, "With the dock: the icon you clicked hops until the program's window is there.", secondary: "In the dock, until the window is there"));
		}
		string[] ways = { "genie", "scale", "windows" };
		pg.Add(ChoiceRow("taskbar.minimize", new[] { "Pour into the icon", "Shrink into the icon", "Leave it to Windows" }, Genie.Of(s) switch { Genie.How.Pour => 0, Genie.How.Scale => 1, _ => 2 }, delegate(int i)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.MinimizeEffect = ways[i]; });
		}, "What a window does when you minimize it. Shrinking is Windows' own movement, aimed at the app's icon, and costs nothing. Pouring is drawn for a quarter of a second; on battery the window shrinks instead.", width: 200.0));
		(string Id, string Label)[] logos = StartLogo.Choices();
		pg.Add(ChoiceRow("taskbar.logo", logos.Select(l => l.Label).ToArray(), Math.Max(0, Array.FindIndex(logos, l => l.Id == s.StartLogo)), delegate(int i)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.StartLogo = logos[i].Id; });
			StartLogo.Apply();
		}, "The sign on the Start button and the launcher's icon beside the clock. For one of your own, put a one-colour svg or png into the logos folder.", width: 200.0));
		pg.Add(ButtonRow("taskbar.logofolder", "Open folder", StartLogo.OpenFolder, "Put an svg or png here to use it as the Start logo"));
		string[] alignOpts = new string[2] { "Left", "Center" };
		pg.Add(ChoiceRow("taskbar.alignment", alignOpts, s.TaskbarAlignment == "Center" ? 1 : 0, delegate(int i)
		{
			string v = alignOpts[i];
			SettingsStore.Update(delegate(AppSettings x) { x.TaskbarAlignment = v; });
			TaskbarWindow.RaiseTaskbarAlignmentChanged();
		}));
		string[] combineOpts = new string[3] { "Always", "When taskbar is full", "Never" };
		string[] combineVals = new string[3] { "Always", "WhenFull", "Never" };
		pg.Add(ChoiceRow("taskbar.combine", combineOpts, Math.Max(0, Array.IndexOf(combineVals, s.TaskbarCombine)), delegate(int i)
		{
			string v = combineVals[i];
			SettingsStore.Update(delegate(AppSettings x) { x.TaskbarCombine = v; });
			TaskbarWindow.RaiseTaskbarLayoutChanged();
		}));
		string[] colorOpts = new string[3] { "From desktop wallpaper", "The Start colour", "Transparent" };
		string[] colorVals = new string[3] { "Wallpaper", "Start", "Transparent" };
		pg.Add(ChoiceRow("taskbar.color", colorOpts, Math.Max(0, Array.IndexOf(colorVals, s.TaskbarColorMode)), delegate(int i)
		{
			string v = colorVals[i];
			SettingsStore.Update(delegate(AppSettings x) { x.TaskbarColorMode = v; });
			TaskbarWindow.RaiseTaskbarColorChanged();
		}, secondary: DarkRest.IsOn ? "Dark rest keeps the taskbar dark for now" : null, width: 200.0));
		if (Look.Premium)
		{
			string[] bodyOpts = { "Frosted glass", "See-through", "Solid", "None, only the icons" };
			string[] bodyVals = { GlassBack.GlassId, GlassBack.ClearId, GlassBack.SolidId, "None" };
			pg.Add(ChoiceRow("taskbar.body", bodyOpts, Math.Max(0, Array.IndexOf(bodyVals, TaskbarWindow.BarBody(s.TaskbarBody))), delegate(int i)
			{
				string v = bodyVals[i];
				SettingsStore.Update(delegate(AppSettings x) { x.TaskbarBody = v; });
				TaskbarWindow.RaiseTaskbarColorChanged(invalidateWallpaper: false);
			}, secondary: "The wallpaper shows around the bar with all of them", width: 200.0));
		}
		pg.Add(ToggleRow("taskbar.autohide", s.TaskbarAutoHide, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.TaskbarAutoHide = on; });
			TaskbarWindow.RaiseAutoHideChanged();
		}, "Hidden until the mouse touches its edge of the screen. No strip is kept for it: windows reach the edge, and it comes up over them.", secondary: "Windows get its place"));
		if (Look.Premium)
		{
			pg.Add(ToggleRow("taskbar.floats", s.DockFloats, delegate(bool on)
			{
				SettingsStore.Update(delegate(AppSettings x) { x.DockFloats = on; });
				TaskbarWindow.RaiseAutoHideChanged();
			}, "It stays where it is and windows go under it, so around it you see the app or the wallpaper and never an empty strip. It no longer steps aside for a maximized window; under a video or a game in fullscreen it still goes. For a taskbar at the bottom or the top.", secondary: "No strip of its own: around it you see the app or the wallpaper"));
		}
		pg.Add(ToggleRow("taskbar.lock", s.TaskbarLocked, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.TaskbarLocked = on; });
			TaskbarWindow.RaiseTaskbarLayoutChanged();
		}, "Prevent resizing and moving the taskbar."));
		pg.Add(ToggleRow("taskbar.perfmon", s.PerfMonEnabled, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.PerfMonEnabled = on; });
			TaskbarWindow.ReloadPerfMode();
		}, "Show CPU, RAM and network telemetry on the taskbar."));
		pg.Add(ToggleRow("taskbar.alldisplays", s.TaskbarSameOnAllDisplays, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.TaskbarSameOnAllDisplays = on; });
			TaskbarWindow.RaiseTaskbarLayoutChanged();
		}, "Show the same taskbar buttons on every monitor (off: each monitor shows its own)."));
		pg.Header("Buttons");
		bool twoBars = TaskbarWindow.TwoBars(s);
		string[] searchOpts = twoBars ? new[] { "Hidden", "On the menu bar", "On the dock", "On the dock, as a field" } : new[] { "Hidden", "A sign", "A field" };
		int searchAt = !s.ShowSearch ? 0 : !twoBars ? (s.SearchShape == "Field" ? 2 : 1) : s.SearchPlace != "Dock" ? 1 : s.SearchShape == "Field" ? 3 : 2;
		pg.Add(ChoiceRow("taskbar.searchbtn", searchOpts, searchAt, delegate(int i)
		{
			SettingsStore.Update(delegate(AppSettings x)
			{
				x.ShowSearch = i > 0;
				if (i > 0)
				{
					x.SearchShape = i == searchOpts.Length - 1 ? "Field" : "Sign";
					if (twoBars)
					{
						x.SearchPlace = i == 1 ? "Menu" : "Dock";
					}
				}
			});
			TaskbarWindow.RaiseTaskbarButtonsChanged();
		}, width: 200.0));
		pg.Add(ToggleRow("taskbar.taskviewbtn", s.ShowTaskView, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.ShowTaskView = on; });
			TaskbarWindow.RaiseTaskbarButtonsChanged();
		}));
		pg.Add(ToggleRow("taskbar.acbtn", s.ShowActionCenter, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.ShowActionCenter = on; });
			TaskbarWindow.RaiseTaskbarButtonsChanged();
		}));
		pg.Add(ToggleRow("taskbar.acextra", s.ActionCenterExtraTiles, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.ActionCenterExtraTiles = on; });
		}, "Two more tiles in the Action center.", secondary: "Applies after the launcher restarts"));
		string[] acPosOpts = new string[2] { "Far right (after date)", "Left of the clock" };
		string[] acPosVals = new string[2] { "Right", "Left" };
		pg.Add(ChoiceRow("taskbar.acpos", acPosOpts, Math.Max(0, Array.IndexOf(acPosVals, s.ActionCenterPosition)), delegate(int i)
		{
			string v = acPosVals[i];
			SettingsStore.Update(delegate(AppSettings x) { x.ActionCenterPosition = v; });
			TaskbarWindow.RaiseTaskbarButtonsChanged();
		}, width: 200.0));
		pg.Header("Clock & icons");
		pg.Add(ChoiceRow("taskbar.symbols", new[] { "Like a Mac", "Thin lines", "Windows 8.1 pictures" }, Array.IndexOf(TraySymbols.Styles, TraySymbols.Style(s.TraySymbols)), delegate(int i)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.TraySymbols = TraySymbols.Styles[i]; });
			TaskbarWindow.RaiseTrayChanged();
		}, width: 200.0));
		pg.Add(ToggleRow("taskbar.clockdate", s.ClockShowDate, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.ClockShowDate = on; });
			TaskbarWindow.RaiseTaskbarButtonsChanged();
		}));
		pg.Add(DrillRow("taskbar.icons", TrayCount(), delegate { Navigate("taskbar/icons", null, push: true); }));
		pg.Add(ToggleRow("taskbar.publicaddress", s.PublicAddress, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.PublicAddress = on; });
		}, "Asks api.ipify.org each time the panel opens. Off: only when you click Show there."));
		pg.Header("Windows");
		pg.Add(ToggleRow("taskbar.snap", s.SnapLayouts, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.SnapLayouts = on; });
			HostApp?.ApplySnapLayouts(on);
		}, "Drag a window to the top edge and choose its place, or to a side: the launcher then offers your other windows for the rest of the screen. Win+Z does the same with the keyboard. While this is on, the bar that Windows itself shows at the top edge is off; it comes back when you turn this off or leave the launcher.", secondary: "Choose places at the screen edges, or with Win+Z"));
		pg.Header("Widgets");
		pg.Add(ToggleRow("taskbar.widgets", s.DesktopWidgets, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.DesktopWidgets = on; });
			Widgets.Apply(on);
		}, "Clock, calendar, weather, music, your apps and more, in three sizes. They lie under your windows. Drag one to move it, right-click it for its size and choices, and close it with the cross on it.", secondary: "Cards on the desktop; right-click the desktop to add one"));
		pg.Add(ButtonRow("taskbar.widgetadd", "Choose…", delegate { WidgetGallery.Open(System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle)); }, "Pick a kind and a size"));
		pg.Header("Corners & edges");
		pg.Add(ToggleRow("taskbar.hotcorners", s.HotCornersEnabled, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.HotCornersEnabled = on; });
			HostApp?.ApplyHotCorners(on);
		}, "The gestures of Windows 8.1 in the corners of the screen (charms, Start, the last app)."));
		pg.Add(ToggleRow("taskbar.edgecharms", s.EdgeCharms, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.EdgeCharms = on; });
		}, "Press at the right edge of the screen and drag left. Win+C opens the charms either way.", secondary: "Applies after the launcher restarts"));
		pg.Add(ToggleRow("taskbar.switcheredge", s.SwitcherEdgeReveal, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.SwitcherEdgeReveal = on; });
			HostApp?.ApplySwitcherEdge(on);
		}, "Open the app switcher on the left with the mouse. In the Windows 8.1 style Win+Tab and the Task View button open it too. The \"...\" button on the switcher changes this too."));
		string[] revealOpts = new string[2] { "Top-left corner, then down", "Anywhere on the left edge" };
		pg.Add(ChoiceRow("taskbar.switchermode", revealOpts, AppSettings.SwitcherRevealIsEdge(s.SwitcherRevealMode) ? 1 : 0, delegate(int i)
		{
			string v = i == 1 ? "Edge" : "CornerSlide";
			SettingsStore.Update(delegate(AppSettings x) { x.SwitcherRevealMode = v; });
			HostApp?.ApplySwitcherReveal();
		}, "Top-left corner, then down: the Windows 8.1 gesture, which a pointer passing by does not make. Anywhere on the left edge: resting there for about a second opens it.", width: 220.0));
		string shotName = string.IsNullOrEmpty(s.ScreenshotApp) ? "Default" : Path.GetFileName(s.ScreenshotApp);
		pg.Add(ActionRow("taskbar.screenshot", delegate
		{
			Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog
			{
				Filter = "Programs (*.exe)|*.exe|All files (*.*)|*.*",
				Title = "Choose the screenshot app"
			};
			if (dlg.ShowDialog(this) == true)
			{
				string p = dlg.FileName;
				SettingsStore.Update(delegate(AppSettings x) { x.ScreenshotApp = p; });
				RebuildCurrentPage();
			}
		}, "Opened by the Share charm: " + shotName, glyph: ""));
		pg.Header("More");
		pg.Add(LinkRow("taskbar.windows"));
		return pg.Done();
	}

	private static string TrayCount()
	{
		IReadOnlyCollection<TrayApp> all = TaskbarWindow.TrayApps().ToList();
		return all.Count == 0 ? "" : all.Count(a => a.OnBar) + " of " + all.Count + " on the bar";
	}

	private ScrollViewer TrayIconsPage()
	{
		AppSettings s = SettingsStore.Load();
		Pg pg = new Pg(this, "taskbar/icons");
		pg.Header("On the bar");
		List<Action> follow = new List<Action>();
		foreach (TrayApp app in TaskbarWindow.TrayApps())
		{
			pg.Add(TrayAppRow(app, follow));
		}
		pg.Card();
		pg.Add(ChoiceRow("taskbar.trayicons", new[] { "Behind the arrow", "On the bar" }, TaskbarWindow.TrayQuiet(s) ? 0 : 1, delegate(int i)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.TrayAppIcons = i == 0 ? "Hidden" : "All"; });
			TaskbarWindow.RaiseTrayChanged();
			follow.ForEach(f => f());
		}, secondary: "And the ones you install later", width: 200.0));
		return pg.Done();
	}

	// One app's icon: on = on the bar, off = behind the arrow.
	private FrameworkElement TrayAppRow(TrayApp app, List<Action> follow)
	{
		ToggleButton t = CompactToggle(app.OnBar, delegate(bool on) { TaskbarWindow.ChooseTrayApp(app.Key, on); });
		// an app without a choice of its own goes where the row under the list says
		follow.Add(() => SetQuiet(t, !TrayChoice.Behind(SettingsStore.Current, app.Key, fromOverflow: false)));
		Grid row = RowShell(app.Name, null, null, t, out TextBlock label);
		(label.Parent as StackPanel)?.Children.Insert(0, new Image { Source = app.Image, Width = 16.0, Height = 16.0, Margin = new Thickness(0.0, 0.0, 10.0, 0.0), VerticalAlignment = VerticalAlignment.Center });
		BoxFirst(row, t);
		return row;
	}

	// ===== Start & search =====

	private ScrollViewer StartPage()
	{
		AppSettings s = SettingsStore.Load();
		Pg pg = new Pg(this, "start");
		pg.Header("Start");
		string[] styles = new string[2] { "Start menu", "Start screen" };
		pg.Add(ChoiceRow("start.style", styles, s.Win7StartMenuEnabled ? 0 : 1, delegate(int i)
		{
			bool on = i == 0;
			SettingsStore.Update(delegate(AppSettings x) { x.Win7StartMenuEnabled = on; });
			HostApp?.ApplyWin7StartMenu(on);
		}, "A menu beside the bar, or a full screen of tiles as in Windows 8.1."));
		pg.Add(ToggleRow("start.boot", s.BootToStart, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.BootToStart = on; });
		}, "Show Start as soon as you have signed in."));
		string[] tileOpts = new string[2] { "Comfortable", "Compact" };
		double[] tileVals = new double[2] { 1.0, 0.8 };
		pg.Add(ChoiceRow("start.tiles", tileOpts, Math.Abs(s.TileScale - 0.8) < 0.01 ? 1 : 0, delegate(int i)
		{
			double v = tileVals[i];
			SettingsStore.Update(delegate(AppSettings x) { x.TileScale = v; });
			HostApp?.ApplyTileDensity(v);
		}));
		pg.Add(ToggleRow("start.packed", s.PackedGrid, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.PackedGrid = on; });
			HostApp?.ApplyPackedGrid(on);
		}, "Automatically pack tiles to remove gaps."));
		if (_start != null)
		{
			pg.Header("Background");
			pg.Add(CustomRow("start.background", StartBackgroundPicker()));
			pg.Add(CustomRow("start.bgcolor", StartColourPicker()));
			StartScreen start = _start;
			pg.Add(ActionRow("start.matchtheme", delegate { start.SyncStartAccentToTheme(); }, "The accent follows the Start background again", "Match the Start screen theme", ""));
		}
		pg.Header("Weather & news");
		TextBox city = FieldBox(180.0);
		city.Text = s.WeatherCity ?? "";
		city.LostKeyboardFocus += delegate
		{
			string c = city.Text.Trim();
			if (c == (SettingsStore.FastSnapshot.WeatherCity ?? ""))
			{
				return;
			}
			SettingsStore.Update(delegate(AppSettings x) { x.WeatherCity = c; });
			HostApp?.ApplyWeatherCity(c);
		};
		Grid cityRow = RowShell(HubCatalog.Title("start.weathercity"), null, null, city, out _);
		Register("start.weathercity", cityRow);
		pg.Add(cityRow);
		pg.Add(ChoiceRow("start.weatherunits", new[] { "Celsius", "Fahrenheit" }, string.Equals(s.WeatherUnits, "F", StringComparison.OrdinalIgnoreCase) ? 1 : 0, delegate(int i)
		{
			string unit = i == 1 ? "F" : "C";
			SettingsStore.Update(delegate(AppSettings x) { x.WeatherUnits = unit; });
			HostApp?.ApplyWeatherUnits(unit);
		}));
		NewsRows(pg, s);
		pg.Add(GoogleRow());
		pg.Header("Search");
		pg.Add(ChoiceRow("start.searchstyle", new[] { "Quick Search", "The pane at the side" }, QuickSearch.Wanted(s) ? 0 : 1, delegate(int i)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.SearchStyle = i == 0 ? QuickSearch.InWindow : QuickSearch.InPane; });
		}, "What the search button and Win+S open.", width: 200.0));
		pg.Add(ToggleRow("start.searchfiles", s.SearchFileNames, delegate(bool on)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.SearchFileNames = on; });
			if (!on)
			{
				QuickSearch.Forget();
			}
		}, "Quick Search finds every file by its name. The list of names stays on this PC" + (QuickSearch.OnDisk() is long size ? $" and takes {size >> 20} MB of the disk" : "") + "; turning this off deletes it."));
		pg.Add(ChoiceRow("start.searchengine", new[] { "Bing", "Google" }, s.PlaceSearchEngine == "Google" ? 1 : 0, delegate(int i)
		{
			SettingsStore.Update(delegate(AppSettings x) { x.PlaceSearchEngine = i == 1 ? "Google" : "Bing"; });
		}));
		pg.Add(ButtonRow("start.explore", "Explore", delegate { MetroPlaceSearchWindow.ShowFor(""); }, "Maps and facts about a place"));
		pg.Header("More");
		pg.Add(LinkRow("start.windows"));
		return pg.Done();
	}

	// The News tile's source in the hub's own rows: the source as a choice (the built-in feeds or a custom one), the feed
	// address as a 28 DIP field (Enter or leaving it saves; an address that is not a public RSS or Atom feed says so under
	// the row), and Open News / Pin to Start as buttons.
	private void NewsRows(Pg pg, AppSettings s)
	{
		string feed = s.NewsFeedUrl ?? "";
		NewsFeedService.Source[] sources = NewsFeedService.Sources;
		string[] names = sources.Select((NewsFeedService.Source x) => x.Name).Append("Custom feed").ToArray();
		int index = Array.FindIndex(sources, (NewsFeedService.Source x) => x.Url == feed);
		TextBox box = FieldBox(240.0);
		box.Text = feed;
		TextBlock note = InlineNote(string.Empty, error: true);
		note.Visibility = Visibility.Collapsed;
		ComboBox? choice = null;
		bool quietChoice = false;
		void Save(string text)
		{
			string? url = NewsFeedService.NormalizeUrl(text);
			if (url == null)
			{
				note.Text = "Enter a public HTTP(S) RSS or Atom address.";
				note.Visibility = Visibility.Visible;
				return;
			}
			note.Visibility = Visibility.Collapsed;
			box.Text = url;
			if (url == (SettingsStore.FastSnapshot.NewsFeedUrl ?? ""))
			{
				return;
			}
			SettingsStore.Update(delegate(AppSettings x) { x.NewsFeedUrl = url; });
			HostApp?.ApplyNewsSource(url);
			int i = Array.FindIndex(sources, (NewsFeedService.Source x) => x.Url == url);
			if (choice != null && choice.SelectedIndex != (i < 0 ? names.Length - 1 : i))
			{
				// the choice follows the address typed (journaled like a pick, so Undo brings the earlier source back)
				quietChoice = true;
				choice.SelectedIndex = i < 0 ? names.Length - 1 : i;
				quietChoice = false;
			}
		}
		FrameworkElement sourceRow = ChoiceRow("start.news", names, index < 0 ? names.Length - 1 : index, delegate(int i)
		{
			if (quietChoice)
			{
				return;
			}
			if (i >= 0 && i < sources.Length)
			{
				box.Text = sources[i].Url;
				Save(sources[i].Url);
			}
			else
			{
				box.Focus();
				box.SelectAll();
			}
		}, "The headlines of the News tile and the News app.", width: 220.0);
		choice = Descendants<ComboBox>(sourceRow).FirstOrDefault();
		pg.Add(sourceRow);
		Grid boxRow = RowShell(HubCatalog.Title("start.newsfeed"), null, null, box, out _);
		StackPanel feedRow = new StackPanel();
		feedRow.Children.Add(boxRow);
		feedRow.Children.Add(note);
		Register("start.newsfeed", feedRow);
		pg.Add(feedRow);
		box.KeyDown += delegate(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Enter)
			{
				Save(box.Text);
				e.Handled = true;
			}
		};
		box.LostKeyboardFocus += delegate
		{
			if (box.Text.Trim() != (SettingsStore.FastSnapshot.NewsFeedUrl ?? ""))
			{
				Save(box.Text);
			}
		};
		StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal };
		Button open = HubButton("Open News", delegate { HostApp?.OpenNews(); });
		open.Margin = new Thickness(0.0, 0.0, 8.0, 0.0);
		buttons.Children.Add(open);
		buttons.Children.Add(HubButton("Pin to Start", delegate { HostApp?.PinNewsTile(); }));
		Grid newsApp = RowShell(HubCatalog.Title("start.newsapp"), null, null, buttons, out _);
		AutomationProperties.SetName(buttons, HubCatalog.Title("start.newsapp"));
		Register("start.newsapp", newsApp);
		pg.Add(newsApp);
	}

	// Google (Mail & Agenda): the status line doubles as the inline result of Sign out (no launcher toasts).
	private FrameworkElement GoogleRow()
	{
		bool configured = false;
		bool signedIn = false;
		bool calendar = false;
		try
		{
			configured = GoogleAuth.IsConfigured;
			signedIn = GoogleAuth.IsSignedIn;
			calendar = GoogleAuth.HasCalendarAccess;
		}
		catch
		{
		}
		string status = configured ? (signedIn ? "Signed in" : "Not signed in") : "Not set up — add OAuth credentials first";
		StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal };
		Grid row = RowShell(HubCatalog.Title("start.google"), status, null, buttons, out _);
		TextBlock? statusText = FindSecondary(row);
		if (signedIn)
		{
			Button? signOut = null;
			signOut = HubButton("Sign out", delegate
			{
				try
				{
					GoogleAuth.SignOut();
					Logger.Log("Google: signed out");
					if (statusText != null)
					{
						statusText.Text = "Signed out — the local connection was removed";
					}
					signOut!.Visibility = Visibility.Collapsed;
				}
				catch (Exception ex)
				{
					Logger.Log("Google disconnect failed: " + ex.GetType().Name);
					if (statusText != null)
					{
						statusText.Text = "Could not disconnect — manage the saved connection to try again";
					}
					GoogleCalendarConnectWindow.ShowFor(this);
				}
			});
			signOut.Margin = new Thickness(0.0, 0.0, 8.0, 0.0);
			buttons.Children.Add(signOut);
		}
		buttons.Children.Add(HubButton(calendar ? "Manage" : "Connect", delegate { GoogleCalendarConnectWindow.ShowFor(this); }));
		Register("start.google", row);
		return row;
	}

	// The Start background pictures (thumbnails decoded off the UI thread at their display size).
	private FrameworkElement StartBackgroundPicker()
	{
		StackPanel host = new StackPanel();
		host.Children.Add(new TextBlock { Text = HubCatalog.Title("start.background"), FontFamily = SegoeUi, FontSize = 13.5, Foreground = _pal.Ink, Margin = new Thickness(0.0, 0.0, 0.0, 8.0) });
		WrapPanel wrap = new WrapPanel();
		List<string> presets;
		try
		{
			presets = Wallpapers.Presets();
		}
		catch
		{
			presets = new List<string>();
		}
		int px = DevicePixels(70.0);
		StartScreen start = _start!;
		foreach (string wp in presets)
		{
			string path = wp;
			Border face = new Border { Width = 72.0, Height = 45.0, BorderBrush = _pal.CardBorder, BorderThickness = new Thickness(1.0), Background = _pal.Field };
			Button b = new Button
			{
				Template = _pal.PlainTemplate,
				Style = BareButton,
				Content = face,
				Margin = new Thickness(0.0, 0.0, 6.0, 6.0),
				Cursor = Cursors.Hand,
				ToolTip = Path.GetFileNameWithoutExtension(wp)
			};
			b.SetResourceReference(FrameworkElement.FocusVisualStyleProperty, "Metro81.Focus");
			AutomationProperties.SetName(b, "Start background " + Path.GetFileNameWithoutExtension(wp));
			b.Click += delegate { start.ApplyStartWallpaper(path); };
			ReadAsync(() => Thumb(path, px), delegate(BitmapSource? bmp)
			{
				if (bmp != null)
				{
					face.Background = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
				}
			});
			wrap.Children.Add(b);
		}
		host.Children.Add(wrap);
		return host;
	}

	private FrameworkElement StartColourPicker()
	{
		StackPanel host = new StackPanel();
		host.Children.Add(new TextBlock { Text = HubCatalog.Title("start.bgcolor"), FontFamily = SegoeUi, FontSize = 13.5, Foreground = _pal.Ink, Margin = new Thickness(0.0, 0.0, 0.0, 8.0) });
		WrapPanel strip = new WrapPanel();
		StartScreen start = _start!;
		foreach (string hex in Palette)
		{
			string h = hex;
			Button b = new Button
			{
				Template = _pal.PlainTemplate,
				Style = BareButton,
				Content = new Border { Width = 24.0, Height = 24.0, Background = HubPalette.Frozen(HubPalette.ParseHex(hex, Colors.Gray)) },
				Margin = new Thickness(0.0, 0.0, 4.0, 4.0),
				Cursor = Cursors.Hand,
				ToolTip = hex
			};
			b.SetResourceReference(FrameworkElement.FocusVisualStyleProperty, "Metro81.Focus");
			AutomationProperties.SetName(b, "Start background colour " + hex);
			b.Click += delegate { start.ApplyStartColor(h); };
			strip.Children.Add(b);
		}
		host.Children.Add(strip);
		return host;
	}
}
