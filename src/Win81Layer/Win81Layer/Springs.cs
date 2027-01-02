#nullable enable

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// A value on its way to a target, pulled there by a spring. A new target takes it over where it is and as fast as it is going,
// so a movement that changes its mind half way never jumps or starts again. Response: about how long it takes, in seconds.
// Damping: 1 arrives without passing the target, less passes it a little first.
// The new design of the macOS style has springs with names (MacSprings): To() goes on with another one from where it is. With
// reduced motion (Windows' switch or our own) nothing in that design moves, grows or swings: every spring is at its end at
// once, also one that is on its way. Only Fade() remains, which is no spring: it goes at one speed and never passes its end.
internal sealed class Spring
{
	private readonly double _still;

	private readonly double _ownPull, _ownDamping;

	private double _pull, _damping;

	private bool _even;

	internal double Value, Speed, Target;

	internal Spring(double at, double response, double damping, double still = 0.2)
	{
		Value = Target = at;
		_pull = _ownPull = 2.0 * Math.PI / response;
		_damping = _ownDamping = Math.Clamp(damping, 0.05, 1.0);
		_still = still;
	}

	internal Spring(double at, MacSpring how, double still = 0.2)
		: this(at, how.Time * Pace, how.Damping, still)
	{
	}

	// The times of the named springs are those of the setting "Fast"; "Authentic" takes them a quarter longer. Only here.
	internal static double Pace => Motion.Mode == MotionMode.Authentic ? 1.25 : 1.0;

	internal void To(double target, MacSpring how)
	{
		_pull = 2.0 * Math.PI / (how.Time * Pace);
		_damping = Math.Clamp(how.Damping, 0.05, 1.0);
		_even = false;
		Target = target;
	}

	// Files and small programs: in the new design the spring with this name, everywhere else the one it was made with.
	internal void Go(double target, MacSpring how)
	{
		if (MacTokens.NewNow)
		{
			To(target, how);
			return;
		}
		(_pull, _damping, _even) = (_ownPull, _ownDamping, false);
		Target = target;
	}

	// seconds: for the whole way from 0 to 1; from half way it takes half of them.
	internal void Fade(double target, double seconds)
	{
		_even = true;
		Target = target;
		Speed = Math.Sign(target - Value) / (seconds * Pace);
	}

	internal bool Resting => Value == Target && Speed == 0.0;

	internal bool Fades => _even;

	internal void Jump(double to)
	{
		Value = Target = to;
		Speed = 0.0;
	}

	// The exact answer for this much time, whatever the pace of the pictures; false once it rests.
	internal bool Step(double dt)
	{
		if (Resting)
		{
			return false;
		}
		if (_even)
		{
			// (always towards its end: one that was given another end by hand would go away from it for ever)
			double by = Math.Abs(Speed) * dt;
			if (Speed == 0.0 || by >= Math.Abs(Target - Value) || !Motion.Enabled)
			{
				Jump(Target);
				return false;
			}
			Value += Math.Sign(Target - Value) * by;
			return true;
		}
		if (Motion.Still)
		{
			Jump(Target);
			return false;
		}
		double x = Value - Target, slow = _damping * _pull, e = Math.Exp(-slow * dt);
		if (_damping >= 0.999)
		{
			double b = Speed + _pull * x;
			(Value, Speed) = (Target + (x + b * dt) * e, (Speed - _pull * b * dt) * e);
		}
		else
		{
			double beat = _pull * Math.Sqrt(1.0 - _damping * _damping), b = (Speed + slow * x) / beat, c = Math.Cos(beat * dt), s = Math.Sin(beat * dt);
			(Value, Speed) = (Target + (x * c + b * s) * e, ((b * beat - slow * x) * c - (x * beat + slow * b) * s) * e);
		}
		if (Math.Abs(Value - Target) < _still && Math.Abs(Speed) < _still * 12.0 || !double.IsFinite(Value + Speed))   // (a size that is not known yet: it would never arrive)
		{
			Jump(Target);
			return false;
		}
		return true;
	}
}

// Work for every picture the screen shows, for as long as something moves; nothing at all otherwise.
internal static class Frames
{
	private static readonly List<Func<double, bool>> Moving = new List<Func<double, bool>>();

	private static TimeSpan _last;

	private static bool _on;

	internal static void Run(Func<double, bool> step)
	{
		if (!Moving.Contains(step))
		{
			Moving.Add(step);
		}
		if (!_on && !QaHeld)
		{
			_on = true;
			_last = TimeSpan.MinValue;
			CompositionTarget.Rendering += Next;
		}
	}

	// The tests: no picture of the screen moves anything, the test does, by as much time as it says.
	internal static bool QaHeld;

	internal static void QaTurn(double dt) => All(dt);

	internal static bool Moves => _on;

	internal static int QaMoving => Moving.Count;

	internal static bool LeaveOthers;   // for the comparison in the tests

	internal static void Stop(Func<double, bool> step) => Moving.Remove(step);

	private static void Next(object? sender, EventArgs e)
	{
		TimeSpan now = ((RenderingEventArgs)e).RenderingTime;
		if (now == _last)
		{
			return;   // (it can come twice for one picture)
		}
		double dt = _last == TimeSpan.MinValue ? 0.004 : Math.Clamp((now - _last).TotalSeconds, 0.0, 0.05);
		_last = now;
		All(dt);
		if (Moving.Count == 0)
		{
			_on = false;
			CompositionTarget.Rendering -= Next;
		}
		else if (!LeaveOthers)
		{
			LetOthers();
		}
	}

	private static void All(double dt)
	{
		for (int i = Moving.Count - 1; i >= 0; i--)
		{
			if (i >= Moving.Count)
			{
				continue;   // (one that has arrived took others along: a panel that is gone, and all that moved in it)
			}
			Func<double, bool> step = Moving[i];
			bool more = false;
			try
			{
				more = step(dt);
			}
			catch (Exception ex)
			{
				Logger.Log("Movement: " + ex.Message);
			}
			if (!more)
			{
				Moving.Remove(step);
			}
		}
	}

	// While something moves, whatever has less priority than drawing (typed letters, menus that open, work of our own) can be left
	// waiting for up to half a second: the dispatcher finds a message of the drawing thread in its way after each picture, puts the
	// rest off with a timer of 10 ms, and on a screen of more than 100 Hz the next picture takes that timer away again. Two empty
	// steps after each picture take it past that message, and what waits comes at once.
	internal static void LetOthers() => Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Loaded, Past);

	private static readonly Action Nothing = delegate { };

	private static readonly Action Past = delegate { Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Loaded, Nothing); };
}

// The speed of a hand that moves something: what it had in the last moments before it let go.
internal sealed class Hand
{
	private readonly Queue<(long At, double Place)> _was = new Queue<(long, double)>();

	internal void At(double place)
	{
		long now = System.Diagnostics.Stopwatch.GetTimestamp();
		_was.Enqueue((now, place));
		while (_was.Count > 1 && System.Diagnostics.Stopwatch.GetElapsedTime(_was.Peek().At, now).TotalSeconds > 0.08)
		{
			_was.Dequeue();
		}
	}

	internal double Speed
	{
		get
		{
			if (_was.Count < 2)
			{
				return 0.0;
			}
			(long At, double Place)[] all = _was.ToArray();
			double rest = System.Diagnostics.Stopwatch.GetElapsedTime(all[^1].At).TotalSeconds, time = System.Diagnostics.Stopwatch.GetElapsedTime(all[0].At, all[^1].At).TotalSeconds;
			return rest > 0.08 || time < 0.004 ? 0.0 : (all[^1].Place - all[0].Place) / time;   // (it stood still before it let go)
		}
	}

	internal void Forget() => _was.Clear();
}

// One number of something that is drawn, its place, its size or its light, on its way to another. A new end takes it over where
// it is and as fast as it goes. Once it has arrived nothing of this is left at the thing.
internal static class Springs
{
	private sealed class Way
	{
		internal DependencyProperty What = null!;

		internal DependencyProperty? Also;

		internal Spring At = null!;

		internal Action? Done;

		internal Func<double, bool> Turn = null!;
	}

	private static readonly DependencyProperty WaysProperty = DependencyProperty.RegisterAttached("Ways", typeof(List<Way>), typeof(Springs), new PropertyMetadata(null));

	// still: from how near it counts as there. from: where it starts when it does not move yet. speed: of a hand that let it go.
	internal static void To(DependencyObject of, DependencyProperty what, double to, MacSpring how, double still, Action? done = null, double? from = null, double? speed = null, DependencyProperty? also = null)
	{
		Way w = Find(of, what, from, still, also);
		w.Done = done;
		w.At.To(to, how);
		if (speed is double v)
		{
			w.At.Speed = v;
		}
		Go(of, w);
	}

	// Both ways at once: a thing that gets larger or smaller.
	internal static void Size(ScaleTransform of, double to, MacSpring how, Action? done = null, double? from = null) => To(of, ScaleTransform.ScaleXProperty, to, how, 0.0008, done, from, null, ScaleTransform.ScaleYProperty);

	// In and out at the times of the design (MacSprings), or in the time given here for the whole way.
	internal static void Fade(DependencyObject of, double to, Action? done = null, double? from = null, double? seconds = null)
	{
		Way w = Find(of, UIElement.OpacityProperty, from, 0.004, null);
		w.Done = done;
		MacSprings s = MacTokens.Now.Springs;
		double usual = to > w.At.Value ? s.FadeIn : s.FadeOut;
		w.At.Fade(to, seconds is not double own ? usual : Motion.Still ? Math.Min(own, usual) : own);   // (with reduced motion nothing takes longer)
		Go(of, w);
	}

	// What it is measured from went the other way: it stays where it is seen, and goes on as fast as it went.
	internal static void Shift(DependencyObject of, DependencyProperty what, double by)
	{
		if ((of.GetValue(WaysProperty) as List<Way>)?.Find(w => w.What == what) is Way w)
		{
			w.At.Value += by;
			of.SetValue(what, w.At.Value);
			return;
		}
		Free(of, what, (double)of.GetValue(what) + by);
	}

	// There at once, and whatever moved it lets go.
	internal static void Set(DependencyObject of, DependencyProperty what, double to, DependencyProperty? also = null)
	{
		if (of.GetValue(WaysProperty) is List<Way> all && all.Find(w => w.What == what) is Way w)
		{
			Frames.Stop(w.Turn);
			Forget(of, all, w);
		}
		Free(of, what, to);
		if (also != null)
		{
			Free(of, also, to);
		}
	}

	internal static bool Moves(DependencyObject of, DependencyProperty what) => SpringOf(of, what) != null;

	internal static double SpeedOf(DependencyObject of, DependencyProperty what) => SpringOf(of, what)?.Speed ?? 0.0;

	private static Spring? SpringOf(DependencyObject of, DependencyProperty what) => (of.GetValue(WaysProperty) as List<Way>)?.Find(w => w.What == what)?.At;

	private static Way Find(DependencyObject of, DependencyProperty what, double? from, double still, DependencyProperty? also)
	{
		if (of.GetValue(WaysProperty) is not List<Way> all)
		{
			of.SetValue(WaysProperty, all = new List<Way>(1));
		}
		Way? w = all.Find(x => x.What == what);
		if (w == null)
		{
			double at = from ?? (double)of.GetValue(what);   // (also the middle of a curve that still holds it)
			Free(of, what, at);
			if (also != null)
			{
				Free(of, also, at);
			}
			Way made = w = new Way { What = what, Also = also, At = new Spring(at, 0.2, 1.0, still) };
			w.Turn = dt => Step(of, made, dt);
			all.Add(w);
		}
		return w;
	}

	private static void Free(DependencyObject of, DependencyProperty what, double at)
	{
		if (of is System.Windows.Media.Animation.IAnimatable { HasAnimatedProperties: true } held)
		{
			held.BeginAnimation(what, null);
		}
		of.SetValue(what, at);
	}

	private static void Go(DependencyObject of, Way w)
	{
		if (!Motion.Enabled || w.At.Resting || Motion.Still && !w.At.Fades)
		{
			w.At.Jump(w.At.Target);
			Step(of, w, 0.0);
			return;
		}
		Frames.Run(w.Turn);
	}

	private static bool Step(DependencyObject of, Way w, double dt)
	{
		bool more = w.At.Step(dt);
		of.SetValue(w.What, w.At.Value);
		if (w.Also != null)
		{
			of.SetValue(w.Also, w.At.Value);
		}
		if (!more)
		{
			Frames.Stop(w.Turn);
			if (of.GetValue(WaysProperty) is List<Way> all)
			{
				Forget(of, all, w);
			}
			Action? done = w.Done;
			w.Done = null;
			done?.Invoke();
		}
		return more;
	}

	private static void Forget(DependencyObject of, List<Way> all, Way w)
	{
		all.Remove(w);
		if (all.Count == 0)
		{
			of.ClearValue(WaysProperty);
		}
	}
}
