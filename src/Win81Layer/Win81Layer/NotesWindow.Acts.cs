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
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;

namespace Win81Layer;

// What the notepad does: saving, finding, menus, keys.
internal sealed partial class NotesWindow
{
	// ----- saving

	private static string Folder => FolderForTest ?? Path.Combine(AppsKept.Folder, "notes");

	// True: the text is in its file.
	internal Task<bool> Save(NotesTab t) => t.Path == null ? SaveAs(t) : Save(t, t.Path, t.Coding, force: false);

	internal Func<string, string?>? AskPathForTest;

	private Task<bool> SaveAs(NotesTab t)
	{
		if (t.Editor?.Document == null)
		{
			return Task.FromResult(false);
		}
		(string name, string filter) = t.Path != null ? (Path.GetFileName(t.Path), "Text files (*.txt)|*.txt|All files (*.*)|*.*") : Named(t);
		string? to;
		if (AskPathForTest != null)
		{
			to = AskPathForTest(name);
		}
		else
		{
			Microsoft.Win32.SaveFileDialog d = new Microsoft.Win32.SaveFileDialog { Title = "Save as", FileName = name, Filter = filter, FilterIndex = t.Path == null || Path.GetExtension(t.Path).Equals(".txt", StringComparison.OrdinalIgnoreCase) ? 1 : 2, AddExtension = t.Path == null, OverwritePrompt = true };
			if (t.Path != null)
			{
				d.InitialDirectory = Path.GetDirectoryName(t.Path);
			}
			to = d.ShowDialog(this) == true ? d.FileName : null;
		}
		if (to == null)
		{
			return Task.FromResult(false);
		}
		to = Path.GetFullPath(to);
		NotesCoding fit = Fitting(t, to);
		return fit == t.Coding ? Save(t, to, fit, force: true) : Fits();

		async Task<bool> Fits()
		{
			bool done = await Save(t, to, fit, force: true);
			if (done)
			{
				Say($"Saved as {fit.Name}: Windows reads the letters in such a file only so.", 6.0);
			}
			return done;
		}
	}

	// force: whatever lies on the disk there is written over (the user has been asked).
	private async Task<bool> Save(NotesTab t, string path, NotesCoding coding, bool force, bool anyway = false)
	{
		if (t.Editor?.Document is not { } d || t.Saving || t.Reading != null)
		{
			return false;
		}
		bool own = string.Equals(path, t.Path, StringComparison.OrdinalIgnoreCase);
		string name = Path.GetFileName(path);
		if (t.Lossy && own && !anyway)
		{
			Ask($"Some bytes of {name} do not belong to {coding.Name} and are shown as \uFFFD. Saving writes the \uFFFD in their place.", ("Save anyway", () => _ = Save(t, path, coding, force, anyway: true)), ("Save as", () => _ = SaveAs(t)));
			return false;
		}
		ITextSource now = d.CreateSnapshot();
		ITextSourceVersion version = now.Version;
		byte[] tail = t.Tail;
		NotesStamp? expected = own && !force ? t.Stamp : null;   // (an empty one: no file was there, so one that is there now is somebody else's)
		t.Saving = true;
		NotesStamp stamp = default;
		NotesAnswer a = NotesAnswer.Failed;
		(int Count, int At, string What) cannot = default;
		try
		{
			await Task.Run(delegate
			{
				if (!anyway)
				{
					using TextReader r = now.CreateReader();
					cannot = coding.Cannot(r);
				}
				if (cannot.Count == 0)
				{
					a = NotesDisk.Save(path, now.CreateReader, coding, tail, expected, Folder, out stamp);
				}
			});
		}
		catch (Exception ex)
		{
			Logger.Log("Notes: saving: " + ex.GetType().Name);   // (whatever it was: the user is told that nothing was saved)
			(a, cannot) = (NotesAnswer.Failed, default);
		}
		finally
		{
			t.Saving = false;
		}
		if (IsOver || t.Editor?.Document != d)
		{
			return a == NotesAnswer.Done && cannot.Count == 0;
		}
		if (cannot.Count > 0)
		{
			int line = d.GetLineByOffset(Math.Min(cannot.At, d.TextLength)).LineNumber;
			string which = cannot.What == "\uFFFD" ? "half a character" : "\u201C" + cannot.What + "\u201D";
			Ask(cannot.Count == 1 ? $"{coding.Name} has no place for {which} in line {line}." : $"{coding.Name} has no place for {cannot.Count:N0} characters, the first is {which} in line {line}.", ("Save as UTF-8", () => _ = Save(t, path, NotesCoding.Utf8, force)), (cannot.Count == 1 ? "Write ? for it" : "Write ? for them", () => _ = Save(t, path, coding, force, anyway: true)));
			return false;
		}
		switch (a)
		{
		case NotesAnswer.Done:
			bool first = t.Path == null || !own;
			(t.Path, t.Stamp, t.Coding, t.DiskCoding, t.Gone, t.Lossy, t.Asked) = (path, stamp, coding, coding, false, false, default);
			t.Editor.Pause();   // (the next letter is a step of its own: joined to the last one it would count as saved)
			if (version.CompareAge(d.Version) == 0)
			{
				d.UndoStack.MarkAsOriginalFile();
			}
			else
			{
				d.UndoStack.DiscardOriginalFileMarker();   // (typed on meanwhile)
			}
			foreach (NotesTab twin in _tabs.Where(x => x != t && string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase)).ToList())
			{
				if (twin.Dirty)
				{
					// its file was written over, its own text was not saved anywhere: it stays as a note without a file
					(twin.Title, twin.TitleAt, twin.Path, twin.Gone, twin.Stamp) = (twin.Name, -1L, null, false, default);
					twin.Waiting = twin.Waiting is { } left ? left with { Path = "", Stamp = default } : null;
					continue;
				}
				Remove(twin, quietly: true);
			}
			if (first)
			{
				Comfort(t);
			}
			Titles();
			Footing();
			KeepLater();
			return true;
		case NotesAnswer.Changed:
			Ask($"{name} was changed by another program since you opened it.", ("Save mine", () => _ = Save(t, path, coding, force: true, anyway)), ("Take the one on the disk", () => _ = Again(t)));
			return false;
		default:
			Ask(NotesDisk.Words(a, name, saving: true), ("Save as", () => _ = SaveAs(t)));
			return false;
		}
	}

	private async void SaveAll()
	{
		foreach (NotesTab t in _tabs.Where(t => t.Dirty && t.Path != null).ToList())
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
	}

	// ----- the file was changed by somebody else

	private bool _looks;

	internal void LookOutside()
	{
		if (_looks || IsOver)
		{
			return;
		}
		List<(NotesTab T, string Path, NotesStamp Was)> all = _tabs.Where(t => t.Path != null && t.Editor?.Document != null && t.Reading == null && !t.Saving && (t == _tab || !t.Dirty)).Select(t => (t, t.Path!, t.Stamp)).ToList();
		if (all.Count == 0)
		{
			return;
		}
		_looks = true;
		Task.Run(() => all.Select(x => NotesStamp.Of(x.Path)).ToList()).ContinueWith(r => Dispatcher.BeginInvoke((Action)delegate
		{
			_looks = false;
			if (!r.IsCompletedSuccessfully || IsOver)
			{
				return;
			}
			for (int i = 0; i < all.Count; i++)
			{
				(NotesTab t, string path, NotesStamp was) = all[i];
				NotesStamp now = r.Result[i];
				if (now == was || t.Path != path || t.Stamp != was || t.Saving || t.Reading != null || !_tabs.Contains(t))
				{
					continue;
				}
				if (!now.There)
				{
					if (!t.Gone)
					{
						t.Gone = true;
						Titles();
						KeepLater();   // (the text here is now the only one)
						if (t == _tab)
						{
							Say($"{t.Name} is no longer in its folder. It stays here until you save it or close it.", 7.0);
						}
					}
				}
				else if (t.Gone || !t.Dirty)
				{
					if (t.Gone && !t.Editor!.Document.UndoStack.IsOriginalFile)
					{
						continue;
					}
					_ = Again(t);
				}
				else if (t == _tab && t.Asked != now && QaCard.Length == 0)
				{
					t.Asked = now;
					Ask($"{t.Name} was changed by another program, and here too.", ("Keep mine", delegate { }), ("Take the one on the disk", () => _ = Again(t)));
				}
			}
		}));
	}

	// The file is read again into the same page. Only what differs changes, and it can be undone.
	internal async Task Again(NotesTab t, NotesCoding? asked = null)
	{
		if (t.Path is not { } path || t.Editor?.Document is not { } d)
		{
			return;
		}
		// (it may have been written anew in another encoding; if it is still one of the old ones, then the one of before)
		NotesCoding was = t.DiskCoding;
		int page = was.Id.StartsWith("cp", StringComparison.Ordinal) ? int.Parse(was.Id.AsSpan(2), CultureInfo.InvariantCulture) : AnsiForTest;
		NotesDisk.Loaded l = await Task.Run(() => NotesDisk.Load(path, asked, page));
		if (asked == null && !was.HoldsAll && l.Text is { } plain && plain.Coding == NotesCoding.Utf8 && System.Text.Ascii.IsValid(plain.Text))
		{
			l = l with { Text = plain with { Coding = was } };
		}
		if (IsOver || t.Editor?.Document != d || !_tabs.Contains(t))
		{
			return;
		}
		if (l.Text == null)
		{
			Say(NotesDisk.Words(l.Answer, t.Name, false), 6.0);
			return;
		}
		double top = t.Editor.VerticalOffset;
		if (l.Text.Text.Length > 20_000_000)
		{
			Fresh(t, new TextDocument(l.Text.Text));
		}
		else
		{
			using (d.RunUpdate())
			{
				if ((t.Ending, t.Mixed) != (l.Text.Ends.Main, l.Text.Ends.Mixed))
				{
					Turns(t, d, l.Text.Ends.Main, l.Text.Ends.Mixed);
				}
				t.Editor.Become(l.Text.Text);
			}
		}
		t.Editor.Pause();
		t.Editor.Document.UndoStack.MarkAsOriginalFile();
		(t.Coding, t.DiskCoding, t.Ending, t.Mixed, t.Tail, t.Lossy, t.Stamp, t.Gone, t.Asked) = (l.Text.Coding, l.Text.Coding, l.Text.Ends.Main, l.Text.Ends.Mixed, l.Text.Tail, l.Text.Lossy, l.Stamp, false, default);
		t.LongLines = l.Text.Ends.Longest > NotesEditor.LongLine;
		Comfort(t);
		t.Editor.ScrollToVerticalOffset(top);
		Titles();
		Footing();
		KeepLater();
		if (t.Lossy && t == _tab)
		{
			Say($"Some bytes of {t.Name} do not belong to {t.Coding.Name}.", 6.0);
		}
	}

	// ----- other programs

	private static Task<string?>? _plus;

	private static string? FindPlus()
	{
		try
		{
			foreach (Microsoft.Win32.RegistryKey root in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
			{
				using Microsoft.Win32.RegistryKey? k = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\notepad++.exe");
				if (k?.GetValue(null) is string s && File.Exists(s.Trim('"')))
				{
					return s.Trim('"');
				}
			}
			foreach (Environment.SpecialFolder f in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
			{
				string at = Path.Combine(Environment.GetFolderPath(f), "Notepad++", "notepad++.exe");
				if (File.Exists(at))
				{
					return at;
				}
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
		{
		}
		return null;
	}

	private void WindowsNotepad(string path) => Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe"), path, "Windows' Notepad");

	private void Start(string program, string path, string name)
	{
		ShellLaunch.Run(delegate
		{
			try
			{
				ProcessStartInfo i = new ProcessStartInfo(program) { UseShellExecute = true };
				i.ArgumentList.Add(path);
				Process.Start(i)?.Dispose();
			}
			catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
			{
				Dispatcher.BeginInvoke((Action)delegate { Say(name + " could not be started."); });
			}
		});
	}

	private void Copied(string text)
	{
		try
		{
			Clipboard.SetDataObject(text, copy: true);
		}
		catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException)
		{
			Say("The clipboard is held by another program.");
		}
	}

	private void OpenDialog()
	{
		Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { Title = "Open", Multiselect = true, Filter = "All files (*.*)|*.*|Text files (*.txt)|*.txt" };
		if (_tab.Path != null)
		{
			d.InitialDirectory = Path.GetDirectoryName(_tab.Path);
		}
		if (d.ShowDialog(this) == true)
		{
			foreach (string f in d.FileNames)
			{
				_ = OpenFile(f);
			}
		}
	}

	private static void Dragged(object sender, DragEventArgs e)
	{
		if (e.Data.GetDataPresent(DataFormats.FileDrop))
		{
			e.Effects = DragDropEffects.Copy;
			e.Handled = true;
		}
	}

	private void Dropped(object sender, DragEventArgs e)
	{
		if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
		{
			e.Handled = true;
			foreach (string f in files.Take(40))
			{
				_ = OpenFile(f);
			}
			Activate();
		}
	}

	// ----- menus

	private static MenuItem Leaf(string text, string keys, Action act, bool can = true)
	{
		MenuItem i = TaskbarContextMenu.Leaf(text, act);
		(i.InputGestureText, i.IsEnabled) = (keys, can);
		return i;
	}

	private static Separator Sep() => TaskbarContextMenu.Sep();

	private object[] FileRows()
	{
		bool file = _tab.Path != null && !_tab.Gone, there = _shown != null;
		string path = _tab.Path ?? "";
		List<object> rows = new List<object>
		{
			Leaf("New tab", "Ctrl+T", () => NewTab()),
			Leaf("Open\u2026", "Ctrl+O", OpenDialog),
			Sep(),
			Leaf("Save", "Ctrl+S", () => _ = Save(_tab), there && _tab.Dirty),
			Leaf("Save as\u2026", "Ctrl+Shift+S", () => _ = SaveAs(_tab), there),
			Leaf("Save all", "", SaveAll, _tabs.Exists(t => t.Dirty && t.Path != null)),
			Sep(),
			Leaf("Show in folder", "", () => FileShell.OpenLocation(path), file),
			Leaf("Copy path", "", () => Copied(path), _tab.Path != null)
		};
		if (_plus is { IsCompletedSuccessfully: true, Result: string plus })
		{
			rows.Add(Leaf("Open in Notepad++", "", () => Start(plus, path, "Notepad++"), file));
		}
		rows.Add(Leaf("Open in Windows' Notepad", "", () => WindowsNotepad(path), file));
		rows.Add(Sep());
		rows.Add(TaskbarContextMenu.Check("Bring open notes back next time", Restores, on => Keep("restore", on ? null : "0")));
		rows.Add(Leaf("Close tab", "Ctrl+W", () => CloseTab(_tab)));
		return rows.ToArray();
	}

	private object[] EditRows()
	{
		TextDocument? d = _shown?.Document;
		bool there = d != null, picked = _shown?.SelectionLength > 0;
		List<object> rows = new List<object>
		{
			Leaf("Undo", "Ctrl+Z", () => _shown?.Undo(), d?.UndoStack.CanUndo == true),
			Leaf("Redo", "Ctrl+Y", () => _shown?.Redo(), d?.UndoStack.CanRedo == true),
			Sep(),
			Leaf("Cut", "Ctrl+X", () => _shown?.Cut(), picked),
			Leaf("Copy", "Ctrl+C", () => _shown?.Copy(), picked),
			Leaf("Paste", "Ctrl+V", () => _shown?.Paste(), there),
			Sep(),
			Leaf("Find", "Ctrl+F", () => Find(false), there),
			Leaf("Replace", "Ctrl+H", () => Find(true), there),
			Leaf("Go to line", "Ctrl+G", GoTo, there),
			Sep(),
			TaskbarContextMenu.Sub("Lines",
				Leaf("Duplicate", "Ctrl+D", () => _shown?.DuplicateLines(), there),
				Leaf("Move up", "Alt+Up", () => _shown?.MoveLines(true), there),
				Leaf("Move down", "Alt+Down", () => _shown?.MoveLines(false), there),
				Leaf("Delete", "Ctrl+Shift+K", () => _shown?.DeleteLines(), there),
				Leaf("Comment", "Ctrl+/", Comment, there && NotesColours.CommentOf(_tab.Path, _tab.Kind).Open.Length > 0)),
			Leaf("Time and date", "F5", Now, there)
		};
		return rows.ToArray();
	}

	private object[] ViewRows()
	{
		bool code = _tab.Code;
		string wrap = code ? "wrapcode" : "wrap", lines = code ? "linescode" : "lines", font = Kept("font") ?? "Consolas";
		double size = Size_;
		MenuItem Font(string name) => TaskbarContextMenu.Choice(name, font == name, delegate
		{
			Keep("font", name == "Consolas" ? null : name);
			EachPage();
		});
		MenuItem Letters(double s) => TaskbarContextMenu.Choice(s.ToString("0", CultureInfo.CurrentCulture), Math.Abs(size - s) < 0.1, delegate
		{
			Keep("letters", s == 14.0 ? null : s.ToString(CultureInfo.InvariantCulture));
			EachPage();
		});
		string[] fonts = { "Consolas", "Cascadia Mono", "Courier New", "Lucida Console", "Segoe UI", "Georgia" };
		List<object> faces = fonts.Concat(fonts.Contains(font) ? Array.Empty<string>() : new[] { font }).Select(f => (object)Font(f)).ToList();
		faces.Add(Sep());
		faces.Add(Leaf("Other\u2026", "", OtherFont));
		bool large = _tab.Length > 5_000_000;
		MenuItem wraps = TaskbarContextMenu.Check("Word wrap", _shown?.Wraps == true, on =>
		{
			Keep(wrap, code ? on ? "1" : null : on ? null : "0");
			EachPage();
		});
		wraps.InputGestureText = "Alt+Z";
		wraps.IsEnabled = !large;
		return new object[]
		{
			wraps,
			TaskbarContextMenu.Check("Line numbers", _shown?.Numbers == true, on =>
			{
				Keep(lines, code ? on ? null : "0" : on ? "1" : null);
				EachPage();
			}),
			Sep(),
			TaskbarContextMenu.Sub("Font", faces.ToArray()),
			TaskbarContextMenu.Sub("Size", new[] { 11.0, 12.0, 13.0, 14.0, 15.0, 16.0, 18.0, 20.0, 24.0 }.Select(s => (object)Letters(s)).ToArray()),
			TaskbarContextMenu.Sub("Kind of text", Languages()),
			Sep(),
			Leaf("Larger", "Ctrl++", () => Zoom(1)),
			Leaf("Smaller", "Ctrl+-", () => Zoom(-1)),
			Leaf("100 %", "Ctrl+0", () => Zoom(0), _zoom != 100.0)
		};
	}

	private void OtherFont()
	{
		using System.Windows.Forms.FontDialog d = new System.Windows.Forms.FontDialog { ShowEffects = false, FontMustExist = true };
		try
		{
			d.Font = new System.Drawing.Font(Kept("font") ?? "Consolas", (float)(Size_ * 0.75));
		}
		catch (ArgumentException)
		{
		}
		if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK)
		{
			Keep("font", d.Font.Name);
			Keep("letters", Math.Round(d.Font.SizeInPoints / 0.75).ToString(CultureInfo.InvariantCulture));
			EachPage();
		}
	}

	// On a Mac one menu holds it all.
	private ContextMenu MoreMenu()
	{
		List<object> rows = FileRows().Where(r => r is not MenuItem { Header: "Open\u2026" or "Save" }).ToList();
		rows.Insert(rows.Count - 3, TaskbarContextMenu.Sub("Edit", EditRows()));
		rows.Insert(rows.Count - 3, TaskbarContextMenu.Sub("View", ViewRows()));
		rows.Insert(rows.Count - 3, TaskbarContextMenu.Sub(KindWord, KindRows()));
		rows.Insert(rows.Count - 3, Sep());
		return Menu(rows.ToArray());
	}

	private ContextMenu PageMenu()
	{
		TextDocument? d = _shown?.Document;
		bool picked = _shown?.SelectionLength > 0;
		List<object> rows = new List<object>
		{
			Leaf("Undo", "Ctrl+Z", () => _shown?.Undo(), d?.UndoStack.CanUndo == true),
			Leaf("Redo", "Ctrl+Y", () => _shown?.Redo(), d?.UndoStack.CanRedo == true),
			Sep(),
			Leaf("Cut", "Ctrl+X", () => _shown?.Cut(), picked),
			Leaf("Copy", "Ctrl+C", () => _shown?.Copy(), picked),
			Leaf("Paste", "Ctrl+V", () => _shown?.Paste()),
			Leaf("Delete", "Del", () => ApplicationCommands.Delete.Execute(null, _shown?.TextArea), picked),
			Sep(),
			Leaf("Select all", "Ctrl+A", () => _shown?.SelectAll()),
			Leaf("Find", "Ctrl+F", () => Find(false)),
			Sep(),
			TaskbarContextMenu.Sub(KindWord, KindRows())
		};
		if (picked && AskMenu.Words(() => _shown?.SelectedText) is { } ask)
		{
			rows.Insert(rows.Count - 2, ask);
		}
		return Menu(rows.ToArray());
	}

	private ContextMenu TabMenu(NotesTab? t)
	{
		if (t == null)
		{
			return Menu(Leaf("New tab", "Ctrl+T", () => NewTab()), Leaf("Open the last closed tab", "Ctrl+Shift+T", Reopen, _gone.Count > 0));
		}
		bool file = t.Path != null && !t.Gone;
		return Menu(
			Leaf("Close", "Ctrl+W", () => CloseTab(t)),
			Leaf("Close the others", "", delegate
			{
				To(t);
				foreach (NotesTab other in _tabs.Where(x => x != t && !x.Dirty).ToList())
				{
					Remove(other);
				}
				if (_tabs.Count > 1)
				{
					Say("Notes with changes stay open.");
				}
			}, _tabs.Count > 1),
			Leaf("Open the last closed tab", "Ctrl+Shift+T", Reopen, _gone.Count > 0),
			Sep(),
			Leaf("Show in folder", "", () => FileShell.OpenLocation(t.Path!), file),
			Leaf("Copy path", "", () => Copied(t.Path!), t.Path != null));
	}

	private ContextMenu ZoomMenu() => Menu(Leaf("Larger", "Ctrl++", () => Zoom(1)), Leaf("Smaller", "Ctrl+-", () => Zoom(-1)), Leaf("100 %", "Ctrl+0", () => Zoom(0), _zoom != 100.0));

	private ContextMenu EndingMenu() => Menu(new[] { NotesEnding.Crlf, NotesEnding.Lf, NotesEnding.Cr }.Select(e => (object)TaskbarContextMenu.Choice(NotesEnds.Name(e), !_tab.Mixed && _tab.Ending == e, () => Endings(e))).ToArray());

	internal void Endings(NotesEnding to)
	{
		if (_tab.Editor is not { Document: { } d } e)
		{
			return;
		}
		string text = d.Text, made = NotesEnds.Made(text, to);
		if (made != text)
		{
			int line = e.TextArea.Caret.Line, column = e.TextArea.Caret.Column;
			double top = e.VerticalOffset;
			using (d.RunUpdate())
			{
				Turns(_tab, d, to, mixed: false);
				d.Replace(0, d.TextLength, made);
			}
			e.TextArea.Caret.Location = new TextLocation(line, column);
			e.ScrollToVerticalOffset(top);
		}
		(_tab.Ending, _tab.Mixed) = (to, false);
		Footing();
		Titles();
	}

	// The ending for new lines is a part of the step: taken back with it, or the next line would end otherwise than all the others.
	private void Turns(NotesTab t, TextDocument d, NotesEnding to, bool mixed)
	{
		(NotesEnding, bool) was = (t.Ending, t.Mixed);
		d.UndoStack.Push(new Turned(((NotesEnding Ending, bool Mixed) x) =>
		{
			(t.Ending, t.Mixed) = x;
			FootingSoon(t);
		}, was, (to, mixed)));
	}

	private sealed class Turned(Action<(NotesEnding, bool)> set, (NotesEnding, bool) was, (NotesEnding, bool) to) : IUndoableOperation
	{
		public void Undo() => set(was);

		public void Redo() => set(to);
	}

	private ContextMenu CodingMenu()
	{
		int ansi = NotesCoding.Ansi;
		List<NotesCoding> all = new List<NotesCoding> { NotesCoding.Utf8, NotesCoding.Utf8Mark, NotesCoding.Little, NotesCoding.Big };
		foreach (int page in new[] { ansi, 1253, 1252, 1251, 737 })
		{
			if (!all.Contains(NotesCoding.Page(page)))
			{
				all.Add(NotesCoding.Page(page));
			}
		}
		MenuItem again = TaskbarContextMenu.Sub("Open again as", all.Where(c => c != NotesCoding.Utf8Mark).Select(c => (object)TaskbarContextMenu.Choice(c.Name, c == _tab.Coding, () => OpenAgain(c))).ToArray());
		again.IsEnabled = _tab.Path != null && !_tab.Gone;
		return Menu(again, TaskbarContextMenu.Sub("Save as", all.Select(c => (object)TaskbarContextMenu.Choice(c.Name, c == _tab.Coding, () => SaveWith(c))).ToArray()));
	}

	internal void OpenAgain(NotesCoding c)
	{
		NotesTab t = _tab;
		if (t.Dirty)
		{
			Ask("Your changes are not in the file yet and go when it is read again.", ("Open again", () => _ = Again(t, c)));
			return;
		}
		_ = Again(t, c);
	}

	internal Task<bool> SaveWith(NotesCoding c)
	{
		if (_tab.Path != null)
		{
			return Save(_tab, _tab.Path, c, force: false);
		}
		_tab.Coding = _tab.DiskCoding = c;
		_tab.Coded = true;
		Footing();
		return Task.FromResult(true);
	}

	// ----- small things

	internal void Now() => _shown?.Put(DateTime.Now.ToString("g", CultureInfo.CurrentCulture));

	private void Comment()
	{
		(string open, string close) = NotesColours.CommentOf(_tab.Path, _tab.Kind);
		if (open.Length > 0)
		{
			_shown?.Comment(open, close);
		}
	}

	private void GoToWanted(NotesTab t)
	{
		if (t.GoTo <= 0 || t.Editor?.Document == null)
		{
			return;
		}
		int line = t.GoTo;
		t.GoTo = 0;
		ToLine(t.Editor, line);
	}

	private void ToLine(NotesEditor e, int line)
	{
		line = Math.Clamp(line, 1, e.Document.LineCount);
		e.TextArea.ClearSelection();
		e.CaretOffset = e.Document.GetLineByNumber(line).Offset;
		e.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)delegate { Middle_(e); });
	}

	// The caret in the middle of the page, unless it can be seen already.
	private static void Middle_(NotesEditor e)
	{
		if (e.Scroll is not { ViewportHeight: > 0.0 } s || e.Document == null)
		{
			return;
		}
		double y = e.TextArea.TextView.GetVisualTopByDocumentLine(e.TextArea.Caret.Line), h = e.TextArea.TextView.DefaultLineHeight;
		if (y < s.VerticalOffset + h || y > s.VerticalOffset + s.ViewportHeight - 3.0 * h)
		{
			e.StopGlide();
			e.ScrollToVerticalOffset(Math.Max(0.0, y - s.ViewportHeight * 0.4));
		}
		e.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)delegate
		{
			if (e.Document != null)
			{
				e.TextArea.Caret.BringCaretToView();   // (sideways, and where wrapped lines were only guessed)
			}
		});
	}

	// ----- the bar for finding, replacing and going to a line

	private Border? _bar;

	private TextBox? _what, _with, _lineBox;

	private TextBlock _hits = null!, _ofLines = null!;

	private UIElement _findRow = null!, _withRow = null!, _lineRow = null!;

	private bool _replacing, _sameCase, _word, _pattern;

	private void MakeBar()
	{
		string what = _what?.Text ?? "", with = _with?.Text ?? "";
		double high = Kind switch { StyleKind.Mac => 30.0, StyleKind.Windows11 => 32.0, _ => 28.0 };
		(Grid field, TextBox box) = Field("Find", 200.0);
		(Grid other, TextBox into) = Field("Replace with", 200.0, lens: false);
		(Grid number, TextBox line) = Field("Line", 200.0, lens: false);
		(_what, _with, _lineBox) = (box, into, line);
		foreach (Grid g in new[] { field, other, number })
		{
			(g.Width, g.Height, g.HorizontalAlignment) = (double.NaN, high, HorizontalAlignment.Stretch);
		}
		into.Margin = new Thickness(30.0, 0.0, 10.0, 1.0);
		other.Children.OfType<TextBlock>().First().Margin = new Thickness(32.0, 0.0, 10.0, 1.0);
		_hits = Text("", 12.0, L.Ink2);
		(_hits.HorizontalAlignment, _hits.Margin, _hits.IsHitTestVisible) = (HorizontalAlignment.Right, new Thickness(0.0, 0.0, 12.0, 1.0), false);
		field.Children.Add(_hits);
		_ofLines = Text("", 12.0, L.Ink2);
		(_ofLines.HorizontalAlignment, _ofLines.Margin, _ofLines.IsHitTestVisible) = (HorizontalAlignment.Right, new Thickness(0.0, 0.0, 12.0, 1.0), false);
		number.Children.Add(_ofLines);
		FilesButton Flip(string word, string name, Func<bool> get, Action turn) => Act(0, word, name, delegate
		{
			turn();
			Marks();
			FindAgain(move: true);
		}, on: get);
		Grid Line(Grid first, params UIElement[] rest)
		{
			Grid g = new Grid();
			g.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 400.0, Width = new GridLength(1000.0, GridUnitType.Star) });
			g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
			g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			StackPanel p = Row(rest);
			p.Margin = new Thickness(6.0, 0.0, 0.0, 0.0);
			Grid.SetColumn(p, 1);
			g.Children.Add(first);
			g.Children.Add(p);
			return g;
		}
		Grid Closes(Grid g)
		{
			FilesButton x = Act(0xE711, "", "Close (Esc)", CloseBar);
			x.SignSize = 11.0;
			Grid.SetColumn(x, 3);
			g.Children.Add(x);
			return g;
		}
		_findRow = Closes(Line(field, Flip("Aa", "Same case", () => _sameCase, () => _sameCase = !_sameCase), Flip("Word", "Whole words only", () => _word, () => _word = !_word), Flip(".*", "Pattern (regular expression)", () => _pattern, () => _pattern = !_pattern), Act(0xE70E, "", "The one before (Shift+F3)", () => Step(-1)), Act(0xE70D, "", "The next one (F3)", () => Step(1)), Act(0, "Lines", "Only the lines with it, in a new tab", OnlyLines)));
		_withRow = Line(other, Act(0, "Replace", "Replace this one (Enter)", ReplaceOne), Act(0, "Replace all", "Replace all (Ctrl+Enter)", () => _ = ReplaceAll()));
		((Grid)_withRow).Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
		_lineRow = Closes(Line(number, Act(0, "Go", "Go to this line", TakeLine)));
		StackPanel rows = new StackPanel { Children = { _findRow, _withRow, _lineRow } };
		if (Mac)
		{
			_bar = Pane(rows, new Thickness(12.0, 2.0, 12.0, 6.0));
			_bar.Padding = new Thickness(7.0);
		}
		else
		{
			_bar = new Border { Background = L.Bar, BorderBrush = L.Line, BorderThickness = new Thickness(0.0, 0.0, 0.0, 1.0), Padding = new Thickness(Kind == StyleKind.Windows11 ? 12.0 : 7.0, Kind == StyleKind.Windows11 ? 2.0 : 6.0, 7.0, Kind == StyleKind.Windows11 ? 8.0 : 6.0), Child = rows };
		}
		_bar.Visibility = Visibility.Collapsed;
		(box.Text, into.Text) = (what, with);
		box.Padding = new Thickness(0.0, 0.0, 70.0, 0.0);
		box.TextChanged += delegate { FindAgain(move: true); };
		box.PreviewKeyDown += delegate(object _, KeyEventArgs e)
		{
			if (e.Key == Key.Enter)
			{
				e.Handled = true;
				Step(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
			}
		};
		into.PreviewKeyDown += delegate(object _, KeyEventArgs e)
		{
			if (e.Key == Key.Enter)
			{
				e.Handled = true;
				if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
				{
					_ = ReplaceAll();
				}
				else
				{
					ReplaceOne();
				}
			}
		};
		line.PreviewKeyDown += delegate(object _, KeyEventArgs e)
		{
			if (e.Key == Key.Enter)
			{
				e.Handled = true;
				TakeLine();
			}
		};
	}

	private bool Finds => _bar is { Visibility: Visibility.Visible } && _findRow.Visibility == Visibility.Visible;

	internal void Find(bool replace)
	{
		if (_shown?.Document == null)
		{
			return;
		}
		_replacing = replace;
		(_findRow.Visibility, _withRow.Visibility, _lineRow.Visibility) = (Visibility.Visible, replace ? Visibility.Visible : Visibility.Collapsed, Visibility.Collapsed);
		bool had = _bar!.Visibility == Visibility.Visible;
		_bar.Visibility = Visibility.Visible;
		if (!had && _shown.SelectionLength is > 0 and < 200 && _shown.SelectedText is { } s && s.AsSpan().IndexOfAny('\r', '\n') < 0 && !_pattern)
		{
			_what!.Text = s;
		}
		_from = _shown.SelectionLength > 0 ? _shown.SelectionStart : _shown.CaretOffset;
		_what!.Focus();
		_what.SelectAll();
		Marks();
		FindAgain();
	}

	private void GoTo()
	{
		if (_shown?.Document is not { } d)
		{
			return;
		}
		(_findRow.Visibility, _withRow.Visibility, _lineRow.Visibility) = (Visibility.Collapsed, Visibility.Collapsed, Visibility.Visible);
		_bar!.Visibility = Visibility.Visible;
		_shown.Mark(NotesHits.None, -1);
		_lineBox!.Text = _shown.TextArea.Caret.Line.ToString(CultureInfo.InvariantCulture);
		_ofLines.Text = "of " + d.LineCount.ToString("N0", CultureInfo.CurrentCulture);
		_lineBox.Focus();
		_lineBox.SelectAll();
		Marks();
	}

	private void TakeLine()
	{
		string digits = string.Concat(_lineBox!.Text.Where(char.IsAsciiDigit));
		if (_shown?.Document == null || digits.Length == 0)
		{
			return;
		}
		int line = int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : int.MaxValue;
		NotesEditor e = _shown;
		CloseBar();
		ToLine(e, line);
	}

	private void CloseBar()
	{
		_bar!.Visibility = Visibility.Collapsed;
		_finding?.Cancel();
		_findSoon?.Stop();
		_shown?.Mark(NotesHits.None, -1);
		Marks();
		Keyboard.ClearFocus();
		ToWork();
	}

	private DispatcherTimer? _findSoon;

	private CancellationTokenSource? _finding;

	private int _from;   // where a search begins that is still being typed

	private NotesQuery Query => new NotesQuery(_what!.Text, _sameCase, _word, _pattern);

	// The text changed: the marks moved with it, and what is new is looked for once the typing rests.
	private void FindLater()
	{
		if (!Finds)
		{
			return;
		}
		if (_findSoon == null)
		{
			_findSoon = new DispatcherTimer(DispatcherPriority.Background);
			_findSoon.Tick += delegate
			{
				_findSoon.Stop();
				FindAgain();
			};
		}
		_findSoon.Stop();
		_findSoon.Interval = TimeSpan.FromMilliseconds(_tab.Length > 4_000_000 ? 700.0 : 160.0);
		_findSoon.Start();
	}

	internal Task Searching { get; private set; } = Task.CompletedTask;

	// move: the next hit from where the search began is shown (the words are being typed).
	private void FindAgain(bool move = false)
	{
		_finding?.Cancel();
		if (!Finds || _shown?.Document is not { } d)
		{
			return;
		}
		NotesEditor e = _shown;
		NotesQuery q = Query;
		if (q.What.Length == 0 || q.Wrong != null)
		{
			e.Mark(NotesHits.None, -1);
			_hits.Text = q.Wrong ?? "";
			return;
		}
		CancellationTokenSource stop = _finding = new CancellationTokenSource();
		ITextSource text = d.CreateSnapshot();
		ITextSourceVersion version = text.Version;
		Task<NotesHits> work = Task.Run(() => q.All(text.TextLength, text.GetText, stop.Token), stop.Token);
		Searching = work.ContinueWith(r => Dispatcher.BeginInvoke((Action)delegate
		{
			if (stop.IsCancellationRequested || IsOver || _shown != e || e.Document != d)
			{
				return;
			}
			if (r.IsFaulted)
			{
				e.Mark(NotesHits.None, -1);
				_hits.Text = r.Exception!.InnerException is System.Text.RegularExpressions.RegexMatchTimeoutException ? "Takes too long" : "No answer";
				return;
			}
			if (!r.IsCompletedSuccessfully || d.Version.CompareAge(version) != 0)
			{
				return;   // (typed on: it is looked for again)
			}
			NotesHits hits = r.Result;
			int now = -1;
			if (move && hits.Count > 0)
			{
				now = hits.From(_from) % hits.Count;
				Goes(e, hits, now);
			}
			else
			{
				now = At(e, hits);
			}
			e.Mark(hits, now);
			Counted(hits, now);
		}), TaskScheduler.Default).Unwrap_();
	}

	private static int At(NotesEditor e, NotesHits hits)
	{
		int i = hits.From(e.SelectionStart);
		return i < hits.Count && hits.At[i] == e.SelectionStart && hits.Length(i) == e.SelectionLength && e.SelectionLength > 0 ? i : -1;
	}

	private void Counted(NotesHits hits, int now)
	{
		CultureInfo c = CultureInfo.CurrentCulture;
		string many = hits.Count.ToString("N0", c) + (hits.More ? "+" : "");
		_hits.Text = hits.Count == 0 ? "Not found" : now >= 0 ? $"{(now + 1).ToString("N0", c)} of {many}" : many;
	}

	private void Goes(NotesEditor e, NotesHits hits, int i)
	{
		int at = hits.At[i], length = hits.Length(i);
		if (at + length > e.Document.TextLength)
		{
			return;
		}
		if (length == 0)
		{
			e.TextArea.ClearSelection();
			e.CaretOffset = at;
		}
		else
		{
			e.Choose(at, length);
		}
		Middle_(e);
	}

	internal void Step(int way)
	{
		if (_shown?.Document == null)
		{
			return;
		}
		if (!Finds || _what!.Text.Length == 0)
		{
			Find(_replacing);
			return;
		}
		NotesEditor e = _shown;
		NotesHits hits = e.Hits;
		if (hits.Count == 0)
		{
			return;
		}
		int start = e.SelectionStart, end = start + e.SelectionLength, i;
		if (way > 0)
		{
			i = hits.From(e.SelectionLength > 0 || At(e, hits) >= 0 ? Math.Max(start + 1, end) : start);
			i = i < hits.Count && hits.Length(i) == 0 && hits.At[i] == start && e.SelectionLength == 0 ? i + 1 : i;
			i = i >= hits.Count ? 0 : i;
		}
		else
		{
			i = hits.From(start) - 1;
			i = i < 0 ? hits.Count - 1 : i;
		}
		Goes(e, hits, i);
		_from = hits.At[i];
		e.Mark(hits, i);
		Counted(hits, i);
	}

	internal void ReplaceOne()
	{
		if (_shown?.Document is not { } d || _what!.Text.Length == 0)
		{
			return;
		}
		NotesEditor e = _shown;
		int i = At(e, e.Hits);
		if (i < 0)
		{
			Step(1);
			return;
		}
		int at = e.Hits.At[i];
		NotesQuery q = Query;
		try
		{
			// (a pattern may look around: it needs the text; the rest is known)
			List<NotesQuery.Edit> one = q.Pattern ? q.Edits(d.Text, _with!.Text, NotesEnds.Sign(_tab.Ending), default, at) : new List<NotesQuery.Edit> { new NotesQuery.Edit(at, e.Hits.Length(i), _with!.Text) };
			if (one.Count == 0)
			{
				Step(1);
				return;
			}
			d.Replace(one[0].At, one[0].Length, one[0].New);
			e.TextArea.ClearSelection();
			e.CaretOffset = one[0].At + one[0].New.Length;
		}
		catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
		{
			Say("This pattern takes too long.");
			return;
		}
		_from = e.CaretOffset;
		if (e.Hits.Count > 0)
		{
			Step(1);
		}
		FindLater();
	}

	// All of them as one step back. Counted off this thread; a few are changed one by one, so that caret and marks stay where they are.
	internal async Task ReplaceAll()
	{
		if (_shown?.Document is not { } d || _what!.Text.Length == 0)
		{
			return;
		}
		NotesEditor e = _shown;
		NotesQuery q = Query;
		string with = _with!.Text, sign = NotesEnds.Sign(_tab.Ending);
		for (int tries = 0; tries < 3; tries++)
		{
			ITextSource now = d.CreateSnapshot();
			ITextSourceVersion version = now.Version;
			List<NotesQuery.Edit> edits;
			(int At, int Length, string New) joined = default;
			try
			{
				edits = await Task.Run(delegate
				{
					string text = now.Text;
					List<NotesQuery.Edit> all = q.Edits(text, with, sign, default);
					if (all.Count > 1000)
					{
						joined = NotesQuery.Joined(text, all);
					}
					return all;
				});
			}
			catch (Exception ex) when (ex is System.Text.RegularExpressions.RegexMatchTimeoutException or OutOfMemoryException)
			{
				Say(ex is OutOfMemoryException ? "There is not enough memory for that." : "This pattern takes too long.");
				return;
			}
			if (IsOver || e.Document != d)
			{
				return;
			}
			if (d.Version.CompareAge(version) != 0)
			{
				continue;   // (typed on meanwhile)
			}
			if (edits.Count == 0)
			{
				Say("Nothing was found to replace.");
				return;
			}
			int caret = e.CaretOffset;
			e.TextArea.ClearSelection();
			using (d.RunUpdate())
			{
				if (joined.New != null)
				{
					foreach (NotesQuery.Edit x in edits)
					{
						if (x.At + x.Length > e.CaretOffset)
						{
							break;
						}
						caret += x.New.Length - x.Length;
					}
					d.Replace(joined.At, joined.Length, joined.New);
				}
				else
				{
					for (int i = edits.Count - 1; i >= 0; i--)
					{
						d.Replace(edits[i].At, edits[i].Length, edits[i].New);
					}
				}
			}
			if (joined.New != null)
			{
				e.CaretOffset = Math.Clamp(caret, 0, d.TextLength);
			}
			FindAgain();
			Say(edits.Count == 1 ? "1 replaced." : edits.Count.ToString("N0", CultureInfo.CurrentCulture) + " replaced.", 3.0);
			return;
		}
	}

	// ----- keys

	protected override bool Pressed(Key key, bool ctrl, bool shift, bool alt)
	{
		if (Hears(key))
		{
			return true;
		}
		if (ctrl && alt)
		{
			return false;   // (AltGr: letters of other keyboards)
		}
		NotesEditor? e = _shown;
		bool inText = e != null && e.IsKeyboardFocusWithin;
		switch (key)
		{
		case Key.T when ctrl && shift: Reopen(); return true;
		case Key.T or Key.N when ctrl: NewTab(); return true;
		case Key.W or Key.F4 when ctrl: CloseTab(_tab); return true;
		case Key.Tab when ctrl:
			if (_tabs.Count > 1)
			{
				To(_tabs[(_tabs.IndexOf(_tab) + (shift ? _tabs.Count - 1 : 1)) % _tabs.Count]);
			}
			return true;
		case >= Key.D1 and <= Key.D9 when ctrl && !shift:
			int i = key == Key.D9 ? _tabs.Count - 1 : key - Key.D1;
			if (i < _tabs.Count)
			{
				To(_tabs[i]);
			}
			return true;
		case Key.O when ctrl: OpenDialog(); return true;
		case Key.S when ctrl: _ = shift ? SaveAs(_tab) : _tab.Dirty ? Save(_tab) : Task.FromResult(true); return true;
		case Key.F when ctrl: Find(false); return true;
		case Key.H when ctrl: Find(true); return true;
		case Key.G when ctrl: GoTo(); return true;
		case Key.F3: Step(shift ? -1 : 1); return true;
		case Key.F when shift && alt: Tidy(); return true;
		case Key.F8: Check(); return true;
		case Key.Escape when _bar is { Visibility: Visibility.Visible }: CloseBar(); return true;
		case Key.OemPlus or Key.Add when ctrl: Zoom(1); return true;
		case Key.OemMinus or Key.Subtract when ctrl: Zoom(-1); return true;
		case Key.D0 or Key.NumPad0 when ctrl: Zoom(0); return true;
		case Key.Z when alt && e != null:
			string wrap = _tab.Code ? "wrapcode" : "wrap";
			bool on = !e.Wraps;
			Keep(wrap, _tab.Code ? on ? "1" : null : on ? null : "0");
			EachPage();
			return true;
		}
		if (!inText)
		{
			return false;
		}
		switch (key)
		{
		case Key.D when ctrl: e!.DuplicateLines(); return true;
		case Key.K when ctrl && shift: e!.DeleteLines(); return true;
		case Key.Up when alt: e!.MoveLines(true); return true;
		case Key.Down when alt: e!.MoveLines(false); return true;
		case Key.OemQuestion or Key.Divide when ctrl: Comment(); return true;
		case Key.F5: Now(); return true;
		case Key.B when ctrl && _tab.Kind == "MarkDown": e!.Around("**"); return true;
		case Key.I when ctrl && _tab.Kind == "MarkDown": e!.Around("*"); return true;
		case Key.D8 when ctrl && shift && _tab.Kind == "MarkDown": e!.Listed(false); return true;
		case Key.D7 when ctrl && shift && _tab.Kind == "MarkDown": e!.Listed(true); return true;
		}
		return false;
	}
}

internal static class NotesTasks
{
	// (a search counts as done when its marks are there)
	internal static Task Unwrap_(this Task<DispatcherOperation> t) => t.ContinueWith(o => o.Result.Task, TaskScheduler.Default).Unwrap();
}
