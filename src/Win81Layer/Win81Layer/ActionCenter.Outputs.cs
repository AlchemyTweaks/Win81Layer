using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Win81Layer;

// Where the sound goes, under the volume: one button for every output, each with the drawing of what it is. One click makes
// it the output (calls keep theirs). Only there when there is something to choose.
public partial class ActionCenter
{
	private Grid _outputsRow = null!;

	private List<AudioDevice> _outputs = new();

	private string _outputsDrawn = "";

	private bool OutputsShown => _outputs.Count > 1;

	private void BuildOutputs()
	{
		_outputsRow = new Grid { Height = SliderRowDip, Visibility = Visibility.Collapsed };
		_sliderHost.Children.Add(_outputsRow);
	}

	private void ShowOutputs(List<AudioDevice>? them)
	{
		if (them != null)
		{
			_outputs = them;
		}
		_outputsRow.Visibility = OutputsShown ? Visibility.Visible : Visibility.Collapsed;
		string now = InkKind + "|" + string.Join("|", _outputs.Select(d => d.Id + d.Name + d.IsDefault + SoundIcons.Of(d, input: false)));
		if (now == _outputsDrawn || !OutputsShown)
		{
			return;
		}
		_outputsDrawn = now;
		bool focus = _outputsRow.IsKeyboardFocusWithin;
		_outputsRow.Children.Clear();
		_outputsRow.ColumnDefinitions.Clear();
		bool names = _outputs.Count <= 3;
		for (int i = 0; i < _outputs.Count; i++)
		{
			_outputsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
			Button b = OutputButton(_outputs[i], names);
			b.Margin = new Thickness(i == 0 ? 0.0 : 3.0, 3.0, i == _outputs.Count - 1 ? 0.0 : 3.0, 3.0);
			Grid.SetColumn(b, i);
			_outputsRow.Children.Add(b);
			if (focus && _outputs[i].IsDefault)
			{
				b.Focus();
			}
		}
	}

	// "Speakers (Realtek(R) Audio)": the part before the driver is what the user knows it by.
	internal static string ShortName(string name)
	{
		int at = name.IndexOf(" (", StringComparison.Ordinal);
		return at > 0 ? name[..at] : name;
	}

	private Button OutputButton(AudioDevice d, bool named)
	{
		Brush ink = _restPalette ? DarkRestPalette.Ink : _dayPalette ? Daylight.Ink : Brushes.White;
		StackPanel inside = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
		FrameworkElement icon = SoundIcons.Draw(SoundIcons.Of(d, input: false), 24.0, ink);
		icon.Opacity = d.IsDefault ? 1.0 : 0.72;
		inside.Children.Add(icon);
		if (named)
		{
			inside.Children.Add(new TextBlock
			{
				Text = ShortName(d.Name),
				FontFamily = new FontFamily("Segoe UI"),
				FontSize = 12.0,
				FontWeight = d.IsDefault ? FontWeights.SemiBold : FontWeights.Normal,
				Foreground = ink,
				Opacity = d.IsDefault ? 1.0 : 0.85,
				MaxWidth = _outputs.Count == 2 ? 122.0 : 66.0,
				TextTrimming = TextTrimming.CharacterEllipsis,
				VerticalAlignment = VerticalAlignment.Center,
				Margin = new Thickness(7.0, 0.0, 0.0, 1.0)
			});
		}
		Brush Lift(double a) { SolidColorBrush b = new SolidColorBrush(_dayPalette ? Daylight.Shade((byte)(a * 190.0)) : Color.FromArgb((byte)(a * 255.0), 255, 255, 255)); b.Freeze(); return b; }
		Brush rest = Lift(d.IsDefault ? 0.2 : 0.05), over = Lift(d.IsDefault ? 0.25 : 0.13);
		FrameworkElementFactory back = new FrameworkElementFactory(typeof(Border));
		back.SetValue(Border.CornerRadiusProperty, Look.Premium ? new CornerRadius(10.0) : new CornerRadius(0.0));
		back.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
		back.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
		Button b = new Button
		{
			Content = inside,
			Background = rest,
			Cursor = Cursors.Hand,
			ToolTip = d.IsDefault ? d.Name + " (default)" : "Use " + d.Name,
			Template = new ControlTemplate(typeof(Button)) { VisualTree = back }
		};
		AutomationProperties.SetName(b, "Sound output: " + d.Name);
		AutomationProperties.SetItemStatus(b, d.IsDefault ? "Default device" : "");
		b.MouseEnter += delegate { b.Background = over; };
		b.MouseLeave += delegate { b.Background = rest; };
		b.Click += delegate { UseOutput(d); };
		return b;
	}

	internal string QaPress(int which)
	{
		string to = "";
		QaOutputSink = id => to = id;
		_outputsRow.Children.OfType<Button>().ElementAt(which).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
		return to + "|" + _outputs.First(o => o.IsDefault).Id;
	}

	// (tests: the choice goes there and not to the PC)
	internal Action<string>? QaOutputSink;

	private async void UseOutput(AudioDevice d)
	{
		if (d.IsDefault)
		{
			return;
		}
		try
		{
			ShowOutputs(_outputs.Select(o => new AudioDevice { Id = o.Id, Name = o.Name, Plug = o.Plug, Bus = o.Bus, IsDefault = o.Id == d.Id }).ToList());
			if (QaOutputSink != null)
			{
				QaOutputSink(d.Id);
				return;
			}
			await Task.Run(() => AudioDevices.SetDefault(d.Id));
			if (IsVisible)
			{
				StartMetroRefresh();   // (its own volume, and what Windows made of it)
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Action Center: output: " + ex.Message);
		}
	}
}
