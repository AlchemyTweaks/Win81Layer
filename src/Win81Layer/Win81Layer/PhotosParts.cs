#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace Win81Layer;

// A window that fills its screen: only what is given to it, on black. (Used by the player too.) The window stays what it is called
// "normal" for Windows, for where the bars keep no room a maximized one is no full screen.
internal sealed class PhotosFull
{
	private static readonly HashSet<nint> Filled = new HashSet<nint>();

	// For the launcher's own bars, which leave its own windows out when they look for one that fills the screen.
	internal static bool Has(nint window)
	{
		lock (Filled) { return Filled.Contains(window); }
	}

	internal static System.Drawing.Rectangle? QaScreen;

	private readonly Window _w;

	private nint _h;

	private Box _was;

	private bool _large, _hooked;

	private Border? _cover;

	internal bool On { get; private set; }

	internal PhotosFull(Window w) => _w = w;

	private UIElement? _stays;

	// inside: what is laid over everything else; stays (instead of it): a part of the window's own grid that keeps its place while all
	// the rest goes, for something that must not be taken out of the window.
	internal void Begin(UIElement? inside, UIElement? stays = null)
	{
		_h = new WindowInteropHelper(_w).Handle;
		if (On || _h == 0)
		{
			return;
		}
		if (!_hooked)
		{
			_hooked = true;
			HwndSource.FromHwnd(_h)?.AddHook(Hook);
		}
		System.Drawing.Rectangle s = QaScreen ?? System.Windows.Forms.Screen.FromHandle(_h).Bounds;
		_large = _w.WindowState == WindowState.Maximized;
		if (_large)
		{
			_w.WindowState = WindowState.Normal;
		}
		GetWindowRect(_h, out _was);
		On = true;
		lock (Filled) { Filled.Add(_h); }
		_stays = stays;
		Cover(inside);
		Look.RoundWindow(_h, round: false);
		_w.Topmost = true;   // (over the bars, which are topmost themselves)
		SetWindowPos(_h, -1, s.X, s.Y, s.Width, s.Height, QaScreen != null ? 0x0210u : 0x0200u);
	}

	private readonly List<(UIElement E, Visibility Was)> _hidden = new List<(UIElement, Visibility)>();

	private readonly List<(RowDefinition Row, GridLength Was)> _rows = new List<(RowDefinition, GridLength)>();

	// Again after the window's contents were made anew.
	internal void Cover(UIElement? inside, UIElement? stays = null)
	{
		if (!On || _w.Content is not Grid all)
		{
			return;
		}
		_stays = stays ?? _stays;
		_cover = new Border { Background = Brushes.Black, Child = inside };
		Grid.SetRowSpan(_cover, 8);
		Grid.SetColumnSpan(_cover, 8);
		if (inside != null)
		{
			Panel.SetZIndex(_cover, 40);   // (a question and a word lie above it)
			WindowChrome.SetIsHitTestVisibleInChrome(_cover, true);
			all.Children.Add(_cover);
			return;
		}
		_hidden.Clear();
		_rows.Clear();
		int row = Grid.GetRow(_stays!);
		for (int i = 0; i < all.RowDefinitions.Count; i++)
		{
			if (i != row)
			{
				_rows.Add((all.RowDefinitions[i], all.RowDefinitions[i].Height));
				all.RowDefinitions[i].Height = new GridLength(0.0);
			}
		}
		foreach (UIElement e in all.Children)
		{
			if (!ReferenceEquals(e, _stays) && Panel.GetZIndex(e) != 50)
			{
				_hidden.Add((e, e.Visibility));
				e.Visibility = Visibility.Collapsed;
			}
		}
		all.Children.Insert(0, _cover);
	}

	// What was inside is free again when this returns.
	internal void End()
	{
		if (!On)
		{
			return;
		}
		On = false;
		lock (Filled) { Filled.Remove(_h); }
		if (_cover != null)
		{
			_cover.Child = null;
			(_cover.Parent as Grid)?.Children.Remove(_cover);
			_cover = null;
		}
		foreach ((UIElement e, Visibility v) in _hidden)
		{
			e.Visibility = v;
		}
		foreach ((RowDefinition r, GridLength g) in _rows)
		{
			r.Height = g;
		}
		_hidden.Clear();
		_rows.Clear();
		_w.Topmost = false;
		SetWindowPos(_h, -2, _was.Left, _was.Top, _was.Right - _was.Left, _was.Bottom - _was.Top, 0x0210);
		Look.RoundWindow(_h);
		if (_large)
		{
			_w.WindowState = WindowState.Maximized;
		}
	}

	// A window that fills its screen by itself: only the bars are told, and nothing of the window is touched. (Until Forget.)
	internal void Known()
	{
		_h = new WindowInteropHelper(_w).Handle;
		lock (Filled) { Filled.Add(_h); }
	}

	// The window is gone for good
	internal void Forget()
	{
		lock (Filled) { Filled.Remove(_h); }
	}

	private nint Hook(nint window, int what, nint w, nint l, ref bool handled)
	{
		if (what == 0x84 && On)
		{
			handled = true;   // no edges to take it by
			return 1;
		}
		return 0;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Box { public int Left, Top, Right, Bottom; }

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint window, out Box at);

	[DllImport("user32.dll")]
	private static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint how);

}

// The screen stays on while anybody asks for it: a slide show, a film, a mode. Windows keeps one answer for a whole thread,
// so the one that ends must not speak for the others. On the UI thread only.
internal static class StayOn
{
	private static readonly HashSet<object> Who = new HashSet<object>();

	internal static bool Now => Who.Count > 0;

	internal static void Ask(object who, bool on)
	{
		if (on ? Who.Add(who) : Who.Remove(who))
		{
			SetThreadExecutionState(Who.Count > 0 ? 0x80000003u : 0x80000000u);
		}
	}

	[DllImport("kernel32.dll")]
	private static extern uint SetThreadExecutionState(uint what);
}
