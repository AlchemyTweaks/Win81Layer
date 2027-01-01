#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Win81Layer;

// The right side of the tasks, and the form for a new one.
internal sealed partial class TskWindow
{
	private object? _shownFor;

	private string? _drawn;

	private StackPanel? _page;

	private UIElement? _firstKey;

	private List<SvcFacts.Event>? _runs;

	private bool _asksRuns, _noLog;

	private void FirstKey() => _firstKey?.Focus();

	private string Drawn(Tsk r) => string.Join('|', r.Id, r.T.State, r.T.Result, r.T.Last.Ticks, r.T.Next.Ticks, r.Doing, In(r, G.Changed), r.T.Xml.Length);

	private bool _unsaid;   // nothing was there to choose from yet

	private void Choose()
	{
		List<Tsk> all = Picked();
		if (all.Count == 1 && all[0].Id.Equals(_shownFor) && _page != null)
		{
			Follow();
			return;
		}
		(_runs, _asksRuns, _noLog, _shownFor, _page, _firstKey) = (null, false, false, all.Count == 1 ? all[0].Id : null, null, null);
		if (all.Count == 0)
		{
			(_drawn, _unsaid) = (null, !_have);
			Nobody(_have && _rows.Count > 0 ? "Choose a task to see what it does and when." : "");
		}
		else
		{
			Draw(all);
		}
	}

	private void Draw(List<Tsk> all)
	{
		_drawn = string.Join(';', all.Select(Drawn));
		if (all.Count > 1)
		{
			Several(all);
		}
		else
		{
			Page(all[0]);
		}
	}

	private void Follow()
	{
		List<Tsk> all = Picked();
		if (all.Count == 0)
		{
			if (_shownFor != null || _drawn != null || _have && _unsaid)
			{
				Choose();
			}
		}
		else if (string.Join(';', all.Select(Drawn)) != _drawn)
		{
			double at = Scrolled;
			Draw(all);
			Scrolled = at;
		}
	}

	private static string Small(string s) => s.Length == 0 ? s : char.ToLower(s[0]) + s.Substring(1);

	private void Page(Tsk r)
	{
		TskTask t = r.T;
		StackPanel p = _page = new StackPanel();
		p.Children.Add(Para(t.Name, 17.0, L.Ink, strong: true));
		TextBox under = Plain(string.Join("  ·  ", new[] { t.Folder.Trim('\\'), t.Maker }.Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Select(Soft)), "Folder and maker", 12.5, L.Ink2);
		under.Margin = new Thickness(-2.0, 3.0, 0.0, 0.0);
		if (under.Text.Length > 0)
		{
			p.Children.Add(under);
		}
		StackPanel line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0.0, 12.0, 0.0, 0.0) };
		line.Children.Add(new Image { Source = SvcArt.State(L, r.Mood, r.Care != null), Width = 16.0, Height = 16.0, Margin = new Thickness(0.0, 0.0, 8.0, 0.0), VerticalAlignment = VerticalAlignment.Center });
		line.Children.Add(Text(r.Doing ?? (r.Gone != null ? "Deleted" : t.State == TskTask.Ready && t.Failed ? "The last run failed" : t.State == TskTask.Queued ? "Waits for its turn" : t.StateName), 13.0, L.Ink, strong: true));
		string next = r.Gone != null ? Small(When(r.Gone.When)) : t.State is TskTask.Ready or TskTask.Queued && t.Next != default ? "next " + Small(When(t.Next)) : "";
		if (next.Length > 0)
		{
			TextBlock n = Text(next, 12.5, L.Ink2);
			n.Margin = new Thickness(10.0, 0.0, 0.0, 0.0);
			line.Children.Add(n);
		}
		p.Children.Add(line);
		if (r.Gone != null)
		{
			FilesButton back = Push(0xE7A7, "Put back", "Make this task again from the copy that was kept", delegate { Restore(new List<Tsk> { r }); }, r.Doing == null);
			p.Children.Add(Keys(back, Push(0xEDE1, "Export", "Write its description to a file (Ctrl+E)", AskExport, t.Xml.Length > 0)));
			_firstKey = back;
		}
		else
		{
			FilesButton run = Push(0xE768, "Run now", "Run it now (Ctrl+Shift+S)", Run, CanRun(r)), stop = Push(0xE71A, "Stop", "Stop it (Ctrl+Shift+X)", Halt, CanHalt(r));
			bool on = t.State != TskTask.Off;
			FilesButton turn = Push(on ? 0xE7E8 : 0xE73E, on ? "Switch off" : "Switch on", (on ? "It is kept, but nothing starts it any more" : "Let it run again when it should") + " (Ctrl+Shift+D)", delegate { Turn(!on); }, r.Doing == null);
			p.Children.Add(Keys(run, stop, turn));
			_firstKey = run.IsEnabled ? run : turn;
			if (_before.TryGetValue(t.Path, out bool was))
			{
				p.Children.Add(Back("Changed here. Before: " + (was ? "on." : "off."), delegate { PutBack(new List<Tsk> { r }); }, "Put it back as it was"));
			}
			if (t.Failed)
			{
				p.Children.Add(Warned(TskWords.Result(t.Result) + ". (Error " + TskWords.Code(t.Result) + ")", SvcArt.Mood.Bad));
			}
			if (r.Care != null)
			{
				p.Children.Add(Warned(r.Care, SvcArt.Mood.Half, 0xEA18));
			}
		}
		if (t.About.Length > 0)
		{
			TextBox about = Plain(t.About, "What it is for", 13.0);
			about.Margin = new Thickness(-2.0, 14.0, 0.0, 0.0);
			p.Children.Add(about);
		}

		p.Children.Add(Head("What starts it"));
		p.Children.Add(t.When.Length == 0 ? Lines(Alone("Nothing by itself: it is started by hand or by a program.", 0xE8B0)) : Folded(t.When.Select(w => (UIElement?)Alone(w, SignOf(w))).ToArray(), 6));
		if (t.Only.Length > 0)
		{
			p.Children.Add(Quiet(string.Join(".  ", t.Only) + "."));
		}

		Does(p, t, 700);

		p.Children.Add(Head("How it runs"));
		p.Children.Add(Lines(
			r.Gone != null ? null : Line("Last run", t.Last == default ? "Never" : When(t.Last)), r.Gone != null || t.Last == default ? null : Line("How it went", TskWords.Result(t.Result) + (t.Result == 0x800710E0u ? ": one of its conditions was not met" : "")), r.Gone != null || t.Next == default || t.State == TskTask.Off ? null : Line("Next run", When(t.Next)), t.Missed > 0 ? Line("Missed", RegText.Many(t.Missed, "run", "runs")) : null,
			t.Account.Length > 0 ? Line("Runs as", TskWords.Cap(TskWords.User(t.Account)) + (t.Highest && !t.Service ? ", with administrator rights" : "")) : null, t.Hidden ? Line("Hidden", "Yes, Windows' own list leaves it out") : null,
			DateTime.TryParse(t.Made, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime made) && made.Year > 2000 ? Line("Made", made.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)) : null));
		if (r.Gone == null)
		{
			p.Children.Add(Keys(Push(0xE838, "Show file", "Show its file in its folder", delegate { ToFile(t.File); }, t.File.Length > 0), Push(0xEDE1, "Export", "Write its description to a file (Ctrl+E)", AskExport, t.Xml.Length > 0), Push(0xE74D, "Delete", "Delete it. A copy is kept (Delete)", Delete, r.Doing == null)));
			RunsPart(p, r);
		}
		Pages(p);
	}

	private void Does(StackPanel p, TskTask t, int most)
	{
		p.Children.Add(Head("What it does"));
		for (int i = 0; i < t.Acts.Length; i++)
		{
			TskAct a = t.Acts[i];
			Border card = Lines(Alone(a.What, 0xE756), a.File.Length > 0 ? Line("File", Soft(a.File)) : null, a.Arguments.Length > 0 ? Line("With", Soft(a.Arguments.Length > most ? a.Arguments.Substring(0, most) + "… (" + a.Arguments.Length.ToString("N0", CultureInfo.InvariantCulture) + " characters in all)" : a.Arguments)) : null, a.Folder.Length > 0 ? Line("Starts in", Soft(a.Folder)) : null);
			card.Margin = new Thickness(0.0, i == 0 ? 0.0 : 8.0, 0.0, 0.0);
			p.Children.Add(card);
		}
	}

	// A task from a file, before it is let in: all it does and with which words, because it may come from anywhere. (A question at the
	// bottom has no room for that: what does not fit there would be agreed to without being seen.)
	private void ComingPage(TskTask t, Action take, bool over)
	{
		StackPanel p = new StackPanel { Width = 520.0, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(Edge, 4.0, Edge, 24.0) };
		p.Children.Add(Para(t.Name, 17.0, L.Ink, strong: true));
		p.Children.Add(Para("It is not among your tasks yet." + (t.Acts.Length > 1 ? " It does " + t.Acts.Length + " things, one after the other." : "") + " Take it in only if you know where the file comes from.", 12.5, L.Ink2, above: 3.0));
		if (t.Highest || t.Service)
		{
			p.Children.Add(Warned("It runs with administrator rights: it may change anything on this PC.", SvcArt.Mood.Half));
		}
		Does(p, t, 4000);
		p.Children.Add(Head("What starts it"));
		p.Children.Add(Lines(t.When.Length == 0 ? new UIElement?[] { Alone("Nothing by itself: it is started by hand or by a program.", 0xE8B0) } : t.When.Select(w => (UIElement?)Alone(w, SignOf(w))).ToArray()));
		if (over)
		{
			p.Children.Add(Quiet("A start whose time is over comes in switched off. Otherwise Windows would make up for it at once."));
		}
		if (t.Account.Length > 0)
		{
			p.Children.Add(Head("How it runs"));
			p.Children.Add(Lines(Line("Runs as", TskWords.Cap(TskWords.User(t.Account))), t.Hidden ? Line("Hidden", "Yes, Windows' own list leaves it out") : null));
		}
		if (t.About.Length > 0 || t.Maker.Length > 0)
		{
			p.Children.Add(Head("What its file says of it"));
			p.Children.Add(Lines(t.Maker.Length > 0 ? Line("Maker", Soft(t.Maker)) : null, t.About.Length > 0 ? Line("Purpose", t.About) : null));
		}
		FilesButton no = Word("Cancel", delegate { Cover("", null); _list.Keys.Focus(); }, name: "Back to the list (Esc)");
		Cover("A task from a file", new ScrollViewer { Template = PcSettingsWindow.HubScrollViewerTemplate, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = p }, "",
			no, Word("Take it in", take, main: true));
		no.Focus();   // (not the other one: a key still held down from choosing the file would agree at once)
	}

	private static int SignOf(string when) => when.Contains(" sign", StringComparison.Ordinal) ? 0xE77B : when.StartsWith("When this PC starts", StringComparison.Ordinal) ? 0xE7E8 : when.StartsWith("When nobody", StringComparison.Ordinal) ? 0xE708 : when.StartsWith("When", StringComparison.Ordinal) ? 0xE945 : 0xE823;

	// A line that stands for itself, with a sign.
	private Grid Alone(string text, int sign)
	{
		Grid g = new Grid { MinHeight = 34.0 };
		g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36.0) });
		g.ColumnDefinitions.Add(new ColumnDefinition());
		g.Children.Add(new Image { Source = SvcArt.Sign(L, sign), Width = 16.0, Height = 16.0, Margin = new Thickness(12.0, 9.0, 0.0, 0.0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
		TextBox t = Plain(text, text);
		Grid.SetColumn(t, 1);
		g.Children.Add(t);
		return g;
	}

	// ----- its last runs, when they are asked for

	internal Func<string, List<SvcFacts.Event>?> QaRuns = path => TskReal.Runs(path);

	private void RunsPart(StackPanel p, Tsk r)
	{
		DockPanel head = new DockPanel { Margin = new Thickness(0.0, 20.0, 0.0, 7.0), MinHeight = 28.0 };
		TextBlock word = Para("Last runs", 13.0, L.Ink, strong: true);
		word.VerticalAlignment = VerticalAlignment.Center;
		FilesButton show = Word(_asksRuns ? "Reading…" : _runs != null || _noLog ? "Read again" : "Show", delegate { ReadRuns(r); }, name: "Read its last runs from the log of Windows");
		show.IsEnabled = !_asksRuns;
		DockPanel.SetDock(show, Dock.Right);
		head.Children.Add(show);
		head.Children.Add(word);
		p.Children.Add(head);
		if (_noLog)
		{
			p.Children.Add(Quiet("Windows does not write down the runs of tasks on this PC. That log is off, as it comes."));
		}
		else if (_runs is { Count: 0 })
		{
			p.Children.Add(Quiet("Windows has nothing about it in its log."));
		}
		else if (_runs != null)
		{
			p.Children.Add(Written(_runs));
		}
	}

	internal void ReadRuns(Tsk r)
	{
		(_asksRuns, _noLog) = (true, false);
		Again();
		Off(() => QaRuns(r.T.Path), all =>
		{
			if (!r.Id.Equals(_shownFor))
			{
				return;
			}
			(_asksRuns, _runs, _noLog) = (false, all, all == null);
			Again();
		});
	}

	private void Again()
	{
		_drawn = null;
		Follow();
	}

	// ----- several at once

	private void Several(List<Tsk> all)
	{
		StackPanel p = _page = new StackPanel();
		bool gone = all.All(r => r.Gone != null);
		int run = all.Count(r => In(r, G.Running)), off = all.Count(r => In(r, G.Off)), failed = all.Count(r => In(r, G.Failed));
		p.Children.Add(Para(all.Count.ToString(CultureInfo.CurrentCulture) + " tasks", 17.0, L.Ink, strong: true));
		p.Children.Add(Para(gone ? "Deleted here. A copy of each is kept." : run + " running, " + off + " off" + (failed > 0 ? ", the last run of " + failed + " failed" : ""), 12.5, L.Ink2, above: 3.0));
		if (gone)
		{
			FilesButton back = Push(0xE7A7, "Put back", "Make them again from the copies that were kept", delegate { Restore(all); }, all.All(r => r.Doing == null));
			p.Children.Add(Keys(back));
			_firstKey = back;
		}
		else
		{
			FilesButton start = Push(0xE768, "Run now", "Run them now (Ctrl+Shift+S)", Run, all.Any(CanRun));
			p.Children.Add(Keys(start, Push(0xE71A, "Stop", "Stop those that run (Ctrl+Shift+X)", Halt, all.Any(CanHalt))));
			p.Children.Add(Keys(Push(0xE73E, "Switch on", "Let them run again when they should", delegate { Turn(true); }, off > 0), Push(0xE7E8, "Switch off", "They are kept, but nothing starts them any more", delegate { Turn(false); }, all.Any(r => r.Gone == null && r.T.State != TskTask.Off)), Push(0xE74D, "Delete", "Delete them. A copy of each is kept (Delete)", Delete, true)));
			_firstKey = start;
			if (all.Any(r => In(r, G.Changed)))
			{
				p.Children.Add(Back(RegText.Many(all.Count(r => In(r, G.Changed)), "was", "were") + " changed here.", delegate { PutBack(all); }, "Put back those that were changed here"));
			}
			if (all.Any(r => r.Care != null))
			{
				p.Children.Add(Warned("Windows or this launcher needs " + Names(all.Where(r => r.Care != null).Select(r => r.T.Name).ToList(), 4) + ".", SvcArt.Mood.Half, 0xEA18));
			}
		}
		p.Children.Add(Head("The chosen ones"));
		p.Children.Add(Folded(all.Select(r => (UIElement?)new SvcLink(L, SvcArt.State(L, r.Mood, r.Care != null), r.T.Name, r.State, r.T.Path + "\nShow only this one", delegate { _list.Select(r.Id, show: true); }, far: true)).ToArray(), 12));
		Pages(p);
	}

	// ----- a new one

	private TskNew _new = new TskNew();

	private TextBlock? _newSays;

	private FilesButton? _newMake;

	internal TskNew QaNew => _new;

	internal void NewOne(TskNew? with = null)
	{
		_new = with ?? new TskNew();
		_new.For = Person;
		NewPage();
	}

	private void NewPage()
	{
		StackPanel p = new StackPanel { Width = 520.0, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(Edge, 4.0, Edge, 24.0) };
		(Border nameField, TextBox name) = Area("Name", _new.Name);
		name.TextChanged += delegate { _new.Name = name.Text; NewCheck(); };
		p.Children.Add(Head("What it is called"));
		p.Children.Add(nameField);

		p.Children.Add(Head("What it runs"));
		(Border fileField, TextBox file) = Area("Program", _new.File);
		DockPanel row = new DockPanel();
		FilesButton pick = Word("Choose…", delegate
		{
			Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { Title = "The program to run", Filter = "Programs (*.exe;*.cmd;*.bat)|*.exe;*.cmd;*.bat|All files (*.*)|*.*", CheckFileExists = true };
			if (d.ShowDialog(this) == true)
			{
				file.Text = d.FileName;
				if (name.Text.Length == 0)
				{
					name.Text = Path.GetFileNameWithoutExtension(d.FileName);
				}
			}
		}, name: "Choose the program");
		DockPanel.SetDock(pick, Dock.Right);
		row.Children.Add(pick);
		row.Children.Add(fileField);
		file.TextChanged += delegate { _new.File = file.Text; NewCheck(); };
		p.Children.Add(row);
		TextBlock with = Para("With these words behind it, if it needs any", 12.5, L.Ink2, above: 10.0);
		with.Margin = new Thickness(1.0, 10.0, 0.0, 5.0);
		p.Children.Add(with);
		(Border argField, TextBox args) = Area("Arguments", _new.Arguments);
		args.TextChanged += delegate { _new.Arguments = args.Text; };
		p.Children.Add(argField);

		p.Children.Add(Head("When"));
		(Border dayField, TextBox day) = Area("Day, as 2027-01-31", _new.At.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
		(Border timeField, TextBox time) = Area("Time, as 09:00", _new.At.ToString("HH:mm", CultureInfo.InvariantCulture));
		// (what the fields say means another moment for "Every day" than for "Once", so it is worked out again when the choice changes)
		void Moment()
		{
			bool dated = DateTime.TryParseExact(day.Text.Trim(), new[] { "yyyy-MM-dd", "yyyy-M-d" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime d);
			_newTime = TimeSpan.TryParseExact(time.Text.Trim(), new[] { "h\\:mm", "hh\\:mm" }, CultureInfo.InvariantCulture, out TimeSpan c) && (dated || _new.When != TskNew.Once);
			if (_newTime)
			{
				_new.At = _new.When == TskNew.Once ? d + c : TskNew.Coming(c);
			}
			NewCheck();
		}
		StackPanel ticks = new StackPanel { Margin = new Thickness(12.0, 5.0, 8.0, 5.0) };
		List<RegTick> all = new List<RegTick>();
		for (int i = 0; i < TskNew.Words.Length; i++)
		{
			int mine = i;
			RegTick t = new RegTick(L, TskNew.Words[i], _new.When == i, round: true);
			t.Checked += delegate
			{
				_new.When = mine;
				foreach (RegTick o in all.Where(o => o != t))
				{
					o.IsChecked = false;
				}
				Moment();
			};
			all.Add(t);
			ticks.Children.Add(t);
		}
		p.Children.Add(Lines(ticks));
		(dayField.Width, timeField.Width, timeField.Margin) = (110.0, 70.0, new Thickness(8.0, 0.0, 0.0, 0.0));
		TextBlock at = Text("At", 13.0, L.Ink2);
		at.Margin = new Thickness(1.0, 0.0, 10.0, 0.0);
		_newAt = Row(at, dayField, timeField);
		_newAt.Margin = new Thickness(0.0, 10.0, 0.0, 0.0);
		_newDay = dayField;
		day.TextChanged += delegate { Moment(); };
		time.TextChanged += delegate { Moment(); };
		p.Children.Add(_newAt);
		RegTick high = new RegTick(L, "With administrator rights, without being asked each time", _new.Highest) { Margin = new Thickness(1.0, 12.0, 0.0, 0.0) };
		high.Checked += delegate { _new.Highest = true; NewCheck(); };
		high.Unchecked += delegate { _new.Highest = false; NewCheck(); };
		p.Children.Add(high);
		_newSays = Para("", 12.5, L.Ink2, above: 14.0);
		p.Children.Add(_newSays);
		p.Children.Add(Quiet("Anything finer, such as several times or conditions, is made in Windows' own list. Its tasks are shown and kept here like all others."));
		ScrollViewer page = new ScrollViewer { Template = PcSettingsWindow.HubScrollViewerTemplate, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = p };
		_newMake = Word("Make it", Make, main: true, name: "Make this task (Enter)");
		page.PreviewKeyDown += delegate(object _, KeyEventArgs e)
		{
			if (e.Key == Key.Enter && e.OriginalSource is TextBox && _newMake.IsEnabled)
			{
				e.Handled = true;
				Make();
			}
		};
		_newTime = true;
		Cover("A new task", page, "", Word("Cancel", delegate { Cover("", null); _list.Keys.Focus(); }, name: "Back to the list (Esc)"), _newMake);
		NewCheck();
		name.Focus();
	}

	private StackPanel? _newAt;

	private Border? _newDay;

	private bool _newTime = true;

	private void NewCheck()
	{
		if (_newMake == null || _newSays == null || _newAt == null || _newDay == null)
		{
			return;
		}
		bool timed = _new.When is TskNew.Daily or TskNew.Once;
		_newAt.Visibility = timed ? Visibility.Visible : Visibility.Collapsed;
		_newDay.Visibility = _new.When == TskNew.Once ? Visibility.Visible : Visibility.Collapsed;
		string? wrong = _new.Wrong ?? (timed && !_newTime ? _new.When == TskNew.Once ? "Write the day as 2027-01-31 and the time as 09:00." : "Write the time as 09:00." : null);
		_newMake.IsEnabled = wrong == null;
		_newSays.Text = wrong ?? _new.Runs(Me);
		_newSays.Visibility = _newSays.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
	}
}
