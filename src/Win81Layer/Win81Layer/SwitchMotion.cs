#nullable enable

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// The switch of the macOS style in the new design: its knob goes from where it is to where it belongs and turns round when it is
// asked for the other way in the middle, it gets a little wider while it is held, it can be dragged, and the track takes its
// colour as the knob goes. At rest all of this is gone and the switch is the one its template draws. In the design before this
// one, and in the other styles, nothing of it happens.
internal static class SwitchMotion
{
	private const double Travel = 16.0, Knob = 16.0, Held = 3.0;

	// A value that is only put in, not one the user has chosen: no movement.
	internal static bool Still;

	internal static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached("On", typeof(bool), typeof(SwitchMotion), new PropertyMetadata(false, (d, e) =>
	{
		if (d is ToggleButton t && e.NewValue is true && t.GetValue(StateProperty) == null)
		{
			t.SetValue(StateProperty, new State(t));
		}
	}));

	public static void SetOn(DependencyObject d, bool on) => d.SetValue(OnProperty, on);

	public static bool GetOn(DependencyObject d) => (bool)d.GetValue(OnProperty);

	private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached("State", typeof(State), typeof(SwitchMotion), new PropertyMetadata(null));

	internal static bool Has(ToggleButton t) => MacTokens.NewNow && GetOn(t) && t.GetValue(StateProperty) != null;

	// (tests) where the knob is, 0 to 1, how fast it goes, how wide it is, and how much of the track's colour is there.
	internal static (double Place, double Speed, double Wide, double Colour) QaState(ToggleButton t) => t.GetValue(StateProperty) is State s ? s.Qa : default;

	private sealed class State
	{
		private readonly ToggleButton _of;

		private readonly Spring _at, _wide = new Spring(0.0, 0.21, 0.79, 0.02), _colour;

		private readonly Func<double, bool> _turn;

		private readonly Hand _hand = new Hand();

		private double? _down;

		private double _from;

		private bool _dragged;

		private bool _drew;   // (its parts are as this class has put them: in another style its knob has a movement of its own)

		internal State(ToggleButton of)
		{
			_of = of;
			double now = Goal;
			_at = new Spring(now, 0.21, 0.79, 0.004);
			_colour = new Spring(now, 0.21, 1.0, 0.01);
			_turn = Turn;
			of.Checked += delegate { Flip(); };
			of.Unchecked += delegate { Flip(); };
			of.PreviewMouseLeftButtonDown += Down;
			of.PreviewMouseMove += Drag;
			of.PreviewMouseLeftButtonUp += Up;
			of.LostMouseCapture += delegate { Release(); };
		}

		private double Goal => _of.IsChecked == true ? 1.0 : 0.0;

		internal (double, double, double, double) Qa => (_at.Value, _at.Speed, _wide.Value, Motion.Still ? _colour.Value : _at.Value);

		private void Flip()
		{
			if (!MacTokens.NewNow)
			{
				Rest();
				return;
			}
			if (Still || !_of.IsVisible || !Motion.Enabled)
			{
				Rest();
				return;
			}
			if (_dragged && _down != null)
			{
				return;
			}
			_at.To(Goal, MacTokens.Now.Springs.Control);
			_colour.Fade(Goal, MacTokens.Now.Springs.FadeIn);
			Go();
		}

		private void Down(object sender, MouseButtonEventArgs e)
		{
			if (!MacTokens.NewNow || !Motion.Enabled || !_of.IsEnabled)
			{
				return;
			}
			_down = e.GetPosition(_of).X;
			_from = _at.Value;
			_dragged = false;
			_hand.Forget();
			if (Motion.AllowScale)
			{
				_wide.To(Held, MacTokens.Now.Springs.Control);
				Go();
			}
		}

		private void Drag(object sender, MouseEventArgs e)
		{
			if (_down is not double start || e.LeftButton != MouseButtonState.Pressed)
			{
				return;
			}
			double by = e.GetPosition(_of).X - start;
			if (!_dragged && Math.Abs(by) < 3.0)
			{
				return;
			}
			_dragged = true;
			double at = Math.Clamp(_from + by / Travel, 0.0, 1.0);
			_hand.At(at);
			_at.Jump(at);
			_colour.Jump(at);
			Go();
		}

		// A hand that moved the knob has chosen with it, and not with a click.
		private void Up(object sender, MouseButtonEventArgs e)
		{
			if (_down == null || !_dragged)
			{
				return;
			}
			double speed = _hand.Speed;
			bool on = _at.Value + speed * 0.06 > 0.5;
			_down = null;
			_dragged = false;
			e.Handled = true;
			_of.ReleaseMouseCapture();
			if (on != (_of.IsChecked == true))
			{
				_of.SetCurrentValue(ToggleButton.IsCheckedProperty, (bool?)on);
			}
			_at.To(Goal, MacTokens.Now.Springs.Control);
			_at.Speed = Motion.AllowScale ? speed : 0.0;
			_colour.Fade(Goal, MacTokens.Now.Springs.FadeIn);
			Release();
			Go();
		}

		private void Release()
		{
			bool lost = _dragged && _down != null;   // (taken away in the middle: back to what it is)
			_down = null;
			_dragged = false;
			if (!MacTokens.NewNow || _wide.Target == 0.0 && !lost)
			{
				return;
			}
			_wide.To(0.0, MacTokens.Now.Springs.Control);
			if (lost)
			{
				_at.To(Goal, MacTokens.Now.Springs.Control);
			}
			Go();
		}

		private void Go()
		{
			Draw();
			Frames.Run(_turn);
		}

		private bool Turn(double dt)
		{
			bool more = _at.Step(dt) | _wide.Step(dt) | _colour.Step(dt);
			if (!more && _down == null)
			{
				Rest();
				return false;
			}
			Draw();
			return more;
		}

		private void Draw()
		{
			if (_of.Template?.FindName("Thumb", _of) is not Border knob || _of.Template.FindName("Track", _of) is not Border track)
			{
				return;
			}
			_drew = true;
			double wide = Math.Max(0.0, _wide.Value), left = 2.0 + _at.Value * (Travel - wide);
			knob.Width = Knob + wide;
			if (knob.RenderTransform is not TranslateTransform { IsFrozen: false } t)
			{
				knob.RenderTransform = t = new TranslateTransform();
			}
			t.X = left - (_of.IsChecked == true ? 2.0 + Travel - wide : 2.0);   // (its template has put it at one end already)
			double c = Math.Clamp(Motion.Still ? _colour.Value : _at.Value, 0.0, 1.0);
			if (_of.TryFindResource("Metro81.SwitchOff") is SolidColorBrush off && _of.TryFindResource("MenuAccent") is SolidColorBrush on)
			{
				track.Background = new SolidColorBrush(Between(off.Color, on.Color, c));
			}
		}

		// (with what shows through counted, or the middle would be too dark)
		private static Color Between(Color a, Color b, double c)
		{
			double alpha = a.A + (b.A - a.A) * c;
			byte Mix(byte x, byte y) => (byte)Math.Round(alpha <= 0.0 ? 0.0 : (x * a.A * (1.0 - c) + y * b.A * c) / alpha);
			return Color.FromArgb((byte)Math.Round(alpha), Mix(a.R, b.R), Mix(a.G, b.G), Mix(a.B, b.B));
		}

		private void Rest()
		{
			Frames.Stop(_turn);
			_at.Jump(Goal);
			_colour.Jump(Goal);
			_wide.Jump(0.0);
			if (!_drew)
			{
				return;
			}
			_drew = false;
			if (_of.Template?.FindName("Thumb", _of) is Border knob)
			{
				knob.ClearValue(FrameworkElement.WidthProperty);
				knob.ClearValue(UIElement.RenderTransformProperty);
			}
			(_of.Template?.FindName("Track", _of) as Border)?.ClearValue(Border.BackgroundProperty);
		}
	}
}
