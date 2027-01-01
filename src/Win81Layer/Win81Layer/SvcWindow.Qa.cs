#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Win81Layer;

// What the tests see and press.
internal sealed partial class SvcWindow
{
	internal List<string> QaNames => _rows.Rows.Select(r => r.S.Name).ToList();

	internal string QaCount => _count.Text;

	internal Dictionary<string, int> QaParts => _parts.Rows.ToDictionary(p => p.Word, p => p.Count);

	internal void QaFind(string words) => _find.Text = words;

	internal string? QaShown => _page != null ? _shownFor : null;

	internal List<string> QaPage => QaTexts(Details);

	internal static List<string> QaTexts(DependencyObject top)
	{
		List<string> all = new List<string>();
		void Look(DependencyObject o)
		{
			if (o is TextBlock t)
			{
				all.Add(t.Text);
			}
			else if (o is TextBox b)
			{
				all.Add(b.Text);
				return;
			}
			foreach (object child in LogicalTreeHelper.GetChildren(o))
			{
				if (child is DependencyObject d)
				{
					Look(d);
				}
			}
		}
		Look(top);
		return all;
	}

	internal string QaState(string name) => Of(name).State;

	internal string QaStart(string name) => Of(name).S.Start;

	private Svc Of(string name) => _all[0].GetValueOrDefault(name) ?? _all[1][name];

	internal void QaStarts(string name, ServiceTable.Starts to) => Starts(new List<Svc> { Of(name) }, to);

	internal void QaFails(string name, SvcRecovery to) => Fails(Of(name), to);

	internal void QaPutBack(string name) => PutBack(new List<Svc> { Of(name) });

	internal void QaPick(params string[] names)
	{
		_list.Select(names[0], show: false, tell: false);
		foreach (string n in names.Skip(1))
		{
			_list.Take(_rows.IndexOf(n), System.Windows.Input.ModifierKeys.Control);
		}
		Choose();
		Tell();
	}

	internal List<string> QaCompared => _compared == null ? new List<string>() : _others.Rows.Select(o => o.What + " " + o.Name).ToList();

	internal void QaScroll(double to) => Scrolled = to;

	internal void QaReadEvents() => ReadEvents(Of(_shownFor!));

	internal bool QaHasEvents => _events != null;
}
