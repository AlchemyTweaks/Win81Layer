#nullable enable

using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Win81Layer;

// What the bars' own panels take from MacTokens.
public partial class TaskbarWindow
{
	private static readonly DependencyProperty[] LetterParts = { TextBlock.FontFamilyProperty, TextBlock.FontSizeProperty, TextBlock.FontWeightProperty, TextBlock.LineHeightProperty, TextBlock.LineStackingStrategyProperty, Typography.NumeralAlignmentProperty, MarginProperty, VerticalAlignmentProperty };

	// What the layout says of the letters that were changed; null while nothing was.
	private List<(TextBlock Text, DependencyProperty Part, object Value)>? _lettersBefore;

	// The titles of the network and of the clock have no thin letters in the new design. Going back to the one before gives
	// each its own again, at once.
	private void ApplyTitles()
	{
		MacSet t = MacTokens.Now;
		if (t.New == (_lettersBefore != null))
		{
			return;
		}
		if (_lettersBefore != null)
		{
			foreach ((TextBlock text, DependencyProperty part, object value) in _lettersBefore)
			{
				if (value == DependencyProperty.UnsetValue)
				{
					text.ClearValue(part);
				}
				else
				{
					text.SetValue(part, value);
				}
			}
			_lettersBefore = null;
			return;
		}
		_lettersBefore = new List<(TextBlock, DependencyProperty, object)>();
		foreach (TextBlock text in new[] { NetTitle, NetConnectionStatus, NetAdapter, ClockBig, ClockSeconds })
		{
			foreach (DependencyProperty part in LetterParts)
			{
				_lettersBefore.Add((text, part, text.ReadLocalValue(part)));
			}
		}
		t.TextTitle.On(NetTitle);
		t.TextBody.On(NetConnectionStatus);
		t.TextNote.On(NetAdapter);
		NetConnectionStatus.Margin = NetAdapter.Margin = default;   // (letters of one family begin in one line by themselves)
		// the seconds are smaller and stand on the line of the time: one family, one height of line
		t.TextLarge.On(ClockBig, figures: true);
		t.TextLarge.On(ClockSeconds, figures: true);
		ClockSeconds.FontSize = t.TextSubtitle.Size;
		ClockBig.VerticalAlignment = ClockSeconds.VerticalAlignment = VerticalAlignment.Center;
	}

	// The apps of a group of pins: rows like those of any other list.
	private Border NewGroupPanel(GroupTile group, System.Action<PinnedTile> open, System.Action<PinnedTile> menu)
	{
		MacSet t = MacTokens.Now;
		StackPanel rows = new StackPanel { MinWidth = 180.0 };
		TextBlock head = new TextBlock { Text = group.Name, Foreground = t.Ink, Margin = new Thickness(8.0, 4.0, 8.0, 4.0), TextTrimming = TextTrimming.CharacterEllipsis };
		t.TextBodyStrong.On(head);
		rows.Children.Add(head);
		foreach (PinnedTile m in group.Members)
		{
			Image icon = new Image { Source = t.Light && m.Icon != null ? Daylight.Visible(m.Icon) : m.Icon, Width = 20.0, Height = 20.0, VerticalAlignment = VerticalAlignment.Center };
			RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
			TextBlock name = new TextBlock { Text = m.Name, Foreground = t.Ink, Margin = new Thickness(8.0, 0.0, 0.0, 0.0), VerticalAlignment = VerticalAlignment.Center };
			t.TextBody.On(name);
			StackPanel inside = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8.0, 0.0, 12.0, 0.0), Children = { icon, name } };
			MacRow row = new MacRow(t, m.Name ?? "", inside, t.SideRowHeight, t.MenuCorner.Inner);
			PinnedTile member = m;
			row.Click += delegate { open(member); };
			row.MouseRightButtonUp += (_, e) =>
			{
				e.Handled = true;
				menu(member);
			};
			rows.Children.Add(row);
		}
		return new RimBorder
		{
			Glass = true,
			Background = t.PanelBody,
			BorderBrush = t.Rim,
			BorderThickness = new Thickness(1.0),
			CornerRadius = t.MenuCorner.Round,
			Padding = new Thickness(t.MenuCorner.Gap),
			Child = rows
		};
	}
}
