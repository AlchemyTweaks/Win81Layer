#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Win81Layer;

public partial class PcSettingsWindow
{
	// The programs that have asked for a file since the shell began, those with a window open, and those left alone already.
	private void PickLeaveMenu()
	{
		ContextMenu m = new ContextMenu { Style = (Style)Application.Current.Resources["Win81ContextMenu"] };
		TaskbarContextMenu.ApplyTheme(m);
		List<string> left = SettingsStore.FastSnapshot.OwnPickerNot.Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
		foreach (string name in Picker.Asked().Union(OtherFrames.Programs(), StringComparer.OrdinalIgnoreCase).Union(left, StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
		{
			MenuItem i = TaskbarContextMenu.Leaf(Path.GetFileNameWithoutExtension(name), delegate
			{
				if (left.RemoveAll(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)) == 0)
				{
					left.Add(name);
				}
				SettingsStore.Update(delegate(AppSettings x) { x.OwnPickerNot = string.Join(';', left); });
				Picker.Follow();
			});
			i.IsChecked = left.Contains(name, StringComparer.OrdinalIgnoreCase);
			m.Items.Add(i);
		}
		if (m.Items.Count == 0)
		{
			m.Items.Add(new MenuItem { Header = "No such program is open now", IsEnabled = false });
		}
		m.IsOpen = true;
	}
}
