#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;

namespace Win81Layer;

// The orders, the questions before them, and the way back.
internal sealed partial class TskWindow
{
	private static bool CanRun(Tsk r) => r.Doing == null && r.Gone == null && r.T.State is TskTask.Ready or TskTask.Queued;

	private static bool CanHalt(Tsk r) => r.Doing == null && r.Gone == null && r.T.State is TskTask.Running or TskTask.Queued;

	private static string NameOf(List<Tsk> all) => all.Count == 1 ? "\"" + all[0].T.Name + "\"" : RegText.Many(all.Count, "task", "tasks");

	private int _giving;

	protected override bool MayClose()
	{
		if (_giving > 0 && ToolRun.On)
		{
			Say("One moment: an order is still on its way.");
			return false;
		}
		return true;
	}

	// One order for some of them, away from the window, and how they are afterwards.
	private void Give(List<Tsk> all, string doing, Func<Tsk, string?> act, Func<int, string> done, string notDone, bool whole = false)
	{
		foreach (Tsk r in all)
		{
			r.Doing = doing;
		}
		_giving++;
		_orders++;
		_list.Refresh();
		Follow();
		Off(() =>
		{
			List<(Tsk R, string? Wrong)> did = all.Select(r => (r, act(r))).ToList();
			return (did, now: whole ? new List<TskTask>() : all.Select(r => _host.One(r.T.Path)).Where(t => t != null).Select(t => t!).ToList());
		}, x =>
		{
			_giving--;
			_orders++;
			foreach (Tsk r in _all)
			{
				if (all.Any(a => a.Id.Equals(r.Id)))
				{
					r.Doing = null;
				}
			}
			void Tell()
			{
				List<(Tsk R, string? Wrong)> bad = x.did.Where(d => d.Wrong != null).ToList();
				if (bad.Count > 0)
				{
					Say("\"" + bad[0].R.T.Name + "\" was not " + notDone + ": " + bad[0].Wrong!.TrimEnd('.') + "." + (bad.Count > 1 ? " The same or something else went wrong with " + RegText.Many(bad.Count - 1, "other", "others") + "." : ""), 9.0);
				}
				else
				{
					Say(done(all.Count), 4.0);
				}
			}
			_before = TskBook.Before();
			if (whole)
			{
				Look(Tell);
				return;
			}
			Fresh(x.now);
			Tell();
		});
	}

	internal void Run()
	{
		List<Tsk> picked = Picked(), all = picked.Where(CanRun).ToList();
		if (all.Count == 0)
		{
			if (picked.Count > 0)
			{
				Say(picked.All(r => r.T.State == TskTask.Running) ? "It runs already." : picked.Any(r => r.T.State == TskTask.Off) ? "It is off. Switch it on first." : "That cannot be run.");
			}
			return;
		}
		string name = NameOf(all);
		Give(all, "Starting…", r => _host.Run(r.T.Path), n => name + (n == 1 ? " is started." : " are started."), "started");
	}

	internal void Halt()
	{
		List<Tsk> all = Picked().Where(CanHalt).ToList();
		if (all.Count == 0)
		{
			Say("None of them runs.");
			return;
		}
		string name = NameOf(all);
		void Now() => Give(all, "Stopping…", r => _host.Stop(r.T.Path), n => name + (n == 1 ? " is stopped." : " are stopped."), "stopped");
		if (Need(all) is string why)
		{
			Ask(why + " Stop " + (all.Count == 1 ? "it" : "them") + " in the middle of " + (all.Count == 1 ? "its" : "their") + " work?", ("Stop", Now));
			return;
		}
		Now();
	}

	// Why it is asked first. Null: nothing speaks against it.
	private static string? Need(List<Tsk> all)
	{
		List<Tsk> care = all.Where(r => r.Care != null).ToList();
		return care.Count == 1 && all.Count == 1 ? "\"" + care[0].T.Name + "\": " + care[0].Care : care.Count > 0 ? "Windows or this launcher needs " + Names(care.Select(r => "\"" + r.T.Name + "\"").ToList(), 4) + "."
			: all.Any(r => r.T.OfWindows) ? (all.Count == 1 ? "\"" + all[0].T.Name + "\" is" : "Some of these " + all.Count + " are") + " part of Windows. Something you use may need " + (all.Count == 1 ? "it" : "them") + "." : null;
	}

	internal void Turn(bool on)
	{
		List<Tsk> picked = Picked().Where(r => r.Gone == null && r.Doing == null).ToList(), all = picked.Where(r => r.T.State != TskTask.Off != on).ToList();
		if (all.Count == 0)
		{
			if (picked.Count > 0)
			{
				Say((picked.Count == 1 ? "It is " : "They are ") + (on ? "on" : "off") + " already.");
			}
			return;
		}
		if (!on && Need(all) is string why)
		{
			Ask(why + " What is changed here can be put back here. Switch " + (all.Count == 1 ? "it" : "them") + " off?", ("Switch off", delegate { Turned(all, on); }));
			return;
		}
		Turned(all, on);
	}

	private void Turned(List<Tsk> all, bool on)
	{
		string name = NameOf(all);
		Give(all, on ? "Switching on…" : "Switching off…", r => TskBook.Set(_host, r.T, on), n => name + (n == 1 ? " is " : " are ") + (on ? "on." : "off: nothing starts " + (n == 1 ? "it" : "them") + " any more."), "switched " + (on ? "on" : "off"));
	}

	internal void PutBack(List<Tsk> all)
	{
		List<Tsk> mine = all.Where(r => In(r, G.Changed) && r.Doing == null).ToList();
		if (mine.Count > 0)
		{
			Dictionary<string, bool> to = new Dictionary<string, bool>(_before, StringComparer.OrdinalIgnoreCase);
			Give(mine, "Putting back…", r => TskBook.Set(_host, r.T, to[r.T.Path]), n => RegText.Many(n, "is", "are") + " as " + (n == 1 ? "it was" : "they were") + " before.", "put back");
		}
	}

	private void PutAllBack()
	{
		List<Tsk> all = _all.Where(r => In(r, G.Changed)).ToList();
		if (all.Count > 0)
		{
			Ask("Put back " + Names(all.Select(r => "\"" + r.T.Name + "\"").ToList(), 5) + ", as " + (all.Count == 1 ? "it was" : "they were") + " before the first change here?", ("Put back", delegate { PutBack(all); }));
		}
	}

	internal void Delete()
	{
		List<Tsk> all = Picked().Where(r => r.Gone == null && r.Doing == null).ToList();
		if (all.Count == 0)
		{
			return;
		}
		if (all.FirstOrDefault(r => r.T.State == TskTask.Running) is Tsk runs)
		{
			Say("\"" + runs.T.Name + "\" runs just now. Stop it first.");
			return;
		}
		string name = all.Count <= 4 ? Names(all.Select(r => "\"" + r.T.Name + "\"").ToList()) : NameOf(all);
		Ask((Need(all) is string why ? why + " " : "") + "Delete " + name + "? A copy is kept under \"Deleted here\" and " + (all.Count == 1 ? "it" : "they") + " can be put back from there." + (all.Any(r => r.T.Password) ? " One that runs with a password needs that password again then, in Windows' own list." : ""), ("Delete", delegate
		{
			string told = NameOf(all);
			Give(all, "Deleting…", r => TskBook.Delete(_host, r.T), n => told + (n == 1 ? " is" : " are") + " deleted. \"Deleted here\" has the " + (n == 1 ? "copy." : "copies."), "deleted", whole: true);
		}));
	}

	internal void Restore(List<Tsk> all)
	{
		List<Tsk> mine = all.Where(r => r.Gone != null && r.Doing == null).ToList();
		if (mine.Count > 0)
		{
			string name = NameOf(mine);
			int other = 0, over = 0;   // those that did not get their own rights again; that had a last time, and it was
			Give(mine, "Putting back…", r =>
			{
				string? wrong = TskBook.PutBack(_host, r.Gone!, out bool plain, out bool late);
				(other, over) = (other + (plain ? 1 : 0), over + (wrong == null && late ? 1 : 0));
				return wrong;
			}, n => name + (n == 1 ? " is there again" : " are there again") + (other == 0 ? "." : ", but " + (other == n ? "" : other + " of them ") + "with the rights Windows gives by itself.") + (over == 0 ? "" : " " + (over == n ? Late : over + " of them had a start whose time is over. That one is off now.")), "put back", whole: true);
		}
	}

	private const string Late = "A start of it whose time is over is off now.";

	private static string Me => Environment.UserDomainName + "\\" + Environment.UserName;

	internal static System.Security.Principal.SecurityIdentifier? QaFor;

	// Who sits at the screen, when that is not the account of this window.
	private static string? Person => (QaFor ?? ToolRun.For) is { } who ? ToolRun.NameOf(who) : null;

	internal void Make()
	{
		TskNew n = _new;
		if (n.Wrong != null)
		{
			NewCheck();   // (the time may have passed since the last letter: then that is said)
			return;
		}
		string path = "\\" + n.Name.Trim(), xml = n.Xml(Me);
		if (_all.Any(r => r.Gone == null && r.T.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
		{
			Say("There is a task called \"" + n.Name.Trim() + "\" already.");
			return;
		}
		Registered(path, xml, n.Logon, "made");
	}

	private void Registered(string path, string xml, int logon, string did, string more = "")
	{
		_giving++;
		_orders++;
		Off(() => _host.Register(path, xml, logon), wrong =>
		{
			_giving--;
			_orders++;
			string name = path.Substring(path.LastIndexOf('\\') + 1);
			if (wrong != null)
			{
				Say("\"" + name + "\" was not " + did + ": " + wrong.TrimEnd('.') + ".", 9.0);
				return;
			}
			Cover("", null);
			Look(delegate
			{
				Reveal(path);
				Say("\"" + name + "\" is " + did + "." + more, more.Length > 0 ? 8.0 : 4.0);
			});
		});
	}

	// ----- as a file, and from one

	private void AskExport()
	{
		if (Picked() is not [Tsk r] || r.T.Xml.Length == 0)
		{
			Say("Choose one task to export it.");
			return;
		}
		Microsoft.Win32.SaveFileDialog f = new Microsoft.Win32.SaveFileDialog { Title = "Export " + r.T.Name, FileName = string.Concat(r.T.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".xml", Filter = "Description of a task (*.xml)|*.xml", AddExtension = true };
		if (f.ShowDialog(this) == true)
		{
			Export(r, f.FileName);
		}
	}

	internal void Export(Tsk r, string file) => Off(() =>
	{
		try { File.WriteAllText(file, r.T.Xml, Encoding.Unicode); return ""; }
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
	}, wrong => Say(wrong.Length > 0 ? "Nothing was written: " + wrong : Path.GetFileName(file) + " is written. Windows and other PCs can take it in."));

	private void AskImport()
	{
		Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { Title = "A task that was exported", Filter = "Descriptions of tasks (*.xml)|*.xml", CheckFileExists = true };
		if (d.ShowDialog(this) == true)
		{
			Import(d.FileName);
		}
	}

	// A file says what it wants to do before it is let in: it may come from anywhere.
	internal void Import(string file) => Off(() =>
	{
		try
		{
			TskTask t = new TskTask { Name = Path.GetFileNameWithoutExtension(file), Xml = TskAhead.Of(TskWords.Told(File.ReadAllBytes(file)), DateTime.Now, out bool over) };
			TskWords.Fill(t);
			TskWords.Ask(t, TskWords.Number);
			return (t, wrong: "", over);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return (new TskTask(), ex.Message, false);
		}
	}, x =>
	{
		TskTask t = x.Item1;
		if (x.Item2.Length > 0 || t.Acts.Length == 0)
		{
			Say(x.Item2.Length > 0 ? "It cannot be read: " + x.Item2 : "This is not the description of a task.", 6.0);
			return;
		}
		string path = "\\" + t.Name;
		if (_all.Any(r => r.Gone == null && r.T.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
		{
			Say("There is a task called \"" + t.Name + "\" already.");
			return;
		}
		ComingPage(t, delegate
		{
			string xml = TskAhead.Of(t.Xml, DateTime.Now, out bool over);   // (the page may have been open for a while)
			Registered(path, xml, t.LogonKind, "taken in", over ? " " + Late : "");
		}, x.Item3);
	});

	// ----- elsewhere

	internal string QaWent = "";

	private void Go(string where, Action act)
	{
		QaWent = where;
		if (!AppsKept.Qa)
		{
			act();
		}
	}

	private void ToFile(string file)
	{
		if (file.Length > 0)
		{
			Go("file " + file, delegate { ShellLaunch.Run(delegate { FileShell.RevealInExplorer(file); }); });
		}
	}

	// ----- what the tests see and press

	internal List<string> QaNames => _rows.Rows.Select(r => r.T.Path).ToList();

	internal Dictionary<string, int> QaParts => _parts.Rows.ToDictionary(p => p.Word, p => p.Count);

	internal List<string> QaFolders => Enumerable.Range(0, _folders.Count).Select(i => new string(' ', _folders.Depth(i)) + _folders.Text(i, 0) + " " + _folders.Text(i, (int)C.Count)).ToList();

	internal void QaFind(string words) => _find.Text = words;

	internal List<string> QaPage => SvcWindow.QaTexts(Details);

	// A field, a choice or a key of the page that lies over the list.
	internal T QaPart<T>(string name) where T : FrameworkElement
	{
		static IEnumerable<DependencyObject> Below(DependencyObject o) => LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>().SelectMany(c => Below(c).Prepend(c));
		return Below(Host.Children[3]).OfType<T>().First(e => System.Windows.Automation.AutomationProperties.GetName(e) == name);
	}

	internal List<string> QaCover => Host.Children.Count > 3 ? SvcWindow.QaTexts(Host.Children[3]) : new List<string>();

	internal string? QaShown => _page != null ? _shownFor as string : null;

	internal Tsk QaOf(string path) => _all.First(r => r.T.Path == path);

	internal void QaPick(params string[] paths)
	{
		_list.Select(QaOf(paths[0]).Id, show: false, tell: false);
		foreach (string n in paths.Skip(1))
		{
			_list.Take(_rows.IndexOf(QaOf(n).Id), System.Windows.Input.ModifierKeys.Control);
		}
		Choose();
		Tell();
	}

	internal void QaScroll(double to) => Scrolled = to;
}
