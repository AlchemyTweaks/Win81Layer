#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// Lighter rendering (App.ProcessSoftwareRendering) keeps the whole process in software, so there is no Direct3D device and
// nothing on the start path waits for one. Metro Start is the one surface that cannot do without it: a full-screen fade in
// software is about 44 fps at a full core, on the device 144 fps. So Metro Start alone comes up on the device while it shows.
// With the Windows 7 Start menu that is rare, and the device goes back at hide. A user whose Start is Metro Start keeps it
// for the session: each open would otherwise pay for a cold device (about 80 ms, seconds on a busy machine).
//
// Our own large windows (files, settings, the task manager) use it too while they are open: in software a picture of the file list
// takes 16 to 23 ms on a full HD screen, on the device 2 to 5, and a screen of 144 Hz wants one every 7. Their first picture still
// comes from the processor, so a window opens as soon as before, and it changes over once it stands there. Menus, hints and the bars
// stay in software. The device goes back as soon as the last window has closed (without a window it is gone anyway, and the next
// one would wait for a new one: 155 to 214 ms to open instead of 75), and some time after the last one was minimized.
//
// What WPF does here, measured: a render target takes the process mode only when its own mode is written with a different
// value, hence the two writes. A device has no release call; it goes away at a composition pass after its last user is gone,
// two passes in practice. A hidden window does not render, so another visible window is invalidated for those passes.
internal static class RenderDevice
{
	private const int ReleasePasses = 2;

	private const int PassIntervalMs = 150;

	internal static double KeepSeconds = 25.0;   // (a minimized window may come back at once)

	private static bool _held, _start;

	private static int _passes;

	private sealed class Follower
	{
		internal Window W = null!;
		internal bool Drawn, OnCard, Uses;
	}

	private static readonly List<Follower> Followers = new List<Follower>();

	private static DispatcherTimer? _keep;

	private static bool Wanted => SettingsStore.FastSnapshot.WindowsOnCard && !Slipstream.Resting && HasCard;

	private static bool? _hasCard;

	// (one that Windows itself imitates would be no faster than we are)
	private static bool HasCard => _hasCard ??= RenderCapability.Tier >> 16 >= 2;

	// A window of ours, from the moment it has its handle.
	internal static void Follow(Window w)
	{
		if (!App.ProcessSoftwareRendering)
		{
			return;
		}
		Follower f = new Follower { W = w };
		Followers.Add(f);
		if (RenderOptions.ProcessRenderMode == RenderMode.Default && PresentationSource.FromVisual(w) is HwndSource { CompositionTarget: not null } source)
		{
			source.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;   // (a first picture on the device takes 200 ms and more)
		}
		w.ContentRendered += delegate
		{
			// (after what else the first picture has set going)
			w.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				f.Drawn = true;
				See();
			});
		};
		w.IsVisibleChanged += delegate { See(); };
		w.StateChanged += delegate { See(); };
		w.Closed += delegate
		{
			Followers.Remove(f);
			f.Uses = false;
			See();
		};
	}

	// Who needs the device now. Also asked when a game begins or ends and when the setting changes.
	internal static void See()
	{
		if (!App.ProcessSoftwareRendering)
		{
			return;
		}
		try
		{
			bool wanted = Wanted, any = false;
			foreach (Follower f in Followers.ToArray())
			{
				f.Uses = wanted && f.Drawn && f.W.IsVisible && f.W.WindowState != WindowState.Minimized;
				any |= f.Uses;
				if (f.Uses && !f.OnCard)
				{
					Hold();
					ChangeOver(f.W);
					f.OnCard = true;
				}
			}
			if (any)
			{
				_keep?.Stop();
				_release?.Stop();
			}
			else if (_held && !_start)
			{
				if (!wanted || !Followers.Exists(f => f.OnCard))
				{
					_keep?.Stop();
					GiveBack();
					return;
				}
				if (_keep == null)
				{
					_keep = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(KeepSeconds) };
					_keep.Tick += delegate
					{
						_keep!.Stop();
						if (_held && !_start && !Followers.Exists(f => f.Uses))
						{
							GiveBack();
						}
					};
				}
				_keep.Stop();
				_keep.Start();
			}
		}
		catch (Exception ex)
		{
			Logger.Log("[render] windows on the device: " + ex.Message);
		}
	}

	private static void Hold()
	{
		_release?.Stop();
		_held = true;
		RenderOptions.ProcessRenderMode = RenderMode.Default;
	}

	internal static bool OnCard(Window w) => App.ProcessSoftwareRendering ? QaOnCard(w) : HasCard;

	internal static bool QaOnCard(Window w) => Followers.Exists(f => ReferenceEquals(f.W, w) && f.OnCard);

	private static void ChangeOver(Window w)
	{
		if (PresentationSource.FromVisual(w) is HwndSource { CompositionTarget: not null } source)
		{
			source.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
			source.CompositionTarget.RenderMode = RenderMode.Default;
		}
	}

	// A menu or a hint made while the device is up: small, soon gone, and see-through ones are slower there.
	internal static void Small(HwndTarget target)
	{
		if (App.ProcessSoftwareRendering && RenderOptions.ProcessRenderMode == RenderMode.Default && target.RenderMode != RenderMode.SoftwareOnly)
		{
			target.RenderMode = RenderMode.SoftwareOnly;
		}
	}

	private static uint _handlesAtHide;

	private static DispatcherTimer? _release;

	// True from a Metro Start show until the device is given back.
	internal static bool Held => _held;

	// UI thread, before the surface's first frame.
	internal static void SurfaceShown(Window surface)
	{
		if (!App.ProcessSoftwareRendering)
		{
			return;
		}
		try
		{
			if (_start)
			{
				return;
			}
			_start = true;
			_keep?.Stop();
			Hold();
			ChangeOver(surface);
			Logger.Log("[render] Metro Start on the Direct3D device");
		}
		catch (Exception ex)
		{
			Logger.Log("[render] device for Metro Start: " + ex.Message);
		}
	}

	// UI thread, once the surface is hidden.
	internal static void SurfaceHidden()
	{
		if (!_start || !SettingsStore.FastSnapshot.Win7StartMenuEnabled)
		{
			return;
		}
		_start = false;
		if (!Followers.Exists(f => f.Uses))
		{
			GiveBack();
		}
	}

	private static void GiveBack()
	{
		try
		{
			_held = false;
			foreach (Follower f in Followers)
			{
				f.OnCard = false;
			}
			RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
			// The surface, and whatever was created while the device was up (a menu, a pane, a flyout). A target asked for
			// software stays as it is; a target already in software does not notice these writes.
			foreach (PresentationSource source in PresentationSource.CurrentSources)
			{
				if (source is HwndSource { IsDisposed: false } hwnd && hwnd.CheckAccess() && hwnd.CompositionTarget is HwndTarget { RenderMode: RenderMode.Default } target)
				{
					target.RenderMode = RenderMode.SoftwareOnly;
					target.RenderMode = RenderMode.Default;
				}
			}
			GetProcessHandleCount(GetCurrentProcess(), out _handlesAtHide);
			_passes = 0;
			if (_release == null)
			{
				_release = new DispatcherTimer(DispatcherPriority.Background)
				{
					Interval = TimeSpan.FromMilliseconds(PassIntervalMs)
				};
				_release.Tick += ReleaseTick;
			}
			_release.Start();
		}
		catch (Exception ex)
		{
			Logger.Log("[render] device release: " + ex.Message);
		}
	}

	private static void ReleaseTick(object? sender, EventArgs e)
	{
		try
		{
			if (++_passes > ReleasePasses)
			{
				_release?.Stop();
				GetProcessHandleCount(GetCurrentProcess(), out uint handles);
				Logger.Log($"[render] device given back: handles {_handlesAtHide} -> {handles}");
				return;
			}
			foreach (Window w in Application.Current.Windows)
			{
				if (w.IsVisible)
				{
					w.InvalidateVisual();
					return;
				}
			}
		}
		catch (Exception ex)
		{
			Logger.Log("[render] device release pass: " + ex.Message);
		}
	}

	[DllImport("kernel32.dll")]
	private static extern nint GetCurrentProcess();

	[DllImport("kernel32.dll")]
	private static extern bool GetProcessHandleCount(nint process, out uint count);
}
