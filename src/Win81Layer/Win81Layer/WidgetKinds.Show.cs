#nullable enable

using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Win81Layer;

// For presentations: zoom, draw, a break timer and a board, one click away. What the buttons do is ShowCard's matter.
internal sealed class ShowToolsView : WidgetView
{
	private UniformGrid? _host;

	private string? _shown;

	internal override bool Titled => Size != "S";

	internal override FrameworkElement Build()
	{
		_shown = null;
		_host = new UniformGrid { Margin = new Thickness(-3.0) };
		(_host.Columns, _host.Rows) = Size == "S" ? (2, 2) : (4, 1);
		return _host;
	}

	internal override void Refresh()
	{
		string left = (Sample ? null : ShowCard.Left) ?? "";
		string key = left + "|" + string.Join("|", ShowCard.Acts.Select(ShowCard.HintOf));
		if (_host == null || key == _shown)
		{
			return;
		}
		_shown = key;
		_host.Children.Clear();
		foreach (ShowCard.Act act in ShowCard.Acts)
		{
			// (the break shows how long it still takes in the place of its name)
			_host.Children.Add(Put(Chip(act.Glyph, act.Id == "timer" && left.Length > 0 ? left : act.Name, ShowCard.HintOf(act), delegate
			{
				if (!Sample)
				{
					act.Do();
				}
			}, below: true), 3.0, 3.0, 3.0, 3.0));
		}
	}

	// Once a second only while a break runs; otherwise a look now and then, for a key that was changed or a break that began.
	internal override long Next(long now) => now + (!Sample && ShowCard.Left != null ? 1000 : 15000);

	internal override void Menu(ContextMenu m)
	{
		m.Items.Add(TaskbarContextMenu.Leaf("Keys and settings of these tools", 0xE713, delegate { (Application.Current as App)?.OpenPcSettings("programs/show"); }));
	}
}
