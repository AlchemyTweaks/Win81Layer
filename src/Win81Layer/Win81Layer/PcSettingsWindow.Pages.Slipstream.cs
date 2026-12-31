#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// "Slipstream": what happens while a game is in front, the programs that close for it, what counts as a game, the light way
// of running, and the Activity window.
public partial class PcSettingsWindow
{
	private bool _slipAdding;

	private List<ActivityModel.App>? _slipRunning;

	internal static List<ActivityModel.App>? QaRunning;

	private ScrollViewer SlipstreamPage()
	{
		Pg pg = new Pg(this, "slipstream");
		AppSettings s = SettingsStore.FastSnapshot;
		void Dim(FrameworkElement row)
		{
			row.IsEnabled = s.Slipstream;
			row.Opacity = s.Slipstream ? 1.0 : 0.5;
			pg.Add(row);
		}
		(int programs, long memory) = SlipstreamEase.Last;
		pg.Header("While you play");
		pg.Add(ToggleRow("slipstream.on", s.Slipstream, delegate(bool v)
		{
			HubSettings.Update(x => x.Slipstream = v);
			Slipstream.Forget();
			RebuildCurrentPage();
		}, "The launcher sees when a game fills a screen and rests: no hook on the mouse, no refreshing, its memory given back. It wakes the moment you go to another window or use the taskbar. The game itself is never changed.",
			secondary: Slipstream.Playing ? "On now for " + Slipstream.Game : programs > 0 ? "Last time " + programs + " background processes stepped back" : "Starts by itself when a game is in front"));
		Dim(ToggleRow("slipstream.ease", s.SlipEase, delegate(bool v) { HubSettings.Update(x => x.SlipEase = v); },
			"Programs in the background get Windows' efficiency mode, a lower priority, and memory that goes first when the game needs some. Voice, recording, sound, anti-cheat, mice, keyboards and Windows itself are left alone, and everything is put back after the game.",
			secondary: "Put back when the game ends"));
		Dim(ToggleRow("slipstream.winkey", s.SlipNoWinKey, delegate(bool v) { HubSettings.Update(x => x.SlipNoWinKey = v); }, secondary: "Only while the game is in front"));

		pg.Header("Close for a game");
		string[] close = Slipstream.ListOf(s.SlipClose);
		foreach (string path in close)
		{
			Dim(PathRow(path, null, "Remove", delegate { HubSettings.Update(x => x.SlipClose = Slipstream.WithPath(x.SlipClose, path, false)); }));
		}
		Dim(ButtonRow("slipstream.close", _slipAdding ? "Done" : "Choose", delegate
		{
			_slipAdding = !_slipAdding;
			_slipRunning = null;
			RebuildCurrentPage();
			if (_slipAdding)
			{
				ReadRunning();
			}
		}, "The one thing that really frees memory", "They close as with their own X, and one that asks to save something stays open."));
		if (_slipAdding)
		{
			List<ActivityModel.App>? running = QaRunning ?? _slipRunning;
			if (running == null)
			{
				pg.Add(InlineNote("Looking at what is running…"));
			}
			else
			{
				foreach (ActivityModel.App a in running.Where(a => a.Path != null && !a.Guarded && !SlipstreamEase.Kept(ProcessPaths.Stem(a.Path)) && !close.Contains(a.Path, StringComparer.OrdinalIgnoreCase) && a.Rows.Any(r => r.Session != 0u)).OrderByDescending(a => a.Memory).Take(8))
				{
					Dim(PathRow(a.Path!, "Uses " + ActivityModel.Size(a.Memory) + " now", "Close it", delegate { HubSettings.Update(x => x.SlipClose = Slipstream.WithPath(x.SlipClose, a.Path!, true)); }, a.Name));
				}
			}
		}
		if (close.Length > 0)
		{
			Dim(ToggleRow("slipstream.reopen", s.SlipReopen, delegate(bool v) { HubSettings.Update(x => x.SlipReopen = v); }));
		}

		pg.Header("Games");
		foreach (string path in Slipstream.ListOf(s.SlipGames))
		{
			Dim(PathRow(path, "Added by you", "Remove", delegate
			{
				HubSettings.Update(x => x.SlipGames = Slipstream.WithPath(x.SlipGames, path, false));
				Slipstream.Forget();
			}));
		}
		foreach (string path in Slipstream.ListOf(s.SlipNotGames))
		{
			Dim(PathRow(path, "Not a game", "Remove", delegate
			{
				HubSettings.Update(x => x.SlipNotGames = Slipstream.WithPath(x.SlipNotGames, path, false));
				Slipstream.Forget();
			}));
		}
		if (Slipstream.LastPath.Length > 0 && !Slipstream.ListOf(s.SlipNotGames).Contains(Slipstream.LastPath, StringComparer.OrdinalIgnoreCase))
		{
			string last = Slipstream.LastPath;
			Dim(PathRow(last, "Seen as a game last", "Not a game", delegate
			{
				HubSettings.Update(delegate(AppSettings x)
				{
					x.SlipNotGames = Slipstream.WithPath(x.SlipNotGames, last, true);
					x.SlipGames = Slipstream.WithPath(x.SlipGames, last, false);
				});
				Slipstream.Forget();
			}));
		}
		Dim(ButtonRow("slipstream.games", "Add…", AddGame, "Most games are found by themselves. Add one that is not"));

		pg.Header("Out of sight");
		string[] rest = MinimizedRest.Now;
		pg.Add(ToggleRow("slipstream.minimized", s.RestMinimized, delegate(bool v)
		{
			HubSettings.Update(x => x.RestMinimized = v);
			MinimizedRest.Apply();
			RebuildCurrentPage();
		}, "Half a minute after its last window was minimized, a program's helpers get Windows' efficiency mode and a lower priority, and all of it memory that goes first when something else needs it. What plays or records sound, what is hard at work, calls, terminals and editors are left alone.",
			secondary: rest.Length > 0 ? "Now: " + string.Join(", ", rest.Take(4)) + (rest.Length > 4 ? " and " + (rest.Length - 4) + " more" : "") : "As before the moment a window comes back"));

		pg.Header("Memory");
		MemorySavers.State savers = MemorySavers.Now;
		FrameworkElement saver = ButtonRow("slipstream.savers", savers switch { MemorySavers.State.Off => "Switch on", MemorySavers.State.On => "On", _ => "Put back" }, delegate
		{
			MemorySavers.Set(savers == MemorySavers.State.Off, delegate { RebuildCurrentPage(); });
		}, savers switch
		{
			MemorySavers.State.Off => "Switched off on this PC. Programs at rest hold more memory than they need to",
			MemorySavers.State.On => "On, as Windows comes",
			MemorySavers.State.AfterRestart => "Switched on here. Works in full after the next restart",
			_ => "On since you switched them on here"
		}, "Windows can compress the memory of programs at rest and keep one copy of pages that are equal. Its service SysMain does it, and many tweaks switch it off. On our test machine with 3 GB, Windows at rest took 180 to 490 MB less with it. It costs a little work of the processor now and then.");
		if (savers == MemorySavers.State.On)
		{
			(saver.IsEnabled, saver.Opacity) = (false, 0.6);
		}
		pg.Add(saver);

		pg.Header("Light mode");
		pg.Add(ChoiceRow("slipstream.lite", new[] { "By itself", "Always", "Never" }, Math.Max(0, Array.IndexOf(Lite.Choices, s.LiteMode)), delegate(int i)
		{
			HubSettings.Update(x => x.LiteMode = Lite.Choices[i]);
			Lite.Forget();
			RebuildCurrentPage();
		}, "By itself: on battery, and on a PC with up to 8 GB of memory or 4 processor threads. The launcher rests sooner and gives its memory back sooner, and the cards on the desktop refresh less often. Nothing looks different.",
			secondary: Lite.Reason switch { Lite.Why.Battery => "On now: the PC runs on battery", Lite.Why.SmallPc => "On now: this PC has little memory or few cores", Lite.Why.Chosen => "On now", _ => "Off now" } + "  ·  this PC: " + Hardware.Say(Hardware.Now, PowerStatus.Read().present)));

		pg.Header("Activity");
		pg.Add(ButtonRow("slipstream.activity", "Open", delegate { ActivityWindow.Show(); }, "What runs, what it takes, and what starts with Windows"));
		pg.Add(ToggleRow("slipstream.taskmgr", s.OwnTaskManager, delegate(bool v)
		{
			HubSettings.Update(x => x.OwnTaskManager = v);
			(Application.Current as App)?.ApplyTaskManagerKeys();
		}, "If the launcher itself does not answer, Windows' own Task Manager opens instead.", secondary: "Ctrl+Shift+Esc and the menus. Windows' own is one click away in it"));
		return pg.Done();
	}

	private FrameworkElement PathRow(string path, string? note, string button, Action act, string? name = null)
	{
		Grid row = RowShell(name ?? (File.Exists(path) ? Slipstream.NameOf(path) : Path.GetFileNameWithoutExtension(path)), note ?? Path.GetFileName(path), null, HubButton(button, delegate
		{
			act();
			RebuildCurrentPage();
		}), out _);
		row.ToolTip = path;
		return row;
	}

	private void ReadRunning()
	{
		Task.Run(delegate
		{
			List<ActivityModel.App>? apps = null;
			try
			{
				using ActivityModel m = new ActivityModel();
				apps = m.Read()?.Apps;
			}
			catch (Exception ex)
			{
				Logger.Log("Slipstream page: " + ex.Message);
			}
			Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				_slipRunning = apps ?? new List<ActivityModel.App>();
				if (_slipAdding && CurrentPage == "slipstream")
				{
					RebuildCurrentPage();
				}
			});
		});
	}

	private void AddGame()
	{
		Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { Title = "Choose the game's program", Filter = "Programs (*.exe)|*.exe", CheckFileExists = true };
		if (d.ShowDialog(this) == true)
		{
			string path = d.FileName;
			HubSettings.Update(delegate(AppSettings x)
			{
				x.SlipGames = Slipstream.WithPath(x.SlipGames, path, true);
				x.SlipNotGames = Slipstream.WithPath(x.SlipNotGames, path, false);
			});
			Slipstream.Forget();
			RebuildCurrentPage();
		}
	}
}
