#nullable enable

using System;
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
// What WPF does here, measured: a render target takes the process mode only when its own mode is written with a different
// value, hence the two writes. A device has no release call; it goes away at a composition pass after its last user is gone,
// two passes in practice. A hidden window does not render, so another visible window is invalidated for those passes.
internal static class RenderDevice
{
	private const int ReleasePasses = 2;

	private const int PassIntervalMs = 150;

	private static bool _held;

	private static int _passes;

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
			_release?.Stop();
			if (_held)
			{
				return;
			}
			_held = true;
			RenderOptions.ProcessRenderMode = RenderMode.Default;
			if (PresentationSource.FromVisual(surface) is HwndSource { CompositionTarget: not null } source)
			{
				source.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
				source.CompositionTarget.RenderMode = RenderMode.Default;
			}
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
		if (!_held || !SettingsStore.FastSnapshot.Win7StartMenuEnabled)
		{
			return;
		}
		try
		{
			_held = false;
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
