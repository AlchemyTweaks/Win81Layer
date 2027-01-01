#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

namespace Win81Layer;

// What the tests see and press.
internal sealed partial class SeekWindow
{
	internal Action<SeekEngine.View>? QaCame;

	internal SeekEngine QaEngine => _engine;

	internal SeekList QaList => _list;

	internal SeekSide QaSide => _side;

	internal int QaCount => _list.Count;

	internal string QaFoot => _count.Text;

	internal string QaRight => _right.Text;

	internal bool QaSettled => _settled && _list.V != null && _list.V.For.Equals(Wish);

	internal string QaText
	{
		get => _find.Text;
		set => _find.Text = value;
	}

	// How wide the field is, and how much of it does not fit into the window's upper edge.
	internal (double Wide, double Cut) QaField
	{
		get
		{
			System.Windows.FrameworkElement f = (System.Windows.FrameworkElement)Middle.Children[^1];
			return (f.ActualWidth, Math.Max(0.0, f.TranslatePoint(new System.Windows.Point(f.ActualWidth, 0.0), Middle).X - Middle.ActualWidth));
		}
	}

	internal string QaMarked => _find.SelectedText;

	internal void QaNames(IReadOnlyDictionary<char, string> names)
	{
		_names = names;
		_side.Drives(_letters, names);
	}

	internal List<string> QaRows(int most = 60) => Enumerable.Range(0, Math.Min(most, _list.Count)).Select(i => _list.V!.At(i)).Where(r => r >= 0).Select(r => _list.V!.Base.Path(r) ?? "?").ToList();

	internal List<string> QaPicked => Paths();

	internal void QaPress(Key key, bool ctrl = false, bool shift = false, bool alt = false) => Pressed(key, ctrl, shift, alt);

	internal void QaEnter(bool show = false) => Entered(show ? ShowPicked : OpenPicked);

	internal System.Windows.Controls.ContextMenu? QaMenu() => RowMenu();

	internal (bool InList, bool AtFoot) QaOffers => (_offer.IsVisible, _renew.IsVisible);

	internal void QaHelp() => Help();

	internal void QaTake(int word) => ((SeekHelp)((System.Windows.Controls.Border)_help!).Child).Take(word);

	internal bool QaHelps => _help != null;

	internal List<string> QaHelpCut => ((SeekHelp)((System.Windows.Controls.Border)_help!).Child).QaCut;

	internal void QaDelete(bool forever = false) => Delete(forever);

	internal void QaRename() => Rename();

	internal void QaCopy(bool cut) => Copy(cut);

	internal void QaProperties() => Properties();

	internal void QaDrag() => DragOut();

	internal void QaFields(string _ = "") => _find.Focus();
}
