#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;

namespace Win81Layer;

// One note: a file, or a text that has none yet. Its page is made when it is looked at for the first time.
internal sealed class NotesTab
{
	internal string Id = Guid.NewGuid().ToString("N").Substring(0, 12);

	internal string? Path;

	internal string Title = "";

	internal NotesEditor? Editor;

	internal NotesCoding Coding = NotesCoding.Utf8, DiskCoding = NotesCoding.Utf8;

	internal NotesEnding Ending;

	internal bool Mixed, Lossy, Gone;   // Gone: its file is not there (any more)

	internal byte[] Tail = Array.Empty<byte>();

	internal NotesStamp Stamp, Asked;   // Asked: the state on the disk the user has already been asked about

	internal string Language = "";      // as the user chose it: "" by itself, "-" none; "?Json": as it was recognised when it was pasted

	internal bool Coded;                // the user chose the encoding before it had a file

	internal bool LongLines;

	internal NotesKept.Item? Waiting;   // as it was left the last time, not read yet

	internal CancellationTokenSource? Reading;

	internal double Progress = -1.0;

	internal bool Saving;

	internal long Changes, KeptChanges;  // counted; equal: what is kept is what is there

	internal long TitleAt = -1L;

	internal int Edition;

	internal int GoTo;   // a line to show once it is there

	internal string Name => Path != null ? System.IO.Path.GetFileName(Path) : Title.Length > 0 ? Title : "Untitled";

	internal int Length => Editor?.Document?.TextLength ?? 0;

	internal bool Dirty => Waiting != null ? Waiting.Dirty : Editor?.Document != null && (Path == null ? Length > 0 : Gone || !Editor.Document.UndoStack.IsOriginalFile || Coding != DiskCoding);

	internal bool Blank => Path == null && Waiting == null && Reading == null && Length == 0;

	internal bool Large => Length > 20_000_000;

	internal bool Known => Language.StartsWith('?');

	internal string Kind => Language == "-" ? "" : Language.Length > 0 && !Known ? Language : NotesColours.NameFor(Path) is { Length: > 0 } own ? own : Known ? Language.Substring(1) : "";

	internal bool Code => NotesColours.IsCode(Path, Kind);
}

// A notepad: tabs, any encoding, nothing ever lost. What is typed is kept beside its file until it is saved, so closing never asks
// and the next opening brings everything back.
internal sealed partial class NotesWindow : SmallApp
{
	private readonly List<NotesTab> _tabs = new List<NotesTab>();

	private NotesTab _tab = null!;

	private FileTabs _strip = null!;

	private Grid _page = null!;

	private NotesLine _line = null!;

	private TextBlock _where = null!, _count = null!, _wait = null!;

	private FilesButton _kindSign = null!, _zoomSign = null!, _endSign = null!, _codeSign = null!;

	private readonly DispatcherTimer _keepSoon;

	// For the tests: a folder of their own (null: nothing is kept there).
	internal static string? FolderForTest;

	internal static int AnsiForTest;

	private readonly NotesKept? _kept;

	private static NotesWindow? Live => All<NotesWindow>().FirstOrDefault(w => !w.IsOver && !w._rehearsed);

	private bool _rehearsed;

	// What was kept is being read. Until it is here nothing is written: a list without it would take its texts away.
	private Task<List<NotesKept.Item>>? _before;

	internal static int SlowForTest;

	private NotesWindow(StyleKind? kind = null, bool? glass = null, long began = 0, bool restore = true) : base("notes", "Notes", System.IO.Path.Combine(Environment.SystemDirectory, "notepad.exe"), 860.0, 620.0, 460.0, 300.0, kind: kind, glass: glass, began: began)
	{
		string? folder = FolderForTest ?? (AppsKept.Qa || SettingsStore.ReadOnlyDiagnostics ? null : System.IO.Path.Combine(AppsKept.Folder, "notes"));
		_kept = folder == null || !restore ? null : new NotesKept(folder);
		int slow = SlowForTest;
		_before = _kept is not { } keeps ? null : Task.Run(delegate
		{
			Thread.Sleep(slow);
			return keeps.Read();
		});
		_keepSoon = new DispatcherTimer(DispatcherPriority.Background);
		_keepSoon.Tick += delegate
		{
			_keepSoon.Stop();
			Keep();
		};
		_plus ??= Task.Run(FindPlus);
		_zoom = double.TryParse(Kept("zoom"), NumberStyles.Float, CultureInfo.InvariantCulture, out double z) ? Math.Clamp(z, 50.0, 400.0) : 100.0;
		_tabs.Add(_tab = new NotesTab());
		AllowDrop = true;
		PreviewDragEnter += Dragged;
		PreviewDragOver += Dragged;
		PreviewDrop += Dropped;
		PreviewMouseWheel += delegate(object _, MouseWheelEventArgs e)
		{
			if (Keyboard.Modifiers == ModifierKeys.Control && e.Delta != 0)
			{
				e.Handled = true;
				Zoom(e.Delta > 0 ? 1 : -1);
			}
		};
		Activated += delegate { LookOutside(); };
		Loaded += delegate { ToWork(); };
		Dress();
		// (read while the window was made: nearly always there by now, and then no empty page is seen first)
		if (!Restored(40))
		{
			_before!.ContinueWith(_ => Dispatcher.BeginInvoke((Action)delegate { Restored(0); }));
		}
		if (_tab.Editor == null && _tab.Reading == null && _tab.Waiting == null)
		{
			Fresh(_tab);
			Show(_tab);
		}
	}

	// ----- opening

	internal static void Open(string? path = null, int line = 0)
	{
		long began = Stopwatch.GetTimestamp();
		NotesWindow? w = Live;
		bool fresh = w == null;
		w ??= new NotesWindow(began: began);
		if (path != null)
		{
			w.OpenFile(path, line);
		}
		else if (!fresh && !w._tab.Blank)
		{
			w.NewTab();
		}
		if (fresh)
		{
			w.Present();
		}
		else
		{
			w.Front();
			w.ToWork();
		}
	}

	// A page with this file is there.
	internal static bool Shows(string file) => Live?._tabs.Any(t => string.Equals(t.Path, file, StringComparison.OrdinalIgnoreCase)) == true;

	internal static NotesWindow ForTest(StyleKind? kind = null, bool? glass = null, bool restore = true) => new NotesWindow(kind, glass, restore: restore);

	// Made and laid out once without being shown, while nobody is at the PC, so that the first real opening is quick.
	internal static void Rehearse()
	{
		if (Live != null)
		{
			return;
		}
		NotesWindow w = new NotesWindow(restore: false) { _rehearsed = true };
		w._tab.Editor!.Document.Text = "Notes";
		Ready(w);
	}

	internal Task OpenFile(string path, int line = 0, bool quick = true, NotesCoding? asked = null)
	{
		try
		{
			path = System.IO.Path.GetFullPath(path.Trim('"'));
		}
		catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
		{
			Say("That is not the name of a file.");
			return Task.CompletedTask;
		}
		if (_tabs.Find(t => string.Equals(t.Path, path, StringComparison.OrdinalIgnoreCase)) is { } there)
		{
			there.GoTo = line;
			To(there);
			if (there.Editor?.Document != null && there.Reading == null)
			{
				GoToWanted(there);
			}
			return Task.CompletedTask;
		}
		NotesTab t = new NotesTab { Path = path, GoTo = line };
		if (_tab.Blank)
		{
			_tabs[_tabs.IndexOf(_tab)] = t;
			Drop(_tab);
		}
		else
		{
			_tabs.Insert(_tabs.IndexOf(_tab) + 1, t);
		}
		_tab = t;
		Task work = Read(t, asked, quick);
		Show(t);
		KeepLater();
		return work;
	}

	private sealed record Found(NotesDisk.Loaded? File, TextDocument? Document, NotesText? Text, string? Trouble);

	// A file, or what was kept of a tab, off this thread; then into its page.
	private Task Read(NotesTab t, NotesCoding? asked = null, bool quick = false)
	{
		t.Reading?.Cancel();
		CancellationTokenSource stop = t.Reading = new CancellationTokenSource();
		t.Progress = 0.0;
		NotesKept.Item? w = t.Waiting;
		string? path = t.Path;
		NotesKept? kept = _kept;
		long told = 0L;
		Task<Found> work = Task.Run(delegate
		{
			if (w is { Edition: > 0 } && kept != null)
			{
				if (kept.TextOf(w) is string text)
				{
					NotesText own = new NotesText(text, NotesCoding.ById(w.Coding), NotesEnds.Of(text), w.Tail, false);
					return new Found(null, Made(own), own, null);
				}
				if (path == null || kept.Has(w))
				{
					return new Found(null, null, null, "");   // (it is there and cannot be read: never the one on the disk in its place)
				}
			}
			NotesDisk.Loaded l = NotesDisk.Load(path!, asked, AnsiForTest, p =>
			{
				if (Environment.TickCount64 - told > 90L)
				{
					told = Environment.TickCount64;
					Dispatcher.BeginInvoke((Action)delegate { Tell(t, p); });
				}
			}, stop.Token);
			TextDocument? d = l.Text == null ? null : Made(l.Text);
			return new Found(l, d, l.Text == null ? null : l.Text with { Text = "" }, null);
		}, stop.Token);
		bool ready = false;
		try
		{
			ready = quick && work.Wait(45);   // (nearly every file: no empty page is seen in between)
		}
		catch (AggregateException)
		{
		}
		if (ready)
		{
			Take(t, work.Result);
			return Task.CompletedTask;
		}
		TaskCompletionSource done = new TaskCompletionSource();
		work.ContinueWith(r => Dispatcher.BeginInvoke((Action)delegate
		{
			try
			{
				if (r.IsCompletedSuccessfully && !stop.IsCancellationRequested && !IsOver && ReferenceEquals(t.Reading, stop))
				{
					Take(t, r.Result);
				}
				else if (r.IsFaulted)
				{
					Logger.Log("Notes: reading: " + r.Exception!.InnerException?.GetType().Name);
					if (!IsOver && ReferenceEquals(t.Reading, stop))
					{
						Take(t, new Found(null, null, null, w is { Edition: > 0 } ? "" : r.Exception.InnerException is OutOfMemoryException ? t.Name + " does not fit into memory." : t.Name + " could not be read."));
					}
				}
			}
			finally
			{
				done.TrySetResult();
			}
		}), TaskScheduler.Default);
		return done.Task;
	}

	private static TextDocument Made(NotesText text)
	{
		TextDocument d = new TextDocument(text.Text);
		d.SetOwnerThread(null);
		return d;
	}

	private void Tell(NotesTab t, double p)
	{
		if (t.Reading != null && !IsOver)
		{
			t.Progress = p;
			if (t == _tab)
			{
				Waits();
			}
		}
	}

	private void Take(NotesTab t, Found f)
	{
		t.Reading = null;
		t.Progress = -1.0;
		NotesKept.Item? w = t.Waiting;
		string name = t.Name;
		if (f.Document == null || f.Text == null)
		{
			Failed(t, f, w, name);
			return;
		}
		f.Document.SetOwnerThread(Thread.CurrentThread);
		t.Waiting = null;
		(t.Coding, t.Ending, t.Mixed, t.Tail, t.Lossy, t.Gone) = (f.Text.Coding, f.Text.Ends.Main, f.Text.Ends.Mixed, f.Text.Tail, f.Text.Lossy, false);
		t.LongLines = f.Text.Ends.Longest > NotesEditor.LongLine;
		if (f.File != null)
		{
			(t.DiskCoding, t.Stamp) = (f.Text.Coding, f.File.Stamp);
		}
		else if (w != null)
		{
			(t.DiskCoding, t.Stamp, t.Ending) = (NotesCoding.ById(w.DiskCoding), w.Stamp, w.Ending);
			t.Gone = t.Path != null && !t.Stamp.There;
			f.Document.UndoStack.DiscardOriginalFileMarker();
		}
		bool large = f.Document.TextLength > 20_000_000;
		Fresh(t, f.Document);
		if (w != null)
		{
			int most = f.Document.TextLength;
			(int a, int b) = (Math.Clamp(w.Anchor, 0, most), Math.Clamp(w.Caret, 0, most));
			if (a == b)
			{
				t.Editor!.CaretOffset = b;
			}
			else
			{
				t.Editor!.Choose(Math.Min(a, b), Math.Abs(a - b), b < a);
			}
			double top = w.Top;
			t.Editor.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)delegate { t.Editor?.ScrollToVerticalOffset(top); });
		}
		if (t == _tab)
		{
			Show(t);
			GoToWanted(t);
			if (t.Lossy)
			{
				Say($"Some bytes of {name} do not belong to {t.Coding.Name}. Open it again with another encoding at the foot.", 7.0);
			}
		}
		else
		{
			Titles();
		}
		if (large)
		{
			_ = Task.Run(delegate { GC.Collect(2, GCCollectionMode.Forced, blocking: false); });   // (the bytes and the text it was made of)
		}
		KeepLater();
	}

	private void Failed(NotesTab t, Found f, NotesKept.Item? w, string name)
	{
		NotesAnswer a = f.File?.Answer ?? NotesAnswer.Failed;
		string? path = t.Path;
		if (w is { Edition: > 0 } && f.File == null)
		{
			// a text that was not saved anywhere else: it stays in its folder and its tab stays here
			Titles();
			if (t == _tab)
			{
				Show(t);
				Ask($"What was not saved of {name} cannot be read now.", ("Try again", () => _ = t.Waiting != null && t.Reading == null && _tabs.Contains(t) ? Read(t) : Task.CompletedTask), ("Later", delegate { }));
			}
			return;
		}
		if (a == NotesAnswer.Missing && w == null && path != null)
		{
			// like a new one that has its name already
			Fresh(t, new TextDocument());
			t.Gone = true;
			if (t == _tab)
			{
				Show(t);
			}
			Ask($"{name} is not there. Keep it as a new file?", ("Keep", delegate { }), ("Close", () => Remove(t)));
			return;
		}
		if (a == NotesAnswer.Denied && t.Editor?.Document != null)
		{
			Say(NotesDisk.Words(a, name, false));
			return;
		}
		if (t.Editor?.Document == null)
		{
			t.Waiting = null;
			Remove(t, quietly: true);
		}
		if (a == NotesAnswer.TooLarge && path != null)
		{
			Ask($"{name} has {f.File!.Size / 1048576.0:N0} MB. Notes opens files up to {NotesDisk.Most >> 20} MB.", ("Open in Windows' Notepad", () => WindowsNotepad(path)));
		}
		else
		{
			Say(f.Trouble ?? NotesDisk.Words(a, name, false), 6.0);
		}
	}

	// The page of a tab, with this text or an empty one.
	private void Fresh(NotesTab t, TextDocument? d = null)
	{
		NotesEditor e = t.Editor ?? Page(t);
		t.Editor = e;
		d ??= new TextDocument();
		e.Tongue = "";
		e.Wraps = false;
		Letters(e);
		e.Document = d;
		d.Changed += Changed;
		d.UndoStack.SizeLimit = d.TextLength > 20_000_000 ? 2000 : int.MaxValue;
		Comfort(t);
		t.Changes++;

		void Changed(object? _, DocumentChangeEventArgs c)
		{
			t.Changes++;
			if (t.Editor?.Document != d)
			{
				return;   // (a page that has been put away)
			}
			if (c.InsertionLength > NotesEditor.LongLine && !t.LongLines && NotesEnds.Of(c.InsertedText.Text).Longest > NotesEditor.LongLine)
			{
				t.LongLines = true;
				Dispatcher.BeginInvoke((Action)delegate { Comfort(t); });
			}
			if (t.Editor is { } own && own.Hits.Count > 0)
			{
				own.Mark(own.Hits.Moved(c.Offset, c.RemovalLength, c.InsertionLength), -1);
			}
			KeepLater();
			if (t == _tab)
			{
				FindLater();
				if (!_toTitles)
				{
					_toTitles = true;
					Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
					{
						_toTitles = false;
						Titles();
						Footing();
					});
				}
			}
		}
	}

	private bool _toTitles;

	private NotesEditor Page(NotesTab t)
	{
		NotesEditor e = new NotesEditor { Ending = () => NotesEnds.Sign(t.Ending), Pasting = s => Pastes(t, s) };
		e.Dress(L);
		Hints(t, e);
		e.TextArea.Caret.PositionChanged += delegate { FootingSoon(t); };
		e.TextArea.SelectionChanged += delegate { FootingSoon(t); };
		e.ContextMenuOpening += delegate(object _, ContextMenuEventArgs c)
		{
			c.Handled = true;
			ContextMenu m = PageMenu();
			m.PlacementTarget = e;
			m.Placement = c.CursorLeft < 0.0 ? System.Windows.Controls.Primitives.PlacementMode.Center : System.Windows.Controls.Primitives.PlacementMode.MousePoint;
			m.IsOpen = true;
		};
		return e;
	}

	// Letters, wrapping, numbers and colours, as the user has chosen them for this kind of text.
	private void Comfort(NotesTab t)
	{
		if (t.Editor is not { } e)
		{
			return;
		}
		bool code = t.Code, large = t.Length > 5_000_000;
		Letters(e);
		e.Wraps = !large && Kept(code ? "wrapcode" : "wrap") is var wrap && (code ? wrap == "1" : wrap != "0");
		e.Numbers = Kept(code ? "linescode" : "lines") is var lines && (code ? lines != "0" : lines == "1");
		e.Tongue = large || t.LongLines ? "" : t.Kind;
	}

	// Set on the view itself as well: before it stands in a window it would reckon with the letters of Windows, and then go through
	// the heights of all lines a second time.
	private void Letters(NotesEditor e)
	{
		FontFamily face = new FontFamily(Kept("font") ?? "Consolas");
		double size = Math.Round(Size_ * _zoom / 100.0, 1);
		if (e.FontFamily.Source != face.Source || e.FontSize != size || e.TextArea.TextView.ReadLocalValue(System.Windows.Documents.TextElement.FontSizeProperty) is not double)
		{
			(e.FontFamily, e.FontSize) = (face, size);
			TextOptions.SetTextFormattingMode(e.TextArea.TextView, TextFormattingMode.Display);
			System.Windows.Documents.TextElement.SetFontFamily(e.TextArea.TextView, face);
			System.Windows.Documents.TextElement.SetFontSize(e.TextArea.TextView, size);
		}
	}

	private double Size_ => double.TryParse(Kept("letters"), NumberStyles.Float, CultureInfo.InvariantCulture, out double s) ? Math.Clamp(s, 8.0, 48.0) : 14.0;

	private double _zoom;

	private void Zoom(int way)
	{
		double[] steps = { 50, 60, 70, 80, 90, 100, 110, 125, 150, 175, 200, 250, 300, 400 };
		_zoom = way == 0 ? 100.0 : way > 0 ? steps.FirstOrDefault(s => s > _zoom + 0.5, 400.0) : steps.LastOrDefault(s => s < _zoom - 0.5, 50.0);
		Keep("zoom", _zoom == 100.0 ? null : _zoom.ToString(CultureInfo.InvariantCulture));
		EachPage();
		Footing();
	}

	private void EachPage()
	{
		foreach (NotesTab t in _tabs)
		{
			Comfort(t);
		}
	}

	// ----- tabs

	internal NotesTab NewTab(string? text = null)
	{
		NotesTab t = new NotesTab();
		_tabs.Insert(_tabs.IndexOf(_tab) + 1, t);
		Fresh(t, text == null ? null : new TextDocument(text));
		if (text != null)
		{
			t.Editor!.Document.UndoStack.DiscardOriginalFileMarker();
			NotesEnds ends = NotesEnds.Of(text);
			(t.Ending, t.Mixed) = (ends.Main, ends.Mixed);
		}
		_tab = t;
		Show(t);
		KeepLater();
		return t;
	}

	private void To(NotesTab t)
	{
		if (t == _tab && t.Waiting == null && _page.Children.Count > 0 && ReferenceEquals(_shown, t.Editor))
		{
			ToWork();
			return;
		}
		_tab = t;
		if (t.Waiting != null && t.Reading == null)
		{
			_ = Read(t, quick: true);
		}
		Show(t);
		LookOutside();
		KeepLater();
	}

	private NotesEditor? _shown;

	private void Show(NotesTab t)
	{
		if (t != _tab)
		{
			return;
		}
		NotesEditor? e = t.Reading != null ? null : t.Editor;
		if (!ReferenceEquals(e, _shown) || (e != null && !_page.Children.Contains(e)))
		{
			if (_shown != null)
			{
				_shown.StopGlide();
				_page.Children.Remove(_shown);
			}
			_shown = e;
			_faults = null;
			Drop_();
			EndHint();
			if (e != null)
			{
				Loose(e);
				_page.Children.Insert(1, e);
			}
			_line.Follow(e);
		}
		Waits();
		Titles();
		Footing();
		FindAgain();
		ToWork();
	}

	private void Waits()
	{
		bool waits = _tab.Reading != null;
		_wait.Visibility = waits ? Visibility.Visible : Visibility.Collapsed;
		_wait.Text = waits && _tab.Progress > 0.02 ? $"Opening {_tab.Name}   {_tab.Progress * 100.0:0} %" : waits ? "Opening " + _tab.Name : "";
	}

	private void ToWork()
	{
		if (_shown != null && IsLoaded && !(_bar is { IsVisible: true, IsKeyboardFocusWithin: true }))
		{
			_shown.TextArea.Focus();
			Keyboard.Focus(_shown.TextArea);
		}
	}

	protected override void BackToWork() => ToWork();

	// A closed tab. With a text when it had changes, and then with everything needed to save it as it would have been.
	private sealed record Closed(string? Path, string? Text, NotesCoding Coding, NotesCoding DiskCoding, byte[] Tail, bool Lossy, string Language, NotesStamp Stamp, bool Gone);

	private readonly List<Closed> _gone = new List<Closed>();

	internal void CloseTab(NotesTab t)
	{
		if (t.Dirty && (t.Waiting != null || t.Length > 0 || t.Path != null))
		{
			if (t != _tab)
			{
				To(t);
			}
			Ask($"Save the changes to {t.Name}?", ("Save", async delegate
			{
				if (await Save(t))
				{
					Remove(t);
				}
			}), ("Do not save", () => Remove(t)));
			return;
		}
		Remove(t);
	}

	private void Remove(NotesTab t, bool quietly = false)
	{
		int i = _tabs.IndexOf(t);
		if (i < 0)
		{
			return;
		}
		if (!quietly && !t.Blank && !(t.Dirty && t.Length > 5_000_000))
		{
			_gone.Add(new Closed(t.Path, t.Dirty && t.Waiting == null ? t.Editor?.Document?.Text : null, t.Coding, t.DiskCoding, t.Tail, t.Lossy, t.Language, t.Stamp, t.Gone));
			if (_gone.Count > 10)
			{
				_gone.RemoveAt(0);
			}
		}
		_tabs.RemoveAt(i);
		OwnNotepad.Look();
		if (_tabs.Count == 0)
		{
			_tabs.Add(_tab = new NotesTab());
			Fresh(_tab);
			if (!quietly && IsLoaded)
			{
				Drop(t);
				Show(_tab);
				Close();
				return;
			}
		}
		else if (t == _tab)
		{
			To(_tabs[Math.Min(i, _tabs.Count - 1)]);
		}
		Drop(t);
		Show(_tab);
		KeepLater();
	}

	private void Drop(NotesTab t)
	{
		t.Reading?.Cancel();
		t.Reading = null;
		if (t.Editor is { } e)
		{
			bool large = t.Large;
			if (ReferenceEquals(_shown, e))
			{
				_page.Children.Remove(e);
				_line.Follow(null);
				_shown = null;
			}
			e.StopGlide();
			e.Mark(NotesHits.None, -1);
			e.Tongue = "";
			e.Document = new TextDocument();
			t.Editor = null;
			if (large)
			{
				_ = Task.Run(delegate { GC.Collect(2, GCCollectionMode.Forced, blocking: false); });
			}
		}
	}

	private void Reopen()
	{
		if (_gone.Count == 0)
		{
			return;
		}
		Closed c = _gone[^1];
		string? path = c.Path;
		_gone.RemoveAt(_gone.Count - 1);
		if (c.Text != null)
		{
			bool twice = path != null && _tabs.Exists(t => string.Equals(t.Path, path, StringComparison.OrdinalIgnoreCase));
			NewTab(c.Text);
			(_tab.Coding, _tab.DiskCoding, _tab.Tail, _tab.Language) = (c.Coding, c.DiskCoding, c.Tail, c.Language);
			if (path != null && !twice)
			{
				(_tab.Path, _tab.Stamp, _tab.Lossy, _tab.Gone) = (path, c.Stamp, c.Lossy, c.Gone);
				LookOutside();
			}
			Comfort(_tab);
			Titles();
			Footing();
		}
		else if (path != null)
		{
			_ = OpenFile(path);
		}
	}

	private void Titles()
	{
		foreach (NotesTab t in _tabs)
		{
			if (t.Path == null && t.Editor?.Document is { } d && t.Waiting == null && t.TitleAt != t.Changes)
			{
				(t.Title, t.TitleAt) = (NotesKind.Title(t.Kind, t.Kind.Length == 0 ? "" : Start(d)) is { Length: > 0 } named ? named : TitleOf(d), t.Changes);
			}
		}
		string name = _tab.Name;
		Title = name + " - Notes";
		Heading.Text = name;
		_strip.Show(_tabs.Select(t => ((t.Dirty && t.Path != null ? "\u2022 " : "") + t.Name, t.Path ?? FilePlace.Computer)), _tabs.IndexOf(_tab));
		Marks();
	}

	// A note without a name is called by its first words.
	private static string TitleOf(TextDocument d)
	{
		for (int i = 1; i <= Math.Min(20, d.LineCount); i++)
		{
			DocumentLine l = d.GetLineByNumber(i);
			string s = d.GetText(l.Offset, Math.Min(l.Length, 80)).Trim().TrimStart('#', '-', '*', '=').Trim();
			if (s.Any(char.IsLetterOrDigit))   // (a bracket says nothing)
			{
				s = string.Concat(s.Select(c => char.IsControl(c) ? ' ' : c));
				if (s.Length > 32)
				{
					int cut = s.LastIndexOf(' ', 32);
					s = s.Substring(0, cut > 12 ? cut : char.IsHighSurrogate(s[31]) ? 31 : 32);
				}
				return s;
			}
		}
		return "";
	}

	// ----- the line at the foot

	private FilesButton? _kindWord;   // the fourth word of the bar, which has the name of the kind

	private bool _toFoot;

	private void FootingSoon(NotesTab t)
	{
		if (t == _tab && !_toFoot)
		{
			_toFoot = true;
			Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
			{
				_toFoot = false;
				Footing();
			});
		}
	}

	private void Footing()
	{
		if (IsOver)
		{
			return;
		}
		bool there = _shown?.Document != null;
		foreach (FilesButton b in new[] { _kindSign, _zoomSign, _endSign, _codeSign })
		{
			b.Visibility = there ? Visibility.Visible : Visibility.Hidden;
		}
		if (!there)
		{
			_where.Text = _count.Text = "";
			return;
		}
		NotesEditor e = _shown!;
		CultureInfo c = CultureInfo.CurrentCulture;
		_where.Text = $"Line {e.TextArea.Caret.Line.ToString("N0", c)}, column {e.TextArea.Caret.Column.ToString("N0", c)}";
		// (a line end counts as one character, whichever way it is written)
		int picked = e.SelectionLength, extra = _tab.Ending == NotesEnding.Crlf && !_tab.Mixed ? 1 : 0;
		if (picked > 0)
		{
			int lines = e.Document.GetLineByOffset(e.SelectionStart + picked).LineNumber - e.Document.GetLineByOffset(e.SelectionStart).LineNumber;
			_count.Text = $"{(picked - lines * extra).ToString("N0", c)} of {All(e).ToString("N0", c)} characters";
		}
		else
		{
			long n = All(e);
			_count.Text = n == 1 ? "1 character" : n.ToString("N0", c) + " characters";
		}
		_kindSign.Shows(0, _tab.Kind.Length == 0 ? "Plain text" : KindWord);
		_kindWord?.Shows(0, KindWord);
		_zoomSign.Shows(0, _zoom.ToString("0", c) + " %");
		_endSign.Shows(0, _tab.Mixed ? "Mixed line endings" : NotesEnds.Name(_tab.Ending));
		_codeSign.Shows(0, _tab.Coding.Name);

		long All(NotesEditor x) => x.Document.TextLength - (long)(x.Document.LineCount - 1) * extra;
	}

	// ----- the frame

	protected override void Fill()
	{
		_strip = new FileTabs(L)
		{
			Chosen = i => To(_tabs[i]),
			Closed = i => CloseTab(_tabs[i]),
			Added = delegate { NewTab(); },
			Moved = (from, to) =>
			{
				NotesTab t = _tabs[from];
				_tabs.RemoveAt(from);
				_tabs.Insert(to, t);
				Titles();
				KeepLater();
			},
			Menu = i => Hang(TabMenu(i >= 0 ? _tabs[i] : null)),
			VerticalAlignment = VerticalAlignment.Bottom
		};
		_strip.Height = Kind switch { StyleKind.Mac => 38.0, StyleKind.Windows11 => 41.0, StyleKind.Windows81 => 30.0, _ => 29.0 };
		if (Mac)
		{
			(_strip.VerticalAlignment, _strip.Margin) = (VerticalAlignment.Center, new Thickness(0.0, 4.0, 8.0, 0.0));
			Tools.Children.Add(Group(Act(0xE8E5, "", "Open a file (Ctrl+O)", OpenDialog), Act(0xE74E, "", "Save (Ctrl+S)", () => _ = Save(_tab), () => _tab.Dirty), Act(0xE721, "", "Find (Ctrl+F)", () => Find(false), on: () => _bar is { IsVisible: true }), ActMenu(0xE712, "", "More", MoreMenu)));
		}
		else
		{
			_strip.HorizontalAlignment = HorizontalAlignment.Left;
		}
		UIElement[] words = { ActMenu(0, "File", "File", () => Menu(FileRows())), ActMenu(0, "Edit", "Edit", () => Menu(EditRows())), ActMenu(0, "View", "View", () => Menu(ViewRows())), _kindWord = Mac ? null! : ActMenu(0, KindWord, "What can be done with this text", () => Menu(KindRows())) };
		if (_kindWord != null && Kind is StyleKind.Windows81 or StyleKind.Windows7)
		{
			_kindWord.MinWidth = 84.0;   // (the tabs stand behind it and are to stay where they are)
		}
		Host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		Host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		Host.RowDefinitions.Add(new RowDefinition());
		if (Kind == StyleKind.Windows11)
		{
			if (!L.Glass)
			{
				// (without glass the title has the colour of the chosen tab, and the tab would not be seen on it)
				Middle.Children.Add(new Border { Background = L.Strip, Margin = new Thickness(-60.0, 0.0, -142.0, 0.0), IsHitTestVisible = false });
			}
			Lead.Children.Add(new Image { Source = Icon, Width = 16.0, Height = 16.0, Margin = new Thickness(6.0, 0.0, 6.0, 0.0), IsHitTestVisible = false });
			Panel.SetZIndex(Lead, 1);
			Grid commands = new Grid { Height = 40.0, Background = L.Bar };
			StackPanel left = Row(words), right = Row(Act(0xE74E, "", "Save (Ctrl+S)", () => _ = Save(_tab), () => _tab.Dirty), Act(0xE721, "", "Find (Ctrl+F)", () => Find(false), on: () => _bar is { IsVisible: true }));
			(left.Margin, right.Margin, right.HorizontalAlignment) = (new Thickness(6.0, 0.0, 0.0, 0.0), new Thickness(0.0, 0.0, 9.0, 0.0), HorizontalAlignment.Right);
			commands.Children.Add(left);
			commands.Children.Add(right);
			Host.Children.Add(commands);
		}
		else if (!Mac)
		{
			foreach (UIElement w in words)
			{
				Lead.Children.Add(w);
			}
			_strip.Margin = new Thickness(8.0, 0.0, 8.0, 0.0);
			Tools.Children.Add(Act(0xE74E, "", "Save (Ctrl+S)", () => _ = Save(_tab), () => _tab.Dirty));
			Tools.Children.Add(Act(0xE721, "", "Find (Ctrl+F)", () => Find(false), on: () => _bar is { IsVisible: true }));
		}
		Middle.Children.Add(_strip);

		bool found = _bar is { IsVisible: true };
		MakeBar();
		Grid.SetRow(_bar!, 1);
		Host.Children.Add(_bar!);

		_page = new Grid { ClipToBounds = true };
		_line?.Follow(null);   // (the page would hold the old one, and with it the whole old frame)
		_line = new NotesLine(L);
		_wait = Text("", 13.0, L.Ink2);
		(_wait.HorizontalAlignment, _wait.Visibility, _wait.IsHitTestVisible) = (HorizontalAlignment.Center, Visibility.Collapsed, false);
		_page.Children.Add(_line);
		_page.Children.Add(_wait);
		Grid.SetRow(_page, 2);
		Host.Children.Add(_page);

		double tall = Kind is StyleKind.Mac or StyleKind.Windows11 ? 28.0 : 24.0;
		_where = Text("", 12.0, L.Ink2);
		_count = Text("", 12.0, L.Ink2);
		double lift = Kind == StyleKind.Windows11 ? 3.0 : 0.0;   // (on one line with the words of the buttons)
		_count.Margin = new Thickness(18.0, 0.0, 12.0, lift);
		_where.Margin = new Thickness(NotesEditor.Side - (Mac ? 14.0 : 12.0), 0.0, 0.0, lift);   // (in line with the text above)
		_kindSign = Sign("What kind of text this is", () => Menu(Languages()));
		_zoomSign = Sign("Zoom (Ctrl+0 for 100 %)", ZoomMenu);
		_endSign = Sign("Line endings", EndingMenu);
		_codeSign = Sign("Encoding", CodingMenu);
		StackPanel signs = Row(_kindSign, _zoomSign, _endSign, _codeSign);
		DockPanel.SetDock(signs, Dock.Right);
		DockPanel.SetDock(_where, Dock.Left);
		Foot.Children.Add(signs);
		Foot.Children.Add(_where);
		Foot.Children.Add(_count);

		NotesEditor? shown = _shown;
		_shown = null;
		if (shown != null)
		{
			Loose(shown);
		}
		foreach (NotesTab t in _tabs)
		{
			t.Editor?.Dress(L);
		}
		if (_tab.Editor != null || _tab.Reading != null)
		{
			Show(_tab);
		}
		if (found)
		{
			Find(_replacing);
		}

		FilesButton Sign(string name, Func<ContextMenu> menu)
		{
			FilesButton b = null!;
			b = new FilesButton(L, 0, "", name, delegate { Above(menu(), b); }) { Height = tall, WordSize = 12.0, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2.0, 0.0, 0.0, 0.0) };
			return b;
		}
	}

	private void Above(ContextMenu m, UIElement from)
	{
		m.PlacementTarget = from;
		m.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
		m.VerticalOffset = -2.0;
		m.IsOpen = true;
	}

	private void Hang(ContextMenu m)
	{
		m.PlacementTarget = _strip;
		m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
		m.IsOpen = true;
	}

	// ----- what is kept until it is saved

	private bool Restores => Kept("restore") != "0";

	private long _turn;

	private void KeepLater()
	{
		if (_kept == null || IsOver)
		{
			return;
		}
		int size = _tabs.Sum(t => t.Dirty && t.Changes != t.KeptChanges ? t.Length : 0);
		_keepSoon.Stop();
		_keepSoon.Interval = TimeSpan.FromSeconds(size > 8_000_000 ? 8.0 : 1.0);
		_keepSoon.Start();
	}

	private (long Turn, List<NotesKept.Item> Items, Dictionary<string, Func<TextReader>> Texts, List<(NotesTab, long)> Marks) Snapshot()
	{
		List<NotesKept.Item> items = new List<NotesKept.Item>();
		Dictionary<string, Func<TextReader>> texts = new Dictionary<string, Func<TextReader>>();
		List<(NotesTab, long)> marks = new List<(NotesTab, long)>();
		foreach (NotesTab t in _tabs)
		{
			if (t.Waiting is { } w)
			{
				items.Add(w with { On = t == _tab });
				continue;
			}
			if (t.Blank || (t.Path == null && t.Length == 0) || t.Editor?.Document == null)
			{
				if (t.Path != null && t.Reading != null)
				{
					items.Add(new NotesKept.Item { Id = t.Id, Path = t.Path, Title = t.Title, On = t == _tab });
				}
				continue;
			}
			NotesEditor e = t.Editor;
			bool dirty = t.Dirty;
			if (!dirty)
			{
				t.KeptChanges = -1L;   // (its text is not kept from here on: when it is needed again, it is written again)
			}
			if (dirty && (t.Changes != t.KeptChanges || t.Edition == 0))
			{
				t.Edition++;
				ITextSource now = e.Document.CreateSnapshot();
				texts[t.Id] = now.CreateReader;
				marks.Add((t, t.Changes));
			}
			items.Add(new NotesKept.Item
			{
				Id = t.Id,
				Path = t.Path ?? "",
				Title = t.Title,
				Coding = t.Coding.Id,
				DiskCoding = t.DiskCoding.Id,
				Language = t.Language,
				Ending = t.Ending,
				Dirty = dirty,
				On = t == _tab,
				Caret = e.CaretOffset,
				Anchor = e.SelectionLength == 0 ? e.CaretOffset : e.CaretOffset == e.SelectionStart ? e.SelectionStart + e.SelectionLength : e.SelectionStart,
				Top = Math.Max(0.0, e.VerticalOffset),
				Stamp = t.Gone ? default : t.Stamp,
				Edition = dirty ? t.Edition : 0,
				Letters = e.Document.TextLength,
				Tail = t.Tail
			});
		}
		return (++_turn, items, texts, marks);
	}

	private void Keep()
	{
		if (_kept is not { } kept || IsOver)
		{
			return;
		}
		if (!Restored(0))
		{
			KeepLater();
			return;
		}
		(long turn, List<NotesKept.Item> items, Dictionary<string, Func<TextReader>> texts, List<(NotesTab, long)> marks) = Snapshot();
		CountEnds();
		Task.Run(delegate
		{
			bool good = false;
			try
			{
				good = kept.Write(turn, items, texts);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				Logger.Log("Notes: keeping: " + ex.GetType().Name + " 0x" + ex.HResult.ToString("X8", CultureInfo.InvariantCulture));
			}
			if (good)
			{
				Dispatcher.BeginInvoke((Action)delegate
				{
					if (turn != _turn)
					{
						return;   // (a later list is on its way and may have left these texts out)
					}
					foreach ((NotesTab t, long changes) in marks)
					{
						t.KeptChanges = changes;
					}
				});
			}
		});
	}

	// The endings may have changed (a block was taken out, a step back): counted again while nobody types.
	private void CountEnds()
	{
		NotesTab t = _tab;
		if (!t.Mixed || t.Editor?.Document is not { TextLength: < 20_000_000 } d)
		{
			return;
		}
		ITextSource now = d.CreateSnapshot();
		ITextSourceVersion version = now.Version;
		Task.Run(() => NotesEnds.Of(now.Text)).ContinueWith(r => Dispatcher.BeginInvoke((Action)delegate
		{
			if (r.IsCompletedSuccessfully && t.Editor?.Document == d && d.Version.BelongsToSameDocumentAs(version) && d.Version.CompareAge(version) == 0 && t.Mixed != r.Result.Mixed)
			{
				(t.Mixed, t.Ending) = (r.Result.Mixed, r.Result.Main);
				Footing();
			}
		}));
	}

	// Whether what was kept is here (wait: that long at most, in ms); what has just come is put among the tabs.
	private bool Restored(int wait)
	{
		if (_before is not { } before)
		{
			return true;
		}
		try
		{
			if (!before.Wait(wait))
			{
				return false;
			}
		}
		catch (AggregateException ex)
		{
			Logger.Log("Notes: what was kept: " + ex.InnerException?.GetType().Name);
			_before = null;
			return true;
		}
		_before = null;
		Restore(before.Result);
		return true;
	}

	private void Restore(List<NotesKept.Item> items)
	{
		if (IsOver || items.Count == 0 || (!Restores && !items.Exists(i => i.Dirty)))
		{
			return;
		}
		NotesTab first = _tab;
		int at = 0;
		NotesTab? on = null;
		foreach (NotesKept.Item i in items)
		{
			NotesTab? twin = i.Path.Length > 0 ? _tabs.Find(x => string.Equals(x.Path, i.Path, StringComparison.OrdinalIgnoreCase)) : null;
			if (!i.Dirty && (twin != null || !Restores))
			{
				continue;
			}
			NotesTab t = new NotesTab { Id = i.Id, Path = i.Path.Length > 0 ? i.Path : null, Title = i.Title, Waiting = i, Coding = NotesCoding.ById(i.Coding), DiskCoding = NotesCoding.ById(i.DiskCoding), Ending = i.Ending, Stamp = i.Stamp, Language = i.Language, Edition = i.Edition };
			if (twin is { Dirty: true })
			{
				(t.Title, t.Path, t.Stamp) = (t.Name, null, default);   // (both have something of their own)
				t.Waiting = i with { Path = "", Title = t.Title, Stamp = default };
			}
			else if (twin != null)
			{
				// opened again before this was read: the tab is there with what the disk has, and gets what was not saved
				_tabs[_tabs.IndexOf(twin)] = t;
				t.GoTo = twin.GoTo;
				bool seen = twin == _tab;
				_tab = seen ? t : _tab;
				Drop(twin);
				if (seen)
				{
					To(t);
				}
				continue;
			}
			_tabs.Insert(at++, t);
			on = i.On ? t : on;
		}
		if (at == 0)
		{
			return;
		}
		if (first.Blank)
		{
			_tabs.Remove(first);
			Drop(first);
			To(on ?? _tabs[0]);
		}
		else
		{
			Titles();
		}
	}

	private bool _leaves;

	protected override bool MayClose()
	{
		if (_leaves || _rehearsed)
		{
			return true;
		}
		List<NotesTab> dirty = _tabs.Where(t => t.Dirty && (t.Waiting != null || t.Length > 0 || t.Path != null)).ToList();
		if (_kept == null || !Restores)
		{
			if (dirty.Count > 0)
			{
				Ask(dirty.Count == 1 ? $"Save the changes to {dirty[0].Name}?" : $"{dirty.Count} notes have changes that are not saved.", ("Save", async delegate
				{
					foreach (NotesTab t in dirty)
					{
						if (t.Waiting != null)
						{
							await Read(t);
						}
						if (!await Save(t))
						{
							return;
						}
					}
					Leave();
				}), ("Do not save", Leave));
				return false;
			}
			if (_kept != null)
			{
				_tabs.Clear();
				LastKeep(wait: true);
			}
			return true;
		}
		if (LastKeep(wait: _tabs.Sum(t => t.Changes != t.KeptChanges ? t.Length : 0) < 4_000_000))
		{
			return true;
		}
		if (dirty.Count == 0)
		{
			return true;
		}
		Ask("What is not saved could not be kept (the disk may be full). Save it first?", ("Save", async delegate
		{
			foreach (NotesTab t in dirty)
			{
				if (!await Save(t))
				{
					return;
				}
			}
			Leave();
		}), ("Close anyway", Leave));
		return false;
	}

	private void Leave()
	{
		_leaves = true;
		if (_kept != null && !Restores)
		{
			_tabs.Clear();
			LastKeep(wait: true);
		}
		Close();
	}

	// The last writing. A large text goes on after the window has gone, on a thread the program waits for when it ends.
	private bool LastKeep(bool wait)
	{
		if (_kept is not { } kept)
		{
			return true;
		}
		_keepSoon.Stop();
		if (!Restored(4000))
		{
			return false;
		}
		(long turn, List<NotesKept.Item> items, Dictionary<string, Func<TextReader>> texts, _) = Snapshot();
		bool good = true;
		void Write()
		{
			try
			{
				kept.Write(turn, items, texts);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				good = false;
				Logger.Log("Notes: the last keeping: " + ex.GetType().Name);
			}
		}
		if (wait)
		{
			Write();
			return good;
		}
		new Thread(Write) { IsBackground = false, Name = "Notes keeping" }.Start();
		return true;
	}

	protected override void Over()
	{
		_keepSoon.Stop();
		_findSoon?.Stop();
		_finding?.Cancel();
		_line.Follow(null);
		foreach (NotesTab t in _tabs.Append(_tab).Distinct().ToList())
		{
			Drop(t);
		}
		_tabs.Clear();
		_gone.Clear();
		OwnNotepad.Look(all: true);
	}
}
