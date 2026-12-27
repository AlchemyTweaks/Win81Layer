#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Threading;

namespace Win81Layer;

// As soon as any program on the PC listens through UI Automation (many do, not only screen readers), WPF describes every
// control of a new window to it before the first frame is drawn. This description of a window has its contents a moment
// after it has opened instead. With a screen reader running they are there from the start.
internal sealed class LatePeer : WindowAutomationPeer
{
	private static readonly TimeSpan Wait = TimeSpan.FromMilliseconds(350);

	private bool _ready;

	internal LatePeer(Window owner) : base(owner)
	{
		_ready = ScreenReader();
		if (!_ready)
		{
			DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle, owner.Dispatcher) { Interval = Wait };
			timer.Tick += delegate
			{
				timer.Stop();
				Complete();
			};
			timer.Start();
		}
	}

	internal bool Ready => _ready;

	protected override List<AutomationPeer>? GetChildrenCore() => _ready ? base.GetChildrenCore() : null;

	internal void Complete()
	{
		if (_ready)
		{
			return;
		}
		_ready = true;
		if (!Owner.IsVisible)
		{
			return;
		}
		ResetChildrenCache();
		InvalidatePeer();
		// what got the focus while the window opened
		if (Keyboard.FocusedElement is UIElement focused && Window.GetWindow(focused) == Owner)
		{
			Owner.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action)delegate
			{
				if (focused.IsKeyboardFocused)
				{
					CreatePeerForElement(focused)?.RaiseAutomationEvent(AutomationEvents.AutomationFocusChanged);
				}
			});
		}
	}

	private static bool ScreenReader()
	{
		int on = 0;
		return SystemParametersInfo(0x0046 /* SPI_GETSCREENREADER */, 0, ref on, 0) && on != 0;
	}

	[DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SystemParametersInfo(uint what, uint a, ref int value, uint how);
}
