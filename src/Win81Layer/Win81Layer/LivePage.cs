#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// What the programs do, line by line as it happens: which file, which key, which address, and what Windows answered. It
// records only between Start and Stop, in memory.
internal sealed class LivePage : ActivityPage
{
	private enum C { Time, Program, Pid, What, Path, Answer, Detail, Took, Thread }

	private sealed class Source : SheetSource
	{
		internal readonly List<long> Shown = new List<long>();
		private readonly LivePage _p;
		private long _had = -1L;
		private LiveEvent _e;
		internal Source(LivePage p) => _p = p;
		internal override int Count => Shown.Count;
		internal override object Key(int row) => Shown[row];
		internal override int IndexOf(object key) => key is long n && Shown.BinarySearch(n) is int i && i >= 0 ? i : -1;
		private bool At(int row, out LiveEvent e)
		{
			long n = Shown[row];
			bool ok = n == _had && _e.Answered || _p._live.Get(n, out _e);
			_had = ok ? n : -1L;
			e = _e;
			return ok;
		}
		internal override string Text(int row, int column) => At(row, out LiveEvent e) ? _p.TextOf(e, (C)column) : "";
		internal override SheetTone Tone(int row, int column) => At(row, out LiveEvent e) && LiveEvents.Failed(e) && (C)column == C.Answer ? SheetTone.Bad : (C)column is C.Program or C.What || (C)column == C.Path && At(row, out LiveEvent f) && !string.IsNullOrEmpty(f.Path) ? SheetTone.Ink : SheetTone.Quiet;
		internal override bool Icons => false;
	}

	private readonly LiveEvents _live = new LiveEvents();

	private readonly Source _source;

	private readonly Sheet _sheet;

	private readonly Button _go;

	private readonly ToggleButton[] _kinds = new ToggleButton[4];

	private readonly ToggleButton _all, _failed;

	private readonly Button _only;

	private readonly TextBlock _hint;

	private readonly DispatcherTimer _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };

	private System.Threading.CancellationTokenSource? _naming;

	private readonly Dictionary<uint, string> _names = new Dictionary<uint, string>();

	private readonly LiveEvent[] _batch = new LiveEvent[8192];

	private long _next;      // the first event not looked at yet

	private uint _pid;       // 0: every process

	private string[] _with = Array.Empty<string>(), _without = Array.Empty<string>();

	private long _lost, _lostAt;

	private int _skipped;

	private bool _more;   // the rest of a long recording is looked through at the next quiet moment

	internal LivePage(ActivityWindow w) : base(w)
	{
		DockPanel d = Tools();
		_go = Word(d, "Start", Toggle);
		_go.MinWidth = 72.0;
		string[] names = { "Files", "Registry", "Network", "Programs" };
		string off = ActivityWindow.Kept("livekinds") ?? "";
		for (int i = 0; i < 4; i++)
		{
			_kinds[i] = Chip(d, names[i], !off.Contains((char)('0' + i)), delegate
			{
				ActivityWindow.Keep("livekinds", string.Concat(Enumerable.Range(0, 4).Where(k => _kinds[k].IsChecked != true)));
				Again();
			});
		}
		_failed = Chip(d, "Only what failed", false, delegate { Again(); });
		_all = Chip(d, "Every small step", ActivityWindow.Kept("liveall") == "1", delegate(bool on)
		{
			ActivityWindow.Keep("liveall", on ? "1" : null);
			if (_live.Running)
			{
				_live.Stop();
				Begin();
			}
		});
		_all.ToolTip = "Also every question about a file or key, and every thread. Many thousands of lines a second.";
		_only = Word(d, "", delegate { OnlyOf(0u, ""); });
		_only.ToolTip = "Show every process again";
		_only.Visibility = Visibility.Collapsed;
		Tool(d, 0xE74E, "Save what is shown (CSV)", Save, right: true);
		Tool(d, 0xE74D, "Clear", delegate { _live.Clear(); _source!.Shown.Clear(); _next = _live.Next; _sheet!.Select(null, false); _sheet.Refresh(); W.TellFoot(); }, right: true);

		_source = new Source(this);
		_sheet = new Sheet(Pal, _source, new[]
		{
			new SheetColumn(C.Time, "Time", 98.0), new SheetColumn(C.Program, "Program", 124.0), new SheetColumn(C.Pid, "ID", 54.0, true), new SheetColumn(C.What, "What it did", 112.0), new SheetColumn(C.Path, "Where", 214.0, stretch: true),
			new SheetColumn(C.Answer, "Answer", 112.0), new SheetColumn(C.Detail, "Details", 116.0), new SheetColumn(C.Took, "Took", 70.0, true, first: false), new SheetColumn(C.Thread, "Thread", 66.0, true, false)
		}, "Live events") { InOrder = true };
		Keep(_sheet, "live");
		_sheet.Margin = Edge;
		_sheet.Menu = Menu;
		SetRow(_sheet, 1);
		Children.Add(_sheet);
		_hint = W.Text("Press Start to see what every program does with files, the registry and the network, as it happens.", 13.5, Pal.Ink2);
		_hint.HorizontalAlignment = HorizontalAlignment.Center;
		_hint.TextWrapping = TextWrapping.Wrap;
		_hint.MaxWidth = 460.0;
		_hint.TextAlignment = TextAlignment.Center;
		SetRow(_hint, 1);
		Children.Add(_hint);
		_timer.Tick += delegate
		{
			if (Slipstream.Playing && !W.IsActive && ++_skipped % 5 != 0)
			{
				return;   // behind a game nobody reads along; nothing is lost
			}
			Pull();
			if (_live.Running)
			{
				System.Threading.ThreadPool.UnsafeQueueUserWorkItem(static l => ((LiveEvents)l!).Push(), _live);   // for the next look
			}
		};
	}

	internal override string Cue => "Filter: chrome settings -cache";

	internal override void Enter()
	{
		if (_live.Running)
		{
			_timer.Start();
			Pull();
		}
	}

	internal override void Leave() => _timer.Stop();

	internal bool Running => _live.Running;

	private void Toggle()
	{
		if (_live.Running)
		{
			_live.Stop();
			_timer.Stop();
			Pull();
			W.Soon(delegate { Pull(); });   // the last ones are still on their way
			SetWord(_go, "Start");
			Logger.Log($"Live events: stopped, {_live.Next:N0} seen");
		}
		else
		{
			Begin();
		}
		W.TellFoot();
		W.MarkRail();
	}

	internal void Begin()
	{
		foreach (ProcessRow r in W.Table())
		{
			_names[r.Pid] = r.Name;
		}
		int error = _live.Start(_all.IsChecked == true);
		if (error != 0)
		{
			W.Say(error == 5 ? "Windows gives live events only to a program with administrator rights." : "Windows did not start the events (" + error + ").");
			SetWord(_go, "Start");
			return;
		}
		Logger.Log("Live events: started");
		_hint.Visibility = Visibility.Collapsed;
		SetWord(_go, "Stop");
		if (IsVisible)
		{
			_timer.Start();
		}
		// the files that were open before: what they are called
		_naming?.Cancel();
		System.Threading.CancellationToken stop = (_naming = new System.Threading.CancellationTokenSource()).Token;
		Task.Run(async delegate
		{
			List<(ulong, bool, string)> some = new List<(ulong, bool, string)>(256);
			await Inspector.AskEach(15000, delegate(string[] x)
			{
				if (x.Length == 3 && x[0] is "F" or "K" && ulong.TryParse(x[1], System.Globalization.NumberStyles.HexNumber, null, out ulong at))
				{
					some.Add((at, x[0] == "K", x[2]));
					if (some.Count == 256)
					{
						_live.Know(some);
						some.Clear();
					}
				}
			}, stop, "objects");
			if (!stop.IsCancellationRequested)
			{
				_live.Know(some);
			}
		});
	}

	// ---- which ones are shown

	internal void OnlyOf(uint pid, string name)
	{
		_pid = pid;
		SetWord(_only, name + "  ✕");
		_only.Visibility = pid == 0u ? Visibility.Collapsed : Visibility.Visible;
		Again();
		if (pid != 0u && !_live.Running)
		{
			Begin();
			W.MarkRail();
		}
	}

	protected override void Searched()
	{
		(_with, _without) = Terms(Wanted);
		Again();
	}

	// "chrome settings -cache": all of the first, none of those with a minus
	internal static (string[], string[]) Terms(string text)
	{
		string[] t = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		return (t.Where(x => x[0] != '-').ToArray(), t.Where(x => x[0] == '-' && x.Length > 1).Select(x => x.Substring(1)).ToArray());
	}

	private bool Fits(in LiveEvent e)
	{
		if (_kinds[(int)e.Kind].IsChecked != true || (_pid != 0u && e.Pid != _pid) || (_failed.IsChecked == true && !LiveEvents.Failed(e)))
		{
			return false;
		}
		if (_with.Length == 0 && _without.Length == 0)
		{
			return true;
		}
		uint id = e.Pid;
		string name = NameOf(id), what = LiveEvents.NameOf(e.Op), path = e.Path ?? "", answer = LiveEvents.Answer(e);
		bool Has(string t) => path.Contains(t, StringComparison.OrdinalIgnoreCase) || name.Contains(t, StringComparison.OrdinalIgnoreCase) || what.Contains(t, StringComparison.OrdinalIgnoreCase) || answer.Contains(t, StringComparison.OrdinalIgnoreCase) || (uint.TryParse(t, out uint pid) && pid == id);
		foreach (string t in _with)
		{
			if (!Has(t))
			{
				return false;
			}
		}
		foreach (string t in _without)
		{
			if (Has(t))
			{
				return false;
			}
		}
		return true;
	}

	private void Again()
	{
		_source.Shown.Clear();
		_next = 0L;
		Pull();
	}

	// whole: to the end at once (tests). Otherwise a recording of a quarter of a million lines is gone through in slices, and
	// the window goes on answering.
	private void Pull(bool whole = false)
	{
		long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
		bool more = false;
		bool end = _sheet.AtEnd, failed = _failed.IsChecked == true;
		long young = DateTime.UtcNow.ToFileTimeUtc() - 10000000L;
		int n;
		while ((n = _live.Copy(ref _next, _batch)) > 0)
		{
			bool wait = false;
			for (int i = 0; i < n; i++)
			{
				ref LiveEvent e = ref _batch[i];
				if (failed && !e.Answered && e.Time > young && _live.Running)
				{
					n = i;   // whether it failed is not known yet
					wait = true;
					break;
				}
				if (e.Op == LiveOp.ProcessStart)
				{
					_names[e.Size] = Path.GetFileName(e.Path);
				}
				if (Fits(e))
				{
					_source.Shown.Add(_next + i);
				}
			}
			_next += n;
			if (wait || n < _batch.Length)
			{
				break;
			}
			if (!whole && System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds > 12.0)
			{
				more = true;
				break;
			}
		}
		if (more && !_more)
		{
			_more = true;
			Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, (Action)delegate
			{
				_more = false;
				if (!W.Over)
				{
					Pull();
				}
			});
		}
		long from = _live.From;
		int old = _source.Shown.BinarySearch(from);
		old = old < 0 ? ~old : old;
		if (old > 0)
		{
			_source.Shown.RemoveRange(0, old);
			if (!end)
			{
				_sheet.Dropped(old);
			}
		}
		if (!more)
		{
			_sheet.Forget(k => _source.IndexOf(k) < 0);
		}
		_sheet.Refresh(end && _sheet.Selected.Count == 0);
		if (Environment.TickCount64 - _lostAt > 2000L)
		{
			_lostAt = Environment.TickCount64;
			_lost = _live.Lost;
		}
		W.TellFoot();
	}

	// ---- words

	private string NameOf(uint pid)
	{
		if (!_names.TryGetValue(pid, out string? name))
		{
			_names[pid] = name = Found(pid);
		}
		return name;
	}

	private static string Found(uint pid) => pid == 0u ? "Idle" : pid == 4u ? "System" : pid == uint.MaxValue ? "" : Path.GetFileName(ProcessPaths.Ask(pid) ?? "");

	private string TextOf(in LiveEvent e, C c) => c == C.Program ? NameOf(e.Pid) : Words(e, c);

	private static string Words(in LiveEvent e, C c) => c switch
	{
		C.Time => DateTime.FromFileTime(e.Time).ToString("HH:mm:ss.ffff"),
		C.Pid => e.Pid == uint.MaxValue ? "" : e.Pid.ToString(),
		C.What => LiveEvents.NameOf(e.Op),
		C.Path => !string.IsNullOrEmpty(e.Path) ? e.Path : e.Kind is EventKind.Files or EventKind.Registry ? "(open since before the recording)" : "",
		C.Answer => LiveEvents.Answer(e),
		C.Detail => LiveEvents.Detail(e),
		C.Took => e.Took == 0u ? "" : e.Took < 1000u ? e.Took + " µs" : (e.Took / 1000.0).ToString("0.0") + " ms",
		_ => e.Tid == uint.MaxValue ? "" : e.Tid.ToString()
	};

	internal override string Foot => _live.Next == 0L ? "Nothing recorded yet" : (_live.Running ? "Recording  ·  " : "Stopped  ·  ") + _source.Shown.Count.ToString("N0") + " shown of " + (_live.Next - _live.From).ToString("N0") + " kept" + (_live.From > 0L ? " (the newest " + LiveEvents.Most.ToString("N0") + " stay)" : "") + (_lost > 0L ? "  ·  Windows had to leave out " + _lost.ToString("N0") : "");

	// ---- acting

	private ContextMenu? Menu()
	{
		if (_sheet.Focused is not long n || !_live.Get(n, out LiveEvent e))
		{
			return null;
		}
		ContextMenu m = MenuOf();
		string name = NameOf(e.Pid), path = e.Path ?? "";
		m.Items.Add(TaskbarContextMenu.Leaf("Only " + name, delegate { OnlyOf(e.Pid, name); }, _pid != e.Pid));
		m.Items.Add(TaskbarContextMenu.Leaf("Without " + name, delegate { W.Search(Wanted.Length > 0 ? Wanted + " -" + name : "-" + name); }, name.Length > 0 && !name.Contains(' ')));
		m.Items.Add(TaskbarContextMenu.Leaf("Go to the process", 0xE8A7, delegate { W.ShowProcess(e.Pid); }));
		m.Items.Add(TaskbarContextMenu.Sep());
		if (e.Kind == EventKind.Files && path.Length > 3 && path[1] == ':')
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Open file location", 0xE838, delegate { ShellLaunch.Run(delegate { FileShell.RevealInExplorer(path); }); }));
			m.Items.Add(TaskbarContextMenu.Leaf("Who uses it now", delegate { W.FindFile(path); }));
		}
		m.Items.Add(TaskbarContextMenu.Leaf("Copy where", delegate { CopyText(path); }, path.Length > 0));
		m.Items.Add(TaskbarContextMenu.Leaf("Copy the lines", _sheet.Copy));
		return m;
	}

	private void Save()
	{
		if (_source.Shown.Count == 0)
		{
			W.Say("There is nothing to save yet.");
			return;
		}
		Microsoft.Win32.SaveFileDialog f = new Microsoft.Win32.SaveFileDialog { FileName = $"Live events {DateTime.Now:yyyy-MM-dd HH.mm}.csv", Filter = "Table (*.csv)|*.csv", AddExtension = true };
		if (f.ShowDialog(W) != true)
		{
			return;
		}
		string file = f.FileName;
		W.Say("Saving " + _source.Shown.Count.ToString("N0") + " lines…");
		SaveTo(file, W.Say);
	}

	// Line by line and off the UI thread: a full recording is a file of 40 MB.
	private void SaveTo(string file, Action<string> say)
	{
		long[] shown = _source.Shown.ToArray();
		int count = shown.Length;
		List<SheetColumn> columns = _sheet.Columns.Where(c => c.Shown).ToList();
		(string, C)[] heads = columns.Select(c => (c.Title, (C)c.Kind)).ToArray();
		Dictionary<uint, string> names = new Dictionary<uint, string>(_names);
		Task.Run(delegate
		{
			string said;
			try
			{
				string between = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ListSeparator;   // what Excel expects on this PC
				using StreamWriter o = new StreamWriter(file, false, new UTF8Encoding(true), 65536);
				o.WriteLine(string.Join(between, heads.Select(h => Sheet.Csv(h.Item1))));
				foreach (long n in shown)
				{
					if (_live.Get(n, out LiveEvent e))
					{
						for (int i = 0; i < heads.Length; i++)
						{
							o.Write(i == 0 ? "" : between);
							o.Write(Sheet.Csv(heads[i].Item2 == C.Program ? names.TryGetValue(e.Pid, out string? had) ? had : names[e.Pid] = Found(e.Pid) : Words(e, heads[i].Item2)));
						}
						o.WriteLine();
					}
				}
				said = count.ToString("N0") + " lines saved: " + file;
			}
			catch (Exception ex)
			{
				said = "It was not saved: " + ex.Message;
			}
			W.Dispatcher.BeginInvoke((Action)delegate { say(said); });
		});
	}

	internal override bool OnKey(KeyEventArgs e)
	{
		if (e.Key == Key.E && (Keyboard.Modifiers & ModifierKeys.Control) != 0)   // as in Process Monitor
		{
			Toggle();
			return true;
		}
		return false;
	}

	internal override void End()
	{
		_timer.Stop();
		_naming?.Cancel();   // or it, and the closed window with it, would stay for up to 15 seconds
		_live.Dispose();
	}

	// ---- tests

	internal LiveEvents QaLive => _live;

	internal void QaSave(string file, Action<string> say) => SaveTo(file, say);

	internal string QaPull(int most)
	{
		Pull(whole: true);
		int n = _source.Shown.Count;
		return _sheet.TextOf(Enumerable.Range(Math.Max(0, n - most), Math.Min(most, n)), '\t', false);
	}

	internal int QaCount => _source.Shown.Count;
}

// Who has this file, folder, key or DLL in use.
internal sealed class FindPage : ActivityPage
{
	private enum C { Program, Pid, Type, Name, Handle }

	private sealed record Row(uint Pid, string Program, string? Path, string Type, string Handle, string Name);

	private readonly ListSource<Row> _rows;

	private readonly Sheet _sheet;

	private readonly TextBlock _hint;

	private List<Row> _all = new List<Row>();

	private string _asked = "";

	private int _turn;

	private string _note = "";

	private System.Threading.CancellationTokenSource? _asking;

	private readonly DispatcherTimer _wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };

	internal FindPage(ActivityWindow w) : base(w)
	{
		DockPanel d = Tools();
		Word(d, "Look again", () => Go(true));
		_rows = new ListSource<Row>((r, c) => (C)c switch { C.Program => r.Program, C.Pid => r.Pid.ToString(), C.Type => r.Type == "Module" ? "Loaded file" : r.Type, C.Name => r.Name, _ => r.Handle }, r => r) { Pictures = r => W.IconOf(r.Path), Tones = (r, c) => c is (int)C.Program or (int)C.Name ? SheetTone.Ink : SheetTone.Quiet };
		_sheet = new Sheet(Pal, _rows, new[] { new SheetColumn(C.Program, "Program", 190.0), new SheetColumn(C.Pid, "ID", 62.0, true), new SheetColumn(C.Type, "Kind", 96.0), new SheetColumn(C.Name, "What it has in use", 420.0, stretch: true), new SheetColumn(C.Handle, "Handle", 80.0, true, false) }, "Found") { Up = true };
		Keep(_sheet, "find");
		_sheet.Sorted = Fill;
		_sheet.Opened = delegate { if (_rows.One(_sheet.Focused) is Row r) { W.ShowProcess(r.Pid); } };
		_sheet.Margin = Edge;
		_sheet.Menu = Menu;
		SetRow(_sheet, 1);
		Children.Add(_sheet);
		_hint = W.Text("", 13.5, Pal.Ink2);
		_hint.HorizontalAlignment = HorizontalAlignment.Center;
		_hint.TextWrapping = TextWrapping.Wrap;
		_hint.MaxWidth = 460.0;
		_hint.TextAlignment = TextAlignment.Center;
		SetRow(_hint, 1);
		Children.Add(_hint);
		_wait.Tick += delegate { _wait.Stop(); Go(false); };
		Hint("Write part of a file, folder, DLL or registry key above, to see which programs have it in use.");
	}

	internal override string Cue => "A file, folder, DLL or key";

	private void Hint(string text)
	{
		_hint.Text = text;
		_hint.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
	}

	protected override void Searched()
	{
		_wait.Stop();
		_wait.Start();
	}

	internal override bool OnKey(KeyEventArgs e)
	{
		if (e.Key == Key.Enter && W.Typing)
		{
			_wait.Stop();
			Go(true);
			return true;
		}
		return false;
	}

	private void Go(bool again)
	{
		string want = Wanted.Trim().Trim('"');
		if (want.Length < 2 || (want == _asked && !again))
		{
			return;
		}
		_asked = want;
		int turn = ++_turn;
		_asking?.Cancel();   // the search before this one
		System.Threading.CancellationToken stop = (_asking = new System.Threading.CancellationTokenSource()).Token;
		_note = "";
		_all.Clear();
		Fill();
		W.TellFoot();
		Hint("Looking through every program…");
		Task.Run(async delegate
		{
			List<string[]> l = await Inspector.Ask(25000, stop, "find", want);
			string end = l.Count > 0 && l[^1] is [".", string how] ? how : "late";
			if (stop.IsCancellationRequested)
			{
				return;
			}
			await W.Dispatcher.BeginInvoke((Action)delegate
			{
				if (turn != _turn || W.Over)
				{
					return;
				}
				_all = l.Where(x => x.Length == 4).Select(x => { uint pid = uint.Parse(x[0]); string name = W.NameOf(pid, out string? path); return new Row(pid, name, path, x[1], x[2], x[3]); }).ToList();
				// "nobody has it" is said only when everybody was asked
				_note = end == "more" ? "  ·  only the first " + Inspector.MostFound.ToString("N0") + ": write more of the name" : end == "late" ? "  ·  not every program could be looked through in time" : "";
				Hint(_all.Count > 0 ? "" : end == "all" ? "No program that can be looked into has it in use." : "It could not look through every program in time, so this says nothing yet. Try Look again.");
				Fill();
				W.TellFoot();
			});
		});
	}

	private void Fill()
	{
		_rows.Set(ActivityWindow.Ordered(_all, _sheet.Up, r => (C)_sheet.Sort switch { C.Pid => r.Pid, C.Type => r.Type, C.Name => r.Name, C.Handle => r.Handle, _ => (IComparable)r.Program }, r => r.Pid.ToString("D10") + r.Name + r.Handle));
		_sheet.Forget(k => _rows.IndexOf(k) < 0);
		_sheet.Refresh();
	}

	private ContextMenu? Menu()
	{
		if (_rows.One(_sheet.Focused) is not Row r)
		{
			return null;
		}
		ContextMenu m = MenuOf();
		m.Items.Add(TaskbarContextMenu.Leaf("Go to the process", 0xE8A7, delegate { W.ShowProcess(r.Pid); }));
		if (r.Handle.Length > 0)
		{
			m.Items.Add(TaskbarContextMenu.Leaf("Close this handle", delegate { W.CloseHandleOf(r.Pid, r.Program, r.Handle, r.Name, () => Go(true)); }));
		}
		m.Items.Add(TaskbarContextMenu.Sep());
		m.Items.Add(TaskbarContextMenu.Leaf("Copy the name", delegate { CopyText(r.Name); }));
		return m;
	}

	internal override string Foot => _all.Count == 0 ? "" : _all.Select(r => r.Pid).Distinct().Count() + " programs  ·  " + _all.Count.ToString("N0") + " places" + _note;

	internal override void End()
	{
		_wait.Stop();
		_asking?.Cancel();
	}

	internal int QaCount => _all.Count;
}
