#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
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
// A window that is only open does not keep it either. Measured: one file window on the device is 65 MB of private memory in this
// process, most of it the graphics driver's own, and while the device lives every further window leaves some MB that only its end
// gives back. So once nobody has touched any of them for a while (RestSeconds) they go on in software, as they began, and take the
// device again in the first pause after somebody came back (PauseMs): a new device stops every picture of ours for 100 ms, and on a
// busy PC for half a second and more. Who scrolls at once does that in software until then.
//
// What WPF does here, measured: a render target takes the process mode only when its own mode is written with a different
// value, hence the two writes. A device has no release call; it goes away at a composition pass after its last user is gone,
// two passes in practice. A hidden window does not render, so another visible window is invalidated for those passes.
internal static class RenderDevice
{
	private const int ReleasePasses = 2;

	private const int PassIntervalMs = 150;

	internal static double KeepSeconds = 25.0;   // (a minimized window may come back at once)

	internal static double RestSeconds = 120.0;   // (somebody may read for a while, and each new device leaves 0.1 MB in the driver)

	private const long PauseMs = 350L;

	internal static bool QaAsBefore;             // (the memory lab: every window keeps the device while it is open, and what opens beside it uses it too)

	private const long DwellMs = 250L;           // (the pointer only crossed a window on its way)

	private static bool _held, _start;

	private static int _passes;

	private sealed class Follower
	{
		internal Window W = null!;
		internal bool Drawn, OnCard, Uses;
		internal long Last, Entered;      // when somebody last did something in it, and when the pointer came
		internal Func<bool>? Moves;

		internal bool Open => Drawn && W.IsVisible && W.WindowState != WindowState.Minimized;

		internal bool Shown => Open && Large(W);
	}

	// The calculator, the Run box or a question is drawn by the processor in 2 or 3 ms: not worth 65 MB and a device.
	private const double LargePixels = 400000.0;

	private static bool Large(FrameworkElement w)
	{
		if (QaAsBefore)
		{
			return true;
		}
		double scale = VisualTreeHelper.GetDpi(w).DpiScaleX;
		return w.ActualWidth * w.ActualHeight * scale * scale >= LargePixels;
	}

	private static readonly List<Follower> Followers = new List<Follower>();

	private static DispatcherTimer? _keep, _look, _wake;

	private static bool Wanted => SettingsStore.FastSnapshot.WindowsOnCard && !Slipstream.Resting && HasCard;

	private static bool? _hasCard;

	// (one that Windows itself imitates would be no faster than we are)
	private static bool HasCard => _hasCard ??= RenderCapability.Tier >> 16 >= 2;

	// A window of ours, from the moment it has its handle. moves: true while it shows something that moves by itself.
	internal static void Follow(Window w, Func<bool>? moves = null)
	{
		if (!App.ProcessSoftwareRendering)
		{
			return;
		}
		Follower f = new Follower { W = w, Moves = moves, Last = Environment.TickCount64 };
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
				f.Last = Environment.TickCount64;
				See();
			});
		};
		w.Activated += delegate { Touch(f); };
		w.PreviewKeyDown += delegate { Touch(f); };
		w.PreviewMouseDown += delegate { Touch(f); };
		w.PreviewMouseWheel += delegate { Touch(f); };
		w.PreviewDragOver += delegate { Touch(f); };
		w.PreviewTouchDown += delegate { Touch(f); };
		w.MouseEnter += delegate { f.Entered = Environment.TickCount64; };
		w.PreviewMouseMove += delegate
		{
			if (f.Uses || w.IsActive || Environment.TickCount64 - f.Entered >= DwellMs)
			{
				Touch(f);
			}
		};
		w.SizeChanged += delegate
		{
			if (f.Drawn && !f.Uses && Large(w))
			{
				Touch(f);
			}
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

	// Every move of the pointer comes here: a window that cannot have the device (too small, a game is in front, switched off) only notes it.
	private static void Touch(Follower f)
	{
		f.Last = Environment.TickCount64;
		if (f.Uses || !f.Shown || !Wanted)
		{
			return;
		}
		if (_held)
		{
			See();
			return;
		}
		if (_wake == null)
		{
			_wake = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120.0) };
			_wake.Tick += delegate { Woken(); };
		}
		_wake.Start();
	}

	// Somebody came back to a window that had given the device back: it takes it again when nothing moves and nothing is held.
	private static void Woken()
	{
		long last = long.MinValue / 2;
		foreach (Follower f in Followers)
		{
			last = f.Shown && !f.Uses ? Math.Max(last, f.Last) : last;
		}
		long quiet = Environment.TickCount64 - last;
		if (_held || quiet >= RestSeconds * 1000.0)
		{
			_wake!.Stop();
		}
		else if (quiet >= PauseMs && !Frames.Moves && Mouse.LeftButton == MouseButtonState.Released)
		{
			_wake!.Stop();
			See();
		}
	}

	// Somebody has done something in one of our windows just now, a small one too.
	internal static bool InUse(long ms) => !App.ProcessSoftwareRendering || Followers.Exists(f => f.Open && Environment.TickCount64 - f.Last < ms);

	// Who needs the device now. Also asked when a game begins or ends and when the setting changes.
	internal static void See()
	{
		if (!App.ProcessSoftwareRendering)
		{
			return;
		}
		try
		{
			bool wanted = Wanted, any = false, rests = false;
			long now = Environment.TickCount64;
			foreach (Follower f in Followers.ToArray())
			{
				f.Uses = wanted && f.Shown && (QaAsBefore || now - f.Last < RestSeconds * 1000.0 || f.Moves?.Invoke() == true);
				any |= f.Uses;
				rests |= f.Shown && !f.Uses;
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
				_wake?.Stop();
				_release?.Stop();
				if (_look == null)
				{
					_look = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(Math.Min(10.0, RestSeconds / 4.0)) };
					_look.Tick += delegate { See(); };
				}
				_look.Start();
				return;
			}
			_look?.Stop();
			if (_held && !_start)
			{
				if (!wanted || rests || !Followers.Exists(f => f.OnCard))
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
				_keep.Start();   // (one that runs goes on: what happens in other windows does not put it off)
			}
		}
		catch (Exception ex)
		{
			Logger.Log("[render] windows on the device: " + ex.Message);
		}
	}

	private static bool _others;

	// What else opens while the device is up (a menu, Quick Search, a card, a preview) would come up on it, and for each of them the
	// driver keeps some MB until the device goes. They stay in software, as at any other time. Their first size comes before their
	// first picture. Where Metro Start holds the device, for its user all session long, the large ones (the search pane, the app
	// list) come up on it as they always did: they slide over half a screen.
	private static void KeepOthersOff()
	{
		if (_others)
		{
			return;
		}
		_others = true;
		SizeChangedEventHandler sized = delegate(object sender, SizeChangedEventArgs e)
		{
			if (_held && !QaAsBefore && sender is FrameworkElement v && sender is not StartScreen && !(_start && Large(v)) && !Followers.Exists(f => ReferenceEquals(f.W, v)) && PresentationSource.FromVisual(v) is HwndSource { CompositionTarget: HwndTarget target })
			{
				Small(target);
			}
		};
		EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.SizeChangedEvent, sized);
		if (typeof(System.Windows.Controls.Primitives.Popup).Assembly.GetType("System.Windows.Controls.Primitives.PopupRoot") is Type popup)
		{
			EventManager.RegisterClassHandler(popup, FrameworkElement.SizeChangedEvent, sized);
		}
	}

	private static void Hold()
	{
		KeepOthersOff();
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
				if (Followers.Exists(f => f.Open))
				{
					AfterWindow.Closed();   // (a window that stays has pictures of before waiting to be collected: as after one that closed)
				}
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
