#nullable enable

using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Win81Layer;

// What the tests see and press.
internal sealed partial class NotesWindow
{
	internal List<NotesTab> QaTabs => _tabs;

	internal NotesTab QaTab => _tab;

	internal NotesEditor QaPage => _shown!;

	internal string QaHits => _hits.Text;

	internal string QaFoot => _where.Text + "|" + _count.Text + "|" + _zoomSign.ActualWidth.ToString("0") + "|" + _tab.Coding.Name + "|" + (_tab.Mixed ? "Mixed" : NotesEnds.Name(_tab.Ending));

	internal string QaWhere => _where.Text;

	internal string QaCount => _count.Text;

	internal string QaWaits => _wait.Visibility == Visibility.Visible ? _wait.Text : "";

	internal void QaFind(string what, bool sameCase = false, bool word = false, bool pattern = false, string? with = null)
	{
		(_sameCase, _word, _pattern) = (sameCase, word, pattern);
		Find(with != null);
		if (with != null)
		{
			_with!.Text = with;
		}
		_what!.Text = what;
		FindAgain(move: true);
	}

	internal void QaTo(int i) => To(_tabs[i]);

	internal bool QaKey(Key key, bool ctrl = false, bool shift = false, bool alt = false) => Pressed(key, ctrl, shift, alt);

	internal System.Windows.Controls.ContextMenu[] QaMenus() => new[] { Menu(FileRows()), Menu(EditRows()), Menu(ViewRows()), MoreMenu(), PageMenu(), TabMenu(_tab), TabMenu(null), ZoomMenu(), EndingMenu(), CodingMenu() };

	internal void QaSet(string name, string? value)
	{
		Keep(name, value);
		EachPage();
	}

	internal void QaKeepNow()
	{
		_keepSoon.Stop();
		Keep();
	}

	internal double QaZoom => _zoom;

	internal string QaTell => Tells ? AutomationProperties.GetName(_tell!) : "";

	private List<FilesButton> TellButtons => _tell?.Child is DockPanel p ? p.Children.OfType<StackPanel>().First().Children.OfType<FilesButton>().ToList() : new List<FilesButton>();

	internal string[] QaTellActs => TellButtons.Select(b => AutomationProperties.GetName(b)).ToArray();

	internal void QaTellDo(int i) => TellButtons[i].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

	internal string QaKindSign => _tab.Kind;

	internal object[] QaKindRows() => KindRows();

	internal ContextMenu QaKindMenu() => Menu(KindRows());

	internal string QaName => Named(_tab).Name;

	internal void QaCloseBar() => CloseBar();

	// As if the program had been ended by force: nothing more is written.
	internal void QaCrash()
	{
		_keepSoon.Stop();
		_rehearsed = true;
		Close();
	}
}
