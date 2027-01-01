#nullable enable

using System;
using System.Windows;
using System.Windows.Media;

namespace Win81Layer;

// A pane that comes and goes: from a little to the side, with a spring that can be turned round half way. It is not there at all
// while it is away. (Used by the player too.)
internal sealed class PhotosRise
{
	private readonly UIElement _e;

	private readonly double _dx, _dy;

	private readonly TranslateTransform _at = new TranslateTransform();

	private readonly Spring _there;

	private Action? _gone;

	internal PhotosRise(UIElement e, double dx, double dy, double response = 0.30)
	{
		(_e, _dx, _dy) = (e, dx, dy);
		_there = new Spring(e.Visibility == Visibility.Visible ? 1.0 : 0.0, response, 1.0, 0.004);
	}

	internal bool There => _there.Target == 1.0;

	internal bool Rests => _there.Resting;

	internal void Go(bool on, Action? gone = null)
	{
		_gone = on ? null : gone;
		if (on && _e.Visibility != Visibility.Visible)
		{
			_e.Visibility = Visibility.Visible;
			_there.Jump(0.0);
		}
		else if (on && _there.Resting && !_shown)
		{
			_there.Jump(0.0);   // (it was put there just now)
		}
		_shown = true;
		_there.Target = on ? 1.0 : 0.0;
		if (!Motion.Enabled || _e is FrameworkElement { Parent: null })
		{
			_there.Jump(_there.Target);
		}
		Step(0.0);
		if (!_there.Resting)
		{
			Frames.Run(Step);
		}
	}

	private bool _shown;

	private bool Step(double dt)
	{
		bool more = dt > 0.0 ? _there.Step(dt) : !_there.Resting;
		double v = _there.Value;
		if (v >= 1.0 && !more)
		{
			_e.Opacity = 1.0;
			if (ReferenceEquals(_e.RenderTransform, _at))
			{
				_e.RenderTransform = null;
			}
			return false;
		}
		_e.Opacity = Math.Clamp(v, 0.0, 1.0);
		double far = Motion.AllowPress ? 1.0 - v : 0.0;
		(_at.X, _at.Y) = (_dx * far, _dy * far);
		if (!ReferenceEquals(_e.RenderTransform, _at))
		{
			_e.RenderTransform = _at;
		}
		if (!more && _there.Target == 0.0)
		{
			_e.Visibility = Visibility.Collapsed;
			Action? gone = _gone;
			_gone = null;
			gone?.Invoke();
		}
		return more;
	}
}
