#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Win81Layer;

// The window of files in the form for choosing: another program has asked for a file, several, a folder or a name to save under.
// The same list, side, way, search and views; what makes, moves, renames or deletes files is left out (but for a new folder), and a
// row at the foot has the name, the kinds of files and the two buttons. Nothing is opened or written here: it only tells what was chosen.
internal sealed partial class FilesWindow
{
	private PickWish? _wish;

	private int _kindNow;              // which of the kinds of files is shown, from nought

	private string? _mask;             // *.abc, typed in the place of a name

	private TextBox? _nameBox;

	private FilesButton? _kindButton;

	private AskWindow.Key_? _go;

	private Border? _footOfPick;

	private TextBlock? _whatLine;

	private bool _typedName, _writesName, _answered;

	private bool _looking;             // what was typed or brought is looked up, perhaps on a far drive: only Cancel and Windows' window go on

	// A file that was pasted or dropped is on its way into the list: which, in what folder, and until when it is waited for.
	private (string Pick, string Place, long Until)? _awaited;

	private bool _bringing, _enter;    // Enter was pressed meanwhile: it means that file, as soon as it is there

	// Another folder is being read and the old one still shows: what is chosen there is not what anybody means now.
	private bool OldShows => _columns.Count == 0 && !Same(_list.Data.Place, _tab.Place);

	private bool _onFolder;            // saving, and a folder is what was chosen last

	private bool OpensFolder => _onFolder && _front.PickedCount == 1 && _front.Picked[0].Folder;   // so the button opens it

	private AskWindow.Key_? _into;

	// The answer; the user wants Windows' own window; nothing was chosen. Each at most once until Again_ is called.
	internal Action<PickAnswer>? Chose;

	internal Action? WantsWindows, GaveUp;

	private bool Choosing => _wish != null;

	private bool OneOnly => _wish is { Several: false };

	private bool PicksFolders => _wish?.Kind == PickKind.Folder;

	private bool Saves => _wish?.Kind == PickKind.Save;

	// Made and put over the window that asks while Windows' dialog is still being built: cloaked, that is drawn, but Windows does not
	// show it yet. Then comes what is asked for (Tell), and whoever asked for the window takes the cloak off. dress: what it answers to. UI thread.
	internal static FilesWindow ForChoice(PickWish early, long began, Action<FilesWindow> dress)
	{
		FilesWindow w = new FilesWindow(early.Place, null, began, wish: early) { ShowActivated = false };
		dress(w);
		w.PutOver(early.Over);
		Look.Cloak(new WindowInteropHelper(w).EnsureHandle(), true);
		w.Show();
		return w;
	}

	// Once beforehand, unseen, so that the first time is like any other.
	internal static void RehearseChoice()
	{
		string place = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		FilesWindow w = new FilesWindow(place, wish: new PickWish { Kind = PickKind.Save, Place = place, Known = false });
		try
		{
			w.Tell(new PickWish { Kind = PickKind.Save, Place = place, Name = "name.txt", Types = new[] { "Text (*.txt)", "All files (*.*)" } });
			WindowUtil.Rehearse(w);
		}
		finally
		{
			w._answered = true;
			w._handle = 0;   // (its size is nobody's choice)
			w.Close();
			w.Finish();
		}
	}

	// All is known now: the kinds of files, the name, the place.
	internal void Tell(PickWish wish)
	{
		_wish = wish;
		_kindNow = wish.Type;
		if (_footOfPick != null)
		{
			_footOfPick.Child = Foot();
		}
		_list.One = OneOnly;
		_tab.Place = wish.Place;   // (Picker has looked whether it is there)
		_manner = FilesKept.Manner(wish.Place, Kind);
		Titles();
		_reading?.Cancel();
		CancellationTokenSource stop = _reading = new CancellationTokenSource();
		FileReader.Wish how = WishNow();
		First(Task.Run(() => FileReader.Read(wish.Place, how, stop.Token)), stop, null);
		NameFirst();
		UpdateLayout();
	}

	// In the middle of the window that asks, and wholly on its screen.
	private void PutOver(Rect over)
	{
		System.Drawing.Rectangle s = over.IsEmpty || over.Width < 40.0 ? System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea : System.Windows.Forms.Screen.FromRectangle(new System.Drawing.Rectangle((int)over.X, (int)over.Y, (int)over.Width, (int)over.Height)).WorkingArea;
		double k = MonitorDpi.ScaleFor(s);
		Rect room = new Rect(s.Left / k, s.Top / k, s.Width / k, s.Height / k);
		Rect of = over.IsEmpty || over.Width < 40.0 ? room : new Rect(over.X / k, over.Y / k, over.Width / k, over.Height / k);
		WindowStartupLocation = WindowStartupLocation.Manual;
		Width = Math.Min(Width, room.Width - 24.0);
		Height = Math.Min(Height, room.Height - 24.0);
		Left = Math.Round(Math.Clamp(of.X + (of.Width - Width) / 2.0, room.X, room.Right - Width));
		Top = Math.Round(Math.Clamp(of.Y + (of.Height - Height) / 2.0, room.Y, room.Bottom - Height));
	}

	// ----- what is shown

	// The patterns of the kind that is chosen; null: every file.
	private string? OnlyNow => _wish == null ? null : PicksFolders ? FileReader.NoFiles : _mask ?? PickWish.MaskOf(_wish.Types.ElementAtOrDefault(_kindNow));

	private bool Fits(FileEntry e) => e.Folder || FileReader.Fits(e.Name, OnlyNow);

	// ----- the row at the foot

	private FrameworkElement PickRow() => _footOfPick = new Border { Child = _wish!.Known ? Foot() : null };

	private FrameworkElement Foot()
	{
		double edge = _look.Mac ? 14.0 : 12.0, tall = _look.Kind switch { StyleKind.Mac => 30.0, StyleKind.Windows11 => 32.0, _ => 26.0 };
		Grid foot = Columns(-1.0, double.NaN, -1.0, -1.0);
		foot.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		foot.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		foot.Margin = _look.Mac ? new Thickness(edge, 6.0, edge, edge) : new Thickness(edge, 10.0, edge, 12.0);
		if (Saves || !_look.Mac)
		{
			TextBlock word = Text(PicksFolders ? "Folder:" : Saves ? "Save as:" : "File name:", 13.0, _look.Ink2);
			word.Margin = new Thickness(_look.Mac ? 2.0 : 0.0, 0.0, 10.0, 1.0);
			foot.Children.Add(word);
			foot.Children.Add(At(NameField(tall), 0, 1));
		}
		if (_wish!.Types.Length > 0 && !PicksFolders)
		{
			_kindButton = new FilesButton(_look, 0, KindWord, "Kinds of files that are shown", delegate { Below(KindMenu(), _kindButton!); }, menu: true) { Height = tall, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
			_kindButton.Named("Kinds of files that are shown: " + _wish.Types.ElementAtOrDefault(_kindNow));
			_kindButton.IsEnabled = _wish.Types.Length > 1;
			bool alone = _nameBox == null;
			_kindButton.Margin = new Thickness(alone ? -6.0 : 8.0, 0.0, 0.0, 0.0);
			foot.Children.Add(At(_kindButton, 0, alone ? 0 : 2, alone ? 2 : 1));
		}
		else
		{
			_kindButton = null;
		}
		FilesButton windows = new FilesButton(_look, 0, "Windows' window", "Show Windows' own window for this instead", delegate { Once(WantsWindows); }) { Height = tall, VerticalAlignment = VerticalAlignment.Center };
		AskWindow.Key_ no = new AskWindow.Key_(_look, "Cancel", main: false, delegate { Once(GaveUp); });
		_go = new AskWindow.Key_(_look, Short(_wish.Button, 28), main: true, Accept);
		_into = new AskWindow.Key_(_look, "Open", main: true, Accept) { Visibility = Visibility.Collapsed };
		(no.ToolTip, _go.ToolTip, _into.ToolTip) = ("Cancel (Esc)", _wish.Button + " (Enter)", "Open the folder that is chosen (Enter)");
		StackPanel keys = _look.Mac ? Row(windows, no, _go, _into) : Row(windows, _go, _into, no);
		keys.HorizontalAlignment = HorizontalAlignment.Right;
		foreach (FrameworkElement k in keys.Children)
		{
			k.Margin = new Thickness(8.0, 0.0, 0.0, 0.0);
		}
		foot.Children.Add(At(keys, 0, 3));
		foot.SizeChanged += delegate(object _, SizeChangedEventArgs e)
		{
			if (e.WidthChanged)
			{
				Fit(e.NewSize.Width);
			}
		};
		Fit(Math.Max(MinWidth, ActualWidth > 0.0 ? ActualWidth : Width) - 2.0 * edge);

		// The buttons are always whole and the name has room: when one row is too narrow for that, the buttons take a second one. Then the
		// word for the kinds of files is cut, and last that of Windows' window.
		void Fit(double wide)
		{
			Size any = new Size(double.PositiveInfinity, double.PositiveInfinity);
			double name = 0.0, kind = 0.0;
			windows.Shows(0, "Windows' window");
			keys.Measure(any);
			if (_nameBox != null)
			{
				foot.Children[0].Measure(any);
				name = foot.Children[0].DesiredSize.Width + (Saves ? 220.0 : 180.0);
			}
			if (_kindButton != null)
			{
				Letters(34);
				kind = Math.Min(_kindButton.DesiredSize.Width, 170.0);
			}
			bool two = name + kind > 0.0 && name + kind + keys.DesiredSize.Width > wide;
			Grid.SetRow(keys, two ? 1 : 0);
			Grid.SetColumn(keys, two ? 0 : 3);
			Grid.SetColumnSpan(keys, two ? 4 : 1);
			keys.Margin = new Thickness(0.0, two ? 8.0 : 0.0, 0.0, 0.0);
			if (keys.DesiredSize.Width > wide)
			{
				windows.Shows(0xEC50, "");
			}
			double rest = wide - name - (two ? 0.0 : keys.DesiredSize.Width);
			for (int most = 32; _kindButton != null && _kindButton.DesiredSize.Width > rest && most > 4; most -= 2)
			{
				Letters(most);
			}
			foot.InvalidateMeasure();

			void Letters(int most)
			{
				_kindMost = most;
				_kindButton!.Shows(0, KindWord);
				_kindButton.Measure(any);
			}
		}
		if (_look.Mac)
		{
			return foot;
		}
		return new Border { Background = _look.Bar, BorderBrush = _look.Kind == StyleKind.Windows7 ? _look.FieldEdge : _look.Line, BorderThickness = new Thickness(0.0, 1.0, 0.0, 0.0), Child = foot };
	}

	// What is asked for, and by whom.
	private string WhatFor => !_wish!.Known ? "" : _wish.Title + (_wish.Program.Length > 0 && !_wish.Title.Contains(_wish.Program, StringComparison.OrdinalIgnoreCase) ? "  \u00B7  " + _wish.Program : "");

	// On a Mac's bar: the place, and below it what the window is there for.
	private StackPanel TwoLines()
	{
		TextBlock what = _whatLine = Text(WhatFor, 11.5, _look.Ink2);
		StackPanel two = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = _title.Margin, IsHitTestVisible = false };
		_title.Margin = default;
		two.Children.Add(_title);
		two.Children.Add(what);
		return two;
	}

	// In the title bar of the other styles.
	private StackPanel NameLine(double edge)
	{
		(_title.FontWeight, _title.FontSize) = (FontWeights.Normal, 12.5);
		StackPanel line = Row(new Image { Source = Icon, Width = 16.0, Height = 16.0, Margin = new Thickness(edge, 0.0, 9.0, 0.0) }, _title);
		line.IsHitTestVisible = false;
		return line;
	}

	private Grid NameField(double tall)
	{
		Grid field = new Grid { Height = tall, VerticalAlignment = VerticalAlignment.Center, MinWidth = 120.0 };
		field.Children.Add(new Border { Background = _look.Field, BorderBrush = _look.FieldEdge, BorderThickness = new Thickness(1.0), CornerRadius = new CornerRadius(Kind switch { StyleKind.Mac => 8.0, StyleKind.Windows11 => 5.0, StyleKind.Windows7 => 2.0, _ => 0.0 }), SnapsToDevicePixels = true });
		_nameBox = new TextBox { Text = _wish!.Name, Background = Brushes.Transparent, BorderThickness = default, Foreground = _look.Ink, CaretBrush = _look.Ink, SelectionBrush = _look.Accent, MinHeight = 0.0, Margin = new Thickness(9.0, 0.0, 9.0, 1.0), VerticalContentAlignment = VerticalAlignment.Center, FontFamily = _look.Face.FontFamily, FontSize = 13.0, Template = PcSettingsWindow.PlainTextBoxTemplate(), FocusVisualStyle = null, AllowDrop = false };
		AutomationProperties.SetName(_nameBox, PicksFolders ? "Folder" : "File name");
		_nameBox.TextChanged += delegate
		{
			_typedName |= !_writesName;
			_onFolder &= _writesName;
			ButtonNow();
			Marks();
		};
		_nameBox.GotKeyboardFocus += delegate
		{
			_onFolder = false;   // (back at the name: the button saves again)
			ButtonNow();
		};
		_nameBox.PreviewKeyDown += delegate(object _, KeyEventArgs e)
		{
			if (e.Key == Key.Down && !PicksFolders)
			{
				e.Handled = true;
				_front.TakeKeys();
			}
		};
		_typedName = Saves && _wish.Name.Length > 0;
		field.Children.Add(_nameBox);
		return field;
	}

	internal void FirstKeys() => NameFirst();

	// A new name begins with the part before its ending chosen, as Windows does it.
	private void NameFirst()
	{
		if (_nameBox == null || !Saves)
		{
			_front.TakeKeys();
			return;
		}
		_nameBox.Focus();
		int dot = _nameBox.Text.LastIndexOf('.');
		_nameBox.Select(0, dot > 0 ? dot : _nameBox.Text.Length);
	}

	private int _kindMost = 34;        // how many letters of it there is room for

	private string KindWord => Short(_wish!.Types.ElementAtOrDefault(_kindNow) ?? "", _kindMost);

	private static string Short(string t, int most) => t.Length > most ? t.Substring(0, most - 1).TrimEnd() + "\u2026" : t;

	// When saving, another kind is chosen in Windows' own: it gives the name a new ending and puts its own folder back, so it cannot be
	// told from here.
	private ContextMenu KindMenu() => Saves ? Menu(
		TaskbarContextMenu.Choice(Row_(_wish!.Types.ElementAtOrDefault(_kindNow) ?? ""), true, () => { }),
		TaskbarContextMenu.Sep(),
		Leaf("Another kind, in Windows' window", 0xEC50, () => Once(WantsWindows))) : Menu(_wish!.Types.Select((t, i) => (object?)TaskbarContextMenu.Choice(Row_(t), _mask == null && i == _kindNow, () => KindOf(i))).ToArray());

	private static string Row_(string kind) => (kind.Length > 90 ? kind.Substring(0, 89) + "\u2026" : kind).Replace("_", "__");

	private void KindOf(int i)
	{
		(_kindNow, _mask) = (i, null);
		_kindButton!.Shows(0, KindWord);
		_kindButton.Named("Kinds of files that are shown: " + _wish!.Types[i]);
		_shownBefore.Clear();
		Reload();
	}

	private void Write(string name)
	{
		if (_nameBox != null && _nameBox.Text != name)
		{
			_writesName = true;
			_nameBox.Text = name;
			_writesName = false;
		}
	}

	// Something else is chosen in the list: its name goes into the field.
	private void NamePicked()
	{
		if (_wish == null)
		{
			return;
		}
		_onFolder = Saves && _front.PickedCount == 1 && _front.Picked[0] is { Folder: true, Was: null } && !_columns.Contains(_front);   // (a column beside it shows that folder already)
		FileEntry[] p = _front.Picked.Where(e => (!e.Drive || PicksFolders) && e.Was == null && e.Folder == PicksFolders).ToArray();
		if (p.Length > 0 && (!Saves || p.Length == 1))
		{
			_typedName = false;
			Write(p.Length == 1 ? p[0].Drive ? p[0].Path : p[0].Name : string.Join(' ', p.Take(400).Select(e => "\"" + e.Name + "\"")));
		}
		else if (!_typedName && !Saves)
		{
			Write("");
		}
		ButtonNow();
	}

	// The button as it is now.
	private void ButtonNow()
	{
		if (!_looking && _awaited is { } w && Same(w.Place, _tab.Place) && _front.Picked.Any(e => Same(e.Path, w.Pick) || Same(e.Name, w.Pick)))
		{
			bool now = _enter && Environment.TickCount64 < w.Until;
			(_awaited, _enter) = (null, false);
			NamePicked();
			if (now)
			{
				Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)Accept);
			}
			return;
		}
		if (_go == null || _into == null)
		{
			return;
		}
		_go.IsEnabled = CanGo;
		_go.Opacity = CanGo ? 1.0 : 0.45;
		(_go.Visibility, _into.Visibility) = OpensFolder ? (Visibility.Collapsed, Visibility.Visible) : (Visibility.Visible, Visibility.Collapsed);
	}

	private bool CanGo => _wish is { Known: true } && !_answered && !_looking && (OpensFolder || (PicksFolders ? _front.PickedCount > 0 || !FilePlace.IsMade(_tab.Place) || _typedName && _nameBox?.Text.Trim().Length > 0
		: Saves ? _nameBox!.Text.Trim().Length > 0 : _front.PickedCount > 0 || _nameBox?.Text.Trim().Length > 0));

	// ----- the answer

	// The button, Enter, or two clicks on a file.
	private void Accept()
	{
		if (_wish == null || _answered)
		{
			return;
		}
		if (_looking || _awaited is { } w && Same(w.Place, _tab.Place) && Environment.TickCount64 < w.Until)
		{
			_enter |= _bringing || !_looking;
			return;
		}
		if (!CanGo || OldShows && !PicksFolders && (OpensFolder || !_typedName && !Saves))
		{
			return;
		}
		if (OpensFolder)
		{
			Go(_front.Picked[0].Path);   // (Windows does the same: nothing is ever saved beside the folder that was meant)
			return;
		}
		FileEntry[] p = OldShows ? Array.Empty<FileEntry>() : _front.Picked.Where(e => e.Was == null).ToArray();
		if (!_typedName && !Saves)
		{
			if (!PicksFolders && p.Length == 1 && p[0].Folder)
			{
				Go(p[0].Path);   // (the button opens a folder that is chosen, as in Windows)
				return;
			}
			string[] paths = p.Where(e => e.Folder == PicksFolders).Select(e => e.Path).ToArray();
			if (paths.Length == 0 && PicksFolders && !FilePlace.IsMade(_tab.Place))
			{
				paths = new[] { _tab.Place };
			}
			if (paths.Length > 0)
			{
				Answer(OneOnly ? paths.Take(1).ToArray() : paths);
			}
			return;
		}
		Typed(_nameBox?.Text ?? "");
	}

	// Something was typed: a file here or anywhere, several in quotes, a folder to go to, or *.abc.
	private void Typed(string text)
	{
		string t = text.Trim(), place = _tab.Place;
		if (t.Length == 0)
		{
			return;
		}
		if (t.IndexOfAny(new[] { '*', '?' }) >= 0 && !Saves && !PicksFolders && t.IndexOf('\\') < 0)
		{
			_mask = t.Trim('"');
			_shownBefore.Clear();
			Reload();
			return;
		}
		string[] names = PickWish.Names(t);
		if (names.Length > 1 && OneOnly && !Saves && !_knowsSeveral)
		{
			_afterSeveral = () => Typed(t);   // (the dialog behind it has not said yet whether it takes several)
			return;
		}
		if (names.Length > 1 && OneOnly || names.Length == 0)
		{
			Say("Only one can be chosen here");
			return;
		}
		if (FilePlace.IsMade(place) && names.Any(n => !Path.IsPathFullyQualified(PickWish.Expanded(n, place))))
		{
			Say("Choose a folder first");
			return;
		}
		// (a far drive may take its time to say what is there: the window does not wait for it)
		_looking = true;
		Marks();
		Task<(string[] Paths, string? Folder)> look = Task.Run(() =>
		{
			Thread.Sleep(QaFarMs);
			string[] all = names.Select(n => PickWish.FullOf(n, place)).ToArray();
			return (all, all.Length == 1 && Directory.Exists(all[0]) ? all[0] : null);
		});
		look.ContinueWith(r => Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate
		{
			_looking = false;
			if (_over || _answered)
			{
				return;   // (Cancel was quicker)
			}
			if (!r.IsCompletedSuccessfully)
			{
				Say("This is no name for a file");
			}
			else if (r.Result.Folder is string folder && (!PicksFolders || t.EndsWith('\\')))
			{
				_typedName = false;
				Write(Saves ? _wish!.Name : "");
				_typedName = Saves;
				Go(folder.Length > 3 ? folder.TrimEnd('\\') : folder);
				_front.TakeKeys();
			}
			else
			{
				Answer(r.Result.Paths);
			}
			Marks();
		}));
	}

	private void Answer(string[] paths)
	{
		if (!_answered)
		{
			_answered = true;
			Marks();
			Chose?.Invoke(new PickAnswer(paths, _wish!.Types.Length > 0 && _kindNow != _wish.Type ? _kindNow : -1));
		}
	}

	private void Once(Action? what)
	{
		if (!_answered)
		{
			_answered = true;
			Marks();
			what?.Invoke();
		}
	}

	// The program did not take it, or the user said no to a question of Windows: what was chosen stands, and another answer can be given.
	internal void Anew()
	{
		if (!_over)
		{
			_answered = _looking = _enter = false;
			Marks();
			if (!Saves && _typedName && _nameBox != null)
			{
				_nameBox.Focus();
				_nameBox.SelectAll();
			}
			else
			{
				NameFirst();
			}
		}
	}

	// From the dialog behind it, once that is known.
	internal void KnowSeveral(bool several)
	{
		_knowsSeveral = true;
		_wish!.Several |= several;
		_list.One = OneOnly;
		foreach (FileList l in _columns)
		{
			l.One = OneOnly;
		}
		if (_afterSeveral is { } then && !_answered)
		{
			_afterSeveral = null;
			then();
		}
	}

	private bool _knowsSeveral;

	private Action? _afterSeveral;   // what was typed or brought before that was known

	// ----- what is different

	// Keys that have no place here; true: taken.
	private bool OnPickKey(Key k, bool ctrl, bool shift, bool alt)
	{
		if (_wish == null)
		{
			return false;
		}
		if (_answered || !_wish.Known || _looking && k is not (Key.Escape or Key.Enter))
		{
			return true;   // (the answer is on its way)
		}
		if (ctrl && !alt && k is Key.T or Key.W or Key.N && !(k == Key.N && shift) || ctrl && k == Key.Tab || k == Key.F11)
		{
			return true;
		}
		if (k == Key.Enter && !ctrl && !alt && !_search.IsKeyboardFocused && !_way.Typing && !_list.Renaming && !_columns.Exists(c => c.Renaming))
		{
			if (Keyboard.FocusedElement is AskWindow.Key_ button)
			{
				button.Press();
				return true;
			}
			Accept();
			return true;
		}
		if (k == Key.Escape && !_way.Typing && !(_search.IsKeyboardFocused && _search.Text.Length > 0) && !_list.Renaming && !_columns.Exists(c => c.Renaming) && !QuickLook.LooksAt(_handle) && !(Finding && !_search.IsKeyboardFocused))
		{
			Once(GaveUp);
			return true;
		}
		if (Typing || _nameBox?.IsKeyboardFocused == true)
		{
			return false;
		}
		if (ctrl && !alt && k == Key.V)   // (with Shift as well: in the window of files that copies or moves what is on the clipboard)
		{
			PastePath();
			return true;
		}
		return k is Key.Delete or Key.F2 || ctrl && k is Key.X or Key.Z or Key.Y or Key.D || ctrl && k == Key.C && !shift || alt && k == Key.Enter;
	}

	// A path on the clipboard, or files that were copied: chosen at once when they are there.
	private void PastePath()
	{
		if (QaPaste != null)
		{
			QaPaste();   // (a test never looks at the clipboard of who works here)
			return;
		}
		string[] files = Array.Empty<string>();
		string? text = null;
		try
		{
			files = Clipboard.ContainsFileDropList() ? Clipboard.GetFileDropList().Cast<string>().ToArray() : files;
			text = files.Length == 0 && Clipboard.ContainsText() ? Clipboard.GetText().Trim() : null;
		}
		catch (Exception ex)
		{
			Logger.Log("Choosing: the clipboard: " + Picker.Why(ex));
		}
		if (files.Length > 0)
		{
			Brought(files);
		}
		else if (text is { Length: > 2 and < 30000 } && PickWish.Names(text) is { Length: > 0 } names && names.All(Path.IsPathFullyQualified))
		{
			Brought(names);
		}
	}

	// Files that were dropped on it or pasted: shown and chosen in their folder. Nothing is copied or moved.
	private void Brought(string[] files)
	{
		if (_wish == null || _answered || _looking || files.Length == 0)
		{
			return;
		}
		if (Saves || files.Length == 1)
		{
			_looking = _bringing = true;   // (it may lie on a drive of the network that does not answer)
			_enter = false;
			Marks();
			Task.Run(() =>
			{
				Thread.Sleep(QaFarMs);
				return (Place: FilePlace.Of(files[0], out string? pick), Pick: pick);
			}).ContinueWith(r => Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate
			{
				_looking = _bringing = false;
				if (_over || _answered)
				{
					return;
				}
				if (r.IsCompletedSuccessfully && r.Result.Place is string place)
				{
					_awaited = r.Result.Pick is string on ? (on, place, Environment.TickCount64 + 5000L) : null;
					if (r.Result.Pick is string pick && !PicksFolders && !FileReader.Fits(Path.GetFileName(pick), OnlyNow))
					{
						_mask = "*";   // (somebody brought just this one: it is shown whatever its kind)
					}
					Go(place, r.Result.Pick);
				}
				else
				{
					Say("There is no \u201C" + files[0] + "\u201D");
				}
				Marks();
			}));
			return;
		}
		if (OneOnly && !_knowsSeveral)
		{
			_afterSeveral = () => Brought(files);
			return;
		}
		if (OneOnly)
		{
			Say("Only one can be chosen here");
			return;
		}
		if (_nameBox != null)
		{
			_nameBox.Text = string.Join(' ', files.Select(f => "\"" + f + "\""));
			_typedName = true;
			Marks();
			return;
		}
		Task.Run(() => files.Where(f => PicksFolders ? Directory.Exists(f) : File.Exists(f)).ToArray()).ContinueWith(r => Dispatcher.BeginInvoke((Action)delegate
		{
			if (r.IsCompletedSuccessfully && r.Result.Length > 0 && !_over && !_looking)
			{
				Answer(r.Result);
			}
		}));
	}

	private void TakesDrops()
	{
		AllowDrop = true;
		void Over(object _, DragEventArgs e)
		{
			// (never "move": a program that gives files away by moving would delete its own)
			e.Effects = FilesDrag.PathsOf(e.Data).Length == 0 ? DragDropEffects.None : e.AllowedEffects.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link : e.AllowedEffects & DragDropEffects.Copy;
			e.Handled = true;
		}
		PreviewDragEnter += Over;
		PreviewDragOver += Over;
		PreviewDrop += delegate(object _, DragEventArgs e)
		{
			string[] files = FilesDrag.PathsOf(e.Data);
			Over(this, e);
			if (files.Length > 0)
			{
				Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate { Brought(files); });
			}
		};
	}

	// The menus of the window for choosing: to look, to order, and a new folder.
	private ContextMenu PickMenu(FileEntry? e) => Menu(
		e != null && !e.Folder ? Leaf(_wish!.Button.Replace("_", "__"), 0xE8FB, Accept, CanGo) : null,
		e is { Folder: true } ? Leaf("Open", 0xE838, () => Go(e.Path)) : null,
		e != null && !e.Folder ? Keyed("Look into it", 0xE7B3, "Space", Peek) : null,
		TaskbarContextMenu.Sep(),
		Keyed("New folder", 0xE8F4, "Ctrl+Shift+N", NewFolder, Real),
		TaskbarContextMenu.Sep(),
		TaskbarContextMenu.Sub("View", 0xE80A, ViewRows()), TaskbarContextMenu.Sub("Sort by", 0xE8CB, SortRows()),
		Keyed("Hidden files", 0xE7B3, "Ctrl+H", Hidden),
		Keyed("Refresh", 0xE72C, "F5", () => Reload()),
		TaskbarContextMenu.Sep(),
		e != null ? Leaf("Copy path", 0xF0E3, CopyPath) : null,
		Leaf("Windows' window", 0xEC50, () => Once(WantsWindows)));

	// Neither small nor the whole screen, as a dialog: also not by Win+Down and Win+Up.
	private static void NoBoxes(nint h) => SetWindowLongW(h, -16, GetWindowLongW(h, -16) & ~0x00030000);

	[DllImport("user32.dll")]
	private static extern int GetWindowLongW(nint h, int i);

	[DllImport("user32.dll")]
	private static extern int SetWindowLongW(nint h, int i, int value);

	// ----- for the tests

	internal string QaName { get => _nameBox?.Text ?? ""; set { _nameBox!.Text = value; } }

	internal void QaAccept() => Accept();

	internal static int QaFarMs;       // as if the drive were far away

	internal static Action? QaPaste;

	// As if another folder were being read.
	internal void QaGoing(string place) => _tab.Place = place;

	internal bool QaLooking => _looking;

	internal bool QaOpensFolder => _into?.Visibility == Visibility.Visible;

	internal string QaPickSaid => _count.Text;

	internal void QaKind(int i) => KindOf(i);

	internal string[] QaKindMenu() => KindMenu().Items.OfType<MenuItem>().Select(m => m.Header as string ?? "").ToArray();

	internal bool QaCanGo => CanGo;

	internal bool QaPickKey(Key k, bool ctrl = false, bool shift = false) => OnPickKey(k, ctrl, shift, false);

	internal void QaBrought(string[] files) => Brought(files);

	// What does not fit at the foot, or has too little room; "" is as it should be.
	internal string QaFoot()
	{
		FrameworkElement[] all = new FrameworkElement?[] { _nameBox, _kindButton, _go!.Visibility == Visibility.Visible ? _go : _into }.OfType<FrameworkElement>().Concat(((Panel)_go.Parent).Children.OfType<FrameworkElement>().Where(c => c.Visibility == Visibility.Visible)).Distinct().ToArray();
		Rect[] at = all.Select(e => e.TransformToAncestor((Visual)Content).TransformBounds(new Rect(e.RenderSize))).ToArray();
		List<string> bad = new List<string>();
		for (int i = 0; i < all.Length; i++)
		{
			if (at[i].Left < 0.0 || at[i].Right > ((FrameworkElement)Content).ActualWidth - 6.0 || at[i].Bottom > ((FrameworkElement)Content).ActualHeight - 4.0)
			{
				bad.Add($"{AutomationProperties.GetName(all[i])} goes over the edge, {at[i].Left:0} to {at[i].Right:0}");
			}
			for (int k = i + 1; k < all.Length; k++)
			{
				if (Rect.Intersect(at[i], at[k]) is { IsEmpty: false, Width: > 0.5, Height: > 0.5 })
				{
					bad.Add($"{AutomationProperties.GetName(all[i])} lies over {AutomationProperties.GetName(all[k])}");
				}
			}
		}
		if (_nameBox != null && _nameBox.ActualWidth < (Saves ? 180.0 : 140.0))
		{
			bad.Add($"the name has {_nameBox.ActualWidth:0}");
		}
		return string.Join("; ", bad);
	}

	internal FrameworkElement? QaPickRow => _footOfPick;

	internal string[] QaPickMenu(FileEntry? e) => PickMenu(e).Items.OfType<MenuItem>().Select(m => m.Header as string ?? "").ToArray();
}
