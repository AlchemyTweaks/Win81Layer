using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Win81Layer;

public sealed class TaskbarManager
{
	private readonly List<TaskbarWindow> _bars = new List<TaskbarWindow>();

	private TaskbarWindow[] _wheelRouteBars = Array.Empty<TaskbarWindow>();

	private bool _active;

	private bool _displayHooked;

	private DispatcherTimer? _displayDebounce;

	private DispatcherTimer? _pinSettle;

	private int _pinSettleChecks;

	private long _pinRevision;

	private bool _rebuilding;

	public bool IsActive => _active;
	internal int BarCountForDiagnostics => _bars.Count;

	internal IReadOnlyList<TaskbarWindow> Bars => _bars;

	public event Action? StartRequested;

	public event Action? StartPeekRequested;

	public event Action<bool>? StartPeekEnded;

	public void Activate()
	{
		PerfProbe.Refuse("TaskbarManager.Activate");
		if (_active)
		{
			return;
		}
		BootTimeline.Mark("Activate enter");
		Screen[] allScreens = Screen.AllScreens;
		TaskbarWorkArea.BeginSession(allScreens);
		AppBar.HideNativeTaskbar();
		CreateBars(allScreens);
		_active = true;
		StartPinSettle();
		if (!_displayHooked)
		{
			SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
			_displayHooked = true;
		}
		PointerSize.ScreensChanged();
		Logger.Log($"Taskbar activated on {allScreens.Length} monitor(s){(_roles.Length > 1 ? " with a menu bar" : _roles[0] == BarRole.One ? " as one island" : "")}");
		BootTimeline.Mark("Activate exit");
	}

	// The monitor the user looks at first. Stable: the others keep their order.
	internal static IEnumerable<Screen> InBarOrder(IEnumerable<Screen> screens)
	{
		return screens.OrderByDescending((Screen s) => s.Primary);
	}

	private void CreateBars(IEnumerable<Screen> screens)
	{
		_roles = TaskbarWindow.RolesFor(SettingsStore.Load());
		// the menu bar first: it is the one with Start and the tray, and the dock's work area counts its strip
		foreach (Screen screen in InBarOrder(screens))
		{
			foreach (BarRole role in _roles)
			{
				TaskbarWindow bar = new TaskbarWindow(role);
				bar.StartRequested += delegate { StartRequested?.Invoke(); };
				bar.StartPeekRequested += delegate { StartPeekRequested?.Invoke(); };
				bar.StartPeekEnded += delegate(bool commit) { StartPeekEnded?.Invoke(commit); };
				bar.StartOn(screen);
				_bars.Add(bar);
			}
		}
		Volatile.Write(ref _wheelRouteBars, _bars.ToArray());
	}

	private BarRole[] _roles = { BarRole.Whole };

	// One bar or two (AppSettings.MenuBar, BarsJoined) was changed: the bars are made again when they are not what is asked for.
	internal void SyncRoles()
	{
		TraySymbols.Reload();
		if (_active && !_rebuilding && !_roles.SequenceEqual(TaskbarWindow.RolesFor(SettingsStore.Load())))
		{
			RebuildForDisplays("Bars: " + string.Join(" and ", TaskbarWindow.RolesFor(SettingsStore.Load())));
		}
	}

	private void StartPinSettle()
	{
		_pinRevision = TaskbarPins.Revision;
		_pinSettleChecks = 0;
		_pinSettle ??= new DispatcherTimer(DispatcherPriority.Background)
		{
			Interval = TimeSpan.FromSeconds(3.0)
		};
		_pinSettle.Stop();
		_pinSettle.Tick -= OnPinSettleTick;
		_pinSettle.Tick += OnPinSettleTick;
		_pinSettle.Start();
	}

	private void OnPinSettleTick(object? sender, EventArgs e)
	{
		if (!_active || ++_pinSettleChecks >= 4)
		{
			_pinSettle?.Stop();
		}
		if (!_active)
		{
			return;
		}
		TaskbarPins.Load();
		long current = TaskbarPins.Revision;
		if (current != _pinRevision)
		{
			_pinRevision = current;
			Logger.Log($"Pin state settled at revision {current}; refreshing all monitor taskbars once");
			TaskbarWindow.ReloadPins();
		}
	}

	private void OnDisplayChanged(object? sender, EventArgs e)
	{
		//IL_006c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0071: Unknown result type (might be due to invalid IL or missing references)
		//IL_0088: Expected O, but got Unknown
		System.Windows.Application current = System.Windows.Application.Current;
		Dispatcher disp = ((current != null) ? ((DispatcherObject)current).Dispatcher : null);
		if (disp == null)
		{
			return;
		}
		if (!disp.CheckAccess())
		{
			disp.BeginInvoke((Delegate)(Action)delegate
			{
				OnDisplayChanged(sender, e);
			}, Array.Empty<object>());
			return;
		}
		if (_displayDebounce == null)
		{
			_displayDebounce = new DispatcherTimer
			{
				Interval = TimeSpan.FromMilliseconds(900L)
			};
		}
		_displayDebounce.Stop();
		_displayDebounce.Tick -= OnDisplayDebounceTick;
		_displayDebounce.Tick += OnDisplayDebounceTick;
		_displayDebounce.Start();
	}

	private void OnDisplayDebounceTick(object? sender, EventArgs e)
	{
		DispatcherTimer? displayDebounce = _displayDebounce;
		if (displayDebounce != null)
		{
			displayDebounce.Stop();
		}
		PointerSize.ScreensChanged();
		if (_active && !_rebuilding)
		{
			RebuildForDisplays();
		}
	}

	private void RebuildForDisplays(string why = "Display topology/DPI changed")
	{
		_rebuilding = true;
		try
		{
			Screen[] screens = Screen.AllScreens;
			Logger.Log($"{why}: rebuilding {_bars.Count} bar(s) for {screens.Length} monitor(s)");
			TaskbarWorkArea.BeginSession(screens);
			foreach (TaskbarWindow bar in _bars)
			{
				bar.StopBar();
			}
			_bars.Clear();
			AppBar.HideNativeTaskbar();
			CreateBars(screens);
			TaskbarWorkArea.NudgeWindows();
			Widgets.ScreensChanged();
			StartPinSettle();
			SchedulePostRebuildRepaint();
		}
		catch (Exception ex)
		{
			Logger.Log("Taskbar display rebuild failed: " + ex.Message);
		}
		finally
		{
			_rebuilding = false;
		}
	}

	// After a topology/DPI rebuild, force each freshly-created bar to re-present on its target monitor once
	// the new windows have laid out. Without this the SECONDARY monitor's bar can stay blank (visible +
	// topmost but painting nothing) until the shell is restarted. Scheduled at Background priority so it runs
	// after the initial render; harmless on the primary bar (a no-op re-present).
	private void SchedulePostRebuildRepaint()
	{
		System.Windows.Application app = System.Windows.Application.Current;
		Dispatcher disp = ((app != null) ? ((DispatcherObject)app).Dispatcher : null);
		if (disp == null)
		{
			return;
		}
		disp.BeginInvoke((Delegate)(Action)delegate
		{
			foreach (TaskbarWindow bar in _bars)
			{
				try
				{
					bar.RepresentOnMonitor();
				}
				catch
				{
				}
			}
		}, (DispatcherPriority)4, Array.Empty<object>());
	}

	internal void RebuildForDiagnostics()
	{
		if (!_active || _rebuilding)
		{
			throw new InvalidOperationException("Taskbar manager is not ready for a topology rebuild.");
		}
		RebuildForDisplays();
	}

	// stayHidden: the launcher starts again at once, so Windows' own bar does not come up in between.
	public void Deactivate(bool stayHidden = false)
	{
		_active = false;
		_pinSettle?.Stop();
		foreach (TaskbarWindow b in _bars)
		{
			b.StopBar();
		}
		_bars.Clear();
		Volatile.Write(ref _wheelRouteBars, Array.Empty<TaskbarWindow>());
		if (!stayHidden)
		{
			AppBar.ShowNativeTaskbar();
		}
		ScreenRoom.GiveBack();
	}

	// Shell clock consumers (UI thread). Each bar has its own guard: a bar that keeps failing never stops the other.
	internal void ClockRefreshAll()
	{
		foreach (TaskbarWindow b in _bars)
		{
			try { b.ClockRefresh(); } catch (Exception ex) { ShellClock.LogFailure("taskbar refresh", ex); }
		}
	}

	internal void ClockFastAll()
	{
		foreach (TaskbarWindow b in _bars)
		{
			try { b.ClockFastTick(); } catch (Exception ex) { ShellClock.LogFailure("taskbar fast tick", ex); }
		}
	}

	internal void SlipstreamPaceAll()
	{
		foreach (TaskbarWindow b in _bars)
		{
			try { b.SlipstreamPace(); } catch (Exception ex) { ShellClock.LogFailure("taskbar pace", ex); }
		}
	}

	internal void ClockTelemetryAll()
	{
		foreach (TaskbarWindow b in _bars)
		{
			try { b.ClockTelemetry(); } catch (Exception ex) { ShellClock.LogFailure("taskbar telemetry", ex); }
		}
	}

	internal void ClockWakeAll()
	{
		foreach (TaskbarWindow b in _bars)
		{
			try { b.ClockWake(); } catch (Exception ex) { ShellClock.LogFailure("taskbar wake", ex); }
		}
	}

	public void CloseFlyoutsOutside(int x, int y)
	{
		foreach (TaskbarWindow b in _bars)
		{
			b.CloseFlyoutsOutside(x, y);
		}
	}

	// Every bar's clock and volume flyouts (they open where the Action Center does, at the tray end).
	internal void CloseTrayFlyouts(bool animate)
	{
		foreach (TaskbarWindow b in _bars)
		{
			try { b.CloseTrayFlyouts(animate); } catch (Exception ex) { Logger.Log("Closing the tray flyouts failed: " + ex.Message); }
		}
	}

	public bool HitsActionCenterButton(int x, int y)
	{
		foreach (TaskbarWindow b in _bars)
		{
			if (b.HitsActionCenterButton(x, y))
			{
				return true;
			}
		}
		return false;
	}

	// Light-dismiss exclusion for the Windows 7 Start menu: a press on any bar's Start button belongs to the toggle.
	public bool HitsStartButton(int x, int y)
	{
		foreach (TaskbarWindow b in _bars)
		{
			if (b.HitsStartButton(x, y))
			{
				return true;
			}
		}
		return false;
	}

	// The Start button rect (physical px) of the bar on the given monitor, for the Windows 7 Start menu placement.
	public bool TryGetStartButtonRect(Screen screen, out System.Drawing.Rectangle px)
	{
		foreach (TaskbarWindow b in _bars)
		{
			if (screen != null && string.Equals(b.ScreenDeviceName, screen.DeviceName, StringComparison.OrdinalIgnoreCase) && b.TryGetStartButtonRect(out px))
			{
				return true;
			}
		}
		px = System.Drawing.Rectangle.Empty;
		return false;
	}

	// The edge and the rect (physical px; of one that has stepped aside the place it comes back to) of the bar on the given
	// monitor, for anchoring the Action Center opened with Win+A.
	public bool TryGetBarPlacement(Screen screen, out string edge, out System.Drawing.Rectangle? barPx)
	{
		foreach (TaskbarWindow b in _bars)
		{
			if (screen != null && string.Equals(b.ScreenDeviceName, screen.DeviceName, StringComparison.OrdinalIgnoreCase))
			{
				edge = b.BarEdge;
				barPx = b.TryGetBodyPlace(out System.Drawing.Rectangle px) ? px : null;
				return true;
			}
		}
		edge = "Bottom";
		barPx = null;
		return false;
	}

	public bool TryRouteGlobalFlyoutMouseWheel(int x, int y, int delta)
	{
		foreach (TaskbarWindow bar in Volatile.Read(ref _wheelRouteBars))
		{
			if (bar.TryRouteGlobalFlyoutMouseWheel(x, y, delta))
			{
				return true;
			}
		}
		return false;
	}

	// Hook thread: a key for the bar whose clock or volume flyout is open.
	public bool TryRouteGlobalFlyoutKey(int vk)
	{
		foreach (TaskbarWindow bar in Volatile.Read(ref _wheelRouteBars))
		{
			if (bar.TryRouteGlobalFlyoutKey(vk))
			{
				return true;
			}
		}
		return false;
	}

	public void ShowDesktopMenu(int x, int y)
	{
		TaskbarWindow bar = null;
		foreach (TaskbarWindow b in _bars)
		{
			if (b.ContainsScreenPoint(x, y))
			{
				bar = b;
				break;
			}
		}
		if (bar == null && _bars.Count > 0)
		{
			bar = _bars[0];
		}
		bar?.ShowDesktopMenu(x, y);
	}

	internal void ShowFileMenu(int x, int y, DesktopPick pick)
	{
		TaskbarWindow bar = null;
		foreach (TaskbarWindow b in _bars)
		{
			if (b.ContainsScreenPoint(x, y))
			{
				bar = b;
				break;
			}
		}
		if (bar == null && _bars.Count > 0)
		{
			bar = _bars[0];
		}
		bar?.ShowFileMenu(x, y, pick);
	}
}
