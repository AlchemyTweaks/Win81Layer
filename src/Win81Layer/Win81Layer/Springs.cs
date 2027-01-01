#nullable enable

using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// A value on its way to a target, pulled there by a spring. A new target takes it over where it is and as fast as it is going,
// so a movement that changes its mind half way never jumps or starts again. Response: about how long it takes, in seconds.
// Damping: 1 arrives without passing the target, less passes it a little first.
internal sealed class Spring
{
	private readonly double _pull, _damping, _still;

	internal double Value, Speed, Target;

	internal Spring(double at, double response, double damping, double still = 0.2)
	{
		Value = Target = at;
		_pull = 2.0 * Math.PI / response;
		_damping = Math.Clamp(damping, 0.05, 1.0);
		_still = still;
	}

	internal bool Resting => Value == Target && Speed == 0.0;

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
		if (Math.Abs(Value - Target) < _still && Math.Abs(Speed) < _still * 12.0)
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
		if (!_on)
		{
			_on = true;
			_last = TimeSpan.MinValue;
			CompositionTarget.Rendering += Next;
		}
	}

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
		for (int i = Moving.Count - 1; i >= 0; i--)
		{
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

	// While something moves, whatever has less priority than drawing (typed letters, menus that open, work of our own) can be left
	// waiting for up to half a second: the dispatcher finds a message of the drawing thread in its way after each picture, puts the
	// rest off with a timer of 10 ms, and on a screen of more than 100 Hz the next picture takes that timer away again. Two empty
	// steps after each picture take it past that message, and what waits comes at once.
	internal static void LetOthers() => Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Loaded, Past);

	private static readonly Action Nothing = delegate { };

	private static readonly Action Past = delegate { Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Loaded, Nothing); };
}
