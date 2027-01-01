#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Win81Layer;

// The orders, the questions before them, what is put back, and the list as a file and against an earlier one.
internal sealed partial class SvcWindow
{
	private static bool CanStart(Svc r) => r.Doing == null && r.S.State == SvcFacts.Stopped;

	private static bool CanStop(Svc r) => r.Doing == null && r.S.State is SvcFacts.Running or SvcFacts.Paused && (r.S.Accepts & SvcFacts.TakesStop) != 0;

	private static bool CanPause(Svc r) => r.Doing == null && r.S.State == SvcFacts.Running && (r.S.Accepts & SvcFacts.TakesPause) != 0;

	private static string WordOf(SvcOrder o) => o switch { SvcOrder.Start => "Start", SvcOrder.Stop => "Stop", SvcOrder.Restart => "Restart", SvcOrder.Pause => "Pause", _ => "Go on" };

	private int _giving;

	protected override bool MayClose()
	{
		if (_giving > 0 && ToolRun.On)
		{
			Say("One moment: an order is still on its way.");   // (this process ends with its window, and half of a restart is a stop)
			return false;
		}
		return true;
	}

	// which: those of the page whose key was pressed. They may have left the list by now, a stopped one that of the running ones.
	internal void Orders(SvcOrder order, List<Svc>? which = null)
	{
		List<Svc> picked = which ?? Picked();
		if (picked.Count == 0 && _shownFor != null && _all[_drivers ? 1 : 0].TryGetValue(_shownFor, out Svc? shown))
		{
			picked.Add(shown);
		}
		List<Svc> all = picked.Where(order switch { SvcOrder.Start => CanStart, SvcOrder.GoOn => r => r.Doing == null && r.S.State == SvcFacts.Paused, SvcOrder.Pause => CanPause, _ => CanStop }).ToList();
		if (all.Count == 0)
		{
			if (picked.Count > 0)
			{
				bool single = picked.Count == 1;
				string one = single ? "\"" + picked[0].S.Title + "\"" : "None of them";
				Say(picked.Any(r => r.Doing != null) ? "An order is still on its way." : order == SvcOrder.Start ? single ? one + " runs already." : "All of them run already." : picked.All(r => r.S.State == SvcFacts.Stopped) ? single ? one + " does not run." : "None of them runs." : single ? one + " does not take this order." : "None of them takes this order.");
			}
			return;
		}
		string name = all.Count == 1 ? "\"" + all[0].S.Title + "\"" : RegText.Many(all.Count, _drivers ? "driver" : "service", _drivers ? "drivers" : "services");
		if (order == SvcOrder.Start)
		{
			List<Svc> off = all.Where(r => r.S.Shut).ToList(), may = off.Where(r => SvcCare.Left(r.S) == null).ToList();
			if (may.Count > 0)
			{
				Ask((may.Count == 1 ? "\"" + may[0].S.Title + "\" is off and" : RegText.Many(may.Count, "of them is", "of them are") + " off and") + " cannot be started like that. Let " + (may.Count == 1 ? "it" : "them") + " be started by hand from now on?", (may.Count == 1 ? "By hand, and start it" : "By hand, and start them", delegate { Off(() => may.Select(r => _host.SetStart(r.S, ServiceTable.Starts.ByHand)).FirstOrDefault(w => w != null), wrong => { if (wrong != null) { Say(Sentence(wrong)); } else { Give(all, order); } }); }));
				return;
			}
			Give(all, order);
			return;
		}
		if (order == SvcOrder.GoOn)
		{
			Give(all, order);
			return;
		}
		if (order == SvcOrder.Restart)
		{
			// one that is off would only stop
			List<Svc> off = all.Where(r => r.S.Shut).ToList();
			if (off.Find(r => SvcCare.Left(r.S) != null) is Svc never)
			{
				Say("\"" + never.S.Title + "\" is off and would not start again, so nothing was done.", 7.0);
				return;
			}
			if (off.Count > 0)
			{
				Ask((off.Count == 1 ? "\"" + off[0].S.Title + "\" is" : Names(off.Select(r => "\"" + r.S.Title + "\"").ToList(), 4) + " are") + " off and would not start again. Let " + (off.Count == 1 ? "it" : "them") + " be started by hand from now on?", ("By hand, and restart", delegate { SetStarts(off.Select(r => (r, ServiceTable.Starts.ByHand)).ToList(), 0, wrong => { if (wrong != null) { Say(wrong, 9.0); } else { Orders(order, all); } }); }));
				return;
			}
		}
		// what hangs on them is asked for now, not when they were chosen
		Off(() => order == SvcOrder.Pause ? new List<(string Name, string Title)>() : all.SelectMany(r => _host.More(r.S).NeededBy).Where(n => n.State != SvcFacts.Stopped && !all.Any(r => r.S.Name == n.Name)).Select(n => (n.Name, n.Title)).Distinct().ToList(), hang =>
		{
			List<string> others = hang.Select(n => n.Title).ToList(), lost = order != SvcOrder.Restart ? new List<string>() : hang.Where(n => _all[0].TryGetValue(n.Name, out Svc? r) && r.S.Shut).Select(n => n.Title).ToList();
			List<string> say = new List<string>();
			List<Svc> care = all.Where(r => r.Needed).ToList();
			string them = all.Count == 1 ? "it" : "them";
			if (care.Count == 1 && all.Count == 1)
			{
				say.Add(name + ": " + SvcCare.Of(care[0].S));
			}
			else if (care.Count > 0)
			{
				say.Add(Cares(care, Quoted));
			}
			else if (all.Any(r => r.S.OfWindows))
			{
				say.Add((all.Count == 1 ? name + " is" : "Some of these " + all.Count + " are") + " part of Windows. Something you use may need " + them + ".");
			}
			if (others.Count > 0)
			{
				say.Add(Names(others) + (others.Count == 1 ? " needs " : " need ") + (say.Count > 0 ? them : name) + " and " + (order == SvcOrder.Restart ? (others.Count == 1 ? "is" : "are") + " stopped and started again with " + them : (others.Count == 1 ? "is" : "are") + " stopped too") + ".");
			}
			if (lost.Count > 0)
			{
				say.Add(Names(lost) + (lost.Count == 1 ? " is" : " are") + " off and would not start again afterwards.");
			}
			if (say.Count == 0)
			{
				Give(all, order);
				return;
			}
			Ask(string.Join(" ", say) + " " + WordOf(order) + " " + (all.Count == 1 ? "it" : "them") + "?", (WordOf(order), delegate { Give(all, order); }));
		});
	}

	private static string Quoted(Svc r) => "\"" + r.S.Title + "\"";

	// What is said of several at once: those Windows needs, and those a keyboard may hang on.
	private static string Cares(IEnumerable<Svc> care, Func<Svc, string> name)
	{
		List<string> needs = care.Where(r => !ServiceTable.Wireless(r.S)).Select(name).ToList(), air = care.Where(r => ServiceTable.Wireless(r.S)).Select(name).ToList();
		return (needs.Count > 0 ? "Windows needs " + Names(needs, 4) + "." : "") + (needs.Count > 0 && air.Count > 0 ? " " : "") + (air.Count > 0 ? SvcCare.Keyboard(Names(air, 4)) : "");
	}

	private void Give(List<Svc> all, SvcOrder order)
	{
		foreach (Svc r in all)
		{
			r.Doing = order switch { SvcOrder.Start => "Starting…", SvcOrder.Stop => "Stopping…", SvcOrder.Restart => "Restarting…", SvcOrder.Pause => "Pausing…", _ => "Going on…" };
		}
		_giving++;
		_list.Refresh();
		Follow();
		// (one after the other: some of them wait for each other)
		Off(() => all.Select(r => (R: r, Wrong: SvcOrders.Do(_host, r.S, order))).ToList(), done =>
		{
			_giving--;
			foreach (Svc r in all)
			{
				r.Doing = null;
			}
			Look(anew: false, then: delegate
			{
				_list.Refresh();
				Follow();
				List<(Svc R, string? Wrong)> bad = done.Where(d => d.Wrong != null).ToList();
				string did = order switch { SvcOrder.Start => "started", SvcOrder.Stop => "stopped", SvcOrder.Restart => "started again", SvcOrder.Pause => "paused", _ => "running again" };
				if (bad.Count > 0)
				{
					Say("\"" + bad[0].R.S.Title + "\" was not " + did + ": " + bad[0].Wrong + "." + (bad.Count > 1 ? " The same or something else went wrong with " + RegText.Many(bad.Count - 1, "other", "others") + "." : ""), 9.0);
				}
				else
				{
					Say(done.Count == 1 ? "\"" + done[0].R.S.Title + "\" is " + did + "." : done.Count + " are " + did + ".", 2.5);
				}
			});
		});
	}

	// ----- how they start

	internal void Starts(List<Svc> picked, ServiceTable.Starts to)
	{
		string word = ServiceTable.StartWords[(int)to];
		List<Svc> may = picked.Where(r => SvcCare.Left(r.S) == null).ToList(), all = may.Where(r => r.S.Start != word).ToList();
		int left = picked.Count - may.Count;
		if (all.Count == 0)
		{
			Forgotten();   // (the tick goes back to where it was)
			if (left > 0)
			{
				Say(picked.Count == 1 ? SvcCare.Left(picked[0].S)! : "How these start is left alone: Windows or the protection of this PC needs them.", 7.0);
			}
			return;
		}
		bool back = all.All(r => _before.TryGetValue(r.S.Book, out ServiceTable.Starts was) && was == to), less = to is ServiceTable.Starts.Off or ServiceTable.Starts.ByHand;
		List<Svc> care = all.Where(r => r.Needed).ToList(), windows = all.Where(r => r.S.OfWindows).ToList();
		if (!back && less && (care.Count > 0 || windows.Count > 0 && (to == ServiceTable.Starts.Off || windows.Any(r => r.Automatic && !r.Called))))
		{
			string what = care.Count == 1 && all.Count == 1 ? "\"" + care[0].S.Title + "\": " + SvcCare.Of(care[0].S) : care.Count > 0 ? Cares(care, Quoted) : all.Count == 1 ? "\"" + all[0].S.Title + "\" is part of Windows. Something you use may need it." : "Some of these " + all.Count + " are part of Windows. Something you use may need them.";
			Forgotten();
			Ask(what + " What is changed here can be put back here. " + (to == ServiceTable.Starts.Off ? "Switch " + (all.Count == 1 ? "it" : "them") + " off?" : "Start " + (all.Count == 1 ? "it" : "them") + " only by hand?"), (to == ServiceTable.Starts.Off ? "Switch off" : "By hand", delegate { SetStarts(all.Select(r => (r, to)).ToList(), left); }));
			return;
		}
		SetStarts(all.Select(r => (r, to)).ToList(), left);
	}

	private void SetStarts(List<(Svc R, ServiceTable.Starts To)> all, int left, Action<string?>? then = null) => Off(() => all.Select(a => (a.R, a.To, Wrong: _host.SetStart(a.R.S, a.To))).ToList(), done => Look(anew: true, then: delegate
	{
		Forgotten();
		(Svc R, ServiceTable.Starts To, string? Wrong) bad = done.FirstOrDefault(d => d.Wrong != null);
		string? wrong = bad.Wrong != null ? "How \"" + bad.R.S.Title + "\" starts was not changed: " + bad.Wrong.TrimEnd('.') + "." : null;
		if (then != null)
		{
			then(wrong);
			return;
		}
		if (wrong != null)
		{
			Say(wrong, 9.0);
			return;
		}
		bool runs = done.Count == 1 && done[0].To == ServiceTable.Starts.Off && done[0].R.S.State == SvcFacts.Running;
		Say((done.Count == 1 ? "\"" + done[0].R.S.Title + "\"" : done.Count + " of them") + (done[0].To == ServiceTable.Starts.Off ? done.Count == 1 ? " is off" : " are off" : (done.Count == 1 ? " starts" : " start") + " " + WordOf(ServiceTable.StartWords[(int)done[0].To]).ToLowerInvariant().Replace("automatic", "automatically")) + "." + (runs ? done[0].R.S.Template.Length > 0 ? " It runs until the next sign-in." : " It runs until it is stopped or this PC starts again." : "") + (left > 0 ? " " + RegText.Many(left, "was", "were") + " left alone: Windows needs " + (left == 1 ? "it." : "them.") : ""), 4.0);
	}));

	// ----- what is done when one fails

	internal void Fails(Svc r, SvcRecovery to) => Off(() => SvcBook.Set(_host, r.S.Name, to), wrong => Look(anew: true, then: delegate
	{
		Forgotten();
		if (wrong != null)
		{
			Say("Nothing was changed: " + wrong + ".", 9.0);
		}
	}));

	private void AskProgram(Svc r, SvcRecovery now, int i)
	{
		Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { Title = "The program to run when " + r.S.Title + " fails", Filter = "Programs (*.exe;*.cmd;*.bat)|*.exe;*.cmd;*.bat|All files (*.*)|*.*", CheckFileExists = true };
		if (d.ShowDialog(this) == true)
		{
			SvcRecovery to = now.With(i, SvcRecovery.Program);
			to.Command = d.FileName.Contains(' ') ? "\"" + d.FileName + "\"" : d.FileName;
			Fails(r, to);
		}
	}

	// ----- put back

	internal void PutBack(List<Svc> all)
	{
		List<(Svc R, ServiceTable.Starts To)> starts = all.Where(r => _before.ContainsKey(r.S.Book)).Select(r => (r, _before[r.S.Book])).ToList();
		List<(Svc R, SvcRecovery To)> fails = all.Where(r => _beforeFail.ContainsKey(r.S.Name)).Select(r => (r, _beforeFail[r.S.Name])).ToList();
		// (the one half also when the other did not go)
		void Rest(string? first = null) => Off(() => fails.Select(f => SvcBook.Set(_host, f.R.S.Name, f.To)).FirstOrDefault(w => w != null), wrong => Look(anew: true, then: delegate
		{
			Forgotten();
			int n = starts.Select(s => s.R).Concat(fails.Select(f => f.R)).Distinct().Count();
			wrong = first ?? (wrong != null ? "Not everything was put back: " + wrong + "." : null);
			Say(wrong ?? RegText.Many(n, "is", "are") + " as " + (n == 1 ? "it was" : "they were") + " before.", wrong != null ? 9.0 : 3.0);
		}));
		if (starts.Count > 0)
		{
			SetStarts(starts, 0, Rest);
		}
		else if (fails.Count > 0)
		{
			Rest();
		}
	}

	private void PutAllBack()
	{
		List<Svc> all = Mine.Where(r => In(r, G.Changed)).ToList();
		if (all.Count > 0)
		{
			Ask("Put back " + Names(all.Select(r => "\"" + r.S.Title + "\"").ToList(), 5) + ", as " + (all.Count == 1 ? "it was" : "they were") + " before the first change here?", ("Put back", delegate { PutBack(all); }));
		}
	}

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

	private void ToProcess(Svc r) => Go("process " + r.S.Pid, delegate
	{
		uint pid = r.S.Pid;
		ActivityWindow.Show("Processes");
		Application.Current.Windows.OfType<ActivityWindow>().FirstOrDefault(w => w.IsVisible)?.ShowProcess(pid);
	});

	private void ToFile(string file)
	{
		if (file.Length > 0)
		{
			Go("file " + file, delegate { ShellLaunch.Run(delegate { FileShell.RevealInExplorer(file); }); });
		}
	}

	private void ToKey(Svc r)
	{
		string key = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\" + r.S.Name;
		Go("key " + key, delegate { RegWindow.Open(key); });
	}

	// ----- the list as a file

	private void AskExport()
	{
		if (!_have[_drivers ? 1 : 0])
		{
			return;
		}
		Microsoft.Win32.SaveFileDialog f = new Microsoft.Win32.SaveFileDialog { Title = "Export the list", FileName = (_drivers ? "Drivers " : "Services ") + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".csv", Filter = "Table, can be compared later (*.csv)|*.csv|Text to read (*.txt)|*.txt", AddExtension = true };
		if (f.ShowDialog(this) == true)
		{
			Export(f.FileName);
		}
	}

	// All of them, whatever the list shows just now: it is meant to be compared.
	internal void Export(string file)
	{
		List<SvcLists.Entry> all = SvcLists.Of(Mine.Select(r => r.S));
		Off(() => { try { SvcLists.Save(file, all); return ""; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; } }, wrong => Say(wrong.Length > 0 ? "Nothing was written: " + wrong : Path.GetFileName(file) + " is written, with " + RegText.Many(all.Count, _drivers ? "driver" : "service", _drivers ? "drivers" : "services") + "."));
	}

	private ContextMenu CompareMenu()
	{
		List<(DateTime When, string File)> kept = SvcLists.Remembered(_drivers);
		List<object> rows = new List<object> { TaskbarContextMenu.Leaf("Remember how all is now", 0xE74E, Remember), TaskbarContextMenu.Sep() };
		foreach ((DateTime when, string file) in kept.Take(8))
		{
			rows.Add(TaskbarContextMenu.Leaf("With " + When(when), delegate { Compare(file, When(when)); }));
		}
		if (kept.Count == 0)
		{
			rows.Add(TaskbarContextMenu.Leaf("Nothing is remembered yet", delegate { }, false));
		}
		rows.Add(TaskbarContextMenu.Sep());
		rows.Add(TaskbarContextMenu.Leaf("With a list that was exported…", 0xE8B5, delegate
		{
			Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { Title = "A list exported here or on another PC", Filter = "Tables (*.csv)|*.csv", CheckFileExists = true };
			if (d.ShowDialog(this) == true)
			{
				Compare(d.FileName, Path.GetFileName(d.FileName));
			}
		}));
		return Menu(rows.ToArray());
	}

	internal void Remember()
	{
		List<SvcLists.Entry> all = SvcLists.Of(Mine.Select(r => r.S));
		bool drivers = _drivers;
		Off(() => { try { SvcLists.Remember(all, drivers); return ""; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; } }, wrong => Say(wrong.Length > 0 ? "It could not be written down: " + wrong : "How all " + all.Count + " are now is remembered. Compare with it later, after an update or a setup.", 5.0));
	}

	private List<SvcOther>? _compared;

	private bool _alsoState;

	private string _comparedWith = "";

	private readonly ListSource<SvcOther> _others = new ListSource<SvcOther>((o, c) => (C)c switch { C.State => o.What, C.Title => o.Title, C.Name => o.Name, C.What => o.Field == "State" ? "Running or not" : o.Field, C.Was => o.Was, C.Is => o.Is, _ => "" }, o => o.Id)
	{
		Tones = (o, c) => (C)c switch { C.State => o.What == SvcLists.New ? SheetTone.Good : o.What == SvcLists.Gone ? SheetTone.Bad : SheetTone.Quiet, C.Title or C.Is => SheetTone.Ink, _ => SheetTone.Quiet }
	};

	internal void Compare(string file, string with) => Off(() =>
	{
		try { return SvcLists.Load(file); }
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Logger.Log("Services: " + ex.Message); return null; }
	}, then =>
	{
		if (then == null || then.Count == 0)
		{
			Say("This is not a list that was exported here.", 6.0);
			return;
		}
		// (told by the files: the drivers of this PC are perhaps not read yet. A list without them is told by its names.)
		int sys = then.Count(e => e.Command.Contains(".sys", StringComparison.OrdinalIgnoreCase)), exe = then.Count(e => e.Command.Contains(".exe", StringComparison.OrdinalIgnoreCase));
		bool drivers = sys != exe ? sys > exe : then.Count(e => _all[1].ContainsKey(e.Name)) > then.Count(e => _all[0].ContainsKey(e.Name));
		if (drivers != _drivers)
		{
			Say("This is a list of " + (drivers ? "drivers" : "services") + ". Show the " + (drivers ? "drivers" : "services") + " first.", 6.0);
			return;
		}
		(_compared, _comparedWith) = (SvcLists.Compare(then, SvcLists.Of(Mine.Select(r => r.S))), with);
		Compared();
	});

	private void Compared()
	{
		List<SvcOther> all = _compared!.Where(o => _alsoState || o.Field != "State").ToList();
		RegSheet sheet = new RegSheet(L, _others, new[] { new SheetColumn(C.State, "", 76.0), new SheetColumn(C.Title, "Name", 220.0, stretch: true), new SheetColumn(C.Name, "Short name", 150.0), new SheetColumn(C.What, "What", 110.0), new SheetColumn(C.Was, "Then", 190.0), new SheetColumn(C.Is, "Now", 190.0) }, "Differences") { InOrder = true };
		_others.Set(all);
		int hidden = _compared!.Count - all.Count;
		sheet.Nothing = hidden > 0 ? "Nothing else is different." : "Nothing is different.";
		sheet.Opened = row => Reveal(_others.Rows[row].Name);
		sheet.Copied = () => CopyText(sheet.Lines());
		sheet.Menu = () => sheet.Focused is object k && _others.One(k) is SvcOther o ? Menu(TaskbarContextMenu.Leaf("Show it", delegate { Reveal(o.Name); }, o.What != SvcLists.Gone), TaskbarContextMenu.Leaf("Copy", delegate { CopyText(sheet.Lines()); })) : null;
		FilesButton state = new FilesButton(L, 0, "Running or not too", "Also those that only run now and did not then, or the other way round", delegate { _alsoState = !_alsoState; Compared(); }) { Height = 28.0, Focusable = true, On = _alsoState, VerticalAlignment = VerticalAlignment.Center };
		FilesButton close = new FilesButton(L, 0xE711, "", "Back to the list (Esc)", delegate { _compared = null; Cover("", null); _list.Keys.Focus(); }) { Height = 28.0, SignSize = 11.0, Focusable = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6.0, 0.0, 0.0, 0.0) };
		Cover("Compared with " + _comparedWith, sheet, RegText.Many(all.Count, "difference", "differences") + (hidden > 0 ? ", and " + hidden + " that only " + (hidden == 1 ? "runs" : "run") + " or not" : ""), state, close);
		sheet.Refresh();
	}
}
