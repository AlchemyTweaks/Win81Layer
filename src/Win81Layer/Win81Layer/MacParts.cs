#nullable enable

using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Win81Layer;

// A row of a list or of a small panel with all its states: light under the mouse at once, gone in a moment; stronger while it is
// held; a ring around it after a key and never after a click. It takes its colours when it is made, which is enough for a panel
// that is built each time it opens.
internal sealed class MacRow : Button
{
	private static readonly ControlTemplate Bare = Plain();

	private readonly MacSet _t;

	private readonly Border _light;

	private bool _over, _held;

	internal MacRow(MacSet t, string name, FrameworkElement inside, double high, double corner)
	{
		_t = t;
		_light = new Border { CornerRadius = new CornerRadius(corner), Opacity = 0.0, IsHitTestVisible = false };
		Grid all = new Grid { Background = Brushes.Transparent, SnapsToDevicePixels = true };   // (the whole row takes the mouse)
		all.Children.Add(_light);
		all.Children.Add(inside);
		Template = Bare;
		Content = all;
		Height = high;
		Focusable = true;
		HorizontalContentAlignment = HorizontalAlignment.Stretch;
		VerticalContentAlignment = VerticalAlignment.Stretch;
		FocusVisualStyle = Ring(t, corner);
		AutomationProperties.SetName(this, name);
	}

	// The ring of the keyboard: 2 wide, around the thing and not on it.
	internal static Style Ring(MacSet t, double corner)
	{
		FrameworkElementFactory line = new FrameworkElementFactory(typeof(Border));
		line.SetValue(MarginProperty, new Thickness(-2.0));
		line.SetValue(Border.BorderThicknessProperty, new Thickness(2.0));
		line.SetValue(Border.BorderBrushProperty, t.AccentLine);
		line.SetValue(Border.CornerRadiusProperty, new CornerRadius(corner > 0.0 ? corner + 2.0 : 0.0));
		line.SetValue(SnapsToDevicePixelsProperty, true);
		Style s = new Style(typeof(Control));
		s.Setters.Add(new Setter(TemplateProperty, new ControlTemplate(typeof(Control)) { VisualTree = line }));
		s.Seal();
		return s;
	}

	protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
	{
		base.OnPropertyChanged(e);
		if (e.Property == IsMouseOverProperty)
		{
			_over = (bool)e.NewValue;
			Light();
		}
		else if (e.Property == IsPressedProperty)
		{
			_held = (bool)e.NewValue;
			Light();
		}
	}

	internal void QaState(bool over, bool held)
	{
		(_over, _held) = (over, held);
		Light();
	}

	private void Light()
	{
		if (_held || _over)
		{
			_light.Background = _held ? _t.Wash3 : _t.Wash1;
			_light.BeginAnimation(OpacityProperty, null);
			_light.Opacity = 1.0;
			return;
		}
		if (!Motion.Enabled || !IsVisible)
		{
			_light.BeginAnimation(OpacityProperty, null);
			_light.Opacity = 0.0;
			return;
		}
		_light.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, TimeSpan.FromSeconds(_t.Springs.HoverOut)));
	}

	private static ControlTemplate Plain()
	{
		ControlTemplate c = new ControlTemplate(typeof(ButtonBase)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
		c.Seal();
		return c;
	}
}
