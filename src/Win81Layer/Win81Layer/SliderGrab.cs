using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

#nullable enable annotations

namespace Win81Layer;

// A slider that can be taken hold of anywhere on its bar: the press brings the knob under the pointer and the same press
// drags it. WPF alone moves the knob and then needs a second press, on the knob itself. Premium look only.
public static class SliderGrab
{
	public static readonly DependencyProperty AnywhereProperty = DependencyProperty.RegisterAttached("Anywhere", typeof(bool), typeof(SliderGrab), new PropertyMetadata(false, OnAnywhere));

	public static bool GetAnywhere(DependencyObject d) => (bool)d.GetValue(AnywhereProperty);

	public static void SetAnywhere(DependencyObject d, bool value) => d.SetValue(AnywhereProperty, value);

	private static readonly MouseButtonEventHandler Down = OnDown;

	private static void OnAnywhere(DependencyObject d, DependencyPropertyChangedEventArgs e)
	{
		if (!Look.Premium || d is not Slider s)
		{
			return;
		}
		s.RemoveHandler(UIElement.PreviewMouseLeftButtonDownEvent, Down);
		if ((bool)e.NewValue)
		{
			s.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, Down, handledEventsToo: true);
		}
	}

	// The slider's own handler has run: with IsMoveToPointEnabled the value is already the one under the pointer.
	private static void OnDown(object sender, MouseButtonEventArgs e)
	{
		Slider s = (Slider)sender;
		if (!s.IsEnabled || s.Template?.FindName("PART_Track", s) is not Track { Thumb: Thumb thumb } || thumb.IsDragging || thumb.IsMouseOver)
		{
			return;
		}
		s.UpdateLayout();
		thumb.RaiseEvent(new MouseButtonEventArgs(e.MouseDevice, e.Timestamp, MouseButton.Left)
		{
			RoutedEvent = UIElement.MouseLeftButtonDownEvent
		});
		e.Handled = true;
	}
}
