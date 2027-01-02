using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows.Controls;
using System.Windows.Media;

namespace Win81Layer;

public static class SmoothScroll
{
	private sealed class State
	{
		public double Target;

		public bool Active;

		public double VerticalTarget;

		public bool VerticalActive;

		// Offset seen on the previous frame and how many frames in a row it has not moved.
		public double LastOffset = double.NaN;

		public int StalledFrames;

		public double LastVerticalOffset = double.NaN;

		public int VerticalStalledFrames;

		// The new design of the macOS style: a spring, the same as in files, and where it put the page last.
		public Spring? Vertical;

		public double Put = double.NaN;
	}

	private static readonly ConditionalWeakTable<ScrollViewer, State> States = new ConditionalWeakTable<ScrollViewer, State>();

	private static readonly List<(ScrollViewer Sv, State St)> Active = new List<(ScrollViewer, State)>();

	private static readonly List<(ScrollViewer Sv, State St)> VerticalActive = new List<(ScrollViewer, State)>();

	private static bool _hooked;

	private static long _hookedAtMs;

	private const double Rate = 15.0;

	private const double VerticalRate = 36.0;

	private const double VerticalLookAheadViewports = 0.85;

	private const double VerticalMinimumLookAhead = 96.0;

	private const double SnapEpsilon = 0.5;

	// An offset that ignores ScrollTo for this many frames gets no layout pass; snap instead of ticking forever.
	private const int StallFrameLimit = 3;

	private static TimeSpan _lastRender = TimeSpan.Zero;

	// Lets the taskbar's idle tripwire tell a frame loop that never settled from a scroll in flight (0 = not hooked).
	internal static long HookedForMs => _hooked ? Environment.TickCount64 - _hookedAtMs : 0L;

	public static void By(ScrollViewer sv, double delta)
	{
		State st = States.GetValue(sv, (ScrollViewer _) => new State());
		if (!st.Active)
		{
			st.Target = sv.HorizontalOffset;
			st.LastOffset = double.NaN;
			st.StalledFrames = 0;
		}
		st.Target = Math.Clamp(st.Target + delta, 0.0, sv.ScrollableWidth);
		if (!st.Active)
		{
			st.Active = true;
			Active.Add((sv, st));
			EnsureRenderingHook();
		}
	}

	public static void To(ScrollViewer sv, double target)
	{
		By(sv, Math.Clamp(target, 0.0, sv.ScrollableWidth) - EffectiveOffset(sv));
	}

	public static bool VerticalSupported => true;

	public static bool IsVerticalActive(ScrollViewer sv)
	{
		return States.TryGetValue(sv, out State st) && st.VerticalActive;
	}

	public static void ByVertical(ScrollViewer sv, double delta)
	{
		State st = States.GetValue(sv, (ScrollViewer _) => new State());
		double current = sv.VerticalOffset;
		if (!st.VerticalActive)
		{
			st.VerticalTarget = current;
			st.LastVerticalOffset = double.NaN;
			st.VerticalStalledFrames = 0;
			st.Put = double.NaN;
		}
		else
		{
			double remaining = st.VerticalTarget - current;
			if (Math.Abs(remaining) > SnapEpsilon && Math.Sign(delta) != Math.Sign(remaining))
			{
				// Direction changes must feel immediate instead of first draining the old target queue.
				st.VerticalTarget = current;
			}
		}
		double lookAhead = Math.Max(VerticalMinimumLookAhead, sv.ViewportHeight * VerticalLookAheadViewports);
		double minimum = Math.Max(0.0, current - lookAhead);
		double maximum = Math.Min(sv.ScrollableHeight, current + lookAhead);
		st.VerticalTarget = Math.Clamp(st.VerticalTarget + delta, minimum, maximum);
		if (Math.Abs(st.VerticalTarget - current) <= SnapEpsilon)
		{
			StopVertical(sv);
			return;
		}
		if (!st.VerticalActive)
		{
			st.VerticalActive = true;
			VerticalActive.Add((sv, st));
			EnsureRenderingHook();
		}
	}

	// The wheel over a page that Windows would move by steps, in the new design of the macOS style. What lies in it and scrolls
	// by itself keeps the wheel.
	internal static void Wheel(ScrollViewer sv)
	{
		sv.PreviewMouseWheel += (_, e) =>
		{
			if (!MacTokens.NewNow || !Motion.Enabled || Motion.Still || System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.None || Math.Abs(e.Delta) < 60)   // (a touch pad glides by itself)
			{
				return;
			}
			System.Windows.DependencyObject? at = e.OriginalSource as System.Windows.DependencyObject;
			while (at is not null and not ScrollViewer)
			{
				at = at is Visual ? VisualTreeHelper.GetParent(at) : System.Windows.LogicalTreeHelper.GetParent(at);   // (a part of a text)
			}
			if (ReferenceEquals(at, sv))
			{
				e.Handled = true;
				int lines = System.Windows.SystemParameters.WheelScrollLines;
				ByVertical(sv, -e.Delta / 120.0 * (lines < 0 ? sv.ViewportHeight * 0.9 : lines * 16.0));
			}
		};
	}

	public static void ToVertical(ScrollViewer sv, double target)
	{
		ByVertical(sv, Math.Clamp(target, 0.0, sv.ScrollableHeight) - EffectiveVerticalOffset(sv));
	}

	public static void Stop(ScrollViewer sv)
	{
		if (States.TryGetValue(sv, out State st))
		{
			st.Active = false;
			st.VerticalActive = false;
		}
		for (int i = Active.Count - 1; i >= 0; i--)
		{
			if (Active[i].Sv == sv)
			{
				Active.RemoveAt(i);
			}
		}
		for (int i = VerticalActive.Count - 1; i >= 0; i--)
		{
			if (VerticalActive[i].Sv == sv)
			{
				VerticalActive.RemoveAt(i);
			}
		}
		RemoveRenderingHookIfIdle();
	}

	public static void StopVertical(ScrollViewer sv)
	{
		if (States.TryGetValue(sv, out State st))
		{
			st.VerticalActive = false;
		}
		for (int i = VerticalActive.Count - 1; i >= 0; i--)
		{
			if (VerticalActive[i].Sv == sv)
			{
				VerticalActive.RemoveAt(i);
			}
		}
		RemoveRenderingHookIfIdle();
	}

	// Snaps every running scroll to its target and drops the frame hook (idle tripwire only).
	internal static void StopAll()
	{
		for (int i = Active.Count - 1; i >= 0; i--)
		{
			(ScrollViewer Sv, State St) entry = Active[i];
			Active.RemoveAt(i);
			entry.St.Active = false;
			entry.Sv.ScrollToHorizontalOffset(Math.Clamp(entry.St.Target, 0.0, entry.Sv.ScrollableWidth));
		}
		for (int i = VerticalActive.Count - 1; i >= 0; i--)
		{
			(ScrollViewer Sv, State St) entry = VerticalActive[i];
			VerticalActive.RemoveAt(i);
			entry.St.VerticalActive = false;
			entry.Sv.ScrollToVerticalOffset(Math.Clamp(entry.St.VerticalTarget, 0.0, entry.Sv.ScrollableHeight));
		}
		RemoveRenderingHookIfIdle();
	}

	internal static string ActiveNames()
	{
		List<string> names = new List<string>();
		foreach ((ScrollViewer Sv, State St) entry in Active)
		{
			names.Add(NameOf(entry.Sv) + ":h");
		}
		foreach ((ScrollViewer Sv, State St) entry in VerticalActive)
		{
			names.Add(NameOf(entry.Sv) + ":v");
		}
		return string.Join(",", names);
	}

	private static string NameOf(ScrollViewer sv)
	{
		string name = string.IsNullOrEmpty(sv.Name) ? sv.GetType().Name : sv.Name;
		return sv.IsVisible ? name : name + "(hidden)";
	}

	private static double EffectiveOffset(ScrollViewer sv)
	{
		State st;
		return (States.TryGetValue(sv, out st) && st.Active) ? st.Target : sv.HorizontalOffset;
	}

	private static double EffectiveVerticalOffset(ScrollViewer sv)
	{
		State st;
		return (States.TryGetValue(sv, out st) && st.VerticalActive) ? st.VerticalTarget : sv.VerticalOffset;
	}

	private static void EnsureRenderingHook()
	{
		if (!_hooked)
		{
			_lastRender = TimeSpan.Zero;
			CompositionTarget.Rendering += OnRendering;
			_hooked = true;
			_hookedAtMs = Environment.TickCount64;
		}
	}

	private static void RemoveRenderingHookIfIdle()
	{
		if (Active.Count == 0 && VerticalActive.Count == 0 && _hooked)
		{
			CompositionTarget.Rendering -= OnRendering;
			_hooked = false;
			_lastRender = TimeSpan.Zero;
		}
	}

	private static void OnRendering(object? sender, EventArgs e)
	{
		TimeSpan now = (e as RenderingEventArgs)?.RenderingTime ?? _lastRender;
		// Rendering can be raised twice for one frame; only a new frame may count toward a stall.
		bool newFrame = now != _lastRender;
		double dt = (now - _lastRender).TotalSeconds;
		_lastRender = now;
		if (dt <= 0.0 || dt > 0.1)
		{
			dt = 1.0 / 60.0;
		}
		double factor = Math.Exp(-Rate * dt);
		double verticalFactor = Math.Exp(-VerticalRate * dt);
		for (int i = Active.Count - 1; i >= 0; i--)
		{
			(ScrollViewer Sv, State St) tuple = Active[i];
			ScrollViewer sv = tuple.Sv;
			State st = tuple.St;
			double current = sv.HorizontalOffset;
			double target = Math.Clamp(st.Target, 0.0, sv.ScrollableWidth);
			if (newFrame)
			{
				st.StalledFrames = (current == st.LastOffset) ? (st.StalledFrames + 1) : 0;
				st.LastOffset = current;
			}
			// A hidden ScrollViewer gets no layout pass, so its offset never converges and this hook would keep the
			// UI + render threads waking every frame while the shell sits idle.
			if (!sv.IsVisible || st.StalledFrames >= StallFrameLimit)
			{
				sv.ScrollToHorizontalOffset(target);
				st.Active = false;
				Active.RemoveAt(i);
				continue;
			}
			double next = target + (current - target) * factor;
			if (Math.Abs(target - next) <= 0.5)
			{
				sv.ScrollToHorizontalOffset(target);
				st.Active = false;
				Active.RemoveAt(i);
			}
			else
			{
				sv.ScrollToHorizontalOffset(next);
			}
		}
		for (int i = VerticalActive.Count - 1; i >= 0; i--)
		{
			(ScrollViewer Sv, State St) tuple = VerticalActive[i];
			ScrollViewer sv = tuple.Sv;
			State st = tuple.St;
			double current = sv.VerticalOffset;
			double target = Math.Clamp(st.VerticalTarget, 0.0, sv.ScrollableHeight);
			if (newFrame)
			{
				st.VerticalStalledFrames = (current == st.LastVerticalOffset) ? (st.VerticalStalledFrames + 1) : 0;
				st.LastVerticalOffset = current;
			}
			if (!sv.IsVisible || st.VerticalStalledFrames >= StallFrameLimit)
			{
				sv.ScrollToVerticalOffset(target);
				st.VerticalActive = false;
				VerticalActive.RemoveAt(i);
				continue;
			}
			double next = target + (current - target) * verticalFactor;
			if (MacTokens.NewNow)
			{
				Spring s = st.Vertical ??= new Spring(current, MacSprings.Of27.Scroll, SnapEpsilon);
				if (double.IsNaN(st.Put))
				{
					s.Jump(current);
				}
				else if (Math.Abs(current - Math.Clamp(st.Put, 0.0, sv.ScrollableHeight)) > 1.0)
				{
					s.Value = current;   // (somebody else moved it: it goes on from there)
				}
				s.To(target, MacSprings.Of27.Scroll);
				next = st.Put = s.Step(newFrame ? dt : 0.0) ? s.Value : target;
				if (next != target && Math.Abs(target - next) <= SnapEpsilon)
				{
					next = target + Math.Sign(next - target) * (SnapEpsilon + 0.01);   // (it only passes it)
				}
			}
			if (Math.Abs(target - next) <= SnapEpsilon)
			{
				st.Put = double.NaN;
				sv.ScrollToVerticalOffset(target);
				st.VerticalActive = false;
				VerticalActive.RemoveAt(i);
			}
			else
			{
				sv.ScrollToVerticalOffset(next);
			}
		}
		RemoveRenderingHookIfIdle();
	}
}
